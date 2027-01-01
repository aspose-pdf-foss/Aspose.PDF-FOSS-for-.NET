using System.Globalization;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Forms;

/// <summary>
/// A form field's <c>/AA/F</c> Format action, run on the form's script host as the viewer runs it before the
/// appearance stream is stamped; plus the viewer's built-in formats (<c>AFNumber_Format</c>, <c>AFPercent_Format</c>,
/// <c>AFDate_FormatEx</c>, <c>AFTime_Format</c>...) the host's built-in functions call.
/// </summary>
internal static class FieldFormatScript
{
    /// <summary>Apply the field's /AA/F format action to <paramref name="rawValue"/>: the text its script makes of
    /// the value; <paramref name="rawValue"/> unchanged when the field has no format action or its script does not
    /// run to its end or changes nothing.</summary>
    internal static string Apply(PdfDictionary fieldDict, PdfReader reader, string rawValue)
    {
        var script = ExtractFormatScript(fieldDict, reader);
        if (script is null) return rawValue;
        var name = FieldCalculateScript.FullName(fieldDict, reader);
        return AcroFormScriptHost.For(reader).Format(fieldDict, name, script, rawValue) ?? rawValue;
    }

    /// <summary>Whether <paramref name="rawValue"/> is acceptable for the field's /AA/F format action. An empty
    /// value (clearing the field) is always allowed, and so is any value of a field with no format action; a value
    /// one of the viewer's built-in formats the script calls cannot read (text that is no date under a date format)
    /// is rejected, leaving the prior value in place.</summary>
    internal static bool IsValueValid(PdfDictionary fieldDict, PdfReader? reader, string rawValue)
    {
        if (reader is null || string.IsNullOrEmpty(rawValue)) return true;
        var script = ExtractFormatScript(fieldDict, reader);
        if (script is null) return true;
        var name = FieldCalculateScript.FullName(fieldDict, reader);
        return AcroFormScriptHost.For(reader).Accepts(fieldDict, name, script, rawValue);
    }

    private static string? ExtractFormatScript(PdfDictionary fieldDict, PdfReader reader)
    {
        // /AA on the field, fallback to single widget kid's /AA
        var aa = reader.ResolveDict(fieldDict.Get("AA"));
        if (aa is null)
        {
            var kids = reader.Resolve(fieldDict.Get("Kids")) as PdfArray;
            if (kids is { Count: 1 })
            {
                var kidDict = reader.ResolveDict(kids[0]);
                if (kidDict is not null)
                    aa = reader.ResolveDict(kidDict.Get("AA"));
            }
        }
        if (aa is null) return null;

        // /AA/F — the Format action
        var f = reader.ResolveDict(aa.Get("F"));
        if (f is null) return null;
        var jsObj = reader.Resolve(f.Get("JS"));
        return jsObj switch
        {
            PdfString s => s.ToText(),
            PdfStream stream => Compat.Latin1.GetString(reader.DecodeStream(stream)),
            _ => null,
        };
    }

    /// <summary>Acrobat's built-in date format strings indexed 0–6 (matches the
    /// dropdown order in the field-properties UI).</summary>
    internal static string BuiltInDatePattern(int idx) => idx switch
    {
        0 => "m/d",
        1 => "m/d/yy",
        2 => "m/d/yyyy",
        3 => "mm/dd/yy",
        4 => "mm/dd/yyyy",
        5 => "yy-mm-dd",
        6 => "yyyy-mm-dd",
        _ => "m/d/yy",
    };

    internal static string BuiltInTimePattern(int idx) => idx switch
    {
        0 => "HH:MM",
        1 => "h:MM tt",
        2 => "HH:MM:ss",
        3 => "h:MM:ss tt",
        _ => "HH:MM",
    };

    internal static string? TryFormatDate(string acrobatPattern, string raw)
    {
        string formatted;
        // Acrobat uses lowercase "m/d/yy" etc.; .NET uses "M/d/yy" (uppercase month).
        // Map the patterns: m → M (month, no zero pad), mm → MM (zero-pad), d → d, dd → dd,
        // yy → yy, yyyy → yyyy, HH/MM/ss/tt all map directly.
        var netPattern = ConvertAcrobatDatePattern(acrobatPattern);

        // A date picture reads the raw's numbers in its own field order first, as Acrobat's
        // AFDate_FormatEx does: under "d mmmm yyyy", "01-08-2024" is the 1st of August, which the
        // US-first patterns below read as the 8th of January. A raw the picture cannot place (an
        // ISO date against a day-first picture, a month name) falls through to them.
        if (acrobatPattern.IndexOfAny(new[] { 'H', 'h' }) < 0
            && TryScanDate(acrobatPattern, raw, netPattern) is { } inPictureOrder)
            return inPictureOrder;

        // Try a permissive set of input patterns (the user might type "05/15/2015"
        // or "5/15/15" or "2015-05-15") before falling back to general parse.
        var tryFormats = new[]
        {
            "M/d/yyyy", "MM/dd/yyyy", "M/d/yy", "MM/dd/yy",
            "yyyy-MM-dd", "yyyy/MM/dd", "d/M/yyyy", "dd/MM/yyyy",
        };
        if (DateTime.TryParseExact(raw, tryFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal, out var dt)
            || DateTime.TryParse(raw, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal, out dt))
        {
            formatted = dt.ToString(netPattern, CultureInfo.InvariantCulture);
            return formatted;
        }

        // Acrobat's util.scand is lenient: it ignores the literal separators, reads the
        // raw's numeric groups in order, and maps them positionally onto the picture's
        // field order (so "31 . 10 . 2023" against dd/MM/yyyy, and "31.10.2023 15:05:52"
        // against m/d/yy, both parse where a strict pattern match fails). This is the
        // path AFDate_FormatEx takes on a programmatic Value set.
        return TryScanDate(acrobatPattern, raw, netPattern);
    }

    /// <summary>A word of its own that is not an AM/PM marker.</summary>
    private const string WordOtherThanMeridiem = @"\b(?![ap]\.?m\b)\p{L}+";

    /// <summary>Lenient date parse mirroring Acrobat's <c>util.scand</c>: pull the raw's
    /// numeric groups, assign them in order to the picture's day/month/year/hour/minute/second
    /// slots, swap day↔month when the month slot exceeds 12 (Acrobat's ambiguity resolution),
    /// then render with the .NET-equivalent pattern.</summary>
    private static string? TryScanDate(string acrobatPattern, string raw, string netPattern)
    {
        string formatted;
        // Ordered slot kinds from the picture's letter runs. 'm'(lower)=month; 'M'(upper)=
        // minute when the picture carries an hour token, else month (some authors write MM
        // for month in a pure date picture).
        bool hasHour = acrobatPattern.IndexOfAny(new[] { 'H', 'h' }) >= 0;
        var slots = new List<char>();
        for (int i = 0; i < acrobatPattern.Length;)
        {
            char c = acrobatPattern[i];
            if (!char.IsLetter(c)) { i++; continue; }
            int j = i; while (j < acrobatPattern.Length && acrobatPattern[j] == c) j++;
            char kind = c switch
            {
                'd' or 'D' => 'd',
                'y' or 'Y' => 'y',
                's' or 'S' => 's',
                'H' or 'h' => 'H',
                'm' => 'o',                       // month
                'M' => hasHour ? 'i' : 'o',       // minute vs month
                _ => '\0',
            };
            if (kind != '\0') slots.Add(kind);
            i = j;
        }

        // Words are no part of a date: "Week 1" is text with a digit in it, and scanning that
        // digit into the picture made a date up. Only a 12-hour marker may stand among the numbers.
        if (SafeRegex.IsMatch(raw, WordOtherThanMeridiem, RegexOptions.IgnoreCase)) return null;

        var nums = SafeRegex.Matches(raw, @"\d+");
        if (slots.Count == 0 || nums.Count == 0) return null;

        int day = 1, month = 1, year = DateTime.MinValue.Year, hour = 0, min = 0, sec = 0;
        bool haveDay = false, haveMonth = false, haveYear = false;
        int n = Math.Min(slots.Count, nums.Count);
        for (int k = 0; k < n; k++)
        {
            if (!int.TryParse(nums[k].Value, out var v)) continue;
            switch (slots[k])
            {
                case 'd': day = v; haveDay = true; break;
                case 'o': month = v; haveMonth = true; break;
                case 'y': year = v; haveYear = true; break;
                case 'H': hour = v; break;
                case 'i': min = v; break;
                case 's': sec = v; break;
            }
        }
        if (!haveDay && !haveMonth && !haveYear) return null;

        // Acrobat swaps day/month when the month slot is impossible (>12).
        if (haveMonth && month > 12 && haveDay && day <= 12)
            (day, month) = (month, day);

        if (year < 100) year += 2000;   // 2-digit year → current century
        if (month is < 1 or > 12 || day is < 1 or > 31 || year is < 1 or > 9999)
            return null;
        // Clamp day to the month's length so 31 in a 30-day month still yields a date.
        int dim = DateTime.DaysInMonth(year, month);
        if (day > dim) day = dim;
        try
        {
            var dt2 = new DateTime(year, month, day, hour % 24, min % 60, sec % 60, DateTimeKind.Unspecified);
            formatted = dt2.ToString(netPattern, CultureInfo.InvariantCulture);
            return formatted;
        }
        catch { return null; }
    }

    private static string ConvertAcrobatDatePattern(string p)
    {
        // Walk the pattern and map tokens. m/mm → M/MM, d/dd → d/dd, yy/yyyy → yy/yyyy,
        // H/HH/M/MM (time minutes use uppercase MM in Acrobat too — context-sensitive)
        // — for the simple date-only case, the only ambiguity is "MM" (Acrobat's month
        // vs .NET's minute). We treat any 'M' run as month; time patterns use H/HH:mm.
        var sb = new System.Text.StringBuilder();
        int i = 0;
        while (i < p.Length)
        {
            var c = p[i];
            if (c == 'm')
            {
                int n = 0;
                while (i < p.Length && p[i] == 'm') { n++; i++; }
                sb.Append(new string('M', n));
            }
            else if (c == 'M')
            {
                // Acrobat: minutes (in time patterns). .NET: minutes is "mm".
                int n = 0;
                while (i < p.Length && p[i] == 'M') { n++; i++; }
                sb.Append(new string('m', n));
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }
        return sb.ToString();
    }

    /// <summary>AFNumber_Format: nDec = decimals, sepStyle = thousands/decimal separator pair.
    /// 0 = "1,234.56", 1 = "1234.56", 2 = "1.234,56", 3 = "1234,56".</summary>
    internal static string? TryFormatNumber(int nDec, int sepStyle, int negStyle, string currency,
        bool currencyFirst, string raw)
    {
        if (!double.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture, out var v))
            return null;
        // The viewer's rule: the number carries its own minus only when nothing stands
        // before it; otherwise the sign is told by the style, outside the currency string.
        var negative = v < 0;
        var signOutside = negative && (negStyle != NegativeMinus || currencyFirst);
        var digits = FormatWithSeparators(signOutside ? -v : v, nDec, sepStyle);
        var formatted = currencyFirst ? currency + digits : digits + currency;
        if (!signOutside) return formatted;
        // The red styles recolour the field in a viewer; the appearance written here keeps
        // its colour, so a negative shown in red alone keeps a minus to stay negative.
        return negStyle is NegativeParentheses or NegativeRedParentheses
            ? "(" + formatted + ")"
            : "-" + formatted;
    }

    // AFNumber_Format negStyle values.
    private const int NegativeMinus = 0;
    private const int NegativeParentheses = 2;
    private const int NegativeRedParentheses = 3;

    internal static string? TryFormatPercent(int nDec, int sepStyle, string raw)
    {
        string formatted;
        if (!double.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture, out var v))
            return null;
        formatted = FormatWithSeparators(v * 100.0, nDec, sepStyle) + "%";
        return formatted;
    }

    private static string FormatWithSeparators(double value, int nDec, int sepStyle)
    {
        var (thousands, dec) = sepStyle switch
        {
            0 => (",", "."),
            1 => ("",  "."),
            2 => (".", ","),
            3 => ("",  ","),
            _ => (",", "."),
        };
        var nfi = new NumberFormatInfo
        {
            NumberDecimalSeparator = dec,
            NumberGroupSeparator = thousands,
            NumberDecimalDigits = Math.Max(0, nDec),
        };
        return value.ToString("N", nfi);
    }
}

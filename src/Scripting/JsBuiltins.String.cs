using System.Globalization;
using System.Text;

// JavaScript compares numbers exactly (0.1 + 0.2 !== 0.3 is the language): no tolerance belongs here.
#pragma warning disable S1244

namespace Aspose.Pdf.Scripting;

// String and String.prototype.
internal sealed partial class JsEngine
{
    private void InstallString()
    {
        StringPrototype = new JsPrimitiveObject(ObjectPrototype, "", "String");
        var ctor = Constructor("String", 1, StringPrototype, (_, a) => a.Length == 0 ? "" : StringOf(a[0]),
            a => new JsPrimitiveObject(StringPrototype, a.Length == 0 ? "" : ToString(a[0]), "String"));
        Method(ctor, "fromCharCode", 1, (_, a) => new string(a.Select(x => (char)ToUint32(x)).ToArray()));
        Method(ctor, "fromCodePoint", 1, StringFromCodePoint);
        StringPrototype.DefineHidden(IteratorSymbol.Key, NewFunction("[Symbol.iterator]", 0, (t, _) => NewIterator(IterateString(ThisString(t)))));
        InstallStringReaders(StringPrototype);
        InstallStringBuilders(StringPrototype);
        InstallStringPatterns(StringPrototype);
    }

    /// <summary>String(value): unlike ToString it does not refuse a symbol-like host value.</summary>
    /// <summary>String(value): the one conversion to text that takes a symbol.</summary>
    private string StringOf(object? value) => value is JsSymbol symbol ? symbol.ToString() : ToString(value);

    private void InstallStringReaders(JsObject p)
    {
        Method(p, "toString", 0, (t, _) => ThisStringValue(t));
        Method(p, "valueOf", 0, (t, _) => ThisStringValue(t));
        Method(p, "charAt", 1, (t, a) => { var s = ThisString(t); var i = ToInteger(Arg(a, 0)); return i >= 0 && i < s.Length ? s[(int)i].ToString() : ""; });
        Method(p, "charCodeAt", 1, (t, a) => { var s = ThisString(t); var i = ToInteger(Arg(a, 0)); return i >= 0 && i < s.Length ? (double)s[(int)i] : double.NaN; });
        Method(p, "codePointAt", 1, StringCodePointAt);
        Method(p, "at", 1, StringAt);
        Method(p, "indexOf", 1, (t, a) => StringIndexOf(ThisString(t), a, fromEnd: false));
        Method(p, "lastIndexOf", 1, (t, a) => StringIndexOf(ThisString(t), a, fromEnd: true));
        Method(p, "includes", 1, (t, a) => ThisString(t).IndexOf(ToString(Arg(a, 0)), ClampIndex(Arg(a, 1), ThisString(t).Length, 0), StringComparison.Ordinal) >= 0);
        Method(p, "startsWith", 1, StringStartsWith);
        Method(p, "endsWith", 1, StringEndsWith);
        Method(p, "slice", 2, StringSlice);
        Method(p, "substring", 2, StringSubstring);
        Method(p, "substr", 2, StringSubstr);
        Method(p, "localeCompare", 1, (t, a) => (double)Math.Sign(CultureInfo.InvariantCulture.CompareInfo.Compare(ThisString(t), ToString(Arg(a, 0)))));
    }

    private void InstallStringBuilders(JsObject p)
    {
        Method(p, "toUpperCase", 0, (t, _) => ToUpperFull(ThisString(t)));
        Method(p, "toLowerCase", 0, (t, _) => ThisString(t).ToLowerInvariant());
        Method(p, "toLocaleUpperCase", 0, (t, _) => ToUpperFull(ThisString(t)));
        Method(p, "toLocaleLowerCase", 0, (t, _) => ThisString(t).ToLowerInvariant());
        Method(p, "trim", 0, (t, _) => TrimJs(ThisString(t)));
        Method(p, "trimStart", 0, (t, _) => ThisString(t).TrimStart());
        Method(p, "trimEnd", 0, (t, _) => ThisString(t).TrimEnd());
        Method(p, "padStart", 2, (t, a) => StringPad(ThisString(t), a, atStart: true));
        Method(p, "padEnd", 2, (t, a) => StringPad(ThisString(t), a, atStart: false));
        Method(p, "repeat", 1, StringRepeat);
        Method(p, "concat", 1, (t, a) => a.Aggregate(ThisString(t), (s, x) => Concat(s, ToString(x))));
        Method(p, "normalize", 0, (t, a) => ThisString(t).Normalize(Arg(a, 0) is string form ? NormalizationOf(form) : NormalizationForm.FormC));
    }

    private void InstallStringPatterns(JsObject p)
    {
        Method(p, "split", 2, StringSplit);
        Method(p, "replace", 2, (t, a) => StringReplace(ThisString(t), Arg(a, 0), Arg(a, 1), all: false));
        Method(p, "replaceAll", 2, (t, a) => StringReplace(ThisString(t), Arg(a, 0), Arg(a, 1), all: true));
        Method(p, "match", 1, (t, a) => RegExpMatch(AsRegExp(Arg(a, 0)), ThisString(t)));
        Method(p, "search", 1, StringSearch);
    }

    /// <summary>The letters whose upper case is two or three letters (Unicode SpecialCasing): sharp s and the Latin ligatures.</summary>
    private static readonly Dictionary<char, string> UpperExpansions = new()
    {
        [(char)0x00DF] = "SS", [(char)0xFB00] = "FF", [(char)0xFB01] = "FI", [(char)0xFB02] = "FL",
        [(char)0xFB03] = "FFI", [(char)0xFB04] = "FFL", [(char)0xFB05] = "ST", [(char)0xFB06] = "ST",
    };

    /// <summary>toUpperCase with the full mappings: one letter may become several, as in the browsers.</summary>
    private static string ToUpperFull(string s)
    {
        if (!s.Any(UpperExpansions.ContainsKey)) return s.ToUpperInvariant();
        var sb = new StringBuilder(s.Length + 4);
        foreach (var c in s) sb.Append(UpperExpansions.TryGetValue(c, out var upper) ? upper : char.ToUpperInvariant(c).ToString());
        return sb.ToString();
    }

    /// <summary>The receiver of a String.prototype method as a string (null and undefined refused).</summary>
    private string ThisString(object? thisValue) => thisValue switch
    {
        string s => s,
        null or JsUndefined => throw TypeError("String.prototype method called on null or undefined"),
        _ => ToString(thisValue),
    };

    private string ThisStringValue(object? thisValue) => thisValue switch
    {
        string s => s,
        JsPrimitiveObject { Primitive: string s } => s,
        _ => throw TypeError("String.prototype.toString requires that 'this' be a String"),
    };

    private static NormalizationForm NormalizationOf(string form) => form switch
    {
        "NFD" => NormalizationForm.FormD,
        "NFKC" => NormalizationForm.FormKC,
        "NFKD" => NormalizationForm.FormKD,
        _ => NormalizationForm.FormC,
    };

    /// <summary>A position argument clamped to [0, length]; undefined is the fallback.</summary>
    private int ClampIndex(object? value, int length, int fallback)
    {
        if (value is JsUndefined) return fallback;
        return (int)Math.Min(Math.Max(ToInteger(value), 0), length);
    }

    private object? StringFromCodePoint(object? thisValue, object?[] args)
    {
        var sb = new StringBuilder();
        foreach (var x in args)
        {
            var n = ToNumber(x);
            if (n < 0 || n > 0x10FFFF || n != Math.Floor(n)) throw RangeError("Invalid code point " + ToString(x));
            sb.Append(char.ConvertFromUtf32((int)n));
        }
        return sb.ToString();
    }

    private object? StringCodePointAt(object? thisValue, object?[] args)
    {
        var s = ThisString(thisValue);
        var i = ToInteger(Arg(args, 0));
        if (i < 0 || i >= s.Length) return JsUndefined.Value;
        int at = (int)i;
        bool pair = char.IsHighSurrogate(s[at]) && at + 1 < s.Length && char.IsLowSurrogate(s[at + 1]);
        return (double)(pair ? char.ConvertToUtf32(s[at], s[at + 1]) : s[at]);
    }

    private object? StringAt(object? thisValue, object?[] args)
    {
        var s = ThisString(thisValue);
        var i = ToInteger(Arg(args, 0));
        if (i < 0) i += s.Length;
        return i >= 0 && i < s.Length ? s[(int)i].ToString() : JsUndefined.Value;
    }

    private object? StringIndexOf(string s, object?[] args, bool fromEnd)
    {
        var search = ToString(Arg(args, 0));
        if (!fromEnd) return (double)s.IndexOf(search, ClampIndex(Arg(args, 1), s.Length, 0), StringComparison.Ordinal);
        var n = ToNumber(Arg(args, 1));
        int from = double.IsNaN(n) ? s.Length : (int)Math.Min(Math.Max(Math.Truncate(n), 0), s.Length);
        for (int i = Math.Min(from, s.Length - search.Length); i >= 0; i--)
        {
            if (string.CompareOrdinal(s, i, search, 0, search.Length) == 0) return (double)i;
        }
        return -1.0;
    }

    private object? StringStartsWith(object? thisValue, object?[] args)
    {
        var s = ThisString(thisValue);
        if (Arg(args, 0) is JsRegExpObject) throw TypeError("First argument to String.prototype.startsWith must not be a regular expression");
        var search = ToString(Arg(args, 0));
        int start = ClampIndex(Arg(args, 1), s.Length, 0);
        return start + search.Length <= s.Length && string.CompareOrdinal(s, start, search, 0, search.Length) == 0;
    }

    private object? StringEndsWith(object? thisValue, object?[] args)
    {
        var s = ThisString(thisValue);
        if (Arg(args, 0) is JsRegExpObject) throw TypeError("First argument to String.prototype.endsWith must not be a regular expression");
        var search = ToString(Arg(args, 0));
        int end = ClampIndex(Arg(args, 1), s.Length, s.Length);
        int start = end - search.Length;
        return start >= 0 && string.CompareOrdinal(s, start, search, 0, search.Length) == 0;
    }

    private object? StringSlice(object? thisValue, object?[] args)
    {
        var s = ThisString(thisValue);
        int start = RelativeIndex(Arg(args, 0), s.Length, 0), end = RelativeIndex(Arg(args, 1), s.Length, s.Length);
        return end > start ? s.Substring(start, end - start) : "";
    }

    private object? StringSubstring(object? thisValue, object?[] args)
    {
        var s = ThisString(thisValue);
        int a = ClampIndex(Arg(args, 0), s.Length, 0), b = ClampIndex(Arg(args, 1), s.Length, s.Length);
        return s.Substring(Math.Min(a, b), Math.Abs(a - b));
    }

    private object? StringSubstr(object? thisValue, object?[] args)
    {
        var s = ThisString(thisValue);
        int start = RelativeIndex(Arg(args, 0), s.Length, 0);
        double length = Arg(args, 1) is JsUndefined ? s.Length : ToInteger(Arg(args, 1));
        int count = (int)Math.Min(Math.Max(length, 0), s.Length - start);
        return count > 0 ? s.Substring(start, count) : "";
    }

    private object? StringPad(string s, object?[] args, bool atStart)
    {
        var target = ToInteger(Arg(args, 0));
        var filler = Arg(args, 1) is JsUndefined ? " " : ToString(Arg(args, 1));
        if (target <= s.Length || filler.Length == 0) return s;
        CheckStringLength((int)Math.Min(target, int.MaxValue));
        int need = (int)target - s.Length;
        var sb = new StringBuilder(need);
        while (sb.Length < need) sb.Append(filler);
        var pad = sb.ToString(0, need);
        return atStart ? pad + s : s + pad;
    }

    private object? StringRepeat(object? thisValue, object?[] args)
    {
        var s = ThisString(thisValue);
        var n = ToInteger(Arg(args, 0));
        if (n < 0 || double.IsInfinity(n)) throw RangeError("Invalid count value: " + ToString(Arg(args, 0)));
        if (s.Length == 0 || n == 0) return "";
        CheckStringLength((int)Math.Min(n * s.Length, int.MaxValue));
        var sb = new StringBuilder(s.Length * (int)n);
        for (int i = 0; i < n; i++) sb.Append(s);
        return sb.ToString();
    }

    private object? StringSplit(object? thisValue, object?[] args)
    {
        var s = ThisString(thisValue);
        var separator = Arg(args, 0);
        uint limit = Arg(args, 1) is JsUndefined ? uint.MaxValue : ToUint32(Arg(args, 1));
        if (separator is JsRegExpObject re) return RegExpSplit(re, s, limit);
        if (separator is JsUndefined) return NewArray(limit == 0 ? Array.Empty<object?>() : new object?[] { s });
        var sep = ToString(separator);
        IEnumerable<string> parts = sep.Length == 0 ? s.Select(c => c.ToString()) : s.Split(new[] { sep }, StringSplitOptions.None);
        return NewArray(parts.Take((int)Math.Min(limit, int.MaxValue)).Cast<object?>());
    }

    private object? StringReplace(string s, object? pattern, object? replacement, bool all)
    {
        if (pattern is JsRegExpObject re)
        {
            if (all && !re.IsGlobal) throw TypeError("replaceAll must be called with a global RegExp");
            return RegExpReplace(re, s, replacement);
        }
        var search = ToString(pattern);
        var sb = new StringBuilder();
        int last = 0;
        int at = s.IndexOf(search, StringComparison.Ordinal);
        while (at >= 0)
        {
            sb.Append(s, last, at - last);
            sb.Append(Substitute(replacement, search, at, s, new List<object?>(), JsUndefined.Value));
            CheckStringLength(sb.Length);
            last = at + search.Length;
            int next = search.Length == 0 ? at + 1 : last;
            if (!all || next > s.Length) break;
            at = s.IndexOf(search, next, StringComparison.Ordinal);
        }
        sb.Append(s, last, s.Length - last);
        return sb.ToString();
    }

    private object? StringSearch(object? thisValue, object?[] args)
    {
        var s = ThisString(thisValue);
        var m = AsRegExp(Arg(args, 0)).Regex.Match(s);
        return m.Success ? (double)m.Index : -1.0;
    }

    /// <summary>The argument of match and search as a RegExp: one itself, else a new one from its string.</summary>
    private JsRegExpObject AsRegExp(object? value) => value switch
    {
        JsRegExpObject re => re,
        JsUndefined => NewRegExp("", ""),
        _ => NewRegExp(ToString(value), ""),
    };
}

using System.Globalization;
using System.Text;

namespace Aspose.Pdf.Forms.Xfa;

internal static partial class XfaRenderer
{
    private const string DatePicturePrefix = "date{";
    private static readonly string[] CanonicalDateFormats = { "yyyy-MM-dd", "yyyyMMdd" };

    /// <summary>A canonical date value (YYYY-MM-DD or YYYYMMDD, a time part after it ignored) written by a date
    /// picture: D and DD the day, M and MM the month, MMM and MMMM its short and full name, EEE and EEEE the
    /// weekday's, YY and YYYY the year, a quoted run and any other character a literal. The names are the
    /// English ones. Null - the value stays as it is - when the value is no canonical date or the picture uses
    /// a symbol not written here (a day of the year, a weekday number, an era).</summary>
    private static string? FormatDatePicture(string picture, string value)
    {
        var day = value.Trim();
        var timeAt = day.IndexOf('T', StringComparison.Ordinal);
        if (timeAt > 0) day = day[..timeAt];
        if (!DateTime.TryParseExact(day, CanonicalDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return null;
        var text = new StringBuilder();
        for (var i = 0; i < picture.Length;)
        {
            var c = picture[i];
            if (c == '\'')
            {
                var end = picture.IndexOf('\'', i + 1);
                if (end < 0) end = picture.Length;
                text.Append(picture, i + 1, end - i - 1);
                i = end + 1;
                continue;
            }
            var run = 1;
            while (i + run < picture.Length && picture[i + run] == c) run++;
            if (!char.IsLetter(c)) text.Append(c, run);
            else if (DateSymbolFormat(c, run) is { } format) text.Append(date.ToString(format, CultureInfo.InvariantCulture));
            else return null;
            i += run;
        }
        return text.ToString();
    }

    /// <summary>The format a run of one picture symbol writes its part of the date in; null for a run that is
    /// no symbol written here.</summary>
    private static string? DateSymbolFormat(char symbol, int run) => (symbol, run) switch
    {
        ('D', 1) => "%d",
        ('D', 2) => "dd",
        ('M', 1) => "%M",
        ('M', 2) => "MM",
        ('M', 3) => "MMM",
        ('M', 4) => "MMMM",
        ('E', 3) => "ddd",
        ('E', 4) => "dddd",
        ('Y', 2) => "yy",
        ('Y', 4) => "yyyy",
        _ => null,
    };
}

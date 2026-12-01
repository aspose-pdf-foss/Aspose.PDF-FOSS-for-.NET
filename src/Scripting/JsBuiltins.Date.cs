using System.Globalization;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Scripting;

/// <summary>A Date: milliseconds since 1970-01-01T00:00:00Z (NaN for an invalid date).</summary>
internal sealed class JsDateObject : JsObject
{
    public JsDateObject(JsObject prototype, double time) : base(prototype) { Time = time; }

    public double Time { get; set; }

    public override string ClassName => "Date";
}

// Date and Date.prototype, on the specification's own day and year arithmetic (any year, not only the
// CLR DateTime's), with the local zone's offset taken from the machine's time zone.
internal sealed partial class JsEngine
{
    private const double MsPerDay = 86400000;
    private const double MsPerHour = 3600000;
    private const double MsPerMinute = 60000;
    private const double MsPerSecond = 1000;
    private const double MaxTime = 8.64e15;
    private const double DaysPerYear = 365.2425;

    private static readonly string[] DayNames = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
    private static readonly string[] MonthNames = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
    private static readonly int[] DaysBeforeMonth = { 0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334, 365 };

    /// <summary>The fields a date is made of, in the order the setters take them.</summary>
    private enum DateField { Year, Month, Day, Hours, Minutes, Seconds, Milliseconds }

    private void InstallDate()
    {
        DatePrototype = new JsObject(ObjectPrototype);
        var ctor = Constructor("Date", 7, DatePrototype, (_, _) => DateToString(NowTime()), DateConstruct);
        Method(ctor, "now", 0, (_, _) => NowTime());
        Method(ctor, "parse", 1, (_, a) => ParseDate(ToString(Arg(a, 0))));
        Method(ctor, "UTC", 7, (_, a) => TimeClip(TimeFromFields(a.Select(ToNumber).ToArray())));
        InstallDateGetters(DatePrototype);
        InstallDateSetters(DatePrototype);
        InstallDatePrinters(DatePrototype);
    }

    private void InstallDateGetters(JsObject p)
    {
        Method(p, "getTime", 0, (t, _) => ThisDate(t).Time);
        Method(p, "valueOf", 0, (t, _) => ThisDate(t).Time);
        Method(p, "getTimezoneOffset", 0, (t, _) => DateGet(t, utc: true, d => (d - LocalTime(d)) / MsPerMinute));
        Method(p, "getYear", 0, (t, _) => DateGet(t, utc: false, d => YearFromTime(d) - 1900));
        foreach (var utc in new[] { false, true })
        {
            var prefix = utc ? "getUTC" : "get";
            Method(p, prefix + "FullYear", 0, (t, _) => DateGet(t, utc, YearFromTime));
            Method(p, prefix + "Month", 0, (t, _) => DateGet(t, utc, MonthFromTime));
            Method(p, prefix + "Date", 0, (t, _) => DateGet(t, utc, DateFromTime));
            Method(p, prefix + "Day", 0, (t, _) => DateGet(t, utc, d => PositiveModulo(Math.Floor(d / MsPerDay) + 4, 7)));
            Method(p, prefix + "Hours", 0, (t, _) => DateGet(t, utc, d => Math.Floor(PositiveModulo(d, MsPerDay) / MsPerHour)));
            Method(p, prefix + "Minutes", 0, (t, _) => DateGet(t, utc, d => Math.Floor(PositiveModulo(d, MsPerHour) / MsPerMinute)));
            Method(p, prefix + "Seconds", 0, (t, _) => DateGet(t, utc, d => Math.Floor(PositiveModulo(d, MsPerMinute) / MsPerSecond)));
            Method(p, prefix + "Milliseconds", 0, (t, _) => DateGet(t, utc, d => PositiveModulo(d, MsPerSecond)));
        }
    }

    private void InstallDateSetters(JsObject p)
    {
        Method(p, "setTime", 1, (t, a) => ThisDate(t).Time = TimeClip(ToNumber(Arg(a, 0))));
        Method(p, "setYear", 1, (t, a) => DateSet(t, a, DateField.Year, 1, utc: false, twoDigitYear: true));
        foreach (var utc in new[] { false, true })
        {
            var prefix = utc ? "setUTC" : "set";
            Method(p, prefix + "FullYear", 3, (t, a) => DateSet(t, a, DateField.Year, 3, utc));
            Method(p, prefix + "Month", 2, (t, a) => DateSet(t, a, DateField.Month, 2, utc));
            Method(p, prefix + "Date", 1, (t, a) => DateSet(t, a, DateField.Day, 1, utc));
            Method(p, prefix + "Hours", 4, (t, a) => DateSet(t, a, DateField.Hours, 4, utc));
            Method(p, prefix + "Minutes", 3, (t, a) => DateSet(t, a, DateField.Minutes, 3, utc));
            Method(p, prefix + "Seconds", 2, (t, a) => DateSet(t, a, DateField.Seconds, 2, utc));
            Method(p, prefix + "Milliseconds", 1, (t, a) => DateSet(t, a, DateField.Milliseconds, 1, utc));
        }
    }

    private void InstallDatePrinters(JsObject p)
    {
        Method(p, "toString", 0, (t, _) => DateToString(ThisDate(t).Time));
        Method(p, "toDateString", 0, (t, _) => DatePrint(ThisDate(t).Time, d => DatePart(d)));
        Method(p, "toTimeString", 0, (t, _) => DatePrint(ThisDate(t).Time, d => TimePart(d) + ZonePart(d)));
        Method(p, "toISOString", 0, (t, _) => ToIsoString(ThisDate(t).Time));
        Method(p, "toUTCString", 0, (t, _) => DatePrint(ThisDate(t).Time, UtcString));
        Method(p, "toGMTString", 0, (t, _) => DatePrint(ThisDate(t).Time, UtcString));
        Method(p, "toJSON", 0, (t, _) => t is JsDateObject { Time: var time } && IsFiniteNumber(time) ? ToIsoString(time) : null);
        Method(p, "toLocaleString", 0, (t, _) => DatePrint(ThisDate(t).Time, d => LocaleDate(d) + ", " + LocaleTime(d)));
        Method(p, "toLocaleDateString", 0, (t, _) => DatePrint(ThisDate(t).Time, LocaleDate));
        Method(p, "toLocaleTimeString", 0, (t, _) => DatePrint(ThisDate(t).Time, LocaleTime));
    }

    private JsDateObject ThisDate(object? thisValue)
        => thisValue as JsDateObject ?? throw TypeError("this is not a Date object.");

    /// <summary>1970-01-01T00:00:00Z, where a date's time counts from.</summary>
    private static readonly DateTime Epoch = DateTimeOffset.FromUnixTimeMilliseconds(0).UtcDateTime;

    private static double NowTime() => Math.Floor((DateTime.UtcNow - Epoch).TotalMilliseconds);

    private object? DateConstruct(object?[] args)
    {
        double time;
        if (args.Length == 0) time = NowTime();
        else if (args.Length == 1)
        {
            var v = args[0] is JsDateObject other ? other.Time : ToPrimitive(args[0]);
            time = v is string s ? ParseDate(s) : TimeClip(ToNumber(v));
        }
        else
        {
            var fields = args.Take(7).Select(ToNumber).ToArray();
            if (IsFiniteNumber(fields[0]) && fields[0] >= 0 && fields[0] <= 99) fields[0] = 1900 + Math.Truncate(fields[0]);
            time = TimeClip(UtcFromLocal(TimeFromFields(fields)));
        }
        return new JsDateObject(DatePrototype, time);
    }

    // ---- the day and year arithmetic ----

    private static double PositiveModulo(double a, double b)
    {
        var r = a % b;
        return r < 0 ? r + b : r;
    }

    private static double DayFromYear(double y)
        => 365 * (y - 1970) + Math.Floor((y - 1969) / 4) - Math.Floor((y - 1901) / 100) + Math.Floor((y - 1601) / 400);

    private static bool IsLeapYear(double y) => (y % 4 == 0 && y % 100 != 0) || y % 400 == 0;

    private static double YearFromTime(double t)
    {
        var y = Math.Floor(t / (DaysPerYear * MsPerDay)) + 1970;
        while (DayFromYear(y) * MsPerDay > t) y--;
        while (DayFromYear(y + 1) * MsPerDay <= t) y++;
        return y;
    }

    private static (int Month, int Day) MonthAndDay(double t)
    {
        var y = YearFromTime(t);
        int dayInYear = (int)(Math.Floor(t / MsPerDay) - DayFromYear(y));
        int leap = IsLeapYear(y) ? 1 : 0;
        for (int m = 0; m < 12; m++)
        {
            int end = DaysBeforeMonth[m + 1] + (m >= 1 ? leap : 0);
            if (dayInYear < end) return (m, dayInYear - (DaysBeforeMonth[m] + (m >= 2 ? leap : 0)) + 1);
        }
        return (11, 31);
    }

    private static double MonthFromTime(double t) => MonthAndDay(t).Month;

    private static double DateFromTime(double t) => MonthAndDay(t).Day;

    /// <summary>MakeDate(MakeDay(year, month, day), MakeTime(h, m, s, ms)) from up to seven fields (the missing ones 0, the day 1).</summary>
    private static double TimeFromFields(double[] f)
    {
        double Field(int i, double fallback) => i < f.Length ? f[i] : fallback;
        var fields = new[] { Field(0, double.NaN), Field(1, 0), Field(2, 1), Field(3, 0), Field(4, 0), Field(5, 0), Field(6, 0) };
        if (fields.Any(x => !IsFiniteNumber(x))) return double.NaN;
        fields = fields.Select(Math.Truncate).ToArray();
        var year = fields[0] + Math.Floor(fields[1] / 12);
        int month = (int)PositiveModulo(fields[1], 12);
        var day = DayFromYear(year) + DaysBeforeMonth[month] + (month >= 2 && IsLeapYear(year) ? 1 : 0) + fields[2] - 1;
        var time = fields[3] * MsPerHour + fields[4] * MsPerMinute + fields[5] * MsPerSecond + fields[6];
        return day * MsPerDay + time;
    }

    private static double TimeClip(double t) => !IsFiniteNumber(t) || Math.Abs(t) > MaxTime ? double.NaN : Math.Truncate(t) + 0.0;

    /// <summary>The local zone's offset from UTC at an instant, in milliseconds (0 beyond the CLR's years).</summary>
    private static double OffsetAt(DateTime moment)
        => TimeZoneInfo.Local.GetUtcOffset(moment).TotalMilliseconds;

    private static bool InClrRange(double t) => t > -62135596800000 && t < 253402300799000;

    private static DateTime ClrUtc(double t) => Epoch.AddMilliseconds(t);

    private static double LocalTime(double t) => InClrRange(t) ? t + OffsetAt(ClrUtc(t)) : t;

    private static double UtcFromLocal(double local)
    {
        if (!IsFiniteNumber(local) || !InClrRange(local)) return local;
        var clock = DateTime.SpecifyKind(ClrUtc(local), DateTimeKind.Unspecified);
        return local - OffsetAt(clock);
    }

    private object? DateGet(object? thisValue, bool utc, Func<double, double> field)
    {
        var t = ThisDate(thisValue).Time;
        if (double.IsNaN(t)) return double.NaN;
        return field(utc ? t : LocalTime(t));
    }

    /// <summary>A setter: the arguments replace <paramref name="count"/> fields from <paramref name="first"/> on.</summary>
    private object? DateSet(object? thisValue, object?[] args, DateField first, int count, bool utc, bool twoDigitYear = false)
    {
        var date = ThisDate(thisValue);
        var t = date.Time;
        if (double.IsNaN(t) && first != DateField.Year) return double.NaN;
        if (double.IsNaN(t)) t = 0;
        else if (!utc) t = LocalTime(t);
        var (month, day) = MonthAndDay(t);
        var fields = new[]
        {
            YearFromTime(t), month, day, Math.Floor(PositiveModulo(t, MsPerDay) / MsPerHour),
            Math.Floor(PositiveModulo(t, MsPerHour) / MsPerMinute), Math.Floor(PositiveModulo(t, MsPerMinute) / MsPerSecond), PositiveModulo(t, MsPerSecond),
        };
        int n = Math.Max(Math.Min(args.Length, count), 1);
        for (int i = 0; i < n; i++) fields[(int)first + i] = ToNumber(Arg(args, i));
        if (twoDigitYear && IsFiniteNumber(fields[0]) && fields[0] >= 0 && fields[0] <= 99) fields[0] = 1900 + Math.Truncate(fields[0]);
        var time = TimeFromFields(fields);
        date.Time = TimeClip(utc ? time : UtcFromLocal(time));
        return date.Time;
    }

    // ---- printing and parsing ----

    private static string DatePrint(double t, Func<double, string> print) => double.IsNaN(t) ? "Invalid Date" : print(t);

    private static string DateToString(double t) => DatePrint(t, d => DatePart(d) + " " + TimePart(d) + ZonePart(d));

    private static string YearText(double y) => y >= 0 ? Pad((int)y, 4) : "-" + Pad((int)-y, 6);

    private static string DatePart(double utc)
    {
        var t = LocalTime(utc);
        var (month, day) = MonthAndDay(t);
        return DayNames[(int)PositiveModulo(Math.Floor(t / MsPerDay) + 4, 7)] + " " + MonthNames[month] + " " + Pad(day, 2) + " " + YearText(YearFromTime(t));
    }

    private static string TimePart(double utc) => ClockText(LocalTime(utc));

    private static string ClockText(double t)
        => Pad((int)(PositiveModulo(t, MsPerDay) / MsPerHour), 2) + ":" + Pad((int)(PositiveModulo(t, MsPerHour) / MsPerMinute), 2)
            + ":" + Pad((int)(PositiveModulo(t, MsPerMinute) / MsPerSecond), 2);

    private static string ZonePart(double utc)
    {
        int minutes = (int)Math.Round((LocalTime(utc) - utc) / MsPerMinute);
        var zone = TimeZoneInfo.Local;
        var name = InClrRange(utc) && zone.IsDaylightSavingTime(ClrUtc(utc)) ? zone.DaylightName : zone.StandardName;
        return " GMT" + (minutes < 0 ? "-" : "+") + Pad(Math.Abs(minutes) / 60, 2) + Pad(Math.Abs(minutes) % 60, 2) + " (" + name + ")";
    }

    private static string UtcString(double t)
    {
        var (month, day) = MonthAndDay(t);
        return DayNames[(int)PositiveModulo(Math.Floor(t / MsPerDay) + 4, 7)] + ", " + Pad(day, 2) + " " + MonthNames[month] + " "
            + YearText(YearFromTime(t)) + " " + ClockText(t) + " GMT";
    }

    private string ToIsoString(double t)
    {
        if (double.IsNaN(t)) throw RangeError("Invalid time value");
        var y = YearFromTime(t);
        var (month, day) = MonthAndDay(t);
        string year;
        if (y >= 0 && y <= 9999) year = Pad((int)y, 4);
        else year = (y < 0 ? "-" : "+") + Pad((int)Math.Abs(y), 6);
        return year + "-" + Pad(month + 1, 2) + "-" + Pad(day, 2) + "T" + ClockText(t) + "." + Pad((int)PositiveModulo(t, MsPerSecond), 3) + "Z";
    }

    /// <summary>The en-US forms the browsers print by default: 11/27/2026 and 10:05:00 AM.</summary>
    private static string LocaleDate(double utc)
    {
        var t = LocalTime(utc);
        var (month, day) = MonthAndDay(t);
        return (month + 1).ToString(CultureInfo.InvariantCulture) + "/" + day.ToString(CultureInfo.InvariantCulture) + "/" + YearFromTime(t).ToString(CultureInfo.InvariantCulture);
    }

    private static string LocaleTime(double utc)
    {
        var t = LocalTime(utc);
        int hours = (int)(PositiveModulo(t, MsPerDay) / MsPerHour);
        int clock = hours % 12 == 0 ? 12 : hours % 12;
        return clock.ToString(CultureInfo.InvariantCulture) + ":" + Pad((int)(PositiveModulo(t, MsPerHour) / MsPerMinute), 2) + ":"
            + Pad((int)(PositiveModulo(t, MsPerMinute) / MsPerSecond), 2) + (hours < 12 ? " AM" : " PM");
    }

    /// <summary>Date.parse: the ISO format (a date alone is UTC, a date and time without an offset local), then the
    /// forms toString and toUTCString print and the usual month-name and slash forms.</summary>
    internal static double ParseDate(string s)
    {
        s = s.Trim();
        var iso = ParseIsoDate(s);
        if (iso is not null) return iso.Value;
        var text = Regex.Replace(s, @"\([^)]*\)", "", RegexOptions.None, RegexLimits.Timeout);
        text = Regex.Replace(text, @"^(Sun|Mon|Tue|Wed|Thu|Fri|Sat)[a-z]*,?\s*", "", RegexOptions.IgnoreCase, RegexLimits.Timeout);
        text = Regex.Replace(text, @"\s*(?:GMT|UTC|Z)\s*([+-]\d\d):?(\d\d)", " $1:$2", RegexOptions.None, RegexLimits.Timeout);
        bool hasZone = Regex.IsMatch(text, @"(\s(GMT|UTC)$)|([+-]\d\d:\d\d$)", RegexOptions.None, RegexLimits.Timeout);
        text = Regex.Replace(text, @"\s(GMT|UTC)$", " +00:00", RegexOptions.None, RegexLimits.Timeout).Trim();
        var style = hasZone ? DateTimeStyles.AllowWhiteSpaces : DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeLocal;
        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, style, out var parsed)) return double.NaN;
        return (parsed.UtcDateTime - ClrUtc(0)).TotalMilliseconds;
    }

    private static double? ParseIsoDate(string s)
    {
        var m = Regex.Match(s,
            @"^([+-]\d{6}|\d{4})(?:-(\d\d)(?:-(\d\d))?)?(?:T(\d\d):(\d\d)(?::(\d\d)(?:\.(\d{1,9}))?)?(Z|[+-]\d\d:\d\d)?)?$",
            RegexOptions.None, RegexLimits.Timeout);
        if (!m.Success) return null;
        double Group(int g, double fallback) => m.Groups[g].Success ? double.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture) : fallback;
        var fraction = m.Groups[7].Success ? double.Parse("0." + m.Groups[7].Value, CultureInfo.InvariantCulture) * MsPerSecond : 0;
        var fields = new[] { Group(1, 0), Group(2, 1) - 1, Group(3, 1), Group(4, 0), Group(5, 0), Group(6, 0), Math.Floor(fraction) };
        if (fields[1] > 11 || fields[2] > 31 || fields[3] > 24 || fields[4] > 59 || fields[5] > 59) return double.NaN;
        var time = TimeFromFields(fields);
        var zone = m.Groups[8].Value;
        if (zone.Length == 0) return TimeClip(m.Groups[4].Success ? UtcFromLocal(time) : time);
        if (zone == "Z") return TimeClip(time);
        int sign = zone[0] == '-' ? -1 : 1;
        var offset = (int.Parse(zone.Substring(1, 2), CultureInfo.InvariantCulture) * 60 + int.Parse(zone.Substring(4, 2), CultureInfo.InvariantCulture)) * MsPerMinute;
        return TimeClip(time - sign * offset);
    }
}

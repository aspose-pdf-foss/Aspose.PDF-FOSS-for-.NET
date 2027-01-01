using System.Globalization;
using System.Text;

// JavaScript compares numbers exactly (0.1 + 0.2 !== 0.3 is the language): no tolerance belongs here.
#pragma warning disable S1244

namespace Aspose.Pdf.Scripting;

// The language's conversions and operators, as the ECMAScript specification defines them.
internal sealed partial class JsEngine
{
    private const double TwoTo32 = 4294967296.0;

    /// <summary>Numbers this large or larger (and this small or smaller) print in exponent form.</summary>
    private const int MaxFixedExponent = 21;
    private const int MinFixedExponent = -6;

    public static bool ToBoolean(object? value) => value switch
    {
        bool b => b,
        double d => d != 0 && !double.IsNaN(d),
        string s => s.Length > 0,
        null or JsUndefined => false,
        _ => true,
    };

    public static string TypeOf(object? value) => value switch
    {
        JsUndefined => "undefined",
        null => "object",
        bool => "boolean",
        double => "number",
        string => "string",
        JsSymbol => "symbol",
        JsFunction => "function",
        _ => "object",
    };

    /// <summary>A CLR value from a host as an engine value: every number a double, a char a string.</summary>
    public static object? FromClr(object? value) => value switch
    {
        null or JsUndefined or bool or double or string or JsObject => value,
        char c => c.ToString(),
        IConvertible number when number.GetTypeCode() is >= TypeCode.SByte and <= TypeCode.Decimal
            => number.ToDouble(CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    public object? ToPrimitive(object? value, string hint = "default")
    {
        if (value is not JsObject o) return value;
        if (o is JsPrimitiveObject boxed) return boxed.Primitive;
        if (o.Get(ToPrimitiveSymbol.Key) is JsFunction own)
        {
            return own.Call(o, new object?[] { hint }) is var primitive and not JsObject
                ? primitive
                : throw TypeError("Cannot convert object to primitive value");
        }
        bool stringFirst = hint == "string" || (hint == "default" && o is JsDateObject);
        foreach (var name in stringFirst ? new[] { "toString", "valueOf" } : new[] { "valueOf", "toString" })
        {
            if (o.Get(name) is not JsFunction f) continue;
            var result = f.Call(o, Array.Empty<object?>());
            if (result is not JsObject) return result;
        }
        throw TypeError("Cannot convert object to primitive value");
    }

    public double ToNumber(object? value) => value switch
    {
        double d => d,
        JsUndefined => double.NaN,
        null => 0,
        bool b => b ? 1 : 0,
        string s => StringToNumber(s),
        JsSymbol => throw TypeError("Cannot convert a Symbol value to a number"),
        JsObject => ToNumber(ToPrimitive(value, "number")),
        _ => ToNumber(FromClr(value)),
    };

    public string ToString(object? value) => value switch
    {
        string s => s,
        double d => NumberToString(d),
        bool b => b ? "true" : "false",
        null => "null",
        JsUndefined => "undefined",
        JsSymbol => throw TypeError("Cannot convert a Symbol value to a string"),
        JsObject => ToString(ToPrimitive(value, "string")),
        _ => ToString(FromClr(value)),
    };

    public int ToInt32(object? value) => ToInt32(ToNumber(value));

    public static int ToInt32(double d) => unchecked((int)ToUint32(d));

    public uint ToUint32(object? value) => ToUint32(ToNumber(value));

    public static uint ToUint32(double d)
    {
        // (a whole number an int holds - a byte, an index, a flag word - needs no division)
        if (d >= int.MinValue && d <= int.MaxValue && (int)d == d) return unchecked((uint)(int)d);
        if (double.IsNaN(d) || double.IsInfinity(d)) return 0;
        double m = Math.Truncate(d) % TwoTo32;
        if (m < 0) m += TwoTo32;
        return (uint)m;
    }

    /// <summary>ToIntegerOrInfinity: NaN is 0, the rest truncated.</summary>
    public double ToInteger(object? value)
    {
        var d = ToNumber(value);
        return double.IsNaN(d) ? 0 : Math.Truncate(d);
    }

    public static bool StrictEquals(object? a, object? b) => (a, b) switch
    {
        (double x, double y) => x == y,
        (string x, string y) => string.Equals(x, y, StringComparison.Ordinal),
        (bool x, bool y) => x == y,
        (JsUndefined, JsUndefined) or (null, null) => true,
        (JsObject x, JsObject y) => ReferenceEquals(x, y),
        (JsSymbol x, JsSymbol y) => ReferenceEquals(x, y),
        _ => false,
    };

    /// <summary>The equality of includes and Map keys: NaN equals NaN.</summary>
    public static bool SameValueZero(object? a, object? b)
        => (a is double x && b is double y && double.IsNaN(x) && double.IsNaN(y)) || StrictEquals(a, b);

    public bool LooseEquals(object? a, object? b)
    {
        while (true)
        {
            if (a is null or JsUndefined) return b is null or JsUndefined;
            if (b is null or JsUndefined) return false;
            if (a.GetType() == b.GetType() || (a is JsObject && b is JsObject)) return StrictEquals(a, b);
            switch (a, b)
            {
                case (string, double) or (bool, _): a = ToNumber(a); continue;
                case (double, string) or (_, bool): b = ToNumber(b); continue;
                case (JsObject, double or string or JsSymbol): a = ToPrimitive(a); continue;
                case (double or string or JsSymbol, JsObject): b = ToPrimitive(b); continue;
                default: return false;
            }
        }
    }

    public object? Binary(JsBinaryOp op, object? l, object? r)
    {
        if (l is double x && r is double y && NumericBinary(op, x, y) is { } fast) return fast;
        switch (op)
        {
            case JsBinaryOp.Add: return Add(l, r);
            case JsBinaryOp.Equal: return JsBoolean.Of(LooseEquals(l, r));
            case JsBinaryOp.NotEqual: return JsBoolean.Of(!LooseEquals(l, r));
            case JsBinaryOp.StrictEqual: return JsBoolean.Of(StrictEquals(l, r));
            case JsBinaryOp.StrictNotEqual: return JsBoolean.Of(!StrictEquals(l, r));
            case JsBinaryOp.Less: return JsBoolean.Of(LessThan(l, r) == true);
            case JsBinaryOp.Greater: return JsBoolean.Of(LessThan(r, l) == true);
            case JsBinaryOp.LessEqual: return JsBoolean.Of(LessThan(r, l) == false);
            case JsBinaryOp.GreaterEqual: return JsBoolean.Of(LessThan(l, r) == false);
            case JsBinaryOp.In:
                if (r is not JsObject o) throw TypeError("Cannot use 'in' operator to search for '" + ToString(l) + "' in " + ToString(r));
                return JsBoolean.Of(o.HasProperty(ToPropertyKey(l)));
            case JsBinaryOp.InstanceOf: return JsBoolean.Of(InstanceOf(l, r));
            default: return NumericBinary(op, ToNumber(l), ToNumber(r));
        }
    }

    /// <summary>The operators that only ever work on numbers; null for the others.</summary>
    private static object? NumericBinary(JsBinaryOp op, double x, double y) => op switch
    {
        JsBinaryOp.Add => x + y,
        JsBinaryOp.Subtract => x - y,
        JsBinaryOp.Multiply => x * y,
        JsBinaryOp.Divide => x / y,
        JsBinaryOp.Modulo => x % y,
        JsBinaryOp.Power => Power(x, y),
        JsBinaryOp.ShiftLeft => (double)(ToInt32(x) << (int)(ToUint32(y) & 31)),
        JsBinaryOp.ShiftRight => (double)(ToInt32(x) >> (int)(ToUint32(y) & 31)),
        JsBinaryOp.ShiftRightUnsigned => (double)(ToUint32(x) >> (int)(ToUint32(y) & 31)),
        JsBinaryOp.BitAnd => (double)(ToInt32(x) & ToInt32(y)),
        JsBinaryOp.BitOr => (double)(ToInt32(x) | ToInt32(y)),
        JsBinaryOp.BitXor => (double)(ToInt32(x) ^ ToInt32(y)),
        JsBinaryOp.Less => JsBoolean.Of(x < y),
        JsBinaryOp.Greater => JsBoolean.Of(x > y),
        JsBinaryOp.LessEqual => JsBoolean.Of(x <= y),
        JsBinaryOp.GreaterEqual => JsBoolean.Of(x >= y),
        JsBinaryOp.Equal or JsBinaryOp.StrictEqual => JsBoolean.Of(x == y),
        JsBinaryOp.NotEqual or JsBinaryOp.StrictNotEqual => JsBoolean.Of(x != y),
        _ => null,
    };

    /// <summary>x ** y; unlike Math.Pow, 1 ** NaN and 1 ** Infinity are NaN.</summary>
    internal static double Power(double x, double y)
    {
        if (double.IsNaN(y) || (Math.Abs(x) == 1 && double.IsInfinity(y))) return double.NaN;
        return Math.Pow(x, y);
    }

    private object? Add(object? l, object? r)
    {
        if (l is string a && r is string b) return Concat(a, b);
        var pl = ToPrimitive(l);
        var pr = ToPrimitive(r);
        if (pl is string || pr is string) return Concat(ToString(pl), ToString(pr));
        return ToNumber(pl) + ToNumber(pr);
    }

    internal string Concat(string a, string b)
    {
        CheckStringLength(a.Length + b.Length);
        return a + b;
    }

    /// <summary>a &lt; b; null when either side is NaN (every comparison is false then).</summary>
    private bool? LessThan(object? a, object? b)
    {
        var pa = ToPrimitive(a, "number");
        var pb = ToPrimitive(b, "number");
        if (pa is string sa && pb is string sb) return string.CompareOrdinal(sa, sb) < 0;
        double x = ToNumber(pa), y = ToNumber(pb);
        if (double.IsNaN(x) || double.IsNaN(y)) return null;
        return x < y;
    }

    internal bool InstanceOf(object? value, object? type)
    {
        if (HasInstanceKeyed && type is JsObject asked && asked.Get(HasInstanceSymbol.Key) is JsFunction answer
            && !ReferenceEquals(answer, OrdinaryHasInstance))
            return ToBoolean(answer.Call(type, new[] { value }));
        if (type is not JsFunction) throw TypeError("Right-hand side of 'instanceof' is not callable");
        return IsInstanceOf(value, type);
    }

    /// <summary>What instanceof answers for a function with no answer of its own: whether the function's
    /// prototype stands among the value's prototypes. Nothing is an instance of what is no function.</summary>
    private bool IsInstanceOf(object? value, object? type)
    {
        if (type is not JsFunction f) return false;
        while (f is JsBoundFunction bound) f = bound.Target;
        if (value is not JsObject o) return false;
        if (f.Get("prototype") is not JsObject prototype) throw TypeError("Function has non-object prototype in instanceof check");
        for (var p = o.Prototype; p is not null; p = p.Prototype)
        {
            if (ReferenceEquals(p, prototype)) return true;
        }
        return false;
    }

    // ---- numbers and strings ----

    /// <summary>Number::toString: the shortest digits that read back as the number, in fixed or exponent form.</summary>
    public static string NumberToString(double d)
    {
        if (double.IsNaN(d)) return "NaN";
        if (d == 0) return "0";
        if (double.IsInfinity(d)) return d > 0 ? "Infinity" : "-Infinity";
        if (d < 0) return "-" + NumberToString(-d);
        var (digits, n) = ShortestDigits(d);
        int k = digits.Length;
        if (k <= n && n <= MaxFixedExponent) return digits + new string('0', n - k);
        if (0 < n && n <= MaxFixedExponent) return digits.Substring(0, n) + "." + digits.Substring(n);
        if (MinFixedExponent < n && n <= 0) return "0." + new string('0', -n) + digits;
        int e = n - 1;
        var exponent = (e < 0 ? "e-" : "e+") + Math.Abs(e).ToString(CultureInfo.InvariantCulture);
        return k == 1 ? digits + exponent : digits.Substring(0, 1) + "." + digits.Substring(1) + exponent;
    }

    /// <summary>The digits of a positive number (no leading or trailing zeros) and n, where the number is 0.digits x 10^n.</summary>
    private static (string Digits, int N) ShortestDigits(double d)
    {
        var r = d.ToString("R", CultureInfo.InvariantCulture);
        int exponent = 0;
        int e = r.IndexOfAny(new[] { 'E', 'e' });
        if (e >= 0)
        {
            exponent = int.Parse(r.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            r = r.Substring(0, e);
        }
        int point = r.IndexOf('.');
        var all = point < 0 ? r : r.Remove(point, 1);
        int n = (point < 0 ? r.Length : point) + exponent;
        int lead = 0;
        while (lead < all.Length - 1 && all[lead] == '0') lead++;
        all = all.Substring(lead).TrimEnd('0');
        return (all.Length == 0 ? "0" : all, n - lead);
    }

    private static bool IsJsSpace(char c) => char.IsWhiteSpace(c) || c == '\uFEFF';

    internal static string TrimJs(string s)
    {
        int start = 0, end = s.Length;
        while (start < end && IsJsSpace(s[start])) start++;
        while (end > start && IsJsSpace(s[end - 1])) end--;
        return s.Substring(start, end - start);
    }

    /// <summary>ToNumber of a string: a decimal, hex, octal or binary literal between spaces; NaN otherwise.</summary>
    public static double StringToNumber(string s)
    {
        s = TrimJs(s);
        if (s.Length == 0) return 0;
        if (s is "Infinity" or "+Infinity") return double.PositiveInfinity;
        if (s == "-Infinity") return double.NegativeInfinity;
        if (s.Length > 2 && s[0] == '0' && char.ToLowerInvariant(s[1]) is 'x' or 'o' or 'b')
        {
            int radix = char.ToLowerInvariant(s[1]) switch { 'x' => 16, 'o' => 8, _ => 2 };
            return ParseRadixDigits(s.Substring(2), radix);
        }
        return DecimalLiteralLength(s, 0) == s.Length ? ParseDecimal(s) : double.NaN;
    }

    private static double ParseRadixDigits(string digits, int radix)
    {
        double value = 0;
        foreach (var c in digits)
        {
            int d = DigitValue(c);
            if (d < 0 || d >= radix) return double.NaN;
            value = value * radix + d;
        }
        return value;
    }

    internal static int DigitValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'z' => c - 'a' + 10,
        >= 'A' and <= 'Z' => c - 'A' + 10,
        _ => -1,
    };

    /// <summary>How many characters from <paramref name="start"/> form a decimal literal (sign, digits,
    /// point, exponent); 0 when none do.</summary>
    internal static int DecimalLiteralLength(string s, int start)
    {
        int i = start;
        if (i < s.Length && s[i] is '+' or '-') i++;
        int digits = 0;
        while (i < s.Length && char.IsDigit(s[i])) { i++; digits++; }
        if (i < s.Length && s[i] == '.')
        {
            i++;
            while (i < s.Length && char.IsDigit(s[i])) { i++; digits++; }
        }
        if (digits == 0) return 0;
        if (i < s.Length && s[i] is 'e' or 'E')
        {
            int j = i + 1;
            if (j < s.Length && s[j] is '+' or '-') j++;
            if (j < s.Length && char.IsDigit(s[j]))
            {
                while (j < s.Length && char.IsDigit(s[j])) j++;
                i = j;
            }
        }
        return i - start;
    }

    /// <summary>A decimal literal's value; one too large for a double is an infinity (an old runtime's parse refuses it).</summary>
    internal static double ParseDecimal(string literal)
    {
        if (double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return value;
        return literal.StartsWith("-", StringComparison.Ordinal) ? double.NegativeInfinity : double.PositiveInfinity;
    }

    /// <summary>Number.prototype.toString(radix) for a radix other than 10.</summary>
    internal static string NumberToString(double d, int radix)
    {
        if (double.IsNaN(d) || double.IsInfinity(d) || d == 0) return NumberToString(d);
        const string Alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";
        const int MaxRadixFractionDigits = 52;
        bool negative = d < 0;
        d = Math.Abs(d);
        double whole = Math.Floor(d), fraction = d - whole;
        var sb = new StringBuilder();
        do
        {
            sb.Insert(0, Alphabet[(int)(whole % radix)]);
            whole = Math.Floor(whole / radix);
        } while (whole > 0);
        if (fraction > 0)
        {
            sb.Append('.');
            for (int n = 0; n < MaxRadixFractionDigits && fraction > 0; n++)
            {
                fraction *= radix;
                int digit = (int)fraction;
                sb.Append(Alphabet[digit]);
                fraction -= digit;
            }
        }
        return negative ? "-" + sb : sb.ToString();
    }
}

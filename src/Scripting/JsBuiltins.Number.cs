using System.Globalization;
using System.Numerics;

// JavaScript compares numbers exactly (0.1 + 0.2 !== 0.3 is the language): no tolerance belongs here.
#pragma warning disable S1244

namespace Aspose.Pdf.Scripting;

// Number, Number.prototype and Math. toFixed, toPrecision and toExponential round the number's exact
// binary value, half up, as the language defines them (a CLR format string rounds a 15-digit image of it).
internal sealed partial class JsEngine
{
    private const int MaxFractionDigits = 100;
    private const double MaxSafeInteger = 9007199254740991;

    /// <summary>The magnitude from which toFixed prints the number as toString does.</summary>
    private const double FixedLimit = 1e21;

    /// <summary>Below this magnitude expm1 and log1p use their series, where exp and log lose the digits.</summary>
    private const double SeriesLimit = 1e-5;

    /// <summary>Math.random draws from a fixed seed: a document converted twice comes out the same.</summary>
    private const int RandomSeed = 20261127;

    private readonly Random _random = new(RandomSeed);

    private void InstallNumber()
    {
        NumberPrototype = new JsPrimitiveObject(ObjectPrototype, 0.0, "Number");
        var ctor = Constructor("Number", 1, NumberPrototype, (_, a) => a.Length == 0 ? 0.0 : ToNumber(a[0]),
            a => new JsPrimitiveObject(NumberPrototype, a.Length == 0 ? 0.0 : ToNumber(a[0]), "Number"));
        ctor.DefineHidden("MAX_VALUE", double.MaxValue);
        ctor.DefineHidden("MIN_VALUE", double.Epsilon);
        ctor.DefineHidden("EPSILON", Math.Pow(2, -52));
        ctor.DefineHidden("MAX_SAFE_INTEGER", MaxSafeInteger);
        ctor.DefineHidden("MIN_SAFE_INTEGER", -MaxSafeInteger);
        ctor.DefineHidden("NaN", double.NaN);
        ctor.DefineHidden("POSITIVE_INFINITY", double.PositiveInfinity);
        ctor.DefineHidden("NEGATIVE_INFINITY", double.NegativeInfinity);
        Method(ctor, "isNaN", 1, (_, a) => Arg(a, 0) is double d && double.IsNaN(d));
        Method(ctor, "isFinite", 1, (_, a) => Arg(a, 0) is double d && IsFiniteNumber(d));
        Method(ctor, "isInteger", 1, (_, a) => Arg(a, 0) is double d && IsFiniteNumber(d) && d == Math.Floor(d));
        Method(ctor, "isSafeInteger", 1, (_, a) => Arg(a, 0) is double d && d == Math.Floor(d) && Math.Abs(d) <= MaxSafeInteger);
        Method(ctor, "parseFloat", 1, (_, a) => ParseFloat(ToString(Arg(a, 0))));
        Method(ctor, "parseInt", 2, (_, a) => ParseInt(ToString(Arg(a, 0)), ToInt32(Arg(a, 1))));
        var p = NumberPrototype;
        Method(p, "toString", 1, NumberToStringMethod);
        Method(p, "toLocaleString", 0, (t, _) => NumberToString(ThisNumber(t)));
        Method(p, "valueOf", 0, (t, _) => ThisNumber(t));
        Method(p, "toFixed", 1, (t, a) => ToFixed(ThisNumber(t), FractionDigits(Arg(a, 0), 0)));
        Method(p, "toExponential", 1, NumberToExponential);
        Method(p, "toPrecision", 1, NumberToPrecision);
    }

    private double ThisNumber(object? thisValue) => thisValue switch
    {
        double d => d,
        JsPrimitiveObject { Primitive: double d } => d,
        _ => throw TypeError("Number.prototype method called on a value that is not a number"),
    };

    private int FractionDigits(object? value, int min)
    {
        var f = ToInteger(value);
        if (f < min || f > MaxFractionDigits) throw RangeError("The number of digits must be between " + min + " and " + MaxFractionDigits);
        return (int)f;
    }

    private object? NumberToStringMethod(object? thisValue, object?[] args)
    {
        var d = ThisNumber(thisValue);
        int radix = Arg(args, 0) is JsUndefined ? 10 : (int)ToInteger(Arg(args, 0));
        if (radix < 2 || radix > 36) throw RangeError("toString() radix must be between 2 and 36");
        return radix == 10 ? NumberToString(d) : NumberToString(d, radix);
    }

    /// <summary>The exact value of a finite, non-negative double as numerator over a power-of-two denominator.</summary>
    private static (BigInteger Num, BigInteger Den) ExactRational(double d)
    {
        const int MantissaBits = 52;
        const int ExponentBias = 1075;
        long bits = BitConverter.DoubleToInt64Bits(d);
        int exponent = (int)((bits >> MantissaBits) & 0x7FF);
        long mantissa = bits & ((1L << MantissaBits) - 1);
        if (exponent == 0) exponent = 1;
        else mantissa |= 1L << MantissaBits;
        exponent -= ExponentBias;
        return exponent >= 0
            ? (new BigInteger(mantissa) << exponent, BigInteger.One)
            : (new BigInteger(mantissa), BigInteger.One << -exponent);
    }

    /// <summary>The number times 10^scale, rounded half up to an integer.</summary>
    private static BigInteger ScaledRound(double d, int scale)
    {
        var (num, den) = ExactRational(d);
        if (scale >= 0) num *= BigInteger.Pow(10, scale);
        else den *= BigInteger.Pow(10, -scale);
        var q = BigInteger.DivRem(num, den, out var r);
        return r * 2 >= den ? q + 1 : q;
    }

    internal static string ToFixed(double x, int digits)
    {
        if (double.IsNaN(x)) return "NaN";
        if (Math.Abs(x) >= FixedLimit || double.IsInfinity(x)) return NumberToString(x);
        var text = ScaledRound(Math.Abs(x), digits).ToString(CultureInfo.InvariantCulture);
        if (digits > 0)
        {
            text = text.PadLeft(digits + 1, '0');
            text = text.Substring(0, text.Length - digits) + "." + text.Substring(text.Length - digits);
        }
        return x < 0 ? "-" + text : text;
    }

    /// <summary>Exactly <paramref name="precision"/> digits of a positive number and the power of ten of the first one.</summary>
    private static (string Digits, int Exponent) DigitsAt(double x, int precision)
    {
        int e = (int)Math.Floor(Math.Log10(x));
        var upper = BigInteger.Pow(10, precision);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var n = ScaledRound(x, precision - 1 - e);
            if (n >= upper) { e++; continue; }
            if (n < upper / 10) { e--; continue; }
            return (n.ToString(CultureInfo.InvariantCulture), e);
        }
        return (ScaledRound(x, precision - 1 - e).ToString(CultureInfo.InvariantCulture).Substring(0, precision), e);
    }

    private static string Exponential(string digits, int e)
    {
        var mantissa = digits.Length == 1 ? digits : digits.Substring(0, 1) + "." + digits.Substring(1);
        return mantissa + (e < 0 ? "e-" : "e+") + Math.Abs(e).ToString(CultureInfo.InvariantCulture);
    }

    private object? NumberToExponential(object? thisValue, object?[] args)
    {
        var x = ThisNumber(thisValue);
        if (!IsFiniteNumber(x)) return NumberToString(x);
        string sign = x < 0 ? "-" : "";
        x = Math.Abs(x);
        if (Arg(args, 0) is JsUndefined)
        {
            if (x == 0) return sign + "0e+0";
            var (shortest, n) = ShortestDigits(x);
            return sign + Exponential(shortest, n - 1);
        }
        int f = FractionDigits(Arg(args, 0), 0);
        if (x == 0) return sign + Exponential(new string('0', f + 1), 0);
        var (digits, e) = DigitsAt(x, f + 1);
        return sign + Exponential(digits, e);
    }

    private object? NumberToPrecision(object? thisValue, object?[] args)
    {
        var x = ThisNumber(thisValue);
        if (Arg(args, 0) is JsUndefined || !IsFiniteNumber(x)) return NumberToString(x);
        int p = FractionDigits(Arg(args, 0), 1);
        string sign = x < 0 ? "-" : "";
        x = Math.Abs(x);
        if (x == 0) return sign + (p == 1 ? "0" : "0." + new string('0', p - 1));
        var (digits, e) = DigitsAt(x, p);
        if (e < -6 || e >= p) return sign + Exponential(digits, e);
        if (e >= 0) return sign + digits.Substring(0, e + 1) + (p > e + 1 ? "." + digits.Substring(e + 1) : "");
        return sign + "0." + new string('0', -e - 1) + digits;
    }

    // ---- Math ----

    private void InstallMath()
    {
        var math = NewObject();
        Global.DefineHidden("Math", math);
        math.DefineHidden("PI", Math.PI);
        math.DefineHidden("E", Math.E);
        math.DefineHidden("LN2", Math.Log(2));
        math.DefineHidden("LN10", Math.Log(10));
        math.DefineHidden("LOG2E", 1 / Math.Log(2));
        math.DefineHidden("LOG10E", 1 / Math.Log(10));
        math.DefineHidden("SQRT2", Math.Sqrt(2));
        math.DefineHidden("SQRT1_2", Math.Sqrt(0.5));
        MathFunction(math, "abs", Math.Abs);
        MathFunction(math, "acos", Math.Acos);
        MathFunction(math, "asin", Math.Asin);
        MathFunction(math, "atan", Math.Atan);
        MathFunction(math, "ceil", Math.Ceiling);
        MathFunction(math, "cos", Math.Cos);
        MathFunction(math, "cosh", Math.Cosh);
        MathFunction(math, "exp", Math.Exp);
        MathFunction(math, "floor", Math.Floor);
        MathFunction(math, "log", Math.Log);
        MathFunction(math, "log10", Math.Log10);
        MathFunction(math, "sin", Math.Sin);
        MathFunction(math, "sinh", Math.Sinh);
        MathFunction(math, "sqrt", Math.Sqrt);
        MathFunction(math, "tan", Math.Tan);
        MathFunction(math, "tanh", Math.Tanh);
        MathFunction(math, "trunc", Math.Truncate);
        InstallMathExtras(math);
    }

    private void InstallMathExtras(JsObject math)
    {
        MathFunction(math, "round", RoundHalfUp);
        MathFunction(math, "sign", x => double.IsNaN(x) || x == 0 ? x : Math.Sign(x));
        MathFunction(math, "cbrt", x => Math.Sign(x) * Math.Pow(Math.Abs(x), 1.0 / 3));
        MathFunction(math, "log2", x => Math.Log(x) / Math.Log(2));
        MathFunction(math, "log1p", x => Math.Abs(x) < SeriesLimit ? x - x * x / 2 : Math.Log(1 + x));
        MathFunction(math, "expm1", x => Math.Abs(x) < SeriesLimit ? x + x * x / 2 : Math.Exp(x) - 1);
        MathFunction(math, "acosh", x => Math.Log(x + Math.Sqrt(x * x - 1)));
        MathFunction(math, "asinh", x => x == 0 ? x : Math.Sign(x) * Math.Log(Math.Abs(x) + Math.Sqrt(x * x + 1)));
        MathFunction(math, "atanh", x => 0.5 * Math.Log((1 + x) / (1 - x)));
        MathFunction(math, "fround", x => (float)x);
        Method(math, "atan2", 2, (_, a) => Math.Atan2(ToNumber(Arg(a, 0)), ToNumber(Arg(a, 1))));
        Method(math, "pow", 2, (_, a) => Power(ToNumber(Arg(a, 0)), ToNumber(Arg(a, 1))));
        Method(math, "max", 2, (_, a) => MinMax(a, max: true));
        Method(math, "min", 2, (_, a) => MinMax(a, max: false));
        Method(math, "hypot", 2, (_, a) => Math.Sqrt(a.Select(ToNumber).Sum(x => x * x)));
        Method(math, "random", 0, (_, _) => _random.NextDouble());
    }

    private void MathFunction(JsObject math, string name, Func<double, double> f) => Method(math, name, 1, (_, a) => f(ToNumber(Arg(a, 0))));

    /// <summary>Math.round: halves go up (toward +Infinity), and a negative number rounding to zero stays -0.</summary>
    private static double RoundHalfUp(double x)
    {
        if (!IsFiniteNumber(x)) return x;
        var r = Math.Floor(x);
        if (x - r >= 0.5) r += 1;
        return r == 0 && x < 0 ? -0.0 : r;
    }

    private object? MinMax(object?[] args, bool max)
    {
        double result = max ? double.NegativeInfinity : double.PositiveInfinity;
        foreach (var arg in args)
        {
            var x = ToNumber(arg);
            if (double.IsNaN(x)) return double.NaN;
            if (max ? x > result || (x == 0 && result == 0 && !IsNegativeZero(x)) : x < result || (x == 0 && result == 0 && IsNegativeZero(x))) result = x;
        }
        return result;
    }

    internal static bool IsNegativeZero(double x) => x == 0 && BitConverter.DoubleToInt64Bits(x) < 0;

    /// <summary>An integer printed with leading zeros to a width (the date printers).</summary>
    internal static string Pad(int value, int width) => value.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
}

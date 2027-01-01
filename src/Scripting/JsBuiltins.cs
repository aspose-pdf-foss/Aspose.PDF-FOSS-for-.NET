using System.Text;

namespace Aspose.Pdf.Scripting;

// The global object's built-ins: Object, Function, Boolean, the error types and the global functions.
internal sealed partial class JsEngine
{
    private static readonly string[] ErrorTypes = { "TypeError", "RangeError", "SyntaxError", "ReferenceError", "EvalError", "URIError" };

    /// <summary>The characters encodeURIComponent leaves as they are; encodeURI also leaves the reserved ones.</summary>
    private const string UriUnreserved = "-_.!~*'()";
    private const string UriReserved = ";/?:@&=+$,#";

    /// <summary>The characters escape() leaves as they are.</summary>
    private const string EscapeKept = "@*_+-./";

    internal static object? Arg(object?[] args, int index) => index < args.Length ? args[index] : JsUndefined.Value;

    private void InstallBuiltins()
    {
        InstallObject();
        InstallFunction();
        InstallSymbol();
        InstallErrors();
        InstallArray();
        InstallString();
        InstallNumber();
        InstallMath();
        InstallBoolean();
        InstallGlobals();
        InstallRegExp();
        InstallDate();
        InstallJson();
        InstallCollections();
        InstallTypedArrays();
    }

    /// <summary>A built-in constructor: its prototype linked both ways, and a global of its name.</summary>
    private JsNativeFunction Constructor(string name, int length, JsObject prototype, JsNative call, Func<object?[], object?>? construct)
    {
        var f = new JsNativeFunction(this, name, length, call, construct);
        f.DefineHidden("prototype", prototype);
        prototype.DefineHidden("constructor", f);
        Global.DefineHidden(name, f);
        return f;
    }

    // ---- Object ----

    private void InstallObject()
    {
        var ctor = Constructor("Object", 1, ObjectPrototype, (_, a) => ObjectOf(Arg(a, 0)), a => ObjectOf(Arg(a, 0)));
        Method(ctor, "keys", 1, (_, a) => NewArray(ToObject(Arg(a, 0)).OwnKeys().Cast<object?>()));
        Method(ctor, "values", 1, (_, a) => ObjectValues(Arg(a, 0), entries: false));
        Method(ctor, "entries", 1, (_, a) => ObjectValues(Arg(a, 0), entries: true));
        Method(ctor, "getOwnPropertyNames", 1, (_, a) => NewArray(ToObject(Arg(a, 0)).OwnKeys(includeHidden: true).Cast<object?>()));
        Method(ctor, "getOwnPropertySymbols", 1, (_, a) => NewArray(ToObject(Arg(a, 0)).OwnSymbolKeys().Select(key => (object?)_symbols[key])));
        Method(ctor, "getOwnPropertyDescriptor", 2, (_, a) => OwnPropertyDescriptor(ToObject(Arg(a, 0)), ToPropertyKey(Arg(a, 1))));
        Method(ctor, "getOwnPropertyDescriptors", 1, ObjectOwnPropertyDescriptors);
        Method(ctor, "create", 2, ObjectCreate);
        Method(ctor, "defineProperty", 3, ObjectDefineProperty);
        Method(ctor, "defineProperties", 2, ObjectDefineProperties);
        Method(ctor, "getPrototypeOf", 1, (_, a) => ToObject(Arg(a, 0)).Prototype);
        Method(ctor, "setPrototypeOf", 2, ObjectSetPrototypeOf);
        Method(ctor, "assign", 2, ObjectAssign);
        Method(ctor, "freeze", 1, (_, a) => Freeze(Arg(a, 0)));
        Method(ctor, "isFrozen", 1, (_, a) => Arg(a, 0) is not JsObject o || o.Frozen);
        Method(ctor, "isExtensible", 1, (_, a) => Arg(a, 0) is JsObject { Frozen: false, NotExtensible: false });
        Method(ctor, "preventExtensions", 1, (_, a) =>
        {
            if (Arg(a, 0) is JsObject o) o.NotExtensible = true;
            return Arg(a, 0);
        });
        // (no prototype of its own: a proxy is an object of its target's kind)
        Global.DefineHidden("Proxy", new JsNativeFunction(this, "Proxy", 2, (_, _) => throw TypeError("Constructor Proxy requires 'new'"), ProxyConstruct));
        var p = ObjectPrototype;
        Method(p, "hasOwnProperty", 1, (t, a) => ToObject(t).HasOwn(ToPropertyKey(Arg(a, 0))));
        Method(p, "propertyIsEnumerable", 1, ObjectPropertyIsEnumerable);
        Method(p, "isPrototypeOf", 1, ObjectIsPrototypeOf);
        Method(p, "toString", 0, (t, _) => ObjectToString(t));
        Method(p, "toLocaleString", 0, (t, _) => ToString(t));
        Method(p, "valueOf", 0, (t, _) => ToObject(t));
    }

    private object? ProxyConstruct(object?[] args)
    {
        if (Arg(args, 0) is not JsObject target || Arg(args, 1) is not JsObject handler)
            throw TypeError("Cannot create proxy with a non-object as target or handler");
        return new JsProxy(target, handler);
    }

    private JsObject ObjectOf(object? value) => value is null or JsUndefined ? NewObject() : ToObject(value);

    private JsArray ObjectValues(object? value, bool entries)
    {
        var o = ToObject(value);
        var list = new List<object?>();
        foreach (var key in o.OwnKeys().ToList()) list.Add(entries ? NewArray(new[] { key, o.Get(key) }) : o.Get(key));
        return NewArray(list);
    }

    private object? ObjectCreate(object? thisValue, object?[] args)
    {
        var prototype = Arg(args, 0);
        if (prototype is not (JsObject or null)) throw TypeError("Object prototype may only be an Object or null");
        var o = new JsObject(prototype as JsObject);
        if (Arg(args, 1) is JsObject properties) DefineProperties(o, properties);
        return o;
    }

    private object? ObjectDefineProperty(object? thisValue, object?[] args)
    {
        if (Arg(args, 0) is not JsObject o) throw TypeError("Object.defineProperty called on non-object");
        if (Arg(args, 2) is not JsObject descriptor) throw TypeError("Property description must be an object");
        DefineProperty(o, ToPropertyKey(Arg(args, 1)), descriptor);
        return o;
    }

    private object? ObjectDefineProperties(object? thisValue, object?[] args)
    {
        if (Arg(args, 0) is not JsObject o) throw TypeError("Object.defineProperties called on non-object");
        DefineProperties(o, ToObject(Arg(args, 1)));
        return o;
    }

    private void DefineProperties(JsObject o, JsObject properties)
    {
        foreach (var key in properties.OwnKeys().ToList())
        {
            if (properties.Get(key) is JsObject descriptor) DefineProperty(o, key, descriptor);
        }
    }

    /// <summary>A property from a descriptor: a value or a getter and setter; not listed by for-in unless enumerable.</summary>
    private void DefineProperty(JsObject o, string key, JsObject descriptor)
    {
        object? value;
        if (descriptor.HasProperty("get") || descriptor.HasProperty("set"))
            value = new JsAccessor { Getter = descriptor.Get("get") as JsFunction, Setter = descriptor.Get("set") as JsFunction };
        else value = descriptor.Get("value");
        if (ToBoolean(descriptor.Get("enumerable"))) o.SetOwn(key, value);
        else o.DefineHidden(key, value);
    }

    /// <summary>An own property as its descriptor - its value, or its getter and setter, with what it allows -
    /// or undefined for a key the object does not hold itself. An accessor is described, not run.</summary>
    private object? OwnPropertyDescriptor(JsObject o, string key)
    {
        if (!o.TryGetOwn(key, out var value)) return JsUndefined.Value;
        var descriptor = NewObject();
        if (value is JsAccessor accessor)
        {
            descriptor.SetOwn("get", (object?)accessor.Getter ?? JsUndefined.Value);
            descriptor.SetOwn("set", (object?)accessor.Setter ?? JsUndefined.Value);
        }
        else
        {
            descriptor.SetOwn("value", value);
            descriptor.SetOwn("writable", !o.Frozen);
        }
        descriptor.SetOwn("enumerable", o.IsEnumerable(key));
        descriptor.SetOwn("configurable", !o.Frozen);
        return descriptor;
    }

    private object? ObjectOwnPropertyDescriptors(object? thisValue, object?[] args)
    {
        var o = ToObject(Arg(args, 0));
        var all = NewObject();
        foreach (var key in o.OwnKeys(includeHidden: true).ToList()) all.SetOwn(key, OwnPropertyDescriptor(o, key));
        return all;
    }

    private static object? ObjectSetPrototypeOf(object? thisValue, object?[] args)
    {
        var target = Arg(args, 0);
        if (target is JsObject o && Arg(args, 1) is JsObject or null) o.Prototype = Arg(args, 1) as JsObject;
        return target;
    }

    private object? ObjectAssign(object? thisValue, object?[] args)
    {
        var target = ToObject(Arg(args, 0));
        for (int i = 1; i < args.Length; i++) CopyOwnProperties(target, args[i]);
        return target;
    }

    private static object? Freeze(object? value)
    {
        if (value is JsObject o) o.Frozen = true;
        return value;
    }

    private object? ObjectPropertyIsEnumerable(object? thisValue, object?[] args)
    {
        var o = ToObject(thisValue);
        var key = ToPropertyKey(Arg(args, 0));
        return o.HasOwn(key) && o.IsEnumerable(key);
    }

    private static object? ObjectIsPrototypeOf(object? thisValue, object?[] args)
    {
        if (Arg(args, 0) is not JsObject v || thisValue is not JsObject o) return false;
        for (var p = v.Prototype; p is not null; p = p.Prototype)
        {
            if (ReferenceEquals(p, o)) return true;
        }
        return false;
    }

    private string ObjectToString(object? thisValue) => thisValue switch
    {
        JsUndefined => "[object Undefined]",
        null => "[object Null]",
        _ => "[object " + TagOf(ToObject(thisValue)) + "]",
    };

    // ---- Function ----

    private void InstallFunction()
    {
        Constructor("Function", 1, FunctionPrototype, (_, a) => NewScriptFunction(a), NewScriptFunction);
        var p = FunctionPrototype;
        Method(p, "call", 1, (t, a) => ThisFunction(t).Call(Arg(a, 0), a.Skip(1).ToArray()));
        Method(p, "apply", 2, FunctionApply);
        Method(p, "bind", 1, (t, a) => new JsBoundFunction(this, ThisFunction(t), Arg(a, 0), a.Skip(1).ToArray()));
        Method(p, "toString", 0, (t, _) => "function " + ThisFunction(t).Name + "() { [native code] }");
    }

    private JsFunction ThisFunction(object? thisValue)
        => thisValue as JsFunction ?? throw TypeError("Function.prototype method called on a value that is not a function");

    private object? FunctionApply(object? thisValue, object?[] args)
    {
        var list = Arg(args, 1) switch
        {
            null or JsUndefined => Array.Empty<object?>(),
            JsArray array => IterateArray(array).ToArray(),
            JsObject o => ArrayLikeItems(o),
            _ => throw TypeError("CreateListFromArrayLike called on non-object"),
        };
        return ThisFunction(thisValue).Call(Arg(args, 0), list);
    }

    private object?[] ArrayLikeItems(JsObject o)
    {
        var length = (int)Math.Min(ToInteger(o.Get("length")), Limits.MaxArrayLength);
        var items = new object?[Math.Max(length, 0)];
        for (int i = 0; i < items.Length; i++) items[i] = o.Get(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return items;
    }

    /// <summary>new Function("a", "b", "return a + b"): the body compiled as a function expression in the global scope.</summary>
    private object? NewScriptFunction(object?[] args)
    {
        var parameters = string.Join(",", args.Take(Math.Max(args.Length - 1, 0)).Select(ToString));
        var body = args.Length == 0 ? "" : ToString(args[args.Length - 1]);
        JsFunctionBody program;
        try { program = Parse("(function anonymous(" + parameters + "\n) {\n" + body + "\n})"); }
        catch (JsSyntaxException e) { throw SyntaxError(e.Message); }
        var expression = ((JsExpressionStmt)program.Statements[0]).Expression;
        var scope = new JsScope(this, null, isVarScope: true, Global);
        return expression.Evaluate(scope);
    }

    // ---- errors ----

    private void InstallErrors()
    {
        ErrorPrototype = new JsObject(ObjectPrototype);
        InstallErrorType("Error", ErrorPrototype);
        Method(ErrorPrototype, "toString", 0, ErrorToString);
        foreach (var type in ErrorTypes)
        {
            var prototype = new JsObject(ErrorPrototype);
            _errorPrototypes[type] = prototype;
            InstallErrorType(type, prototype);
        }
    }

    private void InstallErrorType(string type, JsObject prototype)
    {
        prototype.DefineHidden("name", type);
        prototype.DefineHidden("message", "");
        object? Make(object?[] a)
        {
            var error = new JsErrorObject(prototype);
            if (Arg(a, 0) is not JsUndefined) error.DefineHidden("message", ToString(Arg(a, 0)));
            return error;
        }
        Constructor(type, 1, prototype, (_, a) => Make(a), Make);
    }

    private object? ErrorToString(object? thisValue, object?[] args)
    {
        if (thisValue is not JsObject o) throw TypeError("Error.prototype.toString called on a non-object");
        var name = o.Get("name") is JsUndefined ? "Error" : ToString(o.Get("name"));
        var message = o.Get("message") is JsUndefined ? "" : ToString(o.Get("message"));
        if (name.Length == 0) return message;
        return message.Length == 0 ? name : name + ": " + message;
    }

    // ---- Boolean ----

    private void InstallBoolean()
    {
        BooleanPrototype = new JsPrimitiveObject(ObjectPrototype, false, "Boolean");
        Constructor("Boolean", 1, BooleanPrototype, (_, a) => ToBoolean(Arg(a, 0)),
            a => new JsPrimitiveObject(BooleanPrototype, ToBoolean(Arg(a, 0)), "Boolean"));
        Method(BooleanPrototype, "toString", 0, (t, _) => ThisBoolean(t) ? "true" : "false");
        Method(BooleanPrototype, "valueOf", 0, (t, _) => ThisBoolean(t));
    }

    private bool ThisBoolean(object? thisValue) => thisValue switch
    {
        bool b => b,
        JsPrimitiveObject { Primitive: bool b } => b,
        _ => throw TypeError("Boolean.prototype method called on a value that is not a boolean"),
    };

    // ---- the global functions ----

    private void InstallGlobals()
    {
        Global.DefineHidden("NaN", double.NaN);
        Global.DefineHidden("Infinity", double.PositiveInfinity);
        Global.DefineHidden("undefined", JsUndefined.Value);
        Global.DefineHidden("globalThis", Global);
        EvalFunction = NewFunction("eval", 1, IndirectEval);
        Global.DefineHidden("eval", EvalFunction);
        Method(Global, "parseInt", 2, (_, a) => ParseInt(ToString(Arg(a, 0)), ToInt32(Arg(a, 1))));
        Method(Global, "parseFloat", 1, (_, a) => ParseFloat(ToString(Arg(a, 0))));
        Method(Global, "isNaN", 1, (_, a) => double.IsNaN(ToNumber(Arg(a, 0))));
        Method(Global, "isFinite", 1, (_, a) => IsFiniteNumber(ToNumber(Arg(a, 0))));
        Method(Global, "encodeURIComponent", 1, (_, a) => EncodeUri(ToString(Arg(a, 0)), UriUnreserved));
        Method(Global, "encodeURI", 1, (_, a) => EncodeUri(ToString(Arg(a, 0)), UriUnreserved + UriReserved));
        Method(Global, "decodeURIComponent", 1, (_, a) => DecodeUri(ToString(Arg(a, 0)), ""));
        Method(Global, "decodeURI", 1, (_, a) => DecodeUri(ToString(Arg(a, 0)), UriReserved));
        Method(Global, "escape", 1, (_, a) => Escape(ToString(Arg(a, 0))));
        Method(Global, "unescape", 1, (_, a) => Unescape(ToString(Arg(a, 0))));
    }

    internal static bool IsFiniteNumber(double d) => !double.IsNaN(d) && !double.IsInfinity(d);

    internal static double ParseInt(string s, int radix)
    {
        s = TrimJs(s);
        int i = 0;
        bool negative = false;
        if (i < s.Length && s[i] is '+' or '-') negative = s[i++] == '-';
        bool hexPrefix = i + 1 < s.Length && s[i] == '0' && s[i + 1] is 'x' or 'X';
        if (radix == 0) radix = hexPrefix ? 16 : 10;
        else if (radix < 2 || radix > 36) return double.NaN;
        if (radix == 16 && hexPrefix) i += 2;
        double value = 0;
        int start = i;
        for (; i < s.Length; i++)
        {
            int d = DigitValue(s[i]);
            if (d < 0 || d >= radix) break;
            value = value * radix + d;
        }
        if (i == start) return double.NaN;
        // A long decimal reads exactly through the double parser rather than digit by digit.
        if (radix == 10) value = ParseDecimal(s.Substring(start, i - start));
        return negative ? -value : value;
    }

    internal static double ParseFloat(string s)
    {
        s = TrimJs(s);
        int sign = s.StartsWith("-", StringComparison.Ordinal) ? 1 : 0;
        if (string.CompareOrdinal(s, sign == 1 || s.StartsWith("+", StringComparison.Ordinal) ? 1 : 0, "Infinity", 0, 8) == 0)
            return sign == 1 ? double.NegativeInfinity : double.PositiveInfinity;
        int length = DecimalLiteralLength(s, 0);
        return length == 0 ? double.NaN : ParseDecimal(s.Substring(0, length));
    }

    private string EncodeUri(string s, string kept)
    {
        var sb = new StringBuilder();
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            int width = char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 1;
            if (c < 128 && (char.IsLetterOrDigit(c) || kept.IndexOf(c) >= 0)) sb.Append(c);
            else if (width == 1 && char.IsSurrogate(c)) throw MakeError("URIError", "URI malformed");
            else
            {
                foreach (var b in Encoding.UTF8.GetBytes(s.Substring(i, width))) sb.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
            i += width;
        }
        return sb.ToString();
    }

    private string DecodeUri(string s, string reservedKept)
    {
        var sb = new StringBuilder();
        var bytes = new List<byte>();
        int i = 0;
        while (i < s.Length)
        {
            if (s[i] != '%')
            {
                sb.Append(s[i++]);
                continue;
            }
            bytes.Clear();
            int j = i;
            while (j + 2 < s.Length && s[j] == '%' && TryHexByte(s, j + 1, out var b))
            {
                bytes.Add(b);
                j += 3;
                if (b < 0x80 || (bytes.Count > 1 && Utf8Complete(bytes))) break;
            }
            if (bytes.Count == 0) throw MakeError("URIError", "URI malformed");
            var text = Encoding.UTF8.GetString(bytes.ToArray());
            if (text.Length == 1 && reservedKept.IndexOf(text[0]) >= 0) sb.Append(s, i, j - i);
            else sb.Append(text);
            i = j;
        }
        return sb.ToString();
    }

    private static bool Utf8Complete(List<byte> bytes)
    {
        int lead = bytes[0];
        int need = 2;
        if (lead >= 0xE0) need = 3;
        if (lead >= 0xF0) need = 4;
        return bytes.Count >= need;
    }

    private static bool TryHexByte(string s, int at, out byte value)
    {
        value = 0;
        if (at + 1 >= s.Length) return false;
        int hi = DigitValue(s[at]), lo = DigitValue(s[at + 1]);
        if (hi < 0 || hi > 15 || lo < 0 || lo > 15) return false;
        value = (byte)(hi * 16 + lo);
        return true;
    }

    private static string Escape(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s)
        {
            if (c < 128 && (char.IsLetterOrDigit(c) || EscapeKept.IndexOf(c) >= 0)) sb.Append(c);
            else if (c < 256) sb.Append('%').Append(((int)c).ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            else sb.Append("%u").Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    private static string Unescape(string s)
    {
        var sb = new StringBuilder();
        const int UnicodeEscapeLength = 6, ByteEscapeLength = 3;
        int i = 0;
        while (i < s.Length)
        {
            if (s[i] == '%' && i + 5 < s.Length && s[i + 1] == 'u' && TryHex(s, i + 2, 4, out var unit))
            {
                sb.Append((char)unit);
                i += UnicodeEscapeLength;
            }
            else if (s[i] == '%' && i + 2 < s.Length && TryHex(s, i + 1, 2, out var b))
            {
                sb.Append((char)b);
                i += ByteEscapeLength;
            }
            else sb.Append(s[i++]);
        }
        return sb.ToString();
    }

    private static bool TryHex(string s, int at, int count, out int value)
    {
        value = 0;
        for (int k = 0; k < count; k++)
        {
            int d = DigitValue(s[at + k]);
            if (d < 0 || d > 15) return false;
            value = value * 16 + d;
        }
        return true;
    }
}

// JavaScript compares numbers exactly (0.1 + 0.2 !== 0.3 is the language): no tolerance belongs here.
#pragma warning disable S1244

namespace Aspose.Pdf.Scripting;

/// <summary>One JavaScript world: the global object, the built-ins, and the runs of the scripts
/// given to it. A host adds its own objects to <see cref="Global"/> (or hands a receiver to a run)
/// and then executes scripts; a script's uncaught throw leaves the run as a
/// <see cref="JsThrowException"/>, a run past its limits as a <see cref="JsLimitExceededException"/>,
/// and source that does not parse as a <see cref="JsSyntaxException"/>.</summary>
internal sealed partial class JsEngine
{
    private long _steps;
    private int _depth;

    public JsEngine(JsLimits? limits = null)
    {
        Limits = limits ?? JsLimits.Default;
        ObjectPrototype = new JsObject(null);
        FunctionPrototype = new JsObject(ObjectPrototype);
        Global = new JsObject(ObjectPrototype);
        InstallBuiltins();
    }

    public JsLimits Limits { get; }

    public JsObject Global { get; }

    public JsObject ObjectPrototype { get; }

    public JsObject FunctionPrototype { get; }

    internal JsObject ArrayPrototype { get; private set; } = null!;

    internal JsObject StringPrototype { get; private set; } = null!;

    internal JsObject NumberPrototype { get; private set; } = null!;

    internal JsObject BooleanPrototype { get; private set; } = null!;

    internal JsObject RegExpPrototype { get; private set; } = null!;

    internal JsObject DatePrototype { get; private set; } = null!;

    internal JsObject ErrorPrototype { get; private set; } = null!;

    /// <summary>The prototypes of the error types by name (TypeError, RangeError, ...).</summary>
    private readonly Dictionary<string, JsObject> _errorPrototypes = new(StringComparer.Ordinal);

    /// <summary>The global eval, which a call by that name runs in the caller's scope.</summary>
    internal JsFunction? EvalFunction { get; private set; }

    /// <summary>The value a return statement hands to the call it ends.</summary>
    internal object? ReturnValue { get; set; } = JsUndefined.Value;

    /// <summary>The label a break or continue jumps to; null for the nearest loop or switch.</summary>
    internal string? JumpLabel { get; set; }

    /// <summary>The value of the last expression statement: what a program or an eval evaluates to.</summary>
    internal object? CompletionValue { get; set; } = JsUndefined.Value;

    /// <summary>The line of the statement running now (error messages name it).</summary>
    internal int CurrentLine { get; set; }

    /// <summary>The host's resolver of the names no scope declares, read before a ReferenceError (null: none).</summary>
    public JsNameResolver? NameResolver { get; set; }

    /// <summary>Parses a program once, to run it any number of times.</summary>
    public JsFunctionBody Parse(string source) => JsParser.ParseProgram(source, Limits);

    public object? Execute(string source, object? thisValue = null) => Execute(Parse(source), thisValue);

    /// <summary>Runs a program in the global scope with <paramref name="thisValue"/> as its receiver
    /// (the global object when null) and returns the value of its last expression statement.</summary>
    public object? Execute(JsFunctionBody program, object? thisValue = null)
    {
        if (_depth == 0) _steps = 0;
        var scope = new JsScope(this, null, isVarScope: true, Global);
        scope.SetThis(thisValue ?? Global);
        return RunProgram(program, scope);
    }

    /// <summary>Runs a program in a scope of its own whose declarations (its vars and functions) become the
    /// properties of <paramref name="module"/>, with <paramref name="thisValue"/> as its receiver: an XFA event
    /// script or script object, whose names stay its own.</summary>
    public object? ExecuteModule(JsFunctionBody program, JsObject module, object? thisValue)
    {
        if (_depth == 0) _steps = 0;
        var global = new JsScope(this, null, isVarScope: true, Global);
        global.SetThis(Global);
        var scope = new JsScope(this, global, isVarScope: true, module);
        scope.SetThis(thisValue ?? Global);
        return RunProgram(program, scope);
    }

    /// <summary>Calls a script function from the host.</summary>
    public object? Call(object? function, object? thisValue, params object?[] args)
    {
        if (function is not JsFunction f) throw TypeError("The value is not a function");
        if (_depth == 0) _steps = 0;
        return f.Call(thisValue, args);
    }

    private object? RunProgram(JsFunctionBody program, JsScope scope)
    {
        var saved = CompletionValue;
        CompletionValue = JsUndefined.Value;
        try
        {
            program.Instantiate(scope);
            var completion = JsBlockStmt.Run(program.Statements, scope);
            JumpLabel = null;
            return completion == JsCompletion.Return ? TakeReturnValue() : CompletionValue;
        }
        finally { CompletionValue = saved; }
    }

    /// <summary>eval called by its name: the code runs in the caller's scope, its vars landing in the caller's var scope.</summary>
    internal object? DirectEval(object?[] args, JsScope scope)
    {
        if (args.Length == 0 || args[0] is not string source) return args.Length == 0 ? JsUndefined.Value : args[0];
        JsFunctionBody program;
        try { program = Parse(source); }
        catch (JsSyntaxException e) { throw SyntaxError(e.Message); }
        var inner = new JsScope(this, scope, isVarScope: false);
        foreach (var name in program.VarNames) inner.DeclareVar(name);
        foreach (var function in program.Functions.Select(f => f.Function)) inner.VarScope.DeclareFunction(function.Name, new JsScriptFunction(this, function, inner));
        var saved = CompletionValue;
        CompletionValue = JsUndefined.Value;
        try
        {
            var completion = JsBlockStmt.Run(program.Statements, inner);
            return completion == JsCompletion.Return ? TakeReturnValue() : CompletionValue;
        }
        finally { CompletionValue = saved; }
    }

    private object? IndirectEval(object? thisValue, object?[] args)
    {
        if (args.Length == 0 || args[0] is not string source) return args.Length == 0 ? JsUndefined.Value : args[0];
        JsFunctionBody program;
        try { program = Parse(source); }
        catch (JsSyntaxException e) { throw SyntaxError(e.Message); }
        var scope = new JsScope(this, null, isVarScope: true, Global);
        scope.SetThis(Global);
        return RunProgram(program, scope);
    }

    internal object? TakeReturnValue()
    {
        var value = ReturnValue;
        ReturnValue = JsUndefined.Value;
        return value;
    }

    internal void Step()
    {
        if (++_steps > Limits.MaxSteps) throw new JsLimitExceededException("The script ran past " + Limits.MaxSteps + " steps");
    }

    internal void EnterCall()
    {
        Step();
        if (++_depth <= Limits.MaxCallDepth) return;
        _depth--;
        throw RangeError("Maximum call stack size exceeded");
    }

    internal void ExitCall() => _depth--;

    internal void CheckStringLength(int length)
    {
        if (length > Limits.MaxStringLength) throw new JsLimitExceededException("A string grew past " + Limits.MaxStringLength + " characters");
    }

    // ---- objects ----

    public JsObject NewObject() => new(ObjectPrototype);

    public JsArray NewArray(IEnumerable<object?> items)
    {
        var list = items.ToList();
        if (list.Count > Limits.MaxArrayLength) throw new JsLimitExceededException("An array grew past " + Limits.MaxArrayLength + " elements");
        return new JsArray(ArrayPrototype, list, Limits.MaxArrayLength);
    }

    /// <summary>An array of a list made for it: the list becomes the array's own, not a copy of it.</summary>
    internal JsArray NewArrayOf(List<object?> own)
    {
        if (own.Count > Limits.MaxArrayLength) throw new JsLimitExceededException("An array grew past " + Limits.MaxArrayLength + " elements");
        return new JsArray(ArrayPrototype, own, Limits.MaxArrayLength);
    }

    internal JsArray NewArguments(object?[] args) => new(ObjectPrototype, new List<object?>(args), Limits.MaxArrayLength, "Arguments");

    public JsNativeFunction NewFunction(string name, int length, JsNative body) => new(this, name, length, body);

    /// <summary>Adds a built-in method that for-in does not list.</summary>
    internal void Method(JsObject target, string name, int length, JsNative body) => target.DefineHidden(name, NewFunction(name, length, body));

    public JsObject ToObject(object? value) => value switch
    {
        JsObject o => o,
        string s => new JsPrimitiveObject(StringPrototype, s, "String"),
        double d => new JsPrimitiveObject(NumberPrototype, d, "Number"),
        bool b => new JsPrimitiveObject(BooleanPrototype, b, "Boolean"),
        JsSymbol symbol => new JsPrimitiveObject(SymbolPrototype, symbol, "Symbol"),
        _ => throw TypeError("Cannot convert " + TypeOf(value) + " to object"),
    };

    public object? GetProperty(object? target, object? key)
    {
        if (target is JsArray array && key is double d && TryIndex(d, out var i) && i < array.Items.Count) return array.At(i);
        if (target is JsTypedArray typed && key is double n && TryIndex(n, out var at)) return at < typed.Length ? typed.GetAt(at) : JsUndefined.Value;
        return GetProperty(target, ToPropertyKey(key));
    }

    public object? GetProperty(object? target, string key)
    {
        switch (target)
        {
            case JsObject o:
                return o.Get(key);
            case string s:
                if (key == "length") return (double)s.Length;
                if (JsObject.TryArrayIndex(key, out var i)) return i < s.Length ? s[i].ToString() : JsUndefined.Value;
                return StringPrototype.Get(key, s);
            case double:
                return NumberPrototype.Get(key, target);
            case bool:
                return BooleanPrototype.Get(key, target);
            case JsSymbol:
                return SymbolPrototype.Get(key, target);
            case null or JsUndefined:
                throw TypeError("Cannot read properties of " + ToString(target) + " (reading '" + key + "')");
            default:
                return JsUndefined.Value;
        }
    }

    public void SetProperty(object? target, object? key, object? value)
    {
        if (target is JsArray array && key is double d && TryIndex(d, out var i) && i <= array.Items.Count)
        {
            array.SetIndex(i, value);
            return;
        }
        if (target is JsTypedArray typed && key is double n && TryIndex(n, out var at))
        {
            // (a write past the end is dropped)
            if (at < typed.Length) typed.SetAt(at, value is double number ? number : ToNumber(value));
            return;
        }
        var name = ToPropertyKey(key);
        if (target is JsObject o) o.Set(name, value);
        else if (target is null or JsUndefined) throw TypeError("Cannot set properties of " + ToString(target) + " (setting '" + name + "')");
    }

    private static bool TryIndex(double d, out int index)
    {
        index = 0;
        if (!(d >= 0 && d < int.MaxValue)) return false;
        index = (int)d;
        return index == d;
    }

    public string ToPropertyKey(object? key) => key switch
    {
        string s => s,
        double d => NumberToString(d),
        JsSymbol symbol => KeyOf(symbol),
        _ => ToString(key),
    };

    /// <summary>The keys a for-in visits: the enumerable ones of the object and its prototypes, each once.</summary>
    internal List<string> ForInKeys(object? subject)
    {
        var keys = new List<string>();
        if (subject is null or JsUndefined) return keys;
        var first = ToObject(subject);
        // The keys already met are gathered only once a level may repeat one: the object's own keys are listed as
        // they stand, and a prototype of built-in methods alone lists nothing.
        HashSet<string>? seen = null;
        for (var o = first; o is not null; o = o.Prototype)
        {
            var own = o.OwnKeys(includeHidden: true);
            bool isFirst = ReferenceEquals(o, first);
            if (seen is null && isFirst && o.OwnKeysAreDistinct)
            {
                if (own is ICollection<string> all) keys.Capacity = all.Count;
                keys.AddRange(own.Where(o.IsEnumerable));
            }
            else if (seen is not null || isFirst || own.Any(o.IsEnumerable))
            {
                var below = seen ??= KeysBelow(first, o);
                var level = o;
                keys.AddRange(own.Where(key => below.Add(key) && level.IsEnumerable(key)));
            }
            if (o is JsPrimitiveObject { Primitive: string s })
            {
                for (int i = 0; i < s.Length; i++) keys.Insert(i, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        return keys;
    }

    /// <summary>Every key, listed or not, of the objects from <paramref name="first"/> up to its prototype <paramref name="level"/>.</summary>
    private static HashSet<string> KeysBelow(JsObject first, JsObject level)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var o = first; !ReferenceEquals(o, level); o = o.Prototype!) seen.UnionWith(o.OwnKeys(includeHidden: true));
        return seen;
    }

    /// <summary>The values a for-of or a spread reads: an array's (or arguments') items, a string's characters,
    /// a map's pairs, a set's values, what is left of an iterator, or what the iterator an object makes for
    /// itself yields.</summary>
    internal IEnumerable<object?> IterateValues(object? subject)
    {
        switch (subject)
        {
            case JsArray array:
                return IterateArray(array);
            case JsTypedArray typed:
                return IterateTypedArray(typed);
            case string s:
                return IterateString(s);
            case JsPrimitiveObject { Primitive: string boxed }:
                return IterateString(boxed);
            case JsCollection { ClassName: "Map" or "Set" } collection:
                return IterateCollection(collection);
            case JsIterator iterator:
                return iterator.Rest();
            case JsObject o when o.Get(IteratorSymbol.Key) is JsFunction method:
                return IterateByProtocol(o, method);
            default:
                throw TypeError(TypeOf(subject) + " is not iterable");
        }
    }

    private static IEnumerable<object?> IterateArray(JsArray array)
    {
        for (int i = 0; i < array.Items.Count; i++) yield return array.At(i);
    }

    private static IEnumerable<object?> IterateString(string s)
    {
        int i = 0;
        while (i < s.Length)
        {
            int width = char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 1;
            yield return s.Substring(i, width);
            i += width;
        }
    }

    /// <summary>The spread of an object literal and Object.assign: the source's enumerable own properties onto the target.</summary>
    internal void CopyOwnProperties(JsObject target, object? source)
    {
        if (source is null or JsUndefined) return;
        var from = ToObject(source);
        foreach (var key in from.OwnKeys().Concat(from.OwnSymbolKeys().Where(from.IsEnumerable)).ToList()) target.Set(key, from.Get(key));
    }

    // ---- errors ----

    internal JsObject NewError(string type, string message)
    {
        var error = new JsErrorObject(_errorPrototypes.TryGetValue(type, out var p) ? p : ErrorPrototype);
        error.DefineHidden("message", message);
        return error;
    }

    private JsThrowException MakeError(string type, string message)
        => new(NewError(type, message), type + ": " + message + " (line " + CurrentLine + ")");

    public JsThrowException TypeError(string message) => MakeError("TypeError", message);

    public JsThrowException RangeError(string message) => MakeError("RangeError", message);

    public JsThrowException ReferenceError(string message) => MakeError("ReferenceError", message);

    public JsThrowException SyntaxError(string message) => MakeError("SyntaxError", message);

    internal JsThrowException Throw(object? value) => new(value, DescribeThrown(value) + " (line " + CurrentLine + ")");

    /// <summary>A thrown value in words, read without running any script: an error's name and message, a primitive's string.</summary>
    internal string DescribeThrown(object? value)
    {
        if (value is not JsObject o) return "Uncaught " + ToString(value);
        var name = DataProperty(o, "name") as string ?? o.ClassName;
        return DataProperty(o, "message") is string message && message.Length > 0 ? name + ": " + message : name;
    }

    private static object? DataProperty(JsObject o, string key)
    {
        for (var p = o; p is not null; p = p.Prototype)
        {
            if (p.TryGetOwn(key, out var value)) return value is JsAccessor ? null : value;
        }
        return null;
    }
}

/// <summary>An Error (or TypeError, RangeError, ...) instance.</summary>
internal sealed class JsErrorObject : JsObject
{
    public JsErrorObject(JsObject prototype) : base(prototype) { }

    public override string ClassName => "Error";
}

namespace Aspose.Pdf.Scripting;

/// <summary>A built-in's body: the receiver and the arguments in, the result out.</summary>
internal delegate object? JsNative(object? thisValue, object?[] args);

/// <summary>A host's answer for a name no scope declares: true with its value when the host knows the name.</summary>
internal delegate bool JsNameResolver(string name, out object? value);

/// <summary>Anything a script can call.</summary>
internal abstract class JsFunction : JsObject
{
    protected JsFunction(JsEngine engine, string name, int length) : base(engine.FunctionPrototype)
    {
        Engine = engine;
        DefineHidden("name", name);
        DefineHidden("length", (double)length);
    }

    public JsEngine Engine { get; }

    public override string ClassName => "Function";

    public string Name => Get("name") as string ?? "";

    public virtual bool IsConstructor => true;

    public abstract object? Call(object? thisValue, object?[] args);

    /// <summary><c>new F(...)</c>: a fresh object on F.prototype, handed back unless F returns an object of its own.</summary>
    public virtual object? Construct(object?[] args)
    {
        if (!IsConstructor) throw Engine.TypeError(Name + " is not a constructor");
        var created = new JsObject(Get("prototype") as JsObject ?? Engine.ObjectPrototype);
        var result = Call(created, args);
        return result is JsObject own ? own : created;
    }
}

/// <summary>A function the engine or its host implements in C#.</summary>
internal sealed class JsNativeFunction : JsFunction
{
    private readonly JsNative _call;
    private readonly Func<object?[], object?>? _construct;

    public JsNativeFunction(JsEngine engine, string name, int length, JsNative call, Func<object?[], object?>? construct = null)
        : base(engine, name, length)
    {
        _call = call;
        _construct = construct;
    }

    public override bool IsConstructor => _construct is not null;

    public override object? Call(object? thisValue, object?[] args)
    {
        Engine.EnterCall();
        try { return _call(thisValue, args); }
        finally { Engine.ExitCall(); }
    }

    public override object? Construct(object?[] args)
    {
        if (_construct is null) throw Engine.TypeError(Name + " is not a constructor");
        Engine.EnterCall();
        try { return _construct(args); }
        finally { Engine.ExitCall(); }
    }
}

/// <summary>A function a script defined: its parsed body and the scope it closes over.</summary>
internal sealed class JsScriptFunction : JsFunction
{
    private readonly JsFunctionNode _node;
    private readonly JsScope _closure;

    public JsScriptFunction(JsEngine engine, JsFunctionNode node, JsScope closure) : base(engine, node.Name, node.Length)
    {
        _node = node;
        _closure = closure;
        if (!IsConstructor) return;
        var prototype = engine.NewObject();
        prototype.DefineHidden("constructor", this);
        DefineHidden("prototype", prototype);
    }

    public override bool IsConstructor => !_node.IsArrow && !_node.IsMethod;

    public override object? Call(object? thisValue, object?[] args)
    {
        Engine.EnterCall();
        try { return Invoke(thisValue, args); }
        finally { Engine.ExitCall(); }
    }

    private object? Invoke(object? thisValue, object?[] args)
    {
        var layout = _node.Layout;
        var scope = new JsScope(Engine, _closure, layout);
        // Scripts run sloppy: a call without a receiver sees the global object as this.
        if (!_node.IsArrow) scope.SetThis(thisValue is null or JsUndefined ? Engine.Global : thisValue);
        if (layout.Arguments != JsScopeLayout.None) scope.DeclareAt(layout.Arguments, Engine.NewArguments(args));
        if (layout.Self != JsScopeLayout.None) scope.DeclareAt(layout.Self, this);
        BindParameters(scope, layout.Parameters, args);
        _node.Body.Instantiate(scope, layout);
        if (_node.ExpressionBody is not null) return _node.ExpressionBody.Evaluate(scope);
        var completion = JsBlockStmt.Run(_node.Body.Statements, scope);
        return completion == JsCompletion.Return ? Engine.TakeReturnValue() : JsUndefined.Value;
    }

    private void BindParameters(JsScope scope, int[] places, object?[] args)
    {
        var parameters = _node.Parameters;
        for (int i = 0; i < parameters.Count; i++)
        {
            var p = parameters[i];
            if (p.IsRest)
            {
                scope.DeclareAt(places[i], Engine.NewArray(args.Skip(i)));
                return;
            }
            object? value = i < args.Length ? args[i] : JsUndefined.Value;
            if (value is JsUndefined && p.Default is not null) value = p.Default.Evaluate(scope);
            scope.DeclareAt(places[i], value);
        }
    }
}

/// <summary>What Function.prototype.bind returns: the target with its receiver and leading arguments fixed.</summary>
internal sealed class JsBoundFunction : JsFunction
{
    private readonly JsFunction _target;
    private readonly object? _boundThis;
    private readonly object?[] _boundArgs;

    public JsBoundFunction(JsEngine engine, JsFunction target, object? boundThis, object?[] boundArgs)
        : base(engine, "bound " + target.Name, 0)
    {
        _target = target;
        _boundThis = boundThis;
        _boundArgs = boundArgs;
    }

    public JsFunction Target => _target;

    public override bool IsConstructor => _target.IsConstructor;

    public override object? Call(object? thisValue, object?[] args) => _target.Call(_boundThis, WithBound(args));

    public override object? Construct(object?[] args) => _target.Construct(WithBound(args));

    /// <summary>The fixed arguments, then the call's.</summary>
    private object?[] WithBound(object?[] args)
    {
        if (_boundArgs.Length == 0) return args;
        var all = new object?[_boundArgs.Length + args.Length];
        _boundArgs.CopyTo(all, 0);
        args.CopyTo(all, _boundArgs.Length);
        return all;
    }
}

/// <summary>The names every call of a function declares - its parameters, its own name, its arguments object, the
/// vars and the functions of its body - each with its place among a call's variables. One per function, shared by
/// all its calls.</summary>
internal sealed class JsScopeLayout
{
    /// <summary>The place of a name the function does not declare.</summary>
    public const int None = -1;

    /// <summary>The place of a name not yet looked for.</summary>
    public const int Unknown = -2;

    private readonly Dictionary<string, int> _places = new(StringComparer.Ordinal);

    public JsScopeLayout(JsFunctionNode node)
    {
        Parameters = new int[node.Parameters.Count];
        for (int i = 0; i < Parameters.Length; i++) Parameters[i] = Place(node.Parameters[i].Name);
        Self = node.SelfName is null ? None : Place(node.SelfName);
        Arguments = node.IsArrow || !node.Body.UsesArguments ? None : Place("arguments");
        Vars = new int[node.Body.VarNames.Count];
        for (int i = 0; i < Vars.Length; i++) Vars[i] = Place(node.Body.VarNames[i]);
        Functions = new int[node.Body.Functions.Count];
        for (int i = 0; i < Functions.Length; i++) Functions[i] = Place(node.Body.Functions[i].Function.Name);
    }

    public int[] Parameters { get; }

    public int Self { get; }

    public int Arguments { get; }

    public int[] Vars { get; }

    public int[] Functions { get; }

    public int Count => _places.Count;

    public bool TryFind(string name, out int place) => _places.TryGetValue(name, out place);

    private int Place(string name)
    {
        if (_places.TryGetValue(name, out int place)) return place;
        place = _places.Count;
        _places.Add(name, place);
        return place;
    }
}

/// <summary>A scope's variables. The global scope reads and writes the global object's properties;
/// a var scope (a function's, or the global one) also holds the receiver a call runs on. A call's scope keeps the
/// names its function declares in the places its layout gives them, and any other name (one an eval adds, a let at
/// the function's top) by name.</summary>
internal sealed class JsScope
{
    /// <summary>What a place of a call's scope holds until the call declares its name: the name is then looked
    /// for further out.</summary>
    private static readonly object Undeclared = new();

    private readonly JsObject? _globalObject;
    private readonly JsScopeLayout? _layout;
    private readonly object?[]? _places;
    private Dictionary<string, object?>? _vars;
    private HashSet<string>? _consts;
    private bool _hasThis;
    private object? _this;

    public JsScope(JsEngine engine, JsScope? parent, bool isVarScope, JsObject? globalObject = null)
    {
        Engine = engine;
        Parent = parent;
        IsVarScope = isVarScope;
        _globalObject = globalObject;
    }

    /// <summary>The scope of one call of a function closed over <paramref name="closure"/>.</summary>
    public JsScope(JsEngine engine, JsScope closure, JsScopeLayout layout)
    {
        Engine = engine;
        Parent = closure;
        IsVarScope = true;
        _layout = layout;
        _places = new object?[layout.Count];
        for (int i = 0; i < _places.Length; i++) _places[i] = Undeclared;
    }

    public JsEngine Engine { get; }

    public JsScope? Parent { get; }

    public bool IsVarScope { get; }

    /// <summary>The scope of a with statement: its object's properties are its names; it declares nothing of its own.</summary>
    public bool IsWith { get; init; }

    public void SetThis(object? value)
    {
        _hasThis = true;
        _this = value;
    }

    /// <summary>The receiver of the nearest call that has one (arrow functions take their outer one).</summary>
    public object? ThisValue
    {
        get
        {
            for (var s = this; s is not null; s = s.Parent)
            {
                if (s._hasThis) return s._this;
            }
            return JsUndefined.Value;
        }
    }

    /// <summary>The scope a var declaration lands in.</summary>
    public JsScope VarScope
    {
        get
        {
            var s = this;
            while (!s.IsVarScope && s.Parent is not null) s = s.Parent;
            return s;
        }
    }

    /// <summary>A call declares the name its layout keeps at <paramref name="place"/>.</summary>
    public void DeclareAt(int place, object? value) => _places![place] = value;

    /// <summary>A call declares the var its layout keeps at <paramref name="place"/>: undefined, unless a parameter
    /// or the function's own name already holds the place.</summary>
    public void DeclareVarAt(int place)
    {
        if (ReferenceEquals(_places![place], Undeclared)) _places[place] = JsUndefined.Value;
    }

    /// <summary>The place a call's scope keeps the name at, none when its function does not declare it; unknown
    /// in any other scope.</summary>
    public int PlaceOf(string name)
    {
        if (_layout is null) return JsScopeLayout.Unknown;
        return _layout.TryFind(name, out int place) ? place : JsScopeLayout.None;
    }

    /// <summary>The value a call keeps at <paramref name="place"/>, once the call has declared the name there.</summary>
    public bool TryGetAt(int place, out object? value)
    {
        value = _places?[place];
        return _places is not null && !ReferenceEquals(value, Undeclared);
    }

    /// <summary>Stores a value at <paramref name="place"/> of a call that has declared the name there.</summary>
    public bool TryAssignAt(int place, object? value)
    {
        if (_places is null || _consts is not null || ReferenceEquals(_places[place], Undeclared)) return false;
        _places[place] = value;
        return true;
    }

    /// <summary>A let, const, parameter or function binding in this scope.</summary>
    public void Declare(string name, object? value, bool isConst = false)
    {
        if (_layout is not null && _layout.TryFind(name, out int place)) _places![place] = value;
        else (_vars ??= new Dictionary<string, object?>(StringComparer.Ordinal))[name] = value;
        if (isConst) (_consts ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);
        else _consts?.Remove(name);
    }

    /// <summary>A var: declared once in the var scope, undefined until assigned.</summary>
    public void DeclareVar(string name)
    {
        var s = VarScope;
        if (s.Declares(name)) return;
        if (s._globalObject is not null)
        {
            if (!s._globalObject.HasProperty(name)) s._globalObject.Set(name, JsUndefined.Value);
            return;
        }
        s.Declare(name, JsUndefined.Value);
    }

    /// <summary>A function declaration: a var-scoped binding in a var scope, block-scoped elsewhere.</summary>
    public void DeclareFunction(string name, JsFunction function)
    {
        if (_globalObject is not null && !IsWith && !Declares(name)) _globalObject.Set(name, function);
        else Declare(name, function);
    }

    public bool TryGet(string name, out object? value)
    {
        for (var s = this; s is not null; s = s.Parent)
        {
            if (s._layout is not null && s._layout.TryFind(name, out int place))
            {
                value = s._places![place];
                if (!ReferenceEquals(value, Undeclared)) return true;
            }
            else if (s._vars is not null && s._vars.TryGetValue(name, out value)) return true;
            if (s._globalObject is not null && s._globalObject.HasProperty(name))
            {
                value = s._globalObject.Get(name);
                return true;
            }
        }
        // A name no scope declares may still be one the host knows (the form's fields by name).
        if (Engine.NameResolver is { } resolver && resolver(name, out value)) return true;
        value = null;
        return false;
    }

    /// <summary>The receiver of a call by <paramref name="name"/>: the object of the with statement whose
    /// object supplies the name; undefined when a variable or the global object does.</summary>
    public object? WithReceiver(string name)
    {
        for (var s = this; s is not null; s = s.Parent)
        {
            if (s.Declares(name)) return JsUndefined.Value;
            if (s._globalObject is not null && s._globalObject.HasProperty(name)) return s.IsWith ? s._globalObject : JsUndefined.Value;
        }
        return JsUndefined.Value;
    }

    /// <summary>An assignment to a name: the nearest binding takes it; a name nothing declares becomes a global property.</summary>
    public void Assign(string name, object? value)
    {
        for (var s = this; s is not null; s = s.Parent)
        {
            if (s._layout is not null && s._layout.TryFind(name, out int place))
            {
                if (!ReferenceEquals(s._places![place], Undeclared))
                {
                    s.RefuseConst(name);
                    s._places[place] = value;
                    return;
                }
            }
            else if (s._vars is not null && s._vars.ContainsKey(name))
            {
                s.RefuseConst(name);
                s._vars[name] = value;
                return;
            }
            if (s._globalObject is not null && (s.Parent is null || s._globalObject.HasProperty(name)))
            {
                s._globalObject.Set(name, value);
                return;
            }
        }
        Engine.Global.Set(name, value);
    }

    /// <summary>The scope itself holds a variable of the name.</summary>
    private bool Declares(string name)
    {
        if (_layout is not null && _layout.TryFind(name, out int place)) return !ReferenceEquals(_places![place], Undeclared);
        return _vars is not null && _vars.ContainsKey(name);
    }

    private void RefuseConst(string name)
    {
        if (_consts is not null && _consts.Contains(name)) throw Engine.TypeError("Assignment to constant variable '" + name + "'");
    }
}

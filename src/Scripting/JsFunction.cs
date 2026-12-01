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
        var scope = new JsScope(Engine, _closure, isVarScope: true);
        if (!_node.IsArrow)
        {
            // Scripts run sloppy: a call without a receiver sees the global object as this.
            scope.SetThis(thisValue is null or JsUndefined ? Engine.Global : thisValue);
            if (_node.Body.UsesArguments) scope.Declare("arguments", Engine.NewArguments(args));
        }
        if (_node.SelfName is not null) scope.Declare(_node.SelfName, this);
        BindParameters(scope, args);
        _node.Body.Instantiate(scope);
        if (_node.ExpressionBody is not null) return _node.ExpressionBody.Evaluate(scope);
        var completion = JsBlockStmt.Run(_node.Body.Statements, scope);
        return completion == JsCompletion.Return ? Engine.TakeReturnValue() : JsUndefined.Value;
    }

    private void BindParameters(JsScope scope, object?[] args)
    {
        var parameters = _node.Parameters;
        for (int i = 0; i < parameters.Count; i++)
        {
            var p = parameters[i];
            if (p.IsRest)
            {
                scope.Declare(p.Name, Engine.NewArray(args.Skip(i)));
                return;
            }
            object? value = i < args.Length ? args[i] : JsUndefined.Value;
            if (value is JsUndefined && p.Default is not null) value = p.Default.Evaluate(scope);
            scope.Declare(p.Name, value);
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

    public override object? Call(object? thisValue, object?[] args) => _target.Call(_boundThis, _boundArgs.Concat(args).ToArray());

    public override object? Construct(object?[] args) => _target.Construct(_boundArgs.Concat(args).ToArray());
}

/// <summary>A scope's variables. The global scope reads and writes the global object's properties;
/// a var scope (a function's, or the global one) also holds the receiver a call runs on.</summary>
internal sealed class JsScope
{
    private readonly JsObject? _globalObject;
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

    public JsEngine Engine { get; }

    public JsScope? Parent { get; }

    public bool IsVarScope { get; }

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

    /// <summary>A let, const, parameter or function binding in this scope.</summary>
    public void Declare(string name, object? value, bool isConst = false)
    {
        (_vars ??= new Dictionary<string, object?>(StringComparer.Ordinal))[name] = value;
        if (isConst) (_consts ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);
        else _consts?.Remove(name);
    }

    /// <summary>A var: declared once in the var scope, undefined until assigned.</summary>
    public void DeclareVar(string name)
    {
        var s = VarScope;
        if (s._vars is not null && s._vars.ContainsKey(name)) return;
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
        if (_globalObject is not null && (_vars is null || !_vars.ContainsKey(name))) _globalObject.Set(name, function);
        else Declare(name, function);
    }

    public bool TryGet(string name, out object? value)
    {
        for (var s = this; s is not null; s = s.Parent)
        {
            if (s._vars is not null && s._vars.TryGetValue(name, out value)) return true;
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

    /// <summary>An assignment to a name: the nearest binding takes it; a name nothing declares becomes a global property.</summary>
    public void Assign(string name, object? value)
    {
        for (var s = this; s is not null; s = s.Parent)
        {
            if (s._vars is not null && s._vars.ContainsKey(name))
            {
                if (s._consts is not null && s._consts.Contains(name)) throw Engine.TypeError("Assignment to constant variable '" + name + "'");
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
}

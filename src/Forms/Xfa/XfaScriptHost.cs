using System.Xml;
using Aspose.Pdf.Scripting;

namespace Aspose.Pdf.Forms.Xfa;

/// <summary>The second reading of a render's XFA script: a script the runner gave up on (it read a name it
/// cannot resolve, met a construct it does not run, or a statement of it failed) runs again on the JavaScript
/// engine, over the form's nodes. The rule of the render stands: a script decides only when it runs to its end
/// without reading anything this host does not model, and then its writes (values, presence, access, geometry,
/// captions) land together; otherwise the form stays as the runner left it.</summary>
internal sealed partial class XfaScriptHost
{
    /// <summary>A form script is a few lines: a run longer than this is a loop that never ends.</summary>
    private const long MaxScriptSteps = 1_000_000;

    private readonly XfaScriptRunner _runner;
    private readonly XfaFormModel _model;
    private readonly JsEngine _engine;
    private readonly Dictionary<XfaNode, NodeObject> _nodes = new();
    private readonly Dictionary<string, JsFunctionBody?> _programs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsObject?> _scriptObjects = new(StringComparer.Ordinal);
    private readonly List<(XfaNode Node, string Property, string? Value)> _writes = new();
    private XfaNode _self;
    private bool _running;

    /// <summary>The running script read something the host does not model: it decides nothing.</summary>
    private bool _unknown;

    public XfaScriptHost(XfaScriptRunner runner, XfaFormModel model)
    {
        _runner = runner;
        _model = model;
        _self = model.Root;
        _engine = new JsEngine(new JsLimits { MaxSteps = MaxScriptSteps });
        _engine.NameResolver = ResolveName;
        InstallGlobals();
    }

    /// <summary>Runs a script for its node and applies its writes when it decides; true when it did.</summary>
    public bool Run(string source, XfaNode self)
    {
        if (_running || Program(source) is not { } program) return false;
        _running = true;
        var outer = _self;
        _self = self;
        _unknown = false;
        _writes.Clear();
        try
        {
            _engine.ExecuteModule(program, new JsObject(null), Wrap(self));
        }
        catch (Exception e) when (e is JsThrowException or JsLimitExceededException)
        {
            return false;
        }
        finally
        {
            _self = outer;
            _running = false;
        }
        if (_unknown) return false;
        foreach (var (node, property, value) in _writes) Apply(node, property, value);
        return true;
    }

    private JsFunctionBody? Program(string source)
    {
        if (_programs.TryGetValue(source, out var program)) return program;
        try { program = _engine.Parse(source); }
        catch (JsSyntaxException) { program = null; }
        _programs[source] = program;
        return program;
    }

    /// <summary>Marks the run undecided and answers undefined.</summary>
    private object? Unknown()
    {
        _unknown = true;
        return JsUndefined.Value;
    }

    // ---- writes ----

    /// <summary>The value a pending write of the running script gives a node's property, if it made one.</summary>
    private bool TryPending(XfaNode node, string property, out string? value)
    {
        for (int i = _writes.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_writes[i].Node, node) || _writes[i].Property != property) continue;
            value = _writes[i].Value;
            return true;
        }
        value = null;
        return false;
    }

    private void Write(XfaNode node, string property, object? value)
        => _writes.Add((node, property, value is null or JsUndefined ? null : _engine.ToString(value)));

    private static void Apply(XfaNode node, string property, string? value)
    {
        switch (property)
        {
            case "presence": node.Presence = value ?? string.Empty; break;
            case "access": node.Access = value ?? string.Empty; break;
            case "caption": node.CaptionText = value ?? string.Empty; break;
            case "rawValue":
                node.RawValue = string.IsNullOrEmpty(value) ? null : value;
                node.RawAssigned = true;
                node.RawWriteDropped = false;
                break;
            default:
                (node.Geometry ??= new Dictionary<string, string>(StringComparer.Ordinal))[property] = value ?? string.Empty;
                break;
        }
    }

    // ---- names ----

    private NodeObject Wrap(XfaNode node)
    {
        if (!_nodes.TryGetValue(node, out var wrapped)) _nodes[node] = wrapped = new NodeObject(this, node);
        return wrapped;
    }

    private object? WrapOrNull(XfaNode? node) => node is null ? null : Wrap(node);

    /// <summary>A name no scope of the script declares: the form's root, its data, a script object or form
    /// variable, an instance manager (_name), or a node found from the running script's node outward.</summary>
    private bool ResolveName(string name, out object? value)
    {
        value = name switch
        {
            "$" or "$form" or "$record" => Wrap(_model.Root),
            "$data" => _model.Data is { } data ? new DataObject(this, data) : Unknown(),
            _ => null,
        };
        if (value is not null) return true;
        if (name == _model.Root.Name) { value = Wrap(_model.Root); return true; }
        if (ScriptObject(name) is { } module) { value = module; return true; }
        if (XfaScriptRunner.ResolveUnqualifiedNode(_self, name) is { } node) { value = Wrap(node); return true; }
        if (InstanceManagerOf(_self, name, upward: true) is { } manager) { value = manager; return true; }
        return false;
    }

    /// <summary>A script object (a subform's variables script) loaded once into an object of its own, or a form
    /// variable's text; null when the form has none of that name.</summary>
    private object? ScriptObject(string name)
    {
        if (_scriptObjects.TryGetValue(name, out var loaded)) return loaded;
        _scriptObjects[name] = null;
        if (XfaScriptRunner.NamedElement(_model.Root, name) is not { } element) return null;
        if (element.LocalName != "script") return _scriptObjects[name] = (JsObject?)FormVariable(element.InnerText);
        if (Program(element.InnerText) is not { } program) return null;
        var module = _engine.NewObject();
        _engine.ExecuteModule(program, module, Wrap(_model.Root));
        _scriptObjects[name] = module;
        return module;
    }

    private object? InstanceManagerOf(XfaNode from, string name, bool upward)
    {
        if (name.Length < 2 || name[0] != '_') return null;
        var managed = upward ? XfaScriptRunner.ResolveUnqualifiedNode(from, name.Substring(1)) : from.Child(name.Substring(1));
        return managed is null ? null : InstanceManager(managed);
    }

    private JsObject InstanceManager(XfaNode node)
    {
        var manager = _engine.NewObject();
        manager.SetOwn("count", (double)XfaScriptRunner.OccurrencesOf(node));
        foreach (var method in new[] { "addInstance", "removeInstance", "setInstances", "insertInstance", "moveInstance" })
            _engine.Method(manager, method, 1, (_, _) => Unknown());
        return manager;
    }

    private object? ResolveNode(XfaNode baseNode, object?[] args)
    {
        var som = _engine.ToString(JsEngine.Arg(args, 0));
        return _runner.ResolveSomForHost(baseNode, som) is { } node ? Wrap(node) : Unknown();
    }

    private object? ResolveNodes(XfaNode baseNode, object?[] args)
    {
        var found = _runner.ResolveNodesForHost(baseNode, _engine.ToString(JsEngine.Arg(args, 0)));
        if (found is null) return Unknown();
        return _engine.NewArray(found.Select(n => (object?)Wrap(n)));
    }
}

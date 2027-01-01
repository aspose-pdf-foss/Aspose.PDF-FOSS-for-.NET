namespace Aspose.Pdf.Scripting;

/// <summary>
/// new Proxy(target, handler): an object that stands before another. A read, a write, an "in" test, a delete
/// and a listing of its keys go to the handler's trap for it (get, set, has, deleteProperty, ownKeys) and,
/// where the handler has none, to the target itself.
/// </summary>
internal sealed class JsProxy : JsObject
{
    private readonly JsObject _target;
    private readonly JsObject _handler;

    public JsProxy(JsObject target, JsObject handler) : base(target.Prototype)
    {
        _target = target;
        _handler = handler;
    }

    public override string ClassName => _target.ClassName;

    private JsFunction? Trap(string name) => _handler.Get(name) as JsFunction;

    /// <summary>A read: what the get trap answers is the value, whatever the target holds.</summary>
    public override bool TryGetOwn(string key, out object? value)
    {
        if (Trap("get") is { } get)
        {
            value = get.Call(_handler, new object?[] { _target, key, this });
            return true;
        }
        value = _target.Get(key);
        return _target.HasProperty(key);
    }

    public override bool HasOwn(string key) =>
        Trap("has") is { } has ? JsEngine.ToBoolean(has.Call(_handler, new object?[] { _target, key })) : _target.HasProperty(key);

    public override void Set(string key, object? value)
    {
        if (Trap("set") is { } set) set.Call(_handler, new[] { _target, key, value, this });
        else _target.Set(key, value);
    }

    public override void SetOwn(string key, object? value) => Set(key, value);

    public override bool DeleteOwn(string key) =>
        Trap("deleteProperty") is { } delete ? JsEngine.ToBoolean(delete.Call(_handler, new object?[] { _target, key })) : _target.DeleteOwn(key);

    public override bool OwnKeysAreDistinct => false;

    public override IEnumerable<string> OwnKeys(bool includeHidden = false) =>
        Trap("ownKeys")?.Call(_handler, new object?[] { _target }) is JsArray keys
            ? keys.Items.OfType<string>().ToList()
            : _target.OwnKeys(includeHidden);

    public override bool IsEnumerable(string key) => _target.IsEnumerable(key);
}

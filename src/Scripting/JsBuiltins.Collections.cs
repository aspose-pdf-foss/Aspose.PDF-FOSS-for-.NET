using System.Runtime.CompilerServices;

namespace Aspose.Pdf.Scripting;

/// <summary>A Map, a Set, a WeakMap or a WeakSet as scripts hold it: its entries in the order they were added,
/// a key found by the equality of Map keys (NaN is NaN, an object is itself). A set's entry holds its value
/// as key and as value. An entry taken out leaves its place empty, so a walk over the entries goes on past it
/// and reaches the ones added meanwhile.</summary>
internal sealed class JsCollection : JsObject
{
    private readonly Dictionary<object, int> _index = new(KeyComparer.Instance);
    private List<KeyValuePair<object?, object?>?> _entries = new();
    private readonly string _className;

    public JsCollection(JsObject prototype, string className) : base(prototype) => _className = className;

    public override string ClassName => _className;

    /// <summary>True for a Set and a WeakSet: what is walked is the values, not the pairs.</summary>
    public bool IsSet => _className is "Set" or "WeakSet";

    public int Count => _index.Count;

    public bool Has(object? key) => _index.ContainsKey(key ?? NullKey);

    public object? Get(object? key) =>
        _index.TryGetValue(key ?? NullKey, out var at) ? _entries[at]!.Value.Value : JsUndefined.Value;

    public void Put(object? key, object? value)
    {
        // (a negative zero is the key zero)
        if (key is double number && number == 0) key = 0.0;
        if (_index.TryGetValue(key ?? NullKey, out var at)) _entries[at] = new(key, value);
        else
        {
            _index[key ?? NullKey] = _entries.Count;
            _entries.Add(new(key, value));
        }
    }

    public bool Remove(object? key)
    {
        if (!_index.Remove(key ?? NullKey, out var at)) return false;
        _entries[at] = null;
        return true;
    }

    public void Clear()
    {
        _index.Clear();
        // (a walk under way holds the list it started on, emptied here, and so ends)
        for (var i = 0; i < _entries.Count; i++) _entries[i] = null;
        _entries = new();
    }

    /// <summary>The entries as they stand while they are walked: one added during the walk is reached, one
    /// taken out before the walk comes to it is not.</summary>
    public IEnumerable<KeyValuePair<object?, object?>> Entries()
    {
        var entries = _entries;
        for (var i = 0; i < entries.Count; i++)
            if (entries[i] is { } entry) yield return entry;
    }

    private static readonly object NullKey = new();

    private sealed class KeyComparer : IEqualityComparer<object>
    {
        public static readonly KeyComparer Instance = new();

        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y) || JsEngine.SameValueZero(x, y);

        public int GetHashCode(object key) => key switch
        {
            double number => number == 0 ? 0 : number.GetHashCode(),
            string text => StringComparer.Ordinal.GetHashCode(text),
            bool flag => flag.GetHashCode(),
            _ => RuntimeHelpers.GetHashCode(key),
        };
    }
}

/// <summary>What keys(), values() and entries() answer: an object whose next() gives the following value and
/// says when there is none left; a for-of, a spread and Array.from read it to its end.</summary>
internal sealed class JsIterator : JsObject
{
    private readonly IEnumerator<object?> _values;

    public JsIterator(JsObject prototype, IEnumerable<object?> values) : base(prototype) => _values = values.GetEnumerator();

    public override string ClassName => "Iterator";

    public bool MoveNext(out object? value)
    {
        var more = _values.MoveNext();
        value = more ? _values.Current : JsUndefined.Value;
        return more;
    }

    public IEnumerable<object?> Rest()
    {
        while (MoveNext(out var value)) yield return value;
    }
}

// Map, Set, WeakMap and WeakSet.
internal sealed partial class JsEngine
{
    private JsObject _iteratorPrototype = null!;

    private void InstallCollections()
    {
        _iteratorPrototype = new JsObject(ObjectPrototype);
        Method(_iteratorPrototype, "next", 0, (t, _) => IteratorNext(t));
        _iteratorPrototype.DefineHidden(IteratorSymbol.Key, NewFunction("[Symbol.iterator]", 0, (t, _) => t));
        InstallCollection("Map", weak: false);
        InstallCollection("Set", weak: false);
        InstallCollection("WeakMap", weak: true);
        InstallCollection("WeakSet", weak: true);
    }

    /// <summary>One collection type: a weak one takes objects only as keys and is neither counted nor walked.</summary>
    private void InstallCollection(string name, bool weak)
    {
        var p = new JsObject(ObjectPrototype);
        var isSet = name.EndsWith("Set", StringComparison.Ordinal);
        JsCollection This(object? thisValue) => thisValue is JsCollection c && c.ClassName == name
            ? c
            : throw TypeError(name + ".prototype method called on a value that is not a " + name);
        object? Key(object? key) => !weak || key is JsObject ? key : throw TypeError("Invalid value used in a " + name);
        object? Construct(object?[] args)
        {
            var collection = new JsCollection(p, name);
            if (Arg(args, 0) is { } source and not JsUndefined)
                foreach (var item in IterateValues(source))
                {
                    if (isSet) collection.Put(Key(item), item);
                    else if (item is JsObject pair) collection.Put(Key(pair.Get("0")), pair.Get("1"));
                    else throw TypeError("Iterator value " + ToString(item) + " is not an entry object");
                }
            return collection;
        }
        Constructor(name, 0, p, (_, _) => throw TypeError("Constructor " + name + " requires 'new'"), Construct);
        Method(p, "has", 1, (t, a) => This(t).Has(Arg(a, 0)));
        Method(p, "delete", 1, (t, a) => This(t).Remove(Arg(a, 0)));
        if (isSet) Method(p, "add", 1, (t, a) => { This(t).Put(Key(Arg(a, 0)), Arg(a, 0)); return t; });
        else
        {
            Method(p, "get", 1, (t, a) => This(t).Get(Arg(a, 0)));
            Method(p, "set", 2, (t, a) => { This(t).Put(Key(Arg(a, 0)), Arg(a, 1)); return t; });
        }
        if (weak) return;
        Method(p, "clear", 0, (t, _) => { This(t).Clear(); return JsUndefined.Value; });
        Method(p, "forEach", 1, (t, a) => CollectionForEach(This(t), Arg(a, 0), Arg(a, 1)));
        Method(p, "keys", 0, (t, _) => NewIterator(This(t).Entries().Select(e => e.Key)));
        Method(p, "values", 0, (t, _) => NewIterator(This(t).Entries().Select(e => e.Value)));
        Method(p, "entries", 0, (t, _) => NewIterator(This(t).Entries().Select(e => (object?)NewArray(new[] { e.Key, e.Value }))));
        p.DefineHidden(IteratorSymbol.Key, p.Get(isSet ? "values" : "entries"));
        p.DefineHidden(ToStringTagSymbol.Key, name);
        p.DefineHidden("size", new JsAccessor { Getter = NewFunction("size", 0, (t, _) => (double)This(t).Count) });
    }

    private object? CollectionForEach(JsCollection collection, object? callback, object? thisArg)
    {
        if (callback is not JsFunction f) throw TypeError(ToString(callback) + " is not a function");
        foreach (var entry in collection.Entries()) f.Call(thisArg, new[] { entry.Value, entry.Key, collection });
        return JsUndefined.Value;
    }

    private JsIterator NewIterator(IEnumerable<object?> values) => new(_iteratorPrototype, values);

    private object? IteratorNext(object? thisValue)
    {
        if (thisValue is not JsIterator iterator) throw TypeError("next called on a value that is not an iterator");
        var result = NewObject();
        var more = iterator.MoveNext(out var value);
        result.SetOwn("value", value);
        result.SetOwn("done", !more);
        return result;
    }

    /// <summary>What a for-of, a spread and Array.from read from a collection: a map's pairs, a set's values.</summary>
    private IEnumerable<object?> IterateCollection(JsCollection collection) => collection.IsSet
        ? collection.Entries().Select(e => e.Value)
        : collection.Entries().Select(e => (object?)NewArray(new[] { e.Key, e.Value }));
}

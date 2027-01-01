using System.Globalization;

// JavaScript compares numbers exactly (0.1 + 0.2 !== 0.3 is the language): no tolerance belongs here.
#pragma warning disable S1244

namespace Aspose.Pdf.Scripting;

/// <summary>A JavaScript object: string-keyed properties kept in the order they were added (array
/// indices first, ascending), a prototype the reads fall back to, and the keys a for-in or
/// Object.keys does not list. A host object overrides the own-property members.</summary>
internal class JsObject
{
    private const int NotFound = -1;
    private const int FirstRoom = 4;

    /// <summary>Up to this many properties are looked through one by one; an object with more finds them by an index.</summary>
    private const int LinearMax = 8;

    // The own properties side by side, in the order they were added: most objects have a few, and two arrays
    // hold them in less room than a dictionary and a key list.
    private string[]? _names;
    private object?[]? _values;
    private bool[]? _hiddenAt;
    private int _count;
    private Dictionary<string, int>? _index;

    /// <summary>The keys marked hidden that the object does not keep itself (a subclass keeps them, or the object
    /// refused them): hidden still, should they turn up here.</summary>
    private HashSet<string>? _hiddenElsewhere;

    public JsObject(JsObject? prototype) { Prototype = prototype; }

    /// <summary>The object reads fall back to; null ends the chain.</summary>
    public JsObject? Prototype { get; set; }

    /// <summary>What Object.prototype.toString reports: "[object " + ClassName + "]".</summary>
    public virtual string ClassName => "Object";

    /// <summary>A frozen object takes no new property and keeps the values it has.</summary>
    public bool Frozen { get; set; }

    /// <summary>An object that is not extensible takes no new property; the ones it has stay as they are,
    /// to be changed or deleted.</summary>
    public bool NotExtensible { get; set; }

    /// <summary>The object's own value for <paramref name="key"/> (an accessor stays a <see cref="JsAccessor"/>).</summary>
    public virtual bool TryGetOwn(string key, out object? value)
    {
        int at = IndexOf(key);
        value = at < 0 ? null : _values![at];
        return at >= 0;
    }

    /// <summary>Creates or replaces the object's own value for <paramref name="key"/>.</summary>
    public virtual void SetOwn(string key, object? value)
    {
        if (Frozen) return;
        int at = IndexOf(key);
        if (at >= 0) _values![at] = value;
        else if (!NotExtensible) Append(key, value);
    }

    /// <summary>Makes room for the properties an object literal is about to give the object.</summary>
    public void Reserve(int properties)
    {
        if (_names is null && properties > 0) Grow(properties);
    }

    public virtual bool HasOwn(string key) => IndexOf(key) >= 0;

    public virtual bool DeleteOwn(string key)
    {
        if (Frozen) return false;
        int at = IndexOf(key);
        if (at < 0) return true;
        _count--;
        Array.Copy(_names!, at + 1, _names!, at, _count - at);
        Array.Copy(_values!, at + 1, _values!, at, _count - at);
        if (_hiddenAt is not null) Array.Copy(_hiddenAt, at + 1, _hiddenAt, at, _count - at);
        _names![_count] = null!;
        _values![_count] = null;
        if (_hiddenAt is not null) _hiddenAt[_count] = false;
        if (_index is null) return true;
        _index.Remove(key);
        for (int i = at; i < _count; i++) _index[_names[i]] = i;
        return true;
    }

    /// <summary>The own keys, array indices first in ascending order, then the rest as they were
    /// added; the hidden ones only when asked for.</summary>
    public virtual IEnumerable<string> OwnKeys(bool includeHidden = false)
    {
        if (_count == 0) return Array.Empty<string>();
        var list = new List<string>(_count);
        bool indexed = false;
        for (int i = 0; i < _count; i++)
        {
            if (!includeHidden && _hiddenAt is not null && _hiddenAt[i]) continue;
            var key = _names![i];
            if (JsSymbol.IsKey(key)) continue;
            list.Add(key);
            indexed |= key.Length > 0 && key[0] <= '9' && TryArrayIndex(key, out _);
        }
        if (!indexed) return list;
        var indices = list.Where(k => TryArrayIndex(k, out _)).OrderBy(k => int.Parse(k, CultureInfo.InvariantCulture));
        return indices.Concat(list.Where(k => !TryArrayIndex(k, out _))).ToList();
    }

    /// <summary>The key texts of the own properties that symbols name, in the order they were added.</summary>
    public IEnumerable<string> OwnSymbolKeys()
    {
        for (int i = 0; i < _count; i++)
        {
            if (JsSymbol.IsKey(_names![i])) yield return _names[i];
        }
    }

    /// <summary>The own keys never name a key twice. A host object that gathers its keys from more than one
    /// place says no, and a for-in then drops the repeats.</summary>
    public virtual bool OwnKeysAreDistinct => true;

    /// <summary>Whether a for-in or Object.keys lists the own key.</summary>
    public virtual bool IsEnumerable(string key)
    {
        int at = IndexOf(key);
        if (at >= 0) return _hiddenAt is null || !_hiddenAt[at];
        return _hiddenElsewhere is null || !_hiddenElsewhere.Contains(key);
    }

    /// <summary>Sets an own property for-in and Object.keys do not list (a built-in method).</summary>
    public void DefineHidden(string key, object? value)
    {
        SetOwn(key, value);
        int at = IndexOf(key);
        if (at >= 0) (_hiddenAt ??= new bool[_names!.Length])[at] = true;
        else (_hiddenElsewhere ??= new HashSet<string>(StringComparer.Ordinal)).Add(key);
    }

    /// <summary>Where the own key stands among the object's properties, or <see cref="NotFound"/>.</summary>
    private int IndexOf(string key)
    {
        if (_index is not null) return _index.TryGetValue(key, out int at) ? at : NotFound;
        var names = _names;
        for (int i = 0; i < _count; i++)
        {
            if (names![i] == key) return i;
        }
        return NotFound;
    }

    private void Append(string key, object? value)
    {
        if (_names is null || _count == _names.Length) Grow(_count == 0 ? FirstRoom : _count * 2);
        _names![_count] = key;
        _values![_count] = value;
        if (_hiddenElsewhere is not null && _hiddenElsewhere.Remove(key)) (_hiddenAt ??= new bool[_names.Length])[_count] = true;
        _count++;
        if (_index is not null) _index[key] = _count - 1;
        else if (_count > LinearMax) BuildIndex();
    }

    private void Grow(int room)
    {
        Array.Resize(ref _names, room);
        Array.Resize(ref _values, room);
        if (_hiddenAt is not null) Array.Resize(ref _hiddenAt, room);
    }

    private void BuildIndex()
    {
        _index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < _count; i++) _index[_names![i]] = i;
    }

    public object? Get(string key) => Get(key, this);

    /// <summary>The value up the prototype chain; an accessor runs its getter on <paramref name="receiver"/>.</summary>
    public object? Get(string key, object? receiver)
    {
        for (var o = this; o is not null; o = o.Prototype)
        {
            if (o.TryGetOwn(key, out var value)) return value is JsAccessor accessor ? accessor.Get(receiver) : value;
        }
        return JsUndefined.Value;
    }

    /// <summary>An assignment: an accessor the key reaches takes it; otherwise the object's own value changes.</summary>
    public virtual void Set(string key, object? value)
    {
        for (var o = this; o is not null; o = o.Prototype)
        {
            if (!o.TryGetOwn(key, out var found)) continue;
            if (found is JsAccessor accessor) { accessor.Set(this, value); return; }
            break;
        }
        SetOwn(key, value);
    }

    public bool HasProperty(string key)
    {
        for (var o = this; o is not null; o = o.Prototype)
        {
            if (o.HasOwn(key)) return true;
        }
        return false;
    }

    /// <summary>A canonical array index ("0", "17"; not "01" or "-1").</summary>
    public static bool TryArrayIndex(string key, out int index)
    {
        index = 0;
        if (key.Length == 0 || key.Length > 10 || (key[0] == '0' && key.Length > 1)) return false;
        long n = 0;
        foreach (var c in key)
        {
            if (c < '0' || c > '9') return false;
            n = n * 10 + (c - '0');
        }
        if (n >= int.MaxValue) return false;
        index = (int)n;
        return true;
    }
}

/// <summary>An array (or an arguments object): its elements in a list, its length the list's count.</summary>
internal sealed class JsArray : JsObject
{
    /// <summary>How far past its end an assignment may grow an array; farther keys are plain properties.</summary>
    private const int MaxGrowthGap = 1 << 16;

    private readonly string _className;
    private readonly int _maxLength;

    public JsArray(JsObject? prototype, List<object?> items, int maxLength, string className = "Array") : base(prototype)
    {
        Items = items;
        _maxLength = maxLength;
        _className = className;
    }

    public List<object?> Items { get; }

    public override string ClassName => _className;

    public bool IsArray => _className == "Array";

    public override bool TryGetOwn(string key, out object? value)
    {
        if (key == "length") { value = (double)Items.Count; return true; }
        if (TryArrayIndex(key, out var i) && i < Items.Count)
        {
            value = Items[i];
            return !ReferenceEquals(value, JsUndefined.Hole);
        }
        return base.TryGetOwn(key, out value);
    }

    public override void SetOwn(string key, object? value)
    {
        if (Frozen) return;
        if (key == "length") { SetLength(value is double d ? d : double.NaN); return; }
        if (TryArrayIndex(key, out var i) && i < Items.Count + MaxGrowthGap) { SetIndex(i, value); return; }
        base.SetOwn(key, value);
    }

    public override bool HasOwn(string key)
        => key == "length" || (TryArrayIndex(key, out var i) && i < Items.Count && !IsHole(i)) || base.HasOwn(key);

    public override bool DeleteOwn(string key)
    {
        if (Frozen) return false;
        if (TryArrayIndex(key, out var i) && i < Items.Count) { Items[i] = JsUndefined.Hole; return true; }
        return key != "length" && base.DeleteOwn(key);
    }

    public override IEnumerable<string> OwnKeys(bool includeHidden = false)
    {
        var indices = Enumerable.Range(0, Items.Count).Where(i => !IsHole(i)).Select(i => i.ToString(CultureInfo.InvariantCulture));
        var rest = base.OwnKeys(includeHidden);
        return includeHidden ? indices.Concat(new[] { "length" }).Concat(rest) : indices.Concat(rest);
    }

    public override bool IsEnumerable(string key) => key != "length" && base.IsEnumerable(key);

    /// <summary>Whether the index, one below the length, has no element.</summary>
    public bool IsHole(int index) => ReferenceEquals(Items[index], JsUndefined.Hole);

    /// <summary>The value read at an index below the length: the element, or undefined where there is none.</summary>
    public object? At(int index) => Plain(Items[index]);

    /// <summary>A value taken out of an array's list as a script sees it: a hole reads as undefined.</summary>
    public static object? Plain(object? item) => ReferenceEquals(item, JsUndefined.Hole) ? JsUndefined.Value : item;

    /// <summary>Stores an element, leaving holes between the end and it.</summary>
    public void SetIndex(int index, object? value)
    {
        if (Frozen || NotExtensible && index >= Items.Count) return;
        if (index >= _maxLength) throw new JsLimitExceededException("An array grew past " + _maxLength + " elements.");
        while (Items.Count <= index) Items.Add(JsUndefined.Hole);
        Items[index] = Plain(value);
    }

    public void SetLength(double length)
    {
        if (double.IsNaN(length) || length < 0 || length != Math.Floor(length) || length > uint.MaxValue)
            throw new JsLimitExceededException("Invalid array length.");
        if (length > _maxLength) throw new JsLimitExceededException("An array grew past " + _maxLength + " elements.");
        var n = (int)length;
        if (n < Items.Count) Items.RemoveRange(n, Items.Count - n);
        while (Items.Count < n) Items.Add(JsUndefined.Hole);
    }
}

/// <summary>A boxed primitive (new String("a"), new Number(1), Object(true)): an object whose value
/// is the primitive.</summary>
internal sealed class JsPrimitiveObject : JsObject
{
    private readonly string _className;

    public JsPrimitiveObject(JsObject? prototype, object primitive, string className) : base(prototype)
    {
        Primitive = primitive;
        _className = className;
    }

    public object Primitive { get; }

    public override string ClassName => _className;

    public override bool TryGetOwn(string key, out object? value)
    {
        if (Primitive is string s)
        {
            if (key == "length") { value = (double)s.Length; return true; }
            if (TryArrayIndex(key, out var i) && i < s.Length) { value = s[i].ToString(); return true; }
        }
        return base.TryGetOwn(key, out value);
    }
}

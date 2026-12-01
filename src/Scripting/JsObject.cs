using System.Globalization;

// JavaScript compares numbers exactly (0.1 + 0.2 !== 0.3 is the language): no tolerance belongs here.
#pragma warning disable S1244

namespace Aspose.Pdf.Scripting;

/// <summary>A JavaScript object: string-keyed properties kept in the order they were added (array
/// indices first, ascending), a prototype the reads fall back to, and the keys a for-in or
/// Object.keys does not list. A host object overrides the own-property members.</summary>
internal class JsObject
{
    private Dictionary<string, object?>? _values;
    private List<string>? _keys;
    private HashSet<string>? _hidden;

    public JsObject(JsObject? prototype) { Prototype = prototype; }

    /// <summary>The object reads fall back to; null ends the chain.</summary>
    public JsObject? Prototype { get; set; }

    /// <summary>What Object.prototype.toString reports: "[object " + ClassName + "]".</summary>
    public virtual string ClassName => "Object";

    /// <summary>A frozen object takes no new property and keeps the values it has.</summary>
    public bool Frozen { get; set; }

    /// <summary>The object's own value for <paramref name="key"/> (an accessor stays a <see cref="JsAccessor"/>).</summary>
    public virtual bool TryGetOwn(string key, out object? value)
    {
        if (_values is not null && _values.TryGetValue(key, out value)) return true;
        value = null;
        return false;
    }

    /// <summary>Creates or replaces the object's own value for <paramref name="key"/>.</summary>
    public virtual void SetOwn(string key, object? value)
    {
        if (Frozen) return;
        _values ??= new Dictionary<string, object?>(StringComparer.Ordinal);
        _keys ??= new List<string>();
        if (!_values.ContainsKey(key)) _keys.Add(key);
        _values[key] = value;
    }

    public virtual bool HasOwn(string key) => _values is not null && _values.ContainsKey(key);

    public virtual bool DeleteOwn(string key)
    {
        if (Frozen) return false;
        if (_values is null || !_values.Remove(key)) return true;
        _keys!.Remove(key);
        _hidden?.Remove(key);
        return true;
    }

    /// <summary>The own keys, array indices first in ascending order, then the rest as they were
    /// added; the hidden ones only when asked for.</summary>
    public virtual IEnumerable<string> OwnKeys(bool includeHidden = false)
    {
        if (_keys is null) return Array.Empty<string>();
        var visible = includeHidden || _hidden is null ? _keys : _keys.Where(k => !_hidden.Contains(k));
        var list = visible.ToList();
        if (!list.Exists(k => TryArrayIndex(k, out _))) return list;
        var indices = list.Where(k => TryArrayIndex(k, out _)).OrderBy(k => int.Parse(k, CultureInfo.InvariantCulture));
        return indices.Concat(list.Where(k => !TryArrayIndex(k, out _))).ToList();
    }

    /// <summary>Whether a for-in or Object.keys lists the own key.</summary>
    public virtual bool IsEnumerable(string key) => _hidden is null || !_hidden.Contains(key);

    /// <summary>Sets an own property for-in and Object.keys do not list (a built-in method).</summary>
    public void DefineHidden(string key, object? value)
    {
        SetOwn(key, value);
        (_hidden ??= new HashSet<string>(StringComparer.Ordinal)).Add(key);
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
        if (TryArrayIndex(key, out var i) && i < Items.Count) { value = Items[i]; return true; }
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
        => key == "length" || (TryArrayIndex(key, out var i) && i < Items.Count) || base.HasOwn(key);

    public override bool DeleteOwn(string key)
    {
        if (Frozen) return false;
        if (TryArrayIndex(key, out var i) && i < Items.Count) { Items[i] = JsUndefined.Value; return true; }
        return key != "length" && base.DeleteOwn(key);
    }

    public override IEnumerable<string> OwnKeys(bool includeHidden = false)
    {
        var indices = Enumerable.Range(0, Items.Count).Select(i => i.ToString(CultureInfo.InvariantCulture));
        var rest = base.OwnKeys(includeHidden);
        return includeHidden ? indices.Concat(new[] { "length" }).Concat(rest) : indices.Concat(rest);
    }

    public override bool IsEnumerable(string key) => key != "length" && base.IsEnumerable(key);

    /// <summary>Stores an element, padding the list with undefined up to it.</summary>
    public void SetIndex(int index, object? value)
    {
        if (Frozen) return;
        if (index >= _maxLength) throw new JsLimitExceededException("An array grew past " + _maxLength + " elements.");
        while (Items.Count <= index) Items.Add(JsUndefined.Value);
        Items[index] = value;
    }

    public void SetLength(double length)
    {
        if (double.IsNaN(length) || length < 0 || length != Math.Floor(length) || length > uint.MaxValue)
            throw new JsLimitExceededException("Invalid array length.");
        if (length > _maxLength) throw new JsLimitExceededException("An array grew past " + _maxLength + " elements.");
        var n = (int)length;
        if (n < Items.Count) Items.RemoveRange(n, Items.Count - n);
        while (Items.Count < n) Items.Add(JsUndefined.Value);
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

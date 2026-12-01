using System.Collections;
using System.Collections.Generic;
using Aspose.Pdf.Core;

namespace Aspose.Pdf.Annotations;

/// <summary>Caption-position within a <see cref="LineAnnotation"/>.</summary>
public enum CaptionPosition
{
    Inline,
    Top,
}

/// <summary>Measure-units metadata attached to a <see cref="LineAnnotation"/>
/// (PDF 32000 §12.5.6.13 measure dictionaries). Stored only — the FOSS
/// renderer does not interpret measure entries at write time.</summary>
public class Measure
{
    /// <summary>Nested number-format list (public-API shape:
    /// <c>Measure+NumberFormatList</c>). Backed by an in-memory list.</summary>
    public class NumberFormatList
    {
        private readonly List<NumberFormat> _items = new();

        public NumberFormatList() { }
        public NumberFormatList(Measure measure) { }

        public int Count => _items.Count;

        // 1-based indexer to match the public collection convention.
        public NumberFormat this[int index]
        {
            get => _items[index - 1];
            set => _items[index - 1] = value;
        }

        public void Add(NumberFormat value) => _items.Add(value);
        public void Insert(int index, NumberFormat value) => _items.Insert(index, value);
        public void RemoveAt(int index) => _items.RemoveAt(index);
    }

    /// <summary>One number-format entry — describes how a measurement value
    /// is rendered (precision, separators, before/after text). Stored only.</summary>
    public class NumberFormat
    {
        public NumberFormat(Measure measure) { Owner = measure; }

        internal Measure? Owner { get; }

        public string AfterText { get; set; } = string.Empty;
        public string BeforeText { get; set; } = string.Empty;
        /// <summary>Conversion factor; legacy spelling preserved (Convresion, not Conversion).</summary>
        public double ConvresionFactor { get; set; } = 1.0;
        public int Denominator { get; set; } = 1;
        public bool ForceDenominator { get; set; }
        public FractionStyle FractionDisplayment { get; set; } = FractionStyle.ShowAsDecimal;
        public string FractionSeparator { get; set; } = "/";
        public int Precision { get; set; } = 2;
        public string ThousandsSeparator { get; set; } = ",";
        public string UnitLabel { get; set; } = string.Empty;

        /// <summary>How fractional values are rendered (decimal / fraction / round / truncate).</summary>
        public enum FractionStyle
        {
            ShowAsDecimal = 0,
            ShowAsFraction = 1,
            Round = 2,
            Truncate = 3,
        }
    }

    /// <summary>Construct a Measure bound to <paramref name="annotation"/>,
    /// populating the scale ratio and number-format lists from its /Measure
    /// dictionary (PDF 32000 §12.5.6.10) when present.</summary>
    public Measure(Annotation annotation)
    {
        Annotation = annotation;
        ParseFromAnnotation();
    }

    private void ParseFromAnnotation()
    {
        if (Annotation is null) return;
        var reader = Annotation.InternalReader;
        var annotDict = Annotation.Dict;
        if (reader is null || annotDict is null) return;
        if (reader.Resolve(annotDict.Get("Measure")) is not PdfDictionary m) return;

        if (reader.Resolve(m.Get("R")) is PdfString r) ScaleRatio = r.ToText();

        NumberFormatList ReadFormats(PdfObject? arrObj)
        {
            var list = new NumberFormatList(this);
            if (reader.Resolve(arrObj) is PdfArray arr)
                foreach (var item in arr)
                    if (reader.Resolve(item) is PdfDictionary nf)
                    {
                        var f = new NumberFormat(this);
                        if (reader.Resolve(nf.Get("U")) is PdfString u) f.UnitLabel = u.ToText();
                        f.ConvresionFactor = reader.Resolve(nf.Get("C")) switch
                        {
                            PdfInteger ci => ci.Value,
                            PdfReal cr => cr.Value,
                            _ => f.ConvresionFactor,
                        };
                        if (reader.Resolve(nf.Get("RD")) is PdfString rd) f.FractionSeparator = rd.ToText();
                        if (reader.Resolve(nf.Get("SS")) is PdfString ss) f.ThousandsSeparator = ss.ToText();
                        if (reader.Resolve(nf.Get("RT")) is PdfString rt) f.BeforeText = rt.ToText();
                        list.Add(f);
                    }
            return list;
        }

        DistanceFormat = ReadFormats(m.Get("D"));
        AreaFormat = ReadFormats(m.Get("A"));
        AngleFormat = ReadFormats(m.Get("T"));
        SlopeFormat = ReadFormats(m.Get("S"));
        XFormat = ReadFormats(m.Get("X"));
        YFormat = ReadFormats(m.Get("Y"));
    }

    /// <summary>The annotation this Measure decorates.</summary>
    public Annotation? Annotation { get; }

    /// <summary>Scale-ratio string (e.g. <c>"1 in = 10 ft"</c>).</summary>
    public string ScaleRatio { get; set; } = string.Empty;

    /// <summary>X/Y aspect-ratio factor (non-isotropic measure systems).</summary>
    public double XYFactor { get; set; } = 1.0;

    /// <summary>Origin point in user space for measure calculations.</summary>
    public Aspose.Pdf.Point Origin { get; set; } = new Aspose.Pdf.Point(0, 0);

    /// <summary>Linear-distance number-format list.</summary>
    public NumberFormatList DistanceFormat { get; set; } = new NumberFormatList();

    /// <summary>Area number-format list.</summary>
    public NumberFormatList AreaFormat { get; set; } = new NumberFormatList();

    /// <summary>Angle number-format list.</summary>
    public NumberFormatList AngleFormat { get; set; } = new NumberFormatList();

    /// <summary>Slope number-format list.</summary>
    public NumberFormatList SlopeFormat { get; set; } = new NumberFormatList();

    /// <summary>X-coordinate number-format list.</summary>
    public NumberFormatList XFormat { get; set; } = new NumberFormatList();

    /// <summary>Y-coordinate number-format list.</summary>
    public NumberFormatList YFormat { get; set; } = new NumberFormatList();

    /// <summary>Serialise this measure into the owning annotation's /Measure
    /// dictionary (PDF 32000 §12.5.6.10) — called when the annotation is added
    /// to a page, after the caller has finished configuring the lists (the DOM
    /// is mutated field-by-field, so an eager per-setter write-through would
    /// miss later assignments).</summary>
    internal void WriteTo(Aspose.Pdf.Core.PdfDictionary annotDict)
    {
        var hasContent = !string.IsNullOrEmpty(ScaleRatio)
            || DistanceFormat.Count > 0 || AreaFormat.Count > 0 || AngleFormat.Count > 0
            || SlopeFormat.Count > 0 || XFormat.Count > 0 || YFormat.Count > 0;
        if (!hasContent) return;

        var m = new Aspose.Pdf.Core.PdfDictionary();
        m.Set("Type", new Aspose.Pdf.Core.PdfName("Measure"));
        if (!string.IsNullOrEmpty(ScaleRatio))
            m.Set("R", Aspose.Pdf.Forms.Field.EncodePdfTextString(ScaleRatio));

        static Aspose.Pdf.Core.PdfDictionary FormatDict(NumberFormat f)
        {
            var d = new Aspose.Pdf.Core.PdfDictionary();
            d.Set("Type", new Aspose.Pdf.Core.PdfName("NumberFormat"));
            d.Set("U", Aspose.Pdf.Forms.Field.EncodePdfTextString(f.UnitLabel ?? string.Empty));
            d.Set("C", new Aspose.Pdf.Core.PdfReal(f.ConvresionFactor));
            d.Set("D", new Aspose.Pdf.Core.PdfInteger(f.Denominator));
            if (!string.IsNullOrEmpty(f.FractionSeparator) && f.FractionSeparator != "/")
                d.Set("RD", Aspose.Pdf.Forms.Field.EncodePdfTextString(f.FractionSeparator));
            if (!string.IsNullOrEmpty(f.ThousandsSeparator) && f.ThousandsSeparator != ",")
                d.Set("RT", Aspose.Pdf.Forms.Field.EncodePdfTextString(f.ThousandsSeparator));
            if (!string.IsNullOrEmpty(f.BeforeText))
                d.Set("PS", Aspose.Pdf.Forms.Field.EncodePdfTextString(f.BeforeText));
            if (!string.IsNullOrEmpty(f.AfterText))
                d.Set("SS", Aspose.Pdf.Forms.Field.EncodePdfTextString(f.AfterText));
            var fCode = f.FractionDisplayment switch
            {
                NumberFormat.FractionStyle.ShowAsFraction => "F",
                NumberFormat.FractionStyle.Round => "R",
                NumberFormat.FractionStyle.Truncate => "T",
                _ => "D",
            };
            d.Set("F", new Aspose.Pdf.Core.PdfName(fCode));
            return d;
        }

        void SetList(string key, NumberFormatList list)
        {
            if (list.Count == 0) return;
            var arr = new Aspose.Pdf.Core.PdfArray();
            for (var i = 1; i <= list.Count; i++) arr.Add(FormatDict(list[i]));
            m.Set(key, arr);
        }

        SetList("D", DistanceFormat);
        SetList("A", AreaFormat);
        SetList("T", AngleFormat);
        SetList("S", SlopeFormat);
        SetList("X", XFormat);
        SetList("Y", YFormat);
        annotDict.Set("Measure", m);
    }
}

/// <summary>Per-event PDF action slots for a widget annotation
/// (matches the public /AA-tree entry shape: 14 named events plus
/// the direct /A activation action). When bound to an annotation dictionary
/// (the normal case) each setter writes through to the live /AA tree (or /A for
/// <see cref="OnActivated"/>), so assignments survive save/reload. The FOSS
/// renderer does not dispatch widget actions, but the dictionary round-trips.</summary>
public class AnnotationActionCollection
{
    private readonly Dictionary<string, PdfAction?> _slots = new(System.StringComparer.Ordinal);
    private Aspose.Pdf.Core.PdfDictionary? _owner;
    private Aspose.Pdf.IO.PdfReader? _reader;

    // /AA event key for each property (OnActivated is the direct /A, handled separately).
    private const string ActivatedKey = "A";

    /// <summary>Creates an empty collection that is not attached to any annotation; its actions are kept in memory only.</summary>
    public AnnotationActionCollection() { }

    /// <summary>Bind this collection to the owning annotation dict so setters
    /// write through to /A and /AA (reader may be null for freshly created annotations).</summary>
    internal void Bind(Aspose.Pdf.Core.PdfDictionary owner, Aspose.Pdf.IO.PdfReader? reader)
    {
        _owner = owner;
        _reader = reader;
    }

    /// <summary>Populate a slot during read-back WITHOUT writing through (the
    /// value already lives in the dictionary).</summary>
    internal void Load(string key, PdfAction? action) => _slots[key] = action;

    private PdfAction? Get(string key) => _slots.TryGetValue(key, out var v) ? v : null;

    private void Set(string key, PdfAction? value)
    {
        _slots[key] = value;
        if (_owner is null) return;

        if (key == ActivatedKey)
        {
            if (value is null) _owner.Remove("A");
            else _owner.Set("A", value.Dict);
            return;
        }

        var aa = _reader is not null
            ? _reader.ResolveDict(_owner.Get("AA"))
            : _owner.Get("AA") as Aspose.Pdf.Core.PdfDictionary;
        if (value is null)
        {
            aa?.Remove(key);
            if (aa is not null && aa.Count == 0) _owner.Remove("AA");
            return;
        }
        if (aa is null)
        {
            aa = new Aspose.Pdf.Core.PdfDictionary();
            _owner.Set("AA", aa);
        }
        aa.Set(key, value.Dict);
    }

    /// <summary>Gets or sets the action run when the annotation is activated (the /A entry), or null when none is set.</summary>
    public PdfAction? OnActivated { get => Get(ActivatedKey); set => Set(ActivatedKey, value); }
    public PdfAction? OnCalculate { get => Get("C"); set => Set("C", value); }
    public PdfAction? OnClosePage { get => Get("PC"); set => Set("PC", value); }
    /// <summary>Gets or sets the action run when the mouse pointer enters the annotation area (/AA /E), or null when none is set.</summary>
    public PdfAction? OnEnter { get => Get("E"); set => Set("E", value); }
    /// <summary>Gets or sets the action run when the mouse pointer leaves the annotation area (/AA /X), or null when none is set.</summary>
    public PdfAction? OnExit { get => Get("X"); set => Set("X", value); }
    public PdfAction? OnFormat { get => Get("F"); set => Set("F", value); }
    public PdfAction? OnHidePage { get => Get("PI"); set => Set("PI", value); }
    public PdfAction? OnLostFocus { get => Get("Bl"); set => Set("Bl", value); }
    public PdfAction? OnModifyCharacter { get => Get("K"); set => Set("K", value); }
    public PdfAction? OnOpenPage { get => Get("PO"); set => Set("PO", value); }
    public PdfAction? OnPressMouseBtn { get => Get("D"); set => Set("D", value); }
    public PdfAction? OnReceiveFocus { get => Get("Fo"); set => Set("Fo", value); }
    public PdfAction? OnReleaseMouseBtn { get => Get("U"); set => Set("U", value); }
    public PdfAction? OnShowPage { get => Get("PV"); set => Set("PV", value); }
    public PdfAction? OnValidate { get => Get("V"); set => Set("V", value); }
}

/// <summary>Collection of <see cref="PdfAction"/> entries attached to an
/// annotation (or any other action-bearing PDF object). Indexed by
/// 1-based position to match the public API.</summary>
public class PdfActionCollection : IEnumerable<PdfAction>
{
    private readonly List<PdfAction> _actions = new();
    private Aspose.Pdf.Core.PdfDictionary? _owner;

    /// <summary>Creates an empty collection that is not attached to any annotation; added actions are kept in memory only.</summary>
    public PdfActionCollection() { }

    /// <summary>Number of actions in the collection.</summary>
    public int Count => _actions.Count;

    /// <summary>Bind this collection to the owning annotation dict so that <see cref="Add"/> /
    /// <see cref="Delete"/> write the action through to the dict's /A (+ /Next chain), and thus
    /// survive save. Called after the collection is populated from the dict, so read-back does not
    /// re-persist.</summary>
    internal void Bind(Aspose.Pdf.Core.PdfDictionary owner) => _owner = owner;

    /// <summary>1-based indexer for the action at <paramref name="index"/>.</summary>
    public PdfAction this[int index]
    {
        get
        {
            if (index < 1 || index > _actions.Count)
                throw new System.ArgumentOutOfRangeException(nameof(index));
            return _actions[index - 1];
        }
    }

    /// <summary>Append <paramref name="action"/> to the collection.</summary>
    public void Add(PdfAction action)
    {
        if (action is null) throw new System.ArgumentNullException(nameof(action));
        _actions.Add(action);
        Persist();
    }

    /// <summary>Remove the action at the given 1-based index.</summary>
    public void Delete(int index)
    {
        if (index < 1 || index > _actions.Count) return;
        _actions.RemoveAt(index - 1);
        Persist();
    }

    // Write the action list onto the bound annotation dict: first action as /A, the rest chained
    // via /Next (mirroring ActionCollection), so the actions round-trip through save/reload.
    private void Persist()
    {
        if (_owner is null) return;
        if (_actions.Count == 0) { _owner.Remove("A"); return; }
        _owner.Set("A", _actions[0].Dict);
        for (int i = 0; i < _actions.Count; i++)
        {
            if (i < _actions.Count - 1) _actions[i].Dict.Set("Next", _actions[i + 1].Dict);
            else _actions[i].Dict.Remove("Next");
        }
    }

    /// <inheritdoc />
    public IEnumerator<PdfAction> GetEnumerator() => _actions.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Appearance-stream dictionary on an annotation (/AP entry):
/// maps appearance-state name -> <see cref="XForm"/>. Implements the full
/// <see cref="IDictionary{TKey,TValue}"/> shape for public-API compatibility.
/// An annotation's own dictionary writes every change through to its /AP entry,
/// so a form set, added or removed here is what the document saves.</summary>
public class AppearanceDictionary : IDictionary<string, XForm>
{
    private readonly Dictionary<string, XForm> _entries = new(System.StringComparer.Ordinal);

    /// <summary>Creates an empty appearance dictionary.</summary>
    public AppearanceDictionary() { }

    /// <summary>Told of every change after the owner has filled the dictionary: the state
    /// name and the form now stored under it, or null for a name that was removed.</summary>
    internal System.Action<string, XForm?>? Written { get; set; }

    private void Store(string key, XForm value, bool mustBeNew)
    {
        if (mustBeNew) _entries.Add(key, value); else _entries[key] = value;
        Written?.Invoke(key, value);
    }

    private bool Drop(string key)
    {
        if (!_entries.Remove(key)) return false;
        Written?.Invoke(key, null);
        return true;
    }

    /// <summary>Number of appearance states.</summary>
    public int Count => _entries.Count;

    /// <inheritdoc />
    public bool IsReadOnly => false;

#pragma warning disable S2325 // public API: the published instance member
    /// <summary>Always false (the FOSS dict is mutable).</summary>
    public bool IsFixedSize => false;
#pragma warning restore S2325

#pragma warning disable S2325 // public API: the published instance member
    /// <summary>Always false: callers serialise their own access.</summary>
    public bool IsSynchronized => false;
#pragma warning restore S2325

    /// <summary>Sentinel object for ICollection.SyncRoot-style locking.</summary>
    public object SyncRoot { get; } = new();

    /// <summary>Gets the names of the stored appearance states.</summary>
    public ICollection<string> Keys => _entries.Keys;

    /// <summary>Gets the stored appearance forms.</summary>
    public ICollection<XForm> Values => _entries.Values;

    /// <summary>Appearance-state lookup. Returns null for an absent state (e.g.
    /// a field with no /N appearance) rather than throwing, matching the public
    /// API where callers null-check the result.</summary>
    public XForm this[string key]
    {
        get => _entries.TryGetValue(key, out var v) ? v : null!;
        set => Store(key, value, false);
    }

    /// <summary>Adds the appearance <c>value</c> under the state name <c>key</c>; throws if the name is already present.</summary>
    public void Add(string key, XForm value) => Store(key, value, true);

    /// <summary>Add via key/value pair (IDictionary contract).</summary>
    public void Add(KeyValuePair<string, XForm> item) => Store(item.Key, item.Value, true);

    /// <summary>Add via object/object (loose-typed). Throws when the
    /// arguments aren't a (string, XForm) pair.</summary>
    public void Add(object key, object value)
    {
        if (key is not string s) throw new System.ArgumentException("Key must be a string.", nameof(key));
        if (value is not XForm x) throw new System.ArgumentException("Value must be an XForm.", nameof(value));
        Store(s, x, true);
    }

    /// <summary>Removes every appearance state.</summary>
    public void Clear()
    {
        foreach (var key in new List<string>(_entries.Keys)) Drop(key);
    }

    /// <inheritdoc />
    public bool Contains(KeyValuePair<string, XForm> item)
        => _entries.TryGetValue(item.Key, out var v)
           && ReferenceEquals(v, item.Value);

    /// <summary>Returns true when an appearance is stored under the state name <c>key</c>.</summary>
    public bool ContainsKey(string key) => _entries.ContainsKey(key);

    /// <inheritdoc />
    public void CopyTo(KeyValuePair<string, XForm>[] array, int arrayIndex)
    {
        foreach (var kv in _entries) array[arrayIndex++] = kv;
    }

    /// <summary>Copy just the appearance XForms into <paramref name="array"/>
    /// (the value-only CopyTo overload).</summary>
    public void CopyTo(XForm[] array, int index)
    {
        foreach (var kv in _entries) array[index++] = kv.Value;
    }

    /// <inheritdoc />
    public IEnumerator<KeyValuePair<string, XForm>> GetEnumerator() => _entries.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Removes the appearance stored under the state name <c>key</c>; returns true when one was removed.</summary>
    public bool Remove(string key) => Drop(key);

    /// <inheritdoc />
    public bool Remove(KeyValuePair<string, XForm> item)
        => Contains(item) && Drop(item.Key);

    /// <inheritdoc />
    public bool TryGetValue(string key, out XForm value)
    {
        if (_entries.TryGetValue(key, out var v)) { value = v; return true; }
        value = null!;
        return false;
    }
}

using System.Text;

// JavaScript compares numbers exactly (an element is found by its very value): no tolerance belongs here.
#pragma warning disable S1244

namespace Aspose.Pdf.Scripting;

// ArrayBuffer, the typed arrays and DataView.
internal sealed partial class JsEngine
{
    private const string AbstractTypedArray = "Abstract class TypedArray not directly constructable";
    private const string OffsetOutOfBounds = "offset is out of bounds";

    private static readonly JsElementKind[] ElementKinds = (JsElementKind[])Enum.GetValues(typeof(JsElementKind));

    private readonly JsObject[] _typedArrayPrototypes = new JsObject[ElementKinds.Length];

    /// <summary>One element of each kind over the same few bytes: a data view reads and writes a number through
    /// the cell of its kind.</summary>
    private readonly JsTypedArray?[] _cells = new JsTypedArray?[ElementKinds.Length];

    private JsObject _arrayBufferPrototype = null!;
    private JsArrayBuffer? _cellBytes;

    private void InstallTypedArrays()
    {
        InstallArrayBuffer();
        var shared = new JsObject(ObjectPrototype);
        var abstractConstructor = new JsNativeFunction(this, "TypedArray", 0, (_, _) => throw TypeError(AbstractTypedArray), _ => throw TypeError(AbstractTypedArray));
        abstractConstructor.DefineHidden("prototype", shared);
        shared.DefineHidden("constructor", abstractConstructor);
        InstallTypedArrayViews(shared);
        InstallTypedArrayReaders(shared);
        InstallTypedArrayCallbacks(shared);
        foreach (var kind in ElementKinds) InstallTypedArrayKind(kind, abstractConstructor, shared);
        InstallDataView();
    }

    private void InstallArrayBuffer()
    {
        _arrayBufferPrototype = new JsObject(ObjectPrototype);
        var ctor = Constructor("ArrayBuffer", 1, _arrayBufferPrototype, (_, _) => throw TypeError("Constructor ArrayBuffer requires 'new'"),
            a => NewBuffer(ToIndex(Arg(a, 0), "array buffer length")));
        Method(ctor, "isView", 1, (_, a) => Arg(a, 0) is JsTypedArray or JsDataView);
        Getter(_arrayBufferPrototype, "byteLength", t => (double)ThisBuffer(t).Bytes.Length);
        Method(_arrayBufferPrototype, "slice", 2, (t, a) =>
        {
            var bytes = ThisBuffer(t).Bytes;
            int from = RelativeIndex(Arg(a, 0), bytes.Length, 0), to = RelativeIndex(Arg(a, 1), bytes.Length, bytes.Length);
            var copy = NewBuffer(Math.Max(to - from, 0));
            Array.Copy(bytes, from, copy.Bytes, 0, copy.Bytes.Length);
            return copy;
        });
    }

    /// <summary>One kind of typed array: its constructor under the shared one, its prototype under the shared prototype.</summary>
    private void InstallTypedArrayKind(JsElementKind kind, JsObject abstractConstructor, JsObject shared)
    {
        string name = JsTypedArray.NameOf(kind);
        var p = new JsObject(shared);
        _typedArrayPrototypes[(int)kind] = p;
        var ctor = Constructor(name, 3, p, (_, _) => throw TypeError("Constructor " + name + " requires 'new'"), a => TypedArrayConstruct(kind, a));
        ctor.Prototype = abstractConstructor;
        double size = JsTypedArray.SizeOf(kind);
        ctor.DefineHidden("BYTES_PER_ELEMENT", size);
        p.DefineHidden("BYTES_PER_ELEMENT", size);
        Method(ctor, "of", 0, (_, a) => TypedArrayOf(kind, a));
        Method(ctor, "from", 1, (_, a) =>
        {
            var items = ListOf(ToObject(Arg(a, 0))).ToList();
            if (Arg(a, 1) is JsFunction map)
            {
                for (int i = 0; i < items.Count; i++) items[i] = map.Call(Arg(a, 2), new[] { items[i], (double)i });
            }
            return TypedArrayOf(kind, items);
        });
    }

    /// <summary>What a typed array says of itself and the arrays made from it or written into it.</summary>
    private void InstallTypedArrayViews(JsObject p)
    {
        Getter(p, "buffer", t => ThisTypedArray(t).Buffer);
        Getter(p, "byteOffset", t => (double)ThisTypedArray(t).ByteOffset);
        Getter(p, "byteLength", t => (double)ThisTypedArray(t).ByteLength);
        Getter(p, "length", t => (double)ThisTypedArray(t).Length);
        Method(p, "set", 1, (t, a) => TypedArraySet(ThisTypedArray(t), a));
        Method(p, "subarray", 2, (t, a) => TypedArrayPart(ThisTypedArray(t), a, copy: false));
        Method(p, "slice", 2, (t, a) => TypedArrayPart(ThisTypedArray(t), a, copy: true));
        Method(p, "fill", 1, (t, a) => TypedArrayFill(ThisTypedArray(t), a));
        Method(p, "copyWithin", 2, (t, a) => TypedArrayCopyWithin(ThisTypedArray(t), a));
        Method(p, "reverse", 0, (t, _) => TypedArrayReverse(ThisTypedArray(t)));
        Method(p, "sort", 1, (t, a) => TypedArraySort(ThisTypedArray(t), Arg(a, 0)));
    }

    private void InstallTypedArrayReaders(JsObject p)
    {
        Method(p, "join", 1, (t, a) => TypedArrayJoin(ThisTypedArray(t), Arg(a, 0)));
        Method(p, "toString", 0, (t, _) => TypedArrayJoin(ThisTypedArray(t), JsUndefined.Value));
        Method(p, "toLocaleString", 0, (t, _) => TypedArrayJoin(ThisTypedArray(t), JsUndefined.Value));
        Method(p, "indexOf", 1, (t, a) => (double)TypedArrayIndexOf(ThisTypedArray(t), a, fromEnd: false));
        Method(p, "lastIndexOf", 1, (t, a) => (double)TypedArrayIndexOf(ThisTypedArray(t), a, fromEnd: true));
        Method(p, "includes", 1, (t, a) => TypedArrayIncludes(ThisTypedArray(t), a));
        Method(p, "at", 1, (t, a) =>
        {
            var array = ThisTypedArray(t);
            var index = ToInteger(Arg(a, 0));
            if (index < 0) index += array.Length;
            return index >= 0 && index < array.Length ? array.GetAt((int)index) : JsUndefined.Value;
        });
        Method(p, "keys", 0, (t, _) => NewIterator(Enumerable.Range(0, ThisTypedArray(t).Length).Select(i => (object?)(double)i)));
        Method(p, "values", 0, (t, _) => NewIterator(IterateTypedArray(ThisTypedArray(t))));
        Method(p, "entries", 0, (t, _) =>
        {
            var array = ThisTypedArray(t);
            return NewIterator(Enumerable.Range(0, array.Length).Select(i => (object?)NewArray(new[] { (double)i, array.GetAt(i) })));
        });
        p.DefineHidden(IteratorSymbol.Key, p.Get("values"));
    }

    private void InstallTypedArrayCallbacks(JsObject p)
    {
        Method(p, "forEach", 1, (t, a) => { WalkTypedArray(ThisTypedArray(t), a, _ => false); return JsUndefined.Value; });
        Method(p, "some", 1, (t, a) => WalkTypedArray(ThisTypedArray(t), a, ToBoolean) >= 0);
        Method(p, "every", 1, (t, a) => WalkTypedArray(ThisTypedArray(t), a, r => !ToBoolean(r)) < 0);
        Method(p, "findIndex", 1, (t, a) => (double)WalkTypedArray(ThisTypedArray(t), a, ToBoolean));
        Method(p, "find", 1, (t, a) =>
        {
            var array = ThisTypedArray(t);
            int found = WalkTypedArray(array, a, ToBoolean);
            return found < 0 ? JsUndefined.Value : array.GetAt(found);
        });
        Method(p, "map", 1, (t, a) =>
        {
            var array = ThisTypedArray(t);
            var mapped = NewTypedArray(array.Kind, array.Length);
            int at = 0;
            WalkTypedArray(array, a, r => { mapped.SetAt(at++, ToNumber(r)); return false; });
            return mapped;
        });
        Method(p, "filter", 1, (t, a) =>
        {
            var array = ThisTypedArray(t);
            var kept = new List<object?>();
            int at = 0;
            WalkTypedArray(array, a, r =>
            {
                if (ToBoolean(r)) kept.Add(array.GetAt(at));
                at++;
                return false;
            });
            return TypedArrayOf(array.Kind, kept);
        });
        Method(p, "reduce", 1, (t, a) => TypedArrayReduce(ThisTypedArray(t), a, fromEnd: false));
        Method(p, "reduceRight", 1, (t, a) => TypedArrayReduce(ThisTypedArray(t), a, fromEnd: true));
    }

    private void InstallDataView()
    {
        var p = new JsObject(ObjectPrototype);
        Constructor("DataView", 1, p, (_, _) => throw TypeError("Constructor DataView requires 'new'"), a => DataViewConstruct(p, a));
        Getter(p, "buffer", t => ThisDataView(t).Buffer);
        Getter(p, "byteOffset", t => (double)ThisDataView(t).ByteOffset);
        Getter(p, "byteLength", t => (double)ThisDataView(t).ByteLength);
        foreach (var kind in ElementKinds)
        {
            if (kind == JsElementKind.Uint8Clamped) continue;
            // (getInt8, setInt8, ... getFloat64, setFloat64)
            string number = JsTypedArray.NameOf(kind).Replace("Array", string.Empty);
            Method(p, "get" + number, 1, (t, a) => DataViewRead(ThisDataView(t), kind, a));
            Method(p, "set" + number, 2, (t, a) => DataViewWrite(ThisDataView(t), kind, a));
        }
    }

    /// <summary>Adds a built-in property that is read by a function of its object, and not listed by for-in.</summary>
    private void Getter(JsObject target, string name, Func<object?, object?> read) =>
        target.DefineHidden(name, new JsAccessor { Getter = NewFunction(name, 0, (t, _) => read(t)) });

    private JsArrayBuffer ThisBuffer(object? thisValue) =>
        thisValue as JsArrayBuffer ?? throw TypeError("ArrayBuffer.prototype method called on a value that is not an ArrayBuffer");

    private JsTypedArray ThisTypedArray(object? thisValue) =>
        thisValue as JsTypedArray ?? throw TypeError("TypedArray.prototype method called on a value that is not a typed array");

    private JsDataView ThisDataView(object? thisValue) =>
        thisValue as JsDataView ?? throw TypeError("DataView.prototype method called on a value that is not a DataView");

    /// <summary>A length or an offset as a script gives it: a whole number from zero up, a fraction cut off.</summary>
    private int ToIndex(object? value, string what)
    {
        var number = ToInteger(value);
        if (number < 0 || number > int.MaxValue) throw RangeError("Invalid " + what + ": " + ToString(value));
        return (int)number;
    }

    private JsArrayBuffer NewBuffer(long length)
    {
        if (length > Limits.MaxBufferLength) throw new JsLimitExceededException("A buffer was asked for more than " + Limits.MaxBufferLength + " bytes");
        return new JsArrayBuffer(_arrayBufferPrototype, new byte[length]);
    }

    private JsTypedArray NewTypedArray(JsElementKind kind, int length) =>
        new(this, _typedArrayPrototypes[(int)kind], kind, NewBuffer((long)length * JsTypedArray.SizeOf(kind)), 0, length);

    private JsTypedArray TypedArrayOf(JsElementKind kind, IReadOnlyList<object?> items)
    {
        var array = NewTypedArray(kind, items.Count);
        for (int i = 0; i < items.Count; i++) array.SetAt(i, ToNumber(items[i]));
        return array;
    }

    /// <summary>new of a typed array: over a buffer (all of it from an offset, or so many elements), as a copy
    /// of another typed array, of an array's or an iterable's values, or of so many zeros.</summary>
    private JsTypedArray TypedArrayConstruct(JsElementKind kind, object?[] args)
    {
        switch (Arg(args, 0))
        {
            case JsArrayBuffer buffer:
                return TypedArrayOver(kind, buffer, Arg(args, 1), Arg(args, 2));
            case JsTypedArray source:
                var copy = NewTypedArray(kind, source.Length);
                CopyElements(source, 0, copy, 0, source.Length);
                return copy;
            case JsObject source:
                return TypedArrayOf(kind, ListOf(source));
            case var length:
                return NewTypedArray(kind, ToIndex(length, "typed array length"));
        }
    }

    private JsTypedArray TypedArrayOver(JsElementKind kind, JsArrayBuffer buffer, object? byteOffset, object? length)
    {
        string name = JsTypedArray.NameOf(kind);
        int size = JsTypedArray.SizeOf(kind), offset = ToIndex(byteOffset, "offset");
        if (offset % size != 0) throw RangeError("start offset of " + name + " should be a multiple of " + size);
        int room = buffer.Bytes.Length - offset;
        if (room < 0) throw RangeError("Start offset " + offset + " is outside the bounds of the buffer");
        if (length is not JsUndefined)
        {
            int count = ToIndex(length, "typed array length");
            if ((long)count * size > room) throw RangeError("Invalid typed array length: " + count);
            return new JsTypedArray(this, _typedArrayPrototypes[(int)kind], kind, buffer, offset, count);
        }
        if (room % size != 0) throw RangeError("byte length of " + name + " should be a multiple of " + size);
        return new JsTypedArray(this, _typedArrayPrototypes[(int)kind], kind, buffer, offset, room / size);
    }

    /// <summary>The values an object gives a typed array: an array's items, a typed array's elements, what an
    /// iterable yields, or an array-like's indexed properties.</summary>
    private IReadOnlyList<object?> ListOf(JsObject source) => source switch
    {
        JsArray array => array.Items,
        _ when IsIterable(source) => IterateValues(source).ToList(),
        _ => ArrayLikeItems(source).ToList(),
    };

    private static IEnumerable<object?> IterateTypedArray(JsTypedArray array)
    {
        for (int i = 0; i < array.Length; i++) yield return array.GetAt(i);
    }

    /// <summary>Copies elements from one typed array to another: byte for byte between arrays of one kind, else
    /// number by number, each stored as the target's kind keeps it. The two may share their bytes.</summary>
    private static void CopyElements(JsTypedArray source, int from, JsTypedArray target, int at, int count)
    {
        if (source.Kind == target.Kind)
        {
            int size = source.ElementSize;
            Array.Copy(source.Buffer.Bytes, source.ByteOffset + from * size, target.Buffer.Bytes, target.ByteOffset + at * size, count * size);
            return;
        }
        var numbers = new double[count];
        for (int i = 0; i < count; i++) numbers[i] = source.NumberAt(from + i);
        for (int i = 0; i < count; i++) target.SetAt(at + i, numbers[i]);
    }

    private object? TypedArraySet(JsTypedArray target, object?[] args)
    {
        int at = ToIndex(Arg(args, 1), "offset");
        if (Arg(args, 0) is JsTypedArray source)
        {
            if (source.Length > target.Length - at) throw RangeError(OffsetOutOfBounds);
            CopyElements(source, 0, target, at, source.Length);
            return JsUndefined.Value;
        }
        var items = ListOf(ToObject(Arg(args, 0)));
        if (items.Count > target.Length - at) throw RangeError(OffsetOutOfBounds);
        for (int i = 0; i < items.Count; i++) target.SetAt(at + i, ToNumber(items[i]));
        return JsUndefined.Value;
    }

    /// <summary>subarray and slice: the elements from one index up to another, as a view of the same bytes or
    /// as a copy of them.</summary>
    private JsTypedArray TypedArrayPart(JsTypedArray array, object?[] args, bool copy)
    {
        int from = RelativeIndex(Arg(args, 0), array.Length, 0), to = RelativeIndex(Arg(args, 1), array.Length, array.Length);
        int count = Math.Max(to - from, 0);
        if (!copy)
        {
            return new JsTypedArray(this, _typedArrayPrototypes[(int)array.Kind], array.Kind, array.Buffer, array.ByteOffset + from * array.ElementSize, count);
        }
        var part = NewTypedArray(array.Kind, count);
        CopyElements(array, from, part, 0, count);
        return part;
    }

    private JsTypedArray TypedArrayFill(JsTypedArray array, object?[] args)
    {
        var value = ToNumber(Arg(args, 0));
        int to = RelativeIndex(Arg(args, 2), array.Length, array.Length);
        for (int i = RelativeIndex(Arg(args, 1), array.Length, 0); i < to; i++) array.SetAt(i, value);
        return array;
    }

    private JsTypedArray TypedArrayCopyWithin(JsTypedArray array, object?[] args)
    {
        int length = array.Length;
        int to = RelativeIndex(Arg(args, 0), length, 0), from = RelativeIndex(Arg(args, 1), length, 0);
        int count = Math.Min(RelativeIndex(Arg(args, 2), length, length) - from, length - to);
        if (count > 0) CopyElements(array, from, array, to, count);
        return array;
    }

    private static JsTypedArray TypedArrayReverse(JsTypedArray array)
    {
        for (int low = 0, high = array.Length - 1; low < high; low++, high--)
        {
            var kept = array.NumberAt(low);
            array.SetAt(low, array.NumberAt(high));
            array.SetAt(high, kept);
        }
        return array;
    }

    /// <summary>Sorts by number, smallest first and what is not a number last, or in the order a script's
    /// comparison gives.</summary>
    private JsTypedArray TypedArraySort(JsTypedArray array, object? compare)
    {
        var numbers = new double[array.Length];
        for (int i = 0; i < numbers.Length; i++) numbers[i] = array.NumberAt(i);
        if (compare is JsFunction order)
        {
            var sorted = MergeSort(numbers.Cast<object?>().ToList(), (a, b) => Math.Sign(ToNumber(order.Call(JsUndefined.Value, new[] { a, b }))));
            for (int i = 0; i < sorted.Count; i++) numbers[i] = (double)sorted[i]!;
        }
        else Array.Sort(numbers, (a, b) => double.IsNaN(a) || double.IsNaN(b) ? double.IsNaN(a).CompareTo(double.IsNaN(b)) : a.CompareTo(b));
        for (int i = 0; i < numbers.Length; i++) array.SetAt(i, numbers[i]);
        return array;
    }

    private string TypedArrayJoin(JsTypedArray array, object? separator)
    {
        string between = separator is JsUndefined ? "," : ToString(separator);
        var text = new StringBuilder();
        for (int i = 0; i < array.Length; i++)
        {
            if (i > 0) text.Append(between);
            text.Append(NumberToString(array.NumberAt(i)));
            if (text.Length > Limits.MaxStringLength) throw new JsLimitExceededException("A string grew past " + Limits.MaxStringLength + " characters");
        }
        return text.ToString();
    }

    private int TypedArrayIndexOf(JsTypedArray array, object?[] args, bool fromEnd)
    {
        const int NotFound = -1;
        if (Arg(args, 0) is not double wanted) return NotFound;
        if (!fromEnd)
        {
            for (int i = RelativeIndex(Arg(args, 1), array.Length, 0); i < array.Length; i++)
            {
                if (array.NumberAt(i) == wanted) return i;
            }
            return NotFound;
        }
        var last = args.Length > 1 ? ToInteger(args[1]) : array.Length - 1;
        if (last < 0) last += array.Length;
        for (int i = (int)Math.Min(last, array.Length - 1); i >= 0; i--)
        {
            if (array.NumberAt(i) == wanted) return i;
        }
        return NotFound;
    }

    private bool TypedArrayIncludes(JsTypedArray array, object?[] args)
    {
        if (Arg(args, 0) is not double wanted) return false;
        for (int i = RelativeIndex(Arg(args, 1), array.Length, 0); i < array.Length; i++)
        {
            var number = array.NumberAt(i);
            if (number == wanted || (double.IsNaN(number) && double.IsNaN(wanted))) return true;
        }
        return false;
    }

    /// <summary>Calls the callback for each element in turn until <paramref name="stop"/> says so of its answer:
    /// the index the walk stopped at, or -1 when it reached the end.</summary>
    private int WalkTypedArray(JsTypedArray array, object?[] args, Func<object?, bool> stop)
    {
        if (Arg(args, 0) is not JsFunction callback) throw TypeError(ToString(Arg(args, 0)) + " is not a function");
        var thisArg = Arg(args, 1);
        for (int i = 0; i < array.Length; i++)
        {
            if (stop(callback.Call(thisArg, new[] { array.GetAt(i), (double)i, array }))) return i;
        }
        return -1;
    }

    private object? TypedArrayReduce(JsTypedArray array, object?[] args, bool fromEnd)
    {
        if (Arg(args, 0) is not JsFunction callback) throw TypeError(ToString(Arg(args, 0)) + " is not a function");
        int step = fromEnd ? -1 : 1, at = fromEnd ? array.Length - 1 : 0, left = array.Length;
        object? total;
        if (args.Length > 1) total = args[1];
        else if (left == 0) throw TypeError("Reduce of empty array with no initial value");
        else
        {
            total = array.GetAt(at);
            at += step;
            left--;
        }
        for (; left > 0; left--, at += step) total = callback.Call(JsUndefined.Value, new[] { total, array.GetAt(at), (double)at, array });
        return total;
    }

    private JsDataView DataViewConstruct(JsObject prototype, object?[] args)
    {
        if (Arg(args, 0) is not JsArrayBuffer buffer) throw TypeError("First argument to DataView constructor must be an ArrayBuffer");
        int offset = ToIndex(Arg(args, 1), "offset");
        int room = buffer.Bytes.Length - offset;
        if (room < 0) throw RangeError("Start offset " + offset + " is outside the bounds of the buffer");
        int length = Arg(args, 2) is JsUndefined ? room : ToIndex(Arg(args, 2), "DataView length");
        if (length > room) throw RangeError("Invalid DataView length " + length);
        return new JsDataView(prototype, buffer, offset, length);
    }

    /// <summary>The one-element array of a kind a data view passes a number through: its bytes are copied from
    /// or to the view's place, turned round when the script asks for the byte order the machine does not use.</summary>
    private JsTypedArray Cell(JsElementKind kind) =>
        _cells[(int)kind] ??= new JsTypedArray(this, _typedArrayPrototypes[(int)kind], kind, _cellBytes ??= NewBuffer(sizeof(double)), 0, 1);

    private int DataViewPlace(JsDataView view, int size, object? byteOffset)
    {
        int offset = ToIndex(byteOffset, "offset");
        if (offset > view.ByteLength - size) throw RangeError("Offset is outside the bounds of the DataView");
        return view.ByteOffset + offset;
    }

    private object? DataViewRead(JsDataView view, JsElementKind kind, object?[] args)
    {
        var cell = Cell(kind);
        int at = DataViewPlace(view, cell.ElementSize, Arg(args, 0));
        Array.Copy(view.Buffer.Bytes, at, cell.Buffer.Bytes, 0, cell.ElementSize);
        if (ToBoolean(Arg(args, 1)) != BitConverter.IsLittleEndian) Array.Reverse(cell.Buffer.Bytes, 0, cell.ElementSize);
        return cell.NumberAt(0);
    }

    private object? DataViewWrite(JsDataView view, JsElementKind kind, object?[] args)
    {
        var cell = Cell(kind);
        int at = DataViewPlace(view, cell.ElementSize, Arg(args, 0));
        cell.SetAt(0, ToNumber(Arg(args, 1)));
        if (ToBoolean(Arg(args, 2)) != BitConverter.IsLittleEndian) Array.Reverse(cell.Buffer.Bytes, 0, cell.ElementSize);
        Array.Copy(cell.Buffer.Bytes, 0, view.Buffer.Bytes, at, cell.ElementSize);
        return JsUndefined.Value;
    }
}

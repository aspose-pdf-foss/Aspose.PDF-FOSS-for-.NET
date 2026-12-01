using System.Text;

// JavaScript compares numbers exactly (0.1 + 0.2 !== 0.3 is the language): no tolerance belongs here.
#pragma warning disable S1244

namespace Aspose.Pdf.Scripting;

// Array and Array.prototype.
internal sealed partial class JsEngine
{
    /// <summary>The arrays a join is printing now: one that holds itself prints as empty there.</summary>
    private readonly HashSet<JsArray> _joining = new();

    private void InstallArray()
    {
        ArrayPrototype = new JsObject(ObjectPrototype);
        var ctor = Constructor("Array", 1, ArrayPrototype, (_, a) => ArrayConstruct(a), ArrayConstruct);
        Method(ctor, "isArray", 1, (_, a) => Arg(a, 0) is JsArray { IsArray: true });
        Method(ctor, "of", 0, (_, a) => NewArray(a));
        Method(ctor, "from", 1, ArrayFrom);
        InstallArrayMutators(ArrayPrototype);
        InstallArrayReaders(ArrayPrototype);
        InstallArrayCallbacks(ArrayPrototype);
    }

    private void InstallArrayMutators(JsObject p)
    {
        Method(p, "push", 1, ArrayPush);
        Method(p, "pop", 0, (t, _) => ArrayPop(MutableArray(t)));
        Method(p, "shift", 0, (t, _) => ArrayShift(MutableArray(t)));
        Method(p, "unshift", 1, ArrayUnshift);
        Method(p, "splice", 2, ArraySplice);
        Method(p, "reverse", 0, (t, _) => { var a = MutableArray(t); a.Items.Reverse(); return a; });
        Method(p, "sort", 1, ArraySort);
        Method(p, "fill", 1, ArrayFill);
    }

    private void InstallArrayReaders(JsObject p)
    {
        Method(p, "concat", 1, ArrayConcat);
        Method(p, "join", 1, (t, a) => ArrayJoin(ThisArray(t), Arg(a, 0)));
        Method(p, "toString", 0, (t, _) => t is JsArray array ? ArrayJoin(array, JsUndefined.Value) : ObjectToString(t));
        Method(p, "toLocaleString", 0, (t, _) => ArrayJoin(ThisArray(t), JsUndefined.Value));
        Method(p, "slice", 2, ArraySlice);
        Method(p, "indexOf", 1, (t, a) => ArrayIndexOf(ThisArray(t), a, fromEnd: false));
        Method(p, "lastIndexOf", 1, (t, a) => ArrayIndexOf(ThisArray(t), a, fromEnd: true));
        Method(p, "includes", 1, ArrayIncludes);
        Method(p, "at", 1, ArrayAt);
        Method(p, "flat", 0, (t, a) => NewArray(Flatten(ThisArray(t).Items, Arg(a, 0) is JsUndefined ? 1 : ToInteger(Arg(a, 0)))));
    }

    private void InstallArrayCallbacks(JsObject p)
    {
        Method(p, "forEach", 1, (t, a) => { ForEachItem(t, a, (_, _) => false); return JsUndefined.Value; });
        Method(p, "map", 1, ArrayMap);
        Method(p, "flatMap", 1, (t, a) => NewArray(Flatten(((JsArray)ArrayMap(t, a)!).Items, 1)));
        Method(p, "filter", 1, ArrayFilter);
        Method(p, "some", 1, (t, a) => ForEachItem(t, a, (_, r) => ToBoolean(r)) >= 0);
        Method(p, "every", 1, (t, a) => ForEachItem(t, a, (_, r) => !ToBoolean(r)) < 0);
        Method(p, "find", 1, (t, a) => ItemAt(ThisArray(t), ForEachItem(t, a, (_, r) => ToBoolean(r))));
        Method(p, "findIndex", 1, (t, a) => (double)ForEachItem(t, a, (_, r) => ToBoolean(r)));
        Method(p, "reduce", 1, (t, a) => ArrayReduce(ThisArray(t), a, fromEnd: false));
        Method(p, "reduceRight", 1, (t, a) => ArrayReduce(ThisArray(t), a, fromEnd: true));
    }

    /// <summary>The receiver as an array: an array itself, or a copy of an array-like's items.</summary>
    private JsArray ThisArray(object? thisValue) => thisValue switch
    {
        JsArray array => array,
        JsObject or string => NewArray(ArrayLikeItems(ToObject(thisValue))),
        _ => throw TypeError("Array.prototype method called on " + ToString(thisValue)),
    };

    private JsArray MutableArray(object? thisValue)
        => thisValue as JsArray ?? throw TypeError("Array.prototype method called on a value that is not an array");

    private object? ArrayConstruct(object?[] args)
    {
        if (args.Length != 1 || args[0] is not double length) return NewArray(args);
        if (length < 0 || length != Math.Floor(length) || length > Limits.MaxArrayLength) throw RangeError("Invalid array length");
        return NewArray(Enumerable.Repeat<object?>(JsUndefined.Value, (int)length));
    }

    private object? ArrayFrom(object? thisValue, object?[] args)
    {
        var source = Arg(args, 0);
        var items = source switch
        {
            JsArray array => array.Items.ToList(),
            string s => IterateValues(s).ToList(),
            JsObject o => ArrayLikeItems(o).ToList(),
            _ => new List<object?>(),
        };
        if (Arg(args, 1) is JsFunction map)
        {
            for (int i = 0; i < items.Count; i++) items[i] = map.Call(Arg(args, 2), new[] { items[i], (double)i });
        }
        return NewArray(items);
    }

    private object? ArrayPush(object? thisValue, object?[] args)
    {
        var a = MutableArray(thisValue);
        foreach (var item in args) a.SetIndex(a.Items.Count, item);
        return (double)a.Items.Count;
    }

    private static object? ArrayPop(JsArray a)
    {
        if (a.Items.Count == 0 || a.Frozen) return JsUndefined.Value;
        var last = a.Items[a.Items.Count - 1];
        a.Items.RemoveAt(a.Items.Count - 1);
        return last;
    }

    private static object? ArrayShift(JsArray a)
    {
        if (a.Items.Count == 0 || a.Frozen) return JsUndefined.Value;
        var first = a.Items[0];
        a.Items.RemoveAt(0);
        return first;
    }

    private object? ArrayUnshift(object? thisValue, object?[] args)
    {
        var a = MutableArray(thisValue);
        if (a.Items.Count + args.Length > Limits.MaxArrayLength) throw new JsLimitExceededException("An array grew past " + Limits.MaxArrayLength + " elements");
        if (!a.Frozen) a.Items.InsertRange(0, args);
        return (double)a.Items.Count;
    }

    /// <summary>An index argument relative to the length: negative counts from the end; clamped to [0, length].</summary>
    private int RelativeIndex(object? value, int length, int fallback)
    {
        if (value is JsUndefined) return fallback;
        var n = ToInteger(value);
        if (n < 0) return (int)Math.Max(length + n, 0);
        return (int)Math.Min(n, length);
    }

    private object? ArraySplice(object? thisValue, object?[] args)
    {
        var a = MutableArray(thisValue);
        int length = a.Items.Count;
        int start = RelativeIndex(Arg(args, 0), length, 0);
        int count = args.Length switch
        {
            0 => 0,
            1 => length - start,
            _ => (int)Math.Min(Math.Max(ToInteger(args[1]), 0), length - start),
        };
        var removed = a.Items.GetRange(start, count);
        if (a.Frozen) return NewArray(removed);
        a.Items.RemoveRange(start, count);
        if (args.Length > 2) a.Items.InsertRange(start, args.Skip(2));
        if (a.Items.Count > Limits.MaxArrayLength) throw new JsLimitExceededException("An array grew past " + Limits.MaxArrayLength + " elements");
        return NewArray(removed);
    }

    private object? ArraySort(object? thisValue, object?[] args)
    {
        var a = MutableArray(thisValue);
        var compare = Arg(args, 0) as JsFunction;
        if (compare is null && Arg(args, 0) is not JsUndefined) throw TypeError("The comparison function must be either a function or undefined");
        int Order(object? x, object? y)
        {
            if (x is JsUndefined) return y is JsUndefined ? 0 : 1;
            if (y is JsUndefined) return -1;
            if (compare is null) return string.CompareOrdinal(ToString(x), ToString(y));
            var r = ToNumber(compare.Call(JsUndefined.Value, new[] { x, y }));
            return double.IsNaN(r) ? 0 : Math.Sign(r);
        }
        var sorted = MergeSort(a.Items, Order);
        if (!a.Frozen)
        {
            a.Items.Clear();
            a.Items.AddRange(sorted);
        }
        return a;
    }

    /// <summary>A stable sort: equal items keep their order, as the language requires.</summary>
    private static List<object?> MergeSort(List<object?> items, Comparison<object?> order)
    {
        var from = items.ToArray();
        var to = new object?[from.Length];
        for (int width = 1; width < from.Length; width *= 2)
        {
            for (int left = 0; left < from.Length; left += 2 * width)
            {
                int mid = Math.Min(left + width, from.Length), right = Math.Min(left + 2 * width, from.Length);
                int i = left, j = mid, k = left;
                while (i < mid && j < right) to[k++] = order(from[j], from[i]) < 0 ? from[j++] : from[i++];
                while (i < mid) to[k++] = from[i++];
                while (j < right) to[k++] = from[j++];
            }
            (from, to) = (to, from);
        }
        return from.ToList();
    }

    private object? ArrayFill(object? thisValue, object?[] args)
    {
        var a = MutableArray(thisValue);
        int length = a.Items.Count;
        int start = RelativeIndex(Arg(args, 1), length, 0), end = RelativeIndex(Arg(args, 2), length, length);
        for (int i = start; i < end && !a.Frozen; i++) a.Items[i] = Arg(args, 0);
        return a;
    }

    private object? ArrayConcat(object? thisValue, object?[] args)
    {
        var items = new List<object?>(ThisArray(thisValue).Items);
        foreach (var arg in args)
        {
            if (arg is JsArray { IsArray: true } other) items.AddRange(other.Items);
            else items.Add(arg);
        }
        return NewArray(items);
    }

    private string ArrayJoin(JsArray array, object? separator)
    {
        var sep = separator is JsUndefined ? "," : ToString(separator);
        if (!_joining.Add(array)) return "";
        try
        {
            var sb = new StringBuilder();
            for (int i = 0; i < array.Items.Count; i++)
            {
                if (i > 0) sb.Append(sep);
                var item = array.Items[i];
                if (item is not (null or JsUndefined)) sb.Append(ToString(item));
                CheckStringLength(sb.Length);
            }
            return sb.ToString();
        }
        finally { _joining.Remove(array); }
    }

    private object? ArraySlice(object? thisValue, object?[] args)
    {
        var a = ThisArray(thisValue);
        int length = a.Items.Count;
        int start = RelativeIndex(Arg(args, 0), length, 0), end = RelativeIndex(Arg(args, 1), length, length);
        return NewArray(end > start ? a.Items.GetRange(start, end - start) : new List<object?>());
    }

    private object? ArrayIndexOf(JsArray a, object?[] args, bool fromEnd)
    {
        var target = Arg(args, 0);
        int length = a.Items.Count;
        if (!fromEnd)
        {
            for (int i = RelativeIndex(Arg(args, 1), length, 0); i < length; i++)
            {
                if (StrictEquals(a.Items[i], target)) return (double)i;
            }
            return -1.0;
        }
        int from = length - 1;
        if (args.Length > 1)
        {
            var n = ToInteger(args[1]);
            from = (int)Math.Min(n < 0 ? length + n : n, length - 1);
        }
        for (int i = from; i >= 0; i--)
        {
            if (StrictEquals(a.Items[i], target)) return (double)i;
        }
        return -1.0;
    }

    private object? ArrayIncludes(object? thisValue, object?[] args)
    {
        var a = ThisArray(thisValue);
        for (int i = RelativeIndex(Arg(args, 1), a.Items.Count, 0); i < a.Items.Count; i++)
        {
            if (SameValueZero(a.Items[i], Arg(args, 0))) return true;
        }
        return false;
    }

    private object? ArrayAt(object? thisValue, object?[] args)
    {
        var a = ThisArray(thisValue);
        var n = ToInteger(Arg(args, 0));
        if (n < 0) n += a.Items.Count;
        return n >= 0 && n < a.Items.Count ? a.Items[(int)n] : JsUndefined.Value;
    }

    private static IEnumerable<object?> Flatten(List<object?> items, double depth)
    {
        foreach (var item in items)
        {
            if (depth >= 1 && item is JsArray { IsArray: true } inner)
            {
                foreach (var x in Flatten(inner.Items, depth - 1)) yield return x;
            }
            else yield return item;
        }
    }

    private static object? ItemAt(JsArray a, int index) => index >= 0 && index < a.Items.Count ? a.Items[index] : JsUndefined.Value;

    /// <summary>Calls the callback argument on each item (value, index, array) until <paramref name="stop"/>
    /// says so; returns the index it stopped at, or -1.</summary>
    private int ForEachItem(object? thisValue, object?[] args, Func<object?, object?, bool> stop)
    {
        var a = ThisArray(thisValue);
        var callback = Arg(args, 0) as JsFunction ?? throw TypeError(ToString(Arg(args, 0)) + " is not a function");
        var receiver = Arg(args, 1);
        int length = a.Items.Count;
        for (int i = 0; i < length && i < a.Items.Count; i++)
        {
            var item = a.Items[i];
            if (stop(item, callback.Call(receiver, new[] { item, (double)i, a }))) return i;
        }
        return -1;
    }

    private object? ArrayMap(object? thisValue, object?[] args)
    {
        var results = new List<object?>();
        ForEachItem(thisValue, args, (_, r) => { results.Add(r); return false; });
        return NewArray(results);
    }

    private object? ArrayFilter(object? thisValue, object?[] args)
    {
        var kept = new List<object?>();
        ForEachItem(thisValue, args, (item, r) =>
        {
            if (ToBoolean(r)) kept.Add(item);
            return false;
        });
        return NewArray(kept);
    }

    private object? ArrayReduce(JsArray a, object?[] args, bool fromEnd)
    {
        var callback = Arg(args, 0) as JsFunction ?? throw TypeError(ToString(Arg(args, 0)) + " is not a function");
        int count = a.Items.Count;
        int i = fromEnd ? count - 1 : 0, step = fromEnd ? -1 : 1;
        object? acc;
        if (args.Length > 1) acc = args[1];
        else if (count == 0) throw TypeError("Reduce of empty array with no initial value");
        else { acc = a.Items[i]; i += step; }
        for (; i >= 0 && i < a.Items.Count; i += step) acc = callback.Call(JsUndefined.Value, new[] { acc, a.Items[i], (double)i, a });
        return acc;
    }
}

using System.Runtime.InteropServices;

namespace Aspose.Pdf.Scripting;

/// <summary>The bytes typed arrays and data views read and write: a block of a fixed length, zero at first.</summary>
internal sealed class JsArrayBuffer : JsObject
{
    public JsArrayBuffer(JsObject prototype, byte[] bytes) : base(prototype) => Bytes = bytes;

    public byte[] Bytes { get; }

    public override string ClassName => "ArrayBuffer";
}

/// <summary>What a typed array's elements are: whole numbers of one, two or four bytes, signed or not (one kind
/// of byte keeps a value out of range at the nearest end of the range), or floating-point numbers.</summary>
internal enum JsElementKind { Int8, Uint8, Uint8Clamped, Int16, Uint16, Int32, Uint32, Float32, Float64 }

/// <summary>A typed array: numbers of one kind laid side by side in a stretch of a buffer's bytes, in the
/// machine's byte order. Its length never changes; an index past it reads as undefined and a write there is
/// dropped. Two arrays over one buffer see each other's writes.</summary>
internal sealed class JsTypedArray : JsObject
{
    private const int ByteMax = 255;

    private static readonly string[] Names =
    {
        "Int8Array", "Uint8Array", "Uint8ClampedArray", "Int16Array", "Uint16Array", "Int32Array", "Uint32Array", "Float32Array", "Float64Array",
    };

    private static readonly int[] Sizes = { 1, 1, 1, sizeof(short), sizeof(ushort), sizeof(int), sizeof(uint), sizeof(float), sizeof(double) };

    private readonly JsEngine _engine;

    public JsTypedArray(JsEngine engine, JsObject prototype, JsElementKind kind, JsArrayBuffer buffer, int byteOffset, int length) : base(prototype)
    {
        _engine = engine;
        Kind = kind;
        Buffer = buffer;
        ByteOffset = byteOffset;
        Length = length;
        ElementSize = SizeOf(kind);
    }

    public JsElementKind Kind { get; }

    public JsArrayBuffer Buffer { get; }

    public int ByteOffset { get; }

    /// <summary>The number of elements.</summary>
    public int Length { get; }

    public int ElementSize { get; }

    public int ByteLength => Length * ElementSize;

    public override string ClassName => NameOf(Kind);

    public static string NameOf(JsElementKind kind) => Names[(int)kind];

    public static int SizeOf(JsElementKind kind) => Sizes[(int)kind];

    /// <summary>The element as a script value.</summary>
    public object GetAt(int index) => Kind is JsElementKind.Uint8 or JsElementKind.Uint8Clamped
        ? JsSmallNumber.Of(Buffer.Bytes[ByteOffset + index])
        : NumberAt(index);

    public double NumberAt(int index)
    {
        int at = ByteOffset + index * ElementSize;
        switch (Kind)
        {
            case JsElementKind.Uint8 or JsElementKind.Uint8Clamped: return Buffer.Bytes[at];
            case JsElementKind.Int8: return unchecked((sbyte)Buffer.Bytes[at]);
            case JsElementKind.Int16: return Read<short>(at);
            case JsElementKind.Uint16: return Read<ushort>(at);
            case JsElementKind.Int32: return Read<int>(at);
            case JsElementKind.Uint32: return Read<uint>(at);
            case JsElementKind.Float32: return Read<float>(at);
            default: return Read<double>(at);
        }
    }

    /// <summary>Stores a number as the array's kind keeps it: a whole number wraps round its range (the clamped
    /// byte stops at the range's ends, a half going to the even neighbour), a float is rounded to its precision.</summary>
    public void SetAt(int index, double value)
    {
        int at = ByteOffset + index * ElementSize;
        switch (Kind)
        {
            case JsElementKind.Int8 or JsElementKind.Uint8: Buffer.Bytes[at] = unchecked((byte)JsEngine.ToInt32(value)); break;
            case JsElementKind.Uint8Clamped: Buffer.Bytes[at] = Clamp(value); break;
            case JsElementKind.Int16 or JsElementKind.Uint16: Write(at, unchecked((short)JsEngine.ToInt32(value))); break;
            case JsElementKind.Int32 or JsElementKind.Uint32: Write(at, JsEngine.ToInt32(value)); break;
            case JsElementKind.Float32: Write(at, (float)value); break;
            default: Write(at, value); break;
        }
    }

    public override bool TryGetOwn(string key, out object? value)
    {
        if (!IsIndex(key, out int index)) return base.TryGetOwn(key, out value);
        value = index < Length ? GetAt(index) : null;
        return index < Length;
    }

    public override void SetOwn(string key, object? value)
    {
        if (!IsIndex(key, out int index)) base.SetOwn(key, value);
        else if (index < Length) SetAt(index, _engine.ToNumber(value));
    }

    public override bool HasOwn(string key) => IsIndex(key, out int index) ? index < Length : base.HasOwn(key);

    /// <summary>An element is never taken out of a typed array.</summary>
    public override bool DeleteOwn(string key) => IsIndex(key, out int index) ? index >= Length : base.DeleteOwn(key);

    public override IEnumerable<string> OwnKeys(bool includeHidden = false)
    {
        var keys = new List<string>(Length);
        for (int i = 0; i < Length; i++) keys.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        keys.AddRange(base.OwnKeys(includeHidden));
        return keys;
    }

    private static bool IsIndex(string key, out int index)
    {
        index = 0;
        return key.Length > 0 && key[0] <= '9' && TryArrayIndex(key, out index);
    }

    private static byte Clamp(double value)
    {
        if (!(value > 0)) return 0;
        return value >= ByteMax ? (byte)ByteMax : (byte)Math.Round(value, MidpointRounding.ToEven);
    }

    private T Read<T>(int at) where T : struct => MemoryMarshal.Read<T>(Buffer.Bytes.AsSpan(at, ElementSize));

    private void Write<T>(int at, T value) where T : struct => MemoryMarshal.Cast<byte, T>(Buffer.Bytes.AsSpan(at, ElementSize))[0] = value;
}

/// <summary>A view of a buffer's bytes that reads and writes numbers of any kind at any byte, in the byte
/// order the script asks for.</summary>
internal sealed class JsDataView : JsObject
{
    public JsDataView(JsObject prototype, JsArrayBuffer buffer, int byteOffset, int byteLength) : base(prototype)
    {
        Buffer = buffer;
        ByteOffset = byteOffset;
        ByteLength = byteLength;
    }

    public JsArrayBuffer Buffer { get; }

    public int ByteOffset { get; }

    public int ByteLength { get; }

    public override string ClassName => "DataView";
}

/// <summary>The whole numbers a byte holds as script values: reading a byte array hands out one of these, not a
/// new object each time.</summary>
internal static class JsSmallNumber
{
    private static readonly object[] Boxes = Enumerable.Range(0, byte.MaxValue + 1).Select(i => (object)(double)i).ToArray();

    public static object Of(byte value) => Boxes[value];
}

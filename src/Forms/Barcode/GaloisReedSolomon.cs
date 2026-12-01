namespace Aspose.Pdf.Forms;

/// <summary>Reed-Solomon error correction over GF(256) as the 2D symbologies use it: the field built on a
/// primitive polynomial (0x11D for QR Code, 0x12D for Data Matrix), the generator polynomial the product of
/// (x - a^i) over the consecutive exponents from <c>firstRoot</c> (0 for QR Code, 1 for Data Matrix), and the
/// check codewords the remainder of the data, shifted by the check count, divided by the generator.</summary>
internal sealed class GaloisReedSolomon
{
    private const int FieldSize = 256, Order = 255;
    private readonly int[] _exp = new int[Order * 2];
    private readonly int[] _log = new int[FieldSize];
    private readonly int _firstRoot;

    public GaloisReedSolomon(int primitive, int firstRoot)
    {
        _firstRoot = firstRoot;
        var x = 1;
        for (var i = 0; i < Order; i++)
        {
            _exp[i] = _exp[i + Order] = x;
            _log[x] = i;
            x <<= 1;
            if (x >= FieldSize) x ^= primitive;
        }
    }

    private int Multiply(int a, int b) => a == 0 || b == 0 ? 0 : _exp[_log[a] + _log[b]];

    /// <summary>The generator's coefficients below the leading one, the highest power first.</summary>
    private int[] Generator(int degree)
    {
        var g = new int[degree + 1];
        g[0] = 1;
        for (var i = 0; i < degree; i++)
        {
            var root = _exp[(i + _firstRoot) % Order];
            for (var j = i + 1; j >= 1; j--) g[j] ^= Multiply(g[j - 1], root);
        }
        var tail = new int[degree];
        Array.Copy(g, 1, tail, 0, degree);
        return tail;
    }

    /// <summary>The <paramref name="count"/> check codewords of <paramref name="data"/>.</summary>
    public byte[] Checks(IReadOnlyList<byte> data, int count)
    {
        var generator = Generator(count);
        var remainder = new int[count];
        foreach (var b in data)
        {
            var factor = b ^ remainder[0];
            Array.Copy(remainder, 1, remainder, 0, count - 1);
            remainder[count - 1] = 0;
            for (var i = 0; i < count; i++) remainder[i] ^= Multiply(generator[i], factor);
        }
        var checks = new byte[count];
        for (var i = 0; i < count; i++) checks[i] = (byte)remainder[i];
        return checks;
    }
}

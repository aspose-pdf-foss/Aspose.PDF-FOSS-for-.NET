using System.Text;

namespace Aspose.Pdf.Forms;

/// <summary>A QR Code symbol of ISO/IEC 18004: the value in one segment of the numeric, alphanumeric or byte
/// mode (the narrowest that holds every character; bytes Latin-1 when every character has a Latin-1 code, UTF-8
/// otherwise), in the smallest version 1..40 that holds it at the error-correction level, the Reed-Solomon
/// blocks interleaved, and the matrix under the mask of the lowest penalty (<see cref="QrMatrix"/>). Checked
/// module for module against symbols the form application drew (version 1 and 15, level M).</summary>
internal static class QrEncoder
{
    private const int NumericMode = 1, AlphanumericMode = 2, ByteMode = 4, ModeBits = 4, TerminatorBits = 4;
    private const int MaxLevel = 3, DigitsPerGroup = 3, CharsPerPair = 2, AlphanumericBase = 45;
    private const int AlphanumericPairBits = 11, AlphanumericSingleBits = 6, ByteBits = 8;
    private const int SmallVersions = 9, MediumVersions = 26;
    private const byte PadFirst = 0xEC, PadSecond = 0x11;
    private const string Alphanumerics = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

    // An empty value is drawn as one NUL byte, as the form application draws it (probed: version 1, byte mode,
    // count 1, the byte 0).
    private const string EmptyValue = "\0";
    private static readonly GaloisReedSolomon Rs = new(0x11D, 0);

    // The character-count indicator's width in versions 1-9, 10-26 and 27-40 (Table 3).
    private static readonly int[] NumericCountBits = { 10, 12, 14 };
    private static readonly int[] AlphanumericCountBits = { 9, 11, 13 };
    private static readonly int[] ByteCountBits = { 8, 16, 16 };

    /// <summary>The symbol's modules (true = dark), row by row, for <paramref name="text"/> at error-correction
    /// <paramref name="level"/> (0..3 = L, M, Q, H; the /PMD ECC of a paper barcode field), or null when no
    /// version holds it.</summary>
    public static bool[][]? Encode(string text, int level)
    {
        if (level < 0 || level > MaxLevel) return null;
        if (text.Length == 0) text = EmptyValue;
        var mode = ModeOf(text);
        var data = mode == ByteMode ? DataBytes(text) : Encoding.ASCII.GetBytes(text);
        for (var version = QrTables.MinVersion; version <= QrTables.MaxVersion; version++)
        {
            var capacity = QrTables.DataCodewords(version, level) * 8;
            var bits = SegmentBits(mode, data, version);
            if (bits is null || bits.Count > capacity) continue;
            var codewords = Interleave(Codewords(bits, capacity / 8), version, level);
            return QrMatrix.Build(version, level, codewords);
        }
        return null;
    }

    private static int ModeOf(string text)
    {
        var numeric = true;
        var alphanumeric = true;
        foreach (var ch in text)
        {
            numeric &= ch is >= '0' and <= '9';
            alphanumeric &= Alphanumerics.IndexOf(ch) >= 0;
        }
        return numeric ? NumericMode : alphanumeric ? AlphanumericMode : ByteMode;
    }

    private static byte[] DataBytes(string text)
    {
        foreach (var ch in text)
            if (ch > 0xFF) return Encoding.UTF8.GetBytes(text);
        var bytes = new byte[text.Length];
        for (var i = 0; i < text.Length; i++) bytes[i] = (byte)text[i];
        return bytes;
    }

    /// <summary>The character-count indicator's width for a mode in a version (Table 3).</summary>
    private static int CountBits(int mode, int version)
    {
        var range = version <= SmallVersions ? 0 : version <= MediumVersions ? 1 : 2;
        var widths = mode switch
        {
            NumericMode => NumericCountBits,
            AlphanumericMode => AlphanumericCountBits,
            _ => ByteCountBits,
        };
        return widths[range];
    }

    /// <summary>The segment's mode indicator, character count and data bits; null when the count overflows
    /// its indicator.</summary>
    private static List<bool>? SegmentBits(int mode, byte[] data, int version)
    {
        var countBits = CountBits(mode, version);
        if (data.Length >= 1 << countBits) return null;
        var bits = new List<bool>();
        Append(bits, mode, ModeBits);
        Append(bits, data.Length, countBits);
        switch (mode)
        {
            case NumericMode:
                for (var i = 0; i < data.Length; i += DigitsPerGroup)
                {
                    var n = Math.Min(DigitsPerGroup, data.Length - i);
                    Append(bits, int.Parse(Encoding.ASCII.GetString(data, i, n)), n * 3 + 1);
                }
                break;
            case AlphanumericMode:
                for (var i = 0; i < data.Length; i += CharsPerPair)
                {
                    var first = Alphanumerics.IndexOf((char)data[i]);
                    if (i + 1 < data.Length)
                        Append(bits, first * AlphanumericBase + Alphanumerics.IndexOf((char)data[i + 1]), AlphanumericPairBits);
                    else Append(bits, first, AlphanumericSingleBits);
                }
                break;
            default:
                foreach (var b in data) Append(bits, b, ByteBits);
                break;
        }
        return bits;
    }

    private static void Append(List<bool> bits, int value, int count)
    {
        for (var i = count - 1; i >= 0; i--) bits.Add((value >> i & 1) == 1);
    }

    /// <summary>The data codewords: the bits, the terminator (up to four zeros), zeros to the byte boundary and
    /// the alternating pad codewords up to the version's data capacity.</summary>
    private static byte[] Codewords(List<bool> bits, int count)
    {
        var all = new List<bool>(bits);
        Append(all, 0, Math.Min(TerminatorBits, count * 8 - all.Count));
        while (all.Count % 8 != 0) all.Add(false);
        var codewords = new byte[count];
        for (var i = 0; i < all.Count; i++)
            if (all[i]) codewords[i >> 3] |= (byte)(0x80 >> (i & 7));
        for (int i = all.Count / 8, k = 0; i < count; i++, k++) codewords[i] = k % 2 == 0 ? PadFirst : PadSecond;
        return codewords;
    }

    /// <summary>The data split into the version's blocks (the short blocks first, the long ones a codeword
    /// longer), each block's check codewords computed, then the data codewords taken column by column across
    /// the blocks, followed by the check codewords the same way.</summary>
    private static byte[] Interleave(byte[] data, int version, int level)
    {
        var blocks = QrTables.Blocks(version, level);
        var ecLength = QrTables.EcPerBlock(version, level);
        var shortLength = data.Length / blocks;
        var longBlocks = data.Length % blocks;
        var dataBlocks = new byte[blocks][];
        var checkBlocks = new byte[blocks][];
        for (int b = 0, at = 0; b < blocks; b++)
        {
            var length = shortLength + (b >= blocks - longBlocks ? 1 : 0);
            dataBlocks[b] = new byte[length];
            Array.Copy(data, at, dataBlocks[b], 0, length);
            at += length;
            checkBlocks[b] = Rs.Checks(dataBlocks[b], ecLength);
        }
        var result = new List<byte>(data.Length + blocks * ecLength);
        for (var i = 0; i <= shortLength; i++)
            foreach (var block in dataBlocks)
                if (i < block.Length) result.Add(block[i]);
        for (var i = 0; i < ecLength; i++)
            foreach (var block in checkBlocks)
                result.Add(block[i]);
        return result.ToArray();
    }
}

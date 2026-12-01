using System.Text;

namespace Aspose.Pdf.Forms;

/// <summary>A Data Matrix ECC 200 symbol of ISO/IEC 16022: the value in ASCII encodation (a digit pair in one
/// codeword, a character above 127 behind the upper shift; bytes Latin-1 when every character has a Latin-1
/// code, UTF-8 otherwise), in the smallest square symbol that holds it, padded with the scrambled pad
/// codewords, the Reed-Solomon blocks interleaved and the codewords placed by <see cref="DataMatrixPlacement"/>
/// in the data regions between their finder and clock patterns.</summary>
internal static class DataMatrixEncoder
{
    private const int DigitPairBase = 130, UpperShift = 235, AsciiOffset = 1, AsciiMax = 127, UpperBase = 128;
    private const int PadFirst = 129, PadMultiplier = 149, PadModulo = 253, PadMax = 254;
    private static readonly GaloisReedSolomon Rs = new(0x12D, 1);

    /// <summary>The symbol's modules (true = dark), row by row, or null when the largest symbol cannot hold
    /// the value.</summary>
    public static bool[][]? Encode(string text)
    {
        var data = Ascii(DataBytes(text));
        var symbol = DataMatrixSymbol.Smallest(data.Count);
        if (symbol is null) return null;
        Pad(data, symbol.DataCodewords);
        var codewords = Interleave(data.ToArray(), symbol);
        var placement = DataMatrixPlacement.Place(codewords, symbol.MappingRows, symbol.MappingColumns);
        return symbol.Draw(placement);
    }

    private static byte[] DataBytes(string text)
    {
        foreach (var ch in text)
            if (ch > 0xFF) return Encoding.UTF8.GetBytes(text);
        var bytes = new byte[text.Length];
        for (var i = 0; i < text.Length; i++) bytes[i] = (byte)text[i];
        return bytes;
    }

    private static bool IsDigit(byte b) => b is >= (byte)'0' and <= (byte)'9';

    /// <summary>ASCII encodation (5.2.3): two digits in one codeword, a character up to 127 as itself plus one,
    /// a character above it as the upper shift and its value less 127.</summary>
    private static List<byte> Ascii(byte[] data)
    {
        var codewords = new List<byte>(data.Length);
        for (var i = 0; i < data.Length; i++)
        {
            var b = data[i];
            if (IsDigit(b) && i + 1 < data.Length && IsDigit(data[i + 1]))
            {
                codewords.Add((byte)(DigitPairBase + (b - '0') * 10 + (data[i + 1] - '0')));
                i++;
            }
            else if (b <= AsciiMax) codewords.Add((byte)(b + AsciiOffset));
            else
            {
                codewords.Add(UpperShift);
                codewords.Add((byte)(b - UpperBase + AsciiOffset));
            }
        }
        return codewords;
    }

    /// <summary>The pad codewords up to the capacity (5.2.3): the first 129 as it is, the others scrambled by
    /// the 253-state algorithm of their position.</summary>
    private static void Pad(List<byte> data, int capacity)
    {
        if (data.Count < capacity) data.Add(PadFirst);
        while (data.Count < capacity)
        {
            var position = data.Count + 1;
            var value = PadFirst + PadMultiplier * position % PadModulo + 1;
            data.Add((byte)(value <= PadMax ? value : value - PadMax));
        }
    }

    /// <summary>The data codewords dealt to the symbol's blocks in turn (codeword i to block i mod n), each
    /// block's check codewords computed and dealt back the same way after the data.</summary>
    private static byte[] Interleave(byte[] data, DataMatrixSymbol symbol)
    {
        var blocks = symbol.Blocks;
        var checksPerBlock = symbol.CheckCodewords / blocks;
        var codewords = new byte[data.Length + symbol.CheckCodewords];
        Array.Copy(data, codewords, data.Length);
        for (var b = 0; b < blocks; b++)
        {
            var block = new List<byte>();
            for (var i = b; i < data.Length; i += blocks) block.Add(data[i]);
            var checks = Rs.Checks(block, checksPerBlock);
            for (var k = 0; k < checksPerBlock; k++) codewords[data.Length + b + k * blocks] = checks[k];
        }
        return codewords;
    }
}

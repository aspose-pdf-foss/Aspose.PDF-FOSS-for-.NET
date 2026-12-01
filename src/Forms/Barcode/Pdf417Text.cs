namespace Aspose.Pdf.Forms;

/// <summary>PDF417 text compaction (ISO/IEC 15438 5.4.2.1): the four sub-modes, their characters' values, the
/// latch and shift sequences between them, and the pairing of two values into one codeword.</summary>
internal static class Pdf417Text
{
    private const int Upper = 0, Lower = 1, Mixed = 2, Punct = 3;
    private const int PairPadding = 29;
    private const string MixedChars = "0123456789&\r\t,:#-.$/+%*=^";
    private const string PunctChars = ";<>@[\\]_`~!\r\t,:\n-.$/\"|*()?{}'";

    // Latch sequences from one sub-mode (row) to another (column); 25 = punctuation latch, 27 = lower latch,
    // 28 = mixed latch, 29 = punctuation shift (read as a latch out of punctuation).
    private static readonly int[][][] Switches =
    {
        new[] { Array.Empty<int>(), new[] { 27 }, new[] { 28 }, new[] { 28, 25 } },
        new[] { new[] { 28, 28 }, Array.Empty<int>(), new[] { 28 }, new[] { 28, 25 } },
        new[] { new[] { 28 }, new[] { 27 }, Array.Empty<int>(), new[] { 25 } },
        new[] { new[] { 29 }, new[] { 29, 27 }, new[] { 29, 28 }, Array.Empty<int>() },
    };

    /// <summary>Whether text compaction holds the byte: tab, line feed, carriage return and the printable ASCII.</summary>
    public static bool Holds(byte b) => b is 9 or 10 or 13 or (>= 32 and <= 126);

    /// <summary>The value of the character in a sub-mode, or -1 when the sub-mode lacks it.</summary>
    private static int ValueIn(byte b, int subMode)
    {
        var ch = (char)b;
        switch (subMode)
        {
            case Upper: return ch == ' ' ? 26 : ch is >= 'A' and <= 'Z' ? ch - 'A' : -1;
            case Lower: return ch == ' ' ? 26 : ch is >= 'a' and <= 'z' ? ch - 'a' : -1;
            case Mixed: return ch == ' ' ? 26 : MixedChars.IndexOf(ch);
            default: return PunctChars.IndexOf(ch);
        }
    }

    /// <summary>The run's codewords: each character's value in the current sub-mode, the sub-mode changed where
    /// it lacks the character (lower, upper, mixed, then punctuation preferred), the values paired as 30a + b,
    /// a last odd value paired with 29.</summary>
    public static void Compact(List<byte> bytes, List<int> words)
    {
        var values = new List<int>(bytes.Count + 4);
        var subMode = Upper;
        foreach (var b in bytes)
        {
            if (ValueIn(b, subMode) < 0)
            {
                var next = Lower;
                foreach (var candidate in new[] { Lower, Upper, Mixed, Punct })
                    if (ValueIn(b, candidate) >= 0) { next = candidate; break; }
                values.AddRange(Switches[subMode][next]);
                subMode = next;
            }
            values.Add(ValueIn(b, subMode));
        }
        for (var i = 0; i < values.Count; i += 2)
            words.Add(30 * values[i] + (i + 1 < values.Count ? values[i + 1] : PairPadding));
    }
}

using System.Numerics;
using System.Text;

namespace Aspose.Pdf.Forms;

/// <summary>A PDF417 symbol of ISO/IEC 15438: the data compacted in the standard's text, numeric and byte modes,
/// the Reed-Solomon codewords over GF(929) of a level 0..8 appended, and the codewords laid out in rows of the
/// three clusters between their row indicators, each row a run of 17-module patterns between the start and stop
/// patterns. The compaction follows the usual encoder choices (a run of fewer than 13 digits beside text
/// stays text; a byte run latches with 924 when its length is a multiple of six).</summary>
internal static class Pdf417Encoder
{
    private const int TextLatch = 900, ByteLatch = 901, ByteLatchSixes = 924, NumericLatch = 902, PaddingCodeword = 900;
    private const int MaxDescriptor = 928, MinRows = 3, MaxRows = 90, MaxColumns = 30, Base = 929;
    private const int PatternModules = 17, StopModules = 18;
    private const int ShortNumericRun = 13, ByteGroup = 6, NumericGroup = 44;

    /// <summary>Modules across a symbol of <paramref name="columns"/> data columns: the start pattern, the left
    /// row indicator, the columns and the right row indicator at 17 each, then the stop pattern.</summary>
    public static int ModulesAcross(int columns) => PatternModules * (columns + 3) + StopModules;

    /// <summary>The symbol's rows of modules (true = dark) for <paramref name="text"/> in <paramref name="columns"/>
    /// data columns at error-correction <paramref name="level"/>, or null when the data does not fit 3..90 rows.</summary>
    public static bool[][]? Encode(string text, int columns, int level)
    {
        if (columns < 1 || columns > MaxColumns || level < 0 || level > 8) return null;
        var codewords = HighLevel(DataBytes(text), columns, level);
        if (codewords is null) return null;
        var rows = codewords.Count / columns;
        var symbol = new bool[rows][];
        for (var row = 0; row < rows; row++)
        {
            var cluster = row % 3;
            var third = row / 3 * 30;
            var byRows = (rows - 1) / 3;
            var byLevel = level * 3 + (rows - 1) % 3;
            var left = third + cluster switch { 0 => byRows, 1 => byLevel, _ => columns - 1 };
            var right = third + cluster switch { 0 => columns - 1, 1 => byRows, _ => byLevel };
            var modules = new bool[ModulesAcross(columns)];
            var at = 0;
            Put(modules, ref at, Pdf417Patterns.Start, PatternModules);
            Put(modules, ref at, Pdf417Patterns.Clusters[cluster][left], PatternModules);
            for (var c = 0; c < columns; c++)
                Put(modules, ref at, Pdf417Patterns.Clusters[cluster][codewords[row * columns + c]], PatternModules);
            Put(modules, ref at, Pdf417Patterns.Clusters[cluster][right], PatternModules);
            Put(modules, ref at, Pdf417Patterns.Stop, StopModules);
            symbol[row] = modules;
        }
        return symbol;
    }

    private static void Put(bool[] modules, ref int at, int pattern, int width)
    {
        for (var bit = width - 1; bit >= 0; bit--) modules[at++] = (pattern >> bit & 1) == 1;
    }

    /// <summary>The value's bytes: Latin-1 when every character has a Latin-1 code (the symbol's default
    /// interpretation), UTF-8 otherwise.</summary>
    private static byte[] DataBytes(string text)
    {
        foreach (var ch in text)
            if (ch > 0xFF) return Encoding.UTF8.GetBytes(text);
        var bytes = new byte[text.Length];
        for (var i = 0; i < text.Length; i++) bytes[i] = (byte)text[i];
        return bytes;
    }

    /// <summary>The length descriptor, the data codewords, the padding that fills the last row and the
    /// error-correction codewords; null when they need fewer than 3 or more than 90 rows.</summary>
    private static List<int>? HighLevel(byte[] data, int columns, int level)
    {
        var words = Compact(data);
        var ecCount = 1 << (level + 1);
        var total = words.Count + ecCount + 1;
        var padding = (columns - total % columns) % columns;
        var descriptor = words.Count + padding + 1;
        var rows = (total + padding) / columns;
        if (descriptor > MaxDescriptor || rows < MinRows || rows > MaxRows) return null;
        var all = new List<int>(total + padding) { descriptor };
        all.AddRange(words);
        for (var i = 0; i < padding; i++) all.Add(PaddingCodeword);
        all.AddRange(ErrorCorrection(all, ecCount));
        return all;
    }

    /// <summary>The Reed-Solomon codewords: the remainder of the data polynomial against the generator
    /// g(x) = (x - 3)(x - 3^2)...(x - 3^n) over GF(929), each term negated.</summary>
    private static int[] ErrorCorrection(List<int> words, int count)
    {
        var factors = GeneratorCoefficients(count);
        var ec = new int[count];
        foreach (var word in words)
        {
            var t = (word + ec[count - 1]) % Base;
            for (var x = count - 1; x >= 0; x--)
            {
                var below = x > 0 ? ec[x - 1] : 0;
                ec[x] = (below + Base - t * factors[x] % Base) % Base;
            }
        }
        var result = new int[count];
        for (var i = 0; i < count; i++)
        {
            var v = ec[count - 1 - i];
            result[i] = v > 0 ? Base - v : 0;
        }
        return result;
    }

    /// <summary>The coefficients of g(x) below its leading one, the constant term first.</summary>
    private static int[] GeneratorCoefficients(int count)
    {
        // g holds the coefficients from the highest power down; each step multiplies by (x - 3^i).
        var g = new List<int> { 1 };
        var root = 1;
        for (var i = 1; i <= count; i++)
        {
            root = root * 3 % Base;
            var next = new int[g.Count + 1];
            for (var j = 0; j < g.Count; j++)
            {
                next[j] = (next[j] + g[j]) % Base;
                next[j + 1] = (next[j + 1] + Base - root * g[j] % Base) % Base;
            }
            g = new List<int>(next);
        }
        var factors = new int[count];
        for (var i = 0; i < count; i++) factors[i] = g[count - i];
        return factors;
    }

    private enum Mode { Text, Numeric, Bytes }

    /// <summary>The data as codewords: runs of one mode each, a run of fewer than 13 digits beside text taken as
    /// text, neighbouring runs of one mode joined, every run after the first (and a first run that is not text)
    /// opened by its latch.</summary>
    private static List<int> Compact(byte[] data)
    {
        var runs = new List<(Mode mode, List<byte> bytes)>();
        foreach (var b in data)
        {
            var mode = b is >= (byte)'0' and <= (byte)'9' ? Mode.Numeric : Pdf417Text.Holds(b) ? Mode.Text : Mode.Bytes;
            if (runs.Count > 0 && runs[^1].mode == mode) runs[^1].bytes.Add(b);
            else runs.Add((mode, new List<byte> { b }));
        }
        for (var i = 0; i < runs.Count; i++)
        {
            if (runs[i].mode != Mode.Numeric || runs[i].bytes.Count >= ShortNumericRun) continue;
            var besideText = (i > 0 && runs[i - 1].mode == Mode.Text) || (i + 1 < runs.Count && runs[i + 1].mode == Mode.Text);
            if (besideText) runs[i] = (Mode.Text, runs[i].bytes);
        }
        var merged = new List<(Mode mode, List<byte> bytes)>();
        foreach (var run in runs)
        {
            if (merged.Count > 0 && merged[^1].mode == run.mode) merged[^1].bytes.AddRange(run.bytes);
            else merged.Add((run.mode, new List<byte>(run.bytes)));
        }
        var words = new List<int>();
        for (var i = 0; i < merged.Count; i++)
        {
            var (mode, bytes) = merged[i];
            if (i > 0 || mode != Mode.Text)
                words.Add(mode switch
                {
                    Mode.Text => TextLatch,
                    Mode.Numeric => NumericLatch,
                    _ => bytes.Count % ByteGroup == 0 ? ByteLatchSixes : ByteLatch,
                });
            switch (mode)
            {
                case Mode.Text: Pdf417Text.Compact(bytes, words); break;
                case Mode.Numeric: CompactNumeric(bytes, words); break;
                default: CompactBytes(bytes, words); break;
            }
        }
        return words;
    }

    /// <summary>Groups of up to 44 digits, each read with a leading 1 and written in base 900.</summary>
    private static void CompactNumeric(List<byte> digits, List<int> words)
    {
        for (var start = 0; start < digits.Count; start += NumericGroup)
        {
            var count = Math.Min(NumericGroup, digits.Count - start);
            var value = BigInteger.One;
            for (var i = 0; i < count; i++) value = value * 10 + (digits[start + i] - '0');
            var group = new List<int>();
            while (value > 0)
            {
                group.Add((int)(value % 900));
                value /= 900;
            }
            group.Reverse();
            words.AddRange(group);
        }
    }

    /// <summary>Groups of six bytes as five base-900 codewords; a shorter tail byte by byte.</summary>
    private static void CompactBytes(List<byte> bytes, List<int> words)
    {
        var start = 0;
        for (; start + ByteGroup <= bytes.Count; start += ByteGroup)
        {
            long value = 0;
            for (var i = 0; i < ByteGroup; i++) value = value * 256 + bytes[start + i];
            var group = new int[5];
            for (var i = 4; i >= 0; i--)
            {
                group[i] = (int)(value % 900);
                value /= 900;
            }
            words.AddRange(group);
        }
        for (; start < bytes.Count; start++) words.Add(bytes[start]);
    }
}

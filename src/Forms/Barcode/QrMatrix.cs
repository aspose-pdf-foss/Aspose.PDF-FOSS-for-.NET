namespace Aspose.Pdf.Forms;

/// <summary>The module matrix of a QR Code symbol (ISO/IEC 18004 6.3, 7.7-7.9): the finder patterns with their
/// separators, the timing patterns, the alignment patterns, the dark module, the codewords placed in two-module
/// columns snaking up and down from the bottom right, each of the eight masks tried and the one of the lowest
/// penalty kept, and the format (and, from version 7, version) information around it.</summary>
internal sealed class QrMatrix
{
    private const int MaskCount = 8, FinderSize = 7, TimingLine = 6, FormatBits = 15, VersionBits = 18;
    private const int FormatPolynomial = 0x537, FormatMask = 0x5412, VersionPolynomial = 0x1F25;
    private const int RunPenalty = 3, RunMinimum = 5, BlockPenalty = 3, FinderLikePenalty = 40, BalancePenalty = 10;
    private static readonly int[] LevelFormatBits = { 1, 0, 3, 2 };
    private static readonly bool[] FinderLike = { true, false, true, true, true, false, true };

    private readonly int _size;
    private readonly bool[,] _dark;
    private readonly bool[,] _function;

    private QrMatrix(int version)
    {
        _size = QrTables.Size(version);
        _dark = new bool[_size, _size];
        _function = new bool[_size, _size];
    }

    /// <summary>The symbol of a version at a level holding the interleaved codewords, rows top to bottom.</summary>
    public static bool[][] Build(int version, int level, byte[] codewords)
    {
        var m = new QrMatrix(version);
        m.DrawFunctionPatterns(version);
        m.PlaceCodewords(codewords);
        var best = 0;
        var bestPenalty = int.MaxValue;
        for (var mask = 0; mask < MaskCount; mask++)
        {
            m.ApplyMask(mask);
            m.DrawFormat(level, mask);
            var penalty = m.Penalty();
            if (penalty < bestPenalty)
            {
                best = mask;
                bestPenalty = penalty;
            }
            m.ApplyMask(mask);
        }
        m.ApplyMask(best);
        m.DrawFormat(level, best);
        var rows = new bool[m._size][];
        for (var y = 0; y < m._size; y++)
        {
            rows[y] = new bool[m._size];
            for (var x = 0; x < m._size; x++) rows[y][x] = m._dark[y, x];
        }
        return rows;
    }

    private void Set(int x, int y, bool dark)
    {
        _dark[y, x] = dark;
        _function[y, x] = true;
    }

    private void DrawFunctionPatterns(int version)
    {
        for (var i = 0; i < _size; i++)
        {
            Set(TimingLine, i, i % 2 == 0);
            Set(i, TimingLine, i % 2 == 0);
        }
        DrawFinder(FinderSize / 2, FinderSize / 2);
        DrawFinder(_size - 1 - FinderSize / 2, FinderSize / 2);
        DrawFinder(FinderSize / 2, _size - 1 - FinderSize / 2);
        var centres = QrTables.AlignmentCentres(version);
        var last = centres.Length - 1;
        for (var i = 0; i <= last; i++)
            for (var j = 0; j <= last; j++)
                if (!(i == 0 && j == 0 || i == 0 && j == last || i == last && j == 0))
                    DrawAlignment(centres[i], centres[j]);
        DrawFormat(0, 0);
        DrawVersion(version);
    }

    /// <summary>A finder pattern centred on (cx, cy) with its light separator ring, clipped to the symbol.</summary>
    private void DrawFinder(int cx, int cy)
    {
        const int Reach = FinderSize / 2 + 1;
        for (var dy = -Reach; dy <= Reach; dy++)
            for (var dx = -Reach; dx <= Reach; dx++)
            {
                int x = cx + dx, y = cy + dy;
                if (x < 0 || x >= _size || y < 0 || y >= _size) continue;
                var ring = Math.Max(Math.Abs(dx), Math.Abs(dy));
                Set(x, y, ring != 2 && ring != Reach);
            }
    }

    private void DrawAlignment(int cx, int cy)
    {
        for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
                Set(cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
    }

    /// <summary>The 15 format bits (level and mask with their BCH check, under the format mask) in both copies,
    /// and the dark module beside the bottom-left finder.</summary>
    private void DrawFormat(int level, int mask)
    {
        var data = LevelFormatBits[level] << 3 | mask;
        var rem = data;
        for (var i = 0; i < 10; i++) rem = rem << 1 ^ (rem >> 9) * FormatPolynomial;
        var bits = (data << 10 | rem) ^ FormatMask;
        bool Bit(int i) => (bits >> i & 1) == 1;
        for (var i = 0; i <= 5; i++) Set(8, i, Bit(i));
        Set(8, 7, Bit(6));
        Set(8, 8, Bit(7));
        Set(7, 8, Bit(8));
        for (var i = 9; i < FormatBits; i++) Set(FormatBits - 1 - i, 8, Bit(i));
        for (var i = 0; i < 8; i++) Set(_size - 1 - i, 8, Bit(i));
        for (var i = 8; i < FormatBits; i++) Set(8, _size - FormatBits + i, Bit(i));
        Set(8, _size - 8, true);
    }

    /// <summary>The 18 version bits (the version with its BCH check) in the two 6x3 blocks, from version 7.</summary>
    private void DrawVersion(int version)
    {
        if (version < QrTables.VersionInfoFrom) return;
        var rem = version;
        for (var i = 0; i < 12; i++) rem = rem << 1 ^ (rem >> 11) * VersionPolynomial;
        var bits = version << 12 | rem;
        for (var i = 0; i < VersionBits; i++)
        {
            var bit = (bits >> i & 1) == 1;
            int a = _size - 11 + i % 3, b = i / 3;
            Set(a, b, bit);
            Set(b, a, bit);
        }
    }

    /// <summary>The codewords' bits, most significant first, in two-module columns from the right edge, upward
    /// and downward in turn, skipping the vertical timing column and every function module; the remainder
    /// modules stay light.</summary>
    private void PlaceCodewords(byte[] codewords)
    {
        var i = 0;
        var total = codewords.Length * 8;
        for (var right = _size - 1; right >= 1; right -= 2)
        {
            if (right == TimingLine) right = TimingLine - 1;
            var upward = (right + 1 & 2) == 0;
            for (var step = 0; step < _size; step++)
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var y = upward ? _size - 1 - step : step;
                    if (_function[y, x] || i >= total) continue;
                    _dark[y, x] = (codewords[i >> 3] >> (7 - (i & 7)) & 1) == 1;
                    i++;
                }
        }
    }

    /// <summary>Inverts the non-function modules the mask's condition selects (applying it twice restores).</summary>
    private void ApplyMask(int mask)
    {
        for (var y = 0; y < _size; y++)
            for (var x = 0; x < _size; x++)
                if (!_function[y, x] && MaskHits(mask, x, y)) _dark[y, x] = !_dark[y, x];
    }

    private static bool MaskHits(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => (x / 3 + y / 2) % 2 == 0,
        5 => x * y % 2 + x * y % 3 == 0,
        6 => (x * y % 2 + x * y % 3) % 2 == 0,
        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
    };

    /// <summary>The mask evaluation of 7.8.3: runs of five or more of a colour in a line, 2x2 blocks of a
    /// colour, the 1:1:3:1:1 finder-like pattern with four light modules on a side (outside the symbol counts
    /// as light), and the dark proportion's distance from half in whole steps of 5%.</summary>
    private int Penalty()
    {
        var penalty = 0;
        var dark = 0;
        for (var a = 0; a < _size; a++)
        {
            penalty += LinePenalty(a, horizontal: true) + LinePenalty(a, horizontal: false);
            for (var b = 0; b < _size; b++)
            {
                if (_dark[a, b]) dark++;
                if (a + 1 < _size && b + 1 < _size && _dark[a, b] == _dark[a, b + 1]
                    && _dark[a, b] == _dark[a + 1, b] && _dark[a, b] == _dark[a + 1, b + 1])
                    penalty += BlockPenalty;
            }
        }
        var total = _size * _size;
        return penalty + Math.Abs(dark * 2 - total) * 10 / total * BalancePenalty;
    }

    private bool At(int line, int i, bool horizontal) =>
        i >= 0 && i < _size && (horizontal ? _dark[line, i] : _dark[i, line]);

    private int LinePenalty(int line, bool horizontal)
    {
        var penalty = 0;
        var run = 0;
        for (var i = 0; i < _size; i++)
        {
            run = i > 0 && At(line, i, horizontal) == At(line, i - 1, horizontal) ? run + 1 : 1;
            if (run == RunMinimum) penalty += RunPenalty;
            else if (run > RunMinimum) penalty++;
            if (IsFinderLike(line, i, horizontal)
                && (IsLight(line, i - 4, i, horizontal) || IsLight(line, i + FinderSize, i + FinderSize + 4, horizontal)))
                penalty += FinderLikePenalty;
        }
        return penalty;
    }

    private bool IsFinderLike(int line, int from, bool horizontal)
    {
        if (from + FinderSize > _size) return false;
        for (var k = 0; k < FinderSize; k++)
            if (At(line, from + k, horizontal) != FinderLike[k]) return false;
        return true;
    }

    private bool IsLight(int line, int from, int to, bool horizontal)
    {
        for (var i = from; i < to; i++)
            if (At(line, i, horizontal)) return false;
        return true;
    }
}

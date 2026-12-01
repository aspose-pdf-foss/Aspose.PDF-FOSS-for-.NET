namespace Aspose.Pdf.Forms;

/// <summary>The QR Code symbol tables of ISO/IEC 18004 (Table 9): for each version 1..40 and each
/// error-correction level (L, M, Q, H) the error-correction codewords of one block and the number of blocks.
/// The codewords a version holds, the alignment-pattern centres and the format and version information are
/// computed from the standard's formulas.</summary>
internal static class QrTables
{
    public const int MinVersion = 1, MaxVersion = 40;
    public const int VersionInfoFrom = 7;
    private const int FinderAndSeparatorModules = 64, FormatModules = 31, VersionInfoModules = 36;
    private const int AlignmentModules = 25, TimingOverlap = 5;
    private const int AlignmentEvery = 7, Version32 = 32, Version32Step = 26;

    // Index [level][version]; level 0..3 = L, M, Q, H; index 0 unused.
    private static readonly byte[][] EcCodewordsPerBlock =
    {
        new byte[] { 0, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
        new byte[] { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28 },
        new byte[] { 0, 13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
        new byte[] { 0, 17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
    };

    private static readonly byte[][] BlockCount =
    {
        new byte[] { 0, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25 },
        new byte[] { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49 },
        new byte[] { 0, 1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68 },
        new byte[] { 0, 1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81 },
    };

    /// <summary>Modules on a side of a version's symbol.</summary>
    public static int Size(int version) => version * 4 + 17;

    public static int EcPerBlock(int version, int level) => EcCodewordsPerBlock[level][version];

    public static int Blocks(int version, int level) => BlockCount[level][version];

    /// <summary>The codewords a version holds: its modules less the finder patterns with their separators and
    /// format areas, the timing patterns, the alignment patterns (less their overlap with the timing patterns)
    /// and the version information, in whole bytes.</summary>
    public static int TotalCodewords(int version)
    {
        var size = Size(version);
        var modules = size * size - FinderAndSeparatorModules * 3 - FormatModules - (size - 16) * 2;
        var count = AlignmentCentres(version).Length;
        if (count > 0) modules -= (count * count - 3) * AlignmentModules - (count - 2) * 2 * TimingOverlap;
        if (version >= VersionInfoFrom) modules -= VersionInfoModules;
        return modules / 8;
    }

    public static int DataCodewords(int version, int level) =>
        TotalCodewords(version) - EcPerBlock(version, level) * Blocks(version, level);

    /// <summary>The row/column coordinates of the alignment-pattern centres: none in version 1, else 6, the
    /// last at size - 7 and those between evenly spaced by an even step.</summary>
    public static int[] AlignmentCentres(int version)
    {
        if (version == 1) return Array.Empty<int>();
        var count = version / AlignmentEvery + 2;
        var step = version == Version32 ? Version32Step : (version * 4 + count * 2 + 1) / (count * 2 - 2) * 2;
        var centres = new int[count];
        centres[0] = 6;
        for (int i = count - 1, at = Size(version) - 7; i >= 1; i--, at -= step) centres[i] = at;
        return centres;
    }
}

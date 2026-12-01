namespace Aspose.Pdf.Forms;

/// <summary>A square Data Matrix ECC 200 symbol size of ISO/IEC 16022 (Table 7): its side in modules, the side
/// of a data region and the regions on a side, the data and check codewords and the Reed-Solomon blocks they
/// are interleaved over; and the drawing of the symbol from the placement's mapping matrix, each data region
/// between the solid finder lines on its left and bottom and the alternating clock lines on its top and right.</summary>
internal sealed class DataMatrixSymbol
{
    private static readonly DataMatrixSymbol[] Squares =
    {
        new(10, 8, 1, 3, 5, 1), new(12, 10, 1, 5, 7, 1), new(14, 12, 1, 8, 10, 1), new(16, 14, 1, 12, 12, 1),
        new(18, 16, 1, 18, 14, 1), new(20, 18, 1, 22, 18, 1), new(22, 20, 1, 30, 20, 1), new(24, 22, 1, 36, 24, 1),
        new(26, 24, 1, 44, 28, 1), new(32, 14, 2, 62, 36, 1), new(36, 16, 2, 86, 42, 1), new(40, 18, 2, 114, 48, 1),
        new(44, 20, 2, 144, 56, 1), new(48, 22, 2, 174, 68, 1), new(52, 24, 2, 204, 84, 2), new(64, 14, 4, 280, 112, 2),
        new(72, 16, 4, 368, 144, 4), new(80, 18, 4, 456, 192, 4), new(88, 20, 4, 576, 224, 4), new(96, 22, 4, 696, 272, 4),
        new(104, 24, 4, 816, 336, 6), new(120, 18, 6, 1050, 408, 6), new(132, 20, 6, 1304, 496, 8),
        new(144, 22, 6, 1558, 620, 10),
    };

    private const int FrameModules = 2;

    private DataMatrixSymbol(int size, int region, int regionsPerSide, int dataCodewords, int checkCodewords, int blocks)
    {
        Size = size;
        Region = region;
        RegionsPerSide = regionsPerSide;
        DataCodewords = dataCodewords;
        CheckCodewords = checkCodewords;
        Blocks = blocks;
    }

    public int Size { get; }
    public int Region { get; }
    public int RegionsPerSide { get; }
    public int DataCodewords { get; }
    public int CheckCodewords { get; }
    public int Blocks { get; }
    public int MappingRows => Region * RegionsPerSide;
    public int MappingColumns => Region * RegionsPerSide;

    /// <summary>The smallest square symbol that holds <paramref name="codewords"/> data codewords, or null.</summary>
    public static DataMatrixSymbol? Smallest(int codewords)
    {
        foreach (var symbol in Squares)
            if (symbol.DataCodewords >= codewords) return symbol;
        return null;
    }

    /// <summary>The symbol's modules, rows top to bottom, from the mapping matrix's bits.</summary>
    public bool[][] Draw(bool[,] mapping)
    {
        var cell = Region + FrameModules;
        var rows = new bool[Size][];
        for (var sy = 0; sy < Size; sy++)
        {
            rows[sy] = new bool[Size];
            int ry = sy % cell, mappingRow = sy / cell * Region + ry - 1;
            for (var sx = 0; sx < Size; sx++)
            {
                var rx = sx % cell;
                rows[sy][sx] = ry == cell - 1 || rx == 0
                    || (ry == 0 ? rx % 2 == 0
                        : rx == cell - 1 ? ry % 2 == 1
                        : mapping[mappingRow, sx / cell * Region + rx - 1]);
            }
        }
        return rows;
    }
}

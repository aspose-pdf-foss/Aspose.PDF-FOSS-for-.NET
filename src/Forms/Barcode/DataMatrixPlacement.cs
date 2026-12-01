namespace Aspose.Pdf.Forms;

/// <summary>The codeword placement of ISO/IEC 16022 Annex F: each codeword's eight bits as a "utah"-shaped group
/// of modules, the groups laid along diagonals that sweep up and to the right, then down and to the left, across
/// the mapping matrix (the data regions joined, without their finder and clock lines), the four corner shapes
/// used where a group would leave the matrix, wrapping at the edges, and a fixed pattern in a bottom-right
/// 2x2 corner no codeword reaches.</summary>
internal sealed class DataMatrixPlacement
{
    private readonly byte[] _codewords;
    private readonly int _rows;
    private readonly int _columns;
    private readonly sbyte[,] _bits;

    private DataMatrixPlacement(byte[] codewords, int rows, int columns)
    {
        _codewords = codewords;
        _rows = rows;
        _columns = columns;
        _bits = new sbyte[rows, columns];
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < columns; c++) _bits[r, c] = -1;
    }

    /// <summary>The mapping matrix (true = dark) of the codewords in <paramref name="rows"/> x
    /// <paramref name="columns"/> modules.</summary>
    public static bool[,] Place(byte[] codewords, int rows, int columns)
    {
        var p = new DataMatrixPlacement(codewords, rows, columns);
        p.Sweep();
        var dark = new bool[rows, columns];
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < columns; c++) dark[r, c] = p._bits[r, c] == 1;
        return dark;
    }

    private bool Placed(int row, int column) => _bits[row, column] >= 0;

    private void Sweep()
    {
        int pos = 0, row = 4, col = 0;
        do
        {
            if (row == _rows && col == 0) Corner(pos++, CornerOne);
            if (row == _rows - 2 && col == 0 && _columns % 4 != 0) Corner(pos++, CornerTwo);
            if (row == _rows - 2 && col == 0 && _columns % 8 == 4) Corner(pos++, CornerThree);
            if (row == _rows + 4 && col == 2 && _columns % 8 == 0) Corner(pos++, CornerFour);
            do
            {
                if (row < _rows && col >= 0 && !Placed(row, col)) Utah(row, col, pos++);
                row -= 2;
                col += 2;
            } while (row >= 0 && col < _columns);
            row++;
            col += 3;
            do
            {
                if (row >= 0 && col < _columns && !Placed(row, col)) Utah(row, col, pos++);
                row += 2;
                col -= 2;
            } while (row < _rows && col >= 0);
            row += 3;
            col++;
        } while (row < _rows || col < _columns);
        if (!Placed(_rows - 1, _columns - 1))
        {
            _bits[_rows - 1, _columns - 1] = 1;
            _bits[_rows - 2, _columns - 2] = 1;
            _bits[_rows - 1, _columns - 2] = 0;
            _bits[_rows - 2, _columns - 1] = 0;
        }
    }

    /// <summary>Bit <paramref name="bit"/> (1 = most significant) of codeword <paramref name="pos"/> at (row,
    /// col), a position off the matrix wrapped to the opposite edge.</summary>
    private void Module(int row, int col, int pos, int bit)
    {
        if (row < 0)
        {
            row += _rows;
            col += 4 - (_rows + 4) % 8;
        }
        if (col < 0)
        {
            col += _columns;
            row += 4 - (_columns + 4) % 8;
        }
        var value = pos < _codewords.Length ? _codewords[pos] : 0;
        _bits[row, col] = (sbyte)(value >> (8 - bit) & 1);
    }

    private void Utah(int row, int col, int pos)
    {
        Module(row - 2, col - 2, pos, 1);
        Module(row - 2, col - 1, pos, 2);
        Module(row - 1, col - 2, pos, 3);
        Module(row - 1, col - 1, pos, 4);
        Module(row - 1, col, pos, 5);
        Module(row, col - 2, pos, 6);
        Module(row, col - 1, pos, 7);
        Module(row, col, pos, 8);
    }

    // Each corner shape: its eight modules as (row, column) pairs, a negative value counted from the far edge
    // (-1 = the last row or column).
    private static readonly int[] CornerOne = { -1, 0, -1, 1, -1, 2, 0, -2, 0, -1, 1, -1, 2, -1, 3, -1 };
    private static readonly int[] CornerTwo = { -3, 0, -2, 0, -1, 0, 0, -4, 0, -3, 0, -2, 0, -1, 1, -1 };
    private static readonly int[] CornerThree = { -3, 0, -2, 0, -1, 0, 0, -2, 0, -1, 1, -1, 2, -1, 3, -1 };
    private static readonly int[] CornerFour = { -1, 0, -1, -1, 0, -3, 0, -2, 0, -1, 1, -3, 1, -2, 1, -1 };

    private void Corner(int pos, int[] shape)
    {
        for (var bit = 1; bit <= 8; bit++)
        {
            int r = shape[(bit - 1) * 2], c = shape[(bit - 1) * 2 + 1];
            Module(r < 0 ? _rows + r : r, c < 0 ? _columns + c : c, pos, bit);
        }
    }
}

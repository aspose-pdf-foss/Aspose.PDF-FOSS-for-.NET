using Aspose.Pdf.Core;

namespace Aspose.Pdf.Text;

/// <summary>
/// What an embedded TrueType program says about itself for its font descriptor: the glyph box of the
/// head table in thousandths of an em, the italic angle of the post table, and the flags those imply
/// (fixed pitch, italic). A descriptor of placeholders - a box of [0 descent 1000 ascent], an upright
/// angle for an italic face - misleads every reader that lays out or substitutes from it. The values
/// are read straight from the two tables: a full parse of every embedded face cost a form fill its time.
/// </summary>
internal static class FontDescriptorFacts
{
    private const int FixedPitchFlag = 1;
    private const int SymbolicFlag = 4;
    private const int NonsymbolicFlag = 32;
    private const int ItalicFlag = 64;
    private const double PdfUnitsPerEm = 1000.0;
    private const int OffsetTableSize = 12;
    private const int TableRecordSize = 16;
    private const int HeadUnitsPerEm = 18;
    private const int HeadBoxStart = 36;
    private const int HeadMinLength = 44;
    private const int PostItalicAngle = 4;
    private const int PostIsFixedPitch = 12;
    private const int PostMinLength = 16;
    private const double FixedPointOne = 65536.0;

    /// <summary>Sets /FontBBox, /ItalicAngle and /Flags on <paramref name="descriptor"/> from the program
    /// <paramref name="ttf"/>; <paramref name="flags"/> are the flags the program's metrics gave. Exactly one
    /// of Symbolic and Nonsymbolic is kept: Symbolic only for a face whose metrics say symbol and nothing
    /// else. A program whose tables cannot be read keeps the box and angle already set.</summary>
    internal static void Apply(PdfDictionary descriptor, byte[] ttf, int flags)
    {
        var symbolic = (flags & SymbolicFlag) != 0 && (flags & NonsymbolicFlag) == 0;
        flags = symbolic ? flags : (flags | NonsymbolicFlag) & ~SymbolicFlag;
        if (Table(ttf, "head", HeadMinLength) is { } head)
        {
            var unitsPerEm = U16(ttf, head + HeadUnitsPerEm);
            var scale = PdfUnitsPerEm / (unitsPerEm > 0 ? unitsPerEm : PdfUnitsPerEm);
            var box = new[] { I16(ttf, head + HeadBoxStart), I16(ttf, head + HeadBoxStart + 2), I16(ttf, head + HeadBoxStart + 4), I16(ttf, head + HeadBoxStart + 6) };
            if (box[2] > box[0] && box[3] > box[1])
            {
                var bbox = new PdfArray();
                foreach (var v in box) bbox.Add(new PdfInteger((long)Math.Round(v * scale)));
                descriptor.Set("FontBBox", bbox);
            }
        }
        if (Table(ttf, "post", PostMinLength) is { } post)
        {
            var italicAngle = (int)((uint)(U16(ttf, post + PostItalicAngle) << 16) | (uint)U16(ttf, post + PostItalicAngle + 2)) / FixedPointOne;
            if (italicAngle != 0)
            {
                descriptor.Set("ItalicAngle", new PdfReal(Math.Round(italicAngle, 2)));
                flags |= ItalicFlag;
            }
            if (U16(ttf, post + PostIsFixedPitch) != 0 || U16(ttf, post + PostIsFixedPitch + 2) != 0) flags |= FixedPitchFlag;
        }
        descriptor.Set("Flags", new PdfInteger(flags));
    }

    /// <summary>Where the table <paramref name="tag"/> starts in a single-face sfnt, when it is there and at
    /// least <paramref name="minLength"/> bytes long.</summary>
    private static int? Table(byte[] sfnt, string tag, int minLength)
    {
        if (sfnt.Length < OffsetTableSize) return null;
        var count = U16(sfnt, 4);
        for (var i = 0; i < count; i++)
        {
            var record = OffsetTableSize + i * TableRecordSize;
            if (record + TableRecordSize > sfnt.Length) return null;
            if (sfnt[record] != tag[0] || sfnt[record + 1] != tag[1] || sfnt[record + 2] != tag[2] || sfnt[record + 3] != tag[3]) continue;
            var offset = (int)((uint)(U16(sfnt, record + 8) << 16) | (uint)U16(sfnt, record + 10));
            var length = (int)((uint)(U16(sfnt, record + 12) << 16) | (uint)U16(sfnt, record + 14));
            return offset >= 0 && length >= minLength && offset + minLength <= sfnt.Length ? offset : null;
        }
        return null;
    }

    private static int U16(byte[] b, int at) => (b[at] << 8) | b[at + 1];

    private static short I16(byte[] b, int at) => (short)U16(b, at);
}

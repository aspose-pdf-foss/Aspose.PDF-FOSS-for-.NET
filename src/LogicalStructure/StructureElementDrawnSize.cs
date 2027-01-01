using System.Runtime.CompilerServices;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.LogicalStructure;

public partial class StructureElement
{
    // A program whose line ascent stands under this share of its typographic ascent is drawn smaller than it is set.
    private const double ScaledProgramShare = 0.95;
    // No program is taken as drawn at less than this share of its size: such tables say nothing of its glyphs.
    private const double LeastDrawnShare = 0.25;
    // The table directory of a TrueType program: its header, each record, and where a record keeps its table's offset.
    private const int SfntHeader = 12, TableRecord = 16, RecordOffset = 8;
    // Where the horizontal header keeps its ascent and the OS/2 table its typographic one.
    private const int HheaAscent = 4, TypoAscent = 68;
    // Where the head table keeps the units of the program's em.
    private const int UnitsPerEm = 18;
    // The share each font read so far is drawn at, kept as long as the font's dictionary is.
    private static readonly ConditionalWeakTable<PdfDictionary, object> DrawnShares = new();

    /// <summary>The share of its size a run's glyphs are drawn at. An exporter that embeds a TrueType face with its
    /// outlines scaled down - and its horizontal header with them - leaves the face's OS/2 table as the foundry wrote it,
    /// and sets the text at a size as much larger, so the page shows the letters at the size it means: a title set at 29
    /// points is drawn as tall as the face's 19. In a face as its foundry made it the line ascent is no less than the
    /// typographic one, so an ascent well under it is such a program, and their ratio the share; 1 for every other font -
    /// a subset whose OS/2 table gives the em itself as its typographic ascent among them: its outlines are the face's own.</summary>
    private static double DrawnShare(PdfReader reader, PdfDictionary font)
        // (read once for a font, whichever element's content asks: the program is decoded to read it)
        => (double)DrawnShares.GetValue(font, f => ReadDrawnShare(reader, f));

    private static double ReadDrawnShare(PdfReader reader, PdfDictionary font)
    {
        var descriptor = reader.ResolveDict(font.Get("FontDescriptor"));
        if (descriptor is null && reader.Resolve(font.Get("DescendantFonts")) is PdfArray { Count: > 0 } descendants)
            descriptor = reader.ResolveDict(reader.ResolveDict(descendants[0])?.Get("FontDescriptor"));
        var share = 1.0;
        if (descriptor is not null && reader.ResolveStream(descriptor.Get("FontFile2")) is { } program)
        {
            var data = reader.DecodeStream(program);
            var (ascent, typographic) = (TableShort(data, "hhea", HheaAscent), TableShort(data, "OS/2", TypoAscent));
            // (a typographic ascent of the em itself is a subsetter's filling, no foundry's: it says nothing of the outlines)
            if (ascent > 0 && typographic > 0 && typographic != TableShort(data, "head", UnitsPerEm)
                && ascent < ScaledProgramShare * typographic && ascent >= LeastDrawnShare * typographic)
                share = (double)ascent / typographic;
        }
        return share;
    }

    /// <summary>The signed 16-bit value a table of a TrueType program keeps at <paramref name="at"/>; 0 when the program
    /// has no such table or the table ends before it.</summary>
    private static int TableShort(byte[] data, string tag, int at)
    {
        if (data.Length < SfntHeader) return 0;
        var tables = (data[4] << 8) | data[5];
        for (var i = 0; i < tables; i++)
        {
            var record = SfntHeader + i * TableRecord;
            if (record + TableRecord > data.Length) return 0;
            if (data[record] != tag[0] || data[record + 1] != tag[1] || data[record + 2] != tag[2] || data[record + 3] != tag[3]) continue;
            var offset = ((long)data[record + RecordOffset] << 24) | ((long)data[record + RecordOffset + 1] << 16)
                         | ((long)data[record + RecordOffset + 2] << 8) | data[record + RecordOffset + 3];
            var length = ((long)data[record + RecordOffset + 4] << 24) | ((long)data[record + RecordOffset + 5] << 16)
                         | ((long)data[record + RecordOffset + 6] << 8) | data[record + RecordOffset + 7];
            if (at + 2 > length || offset + at + 2 > data.Length) return 0;
            return (short)((data[offset + at] << 8) | data[offset + at + 1]);
        }
        return 0;
    }
}

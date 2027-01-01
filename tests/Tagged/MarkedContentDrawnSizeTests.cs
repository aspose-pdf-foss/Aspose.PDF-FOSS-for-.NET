using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>The size a run of tagged text reports is the size its letters are seen at: an exporter that embeds a TrueType
/// face with its outlines scaled down - its horizontal header with them, its OS/2 table left as the foundry's - sets the
/// text as much larger, and the run reports the size the page shows.</summary>
public class MarkedContentDrawnSizeTests
{
    /// <summary>A TrueType program of two tables: a horizontal header of <paramref name="ascent"/> and an OS/2 table of
    /// the typographic ascent <paramref name="typographic"/> - and, when <paramref name="em"/> is given, a head table
    /// stating that many units to the em.</summary>
    private static byte[] Program(short ascent, short typographic, short em = 0)
    {
        var data = new byte[12 + 3 * 16 + 36 + 80 + 54];
        data[1] = 1;
        data[5] = (byte)(em > 0 ? 3 : 2);
        void Record(int at, string tag, int offset, int length)
        {
            for (var i = 0; i < 4; i++) data[at + i] = (byte)tag[i];
            data[at + 10] = (byte)(offset >> 8);
            data[at + 11] = (byte)offset;
            data[at + 14] = (byte)(length >> 8);
            data[at + 15] = (byte)length;
        }
        Record(12, "OS/2", 96, 80);
        Record(28, "hhea", 60, 36);
        if (em > 0) Record(44, "head", 176, 54);
        data[60 + 4] = (byte)(ascent >> 8);
        data[60 + 5] = (byte)ascent;
        data[96 + 68] = (byte)(typographic >> 8);
        data[96 + 69] = (byte)typographic;
        data[176 + 18] = (byte)(em >> 8);
        data[176 + 19] = (byte)em;
        return data;
    }

    /// <summary>A Letter page showing one line at 20 points in F1, a TrueType font embedding <paramref name="program"/>.</summary>
    private static byte[] Build(byte[] program)
    {
        const string content = "BT\n/F1 20 Tf\n1 0 0 1 72 700 Tm\n(The chart of the ninth of May) Tj\nET\n";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /TrueType /BaseFont /ABCDEF+Chart /Encoding /WinAnsiEncoding /FirstChar 32 /LastChar 32 /Widths [500] /FontDescriptor 6 0 R >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /FontDescriptor /FontName /ABCDEF+Chart /Flags 32 /FontBBox [0 -200 1000 800] /ItalicAngle 0 /Ascent 800 /Descent -200 /CapHeight 700 /StemV 80 /FontFile2 7 0 R >>",
            $"<< /Length {program.Length} /Length1 {program.Length} >>\nstream\n{Compat.Latin1.GetString(program)}\nendstream",
        };
        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(Compat.Latin1.GetBytes(s));
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Count];
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static float SizeOfTheLine(short ascent, short typographic, short em = 0)
    {
        using var doc = new Document(new MemoryStream(Build(Program(ascent, typographic, em))));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).SelectMany(e => e.GetMarkedContent(false))
            .First(i => i.Text.Trim().Length > 0).FontSize;
    }

    [Fact]
    public void ARunInAFaceEmbeddedWithItsOutlinesScaledDownReportsTheSizeItIsSeenAt()
        // The header's ascent 1044 under the foundry's typographic 1604: the letters are drawn at 0.651 of the 20 points.
        => Assert.Equal(20 * 1044 / 1604.0, SizeOfTheLine(1044, 1604), 2);

    [Theory]
    // A face as its foundry made it: the line ascent no less than the typographic one.
    [InlineData(1854, 1491)]
    [InlineData(1536, 1536)]
    // A header a little under the typographic ascent is a foundry's rounding, no scaled program.
    [InlineData(1480, 1491)]
    // Tables that say nothing: no typographic ascent, or a header next to nothing against it.
    [InlineData(1044, 0)]
    [InlineData(100, 1604)]
    public void ARunInAnyOtherFaceReportsTheSizeItIsSetAt(short ascent, short typographic)
        => Assert.Equal(20, SizeOfTheLine(ascent, typographic), 2);

    [Fact]
    public void ARunInASubsetGivingTheEmAsItsTypographicAscentReportsTheSizeItIsSetAt()
    {
        // A subsetter's OS/2 table: the typographic ascent is the em, 2048, over the face's own line ascent of 1878. The
        // outlines are the face's; the same tables under an em of 1000 would be a scaled program.
        Assert.Equal(20, SizeOfTheLine(1878, 2048, 2048), 2);
        Assert.Equal(20 * 1878 / 2048.0, SizeOfTheLine(1878, 2048, 1000), 2);
    }
}

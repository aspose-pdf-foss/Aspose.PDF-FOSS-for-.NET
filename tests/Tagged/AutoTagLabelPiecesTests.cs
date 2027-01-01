using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a numbered list whose labels the page shows a piece at a time - the number, then its stop,
/// each placed on its own, as a browser's print does: the entries are a list's items, their later lines the items' own,
/// no paragraphs cut where a line starts further in than the one over it.</summary>
public class AutoTagLabelPiecesTests
{
    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Courier (0.6 of the size per character).</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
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

    private static Document Tag(string content)
    {
        var doc = new Document(new MemoryStream(Build(content)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }



    private static string Show(double x, double y, string text) => FormattableString.Invariant($"BT /F1 10 Tf {x} {y} Td ({text}) Tj ET\n");

    /// <summary>An entry numbered <paramref name="number"/> at <paramref name="y"/>: its number and its stop shown apart,
    /// its text hanging at 60, its second line under it.</summary>
    private static string Entry(int number, double y, string first, string second)
        => Show(42, y, number.ToString(System.Globalization.CultureInfo.InvariantCulture)) + Show(48.1, y, ".") + Show(60, y, first) + Show(60, y - 12, second);

    [Fact]
    public void ANumberAndItsStopShownApartLabelAListsItem()
    {
        var page = Entry(1, 700, "Alderton, Moira (2031). The history of the northern canal", "and barge companies. Lantern House.")
                   + Entry(2, 670, "Brenmoor, Felicity (2032). Lock keepers' workshops,", "drawings and photographs. Printed for the museum.")
                   + Entry(3, 640, "Corwell, Ada (2030). The first barge of the line and", "its trials on the upper reach. Reprinted in 2031.");
        using var doc = Tag(page);

        var items = doc.TaggedContent.StructTreeRootElement.FindElements<ListLIElement>(true);
        Assert.Equal(3, items.Count);
        // Each item holds both its lines.
        string Text(StructureElement e) => string.Concat(e.FindElements<StructureElement>(true).Append(e).SelectMany(x => x.GetMarkedContent(false)).Select(i => i.Text));
        Assert.Contains("Lantern House", Text(items[0]));
        Assert.Contains("Alderton", Text(items[0]));
        Assert.Contains("Reprinted in 2031", Text(items[2]));
    }
}

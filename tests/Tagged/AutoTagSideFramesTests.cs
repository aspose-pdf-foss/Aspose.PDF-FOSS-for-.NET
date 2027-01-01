using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of two ruled frames set side by side: an article's opening lines over a box of contents at the
/// left, and at their right a fact sheet ruled into rows - each frame is ruled for itself, and the lines beside the sheet
/// are the page's text, no column of the sheet's table.</summary>
public class AutoTagSideFramesTests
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


    private static string Line(double x, double y, string text) => FormattableString.Invariant($"BT /F1 10 Tf {x} {y} Td ({text}) Tj ET\n");

    // The opening lines, 240 points wide, from the page's top down to the box of contents under them.
    private static readonly string[] Lead =
    {
        "The mill was the oldest in the valley and", "was built to grind the oats grown on", "the slopes above the mountain village.",
        "It had been put up without a roof or a", "working sluice gate, and so could not run", "in winter as the newer mills would do.",
        "It had been meant to be rebuilt for that", "after its trials, but details of the plan", "changed while the second one was built.",
    };
    // The box of contents, ruled round, under the opening lines.
    private const string Contents = "0.5 w\n40 300 250 180 re S\n";
    // The fact sheet at the right, taller than the box: ruled round and between its rows, a rule down between its columns.
    private static readonly int[] SheetRows = { 720, 690, 660, 630, 600, 570, 540, 510, 480, 450, 420, 390 };

    private static string Page()
    {
        var sb = new System.Text.StringBuilder(Contents);
        for (var i = 0; i < Lead.Length; i++) sb.Append(Line(40, 706 - 14 * i, Lead[i]));
        sb.Append(Line(48, 462, "Contents")).Append(Line(48, 440, "Construction")).Append(Line(48, 426, "Service")).Append(Line(48, 412, "Gallery"));
        foreach (var y in SheetRows) sb.Append(FormattableString.Invariant($"320 {y} m 560 {y} l S\n"));
        foreach (var x in new[] { 320, 420, 560 }) sb.Append(FormattableString.Invariant($"{x} {SheetRows[^1]} m {x} {SheetRows[0]} l S\n"));
        var facts = new[] { ("Number", "MW-304"), ("Country", "Upper Valley"), ("Award", "May 14, 1831"), ("Status", "On display"), ("Location", "Millbrook") };
        for (var i = 0; i < facts.Length; i++)
            sb.Append(Line(326, SheetRows[i] - 20, facts[i].Item1)).Append(Line(426, SheetRows[i] - 20, facts[i].Item2));
        return sb.ToString();
    }

    [Fact]
    public void TheLinesBesideAFactSheetOverABoxOfContentsAreNoColumnOfTheSheet()
    {
        using var doc = Tag(Page());
        var tables = doc.TaggedContent.StructTreeRootElement.FindElements<TableElement>(true);
        string Text(StructureElement e) => string.Join(" ", e.FindElements<StructureElement>(true).Append(e).SelectMany(x => x.GetMarkedContent(false)).Select(i => i.Text.Trim()));

        // The sheet is a table of its own rows; no table holds the opening lines.
        Assert.Contains(tables, t => Text(t).Contains("Upper Valley"));
        Assert.DoesNotContain(tables, t => Text(t).Contains("built to grind the oats"));
    }
}

using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A report page's inline typography: its footnote marks raised at the sheet's size, its code in the code face,
/// a quotation's attribution on a line of its own and its paragraphs justified, in the faces the page embeds.</summary>
public class HtmlToPdfReportTypographyTests
{
    private const string Paragraph = "The library opened on 302 days in 2025, eleven more than the year before, and for the "
        + "first time kept the reading room open until nine in the evening from Monday to Thursday. The late hours were an "
        + "experiment the members voted for, and by October they accounted for one visit in six, and for almost half of the "
        + "visits made by readers under twenty-five.";

    private static Document Load(string html, bool sheetPageRule)
    {
        var options = new HtmlLoadOptions { IsPriorityCssPageRule = sheetPageRule };
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), options);
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static string Page(string css, string body) => "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><style>"
        + "body { font-family: Georgia, \"Times New Roman\", serif; font-size: 12.5px; }" + css
        + "</style></head><body>" + body + "</body></html>";

    private static TextFragment Fragment(Document doc, string text)
    {
        var absorber = new TextFragmentAbsorber(text);
        doc.Pages.Accept(absorber);
        return absorber.TextFragments!.Cast<TextFragment>().First();
    }

    /// <summary>The right edge of each line of the first page's text, top line first.</summary>
    private static double[] LineRightEdges(Document doc)
    {
        var absorber = new TextFragmentAbsorber();
        doc.Pages[1].Accept(absorber);
        return absorber.TextFragments!.Cast<TextFragment>()
            .GroupBy(f => System.Math.Round(f.Rectangle!.LLY))
            .OrderByDescending(g => g.Key)
            .Select(g => g.Max(f => f.Rectangle!.URX))
            .ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFootnoteMarkStandsRaisedAtTheSheetsSize(bool sheetPageRule)
    {
        using var doc = Load(Page("sup { font-size: 8.5px; }", "<p>It lent 1,140 times in its first year.<sup>7</sup></p>"),
            sheetPageRule);
        var mark = Fragment(doc, "7");
        Assert.InRange(mark.TextState!.FontSize, 6.3, 6.45);
        // (up by a third of the paragraph's 9.375 pt and a pixel)
        Assert.InRange(mark.TextState.TextRise, 3.8, 3.95);
        Assert.Equal(0, Fragment(doc, "first year").TextState!.TextRise);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARaisedMarkMakesItsLineTaller(bool sheetPageRule)
    {
        // (the mark's box reaches over the line's own, so the line and everything after it stand lower, as a browser
        // sets them: about 3 pt under a 12 pt line)
        const string Next = "<p>The late hours were an experiment.</p>";
        using var marked = Load(Page("", "<p>It lent 1,140 times.<sup>7</sup></p>" + Next), sheetPageRule);
        using var plain = Load(Page("", "<p>It lent 1,140 times.</p>" + Next), sheetPageRule);
        var drop = Fragment(plain, "It lent").Position!.YIndent - Fragment(marked, "It lent").Position!.YIndent;
        Assert.InRange(drop, 1.5, 4);
        Assert.InRange(Fragment(plain, "The late hours").Position!.YIndent - Fragment(marked, "The late hours").Position!.YIndent,
            drop - 0.01, drop + 0.01);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CodeTheSheetSetsInAMonospaceFaceKeepsItsFace(bool sheetPageRule)
    {
        using var doc = Load(Page("code { font-family: \"Courier New\", monospace; font-size: 11.5px; }",
            "<p>A book is filed on the <code>shelf</code> it was catalogued for.</p>"), sheetPageRule);
        var prose = Fragment(doc, "A book is filed").TextState!.Font!.FontName;
        // (only where the body's face is installed: elsewhere the page draws in a fallback face)
        if (!prose.Contains("Georgia")) return;
        var code = Fragment(doc, "shelf");
        Assert.Contains("Courier", code.TextState!.Font!.FontName);
        Assert.Contains("Georgia", Fragment(doc, "it was catalogued").TextState!.Font!.FontName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQuotationsAttributionStandsUprightOnALineOfItsOwn(bool sheetPageRule)
    {
        using var doc = Load(Page("blockquote { font-style: italic; } blockquote span { display: block; font-style: normal; font-size: 11px; }",
            "<p>" + Paragraph + "</p><blockquote>\"I come for the quiet.\" <span>- a member since 1987</span></blockquote>"),
            sheetPageRule);
        var quote = Fragment(doc, "I come for the quiet");
        var attribution = Fragment(doc, "a member since 1987");
        Assert.True(attribution.Position!.YIndent < quote.Position!.YIndent - 5);
        Assert.InRange(attribution.TextState!.FontSize, 8.1, 8.4);
        if (!quote.TextState!.Font!.FontName.Contains("Georgia")) return;
        Assert.Contains("Italic", quote.TextState.Font.FontName);
        Assert.DoesNotContain("Italic", attribution.TextState.Font!.FontName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQuotationsAttributionStandsOnItsOwnMarginAndLine(bool sheetPageRule)
    {
        // (3px under the quote and on a line of its own 11px size, as a browser steps it - 14.25 pt between the two
        // baselines - where it stood the quotation's 10px margin and line under it)
        using var doc = Load(Page("body { line-height: 1.45; } blockquote { margin: 10px 26px; padding: 6px 12px; }"
            + " blockquote span { display: block; font-size: 11px; margin-top: 3px; }",
            "<p>" + Paragraph + "</p><blockquote>\"I come for the quiet.\" <span>- a member since 1987</span></blockquote>"),
            sheetPageRule);
        var step = Fragment(doc, "I come for the quiet").Position!.YIndent - Fragment(doc, "a member since 1987").Position!.YIndent;
        Assert.InRange(step, 13.5, 15.25);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQuotationsSheetMarginTakesThePlaceOfItsOwn(bool sheetPageRule)
    {
        // (26px in from the paragraph, where the sheet's margin stood past the UA's 40px)
        using var doc = Load(Page("blockquote { margin: 10px 26px; }",
            "<p>" + Paragraph + "</p><blockquote>I come for the quiet.</blockquote>"), sheetPageRule);
        var indent = Fragment(doc, "I come for the quiet").Position!.XIndent - Fragment(doc, "The library opened").Position!.XIndent;
        Assert.InRange(indent, 19, 20.5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnItalicQuotationsLinesStayInsideItsBox(bool sheetPageRule)
    {
        // (wrapped on the italic face's advances: on the upright face's narrower ones its first line ran past the
        // box's right edge, 28.5 pt in from the paragraph's - the sheet's 26px margin and 12px padding)
        using var doc = Load(Page("p, blockquote { text-align: justify; }"
            + " blockquote { margin: 10px 26px; padding: 6px 12px; font-style: italic; }",
            "<p>" + Paragraph + "</p><blockquote>I come for the quiet, and I stay because somebody always knows which"
            + " shelf I meant, and the people at the desk remember what I read last winter and what I said I would"
            + " read next.</blockquote>"), sheetPageRule);
        var edges = LineRightEdges(doc);
        Assert.True(edges.Length >= 5);
        var boxRight = edges[0] - 28.5;
        Assert.InRange(edges[^3], boxRight - 0.5, boxRight + 0.5);
        Assert.InRange(edges[^2], boxRight - 0.5, boxRight + 0.5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AColumnGroupSetsItsParagraphsInBalancedColumns(bool sheetPageRule)
    {
        // (two columns 24px apart side by side from the group's top, as tall as each other within a line, a paragraph
        // broken where the first one fills; what follows stands under the taller one)
        using var doc = Load(Page(".columns { column-count: 2; column-gap: 24px; } p { margin: 0 0 8px; }",
            "<div class=\"columns\"><p>" + Paragraph + "</p><p>" + Paragraph + "</p><p>" + Paragraph + "</p></div>"
            + "<p>Signed for the board.</p>"), sheetPageRule);
        var absorber = new TextFragmentAbsorber();
        doc.Pages[1].Accept(absorber);
        var lines = absorber.TextFragments!.Cast<TextFragment>()
            .GroupBy(f => (System.Math.Round(f.Position!.YIndent, 1), f.Position.XIndent < 250))
            .Select(g => (Y: g.Key.Item1, Left: g.Key.Item2, X: g.Min(f => f.Position!.XIndent), Text: string.Concat(g.Select(f => f.Text))))
            .ToList();
        var after = lines.Single(l => l.Text.Replace(" ", "").Contains("Signedfortheboard"));
        var first = lines.Where(l => l.Left && l.Y > after.Y).ToList();
        var second = lines.Where(l => !l.Left).ToList();
        Assert.True(first.Count >= 4 && second.Count >= 4);
        Assert.InRange(first.Count - second.Count, -1, 1);
        Assert.Equal(first.Max(l => l.Y), second.Max(l => l.Y), 1);
        var step = second.Min(l => l.X) - first.Min(l => l.X);
        var box = LineRightEdges(doc).Max() - first.Min(l => l.X);
        Assert.InRange(step, (box - 18) / 2 + 17.5, (box - 18) / 2 + 18.5);
        Assert.True(after.Y < second.Min(l => l.Y) && after.Y < first.Min(l => l.Y));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGridsRowsStandOnTheBodysLineTheirPaddingAndTheirRule(bool sheetPageRule)
    {
        // (11.5px cells under `body { line-height: 1.45 }`, padded 4px and ruled 1px under: a browser steps the rows
        // 16.675 + 8 + 1 = 25.675px apart, where they stepped on the face's own line and the table's 1px padding too)
        var rows = string.Concat(new[] { "Visits", "Loans", "Events", "Members" }.Select(n => "<tr><td>" + n + "</td><td>61,480</td></tr>"));
        using var doc = Load(Page("body { line-height: 1.45; } table { border-collapse: collapse; font-family: Arial, sans-serif; font-size: 11.5px; }"
            + " td { border-bottom: 1px solid #dadce0; padding: 4px 8px; }",
            "<p>" + Paragraph + "</p><table>" + rows + "</table>"), sheetPageRule);
        var pitch = (Fragment(doc, "Visits").Position!.YIndent - Fragment(doc, "Members").Position!.YIndent) / 3;
        Assert.InRange(pitch, 25.675 * 0.75 - 0.3, 25.675 * 0.75 + 0.3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APreformattedRecordStandsOnTheBodysLine(bool sheetPageRule)
    {
        // (11px Courier lines under `body { line-height: 1.45 }`: a browser steps them 15.95px apart, where they stepped
        // on the face's own line)
        using var doc = Load(Page("body { line-height: 1.45; } pre { font-family: \"Courier New\", monospace; font-size: 11px; }",
            "<p>" + Paragraph + "</p><pre>\nrecord   2025-04417\ntitle    The river trade\nauthor   Verhagen, Marit\n</pre>"), sheetPageRule);
        var pitch = (Fragment(doc, "record").Position!.YIndent - Fragment(doc, "author").Position!.YIndent) / 2;
        Assert.InRange(pitch, 11 * 1.45 * 0.75 - 0.3, 11 * 1.45 * 0.75 + 0.3);
    }

    [Fact]
    public void AParagraphOpensNoPageWithItsFirstLineAlone()
    {
        // (a browser's default `orphans: 2`: whatever the lines above it, a paragraph crossing the page foot leaves at
        // least two of its lines on the page it opens on)
        var paragraph = "Opening " + string.Join(" ", Enumerable.Range(2, 70).Select(i => "w" + i));
        var crossed = false;
        for (var fillers = 30; fillers < 60; fillers++)
        {
            var body = string.Concat(Enumerable.Range(1, fillers).Select(i => "<p>Line " + i + "</p>")) + "<p>" + paragraph + "</p>";
            using var doc = Load(Page("body { line-height: 20px; } p { margin: 0; }", body), false);
            var opening = Fragment(doc, "Opening").Page!;
            var absorber = new TextFragmentAbsorber();
            opening.Accept(absorber);
            var lines = absorber.TextFragments!.Cast<TextFragment>()
                .Where(f => f.Text.Contains("Opening") || f.Text.Contains('w'))
                .Select(f => Math.Round(f.Position!.YIndent)).Distinct().Count();
            Assert.True(lines >= 2, $"{fillers} fillers: the paragraph opens page {opening.Number} with {lines} line");
            crossed |= opening.Number < doc.Pages.Count;
        }
        Assert.True(crossed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AJustifiedParagraphFillsItsBoxButOnItsLastLine(bool sheetPageRule)
    {
        using var doc = Load(Page("p { text-align: justify; } em { font-style: italic; }",
            "<p>" + Paragraph.Replace("the members", "<em>the members</em>") + "</p>"), sheetPageRule);
        var edges = LineRightEdges(doc);
        Assert.True(edges.Length >= 3);
        for (var i = 1; i < edges.Length - 1; i++)
            Assert.InRange(edges[i], edges[0] - 0.5, edges[0] + 0.5);
        Assert.True(edges[^1] < edges[0] - 20);
    }
}

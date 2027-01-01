using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>One absorber fed every page of a document: each page's fragments are read for raised and lowered
/// text against their own neighbours as the page is added - the collection is not read again from its start
/// for every page - and a segment states its characters when they are asked for.</summary>
public sealed class WholeDocumentAbsorbTests
{
    private const int Pages = 3;

    private static Document Build()
    {
        // Each page: a base word, a small raised mark after it, a small mark on the baseline after another word.
        var objects = new System.Collections.Generic.List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Join(" ", Enumerable.Range(0, Pages).Select(p => $"{4 + 2 * p} 0 R"))}] /Count {Pages} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        };
        for (var p = 0; p < Pages; p++)
        {
            var content = "BT /F1 12 Tf 1 0 0 1 100 700 Tm (Base) Tj ET\nBT /F1 6 Tf 1 0 0 1 128 705 Tm (up) Tj ET\n"
                + "BT /F1 12 Tf 1 0 0 1 100 600 Tm (Water) Tj ET\nBT /F1 6 Tf 1 0 0 1 134 600 Tm (lo) Tj ET\n";
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {5 + 2 * p} 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        var ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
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
        return new Document(new MemoryStream(ms.ToArray()));
    }

    [Fact]
    public void RaisedAndLoweredTextIsToldOnEveryPageOfTheWalk()
    {
        using var doc = Build();
        var absorber = new TextFragmentAbsorber();
        doc.Pages.Accept(absorber);
        var fragments = absorber.TextFragments.Cast<TextFragment>().ToList();
        Assert.Equal(Pages * 4, fragments.Count);
        Assert.Equal(Pages, fragments.Count(f => f.Text == "up" && f.TextState.IsSuperscript));
        Assert.Equal(Pages, fragments.Count(f => f.Text == "lo" && f.TextState.IsSubscript));
        Assert.DoesNotContain(fragments, f => f.Text is "Base" or "Water" && (f.TextState.IsSuperscript || f.TextState.IsSubscript));
    }

    [Fact]
    public void ThePagesTakenOneByOneTellTheSame()
    {
        using var doc = Build();
        var absorber = new TextFragmentAbsorber();
        foreach (Page page in doc.Pages) page.Accept(absorber);
        var fragments = absorber.TextFragments.Cast<TextFragment>().ToList();
        Assert.Equal(Pages, fragments.Count(f => f.Text == "up" && f.TextState.IsSuperscript));
        Assert.Equal(Pages, fragments.Count(f => f.Text == "lo" && f.TextState.IsSubscript));
    }

    [Fact]
    public void ASegmentStatesItsCharactersWhenAsked()
    {
        using var doc = Build();
        var absorber = new TextFragmentAbsorber();
        doc.Pages[1].Accept(absorber);
        var water = absorber.TextFragments.Cast<TextFragment>().Single(f => f.Text == "Water").Segments[1];
        Assert.Equal(5, water.Characters.Count);
        var boxes = water.Characters.Select(c => c.Rectangle).ToList();
        Assert.Equal(100, boxes[0].LLX, 1);
        // The characters stand one after another along the word.
        for (var k = 1; k < boxes.Count; k++) Assert.True(boxes[k].LLX > boxes[k - 1].LLX);
        // Asked again, the same characters answer.
        Assert.Same(water.Characters[1], water.Characters[1]);
    }

    [Fact]
    public void AStateMakesItsFormattingOptionsWhenAskedAndKeepsWhatItIsGiven()
    {
        var state = new TextState();
        var own = state.FormattingOptions;
        Assert.NotNull(own);
        Assert.Same(own, state.FormattingOptions);
        var given = new TextFormattingOptions();
        state.FormattingOptions = given;
        Assert.Same(given, state.FormattingOptions);

        // A state that takes another's changes shares its options, made or not yet made.
        var source = new TextState();
        var taker = new TextState();
        taker.ApplyChangesFrom(source);
        Assert.Same(source.FormattingOptions, taker.FormattingOptions);
    }
}

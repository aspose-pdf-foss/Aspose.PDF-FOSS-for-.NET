using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a sheet of entries with a value set beside some of them - a notice's actions, what they are
/// taken on and the positions they are taken at: its rows are read across, each value after the entry it stands beside,
/// where two columns of text are read one after the other.</summary>
public class AutoTagSheetRowsTests
{
    /// <summary>A Letter page drawing <paramref name="content"/> with F1 Helvetica and F2 Helvetica-Bold.</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [5 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 6 0 R /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> >>",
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

    private static string Text(string font, double x, double y, string text)
        => System.FormattableString.Invariant($"BT /{font} 9 Tf {x} {y} Td ({text}) Tj ET\n");

    // The actions stand at the margin, what they are taken on further in, the positions at one edge at the right.
    private const double Action = 70, Subject = 141, Position = 389, Pitch = 13;

    /// <summary>One notice from <paramref name="top"/> down: the chart it corrects, an insertion at three positions - the
    /// second beside a line of its own, the third alone on its row - a line with no position, and a deletion at one.</summary>
    internal static string Notice(double top, int n)
        => Text("F2", Action, top, $"Chart 29{n} [ previous update 67{n}/25 ]")
           + Text("F1", Action, top - Pitch, "Insert") + Text("F1", Subject, top - Pitch, $"plank, 1{n}") + Text("F1", Position, top - Pitch, $"47 2{n}.6N., 18 57.5E.")
           + Text("F1", Subject, top - 2 * Pitch, "fence line, joining:") + Text("F1", Position, top - 2 * Pitch, $"47 2{n}.3N., 18 55.9E.")
           + Text("F1", Position, top - 3 * Pitch, $"47 2{n}.2N., 18 55.2E.")
           + Text("F1", Subject, top - 4 * Pitch, "notice, right E of:")
           + Text("F1", Action, top - 5 * Pitch, "Delete") + Text("F1", Subject, top - 5 * Pitch, $"painted board {n}") + Text("F1", Position, top - 5 * Pitch, $"47 2{n}.9N., 18 58.2E.");

    /// <summary>A page of five notices one under another.</summary>
    internal static string Notices() => string.Concat(Enumerable.Range(0, 5).Select(n => Notice(720 - n * 8 * Pitch, n + 1)));

    private static string Read(string content)
    {
        using var doc = new Document(new MemoryStream(Build(content)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return string.Join(" ", doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true)
            .Select(e => string.Concat(e.GetMarkedContent(false).Select(i => i.Text)).Trim()).Where(t => t.Length > 0));
    }

    [Fact]
    public void APositionIsReadAfterTheEntryItStandsBeside()
    {
        var read = Read(Notices());

        // The first notice's positions are read with its rows: before its deletion, and before the second notice.
        var first = read.IndexOf("47 21.6N.", System.StringComparison.Ordinal);
        Assert.True(first >= 0, read);
        Assert.True(first < read.IndexOf("notice, right E of:", System.StringComparison.Ordinal), read);
        Assert.True(read.IndexOf("47 21.9N.", System.StringComparison.Ordinal) < read.IndexOf("Chart 292", System.StringComparison.Ordinal), read);
        // Each row is read from its action to its position.
        Assert.True(read.IndexOf("painted board 1", System.StringComparison.Ordinal) < read.IndexOf("47 21.9N.", System.StringComparison.Ordinal), read);
    }

    // A position's letter stands before it, set apart from the entry's text and a little under its line.
    private const double Letter = 368, LetterDrop = 1.9;

    /// <summary>One notice whose entries reach far across the sheet, each insertion ending with the letter of its position
    /// before the position, each deletion beside the letter it refers to.</summary>
    private static string LetteredNotice(double top, int n, bool shortTitle = false)
    {
        // (the title ends between the letters' edge and the positions', or well short of the letters)
        var c = new System.Text.StringBuilder(Text("F2", Action, top, shortTitle ? $"Chart 29{n} [ previous update 67{n}/25 ]"
            : $"Chart 29{n} (Sheet C, Upper Meadow) [ previous update 67{n}/25 ] DATUM"));
        for (var k = 0; k < 2; k++)
        {
            var (y, letter) = (top - (2 * k + 1) * Pitch, (char)('a' + k));
            c.Append(Text("F1", Action, y, "Insert")).Append(Text("F1", Subject, y, $"plank, 1{n} , and carry 2m railing on to the corner"))
                .Append(Text("F1", Letter, y - LetterDrop, $"\\({letter}\\)")).Append(Text("F1", Position, y - LetterDrop, $"47 2{n}.{k}N., 18 57.5E."));
            c.Append(Text("F1", Action, y - Pitch, "Delete")).Append(Text("F1", Subject, y - Pitch, $"plank, 2{n} , next to E of:"))
                .Append(Text("F1", Position, y - Pitch - LetterDrop, $"\\({letter}\\) above"));
        }
        return c.ToString();
    }

    [Fact]
    public void EntriesReachingFarBeforeALetteredPositionAreReadAcross()
    {
        var read = Read(string.Concat(Enumerable.Range(0, 4).Select(n => LetteredNotice(720 - n * 7 * Pitch, n + 1))));

        // Each position is read on its row: after its letter, before the deletion under it and before the next notice.
        var position = read.IndexOf("47 21.0N.", System.StringComparison.Ordinal);
        Assert.True(position >= 0, read);
        Assert.True(position < read.IndexOf("plank, 21 , next to E of:", System.StringComparison.Ordinal), read);
        Assert.True(read.IndexOf("47 21.1N.", System.StringComparison.Ordinal) < read.IndexOf("Chart 292", System.StringComparison.Ordinal), read);
        Assert.True(read.IndexOf("(a) above", System.StringComparison.Ordinal) < read.IndexOf("47 21.1N.", System.StringComparison.Ordinal), read);
    }

    /// <summary>A notice whose title runs on past the edge the positions start at, its entries standing where the
    /// entries of the notices over it stand: some with no action before them, some with a position and no letter.</summary>
    private static string NoticeUnderALongTitle(double top)
    {
        var c = new System.Text.StringBuilder(Text("F2", Action, top, "Chart 299 (REG 4827) (Sheet C, Upper Meadow) [ previous update 679/25 ] ETRS89 DATUM"));
        void Row(int k, string action, string subject, string letter, string position)
        {
            var y = top - k * Pitch;
            if (action.Length > 0) c.Append(Text("F1", Action, y, action));
            c.Append(Text("F1", Subject, y, subject));
            if (letter.Length > 0 && position.Length > 0) c.Append(Text("F1", Letter, y - LetterDrop, $"\\({letter}\\)"));
            c.Append(Text("F1", Position, y - LetterDrop, position.Length > 0 ? position : $"\\({letter}\\) above"));
        }
        Row(1, "Insert", "plank, 15 , and carry 2m railing on to the corner", "", "47 29.0N., 18 57.5E.");
        Row(2, "", "plank, 18 , closed in by 2m railing", "a", "47 29.1N., 18 57.5E.");
        Row(3, "Delete", "plank, 21 , next to W of:", "a", "");
        Row(4, "Insert", "plank, 19 , and carry 2m railing on to the corner", "b", "47 29.2N., 18 57.5E.");
        Row(5, "Delete", "plank, 29 , next to W of:", "b", "");
        Row(6, "Insert", "plank, 17 , closed in by 2m railing", "", "47 29.3N., 18 57.5E.");
        return c.ToString();
    }

    [Fact]
    public void ASheetGoesOnUnderATitleAcrossThePositionsEdge()
    {
        var read = Read(string.Concat(Enumerable.Range(0, 3).Select(n => LetteredNotice(720 - n * 7 * Pitch, n + 1))) + NoticeUnderALongTitle(720 - 3 * 7 * Pitch));

        // The notice under that title is read across like those over it: each action, its entry, then its position.
        var under = read.IndexOf("Chart 299", System.StringComparison.Ordinal);
        Assert.True(under >= 0, read);
        string[] rows = { "plank, 15", "47 29.0N.", "plank, 18", "47 29.1N.", "Delete", "plank, 21", "(a) above", "Insert", "plank, 19", "47 29.2N.", "Delete", "plank, 29", "(b) above", "Insert", "plank, 17", "47 29.3N." };
        var at = under;
        foreach (var part in rows)
        {
            var next = read.IndexOf(part, at, System.StringComparison.Ordinal);
            Assert.True(next >= at, $"{part}: {read.Substring(under)}");
            at = next + part.Length;
        }
    }

    [Fact]
    public void ASheetWithAChannelBeforeItsLettersIsReadAcross()
    {
        // No title reaches the letters: the page is clear before them from top to bottom, and before the positions.
        var read = Read(string.Concat(Enumerable.Range(0, 4).Select(n => LetteredNotice(720 - n * 7 * Pitch, n + 1, shortTitle: true))));

        var position = read.IndexOf("47 21.0N.", System.StringComparison.Ordinal);
        Assert.True(position >= 0, read);
        Assert.True(position < read.IndexOf("plank, 21 , next to E of:", System.StringComparison.Ordinal), read);
        Assert.True(read.IndexOf("(a) above", System.StringComparison.Ordinal) < read.IndexOf("47 21.1N.", System.StringComparison.Ordinal), read);
        Assert.True(read.IndexOf("47 21.1N.", System.StringComparison.Ordinal) < read.IndexOf("Chart 292", System.StringComparison.Ordinal), read);
    }
    /// <summary>Letter pages drawing <paramref name="contents"/>, one each, with F1 Helvetica and F2 Helvetica-Bold.</summary>
    private static byte[] BuildPages(params string[] contents)
    {
        const int First = 5;
        var kids = string.Join(" ", contents.Select((_, k) => $"{First + 2 * k} 0 R"));
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {contents.Length} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
        };
        for (var k = 0; k < contents.Length; k++)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {First + 2 * k + 1} 0 R /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> >>");
            objects.Add($"<< /Length {contents[k].Length} >>\nstream\n{contents[k]}\nendstream");
        }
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

    /// <summary>A page holding one short notice between the titles of two: an entry reaching far across its side at two
    /// positions, then the next notice's title, its source and its chart, each a line at the margin.</summary>
    private static string ShortNotice()
        => Text("F2", Action, 720, "Plan  2736 (Sheet C, Lower Meadow) [ previous update 1385/31 ]")
           + Text("F1", Action, 720 - Pitch, "Insert") + Text("F1", Subject, 720 - Pitch, "former edge of the grazing field, dotted line, joining:")
           + Text("F1", Position, 720 - Pitch, "47 05.31N., 18 24.82E.") + Text("F1", Position, 720 - 2 * Pitch, "47 03.31N., 18 25.47E.")
           + Text("F2", Action, 720 - 6 * Pitch, "1830 South Farm - Grazing fields. Notices.") + Text("F1", Action, 720 - 7 * Pitch, "Source: Survey 36/518/31")
           + Text("F2", Action, 720 - 9 * Pitch, "Plan  1957 (Sheet E) [ previous update 1862/31 ]");

    [Fact]
    public void AShortBandSetAtTheEdgesOfASheetReadBeforeItIsReadAcross()
    {
        using var doc = new Document(new MemoryStream(BuildPages(Notices(), ShortNotice())));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        var read = string.Join(" ", doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true)
            .Select(e => string.Concat(e.GetMarkedContent(false).Select(i => i.Text)).Trim()).Where(t => t.Length > 0));

        // The short notice's positions are read with its entry, before the title of the notice under it: alone the band
        // shows too little to be a sheet, and was read as two columns - the titles first, the positions after them.
        var second = read.IndexOf("47 03.31N.", System.StringComparison.Ordinal);
        Assert.True(second >= 0, read);
        Assert.True(read.IndexOf("joining:", System.StringComparison.Ordinal) < read.IndexOf("47 05.31N.", System.StringComparison.Ordinal), read);
        Assert.True(second < read.IndexOf("1830 South Farm", System.StringComparison.Ordinal), read);
    }
}

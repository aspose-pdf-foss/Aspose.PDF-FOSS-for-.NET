using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of a drug label's tables: ruled between their rows only, each rule drawn as one stroke per cell,
/// their headings over groups of columns ruled the same way, the text round them set as close as their rows, and a row at
/// a page's foot drawn again at the top of the next page, each page showing its part through the box it clips to.</summary>
public class AutoTagRowRuledTableTests
{
    /// <summary>Letter pages drawing each of <paramref name="contents"/> with F1 Courier (6 pt per character at 10 pt) and F2 its bold.</summary>
    private static byte[] Build(params string[] contents)
    {
        var kids = string.Join(" ", contents.Select((_, i) => $"{4 + 2 * i} 0 R"));
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {contents.Length} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
        };
        for (var i = 0; i < contents.Length; i++)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {5 + 2 * i} 0 R /Resources << /Font << /F1 3 0 R /F2 {4 + 2 * contents.Length} 0 R >> >> >>");
            objects.Add($"<< /Length {contents[i].Length} >>\nstream\n{contents[i]}\nendstream");
        }
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Courier-Bold /Encoding /WinAnsiEncoding >>");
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

    private static string Text(double x, double y, string text, string face = "F1")
        => FormattableString.Invariant($"BT /{face} 10 Tf {x} {y} Td ({text}) Tj ET\n");

    /// <summary>A rule at <paramref name="y"/> drawn as one stroke per cell between the <paramref name="edges"/>.</summary>
    private static string Rule(double y, params double[] edges)
        => string.Concat(Enumerable.Range(0, edges.Length - 1)
            .Select(c => FormattableString.Invariant($"0.5 w {edges[c]} {y} m {edges[c + 1]} {y} l S\n")));

    private static readonly double[] Edges = { 72, 200, 299, 392, 500 };

    /// <summary>Rows of a drug, its dose and two figures, a rule under each and one over the first, from
    /// <paramref name="top"/> down, 20 pt a row.</summary>
    private static string Body(double top, params string[] drugs)
    {
        var s = new System.Text.StringBuilder(Rule(top, Edges));
        for (var r = 0; r < drugs.Length; r++)
        {
            var y = top - 20 * r - 14;
            s.Append(Text(76, y, drugs[r])).Append(Text(204, y, $"{r + 1}0 mg")).Append(Text(330, y, $"1.{r}")).Append(Text(430, y, $"2.{r}"));
            s.Append(Rule(top - 20 * (r + 1), Edges));
        }
        return s.ToString();
    }

    private static Document Tag(byte[] pdf)
    {
        var doc = new Document(new MemoryStream(pdf));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc;
    }

    private static string Text(StructureElement el) => string.Join(" ", el.GetMarkedContent(true).Select(i => i.Text.Trim()).Where(t => t.Length > 0));

    private static List<StructureElement> Elements(Document doc) =>
        doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).ToList();

    private static List<List<string>> Rows(Document doc)
        => Elements(doc).Where(e => e.S.Name == "TR")
            .Select(r => r.ChildElements.OfType<StructureElement>().Where(c => c.S.Name is "TD" or "TH").Select(Text).ToList()).ToList();

    private static string Dump(Document doc) => string.Join(" / ", Rows(doc).Select(r => string.Join(" | ", r)));

    [Fact]
    public void HeadingsOverGroupsOfColumnsAreRowsOfTheTable()
    {
        // Over the rows: a rule cut at the first two columns' edges only, the heading of the two figures' columns under it,
        // then a rule under that heading alone and the two columns' own headings; the table's title stands on the top rule.
        var s = new System.Text.StringBuilder();
        s.Append(Text(72, 654, "Table 1. Drug interactions"));
        s.Append(Rule(650, 72, 200, 299, 500)).Append(Rule(620, 299, 392, 500));
        s.Append(Text(124, 622, "Drug")).Append(Text(238, 622, "Dose")).Append(Text(360, 632, "Ratio of both"));
        s.Append(Text(334, 606, "Mean")).Append(Text(437, 606, "AUC"));
        s.Append(Body(600, "Alpha", "Beta", "Gamma"));
        using var doc = Tag(Build(s.ToString()));
        var rows = Rows(doc);
        Assert.True(rows.Count == 5, Dump(doc));
        Assert.Equal(new[] { "Drug", "Dose", "Ratio of both" }, rows[0]);
        Assert.Equal(new[] { "Mean", "AUC" }, rows[1]);
        Assert.Equal(new[] { "Alpha", "10 mg", "1.0", "2.0" }, rows[2]);
        Assert.DoesNotContain(rows.SelectMany(r => r), t => t.Contains("Table 1"));
    }

    /// <summary>A table ruled between its rows by whole rules from 72 to 500: its head, set in <paramref name="head"/>, and three rows, each a label and two
    /// lines of description, the third column empty; <paramref name="bar"/> is drawn left of every line.</summary>
    private static string WholeRuled(string bar = "", string head = "F2", bool wrapped = false)
    {
        // (wrapped: the first heading is two lines, "Parameter" over "name", the top rule a line higher)
        var s = new System.Text.StringBuilder(Text(72, wrapped ? 728 : 716, "Table 4. Parameters of the data source"));
        s.Append(Rule(wrapped ? 722 : 710, 72, 500)).Append(wrapped ? Text(72, 710, "Parameter", head) : "").Append(bar.Length > 0 ? Text(60, 698, bar) : "").Append(Text(72, 698, wrapped ? "name" : "Parameter", head)).Append(Text(180, 698, "Description", head)).Append(Text(380, 698, "Value", head));
        s.Append(Rule(694, 72, 500));
        var labels = new[] { "Database name", "User name", "Password" };
        for (var r = 0; r < labels.Length; r++)
        {
            var y = 682 - 40 * r;
            s.Append(bar.Length > 0 ? Text(60, y, bar) + Text(60, y - 12, bar) : "");
            s.Append(Text(72, y, labels[r])).Append(Text(180, y, $"The value {r + 1} you created to")).Append(Text(180, y - 12, "store the data in."));
            s.Append(Rule(y - 24, 72, 500));
        }
        return s.ToString();
    }

    [Fact]
    public void ATableRuledBetweenItsRowsByWholeRulesTakesItsColumnsFromItsHead()
    {
        // Nothing is drawn down the table and no rule is cut: the columns start where the head's headings do.
        using var doc = Tag(Build(WholeRuled()));
        var rows = Rows(doc);
        Assert.True(rows.Count == 4, Dump(doc));
        Assert.Equal(new[] { "Parameter", "Description", "Value" }, rows[0]);
        Assert.Equal("Database name", rows[1][0]);
        Assert.Equal("The value 1 you created to store the data in.", rows[1][1]);
        Assert.Equal("Password", rows[3][0]);
        Assert.DoesNotContain(rows.SelectMany(r => r), t => t.Contains("Table 4"));
    }

    [Fact]
    public void AHeadingWrappedOverTwoLinesIsOneHeadOfTheTable()
    {
        using var doc = Tag(Build(WholeRuled(wrapped: true)));
        var rows = Rows(doc);
        Assert.True(rows.Count == 4, Dump(doc));
        Assert.Equal(new[] { "Parameter name", "Description", "Value" }, rows[0]);
        Assert.Equal("Database name", rows[1][0]);
    }

    [Fact]
    public void ALineOfTheRowsOwnFaceUnderAWholeRuleIsNoHeadOfATable()
    {
        // The line between the top two rules set as the rows are - a row of a table ruled under every row, whose columns
        // are not where that row's cells start: no head to take columns from.
        using var doc = Tag(Build(WholeRuled(head: "F1")));
        Assert.DoesNotContain(Rows(doc), r => r.SequenceEqual(new[] { "Parameter", "Description", "Value" }));
    }

    [Fact]
    public void RevisionBarsDownTheMarginAreNoTextOfTheLinesTheyStandBeside()
    {
        // A bar left of the table's head and of every line of its rows: the lines changed since the last edition.
        using var doc = Tag(Build(WholeRuled("|")));
        var rows = Rows(doc);
        Assert.True(rows.Count == 4, Dump(doc));
        Assert.Equal(new[] { "Parameter", "Description", "Value" }, rows[0]);
        Assert.Equal("Database name", rows[1][0]);
        Assert.DoesNotContain("|", Text(doc.TaggedContent.StructTreeRootElement));
    }

    [Fact]
    public void RevisionBarsInTheGutterBeforeASecondColumnAreNoTextEither()
    {
        // Two columns of four lines; bars stand left of the first column's lines and, in the gutter, left of the second's.
        var s = new System.Text.StringBuilder();
        for (var r = 0; r < 4; r++)
        {
            var y = 700 - 14 * r;
            s.Append(Text(60, y, "|")).Append(Text(72, y, $"The first column's line {r + 1} goes on"));
            s.Append(Text(308, y, "|")).Append(Text(320, y, $"while the second's line {r + 1} does"));
        }
        // (a line under the columns runs on across the gutter, below the bars)
        s.Append(Text(72, 600, "A closing line under both columns runs on across the gutter between them."));
        using var doc = Tag(Build(s.ToString()));
        var text = Text(doc.TaggedContent.StructTreeRootElement);
        Assert.Contains("The first column's line 1", text);
        Assert.Contains("while the second's line 4", text);
        Assert.DoesNotContain("|", text);
    }

    [Fact]
    public void ARuleUnderAHeadingOverTheTableIsNoHeadRow()
    {
        // A section's heading ruled under it the table's whole width, one stroke cut nowhere, and a line of its text.
        var s = new System.Text.StringBuilder();
        s.Append(Text(72, 654, "Where to file")).Append(Rule(650, 72, 500)).Append(Text(72, 630, "Mail your return to the address in the table."));
        s.Append(Body(600, "Alpha", "Beta", "Gamma"));
        using var doc = Tag(Build(s.ToString()));
        var rows = Rows(doc);
        Assert.True(rows.Count == 3, Dump(doc));
        Assert.DoesNotContain(rows.SelectMany(r => r), t => t.Contains("Mail"));
    }

    [Fact]
    public void ASentenceRunningOnOverTheColumnEdgesIsNoHeadRow()
    {
        // The sentence before the table, shown in pieces that each end short of a column's edge, a word's space between them.
        var s = new System.Text.StringBuilder();
        s.Append(Text(72, 608, "Values shown here are")).Append(Text(201, 608, "means of the two"))
            .Append(Text(300, 608, "study arms with")).Append(Text(393, 608, "ninety percent"));
        s.Append(Body(600, "Alpha", "Beta", "Gamma"));
        using var doc = Tag(Build(s.ToString()));
        var rows = Rows(doc);
        Assert.True(rows.Count == 3, Dump(doc));
        Assert.DoesNotContain(rows.SelectMany(r => r), t => t.Contains("Values") || t.Contains("ninety"));
    }

    [Fact]
    public void AHeadingABlankLineUnderTheTableIsNoLastRow()
    {
        // The next section's heading, a blank line under the last rule: further off than the lines of a row stand.
        var s = new System.Text.StringBuilder(Body(600, "Alpha", "Beta", "Gamma"));
        s.Append(Text(72, 514, "Metabolism"));
        using var doc = Tag(Build(s.ToString()));
        var rows = Rows(doc);
        Assert.True(rows.Count == 3, Dump(doc));
        Assert.DoesNotContain(rows.SelectMany(r => r), t => t.Contains("Metabolism"));
    }

    [Fact]
    public void ARowsLineShownAtAFootAndAgainOverleafIsSaidOnce()
    {
        // Both pages show their content through one box. The last row of the first page starts at its foot, the box cutting
        // through its first line; the next page draws the row again from its top, the box cutting through that line there.
        const string clip = "q 28 36 556 728 re W n\n";
        var first = new System.Text.StringBuilder(clip);
        first.Append(Body(86, "Alpha", "Beta"));
        first.Append(Text(76, 32, "Gamma")).Append(Text(204, 32, "400 mg a day")).Append(Rule(6, Edges)).Append("Q\n");
        var second = new System.Text.StringBuilder(clip);
        second.Append(Rule(772, Edges));
        second.Append(Text(76, 758, "Gamma")).Append(Text(204, 758, "400 mg a day")).Append(Text(204, 746, "for a week"));
        second.Append(Text(330, 758, "1.5")).Append(Text(430, 758, "2.5"));
        second.Append(Body(740, "Delta", "Epsilon")).Append("Q\n");
        using var doc = Tag(Build(first.ToString(), second.ToString()));
        var said = Elements(doc).Where(e => e.S.Name is "TD" or "TH" or "P").Select(Text).Where(t => t.Contains("400 mg")).ToList();
        Assert.True(said.Count == 1, string.Join(" || ", said) + " :: " + Dump(doc));
        Assert.Contains("for a week", said[0]);
        Assert.DoesNotContain(Rows(doc), r => r.All(t => t.Length == 0));
    }

    /// <summary>Words written each for itself, the space between them a move of a third of the size, as a typesetter writes a line.</summary>
    private static string Words(double x, double y, string text, string face = "F1")
        => FormattableString.Invariant($"BT /{face} 10 Tf {x} {y} Td [") + string.Join("-333", text.Split(' ').Select(w => $"({w})")) + "]TJ ET\n";

    [Fact]
    public void HeadingsOfSeveralWordsWrittenWordByWordAreAHeadingEach()
    {
        // The head's headings are two words and more, one wrapped over two lines; each word is a piece of its own, a
        // word's space from the next - no headings standing too near one another.
        var s = new System.Text.StringBuilder(Words(72, 728, "Table 5. Requirements of the database"));
        s.Append(Rule(722, 72, 500)).Append(Words(200, 710, "Sample code variable to", "F2"));
        s.Append(Words(72, 698, "Worksheet parameter", "F2")).Append(Words(200, 698, "replace", "F2")).Append(Words(360, 698, "Description", "F2"));
        s.Append(Rule(694, 72, 500));
        var labels = new[] { "Database name", "Database drive", "Database node" };
        for (var r = 0; r < labels.Length; r++)
        {
            var y = 682 - 40 * r;
            s.Append(Words(72, y, labels[r])).Append(Words(200, y, $"@NAME{r + 1}@")).Append(Words(360, y, $"The value {r + 1} you")).Append(Words(360, y - 12, "created."));
            s.Append(Rule(y - 24, 72, 500));
        }
        using var doc = Tag(Build(s.ToString()));
        var rows = Rows(doc);
        Assert.True(rows.Count == 4, Dump(doc));
        Assert.Equal(3, rows[0].Count);
        Assert.StartsWith("Worksheet", rows[0][0]);
        Assert.Contains("replace", rows[0][1]);
        Assert.Equal("@NAME2@", rows[2][1]);
        Assert.DoesNotContain(rows.SelectMany(r => r), t => t.Contains("Table 5"));
    }
}

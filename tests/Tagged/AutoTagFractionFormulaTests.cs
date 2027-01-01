using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagging of formulas set round fractions on a page whose prose is drawn, no text: two formulas one under
/// the other, each a fraction, a factor with a fraction for its exponent and a fraction in brackets raised to one. Their
/// pieces stand at many heights and starts - bars over denominators that stand in a column, exponents' parts in a row -
/// as the cells and rules of a table do; each formula is one Formula holding all of its pieces, and no table.</summary>
public class AutoTagFractionFormulaTests
{
    /// <summary>A page drawing <paramref name="content"/> with F1 Courier (6 pt per character at 10 pt).</summary>
    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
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

    private static string Show(double size, double x, double y, string text)
        => FormattableString.Invariant($"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n");

    private static string Bar(double width, double from, double to, double y) => FormattableString.Invariant($"{width} w {from} {y} m {to} {y} l S\n");

    /// <summary>A sign filled as bars: an equals sign's two, a minus sign's one.</summary>
    private static string Sign(double x, double y, double width, int bars)
        => string.Concat(Enumerable.Range(0, bars).Select(k => FormattableString.Invariant($"{x} {y + 2.3 * k} {width} 0.6 re f\n")));

    /// <summary>A fraction = a number times V(0) to minus a fraction, times a fraction in brackets to a fraction, its
    /// first line's baseline at <paramref name="y"/>: the pieces as a report's equation editor sets them, each a show of its
    /// own, the bars stroked and the signs filled.</summary>
    private static string Formula(double y, string numerator, string number, string over, string under, string last)
    {
        var s = new System.Text.StringBuilder();
        // (the exponents' numerators, the fractions' numerators and the exponents' denominators, in the order they are drawn)
        s.Append(Show(7, 341.3, y + 5.8, over)).Append(Show(7, 383.1, y + 5.8, last[..1]));
        s.Append(Show(12, 243, y, numerator)).Append(Show(7, 257.6, y - 3, "b")).Append(Show(7, 339.9, y - 3.9, under)).Append(Show(12, 358, y, "gD")).Append(Show(7, 383.1, y - 3.9, last[1..]));
        s.Append(Show(7, 252.5, y - 11.6, "2")).Append(Show(7, 367.6, y - 11.6, "2"));
        s.Append(Show(12, 276, y - 7.6, number)).Append(Show(12, 322, y - 7.6, "V")).Append(Show(7, 329.6, y - 10.8, "0"));
        s.Append(Show(12, 350, y - 7.6, "\\(")).Append(Show(12, 374.5, y - 7.6, "\\)"));
        s.Append(Show(12, 243.1, y - 17, "V")).Append(Show(7, 250.5, y - 20.1, "0")).Append(Show(12, 358.4, y - 17, "V")).Append(Show(7, 365.6, y - 20.1, "0"));
        s.Append(Bar(0.6, 241.7, 263, y - 4.6)).Append(Bar(0.36, 339.6, 348.5, y + 3.2)).Append(Bar(0.6, 357, 373.5, y - 4.6)).Append(Bar(0.36, 383, 387.5, y + 3.3));
        s.Append(Sign(335, y + 3.1, 3.6, 1)).Append(Sign(266, y - 5.9, 6.3, 2));
        return s.ToString();
    }

    private static List<StructureElement> Tagged(string content)
    {
        var doc = new Document(new MemoryStream(Build(content)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true).ToList();
    }

    private static string Said(StructureElement e) => string.Concat(e.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Text).Select(i => i.Text.Trim()));

    [Fact]
    public void FormulasOfFractionsOneUnderAnotherAreAFormulaEachAndNoTable()
    {
        var elements = Tagged(Formula(183.8, "gh", "0.0076", "1", "12", "13") + Formula(137, "gL", "0.331", "7", "15", "45"));
        var dump = string.Join(" / ", elements.Where(e => e.S.Name is "P" or "Formula" or "Table" or "TD" or "TH").Select(e => e.S.Name + ":" + Said(e)));
        Assert.DoesNotContain(elements, e => e.S.Name is "Table" or "P");
        var formulas = elements.Where(e => e.S.Name == "Formula").ToList();
        Assert.True(formulas.Count == 2, dump);
        // Each holds its own pieces, all of them: 21 characters and 23, whatever order its items are read in.
        Assert.Equal(new[] { Sorted("gh" + "b" + "0.0076" + "V0" + "1" + "12" + "()" + "gD" + "1" + "3" + "V02" + "V02"), Sorted("gL" + "b" + "0.331" + "V0" + "7" + "15" + "()" + "gD" + "4" + "5" + "V02" + "V02") },
            formulas.Select(f => Sorted(Said(f))).ToArray());
    }

    /// <summary>A fraction whose numerator starts with a letter drawn as a shape has text over less of its bar than a
    /// fraction's fills: standing in the line of the fraction beside it, it is that formula's all the same - one Formula
    /// with the term before them, the word between them and both denominators, and no table of them.</summary>
    [Fact]
    public void AFractionWhoseTextFillsLittleOfItsBarIsItsNeighboursFormulas()
    {
        var s = new System.Text.StringBuilder();
        // h(z) = [pi]h(b)^2 / L(m) cth 2[pi]H(1) / L(m): each pi a filled shape, the equals sign two filled strokes.
        s.Append(Show(7, 291.4, 732.3, "2")).Append(Show(7, 338.5, 723.7, "1")).Append(Show(12, 315.7, 727, "2"));
        s.Append(Show(7, 290, 723.8, "b")).Append(Show(12, 284.9, 727, "h")).Append(Show(12, 329.8, 727, "H"));
        s.Append(Show(12, 254.4, 719.4, "h")).Append(Show(7, 260, 716.1, "z")).Append(Show(12, 298.4, 719.4, "cth"));
        s.Append(Show(12, 280.7, 710, "L")).Append(Show(7, 286.8, 706.8, "m")).Append(Show(12, 323.2, 710, "L")).Append(Show(7, 329.3, 706.8, "m"));
        s.Append(Bar(0.6, 276.6, 296, 722.2)).Append(Bar(0.6, 315, 343.2, 722.2));
        s.Append("278 727 5.5 5 re f\n322.4 727 5.5 5 re f\n").Append(Sign(266, 720.9, 6.3, 2));
        var elements = Tagged(s.ToString());
        var dump = string.Join(" / ", elements.Where(e => e.S.Name is "P" or "Formula" or "Table" or "TD" or "TH").Select(e => e.S.Name + ":" + Said(e)));
        Assert.True(elements.Count(e => e.S.Name == "Formula") == 1 && !elements.Any(e => e.S.Name is "Table" or "P"), dump);
        Assert.Equal(Sorted("hz" + "hb2" + "Lm" + "cth" + "2H1" + "Lm"), Sorted(Said(elements.Single(e => e.S.Name == "Formula"))));
    }

    /// <summary>A line of words at <paramref name="y"/>, each a show of its own (Courier: 0.6 of its size a character):
    /// the words of <paramref name="underlined"/> ruled under their baseline, those of <paramref name="struck"/> through
    /// their letters - as a revised text marks what is new and what is repealed.</summary>
    private static string Revised(double x, double y, string text, (int From, int To)? underlined = null, (int From, int To)? struck = null)
    {
        const double size = 9, advance = 0.6 * size, under = -2.1, through = 1.8;
        var s = new System.Text.StringBuilder();
        var at = x;
        var words = text.Split(' ');
        double Start(int k) => x + advance * (words.Take(k).Sum(w => w.Length) + k);
        // (the underline is one rule under its words, the strike-out a rule through each)
        if (underlined is var (first, last)) s.Append(Bar(0.2, Start(first), Start(last) + advance * words[last].Length, y + under));
        foreach (var (word, k) in words.Select((w, k) => (w, k)))
        {
            s.Append(Show(size, at, y, word.Replace("(", "\\(").Replace(")", "\\)")));
            if (struck is var (from, to) && k >= from && k <= to) s.Append(Bar(0.2, at, at + advance * word.Length, y + through));
            at += advance * (word.Length + 1);
        }
        return s.ToString();
    }

    /// <summary>Revised prose - the new dates underlined, the old ones struck out, one line under another - has rules with
    /// text over them and under them and text level with them, as a formula of fractions has: it stays prose.</summary>
    [Fact]
    public void StruckOutAndUnderlinedProseIsNoFormula()
    {
        var s = new System.Text.StringBuilder();
        // (a narrow column, as the revised text is set in: its lines are no wider than a formula's may be)
        s.Append(Revised(72, 330, "is 20, and there is no possession limit."));
        s.Append(Revised(96, 320, "(ii) Dark geese: Nov 3, 2012 - Feb 3,", underlined: (3, 8)));
        s.Append(Revised(72, 310, "2013 [Nov 5, 2011 - Feb 5, 2012]. The bag is", underlined: (0, 0), struck: (1, 7)));
        s.Append(Revised(72, 300, "five dark geese and not more than one white."));
        var elements = Tagged(s.ToString());
        var dump = string.Join(" / ", elements.Where(e => e.S.Name is "P" or "Formula" or "Table" or "LBody").Select(e => e.S.Name + ":" + Said(e)));
        Assert.True(!elements.Any(e => e.S.Name is "Formula" or "Table"), dump);
    }

    private static string Sorted(string text) => new(text.Where(c => !char.IsWhiteSpace(c)).OrderBy(c => c).ToArray());

    /// <summary>A rule between a table's head and its first row has text over it and under it as a fraction's bar has,
    /// and none level with it: the table stays a table.</summary>
    [Fact]
    public void ARuleUnderATablesHeadIsNoFractionsBar()
    {
        var s = new System.Text.StringBuilder();
        s.Append(Show(10, 72, 700, "The three stations and what each measured are set out in the table below this line."));
        s.Append(Show(10, 200, 660, "Site")).Append(Show(10, 260, 660, "Depth")).Append(Show(10, 330, 660, "Flow"));
        s.Append(Bar(0.6, 196, 362, 656));
        foreach (var (row, k) in new[] { "North 12.5 0.31", "South 14.0 0.28", "Ridge 9.75 0.45" }.Select((r, k) => (r.Split(' '), k)))
            s.Append(Show(10, 200, 644 - 14 * k, row[0])).Append(Show(10, 260, 644 - 14 * k, row[1])).Append(Show(10, 330, 644 - 14 * k, row[2]));
        s.Append(Show(10, 72, 580, "The depths are in metres and the flows in cubic metres a second, as measured in May."));
        var elements = Tagged(s.ToString());
        Assert.DoesNotContain(elements, e => e.S.Name == "Formula");
        Assert.Contains(elements, e => e.S.Name == "Table");
    }
}

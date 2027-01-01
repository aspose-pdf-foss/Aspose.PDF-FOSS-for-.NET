using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.LogicalStructure;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>Auto-tagged text whose words the character spacing parts: a line set letter by letter, the spacing taken
/// back by a kern after each letter and left standing where a word ends.</summary>
public class AutoTagSpacedStringsTests
{
    private const double Size = 10;
    // The character spacing of the line set so, in ems; Courier's glyphs advance 0.6 em.
    private const double Spacing = 0.4;

    // The font's map: code 8 is a ligature, read as its two letters.
    private const string Map = "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /T def /CMapType 2 def"
        + " 1 begincodespacerange <00> <FF> endcodespacerange 1 beginbfchar <08> <00540068> endbfchar endcmap"
        + " CMapName currentdict /CMap defineresource pop end end";

    private static byte[] Build(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding /ToUnicode 6 0 R >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            $"<< /Length {Map.Length} >>\nstream\n{Map}\nendstream",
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

    private static string Text(double x, double y, string text)
        => FormattableString.Invariant($"BT /F1 {Size} Tf {x} {y} Td ({text}) Tj ET\n");

    /// <summary>The words as a journal's line is set: a font of size one under a text matrix scaling it, every letter a
    /// string with a kern after it taking the spacing back - but the last letter of a word and the first of the next,
    /// which are one string: the spacing between those two is the word's gap. No space is shown.</summary>
    private static string Spaced(double x, double y, string words)
    {
        var array = new StringBuilder();
        var back = FormattableString.Invariant($"{Spacing * 1000:0.#}");
        var letters = words.Replace(" ", string.Empty);
        var ends = new HashSet<int>();
        var at = 0;
        foreach (var word in words.Split(' ')) ends.Add((at += word.Length) - 1);
        for (var i = 0; i < letters.Length; i++)
        {
            // (a word's last letter opens the string its next word's first letter closes)
            if (ends.Contains(i) && i + 1 < letters.Length) array.Append('(').Append(letters[i]).Append(letters[++i]).Append(')');
            else array.Append('(').Append(letters[i]).Append(')');
            if (i + 1 < letters.Length) array.Append(back);
        }
        return FormattableString.Invariant($"BT /F1 1 Tf {Size} 0 0 {Size} {x} {y} Tm {Spacing} Tc [{array}] TJ 0 Tc ET\n");
    }

    private static List<string> Paragraphs(string content)
    {
        using var doc = new Document(new MemoryStream(Build(content)));
        doc.Convert(new PdfFormatConversionOptions(new MemoryStream(), PdfFormat.PDF_UA_1, ConvertErrorAction.None)
        {
            AutoTaggingSettings = new AutoTaggingSettings { EnableAutoTagging = true },
        });
        return doc.TaggedContent.StructTreeRootElement.FindElements<StructureElement>(true)
            .Where(e => e is ParagraphElement or HeaderElement)
            .Select(p => string.Concat(p.GetMarkedContent(true).Where(i => i.Kind == MarkedContentKind.Text).Select(i => i.Text)).Trim()).ToList();
    }

    [Fact]
    public void WordsPartedByTheSpacingLeftInsideAStringAreReadApart()
    {
        // The second line shows no space: its words stand apart by the spacing left between two letters of one string.
        var text = Paragraphs(Text(72, 700, "all of the barges were looked at again within the year, though it could")
            + Spaced(72, 688, "not be repaired entirely in these harbours, even")
            + Text(72, 676, "where the second reading was set beside the first."));
        Assert.Contains(text, p => p.Contains("though it could not be repaired entirely in these harbours, even where the second", StringComparison.Ordinal));
    }

    [Fact]
    public void AWordOpeningWithALigatureStandsApartFromTheFullStopBeforeIt()
    {
        // Two lines set so, each with a sentence ending in it: the full stop a string of its own before the ligature that
        // opens the next word - one code read as two letters - and the full stop and the ligature one string.
        static string Line(double y, string array)
            => FormattableString.Invariant($"BT /F1 1 Tf {Size} 0 0 {Size} 72 {y} Tm {Spacing} Tc [{array}] TJ 0 Tc ET\n");
        var text = Paragraphs(Text(72, 700, "all of the barges were looked at again within the year, though it could")
            + Line(688, "(n)400(o)400(tb)400(es)400(a)400(i)400(d)400(.)-1.3(\\010)400(e)400(r)400(ei)400(s)")
            + Line(676, "(n)400(o)400(n)400(ei)400(n)400(.\\010)400(ed)400(a)400(ya)400(f)400(t)400(e)400(r)")
            + Text(72, 664, "the second reading was set beside the first."));
        Assert.Contains(text, p => p.Contains("it could not be said. There is none in. The day after the second", StringComparison.Ordinal));
    }

    [Fact]
    public void AHeadingSpacedOutLetterByLetterStaysOneWord()
    {
        // The spacing stands after every letter - nothing takes it back - in one string and in a string of two parts.
        var spaced = FormattableString.Invariant($"BT /F1 1 Tf 14 0 0 14 72 730 Tm {Spacing} Tc (SUMMARY) Tj 0 Tc ET\n")
            + FormattableString.Invariant($"BT /F1 1 Tf 14 0 0 14 72 640 Tm {Spacing} Tc [(RES) -20 (ULTS)] TJ 0 Tc ET\n");
        var text = Paragraphs(spaced + Text(72, 700, "all of the barges were looked at again within the year, and the second")
            + Text(72, 688, "reading of each was set beside the first; none was left out.")
            + Text(72, 610, "No reading was changed by more than one step in the year, and the")
            + Text(72, 598, "count of the barges stood as it had been at the first reading."));
        Assert.Contains("SUMMARY", text);
        Assert.Contains("RESULTS", text);
    }

    [Fact]
    public void ALeadersDotsSpacedOutToItsPageStayDots()
    {
        // A contents line: its title, then its dots spaced out by the character spacing in one string, a kern taking the
        // spacing back before each figure of the page. The dots are a leader, read as they are shown - no words.
        var entry = Text(72, 700, "Planning the survey of the lower lake")
            + FormattableString.Invariant($"BT /F1 1 Tf {Size} 0 0 {Size} 300 700 Tm 0.8 Tc [(........) 500 (2) 800 (1)] TJ 0 Tc ET\n");
        var text = Paragraphs(entry + Text(72, 670, "all of the barges were looked at again within the year, and the second")
            + Text(72, 658, "reading of each was set beside the first; none was left out."));
        Assert.Contains(text, p => p.Contains("........", StringComparison.Ordinal));
        Assert.DoesNotContain(text, p => p.Contains(". .", StringComparison.Ordinal));
    }
}

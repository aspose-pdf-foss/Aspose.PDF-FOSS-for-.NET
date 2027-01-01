using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>A line of text painted out and another set in its place a little off its baseline: the page's text
/// holds both, each as a line of its own - the covered one is still text of the page - where the two came out woven
/// into one row, word by word. Text beside text on a row, and a mark raised off the baseline, stay in their row.</summary>
public class TextDrawnOverTextTests
{
    private const string Covered = "MAIN STORE 482 GRANITE MILL HOUSE NORTH GRANITE STREET";
    private const string Visible = "MAIN STORE 482 GRANITE MILL HOUSE LAKETON";

    private static string PageText(string content)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        };
        var body = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(body.Length);
            body.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = body.Length;
        body.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets) body.Append(offset.ToString("D10")).Append(" 00000 n \n");
        body.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF\n");
        using var document = new Document(new MemoryStream(Encoding.ASCII.GetBytes(body.ToString())));
        var absorber = new TextAbsorber();
        document.Pages.Accept(absorber);
        return absorber.Text;
    }

    [Fact]
    public void ALinePaintedOutAndTheLineSetInItsPlaceAreTwoLines()
    {
        // The operators of a printed invoice: the page drawn at 0.18 under a flipped frame, each
        // line a text object of its own placed by Td and not in reading order, then - back in a frame of points - a
        // white box over one line and the line that replaces it, smaller and a little higher.
        string Line(double x, double y, string shown) => $"BT {x} {y} Td ({shown}) Tj ET\n";
        var text = PageText(
            "0.18 0 0 0.18 0 0 cm q q 1 0 0 -1 0 4677 cm 0 g /F1 47.22 Tf 100 Tz q 1 0 0 -1 0 4677 cm\n"
            + Line(1091, 3836.42, "QA37") + Line(1091, 3751.42, "KDLTM54") + Line(2599, 3751.42, "14/03/2031")
            + Line(1050, 3517.42, "NORTHBANK LTD") + Line(632, 3434.42, Covered) + Line(1118, 3274.42, "Transfer")
            + Line(2650, 3349.42, "QAD0051726") + Line(733, 1493.42, "10%") + Line(2965.94, 1584.42, "4,275.36")
            + Line(2361.99, 1584.42, "241,873,506") + Line(533, 2807.42, "14/03/2031") + Line(1153, 2807.42, "Service fee")
            + "Q Q Q 5.5555553 0 0 5.5555553 0 0 cm 1 g 115.2 615.2 479.52 13.68 re f 0 g /F1 7.2 Tf\n"
            + "BT 1 0 0 1 113.04 619.52 Tm (" + Visible + ") Tj ET");
        var lines = text.Split('\n').Select(line => line.Trim()).ToArray();
        Assert.Contains(Covered, lines);
        Assert.Contains(Visible, lines);
    }

    /// <summary>A value written over the blank of a line to fill in - an answer over a rule of underscores, a little
    /// off the line's baseline - covers a small part of that line and is part of it.</summary>
    [Fact]
    public void AValueWrittenOverTheBlankOfALineStaysOnItsRow()
    {
        // The same frames as the invoice's: the form's lines at 0.18, out of reading order, and the value set later
        // in a frame of points, over the rule of underscores and a point and a half above the line's baseline.
        string Line(double x, double y, string shown) => $"BT {x} {y} Td ({shown}) Tj ET\n";
        var text = PageText(
            "0.18 0 0 0.18 0 0 cm q q 1 0 0 -1 0 4677 cm 0 g /F1 47.22 Tf 100 Tz q 1 0 0 -1 0 4677 cm\n"
            + Line(1091, 3836.42, "Rules of the rowing club") + Line(2599, 3751.42, "14/03/2031")
            + Line(400, 2816.33, "The name of the rowing club is ____________________________________________ .")
            + Line(1118, 3274.42, "Name of the club") + Line(733, 600, "Signed by the club's chair") + Line(533, 2500, "The purpose of the rowing club")
            + "Q Q Q 5.5555553 0 0 5.5555553 0 0 cm 0 g /F1 8.5 Tf\n"
            + "BT 1 0 0 1 260 508.44 Tm (ABC Company) Tj ET");
        var lines = text.Split('\n');
        Assert.True(lines.Any(line => line.Contains("The name of the rowing club is") && line.Contains("ABC Company")), string.Join("|", lines.Select(line => line.TrimEnd())));
    }

    [Fact]
    public void TextBesideTextOnARowStaysOnItsRow()
    {
        var text = PageText(
            "BT /F1 10 Tf 1 0 0 1 100 700 Tm (Left column) Tj ET\n"
            + "BT /F1 10 Tf 1 0 0 1 300 701.5 Tm (Right column) Tj ET");
        Assert.Contains(text.Split('\n'), line => line.Contains("Left column") && line.Contains("Right column"));
    }
}

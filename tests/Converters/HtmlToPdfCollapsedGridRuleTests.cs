using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A collapsed grid of cells the sheet borders: two rows share the one rule between them, and a cell's
/// fill runs up to the rules round it.</summary>
public class HtmlToPdfCollapsedGridRuleTests
{
    private const double RulePt = 0.75;
    private const double Tolerance = 0.02;
    private const double Seam = 0.05;
    private const int Rows = 3;
    private const int Columns = 2;
    private const string Number = @"(-?\d+(?:\.\d+)?)";

    private static string Content()
    {
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(
            "<!DOCTYPE html><html><head><style>table { border-collapse: collapse } th, td { border: 1px solid #999 } th { background: #dddddd }</style></head>"
            + "<body><p>before</p><table><tr><th>Head</th><th>Second</th></tr><tr><td>one</td><td>two</td></tr><tr><td>three</td><td>four</td></tr></table></body></html>")),
            new HtmlLoadOptions());
        using var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        using var reopened = new Document(saved);
        var page = reopened.Pages[1];
        var text = new StringBuilder();
        var contents = page.Reader.Resolve(page.Dict.Get("Contents"));
        if (contents is Core.PdfStream one) text.Append(Compat.Latin1.GetString(page.Reader.DecodeStream(one)));
        else if (contents is Core.PdfArray parts)
            foreach (var part in parts)
                if (page.Reader.ResolveStream(part) is { } stream) text.Append(Compat.Latin1.GetString(page.Reader.DecodeStream(stream))).Append('\n');
        return text.ToString();
    }

    private static void Near(double expected, double actual) => Assert.InRange(actual, expected - Seam, expected + Seam);

    private static double Value(System.Text.RegularExpressions.Group group) => double.Parse(group.Value, CultureInfo.InvariantCulture);

    private static List<(double X0, double Y0, double X1, double Y1)> Strokes(string content) =>
        Regex.Matches(content, Number + " " + Number + " m " + Number + " " + Number + " l S").Cast<System.Text.RegularExpressions.Match>()
            .Select(m => (Value(m.Groups[1]), Value(m.Groups[2]), Value(m.Groups[3]), Value(m.Groups[4]))).ToList();

    [Fact]
    public void RowsShareTheRuleBetweenThem_AndEachColumnRuleIsOne()
    {
        var strokes = Strokes(Content());
        var rowRules = strokes.Where(s => System.Math.Abs(s.Y0 - s.Y1) < Tolerance).Select(s => System.Math.Round(s.Y0, 1)).Distinct().ToList();
        var columnRules = strokes.Where(s => System.Math.Abs(s.X0 - s.X1) < Tolerance).Select(s => System.Math.Round(s.X0, 1)).Distinct().ToList();
        Assert.Equal(Rows + 1, rowRules.Count);
        Assert.Equal(Columns + 1, columnRules.Count);
    }

    [Fact]
    public void ACellsFill_RunsFromTheRuleAtItsLeftToTheRuleAtItsRight_AndBetweenItsRowRules()
    {
        var content = Content();
        var strokes = Strokes(content);
        var columnRules = strokes.Where(s => System.Math.Abs(s.X0 - s.X1) < Tolerance).Select(s => s.X0).Distinct().OrderBy(x => x).ToList();
        var rowRules = strokes.Where(s => System.Math.Abs(s.Y0 - s.Y1) < Tolerance).Select(s => s.Y0).Distinct().OrderByDescending(y => y).ToList();
        var fills = Regex.Matches(content, Number + " " + Number + " " + Number + " " + Number + " re f").Cast<System.Text.RegularExpressions.Match>()
            .Select(m => (X: Value(m.Groups[1]), Y: Value(m.Groups[2]), W: Value(m.Groups[3]), H: Value(m.Groups[4]))).OrderBy(f => f.X).ToList();
        Assert.Equal(Columns, fills.Count);
        for (var c = 0; c < Columns; c++)
        {
            Near(columnRules[c] + RulePt / 2, fills[c].X);
            Near(columnRules[c + 1] - RulePt / 2, fills[c].X + fills[c].W);
            Near(rowRules[0] - RulePt / 2, fills[c].Y + fills[c].H);
            Near(rowRules[1] + RulePt / 2, fills[c].Y);
        }
    }
}

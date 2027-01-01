using System;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Converters;

/// <summary>A page exported as fixed lines: each line a positioned div of spans, the page's drawing an svg beside it.</summary>
public class HtmlToPdfFixedLayoutLineTests
{
    private const double EmPt = 12;   // the container's 1em against the root size

    private const string Sheet =
        ".stl_01 {position: absolute;white-space: nowrap;}"
        + ".stl_02 {height: 30em;width: 48em;margin: 0em;line-height: 0.0em;border-style: none;font-size: 1em;display: block;}"
        + ".stl_03 {position: relative;}"
        + ".stl_04 {position: absolute;left: 0em;top: 0em;}"
        + ".stl_05 {position: relative;width: 48em;}"
        + ".stl_06 {height: 3em;}"
        + ".stl_07 {font-size: 1.5em;font-family: \"Arial\";color: #1A1A1A;}"
        + ".stl_08 {line-height: 1.2em;}"
        + ".stl_09 {line-height: 6em;}"
        + "sup {position: relative;top: -0.4em;vertical-align: baseline;}";

    private static string Line(double leftEm, double topEm, string spans) =>
        FormattableString.Invariant($"<div class=\"stl_01\" style=\"left:{leftEm}em;top: {topEm}em; \">{spans}</div>");

    private static string Page(string picture, string lines) =>
        "<div class=\"stl_02\">" + picture + "<div class=\"stl_view\"><div class=\"stl_05 stl_06\">" + lines + "</div></div></div>";

    private static string Html(string picture, string firstLine) =>
        "<html><head><meta charset=\"utf-8\"><style>" + Sheet + "</style></head><body>"
        + Page(picture, firstLine
            + Line(4, 14, "<span class=\"stl_07 stl_08\">Delta</span>")
            + Line(4, 18, "<span class=\"stl_07 stl_08\">Epsilon</span>"))
        + Page("", Line(4, 3, "<span class=\"stl_07 stl_08\">Zeta</span>"))
        + "</body></html>";

    private static Document Load(string html, string? folder = null)
    {
        var options = folder is null ? new HtmlLoadOptions() : new HtmlLoadOptions(folder + Path.DirectorySeparatorChar);
        using var doc = new Document(new MemoryStream(Encoding.UTF8.GetBytes(html)), options);
        var saved = new MemoryStream();
        doc.Save(saved);
        saved.Position = 0;
        return new Document(saved);
    }

    private static double Baseline(Document doc, string word)
    {
        var absorber = new TextFragmentAbsorber(word);
        doc.Pages[1].Accept(absorber);
        return Assert.Single(absorber.TextFragments!.Cast<TextFragment>()).Position!.YIndent;
    }

    [Fact]
    public void SpansOfOneLineStandOnOneBaseline()
    {
        // the second span's line box is five times the first one's: it sets the line's baseline for both
        using var doc = Load(Html("", Line(4, 3,
            "<span class=\"stl_07 stl_08\">Alpha </span><span class=\"stl_07 stl_09\">Beta</span>")));
        Assert.Equal(Baseline(doc, "Beta"), Baseline(doc, "Alpha"), 2);
    }

    [Fact]
    public void ALineOfOneSpanKeepsItsSeat()
    {
        using var mixed = Load(Html("", Line(4, 3,
            "<span class=\"stl_07 stl_08\">Alpha </span><span class=\"stl_07 stl_09\">Beta</span>")));
        using var plain = Load(Html("", Line(4, 3, "<span class=\"stl_07 stl_08\">Alpha</span>")));
        Assert.Equal(Baseline(plain, "Delta"), Baseline(mixed, "Delta"), 2);
        // the loose span drops the mixed line's baseline by its half-leading: (6em - 1.2em) / 2 of an 18 pt face
        Assert.Equal(Baseline(plain, "Alpha") - (6 - 1.2) / 2 * 1.5 * EmPt, Baseline(mixed, "Alpha"), 1);
    }

    [Fact]
    public void ASuperscriptIsRaisedFromTheLinesBaselineByItsOwnTop()
    {
        using var doc = Load(Html("", Line(4, 3,
            "<span class=\"stl_07 stl_08\">Alpha </span><span class=\"stl_07 stl_09\">Beta</span>"
            + "<sup style=\"top: -0.5em;\"><span class=\"stl_07 stl_08\">Gamma</span></sup>")));
        Assert.Equal(Baseline(doc, "Beta") + 0.5 * EmPt, Baseline(doc, "Gamma"), 2);
    }

    private const string Picture =
        "<div class=\"stl_03\"><object data=\"art.svg\" type=\"image/svg+xml\" class=\"stl_04\" "
        + "style=\"position:absolute; width:48em; height:30em;\"><embed src=\"art.svg\" type=\"image/svg+xml\" /></object></div>";

    private static string Svg(string viewBox) =>
        "<svg xmlns=\"http://www.w3.org/2000/svg\" preserveAspectRatio=\"xMinYMin meet\"" + viewBox + ">"
        + "<g transform=\"matrix(1 0 0 1 0 0)\"><path d=\"M40 40L360 40L360 200L40 200z\" stroke=\"none\" fill=\"#FF0000\" fill-rule=\"evenodd\" /></g></svg>";

    private static string[] DrawnWith(string viewBox)
    {
        var folder = Path.Combine(Path.GetTempPath(), "fixed-line-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "art.svg"), Svg(viewBox));
            using var doc = Load(Html(Picture, Line(4, 3, "<span class=\"stl_07 stl_08\">Alpha</span>")), folder);
            return doc.Pages[1].Contents.Cast<Operator>().Select(o => o.ToString()!.Trim()).ToArray();
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(" viewBox=\"0 0 auto auto\"")]
    [InlineData("")]
    public void ADrawingWithoutAReadableViewBoxIsDrawnInPixelsOfItsBox(string viewBox)
    {
        // the box is 48em x 30em of a 16 px em: a viewBox of that many units maps a unit to a pixel as well
        var stated = DrawnWith(" viewBox=\"0 0 768 480\"");
        var drawn = DrawnWith(viewBox);
        Assert.Contains(stated, o => o == "1 0 0 rg");
        Assert.Contains(drawn, o => o == "1 0 0 rg");
        Assert.Equal(stated.Where(IsPathStep), drawn.Where(IsPathStep));
    }

    private static bool IsPathStep(string op) =>
        op.EndsWith(" m", StringComparison.Ordinal) || op.EndsWith(" l", StringComparison.Ordinal)
        || op.EndsWith(" cm", StringComparison.Ordinal) || op.EndsWith(" re", StringComparison.Ordinal);
}

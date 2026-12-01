using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Core;
using Aspose.Pdf.Devices;
using Aspose.Pdf.IO;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.DocumentModel;

/// <summary>Document.FlattenTransparency restates what a page paints through constant alpha, a blend
/// mode, a soft mask or a transparency group in opaque graphics: the page looks as it did, and no
/// graphics state, image, form or page states transparency any more. It used to do nothing.</summary>
public class FlattenTransparencyTests
{
    // The density the flattened parts are drawn at: the renders are compared pixel on pixel.
    private const int Dpi = 300;
    private const double PageSide = 200;
    private const double PointsPerInch = 72;
    private const int Channels = 4;
    private const int ClearlyDifferent = 40;
    private const double FewPixels = 0.005;
    private const int Near = 6;

    // A black bar and a word, and over them what each case paints through transparency:
    // a box from 30 to 90 across and from 30 to 120 up, so half of it lies on the bar.
    private const string Ground = "0 g 20 90 160 20 re f BT /F1 12 Tf 100 150 Td (Under) Tj ET\n";
    private const string RedBox = "1 0 0 rg 30 30 60 90 re f\n";
    private const string HalfAlpha = "<< /ca 0.5 /CA 0.5 >>";
    private static readonly (double X, double Y) OnPaper = (60, 50);
    private static readonly (double X, double Y) OnBar = (60, 100);
    private static readonly (double X, double Y) BarAlone = (150, 100);

    private static string Stream(string dictEntries, string body) => $"<< {dictEntries} /Length {body.Length} >>\nstream\n{body}\nendstream";

    /// <summary>A file of the given objects; the first is the catalog, the second the page tree.</summary>
    private static Document Pdf(params string[] objects)
    {
        var ms = new MemoryStream();
        void Write(string s) => ms.Write(Encoding.ASCII.GetBytes(s), 0, s.Length);
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Length];
        for (var i = 0; i < objects.Length; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        ms.Position = 0;
        return new Document(ms);
    }

    private const string Catalog = "<< /Type /Catalog /Pages 2 0 R >>";
    private const string Font = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>";

    /// <summary>One page: objects 1 to 5 are the catalog, the page tree, the font, the page and its
    /// content; <paramref name="more"/> are objects 6 and on.</summary>
    private static Document OnePage(string resources, string content, string pageEntries = "", params string[] more)
    {
        var objects = new List<string>
        {
            Catalog,
            "<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            Font,
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> {resources} >> {pageEntries} >>",
            Stream(string.Empty, content),
        };
        objects.AddRange(more);
        return Pdf(objects.ToArray());
    }

    private static Document Case(string name) => name switch
    {
        "alpha" => OnePage($"/ExtGState << /GS {HalfAlpha} >>", Ground + "/GS gs " + RedBox),
        "alpha, state an object" => OnePage("/ExtGState << /GS 6 0 R >>", Ground + "/GS gs " + RedBox, string.Empty, HalfAlpha),
        "multiply" => OnePage("/ExtGState << /GS << /BM /Multiply >> >>", Ground + "/GS gs " + RedBox),
        "page group" => OnePage($"/ExtGState << /GS {HalfAlpha} >>", Ground + "/GS gs " + RedBox, "/Group << /Type /Group /S /Transparency /CS /DeviceRGB >>"),
        "soft-masked image" => OnePage("/XObject << /Im 6 0 R >>", Ground + "q 60 0 0 90 30 30 cm /Im Do Q\n", string.Empty,
            Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /ASCIIHexDecode /SMask 7 0 R", "FF0000>"),
            Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /ASCIIHexDecode", "80>")),
        "group form" => OnePage("/XObject << /Fm 6 0 R >>", Ground + "/Fm Do\n", string.Empty,
            Stream($"/Type /XObject /Subtype /Form /BBox [0 0 200 200] /Group << /S /Transparency >> /Resources << /ExtGState << /In {HalfAlpha} >> >>", "/In gs " + RedBox)),
        "soft mask in the state" => OnePage("/ExtGState << /GS << /SMask << /Type /Mask /S /Luminosity /G 6 0 R >> >> >>", Ground + "/GS gs " + RedBox, string.Empty,
            Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 200] /Group << /S /Transparency /CS /DeviceGray >>", "0.5 g 0 0 200 200 re f\n")),
        _ => throw new ArgumentException(name),
    };

    private static byte[] Shown(Page page) => new SoftwarePageRenderer().RenderPage(page, Dpi).Data;

    private static Document SavedAndReopened(Document doc)
    {
        var saved = new MemoryStream();
        doc.Save(saved);
        return new Document(saved);
    }

    /// <summary>The share of the page's pixels the two renders clearly disagree on.</summary>
    private static double Disagreement(byte[] a, byte[] b)
    {
        Assert.Equal(a.Length, b.Length);
        var differing = 0;
        for (var i = 0; i < a.Length; i += Channels)
            if (Math.Abs(a[i] - b[i]) > ClearlyDifferent || Math.Abs(a[i + 1] - b[i + 1]) > ClearlyDifferent || Math.Abs(a[i + 2] - b[i + 2]) > ClearlyDifferent)
                differing++;
        return differing / (a.Length / (double)Channels);
    }

    /// <summary>The colour shown at a point of an upright page of the tests' size.</summary>
    private static (int R, int G, int B) ColourAt(byte[] shown, (double X, double Y) point)
    {
        var side = (int)(PageSide * Dpi / PointsPerInch);
        var x = (int)(point.X * Dpi / PointsPerInch);
        var y = (int)((PageSide - point.Y) * Dpi / PointsPerInch);
        var i = (y * side + x) * Channels;
        return (shown[i], shown[i + 1], shown[i + 2]);
    }

    private static void AssertNear((int R, int G, int B) expected, (int R, int G, int B) actual)
        => Assert.True(Math.Abs(expected.R - actual.R) <= Near && Math.Abs(expected.G - actual.G) <= Near && Math.Abs(expected.B - actual.B) <= Near,
            $"expected about {expected}, shown {actual}");

    /// <summary>What still states transparency among the resources, down through forms.</summary>
    private static void CollectTransparency(PdfDictionary? resources, PdfReader reader, List<string> found, HashSet<PdfDictionary> visited)
    {
        if (resources is null || !visited.Add(resources)) return;
        if (reader.ResolveDict(resources.Get("ExtGState")) is { } states)
            foreach (var key in states.Keys)
            {
                var state = reader.ResolveDict(states.Get(key))!;
                foreach (var alpha in new[] { "ca", "CA" })
                    if (reader.Resolve(state.Get(alpha)) is PdfReal { Value: < 1 } or PdfInteger { Value: < 1 }) found.Add($"{key} {alpha}");
                if (state.Get("BM") is { } blend && reader.Resolve(blend) is not PdfName { Value: "Normal" }) found.Add($"{key} BM");
                if (state.Get("SMask") is { } mask && reader.Resolve(mask) is not PdfName { Value: "None" }) found.Add($"{key} SMask");
            }
        if (reader.ResolveDict(resources.Get("XObject")) is { } xobjects)
            foreach (var key in xobjects.Keys)
            {
                var dict = reader.ResolveStream(xobjects.Get(key))!.Dict;
                if (dict.ContainsKey("SMask")) found.Add($"{key} SMask");
                if (dict.ContainsKey("Group")) found.Add($"{key} Group");
                CollectTransparency(reader.ResolveDict(dict.Get("Resources")), reader, found, visited);
            }
    }

    private static List<string> TransparencyLeft(Document doc)
    {
        var found = new List<string>();
        foreach (var page in doc.Pages)
        {
            if (page.Dict.ContainsKey("Group")) found.Add($"page {page.Number} Group");
            CollectTransparency(SoftwarePageRenderer.ResolveInheritedPageResources(page.Dict, page.Reader), page.Reader, found,
                new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance));
        }
        return found;
    }

    private static bool HasFlattenedPicture(Page page)
        => page.Reader.ResolveDict(SoftwarePageRenderer.ResolveInheritedPageResources(page.Dict, page.Reader)?.Get("XObject")) is { } xobjects
           && xobjects.Keys.Any(k => k.StartsWith("Flat", StringComparison.Ordinal));

    [Theory]
    [InlineData("alpha")]
    [InlineData("alpha, state an object")]
    [InlineData("multiply")]
    [InlineData("page group")]
    [InlineData("soft-masked image")]
    [InlineData("group form")]
    [InlineData("soft mask in the state")]
    public void ThePageLooksAsItDidAndStatesNoTransparency(string name)
    {
        byte[] before;
        using (var untouched = Case(name)) before = Shown(untouched.Pages[1]);

        using var doc = Case(name);
        Assert.NotEmpty(TransparencyLeft(doc));
        doc.FlattenTransparency();
        using var saved = SavedAndReopened(doc);

        Assert.Empty(TransparencyLeft(saved));
        var after = Shown(saved.Pages[1]);
        Assert.True(Disagreement(before, after) < FewPixels, $"{Disagreement(before, after):P2} of the page changed");
        // The box did show the bar through it, and still does: it is not the bar alone, nor the box alone.
        AssertNear(ColourAt(before, OnBar), ColourAt(after, OnBar));
        AssertNear(ColourAt(before, OnPaper), ColourAt(after, OnPaper));
        if (name != "multiply") Assert.NotEqual(ColourAt(after, BarAlone), ColourAt(after, OnBar));
        Assert.NotEqual((255, 0, 0), ColourAt(after, OnBar));
    }

    /// <summary>A viewer may set the picture a pixel off: what lies under it must be the page without
    /// the transparent paint, not that paint made solid.</summary>
    [Theory]
    [InlineData("alpha")]
    [InlineData("multiply")]
    [InlineData("soft-masked image")]
    [InlineData("group form")]
    [InlineData("soft mask in the state")]
    public void NothingSolidIsLeftUnderThePicture(string name)
    {
        using var doc = Case(name);
        doc.FlattenTransparency();
        using var saved = SavedAndReopened(doc);
        var page = saved.Pages[1];
        var xobjects = page.Reader.ResolveDict(page.Reader.ResolveDict(page.Dict.Get("Resources"))!.Get("XObject"))!;
        var picture = Assert.Single(xobjects.Keys, k => k.StartsWith("Flat", StringComparison.Ordinal));
        xobjects.Remove(picture);
        var shown = Shown(page);
        AssertNear((255, 255, 255), ColourAt(shown, OnPaper));
        AssertNear((0, 0, 0), ColourAt(shown, OnBar));
    }

    [Fact]
    public void TextShownThroughAlphaIsKeptUnseenAndStillRead()
    {
        using var doc = OnePage($"/ExtGState << /GS {HalfAlpha} >>", Ground + "/GS gs BT /F1 40 Tf 20 40 Td (Mark) Tj ET\n");
        doc.FlattenTransparency();
        using var saved = SavedAndReopened(doc);
        var page = saved.Pages[1];
        var text = new TextAbsorber();
        page.Accept(text);
        Assert.Contains("Mark", text.Text);
        Assert.Contains("Under", text.Text);
        var xobjects = page.Reader.ResolveDict(page.Reader.ResolveDict(page.Dict.Get("Resources"))!.Get("XObject"))!;
        xobjects.Remove(Assert.Single(xobjects.Keys, k => k.StartsWith("Flat", StringComparison.Ordinal)));
        var shown = Shown(page);
        var dark = 0;
        for (var i = 0; i < shown.Length; i += Channels)
            if (shown[i] < 100 && i / Channels / (int)(PageSide * Dpi / PointsPerInch) > (int)((PageSide - 80) * Dpi / PointsPerInch)) dark++;
        Assert.Equal(0, dark); // the lower part of the page held the mark alone
    }

    [Fact]
    public void HalfRedOverPaperAndOverBlackIsShownAsItsBlend()
    {
        using var doc = Case("alpha");
        doc.FlattenTransparency();
        var shown = Shown(doc.Pages[1]);
        AssertNear((255, 128, 128), ColourAt(shown, OnPaper));
        AssertNear((128, 0, 0), ColourAt(shown, OnBar));
        AssertNear((0, 0, 0), ColourAt(shown, BarAlone));
    }

    [Fact]
    public void TextUnderTheFlattenedPartIsStillRead()
    {
        // The box lies over the word.
        using var doc = OnePage($"/ExtGState << /GS {HalfAlpha} >>", Ground + "/GS gs 1 0 0 rg 90 140 80 30 re f\n");
        doc.FlattenTransparency();
        using var saved = SavedAndReopened(doc);
        var text = new TextAbsorber();
        saved.Pages[1].Accept(text);
        Assert.Equal("Under", text.Text.Trim());
        Assert.True(HasFlattenedPicture(saved.Pages[1]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void ATurnedAndCroppedPageKeepsItsLook(int rotation)
    {
        var entries = $"/Rotate {rotation} /CropBox [10 20 190 170]";
        // The content leaves a transform open: the picture must not be drawn under it.
        var content = Ground + "/GS gs " + RedBox + "0.5 0 0 0.5 40 40 cm\n";
        byte[] before;
        using (var untouched = OnePage($"/ExtGState << /GS {HalfAlpha} >>", content, entries)) before = Shown(untouched.Pages[1]);

        using var doc = OnePage($"/ExtGState << /GS {HalfAlpha} >>", content, entries);
        doc.FlattenTransparency();
        using var saved = SavedAndReopened(doc);

        Assert.Empty(TransparencyLeft(saved));
        Assert.True(HasFlattenedPicture(saved.Pages[1]));
        var after = Shown(saved.Pages[1]);
        Assert.True(Disagreement(before, after) < FewPixels, $"{Disagreement(before, after):P2} of the page changed");
    }

    /// <summary>Two pages under one page tree; <paramref name="inherited"/> states the resources on the
    /// tree, otherwise each page states them and both name the same graphics state object.</summary>
    private static Document TwoPages(bool inherited)
    {
        const string resources = "/Resources << /Font << /F1 3 0 R >> /ExtGState << /GS 8 0 R >> >>";
        var onTree = inherited ? resources : string.Empty;
        var onPage = inherited ? string.Empty : resources;
        return Pdf(
            Catalog,
            $"<< /Type /Pages /Kids [4 0 R 6 0 R] /Count 2 {onTree} >>",
            Font,
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 5 0 R {onPage} >>",
            Stream(string.Empty, Ground + "/GS gs " + RedBox),
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 7 0 R {onPage} >>",
            Stream(string.Empty, Ground + "/GS gs 0 0 1 rg 100 60 70 100 re f\n"),
            HalfAlpha);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PagesThatShareAStateEachKeepTheirLook(bool inherited)
    {
        var before = new List<byte[]>();
        using (var untouched = TwoPages(inherited))
            foreach (var page in untouched.Pages) before.Add(Shown(page));

        using var doc = TwoPages(inherited);
        doc.FlattenTransparency();
        using var saved = SavedAndReopened(doc);

        Assert.Empty(TransparencyLeft(saved));
        for (var number = 1; number <= 2; number++)
        {
            var after = Shown(saved.Pages[number]);
            Assert.True(Disagreement(before[number - 1], after) < FewPixels, $"page {number}: {Disagreement(before[number - 1], after):P2} changed");
        }
    }

    [Fact]
    public void AnOpaquePageIsLeftAsItIs()
    {
        using var doc = OnePage("/ExtGState << /GS << /ca 1 /CA 1 /BM /Normal >> >>", Ground + "/GS gs " + RedBox);
        var content = doc.Pages[1].GetContentStreamBytes();
        doc.FlattenTransparency();
        Assert.Equal(content, doc.Pages[1].GetContentStreamBytes());
        Assert.False(HasFlattenedPicture(doc.Pages[1]));
    }

    [Fact]
    public void PaintUnderAnAlphaOfZeroStaysUnseenAndNeedsNoPicture()
    {
        using var doc = OnePage("/ExtGState << /GS << /ca 0 >> >>", Ground + "/GS gs " + RedBox);
        doc.FlattenTransparency();
        using var saved = SavedAndReopened(doc);
        Assert.Empty(TransparencyLeft(saved));
        Assert.False(HasFlattenedPicture(saved.Pages[1]));
        var shown = Shown(saved.Pages[1]);
        AssertNear((255, 255, 255), ColourAt(shown, OnPaper));
        AssertNear((0, 0, 0), ColourAt(shown, OnBar));
    }

    [Fact]
    public void AnnotationsStayAnnotations()
    {
        using var doc = OnePage($"/ExtGState << /GS {HalfAlpha} >>", Ground + "/GS gs " + RedBox,
            "/Annots [<< /Type /Annot /Subtype /Square /Rect [150 20 190 60] /C [0 0 1] /IC [0 0 1] >>]");
        doc.FlattenTransparency();
        using var saved = SavedAndReopened(doc);
        Assert.Single(saved.Pages[1].Annotations);
        Assert.Empty(TransparencyLeft(saved));
    }
}

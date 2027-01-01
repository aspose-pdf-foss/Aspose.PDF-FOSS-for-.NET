using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.Versioning;
using Aspose.Pdf.Devices;
using Aspose.Pdf.Tests.Helpers;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Printing;

/// <summary>
/// A page goes to a printer as shapes: every glyph the document's own outline. What a driver that writes a file makes
/// of it holds no text then - it cannot be selected, copied or searched. On request (the rendering options' native
/// rendering of system fonts) a glyph of an installed face that draws the character as the document's font does is
/// sent as that character; the default print is unchanged.
/// </summary>
[SupportedOSPlatform("windows")]
public class PrintedTextTests
{
    private const string Words = "Selectable words";

    /// <summary>A page with one line in Arial, as a saved document holds it: the face embedded as a subset.</summary>
    private static Document PageInArial()
    {
        using var made = new Document();
        var page = made.Pages.Add();
        page.Paragraphs.Add(new TextFragment(Words) { TextState = { Font = FontRepository.FindFont("Arial"), FontSize = 24 } });
        var saved = new MemoryStream();
        made.Save(saved);
        return new Document(new MemoryStream(saved.ToArray()));
    }

    /// <summary>The page drawn for a printer into a recording of drawing commands; how many of them draw text and
    /// how many fill a shape.</summary>
    private static (int Text, int Fills) Recorded(bool systemFontsAsText)
    {
        using var document = PageInArial();
        using var screen = new Bitmap(1, 1);
        using var reference = Graphics.FromImage(screen);
        var sheet = new RectangleF(0, 0, 827, 1169);
        var device = reference.GetHdc();
        Metafile recording;
        try
        {
            recording = new Metafile(new MemoryStream(), device, sheet, MetafileFrameUnit.Pixel, EmfType.EmfPlusOnly);
        }
        finally
        {
            reference.ReleaseHdc(device);
        }
        using (recording)
        {
            using (var graphics = Graphics.FromImage(recording))
            {
                var renderer = new GdiPlusPageRenderer { ForPrinter = true, PrintsSystemFontsAsText = systemFontsAsText };
                Assert.True(renderer.TryRenderPageToGraphics(document.Pages[1], graphics, sheet, 300));
            }
            int text = 0, fills = 0;
            using var player = Graphics.FromImage(screen);
            player.EnumerateMetafile(recording, new System.Drawing.Point(0, 0), (type, _, _, _, _) =>
            {
                if (type is EmfPlusRecordType.DrawString or EmfPlusRecordType.DrawDriverString) text++;
                if (type is EmfPlusRecordType.FillPath or EmfPlusRecordType.FillRects or EmfPlusRecordType.FillPolygon) fills++;
                return true;
            });
            return (text, fills);
        }
    }

    [WindowsOnlyFact]
    public void APageIsPrintedAsShapesUnlessTextIsAskedFor()
    {
        var (text, fills) = Recorded(systemFontsAsText: false);

        // A filled shape for each letter of the line; a space has no ink.
        Assert.Equal(0, text);
        Assert.Equal(Words.Replace(" ", "").Length, fills);
    }

    [WindowsOnlyFact]
    public void WithSystemFontsDrawnNativelyTheLettersOfAnInstalledFaceGoAsText()
    {
        var (text, fills) = Recorded(systemFontsAsText: true);

        // A character for each letter of the line; a space has no ink and is nothing to draw.
        Assert.Equal(Words.Replace(" ", "").Length, text);
        Assert.Equal(0, fills);
    }

    [Fact]
    public void ARunsTextGivesACharacterForEachCodeInEitherOfItsShapes()
    {
        Assert.Equal("Sel".ToCharArray(), GdiPlusPageRenderer.CharactersPerCode("Sel", codes: 3, bytesPerCode: 2));
        // One slot per byte of a two-byte code, the character in the second.
        Assert.Equal("Sel".ToCharArray(), GdiPlusPageRenderer.CharactersPerCode("\0S\0e\0l", codes: 3, bytesPerCode: 2));
        // A code its text says nothing of shows no known character.
        Assert.Equal(new[] { 'S', '\0', 'l' }, GdiPlusPageRenderer.CharactersPerCode("\0S\0\0\0l", codes: 3, bytesPerCode: 2));
        // Two characters for one code, or a text of another length: no character can be told per code.
        Assert.Null(GdiPlusPageRenderer.CharactersPerCode("fi\0l\0l", codes: 3, bytesPerCode: 2));
        Assert.Null(GdiPlusPageRenderer.CharactersPerCode("Select", codes: 3, bytesPerCode: 2 + 1));
        Assert.Null(GdiPlusPageRenderer.CharactersPerCode(null, codes: 3, bytesPerCode: 2));
    }

    [WindowsOnlyFact]
    public void AFontNameIsReadAsTheInstalledFamilyAndStyleItStandsFor()
    {
        Assert.Equal(("Arial", FontStyle.Regular), GdiPlusPageRenderer.InstalledFace("ArialMT"));
        Assert.Equal(("Arial", FontStyle.Bold), GdiPlusPageRenderer.InstalledFace("ABCDEF+Arial-BoldMT"));
        Assert.Equal(("Times New Roman", FontStyle.Bold | FontStyle.Italic), GdiPlusPageRenderer.InstalledFace("TimesNewRomanPS-BoldItalicMT"));
        Assert.Equal(("Courier New", FontStyle.Italic), GdiPlusPageRenderer.InstalledFace("XYZABC+CourierNew,Italic"));
        Assert.Null(GdiPlusPageRenderer.InstalledFace("NoSuchFaceOnAnyMachine-Regular"));
    }

    [WindowsOnlyFact]
    public void OnlyAFaceThatDrawsTheGlyphAsTheDocumentsFontDoesStandsInForIt()
    {
        var arial = new GlyphOutlineParser(SystemFontResolver.Resolve("Arial")!);
        var arialAgain = new GlyphOutlineParser(SystemFontResolver.Resolve("ArialMT")!);
        var times = new GlyphOutlineParser(SystemFontResolver.Resolve("Times New Roman")!);
        var glyph = arial.CMap['g'];

        Assert.True(GdiPlusPageRenderer.SameGlyph(arial, glyph, arialAgain, 'g'));
        // Another design under the name: its "g" has another advance and another box.
        Assert.False(GdiPlusPageRenderer.SameGlyph(arial, glyph, times, 'g'));
        // The same face asked for another character than the glyph shows.
        Assert.False(GdiPlusPageRenderer.SameGlyph(arial, glyph, arialAgain, 'W'));
        // A character the installed face does not hold at all.
        Assert.False(GdiPlusPageRenderer.SameGlyph(arial, glyph, arialAgain, ''));
    }
}

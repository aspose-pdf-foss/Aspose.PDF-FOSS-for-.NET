using System.Text;
using Aspose.Pdf.Core;

namespace Aspose.Pdf.Facades;

public sealed partial class PdfFileStamp
{
    /// <summary>
    /// Add a facade stamp to the bound document.
    /// The stamp is applied to the pages specified by stamp.Pages (or all pages if not set).
    /// A %StampId comment is embedded in the content stream for later retrieval.
    /// </summary>
    public void AddStamp(Stamp stamp)
    {
        if (_document is null)
            throw new InvalidOperationException("No document bound.");

        var pages = stamp.Pages;

        // A single PDF-page stamp instance is reused across every target page so its
        // imported source-page Form XObject is shared (imported once) rather than re-cloned
        // per page — see PdfPageStamp's per-document form cache.
        PdfPageStamp? pdfPageStamp = null;
        if (!stamp.IsTextStamp && stamp.LogoImage is null && stamp.PdfBytes is not null)
        {
            pdfPageStamp = new PdfPageStamp(new MemoryStream(stamp.PdfBytes), stamp.PdfPageNumber)
            {
                IsBackground = stamp.IsBackground,
                StampId = stamp.StampId,
                XIndent = stamp.XOrigin,
                YIndent = stamp.YOrigin,
                // Facade layout: the stamp form's fonts surface at page level
                // (Resources.Fonts["F1"]…) and the form's own /Font is emptied.
                PromoteFontsToPage = true,
            };
            if (stamp.ImageWidth > 0) pdfPageStamp.Width = stamp.ImageWidth;
            if (stamp.ImageHeight > 0) pdfPageStamp.Height = stamp.ImageHeight;
        }

        // One image stamp serves every page of this call: the picture is decoded once and its pages draw the
        // one image XObject it embeds. A stamp added again is an image of its own, so each addition
        // can be found and extracted apart.
        ImageStamp? imageStamp = null;
        foreach (var page in _document.Pages)
        {
            if (pages is not null && pages.Length > 0)
            {
                bool shouldApply = false;
                foreach (var p in pages)
                {
                    if (p == page.Number) { shouldApply = true; break; }
                }
                if (!shouldApply) continue;
            }

            if (stamp.IsTextStamp && stamp.LogoText is not null)
            {
                ApplyTextStamp(page, stamp);
            }
            else if (stamp.LogoImage is not null)
            {
                ApplyImageStamp(page, stamp, imageStamp ??= DecodeStampImage(stamp));
            }
            else if (pdfPageStamp is not null)
            {
                // PDF-page stamp (Stamp.BindPdf): draw the source page as a Form
                // XObject onto the target page, importing its resource graph.
                pdfPageStamp.ApplyTo(page);
            }
        }
    }

    /// <summary>Draws a text stamp in the face and size of the text state bound to it, where one names them:
    /// the bound state dresses the stamp's text as it gives it its colours and rendering mode.</summary>
    private static void ApplyTextStamp(Page page, Stamp stamp)
    {
        var text = stamp.LogoText!;
        var own = text.TakeFace(stamp.TextState?.FontName, stamp.TextState?.ExplicitFontSize);
        try { DrawTextStamp(page, stamp); }
        finally { text.RestoreFace(own); }
    }

    private static void DrawTextStamp(Page page, Stamp stamp)
    {
        var ta = new TextStampApplyState();
        ta.page = page;
        ta.stamp = stamp;
        ta.text = ta.stamp.LogoText!;
        ta.ts = ta.stamp.TextState;
        ta.fontName = string.IsNullOrEmpty(ta.text.FontName) ? "Helvetica" : ta.text.FontName;

        ta.fontSize = ta.text.FontSize;
        ta.boxW = ta.text.TextWidth;
        ta.boxH = ta.fontSize * 1.1;
        ta.rot = ((ta.stamp.Rotation % 360f) + 360f) % 360f;
        ta.quarterTurn = ta.rot is 90f or 270f;
        ta.rectW = ta.quarterTurn ? ta.boxH : ta.boxW;
        ta.rectH = ta.quarterTurn ? ta.boxW : ta.boxH;
        ta.ox = ta.stamp.XOrigin;
        ta.oy = ta.stamp.YOrigin;

        ta.lines = new System.Collections.Generic.List<string>();
        foreach (var line in ta.text.Lines) ta.lines.Add(line.Text);
        if (ta.lines.Count == 0) ta.lines.Add(ta.text.Text);
        PrepareStampFonts(ta);

        ta.sb = new StringBuilder();
        ta.sb.Append($"%StampId={ta.stamp.StampId}\n");
        ta.sb.Append($"%StampRect={Format(ta.ox)} {Format(ta.oy)} {Format(ta.ox + ta.rectW)} {Format(ta.oy + ta.rectH)}\n");
        ta.sb.Append("q\n");
        if (ta.rot == 0f)
        {
            // Upright stamp: draw into a Form XObject so the text lands in
            // Resources.Forms; a Do at 1 0 0 1 ox oy is
            // pixel-identical to drawing there directly.
            var fmName = AddTextStampForm(ta.page, DrawOps(ta), ta.fonts, ta.boxW, ta.fontSize, ta.lines.Count);
            ta.sb.Append($"1 0 0 1 {Format(ta.ox)} {Format(ta.oy)} cm\n");
            ta.sb.Append($"/{fmName} Do\n");
        }
        else if (!ta.stamp.IsBackground)
        {
            PlaceRotatedTextStamp(ta);
        }
        else
        {
            PlaceRotatedBackgroundTextStamp(ta);
        }
        ta.sb.Append("Q\n");
        var drawn = Encoding.ASCII.GetBytes(ta.sb.ToString());
        // A background stamp is drawn before the page's content, behind it; one over the content starts from
        // the page's own space whatever matrix that content leaves set.
        if (ta.stamp.IsBackground && ta.page.ContentStreamCount > 0)
            ta.page.PrependContentStream(drawn);
        else
        {
            ta.page.IsolateContentThatLeavesItsMatrix();
            AppendContent(ta.page, drawn);
        }
    }

    /// <summary>The stamp form's fonts and each line's shown string. Text the WinAnsi encoding spells is shown in the
    /// base face (a Type 1 font, its accented letters and the euro sign as their WinAnsi codes); text it cannot spell -
    /// Cyrillic, CJK - is shown in an embedded face that has its glyphs: the face the caller named when it covers the
    /// text, else a system face that does, written as a Type 0 font with its ToUnicode map.</summary>
    private static void PrepareStampFonts(TextStampApplyState ta)
    {
        ta.fonts = new PdfDictionary();
        ta.shown = new System.Collections.Generic.List<string>();
        var all = string.Concat(ta.lines);
        if (all.Any(c => !char.IsControl(c) && Aspose.Pdf.Text.Cp1252.TryGetByte(c) is null)
            && CoveringFace(ta.text, all) is { } face)
        {
            foreach (var line in ta.lines)
            {
                var (res, ids) = Aspose.Pdf.Text.Type0FontEmbedder.Embed(ta.fonts, face.ttf, face.name, line, stripSpacesInBaseFont: true);
                ta.fontRes = res;
                ta.shown.Add("<" + Compat.ToHexString(ids) + ">");
            }
            return;
        }
        var font = new PdfDictionary();
        font.Set("Type", new PdfName("Font"));
        font.Set("Subtype", new PdfName("Type1"));
        font.Set("BaseFont", new PdfName(ta.fontName));
        font.Set("Encoding", new PdfName("WinAnsiEncoding"));
        ta.fonts.Set("F0", font);
        foreach (var line in ta.lines)
            ta.shown.Add("(" + EscapePdfString(new string(line.Select(c => (char)(Aspose.Pdf.Text.Cp1252.TryGetByte(c) ?? (byte)'?')).ToArray())) + ")");
    }

    /// <summary>A face that draws every character of <paramref name="text"/>: the one the caller asked for, else the
    /// system face substituted for the missing glyphs; null when none does.</summary>
    private static (byte[] ttf, string name)? CoveringFace(FormattedText formatted, string text)
    {
        var requested = formatted.RequestedFontName ?? formatted.FontName;
        if (!string.IsNullOrEmpty(requested) && Aspose.Pdf.Text.FontRepository.GetTtfData(requested) is { } own
            && Aspose.Pdf.Text.FontRepository.CoversText(own, text))
            return (own, requested);
        return Aspose.Pdf.Text.FontRepository.SubstituteForMissingGlyphs(text, null) is { TtfData: { } ttf } substitute
            && Aspose.Pdf.Text.FontRepository.CoversText(ttf, text)
            ? (ttf, substitute.FontName)
            : null;
    }

    /// <summary>Advance width of <paramref name="line"/> at <paramref name="fontSize"/>
    /// measured with the REAL system face the caller asked for (unrounded hmtx units,
    /// e.g. Windows Arial for "Arial"), matching the public facade
    /// TextWidth model. Falls back to the FormattedText's AFM-based TextWidth when no
    /// TrueType face resolves.</summary>
    private static double MeasureSystemFaceWidth(string line, FormattedText text, double fontSize)
    {
        var faceName = text.RequestedFontName ?? text.FontName;
        if (!string.IsNullOrEmpty(faceName))
        {
            var ttf = Aspose.Pdf.Text.FontRepository.GetTtfData(faceName);
            if (ttf is not null)
            {
                var (widths, upm) = Aspose.Pdf.Text.FontRepository.ReadTtfRawMetrics(ttf);
                if (upm > 0 && widths is { Length: >= 256 })
                {
                    double total = 0;
                    foreach (var ch in line)
                        total += widths[ch < 256 ? ch : '?'];
                    return total * fontSize / upm;
                }
            }
        }
        return text.TextWidth;
    }

    /// <summary>Variant of <see cref="AddTextStampForm"/> with an explicit
    /// [0 0 <paramref name="bboxW"/> <paramref name="bboxH"/>] BBox (the rotated facade
    /// stamp's page-sized form).</summary>
    private static string AddTextStampFormWithBBox(Page page, string content, PdfDictionary fonts,
        double bboxW, double bboxH)
    {
        return AddTextStampFormCore(page, content, fonts, 0, 0, bboxW, bboxH);
    }

    /// <summary>Create a Form XObject holding a text stamp's <paramref name="content"/>
    /// (with its own /Resources/Font/F0), register it on the document, add it to the
    /// page's /Resources/XObject under a fresh Fm{n} name and return that name.</summary>
    private static string AddTextStampForm(Page page, string content, PdfDictionary fonts,
        double boxW, double fontSize, int lineCount)
    {
        return AddTextStampFormCore(page, content, fonts,
            -fontSize, -lineCount * fontSize - fontSize, boxW + fontSize, fontSize * 1.5);
    }

    private static string AddTextStampFormCore(Page page, string content, PdfDictionary fonts,
        double llx, double lly, double urx, double ury)
    {
        var reader = page.Reader;
        var doc = reader.OwnerDocument!;

        var res = new PdfDictionary();
        res.Set("Font", fonts);

        var xdict = new PdfDictionary();
        xdict.Set("Type", new PdfName("XObject"));
        xdict.Set("Subtype", new PdfName("Form"));
        var bbox = new PdfArray();
        bbox.Add(new PdfReal(llx));
        bbox.Add(new PdfReal(lly));
        bbox.Add(new PdfReal(urx));
        bbox.Add(new PdfReal(ury));
        xdict.Set("BBox", bbox);
        xdict.Set("Resources", res);
        var bytes = Compat.Latin1.GetBytes(content);
        xdict.Set("Length", new PdfInteger(bytes.Length));
        var stream = new PdfStream(xdict, bytes);

        var objNum = doc.AllocateObjectNumber();
        doc.AddNewObject(objNum, stream);

        // A page frequently inherits /Resources from the /Pages tree. Setting a fresh
        // empty dict on such a page would SHADOW the inherited fonts/shadings out of
        // rendering — seed the page-local copy with the inherited entries instead
        // (same contract as EnsureFont below).
        var resources = reader.ResolveDict(page.Dict.Get("Resources"));
        var resourcesWereInherited = false;
        if (resources is null)
        {
            var inherited = ResolveInheritedResources(page);
            resources = new PdfDictionary();
            if (inherited is not null)
                foreach (var key in inherited.Keys)
                {
                    var v = inherited.Get(key);
                    if (v is not null) resources.Set(key, v);
                }
            page.Dict.Set("Resources", resources);
            resourcesWereInherited = true;
        }
        var xobjs = reader.ResolveDict(resources.Get("XObject")) ?? resources.Get("XObject") as PdfDictionary;
        if (xobjs is null) { xobjs = new PdfDictionary(); resources.Set("XObject", xobjs); }
        else if (resourcesWereInherited)
        {
            // The /XObject dict came from the inherited resources and is shared with
            // sibling pages — copy it page-local so the stamp form does not leak into
            // (or collide on) their inherited resources.
            var localXobjs = new PdfDictionary();
            foreach (var key in xobjs.Keys)
            {
                var v = xobjs.Get(key);
                if (v is not null) localXobjs.Set(key, v);
            }
            xobjs = localXobjs;
            resources.Set("XObject", xobjs);
        }
        int n = 0;
        while (xobjs.ContainsKey($"Fm{n}")) n++;
        var name = $"Fm{n}";
        xobjs.Set(name, new PdfIndirectRef(objNum, 0));
        return name;
    }

    // Resolve a page's /Resources inherited from the /Pages tree, walking the
    // /Parent chain (mirrors Page's inherited-attribute lookup). Returns null when
    // no ancestor declares /Resources.
    private static PdfDictionary? ResolveInheritedResources(Page page)
    {
        var parentObj = page.Dict.Get("Parent");
        var visited = new HashSet<int>();
        while (parentObj is not null)
        {
            if (parentObj is PdfIndirectRef iref && !visited.Add(iref.ObjectNumber))
                break;
            var parent = page.Reader.ResolveDict(parentObj);
            if (parent is null) break;
            var res = page.Reader.ResolveDict(parent.Get("Resources"));
            if (res is not null) return res;
            parentObj = parent.Get("Parent");
        }
        return null;
    }

    // Format an 8-bit colour component as a normalised PDF colour operand
    // (0..1, invariant culture, no exponent). 128/255 → "0.501961", which the
    // text extractor maps back to byte 128 (#808080).
    private static string NormColor(byte c) =>
        (c / 255.0).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);

    private static string EscapePdfString(string s) =>
        s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

    // A plain decimal: the cosine of a right angle is 6.1E-17, and exponent form is a syntax error in content.
    private static string Format(double v) => new Core.PdfReal(v).ToString();

    private static void ApplyImageStamp(Page page, Stamp stamp, ImageStamp imgStamp)
    {
        imgStamp.X = stamp.XOrigin;
        imgStamp.Y = stamp.YOrigin;
        // The size SetImageSize asked for is the size the image is drawn at, in points; without
        // it the image keeps its pixel size, which ran a large logo off the page.
        if (stamp.ImageWidth > 0) imgStamp.DisplayWidth = stamp.ImageWidth;
        if (stamp.ImageHeight > 0) imgStamp.DisplayHeight = stamp.ImageHeight;
        // Carry the facade stamp's JPEG quality through to the embedded image.
        imgStamp.Quality = stamp.Quality;
        // Honour the facade stamp's rotation/opacity/background so an image stamp
        // configured via Stamp.Rotation/Opacity/IsBackground renders as requested
        // (e.g. a 90-degree-rotated logo) rather than always upright/opaque/foreground.
        imgStamp.RotateAngle = stamp.Rotation;
        imgStamp.Opacity = stamp.Opacity;
        imgStamp.Background = stamp.IsBackground;
        // ImageStamp.ApplyTo emits the stamp as its own content stream and writes a
        // %StampId marker comment into it (always — id 0 when the caller did not
        // assign one) so PdfContentEditor.GetStamps can recover even unnamed stamps.
        imgStamp.StampId = stamp.StampId;
        imgStamp.ForceStampIdComment = true;
        imgStamp.ApplyTo(page);
    }

    /// <summary>The picture a facade stamp is bound to, decoded by the format its bytes announce.</summary>
    private static ImageStamp DecodeStampImage(Stamp stamp)
    {
        var imageData = stamp.LogoImage!;
        // Auto-detect JPEG vs PNG vs raw RGB by header bytes; falls back to raw RGB
        // with the stamp's declared dimensions if the bytes match no known image format.
        var isJpeg = imageData.Length >= 2 && imageData[0] == 0xFF && imageData[1] == 0xD8;
        var isPng  = imageData.Length >= 8 && imageData[0] == 0x89 && imageData[1] == 0x50
                  && imageData[2] == 0x4E && imageData[3] == 0x47;
        ImageStamp imgStamp;
        if (isJpeg)
            imgStamp = ImageStamp.FromJpeg(imageData);
        else if (isPng)
            imgStamp = ImageStamp.FromPngData(imageData);
        else if (((Compat.IsWindows() ? ImageStamp.TryFromGdiPlusDecoder(imageData) : null)
                 ?? ImageStamp.TryFromManagedDecoder(imageData)) is { } gdiStamp)
        {
            // GIF / TIFF / EMF / WMF / ICO via System.Drawing, falling back to the
            // library's own BMP/GIF/TIFF decoders where GDI+ is absent. Without this
            // branch the legacy raw-RGB fallback below raises ArgumentException
            // ('Pixel data length must equal width × height × 3') for any
            // non-square / non-RGB input.
            imgStamp = gdiStamp;
        }
        else
        {
            // Last resort: treat as raw RGB. Use the caller's SetImageSize
            // dimensions if given; else infer a sqrt-based fallback from the
            // payload length under the assumption of 3 bytes/pixel (square).
            int w, h;
            if (stamp.ImageWidth > 0 && stamp.ImageHeight > 0)
            {
                w = (int)stamp.ImageWidth;
                h = (int)stamp.ImageHeight;
            }
            else
            {
                var pixelCount = imageData.Length / 3;
                var side = (int)Math.Sqrt(pixelCount);
                w = side > 0 ? side : 1;
                h = side > 0 ? side : 1;
            }
            imgStamp = ImageStamp.FromRgb(imageData, w, h);
        }
        return imgStamp;
    }

    private static void AppendContent(Page page, byte[] contentBytes)
    {
        var existing = page.Reader.Resolve(page.Dict.Get("Contents"));
        if (existing is PdfStream es)
        {
            var existingData = page.Reader.DecodeStream(es);
            var combined = new byte[existingData.Length + 1 + contentBytes.Length];
            existingData.CopyTo(combined, 0);
            combined[existingData.Length] = (byte)'\n';
            contentBytes.CopyTo(combined, existingData.Length + 1);
            page.SetContentStream(combined);
        }
        else if (existing is PdfArray)
        {
            // /Contents is already an array — typically because an earlier stamp
            // (e.g. an image stamp) added its own content stream. Append this stamp
            // as a new array entry so the earlier stamps and the page's original
            // content are preserved; replacing the array would drop them.
            page.AddContentStream(contentBytes);
        }
        else
        {
            page.SetContentStream(contentBytes);
        }
    }
}

using System.Collections.Generic;
using System.Globalization;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf;

/// <summary>
/// Stamps the content of one PDF page onto another page.
/// The source page is drawn as a Form XObject at the specified position.
/// </summary>
public sealed partial class PdfPageStamp : Stamp
{
    private Page _sourcePage;
    private PdfReader _sourceReader;

    // The imported source-page Form XObject, registered once per target document. When a
    // single stamp instance is applied to many target pages (Stamp.Pages spanning a whole
    // document), every page references this one shared indirect object instead of importing
    // a fresh copy of the source page's resource graph — otherwise the output grows by the
    // full form size per page (a 100-page stamp ballooned to tens of MB).
    private readonly Dictionary<Document, PdfIndirectRef> _importedForm = new();

    /// <summary>When set (the PdfFileStamp facade path), the imported form's /Font
    /// entries are hoisted to the TARGET page's /Resources/Font and removed from the
    /// form's own resources — the expected layout, where the stamped page
    /// exposes the stamp's fonts (F1/F2…) at page level and the form inherits them.</summary>
    internal bool PromoteFontsToPage { get; set; }

    /// <summary>How far the imported form's box reaches past the source page on every side.
    /// A stroke drawn on the page's very edge (an SVG's viewport rectangle) is half outside
    /// the box and clipped by it; the reference draws such artwork onto the page itself, where
    /// that edge stroke shows in full.</summary>
    internal double BBoxOutsetPt { get; set; }

    // Font entries hoisted out of the (shared) imported form, re-applied to every
    // target page the stamp lands on.
    private List<(string Name, PdfObject Font)>? _promotedFonts;

    /// <summary>Whether ApplyTo also carries the source page's links onto the target
    /// page. Callers that carry annotations themselves — MakeNUp transforms them to
    /// the placed tile's geometry — turn this off to avoid double-adding.</summary>
    internal bool CarryAnnotations { get; set; } = true;

    /// <summary>Draw the source page as content of the page it lands on - a picture the page shows - rather
    /// than as a stamp laid over it: no artifact marking round it, and no graphics state of its own.</summary>
    internal bool DrawnAsPageContent { get; set; }

    /// <summary>Draw the source page as stored - its whole media box, unturned - for a caller that draws
    /// over it in the page's own media coordinates (the side-by-side comparison sheet).</summary>
    internal bool KeepsMediaFrame { get; set; }

    /// <summary>The source page being stamped.</summary>
    public Page PdfPage
    {
        get => _sourcePage;
        set
        {
            _sourcePage = value;
            if (value is not null) _sourceReader = value.Reader;
        }
    }

    /// <summary>
    /// Create a PdfPageStamp from a page of another document.
    /// </summary>
    public PdfPageStamp(Page pdfPage)
    {
        _sourcePage = pdfPage;
        _sourceReader = pdfPage.Reader;
        (Width, Height) = ShownPageSize(pdfPage);
    }

    private const int QuarterTurn = 90;
    private const int HalfTurn = 180;
    private const int ThreeQuarterTurn = 270;

    /// <summary>The part of the page a viewer shows: its crop box, cut to the media box.</summary>
    private static Rectangle VisibleBox(Page page)
    {
        var media = page.MediaBox;
        var visible = page.CropBox.Intersect(media);
        return visible.IsEmpty ? media : visible;
    }

    /// <summary>The size <paramref name="box"/> shows at: a quarter-turned page shows it on its side.</summary>
    private static (double Width, double Height) ShownSize(int rotation, Rectangle box)
        => rotation is QuarterTurn or ThreeQuarterTurn ? (box.Height, box.Width) : (box.Width, box.Height);

    /// <summary>The size a page is stamped at by default: its visible box as a viewer shows it.</summary>
    internal static (double Width, double Height) ShownPageSize(Page page) => ShownSize(page.RotationQuarter, VisibleBox(page));

    /// <summary>The form /Matrix that turns the page's visible box the way its /Rotate shows it and puts
    /// the box's displayed lower-left corner at the form origin; null for an unturned page, whose form
    /// keeps the page's own coordinates.</summary>
    private static PdfArray? ShownFormMatrix(Rectangle box, int rotation)
    {
        if (ShownTurn(box, rotation) is not { } m) return null;
        var array = new PdfArray();
        foreach (var v in m) array.Add(new PdfReal(v));
        return array;
    }

    private static double[]? ShownTurn(Rectangle box, int rotation) => rotation switch
    {
        QuarterTurn => [0, -1, 1, 0, -box.LLY, box.URX],
        HalfTurn => [-1, 0, 0, -1, box.URX, box.URY],
        ThreeQuarterTurn => [0, 1, -1, 0, box.URY, -box.LLX],
        _ => null,
    };

    /// <summary>The matrix (a b c d e f) a turned page's stamp form draws through, for callers that place the
    /// page's annotations with it; null for an unturned page.</summary>
    internal static double[]? ShownTurn(Page page) => ShownTurn(VisibleBox(page), page.RotationQuarter);

    /// <summary>Create a PdfPageStamp from page <paramref name="pageIndex"/>
    /// (1-based) of the PDF at <paramref name="fileName"/>.</summary>
    public PdfPageStamp(string fileName, int pageIndex)
        : this(Document.Open(File.ReadAllBytes(fileName)).Pages.At(pageIndex)) { }

    /// <summary>Create a PdfPageStamp from page <paramref name="pageIndex"/>
    /// (1-based) of the PDF read from <paramref name="stream"/>.</summary>
    public PdfPageStamp(Stream stream, int pageIndex)
        : this(Document.Open(ReadStream(stream)).Pages.At(pageIndex)) { }

    /// <summary>Alias for <see cref="ApplyTo"/> matching the public surface.</summary>
    public override void Put(Page page) => ApplyTo(page);

    /// <summary>The whole of a stream's PDF: a stream that can seek is read from its start wherever it was left - one
    /// open file stamps page after page, each stamp reading it again.</summary>
    private static byte[] ReadStream(Stream stream)
    {
        if (stream.CanSeek) stream.Position = 0;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>A matrix coefficient in the content stream's number format.</summary>
    private static string Fmt(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    internal override byte[] BuildContentStream(Page page)
    {
        var pg = new PageStampContentState();
        pg.targetPage = page;
        pg.sourcePage = _sourcePage;
        pg.sourceReader = _sourceReader;
        // Paragraphs and a background a save has not laid out yet are stamped too, as a device draws them:
        // the pass runs once per page.
        if (!pg.sourcePage.LayoutApplied && (pg.sourcePage.Paragraphs is { Count: > 0 } || pg.sourcePage.ExplicitBackground is not null))
            pg.sourcePage.ProcessParagraphs();

        pg.sourceContent = GetPageContent(pg.sourcePage.Dict, pg.sourceReader);
        if (pg.sourceContent.Length == 0) return [];

        // A caller drawing over the page in its own media coordinates keeps the page as it is stored.
        pg.mb = KeepsMediaFrame ? pg.sourcePage.MediaBox : VisibleBox(pg.sourcePage);
        pg.srcRot = KeepsMediaFrame ? 0 : pg.sourcePage.RotationQuarter;
        (pg.shownWidth, pg.shownHeight) = ShownSize(pg.srcRot, pg.mb);
        pg.targetReader = pg.targetPage.Reader;
        pg.targetDoc = pg.targetReader.OwnerDocument;

        if (pg.targetDoc is not null && _importedForm.TryGetValue(pg.targetDoc, out var sharedRef))
        {
            pg.formObject = sharedRef;
        }
        else
        {
            ImportSourceForm(pg);
        }

        var targetResources = pg.targetReader.ResolveDict(pg.targetPage.Dict.Get("Resources"));
        if (targetResources is null)
        {
            targetResources = new PdfDictionary();
            pg.targetPage.Dict.Set("Resources", targetResources);
        }
        pg.targetResources = targetResources;

        var xobjectDict = pg.targetReader.ResolveDict(pg.targetResources.Get("XObject"));
        if (xobjectDict is null)
        {
            xobjectDict = new PdfDictionary();
            pg.targetResources.Set("XObject", xobjectDict);
        }
        pg.xobjectDict = xobjectDict;

        // Re-apply the hoisted stamp fonts to this target page's /Resources/Font
        // (fresh names are NOT invented: the source names are kept,
        // e.g. F1/F2; existing page entries win on collision).
        PromoteFormFonts(pg);

        pg.xobjName = "Fm0";
        pg.counter = 0;
        while (pg.xobjectDict.ContainsKey(pg.xobjName))
            pg.xobjName = $"Fm{++pg.counter}";

        pg.xobjectDict.Set(pg.xobjName, pg.formObject);

        pg.sx = Width / pg.shownWidth * ZoomX;
        pg.sy = Height / pg.shownHeight * ZoomY;

        ComputeStampPlacement(pg);

        if (DrawnAsPageContent)
        {
            pg.content = $"q\n{pg.matrix} cm\n/{pg.xobjName} Do\nQ\n";
            return System.Text.Encoding.ASCII.GetBytes(pg.content);
        }
        // The stamp's opacity rides the graphics state the form is drawn under.
        pg.gsName = pg.targetPage.AddExtGState(new Content.ExtGState { FillAlpha = Opacity, StrokeAlpha = Opacity });
        if (Opacity < FullOpacity) DrawFormAsTransparencyGroup(pg);
        pg.idComment = StampId != 0 ? $"%StampId={StampId}\n" : "";
        // A tag with no property list opens marked content with BMC; BDC takes both.
        pg.content = $"/Artifact BMC\n{pg.idComment}q\n/{pg.gsName} gs\n{pg.matrix} cm\n/{pg.xobjName} Do\nQ\nEMC\n";
        // The links the stamp carries are placed as the page is: through its turn, if it shows turned, and the placement.
        _linkPlacement = ShownTurn(pg.mb, pg.srcRot) is { } turn ? Concatenate(turn, pg.placement) : pg.placement;
        return System.Text.Encoding.ASCII.GetBytes(pg.content);
    }

    private const double FullOpacity = 1.0;

    /// <summary>Make the stamped page's form a transparency group (PDF 32000 §11.6.6), so it is
    /// composited as one object under the stamp's alpha. Drawn as a plain form, its content's own
    /// graphics states - a page converted from a word processor sets ca 1 - replaced the alpha the
    /// stamp set, and a stamp at Opacity 0.05 came out opaque. A group drawn at full opacity paints
    /// as the plain form did, so the form shared by every application of the stamp keeps it.</summary>
    private static void DrawFormAsTransparencyGroup(PageStampContentState pg)
    {
        var form = pg.formObject as PdfStream ?? pg.targetReader.ResolveStream(pg.formObject);
        if (form is null || form.Dict.ContainsKey("Group")) return;
        var group = new PdfDictionary();
        group.Set("Type", new PdfName("Group"));
        group.Set("S", new PdfName("Transparency"));
        form.Dict.Set("Group", group);
    }

    /// <summary>
    /// Apply this stamp to a page. Overrides base to support Background mode.
    /// </summary>
    public void ApplyTo(Page page)
    {
        var stampBytes = BuildContentStream(page);
        if (stampBytes.Length == 0) return;
        // A session-stamped artifact belongs to THIS page alone — the flow's
        // continuation-page artifact copy must not repeat it (see
        // Page.SessionStampBlocks).
        page.SessionStampBlocks.Add(stampBytes);

        if (IsBackground)
        {
            // The stamp goes in as a stream of its own ahead of the page's content,
            // as Page.AddStamp puts a background. Rewriting /Contents as one stream
            // of stamp and content lost the stamp on a page drawn through
            // page.Contents: the operators held there are the page's content, and
            // saving wrote them over the stream that had taken their place.
            var background = new byte[stampBytes.Length + 1];
            stampBytes.CopyTo(background, 0);
            background[stampBytes.Length] = (byte)'\n';
            page.PrependContentStream(background);
        }
        else
        {
            // Isolate the existing page content in its own q…Q so the appended stamp
            // starts from a clean graphics state (the original content is
            // bracketed before the stamp is overlaid).
            page.PrependContentStream("q\n"u8.ToArray());
            var wrapped = new byte[2 + stampBytes.Length];
            wrapped[0] = (byte)'Q';
            wrapped[1] = (byte)'\n';
            stampBytes.CopyTo(wrapped, 2);
            page.AddContentStream(wrapped);
        }

        if (CarryAnnotations)
            ImportSourceAnnotations(page);
    }

    /// <summary>A page stamp carries the stamped page's links onto the target page, and
    /// only its links: the comments, shapes, stamps and form widgets of the page are not
    /// part of what a stamp of it draws and stay where they were made. A link from another
    /// document is imported into the target's (fresh object numbers; the shared clone map
    /// de-duplicates objects across repeated imports); a link of the same document is
    /// copied, so one dictionary never stands on two pages.</summary>
    private void ImportSourceAnnotations(Page target)
    {
        if (_sourcePage is null || _sourceReader is null || target.Reader is null) return;
        if (ReferenceEquals(_sourcePage.Dict, target.Dict)) return;
        if (_sourceReader.Resolve(_sourcePage.Dict.Get("Annots")) is not PdfArray srcAnnots
            || srcAnnots.Count == 0) return;
        var doc = target.Reader.OwnerDocument;
        if (doc is null) return;
        var sameDocument = ReferenceEquals(_sourceReader, target.Reader);
        var map = sameDocument ? null : doc.GetSharedImportCloneMap(_sourceReader);
        foreach (var item in srcAnnots)
        {
            var srcDict = _sourceReader.ResolveDict(item);
            if (srcDict is null || srcDict.GetName("Subtype") != "Link") continue;
            PdfDictionary clone;
            if (map is not null) clone = doc.ImportDict(srcDict, _sourceReader, map);
            else
            {
                clone = new PdfDictionary();
                foreach (var key in srcDict.Keys) clone.Set(key, srcDict.Get(key)!);
            }
            clone.Remove("P"); // re-homed: the old page ref must not survive the import
            PlaceLink(clone, target.Reader);
            target.Annotations.AddImportedDict(clone);
        }
    }

    private double[]? _linkPlacement;

    /// <summary>First <paramref name="first"/>, then <paramref name="then"/>: the product of two matrices in a cm
    /// operand's (a b c d e f) form.</summary>
    private static double[] Concatenate(double[] first, double[] then) =>
    [
        first[0] * then[0] + first[1] * then[2], first[0] * then[1] + first[1] * then[3],
        first[2] * then[0] + first[3] * then[2], first[2] * then[1] + first[3] * then[3],
        first[4] * then[0] + first[5] * then[2] + then[4], first[4] * then[1] + first[5] * then[3] + then[5],
    ];

    /// <summary>A carried link stands where the stamped page shows the text it covers: its rectangle becomes the
    /// bounds of the placed one, and its quads, when it has them, are placed point by point.</summary>
    private void PlaceLink(PdfDictionary link, PdfReader reader)
    {
        if (_linkPlacement is not { } m || m.SequenceEqual(Identity)) return;
        (double X, double Y) Map(double x, double y) => (m[0] * x + m[2] * y + m[4], m[1] * x + m[3] * y + m[5]);
        if (reader.Resolve(link.Get("QuadPoints")) is PdfArray quads)
        {
            var placed = new PdfArray();
            for (var i = 0; i + 1 < quads.Count; i += 2)
            {
                var (x, y) = Map(Number(quads[i]), Number(quads[i + 1]));
                placed.Add(new PdfReal(x)); placed.Add(new PdfReal(y));
            }
            link.Set("QuadPoints", placed);
        }
        if (reader.Resolve(link.Get("Rect")) is not PdfArray { Count: >= 4 } rect) return;
        double x0 = Number(rect[0]), y0 = Number(rect[1]), x1 = Number(rect[2]), y1 = Number(rect[3]);
        var corners = new[] { Map(x0, y0), Map(x1, y0), Map(x1, y1), Map(x0, y1) };
        var bounds = new PdfArray();
        bounds.Add(new PdfReal(corners.Min(c => c.X))); bounds.Add(new PdfReal(corners.Min(c => c.Y)));
        bounds.Add(new PdfReal(corners.Max(c => c.X))); bounds.Add(new PdfReal(corners.Max(c => c.Y)));
        link.Set("Rect", bounds);
    }

    private static readonly double[] Identity = [1, 0, 0, 1, 0, 0];

    private static double Number(PdfObject value) => value switch
    {
        PdfInteger i => i.Value,
        PdfReal r => r.Value,
        _ => 0,
    };

    /// <summary>Resolve a source page's effective /Resources, walking the /Parent chain when
    /// the page itself declares none (an inheritable attribute). Without this, a stamped page
    /// whose resources live on an ancestor /Pages node would import an empty resource graph,
    /// so the form's fonts/images would be missing.</summary>
    internal static PdfDictionary? ResolveEffectiveResources(PdfDictionary pageDict, PdfReader reader)
    {
        var res = reader.ResolveDict(pageDict.Get("Resources"));
        if (res is not null) return res;
        var parentObj = pageDict.Get("Parent");
        var visited = new HashSet<int>();
        while (parentObj is not null)
        {
            if (parentObj is PdfIndirectRef iref && !visited.Add(iref.ObjectNumber)) break;
            var parent = reader.ResolveDict(parentObj);
            if (parent is null) break;
            var pr = reader.ResolveDict(parent.Get("Resources"));
            if (pr is not null) return pr;
            parentObj = parent.Get("Parent");
        }
        return null;
    }

    internal static byte[] GetPageContent(PdfDictionary pageDict, PdfReader reader)
    {
        var obj = reader.Resolve(pageDict.Get("Contents"));
        if (obj is PdfStream stream) return reader.DecodeStream(stream);
        if (obj is PdfArray arr)
        {
            using var ms = new MemoryStream();
            foreach (var item in arr)
            {
                var s = reader.ResolveStream(item);
                if (s is not null)
                {
                    var data = reader.DecodeStream(s);
                    ms.Write(data);
                    ms.WriteByte((byte)'\n');
                }
            }
            return ms.ToArray();
        }
        return [];
    }
}

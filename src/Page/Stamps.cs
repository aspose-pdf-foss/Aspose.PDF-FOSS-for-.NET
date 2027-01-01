using System.Text;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;
using Aspose.Pdf.Operators;
using Aspose.Pdf.Shading;
using Aspose.Pdf.Text;

namespace Aspose.Pdf;

public sealed partial class Page
{
    /// <summary>Apply an image stamp to this page. Delegates to
    /// <see cref="ImageStamp.ApplyTo(Page)"/>.
    /// <para>The stamp's XIndent/YIndent are DISPLAYED-frame coordinates, the same
    /// frame <see cref="Annotations.Annotation.GetRectangle(bool)"/> reports and the
    /// one a viewer shows — so on a page carrying /Rotate the page-rotation frame is
    /// composed into the placement matrix, exactly as
    /// <c>AddImage</c> does. Without it a stamp anchored to a
    /// rotated page's annotation lands sideways and off-box. Unrotated pages are
    /// unaffected (the frame is the identity).</para></summary>
    public void AddStamp(ImageStamp stamp)
    {
        if (stamp is null) throw new ArgumentNullException(nameof(stamp));
        if (DefersStamp(stamp)) return;
        stamp.CompensatePageRotation = true;
        stamp.ApplyTo(this);
    }

    /// <summary>Apply a page stamp to this page. Delegates to
    /// <see cref="PdfPageStamp.ApplyTo(Page)"/> rather than the generic
    /// <see cref="AddStamp(Stamp)"/> path: a PdfPageStamp registers
    /// its source-page Form XObject in this page's /Resources/XObject and emits a
    /// `… /Fm0 Do …` draw call, but the generic path re-wraps that draw in an inner
    /// Form XObject whose resources deliberately omit /XObject, leaving /Fm0 unresolved
    /// so the stamped content disappears. ApplyTo writes the draw call
    /// straight to the page content where /Fm0 is in scope.</summary>
    public void AddStamp(PdfPageStamp stamp)
    {
        if (stamp is null) throw new ArgumentNullException(nameof(stamp));
        stamp.ApplyTo(this);
    }

    /// <summary>Apply <paramref name="stamp"/> to this page through its <see cref="Stamp.Put(Page)"/>.
    /// Stamps that draw through the content pipeline land in <see cref="ApplyStamp"/>; a page
    /// stamp applies itself.</summary>
    public void AddStamp(Stamp stamp)
    {
        if (stamp is null) throw new ArgumentNullException(nameof(stamp));
        if (DefersStamp(stamp)) return;
        stamp.Put(this);
    }

    /// <summary>The content pipeline behind <see cref="AddStamp(Stamp)"/>: the stamp builds its
    /// content stream against this page and lands as a Form XObject.</summary>
    internal void ApplyStamp(Stamp stamp)
    {
        // Register Helvetica in the page resources and pass the resolved
        // resource name into the stamp. If the page already uses "F1" for an
        // embedded subset, RegisterFont returns "F2"/"F3"/etc so the stamp's
        // SetFont op binds to Helvetica rather than the existing subset.
        var fontName = Table.RegisterFont(this);
        // A text stamp's sizes - its font, its margins, its indents - are points. On a page whose unit is
        // larger than a point (/UserUnit) it is laid out on the page in points and drawn scaled back by the
        // unit, where built in the page's units a 10 pt page number was shown at 10 units, twice the size.
        var unit = stamp is TextStamp && RotationQuarter == 0 && UserUnit > 0 ? UserUnit : 1;
        byte[] stampBytes;
        _frameUnit = unit;
        try { stampBytes = stamp.BuildContentStream(this, fontName); }
        finally { _frameUnit = 1; }

        // Wrap the stamp content in a Form XObject and reference it from the page
        // content with a Do operator. Emitting the stamp as a form (rather than
        // inline content) keeps the page content stream a simple reference and
        // surfaces the stamp under the page's /Resources/XObject (page.Resources.Forms).
        // A stamp lays out in the page as shown and folds the shown-to-media frame into its own
        // placement (see ShownPlacementToMedia); its form box is that frame carried into media space.
        _frameUnit = unit;
        string formName;
        try
        {
            formName = AddStampForm(stampBytes, ShownToMedia(stamp.FormBBox ?? ShownFrame), stampId: stamp.StampId,
                startAtExistingCount: stamp.NameFormAfterExistingXObjects);
        }
        finally { _frameUnit = 1; }
        // Embed a %StampId comment ahead of the Do reference when the stamp carries an
        // id, so PdfContentEditor.GetStamps / DeleteStampById can identify it on reload.
        var idComment = stamp.StampId != 0 ? $"%StampId={stamp.StampId}\n" : "";
        // Embed a %StampRect comment with the stamp's pre-computed page-space bounds
        // (e.g. header/footer bands), so GetStamps reports the exact geometry on reload.
        var rectComment = stamp.MetaRect is { } mr ? $"%StampRect={Format(mr.LLX)} " +
            $"{Format(mr.LLY)} {Format(mr.URX)} {Format(mr.URY)}\n" : "";
        var toUnits = unit == 1 ? "" : $"{Format(1 / unit)} 0 0 {Format(1 / unit)} 0 0 cm ";
        var refBytes = System.Text.Encoding.ASCII.GetBytes($"{idComment}{rectComment}q {toUnits}/{formName} Do Q\n");

        // Add the stamp reference as its own content stream rather than rewriting
        // /Contents. AddContentStream / PrependContentStream preserve an existing
        // multi-stream /Contents array (common for imported pages); the previous
        // stream-only logic fell through to "no existing content" for an array and
        // erased the page's own content: an imported page whose
        // /Contents was an 8-stream array was reduced to just the stamp reference.
        if (stamp.IsBackground)
            PrependContentStream(refBytes);
        else
        {
            IsolateContentThatLeavesItsMatrix();
            AddContentStream(refBytes);
        }
    }

    /// <summary>Wrap a stamp's content bytes in a Form XObject, register it under a
    /// fresh /FmN name in this page's /Resources/XObject, and return that name. The
    /// form shares the page's font / graphics-state resources so its content resolves
    /// the same resource names it referenced when built.</summary>
    internal string AddStampForm(byte[] content, Rectangle? bboxRect = null, int stampId = 0, bool startAtExistingCount = false)
    {
        // Resolve an indirect /Resources in place; a bare cast would miss a
        // PdfReference and replace the real dictionary with an empty one,
        // dropping the page's fonts and content references.
        var resources = _reader.ResolveDict(_dict.Get("Resources"));
        if (resources is null)
        {
            resources = new PdfDictionary();
            _dict.Set("Resources", resources);
        }

        // Form-local resources: share the page's font / graphics-state / pattern /
        // colour-space / shading entries. /XObject is deliberately excluded so the
        // form can't end up referencing itself.
        var formResources = new PdfDictionary();
        foreach (var key in new[] { "Font", "ExtGState", "Pattern", "ColorSpace", "Shading" })
        {
            var entry = resources.Get(key);
            if (entry is not null) formResources.Set(key, entry);
        }

        var box = bboxRect ?? MediaBox;
        var bbox = new PdfArray();
        bbox.Add(new PdfReal(box.LLX));
        bbox.Add(new PdfReal(box.LLY));
        bbox.Add(new PdfReal(box.URX));
        bbox.Add(new PdfReal(box.URY));

        var formDict = new PdfDictionary();
        formDict.Set("Type", new PdfName("XObject"));
        formDict.Set("Subtype", new PdfName("Form"));
        formDict.Set("FormType", new PdfInteger(1));
        formDict.Set("BBox", bbox);
        formDict.Set("Resources", formResources);
        formDict.Set("StampId", new PdfInteger(stampId));
        var formStream = new PdfStream(formDict, content);

        // Register the form as an indirect object (not inline in /XObject): a full save
        // promotes inline streams, but an incremental (append-only) save writes only the
        // objects registered as new — so a stamp added to a document opened from a
        // writable stream would otherwise vanish on Save().
        var doc = _reader.OwnerDocument;
        PdfObject formEntry = formStream;
        if (doc is not null && doc.HasWritableSourceStream)
        {
            var fnum = doc.AllocateObjectNumber();
            doc.AddNewObject(fnum, formStream, registerOverlay: true);
            formEntry = new PdfIndirectRef(fnum, 0);
        }

        var xobjects = _reader.Resolve(resources.Get("XObject")) as PdfDictionary;
        if (xobjects is null)
        {
            xobjects = new PdfDictionary();
            resources.Set("XObject", xobjects);
        }

        // Stamp form XObjects are numbered from Fm0 for the public Page.AddStamp
        // path; the PdfFileStamp facade starts at the page's existing /XObject
        // entry count instead (see Stamps.Stamp.NameFormAfterExistingXObjects).
        var counter = startAtExistingCount ? xobjects.Count : 0;
        var name = $"Fm{counter}";
        while (xobjects.ContainsKey(name)) name = $"Fm{++counter}";
        xobjects.Set(name, formEntry);
        return name;
    }

    /// <summary>
    /// Flattens all annotations into the page's content stream.
    /// Each annotation's appearance stream (AP/N) is drawn at the annotation's Rect position
    /// by computing a CTM that maps the appearance's BBox to the Rect. The annotation is then
    /// removed from the page's /Annots array. Popup annotations are skipped (they have no
    /// visual appearance). A link has no appearance to draw and stays an active area of the page;
    /// every other annotation no longer exists as an interactive object after flattening.
    /// </summary>
    public void Flatten()
    {
        var annotsObj = _reader.Resolve(_dict.Get("Annots")) as PdfArray;
        if (annotsObj is null || annotsObj.Count == 0) return;

        // A page that belongs to a document with a form flattens through the form: each
        // annotation becomes an XObject in the page's own resources (so the flattened
        // widgets are reachable as Resources.Forms) and the fields that lived here leave
        // the AcroForm. Without an owning document there is nothing to retire, and the
        // inline path below still folds the appearances into the content stream.
        if (_reader.OwnerDocument is { } ownerDoc
            && _reader.ResolveDict(_reader.Catalog.Get("AcroForm")) is not null)
        {
            ownerDoc.Form.FlattenSinglePage(ownerDoc, this);
            return;
        }

        var appendContent = new MemoryStream();
        // A link draws nothing to fold into the page: it is an active area over the content, and it stays one.
        var links = new PdfArray();

        foreach (var annotRef in annotsObj)
        {
            var annotDict = _reader.ResolveDict(annotRef);
            if (annotDict is null) continue;

            // Popup annotations are auxiliary UI elements with no drawn appearance
            var subtype = annotDict.GetName("Subtype");
            if (subtype == "Popup") continue;
            if (subtype == "Link")
            {
                links.Add(annotRef);
                continue;
            }

            var appearanceStream = ResolveAppearanceStream(annotDict);
            if (appearanceStream is null)
            {
                // Shape/markup annotations are often stored without an /AP (the viewer
                // synthesises one). Generate it from the annotation's geometry so the
                // figure is baked into the page instead of vanishing on flatten.
                Aspose.Pdf.Annotations.Annotation.Create(annotDict, _reader).SynthesiseMissingAppearance();
                appearanceStream = ResolveAppearanceStream(annotDict);
                if (appearanceStream is null) continue;
            }

            var rectArr = _reader.Resolve(annotDict.Get("Rect")) as PdfArray;
            if (rectArr is null || rectArr.Count < 4) continue;

            var rect = Rectangle.FromPdfArray(rectArr);

            // An appearance with a box is drawn as the form it is, under its own resources: the box run
            // through its /Matrix is fitted to the Rect (PDF 32000 §12.5.5). Its content poured into the
            // page would name its fonts and forms among the page's own, where an /Fm1 of another
            // appearance or of the page already stands - every label then draws the first one's text.
            if (FittedAppearance(rect, appearanceStream) is var (fsx, fsy, ftx, fty))
            {
                var formName = Forms.Form.RegisterAppearanceAsXForm(_dict, appearanceStream, _reader);
                var drawn = System.Text.Encoding.ASCII.GetBytes(
                    $"q {Format(fsx)} 0 0 {Format(fsy)} {Format(ftx)} {Format(fty)} cm /{formName} Do Q\n");
                appendContent.Write(drawn);
                continue;
            }
            var streamData = _reader.DecodeStream(appearanceStream);

            // Compute the CTM that maps the appearance BBox to the annotation Rect.
            // Scale factors map BBox dimensions to Rect dimensions; translation offsets
            // position the appearance at Rect.LLX/LLY, compensating for BBox origin.
            var (sx, sy, tx, ty) = ComputeAppearanceCtm(rect, appearanceStream);

            var writer = Compat.LeaveOpenWriter(appendContent, System.Text.Encoding.ASCII);
            writer.Write(
                $"q {Format(sx)} 0 0 {Format(sy)} {Format(tx)} {Format(ty)} cm\n");
            writer.Flush();
            appendContent.Write(streamData);
            writer.Write("\nQ\n");
            writer.Flush();

            // Merge the appearance stream's Resources into the page's Resources
            // so that fonts/images referenced by the appearance remain available
            Forms.Form.MergeAnnotResources(_dict, appearanceStream.Dict, _reader);
        }

        // The annotations are now baked into the content stream; the links alone remain
        if (links.Count > 0) _dict.Set("Annots", links); else _dict.Remove("Annots");
        _annotations = null;

        if (appendContent.Length > 0)
            AppendToContentStream(appendContent.ToArray());
    }
}

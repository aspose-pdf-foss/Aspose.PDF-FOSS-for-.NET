using System.Collections.Generic;
using System.Globalization;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf;

public sealed partial class PdfPageStamp : Stamp
{
    /// <summary>Places the form: the horizontal and vertical alignment resolve the origin, the zoomed scale and the target page's rotation give the cm matrix.</summary>
    private void ComputeStampPlacement(PageStampContentState pg)
    {
        pg.x = HorizontalAlignment switch
        {
            HorizontalAlignment.Center => (pg.targetPage.Width - Width * ZoomX) / 2 + LeftMargin - RightMargin,
            HorizontalAlignment.Right => pg.targetPage.Width - Width * ZoomX - RightMargin - XIndent,
            HorizontalAlignment.Left => XIndent != 0 ? XIndent : LeftMargin,
            _ => XIndent,
        };
        pg.y = VerticalAlignment switch
        {
            VerticalAlignment.Top => pg.targetPage.Height - Height * ZoomY - TopMargin - YIndent,
            VerticalAlignment.Center => (pg.targetPage.Height - Height * ZoomY) / 2 + BottomMargin - TopMargin,
            VerticalAlignment.Bottom => YIndent != 0 ? YIndent : BottomMargin,
            _ => YIndent,
        };


        pg.rot = ((pg.targetPage.RotateDegrees % 360) + 360) % 360;
        double[] m;
        if (pg.rot == 90)
        {
            var tmb = pg.targetPage.MediaBox;
            m = [0, pg.sx, -pg.sy, 0, tmb.Width - pg.y, pg.x];
        }
        else
        {
            // Indents are measured from the TARGET page's box origin (a page whose
            // MediaBox lower-left is not (0,0) still stamps at its visible corner),
            // and the SOURCE page's own box origin maps to the placement point.
            // A turned source's form already starts at its origin (see ShownFormMatrix).
            var tmb = pg.targetPage.MediaBox;
            var originX = pg.srcRot == 0 ? pg.mb.LLX : 0;
            var originY = pg.srcRot == 0 ? pg.mb.LLY : 0;
            m = [pg.sx, 0, 0, pg.sy, tmb.LLX + pg.x - originX * pg.sx, tmb.LLY + pg.y - originY * pg.sy];
        }
        pg.placement = TurnedAboutItsCentre(m, pg);
        pg.matrix = string.Join(" ", pg.placement.Select(Fmt));
    }

    /// <summary>The placement with the stamp's own rotation - its angle, or else its quarter turn - applied. As an
    /// image stamp turns, the turned page keeps the lower-left corner of its bounds where the unturned page's
    /// stood; along an axis the stamp is centred on, it turns about its centre.</summary>
    private double[] TurnedAboutItsCentre(double[] m, PageStampContentState pg)
    {
        var degrees = RotateAngle != 0 ? RotateAngle : (double)Rotate;
        if (degrees == 0) return m;
        // The form's shown box: the page's own box, or the turned page's box from its origin.
        var (x0, y0, x1, y1) = pg.srcRot == 0
            ? (pg.mb.LLX, pg.mb.LLY, pg.mb.URX, pg.mb.URY)
            : (0, 0, pg.shownWidth, pg.shownHeight);
        var radians = degrees * Math.PI / 180;
        var (cos, sin) = (Math.Cos(radians), Math.Sin(radians));
        var (cx, cy) = Apply(m, (x0 + x1) / 2, (y0 + y1) / 2);
        // R(about the centre) * M, in the row-vector convention of a cm operand.
        double[] turned =
        [
            m[0] * cos - m[1] * sin, m[0] * sin + m[1] * cos,
            m[2] * cos - m[3] * sin, m[2] * sin + m[3] * cos,
            (m[4] - cx) * cos - (m[5] - cy) * sin + cx, (m[4] - cx) * sin + (m[5] - cy) * cos + cy,
        ];
        var before = Bounds(m, x0, y0, x1, y1);
        var after = Bounds(turned, x0, y0, x1, y1);
        if (HorizontalAlignment != HorizontalAlignment.Center) turned[4] += before.MinX - after.MinX;
        if (VerticalAlignment != VerticalAlignment.Center) turned[5] += before.MinY - after.MinY;
        return turned;
    }

    private static (double X, double Y) Apply(double[] m, double x, double y) =>
        (m[0] * x + m[2] * y + m[4], m[1] * x + m[3] * y + m[5]);

    /// <summary>The lower-left corner of the bounds a box takes under a placement.</summary>
    private static (double MinX, double MinY) Bounds(double[] m, double x0, double y0, double x1, double y1)
    {
        var corners = new[] { Apply(m, x0, y0), Apply(m, x1, y0), Apply(m, x1, y1), Apply(m, x0, y1) };
        return (corners.Min(c => c.X), corners.Min(c => c.Y));
    }

    /// <summary>Under font promotion, copies the form's fonts into the target page's resources under their names.</summary>
    private void PromoteFormFonts(PageStampContentState pg)
    {
        if (PromoteFontsToPage && _promotedFonts is { Count: > 0 })
        {
            var pageFonts = pg.targetReader.ResolveDict(pg.targetResources.Get("Font"))
                ?? pg.targetResources.Get("Font") as PdfDictionary;
            if (pageFonts is null)
            {
                pageFonts = new PdfDictionary();
                pg.targetResources.Set("Font", pageFonts);
            }
            var collides = false;
            foreach (var (name, font) in _promotedFonts)
            {
                if (!pageFonts.ContainsKey(name)) pageFonts.Set(name, font);
                else if (!SameObject(pageFonts.Get(name), font)) collides = true;
            }
            // A page font of the same name that is another font would stand in for the stamp's - its text drawn
            // in the page's face, as gibberish. The stamp's form then keeps its own fonts, which it uses before
            // the page's.
            if (collides && pg.targetReader.ResolveStream(pg.formObject) is { } form
                && (pg.targetReader.ResolveDict(form.Dict.Get("Resources")) ?? form.Dict.Get("Resources") as PdfDictionary) is { } formRes
                && !formRes.ContainsKey("Font"))
            {
                var own = new PdfDictionary();
                foreach (var (name, font) in _promotedFonts) own.Set(name, font);
                formRes.Set("Font", own);
            }
        }
    }

    private static bool SameObject(PdfObject? a, PdfObject b) =>
        ReferenceEquals(a, b) || (a is PdfIndirectRef ra && b is PdfIndirectRef rb && ra.ObjectNumber == rb.ObjectNumber);

    /// <summary>Builds the source page as a form XObject: its BBox, its resources imported into the target document (fonts pulled out under font promotion), the content stream, registered once per target document.</summary>
    private void ImportSourceForm(PageStampContentState pg)
    {
        var formDict = new PdfDictionary();
        formDict.Set("Type", new PdfName("XObject"));
        formDict.Set("Subtype", new PdfName("Form"));

        var bbox = new PdfArray();
        bbox.Add(new PdfReal(pg.mb.LLX - BBoxOutsetPt));
        bbox.Add(new PdfReal(pg.mb.LLY - BBoxOutsetPt));
        bbox.Add(new PdfReal(pg.mb.URX + BBoxOutsetPt));
        bbox.Add(new PdfReal(pg.mb.URY + BBoxOutsetPt));
        formDict.Set("BBox", bbox);
        // A turned source page is drawn as a viewer shows it, not lying on its side.
        if (ShownFormMatrix(pg.mb, pg.srcRot) is { } shown) formDict.Set("Matrix", shown);

        // Import the source page's resources into the TARGET document. The source
        // /Resources dictionary holds indirect references into the source document's
        // object table (fonts, ICC colour spaces, images, ExtGStates); copying them
        // verbatim would leave dangling references in the target. ImportDict resolves
        // the whole object graph against the source reader and re-registers it with
        // fresh object numbers in the target so the form is self-contained.
        var srcResources = ResolveEffectiveResources(pg.sourcePage.Dict, pg.sourceReader);
        if (srcResources is not null && pg.targetDoc is not null)
            formDict.Set("Resources", pg.targetDoc.ImportDict(srcResources, pg.sourceReader,
                pg.targetDoc.GetSharedImportCloneMap(pg.sourceReader)));
        else if (srcResources is not null)
            formDict.Set("Resources", srcResources);

        // Hoist the imported form's fonts for page-level promotion (facade path):
        // capture the /Font entries and strip the key from the form's resources so
        // the form inherits them from the page (the expected layout).
        if (PromoteFontsToPage)
        {
            var formRes = pg.targetReader.ResolveDict(formDict.Get("Resources"))
                ?? formDict.Get("Resources") as PdfDictionary;
            var formFonts = formRes is null ? null
                : pg.targetReader.ResolveDict(formRes.Get("Font")) ?? formRes.Get("Font") as PdfDictionary;
            if (formRes is not null && formFonts is not null)
            {
                _promotedFonts = new List<(string, PdfObject)>();
                foreach (var key in formFonts.Keys.ToList())
                {
                    var v = formFonts.Get(key);
                    if (v is not null) _promotedFonts.Add((key, v));
                }
                formRes.Remove("Font");
            }
        }

        var formStream = new PdfStream(formDict, pg.sourceContent);

        if (pg.targetDoc is not null)
        {
            // Register the form as a single indirect object so repeated applications
            // (and the writer) reference one shared copy.
            var objNum = pg.targetDoc.AllocateObjectNumber();
            pg.targetDoc.AddNewObject(objNum, formStream, registerOverlay: true);
            var formRef = new PdfIndirectRef(objNum, 0);
            _importedForm[pg.targetDoc] = formRef;
            pg.formObject = formRef;
        }
        else
        {
            pg.formObject = formStream;
        }
    }
}

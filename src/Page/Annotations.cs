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
    /// <summary>
    /// Register a text fragment whose <c>Hyperlink</c> was set after absorption, so that a
    /// link annotation is emitted for it on save (mirrors the generator hyperlink path, which
    /// only runs for newly-laid-out paragraphs — not absorber-edited fragments).
    /// </summary>
    internal void RegisterHyperlinkFragment(Text.TextFragment fragment)
    {
        _hyperlinkFragments ??= new();
        _hyperlinkFragments.Add(fragment);
    }

    /// <summary>Register a PageInformationAnnotation so its file-name+date appearance is
    /// generated on save. Enumerating /Annots re-resolves the dict to a generic /PrinterMark
    /// annotation (the C# subtype is lost), so the original typed instance is tracked here.</summary>
    internal void RegisterPageInfoAnnotation(PageInformationAnnotation annot)
    {
        _pageInfoAnnotations ??= new();
        _pageInfoAnnotations.Add(annot);
    }

    /// <summary>Generate the appearance of every registered PageInformationAnnotation with the
    /// supplied output file name. Called during save once the file name is known.</summary>
    internal void FlushPageInfoAnnotations(string fileName, DateTime date)
    {
        if (_pageInfoAnnotations is null) return;
        foreach (var pia in _pageInfoAnnotations)
            pia.GenerateInfoAppearance(fileName, date);
    }

    /// <summary>
    /// Emit a Link annotation for every fragment whose hyperlink was set via the absorber/edit
    /// path. The fragment rectangle is in the frame its page was read in - turned when the page
    /// was viewed turned - so it is mapped back to unrotated page space, then through the redraws
    /// of the content since (turns, resizes), for the annotation /Rect. Called during save before
    /// the content stream is flushed.
    /// </summary>
    internal void FlushHyperlinkAnnotations()
    {
        if (_hyperlinkFragments is null || _hyperlinkFragments.Count == 0) return;
        foreach (var frag in _hyperlinkFragments)
        {
            var hyperlink = frag.HyperlinkValue;
            if (hyperlink is null || frag.Rectangle is null) continue;
            var rect = frag.PositionFrame?.Unrotate?.Transform(frag.Rectangle) ?? frag.Rectangle;
            if (TransformsSince(frag.PositionFrame) is { } since) rect = since.Transform(rect);
            EmitHyperlinkAnnotation(rect, hyperlink);
        }
        _hyperlinkFragments.Clear();
    }

    internal void EmitHyperlinkAnnotation(Rectangle rect, Hyperlink hyperlink)
    {
        if (hyperlink is LocalHyperlink lh && lh.TargetPageNumber > 0)
            Annotations.AddLinkAnnotation(rect,
                new Aspose.Pdf.Annotations.GoToAction(
                    new Aspose.Pdf.Annotations.XYZExplicitDestination(lh.TargetPageNumber, 0, 0, 0)));
        else if (hyperlink is WebHyperlink wh && !string.IsNullOrEmpty(wh.Url))
            Annotations.AddLinkAnnotation(rect, wh.Url);
        else if (hyperlink is FileHyperlink fh && !string.IsNullOrEmpty(fh.FileName))
            Annotations.AddLinkAnnotation(rect,
                new Aspose.Pdf.Annotations.LaunchAction(fh.FileName) { NewWindow = fh.NewWindow });
    }

    private void TransformAnnotationRects(double sx, double sy, double tx, double ty)
    {
        var annotsObj = _reader.Resolve(_dict.Get("Annots")) as PdfArray;
        if (annotsObj is null) return;

        foreach (var annotRef in annotsObj)
        {
            var annotDict = _reader.ResolveDict(annotRef);
            if (annotDict is null) continue;

            // Sticky-note (/Text) annotations render as a fixed-size icon anchored at
            // their rectangle, so a content resize leaves their rect in place rather
            // than scaling it with the content. A /Watermark is stuck to the page the
            // same way: it is stamped over whatever the page ends up holding, and a
            // caller that does want it moved has ChangeAfterResize for that.
            if (annotDict.GetName("Subtype") is "Text" or "Watermark") continue;

            // Transform /Rect
            var rectArr = _reader.Resolve(annotDict.Get("Rect")) as PdfArray;
            if (rectArr is { Count: >= 4 })
                TransformCoordArray(rectArr, sx, sy, tx, ty);

            // The geometry an annotation is drawn from moves with its rectangle: the quads of a text
            // markup, the ends of a line, the vertices of a polygon or polyline, the callout of a free
            // text - flat arrays of x,y pairs - and the strokes of an ink annotation, an array of them.
            foreach (var key in PointArrayKeys)
                if (_reader.Resolve(annotDict.Get(key)) is PdfArray points)
                    TransformCoordArray(points, sx, sy, tx, ty);
            if (_reader.Resolve(annotDict.Get("InkList")) is PdfArray strokes)
                foreach (var stroke in strokes)
                    if (_reader.Resolve(stroke) is PdfArray points)
                        TransformCoordArray(points, sx, sy, tx, ty);
        }
    }

    /// <summary>The annotation entries that hold page coordinates as a flat array of x,y pairs.</summary>
    private static readonly string[] PointArrayKeys = ["QuadPoints", "L", "Vertices", "CL"];

    /// <summary>Transform every annotation's /Rect (renormalised), /QuadPoints and appearance
    /// /Matrix by the page-rotation affine so the annotations move and orient with the content;
    /// with <paramref name="only"/>, just the /Annots entries it accepts.</summary>
    private void TransformAnnotationGeometry(double a, double b, double c, double d, double e, double f,
        Func<PdfObject, bool>? only = null)
    {
        var annots = _reader.Resolve(_dict.Get("Annots")) as PdfArray;
        if (annots is null) return;
        // An appearance stream several annotations share takes the turn once.
        var turnedAppearances = new Dictionary<PdfStream, PdfStream>(ReferenceEqualityComparer.Instance);

        foreach (var annotRef in annots)
        {
            var annotDict = _reader.ResolveDict(annotRef);
            if (annotDict is null || (only is not null && !only(annotRef))) continue;

            var rectArr = _reader.Resolve(annotDict.Get("Rect")) as PdfArray;
            if (rectArr is { Count: >= 4 })
            {
                var nr = TransformRect(
                    new Rectangle(GetNum(rectArr[0]), GetNum(rectArr[1]), GetNum(rectArr[2]), GetNum(rectArr[3])),
                    a, b, c, d, e, f);
                rectArr.ReplaceAt(0, new PdfReal(nr.LLX));
                rectArr.ReplaceAt(1, new PdfReal(nr.LLY));
                rectArr.ReplaceAt(2, new PdfReal(nr.URX));
                rectArr.ReplaceAt(3, new PdfReal(nr.URY));
            }

            var qpArr = _reader.Resolve(annotDict.Get("QuadPoints")) as PdfArray;
            if (qpArr is not null)
            {
                for (int i = 0; i + 1 < qpArr.Count; i += 2)
                {
                    double xv = GetNum(qpArr[i]), yv = GetNum(qpArr[i + 1]);
                    qpArr.ReplaceAt(i,     new PdfReal(a * xv + c * yv + e));
                    qpArr.ReplaceAt(i + 1, new PdfReal(b * xv + d * yv + f));
                }
            }

            // Pre-rotate the normal appearance stream(s) by the linear part of the affine so the
            // annotation's drawn content turns with the page (the viewer fits the appearance BBox
            // into the new /Rect, so only the rotation — not the translation — belongs here).
            RotateAppearanceMatrices(annotDict, a, b, c, d, turnedAppearances);
        }
    }
}

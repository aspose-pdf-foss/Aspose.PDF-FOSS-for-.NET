using System.Text;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Converters;

public sealed partial class PdfToHtmlConverter
{
    // Each page's annotation layer, built once per conversion: the font passes and the page render
    // draw the same one instead of each building the appearances again.
    private readonly Dictionary<PdfDictionary, (byte[] Content, PdfDictionary Resources)?> _annotationLayers = new(ReferenceEqualityComparer.Instance);

    /// <summary>The page's annotation layer (see <see cref="AnnotationAppearanceContent"/>), built on first use.</summary>
    private (byte[] Content, PdfDictionary Resources)? AnnotationLayer(PdfDictionary pageDict, PdfReader reader)
    {
        if (!_annotationLayers.TryGetValue(pageDict, out var layer))
        {
            layer = AnnotationAppearanceContent(pageDict, reader);
            _annotationLayers[pageDict] = layer;
        }
        return layer;
    }

    /// <summary>
    /// The page's annotations as content: a stream that invokes each annotation's normal appearance
    /// as a form XObject fitted into its rectangle (PDF 32000-1 §12.5.5), in the order the page
    /// lists them, with the resources naming those forms, so the annotations go through the same
    /// rendering as the page's own forms. A form widget whose file carries no usable appearance is
    /// laid out from its value, as a viewer does. A link is a click surface of its own and a popup
    /// is a viewer's window, so neither is drawn. Null when the page shows no annotation.
    /// </summary>
    private static (byte[] Content, PdfDictionary Resources)? AnnotationAppearanceContent(PdfDictionary pageDict, PdfReader reader)
    {
        if (reader.Resolve(pageDict.Get("Annots")) is not PdfArray annots) return null;
        var forms = new PdfDictionary();
        var content = new StringBuilder();
        bool? needsAppearances = null;
        foreach (var item in annots)
        {
            var annot = reader.ResolveDict(item);
            var subtype = annot?.GetName("Subtype");
            if (annot is null || subtype is null or "Link" or "Popup") continue;
            var flags = (AnnotationFlags)annot.GetInt("F");
            if ((flags & (AnnotationFlags.Hidden | AnnotationFlags.NoView)) != 0) continue;
            PdfStream? form;
            if (subtype == "Widget")
            {
                needsAppearances ??= Forms.WidgetRenderAppearance.FormNeedsAppearances(reader);
                form = Forms.WidgetRenderAppearance.Build(annot, reader, needsAppearances.Value)
                    ?? AppearanceStreams.Normal(annot, reader);
            }
            else
            {
                form = AppearanceStreams.Normal(annot, reader);
            }
            if (form is null) continue;
            var toRect = AppearanceStreams.FitToRect(annot, form, reader);
            if (toRect is null) continue;
            var name = $"Annot{forms.Count + 1}";
            forms.Set(name, form);
            content.Append("q ").Append(string.Join(" ", toRect.Select(F))).Append(" cm /").Append(name).Append(" Do Q\n");
        }
        if (forms.Count == 0) return null;
        var resources = new PdfDictionary();
        resources.Set("XObject", forms);
        return (Encoding.ASCII.GetBytes(content.ToString()), resources);
    }
}

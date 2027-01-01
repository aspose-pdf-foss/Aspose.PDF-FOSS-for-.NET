using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

public partial class TextAbsorber
{
    /// <summary>The property list a marked-content operator gives by a name of the content's /Properties resources.</summary>
    internal static PdfDictionary? NamedProperties(PdfDictionary owner, PdfReader reader, string name) =>
        reader.ResolveDict(PdfPageStamp.ResolveEffectiveResources(owner, reader)?.Get("Properties")) is { } lists
            ? reader.ResolveDict(lists.Get(name)) : null;

    /// <summary>The text a named property list states for its span; null where it states no more than blanks and control
    /// characters (a layout program's marks for its own tabs and notes).</summary>
    internal static string? NamedActualText(PdfDictionary owner, PdfReader reader, string name) =>
        ActualTextOf(NamedProperties(owner, reader, name), reader) is { } text && !text.All(c => char.IsControl(c) || char.IsWhiteSpace(c))
            ? text : null;

    /// <summary>The text a property list states for its span.</summary>
    internal static string? ActualTextOf(PdfDictionary? properties, PdfReader reader) =>
        properties?.Get("ActualText") is { } text && reader.Resolve(text) is PdfString stated ? DecodeTextString(stated.Value) : null;
}

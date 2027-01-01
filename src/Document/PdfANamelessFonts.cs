using System.Linq;
using Aspose.Pdf.Operators;

namespace Aspose.Pdf;

public sealed partial class Document
{
    // A font selection whose name is the bare solidus: "/ -1 Tf".
    private const string NamelessFontSelection = @"/\s+[-+]?[0-9.]+\s+Tf(?![^\s])";

    /// <summary>Takes out of each page's content the font selections that name no font - an empty name, as a producer
    /// writes for a text object it shows nothing in. No font of the resources answers to it, so the selection can be
    /// given none; it selects nothing that is shown. (A page drawing inline images keeps its content as it is: its
    /// operators are not written again.)</summary>
    private void RemoveNamelessFontSelections()
    {
        foreach (var page in Pages)
        {
            try
            {
                if (page.GetContentStreamBytes() is not { Length: > 0 } bytes
                    || !SafeRegex.IsMatch(Compat.Latin1.GetString(bytes), NamelessFontSelection))
                    continue;
                var contents = page.Contents;
                if (contents.Any(op => op is BI)) continue;
                var nameless = contents.OfType<SelectFont>().Where(tf => tf.FontName.Length == 0).Cast<Operator>().ToList();
                if (nameless.Count > 0) contents.Delete(nameless);
            }
            catch (System.Exception e) when (e is not System.OutOfMemoryException)
            {
                // unparsable content: the page stays as it is
            }
        }
    }
}

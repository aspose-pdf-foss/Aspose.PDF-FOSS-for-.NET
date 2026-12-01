using System.Collections;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf;

public sealed partial class PageCollection
{
/// <summary>Per-call working state of the object remap. One instance per invocation; never shared.</summary>
private sealed class ObjectRemapState
{
    public PdfReader sourceReader = null!;
    public Dictionary<int, PdfObject> remap = null!;
    public Stack<(PdfObject source, Action<PdfObject> setter)> stack = null!;
    // Each source container met, with the copy made of it: a dictionary two keys share is copied once and both
    // keys get that copy (handed the source itself, the second kept the source document's object numbers).
    public Dictionary<object, PdfObject> visitedIdentity = null!;
    public int nextObjNum;
    public PdfObject? root;
    // The source's named destinations, null when it has none.
    public CarriedDestinations? destinations;
}
}

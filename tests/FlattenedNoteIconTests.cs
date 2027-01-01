using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Operators;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A note that carries no appearance is shown with its icon at the upper-left corner of its
/// rectangle; flattened, the icon stays there. The appearance the annotation keeps has it in the lower-left.</summary>
public sealed class FlattenedNoteIconTests
{
    private const double IconPt = 20;

    private static TextAnnotation Note(Page page) =>
        new(page, new Rectangle(200, 400, 400, 600)) { Icon = TextIcon.Key, Color = Color.Yellow };

    /// <summary>The translation the appearance opens with, if it opens with one.</summary>
    private static (double X, double Y)? Lift(TextAnnotation note)
    {
        var operators = note.NormalAppearance!.Contents.ToList();
        return operators.Count > 1 && operators[0] is GSave && operators[1] is ConcatenateMatrix { Matrix: { A: 1, D: 1 } m }
            ? (m.E, m.F) : null;
    }

    [Fact]
    public void TheAppearanceMadeForFlatteningANoteThatHasNoneHasTheIconAtTheTop()
    {
        var doc = new Document();
        var note = Note(doc.Pages.Add());
        note.SynthesiseMissingAppearance();
        Assert.Equal((0, 200 - IconPt), Lift(note));
    }

    [Fact]
    public void TheAppearanceTheAnnotationKeepsHasTheIconInTheLowerLeft()
    {
        var doc = new Document();
        var note = Note(doc.Pages.Add());
        note.UpdateAppearances();
        Assert.Null(Lift(note));
    }
}

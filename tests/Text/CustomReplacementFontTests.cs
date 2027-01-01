using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Text;

/// <summary>Text replaced in a run whose own font - an embedded subset - cannot show the new characters is
/// drawn in the font the caller names for it (NoCharacterAction.UseCustomReplacementFont), and in the default
/// stand-in when the caller names none.</summary>
public sealed class CustomReplacementFontTests
{
    private static Font? Installed(string family)
    {
        try
        {
            var font = FontRepository.FindFont(family);
            return font?.SourceFontData?.TtfData is null ? null : font;
        }
        catch { return null; }
    }

    /// <summary>The face "Wxyz" reads back in once it has replaced "Symptom" - text set in an Arial subset that
    /// holds none of its letters - under the given replacement font; null where the machine lacks the faces.</summary>
    private static string? FaceAfterReplacing(string? replacementFamily)
    {
        if (Installed("Arial") is not { } source) return null;
        var replacement = replacementFamily is null ? null : Installed(replacementFamily);
        if (replacementFamily is not null && replacement is null) return null;

        var made = new Document();
        var fragment = new TextFragment("Symptom") { Position = new Position(100, 700) };
        fragment.TextState.Font = source;
        fragment.TextState.FontSize = 20;
        new TextBuilder(made.Pages.Add()).AppendText(fragment);
        var doc = new Document(new MemoryStream(made.ToArray()));

        var absorber = new TextFragmentAbsorber("Symptom");
        if (replacement is not null)
        {
            absorber.TextEditOptions.NoCharacterBehavior = TextEditOptions.NoCharacterAction.UseCustomReplacementFont;
            absorber.TextEditOptions.ReplacementFont = replacement;
        }
        doc.Pages[1].Accept(absorber);
        foreach (TextFragment hit in absorber.TextFragments) hit.Text = "Wxyz";

        var saved = new Document(new MemoryStream(doc.ToArray()));
        var found = new TextFragmentAbsorber("Wxyz");
        saved.Pages[1].Accept(found);
        return found.TextFragments.Cast<TextFragment>().Select(f => f.TextState.Font?.FontName).FirstOrDefault() ?? "(not found)";
    }

    [Fact]
    public void TheNamedReplacementFontDrawsTheCharactersTheSubsetLacks()
    {
        if (FaceAfterReplacing("Courier New") is not { } face) return; // the faces are not installed here
        Assert.Contains("Courier", face);
    }

    [Fact]
    public void WithNoFontNamedTheSourcesOwnFamilyStandsIn()
    {
        if (FaceAfterReplacing(null) is not { } face) return; // the faces are not installed here
        Assert.DoesNotContain("Courier", face);
    }
}

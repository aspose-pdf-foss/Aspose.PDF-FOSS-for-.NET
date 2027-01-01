using System.IO;
using System.Linq;
using Aspose.Pdf;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A fragment joined inline to the one before it in a column: its first word that does not fit the
/// rest of that line goes whole to the next line; it is never broken inside itself.</summary>
public sealed class InlineFragmentFirstWordTests
{
    private static string[] Words(string name, string role)
    {
        using var document = new Document();
        var page = document.Pages.Add();
        var box = new FloatingBox();
        box.ColumnInfo.ColumnCount = 3;
        box.ColumnInfo.ColumnWidths = "100 100 100";
        var first = new TextFragment(name);
        first.TextState.FontSize = 13;
        first.TextState.FontStyle = FontStyles.Bold;
        var joined = new TextFragment(role) { IsInLineParagraph = true };
        joined.TextState.FontSize = 9;
        box.Paragraphs.Add(first);
        box.Paragraphs.Add(joined);
        page.Paragraphs.Add(box);
        var saved = new MemoryStream();
        document.Save(saved);
        saved.Position = 0;
        var absorber = new TextAbsorber();
        new Document(saved).Pages.Accept(absorber);
        return absorber.Text.Split(new[] { ' ', '\r', '\n' }, System.StringSplitOptions.RemoveEmptyEntries);
    }

    [Fact]
    public void AFirstWordThatDoesNotFitMovesWholeToTheNextLine()
    {
        // "JOHN DOE" in bold 13 leaves the 100-point column no room for "Manager" at 9.
        var words = Words("JOHN DOE", "Manager");
        Assert.Equal(new[] { "JOHN", "DOE", "Manager" }, words);
    }

    [Fact]
    public void AFirstWordThatFitsStaysOnTheLineItJoins()
    {
        var words = Words("JO", "Manager");
        Assert.Contains("JOManager", words);
    }
}

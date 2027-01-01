using Aspose.Pdf.Content;
using Aspose.Pdf.Text;

namespace Aspose.Pdf;

public partial class Table
{
    /// <summary>Opens a fill in <paramref name="color"/>. An opaque colour is set as it is; a
    /// translucent one is set inside a saved graphics state under the fill alpha of its own,
    /// registered on the page the grid is built for (a continuation page carries its owner's
    /// states), so the alpha ends with the fill. <see cref="EndFill"/> closes what this opened.</summary>
    private bool BeginFill(ContentStreamBuilder builder, Color color, Page? page = null)
    {
        var alphaPage = page ?? _buildPage;
        var alphaState = _measureOnly || alphaPage is null ? null : TextParagraph.EnsureFillAlphaExtGState(alphaPage, color.AByte);
        if (alphaState is not null) builder.SaveState().SetExtGState(alphaState);
        builder.SetFillColor(color);
        return alphaState is not null;
    }

    /// <summary>Closes a fill <see cref="BeginFill"/> opened.</summary>
    private static void EndFill(ContentStreamBuilder builder, bool translucent)
    {
        if (translucent) builder.RestoreState();
    }
}

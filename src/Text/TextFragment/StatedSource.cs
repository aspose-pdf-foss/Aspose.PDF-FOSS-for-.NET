namespace Aspose.Pdf.Text;

/// <summary>What stands in the page content for a segment that reads as its span's /ActualText.</summary>
/// <param name="Glyphs">The text the span's glyphs decode to: what an edit looks for.</param>
/// <param name="Before">The stated text before the segment's own, which an edit of the glyphs has to write again.</param>
/// <param name="After">The stated text after the segment's own.</param>
internal sealed record StatedSource(string Glyphs, string Before, string After);

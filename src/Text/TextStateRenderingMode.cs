namespace Aspose.Pdf.Text;

public partial class TextState
{
    private TextRenderingMode _renderingMode;

    /// <summary>Text rendering mode (Tr operator). Controls fill / stroke /
    /// clipping behaviour of glyph rendering. Set on text read from a page, the mode is
    /// written to that text's show operators - an invisible layer made visible is drawn.</summary>
    public TextRenderingMode RenderingMode
    {
        get => _renderingMode;
        set
        {
            var changed = _renderingMode != value;
            _renderingMode = value;
            if (changed) WriteRenderingMode(value);
        }
    }

    /// <summary>True when this state is text read from a page (a segment's or a fragment's), whose
    /// settings are written back to that page.</summary>
    private bool FromAPage =>
        !OwnerWrittenByBuilder && (OwnerSegment?.Owner?.SourcePage ?? OwnerFragment?.SourcePage) is not null;

    /// <summary>True when the text this state belongs to was replaced since it was read.</summary>
    private bool ReplacedText => OwnerFragment?.TextReplaced == true || OwnerSegment?.Owner?.TextReplaced == true;

    /// <summary>Record the mode text was read with, or copy one in, without writing it to a page.</summary>
    internal void SetRenderingModeQuiet(TextRenderingMode value) => _renderingMode = value;

    // The mode goes out with the text's own colour before each show operator of the segment (or
    // of every segment of the fragment), the mode in force before it restored after - the same
    // pass a colour change takes, so the text it does not own keeps its mode.
    private void WriteRenderingMode(TextRenderingMode mode)
    {
        if (OwnerWrittenByBuilder) return;
        if (OwnerSegment is { Owner.SourcePage: { } page, Text: { Length: > 0 } text } segment)
        {
            WriteRenderingMode(page, segment, segment.Owner, text, mode);
            return;
        }
        if (OwnerFragment?.SourcePage is not { } fragmentPage) return;
        foreach (var seg in OwnerFragment.Segments)
        {
            if (string.IsNullOrEmpty(seg.Text)) continue;
            seg.TextState.SetRenderingModeQuiet(mode);
            WriteRenderingMode(fragmentPage, seg, OwnerFragment, seg.Text, mode);
        }
    }

    private void WriteRenderingMode(Page page, TextSegment segment, TextFragment? owner, string text, TextRenderingMode mode)
    {
        var colour = segment.TextState.ForegroundColor ?? ForegroundColor ?? Color.Black;
        var y = BaselineOf(segment, owner);
        var x = segment.Position?.XIndent;
        var modifier = new TextStateModifier();
        modifier.ModifyForegroundColor(page, text, colour, y, x, renderingMode: (int)mode);
        // The X anchor missed (the segment starts mid-run, or an edit on its line moved it):
        // the nearest occurrence on the line is the one.
        if (x.HasValue && !modifier.LastForegroundColorApplied)
            modifier.ModifyForegroundColor(page, text, colour, y, x, nearestX: true, renderingMode: (int)mode);
    }

    // The baseline the segment's show operator states: its own, else its seat lifted by the
    // fragment's seat-to-baseline distance, which its font and size share.
    private static double? BaselineOf(TextSegment segment, TextFragment? owner)
    {
        if (segment.BaselinePosition is { } baseline) return baseline.YIndent;
        if (segment.Position is not { } seat) return owner?.PositionOrNull?.YIndent;
        var lift = owner is { BaselinePosition: { } ownerBaseline, PositionOrNull: { } ownerSeat }
            ? ownerBaseline.YIndent - ownerSeat.YIndent : 0;
        return seat.YIndent + lift;
    }
}

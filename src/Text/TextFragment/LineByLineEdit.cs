using System.Collections.Generic;

namespace Aspose.Pdf.Text;

public partial class TextFragment
{
    /// <summary>How far apart, in font sizes, two segments' baselines lie before they are two lines.</summary>
    private const double LineStepInFontSizes = 0.5;

    private static readonly string[] LineBreaks = ["\r\n", "\n", "\r"];

    /// <summary>The fragment's lines once its text was set line by line (see
    /// <see cref="TryReplaceLineByLine"/>): each is a fragment of its own on the page, and a
    /// background given to the whole is drawn behind each.</summary>
    internal List<TextFragment>? LineParts { get; private set; }

    /// <summary>Text with its line breaks taken out: a break has no glyph, and a run that
    /// stays on one line draws what stands on either side of it together.</summary>
    internal static string WithoutLineBreaks(string text)
        => text.IndexOfAny(['\r', '\n']) < 0 ? text : text.Replace("\r", "").Replace("\n", "");

    /// <summary>Set the text of a match that lies on several lines of the page: each line of
    /// the new text is written where the match's own line of that number starts, so the lines
    /// keep their places. Text past the match's last line stays on that line, and a line the
    /// new text does not reach is emptied. False when the match lies on one line (or is not
    /// upright text read left to right), which the single-run edit handles.</summary>
    private bool TryReplaceLineByLine(string value)
    {
        if (SourcePage is null || AttachedSegment is not null || ReadsRightToLeft) return false;
        var lines = SegmentsByLine();
        if (lines is null) return false;

        var texts = LinesOf(value, lines.Count);
        var parts = new List<TextFragment>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var part = LineFragment(lines[i]);
            // The match itself goes on from a line's end to the next line: what stands further along
            // that line is another column, and stays where it is. Only the last line has a rest to move.
            if (i < lines.Count - 1)
                part.ReplaceOptions = new TextReplaceOptions(TextReplaceOptions.ReplaceAdjustment.None);
            part._segments.Clear();
            foreach (var seg in lines[i]) part._segments.Add(seg);
            part._text = string.Concat(lines[i].ConvertAll(seg => seg.Text));
            part.Text = texts[i];
            parts.Add(part);
        }

        _segments.Clear();
        Rectangle? box = null;
        foreach (var part in parts)
        {
            var seg = part._segments[1];
            seg.Rectangle = part._rectangle;
            seg.BaselinePosition = part.BaselinePosition;
            _segments.Add(seg);
            if (part._text.Length == 0 || part._rectangle is not { } r) continue;
            box = box is null
                ? new Rectangle(r.LLX, r.LLY, r.URX, r.URY)
                : new Rectangle(Math.Min(box.LLX, r.LLX), Math.Min(box.LLY, r.LLY),
                    Math.Max(box.URX, r.URX), Math.Max(box.URY, r.URY));
        }
        // Each Add refreshed the text to the plain join; the breaks belong to no segment.
        _text = value;
        if (box is not null) _rectangle = box;
        LineParts = parts;
        return true;
    }

    /// <summary>The new text cut at its line breaks into exactly <paramref name="count"/> lines:
    /// what lies past the last one is joined to it, lines not reached are empty.</summary>
    private static string[] LinesOf(string value, int count)
    {
        var cut = value.Split(LineBreaks, StringSplitOptions.None);
        var lines = new string[count];
        for (var i = 0; i < count; i++)
            lines[i] = i < cut.Length ? cut[i] : string.Empty;
        if (cut.Length > count)
            lines[count - 1] = string.Concat(cut[(count - 1)..]);
        return lines;
    }

    /// <summary>The segments grouped by the line they stand on, in their own order; null when
    /// they stand on one line, the text does not run level, or one of them has no place to tell by.</summary>
    private List<List<TextSegment>>? SegmentsByLine()
    {
        if (_segments.Count < 2 || TextDirX <= 0 || Math.Abs(TextDirY) > 1e-6) return null;
        var lines = new List<List<TextSegment>>();
        double lineY = 0;
        foreach (var seg in _segments)
        {
            if (seg.Position is not { YIndent: var y } || seg.Rectangle is null) return null;
            var step = LineStepInFontSizes * Math.Max(seg.TextState.FontSize, 1);
            if (lines.Count == 0 || Math.Abs(y - lineY) > step)
            {
                lines.Add([]);
                lineY = y;
            }
            lines[^1].Add(seg);
        }
        return lines.Count > 1 ? lines : null;
    }

    /// <summary>The lines a background given to the fragment is drawn behind, each a fragment of
    /// its own: the lines its text was set by, or those its segments stand on; null for a
    /// fragment on one line, whose background is one box.</summary>
    internal List<TextFragment>? BackgroundLines()
    {
        if (LineParts is not null) return LineParts;
        // Segments given grounds of their own are backed one by one, as they were.
        if (TextState.BackgroundColor is not { IsEmpty: false }) return null;
        if (SourcePage is null || AttachedSegment is not null || ReadsRightToLeft) return null;
        return SegmentsByLine()?.ConvertAll(LineFragment);
    }

    /// <summary>One line of the match as a fragment read off the page: its text, its place
    /// and box, and everything an edit of the whole match would go by.</summary>
    private TextFragment LineFragment(List<TextSegment> line)
    {
        var text = new System.Text.StringBuilder();
        double llx = double.MaxValue, lly = double.MaxValue, urx = double.MinValue, ury = double.MinValue;
        foreach (var seg in line)
        {
            text.Append(seg.Text);
            var r = seg.Rectangle!;
            llx = Math.Min(llx, r.LLX); lly = Math.Min(lly, r.LLY);
            urx = Math.Max(urx, r.URX); ury = Math.Max(ury, r.URY);
        }
        var first = line[0].Position!;
        var part = new TextFragment(text.ToString(), new Rectangle(llx, lly, urx, ury), TextState)
        {
            PageIndex = PageIndex,
            Position = new Position(first.XIndent, first.YIndent),
            SourcePage = SourcePage,
            Form = Form,
            SourceXObjStream = SourceXObjStream,
            TextDirX = TextDirX, TextDirY = TextDirY,
            ExtractionCtm = ExtractionCtm,
            ExtractionTmTy = ExtractionTmTy,
            ReplaceOptions = ReplaceOptions,
            DrawnOverFill = DrawnOverFill,
        };
        part._textEditOptions = _textEditOptions;
        return part;
    }
}

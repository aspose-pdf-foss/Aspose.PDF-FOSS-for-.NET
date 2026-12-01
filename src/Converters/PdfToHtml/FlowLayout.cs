namespace Aspose.Pdf.Converters;

public sealed partial class PdfToHtmlConverter
{
    /// <summary>Runs on one baseline farther apart than this many ems are separate pieces of text,
    /// unless a picture stands between them.</summary>
    private const double MaxWordGapEm = 3.0;

    /// <summary>A clear vertical band at least this wide divides blocks into columns.</summary>
    private const double ColumnGutter = 9.0;

    /// <summary>Lines whose pitch is within these shares of the font size follow each other in one paragraph.</summary>
    private const double MinPitchEm = 0.4;

    private const double MaxPitchEm = 1.75;

    private const double SameSizeTolerance = 0.6;

    private const double EdgeTolerance = 1.5;

    private const double IndentEm = 0.8;

    /// <summary>The lines the runs form: runs that share a baseline and follow each other closely.</summary>
    private static List<FlowLine> BuildFlowLines(List<FlowRun> runs, List<FlowBox> obstacles)
    {
        var lines = new List<FlowLine>();
        foreach (var run in runs.OrderBy(r => r.Box.L))
        {
            FlowLine? best = null;
            var bestGap = double.MaxValue;
            foreach (var line in lines)
            {
                var shared = Math.Min(line.Box.T, run.Box.T) - Math.Max(line.Box.B, run.Box.B);
                if (shared < SharedLineShare * Math.Min(line.Box.H, run.Box.H)) continue;
                var gap = run.Box.L - line.Box.R;
                var em = Math.Max(run.Style.Size, line.Runs[^1].Style.Size);
                if (gap > MaxWordGapEm * em && !Bridged(line.Box, run.Box, obstacles)) continue;
                if (Math.Abs(gap) < bestGap) { best = line; bestGap = Math.Abs(gap); }
            }
            if (best is null)
            {
                best = new FlowLine { Box = run.Box };
                lines.Add(best);
            }
            else
            {
                // A raised or lowered run widens its line without moving the line's seat.
                best.Box = run.Script == FlowScript.None && run.Picture is null
                    ? best.Box.Union(run.Box)
                    : new FlowBox(Math.Min(best.Box.L, run.Box.L), best.Box.B, Math.Max(best.Box.R, run.Box.R), best.Box.T);
            }
            best.Runs.Add(run);
        }
        foreach (var line in lines)
        {
            var seated = line.Runs.Where(r => r.Script == FlowScript.None && r.Picture is null).ToList();
            if (seated.Count == 0) seated = line.Runs;
            line.Size = seated.GroupBy(r => r.Style.Size).OrderByDescending(g => g.Sum(r => r.Text.Length)).First().Key;
            line.Bold = seated.Where(r => r.Style.Bold).Sum(r => r.Text.Length) * 2 > seated.Sum(r => r.Text.Length);
        }
        return lines;
    }

    /// <summary>True when a picture fills the gap between a line and the run that follows it.</summary>
    private static bool Bridged(FlowBox line, FlowBox run, List<FlowBox> obstacles)
    {
        foreach (var o in obstacles)
            if (o.L >= line.R - NearPt && o.R <= run.L + NearPt && o.T > Math.Max(line.B, run.B) && o.B < Math.Min(line.T, run.T))
                return true;
        return false;
    }

    /// <summary>Reading order: blocks that a clear vertical band divides are columns, read left to
    /// right; otherwise blocks that share no height are rows, read top to bottom; what is left reads
    /// by top, then left.</summary>
    private static void OrderFlow(List<FlowBlock> items, List<FlowBlock> ordered)
    {
        if (items.Count <= 1)
        {
            ordered.AddRange(items);
            return;
        }
        var columns = new List<List<FlowBlock>>();
        var reach = double.MinValue;
        foreach (var item in items.OrderBy(b => b.Box.L))
        {
            if (columns.Count == 0 || item.Box.L - reach >= ColumnGutter) columns.Add(new List<FlowBlock>());
            columns[^1].Add(item);
            reach = Math.Max(reach, item.Box.R);
        }
        if (columns.Count > 1)
        {
            foreach (var column in columns) OrderFlow(column, ordered);
            return;
        }
        var rows = new List<List<FlowBlock>>();
        var floor = double.MaxValue;
        foreach (var item in items.OrderByDescending(b => b.Box.T))
        {
            var trim = item.Box.H * RowTrimShare;
            if (rows.Count == 0 || item.Box.T - trim <= floor) rows.Add(new List<FlowBlock>());
            rows[^1].Add(item);
            floor = Math.Min(floor, item.Box.B + trim);
        }
        if (rows.Count > 1)
        {
            foreach (var row in rows) OrderFlow(row, ordered);
            return;
        }
        ordered.AddRange(items.OrderByDescending(b => b.Box.T).ThenBy(b => b.Box.L));
    }

    /// <summary>The blocks in reading order with their lines gathered into paragraphs. A picture
    /// that stands beside the lines of a paragraph floats in it instead of breaking it.</summary>
    private static List<FlowBlock> ComposeFlow(List<FlowBlock> leaves, FlowBox container)
    {
        var ordered = new List<FlowBlock>();
        OrderFlow(leaves, ordered);
        var result = new List<FlowBlock>();
        var all = ordered.OfType<FlowLine>().ToList();
        var group = new List<FlowLine>();
        var floats = new List<FlowPicture>();
        void Flush()
        {
            if (group.Count > 0) AddFlowParagraphs(group, floats, container, result, all);
            else foreach (var orphan in floats)
            {
                var alone = new FlowPictureRow { Box = orphan.Box };
                alone.Pictures.Add(orphan);
                result.Add(alone);
            }
            group.Clear();
            floats.Clear();
        }
        for (var i = 0; i < ordered.Count; i++)
        {
            var block = ordered[i];
            var next = i + 1 < ordered.Count ? ordered[i + 1] as FlowLine : null;
            if (block is FlowLine line)
            {
                if (group.Count > 0 && !Continues(group[^1], line)) Flush();
                group.Add(line);
            }
            else if (block is FlowPicture picture && (group.Any(l => Beside(picture, l)) || Beside(picture, next))
                && picture.Box.W < FloatMaxWidthShare * container.W)
            {
                if (group.Count > 0 && !group.Any(l => Beside(picture, l))) Flush();
                picture.Float = picture.Box.CenterX < container.CenterX ? "left" : "right";
                floats.Add(picture);
            }
            else
            {
                Flush();
                if (block is FlowPicture lone && result.Count > 0 && result[^1] is FlowPictureRow row
                    && lone.Box.T > row.Box.B + 1 && lone.Box.B < row.Box.T - 1 && lone.Box.L >= row.Box.R - 1)
                {
                    row.Pictures.Add(lone);
                    row.Box = row.Box.Union(lone.Box);
                }
                else if (block is FlowPicture first)
                {
                    var started = new FlowPictureRow { Box = first.Box };
                    started.Pictures.Add(first);
                    result.Add(started);
                }
                else result.Add(block);
            }
        }
        Flush();
        return result;
    }

    private static bool Beside(FlowPicture picture, FlowLine? line) =>
        line is not null && picture.Box.T > line.Box.B + 1 && picture.Box.B < line.Box.T - 1
        && (picture.Box.L >= line.Box.R - NearPt || picture.Box.R <= line.Box.L + NearPt || line.Box.Holds(picture.Box, picture.Box.H));

    private static bool Continues(FlowLine a, FlowLine b)
    {
        var size = Math.Max(a.Size, b.Size);
        var pitch = a.Box.B - b.Box.B;
        return Math.Abs(a.Size - b.Size) <= SameSizeTolerance && a.Bold == b.Bold
            && pitch > MinPitchEm * size && pitch <= MaxPitchEm * size
            && Math.Min(a.Box.R, b.Box.R) - Math.Max(a.Box.L, b.Box.L) > 0;
    }

    /// <summary>A run of lines of one size and pitch is cut into paragraphs where a line ends
    /// though the next word would have fitted, where a first-line indent opens, and where a list
    /// marker begins a line. Lines centred on one axis stay one paragraph of broken lines.</summary>
    private static void AddFlowParagraphs(List<FlowLine> group, List<FlowPicture> floats, FlowBox container, List<FlowBlock> result,
        List<FlowLine> all)
    {
        var left = group.Min(l => l.Box.L);
        // The edge the lines could have run to: the farthest any line of this size reaches in the same column.
        var right = group.Max(l => l.Box.R);
        var span = right;
        foreach (var other in all)
            if (Math.Abs(other.Size - group[0].Size) <= SameSizeTolerance && other.Box.L < span && other.Box.R > left)
                right = Math.Max(right, other.Box.R);
        var paragraphs = new List<FlowParagraph>();
        var centred = group.Count >= 2 && group.All(l => Math.Abs(l.Box.CenterX - group[0].Box.CenterX) <= CentreAxisTolerancePt)
            && group.Max(l => l.Box.L) - left > RaggedLeftPt;
        FlowParagraph? current = null;
        for (var i = 0; i < group.Count; i++)
        {
            var line = group[i];
            if (current is not null && !centred)
            {
                var prev = group[i - 1];
                var em = line.Size;
                var opensIndent = line.Box.L > prev.Box.L + IndentEm * em && current.Lines.Count > 1;
                var endedEarly = prev.Box.R + FirstWordWidth(line) < right - EarlyEndEm * em && !Blocked(prev, floats, right);
                if (opensIndent || endedEarly || StartsWithListMarker(line)) current = null;
            }
            if (current is null)
            {
                current = new FlowParagraph();
                paragraphs.Add(current);
            }
            current.Lines.Add(line);
        }
        foreach (var paragraph in paragraphs)
        {
            FinishFlowParagraph(paragraph, container, centred);
            result.Add(paragraph);
        }
        foreach (var picture in floats)
        {
            var host = paragraphs.FirstOrDefault(p => p.Box.B < picture.Box.T) ?? paragraphs[^1];
            host.Floats.Add(picture);
        }
    }

    /// <summary>True when a floating picture, not the paragraph's edge, ends the line.</summary>
    private static bool Blocked(FlowLine line, List<FlowPicture> floats, double right)
    {
        foreach (var picture in floats)
            if (picture.Box.T > line.Box.B && picture.Box.B < line.Box.T && picture.Box.L >= line.Box.R - NearPt && picture.Box.L < right)
                return true;
        return false;
    }

    private static double FirstWordWidth(FlowLine line)
    {
        var text = line.Text.Trim();
        if (text.Length == 0) return 0;
        var space = text.IndexOf(' ');
        var word = space < 0 ? text.Length : space;
        return line.Box.W * word / text.Length;
    }

    private static bool StartsWithListMarker(FlowLine line)
    {
        var text = line.Text.TrimStart();
        if (text.Length < 2) return false;
        if (text[0] >= SymbolBulletFirst && text[0] <= SymbolBulletLast) return true;
        if (text[0] is '•' or '·' or '' or '▪' or '●' or '○' or '◦' or '–' or '—')
            return true;
        // A number, or numbers joined by points, closed by a point or a bracket: "1.", "2)", "1.1.1.".
        var at = 0;
        var groups = 0;
        while (at < text.Length)
        {
            var digits = 0;
            while (at + digits < text.Length && char.IsDigit(text[at + digits])) digits++;
            if (digits is 0 or > MaxMarkerDigits || at + digits >= text.Length) break;
            var closer = text[at + digits];
            if (closer == ')' && groups == 0) return true;
            if (closer != '.') break;
            at += digits + 1;
            groups++;
        }
        return groups > 0 && at < text.Length && !char.IsDigit(text[at]);
    }

    private static void FinishFlowParagraph(FlowParagraph p, FlowBox container, bool centred)
    {
        var lines = p.Lines;
        var box = lines[0].Box;
        foreach (var line in lines) box = box.Union(line.Box);
        p.Box = box;
        var size = lines[0].Size;
        if (lines.Count >= 2)
            p.LineHeight = Math.Round((lines[0].Box.B - lines[^1].Box.B) / (lines.Count - 1) / Math.Max(1, size), CssDecimals);
        var bodyLeft = lines.Count >= 2 ? lines.Skip(1).Min(l => l.Box.L) : box.L;
        if (centred)
        {
            p.Align = FlowAlign.Center;
            p.BreakLines = true;
            return;
        }
        if (lines.Count == 1)
        {
            var slack = Math.Max(AxisSlackPt, AxisSlackShare * container.W);
            if (Math.Abs(box.CenterX - container.CenterX) <= slack && box.L - container.L > CentredMinMarginPt) p.Align = FlowAlign.Center;
            else if (container.R - box.R <= AxisSlackPt && box.L - container.L > RightAlignedMinIndentShare * container.W) p.Align = FlowAlign.Right;
        }
        else
        {
            var rightsEqual = lines.All(l => Math.Abs(l.Box.R - box.R) <= EdgeTolerance);
            var leftsEqual = lines.Skip(1).All(l => Math.Abs(l.Box.L - bodyLeft) <= EdgeTolerance);
            var fullButLast = lines.Take(lines.Count - 1).All(l => Math.Abs(l.Box.R - box.R) <= EdgeTolerance);
            if (rightsEqual && !lines.All(l => Math.Abs(l.Box.L - box.L) <= EdgeTolerance)) p.Align = FlowAlign.Right;
            else if (leftsEqual && fullButLast && (lines.Count >= JustifyMinLines || Math.Abs(container.R - box.R) <= AxisSlackPt)) p.Align = FlowAlign.Justify;
        }
        if (p.Align is FlowAlign.Left or FlowAlign.Justify)
        {
            if (bodyLeft - container.L > EdgeTolerance) p.MarginLeft = Math.Round(bodyLeft - container.L, 1);
            if (lines.Count >= 2 && Math.Abs(lines[0].Box.L - bodyLeft) > EdgeTolerance)
                p.Indent = Math.Round(lines[0].Box.L - bodyLeft, 1);
        }
    }
}

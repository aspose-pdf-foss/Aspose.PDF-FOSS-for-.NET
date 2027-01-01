using System;
using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // A line stands inside a box that holds it to within this many points.
    private const double CoverTolerance = 0.5;

    /// <summary>Text a box filled after it covers is no text of the page: a page made over an older one - a heading
    /// painted, then a white box over it and the new page's picture - shows none of it, and read as the page's text the
    /// heading stood in the document a reader of the page never saw it in. A line is covered when a box filled with
    /// opaque paint (<see cref="ContentOp.Covers"/>) holds the whole of it and every show of the line is painted before
    /// that box; it stays among the page's lines marked as a layout artifact, so its shows are - no running line of the
    /// page's, wherever on it the line stands. Text shown again over the box
    /// is on the line too, and keeps it.</summary>
    private static void MarkCovered(PageWork pw, List<Line> rows)
    {
        var covers = Enumerable.Range(0, pw.Ops.Count).Where(i => pw.Ops[i].Covers is not null).ToList();
        if (covers.Count == 0) return;
        List<Line>? under = null;
        foreach (var line in rows)
        {
            if (line.Running != 0 || line.Frags.Count == 0) continue;
            // (the last box holding the line: what is shown after it is seen)
            var held = covers.FindLastIndex(i => Holds(pw.Ops[i].Covers!, line));
            if (held < 0) continue;
            var last = covers[held];
            var shows = Enumerable.Range(0, pw.Ops.Count)
                .Where(i => pw.Ops[i].Kind == ContentOpKind.TextShow && !string.IsNullOrWhiteSpace(pw.Ops[i].Text) && LineOf(rows, pw.Ops[i]) == line).ToList();
            if (shows.Count > 0 && shows[^1] < last) (under ??= []).Add(line);
        }
        foreach (var line in under ?? [])
        {
            line.Running = ContentMarker.LayoutArtifact;
            line.Covered = true;
        }
    }

    /// <summary>Text shown wholly outside the box its content is clipped to is no text of the page: a page placed
    /// into another - a sheet set into a publication's page - brings its own head and number along, drawn above and
    /// under the box the placing clips it to, and the outer page draws its own; read as text the inner number stood
    /// beside the page's ("6.6" by "6.7"). The piece such a show drew is taken out of its line - what else stands on
    /// the line, the outer page's own head set where the placed page's stood, is seen and stays. A line clipped away
    /// whole garbles no seen line and is left as it is read.</summary>
    // Text is clipped away when it stands this share of its size clear of the box its content is clipped to.
    private const double ClearOfClipEms = 0.5;
    // A placed page's clip takes at least this share of the page's width and of its height.
    private const double PageClipShare = 0.75;

    private static void MarkClippedAway(PageWork pw, List<Line> rows)
    {
        // (well outside: a line the clip cuts through, or one standing a point or two past its edge - a table's row
        // straddling two pages, shown on both - is read where it is seen, see TextClip)
        static bool Outside(ContentOp op) => op.Clip is { } clip && ClearOfClipEms * op.Size is var clear
            && (op.Y >= clip.URY + clear || op.Y + op.Size <= clip.LLY - clear || Math.Min(op.X0, op.X1) >= clip.URX + clear || Math.Max(op.X0, op.X1) <= clip.LLX - clear);
        // (the clip of a page placed whole: a box taking most of the page each way - a cell's or a panel's clip cuts
        // its own content, and what stands past it is another matter)
        var sheet = pw.Page.CropBox;
        bool OfThePage(Rectangle clip) => clip.Width >= PageClipShare * sheet.Width && clip.Height >= PageClipShare * sheet.Height;
        var clipped = new List<(Line Line, double From, double To, double Base)>();
        foreach (var op in pw.Ops.Where(op => op.Kind == ContentOpKind.TextShow && !string.IsNullOrWhiteSpace(op.Text) && Outside(op) && OfThePage(op.Clip!)))
        {
            if (LineOf(rows, op) is { Running: 0 } line) clipped.Add((line, Math.Min(op.X0, op.X1), Math.Max(op.X0, op.X1), op.Y));
        }
        foreach (var line in clipped.GroupBy(c => c.Line))
        {
            var frags = line.Key.Frags;
            var hidden = Enumerable.Range(0, frags.Count)
                // (a show of words set far apart is read as several pieces: each stands within the show's run)
                .Where(k => line.Any(c => frags[k].X >= c.From - FragmentMatch && frags[k].X <= c.To + FragmentMatch && Math.Abs(frags[k].Base - c.Base) <= FragmentMatch)).ToList();
            // (a line that is clipped away whole stands in no seen line's way and is read as before)
            if (hidden.Count == 0 || !Enumerable.Range(0, frags.Count).Any(k => !hidden.Contains(k) && !string.IsNullOrWhiteSpace(frags[k].Text))) continue;
            for (var k = hidden.Count - 1; k >= 0; k--) frags.RemoveAt(hidden[k]);
            line.Key.MinX = frags.Min(f => f.X);
        }
    }

    // A page is searched for hidden pictures while its pictures times its covers stay within this.
    private const long MaxHiddenPairs = 100_000;

    /// <summary>A picture hidden whole by what the page paints after it is no figure of the page: a page made over an
    /// older one leaves the old footer's picture under the new band and the white box painted over the rest of it, and
    /// read as a figure it stood in the document where a reader of the page sees none. The boxes filled with opaque
    /// paint (<see cref="ContentOp.Covers"/>) and the pictures painted whole (<see cref="ContentOp.Hides"/>) after the
    /// picture are taken together: no part of what the picture shows is left between them. It is marked as a layout
    /// artifact, as text so covered is.</summary>
    private static void MarkHiddenPictures(List<ContentOp> ops)
    {
        var covers = Enumerable.Range(0, ops.Count).Where(i => (ops[i].Covers ?? ops[i].Hides) is not null).ToList();
        if (covers.Count == 0) return;
        // (a page drawn in thousands of pictures and boxes - a map's tiles, a plan - is no page made over an older one)
        if ((long)covers.Count * ops.Count(o => o.Kind is ContentOpKind.Image or ContentOpKind.InlineImage) > MaxHiddenPairs) return;
        // (the box round every cover from each one on: a picture reaching out of it is hidden by none of them)
        var reach = new Rectangle[covers.Count];
        for (var k = covers.Count - 1; k >= 0; k--)
        {
            var box = (ops[covers[k]].Covers ?? ops[covers[k]].Hides)!;
            reach[k] = k == covers.Count - 1 ? box
                : new Rectangle(Math.Min(box.LLX, reach[k + 1].LLX), Math.Min(box.LLY, reach[k + 1].LLY), Math.Max(box.URX, reach[k + 1].URX), Math.Max(box.URY, reach[k + 1].URY));
        }
        var next = 0;
        for (var i = 0; i < covers[^1]; i++)
        {
            while (covers[next] <= i) next++;
            var op = ops[i];
            if (op.Kind is not (ContentOpKind.Image or ContentOpKind.InlineImage)) continue;
            var shown = ShownPart(op);
            if (shown.Width <= 0 || shown.Height <= 0 || !Within(shown, reach[next])) continue;
            var over = covers.Skip(next).Select(j => (ops[j].Covers ?? ops[j].Hides)!)
                .Where(box => box.URX > shown.LLX && box.LLX < shown.URX && box.URY > shown.LLY && box.LLY < shown.URY).ToList();
            op.Hidden = over.Count > 0 && CoveredWhole(shown, over);
        }
    }

    /// <summary>Whether an area lies within a box, to within <see cref="CoverTolerance"/>.</summary>
    private static bool Within(Rectangle area, Rectangle box)
        => area.LLX >= box.LLX - CoverTolerance && area.URX <= box.URX + CoverTolerance
           && area.LLY >= box.LLY - CoverTolerance && area.URY <= box.URY + CoverTolerance;

    /// <summary>What a picture shows of its box: the part its clip lets through.</summary>
    private static Rectangle ShownPart(ContentOp op)
        => op.Clip is { } clip
            ? new Rectangle(Math.Max(op.Llx, clip.LLX), Math.Max(op.Lly, clip.LLY), Math.Min(op.Urx, clip.URX), Math.Min(op.Ury, clip.URY))
            : new Rectangle(op.Llx, op.Lly, op.Urx, op.Ury);

    /// <summary>Whether boxes cover the whole of <paramref name="area"/> between them (to within
    /// <see cref="CoverTolerance"/>): every cell of the grid their edges cut the area into lies in one of them. Boxes
    /// whose parts within the area do not add up to it cover it in no way (the marks painted over a scanned page).</summary>
    private static bool CoveredWhole(Rectangle area, List<Rectangle> boxes)
    {
        var within = boxes.Sum(b => Math.Max(0, Math.Min(b.URX, area.URX) - Math.Max(b.LLX, area.LLX)) * Math.Max(0, Math.Min(b.URY, area.URY) - Math.Max(b.LLY, area.LLY)));
        if (within < (area.Width - 2 * CoverTolerance) * (area.Height - 2 * CoverTolerance)) return false;
        var xs = Cuts(area.LLX + CoverTolerance, area.URX - CoverTolerance, boxes.SelectMany(b => new[] { b.LLX, b.URX }));
        var ys = Cuts(area.LLY + CoverTolerance, area.URY - CoverTolerance, boxes.SelectMany(b => new[] { b.LLY, b.URY }));
        for (var c = 0; c + 1 < xs.Count; c++)
            for (var r = 0; r + 1 < ys.Count; r++)
            {
                double x = (xs[c] + xs[c + 1]) / 2, y = (ys[r] + ys[r + 1]) / 2;
                if (!boxes.Any(b => x >= b.LLX && x <= b.URX && y >= b.LLY && y <= b.URY)) return false;
            }
        return true;
    }

    /// <summary>The ends of a span and the <paramref name="edges"/> falling within it, in order.</summary>
    private static List<double> Cuts(double from, double to, IEnumerable<double> edges)
        => edges.Where(e => e > from && e < to).Append(from).Append(to).Distinct().OrderBy(e => e).ToList();

    /// <summary>Whether a box holds the whole of a line: every fragment of it, from its foot to its size above it.</summary>
    private static bool Holds(Rectangle box, Line line)
        => line.MinX >= box.LLX - CoverTolerance && line.Frags.Max(f => f.R) <= box.URX + CoverTolerance
           && line.Frags.Min(f => f.Y) >= box.LLY - CoverTolerance && line.Frags.Max(f => f.Y + f.Size) <= box.URY + CoverTolerance;
}

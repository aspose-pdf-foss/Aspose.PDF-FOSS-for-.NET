using System;
using System.Collections.Generic;
using System.Text;

namespace Aspose.Pdf.Converters;

// The grid containers of the column claim: a container of display grid seats its items in the
// columns its grid-template-columns lists, row after row in document order, as CSS Grid's auto
// placement does - each column as wide as its track sizes, the free width going to the fr tracks
// or, where there is none, to the auto tracks, and each row as tall as its tallest item.
internal static partial class HtmlToPdfConverter
{
    private const int FbGridMaxRepeat = 1000;                 // a repeat() count beyond any page's columns

    /// <summary>A column track: a fixed size in pt, a share of the free width (fr) or sized by its items (auto).</summary>
    private sealed class FbGridTrack
    {
#pragma warning disable S3218 // data-only nested type: its members are always reached through an instance
        public double Fixed = -1;                             // a length (the max of a minmax); -1 when none
        public double Fr;                                     // the flex factor of an fr track
        public double Base, Limit;                            // the sizes the items ask for: least and most
        public double Size;
        public bool Auto => Fixed < 0 && Fr <= 0;
#pragma warning restore S3218
    }

    private static bool FbIsGridBox(HtmlNode el, FbBoxProps p) => p.Display is "grid" or "inline-grid" && el.Tag.Length > 0;

    /// <summary>Does the container lay its items out in two columns or more?</summary>
    private static bool FbIsGridRow(FbState fb, HtmlNode el) =>
        FbDisplayOf(fb, el) is "grid" or "inline-grid" && FbGridTrackList(FbDecl(fb, el, "grid-template-columns")).Count >= FbMinRowSiblings;

    /// <summary>The track sizes of grid-template-columns as written, a repeat() unrolled (an
    /// auto-fill or auto-fit count of one: the claim lays out no repeat it cannot count).</summary>
    private static List<string> FbGridTrackList(string? value)
    {
        var tracks = new List<string>();
        var v = (value ?? "").Trim();
        if (v.Length == 0 || v.Equals("none", StringComparison.OrdinalIgnoreCase)) return tracks;
        foreach (var token in FbGridTokens(v))
        {
            if (token.StartsWith('[')) continue;                // a line name
            if (!token.StartsWith("repeat(", StringComparison.OrdinalIgnoreCase) || !token.EndsWith(')'))
            {
                tracks.Add(token);
                continue;
            }
            var inner = token[7..^1];
            var comma = inner.IndexOf(',');
            if (comma < 0) continue;
            var count = int.TryParse(inner[..comma].Trim(), out var n) ? Math.Max(1, Math.Min(n, FbGridMaxRepeat)) : 1;
            var unit = FbGridTrackList(inner[(comma + 1)..]);
            for (var i = 0; i < count; i++) tracks.AddRange(unit);
        }
        return tracks;
    }

    /// <summary>The space-separated tokens of a track list, a parenthesised or bracketed group kept whole.</summary>
    private static List<string> FbGridTokens(string v)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();
        var depth = 0;
        foreach (var ch in v)
        {
            if (ch is '(' or '[') depth++;
            else if (ch is ')' or ']') depth = Math.Max(0, depth - 1);
            if (char.IsWhiteSpace(ch) && depth == 0)
            {
                if (sb.Length > 0) { tokens.Add(sb.ToString()); sb.Clear(); }
                continue;
            }
            sb.Append(ch);
        }
        if (sb.Length > 0) tokens.Add(sb.ToString());
        return tokens;
    }

    /// <summary>One track's sizing function: a length (a percentage of the container's width), an fr
    /// share, or auto (min-content, max-content, fit-content and a minmax to one of them alike).</summary>
    private static FbGridTrack FbGridTrackOf(string token, double cw, double emPx, bool trial)
    {
        var t = token.Trim().ToLowerInvariant();
        if (t.StartsWith("minmax(", StringComparison.Ordinal) && t.EndsWith(')'))
        {
            var parts = t[7..^1].Split(',');
            if (parts.Length == 2)
            {
                var max = FbGridTrackOf(parts[1], cw, emPx, trial);
                if (max.Fr > 0 || max.Fixed >= 0) return max;
                return FbGridTrackOf(parts[0], cw, emPx, trial);
            }
        }
        if (t.EndsWith("fr", StringComparison.Ordinal) && FbNumber(t[..^2]) is { } fr) return new FbGridTrack { Fr = Math.Max(0, fr) };
        // (a percentage track of a container measured for its own width is auto, as CSS resolves it)
        if (t.EndsWith('%') && trial) return new FbGridTrack();
        if (FbSizePt(t, cw, emPx) is { } pt) return new FbGridTrack { Fixed = Math.Max(0, pt) };
        return new FbGridTrack();
    }

    /// <summary>A grid gap of the container in pt: the standard longhands and shorthand, else the
    /// grid-prefixed spellings they replaced.</summary>
    private static double FbGridGapPt(FbState fb, HtmlNode el, bool column, double emPx)
    {
        var gap = FbGapPt(fb, el, column, emPx);
        if (gap > 0) return gap;
        var v = FbDecl(fb, el, column ? "grid-column-gap" : "grid-row-gap");
        if (string.IsNullOrEmpty(v))
        {
            var parts = (FbDecl(fb, el, "grid-gap") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return 0;
            v = column && parts.Length > 1 ? parts[1] : parts[0];
        }
        return Math.Max(0, FbSizePt(v, 0, emPx) ?? 0);
    }

    /// <summary>Lay a grid container's items out: the items fill the template's columns row by row,
    /// each column sized from its track (the auto tracks between their items' narrowest and widest
    /// content), each row as tall as its tallest item.</summary>
    private static void FbLayoutGrid(FbState fb, FbBox box, HtmlNode el, FbStyle st, double cx, double cw, ref double cursor)
    {
        var items = FbFlexItems(fb, box, el, st, cw);
        var trial = FbIsTrialWidth(cw);
        var list = FbGridTrackList(FbDecl(fb, el, "grid-template-columns"));
        if (list.Count == 0) list.Add("auto");
        var tracks = list.ConvertAll(t => FbGridTrackOf(t, cw, st.Px, trial));
        var gap = FbGridGapPt(fb, el, column: true, st.Px);
        var rowGap = FbGridGapPt(fb, el, column: false, st.Px);
        for (var i = 0; i < items.Count; i++)
        {
            var it = items[i];
            var track = tracks[i % tracks.Count];
            var chrome = it.P.ChromeH + it.P.Margin.H;
            var max = (it.WidthDeclared ? it.P.WidthPt : FbMaxContent(fb, it.Node, it.St, it.P)) + chrome;
            var min = (it.WidthDeclared ? it.P.WidthPt : Math.Min(max - chrome, FbMinContent(fb, it.Node, it.St, it.P))) + chrome;
            track.Base = Math.Max(track.Base, min);
            track.Limit = Math.Max(track.Limit, max);
        }
        FbSizeGridTracks(fb, el, tracks, trial ? double.PositiveInfinity : cw - gap * (tracks.Count - 1));
        var align = (FbDecl(fb, el, "align-items") ?? "stretch").Trim().ToLowerInvariant();
        for (var row = 0; row * tracks.Count < items.Count; row++)
        {
            if (row > 0) cursor += rowGap;
            var line = items.GetRange(row * tracks.Count, Math.Min(tracks.Count, items.Count - row * tracks.Count));
            cursor += FbPlaceGridRow(fb, box, line, tracks, cx, cursor, gap, align);
        }
    }

    /// <summary>Seat one grid row: each item at its column's left edge, as wide as the track (an
    /// item of a declared width keeps it, at the track's start); the row is as tall as its tallest
    /// item, an item of automatic height stretching to it unless the alignment says otherwise.</summary>
    private static double FbPlaceGridRow(FbState fb, FbBox box, List<FbRowItem> line, List<FbGridTrack> tracks, double x0, double top, double gap, string align)
    {
        var start = box.Kids.Count;
        var height = 0.0;
        var x = x0;
        for (var i = 0; i < line.Count; i++)
        {
            var it = line[i];
            if (!it.WidthDeclared) it.ContentW = Math.Max(0, tracks[i].Size - it.P.ChromeH - it.P.Margin.H);
            height = Math.Max(height, FbPlaceRow(fb, box, new List<FbRowItem> { it }, x, top, 0, "start"));
            x += tracks[i].Size + gap;
        }
        for (var k = start; k < box.Kids.Count; k++)
        {
            var kid = box.Kids[k];
            var slack = height - kid.OuterH;
            if (slack <= FbEpsilon) continue;
            if (align is "stretch" or "normal") { if (kid.P.HeightAuto && !kid.IsTable) kid.H += slack; }
            else if (align == "center") FbShift(kid, 0, slack / 2);
            else if (align == "end") FbShift(kid, 0, slack);
        }
        return height;
    }

    /// <summary>Size the column tracks into the free width: the fixed tracks hold, the auto tracks
    /// start at their items' narrowest content and grow toward their widest, the fr tracks share
    /// what is left by their factors (none: the auto tracks stretch over it); a width measure
    /// (infinite free width) takes each auto track at its widest.</summary>
    private static void FbSizeGridTracks(FbState fb, HtmlNode el, List<FbGridTrack> tracks, double free)
    {
        foreach (var t in tracks)
        {
            t.Size = t.Fixed >= 0 ? t.Fixed : t.Base;
            if (t.Auto) t.Limit = Math.Max(t.Limit, t.Base);
        }
        if (double.IsPositiveInfinity(free))
        {
            foreach (var t in tracks.FindAll(t => !(t.Fixed >= 0))) t.Size = fb.minContentTrial ? t.Base : Math.Max(t.Base, t.Limit);
            return;
        }
        var left = free;
        foreach (var t in tracks) left -= t.Size;
        // the auto tracks grow toward their widest content, equally, each frozen at its limit
        var growing = tracks.FindAll(t => t.Auto && t.Limit > t.Size + FbEpsilon);
        while (left > FbEpsilon && growing.Count > 0)
        {
            var share = left / growing.Count;
            var step = share;
            foreach (var t in growing) step = Math.Min(step, t.Limit - t.Size);
            foreach (var t in growing) t.Size += step;
            left -= step * growing.Count;
            growing.RemoveAll(t => t.Limit <= t.Size + FbEpsilon);
        }
        if (left <= FbEpsilon || fb.minContentTrial) return;
        var flex = tracks.FindAll(t => t.Fr > 0);
        if (flex.Count > 0)
        {
            // the free width at one fr: a track whose base outgrows its share keeps its base and leaves the share
            var pool = left;
            foreach (var t in flex) pool += t.Size;
            var inflexible = new HashSet<FbGridTrack>();
            for (var pass = 0; pass < flex.Count; pass++)
            {
                var frSum = 0.0;
                var space = pool;
                foreach (var t in flex) if (inflexible.Contains(t)) space -= t.Size; else frSum += t.Fr;
                var unit = space / Math.Max(1, frSum);
                var settled = true;
                foreach (var t in flex)
                    if (!inflexible.Contains(t) && t.Base > unit * t.Fr + FbEpsilon) { inflexible.Add(t); settled = false; }
                if (!settled) continue;
                foreach (var t in flex) if (!inflexible.Contains(t)) t.Size = unit * t.Fr;
                break;
            }
            return;
        }
        var justify = (FbDecl(fb, el, "justify-content") ?? "normal").Trim().ToLowerInvariant();
        var autos = tracks.FindAll(t => t.Auto);
        if (justify is "normal" or "stretch" && autos.Count > 0)
            foreach (var t in autos) t.Size += left / autos.Count;
    }
}

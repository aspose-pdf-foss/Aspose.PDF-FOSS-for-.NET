namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // A piece fits the gap of a line when the gap is no more than this share of the line's size wider than the piece,
    // and its ends stand within this (points) of the gap's.
    private const double SnugGapEms = 1.0;
    private const double GapEndSlack = 1.0;
    // The line's text stands within the piece's height: the piece's foot at least this (points) under the line's - a
    // word set larger on the line's own foot is a word of another size, read as it stands - and its top over this
    // share of the line's size.
    private const double GapFootUnder = 2.0;
    private const double GapLevelShare = 0.9;

    /// <summary>A piece set larger than a line of text, on a foot of its own a little under the line's, that stands in a
    /// gap the line's words leave for it - a chart's sign between "cable," and ", joining:" - or after words of the
    /// line right before those that follow it, is a piece of that line: the words were set round it. Read on its own foot it was a line in a larger size, a heading between the halves
    /// of a sentence, or it stood with what else is set on that lower foot - the position beside the entry.</summary>
    private static List<Line> PiecesInTheirGaps(List<Line> lines)
    {
        foreach (var own in lines.ToList())
            foreach (var piece in own.Frags.ToList())
            {
                var host = lines.FirstOrDefault(h => !ReferenceEquals(h, own) && h.Frags.Count >= 2 && piece.Size > h.Size
                                                     && piece.Y <= h.Y - GapFootUnder && piece.Y + piece.Size >= h.Y + GapLevelShare * h.Size
                                                     && Enumerable.Range(1, h.Frags.Count - 1).Any(k => h.Frags[k - 1].R <= piece.X + GapEndSlack
                                                         && h.Frags[k].X >= piece.R - GapEndSlack
                                                         // (or the words after it start where it ends: a sign before its name, set
                                                         // in after the entry's action)
                                                         && (h.Frags[k].X - h.Frags[k - 1].R - (piece.R - piece.X) <= SnugGapEms * h.Size
                                                             || h.Frags[k].X - piece.R <= GapEndSlack)));
                if (host is null) continue;
                host.Frags.Insert(host.Frags.FindIndex(f => f.X >= piece.R - GapEndSlack), piece);
                own.Frags.Remove(piece);
                // (what else stands on the piece's foot past the line's end - the position beside the entry - is level with
                // the piece, and so with the line the piece is of: it ends that line)
                var end = host.Frags.Max(f => f.R);
                if (own.Frags.Count > 0 && own.Frags.All(f => f.X >= end))
                {
                    host.Frags.AddRange(own.Frags.OrderBy(f => f.X));
                    own.Frags.Clear();
                }
                if (own.Frags.Count == 0) lines.Remove(own);
                else own.MinX = own.Frags.Min(f => f.X);
            }
        return lines;
    }
}

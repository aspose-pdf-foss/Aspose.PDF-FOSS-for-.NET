using System;
using System.Collections.Generic;

namespace Aspose.Pdf.Tagged;

/// <summary>Finds the glyphs a content stream shows a second time where they already stand, each show cut by its clip.
/// A page drawn in strips shows a glyph lying across a strip's edge once in each strip, each time clipped to its
/// strip: two shows of one glyph, read as one. The repeat is a string of that one glyph, or the first glyph of a
/// longer string; the glyph it repeats is a string of one glyph too, or opens or ends a longer one - a glyph shown
/// alone under its clip on one side at least, where the other may stand in a string drawn whole. A text drawn
/// twice whole, one layer over the other with no clip through it, is two layers and stays so.</summary>
internal sealed class RepeatedGlyphs
{
    // A glyph shown again stands within this share of its size of the first show, along the line and across it
    // (each strip places its text afresh, a twentieth of the size off at most; the narrowest letter is twice as wide).
    private const double SamePlaceEms = 0.1;
    // ... set in the same size, give or take this share.
    private const double SameSizeShare = 0.02;

    // The strings shown so far, by baseline, and those of them a clip's side cuts.
    private readonly Dictionary<long, List<MarkedContentScan.Piece>> _byBaseline = new();
    private readonly HashSet<MarkedContentScan.Piece> _cut = new();
    // The clip's left and right sides, as q saved them and as they are.
    private readonly Stack<(double Left, double Right)> _saved = new();
    private (double Left, double Right) _clip = (double.NegativeInfinity, double.PositiveInfinity);

    /// <summary>q: the clip is saved.</summary>
    public void Save() => _saved.Push(_clip);

    /// <summary>Q: the clip is what it was at the matching q.</summary>
    public void Restore()
    {
        if (_saved.Count > 0) _clip = _saved.Pop();
    }

    /// <summary>W: the clip is narrowed to a path reaching from <paramref name="left"/> to <paramref name="right"/>.</summary>
    public void Clip(double left, double right) => _clip = (Math.Max(_clip.Left, left), Math.Min(_clip.Right, right));

    /// <summary>Takes the repeated glyph off <paramref name="piece"/>, a string just shown from its start to its end:
    /// false when nothing of it is left to read.</summary>
    public bool Keep(MarkedContentScan.Piece piece)
    {
        var text = piece.Text;
        // (a side of the clip stands in the string, or at its very end: the string is drawn up to the strip's edge)
        var touch = SamePlaceEms * piece.Size;
        var cut = _clip.Left >= piece.X0 - touch && _clip.Left <= piece.X1 + touch || _clip.Right >= piece.X0 - touch && _clip.Right <= piece.X1 + touch;
        if (text.Length == 0 || piece.Angle != 0) return true;
        if (cut) _cut.Add(piece);
        foreach (var earlier in Near(piece))
        {
            // (one of the two shows is a glyph alone under a clip that cuts it; its twin may open or end a string drawn whole)
            var clipped = cut && text.Length == 1 || earlier.Text.Length == 1 && _cut.Contains(earlier);
            if (!clipped || !SameSetting(earlier, piece)) continue;
            var reach = SamePlaceEms * piece.Size;
            var sameStart = Math.Abs(earlier.X0 - piece.X0) <= reach;
            if (text.Length == 1)
            {
                // The one glyph already opens a string there, or ends one where this show ends.
                var opens = sameStart && earlier.Text[0] == text[0];
                var ends = earlier.Text.Length > 1 && earlier.Text[^1] == text[0] && Math.Abs(earlier.X1 - piece.X1) <= reach;
                if (opens || ends) return false;
            }
            else if (sameStart && earlier.Text.Length == 1 && earlier.Text[0] == text[0])
            {
                // The string opens with the glyph shown alone before it: it starts after that glyph.
                piece.Text = text.Substring(1);
                piece.X0 = Math.Min(earlier.X1, piece.X1);
                break;
            }
        }
        Bucket(Key(piece.Y)).Add(piece);
        return true;
    }

    private static bool SameSetting(MarkedContentScan.Piece a, MarkedContentScan.Piece b)
        => ReferenceEquals(a.FontDict, b.FontDict) && a.Angle == b.Angle
           && Math.Abs(a.Size - b.Size) <= SameSizeShare * b.Size && Math.Abs(a.Y - b.Y) <= SamePlaceEms * b.Size;

    private static long Key(double y) => (long)Math.Floor(y);

    private List<MarkedContentScan.Piece> Bucket(long key)
    {
        if (!_byBaseline.TryGetValue(key, out var list)) _byBaseline[key] = list = new List<MarkedContentScan.Piece>();
        return list;
    }

    private IEnumerable<MarkedContentScan.Piece> Near(MarkedContentScan.Piece piece)
    {
        var key = Key(piece.Y);
        for (var k = key - 1; k <= key + 1; k++)
            if (_byBaseline.TryGetValue(k, out var list))
                foreach (var earlier in list) yield return earlier;
    }
}

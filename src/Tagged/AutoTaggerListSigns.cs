using System;
using System.Collections.Generic;
using System.Linq;

namespace Aspose.Pdf.Tagged;

internal static partial class AutoTagger
{
    // A sign of a face of signs marks list items when it opens this many lines or more.
    private const int MinListSigns = 3;
    // The item's text stands at least this many of the line's size after its sign.
    private const double ListSignGapEms = 0.5;
    // What such a sign is read as: a bullet.
    private const string ListSign = "•";

    /// <summary>Reads the list sign of a face of signs as a bullet. A face made for signs draws its bullet under the code
    /// of a small letter, and says no more of it: read as written, every item of a list opens with that letter
    /// ("v") and is no item but a line of its paragraph. Such a face sets no word anywhere in the document - each of
    /// its strings is one character - and its sign opens lines, the text standing off it, wherever most of its uses
    /// are. The sign is read as a bullet (the line is marked, so its label says what the sign is). A capital or a
    /// figure set so stands for itself: an X ticking a form's box is the X it shows.</summary>
    private static void MarkListSigns(List<(Page Page, List<Line> Lines)> pageLines)
    {
        var lines = pageLines.SelectMany(p => p.Lines).Where(l => l.Running == 0).ToList();
        var wordFaces = new HashSet<string>();
        var uses = new Dictionary<(string Face, string Sign), int>();
        foreach (var f in lines.SelectMany(l => l.Frags))
        {
            if (f.Font is null || f.Text.Trim() is not { Length: > 0 } text) continue;
            if (text.Length > 1) wordFaces.Add(f.Font);
            else if (char.IsLower(text[0])) uses[(f.Font, text)] = uses.TryGetValue((f.Font, text), out var n) ? n + 1 : 1;
        }
        if (uses.Keys.All(k => wordFaces.Contains(k.Face))) return;
        (string Face, string Sign)? Opening(Line line)
            => line.Frags.Count > 1 && line.Frags[0] is { Font: { } face } first && !wordFaces.Contains(face)
               && uses.ContainsKey((face, first.Text.Trim())) && line.Frags[1].X - first.R >= ListSignGapEms * line.Size
                ? (face, first.Text.Trim()) : null;
        var opening = lines.Where(l => Opening(l) is not null).ToLookup(l => Opening(l)!.Value);
        foreach (var sign in opening.Where(g => g.Count() >= MinListSigns && g.Count() * 2 > uses[g.Key]))
            foreach (var line in sign)
            {
                line.Frags[0] = line.Frags[0] with { Text = ListSign };
                line.ListSign = true;
            }
    }
}

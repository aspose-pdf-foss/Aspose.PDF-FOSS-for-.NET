using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Aspose.Pdf.Content;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Tagged;

/// <summary>Reads what each marked-content sequence of a content stream paints: every shown
/// string with its font, size, colour and baseline span, and every image XObject with the
/// area it covers. A piece belongs to its innermost enclosing MCID; content outside any MCID
/// is not kept. The answer for a page is cached for as long as its content streams stay the
/// same objects holding the same data.</summary>
internal static class MarkedContentScan
{
    /// <summary>One shown string or one image, in content order.</summary>
    internal sealed class Piece
    {
        public int Mcid;
        public bool IsImage;
        /// <summary>A painted path or a form drawn whole: what it covers, in <see cref="Llx"/>..<see cref="Ury"/>.</summary>
        public bool IsDrawing;
        public string Text = string.Empty;
        /// <summary>Resource name and dictionary of the font the string is shown in.</summary>
        public string? FontKey;
        public PdfDictionary? FontDict;
        /// <summary>Effective size: the font size scaled by the text and current matrices.</summary>
        public double Size;
        /// <summary>Baseline start, end and y on the page as it is shown (a form stream: its own space); <see cref="Y1"/>
        /// is the end's y, where a turned string ends further up or down the page.</summary>
        public double X0, X1, Y, Y1;
        public double R, G, B;
        /// <summary>For drawings: a shading painted it, in no one colour (<see cref="R"/>, <see cref="G"/>, <see cref="B"/>
        /// say nothing).</summary>
        public bool Shaded;
        /// <summary>Text rendering mode (Tr).</summary>
        public int RenderMode;
        /// <summary>The baseline's direction on the page, in whole degrees counter-clockwise (0: left to right).</summary>
        public int Angle;
        /// <summary>For images: the XObject's resource name, stream and covered area.</summary>
        public string? ImageName;
        public PdfStream? ImageStream;
        // The matrix the image's unit square is drawn through, onto the page as it is shown.
        public double[]? ImageMatrix;
        public double Llx, Lly, Urx, Ury;
        /// <summary>For images: the part of the covered area a rectangular clip in force lets show; null when all of it
        /// shows (or the clip is no rectangle).</summary>
        public Rectangle? Visible;
        /// <summary>For a string whose codes the character spacing sets a word's gap apart: the share of the string's
        /// advance each code ends at, and the share that spacing is (see <see cref="SpreadSpaced"/>).</summary>
        public double[]? CodeEnds;
        public double SpacingShare;
        /// <summary>What each code says, where a code says more or less than one character (a ligature its letters).</summary>
        public string[]? CodeTexts;
        /// <summary>The list the piece was added to.</summary>
        public List<Piece>? Home;

        /// <summary>Where the string's ink ends: at its last code's glyph where its character spacing sets its codes apart
        /// as columns stand (<see cref="ApartEms"/>) - the spacing after the last one is room between it and what stands in
        /// the next place, no part of it; else where the string ends (the spacing of letters set out is their own width).</summary>
        public (double X, double Y) InkEnd
            => SpacingShare > 0 && Math.Sqrt((X1 - X0) * (X1 - X0) + (Y1 - Y) * (Y1 - Y)) * SpacingShare >= ApartEms * Size ? At(1 - SpacingShare) : (X1, Y1);

        /// <summary>Where along its baseline the string has advanced the share <paramref name="at"/> of its whole advance.</summary>
        public (double X, double Y) At(double at) => (X0 + (X1 - X0) * at, Y + (Y1 - Y) * at);

        /// <summary>The codes from <paramref name="from"/> up to <paramref name="to"/> as a piece of their own, saying
        /// <paramref name="text"/> and standing from the first one's start to the last one's ink.</summary>
        public Piece Part(int from, int to, string text)
        {
            var part = (Piece)MemberwiseClone();
            (part.CodeEnds, part.SpacingShare, part.CodeTexts, part.Text) = (null, 0, null, text);
            (part.X0, part.Y) = At(from == 0 ? 0 : CodeEnds![from - 1]);
            (part.X1, part.Y1) = At(CodeEnds![to - 1] - SpacingShare);
            return part;
        }
    }

    /// <summary>One artifact sequence of a content stream (<c>/Artifact</c> BMC, or BDC with no
    /// MCID): its /Type and /Subtype, and what it paints.</summary>
    internal sealed class ArtifactBlock
    {
        public string? Type;
        public string? Subtype;
        public List<Piece> Pieces = new();
    }

    /// <summary>What a content stream paints: the pieces under each MCID, and each artifact.</summary>
    internal sealed class ScanResult
    {
        public Dictionary<int, List<Piece>> ByMcid = new();
        public List<ArtifactBlock> Artifacts = new();
        /// <summary>The form XObjects the content draws, each with the matrix at its Do (on the shown page) and the
        /// rectangular clip in force there (null: none).</summary>
        public List<(PdfStream Form, double[] Ctm, Rectangle? Clip)> Forms = new();
    }

    private sealed class CacheEntry
    {
#pragma warning disable S3218 // data-only nested type: its members are always reached through an instance
        public object[] Fingerprint = [];
#pragma warning restore S3218
        public double[]? Shown;
        public Rectangle? Clip;
        public ScanResult Result = new();
    }

    private static readonly ConditionalWeakTable<PdfDictionary, CacheEntry> PageCache = new();
    private static readonly ConditionalWeakTable<PdfStream, CacheEntry> StreamCache = new();

    /// <summary>The pieces of the page's content, by MCID.</summary>
    public static Dictionary<int, List<Piece>> ForPage(PdfReader reader, PdfDictionary page)
        => ScanPage(reader, page).ByMcid;

    /// <summary>The artifacts of the page's content, in content order.</summary>
    public static List<ArtifactBlock> ArtifactsForPage(PdfReader reader, PdfDictionary page)
        => ScanPage(reader, page).Artifacts;

    private static ScanResult ScanPage(PdfReader reader, PdfDictionary page)
    {
        var streams = new List<PdfStream>();
        switch (reader.Resolve(page.Get("Contents")))
        {
            case PdfStream single:
                streams.Add(single);
                break;
            case PdfArray arr:
                foreach (var item in arr)
                    if (reader.ResolveStream(item) is { } s) streams.Add(s);
                break;
        }
        var fingerprint = Fingerprint(streams);
        lock (PageCache)
        {
            if (PageCache.TryGetValue(page, out var hit) && SameFingerprint(hit.Fingerprint, fingerprint))
                return hit.Result;
        }
        var result = Scan(reader, streams, InheritedResources(reader, page), PageContentScan.ShownMatrix(reader, page), null);
        lock (PageCache)
        {
            PageCache.Remove(page);
            PageCache.Add(page, new CacheEntry { Fingerprint = fingerprint, Result = result });
        }
        return result;
    }

    /// <summary>The pieces of a content stream named by a marked-content reference's /Stm
    /// (a form XObject), by MCID, placed by <paramref name="shown"/> - the matrix from the
    /// form's space to the shown page (<see cref="FormPlacement"/>) - or in the form's own
    /// space without one; <paramref name="clip"/> is the rectangular clip the form is drawn under (<see cref="FormClip"/>).</summary>
    public static Dictionary<int, List<Piece>> ForStream(PdfReader reader, PdfStream stream, double[]? shown = null, Rectangle? clip = null)
        => ScanStream(reader, stream, shown, clip).ByMcid;

    private static ScanResult ScanStream(PdfReader reader, PdfStream stream, double[]? shown, Rectangle? clip = null)
    {
        var fingerprint = Fingerprint([stream]);
        lock (StreamCache)
        {
            if (StreamCache.TryGetValue(stream, out var hit) && SameFingerprint(hit.Fingerprint, fingerprint)
                && SameMatrix(hit.Shown, shown) && SameBox(hit.Clip, clip))
                return hit.Result;
        }
        var result = Scan(reader, [stream], reader.ResolveDict(stream.Dict.Get("Resources")), shown, clip);
        lock (StreamCache)
        {
            StreamCache.Remove(stream);
            StreamCache.Add(stream, new CacheEntry { Fingerprint = fingerprint, Shown = shown, Clip = clip, Result = result });
        }
        return result;
    }

    private static bool SameMatrix(double[]? a, double[]? b) => a is null ? b is null : b is not null && a.SequenceEqual(b);

    private static bool SameBox(Rectangle? a, Rectangle? b)
        => a is null ? b is null : b is not null && a.LLX == b.LLX && a.LLY == b.LLY && a.URX == b.URX && a.URY == b.URY;

    // A clip cuts an image when it hides more than this of a side (points) and more than this share of the image's
    // extent that way: a frame drawn to the image's own edge, a rounding's width or a hairline's off it, cuts nothing.
    private const double ClipSlack = 0.5;
    private const double MinCutShare = 0.02;

    private static bool Cuts(Rectangle part, Rectangle whole)
    {
        var (across, up) = (Math.Max(ClipSlack, MinCutShare * whole.Width), Math.Max(ClipSlack, MinCutShare * whole.Height));
        return part.LLX - whole.LLX > across || whole.URX - part.URX > across || part.LLY - whole.LLY > up || whole.URY - part.URY > up;
    }

    /// <summary>The part two boxes share (one of them null: the other); a box of no area when they share none.</summary>
    private static Rectangle? Shared(Rectangle? a, Rectangle? b)
    {
        if (a is null || b is null) return a ?? b;
        var (llx, lly) = (Math.Max(a.LLX, b.LLX), Math.Max(a.LLY, b.LLY));
        return new Rectangle(llx, lly, Math.Max(llx, Math.Min(a.URX, b.URX)), Math.Max(lly, Math.Min(a.URY, b.URY)));
    }

    /// <summary>The rectangular clip a form XObject is drawn under on the shown page, when the page draws the form -
    /// directly, or through forms it draws: what the clips at each Do on the way share. Null when none clips it (or
    /// the page does not draw it).</summary>
    public static Rectangle? FormClip(PdfReader reader, PdfDictionary page, PdfStream form)
        => Clipped(reader, ScanPage(reader, page).Forms, form, 0, null).Clip;

    private static (bool Found, Rectangle? Clip) Clipped(PdfReader reader, List<(PdfStream Form, double[] Ctm, Rectangle? Clip)> drawn,
        PdfStream form, int depth, Rectangle? outer)
    {
        foreach (var (f, ctm, clip) in drawn)
        {
            var here = Shared(outer, clip);
            if (ReferenceEquals(f, form)) return (true, here);
            if (depth >= PageContentScan.MaxFormDepth) continue;
            var placed = GraphicsState.MultiplyMatrices(PageContentScan.FormMatrix(reader, f), ctm);
            if (Clipped(reader, ScanStream(reader, f, placed).Forms, form, depth + 1, here) is { Found: true } inner) return inner;
        }
        return (false, null);
    }

    /// <summary>The matrix from a form XObject's space to the shown page, when the page draws
    /// the form - directly, or through forms it draws: the form's /Matrix followed by the matrix
    /// at its Do. Null when the page does not draw it.</summary>
    public static double[]? FormPlacement(PdfReader reader, PdfDictionary page, PdfStream form)
        => Placement(reader, ScanPage(reader, page).Forms, form, 0);

    private static double[]? Placement(PdfReader reader, List<(PdfStream Form, double[] Ctm, Rectangle? Clip)> drawn, PdfStream form, int depth)
    {
        foreach (var (f, ctm, _) in drawn)
        {
            var placed = GraphicsState.MultiplyMatrices(PageContentScan.FormMatrix(reader, f), ctm);
            if (ReferenceEquals(f, form)) return placed;
            if (depth < PageContentScan.MaxFormDepth
                && Placement(reader, ScanStream(reader, f, placed).Forms, form, depth + 1) is { } inner)
                return inner;
        }
        return null;
    }

    /// <summary>An image drawn with <paramref name="m"/> as the current matrix: the unit square's
    /// corners through it bound the area it covers.</summary>
    private static Piece ImagePiece(string name, PdfStream stream, double[] m)
    {
        double[] xs = [m[4], m[0] + m[4], m[2] + m[4], m[0] + m[2] + m[4]];
        double[] ys = [m[5], m[1] + m[5], m[3] + m[5], m[1] + m[3] + m[5]];
        return new Piece
        {
            IsImage = true, ImageName = name, ImageStream = stream, ImageMatrix = m,
            Llx = Math.Min(Math.Min(xs[0], xs[1]), Math.Min(xs[2], xs[3])),
            Urx = Math.Max(Math.Max(xs[0], xs[1]), Math.Max(xs[2], xs[3])),
            Lly = Math.Min(Math.Min(ys[0], ys[1]), Math.Min(ys[2], ys[3])),
            Ury = Math.Max(Math.Max(ys[0], ys[1]), Math.Max(ys[2], ys[3])),
        };
    }

    private static object[] Fingerprint(List<PdfStream> streams)
    {
        var result = new object[streams.Count * 2];
        for (var i = 0; i < streams.Count; i++)
        {
            result[2 * i] = streams[i];
            result[2 * i + 1] = streams[i].RawData;
        }
        return result;
    }

    private static bool SameFingerprint(object[] a, object[] b)
    {
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++)
            if (!ReferenceEquals(a[i], b[i])) return false;
        return true;
    }

    /// <summary>/Resources of the page or, when absent, of the nearest ancestor in the page
    /// tree (PDF 32000-1 §7.7.3.4).</summary>
    private static PdfDictionary? InheritedResources(PdfReader reader, PdfDictionary page)
    {
        for (var node = page; node is not null; node = reader.ResolveDict(node.Get("Parent")))
            if (reader.ResolveDict(node.Get("Resources")) is { } resources)
                return resources;
        return null;
    }

    private static ScanResult Scan(PdfReader reader, List<PdfStream> streams, PdfDictionary? resources, double[]? shown, Rectangle? clip)
    {
        var scan = new ScanResult();
        var result = scan.ByMcid;
        var fonts = new Dictionary<string, PdfDictionary>();
        if (resources is not null && reader.ResolveDict(resources.Get("Font")) is { } fontsDict)
            foreach (var key in fontsDict.Keys)
                if (reader.ResolveDict(fontsDict.Get(key)) is { } fd)
                    fonts[key] = fd;
        var xobjects = resources is not null ? reader.ResolveDict(resources.Get("XObject")) : null;
        var properties = resources is not null ? reader.ResolveDict(resources.Get("Properties")) : null;
        var colorSpaces = resources is not null ? reader.ResolveDict(resources.Get("ColorSpace")) : null;

        // The innermost enclosing MCID or artifact owns a piece; other frames push neither so
        // EMC pops balance.
        var stack = new List<(int? Mcid, ArtifactBlock? Artifact)>();
        (int? Mcid, ArtifactBlock? Artifact) Owner()
        {
            for (var i = stack.Count - 1; i >= 0; i--)
                if (stack[i].Mcid is not null || stack[i].Artifact is not null) return stack[i];
            return (null, null);
        }
        bool Owned() => Owner() is { Mcid: not null } or { Artifact: not null };
        void Add(Piece piece)
        {
            var (mcid, artifact) = Owner();
            if (artifact is not null)
            {
                piece.Mcid = -1;
                piece.Home = artifact.Pieces;
                artifact.Pieces.Add(piece);
                return;
            }
            piece.Mcid = mcid!.Value;
            if (!result.TryGetValue(piece.Mcid, out var list)) result[piece.Mcid] = list = new List<Piece>();
            piece.Home = list;
            list.Add(piece);
        }
        // The strings shown, in the order they are.
        var strings = new List<Piece>();

        var parser = new ContentStreamParser(reader);
        parser.OnMarkedContentBegin += (tag, props) =>
        {
            int? mcid = props?.Get("MCID") is PdfInteger m ? (int)m.Value : null;
            ArtifactBlock? artifact = null;
            if (tag == "Artifact" && mcid is null)
            {
                artifact = new ArtifactBlock { Type = props?.GetName("Type"), Subtype = props?.GetName("Subtype") };
                scan.Artifacts.Add(artifact);
            }
            stack.Add((mcid, artifact));
        };
        parser.OnMarkedContentEnd += () =>
        {
            if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
        };

        var decoder = new ShownTextDecoder(reader, fonts);
        Piece? open = null;
        byte[]? openBytes = null;
        var repeats = new RepeatedGlyphs();
        // The rectangular clip in force (null: none), the box every clip in force leaves, a shape's by its outline's box
        // (null: the whole page), and those q saved.
        Rectangle? bound = null;
        var clips = new Stack<(Rectangle? Clip, Rectangle? Bound)>();
        parser.OnOperator += (name, _, _) =>
        {
            if (name == "q")
            {
                repeats.Save();
                clips.Push((clip, bound));
            }
            else if (name == "Q")
            {
                repeats.Restore();
                if (clips.Count > 0) (clip, bound) = clips.Pop();
            }
        };
        parser.OnPathClipped += (_, state, cmds) =>
        {
            var m = PageContentScan.Shown(state.Ctm, shown);
            if (PageContentScan.PathBox(m, cmds) is not { } box) return;
            bound = Shared(bound, box);
            repeats.Clip(box.LLX, box.URX);
            // (a path of one rectangle set upright clips to its box: any other path's box says only where it may show)
            if (cmds.Count == 1 && cmds[0].Op == PathOp.Rect && (m[1] == 0 && m[2] == 0 || m[0] == 0 && m[3] == 0)) clip = Shared(clip, box);
        };
        parser.OnTextShown += (text, bytes, state) =>
        {
            open = null;
            if (!Owned()) return;
            PdfDictionary? fontDict = null;
            if (state.FontName is { } key) fonts.TryGetValue(key, out fontDict);
            text = decoder.Decode(state.FontName, bytes, text);
            openBytes = bytes;
            var rm = PageContentScan.Shown(GraphicsState.MultiplyMatrices(state.TextMatrix, state.Ctm), shown);
            var stroke = state.RenderingMode is 1 or 5;
            open = new Piece
            {
                Text = text, FontKey = state.FontName, FontDict = fontDict,
                // (a negative font size turns the glyphs over: the text is as large as its magnitude)
                Size = Math.Abs(state.FontSize) * Math.Sqrt(rm[2] * rm[2] + rm[3] * rm[3]),
                X0 = rm[4], X1 = rm[4], Y = rm[5], Y1 = rm[5],
                R = stroke ? state.StrokeR : state.FillR,
                G = stroke ? state.StrokeG : state.FillG,
                B = stroke ? state.StrokeB : state.FillB,
                RenderMode = state.RenderingMode,
                Angle = ((int)Math.Round(Math.Atan2(rm[1], rm[0]) * 180 / Math.PI) + 360) % 360,
            };
        };
        parser.OnTextShownEnd += state =>
        {
            if (open is null) return;
            var end = PageContentScan.Shown(GraphicsState.MultiplyMatrices(state.TextMatrix, state.Ctm), shown);
            (open.X1, open.Y1) = (end[4], end[5]);
            // (a glyph shown again where it stands - a page drawn in strips - is read once)
            if (repeats.Keep(open))
            {
                Add(open);
                strings.Add(open);
            }
            open = null;
        };
        parser.OnTextCodeAdvances += (ends, state) =>
        {
            if (open is null || ends.Count == 0 || ends[^1].Advance <= 0 || state.FontSize <= 0 || state.CharSpacing < SpacedEms * state.FontSize) return;
            open.CodeEnds = ends.Select(e => e.Advance / ends[^1].Advance).ToArray();
            open.SpacingShare = state.CharSpacing * state.HorizontalScaling / PerCent / ends[^1].Advance;
            if (open.Text.Length == ends.Count || openBytes is null) return;
            var (texts, from) = (new string[ends.Count], 0);
            for (var code = 0; code < texts.Length; code++)
            {
                var slice = openBytes.Skip(from).Take(ends[code].ByteEnd - from).ToArray();
                (texts[code], from) = (decoder.Decode(state.FontName, slice, parser.ShownText(slice)), ends[code].ByteEnd);
            }
            if (string.Concat(texts) == open.Text) open.CodeTexts = texts;
        };
        parser.OnImageDrawn += (name, state) =>
        {
            var stream = xobjects is not null ? reader.ResolveStream(xobjects.Get(name)) : null;
            var m = PageContentScan.Shown(state.Ctm, shown);
            if (stream?.Dict.GetName("Subtype") == "Form")
            {
                scan.Forms.Add((stream, m, clip));
                // A form drawn inside a marked sequence, not looked into, is a drawing of the sequence's.
                if (Owned() && PageContentScan.FormBox(reader, stream, m) is { } box)
                    Add(new Piece { IsDrawing = true, Llx = box.LLX, Lly = box.LLY, Urx = box.URX, Ury = box.URY });
            }
            else if (Owned() && stream?.Dict.GetName("Subtype") == "Image")
            {
                var piece = ImagePiece(name, stream, m);
                var whole = new Rectangle(piece.Llx, piece.Lly, piece.Urx, piece.Ury);
                if (clip is not null && Shared(clip, whole) is { } part && Cuts(part, whole)) piece.Visible = part;
                Add(piece);
            }
        };
        parser.OnPathPainted += (op, state, cmds) =>
        {
            if (!Owned() || PageContentScan.PathBox(PageContentScan.Shown(state.Ctm, shown), cmds) is not { } box) return;
            // (painted in its stroke's colour when only stroked, else in its fill's)
            var stroked = op is "S" or "s";
            Add(new Piece
            {
                IsDrawing = true, Llx = box.LLX, Lly = box.LLY, Urx = box.URX, Ury = box.URY,
                R = stroked ? state.StrokeR : state.FillR, G = stroked ? state.StrokeG : state.FillG, B = stroked ? state.StrokeB : state.FillB,
            });
        };
        // A shading paints the area its clip leaves, in no one colour (one under no clip paints the whole page: no drawing
        // of the sequence's).
        parser.OnShadingPainted += (_, _) =>
        {
            if (Owned() && bound is { } area)
                Add(new Piece { IsDrawing = true, Shaded = true, Llx = area.LLX, Lly = area.LLY, Urx = area.URX, Ury = area.URY });
        };

        // A page's streams are one content stream split anywhere (§7.8.2): parsed joined.
        using var joined = new System.IO.MemoryStream();
        foreach (var s in streams)
        {
            try
            {
                var data = reader.DecodeStream(s);
                if (joined.Length > 0) joined.WriteByte((byte)'\n');
                joined.Write(data, 0, data.Length);
            }
            catch
            {
                // An undecodable stream paints nothing its marked content could report.
            }
        }
        try
        {
            parser.Parse(joined.ToArray(), fonts, colorSpaces: colorSpaces, properties: properties);
        }
        catch
        {
            // A stream the parser gives up on keeps what it read before the fault.
        }
        SpreadSpaced(strings);
        return scan;
    }

    // Character spacing of this many of the type's size or more sets the codes of a string a word's gap apart (the gap
    // a reader of the marked content takes for a word's).
    private const double SpacedEms = 0.15;
    // Character spacing of this many of the type's size or more sets the codes of a string apart as columns stand: a
    // row's marks, one under each heading.
    private const double ApartEms = 1.0;
    private const double PerCent = 100;
    // The spacing after a string is taken back when the next string starts within this share of it from the string's ink.
    private const double TakenBackShare = 0.25;
    // Strings go on as one run when their size, baseline and spacing differ by less than this share of the size.
    private const double SameRunShare = 0.01;

    /// <summary>Strings spaced out by character spacing that the page takes back between its letters - each letter a
    /// string, a kern after it as wide as the spacing, so that the spacing left inside a string of two letters or more
    /// is the gap between two words ("(n)(o)(tb)(e)": not be), or the step from a table's cell to the next - are read
    /// glyph by glyph: each code a piece of its own, ending where its ink does. Among strings one after another on a
    /// line with one spacing, one string starting where the ink of the string before it ends shows the spacing taken
    /// back; text whose spacing stands after every letter - a heading spaced out - stays as it is shown, and so does a
    /// leader's string of dots.</summary>
    private static void SpreadSpaced(List<Piece> strings)
    {
        static bool Runs(Piece a, Piece b) => a.CodeEnds is not null && b.CodeEnds is not null && a.Angle == b.Angle
            && Math.Abs(a.Size - b.Size) < SameRunShare * a.Size && Math.Abs(a.Y1 - b.Y) < SameRunShare * a.Size
            && Math.Abs(Spacing(a) - Spacing(b)) < SameRunShare * a.Size;
        static double Spacing(Piece p) => Math.Sqrt((p.X1 - p.X0) * (p.X1 - p.X0) + (p.Y1 - p.Y) * (p.Y1 - p.Y)) * p.SpacingShare;
        static bool TakenBack(Piece a, Piece b)
        {
            var (x, y) = a.At(1 - a.SpacingShare);
            return Math.Sqrt((b.X0 - x) * (b.X0 - x) + (b.Y - y) * (b.Y - y)) <= TakenBackShare * Spacing(a);
        }
        for (var i = 0; i < strings.Count; i++)
        {
            if (strings[i].CodeEnds is null) continue;
            var last = i;
            while (last + 1 < strings.Count && Runs(strings[last], strings[last + 1])) last++;
            if (Enumerable.Range(i, last - i).Any(k => TakenBack(strings[k], strings[k + 1])))
                for (var k = i; k <= last; k++)
                {
                    // (one dot between letters is a sentence's full stop: left whole it would stand up to the word after it)
                    var lone = strings[k].Text.Length == 1 && !(k > i && Leader(strings[k - 1].Text)) && !(k < last && Leader(strings[k + 1].Text));
                    if (lone || !Leader(strings[k].Text)) Spread(strings[k]);
                }
            i = last;
        }
    }

    /// <summary>Whether a string is dots alone - a leader's, spaced out to the page number they lead to: no words,
    /// whatever stands between them.</summary>
    private static bool Leader(string text) => text.Length > 0 && text.All(c => c is '.' or '\u00B7');

    /// <summary>The piece replaced, in the list it stands in, by its codes each as a piece of its own (the piece whole,
    /// ending at its ink, where its codes read one by one do not say its text).</summary>
    private static void Spread(Piece piece)
    {
        var codes = piece.CodeEnds!.Length;
        var texts = piece.CodeTexts ?? (piece.Text.Length == codes ? piece.Text.Select(c => c.ToString()).ToArray() : null);
        var parts = texts is not null
            ? Enumerable.Range(0, codes).Where(c => texts[c].Length > 0).Select(c => piece.Part(c, c + 1, texts[c])).ToList()
            : [piece.Part(0, codes, piece.Text)];
        var at = piece.Home!.FindIndex(p => ReferenceEquals(p, piece));
        if (at < 0) return;
        piece.Home.RemoveAt(at);
        piece.Home.InsertRange(at, parts);
    }
}

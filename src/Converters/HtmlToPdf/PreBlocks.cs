using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>A preformatted block: its lines verbatim (whitespace preserved, never wrapped),
    /// each on the face and size its markup gives it, paragraphs inside it carrying their own
    /// margins.</summary>
    internal sealed class PreBlock
    {
#pragma warning disable S3218 // data-only nested type: its members are always reached through an instance
        public List<PreLine> Lines = new();
#pragma warning restore S3218
        public double WidestPt;       // the widest line's advance: the page grows to hold it
        public bool Clips;            // overflow auto/hidden/scroll: lines clip at the content box, the page never grows
        public Color? Fill;           // the sheet's `pre` background, painted under the lines and their padding
        public double PadTop, PadRight, PadBottom, PadLeft;   // the sheet's `pre` padding round the lines
    }

    internal sealed class PreLine
    {
        public string Text = "";
        public string Face = "";
        public double FontPt;
        public bool Center;
        public bool Bold;             // the line's text sits inside <b>/<strong>: it draws in the face's bold
        public bool ParagraphStart;   // the first line of a <p>: its margin applies, collapsing
        public double MarginPt;       // the paragraph's top and bottom margin
        public bool ParagraphLine;    // the line belongs to a <p>
        public double LineHeightPt;   // the line-height the pre states or inherits from the body's rule (0: the face's line)
    }

    // Pre law (probed against the reference): the UA pre face is Courier New at 0.87 of the
    // inherited size (10.44 pt under the 12 pt default); a <font size=N> inside sets the size
    // absolutely. Every line box is the metric line of its own face (Lucida Console 8 pt:
    // 11 px = 8.25 pt) with the win-metric baseline seat. A <p> inside the pre is a block with
    // a 1.12 em margin that collapses with its neighbour's (and with the body inset at the
    // page top); a newline right before a block boundary opens no line of its own; the
    // newline after the <pre> tag is dropped. A <style> element's text is markup, not content.
    private const double PreFaceSizeFactor = 0.87;
    private const string PreDefaultFace = "Courier New";
    private const double PreParagraphMarginEm = 1.12;

    /// <summary>Every top-level &lt;pre&gt; outside a table becomes a preformatted block.</summary>
    private static void ScanPreBlocks(RowBlocksState rb)
    {
        // (the field-list dialect's pre is a flow block under the sheet's `pre` rule - Arial, 0.87 em,
        //  its own line box and margin - not a preformatted extract)
        if (rb.css is not null && rb.css.TryGetValue("pre", out var preRule)
            && preRule.TryGetValue("white-space", out var preWs) && preWs.Contains("pre-wrap", StringComparison.OrdinalIgnoreCase)
            && preRule.TryGetValue("font-family", out var preFam) && FirstFontFamily(preFam) is { } preFace && WinMetricsFor(preFace) is not null)
            return;
        // (a pre whose overflow is auto, hidden or scroll neither wraps nor widens the sheet: probed,
        //  its long lines are laid out whole and clipped at its box, the page keeping its width)
        var sheetClips = rb.css is not null && rb.css.TryGetValue("pre", out var clipRule)
            && clipRule.TryGetValue("overflow", out var sheetOverflow) && OverflowClips(sheetOverflow);
        // (the sheet's `pre` rule dresses the block as Chrome does: its size and face set the lines, its padding stands
        //  round them and its background fills that box - see DressPreFromSheet)
        var sheetPre = rb.css is not null && rb.css.TryGetValue("pre", out var preSheet) ? preSheet : null;
        foreach (Match m in SafeRegex.Matches(rb.html, @"<pre\b([^>]*)>([\s\S]*?)</pre\s*>", RegexOptions.IgnoreCase))
        {
            if (Overlaps(rb, m.Index, m.Index + m.Length)) continue;
            var before = rb.html[..m.Index];
            var opens = SafeRegex.Matches(before, @"<table\b", RegexOptions.IgnoreCase).Count;
            var closes = SafeRegex.Matches(before, @"</table\b", RegexOptions.IgnoreCase).Count;
            if (opens > closes) continue;
            var block = BuildPreBlock(m.Groups[2].Value, SheetPreSizePt(sheetPre));
            if (block is null) continue;
            if (sheetPre is not null) DressPreFromSheet(block.Pre!, sheetPre);
            // (its lines stand on the line-height it states or inherits: a `body { line-height: 1.45 }` record of 11px
            //  lines steps 15.95px, as a browser does, where it stepped on the face's own line)
            if (rb.css is not null)
                foreach (var ln in block.Pre!.Lines)
                    ln.LineHeightPt = InheritedLineHeightPt(rb.css, ln.FontPt, new[] { ("pre", ln.FontPt), ("body", 0.0) }) ?? 0;
            var inlineOverflow = SafeRegex.Match(m.Groups[1].Value, @"(?<![\w-])overflow\s*:\s*([a-z]+)", RegexOptions.IgnoreCase);
            block.Pre!.Clips = inlineOverflow.Success ? OverflowClips(inlineOverflow.Groups[1].Value) : sheetClips;
            rb.extracts.Add((m.Index, m.Index + m.Length, block));
        }
    }

    /// <summary>A pre line's text runs: in the pre's own face, except that characters outside
    /// WinAnsi (CJK in a code sample) draw in the fallback face that covers them, the way flow
    /// text does; consecutive runs advance the pen, so nothing is measured.</summary>
    private static string PreLineRuns(Core.PdfDictionary fontDict, byte[] ttf, string faceName, PreLine ln,
        System.Globalization.CultureInfo inv)
    {
        var sb = new StringBuilder();
        var segments = NeedsUnicode(ln.Text) ? SegmentByFont(ln.Text) : [(ln.Text, null)];
        foreach (var (segText, segFont) in segments)
        {
            var segTtf = segFont?.SourceFontData?.TtfData;
            var (rn, hex) = segTtf is not null
                ? Text.Type0FontEmbedder.Embed(fontDict, segTtf, segFont!.FontName ?? "Unicode", segText, stripSpacesInBaseFont: true)
                : Text.Type0FontEmbedder.Embed(fontDict, ttf, faceName, segText, stripSpacesInBaseFont: true);
            sb.Append(Compat.Format(inv, $"/{rn} {ln.FontPt:F2} Tf <{Compat.ToHexString(hex)}> Tj "));
        }
        return sb.ToString();
    }

    private static bool OverflowClips(string overflow)
        => overflow.Trim().ToLowerInvariant() is "auto" or "hidden" or "scroll";

    private sealed class PreParseState
    {
        public PreBlock block = new();
        public StringBuilder line = new();
        public Stack<double> sizeStack = new();
        public double size;                   // the current inherited size (pt)
        public string? pFace; public double pSize; public bool pCenter; public bool inP;
        public bool pFirstLine;
        public int boldDepth;                 // open <b>/<strong> elements
        public bool lineBold;                 // text was appended to the current line while bold
        // The index into block.Lines where the CURRENTLY OPEN <p>'s own lines begin. A <p>
        // closed by its own </p> or superseded by a following sibling <p> keeps its declared
        // size; one closed only because an ANCESTOR ends (</font>, EOF) loses its declared
        // SIZE (not its face) and falls back to the enclosing <font size> (probed:
        // ALIGN, blank lines and PRE-nesting are all irrelevant — only that closure shape is).
        public int pOpenLineStart;
    }

    /// <summary>A <paramref name="st"/>'s open paragraph is ending without its own signal
    /// (no <c>&lt;/p&gt;</c>, no following sibling <c>&lt;p&gt;</c>) — an ancestor tag or EOF
    /// closed it instead. Its own declared size never took effect; only the face did.</summary>
    private static void DropUnclosedParagraphSize(PreParseState st, double fallbackSize)
    {
        if (!st.inP || st.pSize <= 0) return;
        for (var i = st.pOpenLineStart; i < st.block.Lines.Count; i++)
        {
            var ln = st.block.Lines[i];
#pragma warning disable S1244 // same-style test on values copied from one source - exact on purpose
            if (ln.FontPt != st.pSize) continue;
#pragma warning restore S1244
            ln.FontPt = fallbackSize;
            if (ln.ParagraphStart) ln.MarginPt = PreParagraphMarginEm * fallbackSize;
        }
    }

    /// <summary>Tokenise the pre's inner markup into lines, tracking &lt;font&gt; sizes and the
    /// paragraph style the lines fall under.</summary>
    private static Block? BuildPreBlock(string inner, double basePt = 0)
    {
        var st = new PreParseState { size = basePt > 0 ? basePt : UaDefaultFontPt * PreFaceSizeFactor };
        // the newline right after the opening tag is not content
        if (inner.StartsWith("\r\n")) inner = inner[2..];
        else if (inner.StartsWith('\n')) inner = inner[1..];
        var pos = 0;
        foreach (Match t in SafeRegex.Matches(inner, @"<!--[\s\S]*?-->|<(style|script)\b[^>]*>[\s\S]*?</\1\s*>|<(/?)([a-zA-Z][a-zA-Z0-9]*)([^>]*)>", RegexOptions.IgnoreCase))
        {
            if (t.Index > pos) PreText(st, inner[pos..t.Index]);
            pos = t.Index + t.Length;
            if (t.Value.StartsWith("<!--") || t.Groups[1].Success) continue;
            PreTag(st, t.Groups[2].Value.Length > 0, t.Groups[3].Value.ToLowerInvariant(), t.Groups[4].Value);
        }
        if (pos < inner.Length) PreText(st, inner[pos..]);
        if (st.line.Length > 0) PreFlushLine(st);
        DropUnclosedParagraphSize(st, st.size);
        var block = st.block;
        if (block.Lines.Count == 0) return null;
        foreach (var ln in block.Lines)
            if (ln.Text.Length > 0)
                block.WidestPt = Math.Max(block.WidestPt, InstalledFaceAdvance(ln.Face, ln.Text, ln.FontPt));
        return new Block { Text = "", Pre = block };
    }

    private static readonly Dictionary<string, (byte[]? ttf, Text.GlyphOutlineParser? parser, double upm, (double asc, double sum)? win)>
        _installedFaceCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>An installed face by family name, through the system name-table scan when its
    /// file name differs from the family (lucon.ttf = "Lucida Console"), with the win metrics
    /// read off the face itself. Scoped to the verbatim arms: the shared PosFace keeps its
    /// file-name lookup, which the pdf-to-html exporter's run segmentation is calibrated on.</summary>
    private static (byte[]? ttf, Text.GlyphOutlineParser? parser, double upm, (double asc, double sum)? win) InstalledFace(string name)
    {
        if (Text.FontRepository.FaceCache(_installedFaceCache, name).TryGetValue(name, out var cached)) return cached;
        var pf = PosFace(name);
        var ttf = pf.ttf ?? Text.FontRepository.FindFontData(name)?.TtfData;
        var parser = pf.parser;
        var upm = pf.upm;
        var win = WinMetricsFor(name);
        try
        {
            if (ttf is not null && parser is null)
            {
                parser = new Text.GlyphOutlineParser(ttf);
                upm = parser.UnitsPerEm > 0 ? parser.UnitsPerEm : 1000;
            }
            if (ttf is not null && win is null)
            {
                var tp = new Text.TrueTypeParser(ttf);
                tp.Parse();
                if (tp.UsWinAscent > 0 && tp.UnitsPerEm > 0)
                    win = ((double)tp.UsWinAscent / tp.UnitsPerEm, (double)(tp.UsWinAscent + tp.UsWinDescent) / tp.UnitsPerEm);
            }
        }
        catch { ttf = null; parser = null; win = null; }
        var entry = (ttf, parser, upm, win);
        Text.FontRepository.FaceCache(_installedFaceCache, name)[name] = entry;
        return entry;
    }

    /// <summary>A verbatim line's advance on its installed face (the face's rounded
    /// 1000-unit advances, half an em for a glyph it lacks).</summary>
    private static double InstalledFaceAdvance(string name, string text, double pt)
    {
        var face = InstalledFace(name);
        if (face.parser is null) return MeasureFaceText(name, text, pt);
        double w = 0;
        foreach (var ch in text)
            w += face.parser.CMap.TryGetValue(ch, out var g) && g != 0
                ? Math.Round(face.parser.GetAdvanceWidth(g) * 1000.0 / face.upm) * pt / 1000.0
                : 0.5 * pt;
        return w;
    }

    /// <summary>A C0 control code (other than tab and the newline this method is applied
    /// BEFORE splitting on) has no glyph in any installed face and draws as a tofu box; a
    /// mainframe report's stray form feed (0x0C) is content-stream noise, not a visible
    /// character.</summary>
    private static bool IsPreControlChar(char c) => c < ' ' && c != '\t' && c != '\n';

    private static void PreText(PreParseState st, string raw)
    {
        var text = DecodeEntities(raw).Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.Any(IsPreControlChar))
            text = new string(text.Where(c => !IsPreControlChar(c)).ToArray());
        var parts = text.Split('\n');
        for (var i = 0; i < parts.Length; i++)
        {
            st.line.Append(parts[i]);
            if (st.boldDepth > 0 && parts[i].Trim().Length > 0) st.lineBold = true;
            if (i < parts.Length - 1) PreFlushLine(st);
        }
    }

    /// <summary>The size the sheet's `pre` rule states for its lines, in points; 0 when it states none.</summary>
    private static double SheetPreSizePt(Dictionary<string, string>? sheet)
        => sheet is not null && sheet.TryGetValue("font-size", out var size) && TryParseCssFontSize(StripImportant(size).Trim()) is double pt && pt > 0
            ? pt : 0;

    /// <summary>The sheet's `pre` rule on the block (Chrome): an installed face it names draws the lines the pre's own
    /// face would, its padding stands round the lines and its background fills the padding box - a `pre { font-family:
    /// "Courier New"; background: #f1f3f4; padding: 8px 10px }` listing sits on a grey band 6 pt above its first line,
    /// 6 pt under its last and 7.5 pt in from the band's left.</summary>
    private static void DressPreFromSheet(PreBlock pre, Dictionary<string, string> sheet)
    {
        if (sheet.TryGetValue("font-family", out var family) && FirstFontFamily(StripImportant(family)) is { Length: > 0 } face
            && InstalledFace(face).ttf is not null)
            foreach (var ln in pre.Lines.Where(ln => ln.Face == PreDefaultFace)) ln.Face = face;
        if ((sheet.TryGetValue("background-color", out var fill) || sheet.TryGetValue("background", out fill))
            && !StripImportant(fill).Trim().Equals("transparent", StringComparison.OrdinalIgnoreCase)
            && ParseCssColor(fill) is { } color)
            pre.Fill = color;
        var fontPt = pre.Lines.Count > 0 ? pre.Lines[0].FontPt : UaDefaultFontPt * PreFaceSizeFactor;
        (pre.PadTop, pre.PadRight, pre.PadBottom, pre.PadLeft) = (UaRulePaddingPt(sheet, 0, fontPt), UaRulePaddingPt(sheet, 1, fontPt),
            UaRulePaddingPt(sheet, 2, fontPt), UaRulePaddingPt(sheet, 3, fontPt));
        pre.WidestPt = pre.Lines.Where(ln => ln.Text.Length > 0).Select(ln => InstalledFaceAdvance(ln.Face, ln.Text, ln.FontPt))
            .DefaultIfEmpty(0).Max() + pre.PadLeft + pre.PadRight;
    }

    /// <summary>Close the current line as a line box of the current face; a newline that ends
    /// exactly at a block boundary is folded by the boundary itself.</summary>
    private static void PreFlushLine(PreParseState st)
    {
        var ln = new PreLine
        {
            Text = st.line.ToString(),
            Face = st.inP && st.pFace is not null ? st.pFace : PreDefaultFace,
            FontPt = st.inP && st.pSize > 0 ? st.pSize : st.size,
            Center = st.inP && st.pCenter,
            Bold = st.lineBold,
            ParagraphLine = st.inP,
            ParagraphStart = st.inP && st.pFirstLine,
        };
        ln.MarginPt = st.inP ? PreParagraphMarginEm * ln.FontPt : 0;
        st.block.Lines.Add(ln);
        st.line.Clear();
        st.lineBold = false;
        st.pFirstLine = false;
    }

    /// <summary>A block boundary: the pending line closes only when it holds text.</summary>
    private static void PreBoundary(PreParseState st)
    {
        if (st.line.Length > 0) PreFlushLine(st);
    }

    private static void PreTag(PreParseState st, bool closing, string tag, string attrText)
    {
        var attrs = ParseAttributes(attrText);
        switch (tag)
        {
            case "font":
                if (closing)
                {
                    DropUnclosedParagraphSize(st, st.size);
                    if (st.sizeStack.Count > 0) st.size = st.sizeStack.Pop();
                    break;
                }
                st.sizeStack.Push(st.size);
                if (attrs is not null && attrs.TryGetValue("size", out var sz)
                    && int.TryParse(sz.Trim().TrimStart('+'), System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out var sizeN))
                    st.size = HtmlFontSizeToPt(Math.Max(1, Math.Min(7, sizeN)));
                break;
            case "p":
                PreBoundary(st);
                if (closing) { st.inP = false; break; }
                st.inP = true;
                st.pFirstLine = true;
                st.pOpenLineStart = st.block.Lines.Count;
                st.pFace = null; st.pSize = 0; st.pCenter = false;
                if (attrs is not null)
                {
                    if (attrs.TryGetValue("align", out var al) && al.Trim().Equals("center", StringComparison.OrdinalIgnoreCase))
                        st.pCenter = true;
                    if (attrs.TryGetValue("style", out var style)) ReadPreParagraphStyle(st, style);
                }
                break;
            case "div":
            case "body":
            case "html":
                // a whole document pasted inside the pre (Word/Office debris) draws inline,
                // on the same page, the same as any other boundary tag inside it
                PreBoundary(st);
                if (!closing) st.inP = false;
                break;
            case "br":
                PreFlushLine(st);
                break;
            case "b":
            case "strong":
                // (probed on the safety data sheet: `<u><b>SECTION 1 …</b></u>` draws in Courier New Bold)
                st.boldDepth = closing ? Math.Max(0, st.boldDepth - 1) : st.boldDepth + 1;
                break;
        }
    }

    /// <summary>The paragraph's inline style: its font-size, and its family from a
    /// <c>font-family</c> or a <c>font:</c> shorthand that names only the family.</summary>
    private static void ReadPreParagraphStyle(PreParseState st, string style)
    {
        foreach (var decl in style.Split(';'))
        {
            var colon = decl.IndexOf(':');
            if (colon < 0) continue;
            var name = decl[..colon].Trim().ToLowerInvariant();
            var value = decl[(colon + 1)..].Trim();
            if (name == "font-size" && TryParseLength(value) is { } pt && pt > 0) st.pSize = pt;
            else if (name == "font-family") st.pFace = value.Split(',')[0].Trim().Trim('"', '\'');
            else if (name == "font" && !SafeRegex.IsMatch(value, @"\d"))
                st.pFace = value.Split(',')[0].Trim().Trim('"', '\'');
        }
    }

    /// <summary>Draw the pre: each line on its own face's metric line box, paragraphs spending
    /// their collapsed margins, the page breaking between lines.</summary>
    private static void LayoutPreBlock(ConvertState cv, PreBlock pre)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var yTop = cv.pageHeight - cv.flow.y;
        var bodyTop = AuthoredBodyBox(cv) ? cv.bodyBox.Top : UaBodyMarginPt;
        var pageTop = cv.marginTop + bodyTop;
        var atPageTop = Math.Abs(yTop - pageTop) < 1e-3;
        var prevBottomMargin = 0.0;
        // (a dressed pre's lines stand inside its padding, and its fill goes under each page's share of them - so the
        //  page's text is held back until the share's height is known)
        var held = new StringBuilder();
        yTop += pre.PadTop;
        var shareTop = yTop - pre.PadTop;
        void PaintShare(double bottom)
        {
            if (pre.Fill is { } f && bottom > shareTop)
                cv.flow.page.AddContentStream(Encoding.ASCII.GetBytes(Compat.Format(inv,
                    $"q {f.R / 255.0:F3} {f.G / 255.0:F3} {f.B / 255.0:F3} rg {cv.marginLeft:F3} {cv.pageHeight - bottom:F3} {cv.flow.contentWidth:F3} {bottom - shareTop:F3} re f Q\n")));
            if (held.Length > 0) cv.flow.page.AddContentStream(Encoding.ASCII.GetBytes(held.ToString()));
            held.Clear();
        }
        foreach (var ln in pre.Lines)
        {
            if (ln.ParagraphStart)
                yTop += atPageTop ? Math.Max(0, ln.MarginPt - BodyTopCollapsePt(cv)) : Math.Max(prevBottomMargin, ln.MarginPt);
            // (the line box follows the face's WIN metrics: Lucida Console 8 pt = 11 px)
            // (a bold line draws in the face's bold, when the face has one installed)
            var faceName = ln.Face;
            var inst = InstalledFace(faceName);
            if (ln.Bold && InstalledFace(faceName + " Bold") is { ttf: not null } boldInst) { inst = boldInst; faceName += " Bold"; }
            var face = inst.ttf is not null ? inst : InstalledFace(PreDefaultFace);
            if (face.ttf is null || face.win is null) continue;
            var lineH = ln.LineHeightPt > 0 ? ln.LineHeightPt : MetricLineHeight(ln.FontPt, face.win.Value.sum);
            var drop = MetricBaselineDrop(ln.FontPt, lineH, face.win.Value);
            if (yTop + lineH > cv.pageHeight - cv.marginBottom && !atPageTop)
            {
                PaintShare(yTop);
                cv.flow.page = cv.doc.Pages.Add(cv.pageWidth, cv.pageHeight);
                EnsureFonts(cv.flow.page, cv.docFontDict);
                yTop = cv.marginTop;
                shareTop = yTop;
            }
            atPageTop = false;
            if (ln.Text.Length > 0
                && cv.flow.page.Dict.Get("Resources") is Core.PdfDictionary res
                && res.Get("Font") is Core.PdfDictionary fontDict)
            {
                var x = cv.marginLeft + pre.PadLeft;
                var inner = cv.flow.contentWidth - pre.PadLeft - pre.PadRight;
                if (ln.Center)
                    x += Math.Max(0, (inner - InstalledFaceAdvance(ln.Face, ln.Text, ln.FontPt)) / 2);
                var text = Compat.Format(inv, $"BT 0 0 0 rg 1 0 0 1 {x:F3} {cv.pageHeight - yTop - drop:F3} Tm ")
                    + PreLineRuns(fontDict, face.ttf, faceName, ln, inv) + "ET\n";
                if (pre.Clips)
                    text = Compat.Format(inv, $"q {cv.marginLeft + pre.PadLeft:F3} {cv.pageHeight - yTop - lineH:F3} {inner:F3} {lineH:F3} re W n\n") + text + "Q\n";
                held.Append(text);
            }
            yTop += lineH;
            prevBottomMargin = ln.ParagraphLine ? ln.MarginPt : 0;
        }
        yTop += pre.PadBottom;
        PaintShare(yTop);
        cv.flow.y = cv.pageHeight - yTop;
        cv.flow.lastWasHardBreak = false;
        // The cursor rests on the pre's box bottom, as after a table: in a flow whose text seats its first
        // baseline on the cursor the next text owes the same line-box drop, or its glyphs stand in the
        // pre's last line.
        if (!cv.uaFlow && !cv.profile.metricFlow)
        {
            cv.flow.pendingTableDrop = true;
            cv.flow.pendingTableDropFieldGrid = false;
        }
    }
}

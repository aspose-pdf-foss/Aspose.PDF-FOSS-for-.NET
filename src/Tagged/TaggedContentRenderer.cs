using Aspose.Pdf.Content;
using Aspose.Pdf.Core;
using Aspose.Pdf.Text;
using LS = Aspose.Pdf.LogicalStructure;

namespace Aspose.Pdf.Tagged;

/// <summary>
/// Renders the visible page content for a document authored purely through
/// <see cref="ITaggedContent"/> (headers, paragraphs, spans, lists, tables,
/// figures and links). A from-scratch tagged document starts with no pages;
/// without a render pass it would save with an empty page canvas even though
/// the logical structure carries the content.
///
/// The layout model:
///   - A4 page (595×842) with content area x ∈ [90, 505] and top y = 770.
///   - A text line of size s in a font with descent ratio d (the FontDescriptor
///     /Descent ÷ 1000) puts its baseline at flowTop − (1−d)·s and advances the
///     flow by exactly s; the clip box around a line is 1.16·s tall with its
///     bottom at baseline − d·s.
///   - Default fonts: Times New Roman 12 for body text, Arial Bold for headers
///     (H = 16 pt, H1..H6 = 18 16 14 12 10 9 pt) filled 0.3 0.3 0.3.
///   - Default block margins: P = 2 top / 2 bottom, headers H and H1..H6 =
///     9 9 7 6 5 4 3 top and bottom, everything else 0. An explicit margin
///     (AdjustPosition / StructureTextState.MarginInfo) replaces the block's
///     defaults; a paragraph placed through AdjustPosition without one has none.
///     Adjacent block margins add (no collapsing).
///   - PositionSettings.HorizontalAlignment: a paragraph's lines are centred,
///     right-aligned or justified (Justify spares the last line, FullJustify
///     spreads it too) inside its column; a header, link or figure is centred or
///     right-aligned as one box, a span likewise (FullJustify spreads its words).
///     Tables and cells keep the left edge; VerticalAlignment has no effect.
///   - Tables: fixed 100 pt columns starting at the content left + margin,
///     1 em row pitch, no cell padding; a cell-level margin shifts the cell
///     inside its column. Figures: explicit size, or pixels × 72/300 (300 dpi
///     is assumed regardless of the image's own density), or
///     pixels × 72/resolution when SetImage(path, resolution) was used.
///   - Spans flow as blocks unless PositionSettings.IsInLineParagraph continues
///     the current line at the pen position (+ own left margin). List roles
///     (L/LI/Lbl/LBody) are transparent; the leaf spans position everything.
///
/// Every rendered leaf is wrapped in marked content (/Tag &lt;&lt;/MCID n&gt;&gt; BDC …
/// EMC) and the structure tree is wired to it on the way out: elements become
/// indirect objects with /P and /Pg links, leaves carry their MCIDs in /K,
/// pages get /StructParents, links get a Link annotation + OBJR, and the
/// StructTreeRoot receives the /ParentTree + /ParentTreeNextKey.
/// </summary>
internal static partial class TaggedContentRenderer
{
    /// <summary>Try to lay out and render the authored structure tree onto
    /// pages. Never throws — on any failure the document is left as-is (an
    /// empty canvas), preserving the previous behaviour.</summary>
    internal static void TryRender(Document document, LS.StructureElement root)
    {
        try
        {
            new Engine(document).Render(root);
        }
        catch (Exception) when (Environment.GetEnvironmentVariable("ASPOSE_PDF_TAGGED_RENDER_STRICT") is null)
        {
            // Rendering is best-effort; the structure tree is already linked. Set the variable to
            // see what stopped it instead.
        }
    }

    private sealed partial class Engine
    {
        private const double PageW = 595.0;
        private const double PageH = 842.0;
        private const double ContentLeft = 90.0;
        private const double ContentBottom = 72.0;
        // The frame's top and right edges keep the A4 frame's margins (72 pt from the top, 90 pt
        // from the right) on whatever page is drawn: a caller's pre-added 1000 x 1500 page starts
        // its text at its own top margin, not 770 pt up from the bottom.
        private const double TopMargin = 72.0;
        private const double RightMargin = 90.0;
        private const double LineBox = 1.16;      // clip-box height in em
        private const double DefaultColumnWidth = 100.0;
        private const double DefaultParagraphMargin = 2.0; // P: 2 pt above and below
        // Default margin of an unleveled "H" header (the H1 margin at the 16 pt
        // H size) — probed on the tagged-TOC flow: caption pitch 9+16+9 = 34 pt.
        private const double UnleveledHeaderMargin = 9.0;
        private const double UnleveledHeaderSize = 16.0;
        // Font size and the margin above and below of the leveled headers H1..H6 (index =
        // level), probed: a header between two spans opens m below the first and closes m
        // above the second, the same margins the table-of-contents entries take per level.
        private static readonly double[] HeaderSizes = { UnleveledHeaderSize, 18, 16, 14, 12, 10, 9 };
        private static readonly double[] HeaderMargins = { UnleveledHeaderMargin, 9, 7, 6, 5, 4, 3 };

        private readonly Document _doc;

        // One /Font resource dictionary shared by every rendered page, so the
        // Type0 embedder reuses a single embedded program per face.
        private readonly PdfDictionary _sharedFontDict = new();

        private FontData _bodyFont = null!;    // Times New Roman
        private FontData _headerFont = null!;  // Arial Bold

        // ── per-page state ────────────────────────────────────────────
        private Page? _page;
        private ContentStreamBuilder? _cs;
        private int _nextMcid;
        private List<(int Mcid, LS.StructureElement El)> _mcids = new();
        private readonly List<(Page Page, List<(int Mcid, LS.StructureElement El)> Mcids)> _renderedPages = new();
        private bool _pageHasContent;

        // ── flow state ────────────────────────────────────────────────
        private double _contentRight = PageW - RightMargin;
        private double _flowTop;
        private bool _lineOpen;
        private double _lineBaseline;
        private double _lineSize;
        private double _penX;
        private double _lineBottomMargin;

        // Link elements that need an annotation, with the rect of their text.
        private readonly List<(LS.LinkElement El, Page Page, double LLX, double LLY, double URX, double URY)> _links = new();

        // Pre-existing content-less pages, consumed by NewPage before any page
        // is appended (see Render).
        private readonly Queue<Page> _reusablePages = new();
        // Headers bound to a table-of-contents page's title: they render as that title, nowhere else.
        private readonly HashSet<LS.StructureElement> _titleHeaders = new(ReferenceEqualityComparer.Instance);

        private void CollectTitleHeaders(LS.StructureElement el)
        {
            if (el is LS.TOCElement toc && toc.LinkedTitleHeader is { } title) _titleHeaders.Add(title);
            foreach (var child in el.ChildElements) CollectTitleHeaders(child);
        }

        /// <summary>True when the page carries no content stream bytes at all.</summary>
        private static bool PageHasNoContent(Page page)
        {
            try
            {
                var contents = page.Reader.Resolve(page.Dict.Get("Contents"));
                if (contents is null) return true;
                if (contents is PdfStream s) return s.RawData.Length == 0;
                if (contents is PdfArray arr)
                {
                    foreach (var item in arr)
                        if (page.Reader.ResolveStream(item) is { } cs && cs.RawData.Length > 0)
                            return false;
                    return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        private readonly Dictionary<byte[], double> _descentCache = new(ReferenceEqualityComparer.Instance);

        internal Engine(Document doc) => _doc = doc;

        internal void Render(LS.StructureElement root)
        {
            var body = FontRepository.TryFindFont("Times New Roman")?.SourceFontData;
            var header = ResolveStyled("Arial", FontStyles.Bold)
                         ?? FontRepository.TryFindFont("Arial")?.SourceFontData;
            if (body?.TtfData is null || header?.TtfData is null) return;
            _bodyFont = body;
            _headerFont = header;

            // Pages the caller pre-added but never drew on become the render's
            // first canvases, in order (probed: an authored tagged-TOC document
            // with one blank Pages.Add() saves with the TOC flow starting ON
            // that page — 4 pages total, not a leading blank plus 4).
            // A table-of-contents page keeps itself: its entries are laid out from the
            // headers that asked for them, after this render has placed those headers.
            foreach (var page in _doc.Pages.Where(page => page.TocInfo is null && PageHasNoContent(page)))
                _reusablePages.Enqueue(page);

            CollectTitleHeaders(root);
            WalkChildren(root);
            CloseLine();
            FlushPage();
            if (_renderedPages.Count == 0) return;

            WireStructure(root);
        }

        // ── tree walk ─────────────────────────────────────────────────

        private void WalkChildren(LS.StructureElement parent)
        {
            foreach (var child in parent.ChildElements)
            {
                switch (child)
                {
                    case LS.HeaderElement h:
                        RenderHeader(h);
                        break;
                    case LS.ParagraphElement p:
                        RenderParagraph(p);
                        break;
                    case LS.TableElement t:
                        RenderTable(t);
                        break;
                    case LS.IllustrationElement fig:
                        RenderFigure(fig);
                        break;
                    case LS.LinkElement link:
                        RenderLink(link);
                        break;
                    default:
                        if (!string.IsNullOrEmpty(child.ActualText))
                            RenderFlowSpan(child);
                        else
                            WalkChildren(child); // transparent container (L/LI/Lbl/LBody/Part/Sect/Div…)
                        break;
                }
            }
        }

        // ── page / line management ────────────────────────────────────

        private void EnsurePage()
        {
            if (_page is null) NewPage();
        }

        private void NewPage()
        {
            CloseLine();
            FlushPage();
            _page = _reusablePages.Count > 0 ? _reusablePages.Dequeue() : _doc.Pages.Add(PageW, PageH);
            EnsurePageFontResources(_page);
            _cs = new ContentStreamBuilder();
            _nextMcid = 0;
            _mcids = new List<(int, LS.StructureElement)>();
            var box = _page.MediaBox;
            _contentRight = box.URX - RightMargin;
            _flowTop = box.URY - TopMargin;
            _pageHasContent = false;
        }

        private void FlushPage()
        {
            if (_page is null || _cs is null) return;
            _page.AddContentStream(_cs.Build());
            _renderedPages.Add((_page, _mcids));
            _page = null;
            _cs = null;
        }

        private void EnsurePageFontResources(Page page)
        {
            var resources = page.Reader.ResolveDict(page.Dict.Get("Resources"));
            if (resources is null)
            {
                resources = new PdfDictionary();
                page.Dict.Set("Resources", resources);
            }
            resources.Set("Font", _sharedFontDict);
        }

        private void BlockStart(bool isInNewPage)
        {
            CloseLine();
            if (isInNewPage && _page is not null && _pageHasContent)
                NewPage();
            EnsurePage();
        }

        /// <summary>Close the open text line: advance the flow past it plus any
        /// bottom margins its inline spans carried.</summary>
        private void CloseLine()
        {
            if (!_lineOpen) return;
            _flowTop -= _lineSize + _lineBottomMargin;
            _lineOpen = false;
            _lineBottomMargin = 0;
        }

        /// <summary>Break the page when a box of <paramref name="height"/> won't
        /// fit above the bottom margin (only once the page has content).</summary>
        private void PageBreakIfNeeded(double height)
        {
            if (_page is null) { EnsurePage(); return; }
            if (_pageHasContent && _flowTop - height < ContentBottom)
                NewPage();
        }

        // ── shared helpers ────────────────────────────────────────────

        private static FontData? ResolveStyled(string family, FontStyles style)
        {
            try
            {
                if (style == 0) return FontRepository.TryFindFont(family)?.SourceFontData;
                return FontRepository.TryFindFont(family, style)?.SourceFontData;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Font for an element's inline text: its own StructureTextState
        /// (font/style), else the supplied base, else Times New Roman. Bold/italic
        /// picks the styled family variant so the glyph metrics track the face.</summary>
        private (FontData Font, float Size) ResolveRunFont(LS.StructureElement el, FontData? baseFont, float baseSize)
        {
            var st = el.StructureTextState;
            var font = st.Font?.SourceFontData ?? baseFont ?? _bodyFont;
            var size = st.FontSize > 0 ? st.FontSize : baseSize;
            var bold = (st.FontStyle & FontStyles.Bold) != 0;
            var italic = (st.FontStyle & FontStyles.Italic) != 0;
            if ((bold || italic) && font.FontName is { } name)
            {
                var styled = ResolveStyled(name, (bold ? FontStyles.Bold : 0) | (italic ? FontStyles.Italic : 0));
                if (styled?.TtfData is not null) font = styled;
            }
            if (font.TtfData is null) font = _bodyFont;
            return (font, size);
        }

        /// <summary>Baseline geometry uses the FontDescriptor
        /// /Descent value the embedder writes: the hhea descent · 1000 / unitsPerEm,
        /// truncated, / 1000 (Arial Bold: 434 / 2048 -> 0.211).</summary>
        private double DescentRatio(FontData font)
        {
            var ttf = font.TtfData!;
            if (_descentCache.TryGetValue(ttf, out var cached)) return cached;
            double ratio = 0.216;
            try
            {
                var parser = new TrueTypeParser(ttf);
                parser.Parse();
                if (parser.UnitsPerEm > 0 && parser.Descent != 0)
                    ratio = Math.Truncate(Math.Abs((double)parser.Descent) * 1000.0 / parser.UnitsPerEm) / 1000.0;
            }
            catch { /* a font program that does not parse leaves the fallback metrics in place */ }
            _descentCache[ttf] = ratio;
            return ratio;
        }

        private double Measure(FontData font, float size, string text)
            => Type0FontEmbedder.MeasureText(_sharedFontDict, font.TtfData!, font.FontName ?? "Font", text, size);

        /// <summary>Emit one positioned text chunk (BT…ET) in the current
        /// marked-content/clip context.</summary>
        private void EmitTextChunk(FontData font, float size, double x, double baseline,
            double r, double g, double b, string text)
        {
            var (resName, hex) = Type0FontEmbedder.Embed(
                _sharedFontDict, font.TtfData!, font.FontName ?? "Font", text);
            var cs = _cs!;
            cs.BeginText();
            cs.SetFont(resName, size);
            cs.SetFillColor(r, g, b);
            cs.SetTextMatrix(1, 0, 0, 1, x, baseline);
            cs.ShowTextHex(hex);
            cs.SetFillGray(0);
            cs.EndText();
        }

        private void RecordMcid(int mcid, LS.StructureElement el) => _mcids.Add((mcid, el));

        /// <summary>Resolve an element's layout request: explicit margin (which
        /// replaces the block's defaults), page break and inline flags.</summary>
        private static (MarginInfo? Margin, bool NewPage, bool Inline) Position(LS.StructureElement el)
            => (el._positionMargin ?? el.StructureTextState.MarginInfo, el._posInNewPage, el._posInline);

        private static string BlockText(LS.StructureElement block)
        {
            if (!string.IsNullOrEmpty(block.ActualText)) return block.ActualText;
            var sb = new System.Text.StringBuilder();
            foreach (var child in block.ChildElements.Where(child => !string.IsNullOrEmpty(child.ActualText)))
                sb.Append(child.ActualText);
            return sb.ToString();
        }

        // ── headers ───────────────────────────────────────────────────

        private static int HeaderLevel(LS.StructureElement header)
        {
            var s = header.Role; // "H1".."H6" or "H"
            if (s.Length == 2 && s[0] == 'H' && s[1] >= '1' && s[1] <= '6')
                return s[1] - '0';
            return 0; // unleveled "H"
        }

        /// <summary>The entry a header asked for on its table-of-contents page: a heading the
        /// page's TOC layout draws on save, naming the page the header has just landed on.</summary>
        private void AddTocEntry(Page tocPage, LS.StructureElement header, LS.StructureElement item, int level,
            string text, double baseline)
        {
            tocPage.Paragraphs.Add(new Heading(level > 0 ? level : 1)
            {
                TaggedEntry = (header, item),
                TocPage = tocPage,
                IsInList = true,
                DestinationPage = _page,
                Top = baseline,
                Text = text,
            });
        }

        private void RenderHeader(LS.HeaderElement header)
        {
            if (_titleHeaders.Contains(header)) return;
            var text = BlockText(header);
            if (string.IsNullOrEmpty(text)) return;

            int level = HeaderLevel(header);
            double size = HeaderSizes[level];
            // Every header carries its level's margin above and below; the
            // unleveled "H" carries the H1 margin (9 pt) at its 16 pt size —
            // probed on the tagged-TOC flow: unleveled-H pitch 9+16+9 = 34 pt.
            // Explicit margins replace the defaults.
            var (margin, newPage, _) = Position(header);
            double mTop = margin?.Top ?? HeaderMargins[level];
            double mBottom = margin?.Bottom ?? HeaderMargins[level];
            double mLeft = margin?.Left ?? 0;

            BlockStart(newPage);
            // The break budget is the whole block — line plus BOTH margins
            // (probed: the 21st TOC caption would still fit its bare line above
            // the bottom margin, yet the expected output breaks; the block's own
            // bottom margin is part of the fit test). The top margin is charged
            // on whichever page the block actually lands on.
            PageBreakIfNeeded(mTop + size + mBottom);
            _flowTop -= mTop;

            double d = DescentRatio(_headerFont);
            double x = ContentLeft + mLeft;
            if (PlacesBox(header._posHAlign))
                x = AlignedX(header._posHAlign, x, _contentRight - (margin?.Right ?? 0),
                    Measure(_headerFont, (float)size, text));
            double baseline = _flowTop - (1 - d) * size;
            var mcid = _nextMcid++;

            var cs = _cs!;
            cs.SaveState();
            cs.BeginMarkedContent(header.Role, mcid);
            cs.SaveState();
            cs.Rectangle(x, baseline - d * size, _contentRight - x, LineBox * size);
            cs.Clip();
            EmitTextChunk(_headerFont, (float)size, x, baseline, 0.3, 0.3, 0.3, text);
            cs.RestoreState();
            cs.EndMarkedContent();
            cs.RestoreState();

            RecordMcid(mcid, header);
            _pageHasContent = true;
            _flowTop -= size + mBottom;
            if (header.TocEntry is { } entry)
                AddTocEntry(entry.TocPage, header, entry.Item, level, text, baseline);
        }

        // ── paragraphs (with inline runs + wrapping) ──────────────────

        private readonly record struct Run(LS.StructureElement El, string Text, FontData Font, float Size);
        private readonly record struct Chunk(int RunIdx, double X, double Baseline, string Text, int Line);

        /// <summary>Where a wrapped line ends: the pen after its last chunk, and the width of
        /// the spaces it closes with (kept on the line, but not part of a right-aligned or
        /// justified line's text).</summary>
        private readonly record struct LineEnd(double Pen, double Trailing);

        /// <summary>A wrapped paragraph: the chunks to show, how many lines they fell on, the
        /// baseline the last line sits on, and each line's end.</summary>
        private readonly record struct WrappedParagraph(List<Chunk> Chunks, int LineCount, double LastBaseline,
            List<LineEnd> Ends);

        private void RenderParagraph(LS.StructureElement para)
        {
            var baseFont = para.StructureTextState.Font?.SourceFontData ?? _bodyFont;
            if (baseFont.TtfData is null) baseFont = _bodyFont;
            float baseSize = para.StructureTextState.FontSize > 0 ? para.StructureTextState.FontSize : 12f;

            var runs = CollectParagraphRuns(para, baseFont, baseSize);
            if (runs.Count == 0) return;

            // Default paragraph margins are 2 pt above and below; an explicit
            // margin replaces them, and a paragraph placed through AdjustPosition
            // without one has none.
            var (margin, newPage, _) = Position(para);
            double unstated = para._posAdjusted ? 0 : DefaultParagraphMargin;
            double mTop = margin?.Top ?? unstated;
            double mBottom = margin?.Bottom ?? unstated;
            double left = ContentLeft + (margin?.Left ?? 0);
            double right = _contentRight - (margin?.Right ?? 0);
            if (right <= left + 10) right = left + 10;

            BlockStart(newPage);
            // Same block-budget break rule as headers: the line plus both
            // margins must fit (probed: the paragraph after the 24th data
            // header breaks to the next page although its bare line would fit).
            PageBreakIfNeeded(mTop + baseSize + mBottom);
            _flowTop -= mTop;

            double d = DescentRatio(baseFont);
            double pitch = baseSize; // 1 em leading
            var wrapped = WrapParagraphRuns(runs, left, right, _flowTop - (1 - d) * baseSize, pitch);
            var (chunks, clipLeft) = AlignParagraphLines(runs, wrapped, left, right, para._posHAlign);

            EmitParagraphChunks(runs, chunks, clipLeft,
                wrapped.LastBaseline - d * baseSize, wrapped.LineCount * LineBox * baseSize);

            _pageHasContent = true;
            _flowTop -= wrapped.LineCount * pitch + mBottom;
        }

        /// <summary>Inline runs: the paragraph's children (spans/quotes), or the paragraph's own
        /// text.</summary>
        private List<Run> CollectParagraphRuns(LS.StructureElement para, FontData baseFont, float baseSize)
        {
            var runs = new List<Run>();
            if (para.ChildElements.Count > 0)
            {
                foreach (var child in para.ChildElements)
                {
                    var t = child.ActualText;
                    if (string.IsNullOrEmpty(t)) continue;
                    var (font, size) = ResolveRunFont(child, baseFont, baseSize);
                    runs.Add(new Run(child, t, font, size));
                }
            }
            else if (!string.IsNullOrEmpty(para.ActualText))
            {
                runs.Add(new Run(para, para.ActualText, baseFont, baseSize));
            }
            return runs;
        }

        /// <summary>Greedy wrap with eager spaces: a space is emitted while it fits, a word that
        /// doesn't fit opens the next line (the separator space is consumed by the break).</summary>
        private WrappedParagraph WrapParagraphRuns(List<Run> runs, double left, double right,
            double firstBaseline, double pitch)
        {
            var chunks = new List<Chunk>();
            var ends = new List<LineEnd>();
            var baseline = firstBaseline;
            int lineCount = 1;
            double pen = left;
            double trailing = 0;
            var sb = new System.Text.StringBuilder();
            int sbRun = -1;
            double sbX = left;

            void FlushChunk()
            {
                if (sbRun >= 0 && sb.Length > 0)
                    chunks.Add(new Chunk(sbRun, sbX, baseline, sb.ToString(), lineCount - 1));
                sb.Clear();
            }

            for (var r = 0; r < runs.Count; r++)
            {
                var run = runs[r];
                FlushChunk();
                sbRun = r;
                sbX = pen;
                var text = run.Text;
                int i = 0;
                while (i < text.Length)
                {
                    if (text[i] == ' ')
                    {
                        double spaceW = Measure(run.Font, run.Size, " ");
                        if (pen + spaceW <= right + 0.01)
                        {
                            sb.Append(' ');
                            pen += spaceW;
                            trailing += spaceW;
                        }
                        else
                        {
                            FlushChunk();
                            ends.Add(new LineEnd(pen, trailing));
                            trailing = 0;
                            baseline -= pitch;
                            lineCount++;
                            pen = left;
                            sbX = left;
                        }
                        i++;
                        continue;
                    }
                    int end = text.IndexOf(' ', i);
                    if (end < 0) end = text.Length;
                    var word = text.Substring(i, end - i);
                    double wordW = Measure(run.Font, run.Size, word);
                    if (pen > left + 0.01 && pen + wordW > right + 0.01)
                    {
                        FlushChunk();
                        ends.Add(new LineEnd(pen, trailing));
                        baseline -= pitch;
                        lineCount++;
                        pen = left;
                        sbX = left;
                    }
                    sb.Append(word);
                    pen += wordW;
                    trailing = 0;
                    i = end;
                }
            }
            FlushChunk();
            ends.Add(new LineEnd(pen, trailing));
            return new WrappedParagraph(chunks, lineCount, baseline, ends);
        }

        /// <summary>Emit: outer q; first run's BDC; one whole-block clip; each run's chunks inside
        /// its own BDC; the clip closes before the last EMC.</summary>
        private void EmitParagraphChunks(List<Run> runs, List<Chunk> chunks, double left,
            double clipBottom, double clipHeight)
        {
            var cs = _cs!;
            cs.SaveState();
            int currentRun = -1;
            bool clipEmitted = false;
            foreach (var chunk in chunks)
            {
                if (chunk.RunIdx != currentRun)
                {
                    if (currentRun >= 0) cs.EndMarkedContent();
                    currentRun = chunk.RunIdx;
                    var el = runs[currentRun].El;
                    var mcid = _nextMcid++;
                    cs.BeginMarkedContent(el.Role, mcid);
                    RecordMcid(mcid, el);
                    if (!clipEmitted)
                    {
                        cs.SaveState();
                        cs.Rectangle(left, clipBottom, _contentRight - left, clipHeight);
                        cs.Clip();
                        clipEmitted = true;
                    }
                }
                var run = runs[chunk.RunIdx];
                EmitTextChunk(run.Font, run.Size, chunk.X, chunk.Baseline, 0, 0, 0, chunk.Text);
                // A link inside a paragraph is a link too: each piece of its text gets the
                // annotation (and OBJR) a standalone link gets, 1.1 em tall from a descent below
                // the baseline. Only a link met on its own used to.
                if (run.El is LS.LinkElement inlineLink && chunk.Text.Trim().Length > 0)
                {
                    var d = DescentRatio(run.Font);
                    _links.Add((inlineLink, _page!, chunk.X, chunk.Baseline - d * run.Size,
                        chunk.X + Measure(run.Font, run.Size, chunk.Text.TrimEnd()), chunk.Baseline + (1.1 - d) * run.Size));
                }
            }
            if (clipEmitted) cs.RestoreState();
            if (currentRun >= 0) cs.EndMarkedContent();
            cs.RestoreState();
        }


        // ── flowing spans (list content, standalone spans) ────────────

        private void RenderFlowSpan(LS.StructureElement el)
        {
            var text = el.ActualText;
            if (string.IsNullOrEmpty(text)) return;

            var (margin, newPage, inline) = Position(el);
            var (font, size) = ResolveRunFont(el, null, 12f);
            double d = DescentRatio(font);

            double x;
            if (inline && _lineOpen)
            {
                x = _penX + (margin?.Left ?? 0);
            }
            else
            {
                CloseLine();
                if (newPage && _page is not null && _pageHasContent) NewPage();
                EnsurePage();
                _flowTop -= margin?.Top ?? 0;
                PageBreakIfNeeded(size);
                x = ContentLeft + (margin?.Left ?? 0);
                _lineBaseline = _flowTop - (1 - d) * size;
                _lineSize = size;
                _lineOpen = true;
            }
            var pieces = PlaceSpan(el._posHAlign, new Run(el, text, font, size), x,
                _contentRight - (margin?.Right ?? 0), _lineBaseline);
            x = pieces[0].X;

            var mcid = _nextMcid++;
            var cs = _cs!;
            cs.SaveState();
            cs.BeginMarkedContent(el.Role, mcid);
            cs.SaveState();
            cs.Rectangle(x, _lineBaseline - d * size, _contentRight - x, LineBox * size);
            cs.Clip();
            foreach (var piece in pieces)
                EmitTextChunk(font, size, piece.X, _lineBaseline, 0, 0, 0, piece.Text);
            cs.RestoreState();
            cs.EndMarkedContent();
            cs.RestoreState();

            RecordMcid(mcid, el);
            _pageHasContent = true;
            _penX = pieces[^1].X + Measure(font, size, pieces[^1].Text);
            _lineBottomMargin += margin?.Bottom ?? 0;
        }

        // ── links ─────────────────────────────────────────────────────

        private void RenderLink(LS.LinkElement link)
        {
            var text = BlockText(link);
            if (string.IsNullOrEmpty(text)) return;

            var (margin, newPage, _) = Position(link);
            var (font, size) = ResolveRunFont(link, null, 12f);
            double d = DescentRatio(font);

            BlockStart(newPage);
            _flowTop -= margin?.Top ?? 0;
            PageBreakIfNeeded(size);

            double width = Measure(font, size, text);
            double x = AlignedX(link._posHAlign, ContentLeft + (margin?.Left ?? 0),
                _contentRight - (margin?.Right ?? 0), width);
            double baseline = _flowTop - (1 - d) * size;
            var mcid = _nextMcid++;

            var cs = _cs!;
            cs.SaveState();
            cs.BeginMarkedContent(link.Role, mcid);
            // Underline bar: text-width wide, size/20 thick, its bottom at
            // baseline − 0.9·descent.
            cs.SaveState();
            cs.SetFillColor(0, 0, 1);
            cs.SetMatrix(1, 0, 0, 1, x, baseline - 0.9 * d * size);
            cs.Rectangle(0, 0, width, size / 20.0);
            cs.FillEvenOdd();
            cs.RestoreState();
            cs.SaveState();
            cs.Rectangle(x, baseline - d * size, _contentRight - x, LineBox * size);
            cs.Clip();
            EmitTextChunk(font, size, x, baseline, 0, 0, 1, text);
            cs.RestoreState();
            cs.EndMarkedContent();
            cs.RestoreState();

            RecordMcid(mcid, link);
            _pageHasContent = true;
            _flowTop -= size + (margin?.Bottom ?? 0);

            // The annotation rectangle is 1.1 em tall with its bottom at
            // baseline − descent.
            _links.Add((link, _page!, x, baseline - d * size, x + width, baseline + (1.1 - d) * size));
        }

        // ── figures ───────────────────────────────────────────────────

        /// <summary>An SVG file: named .svg, or markup whose first bytes open an svg element.</summary>
        private static bool IsSvg(string path, byte[] data)
        {
            if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return true;
            var head = System.Text.Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 512));
            return head.TrimStart('﻿', ' ', '\r', '\n', '\t').StartsWith("<", StringComparison.Ordinal)
                && head.IndexOf("<svg", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void RenderFigure(LS.IllustrationElement fig)
        {
            var path = fig.ImagePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            byte[] data;
            try { data = File.ReadAllBytes(path); }
            catch { return; }

            // An SVG figure is rasterised; every other picture goes through the decoders
            // Page.AddImage uses (GIF, BMP, TIFF and the rest), where it was all read as a
            // JPEG and an SVG, BMP or GIF figure embedded as an image 0 pixels wide.
            if (IsSvg(path, data) && ImageRasterizer.RasterizeSvg(data) is { } raster) data = raster;
            ImageStamp stamp;
            try
            {
                stamp = ImageStamp.FromEncodedBytes(data);
            }
            catch { return; }

            // Explicit dimensions win; otherwise pixels scale at 72/300 (300 dpi
            // is assumed regardless of the image's own density),
            // or 72/resolution when SetImage(path, resolution) supplied one.
            double w, h;
            if (fig.ImageWidth > 0 && fig.ImageHeight > 0)
            {
                w = fig.ImageWidth;
                h = fig.ImageHeight;
            }
            else
            {
                double scale = 72.0 / (fig.Resolution > 0 ? fig.Resolution : 300);
                w = stamp.PixelWidth * scale;
                h = stamp.PixelHeight * scale;
            }

            var (margin, newPage, _) = Position(fig);
            BlockStart(newPage);
            _flowTop -= margin?.Top ?? 0;
            PageBreakIfNeeded(h);

            double x = AlignedX(fig._posHAlign, ContentLeft + (margin?.Left ?? 0),
                _contentRight - (margin?.Right ?? 0), w);
            double top = _flowTop;
            var resName = stamp.RegisterXObject(_page!);
            var mcid = _nextMcid++;

            var cs = _cs!;
            cs.SaveState();
            cs.BeginMarkedContent(fig.Role, mcid);
            cs.SaveState();
            cs.SetMatrix(w, 0, 0, h, x, top - h);
            cs.DrawXObject(resName);
            cs.RestoreState();
            cs.EndMarkedContent();
            cs.RestoreState();

            RecordMcid(mcid, fig);
            _pageHasContent = true;
            _flowTop = top - h - (margin?.Bottom ?? 0);
        }

        // ── tables ────────────────────────────────────────────────────

        private void RenderTable(LS.TableElement table)
        {
            var rows = TableRows(table);
            if (rows.Count == 0) return;

            var (margin, newPage, _) = Position(table);
            BlockStart(newPage);
            _flowTop -= margin?.Top ?? 0;

            double tableLeft = ContentLeft + (margin?.Left ?? 0);
            const double rowSize = 12.0;
            int repeating = Math.Max(0, Math.Min(table.RepeatingRowsCount, rows.Count));

            var cs = _cs!;
            // The columns a cell spanning rows still holds, with the rows it holds them for after the current one.
            var held = new Dictionary<int, int>();
            cs.SaveState();
            // The whole table gets wrapped in its own marked content;
            // the id stays unreferenced in the structure tree (the cells carry
            // the real content links).
            cs.BeginMarkedContent(table.Role, _nextMcid++);

            for (var r = 0; r < rows.Count; r++)
            {
                if (_pageHasContent && _flowTop - rowSize < ContentBottom)
                {
                    // Continue on a fresh page, re-rendering the repeating
                    // header rows (visual only — their structure elements keep
                    // the first occurrence's marked content).
                    cs.EndMarkedContent();
                    cs.RestoreState();
                    NewPage();
                    cs = _cs!;
                    cs.SaveState();
                    cs.BeginMarkedContent(table.Role, _nextMcid++);
                    for (var hr = 0; hr < repeating && hr < r; hr++)
                        RenderTableRow(cs, rows[hr], tableLeft, rowSize, new Dictionary<int, int>(), register: false);
                }
                RenderTableRow(cs, rows[r], tableLeft, rowSize, held, register: true);
            }

            cs.EndMarkedContent();
            cs.RestoreState();
            _pageHasContent = true;
            _flowTop -= margin?.Bottom ?? 0;
        }

        /// <summary>A table's rows in authored order: row groups (THead/TBody/TFoot) are transparent, direct TR
        /// children take part too.</summary>
        private static List<LS.TableTRElement> TableRows(LS.TableElement table)
        {
            var rows = new List<LS.TableTRElement>();
            foreach (var child in table.ChildElements)
            {
                if (child is LS.TableTRElement tr) rows.Add(tr);
                else if (child is LS.TableTHeadElement or LS.TableTBodyElement or LS.TableTFootElement)
                    foreach (var sub in child.ChildElements)
                        if (sub is LS.TableTRElement str) rows.Add(str);
            }
            return rows;
        }

        private void RenderTableRow(ContentStreamBuilder cs, LS.TableTRElement row,
            double tableLeft, double rowSize, Dictionary<int, int> held, bool register)
        {
            var top = _flowTop;
            _flowTop = top - DrawTableRow(cs, row, tableLeft, DefaultColumnWidth, rowSize, top, held, register);
            _pageHasContent = true;
        }

        /// <summary>Draw a row from <paramref name="top"/> down and return its height. Each cell takes as many
        /// columns as it spans, after the columns a cell above still holds; its text wraps at its width, the row
        /// is as tall as its tallest cell, and each cell is centred in the height it spans (the rows below a cell
        /// spanning rows taken at the default height). A table inside a cell is drawn in it, its columns sharing
        /// the cell's width.</summary>
        private double DrawTableRow(ContentStreamBuilder cs, LS.TableTRElement row, double left, double columnWidth,
            double rowSize, double top, Dictionary<int, int> held, bool register)
        {
            var heldAbove = held.Where(h => h.Value > 0).Select(h => h.Key).ToHashSet();
            var cells = new List<(LS.StructureElement Cell, double X, double Width, int RowSpan, double Height)>();
            int col = 0;
            foreach (var cell in row.ChildElements)
            {
                if (cell is not (LS.TableTDElement or LS.TableTHElement)) continue;
                while (heldAbove.Contains(col)) col++;
                var (colSpan, rowSpan) = CellSpans(cell);
                var (cellMargin, _, _) = Position(cell);
                double x = left + col * columnWidth + (cellMargin?.Left ?? 0);
                double width = colSpan * columnWidth - (cellMargin?.Left ?? 0);
                cells.Add((cell, x, width, rowSpan, CellHeight(cell, width, rowSize)));
                for (var c = col; c < col + colSpan && rowSpan > 1; c++) held[c] = rowSpan - 1;
                col += colSpan;
            }
            foreach (var c in heldAbove) held[c]--;
            var height = cells.Where(c => c.RowSpan == 1).Select(c => c.Height).DefaultIfEmpty(rowSize).Max();
            foreach (var (cell, x, width, rowSpan, cellHeight) in cells)
            {
                var drop = (height + (rowSpan - 1) * rowSize - cellHeight) / 2;
                if (cell.ChildElements.OfType<LS.TableElement>().FirstOrDefault() is { } nested)
                    DrawNestedTable(cs, nested, x, width, rowSize, top - drop, register);
                else
                    DrawCellText(cs, cell, x, width, rowSize, top - drop, register);
            }
            return height;
        }

        /// <summary>The height a cell's content takes at <paramref name="width"/>: its wrapped lines one em apart, or
        /// the rows of a table inside it.</summary>
        private double CellHeight(LS.StructureElement cell, double width, double rowSize)
        {
            if (cell.ChildElements.OfType<LS.TableElement>().FirstOrDefault() is { } nested)
                return Math.Max(rowSize, TableRows(nested).Count * rowSize);
            var text = BlockText(cell);
            if (string.IsNullOrEmpty(text)) return rowSize;
            var (font, size) = ResolveRunFont(cell, null, 12f);
            return rowSize + (WrapCellText(font, size, text, width).Count - 1) * size;
        }

        private static (int ColSpan, int RowSpan) CellSpans(LS.StructureElement cell) => cell switch
        {
            LS.TableTDElement td => (Math.Max(1, td.ColSpan), Math.Max(1, td.RowSpan)),
            LS.TableTHElement th => (Math.Max(1, th.ColSpan), Math.Max(1, th.RowSpan)),
            _ => (1, 1),
        };

        /// <summary>A cell's text, its lines wrapped at the cell's width one em apart under one clip, in the cell's
        /// marked content; the height it takes.</summary>
        private double DrawCellText(ContentStreamBuilder cs, LS.StructureElement cell, double x, double width,
            double rowSize, double top, bool register)
        {
            var text = BlockText(cell);
            if (string.IsNullOrEmpty(text)) return rowSize;
            var (font, size) = ResolveRunFont(cell, null, 12f);
            double d = DescentRatio(font);
            var lines = WrapCellText(font, size, text, width);
            double below = (lines.Count - 1) * size;
            var mcid = _nextMcid++;
            cs.SaveState();
            cs.BeginMarkedContent(cell.Role, mcid);
            cs.SaveState();
            cs.Rectangle(x, top - rowSize - below, width, LineBox * size + below);
            cs.Clip();
            for (var i = 0; i < lines.Count; i++)
                EmitTextChunk(font, size, x, top - (1 - d) * size - i * size, 0, 0, 0, lines[i]);
            cs.RestoreState();
            cs.EndMarkedContent();
            cs.RestoreState();
            if (register) RecordMcid(mcid, cell);
            return rowSize + below;
        }

        /// <summary>Greedy word wrap at <paramref name="width"/>; a word wider than the cell stays whole on its line.</summary>
        private List<string> WrapCellText(FontData font, float size, string text, double width)
        {
            var lines = new List<string>();
            var line = new System.Text.StringBuilder();
            foreach (var word in text.Split(' '))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && Measure(font, size, candidate) > width + 0.01)
                {
                    lines.Add(line.ToString());
                    line.Clear().Append(word);
                }
                else line.Clear().Append(candidate);
            }
            lines.Add(line.ToString());
            return lines;
        }

        /// <summary>A table inside a cell: its rows from the cell's top, its columns sharing the cell's width; the height
        /// it takes.</summary>
        private double DrawNestedTable(ContentStreamBuilder cs, LS.TableElement table, double left, double width,
            double rowSize, double top, bool register)
        {
            var rows = TableRows(table);
            if (rows.Count == 0) return rowSize;
            var columns = rows.Max(r => r.ChildElements.Where(c => c is LS.TableTDElement or LS.TableTHElement).Sum(c => CellSpans(c).ColSpan));
            var held = new Dictionary<int, int>();
            var y = top;
            foreach (var row in rows)
                y -= DrawTableRow(cs, row, left, width / Math.Max(1, columns), rowSize, y, held, register);
            return top - y;
        }

        // ── structure wiring ──────────────────────────────────────────

        /// <summary>Wire the structure tree to the rendered marked content:
        /// every element becomes an indirect object with /P (and /Pg for
        /// content leaves), leaf /K entries carry the MCIDs, pages get
        /// /StructParents, links get their annotation + OBJR, and the
        /// StructTreeRoot receives /ParentTree + /ParentTreeNextKey.</summary>
        private void WireStructure(LS.StructureElement root)
        {
            var structRootDict = (root._parent as LS.StructTreeRootElement)?._dict
                ?? _doc.Reader.ResolveDict(_doc.Catalog.Get("StructTreeRoot"));
            if (structRootDict is null) return;

            // Number every element in the tree (the /K arrays and the parent
            // tree reference them indirectly) and link /P + /K.
            var refs = StructureWiring.NumberAndLink(_doc, root, structRootDict);

            // Leaf /K MCIDs + /Pg + the per-page parent-tree arrays.
            var nums = new PdfArray();
            var nextKey = 0;
            foreach (var (page, mcids) in _renderedPages)
            {
                var key = nextKey++;
                page.Dict.Set("StructParents", new PdfInteger(key));

                var maxMcid = -1;
                foreach (var (mcid, _) in mcids) maxMcid = Math.Max(maxMcid, mcid);
                var pageArr = new PdfArray();
                for (var i = 0; i <= maxMcid; i++) pageArr.Add(PdfNull.Instance);

                foreach (var (mcid, el) in mcids)
                {
                    if (refs.TryGetValue(el._dict, out var elRef))
                        pageArr.ReplaceAt(mcid, elRef);
                    AddLeafMcid(el, mcid);
                    _doc.PendingStructPgFixups.Add((el._dict, page));
                }
                nums.Add(new PdfInteger(key));
                nums.Add(pageArr);
            }
            nextKey = WireLinkStructure(nums, nextKey, refs);

            var parentTree = new PdfDictionary();
            parentTree.Set("Nums", nums);
            structRootDict.Set("ParentTree", parentTree);
            structRootDict.Set("ParentTreeNextKey", new PdfInteger(nextKey));
        }

        /// <summary>Add a marked-content id to a leaf element's /K (a bare int
        /// for the first, an array once there are several).</summary>
        private static void AddLeafMcid(LS.StructureElement el, int mcid)
        {
            switch (el._dict.Get("K"))
            {
                case null:
                    el._dict.Set("K", new PdfInteger(mcid));
                    break;
                case PdfInteger first:
                    var arr = new PdfArray();
                    arr.Add(first);
                    arr.Add(new PdfInteger(mcid));
                    el._dict.Set("K", arr);
                    break;
                case PdfArray existing:
                    existing.Add(new PdfInteger(mcid));
                    break;
            }
        }
    }
}

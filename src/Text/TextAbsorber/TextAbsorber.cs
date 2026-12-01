using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

/// <summary>
/// Extracts text from PDF pages by parsing content streams.
/// </summary>
public sealed partial class TextAbsorber
{
    private static readonly bool GridDebug =
        Environment.GetEnvironmentVariable("ASPOSE_FOSS_GRIDDEBUG") == "1";

    private readonly StringBuilder _text = new();

    // Track Y positions for each text line to enable visual-order sorting.
    // Each entry corresponds to a line boundary in _text.
    private readonly List<double> _lineYPositions = new();

    // Per-line page-space start X (leftmost run) and effective font size (Tf size ×
    // text-matrix scale × CTM scale), recorded in lockstep with _lineYPositions.
    // X orders same-row segments left-to-right when lines merge; the effective font
    // size scales the row-merge tolerance (a label/value pair whose baselines differ
    // by less than ~half the smaller font share a visual row).
    private readonly List<double> _lineXPositions = new();

    private readonly List<double> _lineFontSizes = new();

    // Whether every run on the line so far was a minority-rotated run (upright-
    // dominant page). Such lines take an UPWARD box [y, y+fs] in row formation
    // instead of the upright descender box.
    private readonly List<bool> _lineIsRotated = new();

    private bool _currentLineIsRotated;

    // Per-line font descent MAGNITUDE as a fraction of the font size (0.2 when
    // unknown). The row-formation line box is anchored on the line's TRUE
    // descent line — bottom = baseline − descent·fs — not a fixed 0.2 em
    // (holds to ±0.004pt across Helvetica/Times/Courier and a
    // descriptor-override fixture; a deep-descent font drops its box enough
    // to release a small label riding above a large-font row).
    private readonly List<double> _lineDescents = new();

    private double _currentLineDescent = 0.2;

    // Device-space baseline Y of the line's first minority-rotated run: row
    // placement for such lines works in the page frame (box [y, y+fs] up from
    // the anchor), not in the rotated-projection frame the internal line
    // tracking uses.
    private double _currentLineDevY = double.NaN;

    private double _currentLineEffFs = double.NaN;

    // Leftmost PAGE-space X of the line being built (full axis-aligned CTM applied —
    // scale AND translation, unlike the grid's _lineStartPageX which is calibrated to
    // translation-only). _rowXLineOffset detects line changes like TrackLineStart.
    private double _currentLineRowX = double.NaN;

    private int _rowXLineOffset = -1;

    /// <summary>Track the current line's leftmost page-space X for row ordering.
    /// Call before appending the run's text.</summary>
    private void TrackRowX(double rowX)
    {
        if (double.IsNaN(rowX)) return;
        int ls = CurrentLineStart();
        if (ls != _rowXLineOffset) { _rowXLineOffset = ls; _currentLineRowX = rowX; }
        else if (double.IsNaN(_currentLineRowX) || rowX < _currentLineRowX) _currentLineRowX = rowX;
    }

    // The line start the last walk found, and the text length it was found at.
    private int _lineScanStart = -1;
    private int _lineScanLength = -1;

    /// <summary>The offset where the line being built starts: the text after the last newline.
    /// The walk back resumes from where the last one ended while the text has only grown since
    /// (every show appends), instead of crossing the whole line again: a sheet set as a grid of
    /// a million space glyphs made that walk grow with every glyph on the line.</summary>
    private int CurrentLineStart()
    {
        var length = _text.Length;
        var walked = _lineScanLength >= 0 && _lineScanLength <= length ? _lineScanLength : 0;
        var ls = length;
        while (ls > walked && _text[ls - 1] != '\n') ls--;
        if (ls == walked && walked > 0) ls = _lineScanStart;
        _lineScanStart = ls;
        _lineScanLength = length;
        return ls;
    }

    /// <summary>Text before the last walk's end was taken off or rewritten: the next walk starts over.</summary>
    private void ForgetLineStart() => _lineScanLength = -1;

    private double _currentLineY = double.NaN;

    // Page-space Y offset (accumulated CTM translation, localCmTy) in effect when the
    // current line's Y was established. _currentLineY is tracked in TEXT space (so it can
    // be compared against text-space refs for line-break decisions), but line SORTING needs
    // absolute page-space Y — so RecordLineY stores (_currentLineY + _currentLineCmTy).
    // Without this, text drawn inside a translated Form XObject (e.g. a widget appearance
    // placed by a `cm` translation) sorts by its local Tm Y instead of its page position.
    private double _currentLineCmTy;

    // Counts text-showing operators (Tj/TJ/'/") seen while extracting the current
    // page (including nested Form XObjects). Used to emit the "no text operators"
    // diagnostic when TextSearchOptions.LogTextExtractionErrors is enabled.
    private int _textShowingOpCount;

    // ── Pure-mode character-grid layout ─────────────────────────────────────
    // Pure mode lays runs out on a per-page character grid (pdftotext -layout style)
    // rather than emitting round(gap / spaceWidth) spaces per inter-run gap. Each run is
    // placed at an absolute character column = round((runPageX − lineStartX) / cellWidth),
    // and spaces pad from the current output column. This produces
    // fixed-column spacing (a long label eats its column budget → 1 space; a short label →
    // many spaces up to the shared value column) where a per-gap divisor cannot.
    private double _pageCellWidth;       // page grid cell width (≈ mean glyph advance); 0 = disabled

    // Ceiled dominant device font size from the page pre-scan (blank-row thresholds).
    private double _pageDominantFs;

    // Grid origin: the page's MediaBox left edge. The absolute column grid is
    // anchored at the PAGE edge, not at coordinate 0 — a shifted MediaBox
    // (engineering sheets placing the origin mid-page) shifts every column
    // boundary with it. 0 for ordinary pages.
    private double _pageGridOriginX;

    // True when the page's text is predominantly sideways (rotation in the
    // composed matrix). The grid then lives in the READING frame (projected
    // coordinates). On an upright-dominant page a minority rotated run (edge
    // annotations, vertical form labels) instead grids at its DEVICE x — the
    // horizontal position of its vertical baseline.
    private bool _pageRotDominant;

    // True when this page inserted inter-run gap spaces on some line — the signal
    // that it has a column layout worth padding to a fixed width (see Visit(Document)).
    private bool _sawIntraLineGapSpaces;

    private double _lineStartPageX = double.NaN; // page-space X of the current line's first run

    private int _lineStartTextOffset;    // _text offset where the current line's text begins

    // ── hOCR searchable-overlay reconstruction ──────────────────────────────
    // A page produced by Document.Convert(hOCR) carries every recognised word as its
    // own invisible (Tr 3) BT/Td/Tj block. The streaming extractor would emit one word
    // per line; instead we collect those invisible runs and rebuild the page on a
    // page-absolute character grid (leading + column spacing + blank rows), matching
    // the expected Pure-mode OCR layout. Only engaged in Pure mode when the
    // page is dominated by such runs (see RebuildOcrOverlayPage), so normal PDFs are
    // untouched.
    private readonly List<(string text, double x, double y, double fs, double width)> _ocrRuns = new();

    private bool _collectOcrRuns;

    // Type3 /Widths cache per font dict: FirstChar + per-code advances scaled by
    // FontMatrix[0] into text space (identity matrix for Figma's fonts, 0.001 for
    // classic Type3). FontMetrics has no Type3 support, and the 0.5-em fallback
    // overestimates these runs so badly the grid rebuild glued sidebar columns.
    private readonly Dictionary<PdfDictionary, (int first, double[] w)?> _type3Widths =
        new(ReferenceEqualityComparer.Instance);

    private double Type3Advance(byte[] codes, PdfDictionary fontDict, PdfReader reader, double fontSize)
    {
        if (!_type3Widths.TryGetValue(fontDict, out var entry))
        {
            entry = null;
            if (reader.Resolve(fontDict.Get("Widths")) is PdfArray wa && wa.Count > 0)
            {
                var first = reader.Resolve(fontDict.Get("FirstChar")) is PdfInteger fi ? (int)fi.Value : 0;
                var scale = 1.0;
                if (reader.Resolve(fontDict.Get("FontMatrix")) is PdfArray fm && fm.Count == 6
                    && GetNumber(fm[0]) != 0)
                    scale = GetNumber(fm[0]);
                var w = new double[wa.Count];
                for (var i = 0; i < wa.Count; i++) w[i] = GetNumber(wa[i]) * scale;
                entry = (first, w);
            }
            _type3Widths[fontDict] = entry;
        }
        if (entry is not { } e) return -1;
        double adv = 0;
        foreach (var b in codes)
        {
            var idx = b - e.first;
            adv += idx >= 0 && idx < e.w.Length ? e.w[idx] : 0.5;
        }
        return adv * fontSize;
    }

    private bool _anyReconstructed;       // a page was rebuilt → preserve its leading spaces

    // ── document tail / line-end reconstruction (TextFragmentAbsorber replay) ──
    // The public Text getter trims the trailing newline sentinels, but
    // TextFragmentAbsorber.Text keeps one "\r\n" per textless line
    // advance after the document's last glyph (a source text ending "…\r\n\r\n"
    // round-trips through T* T* back to "…\r\n\r\n"). Count those advances here
    // so the fragment absorber's replay can re-append them after the trim.
    internal int TrailingBlankRows;

    // The pages visited through this absorber, and the page separators standing at the end of the text - one
    // per text-less page after the last text (probed: text on page 1 of eight reads as the text and seven line
    // breaks): the getters trim the line sentinels and keep these.
    private int _pagesVisited;
    private int _trailingPageSeparators;
    private bool _lastPageHadText;

    private string TrailingPageSeparators => _trailingPageSeparators > 0
        ? new StringBuilder().Insert(0, "\r\n", _trailingPageSeparators).ToString() : "";

    private int _breaksAfterLastGlyph;    // streaming line breaks since the last show op

    private int _lastBreakPos = -1;       // _text.Length right after the last streaming break

    private int _lastShowStart = -1;      // span of the most recent show-derived append

    private int _lastShowEnd = -1;

    // The most recent show-derived append drew a TAB glyph (flattened to a space
    // in the output): the following inter-run gap is a column hole even though
    // the text tail is already a space.
    private bool _prevShowHadTab;

    // Pure mode trims every space run sitting before a line break (grid pads,
    // gap-synthesised separators) — but a space GLYPH drawn inside a show run
    // that also has visible glyphs is real content that is kept
    // ("Links \r\n"). At break time such spaces are masked with a private-use
    // sentinel so TrimTrailingLineSpaces passes over them, then restored.
    // All-space shows (a lone space fragment at the row's far right) stay
    // trimmed.
    private bool _maskEolShowSpaces;

    private const char EolShowSpaceSentinel = '';

    /// <summary>Append show-derived text (decoded glyphs / ActualText), tracking
    /// its span for the line-end glyph-space and trailing-blank-row bookkeeping.</summary>
    private void AppendShowText(string s)
    {
        if (s.Length == 0) return;
        // Contiguous show appends (one line assembled from several ops) count as
        // one span; anything synthesised in between (gap spaces, a break) starts
        // a fresh span at the current tail.
        if (_lastShowEnd != _text.Length) _lastShowStart = _text.Length;
        // A drawn TAB glyph (a ToUnicode 0009 destination) is a column stop, not a
        // word space: it flattens to a space in the output, and the flag lets the
        // next run's gap logic pad past the trailing-space suppressor — the tab
        // marks the hole as structural.
        _prevShowHadTab = s.IndexOf('\t') >= 0;
        if (_prevShowHadTab) s = s.Replace('\t', ' ');
        _text.Append(s);
        _lastShowEnd = _text.Length;
    }

    /// <summary>Append a streaming line break ("\r\n" from Td/TD/T*/Tm/'/" positioning),
    /// masking a real glyph space at the finished line's tail and keeping the
    /// count of breaks that follow the page's last glyph.</summary>
    private void AppendStreamBreak()
    {
        if (_lastShowEnd > _lastBreakPos) _breaksAfterLastGlyph = 0;
        MaskTrailingShowSpaces();
        _text.Append("\r\n");
        _breaksAfterLastGlyph++;
        _lastBreakPos = _text.Length;
    }

    private void MaskTrailingShowSpaces()
    {
        if (!_maskEolShowSpaces) return;
        // The buffer tail must be the most recent show's own text — anything
        // appended after it (gap spaces, a break) means no glyph space is at risk.
        if (_lastShowEnd != _text.Length || _lastShowStart < 0) return;
        var i = _text.Length;
        while (i > _lastShowStart && _text[i - 1] == ' ') i--;
        if (i == _text.Length) return;      // no trailing space in the show
        // An all-space show is trimmed here; a ONE-space show that seats right
        // after a row's text is re-protected by the row merge (SortLinesByY).
        if (i == _lastShowStart) return;
        // Only a SINGLE trailing space glyph is typographic content that is
        // kept ("Links \r\n"); a run of them is drawn layout padding
        // trimmed like the synthesised pads (a table row ending "€     " loses
        // all five).
        if (_text.Length - i != 1) return;
        _text[i] = EolShowSpaceSentinel;
    }

    private void RestoreEolShowSpaces(int textStart)
    {
        _text.Replace(EolShowSpaceSentinel, ' ', textStart, _text.Length - textStart);
    }

    /// <summary>
    /// The extracted text after calling Visit(). Full Trim() is applied to
    /// strip both trailing newline sentinels emitted by the extraction loop
    /// and any spurious trailing spaces from gap-detection between BT/ET blocks.
    /// </summary>
    // A reconstructed OCR page carries meaningful leading spaces on its first line
    // (page-absolute grid), so only trailing newlines are stripped in that case.
    // Raw mode trims leading whitespace (no empty feeds above
    // a clipped rectangle) but keeps the source stream's own TRAILING space
    // glyphs — a document whose last show is a space extracts with it kept.
    public string Text
    {
        get
        {
            if (_anyReconstructed) return _text.ToString().TrimEnd('\r', '\n') + TrailingPageSeparators;
            if (ExtractionOptions?.FormattingMode == TextExtractionOptions.TextFormattingMode.Raw)
                return _text.ToString().TrimStart().TrimEnd('\r', '\n') + TrailingPageSeparators;
            // Pure keeps a first line's leading grid pad (a page whose top
            // row starts deep in the grid pads to its column, like every
            // other line) — a rectangle window included, which pads against
            // its own observed minX (an indented header leads its
            // window); only line sentinels trim.
            return _text.ToString().Trim('\r', '\n') + TrailingPageSeparators;
        }
    }

    /// <summary>
    /// The extracted text with only trailing \r\n stripped (preserving trailing
    /// spaces from the source glyph stream). Used by LowCode extractors that
    /// need exact byte parity with the content stream.
    /// </summary>
    internal string RawText => _text.ToString().TrimEnd('\r', '\n') + TrailingPageSeparators;

    /// <summary>
    /// Gets or sets the text extraction options.
    /// </summary>
    public TextExtractionOptions ExtractionOptions { get; set; } = new TextExtractionOptions();

    /// <summary>
    /// Gets or sets the text search options used during extraction.
    /// </summary>
    public TextSearchOptions TextSearchOptions { get; set; } = new TextSearchOptions();

    /// <summary>
    /// Initializes a new TextAbsorber with default settings.
    /// </summary>
    public TextAbsorber() { }

    /// <summary>
    /// Initializes a new TextAbsorber with the specified extraction options.
    /// </summary>
    public TextAbsorber(TextExtractionOptions extractionOptions)
    {
        ExtractionOptions = extractionOptions ?? new TextExtractionOptions();
        TextSearchOptions.IgnoreResourceFontErrors |= ExtractionOptions.IgnoreResourceFontErrors;
    }

    /// <summary>Initializes with text-search options.</summary>
    public TextAbsorber(TextSearchOptions textSearchOptions)
    {
        TextSearchOptions = textSearchOptions ?? new TextSearchOptions();
    }

    /// <summary>Initializes with both extraction and search options.</summary>
    public TextAbsorber(TextExtractionOptions extractionOptions, TextSearchOptions textSearchOptions)
    {
        ExtractionOptions = extractionOptions ?? new TextExtractionOptions();
        TextSearchOptions = textSearchOptions ?? new TextSearchOptions();
        TextSearchOptions.IgnoreResourceFontErrors |= ExtractionOptions.IgnoreResourceFontErrors;
    }

    /// <summary>Errors recorded during extraction.</summary>
    public List<TextExtractionError> Errors { get; } = new();

    /// <summary>Whether any extraction error was recorded.</summary>
    public bool HasErrors => Errors.Count > 0;

    /// <summary>
    /// Extract text from a single page.
    /// </summary>
    public void Visit(Page page)
    {
        var pv = new PageVisitState();
        if (page is null) throw new ArgumentNullException("page", "Page can't be null");
        // A form a viewer has to build from XFA packets is laid out before its text is read.
        pv.page = Document.PageToRead(page);
        pv.reader = GetReader(pv.page);
        pv.contentStreams = GetContentStreams(pv.page, pv.reader);

        // Pages joined through repeated Visit calls separate with a line
        // break — page N+1's first row never continues page N's last row.
        // A text page's trailing line sentinels become the one separator before the next page (probed: a page
        // ending in two textless advances reads as its text and one line break before the blank page after it).
        if (_pagesVisited > 0 && _lastPageHadText)
        {
            while (_text.Length > 0 && (_text[^1] == '\r' || _text[^1] == '\n')) _text.Length--;
            _text.Append("\r\n");
        }
        else if (_text.Length > 0 && _text[^1] != '\n')
            _text.Append("\r\n");

        ResetPageVisitState(pv);

        pv.combined = CombineContentStreams(pv.contentStreams);
        ExtractTextFromContentStream(pv.combined, pv.page.Dict, pv.reader);

        // A page that is an hOCR searchable overlay (many invisible single-word blocks)
        // is rebuilt on a page-absolute grid instead of the streaming per-word lines.
        if (_collectOcrRuns && RebuildOcrOverlayPage(pv.textStart))
        {
            // The rebuild replaced the streamed text (with any masked spaces in it); its
            // grid rows have no trailing textless advances to replay.
            TrailingBlankRows = 0;
            _trailingPageSeparators = 0;
            _lastPageHadText = true;
            _pagesVisited++;
            return;
        }

        // Pure-mode leading columns from the page-absolute grid origin. A
        // rect-clipped window pads too — against its OWN observed minX (the
        // reference emits "  Western Cherokee" for the x=42 rows of a window
        // whose leftmost kept line starts at x=36; probed).
        FinishPageVisit(pv);
        // A text-less page after the first is one more separator, standing until a page adds text (probed:
        // text on page 1 of eight reads as the text and seven line breaks; a blank page between two text
        // pages reads as one more line break than the sentinel its predecessor ended with).
        // (a page after the first that opens with textless advances: those line breaks duplicate the
        //  separator before it - probed, the blank page between two pages of the same text reads as three
        //  line breaks, not four)
        if (_pagesVisited > 0)
        {
            var lead = 0;
            while (pv.textStart + lead < _text.Length && (_text[pv.textStart + lead] == '\r' || _text[pv.textStart + lead] == '\n')) lead++;
            if (lead > 0) _text.Remove(pv.textStart, lead);
        }
        _lastPageHadText = _text.Length > pv.textStart;
        if (_lastPageHadText) _trailingPageSeparators = 0;
        else if (_pagesVisited > 0) { _text.Append("\r\n"); _trailingPageSeparators++; }
        _pagesVisited++;
        // With SearchInAnnotations the annotations' appearance streams are read after the page's content,
        // as the fragment absorber reads them.
        if (TextSearchOptions.SearchInAnnotations) VisitAnnotationAppearances(page);
    }

    private void VisitAnnotationAppearances(Page page)
    {
        foreach (var annotation in page.Annotations)
        {
            if (annotation?.NormalAppearance is { } appearance) Visit(appearance);
        }
    }

    // Glue threshold: two words are joined with no space when the gap between the
    // previous word's rendered advance end and this word's start is under 0.4 of a
    // space glyph's width at this font size (a wide width-fit word can overshoot its
    // box into the next — they render touching). Font-relative,
    // so the same 1.14pt gap glues at fs13 but keeps a space at fs7.
    private const double OcrGlueSpaceFraction = 0.4;

    private const double HelveticaSpaceEm = 0.278; // space advance, em units

    /// <summary>
    /// Rebuild an hOCR searchable-overlay page from its collected invisible runs onto a
    /// page-absolute character grid: line grouping by baseline, leading + column spacing
    /// (cell = 0.6·(F−2), F = dominant-by-char font size, origin = leftmost run), glyph
    /// glue on rendered overlap, and blank rows for vertical gaps
    /// (blanks = min(2, ceil(gap / (2·fontSize)) − 1)). Returns false — leaving the
    /// streaming output intact — unless the page is clearly such an overlay.
    /// </summary>
    private bool RebuildOcrOverlayPage(int textStart)
    {
        var oo = new OcrOverlayState();
        oo.textStart = textStart;
        // Only an OCR searchable overlay qualifies: many runs, and the invisible runs
        // must be essentially ALL of the page's text (a normal page with a little
        // invisible text must keep its streamed, visible-text output).
        if (GridDebug)
            Console.Error.WriteLine($"[ocr] runs={_ocrRuns.Count} shows={_textShowingOpCount} textLen={_text.Length - oo.textStart}");
        if (_ocrRuns.Count < 25) return false;
        if (_ocrRuns.Count < 0.9 * Math.Max(_ocrRuns.Count, _textShowingOpCount)) return false;

        oo.ordered = new List<(string text, double x, double y, double fs, double width)>(_ocrRuns);
        oo.ordered.Sort((a, b) =>
        {
            var cy = b.y.CompareTo(a.y); // top of page first
            return cy != 0 ? cy : a.x.CompareTo(b.x);
        });
        oo.lines = new List<List<(string text, double x, double fs, double width, double y)>>();
        foreach (var r in oo.ordered)
        {
            CollectOverlayRegion(oo, r);
        }
        if (oo.lines.Count < 3) return false;

        oo.baseline = new double[oo.lines.Count];
        oo.bottom = new double[oo.lines.Count];
        for (int li = 0; li < oo.lines.Count; li++)
        {
            EmitOverlayLine(oo, li);
        }

        oo.minX = double.MaxValue;
        oo.charByFs = new Dictionary<int, int>();
        foreach (var r in _ocrRuns)
        {
            if (r.x < oo.minX) oo.minX = r.x;
            int f = (int)Math.Round(r.fs);
            oo.charByFs.TryGetValue(f, out var c);
            oo.charByFs[f] = c + r.text.Length;
        }
        oo.fdom = 0;
        oo.bestChars = -1;
        foreach (var kv in oo.charByFs)
            if (kv.Value > oo.bestChars || (kv.Value == oo.bestChars && kv.Key < oo.fdom))
            { oo.bestChars = kv.Value; oo.fdom = kv.Key; }
        oo.cell = 0.6 * (oo.fdom - 2);
        if (oo.cell <= 0) return false;

        oo.sb = new StringBuilder();
        for (int li = 0; li < oo.lines.Count; li++)
        {
            var ws = new List<(string text, double x, double fs, double width)>(oo.lines[li].Count);
            foreach (var w in oo.lines[li]) ws.Add((w.text, w.x, w.fs, w.width));
            ws.Sort((a, b) => a.x.CompareTo(b.x));
            if (li > 0)
            {
                // Vertical gap is measured from the PREVIOUS line's bottom (deepest glyph)
                // to THIS line's baseline — an asymmetry that lets a tall descender (a "/")
                // push the following line apart without affecting the line above it. Blank
                // rows scale with the smallest baseline-sitting font on this line (unit =
                // 2× that size), capped at 2; dashes are centred, not baseline glyphs.
                double gap = oo.bottom[li - 1] - oo.baseline[li];
                double fsMin = double.MaxValue;
                foreach (var w in ws)
                    if (w.fs > 0 && w.fs < fsMin && !IsDashOnly(w.text)) fsMin = w.fs;
#pragma warning disable S1244 // double.MaxValue is the none-found seed, only ever copied - exact on purpose
                if (fsMin == double.MaxValue)
#pragma warning restore S1244
                    foreach (var w in ws.Where(w => w.fs > 0 && w.fs < fsMin)) fsMin = w.fs;
                int blanks = 0;
                if (fsMin is > 0 and < double.MaxValue)
                    blanks = Math.Min(2, Math.Max(0, (int)Math.Ceiling(gap / (2.0 * fsMin)) - 1));
                for (int k = 0; k <= blanks; k++) oo.sb.Append("\r\n");
            }
            RenderOcrLine(oo.sb, ws, oo.minX, oo.cell);
        }

        // Replace this page's streamed segment with the reconstruction (keeping any
        // earlier pages' text intact for multi-page documents).
        _text.Remove(oo.textStart, _text.Length - oo.textStart);
        _text.Append(oo.sb);
        _anyReconstructed = true;
        return true;
    }

    /// <summary>Emit one grid line: leading spaces to the first run's column, then each
    /// run padded to its column (or glued when the previous run's rendered advance
    /// overlaps it).</summary>
    private static void RenderOcrLine(StringBuilder sb, List<(string text, double x, double fs, double width)> ws,
        double minX, double cell)
    {
        int outlen = 0;
        double prevPen = double.NaN;
        for (int i = 0; i < ws.Count; i++)
        {
            var (text, x, fs, width) = ws[i];
            int target = (int)Math.Round((x - minX) / cell - 0.32);
            int sp;
            if (i == 0)
                sp = Math.Max(0, target);
            else if (x - prevPen < OcrGlueSpaceFraction * HelveticaSpaceEm * fs)
                sp = 0;
            else
                sp = Math.Max(1, target - outlen);
            for (int s = 0; s < sp; s++) sb.Append(' ');
            sb.Append(text);
            outlen += sp + text.Length;
            prevPen = x + width;
        }
    }

    /// <summary>True when the run is only dash/hyphen characters (vertically centred
    /// glyphs that don't establish a text baseline).</summary>
    private static bool IsDashOnly(string s)
    {
        if (s.Length == 0) return false;
        return !s.Any(c => c is not ('-' or '‐' or '‑' or '‒' or '–' or '—'));
    }

    /// <summary>
    /// Record the Y position of the current line (before emitting a newline).
    /// </summary>
    private void RecordLineY()
    {
        // Always record — an unknown Y goes in as NaN so the line↔Y pairing in
        // SortLinesByY stays 1:1 with emitted newlines (a skipped entry used to
        // shift every later line onto its neighbour's Y).
        _lineYPositions.Add(_currentLineIsRotated && !double.IsNaN(_currentLineDevY)
            ? _currentLineDevY
            : _currentLineY + _currentLineCmTy);
        _currentLineDevY = double.NaN;
        // The finished line's start X is only valid when the row tracker actually
        // saw a run on THIS line (offsets match); otherwise it belongs to an older line.
        int lsRec = CurrentLineStart();
        _lineXPositions.Add(lsRec == _rowXLineOffset ? _currentLineRowX : double.NaN);
        _lineFontSizes.Add(_currentLineEffFs);
        _lineIsRotated.Add(_currentLineIsRotated);
        _lineDescents.Add(_currentLineDescent);
    }

    /// <summary>Remove space runs sitting immediately before a line break (and at the very
    /// end of the page's segment), from <paramref name="textStart"/> onward. Backward walk
    /// so removals don't disturb positions still to visit.</summary>
    private void TrimTrailingLineSpaces(int textStart)
    {
        // The page's text is read once and written back whole: the buffer's indexer walks its
        // chunks, and a page of many lines edited in place paid that walk for every character.
        var page = _text.ToString(textStart, _text.Length - textStart);
        var trimmed = new StringBuilder(page.Length);
        var lineStart = 0;
        while (true)
        {
            var nl = page.IndexOf('\n', lineStart);
            var end = nl < 0 ? page.Length : nl > lineStart && page[nl - 1] == '\r' ? nl - 1 : nl;
            AppendTrimmedLine(trimmed, page, lineStart, end);
            if (nl < 0) break;
            trimmed.Append(page, end, nl + 1 - end); // the line's terminator
            lineStart = nl + 1;
        }
        _text.Length = textStart;
        _text.Append(trimmed);
    }

    /// <summary>One line of <see cref="TrimTrailingLineSpaces"/>: its trailing spaces dropped. RTL lines
    /// keep their pad at the LOGICAL END instead: the visual-left grid pad (leading in LTR emission order)
    /// belongs after the last logical word, so a leading space run rotates to the tail rather than trimming.</summary>
    private static void AppendTrimmedLine(StringBuilder sb, string page, int lineStart, int end)
    {
        var s = end;
        while (s > lineStart && page[s - 1] == ' ') s--;
        // A line of ONLY spaces is a pad line (placeholder space glyphs
        // laid out on the grid) — it is kept at full width; only
        // lines with visible content trim their right edge.
        if (s == lineStart && end > lineStart) { sb.Append(page, lineStart, end - lineStart); return; }
        int rtl = 0, ltr = 0;
        for (var k = lineStart; k < s; k++)
        {
            var ch = page[k];
            if (BidiReorderer.IsRtlChar(ch)) rtl++;
            else if (char.IsLetter(ch)) ltr++;
        }
        if (rtl > ltr && rtl > 0)
        {
            var lead = 0;
            while (lineStart + lead < s && page[lineStart + lead] == ' ') lead++;
            // the rotated lead joins the kept trailing pad
            sb.Append(page, lineStart + lead, end - lineStart - lead).Append(' ', lead);
            return;
        }
        sb.Append(page, lineStart, s - lineStart);
    }

    /// <summary>Adjustment added to the raw text-space line Y so that RecordLineY stores a
    /// sortable page-space Y. Inside a Form XObject (depth > 0) it is the accumulated CTM Y
    /// translation (see the Tm-handler note). At page level it is normally 0 — byte-identical
    /// to the plain extraction path — except under a FLIPPED page CTM ("1 0 0 -1 0 H cm",
    /// text-space Y growing downward), where raw Ys would sort bottom-up: there the stored
    /// sum becomes the device Y (cmD·rawY + cmTy).</summary>
    // The PAGE-space baseline the last text op rendered at, and the cm translation it was shown
    // under, across form XObjects (each form walks with its own state): a row placed by its own
    // cm - one q/cm/BT per line, a flattened widget's appearance - reaches its text with a Td of
    // 0, so only the page-space baseline tells it from the row before.
    private double _lastRenderedPageY = double.NaN;
    private double _lastRenderedCmTy = double.NaN;

    /// <summary>Where the text just shown sits: its text-space row, the cm translation it was shown
    /// under, and the page-space baseline the two make, which the row-break tests read.</summary>
    private void MarkRendered(ExtractState xs, double rowY)
    {
        xs.lastRenderedY = rowY;
        xs.lastRenderedCmTy = xs.localCmTy;
        _lastRenderedCmTy = xs.localCmTy;
        _lastRenderedPageY = rowY + LineCmAdjust(xs.depth, xs.localCmD, xs.localCmTy, rowY);
    }

    /// <summary>A Td that moves the row by nothing in text space still starts a new row when the
    /// block was placed by its own cm: the page-space baseline left the one the last text rendered
    /// on, the way the Tm handler reads a cm-stepped page. Rows under one and the same cm keep the
    /// text-space verdict.</summary>
    private bool CmPlacedRowMoved(ExtractState xs)
    {
        if (xs.tmRotated || double.IsNaN(_lastRenderedPageY)) return false;
        var threshold = Math.Max(1.0, xs.fontSize * 0.3 * (xs.tmD > 0 ? xs.tmD : 1.0));
        if (Math.Abs(xs.localCmTy - _lastRenderedCmTy) <= threshold) return false;
        var pageY = xs.tmY + LineCmAdjust(xs.depth, xs.localCmD, xs.localCmTy, xs.tmY);
        return Math.Abs(pageY - _lastRenderedPageY) > threshold;
    }

    private static double LineCmAdjust(int depth, double cmD, double cmTy, double rawY)
    {
        // Inside a Form XObject (depth > 0) only the accumulated CTM TRANSLATION
        // applies — widget appearances are placed by translate-only cms, and a
        // scaled inner cm (fit-to-rect appearance) must not warp the recorded Y
        // (flattened-field values would sort against wrong baselines).
        if (depth > 0) return cmTy;
        // Page level: store the DEVICE Y cmD*rawY + cmTy (as an adjustment added
        // to rawY). Identity CTM keeps this at cmTy so a page that positions each
        // paragraph block via a cm translation (generated docs) still separates
        // its blocks' lines.
        if (double.IsNaN(rawY)) return cmTy;
        return (cmD - 1.0) * rawY + cmTy;
    }

    /// <summary>
    /// Sort recently extracted text lines by Y coordinate (top-to-bottom visual order).
    /// Only sorts text added after startOffset.
    /// </summary>
    // In-order pages merge only near-identical baselines (stream-broken co-row
    // segments); rows drawn a few points apart keep their own lines, preserving
    // the stream-shaped output (e.g. label-above-value report layouts).
    private const double InOrderRowTol = 1.0;

    /// <summary>Row-merge tolerance: the legacy 1%-of-Y rule CAPPED at half the ANCHOR
    /// line's effective font size — a row reaches at most half its (topmost segment's)
    /// font size downward. The font cap only ever TIGHTENS the legacy rule (small print
    /// merges less), never widens it.</summary>
    private double RowMergeTol(double y, double anchorFs)
    {
        // The percentage term normally measures against the line's own |y|; on a
        // page with SIDEWAYS text the projected line coordinates run near zero,
        // where 1%*|y| collapses below real inter-baseline distances (mixed-size
        // header rows sit ~2.7pt apart and still merge) - use
        // the page height there instead.
        var extent = _pageHasRotatedText && _pageHeightForRows > 0 ? _pageHeightForRows : Math.Abs(y);
        var legacy = Math.Max(2.0, extent * 0.01);
        if (!double.IsNaN(anchorFs) && anchorFs > 0) return Math.Min(legacy, 0.5 * anchorFs);
        return legacy;
    }

    /// <summary>Row coordinate of a SIDEWAYS baseline: the origin's DEVICE position along
    /// the dominant up-axis, signed so a later visual line reads SMALLER (the Y-descending
    /// sort then yields reading order).</summary>
    /// <remarks>NOT the origin's perpendicular projection on the composed up-axis (c,d).
    /// The two agree only when the rotation is exactly axis-aligned; a page carrying a
    /// fraction of a degree of skew picks up a cross term f*sin(skew) that grows with the
    /// distance along the READING axis, so the same row would be read at different
    /// coordinates depending on where in the line a run starts. Measured: the expected
    /// row-merge window on a 0.75-degree-skewed sideways page is unchanged wherever along
    /// the reading axis the runs sit, which only the device coordinate reproduces.</remarks>
    private static double RotatedRowY(double c, double d, double e, double f)
    {
        if (Math.Abs(c) >= Math.Abs(d)) return c >= 0 ? e : -e;
        return d >= 0 ? f : -f;
    }

    /// <summary>Reading coordinate of a SIDEWAYS baseline origin: its DEVICE position along
    /// the dominant advance axis, signed so the text advances POSITIVELY.</summary>
    /// <remarks>The device-axis counterpart of <see cref="RotatedRowY"/>, and wrong for the
    /// same reason when taken as a projection: a skewed page picks up a cross term that
    /// grows with the ROW coordinate, so two lines of one column start at different grid
    /// columns. Measured on a 0.5-degree-skewed sideways brochure: the device
    /// coordinate reproduces the expected leading-space count on all 29 rows, the
    /// projection is one column short on 24 of them.</remarks>
    private static double RotatedReadX(double a, double b, double e, double f)
    {
        if (Math.Abs(a) >= Math.Abs(b)) return a >= 0 ? e : -e;
        return b >= 0 ? f : -f;
    }

    private double _pageHeightForRows;

    private double _pageCellCeil;

    private bool _pageHasRotatedText;
}

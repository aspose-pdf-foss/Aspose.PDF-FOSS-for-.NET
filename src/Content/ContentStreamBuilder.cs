using System.Globalization;
using System.Text;

namespace Aspose.Pdf.Content;

/// <summary>
/// Builds PDF content stream bytes using the operator syntax from PDF32000 §8-9.
/// </summary>
public sealed class ContentStreamBuilder
{
    private readonly StringBuilder _sb = new();

    /// <summary>How far the caller has already taken this away.</summary>
    private int _drained;

    /// <summary>
    /// How a real is spelled here.
    ///
    /// The format does not settle it, so a caller that has to match another
    /// producer's bytes says which spelling it means. Left alone it is this
    /// library's own.
    /// </summary>
    public RealSpelling Spelling { get; set; } = RealSpelling.Default;

    /// <summary>
    /// What has been written since this was last asked.
    ///
    /// For a caller that puts the operators somewhere as they are made rather
    /// than collecting a page of them: asking twice never hands the same
    /// operator over twice, and what has been taken is not held here again.
    ///
    /// ⚠ Not the same as Build, which hands back the WHOLE stream every time
    /// and leaves this untouched. A caller uses one or the other.
    /// </summary>
    public string Drain()
    {
        if (_drained >= _sb.Length) return string.Empty;
        var made = _sb.ToString(_drained, _sb.Length - _drained);
        _drained = _sb.Length;
        return made;
    }

    // Baseline bookkeeping for a caller that bounds a text block AFTER drawing it (the
    // generator's per-cell text clip): every non-empty Tj records the baseline the
    // text matrix seated it at and its font size, from the last ResetTextExtent on.
    private double _textY, _textSize;
    private readonly List<(double Y, double Size)> _shows = new();

    /// <summary>Current length of the stream — an insertion point for
    /// <see cref="InsertAt"/>.</summary>
    internal int Mark => _sb.Length;

    /// <summary>Splice operators in at an earlier <see cref="Mark"/>.</summary>
    internal void InsertAt(int mark, string ops) => _sb.Insert(mark, ops);

    /// <summary>Baseline and font size of every non-empty text run shown since the last
    /// <see cref="ResetTextExtent"/>.</summary>
    internal IReadOnlyList<(double Y, double Size)> TextShows => _shows;

    /// <summary>The boxes drawn among the text since the last
    /// <see cref="ResetTextExtent"/> -- a picture standing on a line's baseline --
    /// by bottom and top edge, which a bound over the text has to reach as well.</summary>
    internal IReadOnlyList<(double Bottom, double Top)> InlineBoxes => _inlineBoxes;

    private readonly List<(double Bottom, double Top)> _inlineBoxes = new();

    /// <summary>Records a box drawn among the text, by its bottom and top edges.</summary>
    internal void RecordInlineBox(double bottom, double top) => _inlineBoxes.Add((bottom, top));

    internal void ResetTextExtent()
    {
        _shows.Clear();
        _inlineBoxes.Clear();
    }

    private void RecordShow(bool nonEmpty)
    {
        if (nonEmpty) _shows.Add((_textY, _textSize));
    }

    // Graphics state
    public ContentStreamBuilder SaveState() { _sb.Append("q\n"); return this; }
    public ContentStreamBuilder RestoreState() { _sb.Append("Q\n"); return this; }
    /// <summary>Select the named /ExtGState from the resources (<c>gs</c>, PDF32000 §8.4.4).</summary>
    public ContentStreamBuilder SetGraphicsState(string name) { _sb.Append($"/{name} gs\n"); return this; }

    public ContentStreamBuilder SetMatrix(double a, double b, double c, double d, double e, double f)
    {
        _sb.Append($"{F(a)} {F(b)} {F(c)} {F(d)} {F(e)} {F(f)} cm\n");
        return this;
    }

    // Color
    public ContentStreamBuilder SetFillColor(double r, double g, double b)
    {
        _sb.Append($"{Fc(r)} {Fc(g)} {Fc(b)} rg\n");
        return this;
    }

    // Color.R/.G/.B are bytes (0–255); PDF rg/RG operators expect 0–1.
    /// <summary>The fill colour in its own space: a CMYK colour writes its four components (k), any other its RGB.</summary>
    public ContentStreamBuilder SetFillColor(Color color)
        => CmykComponents(color) is { } k ? SetCmyk(k, "k") : SetFillColor(color.R / 255.0, color.G / 255.0, color.B / 255.0);

    public ContentStreamBuilder SetStrokeColor(double r, double g, double b)
    {
        _sb.Append($"{Fc(r)} {Fc(g)} {Fc(b)} RG\n");
        return this;
    }

    /// <summary>The stroke colour in its own space: a CMYK colour writes its four components (K), any other its RGB.</summary>
    public ContentStreamBuilder SetStrokeColor(Color color)
        => CmykComponents(color) is { } k ? SetCmyk(k, "K") : SetStrokeColor(color.R / 255.0, color.G / 255.0, color.B / 255.0);

    private const int CmykComponentCount = 4;

    private static double[]? CmykComponents(Color color)
        => color.ColorType == ColorType.Cmyk && color.Data is { Length: CmykComponentCount } k ? k : null;

    private ContentStreamBuilder SetCmyk(double[] k, string op)
    {
        _sb.Append($"{Fc(k[0])} {Fc(k[1])} {Fc(k[2])} {Fc(k[3])} {op}\n");
        return this;
    }

    public ContentStreamBuilder SetFillGray(double gray)
    {
        _sb.Append($"{Fc(gray)} g\n");
        return this;
    }

    public ContentStreamBuilder SetStrokeGray(double gray)
    {
        _sb.Append($"{Fc(gray)} G\n");
        return this;
    }

    // Line width
    /// <summary>Fill in the four-component subtractive space (<c>k</c>).</summary>
    public ContentStreamBuilder SetFillCmyk(double c, double m, double y, double k)
    {
        _sb.Append($"{Fc(c)} {Fc(m)} {Fc(y)} {Fc(k)} k\n");
        return this;
    }

    /// <summary>Stroke in the four-component subtractive space (<c>K</c>).</summary>
    public ContentStreamBuilder SetStrokeCmyk(double c, double m, double y, double k)
    {
        _sb.Append($"{Fc(c)} {Fc(m)} {Fc(y)} {Fc(k)} K\n");
        return this;
    }

    public ContentStreamBuilder SetLineWidth(double width)
    {
        _sb.Append($"{F(width)} w\n");
        return this;
    }

    // Dash pattern
    public ContentStreamBuilder SetDashPattern(double[] pattern, double phase = 0)
    {
        _sb.Append('[');
        for (var i = 0; i < pattern.Length; i++)
        {
            if (i > 0) _sb.Append(' ');
            _sb.Append(F(pattern[i]));
        }
        _sb.Append($"] {F(phase)} d\n");
        return this;
    }

    // Line cap style (0=butt, 1=round, 2=square)
    public ContentStreamBuilder SetLineCap(int cap)
    {
        _sb.Append($"{cap.ToString(CultureInfo.InvariantCulture)} J\n");
        return this;
    }

    // Line join style (0=miter, 1=round, 2=bevel)
    /// <summary>How far a sharp corner may extend before it is cut off
    /// (<c>M</c>).</summary>
    public ContentStreamBuilder SetMiterLimit(double limit)
    {
        _sb.Append($"{F(limit)} M\n");
        return this;
    }

    /// <summary>How closely a curve is followed when it is flattened into lines
    /// (<c>i</c>). Zero means the device decides.</summary>
    public ContentStreamBuilder SetFlatness(double tolerance)
    {
        _sb.Append($"{F(tolerance)} i\n");
        return this;
    }

    /// <summary>Which way a colour outside the device's range is brought into it
    /// (<c>ri</c>).</summary>
    public ContentStreamBuilder SetRenderingIntent(string intent)
    {
        _sb.Append($"/{intent} ri\n");
        return this;
    }

    public ContentStreamBuilder SetLineJoin(int join)
    {
        _sb.Append($"{join.ToString(CultureInfo.InvariantCulture)} j\n");
        return this;
    }

    // Path construction
    public ContentStreamBuilder MoveTo(double x, double y)
    {
        _sb.Append($"{F(x)} {F(y)} m\n");
        return this;
    }

    public ContentStreamBuilder LineTo(double x, double y)
    {
        _sb.Append($"{F(x)} {F(y)} l\n");
        return this;
    }

    public ContentStreamBuilder CurveTo(double x1, double y1, double x2, double y2, double x3, double y3)
    {
        _sb.Append($"{F(x1)} {F(y1)} {F(x2)} {F(y2)} {F(x3)} {F(y3)} c\n");
        return this;
    }

    /// <summary>
    /// A cubic curve whose FIRST control point is the current point (<c>v</c>).
    ///
    /// The shorthand for a curve leaving the current point in the direction it
    /// arrived, which is four numbers instead of six.
    /// </summary>
    public ContentStreamBuilder CurveToV(double x2, double y2, double x3, double y3)
    {
        _sb.Append($"{F(x2)} {F(y2)} {F(x3)} {F(y3)} v\n");
        return this;
    }

    /// <summary>A cubic curve whose SECOND control point is its end point
    /// (<c>y</c>).</summary>
    public ContentStreamBuilder CurveToY(double x1, double y1, double x3, double y3)
    {
        _sb.Append($"{F(x1)} {F(y1)} {F(x3)} {F(y3)} y\n");
        return this;
    }

    public ContentStreamBuilder Rectangle(double x, double y, double width, double height)
    {
        _sb.Append($"{F(x)} {F(y)} {F(width)} {F(height)} re\n");
        return this;
    }

    public ContentStreamBuilder ClosePath() { _sb.Append("h\n"); return this; }

    // Path painting
    public ContentStreamBuilder Stroke() { _sb.Append("S\n"); return this; }
    public ContentStreamBuilder Fill() { _sb.Append("f\n"); return this; }
    public ContentStreamBuilder FillEvenOdd() { _sb.Append("f*\n"); return this; }
    public ContentStreamBuilder FillAndStroke() { _sb.Append("B\n"); return this; }
    public ContentStreamBuilder FillAndStrokeEvenOdd() { _sb.Append("B*\n"); return this; }
    public ContentStreamBuilder CloseAndStroke() { _sb.Append("s\n"); return this; }
    /// <summary>Close the path, then fill and stroke it (<c>b</c>).</summary>
    public ContentStreamBuilder CloseFillAndStroke() { _sb.Append("b\n"); return this; }
    /// <summary>Close, then fill by the even-odd rule and stroke (<c>b*</c>).</summary>
    public ContentStreamBuilder CloseFillAndStrokeEvenOdd() { _sb.Append("b*\n"); return this; }
    public ContentStreamBuilder EndPath() { _sb.Append("n\n"); return this; }

    // Clipping
    /// <summary>
    /// Narrow what may be painted to the path being built, and end it by
    /// painting nothing (<c>W n</c>).
    ///
    /// The commonest pairing, and a convenience: <c>W</c> alone does not end a
    /// path, and a caller that wants the path painted as well as used for
    /// clipping says so with ClipPath and its own painting operator.
    /// </summary>
    public ContentStreamBuilder Clip() { _sb.Append("W n\n"); return this; }

    /// <summary>The same by the even-odd rule (<c>W* n</c>).</summary>
    public ContentStreamBuilder ClipEvenOdd() { _sb.Append("W* n\n"); return this; }

    /// <summary>
    /// Narrow what may be painted to the path being built (<c>W</c>), and
    /// nothing else.
    ///
    /// The path stays open: whatever painting operator comes next both ends it
    /// and decides whether the shape is also drawn.
    /// </summary>
    public ContentStreamBuilder ClipPath() { _sb.Append("W\n"); return this; }

    /// <summary>The same by the even-odd rule (<c>W*</c>).</summary>
    public ContentStreamBuilder ClipPathEvenOdd() { _sb.Append("W*\n"); return this; }

    // Text
    public ContentStreamBuilder BeginText() { _sb.Append("BT\n"); _textY = 0; return this; }
    public ContentStreamBuilder EndText() { _sb.Append("ET\n"); return this; }

    public ContentStreamBuilder SetFont(string fontName, double size)
    {
        _sb.Append($"/{fontName} {F(size)} Tf\n");
        _textSize = size;
        return this;
    }

    public ContentStreamBuilder MoveTextPosition(double tx, double ty)
    {
        _sb.Append($"{F(tx)} {F(ty)} Td\n");
        _textY += ty;
        return this;
    }

    /// <summary>
    /// Move to the next line AND set the leading to the negative of the vertical
    /// move (<c>TD</c>).
    ///
    /// ⚠ It changes the leading as a side effect, which is the whole difference
    /// from Td and the reason both exist.
    /// </summary>
    public ContentStreamBuilder MoveTextPositionWithLeading(double tx, double ty)
    {
        _sb.Append($"{F(tx)} {F(ty)} TD\n");
        _textY += ty;
        return this;
    }

    public ContentStreamBuilder SetTextMatrix(double a, double b, double c, double d, double e, double f)
    {
        _sb.Append($"{F(a)} {F(b)} {F(c)} {F(d)} {F(e)} {F(f)} Tm\n");
        _textY = f;
        return this;
    }

    public ContentStreamBuilder SetLeading(double leading)
    {
        _sb.Append($"{F(leading)} TL\n");
        return this;
    }

    public ContentStreamBuilder NextLine() { _sb.Append("T*\n"); return this; }

    public ContentStreamBuilder SetCharSpacing(double spacing)
    {
        _sb.Append($"{F(spacing)} Tc\n");
        return this;
    }

    public ContentStreamBuilder SetWordSpacing(double spacing)
    {
        _sb.Append($"{F(spacing)} Tw\n");
        return this;
    }

    /// <summary>Horizontal text scaling (Tz), expressed as a percentage of the normal
    /// width (100 = unscaled). Written verbatim so the run stretches/compresses on
    /// render and round-trips through the absorber's TextState.HorizontalScaling.</summary>
    public ContentStreamBuilder SetHorizontalScaling(double percent)
    {
        _sb.Append($"{F(percent)} Tz\n");
        return this;
    }

    public ContentStreamBuilder SetTextRenderingMode(int mode)
    {
        _sb.Append($"{mode.ToString(CultureInfo.InvariantCulture)} Tr\n");
        return this;
    }

    // Text rise (Ts): raises (positive) or lowers (negative) the baseline — used for
    // superscript / subscript. The absorber reads it back as Position + IsSuper/Subscript.
    public ContentStreamBuilder SetTextRise(double rise)
    {
        _sb.Append($"{F(rise)} Ts\n");
        return this;
    }

    /// <summary>
    /// Show a string the caller has ALREADY written, brackets and all (<c>Tj</c>).
    ///
    /// For a caller whose font decides both how a character becomes bytes and
    /// whether the result is written between brackets or as hex digits. A
    /// composite font writes two bytes per glyph and a simple one writes one,
    /// and neither is something this can work out from the text.
    ///
    /// ⚠ The token is placed verbatim. It must already be a complete string
    /// object -- the escaping inside it is the writer's, not this one's.
    /// </summary>
    public ContentStreamBuilder ShowTextToken(string token)
    {
        _sb.Append(token).Append("Tj\n");
        RecordShow(token.Length > 2);
        return this;
    }

    /// <summary>Move to the next line and show a written string, as one
    /// instruction (<c>'</c>).</summary>
    public ContentStreamBuilder NextLineShowTextToken(string token)
    {
        _sb.Append(token).Append("'\n");
        RecordShow(token.Length > 2);
        return this;
    }

    public ContentStreamBuilder ShowText(string text)
    {
        Span<char> one = stackalloc char[1];
        Span<byte> oneB = stackalloc byte[1];
        _sb.Append('(');
        foreach (var c in text)
        {
            var ch = ToWinAnsi(c);
            // Fold chars > 0xFF down to the byte Build()'s Latin-1 pass would
            // produce BEFORE deciding on escapes: Latin-1's best-fit maps e.g.
            // fullwidth （ U+FF08 to ASCII '(' — deciding escapes on the source
            // char lets that paren land unescaped and (when unbalanced, as in
            // CJK titles) swallow the rest of the content stream.
            if (ch > 0xFF)
            {
                // A format character (a zero-width space, a byte order mark) has no glyph in any
                // single-byte encoding and draws nothing, not the '?' an unknown letter folds to.
                if (char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.Format) continue;
                one[0] = ch;
                Compat.Latin1.GetBytes(one, oneB);
                ch = (char)oneB[0];
            }
            if (AppendLineBreakEscape(ch)) continue;
            if (ch is '(' or ')' or '\\')
                _sb.Append('\\');
            _sb.Append(ch);
        }
        _sb.Append(") Tj\n");
        RecordShow(text.Length > 0);
        return this;
    }

    // A raw end-of-line inside a literal string reads back as a single LF (PDF 7.3.4.2): CR and
    // LF are written as their escapes so the code they stand for survives the round trip.
    private bool AppendLineBreakEscape(char ch)
    {
        if (ch == '\r') { _sb.Append("\\r"); return true; }
        if (ch == '\n') { _sb.Append("\\n"); return true; }
        return false;
    }

    /// <summary>Map a Unicode char to its Windows-1252 (WinAnsi) code point so Build()'s
    /// Latin-1 round-trip preserves the byte under a font's /WinAnsiEncoding. Chars already
    /// &lt;= 0xFF pass through unchanged; the CP1252 C1 punctuation block (en/em dash, curly
    /// quotes, ellipsis, bullet, euro, ...) maps to 0x80-0x9F. Unmapped &gt;0xFF chars pass
    /// through (Build's Latin-1 substitutes them, as before).</summary>
    internal static char ToWinAnsi(char c) => c <= 0xFF ? c : c switch
    {
        '\u20AC' => (char)0x80, '\u201A' => (char)0x82, '\u0192' => (char)0x83,
        '\u201E' => (char)0x84, '\u2026' => (char)0x85, '\u2020' => (char)0x86,
        '\u2021' => (char)0x87, '\u02C6' => (char)0x88, '\u2030' => (char)0x89,
        '\u0160' => (char)0x8A, '\u2039' => (char)0x8B, '\u0152' => (char)0x8C,
        '\u017D' => (char)0x8E, '\u2018' => (char)0x91, '\u2019' => (char)0x92,
        '\u201C' => (char)0x93, '\u201D' => (char)0x94, '\u2022' => (char)0x95,
        '\u2013' => (char)0x96, '\u2014' => (char)0x97, '\u02DC' => (char)0x98,
        '\u2122' => (char)0x99, '\u0161' => (char)0x9A, '\u203A' => (char)0x9B,
        '\u0153' => (char)0x9C, '\u017E' => (char)0x9E, '\u0178' => (char)0x9F,
        _ => c
    };

    /// <summary>
    /// Show pre-encoded single-byte text. Each byte is written verbatim into a
    /// PDF literal string `(...)` after escaping the three reserved chars
    /// (paren-open, paren-close, backslash). Callers that have already mapped
    /// their text through a font /Encoding (WinAnsi, /Differences, etc.) use
    /// this to keep raw byte values byte-perfect through Build()'s Latin-1
    /// round-trip — see <see cref="ShowText"/> when source is a managed
    /// string that should be written 1 char ⇒ 1 byte without re-encoding.
    /// </summary>
    public ContentStreamBuilder ShowTextBytes(byte[] bytes)
    {
        _sb.Append('(');
        foreach (var b in bytes)
        {
            if (AppendLineBreakEscape((char)b)) continue;
            if (b is (byte)'(' or (byte)')' or (byte)'\\')
                _sb.Append('\\');
            _sb.Append((char)b);
        }
        _sb.Append(") Tj\n");
        RecordShow(bytes.Length > 0);
        return this;
    }

    /// <summary>Show text using a hex-encoded string (for CIDFont glyph IDs).</summary>
    public ContentStreamBuilder ShowTextHex(byte[] glyphIds)
    {
        var named = OpenActualText(glyphIds);
        _sb.Append('<');
        foreach (var b in glyphIds)
            _sb.Append(b.ToString("X2"));
        _sb.Append("> Tj\n");
        if (named) _sb.Append("EMC\n");
        RecordShow(glyphIds.Length > 0);
        return this;
    }

    /// <summary>Opens a span that names the text a glyph run is to be read as, for a run whose glyphs are
    /// drawn in another order than its characters are written (see Type0FontEmbedder.LogicalTextOf); the
    /// caller closes it after the show. False for any other run.</summary>
    private bool OpenActualText(byte[] glyphIds)
    {
        if (Text.Type0FontEmbedder.LogicalTextOf(glyphIds) is not { } text) return false;
        _sb.Append("/Span <</ActualText <FEFF");
        foreach (var ch in text) _sb.Append(((int)ch).ToString("X4"));
        _sb.Append(">>> BDC\n");
        return true;
    }

    /// <summary>Show hex-encoded 2-byte glyph ids as a TJ array with inter-glyph
    /// adjustments. <paramref name="adjustments"/>[i] (thousandths of text space,
    /// TJ convention: positive moves the following glyphs left) is inserted between
    /// glyph i and glyph i+1; zero entries merge into one hex run. An entry for the
    /// LAST glyph, when given, follows it and moves the text position on.</summary>
    public ContentStreamBuilder ShowTextHexKerned(byte[] glyphIds, double[] adjustments)
    {
        var n = glyphIds.Length / 2;
        var named = OpenActualText(glyphIds);
        _sb.Append('[');
        var seg = 0;
        void Flush(int endExcl)
        {
            _sb.Append('<');
            for (var g = seg * 2; g < endExcl * 2; g++)
                _sb.Append(glyphIds[g].ToString("X2"));
            _sb.Append('>');
            seg = endExcl;
        }
        for (var i = 0; i + 1 < n && i < adjustments.Length; i++)
        {
            if (adjustments[i] == 0) continue;
            Flush(i + 1);
            _sb.Append(adjustments[i].ToString("0.######", CultureInfo.InvariantCulture));
        }
        Flush(n);
        if (n > 0 && adjustments.Length >= n && adjustments[n - 1] != 0)
            _sb.Append(adjustments[n - 1].ToString("0.######", CultureInfo.InvariantCulture));
        _sb.Append("] TJ\n");
        if (named) _sb.Append("EMC\n");
        RecordShow(glyphIds.Length > 0);
        return this;
    }

    // XObject (images, form XObjects)
    public ContentStreamBuilder DrawXObject(string name)
    {
        _sb.Append($"/{name} Do\n");
        return this;
    }

    // Extended graphics state
#pragma warning disable S4144 // public API: both published members write the gs operator
    public ContentStreamBuilder SetExtGState(string name)
#pragma warning restore S4144
    {
        _sb.Append($"/{name} gs\n");
        return this;
    }

    // Marked content (for tagged PDF / artifacts)
    public ContentStreamBuilder BeginMarkedContent(string tag)
    {
        _sb.Append($"/{tag} BMC\n");
        return this;
    }

    public ContentStreamBuilder BeginMarkedContent(string tag, int mcid)
    {
        _sb.Append($"/{tag} <</MCID {mcid.ToString(CultureInfo.InvariantCulture)}>> BDC\n");
        return this;
    }

    /// <summary>
    /// Begin a marked content sequence using a MarkedContentInfo from a StructureElementBuilder.
    /// </summary>
    public ContentStreamBuilder BeginMarkedContent(Tagged.MarkedContentInfo info)
    {
        _sb.Append(info.BeginMarkedContent());
        return this;
    }

    /// <summary>BDC with an inline properties dictionary (already-serialized PDF dict literal).</summary>
    public ContentStreamBuilder BeginMarkedContentWithProps(string tag, string propsDictInline)
    {
        _sb.Append($"/{tag} {propsDictInline} BDC\n");
        return this;
    }

    public ContentStreamBuilder EndMarkedContent()
    {
        _sb.Append("EMC\n");
        return this;
    }

    // Raw operator
    public ContentStreamBuilder Raw(string operatorText)
    {
        _sb.Append(operatorText);
        if (!operatorText.EndsWith('\n'))
            _sb.Append('\n');
        return this;
    }

    /// <summary>
    /// Build the content stream as a byte array.
    /// </summary>
    /// <remarks>
    /// Uses ISO-8859-1 (Latin-1) so chars 0x00-0xFF in the builder round-trip
    /// to bytes 0x00-0xFF unchanged. This is what PDF needs for content
    /// streams: operators (q/Q/BT/ET/Tj/...) are ASCII, and `(...)` literal
    /// strings carry raw bytes that the reader interprets through the active
    /// font /Encoding. ASCII encoding (the prior default) silently rewrote
    /// every char ≥ 0x80 to '?', which broke any caller using
    /// WinAnsi-extended (ó, é, ñ, …) or /Differences-mapped Polish glyphs.
    /// Chars > 0xFF (not representable in Latin-1) still fall back to '?',
    /// which is correct because no single-byte PDF encoding can carry them
    /// in a literal string — those callers must use ShowTextHex with a CID
    /// font, or pre-map via /Differences before reaching the builder.
    /// </remarks>
    public byte[] Build() => Compat.Latin1.GetBytes(_sb.ToString());

    /// <summary>Splice an already-built content stream in at this point, inside its own
    /// q/Q so its graphics state cannot leak. Used to keep a nested grid's operators in
    /// DOCUMENT order within the enclosing stream rather than appending them to the page
    /// as a separate stream, which reorders the page for anything reading it back.</summary>
    internal ContentStreamBuilder AppendStream(byte[] bytes)
    {
        if (bytes is { Length: > 0 })
        {
            _sb.Append("q\n").Append(Compat.Latin1.GetString(bytes));
            if (_sb.Length > 0 && _sb[^1] != '\n') _sb.Append('\n');
            _sb.Append("Q\n");
        }
        return this;
    }

    /// <summary>
    /// Build the content stream as a string.
    /// </summary>
    public override string ToString() => _sb.ToString();

    // How a real is spelled is the SPELLING's business - see RealSpelling, which
    // says why it is a choice at all and what this library's own answer is.
    private string F(double v) => Spelling.Geometry(v);

    private string Fc(double v) => Spelling.Colour(v);
}

using System.Linq;
using System.Text;
using Aspose.Pdf.Annotations;
using Aspose.Pdf.Core;
using Aspose.Pdf.Forms;
using Aspose.Pdf.IO;
using Aspose.Pdf.IO.Filters;
using Aspose.Pdf.Optimization;
using Aspose.Pdf.Security;
using Aspose.Pdf.Tagged;
using DocumentPrivilege = Aspose.Pdf.Facades.DocumentPrivilege;

namespace Aspose.Pdf;

public sealed partial class Document
{
// The notdef-rewrite helpers: a font's encoding names (cached), and the operand-start and operator-end bookkeeping of the content scan.
    // A font's encoding resolved once for the conversion's notdef pass: the same font is named on
    // every page, and the pass clears the table when it is done.
    private Dictionary<PdfDictionary, string?[]?>? _notdefEncodings;

    private string?[]? EncodingFor(NotdefRewriteState nd, string fontName)
    {
        if (nd.encodings.TryGetValue(fontName, out var cached)) return cached;
        string?[]? names = null;
        if (_reader.ResolveDict(nd.fonts.Get(fontName)) is { } fontDict
            && fontDict.GetName("Subtype") is "Type1" or "MMType1")
        {
            _notdefEncodings ??= new Dictionary<PdfDictionary, string?[]?>();
            if (!_notdefEncodings.TryGetValue(fontDict, out names))
                _notdefEncodings[fontDict] = names = EncodingWithBuiltIn(fontDict);
        }
        nd.encodings[fontName] = names;
        return names;
    }

    private const string BuiltInGlyphName = "builtin";

    /// <summary>A Type 1 font's code to glyph-name table for the .notdef pass. A font that names no base
    /// encoding (no /Encoding, or one of /Differences alone) and carries its program is encoded by the program
    /// itself: a code the program's own encoding gives a glyph shows that glyph - a symbol face keeps its minus,
    /// plus-minus and dot at the control codes - so it is no .notdef reference. Null, no verdict, when such a
    /// font's program cannot be read.</summary>
    private string?[]? EncodingWithBuiltIn(PdfDictionary fontDict)
    {
        var names = Devices.SoftwarePageRenderer.ResolveEncoding(fontDict, _reader);
        var encoding = _reader.Resolve(fontDict.Get("Encoding"));
        if (encoding is PdfName || (encoding as PdfDictionary)?.GetName("BaseEncoding") is not null) return names;
        if (_reader.ResolveDict(fontDict.Get("FontDescriptor")) is not { } descriptor) return names;
        int[]? builtIn;
        if (_reader.ResolveStream(descriptor.Get("FontFile3")) is { } compact)
        {
            if (Text.CffGlyphSource.TryLoad(_reader.DecodeStream(compact)) is not { } cff) return null;
            builtIn = cff.EncodingByteToGid;
        }
        else if (_reader.ResolveStream(descriptor.Get("FontFile")) is { } program)
        {
            var length1 = (int)((_reader.Resolve(program.Dict.Get("Length1")) as PdfInteger)?.Value ?? 0);
            var length2 = (int)((_reader.Resolve(program.Dict.Get("Length2")) as PdfInteger)?.Value ?? 0);
            if (Text.Type1GlyphSource.TryLoad(_reader.DecodeStream(program), length1, length2) is not { } type1) return null;
            builtIn = type1.EncodingByteToGid;
        }
        else return names;
        if (builtIn is null) return names;
        for (var code = 0; code < names.Length && code < builtIn.Length; code++)
            if (names[code] is null or ".notdef" && builtIn[code] > 0) names[code] = BuiltInGlyphName;
        return names;
    }

    // The Identity-encoded composite fonts the conversion found showing CID 0, their .notdef
    // glyph; null when it found none, which is the usual case and costs the scan nothing.
    private HashSet<PdfDictionary>? _notdefCidFonts;

    // The width of a CID that neither /W nor /DW states (PDF 32000-1, 9.7.4.3).
    private const double DefaultCidWidth = 1000;

    /// <summary>For a show under one of those fonts whose every code is CID 0: the operator
    /// that moves the text on by the advance of the glyphs it showed and draws nothing, so
    /// what follows on the line stays where it was. Null for any other show. Character
    /// spacing, which a show adds per glyph, is not carried over.</summary>
    private string? NotdefCidAdvance(NotdefRewriteState nd, string fontName)
    {
        if (nd.strings.Count == 0 || _reader.ResolveDict(nd.fonts.Get(fontName)) is not { } font
            || !_notdefCidFonts!.Contains(font) || font.GetName("Encoding") != "Identity-H") return null;
        var codes = 0;
        foreach (var shown in nd.strings)
        {
            if (shown.Length % 2 != 0) return null;
            foreach (var b in shown)
                if (b != 0) return null;
            codes += shown.Length / 2;
        }
        if (codes == 0) return null;

        var cidFont = _reader.Resolve(font.Get("DescendantFonts")) is PdfArray { Count: > 0 } descendants
            ? _reader.ResolveDict(descendants[0]) : null;
        var width = Text.TrueTypeAdvances.CidWidths(_reader.Resolve(cidFont?.Get("W")) as PdfArray, _reader)
            .TryGetValue(0, out var stated) ? stated : StatedWidth(cidFont?.Get("DW")) ?? DefaultCidWidth;
        // A number in a TJ array moves the text back by that many thousandths of the font size.
        return "[" + (-codes * width).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "] TJ";
    }

    // Set while the pass over the simple TrueType fonts runs: it follows the embedding, which may give a font the
    // program that lacks a glyph, and reads those fonts alone.
    private bool _notdefTrueTypePass;

    // Per simple TrueType font of the conversion: which of its codes show .notdef; null when its program gives no
    // verdict. Filled as the shows meet the fonts.
    private Dictionary<PdfDictionary, Func<int, bool>?>? _notdefTrueTypeTests;

    // The first code past the control range, the codes no encoding names a character for by default.
    private const int FirstPrintableCode = 0x20;

    /// <summary>The test telling which codes of the simple TrueType font named <paramref name="fontName"/> certainly
    /// show .notdef: a control code its encoding names no glyph for, which the program does not map either - the
    /// same certainty the Type 1 rule asks (a name the program reaches by a route of its own is no verdict); null for
    /// a font of another kind or one whose program gives no verdict.</summary>
    private Func<int, bool>? TrueTypeNotdefTest(NotdefRewriteState nd, string fontName)
    {
        if (_reader.ResolveDict(nd.fonts.Get(fontName)) is not { } font || font.GetName("Subtype") != "TrueType") return null;
        _notdefTrueTypeTests ??= new Dictionary<PdfDictionary, Func<int, bool>?>(ReferenceEqualityComparer.Instance);
        if (_notdefTrueTypeTests.TryGetValue(font, out var test)) return test;
        try
        {
            if (NotdefTest(font) is { } lacksGlyph)
            {
                var names = EncodingGlyphNames(font);
                test = code => code is >= 0 and < FirstPrintableCode && names[code] is null && lacksGlyph(code);
            }
        }
        catch { test = null; }
        return _notdefTrueTypeTests[font] = test;
    }

    /// <summary>A show of a simple font without the codes <paramref name="isNotdef"/> flags: a TJ of the other
    /// codes in their order, each code taken out leaving a number that moves the text on by its width, so what
    /// follows stays where it was. Character spacing, which a show adds per glyph, is not carried over.</summary>
    private string WithoutNotdefCodes(NotdefRewriteState nd, string fontName, byte[] shown, Func<int, bool> isNotdef) =>
        "[" + NotdefFreePieces(nd, fontName, shown, isNotdef) + "] TJ";

    /// <summary>A TJ show of a simple font without the codes <paramref name="isNotdef"/> flags: each string of its
    /// array as <see cref="WithoutNotdefCodes"/> writes one, each number kept. Null when the operands at
    /// <paramref name="start"/> are no array.</summary>
    private string? WithoutNotdefCodesInArray(NotdefRewriteState nd, string fontName, int start, int end, Func<int, bool> isNotdef)
    {
        var text = nd.text;
        var at = text.IndexOf('[', start);
        if (at < 0 || at >= end) return null;
        var array = new StringBuilder("[");
        for (at++; at < end;)
        {
            var c = text[at];
            if (char.IsWhiteSpace(c)) { at++; continue; }
            if (c == ']') return array.Append("] TJ").ToString();
            if (c == '(')
            {
                var close = at + 1;
                for (var depth = 1; close < end && depth > 0; close++)
                {
                    if (text[close] == '\\') close++;
                    else if (text[close] == '(') depth++;
                    else if (text[close] == ')') depth--;
                }
                array.Append(NotdefFreePieces(nd, fontName, DecodeLiteralStringBytes(text, at + 1, close - 1), isNotdef));
                at = close;
                continue;
            }
            if (c == '<')
            {
                var close = text.IndexOf('>', at + 1);
                if (close < 0 || close >= end) return null;
                array.Append(NotdefFreePieces(nd, fontName, DecodeHexStringBytes(text, at + 1, close), isNotdef));
                at = close + 1;
                continue;
            }
            var next = at;
            while (next < end && !char.IsWhiteSpace(text[next]) && text[next] is not ('[' or ']' or '(' or '<')) next++;
            if (next == at) return null;
            array.Append(text, at, next - at).Append(' ');
            at = next;
        }
        return null;
    }

    /// <summary>The pieces of a TJ array that show <paramref name="shown"/> without the codes
    /// <paramref name="isNotdef"/> flags, each followed by a space.</summary>
    private string NotdefFreePieces(NotdefRewriteState nd, string fontName, byte[] shown, Func<int, bool> isNotdef)
    {
        var font = _reader.ResolveDict(nd.fonts.Get(fontName))!;
        var widths = _reader.Resolve(font.Get("Widths")) as PdfArray;
        var firstChar = (int)((_reader.Resolve(font.Get("FirstChar")) as PdfInteger)?.Value ?? 0);
        var missing = StatedWidth(_reader.ResolveDict(font.Get("FontDescriptor"))?.Get("MissingWidth")) ?? 0;
        double Width(int code) => widths is not null && code - firstChar is var at && at >= 0 && at < widths.Count
            ? StatedWidth(widths[at]) ?? missing
            : missing;

        var text = new StringBuilder();
        var run = new StringBuilder();
        void EndRun()
        {
            if (run.Length == 0) return;
            text.Append('<').Append(run).Append("> ");
            run.Clear();
        }
        foreach (var code in shown)
        {
            if (!isNotdef(code))
            {
                run.Append(code.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
                continue;
            }
            EndRun();
            if (Width(code) is var width && width != 0)
                text.Append((-width).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
        }
        EndRun();
        return text.ToString();
    }

    private static void BeginOperand(NotdefRewriteState nd, int at) { if (nd.operandStart < 0) nd.operandStart = at; }

    private static void EndOperator(NotdefRewriteState nd) { nd.operandStart = -1; nd.strings.Clear(); }
}

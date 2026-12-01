using System.Globalization;
using Aspose.Pdf.Core;
using Aspose.Pdf.Devices;

namespace Aspose.Pdf;

/// <summary>What a colour space named in content means to a conversion into process inks.</summary>
internal enum InkSpace
{
    /// <summary>Nothing content has to restate: grey, CMYK, a palette, a spot colour, a pattern.</summary>
    Other,
    /// <summary>Three components read as red, green, blue.</summary>
    Rgb,
    /// <summary>Three components read as L*, a*, b*.</summary>
    Lab,
    /// <summary>An uncoloured pattern painted in a colour of three RGB components.</summary>
    PatternOverRgb,
}

/// <summary>
/// One content stream restated in process inks: every colour it sets in red, green and blue
/// - <c>rg</c>/<c>RG</c>, or <c>sc</c>/<c>scn</c> after an RGB or Lab space was chosen - is
/// set in cyan, magenta, yellow and black instead, and an inline image of RGB samples carries
/// ink samples. Everything else is copied byte for byte: only the operators restated change.
/// </summary>
internal sealed class ProcessInkContent
{
    private const int RgbComponents = 3;
    private const int InkComponents = 4;
    private const int EightBits = 8;

    private readonly ProcessInks _inks;
    private readonly Func<string, InkSpace> _spaceOf;
    private readonly Func<PdfDictionary, byte[], byte[]?> _decodeInline;
    private readonly Stack<(InkSpace fill, InkSpace stroke)> _saved = new();
    private readonly List<(int start, int end)> _operands = [];
    private byte[] _src = [];
    private MemoryStream _out = new();
    private int _pos, _copied;
    private InkSpace _fill, _stroke;
    private bool _changed;

    /// <param name="inks">The inks of a colour.</param>
    /// <param name="spaceOf">What a colour-space resource name of this stream means.</param>
    /// <param name="decodeInline">An inline image's samples, its filters undone, from its
    /// dictionary (keys and filter names spelt out) and data; null when they cannot be read.</param>
    public ProcessInkContent(ProcessInks inks, Func<string, InkSpace> spaceOf, Func<PdfDictionary, byte[], byte[]?> decodeInline)
    {
        _inks = inks;
        _spaceOf = spaceOf;
        _decodeInline = decodeInline;
    }

    /// <summary>True once a colour or an image was met that stays in RGB: a form this reader does not restate.</summary>
    public bool LeftRgb { get; private set; }

    /// <summary>The stream restated, or null when it sets nothing in RGB.</summary>
    public byte[]? Rewrite(byte[] content)
    {
        _src = content;
        _out = new MemoryStream(content.Length + content.Length / 8);
        _pos = _copied = 0;
        _fill = _stroke = InkSpace.Other;
        _saved.Clear();
        _operands.Clear();
        _changed = false;
        while (NextToken(out var start, out var isOperator))
        {
            if (!isOperator) { _operands.Add((start, _pos)); continue; }
            Operator(start);
            _operands.Clear();
        }
        if (!_changed) return null;
        _out.Write(_src, _copied, _src.Length - _copied);
        return _out.ToArray();
    }

    private void Operator(int start)
    {
        var length = _pos - start;
        byte a = _src[start], b = length > 1 ? _src[start + 1] : (byte)0, c = length > 2 ? _src[start + 2] : (byte)0;
        switch (length)
        {
            case 1 when a == 'q': _saved.Push((_fill, _stroke)); break;
            case 1 when a == 'Q': if (_saved.Count > 0) (_fill, _stroke) = _saved.Pop(); break;
            case 2 when a == 'r' && b == 'g': _fill = InkSpace.Other; DeviceRgb("k"); break;
            case 2 when a == 'R' && b == 'G': _stroke = InkSpace.Other; DeviceRgb("K"); break;
            case 1 when a is (byte)'g' or (byte)'k': _fill = InkSpace.Other; break;
            case 1 when a is (byte)'G' or (byte)'K': _stroke = InkSpace.Other; break;
            case 2 when a == 'c' && b == 's': _fill = ChooseSpace("cs"); break;
            case 2 when a == 'C' && b == 'S': _stroke = ChooseSpace("CS"); break;
            case 2 when a == 's' && b == 'c': SetColour(_fill); break;
            case 2 when a == 'S' && b == 'C': SetColour(_stroke); break;
            case 3 when a == 's' && b == 'c' && c == 'n': SetColour(_fill); break;
            case 3 when a == 'S' && b == 'C' && c == 'N': SetColour(_stroke); break;
            case 2 when a == 'B' && b == 'I': InlineImage(start); break;
        }
    }

    /// <summary><c>r g b rg</c> becomes <c>c m y k k</c>.</summary>
    private void DeviceRgb(string inkOperator)
    {
        if (_operands.Count < RgbComponents || !Numbers(_operands.Count - RgbComponents, RgbComponents, out var v)) { LeftRgb = true; return; }
        Replace(_operands[_operands.Count - RgbComponents].start, _pos, InkText(_inks.Convert(v[0], v[1], v[2])) + " " + inkOperator);
    }

    /// <summary>A space of three RGB or Lab components is chosen as DeviceCMYK instead; the
    /// colours set in it afterwards are restated by <see cref="SetColour"/>.</summary>
    private InkSpace ChooseSpace(string spaceOperator)
    {
        if (_operands.Count == 0) return InkSpace.Other;
        var (start, end) = _operands[_operands.Count - 1];
        if (_src[start] != '/') return InkSpace.Other;
        var name = Compat.Latin1.GetString(_src, start + 1, end - start - 1);
        var space = name switch
        {
            "DeviceRGB" or "RGB" => InkSpace.Rgb,
            "DeviceGray" or "DeviceCMYK" or "Pattern" or "G" or "CMYK" => InkSpace.Other,
            _ => _spaceOf(name),
        };
        if (space is InkSpace.Rgb or InkSpace.Lab) Replace(start, _pos, "/DeviceCMYK " + spaceOperator);
        return space;
    }

    private void SetColour(InkSpace space)
    {
        if (space == InkSpace.Other) return;
        var numbers = space == InkSpace.PatternOverRgb ? _operands.Count - 1 : _operands.Count;
        if (numbers != RgbComponents || !Numbers(0, RgbComponents, out var v)) { LeftRgb = true; return; }
        var inks = space == InkSpace.Lab ? _inks.Convert(LabToRgb(v, 0), LabToRgb(v, 1), LabToRgb(v, 2)) : _inks.Convert(v[0], v[1], v[2]);
        // The pattern's name, when one follows the numbers, stays where it is.
        Replace(_operands[0].start, _operands[RgbComponents - 1].end, InkText(inks));
    }

    /// <summary>One channel (0 red, 1 green, 2 blue; each 0..1) of an L*a*b* colour under D50.</summary>
    internal static double LabToRgb(double[] lab, int channel)
    {
        var fy = (lab[0] + 16) / 116;
        double fx = fy + lab[1] / 500, fz = fy - lab[2] / 200;
        static double Cube(double f) => f > 6.0 / 29 ? f * f * f : (f - 16.0 / 116) * 3 * (6.0 / 29) * (6.0 / 29);
        double x = 0.9642 * Cube(fx), y = Cube(fy), z = 0.8249 * Cube(fz);
        var linear = channel switch
        {
            0 => 3.1338561 * x - 1.6168667 * y - 0.4906146 * z,
            1 => -0.9787684 * x + 1.9161415 * y + 0.0334540 * z,
            _ => 0.0719453 * x - 0.2289914 * y + 1.4052427 * z,
        };
        linear = linear < 0 ? 0 : linear > 1 ? 1 : linear;
        return linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;
    }

    private static string InkText((double c, double m, double y, double k) inks) =>
        string.Join(" ", Text(inks.c), Text(inks.m), Text(inks.y), Text(inks.k));

    private static string Text(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private bool Numbers(int first, int count, out double[] values)
    {
        values = new double[count];
        for (var i = 0; i < count; i++)
        {
            var (start, end) = _operands[first + i];
            if (!double.TryParse(Compat.Latin1.GetString(_src, start, end - start), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
                return false;
        }
        return true;
    }

    private void Replace(int start, int end, string text)
    {
        _out.Write(_src, _copied, start - _copied);
        var bytes = Compat.Latin1.GetBytes(text);
        _out.Write(bytes, 0, bytes.Length);
        _copied = end;
        _changed = true;
    }

    // ---- inline images ----

    /// <summary><c>BI … ID data EI</c>: an image of 8-bit RGB samples is written again with
    /// ink samples, deflated; any other image is stepped over whole.</summary>
    private void InlineImage(int start)
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        string? key = null;
        int tokenStart;
        while (NextToken(out tokenStart, out var isOperator))
        {
            var token = Compat.Latin1.GetString(_src, tokenStart, _pos - tokenStart);
            if (isOperator && token == "ID") break;
            if (key is null) { key = token.TrimStart('/'); continue; }
            entries[key] = token;
            key = null;
        }
        if (_pos < _src.Length && IsSpace(_src[_pos])) _pos++;      // the one white-space byte after ID
        var dataStart = _pos;
        var dict = InlineDictionary(entries, out var rgb, out var plainLength);
        var dataEnd = plainLength >= 0 && dataStart + plainLength <= _src.Length ? dataStart + plainLength : FindInlineEnd(dataStart);
        _pos = dataEnd;
        while (_pos < _src.Length && IsSpace(_src[_pos])) _pos++;
        if (_pos + 1 < _src.Length && _src[_pos] == 'E' && _src[_pos + 1] == 'I') _pos += 2;
        if (!rgb) return;
        if (dict is null) { LeftRgb = true; return; }

        var data = new byte[dataEnd - dataStart];
        Array.Copy(_src, dataStart, data, 0, data.Length);
        int width = (int)dict.GetInt("Width"), height = (int)dict.GetInt("Height");
        var samples = dict.ContainsKey("Filter") ? _decodeInline(dict, data) : data;
        if (samples is null || width <= 0 || height <= 0 || samples.Length < (long)width * height * RgbComponents) { LeftRgb = true; return; }
        var deflated = IO.Filters.ManagedDeflater.DeflateZlib(_inks.ConvertRaster(samples, width * height));
        _out.Write(_src, _copied, start - _copied);
        var head = Compat.Latin1.GetBytes($"BI /W {width} /H {height} /BPC 8 /CS /CMYK /F /Fl ID\n");
        _out.Write(head, 0, head.Length);
        _out.Write(deflated, 0, deflated.Length);
        var tail = Compat.Latin1.GetBytes("\nEI");
        _out.Write(tail, 0, tail.Length);
        _copied = _pos;
        _changed = true;
    }

    /// <summary>The image dictionary with its keys and filter names spelt out, when the image
    /// is one this reader restates (8-bit RGB samples, no mask, no decode array, no filter
    /// parameters); <paramref name="rgb"/> says whether the image is in RGB at all, and
    /// <paramref name="plainLength"/> is the data's length when no filter packs it (-1 otherwise).</summary>
    private static PdfDictionary? InlineDictionary(Dictionary<string, string> entries, out bool rgb, out int plainLength)
    {
        string? Entry(string shortKey, string longKey) =>
            entries.TryGetValue(shortKey, out var v) || entries.TryGetValue(longKey, out v) ? v : null;

        plainLength = -1;
        var space = Entry("CS", "ColorSpace");
        var mask = Entry("IM", "ImageMask") == "true";
        rgb = !mask && space is "/RGB" or "/DeviceRGB";
        int.TryParse(Entry("W", "Width"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var width);
        int.TryParse(Entry("H", "Height"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var height);
        int.TryParse(Entry("BPC", "BitsPerComponent"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bits);
        var filter = Entry("F", "Filter");
        if (filter is null)
        {
            var components = mask ? 1 : space switch { "/RGB" or "/DeviceRGB" => RgbComponents, "/CMYK" or "/DeviceCMYK" => InkComponents, _ => 1 };
            if (mask) bits = 1;
            if (space is null or "/G" or "/DeviceGray" or "/RGB" or "/DeviceRGB" or "/CMYK" or "/DeviceCMYK" || mask)
                plainLength = (width * components * bits + 7) / 8 * height;
        }
        if (!rgb || bits != EightBits || Entry("D", "Decode") is not null || Entry("DP", "DecodeParms") is not null) return null;

        var dict = new PdfDictionary();
        dict.Set("Width", new PdfInteger(width));
        dict.Set("Height", new PdfInteger(height));
        if (filter is null) return dict;
        var names = new PdfArray();
        foreach (var part in filter.Trim('[', ']').Split(['/', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var full = part switch
            {
                "AHx" => "ASCIIHexDecode", "A85" => "ASCII85Decode", "LZW" => "LZWDecode", "Fl" => "FlateDecode", "RL" => "RunLengthDecode",
                "ASCIIHexDecode" or "ASCII85Decode" or "LZWDecode" or "FlateDecode" or "RunLengthDecode" => part,
                _ => null,
            };
            if (full is null) return null;      // a picture codec: not restated inline
            names.Add(new PdfName(full));
        }
        dict.Set("Filter", names);
        return dict;
    }

    /// <summary>Where packed inline data ends: the first <c>EI</c> standing between white space
    /// (or the stream's end) after <paramref name="from"/>.</summary>
    private int FindInlineEnd(int from)
    {
        for (var i = from; i + 1 < _src.Length; i++)
        {
            if (_src[i] != 'E' || _src[i + 1] != 'I') continue;
            var before = i == from || IsSpace(_src[i - 1]);
            var after = i + 2 >= _src.Length || IsSpace(_src[i + 2]);
            if (before && after) return i;
        }
        return _src.Length;
    }

    // ---- tokens ----

    private static bool IsSpace(byte b) => b is 0 or 9 or 10 or 12 or 13 or 32;

    private static bool IsDelimiter(byte b) =>
        b is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    /// <summary>The next token: an operand (a number, name, string, array or dictionary, each
    /// taken whole) or an operator. False at the stream's end.</summary>
    private bool NextToken(out int start, out bool isOperator)
    {
        isOperator = false;
        SkipSpaceAndComments();
        start = _pos;
        if (_pos >= _src.Length) return false;
        var first = _src[_pos];
        switch (first)
        {
            case (byte)'(': SkipLiteralString(); return true;
            case (byte)'[': SkipNested((byte)'[', (byte)']'); return true;
            case (byte)'<' when _pos + 1 < _src.Length && _src[_pos + 1] == '<': SkipDictionary(); return true;
            case (byte)'<':
                while (_pos < _src.Length && _src[_pos] != '>') _pos++;
                if (_pos < _src.Length) _pos++;
                return true;
            case (byte)'/': _pos++; SkipRegular(); return true;
            case (byte)')' or (byte)']' or (byte)'>' or (byte)'{' or (byte)'}': _pos++; return true;
        }
        SkipRegular();
        if (_pos == start) { _pos++; return true; }
        var number = first is (>= (byte)'0' and <= (byte)'9') or (byte)'+' or (byte)'-' or (byte)'.';
        isOperator = !number && !IsWord(start, "true") && !IsWord(start, "false") && !IsWord(start, "null");
        return true;
    }

    private bool IsWord(int start, string word)
    {
        if (_pos - start != word.Length) return false;
        for (var i = 0; i < word.Length; i++)
            if (_src[start + i] != word[i]) return false;
        return true;
    }

    private void SkipSpaceAndComments()
    {
        while (_pos < _src.Length)
        {
            if (IsSpace(_src[_pos])) { _pos++; continue; }
            if (_src[_pos] != '%') return;
            while (_pos < _src.Length && _src[_pos] is not (10 or 13)) _pos++;
        }
    }

    private void SkipRegular()
    {
        while (_pos < _src.Length && !IsSpace(_src[_pos]) && !IsDelimiter(_src[_pos])) _pos++;
    }

    private void SkipLiteralString()
    {
        var depth = 0;
        while (_pos < _src.Length)
        {
            var b = _src[_pos++];
            if (b == '\\') { _pos++; continue; }
            if (b == '(') depth++;
            else if (b == ')' && --depth == 0) return;
        }
    }

    private void SkipNested(byte open, byte close)
    {
        var depth = 0;
        while (_pos < _src.Length)
        {
            var b = _src[_pos];
            if (b == '(') { SkipLiteralString(); continue; }
            _pos++;
            if (b == open) depth++;
            else if (b == close && --depth == 0) return;
        }
    }

    private void SkipDictionary()
    {
        var depth = 0;
        while (_pos < _src.Length)
        {
            var b = _src[_pos];
            if (b == '(') { SkipLiteralString(); continue; }
            var pair = _pos + 1 < _src.Length && _src[_pos + 1] == b;
            if (b == '<' && pair) { depth++; _pos += 2; continue; }
            if (b == '>' && pair) { _pos += 2; if (--depth == 0) return; continue; }
            _pos++;
        }
    }
}

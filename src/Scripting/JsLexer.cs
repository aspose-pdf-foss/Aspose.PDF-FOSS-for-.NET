using System.Globalization;
using System.Text;

namespace Aspose.Pdf.Scripting;

internal enum JsTokenKind { Identifier, Number, String, Template, Regex, Punctuator, Eof }

/// <summary>One token of a script. A template literal arrives as one Template token per piece of
/// text, with the tokens of each <c>${...}</c> expression between them.</summary>
internal sealed class JsToken
{
    public JsTokenKind Kind;

    /// <summary>The identifier, punctuator, string value, regular-expression pattern or template text.</summary>
    public string Text = "";

    public double Number;

    /// <summary>A regular expression's flags.</summary>
    public string Flags = "";

    /// <summary>A line break stands between this token and the one before (automatic semicolons).</summary>
    public bool NewlineBefore;

    public int Line;

    /// <summary>A template piece that opens the literal (after the backquote).</summary>
    public bool TemplateHead;

    /// <summary>A template piece that closes the literal (ends at the backquote).</summary>
    public bool TemplateTail;

    public bool IsPunct(string p) => Kind == JsTokenKind.Punctuator && Text == p;

    public bool IsWord(string w) => Kind == JsTokenKind.Identifier && Text == w;

    public override string ToString() => Kind == JsTokenKind.Eof ? "end of input" : Text;
}

/// <summary>Cuts script source into tokens.</summary>
internal sealed class JsLexer
{
    private static readonly string[] Punctuators =
    {
        ">>>=", "...", "===", "!==", "**=", "<<=", ">>=", ">>>", "&&=", "||=", "??=",
        "=>", "==", "!=", "<=", ">=", "&&", "||", "??", "?.", "++", "--", "+=", "-=", "*=", "/=", "%=",
        "&=", "|=", "^=", "**", "<<", ">>",
        "{", "}", "(", ")", "[", "]", ";", ",", "<", ">", "+", "-", "*", "/", "%", "&", "|", "^", "!", "~",
        "?", ":", "=", ".",
    };

    /// <summary>The words after which a slash starts a regular expression rather than dividing.</summary>
    private static readonly HashSet<string> WordsBeforeExpression = new(StringComparer.Ordinal)
    {
        "return", "typeof", "instanceof", "in", "of", "new", "delete", "void", "throw", "case", "do", "else", "yield", "await",
    };

    private readonly string _s;
    private readonly List<JsToken> _tokens = new();
    private readonly Stack<int> _templateDepths = new();
    private int _i;
    private int _line;
    private int _braceDepth;
    private bool _newline;

    private JsLexer(string source, int firstLine)
    {
        _s = source;
        _line = firstLine;
    }

    public static List<JsToken> Tokenize(string source, int firstLine = 1) => new JsLexer(source, firstLine).Run();

    private List<JsToken> Run()
    {
        while (true)
        {
            SkipSpaceAndComments();
            int line = _line;
            if (_i >= _s.Length)
            {
                Add(new JsToken { Kind = JsTokenKind.Eof }, line);
                return _tokens;
            }
            Add(ReadToken(), line);
        }
    }

    private void Add(JsToken token, int line)
    {
        token.NewlineBefore = _newline;
        token.Line = line;
        _newline = false;
        _tokens.Add(token);
    }

    private JsSyntaxException Error(string message) => new(message, _line);

    private static bool IsLineTerminator(char c) => c is '\n' or '\r' or '\u2028' or '\u2029';

    private void SkipSpaceAndComments()
    {
        while (_i < _s.Length)
        {
            char c = _s[_i];
            if (IsLineTerminator(c)) { NewLine(c); continue; }
            if (char.IsWhiteSpace(c) || c == '\uFEFF') { _i++; continue; }
            if (c == '/' && Peek(1) == '/') { SkipLine(); continue; }
            if (c == '/' && Peek(1) == '*') { SkipBlockComment(); continue; }
            // A page script may still wrap itself in an HTML comment: both markers read as line comments.
            if (c == '<' && string.CompareOrdinal(_s, _i, "<!--", 0, 4) == 0) { SkipLine(); continue; }
            if (c == '-' && (_newline || _tokens.Count == 0) && string.CompareOrdinal(_s, _i, "-->", 0, 3) == 0) { SkipLine(); continue; }
            return;
        }
    }

    private void NewLine(char c)
    {
        _i += c == '\r' && Peek(1) == '\n' ? 2 : 1;
        _line++;
        _newline = true;
    }

    private char Peek(int ahead) => _i + ahead < _s.Length ? _s[_i + ahead] : '\0';

    private void SkipLine()
    {
        while (_i < _s.Length && !IsLineTerminator(_s[_i])) _i++;
    }

    private void SkipBlockComment()
    {
        _i += 2;
        while (_i < _s.Length && !(_s[_i] == '*' && Peek(1) == '/'))
        {
            if (IsLineTerminator(_s[_i])) NewLine(_s[_i]);
            else _i++;
        }
        if (_i >= _s.Length) throw Error("Unterminated comment");
        _i += 2;
    }

    private JsToken ReadToken()
    {
        char c = _s[_i];
        if (c is '"' or '\'') return ReadString(c);
        if (c == '`') { _i++; return ReadTemplate(head: true); }
        if (char.IsDigit(c) || (c == '.' && char.IsDigit(Peek(1)))) return ReadNumber();
        if (IsIdentifierStart(c)) return ReadIdentifier();
        if (c == '/' && RegexMayStart() && ReadRegex() is { } regex) return regex;
        return ReadPunctuator();
    }

    private JsToken ReadPunctuator()
    {
        foreach (var p in Punctuators)
        {
            if (string.CompareOrdinal(_s, _i, p, 0, p.Length) != 0) continue;
            // a?.5:1 is a conditional, not an optional chain
            if (p == "?." && char.IsDigit(Peek(2))) continue;
            _i += p.Length;
            return Punctuator(p);
        }
        throw Error("Unexpected character '" + _s[_i] + "'");
    }

    private JsToken Punctuator(string p)
    {
        if (p == "{") _braceDepth++;
        else if (p == "}")
        {
            if (_templateDepths.Count > 0 && _templateDepths.Peek() == _braceDepth)
            {
                _templateDepths.Pop();
                return ReadTemplate(head: false);
            }
            _braceDepth--;
        }
        return new JsToken { Kind = JsTokenKind.Punctuator, Text = p };
    }

    private static bool IsIdentifierStart(char c) => char.IsLetter(c) || c is '$' or '_' or '\\';

    private static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c is '$' or '_' or '\u200C' or '\u200D'
        || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.ConnectorPunctuation;

    private JsToken ReadIdentifier()
    {
        var sb = new StringBuilder();
        while (_i < _s.Length)
        {
            char c = _s[_i];
            if (c == '\\' && Peek(1) == 'u') { _i += 2; sb.Append(ReadUnicodeEscape()); continue; }
            if (!IsIdentifierPart(c)) break;
            sb.Append(c);
            _i++;
        }
        if (sb.Length == 0) throw Error("Unexpected character '\\'");
        return new JsToken { Kind = JsTokenKind.Identifier, Text = sb.ToString() };
    }

    private JsToken ReadNumber()
    {
        int start = _i;
        if (_s[_i] == '0' && Peek(1) is 'x' or 'X' or 'o' or 'O' or 'b' or 'B')
        {
            int radix = char.ToLowerInvariant(Peek(1)) switch { 'x' => 16, 'o' => 8, _ => 2 };
            _i += 2;
            return NumberToken(ReadDigits(radix, start));
        }
        if (_s[_i] == '0' && char.IsDigit(Peek(1)) && IsLegacyOctal()) { _i++; return NumberToken(ReadDigits(8, start)); }
        while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
        if (_i < _s.Length && _s[_i] == '.') { _i++; while (_i < _s.Length && char.IsDigit(_s[_i])) _i++; }
        if (_i < _s.Length && _s[_i] is 'e' or 'E')
        {
            int mark = _i++;
            if (_i < _s.Length && _s[_i] is '+' or '-') _i++;
            if (_i < _s.Length && char.IsDigit(_s[_i])) { while (_i < _s.Length && char.IsDigit(_s[_i])) _i++; }
            else _i = mark;
        }
        var text = _s.Substring(start, _i - start);
        return NumberToken(JsEngine.ParseDecimal(text));
    }

    private bool IsLegacyOctal()
    {
        for (int j = _i + 1; j < _s.Length && char.IsDigit(_s[j]); j++)
        {
            if (_s[j] > '7') return false;
        }
        return true;
    }

    private double ReadDigits(int radix, int start)
    {
        double value = 0;
        int digits = 0;
        while (_i < _s.Length)
        {
            int d = HexValue(_s[_i]);
            if (d < 0 || d >= radix) break;
            value = value * radix + d;
            digits++;
            _i++;
        }
        if (digits == 0) throw Error("Invalid number '" + _s.Substring(start, _i - start) + "'");
        return value;
    }

    private static int HexValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1,
    };

    private static JsToken NumberToken(double value) => new() { Kind = JsTokenKind.Number, Number = value, Text = "number" };

    private JsToken ReadString(char quote)
    {
        _i++;
        var sb = new StringBuilder();
        while (true)
        {
            if (_i >= _s.Length || _s[_i] is '\n' or '\r') throw Error("Unterminated string");
            char c = _s[_i++];
            if (c == quote) break;
            if (c == '\\') ReadEscape(sb);
            else sb.Append(c);
        }
        return new JsToken { Kind = JsTokenKind.String, Text = sb.ToString() };
    }

    /// <summary>The character(s) an escape after a backslash stands for; a backslash before a line break continues the line.</summary>
    private void ReadEscape(StringBuilder sb)
    {
        if (_i >= _s.Length) throw Error("Unterminated string");
        char c = _s[_i++];
        switch (c)
        {
            case 'n': sb.Append('\n'); break;
            case 't': sb.Append('\t'); break;
            case 'r': sb.Append('\r'); break;
            case 'b': sb.Append('\b'); break;
            case 'f': sb.Append('\f'); break;
            case 'v': sb.Append('\v'); break;
            case 'x': sb.Append((char)ReadHex(2)); break;
            case 'u': sb.Append(ReadUnicodeEscape()); break;
            case '\r':
                if (_i < _s.Length && _s[_i] == '\n') _i++;
                _line++;
                break;
            case '\n' or '\u2028' or '\u2029': _line++; break;
            case >= '0' and <= '7': sb.Append(ReadOctalEscape(c)); break;
            default: sb.Append(c); break;
        }
    }

    private char ReadOctalEscape(char first)
    {
        int value = first - '0';
        int max = first <= '3' ? 2 : 1;
        for (int n = 0; n < max && _i < _s.Length && _s[_i] is >= '0' and <= '7'; n++) value = value * 8 + (_s[_i++] - '0');
        return (char)value;
    }

    private int ReadHex(int count)
    {
        int value = 0;
        for (int n = 0; n < count; n++)
        {
            int d = _i < _s.Length ? HexValue(_s[_i]) : -1;
            if (d < 0) throw Error("Invalid escape");
            value = value * 16 + d;
            _i++;
        }
        return value;
    }

    /// <summary>After "\u": four hex digits, or a code point in braces.</summary>
    private string ReadUnicodeEscape()
    {
        if (_i >= _s.Length || _s[_i] != '{') return ((char)ReadHex(4)).ToString();
        _i++;
        int value = 0;
        while (_i < _s.Length && _s[_i] != '}')
        {
            int d = HexValue(_s[_i++]);
            if (d < 0 || value > 0x10FFFF) throw Error("Invalid escape");
            value = value * 16 + d;
        }
        _i++;
        if (value > 0x10FFFF) throw Error("Invalid escape");
        return char.ConvertFromUtf32(value);
    }

    /// <summary>Reads template text up to a <c>${</c> or the closing backquote.</summary>
    private JsToken ReadTemplate(bool head)
    {
        var sb = new StringBuilder();
        while (true)
        {
            if (_i >= _s.Length) throw Error("Unterminated template literal");
            char c = _s[_i++];
            if (c == '`') return new JsToken { Kind = JsTokenKind.Template, Text = sb.ToString(), TemplateHead = head, TemplateTail = true };
            if (c == '$' && _i < _s.Length && _s[_i] == '{')
            {
                _i++;
                _templateDepths.Push(_braceDepth);
                return new JsToken { Kind = JsTokenKind.Template, Text = sb.ToString(), TemplateHead = head };
            }
            if (c == '\\') { ReadEscape(sb); continue; }
            if (c == '\r')
            {
                if (_i < _s.Length && _s[_i] == '\n') _i++;
                sb.Append('\n');
                _line++;
                continue;
            }
            if (c == '\n') _line++;
            sb.Append(c);
        }
    }

    /// <summary>A slash starts a regular expression where a value may start: at the start, after an
    /// operator, an opening bracket or a keyword that takes an expression - not after a value.</summary>
    private bool RegexMayStart()
    {
        if (_tokens.Count == 0) return true;
        var last = _tokens[_tokens.Count - 1];
        return last.Kind switch
        {
            JsTokenKind.Punctuator => last.Text is not (")" or "]" or "}" or "++" or "--"),
            JsTokenKind.Identifier => WordsBeforeExpression.Contains(last.Text),
            JsTokenKind.Template => !last.TemplateTail,
            _ => false,
        };
    }

    /// <summary>Reads /pattern/flags; null (nothing read) when the line ends first.</summary>
    private JsToken? ReadRegex()
    {
        int i = _i + 1;
        bool inClass = false;
        while (i < _s.Length && !IsLineTerminator(_s[i]))
        {
            char c = _s[i];
            if (c == '/' && !inClass) break;
            if (c == '[') inClass = true;
            else if (c == ']') inClass = false;
            i += c == '\\' ? 2 : 1;
        }
        if (i >= _s.Length || _s[i] != '/') return null;
        var pattern = _s.Substring(_i + 1, i - _i - 1);
        int f = i + 1;
        while (f < _s.Length && IsIdentifierPart(_s[f])) f++;
        var token = new JsToken { Kind = JsTokenKind.Regex, Text = pattern, Flags = _s.Substring(i + 1, f - i - 1) };
        _i = f;
        return token;
    }
}

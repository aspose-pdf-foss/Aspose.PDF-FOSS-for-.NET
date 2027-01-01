using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Scripting;

/// <summary>A RegExp: the script's pattern and flags, and the CLR expression it compiled to (with the
/// names of its capture groups by position, since the CLR numbers named groups last).</summary>
internal sealed class JsRegExpObject : JsObject
{
    public JsRegExpObject(JsObject prototype, string source, string flags, Regex regex, string?[] groupNames) : base(prototype)
    {
        Source = source;
        Flags = flags;
        Regex = regex;
        GroupNames = groupNames;
        DefineHidden("lastIndex", 0.0);
        DefineHidden("source", source.Length == 0 ? "(?:)" : source);
        DefineHidden("flags", flags);
        DefineHidden("global", IsGlobal);
        DefineHidden("ignoreCase", flags.IndexOf('i') >= 0);
        DefineHidden("multiline", flags.IndexOf('m') >= 0);
        DefineHidden("sticky", IsSticky);
    }

    public string Source { get; }

    public string Flags { get; }

    public Regex Regex { get; }

    /// <summary>The name of each capture group, from group 1; null for an unnamed one.</summary>
    public string?[] GroupNames { get; }

    public bool IsGlobal => Flags.IndexOf('g') >= 0;

    public bool IsSticky => Flags.IndexOf('y') >= 0;

    public override string ClassName => "RegExp";
}

// RegExp and the regular-expression methods of String.prototype.
internal sealed partial class JsEngine
{
    private const string RegExpFlags = "dgimsuy";

    /// <summary>What a JavaScript dot (outside dotAll) and the line-start/end anchors treat as a line break.</summary>
    private const string JsNotLineBreak = @"[^\n\r\u2028\u2029]";
    private const string JsLineEnd = @"(?=[\n\r\u2028\u2029]|\z)";
    private const string JsLineStart = @"(?<=[\n\r\u2028\u2029]|\A)";

    private readonly Dictionary<string, (Regex Regex, string?[] Names)> _regexCache = new(StringComparer.Ordinal);

    private void InstallRegExp()
    {
        RegExpPrototype = new JsObject(ObjectPrototype);
        Constructor("RegExp", 2, RegExpPrototype, (_, a) => RegExpConstruct(a), RegExpConstruct);
        var p = RegExpPrototype;
        Method(p, "exec", 1, (t, a) => RegExpExec(ThisRegExp(t), ToString(Arg(a, 0))));
        Method(p, "test", 1, (t, a) => RegExpExec(ThisRegExp(t), ToString(Arg(a, 0))) is not null);
        Method(p, "toString", 0, (t, _) => "/" + ThisRegExp(t).Get("source") + "/" + ThisRegExp(t).Flags);
    }

    private JsRegExpObject ThisRegExp(object? thisValue)
        => thisValue as JsRegExpObject ?? throw TypeError("RegExp.prototype method called on a value that is not a RegExp");

    private object? RegExpConstruct(object?[] args)
    {
        var pattern = Arg(args, 0);
        var flags = Arg(args, 1);
        if (pattern is JsRegExpObject existing)
            return NewRegExp(existing.Source, flags is JsUndefined ? existing.Flags : ToString(flags));
        return NewRegExp(pattern is JsUndefined ? "" : ToString(pattern), flags is JsUndefined ? "" : ToString(flags));
    }

    internal JsRegExpObject NewRegExp(string pattern, string flags)
    {
        if (flags.Any(f => RegExpFlags.IndexOf(f) < 0) || flags.Distinct().Count() != flags.Length)
            throw SyntaxError("Invalid regular expression flags '" + flags + "'");
        var key = flags + "/" + pattern;
        if (!_regexCache.TryGetValue(key, out var compiled))
        {
            var options = RegexOptions.CultureInvariant;
            if (flags.IndexOf('i') >= 0) options |= RegexOptions.IgnoreCase;
            var names = new List<string?>();
            var translated = TranslatePattern(pattern, flags, names);
            try { compiled = (new Regex(translated, options, RegexLimits.Timeout), names.ToArray()); }
            catch (ArgumentException e) { throw SyntaxError("Invalid regular expression: /" + pattern + "/: " + e.Message); }
            _regexCache[key] = compiled;
        }
        return new JsRegExpObject(RegExpPrototype, pattern, flags, compiled.Regex, compiled.Names);
    }

    /// <summary>A script pattern in CLR syntax: JavaScript's ASCII \d and \w, its dot and anchors, empty
    /// classes, and named groups made positional (their names collected in <paramref name="names"/>).</summary>
    private static string TranslatePattern(string pattern, string flags, List<string?> names)
    {
        var sb = new StringBuilder();
        bool inClass = false;
        int i = 0;
        while (i < pattern.Length)
        {
            char c = pattern[i];
            int last = i;
            if (c == '\\' && i + 1 < pattern.Length) last = TranslateEscape(pattern, i, inClass, names, sb);
            else if (inClass)
            {
                if (c == ']') inClass = false;
                sb.Append(c);
            }
            else last = TranslateOutsideClass(pattern, i, names, sb, ref inClass, flags);
            i = last + 1;
        }
        return sb.ToString();
    }

    /// <summary>One character (or construct) outside a class; returns the index of the last one it read.</summary>
    private static int TranslateOutsideClass(string pattern, int i, List<string?> names, StringBuilder sb, ref bool inClass, string flags)
    {
        bool multiline = flags.IndexOf('m') >= 0, dotAll = flags.IndexOf('s') >= 0;
        switch (pattern[i])
        {
            case '[': return TranslateClassStart(pattern, i, sb, ref inClass);
            case '.': sb.Append(dotAll ? @"[\s\S]" : JsNotLineBreak); return i;
            case '$': sb.Append(multiline ? JsLineEnd : @"\z"); return i;
            case '^': sb.Append(multiline ? JsLineStart : @"\A"); return i;
            case '(': return TranslateGroup(pattern, i, names, sb);
            default: sb.Append(pattern[i]); return i;
        }
    }

    private static int TranslateClassStart(string pattern, int i, StringBuilder sb, ref bool inClass)
    {
        if (string.CompareOrdinal(pattern, i, "[^]", 0, 3) == 0) { sb.Append(@"[\s\S]"); return i + 2; }
        if (string.CompareOrdinal(pattern, i, "[]", 0, 2) == 0) { sb.Append("(?!)"); return i + 1; }
        inClass = true;
        sb.Append('[');
        // A leading ']' or '^]' is a literal in the CLR syntax but closes the class in JavaScript (handled above).
        return i;
    }

    private static int TranslateGroup(string pattern, int i, List<string?> names, StringBuilder sb)
    {
        bool named = string.CompareOrdinal(pattern, i, "(?<", 0, 3) == 0 && i + 3 < pattern.Length && pattern[i + 3] is not ('=' or '!');
        if (named)
        {
            int close = pattern.IndexOf('>', i + 3);
            if (close > 0)
            {
                names.Add(pattern.Substring(i + 3, close - i - 3));
                sb.Append('(');
                return close;
            }
        }
        if (i + 1 >= pattern.Length || pattern[i + 1] != '?') names.Add(null);
        sb.Append('(');
        return i;
    }

    private static int TranslateEscape(string pattern, int i, bool inClass, List<string?> names, StringBuilder sb)
    {
        char e = pattern[i + 1];
        switch (e)
        {
            case 'd': sb.Append(inClass ? "0-9" : "[0-9]"); return i + 1;
            case 'D' when !inClass: sb.Append("[^0-9]"); return i + 1;
            case 'w': sb.Append(inClass ? "a-zA-Z0-9_" : "[a-zA-Z0-9_]"); return i + 1;
            case 'W' when !inClass: sb.Append("[^a-zA-Z0-9_]"); return i + 1;
            case 'k' when i + 2 < pattern.Length && pattern[i + 2] == '<':
                int close = pattern.IndexOf('>', i + 3);
                int index = close < 0 ? -1 : names.IndexOf(pattern.Substring(i + 3, close - i - 3));
                if (index < 0) break;
                sb.Append('\\').Append(index + 1);
                return close;
            case 'u' when i + 2 < pattern.Length && pattern[i + 2] == '{':
                int end = pattern.IndexOf('}', i + 3);
                if (end < 0) break;
                var code = Convert.ToInt32(pattern.Substring(i + 3, end - i - 3), 16);
                sb.Append(Regex.Escape(char.ConvertFromUtf32(code)));
                return end;
        }
        sb.Append('\\').Append(e);
        return i + 1;
    }

    /// <summary>The match from the expression's lastIndex (global or sticky) or the start; null when none.</summary>
    private static Match? MatchFrom(JsRegExpObject re, string s, int start)
    {
        if (start > s.Length) return null;
        var m = re.Regex.Match(s, start);
        if (!m.Success || (re.IsSticky && m.Index != start)) return null;
        return m;
    }

    /// <summary>RegExp.prototype.exec: the match array (with index, input and groups), or null; a global or
    /// sticky expression moves its lastIndex.</summary>
    internal JsArray? RegExpExec(JsRegExpObject re, string s)
    {
        bool moves = re.IsGlobal || re.IsSticky;
        int start = moves ? (int)Math.Max(Math.Min(ToInteger(re.Get("lastIndex")), int.MaxValue), 0) : 0;
        var m = MatchFrom(re, s, start);
        if (m is null)
        {
            if (moves) re.Set("lastIndex", 0.0);
            return null;
        }
        if (moves) re.Set("lastIndex", (double)(m.Index + m.Length));
        return MatchArray(re, m, s);
    }

    private JsArray MatchArray(JsRegExpObject re, Match m, string input)
    {
        var items = new List<object?> { m.Value };
        JsObject? groups = null;
        for (int g = 1; g < m.Groups.Count; g++)
        {
            object? value = m.Groups[g].Success ? m.Groups[g].Value : JsUndefined.Value;
            items.Add(value);
            if (g - 1 < re.GroupNames.Length && re.GroupNames[g - 1] is { } name) (groups ??= NewObject()).SetOwn(name, value);
        }
        var array = NewArrayOf(items);
        array.SetOwn("index", (double)m.Index);
        array.SetOwn("input", input);
        array.SetOwn("groups", (object?)groups ?? JsUndefined.Value);
        return array;
    }

    /// <summary>String.prototype.replace and replaceAll with a RegExp: every match of a global one, else the first.</summary>
    private string RegExpReplace(JsRegExpObject re, string s, object? replacement)
    {
        var sb = new StringBuilder();
        int last = 0;
        int start = !re.IsGlobal && re.IsSticky ? (int)ToInteger(re.Get("lastIndex")) : 0;
        while (MatchFrom(re, s, start) is { } m)
        {
            sb.Append(s, last, m.Index - last);
            var groups = Enumerable.Range(1, m.Groups.Count - 1).Select(g => m.Groups[g].Success ? (object?)m.Groups[g].Value : JsUndefined.Value).ToList();
            var named = MatchArray(re, m, s).Get("groups");
            sb.Append(Substitute(replacement, m.Value, m.Index, s, groups, named));
            CheckStringLength(sb.Length);
            last = m.Index + m.Length;
            if (!re.IsGlobal) break;
            start = m.Length == 0 ? last + 1 : last;
        }
        if (re.IsGlobal || re.IsSticky) re.Set("lastIndex", 0.0);
        sb.Append(s, last, s.Length - last);
        return sb.ToString();
    }

    /// <summary>The text a replacement puts for one match: a function's result, or the template with its $ patterns expanded.</summary>
    private string Substitute(object? replacement, string matched, int position, string s, List<object?> groups, object? named)
    {
        if (replacement is JsFunction f)
        {
            var args = new List<object?> { matched };
            args.AddRange(groups);
            args.Add((double)position);
            args.Add(s);
            if (named is JsObject) args.Add(named);
            return ToString(f.Call(JsUndefined.Value, args.ToArray()));
        }
        var template = ToString(replacement);
        if (template.IndexOf('$') < 0) return template;
        var sb = new StringBuilder();
        int i = 0;
        while (i < template.Length)
        {
            char c = template[i];
            if (c != '$' || i + 1 >= template.Length) sb.Append(c);
            else i = ExpandDollar(template, i, matched, position, s, groups, named, sb);
            i++;
        }
        return sb.ToString();
    }

    private int ExpandDollar(string template, int i, string matched, int position, string s, List<object?> groups, object? named, StringBuilder sb)
    {
        char n = template[i + 1];
        switch (n)
        {
            case '$': sb.Append('$'); return i + 1;
            case '&': sb.Append(matched); return i + 1;
            case '`': sb.Append(s, 0, position); return i + 1;
            case '\'':
                int after = Math.Min(position + matched.Length, s.Length);
                sb.Append(s, after, s.Length - after);
                return i + 1;
            case '<' when named is JsObject names:
                int close = template.IndexOf('>', i + 2);
                if (close < 0) break;
                var value = names.Get(template.Substring(i + 2, close - i - 2));
                if (value is not JsUndefined) sb.Append(ToString(value));
                return close;
            case >= '0' and <= '9':
                int two = i + 2 < template.Length && char.IsDigit(template[i + 2]) ? (n - '0') * 10 + (template[i + 2] - '0') : -1;
                if (two >= 1 && two <= groups.Count) { AppendGroup(sb, groups[two - 1]); return i + 2; }
                int one = n - '0';
                if (one >= 1 && one <= groups.Count) { AppendGroup(sb, groups[one - 1]); return i + 1; }
                break;
        }
        sb.Append('$');
        return i;
    }

    private void AppendGroup(StringBuilder sb, object? group)
    {
        if (group is not JsUndefined) sb.Append(ToString(group));
    }

    private object? RegExpSplit(JsRegExpObject re, string s, uint limit)
    {
        var result = new List<object?>();
        if (limit == 0) return NewArray(result);
        if (s.Length == 0) return NewArray(re.Regex.Match(s).Success ? result : new List<object?> { s });
        int p = 0, q = 0;
        while (q < s.Length)
        {
            var m = re.Regex.Match(s, q);
            if (!m.Success || m.Index >= s.Length) break;
            q = m.Index;
            int e = m.Index + m.Length;
            if (e == p) { q++; continue; }
            result.Add(s.Substring(p, q - p));
            if (result.Count == limit) return NewArray(result);
            for (int g = 1; g < m.Groups.Count; g++)
            {
                result.Add(m.Groups[g].Success ? m.Groups[g].Value : JsUndefined.Value);
                if (result.Count == limit) return NewArray(result);
            }
            p = e;
            q = p;
        }
        result.Add(s.Substring(p));
        return NewArray(result);
    }

    private object? RegExpMatch(JsRegExpObject re, string s)
    {
        if (!re.IsGlobal) return RegExpExec(re, s);
        var all = new List<object?>();
        int start = 0;
        while (MatchFrom(re, s, start) is { } m)
        {
            all.Add(m.Value);
            start = m.Index + Math.Max(m.Length, 1);
        }
        re.Set("lastIndex", 0.0);
        return all.Count == 0 ? null : NewArray(all);
    }
}

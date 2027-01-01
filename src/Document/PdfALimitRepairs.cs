using System.Text;
using System.Text.RegularExpressions;
using Aspose.Pdf.Core;
using Aspose.Pdf.Optimization;

namespace Aspose.Pdf;

public sealed partial class Document
{
    private const long MaxPdfAInteger = int.MaxValue;
    private const long MinPdfAInteger = int.MinValue;
    private const int MaxPdfANameBytes = 127;
    private const int MaxPdfA1StringBytes = 65535;
    private const int MaxPdfA2StringBytes = 32767;
    private const string IntegerOutOfRange = "Integer value is out of range";

    private static string LimitsClause(string part) => part == "1" ? "6.1.12" : "6.1.13";

    // The resource categories whose keys a content stream names: a key of these is renamed with its uses.
    private static readonly string[] NamedResourceCategories =
        ["ColorSpace", "Font", "XObject", "ExtGState", "Pattern", "Shading", "Properties"];


    /// <summary>ISO 19005-1 6.1.12, 19005-2/-3 6.1.13: an integer lies within ±2^31 and a name holds at most 127
    /// bytes, a string 65535 bytes in part 1 and 32767 in the others. An integer past the range takes the nearest
    /// value within it, a resource name past the length is renamed in its resource dictionary and in the content
    /// that uses it, and a string past it is cut to it where <paramref name="cutStrings"/>; what is not repaired
    /// stays and is logged as such. Without <paramref name="repair"/> the problems are only logged.</summary>
    private void ApplyObjectLimits(string part, List<PdfAViolation> log, bool repair, bool cutStrings)
    {
        var compressed = _reader.XRefTable.Entries.Values.Any(e => e.InUse && e.IsCompressed);
        if (!compressed && !MayExceedLimits(FileBytes) && !HasLargeObject()) return;

        var limits = new ObjectLimits(LimitsClause(part), part == "1" ? MaxPdfA1StringBytes : MaxPdfA2StringBytes, repair, cutStrings);
        var renamed = new Dictionary<PdfDictionary, Dictionary<string, string>>(ReferenceEqualityComparer.Instance);
        var infrastructure = _reader.XRefTable.InfrastructureObjectNumbers();
        foreach (var entry in _reader.XRefTable.Entries.Values.OrderBy(e => e.ObjectNumber).ToList())
        {
            if (!entry.InUse || entry.ObjectNumber == 0 || infrastructure.Contains(entry.ObjectNumber)) continue;
            PdfObject? obj;
            try { obj = _reader.Resolve(new PdfIndirectRef(entry.ObjectNumber, entry.Generation)); }
            catch { continue; }
            var holder = obj is PdfStream stream ? stream.Dict : obj;
            if (holder is not null) ApplyLimitsTo(holder, entry.ObjectNumber, limits, log, renamed);
        }
        if (renamed.Count > 0) RenameInContent(renamed);
    }

    /// <summary>What <see cref="ApplyObjectLimits"/> looks for and does about it.</summary>
    private readonly record struct ObjectLimits(string Clause, int MaxStringBytes, bool Repair, bool CutStrings);

    /// <summary>Whether an object outside the object streams takes more of the file than the shortest string past a
    /// limit does, not counting a stream's data.</summary>
    private bool HasLargeObject()
    {
        var entries = _reader.XRefTable.Entries.Values.Where(e => e is { InUse: true, IsCompressed: false } && e.ObjectNumber > 0)
            .OrderBy(e => e.Offset).ToList();
        for (var i = 0; i < entries.Count; i++)
        {
            var size = (i + 1 < entries.Count ? entries[i + 1].Offset : FileBytes.Length) - entries[i].Offset;
            if (size <= MaxPdfA2StringBytes) continue;
            PdfObject? obj;
            try { obj = _reader.Resolve(new PdfIndirectRef(entries[i].ObjectNumber, entries[i].Generation)); }
            catch { continue; }
            if (size - (obj is PdfStream stream ? stream.RawData.Length : 0) > MaxPdfA2StringBytes) return true;
        }
        return false;
    }

    /// <summary>The string cut to <paramref name="maxBytes"/>, between two characters of its encoding.</summary>
    private static PdfString CutString(PdfString text, int maxBytes)
    {
        var bytes = text.Value;
        var length = maxBytes;
        if (bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            length -= length % 2;
            // a high surrogate at the end has lost its other half
            if (bytes[length - 2] is >= 0xD8 and <= 0xDB) length -= 2;
        }
        else if (bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            while ((bytes[length] & 0xC0) == 0x80) length--;
        return new PdfString(bytes[..length], text.IsHex);
    }

    /// <summary>Apply the limits to one object and the direct objects it holds.</summary>
    private void ApplyLimitsTo(PdfObject root, int objectNumber, ObjectLimits limits, List<PdfAViolation> log,
        Dictionary<PdfDictionary, Dictionary<string, string>> renamed)
    {
        var id = objectNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);
        void Log(string description, bool repaired) => log.Add(new PdfAViolation
        {
            Rule = "ImplementationLimits",
            Clause = limits.Clause,
            Description = description,
            ObjectId = id,
            Convertable = repaired,
        });
        PdfObject Repaired(PdfObject value, PdfDictionary? holder)
        {
            if (value is PdfInteger { Value: > MaxPdfAInteger or < MinPdfAInteger } big)
            {
                Log(IntegerOutOfRange, repaired: true);
                return limits.Repair ? new PdfInteger(big.Value > 0 ? MaxPdfAInteger : MinPdfAInteger) : value;
            }
            if (value is PdfString text && text.Value.Length > limits.MaxStringBytes)
            {
                // The bytes of a signature are no text: cut, they are no signature either.
                var cut = limits.CutStrings && holder?.ContainsKey("ByteRange") != true;
                Log("The PDF string object length is larger that allowed by implementation limits", repaired: cut);
                return cut && limits.Repair ? CutString(text, limits.MaxStringBytes) : value;
            }
            if (value is PdfName name && TooLong(name.Value)) Log("Name object with a length greater than 127 bytes", repaired: false);
            return value;
        }

        var pending = new Stack<PdfObject>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            switch (pending.Pop())
            {
                case PdfDictionary dict:
                    foreach (var key in dict.Keys.ToList())
                    {
                        var value = dict.Get(key)!;
                        if (Repaired(value, dict) is var fixedValue && !ReferenceEquals(fixedValue, value)) dict.Set(key, fixedValue);
                        if (value is PdfDictionary or PdfArray) pending.Push(value);
                        if (TooLong(key))
                            Log("Name object with a length greater than 127 bytes", repaired: limits.Repair ? RenameResourceKey(dict, key, renamed) : OwningResources(dict) is not null);
                    }
                    break;
                case PdfArray array:
                    for (var i = 0; i < array.Count; i++)
                    {
                        var value = array[i];
                        if (Repaired(value, null) is var fixedValue && !ReferenceEquals(fixedValue, value)) array.ReplaceAt(i, fixedValue);
                        if (value is PdfDictionary or PdfArray) pending.Push(value);
                    }
                    break;
            }
        }
    }

    private static bool TooLong(string name) => Encoding.UTF8.GetByteCount(name) > MaxPdfANameBytes;

    private const int IntegerDigitsToCheck = 10;

    /// <summary>Whether the file's bytes show what the object walk looks for: a run of ten digits or more that does
    /// not start a line (the cross-reference table's offsets do), or a name longer than the limit.</summary>
    private static bool MayExceedLimits(byte[] bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            var b = bytes[i];
            if (b == (byte)'/')
            {
                var end = i + 1;
                while (end < bytes.Length && IsRegularByte(bytes[end])) end++;
                if (end - i - 1 > MaxPdfANameBytes) return true;
                i = end - 1;
            }
            else if (b is >= (byte)'0' and <= (byte)'9')
            {
                var end = i;
                while (end < bytes.Length && bytes[end] is >= (byte)'0' and <= (byte)'9') end++;
                var startsLine = i == 0 || bytes[i - 1] is (byte)'\n' or (byte)'\r';
                if (end - i >= IntegerDigitsToCheck && !startsLine) return true;
                i = end - 1;
            }
        }
        return false;
    }

    private static bool IsRegularByte(byte b) =>
        b > (byte)' ' && b is not ((byte)'/' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']'
            or (byte)'(' or (byte)')' or (byte)'%' or (byte)'{' or (byte)'}');

    /// <summary>Give a too-long key of a resource category dictionary a short name no other key of it has; false
    /// when <paramref name="dict"/> is no such dictionary. The rename is recorded for the content that uses it.</summary>
    private bool RenameResourceKey(PdfDictionary dict, string key,
        Dictionary<PdfDictionary, Dictionary<string, string>> renamed)
    {
        if (OwningResources(dict) is not { } resources) return false;
        var prefix = new string(key.TakeWhile(char.IsLetter).Take(2).ToArray());
        var n = 1;
        string shortKey;
        do shortKey = prefix + "_L" + n++.ToString(System.Globalization.CultureInfo.InvariantCulture);
        while (dict.Get(shortKey) is not null);
        dict.Set(shortKey, dict.Get(key)!);
        dict.Remove(key);
        if (!renamed.TryGetValue(resources, out var names)) renamed[resources] = names = new Dictionary<string, string>(StringComparer.Ordinal);
        names[key] = shortKey;
        return true;
    }

    // The resource dictionaries of the document's pages and forms, each with its category dictionaries.
    private Dictionary<PdfDictionary, PdfDictionary>? _categoryOwners;

    /// <summary>The resources dictionary <paramref name="category"/> is a category dictionary of, or null.</summary>
    private PdfDictionary? OwningResources(PdfDictionary category)
    {
        if (_categoryOwners is null)
        {
            _categoryOwners = new Dictionary<PdfDictionary, PdfDictionary>(ReferenceEqualityComparer.Instance);
            foreach (var resources in ContentResources().Select(owner => owner.Resources).Distinct())
                foreach (var name in NamedResourceCategories)
                    if (_reader.ResolveDict(resources.Get(name)) is { } dict) _categoryOwners[dict] = resources;
        }
        return _categoryOwners.TryGetValue(category, out var owner) ? owner : null;
    }

    /// <summary>Every page and form of the document with the resources its content names them from.</summary>
    private List<(Page? Page, PdfStream? Form, PdfDictionary Resources)> ContentResources()
    {
        var owners = new List<(Page?, PdfStream?, PdfDictionary)>();
        var visited = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        void Forms(PdfDictionary resources)
        {
            if (_reader.ResolveDict(resources.Get("XObject")) is not { } xobjects) return;
            foreach (var key in xobjects.Keys.ToList())
            {
                if (_reader.Resolve(xobjects.Get(key)) is not PdfStream form || form.Dict.GetName("Subtype") != "Form"
                    || !visited.Add(form.Dict))
                    continue;
                var formResources = _reader.ResolveDict(form.Dict.Get("Resources")) ?? resources;
                owners.Add((null, form, formResources));
                Forms(formResources);
            }
        }
        foreach (var page in Pages)
        {
            if (ResolveInheritedResources(page.Dict) is not { } resources) continue;
            owners.Add((page, null, resources));
            Forms(resources);
        }
        return owners;
    }

    /// <summary>ISO 19005-1 6.1.12, 19005-2 6.1.13: graphics states nest at most 28 deep. A save that follows a
    /// save with nothing between them saves the same state, so a run of them is written as one save and every
    /// restore that popped one of the run but the last as a restore and a save, which leaves each restore in the
    /// state it was in and the nesting as deep as its distinct saves; run over every page and form when the
    /// nesting is past the limit. Each stream it brings within the limit is logged as a problem repaired.</summary>
    private void CollapseRepeatedSaves(PdfAConvertState pa)
    {
        var nested = NestingProblems(pa);
        if (nested.Count == 0) return;
        foreach (var (page, form, _) in ContentResources())
        {
            byte[]? data;
            try { data = page is not null ? page.GetContentStreamBytes() : _reader.DecodeStream(form!); }
            catch { continue; }
            if (data is null || CollapseRepeatedSaves(data) is not { } rewritten) continue;
            ReplaceContent(page, form, rewritten);
        }
        // What is still past the limit is logged by the check that follows, as a problem not repaired.
        foreach (var problem in nested.Skip(NestingProblems(pa).Count))
            pa.options.ConversionLog.Add(new PdfAViolation
            {
                Rule = problem.Rule,
                Clause = problem.Clause,
                Description = problem.Description,
                Convertable = true,
            });
    }

    /// <summary>The problems of graphics states nested past the limit, one a stream.</summary>
    private List<PdfAViolation> NestingProblems(PdfAConvertState pa)
    {
        var found = new List<PdfAViolation>();
        CheckImplementationLimits(found, pa.part ?? "2", repairReals: false);
        return found.Where(v => v.Description.StartsWith("Maximum number of q/Q", StringComparison.Ordinal)).ToList();
    }

    /// <summary>The content with each run of saves written as one (see <see cref="CollapseRepeatedSaves(PdfAConvertState)"/>);
    /// null when it has no such run.</summary>
    private static byte[]? CollapseRepeatedSaves(byte[] content)
    {
        var lexer = new IO.PdfLexer(content);
        var edits = new List<(long Start, string Text)>();
        var copies = new List<int>(); // per open save: how many saves of the same state it stands for
        var afterSave = false;
        while (true)
        {
            var token = lexer.NextToken();
            if (token.Kind == IO.TokenKind.Eof) break;
            var keyword = token.Kind == IO.TokenKind.Keyword ? token.StringValue : null;
            if (keyword == "q" && content[token.Position] == (byte)'q')
            {
                if (afterSave && copies.Count > 0)
                {
                    copies[^1]++;
                    edits.Add((token.Position, ""));
                }
                else copies.Add(1);
                afterSave = true;
                continue;
            }
            afterSave = false;
            if (keyword == "BI")
            {
                SkipInlineImage(lexer, new HashSet<string>(StringComparer.Ordinal));
                continue;
            }
            if (keyword != "Q" || copies.Count == 0 || content[token.Position] != (byte)'Q') continue;
            if (copies[^1] == 1)
            {
                copies.RemoveAt(copies.Count - 1);
                continue;
            }
            copies[^1]--;
            edits.Add((token.Position, "Q q"));
        }
        if (edits.Count == 0) return null;

        var rewritten = new List<byte>(content.Length + edits.Count * 2);
        long at = 0;
        foreach (var (start, text) in edits)
        {
            for (; at < start; at++) rewritten.Add(content[at]);
            rewritten.AddRange(Encoding.ASCII.GetBytes(text));
            at = start + 1;
        }
        for (; at < content.Length; at++) rewritten.Add(content[at]);
        return rewritten.ToArray();
    }

    /// <summary>Rename the resources each content stream names under its renamed keys.</summary>
    private void RenameInContent(Dictionary<PdfDictionary, Dictionary<string, string>> renamed)
    {
        foreach (var (page, form, resources) in ContentResources())
        {
            if (!renamed.TryGetValue(resources, out var names)) continue;
            byte[]? data;
            try { data = page is not null ? page.GetContentStreamBytes() : _reader.DecodeStream(form!); }
            catch { continue; }
            if (data is null || RenameNames(data, names) is not { } rewritten) continue;
            ReplaceContent(page, form, rewritten);
        }
    }

    /// <summary>The content with each name of <paramref name="names"/> replaced where it stands as a whole name
    /// token; null when none occurs.</summary>
    private static byte[]? RenameNames(byte[] content, Dictionary<string, string> names)
    {
        var text = Compat.Latin1.GetString(content);
        var changed = false;
        foreach (var (from, to) in names)
        {
            var token = new Regex("/" + Regex.Escape(from) + @"(?=[\s/<>\[\]()%{}]|$)",
                RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));
            var next = token.Replace(text, "/" + to);
            changed |= !ReferenceEquals(next, text) && next != text;
            text = next;
        }
        return changed ? Compat.Latin1.GetBytes(text) : null;
    }
}

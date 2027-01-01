using System.Text;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;
using Aspose.Pdf.Optimization;

namespace Aspose.Pdf;

public sealed partial class Document
{
    /// <summary>The implementation limits of every part and, in parts 2 and 3, the overprint mode and the metadata of
    /// objects: logged, and put right where <paramref name="repair"/>.</summary>
    private void ApplyContentRules(string part, List<PdfAViolation> log, bool repair, bool cutStrings)
    {
        ApplyObjectLimits(part, log, repair, cutStrings);
        ApplyContentIntegerLimits(part, log, repair);
        if (part == "1") return;
        ApplyOverprintModeRule(log, repair);
        ApplyObjectMetadataRules(log, repair);
    }

    /// <summary>ISO 19005-1 6.1.12, 19005-2/-3 6.1.13: an integer operand of a content stream lies within ±2^31
    /// too. One past the range takes the nearest value within it - so far off the page the shape it bounds is the
    /// same - and is logged, one problem a stream.</summary>
    private void ApplyContentIntegerLimits(string part, List<PdfAViolation> log, bool repair)
    {
        foreach (var (page, form, _) in ContentResources())
        {
            byte[]? data;
            try { data = page is not null ? page.GetContentStreamBytes() : _reader.DecodeStream(form!); }
            catch { continue; /* undecodable content: no limits verdict for this stream */ }
            if (data is null || WithIntegersInRange(data) is not { } rewritten) continue;
            log.Add(new PdfAViolation
            {
                Rule = "ImplementationLimits",
                Clause = LimitsClause(part),
                Description = IntegerOutOfRange,
                PageNumber = page?.Number ?? 0,
            });
            if (repair) ReplaceContent(page, form, rewritten);
        }
    }

    /// <summary>The content of a page or a form is <paramref name="content"/> from now on, unfiltered.</summary>
    private static void ReplaceContent(Page? page, PdfStream? form, byte[] content)
    {
        if (page is not null)
        {
            page.SetContentStream(content);
            return;
        }
        form!.Dict.Remove("Filter");
        form.Dict.Remove("DecodeParms");
        form.Dict.Set("Length", new PdfInteger(content.Length));
        form.ReplaceData(content);
    }

    /// <summary>The content with every integer past the range written as the nearest within it; null when it has
    /// none.</summary>
    private static byte[]? WithIntegersInRange(byte[] content)
    {
        if (!HasLongDigitRun(content)) return null;
        var lexer = new PdfLexer(content);
        using var rewritten = new MemoryStream();
        var copied = 0;
        while (true)
        {
            var token = lexer.NextToken();
            if (token.Kind == TokenKind.Eof) break;
            if (token is { Kind: TokenKind.Keyword, StringValue: "BI" })
            {
                SkipInlineImage(lexer, new HashSet<string>(StringComparer.Ordinal));
                continue;
            }
            if (token.Kind is not (TokenKind.Integer or TokenKind.Real)) continue;
            var start = (int)token.Position;
            var end = start;
            while (end < content.Length && content[end] is >= (byte)'0' and <= (byte)'9' or (byte)'-' or (byte)'+' or (byte)'.') end++;
            var written = Encoding.ASCII.GetString(content, start, end - start);
            if (written.Contains('.') || !double.TryParse(written, System.Globalization.NumberStyles.AllowLeadingSign,
                    System.Globalization.CultureInfo.InvariantCulture, out var value)
                || value is <= MaxPdfAInteger and >= MinPdfAInteger) continue;
            rewritten.Write(content, copied, start - copied);
            var limit = Encoding.ASCII.GetBytes((value > 0 ? MaxPdfAInteger : MinPdfAInteger)
                .ToString(System.Globalization.CultureInfo.InvariantCulture));
            rewritten.Write(limit, 0, limit.Length);
            copied = end;
        }
        if (copied == 0) return null;
        rewritten.Write(content, copied, content.Length - copied);
        return rewritten.ToArray();
    }

    private static bool HasLongDigitRun(byte[] bytes)
    {
        var run = 0;
        foreach (var b in bytes)
        {
            run = b is >= (byte)'0' and <= (byte)'9' ? run + 1 : 0;
            if (run >= IntegerDigitsToCheck) return true;
        }
        return false;
    }

    /// <summary>ISO 19005-2/-3 6.6.2.3.1 holds for every metadata stream of the file, not the document's alone: a
    /// font program's or an image's packet whose list property states plain text, or whose title names no language,
    /// is written with the containers its schema defines.</summary>
    private void ApplyObjectMetadataRules(List<PdfAViolation> log, bool repair)
    {
        if (!HasObjectMetadata(FileBytes)) return;
        var own = _reader.ResolveStream(_reader.Catalog.Get("Metadata"));
        foreach (var entry in _reader.XRefTable.Entries.Values.OrderBy(e => e.ObjectNumber).ToList())
        {
            // A stream is never inside an object stream.
            if (!entry.InUse || entry.ObjectNumber == 0 || entry.IsCompressed) continue;
            try
            {
                if (_reader.Resolve(new PdfIndirectRef(entry.ObjectNumber, entry.Generation)) is not PdfStream packet
                    || packet.Dict.GetName("Type") != "Metadata" || ReferenceEquals(packet, own)
                    || entry.ObjectNumber == _replacedMetadataObjNum
                    || XmpPropertyTypes.WithContainers(_reader.DecodeStream(packet)) is not { } typed) continue;
                log.Add(new PdfAViolation
                {
                    Rule = "ObjectMetadata",
                    Clause = "6.6.2.3.1",
                    Description = "A property of an object's XMP metadata does not have the value type its schema defines",
                    ObjectId = entry.ObjectNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
                });
                if (!repair) continue;
                packet.Dict.Remove("Filter");
                packet.Dict.Remove("DecodeParms");
                packet.Dict.Set("Length", new PdfInteger(typed.Length));
                packet.ReplaceData(typed);
            }
            catch { /* an unreadable object states no metadata */ }
        }
    }

    private static readonly byte[] MetadataName = Encoding.ASCII.GetBytes("/Metadata");

    /// <summary>Whether the file names metadata more often than a document's own packet does: the entry in the
    /// catalog and the type of the stream.</summary>
    private static bool HasObjectMetadata(byte[] bytes)
    {
        const int ownUses = 2;
        var uses = 0;
        for (var at = 0; (at = NextMetadataName(bytes, at)) >= 0; at += MetadataName.Length)
            if (++uses > ownUses) return true;
        // In a compressed file the entries that name the streams are out of sight; the streams are not.
        return uses > 1;
    }

    private static int NextMetadataName(byte[] bytes, int from)
    {
        for (var i = from; i <= bytes.Length - MetadataName.Length; i++)
        {
            i = Array.IndexOf(bytes, (byte)'/', i);
            if (i < 0 || i > bytes.Length - MetadataName.Length) return -1;
            var n = 1;
            while (n < MetadataName.Length && bytes[i + n] == MetadataName[n]) n++;
            if (n == MetadataName.Length) return i;
        }
        return -1;
    }
}

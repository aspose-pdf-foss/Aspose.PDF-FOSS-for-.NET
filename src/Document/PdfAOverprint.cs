using Aspose.Pdf.Core;
using Aspose.Pdf.IO;
using Aspose.Pdf.Optimization;

namespace Aspose.Pdf;

public sealed partial class Document
{
    /// <summary>What decides an overprint of the graphics state: the mode, the two switches, whether each colour
    /// is in an ICC-based CMYK space, and the parameter dictionary that set the mode.</summary>
    private struct OverprintState
    {
        public bool Fill, Stroke, NonZeroMode, FillIsIccCmyk, StrokeIsIccCmyk;
        public PdfDictionary? ModeSetBy;
    }

    /// <summary>ISO 19005-2/-3 6.2.4.2: the overprint mode is not 1 where a paint overprints in an ICC-based CMYK
    /// space. The mode concerns DeviceCMYK alone, so taking it back to 0 leaves that paint as it was. Each graphics
    /// state parameter dictionary at fault is logged once.</summary>
    private void ApplyOverprintModeRule(List<PdfAViolation> log, bool repair)
    {
        var contents = ContentResources();
        if (!contents.Any(content => SetsNonZeroMode(content.Resources))) return;

        var atFault = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        foreach (var (page, _, resources) in contents)
        {
            if (page is null) continue;
            try
            {
                if (page.GetContentStreamBytes() is { } data) FindOverprintModes(data, resources, default, atFault, 0);
            }
            catch { /* unparsable content: no verdict for this page */ }
        }
        foreach (var parameters in atFault)
        {
            log.Add(new PdfAViolation
            {
                Rule = "OverprintMode",
                Clause = "6.2.4.2",
                Description = "Overprint mode is 1 where an ICCBased CMYK colour space is used with overprinting",
            });
            if (repair) parameters.Set("OPM", new PdfInteger(0));
        }
    }

    private bool SetsNonZeroMode(PdfDictionary resources) =>
        _reader.ResolveDict(resources.Get("ExtGState")) is { } states
        && states.Keys.Any(key => _reader.ResolveDict(states.Get(key))?.GetInt("OPM") == 1);

    /// <summary>Walk a content stream and the forms it draws with the overprint side of the graphics state, noting
    /// the dictionary that set the mode of every paint at fault.</summary>
    private void FindOverprintModes(byte[] content, PdfDictionary resources, OverprintState state,
        HashSet<PdfDictionary> atFault, int depth)
    {
        var lexer = new PdfLexer(content);
        var saved = new Stack<OverprintState>();
        string? name = null;
        while (true)
        {
            var token = lexer.NextToken();
            if (token.Kind == TokenKind.Eof) return;
            if (token.Kind == TokenKind.Name) name = token.StringValue;
            if (token.Kind != TokenKind.Keyword) continue;
            switch (token.StringValue)
            {
                case "q": saved.Push(state); break;
                case "Q": if (saved.Count > 0) state = saved.Pop(); break;
                case "BI": SkipInlineImage(lexer, new HashSet<string>(StringComparer.Ordinal)); break;
                case "gs" when name is not null: SetOverprint(ref state, ResourceOf(resources, "ExtGState", name)); break;
                case "cs": state.FillIsIccCmyk = IsIccCmyk(ResourceOf(resources, "ColorSpace", name)); break;
                case "CS": state.StrokeIsIccCmyk = IsIccCmyk(ResourceOf(resources, "ColorSpace", name)); break;
                case "k": state.FillIsIccCmyk = IsIccCmyk(ResourceOf(resources, "ColorSpace", "DefaultCMYK")); break;
                case "K": state.StrokeIsIccCmyk = IsIccCmyk(ResourceOf(resources, "ColorSpace", "DefaultCMYK")); break;
                case "g" or "rg": state.FillIsIccCmyk = false; break;
                case "G" or "RG": state.StrokeIsIccCmyk = false; break;
                case "f" or "F" or "f*" or "Tj" or "TJ" or "'" or "\"": Note(fills: true, strokes: false); break;
                case "S" or "s": Note(fills: false, strokes: true); break;
                case "B" or "B*" or "b" or "b*": Note(fills: true, strokes: true); break;
                case "Do" when depth < MaxFormDepth && _reader.Resolve(ResourceOf(resources, "XObject", name)) is PdfStream form
                               && form.Dict.GetName("Subtype") == "Form":
                    FindOverprintModes(_reader.DecodeStream(form), _reader.ResolveDict(form.Dict.Get("Resources")) ?? resources,
                        state, atFault, depth + 1);
                    break;
            }
        }

        void Note(bool fills, bool strokes)
        {
            if (state is { NonZeroMode: true, ModeSetBy: { } parameters }
                && (fills && state.Fill && state.FillIsIccCmyk || strokes && state.Stroke && state.StrokeIsIccCmyk))
                atFault.Add(parameters);
        }
    }

    private void SetOverprint(ref OverprintState state, PdfObject? resource)
    {
        if (_reader.ResolveDict(resource) is not { } parameters) return;
        // /OP sets both switches unless /op states the fill's own.
        if (parameters.ContainsKey("OP")) state.Stroke = state.Fill = parameters.GetBool("OP");
        if (parameters.ContainsKey("op")) state.Fill = parameters.GetBool("op");
        if (!parameters.ContainsKey("OPM")) return;
        state.NonZeroMode = parameters.GetInt("OPM") == 1;
        state.ModeSetBy = parameters;
    }

    private PdfObject? ResourceOf(PdfDictionary resources, string category, string? name) =>
        name is null ? null : _reader.ResolveDict(resources.Get(category))?.Get(name);

    private bool IsIccCmyk(PdfObject? space) =>
        _reader.Resolve(space) is PdfArray { Count: > 1 } array && _reader.Resolve(array[0]) is PdfName { Value: "ICCBased" }
        && _reader.ResolveStream(array[1])?.Dict.GetInt("N") == CmykComponents;
}

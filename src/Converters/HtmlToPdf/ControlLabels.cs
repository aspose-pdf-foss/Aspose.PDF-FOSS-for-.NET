using System.Text;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    internal sealed partial class Block
    {
        /// <summary>The text of the label that names the control by its id: the field's alternate name, which
        /// assistive technology reads for it.</summary>
        public string? InputLabel;
    }

    /// <summary>The text of each label element that names a control by its <c>for</c> attribute, by the id it
    /// names: its words with the white space collapsed and a closing colon left off. The first label of an id
    /// names it.</summary>
    private static Dictionary<string, string> ControlLabels(List<Token> tokens)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        string? target = null;
        var text = new StringBuilder();
        foreach (var tok in tokens)
        {
            if (tok.Kind == TokenKind.Tag && string.Equals(tok.Tag, "label", StringComparison.OrdinalIgnoreCase))
            {
                if (!tok.IsClose)
                {
                    target = tok.Attributes is { } attrs && attrs.TryGetValue("for", out var id) && id.Trim().Length > 0
                        ? id.Trim()
                        : null;
                    text.Clear();
                    continue;
                }
                var label = CollapseWs(text.ToString()).Trim().TrimEnd(':').TrimEnd();
                if (target is not null && label.Length > 0 && !labels.ContainsKey(target)) labels[target] = label;
                target = null;
            }
            else if (target is not null && tok.Kind == TokenKind.Text)
                text.Append(tok.Value);
        }
        return labels;
    }

    /// <summary>The text of the label that names the control of <paramref name="attrs"/>, or null.</summary>
    private static string? ControlLabel(ParseBlocksState pb, Dictionary<string, string>? attrs) =>
        attrs is not null && attrs.TryGetValue("id", out var id) && pb.labels.TryGetValue(id.Trim(), out var label)
            ? label
            : null;

    /// <summary>A select of a flow that sets no control line or box: a combo box of its entries in the line a
    /// text input takes, showing the chosen entry or the first.</summary>
    private static Block SelectFieldBlock(ParseBlocksState pb, string chosen)
    {
        var entries = new List<string>(pb.selectOptions);
        var block = BuildInputBlock(null, pb.styleStack.Peek(), sheet: pb.css, tag: "select");
        block.IsSelectBox = true;
        block.SelectOptions = entries;
        block.InputValue = pb.selectHasChosen || entries.Count == 0 ? chosen : entries[0];
        block.InputName = string.IsNullOrEmpty(pb.selectName) ? null : pb.selectName;
        block.InputLabel = pb.selectLabel;
        double widest = 0;
        foreach (var entry in entries) widest = Math.Max(widest, MeasureStd14("Helvetica", entry, ClSelectFontPt));
        block.InputWidth = pb.selectWidthPx > 0 ? pb.selectWidthPx * PxPt : widest + SelectChromePt;
        return block;
    }
}

using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Forms;

/// <summary>
/// The appearance a page renderer paints for a form field widget when the file does not carry a usable
/// one: a widget with no appearance stream at all, or, in a form that sets NeedAppearances, one whose
/// stream is stale - an empty or zero-sized box the filling tool never refreshed. An appearance that
/// shows something is honoured even under NeedAppearances: every file the generator writes sets the
/// flag and carries a correct appearance, and that appearance is what the page shows. One appearance that
/// shows something is still not the one to paint: in an XFA form, a stream that shows the field's raw value
/// where the form's template formats it for display - an amount filled in as 750 that the form shows as
/// 750.00 - was drawn by a filling tool that did not read the template, and is laid out again from the
/// formatted value. The value is laid out on a copy of the widget, so the document keeps its dictionaries
/// as they were and a later save writes nothing the render made up.
/// </summary>
internal static class WidgetRenderAppearance
{
    /// <summary>What a page's widgets are drawn by, read once per page: whether the form asks viewers to build
    /// the appearances of its fields, and the display formats of its XFA template, if it has one with any.</summary>
    internal sealed class FormFacts
    {
        internal FormFacts(PdfReader reader)
        {
            NeedsAppearances = FormNeedsAppearances(reader);
            Formats = XfaDisplayFormats.Of(reader);
        }

        internal bool NeedsAppearances { get; }

        internal XfaDisplayFormats? Formats { get; }
    }

    /// <summary>True when the form asks viewers to build the appearances of its fields.</summary>
    internal static bool FormNeedsAppearances(PdfReader reader)
    {
        var acroForm = reader.ResolveDict(reader.Catalog.Get("AcroForm"));
        return acroForm is not null && reader.Resolve(acroForm.Get("NeedAppearances")) is PdfBoolean { Value: true };
    }

    /// <summary>A transient appearance of the widget's value, or null when the file's own appearance is
    /// the one to paint. Only a text or choice field with a value is laid out: check boxes and radio
    /// buttons draw the state their authored appearances define.</summary>
    internal static PdfStream? Build(PdfDictionary widget, PdfReader reader, FormFacts form)
    {
        var ap = reader.ResolveDict(widget.Get("AP"));
        var normal = ap is null ? null : reader.Resolve(ap.Get("N"));
        if (normal is PdfDictionary) return null;
        // The file's appearance stands unless it shows the raw value of a field the form formats.
        if (normal is PdfStream stream && (!form.NeedsAppearances || !IsStale(stream, reader)))
            return FormattedByTheForm(widget, reader, form, stream);
        var copy = CopyWithoutAppearance(widget);
        var field = Field.Create(copy, reader);
        if (field is not (TextBoxField or ChoiceField) || string.IsNullOrEmpty(field.Value)) return null;
        return Generated(field, copy, reader);
    }

    /// <summary>The appearance of a text widget laid out from the value as the form shows it, when the form's
    /// template formats that value and the widget's stored appearance shows it raw; null otherwise - the stored
    /// appearance is then the one to use. A flatten bakes this appearance as a page render paints it.</summary>
    internal static PdfStream? FormattedByTheForm(PdfDictionary widget, PdfReader reader, FormFacts form)
    {
        var ap = reader.ResolveDict(widget.Get("AP"));
        return ap is not null && reader.Resolve(ap.Get("N")) is PdfStream stored
            ? FormattedByTheForm(widget, reader, form, stored)
            : null;
    }

    private static PdfStream? FormattedByTheForm(PdfDictionary widget, PdfReader reader, FormFacts form, PdfStream stored)
    {
        if (form.Formats is null) return null;
        var copy = CopyWithoutAppearance(widget);
        if (Field.Create(copy, reader) is not TextBoxField field || string.IsNullOrEmpty(field.Value)) return null;
        if (form.Formats.Shown(field.FullName ?? string.Empty, field.Value) is not { } shown
            || !ShowsOnly(stored, field.Value, reader))
            return null;
        var unicode = System.Text.Encoding.BigEndianUnicode;
        copy.Set("V", new PdfString(unicode.GetPreamble().Concat(unicode.GetBytes(shown)).ToArray()));
        var formatted = Field.Create(copy, reader);
        // Painted, never saved: the cells of a comb stay visible under the formatted value.
        if (formatted is TextBoxField text) text.KeepsCombDividers = true;
        return Generated(formatted, copy, reader);
    }

    private static PdfDictionary CopyWithoutAppearance(PdfDictionary widget)
    {
        var copy = new PdfDictionary();
        foreach (var key in widget.Keys)
        {
            if (key != "AP") copy.Set(key, widget.Get(key)!);
        }
        return copy;
    }

    private static PdfStream? Generated(Field field, PdfDictionary copy, PdfReader reader)
    {
        field.GenerateAppearance();
        var built = reader.ResolveDict(copy.Get("AP"));
        return built is null ? null : reader.ResolveStream(built.Get("N"));
    }

    /// <summary>True when the literal strings the appearance shows, read together without their gaps, are
    /// exactly <paramref name="value"/>: the stream was drawn from the raw value. A stream that shows anything
    /// else - the formatted value, or glyph codes of a font of its own - is left to speak for itself.</summary>
    private static bool ShowsOnly(PdfStream form, string value, PdfReader reader)
    {
        var content = reader.DecodeStream(form);
        var shown = new System.Text.StringBuilder();
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] == (byte)'<' && i + 1 < content.Length && Uri.IsHexDigit((char)content[i + 1])) return false;
            if (content[i] != (byte)'(') continue;
            var depth = 1;
            for (i++; i < content.Length && depth > 0; i++)
            {
                var c = (char)content[i];
                if (c == '\\' && i + 1 < content.Length) { shown.Append((char)content[++i]); continue; }
                if (c == '(') depth++;
                else if (c == ')' && --depth == 0) break;
                shown.Append(c);
            }
        }
        static string Squeezed(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        return shown.Length > 0 && Squeezed(shown.ToString()) == Squeezed(value);
    }

    /// <summary>True when the appearance cannot show a value: its box has no area, or its content shows
    /// no string at all (a filling tool wrote an empty box and left the value to the viewer).</summary>
    private static bool IsStale(PdfStream form, PdfReader reader)
    {
        if (reader.Resolve(form.Dict.Get("BBox")) is PdfArray bbox && bbox.Count >= 4)
        {
            var box = Rectangle.FromPdfArray(bbox, reader);
            if (box.Width <= 0 || box.Height <= 0) return true;
        }
        return !ShowsAString(reader.DecodeStream(form));
    }

    /// <summary>True when the content holds a literal string with a visible character or a hex string with
    /// a digit: the operand of a text-showing operator. A dictionary's double angle bracket is not a string.</summary>
    private static bool ShowsAString(byte[] content)
    {
        for (var i = 0; i + 1 < content.Length; i++)
        {
            if (content[i] == (byte)'(' && content[i + 1] != (byte)')' && !char.IsWhiteSpace((char)content[i + 1]))
                return true;
            if (content[i] == (byte)'<' && Uri.IsHexDigit((char)content[i + 1]))
                return true;
        }
        return false;
    }
}

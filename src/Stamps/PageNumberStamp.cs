using Aspose.Pdf.Content;
using Aspose.Pdf.Text;

namespace Aspose.Pdf;

/// <summary>
/// A stamp that adds page numbers to PDF pages.
/// Use the Format string with {0} for page number and {1} for total pages.
/// </summary>
public sealed class PageNumberStamp : Stamp
{
    /// <summary>Creates a page-number stamp with the default format "Page {0} of {1}", starting at 1, in 10-point Helvetica.</summary>
    public PageNumberStamp() { }

    /// <summary>Page number format. Default: "Page {0} of {1}".</summary>
    public string Format { get; set; } = "Page {0} of {1}";

    /// <summary>Starting page number. Default: 1.</summary>
    public int StartingNumber { get; set; } = 1;

    /// <summary>Font name.</summary>
    public string FontName { get; set; } = "Helvetica";

    /// <summary>Font size in points.</summary>
    public double FontSize { get; set; } = 10;

    /// <summary>Text state for the page number; setting <c>TextState.FontSize</c>
    /// updates the stamp's <see cref="FontSize"/> on the next stamp emission.</summary>
    public TextState TextState { get; } = new();

    /// <summary>Text color as RGB (0-1 range).</summary>
    public (double R, double G, double B) Color { get; set; } = (0, 0, 0);

    internal override byte[] BuildContentStream(Page page) => BuildContentStream(page, "F1");

    internal override byte[] BuildContentStream(Page page, string fontResourceName)
    {
        // One stamp is added to many pages: it numbers the page it lands on, counted from
        // StartingNumber, out of the pages its document has at that moment.
        var current = StartingNumber + page.Number - 1;
        var total = page.OwnerDocument?.Pages.Count ?? page.Number;
        var text = FormatNumber(current, total);
        // Text the single-byte writer below cannot spell, in a face opened with its program.
        if (TextState?.Font is { SourceFontData.TtfData.Length: > 0 } && text.Any(ch => ch > LastSingleByteCode))
            return AsTextStamp(text).BuildContentStream(page);
        var size = EffectiveFontSize;
        // The stamp's own TextState names the face it must be drawn in (with its
        // bold/italic flags), so the page-registered Helvetica the caller passed in
        // only applies when the stamp asked for nothing else.
        var face = EffectiveFontName;
        var resName = face is null ? fontResourceName
            : Aspose.Pdf.Table.RegisterFont(page, face);
        var (x, y) = ComputePosition(page, text, size, face);

        var color = TextState?.ForegroundColor is { } fg && !fg.IsEmpty
            ? (fg.R / 255.0, fg.G / 255.0, fg.B / 255.0)
            : Color;

        var builder = new ContentStreamBuilder();
        builder.SaveState();
        // Placed in the page as shown: a turned page's frame is the stamp's one matrix.
        if (page.ShownToMediaMatrix() is { } frame)
            builder.SetMatrix(frame.A, frame.B, frame.C, frame.D, frame.E, frame.F);
        builder
            .BeginText()
            .SetFillColor(color.Item1, color.Item2, color.Item3)
            .SetFont(resName, size)
            .MoveTextPosition(x, y)
            .ShowText(text)
            .EndText()
            .RestoreState();

        return builder.Build();
    }

    /// <summary>The last character code a single-byte encoding reaches.</summary>
    private const char LastSingleByteCode = (char)0xFF;

    /// <summary>The number drawn as a text stamp: the route for text beyond a single-byte
    /// encoding in a face opened with its program (a file, a stream), which the text stamp
    /// embeds and writes any script in, where the writer below knows the Standard-14 faces
    /// and their single-byte encoding only. The stamp's placement, colour and style go with it.</summary>
    private TextStamp AsTextStamp(string text)
    {
        var stamp = new TextStamp(text)
        {
            HorizontalAlignment = HorizontalAlignment, VerticalAlignment = VerticalAlignment,
            LeftMargin = LeftMargin, RightMargin = RightMargin, TopMargin = TopMargin, BottomMargin = BottomMargin,
            XIndent = XIndent, YIndent = YIndent, IsBackground = IsBackground, Opacity = Opacity,
            Rotate = Rotate, RotateAngle = RotateAngle,
        };
        stamp.TextState.Font = TextState.Font;
        stamp.TextState.FontSize = (float)EffectiveFontSize;
        stamp.TextState.FontStyle = TextState.FontStyle;
        stamp.TextState.ForegroundColor = TextState.ForegroundColor is { } fg && !fg.IsEmpty
            ? fg : Aspose.Pdf.Color.FromRgb(Color.R, Color.G, Color.B);
        return stamp;
    }

    /// <summary>The stamp's rendered text. <c>#</c> is the page-number placeholder
    /// ("Page # of 3"); the positional <c>{0}</c>/<c>{1}</c> form is also honoured.</summary>
    private string FormatNumber(int current, int total)
    {
        var fmt = Format ?? string.Empty;
        var text = fmt.Contains('{')
            ? string.Format(fmt, current, total)
            : fmt;
        return text.Replace("#", current.ToString(
            System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Size from the stamp's TextState when it was set, else <see cref="FontSize"/>.</summary>
    private double EffectiveFontSize =>
        TextState is { FontSize: > 0 } ts ? ts.FontSize : FontSize;

    /// <summary>The Standard-14 base font the stamp's TextState asks for, with its
    /// bold/italic flags folded into the styled name; null when the stamp named no
    /// face of its own (the caller's page font stands).</summary>
    private string? EffectiveFontName
    {
        get
        {
            var name = TextState?.Font?.FontName ?? TextState?.FontName ?? FontName;
            var bold = TextState?.IsBold ?? false;
            var italic = TextState?.IsItalic ?? false;
            if (string.IsNullOrEmpty(name)) return bold || italic
                ? FontRepository.StandardStyledName("Helvetica", bold, italic) : null;
            return FontRepository.StandardStyledName(name, bold, italic);
        }
    }

    /// <summary>
    /// Apply this stamp to all pages in the document.
    /// </summary>
    public void ApplyToAll(Document document)
    {
        for (var i = 1; i <= document.PageCount; i++)
        {
            document.Pages[i].AddStamp(this);
        }
    }

    private (double x, double y) ComputePosition(Page page, string text, double size, string? face)
    {
        var pageWidth = page.Width;
        var pageHeight = page.Height;
        // Centre on the real advance of the face the stamp draws in; the old
        // half-em-per-character estimate drifted the further the text ran.
        var textWidth = MeasureText(text, size, face);

        var x = HorizontalAlignment switch
        {
            HorizontalAlignment.Center => LeftMargin + (pageWidth - LeftMargin - RightMargin - textWidth) / 2,
            HorizontalAlignment.Right => pageWidth - RightMargin - textWidth - XIndent,
            _ => LeftMargin + XIndent,
        };

        // The stamp's own margins position it inside the page edge: a footer number
        // with BottomMargin=10 sits 10pt above the bottom, a header one TopMargin
        // below the top.
        var y = VerticalAlignment switch
        {
            VerticalAlignment.Top => pageHeight - TopMargin - size - YIndent,
            VerticalAlignment.Center => (pageHeight - size) / 2,
            _ => BottomMargin + YIndent,
        };

        return (x, y);
    }

    private static double MeasureText(string text, double size, string? face)
    {
        var name = string.IsNullOrEmpty(face) ? "Helvetica" : face;
        double w = 0;
        foreach (var ch in text)
        {
            var cw = Standard14Fonts.GetWidth(name, ch);
            if (cw <= 0) cw = Standard14Fonts.GetDefaultWidth(name);
            w += cw;
        }
        return w * size / 1000.0;
    }
}

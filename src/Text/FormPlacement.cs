using Aspose.Pdf.Core;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Text;

/// <summary>Where a form drawn by a content stream stands on the page.</summary>
internal static class FormPlacement
{
    /// <summary>The numbers of a matrix.</summary>
    private const int MatrixEntries = 6;

    /// <summary>The matrix a form's content is drawn under: the form's own /Matrix, then the one the stream that
    /// draws it had reached. A text of the form is found at its place on the page only under the two together.</summary>
    internal static (double A, double B, double C, double D, double Tx, double Ty) Under(PdfStream form, PdfReader reader,
        double a, double b, double c, double d, double tx, double ty)
    {
        if (reader.ResolveArray(form.Dict.Get("Matrix")) is not { Count: >= MatrixEntries } own) return (a, b, c, d, tx, ty);
        var m = own.Take(MatrixEntries).Select(v => Number(reader.Resolve(v))).ToArray();
        return (m[0] * a + m[1] * c, m[0] * b + m[1] * d,
            m[2] * a + m[3] * c, m[2] * b + m[3] * d,
            m[4] * a + m[5] * c + tx, m[4] * b + m[5] * d + ty);
    }

    private static double Number(PdfObject? value) => value switch
    {
        PdfInteger i => i.Value,
        PdfReal r => r.Value,
        _ => 0,
    };
}

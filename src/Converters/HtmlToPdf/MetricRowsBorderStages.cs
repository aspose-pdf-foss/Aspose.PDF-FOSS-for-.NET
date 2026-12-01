using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>The cell's own declared borders draw over the row band, side by side.</summary>
    private static void RenderMetricCellBorders(MetricRowsState mr, int c, double boxW)
    {
        if (c < mr.r.Count && (mr.r[c].BorderLeftW > 0 || mr.r[c].BorderRightW > 0
            || mr.r[c].BorderBottomW > 0 || mr.r[c].BorderTopW > 0))
        {
            var bc2 = mr.r[c];
            // (a side the collapsed grid already rules in its own width and colour is that rule: not drawn again)
            bool Ruled(double w, Color col) => mr.mps.collapsedGrid && Math.Abs(w - GridRulePt) < 0.01
                && col.R == mr.mps.collapsedCol.R && col.G == mr.mps.collapsedCol.G && col.B == mr.mps.collapsedCol.B;
            var (leftW, rightW, topW) = (Ruled(bc2.BorderLeftW, bc2.BorderLeftCol) ? 0 : bc2.BorderLeftW,
                Ruled(bc2.BorderRightW, bc2.BorderRightCol) ? 0 : bc2.BorderRightW, Ruled(bc2.BorderTopW, bc2.BorderTopCol) ? 0 : bc2.BorderTopW);
            var bottomW = Ruled(bc2.BorderBottomW, bc2.BorderBottomCol) && !bc2.BorderBottomDouble ? 0 : bc2.BorderBottomW;
            if (leftW + rightW + topW + bottomW <= 0) return;
            var rowTopY = mr.cursor.y - mr.s;
            var rowBotY = mr.cursor.y - mr.s - mr.rowBoxH;
            // (a row-spanning cell's box is the band its rows make: its sides run down it, its bottom rule closes it)
            if (mr.stdSerif && bc2.RowSpan > 1 && bc2.SpanBandPt > 0) rowBotY = Math.Min(rowBotY, rowTopY - bc2.SpanBandPt - 2 * mr.p);
            var bsb = new StringBuilder("q 0 0 0 RG ");
            void SideLine(double w2, double sx0, double sy0, double sx1, double sy1, bool dash, Color col)
                => bsb.Append(Compat.Format(mr.invc,
                    $"{col.R / 255.0:0.###} {col.G / 255.0:0.###} {col.B / 255.0:0.###} RG " +
                    $"{w2:0.##} w {(dash ? "[2.25 2.25] 0 d " : "")}" +
                    $"{sx0:F2} {sy0:F2} m {sx1:F2} {sy1:F2} l S "));
            if (leftW > 0)
                SideLine(bc2.BorderLeftW, mr.colX, rowTopY, mr.colX, rowBotY, false, bc2.BorderLeftCol);
            if (rightW > 0)
                SideLine(bc2.BorderRightW, mr.colX + boxW, rowTopY, mr.colX + boxW, rowBotY, false, bc2.BorderRightCol);
            if (bottomW > 0 && bc2.BorderBottomDouble)
            {
                // a `double` rule: the pair of thin lines the sum rows
                // close with, spanning the declared width
                SideLine(0.7, mr.colX, rowBotY + bc2.BorderBottomW - 0.35,
                    mr.colX + boxW, rowBotY + bc2.BorderBottomW - 0.35, false, bc2.BorderBottomCol);
                SideLine(0.7, mr.colX, rowBotY + 0.35, mr.colX + boxW, rowBotY + 0.35, false, bc2.BorderBottomCol);
            }
            else if (bottomW > 0)
                SideLine(bc2.BorderBottomW, mr.colX, rowBotY, mr.colX + boxW, rowBotY, false, bc2.BorderBottomCol);
            if (topW > 0)
                SideLine(bc2.BorderTopW, mr.colX, rowTopY, mr.colX + boxW, rowTopY,
                    bc2.BorderTopDashed, bc2.BorderTopCol);
            bsb.Append("Q\n");
            mr.cursor.page.AddContentStream(Encoding.ASCII.GetBytes(bsb.ToString()));
        }
    }
}

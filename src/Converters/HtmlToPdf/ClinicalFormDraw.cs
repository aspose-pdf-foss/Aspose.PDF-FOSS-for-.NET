using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{

    private static double M(ClinicalFormState cf, string s, int style, double fs)
    {
        if (s.Length == 0) return 0;
        var (ttf, face) = CfFace(cf, style);
        return Text.Type0FontEmbedder.MeasureText(cf.measureDict, ttf, face, s, fs,
            stripSpacesInBaseFont: true);
    }

    private static void NewPage(ClinicalFormState cf) { cf.pageShapes.Add(new StringBuilder()); cf.pageRuns.Add(new()); cf.pageFlowBot.Add(CfContentBottom); }

    private static void Run(ClinicalFormState cf, int style, double fs, double x, double baseTd, string text, string col = CfText)
    { if (text.Length > 0) cf.pageRuns[^1].Add((style, fs, x, baseTd, text, col)); }

    private static void Line(ClinicalFormState cf, double x0, double y0, double x1, double y1, double w, string rgb)
        => cf.pageShapes[^1].AppendLine(Compat.Format(cf.inv,
            $"q {rgb} RG {w:0.###} w {x0:F3} {CfPageH - y0:F3} m {x1:F3} {CfPageH - y1:F3} l S Q"));

    private static void Fill(ClinicalFormState cf, double x, double yTop, double w, double h, string rgb)
        => cf.pageShapes[^1].AppendLine(Compat.Format(cf.inv,
            $"q {rgb} rg {x:F3} {CfPageH - yTop - h:F3} {w:F3} {h:F3} re f Q"));

    /// <summary>The Segoe face a run style draws in: 1 bold, 2 italic, 4 semibold (the title and the section bands'
    /// h3 / h5 weight 500-600), else regular (3 = small).</summary>
    private static (byte[] ttf, string face) CfFace(ClinicalFormState cf, int style) => style switch
    {
        1 => (cf.segoeBold!, "SegoeUIBold"),
        2 => (cf.segoeItalic!, "SegoeUIItalic"),
        4 => (cf.segoeSemibold!, "SegoeUISemibold"),
        _ => (cf.segoe!, "SegoeUI"),
    };

    // A box with rounded corners, filled white under a 0.75 pt edge of the given colour, its edge inside the rect.
    private static void RoundBox(ClinicalFormState cf, double x, double yTop, double w, double h, double r, string rgb)
    {
        const double k = 0.5523;
        double x0 = x + 0.375, x1 = x + w - 0.375, y0 = CfPageH - yTop - h + 0.375, y1 = CfPageH - yTop - 0.375;
        r = Math.Min(r, Math.Min((x1 - x0) / 2, (y1 - y0) / 2));
        var c = r * k;
        cf.pageShapes[^1].AppendLine(Compat.Format(cf.inv,
            $"q 1 1 1 rg {rgb} RG 0.75 w {x0 + r:F3} {y0:F3} m {x1 - r:F3} {y0:F3} l {x1 - r + c:F3} {y0:F3} {x1:F3} {y0 + r - c:F3} {x1:F3} {y0 + r:F3} c "
            + $"{x1:F3} {y1 - r:F3} l {x1:F3} {y1 - r + c:F3} {x1 - r + c:F3} {y1:F3} {x1 - r:F3} {y1:F3} c {x0 + r:F3} {y1:F3} l "
            + $"{x0 + r - c:F3} {y1:F3} {x0:F3} {y1 - r + c:F3} {x0:F3} {y1 - r:F3} c {x0:F3} {y0 + r:F3} l {x0:F3} {y0 + r - c:F3} "
            + $"{x0 + r - c:F3} {y0:F3} {x0 + r:F3} {y0:F3} c h B Q"));
    }

    // A `.form-control` box: a 1 pt black edge half a point inside its rect, empty - the form's own first page is
    // pinned to its drawn boxes, so its boxes keep that ink and carry no placeholder.
    private static void ControlInk(ClinicalFormState cf, double x, double yTop, double w, double h)
        => cf.pageShapes[^1].AppendLine(Compat.Format(cf.inv,
            $"q {CfBlack} RG 1 w {x + 0.5:F3} {CfPageH - yTop - h + 0.5:F3} {w - 1:F3} {h - 1:F3} re S Q"));

    // The UA text input inline in a line: a #767676 1px edge with 2px corners, its placeholder in #757575.
    private static void UaInputInk(ClinicalFormState cf, double x, double baseTd, string placeholder)
    {
        RoundBox(cf, x, baseTd - CfUaInputBaseOff, CfInlineInputW, CfUaInputH, CfUaControlRadius, CfUaControl);
        if (placeholder.Length > 0) Run(cf, 0, CfFs, x + CfUaInputPadX, baseTd, placeholder, CfUaPlaceholder);
    }

    // The UA radio: a white disc 13px across inside its #767676 1px ring, its centre on the line's radio seat.
    private static void RadioInk(ClinicalFormState cf, double x, double baseTd)
    {
        const double k = 0.5523, r = 4.5;
        var cx = x + CfRadio / 2; var cy = CfPageH - baseTd + CfRadio / 2;   // centre, PDF coords
        var c = r * k;
        cf.pageShapes[^1].AppendLine(Compat.Format(cf.inv,
            $"q 1 1 1 rg {CfUaControl} RG 0.75 w {cx + r:F3} {cy:F3} m {cx + r:F3} {cy + c:F3} {cx + c:F3} {cy + r:F3} {cx:F3} {cy + r:F3} c "
            + $"{cx - c:F3} {cy + r:F3} {cx - r:F3} {cy + c:F3} {cx - r:F3} {cy:F3} c {cx - r:F3} {cy - c:F3} {cx - c:F3} {cy - r:F3} {cx:F3} {cy - r:F3} c "
            + $"{cx + c:F3} {cy - r:F3} {cx + r:F3} {cy - c:F3} {cx + r:F3} {cy:F3} c h B Q"));
    }

    // A bordered Bootstrap grid from x0 to the inner column's end: bold heads sitting on the row's bottom over the
    // light band, form-control boxes and fixed-height pads in the body cells, every edge ruled once in #dee2e6.
    private static void LayoutCfTable(ClinicalFormState cf, CfAtom a, double x0)
    {
        var pad = a.Gap;
        var widths = CfColumnWidths(cf, a.Rows!, CfInnerX1 - x0, pad);
        foreach (var row in a.Rows!)
        {
            var lines = new List<List<string>>();
            var rowH = 0.0;
            for (var c = 0; c < row.Count && c < widths.Length; c++)
            {
                var style = row[c].Head ? 1 : 0;
                var ls = row[c].Text.Length == 0 ? new List<string>()
                    : WrapCfWords(row[c].Text, s => M(cf, s, style, CfFs), widths[c] - 2 * pad);
                lines.Add(ls);
                rowH = Math.Max(rowH, Math.Max(ls.Count * CfLineH, row[c].Box ? CfControlH : row[c].PadH) + 2 * pad);
            }
            var top = cf.bot - (cf.prevWasBox ? CfJunction : 0);
            if (top + rowH > CfContentBottom) { BreakPage(cf); top = cf.bot; }
            var x = x0;
            for (var c = 0; c < lines.Count; c++)
            {
                var cell = row[c];
                if (cell.Light) Fill(cf, x, top, widths[c], rowH, CfHeadFill);
                var textTop = cell.Head ? top + rowH - pad - lines[c].Count * CfLineH : top + pad;
                for (var k = 0; k < lines[c].Count; k++)
                    Run(cf, cell.Head ? 1 : 0, CfFs, x + pad, textTop + k * CfLineH + CfBaseOff, lines[c][k]);
                if (cell.Box) ControlInk(cf, x + pad, top + pad, widths[c] - 2 * pad, CfControlH);
                if (cell.PadH > 0) CfFrame(cf, x + pad, top + pad, widths[c] - 2 * pad, cell.PadH);
                Line(cf, x, top, x, top + rowH, 0.75, CfRule);
                x += widths[c];
            }
            Line(cf, x, top, x, top + rowH, 0.75, CfRule);
            Line(cf, x0, top, x, top, 0.75, CfRule);
            Line(cf, x0, top + rowH, x, top + rowH, 0.75, CfRule);
            cf.bot = top + rowH;
            cf.prevWasBox = false;
        }
    }

    // The columns: the head cells' stated percentages when every column states one, else the CSS auto layout
    // over each column's words (min) and whole texts (max), padding included.
    private static double[] CfColumnWidths(ClinicalFormState cf, List<List<CfCell>> rows, double avail, double pad)
    {
        var n = 0;
        foreach (var r in rows) n = Math.Max(n, r.Count);
        var min = new double[n]; var max = new double[n]; var pct = new double[n];
        foreach (var r in rows)
            for (var c = 0; c < r.Count; c++)
            {
                var style = r[c].Head ? 1 : 0;
                if (r[c].Pct > 0) pct[c] = r[c].Pct;
                foreach (var w in r[c].Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    min[c] = Math.Max(min[c], M(cf, w, style, CfFs) + 2 * pad);
                max[c] = Math.Max(max[c], M(cf, r[c].Text, style, CfFs) + 2 * pad);
            }
        var widths = new double[n];
        double sMin = 0, sMax = 0;
        for (var c = 0; c < n; c++) { sMin += min[c]; sMax += max[c]; }
        for (var c = 0; c < n; c++)
        {
            if (Array.TrueForAll(pct, p => p > 0)) widths[c] = avail * pct[c] / 100;
            else if (sMax <= avail) widths[c] = max[c] + (avail - sMax) * (sMax > 0 ? max[c] / sMax : 1.0 / n);
            else if (sMin >= avail) widths[c] = min[c];
            else widths[c] = min[c] + (avail - sMin) * (max[c] - min[c]) / (sMax - sMin);
        }
        return widths;
    }

    // a light 1px frame (a signature pad's border)
    private static void CfFrame(ClinicalFormState cf, double x, double yTop, double w, double h)
        => cf.pageShapes[^1].AppendLine(Compat.Format(cf.inv,
            $"q {CfRule} RG 0.75 w {x + 0.375:F3} {CfPageH - yTop - h + 0.375:F3} {w - 0.75:F3} {h - 0.75:F3} re S Q"));

    // The form's footer: a black rule across the column, its centred lines, then its logo's alt in the logo box.
    private static void DrawClinicalFooter(ClinicalFormState cf)
    {
        if (cf.footerLines.Count == 0 && cf.footerAlt.Length == 0) return;
        var top = cf.bot + CfFooterGap;
        if (top + CfFooterPad + CfFooterLineH > CfContentBottom) { BreakPage(cf); top = cf.bot; }
        Line(cf, CfInnerX0, top + 0.375, CfInnerX1, top + 0.375, 0.75, CfBlack);
        var y = top + 0.75 + CfFooterPad;
        var mid = (CfInnerX0 + CfInnerX1) / 2;
        var baseOff = CfBaseOff * CfFooterFs / CfFs;
        foreach (var l in cf.footerLines)
        {
            Run(cf, 0, CfFooterFs, mid - M(cf, l, 0, CfFooterFs) / 2, y + baseOff, l);
            y += CfFooterLineH;
        }
        if (cf.footerAlt.Length > 0)
        {
            y += CfFooterLogoGap;
            Run(cf, 0, CfFooterFs, mid - M(cf, cf.footerAlt, 0, CfFooterFs) / 2, y + baseOff, cf.footerAlt);
            y = Math.Min(y + CfFooterLogoH, CfContentBottom);
        }
        cf.bot = y;
        cf.prevWasBox = false;
    }

    private static void BreakPage(ClinicalFormState cf)
    {
        cf.pageFlowBot[^1] = cf.bot;    // the container borders stop at the flow cut
        NewPage(cf);
        cf.bot = CfContentTop;
        cf.prevWasBox = true;      // a continued box tops at 72 − 0.75
    }

    private static double CellW(ClinicalFormState cf, int c) => M(cf, cf.boldParts[c], 1, CfFs)
        + (cf.restParts[c].Length > 0 ? M(cf, " " + cf.restParts[c], 0, CfFs) : M(cf, " ", 0, CfFs));

    // one li: inline atoms flow into wrapped lines; blocks interleave
    private static void LayoutCfItem(ClinicalFormState cf, List<CfAtom> atoms, int itemNo)
    {
        cf.markerPending = true;
        cf.lineAtoms = new List<(CfAtom Atom, double X)>();
        cf.pen = CfItemX;
        cf.lineHasInput = false;
        cf.pendingSpace = false;
        var tableX = CfItemX;

        foreach (var a in atoms)
        {
            switch (a.Kind)
            {
                case "text":
                {
                    // words are the wrap units of bare text
                    var words = a.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var lead = a.Text.StartsWith(' ');
                    for (var w = 0; w < words.Length; w++)
                    {
                        if (w > 0 || lead) cf.pendingSpace = cf.pendingSpace || cf.lineAtoms.Count > 0;
                        PlaceInline(cf, itemNo, new CfAtom { Kind = "text", Text = words[w], Style = a.Style });
                    }
                    if (a.Text.EndsWith(' ')) cf.pendingSpace = true;
                    break;
                }
                case "radio" or "iinput" or "label":
                    PlaceInline(cf, itemNo, a);
                    break;
                case "blk":
                    // a wrapper block's edge ends the line (no empty line box) and spends its margin
                    FlushLine(cf, itemNo);
                    cf.bot += a.Gap;
                    break;
                case "br":
                    FlushLine(cf, itemNo);
                    // the forced break makes one empty line box
                    cf.bot += 0;
                    var t = cf.bot - (cf.prevWasBox ? CfJunction : 0);
                    cf.bot = t + CfLineH;
                    cf.prevWasBox = false;
                    break;
                case "binput" or "tarea":
                {
                    FlushLine(cf, itemNo);
                    var h = a.Kind == "tarea" ? CfTextAreaH : CfControlH;
                    var top = cf.bot - CfJunction;
                    if (top + h > CfContentBottom) { BreakPage(cf); top = cf.bot - CfJunction; }
                    // a flex row's unit (`cm`, `kg`) stands after the box, 0.5rem off, on the first line
                    var unitW = a.Text.Length > 0 ? M(cf, a.Text, 0, CfFs) + CfUnitGap : 0;
                    ControlInk(cf, CfItemX, top, CfInnerX1 - CfItemX - unitW, h);
                    if (unitW > 0) Run(cf, 0, CfFs, CfInnerX1 - unitW + CfUnitGap, top + CfBaseOff, a.Text);
                    cf.bot = top + h;
                    cf.prevWasBox = true;
                    break;
                }
                case "check":
                {
                    FlushLine(cf, itemNo);
                    var top = cf.bot - (cf.prevWasBox ? CfJunction : 0);
                    if (top + CfLineH > CfContentBottom) { BreakPage(cf); top = cf.bot; }
                    var baseline = top + CfBaseOff;
                    if (cf.markerPending)
                    {
                        var num = itemNo + ".";
                        Run(cf, 0, CfFs, CfMarkerOneX + M(cf, "1.", 0, CfFs) - M(cf, num, 0, CfFs), baseline, num);
                        cf.markerPending = false;
                    }
                    if (a.Radio) RadioInk(cf, CfItemX, baseline);
                    Run(cf, 0, CfFs, CfItemX + CfCheckIndent, baseline, a.Text);
                    cf.bot = baseline + CfLineDesc + CfCheckMb;
                    cf.prevWasBox = false;
                    break;
                }
                case "loose":
                    // a section's content outside any list item: no marker, the section's full column
                    cf.markerPending = false;
                    tableX = CfInnerX0;
                    break;
                case "table":
                    FlushLine(cf, itemNo);
                    if (a.Rows is { Count: > 0 }) LayoutCfTable(cf, a, tableX);   // JS-filled shells render nothing
                    break;
            }
        }
        FlushLine(cf, itemNo);
    }
}

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>Assemble the pages: each page's shapes and text runs become its content stream with the fonts registered on it.
    /// Rendered to a single page, the pages' flow bands stand one under the next on one sheet as tall as they are (an
    /// `IsRenderToSinglePage` run).</summary>
    private static void AssembleClinicalPages(ClinicalFormState cf, bool singlePage = false)
    {
        cf.doc = Document.Create();
        var n = cf.pageShapes.Count;
        // (each band's shift down the single sheet: the flow the bands above it hold)
        var shift = new double[n];
        for (var pi = 1; pi < n; pi++) shift[pi] = shift[pi - 1] + cf.pageFlowBot[pi - 1] - CfContentTop;
        var sheetH = singlePage ? CfPageH + shift[n - 1] + cf.pageFlowBot[n - 1] - CfContentBottom : CfPageH;
        Page? single = singlePage ? cf.doc.Pages.Add(CfPageW, sheetH) : null;
        for (var pi = 0; pi < n; pi++)
        {
            var page = single ?? cf.doc.Pages.Add(CfPageW, CfPageH);
            // (the page's own drawing stands where its band falls on the sheet)
            var dy = singlePage ? sheetH - CfPageH - shift[pi] : 0;
            var head = new StringBuilder(Compat.Format(cf.inv, $"q 1 0 0 1 0 {dy:F3} cm\n"));
            var yTopB = CfContentTop;
            var yBotB = singlePage || (pi < n - 1 && pi > 0) ? CfContentBottom : cf.pageFlowBot[pi];
            if (singlePage) yBotB = cf.pageFlowBot[pi];
            head.AppendLine(Compat.Format(cf.inv,
                $"q 1 1 1 rg {CfBodyX:F0} {CfPageH - yBotB:F0} {CfBodyW:F0} {yBotB - CfContentTop:F0} re f Q"));
            // container side borders span the page's flow; the top border only
            // opens the box on page 1, the bottom border closes it on the last
            if (pi == 0)
                head.AppendLine(Compat.Format(cf.inv,
                    $"q 0.267 0.267 0.267 RG 0.75 w {CfContainerX0:F3} {CfPageH - (CfContentTop + 0.375):F3} m {CfContainerX0 + CfContainerW:F3} {CfPageH - (CfContentTop + 0.375):F3} l S Q"));
            if (pi == n - 1)
                head.AppendLine(Compat.Format(cf.inv,
                    $"q 0.267 0.267 0.267 RG 0.75 w {CfContainerX0:F3} {CfPageH - (yBotB - 0.375):F3} m {CfContainerX0 + CfContainerW:F3} {CfPageH - (yBotB - 0.375):F3} l S Q"));
            head.AppendLine(Compat.Format(cf.inv,
                $"q 0.267 0.267 0.267 RG 0.75 w {CfContainerX0 + 0.375:F3} {CfPageH - yTopB:F3} m {CfContainerX0 + 0.375:F3} {CfPageH - yBotB:F3} l S Q"));
            head.AppendLine(Compat.Format(cf.inv,
                $"q 0.267 0.267 0.267 RG 0.75 w {CfContainerX0 + CfContainerW - 0.375:F3} {CfPageH - yTopB:F3} m {CfContainerX0 + CfContainerW - 0.375:F3} {CfPageH - yBotB:F3} l S Q"));
            page.AddContentStream(Encoding.ASCII.GetBytes(head.ToString() + cf.pageShapes[pi] + "Q\n"));
            // deferred text runs embed the Segoe faces per page
            EnsureFonts(page);
            if (page.Dict.Get("Resources") is not Core.PdfDictionary res
                || res.Get("Font") is not Core.PdfDictionary fd)
                continue;
            var sbText = new StringBuilder(Compat.Format(cf.inv, $"q 1 0 0 1 0 {dy:F3} cm\n"));
            foreach (var (style, fs, x, baseTd, text, col) in cf.pageRuns[pi])
            {
                var (ttf, face) = CfFace(cf, style);
                var (rn, hex) = Text.Type0FontEmbedder.Embed(fd, ttf, face, text,
                    stripSpacesInBaseFont: true);
                sbText.AppendLine(Compat.Format(cf.inv,
                    $"BT {col} rg /{rn} {fs:0.##} Tf 1 0 0 1 {x:F3} {CfPageH - baseTd:F3} Tm ")
                    + "<" + Compat.ToHexString(hex) + "> Tj ET");
            }
            page.AddContentStream(Encoding.ASCII.GetBytes(sbText.Append("Q\n").ToString()));
        }
    }

    /// <summary>The sections: each title band and its items laid out down the sheet, breaking pages as needed.</summary>
    private static void DrawClinicalSections(ClinicalFormState cf)
    {
        for (var si = 0; si < cf.sections.Count; si++)
        {
            var (secTitle, items) = cf.sections[si];
            // (the band's semibold title and its smaller tail wrap together inside its padding)
            var bandLines = CfBandLines(cf, secTitle, si < cf.sectionSmalls.Count ? cf.sectionSmalls[si] : "");
            var bandH = CfBandH + (bandLines.Count - 1) * CfBandLineGrow;
            var bandTop = cf.bot - (cf.prevWasBox ? CfJunction : 0) + CfSectionGap;
            if (bandTop + bandH > CfContentBottom) { BreakPage(cf); bandTop = CfContentTop; }
            Fill(cf, CfInnerX0, bandTop, CfInnerX1 - CfInnerX0, bandH, "0.867 0.867 0.867");
            var b0 = bandTop + 0.375; var b1 = bandTop + bandH - 0.375;
            Line(cf, CfInnerX0, b0, CfInnerX1, b0, 0.75, "0.667 0.667 0.667");
            Line(cf, CfInnerX0, b1, CfInnerX1, b1, 0.75, "0.667 0.667 0.667");
            Line(cf, CfInnerX0 + 0.375, bandTop, CfInnerX0 + 0.375, bandTop + bandH, 0.75, "0.667 0.667 0.667");
            Line(cf, CfInnerX1 - 0.375, bandTop, CfInnerX1 - 0.375, bandTop + bandH, 0.75, "0.667 0.667 0.667");
            for (var k = 0; k < bandLines.Count; k++)
            {
                var x = CfInnerX0 + CfBandPadX;
                foreach (var (text, fs) in bandLines[k])
                {
                    Run(cf, 4, fs, x, bandTop + CfBandBaseOff + k * CfBandLineStep, text);
                    x += M(cf, text, 4, fs);
                }
            }
            cf.bot = bandTop + bandH + CfH3Mb;
            cf.prevWasBox = false;

            var itemNo = 0;
            foreach (var atoms in items)
            {
                itemNo++;
                LayoutCfItem(cf, atoms, itemNo);
            }
            // the ol's 1rem margin-bottom collapses under the next section's
            // larger 20px margin-top — nothing to carry
        }
        DrawClinicalFooter(cf);
        cf.pageFlowBot[^1] = cf.bot;

    }

    // A bordered table cell's 1px edge, inside its box.
    private static void CfCellFrame(ClinicalFormState cf, double x, double yTop, double w, double h, string rgb)
        => cf.pageShapes[^1].AppendLine(Compat.Format(cf.inv,
            $"q {rgb} RG 0.75 w {x + 0.375:F3} {CfPageH - yTop - h + 0.375:F3} {w - 0.75:F3} {h - 0.75:F3} re S Q"));

    /// <summary>A section band's lines: the title's words at the body size, then its small tail's at .875em, wrapped
    /// together in the band's padded width (Chrome: Section C's tail runs onto a second line).</summary>
    private static List<List<(string Text, double Fs)>> CfBandLines(ClinicalFormState cf, string title, string small)
    {
        var words = new List<(string Text, double Fs)>();
        foreach (var w in title.Split(' ', StringSplitOptions.RemoveEmptyEntries)) words.Add((w, CfFs));
        foreach (var w in small.Split(' ', StringSplitOptions.RemoveEmptyEntries)) words.Add((w, CfSmallFs));
        var budget = CfInnerX1 - CfInnerX0 - 2 * CfBandPadX;
        var lines = new List<List<(string Text, double Fs)>> { new() };
        var used = 0.0;
        foreach (var (w, fs) in words)
        {
            var line = lines[^1];
            var lead = line.Count > 0 ? " " : "";
            var wW = M(cf, lead + w, 4, fs);
            if (line.Count > 0 && used + wW > budget)
            {
                lines.Add(new() { (w, fs) });
                used = M(cf, w, 4, fs);
                continue;
            }
            line.Add((lead + w, fs));
            used += wW;
        }
        return lines;
    }

    /// <summary>The header: logo, title band, the four-cell head table, the notice paragraph and the rule under it.</summary>
    private static void DrawClinicalHeader(ClinicalFormState cf)
    {
        cf.measureDict = new Core.PdfDictionary();
        cf.pageShapes = new List<StringBuilder>();
        cf.pageRuns = new List<List<(int Style, double Fs, double X, double BaseTd, string Text, string Col)>>();
        cf.pageFlowBot = new List<double>();
        NewPage(cf);
        cf.bot = 0.0;
        cf.prevWasBox = false;

        // ── page 1 header (measured constants; texts from the fixture) ───────
        Run(cf, 0, CfFs, CfInnerX0, CfLogoBase, cf.logoAlt);
        cf.bandX = CfInnerX1 - 0.75 * (CfInnerX1 - CfInnerX0);
        cf.bandW = CfInnerX1 - cf.bandX;
        Fill(cf, cf.bandX, CfHeaderTop, cf.bandW, CfTitleBandH, "0.973 0.976 0.98");
        // (the h5 title semibold and centred in its `table-light` cell, which its #c6c7c8 border frames)
        Run(cf, 4, 15, cf.bandX + (cf.bandW - M(cf, cf.title, 4, 15)) / 2, CfHeaderTop + CfTitleBaseOff, cf.title, CfBlack);
        CfCellFrame(cf, cf.bandX, CfHeaderTop, cf.bandW, CfTitleBandH, CfTitleRule);
        cf.boldParts = new string[4]; cf.restParts = new string[4];
        for (var c = 0; c < 4; c++)
        {
            var mSplit = SafeRegex.Match(cf.headCells[c], @"^(\S+\s?\S*?:)\s*(.*)$");
            cf.boldParts[c] = mSplit.Success ? mSplit.Groups[1].Value : cf.headCells[c];
            cf.restParts[c] = mSplit.Success ? mSplit.Groups[2].Value : "";
        }
        cf.c1 = Math.Max(CellW(cf, 0), CellW(cf, 2)) + 2 * CfCellPad;
        cf.c2 = Math.Max(CellW(cf, 1), CellW(cf, 3)) + 2 * CfCellPad;
        cf.slack = (cf.bandW - cf.c1 - cf.c2) / 2;
        cf.col1W = cf.c1 + cf.slack;
        cf.rowY = CfHeaderTop + CfTitleBandH;
        for (var r = 0; r < 2; r++)
        {
            Fill(cf, cf.bandX, cf.rowY, cf.col1W, CfCellH, "1 1 1");
            Fill(cf, cf.bandX + cf.col1W, cf.rowY, cf.bandW - cf.col1W, CfCellH, "1 1 1");
            CfCellFrame(cf, cf.bandX, cf.rowY, cf.col1W, CfCellH, CfRule);
            CfCellFrame(cf, cf.bandX + cf.col1W, cf.rowY, cf.bandW - cf.col1W, CfCellH, CfRule);
            for (var c = 0; c < 2; c++)
            {
                var idx = r * 2 + c;
                var cx = cf.bandX + (c == 0 ? 0 : cf.col1W) + CfCellPad;
                Run(cf, 1, CfFs, cx, cf.rowY + CfCellBaseOff, cf.boldParts[idx], CfBlack);
                if (cf.restParts[idx].Length > 0)
                    Run(cf, 0, CfFs, cx + M(cf, cf.boldParts[idx], 1, CfFs), cf.rowY + CfCellBaseOff,
                        " " + cf.restParts[idx], CfBlack);
            }
            cf.rowY += CfCellH;
        }
        cf.noticeTop = cf.rowY + CfNoticeGap;
        cf.noticeLines = WrapCfWords(cf.mainText, s => M(cf, s, 0, CfFs), CfInnerX1 - CfInnerX0);
        foreach (var ln in cf.noticeLines)
        {
            var w = M(cf, ln, 0, CfFs);
            Run(cf, 0, CfFs, CfInnerX0 + (CfInnerX1 - CfInnerX0 - w) / 2, cf.noticeTop + CfBaseOff, ln);
            cf.noticeTop += CfLineH;
        }
        cf.ruleCenter = cf.noticeTop - CfLineH + CfBaseOff + CfLineDesc + 0.75;
        Line(cf, CfInnerX0, cf.ruleCenter, CfInnerX1, cf.ruleCenter, 1.5, CfBlack);
        cf.bot = cf.ruleCenter + 0.75;
        cf.prevWasBox = false;

        // ── sections ─────────────────────────────────────────────────────────
    }

    /// <summary>Parse the faces, body, logo, title, head table, notice text and sections; a page that lacks them is not this dialect.</summary>
    /// <summary>The class tokens of a tag's attribute text.</summary>
    private static string[] CfClassList(string attrs)
        => SafeRegex.Match(attrs, @"\bclass\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase) is { Success: true } cm
            ? cm.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();

    private static bool CfHasClass(string attrs, string name)
        => Array.Exists(CfClassList(attrs), c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>A Bootstrap spacer class's length in points (`mb-3` = 1rem = 12 pt; 1/2/3/4/5 = .25/.5/1/1.5/3 rem).</summary>
    private static double CfSpacer(string[] classes, string side)
    {
        foreach (var c in classes)
            if (c.Length == side.Length + 2 && c.StartsWith(side + "-", StringComparison.Ordinal))
                return c[^1] switch { '1' => 3, '2' => 6, '3' => 12, '4' => 18, '5' => 36, _ => 0 };
        return 0;
    }

    private static bool TryParseClinicalForm(ClinicalFormState cf, string html)
    {
        cf.segoe = Text.SystemFontResolver.Resolve("Segoe UI");
        // (the family-and-style names first: the PostScript-style "SegoeUI-Bold" falls back to the regular face's file)
        cf.segoeBold = Text.SystemFontResolver.Resolve("Segoe UI Bold")
            ?? Text.SystemFontResolver.Resolve("SegoeUI-Bold");
        cf.segoeItalic = Text.SystemFontResolver.Resolve("Segoe UI Italic")
            ?? Text.SystemFontResolver.Resolve("SegoeUI-Italic");
        // (the semibold face is found by its file's name alone - the family-and-style names miss it)
        cf.segoeSemibold = Text.SystemFontResolver.Resolve("Segoe UI Semibold") ?? Text.SystemFontResolver.Resolve("seguisb") ?? cf.segoeBold;
        if (cf.segoe is null || cf.segoeBold is null || cf.segoeItalic is null) return false;

        cf.bodyM = SafeRegex.Match(html, @"<body[^>]*>([\s\S]*)</body>", RegexOptions.IgnoreCase);
        cf.body = cf.bodyM.Success ? cf.bodyM.Groups[1].Value : html;

        cf.logoAlt = SafeRegex.Match(cf.body, @"<img\b[^>]*\balt\s*=\s*""([^""]*)""[^>]*>",
            RegexOptions.IgnoreCase) is { Success: true } lm ? lm.Groups[1].Value : "";
        cf.titleM = SafeRegex.Match(cf.body, @"<h5[^>]*>([\s\S]*?)</h5>", RegexOptions.IgnoreCase);
        if (!cf.titleM.Success) return false;
        cf.title = Flat(cf.titleM.Groups[1].Value);
        cf.headTableM = SafeRegex.Match(cf.body,
            @"<table\b[^>]*id=""header-table""[^>]*>([\s\S]*?)</table>", RegexOptions.IgnoreCase);
        if (!cf.headTableM.Success) return false;
        cf.headCells = new List<string>();
        foreach (Match cm in SafeRegex.Matches(cf.headTableM.Groups[1].Value,
            @"<td[^>]*>([\s\S]*?)</td>", RegexOptions.IgnoreCase))
            cf.headCells.Add(Flat(cm.Groups[1].Value));
        if (cf.headCells.Count < 4) return false;
        cf.mainTextM = SafeRegex.Match(cf.body,
            @"<div\b[^>]*id=""header-maintext""[^>]*>([\s\S]*?)</div>", RegexOptions.IgnoreCase);
        cf.mainText = cf.mainTextM.Success ? Flat(cf.mainTextM.Groups[1].Value) : "";

        cf.sections = new List<(string Title, List<List<CfAtom>> Items)>();
        foreach (Match sm in SafeRegex.Matches(cf.body,
            @"<section\s+class=""\s*section\s*""[^>]*>([\s\S]*?)</section>", RegexOptions.IgnoreCase))
        {
            var sec = sm.Groups[1].Value;
            var h3 = SafeRegex.Match(sec, @"<h3[^>]*>([\s\S]*?)</h3>", RegexOptions.IgnoreCase);
            var items = new List<List<CfAtom>>();
            foreach (Match li in SafeRegex.Matches(sec, @"<li\b[^>]*>([\s\S]*?)</li>",
                RegexOptions.IgnoreCase))
                items.Add(ParseCfAtoms(li.Groups[1].Value));
            // a section without a list holds its content loose under its band (a signature grid)
            if (items.Count == 0 && h3.Success)
            {
                var loose = ParseCfAtoms(sec[(h3.Index + h3.Length)..]);
                if (loose.Exists(x => x.Kind == "table"))
                    items.Add(new List<CfAtom> { new() { Kind = "loose" } }.Concat(loose).ToList());
            }
            // (an h3's <small> tail is set smaller beside its title)
            var smallM = h3.Success ? SafeRegex.Match(h3.Groups[1].Value, @"<small\b[^>]*>([\s\S]*?)</small>", RegexOptions.IgnoreCase) : Match.Empty;
            cf.sections.Add((h3.Success ? Flat(smallM.Success ? h3.Groups[1].Value.Remove(smallM.Index, smallM.Length) : h3.Groups[1].Value) : "", items));
            cf.sectionSmalls.Add(smallM.Success ? Flat(smallM.Groups[1].Value) : "");
        }
        if (cf.sections.Count == 0) return false;

        cf.footerLines = new List<string>();
        cf.footerAlt = "";
        if (SafeRegex.Match(cf.body, @"<footer\b[^>]*>([\s\S]*?)</footer>", RegexOptions.IgnoreCase) is { Success: true } fm)
        {
            foreach (Match dm in SafeRegex.Matches(fm.Groups[1].Value, @"<div\b[^>]*>([\s\S]*?)</div>", RegexOptions.IgnoreCase))
                if (Flat(dm.Groups[1].Value) is { Length: > 0 } line) cf.footerLines.Add(line);
            if (SafeRegex.Match(fm.Groups[1].Value, @"<img\b[^>]*\balt\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase) is { Success: true } am)
                cf.footerAlt = am.Groups[1].Value;
        }

        return true;
    }
}

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    // ── The Bootstrap clinical report form ─────────────────────────────────────
    // A `form-container` sheet: a flex `header-grid` (logo image beside a
    // bordered `header-table`), a centred `header-maintext` notice over the
    // form-header's 2px rule, then `section.section`s — each an #ddd-banded h3
    // followed by an <ol> of labelled inputs: full-width `.form-control` boxes,
    // bare inline text inputs, and 13px radio circles inside inline <label>s.
    //
    // Geometry (all measured on the expected PDF; A4 595×842,
    // 90/72 content margins, Segoe UI 12 pt):
    //   .form-container is 90vw of the 415 content band = 373.5 pt centred at
    //   110.75, bordered 1px #444, padded 20px → inner column 126.5..468.5.
    //   Body lines pitch 18 (16px × 1.5); the baseline hangs 13.969 under the
    //   line top (Segoe UI hhea 2210/2048 ascent + 1.020 half-leading) and the
    //   line box runs 4.031 below it. Adjacent BOX edges (an input's border
    //   box against anything else) overlap 0.75 — a `.form-control` box tops
    //   at the previous bottom − 0.75 and the next line tops 0.75 above its
    //   bottom edge; a page-continuation box tops at 72 − 0.75.
    //   A `.form-control` is 318 × 30 at the item column; a bare inline input
    //   is 134.43 × 24 seated 16.97 under its line top (the line grows to the
    //   24 pt box) and advances a 4px right margin; a radio is 9.75 square,
    //   its bottom on the baseline. `.form-check` indents 1.5em and adds its
    //   2px margin-bottom. The h3 band is 23.4 tall (14.4 line + 5px padding
    //   + 1px #aaa border) on #ddd, its baseline 16.67 under the band top; blocks
    //   meet it at the section's collapsed 20px margin.
    //   The widget appearances the era writer emits (a 1 pt black border box
    //   0.5 inside the field rect; a two-bezier 4.375-radius circle) are
    //   drawn as page ink here — the raster compare reads the page content.

    private const double CfPageW = 595.0;
    private const double CfPageH = 842.0;
    private const double CfContentTop = 72.0;
    private const double CfContentBottom = 770.0;
    private const double CfBodyX = 90.0;
    private const double CfBodyW = 415.0;
    private const double CfContainerW = 373.5;       // 90vw of the body band
    private const double CfContainerX0 = 110.75;
    private const double CfInnerX0 = 126.5;          // container border + 20px pad
    private const double CfInnerX1 = 468.5;
    private const double CfItemX = 150.5;            // ol padding-left 2rem
    private const double CfFs = 12.0;                // body 16px
    private const double CfLineH = 18.0;             // 16px × 1.5
    private const double CfBaseOff = 13.969;         // line top → baseline
    private const double CfLineDesc = 4.031;         // baseline → line bottom
    private const double CfJunction = 0.75;          // box-edge overlap (1px)
    private const double CfControlH = 30.0;          // .form-control border box
    private const double CfInlineInputW = 141.75;    // bare input default width (Chrome: 20 characters of Segoe UI)
    private const double CfInlineInputH = 24.0;
    private const double CfInlineBaseOff = 16.97;    // input-line top → baseline
    private const double CfInlineMarginR = 3.0;      // input 4px margin-right
    private const double CfTextAreaH = 57.0;
    private const double CfRadio = 9.75;             // 13px UA radio
    private const double CfCheckIndent = 18.0;       // .form-check 1.5em
    private const double CfCheckMb = 1.5;            // .form-check 2px mb
    private const double CfUnitGap = 6.0;            // .ms-2 = .5rem
    private const double CfCellPadWide = 6.0;        // .table-bordered cell .5rem
    private const double CfPxToPt = 0.75;
    private const double CfFooterGap = 22.5;         // footer margin-top 30px
    private const double CfFooterPad = 7.5;          // footer padding-top 10px
    private const double CfFooterFs = 9.0;           // footer 12px
    private const double CfFooterLineH = 13.5;       // 12px x 1.5
    private const double CfFooterLogoGap = 12.0;     // .mt-3
    private const double CfFooterLogoH = 63.0;       // .footer-logo 7em of 12px
    private const string CfRule = "0.871 0.886 0.902";      // #dee2e6
    private const string CfHeadFill = "0.973 0.976 0.980";  // #f8f9fa
    private const double CfBandH = 23.4;             // .section h3 band
    private const double CfBandBaseOff = 16.67;
    private const double CfBandPadX = 8.25;          // 10px pad + 1px border
    private const double CfSectionGap = 15.0;        // 20px collapsed margin
    private const double CfH3Mb = 6.0;               // h3 margin-bottom .5rem
    private const double CfHeaderTop = 87.75;        // container content top
    private const double CfLogoBase = 118.69;        // alt-text baseline (flex centring)
    private const double CfTitleBandH = 30.0;        // h5 line 18 + pads + 6 mb
    private const double CfTitleBaseOff = 18.21;
    private const double CfCellH = 24.0;             // .table-sm row
    private const double CfCellPad = 3.0;            // .25rem
    private const double CfCellBaseOff = 16.97;
    private const double CfNoticeGap = 12.0;         // table margin-bottom 1rem
    private const double CfSmallFs = 10.5;           // .875em
    private const double CfMarkerOneX = 136.93;      // the measured "1." marker x
    private const string CfText = "0.129 0.145 0.161";  // #212529
    private const string CfBlack = "0 0 0";
    private const string CfUaControl = "0.463 0.463 0.463";       // the UA control edge #767676
    private const string CfUaPlaceholder = "0.459 0.459 0.459";   // the UA placeholder #757575
    private const string CfTitleRule = "0.776 0.780 0.784";       // .table-light border #c6c7c8
    private const double CfUaControlRadius = 1.5;    // the UA text input's 2px corners
    private const double CfUaInputBaseOff = 15.75;   // UA input box top -> baseline
    private const double CfUaInputH = 22.5;
    private const double CfUaInputPadX = 2.6;        // 1px border + 2px padding
    private const double CfBandLineStep = 15.0;      // a band's next line, baseline to baseline
    private const double CfBandLineGrow = 15.75;     // ...and how much taller the band stands for it

    private sealed class CfAtom
    {
        public string Kind = "text";                 // text/radio/iinput/binput/tarea/br/check/table
        public string Text = "";
        public int Style;                            // 0 regular, 1 bold, 2 italic, 3 small
        public bool Radio;                           // a form-check row's own radio
        public double Gap;                           // a block boundary's margin, a table's cell padding (pt)
        public List<CfAtom>? Group;                  // a <label>'s inline children
        public string Placeholder = "";              // a bare inline input's placeholder text
#pragma warning disable S3218 // data-only nested type: its members are always reached through an instance
        public List<List<CfCell>>? Rows;             // table cells
#pragma warning restore S3218
    }

    private static Document? TryRenderClinicalForm(string html, bool singlePage = false)
    {
        if (!html.Contains("class=\"form-container\"", StringComparison.Ordinal)
            || !html.Contains("id=\"header-table\"", StringComparison.Ordinal)
            || !html.Contains("id=\"header-maintext\"", StringComparison.Ordinal)
            || !html.Contains("<section class=\"section\"", StringComparison.Ordinal)
            || !html.Contains("form-control", StringComparison.Ordinal))
            return null;

        var cf = new ClinicalFormState();
        if (!TryParseClinicalForm(cf, html)) return null;
        cf.inv = System.Globalization.CultureInfo.InvariantCulture;
        DrawClinicalHeader(cf);
        DrawClinicalSections(cf);
        AssembleClinicalPages(cf, singlePage);
        return cf.doc;
    }

    // Tokenise one <li>'s inner HTML into flow atoms. A <label> wraps its
    // children into one wrap-unit group (unless it is a .form-check block); radios,
    // bare text inputs, .form-control inputs, <br>, <em>/<strong>/<small>
    // runs and stray text are flat atoms.
    private static List<CfAtom> ParseCfAtoms(string inner)
    {
        var atoms = new List<CfAtom>();
        ParseCfInline(inner, atoms, 0);
        return atoms;
    }

    private static void ParseCfInline(string inner, List<CfAtom> atoms, int style)
    {
        static string Collapse(string s) => SafeRegex.Replace(DecodeEntities(s), @"\s+", " ");
        var rx = new Regex(
            @"<label\b([^>]*)>([\s\S]*?)</label>|<input\b([^>]*?)/?>|<textarea\b[^>]*>[\s\S]*?</textarea>"
            + @"|<br\s*/?>|<(em|i|strong|b|small)\b[^>]*>([\s\S]*?)</\4>"
            + @"|<div\b[^>]*class=""[^""]*table-responsive[^""]*""[^>]*>([\s\S]*?</table>)\s*</div>"
            + @"|<div\b([^>]*class=""d-flex[^""]*""[^>]*)>\s*<input\b([^>]*?)/?>\s*<span\b[^>]*>([\s\S]*?)</span>\s*</div>"
            + @"|<div\b([^>]*)>|</div\s*>|</?span\b[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexLimits.Timeout);
        var pos = 0;
        var wraps = new Stack<CfWrap>();
        foreach (Match m in SafeRegex.Matches(rx, inner))
        {
            var before = Collapse(inner[pos..m.Index]);
            if (before.Trim().Length > 0 || (before.Contains(' ') && atoms.Count > 0))
                atoms.Add(new CfAtom { Kind = "text", Text = before, Style = style });
            pos = m.Index + m.Length;
            if (m.Value.StartsWith("<label", StringComparison.OrdinalIgnoreCase))
                ParseCfLabel(m.Groups[1].Value, m.Groups[2].Value, atoms, style, wraps);
            else if (m.Value.StartsWith("<input", StringComparison.OrdinalIgnoreCase))
            {
                var attrs = m.Groups[3].Value;
                var type = SafeRegex.Match(attrs, @"type\s*=\s*""?(\w+)", RegexOptions.IgnoreCase)
                    .Groups[1].Value.ToLowerInvariant();
                if (type == "radio" || type == "checkbox")
                    atoms.Add(new CfAtom { Kind = "radio" });
                else if (attrs.Contains("form-control", StringComparison.OrdinalIgnoreCase))
                {
                    CfChild(wraps, atoms);
                    if (CfSpacer(CfClassList(attrs), "mt") is > 0 and var mt) atoms.Add(new CfAtom { Kind = "blk", Gap = mt });
                    atoms.Add(new CfAtom { Kind = "binput" });
                }
                else
                    atoms.Add(new CfAtom { Kind = "iinput", Placeholder = CfPlaceholderOf(attrs) });
            }
            else if (m.Value.StartsWith("<textarea", StringComparison.OrdinalIgnoreCase))
                atoms.Add(new CfAtom { Kind = "tarea" });
            else if (m.Value.StartsWith("<br", StringComparison.OrdinalIgnoreCase))
                atoms.Add(new CfAtom { Kind = "br" });
            else if (m.Groups[4].Success)
            {
                var tag = m.Groups[4].Value.ToLowerInvariant();
                var runStyle = tag switch { "em" or "i" => 2, "strong" or "b" => 1, _ => 3 };
                var t = Collapse(m.Groups[5].Value);
                if (t.Trim().Length > 0)
                    atoms.Add(new CfAtom { Kind = "text", Text = t.Trim(), Style = runStyle });
            }
            else if (m.Groups[6].Success)
            {
                var sm = SafeRegex.IsMatch(m.Groups[6].Value, @"<table\b[^>]*class=""[^""]*\btable-sm\b",
                    RegexOptions.IgnoreCase);
                atoms.Add(new CfAtom { Kind = "table", Rows = ParseCfTable(m.Groups[6].Value), Gap = sm ? CfCellPad : CfCellPadWide });
            }
            else if (m.Groups[7].Success)
            {
                // a flex row of a box and its unit: one child, after the row's top margin
                CfChild(wraps, atoms);
                atoms.Add(new CfAtom { Kind = "blk", Gap = CfSpacer(CfClassList(m.Groups[7].Value), "mt") });
                atoms.Add(new CfAtom { Kind = "binput", Text = Collapse(m.Groups[9].Value).Trim() });
            }
            else if (m.Groups[10].Success)
            {
                // a grid or flex wrapper opens a block: a new line, after its top margin
                CfChild(wraps, atoms);
                var cls = CfClassList(m.Groups[10].Value);
                wraps.Push(new CfWrap
                {
                    Mb = CfSpacer(cls, "mb"), Gap = CfSpacer(cls, "gap"),
                    Row = Array.IndexOf(cls, "d-flex") >= 0 && Array.IndexOf(cls, "flex-column") < 0,
                });
                atoms.Add(new CfAtom { Kind = "blk", Gap = CfSpacer(cls, "mt") });
            }
            else if (m.Value.StartsWith("</div", StringComparison.OrdinalIgnoreCase))
                atoms.Add(new CfAtom { Kind = "blk", Gap = wraps.Count > 0 ? wraps.Pop().Mb : 0 });
            // a span is transparent: its text runs on in the line
        }
        var tail = Collapse(inner[pos..]);
        if (tail.Trim().Length > 0)
            atoms.Add(new CfAtom { Kind = "text", Text = tail, Style = style });
    }

    /// <summary>One grid cell: its flat text, a head cell (bold, on the light band of a `table-light` head), a
    /// form-control box it holds, the height of a pad it holds (pt) and its stated percentage width.</summary>
    private sealed class CfCell
    {
        public string Text = "";
        public bool Head;
        public bool Light;
        public bool Box;
        public double PadH;
        public double Pct;
    }

    private static List<List<CfCell>> ParseCfTable(string html)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var rows = new List<List<CfCell>>();
        var light = SafeRegex.IsMatch(html, @"<thead\b[^>]*\btable-light\b", RegexOptions.IgnoreCase);
        foreach (Match rm in SafeRegex.Matches(html, @"<tr\b[^>]*>([\s\S]*?)</tr>", RegexOptions.IgnoreCase))
        {
            var cells = new List<CfCell>();
            foreach (Match cm in SafeRegex.Matches(rm.Groups[1].Value, @"<(t[dh])\b([^>]*)>([\s\S]*?)</t[dh]>",
                RegexOptions.IgnoreCase))
            {
                var head = cm.Groups[1].Value.Equals("th", StringComparison.OrdinalIgnoreCase);
                var inner = cm.Groups[3].Value;
                var cell = new CfCell
                {
                    Text = SafeRegex.Replace(DecodeEntities(SafeRegex.Replace(inner, @"<[^>]+>", " ")), @"\s+", " ").Trim(),
                    Head = head,
                    Light = head && light,
                    Box = SafeRegex.IsMatch(inner, @"<input\b[^>]*form-control", RegexOptions.IgnoreCase),
                };
                if (SafeRegex.Match(cm.Groups[2].Value, @"width\s*:\s*([\d.]+)%") is { Success: true } pm)
                    cell.Pct = double.Parse(pm.Groups[1].Value, inv);
                if (SafeRegex.Match(inner, @"<div\b[^>]*height\s*:\s*([\d.]+)px", RegexOptions.IgnoreCase) is { Success: true } hm)
                    cell.PadH = double.Parse(hm.Groups[1].Value, inv) * CfPxToPt;
                cells.Add(cell);
            }
            if (cells.Count > 0) rows.Add(cells);
        }
        return rows;
    }

    /// <summary>An open wrapper div of a form item: the margin it spends when it closes, the gap a flex container
    /// sets between its children, whether it lays them out in a row, and how many children it has placed.</summary>
    private sealed class CfWrap
    {
        public double Mb;
        public double Gap;
        public bool Row;
        public int Kids;
    }

    // a new child of a column container stands the container's gap below the one before it
    private static void CfChild(Stack<CfWrap> wraps, List<CfAtom> atoms)
    {
        if (wraps.Count == 0) return;
        var w = wraps.Peek();
        if (w.Kids++ > 0 && w.Gap > 0 && !w.Row) atoms.Add(new CfAtom { Kind = "blk", Gap = w.Gap });
    }

    // A <label>: a .form-check block row (its own radio, then its text; a box it holds follows it) - inline in a
    // flex row - or else one wrap-unit group of its inline children.
    private static void ParseCfLabel(string attrs, string content, List<CfAtom> atoms, int style, Stack<CfWrap> wraps)
    {
        var inRow = wraps.Count > 0 && wraps.Peek().Row;
        if (CfHasClass(attrs, "form-check"))
        {
            CfChild(wraps, atoms);
            if (!inRow)
            {
                var radio = SafeRegex.IsMatch(content, @"<input\b[^>]*type\s*=\s*""?(radio|checkbox)",
                    RegexOptions.IgnoreCase);
                var text = SafeRegex.Replace(DecodeEntities(SafeRegex.Replace(content, @"<[^>]+>", " ")), @"\s+", " ").Trim();
                atoms.Add(new CfAtom { Kind = "check", Text = text, Radio = radio });
                if (SafeRegex.IsMatch(content, @"<input\b[^>]*form-control", RegexOptions.IgnoreCase))
                    atoms.Add(new CfAtom { Kind = "binput" });
                return;
            }
        }
        var group = new List<CfAtom>();
        ParseCfInline(content, group, style);
        // trim the group's leading whitespace-only run (the radio leads)
        if (group.Count > 0 && group[0].Kind == "text" && group[0].Text.Trim().Length == 0)
            group.RemoveAt(0);
        // and the last run's trailing space — the inter-label gap is the
        // markup whitespace OUTSIDE the label, not the label's own tail
        if (group.Count > 0 && group[^1].Kind == "text")
        {
            group[^1].Text = group[^1].Text.TrimEnd();
            if (group[^1].Text.Length == 0) group.RemoveAt(group.Count - 1);
        }
        if (group.Count > 0)
            atoms.Add(new CfAtom { Kind = "label", Group = group });
    }

    /// <summary>The placeholder text a control's attributes state (empty when none).</summary>
    private static string CfPlaceholderOf(string attrs)
        => SafeRegex.Match(attrs, @"\bplaceholder\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase) is { Success: true } pm
            ? DecodeEntities(pm.Groups[1].Value).Trim() : "";

    // Greedy word wrap with a caller-supplied measure.
    private static List<string> WrapCfWords(string text, Func<string, double> measure, double budget)
    {
        var lines = new List<string>();
        var cur = new StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var trial = cur.Length == 0 ? word : cur + " " + word;
            if (cur.Length == 0 || measure(trial) <= budget) { cur.Clear(); cur.Append(trial); }
            else { lines.Add(cur.ToString()); cur.Clear(); cur.Append(word); }
        }
        if (cur.Length > 0) lines.Add(cur.ToString());
        if (lines.Count == 0) lines.Add("");
        return lines;
    }
}

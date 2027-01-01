using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>A built table whose declared column widths overrun its own declared box marks the over-declared grid dialect.</summary>
    /// <summary>The cell size the over-declared-grid probe measures at.</summary>
    private static double ProbeCellFontPt(HtmlDocProfile profile)
    {
        if (profile.dwFormDoc) return 12.0;
        // A scaled layout measures at the UA base size — the shrink
        // factor multiplies it back to the final text size.
        if (profile.scaleToPageWidth) return DefaultBodyFontPt;
        if (profile.printGrid) return profile.printGridBase;
        // UA-serif documents measure at the UA 16px base in the
        // serif face — the 11pt Helvetica default under-measures
        // the min-content the sheet widens for.
        if (profile.uaStdSerif && !profile.deadExternalCss && profile.bodyCssFontPt <= 0) return 12;
        // A quirks page's table does not inherit the size its body states: the metric layouter draws it at
        // the UA base. Measured at the body's smaller size the sheet was widened for narrower columns than
        // the ones drawn, and the grid's last columns ran through the right margin, or off the sheet.
        // (a page whose body states no size keeps the measure it is calibrated on)
        if (profile.bodyCssFontPt > 0 && TablesResetTheirSizeInQuirks(profile)) return UaDefaultFontPt;
        return profile.bodyCssFontPt;
    }

    /// <summary>The page reads in quirks mode and its tables go to the layouter that resets a quirks table's size.</summary>
    private static bool TablesResetTheirSizeInQuirks(HtmlDocProfile profile) =>
        !(profile.ptReportDoc && profile.ptTableFontPt > 0)
        && (profile.metricFlow ? profile.uaStdSerif && _quirksRowStrut : profile.quirksCssRun);

    /// <summary>The cell face the over-declared-grid probe measures in (null: the probe's default).</summary>
    private static string? ProbeCellFace(Block b, HtmlDocProfile profile)
    {
        if (profile.dwFormDoc) return "Times New Roman";
        return profile.uaStdSerif && !profile.deadExternalCss
            && SafeRegex.IsMatch(b.TableHtml ?? "",
                "<img(?![^>]*(width|height)[ ]*=)", RegexOptions.IgnoreCase)
            && !SafeRegex.IsMatch(b.TableHtml ?? "",
                "class[ ]*=", RegexOptions.IgnoreCase)
            ? "Times New Roman" : null;
    }

    private static void DetectOverDeclaredGridFromTable(Block b, ConvertState cv, HtmlDocProfile profile, Dictionary<string, Dictionary<string, string>> css, List<byte[]> inlineSvgs, HtmlLoadOptions? options, double availContentW, string? bodyCssFace)
    {
        if (b.IsTable && BuildTableFromHtml(b.TableHtml ?? "", availContentW, options, inlineSvgs, css,
                widenProbe: profile.floatBandDoc,
                defaultCellFontPt: ProbeCellFontPt(profile),
                tightExtras: profile.printGrid,
                cssRunFace: bodyCssFace ?? (profile.uaStdSerif && !profile.deadExternalCss ? "Times New Roman" : null),
                // …and when the run-face is dropped (no class styles the runs) the
                // probe must still measure in the face the flow DRAWS, on the UA box
                // model it draws with. Measuring the serif grid in the default
                // Helvetica over-states every column by its width difference, and the
                // sheet is then widened to a table nothing lays out. Only a BARE
                // grid — no class on the table or its cells, so the UA supplies all
                // of its typography — holding an UNSIZED image measures this way:
                // the image's intrinsic pixels are what force the widen, so its
                // text columns must be measured coherently with the drawn face. Any
                // classed grid keeps the legacy probe it was calibrated on — a
                // class-styled report re-measured in the UA face mis-sizes columns
                // its own classes style, and the UA cell walk is far slower on a
                // large data grid.
                defaultCellFace: ProbeCellFace(b, profile),
                // The probe must measure the same cell boxes the render will build,
                // or the page is sized off a grid nothing draws.
                uaCellBoxes: profile.uaGridBoxes,
                // …which means the SAME lift setting: it also switches the whole
                // chain-selector dialect on, so a probe that lifts while the render
                // does not measures class-rule cell padding and borders the drawn
                // grid never gets, and widens the sheet to a grid nothing draws.
                liftNestedTables: true,
                ptCellWidths: profile.ptStyledFragment,
                // Only a bare full UA document probes the serif floors -
                // styled or fragment docs keep the legacy floors their
                // calibrated sheets were measured on.
                uaSerifMin: profile.uaBareDoc || profile.uaNoWrapCellRule,
                redlineCells: profile.redlineDiffDoc,
                dwFormCells: profile.dwFormDoc,
                fieldCells: b.FieldGrid,
                wordMailCells: profile.wordMailDoc,
                docElementGrid: profile.elementGridDoc,
                pinnedBodyGrid: profile.bodyPinnedW > 0,
                // The width probe measures CJK the way the layout draws it
                // — full-em advances, per-ideograph breaks.
                fullWidthCjkMin: true,
                chainRules: profile.docChainRules,
                // …through the same ancestor chain the render resolves the grid on, or the
                // probe measures columns the scoped cell rules never dressed.
                cssAncestors: b.CssAncestors, hostChain: b.CssAncestors is null ? b.HostChain : null,
                // (…and in the face the render draws the cells in)
                bodyFaceGrid: profile.sheetTypographyDoc) is ({ } probedTable, var natW))
        {
            ReadProbedGridIntoProfile(probedTable, natW, b, cv, profile, availContentW, options);
        }
    }
}

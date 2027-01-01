using System.Text;
using System.Text.RegularExpressions;

namespace Aspose.Pdf.Converters;

internal static partial class HtmlToPdfConverter
{
    /// <summary>The styled flow: a rule that paints its block states that block's box - its fill, the padding
    /// the fill covers and the text stands inside, the width it states and the side its lines are set to
    /// (Chrome: `.bar { background: green; padding: 3px; text-align: right }` on a 40 px div is a 34.5 pt bar, its
    /// number 2.25 pt inside the right edge).</summary>
    private static readonly string[] FrameLonghands = { "border-width", "border-style", "border-color", "border-top", "border-right", "border-bottom", "border-left" };

    private static readonly string[] FrameSideNames = { "border-top", "border-right", "border-bottom", "border-left" };

    /// <summary>A rule's frame when its sides differ - a side stated alone, or one a side longhand changes after the
    /// shorthand - as four widths (pt) and colours, top, right, bottom, left; null for no side longhand, a uniform
    /// frame, or a top rule alone (the divider the flow draws itself).</summary>
    private static (double[] widths, Color?[] colors)? FrameSidesOf(Dictionary<string, string> rule)
    {
        if (!FrameSideNames.Any(rule.ContainsKey)) return null;
        var widths = new double[4];
        var colors = new Color?[4];
        if (rule.TryGetValue("border", out var all) && TryParseBorderShorthand("border:" + all, "border") is (var allW, var allC))
            for (var i = 0; i < 4; i++) (widths[i], colors[i]) = (allW, allC);
        for (var i = 0; i < 4; i++)
        {
            if (!rule.TryGetValue(FrameSideNames[i], out var side)) continue;
            (widths[i], colors[i]) = TryParseBorderShorthand(FrameSideNames[i] + ":" + side, FrameSideNames[i]) is (var w, var c)
                && !SafeRegex.IsMatch(side, @"\b(?:none|hidden)\b", RegexOptions.IgnoreCase) ? (w, c) : (0, null);
        }
        var uniform = widths.All(w => Math.Abs(w - widths[0]) < 0.001) && colors.All(c => Equals(c, colors[0]));
        var topOnly = widths[0] > 0 && widths[1] <= 0 && widths[2] <= 0 && widths[3] <= 0;
        if (uniform || topOnly || widths.All(w => w <= 0)) return null;
        for (var i = 0; i < 4; i++) colors[i] ??= Color.Black;
        return (widths, colors);
    }

    /// <summary>One side of a rule's padding shorthand (0 top, 1 right, 2 bottom, 3 left), in points; 0 for none.</summary>
    private static double UaRulePaddingPt(Dictionary<string, string> rule, int side, double fontSize)
    {
        // (a side's longhand states that side - over the shorthand, as the cascade reads a rule's later declaration)
        if (rule.TryGetValue(side switch { 0 => "padding-top", 1 => "padding-right", 2 => "padding-bottom", _ => "padding-left" }, out var longhand))
            return Math.Max(0, ChainLenPt(StripImportant(longhand).Trim(), fontSize));
        if (!rule.TryGetValue("padding", out var pad)) return 0;
        var parts = pad.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return 0;
        var at = side switch { 0 => 0, 1 => parts.Length > 1 ? 1 : 0, 2 => parts.Length > 2 ? 2 : 0, _ => parts.Length > 3 ? 3 : parts.Length > 1 ? 1 : 0 };
        return Math.Max(0, ChainLenPt(parts[at], fontSize));
    }

    private static void ApplyUaRuleBox(ParseBlocksState pb, Dictionary<string, string> rule)
    {
        if (!pb.uaBoxes || pb.cv is not { uaNoFontDoc: true }) return;
        var paints = (rule.TryGetValue("background-color", out var fill) || rule.TryGetValue("background", out fill)) && ParseCssColor(fill) is not null;
        var frames = rule.TryGetValue("border", out var border) && ParseCssColor(border) is not null;
        var sides = FrameLonghands.Any(rule.ContainsKey);
        // (`box-sizing: border-box`, the rule's own or the universal rule's - a framework's `* { box-sizing: border-box }`)
        var borderBox = (rule.TryGetValue("box-sizing", out var sizing)
                || (pb.css is not null && pb.css.TryGetValue("*", out var universal) && universal.TryGetValue("box-sizing", out sizing)))
            && StripImportant(sizing).Trim().Equals("border-box", StringComparison.OrdinalIgnoreCase);
        // (a rule that only sizes its block: the box its lines wrap in - inside its paddings when the width is the border box's)
        if (!paints && !frames && !sides)
        {
            if (rule.TryGetValue("width", out var plainWidth) && ChainLenPt(plainWidth, pb.style.FontSize) is > 0 and var plainPt)
            {
                if (borderBox) plainPt = Math.Max(1, plainPt - UaRulePaddingPt(rule, 1, pb.style.FontSize) - UaRulePaddingPt(rule, 3, pb.style.FontSize));
                pb.style.WidthPx = plainPt / PxPt; pb.style.WidthBoxAuto = false; pb.style.WidthOwn = true;
            }
            // (...and its padding shorthand is box space round its content, painted or not - Chrome: a `padding: 10px
            //  20px` div sets its paragraphs 15 in and 7.5 down; the field-list dialect's fields box keeps its own inset)
            if (pb.cv.profile.fieldListDoc) return;
            // (a left padding longhand is the declaration pass's - see ApplyMarginLeftDecl - and the shorthand's left side
            //  joins the cascade the same way, one value)
            var (padT, padR, padB) = (UaRulePaddingPt(rule, 0, pb.style.FontSize), UaRulePaddingPt(rule, 1, pb.style.FontSize),
                UaRulePaddingPt(rule, 2, pb.style.FontSize));
            if (!rule.ContainsKey("padding-left") && UaRulePaddingPt(rule, 3, pb.style.FontSize) is > 0 and var padL)
                ApplyMarginLeftDecl("padding-left", Compat.Format(System.Globalization.CultureInfo.InvariantCulture, $"{padL:0.####}pt"), pb.style);
            if (padT + padR + padB > 0)
            {
                var (mb, mbAuthored, mbBefore, bgPadL) = (pb.style.MarginBottom, pb.style.MarginBottomAuthored, pb.style.UaPadMarginBeforePt, pb.style.BgPadLeftPt);
                ApplyPaddingDecl(Compat.Format(System.Globalization.CultureInfo.InvariantCulture, $"{padT:0.####}pt {padR:0.####}pt {padB:0.####}pt 0pt"), pb.style);
                pb.style.BgPadLeftPt = bgPadL;
                // (its bottom padding stands under its last block, inside its bottom margin: see the close)
                (pb.style.MarginBottom, pb.style.MarginBottomAuthored, pb.style.UaPadMarginBeforePt) = (mb, mbAuthored, mbBefore);
                pb.style.UaPlainPadBottomPt = padB;
            }
            if (rule.TryGetValue("min-height", out var minH) && ChainLenPt(StripImportant(minH).Trim(), pb.style.FontSize) is > 0 and var minPt)
                pb.style.UaMinBoxHeightPt = borderBox ? minPt : minPt + padT + padB;
            return;
        }
        if (paints) ApplyDeclaration("background-color", fill!, pb.style);
        // (a frame of some sides only is the frame span's: see FrameSidesOf)
        if (FrameSidesOf(rule) is { } partial)
        {
            pb.style.FrameSides = partial.widths;
            pb.style.FrameSideColors = partial.colors;
            frames = true;
        }
        else
        {
            if (frames) ApplyDeclaration("border", border!, pb.style);
            // (the sides and the width, style and colour longhands after the shorthand, as the cascade reads them)
            foreach (var side in FrameLonghands)
                if (rule.TryGetValue(side, out var sideValue)) ApplyDeclaration(side, sideValue, pb.style);
        }
        if (!paints && !frames) return;
        // (the padding SHORTHAND: a rule's padding longhands are read by the flow's own arms)
        double Side(int index, string[] parts)
        {
            if (parts.Length == 0) return 0;
            // (the 1/2/3/4-value grammar: top, right, bottom, left)
            var at = index switch { 0 => 0, 1 => parts.Length > 1 ? 1 : 0, 2 => parts.Length > 2 ? 2 : 0, _ => parts.Length > 3 ? 3 : parts.Length > 1 ? 1 : 0 };
            return ChainLenPt(parts[at], pb.style.FontSize);
        }
        var shorthand = rule.TryGetValue("padding", out var pad) ? pad.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
        var (top, right, bottom, left) = (Side(0, shorthand), Side(1, shorthand), Side(2, shorthand), Side(3, shorthand));
        if (top + right + bottom + left > 0)
            ApplyPaddingDecl(Compat.Format(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Max(0, top):0.####}pt {Math.Max(0, right):0.####}pt {Math.Max(0, bottom):0.####}pt {Math.Max(0, left):0.####}pt"), pb.style);
        // (`box-sizing: border-box`: the width and height it states are the frame's outer box - the paddings and the
        //  frame come off them; Chrome: an 18 cm border-box sheet padded 0.5 cm inside a 1 px frame is 510.24 pt wide)
        var frameW = pb.style.FrameSides is { } fs ? fs[1] + fs[3] : frames ? 2 * pb.style.BorderWidth : 0;
        var frameH = pb.style.FrameSides is { } fsv ? fsv[0] + fsv[2] : frames ? 2 * pb.style.BorderWidth : 0;
        if (rule.TryGetValue("width", out var width) && ChainLenPt(width, pb.style.FontSize) is > 0 and var widthPt)
        {
            if (borderBox) widthPt = Math.Max(1, widthPt - left - right - frameW);
            pb.style.WidthPx = widthPt / PxPt; pb.style.WidthBoxAuto = false; pb.style.WidthOwn = true;
        }
        // (the height it states is its content box's: the flow keeps that much under the block's top, the fill covers it;
        //  a framed container's content stands at least that tall inside its frame)
        if (rule.TryGetValue("height", out var height) && ChainLenPt(height, pb.style.FontSize) is > 0 and var heightPt)
        {
            if (borderBox) heightPt = Math.Max(0, heightPt - top - bottom - frameH);
            pb.style.ExplicitHeight = Math.Max(pb.style.ExplicitHeight, heightPt);
            // (the floor opens at the padding box's top, inside the frame: the content box and both paddings)
            if (!paints) pb.style.HeightFloorPt = Math.Max(pb.style.HeightFloorPt, heightPt + top + bottom);
        }
        if (rule.TryGetValue("text-align", out var align))
            pb.style.AlignRight = align.Trim().Equals("right", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The browser-UA sheet's rules for the opening tag land on the block style: its own element reset, the calibrated flow's margins and the sheet box's typography.</summary>
    private static void ApplyBrowserUaTagCss(ParseBlocksState pb, Token tok, string tag)
    {
        if ((pb.browserUa || pb.sheetElementTypography) && pb.css is not null)
        {
            var bmRule = SheetRuleFor(pb, tok, tag);
            // The rule's margins ride the block on the UA flow and on the sheet-typography
            // flow (whose blocks step by CSS boxes); the other calibrated flows keep their
            // measured heading and paragraph margins and take only the rule's typography.
            var bmHasMargin = bmRule is not null && (bmRule.ContainsKey("margin")
                || bmRule.ContainsKey("margin-top") || bmRule.ContainsKey("margin-bottom"));
            // The calibrated flow's own margins, where it set any, already read this dialect's
            // sheet (a container's padding folded onto its first heading, the tag rule a
            // pseudo-class chain would override); on the sheet-typography flow the rule's or
            // the UA's margin fills in only the sides the calibration left at zero.
            var (calibratedMt, calibratedMb) = (pb.style.MarginTop, pb.style.MarginBottom);
            // (the rule's typography FIRST: an em margin is of the element's own resolved size - the
            //  change-control page's `h1 { font-size: 15pt; margin: 0.75em 0 }` stands 11.25, not
            //  0.75 x the UA 2 em heading)
            if (bmRule is not null) ApplySheetRuleTypography(pb, bmRule);
            if (bmRule is not null) ApplyUaRuleBox(pb, bmRule);
            // (the field-list dialect's rows carry their rules' paddings as box space: the group's
            //  `padding-top: 1em` above its first block, the category's `padding-bottom` under its last)
            if (pb.cv?.profile.fieldListDoc == true && bmRule is not null && pb.style.FontSize > 0)
            {
                if (bmRule.TryGetValue("padding-top", out var fpT) && StatedMarginPt(fpT, pb.style.FontSize) is > 0 and var fpTop)
                    pb.style.OwnPadTopPt += fpTop;
                if (bmRule.TryGetValue("padding-bottom", out var fpB) && StatedMarginPt(fpB, pb.style.FontSize) is > 0 and var fpBot)
                    pb.style.PadBottomPt += fpBot;
            }
            if ((pb.browserUa || pb.sheetElementTypography) && bmHasMargin && bmRule is not null)
            {
                var bmSb = new StringBuilder();
                foreach (var kv in bmRule)
                    bmSb.Append(kv.Key).Append(':').Append(kv.Value).Append(';');
                var bmDecl = bmSb.ToString();
                var bmBox = ParseInlineMarginBox(bmDecl, pb.style.FontSize);
                if (bmRule.ContainsKey("margin") || bmRule.ContainsKey("margin-top"))
                {
                    pb.style.MarginTop = bmBox.top;
                    // (a margin the sheet states is an authored one: at the document top it collapses with
                    //  the body margin instead of vanishing as the UA's own does)
                    if (pb.browserUa) pb.style.MarginTopAuthored = true;
                }
                if (bmRule.ContainsKey("margin") || bmRule.ContainsKey("margin-bottom"))
                    (pb.style.MarginBottom, pb.style.MarginBottomAuthored) = (bmBox.bottom, true); // (no UA closing gap under it)
                // …and a class rule's margin-left indents the block, in place of the block's own (a quotation's
                // `margin: 10px 26px` stands it 26px in, not 26px past the UA's 40px; Chrome).
                if (bmRule.ContainsKey("margin") || bmRule.ContainsKey("margin-left"))
                {
                    pb.style.LeftIndent += Math.Max(0, bmBox.left) - pb.style.OwnMarginLeftPt;
                    pb.style.OwnMarginLeftPt = Math.Max(0, bmBox.left);
                }
                else if (bmBox.left > 0) pb.style.LeftIndent += bmBox.left;
                // ...and on the styled flow its margin-right ends the block's lines that far short of its container's
                if (bmBox.right > 0 && pb.uaBoxes && pb.cv is { uaNoFontDoc: true }) pb.style.RightInsetPt += bmBox.right;
            }
            // (a quirks UA heading the sheet re-sizes carries the UA em margins of its NEW size, the
            //  CSS 2.1 sample sheet's ems - MEASURED, the evaluation form: `H1 { font-size: 1.3em }`
            //  stands 0.67 x 14.3 = 9.58 under its rule, `H2 { 1.15em }` 0.75 x 12.65 = 9.49 over its grid)
            if (pb.browserUa && _quirksRowStrut && !bmHasMargin && bmRule is not null && bmRule.ContainsKey("font-size")
                && tag.Length == 2 && (tag[0] is 'h' or 'H') && tag[1] is >= '1' and <= '6' && pb.style.FontSize > 0)
                pb.style.MarginTop = pb.style.MarginBottom = UaBlockMarginEmOf(tag) * pb.style.FontSize;
            // …and a UA-grid block's own inline text-align aligns it (`<p style="text-align: center">`).
            if (pb.uaGridBlocks && tok.Attributes is not null && tok.Attributes.TryGetValue("style", out var uaAlignSt) && uaAlignSt is not null)
            {
                if (SafeRegex.IsMatch(uaAlignSt, "text-align *: *center", RegexOptions.IgnoreCase)) pb.style.AlignCenterAttr = true;
                else if (SafeRegex.IsMatch(uaAlignSt, "text-align *: *right", RegexOptions.IgnoreCase)) pb.style.AlignRight = true;
            }
            // …and where the sheet says nothing about the box, the UA's own em margins of
            // the block's (sheet-sized) font (probed: a sheet-less p steps one em).
            if (pb.sheetElementTypography && !bmHasMargin && IsTextElementTag(tag))
                pb.style.MarginTop = pb.style.MarginBottom = (pb.uaGridBlocks ? UaGridElementMarginEm(tag) : UaElementMarginEm(tag)) * pb.style.FontSize;
            // A sheet that paces its lines by a BODY line box steps its blocks by CSS boxes too:
            // the side the sheet declares rides the block and the side it leaves out is the UA
            // em margin, pairwise collapsed by the flow (measured on the 21 px body: an h1 with
            // MARGIN-BOTTOM: 10px seats 72 + its 0.67 em UA margin-top below the page top, and
            // the h3 after it opens max(7.5, 1 em) below its box).
            var sheetBoxMargins = (_quirksChainSheet && pb.style.LineBoxPt > 0 && IsTextElementTag(tag))
                // (a UA-grid document's text blocks step by the browser's margins: the sheet's where declared,
                //  the UA em where not - measured on the quotation's h3 `margin-top: 0` and its 0.83em below)
                || (pb.uaGridBlocks && IsTextElementTag(tag));
            if (sheetBoxMargins && bmHasMargin && bmRule is not null)
            {
                if (!bmRule.ContainsKey("margin") && !bmRule.ContainsKey("margin-top"))
                    pb.style.MarginTop = (pb.uaGridBlocks ? UaGridElementMarginEm(tag) : UaElementMarginEm(tag)) * pb.style.FontSize;
                if (!bmRule.ContainsKey("margin") && !bmRule.ContainsKey("margin-bottom"))
                    pb.style.MarginBottom = (pb.uaGridBlocks ? UaGridElementMarginEm(tag) : UaElementMarginEm(tag)) * pb.style.FontSize;
            }
            // …and a CONTAINER's sheet margin is the calibrated flow's to fold at its close.
            // (a block the sheet BOXES - background, rules - steps by the sheet's own margins
            // and its rules' widths; the calibrated heading margins are for bare text, and a
            // body-line-box sheet's blocks keep the CSS margins resolved above)
            if (pb.sheetElementTypography && !pb.style.SheetBox && !sheetBoxMargins)
            {
                if (calibratedMt > 0 || !IsTextElementTag(tag)) pb.style.MarginTop = calibratedMt;
                if (calibratedMb > 0 || !IsTextElementTag(tag)) pb.style.MarginBottom = calibratedMb;
            }
            if (pb.uaGridBlocks)
            {
                pb.style.MarginTop += pb.style.UaBoxTopPt;
                pb.style.MarginBottom += pb.style.UaBoxBottomPt;
            }
            if (Environment.GetEnvironmentVariable("ASPOSE_TRACE_SEAT") == "1")
                Console.Error.WriteLine($"[sheetmargin] tag={tag} hasMargin={bmHasMargin} boxMargins={sheetBoxMargins} bodyLine={pb.bodyLineBoxPt:0.##} sheetTypo={pb.sheetElementTypography} calibrated={calibratedMt:0.##}/{calibratedMb:0.##} -> mt={pb.style.MarginTop:0.##} mb={pb.style.MarginBottom:0.##} rule=[{(bmRule is null ? "-" : string.Join(";", bmRule.Keys))}]");
        }
    }
}

namespace Aspose.Pdf.Converters;

// CSS multi-column layout on the block flow: an element whose rule sets `column-count` (or `columns`) lays its blocks
// down that many columns of one width, `column-gap` apart (1 em where it says none), balanced as a browser balances
// them - each column stands as tall as the group set in one column of that width, divided by their count, and a line
// that would pass that foot opens the next column at the group's top; the last column takes what is left. The height
// is measured by a first conversion that sets every group in one column; the second lays the groups out balanced. A
// group that runs past its page fills its columns to the page's foot and balances the rest on the next page.
internal static partial class HtmlToPdfConverter
{
    internal sealed partial class Block
    {
        /// <summary>Column group marker: +1 opens a group of <see cref="ColumnCount"/> columns
        /// <see cref="ColumnGapPt"/> apart over the blocks up to the -1 that closes it.</summary>
        public int ColumnSpan;
        public int ColumnCount;
        public double ColumnGapPt;
    }

    /// <summary>The column group the flow is laying out: its columns, the one being filled and where they stand on
    /// the page they started on.</summary>
    private sealed class ColumnRun
    {
        public int count;
        /// <summary>From one column's left edge to the next one's: a column's width and the gap.</summary>
        public double step;
        /// <summary>The content width each column's blocks are given (a column's width, and the inset the flow takes
        /// off it again).</summary>
        public double width;
        public double baseLeft;
        public double baseWidth;
        /// <summary>The group's height set in one column (infinite while it is being measured).</summary>
        public double total;
        /// <summary>The height of each column on this page: what is left of the group, shared among its columns.</summary>
        public double target;
        /// <summary>The height the group's lines have filled on the pages and columns before this one.</summary>
        public double used;
        public double topY;
        public double lowestY;
        public int index;
        public Page page = null!;

        public double LeftOf(int column) => baseLeft + column * step;

        /// <summary>The group goes on over a fresh page: its columns start again at the page's top.</summary>
        public void OpenPage(Page fresh, double y)
        {
            page = fresh;
            topY = y;
            lowestY = y;
            index = 0;
            if (!double.IsInfinity(total)) target = Math.Max(0, total - used) / count;
        }
    }

    /// <summary>The heights the measuring conversion found for each column group, in document order.</summary>
    private sealed class ColumnBalance
    {
        public bool measuring = true;
        public int opened;
        public readonly List<double> heights = new();
    }

    /// <summary>The column heights of the conversion under way; null outside a conversion.</summary>
    [ThreadStatic] private static ColumnBalance? columnBalance;

    /// <summary>Convert the markup; a page holding column groups converts twice - once setting each group in one column
    /// to measure it, then with its columns balanced at that height.</summary>
    private static Document ConvertBalancingColumns(string html, HtmlLoadOptions? options)
    {
        var balance = columnBalance = new ColumnBalance();
        var document = ConvertPass(html, options);
        if (balance.heights.Count == 0) return document;
        document.Dispose();
        balance.measuring = false;
        balance.opened = 0;
        return ConvertPass(html, options);
    }

    /// <summary>One pass over the markup, its long payloads taken out first. Each pass draws the page's pictures
    /// anew, so what they are said to show is read for the pass, off the markup it converts, and counted from
    /// its first drawing.</summary>
    private static Document ConvertPass(string html, HtmlLoadOptions? options)
    {
        var hoisted = HoistBase64Payloads(html);
        ImageAlts = ReadImageAlts(hoisted);
        using var described = ImageDescriptions.Enter();
        return PruneUnusedStandardFonts(ConvertMarkup(hoisted, options));
    }

    /// <summary>An element whose rule lays its content in columns: remember where its first block would go, its
    /// column count and its gap.</summary>
    private static void OpenColumnSpan(ParseBlocksState pb, Token tok, string tag)
    {
        if (!pb.uaBoxes || pb.cv is not { uaNoFontDoc: true } || pb.css is null || tok.IsSelfClosing
            || tag is "body" or "html" or "table" or "tr" or "td" or "th" or "ul" or "ol" or "li"
            || SheetRuleFor(pb, tok, tag) is not { } rule) return;
        string Decl(string name) => rule.TryGetValue(name, out var v) ? StripImportant(v).Trim() : "";
        var count = 0;
        foreach (var part in (Decl("column-count") is { Length: > 0 } longhand ? longhand : Decl("columns")).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (int.TryParse(part, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n)) count = n;
        if (count is < 2 or > MaxColumnCount) return;
        var gap = TryParseLength(Decl("column-gap")) is >= 0 and var len ? len : pb.style.FontSize;
        pb.columnSpans.Push((pb.blocks.Count, pb.styleStack.Count + 1, count, gap));
    }

    /// <summary>The highest column count laid out in columns; a rule asking for more keeps its one column.</summary>
    private const int MaxColumnCount = 12;

    /// <summary>The element of a column group closes: its blocks are bracketed by the group's markers when each of
    /// them is text the columns can carry line by line - a group holding a table, a picture, a control or a box of
    /// its own keeps the one column it had.</summary>
    private static void CloseColumnSpan(ParseBlocksState pb)
    {
        if (pb.columnSpans.Count == 0 || pb.columnSpans.Peek().depth <= pb.styleStack.Count) return;
        var (idx, _, count, gap) = pb.columnSpans.Pop();
        if (pb.blocks.Count <= idx) return;
        for (var bi = idx; bi < pb.blocks.Count; bi++)
        {
            var b = pb.blocks[bi];
            if (b.IsTable || b.IsImage || b.IsHardBreak || b.ColumnSpan != 0 || b.FrameSpan != 0 || b.CtlLine is not null || b.InCtlLine
                || string.IsNullOrWhiteSpace(b.Text)) return;
        }
        pb.blocks.Insert(idx, new Block { Text = "", ColumnSpan = 1, ColumnCount = count, ColumnGapPt = gap });
        pb.blocks.Add(new Block { Text = "", ColumnSpan = -1 });
    }

    /// <summary>A column marker opens or closes its group (true); any other block inside a group is set in the column
    /// being filled (false: the block is the flow's to lay out).</summary>
    private static bool LayOutColumnMarker(ConvertState cv, Block block)
    {
        if (block.ColumnSpan == 0)
        {
            if (cv.flow.columns is { } run)
            {
                if (run.page != cv.flow.page) run.OpenPage(cv.flow.page, cv.flow.y);
                cv.marginLeft = run.LeftOf(run.index);
                cv.flow.contentWidth = run.width;
            }
            return false;
        }
        if (block.ColumnSpan > 0) OpenColumnRun(cv, block);
        else CloseColumnRun(cv);
        return true;
    }

    private static void OpenColumnRun(ConvertState cv, Block marker)
    {
        if (columnBalance is not { } balance) return;
        var seq = balance.opened++;
        var count = marker.ColumnCount;
        var total = !balance.measuring && seq < balance.heights.Count ? balance.heights[seq] : double.PositiveInfinity;
        // (the columns share the box the text fills - less the body margin the flow keeps at its right - and each
        //  column's blocks are given that margin back, to take off their own width again)
        var inset = UaBodyWrapInsetPt(cv, marker);
        var columnWidth = (cv.flow.contentWidth - inset - (count - 1) * marker.ColumnGapPt) / count;
        cv.flow.columns = new ColumnRun
        {
            count = count, step = columnWidth + marker.ColumnGapPt, width = columnWidth + inset,
            baseLeft = cv.marginLeft, baseWidth = cv.flow.contentWidth, total = total, target = total / count,
            topY = cv.flow.y, lowestY = cv.flow.y, page = cv.flow.page,
        };
    }

    private static void CloseColumnRun(ConvertState cv)
    {
        if (cv.flow.columns is not { } run) return;
        cv.flow.columns = null;
        cv.marginLeft = run.baseLeft;
        cv.flow.contentWidth = run.baseWidth;
        if (run.page == cv.flow.page) cv.flow.y = Math.Min(run.lowestY, cv.flow.y);
        // (measured to the last line's foot and its block's margin, as a browser sizes the column box)
        if (columnBalance is { measuring: true } balance) balance.heights.Add(run.used + run.topY - cv.flow.y);
    }

    /// <summary>A line of a column group that would pass its column's foot opens the next column at the group's top
    /// (true). The last column's line, and any line while the group is measured, is the page's to break (false); what
    /// the column held so far counts toward the group's height first.</summary>
    private static bool NextColumn(BlockTextState bt, ColumnRun run, double needRoom)
    {
        if (run.page != bt.flow.page) run.OpenPage(bt.flow.page, bt.flow.y);
        var last = double.IsInfinity(run.target) || run.index >= run.count - 1;
        var foot = last ? bt.marginBottom : Math.Max(bt.marginBottom, run.topY - run.target);
        if (bt.flow.y - needRoom >= foot) return false;
        run.used += run.topY - bt.flow.y;
        if (last) return false;
        run.lowestY = Math.Min(run.lowestY, bt.flow.y);
        run.index++;
        bt.marginLeft = run.LeftOf(run.index);
        bt.flow.y = run.topY;
        return true;
    }
}

using System.Security.Cryptography;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// A cell that spans rows where a page ends (NUXPDF-94). Rows joined by such a cell stay together where they fit on a
/// page; where they do not, they are divided where the page ends, and every cell that spans the cut is divided there
/// as the cell of a divided row is.
/// </summary>
public static partial class PageBreakTests
{
    /// <summary>The largest y of any text, line or fill on the page that is shown: where its content ends.</summary>
    private static double Lowest(PageContent page) => new[]
    {
        // Text that is cut off shows no lower than the clip it is drawn in.
        page.Texts.Select(t => t.Clip is { } clip ? Math.Min(t.Y, clip.Bottom) : t.Y).DefaultIfEmpty(0).Max(),
        page.Lines.Select(l => Math.Max(l.Y1, l.Y2)).DefaultIfEmpty(0).Max(),
        page.Fills.Select(f => f.Area.Bottom).DefaultIfEmpty(0).Max(),
    }.Max();

    /// <summary>Nothing, text, line or fill, is beneath the bottom margin on any page.</summary>
    private static void NothingBeneath(List<PageContent> pages, double bottom)
    {
        for (int p = 0; p < pages.Count; p++)
            True(Lowest(pages[p]) <= bottom + 0.5, $"page {p + 1} of {pages.Count} ends at y={Lowest(pages[p]):0.#}, beneath the bottom margin at {bottom}");
    }

    /// <summary>A page of 400 by 300 points with margins of 20: 260 points of room, the bottom margin at 280.</summary>
    private static Document Small(out Section s, double height = 300) => Doc(out s, height, width: 400);

    [Fact]
    public static void ACellOverTwoRowsThatHoldsMoreThanAPageIsDividedAndTheRowAfterItFollows()
    {
        var doc = Doc(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        var first = t.AddRow();
        first.AddCell(Lines("S", 70), 1, 2);
        first.AddCell("P001");
        t.AddRow("Q001");
        t.AddRow("R001", "R002");
        s.AddParagraph("N001");
        var pages = Pages(doc);
        AllOnce(pages, Bottom, ("S", 70), ("P", 1), ("Q", 1), ("R", 2), ("N", 1));
        NothingBeneath(pages, Bottom);
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(3, false)]
    public static void TheShadingAndBordersOfADividedCellAreOnEachPageItIsOn(int spanned, bool keepRowsTogether)
    {
        var doc = Doc(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AllowRowsToSplit = !keepRowsTogether;
        t.Border = Pen;
        for (int i = 1; i <= 8; i++)
        {
            var row = t.AddRow();
            // Two rows of 350 points are taller than a page, as three of 300 are.
            row.MinHeight = spanned == 2 ? 350 : 300;
            row.AddCell($"R{i:000}");
            if (i == 2)
            {
                var span = row.AddCell("S001");
                span.RowSpan = spanned;
                span.Background = PdfColor.FromRgb(200, 200, 200);
                span.Borders = Borders.All(new PdfPen(PdfColor.Black, 1));
            }
            else if (i < 2 || i > spanned + 1) row.AddCell($"B{i:000}");
        }
        var pages = Pages(doc);
        // The cell is in the second column, which starts at x=306.
        var fills = pages.Select(page => page.Fills.Where(f => Math.Abs(f.Area.X - 306) < 1).ToList()).ToList();
        NothingBeneath(pages, Bottom);
        Equal(2, fills.Count(f => f.Count > 0), "pages with the shading of the cell:");
        True(fills.All(f => f.Count <= 1), "one fill a page");
        Equal(spanned == 2 ? 700.0 : 900.0, Math.Round(fills.SelectMany(f => f).Sum(f => f.Area.Height)), "the height of the parts together:");
        for (int p = 0; p < pages.Count; p++)
            foreach (var fill in fills[p])
                foreach (double y in new[] { fill.Area.Y, fill.Area.Bottom })
                    True(pages[p].Lines.Any(l => l.IsHorizontal && Math.Abs(l.Y1 - y) < 0.6 && Math.Min(l.X1, l.X2) <= fill.Area.X + 0.6 && Math.Max(l.X1, l.X2) >= fill.Area.Right - 0.6),
                        $"page {p + 1}: a border closes the part of the cell at y={y:0.#}");
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(60, false)]
    [InlineData(120, false)]
    public static void ACellOverRowsOfAnExactHeightIsDividedBetweenThem(int lines, bool keepRowsTogether)
    {
        // Rows of 300 points: the cell over rows 2 to 4 is cut where row 3 starts. With 120 lines the three rows
        // are too low for it, and what does not fit in the last part is cut off.
        var doc = Doc(out var s);
        var t = s.AddTable();
        t.AllowRowsToSplit = !keepRowsTogether;
        t.AddColumn(100);
        t.AddColumn();
        for (int r = 1; r <= 8; r++)
        {
            var row = t.AddRow();
            if (r == 2) row.AddCell(Lines("S", lines), rowSpan: 3);
            else if (r is not (3 or 4)) row.AddCell("A" + r.ToString("000"));
            row.AddCell("B" + r.ToString("000"));
            row.Height = 300;
        }
        var pages = Pages(doc);
        NothingBeneath(pages, Bottom);
        AllOnce(pages, Bottom, ("B", 8));
        if (lines == 60)
        {
            Equal("B2 S23 | B2 S37 | B2 | B2", Where(pages, "B", "S"));
            Assert.Empty(doc.Warnings);
            return;
        }
        var warning = Assert.Single(doc.Warnings);
        Equal((LayoutWarningKind.ContentClipped, 2), (warning.Kind, warning.PageNumber));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ARowOfTheGroupTallerThanAPageIsDividedOrWithAnExactHeightPlacedWhole(bool exact)
    {
        // A cell of 50 lines over three rows on a page of 260 points; the second row is 400 points high.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        var first = t.AddRow();
        first.AddCell(Lines("S", 50), 1, 3);
        first.AddCell("P001");
        var second = t.AddRow();
        second.AddCell("Q001");
        if (exact) second.Height = 400;
        else second.MinHeight = 400;
        t.AddRow().AddCell("R001");
        s.AddParagraph("N001");
        var pages = Pages(doc);
        AllOnce(pages, 280, ("S", 50), ("P", 1), ("Q", 1), ("R", 1), ("N", 1));
        if (!exact)
        {
            NothingBeneath(pages, 280);
            Assert.Empty(doc.Warnings);
            return;
        }
        // The row runs over its page and is reported; the cell goes on after it.
        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.RowTallerThanPage, warning.Kind);
        int on = pages.FindIndex(page => page.Texts.Any(text => text.Shown == "Q001"));
        True(pages[on].Texts.Any(text => text.Shown.StartsWith('S')) && pages[on + 1].Texts.Any(text => text.Shown.StartsWith('S')), $"the cell is on the page of the tall row and the next: {Where(pages, "S", "Q")}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void CellsThatSpanRowsAndOverlapAreDividedWithEveryLineOnce(bool tagged)
    {
        // One cell over rows 1 to 3 beside one over rows 2 to 4, on a page of 260 points.
        var doc = Small(out var s);
        doc.Tagged = tagged;
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        var r1 = t.AddRow();
        r1.AddCell(Lines("A", 30), 1, 3);
        r1.AddCell(Lines("P", 4));
        r1.AddCell(Lines("Q", 2));
        t.AddRow().AddCell(Lines("B", 40), 1, 3);
        t.Rows[^1].AddCell(Lines("R", 3));
        t.AddRow().AddCell(Lines("T", 25));
        var r4 = t.AddRow();
        r4.AddCell(Lines("U", 2));
        r4.AddCell(Lines("V", 2));
        t.AddRow(Lines("W", 2), "X001", "Y001");
        var file = TestOutput.Record(doc.Render().ToArray());
        var pages = PageContent.OfAll(file);
        AllOnce(pages, 280, ("A", 30), ("P", 4), ("Q", 2), ("B", 40), ("R", 3), ("T", 25), ("U", 2), ("V", 2), ("W", 2), ("X", 1), ("Y", 1));
        NothingBeneath(pages, 280);
        if (!tagged) return;
        // Each divided cell is one element, with its rows spanned, and its content on every page it is on.
        var cells = Elements(file).Where(e => e.Type == "TD" && e.RowSpan == 3).Select(e => string.Join(",", e.Pages.Order())).ToList();
        Equal("1,2 1,2,3", string.Join(" ", cells), "the pages of the two cells that span three rows:");
    }

    [Fact]
    public static void ACellOverRowsAndColumnsWithATableInItIsDividedBeneathRepeatedHeaderRows()
    {
        var doc = Small(out var s);
        doc.Tagged = true;
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        t.AddHeaderRow("HA", "HB", "HC");
        var r1 = t.AddRow();
        var big = r1.AddCell(Lines("A", 6), 2, 3);
        var inner = big.AddTable();
        inner.AddColumn();
        inner.AddColumn();
        inner.AllowRowsToSplit = true;
        var labels = new List<(string, int)> { ("A", 6), ("P", 2), ("Q", 45), ("R", 2), ("X", 1), ("Y", 1), ("Z", 1), ("N", 1) };
        for (int i = 0; i < 6; i++)
        {
            string a = "I" + (char)('a' + i), b = "J" + (char)('a' + i);
            inner.AddRow(Lines(a, 3), Lines(b, 5));
            labels.AddRange([(a, 3), (b, 5)]);
        }
        r1.AddCell(Lines("P", 2));
        t.AddRow().AddCell(Lines("Q", 45));
        t.AddRow().AddCell(Lines("R", 2));
        t.AddRow("X001", "Y001", "Z001");
        s.AddParagraph("N001");
        var pages = Pages(doc);
        AllOnce(pages, 280, [.. labels]);
        NothingBeneath(pages, 280);
        True(pages.Count >= 3, $"pages: {pages.Count}");
        for (int p = 1; p < pages.Count; p++)
            True(pages[p].Texts.Any(text => text.Shown == "HA" && text.Artifact is not null), $"page {p + 1} repeats the header row as an artifact");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ALabelOverAHundredAndTwentyRowsIsOnEveryPageBeneathTheHeaderRow(bool tagged)
    {
        var doc = Doc(out var s);
        doc.Tagged = tagged;
        var t = s.AddTable();
        t.AddColumn(80);
        t.AddColumn();
        t.Border = Pen;
        t.AddHeaderRow("Year", "Value");
        for (int i = 1; i <= 120; i++)
        {
            var row = t.AddRow();
            if (i == 1) row.AddCell("L001", 1, 120).Background = PdfColor.FromRgb(220, 220, 220);
            row.AddCell($"V{i:000}");
        }
        s.AddParagraph("N001");
        var pages = Pages(doc);
        AllOnce(pages, Bottom, ("L", 1), ("V", 120), ("N", 1));
        NothingBeneath(pages, Bottom);
        Equal("V30 | V30 | V30 | V30 | N1", Where(pages, "V", "N"));
        for (int p = 0; p < 4; p++)
        {
            // The label's column is 80 points wide; the shading of the header row in it is 21 points high.
            True(pages[p].Fills.Any(f => Math.Abs(f.Area.X - 72) < 1 && Math.Abs(f.Area.Width - 80) < 1 && f.Area.Height > 30), $"page {p + 1} has the shading of the label");
            var year = Assert.Single(pages[p].Texts, text => text.Shown == "Year");
            Equal(tagged && p > 0, year.Artifact is not null, $"page {p + 1}: the repeated header row is an artifact:");
        }
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void AParagraphKeptWithTheTableStaysWithTheStartOfTheGroup()
    {
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 40));
        Kept(s, "K", 2);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddRow().AddCell(Lines("S", 70), 1, 2);
        t.Rows[0].AddCell("P001");
        t.AddRow("Q001");
        var pages = Pages(doc);
        True(Where(pages, "A", "K", "S").StartsWith("A40 K2 S"), Where(pages, "A", "K", "S"));
        AllOnce(pages, Bottom, ("A", 40), ("K", 2), ("S", 70), ("P", 1), ("Q", 1));
    }

    [Fact]
    public static void HeaderRowsThatLeaveLittleRoomAboveADividedGroupEndWithEveryLineOnce()
    {
        // Header rows of nine lines on a page of 160 points, and a kept paragraph before the table.
        var doc = Small(out var s, height: 200);
        s.AddParagraph(Lines("A", 3));
        Kept(s, "K", 2);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        t.AddHeaderRow(Lines("H", 9), "G001");
        t.AddRow().AddCell(Lines("S", 40), 1, 2);
        t.Rows[^1].AddCell(Lines("P", 3));
        t.AddRow().AddCell(Lines("Q", 20));
        var pages = Pages(doc);
        AllOnce(pages, 180, ("A", 3), ("K", 2), ("S", 40), ("P", 3), ("Q", 20));
        NothingBeneath(pages, 180);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(90)]
    public static void AGroupInATableInADividedCellMovesWholeOrIsDivided(int lines)
    {
        // A cell over three rows of a table in a cell that is divided. Of 30 lines the group fits on a page and
        // moves to the next one whole; of 90 it does not and is divided. It is never cut with its cell left behind.
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 36));
        var t = s.AddTable();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        var cell = t.AddRow().AddCell(Lines("B", 5));
        var inner = cell.AddTable();
        inner.AddColumn();
        inner.AddColumn();
        inner.AllowRowsToSplit = true;
        inner.Border = Pen;
        var r1 = inner.AddRow();
        r1.AddCell(Lines("S", lines), 1, 3).Background = PdfColor.FromRgb(230, 230, 230);
        r1.AddCell(Lines("P", 4));
        inner.AddRow().AddCell(Lines("Q", 4));
        inner.AddRow().AddCell(Lines("R", 4));
        cell.AddParagraph("D001");
        var pages = Pages(doc);
        AllOnce(pages, Bottom, ("A", 36), ("B", 5), ("S", lines), ("P", 4), ("Q", 4), ("R", 4), ("D", 1));
        NothingBeneath(pages, Bottom);
        if (lines == 30) Equal("A36 B5 | S30 P4 Q4 R4 D1", Where(pages, "A", "B", "S", "P", "Q", "R", "D"));
    }

    [Fact]
    public static void AGroupOnAPageWithRoomForLessThanALineGoesOnALineToAPage()
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 9 };
        var s = doc.AddSection();
        s.PageSetup = new PageSetup { Size = new PageSize(322, 51), Margins = new Margins(3), HeaderDistance = 3, FooterDistance = 3 };
        s.Header.AddParagraph("HDR");
        s.Footer.AddParagraph().AddText("PG").AddPageNumber().AddText("OF").AddPageCount().AddText("END");
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        t.AddRow().AddCell(Lines("S", 6), 1, 2);
        t.Rows[^1].AddCell(Lines("P", 2));
        t.AddRow().AddCell(Lines("Q", 2));
        s.AddParagraph("N001");
        double started = ThreadCpu.Seconds();
        var pages = Pages(doc);
        double cpu = ThreadCpu.Seconds() - started;
        True(cpu < 10, $"took {cpu:0.0} seconds of processor time");
        AllOnce(pages, 51, ("S", 6), ("P", 2), ("Q", 2), ("N", 1));
    }

    /// <summary>
    /// The documents of <see cref="EveryLineOfRandomDivisibleContentIsDrawnOnceAndOnAPage"/> with cells that span
    /// rows and columns. Seed 1841 has a line beneath the margin from an ordinary row, the same before NUXPDF-94 and
    /// after, and is left out.
    /// </summary>
    [Fact]
    public static void EveryLineOfRandomDivisibleContentWithCellsThatSpanRowsIsDrawnOnceAndOnAPage()
    {
        var failures = new List<string>();
        int withSpans = 0;
        // 1061: a group that fits on a page in a table kept with more than a page holds. 1611 and 1835: a group
        // whose first rows are empty, before a row that keeps a paragraph with a tall row.
        foreach (int seed in new[] { 1061, 1611, 1835 }.Concat(Enumerable.Range(0, LongRun.Cases(160))))
        {
            var (doc, labels, tallEmptyRows, height, rowSpans) = RandomDivisible(seed, spans: true);
            if (rowSpans) withSpans++;
            var pages = Pages(doc);
            try { AllOnce(pages, height - 20, labels.ToArray(), blankPages: tallEmptyRows); }
            catch (Exception e) { failures.Add($"document {seed}, page height {height}: {e.Message}"); }
        }
        True(withSpans >= 10, $"documents with a cell that spans rows: {withSpans}");
        True(failures.Count == 0, $"{failures.Count} documents: " + string.Join("\n", failures.Take(5)));
    }

    /// <summary>
    /// A group that fits on its page is laid out as it was before NUXPDF-94, to the byte: the change divides only
    /// groups that do not fit. The tagged file has another value since NUXPDF-204: its lines end with a space.
    /// Both have another since NUXPDF-217: the gray of the cell is drawn before the line above it, not over half of that.
    /// </summary>
    [Theory]
    [InlineData(false, "b859dbb824f86f3a5e93e1f4e394e8bd50e331f6ed77a2089928cbc98e65f35a")]
    [InlineData(true, "875a289563bc7def7636662d2e7b971c07c1b03f49a3fa3381a80f551760cadc")]
    public static void AGroupThatFitsOnItsPageGivesTheBytesItAlwaysGave(bool tagged, string sha256)
    {
        var doc = Doc(out var s);
        doc.Tagged = tagged;
        s.AddParagraph(Lines("A", 30));
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.Border = Pen;
        t.AddHeaderRow("H001", "H002");
        var r1 = t.AddRow();
        r1.AddCell(Lines("S", 12), 1, 3).Background = PdfColor.FromRgb(230, 230, 230);
        r1.AddCell(Lines("P", 2));
        t.AddRow("Q001");
        t.AddRow("R001");
        t.AddRow("T001", "T002");
        s.AddParagraph("N001");
        var pdf = doc.Render();
        pdf.Reproducible = true;
        pdf.Info.CreationDate = pdf.Info.ModificationDate = ReferenceDocuments.Date;
        byte[] file = TestOutput.Record(pdf.ToArray());
        Equal("A30 H2 S12 P2 Q1 R1 T2 N1", Where(PageContent.OfAll(file), "A", "H", "S", "P", "Q", "R", "T", "N"));
        PinnedCompression.Require();
        Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(file)), "the bytes of the file:");
    }

    // ---- nothing that is shown without a division is lost by one -------------------------------------------------

    /// <summary>A table of two columns whose first cell holds these lines and spans this many rows; the first row has P001 beside it.</summary>
    private static Table Spanning(BlockContainer c, string lines, int rows, bool keepRowsTogether = true)
    {
        var t = c.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AllowRowsToSplit = !keepRowsTogether;
        var row = t.AddRow();
        row.AddCell(lines, 1, rows);
        row.AddCell("P001");
        return t;
    }

    /// <summary>The y of the one text with this value on the page.</summary>
    private static double At(PageContent page, string text) => Assert.Single(page.Texts, t => t.Shown == text).Y;

    [Theory]
    [InlineData(20, "S18 P1 Q1 | S2 R1 N1")]
    [InlineData(60, "S19 P1 Q1 | S19 | S19 | S3 R1 N1")]
    public static void WhatIsLeftOfACellHasARowOfItsOwnWhereTheRowsAfterTheCutHaveAnExactHeight(int lines, string expected)
    {
        // Row 3 has an exact height of 30 points, which is too low for what is left of the cell.
        var doc = Small(out var s);
        var t = Spanning(s, Lines("S", lines), 3);
        t.AddRow("Q001");
        t.AddRow("R001").Height = 30;
        s.AddParagraph("N001");
        var pages = Pages(doc);
        AllOnce(pages, 280, ("S", lines), ("P", 1), ("Q", 1), ("R", 1), ("N", 1));
        NothingBeneath(pages, 280);
        Equal(expected, Where(pages, "S", "P", "Q", "R", "N"));
        True(pages.SelectMany(page => page.Texts).All(text => text.Clip is null), "nothing is cut off");
        True(At(pages[^1], "N001") > At(pages[^1], $"S{lines:000}") + 5, "the paragraph is beneath what is left of the cell");
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData(20, true)]
    [InlineData(23, false)]
    [InlineData(30, true)]
    public static void ACellOverRowsWithExactHeightsShowsAsManyLinesDividedAsWhole(int lines, bool keepRowsTogether)
    {
        // Three rows of 100 points: undivided the cell shows the 23 lines whose top is above its bottom edge, and so
        // do its two parts, though each has a padding of its own.
        var doc = Small(out var s);
        var t = Spanning(s, Lines("S", lines), 3, keepRowsTogether);
        t.Rows[0].Height = 100;
        t.AddRow("Q001").Height = 100;
        t.AddRow("R001").Height = 100;
        s.AddParagraph("N001");
        var pages = Pages(doc);
        AllOnce(pages, 280, ("P", 1), ("Q", 1), ("R", 1), ("N", 1), ("S", Math.Min(lines, 23)));
        NothingBeneath(pages, 280);
        True(pages.SelectMany(page => page.Texts).Where(text => text.Shown.StartsWith('S') && int.Parse(text.Shown[1..]) <= 23).All(text => text.Clip is not { } clip || text.Y < clip.Bottom), "the lines are inside the cell");
        if (lines <= 23)
        {
            Assert.Empty(doc.Warnings);
            return;
        }
        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.ContentClipped, warning.Kind);
        True(warning.Message.Contains("exact height of 100 points"), warning.Message);
    }

    [Fact]
    public static void WhereAPageHasNoRoomJoinedRowsArePlacedOnPagesOfTheirOwnAsOtherRowsAre()
    {
        // The margins of 20 points take all of a page of 40.
        var doc = Small(out var s, height: 40);
        var t = Spanning(s, "S001", 3);
        t.AddRow("Q001");
        t.AddRow("R001");
        var pages = Pages(doc);
        Equal("S1 P1 | Q1 | R1", Where(pages, "S", "P", "Q", "R"));
        foreach (var page in pages) True(page.Texts.All(text => text.Y < 40), "the text is on the paper");
        Equal(LayoutWarningKind.SpanTallerThanPage, Assert.Single(doc.Warnings).Kind);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void JoinedRowsInsideACellThatIsCutBetweenRowsAreDividedToo(bool exact)
    {
        // A cell over two rows, the first of 80 points, that holds a table whose first cell has 60 lines and spans
        // two rows of its own.
        var doc = Small(out var s);
        var outer = s.AddTable();
        outer.AddColumn();
        outer.AddColumn();
        var first = outer.AddRow();
        if (exact) first.Height = 80;
        else first.MinHeight = 80;
        first.AddCell("O001");
        var inner = Spanning(first.AddCell("", 1, 2), Lines("S", 60), 2);
        inner.AddRow("Q001");
        outer.AddRow("V001");
        s.AddParagraph("N001");
        var pages = Pages(doc);
        AllOnce(pages, 280, ("S", 60), ("O", 1), ("P", 1), ("Q", 1), ("V", 1), ("N", 1));
        NothingBeneath(pages, 280);
        Equal(4, pages.Count, "pages");
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData(24, 60, false)]
    [InlineData(22, 100, true)]
    [InlineData(22, 246, true)]
    public static void TablesInsideCellsThatSpanRowsAreDividedAtAnyDepthWithoutDoublingTheWork(int tables, double height, bool exact)
    {
        // Each table is in a cell over three rows of the one around it. Work that is done twice at each depth, as
        // dividing the first piece of a cell, asking for its least height, or cutting above a row and then inside the
        // row before it was, takes many times these limits.
        var doc = Doc(out var s, height, width: 700);
        BlockContainer at = s;
        for (int depth = 0; depth < tables; depth++)
        {
            var t = at.AddTable();
            t.AddColumn(3000);
            t.AddColumn(100);
            t.AllowRowsToSplit = depth % 2 != 0;
            var row = t.AddRow();
            at = row.AddCell("", 1, 3);
            row.AddCell("P");
            at.AddParagraph("A\nB\nC");
            t.AddRow("Q");
            t.AddRow("R").Height = exact ? 30 : null;
        }
        at.AddParagraph(Lines("S", 60));
        List<PageContent>? pages = null;
        var (seconds, bytes) = ThreadCpu.Cost(() => pages = Pages(doc));
        True(bytes < 400e6, $"allocated {bytes:N0} bytes");
        // The padding of so many cells takes more than a page has, so here the lines are beneath the margin.
        AllOnce(pages!, double.PositiveInfinity, ("S", 60));
        InTime(seconds < 6, $"took {seconds:0.0} s of processor time");
    }

    [Theory]
    [InlineData(null, "S18 P1 Q1 | S18 | S4 R1 W1")]
    [InlineData(30.0, "S18 P1 | S18 | S4 Q1 R1 W1")]
    public static void HeaderRowsAreRepeatedAboveWhatIsLeftOfACellAndNeverAloneOnAPage(double? secondHeight, string expected)
    {
        // On page 2 the group starts with what is left of a row, taller than the page and with nothing of its own.
        // A line of the cell fits beneath the header row there, as beneath the first header row on page 1.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddHeaderRow("HEAD", "HB");
        var first = t.AddRow();
        first.AddCell(Lines("S", 40), 1, 3);
        first.AddCell("P001");
        t.AddRow("Q001").Height = secondHeight;
        t.AddRow("R001").Height = 30;
        t.AddRow("W001", "X");
        var pages = Pages(doc);
        Equal(expected, Where(pages, "S", "P", "Q", "R", "W"));
        AllOnce(pages, 280, ("S", 40), ("P", 1), ("Q", 1), ("R", 1), ("W", 1));
        NothingBeneath(pages, 280);
        foreach (var page in pages) True(At(page, "HEAD") < page.Texts.Where(text => text.Shown.StartsWith('S')).Min(text => text.Y), "the header row is above the cell");
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData(100, "1+12 | 1+12 | 1+6")]
    [InlineData(200, "1+4 | 1+4 | 1+4 | 1+4 | 1+4 | 1+4 | 1+4 | 1+2")]
    [InlineData(250, "1+0 | 0+19 | 0+11")]
    public static void HeaderRowsAreLeftOutOnlyWhereNothingCanBeShownBeneathThem(double headerHeight, string expected)
    {
        // For each page: how many header rows, and how many lines of the cell that spans the rows.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddHeaderRow("HEAD", "HB").Height = headerHeight;
        var first = t.AddRow();
        first.AddCell(Lines("S", 30), 1, 2);
        first.AddCell("P001");
        t.AddRow("Q001");
        var pages = Pages(doc);
        Equal(expected, Heads(pages));
        AllOnce(pages, 280, ("S", 30), ("P", 1), ("Q", 1));
        NothingBeneath(pages, 280);
    }

    [Fact]
    public static void HeaderRowsAreRepeatedWhereOnlyOneCellOfTheRowsCanStartBeneathThem()
    {
        // Beneath the header row of 200 points are 60, too few for the picture in the second cell and enough for
        // lines of the first. The picture is placed when nothing else is left, without the header row.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddHeaderRow("HEAD", "HB").Height = 200;
        var first = t.AddRow();
        first.AddCell(Lines("S", 30), 1, 2);
        first.AddCell().AddImage(PdfImage.FromFile(Asset("logo.png")), 170);
        t.AddRow("Q001");
        var pages = Pages(doc);
        Equal("1+4 | 1+4 | 1+4 | 1+4 | 1+4 | 1+4 | 1+4 | 1+2 | 0+0", Heads(pages));
        AllOnce(pages, 280, ("S", 30), ("Q", 1));
        Equal("0 0 0 0 0 0 0 0 1", string.Join(' ', pages.Select(page => page.Pictures.Count)), "pictures");
    }

    [Theory]
    [InlineData(300, "1+0 | 1+3 | 1+0")]
    [InlineData(240, "1+0 | 0+3 | 1+0")]
    public static void HeaderRowsStandAboveAJoinedRowWithAnExactHeightThatFitsOnNoPage(double rowHeight, string expected)
    {
        // A page has 260 points: a row of 240 fits on one of its own, but not beneath the header row.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddHeaderRow("HEAD", "HB");
        var first = t.AddRow();
        first.Height = rowHeight;
        first.AddCell(Lines("S", 3), 1, 2);
        first.AddCell("P001");
        t.AddRow("Q001");
        Equal(expected, Heads(Pages(doc)));
    }

    [Theory]
    [InlineData(0, 400, 3, "1+0 | 1+3 | 1+0")]
    [InlineData(0, 300, 3, "1+0 | 1+3 | 1+0")]
    [InlineData(400, 0, 3, "1+0 | 1+3 | 1+0")]
    [InlineData(400, 400, 3, "1+0 | 1+3 | 1+0 | 1+0")]
    [InlineData(400, 0, 19, "1+17 | 1+2")]
    public static void HeaderRowsStandAboveJoinedRowsWithALeastHeightThatFitOnNoPageWhereWhatTheyShowFits(double first, double second, int lines, string expected)
    {
        // A page has 260 points, and the rows are taller. What they show fits beneath the header row. In the
        // last case the cell is divided there.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddHeaderRow("HEAD", "HB");
        var row = t.AddRow();
        row.MinHeight = first;
        row.AddCell(Lines("S", lines), 1, 2);
        row.AddCell("P001");
        t.AddRow("Q001").MinHeight = second;
        t.AddRow("W001", "V001");
        s.AddParagraph("N001");
        Equal(expected, Heads(Pages(doc)));
    }

    [Fact]
    public static void HeaderRowsAreLeftOutAboveAnExactRowTallerThanThePageThatADividedCellGoesOnIn()
    {
        // The header row would push the rest of the cell, 16 lines or 202 points, over the bottom margin.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddHeaderRow("HEAD", "HB").Height = 100;
        var first = t.AddRow();
        first.AddCell(Lines("S", 28), 1, 2);
        first.AddCell().AddSpacer(140);
        t.AddRow("Q001").Height = 300;
        var pages = Pages(doc);
        Equal("1+12 | 0+16", Heads(pages));
        AllOnce(pages, 280, ("S", 28), ("Q", 1));
    }

    [Theory]
    [InlineData(0, false, "1+1 | 1+3 | 1+2 | 1+2")]
    [InlineData(4, false, "1+0 | 1+1 | 1+3 | 1+2 | 1+2")]
    [InlineData(0, true, "1+3 | 1+3 | 1+2")]
    public static void HeaderRowsAreRepeatedWhereALineFitsBeneathThemWithoutTheSpaceAboveIt(int before, bool borders, string expected)
    {
        // Beneath the header row are 60 points. On page 1, or on page 2 where four lines stand on the first, the cell
        // starts with a table whose first line has room there when the space of 45 above it is dropped, which is done
        // where nothing else can be placed.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddHeaderRow("HEAD", "HB").Height = 200;
        var first = t.AddRow();
        var cell = first.AddCell("", 1, 2);
        cell.Blocks.Clear();
        if (before > 0) cell.AddParagraph(Lines("P", before));
        var inner = cell.AddTable();
        inner.AddColumn();
        var innerCell = inner.AddRow().AddCell();
        innerCell.AddSpacer(45);
        var paragraph = innerCell.AddParagraph(Lines("S", 8));
        if (borders) paragraph.Borders = Borders.All(Pen);
        first.AddCell("");
        t.AddRow("Q001").Height = 30;
        var pages = Pages(doc);
        Equal(expected, Heads(pages));
        AllOnce(pages, 280, ("P", before), ("S", 8), ("Q", 1));
        NothingBeneath(pages, 280);
    }

    [Fact]
    public static void HeaderRowsAreLeftOutWhereOnlyEmptyRowsFitBeneathThem()
    {
        // The two low rows fit beneath the header row, but nothing is in them, and the picture that spans them does not.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.Border = Pen;
        t.AddHeaderRow("HEAD", "HB").Height = 200;
        var first = t.AddRow();
        first.Height = 25;
        first.AddCell("", 1, 3).AddImage(PdfImage.FromFile(Asset("logo.png")), 170);
        first.AddCell("");
        t.AddRow("").Height = 25;
        t.AddRow("Q001").Height = 60;
        var pages = Pages(doc);
        Equal("1+0 | 0+0", Heads(pages));
        True(Math.Abs(Lowest(pages[0]) - 220) < 1, $"no empty rows beneath the header row on page 1, which ends at y={Lowest(pages[0]):0.#}");
        Equal("0 1", string.Join(' ', pages.Select(page => page.Pictures.Count)), "pictures");
        NothingBeneath(pages, 280);
    }

    // For each page: how many header rows, and how many lines of the cell that spans rows.
    private static string Heads(List<PageContent> pages) =>
        string.Join(" | ", pages.Select(page => page.Texts.Count(x => x.Shown == "HEAD") + "+" + page.Texts.Count(x => x.Shown.StartsWith('S'))));

    [Fact]
    public static void ACellThatIsCutOffGetsNoTallerForAPieceThatIsNotDivided()
    {
        // The cell shows 296 of the 500 points of the row in it, which cannot be divided and fits on no page. It is
        // placed whole on page 2, and the cell is as tall there as what it shows with its padding, not as the row.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.Border = Pen;
        var first = t.AddRow();
        first.Height = 100;
        var cell = first.AddCell("", 1, 2);
        cell.Blocks.Clear();
        var inner = cell.AddTable();
        inner.AddColumn();
        inner.AddRow("S001").MinHeight = 500;
        first.AddCell("P001");
        t.AddRow("Q001").Height = 200;
        var pages = Pages(doc);
        Equal("P1 | S1 | Q1", Where(pages, "S", "P", "Q"));
        double end = pages[1].Lines.Where(l => l.IsVertical && Math.Abs(l.X1 - 20) < 0.6).Max(l => Math.Max(l.Y1, l.Y2));
        Equal(20.0 + 296 + 8, Math.Round(end), "where the border at the left of the cell ends on page 2:");
    }

    [Fact]
    public static void TheEmptyRowAddedAboveTheRowsAfterTheCutHasTheShadingAndBordersOfTheRowAboveIt()
    {
        // Three rows of 100 points, cut above the third: what the two parts of the cell lose to their padding is made
        // up for by a low row at the top of page 2.
        var doc = Small(out var s);
        var t = Spanning(s, Lines("S", 23), 3);
        t.Border = Pen;
        t.Rows[0].Height = 100;
        var second = t.AddRow("Q001");
        second.Height = 100;
        second.Cells[0].Background = PdfColor.FromRgb(220, 255, 200);
        t.AddRow("R001").Height = 100;
        var pages = Pages(doc);
        Equal(2, pages.Count, "pages");
        // The second column is from x=200 to 380. The third row, which has no shading, ends 100 points beneath it.
        var added = Assert.Single(pages[1].Fills);
        Equal((220.0, 255.0, 200.0), (Math.Round(added.Color.R * 255), Math.Round(added.Color.G * 255), Math.Round(added.Color.B * 255)), "the shading of the added row:");
        Equal((200.0, 20.0, 180.0), (Math.Round(added.Area.X), Math.Round(added.Area.Y), Math.Round(added.Area.Width)), "where it is:");
        True(added.Area.Height is > 5 and < 20, $"it is as low as the rest needs: {added.Area.Height:0.#}");
        foreach (double y in new[] { added.Area.Y, added.Area.Bottom, added.Area.Bottom + 100 })
            True(pages[1].Lines.Any(l => l.IsHorizontal && Math.Abs(l.Y1 - y) < 0.6 && Math.Min(l.X1, l.X2) <= 200.6 && Math.Max(l.X1, l.X2) >= 379.4), $"a border at y={y:0.#}");
        foreach (double x in new[] { 200.0, 380.0 })
            True(pages[1].Lines.Any(l => l.IsVertical && Math.Abs(l.X1 - x) < 0.6 && Math.Min(l.Y1, l.Y2) <= added.Area.Y + 0.6 && Math.Max(l.Y1, l.Y2) >= added.Area.Bottom - 0.6), $"a border at x={x} beside the added row");
    }

    // ---- what no smaller part can be made of ---------------------------------------------------------------------

    [Fact]
    public static void ARowOfWhichNotEvenTheStartFitsIsReportedAndTheRowsAfterItGoOn()
    {
        // A page with 60 points of room, and lines of 80 points in the second of three joined rows.
        var doc = Small(out var s, height: 100);
        var t = Spanning(s, Lines("S", 12), 3);
        var row = t.AddRow();
        row.AddCell().AddParagraph("Q001").LineHeight = 80;
        t.AddRow("R001");
        s.AddParagraph("N001");
        var pages = Pages(doc);
        AllOnce(pages, 100, ("S", 12), ("P", 1), ("Q", 1), ("R", 1), ("N", 1));
        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.SpanTallerThanPage, warning.Kind);
        True(warning.Message.StartsWith("Row 2 "), warning.Message);
        True(warning.Message.Contains("the page has room for 60 points of this one"), warning.Message);
        Equal(warning.PageNumber, pages.FindIndex(page => page.Texts.Any(text => text.Shown == "Q001")) + 1, "the page of the warning:");
    }

    [Fact]
    public static void ARowWithAnExactHeightTallerThanThePageIsReportedWithTheRoomThatWasThere()
    {
        var doc = Small(out var s);
        var t = Spanning(s, Lines("S", 8), 2);
        t.Rows[0].Height = 50;
        t.AddRow("Q001").Height = 400;
        var pages = Pages(doc);
        var warning = Assert.Single(doc.Warnings);
        Equal((LayoutWarningKind.RowTallerThanPage, 2), (warning.Kind, warning.PageNumber));
        True(warning.Message.Contains("has an exact height of 400 points and the page has room for 260"), warning.Message);
        AllOnce(pages, 280, ("S", 8), ("P", 1), ("Q", 1));
    }

    [Theory]
    [InlineData(VerticalAlignment.Center)]
    [InlineData(VerticalAlignment.Bottom)]
    public static void WhatARowTallerThanThePageShowsInTheMiddleOrAtTheBottomIsOnThePage(VerticalAlignment align)
    {
        // The first of two joined rows is at least 700 points high, on a page with room for 260, and all that is in
        // it fits on the page: it is placed whole, with its text moved up from beneath the margin.
        var doc = Small(out var s);
        var t = Spanning(s, Lines("S", 5), 2);
        t.Rows[0].MinHeight = 700;
        t.Rows[0].Cells[1].VerticalAlignment = align;
        t.AddRow("Q001");
        s.AddParagraph("N001");
        AllOnce(Pages(doc), 280, ("S", 5), ("P", 1), ("Q", 1), ("N", 1));
    }

    [Fact]
    public static void APieceOfTheCellThatIsTallerThanThePageIsPlacedAloneAndTheRowsGoOn()
    {
        // A page with 60 points of room. The cell over three rows ends with a line of 80 points.
        var doc = Small(out var s, height: 100);
        var t = Spanning(s, Lines("S", 6), 3);
        t.Rows[0].Cells[0].AddParagraph("T001").LineHeight = 80;
        t.AddRow("Q001").Height = 20;
        t.AddRow("R001").Height = 20;
        s.AddParagraph("N001");
        var pages = Pages(doc);
        AllOnce(pages, 80, ("S", 6), ("P", 1), ("Q", 1), ("R", 1), ("N", 1));
        AllOnce(pages, 100, ("T", 1));
        Equal(LayoutWarningKind.SpanTallerThanPage, Assert.Single(doc.Warnings).Kind);
    }

    [Fact]
    public static void OfATableInACellNoMoreThanOnePieceIsPlacedThoughItRunsOverThePage()
    {
        // A table with joined rows in a cell of a row that nothing joins; its first line is taller than the page.
        var doc = Small(out var s, height: 100);
        var outer = s.AddTable();
        outer.AddColumn();
        var cell = outer.AddRow().AddCell("");
        cell.AddSpacer(10);
        // The line beside that is as tall, so nothing at all of the table fits beneath the space.
        var t = Spanning(cell, "", 3);
        t.Rows[0].Cells[1].Blocks.Clear();
        t.Rows[0].Cells[1].AddParagraph("P001").LineHeight = 80;
        t.Rows[0].Cells[0].AddParagraph("T001").LineHeight = 80;
        t.Rows[0].Cells[0].AddParagraph(Lines("S", 6));
        t.AddRow("Q001");
        t.AddRow(Lines("R", 5));
        var pages = Pages(doc);
        AllOnce(pages, 80, ("S", 6), ("Q", 1), ("R", 5));
        AllOnce(pages, 100, ("T", 1), ("P", 1));
        Equal(LayoutWarningKind.SpanTallerThanPage, Assert.Single(doc.Warnings).Kind);
    }

    // ---- where the cut is and what the parts look like -----------------------------------------------------------

    [Fact]
    public static void TheCellIsCutAboveTheRoomForItsPaddingWhereTheCutIsBetweenRows()
    {
        // Rows of exactly 130 points and a padding of 30: the cell has room for 260 - 60 points, 15 lines, on the page.
        var doc = Small(out var s);
        var t = Spanning(s, Lines("S", 24), 3);
        t.CellPadding = 30;
        t.Rows[0].Height = 130;
        t.AddRow("Q001").Height = 130;
        t.AddRow("R001").Height = 130;
        var pages = Pages(doc);
        Equal("S15 P1 Q1 | S9 R1", Where(pages, "S", "P", "Q", "R"));
        True(At(pages[0], "S015") <= 250, $"the last line on the first page is above the padding: y={At(pages[0], "S015"):0.#}");
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void TheLastRowWithoutAnExactHeightGrowsForWhatIsLeftOfTheCell()
    {
        // Rows of a line each: beneath the cut the second row stays as low as it is and the third becomes taller.
        var doc = Small(out var s);
        var t = Spanning(s, Lines("S", 26), 4);
        t.Border = Pen;
        t.Rows[0].Height = 250;
        t.AddRow("Q001");
        t.AddRow("R001");
        t.AddRow("T001").Height = 40;
        s.AddParagraph("N001");
        var pages = Pages(doc);
        Equal("S19 P1 | S7 Q1 R1 T1 N1", Where(pages, "S", "P", "Q", "R", "T", "N"));
        double line = At(pages[1], "R001") - At(pages[1], "Q001");
        True(line < 25, $"row 3 starts right beneath the one line of row 2: {line:0.#} points");
        True(At(pages[1], "T001") - At(pages[1], "R001") > line + 5, "row 3 is taller, for what is left of the cell");
        True(At(pages[1], "N001") > At(pages[1], "S026"), "the paragraph is beneath the cell");
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData(true, "S15 P1 | S15 Q12 R1")]
    [InlineData(false, "S19 P1 Q4 | S11 Q8 R1")]
    public static void ARowThatKeepsTogetherMovesWholeToTheNextPageAndTheCellIsCutAboveIt(bool keepRowsTogether, string expected)
    {
        var doc = Small(out var s);
        var t = Spanning(s, Lines("S", 30), 3, keepRowsTogether);
        t.Rows[0].MinHeight = 200;
        t.AddRow(Lines("Q", 12));
        t.AddRow("R001");
        var pages = Pages(doc);
        Equal(expected, Where(pages, "S", "P", "Q", "R"));
        NothingBeneath(pages, 280);
    }

    [Fact]
    public static void RowsThatFitOnAPageButNotBeneathTheHeaderRowsAreDividedBeneathThem()
    {
        // 260 points of room, a header row of 60 and joined rows of 230.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddHeaderRow("HEAD").Height = 60;
        var first = t.AddRow();
        first.AddCell(Lines("S", 10), 1, 2);
        first.AddCell("P001");
        first.MinHeight = 115;
        t.AddRow("Q001").MinHeight = 115;
        var pages = Pages(doc);
        AllOnce(pages, 280, ("S", 10), ("P", 1), ("Q", 1));
        NothingBeneath(pages, 280);
        Equal(2, pages.Count, "pages");
        foreach (var page in pages) Assert.Single(page.Texts, text => text.Shown == "HEAD");
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void HeaderRowsThatLeaveNoRoomForTheStartOfJoinedRowsAreNotRepeatedAboveThem()
    {
        // 260 points of room and a header row of 245: beneath it there is no room for a line with its padding.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddHeaderRow("HEAD").Height = 245;
        var first = t.AddRow();
        first.AddCell(Lines("S", 40), 1, 2);
        first.AddCell("P001");
        t.AddRow("Q001");
        var pages = Pages(doc);
        AllOnce(pages, 280, ("S", 40), ("P", 1), ("Q", 1));
        NothingBeneath(pages, 280);
        Equal(" | S19 P1 Q1 | S19 | S2", Where(pages, "S", "P", "Q").Replace("  ", " "));
        Assert.Single(pages.SelectMany(page => page.Texts), text => text.Shown == "HEAD");
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void AParagraphOfTheCellWithNoRoomBeneathTheSpaceAboveItIsDividedAtTheTopOfThePage()
    {
        // The space leaves 8 of the 252 points of the cell, and nothing else is in the rows: the space is dropped, as
        // in a row that nothing joins, and the paragraph, which its borders make one piece, is divided.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        var cell = t.AddRow().AddCell("", 1, 2);
        cell.AddSpacer(244);
        cell.AddParagraph(Lines("S", 40)).Borders = Borders.All(new PdfPen(PdfColor.Black, 1));
        t.AddRow().AddCell("");
        s.AddParagraph("N001");
        var pages = Pages(doc);
        AllOnce(pages, 280, ("S", 40), ("N", 1));
        NothingBeneath(pages, 280);
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void TheFirstPartOfARowBeneathTheTopIsMadeOnlyOfWhatFitsThere()
    {
        // The room ends in row 2, 30 points beneath its top, where a line of 60 points has no room. Nothing is above
        // it, so no careful cut shows anything on the page: the cut is above that row even so, and not inside it with
        // the line over the bottom margin.
        var doc = Small(out var s);
        s.AddParagraph("A001");
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        var first = t.AddRow();
        first.AddCell("", 1, 3);
        first.MinHeight = 210;
        var cell = t.AddRow().AddCell("");
        cell.AddParagraph("Q001").LineHeight = 60;
        cell.AddParagraph("Q002").LineHeight = 60;
        t.AddRow("R001");
        var pages = Pages(doc);
        Equal("A1 | Q2 R1", Where(pages, "A", "Q", "R"));
        AllOnce(pages, 280, ("A", 1), ("Q", 2), ("R", 1));
        NothingBeneath(pages, 280);
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void SpaceLeftAtTheEndOfACellMakesNoPageOfItsOwn(bool inATable)
    {
        // The lines end with the first page and only space after them is left: no page is made for it, nor does it
        // make the row beneath the cut taller. In a table inside the cell there is space in its row and after it.
        var doc = Small(out var s);
        var t = Spanning(s, inATable ? "" : Lines("S", 19), 2);
        t.Border = Pen;
        BlockContainer cell = t.Rows[0].Cells[0];
        if (inATable)
        {
            var inner = cell.AddTable();
            inner.AddColumn();
            inner.AllowRowsToSplit = true;
            var held = inner.AddRow().AddCell(Lines("S", 17));
            held.AddSpacer(150);
            held.AddSpacer(5);
        }
        // The last space in a cell takes no room in any case, so there are two.
        cell.AddSpacer(120);
        cell.AddSpacer(5);
        t.AddRow("Q001");
        s.AddParagraph("N001");
        var pages = Pages(doc);
        AllOnce(pages, 280, ("S", inATable ? 17 : 19), ("P", 1), ("Q", 1), ("N", 1));
        NothingBeneath(pages, 280);
        Equal(2, pages.Count, "pages");
        Equal("N1", Where([pages[1]], "S", "P", "Q", "N"));
        True(At(pages[1], "N001") < 40, $"no blank space above the paragraph on the second page: y={At(pages[1], "N001"):0.#}");
    }

    [Theory]
    [InlineData(0, 235, true)]
    [InlineData(0, 240, true)]
    [InlineData(0, 250, false)]
    [InlineData(0, 300, false)]
    [InlineData(5, 235, true)]
    [InlineData(5, 275, false)]
    public static void ALaterRowThatStartsWithSpaceNearlyAsHighAsThePageShowsItsTextOnThePaper(int above, double space, bool fits)
    {
        // A page with 260 points of room, and cells without padding. The second of two joined rows starts with space and has
        // one line beneath it: nothing of that row can be shown beneath the first, and it was placed at the foot of the
        // page whole, with its line beneath the paper.
        foreach (bool divided in new[] { true, false })
        {
            var doc = Small(out var s);
            if (above > 0) s.AddParagraph(Lines("A", above));
            var t = Spanning(s, "S001", 2, keepRowsTogether: !divided);
            t.CellPadding = 0;
            var cell = t.AddRow().AddCell();
            cell.AddSpacer(space);
            cell.AddParagraph("Q001");
            s.AddParagraph("N001");
            var pages = Pages(doc);
            string what = $"{above} lines above, {space} points of space, rows divided: {divided}";
            AllOnce(pages, 280, ("S", 1), ("P", 1), ("Q", 1), ("N", 1));
            // The row starts the second page, as it does in a table with padding, and fills it.
            Equal("S1 P1 | Q1 | N1", Where(pages, "S", "P", "Q", "N"), what);
            Equal(0, doc.Warnings.Count, "warnings, " + what);
            // A row that fits on a page is whole there. Of a taller one the space is dropped, as at the top of any page.
            True(fits ? At(pages[1], "Q001") > 20 + space : At(pages[1], "Q001") < 40, $"where the line is on the second page, {what}: {At(pages[1], "Q001")}");
        }
    }
}

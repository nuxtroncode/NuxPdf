using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// A row with a least height that the page has no room for, though it has room for what is in the row (NUXPDF-108). A
/// row that fits on a page goes on whole to the next one. A taller one is placed where it is and keeps its height, over
/// the bottom margin, and what its cells put in the middle or at the bottom is moved up as far as it takes to be above
/// that margin. Most pages here have 260 points of room and the bottom margin at 280; five lines take 63.2 points.
/// </summary>
public static partial class PageBreakTests
{
    /// <summary>The y of the last of five lines that end at the padding above the bottom margin of such a page.</summary>
    private const double LastAtTheBottom = 272.4;

    private static Table OneColumn(BlockContainer c, bool keepRowsTogether = true)
    {
        var t = c.AddTable();
        t.AddColumn();
        t.AllowRowsToSplit = !keepRowsTogether;
        t.Border = Pen;
        return t;
    }

    private static TableRow Least(Table t, double height, string lines, VerticalAlignment align)
    {
        var row = t.AddRow();
        row.MinHeight = height;
        row.AddCell(lines).VerticalAlignment = align;
        return row;
    }

    private static void Near(double expected, double actual, string what) =>
        True(Math.Abs(expected - actual) <= 0.5, $"{what}: y={actual:0.##} instead of {expected:0.##}");

    // ---- taller than a page ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(VerticalAlignment.Center)]
    [InlineData(VerticalAlignment.Bottom)]
    public static void WhatARowWithALeastHeightTallerThanThePageShowsIsOnThePage(VerticalAlignment align)
    {
        // The row is placed whole, as its five lines fit on the page, and they are put in the middle or at the bottom
        // of its 450 points, which is beneath the margin.
        var doc = Doc(out var s, height: 305, width: 1200);
        s.AddSpacer(60);
        Least(OneColumn(s), 450, Lines("S", 5), align);
        var pages = Pages(doc);
        AllOnce(pages, 285, ("S", 5));
        Assert.Single(pages);
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData(0, false, true)]
    [InlineData(0, true, true)]
    [InlineData(8, false, true)]
    [InlineData(8, true, true)]
    [InlineData(8, false, false)]
    [InlineData(8, true, false)]
    public static void ARowTallerThanAPageKeepsItsHeightAndItsPlaceAndOnlyWhatWouldBeBeneathTheMarginMoves(int above, bool header, bool keepRowsTogether)
    {
        double first = 0;
        foreach (var align in new[] { VerticalAlignment.Top, VerticalAlignment.Center, VerticalAlignment.Bottom })
        {
            var doc = Small(out var s);
            if (above > 0) s.AddParagraph(Lines("A", above));
            var t = OneColumn(s, keepRowsTogether);
            if (header) t.AddHeaderRow("H001");
            Least(t, 450, Lines("S", 5), align);
            t.AddRow("R001");
            s.AddParagraph("N001");
            var pages = Pages(doc);
            Equal($"{(above > 0 ? "A8 " : "")}{(header ? "H1 " : "")}S5 | {(header ? "H1 " : "")}R1 N1", Where(pages, "A", "H", "S", "R", "N"));
            double top = 20 + (above > 0 ? above * 12.65 + 10 : 0) + (header ? 20.65 : 0);
            Near(top + 450, Lowest(pages[0]), $"{align}: the bottom of the row");
            if (align == VerticalAlignment.Top) first = At(pages[0], "S001");
            else Near(LastAtTheBottom, At(pages[0], "S005"), $"{align}: the last line");
            True(At(pages[0], "S001") >= first, "no line is above its place at the top of the cell");
            Assert.Empty(doc.Warnings);
        }
    }

    [Fact]
    public static void WhatIsOnThePageInTheMiddleOfATallRowStaysWhereItIs()
    {
        // 300 points on a page of 260: the middle of the row is above the margin, with all five lines.
        var doc = Small(out var s);
        Least(OneColumn(s), 300, Lines("S", 5), VerticalAlignment.Center);
        var page = Assert.Single(Pages(doc));
        Near(20 + 150, (At(page, "S001") + At(page, "S005")) / 2 - 3.2, "the middle of the lines");
    }

    [Fact]
    public static void EachCellOfTheRowIsMovedByItself()
    {
        var doc = Small(out var s);
        var t = s.AddTable();
        for (int i = 0; i < 3; i++) t.AddColumn();
        var row = t.AddRow();
        row.MinHeight = 700;
        row.AddCell("T001");
        row.AddCell(Lines("M", 10)).VerticalAlignment = VerticalAlignment.Center;
        row.AddCell("B001").VerticalAlignment = VerticalAlignment.Bottom;
        var page = Assert.Single(Pages(doc));
        True(At(page, "T001") < 40, "content at the top stays there");
        Near(LastAtTheBottom, At(page, "M010"), "the last of the ten lines");
        Near(LastAtTheBottom, At(page, "B001"), "the line at the bottom");
    }

    [Fact]
    public static void ContentTallerThanThePageIsNeverMovedAboveTheTopOfItsCell()
    {
        // One line of 400 points, which nothing can divide, on a page of 260.
        double Of(VerticalAlignment align)
        {
            var doc = Small(out var s);
            var row = Least(OneColumn(s), 700, "S001", align);
            ((Paragraph)row.Cells[0].Blocks[0]).LineHeight = 400;
            return At(Assert.Single(Pages(doc)), "S001");
        }
        // The baseline is 2.8 points beneath the middle of the line, and the padding above it is 4 points.
        foreach (var align in new[] { VerticalAlignment.Top, VerticalAlignment.Center, VerticalAlignment.Bottom })
            Near(20 + 4 + 200 + 2.8, Of(align), $"{align}: the line");
    }

    [Fact]
    public static void APictureAtTheBottomOfATallRowIsOnThePage()
    {
        var doc = Small(out var s);
        var row = OneColumn(s).AddRow();
        row.MinHeight = 450;
        var cell = row.AddCell();
        cell.VerticalAlignment = VerticalAlignment.Bottom;
        cell.AddImage(PdfImage.FromFile(Asset("logo.png")), 60);
        var picture = Assert.Single(Assert.Single(Pages(doc)).Pictures);
        Near(276, picture.Area.Bottom, "the bottom of the picture");
    }

    [Fact]
    public static void AHeaderRowTallerThanThePageShowsItsTextOnThePage()
    {
        var doc = Small(out var s);
        var t = OneColumn(s);
        var header = t.AddHeaderRow("H001");
        header.MinHeight = 400;
        header.Cells[0].VerticalAlignment = VerticalAlignment.Bottom;
        t.AddRow("R001");
        var pages = Pages(doc);
        Equal("H1 | R1", Where(pages, "H", "R"));
        Near(LastAtTheBottom, At(pages[0], "H001"), "the text of the header row");

        // Above a row with an exact height it is repeated, and its text is on the second page too.
        t.Rows[1].Height = 30;
        pages = Pages(doc);
        Equal(2, pages.Count, "pages");
        foreach (var page in pages) Near(LastAtTheBottom, At(page, "H001"), "the text of the header row");
    }

    // ---- in a cell of another table -------------------------------------------------------------------------------

    [Theory]
    [InlineData(VerticalAlignment.Center, 1)]
    [InlineData(VerticalAlignment.Bottom, 1)]
    [InlineData(VerticalAlignment.Center, 3)]
    [InlineData(VerticalAlignment.Bottom, 3)]
    public static void WhatARowOfATableInACellShowsIsOnThePage(VerticalAlignment align, int depth)
    {
        var doc = Small(out var s);
        s.AddParagraph("A001");
        BlockContainer into = s;
        for (int i = 0; i < depth; i++) into = OneColumn(into).AddRow().AddCell();
        var inner = OneColumn(into);
        inner.AddRow("P001");
        Least(inner, 450, Lines("S", 5), align);
        inner.AddRow("Q001");
        s.AddParagraph("N001");
        var pages = Pages(doc);
        AllOnce(pages, 280, ("A", 1), ("P", 1), ("S", 5), ("Q", 1), ("N", 1));
        Equal("A1 P1 | S5 | Q1 N1", Where(pages, "A", "P", "S", "Q", "N"));
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void NoWarningIsGivenWhereWhatJoinedRowsShowWasMovedOntoThePage(bool joinedOutside)
    {
        // A row of 450 points in a cell that spans rows, or joined rows of which one is that tall in a cell of a row
        // that nothing joins. What they show was beneath the margin, and the warning about joined rows said so.
        var doc = Small(out var s);
        if (joinedOutside)
        {
            var t = Spanning(s, "", 2);
            t.Rows[0].Cells[0].Blocks.Clear();
            Least(OneColumn(t.Rows[0].Cells[0]), 450, Lines("S", 5), VerticalAlignment.Bottom);
            t.AddRow("Q001");
        }
        else
        {
            var row = Least(OneColumn(s), 700, "", VerticalAlignment.Bottom);
            row.Cells[0].Blocks.Clear();
            var t = Spanning(row.Cells[0], Lines("S", 5), 2);
            t.Rows[0].Cells[0].VerticalAlignment = VerticalAlignment.Bottom;
            t.AddRow("Q001");
        }
        var pages = Pages(doc);
        AllOnce(pages, 280, ("S", 5), ("P", 1), ("Q", 1));
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(1, 5)]
    [InlineData(2, 5)]
    public static void HeaderRowsAreRepeatedAboveJoinedRowsOfWhichAllThatIsShownFitsBeneathThem(int depth, int lines)
    {
        // The first of the two rows holds a table with a row of 450 points, which no page has room for. Its lines fit
        // on one beneath the header row, and a single line cannot be divided either.
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AddHeaderRow("H001", "");
        t.AddRow(Lines("A", 18), "");
        var row = t.AddRow();
        row.AddCell("", 1, 2);
        BlockContainer into = row.AddCell();
        for (int i = 1; i < depth; i++) into = OneColumn(into).AddRow().AddCell();
        Least(OneColumn(into), 450, Lines("S", lines), VerticalAlignment.Bottom);
        t.AddRow("Q001");
        var pages = Pages(doc);
        Equal($"H1 A18 | H1 S{lines} | H1 Q1", Where(pages, "H", "A", "S", "Q"));
        True(At(pages[1], $"S00{lines}") <= 280, "the last line is above the margin");
        Assert.Empty(doc.Warnings);
    }

    // ---- fits on a page, but not in the room that is left -----------------------------------------------------------

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public static void ARowThatFitsOnAPageWithItsLeastHeightMovesWholeToTheNextOne(bool keepRowsTogether, bool header)
    {
        // Ten lines, and a row of at least 200 points with five lines, which would fit beneath them without that height.
        foreach (var align in new[] { VerticalAlignment.Top, VerticalAlignment.Center, VerticalAlignment.Bottom })
        {
            var doc = Small(out var s);
            s.AddParagraph(Lines("A", 10));
            var t = OneColumn(s, keepRowsTogether);
            if (header) t.AddHeaderRow("H001");
            Least(t, 200, Lines("S", 5), align);
            t.AddRow("R001");
            var pages = Pages(doc);
            Equal(header ? "A10 | H1 S5 R1" : "A10 | S5 R1", Where(pages, "A", "H", "S", "R"));
            NothingBeneath(pages, 280);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public static void AHeadingMovesWithTheRowItIsKeptWith(int kept)
    {
        // One kept paragraph right above the table, or two, of which the first is a block further up.
        var doc = Small(out var s);
        s.AddParagraph(Lines("A", 8));
        for (int i = 1; i <= kept; i++) Kept(s, "K" + i, 1);
        Least(OneColumn(s, keepRowsTogether: false), 200, Lines("S", 5), VerticalAlignment.Center);
        var pages = Pages(doc);
        Equal(kept == 1 ? "A8 | K1 S5" : "A8 | K2 S5", Where(pages, "A", "K", "S"));
        NothingBeneath(pages, 280);
    }

    [Theory]
    [InlineData(true, 215)]
    [InlineData(false, 215)]
    [InlineData(true, 235)]
    [InlineData(false, 235)]
    public static void AHeadingMovesWithTheRowWhereTheyFitOnAPageWithoutTheSpaceAboveIt(bool keepRowsTogether, double least)
    {
        // The heading, the space above it and the row are more than the 260 points of a page, or nearly so. That space
        // is dropped at the top of the page, so the two are on one page there.
        var doc = Small(out var s);
        s.AddParagraph(Lines("A", 3));
        Kept(s, "K", 1).SpaceBefore = 24;
        Least(OneColumn(s, keepRowsTogether), least, Lines("S", 5), VerticalAlignment.Bottom);
        var pages = Pages(doc);
        Equal("A3 | K1 S5", Where(pages, "A", "K", "S"));
        NothingBeneath(pages, 280);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AHeaderRowMovesWithTheRowWhereTheyFitOnAPageWithoutTheSpaceAboveTheTable(bool keepRowsTogether)
    {
        // The header row and the row are 256.65 points, and the space above the table is 4 more.
        var doc = Small(out var s);
        s.AddParagraph("A001");
        var t = OneColumn(s, keepRowsTogether);
        t.AddHeaderRow("H001");
        Least(t, 236, Lines("S", 5), VerticalAlignment.Bottom);
        var pages = Pages(doc);
        Equal("A1 | H1 S5", Where(pages, "A", "H", "S"));
        NothingBeneath(pages, 280);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void NoPageIsLeftBlankAboveARowThatFillsAPageWithoutTheSpaceAboveIt(bool keepRowsTogether)
    {
        // The row fits on a page, but not with the 4 points above the table. The spacer would be alone on the first page.
        var doc = Small(out var s);
        s.AddSpacer(10);
        Least(OneColumn(s, keepRowsTogether), 258, Lines("S", 5), VerticalAlignment.Bottom);
        var pages = Pages(doc);
        Equal("S5", Where(pages, "S"));
        NothingBeneath(pages, 280);
    }

    [Theory]
    [InlineData(260, "A1 | S5")]
    [InlineData(261, "A1 S5")]
    public static void ARowExactlyAsTallAsAPageMovesAndATallerOneStays(double least, string expected)
    {
        var doc = Small(out var s);
        s.AddParagraph("A001");
        Least(OneColumn(s, keepRowsTogether: false), least, Lines("S", 5), VerticalAlignment.Bottom);
        var pages = Pages(doc);
        Equal(expected, Where(pages, "A", "S"));
        AllOnce(pages, 280, ("A", 1), ("S", 5));
    }

    [Theory]
    [InlineData(260 - 79, "S5")]
    [InlineData(260 - 73, "S3 | S2")]
    public static void ARowIsDividedWhereItsContentFitsButNotThePaddingAroundIt(double above, string expected)
    {
        // Five lines are 63.2 points, and 71.2 with the padding. The space above the table is 4 points. In a room of 75 points they are not divided, and the
        // row moves whole; in one of 69 they are.
        var doc = Small(out var s);
        s.AddSpacer(above);
        Least(OneColumn(s, keepRowsTogether: false), 200, Lines("S", 5), VerticalAlignment.Bottom);
        Equal(expected, string.Join(" | ", Where(Pages(doc), "S").Split(" | ").Where(x => x.Length > 0)));
    }

    [Theory]
    [InlineData(200, "K8 | K2 S5")]
    [InlineData(250, "K10 | S5")]
    public static void TheEndOfALongKeptParagraphMovesWithTheRow(double least, string expected)
    {
        // The paragraph and the row are taller than a page together, so only the last two lines go over to the row.
        // With 250 points the row has no room for them on its page, and they stay where they are.
        var doc = Small(out var s);
        Kept(s, "K", 10);
        Least(OneColumn(s, keepRowsTogether: false), least, Lines("S", 5), VerticalAlignment.Center);
        var pages = Pages(doc);
        Equal(expected, Where(pages, "K", "S"));
        NothingBeneath(pages, 280);
    }

    [Fact]
    public static void ALaterRowMovesByItselfAndTheHeaderRowsAreRepeatedAboveIt()
    {
        var doc = Small(out var s);
        var t = OneColumn(s, keepRowsTogether: false);
        t.AddHeaderRow("H001");
        t.AddRow(Lines("R", 8));
        Least(t, 200, Lines("S", 5), VerticalAlignment.Bottom);
        var pages = Pages(doc);
        Equal("H1 R8 | H1 S5", Where(pages, "H", "R", "S"));
        NothingBeneath(pages, 280);
    }

    [Fact]
    public static void EachTableIsMeasuredWithItsOwnHeaderRows()
    {
        // The header row of the first table is 71.2 points. A row of 200 points fits beneath that of the second one only.
        var doc = Small(out var s);
        var first = OneColumn(s, keepRowsTogether: false);
        first.AddHeaderRow(Lines("G", 5));
        Least(first, 60, "Q001", VerticalAlignment.Top);
        var t = OneColumn(s, keepRowsTogether: false);
        t.AddHeaderRow("H001");
        Least(t, 200, Lines("S", 4), VerticalAlignment.Bottom);
        Equal("G5 Q1 | H1 S4", Where(Pages(doc), "G", "Q", "H", "S"));
    }

    [Theory]
    [InlineData(15, "A10 S9 | S6")]
    [InlineData(9, "A10 | S9")]
    public static void ARowWhoseContentDoesNotFitIsStillDividedWhereItIs(int lines, string expected)
    {
        // The least height is 200 points; there is room for nine lines. Fifteen are divided there. A row of nine
        // is not, so it moves.
        var doc = Small(out var s);
        s.AddParagraph(Lines("A", 10));
        Least(OneColumn(s, keepRowsTogether: false), 200, Lines("S", lines), VerticalAlignment.Center);
        var pages = Pages(doc);
        Equal(expected, Where(pages, "A", "S"));
        NothingBeneath(pages, 280);
    }

    [Fact]
    public static void ALoneSpacerLeavesNoBlankPageAboveARowThatMovesForItsLeastHeightAlone()
    {
        // The row fits on a page of 260 points, but not beneath the space, where its five lines would fit.
        var doc = Doc(out var s, height: 300, width: 400);
        s.AddSpacer(10);
        var t = OneColumn(s, keepRowsTogether: false);
        Least(t, 255, Lines("S", 5), VerticalAlignment.Top);
        t.AddRow("T001");
        var pages = Pages(doc);
        AllOnce(pages, 280, ("S", 5), ("T", 1));
        Equal("S5 | T1", Where(pages, "S", "T"));
    }

    public static TheoryData<bool, bool, double, double> ImageRows()
    {
        var data = new TheoryData<bool, bool, double, double>();
        foreach (bool keepRowsTogether in new[] { true, false })
            foreach (bool header in new[] { false, true })
                foreach (double least in new double[] { 0, 255, 262, 400 })
                    foreach (double padding in new double[] { 0, 4 })
                        data.Add(keepRowsTogether, header, least, padding);
        return data;
    }

    [Theory]
    [MemberData(nameof(ImageRows))]
    public static void ARowWithAnImageThatFillsThePageIsOnItWhateverItsLeastHeight(bool keepRowsTogether, bool header, double least, double padding)
    {
        // The image is made as tall as the page, less the padding above it (NUXPDF-112). The spacer above the table is
        // dropped, the least height moves neither the image nor the text beside it off the page, and what follows is on
        // the next one. A header row, which is not counted when the image is made smaller, is on a page before it. With
        // padding the row is taller than the page by the padding beneath, and is divided: the text comes first then.
        var doc = Doc(out var s, height: 300, width: 400);
        s.AddSpacer(100);
        var t = OneColumn(s, keepRowsTogether);
        t.AddColumn();
        t.CellPadding = padding;
        t.SpaceBefore = 0;
        if (header) t.AddHeaderRow("H001", "");
        var row = Least(t, least, "", VerticalAlignment.Bottom);
        row.Cells[0].Blocks.Clear();
        row.Cells[0].AddImage(PdfImage.FromBytes(HostileFiles.PngOfZeros(100, 300, colorType: 0, bitDepth: 8)), width: 150);
        row.AddCell(Lines("S", 3)).VerticalAlignment = VerticalAlignment.Bottom;
        t.AddRow("T001");
        byte[] file = TestOutput.Record(doc.Render().ToArray());
        var pages = PageContent.OfAll(file);
        Equal((header ? "H1 | " : "") + (padding > 0 ? "S3 |  | " : "S3 | ") + (header ? "H1 T1" : "T1"), Where(pages, "H", "S", "T"));
        foreach (var text in pages.SelectMany(page => page.Texts)) True(text.Y <= 280.01, $"{text.Value} is at y={text.Y}");
        var image = System.Text.RegularExpressions.Regex.Match(ContentOf(PdfDocument.Open(file).Pages[pages.Count - 2]), @" 0 0 -([\d.]+) [\d.]+ ([\d.]+) cm /\S+ Do");
        True(image.Success, "the image is on the page before the next row");
        Near(260 - padding, double.Parse(image.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), "the height of the image");
        Near(280, double.Parse(image.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), "the bottom of the image");
    }

    [Fact]
    public static void SpaceAtTheEndOfTheCellMakesNoDifferenceToWhereTheRowGoes()
    {
        // The space does not fit beneath the lines on the first page, and would be dropped there.
        var doc = Small(out var s);
        s.AddParagraph(Lines("A", 10));
        var t = OneColumn(s, keepRowsTogether: false);
        t.AddHeaderRow("H001");
        var cell = Least(t, 200, Lines("S", 5), VerticalAlignment.Top).Cells[0];
        cell.AddSpacer(60);
        cell.AddSpacer(5);
        var pages = Pages(doc);
        Equal("A10 | H1 S5", Where(pages, "A", "H", "S"));
        NothingBeneath(pages, 280);
    }

    [Fact]
    public static void ARowThatFitsOnAPageOnlyWithoutItsHeaderRowsStaysBeneathThem()
    {
        // 250 points and a header row of 20.65 on a page of 260: moving it would not make it fit.
        var doc = Small(out var s);
        var t = OneColumn(s);
        t.AddHeaderRow("H001");
        Least(t, 250, Lines("S", 5), VerticalAlignment.Bottom);
        var pages = Pages(doc);
        Equal("H1 S5", Where(pages, "H", "S"));
        Near(LastAtTheBottom, At(pages[0], "S005"), "the last line");
    }

    // ---- what stays as it was ---------------------------------------------------------------------------------------

    [Fact]
    public static void ARowWithAnExactHeightShowsItsContentWhereThatHeightPutsItAndIsReported()
    {
        // The middle of 540 points is beneath the bottom margin, and on the paper.
        var doc = Small(out var s);
        var row = OneColumn(s).AddRow();
        row.Height = 540;
        row.AddCell("S001").VerticalAlignment = VerticalAlignment.Center;
        var page = Assert.Single(Pages(doc));
        Near(20 + 270 + 3.2, At(page, "S001"), "the middle of the row");
        Equal(LayoutWarningKind.RowTallerThanPage, Assert.Single(doc.Warnings).Kind);
    }

    [Fact]
    public static void AJoinedRowWithAnExactHeightTallerThanThePageShowsItsContentOnThePage()
    {
        var doc = Small(out var s);
        var t = Spanning(s, Lines("S", 5), 2);
        t.Rows[0].Height = 540;
        foreach (var cell in t.Rows[0].Cells) cell.VerticalAlignment = VerticalAlignment.Center;
        t.AddRow("Q001");
        AllOnce(Pages(doc), 280, ("S", 5), ("P", 1), ("Q", 1));
        Equal(LayoutWarningKind.RowTallerThanPage, Assert.Single(doc.Warnings).Kind);
    }

    [Fact]
    public static void ARowInATextFrameOrAFooterIsNotMeasuredAgainstTheBottomMargin()
    {
        // The bottom margin is at 180. The frame reaches past it and the footer is beneath it: they stay where they were put.
        var doc = Small(out var s);
        s.PageSetup = new PageSetup { Size = new PageSize(400, 300), Margins = new Margins(20, 20, 120, 20), FooterDistance = 10 };
        var frame = s.AddTextFrame(20, 150);
        Least(OneColumn(frame.Content), 100, "F001", VerticalAlignment.Bottom);
        Least(OneColumn(OneColumn(frame.Content).AddRow().AddCell()), 40, "I001", VerticalAlignment.Bottom);
        Least(OneColumn(s.Footer), 60, "G001", VerticalAlignment.Bottom);
        Least(OneColumn(s), 400, "S001", VerticalAlignment.Bottom);
        var page = Assert.Single(Pages(doc));
        Near(20 + 150 + 100 - 7.6, At(page, "F001"), "the text at the bottom of the row in the frame");
        True(At(page, "I001") > 270, $"the text of the row in a cell of a table in the frame: y={At(page, "I001"):0.#}");
        // The table ends 10 points above the end of the footer, with the space after it.
        Near(280 - 7.6, At(page, "G001"), "the text at the bottom of the row in the footer");
        Near(180 - 7.6, At(page, "S001"), "the text at the bottom of the row in the section, moved up");
    }

    [Fact]
    public static void ARowThatIsTallForItsContentShowsItWhereItPutsIt()
    {
        // Forty lines, and beside them one at the bottom of the row, all in a cell that is cut off after 100 points.
        // Neither row has a least height, so the line is where it is on a page that has room for all forty.
        double Of(double height)
        {
            var doc = Small(out var s, height);
            var row = OneColumn(s).AddRow();
            row.Height = 100;
            var inner = row.AddCell().AddTable();
            inner.AddColumn();
            inner.AddColumn();
            var tall = inner.AddRow();
            tall.AddCell(Lines("L", 40));
            tall.AddCell("B001").VerticalAlignment = VerticalAlignment.Bottom;
            var page = Assert.Single(Pages(doc));
            Equal(LayoutWarningKind.ContentClipped, Assert.Single(doc.Warnings).Kind);
            Near(At(page, "L040"), At(page, "B001"), "the line at the bottom");
            return At(page, "B001");
        }
        Near(Of(1000), Of(300), "on the lower page");
    }

    [Fact]
    public static void ARowWithAnExactHeightAndALeastHeightIsPlacedByTheExactOne()
    {
        var doc = Small(out var s);
        var row = OneColumn(s).AddRow();
        row.Height = 540;
        row.MinHeight = 500;
        row.AddCell("S001").VerticalAlignment = VerticalAlignment.Center;
        var page = Assert.Single(Pages(doc));
        Near(20 + 270 + 3.2, At(page, "S001"), "the middle of the row");
        Equal(LayoutWarningKind.RowTallerThanPage, Assert.Single(doc.Warnings).Kind);
    }

    [Fact]
    public static void ATextFrameInACellChangesNothingForTheCellsBesideIt()
    {
        var doc = Small(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        var row = t.AddRow();
        row.MinHeight = 450;
        row.AddCell().AddTextFrame(0, 0).Content.AddParagraph("F001");
        row.AddCell(Lines("S", 5)).VerticalAlignment = VerticalAlignment.Bottom;
        var page = Assert.Single(Pages(doc));
        Equal(1, page.Texts.Count(x => x.Value == "F001"), "the text in the frame");
        Near(LastAtTheBottom, At(page, "S005"), "the last line of the cell beside it");
    }

    [Fact]
    public static void JoinedRowsAreDividedOnAPageThatItsFooterLeavesNoRoomOn()
    {
        // The footer is one line up to page 9. On page 10 the number is wider, and the two lines of 30 points leave no
        // room for the rows, which are then drawn over the footer (NUXPDF-117). None of them has a least height.
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 6 };
        doc.PageSetup = new PageSetup { Size = new PageSize(200, 86), Margins = new Margins(20, 20, 5, 20), FooterDistance = 5 };
        var s = doc.AddSection();
        var large = new TextStyle { Size = 30 };
        s.Footer.AddParagraph().AddPageNumber(large).AddText(" MMMMM", large);
        var t = s.AddTable();
        for (int i = 0; i < 3; i++) t.AddColumn();
        var first = t.AddRow();
        first.AddCell("S001", 1, 2);
        first.AddCell(Lines("L", 20));
        first.AddCell("P001");
        var second = t.AddRow(Lines("M", 40));
        second.AddCell("B001").VerticalAlignment = VerticalAlignment.Bottom;
        var pages = Pages(doc);
        Equal(2, pages[9].Texts.Count(x => x.Artifact == "Footer"), "lines of the footer on page 10");
        // From there on the rows have a third of the 61 points between the margins.
        Assert.All(pages.Skip(9), page => Assert.All(page.Texts.Where(x => x.Artifact is null), x => Assert.InRange(x.Y, 20, 20 + 61 / 3.0)));
        AllOnce(pages, double.PositiveInfinity, ("S", 1), ("P", 1), ("B", 1), ("L", 20), ("M", 40));
    }

    [Fact]
    public static void NothingMovesOnAPageWhoseMarginsLeaveNoRoom()
    {
        var doc = Small(out var s);
        s.PageSetup = new PageSetup { Size = new PageSize(400, 300), Margins = new Margins(160) };
        Least(OneColumn(s), 50, "S001", VerticalAlignment.Bottom);
        Near(160 + 50 - 7.6, At(Assert.Single(Pages(doc)), "S001"), "the text at the bottom of the row");
    }

    // ---- random documents -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void WhatRowsWithALeastHeightShowIsOnThePageInRandomDocuments(bool spans)
    {
        int tall = 0;
        for (int seed = 0; seed < LongRun.Cases(400); seed++)
        {
            var (doc, labels, tallEmptyRows, height, _) = RandomDivisible(seed, spans);
            var r = new Random(seed);
            foreach (var section in doc.Sections) Align(section, top: false);
            var pages = Pages(doc);
            try { AllOnce(pages, double.PositiveInfinity, labels.ToArray(), blankPages: tallEmptyRows); }
            catch (Exception e) { throw new Exception($"document {seed}, page height {height}: {e.Message}", e); }
            string beneath = Beneath(pages);
            if (beneath.Length == 0) continue;
            // Where a cell cannot be divided its lines can pass the page, but then they do with all content at the top too.
            foreach (var section in doc.Sections) Align(section, top: true);
            Equal(Beneath(Pages(doc)), beneath, $"document {seed}, page height {height}: the lines beneath the bottom margin");

            string Beneath(List<PageContent> of) => string.Join(" ", of.SelectMany(page => page.Texts).Where(t => t.Y > height - 20 + 0.01).Select(t => t.Value));

            // Rows with content get a least height too, up to one and a half pages, and cells a place for their content.
            void Align(BlockContainer c, bool top)
            {
                foreach (var t in c.Blocks.OfType<Table>())
                    foreach (var row in t.Rows)
                    {
                        if (!top && row.Cells.Count > 0 && r.Next(3) == 0)
                        {
                            row.MinHeight = r.Next((int)(1.5 * height));
                            tallEmptyRows++;
                            if (row.MinHeight > height - 40) tall++;
                        }
                        foreach (var cell in row.Cells)
                        {
                            cell.VerticalAlignment = top ? VerticalAlignment.Top : (VerticalAlignment)r.Next(3);
                            Align(cell, top);
                        }
                    }
            }
        }
        // An eighth of the documents, as on a pull request, holds more than this too.
        True(tall > 20, $"rows with content and a least height of more than a page: {tall}");
    }
}

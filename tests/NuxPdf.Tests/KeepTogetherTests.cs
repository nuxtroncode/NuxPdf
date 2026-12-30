using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Blocks that stay on one page, and page breaks that depend on the room that is left (NUXPDF-239). A page of these documents has room for
/// 20 lines of 12 points. Every line is a label such as "K007", and a test says how many of each label are on each page.
/// </summary>
public static class KeepTogetherTests
{
    private const double LineHeight = 12, Top = 20, Bottom = Top + 20 * LineHeight;

    private static string Lines(string label, int count) => string.Join("\n", Enumerable.Range(1, count).Select(i => $"{label}{i:000}"));

    private static Document Doc(out Section section)
    {
        var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(300, Bottom + 20), Margins = new Margins(20) } };
        (doc.Styles.Normal.LineHeight, doc.Styles.Normal.SpaceAfter) = (LineHeight, 0);
        for (int level = 1; level <= 6; level++) (doc.Styles.Heading(level).SpaceBefore, doc.Styles.Heading(level).SpaceAfter, doc.Styles.Heading(level).FontSize) = (0, 0, 11);
        section = doc.AddSection();
        return doc;
    }

    private static Paragraph Text(BlockContainer to, string label, int lines) => to.AddParagraph(Lines(label, lines));

    private static Table Rows(BlockContainer to, string label, int rows, int headers = 0)
    {
        var table = to.AddTable();
        (table.CellPadding, table.Border, table.SpaceBefore, table.SpaceAfter) = (0, null, 0, 0);
        table.AddColumn();
        for (int i = 1; i <= headers; i++) table.AddHeaderRow($"H{i:000}");
        for (int i = 1; i <= rows; i++) table.AddRow($"{label}{i:000}");
        return table;
    }

    /// <summary>How many lines of each label are on each page, as "A5 K45 | K5 N1", in the order of the page.</summary>
    private static string Where(List<PageContent> pages) => string.Join(" | ", pages.Select(page =>
        string.Join(" ", page.Texts.Where(t => t.Shown.Length > 1 && char.IsLetter(t.Shown[0]) && char.IsDigit(t.Shown[1])).OrderBy(t => t.Y).GroupBy(t => t.Shown[0]).Select(g => $"{g.Key}{g.Count()}"))));

    private static string Where(Document doc) => Where(PageContent.OfAll(TestOutput.Record(doc.ToArray())));

    private static LayoutWarning Divided(Document doc) => Assert.Single(doc.Warnings, warning => warning.Kind == LayoutWarningKind.KeepTogetherDivided);
    private static void NothingSaid(Document doc) => Equal("", string.Join("; ", doc.Warnings.Select(warning => warning.Message)));

    private static byte[] Bytes(Document doc)
    {
        var pdf = doc.Render();
        pdf.Reproducible = true;
        return pdf.ToArray();
    }

    // ---- where it fits, and where it does not -----------------------------------------------------------------

    [Theory]
    [InlineData(0, 20, "B3 C15 D2 | E1")]
    [InlineData(15, 5, "A15 B3 D2 | E1")]
    [InlineData(16, 5, "A16 | B3 D2 E1")]
    [InlineData(1, 20, "A1 | B3 C15 D2 | E1")]
    [InlineData(20, 5, "A20 | B3 D2 E1")]
    public static void BlocksGoToTheNextPageAsAWholeWhereTheyDoNotFit(int above, int lines, string expected)
    {
        var doc = Doc(out var s);
        if (above > 0) Text(s, "A", above);
        var kept = s.AddKeepTogether();
        Text(kept, "B", 3);
        if (lines > 5) Text(kept, "C", lines - 5);
        Text(kept, "D", 2);
        Text(s, "E", 1);
        Equal(expected, Where(doc));
        NothingSaid(doc);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(19)]
    public static void BlocksTallerThanAPageAreLaidOutAsIfNothingHadBeenAskedAndAWarningSaysSo(int above)
    {
        Document Made(bool asked, out BlockContainer kept)
        {
            var doc = Doc(out var s);
            Text(s, "A", above);
            kept = asked ? s.AddKeepTogether() : s;
            kept.AddHeading("H001");
            Text(kept, "B", 12);
            Text(kept, "C", 8).Borders = Borders.All(PdfPen.Black(0.5));
            Rows(kept, "D", 5, headers: 1);
            Text(s, "E", 2);
            return doc;
        }
        var asked = Made(true, out var kept);
        Assert.Equal(Bytes(Made(false, out _)), Bytes(asked));
        var warning = Divided(asked);
        True(ReferenceEquals(kept, warning.Source), "the source is the container that was returned");
        // Two lines of the text have to fit beneath the heading.
        Equal(above == 19 ? 2 : 1, warning.PageNumber);
        Assert.StartsWith($"The blocks that were to stay together, which begin \"H001\", and start on page {warning.PageNumber} were divided", warning.Message);
    }

    [Fact]
    public static void WhatFitsWhereItIsIsLaidOutToTheByteAsWithoutIt()
    {
        byte[] Made(bool asked)
        {
            var doc = Doc(out var s);
            var p = Text(s, "A", 3);
            p.SpaceAfter = 7;
            var to = asked ? s.AddKeepTogether() : s;
            to.AddHeading("H001").SpaceBefore = 5;
            to.AddBullet("I001");
            to.AddBullet("I002");
            Text(to, "B", 2).SpaceAfter = 3;
            to.AddHorizontalLine();
            Rows(to, "C", 3, headers: 1);
            s.AddBullet("J001");
            return Bytes(doc);
        }
        Assert.Equal(Made(false), Made(true));
    }

    [Fact]
    public static void AListGoesOnBeforeInAndAfterTheBlocks()
    {
        var doc = Doc(out var s);
        s.AddNumbered(1, "I001");
        var kept = s.AddKeepTogether();
        kept.AddNumbered(2, "I001");
        kept.AddKeepTogether().AddNumbered(3, "I001");
        s.AddNumbered(4, "I001");
        var other = Doc(out s);
        for (int i = 1; i <= 4; i++) s.AddNumbered(i, "I001");
        Assert.Equal(Bytes(other), Bytes(doc));
    }

    [Theory]
    [InlineData(6, "A14 | B6")]   // the space under the last text may hang over the bottom
    [InlineData(5, "A14 B5")]
    [InlineData(20, "A14 | B20")]
    public static void TheSpaceUnderTheLastBlockNeedsNoRoom(int lines, string expected)
    {
        foreach (bool borders in new[] { false, true })
        {
            var doc = Doc(out var s);
            Text(s, "A", 14);
            s.AddSpacer(6);
            var last = Text(s.AddKeepTogether(), "B", lines);
            last.SpaceAfter = 30;
            if (borders) (last.Borders, last.Padding) = (new Borders { Left = PdfPen.Black(1) }, 0);
            Equal(expected, Where(doc), borders ? "with borders" : "without borders");
        }
    }

    [Fact]
    public static void SpaceBetweenTheHeadingAndTheBlocksCounts()
    {
        var doc = Doc(out var s);
        Text(s, "A", 5);
        s.AddHeading("H001");
        s.AddSpacer(LineHeight);
        var kept = s.AddKeepTogether();
        for (int i = 0; i < 19; i++) Text(kept, "B", 1);
        Equal("A5 H1 B13 | B6", Where(doc));
        Divided(doc);
    }

    [Theory]
    [InlineData(false, "K18")]
    [InlineData(true, "H1 K17")]
    public static void SpaceThatWouldBeAloneOnThePageBeforeIsLeftOut(bool heading, string expected)
    {
        var doc = Doc(out var s);
        s.AddSpacer(5 * LineHeight);
        if (heading) s.AddHeading("H001");
        var kept = s.AddKeepTogether();
        for (int i = 0; i < (heading ? 17 : 18); i++) Text(kept, "K", 1);
        Equal(expected, Where(doc));
        NothingSaid(doc);
    }

    [Theory]
    [InlineData(false, false, "K17")]
    [InlineData(true, false, "H1 K17")]
    [InlineData(false, true, "K17")]
    public static void SpaceThatWouldBeAloneAboveARowWithSuchBlocksIsLeftOut(bool heading, bool nested, string expected)
    {
        var doc = Doc(out var s);
        s.AddSpacer(5 * LineHeight);
        if (heading) s.AddHeading("H001");
        TableCell Cell(BlockContainer to)
        {
            var table = Rows(to, "", 0);
            return table.AddRow().AddCell();
        }
        var kept = (nested ? Cell(Cell(s)) : Cell(s)).AddKeepTogether();
        Text(kept, "K", 17);
        Equal(expected, Where(doc));
        NothingSaid(doc);
    }

    [Fact]
    public static void SpaceAloneInItEndsAtTheFootOfAPageAsOtherSpaceDoes()
    {
        var doc = Doc(out var s);
        Text(s, "A", 19);
        var kept = s.AddKeepTogether();
        kept.AddSpacer(2 * LineHeight);
        kept.AddSpacer(LineHeight);
        Text(s, "B", 1).PageBreakBefore = true;
        Equal("A19 | B1", Where(doc));
    }

    [Fact]
    public static void NothingInItIsNothing()
    {
        var doc = Doc(out var s);
        Text(s, "A", 20);
        s.AddKeepTogether();
        s.AddKeepTogether().AddKeepTogether();
        Equal("A20", Where(doc));
        NothingSaid(doc);
    }

    [Fact]
    public static void EachOfManyIsLookedAtForItself()
    {
        var doc = Doc(out var s);
        for (int i = 0; i < 3; i++)
        {
            Text(s.AddKeepTogether(), "A", 25);
            Text(s.AddKeepTogether(), "B", 12);
        }
        // The second A starts beneath the first B, with 3 lines, the third with 6. The last B has no room beneath its A.
        Equal("A20 | A8 B12 | A20 | A8 B12 | A19 | B12", Where(doc));
        Assert.Equal([1, 2, 4], doc.Warnings.Select(warning => warning.PageNumber));
    }

    // ---- headings ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(9, 10, "A9 H1 B10")]
    [InlineData(10, 10, "A10 | H1 B10")]
    [InlineData(5, 19, "A5 | H1 B19")]
    public static void AHeadingAboveGoesAlong(int above, int lines, string expected)
    {
        foreach (bool space in new[] { false, true })
        {
            var doc = Doc(out var s);
            Text(s, "A", above);
            s.AddHeading("H001");
            if (space) s.AddSpacer(0.001);
            var kept = s.AddKeepTogether();
            Text(kept, "B", lines / 2);
            Text(kept, "B", lines - lines / 2);
            Equal(expected, Where(doc));
            NothingSaid(doc);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public static void BlocksThatFillAPageAreDividedSoThatTheHeadingAboveIsNotAlone(int headings)
    {
        var doc = Doc(out var s);
        Text(s, "A", 5);
        for (int i = 1; i <= headings; i++) s.AddHeading($"H00{i}", i);
        var kept = s.AddKeepTogether();
        for (int i = 0; i < 20; i++) Text(kept, "B", 1);
        Equal($"A5 H{headings} B{15 - headings} | B{5 + headings}", Where(doc));
        True(ReferenceEquals(kept, Divided(doc).Source), "the source of the warning");
        Equal(1, Divided(doc).PageNumber);
    }

    [Theory]
    [InlineData(10, 5, "A10 B5 H1 C2")]
    [InlineData(13, 5, "A13 | B5 H1 C2")]  // the heading is one of the blocks, and stays with its text
    [InlineData(5, 18, "A5 | B18 H1 | C2")] // no page has room for all of it: the blocks stay together
    public static void AHeadingAtTheEndStaysWithWhatFollows(int above, int lines, string expected)
    {
        var doc = Doc(out var s);
        Text(s, "A", above);
        var kept = s.AddKeepTogether();
        Text(kept, "B", lines);
        kept.AddHeading("H001");
        Text(s, "C", 2);
        Equal(expected, Where(doc));
        NothingSaid(doc);
    }

    [Fact]
    public static void AChainOfKeptTextThatIsLongerThanAPageDoesNotDivideTheBlocksBeneathIt()
    {
        var doc = Doc(out var s);
        for (int i = 0; i < 9; i++) Text(s, "A", 3).KeepWithNext = true;
        var kept = s.AddKeepTogether();
        for (int i = 0; i < 6; i++) Text(kept, "B", 2);
        kept.AddHeading("H001");
        for (int i = 0; i < 9; i++) Text(s, "C", 3).KeepWithNext = true;
        Text(s, "D", 1);
        var pages = PageContent.OfAll(doc.ToArray());
        Equal(1, pages.Count(page => page.Texts.Any(text => text.Shown.StartsWith('B'))), $"pages with the kept blocks, in {Where(pages)}:");
        NothingSaid(doc);
    }

    // ---- what is in it -------------------------------------------------------------------------------------------

    [Fact]
    public static void APageBreakAmongTheBlocksDividesThemAndOneAtTheirStartDoesNot()
    {
        var doc = Doc(out var s);
        Text(s, "A", 3);
        var kept = s.AddKeepTogether();
        Text(kept, "B", 2);
        kept.AddPageBreak();
        Text(kept, "C", 2);
        Equal("A3 B2 | C2", Where(doc));
        Equal(1, Divided(doc).PageNumber);

        // It is divided as if nothing had been asked, also where what is above the break would fit on the next page.
        doc = Doc(out s);
        Text(s, "A", 17);
        kept = s.AddKeepTogether();
        Text(kept, "B", 5);
        kept.AddPageBreak();
        Text(kept, "C", 2);
        Equal("A17 B3 | B2 | C2", Where(doc));

        doc = Doc(out s);
        Text(s, "A", 3);
        kept = s.AddKeepTogether();
        var first = Text(kept, "B", 5);
        first.PageBreakBefore = true;
        first.AddText("\nP").AddPageNumber();
        Text(kept, "C", 14);
        Text(s, "D", 1);
        Equal("A3 | B5 P1 C14 | D1", Where(doc));
        True(PageContent.OfAll(doc.ToArray())[1].Texts.Any(text => text.Shown == "P2" || text.Shown == "2"), "the number of the page it is on");
        NothingSaid(doc);
    }

    [Theory]
    [InlineData(8, "A8 B4 C4 D4")]
    [InlineData(9, "A9 | B4 C4 D4")]
    public static void OneInAnotherStaysToo(int above, string expected)
    {
        var doc = Doc(out var s);
        Text(s, "A", above);
        var outer = s.AddKeepTogether();
        Text(outer, "B", 4);
        Text(outer.AddKeepTogether(), "C", 4);
        Text(outer, "D", 4);
        Equal(expected, Where(doc));
        NothingSaid(doc);
    }

    [Fact]
    public static void OneInAnotherThatIsTooTallStaysTogetherItself()
    {
        var doc = Doc(out var s);
        Text(s, "A", 5);
        var outer = s.AddKeepTogether();
        Text(outer, "B", 10);
        Text(outer.AddKeepTogether(), "C", 8);
        Text(outer.AddKeepTogether(), "D", 12);
        Text(outer, "E", 4);
        Equal("A5 B10 | C8 D12 | E4", Where(doc));
        True(ReferenceEquals(outer, Divided(doc).Source), "only the outer one was divided");
    }

    [Theory]
    [InlineData(10, "A10 K1 H1 R6 N2")]
    [InlineData(11, "A11 | K1 H1 R6 N2")]
    public static void ATableStaysWithItsTitleAndItsNote(int above, string expected)
    {
        var doc = Doc(out var s);
        Text(s, "A", above);
        var kept = s.AddKeepTogether();
        kept.AddHeading("K001");
        var table = Rows(kept, "R", 4, headers: 1);
        // Two rows that a cell joins at the end.
        table.AddColumn();
        var joined = table.AddRow();
        joined.AddCell("R005");
        joined.AddCell("x").RowSpan = 2;
        table.AddRow("R006");
        Text(kept, "N", 2);
        Equal(expected, Where(doc));
        NothingSaid(doc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ATableAtTheEndMayEndWithRowsThatCanBeDivided(bool joined)
    {
        var doc = Doc(out var s);
        Text(s, "A", 12);
        var table = Rows(s.AddKeepTogether(), "R", 4, headers: 1);
        table.AllowRowsToSplit = true;
        table.AddColumn();
        var last = table.AddRow();
        last.AddCell(Lines("S", joined ? 2 : 4));
        last.AddCell("x").RowSpan = joined ? 2 : 1;
        if (joined) table.AddRow(Lines("S", 2));
        Equal("A12 | H1 R4 S4", Where(doc));
        NothingSaid(doc);
    }

    [Fact]
    public static void ARowTallerThanAPageAndRowsKeptWithTheNextComeOutAsWithoutIt()
    {
        byte[] Made(bool asked)
        {
            var doc = Doc(out var s);
            Text(s, "A", 5);
            var table = Rows(asked ? s.AddKeepTogether() : s, "R", 6, headers: 2);
            table.AllowRowsToSplit = true;
            table.AddRow(Lines("T", 30)).KeepWithNext = true;
            table.AddRow("R007").KeepWithNext = true;
            table.AddRow("R008");
            Text(s, "B", 3);
            var bytes = Bytes(doc);
            Equal(asked ? 1 : 0, doc.Warnings.Count(warning => warning.Kind == LayoutWarningKind.KeepTogetherDivided));
            return bytes;
        }
        Assert.Equal(Made(false), Made(true));
    }

    [Fact]
    public static void FootnotesOfTheBlocksCount()
    {
        // A note takes 8 points above the first of them and a line each. The blocks have 10 lines and 3 notes: with 8 lines above them there is no room.
        foreach (var (above, together) in new[] { (5, true), (8, false) })
        {
            var doc = Doc(out var s);
            Text(s, "A", above);
            var kept = s.AddKeepTogether();
            for (int i = 0; i < 3; i++) Text(kept, "B", 3).AddFootnote(new Paragraph("N001") { LineHeight = 12 });
            Text(kept, "C", 1);
            Equal(together ? "A5 B9 C1 N3" : "A8 | B9 C1 N3", Where(doc));
            NothingSaid(doc);
        }
        // Without its notes all of it has room on a page.
        var tall = Doc(out var section);
        Text(section, "A", 2);
        var blocks = section.AddKeepTogether();
        for (int i = 0; i < 18; i++) Text(blocks, "B", 1).AddFootnote(i % 6 == 0 ? new Paragraph("N001") { LineHeight = 12 } : new Paragraph("n") { LineHeight = 12 });
        string where = Where(tall);
        True(where.StartsWith("A2 B", StringComparison.Ordinal), $"it starts beneath what is above it: {where}");
        Equal(1, Divided(tall).PageNumber);
    }

    [Fact]
    public static void APageNumberAndAReferenceNameThePageTheBlocksWentTo()
    {
        var doc = Doc(out var s);
        s.AddParagraph("See ").AddPageReference("terms");
        Text(s, "A", 15);
        var kept = s.AddKeepTogether();
        Text(kept, "B", 4).Bookmark = "terms";
        kept.AddParagraph("this is ").AddPageNumber();
        var cell = kept.AddTable();
        cell.AddColumn();
        cell.AddRow().AddCell().AddParagraph("in a cell ").AddPageNumber();
        var pages = PageContent.OfAll(doc.ToArray());
        Assert.Contains("See 2", string.Concat(pages[0].Texts.Select(text => text.Value)));
        string second = string.Concat(pages[1].Texts.Select(text => text.Value));
        Assert.Contains("this is 2", second);
        Assert.Contains("in a cell 2", second);
    }

    [Theory]
    [InlineData(17, 20)]  // the space above them ends at the foot of the page
    [InlineData(17, 60)]
    [InlineData(19, 20)]
    [InlineData(20, 20)]
    public static void APageNumberIsRightWhereTheBlocksBeginWithSpace(int above, double space)
    {
        var doc = Doc(out var s);
        Text(s, "A", above);
        s.AddSpacer(space);
        var kept = s.AddKeepTogether();
        kept.AddSpacer(40);
        kept.AddHorizontalLine();
        kept.AddParagraph("Signed on page ").AddPageNumber().AddText(" of ").AddPageCount();
        var pages = PageContent.OfAll(doc.ToArray());
        Equal(2, pages.Count, "pages:");
        Equal("Signed on page 2 of 2", string.Concat(pages[1].Texts.Select(text => text.Value)));
        // The space to sign in is there, as where they start a page without space above them.
        True(pages[1].Texts[0].Y > Top + 40, $"the text is at {pages[1].Texts[0].Y}");
    }

    [Theory]
    [InlineData(0, 18, 60, "K18 S1 T1")]
    [InlineData(0, 18, 5, "K18 S1 T1")]
    [InlineData(0, 12, 200, "K12 S1 T1")]
    [InlineData(5, 18, 60, "A5 | K18 S1 T1")]
    [InlineData(5, 13, 60, "A5 K13 S1 T1")]
    public static void SpaceBeneathAHeadingAtTheVeryEndRunsOverTheFootOfThePage(int above, int lines, double space, string expected)
    {
        foreach (bool heading in (bool[])[true, false])
        {
            var doc = Doc(out var s);
            if (above > 0) Text(s, "A", above);
            var kept = s.AddKeepTogether();
            Text(kept, "K", lines);
            kept.AddParagraph("S00").AddPageNumber();
            if (heading) kept.AddHeading("T001", 3);
            else kept.AddParagraph("T001").KeepWithNext = true;
            kept.AddSpacer(space);
            Equal(expected, Where(doc));
            var last = PageContent.OfAll(doc.ToArray())[^1];
            Assert.Contains(above + lines > 18 ? "S002" : "S001", string.Concat(last.Texts.Select(text => text.Value)));
            NothingSaid(doc);
        }
    }

    [Fact]
    public static void APageNumberIsRightWhereTheRestOfAFootnoteHasThePageAboveTheBlocks()
    {
        var doc = Doc(out var s);
        Text(s, "A", 1).AddFootnote(new Paragraph(Lines("N", 32)) { LineHeight = LineHeight });
        var kept = s.AddKeepTogether();
        kept.AddPageBreak();
        kept.AddParagraph("page ").AddPageNumber();
        Text(kept, "B", 9);
        var pages = PageContent.OfAll(doc.ToArray());
        Equal("A1 N18 | N14 | B9", Where(pages));
        Assert.StartsWith("page 3", string.Concat(pages[2].Texts.Select(text => text.Value)));
    }

    [Theory]
    [InlineData(3, 3, 6, 3, "A3 | B8 C3 N6 | D3")]  // a page has room for the blocks with all of their note, but not with what follows as well
    [InlineData(0, 2, 12, 1, "B8 | C2 D1 N12")]     // and here for the blocks only without the end of it: as if nothing had been asked
    public static void BlocksThatEndWithTextKeptWithTheNextHaveRoomForAllOfTheirFootnote(int above, int lines, int note, int beneath, string expected)
    {
        var doc = Doc(out var s);
        if (above > 0) Text(s, "A", above);
        var kept = s.AddKeepTogether();
        Text(kept, "B", 8);
        var last = Text(kept, "C", lines);
        last.KeepWithNext = true;
        last.AddFootnote(new Paragraph(Lines("N", note)) { LineHeight = LineHeight });
        Text(s, "D", beneath);
        Equal(expected, Where(doc));
        if (above > 0) NothingSaid(doc);
        else Divided(doc);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void BlocksThatEndWithTextKeptWithARowStayTogetherWhereTheRowHasNoRoomToStart(bool boxes)
    {
        var doc = Doc(out var s);
        var kept = s.AddKeepTogether();
        Text(kept, "A", 2);
        kept.AddParagraph("this is page ").AddPageNumber();
        Text(kept, "B", 3).KeepWithNext = true;
        BlockContainer inner = boxes ? s.AddSideBySide().AddBox() : Rows(s, "x", 0).AddRow().AddCell();
        // It starts no page there, but what is beneath it is counted for the start of the row: 15 lines that stay together.
        inner.AddPageBreak();
        var blocks = inner.AddKeepTogether();
        var first = blocks.AddKeepTogether();
        for (int i = 0; i < 3; i++) Text(first, "C", 5);
        Text(blocks.AddKeepTogether(), "D", 6);
        var pages = PageContent.OfAll(doc.ToArray());
        Equal("A2 B3 | C15 | D6", Where(pages));
        Assert.Contains("this is page 1", string.Concat(pages[0].Texts.Select(text => text.Value)));
        True(ReferenceEquals(blocks, Divided(doc).Source), "only the blocks in the row are divided");
    }

    [Fact]
    public static void BlocksThatAreDividedForAWiderPageNumberKeepTheirLastLinesWithWhatFollows()
    {
        var doc = Doc(out var s);
        for (int i = 1; i < 9; i++) { Text(s, "Z", 1); s.AddPageBreak(); }
        Text(s, "A", 1);
        var kept = s.AddKeepTogether();
        // "page 9" has room on a line and "page 10" has not, so on page 10 the blocks have a line more than the page.
        var first = kept.AddParagraph("page ").AddPageNumber().AddText("\n" + Lines("B", 18));
        first.KeepWithNext = true;
        first.RightIndent = 260 - new PdfFont(doc.Font.Regular, doc.FontSize).MeasureWidth("page 9") - 1;
        Text(kept, "C", 1).KeepWithNext = true;
        s.AddPageBreak();
        Text(s, "D", 1);
        Assert.EndsWith("Z1 | A1 | B16 | B2 C1 | D1", Where(doc));
        Equal(10, Divided(doc).PageNumber);
    }

    [Fact]
    public static void SpaceAndTextFramesAmongTheBlocks()
    {
        var doc = Doc(out var s);
        Text(s, "A", 14);
        var signature = s.AddKeepTogether();
        Text(signature, "B", 1);
        signature.AddSpacer(48);
        signature.AddTextFrame(150, 0).AddParagraph("F001");
        Text(signature, "C", 1);
        Equal("A14 B1 C1", Where(doc).Replace("F1 ", ""));
        s.Blocks.RemoveAt(0);
        s.Blocks.Insert(0, new Paragraph(Lines("A", 15)));
        var pages = PageContent.OfAll(doc.ToArray());
        Equal("A15 | B1 C1", Where(pages).Replace("F1 ", ""));
        True(pages[1].Texts.Any(text => text.Shown == "F001"), "the frame is on the page of the blocks");
        // Space without end is taller than a page.
        doc = Doc(out s);
        var endless = s.AddKeepTogether();
        Text(endless, "B", 1);
        endless.AddSpacer(double.PositiveInfinity);
        Text(endless, "C", 1);
        doc.Render();
        Divided(doc);
    }

    // ---- in a cell, a frame, a header -------------------------------------------------------------------------

    [Theory]
    [InlineData(13, 6, "A13 B6 C1")]
    [InlineData(15, 6, "A15 | B6 C1")]
    [InlineData(5, 20, "A5 | B20 | C1")]
    public static void InACellTheyGoToTheNextPageInThatCell(int above, int lines, string expected)
    {
        var doc = Doc(out var s);
        var table = Rows(s, "x", 0);
        table.AllowRowsToSplit = true;
        var cell = table.AddRow().AddCell();
        Text(cell, "A", above);
        var kept = cell.AddKeepTogether();
        for (int i = 0; i < lines / 2; i++) Text(kept, "B", 2);
        Text(cell, "C", 1);
        for (int i = 0; i < 30; i++) cell.AddParagraph("z");
        Equal(expected, Where(doc).TrimEnd(' ', '|'));
        NothingSaid(doc);
    }

    [Fact]
    public static void InACellTheyPartFromAHeadingAtTheEndOfOthersWhereThereIsNoRoomForBoth()
    {
        var doc = Doc(out var s);
        var table = Rows(s, "x", 0);
        table.AllowRowsToSplit = true;
        var cell = table.AddRow().AddCell();
        var first = cell.AddKeepTogether();
        Text(first, "A", 10);
        first.AddHeading("H001");
        Text(cell.AddKeepTogether(), "B", 15);
        Equal("A10 H1 | B15", Where(doc));
        NothingSaid(doc);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void InACellTheHeadingAboveAndTheFootnotesTakeOfTheRoom(bool heading)
    {
        var doc = Doc(out var s);
        var table = Rows(s, "x", 0);
        table.AllowRowsToSplit = true;
        var cell = table.AddRow().AddCell();
        Text(cell, "A", 5);
        if (heading) cell.AddHeading("H001");
        var kept = cell.AddKeepTogether();
        for (int i = 0; i < 20; i++) Text(kept, "B", 1);
        if (!heading) ((Paragraph)kept.Blocks[3]).AddFootnote("N001");
        // They fill a page alone, so they are divided where they are.
        string expected = heading ? "A5 H1 B14 | B6" : "A5 B13 N1 | B7";
        Equal(expected, Where(doc));
        Divided(doc);
    }

    [Fact]
    public static void InACellTheFootnotesOfWhatIsKeptAboveTakeOfTheRoomToo()
    {
        // The note takes 32 points, so 17 lines have room above it: the 4 lines that are kept with the blocks, and 13 more.
        foreach (var (lines, expected) in new[] { (13, "A6 | K4 B13 N2"), (14, "A6 K4 B7 N2 | B7") })
        {
            var doc = Doc(out var s);
            var table = Rows(s, "x", 0);
            table.AllowRowsToSplit = true;
            var cell = table.AddRow().AddCell();
            Text(cell, "A", 6);
            var above = Text(cell, "K", 4);
            above.KeepWithNext = true;
            above.AddFootnote(new Paragraph("N001\nN002") { LineHeight = 12, SpaceAfter = 0 });
            var kept = cell.AddKeepTogether();
            for (int i = 0; i < lines; i++) Text(kept, "B", 1);
            Equal(expected, Where(doc));
            if (lines == 13) NothingSaid(doc);
            else Equal(LayoutWarningKind.KeepTogetherDivided, Assert.Single(doc.Warnings).Kind);
        }
    }

    [Fact]
    public static void InACellTheWarningNamesThePageThatTheyStartOn()
    {
        var doc = Doc(out var s);
        var table = Rows(s, "x", 0, headers: 1);
        table.AllowRowsToSplit = true;
        var cell = table.AddRow().AddCell();
        for (int i = 0; i < 25; i++) Text(cell, "A", 1);
        var kept = cell.AddKeepTogether();
        // The header row leaves 19 lines of a page.
        var bordered = Text(kept, "B", 20);
        (bordered.Borders, bordered.Padding) = (new Borders { Left = PdfPen.Black(1) }, 0);
        var second = cell.AddKeepTogether();
        Rows(second, "C", 25);
        doc.ToArray();
        var warnings = doc.Warnings.Where(warning => warning.Kind == LayoutWarningKind.KeepTogetherDivided).ToList();
        True(warnings.Count == 2 && ReferenceEquals(kept, warnings[0].Source) && ReferenceEquals(second, warnings[1].Source), $"two warnings, not {warnings.Count}");
        Assert.Equal([2, 3], warnings.Select(warning => warning.PageNumber));
    }

    [Theory]
    [InlineData(12)]
    [InlineData(18)]
    public static void InACellAPageBreakThatLooksForRoomDoesNothing(int above)
    {
        Document Made(bool asked)
        {
            var doc = Doc(out var s);
            var table = Rows(s, "x", 0);
            table.AllowRowsToSplit = true;
            var cell = table.AddRow().AddCell();
            Text(cell, "A", above);
            cell.AddHeading("H001");
            if (asked) cell.AddPageBreak(unlessRoomFor: 12 * LineHeight);
            Text(cell, "B", 9);
            return doc;
        }
        Equal(Where(Made(false)), Where(Made(true)));
    }

    [Fact]
    public static void AHeaderRowIsOnManyPagesWithoutAWarning()
    {
        var doc = Doc(out var s);
        var table = Rows(s, "A", 0);
        var kept = table.AddHeaderRow().AddCell().AddKeepTogether();
        Text(kept, "H", 1);
        Text(kept, "I", 1);
        for (int i = 0; i < 30; i++) table.AddRow("A001");
        Equal("H1 I1 A18 | H1 I1 A12", Where(doc));
        NothingSaid(doc);
    }

    [Fact]
    public static void TheWarningsAreInTheOrderOfThePages()
    {
        var doc = Doc(out var s);
        var table = s.AddTable();
        (table.AllowRowsToSplit, table.CellPadding) = (true, 0);
        table.AddColumn();
        table.AddColumn();
        var row = table.AddRow();
        Text(row.AddCell(), "A", 25).AddText(" \u2623"); // a character that the font does not have, on the second page
        var kept = row.AddCell().AddKeepTogether();
        for (int i = 0; i < 25; i++) Text(kept, "B", 1);
        Assert.Equal([1, 2], PageContent.OfAll(doc.ToArray()).Select((_, i) => i + 1));
        Assert.Equal([LayoutWarningKind.KeepTogetherDivided, LayoutWarningKind.MissingCharacter], doc.Warnings.Select(warning => warning.Kind));
    }

    [Theory]
    [InlineData(false, "A16 | B2 C2 D3")]
    [InlineData(true, "A16 B2 C2 | D3")] // on the last row of a table it does nothing, as everywhere
    public static void TextKeptWithTheNextAtTheEndStaysWithWhatFollows(bool table, string expected)
    {
        var doc = Doc(out var s);
        Text(s, "A", 16);
        var kept = s.AddKeepTogether();
        Text(kept, "B", 2);
        if (table) Rows(kept, "C", 2).Rows[^1].KeepWithNext = true;
        else
        {
            var last = Text(kept, "C", 2);
            (last.KeepWithNext, last.Borders, last.Padding) = (true, new Borders { Left = PdfPen.Black(1) }, 0);
        }
        Text(s, "D", 3);
        Equal(expected, Where(doc));
        NothingSaid(doc);
    }

    [Fact]
    public static void InAFrameAHeaderAndAFooterNothingIsAsked()
    {
        var doc = Doc(out var s);
        Text(s.Header.AddKeepTogether(), "H", 1);
        s.Footer.AddPageBreak(unlessRoomFor: 500);
        Text(s.AddTextFrame(0, 0, 100).Content.AddKeepTogether(), "F", 40);
        s.AddTextFrame(100, 0, 100).Content.AddPageBreak(unlessRoomFor: 500);
        Text(s, "A", 25);
        var pages = PageContent.OfAll(doc.ToArray());
        Equal(2, pages.Count);
        // Only that the text of the frame runs off the paper.
        Equal(LayoutWarningKind.ContentClipped, Assert.Single(doc.Warnings).Kind);
    }

    [Fact]
    public static void ATableWithCarriedValuesIsRefusedInItAndGoesOnBesideIt()
    {
        Table Payments(BlockContainer to)
        {
            var table = to.AddTable();
            (table.CellPadding, table.Border, table.SpaceBefore, table.SpaceAfter) = (0, null, 0, 0);
            table.AddColumn();
            table.AddCarriedForwardRow().AddCell().AddParagraph("F").AddCarriedValue(0);
            table.AddBroughtForwardRow().AddCell().AddParagraph("G").AddCarriedValue(0);
            for (int i = 1; i <= 25; i++) table.AddRow($"R{i:000}").CarriedValues.Add($"{i}");
            return table;
        }
        var doc = Doc(out var s);
        Payments(s.AddKeepTogether());
        Assert.Contains("is in blocks that are kept together. Only a table in the text", Assert.Throws<InvalidOperationException>(() => doc.Render()).Message);

        doc = Doc(out s);
        s.AddHeading("H001");
        Payments(s);
        Text(s.AddKeepTogether(), "K", 13);
        Text(s.AddKeepTogether(), "L", 21);
        var pages = PageContent.OfAll(doc.ToArray());
        string all = string.Join(" | ", pages.Select(page => string.Concat(page.Texts.Select(text => text.Shown + " "))));
        Assert.Contains("R018 F18  | G18 R019", all);
        Equal("H1 R18 F1 | G1 R7 | K13 L7 | L14", Where(pages));
    }

    // ---- a page break that depends on the room ----------------------------------------------------------------

    [Theory]
    [InlineData(10, 120, "A10 B3")]
    [InlineData(11, 120, "A11 | B3")]
    [InlineData(0, 1000, "B3")]            // no empty page before it, whatever it asks for
    [InlineData(1, 1000, "A1 | B3")]       // more than a page is all of a page
    [InlineData(20, 0, "A20 | B3")]
    public static void APageBreakUnlessThereIsRoom(int above, double room, string expected)
    {
        var doc = Doc(out var s);
        if (above > 0) Text(s, "A", above);
        Equal(room, s.AddPageBreak(unlessRoomFor: room).UnlessRoomFor);
        Text(s, "B", 3);
        Equal(expected, Where(doc));
        NothingSaid(doc);
    }

    [Fact]
    public static void NothingFollowsAPageBreakThatNothingComesAfter()
    {
        var doc = Doc(out var s);
        Text(s, "A", 15);
        s.AddPageBreak(unlessRoomFor: 100);
        Equal(1, doc.Render().Pages.Count);
        s.AddPageBreak(unlessRoomFor: 90);
        Equal(1, doc.Render().Pages.Count, "nor where another such break is all that comes after:");
        // Nor does it do anything in a cell or beside footnotes that leave it room.
        doc = Doc(out s);
        Text(s, "A", 5).AddFootnote("note");
        var cell = Rows(s, "R", 1).Rows[0].Cells[0];
        cell.AddPageBreak(unlessRoomFor: 5000);
        Text(cell, "S", 1);
        s.AddPageBreak(unlessRoomFor: 6 * LineHeight);
        Text(s, "B", 1);
        Equal("A5 R1 S1 B1", Where(doc));
    }

    [Theory]
    [InlineData(10, 120, "A10 | H1 B3")]   // the heading goes along
    [InlineData(5, 120, "A5 H1 B3")]
    [InlineData(5, 240, "A5 H1 | B3")]     // no page has room for it with the heading
    public static void AHeadingAboveSuchAPageBreakGoesAlong(int above, double room, string expected)
    {
        var doc = Doc(out var s);
        Text(s, "A", above);
        s.AddHeading("H001");
        s.AddPageBreak(unlessRoomFor: room);
        Text(s, "B", 3);
        Equal(expected, Where(doc));
    }

    [Fact]
    public static void FootnotesOnThePageTakeOfTheRoom()
    {
        foreach (var (room, expected) in new[] { (12 * LineHeight, "A5 N1 | B1"), (10 * LineHeight, "A5 B1 N1") })
        {
            var doc = Doc(out var s);
            Text(s, "A", 5).AddFootnote(new Paragraph("N001\nN002\nN003") { LineHeight = LineHeight });
            s.AddPageBreak(unlessRoomFor: room);
            Text(s, "B", 1);
            Equal(expected, Where(doc).Replace("N3", "N1"));
        }
    }

    [Fact]
    public static void APageThatStartsWithTheRestOfAFootnoteIsNotLeftForIt()
    {
        Document Made(bool asked)
        {
            var doc = Doc(out var s);
            Text(s, "A", 13).AddFootnote(Lines("N", 25));
            if (asked) s.AddPageBreak(unlessRoomFor: 1000);
            Text(s, "B", 2);
            return doc;
        }
        Equal("A13 N7 | B2 N18", Where(Made(false)), "the note goes on beneath the text on the second page");
        Equal(Where(Made(false)), Where(Made(true)));
    }

    [Fact]
    public static void SuchABreakAmongKeptBlocksCountsOnlyWhereTheyAreDivided()
    {
        foreach (var (lines, expected) in new[] { (5, "A8 B5 C5"), (14, "A8 B12 | B2 | C14") })
        {
            var doc = Doc(out var s);
            Text(s, "A", 8);
            var kept = s.AddKeepTogether();
            Text(kept, "B", lines);
            kept.AddPageBreak(unlessRoomFor: 230);
            Text(kept, "C", lines);
            Equal(expected, Where(doc));
        }
    }

    [Fact]
    public static void ARoomThatIsNoHeightIsRefused()
    {
        var doc = Doc(out var s);
        foreach (double wrong in new[] { -1, double.NaN, double.PositiveInfinity })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => s.AddPageBreak(unlessRoomFor: wrong));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PageBreak { UnlessRoomFor = wrong });
        }
        Equal(0, s.Blocks.Count);
        s.AddPageBreak(100).UnlessRoomFor = null;
        Text(s, "A", 1);
        s.AddPageBreak();
        Equal(2, s.Blocks.Count(block => block is PageBreak));
        doc.Render();
    }

    // ---- the rest ------------------------------------------------------------------------------------------------

    [Fact]
    public static void BlocksThatHoldThemselvesAreRefused()
    {
        var doc = Doc(out var s);
        var kept = s.AddKeepTogether();
        kept.AddParagraph("text");
        kept.Blocks.Add(s.Blocks[0]);
        Assert.Contains("A group of blocks that are kept together in the text of section 1 holds itself", Assert.Throws<InvalidOperationException>(() => doc.Render()).Message);
    }

    [Fact]
    public static void HeadingsInItAreInTheContentsAndTheBookmarks()
    {
        var doc = Doc(out var s);
        s.AddTableOfContents();
        s.AddKeepTogether().AddKeepTogether().AddHeading("Terms");
        var pdf = doc.Render();
        Equal("Terms", pdf.Outline.Items[0].Title);
        Equal(2, PageContent.Of(RoundTrip(pdf).Pages[0]).Texts.Count(text => text.Shown == "Terms"), "in the contents and in the text:");
    }

    [Fact]
    public static void AnRtfFileKeepsTheLinesAndTheBlocksTogether()
    {
        var doc = Doc(out var s);
        s.AddParagraph("above");
        var kept = s.AddKeepTogether();
        kept.AddParagraph("first").Bookmark = "here";
        kept.AddSpacer(20);
        Rows(kept, "R", 2);
        kept.AddParagraph("last");
        s.AddPageBreak(unlessRoomFor: 100);
        s.AddParagraph("beneath");
        string rtf = doc.ToRtf();
        string Before(string text) => rtf[rtf.LastIndexOf("\\pard", rtf.IndexOf(text, StringComparison.Ordinal), StringComparison.Ordinal)..rtf.IndexOf(text, StringComparison.Ordinal)];
        Assert.DoesNotContain("\\keep", Before("above"));
        Assert.Contains("\\keep\\keepn", Before("first"));
        Assert.Contains("\\keep\\keepn", Before("R001"));
        Assert.Contains("\\keep\\", Before("last"));
        Assert.DoesNotContain("\\keepn", Before("last"));
        Assert.DoesNotContain("\\keep", Before("beneath"));
        Equal(3, rtf.Split("\\keep\\keepn").Length - 1 - 2, "the first paragraph, the space, and what is beneath the table:");
        Assert.DoesNotContain("\\page", rtf.Replace("\\pagebb", "").Replace("\\pageb", ""));
        Assert.Contains("bkmkstart bm_here", rtf);
    }

    /// <summary>
    /// The page has room for the blocks, but not for all lines of their footnote beneath them, which go on on the next page. The space under a heading
    /// in the middle of them is looked at without the note: the blocks were divided beneath it, and the page number was that of the page they began on.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void SpaceUnderAHeadingDoesNotDivideBlocksWhoseFootnoteGoesOn(bool heading)
    {
        for (int lines = 1; lines <= 11; lines++)
        {
            var doc = Doc(out var s);
            s.LastPageFooter.AddParagraph(Lines("L", 6));
            var kept = s.AddKeepTogether();
            Text(kept, "K", 2);
            if (heading) kept.AddHeading("T001", 3);
            else kept.AddParagraph("T001").KeepWithNext = true;
            kept.AddSpacer(12);
            kept.AddParagraph("P00").AddPageNumber();
            Text(kept, "M", lines).AddFootnote("one\ntwo\nthree");
            var pages = PageContent.OfAll(TestOutput.Record(doc.ToArray()));
            int on = pages.FindIndex(page => page.Texts.Exists(t => t.Shown == "T001"));
            Assert.Contains($"P00{on + 1}", string.Concat(pages[on].Texts.OrderBy(t => t.Y).ThenBy(t => t.X).Select(t => t.Value)));
            Assert.StartsWith($"K2 T1 P1 M{lines}", Where(pages));
            NothingDivided(doc);
        }
    }

    /// <summary>
    /// Blocks that begin and end with a heading, and blocks right beneath them that fit on a page, but not on one with all of the first (NUXPDF-268). The room
    /// that the second need with the heading right above them was taken for that of all the first blocks, so they were divided though a page holds them.
    /// </summary>
    [Theory]
    [InlineData(10, 9, true, "T1 A10 U1 | B9 C1")]
    [InlineData(10, 9, false, "T1 A10 U1 | B9 C1")]
    [InlineData(5, 9, true, "T1 A5 U1 B9 C1")]
    [InlineData(10, 18, true, "T1 A10 U1 | B18 C1")]
    public static void BlocksBeneathOthersThatBeginAndEndWithAHeadingStayTogether(int first, int second, bool endsWithHeading, string expected)
    {
        var doc = Doc(out var s);
        var one = s.AddKeepTogether();
        one.AddHeading("T001", 2);
        Text(one, "A", first);
        if (endsWithHeading) one.AddHeading("U001", 2);
        else one.AddParagraph("U001").KeepWithNext = true;
        var two = s.AddKeepTogether();
        Text(two, "B", second);
        Text(two, "C", 1);
        Equal(expected, Where(doc));
        NothingSaid(doc);
    }

    private static void NothingDivided(Document doc) => Assert.DoesNotContain(doc.Warnings, warning => warning.Kind == LayoutWarningKind.KeepTogetherDivided);
}

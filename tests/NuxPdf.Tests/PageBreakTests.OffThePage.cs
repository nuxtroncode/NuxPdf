using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Text that ran off the page or was hidden without a warning, and three smaller faults of the layout (NUXPDF-114).
/// </summary>
public static partial class PageBreakTests
{
    private static Document Paper(out Section s, double width, double height, double margin, double size)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = size };
        doc.PageSetup = new PageSetup { Size = new PageSize(width, height), Margins = new Margins(margin) };
        s = doc.AddSection();
        return doc;
    }

    private static PdfArray? Annotations(byte[] file) => PdfDocument.Open(file).Pages[0].Dictionary.GetArray("Annots");

    // ---- a paragraph with borders, or kept with the next, in a cell -------------------------------------------------

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public static void AParagraphInACellGoesOnALineToAPageWhereItsFirstLineIsTallerThanThePage(bool borders, bool keep)
    {
        // The first line is 73 points high on a page with 80, less the padding, and the second would begin at the margin.
        var doc = Paper(out var s, 302, 108, 14, 10);
        var p = OneColumn(s).AddRow().AddCell().AddParagraph();
        (p.LineSpacing, p.WidowControl, p.KeepWithNext) = (2.54, false, keep);
        if (borders) p.Borders = Borders.All(Pen);
        p.AddText("A001", new TextStyle { FontSize = 25 }).AddLineBreak().AddText("A002");
        var pages = Pages(doc);
        AllOnce(pages, 94, ("A", 2));
        Equal("A1 | A1", Where(pages, "A"));
    }

    [Theory]
    [InlineData(1, 12)]
    [InlineData(4, 12)]
    [InlineData(28, 12)]
    public static void AParagraphInACellNeverRunsWholeOverThePageBeneathAHeaderThatLeavesLessThanALine(int count, double spacer)
    {
        // The header leaves 10 points of the 260: less than a line. Without it the lines have room.
        var doc = Doc(out var s, height: 300);
        var t = OneColumn(s);
        t.AllowRowsToSplit = true;
        t.AddHeaderRow("HEAD").MinHeight = 242;
        var c = t.AddRow().AddCell();
        c.AddSpacer(spacer);
        c.AddParagraph(Lines("B", count)).Borders = Borders.All(Pen);
        AllOnce(Pages(doc), 280, ("B", count));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public static void AParagraphInACellGoesOnALineToAPageBeneathAHeaderWithoutRoom(bool borders, bool keep)
    {
        // The header leaves nothing, so the text has a third of the 260 points: 86.7, less the padding. The first line
        // needs more than that. It is on the paper, and the others have a page each or share one.
        var doc = Doc(out var s, height: 300);
        s.Header.AddParagraph(Lines("H", 40));
        var p = OneColumn(s).AddRow().AddCell().AddParagraph();
        (p.LineSpacing, p.WidowControl, p.KeepWithNext) = (1, false, keep);
        if (borders) p.Borders = Borders.All(Pen);
        p.AddText("A001", new TextStyle { FontSize = 75 }).AddLineBreak().AddText("A002", new TextStyle { FontSize = 75 }).AddLineBreak().AddText("A003").AddLineBreak().AddText("A004");
        var pages = Pages(doc);
        AllOnce(pages, 300, ("A", 4));
        Equal("A1 | A1 | A2", Where(pages, "A"));
        Equal(LayoutWarningKind.HeaderOrFooterTooTall, Assert.Single(doc.Warnings).Kind);
    }

    [Theory]
    [InlineData(2.9, 1)]
    [InlineData(3, 40)]
    public static void AParagraphInACellIsNotDividedByLinesOnPaperThatShowsNone(double height, int pages)
    {
        // A page of a line each would only be many pages: 250 pages of a table with 1,000 columns took 360 MB.
        var doc = Paper(out var s, 300, height, 0.1, 11);
        OneColumn(s).AddRow().AddCell().AddParagraph(Lines("A", 40)).Borders = Borders.All(Pen);
        Equal(pages, doc.Render().Pages.Count);
    }

    [Fact]
    public static void AParagraphInACellThatOnlyItsLastLinePassesThePaddingWithStaysWhole()
    {
        var doc = Doc(out var s, height: 300);
        var c = OneColumn(s).AddRow().AddCell();
        c.AddSpacer(245);
        c.AddParagraph(Lines("B", 20)).Borders = Borders.All(Pen);
        var pages = Pages(doc);
        AllOnce(pages, 280, ("B", 20));
        Equal("B20", Where(pages, "B"));
    }

    // ---- header rows above a row whose cell starts with space ---------------------------------------------------------

    [Fact]
    public static void HeaderRowsAreNotRepeatedWhereTheSpaceAtTheStartOfACellLeavesNoRoomForWhatFollows()
    {
        var doc = Paper(out var s, 300, 112, 20, 11);
        var t = s.AddTable();
        t.AddColumn();
        t.AddHeaderRow("HEAD\nHEAD\nHEAD");
        var c = t.AddRow().AddCell();
        c.AddParagraph("A001");
        var inner = OneColumn(c, keepRowsTogether: false);
        inner.AddRow(Lines("R", 4));
        var second = inner.AddRow().AddCell();
        second.AddSpacer(104);
        second.AddParagraph(Lines("K", 13)).KeepWithNext = true;
        AllOnce(Pages(doc), 92, ("A", 1), ("R", 4), ("K", 13));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ARowThatStartsWithSpaceStartsAPageWithoutHeaderRowsThatLeaveItsTextNoRoom(bool joined)
    {
        // The header leaves 8 points, which the padding takes. Without it 18 lines have room beneath the space.
        var doc = Doc(out var s, height: 300);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        t.AddHeaderRow("HEAD", "HEAD").MinHeight = 252;
        var row = t.AddRow();
        var c = row.AddCell();
        c.AddSpacer(12);
        c.AddParagraph(Lines("B", 30));
        row.AddCell("", 1, joined ? 2 : 1);
        if (joined) t.AddRow("");
        var pages = Pages(doc);
        AllOnce(pages, 280, [("B", 30)], 1);
        Equal(" | B18 | B12", Where(pages, "B"));
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(200)]
    public static void HeaderRowsStayAboveARowThatStartsWithSpaceWhereWhatFollowsFits(double spacer)
    {
        var doc = Doc(out var s, height: 300);
        var t = OneColumn(s, keepRowsTogether: false);
        t.AddHeaderRow("HEAD");
        var c = t.AddRow().AddCell();
        c.AddSpacer(spacer);
        c.AddParagraph(Lines("B", 60));
        var pages = Pages(doc);
        AllOnce(pages, 280, ("B", 60));
        True(pages.All(page => page.Texts.Any(x => x.Shown == "HEAD")), "each page has the header row");
    }

    // ---- a page break after a text frame alone ------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void APageBreakAfterATextFrameAloneStartsANewPage(bool before)
    {
        var doc = Doc(out var s, height: 300);
        s.AddTextFrame(0, 0, 100).Content.AddParagraph("F001");
        if (!before) s.AddPageBreak();
        s.AddParagraph("B001").PageBreakBefore = before;
        Equal("F1 | B1", Where(Pages(doc), "F", "B"));
    }

    [Fact]
    public static void APageBreakOnAnEmptyPageStillAddsNone()
    {
        var doc = Doc(out var s, height: 300);
        s.AddPageBreak();
        s.AddTextFrame(0, 0, 100).Content.AddParagraph("F001");
        s.AddPageBreak();
        s.AddPageBreak();
        s.AddParagraph("B001");
        Equal("F1 | B1", Where(Pages(doc), "F", "B"));
    }

    [Theory]
    [InlineData("nothing", "B1")]
    [InlineData("text", "F1 | B1")]
    [InlineData("background", " | B1")]
    [InlineData("border", " | B1")]
    public static void APageBreakAfterATextFrameStartsANewPageOnlyWhereTheFrameShowsSomething(string holds, string expected)
    {
        var doc = Doc(out var s, height: 300);
        var frame = s.AddTextFrame(0, 0, 100);
        if (holds == "text") frame.Content.AddParagraph("F001");
        if (holds == "background") frame.Background = PdfColor.Gray;
        if (holds == "border") frame.Border = Pen;
        s.AddPageBreak();
        s.AddParagraph("B001");
        Equal(expected, Where(Pages(doc), "F", "B"));
    }

    // ---- a column without a width that is left no room ------------------------------------------------------------------

    [Theory]
    [InlineData(234, 234, "0")]
    [InlineData(234, 225.5, "8.5")]
    public static void AColumnWithoutAWidthThatHasNoRoomForItsContentIsReported(double first, double second, string left)
    {
        var doc = Paper(out var s, 612, 300, 72, 11);
        var t = s.AddTable();
        t.AddColumn(first);
        t.AddColumn(second);
        t.AddColumn();
        t.AddRow("one", "two", "three");
        t.AddRow("one", "two", "three");
        doc.Render();
        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.ColumnWithoutRoom, warning.Kind);
        Assert.Same(t, warning.Source);
        Equal($"Column 3 of a table in the text of a section on page 1, the table that begins \"one\", has no width, and the columns that have one leave it {left} of the 468 points there are, " +
            "which is too little for its content: the content runs over the edge of the column.", warning.Message);
    }

    [Theory]
    [InlineData(234, 225, "three", 0)]  // 9 points: one between the padding, the least that content is laid out for
    [InlineData(234, 234, "", 0)]       // nothing in the column, so nothing runs over its edge
    [InlineData(400, 400, "three", 1)]  // made narrower: that warning says that nothing was left
    [InlineData(null, null, "three", 0)]
    public static void AColumnWithoutAWidthIsNotReportedOtherwise(int? first, int? second, string text, int narrower)
    {
        var doc = Paper(out var s, 612, 300, 72, 11);
        var t = s.AddTable();
        t.AddColumn(first);
        t.AddColumn(second);
        t.AddColumn();
        t.AddRow("one", "two", text);
        doc.Render();
        // That a word is cut in the column is a warning of its own: see CutWordTests.
        var others = doc.Warnings.Where(w => w.Kind != LayoutWarningKind.ColumnTooNarrow).ToList();
        Equal(narrower, others.Count);
        True(others.All(w => w.Kind == LayoutWarningKind.TableMadeNarrower), "only the table made narrower is reported");
    }

    [Fact]
    public static void AColumnWithoutRoomThatHoldsOnlyATextFrameIsNotReported()
    {
        // The frame is placed against the page, so the column has nothing that could run over its edge.
        var doc = Paper(out var s, 612, 300, 72, 11);
        var t = s.AddTable();
        t.AddColumn(234);
        t.AddColumn(234);
        t.AddColumn();
        var row = t.AddRow("one", "two");
        row.AddCell().AddTextFrame(0, 0, 100).Content.AddParagraph("F001");
        doc.Render();
        Assert.Empty(doc.Warnings);
    }

    // ---- a row with an exact height in a cell -----------------------------------------------------------------------------

    [Theory]
    [InlineData(1, VerticalAlignment.Bottom)]
    [InlineData(2, VerticalAlignment.Bottom)]
    [InlineData(1, VerticalAlignment.Top)]
    [InlineData(2, VerticalAlignment.Top)]
    public static void ARowWithAnExactHeightTallerThanThePageIsReportedInsideACellToo(int depth, VerticalAlignment align)
    {
        var doc = Doc(out var s, height: 300);
        BlockContainer around = s;
        for (int i = 0; i < depth; i++) around = OneColumn(around).AddRow().AddCell();
        var row = OneColumn(around).AddRow();
        row.Height = 450;
        row.AddCell(Lines("S", 5)).VerticalAlignment = align;
        doc.Render();
        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.RowTallerThanPage, warning.Kind);
        Assert.Same(row, warning.Source);
        Assert.Contains($"a table in a cell of another table on page 1, the row that begins \"S001 S002 S003 S004 S005\", has an exact height of 450 points and the page has room for {260 - 4 * depth},", warning.Message);
    }

    [Fact]
    public static void ARowWithAnExactHeightInsideACellIsNotReportedWhereItFitsOnTheNextPage()
    {
        var doc = Doc(out var s, height: 300);
        var c = OneColumn(s, keepRowsTogether: false).AddRow().AddCell();
        c.AddParagraph(Lines("A", 10));
        var row = OneColumn(c).AddRow();
        row.Height = 200;
        row.AddCell("B001").VerticalAlignment = VerticalAlignment.Bottom;
        AllOnce(Pages(doc), 280, ("A", 10), ("B", 1));
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void OnlyTheRowInsideACellThatPassesThePageIsReported()
    {
        var doc = Doc(out var s, height: 300);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.HeaderRowCount = 1;
        // A header row is not divided, so both rows are on this page.
        var row = t.AddRow();
        OneColumn(row.AddCell()).AddRow("A001").Height = 50;
        var tall = OneColumn(row.AddCell()).AddRow("B001");
        tall.Height = 450;
        doc.Render();
        Assert.Same(tall, Assert.Single(doc.Warnings).Source);
    }

    // ---- a bookmark that does not exist ----------------------------------------------------------------------------------------

    [Fact]
    public static void AReferenceToABookmarkThatDoesNotExistIsReportedOnceOnItsFirstPage()
    {
        var doc = Doc(out var s, height: 300);
        s.AddParagraph("A\u4E00").Bookmark = "here";
        s.AddPageBreak();
        s.AddParagraph("See ").AddPageReference("nowhere").AddInternalLink(" there", "nowhere").AddInternalLink(" here", "here");
        s.AddPageBreak();
        s.AddParagraph("B\u4E01").AddPageReference("nowhere");
        doc.Render();
        Equal("MissingCharacter 1, MissingBookmark 2, MissingCharacter 3", string.Join(", ", doc.Warnings.Select(w => $"{w.Kind} {w.PageNumber}")));
        Equal("Text on page 2 refers to the bookmark \"nowhere\", and no paragraph of the document that is shown has that bookmark, so a link to it leads nowhere and a page reference shows 0.", doc.Warnings[1].Message);
        Assert.Null(doc.Warnings[1].Source);
    }

    [Fact]
    public static void MissingBookmarksAreListedAfterTheOtherWarningsOfTheirPage()
    {
        var doc = Doc(out var s, height: 300);
        s.AddParagraph("A\u4E00").AddPageReference("one").AddPageReference("two").AddText("\u4E01");
        s.AddPageBreak();
        s.AddParagraph("B").AddPageReference("three").AddText("\u4E02").AddPageReference("one");
        s.AddPageBreak();
        s.AddParagraph("C").AddPageReference("four");
        s.AddPageBreak();
        s.AddParagraph("D\u4E03");
        doc.Render();
        Equal("1 U+4E00, 1 U+4E01, 1 one, 1 two, 2 U+4E02, 2 three, 3 four, 4 U+4E03", string.Join(", ", doc.Warnings.Select(w =>
            $"{w.PageNumber} {(w.Kind == LayoutWarningKind.MissingBookmark ? w.Message.Split('"')[1] : System.Text.RegularExpressions.Regex.Match(w.Message, "U\\+[0-9A-F]{4}").Value)}")));
    }

    [Fact]
    public static void AHeadingOfTheContentsListThatIsNotShownIsNoMissingBookmark()
    {
        // Its cell is left out, as it is empty and the cells above cover all columns. The entry shows 0 and leads
        // nowhere, but no name was given that could be missing.
        var doc = Doc(out var s, height: 300);
        s.AddTableOfContents();
        var t = s.AddTable();
        var first = t.AddRow();
        first.AddCell("one").RowSpan = 2;
        first.AddCell("two").RowSpan = 2;
        t.AddRow().AddCell().AddHeading("", 1);
        Equal("0", Pages(doc).Single().Texts.First(text => text.Shown[0] != '.').Value);
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void ManyMissingBookmarksAreAllListedInTheOrderOfThePages()
    {
        var doc = Doc(out var s, height: 300);
        for (int i = 0; i < 2000; i++) s.AddParagraph("\u4E00 ").AddPageReference($"name {i}");
        doc.Render();
        var kinds = doc.Warnings.Where(w => w.Kind == LayoutWarningKind.MissingBookmark).ToList();
        Equal(2000, kinds.Count);
        for (int i = 0; i < 2000; i++) Assert.Contains($"\"name {i}\"", kinds[i].Message);
        True(doc.Warnings.Zip(doc.Warnings.Skip(1)).All(pair => pair.First.PageNumber <= pair.Second.PageNumber), "the warnings are in the order of the pages");
    }

    [Theory]
    [InlineData("header", 0, 1)]
    [InlineData("footer", 0, 1)]
    [InlineData("header", 40, 1)]   // beneath the paper
    [InlineData("header", 10, 30)]  // on the paper, in a header that leaves the text no room
    [InlineData("footer", 10, 30)]
    public static void ABookmarkThatOnlyAHeaderOrFooterHasIsNotMissing(string place, int above, int beneath)
    {
        // The warnings of the page about the header are listed, and the reference to a name nobody has after them.
        var doc = Doc(out var s, height: 300);
        s.AddParagraph("A001 ").AddPageReference("mark").AddInternalLink(" there", "mark").AddPageReference("nowhere");
        var second = doc.AddSection();
        second.AddParagraph("B001");
        var container = place == "header" ? second.Header : second.Footer;
        if (above > 0) container.AddParagraph(Lines("H", above));
        container.AddParagraph("M001").Bookmark = "mark";
        if (above > 0) container.AddParagraph(Lines("K", beneath));
        s.AddPageBreak();
        s.AddParagraph("A002");
        var pages = Pages(doc);
        Equal(3, pages.Count);
        Equal("3", pages[0].Texts.First(t => t.Shown[0] != 'A').Value.Trim());
        Equal("MissingBookmark 1" + (above > 0 ? ", HeaderOrFooterTooTall 3" : ""), string.Join(", ", doc.Warnings.Select(w => $"{w.Kind} {w.PageNumber}")));
        Assert.Contains("\"nowhere\"", doc.Warnings[0].Message);
    }

    // ---- a line that is raised or lowered as a whole --------------------------------------------------------------------------------

    private static double[] ThreeLines(Action<Paragraph> second)
    {
        var doc = Paper(out var s, 300, 300, 20, 20);
        s.AddParagraph("A001").SpaceAfter = 0;
        var p = s.AddParagraph();
        p.SpaceAfter = 0;
        second(p);
        s.AddParagraph("C001");
        return Pages(doc).Single().Texts.Select(t => t.Y).ToArray();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void ALineThatIsRaisedOrLoweredAsAWholeStaysInItsPlace(bool raised)
    {
        // It is as high as a line of ordinary text as small as its letters, and they are where those would be.
        double[] small = ThreeLines(p => p.AddText("B001", new TextStyle { FontSize = 20 * 0.62 }));
        double[] moved = ThreeLines(p => p.AddText("B001", new TextStyle { Superscript = raised, Subscript = !raised }));
        for (int i = 0; i < 3; i++) Near(small[i], moved[i], $"line {i + 1}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void ALineThatIsRaisedOrLoweredAsAWholeStartsWhereItsLettersFitBeneathAHeaderWithoutRoom(bool raised)
    {
        // The line would pass the edge of the paper beneath the header, and starts as much higher as its letters need.
        double[] At(TextStyle style)
        {
            var doc = Paper(out var s, 300, 120, 10, 11);
            s.Header.AddParagraph(Lines("H", 20));
            s.AddParagraph().AddText("B001", style);
            return Pages(doc).Single().Texts.Where(t => t.Shown == "B001").Select(t => t.Y).ToArray();
        }
        Near(At(new TextStyle { FontSize = 80 * 0.62 })[0], At(new TextStyle { FontSize = 80, Superscript = raised, Subscript = !raised })[0], "the letters");
    }

    [Fact]
    public static void ALineOfRaisedAndLoweredTextHasRoomForBoth()
    {
        double[] small = ThreeLines(p => p.AddText("B001", new TextStyle { FontSize = 20 * 0.62 }));
        double[] both = ThreeLines(p => p.AddText("up", new TextStyle { Superscript = true }).AddText("down", new TextStyle { Subscript = true }));
        // Raised by 0.34 of the size and lowered by 0.14: 9.6 points apart, and the line is as much higher.
        Near(small[1], both[1], "the raised text");
        Near(small[1] + 9.6, both[2], "the lowered text");
        Near(small[2] + 9.6, both[3], "the line beneath");
    }

    [Fact]
    public static void RaisedTextBesideOtherTextLeavesTheLineAsItIs()
    {
        double[] plain = ThreeLines(p => p.AddText("B001"));
        double[] mixed = ThreeLines(p => p.AddText("B001").AddText("2", new TextStyle { Superscript = true }));
        Near(plain[1], mixed[1], "the text");
        Near(plain[1] - 6.8, mixed[2], "the raised text");
        Near(plain[2], mixed[3], "the line beneath");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void WhatGoesWithALineThatIsRaisedOrLoweredAsAWholeIsWhereItsLettersAre(bool raised)
    {
        // Three lines: ordinary text, the moved line with a marker, underlined text and a leader, and ordinary text.
        var doc = Paper(out var s, 300, 300, 20, 20);
        s.AddParagraph("A001").SpaceAfter = 0;
        var p = s.AddNumbered(1, "B001");
        p.SpaceAfter = 0;
        (p.TextStyle.Superscript, p.TextStyle.Subscript, p.TextStyle.Underline) = (raised, !raised, true);
        p.TabStops.Add(new TabStop(150, TabAlignment.Left, TabLeader.Dots));
        p.AddTab().AddText("B002");
        s.AddParagraph("C001");
        var page = Pages(doc).Single();
        double text = page.Texts.Single(t => t.Shown == "B001").Y, next = page.Texts.Single(t => t.Shown == "C001").Y;
        Near(text, page.Texts.Single(t => t.Shown.StartsWith('1')).Y, "the marker");
        True(page.Dots.Count > 0 && page.Dots.All(d => Math.Abs(d.Y - text) < 0.01), "the dots are beside the letters");
        // One stroke, 1.5 of its width beneath the letters, and above the ordinary line that follows.
        double stroke = Assert.Single(page.Lines).Y1;
        Near(text + 1.5 * 20 / 18, stroke, "the stroke");
        True(stroke < next - 14.4, $"the stroke at {stroke} is in its own line, above the letters of the next at {next}");
    }

    [Fact]
    public static void RaisedTextAndLoweredTextOnOneLineHaveAStrokeEach()
    {
        var doc = Paper(out var s, 300, 300, 20, 20);
        s.AddParagraph().AddText("up", new TextStyle { Superscript = true, Underline = true }).AddText("down", new TextStyle { Subscript = true, Underline = true });
        var page = Pages(doc).Single();
        Equal(2, page.Lines.Count);
        for (int i = 0; i < 2; i++) Near(page.Texts[i].Y + 1.5 * 20 / 18, page.Lines[i].Y1, $"the stroke of {page.Texts[i].Shown}");
        Near(page.Lines[0].X2, page.Lines[1].X1, "the strokes meet");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // the raised text alone is underlined: its stroke is where that of the other text would be
    public static void RaisedTextBesideOtherTextIsUnderlinedInOneStrokeBeneathTheLine(bool both)
    {
        var doc = Paper(out var s, 300, 300, 20, 20);
        s.AddParagraph().AddText("B001", new TextStyle { Underline = both }).AddText("2", new TextStyle { Superscript = true, Underline = true });
        var page = Pages(doc).Single();
        Near(page.Texts[0].Y + 1.5 * 20 / 18, Assert.Single(page.Lines).Y1, "the stroke");
    }

    // ---- a link of which nothing is shown --------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(" ")]
    [InlineData("\u200B")]
    [InlineData("\u00A0")]
    public static void ALinkOnBlankTextMakesNoAreaWithoutADescription(string text)
    {
        var doc = Doc(out var s, height: 300);
        doc.Tagged = true;
        s.AddParagraph("x").AddLink(text, "https://example.com/a").AddText("y").AddInternalLink(text, "b").AddLink("z", "https://example.com/c");
        s.AddParagraph("b").Bookmark = "b";
        var annotations = Annotations(TestOutput.Record(doc.Render().ToArray()));
        Assert.NotNull(annotations);
        var link = Assert.IsType<PdfDictionary>(Assert.Single(annotations).Resolve());
        Equal("z", link.GetText("Contents"));
        Assert.Empty(doc.Warnings);
    }
}

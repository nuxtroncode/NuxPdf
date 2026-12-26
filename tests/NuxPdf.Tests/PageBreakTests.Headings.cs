using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-205: a heading is not left without what follows it, a header row taller than the page loses no line, a
/// paragraph that starts a page shows that page's number, and endless space in a cell can be saved.
/// </summary>
public static partial class PageBreakTests
{
    // ---- endless space in a cell ------------------------------------------------------------------------------------

    [Theory]
    [InlineData("cell")]
    [InlineData("cell of a table in a cell")]
    [InlineData("cell in the header")]
    public static void EndlessSpaceInACellIsAsTallAsThePaper(string where)
    {
        // Endless space gives the pages that space as tall as the paper gives.
        string? endless = null;
        foreach (double height in new[] { double.PositiveInfinity, 792 })
        {
            var doc = Doc(out var s);
            s.AddParagraph("A001");
            var cell = (where == "cell in the header" ? s.Header.AddTable() : s.AddTable()).AddRow().AddCell("C001");
            if (where == "cell of a table in a cell") cell.AddTable().AddRow().AddCell("C002").AddSpacer(height);
            else cell.AddSpacer(height);
            s.AddParagraph("N001");
            string shown = string.Join(" | ", Pages(doc).Select(page => page.AllText));
            True(shown.Contains("C001") && shown.Contains("N001"), $"{where}: {shown}");
            Equal(endless ??= shown, shown, where + ":");
            True(doc.ToRtf().Contains("C001"), "the RTF file has the cell");
        }
    }

    [Fact]
    public static void EndlessSpaceInACellIsAsTallAsThePaperOfItsSection()
    {
        // The document's paper is 792 points high and the section's 500. In a page header nothing is divided, so
        // the text after the space is as far beneath the text before it as the space is tall.
        var doc = Doc(out var first);
        first.AddParagraph("A001");
        var s = doc.AddSection();
        s.PageSetup = new PageSetup { Size = new PageSize(300, 500), Margins = new Margins(20) };
        var cell = s.Header.AddTable().AddRow().AddCell("C001");
        cell.AddSpacer(double.PositiveInfinity);
        cell.AddParagraph("C002");
        s.AddParagraph("N001");
        var texts = Pages(doc)[1].Texts;
        double apart = texts.Single(t => t.Shown == "C002").Y - texts.Single(t => t.Shown == "C001").Y;
        True(apart is > 500 and < 530, $"the two lines are {apart} points apart");
    }

    // ---- the page number of a paragraph that starts a page ---------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AParagraphThatStartsAPageShowsTheNumberOfThatPage(bool tagged)
    {
        var doc = Doc(out var s);
        doc.Tagged = tagged;
        s.AddTableOfContents();
        s.AddParagraph("First");
        var heading = s.AddHeading("Chapter on page ").AddPageNumber().AddText(" of ").AddPageCount();
        heading.PageBreakBefore = true;
        // Nine pages on: the number gets a second digit, on the page that has it.
        for (int i = 0; i < 8; i++)
        {
            s.AddPageBreak();
            s.AddParagraph("Between");
        }
        var paragraph = s.AddParagraph("Paragraph on page ").AddPageNumber();
        paragraph.PageBreakBefore = true;
        var pages = Pages(doc);
        Equal(11, pages.Count);
        True(pages[0].AllText.StartsWith("Chapter on page 2 of 11"), "the contents entry: " + pages[0].AllText);
        Equal("Chapter on page 2 of 11", pages[1].AllText);
        Equal("Paragraph on page 11", pages[10].AllText);
    }

    // ---- header rows taller than the page ---------------------------------------------------------------------------

    [Theory]
    [InlineData(120, 1, false)]
    [InlineData(60, 1, false)]
    [InlineData(60, 2, false)]
    [InlineData(120, 1, true)]
    public static void HeaderRowsTallerThanThePageAreDividedAndLoseNoLine(int lines, int headerRows, bool inCell)
    {
        var doc = Doc(out var s);
        var table = inCell ? s.AddTable().AddRow().AddCell().AddTable() : s.AddTable();
        for (int h = 0; h < headerRows; h++) table.AddHeaderRow(Lines("H" + h, lines), "Second");
        for (int r = 1; r <= 3; r++) table.AddRow($"R{r:000}", "x");
        var pages = Pages(doc);
        var labels = Enumerable.Range(0, headerRows).Select(h => ("H" + h, lines)).Append(("R", 3)).ToArray();
        AllOnce(pages, Bottom, labels);
        Equal(0, doc.Warnings.Count);
        // The first row follows the last line of the header on its page.
        Equal(pages.FindIndex(page => page.Texts.Any(t => t.Shown == $"H{headerRows - 1}{lines:000}")), pages.FindIndex(page => page.Texts.Any(t => t.Shown == "R001")));
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(1, 45)]
    [InlineData(120, 30)]
    [InlineData(120, 45)]
    public static void ATableFromObjectsWithALineUnderEachRowKeepsItsHeadingItsHeaderAndItsTotal(int headerLines, int above)
    {
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", above));
        s.AddHeading("HEAD1", 1);
        s.AddSpacer(8);
        var table = s.AddTable<int>(System.Globalization.CultureInfo.InvariantCulture);
        table.RowBorder = Pen;
        table.AddColumn(Lines("H", headerLines), n => $"R{n:000}");
        table.AddSpanningRow("S001").KeepWithNext = true;
        table.AddRows(Enumerable.Range(1, 70));
        table.AddTotalRow("T001");
        var pages = Pages(doc);
        int PageOf(string text) => pages.FindIndex(page => page.Texts.Any(t => t.Shown == text));
        // A header that fits is repeated on each page of the table; one that holds more than a page is there once, whole.
        if (headerLines > 1) AllOnce(pages, Bottom, ("A", above), ("H", headerLines), ("S", 1), ("R", 70), ("T", 1));
        else AllOnce(pages, Bottom, ("A", above), ("S", 1), ("R", 70), ("T", 1));
        Equal(PageOf("H001"), PageOf("HEAD1"), "the page of the heading, which is that of the start of the table:");
        Equal(PageOf("R001"), PageOf("S001"), "the page of the row across the table, which is that of the row after it:");
        Equal(PageOf("R070"), PageOf("T001"), "the page of the total, which is that of the row above it:");
        if (headerLines > 1) Equal(PageOf($"H{headerLines:000}"), PageOf("S001"), "the page where the header ends, which is that of the row after it:");
        // The lines beneath the rows that are not header rows: there, and none beneath the page.
        var lines = pages.SelectMany(page => page.Lines).Where(line => line.IsHorizontal).ToList();
        True(lines.Count >= 72, $"{lines.Count} lines beneath 72 rows");
        True(lines.All(line => line.Y1 <= Bottom + 0.5), "a line is beneath the bottom margin");
        Equal(0, doc.Warnings.Count);
    }

    [Fact]
    public static void DividedHeaderRowsStayWithTheRowBeneathThem()
    {
        // Two header rows, the first of more lines than a page holds. Where it ends at the foot of a page, the
        // second does not stay there alone: it is on the page of the first row of the table.
        int divided = 0;
        for (int lines = 47; lines <= 110; lines++)
        {
            var doc = Doc(out var s);
            var table = s.AddTable();
            table.AddHeaderRow(Lines("H", lines));
            table.AddHeaderRow("G001");
            table.AddRow(Lines("R", 5));
            var pages = Pages(doc);
            AllOnce(pages, Bottom, ("H", lines), ("G", 1), ("R", 5));
            // Rows that fit on a page are not divided, and are repeated.
            if (pages[0].Texts.Count(t => t.Shown.StartsWith('H')) == lines) continue;
            divided++;
            True(pages.Single(page => page.Texts.Any(t => t.Shown == "G001")).Texts.Any(t => t.Shown == "R001"), $"a header of {lines} lines: {Where(pages, "H", "G", "R")}");
        }
        True(divided > 50, $"{divided} headers were divided");
    }

    [Fact]
    public static void HeaderRowsWithAnExactHeightStayHeaderRows()
    {
        // A row with an exact height shows what the height has room for, on each page, whatever it holds.
        var doc = Doc(out var s);
        var table = s.AddTable();
        table.AddHeaderRow(Lines("H", 60)).Height = 100;
        for (int r = 1; r <= 60; r++) table.AddRow($"R{r:000}");
        var pages = Pages(doc);
        True(pages.Count > 1, "pages:");
        foreach (var page in pages) True(page.Texts.Any(t => t.Shown == "H001"), "the header row is repeated on each page");
    }

    [Fact]
    public static void HeaderRowsInAPageHeaderAreNotDivided()
    {
        // In the header of a page nothing is divided. Header rows there that hold more than a page are rows as any
        // other, also in a section after one whose pages gave a room: the row beneath them is where it is beneath
        // rows that are no header rows.
        var shown = new List<string>();
        foreach (bool headerRow in new[] { false, true })
        {
            var doc = Doc(out var first);
            first.AddParagraph("A001");
            var s = doc.AddSection();
            var outer = s.Header.AddTable();
            outer.AllowRowsToSplit = true;
            var table = outer.AddRow().AddCell().AddTable();
            if (headerRow) table.AddHeaderRow(Lines("H", 60)); else table.AddRow(Lines("H", 60));
            table.AddRow("R001");
            s.AddParagraph("N001");
            var pages = Pages(doc);
            shown.Add($"{pages.Count} pages, {doc.Warnings.Count} warnings: " + string.Join(" ", pages[1].Texts.Select(t => $"{t.Shown}@{t.Y:0.0}")));
        }
        Equal(shown[0], shown[1]);
    }

    [Fact]
    public static void HeaderRowsThatFitOnAPageAreRepeatedAsBefore()
    {
        var doc = Doc(out var s);
        var table = s.AddTable();
        table.AddHeaderRow(Lines("H", 40));
        for (int r = 1; r <= 20; r++) table.AddRow($"R{r:000}");
        var pages = Pages(doc);
        Equal(4, pages.Count);
        foreach (var page in pages) Equal(40, page.Texts.Count(t => t.Shown.StartsWith('H')));
    }

    // ---- a heading with blank space, a rule or a frame beneath it --------------------------------------------------

    private static void Between(BlockContainer c, string between)
    {
        switch (between)
        {
            case "spacer": c.AddSpacer(8); break;
            case "two spacers": c.AddSpacer(8); c.AddSpacer(8); break;
            case "frame": c.AddTextFrame(300, 10, 100).AddParagraph("FRAME"); break;
            case "rule": c.AddHorizontalLine(); break;
            case "empty paragraph": c.AddParagraph(""); break;
            case "spacer and rule": c.AddSpacer(4); c.AddHorizontalLine(); c.AddSpacer(4); break;
        }
    }

    [Theory]
    [InlineData("spacer", false, false)]
    [InlineData("two spacers", false, false)]
    [InlineData("frame", false, false)]
    [InlineData("rule", false, false)]
    [InlineData("empty paragraph", false, false)]
    [InlineData("spacer and rule", false, false)]
    [InlineData("spacer", true, false)]
    [InlineData("spacer", false, true)]
    [InlineData("rule", false, true)]
    [InlineData("empty paragraph", false, true)]
    public static void AHeadingStaysWithItsTextAcrossWhatShowsNothing(string between, bool table, bool inCell)
    {
        // The heading at each place near the foot of a page: it is on the page where what follows it starts.
        for (int fill = 38; fill < 52; fill++)
            for (int tail = 0; tail < 12; tail += 3)
            {
                var doc = Doc(out var s);
                BlockContainer c = s;
                if (inCell)
                {
                    var outer = s.AddTable();
                    outer.AllowRowsToSplit = true;
                    c = outer.AddRow().AddCell();
                }
                c.AddParagraph(Lines("A", fill));
                if (tail > 0) c.AddSpacer(tail);
                c.AddHeading("HEAD", 1);
                Between(c, between);
                if (table)
                {
                    var t = c.AddTable();
                    t.AddHeaderRow("Column");
                    for (int r = 1; r < 5; r++) t.AddRow($"N{r:000}");
                }
                else c.AddParagraph(Lines("N", 6));
                var pages = Pages(doc);
                int head = pages.FindIndex(page => page.Texts.Any(t => t.Shown == "HEAD")), next = pages.FindIndex(page => page.Texts.Any(t => t.Shown == "N001"));
                True(head == next && head >= 0, $"{fill} lines and {tail} points above: the heading is on page {head + 1} and what follows it starts on page {next + 1}");
                True(pages.Count <= 2, $"{fill} lines and {tail} points above: {pages.Count} pages");
                AllOnce(pages, Bottom, ("A", fill), ("N", table ? 4 : 6));
            }
    }

    [Theory]
    [InlineData("spacer")]
    [InlineData("rule")]
    public static void WhatIsCarriedStaysBeneathAHeadingThatCannotBeKept(string between)
    {
        // The heading, the space and a row nearly as tall as the page have no page together: the row starts the next
        // page, at its top as without the space or rule, which stays beneath the heading and does not go there with it.
        double? top = null;
        foreach (string what in new[] { "nothing", between })
        {
            var doc = Doc(out var s);
            s.AddParagraph("A001");
            s.AddHeading("HEAD", 1);
            Between(s, what);
            s.AddTable().AddRow("R001").Height = 630;
            var pages = Pages(doc);
            Equal(2, pages.Count);
            Equal("A001 HEAD", pages[0].AllText);
            Near(top ??= pages[1].Texts.Single().Y, pages[1].Texts.Single().Y, $"where the row is on page 2 after {what}:");
            Equal(what == "rule" ? 1 : 0, pages[0].Lines.Count, $"rules on page 1 with {what}:");
            Equal(0, doc.Warnings.Count);
        }
    }

    [Theory]
    [InlineData(160, "A46 | HEAD1 N6")]
    [InlineData(164, "A46 HEAD1 | N6")]
    public static void SpaceOfMoreThanAQuarterOfAPageIsNotCarried(double space, string expected)
    {
        // A page has room for 648 points. Space of more than 162 parts a heading from what follows, as it did.
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 46));
        s.AddHeading("HEAD1", 1);
        s.AddSpacer(space);
        s.AddParagraph(Lines("N", 6));
        Equal(expected, Where(Pages(doc), "A", "HEAD", "N"));
        Equal(space <= 162 ? 2 : 1, doc.ToRtf().Split("\\keepn").Length - 1, "paragraphs kept with the next in RTF");
    }

    [Theory]
    [InlineData("the end")]
    [InlineData("a page break")]
    [InlineData("PageBreakBefore")]
    [InlineData("a row that needs the page")]
    [InlineData("a picture with a width")]
    public static void BlankSpaceThatNothingFollowsMovesNoHeading(string after)
    {
        // Space after a heading with nothing after it that it could be carried to: the heading is where it is
        // without being kept, and the document has no page more.
        foreach (double space in new[] { 8.0, 40 })
            for (int fill = 40; fill <= 48; fill++)
            {
                var where = new List<string>();
                foreach (bool kept in new[] { false, true })
                {
                    var doc = Doc(out var s);
                    s.AddParagraph(Lines("A", fill));
                    s.AddHeading("HEAD1", 1).KeepWithNext = kept;
                    s.AddSpacer(space);
                    switch (after)
                    {
                        case "a page break": s.AddPageBreak(); s.AddParagraph("N001"); break;
                        case "PageBreakBefore": s.AddParagraph("N001").PageBreakBefore = true; break;
                        case "a row that needs the page": s.AddTable().AddRow("N001").Height = 640; break;
                        case "a picture with a width": s.AddImage(Photo, 468); s.AddParagraph("N001"); break;
                    }
                    where.Add(Where(Pages(doc), "A", "HEAD", "N"));
                }
                Equal(where[0], where[1], $"{space} points before {after}, {fill} lines above:");
            }
    }

    [Theory]
    [InlineData("nothing", 0, false, 2)]
    [InlineData("nothing", 14, false, 2)]
    [InlineData("nothing", 20, false, 2)]
    [InlineData("spacer", 0, false, 2)]
    [InlineData("spacer", 30, false, 2)]
    [InlineData("rule", 0, false, 2)]
    [InlineData("empty paragraph", 0, false, 2)]
    [InlineData("empty paragraph", 0, false, 1)]
    [InlineData("spacer of 12", 0, false, 0)]
    [InlineData("nothing", 0, true, 2)]
    [InlineData("spacer", 0, true, 2)]
    public static void AChainOfKeptTextLongerThanAPageFillsItsPages(string between, int margin, bool inCell, int level)
    {
        // Sixty headings, each kept with the next: no page holds them all. They fill the pages as paragraphs that
        // are not kept do, and only the last heading goes to the page of the text after it.
        var counts = new List<int>();
        foreach (bool kept in new[] { false, true })
        {
            var doc = Doc(out var s);
            s.PageSetup = new PageSetup { Margins = new Margins(72, 72, 72 + margin, 72) };
            BlockContainer c = s;
            if (inCell)
            {
                var outer = s.AddTable();
                outer.AllowRowsToSplit = true;
                c = outer.AddRow().AddCell();
            }
            c.AddParagraph(Lines("A", 10));
            for (int i = 1; i <= 60; i++)
            {
                (level == 0 ? c.AddParagraph($"HD{i:000}") : c.AddHeading($"HD{i:000}", level)).KeepWithNext = kept;
                if (between == "spacer of 12") c.AddSpacer(12);
                else Between(c, between);
            }
            c.AddParagraph(Lines("N", 6));
            var pages = Pages(doc);
            string where = Where(pages, "A", "HD", "N");
            counts.Add(pages.Count);
            AllOnce(pages, Bottom, ("A", 10), ("HD", 60), ("N", 6));
            if (!kept) continue;
            True(pages.Count <= counts[0] + 1, $"{pages.Count} pages, and {counts[0]} without keeping: {where}");
            True(where.StartsWith("A10 HD"), where);
            int last = pages.FindIndex(page => page.Texts.Any(t => t.Shown == "HD060"));
            True(pages[last].Texts.Any(t => t.Shown == "N001"), $"the last heading is on the page of the text after it: {where}");
            // Every page before the last heading's is full: it holds as many headings as the second page, or one fewer.
            int full = pages[1].Texts.Count(t => t.Shown.StartsWith("HD"));
            True(last > 1 && full >= 10, where);
            for (int n = 2; n < last; n++) True(pages[n].Texts.Count(t => t.Shown.StartsWith("HD")) >= full - 1, $"page {n + 1} is filled: {where}");
        }
    }

    [Theory]
    [InlineData("text", true, false, false, 10)]
    [InlineData("text", true, false, false, 0)]
    [InlineData("text", true, false, false, 30)]
    [InlineData("text", false, false, false, 10)]
    [InlineData("text", true, true, false, 10)]
    [InlineData("text", false, true, false, 0)]
    [InlineData("text", true, false, true, 10)]
    [InlineData("text", true, true, true, 0)]
    [InlineData("table", true, false, false, 20)]
    [InlineData("table", false, true, false, 0)]
    [InlineData("picture", true, false, false, 10)]
    [InlineData("picture", false, false, true, 0)]
    [InlineData("text in a cell", true, false, false, 10)]
    [InlineData("text in a cell", false, true, false, 0)]
    public static void HeadingsThatFitOnAPageOnlyWithoutWhatFollowsFillTheirPages(string after, bool spacers, bool a4, bool furniture, int above)
    {
        // From 10 to 24 headings, each kept with the next. Some of these runs fit on one page, but not with the
        // first lines of what follows: such a run cannot be on one page with that either, so it fills its pages as a
        // longer one does, and no heading is alone on a page. The last heading is on the page of what follows.
        for (int count = 10; count <= 24; count++)
        {
            var pageCounts = new List<int>();
            foreach (bool kept in new[] { false, true })
            {
                var doc = Doc(out var s);
                if (a4) s.PageSetup = new PageSetup { Size = PageSize.A4 };
                if (furniture)
                {
                    s.Header.AddParagraph("TOP");
                    s.Footer.AddParagraph("FOOT");
                }
                BlockContainer c = s;
                if (after == "text in a cell")
                {
                    var outer = s.AddTable();
                    outer.AllowRowsToSplit = true;
                    c = outer.AddRow().AddCell();
                }
                if (above > 0) c.AddParagraph(Lines("A", above));
                for (int i = 1; i <= count; i++)
                {
                    c.AddHeading($"HD{i:000}", 2).KeepWithNext = kept;
                    if (spacers) c.AddSpacer(6);
                }
                switch (after)
                {
                    case "table":
                        var t = c.AddTable();
                        t.AddHeaderRow("TH001");
                        for (int r = 1; r <= 5; r++) t.AddRow($"N{r:000}");
                        break;
                    case "picture":
                        c.AddImage(PdfImage.FromFile(Asset("logo.png")), 100);
                        break;
                    default: c.AddParagraph(Lines("N", 6)); break;
                }
                var pages = Pages(doc);
                pageCounts.Add(pages.Count);
                if (!kept) continue;
                string where = $"{count} headings: " + Where(pages, "A", "HD", "TH", "N");
                True(pages.Count <= pageCounts[0] + 1, $"{pages.Count} pages, and {pageCounts[0]} without keeping; {where}");
                int last = pages.FindIndex(page => page.Texts.Any(text => text.Shown == $"HD{count:000}"));
                True(after == "picture" ? pages[last].Pictures.Count == 1 : pages[last].Texts.Any(text => text.Shown == "N001"), $"the last heading is with what follows it; {where}");
                foreach (var page in pages)
                {
                    var shown = page.Texts.Where(text => text.Artifact is null).ToList();
                    True(shown.Count != 1 || page.Pictures.Count > 0 || !shown[0].Shown.StartsWith("HD"), $"a heading is alone on a page; {where}");
                }
            }
        }
    }

    [Theory]
    [InlineData("a row that needs the page", true)]
    [InlineData("a row that needs the page", false)]
    [InlineData("a picture that needs the page", true)]
    [InlineData("a kept paragraph and a row that have no page together", true)]
    public static void AFewHeadingsBeforeWhatNeedsThePageStayTogether(string after, bool spacers)
    {
        // Three headings fit on a page many times over. What follows them fits on a page too, but not with the
        // last heading: that makes no long chain of them, and they are not parted at the foot of a page.
        for (int fill = 38; fill <= 47; fill++)
        {
            var doc = Doc(out var s);
            s.AddParagraph(Lines("A", fill));
            for (int i = 1; i <= 3; i++)
            {
                s.AddHeading($"HD{i:000}", 2);
                if (spacers) s.AddSpacer(6);
            }
            // A paragraph of 36 lines fits on a page with the headings, but not with the row of 200 points after it.
            bool paragraph = after.StartsWith("a kept paragraph");
            if (paragraph) Kept(s, "K", 36);
            if (after == "a picture that needs the page") s.AddImage(Photo, 468);
            else s.AddTable().AddRow("N001").Height = paragraph ? 200 : 640;
            var pages = Pages(doc);
            string where = $"{fill} lines above: {Where(pages, "A", "HD", "K", "N")}";
            True(pages.Count(page => page.Texts.Any(text => text.Shown.StartsWith("HD"))) == 1, where);
            if (paragraph) True(pages.Single(page => page.Texts.Any(text => text.Shown == "K001")).Texts.Any(text => text.Shown == "HD003"), where);
        }
    }

    [Theory]
    [InlineData("nothing", 0, 7)]
    [InlineData("nothing", 10, 7)]
    [InlineData("a page break", 0, 7)]
    [InlineData("a picture that needs the page", 0, 7)]
    [InlineData("a picture that needs the page", 0, 0)]
    public static void HeadingsALittleLongerThanAPageWithNothingToStayWithFillTheirPages(string after, int above, double space)
    {
        // The first heading is not alone on a page with the others on the next: the first page is filled.
        for (int count = 15; count <= 19; count++)
        {
            var doc = Doc(out var s);
            if (above > 0) s.AddParagraph(Lines("A", above));
            for (int i = 1; i <= count; i++)
            {
                s.AddHeading($"HD{i:000}", 2);
                if (space > 0) s.AddSpacer(space);
            }
            if (after == "a page break") { s.AddPageBreak(); s.AddParagraph("N001"); }
            if (after == "a picture that needs the page") s.AddImage(Photo, 468);
            var pages = Pages(doc);
            string where = $"{count} headings: " + Where(pages, "A", "HD", "N");
            // A run that fits on a page is on one page, whole. A longer one starts where the text above it ends.
            var each = pages.Select(page => page.Texts.Count(text => text.Shown.StartsWith("HD"))).ToList();
            True(each.Contains(count) || each[0] >= 5, where);
            AllOnce(pages, Bottom, new[] { ("HD", count) }, blankPages: after == "a picture that needs the page" ? 1 : 0);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void WhatFollowsEndlessSpaceInACellStartsTheNextPage(bool twoCells)
    {
        // Endless space ends the page of its cell, as it ends the page in the text of a section.
        var doc = Doc(out var s);
        s.AddParagraph("A001");
        var row = s.AddTable().AddRow();
        var cell = row.AddCell();
        cell.AddSpacer(double.PositiveInfinity);
        cell.AddParagraph("C001");
        if (twoCells) row.AddCell("D001");
        s.AddParagraph("N001");
        var pages = Pages(doc);
        Equal(twoCells ? "A001 D001 | C001 N001" : "A001 | C001 N001", string.Join(" | ", pages.Select(page => page.AllText)));
        True(pages[1].Texts.Single(t => t.Shown == "C001").Y < 100, "the text is at the top of its page");
        // The part of the row with the space reaches the bottom margin: so do the lines around its cells.
        Near(Bottom, pages[0].Lines.Max(line => Math.Max(line.Y1, line.Y2)), "where the lines of the first part of the row end:");
    }

    [Fact]
    public static void RtfKeepsBlankSpaceAndARuleAfterAHeadingWithTheNext()
    {
        var doc = Doc(out var s);
        s.AddHeading("HEAD", 1);
        s.AddSpacer(8);
        s.AddHorizontalLine();
        s.AddParagraph("N001");
        s.AddSpacer(8);
        s.AddHorizontalLine();
        string rtf = doc.ToRtf();
        // The heading, and the space and the rule that follow it; not those that follow the plain paragraph.
        Equal(3, rtf.Split("\\keepn").Length - 1, rtf);
    }

    [Theory]
    [InlineData("rule, spacer", 3)]
    [InlineData("empty paragraph", 2)]
    [InlineData("empty paragraph, rule", 3)]
    [InlineData("text, spacer", 1)]
    public static void RtfKeepsWhatFollowsARuleOrAnEmptyParagraphAfterAHeading(string between, int kept)
    {
        var doc = Doc(out var s);
        s.AddHeading("HEAD", 1);
        foreach (string what in between.Split(", "))
            switch (what)
            {
                case "rule": s.AddHorizontalLine(); break;
                case "spacer": s.AddSpacer(8); break;
                case "empty paragraph": s.AddParagraph(""); break;
                case "text": s.AddParagraph("B001"); break;
            }
        s.AddParagraph("N001");
        s.AddParagraph("");
        string rtf = doc.ToRtf();
        Equal(kept, rtf.Split("\\keepn").Length - 1, rtf);
    }

    // ---- a heading above a picture that needs the page ---------------------------------------------------------------

    /// <summary>An upright photo of 3 by 4 that states no resolution: at its own size it is wider than any page here.</summary>
    private static readonly PdfImage Photo = PdfImage.FromBytes(HostileFiles.PngOfZeros(630, 840, 0, 8));

    private static Document PhotoDoc(bool landscape, out Section s) => landscape ? Doc(out s, height: 612, width: 792) : Doc(out s);

    /// <summary>The page each text is on, and the one picture of the document with its page.</summary>
    private static (PageContent.Picture Picture, int Page, List<PageContent> Pages) PictureOf(Document doc)
    {
        var pages = Pages(doc);
        int page = pages.FindIndex(p => p.Pictures.Count > 0);
        return (Assert.Single(pages.SelectMany(p => p.Pictures)), page, pages);
    }

    [Theory]
    [InlineData("heading", false)]
    [InlineData("heading", true)]
    [InlineData("two headings", false)]
    [InlineData("two headings", true)]
    [InlineData("heading and caption", false)]
    [InlineData("heading, space and rule", true)]
    [InlineData("header row", true)]
    [InlineData("heading in the cell", true)]
    public static void APictureWithoutAWidthLeavesRoomForWhatIsKeptAboveIt(string above, bool landscape)
    {
        var alone = PhotoDoc(landscape, out var only);
        only.AddImage(Photo);
        double full = PictureOf(alone).Picture.Area.Height, bottom = landscape ? 612 - 20 : Bottom;

        var doc = PhotoDoc(landscape, out var s);
        s.AddParagraph("A001");
        switch (above)
        {
            case "header row":
                var t = s.AddTable();
                t.AddHeaderRow("HEAD");
                t.AddRow().AddCell().AddImage(Photo);
                for (int r = 2; r <= 3; r++) t.AddRow().AddCell($"R{r:000}");
                break;
            case "heading in the cell":
                var cell = s.AddTable().AddRow().AddCell();
                cell.AddHeading("HEAD", 2);
                cell.AddImage(Photo);
                break;
            default:
                s.AddHeading("HEAD", 1);
                if (above == "two headings") s.AddHeading("HEAD2", 2);
                if (above == "heading and caption") s.AddParagraph("HEAD2 caption").KeepWithNext = true;
                if (above == "heading, space and rule") Between(s, "spacer and rule");
                s.AddImage(Photo);
                break;
        }
        s.AddParagraph("N001");
        var (picture, page, pages) = PictureOf(doc);
        var shown = pages.Select(p => p.AllText).ToList();
        True(pages[page].Texts.Any(t => t.Shown == "HEAD"), $"the picture is on page {page + 1}, with its heading: {string.Join(" | ", shown)}");
        if (above != "header row") Equal(1, shown.Count(text => text.Contains("HEAD")), $"pages with a heading: {string.Join(" | ", shown)}");
        True(picture.Area.Bottom <= bottom + 0.01, $"the picture ends at {picture.Area.Bottom}, above the bottom margin at {bottom}");
        True(picture.Area.Height < full - 1 && picture.Area.Height >= 0.75 * full - 0.01, $"the picture is {picture.Area.Height} high; alone it is {full}");
        Near(0.75, picture.Area.Width / picture.Area.Height, "the shape of the picture");
        Equal(0, doc.Warnings.Count);
        // The header row is repeated above the rows that follow the picture, on the next page.
        if (above == "header row") Equal("HEAD R002 R003 N001", pages[page + 1].AllText);
        // An RTF file keeps the size that the width gives. In a cell that width is another.
        if (above is not ("header row" or "heading in the cell")) Equal(Assert.Single(System.Text.RegularExpressions.Regex.Matches(alone.ToRtf(), @"\\picwgoal\d+\\pichgoal\d+")).Value,
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(doc.ToRtf(), @"\\picwgoal\d+\\pichgoal\d+")).Value);
    }

    [Theory]
    [InlineData(9, true)]
    [InlineData(11, false)]
    public static void APictureIsNotMadeSmallerThan36Points(double above, bool smaller)
    {
        // A page with room for 46 points: the picture is 46 high. Beneath a kept line of 9 points it has 37, and of
        // 11 points 35, which is three quarters of it and more, but less than 36: it keeps its size.
        double? alone = null;
        foreach (bool kept in new[] { false, true })
        {
            var doc = Doc(out var s, height: 86);
            if (kept)
            {
                var p = s.AddParagraph("HEAD");
                (p.KeepWithNext, p.LineHeight, p.SpaceAfter, p.SpaceBefore) = (true, above, 0, 0);
            }
            var image = s.AddImage(Photo);
            (image.SpaceBefore, image.SpaceAfter) = (0, 0);
            var (picture, page, pages) = PictureOf(doc);
            if (!kept) Near(46, (alone = picture.Area.Height).Value, "the height of the picture alone:");
            else if (smaller) Near(46 - above, picture.Area.Height, "the height of the picture beneath the line:");
            else Near(alone!.Value, picture.Area.Height, "the height of the picture beneath the line:");
            if (kept) Equal(smaller ? 0 : 1, page);
        }
    }

    [Fact]
    public static void APictureInAPageHeaderKeepsItsSizeBeneathAHeading()
    {
        // The second section's header is laid out when the first has given its pages a room.
        (double Width, double Height) alone = default;
        foreach (bool heading in new[] { false, true })
        {
            var doc = Doc(out var first);
            first.AddParagraph("A001");
            var s = doc.AddSection();
            if (heading) s.Header.AddHeading("HEAD", 1);
            s.Header.AddImage(Photo);
            s.AddParagraph("N001");
            var picture = Pages(doc)[1].Pictures.Single();
            if (!heading) alone = (picture.Area.Width, picture.Area.Height);
            Near(alone.Width, picture.Area.Width, "the width of the picture in the header:");
            Near(alone.Height, picture.Area.Height, "the height of the picture in the header:");
        }
    }

    [Theory]
    [InlineData("a width")]
    [InlineData("an endless width")]
    [InlineData("too much above")]
    [InlineData("a small picture")]
    public static void APictureKeepsItsSizeWhere(string what)
    {
        // The size the picture has alone on a page, and with a heading above it.
        (double Width, double Height) alone = default;
        foreach (bool heading in new[] { false, true })
        {
            var doc = Doc(out var s);
            if (heading) s.AddHeading("HEAD", 1);
            // More than a quarter of the picture would have to go for these lines.
            if (heading && what == "too much above") s.AddParagraph(Lines("HEAD", 14)).KeepWithNext = true;
            _ = what switch
            {
                "a width" => s.AddImage(Photo, 468),
                "an endless width" => s.AddImage(Photo, double.PositiveInfinity),
                "a small picture" => s.AddImage(PdfImage.FromFile(Asset("logo.png"))),
                _ => s.AddImage(Photo),
            };
            var (picture, page, pages) = PictureOf(doc);
            if (!heading) alone = (picture.Area.Width, picture.Area.Height);
            Near(alone.Width, picture.Area.Width, $"{what}: the width of the picture");
            Near(alone.Height, picture.Area.Height, $"{what}: the height of the picture");
            // A small picture is on the page of its heading; the others need the page, and the heading stays where it was.
            if (heading) Equal(what == "a small picture" ? 0 : 1, page);
        }
    }
}

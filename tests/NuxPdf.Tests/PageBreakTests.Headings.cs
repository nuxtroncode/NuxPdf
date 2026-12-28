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

    // ---- a heading above text that is itself kept with more than a page holds (NUXPDF-221, 223) ----------------------

    /// <summary>What a heading with kept text stands in: the text of a section, a cell that may be divided, or a cell of a table in one.</summary>
    private static BlockContainer Within(Section s, string where)
    {
        BlockContainer c = s;
        for (int depth = where switch { "section" => 0, "cell" => 1, _ => 2 }; depth > 0; depth--)
        {
            var t = c.AddTable();
            t.AllowRowsToSplit = true;
            c = t.AddRow().AddCell();
        }
        return c;
    }

    [Theory]
    [InlineData("section", 1, false, false, "text")]
    [InlineData("section", 1, false, true, "table")]
    [InlineData("section", 1, true, false, "picture")]
    [InlineData("section", 2, false, false, "code")]
    [InlineData("section", 2, true, true, "field")]
    [InlineData("cell", 1, false, false, "text")]
    [InlineData("cell", 1, true, true, "table")]
    [InlineData("cell", 1, false, false, "picture")]
    [InlineData("cell", 2, false, true, "code")]
    [InlineData("cell", 2, true, false, "field")]
    [InlineData("cell in a cell", 1, false, false, "text")]
    [InlineData("cell in a cell", 2, true, true, "text")]
    public static void AHeadingHasTheStartOfItsTextWhereThatIsKeptWithMoreThanAPageHolds(string where, int headings, bool between, bool borders, string after)
    {
        // The text fits on a page with the start of what follows it, but not beneath the headings too.
        int lines = after == "field" ? 46 : 48;
        for (int above = 0; above <= 50; above++)
        {
            var doc = Doc(out var s);
            var c = Within(s, where);
            if (above > 0) c.AddParagraph(Lines("A", above));
            for (int i = 1; i <= headings; i++) c.AddHeading($"HD{i:000}", 1);
            if (between) c.AddHorizontalLine();
            var text = c.AddParagraph(Lines("K", lines));
            text.KeepWithNext = true;
            if (borders) text.Borders = Borders.All(Pen);
            switch (after)
            {
                case "table": c.AddTable().AddRow("N001"); break;
                case "picture": c.AddImage(PdfImage.FromFile(Asset("logo.png")), 20); break;
                case "code": c.AddQrCode("N001", 20); break;
                case "field": c.AddTextField("name").Label = "N001"; break;
                default: c.AddParagraph("N001"); break;
            }
            c.AddParagraph(Lines("Z", 3));
            var pages = Pages(doc);
            int PageOf(string shown) => pages.FindIndex(page => page.Texts.Any(t => t.Shown == shown));
            string found = $"{above} lines above: {Where(pages, "A", "HD", "K", "N", "Z")}";
            for (int i = 1; i <= headings; i++) True(PageOf($"HD{i:000}") == PageOf("K001") && PageOf("K001") == PageOf("K002"), found);
            // The end of the text is with what follows it, and no more pages are taken than the text needs.
            if (after is "text" or "table" or "field") True(PageOf($"K{lines - 1:000}") == PageOf("N001") && PageOf($"K{lines:000}") == PageOf("N001"), found);
            if (after == "picture") True(pages[PageOf($"K{lines:000}")].Pictures.Count == 1, found);
            True(pages.Count <= (above < 35 ? 2 : 3), found);
            AllOnce(pages, Bottom, ("A", above), ("HD", headings), ("K", lines), ("Z", 3));
        }
    }

    [Theory]
    [InlineData("section")]
    [InlineData("cell")]
    public static void EachHeadingOfALongChainHasTheStartOfItsText(string where)
    {
        // Nothing here is without KeepWithNext but the last paragraph, and all of it is longer than a page.
        for (int above = 0; above <= 50; above++)
        {
            var doc = Doc(out var s);
            var c = Within(s, where);
            if (above > 0) c.AddParagraph(Lines("A", above));
            for (int i = 1; i <= 12; i++)
            {
                c.AddHeading($"HD{i:000}", 2);
                c.AddParagraph($"K{i:000}").KeepWithNext = true;
                if (i % 3 == 0) c.AddParagraph(Lines($"L{i:00}", 9)).KeepWithNext = true;
            }
            c.AddParagraph("N001");
            var pages = Pages(doc);
            string found = $"{above} lines above: {Where(pages, "A", "HD", "K", "L", "N")}";
            foreach (var page in pages)
                for (int i = 1; i <= 12; i++) Equal(page.Texts.Any(t => t.Shown == $"HD{i:000}"), page.Texts.Any(t => t.Shown == $"K{i:000}"), found);
            AllOnce(pages, Bottom, ("A", above), ("HD", 12), ("K", 12), ("N", 1));
        }
    }

    [Theory]
    [InlineData("section", false)]
    [InlineData("section", true)]
    [InlineData("cell", false)]
    [InlineData("cell", true)]
    public static void AHeadingWithSpaceBeneathItHasTheStartOfKeptTextThatIsTallerThanAPage(string where, bool kept)
    {
        // The paragraph above the heading can be kept with it too: then the chain starts there, and is divided where a page ends.
        for (int above = 0; above <= 50; above++)
        {
            var doc = Doc(out var s);
            var c = Within(s, where);
            if (above > 0) c.AddParagraph(Lines("A", above)).KeepWithNext = kept;
            c.AddHeading("HD001", 2);
            c.AddSpacer(6);
            c.AddParagraph(Lines("K", 70)).KeepWithNext = true;
            c.AddParagraph("N001");
            var pages = Pages(doc);
            string found = $"{above} lines above: {Where(pages, "A", "HD", "K", "N")}";
            True(pages.Single(page => page.AllText.Contains("HD001")).AllText.Contains("K001"), found);
            AllOnce(pages, Bottom, ("A", above), ("HD", 1), ("K", 70), ("N", 1));
        }
    }

    [Theory]
    [InlineData("section", 0, 600)]
    [InlineData("section", 10, 612)]
    [InlineData("cell", 0, 600)]
    public static void AShortTextStaysWithItsHeadingAndNotWithWhatNeedsThePage(string where, double space, double height)
    {
        // The two lines and the row fit on a page, but not with the heading; the second time only without the space above the lines.
        for (int above = 0; above <= 50; above++)
        {
            var doc = Doc(out var s);
            var c = Within(s, where);
            if (above > 0) c.AddParagraph(Lines("A", above));
            c.AddHeading("HD001", 1);
            var text = c.AddParagraph(Lines("K", 2));
            text.KeepWithNext = true;
            text.SpaceBefore = space;
            c.AddTable().AddRow("N001").Height = height;
            var pages = Pages(doc);
            string found = $"{above} lines above: {Where(pages, "A", "HD", "K", "N")}";
            True(pages.Any(page => page.AllText.Contains("HD001 K001 K002")), found);
            AllOnce(pages, Bottom, ("A", above), ("HD", 1), ("K", 2), ("N", 1));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public static void AHeadingHasTheStartOfItsTextWhereOnlyTheSpaceInTheRowBeneathMakesTheChainTooLong(int headings)
    {
        // The row starts with blank space, and needs room for its first line beneath that too.
        for (int kept = 40; kept <= 52; kept++)
        {
            for (int above = 0; above <= 50; above += 5)
            {
                var doc = Doc(out var s);
                if (above > 0) s.AddParagraph(Lines("A", above));
                for (int i = 1; i <= headings; i++) s.AddHeading($"HD{i:000}", i);
                s.AddParagraph(Lines("K", kept)).KeepWithNext = true;
                var table = s.AddTable();
                table.AllowRowsToSplit = true;
                var cell = table.AddRow().AddCell();
                cell.AddSpacer(20);
                cell.AddParagraph(Lines("N", 60));
                var pages = Pages(doc);
                string found = $"{kept} kept lines, {above} lines above: {Where(pages, "A", "HD", "K", "N")}";
                True(pages.Any(page => page.AllText.Contains($"HD{headings:000} K001 K002")), found);
                True(headings == 1 || pages.Any(page => page.AllText.Contains("HD001 HD002")), found);
                AllOnce(pages, Bottom, ("A", above), ("HD", headings), ("K", kept), ("N", 60));
            }
        }
    }

    [Theory]
    [InlineData("section")]
    [InlineData("cell")]
    public static void OfMoreHeadingsThanAPageHoldsTheLastHasTheStartOfItsKeptText(string where)
    {
        // The others fill their pages, as they do above text that is not kept with the next.
        for (int above = 0; above <= 50; above += 2)
        {
            var doc = Doc(out var s);
            var c = Within(s, where);
            if (above > 0) c.AddParagraph(Lines("A", above));
            for (int i = 1; i <= 40; i++) c.AddHeading($"HD{i:000}", 2);
            c.AddParagraph(Lines("K", 48)).KeepWithNext = true;
            c.AddParagraph("N001");
            var pages = Pages(doc);
            string found = $"{above} lines above: {Where(pages, "A", "HD", "K", "N")}";
            int last = pages.FindIndex(page => page.Texts.Any(t => t.Shown == "HD040"));
            True(pages[last].Texts.Any(t => t.Shown == "K002"), found);
            int full = pages.Max(page => page.Texts.Count(t => t.Shown.StartsWith("HD")));
            int first = pages.FindIndex(page => page.Texts.Any(t => t.Shown == "HD001"));
            for (int n = first + 1; n < last; n++) True(pages[n].Texts.Count(t => t.Shown.StartsWith("HD")) >= full - 1, $"page {n + 1} is filled; {found}");
            AllOnce(pages, Bottom, ("A", above), ("HD", 40), ("K", 48), ("N", 1));
        }
    }

    [Theory]
    [InlineData("section")]
    [InlineData("cell")]
    public static void HeadingsThatEndALongChainStayTogetherWithWhatFollows(string where)
    {
        for (int above = 0; above <= 50; above++)
        {
            var doc = Doc(out var s);
            var c = Within(s, where);
            if (above > 0) c.AddParagraph(Lines("A", above));
            for (int i = 1; i <= 80; i++) c.AddParagraph($"K{i:000}").KeepWithNext = true;
            for (int i = 1; i <= 3; i++) c.AddHeading($"HD{i:000}", 2);
            c.AddParagraph(Lines("N", 3));
            var pages = Pages(doc);
            True(pages.Any(page => page.AllText.Contains("HD001 HD002 HD003 N001")), $"{above} lines above: {Where(pages, "A", "K", "HD", "N")}");
            AllOnce(pages, Bottom, ("A", above), ("K", 80), ("HD", 3), ("N", 3));
        }
    }

    [Fact]
    public static void HeadingsThatEndALongChainStayWithARowThatStartsWithSpace()
    {
        // The row needs room for its first line beneath the space too: the headings do not stay behind without it.
        for (int above = 0; above <= 50; above++)
        {
            var doc = Doc(out var s);
            if (above > 0) s.AddParagraph(Lines("A", above));
            for (int i = 1; i <= 80; i++) s.AddParagraph($"K{i:000}").KeepWithNext = true;
            for (int i = 1; i <= 2; i++) s.AddHeading($"HD{i:000}", 2);
            var table = s.AddTable();
            table.AllowRowsToSplit = true;
            var row = table.AddRow();
            row.AddCell(Lines("M", 60));
            var cell = row.AddCell();
            cell.AddSpacer(20);
            cell.AddParagraph(Lines("N", 60));
            var pages = Pages(doc);
            string found = $"{above} lines above: {Where(pages, "A", "K", "HD", "M", "N")}";
            var page = pages.Single(page => page.AllText.Contains("HD001"));
            True(page.AllText.Contains("HD002") && page.AllText.Contains("M001") && page.AllText.Contains("N001"), found);
            AllOnce(pages, Bottom, ("A", above), ("K", 80), ("HD", 2), ("M", 60), ("N", 60));
        }
    }

    [Fact]
    public static void HeadingsStayTogetherBeneathTextThatFollowsMoreHeadingsThanAPageHolds()
    {
        // Only of the first forty no page holds all.
        for (int above = 1; above <= 50; above++)
        {
            var doc = Doc(out var s);
            for (int i = 1; i <= 40; i++) s.AddHeading($"G{i:000}", 2);
            s.AddParagraph("B001").KeepWithNext = true;
            s.AddParagraph(Lines("A", above)).KeepWithNext = true;
            s.AddHeading("HD001", 1);
            s.AddHeading("HD002", 2);
            s.AddParagraph(Lines("K", 48)).KeepWithNext = true;
            s.AddParagraph("N001");
            var pages = Pages(doc);
            True(pages.Any(page => page.AllText.Contains("HD001 HD002 K001 K002")), $"{above} lines above: {Where(pages, "G", "B", "A", "HD", "K", "N")}");
            AllOnce(pages, Bottom, ("G", 40), ("B", 1), ("A", above), ("HD", 2), ("K", 48), ("N", 1));
        }
    }

    [Fact]
    public static void SpaceBeneathALineOfKeptTextDoesNotMoveItsHeading()
    {
        // Where the line fits, the space beneath it may end with the page.
        int OnFirstPage(double space) => Enumerable.Range(20, 31).Count(above =>
        {
            var doc = Doc(out var s);
            s.AddParagraph(Lines("A", above));
            s.AddHeading("HD001", 2);
            var line = s.AddParagraph("K001");
            line.KeepWithNext = true;
            line.SpaceAfter = space;
            s.AddParagraph(Lines("L", 48)).KeepWithNext = true;
            s.AddParagraph("N001");
            var pages = Pages(doc);
            True(pages.Any(page => page.AllText.Contains("HD001 K001")), $"{above} lines above: {Where(pages, "A", "HD", "K", "L", "N")}");
            return pages[0].AllText.Contains("HD001");
        });
        Equal(OnFirstPage(0), OnFirstPage(60));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public static void AHeadingWhoseTextFillsThePageBeneathItLeavesNoPageHalfEmpty(int level)
    {
        // All of it moves to the next page only where it fits there. Text that is divided in any case starts on the first.
        for (int kept = 44; kept <= 52; kept++)
        {
            var doc = Doc(out var s);
            s.AddParagraph(Lines("A", 10));
            s.AddHeading("HD001", level);
            s.AddParagraph(Lines("K", kept)).KeepWithNext = true;
            s.AddParagraph(Lines("N", 3));
            var pages = Pages(doc);
            string found = $"{kept} kept lines: {Where(pages, "A", "HD", "K", "N")}";
            True(pages.Count == 2, found);
            True(pages[0].AllText.Contains("HD001 K001 K002") || pages[1].AllText.Contains("HD001 K001") && pages[1].AllText.Contains("N003"), found);
            AllOnce(pages, Bottom, ("A", 10), ("HD", 1), ("K", kept), ("N", 3));
        }
    }

    // ---- kept text of almost a page beneath a line that is kept with it (NUXPDF-225) ---------------------------------

    [Theory]
    [InlineData(1, false, "text")]
    [InlineData(1, true, "text")]
    [InlineData(1, false, "table")]
    [InlineData(3, false, "text")]
    [InlineData(6, false, "text")]
    public static void KeptTextOfAnyLengthIsOnThePageOfTheLineAboveItAndEndsWithWhatFollows(int kept, bool borders, string after)
    {
        // One length after the other, past that of a page: at some the text and what follows it fit on a page only without the lines above.
        for (int lines = 36; lines <= 60; lines++)
        {
            foreach (int above in new[] { 0, 1, 10, 47 })
            {
                // Text that no page holds together with what follows it does not take lines that end their page over with it.
                if (kept == 3 && above == 47 && lines > 49) continue;
                var doc = Doc(out var s);
                if (above > 0) s.AddParagraph(Lines("A", above));
                s.AddParagraph(Lines("P", kept)).KeepWithNext = true;
                var text = s.AddParagraph(Lines("K", lines));
                text.KeepWithNext = true;
                if (borders) text.Borders = Borders.All(Pen);
                if (after == "table") s.AddTable().AddRow("N001"); else s.AddParagraph("N001");
                s.AddParagraph(Lines("Z", 3));
                var pages = Pages(doc);
                string found = $"{lines} kept lines, {above} lines above: {Where(pages, "A", "P", "K", "N", "Z")}";
                True(pages.Any(page => page.AllText.Contains($"P{kept:000} K001 K002")), found);
                True(pages.Any(page => page.AllText.Contains($"K{lines - 1:000} K{lines:000} N001")), found);
                AllOnce(pages, Bottom, ("A", above), ("P", kept), ("K", lines), ("N", 1), ("Z", 3));
            }
        }
    }

    [Fact]
    public static void KeptTextOfAlmostAPageStaysWholeWhereTheTextAboveItSendsItsLastLinesOver()
    {
        for (int above = 0; above <= 50; above++)
        {
            var doc = Doc(out var s);
            if (above > 0) s.AddParagraph(Lines("A", above));
            s.AddParagraph(Lines("P", 6)).KeepWithNext = true;
            s.AddParagraph(Lines("K", 45)).KeepWithNext = true;
            s.AddParagraph("N001");
            var pages = Pages(doc);
            True(pages.Any(page => page.AllText.Contains($"P005 P006 {string.Join(" ", Lines("K", 45).Split('\n'))} N001")), $"{above} lines above: {Where(pages, "A", "P", "K", "N")}");
            AllOnce(pages, Bottom, ("A", above), ("P", 6), ("K", 45), ("N", 1));
        }
    }

    [Fact]
    public static void TheLineAboveKeptTextOfAlmostAPageGoesOnWithItWhereTheNoteOfItsFirstLineHasNoRoom()
    {
        // The line and the first two lines of the text have room beneath 45 to 47 lines, but not with the three lines of the note too.
        for (int above = 43; above <= 48; above++)
        {
            var doc = Doc(out var s);
            s.AddParagraph(Lines("A", above));
            s.AddParagraph("P001").KeepWithNext = true;
            var text = s.AddParagraph("K001");
            text.AddFootnote(Lines("F", 3));
            text.AddText("\n" + string.Join("\n", Lines("K", 44).Split('\n').Skip(1)));
            text.KeepWithNext = true;
            s.AddTable().AddRow("N001").Height = 792 - 2 * 72 - 44 * 13.1;
            var pages = Pages(doc);
            string found = $"{above} lines above: {Where(pages, "A", "P", "K", "F", "N")}";
            var page = pages.Single(page => page.Texts.Any(t => t.Shown == "P001"));
            True(page.Texts.Any(t => t.Shown == "K001") && page.Texts.Any(t => t.Shown == "K002"), "the line is on the page where the text starts: " + found);
            True(page.Texts.Any(t => t.Shown == "F001") && page.Texts.Any(t => t.Shown == "F003"), "the note is on the page of its mark: " + found);
            True(pages.Any(page => page.AllText.Contains("K043 K044 N001")), found);
            Equal(0, doc.Warnings.Count, found);
            AllOnce(pages, Bottom, ("A", above), ("P", 1), ("K", 44), ("F", 3), ("N", 1));
        }
    }

    [Fact]
    public static void ShortKeptTextStaysWithItsHeadingInACellWhereWhatFollowsItLeavesNoRoomForBoth()
    {
        // A picture of almost a page has room for the line that is kept with it, but not for the heading above that too.
        for (int above = 0; above <= 50; above++)
        {
            var doc = Doc(out var s);
            var c = Within(s, "cell");
            if (above > 0) c.AddParagraph(Lines("A", above));
            c.AddHeading("HD001", 2);
            c.AddParagraph("K001").KeepWithNext = true;
            c.AddTable().AddRow("N001").Height = 600;
            var pages = Pages(doc);
            string found = $"{above} lines above: {Where(pages, "A", "HD", "K", "N")}";
            var page = pages.Single(page => page.AllText.Contains("HD001"));
            True(page.AllText.Contains("HD001 K001"), found);
            if (above is > 0 and <= 46) True(page.AllText.Contains("A001"), "beneath the text, and not on a page of their own: " + found);
            AllOnce(pages, Bottom, ("A", above), ("HD", 1), ("K", 1), ("N", 1));
        }
    }

    [Fact]
    public static void OnlyKeptTextOfMoreThanThreeQuartersOfAPageIsDividedForTheLineAboveIt()
    {
        // The row has a page with the text, but not with the line above that too.
        for (int lines = 24; lines <= 46; lines++)
        {
            var doc = Doc(out var s);
            s.AddParagraph(Lines("A", 10));
            s.AddParagraph("P001").KeepWithNext = true;
            s.AddParagraph(Lines("K", lines)).KeepWithNext = true;
            s.AddTable().AddRow("N001").Height = 792 - 2 * 72 - lines * 13.1;
            var pages = Pages(doc);
            string found = $"{lines} kept lines: {Where(pages, "A", "P", "K", "N")}";
            string text = string.Join(" ", Lines("K", lines).Split('\n'));
            if (lines < 38) True(pages.Any(page => page.AllText.Contains(text + " N001")), found);
            else True(pages.Any(page => page.AllText.Contains("P001 K001 K002")) && pages.Any(page => page.AllText.Contains($"K{lines - 1:000} K{lines:000} N001")), found);
            AllOnce(pages, Bottom, ("A", 10), ("P", 1), ("K", lines), ("N", 1));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void KeptTextOfAlmostAPageStaysWithWhatFollowsBeneathALineThatIsItselfKeptFromAbove(bool heading)
    {
        // Of such a chain only the last text stays with what follows it, and the line stays with the one above it.
        for (int lines = 47; lines <= 49; lines++)
            for (int above = 0; above <= 50; above++)
            {
                var doc = Doc(out var s);
                if (above > 0) s.AddParagraph(Lines("A", above));
                if (heading) s.AddHeading("Q001", 2); else s.AddParagraph("Q001").KeepWithNext = true;
                s.AddParagraph(Lines("P", 50 - lines)).KeepWithNext = true;
                s.AddParagraph(Lines("K", lines)).KeepWithNext = true;
                s.AddParagraph("N001");
                var pages = Pages(doc);
                string found = $"{lines} kept lines, {above} lines above: {Where(pages, "A", "Q", "P", "K", "N")}";
                if (heading) True(pages.Any(page => page.AllText.Contains("Q001 P001")), found);
                True(pages.Any(page => page.AllText.Contains(string.Join(" ", Lines("K", lines).Split('\n')) + " N001")), found);
                AllOnce(pages, Bottom, ("A", above), ("Q", 1), ("P", 50 - lines), ("K", lines), ("N", 1));
            }
    }

    [Fact]
    public static void AHeadingOfAlmostAPageIsNotDividedForTheLineAboveIt()
    {
        for (int lines = 40; lines <= 49; lines++)
        {
            var doc = Doc(out var s);
            s.AddParagraph(Lines("A", 10));
            s.AddParagraph("P001").KeepWithNext = true;
            var heading = s.AddParagraph(Lines("K", lines));
            heading.OutlineLevel = 2;
            heading.KeepWithNext = true;
            s.AddParagraph("N001");
            var pages = Pages(doc);
            True(pages.Any(page => page.AllText.Contains(string.Join(" ", Lines("K", lines).Split('\n')) + " N001")), $"{lines} lines: {Where(pages, "A", "P", "K", "N")}");
            AllOnce(pages, Bottom, ("A", 10), ("P", 1), ("K", lines), ("N", 1));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public static void AHeadingAndItsKeptTextStayTogetherWhereWhatFollowsNeedsThePage(int texts)
    {
        // Not even the last lines of the text have room above the row: nothing is won by dividing it.
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 40));
        s.AddHeading("HD001", 1);
        for (int i = 1; i <= texts; i++) s.AddParagraph(Lines($"K{i}", 10)).KeepWithNext = true;
        s.AddTable().AddRow("N001").Height = 640;
        Equal(texts == 1 ? "A40 | HD1 K110 | N1" : "A40 | HD1 K110 K210 | N1", Where(Pages(doc), "A", "HD", "K1", "K2", "N"));
    }

    [Fact]
    public static void KeptTextWithoutAHeadingMovesToTheNextPageWithTheParagraphAboveIt()
    {
        // The same lengths beneath a heading start on the first page.
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 10));
        s.AddParagraph("P001").KeepWithNext = true;
        s.AddParagraph(Lines("K", 49)).KeepWithNext = true;
        s.AddParagraph(Lines("N", 3));
        Equal("A10 | P1 K47 | K2 N3", Where(Pages(doc), "A", "P", "K", "N"));
    }

    [Fact]
    public static void AHeadingInACellHasTwoLinesOfItsTextOrNone()
    {
        // The text has borders, and is divided between its lines.
        for (int above = 30; above <= 50; above++)
        {
            var doc = Doc(out var s);
            var c = Within(s, "cell");
            c.AddParagraph(Lines("A", above));
            c.AddHeading("HD001", 1);
            c.AddParagraph(Lines("K", 10)).Borders = Borders.All(Pen);
            var pages = Pages(doc);
            string found = $"{above} lines above: {Where(pages, "A", "HD", "K")}";
            True(pages.Any(page => page.AllText.Contains("HD001 K001 K002")), found);
            AllOnce(pages, Bottom, ("A", above), ("HD", 1), ("K", 10));
        }
    }

    [Fact]
    public static void AHeadingAboveATableIsNotPartedFromItByTheHeadingsThatACellStartsWith()
    {
        // The 17 headings and the start of their text fit on a page, but not beneath the heading of the table.
        for (int above = 0; above <= 50; above++)
        {
            var doc = Doc(out var s);
            if (above > 0) s.AddParagraph(Lines("A", above));
            s.AddHeading("TOP", 1);
            var cell = Within(s, "cell");
            for (int i = 1; i <= 17; i++) cell.AddHeading($"HD{i:000}", 2);
            cell.AddParagraph(Lines("K", 48)).KeepWithNext = true;
            cell.AddParagraph("N001");
            var pages = Pages(doc);
            string found = $"{above} lines above: {Where(pages, "A", "HD", "K", "N")}";
            True(pages.Any(page => page.AllText.Contains("TOP HD001")), found);
            True(pages.Any(page => page.AllText.Contains("HD017 K001")), found);
            AllOnce(pages, Bottom, ("A", above), ("HD", 17), ("K", 48), ("N", 1));
        }
    }

    [Fact]
    public static void HeadingsInACellOfJoinedRowsLeaveNoPageWithNothingButTheRuleAboveThem()
    {
        // The headings start their cell but for the rule.
        var doc = Doc(out var s, height: 243, width: 439);
        doc.FontSize = 9;
        s.AddParagraph("A001");
        var outer = s.AddTable();
        outer.AllowRowsToSplit = true;
        var row = outer.AddRow();
        row.AddCell(Lines("U", 50));
        var t = row.AddCell().AddTable();
        t.AllowRowsToSplit = true;
        var cell = t.AddRow().AddCell("", 1, 2);
        cell.AddHorizontalLine();
        for (int i = 1; i <= 4; i++) cell.AddHeading($"HD{i:000}", i % 2 + 1);
        cell.AddParagraph(Lines("K", 3));
        t.AddRow();
        var pages = Pages(doc);
        Equal("A1 HD3 | HD1 K3", string.Join(" | ", Where(pages, "A", "HD", "K").Split(" | ").Take(2)));
        AllOnce(pages, 243 - 20, ("A", 1), ("HD", 4), ("K", 3), ("U", 50));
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

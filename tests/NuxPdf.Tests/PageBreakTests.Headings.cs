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
}

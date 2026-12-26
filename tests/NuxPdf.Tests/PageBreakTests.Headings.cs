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
}

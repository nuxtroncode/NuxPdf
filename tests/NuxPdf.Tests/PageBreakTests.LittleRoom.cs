using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Rare faults on pages with little room, and links in lines of an exact height (NUXPDF-140).
/// </summary>
public static partial class PageBreakTests
{
    // ---- a table in a cell, beneath something that can be on a page without it ------------------------------------

    [Theory]
    [InlineData("nothing", 4, 14)]
    [InlineData("spacer", 4, 14)]
    [InlineData("spacer", 4, 26)]
    [InlineData("spacer", 8, 30)]
    [InlineData("spacer", 8, 42)]
    [InlineData("table", 4, 22)]
    [InlineData("table", 8, 34)]
    [InlineData("empty row", 8, 22)]
    public static void ARowOfATableInACellGoesOnALineToAPageWhereNoMoreFits(string above, double padding, double room)
    {
        var doc = Doc(out var s, height: room + 40);
        var outer = OneColumn(s);
        (outer.CellPadding, outer.AllowRowsToSplit) = (padding, true);
        var cell = outer.AddRow().AddCell();
        if (above == "spacer") cell.AddSpacer(5);
        else if (above != "nothing") OneColumn(cell).AddRow(above == "table" ? "above" : "");
        var inner = OneColumn(cell);
        inner.CellPadding = padding;
        inner.AddRow(Lines("L", 30));

        // The padding leaves a line less room than it needs, so each is over the margin, but on the paper: none is lost.
        var pages = Pages(doc);
        for (int i = 1; i <= 30; i++)
        {
            var line = Assert.Single(pages.SelectMany(page => page.Texts), t => t.Shown == $"L{i:000}");
            True(line.Y < room + 40, $"{line.Shown} is drawn at y={line.Y}, beneath the paper, which is {room + 40} high");
        }
    }

    // ---- header rows alone ----------------------------------------------------------------------------------------

    [Theory]
    [InlineData(150, false, "H1 A1 | H1 B1")]        // fits to the point
    [InlineData(150.02, false, "H1 A1 | H1 B1")]
    [InlineData(230, false, "H1 A1 | H1 B1")]
    [InlineData(150, true, "T1 | H1 A1 | H1 B1")]
    [InlineData(150.02, true, "T1 | H1 A1 | H1 B1")]
    [InlineData(230, true, "T1 | H1 A1 | H1 B1")]
    public static void HeaderRowsAreNotAloneAboveARowThatFitsBeneathThemOnNoPage(double height, bool text, string expected)
    {
        // The page has 200 points, and the header row takes 50 of them.
        var doc = Doc(out var s, height: 240);
        if (text) s.AddParagraph("T1");
        var t = OneColumn(s);
        t.AddHeaderRow("H1").Height = 50;
        t.AddRow("A1").Height = height;
        t.AddRow("B1").Height = 30;
        Equal(expected, Where(Pages(doc), "T", "H", "A", "B"));
        Equal(height > 150 ? 1 : 0, doc.Warnings.Count(w => w.Kind == LayoutWarningKind.RowTallerThanPage), "warnings:");
        if (height > 150) Equal(text ? 2 : 1, doc.Warnings[0].PageNumber, "the page of the warning:");
    }

    // The page has 200 points; 0 is a header row of natural height, about 20.7.
    [Theory]
    [InlineData(0, 170, new double[] { 50 }, "H1 A1 | H1 B1")]
    [InlineData(0, 150, new double[] { 0 }, "H1 A1 B1")]
    [InlineData(0, 185, new double[] { 0 }, "H1 A1 | H1 B1")]
    [InlineData(0, 160, new double[] { 50, 0 }, "H2 A1 | H2 B1")]
    [InlineData(0, 160, new double[] { 0, 50 }, "H2 A1 | H2 B1")]
    [InlineData(0, 190, new double[] { 50, 0 }, "H2 A1 | H2 B1")]
    [InlineData(0, 140, new double[] { 50, 0, 0 }, "H3 A1 | H3 B1")]
    [InlineData(0, 160, new double[] { 30, 30, 30 }, "H3 A1 | H3 B1")]
    // The text takes 63 points: the first header rows stay beneath it, as they did, and no page is added for them.
    [InlineData(5, 158, new double[] { 50, 0 }, "T5 H1 | H1 A1 B1")]
    [InlineData(5, 160, new double[] { 30, 30, 30 }, "T5 H2 | H1 A1 | H3 B1")]
    [InlineData(5, 190, new double[] { 50, 0 }, "T5 | H2 A1 | H2 B1")]
    // It takes 177: they do not fit beneath it.
    [InlineData(14, 160, new double[] { 50, 0 }, "T14 | H2 A1 | H2 B1")]
    [InlineData(14, 140, new double[] { 0, 0, 50 }, "T14 | H3 A1 | H3 B1")]
    public static void NoPageHoldsOnlyHeaderRowsAboveSuchARow(int lines, double height, double[] headers, string expected)
    {
        var doc = Doc(out var s, height: 240);
        if (lines > 0) s.AddParagraph(Lines("T", lines)).SpaceAfter = 0;
        var t = OneColumn(s);
        for (int i = 0; i < headers.Length; i++) t.AddHeaderRow($"H{i + 1}").Height = headers[i] > 0 ? headers[i] : null;
        t.AddRow("A1").Height = height;
        t.AddRow("B1");
        Equal(expected, Where(Pages(doc), "T", "H", "A", "B"));
    }

    // Above a row lower than the first header rows, these repeated on more pages would cost pages: they stay where they were.
    [Theory]
    [InlineData(0, 60, new double[] { 130, 30 }, "H1 | H1 A1 B3")]
    [InlineData(5, 90, new double[] { 60, 90, 30 }, "T5 H1 | H1 | H1 A1 B2 | H3 B1")]
    public static void HeaderRowsTallerThanTheRowAddNoPages(int lines, double height, double[] headers, string expected)
    {
        var doc = Doc(out var s, height: 240);
        if (lines > 0) s.AddParagraph(Lines("T", lines)).SpaceAfter = 0;
        var t = OneColumn(s);
        for (int i = 0; i < headers.Length; i++) t.AddHeaderRow($"H{i + 1}").Height = headers[i];
        t.AddRow("A1").Height = height;
        for (int i = 1; i <= 3; i++) t.AddRow($"B{i}").Height = 36;
        Equal(expected, Where(Pages(doc), "T", "H", "A", "B"));
        Assert.DoesNotContain(doc.Warnings, w => w.PageNumber < 4);
    }

    [Fact]
    public static void AHeadingStaysWithTheHeaderRowsAboveARowThatFitsBeneathThemOnNoPage()
    {
        var doc = Doc(out var s, height: 240);
        s.AddParagraph("T1");
        s.AddHeading("K1", 6);
        var t = OneColumn(s);
        t.AddHeaderRow("H1").Height = 50;
        t.AddRow("A1").Height = 180;
        Equal("T1 K1 H1 | H1 A1", Where(Pages(doc), "T", "K", "H", "A"));
    }

    // ---- a row whose cells start with space -------------------------------------------------------------------------

    [Theory]
    // The header row, the padding and two lines take between 56 and 58 points.
    [InlineData(0, 60, "T1 H1 N1 A2 | H1 A48 | H1 A10")]
    [InlineData(5, 60, "T1 | H1 N1 A48 | H1 A12")]
    [InlineData(5, 65, "T1 H1 N1 A2 | H1 A48 | H1 A10")]
    [InlineData(200, 60, "T1 H1 N1 | H1 A48 | H1 A12")]     // so much space may end the page
    public static void ARowStartsWhereTheFirstLinesBeneathTheSpaceInItsCellsHaveRoom(double space, double left, string expected)
    {
        var doc = Doc(out var s);
        s.AddParagraph("T1").SpaceAfter = 648 - 12.65 - left;
        var t = OneColumn(s);
        t.AllowRowsToSplit = true;
        t.AddColumn();
        t.AddHeaderRow("H1", "");
        var row = t.AddRow();
        var number = row.AddCell();
        number.AddParagraph("N1");
        var cell = row.AddCell();
        if (space > 0) cell.AddSpacer(space);
        cell.AddParagraph(Lines("A", 60));
        Equal(expected, Where(Pages(doc), "T", "H", "N", "A"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public static void SpaceAloneAboveARowThatMovesToTheNextPageStaysOnItsPage(double space)
    {
        var doc = Doc(out var s);
        s.AddSpacer(600);
        var t = OneColumn(s, keepRowsTogether: false);
        t.AddHeaderRow("H1");
        var cell = t.AddRow().AddCell();
        if (space > 0) cell.AddSpacer(space);
        cell.AddParagraph(Lines("A", 60));
        Equal(" | H1 A48 | H1 A12", Where(Pages(doc), "H", "A"));
    }

    // ---- text beneath the paper --------------------------------------------------------------------------------------

    private static LayoutWarning[] OffThePaper(Document doc) => doc.Warnings.Where(w => w.Message.Contains("has text beneath the bottom edge of the paper")).ToArray();

    [Theory]
    [InlineData(20, true, 1)]
    [InlineData(20, false, 1)]
    [InlineData(9, true, 1)]
    [InlineData(8, true, 0)]    // the last line is over the margin and on the paper
    [InlineData(2, true, 0)]
    public static void ARowWithTextBeneathThePaperIsReportedOnce(double padding, bool split, int warnings)
    {
        var doc = Paper(out var s, 400, 18, 2, 9);
        var t = OneColumn(s, keepRowsTogether: !split);
        t.CellPadding = padding;
        var row = t.AddRow(Lines("A", 5));
        var pages = Pages(doc);
        Equal("A1 | A1 | A1 | A1 | A1", Where(pages, "A"));
        Equal(warnings > 0, pages[0].Texts[0].Y > 18, "whether the text is beneath the paper:");
        Equal(warnings, doc.Warnings.Count, "warnings:");
        if (warnings == 0) return;
        var warning = doc.Warnings[0];
        Equal((LayoutWarningKind.RowTallerThanPage, 1), (warning.Kind, warning.PageNumber));
        Assert.Same(row, warning.Source);
        Assert.Contains("room for 14 points", warning.Message);
        Assert.Contains($"a padding of {padding} points", warning.Message);
        Assert.Contains("a smaller CellPadding", warning.Message);
    }

    [Theory]
    [InlineData("table in the cell", 1, 1)]
    [InlineData("exact height", 0, 1)]              // that warning says it already
    [InlineData("exact height in the cell", 0, 1)]
    [InlineData("joined rows", 0, 2)]
    [InlineData("frame", 0, 1)]                     // has a warning of its own
    [InlineData("frame on the paper", 1, 1)]        // and the row is not
    [InlineData("footer", 0, 0)]
    [InlineData("no text", 0, 0)]
    [InlineData("margins", 1, 1)]
    [InlineData("margins and joined rows", 1, 2)]     // the second row, on a page of its own
    public static void TextBeneathThePaperHasOneWarning(string what, int warnings, int all)
    {
        var doc = Paper(out var s, 400, 18, 2, 9);
        if (what.StartsWith("margins")) s.PageSetup.Margins = new Margins(10, 2, 10, 2);
        Table Padded(BlockContainer c, double padding) { var t = OneColumn(c); t.CellPadding = padding; return t; }
        switch (what)
        {
            case "table in the cell": Padded(Padded(s, 8).AddRow().AddCell(), 8).AddRow("A1"); break;
            case "exact height": Padded(s, 20).AddRow("A1").Height = 60; break;
            case "exact height in the cell": Padded(Padded(s, 1).AddRow().AddCell(), 20).AddRow("A1").Height = 60; break;
            case "joined rows" or "margins and joined rows":
                var joined = Padded(s, what == "joined rows" ? 20 : 2);
                joined.AddColumn();
                joined.AddRow().AddCell("A1", rowSpan: 2);
                joined.Rows[0].AddCell("B1");
                joined.AddRow("C1");
                break;
            case "frame": Padded(s, 1).AddRow().AddCell().AddTextFrame(5, 30).AddParagraph("A1"); break;
            case "frame on the paper":
                var cell = Padded(s, 20).AddRow("A1").Cells[0];
                cell.AddTextFrame(50, 2).AddParagraph("F1");
                break;
            case "footer": Padded(s.Footer, 20).AddRow("A1"); s.PageSetup.FooterDistance = -40; break;
            case "no text": Padded(s, 20).AddRow(" "); break;
            case "margins": Padded(s, 2).AddRow(Lines("A", 3)); break;
        }
        doc.Render();
        Equal(warnings, OffThePaper(doc).Length, string.Join("\n", doc.Warnings.Select(w => w.Message)));
        if (what != "footer") Equal(all, doc.Warnings.Count, string.Join("\n", doc.Warnings.Select(w => w.Message)));
    }

    // ---- links ------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(12.0)]
    [InlineData(20.0)]
    [InlineData(null)]
    public static void TheAreaOfALinkBesideLargerTextCoversItsLetters(double? lineHeight)
    {
        var doc = Paper(out var s, 300, 200, 20, 10);
        var p = s.AddParagraph();
        p.LineHeight = lineHeight;
        p.AddText("Big ", new TextStyle { FontSize = 40 }).AddLink("small", "https://example.org/", new TextStyle { FontSize = 9 });
        byte[] file = doc.ToArray();
        var area = ((NuxPdf.Objects.PdfDictionary)Assert.Single(Annotations(file)!.Items.Select((_, i) => Annotations(file)![i]))!).GetArray("Rect")!;
        double stands = Assert.Single(PageContent.OfAll(file)[0].Texts, t => t.Shown == "small").Y;
        True(200 - area.Number(3) <= stands - 6 && 200 - area.Number(1) >= stands, $"the area is from {200 - area.Number(3)} to {200 - area.Number(1)} and the text stands on {stands}");
    }
}

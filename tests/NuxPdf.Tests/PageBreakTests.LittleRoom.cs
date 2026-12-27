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
        p.AddText("Big ", new TextStyle { Size = 40 }).AddLink("small", "https://example.org/", new TextStyle { Size = 9 });
        byte[] file = doc.ToArray();
        var area = ((NuxPdf.Objects.PdfDictionary)Assert.Single(Annotations(file)!.Items.Select((_, i) => Annotations(file)![i]))!).GetArray("Rect")!;
        double stands = Assert.Single(PageContent.OfAll(file)[0].Texts, t => t.Shown == "small").Y;
        True(200 - area.Number(3) <= stands - 6 && 200 - area.Number(1) >= stands, $"the area is from {200 - area.Number(3)} to {200 - area.Number(1)} and the text stands on {stands}");
    }
}

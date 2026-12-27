using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// A line on the edge between two rows shows in its full thickness, whatever the background beneath it or beside it
/// (NUXPDF-217). The tables stand at 20, 20 on the page and have two columns of 100 and rows of 20 points; the lines are 4 points thick.
/// </summary>
public static class LinesOverBackgroundsTests
{
    private static readonly PdfColor Shade = PdfColor.LightGray, Head = PdfColor.DarkGray;
    private static readonly PdfPen Red = new(PdfColor.Red, 4), Blue = new(PdfColor.Blue, 4);

    private static Document New(out Table table, double height = 400, bool tagged = false)
    {
        var doc = new Document { Tagged = tagged, Font = PdfFontFamily.Helvetica, FontSize = 8, PageSetup = new PageSetup { Size = new PageSize(300, height), Margins = new Margins(20) } };
        table = In(doc.AddSection());
        return doc;
    }

    private static Table In(BlockContainer container, params double[] widths)
    {
        var table = container.AddTable();
        table.SpaceBefore = table.SpaceAfter = 0;
        table.CellPadding = 2;
        table.Border = null;
        foreach (double width in widths.Length > 0 ? widths : [100, 100]) table.AddColumn(width);
        return table;
    }

    private static TableRow Row(Table table, PdfColor? background, params string[] texts)
    {
        var row = table.AddRow(texts);
        row.Height = 20;
        row.Background = background;
        return row;
    }

    private static List<PageContent> Pages(Document doc) => PageContent.OfAll(RowBorderTests.Bytes(doc));

    /// <summary>The line is seen above its middle and beneath it, and the backgrounds are where they were.</summary>
    private static void Whole(PageContent page, double y, PdfColor line, PdfColor? above, PdfColor? beneath, double x = 110)
    {
        Equal(line, page.ColorAt(x, y - 1.5), $"the upper half of the line at {y};");
        Equal(line, page.ColorAt(x, y + 1.5), $"the lower half of the line at {y};");
        Equal(above ?? PdfColor.White, page.ColorAt(x, y - 2.5), $"above the line at {y};");
        Equal(beneath ?? PdfColor.White, page.ColorAt(x, y + 2.5), $"beneath the line at {y};");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheLineBeneathARowIsWholeAboveAShadedRow(bool tagged)
    {
        var doc = New(out var table, tagged: tagged);
        table.RowBorder = Red;
        for (int i = 0; i < 5; i++) Row(table, i % 2 == 1 ? Shade : null, "a", "b");
        var page = Pages(doc)[0];
        for (int i = 0; i < 5; i++) Whole(page, 40 + 20 * i, PdfColor.Red, i % 2 == 1 ? Shade : null, i % 2 == 0 && i < 4 ? Shade : null);
        if (tagged) True(page.Fills.All(fill => fill.Artifact == "") && page.Lines.All(line => line.Artifact == "") && page.Texts.All(text => text.Artifact is null && text.Tag == "TD"), "decoration and content");
    }

    [Fact]
    public static void TheLineBeneathAHeaderIsWholeOnEveryPage()
    {
        foreach (bool tagged in new[] { false, true })
        {
            var doc = New(out var table, height: 105, tagged);
            var head = table.AddHeaderRow("H", "I");
            head.Height = 20;
            head.Background = Head;
            foreach (var cell in head.Cells) cell.Borders = new Borders { Bottom = Red };
            for (int i = 0; i < 6; i++) Row(table, Shade, "a", "b");
            var pages = Pages(doc);
            Equal(3, pages.Count, "pages;");
            foreach (var page in pages) Whole(page, 40, PdfColor.Red, Head, Shade);
        }
    }

    [Fact]
    public static void TheLinesOfACellThatCoversRowsAreWhole()
    {
        var doc = New(out var table);
        var first = table.AddRow();
        first.Height = 20;
        first.AddCell("a", rowSpan: 2).Borders = new Borders { Right = Red, Bottom = Blue };
        first.AddCell("b");
        Row(table, null, "c")[0].Background = Shade;
        Row(table, Shade, "d", "e");
        var page = Pages(doc)[0];
        Equal(PdfColor.Red, page.ColorAt(121.5, 30), "beside the first row;");
        Equal(PdfColor.Red, page.ColorAt(121.5, 50), "beside the second row, which is shaded;");
        Equal(Shade, page.ColorAt(122.5, 50), "beside the line;");
        Whole(page, 60, PdfColor.Blue, null, Shade, x: 70);
    }

    [Fact]
    public static void TheLinesOfARowDividedOverPagesAreWhole()
    {
        var doc = New(out var table, height: 100);
        table.RowBorder = Red;
        table.AllowRowsToSplit = true;
        table.AddRow("a", "b").MinHeight = 20;
        table.AddRow(string.Join("\n", Enumerable.Range(1, 6)), "").Background = Shade;
        Row(table, Shade, "c", "d");
        var pages = Pages(doc);
        Equal(2, pages.Count, "pages;");
        Whole(pages[0], 40, PdfColor.Red, null, Shade);
        var last = pages[^1];
        double edge = last.Lines.Min(line => line.Y1);
        Whole(last, edge, PdfColor.Red, Shade, Shade);
    }

    [Fact]
    public static void AShadedCellThatCoversRowsEndsWithEachPage()
    {
        var doc = New(out var table, height: 85);
        table.RowBorder = Red;
        table.AllowRowsToSplit = true;
        var first = table.AddRow();
        first.Height = 20;
        var wide = first.AddCell("a", rowSpan: 4);
        wide.Background = Shade;
        first.AddCell("b");
        for (int i = 0; i < 3; i++) Row(table, i == 0 ? Head : null, "c");
        var pages = Pages(doc);
        Equal(2, pages.Count, "pages;");
        foreach (var page in pages)
        {
            double end = page.Lines.Where(line => line.IsHorizontal).Max(line => line.Y1);
            Near(end, page.Fills.Single(fill => fill.Color == Shade).Area is var area ? area.Y + area.Height : 0, "the cell ends where the last row on the page does");
        }
        Whole(pages[0], 40, PdfColor.Red, null, Head, x: 170);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ATableInACellWithoutPaddingDoesNotCoverTheLineAboveIt(bool joined)
    {
        var doc = New(out var table);
        table.CellPadding = 0;
        table.RowBorder = Red;
        Row(table, null, "a", "b");
        var row = table.AddRow();
        var inner = In(row.AddCell("", rowSpan: joined ? 2 : 1), 100);
        inner.RowBorder = Blue;
        Row(inner, Shade, "c");
        Row(inner, Shade, "d");
        if (joined) { row.AddCell("e"); table.AddRow("f"); }
        var page = Pages(doc)[0];
        Whole(page, 40, PdfColor.Red, null, Shade, x: 70);
        Whole(page, 60, PdfColor.Blue, Shade, Shade, x: 70);
    }

    [Fact]
    public static void InAHeaderAFrameAndACellTheLinesAreWholeToo()
    {
        var doc = New(out var outer, tagged: true);
        var section = doc.Sections[0];
        section.PageSetup.HeaderDistance = 10;
        section.PageSetup.Margins = new Margins(80, 20, 20, 20);
        void Two(Table table) { table.RowBorder = Red; Row(table, null, "a"); Row(table, Shade, "b"); }
        Two(In(section.Header, 60));
        var frame = section.AddTextFrame(100, 200, 100);
        frame.HorizontalReference = frame.VerticalReference = FrameReference.Page;
        frame.Padding = 0;
        Two(In(frame.Content, 60));
        var cell = outer.AddRow().AddCell();
        var before = cell.AddParagraph("before");
        (before.LineHeight, before.SpaceAfter) = (10, 0);
        Two(In(cell, 60));
        var page = Pages(doc)[0];
        Whole(page, 30, PdfColor.Red, null, Shade, x: 60);
        Whole(page, 220, PdfColor.Red, null, Shade, x: 140);
        Whole(page, 112, PdfColor.Red, null, Shade, x: 60);
        Equal("Header", page.Fills[0].Artifact, "in the header;");
        True(page.Fills.Skip(1).All(fill => fill.Artifact == ""), "elsewhere");
    }

    [Fact]
    public static void ATableRightBeneathAnotherDoesNotCoverItsLastLine()
    {
        var doc = New(out var table);
        table.RowBorder = Red;
        Row(table, null, "a", "b");
        Row(In(doc.Sections[0]), Shade, "c", "d");
        Whole(Pages(doc)[0], 40, PdfColor.Red, null, Shade);
    }

    [Fact]
    public static void ATableMovedUpOverAnotherCoversIt()
    {
        var doc = New(out var table);
        Row(table, Head, "a", "b");
        Row(table, Head, "c", "d");
        var over = In(doc.Sections[0]);
        over.SpaceBefore = -10;
        Row(over, Shade, "e", "f");
        var page = Pages(doc)[0];
        Equal(Shade, page.ColorAt(110, 55), "the part both have;");
        True(page.InOrder.FindIndex(drawn => drawn is PageContent.Fill fill && fill.Color == Shade) > page.InOrder.FindIndex(drawn => drawn is PageContent.Text { Value: "d" }), "its text too");
    }

    [Fact]
    public static void WhereLinesMeetTheLaterRowWinsAndNoTextIsCovered()
    {
        var doc = New(out var table);
        table.RowBorder = Red;
        Row(table, null, "a", "b");
        Row(table, Shade, "c", "d")[0].Borders = new Borders { Top = new PdfPen(PdfColor.Blue, 1) };
        var page = Pages(doc)[0];
        Equal(PdfColor.Blue, page.ColorAt(70, 40.3), "the thin line of the lower row over the thick one;");
        Equal(PdfColor.Red, page.ColorAt(70, 41.5), "the thick one beneath it;");
        // As without backgrounds: the text of a row is drawn after the lines of the rows above it, and each background before all of them.
        int Of(Func<object, bool> what) => page.InOrder.FindIndex(drawn => what(drawn));
        int fill = Of(drawn => drawn is PageContent.Fill), line = Of(drawn => drawn is PageContent.Line { Y1: 40 }), text = Of(drawn => drawn is PageContent.Text { Value: "c" });
        True(fill < line && line < text, $"background {fill}, line {line}, text {text}");
    }

    [Fact]
    public static void ATableThatIsCutOffAtItsCellIsCutOffWithItsBackgrounds()
    {
        var doc = New(out var table);
        table.CellPadding = 0;
        var row = Row(table, null, "");
        row.Cells[0].Blocks.Clear();
        var inner = In(row[0], 100);
        inner.RowBorder = Red;
        Row(inner, null, "a").Height = 10;
        Row(inner, Shade, "b").Height = 40;
        Row(table, null, "c", "d");
        var page = Pages(doc)[0];
        Whole(page, 30, PdfColor.Red, null, Shade, x: 70);
        Equal(Shade, page.ColorAt(70, 39), "in the cell;");
        Equal(PdfColor.White, page.ColorAt(70, 41), "beneath it;");
    }

    [Fact]
    public static void TheBackgroundsOfAHeaderAndOfTheTextRightBeneathItStayApart()
    {
        var doc = New(out var table, tagged: true);
        var section = doc.Sections[0];
        section.PageSetup.HeaderDistance = 0;
        Row(table, Shade, "a", "b");
        Row(table, Shade, "c", "d");
        Row(In(section.Header), Head, "h", "i");
        Row(In(section.Header), Head, "j", "k");
        Equal("Header Header Header Header    ", string.Join(" ", Pages(doc)[0].Fills.Select(fill => fill.Artifact)), "the kinds of decoration;");
    }

    [Fact]
    public static void TheBackgroundsAreDrawnRightBeforeTheTableAndTheRestInItsOrder()
    {
        var doc = New(out var table, tagged: true);
        table.RowBorder = Red;
        doc.Sections[0].Blocks.Insert(0, new Paragraph("before") { SpaceAfter = 0 });
        Row(table, Shade, "a", "b");
        Row(table, null, "c", "d");
        var order = string.Join(" ", Pages(doc)[0].InOrder.Select(drawn => drawn switch { PageContent.Text text => text.Shown, PageContent.Fill => "fill", _ => "line" }));
        Equal("before fill fill a b line line c d line line", order);
    }
}

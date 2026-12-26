using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// The line beneath each row of a table (<see cref="Table.RowBorder"/>, NUXPDF-203). The tables stand at 20, 20 on the page
/// and have rows of 20 points and two columns of 100.
/// </summary>
public static class RowBorderTests
{
    private static readonly PdfPen Thin = new(PdfColor.LightGray, 0.5), Grid = new(PdfColor.Blue, 1), Own = new(PdfColor.Red, 2);

    internal static byte[] Bytes(Document doc)
    {
        var pdf = doc.Render();
        pdf.Reproducible = true;
        return TestOutput.Record(pdf.ToArray());
    }

    private static Document New(out Table table, double height = 400)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 8, PageSetup = new PageSetup { Size = new PageSize(300, height), Margins = new Margins(20) } };
        table = In(doc.AddSection());
        return doc;
    }

    private static Table In(BlockContainer container)
    {
        var table = container.AddTable();
        table.SpaceBefore = 0;
        table.CellPadding = 2;
        table.AddColumn(100);
        table.AddColumn(100);
        table.Border = null;
        return table;
    }

    private static TableRow Row(Table table, params string[] texts)
    {
        var row = table.AddRow(texts);
        row.Height = 20;
        return row;
    }

    /// <summary>The horizontal lines of a page in the order they are drawn: height, from, to, color.</summary>
    private static string Lines(PageContent page) => string.Join("; ", page.Lines.Where(line => line.IsHorizontal)
        .Select(line => FormattableString.Invariant($"{Math.Round(line.Y1, 2)}: {Math.Round(line.X1, 2)}-{Math.Round(line.X2, 2)} {Name(line)}")));

    private static string Name(PageContent.Line line) => line.Width == Thin.Width ? "thin" : line.Width == Grid.Width ? "grid" : line.Width == Own.Width ? "own" : "?";

    private static string Lines(Document doc) => string.Join(" | ", PageContent.OfAll(Bytes(doc)).Select(Lines));

    [Fact]
    public static void EachRowHasALineBeneathItTheLastOneTooAndAHeaderRowHasNone()
    {
        var doc = New(out var table);
        table.RowBorder = Thin;
        table.AddHeaderRow("H", "I").Height = 20;
        Row(table, "a", "b");
        // The cell that the row does not have gets the line as well.
        Row(table, "c");
        Equal("60: 20-120 thin; 60: 120-220 thin; 80: 20-120 thin; 80: 120-220 thin", Lines(doc));
        True(PageContent.OfAll(Bytes(doc))[0].Lines.All(line => line.IsHorizontal && line.Artifact == ""), "decoration, and no line at a side");
    }

    [Fact]
    public static void ItGivesTheBytesOfALineOnEachCell()
    {
        static Document Make(bool setting)
        {
            var doc = New(out var table, height: 120);
            if (setting) table.RowBorder = Thin;
            table.AddHeaderRow("H", "I").Background = PdfColor.Blue;
            for (int i = 0; i < 12; i++)
            {
                var row = table.AddRow("a" + i, "b");
                if (i % 3 == 0) row.Background = PdfColor.FromGray(0.9);
                if (!setting) foreach (var cell in row.Cells) cell.Borders = new Borders { Bottom = Thin };
            }
            var total = table.AddRow("Total", "1");
            foreach (var cell in total.Cells) cell.Borders = new Borders { Top = Own };
            return doc;
        }
        True(Bytes(Make(true)).AsSpan().SequenceEqual(Bytes(Make(false))), "the PDF");
        Equal(Make(false).ToRtf(), Make(true).ToRtf(), "the RTF");
        True(Make(true).Render().Pages.Count > 1, "over pages");
    }

    [Fact]
    public static void ATableThatDoesNotSetItIsAsBefore()
    {
        var doc = New(out var table);
        True(table.RowBorder is null, "none from the start");
        table.AddHeaderRow("H", "I").Height = 20;
        Row(table, "a", "b");
        Equal("", Lines(doc), "without a border");
        table.Border = Grid;
        // Four equal lines are one rectangle for each cell.
        Equal(4, Regex.Matches(ContentOf(doc.Render().Pages[0]), " re S").Count, "rectangles");
        Row(table, "c", "d");
        Equal(6, Regex.Matches(doc.ToRtf(), @"\\clbrdrt\\brdrs\\brdrw20").Count, "RTF: the top edge of each cell, in later rows too");
        table.Rows.RemoveAt(2);
        var with = table.Border;
        table.RowBorder = with;
        string content = ContentOf(doc.Render().Pages[0]);
        table.RowBorder = null;
        Equal(ContentOf(doc.Render().Pages[0]), content, "the same pen for both is the same grid");
    }

    [Fact]
    public static void WithABorderTheLineTakesItsPlaceBeneathRowsAndTheRestOfTheGridStays()
    {
        var doc = New(out var table);
        table.Border = Grid;
        table.RowBorder = Thin;
        table.AddHeaderRow("H", "I").Height = 20;
        Row(table, "a", "b");
        Row(table, "c", "d");
        var page = PageContent.OfAll(Bytes(doc))[0];
        string At(double y) => string.Join(", ", page.Lines.Where(line => line.IsHorizontal && Math.Abs(line.Y1 - y) < 0.01).Select(Name).Distinct());
        Equal("grid / grid / thin / thin", $"{At(20)} / {At(40)} / {At(60)} / {At(80)}", "above the header, beneath it, beneath each row");
        True(page.Lines.Where(line => line.IsVertical).All(line => Name(line) == "grid"), "the sides");
        Equal(12, page.Lines.Count(line => line.IsVertical), "two for each cell");
    }

    [Fact]
    public static void ACellWithBordersOfItsOwnHasOnlyThose()
    {
        var doc = New(out var table);
        table.RowBorder = Thin;
        Row(table, "a", "b");
        Row(table, "c", "d")[0].Borders = new Borders { Top = Own };
        Row(table, "e", "f")[1].Borders = Borders.None;
        // The line of the row above is drawn first, and the line of the cell over it.
        Equal("40: 20-120 thin; 40: 120-220 thin; 40: 20-120 own; 60: 120-220 thin; 80: 20-120 thin", Lines(doc));
    }

    [Fact]
    public static void JoinedCellsHaveItBeneathTheirLastRowAndAsWideAsTheyAre()
    {
        var doc = New(out var table);
        table.RowBorder = Thin;
        var first = Row(table);
        first.AddCell("a", rowSpan: 2);
        first.AddCell("b");
        Row(table, "c");
        Row(table).AddCell("d", columnSpan: 2);
        Equal("60: 20-120 thin; 40: 120-220 thin; 60: 120-220 thin; 80: 20-220 thin", Lines(doc));
    }

    [Fact]
    public static void APageEndsWithTheLineAndTheNextStartsWithoutOne()
    {
        var doc = New(out var table, height: 80);
        table.RowBorder = Thin;
        foreach (string text in new[] { "a", "b", "c" }) Row(table, text, "");
        Equal("40: 20-120 thin; 40: 120-220 thin; 60: 20-120 thin; 60: 120-220 thin | 40: 20-120 thin; 40: 120-220 thin", Lines(doc));
    }

    /// <summary>The colors of the lines at each height of a page where there are any, from the top, for cells at the left of the table.</summary>
    private static string Edges(PageContent page, double left = 20) => string.Join(" ", page.Lines.Where(line => line.IsHorizontal && Math.Abs(line.X1 - left) < 0.01)
        .GroupBy(line => Math.Round(line.Y1, 1)).OrderBy(at => at.Key).Select(at => string.Join("+", at.Select(Name).Distinct())));

    /// <summary>With both pens a page that the table goes on to looks as the first one does.</summary>
    [Theory]
    [InlineData(0, "grid")]
    [InlineData(1, "grid grid")]
    [InlineData(2, "grid grid grid")]
    public static void WithABorderEveryPageStartsAsTheFirst(int headers, string edges)
    {
        foreach (bool joined in new[] { false, true })
        {
            var doc = New(out var table, height: 100);
            table.Border = Grid;
            table.RowBorder = Thin;
            for (int i = 0; i < headers; i++) table.AddHeaderRow("H", "I").Height = 20;
            for (int i = 0; i < 6; i++)
            {
                if (!joined) Row(table, "a", "b");
                else if (i % 3 == 0) Row(table).AddCell("wide", columnSpan: 2);
                else { var row = Row(table); row.AddCell("a"); if (i % 3 == 1) row.AddCell("b", rowSpan: 2); }
            }
            var pages = PageContent.OfAll(Bytes(doc));
            True(pages.Count >= 2, "pages");
            foreach (var page in pages) True(Regex.IsMatch(Edges(page), $"^{edges}( thin)+$"), $"{headers} header rows, joined {joined}, page {pages.IndexOf(page) + 1}: {Edges(page)}");
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public static void WithABorderAPartOfADividedRowStartsAsTheTableDoes(bool joined, bool header)
    {
        var doc = New(out var table, height: 100);
        table.Border = Grid;
        table.RowBorder = Thin;
        table.AllowRowsToSplit = true;
        if (header) table.AddHeaderRow("H", "I").Height = 20;
        table.AddRow("first", "b");
        var row = table.AddRow();
        row.AddCell(string.Join("\n", Enumerable.Range(1, 19)), rowSpan: joined ? 2 : 1);
        row.AddCell("own").Borders = new Borders { Top = Own };
        if (joined) table.AddRow("c");
        var pages = PageContent.OfAll(Bytes(doc));
        True(pages.Count > 2, "divided");
        Equal(header ? "grid grid thin thin" : "grid thin thin", Edges(pages[0]), "the first page:");
        for (int i = 1; i < pages.Count; i++) Equal(header ? "grid grid thin" : "grid thin", Edges(pages[i]), $"page {i + 1}:");
        // A cell with borders of its own has those at the top of each part. Beneath the header the header's own line is there too.
        if (!joined) True(Edges(pages[1], 120).StartsWith(header ? "grid grid+own" : "own"), "its own: " + Edges(pages[1], 120));
    }

    [Fact]
    public static void WithABorderATableInACellGoesOnAsItStarted()
    {
        var doc = New(out var table, height: 100);
        table.AllowRowsToSplit = true;
        var inner = In(table.AddRow().AddCell());
        inner.Border = Grid;
        inner.RowBorder = Thin;
        for (int i = 0; i < 7; i++) Row(inner, "a", "b");
        var pages = PageContent.OfAll(Bytes(doc));
        True(pages.Count > 1, "divided");
        foreach (var page in pages) True(Regex.IsMatch(Edges(page, 22), "^grid( thin)+$"), Edges(page, 22));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void EachPartOfADividedRowHasIt(bool joined)
    {
        var doc = New(out var table, height: 80);
        table.RowBorder = Thin;
        table.AllowRowsToSplit = true;
        var row = table.AddRow();
        row.AddCell(string.Join("\n", Enumerable.Range(1, 9)), rowSpan: joined ? 2 : 1);
        row.AddCell("b");
        if (joined) table.AddRow("c");
        var pages = PageContent.OfAll(Bytes(doc));
        True(pages.Count > 1, "divided");
        foreach (var page in pages)
        {
            double lastText = page.Texts.Where(text => text.X < 120).Max(text => text.Y);
            True(page.Lines.Any(line => Math.Abs(line.X1 - 20) < 0.01 && line.Y1 > lastText), "a line beneath the part");
        }
    }

    [Fact]
    public static void AShadedRowHasItOverItsOwnShading()
    {
        var doc = New(out var table);
        table.RowBorder = Thin;
        Row(table, "a", "b").Background = PdfColor.LightGray;
        string content = ContentOf(doc.Render().Pages[0]);
        True(content.IndexOf(" S\n", StringComparison.Ordinal) > content.LastIndexOf(" re f", StringComparison.Ordinal), "the line after the shading:\n" + content);
        Equal("40: 20-120 thin; 40: 120-220 thin", Lines(doc));
    }

    [Fact]
    public static void ATableInACellHasItsOwnSetting()
    {
        var doc = New(out var table);
        table.RowBorder = Thin;
        Row(In(Row(table)[0]), "inner", "");
        Equal("40: 20-120 thin; 40: 120-220 thin", Lines(doc), "the outer line does not reach the inner table");
        doc = New(out table);
        var inner = In(Row(table)[0]);
        inner.RowBorder = Thin;
        inner.CellPadding = 0;
        inner.AddRow("x", "y").Height = 10;
        Equal("32: 22-70 thin; 32: 70-118 thin", Lines(doc), "nor the inner one the outer");
    }

    [Fact]
    public static void ItWorksInAHeaderAFooterAndATextFrame()
    {
        var doc = New(out var table);
        Row(table, "a", "");
        var section = doc.Sections[0];
        var frame = section.AddTextFrame(50, 100, 200);
        foreach (var container in new[] { section.Header, section.Footer, frame.Content })
        {
            var inside = In(container);
            inside.RowBorder = Thin;
            Row(inside, "x", "y");
        }
        Equal(6, PageContent.OfAll(Bytes(doc))[0].Lines.Count(line => line.IsHorizontal && line.Width == Thin.Width), "two cells in each of three tables");
    }

    [Fact]
    public static void RtfHasItAtTheBottomOfTheCells()
    {
        var doc = New(out var table);
        table.RowBorder = Thin;
        table.AddHeaderRow("H", "I");
        Row(table, "a", "b");
        string rtf = doc.ToRtf();
        Equal(2, Regex.Matches(rtf, @"\\clbrdrb\\brdrs\\brdrw10").Count, "the two cells beneath the header");
        True(!Regex.IsMatch(rtf, @"\\clbrdr[tlr]"), "no other edge");
        table.Border = Grid;
        rtf = doc.ToRtf();
        Equal(2, Regex.Matches(rtf, @"\\clbrdrb\\brdrs\\brdrw10").Count, "with a grid: beneath the row");
        Equal(2, Regex.Matches(rtf, @"\\clbrdrb\\brdrs\\brdrw20").Count, "with a grid: beneath the header");
        Equal(4, Regex.Matches(rtf, @"\\clbrdrl\\brdrs\\brdrw20").Count, "with a grid: at the left");
        // The line above a later row is the bottom edge of the row above it: at the top of the row it would take the place of
        // the line beneath the header where that is repeated. Beneath borders of a cell's own the row has it.
        static int TopLines(string of) => Regex.Matches(of, @"\\clbrdrt\\brdrs\\brdrw10").Count;
        Row(table, "c", "d");
        Equal(0, TopLines(doc.ToRtf()), "beneath a header row that is repeated");
        table.Rows[^1].Cells[0].Borders = Borders.None;
        Row(table, "e", "f");
        Equal(2, TopLines(doc.ToRtf()), "beneath a cell with borders of its own");
        table.Rows[^2].Cells[0].Borders = null;
        table.HeaderRowCount = 0;
        Equal(6, TopLines(doc.ToRtf()), "without a header row a page starts with that line, which RTF has no other for");
    }

    /// <summary>The lines take no room, so everything else of a document stays where it is.</summary>
    [Fact]
    public static void RandomDocumentsWithLinesBeneathRowsHaveTheirTextInTheSamePlaces()
    {
        var image = PdfImage.FromFile(Asset("logo.png"));
        int lines = 0, compared = 0;
        for (int i = 0; i < LongRun.Cases(24); i++)
        {
            Document Build(bool with)
            {
                var doc = RandomDocuments.Create(new Random(20300 + i), image);
                // Not pages of a few lines, on which these documents take thousands.
                foreach (var section in doc.Sections) section.PageSetup = new PageSetup { Size = new PageSize(500, 700), Margins = new Margins(30) };
                RandomDocuments.LeaveOutFurnitureWithoutRoom(doc);
                if (with) lines += RandomDocuments.LinesBeneathRows(doc, new Random(i));
                return doc;
            }
            var with = Build(true);
            var without = Build(false).Render();
            var pdf = with.Render();
            _ = with.ToRtf();
            Equal(without.Pages.Count, pdf.Pages.Count, $"document {i}, pages:");
            for (int page = 0; page < pdf.Pages.Count; page++)
            {
                static string Texts(PdfPage of) => string.Join("\n", ContentOf(of).Split('\n').Where(line => line.Contains(" Tj") || line.Contains(" TJ")));
                Equal(Texts(without.Pages[page]), Texts(pdf.Pages[page]), $"document {i}, page {page + 1}");
                compared++;
            }
        }
        True(lines > (LongRun.Quick ? 5 : 40) && compared > 20, $"tables with lines: {lines}, pages: {compared}");
    }
}

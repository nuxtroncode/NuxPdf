using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Text that a document asks for is on its pages (NUXPDF-95): a cell that no column is left for is refused
/// rather than dropped; a piece of a cell that has no room beneath the space above it is divided rather than drawn
/// past the page; and space alone on a page does not hold back what is taller than a page.
/// </summary>
public static class MissingTextTests
{
    private const double Top = 72, Bottom = 792 - 72;

    private static Document NewDocument() => new() { Font = PdfFontFamily.Helvetica, Tagged = false };

    /// <summary>A table of three columns whose first cell covers two rows, and a second row of the cells given.</summary>
    private static (Document Doc, Table Table) Spanned(params string[] secondRow)
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        for (int i = 0; i < 3; i++) table.AddColumn();
        var first = table.AddRow();
        first.AddCell("Monday", 1, 2);
        first.AddCell("Maths");
        first.AddCell("Room 1");
        table.AddRow(secondRow);
        return (doc, table);
    }

    private static string TextOf(Document doc) => string.Join(" ", PageContent.OfAll(doc.Render().ToArray()).Select(page => page.AllText));

    [Fact]
    public static void ACellThatNoColumnIsLeftForIsRefusedInPdfAndRtfAlike()
    {
        // The second row gives a cell for the column that "Monday" covers: "Room 2" has no column. Before, it was
        // dropped from both without a word.
        var (doc, _) = Spanned("", "Physics", "Room 2");
        string expected = "Cell 3 of row 2 (header rows counted) of the table that begins \"Monday\" has no column left: " +
            "the table has 3 columns, and a cell from above covers column 1 by cell 1 of row 1, which spans 2 rows. " +
            "Give that row 2 cells, or the table more columns.";
        Equal(expected, Assert.Throws<InvalidOperationException>(() => doc.Render()).Message, "PDF:");
        Equal(expected, Assert.Throws<InvalidOperationException>(() => doc.ToRtf()).Message, "RTF:");

        // Given the cells it has columns for, the row shows them all.
        var (right, _) = Spanned("Physics", "Room 2");
        Equal("Monday Maths Room 1 Physics Room 2", TextOf(right));
    }

    [Fact]
    public static void AnEmptyCellThatNoColumnIsLeftForIsLeftOutAsBefore()
    {
        // A trailing empty cell past the last free column is what a row of AddRow(...) with one value per column
        // ends with under a span. A document that looks right is laid out as it was: without that cell.
        var (withEmpty, _) = Spanned("Physics", "Room 2", "");
        var (without, _) = Spanned("Physics", "Room 2");
        Equal(TextOf(without), TextOf(withEmpty));
        Equal(without.ToRtf(), withEmpty.ToRtf(), "RTF");
        Equal(PageContent.OfAll(without.Render().ToArray())[0].Lines.Count, PageContent.OfAll(withEmpty.Render().ToArray())[0].Lines.Count, "lines drawn");

        // A cell of empty paragraphs shows nothing either, as the last cell of a row made from data often is.
        var (paragraphs, withParagraphs) = Spanned("Physics", "Room 2");
        withParagraphs.Rows[1].AddCell().AddParagraph();
        withParagraphs.Rows[1].Cells[^1].AddParagraph("");
        Equal(TextOf(without), TextOf(paragraphs), "empty paragraphs");

        // Any other cell without a column is refused: one with a picture, a paragraph with borders, or shading,
        // borders or a span of its own.
        var refused = new (string What, Action<TableCell> Make)[]
        {
            ("a paragraph with borders", cell => cell.AddParagraph().Borders = Borders.All(PdfPen.Black())),
            ("a picture", cell => cell.AddImage(PdfImage.FromFile(Asset("logo.png")))),
            ("a background", cell => cell.Background = PdfColor.FromGray(0.5)),
            ("borders", cell => cell.Borders = Borders.None),
            ("a row span", cell => cell.RowSpan = 2),
        };
        foreach (var (what, make) in refused)
        {
            var (doc, table) = Spanned("Physics", "Room 2");
            make(table.Rows[1].AddCell());
            var e = Assert.Throws<InvalidOperationException>(() => doc.Render());
            True(e.Message.StartsWith("Cell 3 of row 2 ", StringComparison.Ordinal), what + ": " + e.Message);
            Assert.Throws<InvalidOperationException>(() => doc.ToRtf());
        }

        // A column span counts towards the columns of the table: here "Monday" covers two of four, and the empty
        // cell that spans two has none left.
        var spanDoc = NewDocument();
        var spanTable = spanDoc.AddSection().AddTable();
        spanTable.AddRow().AddCell("Monday", 2, 2);
        spanTable.Rows[0].AddCell("Maths");
        spanTable.Rows[0].AddCell("Room 1");
        spanTable.AddRow("Physics", "Room 2").AddCell("", 2);
        True(Assert.Throws<InvalidOperationException>(() => spanDoc.Render()).Message.StartsWith("Cell 3 of row 2 ", StringComparison.Ordinal), "a column span");
        spanTable.Rows[1].Cells[^1].ColumnSpan = 1;
        Equal("Monday Maths Room 1 Physics Room 2", TextOf(spanDoc), "without the span");
    }

    [Fact]
    public static void ATableNestedTwoDeepWithACellWithoutAColumnIsRefusedInRtfAsInPdf()
    {
        foreach (int depth in new[] { 1, 2, 3 })
        {
            var doc = NewDocument();
            var cell = doc.AddSection().AddTable().AddRow().AddCell();
            for (int d = 1; d < depth; d++) cell = cell.AddTable().AddRow().AddCell();
            var table = cell.AddTable();
            table.AddRow().AddCell("Monday", 1, 2);
            table.Rows[0].AddCell("Maths");
            table.AddRow("Physics", "Room 2");
            var pdf = Assert.Throws<InvalidOperationException>(() => doc.Render());
            var rtf = Assert.Throws<InvalidOperationException>(() => doc.ToRtf());
            Equal(pdf.Message, rtf.Message, $"nested {depth} deep");
        }
    }

    [Fact]
    public static void TheMessageIsShortForAWideTableAndNamesTheSpanAsGiven()
    {
        // A thousand columns, each covered from above by a cell of its own: three are named, and the message
        // stays short. The text the table begins with is cut at 30 characters.
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        var first = table.AddRow();
        first.AddCell("A long first cell, longer than thirty characters", 1, 5);
        for (int c = 1; c < 1000; c++) first.AddCell("", 1, 2);
        table.AddRow("x");
        var e = Assert.Throws<InvalidOperationException>(() => doc.Render());
        Equal("Cell 1 of row 2 (header rows counted) of the table that begins \"A long first cell, longer than...\" has no column left: " +
            "the table has 1000 columns, and a cell from above covers column 1 by cell 1 of row 1, which spans 5 rows; " +
            "column 2 by cell 2 of row 1, which spans 2 rows; column 3 by cell 3 of row 1, which spans 2 rows; " +
            "and 997 more cells cover other columns. Give that row no cells, or the table more columns.", e.Message);

        // A wide span is named by its first and last column.
        var wide = NewDocument();
        var spanned = wide.AddSection().AddTable();
        spanned.AddRow().AddCell("Wide", 900, 2);
        spanned.Rows[0].AddCell("Narrow");
        spanned.AddRow("a", "b");
        Equal("Cell 2 of row 2 (header rows counted) of the table that begins \"Wide\" has no column left: " +
            "the table has 901 columns, and a cell from above covers columns 1 to 900 by cell 1 of row 1, which spans 2 rows. " +
            "Give that row 1 cell, or the table more columns.", Assert.Throws<InvalidOperationException>(() => wide.Render()).Message);
    }

    [Fact]
    public static void TheMessageNamesEveryCellAboveThatCoversTheRow()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        var header = table.AddHeaderRow("", "", "", "");
        header.Cells[0].RowSpan = 2;
        header.Cells[1].ColumnSpan = 2;
        header.Cells[1].RowSpan = 3;     // ends with the header rows: covers row 2 only
        header.Cells.RemoveAt(3);
        table.HeaderRowCount = 2;
        table.AddRow("", "", "x");       // row 2: columns 1 to 3 covered; only column 4 is free
        table.AddRow("a", "b", "c", "d"); // row 3, beneath the header rows: every column is free
        var e = Assert.Throws<InvalidOperationException>(() => doc.Render());
        Equal("Cell 3 of row 2 (header rows counted) of the table that begins \"x\" has no column left: the table has 4 columns, " +
            "and a cell from above covers column 1 by cell 1 of row 1, which spans 2 rows; columns 2, 3 by cell 2 of row 1, which spans 3 rows. " +
            "Give that row 1 cell, or the table more columns.", e.Message);
        // Below the header rows nothing is covered any more.
        for (int i = 0; i < 2; i++) table.Rows[1].Cells.RemoveAt(0);
        doc.Render();
    }

    [Fact]
    public static void APieceWithoutRoomBeneathTheSpaceAboveItInACellIsDividedNotDrawnPastThePage()
    {
        // A cell holds a spacer that leaves less than a line on the page, then a nested table of eighty lines,
        // taller than a page. Before, the nested row was placed whole beneath the spacer, and its lines ran down
        // past the foot of the page, the last at 1,088 points on a page of 792.
        foreach (bool keepRowsTogether in new[] { true, false })
        {
            var doc = NewDocument();
            var table = doc.AddSection().AddTable();
            table.AllowRowsToSplit = !keepRowsTogether;
            var cell = table.AddRow().AddCell();
            cell.AddSpacer(635);
            cell.AddTable().AddRow(string.Join("\n", Enumerable.Range(1, 80).Select(i => "Line" + i)));
            var pages = PageContent.OfAll(doc.Render().ToArray());
            var lines = pages.SelectMany((page, i) => page.Texts.Select(text => (Page: i, text.Value, text.Y))).ToList();
            Equal(string.Join(" ", Enumerable.Range(1, 80).Select(i => "Line" + i)), string.Join(" ", lines.Select(line => line.Value)), "every line once, in order");
            True(lines.All(line => line.Y <= Bottom), "beneath the bottom margin: " + string.Join(", ", lines.Where(line => line.Y > Bottom).Take(3).Select(line => $"{line.Value}@{line.Y:0.#} on page {line.Page + 1}")));
            // The space is dropped where the part starts, as at the top of a page, and the lines fill both pages.
            Equal(2, pages.Count, "pages");
            True(pages[0].Texts[0].Y < Top + 20 && pages[0].Texts.Count > 40, $"the first page starts with Line1 at its top: {pages[0].Texts[0].Y}, {pages[0].Texts.Count} lines");
        }
    }

    [Fact]
    public static void ARowInACellWhoseOwnCellBeginsWithSpaceWithoutRoomIsDividedToo()
    {
        // The cell holds a spacer that leaves less than a line, then a nested row whose own cell does the same:
        // both spaces are dropped where the part starts, and the eighty lines fill the pages.
        var doc = NewDocument();
        var cell = doc.AddSection().AddTable().AddRow().AddCell();
        cell.AddSpacer(635);
        var inner = cell.AddTable().AddRow().AddCell();
        inner.AddSpacer(SpacerInside);
        // A paragraph with borders is one piece; one without is a piece for each line.
        inner.AddParagraph(string.Join("\n", Enumerable.Range(1, 80).Select(i => "Line" + i))).Borders = Borders.All(PdfPen.Black());
        var pages = PageContent.OfAll(doc.Render().ToArray());
        var lines = pages.SelectMany((page, i) => page.Texts.Select(text => (Page: i, text.Value, text.Y))).ToList();
        Equal(string.Join(" ", Enumerable.Range(1, 80).Select(i => "Line" + i)), string.Join(" ", lines.Select(line => line.Value)), "every line once, in order");
        True(lines.All(line => line.Y <= Bottom), "beneath the bottom margin: " + string.Join(", ", lines.Where(line => line.Y > Bottom).Take(3).Select(line => $"{line.Value}@{line.Y:0.#} on page {line.Page + 1}")));
        Equal(2, pages.Count, "pages: " + string.Join(" | ", pages.Select(p => p.Texts.Count + "@" + (p.Texts.Count > 0 ? p.Texts[0].Y.ToString("0") : "-"))));
    }

    private const double SpacerInside = 630;

    [Fact]
    public static void ANestedRowGoesOnALineToAPageBeneathSpaceAsItDoesWithoutIt()
    {
        // The page has room for less than two lines. Beneath a spacer the cell holds a nested row of fifteen lines. Placed
        // whole, thirteen of them would be beneath the paper (NUXPDF-140): it goes on a line to a page, as without the spacer.
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 9, Tagged = false };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(474, 37), Margins = new Margins(2), FooterDistance = 5 };
        section.Footer.AddParagraph("Foot");
        var cell = section.AddTable().AddRow().AddCell();
        cell.AddSpacer(29);
        cell.AddTable().AddRow(string.Join("\n", Enumerable.Range(1, 15).Select(i => $"L{i:00}")), "Beside");
        var pages = PageContent.OfAll(doc.Render().ToArray());
        Assert.Equal(Enumerable.Range(1, 15).Select(i => $"L{i:00}"), pages.Select(page => Assert.Single(page.Texts, text => text.Value.StartsWith('L') && text.Y < 37).Value));
    }

    [Fact]
    public static void ARowThatFitsOnTheNextPageStillMovesThereWhole()
    {
        // Beneath ten lines the spacer leaves less than a line, but the whole row fits on a page: it moves to the
        // next one with its space, as before, rather than being divided beneath the lines.
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 10, Tagged = false };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(612, 400), Margins = new Margins(50) };
        section.AddParagraph(string.Join("\n", Enumerable.Range(1, 10).Select(i => $"Fill{i:00}"))).SpaceAfter = 0;
        var cell = section.AddTable().AddRow().AddCell();
        cell.AddSpacer(165);
        cell.AddParagraph("B01\nB02\nB03").Borders = Borders.All(PdfPen.Black());
        var pages = PageContent.OfAll(doc.Render().ToArray());
        Equal(2, pages.Count, "pages");
        Equal("B01 B02 B03", pages[1].AllText, "the second page");
        True(pages[1].Texts[0].Y > 50 + 165, $"beneath its space: {pages[1].Texts[0].Y}");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    public static void APieceThatFitsInThePartBeneathSpaceWithoutRoomIsPlacedWholeAsBefore(int lines)
    {
        // A spacer leaves 10 points of the page; then a paragraph kept with the next. The space is dropped and the
        // paragraph starts the part whole, as before: dividing it there put each line on a page of its own.
        foreach (bool nameAfter in new[] { false, true })
        {
            var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 10, Tagged = false };
            var section = doc.AddSection();
            section.PageSetup = new PageSetup { Size = new PageSize(612, 400), Margins = new Margins(50) };
            var cell = section.AddTable().AddRow().AddCell();
            cell.AddSpacer(290);
            cell.AddParagraph(string.Join("\n", Enumerable.Range(1, lines).Select(i => $"B{i:00}"))).KeepWithNext = true;
            if (nameAfter) cell.AddParagraph("Name");
            var pages = PageContent.OfAll(doc.Render().ToArray());
            Equal(string.Join(" ", Enumerable.Range(1, lines).Select(i => $"B{i:00}")), pages[0].AllText, $"the first page, name after: {nameAfter}");
            Equal(nameAfter ? "Name" : null, pages.Count > 1 ? pages[1].AllText : null, "the second page");
            Equal(nameAfter ? 2 : 1, pages.Count, "pages");
        }

        // Also where the row runs over the bottom of the page in any case, because a cell beside holds a row with
        // an exact height taller than the page: what fits is not divided.
        var beside = new Document { Font = PdfFontFamily.Helvetica, FontSize = 10, Tagged = false };
        var body = beside.AddSection();
        body.PageSetup = new PageSetup { Size = new PageSize(612, 400), Margins = new Margins(50) };
        var row = body.AddTable().AddRow();
        var first = row.AddCell();
        first.AddSpacer(290);
        first.AddParagraph(string.Join("\n", Enumerable.Range(1, lines).Select(i => $"B{i:00}"))).KeepWithNext = true;
        row.AddCell().AddTable().AddRow("Tall").Height = 350;
        var parts = PageContent.OfAll(beside.Render().ToArray());
        Equal(string.Join(" ", Enumerable.Range(1, lines).Select(i => $"B{i:00}")) + " Tall", string.Join(" ", parts[0].Texts.OrderBy(text => text.X).ThenBy(text => text.Y).Select(text => text.Value)), "beside a tall row");
    }

    [Fact]
    public static void SpaceAloneOnAPageDoesNotHoldBackWhatIsTallerThanAPage()
    {
        // A spacer leaves 100 points at the foot of the page. A table row follows whose cell keeps its sixty lines
        // together (the paragraph is kept with the next, and nothing follows it in the cell): it needs more than a
        // page to start, so it starts on a page of its own and is divided there. Before, that page was the next one,
        // and the first page held the spacer alone: a blank page the document did not ask for.
        var doc = NewDocument();
        var section = doc.AddSection();
        section.AddSpacer(Bottom - Top - 100);
        section.AddTable().AddRow().AddCell().AddParagraph(string.Join("\n", Enumerable.Range(1, 60).Select(i => "Line" + i))).KeepWithNext = true;
        var pages = PageContent.OfAll(doc.Render().ToArray());
        Equal(2, pages.Count, "pages");
        True(pages[0].AllText.StartsWith("Line1 Line2 ", StringComparison.Ordinal), "the first page: " + pages[0].AllText);
        True(pages[0].Texts[0].Y < Top + 20, $"the first line at the top of the first page: {pages[0].Texts[0].Y}");
        Equal(string.Join(" ", Enumerable.Range(1, 60).Select(i => "Line" + i)), string.Join(" ", pages.Select(page => page.AllText)));
    }

    [Fact]
    public static void SpaceAloneOnAPageStillMovesWhatFitsOnAPageToTheNextAndAPageBreakLeavesAPageEmpty()
    {
        // What fits on a page moves whole to the next one: the spacer keeps its page.
        var doc = NewDocument();
        var section = doc.AddSection();
        section.AddSpacer(Bottom - Top - 40);
        section.AddTable().AddRow().AddCell().AddParagraph("one\ntwo\nthree\nfour\nfive").KeepWithNext = true;
        var pages = PageContent.OfAll(doc.Render().ToArray());
        Equal("|one two three four five", string.Join("|", pages.Select(page => page.AllText)));

        // A page break leaves a page empty, before something taller than a page as well.
        var empty = NewDocument();
        var body = empty.AddSection();
        body.AddParagraph("Title");
        body.AddPageBreak();
        body.AddSpacer(Bottom - Top);
        body.AddPageBreak();
        body.AddTable().AddRow(string.Join("\n", Enumerable.Range(1, 60).Select(i => "Line" + i)));
        var three = PageContent.OfAll(empty.Render().ToArray());
        Equal("Title||Line1", string.Join("|", three.Take(3).Select(page => page.Texts.FirstOrDefault()?.Value ?? "")));
    }

    [Fact]
    public static void TheTextOfATableNestedTwoDeepIsInTheRtf()
    {
        // A table inside a table inside a cell, and a frame there, were once left out of the RTF.
        var doc = NewDocument();
        var cell = doc.AddSection().AddTable().AddRow().AddCell();
        var inner = cell.AddTable().AddRow().AddCell();
        inner.AddParagraph("Inner");
        inner.AddTable().AddRow("Deepest", "Beside");
        inner.AddTextFrame(0, 0, 100).Content.AddParagraph("Framed");
        string rtf = doc.ToRtf();
        foreach (string text in new[] { "Inner", "Deepest", "Beside", "Framed" }) Assert.Contains(text, rtf);
        Equal("Inner Deepest Beside Framed", TextOf(doc), "the PDF");
    }

    [Theory]
    [Trait("KnownDefect", "NUXPDF-95")]
    [InlineData(9, false)]
    [InlineData(12, true)]
    public static void TwoLinesStayTogetherAtTheFootOfAPageBeneathASpacerInACell(int lines, bool keepRowsTogether)
    {
        // Twelve lines of text, then a row of one cell: a spacer of 125 points, room to sign in, then lines of
        // 14 points. A row whose cell begins with space may start where two of its lines do not fit beneath the
        // space, and one line is left alone at the foot of the page, which the guide says does not happen. Found
        // in the review of NUXPDF-95; on main before it as well. It needs a ticket of its own.
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 10, Tagged = false };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(612, 400), Margins = new Margins(50) };
        section.AddParagraph(string.Join("\n", Enumerable.Range(1, 12).Select(i => $"Fill{i:00}"))).SpaceAfter = 0;
        var table = section.AddTable();
        table.AllowRowsToSplit = !keepRowsTogether;
        var cell = table.AddRow().AddCell();
        cell.AddSpacer(125);
        cell.AddParagraph(string.Join("\n", Enumerable.Range(1, lines).Select(i => $"Sign{i:00}"))).TextStyle.FontSize = 14;
        var pages = PageContent.OfAll(doc.Render().ToArray());
        int signOnFirst = pages[0].Texts.Count(text => text.Value.StartsWith("Sign", StringComparison.Ordinal));
        KnownDefect.Expect("NUXPDF-95", "no line of the paragraph is alone at the foot of a page", () =>
            Assert.NotEqual(1, signOnFirst));
    }
}

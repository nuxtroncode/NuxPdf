using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>The warning for a word or a number that is wider than its table cell and goes on in the next line.</summary>
public static class CutWordTests
{
    private const LayoutWarningKind Kind = LayoutWarningKind.ColumnTooNarrow;

    private static Document NewDocument(double fontSize = 10) => new() { Font = PdfFontFamily.Helvetica, FontSize = fontSize, Tagged = false };

    private static List<LayoutWarning> Cuts(Document doc)
    {
        doc.Render();
        return doc.Warnings.Where(warning => warning.Kind == Kind).ToList();
    }

    private static Document InColumn(double width, params string[] texts)
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        table.AddColumn(width);
        foreach (string text in texts) table.AddRow(text);
        return doc;
    }

    private static double WidthNamed(LayoutWarning warning) =>
        double.Parse(Regex.Match(warning.Message, @"([\d.]+) points have room").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public static void AnAmountThatIsCutInTwoIsReportedWithTheWidthThatHasRoom()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        table.AddColumn();
        table.AddColumn(70, TextAlignment.Right);
        table.AddHeaderRow("Item", "Total");
        table.AddRow("Steel", "1,597,655,039.41");
        table.AddRow("Copper", "7.10");
        table.AddRow("Everything", "21,597,655,039.41");

        var warning = Assert.Single(Cuts(doc));
        Assert.Single(doc.Warnings);
        Assert.Equal(1, warning.PageNumber);
        Assert.Same(table, warning.Source);
        double enough = WidthNamed(warning);
        Assert.Equal("\"1,597,655,039.41\" in column 2 of a table in the text of a section on page 1, the table that begins \"Item\", is wider than its cell, " +
            $"so it was cut in two after \"1,597,655,\" and goes on in the next line. The column is 70 points wide; {enough.ToString(System.Globalization.CultureInfo.InvariantCulture)} points have room for each word and number that was cut there.", warning.Message);

        // The width named has room for the widest, and one that is a little less has not.
        table.Columns[1].Width = enough;
        Assert.Empty(Cuts(doc));
        table.Columns[1].Width = enough - 0.05;
        Assert.StartsWith("\"21,597,655,039.41\"", Assert.Single(Cuts(doc)).Message);
    }

    [Theory]
    // Numbers, dates and words.
    [InlineData("1,597,655,039.41", true)]
    [InlineData("1.597.655.039,41", true)]
    [InlineData("EUR1.597.655.039", true)]
    [InlineData("1234567890123456", true)]
    [InlineData("12:30:15.1234567", true)]
    [InlineData("2026-12-26", true, 40)]
    [InlineData("31/12/2026", true, 40)]
    [InlineData("Quantityquantity", true)]
    [InlineData("Стоимостьтовара", true)]
    [InlineData("GB29NWBK60161331926819", true)]
    [InlineData("Donaudampfschifffahrtsgesellschaftskapitänsmütze", true)]
    // After a mark that ends a piece of a name.
    [InlineData("PO-2027-ABCD", false, 48)]
    [InlineData("AB12-CD34-EF56", false, 48)]
    [InlineData("first_second_third", false, 48)]
    // Addresses, paths and long codes.
    [InlineData("https://example.org/reports/2026/annual", false)]
    [InlineData("www.averylongnamewithoutanyplace.example", false)]
    [InlineData("maximiliane.averylongname@tidewater.example", false)]
    [InlineData("/var/log/averylongnameofafolderhere/file", false)]
    [InlineData("C:\\Users\\averylongnameofafolderhere", false)]
    [InlineData("d41d8cd98f00b204e9800998ecf8427e", false)]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", false)]
    // Rows of marks.
    [InlineData("******************************", false)]
    [InlineData("______________________________", false)]
    [InlineData("..............................", false)]
    // Room for all of it, and a place to break.
    [InlineData("1,597.41", false)]
    [InlineData("state-of-the-art", false)]
    [InlineData("quan\u00ADtity\u00ADquan\u00ADtity", false)]
    public static void OnlyACutThatSpoilsAWordOrANumberIsReported(string text, bool reported, double width = 58)
    {
        var doc = InColumn(width, text);
        Assert.Equal(reported ? 1 : 0, Cuts(doc).Count);
        if (reported) Assert.Contains($"\"{text}\"", doc.Warnings[0].Message);
    }

    [Theory]
    [InlineData("数\u0301abc", 2, false)]                       // the letter that has the mark decides
    [InlineData("AB12-3456", 5, false)]   // a part number, not a date
    [InlineData("数量数量数量数量数量数量数量", 2, false)]     // no spaces between words: any place will do
    [InlineData("รายการสินค้าทั้งหมดของเรา", 2, false)]
    [InlineData("共1597655039元", 5, true)]                     // a number in such a text is a number all the same
    [InlineData("共1597655039元", 1, false)]
    [InlineData("-1234", 1, true)]                              // a sign without its number
    [InlineData("v1.2.3", 5, true)]
    [InlineData("AB-1234", 3, false)]
    [InlineData("1234-5678", 5, true)]
    [InlineData("e\u0301te\u0301s", 2, true)]                   // a mark belongs to its letter
    public static void WhereACutDoesHarm(string text, int at, bool harm) => Assert.Equal(harm, LineBreaks.IsHarmfulCut(text, at));

    [Fact]
    public static void OneWarningIsGivenForAColumnAndNamesTheFirstPageItIsSeenOn()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        for (int i = 0; i < 3; i++) table.AddColumn(50);
        for (int i = 0; i < 300; i++) table.AddRow("Row " + i, i < 100 ? "1" : "123,456,789.00", i < 200 ? "2" : "987,654,321.00");

        var cuts = Cuts(doc);
        Assert.Equal(2, cuts.Count);
        var pages = PageContent.OfAll(doc.ToArray());
        for (int i = 0; i < 2; i++)
        {
            string first = i == 0 ? "123,456," : "987,654,";
            int page = Enumerable.Range(0, pages.Count).First(n => pages[n].AllText.Contains(first)) + 1;
            Assert.Equal(page, cuts[i].PageNumber);
            Assert.Contains($"in column {i + 2} of a table in the text of a section on page {page},", cuts[i].Message);
        }
        True(cuts[0].PageNumber > 1 && cuts[1].PageNumber > cuts[0].PageNumber, "the two columns are cut on different pages");
    }

    [Fact]
    public static void InARowThatIsDividedThePageIsThatOfTheWord()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        table.AddColumn(60);
        table.AddColumn();
        table.AddRow(string.Concat(Enumerable.Repeat("word\n", 80)) + "123,456,789,000.00", "beside it");
        Assert.Equal(2, Assert.Single(Cuts(doc)).PageNumber);

        // Also in a paragraph with a border, and in rows that a cell joins.
        table.Rows[0][0].Blocks.OfType<Paragraph>().First().Borders = Borders.All(PdfPen.Black());
        Assert.Equal(2, Assert.Single(Cuts(doc)).PageNumber);
        table.Rows.Clear();
        var row = table.AddRow();
        row.AddCell(string.Concat(Enumerable.Repeat("word\n", 80)) + "123,456,789,000.00", rowSpan: 2);
        row.AddCell("beside it");
        table.AddRow("and beneath");
        Assert.Equal(2, Assert.Single(Cuts(doc)).PageNumber);
    }

    [Fact]
    public static void TheWidthNamedCountsIndentsPaddingAndBorders()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        table.CellPadding = 7;
        table.AddColumn(60);
        var paragraph = table.AddRow()[0].AddParagraph("a 123,456,789.00");
        (paragraph.LeftIndent, paragraph.RightIndent, paragraph.Padding) = (9, 5, 3);
        paragraph.Borders = Borders.All(PdfPen.Black(2));
        double enough = WidthNamed(Assert.Single(Cuts(doc)));
        table.Columns[0].Width = enough;
        Assert.Empty(Cuts(doc));
        table.Columns[0].Width = enough - 0.05;
        Assert.Single(Cuts(doc));

        // A first line that starts further right than the others.
        paragraph.Borders = null;
        paragraph.FirstLineIndent = 11;
        table.Rows.Clear();
        var second = table.AddRow()[0].AddParagraph("123,456,789.00");
        (second.LeftIndent, second.FirstLineIndent) = (4, 11);
        table.Columns[0].Width = 60;
        table.Columns[0].Width = enough = WidthNamed(Assert.Single(Cuts(doc)));
        Assert.Empty(Cuts(doc));
        table.Columns[0].Width = enough - 0.05;
        Assert.Single(Cuts(doc));
    }

    [Fact]
    public static void ACellAcrossColumnsIsNamedByAllOfThem()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        for (int i = 0; i < 4; i++) table.AddColumn(20);
        var row = table.AddRow("a");
        row.AddCell("123,456,789.00", columnSpan: 2);
        row.AddCell("b");
        var warning = Assert.Single(Cuts(doc));
        Assert.Contains("in a cell across columns 2 to 3 of a table", warning.Message);
        Assert.Contains("These columns are 40 points wide", warning.Message);
    }

    [Fact]
    public static void WhatIsNotInAColumnOfATextWidthGivesNoWarning()
    {
        // In the text of a section, in a frame, and in a frame that is in a cell.
        const string number = "123,456,789,123,456.00";
        var doc = NewDocument();
        doc.PageSetup.Margins = new Margins(72, 280, 72, 280);
        var section = doc.AddSection();
        section.AddParagraph(number);
        section.AddTextFrame(0, 300, 40).AddParagraph(number);
        var table = section.AddTable();
        table.AddColumn();
        var cell = table.AddRow()[0];
        cell.AddTextFrame(0, 400, 40).AddParagraph(number);
        Assert.Empty(Cuts(doc));

        // The word beside the frame in the cell is reported, once.
        cell.AddParagraph(number);
        cell.AddTextFrame(0, 500, 40).AddParagraph("987,654,321,123.00");
        Assert.StartsWith($"\"{number}\"", Assert.Single(Cuts(doc)).Message);
    }

    [Fact]
    public static void ATableInACellAndATableInAFooterAreNamedByTheirPlace()
    {
        var doc = NewDocument();
        var section = doc.AddSection();
        var outer = section.AddTable();
        outer.AddColumn(200);
        var cell = outer.AddRow()[0];
        cell.AddParagraph("The outer cell");
        var inner = cell.AddTable();
        inner.AddColumn();
        inner.AddColumn(50);
        inner.AddRow("x", "123,456,789.00");
        var footer = section.Footer.AddTable();
        footer.AddColumn(30);
        footer.AddRow("Confidential");
        section.AddPageBreak();
        section.AddParagraph("The second page has the footer too");

        var cuts = Cuts(doc);
        Assert.Equal(2, cuts.Count);
        var inCell = cuts.Single(warning => ReferenceEquals(warning.Source, inner));
        Assert.Contains("in column 2 of a table in a cell of another table on page 1", inCell.Message);
        Assert.Contains("in column 1 of a table in the footer on page 1", cuts.Single(warning => ReferenceEquals(warning.Source, footer)).Message);
    }

    [Fact]
    public static void AColumnWithoutRoomIsReportedOnceOnly()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        table.AddColumn(468);
        table.AddColumn();
        table.AddRow("one", "three");
        doc.Render();
        Assert.Equal(LayoutWarningKind.ColumnWithoutRoom, Assert.Single(doc.Warnings).Kind);

        // One that was given a width too small for a letter has no other warning.
        table.Columns[1].Width = 5;
        table.Columns[0].Width = 100;
        Assert.Single(Cuts(doc));
    }

    private static Table OfEqualColumns(Document doc, int columns, params string[] texts)
    {
        var table = doc.AddSection().AddTable();
        foreach (string text in texts) table.AddRow([.. Enumerable.Repeat(text, columns)]);
        return table;
    }

    /// <summary>
    /// Where no column has a width, and there are so many that the padding leaves a letter no room, the letters run over one another.
    /// There was no warning at all (NUXPDF-322). One says it for the table, as no width that it could name for one column is there for all.
    /// </summary>
    [Theory]
    [InlineData(40, "total", "words or numbers are cut in two, as \"total\" after \"t\"")]
    [InlineData(60, "total", "words or numbers are cut in two, as \"total\" after \"t\", and letters run over the edges of their cells")]
    [InlineData(450, "total", "words or numbers are cut in two, as \"total\" after \"t\", and letters run over the edges of their cells")]
    [InlineData(100, "W", "letters run over the edges of their cells")]
    [InlineData(60, "W", "letters run over the edges of their cells")]
    [InlineData(60, "5", "letters run over the edges of their cells")]
    [InlineData(60, "a b c", "letters run over the edges of their cells")]
    public static void ATableOfTooManyColumnsHasOneWarning(int columns, string text, string happens)
    {
        var doc = NewDocument();
        var table = OfEqualColumns(doc, columns, text, text, text);
        var warning = Assert.Single(Cuts(doc));
        Assert.Single(doc.Warnings);
        Assert.Same(table, warning.Source);
        Assert.StartsWith($"All {columns} columns of a table in the text of a section on page 1, the table that begins \"{text}\", are too narrow for what is in them: {happens}. They need ", warning.Message);
        Assert.EndsWith(" points together, and the table has room for 468: it has too many columns for the page. Use fewer columns, a smaller font or CellPadding, landscape or larger paper, or divide the table into several.", warning.Message);
        // What is said of the room is so: with as much, all is right.
        double needed = double.Parse(Regex.Match(warning.Message, @"need ([\d.]+) points").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        doc.PageSetup.Size = new PageSize(needed + 144, 792);
        Assert.Empty(Cuts(doc));
    }

    [Theory]
    [InlineData(40, "5")]
    [InlineData(30, "W")]
    [InlineData(20, "a b c")]
    [InlineData(60, "")]
    public static void ATableOfManyColumnsThatLooksRightHasNone(int columns, string text)
    {
        var doc = NewDocument();
        OfEqualColumns(doc, columns, text, text);
        Assert.Empty(Cuts(doc));
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void ATableOfTooManyColumnsOverSeveralPagesHasOneWarningOnThePageWhereItStarts()
    {
        var doc = NewDocument();
        var section = doc.AddSection();
        var table = section.AddTable();
        table.AddHeaderRow([.. Enumerable.Repeat("", 60)]);
        for (int i = 0; i < 200; i++) table.AddRow([.. Enumerable.Repeat(i < 100 ? "" : "7", 60)]);
        int pages = doc.Render().Pages.Count;
        var warning = Assert.Single(Cuts(doc));
        True(pages > 3 && warning.PageNumber > 1 && warning.PageNumber < pages, "the page of the first digit");

        // With a header row that is repeated and has the fault too.
        foreach (var cell in table.Rows[0].Cells) cell.AddParagraph("W");
        Equal(1, Assert.Single(Cuts(doc)).PageNumber);
    }

    [Fact]
    public static void TablesInCellsHaveAWarningEachAndAFooterHasOne()
    {
        var doc = NewDocument();
        var section = doc.AddSection();
        var outer = section.AddTable();
        var row = outer.AddRow("", "");
        var inner = new List<Table>();
        foreach (var cell in row.Cells)
        {
            inner.Add(cell.AddTable());
            inner[^1].AddRow([.. Enumerable.Repeat("8", 40)]);
        }
        var cuts = Cuts(doc);
        Equal(2, cuts.Count);
        for (int k = 0; k < 2; k++)
        {
            Assert.Same(inner[k], cuts[k].Source);
            Assert.StartsWith("All 40 columns of a table in a cell of another table on page 1", cuts[k].Message);
            Assert.Contains("it has too many columns for the room it has.", cuts[k].Message);
        }

        var second = NewDocument();
        section = second.AddSection();
        section.Footer.AddTable().AddRow([.. Enumerable.Repeat("8", 90)]);
        for (int i = 0; i < 3; i++) { section.AddParagraph("text"); section.AddPageBreak(); }
        Assert.Contains("of a table in the footer on page 1", Assert.Single(Cuts(second)).Message);
    }

    [Fact]
    public static void OnlyTheColumnsThatAreTooNarrowAreCountedAndWhereThereIsRoomTheyAreToBeWider()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        table.AddColumn(100);
        for (int i = 0; i < 5; i++) table.AddColumn(5);
        table.AddRow("Name", "W", "W", "W", "W", "W");
        var warning = Assert.Single(Cuts(doc));
        Assert.StartsWith("Columns 2, 3, 4, 5 and 6 of a table in the text of a section on page 1, the table that begins \"Name\", are too narrow for what is in them: letters run over the edges of their cells. Give them more width: ", warning.Message);
        double enough = WidthNamed(warning);
        foreach (var column in table.Columns.Skip(1)) column.Width = enough;
        Assert.Empty(Cuts(doc));
        foreach (var column in table.Columns.Skip(1)) column.Width = 5;

        // Two columns are as they were: none for a letter that runs over, and one for each word.
        table.Rows.Clear();
        table.AddRow("Name", "W", "W");
        Assert.Empty(Cuts(doc));
        table.AddRow("Name", "total", "total");
        Assert.All(Cuts(doc), warning => Assert.StartsWith("\"total\" in column ", warning.Message));
        Equal(2, doc.Warnings.Count);
    }

    /// <summary>Words that are cut keep the warning that names their column and its width where there is room for that (NUXPDF-322).</summary>
    [Fact]
    public static void LettersThatRunOverDoNotHideTheColumnsWithWordsThatAreCut()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        for (int i = 0; i < 7; i++) table.AddColumn(20);
        for (int i = 0; i < 3; i++) table.AddColumn(12);
        for (int i = 0; i < 2; i++) table.AddColumn(50);
        table.AddRow("1", "2", "3", "4", "5", "6", "7", "W", "W", "W", "1,597,655,039.41", "21,597,655,039.41");
        var cuts = Cuts(doc);
        Equal(3, cuts.Count);
        Assert.StartsWith("Columns 8, 9 and 10 of a table", cuts[0].Message);
        Assert.StartsWith("\"1,597,655,039.41\" in column 11 of a table", cuts[1].Message);
        Assert.StartsWith("\"21,597,655,039.41\" in column 12 of a table", cuts[2].Message);
        for (int i = 7; i < 12; i++) table.Columns[i].Width = WidthNamed(cuts[i < 10 ? 0 : i - 9]);
        Assert.Empty(Cuts(doc));
        Assert.Empty(doc.Warnings);
    }

    /// <summary>A name and the days of a month: the narrow columns alone would have room, and with the name they have not.</summary>
    [Fact]
    public static void TheOtherColumnsCountForTheRoomThereIs()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        table.AddColumn(60);
        for (int day = 1; day <= 31; day++) table.AddColumn();
        table.AddHeaderRow(["Name", .. Enumerable.Range(1, 31).Select(day => day.ToString(System.Globalization.CultureInfo.InvariantCulture))]);
        string message = Assert.Single(Cuts(doc)).Message;
        Assert.Matches("^22 of the 32 columns of a table .* With the other columns they need [0-9.]+ points together, and the table has room for 468: it has too many columns for the page", message);
    }

    /// <summary>Three long words are no reason to speak of too many columns: each has its width.</summary>
    [Fact]
    public static void ThreeColumnsWithLongWordsAreNamedEach()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        for (int i = 0; i < 3; i++) table.AddColumn(40);
        table.AddRow(new string('n', 30), new string('n', 38), new string('n', 45));
        var cuts = Cuts(doc);
        Equal(3, cuts.Count);
        for (int i = 0; i < 3; i++) Assert.Contains($"in column {i + 1} of a table", cuts[i].Message);
        True(WidthNamed(cuts[2]) > WidthNamed(cuts[0]), "each names the width for its own word");
    }

    /// <summary>Three columns that are too narrow, and can have the width that is named, each have their own warning.</summary>
    [Fact]
    public static void ColumnsThatCanBeWiderAreNamedEach()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        for (int i = 0; i < 4; i++) table.AddColumn(40);
        table.AddRow("123,456.00", "123,456.00", "123,456.00", "123,456.00");
        var cuts = Cuts(doc);
        Equal(4, cuts.Count);
        foreach (var column in table.Columns) column.Width = WidthNamed(cuts[0]);
        Assert.Empty(Cuts(doc));
    }

    /// <summary>The same in boxes: their share is less than a point, and with a padding no warning named them either (NUXPDF-322).</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public static void BoxesThatAreTooNarrowForALetterAreReported(double padding)
    {
        var doc = NewDocument();
        var row = doc.AddSection().AddSideBySide().AddBox(3).AddSideBySide();
        row.Gap = 0;
        for (int k = 0; k < 4; k++)
        {
            var box = row.AddBox();
            box.Padding = padding;
            box.AddParagraph("total");
        }
        string message = Assert.Single(Cuts(doc)).Message;
        Assert.StartsWith("All 4 boxes of a row in a box on page 1, the one that begins \"total\", are too narrow for what is in them: words or numbers are cut in two, as \"total\" after \"t\", and letters run over the edges of their boxes.", message);
        Assert.Contains("it has too many boxes for the room it has. Use fewer boxes,", message);
    }

    [Fact]
    public static void AListItemThatIsLaidOutTwiceForItsMarkerIsReportedOnTheLineThatIsDrawn()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        table.AddColumn(50);
        var item = table.AddRow()[0].AddParagraph("12,345,678.00");
        (item.ListMarker, item.LeftIndent, item.Alignment) = ("1000.", 10, TextAlignment.Right);
        Assert.Single(Cuts(doc));
    }

    [Fact]
    public static void ANumberAfterAnAddressInTheSameParagraphIsReported() =>
        Assert.StartsWith("\"1,597,655,039.41\"", Assert.Single(Cuts(InColumn(70, "www.example.com/a/long/address 1,597,655,039.41"))).Message);

    [Fact]
    public static void AColumnAndACellAcrossItAndTheNextAreTwoWarningsWithTheirOwnWidths()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        table.AddColumn(40);
        table.AddColumn(40);
        table.AddRow("12345678901", "x");
        table.AddRow().AddCell("12345678901234567890123", columnSpan: 2);
        var cuts = Cuts(doc);
        Assert.Equal(2, cuts.Count);
        Assert.Contains("The column is 40 points wide", cuts[0].Message);
        Assert.Contains("These columns are 80 points wide", cuts[1].Message);
        True(WidthNamed(cuts[0]) < 80 && WidthNamed(cuts[1]) > 100, "each names the width for its own words");
    }

    [Fact]
    public static void AWordWhoseFirstCutDoesNoHarmIsReportedForALaterOne()
    {
        var warning = Assert.Single(Cuts(InColumn(58, "ABCD-123456789012345")));
        Assert.Matches("cut in two after \"ABCD-1.*[0-9]\" and", warning.Message);
    }

    [Fact]
    public static void WhatIsCutInAFrameInTheCellDoesNotCountForTheWidthOfItsColumn()
    {
        var doc = InColumn(40, "12345678901");
        double alone = WidthNamed(Assert.Single(Cuts(doc)));
        doc.Sections[0].Blocks.OfType<Table>().Single().Rows[0].Cells[0].AddTextFrame(300, 300, 60).Content.AddParagraph(new string('8', 40));
        Assert.Equal(alone, WidthNamed(Assert.Single(Cuts(doc))));
    }

    [Theory]
    [InlineData("100000.")]
    [InlineData("Article 12")]
    public static void TheWidthNamedForAListItemIsThatOfItsFinalLayout(string marker)
    {
        // The width is enough, and one that is two points less is not.
        var doc = InColumn(60, "");
        var table = doc.Sections[0].Blocks.OfType<Table>().Single();
        var item = table.Rows[0].Cells[0].AddParagraph("12345678901234");
        (item.ListMarker, item.LeftIndent) = (marker, 18);
        double enough = WidthNamed(Assert.Single(Cuts(doc)));
        table.Columns[0].Width = enough;
        Assert.Empty(Cuts(doc));
        table.Columns[0].Width = enough - 2;
        Assert.Single(Cuts(doc));
    }

    // The width that is named is enough, and hardly more than that.
    private static void TheWidthNamedIsTheLeast(Document doc)
    {
        var table = doc.Sections[0].Blocks.OfType<Table>().Single();
        double enough = WidthNamed(Assert.Single(Cuts(doc)));
        table.Columns[0].Width = enough;
        Assert.Empty(Cuts(doc));
        table.Columns[0].Width = enough - 0.05;
        Assert.Single(Cuts(doc));
    }

    [Fact]
    public static void TheWidthNamedIsRoundedUp()
    {
        var font = new PdfFont(PdfFontFamily.Helvetica.Regular, 11);
        double padding = 2 * new Table().CellPadding;
        for (int k = 0; k < 40; k++)
        {
            string word = "Quantity" + new string((char)('a' + k % 26), 5 + k % 7);
            var doc = InColumn(40, word);
            doc.FontSize = 11;
            True(WidthNamed(Assert.Single(Cuts(doc))) >= font.MeasureWidth(word) + padding - 0.0002, "the width named for " + word);
            TheWidthNamedIsTheLeast(doc);
        }
    }

    [Fact]
    public static void TheWidestOfTheWordsThatAreCutDecidesWhereverItIs()
    {
        TheWidthNamedIsTheLeast(InColumn(50, "1234567890123456", "12345678901", "123456789012"));
        TheWidthNamedIsTheLeast(InColumn(50, "12345678901 1234567890123456 123456789012"));
    }

    [Fact]
    public static void TheWidthNamedCountsTheHyphenOfASoftHyphen()
    {
        // Two points less than the hyphen needs and the word is whole all the same, but its hyphen is not there.
        double width = new PdfFont(PdfFontFamily.Helvetica.Regular, 10).MeasureWidth("Hochleistungs-");
        Near(Math.Ceiling((width + 2 * new Table().CellPadding) * 100 - 0.0001) / 100, WidthNamed(Assert.Single(Cuts(InColumn(40, "Hochleistungs\u00ADbohrer")))), "the width");
    }

    [Fact]
    public static void TheWidthNamedCountsTheKerningBetweenTwoTexts()
    {
        var doc = InColumn(40, "");
        doc.Font = PdfFontFamily.Arimo;
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 10);
        True(font.MeasureWidth("AV") < font.MeasureWidth("A") + font.MeasureWidth("V") - 0.5, "the font has kerning for the pair");
        doc.Sections[0].Blocks.OfType<Table>().Single().Rows[0].Cells[0].AddParagraph("QuantityA").AddText("Vquantity");
        TheWidthNamedIsTheLeast(doc);
    }

    [Theory]
    [InlineData(60, 1)]
    [InlineData(61, 0)]
    public static void NoColumnIsMadeForATextOfMoreThanSixtyCharacters(int length, int warnings) =>
        Assert.Equal(warnings, Cuts(InColumn(58, new string('n', length))).Count);

    [Theory]
    [InlineData("a@b.example", true)]
    [InlineData("a.b@mail.example.org", true)]
    [InlineData("www.example", true)]
    [InlineData("ftp://x", true)]
    [InlineData("mailto:a@b", true)]
    [InlineData("example.com/a/1,234,567", true)]
    [InlineData("/var/log", true)]
    [InlineData("../a/b", true)]
    [InlineData("C:\\Users\\x", true)]
    [InlineData("a@b", false)]
    [InlineData("N/A/12", false)]
    [InlineData("No./Qty/12", false)]
    [InlineData("qty3@1,597.41", false)]
    [InlineData("KW51/2026/12", false)]
    [InlineData("b@c", false)]
    [InlineData("//b", true)]
    [InlineData("Quantity/Amount", null)]
    [InlineData("Quantity\\Amount", null)]
    [InlineData("@quantity", null)]
    [InlineData("quantity@", null)]
    [InlineData("31/12/2026", null)]
    public static void WhatIsAnAddress(string text, bool? address) => Assert.Equal(address, LineBreaks.IsAddress(text));

    [Theory]
    [InlineData("N/A/1,597,655,039.41")]
    [InlineData("qty3@1,597,655.41")]
    [InlineData("qty3@EUR1,597,655,039")]
    [InlineData("N/A/1.597.655.039,41")]
    [InlineData("Qty:N/A/1,597,655,039.41")]
    [InlineData("12kg/m/1,597,655,039.41EUR")]
    [InlineData("N/A/1\u00A0597\u00A0655\u00A0039,41")]
    [InlineData("N/A/1\u202F597\u202F655\u202F039,41")]
    [InlineData("N/A/1\u2019597\u2019655\u2019039.41")]
    [InlineData("qty3@1'597'655'039.41")]
    [InlineData("N/A/1,59,76,55,039.41")]
    public static void AnAmountInWhatOnlyLooksLikeAnAddressIsReported(string text) =>
        Assert.Contains($"\"{text}\"", Assert.Single(Cuts(InColumn(58, text))).Message);

    [Theory]
    [InlineData("https://example.org/a/1,597,655,039.41")]
    [InlineData("example.org/orders/1,597,655,039.41")]
    [InlineData("maximiliane@averylongname.example/1,597,655,039")]
    [InlineData("a:1,597,655,039.41@averylongname.example")]
    [InlineData("example.org/@averylongname/1,597,655,039.41")]
    [InlineData("/reports/2026/1,597,655,039.41")]
    [InlineData("\\\\server\\share\\1,597,655,039.41")]
    [InlineData("KW51/2026/1597655039")]                          // the number of an order, which a path has too
    [InlineData("orders/2026/1597655039/lines/12345678901")]
    [InlineData("packages/name@10.120.130.140")]
    [InlineData("packages/averylongname/2.100.200.300")]
    [InlineData("Qty/averylongnameofacolumn/x")]
    [InlineData("AB/CD-1234567890/2026-12-26")]
    [InlineData("N/A/1597655039.41")]                             // so the guide says
    [InlineData("orders/2026/12,34,56,78,90,12")]
    public static void InAnAddressOrACodeNoCutIsReported(string text) => Assert.Empty(Cuts(InColumn(50, text)));

    [Theory]
    [InlineData("1,597,655.41", 6, true)]
    [InlineData("1,597,655.41", 11, true)]
    [InlineData("x/1,597,655/y", 5, true)]
    [InlineData("x/1,597,655/y", 2, false)]                       // in front of it
    [InlineData("x/1,597,655,", 11, false)]                       // and behind it
    [InlineData("1.597.655,41", 4, true)]
    [InlineData("1.597.655", 4, false)]
    [InlineData("1234.56", 2, false)]
    [InlineData("1234567", 3, false)]
    [InlineData("1,23,456", 3, true)]                             // as in India
    [InlineData("15,97,655.41", 11, true)]
    [InlineData("1,23,45", 3, false)]
    [InlineData("1,2,345", 3, false)]
    [InlineData("1'597'655", 7, true)]
    [InlineData("1\u00A0597\u202F655", 7, false)]                 // two kinds are two numbers
    [InlineData("1\u00A0597\u202F655", 3, true)]
    [InlineData("5\u00A01,597.41", 4, true)]                       // beside another number
    [InlineData("5\u00A01,597.41", 1, false)]
    [InlineData("10.120.130.140", 5, false)]
    [InlineData("12,3456", 4, false)]
    [InlineData("1,597,655.41.2", 4, false)]
    [InlineData("1234,567", 2, false)]
    public static void WhatIsAnAmount(string text, int at, bool amount) => Assert.Equal(amount, LineBreaks.IsInAmount(text, at));

    [Fact]
    public static void ADocumentThatIsLaidOutMoreThanOnceHasOneWarning()
    {
        // The contents list and the number of pages ask for a second pass.
        var doc = NewDocument();
        var section = doc.AddSection();
        section.AddTableOfContents();
        section.AddParagraph("Pages: ").AddPageCount();
        for (int i = 0; i < 80; i++) section.AddHeading("Heading " + i);
        var table = section.AddTable();
        table.AddColumn(70);
        table.AddRow("1,597,655,039.41");
        var warning = Assert.Single(Cuts(doc));
        True(warning.PageNumber > 2 && warning.PageNumber == doc.Render().Pages.Count, "the page where it is in the end");
    }

    [Fact]
    public static void WhatWasCutBeforeAListItemWasLaidOutBesideItsMarkerDoesNotCount()
    {
        var doc = InColumn(80, "");
        var item = doc.Sections[0].Blocks.OfType<Table>().Single().Rows[0].Cells[0].AddParagraph("1,597,655,039.4");
        (item.Alignment, item.ListMarker, item.LeftIndent, item.FirstLineIndent) = (TextAlignment.Center, "Article 12", 10, 25);
        Near(90.28, WidthNamed(Assert.Single(Cuts(doc))), "the width");
    }
}

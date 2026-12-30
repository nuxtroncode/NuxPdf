using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Carried forward and brought forward rows (<see cref="Table.AddCarriedForwardRow"/>, NUXPDF-195). Those in random tables are in <see cref="CarriedRowsRandomTests"/>.
/// </summary>
public static class CarriedRowsTests
{
    /// <summary>A table with the two rows on pages with room for a height; every row is 20 points high.</summary>
    private static (Document Doc, Table Table) Small(double room = 100, bool tagged = false, bool forward = true, bool brought = true, int headers = 0)
    {
        var doc = new Document { Tagged = tagged, FontSize = 10 };
        doc.Styles.Normal.SpaceAfter = 0;
        doc.Styles.Normal.LineHeight = 10;
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(300, room + 40), Margins = new Margins(20) };
        var table = section.AddTable();
        table.CellPadding = 5;
        for (int i = 0; i < headers; i++) table.AddHeaderRow("head", "h");
        if (forward) table.AddCarriedForwardRow("carried").AddCell().AddParagraph().AddCarriedValue();
        if (brought) table.AddBroughtForwardRow("brought").AddCell().AddParagraph().AddCarriedValue();
        return (doc, table);
    }

    private static void Rows(this Table table, int count, int from = 1) { for (int i = from; i < from + count; i++) table.AddRow($"r{i}", "x").CarriedValues.Add($"={i}"); }

    private static List<PageContent> PagesOf(Document doc) => PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()));
    /// <summary>The first cell of each row of each page, from the top, with the value where there is one.</summary>
    private static string Shown(Document doc) => string.Join(" / ", PagesOf(doc).Select(page => string.Join(" ",
        page.Texts.Where(run => run.Shown.Trim() is not ("" or "x" or "h")).OrderBy(run => Math.Round(run.Y)).ThenBy(run => run.X).Select(run => run.Shown.Trim()))));

    [Fact]
    public static void EachPageTheTableGoesOnFromEndsWithTheRowAndTheNextStartsWithTheOther()
    {
        var (doc, table) = Small(headers: 1);
        table.Rows(6);
        Equal("head r1 r2 r3 carried =3 / head brought =3 r4 r5 r6", Shown(doc));
        Assert.Empty(doc.Warnings);
        // The two are none of the rows of the table.
        Equal((7, 1), (table.Rows.Count, table.HeaderRowCount));
        // The row stands right beneath the last one.
        var first = PagesOf(doc)[0];
        Near(20, first.Texts.Single(run => run.Shown == "carried").Y - first.Texts.Single(run => run.Shown == "r3").Y);
    }

    [Fact]
    public static void ATableOnOnePageShowsNeitherAndItsLastRowsMayHaveTheRoomOfTheRow()
    {
        var (doc, table) = Small();
        table.Rows(5);
        Equal("r1 r2 r3 r4 r5", Shown(doc));
        table.Rows(4, from: 6);
        Equal("r1 r2 r3 r4 carried =4 / brought =4 r5 r6 r7 carried =7 / brought =7 r8 r9", Shown(doc));
        // With one row less all that is left fits.
        table.Rows.RemoveAt(8);
        Equal("r1 r2 r3 r4 carried =4 / brought =4 r5 r6 r7 r8", Shown(doc));
    }

    [Fact]
    public static void ATableCanHaveOneOfThem()
    {
        var (doc, table) = Small(brought: false);
        table.Rows(6);
        Equal("r1 r2 r3 r4 carried =4 / r5 r6", Shown(doc));
        (doc, table) = Small(forward: false);
        table.Rows(6);
        Equal("r1 r2 r3 r4 r5 / brought =5 r6", Shown(doc));
    }

    [Fact]
    public static void ARowWithoutValuesLeavesTheValueAndBeforeTheFirstThereIsNone()
    {
        var (doc, table) = Small(60);
        table.AddRow("a", "x");
        table.AddRow("b", "x");
        table.AddRow("c", "x").CarriedValues.Add("=c");
        table.AddRow("d", "x");
        table.AddRow("e", "x");
        Equal("a b carried / brought c carried =c / brought =c d e", Shown(doc));
        // A header row has what the table starts with.
        table.Rows.Insert(0, new TableRow());
        table.Rows[0].AddCell("head");
        table.Rows[0].CarriedValues.Add("=0");
        table.HeaderRowCount = 1;
        doc.Sections[0].PageSetup.Size = new PageSize(300, 120);
        Assert.StartsWith("head a b carried =0 / head brought =0 c carried =c / ", Shown(doc));
    }

    [Fact]
    public static void ARowCanHaveSeveralValuesAndOneThatIsNotThereIsEmpty()
    {
        var (doc, table) = Small(60, brought: false);
        table.Rows(1);
        table.Rows[0].CarriedValues.Add("two");
        table.Rows(5, from: 2);
        table.Rows[1].CarriedValues.Add(null!);
        table.Rows[2].CarriedValues.Add("deux");
        table.Rows[3].CarriedValues.Add("zwei");
        var forward = (Paragraph)table.CarriedForwardRow!.Cells[1].Blocks[0];
        forward.AddText(" ");
        forward.AddCarriedValue(1, new TextStyle { Bold = true }).AddText("|").AddCarriedValue(7);
        Equal("r1 r2 carried =2 | / r3 r4 carried =4 zwei | / r5 r6", Shown(doc));
        Assert.Contains("Bold", PagesOf(doc)[1].Texts.Single(run => run.Shown == "zwei").Font);
        Assert.Throws<ArgumentOutOfRangeException>(() => forward.AddCarriedValue(-1));
    }

    [Fact]
    public static void ADividedRowCountsWhereItStarts()
    {
        var (doc, table) = Small();
        table.Rows(1);
        var tall = table.AddRow();
        var cell = tall.AddCell();
        for (int i = 1; i <= 12; i++) cell.AddParagraph($"line{i}");
        tall.AddCell("x");
        tall.CarriedValues.Add("=tall");
        table.Rows(1, from: 3);
        string shown = Shown(doc);
        Assert.Matches(@"^r1 line1 .* carried =tall / brought =tall line\d+ .*line12 r3$", shown);
    }

    [Fact]
    public static void AJoinedRowCountsWhereItStartsAlsoBesideACellFromAbove()
    {
        // The large text of the second row has no room on the page where the cell from above goes on beside it: the row starts where that text is.
        int waits = 0;
        for (int lines = 4; lines < 24; lines++)
        {
            var (doc, table) = Small();
            table.Rows(1);
            var one = table.AddRow();
            var joined = one.AddCell("", rowSpan: 2);
            joined.Blocks.Clear();
            for (int i = 1; i <= lines; i++) joined.AddParagraph($"line{i}");
            one.AddCell("a");
            one.CarriedValues.Add("=a");
            var two = table.AddRow();
            two.AddCell("bb").TextStyle.FontSize = 40;
            ((Paragraph)two.Cells[0].Blocks[0]).LineHeight = 40;
            two.CarriedValues.Add("=b");
            table.Rows(2, from: 9);
            var pages = PagesOf(doc);
            string last = "";
            for (int i = 0; i < pages.Count; i++)
            {
                bool Has(string text) => pages[i].Texts.Any(run => run.Shown == text);
                string? Value(string row) => pages[i].Texts.SkipWhile(run => run.Shown != row).Skip(1).FirstOrDefault()?.Shown;
                if (Value("brought") is { } brought) Equal(last, brought, $"{lines} lines, brought on page {i + 1}");
                foreach (var (text, value) in new[] { ("r1", "=1"), ("a", "=a"), ("bb", "=b"), ("r9", "=9"), ("r10", "=10") }) if (Has(text)) last = value;
                if (Value("carried") is not { } carried) continue;
                Equal(last, carried, $"{lines} lines, carried on page {i + 1}");
                if (last == "=a") waits++;
            }
            Equal("=10", last);
        }
        True(waits > 0, "some page ends before the second row starts");
    }

    [Fact]
    public static void RowsKeptTogetherAndNotesLeaveRoomForTheRow()
    {
        var (doc, table) = Small();
        table.Rows(6);
        table.Rows[3].KeepWithNext = true;
        Equal("r1 r2 r3 carried =3 / brought =3 r4 r5 r6", Shown(doc));
        // The note, its line and its space need more than a row.
        (doc, table) = Small(140);
        table.Rows(9);
        ((Paragraph)table.Rows[1].Cells[0].Blocks[0]).AddFootnote("note");
        var pages = PagesOf(doc);
        var (carried, note) = (pages[0].Texts.Single(run => run.Shown == "carried"), pages[0].Texts.Single(run => run.Shown == "note"));
        True(carried.Y < note.Y - 8, "the row is above the note");
        Equal(pages[0].Texts.Last(run => run.Shown.StartsWith('=')).Shown, pages[1].Texts.First(run => run.Shown.StartsWith('=')).Shown);
    }

    /// <summary>Checks that every page the table goes on from has the row, and the next the other, at their places.</summary>
    private static void BothOnEveryPage(Document doc, string what)
    {
        var pages = PagesOf(doc);
        CarriedRowsRandomTests.CheckPlaces(doc, pages, what);
        bool Has(int page, string text) => pages[page].Texts.Any(run => run.Shown.StartsWith(text, StringComparison.Ordinal));
        var held = Enumerable.Range(0, pages.Count).Where(page => Has(page, "r") || Has(page, "d:")).ToList();
        for (int i = 0; i < held.Count; i++) Equal((i > 0, i < held.Count - 1), (Has(held[i], "d:"), Has(held[i], "c:")), $"{what}: brought and carried on page {held[i] + 1}");
        // Neither is left out, and no note starts on another page than its mark.
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void NotesLeaveRoomForTheRowWhereverTheirMarksAre()
    {
        // The mark is in a row of its own, in a line of a row that is divided, or in joined rows; the notes are of every length, up to several pages.
        foreach (string kind in new[] { "row", "divided", "joined" })
            for (int at = 0; at < 6; at++)
                for (int words = 1; words < 400; words += words < 90 ? 8 : 25)
                {
                    var (doc, table) = Small(160, forward: false, brought: false, headers: 1);
                    table.AllowRowsToSplit = kind != "row";
                    table.AddCarriedForwardRow("sum").AddCell().AddParagraph("c:").AddCarriedValue();
                    table.AddBroughtForwardRow("sum").AddCell().AddParagraph("d:").AddCarriedValue();
                    table.Rows(at);
                    var row = table.AddRow();
                    var cell = row.AddCell("r0", rowSpan: kind == "joined" ? 3 : 1);
                    row.AddCell("x");
                    for (int line = 0; kind != "row" && line < 9; line++) cell.AddParagraph("r0");
                    cell.AddParagraph("r0").AddFootnote(string.Join(" ", Enumerable.Repeat("note", words)));
                    for (int joined = 0; kind == "joined" && joined < 2; joined++) table.AddRow("x");
                    table.Rows(9, from: 20);
                    BothOnEveryPage(doc, $"{kind}, {at} rows above, {words} words");
                }
    }

    [Fact]
    public static void NotesOfTheLastRowsLeaveRoomWhereTheRestOfTheTableIsKeptOnThePage()
    {
        // All that is left of the table is lower than the carried forward row and would fit beneath the kept row, but not with the note of the last row.
        for (int above = 0; above < 6; above++)
            for (int words = 1; words < 70; words += 6)
            {
                var (doc, table) = Small(160, forward: false, brought: false);
                var forward = table.AddCarriedForwardRow("sum");
                forward.AddCell().AddParagraph("c:").AddCarriedValue();
                forward.MinHeight = 45;
                table.AddBroughtForwardRow("sum").AddCell().AddParagraph("d:").AddCarriedValue();
                table.Rows(above + 3);
                table.Rows[above].KeepWithNext = true;
                ((Paragraph)table.Rows[^1].Cells[0].Blocks[0]).AddFootnote(string.Join(" ", Enumerable.Repeat("note", words)));
                BothOnEveryPage(doc, $"{above} rows above, {words} words");
            }
    }

    [Fact]
    public static void RowsKeptTogetherThatFitOnAPageAsTheFirstOfTheTableStayTogether()
    {
        // Beneath the header row and above the carried forward row they fill the page. With a brought forward row, which the first page of a table does not have, they would not fit.
        var (doc, table) = Small(160, headers: 1);
        for (int i = 0; i < 4; i++) doc.Sections[0].Blocks.Insert(0, new Paragraph("text"));
        table.Rows(9);
        for (int i = 1; i <= 5; i++) table.Rows[i].KeepWithNext = true;
        Equal("text text text text / head r1 r2 r3 r4 r5 r6 carried =6 / head brought =6 r7 r8 r9", Shown(doc));
        // So does a tall row that is kept with the last.
        while (table.Rows.Count > 3) table.Rows.RemoveAt(3);
        for (int i = 0; i < 9; i++) table.Rows[1].Cells[0].AddParagraph("line");
        Equal("text text text text / head r1 " + string.Concat(Enumerable.Repeat("line ", 9)) + "r2", Shown(doc));
    }

    [Fact]
    public static void ARowStaysWithTheStartOfATallRowItIsKeptWith()
    {
        // The tall row has room on a page beneath the header rows and the brought forward row, but not with the carried forward row.
        var (doc, table) = Small(160, headers: 2);
        for (int i = 0; i < 4; i++) doc.Sections[0].Blocks.Insert(0, new Paragraph("text"));
        table.Rows(5);
        for (int i = 2; i <= 5; i++) table.Rows[i].KeepWithNext = true;
        for (int i = 0; i < 7; i++) table.Rows[5].Cells[0].AddParagraph("line");
        Equal("text text text text / head head r1 r2 r3 r4 line line carried =4 / head head brought =4 line line line line line r5", Shown(doc));
    }

    [Fact]
    public static void ARowThatHasNoRoomWithBothRowsOnAnyPageStaysWhereItFits()
    {
        // Its least height leaves 32 points of the page, and the two rows need 40. It fits beneath the first row.
        var (doc, table) = Small(160);
        table.Rows(5);
        table.Rows[1].MinHeight = 128;
        table.Rows[1].Cells[0].AddParagraph("more");
        table.Rows[0].KeepWithNext = true;
        Equal("r1 r2 more / r3 r4 r5", Shown(doc));
        Assert.Same(table, Assert.Single(doc.Warnings).Source);
    }

    [Fact]
    public static void AJustifiedLineWithTheValueAndTheNumberOfThePageReachesTheEdge()
    {
        var (doc, table) = Small(brought: false, forward: false);
        table.AddColumn(100);
        table.AddColumn(160, TextAlignment.Justify);
        table.AddCarriedForwardRow("carried").AddCell().AddParagraph().AddCarriedValue().AddText(" on page ").AddPageNumber().AddText(" and in words that need another line");
        table.Rows(40);
        var pages = PagesOf(doc);
        True(pages.Count > 10, $"{pages.Count} pages");
        for (int i = 0; i < pages.Count - 1; i++)
        {
            var line = pages[i].Texts.SkipWhile(run => run.Shown != "carried").Skip(1).ToList();
            Near(275, line.Where(run => Math.Abs(run.Y - line[0].Y) < 1).Max(run => run.ShownRight), $"page {i + 1}");
        }
    }

    [Fact]
    public static void APictureInARowLeavesRoomForBothRows()
    {
        var (doc, table) = Small(300, headers: 1);
        table.Rows(2);
        var row = table.AddRow();
        row.AddCell().AddImage(PdfImage.FromBytes(HostileFiles.PngOfZeros(60, 400, 2, 8)));
        row.AddCell("x");
        row.CarriedValues.Add("=picture");
        table.Rows(3, from: 4);
        Equal("head r1 r2 carried =2 / head brought =2 carried =picture / head brought =picture r4 r5 r6", Shown(doc));
        Assert.Empty(doc.Warnings);
        // The header row, the two rows and the padding of the row take 70 points.
        Near(230, Assert.Single(PagesOf(doc)[1].Pictures).Area.Height);
    }

    [Fact]
    public static void TheLinesAroundThemAreThoseBetweenRows()
    {
        var (doc, table) = Small();
        table.Border = new PdfPen(PdfColor.Black, 1);
        table.RowBorder = new PdfPen(PdfColor.Red, 1);
        table.Rows(6);
        // The line of the table is at the top of each page alone, and those between rows are everywhere else.
        foreach (var (page, between) in PagesOf(doc).Zip(["40 60 80 100 120", "40 60 80"]))
        {
            Equal("20", Lines(page, PdfColor.Black));
            Equal(between, Lines(page, PdfColor.Red));
        }

        static string Lines(PageContent page, PdfColor color) => string.Join(" ", page.Lines.Where(line => line.Color == color && line.Y1 == line.Y2).Select(line => Math.Round(line.Y1)).Distinct().Order());
    }

    [Fact]
    public static void TheNumberOfThePageIsThatOfTheRowsOwnPage()
    {
        // Ten pages, of which the last has no carried forward row: its numbers have one digit. The narrowest column that has room
        // for them in a table of fewer pages has it in this one.
        double narrowest = Enumerable.Range(60, 60).First(width => Make(12, width).TrueForAll(page => Heights(page) == 1));
        var pages = Make(40, narrowest);
        Equal(10, pages.Count);
        Assert.All(pages, page => Equal(1, Heights(page)));
        for (int i = 0; i < 9; i++)
        {
            string all = string.Concat(pages[i].Texts.Select(run => run.Shown)).Replace(" ", "");
            Assert.EndsWith($"CFpage{i + 1}={4 * (i + 1)}on{i + 1}", all);
            // The value and the number beside it end at the right edge of the cell.
            Near(275, pages[i].Texts[^1].Right, $"page {i + 1}");
        }

        List<PageContent> Make(int rows, double width)
        {
            var (doc, table) = Small(brought: false, forward: false);
            table.AddColumn(width);
            table.AddColumn(null, TextAlignment.Right);
            var row = table.AddCarriedForwardRow();
            row.AddCell().AddParagraph("CF page ").AddPageNumber();
            row.AddCell().AddParagraph().AddCarriedValue().AddText(" on ").AddPageNumber();
            table.Rows(rows);
            return PagesOf(doc);
        }

        static int Heights(PageContent page) => Math.Max(1, page.Texts.SkipWhile(run => !run.Shown.StartsWith("CF", StringComparison.Ordinal)).Select(run => Math.Round(run.Y)).Distinct().Count());
    }

    [Fact]
    public static void ARowWithoutAnyTextHasStartedToo()
    {
        var (doc, table) = Small(forward: true);
        table.Rows(3);
        var empty = table.AddRow();
        empty.MinHeight = 20;
        empty.CarriedValues.Add("=empty");
        table.Rows(3, from: 5);
        Equal("r1 r2 r3 carried =empty / brought =empty r5 r6 r7", Shown(doc));
    }

    [Fact]
    public static void AValueInAColumnWithoutRoomHasAWarning()
    {
        foreach (string value in new[] { "12", "1234567890.00" })
        {
            var (doc, table) = Small(200);
            bool none = value == "12";
            table.AddColumn(none ? 260 : null);
            table.AddColumn(none ? null : 50);
            for (int i = 0; i < 20; i++) table.AddRow("r").CarriedValues.Add(value);
            _ = PagesOf(doc);
            var warning = Assert.Single(doc.Warnings);
            Equal(none ? LayoutWarningKind.ColumnWithoutRoom : LayoutWarningKind.ColumnTooNarrow, warning.Kind);
            Assert.Same(table, warning.Source);
        }
    }

    [Fact]
    public static void WithoutRoomBothAreLeftOutAndAWarningSaysSo()
    {
        var (doc, table) = Small();
        table.Rows(4);
        table.Rows[1].Height = 100;
        table.Rows[2].Height = 100;
        Equal("r1 / r2 / r3 / r4", Shown(doc));
        Assert.All(doc.Warnings, warning => Equal(LayoutWarningKind.ContentClipped, warning.Kind));
        var said = doc.Warnings[0];
        Assert.Same(table, said.Source);
        Equal(1, said.PageNumber);
        Assert.Contains("goes on to the next page without its carried forward or brought forward row, first from page 1:", said.Message);
        Assert.Contains("longest value", said.Message);
        Assert.Contains("header rows", said.Message);
        Assert.Single(doc.Warnings, warning => warning.Source == table);
        // A page that is lower than the two rows ends all the same.
        (doc, table) = Small(30);
        table.Rows(4);
        Equal("r1 / r2 / r3 / r4", Shown(doc));
    }

    [Fact]
    public static void AValueThatIsTallerThanTheOthersHasRoom()
    {
        // Wherever it is, also where it ends a page: the pages end higher, so that every page has both rows.
        for (int at = 0; at < 12; at++)
        {
            var (doc, table) = Small(160);
            table.Rows(12);
            table.Rows[at].CarriedValues[0] = "=one two three four five six seven eight nine ten eleven twelve";
            var pages = PagesOf(doc);
            for (int i = 0; i < pages.Count; i++)
            {
                Assert.All(pages[i].Texts, run => True(run.Box.Y + run.Box.Height <= 180.01, $"{run.Shown} is in the margin"));
                Equal((i > 0, i < pages.Count - 1), (pages[i].Texts.Any(run => run.Shown == "brought"), pages[i].Texts.Any(run => run.Shown == "carried")), $"row {at}, page {i + 1}");
            }
            Assert.Empty(doc.Warnings);
        }
    }

    [Fact]
    public static void TheyAreArtifactsWithTheNumberOfTheirPageAndTheirLinksAreTagged()
    {
        var (doc, table) = Small(tagged: true, headers: 1);
        table.CarriedForwardRow!.Cells[0].AddParagraph("page ").AddPageNumber().AddText(" ").AddLink("site", "https://example.com/");
        table.BroughtForwardRow!.Cells[0].AddParagraph("on ").AddPageNumber();
        table.Rows(9);
        var pdf = RoundTrip(doc.Render());
        var pages = pdf.Pages.Select(PageContent.Of).ToList();
        True(pages.Count > 2, "three pages");
        for (int i = 0; i < pages.Count; i++)
        {
            Equal(i < pages.Count - 1, pages[i].Texts.Any(run => run.Value.StartsWith("carried", StringComparison.Ordinal) && run.Artifact != null), $"carried on page {i + 1}");
            Equal(i > 0, pages[i].Texts.Any(run => run.Value.StartsWith("brought", StringComparison.Ordinal) && run.Artifact != null), $"brought on page {i + 1}");
            string all = pages[i].AllText.Replace(" ", "");
            if (i < pages.Count - 1) Assert.Contains($"page{i + 1}site", all);
            if (i > 0) Assert.Contains($"on{i + 1}", all);
            // Every link is in the tags.
            foreach (var link in pdf.Pages[i].Dictionary.GetArray("Annots")?.Items ?? []) True(((PdfDictionary)link.Resolve()).ContainsKey("StructParent"), "the link has a tag");
        }
    }

    [Fact]
    public static void TheyAreRefusedWhereTheyCannotBe()
    {
        var refused = new List<(string Says, Action<Document, Section, Table> Make)>
        {
            ("a cell of another table", (_, section, table) => { section.Blocks.Remove(table); section.AddTable().AddRow().AddCell().Blocks.Add(table); }),
            ("header", (_, section, table) => { section.Blocks.Remove(table); section.Header.Blocks.Add(table); }),
            ("footer", (_, section, table) => { section.Blocks.Remove(table); section.Footer.Blocks.Add(table); }),
            ("text frame", (_, section, table) => { section.Blocks.Remove(table); section.AddTextFrame(100, 100).Content.Blocks.Add(table); }),
            ("carried value", (_, section, _) => section.AddParagraph("Outside").AddCarriedValue()),
            ("carried value", (_, _, table) => table.Rows[0].Cells[0].AddParagraph().AddCarriedValue()),
            ("carried value", (_, section, _) => section.AddParagraph("a").AddFootnote(new Paragraph("b").AddCarriedValue())),
            ("carried forward row", (_, _, table) => table.CarriedForwardRow!.Cells[0].AddParagraph("a").AddFootnote("b")),
            ("brought forward row spans 2 rows", (_, _, table) => table.BroughtForwardRow!.Cells[0].RowSpan = 2),
        };
        foreach (var (says, make) in refused)
        {
            var (doc, table) = Small();
            table.Rows(2);
            _ = doc.Render();
            make(doc, doc.Sections[0], table);
            foreach (var write in new Action[] { () => doc.Render(), () => doc.ToRtf() })
                Assert.Contains(says, Assert.Throws<InvalidOperationException>(write).Message);
        }
        var twice = Small().Table;
        Assert.Contains("already", Assert.Throws<InvalidOperationException>(() => twice.AddCarriedForwardRow("a")).Message);
        Assert.Contains("already", Assert.Throws<InvalidOperationException>(() => twice.AddBroughtForwardRow("a")).Message);
        Assert.Throws<ArgumentNullException>(() => new Table().AddCarriedForwardRow(null!));
        // Nothing was added by a call that failed.
        var empty = new Table();
        Assert.Throws<ArgumentNullException>(() => empty.AddBroughtForwardRow("a", null!));
        empty.AddBroughtForwardRow("a");
    }

    [Fact]
    public static void RtfDoesNotHaveThem()
    {
        var (doc, table) = Small();
        table.Rows(9);
        string rtf = doc.ToRtf();
        Assert.DoesNotContain("carried", rtf);
        Assert.DoesNotContain("brought", rtf);
        Assert.Contains("r9", rtf);
    }

    private sealed record Payment(string Name, decimal Amount);

    [Fact]
    public static void ATableFromAListHasThemToo()
    {
        var (doc, _) = Small();
        doc.Sections[0].Blocks.Clear();
        var payments = Enumerable.Range(1, 7).Select(i => new Payment($"r{i}", i)).ToList();
        var table = doc.Sections[0].AddTable<Payment>(CultureInfo.InvariantCulture);
        table.CellPadding = 5;
        table.AddColumn("Name", p => p.Name);
        table.AddColumn("Amount", p => p.Amount, "0.0");
        table.AddRows(payments);
        table.AddTotalRow("Total", 28m);
        table.AddCarriedForwardRow("carried").AddCell().AddParagraph().AddCarriedValue();
        table.AddBroughtForwardRow("brought").AddCell().AddParagraph().AddCarriedValue();
        decimal sum = 0;
        for (int i = 0; i < payments.Count; i++) table.Rows[table.HeaderRowCount + i].CarriedValues.Add("=" + (sum += payments[i].Amount).ToString("0", CultureInfo.InvariantCulture));
        string shown = Shown(doc);
        Assert.Contains("r3 3.0 carried =6 / Name Amount brought =6 r4 4.0", shown);
        Assert.EndsWith("r7 7.0 Total 28.0", shown);
    }

    [Fact]
    public static async Task ThreadsThatRenderOneDocumentGetTheSamePages()
    {
        var (doc, table) = Small(headers: 1);
        table.Rows(200);
        string alone = Shown(doc);
        var together = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Shown(doc))));
        Assert.All(together, shown => Equal(alone, shown));
    }
}

using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Rows of a table that stay on the page of the next row (<see cref="TableRow.KeepWithNext"/>, NUXPDF-156). The pages of
/// these tests hold ten rows of 20 points.
/// </summary>
public static class KeptRowTests
{
    private const int RowsOnAPage = 10;

    private static Document Small(out Section section)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 8 };
        doc.PageSetup = new PageSetup { Size = new PageSize(300, 20 * RowsOnAPage + 40), Margins = new Margins(20) };
        section = doc.AddSection();
        return doc;
    }

    /// <summary>A table with rows "r1", "r2" and so on of 20 points. The numbers are those of the rows that are kept.</summary>
    private static Table Rows(BlockContainer into, int count, IEnumerable<int> kept, bool header = false, string label = "r")
    {
        var table = into.AddTable();
        table.SpaceBefore = 0;
        table.CellPadding = 2;
        table.AddColumn();
        if (header) table.AddHeaderRow("H").Height = 20;
        for (int i = 1; i <= count; i++) table.AddRow(label + i).Height = 20;
        foreach (int i in kept) table.Rows[i - 1 + table.HeaderRowCount].KeepWithNext = true;
        return table;
    }

    private static IEnumerable<int> From(int first, int last) => Enumerable.Range(first, last - first + 1);

    /// <summary>
    /// The text of each page, with a line between two pages: as the page draws it, or as an independent reader finds it,
    /// which starts a program for each page.
    /// </summary>
    private static string Read(Document doc, bool independent = false)
    {
        byte[] pdf = TestOutput.Record(doc.ToArray());
        if (!independent) return string.Join(" | ", PageContent.OfAll(pdf).Select(page => page.AllText));
        int pages = PdfDocument.Open(pdf).Pages.Count;
        return string.Join(" | ", Enumerable.Range(1, pages).Select(page => IndependentReader.TextOf(pdf, page: page).Trim()));
    }

    private static string R(int first, int last, string label = "r") => string.Join(" ", From(first, last).Select(i => label + i));

    [Fact]
    public static void ATotalGoesToTheNextPageWithTheRowAboveIt()
    {
        var doc = Small(out var s);
        Rows(s, 11, []);
        Equal($"{R(1, 10)} | r11", Read(doc), "without the property");
        doc = Small(out s);
        Rows(s, 11, [10]);
        Equal($"{R(1, 9)} | r10 r11", Read(doc, independent: true), "with it");
        doc = Small(out s);
        Rows(s, 10, [9], header: true);
        Equal($"H {R(1, 8)} | H r9 r10", Read(doc), "beneath header rows");
    }

    [Theory]
    [InlineData(8, 14, "r1 r2 r3 r4 r5 r6 r7 | r8 r9 r10 r11 r12 r13 r14")]
    [InlineData(6, 15, "r1 r2 r3 r4 r5 | r6 r7 r8 r9 r10 r11 r12 r13 r14 r15")] // fills a page to the last point
    public static void AGroupThatFitsOnAPageStaysTogether(int first, int last, string expected)
    {
        var doc = Small(out var s);
        Rows(s, last, From(first, last - 1));
        Equal(expected, Read(doc));
    }

    [Fact]
    public static void AGroupWhoseHeightsDoNotAddUpToTheLastBitFillsThePage()
    {
        // Ten times 20.17 is a little more than 201.7 in binary: that must not count as more than the page.
        var doc = Small(out var s);
        doc.PageSetup.Size = new PageSize(300, 241.7);
        var table = Rows(s, 13, From(4, 12));
        foreach (var row in table.Rows) row.Height = 20.17;
        Equal($"{R(1, 3)} | {R(4, 13)}", Read(doc));
    }

    [Fact]
    public static void AGroupTallerThanAPageFillsThePagesAndKeepsTwoRowsTogetherAtEachEnd()
    {
        var doc = Small(out var s);
        Rows(s, 15, From(1, 14));
        Equal($"{R(1, 10)} | {R(11, 15)}", Read(doc), "no page is left half empty");
        doc = Small(out s);
        Rows(s, 19, From(1, 18), header: true);
        Equal($"H {R(1, 9)} | H {R(10, 17)} | H r18 r19", Read(doc, independent: true), "the last two rows are together");
        doc = Small(out s);
        Rows(s, 25, From(10, 24));
        Equal($"{R(1, 9)} | {R(10, 19)} | {R(20, 25)}", Read(doc), "and the first two");
    }

    [Fact]
    public static void TwoRowsThatFitOnNoPageBeneathTheHeaderRowsAreNotKept()
    {
        // The two of 90 points fit on a page of 200, but not beneath the 40 of the header row that every page has.
        var doc = Small(out var s);
        var table = Rows(s, 3, [2], header: true);
        double[] heights = [40, 60, 90, 90];
        for (int i = 0; i < 4; i++) table.Rows[i].Height = heights[i];
        Equal("H r1 r2 | H r3", Read(doc), "r2 does not start a page for nothing");
    }

    [Fact]
    public static void AHeadingAndTheHeaderRowsAreNotLeftAloneAboveAGroup()
    {
        // The rows alone fit on a page, but not beneath the heading, or the header rows, that they are kept with.
        var doc = Small(out var s);
        s.AddSpacer(170);
        s.AddParagraph("Head").KeepWithNext = true;
        s.AddParagraph("Sub").KeepWithNext = true;
        Rows(s, 9, From(1, 8), header: true);
        string read = Read(doc, independent: true);
        Assert.StartsWith(" | Head Sub H r1 r2", read);
        Assert.EndsWith("r8 r9", read);
        Equal($"Head Sub H H {R(1, 9)}", string.Join(" ", read.Split([' ', '|'], StringSplitOptions.RemoveEmptyEntries).Order(Comparer<string>.Create((a, b) => Rank(a) - Rank(b)))), "each row once");

        static int Rank(string text) => text switch { "Head" => 0, "Sub" => 1, "H" => 2, _ => 2 + int.Parse(text[1..]) };
    }

    [Fact]
    public static void OnTheLastRowOfATableItDoesNothing()
    {
        var doc = Small(out var s);
        Rows(s, 9, [9]);
        s.AddParagraph("note1\nnote2");
        Equal($"{R(1, 9)} | note1 note2", Read(doc), "the row does not go to the page of the note");

        // Two rows that a cell joins are the last of the table together.
        doc = Small(out s);
        var table = Rows(s, 7, []);
        table.AddRow().AddCell("a", rowSpan: 2);
        table.Rows[^1].AddCell("b");
        table.AddRow("c");
        foreach (var row in table.Rows.Skip(7)) (row.Height, row.KeepWithNext) = (20, true);
        s.AddParagraph("note1\nnote2");
        Equal($"{R(1, 7)} a b c | note1 note2", Read(doc), "nor do rows that a cell joins");
    }

    // What an assistant writes that is told to keep the rows of each table together: the property on every row.

    [Fact]
    public static void EachTableWithEveryRowKeptIsAGroupOfItsOwn()
    {
        var doc = Small(out var s);
        for (int g = 0; g < 4; g++)
        {
            Line(s, "head" + g, 20, keep: true);
            Rows(s, 6, From(1, 6), label: $"g{g}r");
        }
        Equal(string.Join(" | ", From(0, 3).Select(g => $"head{g} {R(1, 6, $"g{g}r")}")), Read(doc));
    }

    [Fact]
    public static void AHeadingStaysWithATableWhoseEveryRowIsKept()
    {
        var doc = Small(out var s);
        Line(s, "head", 20, keep: true);
        Rows(s, 4, From(1, 4)).SpaceAfter = 0;
        Line(s, "note", 60, keep: true);
        Line(s, "tail", 60);
        Equal($"head {R(1, 4)} | note tail", Read(doc));
    }

    [Fact]
    public static void KeptBlocksAfterATableWhoseEveryRowIsKeptTakeNoPageMore()
    {
        var doc = Small(out var s);
        for (int i = 0; i < 3; i++) Line(s, "f" + i, 20);
        Line(s, "head", 20, keep: true);
        Rows(s, 4, From(1, 4)).SpaceAfter = 0;
        Line(s, "big", 100, keep: true);
        Line(s, "tail", 40);
        Equal($"f0 f1 f2 head {R(1, 4)} | big tail", Read(doc));
    }

    private static void Line(Section section, string text, double height, bool keep = false)
    {
        var line = section.AddParagraph(text);
        (line.LineHeight, line.SpaceBefore, line.SpaceAfter, line.KeepWithNext) = (height, 0, 0, keep);
    }

    [Fact]
    public static void RowsThatACellJoinsAreKeptAsOne()
    {
        // Two cells that overlap join the rows a, b and c. p7 is kept with them, and they are with the total.
        var doc = Small(out var s);
        var table = s.AddTable();
        table.SpaceBefore = 0;
        table.CellPadding = 2;
        for (int i = 0; i < 3; i++) table.AddColumn();
        for (int i = 1; i <= 7; i++) table.AddRow("p" + i);
        table.Rows[^1].KeepWithNext = true;
        var a = table.AddRow();
        a.AddCell("A", rowSpan: 2);
        a.AddCell("a1");
        a.AddCell("a2");
        var b = table.AddRow();
        b.AddCell("B", rowSpan: 2);
        b.AddCell("b2");
        var c = table.AddRow("C", "c2");
        c.KeepWithNext = true;
        table.AddRow("Total");
        foreach (var row in table.Rows) row.Height = 20;
        Equal("p1 p2 p3 p4 p5 p6 | p7 A a1 a2 B b2 C c2 Total", Read(doc, independent: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheEndOfARowTallerThanAPageIsKeptWithTheNextRow(bool joined)
    {
        // Of the 35 lines of 9.2 points, 19 fit on the first page. The rest is on the second with the row after it.
        var doc = Small(out var s);
        var table = Rows(s, 2, []);
        table.Rows[0].KeepWithNext = true;
        table.Rows.RemoveAt(1);
        var tall = table.AddRow();
        tall.AddCell(string.Join("\n", From(1, 35).Select(i => "t" + i)), rowSpan: joined ? 2 : 1);
        if (joined) (tall = table.AddRow()).AddCell();
        tall.KeepWithNext = true;
        table.AddRow("r2").Height = 20;
        if (!joined) table.AddColumn();
        string read = Read(doc);
        Assert.StartsWith("r1 t1 t2 ", read);
        Assert.EndsWith("t34 t35 r2", read);
        Equal(2 + 35, read.Split([' ', '|'], StringSplitOptions.RemoveEmptyEntries).Length, "each line once");
    }

    [Fact]
    public static void RowsAreKeptWithTheStartOfARowTallerThanAPage()
    {
        // k1 and k2 would fill the first page to its end, and the tall row would start on the next.
        var doc = Small(out var s);
        var table = Rows(s, 8, []);
        foreach (string text in new[] { "k1", "k2", string.Join("\n", From(1, 30).Select(i => "t" + i)) })
        {
            var row = table.AddRow(text);
            if (text[0] == 'k') row.Height = 20;
            row.KeepWithNext = true;
        }
        table.AddRow("total").Height = 20;
        Assert.StartsWith($"{R(1, 8)} | k1 k2 t1 t2 ", Read(doc));
    }

    [Fact]
    public static void ARowThatMayBeDividedIsKeptWholeAndWithTheStartOfTheNext()
    {
        var doc = Small(out var s);
        var table = Rows(s, 8, []);
        table.AllowRowsToSplit = true;
        table.AddRow("k1\nk2").KeepWithNext = true;
        table.AddRow(string.Join("\n", From(1, 6).Select(i => "n" + i)));
        // 40 points are left: k1 and k2 fit there with nothing of the next row.
        Equal($"{R(1, 8)} | k1 k2 {R(1, 6, "n")}", Read(doc));
    }

    [Fact]
    public static void RowsOfATableInACellAreKept()
    {
        var doc = Small(out var s);
        var outer = s.AddTable();
        outer.SpaceBefore = outer.CellPadding = 0;
        outer.AddColumn();
        Rows(outer.AddRow()[0], 11, [10]);
        Equal($"{R(1, 9)} | r10 r11", Read(doc), "the total");

        doc = Small(out s);
        outer = s.AddTable();
        outer.SpaceBefore = outer.CellPadding = 0;
        outer.AddColumn();
        Rows(outer.AddRow()[0], 20, From(1, 19), header: true);
        Equal($"H {R(1, 9)} | {R(10, 18)} | r19 r20", Read(doc), "more rows than a page holds");

        doc = Small(out s);
        outer = s.AddTable();
        outer.SpaceBefore = outer.CellPadding = 0;
        outer.AddColumn();
        var inner = Rows(outer.AddRow()[0], 8, []);
        inner.Rows.Add(new TableRow { Height = 20 });
        inner.Rows[^1].AddCell("a", rowSpan: 2);
        inner.Rows[^1].AddCell("b");
        inner.Rows.Add(new TableRow { Height = 20, KeepWithNext = true });
        inner.Rows[^1].AddCell("c");
        inner.AddRow("total").Height = 20;
        Equal($"{R(1, 8)} | a b c total", Read(doc), "rows that a cell joins");
    }

    [Fact]
    public static void AFooterTakesItsRoomFromTheRowsThatFit()
    {
        var doc = Small(out var s);
        s.PageSetup.FooterDistance = 20;
        s.Footer.AddTable().AddRow("foot").Height = 36; // with the space around it 50 points: 7 rows are left
        Rows(s, 8, [7]);
        string read = Read(doc);
        Equal($"foot {R(1, 6)} | foot r7 r8", read);
    }

    [Fact]
    public static void InHeadersFramesAndPagesWithoutRoomItDoesNothing()
    {
        Document Build(bool keep)
        {
            var doc = Small(out var s);
            Rows(s.Header, 2, keep ? [1, 2] : []);
            Rows(s.AddTextFrame(0, 0, 100).Content, 3, keep ? [1, 2, 3] : []);
            s.AddParagraph("text");
            var none = doc.AddSection();
            none.PageSetup = new PageSetup { Size = new PageSize(300, 200), Margins = new Margins(100) };
            Rows(none, 5, keep ? [1, 2, 3, 4, 5] : [], header: true);
            none.AddParagraph("end");
            return doc;
        }
        Equal(Read(Build(false)), Read(Build(true)));
    }

    [Fact]
    public static void TheTagsAreThoseOfATableThatIsNotKept()
    {
        // The rows are elsewhere on the pages, and what a screen reader reads is the same.
        static List<string> Tags(bool keep)
        {
            var doc = Small(out var s);
            Rows(s, 25, keep ? From(8, 13) : [], header: true);
            var pdf = RoundTrip(doc.Render());
            var tags = new List<string>();
            Walk((NuxPdf.Objects.PdfDictionary)pdf.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0]);
            return tags;

            void Walk(NuxPdf.Objects.PdfDictionary element)
            {
                tags.Add(element.Get("S")!.ToString()!);
                if (element.GetArray("K") is not { } kids) return;
                for (int i = 0; i < kids.Count; i++) if (kids[i] is NuxPdf.Objects.PdfDictionary kid && kid.Get("S") != null) Walk(kid);
            }
        }
        Equal(2 + 26 * 2, Tags(true).Count, "the document, the table, and a cell in each row");
        Equal(string.Join(" ", Tags(false)), string.Join(" ", Tags(true)));
    }

    [Fact]
    public static void RtfSaysWhichRowsAreKept()
    {
        var doc = Small(out var s);
        Rows(s, 4, [2, 4]);
        var rows = doc.ToRtf().Split("\\trowd")[1..];
        // The last row has no row to be kept with.
        Equal("no, yes, no, no", string.Join(", ", rows.Select(row => row.Contains("\\trkeepfollow") ? "yes" : "no")));
    }

    /// <summary>
    /// Tables with rows of random heights and random groups: every row is there once and in order; a group that fits on a
    /// page is on one; of a taller one the first two rows are together, and the last two; and no page ends before
    /// it has to.
    /// </summary>
    [Fact]
    public static void RandomGroupsAreTogetherAndNoPageEndsTooEarly()
    {
        var numbers = new Random(156);
        int divided = 0, whole = 0;
        for (int n = 0; n < 400; n++)
        {
            var doc = Small(out var s);
            double header = numbers.Next(3) * 10, room = 200 - header;
            var table = Rows(s, 10 + numbers.Next(60), []);
            foreach (var row in table.Rows)
            {
                row.Height = 10 + numbers.Next(numbers.Next(5) == 0 ? 80 : 20);
                row.KeepWithNext = numbers.Next(8) > 0;
            }
            table.Rows[^1].KeepWithNext = false;
            if (header > 0)
            {
                table.Rows.Insert(0, new TableRow { Height = header });
                table.HeaderRowCount = 1;
            }
            var rows = table.Rows.Skip(table.HeaderRowCount).ToList();
            var pages = PageContent.OfAll(doc.ToArray()).Select(page => page.Texts.Select(text => int.Parse(text.Value[1..]) - 1).ToList()).ToList();
            Equal(string.Join(",", Enumerable.Range(0, rows.Count)), string.Join(",", pages.SelectMany(page => page)), $"document {n}: every row once, in order");
            var pageOf = pages.SelectMany((page, p) => page.Select(_ => p)).ToList();
            double Height(int from, int to) => rows.GetRange(from, to - from + 1).Sum(row => row.Height!.Value);

            // The rows that must be together with the next one.
            var together = new bool[rows.Count];
            for (int first = 0, last; first < rows.Count; first = last + 1)
            {
                last = first;
                while (rows[last].KeepWithNext) last++;
                if (last == first) continue;
                if (Height(first, last) <= room)
                {
                    whole++;
                    Equal(pageOf[first], pageOf[last], $"document {n}: the rows {first + 1} to {last + 1} fit on a page and are on one");
                    for (int i = first; i < last; i++) together[i] = true;
                    continue;
                }
                divided++;
                if (Height(last - 1, last) <= room) together[last - 1] = true;
                if (last - first > 2 && Height(first, first + 1) <= room) together[first] = true;
                for (int i = first; i < last; i++) if (together[i]) Equal(pageOf[i], pageOf[i + 1], $"document {n}: the rows {i + 1} and {i + 2} of a group taller than a page are together");
            }
            foreach (var page in pages.SkipLast(1))
            {
                int next = page[^1] + 1, end = next;
                while (together[end]) end++;
                True(Height(page[0], end) > room, $"document {n}: the rows {next + 1} to {end + 1} would fit on the page that starts with row {page[0] + 1}");
            }
        }
        True(divided > 100 && whole > 500, $"groups taller than a page: {divided}, others: {whole}");
    }

    /// <summary>
    /// The same for documents of several tables with headings and other paragraphs between them, some kept, and often with
    /// the property on every row of a table. On the last row it changes nothing.
    /// </summary>
    [Fact]
    public static void RandomTablesBetweenKeptParagraphsFollowTheRulesAndTheLastRowMakesNoDifference()
    {
        const double room = 200;
        var numbers = new Random(1561);
        int divided = 0, whole = 0, beneathHeadings = 0;
        for (int n = 0; n < 600; n++)
        {
            Document with = Small(out var s), without = Small(out var other);
            // Each line and row, whether it is kept with the next, whether it is a row, and the space beneath it.
            var pieces = new List<(double Height, bool Kept, bool Row, double Space)>();
            for (int b = 3 + numbers.Next(12); b > 0; b--)
            {
                if (numbers.Next(2) == 0)
                {
                    bool keep = numbers.Next(3) > 0 && b > 1;
                    double height = 10 + numbers.Next(12);
                    foreach (var section in new[] { s, other }) Line(section, "p" + pieces.Count, height, keep);
                    pieces.Add((height, keep, false, 0));
                    continue;
                }
                int count = 1 + numbers.Next(numbers.Next(4) == 0 ? 30 : 9), pattern = numbers.Next(4);
                double space = numbers.Next(2) * 10;
                Table table = s.AddTable(), same = other.AddTable();
                foreach (var t in new[] { table, same }) (t.SpaceBefore, t.SpaceAfter, t.CellPadding) = (0, space, 0);
                for (int i = 0; i < count; i++)
                {
                    double height = 10 + numbers.Next(30);
                    // On every row in half of the tables, on none in some, on some in others.
                    bool keep = pattern < 2 || pattern == 2 && numbers.Next(3) > 0, last = i == count - 1;
                    foreach (var t in new[] { table, same }) t.AddRow("r" + pieces.Count).Height = height;
                    table.Rows[^1].KeepWithNext = keep;
                    same.Rows[^1].KeepWithNext = keep && !last;
                    pieces.Add((height, keep && !last, true, last ? space : 0));
                }
            }
            string shown = Read(with);
            Equal(Read(without), shown, $"document {n}: the pages without the property on the last rows");

            var pages = shown.Split(" | ").Select(page => page.Split(' ').Select(text => int.Parse(text[1..])).ToList()).ToList();
            Equal(string.Join(",", Enumerable.Range(0, pieces.Count)), string.Join(",", pages.SelectMany(page => page)), $"document {n}: everything once, in order");
            var pageOf = pages.SelectMany((page, p) => page.Select(_ => p)).ToList();
            double Height(int from, int to) => from > to ? 0 : pieces.GetRange(from, to - from + 1).Sum(piece => piece.Height + piece.Space) - pieces[to].Space;

            var together = new bool[pieces.Count];
            for (int first = 0, last; first < pieces.Count; first = last + 1)
            {
                last = first;
                while (pieces[last].Kept) last++;
                for (int i = first; i < last; i++) together[i] = true;
                if (Height(first, last) <= room)
                {
                    if (last > first) whole++;
                    continue;
                }
                // Too much for a page: the lines above the rows stay with the first of them, and of the rows two and two.
                divided++;
                int row = first;
                while (!pieces[row].Row) row++;
                if (row > first) beneathHeadings++;
                for (int i = row; i < last; i++) together[i] = i == row && last - row > 2 || i == last - 1 && last - row > 1;
            }
            for (int i = 0; i < pieces.Count - 1; i++)
                if (together[i]) Equal(pageOf[i], pageOf[i + 1], $"document {n}: {i} and {i + 1} are together");
            foreach (var page in pages.SkipLast(1))
            {
                int next = page[^1] + 1, end = next;
                while (together[end]) end++;
                True(Height(page[0], end) > room, $"document {n}: {next} to {end} would fit on the page that starts with {page[0]}");
            }
        }
        True(divided > 200 && beneathHeadings > 50 && whole > 1000, $"groups divided: {divided}, with a heading {beneathHeadings}, whole: {whole}");
    }

    /// <summary>The documents of the other random tests with rows that are kept, in cells, frames, headers and beneath cells that span rows too.</summary>
    [Fact]
    public static async Task RandomDocumentsWithKeptRowsShowWhatTheyShowWithout()
    {
        var image = PdfImage.FromFile(Asset("logo.png"));
        var cost = new LayoutCost();
        int kept = 0;
        for (int i = 0; i < LongRun.Cases(40); i++)
        {
            Document Build(bool keep)
            {
                var doc = RandomDocuments.Create(new Random(15600 + i), image);
                // Not pages of a few lines, on which these documents take thousands.
                foreach (var section in doc.Sections)
                {
                    section.PageSetup = new PageSetup { Size = new PageSize(420, 300 + 20 * (i % 10)), Margins = new Margins(20 + i % 7) };
                    section.Header.Blocks.Clear();
                    section.Footer.Blocks.Clear();
                    Shorten(section, 6);
                }
                doc.Tagged = true;
                if (keep) kept += RandomDocuments.KeepRows(doc, new Random(i));
                return doc;
            }
            // Header rows that are repeated are decoration.
            static Dictionary<string, int> Counted(PdfDocument pdf) => PageContent.OfAll(pdf.ToArray()).SelectMany(page => page.Texts)
                .Where(text => text.Artifact is null).CountBy(text => text.Value).ToDictionary();
            var with = Build(true);
            var pdf = await cost.LayOut(with, i);
            _ = with.ToRtf();
            var without = Build(false).Render();
            Dictionary<string, int> expected = Counted(without), actual = Counted(pdf);
            var differ = expected.Keys.Union(actual.Keys).Where(text => expected.GetValueOrDefault(text) != actual.GetValueOrDefault(text)).ToList();
            True(differ.Count == 0, $"document {i}: {differ.Count} texts are not there as often as without kept rows: " + string.Join(", ", differ.Take(5).Select(text => $"\"{text}\" {actual.GetValueOrDefault(text)} times, not {expected.GetValueOrDefault(text)}")));
            // More pages where rows move together, and never many: no page is left empty again and again.
            True(pdf.Pages.Count <= 2 * without.Pages.Count + 2, $"document {i}: {pdf.Pages.Count} pages with kept rows, {without.Pages.Count} without");
        }
        True(kept > (LongRun.Quick ? 50 : 1000), $"rows kept: {kept}");
    }

    // Fewer blocks and rows, columns that are not a letter wide, and nothing that shows the number of a page, which changes with the pages.
    private static void Shorten(BlockContainer container, int blocks)
    {
        foreach (var block in container.Blocks.Where((block, n) => n >= blocks || block is TableOfContents).ToList()) container.Blocks.Remove(block);
        foreach (var block in container.Blocks)
        {
            if (block is Paragraph p)
            {
                p.Inlines.RemoveAll(inline => inline.Kind is InlineKind.PageNumber or InlineKind.PageCount);
                p.LeftIndent = Math.Min(p.LeftIndent, 60);
                p.RightIndent = Math.Min(p.RightIndent, 60);
            }
            if (block is TextFrame frame) Shorten(frame.Content, blocks / 2);
            if (block is not Table table) continue;
            while (table.Rows.Count > blocks + 4) table.Rows.RemoveAt(blocks + 4);
            table.CellPadding = Math.Min(table.CellPadding, 6);
            foreach (var column in table.Columns) column.Width = null;
            // What follows a picture with an alternative text in a header row is tagged again on every page that repeats the row.
            foreach (var cell in table.Rows.Take(table.HeaderRowCount).SelectMany(row => row.Cells)) cell.Blocks.Clear();
            foreach (var cell in table.Rows.SelectMany(row => row.Cells)) Shorten(cell, blocks / 2);
        }
    }
}

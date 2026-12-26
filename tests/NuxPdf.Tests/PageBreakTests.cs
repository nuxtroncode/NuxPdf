using System.Diagnostics;
using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Where pages break (NUXPDF-70): a long paragraph that is kept with the next block, a chain of kept blocks, a table
/// row divided between pages with its widows and orphans, a table inside a cell, header rows, and page numbers that
/// do not settle. The documents are US Letter with margins of 72 points in Helvetica 11, so that a page holds 51 lines.
/// Every line of text is a label such as "K007", so a test can say which lines are on which page.
/// </summary>
public static partial class PageBreakTests
{
    private static readonly PdfPen Pen = new(PdfColor.Black, 0.5);
    private const double Bottom = 792 - 72;

    private static string Lines(string label, int count) => string.Join("\n", Enumerable.Range(1, count).Select(i => $"{label}{i:000}"));

    private static Document Doc(out Section section, double height = 792, double width = 300)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        if (height != 792) doc.PageSetup = new PageSetup { Size = new PageSize(width, height), Margins = new Margins(20) };
        section = doc.AddSection();
        return doc;
    }

    private static Paragraph Kept(Section s, string label, int lines, bool borders = false)
    {
        var p = s.AddParagraph(Lines(label, lines));
        p.KeepWithNext = true;
        if (borders) p.Borders = Borders.All(new PdfPen(PdfColor.Black, 1));
        return p;
    }

    private static List<PageContent> Pages(Document doc) => PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()));

    /// <summary>How many lines of each label are on each page, as "A5 K45 | K5 N1".</summary>
    private static string Where(List<PageContent> pages, params string[] labels) => string.Join(" | ", pages.Select(page =>
        string.Join(" ", labels.Select(label => (label, count: page.Texts.Count(t => t.Shown.StartsWith(label) && t.Shown.Length > label.Length && char.IsDigit(t.Shown[label.Length]))))
            .Where(x => x.count > 0).Select(x => x.label + x.count))));

    /// <summary>Every label is drawn once, on a page that holds text, and none beneath the bottom margin.</summary>
    private static void AllOnce(List<PageContent> pages, double bottom, params (string Label, int Count)[] labels) => AllOnce(pages, bottom, labels, 0);

    /// <summary>Each line drawn once, above the bottom; no more pages without text than empty rows of 40 points or more.</summary>
    private static void AllOnce(List<PageContent> pages, double bottom, (string Label, int Count)[] labels, int blankPages)
    {
        foreach (var (label, count) in labels)
            for (int i = 1; i <= count; i++)
            {
                string text = $"{label}{i:000}";
                var drawn = pages.SelectMany(page => page.Texts).Where(t => t.Shown == text).ToList();
                Equal(1, drawn.Count, $"how often {text} is drawn:");
                True(drawn[0].Y <= bottom + 0.01, $"{text} is drawn at y={drawn[0].Y}, beneath the bottom margin at {bottom}");
            }
        var empty = Enumerable.Range(0, pages.Count).Where(p => !pages[p].Texts.Any(t => t.Artifact is null)).ToList();
        True(empty.Count <= blankPages, $"pages {string.Join(", ", empty.Select(p => p + 1))} of {pages.Count} hold no text ({blankPages} tall empty rows)");
    }

    // ---- a long paragraph kept with the next block --------------------------------------------------------------

    [Theory]
    [InlineData(44, false, "A5 K44 N1")]
    [InlineData(45, false, "A5 | K45 N1")]
    [InlineData(49, false, "A5 | K49 N1")]
    [InlineData(50, false, "A5 K45 | K5 N1")]
    [InlineData(80, false, "A5 K45 | K35 N1")]
    [InlineData(120, false, "A5 K45 | K51 | K24 N1")]
    [InlineData(50, true, "A5 K45 | K5 N1")]
    [InlineData(120, true, "A5 K45 | K51 | K24 N1")]
    public static void AKeptParagraphThatDoesNotFitOnAPageWithTheNextBlockFillsEachPage(int lines, bool borders, string expected)
    {
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 5));
        Kept(s, "K", lines, borders);
        s.AddParagraph(Lines("N", 1));
        Equal(expected, Where(Pages(doc), "A", "K", "N"));
    }

    [Theory]
    [InlineData(true, "A5 K45 | K49 | K2 N1")]
    [InlineData(false, "A5 K45 | K50 | K1 N1")]
    public static void TheLastTwoLinesGoOverWithTheNextBlockOrTheLastOneWithoutWidowControl(bool widowControl, string expected)
    {
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 5));
        // What is left for page 2 fills it, and the next block cannot start beneath it.
        var p = Kept(s, "K", 96);
        p.WidowControl = widowControl;
        s.AddParagraph(Lines("N", 1));
        Equal(expected, Where(Pages(doc), "A", "K", "N"));
    }

    [Fact]
    public static void AKeptParagraphThatIsNotDividedIsDrawnAsOneThatIsNotKept()
    {
        byte[] Drawn(bool keep)
        {
            var doc = Doc(out var s);
            s.AddParagraph("Before");
            var p = s.AddParagraph(Lines("K", 10));
            p.KeepWithNext = keep;
            p.SpaceBefore = 7;
            p.SpaceAfter = 5;
            p.ListMarker = "•";
            p.Bookmark = "here";
            s.AddParagraph().AddText("See page ").AddPageReference("here");
            var pdf = PdfDocument.Open(doc.Render().ToArray());
            return Encoding.Latin1.GetBytes(ContentOf(pdf.Pages[0]));
        }
        Equal(Convert.ToHexString(Drawn(false)), Convert.ToHexString(Drawn(true)), "the content of the page:");
    }

    [Fact]
    public static void AChainOfKeptParagraphsIsKeptPairByPair()
    {
        // Each paragraph needs the whole of the next, which is kept too: the first fills page 1 and sends its last
        // two lines to the second, which fills page 2 and sends its last two to the third.
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 5));
        Kept(s, "K", 30);
        Kept(s, "L", 30);
        Kept(s, "M", 30);
        s.AddParagraph(Lines("N", 1));
        Equal("A5 K28 | K2 L28 | L2 M30 N1", Where(Pages(doc), "A", "K", "L", "M", "N"));
    }

    [Fact]
    public static void AChainOfFiveHundredKeptParagraphsIsLaidOutInTimeAndLeavesNoPageEmpty()
    {
        var doc = Doc(out var s);
        for (int i = 0; i < 500; i++) Kept(s, "K", 30);
        double started = ThreadCpu.Seconds();
        var pages = Pages(doc);
        double cpu = ThreadCpu.Seconds() - started;
        True(cpu < 20, $"500 kept paragraphs took {cpu:0.0} seconds of processor time");
        Equal(500, pages.Count);
        True(pages.All(page => page.Texts.Count >= 28), "every page holds at least 28 lines");
    }

    [Theory]
    [InlineData(46)]
    [InlineData(47)]
    public static void AKeptTitleAndAKeptLeadInStayWithTheTableAfterThem(int fill)
    {
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", fill));
        s.AddParagraph("T001").KeepWithNext = true;
        s.AddParagraph("I001").KeepWithNext = true;
        var t = s.AddTable();
        t.AddColumn();
        t.AddHeaderRow("H001");
        t.AddRow("R001");
        t.AddRow("R002");
        Equal($"A{fill} | T1 I1 H1 R2", Where(Pages(doc), "A", "T", "I", "H", "R"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AKeptHeadingStaysWithTheStartOfARowTallerThanAPage(bool widowControl)
    {
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 49));
        var heading = Kept(s, "H", 2, borders: true);
        heading.WidowControl = widowControl;
        var t = s.AddTable();
        t.AddColumn();
        t.AddRow(Lines("C", 120));
        var pages = Pages(doc);
        True(Where(pages, "A", "H", "C").StartsWith("A49 | H2 C"), Where(pages, "A", "H", "C"));
        AllOnce(pages, Bottom, ("A", 49), ("H", 2), ("C", 120));
    }

    // ---- rows divided between pages -----------------------------------------------------------------------------

    [Theory]
    [InlineData(40, "A40 C8 S1 | C2 N1")]
    [InlineData(47, "A47 C2 S1 | C8 N1")]
    [InlineData(48, "A48 | C10 S1 N1")]
    public static void ADividedRowLeavesNoLineOfAParagraphAloneOnAPage(int fill, string expected)
    {
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", fill));
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        t.Border = Pen;
        var row = t.AddRow();
        row.AddCell(Lines("C", 10));
        row.AddCell("S001");
        s.AddParagraph("N001");
        Equal(expected, Where(Pages(doc), "A", "C", "S", "N"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AHeaderRowIsNotLeftAloneAtTheFootOfAPage(bool keepRowsTogether)
    {
        // A row taller than a page starts beneath its header row, where it is.
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 5));
        var t = s.AddTable();
        t.AddColumn();
        t.AllowRowsToSplit = !keepRowsTogether;
        t.AddHeaderRow("H001");
        t.AddRow(Lines("C", 120));
        var pages = Pages(doc);
        True(Where(pages, "A", "H", "C").StartsWith("A5 H1 C4"), Where(pages, "A", "H", "C"));

        // A row with a least height has nowhere to be divided: it moves with its header row.
        doc = Doc(out s);
        s.AddParagraph(Lines("A", 45));
        t = s.AddTable();
        t.AddColumn();
        t.AllowRowsToSplit = !keepRowsTogether;
        t.Border = Pen;
        t.AddHeaderRow("H001");
        t.AddRow("R001").MinHeight = 300;
        s.AddParagraph("N001");
        pages = Pages(doc);
        Equal("A45 | H1 R1 N1", Where(pages, "A", "H", "R", "N"));
        True(pages.SelectMany(page => page.Lines).All(line => Math.Max(line.Y1, line.Y2) <= Bottom + 0.5), "no line of the table passes the bottom margin");
    }

    [Theory]
    [InlineData(400)]
    [InlineData(640)]
    [InlineData(700)]
    public static void HeaderRowsThatLeaveNoRoomForALineAreNotRepeated(double header)
    {
        var doc = Doc(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        t.AddHeaderRow("H001").MinHeight = header;
        t.AddRow(Lines("C", 120));
        t.AddRow("L001");
        double started = ThreadCpu.Seconds();
        var pages = Pages(doc);
        double cpu = ThreadCpu.Seconds() - started;
        True(cpu < 10, $"took {cpu:0.0} seconds of processor time");
        AllOnce(pages, Bottom, ("C", 120), ("L", 1));
        Equal(header < 600, pages.Skip(1).All(page => page.Texts.Any(text => text.Shown == "H001")), "the header row is repeated on each page:");
    }

    [Fact]
    public static void ACellWhoseParagraphsAreAllKeptMovesWholeOrIsDividedAtTheTopOfAPage()
    {
        foreach (int lines in new[] { 10, 60 })
        {
            var doc = Doc(out var s);
            s.AddParagraph(Lines("A", 44));
            var t = s.AddTable();
            t.AddColumn();
            t.AllowRowsToSplit = true;
            var cell = t.AddRow().AddCell();
            cell.AddParagraph(Lines("C", lines)).KeepWithNext = true;
            cell.AddParagraph("D001").KeepWithNext = true;
            var pages = Pages(doc);
            Equal("A44", Where(pages, "A", "C", "D").Split(" | ")[0]);
            AllOnce(pages, Bottom, ("C", lines), ("D", 1));
        }
    }

    [Fact]
    public static void RowsJoinedByACellInATableInADividedCellStayTogetherWhereTheyFit()
    {
        // A cell that spans rows taller than a page is divided: TheShadingAndBordersOfADividedCellAreOnEachPageItIsOn.
        // A span group in a table inside a divided cell that fits on a page is not parted: its rows are on one page.
        var nested = Doc(out var section);
        section.AddParagraph(Lines("A", 36));
        var outer = section.AddTable();
        outer.AddColumn();
        outer.AllowRowsToSplit = true;
        var inner = outer.AddRow().AddCell(Lines("C", 10)).AddTable();
        inner.AddColumn();
        inner.AddColumn();
        var first = inner.AddRow();
        first.AddCell(Lines("P", 8));
        first.AddCell("Q001").RowSpan = 2;
        inner.AddRow("P009");
        Equal("A36 C10 | P9 Q1", Where(Pages(nested), "A", "C", "P", "Q"));
    }

    // ---- a table inside a cell ----------------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void ARowOfATableInACellIsDividedAndWhatFollowsItIsKept(bool keepRowsTogether)
    {
        var doc = Doc(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AllowRowsToSplit = !keepRowsTogether;
        var row = t.AddRow();
        row.AddCell("L001");
        var cell = row.AddCell(Lines("B", 3));
        var inner = cell.AddTable();
        inner.AddColumn();
        inner.AddHeaderRow("H001");
        // Two levels: a row of the inner table holds a table whose row is taller than a page.
        var deep = inner.AddRow().AddCell(Lines("N", 60)).AddTable();
        deep.AddColumn();
        deep.AddRow(Lines("M", 120));
        cell.AddParagraph(Lines("D", 3));
        s.AddParagraph("E001");
        var pages = Pages(doc);
        AllOnce(pages, Bottom, ("L", 1), ("B", 3), ("H", 1), ("N", 60), ("M", 120), ("D", 3), ("E", 1));
    }

    [Fact]
    public static void APieceThatCannotBeDividedIsPlacedAloneAndTheRestOfItsCellFollowsOnTheNextPage()
    {
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 10));
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        var row = t.AddRow();
        var cell = row.AddCell(Lines("C", 3));
        var inner = cell.AddTable();
        inner.AddColumn();
        inner.AddRow("I001").Height = 800;
        cell.AddParagraph(Lines("D", 3));
        row.AddCell("R001");
        s.AddParagraph("N001");
        var pages = Pages(doc);
        Equal("A10 C3 R1 | I1 | D3 N1", Where(pages, "A", "C", "I", "D", "R", "N"));
        True(pages.SelectMany(page => page.Texts).Where(text => text.Shown.StartsWith('D')).All(text => text.Y <= Bottom), "the lines after it are on a page");
    }

    [Fact]
    public static void SpaceAfterContentThatRunsOverThePageStartsNoPage()
    {
        // A row of an exact height taller than a page, last in the document, then before a spacer and a text frame.
        for (int after = 0; after < 3; after++)
        {
            var doc = Doc(out var s);
            var t = s.AddTable();
            t.AddColumn();
            t.AddRow("R001").Height = 800;
            if (after == 1) s.AddSpacer(20);
            if (after == 2) s.AddTextFrame(0, 0, 100).AddParagraph("F001");
            Equal(after == 2 ? "R1 | F1" : "R1", Where(Pages(doc), "R", "F"));
        }
    }

    // ---- tiny pages and documents of random content --------------------------------------------------------------

    [Theory]
    [InlineData(0.001)]
    [InlineData(1.0)]
    [InlineData(10.0)]
    [InlineData(150.0)]
    [InlineData(175.0)]
    [InlineData(200.0)]
    public static void ATinyPageEndsWithEveryLineOnce(double height)
    {
        foreach (bool borders in new[] { false, true })
        {
            var doc = Doc(out var s, height);
            for (int k = 0; k < 3; k++) Kept(s, "K" + k, 6, borders);
            var t = s.AddTable();
            t.AddColumn();
            t.AllowRowsToSplit = true;
            t.AddHeaderRow("H001");
            t.AddRow(Lines("C", 6));
            t.AddRow("L001");
            double started = ThreadCpu.Seconds();
            var pages = Pages(doc);
            double cpu = ThreadCpu.Seconds() - started;
            True(cpu < 10, $"took {cpu:0.0} seconds of processor time");
            AllOnce(pages, double.PositiveInfinity, ("K0", 6), ("K1", 6), ("K2", 6), ("C", 6), ("L", 1));
            if (height >= 150) AllOnce(pages, height - 20, ("K0", 6), ("K1", 6), ("K2", 6), ("C", 6), ("L", 1));
        }
    }

    [Theory]
    [InlineData(51.0, 3.0)]
    [InlineData(57.0, 12.0)]
    [InlineData(60.0, 3.0)]
    [InlineData(80.0, 3.0)]
    public static void ATinyPageWithAHeaderAndAPageCountHasNoTextBeneathIt(double height, double margin)
    {
        // A header and a footer with the page count leave room for a line or less: no line is drawn beneath the page.
        for (int seed = 0; seed < 40; seed++)
        {
            var r = new Random(seed);
            var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 9, Tagged = r.Next(2) == 0 };
            var s = doc.AddSection();
            s.PageSetup = new PageSetup { Size = new PageSize(322, height), Margins = new Margins(margin), HeaderDistance = 3, FooterDistance = 3 };
            s.Header.AddParagraph(string.Join("\n", Enumerable.Repeat("HDR", 1 + r.Next(2))));
            s.Footer.AddParagraph().AddText("PG").AddPageNumber().AddText("OF").AddPageCount().AddText("END");
            var labels = new List<(string, int)>();
            for (int b = 0; b < 2 + r.Next(6); b++)
            {
                int lines = 1 + r.Next(r.Next(3) == 0 ? 60 : 4);
                var p = s.AddParagraph(Lines($"X{b}-", lines));
                labels.Add(($"X{b}-", lines));
                p.KeepWithNext = r.Next(2) == 0;
                p.WidowControl = r.Next(3) > 0;
                if (r.Next(5) == 0) p.Borders = Borders.All(Pen);
            }
            var pages = Pages(doc);
            try { AllOnce(pages, height, labels.ToArray()); }
            catch (Exception e) { throw new Exception($"document {seed}: {e.Message}", e); }
        }
    }

    /// <summary>
    /// Documents of paragraphs and tables whose every piece can be divided between pages, on pages of random
    /// heights: each line is drawn once, none beneath the bottom margin, and no page is empty.
    /// </summary>
    [Fact]
    public static void EveryLineOfRandomDivisibleContentIsDrawnOnceAndOnAPage()
    {
        for (int seed = 0; seed < LongRun.Cases(160); seed++)
        {
            var (doc, labels, tallEmptyRows, height, _) = RandomDivisible(seed, spans: false);
            List<PageContent> pages;
            try { pages = Pages(doc); }
            catch (Exception e) { throw new Exception($"document {seed}: {e.Message}", e); }
            try { AllOnce(pages, height - 20, labels.ToArray(), blankPages: tallEmptyRows); }
            catch (Exception e) { throw new Exception($"document {seed}, page height {height}: {e.Message}", e); }
        }
    }

    /// <summary>
    /// A document of the test above. With <paramref name="spans"/> a table has up to seven rows and its cells span
    /// rows and columns; without, it draws the same random numbers as it always did, so the documents are the same.
    /// </summary>
    private static (Document Doc, List<(string, int)> Labels, int TallEmptyRows, double Height, bool RowSpans) RandomDivisible(int seed, bool spans)
    {
        var r = new Random(seed);
        double height = 160 + r.Next(500);
        // Wide enough for the label of a line in a cell of a table in a cell.
        var doc = Doc(out var s, height, width: 1200);
        doc.Tagged = r.Next(2) == 0;
        int label = 0, tallEmptyRows = 0;
        bool rowSpans = false;
        var labels = new List<(string, int)>();
        string Text(int lines) { string name = $"X{label++:000}-"; labels.Add((name, lines)); return Lines(name, lines); }
        void Blocks(BlockContainer c, int depth)
        {
            for (int b = 1 + r.Next(depth == 0 ? 10 : 3); b > 0; b--)
            {
                // Blank space. Only what is asked for, a spacer or an empty row of 40 points or more, may be
                // alone on a page: a part of a divided row is never only space.
                if (r.Next(6) == 0)
                {
                    int space = r.Next(2) == 0 ? r.Next(30) : r.Next((int)height);
                    c.AddSpacer(space);
                    if (space >= 40) tallEmptyRows++;
                }
                if (r.Next(3) > 0 || depth > 1)
                {
                    var p = c.AddParagraph(Text(1 + r.Next(r.Next(4) == 0 ? 40 : 6)));
                    p.KeepWithNext = r.Next(3) == 0;
                    p.WidowControl = r.Next(3) > 0;
                    if (r.Next(5) == 0) p.Borders = Borders.All(Pen);
                    continue;
                }
                var t = c.AddTable();
                t.AllowRowsToSplit = r.Next(2) != 0;
                int columns = 1 + r.Next(3);
                for (int k = 0; k < columns; k++) t.AddColumn();
                // Header rows are drawn again on each page, so they are not counted.
                if (r.Next(2) == 0) t.AddHeaderRow(Enumerable.Range(0, columns).Select(k => "Head" + k).ToArray());
                int rows = 1 + r.Next(spans ? 7 : 4);
                // How many more rows each column is covered by a cell from a row above.
                var covered = new int[columns];
                for (int i = 0; i < rows; i++)
                {
                    var row = t.AddRow();
                    var now = (int[])covered.Clone();
                    for (int k = 0; k < columns; k++) if (covered[k] > 0) covered[k]--;
                    if (r.Next(8) == 0)
                    {
                        // An empty row: the only thing that may be on a page without text. Each may start one.
                        row.MinHeight = 40 + r.Next((int)(1.5 * height));
                        tallEmptyRows++;
                        continue;
                    }
                    for (int col = 0; ; )
                    {
                        while (col < columns && now[col] > 0) col++;
                        if (col >= columns) break;
                        int free = 1;
                        while (col + free < columns && now[col + free] == 0) free++;
                        int columnSpan = spans && free > 1 && r.Next(5) == 0 ? 2 + r.Next(free - 1) : 1;
                        int rowSpan = spans && i + 1 < rows && r.Next(3) == 0 ? 2 + r.Next(Math.Min(4, rows - i - 1)) : 1;
                        var cell = row.AddCell("", columnSpan, rowSpan);
                        if (rowSpan > 1) { rowSpans = true; for (int k = col; k < col + columnSpan; k++) covered[k] = rowSpan - 1; }
                        col += columnSpan;
                        Blocks(cell, depth + 1);
                    }
                }
            }
        }
        Blocks(s, 0);
        return (doc, labels, tallEmptyRows, height, rowSpans);
    }

    // ---- tagged output of divided content ------------------------------------------------------------------------

    /// <summary>
    /// The structure elements of a tagged file, each with the pages its content is on, its children's included, and
    /// the rows it spans as its attributes say.
    /// </summary>
    private static List<(string Type, HashSet<int> Pages, int RowSpan)> Elements(byte[] file)
    {
        var pdf = PdfDocument.Open(file);
        var numbers = pdf.Pages.Select((page, i) => (page.Dictionary, i + 1)).ToList();
        int PageOf(PdfObject? page) => page?.Resolve() is PdfDictionary d ? numbers.First(n => ReferenceEquals(n.Dictionary, d)).Item2 : 0;
        var result = new List<(string, HashSet<int>, int)>();
        HashSet<int> Walk(PdfDictionary e, int page)
        {
            var on = new HashSet<int>();
            page = e.Get("Pg") is { } pg ? PageOf(pg) : page;
            int rowSpan = e.Get("A")?.Resolve() is PdfDictionary a && a.Get("RowSpan")?.Resolve() is PdfNumber n ? n.AsInt : 1;
            var entry = (e.GetName("S") ?? "", on, rowSpan);
            result.Add(entry);
            var kids = e.Get("K") is PdfArray array ? array.Items : e.Get("K") is { } one ? [one] : [];
            foreach (var kid in kids)
            {
                if (kid.Resolve() is PdfNumber) on.Add(page);
                else if (kid.Resolve() is PdfDictionary d && d.GetName("Type") == "MCR") on.Add(d.Get("Pg") is { } p ? PageOf(p) : page);
                else if (kid.Resolve() is PdfDictionary child && child.ContainsKey("S")) on.UnionWith(Walk(child, page));
            }
            return on;
        }
        var top = pdf.Catalog.GetDict("StructTreeRoot")!.Get("K")!.Resolve();
        Walk((PdfDictionary)(top is PdfArray array ? array[0].Resolve()! : top!), 0);
        return result;
    }

    [Fact]
    public static void DividedContentIsOneElementWithContentOnBothPages()
    {
        // The same document on a page that holds it all and on one that divides it: the same elements, and the
        // cell, the paragraph, the list item and the link are each one element whose content is on two pages.
        Document Build(double height)
        {
            var doc = Doc(out var s, height);
            s.AddParagraph(Lines("A", 8));
            var t = s.AddTable();
            t.AddColumn();
            t.AddColumn();
            t.AllowRowsToSplit = true;
            var row = t.AddRow();
            row.AddCell("L001");
            var inner = row.AddCell().AddTable();
            inner.AddColumn();
            inner.AllowRowsToSplit = true;
            inner.AddRow(Lines("N", 12));
            var kept = s.AddParagraph(Lines("K", 6) + "\n");
            kept.KeepWithNext = true;
            kept.AddLink("link", "https://example.org/").AddText(" more\n").AddText(Lines("Z", 6));
            kept.ListMarker = "•";
            s.AddParagraph("E001").Bookmark = "end";
            s.AddParagraph().AddText("See ").AddPageReference("end");
            return doc;
        }
        var whole = Elements(TestOutput.Record(Build(2000).Render().ToArray()));
        var divided = Elements(TestOutput.Record(Build(220).Render().ToArray()));
        Equal(string.Join(" ", whole.Select(e => e.Type)), string.Join(" ", divided.Select(e => e.Type)), "the elements:");
        True(whole.All(e => e.Pages.Count <= 1), "the document on one page is on one page");
        foreach (string type in new[] { "TD", "TR", "LBody", "LI" })
            True(divided.Any(e => e.Type == type && e.Pages.Count >= 2), $"a {type} with content on two pages: " + string.Join(" ", divided.Select(e => e.Type + "@" + string.Join(",", e.Pages))));
        Equal(2, divided.Count(e => e.Type == "TD" && e.Pages.Count >= 2), "the outer cell and the inner cell are each one element on two pages:");
    }

    // ---- page numbers that do not settle --------------------------------------------------------------------------

    [Fact]
    public static void ACellOfKeptParagraphsTallerThanAPageFillsThePage()
    {
        // Three kept paragraphs of 30 lines are taller than a page together: the page holds as many lines as fit.
        var doc = Doc(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        var cell = t.AddRow().AddCell();
        foreach (string label in new[] { "K", "L", "M" }) cell.AddParagraph(Lines(label, 30)).KeepWithNext = true;
        cell.AddParagraph("N001");
        var pages = Pages(doc);
        Equal("K30 L20 | L10 M30 N1", Where(pages, "K", "L", "M", "N"));
    }

    [Fact]
    public static void SpaceAtEitherEndOfACellMakesNoPartOfItsOwn()
    {
        // Space at the start of a cell, then lines that do not fit beneath it at the foot of the page: no box of
        // only space is left at the foot of the page.
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 49));
        var t = s.AddTable();
        t.AddColumn();
        var cell = t.AddRow().AddCell();
        cell.AddSpacer(8);
        cell.AddParagraph(Lines("C", 80));
        var pages = Pages(doc);
        Equal(0, pages[0].Lines.Count, "lines of a box beneath the paragraph");
        AllOnce(pages, Bottom, ("A", 49), ("C", 80));

        // A piece taller than a page, then space: the space is no part on the next page.
        doc = Doc(out s);
        t = s.AddTable();
        t.AddColumn();
        cell = t.AddRow().AddCell();
        var inner = cell.AddTable();
        inner.AddColumn();
        inner.AddRow("I001").Height = 700;
        cell.AddSpacer(20);
        s.AddParagraph("N001");
        pages = Pages(doc);
        Equal("I1 | N1", Where(pages, "I", "N"));
        Equal(0, pages[1].Lines.Count, "lines of a box above the paragraph on the next page");
    }

    [Fact]
    public static async Task APieceTallerThanAPageBeneathRepeatedHeaderRowsIsPlacedThere()
    {
        // The cell starts with space, so the row needs little room to start; but the piece after the space does
        // not fit beneath the paragraph, nor beneath the header rows on the next page. It is placed there, once,
        // and the layout ends.
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 10));
        var t = s.AddTable();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        t.AddHeaderRow("H001");
        var cell = t.AddRow().AddCell();
        cell.AddSpacer(10);
        var inner = cell.AddTable();
        inner.AddColumn();
        inner.AddRow("I001").Height = 700;
        cell.AddParagraph("D001");
        var cancel = TestContext.Current.CancellationToken;
        var render = Task.Run(() => Pages(doc), cancel);
        True(await Task.WhenAny(render, Task.Delay(TimeSpan.FromSeconds(10), cancel)) == render, "the layout ended");
        Equal("A10 H1 | H1 I1 | H1 D1", Where(await render, "A", "H", "I", "D"));
    }

    [Fact]
    public static void ANestedRowTallerThanAPageStartsWhereItIs()
    {
        // Three lines, then a table whose row is taller than a page: the row starts beneath the lines.
        var doc = Doc(out var s);
        var t = s.AddTable();
        t.AddColumn();
        var cell = t.AddRow().AddCell(Lines("A", 3));
        var inner = cell.AddTable();
        inner.AddColumn();
        inner.AddRow(Lines("B", 80));
        var pages = Pages(doc);
        Equal("A3 B46 | B34", Where(pages, "A", "B"));
        AllOnce(pages, Bottom, ("A", 3), ("B", 80));
    }

    [Fact]
    public static void BlankSpaceAloneFillsNoPage()
    {
        // A nested table whose first row holds an empty row taller than a page, and whose second row has text.
        var doc = Doc(out var s);
        var t = s.AddTable();
        t.AddColumn();
        var inner = t.AddRow().AddCell().AddTable();
        inner.AddColumn();
        var deepest = inner.AddRow().AddCell().AddTable();
        deepest.AddColumn();
        deepest.AddRow().MinHeight = 791;
        inner.AddRow(Lines("B", 60));
        var pages = Pages(doc);
        // The empty row fills the first page, as it was asked to; each page after it holds text.
        Equal(" | B49 | B11", Where(pages, "B"));
        AllOnce(pages.Skip(1).ToList(), Bottom, ("B", 60));
    }

    [Fact]
    public static void WhereTheHeaderLeavesNoRoomTheTextIsDividedOverIt()
    {
        // The header is taller than the page: the row of 300 lines keeps 36 points on each page. Before NUXPDF-117
        // it was drawn as it is, on one page, with nearly all of it beneath the paper.
        var doc = Doc(out var s);
        s.Header.AddParagraph(Lines("H", 60));
        var t = s.AddTable();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        t.AddRow(Lines("C", 300));
        double started = ThreadCpu.Seconds();
        var pages = Pages(doc);
        double cpu = ThreadCpu.Seconds() - started;
        AllOnce(pages, Bottom, ("C", 300));
        True(pages.Count <= 150, $"pages: {pages.Count}");
        True(cpu < 10, $"took {cpu:0.0} seconds of processor time");
    }

    [Fact]
    public static void ABlockMeasuredAheadOfItsPageShowsThePageItIsOn()
    {
        // The paragraph with the page number is measured on page 1, to see whether the kept one fits with it there.
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 50));
        Kept(s, "K", 1, borders: false);
        s.AddParagraph("N001 on page ").AddPageNumber();
        var pages = Pages(doc);
        Equal("A50 | K1 N1", Where(pages, "A", "K", "N"));
        True(pages[1].AllText.Contains("on page 2"), "the page number: " + pages[1].AllText);
    }

    /// <summary>The top and bottom of the horizontal lines drawn on each page, as "72..772 | 72..93".</summary>
    private static string Boxes(List<PageContent> pages) => string.Join(" | ", pages.Select(page =>
    {
        var lines = page.Lines.Where(l => l.IsHorizontal).ToList();
        return lines.Count == 0 ? "-" : $"{lines.Min(l => l.Y1):0}..{lines.Max(l => l.Y1):0}";
    }));

    [Fact]
    public static void ARowKeepsItsLeastHeightWhereItIsNotDivided()
    {
        // Three lines in a row of at least 700 points, taller than the page: the row is as tall as it was asked to be.
        var doc = Doc(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        var row = t.AddRow(Lines("A", 3));
        row.MinHeight = 700;
        t.AddRow("R001");
        var pages = Pages(doc);
        Equal("A3 | R1", Where(pages, "A", "R"));
        Equal("72..772 | 72..93", Boxes(pages));
    }

    [Fact]
    public static void ADividedRowWithALeastHeightHasTheHeightOfItsContent()
    {
        // Sixty lines in a row of at least 1,000 points: divided, each part is as tall as what it holds. The page
        // is filled with whole lines, and the part on the next page closes the row beneath its last line.
        var doc = Doc(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AllowRowsToSplit = true;
        t.AddRow(Lines("A", 60)).MinHeight = 1000;
        var pages = Pages(doc);
        Equal("A50 | A10", Where(pages, "A"));
        Equal("72..713 | 72..207", Boxes(pages));
    }

    [Fact]
    public static void ARowOfATableInACellKeepsItsLeastHeightAndEndsAboveTheBottom()
    {
        // A row of a table in a cell, at least 60 points high, holds a line and space after it. The cell starts
        // with lines that fill a page and part of the next. Where the foot of that page has room for the line but
        // not for the 60 points, the row goes on whole to the next page, as such a row of the outer table does:
        // no box runs beneath the bottom margin.
        int moved = 0;
        for (int fill = 92; fill <= 100; fill++)
        {
            var doc = Doc(out var s);
            var t = s.AddTable();
            t.AddColumn();
            t.AllowRowsToSplit = true;
            var cell = t.AddRow().AddCell(Lines("B", fill));
            var inner = cell.AddTable();
            inner.AddColumn();
            inner.AllowRowsToSplit = true;
            var row = inner.AddRow();
            row.MinHeight = 60;
            var innerCell = row.AddCell("C001");
            innerCell.AddSpacer(30);
            innerCell.AddSpacer(20);
            s.AddParagraph("N001");
            var pages = Pages(doc);
            AllOnce(pages, Bottom, ("B", fill), ("C", 1), ("N", 1));
            True(pages.All(page => page.Lines.All(l => Math.Max(l.Y1, l.Y2) <= Bottom + 0.01)), $"with {fill} lines, a line beneath the bottom margin: {Boxes(pages)}");
            if (Where(pages, "B", "C").Split(" | ")[1] == $"B{fill - pages[0].Texts.Count(x => x.Shown.StartsWith('B'))}") moved++;
        }
        True(moved > 0, "a row of the inner table went on to the next page");
    }

    [Fact]
    public static void TheRowsOfACellThatSpansRowsAndIsTallerThanAPageLeaveNoPageWithOnlyAnEmptyBox()
    {
        // A cell that spans both rows of a table of one column holds more than a page. Before NUXPDF-94 it was drawn
        // whole with the first row, and the second row, made as tall as the cell needs, was placed on the next page
        // with nothing in it. Now the cell is divided with its rows.
        var doc = Doc(out var s);
        var t = s.AddTable();
        t.AddColumn();
        t.AddRow().AddCell(Lines("S", 70), 1, 2);
        t.AddRow();
        s.AddParagraph("N001");
        var pages = Pages(doc);
        True(pages.All(page => page.Texts.Any(text => text.Artifact is null)), $"pages: {Where(pages, "S", "N")}, lines: {Boxes(pages)}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AKeptParagraphOnAPageWithRoomForLessThanALineGoesOnALineToAPage(bool widowControl)
    {
        // The header and the footer leave less room than one line takes: as a paragraph that is not kept, one line
        // to a page, none drawn beneath the page.
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 9 };
        var s = doc.AddSection();
        s.PageSetup = new PageSetup { Size = new PageSize(322, 51), Margins = new Margins(3), HeaderDistance = 3, FooterDistance = 3 };
        s.Header.AddParagraph("HDR");
        s.Footer.AddParagraph().AddText("PG").AddPageNumber().AddText("OF").AddPageCount().AddText("END");
        Kept(s, "K", 20).WidowControl = widowControl;
        s.AddParagraph(Lines("N", 2));
        var pages = Pages(doc);
        Equal(string.Join(" | ", Enumerable.Repeat("K1", 20).Concat(Enumerable.Repeat("N1", 2))), Where(pages, "K", "N"));
        AllOnce(pages, 51, ("K", 20), ("N", 2));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void APageCountThatMovesThePagesItIsOnIsWrittenAsItCameOut(bool borders)
    {
        // With 9 the paragraph fits on a page with the next block and moves whole: 10 pages. With 10 its line of
        // numbers takes two lines, the paragraph fills its page instead, and there are 9 pages. Five passes printed
        // 9 on 10 pages.
        int found = 0;
        foreach (int filler in borders ? new[] { 358 } : Enumerable.Range(352, 12))
            foreach (int kept in borders ? new[] { 46 } : Enumerable.Range(44, 5))
            {
                var doc = Doc(out var s);
                s.AddParagraph(Lines("F", filler));
                var p = Kept(s, "K", kept, borders);
                p.AddText("\n");
                for (int k = 0; k < 40; k++) p.AddPageCount().AddText(" ");
                s.AddParagraph(Lines("N", 3));
                s.AddParagraph(Lines("T", 10));
                var pages = Pages(doc);
                var counts = pages.SelectMany(page => System.Text.RegularExpressions.Regex.Matches(page.AllText, @"\b\d+\b")).Select(m => m.Value).Distinct().ToList();
                Equal(pages.Count.ToString(), string.Join(",", counts), $"the page count printed with {filler} lines before and {kept} kept:");
                Equal(0, doc.Warnings.Count);
                // The numbers have the room they take: the last pass left room for the larger count, so the line
                // of them stays inside the right margin.
                foreach (var t in pages.SelectMany(page => page.Texts))
                {
                    double right = t.X + new PdfFont(PdfFontFace.Helvetica, t.Size).MeasureWidth(t.Shown);
                    True(right <= 612 - 72 + 0.01, $"\"{t.Shown}\" ends at {right}, beyond the right margin at {612 - 72}");
                }
                found++;
            }
        True(found > 0, "documents were laid out");
    }
}

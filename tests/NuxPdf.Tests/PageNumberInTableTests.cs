using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A page number in a table in the text is that of the page its line stands on (NUXPDF-129). Before, it was the page
/// where the table starts, on every page of it.
/// </summary>
public static class PageNumberInTableTests
{
    private static readonly PdfPen Pen = new(PdfColor.Black, 1);

    private static Document NewDocument(bool tagged = false) => new() { Font = PdfFontFamily.Helvetica, Tagged = tagged };

    private static Paragraph Number(BlockContainer into, string before = "x ", string after = " y")
    {
        var p = into.AddParagraph(before + "[").AddPageNumber().AddText("]" + after);
        return p;
    }

    /// <summary>The text of a page without what separates its runs.</summary>
    private static string TextOf(PageContent page) => string.Concat(page.Texts.Select(t => t.Value)).Replace(" ", "");

    /// <summary>Checks that each number in brackets is that of its page; returns how many there are and the number of pages.</summary>
    private static (int Numbers, int Pages) AllRight(Document doc)
    {
        var pages = PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()));
        int numbers = 0;
        for (int i = 0; i < pages.Count; i++)
            foreach (Match m in Regex.Matches(TextOf(pages[i]), @"\[(.*?)\]"))
            {
                Equal((i + 1).ToString(), m.Groups[1].Value, $"the number on page {i + 1} of {pages.Count}:");
                numbers++;
            }
        return (numbers, pages.Count);
    }

    /// <summary>Where a run ends that has no space made wider. The rows of a header are bold.</summary>
    private static double End(PageContent.Text text) =>
        text.X + new PdfFont(text.Font == "Helvetica-Bold" ? PdfFontFace.HelveticaBold : PdfFontFace.Helvetica, text.Size).MeasureWidth(text.Value);

    // ---- the number is that of the page -----------------------------------------------------------------------

    private static void Rows(Section s, int count, Action<TableRow, int> fill, bool together = true)
    {
        var t = s.AddTable();
        t.AllowRowsToSplit = !together;
        t.AddColumn();
        for (int i = 0; i < count; i++) fill(t.AddRow(), i);
    }

    private static readonly Dictionary<string, (int Numbers, Action<Section> Fill)> Places = new()
    {
        ["rows"] = (500, s => Rows(s, 500, (row, _) => Number(row.AddCell()))),
        ["a divided row"] = (600, s => Rows(s, 1, (row, _) => { var cell = row.AddCell(); for (int i = 0; i < 600; i++) Number(cell); }, together: false)),
        ["lines of one paragraph"] = (600, s => Rows(s, 1, (row, _) =>
        {
            var p = row.AddCell().AddParagraph();
            for (int i = 0; i < 600; i++) p.AddText("[").AddPageNumber().AddText("]\n");
        }, together: false)),
        ["rows with an exact height"] = (40, s => Rows(s, 40, (row, _) => { row.Height = 200; Number(row.AddCell()); })),
        ["more than 100 pages"] = (220, s => Rows(s, 220, (row, _) => { row.MinHeight = 300; Number(row.AddCell()); })),
        ["paragraphs with borders"] = (300, s => Rows(s, 1, (row, _) =>
        {
            var cell = row.AddCell();
            for (int i = 0; i < 300; i++) Number(cell, "a\nb ", " c\nd").Borders = Borders.All(Pen);
        }, together: false)),
        ["a frame in a cell"] = (300, s => Rows(s, 300, (row, _) => Number(row.AddCell("cell").AddTextFrame(100, 0, 150).Content))),
        ["a nested table"] = (4 * 121, s => Rows(s, 4, (row, _) =>
        {
            var inner = row.AddCell().AddTable();
            inner.AddColumn();
            Number(inner.AddHeaderRow().AddCell());
            for (int i = 0; i < 120; i++) Number(inner.AddRow().AddCell());
        }, together: false)),
        ["joined rows"] = (6 * 150, s =>
        {
            var t = s.AddTable();
            t.AddColumn();
            t.AddColumn();
            for (int i = 0; i < 6 * 90; i++)
            {
                var row = t.AddRow();
                if (i % 90 == 0)
                {
                    var tall = row.AddCell("", rowSpan: 90);
                    for (int k = 0; k < 60; k++) Number(tall);
                }
                Number(row.AddCell());
            }
        }),
        // Each number finds its own page in the passes; one paragraph in many rows has many.
        ["one paragraph in all rows"] = (500, s =>
        {
            var p = new Paragraph("[").AddPageNumber().AddText("]");
            Rows(s, 500, (row, _) => row.AddCell().Add(p));
        }),
        ["a table in a frame in the text"] = (1, s =>
        {
            s.AddPageBreak();
            for (int i = 0; i < 10; i++) { s.AddParagraph("text"); s.AddPageBreak(); }
            var t = s.AddTextFrame(0, 100, 200).Content.AddTable();
            t.AddColumn();
            Number(t.AddRow().AddCell());
        }),
    };

    public static TheoryData<string> PlaceNames => new(Places.Keys);

    [Theory]
    [MemberData(nameof(PlaceNames))]
    public static void ANumberIsThatOfThePageItStandsOn(string place)
    {
        foreach (bool tagged in new[] { false, true })
        {
            var doc = NewDocument(tagged);
            Places[place].Fill(doc.AddSection());
            var (numbers, pages) = AllRight(doc);
            Equal(Places[place].Numbers, numbers, "numbers");
            True(pages >= (place.StartsWith("more", StringComparison.Ordinal) ? 100 : 10), $"the numbers get wider on the way: {pages} pages");
            Assert.Empty(doc.Warnings);
        }
    }

    [Fact]
    public static void AHeaderRowThatIsRepeatedShowsTheNumberOfEachPage()
    {
        var doc = NewDocument();
        var t = doc.AddSection().AddTable();
        t.AddColumn();
        Number(t.AddHeaderRow().AddCell());
        for (int i = 0; i < 220; i++) t.AddRow("row").MinHeight = 300;
        Equal((110, 110), AllRight(doc));
    }

    [Fact]
    public static void ATableInAHeaderAndAFooterAndAParagraphInTheTextAreAsTheyWere()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        foreach (BlockContainer place in new BlockContainer[] { s.Header, s.Footer })
        {
            var t = place.AddTable();
            t.AddColumn();
            t.AddRow().AddCell().AddParagraph("[").AddPageNumber().AddText("] of ").AddPageCount();
        }
        // The page the paragraph starts on, on its last line too.
        s.AddParagraph(string.Join('\n', Enumerable.Repeat("line", 600)) + "\nstarts on ").AddPageNumber().AddText(".");
        var pages = PageContent.OfAll(doc.Render().ToArray());
        True(pages.Count > 10, "pages");
        for (int i = 0; i < pages.Count; i++) Equal(2, Regex.Matches(TextOf(pages[i]), $@"\[{i + 1}\]of{pages.Count}").Count, $"the header and the footer of page {i + 1}");
        Assert.Contains("startson1.", TextOf(pages[^1]));
    }

    [Fact]
    public static void ThePageCountBesideTheNumberIsRight()
    {
        var doc = NewDocument();
        var t = doc.AddSection().AddTable();
        t.AddColumn();
        t.AddHeaderRow().AddCell().AddParagraph("[").AddPageNumber().AddText("] of ").AddPageCount();
        for (int i = 0; i < 24; i++) t.AddRow("row").MinHeight = 300;
        var pages = PageContent.OfAll(doc.Render().ToArray());
        Assert.Equal(Enumerable.Range(1, 12).Select(i => $"[{i}]of12rowrow"), pages.Select(TextOf));
    }

    [Fact]
    public static void RtfHasTheFieldOfTheWordProcessor()
    {
        var doc = NewDocument();
        var t = doc.AddSection().AddTable();
        t.AddColumn();
        Number(t.AddHeaderRow().AddCell());
        Assert.Matches(@"\\trhdr[\s\S]*PAGE", doc.ToRtf());
    }

    // ---- what is beside the number ----------------------------------------------------------------------------

    /// <summary>
    /// A table of 12 pages with a header row that shows the page, or the given text in its place. All that depends on
    /// where the number ends is in the row: alignments (one from the column), tabs, a justified line, a link, an underline, a bookmark, a
    /// character the font does not have, and a list marker.
    /// </summary>
    private static Document WithHeaderRow(string? literal, bool tagged)
    {
        var doc = NewDocument(tagged);
        var s = doc.AddSection();
        s.PageSetup.Size = new PageSize(792, 792);
        s.AddParagraph().AddInternalLink("to the row", "mark");
        var t = s.AddTable();
        for (int i = 0; i < 5; i++) t.AddColumn(null, i == 4 ? TextAlignment.Right : TextAlignment.Left);
        var header = t.AddHeaderRow();
        Paragraph Add(TableCell cell, string before, Action<Paragraph>? set = null)
        {
            var p = cell.AddParagraph(before);
            set?.Invoke(p);
            if (literal is null) p.AddPageNumber(); else p.AddText(literal);
            return p;
        }
        var link = new TextStyle { Underline = true, Color = PdfColor.Blue };
        var first = header.AddCell();
        Add(first, "Left ").AddText(" of ").AddLink("many", "https://example.com/a", link);
        Add(first, "Right ", p => p.Alignment = TextAlignment.Right).AddText(" of ").AddLink("many", "https://example.com/b", link).Bookmark = "mark";
        Add(first, "Middle ", p => p.Alignment = TextAlignment.Center).AddText(" under", new TextStyle { Underline = true }).AddInternalLink(" go", "mark");
        var second = header.AddCell();
        Add(second, "Justified lines ", p => p.Alignment = TextAlignment.Justify).AddText(" without-a-place for the next word in the first line");
        Add(second, "a", p => { p.TabStops.Add(new TabStop(60, TabAlignment.Center, TabLeader.Dots)); p.TabStops.Add(TabStop.RightEdge(TabLeader.Dots)); p.AddTab(); }).AddText("m").AddTab().AddText("end");
        var third = header.AddCell();
        Add(third, "Missing \u0416 ").AddText(" \u0416");
        var boxed = Add(third, "Box ", p => p.Alignment = TextAlignment.Right);
        boxed.AddText(" x", new TextStyle { Bold = true, FontSize = 14 });
        boxed.Borders = Borders.All(Pen);
        var fourth = header.AddCell();
        fourth.AddBullet("item ").AddText("n");
        Add(fourth, "", p => p.ListMarker = "-").AddText(" tail");
        var inner = fourth.AddTable();
        inner.AddColumn();
        Add(inner.AddRow().AddCell(), "Deep ", p => p.Alignment = TextAlignment.Right).AddText("!");
        Add(fourth, "After ").AddText("!");
        var fifth = header.AddCell();
        Add(fifth, "Column ").AddText("!");
        // The other numbers of the line are those the passes came to, of two digits here, also when it is laid out again.
        Add(fifth, "").AddText("/").AddPageCount().AddText(" ").AddPageReference("last");
        for (int i = 0; i < 24; i++) t.AddRow("row").MinHeight = 240;
        t.Rows[^1].Cells[0].Blocks.OfType<Paragraph>().Single().Bookmark = "last";
        return doc;
    }

    /// <summary>The areas of the links of a page with where they lead.</summary>
    private static List<string> LinksOf(PdfDocument pdf, int page)
    {
        if (pdf.Pages[page].Dictionary.GetArray("Annots") is not { } annots) return [];
        return annots.Items.Select(item =>
        {
            var a = (PdfDictionary)item.Resolve();
            string rect = string.Join(" ", a.GetArray("Rect")!.Items.Select(n => ((PdfNumber)n.Resolve()).Value.ToString("0.###")));
            string to = a.GetArray("Dest") is { } dest
                ? $"page {pdf.Pages.ToList().FindIndex(p => ReferenceEquals(p.Dictionary, dest[0].Resolve())) + 1} at {((PdfNumber)dest[3].Resolve()).Value:0.###}"
                : a.GetDict("A")!.GetText("URI")!;
            return rect + " " + to;
        }).ToList();
    }

    /// <summary>
    /// Each page is as it is with the number typed into the text: byte for byte in its content, which has the marked
    /// content too, and in the areas and targets of its links. The row was laid out for page 12.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void EachPageIsAsWithItsNumberTypedIn(bool tagged)
    {
        var doc = WithHeaderRow(null, tagged);
        var pdf = RoundTrip(doc.Render());
        Equal(12, pdf.Pages.Count);
        for (int page = 1; page <= 12; page++)
        {
            var typed = WithHeaderRow(page.ToString(), tagged);
            var expected = RoundTrip(typed.Render());
            Equal(12, expected.Pages.Count);
            // The first line that differs says more than two pages of content.
            foreach (var (typedLine, line) in ContentOf(expected.Pages[page - 1]).Split('\n').Zip(ContentOf(pdf.Pages[page - 1]).Split('\n')))
                Equal(typedLine, line, $"page {page}:");
            Equal(ContentOf(expected.Pages[page - 1]).Length, ContentOf(pdf.Pages[page - 1]).Length, $"length of page {page}:");
            Assert.Equal(LinksOf(expected, page - 1), LinksOf(pdf, page - 1));
            // A missing character is told once for a page, however often the row was laid out.
            Assert.Equal(typed.Warnings.Select(w => (w.Kind, w.PageNumber, w.Message)), doc.Warnings.Select(w => (w.Kind, w.PageNumber, w.Message)));
            if (tagged) Assert.Equal(Structure(expected), Structure(pdf));
        }
        Assert.NotEmpty(LinksOf(pdf, 0));
        Assert.NotEmpty(LinksOf(pdf, 11));
        Assert.NotEmpty(doc.Warnings);
    }

    /// <summary>The types of the structure elements in order, with the marked content and annotations each has.</summary>
    private static List<string> Structure(PdfDocument pdf)
    {
        var result = new List<string>();
        Walk(pdf.Catalog.GetDict("StructTreeRoot")!, 0);
        return result;

        void Walk(PdfDictionary element, int depth)
        {
            var kids = element.Get("K")?.Resolve();
            var items = kids is PdfArray array ? array.Items.Select(i => i.Resolve()).ToList() : kids is null ? new List<PdfObject>() : [kids];
            var page = element.Get("Pg")?.Resolve();
            result.Add($"{depth} {element.GetName("S")} on {pdf.Pages.ToList().FindIndex(p => ReferenceEquals(p.Dictionary, page))}: " +
                string.Join(",", items.Select(i => i is PdfNumber n ? n.Value.ToString() : i is PdfDictionary d && d.GetName("S") is null ? "object" : "element")));
            foreach (var kid in items.OfType<PdfDictionary>()) if (kid.GetName("S") != null) Walk(kid, depth + 1);
        }
    }

    /// <summary>
    /// The row of a heading, a bookmark and a link that is laid out again on its first page: with 12 pages it has room
    /// for two digits, and shows 1 there.
    /// </summary>
    [Fact]
    public static void AHeadingWithItsPageNumberIsABookmarkAtItsPlace()
    {
        var doc = NewDocument(tagged: true);
        var s = doc.AddSection();
        s.AddTableOfContents();
        s.AddPageBreak();
        var t = s.AddTable();
        t.AddColumn();
        var heading = t.AddHeaderRow().AddCell().AddHeading("Heading ");
        heading.AddPageNumber();
        heading.Alignment = TextAlignment.Right;
        for (int i = 0; i < 24; i++) t.AddRow("row").MinHeight = 280;
        var pdf = doc.Render();
        var entry = Assert.Single(pdf.Outline.Items);
        True(ReferenceEquals(pdf.Pages[1], entry.Page), "the bookmark leads to the first page of the table");
        var pages = PageContent.OfAll(pdf.ToArray());
        Assert.Contains("2", TextOf(pages[0]));
        for (int i = 1; i < pages.Count; i++) Assert.StartsWith($"Heading{i + 1}", TextOf(pages[i]));
        // At the right edge of the cell on every page.
        Assert.All(pages.Skip(1), page => Near(536, page.Texts.Where(text => text.Value.Contains("eading") || Regex.IsMatch(text.Value, @"^\d+$")).Max(End), "the end of the heading"));
    }

    // ---- where the lines would be broken elsewhere ------------------------------------------------------------

    /// <summary>
    /// In columns of every width near the limit the shorter number lets another word on the line. Then the lines stay
    /// as they were laid out: each word is on each page once, in its order, with the right number.
    /// </summary>
    [Theory]
    [InlineData(TextAlignment.Left)]
    [InlineData(TextAlignment.Right)]
    [InlineData(TextAlignment.Justify)]
    public static void NoWordIsLostWhereTheShorterNumberWouldBreakTheLinesElsewhere(TextAlignment align)
    {
        const string Before = "aa bb cc ", After = " dd ee ff gg hh ii jj kk ll mm";
        bool keptLines = false;
        for (double width = 20; width < 130; width += 1.5)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            var t = s.AddTable();
            t.CellPadding = 0;
            t.AddColumn(width);
            Number(t.AddHeaderRow().AddCell(), Before, After).Alignment = align;
            for (int i = 0; i < 11; i++) t.AddRow("r").MinHeight = 340;
            var pages = PageContent.OfAll(doc.Render().ToArray());
            Equal(11, pages.Count);
            for (int i = 0; i < pages.Count; i++)
            {
                Equal($"aabbcc[{i + 1}]ddeeffgghhiijjkkllmmr", TextOf(pages[i]), $"page {i + 1}, column of {width} points:");
                // As many lines on every page, and none beyond the column.
                Equal(LineCount(pages[10]), LineCount(pages[i]), $"lines on page {i + 1}, column of {width} points:");
                Assert.All(pages[i].Texts, text => True(End(text) <= 72 + width + 0.01, $"\"{text.Value}\" on page {i + 1} ends at {End(text)}, column of {width} points"));
            }
            // Whether the paragraph with a number of one digit is broken elsewhere, which this test is about.
            var alone = NewDocument();
            var one = alone.AddSection().AddTable();
            one.CellPadding = 0;
            one.AddColumn(width);
            one.AddRow().AddCell().AddParagraph($"{Before}[9]{After}");
            keptLines |= LineCount(PageContent.OfAll(alone.Render().ToArray())[0]) != LineCount(pages[0]) - 1;
        }
        True(keptLines, "a column where the lines are broken elsewhere");

        static int LineCount(PageContent page) => page.Texts.Select(text => Math.Round(text.Y, 2)).Distinct().Count();
    }

    /// <summary>
    /// Page numbers that never settle: with "9" the row fits on a page and starts page 10, with "10" it is a line taller, is divided and starts
    /// on page 9. The last pass laid it out with "9" and has it on page 10, where the lines would be broken elsewhere: what is beside
    /// the number makes room for the second digit (NUXPDF-299).
    /// </summary>
    [Theory]
    [InlineData(TextAlignment.Left)]
    [InlineData(TextAlignment.Right)]
    [InlineData(TextAlignment.Center)]
    [InlineData(TextAlignment.Justify)]
    public static void ANumberThatIsWiderThanTheOneBeforeStandsOverNothing(TextAlignment align)
    {
        int apart = 0;
        for (double width = 74; width < 86; width++)
        {
            var doc = new Document { Font = PdfFontFamily.Arimo };
            doc.Styles.Normal.SpaceAfter = 0;
            var s = doc.AddSection();
            for (int i = 0; i < 7; i++)
            {
                s.AddParagraph("page");
                s.AddPageBreak();
            }
            for (int i = 0; i < 48; i++) s.AddParagraph("x");
            // One line in the first pass, which does not know the page, and two in the others: they are one more, and the last guesses "9".
            TableCell Cell(double wide)
            {
                var t = s.AddTable();
                (t.CellPadding, t.Border, t.AllowRowsToSplit) = (0, null, false);
                t.AddColumn(wide);
                return t.AddRow().AddCell();
            }
            Cell(24).AddParagraph("ab ").AddPageReference("end");
            s.AddParagraph("ten");
            var cell = Cell(width);
            cell.AddParagraph("aa [").AddPageNumber().AddText("] bb cc dd ee ff gg hh ii jj", new TextStyle { Bold = true }).Alignment = align;
            for (int i = 0; i < 49; i++) cell.AddParagraph("r");
            s.AddParagraph("end").Bookmark = "end";
            var page = PageContent.OfAll(doc.ToArray()).Single(page => page.Texts.Any(text => text.Value.StartsWith("aa")));
            var number = page.Texts.Single(text => text.Value.StartsWith("aa"));
            var after = page.Texts.Single(text => text.Value.StartsWith(']'));
            Near(number.X + number.Width, after.X, $"the text after \"{number.Value}\" in a column of {width} points:");
            // Laid out for page 10 it would have less text on this line.
            if (number.Value == "aa [10" && after.Value.StartsWith("] bb cc dd")) apart++;
        }
        True(apart > 0, "a row that was laid out with the shorter number");
    }

    // ---- one long paragraph on many pages ---------------------------------------------------------------------

    /// <summary>
    /// A paragraph is laid out again for each page it is drawn on, all of its lines, until that comes to ten times its
    /// lines and 10,000 more. From there on its lines keep their places, with the right number.
    /// </summary>
    [Theory]
    [InlineData(1, 10_010)]
    [InlineData(100, 110)]
    [InlineData(20_000, 10)]
    public static void AParagraphIsLaidOutAgainForSoManyPagesOnly(int count, int pages)
    {
        static List<LineFragment> Lines(int count, int page) => Enumerable.Range(0, count).Select(_ => new LineFragment
        {
            Pieces = [new Piece { Text = page.ToString(), Style = ResolvedStyle.None, Font = new PdfFont(PdfFontFace.Helvetica, 10), Number = new(page.ToString(), "place", false), X = page }],
        }).ToList();
        int laidOut = 0;
        var paragraph = new NumberedParagraph(Lines(count, 1), page => { laidOut++; return Lines(count, page.Shown); });
        Equal(1.0, paragraph.LineOn(new(1, null, 1), 0).Pieces[0].X);
        Equal(0, laidOut, "times laid out again for the page it was laid out for");
        for (int page = 2; page < pages + 12; page++)
            foreach (int line in new[] { 0, count - 1 })
            {
                var piece = Assert.Single(paragraph.LineOn(new(page, null, page), line).Pieces);
                Equal(page.ToString(), piece.Text);
                // Laid out again the piece is at the place of its page; otherwise at that of page 1.
                Equal(page < pages + 2 ? page : 1.0, piece.X, $"the place on page {page}:");
            }
        Equal(pages, laidOut, "times laid out again");
    }

    [Fact]
    public static void OneLongParagraphInTwoRowsHasTheRightNumbers()
    {
        // The passes find one page for each number, that in the second row: the first row is drawn on others.
        int lines = LongRun.Quick ? 4_000 : 16_000;
        var p = new Paragraph();
        for (int i = 0; i < lines; i++) p.AddText("p[").AddPageNumber().AddText("]\n");
        var doc = NewDocument();
        Rows(doc.AddSection(), 2, (row, _) => row.AddCell().Add(p), together: false);
        Equal(2 * lines, AllRight(doc).Numbers);
    }

    // ---- in the items of a list (NUXPDF-127) --------------------------------------------------------------------

    private const string ItemText = "aa bb cc dd ee ff";

    /// <summary>A header row over 11 pages with a list item that has the page number, or the given text, in its first line.</summary>
    private static List<PageContent> WithItem(double width, string marker, TextAlignment align, bool borders, string? literal)
    {
        var doc = NewDocument();
        var t = doc.AddSection().AddTable();
        t.CellPadding = 0;
        t.Border = null;
        t.AddColumn(width);
        var item = t.AddHeaderRow().AddCell().AddNumbered(1, "");
        item.ListMarker = marker;
        item.Alignment = align;
        item.AddText("[");
        if (literal is null) item.AddPageNumber(); else item.AddText(literal);
        item.AddText("] " + ItemText);
        if (borders) item.Borders = Borders.All(Pen);
        for (int i = 0; i < 11; i++) t.AddRow("r").MinHeight = 340;
        var pages = PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()));
        Equal(11, pages.Count);
        return pages;
    }

    /// <summary>
    /// The first line of an item starts after a marker wider than its indent, or beneath it where no word has room
    /// beside it. The number is put in when the row is drawn: the marker, the number and each word are on every page
    /// once, on the same lines, clear of one another. In a wide column all is where it is with the number typed in.
    /// </summary>
    [Theory]
    [InlineData("100.", TextAlignment.Left, false)]
    [InlineData("100.", TextAlignment.Center, false)]
    [InlineData("100.", TextAlignment.Right, false)]
    [InlineData("100.", TextAlignment.Justify, false)]
    [InlineData("100.", TextAlignment.Left, true)]
    [InlineData("100.", TextAlignment.Center, true)]
    [InlineData("Article 12", TextAlignment.Left, false)]
    [InlineData("Article 12", TextAlignment.Center, true)]
    [InlineData("1.", TextAlignment.Center, false)]
    public static void AnItemOfAListKeepsClearOfItsMarkerWithTheNumberOfEachPage(string marker, TextAlignment align, bool borders)
    {
        bool alone = false, beside = false;
        for (double width = 38; width < 200; width += 3.5)
        {
            var pages = WithItem(width, marker, align, borders, null);
            string where = $"column of {width} points";
            List<double>? lines = null;
            for (int i = 0; i < pages.Count; i++)
            {
                string page = $"page {i + 1}, {where}";
                Equal($"{marker}[{i + 1}]{ItemText}r".Replace(" ", ""), TextOf(pages[i]), page);
                var mark = pages[i].Texts[0];
                Equal(marker, mark.Value, page);
                var here = pages[i].Texts.Select(text => Math.Round(text.Y, 2)).Distinct().ToList();
                Assert.Equal(lines ??= here, here);
                var beneath = pages[i].Texts.Skip(1).Where(text => Math.Abs(text.Y - mark.Y) < 0.01).ToList();
                (alone, beside) = (alone | beneath.Count == 0, beside | beneath.Count > 0);
                Assert.All(beneath, text => True(text.X >= End(mark) + 1, $"\"{text.Value}\" starts at {text.X} and the marker ends at {End(mark)}, {page}"));
                // A border line at the left and a column with less room than one word may leave no room for either.
                if (!borders) Assert.All(pages[i].Texts.Skip(1), text => True(End(text) <= 72 + width + 0.01, $"\"{text.Value}\" ends at {End(text)}, {page}"));
            }
            if (width < 170) continue;
            foreach (int number in new[] { 1, 9, 10, 11 })
                Assert.Equal(WithItem(width, marker, align, borders, number.ToString())[number - 1].Texts.Select(text => (text.Value, text.X, text.Y)),
                    pages[number - 1].Texts.Select(text => (text.Value, text.X, text.Y)));
        }
        True(beside, "a column where the text starts beside the marker");
        True(alone || marker == "1.", "a column where the marker has a line to itself");
    }

    /// <summary>A column so narrow that the number itself is cut, a digit or two to a line.</summary>
    [Fact]
    public static void ANumberThatIsCutIsWhole()
    {
        for (double width = 4; width < 30; width += 2)
        {
            var doc = NewDocument();
            var t = doc.AddSection().AddTable();
            t.CellPadding = 0;
            t.AddColumn(width);
            t.AddColumn(100);
            var header = t.AddHeaderRow();
            Number(header.AddCell(), "", "");
            header.AddCell("");
            for (int i = 0; i < 205; i++)
            {
                var row = t.AddRow();
                row.MinHeight = 260;
                Number(row.AddCell(), "", "");
            }
            var pages = PageContent.OfAll(doc.Render().ToArray());
            True(pages.Count > 100, "pages");
            for (int i = 0; i < pages.Count; i++)
                Assert.Matches($@"^(\[{i + 1}\])+$", TextOf(pages[i]));
        }
    }

    /// <summary>
    /// With 9 the row is as tall as a page and moves to page 10. With 10 it is taller, is divided, and starts on page 9.
    /// The passes end, and the number is that of the page it is on.
    /// </summary>
    [Fact]
    public static void ANumberThatMovesItsOwnPageIsWrittenAsItCameOut()
    {
        int moved = 0;
        for (int lines = 44; lines < 53; lines++)
        {
            var doc = NewDocument();
            doc.FontSize = 11;
            var s = doc.AddSection();
            for (int i = 0; i < 8; i++) { s.AddParagraph("text"); s.AddPageBreak(); }
            s.AddParagraph("text\ntext\ntext");
            var t = s.AddTable();
            t.AddColumn();
            var p = t.AddRow().AddCell().AddParagraph();
            for (int i = 0; i < 28; i++) p.AddText("[").AddPageNumber().AddText("] ");
            p.AddText(string.Concat(Enumerable.Repeat("\nword", lines)));
            var (numbers, pages) = AllRight(doc);
            Equal(28, numbers);
            var content = PageContent.OfAll(doc.Render().ToArray());
            Equal(lines, content.Sum(page => Regex.Matches(TextOf(page), "word").Count), "lines");
            bool first = TextOf(content[8]).Contains("[9]", StringComparison.Ordinal);
            if (!first) moved++;
        }
        True(moved is > 0 and < 9, $"some documents have the row on page 9 and some on page 10: {moved}");
    }

    /// <summary>
    /// A number that is wider than its column is cut over two lines, and the page ends between them (NUXPDF-268). The rest shows the number its start
    /// shows, that of the page before: it was the rest of the number of its own page, or nothing at all where that one fits on a line.
    /// </summary>
    [Theory]
    [InlineData(88, "lxxx", "viii")]    // the next page is lxxxix, which is cut too
    [InlineData(89, "lxxx", "ix")]      // the next page is xc, which is not
    [InlineData(38, "xxx", "viii")]     // the next page is xxxix
    public static void ANumberCutOverTwoLinesAtTheFootOfAPageShowsItsRestOnTheNextPage(int first, string start, string rest)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 11, PageSetup = new PageSetup { Size = new PageSize(200, 280), Margins = new Margins(20) } };
        (doc.Styles.Normal.LineHeight, doc.Styles.Normal.SpaceAfter) = (12, 0);
        var s = doc.AddSection();
        (s.PageNumberFormat, s.FirstPageNumber) = ("i", first);
        s.AddParagraph(string.Join("\n", Enumerable.Repeat("above", 18)));
        var table = s.AddTable();
        (table.CellPadding, table.Border, table.AllowRowsToSplit, table.SpaceBefore) = (0, null, true, 0);
        table.AddColumn(20);
        var p = table.AddRow().AddCell().AddParagraph("in\n");
        p.AddPageNumber().AddText("\nend");
        p.WidowControl = false;
        var pages = PageContent.OfAll(TestOutput.Record(doc.ToArray())).ConvertAll(page => string.Join(" ", page.Texts.OrderBy(t => t.Y).Select(t => t.Value.Trim()).Where(t => t != "above")));
        Equal($"in {start} | {rest} end", string.Join(" | ", pages));
    }

    /// <summary>A number cut over three lines and more: every line of it shows a part of the number its start shows, wherever the page ends between them.</summary>
    [Theory]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    public static void ANumberCutOverManyLinesIsOneNumberOnBothPages(int above)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 11, PageSetup = new PageSetup { Size = new PageSize(200, 280), Margins = new Margins(20) } };
        (doc.Styles.Normal.LineHeight, doc.Styles.Normal.SpaceAfter) = (12, 0);
        var s = doc.AddSection();
        (s.PageNumberFormat, s.FirstPageNumber) = ("i", 87);
        s.AddParagraph(string.Join("\n", Enumerable.Repeat("above", above)));
        var table = s.AddTable();
        (table.CellPadding, table.Border, table.AllowRowsToSplit, table.SpaceBefore) = (0, null, true, 0);
        table.AddColumn(9);
        var p = table.AddRow().AddCell().AddParagraph();
        p.AddPageNumber();
        p.WidowControl = false;
        var pages = PageContent.OfAll(TestOutput.Record(doc.ToArray())).ConvertAll(page => string.Concat(page.Texts.OrderBy(t => t.Y).Select(t => t.Value.Trim()).Where(t => t != "above")));
        Equal("lxxxvii", string.Concat(pages));
        Equal(2, pages.Count(page => page.Length > 0));
    }
}

using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// The small layout rules of NUXPDF-71: a section's own page setup, headings in cells, frames, headers and
/// footers, tables that are too wide, and the border lines of paragraphs and cells.
/// </summary>
public static class SmallLayoutRuleTests
{
    private static Document NewDocument(bool tagged = false) => new() { Font = PdfFontFamily.Helvetica, Tagged = tagged };

    private static (double Width, double Height)[] Papers(Document doc) => doc.Render().Pages.Select(page => (page.Width, page.Height)).ToArray();

    private static readonly (double, double) Letter = (612, 792), LetterTurned = (792, 612);
    private static readonly (double, double) A4 = (PageSize.A4.Width, PageSize.A4.Height), A4Turned = (PageSize.A4.Height, PageSize.A4.Width);

    // ---- the page setup of a section ------------------------------------------------------------------------

    [Fact]
    public static void ChangingThePageSetupOfASectionChangesThatSectionOnly()
    {
        var doc = NewDocument();
        doc.PageSetup = new PageSetup { Size = PageSize.A4, Margins = new Margins(50) };
        doc.AddSection().AddParagraph("One");
        var second = doc.AddSection();
        second.PageSetup.Landscape = true;
        second.AddParagraph("Two");
        doc.AddSection().AddParagraph("Three");

        Assert.Equal([A4, A4Turned, A4], Papers(doc));
        Assert.Equal(new Margins(50), second.PageSetup.Margins);
        Assert.NotSame(doc.PageSetup, second.PageSetup);
        Assert.Same(second.PageSetup, second.PageSetup);
        True(!doc.PageSetup.Landscape, "the document's own setup is as it was");
    }

    [Fact]
    public static void ASectionFollowsTheDocumentUntilItsPageSetupIsRead()
    {
        var doc = NewDocument();
        doc.AddSection().AddParagraph("Follows");
        var own = doc.AddSection();
        own.AddParagraph("Has a copy");
        // Laying out is not reading: both still follow.
        Assert.Equal([Letter, Letter], Papers(doc));
        doc.PageSetup.Landscape = true;
        Assert.Equal([LetterTurned, LetterTurned], Papers(doc));

        _ = own.PageSetup;
        doc.PageSetup.Landscape = false;
        Assert.Equal([Letter, LetterTurned], Papers(doc));
        doc.PageSetup = new PageSetup { Size = PageSize.A4 };
        Assert.Equal([A4, LetterTurned], Papers(doc));

        // Null is taken, and says that the section follows the document again.
        own.PageSetup = null;
        Assert.Equal([A4, A4], Papers(doc));
        Assert.Equal(PageSize.A4, own.PageSetup.Size);

        var given = new PageSetup { Size = PageSize.A5 };
        own.PageSetup = given;
        Assert.Same(given, own.PageSetup);
    }

    [Fact]
    public static void ASectionThatDoesNotKnowItsDocumentStartsFromANewPageSetup()
    {
        var doc = NewDocument();
        doc.PageSetup = new PageSetup { Size = PageSize.A4 };
        var follows = new Section();
        var read = new Section();
        read.PageSetup.Landscape = true;
        doc.Sections.Add(follows);
        doc.Sections.Add(read);
        Assert.Equal([A4, LetterTurned], Papers(doc));
    }

    [Fact]
    public static void RtfWritesTheSameSetupForASectionThatWasReadAndNotChanged()
    {
        static Document Made()
        {
            var doc = NewDocument();
            doc.PageSetup = new PageSetup { Size = PageSize.A4, Margins = new Margins(50) };
            doc.AddSection().AddParagraph("One");
            doc.AddSection().AddParagraph("Two");
            return doc;
        }
        var read = Made();
        foreach (var section in read.Sections) _ = section.PageSetup;
        Assert.Equal(Made().ToRtf(), read.ToRtf());

        // Writing is not reading: a section that followed the document before still follows it.
        var followed = Made();
        _ = followed.ToRtf();
        followed.PageSetup.Landscape = true;
        var fresh = Made();
        fresh.PageSetup.Landscape = true;
        Assert.Equal(fresh.ToRtf(), followed.ToRtf());
        Assert.Equal([A4Turned, A4Turned], Papers(followed));

        // The page of the file is that of its first section.
        var turned = Made();
        turned.Sections[0].PageSetup.Landscape = true;
        string rtf = turned.ToRtf();
        Assert.Equal(1, rtf.Split("\\lndscpsxn").Length - 1);
        Assert.Contains("\\paperw16838\\paperh11906\\marg", rtf);
        // The word for a file in landscape is not used where a section is in portrait (NUXPDF-152).
        Assert.DoesNotContain("\\landscape", rtf);
    }

    [Fact]
    public static void ThreadsThatReadThePageSetupOfASectionAtOnceGetOneCopy()
    {
        for (int round = 0; round < 200; round++)
        {
            var section = NewDocument().AddSection();
            using var together = new Barrier(4);
            var read = new PageSetup[4];
            var threads = Enumerable.Range(0, 4).Select(i => new Thread(() => { together.SignalAndWait(); read[i] = section.PageSetup; })).ToList();
            threads.ForEach(thread => thread.Start());
            threads.ForEach(thread => thread.Join());
            True(read.All(setup => ReferenceEquals(setup, section.PageSetup)), "every thread got the setup the section has");
        }
    }

    // ---- headings: bookmarks and the contents list ----------------------------------------------------------

    private static List<(string Title, int Page)> Bookmarks(PdfDocument pdf)
    {
        var found = new List<(string, int)>();
        void Collect(IEnumerable<PdfOutlineItem> items)
        {
            foreach (var item in items)
            {
                found.Add((item.Title, pdf.Pages.ToList().IndexOf(item.Page!) + 1));
                Collect(item.Children);
            }
        }
        Collect(pdf.Outline.Items);
        return found;
    }

    /// <summary>The pages that the links on a page lead to, in the order they are on it.</summary>
    private static List<int> LinkTargets(PdfDocument pdf, PdfPage page)
    {
        var targets = new List<int>();
        foreach (var item in ((PdfArray)page.Dictionary.Get("Annots")!).Items)
            if (((PdfDictionary)item.Resolve()).Get("Dest") is PdfArray dest)
                targets.Add(pdf.Pages.ToList().FindIndex(p => ReferenceEquals(p.Dictionary, dest.Items[0].Resolve())) + 1);
        return targets;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void TheContentsListNamesHeadingsWhereverTheyAreInTheTextInTheirOrder(bool tagged)
    {
        var doc = NewDocument(tagged);
        var s = doc.AddSection();
        s.Header.AddHeading("In the header");
        s.Footer.AddTable().AddRow("")[0].AddHeading("In a table in the footer");
        s.AddTableOfContents();
        s.AddPageBreak();
        s.AddHeading("Before");
        var row = s.AddTable().AddRow("plain", "", "");
        row[1].AddHeading("In a cell", 2);
        row[2].AddTable().AddRow("")[0].AddHeading("In a table in a cell", 3);
        row[2].AddHeading("Too deep", 4);
        s.AddPageBreak();
        s.AddTextFrame(300, 300, 200).Content.AddHeading("In a frame", 2);
        var framed = s.AddTextFrame(300, 500, 200).AddTable().AddRow("")[0];
        framed.AddParagraph("By its level").OutlineLevel = 1;
        s.AddHeading("After");

        var pdf = RoundTrip(doc.Render());
        string[] titles = ["Before", "In a cell", "In a table in a cell", "In a frame", "By its level", "After"];
        int[] pages = [2, 2, 2, 3, 3, 3];
        var list = PageContent.Of(pdf.Pages[0]).Texts.Where(text => text.Y > 72 && text.Y < 700 && !text.Value.StartsWith('.')).Select(text => text.Value).ToList();
        Assert.Equal(titles.Zip(pages, (title, page) => new[] { title, page.ToString() }).SelectMany(x => x), list);
        // An entry has a link on its title and one on its number.
        Assert.Equal(pages.SelectMany(page => new[] { page, page }), LinkTargets(pdf, pdf.Pages[0]));
        // The bookmarks are the same headings, and the one that is too deep for the list.
        Assert.Equal(["Before", "In a cell", "In a table in a cell", "Too deep", "In a frame", "By its level", "After"], Bookmarks(pdf).Select(b => b.Title));
        Assert.Equal([2, 2, 2, 2, 3, 3, 3], Bookmarks(pdf).Select(b => b.Page));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AHeadingInARepeatedHeaderRowIsOneBookmarkAndOneEntryOnItsFirstPage(bool tagged)
    {
        var doc = NewDocument(tagged);
        var s = doc.AddSection();
        s.AddTableOfContents();
        s.AddPageBreak();
        var table = s.AddTable();
        table.AddHeaderRow("")[0].AddHeading("Members");
        for (int i = 0; i < 100; i++) table.AddRow("Row " + i);

        var pdf = RoundTrip(doc.Render());
        True(pdf.Pages.Count >= 4, "the table goes over three pages or more");
        for (int i = 1; i < pdf.Pages.Count; i++) Assert.Contains("Members", ContentOf(pdf.Pages[i]));
        Assert.Equal([("Members", 2)], Bookmarks(pdf));
        Assert.Equal([2, 2], LinkTargets(pdf, pdf.Pages[0]));
        Assert.Equal(["Members", "2"], PageContent.Of(pdf.Pages[0]).Texts.Where(text => !text.Value.StartsWith('.')).Select(text => text.Value));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AHeadingInAFrameOrATableOfAHeaderIsNoBookmarkEither(bool tagged)
    {
        var doc = NewDocument(tagged);
        var s = doc.AddSection();
        s.Header.AddTextFrame(300, 10, 100).Content.AddHeading("Framed");
        s.Header.AddTable().AddRow("")[0].AddHeading("In a cell");
        s.AddParagraph("Text");
        s.AddPageBreak();
        s.AddHeading("Chapter");
        var pdf = RoundTrip(doc.Render());
        Assert.Equal([("Chapter", 2)], Bookmarks(pdf));
        // It is still drawn, on every page.
        foreach (var page in pdf.Pages) True(ContentOf(page).Contains("Framed") && ContentOf(page).Contains("In a cell"), "the header is on every page");
    }

    [Theory]
    [InlineData(36, 1, true)]
    [InlineData(35.9, 1, false)]
    [InlineData(68, 3, true)]      // an entry of level 3 is indented by 32 points
    [InlineData(67.9, 3, false)]
    public static void AContentsListWithoutRoomNamesOnlyTheHeadingsOutsideCellsAndFrames(double width, int level, bool named)
    {
        var doc = NewDocument();
        doc.PageSetup = new PageSetup { Size = new PageSize(width + 100, 700), Margins = new Margins(50) };
        var s = doc.AddSection();
        s.AddTableOfContents();
        s.AddPageBreak();
        s.AddHeading("Out", level);
        s.AddTable().AddRow().AddCell().AddHeading("Cell", level);
        s.AddTextFrame(0, 300, 100).Content.AddHeading("Frame", level);
        string list = string.Concat(Regex.Matches(ContentOf(RoundTrip(doc.Render()).Pages[0]), @"\(((?:[^()\\]|\\.)*)\)\s*Tj").Select(m => m.Groups[1].Value));
        Assert.Contains("Out", list);
        Equal((named, named), (list.Contains("Cell"), list.Contains("Frame")), "the headings in the cell and in the frame are named");
    }

    [Fact]
    public static void AContentsListOnPagesWithoutRoomStaysAsShortAsItWas()
    {
        // Margins wider than the page leave a column of one point, where every letter is a line and every line a page.
        var doc = NewDocument();
        doc.PageSetup = new PageSetup { Size = new PageSize(100, 60), Margins = new Margins(60) };
        var list = doc.AddSection();
        list.AddTableOfContents();
        var wide = doc.AddSection();
        wide.PageSetup = new PageSetup();
        var table = wide.AddTable();
        for (int i = 0; i < 500; i++) table.AddRow().AddCell().AddHeading("A heading of the table, number " + i);
        True(doc.Render().Pages.Count < 40, "the list adds no pages for the headings of the table");
    }

    // ---- a table that is too wide ---------------------------------------------------------------------------

    private static Table WithColumns(BlockContainer container, string text, params double?[] widths)
    {
        var table = container.AddTable();
        foreach (var width in widths) table.AddColumn(width);
        table.AddRow([.. widths.Select((_, i) => i == 0 ? text : "x")]);
        return table;
    }

    [Fact]
    public static void ATableThatIsAsWideAsItsRoomIsNoWarning()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        WithColumns(s, "exact", 234, 234);
        WithColumns(s, "shared", 400, null);
        WithColumns(s, "no widths", null, null, null);
        // Widths that do not add up to 468 to the last bit, and one that is off by less than can be seen.
        WithColumns(s, "thirds", Enumerable.Repeat((double?)(468 / 7.0), 7).ToArray());
        WithColumns(s, "rounded", 468.005);
        // Off by more, but 468 is still 100 % of it in the two decimals of the message.
        WithColumns(s, "nearly", 468.02);
        WithColumns(s, "nearly, in two", 234.006, 234.006);
        doc.Render();
        Assert.Empty(doc.Warnings);
        WithColumns(s, "over", 468.05);
        doc.Render();
        var warning = Assert.Single(doc.Warnings);
        Assert.Equal(LayoutWarningKind.TableMadeNarrower, warning.Kind);
        Assert.Contains("are 468.05 points wide together and there is room for 468, so each was made narrower, to 99.99 % of its width.", warning.Message);
        // In a narrow place a hundredth of a point is more than a hundredth of a percent, and the widths would look equal.
        var narrow = NewDocument();
        WithColumns(narrow.AddSection().AddTextFrame(0, 0, 20).Content, "x", 20.008);
        narrow.Render();
        Assert.Empty(narrow.Warnings);
    }

    [Fact]
    public static void ATableOverSeveralPagesIsNamedOnceOnItsFirstPage()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph("Page one");
        s.AddPageBreak();
        var table = WithColumns(s, "First row", 300, 300);
        for (int i = 0; i < 100; i++) table.AddRow("Row " + i, "x");
        True(doc.Render().Pages.Count >= 4, "the table is on several pages");
        var warning = Assert.Single(doc.Warnings);
        Assert.Same(table, warning.Source);
        Assert.Equal(2, warning.PageNumber);
        Assert.Contains(" on page 2, the table that begins \"First row\",", warning.Message);
    }

    [Fact]
    public static void TheWarningSaysThatACellBeyondTheColumnsGotNoWidth()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        table.AddColumn(600);
        table.AddRow("One", "Two");
        doc.Render();
        Assert.EndsWith("to 78 % of its width, and nothing was left for a column without a width.", Assert.Single(doc.Warnings).Message);
    }

    [Fact]
    public static void TheWarningSaysWhereTheTableIsAndIsGivenOnceForATable()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        var header = WithColumns(s.Header, "On every page", 500);
        s.AddParagraph("Page one");
        s.AddPageBreak();
        var outer = WithColumns(s, "outer", 200, 200);
        var inner = WithColumns(outer.Rows[0][1], "inner", 150, 150, null);
        var framed = WithColumns(s.AddTextFrame(0, 400, 100).Content, "", 101);
        // Its first row is taller than a page, so it is drawn in parts.
        var divided = WithColumns(s, string.Join("\n", Enumerable.Range(0, 120).Select(i => "line " + i)), 600);
        divided.HeaderRowCount = 0;

        doc.Render();
        Assert.Equal([header, inner, framed, divided], doc.Warnings.Select(w => w.Source));
        Assert.All(doc.Warnings, w => Assert.Equal(LayoutWarningKind.TableMadeNarrower, w.Kind));
        Assert.Equal([1, 2, 2, 2], doc.Warnings.Select(w => w.PageNumber));
        Assert.Equal([
            "The columns of a table in the header on page 1, the table that begins \"On every page\", are 500 points wide together and there is room for 468, so each was made narrower, to 93.6 % of its width.",
            "The columns of a table in a cell of another table on page 2, the table that begins \"inner\", are 300 points wide together and there is room for 192, so each was made narrower, to 64 % of its width, and nothing was left for a column without a width.",
            "The columns of a table in a text frame on page 2 are 101 points wide together and there is room for 100, so each was made narrower, to 99.01 % of its width.",
            "The columns of a table in the text of a section on page 2, the table that begins \"line 0 line 1 line 2 line 3 li...\", are 600 points wide together and there is room for 468, so each was made narrower, to 78 % of its width.",
        ], doc.Warnings.Select(w => w.Message));
        // A second run gives an equal list.
        var first = doc.Warnings;
        doc.Render();
        Assert.Equal(first, doc.Warnings);
    }

    // ---- border lines of a paragraph and a cell ---------------------------------------------------------------

    private static string Page(Document doc, int page = 0) => ContentOf(RoundTrip(doc.Render()).Pages[page]);
    private static int Rectangles(string content) => Regex.Matches(content, @" re S\b").Count;
    private static int Strokes(string content) => Regex.Matches(content, @" l S\b").Count;

    private static PdfPen Dashed(double gap = 2) => new(PdfColor.Red, 1) { DashPattern = [3, gap] };

    [Fact]
    public static void EqualPensAreOneRectangleInAParagraphAndInACell()
    {
        Document Build(Func<PdfPen> pen, PdfPen bottom, bool cell)
        {
            var doc = NewDocument();
            var borders = new Borders { Left = pen(), Top = pen(), Right = pen(), Bottom = bottom };
            if (!cell) doc.AddSection().AddParagraph("Boxed").Borders = borders;
            else
            {
                var table = doc.AddSection().AddTable();
                table.Border = null;
                table.AddRow("Boxed").Cells[0].Borders = borders;
            }
            return doc;
        }
        foreach (bool cell in new[] { false, true })
        {
            string where = cell ? "a cell" : "a paragraph", page = Page(Build(() => Dashed(), Dashed(), cell));
            Equal((1, 0), (Rectangles(page), Strokes(page)), $"{where}, four dashed pens that are equal: rectangles and lines");
            page = Page(Build(() => new PdfPen(PdfColor.Red, 1), new PdfPen(PdfColor.Red, 1) { DashPattern = [] }, cell));
            Equal((1, 0), (Rectangles(page), Strokes(page)), $"{where}, no dashes and an empty pattern: rectangles and lines");
            page = Page(Build(() => Dashed(), Dashed(gap: 1), cell));
            Equal((0, 4), (Rectangles(page), Strokes(page)), $"{where}, other dashes at the bottom: rectangles and lines");
        }
    }

    [Theory]
    [InlineData(60, true, true, 28.5)]     // 60 less two pens of 1 point and 1 point for the text, divided by two
    [InlineData(40, true, false, 38)]
    [InlineData(40, false, true, 38)]
    [InlineData(100, true, true, 48.5)]
    [InlineData(103, true, true, 50)]      // 50 at each side leaves the text exactly its point
    [InlineData(300, true, true, 50)]
    [InlineData(2, true, true, 0)]         // no room for the lines themselves
    public static void PaddingLeavesTheTextAPointAndTheBoxItsColumn(double width, bool left, bool right, double expected)
    {
        var pen = new PdfPen(PdfColor.Red, 1);
        var paragraph = new Paragraph("x") { Padding = 50, SpaceAfter = 0, Borders = new Borders { Left = left ? pen : null, Top = pen, Right = right ? pen : null, Bottom = pen } };
        var doc = NewDocument();
        var box = Assert.IsType<BorderedParagraphFragment>(LayoutEngine.LayoutParagraph(paragraph, width, new LayoutContext { Document = doc }, doc.BaseTextStyle()).Single());
        var insets = doc.Styles.FormatOf(paragraph, doc.BaseTextStyle()).BorderInsets(width)!.Value;
        Near(left ? 1 + expected : 0, insets.Left, "left");
        Near(right ? 1 + expected : 0, insets.Right, "right");
        Equal((51.0, 51.0), (insets.Top, insets.Bottom), "above and beneath the padding stays");
        if (width > 2) Near(width, box.BoxWidth, "the box is as wide as its column");
    }

    [Theory]
    [InlineData(100, 30, 10, 28.5)]   // 60 between the indents, less two pens of 1 point and 1 point for the text, divided by two
    [InlineData(143, 30, 10, 50)]     // 50 at each side leaves the text exactly its point
    [InlineData(142, 0, 40, 49.5)]
    [InlineData(142, 40, 0, 49.5)]
    public static void PaddingLeavesTheTextAPointBetweenTheIndents(double width, double leftIndent, double rightIndent, double expected)
    {
        var paragraph = new Paragraph("x") { Padding = 50, LeftIndent = leftIndent, RightIndent = rightIndent, Borders = Borders.All(new PdfPen(PdfColor.Red, 1)) };
        var doc = NewDocument();
        var box = Assert.IsType<BorderedParagraphFragment>(LayoutEngine.LayoutParagraph(paragraph, width, new LayoutContext { Document = doc }, doc.BaseTextStyle()).Single());
        var insets = doc.Styles.FormatOf(paragraph, doc.BaseTextStyle()).BorderInsets(width)!.Value;
        Equal((1 + expected, 1 + expected), (insets.Left, insets.Right), "left and right");
        Near(leftIndent, box.BoxX, "the box starts at the left indent");
        Near(width - leftIndent - rightIndent, box.BoxWidth, "and ends at the right indent");
    }

    [Fact]
    public static void ThePaddingOfAParagraphInANarrowColumnStaysInTheColumnInPdfAndRtf()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        table.AddColumn(40);
        table.AddColumn(200);
        table.CellPadding = 0;
        table.Border = null;
        var row = table.AddRow("", "Beside");
        var narrow = row.Cells[0].AddParagraph("x");
        narrow.Borders = Borders.All(new PdfPen(PdfColor.Red, 1));
        narrow.Padding = 30;
        var box = Regex.Match(Page(doc), @"([\d.]+) [\d.]+ ([\d.]+) [\d.]+ re S");
        Equal("72.5 39", box.Groups[1].Value + " " + box.Groups[2].Value, "the box is 40 points wide, and its line is inside it");
        // A line of 1 point and 18.5 points of padding, in twentieths of a point.
        Assert.Contains(@"\li390\ri390", doc.ToRtf());
    }

    // ---- where a link to a paragraph with border lines leads ----------------------------------------------------

    [Theory]
    [InlineData(null, 0)]
    [InlineData("all", 13)]
    [InlineData("top", 13)]
    [InlineData("bottom", 0)]
    [InlineData("all, around three lines", 13)]
    public static void ALinkLeadsToTheTopOfTheBox(string? borders, double above)
    {
        var pen = new PdfPen(PdfColor.Red, 3);
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph().AddInternalLink("Go", "there");
        s.AddPageBreak();
        s.AddSpacer(100);
        var heading = s.AddHeading(borders == "all, around three lines" ? "There\nit\nis" : "There");
        heading.SpaceBefore = 20;
        heading.Bookmark = "there";
        heading.Padding = 10;
        heading.Borders = borders switch { "all" or "all, around three lines" => Borders.All(pen), "top" => new Borders { Top = pen }, "bottom" => new Borders { Bottom = pen }, _ => null };
        var rendered = doc.Render();
        var pdf = RoundTrip(rendered);

        // The top of the paragraph is 72 + 100 + 20 points down the page, whether it has lines or not.
        var link = (PdfDictionary)Assert.Single(pdf.Pages[0].Dictionary.GetArray("Annots")!.Items).Resolve();
        double linkTop = ((PdfNumber)link.GetArray("Dest")![3].Resolve()).Value;
        double bookmarkTop = ((PdfNumber)pdf.Catalog.GetDict("Outlines")!.GetDict("First")!.GetArray("Dest")![3].Resolve()).Value;
        Near(792 - 192 + 4, bookmarkTop, "the bookmark leads 4 points above the box");
        Near(bookmarkTop, linkTop, "the link leads to the same place");
        // Without the rule it would lead to the text, this much lower.
        double text = double.Parse(Regex.Match(ContentOf(pdf.Pages[1]), @"1 0 0 -1 [\d.]+ ([\d.]+) Tm").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var font = new PdfFont(PdfFontFace.HelveticaBold, 20);
        Near(192 + above + (font.LineHeight - font.Ascent - font.Descent) / 2 + font.Ascent, text, "the baseline of the heading");
    }
}

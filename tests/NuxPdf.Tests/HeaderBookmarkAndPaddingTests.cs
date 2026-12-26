using System.Globalization;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// The layout rules of NUXPDF-116: bookmarks in headers and footers, widths a column cannot have, text at a centered
/// tab stop near the right edge, and padding wider than its cell or frame.
/// </summary>
public static class HeaderBookmarkAndPaddingTests
{
    private static Document NewDocument(bool tagged = false) => new() { Font = PdfFontFamily.Helvetica, Tagged = tagged };

    /// <summary>The texts of a page with the place each starts at.</summary>
    private static List<(string Text, double X, double Y)> Texts(PdfPage page) =>
        Regex.Matches(ContentOf(page), @"1 0 0 -1 (\S+) (\S+) Tm \((.*?)\) Tj").Select(m => (m.Groups[3].Value, Number(m.Groups[1]), Number(m.Groups[2]))).ToList();

    private static double Number(Group g) => double.Parse(g.Value, CultureInfo.InvariantCulture);

    /// <summary>The page, from 1, and the distance from its top that each link on a page leads to.</summary>
    private static List<(int Page, double Top)> Links(PdfDocument pdf, int page) =>
        pdf.Pages[page - 1].Dictionary.GetArray("Annots")!.Items.Select(item => ((PdfDictionary)item.Resolve()).GetArray("Dest")!)
            .Select(dest => (pdf.Pages.ToList().FindIndex(p => ReferenceEquals(p.Dictionary, dest[0].Resolve())) + 1, 792 - ((PdfNumber)dest[3].Resolve()).Value)).ToList();

    // ---- a bookmark in a header or a footer ------------------------------------------------------------------

    [Theory]
    [InlineData("header", false)]
    [InlineData("header", true)]
    [InlineData("footer", false)]
    [InlineData("table", false)]
    [InlineData("frame", false)]
    public static void ABookmarkInAHeaderIsOnTheFirstPageOfItsSection(string place, bool tagged)
    {
        var doc = NewDocument(tagged);
        var first = doc.AddSection();
        first.AddParagraph().AddText("On page ").AddPageReference("mark");
        first.AddPageBreak();
        first.AddParagraph("Two");
        var second = doc.AddSection();
        second.PageSetup.HeaderDistance = 30;
        BlockContainer container = place switch
        {
            "footer" => second.Footer,
            "table" => second.Header.AddTable().AddRow().AddCell(),
            "frame" => second.Header.AddTextFrame(0, 50, 100).Content,
            _ => second.Header,
        };
        container.AddParagraph("Marked").Bookmark = "mark";
        for (int i = 0; i < 3; i++) { second.AddParagraph("Text"); second.AddPageBreak(); }
        second.AddParagraph("End");

        var pdf = RoundTrip(doc.Render());
        Equal(6, pdf.Pages.Count);
        Equal("3", Texts(pdf.Pages[0])[^1].Text, "the page number");
        var (page, top) = Assert.Single(Links(pdf, 1));
        Equal(3, page, "the page the link leads to");
        double text = Texts(pdf.Pages[2]).Single(t => t.Text == "Marked").Y;
        True(text - top is > 4 and < 24, $"the link leads to just above the text: {top} and {text}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public static void ABookmarkInTheTextComesBeforeOneOfTheSameNameInAHeader(int page)
    {
        var doc = NewDocument();
        var section = doc.AddSection();
        section.Header.AddParagraph("Header").Bookmark = "mark";
        section.AddParagraph().AddPageReference("mark");
        for (int i = 1; i <= 4; i++)
        {
            var p = section.AddParagraph("Page " + i);
            if (i == page) p.Bookmark = "mark";
            if (i < 4) section.AddPageBreak();
        }
        var pdf = RoundTrip(doc.Render());
        Equal(page.ToString(), Texts(pdf.Pages[0])[1].Text, "the page number");
        var link = Assert.Single(Links(pdf, 1));
        Equal(page, link.Page, "the page the link leads to");
        True(link.Top > 60, $"it leads to the text and not to the header: {link.Top}");
    }

    [Fact]
    public static void OfTwoHeadersWithOneBookmarkTheFirstCounts()
    {
        var doc = NewDocument();
        for (int i = 0; i < 3; i++)
        {
            var section = doc.AddSection();
            if (i > 0) section.Header.AddParagraph("Header").Bookmark = "mark";
            section.AddParagraph().AddPageReference("mark");
        }
        var pdf = RoundTrip(doc.Render());
        for (int page = 1; page <= 3; page++)
        {
            Equal("2", Texts(pdf.Pages[page - 1])[^1].Text);
            Equal(2, Assert.Single(Links(pdf, page)).Page);
        }
    }

    [Fact]
    public static void ABookmarkInTheTextOfAnEarlierSectionComesBeforeOneInALaterHeader()
    {
        var doc = NewDocument();
        var first = doc.AddSection();
        first.AddParagraph("One");
        first.AddPageBreak();
        first.AddParagraph("Two").Bookmark = "mark";
        var second = doc.AddSection();
        second.Header.AddParagraph("Header").Bookmark = "mark";
        second.AddParagraph().AddPageReference("mark");
        var pdf = RoundTrip(doc.Render());
        Equal("2", Texts(pdf.Pages[2])[^1].Text, "the page number");
        var (page, top) = Assert.Single(Links(pdf, 3));
        Equal(2, page, "the page the link leads to");
        True(top > 60, $"it leads to the text: {top}");
    }

    // ---- the same beneath a header or footer that leaves no room for the text (NUXPDF-117) --------------------

    /// <summary>
    /// The blocks of such a header are laid out once for all pages of the section, a paragraph as one piece, and after
    /// the first page the lines off the paper are left out. The bookmark is on the first page all the same.
    /// </summary>
    [Theory]
    [InlineData("header", 0, 90, false)]
    [InlineData("header", 0, 90, true)]
    [InlineData("header", 90, 1, false)]  // the paragraph itself is beneath the paper
    [InlineData("header", 90, 3, false)]
    [InlineData("header", 90, 90, true)]
    [InlineData("footer", 0, 90, false)]  // it starts above the paper
    [InlineData("footer", 90, 1, false)]
    public static void ABookmarkInAHeaderWithoutRoomIsOnTheFirstPageOfItsSection(string place, int linesAbove, int lines, bool pageNumber)
    {
        static string Lines(int count) => string.Join('\n', Enumerable.Repeat("line", count));
        var doc = NewDocument();
        var first = doc.AddSection();
        first.AddParagraph().AddText("On page ").AddPageReference("mark");
        first.AddPageBreak();
        first.AddParagraph("Two");
        var second = doc.AddSection();
        var container = place == "header" ? second.Header : second.Footer;
        if (linesAbove > 0) container.AddParagraph(Lines(linesAbove));
        var marked = container.AddParagraph(Lines(lines));
        marked.Bookmark = "mark";
        if (pageNumber) marked.AddPageNumber();
        for (int i = 0; i < 3; i++) { second.AddParagraph("Text"); second.AddPageBreak(); }
        second.AddParagraph().AddPageReference("mark");

        var rendered = doc.Render();
        Equal(LayoutWarningKind.HeaderOrFooterTooTall, Assert.Single(doc.Warnings).Kind);
        var pdf = RoundTrip(rendered);
        Equal(6, pdf.Pages.Count);
        Equal("3", Texts(pdf.Pages[0])[^1].Text, "the page number");
        Equal("3", Texts(pdf.Pages[5])[^1].Text, "and on the last page of the section itself");
        Equal(3, Assert.Single(Links(pdf, 1)).Page, "the page the link leads to");
        Equal(3, Assert.Single(Links(pdf, 6)).Page);
    }

    /// <summary>
    /// With a count of pages and no page reference, only the headers and footers are laid out again when the count is
    /// known, and then those of the first page are one piece too: all of it is drawn there, also what is off the paper.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public static void ALinkToABookmarkInAHeaderWithoutRoomLeadsToTheFirstPageWhenTheHeaderIsLaidOutAgain(int linesAbove)
    {
        var doc = NewDocument();
        doc.AddSection().AddParagraph().AddInternalLink("Go", "mark");
        var second = doc.AddSection();
        second.Header.AddParagraph(string.Join('\n', Enumerable.Repeat("line", linesAbove + 1)));
        second.Header.AddParagraph(string.Join('\n', Enumerable.Repeat("line", 90))).Bookmark = "mark";
        second.Footer.AddParagraph("of ").AddPageCount();
        for (int i = 0; i < 3; i++) { second.AddParagraph("Text"); second.AddPageBreak(); }
        second.AddParagraph("End");
        var pdf = RoundTrip(doc.Render());
        Equal(5, pdf.Pages.Count);
        Assert.Contains(Texts(pdf.Pages[1]), t => t.Text is "5" or "of 5");
        Equal(2, Assert.Single(Links(pdf, 1)).Page, "the page the link leads to");
    }

    [Fact]
    public static void PaddingAndCenteredTabsAreTheSameBeneathAHeaderWithoutRoomAndInIt()
    {
        static void Fill(BlockContainer into, string mark)
        {
            var table = into.AddTable();
            table.CellPadding = 60;
            table.Border = null;
            table.AddColumn(100);
            table.AddRow("p" + mark);
            var p = into.AddParagraph();
            p.TabStops.Add(new TabStop(460, TabAlignment.Center));
            p.AddText("Name").AddTab().AddText("tabbed" + mark);
        }
        var doc = NewDocument();
        var section = doc.AddSection();
        Fill(section.Header, "h");
        section.Header.AddParagraph(string.Join('\n', Enumerable.Repeat("line", 90)));
        for (int i = 0; i < 2; i++) { if (i > 0) section.AddPageBreak(); Fill(section, "b"); }
        var pdf = RoundTrip(doc.Render());
        // The padding leaves the cells too narrow for their words, which has a warning of its own.
        Equal(LayoutWarningKind.HeaderOrFooterTooTall, Assert.Single(doc.Warnings, w => w.Kind != LayoutWarningKind.ColumnTooNarrow).Kind);
        Equal(2, pdf.Pages.Count);
        var font = new PdfFont(PdfFontFace.Helvetica, doc.FontSize);
        foreach (var page in pdf.Pages)
            foreach (string mark in new[] { "h", "b" })
            {
                // The room of one point holds a letter to a line, half of what is beside it from the edge of the cell.
                Near(72 + 49.5, Texts(page).First(t => t.Text == "p").X, "in the cell");
                Near(540 - font.MeasureWidth("tabbed" + mark), Texts(page).Single(t => t.Text == "tabbed" + mark).X, "at the stop");
            }
        Equal(4, pdf.Pages.Sum(page => Texts(page).Count(t => t.Text == "p" && Math.Abs(t.X - 121.5) < 0.01)), "each cell on each page");
    }

    // ---- the width of a column -------------------------------------------------------------------------------

    [Theory]
    [InlineData(-50.0)]
    [InlineData(-0.001)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(2147483648.0)]
    public static void AWidthThatAColumnCannotHaveIsRefusedByName(double width)
    {
        var table = NewDocument().AddSection().AddTable();
        var column = table.AddColumn(100);
        foreach (var refused in new[] { Assert.Throws<ArgumentOutOfRangeException>(() => column.Width = width), Assert.Throws<ArgumentOutOfRangeException>(() => table.AddColumn(width)) })
            True(refused.Message.StartsWith("The Width of a table column is 0 to 2147483647 points, or null", StringComparison.Ordinal), refused.Message);
        Equal<double?>(100, column.Width, "the width is as it was");
        Equal(1, table.Columns.Count, "and no column was added");
    }

    [Fact]
    public static void AColumnMayHaveNoWidthAndTheWidthZero()
    {
        var column = new TableColumn { Width = 0 };
        Equal<double?>(0, column.Width);
        column.Width = 2147483647;
        column.Width = null;
        True(column.Width is null, "null is taken");
    }

    // ---- a centered tab stop near the right edge -------------------------------------------------------------

    private static readonly ResolvedStyle Plain = new(PdfFontFamily.Helvetica, 10, PdfColor.Black, false, false, false);

    private static List<LineFragment> Tabbed(string text, double stop, TabAlignment alignment)
    {
        var p = new Paragraph();
        p.TabStops.Add(new TabStop(stop, alignment));
        p.AddText("Name").AddTab().AddText(text);
        return LayoutEngine.LayoutParagraph(p, 400, new LayoutContext(), Plain).OfType<LineFragment>().ToList();
    }

    private static readonly double Letter = new PdfFont(PdfFontFace.Helvetica, 10).MeasureWidth("n"), Name = new PdfFont(PdfFontFace.Helvetica, 10).MeasureWidth("Name");

    [Theory]
    [InlineData(300, 30)]   // 167 points: from 217 to 383 around the stop
    [InlineData(300, 36)]   // 200 points: it ends exactly at the edge or just past it
    [InlineData(300, 50)]   // 278 points: in the middle of the stop it would end at 439
    [InlineData(390, 10)]
    [InlineData(400, 10)]
    [InlineData(5000, 10)]  // a stop past the edge is at the edge
    public static void TextAtACenteredStopEndsAtTheRightEdgeAtTheLatest(double stop, int letters)
    {
        double width = letters * Letter;
        var line = Assert.Single(Tabbed(new string('n', letters), stop, TabAlignment.Center));
        Near(Math.Min(Math.Min(stop, 400) - width / 2, 400 - width), line.Pieces[^1].X, "where the text starts");
    }

    [Fact]
    public static void TextTooWideForItsStopStartsWhereTheTabStarts()
    {
        foreach (var alignment in new[] { TabAlignment.Center, TabAlignment.Right })
        {
            var line = Assert.Single(Tabbed(new string('n', 40), 60, alignment));
            Near(Name, line.Pieces[^1].X, $"{alignment}: beside the text before it, and not over it");
            // Text that has no room on the line at all starts the next one, as ever.
            var lines = Tabbed(new string('n', 70), 60, alignment);
            Equal(2, lines.Count);
            Equal(0.0, lines[1].Pieces[0].X);
        }
    }

    [Fact]
    public static void TheWordsAfterACenteredTabFillTheLineBeforeItIsBroken()
    {
        var lines = Tabbed(string.Join(' ', Enumerable.Repeat("nnnn", 30)), 300, TabAlignment.Center);
        Equal(2, lines.Count);
        var last = lines[0].Pieces[^1];
        True(last.X + last.Width <= 400.01, "it ends on the line");
        True(lines[0].Pieces[2].X - Name < 4 * Letter + 3, "and starts beside the text before the tab, less than a word from it");
    }

    // ---- padding wider than its cell or its frame ------------------------------------------------------------

    [Theory]
    [InlineData(100, 10, 10)]
    [InlineData(100, 49.5, 49.5)]   // exactly the point that content has at the least
    [InlineData(100, 49.6, 49.5)]
    [InlineData(100, 60, 49.5)]
    [InlineData(100, 5000, 49.5)]
    [InlineData(1, 4, 0)]
    [InlineData(0, 4, 0)]
    public static void PaddingAtTheSidesIsNeverWiderThanItsCellOrFrame(double width, double padding, double expected)
    {
        Near(expected, LayoutEngine.SidePadding(padding, width));

        var doc = NewDocument();
        doc.PageSetup.Size = new PageSize(612, 12000);
        var section = doc.AddSection();
        var table = section.AddTable();
        table.CellPadding = padding;
        table.Border = null;
        table.AddColumn(width);
        table.AddColumn(200);
        table.AddRow("x", padding < 100 ? "y" : "");
        var frame = section.AddTextFrame(300, 0, width);
        frame.Padding = padding;
        frame.AddParagraph("z");
        var texts = Texts(RoundTrip(doc.Render()).Pages[0]).ToDictionary(t => t.Text);
        Near(72 + expected, texts["x"].X, "in the cell");
        if (padding < 100) Near(72 + width + padding, texts["y"].X, "the cell beside it has room for its padding");
        Near(372 + expected, texts["z"].X, "in the frame");
        // Above the text the padding is what was asked for.
        Near(texts["x"].Y, texts["z"].Y, "the same above in both");
        True(texts["x"].Y > 72 + padding, $"beneath the padding: {texts["x"].Y}");
    }

    [Fact]
    public static void WhatACellTooNarrowForItsPaddingHoldsHasNoNegativeWidthInRtf()
    {
        var doc = NewDocument();
        var table = doc.AddSection().AddTable();
        table.CellPadding = 60;
        table.AddColumn(100);
        table.AddRow().AddCell().AddImage(PdfImage.FromFile(Asset("logo.png")));
        // One point, in twentieths, and half of that in height.
        Assert.Contains(@"\picwgoal20\pichgoal10", doc.ToRtf());
    }
}

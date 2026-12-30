using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// What is in a text frame and off the paper cannot be seen, and a warning says so (NUXPDF-266). What is set over the edge on purpose gives none.
/// </summary>
public static class FrameOffPaperTests
{
    // A page of 600 by 800 points, and frames placed from its edges.
    private const double Width = 600, Height = 800;
    private static readonly PdfImage Logo = PdfImage.FromFile(Asset("logo.png"));

    private static (Document Doc, Section Section) New()
    {
        var doc = new Document { FontSize = 10, PageSetup = new PageSetup { Size = new PageSize(Width, Height) } };
        return (doc, doc.AddSection());
    }

    private static TextFrame Frame(BlockContainer into, double left, double top, double width)
    {
        var frame = into.AddTextFrame(left, top, width);
        frame.HorizontalReference = frame.VerticalReference = FrameReference.Page;
        return frame;
    }

    private static LayoutWarning[] Warnings(Document doc)
    {
        TestOutput.Record(doc.Render().ToArray());
        // The report has a line for each warning, and no other of a frame on that page.
        var warnings = doc.Warnings.ToArray();
        string[] pages = doc.GetLayout().ToString().Split("\n\n");
        foreach (var warning in warnings) Assert.Contains("\n! " + warning.Message, pages[warning.PageNumber]);
        for (int page = 1; page < pages.Length; page++)
            if (warnings.Length == 0 || warnings.Any(warning => warning.PageNumber == page)) Assert.DoesNotContain(" of this are off the ", pages[page]);
        return warnings;
    }

    private static string Only(Document doc, TextFrame frame)
    {
        var warning = Assert.Single(Warnings(doc));
        Equal(LayoutWarningKind.ContentClipped, warning.Kind);
        Assert.Same(frame, warning.Source);
        return warning.Message;
    }

    [Fact]
    public static void OneWarningNamesTheFrameThePageAndTheEdge()
    {
        var (doc, section) = New();
        section.AddParagraph("One");
        section.AddPageBreak();
        section.AddParagraph("Two");
        var frame = Frame(section, 340, 200, 300);
        frame.Border = PdfPen.Black();
        frame.AddParagraph("Prices of the year, and what they are for each of the shelves, with the work and the way to you.");
        frame.AddTable().AddRow("One", "Two", "Three").Cells[2].Alignment = TextAlignment.Right;
        frame.AddQrCode("https://example.org", 60).Alignment = TextAlignment.Right;
        Equal("A text frame in the text of a section on page 2, the frame that begins \"Prices of the year, and what t...\", runs 40 points off the right edge of the paper, "
            + "so not all of its content can be seen. Give it a smaller Left or Width.", Only(doc, frame));
        Equal(2, doc.Warnings[0].PageNumber);
        frame.Left = 300;
        Assert.Empty(Warnings(doc));
    }

    [Theory]
    [InlineData(-30, 100, "30 points off the left edge of the paper, so not all of its content can be seen. Give it a larger Left.")]
    [InlineData(100, -5, "5 points off the top edge of the paper, so not all of its content can be seen. Give it a larger Top.")]
    [InlineData(100, 795, " off the bottom edge of the paper, so not all of its content can be seen. Give it a smaller Top or less content.")]
    [InlineData(-30, -5, "30 points off the left edge and 5 points off the top edge of the paper, so not all of its content can be seen. Give it a larger Left and a larger Top.")]
    [InlineData(100, -3000, "3000 points off the top edge of the paper, so not all of its content can be seen. Give it a larger Top.")]
    public static void EachEdgeCounts(double left, double top, string said)
    {
        var (doc, section) = New();
        var frame = Frame(section, left, top, 200);
        frame.AddParagraph("Words");
        Assert.EndsWith(said, Only(doc, frame));
    }

    [Fact]
    public static void HeadersFootersCellsAndFramesInFramesAreAlike()
    {
        var (doc, section) = New();
        section.AddParagraph("One");
        section.AddPageBreak();
        section.AddParagraph("Two");
        var frame = Frame(section.Header, 500, 10, 200);
        frame.AddParagraph("On every page").Alignment = TextAlignment.Right;
        Assert.StartsWith("A text frame in the header on page 1, the frame that begins \"On every page\", runs 100 points off the right", Only(doc, frame));
        section.Header.Blocks.Clear();
        section.Footer.Blocks.Add(frame);
        Assert.StartsWith("A text frame in the footer on page 1, ", Only(doc, frame));
        section.Footer.Blocks.Clear();
        section.AddTable().AddRow("").Cells[0].Blocks.Add(frame);
        Assert.StartsWith("A text frame in a table cell on page 2, ", Only(doc, frame));
        section.Blocks.RemoveAt(section.Blocks.Count - 1);
        // The frame around it has nothing of its own that is off the paper.
        var around = Frame(section, 100, 100, 200);
        around.AddParagraph("Around");
        around.Content.Blocks.Add(frame);
        Assert.StartsWith("A text frame in another text frame on page 2, ", Only(doc, frame));
    }

    [Fact]
    public static void BoxesKeptBlocksAndHeadersOfOnePageCountToo()
    {
        var (doc, section) = New();
        section.AddParagraph("One");
        var frame = Frame(section.AddKeepTogether(), 500, 100, 200);
        var side = frame.Content.AddSideBySide();
        side.AddBox(20);
        var box = side.AddBox();
        box.Padding = 64;
        // The box is from 532 to 700: the words are on the paper without it.
        var words = box.AddParagraph("ab");
        Assert.Contains("the frame that begins \"ab\", runs ", Only(doc, frame));
        (frame.Left, frame.Top) = (100, 740);
        Assert.Contains("the bottom edge of the paper", Only(doc, frame));
        (frame.Left, frame.Top) = (500, 100);
        box.Padding = 0;
        Assert.Empty(Warnings(doc));
        // The space behind the last letter is not seen.
        words.TextStyle.LetterSpacing = 30;
        words.Alignment = TextAlignment.Right;
        frame.Width = Width - 500 + 25;
        Only(doc, frame);
        words.Alignment = TextAlignment.Left;
        words.Inlines.Clear();
        words.AddText("a");
        frame.Width = 200;
        frame.Left = Width - 32 - 15;
        Assert.Empty(Warnings(doc));
        section.Blocks.RemoveAt(1);
        // A frame in a box has a place of its own.
        frame.Content.Blocks.Clear();
        frame.AddParagraph("In a box");
        frame.Left = 580;
        section.AddSideBySide().AddBox().Blocks.Add(frame);
        Assert.StartsWith("A text frame in a box on page 1, ", Only(doc, frame));
        // Only the last page has the footer, and it is told there.
        section.Blocks.RemoveAt(1);
        section.AddPageBreak();
        section.AddParagraph("Two");
        section.LastPageFooter.Blocks.Add(frame);
        Assert.StartsWith("A text frame in the footer on page 2, ", Only(doc, frame));
        (doc.Title, doc.Language, doc.PdfUA) = ("Letter", "en-GB", PdfUALevel.UA1);
        Assert.StartsWith("A text frame in the footer on page 2, ", Only(doc, frame));
    }

    [Fact]
    public static void WhatIsMeantToRunOverTheEdgeGivesNone()
    {
        var (doc, section) = New();
        // A band, a bar and a box, with their words on the paper.
        var band = Frame(section, -10, -10, Width + 20);
        (band.Background, band.Border, band.Padding) = (PdfColor.LightGray, PdfPen.Black(), 40);
        band.AddParagraph("Example Joiners");
        var bar = Frame(section, Width - 20, 100, 60);
        (bar.Background, bar.Height) = (PdfColor.Red, 500);
        var line = Frame(section, -50, 300, Width + 100);
        line.Content.AddHorizontalLine();
        var tab = Frame(section, Width - 60, 620, 120);
        tab.Border = PdfPen.Black();
        tab.AddParagraph("Tab");
        // A table of colors, and one whose column on the right is empty.
        var colors = Frame(section, -5, 400, Width + 10).AddTable();
        colors.AddRow("", "").Cells[0].Background = PdfColor.Red;
        Frame(section, 300, 500, 400).AddTable().AddRow("In it", "");
        // Large letters have white at their sides, and stand at the edge with it.
        Frame(section, -5, 640, 300).AddParagraph("H").TextStyle.FontSize = 72;
        Assert.Empty(Warnings(doc));
    }

    [Fact]
    public static void APictureCountsWhereItsLossIsNotMeant()
    {
        var (doc, section) = New();
        var frame = Frame(section, 500, 100, 200);
        var picture = frame.AddImage(Logo, 200);
        Assert.Empty(Warnings(doc));
        picture.AltText = "The logo";
        Assert.StartsWith("A text frame in the text of a section on page 1 runs 100 points off the right edge", Only(doc, frame));
        // A strip for the cut.
        frame.Left = Width - 200 + 17;
        Assert.Empty(Warnings(doc));
        frame.Left = Width - 200 + 19;
        Only(doc, frame);
        // Across the whole page, as a cover or a band at the top.
        (frame.Left, frame.Top, frame.Width, picture.Width) = (-100, -40, Width + 200, Width + 200);
        Assert.Empty(Warnings(doc));
        // Nobody sees it at all.
        (frame.Left, picture.AltText) = (Width, null);
        Only(doc, frame);
    }

    [Fact]
    public static void CodesCountWithoutTheLightSpaceAroundThem()
    {
        var (doc, section) = New();
        var frame = Frame(section, Width - 95, 100, 100);
        var code = frame.AddQrCode("https://example.org/a/long/address/of/a/page", 100);
        double white = 100.0 * 4 / (code.Code.Size + 8);
        True(white > 5, "the light space");
        Assert.Empty(Warnings(doc));
        frame.Left = Width - 100 + white + 1.5;
        Only(doc, frame);
        frame.Content.Blocks.Clear();
        var matrix = frame.AddDataMatrix("AB", 100);
        white = 100.0 / (matrix.Code.Columns + 2);
        True(white > 5, "the light space of a Data Matrix");
        frame.Left = Width - 95;
        Assert.Empty(Warnings(doc));
        frame.Left = Width - 100 + white + 1.5;
        Only(doc, frame);
        frame.Content.Blocks.Clear();
        frame.Width = 200;
        frame.AddBarcode("DN-2027-00410", width: 200);
        frame.Left = Width - 200 + 5;
        Assert.Empty(Warnings(doc));
        frame.Left = Width - 200 + 30;
        Only(doc, frame);
    }

    [Fact]
    public static void ASuperscriptIsMeasuredAsItIsDrawn()
    {
        var (doc, section) = New();
        var frame = Frame(section, 100, 0, 200);
        frame.AddParagraph("E = mc").AddText("2", new TextStyle { Superscript = true });
        Assert.Empty(Warnings(doc));
        frame.Top = -9;
        Only(doc, frame);
    }

    [Fact]
    public static void WhatAnotherWarningSaysIsNotSaidAgain()
    {
        var (doc, section) = New();
        // Too low, and its content runs off the page.
        var low = Frame(section, 100, 780, 200);
        low.Height = 10;
        for (int i = 0; i < 5; i++) low.AddParagraph("Line");
        Equal(LayoutWarningKind.TextFrameTooSmall, Assert.Single(doc.Rendered()).Kind);
        // The right edge is another matter.
        low.Left = 590;
        Assert.Equal([LayoutWarningKind.TextFrameTooSmall, LayoutWarningKind.ContentClipped], doc.Rendered().Select(warning => warning.Kind));
        Assert.DoesNotContain("bottom", doc.Warnings[1].Message);
        // A column without room, whose content runs off the page.
        section.Blocks.Clear();
        var table = Frame(section, 400, 100, 200).AddTable();
        table.AddColumn(200);
        table.AddColumn();
        table.AddRow("One", "Words");
        Equal(LayoutWarningKind.ColumnWithoutRoom, Assert.Single(doc.Rendered()).Kind);
        // A field beneath the paper.
        section.Blocks.Clear();
        Frame(section, 100, 795, 200).Content.Add(new TextField("name"));
        Equal(1, doc.Rendered().Count);
        // What a row cuts off is not off the paper by that.
        section.Blocks.Clear();
        var row = Frame(section, 100, 760, 200).AddTable().AddRow("One\nTwo\nThree\nFour\nFive\nSix");
        row.Height = 30;
        Assert.Same(row, Assert.Single(doc.Rendered()).Source);
    }

    private static IReadOnlyList<LayoutWarning> Rendered(this Document doc)
    {
        TestOutput.Record(doc.Render().ToArray());
        return doc.Warnings;
    }
}

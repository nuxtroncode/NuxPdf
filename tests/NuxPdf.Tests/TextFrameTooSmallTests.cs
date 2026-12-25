using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Content that is taller than its text frame runs past the bottom edge of the frame, and off the paper if there is
/// much of it. A warning says so, with the height that is enough (NUXPDF-128).
/// </summary>
public static class TextFrameTooSmallTests
{
    private const LayoutWarningKind Kind = LayoutWarningKind.TextFrameTooSmall;

    /// <summary>A frame with lines of exactly 10 points and no space around them.</summary>
    private static TextFrame Frame(BlockContainer into, double? height, int lines, double padding = 0)
    {
        var frame = into.AddTextFrame(0, 0, 200);
        frame.Height = height;
        frame.Padding = padding;
        frame.Border = PdfPen.Black();
        for (int i = 1; i <= lines; i++)
        {
            var line = frame.AddParagraph($"Line {i} of the frame");
            line.LineHeight = 10;
            line.SpaceAfter = 0;
        }
        return frame;
    }

    private static IReadOnlyList<LayoutWarning> Warnings(Action<Section> fill)
    {
        var doc = new Document();
        fill(doc.AddSection());
        TestOutput.Record(doc.Render().ToArray());
        return doc.Warnings;
    }

    private static string Only(Action<Section> fill)
    {
        var warning = Assert.Single(Warnings(fill));
        Assert.Equal(Kind, warning.Kind);
        return warning.Message;
    }

    [Fact]
    public static void AFrameThatIsTooLowIsNamedWithItsPageItsWordsAndBothHeights()
    {
        TextFrame? frame = null;
        var warning = Assert.Single(Warnings(s => { s.AddParagraph("first"); s.AddPageBreak(); s.AddParagraph("second"); frame = Frame(s, 40, 6, padding: 5); }));
        Assert.Equal(Kind, warning.Kind);
        Assert.Equal(2, warning.PageNumber);
        Assert.Same(frame, warning.Source);
        Assert.Equal("A text frame in the text of a section on page 2, the frame that begins \"Line 1 of the frame\", has a height of 40 points and its content needs 70, "
            + "so the content runs past the bottom edge of the frame: it is not cut off and not carried on to another page. "
            + "Set TextFrame.Height to 70 or more, or to null for a frame as tall as its content.", warning.Message);
        // The height it names is enough.
        Assert.Empty(Warnings(s => Frame(s, 70, 6, padding: 5)));
    }

    [Theory]
    [InlineData(30.0, 3, 0.0, false)]           // to the point
    [InlineData(29.995, 3, 0.0, false)]         // less than rounding
    [InlineData(29.98, 3, 0.0, true)]           // by a hair
    [InlineData(5.0, 3, 0.0, true)]
    [InlineData(0.0, 1, 0.0, true)]
    [InlineData(100.0, 3, 0.0, false)]
    [InlineData(null, 3, 0.0, false)]           // as tall as its content
    [InlineData(null, 3, 8.0, false)]
    [InlineData(20.0, 0, 0.0, false)]           // nothing in it
    [InlineData(35.0, 3, 5.0, false)]           // reaches to the edge: takes the padding beneath, and shows inside the frame
    [InlineData(34.98, 3, 5.0, true)]           // the padding above counts
    public static void OnlyContentPastTheEdgeWarns(double? height, int lines, double padding, bool warns) =>
        Equal(warns ? 1 : 0, Warnings(s => Frame(s, height, lines, padding)).Count, "warnings:");

    [Fact]
    public static void TheHeightItNamesIsEnoughWhereItIsNotRound()
    {
        Document Made(double height)
        {
            var doc = new Document { FontSize = 7.3 };
            var frame = doc.AddSection().AddTextFrame(0, 0, 90);
            frame.Height = height;
            frame.Padding = 1.7;
            frame.AddParagraph(string.Join(' ', Enumerable.Repeat("words", 30)));
            doc.Render();
            return doc;
        }
        string message = Assert.Single(Made(20).Warnings).Message;
        string named = message.Split("its content needs ")[1].Split(", so")[0];
        double enough = double.Parse(named, System.Globalization.CultureInfo.InvariantCulture);
        True(enough > 20 && Made(enough).Warnings.Count == 0, $"{named} is enough");
        True(Made(enough - 1.7 - 0.03).Warnings.Count == 1, "less than that and the padding is not");
    }

    [Fact]
    public static void WhatShowsNothingAtTheEndDoesNotCount()
    {
        Assert.Empty(Warnings(s =>
        {
            var frame = Frame(s, 30, 3);
            frame.Content.Blocks.OfType<Paragraph>().Last().SpaceAfter = 50;
            frame.Content.Add(new Spacer(100));
            frame.AddParagraph("");
            frame.AddParagraph("  ");
        }));
        // Space with something after it does.
        Assert.Contains("needs 60", Only(s => { var f = Frame(s, 30, 3); f.Content.Add(new Spacer(20)); var p = f.AddParagraph("last"); p.LineHeight = 10; p.SpaceAfter = 0; }));
    }

    [Fact]
    public static void ATableAPictureAndAMarkerCountAsTextDoes()
    {
        Assert.Contains("the frame that begins \"cell\",", Only(s => { var f = Frame(s, 10, 0); f.AddTable().AddRow("cell").Height = 40; }));
        var image = PdfImage.FromFile(Asset("logo.png"));
        string message = Only(s => Frame(s, 10, 0).AddImage(image, 60));
        Assert.StartsWith("A text frame in the text of a section on page 1 has a height of 10 points", message);
        Only(s => Frame(s, 10, 1).AddParagraph("").ListMarker = "*");
    }

    [Fact]
    public static void ContentThatRunsOffThePaperIsSaidToDoSo()
    {
        string message = Only(s => Frame(s, 40, 80));
        Assert.Contains("needs 800, so the content runs past the bottom edge of the frame and off the page:", message);
        Assert.EndsWith("Shorten the content or place the frame higher; what is in the text of a section, and not in a frame, goes on to the next page.", message);
    }

    [Fact]
    public static void InAHeaderAndAFooterItIsGivenOnceForAllPages()
    {
        foreach (bool header in new[] { true, false })
        {
            var warnings = Warnings(s =>
            {
                Frame(header ? s.Header : s.Footer, 20, 3);
                // A page count makes the layout run again.
                s.AddParagraph("Pages: ").AddPageCount();
                for (int i = 0; i < 4; i++) { s.AddPageBreak(); s.AddParagraph("more"); }
            });
            var warning = Assert.Single(warnings);
            Assert.Equal((Kind, 1), (warning.Kind, warning.PageNumber));
            Assert.StartsWith($"A text frame in the {(header ? "header" : "footer")} on page 1, the frame that begins \"Line 1 of the frame\", has", warning.Message);
        }
    }

    [Fact]
    public static void EachFrameHasItsOwnWhereverItIs()
    {
        var warnings = Warnings(s =>
        {
            Frame(s, 20, 3);
            Frame(s, 20, 3);
            // In a frame that is large enough itself, in a cell, and in a cell that is cut off.
            Frame(Frame(s, 100, 1).Content, 20, 3);
            Frame(s.AddTable().AddRow().AddCell("cell"), 20, 3);
            var row = s.AddTable().AddRow();
            row.Height = 12;
            Frame(row.AddCell("cut\noff\nhere"), 20, 3);
        });
        Assert.Equal(["the text of a section", "the text of a section", "another text frame", "a table cell", "a table cell"],
            warnings.Where(w => w.Kind == Kind).Select(w => w.Message.Split("A text frame in ")[1].Split(" on page")[0]));
        Equal(1, warnings.Count(w => w.Kind == LayoutWarningKind.ContentClipped), "the row that is cut off:");
        Equal(6, warnings.Count, "and no other:");
    }

    /// <summary>Lines drawn over one another by negative space make such a frame lower than what it shows: it has no height that could be set right.</summary>
    [Fact]
    public static void AFrameWithoutAHeightNeverWarns() =>
        Assert.Empty(Warnings(s => { var f = Frame(s, null, 3); f.Content.Add(new Spacer(-20)); var p = f.AddParagraph("over"); p.LineHeight = 10; p.SpaceAfter = 0; }));

    /// <summary>A frame inside takes no room: the one around it is not too small for it.</summary>
    [Fact]
    public static void AFrameInsideDoesNotMakeTheOneAroundItTooSmall() =>
        Assert.Empty(Warnings(s => { var outer = Frame(s, 10, 1); Frame(outer.Content, null, 30); }));

    /// <summary>The warning changes nothing of what is drawn: the content is all there, where it was.</summary>
    [Fact]
    public static void WhatIsDrawnStaysAsItWas()
    {
        var doc = new Document();
        Frame(doc.AddSection(), 20, 4);
        var page = PageContent.OfAll(doc.Render().ToArray())[0];
        Assert.Equal(["Line 1 of the frame", "Line 2 of the frame", "Line 3 of the frame", "Line 4 of the frame"], page.Texts.Select(t => t.Value));
        Near(30, page.Texts[3].Y - page.Texts[0].Y, "from the first line to the last:");
    }
}

using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-241. Round corners and gradients of boxes and text frames: what is drawn, what is cut off at a corner and what never is, and what is refused.</summary>
public static class RoundCornerTests
{
    private static readonly PdfColor Blue = PdfColor.FromRgb(0, 0, 200), Yellow = PdfColor.FromRgb(250, 230, 0);

    /// <summary>A page with 200 points of width and of height inside margins of 20.</summary>
    private static Section Page(Document doc, double height = 200)
    {
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(240, height + 40), Margins = new Margins(20) };
        return section;
    }

    /// <summary>A box as wide as the page, with its top left corner 20 points from both edges of the paper.</summary>
    private static Box AddBox(Document doc, double radius, double height = 200)
    {
        var side = Page(doc, height).AddSideBySide();
        side.SpaceBefore = 0;
        var box = side.AddBox();
        box.CornerRadius = radius;
        return box;
    }

    /// <summary>A table with rows of exactly 20 points and without space around it.</summary>
    private static Table AddTable(BlockContainer into, int rows, PdfPen? border)
    {
        var table = into.AddTable();
        (table.SpaceBefore, table.SpaceAfter, table.Border) = (0, 0, border);
        for (int i = 0; i < rows; i++) table.AddRow("", "").Height = 20;
        return table;
    }

    private static List<PageContent> Pages(Document doc) => PdfDocument.Open(TestOutput.Record(doc.Render().ToArray())).Pages.Select(PageContent.WithoutCircles).ToList();

    private static string Rounded(PdfRect area) => FormattableString.Invariant($"{area.X:0.##} {area.Y:0.##} {area.Width:0.##} {area.Height:0.##}");

    /// <summary>The first page as another program draws it, asked by points from its top left corner.</summary>
    private static Func<double, double, (byte R, byte G, byte B)> Drawn(Document doc)
    {
        byte[] file = TestOutput.Record(doc.Render().ToArray());
        var page = IndependentReader.Render(file, 1, 288);
        return (x, y) => page.Pixel((int)(x * 4), (int)(y * 4));
    }

    private static readonly (byte, byte, byte) White = (255, 255, 255);

    // ---- the shape ------------------------------------------------------------------------

    [Theory]
    [InlineData(6, 6)]
    [InlineData(10, 10)]
    [InlineData(500, 10)]       // more than half the height is half of it
    [InlineData(int.MaxValue, 10)]
    public static void ABoxHasRoundCorners(double radius, double drawn)
    {
        var doc = new Document();
        var box = AddBox(doc, radius);
        box.Background = Blue;
        AddTable(box, 1, null);
        var shape = Assert.Single(Pages(doc)[0].Shapes);
        Equal("20 20 200 20", Rounded(shape.Area), "the box");
        Equal((20 + drawn, 20.0), (Math.Round(shape.Points[0].X, 3), Math.Round(shape.Points[0].Y, 3)), "where the upper side begins");
        Assert.Contains(shape.Points, point => Math.Abs(point.X - 220) < 0.001 && Math.Abs(point.Y - 20 - drawn) < 0.001);
    }

    [Fact]
    public static void ATextFrameHasRoundCornersAndAGradient()
    {
        var doc = new Document();
        var frame = Page(doc).AddTextFrame(10, 30, 100);
        (frame.Height, frame.Padding, frame.CornerRadius, frame.Background) = (40, 10, 8, Blue);
        frame.AddParagraph("in");
        Equal("30 50 100 40", Rounded(Assert.Single(Pages(doc)[0].Shapes).Area), "the frame");
        frame.BackgroundEnd = Yellow;
        var page = Pages(doc)[0];
        Assert.Empty(page.Shapes);
        var gradient = Assert.Single(page.Gradients);
        Equal(("30 50 100 40", Blue, Yellow, true), (Rounded(gradient.Area), gradient.From, gradient.To, gradient.Round), "the gradient");
        frame.CornerRadius = 0;
        True(!Assert.Single(Pages(doc)[0].Gradients).Round, "square corners");
    }

    [Fact]
    public static void WithoutTheSettingsNothingChanges()
    {
        byte[] With(Action<Box, TextFrame> set)
        {
            var doc = new Document();
            var box = AddBox(doc, 0);
            (box.Background, box.Border) = (Blue, PdfPen.Black());
            AddTable(box, 2, PdfPen.Black());
            var frame = doc.Sections[0].AddTextFrame(0, 100, 50);
            (frame.Background, frame.Border) = (Blue, PdfPen.Black());
            frame.AddParagraph("x");
            set(box, frame);
            var pdf = doc.Render();
            pdf.Reproducible = true;
            return pdf.ToArray();
        }
        byte[] without = With((_, _) => { });
        Assert.Equal(without, With((box, frame) => (box.CornerRadius, frame.CornerRadius, box.BackgroundEnd, frame.BackgroundEnd) = (0, 0, null, null)));
        // The same color at both ends is one color.
        Assert.Equal(without, With((box, frame) => (box.BackgroundEnd, frame.BackgroundEnd) = (Blue, Blue)));
        Assert.NotEqual(without, With((box, _) => box.CornerRadius = 5));
        Assert.NotEqual(without, With((_, frame) => frame.CornerRadius = 5));
    }

    /// <summary>A width that would be written as 0 is no factor for a gradient, and a box without a height shows nothing. Neither may damage the file.</summary>
    [Fact]
    public static void BoxesWithoutWidthOrHeightAreHarmless()
    {
        var doc = new Document();
        var side = Page(doc).AddSideBySide();
        foreach (double? width in new double?[] { 0, 0.00001, 0.002, null })
        {
            var box = side.AddBox(width);
            (box.CornerRadius, box.Background, box.BackgroundEnd, box.Border) = (9, Blue, Yellow, PdfPen.Black());
        }
        foreach (double size in new[] { 0, 0.00001, 30 })
        {
            var frame = doc.Sections[0].AddTextFrame(0, 50, size);
            (frame.Height, frame.CornerRadius, frame.Background, frame.BackgroundEnd) = (30 - size, 9, Blue, Yellow);
        }
        var file = TestOutput.Record(doc.Render().ToArray());
        Assert.DoesNotMatch(@"(?m)(^|\s)0 0 0 1 \S+ 0 cm", ContentOf(PdfDocument.Open(file).Pages[0]));
        side.AddBox().AddSpacer(1);
        doc.Render();
    }

    // ---- what is at a corner ----------------------------------------------------------------

    /// <summary>A radius of 40 leaves 11.7 points between the corner and the curve, measured along each side.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void PicturesAndTheColorsAndLinesOfTablesAndParagraphsAreCutOffAtACorner(bool inFrame)
    {
        foreach (string what in new[] { "picture", "background", "lines", "box", "borders", "quotation", "rule" })
        {
            var doc = new Document();
            BlockContainer into;
            if (inFrame)
            {
                var frame = Page(doc).AddTextFrame(0, 0, 200);
                (frame.CornerRadius, frame.Padding) = (40, 0);
                into = frame.Content;
            }
            else into = AddBox(doc, 40);
            if (what == "picture") into.AddImage(PdfImage.FromFile(Asset("photo.jpg")), 200, "Colors").SpaceBefore = 0;
            else if (what == "background") foreach (var row in AddTable(into, 5, null).Rows) row.Background = Blue;
            else if (what == "lines") AddTable(into, 5, new PdfPen(Blue, 6));
            else if (what is "borders" or "quotation")
            {
                var text = into.AddParagraph("\n\n\n\n");
                (text.LineHeight, text.SpaceAfter) = (20, 0);
                text.Borders = what == "borders" ? Borders.All(new PdfPen(Blue, 18)) : new Borders { Left = new PdfPen(Blue, 18) };
            }
            else if (what == "rule") 
            {
                var rule = into.AddHorizontalLine();
                (rule.Pen, rule.SpaceBefore, rule.SpaceAfter) = (new PdfPen(Blue, 18), 0, 0);
                AddTable(into, 4, null);
            }
            else
            {
                var inner = into.AddSideBySide();
                (inner.SpaceBefore, inner.SpaceAfter) = (0, 0);
                (inner.AddBox().Background, inner.Boxes[0].BackgroundEnd) = (Blue, Yellow);
                AddTable(inner.Boxes[0], 5, null);
            }
            var at = Drawn(doc);
            var box = doc.GetLayout().Boxes[0].Bounds;
            foreach (double off in new[] { 1, 5, 10 })
            {
                Equal(White, at(20 + off, 20 + off), $"{what}: the left corner, {off} points in;");
                Equal(White, at(220 - off, 20 + off), $"{what}: the right corner, {off} points in;");
                if (what != "picture") Equal(White, at(20 + off, box.Y + box.Height - off), $"{what}: the lower corner, {off} points in;");
            }
            Assert.NotEqual(White, what == "lines" ? at(120, 21) : at(34, 34));
            // Along a side a line has its whole width: half of it is outside the box.
            if (what == "lines") Equal(((byte)0, (byte)0, (byte)200), at(100, 18), "the upper half of the line at the top;");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TextIsNeverCutOff(bool inFrame)
    {
        var doc = new Document();
        BlockContainer into;
        if (inFrame)
        {
            var frame = Page(doc).AddTextFrame(0, 0, 200);
            (frame.CornerRadius, frame.Padding) = (90, 0);
            into = frame.Content;
        }
        else into = AddBox(doc, 90);
        into.AddParagraph("first");
        AddTable(into, 2, PdfPen.Black()).AddRow("in a table").Background = Yellow;
        into.AddSideBySide().AddBox().AddParagraph("in a box");
        into.AddParagraph("last");
        var page = Pages(doc)[0];
        Equal("first in a table in a box last", page.AllText, "the text");
        True(page.Texts.TrueForAll(text => !text.Round && text.Clip is null), "text that is cut off");
        True(page.Fills.TrueForAll(fill => fill.Round) && page.Fills.Count > 0, "the background of the row is cut off");
    }

    /// <summary>Where the padding keeps the content clear of the curve nothing is cut off: from 0.293 of the radius on.</summary>
    [Fact]
    public static void WithEnoughPaddingNothingIsCutOff()
    {
        foreach (var (padding, cut) in new[] { (0.0, true), (11.6, true), (11.8, false), (40, false) })
        {
            var doc = new Document();
            var box = AddBox(doc, 40);
            box.Padding = padding;
            box.AddImage(PdfImage.FromFile(Asset("logo.png")), 60, "Logo");
            box.AddSpacer(100);
            box.AddParagraph("end");
            Equal(cut, Assert.Single(Pages(doc)[0].Pictures).Round, $"cut off with a padding of {padding}:");
        }
    }

    /// <summary>A frame has its own place on the page, wherever it was added: the corners of the box, or of the frame, that holds it are not around it.</summary>
    [Fact]
    public static void ATextFrameInARoundBoxIsNotCutOff()
    {
        var doc = new Document();
        var box = AddBox(doc, 40);
        AddTable(box, 3, null).Rows[0].Background = Blue;
        var outer = box.AddTextFrame(0, 100, 80);
        (outer.CornerRadius, outer.Padding) = (30, 0);
        outer.Content.AddSpacer(50);
        var inner = outer.Content.AddTextFrame(120, 100, 60);
        inner.Content.AddImage(PdfImage.FromFile(Asset("logo.png")), 60, "Logo");
        var page = Pages(doc)[0];
        True(!Assert.Single(page.Pictures).Round, "the picture is whole");
        True(page.Fills.TrueForAll(fill => fill.Round), "the table of the box is cut off");
        outer.Content.AddImage(PdfImage.FromFile(Asset("logo.png")), 60, "Logo");
        Equal(1, Pages(doc)[0].Pictures.Count(picture => picture.Round), "the picture of the round frame alone");
    }

    /// <summary>Content that runs past the bottom edge of a frame is not cut off, as the warning says, with round corners neither.</summary>
    [Theory]
    [InlineData(15)]
    [InlineData(100)]     // counts as 20, half the height of the frame, and not of what is in it
    public static void WhatRunsPastAFrameIsShown(double radius)
    {
        var doc = new Document();
        var frame = Page(doc).AddTextFrame(0, 0, 100);
        (frame.CornerRadius, frame.Padding, frame.Height) = (radius, 0, 40);
        foreach (var row in AddTable(frame.Content, 5, null).Rows) row.Background = Blue;
        var at = Drawn(doc);
        Assert.Contains(doc.Warnings, warning => warning.Kind == LayoutWarningKind.TextFrameTooSmall);
        Equal(White, at(21, 21), "the upper corner;");
        Equal(((byte)0, (byte)0, (byte)200), at(28, 28), "inside the curve;");
        foreach (double y in new[] { 45, 59, 61, 100, 119 }) Equal(((byte)0, (byte)0, (byte)200), at(21, y), $"at the left, {y} points down;");
    }

    /// <summary>The line of a box or a frame keeps its whole width at its corners and sides: a picture or a color does not cover half of it.</summary>
    [Fact]
    public static void TheBorderIsNotCoveredByWhatIsInTheCorner()
    {
        foreach (bool inFrame in new[] { false, true })
        {
            var doc = new Document();
            BlockContainer into;
            if (inFrame)
            {
                var frame = Page(doc).AddTextFrame(0, 0, 200);
                (frame.CornerRadius, frame.Border, frame.Padding) = (40, new PdfPen(PdfColor.FromRgb(255, 0, 0), 4), 0);
                into = frame.Content;
            }
            else
            {
                var box = AddBox(doc, 40);
                box.Border = new PdfPen(PdfColor.FromRgb(255, 0, 0), 4);
                into = box;
            }
            foreach (var row in AddTable(into, 5, null).Rows) row.Background = Blue;
            var at = Drawn(doc);
            // The middle of the curve, and the middle of the upper side, each a point inside.
            foreach (var (x, y) in new[] { (32, 32), (120, 21) }) Equal(((byte)255, (byte)0, (byte)0), at(x, y), $"{(inFrame ? "frame" : "box")} at {x} {y};");
        }
    }

    /// <summary>A thick line around a frame without padding does not hide the text, with round corners as with square ones.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    public static void TextIsAboveTheBorderOfAFrame(double radius)
    {
        var doc = new Document();
        var frame = Page(doc).AddTextFrame(0, 0, 200);
        (frame.CornerRadius, frame.Border, frame.Padding) = (radius, new PdfPen(Yellow, 14), 0);
        frame.AddParagraph("MMMMMM").TextStyle = new TextStyle { Color = Blue, Bold = true };
        AddTable(frame.Content, 5, null).Rows[0].Background = Blue;
        var at = Drawn(doc);
        // The first line of text is in the 7 points that the line around the frame reaches inwards, and beneath.
        int blue = 0;
        for (double x = 20; x < 80; x += 0.25)
            for (double y = 20.5; y < 26.5; y += 0.25)
                if (at(x, y) == (0, 0, 200)) blue++;
        True(blue > 100, $"{blue} dots of the text over the line");
    }

    /// <summary>A round box in a round box: what is in the inner one is cut off at the corners of both.</summary>
    [Fact]
    public static void ContentIsCutOffAtTheCornersOfEveryBoxAroundIt()
    {
        var doc = new Document();
        var side = AddBox(doc, 40).AddSideBySide();
        (side.SpaceBefore, side.SpaceAfter, side.Gap) = (0, 0, 0);
        var (left, right) = (side.AddBox(), side.AddBox());
        foreach (var box in new[] { left, right })
        {
            box.CornerRadius = 8;
            foreach (var row in AddTable(box, 5, null).Rows) row.Background = Blue;
        }
        var at = Drawn(doc);
        Equal(White, at(27, 27), "the corner of the outer box, inside the curve of the inner one;");
        Equal(White, at(119, 21), "the corner of the inner box alone;");
        Equal(((byte)0, (byte)0, (byte)200), at(100, 60), "the middle of the inner box;");
    }

    // ---- page breaks ------------------------------------------------------------------------

    [Fact]
    public static void EachPartOfADividedBoxIsAWholeRoundBox()
    {
        var doc = new Document();
        var box = AddBox(doc, 12, height: 60);
        (box.Background, box.BackgroundEnd, box.Border, box.Padding) = (Blue, Yellow, PdfPen.Black(), 10);
        for (int i = 1; i <= 10; i++)
        {
            var line = box.AddParagraph("a" + i);
            (line.LineHeight, line.SpaceAfter) = (10, 0);
        }
        var pdf = PdfDocument.Open(TestOutput.Record(doc.Render().ToArray()));
        var pages = pdf.Pages.Select(PageContent.WithoutCircles).ToList();
        Equal("a1 a2 a3 a4 / a5 a6 a7 a8 / a9 a10", string.Join(" / ", pages.Select(page => page.AllText)), "the pages");
        Equal("20 20 200 60 / 20 20 200 60 / 20 20 200 40", string.Join(" / ", pages.Select(page => Rounded(Assert.Single(page.Gradients).Area))), "the boxes");
        True(pages.TrueForAll(page => page.Gradients[0].Round), "round corners");
        // Four curves cut off the gradient and four are the border.
        foreach (var page in pdf.Pages) Equal(8, Regex.Count(ContentOf(page), @" c\s"), "curves");
    }

    /// <summary>
    /// Any content, with round corners and gradients and without: all text, pictures and warnings are the same and at the same place, and no text is cut off.
    /// </summary>
    [Fact]
    public static void RandomDocumentsHaveTheSameContentAsWithSquareCorners()
    {
        var logo = PdfImage.FromFile(Asset("logo.png"));
        int cut = 0, gradients = 0;
        for (int number = 0, cases = LongRun.Cases(300); number < cases; number++)
        {
            var (square, pages) = (Make(number, round: false), Make(number, round: true));
            Equal(square.Shown, pages.Shown, $"document {number};");
            foreach (var page in pages.Pages)
            {
                True(page.Texts.TrueForAll(text => !text.Round), $"document {number}: text that is cut off");
                cut += page.Pictures.Count(picture => picture.Round) + page.Fills.Count(fill => fill.Round);
                gradients += page.Gradients.Count;
            }
        }
        True(cut > LongRun.Cases(300) / 3 && gradients > LongRun.Cases(300) / 3, $"{cut} cut off, {gradients} gradients");

        (string Shown, List<PageContent> Pages) Make(int seed, bool round)
        {
            var r = new Random(seed);
            var shape = new Random(seed);
            var doc = new Document { Tagged = seed % 2 == 0 };
            var section = Page(doc, 60 + r.Next(300));
            for (int i = 1 + r.Next(3); i > 0; i--) Boxes(section, 0);
            var pages = Pages(doc);
            return (string.Join('\n', pages.Select(page => string.Join(' ', page.Texts.Select(text => $"{text.Value} {text.X:0.##} {text.Y:0.##}")) + ";" + string.Join(' ', page.Pictures.Select(picture => Rounded(picture.Area)))))
                + string.Join('\n', doc.Warnings) + doc.GetLayout() + (doc.Tagged ? TagTree.Of(doc.Render().ToArray()) : "") + doc.ToRtf(), pages);

            void Boxes(BlockContainer into, int depth)
            {
                var side = into.AddSideBySide();
                for (int k = 1 + r.Next(3); k > 0; k--)
                {
                    var box = side.AddBox();
                    (box.Padding, box.Background, box.Border) = (r.Next(3) * 4, r.Next(2) == 0 ? Blue : null, r.Next(2) == 0 ? PdfPen.Black() : null);
                    var (radius, end) = (shape.Next(50), shape.Next(2) == 0);
                    if (round) (box.CornerRadius, box.BackgroundEnd) = (radius, end && box.Background != null ? Yellow : null);
                    Fill(box, depth + 1);
                }
            }

            void Fill(BlockContainer into, int depth)
            {
                for (int k = r.Next(5); k > 0; k--)
                    switch (r.Next(depth < 3 ? 6 : 3))
                    {
                        case 0: into.AddParagraph(string.Join(' ', Enumerable.Range(0, r.Next(30)).Select(i => "w" + i))); break;
                        case 1: into.AddImage(logo, 10 + r.Next(100), "Logo"); break;
                        case 2: into.AddHeading("H" + k); break;
                        case 3:
                            var table = into.AddTable();
                            for (int row = r.Next(8); row > 0; row--)
                            {
                                var added = table.AddRow("t" + row, "");
                                if (r.Next(2) == 0) added.Background = Yellow;
                                if (r.Next(6) == 0) added.Height = 8;
                                if (r.Next(4) == 0) Fill(added[1], depth + 1);
                            }
                            break;
                        case 4: Boxes(into, depth); break;
                        case 5:
                            var frame = into.AddTextFrame(r.Next(100), r.Next(100), 30 + r.Next(100));
                            (frame.Padding, frame.Background) = (r.Next(8), Blue);
                            if (r.Next(2) == 0) frame.Height = 5 + r.Next(60);
                            var (radius, end) = (shape.Next(50), shape.Next(2) == 0);
                            if (round) (frame.CornerRadius, frame.BackgroundEnd) = (radius, end ? Yellow : null);
                            Fill(frame.Content, depth + 1);
                            break;
                    }
            }
        }
    }

    // ---- the gradient in the file --------------------------------------------------------------

    private static int Shadings(PdfDocument pdf) =>
        pdf.Pages.SelectMany(page => page.Dictionary.GetDict("Resources")?.GetDict("Shading")?.Entries.Values.Select(value => value.Resolve()) ?? []).Distinct(ReferenceEqualityComparer.Instance).Count();

    private static Document WithGradients(int boxes)
    {
        var doc = new Document { Title = "Gradients" };
        var section = Page(doc);
        for (int i = 0; i < boxes; i++)
        {
            var box = section.AddSideBySide().AddBox();
            (box.Background, box.BackgroundEnd, box.CornerRadius) = (i % 10 == 9 ? Yellow : Blue, i % 10 == 9 ? Blue : Yellow, 5);
            box.AddParagraph("box " + i);
        }
        return doc;
    }

    [Fact]
    public static void BoxesWithTheSameColorsShareOneGradient()
    {
        var pdf = PdfDocument.Open(TestOutput.Record(WithGradients(40).Render().ToArray()));
        True(pdf.Pages.Count > 3, "several pages");
        Equal(2, Shadings(pdf), "gradients in the file");
        Equal(40, pdf.Pages.Sum(page => PageContent.WithoutCircles(page).Gradients.Count), "boxes");
    }

    [Fact]
    public static void GradientsThatDifferAtOneEndAreNotShared()
    {
        var doc = new Document();
        var side = Page(doc).AddSideBySide();
        foreach (var (from, to) in new[] { (Blue, Yellow), (Blue, PdfColor.White), (PdfColor.White, Yellow) })
        {
            var box = side.AddBox();
            (box.Background, box.BackgroundEnd) = (from, to);
            box.AddParagraph("x");
        }
        Equal(new[] { (Blue, Yellow), (Blue, PdfColor.White), (PdfColor.White, Yellow) }.Aggregate("", (all, one) => all + one), Pages(doc)[0].Gradients.Aggregate("", (all, one) => all + (one.From, one.To)), "colors");
    }

    /// <summary>The colors go on past both edges, or a viewer can leave a thin light line where an edge is between two dots.</summary>
    [Fact]
    public static void AGradientGoesOnPastItsEnds()
    {
        var page = PdfDocument.Open(WithGradients(1).Render().ToArray()).Pages[0];
        var gradient = (PdfDictionary)Assert.Single(page.Dictionary.GetDict("Resources")!.GetDict("Shading")!.Entries.Values).Resolve();
        Equal("True True", string.Join(' ', gradient.GetArray("Extend")!.Items.Select(end => ((PdfBool)end).Value)), "past the ends");
    }

    [Fact]
    public static void GradientsStayInMergedProtectedAndPlacedPages()
    {
        byte[] file = WithGradients(3).Render().ToArray();
        var merged = PdfDocument.Merge(PdfDocument.Open(file), PdfDocument.Open(file), WithGradients(10).Render());
        Equal(16, PdfDocument.Open(TestOutput.Record(merged.ToArray())).Pages.Sum(page => PageContent.WithoutCircles(page).Gradients.Count), "boxes after merging");

        var locked = WithGradients(3).Render();
        locked.Security.Encrypt("open", "owner");
        Equal(3, PageContent.WithoutCircles(PdfDocument.Open(locked.ToArray(), "open").Pages[0]).Gradients.Count, "boxes of a protected file");

        var target = new PdfDocument();
        target.AddPage().Graphics.DrawPage(PdfDocument.Open(file).Pages[0], 0, 0, 240);
        var form = (PdfStream)Assert.Single(PdfDocument.Open(TestOutput.Record(target.ToArray())).Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values).Resolve();
        var gradient = (PdfDictionary)Assert.Single(form.Dictionary.GetDict("Resources")!.GetDict("Shading")!.Entries.Values).Resolve();
        Equal(2, gradient.GetInt("ShadingType"), "the gradient of a page that is drawn on another");
    }

    /// <summary>Pages can share their list of resources. A gradient that one of them gets does not make another a new page, which would be in the file twice.</summary>
    [Fact]
    public static void AGradientOnOnePageLeavesAnotherAsItWas()
    {
        var source = new PdfDocument();
        var (first, second) = (source.AddPage(), source.AddPage());
        first.Graphics.DrawRectangle(null, Blue, 0, 0, 10, 10);
        second.Dictionary["Resources"] = first.Dictionary["Resources"] = new PdfRef(new PdfDictionary());
        var target = new PdfDocument();
        target.AddPage().Graphics.DrawPage(first, 0, 0, 600);
        second.Graphics.DrawBox(null, Blue, Yellow, 0, 0, 50, 50, 5);
        target.AddPage().Graphics.DrawPage(first, 0, 0, 600);
        var forms = target.Pages.SelectMany(page => page.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(value => value.Resolve())).ToList();
        Equal(2, forms.Count, "pages that show it");
        True(ReferenceEquals(forms[0], forms[1]), "it is there once");
    }

    // ---- standards, RTF, threads ----------------------------------------------------------------

    /// <summary>Nothing in it is transparent and nothing is read aloud, so the file can be saved as PDF/A and PDF/UA. CI has veraPDF check a sample with both.</summary>
    [Fact]
    public static void TheShapeIsDecoration()
    {
        foreach (var level in new[] { PdfALevel.A2u, PdfALevel.A3u })
        {
            var doc = WithGradients(3);
            (doc.PdfA, doc.PdfUA, doc.Language) = (level, PdfUALevel.UA1, "en-GB");
            doc.Sections[0].AddTextFrame(0, 150, 50).CornerRadius = 9;
            var pdf = PdfDocument.Open(TestOutput.Record(doc.Render().ToArray()));
            True(PageContent.WithoutCircles(pdf.Pages[0]).Gradients.TrueForAll(gradient => gradient.Artifact != null), "gradients are decoration");
            Assert.DoesNotContain("ExtGState", pdf.Pages[0].Dictionary.GetDict("Resources")!.Entries.Keys);
        }
    }

    [Fact]
    public static void RtfHasTheColorAtTheLeft()
    {
        string With(double radius, PdfColor? end)
        {
            var doc = new Document();
            var box = AddBox(doc, radius);
            (box.Background, box.BackgroundEnd) = (Blue, end);
            box.AddParagraph("x");
            return doc.ToRtf();
        }
        Assert.Contains("\\clcbpat", With(0, null));
        Equal(With(0, null), With(9, Yellow), "RTF");
    }

    [Fact]
    public static void OneDocumentIsRenderedOnManyThreads()
    {
        var doc = WithGradients(20);
        AddTable(doc.Sections[0].AddSideBySide().AddBox(), 3, PdfPen.Black()).Rows[0].Background = Blue;
        var files = new byte[16][];
        Parallel.For(0, files.Length, i =>
        {
            var pdf = doc.Render();
            pdf.Reproducible = true;
            files[i] = pdf.ToArray();
        });
        foreach (byte[] file in files) Assert.Equal(files[0], file);
    }

    // ---- what is refused ---------------------------------------------------------------------

    [Fact]
    public static void AGradientWithoutAStartIsRefused()
    {
        const string box = "A box has a BackgroundEnd and no Background. Set Background to the color at the left edge.";
        const string frame = "A text frame has a BackgroundEnd and no Background. Set Background to the color at the left edge.";
        var places = new (string Message, Action<Section> Add)[]
        {
            (box, section => section.AddSideBySide().AddBox().BackgroundEnd = Blue),
            (box, section => section.Header.AddSideBySide().AddBox().BackgroundEnd = Blue),
            (box, section => section.AddTable().AddRow("")[0].AddSideBySide().AddBox().BackgroundEnd = Blue),
            (frame, section => section.AddTextFrame(0, 0, 50).BackgroundEnd = Blue),
            (frame, section => section.AddSideBySide().AddBox().AddTextFrame(0, 0, 50).BackgroundEnd = Blue),
        };
        foreach (var (message, add) in places)
        {
            var doc = new Document();
            add(Page(doc));
            Equal(message, Assert.Throws<InvalidOperationException>(doc.Render).Message, "PDF");
            Equal(message, Assert.Throws<InvalidOperationException>(() => doc.ToRtf()).Message, "RTF");
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public static void ARadiusThatIsNoSizeIsRefused(double radius)
    {
        var doc = new Document();
        var (box, frame) = (AddBox(doc, 3), doc.Sections[0].AddTextFrame(0, 0, 50));
        frame.CornerRadius = 4;
        Assert.StartsWith("The radius of the corners of a box is ", Assert.Throws<ArgumentOutOfRangeException>(() => box.CornerRadius = radius).Message);
        Assert.StartsWith("The radius of the corners of a text frame is ", Assert.Throws<ArgumentOutOfRangeException>(() => frame.CornerRadius = radius).Message);
        Equal((3.0, 4.0), (box.CornerRadius, frame.CornerRadius), "unchanged");
    }
}

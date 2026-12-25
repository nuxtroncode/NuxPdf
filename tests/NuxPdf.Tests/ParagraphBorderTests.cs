using System.Globalization;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// The border lines and the padding of a paragraph. The tests read the lines and the places of the text from the
/// page content. A position there is in points from the top-left corner of the page, y pointing down, as it is
/// in the layout. The documents are in Helvetica, whose text is written to the page as readable characters.
/// </summary>
public static class ParagraphBorderTests
{
    // Letter paper with margins of one inch: the body is 468 points wide and 648 high.
    private const double Left = 72, Right = 540, Top = 72, Bottom = 720;

    private static readonly PdfFont Body = new(PdfFontFace.Helvetica, 11);
    private static readonly double LineHeight = Body.LineHeight;
    /// <summary>How far the baseline of a line of body text is below the top of the line.</summary>
    private static readonly double Baseline = (Body.LineHeight - (Body.Ascent + Body.Descent)) / 2 + Body.Ascent;
    private static readonly ResolvedStyle Plain = new(PdfFontFamily.Helvetica, 11, PdfColor.Black, false, false, false);

    private static readonly PdfPen Red = new(PdfColor.Red, 1), Green = new(PdfColor.Green, 2), Blue = new(PdfColor.Blue, 3), Gray = new(PdfColor.Gray, 4);

    private static Document NewDocument(bool tagged = false) => new() { Font = PdfFontFamily.Helvetica, Tagged = tagged };

    /// <summary>A straight line that was stroked, from (X1, Y1) to (X2, Y2).</summary>
    private readonly record struct Line(PdfColor Color, double Width, double X1, double Y1, double X2, double Y2);
    /// <summary>A rectangle that was stroked. X, Y, W and H are those of the middle of its line.</summary>
    private readonly record struct Box(PdfColor Color, double Width, double X, double Y, double W, double H);
    /// <summary>A run of text and where its baseline starts.</summary>
    private readonly record struct Run(string Text, double X, double Y);

    private const string Number = @"(-?[\d.]+)";
    private const string Pen = Number + " " + Number + " " + Number + " RG " + Number + @" w \[[^\]]*\] 0 d ";

    private static double N(Group g) => double.Parse(g.Value, CultureInfo.InvariantCulture);

    private static List<Line> Lines(string content) =>
        Regex.Matches(content, Pen + Number + " " + Number + " m " + Number + " " + Number + " l S")
            .Select(m => new Line(new PdfColor(N(m.Groups[1]), N(m.Groups[2]), N(m.Groups[3])), N(m.Groups[4]), N(m.Groups[5]), N(m.Groups[6]), N(m.Groups[7]), N(m.Groups[8]))).ToList();

    private static List<Box> Boxes(string content) =>
        Regex.Matches(content, Pen + Number + " " + Number + " " + Number + " " + Number + " re S")
            .Select(m => new Box(new PdfColor(N(m.Groups[1]), N(m.Groups[2]), N(m.Groups[3])), N(m.Groups[4]), N(m.Groups[5]), N(m.Groups[6]), N(m.Groups[7]), N(m.Groups[8]))).ToList();

    private static List<Run> Runs(string content) =>
        Regex.Matches(content, "1 0 0 -1 " + Number + " " + Number + @" Tm \(((?:[^()\\]|\\.)*)\)\s*Tj")
            .Select(m => new Run(m.Groups[3].Value, N(m.Groups[1]), N(m.Groups[2]))).ToList();

    private static Run RunOf(string content, string text) => Runs(content).Single(run => run.Text == text);

    private static List<string> Pages(Document doc) => RoundTrip(doc.Render()).Pages.Select(ContentOf).ToList();

    private static string OnePage(Document doc)
    {
        var pages = Pages(doc);
        Equal(1, pages.Count, "pages");
        return pages[0];
    }

    private static void Same(Line expected, Line actual, string what)
    {
        Equal(expected.Color, actual.Color, what + ": colour");
        Near(expected.Width, actual.Width, what + ": width");
        Near(expected.X1, actual.X1, what + ": x1"); Near(expected.Y1, actual.Y1, what + ": y1");
        Near(expected.X2, actual.X2, what + ": x2"); Near(expected.Y2, actual.Y2, what + ": y2");
    }

    private static void Same(Box expected, Box actual, string what)
    {
        Equal(expected.Color, actual.Color, what + ": colour");
        Near(expected.Width, actual.Width, what + ": width");
        Near(expected.X, actual.X, what + ": x"); Near(expected.Y, actual.Y, what + ": y");
        Near(expected.W, actual.W, what + ": width of the box"); Near(expected.H, actual.H, what + ": height of the box");
    }

    private static void At(double x, double y, Run run)
    {
        Near(x, run.X, $"x of \"{run.Text}\"");
        Near(y, run.Y, $"baseline of \"{run.Text}\"");
    }

    private static string Numbered(int lines, int from = 0) => string.Join("\n", Enumerable.Range(from, lines).Select(i => "Line" + i + "x"));

    private static List<int> NumbersOf(string content) =>
        Runs(content).Select(run => Regex.Match(run.Text, @"^Line(\d+)x$")).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).ToList();

    // ---- each side, and all four --------------------------------------------------------------------------

    [Theory]
    [InlineData("Top")]
    [InlineData("Bottom")]
    [InlineData("Left")]
    [InlineData("Right")]
    public static void OneSideAloneIsOneLineAndTakesRoomOnThatSideOnly(string side)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        var p = s.AddParagraph("Bordered");
        p.Borders = side switch
        {
            "Top" => new Borders { Top = Green },
            "Bottom" => new Borders { Bottom = Green },
            "Left" => new Borders { Left = Green },
            _ => new Borders { Right = Green },
        };
        p.Padding = 5;
        p.SpaceAfter = 9;
        s.AddParagraph("After");
        string content = OnePage(doc);

        // The pen is 2 wide and the padding 5: the side with the line takes 7, the others nothing.
        double left = side == "Left" ? 7 : 0, top = side == "Top" ? 7 : 0, bottom = side == "Bottom" ? 7 : 0;
        double boxBottom = Top + top + LineHeight + bottom;
        var expected = side switch
        {
            "Top" => new Line(PdfColor.Green, 2, Left, Top + 1, Right, Top + 1),
            "Bottom" => new Line(PdfColor.Green, 2, Left, boxBottom - 1, Right, boxBottom - 1),
            "Left" => new Line(PdfColor.Green, 2, Left + 1, Top, Left + 1, boxBottom),
            _ => new Line(PdfColor.Green, 2, Right - 1, Top, Right - 1, boxBottom),
        };
        Equal(1, Lines(content).Count, "lines drawn");
        Equal(0, Boxes(content).Count, "rectangles drawn");
        Same(expected, Lines(content)[0], side);
        At(Left + left, Top + top + Baseline, RunOf(content, "Bordered"));
        At(Left, boxBottom + 9 + Baseline, RunOf(content, "After"));
    }

    [Fact]
    public static void FourSidesWithOnePenAreOneRectangleInsideTheBox()
    {
        var doc = NewDocument();
        var p = doc.AddSection().AddParagraph("Boxed");
        p.Borders = Borders.All(Red);
        p.Padding = 4;
        string content = OnePage(doc);

        Equal(0, Lines(content).Count, "single lines drawn");
        Equal(1, Boxes(content).Count, "rectangles drawn");
        // The pen is 1 wide. The middle of its line is half a point inside the box, which is 468 wide.
        Same(new Box(PdfColor.Red, 1, Left + 0.5, Top + 0.5, 468 - 1, 2 * (1 + 4) + LineHeight - 1), Boxes(content)[0], "box");
        At(Left + 1 + 4, Top + 1 + 4 + Baseline, RunOf(content, "Boxed"));

        // Pens that are alike make a rectangle too, whether or not they are the same object.
        p.Borders = new Borders { Left = new PdfPen(PdfColor.Red, 1), Top = new PdfPen(PdfColor.Red, 1), Right = new PdfPen(PdfColor.Red, 1), Bottom = new PdfPen(PdfColor.Red, 1) };
        Equal(content, OnePage(doc), "four pens that are alike");
    }

    [Fact]
    public static void FourSidesEachHaveTheirOwnPen()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        var p = s.AddParagraph("Boxed");
        p.Borders = new Borders { Top = Red, Right = Green, Bottom = Blue, Left = Gray };
        p.Padding = 6;
        p.SpaceAfter = 0;
        s.AddParagraph("After");
        string content = OnePage(doc);

        // Widths: top 1, right 2, bottom 3, left 4. Each line lies inside the box, against its edge.
        double boxBottom = Top + (1 + 6) + LineHeight + (3 + 6);
        var lines = Lines(content);
        Equal(4, lines.Count, "lines drawn");
        Equal(0, Boxes(content).Count, "rectangles drawn");
        Same(new Line(PdfColor.Red, 1, Left, Top + 0.5, Right, Top + 0.5), lines.Single(l => l.Color == PdfColor.Red), "top");
        Same(new Line(PdfColor.Blue, 3, Left, boxBottom - 1.5, Right, boxBottom - 1.5), lines.Single(l => l.Color == PdfColor.Blue), "bottom");
        Same(new Line(PdfColor.Gray, 4, Left + 2, Top, Left + 2, boxBottom), lines.Single(l => l.Color == PdfColor.Gray), "left");
        Same(new Line(PdfColor.Green, 2, Right - 1, Top, Right - 1, boxBottom), lines.Single(l => l.Color == PdfColor.Green), "right");
        At(Left + 4 + 6, Top + 1 + 6 + Baseline, RunOf(content, "Boxed"));
        At(Left, boxBottom + Baseline, RunOf(content, "After"));
    }

    [Fact]
    public static void ADashedPenStaysDashed()
    {
        var doc = NewDocument();
        doc.AddSection().AddParagraph("Dashed").Borders = new Borders { Bottom = new PdfPen(PdfColor.Black, 1) { DashPattern = [3, 2] } };
        Assert.Contains("[3 2] 0 d", OnePage(doc));
    }

    // ---- padding and the room the lines take --------------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(3.5)]
    [InlineData(12)]
    public static void PaddingMovesTheTextByItsAmountOnEverySideThatHasALine(double padding)
    {
        Document Build(bool bordered)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            var first = s.AddParagraph("At the left");
            var second = s.AddParagraph("At the right");
            second.Alignment = TextAlignment.Right;
            s.AddParagraph("After");
            if (bordered)
                foreach (var p in new[] { first, second }) { p.Borders = Borders.All(new PdfPen(PdfColor.Black, 1.5)); p.Padding = padding; }
            return doc;
        }
        string plain = OnePage(Build(false)), boxed = OnePage(Build(true));
        // Each side takes the width of its pen and the padding.
        double room = 1.5 + padding;
        At(RunOf(plain, "At the left").X + room, RunOf(plain, "At the left").Y + room, RunOf(boxed, "At the left"));
        // The second paragraph is beneath the bottom of the first box and the top of its own, and ends before its right side.
        At(RunOf(plain, "At the right").X - room, RunOf(plain, "At the right").Y + 3 * room, RunOf(boxed, "At the right"));
        At(RunOf(plain, "After").X, RunOf(plain, "After").Y + 4 * room, RunOf(boxed, "After"));
        // Measured from the page as well, not only against the plain document.
        At(Left + room, Top + room + Baseline, RunOf(boxed, "At the left"));
        Near(Right - room, RunOf(boxed, "At the right").X + Body.MeasureWidth("At the right"), "where the right-aligned text ends");
        var boxes = Boxes(boxed);
        Equal(2, boxes.Count, "rectangles drawn");
        Near(2 * room + LineHeight - 1.5, boxes[0].H, "the height of the box");
        // The space after the first paragraph, 6 points, is outside both boxes.
        Near(boxes[0].Y + boxes[0].H + 1.5 + 6, boxes[1].Y, "the top of the second box");
    }

    [Fact]
    public static void PaddingDoesNothingWithoutALine()
    {
        Document Build(Action<Paragraph> change)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            change(s.AddParagraph("Some text that is long enough to be wrapped onto a second line when the lines are narrow. " + new string('x', 60)));
            s.AddParagraph("After");
            return doc;
        }
        string plain = OnePage(Build(_ => { }));
        Equal(plain, OnePage(Build(p => p.Padding = 20)), "padding and no borders");
        Equal(plain, OnePage(Build(p => { p.Padding = 20; p.Borders = Borders.None; })), "padding and borders without a pen");

        // A line above only: the text moves down, not sideways, and the lines of text are as long as before.
        string above = OnePage(Build(p => { p.Padding = 20; p.Borders = new Borders { Top = Red }; }));
        Equal(string.Join("|", Runs(plain).Select(run => run.Text)), string.Join("|", Runs(above).Select(run => run.Text)), "the same line ends");
        foreach (var (before, after) in Runs(plain).Zip(Runs(above))) At(before.X, before.Y + 21, after);

        // A negative padding counts as none.
        Equal(OnePage(Build(p => p.Borders = Borders.All(Red))), OnePage(Build(p => { p.Borders = Borders.All(Red); p.Padding = -8; })), "negative padding");
    }

    [Fact]
    public static void TheTextAreaIsNarrowerByTheRoomOfTheSideLines()
    {
        string text = string.Join(" ", Enumerable.Range(0, 60).Select(i => "word" + i));
        var bordered = new Paragraph(text) { Borders = new Borders { Left = Gray, Right = Green }, Padding = 5, LeftIndent = 10, RightIndent = 20 };
        var box = Assert.IsType<BorderedParagraphFragment>(Assert.Single(LayoutEngine.LayoutParagraph(bordered, 200, new LayoutContext(), Plain)));
        // The box runs from the left indent to the right indent. Left takes 4 + 5 and right 2 + 5.
        Near(10, box.BoxX, "left edge of the box");
        Near(200 - 10 - 20, box.BoxWidth, "width of the box");
        True(box.Lines.Count > 5, "the text is wrapped");
        foreach (var line in box.Lines)
        {
            Near(10 + 9, line.Pieces[0].X, "where a line starts");
            True(line.Pieces.Where(piece => !piece.IsSpace).Max(piece => piece.X + piece.Width) <= 200 - 20 - 7 + 0.01, "a line ends before the padding of the right side");
        }
        // The lines end where they do in a paragraph without borders that is as wide as the text area.
        var plain = LayoutEngine.LayoutParagraph(new Paragraph(text), 200 - 10 - 20 - 9 - 7, new LayoutContext(), Plain).Cast<LineFragment>();
        Equal(string.Join("|", plain.Select(TextOf)), string.Join("|", box.Lines.Select(TextOf)), "line ends");
        // Top and bottom have no line, so the box is as high as its lines.
        Near(box.Lines.Sum(line => line.Height), box.Height - box.TrailingSpace, "height of the box");

        static string TextOf(LineFragment line) => string.Concat(line.Pieces.Select(piece => piece.Text)).Trim();
    }

    [Fact]
    public static void SpaceBeforeAndAfterStayOutsideTheBox()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph("Before").SpaceAfter = 0;
        var p = s.AddParagraph("Boxed");
        p.Borders = Borders.All(Green);
        p.Padding = 3;
        p.SpaceBefore = 20;
        p.SpaceAfter = 30;
        s.AddParagraph("After");
        string content = OnePage(doc);

        double boxTop = Top + LineHeight + 20, boxBottom = boxTop + 2 * (2 + 3) + LineHeight;
        Same(new Box(PdfColor.Green, 2, Left + 1, boxTop + 1, 468 - 2, boxBottom - boxTop - 2), Assert.Single(Boxes(content)), "box");
        At(Left + 5, boxTop + 5 + Baseline, RunOf(content, "Boxed"));
        At(Left, boxBottom + 30 + Baseline, RunOf(content, "After"));
    }

    [Fact]
    public static void AHangingFirstLineIsInsideTheBoxAndAListMarkerIsNot()
    {
        var hanging = new Paragraph("A first line that hangs out to the left of the lines that follow it, of which there are some.")
        { LeftIndent = 40, FirstLineIndent = -25, Borders = Borders.All(Red), Padding = 2 };
        var box = Assert.IsType<BorderedParagraphFragment>(Assert.Single(LayoutEngine.LayoutParagraph(hanging, 200, new LayoutContext(), Plain)));
        Near(15, box.BoxX, "the box starts where the first line does");
        Near(200 - 15, box.BoxWidth, "width of the box");
        Near(15 + 3, box.Lines[0].Pieces[0].X, "first line");
        Near(40 + 3, box.Lines[1].Pieces[0].X, "second line");

        var item = new Paragraph("An item") { ListMarker = "1.", LeftIndent = 18, Borders = Borders.All(Red), Padding = 2 };
        box = Assert.IsType<BorderedParagraphFragment>(Assert.Single(LayoutEngine.LayoutParagraph(item, 200, new LayoutContext(), Plain)));
        var marker = box.Lines[0].Marker!;
        Near(18, box.BoxX, "the box starts at the left indent");
        True(marker.X + marker.Width <= 18, "the marker is left of the box");
        Near(18 + 3, box.Lines[0].Pieces[0].X, "the text of the item");
    }

    [Fact]
    public static void AFirstLineThatHangsLeftOfTheTextAreaTakesTheBoxOutWithIt()
    {
        var doc = NewDocument();
        var p = doc.AddSection().AddParagraph("first\nsecond");
        p.FirstLineIndent = -18;
        p.Borders = Borders.All(Red);
        p.Padding = 2;
        string content = OnePage(doc);

        // No left indent, so the first line starts 18 points left of the margin and the box starts there too.
        double boxLeft = Left - 18;
        Same(new Box(PdfColor.Red, 1, boxLeft + 0.5, Top + 0.5, Right - boxLeft - 1, 2 * LineHeight + 6 - 1), Assert.Single(Boxes(content)), "the box");
        At(boxLeft + 3, Top + 3 + Baseline, RunOf(content, "first"));
        At(Left + 3, Top + 3 + LineHeight + Baseline, RunOf(content, "second"));
    }

    // ---- a paragraph that continues on the next page ----------------------------------------------------

    [Fact]
    public static void APartOnEachPageHasTheSideLinesAndOnlyTheEndsHaveTopAndBottom()
    {
        var doc = NewDocument();
        var p = doc.AddSection().AddParagraph(Numbered(130));
        p.Borders = new Borders { Top = Red, Right = Green, Bottom = Blue, Left = Gray };
        p.Padding = 4;
        var pages = Pages(doc);
        Equal(3, pages.Count, "pages");

        // What fits in the 648 points of a page: on the first, beneath the top line (1) and its padding.
        int first = (int)((648 - 5) / LineHeight), middle = (int)(648 / LineHeight), last = 130 - first - middle;
        True(first > 10 && last > 2, "the paragraph has a part of some lines on each page");
        Equal(string.Join(",", Enumerable.Range(0, 130)), string.Join(",", pages.SelectMany(NumbersOf)), "every line once, in order");
        Equal($"{first},{middle},{last}", string.Join(",", pages.Select(page => NumbersOf(page).Count)), "lines on each page");

        // First page: the top line, and the side lines down to the bottom of the last line of text. No bottom line.
        double end = Top + 5 + first * LineHeight;
        var lines = Lines(pages[0]);
        Equal(3, lines.Count, "lines on page 1");
        Same(new Line(PdfColor.Red, 1, Left, Top + 0.5, Right, Top + 0.5), lines.Single(l => l.Color == PdfColor.Red), "top");
        Same(new Line(PdfColor.Gray, 4, Left + 2, Top, Left + 2, end), lines.Single(l => l.Color == PdfColor.Gray), "left on page 1");
        Same(new Line(PdfColor.Green, 2, Right - 1, Top, Right - 1, end), lines.Single(l => l.Color == PdfColor.Green), "right on page 1");
        True(end <= Bottom + 0.01, "the side lines end above the bottom margin");
        At(Left + 8, Top + 5 + Baseline, RunOf(pages[0], "Line0x"));

        // Middle page: the side lines only, from the top of the body. The text starts there too: no top line, no padding.
        end = Top + middle * LineHeight;
        lines = Lines(pages[1]);
        Equal(2, lines.Count, "lines on page 2");
        Same(new Line(PdfColor.Gray, 4, Left + 2, Top, Left + 2, end), lines.Single(l => l.Color == PdfColor.Gray), "left on page 2");
        Same(new Line(PdfColor.Green, 2, Right - 1, Top, Right - 1, end), lines.Single(l => l.Color == PdfColor.Green), "right on page 2");
        At(Left + 8, Top + Baseline, RunOf(pages[1], $"Line{first}x"));

        // Last page: the side lines, and the bottom line (3) beneath the last line of text and its padding.
        end = Top + last * LineHeight + 7;
        lines = Lines(pages[2]);
        Equal(3, lines.Count, "lines on page 3");
        Same(new Line(PdfColor.Blue, 3, Left, end - 1.5, Right, end - 1.5), lines.Single(l => l.Color == PdfColor.Blue), "bottom");
        Same(new Line(PdfColor.Gray, 4, Left + 2, Top, Left + 2, end), lines.Single(l => l.Color == PdfColor.Gray), "left on page 3");
        Same(new Line(PdfColor.Green, 2, Right - 1, Top, Right - 1, end), lines.Single(l => l.Color == PdfColor.Green), "right on page 3");
        At(Left + 8, Top + Baseline, RunOf(pages[2], $"Line{first + middle}x"));
        foreach (string page in pages) Equal(0, Boxes(page).Count, "rectangles drawn");
    }

    [Fact]
    public static void ABoxInOnePenIsOpenWhereThePageEnds()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph("Intro");
        var p = s.AddParagraph(Numbered(70));
        p.Borders = Borders.All(Red);
        p.Padding = 2;
        s.AddParagraph("After");
        var pages = Pages(doc);
        Equal(2, pages.Count, "pages");
        Equal(string.Join(",", Enumerable.Range(0, 70)), string.Join(",", pages.SelectMany(NumbersOf)), "every line once, in order");

        // The paragraph starts beneath "Intro" and its 6 points of space.
        double boxTop = Top + LineHeight + 6;
        int first = NumbersOf(pages[0]).Count;
        Equal((int)((Bottom - boxTop - 3) / LineHeight), first, "lines on page 1");
        double end = boxTop + 3 + first * LineHeight;
        Equal(0, Boxes(pages[0]).Count + Boxes(pages[1]).Count, "a part of the paragraph is not a closed rectangle");
        var lines = Lines(pages[0]);
        Equal(3, lines.Count, "lines on page 1");
        Same(new Line(PdfColor.Red, 1, Left, boxTop + 0.5, Right, boxTop + 0.5), lines[0], "top");
        Same(new Line(PdfColor.Red, 1, Left + 0.5, boxTop, Left + 0.5, end), lines[1], "left on page 1");
        Same(new Line(PdfColor.Red, 1, Right - 0.5, boxTop, Right - 0.5, end), lines[2], "right on page 1");

        end = Top + (70 - first) * LineHeight + 3;
        lines = Lines(pages[1]);
        Equal(3, lines.Count, "lines on page 2");
        Same(new Line(PdfColor.Red, 1, Left, end - 0.5, Right, end - 0.5), lines[0], "bottom");
        Same(new Line(PdfColor.Red, 1, Left + 0.5, Top, Left + 0.5, end), lines[1], "left on page 2");
        Same(new Line(PdfColor.Red, 1, Right - 0.5, Top, Right - 0.5, end), lines[2], "right on page 2");
        At(Left, end + 6 + Baseline, RunOf(pages[1], "After"));
    }

    [Fact]
    public static void ALineAboveAndBelowOnlyLeavesNothingToDrawOnAMiddlePage()
    {
        var doc = NewDocument(tagged: true);
        var p = doc.AddSection().AddParagraph(Numbered(130));
        p.Borders = Borders.Horizontal(Red);
        var pages = Pages(doc);
        Equal(3, pages.Count, "pages");
        Equal("1,0,1", string.Join(",", pages.Select(page => Lines(page).Count)), "lines on each page");
        True(!pages[1].Contains("/Artifact"), "a part without a line has no empty artifact");
    }

    [Fact]
    public static void APageBreakBeforeTheParagraphPutsItsTopLineAtTheTopOfThePage()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph("Intro");
        var p = s.AddParagraph("Boxed");
        p.PageBreakBefore = true;
        p.SpaceBefore = 30;
        p.Borders = Borders.All(Red);
        p.Padding = 2;
        var pages = Pages(doc);
        Equal(2, pages.Count, "pages");
        Equal("Intro", string.Join(" ", Runs(pages[0]).Select(run => run.Text)), "the first page");
        Equal(0, Boxes(pages[0]).Count + Lines(pages[0]).Count, "border lines on the first page");

        // The space before the paragraph is dropped at the top of a page, as it is without borders.
        Same(new Box(PdfColor.Red, 1, Left + 0.5, Top + 0.5, 468 - 1, LineHeight + 6 - 1), Assert.Single(Boxes(pages[1])), "the box");
        At(Left + 3, Top + 3 + Baseline, RunOf(pages[1], "Boxed"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void TwoLinesStayTogetherAtEitherEndAsInAParagraphWithoutBorders(bool widowControl)
    {
        // The top line (1) and its padding (4) take 5 points. Room is left on the first page for them and for
        // one line of text and a half; then for three lines and a half.
        foreach (double linesOfRoom in new[] { 1.5, 3.5 })
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            s.AddSpacer(648 - 5 - linesOfRoom * LineHeight);
            var p = s.AddParagraph("one\ntwo\nthree\nfour");
            p.Borders = Borders.All(Red);
            p.Padding = 4;
            p.WidowControl = widowControl;
            var pages = Pages(doc);
            Equal(2, pages.Count, "pages");
            string onFirst = string.Join(" ", Runs(pages[0]).Select(run => run.Text)), onSecond = string.Join(" ", Runs(pages[1]).Select(run => run.Text));
            string expected = (linesOfRoom, widowControl) switch
            {
                (1.5, true) => "|one two three four",       // "one" would be alone: the paragraph starts on the next page
                (1.5, false) => "one|two three four",
                (_, true) => "one two|three four",          // "four" would be alone: "three" goes with it
                _ => "one two three|four",
            };
            Equal(expected, onFirst + "|" + onSecond, $"room for {linesOfRoom} lines");
            // A paragraph that moved whole is a closed rectangle; one that was divided is open on both pages.
            Equal(onFirst.Length == 0 ? "0 0,0 1" : "3 0,3 0", $"{Lines(pages[0]).Count} {Boxes(pages[0]).Count},{Lines(pages[1]).Count} {Boxes(pages[1]).Count}", "lines and rectangles on each page");
        }
    }

    [Fact]
    public static void KeepWithNextHoldsForAParagraphWithBordersAndForTheOneBeforeIt()
    {
        // A boxed paragraph that keeps with the next one moves to the next page with it.
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddSpacer(648 - 40);
        var boxed = s.AddParagraph("Boxed");
        boxed.Borders = Borders.All(Red);
        boxed.Padding = 2;
        boxed.KeepWithNext = true;
        s.AddParagraph("first\nsecond\nthird");
        var pages = Pages(doc);
        Equal(2, pages.Count, "pages");
        True(Runs(pages[0]).Count == 0 && Boxes(pages[0]).Count == 0, "the box alone would fit on the first page, but stays with what follows");
        Equal("Boxed first second third", string.Join(" ", Runs(pages[1]).Select(run => run.Text)));

        // A heading keeps with the start of a boxed paragraph: its top line and two lines of text.
        var heading = new PdfFont(PdfFontFace.HelveticaBold, 15);
        foreach (double linesOfRoom in new[] { 1.5, 2.5 })
        {
            doc = NewDocument();
            s = doc.AddSection();
            // Room for the heading (12 points above it and 6 beneath), the top line, its padding and some lines of text.
            s.AddSpacer(648 - 12 - heading.LineHeight - 6 - 3 - linesOfRoom * LineHeight);
            s.AddHeading("Heading", 2);
            boxed = s.AddParagraph(Numbered(5));
            boxed.Borders = Borders.All(Red);
            boxed.Padding = 2;
            pages = Pages(doc);
            Equal(2, pages.Count, "pages");
            if (linesOfRoom < 2)
            {
                Equal(0, Runs(pages[0]).Count, "the heading goes to the next page with the paragraph");
                Equal(1, Boxes(pages[1]).Count, "the paragraph is whole on the second page");
            }
            else
            {
                Equal("Heading Line0x Line1x", string.Join(" ", Runs(pages[0]).Select(run => run.Text)), "the heading stays, with two lines of the paragraph");
                Equal("3 3", $"{Lines(pages[0]).Count} {Lines(pages[1]).Count}", "lines on each page");
            }
        }
    }

    /// <summary>A paragraph of numbered lines that keeps with the next block, "Next"; five lines above it if asked for.</summary>
    private static Document KeepsWithNext(int lines, bool borders, bool widowControl = true, bool intro = true)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        if (intro) s.AddParagraph("Intro\nIntro\nIntro\nIntro\nIntro");
        var p = s.AddParagraph(Numbered(lines));
        p.KeepWithNext = true;
        p.WidowControl = widowControl;
        if (borders)
        {
            p.Borders = Borders.All(Red);
            p.Padding = 2;
        }
        s.AddParagraph("Next");
        return doc;
    }

    private static string LinesOnEachPage(IEnumerable<string> pages) => string.Join(",", pages.Select(page => NumbersOf(page).Count));

    [Theory]
    [InlineData(80)]
    [InlineData(130)]
    public static void AParagraphTooLongToKeepWholeStartsWhereItIsAndEndsOnThePageOfTheNextBlock(int count)
    {
        var pages = Pages(KeepsWithNext(count, borders: true));
        Equal(Pages(KeepsWithNext(count, borders: false)).Count, pages.Count, "pages, as many as without borders");
        Equal(string.Join(",", Enumerable.Range(0, count)), string.Join(",", pages.SelectMany(NumbersOf)), "every line once, in order");

        // It starts beneath the five lines and their 6 points of space, and fills each page before it goes on.
        // The top line and the bottom line take 3 points each with their padding.
        double boxTop = Top + 5 * LineHeight + 6;
        int first = (int)((Bottom - boxTop - 3) / LineHeight), whole = (int)(648 / LineHeight);
        var expected = new List<int> { first };
        for (int left = count - first; left > 0; left -= whole) expected.Add(Math.Min(left, whole));
        Equal(count == 80 ? 2 : 3, expected.Count, "pages the paragraph is on");
        Equal(string.Join(",", expected), LinesOnEachPage(pages), "lines on each page");
        Same(new Line(PdfColor.Red, 1, Left, boxTop + 0.5, Right, boxTop + 0.5), Lines(pages[0])[0], "the top line, on the first page");

        // Its last part and the block it keeps with fit on one page, and are there together.
        double end = Top + expected[^1] * LineHeight + 3;
        Same(new Line(PdfColor.Red, 1, Left, end - 0.5, Right, end - 0.5), Lines(pages[^1])[0], "the bottom line, on the last page");
        At(Left, end + 6 + Baseline, RunOf(pages[^1], "Next"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AParagraphThatFitsOnAPageMovesThereWholeToStayWithTheNextBlock(bool keepWithNext)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        // Room is left for the top line, its padding and ten lines and a half of the twenty.
        s.AddSpacer(648 - 3 - 10.5 * LineHeight);
        var p = s.AddParagraph(Numbered(20));
        p.Borders = Borders.All(Red);
        p.Padding = 2;
        p.KeepWithNext = keepWithNext;
        s.AddParagraph("Next");
        var pages = Pages(doc);
        Equal(2, pages.Count, "pages");
        if (!keepWithNext)
        {
            // The control: without keeping, the paragraph is divided where the page ends.
            Equal("10,10", LinesOnEachPage(pages), "lines on each page");
            return;
        }
        Equal("0,20", LinesOnEachPage(pages), "lines on each page");
        Equal(0, Lines(pages[0]).Count + Boxes(pages[0]).Count, "border lines on the first page");
        Same(new Box(PdfColor.Red, 1, Left + 0.5, Top + 0.5, 468 - 1, 20 * LineHeight + 6 - 1), Assert.Single(Boxes(pages[1])), "the box, whole");
        At(Left, Top + 20 * LineHeight + 6 + 6 + Baseline, RunOf(pages[1], "Next"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void WhereTheNextBlockCannotStartBeneathTheEndTheLastLinesGoOverToIt(bool widowControl)
    {
        // What fits on a page beneath a top line, and above a bottom line: either takes 3 points.
        int fit = (int)((648 - 3) / LineHeight);
        // Twice that, from the top of a page. The second half fits on the second page with its bottom line,
        // and leaves no room there for "Next". Two lines go over with widow control and one without.
        int over = widowControl ? 2 : 1;
        var pages = Pages(KeepsWithNext(2 * fit, borders: true, widowControl, intro: false));
        Equal($"{fit},{fit - over},{over}", LinesOnEachPage(pages), "lines on each page");
        Equal("3,2,3", string.Join(",", pages.Select(page => Lines(page).Count)), "border lines on each page: the top, the sides, the bottom");
        double end = Top + over * LineHeight + 3;
        Same(new Line(PdfColor.Red, 1, Left, end - 0.5, Right, end - 0.5), Lines(pages[2])[0], "the bottom line");
        At(Left, end + 6 + Baseline, RunOf(pages[2], "Next"));

        // The same without borders, where a page takes one line more: two pages of lines, and no room for "Next"
        // beneath them. Since NUXPDF-70 it is divided by the same rule: it fills both pages, and only its last
        // lines go over to the page of the next block.
        int whole = (int)(648 / LineHeight);
        var plain = Pages(KeepsWithNext(2 * whole, borders: false, widowControl, intro: false));
        Equal($"{whole},{whole - over},{over}", LinesOnEachPage(plain), "lines on each page without borders");
        True(Runs(plain[2]).Any(run => run.Text == "Next"), "without borders \"Next\" is with the end of the paragraph");
    }

    [Fact]
    public static void WhereTheNextBlockCannotShareAPageWithTheEndTheParagraphStaysWhole()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        var p = s.AddParagraph(Numbered(10));
        p.Borders = Borders.All(Red);
        p.Padding = 2;
        p.KeepWithNext = true;
        // A row that takes nearly a whole page: not even the last two lines of the paragraph fit on a page with it.
        var t = s.AddTable();
        t.Border = null;
        t.AllowRowsToSplit = false;
        t.AddRow("Tall").MinHeight = 640;
        var pages = Pages(doc);
        Equal(2, pages.Count, "pages");
        Equal("10,0", LinesOnEachPage(pages), "lines on each page");
        Same(new Box(PdfColor.Red, 1, Left + 0.5, Top + 0.5, 468 - 1, 10 * LineHeight + 6 - 1), Assert.Single(Boxes(pages[0])), "the box, whole");
        True(Runs(pages[1]).Any(run => run.Text == "Tall"), "the row is on the second page");
    }

    // The page breaker lets a fragment that can be divided start where only its first part fits, also after it
    // has given up keeping it with what follows. A table row can be divided too. The rows that must stay with
    // the next one, header rows and rows joined by a span, cannot be divided, so they need their whole height
    // as they did before.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void RowsThatMustStayWithTheNextAndCannotAreStillPlacedWhole(bool keepRowsTogether)
    {
        // A header row keeps with the first row beneath it. This one is so tall that the two can never be on
        // a page together, and it does not fit beneath "Intro": it goes to the next page whole.
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph("Intro");
        var t = s.AddTable();
        t.AllowRowsToSplit = !keepRowsTogether;
        t.AddHeaderRow(Numbered(50), "B");
        t.AddRow("first", "row");
        var pages = Pages(doc);
        True(pages.Count >= 2, "pages");
        Equal("Intro", string.Join(" ", Runs(pages[0]).Select(run => run.Text)), "the first page");
        Equal(50, NumbersOf(pages[1]).Count, "lines of the header row on the second page");

        // Three rows joined by a cell that spans them, taller than a page together. Since NUXPDF-94 they are divided
        // where the page ends: the cell starts beneath "Intro" with the first row, and every line of it is drawn once.
        doc = NewDocument();
        s = doc.AddSection();
        s.AddParagraph("Intro");
        t = s.AddTable();
        t.AllowRowsToSplit = !keepRowsTogether;
        t.AddColumn();
        t.AddColumn();
        var row = t.AddRow();
        row.AddCell(Numbered(55), 1, 3);
        row.AddCell("b1");
        t.AddRow("b2");
        t.AddRow("b3");
        pages = Pages(doc);
        True(pages.Count >= 2, "pages");
        // What is on each page, from top to bottom and beside each other from left to right: the last row is the one
        // that is as tall as what the cell needs, so all three start on the first page and it is divided there.
        Equal(2, pages.Count, "pages");
        var first = Runs(pages[0]);
        var second = Runs(pages[1]);
        int cut = NumbersOf(pages[0]).Count;
        Equal("Intro Line0x b1", string.Join(" ", first.OrderBy(run => run.Y).ThenBy(run => run.X).Take(3).Select(run => run.Text)), "the top of the first page");
        Equal(string.Join(" ", Enumerable.Range(0, cut)), string.Join(" ", NumbersOf(pages[0])), "the lines of the cell on the first page");
        Equal(string.Join(" ", Enumerable.Range(cut, 55 - cut)), string.Join(" ", NumbersOf(pages[1])), "the lines of the cell on the second page");
        Equal("Intro b1 b2 b3", string.Join(" ", first.Where(run => !run.Text.StartsWith("Line")).Select(run => run.Text)), "the rows on the first page");
        Equal((int)((720 - Top - LineHeight - 10 - 2 * 4) / LineHeight), cut, "lines on the first page, as many as fit beneath the paragraph");
        Near(RunOf(pages[0], "Line0x").Y, RunOf(pages[0], "b1").Y, "the first row starts with the cell");
        // The space after the paragraph is 10 points and the padding of a cell 4.
        Near(first[0].Y + LineHeight + 10 + 4, RunOf(pages[0], "b1").Y, "the first row is right beneath the paragraph");
        Near(RunOf(pages[0], "b1").Y + LineHeight + 8, RunOf(pages[0], "b2").Y, "the second row is right beneath the first");
        Near(RunOf(pages[0], "b2").Y + LineHeight + 8, RunOf(pages[0], "b3").Y, "the third row is right beneath the second");
        Near(Top + 4 + Baseline, second[0].Y, "the cell goes on at the top of the second page");
        foreach (var page in pages) True(Runs(page).All(run => run.Y < 720), "nothing is beneath the bottom margin");
    }

    [Fact]
    public static void APageReferenceFindsAParagraphWithBorders()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph().AddText("See page ").AddPageReference("boxed").AddText(".");
        s.AddPageBreak();
        var boxed = s.AddParagraph("Boxed");
        boxed.Bookmark = "boxed";
        boxed.Borders = Borders.All(Red);
        var pages = Pages(doc);
        Equal(2, pages.Count, "pages");
        Equal("See page |2|.", string.Join("|", Runs(pages[0]).Select(run => run.Text)), "the reference names the page of the paragraph");
    }

    [Fact]
    public static void AHeadingWithBordersHasItsOutlineEntryAndIsTheTargetOfALink()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph().AddInternalLink("Go to the heading", "boxed");
        s.AddPageBreak();
        var heading = s.AddHeading("Boxed heading", 1);
        heading.Bookmark = "boxed";
        heading.Borders = Borders.All(Red);
        heading.Padding = 2;
        s.AddParagraph("Body");
        var rendered = doc.Render();

        var entry = Assert.Single(rendered.Outline.Items);
        Equal("Boxed heading", entry.Title, "title of the outline entry");
        True(ReferenceEquals(rendered.Pages[1], entry.Page), "the outline entry leads to the page of the heading");

        var pdf = RoundTrip(rendered);
        Equal(1, Boxes(ContentOf(pdf.Pages[1])).Count, "the heading has its box");
        var link = (PdfDictionary)Assert.Single(pdf.Pages[0].Dictionary.GetArray("Annots")!.Items).Resolve();
        True(ReferenceEquals(pdf.Pages[1].Dictionary, link.GetArray("Dest")![0].Resolve()), "the link leads to the page of the heading");
        var outline = pdf.Catalog.GetDict("Outlines")!;
        Equal(1, outline.GetInt("Count"), "outline entries in the saved file");
        Equal("Boxed heading", outline.GetDict("First")!.GetText("Title"), "title in the saved file");
    }

    // ---- in a table cell and in a text frame -------------------------------------------------------------

    [Fact]
    public static void InATableCellTheBoxIsInsideTheCellPadding()
    {
        var doc = NewDocument();
        var t = doc.AddSection().AddTable();
        t.Border = null;
        t.CellPadding = 4;
        t.AddColumn(200); t.AddColumn();
        var row = t.AddRow();
        var p = row[0].AddParagraph("In a cell");
        p.Borders = Borders.All(Green);
        p.Padding = 3;
        row[1].AddParagraph("Beside it");
        string content = OnePage(doc);

        // The cell is 200 wide from the left margin; its content starts 4 points inside it.
        double boxLeft = Left + 4, boxTop = Top + 4, boxWidth = 200 - 8;
        Same(new Box(PdfColor.Green, 2, boxLeft + 1, boxTop + 1, boxWidth - 2, 2 * (2 + 3) + LineHeight - 2), Assert.Single(Boxes(content)), "box");
        Equal(0, Lines(content).Count, "single lines drawn");
        At(boxLeft + 5, boxTop + 5 + Baseline, RunOf(content, "In a cell"));
        At(Left + 200 + 4, Top + 4 + Baseline, RunOf(content, "Beside it"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void InARowThatIsDividedTheParagraphIsDividedBetweenItsLines(bool keepRowsTogether)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph("Intro");
        var t = s.AddTable();
        t.AllowRowsToSplit = !keepRowsTogether;
        t.AddColumn(100); t.AddColumn();
        var row = t.AddRow("Key");
        var cell = row.AddCell();
        cell.AddParagraph("Above");
        var p = cell.AddParagraph(Numbered(70));
        p.Borders = new Borders { Top = Red, Right = Green, Bottom = Blue, Left = Gray };
        p.Padding = 2;
        cell.AddParagraph("Below");
        var pages = Pages(doc);

        // A row taller than a page starts where it is also when rows are kept together (NUXPDF-70).
        Equal(2, pages.Count, "pages");
        var parts = pages.Where(page => NumbersOf(page).Count > 0).ToList();
        Equal(2, parts.Count, "pages that hold a part of the paragraph");
        Equal(string.Join(",", Enumerable.Range(0, 70)), string.Join(",", pages.SelectMany(NumbersOf)), "every line once, in order");
        Equal(1, string.Concat(pages).Split("(Above) Tj").Length - 1, "the paragraph above it is drawn once");
        Equal(1, string.Concat(pages).Split("(Below) Tj").Length - 1, "the paragraph below it is drawn once");

        // The pens tell the sides apart from the grey lines of the table, which are half a point wide.
        static List<Line> Sides(string page, PdfPen pen) => Lines(page).Where(line => line.Color == pen.Color && line.Width == pen.Width).ToList();
        Equal("1 1 1 0", $"{Sides(parts[0], Red).Count} {Sides(parts[0], Gray).Count} {Sides(parts[0], Green).Count} {Sides(parts[0], Blue).Count}", "top, left, right, bottom on the first part");
        Equal("0 1 1 1", $"{Sides(parts[1], Red).Count} {Sides(parts[1], Gray).Count} {Sides(parts[1], Green).Count} {Sides(parts[1], Blue).Count}", "top, left, right, bottom on the second part");

        // On each page the side lines run from the top of the part to the bottom of its last line of text.
        var firstRuns = Runs(parts[0]).Where(run => run.Text.StartsWith("Line")).ToList();
        var left = Sides(parts[0], Gray)[0];
        Near(firstRuns[0].Y - Baseline - 3, left.Y1, "the left line starts at the top line");
        Near(firstRuns[^1].Y - Baseline + LineHeight, left.Y2, "the left line ends beneath the last line of text on the page");
        True(left.Y2 <= Bottom + 0.01, "and above the bottom margin");
        var secondRuns = Runs(parts[1]).Where(run => run.Text.StartsWith("Line")).ToList();
        left = Sides(parts[1], Gray)[0];
        Near(secondRuns[0].Y - Baseline, left.Y1, "the left line starts at the first line of text on the next page");
        Near(secondRuns[^1].Y - Baseline + LineHeight + 5, left.Y2, "the left line ends at the bottom line");
        Near(left.Y2 - 1.5, Sides(parts[1], Blue)[0].Y1, "the bottom line");
    }

    [Fact]
    public static void InATextFrameTheBoxIsInsideTheFramePadding()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        var frame = s.AddTextFrame(36, 100, 200);
        frame.Padding = 5;
        var p = frame.AddParagraph("In a frame");
        p.Borders = new Borders { Top = Red, Left = Gray };
        p.Padding = 3;
        frame.AddParagraph("Beneath");
        string content = OnePage(doc);

        // The frame is 36 points right of the left margin and 100 beneath the top margin; its content is 5 inside it.
        double boxLeft = Left + 36 + 5, boxTop = Top + 100 + 5, boxRight = Left + 36 + 200 - 5;
        double boxBottom = boxTop + 1 + 3 + LineHeight;
        var lines = Lines(content);
        Equal(2, lines.Count, "lines drawn");
        Same(new Line(PdfColor.Red, 1, boxLeft, boxTop + 0.5, boxRight, boxTop + 0.5), lines.Single(l => l.Color == PdfColor.Red), "top");
        Same(new Line(PdfColor.Gray, 4, boxLeft + 2, boxTop, boxLeft + 2, boxBottom), lines.Single(l => l.Color == PdfColor.Gray), "left");
        At(boxLeft + 4 + 3, boxTop + 1 + 3 + Baseline, RunOf(content, "In a frame"));
        At(boxLeft, boxBottom + 6 + Baseline, RunOf(content, "Beneath"));
    }

    // ---- tagged output -----------------------------------------------------------------------------------

    /// <summary>Each line of the page content with the marked content it is in: "/Artifact", "/P" and so on, or "".</summary>
    private static List<(string Tag, string Operators)> Marked(string content)
    {
        var result = new List<(string, string)>();
        string tag = "";
        foreach (string line in content.Split('\n'))
        {
            if (line.EndsWith(" BDC") || line.EndsWith(" BMC")) { Equal("", tag, "marked content is not nested"); tag = line[..line.IndexOf(' ')]; }
            else if (line == "EMC") { True(tag.Length > 0, "EMC ends marked content"); tag = ""; }
            else if (line.Length > 0) result.Add((tag, line));
        }
        Equal("", tag, "marked content is closed");
        return result;
    }

    private static bool Strokes(string operators) => operators.EndsWith(" S");
    private static bool ShowsText(string operators) => operators.Contains(" Tj") || operators.Contains(" TJ");

    [Fact]
    public static void InTaggedOutputTheLinesAreArtifactsAndTheTextIsTheParagraph()
    {
        var doc = NewDocument(tagged: true);
        var s = doc.AddSection();
        var header = s.Header.AddParagraph("Header");
        header.Borders = new Borders { Bottom = Gray };
        var boxed = s.AddParagraph("Boxed");
        boxed.Borders = Borders.All(Red);
        boxed.Padding = 3;
        var sides = s.AddParagraph("Four pens");
        sides.Borders = new Borders { Top = Red, Right = Green, Bottom = Blue, Left = Gray };
        var t = s.AddTable();
        t.Border = null;
        t.AddRow("Alone in its cell")[0].Blocks.OfType<Paragraph>().Single().Borders = Borders.All(Green);
        var cell = t.AddRow().AddCell();
        cell.AddParagraph("First of two").Borders = Borders.Horizontal(Blue);
        cell.AddParagraph("Second of two");
        s.AddTextFrame(300, 300, 150).AddParagraph("In a frame").Borders = Borders.All(Blue);
        var across = s.AddParagraph(Numbered(60));
        across.Borders = Borders.All(Gray);
        var pdf = RoundTrip(doc.Render());
        Equal(2, pdf.Pages.Count, "pages");

        int strokes = 0;
        foreach (var page in pdf.Pages)
        {
            foreach (var (tag, operators) in Marked(ContentOf(page)))
            {
                if (Strokes(operators))
                {
                    strokes++;
                    Equal("/Artifact", tag, "a border line is in an artifact: " + operators);
                }
                else if (ShowsText(operators) && !operators.Contains("(Header)"))
                    True(tag is "/P" or "/TD", $"text is content of its paragraph or cell, not of {tag}: {operators}");
            }
        }
        // The header on two pages (1 each), a rectangle, four lines, a rectangle and two lines in the table, a
        // rectangle in the frame, and three lines on each page for the paragraph that continues.
        Equal(2 + 1 + 4 + 1 + 2 + 1 + 3 + 3, strokes, "border lines and rectangles drawn");

        // The structure holds the paragraphs and nothing for their lines: every element that has content is text.
        var types = new List<string>();
        void Walk(PdfDictionary element)
        {
            types.Add(element.GetName("S")!);
            foreach (var kid in ((PdfArray)element.Get("K")!).Items)
                if (kid.Resolve() is PdfDictionary child && child.ContainsKey("S") && child.GetName("Type") is not ("MCR" or "OBJR")) Walk(child);
        }
        Walk((PdfDictionary)pdf.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0]);
        Equal("Document,P,P,Table,TR,TD,TR,TD,P,P,P,P", string.Join(",", types), "structure");
        int marked = pdf.Pages.Sum(page => Regex.Matches(ContentOf(page), @"/MCID \d+").Count);
        // One piece of content for each paragraph, and one more for the part on the second page.
        Equal(7 + 1, marked, "pieces of marked content");

        doc.Tagged = false;
        foreach (var page in RoundTrip(doc.Render()).Pages)
            True(!ContentOf(page).Contains("BMC") && !ContentOf(page).Contains("BDC"), "nothing is marked when the document is not tagged");
    }

    // ---- RTF ---------------------------------------------------------------------------------------------

    [Fact]
    public static void RtfCarriesTheLinesAndThePadding()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph("Plain");
        Assert.DoesNotContain("\\brdr", doc.ToRtf());

        var p = s.AddParagraph("Boxed {text}");
        p.LeftIndent = 10;
        p.RightIndent = 20;
        p.Borders = new Borders { Top = new PdfPen(PdfColor.FromRgb(200, 10, 20), 1), Left = new PdfPen(PdfColor.FromRgb(1, 2, 3), 2) };
        p.Padding = 4;
        s.AddTable().AddRow("cell")[0].Blocks.OfType<Paragraph>().Single().Borders = Borders.All(PdfPen.Black(0.5));
        string rtf = doc.ToRtf();

        // Sizes are in twentieths of a point. The left indent takes in the left line and its padding: 10 + 2 + 4.
        var top = Regex.Match(rtf, @"\\brdrt\\brdrs\\brdrw20\\brsp80\\brdrcf(\d+)");
        var left = Regex.Match(rtf, @"\\brdrl\\brdrs\\brdrw40\\brsp80\\brdrcf(\d+)");
        True(top.Success && left.Success, "the top and left lines are written with their width and padding");
        Assert.Contains("\\li320\\ri400", rtf);
        var colors = Regex.Match(rtf, @"\{\\colortbl;([^}]*)\}").Groups[1].Value.Split(';');
        Equal("\\red200\\green10\\blue20", colors[int.Parse(top.Groups[1].Value) - 1], "colour of the top line");
        Equal("\\red1\\green2\\blue3", colors[int.Parse(left.Groups[1].Value) - 1], "colour of the left line");
        Equal(1, Regex.Matches(rtf, @"\\brdrt\\brdrs\\brdrw20").Count, "one paragraph has a top line of 1 point");
        Equal(1, Regex.Matches(rtf, @"\\intbl[^ ]*\\brdrt\\brdrs\\brdrw10\\brsp0\\brdrcf\d+\\brdrl\\brdrs\\brdrw10\\brsp0\\brdrcf\d+\\brdrb\\brdrs\\brdrw10\\brsp0\\brdrcf\d+\\brdrr\\brdrs\\brdrw10").Count, "all four lines of the paragraph in the cell");

        int depth = 0;
        bool balanced = true;
        for (int i = 0; i < rtf.Length; i++)
        {
            if (rtf[i] == '\\') { i++; continue; }
            if (rtf[i] == '{') depth++;
            if (rtf[i] == '}' && --depth < 0) balanced = false;
        }
        True(balanced && depth == 0, "braces are balanced");
    }

    // ---- anything at all ---------------------------------------------------------------------------------

    private static void AddBorders(IEnumerable<Block> blocks, Random r)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph p when r.Next(3) > 0:
                    PdfPen? Side() => r.Next(3) == 0 ? null : new PdfPen(PdfColor.Black, r.Next(8) == 0 ? r.Next(60) : r.Next(5) * 0.5);
                    p.Borders = r.Next(4) == 0 ? Borders.All(Side()) : new Borders { Left = Side(), Top = Side(), Right = Side(), Bottom = Side() };
                    p.Padding = r.Next(8) == 0 ? r.Next(-5, 400) : r.Next(8);
                    break;
                case Table t:
                    foreach (var row in t.Rows) foreach (var cell in row.Cells) AddBorders(cell.Blocks, r);
                    break;
                case TextFrame frame:
                    AddBorders(frame.Content.Blocks, r);
                    break;
            }
        }
    }

    /// <summary>
    /// The documents of <see cref="LayoutTests.RandomLayout"/>, with borders of any size on most paragraphs: in the
    /// text, in headers and footers, in table cells whose rows are divided, and in frames. The classes below it
    /// divide the documents.
    /// </summary>
    public abstract class RandomBorders
    {
        private static readonly PdfImage Image = PdfImage.FromFile(Asset("logo.png"));
        private static readonly Random Numbers = new(424242), Borders = new(38);
        private static readonly LayoutCost Cost = new();
        private static readonly SharedDocuments<Document> Documents = new(LongRun.Cases(30), _ => WithBorders(), LaysOut, Together);

        [Fact]
        public Task RandomDocumentsWithBordersAlwaysLayOut() => Documents.Work();

        private static Document WithBorders()
        {
            var doc = RandomDocuments.Create(Numbers, Image);
            foreach (var section in doc.Sections)
            {
                AddBorders(section.Blocks, Borders);
                AddBorders(section.Header.Blocks, Borders);
                AddBorders(section.Footer.Blocks, Borders);
            }
            return doc;
        }

        private static async Task LaysOut(int i, Document doc)
        {
            var pdf = await Cost.LayOut(doc, i);
            foreach (var page in pdf.Pages)
            {
                string content = ContentOf(page);
                Equal(Regex.Matches(content, @"B[DM]C\b").Count, Regex.Matches(content, @"\bEMC\b").Count, $"marked content of document {i} is balanced");
            }
            _ = doc.ToRtf();
        }

        private static void Together(int laidOut)
        {
            Cost.CheckTotal();
            // The number is counted after each document, and a full run lays out all 30 (the literal is on purpose).
            Equal(LongRun.Cases(30), laidOut, "documents laid out");
            if (!LongRun.Quick) Equal(30, laidOut, "documents laid out in a full run");
        }
    }

    public sealed class RandomBorders1 : RandomBorders;
    public sealed class RandomBorders2 : RandomBorders;
    public sealed class RandomBorders3 : RandomBorders;
    public sealed class RandomBorders4 : RandomBorders;
}

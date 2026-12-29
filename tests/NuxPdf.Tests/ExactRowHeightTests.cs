using System.Globalization;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Table rows with an exact height (<see cref="TableRow.Height"/>) and the warnings a document gives after it was
/// laid out. The tests read the border lines, the text and the clip rectangles from the page content. A position
/// there is in points from the top-left corner of the page, y pointing down, as it is in the layout. The documents
/// are in Helvetica, whose text is written to the page as readable characters.
/// </summary>
public static class ExactRowHeightTests
{
    // Letter paper with margins of one inch: the body is 468 points wide and 648 high.
    private const double Left = 72, Right = 540, Top = 72, Bottom = 720;
    /// <summary>The padding inside the cells of a new table.</summary>
    private const double Padding = 4;

    private static readonly PdfFont Body = new(PdfFontFace.Helvetica, 11);
    private static readonly double LineHeight = Body.LineHeight;
    /// <summary>How far the baseline of a line of body text is below the top of the line.</summary>
    private static readonly double Baseline = (Body.LineHeight - (Body.Ascent + Body.Descent)) / 2 + Body.Ascent;

    private static Document NewDocument(bool tagged = false) => new() { Font = PdfFontFamily.Helvetica, Tagged = tagged };

    /// <summary>A rectangle that was stroked: the border of a cell. X, Y, W and H are those of the middle of its line.</summary>
    private readonly record struct Box(double Pen, double X, double Y, double W, double H);
    /// <summary>A straight line that was stroked, from (X1, Y1) to (X2, Y2).</summary>
    private readonly record struct Line(double Pen, double X1, double Y1, double X2, double Y2);
    /// <summary>A run of text, where its baseline starts, and the rectangle it is cut off at, if it is.</summary>
    private readonly record struct Run(string Text, double X, double Y, PdfRect? Clip);

    private const string Number = @"(-?[\d.]+)";
    private const string Pen = Number + " " + Number + " " + Number + " RG " + Number + @" w \[[^\]]*\] 0 d ";
    private static readonly Regex ClipLine = new("^" + Number + " " + Number + " " + Number + " " + Number + " re W n$");
    private static readonly Regex TextRun = new("1 0 0 -1 " + Number + " " + Number + @" Tm \(((?:[^()\\]|\\.)*)\)\s*Tj");

    private static double N(Group g) => double.Parse(g.Value, CultureInfo.InvariantCulture);

    private static List<Box> Boxes(string content) =>
        Regex.Matches(content, Pen + Number + " " + Number + " " + Number + " " + Number + " re S")
            .Select(m => new Box(N(m.Groups[4]), N(m.Groups[5]), N(m.Groups[6]), N(m.Groups[7]), N(m.Groups[8]))).ToList();

    private static List<Line> Lines(string content) =>
        Regex.Matches(content, Pen + Number + " " + Number + " m " + Number + " " + Number + " l S")
            .Select(m => new Line(N(m.Groups[4]), N(m.Groups[5]), N(m.Groups[6]), N(m.Groups[7]), N(m.Groups[8]))).ToList();

    private static PdfRect Common(PdfRect a, PdfRect b)
    {
        double left = Math.Max(a.X, b.X), top = Math.Max(a.Y, b.Y);
        return new PdfRect(left, top, Math.Max(0, Math.Min(a.Right, b.Right) - left), Math.Max(0, Math.Min(a.Bottom, b.Bottom) - top));
    }

    /// <summary>
    /// The runs of text of a page, each with the rectangle that it is cut off at. On the way it checks that saved
    /// graphics states (q and Q) and marked content (BDC or BMC, and EMC) are closed in the order they were opened:
    /// neither may start inside the other and end outside it.
    /// </summary>
    private static List<Run> Runs(string content)
    {
        var runs = new List<Run>();
        var open = new Stack<(bool Marked, PdfRect? Clip)>();
        string[] lines = content.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            PdfRect? clip = open.Count > 0 ? open.Peek().Clip : null;
            // An image is drawn in a saved state of its own that is closed on the same line.
            if (line == "q" || (line.StartsWith("q ", StringComparison.Ordinal) && !line.EndsWith(" Q", StringComparison.Ordinal)))
            {
                if (line == "q" && i + 1 < lines.Length && ClipLine.Match(lines[i + 1]) is { Success: true } m)
                {
                    var cell = new PdfRect(N(m.Groups[1]), N(m.Groups[2]), N(m.Groups[3]), N(m.Groups[4]));
                    clip = clip is { } around ? Common(around, cell) : cell;
                }
                open.Push((false, clip));
            }
            else if (line == "Q")
            {
                True(open.Count > 0 && !open.Peek().Marked, $"line {i}: Q closes a saved state, and marked content is still open inside it");
                open.Pop();
            }
            else if (line.EndsWith(" BDC", StringComparison.Ordinal) || line.EndsWith(" BMC", StringComparison.Ordinal))
            {
                True(open.Count == 0 || !open.Peek().Marked, $"line {i}: marked content is not nested");
                open.Push((true, clip));
            }
            else if (line == "EMC")
            {
                True(open.Count > 0 && open.Peek().Marked, $"line {i}: EMC closes marked content, and a saved state is still open inside it");
                open.Pop();
            }
            else
            {
                foreach (Match m in TextRun.Matches(line)) runs.Add(new Run(m.Groups[3].Value, N(m.Groups[1]), N(m.Groups[2]), clip));
            }
        }
        Equal(0, open.Count, "saved states and marked content left open");
        return runs;
    }

    private static Run RunOf(string content, string text) => Runs(content).Single(run => run.Text == text);

    /// <summary>The rectangles that content is cut off at, in the order they are set.</summary>
    private static List<PdfRect> Clips(string content) =>
        Regex.Matches(content, "(?m)^q\n" + Number + " " + Number + " " + Number + " " + Number + " re W n$")
            .Select(m => new PdfRect(N(m.Groups[1]), N(m.Groups[2]), N(m.Groups[3]), N(m.Groups[4]))).ToList();

    private static List<string> Pages(Document doc) => RoundTrip(doc.Render()).Pages.Select(ContentOf).ToList();

    private static string OnePage(Document doc)
    {
        var pages = Pages(doc);
        Equal(1, pages.Count, "pages");
        return pages[0];
    }

    private static void At(double x, double y, Run run)
    {
        Near(x, run.X, $"x of \"{run.Text}\"");
        Near(y, run.Y, $"baseline of \"{run.Text}\"");
    }

    private static void Same(PdfRect expected, PdfRect actual, string what)
    {
        Near(expected.X, actual.X, what + ": x"); Near(expected.Y, actual.Y, what + ": y");
        Near(expected.Width, actual.Width, what + ": width"); Near(expected.Height, actual.Height, what + ": height");
    }

    private static void Same(PdfRect expected, Box actual, string what) => Same(expected, new PdfRect(actual.X, actual.Y, actual.W, actual.H), what);

    private static string Numbered(int lines, string name = "Line") => string.Join("\n", Enumerable.Range(0, lines).Select(i => name + i + "x"));

    private static string Texts(IEnumerable<Run> runs) => string.Join(" ", runs.Select(run => run.Text));

    private static string Describe(IEnumerable<LayoutWarning> warnings) =>
        string.Join("\n", warnings.Select(w => $"{w.Kind} on page {w.PageNumber}: {w.Message}"));

    // ---- the grid of 21 rows --------------------------------------------------------------------------------

    /// <summary>The 21 rows of a grid, 24.3 points each, in three columns that are 120, 258 and 90 points wide.</summary>
    private static Document Grid(string cells, Action<Table>? change = null)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        var t = s.AddTable();
        t.AddColumn(120); t.AddColumn(); t.AddColumn(90);
        for (int r = 0; r < 21; r++)
        {
            var row = cells switch
            {
                "empty" => t.AddRow("", "", ""),
                "one line" => t.AddRow("Name" + r, "Value" + r, "x"),
                // Every third row has four lines in its second cell, and three rows have three lines in their third.
                _ => t.AddRow("Name" + r, r % 3 == 0 ? "first\nsecond\nthird\nfourth" : "Value" + r, r % 7 == 2 ? "a\nb\nc" : ""),
            };
            row.Height = GridRow;
        }
        change?.Invoke(t);
        s.AddParagraph("After");
        return doc;
    }

    private const double GridRow = 24.3;
    private static readonly double[] GridColumns = [Left, Left + 120, Right - 90, Right];

    [Theory]
    [InlineData("empty")]
    [InlineData("one line")]
    [InlineData("too tall")]
    public static void InAGridOf21RowsEveryLineIsWhereTheHeightPutsIt(string cells)
    {
        var doc = Grid(cells);
        string content = OnePage(doc);

        // Every cell has its lines as one rectangle. Row r starts r heights beneath the top of the table.
        var boxes = Boxes(content);
        Equal(21 * 3, boxes.Count, "cells that have their lines");
        for (int r = 0; r < 21; r++)
            for (int c = 0; c < 3; c++)
                Same(new PdfRect(GridColumns[c], Top + r * GridRow, GridColumns[c + 1] - GridColumns[c], GridRow), boxes[r * 3 + c], $"row {r + 1}, cell {c + 1}");

        // The 22 lines across: the bottom of a row and the top of the next are in one place.
        var across = boxes.SelectMany(box => new[] { box.Y, box.Y + box.H }).Select(y => Math.Round(y, 3)).Distinct().Order().ToList();
        Equal(22, across.Count, "places where a line runs across");
        for (int k = 0; k <= 21; k++) Near(Top + k * GridRow, across[k], $"line {k}");
        Near(21 * GridRow, across[^1] - across[0], "the height of the table, from the middle of its first line to the middle of its last");

        // The lines are half a point wide and take no room: the paragraph beneath is 21 heights and the 10 points of
        // space after a table beneath the top. Only the ink of the outer lines is a quarter of a point outside that.
        True(boxes.All(box => box.Pen == 0.5), "the width of the lines");
        At(Left, Top + 21 * GridRow + 10 + Baseline, RunOf(content, "After"));

        // Content that is too tall changes none of that; it is reported, a row at a time.
        // Rows 1, 4, 7 ... 19 have four lines in their second cell; rows 3, 10 and 17 have three in their third.
        int[] expected = cells == "too tall" ? [1, 3, 4, 7, 10, 13, 16, 17, 19] : [];
        Equal(string.Join(",", expected), string.Join(",", doc.Warnings.Select(w => doc.Sections[0].Blocks.OfType<Table>().Single().Rows.IndexOf((TableRow)w.Source!) + 1)), "rows that have a warning");
        True(doc.Warnings.All(w => w.Kind == LayoutWarningKind.ContentClipped && w.PageNumber == 1), "what the warnings are about");
        Equal(cells == "too tall" ? 7 + 3 : 0, Clips(content).Count, "cells whose content is cut off");
    }

    [Fact]
    public static void TheGridIsTheSameWhateverIsInItsCells()
    {
        // The lines of the three grids are in the same places, to the last digit that is written.
        static string LinesOf(Document doc) => string.Join("\n", Boxes(OnePage(doc)));
        string empty = LinesOf(Grid("empty"));
        Equal(empty, LinesOf(Grid("one line")), "one line of text in each cell");
        Equal(empty, LinesOf(Grid("too tall")), "text that is too tall in some cells");
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(2)]
    [InlineData(7)]
    public static void TheLinesTakeNoRoomWhateverTheirWidth(double width)
    {
        // Lines above and beneath each row only, so that each is written as a line from side to side.
        var pen = new PdfPen(PdfColor.Black, width);
        var doc = Grid("one line", t =>
        {
            t.Border = null;
            foreach (var cell in t.Rows.SelectMany(row => row.Cells)) cell.Borders = Borders.Horizontal(pen);
        });
        string content = OnePage(doc);
        var lines = Lines(content);
        Equal(21 * 3 * 2, lines.Count, "a line above and one beneath each cell");
        True(lines.All(line => line.Pen == width && line.Y1 == line.Y2), "the lines are level and as wide as the pen");
        var across = lines.Select(line => Math.Round(line.Y1, 3)).Distinct().Order().ToList();
        Equal(22, across.Count, "places where a line runs across");
        // The middle of each line is on the edge between two rows: half of it lies in each.
        for (int k = 0; k <= 21; k++) Near(Top + k * GridRow, across[k], $"line {k}");
        At(Left + Padding, Top + 20 * GridRow + Padding + Baseline, RunOf(content, "Name20"));
        At(Left, Top + 21 * GridRow + 10 + Baseline, RunOf(content, "After"));
        Equal(0, doc.Warnings.Count, "warnings");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2.5)]
    [InlineData(9)]
    [InlineData(20)]
    public static void ThePaddingIsPartOfTheHeight(double padding)
    {
        var doc = Grid("one line", t => t.CellPadding = padding);
        string content = OnePage(doc);
        var boxes = Boxes(content);
        for (int r = 0; r < 21; r++) Same(new PdfRect(Left, Top + r * GridRow, 120, GridRow), boxes[r * 3], $"row {r + 1}");
        At(Left, Top + 21 * GridRow + 10 + Baseline, RunOf(content, "After"));
        // The text starts beneath the padding. With 9 points of it a line still ends above the bottom edge and is
        // whole; with 20 it does not, and is cut off.
        At(Left + padding, Top + padding + Baseline, RunOf(content, "Name0"));
        bool cut = padding + LineHeight > GridRow + 0.01;
        Equal(padding == 20, cut, "whether a line passes the bottom edge");
        Equal(cut ? 21 * 3 : 0, Clips(content).Count, "cells whose content is cut off");
        Equal(cut ? 21 : 0, doc.Warnings.Count, "warnings");
    }

    // ---- content that fits ----------------------------------------------------------------------------------

    [Fact]
    public static void ContentThatFitsIsWhereItIsInARowOfThatLeastHeight()
    {
        // The last height is that of the content of its row, to the point: two lines and the padding.
        double[] heights = [40, 34.5, 63.25, 2 * LineHeight + 2 * Padding];
        Document Build(bool exact)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            s.AddParagraph("Intro");
            var t = s.AddTable();
            t.AddColumn(150); t.AddColumn(150); t.AddColumn();
            for (int i = 0; i < heights.Length; i++)
            {
                var row = t.AddRow();
                row.AddCell("top" + i);
                row.AddCell("middle" + i).VerticalAlignment = VerticalAlignment.Center;
                row.AddCell($"bottom{i}\nlast{i}").VerticalAlignment = VerticalAlignment.Bottom;
                if (exact) row.Height = heights[i]; else row.MinHeight = heights[i];
            }
            s.AddParagraph("After");
            return doc;
        }
        var withExact = Build(true);
        string content = OnePage(withExact);
        Equal(OnePage(Build(false)), content, "the page content of the two documents");
        Equal(0, withExact.Warnings.Count, "warnings");
        Equal(0, Clips(content).Count, "content that is cut off");

        // Measured from the page as well. The table starts beneath "Intro", its 6 points of space and the 4 above a table.
        double rowTop = Top + LineHeight + 6 + 4;
        for (int i = 0; i < heights.Length; i++)
        {
            double h = heights[i];
            Same(new PdfRect(Left, rowTop, 150, h), Boxes(content)[i * 3], $"row {i + 1}");
            At(Left + Padding, rowTop + Padding + Baseline, RunOf(content, "top" + i));
            At(Left + 150 + Padding, rowTop + (h - LineHeight) / 2 + Baseline, RunOf(content, "middle" + i));
            At(Left + 300 + Padding, rowTop + h - Padding - LineHeight + Baseline, RunOf(content, "last" + i));
            rowTop += h;
        }
        At(Left, rowTop + 10 + Baseline, RunOf(content, "After"));
    }

    [Fact]
    public static void ContentThatNeedsThePaddingBeneathItUsesItAndIsWhole()
    {
        // The row leaves 10 points between the padding above and beneath. A line is 12.65 high: it does not fit
        // there, but it ends above the bottom edge of the cell. It starts at the top whatever the cell says.
        var doc = NewDocument();
        var t = doc.AddSection().AddTable();
        t.AddColumn(150); t.AddColumn(150); t.AddColumn();
        var row = t.AddRow();
        row.AddCell("top");
        row.AddCell("middle").VerticalAlignment = VerticalAlignment.Center;
        row.AddCell("bottom").VerticalAlignment = VerticalAlignment.Bottom;
        row.Height = 18;
        t.AddRow("below");
        string content = OnePage(doc);
        foreach (var (text, x) in new[] { ("top", Left), ("middle", Left + 150), ("bottom", Left + 300) })
            At(x + Padding, Top + Padding + Baseline, RunOf(content, text));
        At(Left + Padding, Top + 18 + Padding + Baseline, RunOf(content, "below"));
        Equal(0, Clips(content).Count, "content that is cut off");
        Equal(0, doc.Warnings.Count, "warnings");
    }

    // ---- content that does not fit --------------------------------------------------------------------------

    /// <summary>Three rows; the second has an exact height of 20 points and four lines in its second cell.</summary>
    private static (Document Doc, Table Table, TableRow Row) TooTall(bool tagged = false, VerticalAlignment align = VerticalAlignment.Top, string text = "one\ntwo\nthree\nfour")
    {
        var doc = NewDocument(tagged);
        var s = doc.AddSection();
        var t = s.AddTable();
        t.AddColumn(100); t.AddColumn();
        t.AddRow("above", "a");
        var row = t.AddRow("short");
        row.AddCell(text).VerticalAlignment = align;
        row.Height = 20;
        t.AddRow("below", "b");
        s.AddParagraph("After");
        return (doc, t, row);
    }

    [Theory]
    [InlineData(VerticalAlignment.Top)]
    [InlineData(VerticalAlignment.Center)]
    [InlineData(VerticalAlignment.Bottom)]
    public static void ContentThatDoesNotFitIsCutOffAtItsCellAndTheRowsBeneathStayWhereTheyAre(VerticalAlignment align)
    {
        var (doc, _, row) = TooTall(align: align);
        string content = OnePage(doc);
        var runs = Runs(content);

        // The first row is as high as a line and the padding; the second is 20 points whatever is in it.
        double second = Top + LineHeight + 2 * Padding, third = second + 20;
        var cell = new PdfRect(Left + 100, second, 368, 20);
        Same(cell, Assert.Single(Clips(content)), "the rectangle the content is cut off at");
        foreach (var run in runs)
        {
            if (run.Text is "one" or "two" or "three" or "four") Same(cell, run.Clip ?? default, $"what \"{run.Text}\" is cut off at");
            else True(run.Clip is null, $"\"{run.Text}\" is not cut off");
        }
        // The text starts beneath the padding at the top, wherever the cell would put content that fits.
        string[] lines = ["one", "two", "three", "four"];
        for (int i = 0; i < 4; i++) At(Left + 100 + Padding, second + Padding + i * LineHeight + Baseline, runs.Single(run => run.Text == lines[i]));
        True(runs.Single(run => run.Text == "two").Y - Body.Ascent < cell.Bottom, "the second line starts above the edge of the cell, so a part of it shows");
        True(runs.Single(run => run.Text == "three").Y - Body.Ascent > cell.Bottom, "the third line is beneath the edge of the cell, where nothing is shown");

        // The lines of the cells, and everything beneath, are where 20 points put them.
        var boxes = Boxes(content);
        Equal(6, boxes.Count, "cells");
        Same(new PdfRect(Left, second, 100, 20), boxes[2], "the first cell of the row");
        Same(cell, boxes[3], "the cell that is cut off");
        Same(new PdfRect(Left, third, 100, LineHeight + 2 * Padding), boxes[4], "the row beneath");
        At(Left + Padding, third + Padding + Baseline, runs.Single(run => run.Text == "below"));
        At(Left, third + LineHeight + 2 * Padding + 10 + Baseline, runs.Single(run => run.Text == "After"));

        // The same document with one line in that cell: everything else is in the same place.
        var (fits, _, _) = TooTall(text: "one");
        string other = OnePage(fits);
        Equal(string.Join("\n", Boxes(other)), string.Join("\n", boxes), "the lines of the cells");
        foreach (string text in new[] { "above", "a", "short", "below", "b", "After" })
            Equal(RunOf(other, text), runs.Single(run => run.Text == text), $"where \"{text}\" is");
        Equal(0, fits.Warnings.Count, "warnings when the content fits");

        // Exactly one warning, which names the row and the page and says what would be enough.
        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.ContentClipped, warning.Kind, "kind");
        Equal(1, warning.PageNumber, "page");
        True(ReferenceEquals(row, warning.Source), "the warning has the row");
        Equal("Row 2 (header rows counted) of a table in the text of a section on page 1, the row that begins \"short one two three four\", " +
            "has an exact height of 20 points and the content in column 2 is taller, so it was cut off at the bottom edge of its cell: " +
            "a row height of 58.6 points shows all of it.", warning.Message, "message");
        Equal(warning.Message, warning.ToString(), "as a string");

        // The height the message names is enough, and a little less is not.
        Near(58.6, 4 * LineHeight + 2 * Padding, "four lines and the padding");
        row.Height = 58.6;
        Equal(0, Clips(OnePage(doc)).Count, "content that is cut off at the height the warning named");
        Equal(0, doc.Warnings.Count, "warnings at the height the warning named");
        // Four points less: the last line runs into the padding beneath it and ends on the edge, still whole.
        row.Height = 4 * LineHeight + Padding;
        doc.Render();
        Equal(0, doc.Warnings.Count, "warnings when the last line ends on the edge of the cell");
        row.Height = 4 * LineHeight + Padding - 0.1;
        doc.Render();
        Equal(1, doc.Warnings.Count, "warnings when the last line passes the edge of the cell");
    }

    [Fact]
    public static void OneWarningNamesEveryCellOfTheRowThatIsCutOff()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph("Intro");
        var t = s.AddTable();
        var two = t.AddRow("a\nb\nc", "fits", "a\nb\nc\nd\ne");
        two.Height = 30;
        var three = t.AddRow("a\nb\nc", "a\nb\nc\nd", "a\nb\nc");
        three.Height = 25;
        string content = OnePage(doc);
        Equal(5, Clips(content).Count, "cells whose content is cut off");
        Equal(2, doc.Warnings.Count, "one warning for each row");
        True(ReferenceEquals(two, doc.Warnings[0].Source) && ReferenceEquals(three, doc.Warnings[1].Source), "in the order of the rows");
        Assert.Contains("Row 1 (header rows counted) of a table in the text of a section on page 1", doc.Warnings[0].Message);
        Assert.Contains("the content in columns 1 and 3 is taller", doc.Warnings[0].Message);
        // The tallest cell decides the height that is enough: five lines and the padding.
        Assert.Contains($"a row height of {(Math.Ceiling((5 * LineHeight + 2 * Padding) * 100) / 100).ToString(CultureInfo.InvariantCulture)} points", doc.Warnings[0].Message);
        Assert.Contains("Row 2 (header rows counted) of a table in the text of a section on page 1", doc.Warnings[1].Message);
        Assert.Contains("the content in columns 1, 2 and 3 is taller", doc.Warnings[1].Message);
    }

    [Fact]
    public static void WhatIsCutOffCanBeAnythingACellHolds()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        var t = s.AddTable();
        t.AddColumn(200); t.AddColumn();
        var row = t.AddRow();
        row.Height = 50;
        // A picture that is 150 points high, and a table whose own row is cut off as well.
        row[0].AddImage(PdfImage.FromFile(Asset("logo.png")), width: 150);
        var inner = row[1].AddTable();
        inner.SpaceBefore = 0;
        inner.AddRow("inner0").Height = 30;
        inner.AddRow("in\nner\none").Height = 30;
        inner.AddRow("inner2").Height = 30;
        t.AddRow("below");
        string content = OnePage(doc);

        var outerLeft = new PdfRect(Left, Top, 200, 50);
        var outerRight = new PdfRect(Left + 200, Top, 268, 50);
        // The inner table is 4 points inside the cell; its second row starts 30 points beneath its first.
        var innerCell = new PdfRect(Left + 200 + Padding, Top + Padding + 30, 268 - 2 * Padding, 30);
        var clips = Clips(content);
        Equal(3, clips.Count, "rectangles that content is cut off at");
        Same(outerLeft, clips[0], "the cell with the picture");
        Same(outerRight, clips[1], "the cell with the table");
        Same(innerCell, clips[2], "the cell of the inner table");
        // The picture is drawn inside the first of them.
        int picture = content.IndexOf(" Do Q", StringComparison.Ordinal);
        True(picture > content.IndexOf(" re W n", StringComparison.Ordinal) && picture < content.IndexOf("\nQ\n", StringComparison.Ordinal), "the picture is drawn where it is cut off");
        // The text of the inner cell is cut off at what the two cells have in common: the outer cell ends first.
        var runs = Runs(content);
        Same(outerRight, runs.Single(run => run.Text == "inner0").Clip ?? default, "the first inner row");
        Same(new PdfRect(innerCell.X, innerCell.Y, innerCell.Width, Top + 50 - innerCell.Y), runs.Single(run => run.Text == "ner").Clip ?? default, "the inner cell that is cut off");
        True(runs.Single(run => run.Text == "below").Clip is null, "the row beneath is not cut off");
        At(Left + Padding, Top + 50 + Padding + Baseline, runs.Single(run => run.Text == "below"));

        // The outer row first, then the row inside it.
        Equal(2, doc.Warnings.Count, "warnings");
        True(ReferenceEquals(row, doc.Warnings[0].Source), "the outer row");
        Assert.Contains("columns 1 and 2", doc.Warnings[0].Message);
        True(ReferenceEquals(inner.Rows[1], doc.Warnings[1].Source), "the inner row");
        Assert.Contains("Row 2 (header rows counted) of a table in a cell of another table on page 1", doc.Warnings[1].Message);
    }

    [Fact]
    public static void ALinkInTextThatIsCutOffIsActiveOnlyWhereTheTextIsShown()
    {
        var doc = NewDocument();
        var t = doc.AddSection().AddTable();
        var row = t.AddRow();
        row.Height = 28;
        var cell = row.AddCell();
        foreach (string text in new[] { "first", "second", "third", "fourth" })
        {
            var p = cell.AddParagraph();
            p.SpaceAfter = 0;
            p.AddLink(text, "https://example.org/" + text);
        }
        var pdf = RoundTrip(doc.Render());
        Equal(1, doc.Warnings.Count, "warnings");

        // The cell is 28 points high. The first line is whole; the third starts 29.3 points down, beneath the cell.
        var links = pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).ToList();
        Equal("https://example.org/first https://example.org/second", string.Join(" ", links.Select(link => link.GetDict("A")!.GetText("URI"))), "links that are active");
        // A rectangle of a link is in the coordinates of the file, whose y points up from the bottom of the page.
        static (double Top, double Bottom) Sides(PdfDictionary link) => (792 - link.GetArray("Rect")!.Number(3), 792 - link.GetArray("Rect")!.Number(1));
        Near(Top + Padding, Sides(links[0]).Top, "the top of the first link");
        Near(Top + Padding + LineHeight, Sides(links[0]).Bottom, "the bottom of the first link");
        Near(Top + Padding + LineHeight, Sides(links[1]).Top, "the top of the second link");
        Near(Top + 28, Sides(links[1]).Bottom, "the second link ends at the edge of the cell");
    }

    /// <summary>NUXPDF-215: where a line starts where its cell ends, the sums differed in their last bits, and a link on it had an area without a height.</summary>
    [Fact]
    public static void ALinkThatStartsWhereItsCellEndsIsNoLink()
    {
        int beneath = 0;
        for (int tenths = 60; tenths < 140; tenths++)
        {
            double size = tenths / 10.0, line = new PdfFont(PdfFontFamily.Helvetica.Regular, size).LineHeight;
            for (int lines = 1; lines < 4; lines++)
            {
                var doc = NewDocument(tagged: true);
                doc.FontSize = size;
                var table = doc.AddSection().AddTable();
                var row = table.AddRow();
                row.Height = table.CellPadding + lines * line;
                var cell = row.AddCell();
                for (int i = 0; i < 4; i++)
                {
                    var p = cell.AddParagraph();
                    p.SpaceAfter = 0;
                    p.AddLink("link" + i, "https://example.org/" + i);
                }
                var pdf = RoundTrip(doc.Render());
                var areas = pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => ((PdfDictionary)item.Resolve()).GetArray("Rect")!).ToList();
                Equal(lines, areas.Count, $"links of text of {size} points in a cell of {lines} lines");
                True(areas.TrueForAll(area => area.Number(3) - area.Number(1) > 0.9 * line), "each is as high as its line");
                Equal(lines, Structure(pdf).Count(tag => tag == "Link"), "tags of links");
                beneath += 4 - lines;
            }
        }
        Equal(480, beneath, "links that are not shown");
    }

    [Fact]
    public static void InTaggedOutputALinkThatIsCutOffCompletelyIsTextOfItsParagraphAndNoLink()
    {
        // Four links, each a paragraph of one line. In a cell of 28 points the first is whole, the second is
        // cut through, and the third and the fourth are beneath the edge of the cell.
        (PdfDocument Pdf, Document Doc) Build(double height)
        {
            var doc = NewDocument(tagged: true);
            var row = doc.AddSection().AddTable().AddRow();
            row.Height = height;
            var cell = row.AddCell();
            foreach (string text in new[] { "first", "second", "third", "fourth" })
            {
                var p = cell.AddParagraph();
                p.SpaceAfter = 0;
                p.AddLink(text, "https://example.org/" + text);
            }
            return (RoundTrip(doc.Render()), doc);
        }
        static List<string> Addresses(PdfDocument pdf) =>
            pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => ((PdfDictionary)item.Resolve()).GetDict("A")!.GetText("URI")!).ToList();

        var (whole, wholeDoc) = Build(300);
        Equal(0, wholeDoc.Warnings.Count, "warnings when everything fits");
        Equal("Document,Table,TR,TD,P,Link,P,Link,P,Link,P,Link", string.Join(",", Structure(whole)), "structure when everything fits");
        Equal(4, Addresses(whole).Count, "links when everything fits");

        var (cut, cutDoc) = Build(28);
        Equal(1, cutDoc.Warnings.Count, "warnings");
        // A link that is cut through keeps its element and its active area, on what is shown of it. One that is
        // not shown at all has no area to be active on, and an element for a link without one would promise a
        // link that is not there: its text is text of its paragraph.
        Equal("Document,Table,TR,TD,P,Link,P,Link,P,P", string.Join(",", Structure(cut)), "structure");
        Equal("https://example.org/first https://example.org/second", string.Join(" ", Addresses(cut)), "links that are active");
        var tags = TagOfEachRun(ContentOf(cut.Pages[0]));
        Equal("/Link /Link /P /P", string.Join(" ", new[] { "first", "second", "third", "fourth" }.Select(text => tags[text])), "what each text is content of");
        // Every paragraph is there and has content, also the two whose text is not shown.
        Equal(Regex.Matches(ContentOf(whole.Pages[0]), @"/MCID \d+").Count, Regex.Matches(ContentOf(cut.Pages[0]), @"/MCID \d+").Count, "pieces of marked content");
    }

    [Fact]
    public static void ABoxAtAFixedPositionIsNotCutOffWithTheCellItWasAddedTo()
    {
        var doc = NewDocument(tagged: true);
        var s = doc.AddSection();
        var t = s.AddTable();
        var row = t.AddRow();
        row.Height = 30;
        var cell = row.AddCell("one\ntwo\nthree\nfour");
        // A frame is placed against the page: this one is far beneath the row.
        cell.AddTextFrame(100, 300, 200).AddParagraph("In the frame");
        string content = OnePage(doc);
        var runs = Runs(content);
        True(runs.Single(run => run.Text == "four").Clip is not null, "the text of the cell is cut off");
        var inFrame = runs.Single(run => run.Text == "In the frame");
        True(inFrame.Clip is null, "the frame is not");
        At(Left + 100, Top + 300 + Baseline, inFrame);
        Equal(1, doc.Warnings.Count, "warnings");
    }

    // ---- the warnings of a document -------------------------------------------------------------------------

    [Fact]
    public static void TheWarningsAreThoseOfTheLastTimeTheDocumentWasLaidOut()
    {
        True(new Document().Warnings.Count == 0, "a document that was not laid out has no warnings");
        var (doc, _, row) = TooTall();
        Equal(0, doc.Warnings.Count, "before the document is laid out");

        doc.Render();
        var first = doc.Warnings;
        Equal(1, first.Count, "after the first run");
        doc.Render();
        var second = doc.Warnings;
        Equal(Describe(first), Describe(second), "the same document gives the same warnings");
        True(ReferenceEquals(first[0].Source, second[0].Source), "about the same row");
        True(!ReferenceEquals(first, second), "each run has a list of its own");
        True(first is not List<LayoutWarning> && first is not LayoutWarning[], "the list cannot be changed by who reads it");

        // The RTF is written without laying the document out, and leaves the warnings as they are.
        _ = doc.ToRtf();
        True(ReferenceEquals(second, doc.Warnings), "after ToRtf");

        // Once the row is tall enough the next run has no warnings. The list of the run before still has its one.
        row.Height = 80;
        doc.Render();
        Equal(0, doc.Warnings.Count, "after the row was made taller");
        Equal(1, first.Count, "the list of the first run");

        // Saving lays the document out too.
        row.Height = 20;
        doc.Save(new MemoryStream());
        Equal(Describe(first), Describe(doc.Warnings), "after saving to a stream");
        row.Height = null;
        doc.Save(new MemoryStream());
        Equal(0, doc.Warnings.Count, "after saving a document whose row has no exact height");
    }

    [Fact]
    public static void AWarningIsGivenOnceHoweverOftenTheLayoutIsRun()
    {
        // The number of pages in the text, a list of the headings and a reference to a page: each makes the
        // layout run again once the pages are known.
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph().AddText("Pages: ").AddPageCount();
        s.AddTableOfContents();
        s.AddParagraph().AddText("See page ").AddPageReference("last").AddText(".");
        TableRow Clipped(string name)
        {
            var row = s.AddTable().AddRow(name, "one\ntwo\nthree");
            row.Height = 20;
            return row;
        }
        var onFirst = Clipped("first");
        s.AddPageBreak();
        s.AddHeading("Second page");
        s.AddPageBreak();
        s.AddHeading("Third page").Bookmark = "last";
        var onThird = Clipped("third");
        var pages = Pages(doc);
        Equal(3, pages.Count, "pages");
        True(Runs(pages[0]).Any(run => run.Text == "Pages: 3"), "the number of pages was found, so the layout was run more than once");
        True(Runs(pages[0]).Any(run => run.Text == "3"), "and so was the page of the heading");

        Equal(2, doc.Warnings.Count, "warnings:\n" + Describe(doc.Warnings));
        True(ReferenceEquals(onFirst, doc.Warnings[0].Source) && ReferenceEquals(onThird, doc.Warnings[1].Source), "one for each row, in the order of the pages");
        Equal("1,3", string.Join(",", doc.Warnings.Select(w => w.PageNumber)), "pages of the warnings");
        Assert.Contains("on page 3", doc.Warnings[1].Message);
    }

    [Fact]
    public static void AWarningSaysWhereItsTableIsWhichRowItIsAndHowTheRowBegins()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        var rows = new Dictionary<string, TableRow>();
        // A header row, and beneath it a row of 20 points whose second cell holds four lines.
        void CutOff(Table t, string name, string text)
        {
            t.AddColumn(110); t.AddColumn(90);
            t.AddHeaderRow("Key", "Value");
            var row = t.AddRow(text, "one\ntwo\nthree\nfour");
            row.Height = 20;
            rows[name] = row;
        }
        CutOff(s.Header.AddTable(), "the header", "top");
        CutOff(s.Footer.AddTable(), "the footer", "bottom");
        CutOff(s.AddTextFrame(300, 300, 210).AddTable(), "a text frame", "box");
        var outer = s.AddTable();
        outer.AddColumn(220); outer.AddColumn();
        CutOff(outer.AddRow("outer")[1].AddTable(), "a cell of another table", "inner");
        CutOff(s.AddTable(), "the text of a section", "A row with\ttext that is longer than thirty characters");
        // A row that has no text: a picture that is taller than its row.
        var picture = s.AddTable().AddRow();
        picture.Height = 20;
        picture[0].AddImage(PdfImage.FromFile(Asset("logo.png")), width: 150);
        // The header and the footer are on every page; each of their rows is reported once, for the first page.
        s.AddPageBreak();
        s.AddParagraph("Second page");
        Equal(2, doc.Render().Pages.Count, "pages");

        Equal(6, doc.Warnings.Count, "warnings:\n" + Describe(doc.Warnings));
        True(doc.Warnings.All(w => w.Kind == LayoutWarningKind.ContentClipped && w.PageNumber == 1), "all of them for content that is cut off on page 1");
        string Message(TableRow row) => doc.Warnings.Single(w => ReferenceEquals(w.Source, row)).Message;
        const string rest = " has an exact height of 20 points and the content in column 2 is taller, so it was cut off at the bottom edge of its cell: a row height of 58.6 points shows all of it.";
        // The header row is row 1, so the row beneath it is row 2. The text of a row is that of its cells, one after another.
        Equal("Row 2 (header rows counted) of a table in the header on page 1, the row that begins \"top one two three four\"," + rest, Message(rows["the header"]), "in the header");
        Equal("Row 2 (header rows counted) of a table in the footer on page 1, the row that begins \"bottom one two three four\"," + rest, Message(rows["the footer"]), "in the footer");
        Equal("Row 2 (header rows counted) of a table in a text frame on page 1, the row that begins \"box one two three four\"," + rest, Message(rows["a text frame"]), "in a text frame");
        Equal("Row 2 (header rows counted) of a table in a cell of another table on page 1, the row that begins \"inner one two three four\"," + rest, Message(rows["a cell of another table"]), "in a cell");
        // A long text is given by its first 30 characters; a tab in it counts as a space. In its column it takes
        // more lines than the row has room for, so the content of both cells is cut off.
        Equal("Row 2 (header rows counted) of a table in the text of a section on page 1, the row that begins \"A row with text that is longer...\"," + rest.Replace("column 2", "columns 1 and 2"),
            Message(rows["the text of a section"]), "in the text");
        string noText = Message(picture);
        True(noText.StartsWith("Row 1 (header rows counted) of a table in the text of a section on page 1 has an exact height of 20 points and the content in column 1 is taller, so it was cut off", StringComparison.Ordinal),
            "a row without text is named without one: " + noText);
        True(doc.Warnings.All(w => w.Message.Count(c => c == '.') - Regex.Matches(w.Message, @"\d\.\d").Count - (w.Message.Contains("...") ? 3 : 0) == 1 && w.Message.EndsWith('.')),
            "each message is one sentence:\n" + Describe(doc.Warnings));
    }

    [Fact]
    public static void WhileThreadsRenderADocumentItsWarningsAreNeverMissingOrDifferent()
    {
        // A document that is finished may be rendered by several threads at once. Every render of it gives an
        // equal list, and a list is put in place whole when its render ends. So whoever reads Warnings after the
        // first render has ended sees the warnings of the document: never an empty list, never another one.
        var (doc, _, row) = TooTall();
        doc.Render();
        var expected = doc.Warnings;
        Equal(1, expected.Count, "the warnings of the document");

        // Each thread renders at least so many times, and goes on until the warnings have been read often enough
        // beside it. On a machine with few processors the thread that reads may get its first turn only when the
        // renders are nearly done: with a fixed number of renders the test then had 1 read to show, and failed.
        const int renderers = 4, rendersEach = 150, readsWanted = 500;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int running = renderers;
        long reads = 0;
        string? wrong = null;
        bool readerHasStopped = false;
        var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        using var start = new ManualResetEventSlim();
        var threads = new List<Thread>();
        for (int i = 0; i < renderers; i++)
            threads.Add(new Thread(() =>
            {
                try
                {
                    start.Wait();
                    for (int n = 0; n < rendersEach || (!Volatile.Read(ref readerHasStopped) && Interlocked.Read(ref reads) < readsWanted && clock.Elapsed < TimeSpan.FromSeconds(60)); n++) doc.Render();
                }
                catch (Exception e) { failures.Enqueue(e); }
                finally { Interlocked.Decrement(ref running); }
            }));
        threads.Add(new Thread(() =>
        {
            start.Wait();
            while (Volatile.Read(ref running) > 0 && wrong is null)
            {
                var seen = doc.Warnings;
                if (!seen.SequenceEqual(expected)) wrong = seen.Count == 0 ? "an empty list" : "another list:\n" + Describe(seen);
                Interlocked.Increment(ref reads);
            }
            // It stops at the first wrong list. The renders then have nothing to wait for.
            Volatile.Write(ref readerHasStopped, true);
        }));
        foreach (var thread in threads) thread.Start();
        start.Set();
        foreach (var thread in threads) thread.Join();

        True(failures.IsEmpty, "a render failed: " + failures.FirstOrDefault());
        True(wrong is null, $"while {renderers} threads rendered the document, read {reads} of its warnings was {wrong}");
        True(reads > 100, $"the warnings were read while the document was rendered ({reads} reads)");
        var last = doc.Warnings;
        True(!ReferenceEquals(expected, last), "each run has a list of its own");
        True(expected.SequenceEqual(last) && expected[0].Equals(last[0]) && expected[0].GetHashCode() == last[0].GetHashCode(),
            "the lists of two runs of the same document are equal");
        True(ReferenceEquals(row, last[0].Source), "and about the same row");
    }

    [Fact]
    public static void ARenderThatFailsLeavesNoWarnings()
    {
        var (doc, _, _) = TooTall();
        doc.Render();
        Equal(1, doc.Warnings.Count, "the warnings of the document");

        // Something that is no block where a block belongs stops the layout, after the row that is cut off.
        doc.Sections[0].Blocks.Add(null!);
        Assert.ThrowsAny<Exception>(() => doc.Render());
        Equal(0, doc.Warnings.Count, "the warnings after a render that failed: not those of the render before it");

        doc.Sections[0].Blocks.RemoveAt(doc.Sections[0].Blocks.Count - 1);
        doc.Render();
        Equal(1, doc.Warnings.Count, "the warnings of the render after that");
    }

    // ---- pages ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void ARowThatDoesNotFitAtTheEndOfAPageMovesToTheNextWhole(bool keepRowsTogether)
    {
        Document Build(bool exact)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            // 70 points are left on the first page: room for the first row, and for two lines of the second.
            s.AddSpacer(648 - 70);
            var t = s.AddTable();
            t.SpaceBefore = 0;
            t.AllowRowsToSplit = !keepRowsTogether;
            t.AddColumn(100); t.AddColumn();
            foreach (var (name, text, height) in new[] { ("first", "fits", 30.0), ("second", Numbered(5), 80.0), ("third", "x", 30.0) })
            {
                var row = t.AddRow(name, text);
                if (exact) row.Height = height; else row.MinHeight = height;
            }
            return doc;
        }
        var doc = Build(exact: true);
        var pages = Pages(doc);
        Equal(2, pages.Count, "pages");
        Equal("first fits", Texts(Runs(pages[0])), "the first page");
        Same(new PdfRect(Left, Top + 578, 100, 30), Boxes(pages[0])[0], "the first row");

        // Five lines and the padding are 71.25 points: they fit in the 80 of the row, which is whole on the second page.
        Equal("second Line0x Line1x Line2x Line3x Line4x third x", Texts(Runs(pages[1])), "the second page");
        var boxes = Boxes(pages[1]);
        Same(new PdfRect(Left, Top, 100, 80), boxes[0], "the second row");
        Same(new PdfRect(Left + 100, Top, 368, 80), boxes[1], "its second cell");
        Same(new PdfRect(Left, Top + 80, 100, 30), boxes[2], "the third row");
        Equal(0, Clips(pages[0]).Count + Clips(pages[1]).Count, "content that is cut off");
        Equal(0, doc.Warnings.Count, "warnings");

        // The control: a row with a least height of 80 is divided there when the table lets its rows be.
        var control = Pages(Build(exact: false));
        Equal(!keepRowsTogether, Runs(control[0]).Any(run => run.Text == "Line0x"), "a row with a least height starts on the first page");
        Equal(!keepRowsTogether, Runs(control[0]).Any(run => run.Text == "Line1x") && Runs(control[1]).Any(run => run.Text == "Line2x"), "and is divided between the pages");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AHeaderRowHasItsHeightOnEveryPageAndIsReportedOnce(bool tagged)
    {
        var doc = NewDocument(tagged);
        var s = doc.AddSection();
        var t = s.AddTable();
        t.AddColumn(100); t.AddColumn();
        // Three lines need 37.95 points beneath the padding, and the row is 30 high: the header is cut off.
        var header = t.AddHeaderRow("Key", "Value\nsecond line\nthird line");
        header.Height = 30;
        for (int i = 0; i < 40; i++) t.AddRow("k" + i, "v" + i).Height = 40;
        var pages = Pages(doc);

        // Beneath the header a page has room for 15 rows of 40 points: (648 - 30) / 40.
        Equal(3, pages.Count, "pages");
        int row = 0;
        for (int p = 0; p < 3; p++)
        {
            var runs = Runs(pages[p]);
            var boxes = Boxes(pages[p]);
            int rows = p < 2 ? 15 : 10;
            Equal((1 + rows) * 2, boxes.Count, $"cells on page {p + 1}");
            Same(new PdfRect(Left, Top, 100, 30), boxes[0], $"the header on page {p + 1}");
            Same(new PdfRect(Left + 100, Top, 368, 30), Assert.Single(Clips(pages[p])), $"what the header is cut off at on page {p + 1}");
            At(Left + 100 + Padding, Top + Padding + Baseline, runs.Single(run => run.Text == (tagged && p == 0 ? "Value " : "Value")));   // the space at the end of a tagged line
            for (int k = 0; k < rows; k++, row++)
            {
                Same(new PdfRect(Left, Top + 30 + k * 40, 100, 40), boxes[2 + 2 * k], $"row {row} on page {p + 1}");
                At(Left + Padding, Top + 30 + k * 40 + Padding + Baseline, runs.Single(run => run.Text == "k" + row));
            }
            True(boxes[^1].Y + boxes[^1].H <= Bottom + 0.01, "the last row ends above the bottom margin");
        }
        Equal(40, row, "rows drawn");

        var warning = Assert.Single(doc.Warnings);
        True(ReferenceEquals(header, warning.Source), "the warning is about the header row");
        Equal(1, warning.PageNumber, "the first page the header is on");
        Assert.Contains("Row 1 (header rows counted) of a table in the text of a section on page 1", warning.Message);

        if (!tagged) return;
        // On its first page the header row is content of the structure, cut off or not.
        Equal("/TH /TH", TagOfEachRun(pages[0])["Key"] + " " + TagOfEachRun(pages[0])["third line"], "the header cells on the first page");
        // Where it is repeated it is an artifact, also what is cut off. Runs() has checked that the artifact
        // and the saved state of the clip do not overlap.
        foreach (string page in pages.Skip(1))
        {
            var tags = TagOfEachRun(page);
            Equal("/Artifact /Artifact /Artifact", $"{tags["Key"]} {tags["Value"]} {tags["third line"]}", "the header cells on a later page");
            True(!page[..page.IndexOf("/TD", StringComparison.Ordinal)].Contains("MCID"), "nothing of the repeated header is content of the structure");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void ARowTallerThanAPageStartsOneAndRunsOverItsEnd(bool keepRowsTogether)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.AddParagraph("Intro");
        var t = s.AddTable();
        t.AllowRowsToSplit = !keepRowsTogether;
        var tall = t.AddRow("tall");
        tall.Height = 700;
        t.AddRow("next").Height = 30;
        var pages = Pages(doc);
        Equal(3, pages.Count, "pages");
        Equal("Intro", Texts(Runs(pages[0])), "the first page");

        // The body of a page is 648 points high. The row keeps its 700 and is not divided: it ends 52 points
        // beneath the bottom margin, which is still on the paper.
        Same(new PdfRect(Left, Top, 468, 700), Assert.Single(Boxes(pages[1])), "the row, on the second page");
        Equal("tall", Texts(Runs(pages[1])), "the second page");
        Same(new PdfRect(Left, Top, 468, 30), Assert.Single(Boxes(pages[2])), "the next row, at the top of the third page");

        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.RowTallerThanPage, warning.Kind, "kind");
        Equal(2, warning.PageNumber, "page");
        True(ReferenceEquals(tall, warning.Source), "the warning has the row");
        Equal("Row 1 (header rows counted) of a table in the text of a section on page 2, the row that begins \"tall\", " +
            "has an exact height of 700 points and the page has room for 648, so the row runs over the bottom margin: " +
            "a row with an exact height is not divided between pages. Give the row a smaller Height, or a MinHeight instead.", warning.Message, "message");

        // A row that just fits on a page has no warning.
        tall.Height = 648;
        Equal(3, Pages(doc).Count, "pages when the row is as high as the body of a page");
        Equal(0, doc.Warnings.Count, "warnings when the row is as high as the body of a page");
    }

    [Fact]
    public static void ARowTallerThanTheRoomBeneathTheHeaderRowsIsReportedWithThatRoom()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        var t = s.AddTable();
        t.AddHeaderRow("Header").Height = 30;
        // The row would fit on a page alone, but not beneath the header row, and its content does not fit either.
        var tall = t.AddRow(Numbered(60));
        tall.Height = 640;
        t.AddRow("next");
        var pages = Pages(doc);
        var boxes = Boxes(pages[^2]);
        Same(new PdfRect(Left, Top, 468, 30), boxes[0], "the header row");
        Same(new PdfRect(Left, Top + 30, 468, 640), boxes[1], "the row beneath it");
        Equal("Header next", Texts(Runs(pages[^1])), "the last page");

        Equal(2, doc.Warnings.Count, "warnings:\n" + Describe(doc.Warnings));
        Equal(LayoutWarningKind.RowTallerThanPage, doc.Warnings[0].Kind, "the first warning");
        Assert.Contains("has an exact height of 640 points and the page has room for 618", doc.Warnings[0].Message);
        Equal(LayoutWarningKind.ContentClipped, doc.Warnings[1].Kind, "the second warning");
        True(doc.Warnings.All(w => ReferenceEquals(tall, w.Source) && w.PageNumber == pages.Count - 1), "both are about the row, on its page");
    }

    // ---- cells that span rows -------------------------------------------------------------------------------

    /// <summary>Rows A and B joined by a cell of six lines in the first column, and a row C beneath them.</summary>
    private static (Document Doc, TableRow A, TableRow B) Spanned(double roomOnFirstPage = 648)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        if (roomOnFirstPage < 648) s.AddSpacer(648 - roomOnFirstPage);
        var t = s.AddTable();
        t.SpaceBefore = 0;
        t.AddColumn(100); t.AddColumn();
        var a = t.AddRow();
        a.AddCell(Numbered(6), rowSpan: 2);
        a.AddCell("a");
        var b = t.AddRow("b");
        t.AddRow("c", "d");
        return (doc, a, b);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void ACellAcrossAnExactRowAndAnotherMakesTheOtherRowTaller(bool exactFirst)
    {
        var (doc, a, b) = Spanned();
        (exactFirst ? a : b).Height = 20;
        string content = OnePage(doc);

        // The cell needs six lines and the padding. The row with the exact height keeps its 20 points, and the
        // other takes the rest, whichever of the two it is.
        double need = 6 * LineHeight + 2 * Padding, first = exactFirst ? 20 : need - 20;
        var boxes = Boxes(content);
        Equal(5, boxes.Count, "cells");
        Same(new PdfRect(Left, Top, 100, need), boxes[0], "the cell across both rows");
        Same(new PdfRect(Left + 100, Top, 368, first), boxes[1], "the first row");
        Same(new PdfRect(Left + 100, Top + first, 368, need - first), boxes[2], "the second row");
        Same(new PdfRect(Left, Top + need, 100, LineHeight + 2 * Padding), boxes[3], "the row beneath");
        At(Left + Padding, Top + Padding + 5 * LineHeight + Baseline, RunOf(content, "Line5x"));
        At(Left + 100 + Padding, Top + first + Padding + Baseline, RunOf(content, "b"));
        Equal(0, Clips(content).Count, "content that is cut off");
        Equal(0, doc.Warnings.Count, "warnings");
    }

    [Fact]
    public static void ACellAcrossTwoExactRowsIsCutOffAtTheirHeightTogether()
    {
        var (doc, a, b) = Spanned();
        a.Height = 20;
        b.Height = 25;
        string content = OnePage(doc);
        var boxes = Boxes(content);
        var cell = new PdfRect(Left, Top, 100, 45);
        Same(cell, boxes[0], "the cell across both rows");
        Same(new PdfRect(Left + 100, Top, 368, 20), boxes[1], "the first row");
        Same(new PdfRect(Left + 100, Top + 20, 368, 25), boxes[2], "the second row");
        Same(new PdfRect(Left, Top + 45, 100, LineHeight + 2 * Padding), boxes[3], "the row beneath");
        Same(cell, Assert.Single(Clips(content)), "the rectangle the content is cut off at");
        var runs = Runs(content);
        for (int i = 0; i < 6; i++) Same(cell, runs.Single(run => run.Text == $"Line{i}x").Clip ?? default, $"what line {i} is cut off at");
        True(runs.Where(run => !run.Text.StartsWith("Line", StringComparison.Ordinal)).All(run => run.Clip is null), "nothing else is cut off");

        // The warning is about the row the cell starts in. That row would need the 38.9 points that are missing.
        var warning = Assert.Single(doc.Warnings);
        True(ReferenceEquals(a, warning.Source), "the row the cell starts in");
        Assert.Contains("Row 1 (header rows counted) of a table in the text of a section on page 1", warning.Message);
        Assert.Contains("has an exact height of 20 points and the content in column 1 is taller", warning.Message);
        Assert.Contains("a row height of 58.9 points shows all of it.", warning.Message);
        a.Height = 58.9;
        doc.Render();
        Equal(0, doc.Warnings.Count, "warnings at the height the warning named");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void RowsJoinedByACellStayOnOnePage(bool keepRowsTogether)
    {
        // 40 points are left on the first page. The first row is 20 high and would fit there; the two together
        // are 45 and do not.
        var (doc, a, b) = Spanned(roomOnFirstPage: 40);
        doc.Sections[0].Blocks.OfType<Table>().Single().AllowRowsToSplit = !keepRowsTogether;
        a.Height = 20;
        b.Height = 25;
        var pages = Pages(doc);
        Equal(2, pages.Count, "pages");
        Equal(0, Runs(pages[0]).Count + Boxes(pages[0]).Count, "what is drawn on the first page");
        var boxes = Boxes(pages[1]);
        Same(new PdfRect(Left, Top, 100, 45), boxes[0], "the cell across both rows");
        Same(new PdfRect(Left + 100, Top + 20, 368, 25), boxes[2], "the second row");
        Same(new PdfRect(Left, Top + 45, 100, LineHeight + 2 * Padding), boxes[3], "the row beneath");
        Equal(2, Assert.Single(doc.Warnings).PageNumber, "the page of the warning");
    }

    /// <summary>Eight rows of 300 points. The first cell of the second row spans three rows: 900 points, more than a page has.</summary>
    private static (Document Doc, Table Table) SpanTallerThanAPage(Func<int, bool> exact, bool keepRowsTogether = true)
    {
        var doc = NewDocument();
        var t = doc.AddSection().AddTable();
        t.AllowRowsToSplit = !keepRowsTogether;
        t.AddColumn(100); t.AddColumn();
        for (int r = 1; r <= 8; r++)
        {
            var row = t.AddRow();
            if (r == 2) row.AddCell("span", rowSpan: 3);
            else if (r is not (3 or 4)) row.AddCell("a" + r);
            row.AddCell("b" + r);
            if (exact(r)) row.Height = 300; else row.MinHeight = 300;
        }
        return (doc, t);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void ACellAcrossExactRowsThatAreTallerThanAPageIsDividedBetweenThem(bool keepRowsTogether)
    {
        var (doc, _) = SpanTallerThanAPage(_ => true, keepRowsTogether);
        var pages = Pages(doc);

        // The rows are placed as rows are: two on a page of 648 points, every one whole and of its height.
        Equal(4, pages.Count, "pages");
        foreach (string page in pages)
        {
            var second = Boxes(page).Where(box => Math.Abs(box.X - (Left + 100)) < 0.01).ToList();
            Equal(2, second.Count, "rows on a page");
            True(second.All(box => Math.Abs(box.H - 300) < 0.01), "the height of each row");
            Near(Top, second[0].Y, "the top of the first row on a page");
            Near(Top + 300, second[1].Y, "the top of the second row on a page");
        }
        // The cell that spans rows 2, 3 and 4 is divided between rows 2 and 3: a part of 300 points with row 2,
        // the second row of page 1, and one of 600 with rows 3 and 4 on page 2. Nothing runs over the margin.
        var start = Boxes(pages[0]).Single(box => Math.Abs(box.X - Left) < 0.01 && Math.Abs(box.Y - (Top + 300)) < 0.01);
        Near(300, start.H, "the height of the first part of the cell");
        var rest = Boxes(pages[1]).Single(box => Math.Abs(box.X - Left) < 0.01);
        Near(Top, rest.Y, "the top of the part on page 2");
        Near(600, rest.H, "its height");
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void ACellThatRunsOverThePageIsReportedOnlyWhereItsRowsAreNotDivided()
    {
        // Rows joined by a cell are divided between pages, whether they have an exact height or not.
        foreach (bool anyExact in new[] { true, false })
        {
            var (mixed, _) = SpanTallerThanAPage(r => anyExact && r == 4);
            mixed.Render();
            Equal(0, mixed.Warnings.Count, "warnings:\n" + Describe(mixed.Warnings));
        }

        // Header rows joined by a cell are repeated at the top of each page, not divided: taller than a page, the
        // cell runs over the bottom margin, and that is reported.
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var t = doc.AddSection().AddTable();
        t.AddColumn();
        t.AddColumn();
        var header = t.AddHeaderRow();
        header.AddCell("head", rowSpan: 2);
        header.AddCell("h1");
        header.MinHeight = 400;
        t.AddHeaderRow("h2").MinHeight = 400;
        t.AddRow("body", "b1");
        doc.Render();
        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.SpanTallerThanPage, warning.Kind, "kind");
        True(ReferenceEquals(t.Rows[0], warning.Source), "the row the cell starts in");
        Equal("The cell in column 1 of row 1 (header rows counted) of a table in the text of a section on page 1, the row that begins \"head h1\", " +
            "spans 2 rows that are 800 points high together and the page has room for 648, so the cell runs over the bottom margin: " +
            "rows joined by a cell are divided between pages, but not rows that are repeated at the top of each page, and nothing is divided on a page whose margins leave no room.",
            warning.Message, "message");

        // Rows joined by a cell that fit on a page move to the next one together, and nothing is reported.
        var (fits, _, _) = Spanned();
        fits.Render();
        Equal(0, fits.Warnings.Count, "warnings when the rows fit on one page:\n" + Describe(fits.Warnings));
    }

    // ---- tagged output --------------------------------------------------------------------------------------

    private static List<string> Structure(PdfDocument pdf)
    {
        var types = new List<string>();
        void Walk(PdfDictionary element)
        {
            types.Add(element.GetName("S")!);
            if (element.Get("K") is not PdfArray kids) return;
            foreach (var kid in kids.Items)
                if (kid.Resolve() is PdfDictionary child && child.ContainsKey("S") && child.GetName("Type") is not ("MCR" or "OBJR")) Walk(child);
        }
        Walk((PdfDictionary)pdf.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0]);
        return types;
    }

    /// <summary>The marked content each run of text is in: "/TD", "/Artifact" and so on.</summary>
    private static Dictionary<string, string> TagOfEachRun(string content)
    {
        var result = new Dictionary<string, string>();
        string tag = "";
        foreach (string line in content.Split('\n'))
        {
            if (line.EndsWith(" BDC", StringComparison.Ordinal) || line.EndsWith(" BMC", StringComparison.Ordinal)) tag = line[..line.IndexOf(' ')];
            else if (line == "EMC") tag = "";
            else foreach (Match m in TextRun.Matches(line)) result[m.Groups[3].Value] = tag;
        }
        return result;
    }

    [Fact]
    public static void InTaggedOutputTextThatIsCutOffIsStillContentOfItsCellAndTheStructureIsTheSame()
    {
        Document Build(bool exact)
        {
            var doc = NewDocument(tagged: true);
            var s = doc.AddSection();
            s.AddParagraph("Intro");
            var t = s.AddTable();
            t.AddColumn(150); t.AddColumn();
            var rows = new List<TableRow> { t.AddHeaderRow("Key", "Head0\nHead1\nHead2") };
            // One paragraph in a cell is content of the cell itself; several are paragraphs inside it.
            rows.Add(t.AddRow("plain", "one\ntwo\nthree\nfour"));
            var several = t.AddRow("several");
            rows.Add(several);
            var cell = several.AddCell();
            cell.AddParagraph("First paragraph");
            cell.AddParagraph().AddText("Second, with ").AddLink("a link", "https://example.org/").AddText(" in it");
            cell.AddParagraph("Third paragraph");
            cell.AddParagraph("Fourth paragraph");
            rows.Add(t.AddRow("empty"));
            t.AddRow("below", "b");
            if (exact) foreach (var row in rows) row.Height = 26;
            s.AddParagraph("After");
            return doc;
        }
        var withExact = Build(true);
        var pdf = RoundTrip(withExact.Render());
        var other = RoundTrip(Build(false).Render());
        Equal(3, withExact.Warnings.Count, "rows that are cut off:\n" + Describe(withExact.Warnings));

        // The structure is that of the document whose rows are as tall as their content.
        Equal("Document,P,Table,TR,TH,TH,TR,TD,TD,TR,TD,TD,P,P,Link,P,P,TR,TD,TD,TR,TD,TD,P", string.Join(",", Structure(pdf)), "structure");
        Equal(string.Join(",", Structure(other)), string.Join(",", Structure(pdf)), "structure, against the rows without an exact height");
        string content = ContentOf(pdf.Pages.Single()), otherContent = ContentOf(other.Pages.Single());
        Equal(Regex.Matches(otherContent, @"/MCID \d+").Count, Regex.Matches(content, @"/MCID \d+").Count, "pieces of marked content");
        Equal(Regex.Matches(content, @"B[DM]C\n").Count, Regex.Matches(content, @"EMC\n").Count, "marked content that is opened and closed");

        // Runs() checks that no marked content starts inside a saved state and ends outside it, or the other way round.
        var runs = Runs(content);
        Equal(3, Clips(content).Count, "cells whose content is cut off");
        var tags = TagOfEachRun(content);
        // Text beneath the edge of its cell is written all the same, as content of its cell or of its paragraph.
        // "three" is not the last line of its paragraph, so it ends with a space (NUXPDF-204).
        foreach (string cut in new[] { "Head2", "three ", "four", "Third paragraph", "Fourth paragraph", " in it" })
            True(runs.Single(run => run.Text == cut).Clip is not null, $"\"{cut}\" is cut off");
        Equal("/TH", tags["Head2"], "the header cell");
        Equal("/TD", tags["four"], "the cell with one paragraph");
        Equal("/P", tags["Fourth paragraph"], "a paragraph of the cell with several");
        Equal("/Link", tags["a link"], "the link");
        True(tags.Where(tag => tag.Key != "").All(tag => tag.Value is "/P" or "/TD" or "/TH" or "/Link"), "all text is content of the structure");
        // The lines of the cells stay artifacts, outside the saved states.
        Equal(Regex.Matches(otherContent, "/Artifact BMC").Count, Regex.Matches(content, "/Artifact BMC").Count, "artifacts");

        withExact.Tagged = false;
        string untagged = ContentOf(RoundTrip(withExact.Render()).Pages.Single());
        True(!untagged.Contains("BMC") && !untagged.Contains("BDC") && !untagged.Contains("EMC"), "nothing is marked when the document is not tagged");
        Equal(3, Clips(untagged).Count, "cells whose content is cut off when the document is not tagged");
    }

    [Fact]
    public static void AnIndependentReaderFindsTheTextThatIsCutOff()
    {
        var (doc, _, _) = TooTall(tagged: true);
        byte[] pdf = doc.Render().ToArray();
        Equal(1, doc.Warnings.Count, "warnings");
        // "three" and "four" are beneath the edge of their cell: not shown, and still text of the file.
        Equal("above a short one two three four below b After", IndependentReader.TextOf(pdf));
    }

    // ---- RTF ------------------------------------------------------------------------------------------------

    [Fact]
    public static void RtfWritesAnExactHeightAndALeastHeightDifferently()
    {
        var doc = NewDocument();
        var t = doc.AddSection().AddTable();
        t.AddRow("auto");
        t.AddRow("least").MinHeight = 30;
        t.AddRow("exact").Height = 24.3;
        var both = t.AddRow("both");
        both.MinHeight = 50;
        both.Height = 18;
        t.AddRow("unusable").Height = -3;
        string rtf = doc.ToRtf();

        // A row is "\trowd ... \row". Its height is in twentieths of a point; a negative one is exact.
        var rows = Regex.Matches(rtf, @"\\trowd.*?\\row\b", RegexOptions.Singleline).Select(m => m.Value).ToList();
        Equal(5, rows.Count, "rows");
        string[] expected = ["", "\\trrh600", "\\trrh-486", "\\trrh-360", ""];
        for (int i = 0; i < 5; i++)
            Equal(expected[i], string.Concat(Regex.Matches(rows[i], @"\\trrh-?\d+").Select(m => m.Value)), $"the height of row {i + 1}");
    }

    [Fact]
    public static void RtfWritesAnExactHeightTheSameUnderEveryCulture()
    {
        // The exact height is the one negative number of a row. Swedish, Norwegian and Finnish write the minus
        // sign as U+2212, which a word processor does not read as one: the row would have a least height.
        static string Produce()
        {
            var doc = NewDocument();
            var t = doc.AddSection().AddTable();
            t.AddRow("exact").Height = 24.3;
            t.AddRow("least").MinHeight = 30.5;
            return doc.ToRtf();
        }
        var saved = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            string expected = Produce();
            True(expected.Contains("\\trrh-486\n") && expected.Contains("\\trrh610\n"), "the two heights, the exact one with an ASCII minus sign");
            foreach (var name in new[] { "sv-SE", "nb-NO", "fi-FI", "de-DE", "fr-FR", "tr-TR", "ar-SA", "fa-IR" })
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(name);
                string rtf = Produce();
                True(rtf.All(c => c < 128), "output is pure ASCII under " + name);
                Equal(expected, rtf, "culture " + name);
            }
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = saved; }
    }

    // ---- which height is used -------------------------------------------------------------------------------

    [Theory]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(double.PositiveInfinity)]
    public static void AHeightThatCannotBeUsedCountsAsNoHeight(double height)
    {
        Document Build(double? exact)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            var t = s.AddTable();
            var row = t.AddRow("one\ntwo", "x");
            row.MinHeight = 50;
            row.Height = exact;
            t.AddRow("below");
            return doc;
        }
        var doc = Build(height);
        Equal(OnePage(Build(null)), OnePage(doc), "the page content");
        Equal(0, doc.Warnings.Count, "warnings");
        Equal(Build(null).ToRtf(), doc.ToRtf(), "the RTF");
        // The least height is used again: the row is 50 points high.
        Same(new PdfRect(Left, Top, 234, 50), Boxes(OnePage(doc))[0], "the row");
    }

    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    public static void TheExactHeightWinsOverTheLeastHeight(double least)
    {
        var doc = NewDocument();
        var t = doc.AddSection().AddTable();
        var row = t.AddRow("one", "x");
        row.Height = 40;
        row.MinHeight = least;
        t.AddRow("below");
        string content = OnePage(doc);
        Same(new PdfRect(Left, Top, 234, 40), Boxes(content)[0], "the row");
        At(Left + Padding, Top + 40 + Padding + Baseline, RunOf(content, "below"));
        row.MinHeight = 0;
        Equal(content, OnePage(doc), "the page content without a least height");
    }

    [Fact]
    public static void TheLayoutGivesARowItsExactHeightAndNeverDividesIt()
    {
        var plain = new ResolvedStyle(PdfFontFamily.Helvetica, 11, PdfColor.Black, false, false, false);
        foreach (bool keep in new[] { true, false })
        {
            var t = new Table { AllowRowsToSplit = !keep };
            t.AddRow(Numbered(8)).Height = 30;
            t.AddRow(Numbered(8));
            var rows = LayoutEngine.LayoutBlock(t, 200, new LayoutContext(), plain, null, null).OfType<RowFragment>().ToList();
            Near(30, rows[0].Height, "the height of the row");
            True(!rows[0].CanSplit && rows[0].Split(20) is null, "a row with an exact height is not divided");
            Near(30, rows[0].MinimumHeight, "the room it needs to start on a page is its height");
            True(rows[0].Cells[0].TooTall && rows[0].Cells[0].Clipped, "its content is cut off");
            // The control: the row without one is divided where the table lets its rows be.
            True(rows[1].CanSplit && rows[1].Split(60) is not null, "a row without an exact height can be divided");
            Equal(!keep, rows[1].MinimumHeight < rows[1].Height, "and may start where a part of it fits when rows need not be kept together");
            True(!rows[1].Cells[0].TooTall && !rows[1].Cells[0].Clipped, "its content is not cut off");
        }
    }

    // ---- anything at all ------------------------------------------------------------------------------------

    private static IEnumerable<Table> TablesIn(IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
        {
            if (block is TextFrame frame) foreach (var inner in TablesIn(frame.Content.Blocks)) yield return inner;
            if (block is not Table table) continue;
            yield return table;
            foreach (var cell in table.Rows.SelectMany(row => row.Cells))
                foreach (var inner in TablesIn(cell.Blocks)) yield return inner;
        }
    }

    /// <summary>
    /// The documents of <see cref="LayoutTests.RandomLayout"/>, with an exact height of any size on many rows: in the
    /// text, in headers and footers, in cells of other tables, in frames, and where cells span rows. The classes
    /// below it divide the documents.
    /// </summary>
    public abstract class RandomRowHeights
    {
        // What all the documents may take on the wall clock together, only so that the test ends.
        private const int HangMinutes = 20;

        private static readonly PdfImage Image = PdfImage.FromFile(Asset("logo.png"));
        private static readonly Random Numbers = new(424242), Heights = new(39);
        private static readonly LayoutCost Cost = new();
        private static readonly DateTime HangGuard = DateTime.UtcNow.AddMinutes(HangMinutes);
        private static readonly SharedDocuments<Document> Documents = new(LongRun.Cases(24), _ => WithExactRows(), LaysOut, Together);
        private static int s_exactRows, s_seenInResult, s_warnings, s_again;

        [Fact]
        public Task RandomDocumentsWithExactRowHeightsAlwaysLayOut() => Documents.Work();

        private static Document WithExactRows()
        {
            var doc = RandomDocuments.Create(Numbers, Image);
            // A table in every header, so that rows with an exact height are drawn as page furniture too.
            foreach (var section in doc.Sections) section.Header.AddTable().AddRow("In the header\nof every page", "x");
            foreach (var section in doc.Sections)
                foreach (var table in TablesIn(section.Blocks).Concat(TablesIn(section.Header.Blocks)).Concat(TablesIn(section.Footer.Blocks)))
                    foreach (var row in table.Rows)
                    {
                        if (Heights.Next(3) == 0) continue;
                        row.Height = Heights.Next(10) == 0 ? Heights.Next(-5, 1500) : 1 + Heights.Next(60) + Heights.NextDouble();
                        // Only a row whose height was taken counts: a height of zero or less is no height at all.
                        if (row.Height > 0) s_exactRows++;
                    }
            return RandomDocuments.LeaveOutFurnitureWithoutRoom(doc);
        }

        private static async Task LaysOut(int i, Document doc)
        {
            // The wall clock only guards against a layout that never ends, over all the documents together.
            var left = HangGuard - DateTime.UtcNow;
            var pdf = await Cost.LayOut(doc, i, left > TimeSpan.Zero ? left : TimeSpan.Zero, $" within the {HangMinutes} minutes all the documents may take");
            // Runs() fails when saved states and marked content are not closed in the order they were opened.
            foreach (var page in pdf.Pages) _ = Runs(ContentOf(page));

            // The columns of these tables have widths of any size: that they were made narrower is said of the table.
            True(doc.Warnings.All(w => (w.Kind is LayoutWarningKind.TableMadeNarrower or LayoutWarningKind.ColumnWithoutRoom or LayoutWarningKind.ColumnTooNarrow) == w.Source is Table), $"a warning of document {i} about a width is about a table, and no other is");
            // The frames have heights of any size too: that one is too small is said of the frame, once, and only of one with a height. They have any place as well, also off the paper.
            var frames = doc.Warnings.Where(w => w.Kind == LayoutWarningKind.TextFrameTooSmall || w.Source is TextFrame).ToList();
            True(frames.All(w => w is { Kind: LayoutWarningKind.TextFrameTooSmall, Source: TextFrame { Height: not null } } or { Kind: LayoutWarningKind.ContentClipped, Source: TextFrame } && w.PageNumber >= 1 && w.PageNumber <= pdf.Pages.Count && w.Message.Contains(" on page " + w.PageNumber)), $"the warnings of document {i} about a frame name one with a height and its page");
            Equal(frames.Count, frames.Select(w => (w.Source, w.Kind)).Distinct().Count(), $"document {i}: one warning for a frame and a kind");
            Equal(string.Join(",", frames.Select(w => w.PageNumber).Order()), string.Join(",", frames.Select(w => w.PageNumber)), $"document {i}: the warnings about frames are in the order of the pages");
            // A header that reaches so low that what starts a page beneath it is drawn over it is a matter of the section.
            var given = doc.Warnings.Where(w => w.Source is not (Table or Section or TextFrame)).ToList();
            Interlocked.Add(ref s_warnings, given.Count);
            // A row without an exact height is named where text of it is beneath the paper, and one that spans join.
            static bool beneathThePaper(LayoutWarning w) => w.Kind == LayoutWarningKind.RowTallerThanPage && w.Message.Contains(" has text beneath the bottom edge of the paper: ");
            // A warning that names a row with an exact height shows that the height was used in the layout.
            Interlocked.Add(ref s_seenInResult, given.Select(w => w.Source).OfType<TableRow>().Where(row => row.Height > 0).Distinct().Count());
            True(given.All(w => w.PageNumber >= 1 && w.PageNumber <= pdf.Pages.Count && w.Source is TableRow source && (source.Height > 0 || w.Kind == LayoutWarningKind.SpanTallerThanPage || beneathThePaper(w)) && w.Message.Contains(" on page " + w.PageNumber)), $"the warnings of document {i} name a row and a page");
            Equal(given.Count, given.Select(w => (w.Source, w.Kind)).Distinct().Count(), $"document {i}: one warning for a row and a kind");
            Equal(string.Join(",", given.Select(w => w.PageNumber).Order()), string.Join(",", given.Select(w => w.PageNumber)), $"document {i}: the warnings are in the order of the pages");
            _ = doc.ToRtf();
            // The shorter documents are laid out a second time; the long ones would take the test too long.
            if (pdf.Pages.Count > 100) return;
            doc.Render();
            Equal(Describe(given), Describe(doc.Warnings.Where(w => w.Source is not (Table or Section or TextFrame)).ToList()), $"document {i} gives the same warnings again");
            Equal(Describe(frames), Describe(doc.Warnings.Where(w => w.Source is TextFrame).ToList()), $"document {i} gives the same warnings about frames again");
            Interlocked.Increment(ref s_again);
        }

        private static void Together(int laidOut)
        {
            Cost.CheckTotal();
            Equal(LongRun.Cases(24), laidOut, "documents laid out");
            if (!LongRun.Quick) Equal(24, laidOut, "documents laid out in a full run");
            // A quick run lays out three of the documents, which is too few to promise these numbers.
            True(LongRun.Quick ? s_exactRows >= 100 && s_seenInResult >= 50 : s_exactRows > 300 && s_seenInResult > 0 && s_warnings > 50 && s_again >= 5,
                $"the documents have rows with an exact height ({s_exactRows}), found in the result in {s_seenInResult} warnings that name them, and content that is cut off ({s_warnings} warnings), and some were laid out twice ({s_again})");
        }
    }

    public sealed class RandomRowHeights1 : RandomRowHeights;
    public sealed class RandomRowHeights2 : RandomRowHeights;
    public sealed class RandomRowHeights3 : RandomRowHeights;
    public sealed class RandomRowHeights4 : RandomRowHeights;

    [Theory]
    [InlineData("Section 2 of the document")]
    [InlineData("Block 2 of a section, a cell")]
    [InlineData("Row 2 of a table")]
    [InlineData("Column 1 of a table")]
    [InlineData("Tab stop 1 of a paragraph")]
    [InlineData("Cell 2 of row 1 of a table")]
    public static void ANullInAListIsRefusedWithItsPlace(string message)
    {
        // NUXPDF-140: a NullReferenceException came from inside the layout.
        var doc = new Document();
        var section = doc.AddSection();
        var table = section.AddTable();
        table.AddRow("one");
        if (message[0] == 'S') doc.Sections.Add(null!);
        else if (message[0] == 'B') section.Blocks.Add(null!);
        else if (message[0] == 'T') section.AddParagraph("x").TabStops.Add(null!);
        else if (message.StartsWith("Column", StringComparison.Ordinal)) table.Columns.Add(null!);
        else if (message[0] == 'R') table.Rows.Add(null!);
        else table.Rows[0].Cells.Add(null!);
        Assert.StartsWith(message, Assert.Throws<InvalidOperationException>(() => doc.Render()).Message);
        Assert.StartsWith(message, Assert.Throws<InvalidOperationException>(() => doc.ToRtf()).Message);
    }
}

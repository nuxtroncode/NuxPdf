using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>Lines over bars, targets, areas and rings (NUXPDF-232). Values are read from the drawing with a scale made from the numbers on the axis.</summary>
public static class ChartMoreTests
{
    private sealed record Row(object? Label, double? A, double? B = null, double? C = null);

    private static readonly PdfColor Blue = InFile("#2864BB"), Orange = InFile("#D38000"), Purple = InFile("#5F237D"), GridLine = InFile("#DEDEDE");
    private static PdfColor InFile(string hex) => PdfColor.FromHex(hex) is var c ? new PdfColor(Math.Round(c.R, 4), Math.Round(c.G, 4), Math.Round(c.B, 4)) : default;
    private static bool Same(PdfColor a, PdfColor b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 0.001;
    private static bool IsLight(PdfColor c, PdfColor of) => Same(c, new PdfColor(1 - (1 - of.R) * 0.3, 1 - (1 - of.G) * 0.3, 1 - (1 - of.B) * 0.3));

    private static Row[] Rows(params double?[] values) => [.. values.Select((value, i) => new Row(((char)('A' + i)).ToString(), value))];

    private static (PageContent Page, string Said, PdfPage Paper) Show(Chart chart, double width = 400, double height = 240)
    {
        var pdf = new PdfDocument();
        pdf.AddPage().Graphics.DrawChart(chart, 50, 50, width, height);
        string said = string.Join("|", pdf.Warnings.Select(warning => warning.Message));
        var paper = RoundTrip(pdf).Pages[0];
        return (PageContent.WithoutCircles(paper), said, paper);
    }

    private static string Texts(PageContent page) => string.Join("|", page.Texts.Select(text => text.Value));

    private static string Says(Action<Section> add)
    {
        var doc = new Document();
        add(doc.AddSection());
        var pdf = RoundTrip(doc.Render());
        string? Find(PdfDictionary element)
        {
            if (element.GetName("S") == "Figure") return (element.Get("Alt")?.Resolve() as PdfString)?.ToText();
            var kids = element.Get("K")?.Resolve();
            foreach (var kid in kids is PdfArray list ? list.Items.Select(item => item.Resolve()) : [kids!]) if (kid is PdfDictionary child && Find(child) is { } found) return found;
            return null;
        }
        return Find(pdf.Catalog.GetDict("StructTreeRoot")!)!;
    }

    /// <summary>What a height on the page is worth, from the lines of the axis and the numbers beside them.</summary>
    internal static Func<double, double> Scale(PageContent page)
    {
        var ticks = new List<(double Y, double Value)>();
        foreach (var line in page.Lines.Where(line => line.IsHorizontal && Same(line.Color, GridLine)))
            foreach (var text in page.Texts)
                if (text.Right < line.X1 && Math.Abs(text.Y - text.Size * 0.36 - line.Y1) < 0.05 && double.TryParse(text.Value, NumberStyles.Any, CultureInfo.GetCultureInfo("en-US"), out double value)) ticks.Add((line.Y1, value));
        var (low, high) = (ticks.MinBy(tick => tick.Value), ticks.MaxBy(tick => tick.Value));
        True(high.Value > low.Value, "an axis with two numbers");
        return y => low.Value + (y - low.Y) / (high.Y - low.Y) * (high.Value - low.Value);
    }

    /// <summary>The ends of the pieces of a line, from left to right, as the values they stand for.</summary>
    private static double[] ValuesOf(PageContent page, PdfColor color)
    {
        var scale = Scale(page);
        var ends = page.Lines.Where(line => Same(line.Color, color) && line.Length > 16.5).SelectMany(line => new[] { (line.X1, line.Y1), (line.X2, line.Y2) });
        return [.. ends.DistinctBy(end => Math.Round(end.Item1, 1)).OrderBy(end => end.Item1).Select(end => Math.Round(scale(end.Item2), 1))];
    }

    // ---- a line over bars -------------------------------------------------------------------------------------------

    [Fact]
    public static void ALineOverBarsIsOnTheirAxisAndThroughTheirMiddles()
    {
        Row[] rows = [new("A", 10, 20), new("B", 30, 55), new("C", 20, -15)];
        var (page, said, _) = Show(Chart.Bar("Sales", rows, r => r.Label, r => r.A).AddLine("Plan", r => r.B));
        Equal("", said);
        var scale = Scale(page);
        var bars = page.Fills.Where(fill => Same(fill.Color, Blue)).ToList();
        Equal(3, bars.Count);
        for (int i = 0; i < 3; i++) Near(rows[i].A!.Value, scale(bars[i].Area.Y), "a bar");
        True(ValuesOf(page, Orange).SequenceEqual([20, 55, -15]), string.Join(" ", ValuesOf(page, Orange)));
        var xs = page.Lines.Where(line => Same(line.Color, Orange) && line.Length > 16.5).SelectMany(line => new[] { line.X1, line.X2 }).Distinct().Order().ToList();
        for (int i = 0; i < 3; i++) Near(bars[i].Area.X + bars[i].Area.Width / 2, xs[i], "the middle of the bar");
        True(Texts(page).StartsWith("Sales|Plan|"), "the bars are what the title says: " + Texts(page));
        int lastBar = page.InOrder.FindLastIndex(one => one is PageContent.Fill fill && Same(fill.Color, Blue));
        True(page.InOrder.FindIndex(one => one is PageContent.Line line && Same(line.Color, Orange) && line.Length > 16.5) > lastBar, "over the bars");
        True(page.Lines.Exists(line => line.Color == PdfColor.White && line.Width > 2.5), "with a white edge");
    }

    [Fact]
    public static void BarsThatMuchLargerValuesMakeTooSmallToBeSeenHaveAWarning()
    {
        Row[] small = [new("A", 1, 100), new("B", 2, 200), new("C", 3, 300)];
        Chart<Row> Bars(Row[] rows) => Chart.Bar("Sales", rows, r => r.Label, r => r.A);
        Chart Two(Row[] rows, bool stacked, bool? horizontal = null)
        {
            var chart = Chart.Bar("Sales", rows, r => r.Label).AddSeries("New", r => r.A).AddSeries("Old", r => r.B);
            (chart.Stacked, chart.Horizontal) = (stacked, horizontal);
            return chart;
        }
        const string its = "Page 1: The chart \"Sales\": its bars are too small to be seen beside the much larger values of \"Plan\". ", ofNew = "the bars of \"New\" are too small to be seen beside the much larger values of \"Old\"";
        string Said(Chart chart, double height = 240) => Show(chart, height: height).Said;

        Assert.StartsWith(its, Said(Bars(small).AddLine("Plan", r => r.B)), StringComparison.Ordinal);
        Assert.StartsWith(its, Said(Bars(small).AddLine("Plan", r => -r.B)), StringComparison.Ordinal);
        Assert.StartsWith(its, Said(Bars(small).AddTarget("Plan", 300)), StringComparison.Ordinal);
        Assert.StartsWith(its, Said(Bars(small).AddLine("Plan", r => r.B), 40), StringComparison.Ordinal);
        Assert.StartsWith(its, Said(Bars([new("A", 1, 300)]).AddLine("Plan", r => r.B)), StringComparison.Ordinal);
        Assert.StartsWith(its, Said(Bars([new("A", 1, double.MaxValue), new("B", 1, -double.MaxValue)]).AddLine("Plan", r => r.B)), StringComparison.Ordinal);
        foreach (bool horizontal in new[] { false, true }) Assert.Contains(ofNew, Said(Two([new("A", 1, 900), new("B", 2, 800)], true, horizontal)), StringComparison.Ordinal);
        var doc = new Document();
        doc.AddSection().AddBarChart("Sales", small, r => r.Label, r => r.A).AddLine("Plan", r => r.B);
        doc.Render();
        Equal(LayoutWarningKind.ChartIncomplete, Assert.Single(doc.Warnings).Kind);

        // One small bar beside large ones, bars of 0, values that stand on their bars, a range that was asked for, a chart of few points, and a stack of very many parts.
        Equal("", Said(Bars([new("A", 1, 250), new("B", 200, 250), new("C", 300, 250)]).AddLine("Plan", r => r.B)));
        Equal("", Said(Two([new("A", 0, 900), new("B", 2, 800)], true)));
        Equal("", Said(Two([new("A", 1, 900)], true)));
        Equal("", Said(Bars([new("A", 0, 100), new("B", 0, 200)]).AddLine("Plan", r => r.B)));
        Equal("", Said(Two([new("A", 1, 900), new("B", 2, 800)], false)));
        var ranged = Bars(small).AddLine("Plan", r => r.A);
        ranged.ValueRange = (0, 1000);
        Equal("", Said(ranged));
        Equal("", Said(Bars([new("A", 1, 10), new("B", 1, 10)]).AddLine("Plan", r => r.B), 10));
        var parts = Chart.Bar("Sales", small, r => r.Label);
        for (int i = 0; i < 150; i++) parts.AddSeries("S" + i, r => 1);
        parts.Stacked = true;
        Assert.DoesNotContain("too small", Said(parts), StringComparison.Ordinal);
    }

    [Fact]
    public static void ALineOverGroupsAndStacksHasAColorOfItsOwn()
    {
        Row[] rows = [new("Q1", 30, 20, 45), new("Q2", 40, 10, null), new("Q3", 20, 30, 80), new("Q4", 20, 30, 70)];
        foreach (bool stacked in new[] { false, true })
        {
            var chart = Chart.Bar(null, rows, r => r.Label).AddSeries("North", r => r.A).AddSeries("South", r => r.B).AddLine("Plan", r => r.C);
            chart.Stacked = stacked;
            var (page, said, _) = Show(chart);
            Equal("", said);
            True(Texts(page).StartsWith("North|South|Plan|"), Texts(page));
            True(ValuesOf(page, Purple).SequenceEqual([80, 70]), "a gap, and the value before it alone");
            var scale = Scale(page);
            True(page.Shapes.Exists(shape => Same(shape.Color, Purple) && Math.Abs(scale(shape.Area.Y + shape.Area.Height / 2) - 45) < 2.5), "a marker for the value that stands alone");
            Near(stacked ? 50 : 30, scale(page.Fills.Where(fill => fill.Area.X > 60 && fill.Area.Height > 9).OrderBy(fill => fill.Area.X).ThenBy(fill => fill.Area.Y).First().Area.Y), "the bars are what they were");
        }
    }

    [Fact]
    public static void ANumberInABarGivesWayToTheLine()
    {
        Row[] rows = [new("Q1", 50, 50, 25), new("Q2", 50, 50, 95)];
        Chart Stack(bool target)
        {
            var chart = Chart.Bar(null, rows, r => r.Label).AddSeries("North", r => r.A).AddSeries("South", r => r.B);
            chart.Stacked = true;
            return target ? chart.AddTarget("Goal", 75) : chart.AddLine("Plan", r => r.C);
        }
        Equal(4 + 1, Show(Stack(true)).Page.Texts.Count(text => text.Value == "50") + 3, "the two upper ones are crossed, one tick is 50 too");
        var line = Show(Stack(false)).Page;
        var white = line.Texts.Where(text => text.Value == "50" && text.X > 90).ToList();
        True(white.Count == 3, $"25 is the middle of the first bar, 95 is above that of the second: {white.Count}");
    }

    [Fact]
    public static void AChartOfLinesAloneAndOneOfGapsAreDrawn()
    {
        var alone = Chart.Bar(null, Rows(5, 10, 20), r => r.Label).AddLine("Plan", r => r.A);
        True(ValuesOf(Show(alone).Page, Blue).SequenceEqual([5, 10, 20]), "a line without bars");
        var gaps = Chart.Bar(null, Rows(5, 10), r => r.Label, r => null).AddLine("Plan", r => r.A);
        True(ValuesOf(Show(gaps).Page, Orange).SequenceEqual([5, 10]), "bars without values");
        var none = Chart.Bar(null, Rows(5, 10), r => r.Label, r => null).AddLine("Plan", r => null).AddTarget("Goal", 5);
        Equal("No data", Texts(Show(none).Page));
    }

    [Fact]
    public static void BarsWithALineStayUprightAndSayWhatIsCut()
    {
        Row[] rows = [.. Enumerable.Range(0, 12).Select(i => new Row($"A department with a very long name, number {i}", i + 1, 5))];
        var plain = Chart.Bar(null, rows, r => r.Label, r => r.A);
        True(Show(plain).Page.Fills[0].Area is { Width: < 31, Height: > 5 } first && Show(plain).Page.Fills[1].Area.X == first.X, "to the right without a line");
        var (page, said, _) = Show(plain.AddLine("Plan", r => r.B));
        var bars = page.Fills.Where(fill => Same(fill.Color, Blue)).ToList();
        True(bars.Count == 12 && bars[1].Area.X > bars[0].Area.X, "upright with one");
        True(said.Contains("cut for want of room"), said);
        True(!said.Contains("Horizontal"), said);
    }

    // ---- targets ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(150)]
    [InlineData(-30)]
    [InlineData(35)]
    [InlineData(0)]
    public static void ATargetIsAcrossTheChartAtItsValueAndOnTheAxis(double value)
    {
        foreach (var chart in new Chart[] { Chart.Bar(null, Rows(10, 40, 20), r => r.Label, r => r.A).AddTarget("Goal", value), Chart.Line(null, Rows(10, 40, 20), r => r.Label, r => r.A).AddTarget("Goal", value) })
        {
            var (page, said, _) = Show(chart);
            Equal("", said);
            var line = page.Lines.Single(one => one.Dashed && one.Length > 100 && one.Color == PdfColor.Black);
            Near(value, Scale(page)(line.Y1), "where it is");
            True(line.IsHorizontal, "straight across");
            Near(450, line.X2, "to the edge");
            var grid = page.Lines.Where(one => Same(one.Color, GridLine)).ToList();
            True(line.Y1 >= grid.Min(one => one.Y1) - 0.01 && line.Y1 <= grid.Max(one => one.Y1) + 0.01, "within the axis");
            True(Texts(page).StartsWith($"Goal: {value}|"), Texts(page));
        }
    }

    [Fact]
    public static void ATargetThroughBarsToTheRightIsUpright()
    {
        var chart = Chart.Bar(null, Rows(10, 40, 20), r => r.Label, r => r.A).AddTarget("Limit", 60);
        chart.Horizontal = true;
        var page = Show(chart).Page;
        var line = page.Lines.Single(one => one.Dashed && one.Length > 100);
        var bar = page.Fills.MaxBy(fill => fill.Area.Width)!.Area;
        True(line.IsVertical, "upright");
        Near(bar.X + bar.Width * 1.5, line.X1, "60 is half as far again as 40");
    }

    [Fact]
    public static void ATargetNeitherChangesTheStepsOfCountsNorIsRounded()
    {
        var page = Show(Chart.Bar(null, Rows(1, 2, 3), r => r.Label, r => r.A).AddTarget("Mean", 2.125)).Page;
        True(Texts(page).StartsWith("Mean: 2.125|0|1|2|3|") || Texts(page).Contains("|0|1|2|3|"), Texts(page));
        True(!page.Texts.Exists(text => text.Value == "0.5"), "whole numbers");
    }

    [Fact]
    public static void LinesOverBarsCountAsColors()
    {
        var chart = Chart.Bar(null, Rows(1, 2, 3), r => r.Label);
        for (int s = 0; s < 5; s++) chart.AddSeries("S" + s, r => r.A);
        Equal("", Show(chart.AddLine("Plan", r => r.A)).Said);
        True(Show(chart.AddLine("Last year", r => r.A)).Said.Contains("it has 7 series, and more than 6"), "the seventh looks like the first");
    }

    [Fact]
    public static void EachTargetHasDashesOfItsOwn()
    {
        var chart = Chart.Bar(null, Rows(1, 2, 3), r => r.Label, r => r.A).AddTarget("A", 1).AddTarget("B", 2).AddTarget("C", 3);
        // In the legend first and then across the bars.
        var dashes = System.Text.RegularExpressions.Regex.Matches(ChartPlaceTests.Written(chart), @"\[([\d. ]+)\] 0 d").Select(match => match.Groups[1].Value.Trim()).ToList();
        Equal(6, dashes.Count);
        Equal(3, dashes.Take(3).Distinct().Count(), "three that are not the same;");
        True(dashes.Take(3).SequenceEqual(dashes.Skip(3)), "the same in the legend as across the bars");
    }

    [Fact]
    public static void MoreThanThreeTargetsHaveAWarning()
    {
        var chart = Chart.Bar(null, Rows(1, 2, 3), r => r.Label, r => r.A).AddTarget("A", 1).AddTarget("B", 2).AddTarget("C", 3);
        Equal("", Show(chart).Said);
        True(Show(chart.AddTarget("D", 4)).Said.Contains("4 targets"), "a fourth looks like the first");
    }

    // ---- areas ------------------------------------------------------------------------------------------------------

    private static List<PageContent.Shape> Areas(PageContent page, Func<PdfColor, bool> color) => [.. page.Shapes.Where(shape => color(shape.Color) && shape.Area.Height > 9)];

    [Fact]
    public static void AnAreaGoesFromItsLineToZeroAndEndsAtAGap()
    {
        var chart = Chart.Line(null, Rows(80, 90, null, -20, 100, null, 50), r => r.Label, r => r.A);
        chart.Filled = true;
        var (page, said, _) = Show(chart);
        Equal("", said);
        var scale = Scale(page);
        var areas = Areas(page, color => IsLight(color, Blue)).Select(shape => shape.Points.Select(point => Math.Round(scale(point.Y), 1)).ToList()).ToList();
        foreach (var expected in new double[][] { [0, 80, 90, 0], [0, -20, 100, 0], [0, 50, 50, 0] })
            True(areas.Exists(area => area.Take(4).SequenceEqual(expected)), $"{string.Join(" ", expected)} in {string.Join(" / ", areas.Select(area => string.Join(" ", area)))}");
        Equal(3, areas.Count);
    }

    [Fact]
    public static void TheAxisOfAnAreaHasZero()
    {
        var chart = Chart.Line(null, Rows(1000, 1001, 1003), r => r.Label, r => r.A);
        True(!Texts(Show(chart).Page).Split('|').Contains("0"), "a line alone starts higher");
        chart.Filled = true;
        True(Texts(Show(chart).Page).Split('|').Contains("0"), "an area does not");
    }

    [Fact]
    public static void NoAreaHidesALineAndTheLargestIsAtTheBack()
    {
        Row[] rows = [new("A", 10, 50), new("B", 12, 60), new("C", 70, 40)];
        var chart = Chart.Line(null, rows, r => r.Label).AddSeries("Small", r => r.A).AddSeries("Large", r => r.B);
        chart.Filled = true;
        var page = Show(chart).Page;
        int Of(PdfColor color) => page.InOrder.FindIndex(one => one is PageContent.Shape shape && IsLight(shape.Color, color) && shape.Area.Height > 9);
        True(Of(Orange) < Of(Blue), "the large one first");
        int lastArea = page.InOrder.FindLastIndex(one => one is PageContent.Shape shape && shape.Area.Width > 50);
        foreach (var color in new[] { Blue, Orange }) True(page.InOrder.FindIndex(one => one is PageContent.Line line && Same(line.Color, color) && line.Length > 16.5) > lastArea, "every line after every area");
        True(ValuesOf(page, Blue).SequenceEqual([10, 12, 70]) && ValuesOf(page, Orange).SequenceEqual([50, 60, 40]), "where the numbers say");
    }

    [Fact]
    public static void AreasThatAreAddedUpStandOnEachOther()
    {
        Row[] rows = [new("A", 10, 20, -5), new("B", 20, null, -10), new("C", 30, 30, -20)];
        var chart = Chart.Line(null, rows, r => r.Label).AddSeries("One", r => r.A).AddSeries("Two", r => r.B).AddSeries("Below", r => r.C);
        (chart.Filled, chart.Stacked) = (true, true);
        var (page, said, _) = Show(chart);
        Equal("", said);
        var scale = Scale(page);
        void Is(PdfColor color, params double[] values)
        {
            var points = Areas(page, one => Same(one, color)).Single().Points.Skip(1).Take(3).Select(point => Math.Round(scale(point.Y), 1));
            True(points.SequenceEqual(values), string.Join(" ", points));
        }
        Is(Blue, 10, 20, 30);
        Is(Orange, 30, 20, 60); // a value that is missing adds nothing
        Is(Purple, -5, -10, -20);
        int Of(PdfColor color) => page.InOrder.FindIndex(one => one is PageContent.Shape shape && Same(shape.Color, color) && shape.Area.Height > 9);
        True(Of(Blue) > Of(Orange), "the first one covers the lower part of the sum");
        Equal(3, page.Fills.Count(fill => fill.Area is { Width: 8, Height: 8 }), "squares in the legend");
        True(page.Fills.Where(fill => fill.Area is { Width: 8, Height: 8 }).OrderBy(fill => fill.Area.X).Select(fill => fill.Color).Zip([Blue, Orange, Purple]).All(pair => Same(pair.First, pair.Second)), "in the colors of their areas");
    }

    [Fact]
    public static void AreasThatCannotBeAddedUpAreNotAndHaveAWarning()
    {
        Row[] rows = [new("A", 10, 20), new("B", -20, 30)];
        var chart = Chart.Line(null, rows, r => r.Label).AddSeries("One", r => r.A).AddSeries("Two", r => r.B);
        (chart.Filled, chart.Stacked) = (true, true);
        var (page, said, _) = Show(chart);
        True(said.Contains("not added up"), said);
        True(ValuesOf(page, Blue).SequenceEqual([10, -20]) && ValuesOf(page, Orange).SequenceEqual([20, 30]), "each at its own value");
    }

    [Fact]
    public static void AreasOfManyPointsKeepTheirHighestAndStayTogether()
    {
        var many = Enumerable.Range(0, 20_000).Select(i => (X: i, A: i == 7777 ? 500.0 : 100 + i % 7, B: i == 15_000 ? 900.0 : 50)).ToList();
        var chart = Chart.Line(null, many, p => p.X).AddSeries("One", p => p.A).AddSeries("Two", p => p.B);
        (chart.Filled, chart.Stacked) = (true, true);
        var page = Show(chart).Page;
        var scale = Scale(page);
        var one = Areas(page, color => Same(color, Blue)).Single();
        var both = Areas(page, color => Same(color, Orange)).Single();
        True(one.Points.Count < 5000 && both.Points.Count < 5000, $"{one.Points.Count} points");
        Near(500, Math.Round(scale(one.Area.Y), 1), "the highest of the first");
        Near(100 + 15_000 % 7 + 900, Math.Round(scale(both.Area.Y), 1), "the highest sum");
    }

    [Fact]
    public static void StackedWithoutFilledChangesNoLine()
    {
        Row[] rows = [new("A", 10, 20), new("B", 20, 30)];
        byte[] Draw(bool stacked)
        {
            var pdf = new PdfDocument { Reproducible = true };
            var chart = Chart.Line(null, rows, r => r.Label).AddSeries("One", r => r.A).AddSeries("Two", r => r.B);
            chart.Stacked = stacked;
            pdf.AddPage().Graphics.DrawChart(chart, 50, 50, 300, 200);
            return pdf.ToArray();
        }
        True(Draw(false).AsSpan().SequenceEqual(Draw(true)), "lines are not added up");
    }

    // ---- rings ------------------------------------------------------------------------------------------------------

    private static Chart Ring(params double?[] values)
    {
        var chart = Chart.Pie(null, Rows(values), r => r.Label, r => r.A);
        chart.Ring = true;
        return chart;
    }

    [Theory]
    [InlineData(25d, 75d)]
    [InlineData(100d)]
    [InlineData(60d, 0d, 30d, 10d)]
    public static void TheSlicesOfARingAreTheSharesAroundAHole(params double[] values)
    {
        var (page, said, _) = Show(Ring([.. values.Select(value => (double?)value)]));
        Equal("", said);
        var slices = page.Shapes;
        Equal(values.Count(value => value > 0), slices.Count);
        // The first slice begins at the top, and the middle is in the middle of the height.
        double cx = slices[0].Points[0].X, cy = 50 + 240 / 2.0, r = cy - slices[0].Points[0].Y;
        double angle = -90;
        int k = 0;
        foreach (double value in values.Where(value => value > 0))
        {
            var slice = slices[k++];
            var radii = slice.Points.Select(point => Math.Sqrt(Math.Pow(point.X - cx, 2) + Math.Pow(point.Y - cy, 2)) / r).ToList();
            True(radii.TrueForAll(radius => Math.Abs(radius - 1) < 0.01 || Math.Abs(radius - 0.6) < 0.01), "on one of two circles: " + string.Join(" ", radii.Select(radius => radius.ToString("0.00"))));
            double start = Math.Atan2(slice.Points[0].Y - cy, slice.Points[0].X - cx) * 180 / Math.PI;
            Near(0, Math.Round(Math.IEEERemainder(start - angle, 360), 1), "where it starts");
            angle += value / values.Sum() * 360;
            // The outer arc ends where the inner one begins, at the end of the share, and the inner one ends where the outer one began.
            double Angle((double X, double Y) point) => Math.Atan2(point.Y - cy, point.X - cx) * 180 / Math.PI;
            int inner = radii.FindIndex(radius => radius < 0.8), last = radii.FindLastIndex(radius => radius < 0.8);
            Near(0, Math.Round(Math.IEEERemainder(Angle(slice.Points[inner - 1]) - angle, 360), 1), "where the outer arc ends");
            Near(0, Math.Round(Math.IEEERemainder(Angle(slice.Points[inner]) - angle, 360), 1), "where the inner arc begins");
            Near(0, Math.Round(Math.IEEERemainder(Angle(slice.Points[last]) - start, 360), 1), "where the inner arc ends");
        }
        var total = page.Texts.Single(text => text.Size > 11);
        Equal("100", total.Value);
        Near(Math.Round(cx, 1), Math.Round(total.X + total.Width / 2, 1), "in the middle");
    }

    [Fact]
    public static void TheTotalIsLeftOutWhereItWouldBeWrongOrHasNoRoom()
    {
        var (below, said, _) = Show(Ring(60, 30, -10));
        True(said.Contains("below 0") && said.Contains("the total is not in the middle"), said);
        True(!below.Texts.Exists(text => text.Value is "90" or "80"), Texts(below));
        var wide = Ring(1.5e12, 2.5e12);
        wide.Format = "C2";
        var (narrow, why, _) = Show(wide, 240, 70);
        True(why.Contains("$4,000,000,000,000.00") && why.Contains("no room in the middle"), why);
        True(!narrow.Texts.Exists(text => text.Value.StartsWith("$4,")), Texts(narrow));
        True(Show(Ring(1.7e308, 1.7e308)).Said.Contains("the total is not in the middle"), "a sum that no double holds");
    }

    [Fact]
    public static void EveryTotalAndShareIsInsideItsRing()
    {
        for (int size = 57; size < 300; size += 9)
            foreach (double scale in new[] { 1, 1234.5, 1e6, 1e14 })
            {
                var (page, _, _) = Show(Ring(5 * scale, 3 * scale, 1.5 * scale, 0.4 * scale), 420, size);
                double cx = page.Shapes[0].Points[0].X, cy = 50 + size / 2.0, r = cy - page.Shapes[0].Points[0].Y;
                foreach (var text in page.Texts.Where(text => text.X < cx + r))
                {
                    var corners = new[] { text.X, text.Right }.SelectMany(x => new[] { text.Y, text.Y - 0.72 * text.Size }.Select(y => Math.Sqrt(Math.Pow(x - cx, 2) + Math.Pow(y - cy, 2)) / r)).ToList();
                    bool total = text.Font.Contains("Bold");
                    True(total ? corners.Max() <= 0.6 : corners.Max() <= 1 && corners.Min() >= 0.6, $"\"{text.Value}\" at {size}, {scale}: {string.Join(" ", corners)}");
                }
            }
    }

    [Fact]
    public static void ARingOfZeroesAndOneInATableRowAreDrawn()
    {
        True(Show(Ring(0, 0)).Page.Texts.Exists(text => text is { Value: "0", Size: > 11 }), "a total of 0");
        var (page, said, _) = Show(Ring(1, 2, 3), 60, 30);
        Equal("", said + Texts(page));
        Equal(3, page.Shapes.Count);
    }

    // ---- all ----------------------------------------------------------------------------------------------------------

    [Fact]
    public static void RandomLinesAreasAndTargetsAreWhereTheNumbersSay()
    {
        var r = new Random(232);
        for (int round = 0; round < 400; round++)
        {
            int count = r.Next(2, 12);
            double size = Math.Pow(10, r.Next(0, 6)), shift = r.Next(3) switch { 0 => 0, 1 => -0.5, _ => -1 };
            double? Next() => r.Next(8) == 0 ? null : Math.Round((r.NextDouble() + shift) * size, 2);
            Row[] rows = [.. Enumerable.Range(0, count).Select(i => new Row($"N{i}", Next(), Next(), Next()))];
            double target = Math.Round((r.NextDouble() * 4 - 2) * size, 2);
            bool bars = r.Next(2) == 0, stacked = r.Next(2) == 0;
            var chart = bars ? Chart.Bar(null, rows, row => row.Label).AddSeries("One", row => row.A).AddSeries("Two", row => row.B).AddLine("Line", row => row.C)
                : Chart.Line(null, rows, row => row.Label).AddSeries("One", row => row.A).AddSeries("Two", row => row.B);
            chart.AddTarget("Goal", target);
            (chart.Filled, chart.Stacked, chart.Format) = (!bars, stacked, "#,0.####");
            if (rows.All(row => row.A is null && row.B is null && (row.C is null || !bars))) continue;
            var (page, said, _) = Show(chart, 460, 300);
            var scale = Scale(page);
            // Four decimals of a point are written, and a point is this much.
            double near = Math.Abs(scale(0) - scale(1)) * 0.02;
            string made = $"round {round}: {string.Join(" ", rows.Select(row => $"{row.A}/{row.B}/{row.C}"))}, {target}, bars {bars}, stacked {stacked}, {said}";
            True(Math.Abs(scale(page.Lines.Single(line => line.Dashed && line.Length > 100).Y1) - target) < near, "the target, " + made);

            void Has(PdfColor color, Func<Row, double?> of, string what)
            {
                var drawn = page.Lines.Where(line => Same(line.Color, color) && line.Length > 16.5).SelectMany(line => new[] { line.Y1, line.Y2 }).Select(scale).ToList();
                for (int i = 0; i < count; i++)
                    if (of(rows[i]) is { } value && (i > 0 && of(rows[i - 1]) != null || i + 1 < count && of(rows[i + 1]) != null))
                        True(drawn.Exists(y => Math.Abs(y - value) < near), $"{what} {value}, {made}");
            }
            bool layered = !bars && stacked && !said.Contains("not added up");
            if (bars) Has(Purple, row => row.C, "the line");
            else if (!layered) { Has(Blue, row => row.A, "the first line"); Has(Orange, row => row.B, "the second line"); }
            if (bars) continue;
            // Every corner of an area, in its color, and of the sum where they are added up.
            foreach (var (color, second) in new[] { (Blue, false), (Orange, true) })
            {
                var corners = page.Shapes.Where(shape => layered ? Same(shape.Color, color) : IsLight(shape.Color, color)).SelectMany(shape => shape.Points).Select(point => scale(point.Y)).ToList();
                var own = rows.Select(row => second ? row.B : row.A).ToList();
                if (layered && !own.Exists(value => value is not (null or 0))) continue;
                for (int i = 0; i < count; i++)
                    if (own[i] is { } value)
                    {
                        double top = value + (layered && second && rows[i].A is { } first && Math.Sign(first) == (own.Exists(one => one < 0) ? -1 : 1) ? first : 0);
                        True(corners.Exists(y => Math.Abs(y - top) < near), $"an area at {top}, {made}");
                    }
            }
        }
    }

    [Fact]
    public static void AScreenReaderHearsLinesTargetsAreasAndTotals()
    {
        Row[] rows = [new("A", 10, 20), new("B", 30, null)];
        Equal("Bar chart: Sales. A: 10; B: 30. Line Plan: A: 20; B: \u2013. Target Goal: 1,200.5.",
            Says(section => section.AddBarChart("Sales", rows, r => r.Label, r => r.A).AddLine("Plan", r => r.B).AddTarget("Goal", 1200.5)));
        Row[] many = [.. Enumerable.Range(1, 21).Select(i => new Row($"N{i}", i, 50 - i))];
        Equal("Bar chart. 21 values from N1: 1 to N21: 21; lowest N1: 1; highest N21: 21. Line Plan: 21 values from N1: 49 to N21: 29; lowest N21: 29; highest N1: 49.",
            Says(section => section.AddBarChart(null, many, r => r.Label, r => r.A).AddLine("Plan", r => r.B)));
        Equal("Area chart. A: 10; B: 30.", Says(section => section.AddLineChart(null, rows, r => r.Label, r => r.A).Filled = true));
        Equal("Ring chart. A: 10 (25%); B: 30 (75%). Total: 40.", Says(section => section.AddPieChart(null, rows, r => r.Label, r => r.A).Ring = true));
        True(!Says(section => section.AddPieChart(null, Rows(10, -5), r => r.Label, r => r.A).Ring = true).Contains("Total"), "none where it would be wrong");
    }

    [Fact]
    public static void WhatHasNoMeaningIsRefusedAndAddsNothing()
    {
        var rows = Rows(1, 2);
        var bars = Chart.Bar(null, rows, r => r.Label, r => r.A);
        Throws<ArgumentNullException>(() => bars.AddLine(null!, r => r.A));
        Throws<ArgumentNullException>(() => bars.AddLine("Plan", null!));
        Throws<ArgumentException>(() => bars.AddLine("Plan", r => "text"));
        Throws<ArgumentNullException>(() => bars.AddTarget(null!, 1));
        foreach (double value in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity }) Throws<ArgumentOutOfRangeException>(() => bars.AddTarget("Goal", value));
        Equal("1|2|A|B", Texts(Show(bars).Page), "nothing was added;");
        Throws<InvalidOperationException>(() => Chart.Line(null, rows, r => r.Label, r => r.A).AddLine("Plan", r => r.A));
        Throws<InvalidOperationException>(() => Chart.Pie(null, rows, r => r.Label, r => r.A).AddLine("Plan", r => r.A));
        Throws<InvalidOperationException>(() => Chart.Pie(null, rows, r => r.Label, r => r.A).AddTarget("Goal", 1));
        bars.Horizontal = true;
        Throws<InvalidOperationException>(() => bars.AddLine("Plan", r => r.A));
        bars.Horizontal = null;
        bars.AddLine("Plan", r => r.A);
        Throws<InvalidOperationException>(() => bars.Horizontal = true);
        bars.Horizontal = false;
        Equal(false, bars.Horizontal);
    }

    [Fact]
    public static void WhatBelongsToAnotherKindIsPassedOver()
    {
        var bars = Chart.Bar(null, Rows(10, 20), r => r.Label, r => r.A);
        string before = Texts(Show(bars).Page);
        (bars.Filled, bars.Ring) = (true, true);
        Equal(before, Texts(Show(bars).Page));
        Equal(0, Show(bars).Page.Shapes.Count);
    }
}

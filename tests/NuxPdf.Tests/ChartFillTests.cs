using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>How far bars reach where there is no axis, and in charts with the same range (NUXPDF-232).</summary>
public static class ChartFillTests
{
    private static readonly PdfColor First = PdfColor.FromHex("#112233"), Second = PdfColor.FromHex("#99AABB"), Axis = PdfColor.FromHex("#7F7F7F");
    private static bool Same(PdfColor a, PdfColor b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 0.001;

    private static PageContent Page(Chart chart, double width = 300, double height = 120)
    {
        var pdf = new PdfDocument();
        chart.Colors = [First, Second];
        pdf.AddPage().Graphics.DrawChart(chart, 40, 40, width, height);
        return PageContent.Of(RoundTrip(pdf).Pages[0]);
    }

    private static Chart Bars(double[] values, Action<Chart>? change = null)
    {
        var chart = Chart.Bar(null, values.Index(), one => $"N{one.Index}", one => one.Item);
        change?.Invoke(chart);
        return chart;
    }

    private static List<PdfRect> Of(PageContent page, PdfColor? color = null) => [.. page.Fills.Where(fill => Same(fill.Color, color ?? First)).Select(fill => fill.Area)];
    private static string Texts(PageContent page) => string.Join("|", page.Texts.Select(text => text.Value));
    private static void Near(double expected, double actual, string what, double by = 0.05) => True(Math.Abs(expected - actual) <= by, $"{what}: expected {expected} but was {actual}");

    [Theory]
    [InlineData(false, 120)]
    [InlineData(true, 120)]
    [InlineData(false, 40)] // the bars alone
    [InlineData(true, 40)]
    public static void WithoutAnAxisTheLongestBarFillsTheRoom(bool across, double height)
    {
        double Long(PdfRect bar) => across ? bar.Width : bar.Height;
        // Whatever the next round number above the highest value is, and also below 0.
        foreach (int sign in new[] { 1, -1 })
        {
            double full = 0;
            foreach (double highest in new double[] { 99, 57, 61, 20, 11 })
            {
                var page = Page(Bars([highest * sign, highest * sign / 2, highest * sign / 4], chart => (chart.Horizontal, chart.Format) = (across, "00")), height: height);
                var bars = Of(page);
                if (full == 0) full = Long(bars[0]);
                Near(full, Long(bars[0]), $"{highest * sign} is as long as 99");
                Near(full / 2, Long(bars[1]), "half of it is half as long");
                Near(full / 4, Long(bars[2]), "and a quarter a quarter");
                True(!page.Texts.Exists(text => text.Value == "0"), Texts(page));
            }
            // Of 300 points a name and a value take about 30, and of 120 the names and the values about 30.
            True(full > (across ? 260 : height - 32), $"{full} points");
        }
        var both = Of(Page(Bars([57, -19], chart => chart.Horizontal = across), height: height));
        Near(Long(both[0]), 3 * Long(both[1]), "in proportion on both sides of 0");
        True(Long(both[0]) + Long(both[1]) > (across ? 220 : height - 45), $"{Long(both[0])} and {Long(both[1])}");
        Equal(3, Page(Bars([0, 0, 0], chart => chart.Horizontal = across)).Texts.Count(text => text.Value == "0"), "zeros alone are drawn too;");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void StackedBarsAloneFillTheRoomToo(bool across)
    {
        var chart = Chart.Bar(null, new[] { (38.0, 19.0), (10, 9) }.Index(), one => one.Index).AddSeries("A", one => one.Item.Item1).AddSeries("B", one => one.Item.Item2);
        (chart.Stacked, chart.Horizontal) = (true, across);
        var page = Page(chart, 300, 40);
        double Ends(PdfRect a, PdfRect b) => across ? b.Right - a.X : a.Bottom - b.Y;
        var (first, second) = (Of(page), Of(page, Second));
        True(Ends(first[0], second[0]) > (across ? 298 : 38.5), $"{Ends(first[0], second[0])}");
        Near(Ends(first[0], second[0]) / 3, Ends(first[1], second[1]), "19 is a third of 57", 0.6);
    }

    [Fact]
    public static void ValuesStandOnBarsWithARangeToo()
    {
        PageContent Ranged(double[] values, bool across = false, double width = 300) => Page(Bars(values, chart => (chart.ValueRange, chart.Horizontal) = ((0, 20), across)), width);
        Equal("18|11|0|N0|N1|N2", Texts(Ranged([18, 11, 0])));
        Equal("N0|18|N1|11|N2|0", Texts(Ranged([18, 11, 0], true)));
        // Those that have no room for their values have the axis. The bars are as long as in the chart beside it.
        double[] wide = [18, 11.123456, 0];
        foreach (var (across, width) in new[] { (false, 110.0), (true, 300) })
        {
            var (with, without) = (Page(Bars(wide, chart => (chart.ValueRange, chart.Horizontal, chart.Format) = ((0, 20), across, "0.######")), width), Ranged([18, 11, 0], across, width));
            True(with.Texts.Exists(text => text.Value == "10") && !with.Texts.Exists(text => text.Value == "18"), Texts(with));
            var (a, b) = (Of(with)[0], Of(without)[0]);
            Near(across ? b.Width : b.Height, across ? a.Width : a.Height, "18 in both");
        }
        // Values beyond the range are not cut off.
        var beyond = Of(Ranged([40, 10]));
        Near(beyond[0].Height, beyond[1].Height * 4, "40 beyond a range up to 20");
    }

    [Fact]
    public static void ANameIsReportedAsCutOnlyWhereItIsCut()
    {
        int whole = 0, cut = 0;
        for (int width = 100; width < 300; width++)
        {
            var chart = Chart.Bar(null, new[] { "Internationalization", "Communication" }, name => name, name => name.Length * 10);
            (chart.ValueRange, chart.Horizontal) = ((0, 1000), false);
            var pdf = new PdfDocument();
            pdf.AddPage().Graphics.DrawChart(chart, 40, 40, width, 120);
            bool shortened = PageContent.Of(RoundTrip(pdf).Pages[0]).Texts.Exists(text => text.Value.EndsWith('\u2026'));
            Equal(shortened, pdf.Warnings.Count > 0, $"{width} wide: {string.Join("|", pdf.Warnings)};");
            if (shortened) cut++; else whole++;
        }
        True(whole > 20 && cut > 5, $"{whole} whole, {cut} cut");
    }

    [Fact]
    public static void AValueHasOneLengthInAllChartsWithTheSameRange()
    {
        var r = new Random(232);
        int values = 0, axes = 0, mixed = 0;
        for (int round = 0; round < 1500; round++)
        {
            double width = r.Next(100, 400), height = r.Next(56, 220);
            int count = r.Next(1, 9);
            bool? asked = r.Next(3) switch { 0 => true, 1 => false, _ => null };
            bool below = r.Next(3) == 0, dates = r.Next(4) == 0;
            string word = string.Join(" ", Enumerable.Repeat("Name", r.Next(1, 5)));
            string? unit = r.Next(4) == 0 ? "EUR" : null;
            var lengths = new List<(double Length, bool Axis)>();
            for (int k = 0; k < 2; k++)
            {
                double[] numbers = [70, .. Enumerable.Range(1, count).Select(_ => Math.Round(r.NextDouble() * (below ? -50 : 90), k * 5))];
                var chart = Chart.Bar(null, numbers.Index(), one => dates ? new DateOnly(2027, 1, 1).AddMonths(one.Index) : (object)$"{word} {one.Index}", one => one.Item);
                (chart.ValueRange, chart.Horizontal, chart.ValueTitle) = ((below ? -50 : 0, 100), asked, unit);
                chart.Format = "0.#####"; // the numbers of the axis are the same, and the values of the second chart are wide
                var page = Page(chart, width, height);
                var (bar, next) = (Of(page)[0], page.Lines.Single(line => Same(line.Color, Axis)));
                bool across = next.IsVertical;
                lengths.Add((across ? bar.Width : bar.Height, page.Lines.Exists(line => Same(line.Color, PdfColor.FromHex("#DEDEDE")))));
            }
            Near(lengths[0].Length, lengths[1].Length, $"round {round}, {width} x {height}, {count + 1} bars, to the right {asked}, below {below}, dates {dates}, \"{word}\", {lengths[0].Axis} and {lengths[1].Axis}");
            foreach (var (_, axis) in lengths) if (axis) axes++; else values++;
            if (lengths[0].Axis != lengths[1].Axis) mixed++;
        }
        True(values > 200 && axes > 200 && mixed > 100, $"{values} with values, {axes} with an axis, {mixed} pairs of both");
    }
}

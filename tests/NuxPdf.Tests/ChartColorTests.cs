using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// The colors of a chart, taken from one that was drawn (NUXPDF-190): seen on white, told apart by people with each kind of color blindness, and in grey. Distances are those of OKLab times 100, where
/// about 8 is the least for shapes beside each other; the sight of color blind people is simulated as Machado, Oliveira and Fernandes published it in 2009, at its full strength.
/// </summary>
public static class ChartColorTests
{
    private static readonly Dictionary<string, double[][]> Sights = new()
    {
        ["normal"] = [[1, 0, 0], [0, 1, 0], [0, 0, 1]],
        ["red-blind"] = [[0.152286, 1.052583, -0.204868], [0.114503, 0.786281, 0.099216], [-0.003882, -0.048116, 1.051998]],
        ["green-blind"] = [[0.367322, 0.860646, -0.227968], [0.280085, 0.672501, 0.047413], [-0.011820, 0.042940, 0.968881]],
        ["blue-blind"] = [[1.255528, -0.076749, -0.178779], [-0.078411, 0.930809, 0.147602], [0.004733, 0.691367, 0.303900]],
    };

    private static double[] Linear(PdfColor c) => [.. new[] { c.R, c.G, c.B }.Select(v => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4))];
    private static double Light(PdfColor c) => Linear(c) is var l ? 0.2126 * l[0] + 0.7152 * l[1] + 0.0722 * l[2] : 0;
    private static double Contrast(PdfColor a, PdfColor b) => (Math.Max(Light(a), Light(b)) + 0.05) / (Math.Min(Light(a), Light(b)) + 0.05);
    private static double Grey(PdfColor c) => Light(c) is > 0.008856 and var y ? 116 * Math.Cbrt(y) - 16 : 903.3 * Light(c);

    private static double[] Seen(PdfColor color, double[][] sight)
    {
        double[] given = Linear(color), c = [.. sight.Select(row => Math.Clamp(row[0] * given[0] + row[1] * given[1] + row[2] * given[2], 0, 1))];
        double l = Math.Cbrt(0.4122214708 * c[0] + 0.5363325363 * c[1] + 0.0514459929 * c[2]), m = Math.Cbrt(0.2119034982 * c[0] + 0.6806995451 * c[1] + 0.1073969566 * c[2]),
            s = Math.Cbrt(0.0883024619 * c[0] + 0.2817188376 * c[1] + 0.6299787005 * c[2]);
        return [0.2104542553 * l + 0.793617785 * m - 0.0040720468 * s, 1.9779984951 * l - 2.428592205 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.808675766 * s];
    }

    private static double Apart(PdfColor a, PdfColor b, double[][] sight) => 100 * Math.Sqrt(Seen(a, sight).Zip(Seen(b, sight), (x, y) => (x - y) * (x - y)).Sum());

    private static List<PdfColor> Drawn()
    {
        var pdf = new PdfDocument();
        pdf.AddPage().Graphics.DrawChart(Chart.Pie(null, Enumerable.Range(1, 6), i => i, i => i), 0, 0, 300, 200);
        return [.. PageContent.Of(RoundTrip(pdf).Pages[0]).Shapes.Select(shape => shape.Color)];
    }

    [Fact]
    public static void EachColorIsSeenOnWhiteAndCarriesText()
    {
        var colors = Drawn();
        Equal(6, colors.Distinct().Count());
        foreach (var color in colors)
        {
            True(Contrast(color, PdfColor.White) >= 3, $"{color} on white: {Contrast(color, PdfColor.White):0.00}");
            True(Math.Max(Contrast(color, PdfColor.White), Contrast(color, PdfColor.Black)) >= 4.5, $"text on {color}");
        }
        // The text in the slices is the better of black and white, and all other text is dark enough for small letters.
        var pdf = new PdfDocument();
        var page = pdf.AddPage();
        page.Graphics.DrawChart(Chart.Bar("Title", Enumerable.Range(1, 2), i => "Name " + i).AddSeries("a", i => i).AddSeries("b", i => i + 0.123), 0, 0, 300, 200);
        page.Graphics.DrawChart(Chart.Pie("Title", Enumerable.Range(1, 6), i => i, i => 10 + i), 300, 0, 300, 200);
        var read = PageContent.Of(RoundTrip(pdf).Pages[0]);
        foreach (var text in read.Texts)
        {
            var on = read.Shapes.Select((shape, i) => (shape.Color, Text: read.Texts.IndexOf(text) - read.Texts.FindIndex(one => one.Value.EndsWith('%')) == i)).FirstOrDefault(one => one.Text && text.Value.EndsWith('%') && text.X < 450).Color;
            var paper = on == default ? PdfColor.White : on;
            True(Contrast(text.Color, paper) >= 4.5, $"\"{text.Value}\" {text.Color} on {paper}: {Contrast(text.Color, paper):0.00}");
        }
    }

    [Fact]
    public static void TheRestOfAPieLooksLikeNoOtherColor()
    {
        // It stands beside the first five colors: with six slices of their own there is no rest.
        var pdf = new PdfDocument();
        pdf.AddPage().Graphics.DrawChart(Chart.Pie(null, Enumerable.Range(1, 8), i => i, i => 20 - i), 0, 0, 300, 200);
        var slices = PageContent.Of(RoundTrip(pdf).Pages[0]).Shapes.ConvertAll(shape => shape.Color);
        var (rest, others) = (slices[^1], slices[..^1]);
        True(slices.Count == 6 && !Drawn().Contains(rest), "a color of its own");
        True(Contrast(rest, PdfColor.White) >= 4.5, "seen on white, and white text is read on it");
        // The light colors of areas (NUXPDF-232) as well.
        others.AddRange(Drawn().Select(c => new PdfColor(1 - (1 - c.R) * 0.3, 1 - (1 - c.G) * 0.3, 1 - (1 - c.B) * 0.3)));
        foreach (var color in others)
        {
            foreach (var (who, sight) in Sights) True(Apart(rest, color, sight) >= (who == "normal" ? 15 : 10), $"{who}: {Apart(rest, color, sight):0.0} from {color}");
            True(Math.Abs(Grey(rest) - Grey(color)) >= 7, $"in grey: {Math.Abs(Grey(rest) - Grey(color)):0.0} from {color}");
        }
    }

    [Fact]
    public static void NoTwoColorsLookTheSameToAnyone()
    {
        var colors = Drawn();
        foreach (var (who, sight) in Sights)
            for (int i = 0; i < colors.Count; i++)
                for (int k = i + 1; k < colors.Count; k++)
                    True(Apart(colors[i], colors[k], sight) >= (who == "normal" ? 15 : 10), $"{who}: {i} and {k} are {Apart(colors[i], colors[k], sight):0.0} apart");
        for (int i = 0; i < colors.Count; i++)
            for (int k = i + 1; k < colors.Count; k++)
                True(Math.Abs(Grey(colors[i]) - Grey(colors[k])) >= (k < 3 ? 15 : 7), $"in grey: {i} and {k} are {Math.Abs(Grey(colors[i]) - Grey(colors[k])):0.0} apart");
    }

    // ---- the kinds of NUXPDF-233 --------------------------------------------------------------------------------------

    private static PageContent Page(Chart chart, double width = 300, double height = 200)
    {
        var pdf = new PdfDocument();
        pdf.AddPage().Graphics.DrawChart(chart, 0, 0, width, height);
        return PageContent.Of(RoundTrip(pdf).Pages[0]);
    }

    [Fact]
    public static void UpAndDownAndTotalsAreToldApartByAnyoneAndInGrey()
    {
        var colors = Page(Chart.Waterfall(null, new[] { 5, 3, -4 }, i => "N" + i, i => i)).Fills.Select(fill => fill.Color).Distinct().ToList();
        Equal(3, colors.Count);
        for (int i = 0; i < 3; i++)
        {
            True(Contrast(colors[i], PdfColor.White) >= 3, $"{colors[i]} on white");
            for (int k = i + 1; k < 3; k++)
            {
                foreach (var (who, sight) in Sights) True(Apart(colors[i], colors[k], sight) >= 15, $"{who}: {i} and {k} are {Apart(colors[i], colors[k], sight):0.0} apart");
                True(Math.Abs(Grey(colors[i]) - Grey(colors[k])) >= 15, $"in grey: {i} and {k} are {Math.Abs(Grey(colors[i]) - Grey(colors[k])):0.0} apart");
            }
        }
        // The bar of a share on what is left of its goal.
        var bar = Page(Chart.ProgressBar(1, 2), 200, 14).Fills.Select(fill => fill.Color).ToList();
        True(Math.Abs(Grey(bar[0]) - Grey(bar[1])) >= 30, $"in grey: {Math.Abs(Grey(bar[0]) - Grey(bar[1])):0.0} apart");
    }

    [Fact]
    public static void AHeatMapReadsForAnyoneAndInGrey()
    {
        // Eleven steps from least to most, each darker than the one before in every sight, and the numbers on them can be read.
        var page = Page(Chart.HeatMap(null, Enumerable.Range(0, 11), i => i, i => "Row", i => i), 400, 60);
        var colors = page.Fills.ConvertAll(fill => fill.Color);
        Equal(11, colors.Count);
        for (int i = 1; i < 11; i++)
        {
            True(Grey(colors[i - 1]) - Grey(colors[i]) >= 5, $"in grey {i} is {Grey(colors[i - 1]) - Grey(colors[i]):0.0} darker");
            foreach (var (who, sight) in Sights) True(Apart(colors[i - 1], colors[i], sight) >= 3 && Seen(colors[i - 1], sight)[0] > Seen(colors[i], sight)[0], $"{who}: {i}");
        }
        void Read(PageContent drawn)
        {
            foreach (var fill in drawn.Fills)
                foreach (var text in drawn.Texts.Where(text => text.X > fill.Area.X && text.Right < fill.Area.Right && text.Y > fill.Area.Y && text.Y < fill.Area.Bottom))
                    True(Contrast(text.Color, fill.Color) >= 4.5, $"{text.Value} on {fill.Color}: {Contrast(text.Color, fill.Color):0.00}");
        }
        Read(page);
        // Below and above 0: the same distance is apart for everyone, but looks alike in grey, so the numbers have their sign, and cells without a number a minus.
        page = Page(Chart.HeatMap(null, Enumerable.Range(-20, 41), i => i, i => "Row", i => i), 1500, 60);
        Read(page);
        colors = page.Fills.ConvertAll(fill => fill.Color);
        for (int i = 6; i <= 20; i++) foreach (var (who, sight) in Sights) True(Apart(colors[20 - i], colors[20 + i], sight) >= 8, $"{who}: {i} below and above are {Apart(colors[20 - i], colors[20 + i], sight):0.0} apart");
        for (int i = 1; i <= 20; i++) True(Grey(colors[20 + i]) < Grey(colors[19 + i]) && Grey(colors[20 - i]) < Grey(colors[21 - i]), "darker on both sides");
        page = Page(Chart.HeatMap(null, Enumerable.Range(-20, 41), i => i, i => "Row", i => i), 300, 60);
        var marks = page.Lines.Where(line => line.IsHorizontal && line.Length < 6).ToList();
        True(marks.Count >= 20, $"{marks.Count} of 20 cells below 0 have a minus");
        foreach (var mark in marks) True(Contrast(mark.Color, page.ColorAt(mark.X1 - 0.3, mark.Y1)) >= 4.5, "seen on its cell");
        // Today's line and the bars of a Gantt chart.
        var gantt = Chart.Gantt(null, new[] { 1, 2 }, i => "T" + i, i => new DateOnly(2027, 1, i), i => new DateOnly(2027, 1, 9), i => i == 2);
        gantt.Today = new DateTime(2027, 1, 5);
        page = Page(gantt);
        var today = page.Lines.First(line => line.Dashed).Color;
        True(Contrast(today, PdfColor.White) >= 4.5, "its date is read on white");
        foreach (var other in new[] { page.Fills[0].Color, page.Shapes[0].Color }) foreach (var (who, sight) in Sights) True(Apart(today, other, sight) >= 10, $"{who}: today and {other} are {Apart(today, other, sight):0.0} apart");
    }
}

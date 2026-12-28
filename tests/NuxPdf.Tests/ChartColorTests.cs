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
}

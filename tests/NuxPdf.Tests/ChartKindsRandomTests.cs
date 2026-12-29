using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Random charts of the kinds without an axis of values (NUXPDF-233), read back from the page as those of <see cref="ChartRandomTests"/>: no text touches another or
/// leaves the chart, and none is cut by the edge of a bar.
/// </summary>
public static class ChartKindsRandomTests
{
    private static readonly string[] Words = ["Sales", "Internationalisation", "of", "the", "year", "Donaudampfschifffahrt", "North", "A", "kg", "Q1", "unbelievably-long-hyphenated-name"];
    private static readonly string[] Cultures = ["en-US", "de-DE", "fr-FR", "sv-SE", "ja-JP"], Formats = ["C0", "N0", "P1"];

    private static (Chart Chart, double Width, double Height, string Made) Make(Random r)
    {
        string Name() => string.Join(' ', Enumerable.Range(0, r.Next(1, 7)).Select(_ => Words[r.Next(Words.Length)]));
        int kind = r.Next(4), count = r.Next(3) == 0 ? r.Next(0, 90) : r.Next(1, 14), labels = r.Next(3);
        double w = r.Next(20, 520), h = r.Next(12, 600), size = Math.Pow(10, r.Next(8) == 0 ? r.Next(-300, 300) : r.Next(-5, 9)), span = Math.Pow(10, r.NextDouble() * 4.5 - 1);
        var start = new DateTime(2020, 1, 1).AddDays(r.Next(3000));
        bool whole = r.Next(2) == 0;
        DateTime When() => start.AddDays(whole ? Math.Floor(r.NextDouble() * span) : r.NextDouble() * span);
        double? Value() => r.Next(15) == 0 ? null : (r.NextDouble() - 0.4) * size;
        string? title = r.Next(3) == 0 ? null : Name();
        int[] ids = [.. Enumerable.Range(0, count)];
        object[] names = [.. ids.Select(i => labels switch { 0 => Name() + i, 1 => start.AddDays(i * Math.Ceiling(span / 90)), _ => (object)(2000 + i) })];
        int columns = r.Next(1, 30);
        Chart chart = kind switch
        {
            0 => Chart.Waterfall(title, ids, i => names[i], _ => Value(), r.Next(2) == 0 ? null : i => i % 5 == 0),
            1 => Chart.Gantt(title, ids, _ => Name(), _ => r.Next(9) == 0 ? null : When(), _ => r.Next(9) == 0 ? null : When().AddDays(whole ? Math.Floor(span) : span), _ => r.Next(6) == 0),
            2 => Chart.HeatMap(title, ids, i => names[i % columns], i => "Row " + i / columns, _ => Value()),
            _ => Chart.ProgressBar(Value(), r.Next(9) == 0 ? null : size),
        };
        if (kind == 1 && r.Next(2) == 0) chart.Today = start.AddDays(r.NextDouble() * span);
        if (kind == 0 && r.Next(3) == 0) chart.Horizontal = r.Next(2) == 0;
        if (r.Next(4) == 0) chart.Format = Formats[r.Next(Formats.Length)];
        if (r.Next(5) == 0) chart.ValueTitle = Name();
        if (r.Next(6) == 0) chart.ValueRange = (r.Next(2) == 0 ? -size : 0, size / 2);
        chart.Culture = CultureInfo.GetCultureInfo(Cultures[r.Next(Cultures.Length)]);
        return (chart, w, h, $"{w} x {h}, kind {kind}, {count} objects, labels {labels}, size {size}, span {span}, whole {whole}, columns {columns}, right {chart.Horizontal}, format {chart.Format}, range {chart.ValueRange}, {chart.Culture}");
    }

    [Theory]
    [InlineData(233)]
    [InlineData(234)]
    [InlineData(235)]
    [InlineData(236)]
    public static void NoTextTouchesAnotherOrLeavesTheChart(int seed)
    {
        var r = new Random(seed);
        int cases = LongRun.Cases(int.TryParse(Environment.GetEnvironmentVariable("NUXPDF_CHARTS"), out int asked) ? asked : 2000);
        var faults = new List<string>();
        for (int first = 0; first < cases; first += 100)
        {
            var pdf = new PdfDocument();
            var made = new List<(double Width, double Height, string Made)>();
            for (int i = first; i < Math.Min(first + 100, cases); i++)
            {
                var (chart, width, height, says) = Make(r);
                try { pdf.AddPage(new PageSize(600, 700)).Graphics.DrawChart(chart, 40, 40, width, height); }
                catch (Exception e) { throw new Exception($"Chart {i} of the seed {seed}, {says}: {e.Message}", e); }
                made.Add((width, height, $"chart {i}, {says}"));
            }
            // Read from the file: an unsaved page has no content yet.
            var read = first == 0 ? RoundTrip(pdf) : PdfDocument.Open(pdf.ToArray());
            for (int i = 0; i < made.Count; i++)
                if (ChartRandomTests.Fault(PageContent.Of(read.Pages[i]), made[i].Width, made[i].Height) is { } fault) faults.Add($"{made[i].Made}: {fault}");
        }
        True(faults.Count == 0, $"{faults.Count} of {cases} charts of the seed {seed}:\n{string.Join("\n", faults.Take(8))}");
    }
}

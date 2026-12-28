using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Random charts of every kind (NUXPDF-190), read back from the page: no text touches another or leaves the chart, and none is cut by the edge of a bar. The sizes go
/// from less than a stamp to a page, the values from 10^-300 to 10^300, and the names from one letter to a sentence.
/// </summary>
public static class ChartRandomTests
{
    private static readonly string[] Words = ["Sales", "Internationalisation", "of", "the", "year", "Donaudampfschifffahrt", "North", "A", "kg", "B\u00FCro", "weekend", "Q1", "unbelievably-long-hyphenated-name"];
    private static readonly string[] Cultures = ["en-US", "de-DE", "fr-FR", "sv-SE"];

    /// <summary>Makes a chart, and says what it is made of.</summary>
    private static (Chart Chart, double Width, double Height, string Made) Make(Random r)
    {
        string Name() => string.Join(' ', Enumerable.Range(0, r.Next(1, 7)).Select(_ => Words[r.Next(Words.Length)]));
        double w = r.Next(20, 520), h = r.Next(15, 500);
        int count = r.Next(4) switch { 0 => r.Next(0, 4), 1 => r.Next(1, 15), 2 => r.Next(1, 60), _ => r.Next(1, 400) };
        int series = r.Next(3) == 0 ? r.Next(1, 9) : 1, kind = r.Next(3), labels = r.Next(6);
        double size = Math.Pow(10, r.Next(8) == 0 ? r.Next(-300, 300) : r.Next(-5, 9)), span = Math.Pow(10, r.NextDouble() * 4.5 - 1);
        bool negative = r.Next(3) == 0, whole = r.Next(2) == 0;
        var start = new DateTime(2020, 1, 1).AddDays(r.Next(3000));
        object[] names = [.. Enumerable.Range(0, count).Select(i => labels switch
        {
            0 => Name(), 1 => (object)start.AddMonths(i), 2 => start.AddDays(Math.Floor(i * span)), 3 => 2000 + i, 4 => start.AddHours(i * span), _ => r.NextDouble() * size,
        })];
        double?[] values = [.. Enumerable.Range(0, count * 9).Select(_ => { double v = (r.NextDouble() - (negative ? 0.5 : 0)) * size; return r.Next(20) == 0 ? (double?)null : whole && size < 1e12 ? Math.Round(v) : v; })];
        string? title = r.Next(4) == 0 ? null : Name();
        int[] ids = [.. Enumerable.Range(0, count)];
        Chart<int> chart;
        if (kind == 2) chart = Chart.Pie(title, ids, i => names[i], i => values[i]);
        else if (series == 1 && r.Next(2) == 0) chart = kind == 1 ? Chart.Line(title, ids, i => names[i], i => values[i]) : Chart.Bar(title, ids, i => names[i], i => values[i]);
        else
        {
            var several = kind == 1 ? Chart.Line(title, ids, i => names[i]) : Chart.Bar(title, ids, i => names[i]);
            for (int s = 0; s < series; s++) { int k = s; several.AddSeries(Name(), i => values[i * 9 + k]); }
            chart = several;
        }
        chart.Stacked = r.Next(2) == 0;
        chart.Horizontal = r.Next(5) switch { 0 => true, 1 => false, _ => null };
        if (r.Next(3) == 0) chart.ValueTitle = Name();
        if (r.Next(4) == 0) chart.Format = new[] { "C0", "N0", "0.0", "P1" }[r.Next(4)];
        if (r.Next(5) == 0) chart.ValueRange = (negative ? -size : 0, size * (r.Next(2) == 0 ? 1 : 0.5));
        string more = "";
        double Beside(int i) => count == 0 ? size : values[(i * 9 + 5) % values.Length] ?? size;
        if (kind == 0 && chart.Horizontal != true && r.Next(3) == 0) { more += ", a line"; chart.AddLine(Name(), i => i % 11 == 7 ? null : Beside(i)); }
        for (int t = kind == 2 ? 0 : r.Next(6) - 2; t > 0; t--) { more += ", a target"; chart.AddTarget(Name(), Beside(t) * r.Next(-1, 4)); }
        chart.Filled = r.Next(2) == 0;
        chart.Ring = r.Next(2) == 0;
        chart.Culture = CultureInfo.GetCultureInfo(Cultures[r.Next(Cultures.Length)]);
        return (chart, w, h, $"{w} x {h}, kind {kind}, {count} objects, {series} series, labels {labels}, size {size}, stacked {chart.Stacked}, horizontal {chart.Horizontal}, format {chart.Format}, range {chart.ValueRange}, {chart.Culture}, filled {chart.Filled}, ring {chart.Ring}{more}");
    }

    /// <summary>The room of a text as its letters have it: a little less than from its ascent to its descent, which no letter fills.</summary>
    private static PdfRect Room(PageContent.Text text) => new(text.X, text.Y - 0.76 * text.Size, text.Width, 0.92 * text.Size);

    private static bool Touch(PdfRect a, PdfRect b, double by) =>
        Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) > by && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y) > by;

    /// <summary>Whether a part of the line is inside the room of a text, half a point or more from its edge.</summary>
    private static bool Crosses(PageContent.Line line, PdfRect room)
    {
        double from = 0, to = 1;
        foreach (var (start, by, low, high) in new[] { (line.X1, line.X2 - line.X1, room.X + 0.5, room.Right - 0.5), (line.Y1, line.Y2 - line.Y1, room.Y + 0.5, room.Bottom - 0.5) })
        {
            if (by == 0) { if (start <= low || start >= high) return false; continue; }
            (from, to) = (Math.Max(from, Math.Min((low - start) / by, (high - start) / by)), Math.Min(to, Math.Max((low - start) / by, (high - start) / by)));
        }
        return from < to;
    }

    internal static string? Fault(PageContent page, double width, double height)
    {
        var texts = page.Texts.Where(text => text.Value.Trim().Length > 0).Select(text => (Text: text, Room: Room(text)))
            .Concat(page.Upright.Select(text => (Text: new PageContent.Text(text.Value, 0, 0, 0, 0, 0, 0, default, text.Font, null, "", null), text.Room))).OrderBy(one => one.Room.X).ToList();
        for (int i = 0; i < texts.Count; i++)
        {
            var (text, room) = texts[i];
            if (room.X < 39.5 || room.Right > 40 + width + 0.5 || room.Y < 39 || room.Bottom > 40 + height + 1) return $"\"{text.Value}\" leaves the chart: {room}";
            for (int k = i + 1; k < texts.Count && texts[k].Room.X < room.Right; k++)
                if (Touch(room, texts[k].Room, 0.3)) return $"\"{text.Value}\" and \"{texts[k].Text.Value}\" touch: {room} and {texts[k].Room}";
            foreach (var fill in page.Fills)
                if (Touch(room, fill.Area, 0.6) && !(fill.Area.X <= room.X + 0.1 && fill.Area.Right >= room.Right - 0.1 && fill.Area.Y <= room.Y + 1 && fill.Area.Bottom >= room.Bottom - 1))
                    return $"\"{text.Value}\" is across the edge of a bar: {room} and {fill.Area}";
        }
        foreach (var line in page.Lines.Where(line => line.Width > 1.1))
            foreach (var (text, room) in texts)
                if (Crosses(line, room)) return $"a line goes through \"{text.Value}\": {line} and {room}";
        foreach (var area in page.Fills.Select(fill => fill.Area).Concat(page.Shapes.Select(shape => shape.Area)))
            if (area.X < 39 || area.Right > 41 + width || area.Y < 39 || area.Bottom > 41 + height) return $"a shape leaves the chart: {area}";
        return null;
    }

    [Theory]
    [InlineData(190)]
    [InlineData(191)]
    [InlineData(192)]
    [InlineData(193)]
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
                try { pdf.AddPage(new PageSize(600, 600)).Graphics.DrawChart(chart, 40, 40, width, height); }
                catch (Exception e) { throw new Exception($"Chart {i} of the seed {seed}, {says}: {e.Message}", e); }
                made.Add((width, height, $"chart {i}, {says}"));
            }
            // Read from the file: an unsaved page has no content yet.
            var read = first == 0 ? RoundTrip(pdf) : PdfDocument.Open(pdf.ToArray());
            for (int i = 0; i < made.Count; i++)
                if (Fault(PageContent.WithoutCircles(read.Pages[i]), made[i].Width, made[i].Height) is { } fault) faults.Add($"{made[i].Made}: {fault}");
        }
        True(faults.Count == 0, $"{faults.Count} of {cases} charts of the seed {seed}:\n{string.Join("\n", faults.Take(8))}");
    }

    [Fact]
    public static void TheCheckSeesWhatItLooksFor()
    {
        string? Of(Action<PdfGraphics> draw)
        {
            var pdf = new PdfDocument();
            draw(pdf.AddPage().Graphics);
            return Fault(PageContent.Of(RoundTrip(pdf).Pages[0]), 100, 100);
        }
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 10);
        Equal(null, Of(g => { g.DrawString("One", font, PdfColor.Black, 50, 60); g.DrawString("Two", font, PdfColor.Black, 50, 73); }));
        True(Of(g => { g.DrawString("One", font, PdfColor.Black, 50, 60); g.DrawString("Two", font, PdfColor.Black, 60, 63); })!.Contains("touch"), "two that touch");
        True(Of(g => g.DrawString("One long text", font, PdfColor.Black, 120, 60))!.Contains("leaves"), "one that leaves the chart");
        True(Of(g => { g.DrawLine(PdfPen.Black(2), 45, 45, 80, 65); g.DrawString("One", font, PdfColor.Black, 50, 60); })!.Contains("line goes through"), "one with a line through it");
        True(Of(g => { g.DrawRectangle(null, PdfColor.Black, 60, 50, 30, 30); g.DrawString("One", font, PdfColor.Black, 50, 60); })!.Contains("edge"), "one across the edge of a bar");
    }
}

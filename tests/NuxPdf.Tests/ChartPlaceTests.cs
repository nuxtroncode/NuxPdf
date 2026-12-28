using System.Globalization;
using NuxPdf;
using NuxPdf.Charts;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>Where a chart puts bars, points, ticks and slices, measured on the page with a scale made from the numbers of its axis, and the names and dates it shows (NUXPDF-190).</summary>
public static class ChartPlaceTests
{
    private sealed record Row(object? Label, double? A, double? B = null, double? C = null);

    private static readonly PdfColor[] Usual = [.. new[] { "#2864BB", "#D38000", "#5F237D", "#A56A8F", "#5F1500" }.Select(PdfColor.FromHex)];
    private static readonly PdfColor GridLine = PdfColor.FromHex("#DEDEDE");
    private static bool Same(PdfColor a, PdfColor b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 0.001;

    private static (PageContent Page, string Said) Show(Chart chart, double width = 460, double height = 300, string language = "en-US")
    {
        var pdf = new PdfDocument { Language = language };
        pdf.AddPage().Graphics.DrawChart(chart, 40, 40, width, height);
        string said = string.Join("|", pdf.Warnings.Select(warning => warning.Message));
        return (PageContent.WithoutCircles(RoundTrip(pdf).Pages[0]), said);
    }

    private static string Texts(PageContent page) => string.Join("|", page.Texts.Select(text => text.Value));

    /// <summary>What a place from left to right is worth, from the upright lines of the axis and the numbers beneath their feet.</summary>
    private static Func<double, double> Across(PageContent page)
    {
        var ticks = new List<(double X, double Value)>();
        foreach (var line in page.Lines.Where(line => line.IsVertical && Same(line.Color, GridLine)))
            foreach (var text in page.Texts)
                if (text.Y > line.Y2 && Math.Abs(text.X + text.Width / 2 - line.X1) < 0.05 && double.TryParse(text.Value, NumberStyles.Any, CultureInfo.GetCultureInfo("en-US"), out double value)) ticks.Add((line.X1, value));
        var (low, high) = (ticks.MinBy(tick => tick.Value), ticks.MaxBy(tick => tick.Value));
        True(high.Value > low.Value, "an axis with two numbers");
        return x => low.Value + (x - low.X) / (high.X - low.X) * (high.Value - low.Value);
    }

    // ---- bars ---------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public static void EveryBarEndsWhereItsValueSays(bool horizontal, bool stacked)
    {
        var r = new Random(190);
        for (int round = 0; round < 100; round++)
        {
            double size = Math.Pow(10, r.Next(0, 6));
            // Neither 0 nor next to it, as such a bar is drawn as a hair or not at all.
            double Next() => Math.Round((0.1 + r.NextDouble()) * size * (r.Next(3) == 0 ? -1 : 1), 3);
            Row[] rows = [.. Enumerable.Range(0, r.Next(1, 7)).Select(i => new Row($"N{i}", Next(), Next(), Next()))];
            var chart = Chart.Bar(null, rows, row => row.Label).AddSeries("One", row => row.A).AddSeries("Two", row => row.B).AddSeries("Three", row => row.C);
            // With a target the axis is always there.
            chart.AddTarget("Goal", size / 10);
            (chart.Horizontal, chart.Stacked, chart.Format, chart.ValueRange) = (horizontal, stacked, "#,0.####", (0, size / 10));
            var page = Show(chart).Page;
            var scale = horizontal ? Across(page) : ChartMoreTests.Scale(page);
            double near = Math.Abs(scale(1) - scale(0)) * 0.02;
            var ends = new double[rows.Length, 2];
            for (int s = 0; s < 3; s++)
            {
                var bars = page.Fills.Where(fill => Same(fill.Color, Usual[s])).Skip(1).Select(fill => fill.Area).ToList();
                Equal(rows.Length, bars.Count, "a bar for each value;");
                for (int i = 0; i < rows.Length; i++)
                {
                    double value = new[] { rows[i].A, rows[i].B, rows[i].C }[s]!.Value;
                    int side = value < 0 ? 1 : 0;
                    double from = stacked ? ends[i, side] : 0, to = ends[i, side] = from + value;
                    var (low, high) = horizontal ? (scale(bars[i].X), scale(bars[i].Right)) : (scale(bars[i].Bottom), scale(bars[i].Y));
                    string what = $"round {round}, series {s}, bar {i}: {low} to {high}, and {from} to {to}";
                    True(Math.Abs((value < 0 ? low : high) - to) < near, what);
                    // Between two on each other there is a white line of three quarters of a point.
                    True(Math.Abs((value < 0 ? high : low) - from) < (stacked ? near * 50 : near), what);
                }
            }
            var names = Enumerable.Range(0, rows.Length).Select(i => page.Texts.Single(text => text.Value == $"N{i}")).ToList();
            var first = page.Fills.Where(fill => Same(fill.Color, Usual[0])).Skip(1).Select(fill => fill.Area).ToList();
            for (int i = 1; i < rows.Length; i++) True(horizontal ? names[i].Y > names[i - 1].Y && first[i].Y > first[i - 1].Y : names[i].X > names[i - 1].X && first[i].X > first[i - 1].X, "in the order given");
        }
    }

    [Theory]
    [InlineData(200, 30)]
    [InlineData(90, 120)]
    [InlineData(200, 60)]
    public static void BarsWithoutTheirNamesStandUpright(double width, double height)
    {
        string[] months = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
        Chart Make(string? title) => Chart.Bar(title, months, month => month, month => month.Length);
        var chart = Make(height < 56 || width < 100 ? null : "A title that takes the height\u2028of the bars and is so long that it needs three lines of a chart as narrow as this one is, and more");
        var bars = Show(chart, width, height).Page.Fills;
        Equal(12, bars.Count);
        True(bars[11].Area.X > bars[0].Area.X && Math.Abs(bars[11].Area.Bottom - bars[0].Area.Bottom) < 0.01, "side by side");
        chart.Horizontal = true;
        bars = Show(chart, width, height).Page.Fills;
        True(bars[11].Area.Y > bars[0].Area.Y && Math.Abs(bars[11].Area.X - bars[0].Area.X) < 0.01, "to the right when that is asked for");
    }

    [Fact]
    public static void AtNoHeightDoNamesThatAreNotShownTurnTheBars()
    {
        string[] names = ["Donaudampfschifffahrt", "Internationalisation", "Unbelievably long names"];
        int without = 0, turned = 0;
        for (int series = 1; series <= 4; series++)
            for (int height = 56; height < 150; height++)
            {
                var chart = Chart.Bar("Title", names, name => name);
                for (int s = 0; s < series; s++) chart.AddSeries($"A series with a name {s}", name => name.Length);
                chart.ValueTitle = "Pieces";
                var page = Show(chart, 200, height).Page;
                var bars = page.Fills.Where(fill => Same(fill.Color, Usual[0]) && fill.Area is not { Width: 8, Height: 8 }).Select(fill => fill.Area).ToList();
                bool upright = Math.Abs(bars[0].Bottom - bars[2].Bottom) < 0.01;
                if (page.Texts.Exists(text => text.Value.StartsWith("Pieces", StringComparison.Ordinal))) { True(!upright, "the names turn the bars"); turned++; continue; }
                without++;
                True(upright, $"{series} series at {height}: {Texts(page)}");
            }
        True(without > 5 && turned > 5, $"{without} without names, {turned} with them");
    }

    // ---- lines --------------------------------------------------------------------------------------------------------

    private static List<(double X, double Y)> Points(PageContent page, PdfColor color) =>
        [.. page.Lines.Where(line => Same(line.Color, color) && line.Length > 16.5).SelectMany(line => new[] { (line.X1, line.Y1), (line.X2, line.Y2) }).DistinctBy(point => Math.Round(point.Item1, 1)).OrderBy(point => point.Item1)];

    [Fact]
    public static void TheNumbersBeneathALineAreWhereTheyBelong()
    {
        double[] at = [3, 11, 28, 47, 60];
        var page = Show(Chart.Line(null, at, x => x, x => x)).Page;
        var points = Points(page, Usual[0]);
        double each = (points[^1].X - points[0].X) / 57;
        int seen = 0;
        foreach (var text in page.Texts.Where(text => text.Y > page.Lines.Where(line => Same(line.Color, GridLine)).Max(line => line.Y1) + 5))
        {
            // The first and the last are moved in where they would leave the chart.
            double x = points[0].X + (double.Parse(text.Value, CultureInfo.InvariantCulture) - 3) * each;
            Near(Math.Round(x, 1), Math.Round(text.X + text.Width / 2, 1), text.Value);
            True(page.Lines.Exists(line => line.IsVertical && line.Length < 4 && Math.Abs(line.X1 - x) < 0.05), "a tick at " + text.Value);
            seen++;
        }
        True(seen >= 5, $"{seen} numbers");
        for (int i = 0; i < 5; i++) Near(Math.Round(points[0].X + (at[i] - 3) * each, 1), Math.Round(points[i].X, 1), "a point");
    }

    [Theory]
    [InlineData(5, 11)]
    [InlineData(200, 1)]
    public static void TheDatesBeneathALineAreWhereTheyBelong(int count, int step)
    {
        var start = new DateTime(2027, 1, 4);
        var page = Show(Chart.Line(null, Enumerable.Range(0, count), i => start.AddDays(i * step), i => i)).Page;
        var line = page.Lines.Where(one => Same(one.Color, Usual[0]) && one.Length < 1000).ToList();
        double left = line.Min(one => one.X1), each = (line.Max(one => one.X2) - left) / ((count - 1) * step);
        var ticks = page.Lines.Where(one => one.IsVertical && one.Length is > 2.9 and < 3.1).ToList();
        var texts = page.Texts.Where(text => char.IsLetter(text.Value[0])).ToList();
        Equal(ticks.Count, texts.Count);
        True(ticks.Count >= 5, $"{ticks.Count} ticks");
        for (int i = 0; i < ticks.Count; i++)
        {
            var date = DateTime.ParseExact(texts[i].Value + " 2027", count == 5 ? "MMM d yyyy" : "MMM yyyy", CultureInfo.GetCultureInfo("en-US"));
            Near(Math.Round(left + (date - start).TotalDays * each, 1), Math.Round(ticks[i].X1, 1), texts[i].Value);
            // The first and the last may be moved in.
            True(Math.Abs(ticks[i].X1 - texts[i].X - texts[i].Width / 2) < (i == 0 || i == ticks.Count - 1 ? 25 : 0.11), "its text beneath it");
        }
    }

    [Fact]
    public static void EachLineHasAMarkerOfItsOwn()
    {
        Row[] rows = [new("A", 10, 20, 30), new("B", 15, 25, 35), new("C", 12, 22, 32)];
        var page = Show(Chart.Line(null, rows, r => r.Label).AddSeries("One", r => r.A).AddSeries("Two", r => r.B).AddSeries("Three", r => r.C)).Page;
        // One in the legend and three on the line.
        Equal(4, page.Shapes.Count(shape => Same(shape.Color, Usual[0]) && shape.Points.Count > 4), "circles");
        Equal(4, page.Fills.Count(fill => Same(fill.Color, Usual[1])), "squares");
        Equal(4, page.Shapes.Count(shape => Same(shape.Color, Usual[2]) && shape.Points.Count <= 4), "triangles");
    }

    [Fact]
    public static void AThinnedLineKeepsItsLowestItsHighestAndItsGaps()
    {
        var many = Enumerable.Range(0, 100_000).Select(i => (X: i, Y: i switch { 40_003 => 500.0, 70_007 => -400, 20_000 => (double?)null, _ => 100 + i % 7 })).ToList();
        var chart = Chart.Line(null, many, p => p.X, p => p.Y);
        var page = Show(chart).Page;
        var scale = ChartMoreTests.Scale(page);
        var line = page.Lines.Where(one => Same(one.Color, Usual[0])).ToList();
        True(line.Count < 5000, $"{line.Count} parts");
        Near(500, Math.Round(scale(line.Min(one => Math.Min(one.Y1, one.Y2))), 1), "the highest");
        Near(-400, Math.Round(scale(line.Max(one => Math.Max(one.Y1, one.Y2))), 1), "the lowest");
        int Pieces(IEnumerable<(int X, double? Y)> points) => Parts(Chart.Line(null, points, p => p.X, p => p.Y));
        Equal(2, Pieces(many), "one value that is missing is a gap;");
        Equal(1, Pieces(many.Where(p => p.Y != null)));
        // Every second one is missing: no more gaps than there are places on the paper.
        True(Pieces(many.Select(p => (p.X, p.X % 2 == 0 ? p.Y : null))) < 2500, "as many as can be seen at the most");

        static int Parts(Chart chart)
        {
            string content = Written(chart);
            // The line is the one path with a width of 1.6.
            string from = content[content.IndexOf("1.6 w", StringComparison.Ordinal)..];
            return from[..from.IndexOf(" S", StringComparison.Ordinal)].Split(" m ").Length - 1;
        }
    }

    /// <summary>The operators of the page with a chart.</summary>
    internal static string Written(Chart chart)
    {
        var pdf = new PdfDocument();
        pdf.AddPage().Graphics.DrawChart(chart, 40, 40, 460, 300);
        var contents = RoundTrip(pdf).Pages[0].Dictionary.Get("Contents")!.Resolve();
        return string.Concat((contents is PdfArray several ? several.Items.Select(item => item.Resolve()) : [contents]).Select(stream => System.Text.Encoding.Latin1.GetString(((PdfStream)stream).Decode())));
    }

    [Fact]
    public static void ANameThatHasNoRoomAtTheEdgeIsLeftOutBeforeOthersAreCut()
    {
        string[] names = ["Donaudampfschifffahrtsgesellschaft", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine"];
        var (page, said) = Show(Chart.Line(null, names, name => name, name => name.Length), 300);
        True(Texts(page).EndsWith("|Two|Four|Six|Eight", StringComparison.Ordinal), Texts(page));
        True(said.Contains("5 of its 9 names are not shown") && !said.Contains("cut"), said);
        // Each is beneath its own point: the second, the fourth and so on.
        var points = Points(page, Usual[0]);
        var two = page.Texts.Single(text => text.Value == "Two");
        Near(Math.Round(points[1].X, 1), Math.Round(two.X + two.Width / 2, 1), "beneath the second");
        // Where none has room, one after the other is cut as before.
        (_, said) = Show(Chart.Line(null, Enumerable.Range(0, 6), i => new string('W', 80) + i, i => i), 300);
        True(said.Contains("cut"), said);
    }

    [Fact]
    public static void AVeryLongNameIsCutInNoTime()
    {
        string name = string.Concat(Enumerable.Range(0, 200_000).Select(i => (char)('a' + i % 26)));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var rows = new[] { 1, 2, 3 };
        foreach (var chart in new[] { Chart.Bar(name, rows, i => name + i, i => i).AddLine(name, i => i), Chart.Line(name, rows, i => name + i, i => i), Chart.Pie(name, rows, i => name + i, i => i) })
        {
            if (chart.Kind != ChartKind.Pie) chart.AddTarget(name, 2);
            chart.ValueTitle = name;
            True(Show(chart).Said.Contains("cut for want of room"), "cut");
        }
        InTime(watch.Elapsed.TotalSeconds < 10, $"names of 200,000 letters took {watch.Elapsed}");
    }

    [Fact]
    public static void ACutNameFillsItsRoom()
    {
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 8.2);
        for (int width = 100; width < 400; width += 7)
        {
            string name = string.Concat(Enumerable.Range(0, 300).Select(i => "AVToWaily."[i * 7 % 10]));
            var chart = Chart.Bar(null, new[] { 1, 2 }, i => "N" + i).AddSeries(name, i => i);
            string shown = Show(chart, width).Page.Texts[0].Value;
            True(shown.EndsWith('\u2026') && font.MeasureWidth(shown) <= width - 20, "within it");
            for (int more = 1; more < 6; more++) True(font.MeasureWidth(name[..(shown.Length - 1 + more)] + "\u2026") > width - 20, $"{more} more letters have no room at {width}");
        }
    }

    [Fact]
    public static void NamesBeneathALineAreLeftOutAndNotCut()
    {
        var months = CultureInfo.GetCultureInfo("en-US").DateTimeFormat.MonthNames[..12];
        var (page, said) = Show(Chart.Line("Visitors", months, month => month, month => month.Length), 468);
        True(Texts(page).EndsWith("January|March|May|July|September|November", StringComparison.Ordinal), Texts(page));
        True(said.Contains("6 of its 12 names are not shown") && !said.Contains("Horizontal"), said);
    }

    [Fact]
    public static void ASeriesWithANameHasItInTheLegend()
    {
        foreach (var chart in new[] { Chart.Line("Visitors", new[] { 1, 2 }, i => "N" + i).AddSeries("Shop", i => i), Chart.Bar("Visitors", new[] { 1, 2 }, i => "N" + i).AddSeries("Shop", i => i) })
            True(Texts(Show(chart).Page).StartsWith("Visitors|Shop|", StringComparison.Ordinal), Texts(Show(chart).Page));
    }

    // ---- pies ---------------------------------------------------------------------------------------------------------

    [Fact]
    public static void TheRestOfAPieHasAllThatIsAboveZeroAndNothingElse()
    {
        double[] values = [50, 25, 12, 13, 7, 8, 9, 3, -40, 0];
        var (page, said) = Show(Chart.Pie(null, values.Select((value, i) => (value, i)), one => "N" + one.i, one => one.value));
        True(said.Contains("a value is below 0 and cannot be a slice"), said);
        // 7, 8 and 3 of 127.
        True(Texts(page).EndsWith("Other (3)|18|14.2%", StringComparison.Ordinal), Texts(page));
        var slices = page.Shapes;
        Equal(6, slices.Count);
        var (cx, cy) = slices[0].Points[0];
        double r = cy - slices[0].Points[1].Y, angle = -90;
        double[] parts = [50, 25, 12, 13, 9, 18];
        for (int i = 0; i < 6; i++)
        {
            Near(0, Math.Round(Math.IEEERemainder(Math.Atan2(slices[i].Points[1].Y - cy, slices[i].Points[1].X - cx) * 180 / Math.PI - angle, 360), 1), $"where slice {i} begins");
            angle += parts[i] / 127 * 360;
            var last = slices[i].Points.FindLast(point => Math.Abs(point.X - cx) + Math.Abs(point.Y - cy) > 1);
            Near(0, Math.Round(Math.IEEERemainder(Math.Atan2(last.Y - cy, last.X - cx) * 180 / Math.PI - angle, 360), 1), $"where slice {i} ends");
        }
        True(r > 50, "a pie");
        True(page.Fills.Select(fill => fill.Color).SequenceEqual(slices.Select(slice => slice.Color)), "the squares beside the names have the colors of the slices");
    }

    [Fact]
    public static void AValueWithoutASliceUsesUpNoColor()
    {
        var page = Show(Chart.Pie(null, new[] { 1, 0, 0, 0, 0, 0, 2 }, value => "N", value => value)).Page;
        True(Same(page.Shapes[0].Color, Usual[0]) && Same(page.Shapes[1].Color, Usual[1]), "the first two");
        // With a color for each value they stay with their values.
        var own = Chart.Pie(null, new[] { 1, 0, 2 }, value => "N", value => value);
        own.Colors = [Usual[2], Usual[3], Usual[4]];
        page = Show(own).Page;
        True(Same(page.Shapes[0].Color, Usual[2]) && Same(page.Shapes[1].Color, Usual[4]), "the first and the third");
        // With fewer they are not used up either.
        own.Colors = [Usual[2], Usual[3]];
        var (few, said) = Show(own);
        True(Same(few.Shapes[1].Color, Usual[3]) && said == "", "the second color for the second slice");
    }

    [Fact]
    public static void AValueThatIsNothingBesideTheOthersIsStillAboveZero()
    {
        var page = Show(Chart.Pie(null, new[] { 1.7e308, 1 }, value => value > 5 ? "Large" : "Small", value => value)).Page;
        True(Texts(page).EndsWith("<1%", StringComparison.Ordinal), Texts(page));
        Equal(2, page.Fills.Count, "a square for each");
    }

    // ---- dates and numbers ----------------------------------------------------------------------------------------------

    [Fact]
    public static void TimesOfDayHaveTheirYearAndTheirSeconds()
    {
        DateTime[] years = [new(2026, 3, 5, 9, 0, 0), new(2027, 3, 5, 14, 30, 0), new(2028, 3, 5, 9, 0, 0)];
        string texts = Texts(Show(Chart.Line(null, years, d => d, d => 1)).Page).Replace('\u202F', ' ');
        True(texts.EndsWith("9:00 AM|Mar 5 2026|2:30 PM|Mar 5 2027|9:00 AM|Mar 5 2028", StringComparison.Ordinal), texts);
        texts = Texts(Show(Chart.Bar(null, years, d => d, d => 1)).Page);
        True(texts.Contains("Mar 5 2026") && texts.Contains("Mar 5 2028"), texts);

        var noon = new DateTime(2027, 3, 5, 12, 0, 0);
        foreach (int count in new[] { 5, 100 })
        {
            var times = Show(Chart.Line(null, Enumerable.Range(0, count), i => noon.AddSeconds(10 * i), i => i)).Page.Texts.Where(text => text.Value.Contains(':')).Select(text => text.Value).ToList();
            True(times.Count >= 4 && times.Distinct().Count() == times.Count, string.Join("|", times));
        }
        True(Texts(Show(Chart.Line(null, Enumerable.Range(0, 5), i => noon.AddSeconds(10 * i), i => i)).Page).Contains("12:00:20"), "with its seconds");
    }

    [Fact]
    public static void DatesOfSeveralTimeZonesAreAsFarApartAsTheyWere()
    {
        List<double> Places(params DateTimeOffset[] dates) => Points(Show(Chart.Line(null, dates, d => d, d => 1)).Page, Usual[0]).ConvertAll(point => point.X);
        DateTimeOffset At(int hour, int zone) => new(2027, 6, 1, hour, 0, 0, TimeSpan.FromHours(zone));
        // 10:00, 12:00 and 16:00 in the first one's time.
        var places = Places(At(10, 2), At(6, -4), At(14, 0));
        Near((places[2] - places[0]) / 3, places[1] - places[0], "a third of the way");
        string texts = Texts(Show(Chart.Line(null, new[] { At(10, 2), At(6, -4), At(14, 0) }, d => d, d => 1)).Page).Replace('\u202F', ' ');
        True(texts.EndsWith("10:00 AM|Jun 1|12:00 PM|4:00 PM", StringComparison.Ordinal), texts);
        // One zone: the clock that was given, and not that of Greenwich.
        True(Texts(Show(Chart.Line(null, new[] { At(10, 5), At(12, 5) }, d => d, d => 1)).Page).Contains("10:00"), "its own time");
        // Days of a year with summer time stay days.
        DateTimeOffset[] days = [new(2027, 1, 1, 0, 0, 0, TimeSpan.FromHours(1)), new(2027, 4, 1, 0, 0, 0, TimeSpan.FromHours(2)), new(2027, 7, 1, 0, 0, 0, TimeSpan.FromHours(2))];
        True(Texts(Show(Chart.Line(null, days, d => d, d => 1)).Page).EndsWith("Jan|2027|Apr|Jul", StringComparison.Ordinal), "days");
    }

    [Fact]
    public static void AFormatWithTheZoneWritesThatOfTheDates()
    {
        // Two zones, and neither can be that of the computer in both rounds.
        foreach (int hours in new[] { 5, -7 })
        {
            DateTimeOffset At(int hour, int zone) => new(2027, 6, 1, hour, 0, 0, TimeSpan.FromHours(zone));
            foreach (var dates in new[] { new[] { At(10, hours), At(12, hours), At(16, hours) }, [At(10, hours), At(12, hours + 1), At(16, hours - 1)] })
                foreach (string format in new[] { "HH:mm zzz", "HH:mm K" })
                    foreach (var chart in new[] { Chart.Line(null, dates, d => d, d => 1), Chart.Bar(null, dates, d => d, d => 1) })
                    {
                        chart.LabelFormat = format;
                        var texts = Show(chart).Page.Texts.Where(text => text.Value.Contains(':')).Select(text => text.Value).ToList();
                        string zone = (hours < 0 ? "-" : "+") + $"0{Math.Abs(hours)}:00";
                        True(texts.Count >= 2 && texts.TrueForAll(text => text.EndsWith(zone, StringComparison.Ordinal)), string.Join("|", texts));
                        // An axis may have dates between those given; bars have their own.
                        if (chart.Kind == ChartKind.Bar) Equal("10:00 " + zone, texts[0]);
                    }
        }
        // The first and the last hours there are.
        DateTimeOffset[] ends = [new(DateTime.MinValue.AddHours(1), TimeSpan.Zero), new(DateTime.MaxValue.AddHours(-1), TimeSpan.Zero), new(new DateTime(2027, 1, 1, 5, 0, 0), TimeSpan.FromHours(-9))];
        foreach (var order in new[] { ends, [ends[2], ends[0], ends[1]],
            // Days of several zones: the first day there is does not exist in that of the first one.
            [new(new DateTime(2027, 1, 1), TimeSpan.FromHours(9)), new(DateTime.MinValue, TimeSpan.Zero)] })
        {
            var chart = Chart.Line(null, order, d => d, d => 1);
            chart.LabelFormat = "yyyy zzz";
            Show(chart);
        }
    }

    [Theory]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    [InlineData("th-TH")]
    [InlineData("ja-JP")]
    public static void DatesOutsideTheCalendarOfACultureAreWritten(string culture)
    {
        // Which calendar a culture has by itself differs with the language data of the computer: newer data gives Saudi Arabia the Gregorian one.
        var its = (CultureInfo)CultureInfo.GetCultureInfo(culture).Clone();
        if (culture == "ar-SA") its.DateTimeFormat.Calendar = its.OptionalCalendars.OfType<UmAlQuraCalendar>().First();
        foreach (var dates in new DateTime[][] { [new(1, 1, 1), new(9999, 12, 31)], [new(1850, 1, 1), new(1851, 1, 1)], [new(2070, 3, 1), new(2090, 3, 1)], [new(1899, 5, 3, 7, 1, 2), new(2100, 5, 3)] })
            foreach (string? format in new[] { null, "MMMM yyyy" })
                foreach (var chart in new[] { Chart.Line(null, dates, d => d, d => 1), Chart.Bar(null, dates, d => d, d => 1), Chart.Bar(null, dates, d => DateOnly.FromDateTime(d), d => 1), Chart.Pie(null, dates, d => d, d => 1) })
                {
                    (chart.Culture, chart.LabelFormat) = (its, format);
                    var doc = new Document { Language = "en-US" };
                    doc.AddSection().Add(chart);
                    True(doc.ToArray().Length > 0, "saved");
                }
        // One that its calendar has is written in it.
        var inside = Chart.Bar(null, new[] { new DateTime(2027, 1, 1), new DateTime(2028, 1, 1) }, d => d, d => 1);
        inside.Culture = its;
        if (culture == "ar-SA") True(!Texts(Show(inside).Page).Contains("2027"), "a year of Saudi Arabia");
    }

    [Fact]
    public static void NumbersThatAreNamesHaveNoExponentAndFollowTheirFormat()
    {
        True(Texts(Show(Chart.Bar(null, new[] { 1234567.0, 0.25 }, x => x, x => 1)).Page).EndsWith("1234567|0.25", StringComparison.Ordinal), "all digits");
        var chart = Chart.Line(null, new[] { 1, 2, 3 }, i => i, i => i);
        chart.LabelFormat = "D3";
        True(Texts(Show(chart).Page).EndsWith("001|002|003", StringComparison.Ordinal), Texts(Show(chart).Page));
        chart = Chart.Line(null, new[] { 10, 11, 12 }, i => i, i => i);
        chart.LabelFormat = "X";
        True(Texts(Show(chart).Page).EndsWith("A|B|C", StringComparison.Ordinal), Texts(Show(chart).Page));
        chart = Chart.Line(null, new[] { -2, -1, 0 }, i => i, i => i);
        chart.LabelFormat = "X";
        True(Texts(Show(chart).Page).EndsWith("|FFFFFFFE|FFFFFFFF|0", StringComparison.Ordinal), Texts(Show(chart).Page));
    }

    [Fact]
    public static void AnAxisOfVeryLargeNumbersHasNoRoundingInItsTexts()
    {
        var page = Show(Chart.Line(null, new[] { 1e15, 1e15 + 1, 1e15 + 2 }, x => "N" + (x - 1e15), x => x)).Page;
        var numbers = page.Texts.Where(text => text.Value.StartsWith("1.0", StringComparison.Ordinal)).Select(text => text.Value).ToList();
        True(numbers.Count >= 2 && numbers.TrueForAll(text => text.Length <= 16), string.Join("|", numbers));
    }

    [Theory]
    [InlineData("de", "12 \u20AC")]
    [InlineData("de-CH", "CHF 12")]
    [InlineData("en", "$12")]
    public static void ALanguageWithoutACountryHasTheCurrencyOfItsUsualOne(string language, string expected)
    {
        var chart = Chart.Bar(null, new[] { 12 }, i => "N", i => i);
        chart.Format = "C0";
        Equal(expected, Show(chart, language: language).Page.Texts[0].Value.Replace('\u00A0', ' '));
        chart.Culture = CultureInfo.GetCultureInfo(language);
        Equal(expected, Show(chart, language: "fr-FR").Page.Texts[0].Value.Replace('\u00A0', ' '));
    }
}

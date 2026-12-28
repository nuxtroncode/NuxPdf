using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>Gantt charts and heat maps (NUXPDF-233): where each bar and cell is on the page, its color and what is written, and what is said when something is not shown.</summary>
public static class ChartRowsTests
{
    private sealed record Job(string Name, object? From, object? To, bool Milestone = false);

    private static readonly PdfColor Bar = PdfColor.FromHex("#2864BB"), Mark = PdfColor.FromHex("#3F3F3F"), TodayLine = PdfColor.FromHex("#9A4A00"), GridLine = PdfColor.FromHex("#DEDEDE");
    private static bool Same(PdfColor a, PdfColor b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 0.001;
    private static void Close(double expected, double actual, double by, string what) => True(Math.Abs(expected - actual) <= by, $"{what}: {expected} expected, {actual} drawn");
    private static DateOnly D(int month, int day, int year = 2027) => new(year, month, day);

    private static (PageContent Page, string Said) Show(Chart chart, double width = 500, double height = 400, string language = "en-US", PdfFontFamily? font = null)
    {
        var pdf = new PdfDocument { Language = language };
        pdf.AddPage(new PageSize(600, 800)).Graphics.DrawChart(chart, 40, 40, width, height, font);
        string said = string.Join("|", pdf.Warnings.Select(warning => warning.Message));
        return (PageContent.Of(RoundTrip(pdf).Pages[0]), said);
    }

    private static string Texts(PageContent page) => string.Join("|", page.Texts.Select(text => text.Value));
    private static List<PdfRect> Bars(PageContent page) => [.. page.Fills.Where(fill => Same(fill.Color, Bar)).Select(fill => fill.Area)];
    private static Chart Gantt(params Job[] jobs) => Chart.Gantt(null, jobs, j => j.Name, j => j.From, j => j.To, j => j.Milestone);
    private static string Refused<TError>(Action act) where TError : Exception => Assert.Throws<TError>(act).Message;

    // ---- Gantt charts -------------------------------------------------------------------------------------------------

    [Fact]
    public static void EachTaskIsWhereItsDatesAreAndInItsRow()
    {
        var r = new Random(233);
        for (int round = 0; round < 200; round++)
        {
            var first = D(1, 1).AddDays(r.Next(400));
            int span = r.Next(20, 700);
            Job[] jobs = [.. Enumerable.Range(0, r.Next(2, 15)).Select(i => (i, From: first.AddDays(r.Next(span)))).Select(t => new Job("Task " + t.i, t.From, t.From.AddDays(r.Next(5, 90))))];
            var (page, said) = Show(Gantt(jobs));
            Equal("", said);
            var bars = Bars(page);
            Equal(jobs.Length, bars.Count);
            int from = jobs.Min(j => ((DateOnly)j.From!).DayNumber), to = jobs.Max(j => ((DateOnly)j.To!).DayNumber) + 1;
            double left = bars.Min(bar => bar.X), one = (540 - left) / (to - from);
            for (int i = 0; i < jobs.Length; i++)
            {
                string what = $"round {round}, task {i}";
                Close(left + (((DateOnly)jobs[i].From!).DayNumber - from) * one, bars[i].X, 0.05, what + ", its start");
                // A day is whole: the bar ends with the last one.
                Close(left + (((DateOnly)jobs[i].To!).DayNumber + 1 - from) * one, bars[i].Right, 0.05, what + ", its end");
                var name = page.Texts.Single(text => text.Value == "Task " + i);
                Close(bars[i].Y + bars[i].Height / 2, name.Y - name.Size * 0.36, 0.1, what + ", its name beside it");
                True(name.X < 41 && name.Right < left, what + ", its name at the left");
                if (i > 0) True(bars[i].Y > bars[i - 1].Bottom, what + " beneath the one before");
            }
        }
    }

    [Theory]
    [InlineData(3, "en-US")]
    [InlineData(12, "en-US")]
    [InlineData(45, "en-US")]
    [InlineData(69, "de-DE")]
    [InlineData(69, "en-US")]
    [InlineData(200, "en-US")]
    [InlineData(700, "fr-FR")]
    [InlineData(4000, "en-US")]
    [InlineData(40000, "en-US")]
    public static void TheDatesAboveAreWhereTheyBelong(int days, string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        var start = D(1, 11);
        var (page, _) = Show(Gantt(new Job("All", start, start.AddDays(days - 1))), language: language);
        var bar = Bars(page).Single();
        DateTime At(double x) => start.ToDateTime(default).AddDays((x - bar.X) / bar.Width * days);
        var ticks = page.Lines.Where(line => line.IsVertical && Same(line.Color, GridLine)).Select(line => line.X1).ToList();
        True(days < 5 || ticks.Count >= 3, $"{ticks.Count} lines");
        foreach (double x in ticks)
        {
            // Each line is at a midnight: where a day, a week, a month or a year begins.
            var date = At(x);
            double off = Math.Min((date - date.Date).TotalDays, 1 - (date - date.Date).TotalDays);
            Close(0, off * bar.Width / days, 0.06, $"a line at {date}");
            var day = date.AddHours(12).Date;
            True(days <= 12 || (days <= 70 ? day.DayOfWeek == culture.DateTimeFormat.FirstDayOfWeek || day.Day == 1 || days <= 45 : day.Day == 1), $"{day:d} begins something");
        }
        var axis = page.Texts.Where(text => text.Value != "All").ToList();
        True(axis.Count >= 2, Texts(page));
        if (days <= 70 && days > 45)
            foreach (var text in axis.Where(text => text.Value.All(char.IsDigit)))
                Equal(int.Parse(text.Value, CultureInfo.InvariantCulture), At(ticks.Append(bar.X).MinBy(x => Math.Abs(text.X - 2.5 - x)) + 0.01).Day, "the day at the line beside it;");
        if (days == 200) True(string.Join("|", axis.Select(text => text.Value)) is "Jan|2027|Feb|Mar|Apr|May|Jun|Jul" or "2027|Jan|Feb|Mar|Apr|May|Jun|Jul" or "Jan|Feb|Mar|Apr|May|Jun|Jul|2027", Texts(page));
    }

    [Fact]
    public static void TimesOfADayAreExact()
    {
        DateTime At(int hour, int minute) => new(2027, 5, 6, hour, minute, 0);
        var (page, said) = Show(Gantt(new("Open", At(8, 30), At(9, 0)), new("Talk", At(9, 0), At(12, 30))));
        Equal("", said);
        var bars = Bars(page);
        Close(bars[0].Right, bars[1].X, 0.02, "the second begins where the first ends");
        Close(bars[0].Width * 7, bars[1].Width, 0.1, "seven times as long");
        True(Texts(page).Contains("May 6") && Texts(page).Replace('\u202F', ' ').Contains("9:00 AM"), Texts(page));
        // In the last half hour of a day as well.
        True(Show(Gantt(new Job("Late", At(23, 10), At(23, 40)))).Page.Texts.Count(text => text.Value.Contains(':')) >= 3, "times");
        // One clock for all, that of the first.
        DateTimeOffset In(int hour, int zone) => new(2027, 5, 6, hour, 0, 0, TimeSpan.FromHours(zone));
        bars = Bars(Show(Gantt(new("Berlin", In(10, 2), In(12, 2)), new("New York", In(6, -4), In(8, -4)))).Page);
        Close(bars[0].Right, bars[1].X, 0.02, "12:00 in Berlin is 6:00 in New York");
    }

    [Fact]
    public static void OpenEndsAreMarkedAndTheRestIsAsGiven()
    {
        var (page, said) = Show(Gantt(new("Whole", D(3, 1), D(5, 31)), new("No end", D(4, 1), null), new("No start", null, D(4, 1)), new("No date", null, null), new("One day", D(4, 1), D(4, 1)), new("Turned", D(5, 1), D(4, 1))));
        True(said.Contains("\"Turned\" ends before it starts. It is drawn from the earlier date to the later one"), said);
        var bars = Bars(page);
        Equal(3, bars.Count);
        double left = page.Shapes[1].Area.X, day = bars[0].Width / 92;
        Equal(2, page.Shapes.Count);
        var (open, begun) = (page.Shapes[0], page.Shapes[1]);
        Close(540, open.Area.Right, 0.02, "to the right edge");
        Close(open.Area.Y + open.Area.Height / 2, open.Points.MaxBy(point => point.X).Y, 0.02, "with a point");
        Close(begun.Area.Y + begun.Area.Height / 2, begun.Points.MinBy(point => point.X).Y, 0.02, "with a point at the left");
        True(left < bars[0].X - 1 && open.Area.Right > bars[0].Right + 1, "beyond all dates");
        Close(open.Area.X + day, begun.Area.Right, 0.05, "one begins and one ends on that day");
        Close(day, bars[1].Width, 0.05, "one day");
        Close(31 * day, bars[2].Width, 0.05, "from the earlier to the later");
        True(Texts(page).Contains("No date"), "its name is there");
        said = Show(Gantt(new("A", D(5, 1), D(4, 1)), new("B", D(5, 1), D(4, 1)), new("C", D(5, 1), D(4, 1)))).Said;
        True(said.Contains("\"A\" ends before it starts, as 2 more of its tasks. They are drawn"), said);
    }

    [Fact]
    public static void AMilestoneIsAMarkWithItsDate()
    {
        var (page, said) = Show(Gantt(new("Work", D(3, 1), D(3, 10)), new("Done", null, D(3, 8), true), new("Begun", D(3, 1), null, true)));
        Equal("", said);
        var (bar, marks) = (Bars(page).Single(), page.Shapes.Where(shape => Same(shape.Color, Mark)).Select(shape => shape.Area).ToList());
        Equal(2, marks.Count);
        // In the middle of its day.
        Close(bar.X + bar.Width * 0.75, marks[0].X + marks[0].Width / 2, 0.05, "the eighth day");
        Close(bar.X + bar.Width / 20, marks[1].X + marks[1].Width / 2, 0.05, "the first day");
        var (last, first) = (page.Texts.Single(text => text.Value == "Mar 8"), page.Texts.Single(text => text.Value == "Mar 1"));
        True(last.X > marks[0].Right && first.X > marks[1].Right && last.Right < 540, "at the right");
        var narrow = Gantt(new("Work", D(3, 1), D(3, 30)), new("Done", null, D(3, 30), true));
        True(Show(narrow).Page is var at && at.Texts.Single(text => text.Value == "Mar 30").Right < at.Shapes[0].Area.X, "at the left where the edge is at the right");
        said = Show(Gantt(new("Documents", D(3, 1), D(3, 30)), new("Done", D(3, 15), null, true)), 101).Said;
        True(said.Contains("the date of a milestone is not shown. Make it wider"), said);
    }

    [Fact]
    public static void TodayIsALineWithItsDateWhereItIsAskedForAndInTheChart()
    {
        var chart = Gantt(new Job("Work", D(3, 1), D(3, 10)));
        bool Line(PageContent page) => page.Lines.Exists(line => Same(line.Color, TodayLine));
        True(!Line(Show(chart).Page), "none by itself");
        chart.Today = new DateTime(2027, 3, 4);
        var page = Show(chart).Page;
        var (bar, line) = (Bars(page).Single(), page.Lines.Single(line => Same(line.Color, TodayLine)));
        Close(bar.X + bar.Width * 0.35, line.X1, 0.05, "the middle of the fourth day");
        True(line.Dashed, "dashed");
        var text = page.Texts.Single(text => text.Value == "Mar 4");
        Close(line.X1, text.X + text.Width / 2, 0.05, "its date beneath it");
        True(text.Y > line.Y2, "beneath it");
        chart.Today = new DateTime(2027, 3, 4, 18, 0, 0);
        Close(bar.X + bar.Width * 0.375, Show(chart).Page.Lines.Single(line => Same(line.Color, TodayLine)).X1, 0.05, "with a time at that");
        foreach (var outside in new[] { new DateTime(2027, 2, 28), new DateTime(2027, 3, 11) }) { chart.Today = outside; page = Show(chart).Page; True(!Line(page) && !Texts(page).Contains("Feb"), "not in the chart"); }
        // A task without an end goes on until today.
        var open = Gantt(new Job("Work", D(3, 1), null), new Job("Other", D(3, 1), D(3, 5)));
        open.Today = new DateTime(2027, 3, 20);
        True(Line(Show(open).Page), "the dates reach it");
    }

    [Fact]
    public static void TheFormatOfLabelsIsForTheDatesOfAGanttChart()
    {
        var chart = Chart.Gantt(null, new[] { 1, 2 }, i => i, i => D(i, 1), i => D(i + 3, 1), i => i == 2);
        chart.LabelFormat = "MM/yy";
        string texts = Texts(Show(chart).Page);
        True(texts.Contains("02/27") && texts.Contains("05/27") && page(texts, "1") && page(texts, "2"), texts);
        True(Refused<ArgumentException>(() => chart.LabelFormat = "%").Contains("DateTime"), "one that is for no date");
        static bool page(string all, string one) => all.Split('|').Contains(one);
        // The year stands before the month where the culture has it so.
        var hungarian = CultureInfo.GetCultureInfo("hu-HU");
        string month = new DateTime(2027, 3, 1).ToString(hungarian.DateTimeFormat.YearMonthPattern.Replace("MMMM", "MMM"), hungarian);
        True(month.StartsWith("2027", StringComparison.Ordinal) && Texts(Show(Gantt(new Job("A", D(3, 1), D(3, 9))), language: "hu-HU").Page).Contains(month), "the year first");
    }

    [Fact]
    public static void AGanttChartWithTooLittleRoomSaysWhatIsMissing()
    {
        Job[] many = [.. Enumerable.Range(0, 40).Select(i => new Job("Task " + i, D(1, 1).AddDays(i), D(1, 9).AddDays(i), i == 39))];
        var (page, said) = Show(Gantt(many), height: 150);
        True(said.Contains("of its 40 names are not shown. Give it more height, or add it to a section without a height") && said.Contains("the date of a milestone is not shown"), said);
        Equal(39, Bars(page).Count, "all bars;");
        (_, said) = Show(Gantt(many), height: 60);
        True(said.Contains("60 points high") || said.Contains("names are not shown"), said);
        (_, said) = Show(Gantt(new Job(string.Join(' ', Enumerable.Repeat("long", 100)), D(1, 1), D(1, 9))), height: 90);
        True(said.Contains("a text was cut"), said);
        page = Show(Gantt(many), height: 40).Page;
        Equal((0, 39), (page.Texts.Count, Bars(page).Count));
        Equal("No data", Texts(Show(Gantt()).Page));
        Equal("No data", Texts(Show(Gantt(new Job("A", null, null))).Page));
    }

    [Fact]
    public static void DatesAtTheEndsOfTimeAreDrawn()
    {
        foreach (var jobs in new Job[][] { [new("A", DateTime.MinValue, DateTime.MaxValue)], [new("A", DateTime.MaxValue, null)], [new("A", null, DateTime.MinValue)], [new("A", DateOnly.MaxValue, DateOnly.MaxValue)], [new("A", DateOnly.MinValue, null), new("B", null, DateOnly.MaxValue)] })
            foreach (double width in new[] { 1, 101.0, 500 })
            {
                var chart = Gantt(jobs);
                chart.Today = DateTime.MaxValue;
                True(Show(chart, width).Page.InOrder.Count > 0, "drawn");
            }
    }

    [Fact]
    public static void AScreenReaderIsToldTheTasks()
    {
        var chart = Chart.Gantt("Plan", new Job[] { new("Design", D(1, 11), D(2, 5)), new("Ready", D(2, 5), null, true), new("Support", D(2, 8), null), new("Old", null, D(1, 20)), new("Idea", null, null) }, j => j.Name, j => j.From, j => j.To, j => j.Milestone);
        Equal("Gantt chart: Plan. Design: 11 Jan 2027 \u2013 5 Feb 2027; Ready: 5 Feb 2027; Support: 8 Feb 2027 \u2013; Old: \u2013 20 Jan 2027; Idea: \u2013.", ChartStepsTests.Says(chart));
        chart.Today = new DateTime(2027, 2, 1);
        True(ChartStepsTests.Says(chart).EndsWith("Idea: \u2013. Today: 1 Feb 2027.", StringComparison.Ordinal), ChartStepsTests.Says(chart));
        True(ChartStepsTests.Says(Gantt(new Job("Talk", new DateTime(2027, 5, 6, 9, 0, 0), new DateTime(2027, 5, 6, 9, 45, 0)))).Contains("6 May 2027 09:00 \u2013 6 May 2027 09:45"), "with times");
        Job[] many = [.. Enumerable.Range(0, 41).Select(i => new Job("T" + i, D(1, 1).AddDays(50 - i), D(3, 9).AddDays(i % 7)))];
        True(ChartStepsTests.Says(Gantt([.. many.Take(38)])).Contains("; T20: "), "each of up to 40");
        chart = Gantt(many);
        chart.Height = 600;
        Equal("Gantt chart. 41 tasks, 11 Jan 2027 \u2013 15 Mar 2027. First T0: 20 Feb 2027 \u2013 9 Mar 2027; last T40: 11 Jan 2027 \u2013 14 Mar 2027.", ChartStepsTests.Says(chart));
    }

    // ---- heat maps ----------------------------------------------------------------------------------------------------

    private static double Light(PdfColor c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;

    [Fact]
    public static void EachCellIsInItsRowAndColumnWithItsNumberAndDarkerForMore()
    {
        var r = new Random(233);
        for (int round = 0; round < 20; round++)
        {
            var cells = (from row in Enumerable.Range(0, r.Next(2, 9)) from column in Enumerable.Range(0, 10) select (Row: row, Column: column, Value: r.Next(0, 100))).OrderBy(_ => r.Next()).ToList();
            var (page, said) = Show(Chart.HeatMap(null, cells, c => c.Column, c => 2000 + c.Row, c => c.Value), 500, 300);
            Equal("", said);
            Equal(cells.Count, page.Fills.Count);
            var seen = new List<(int Value, double Light)>();
            foreach (var cell in cells)
            {
                var (column, row) = (page.Texts.First(text => text.Value == cell.Column.ToString(CultureInfo.InvariantCulture) && text.Y < 52), page.Texts.Single(text => text.Value == (2000 + cell.Row).ToString(CultureInfo.InvariantCulture)));
                double x = column.X + column.Width / 2, y = row.Y - 3;
                var fill = page.Fills.Single(fill => fill.Area.X < x && fill.Area.Right > x && fill.Area.Y < y && fill.Area.Bottom > y);
                var text = page.Texts.Single(text => text.X > fill.Area.X && text.Right < fill.Area.Right && text.Y > fill.Area.Y && text.Y < fill.Area.Bottom);
                Equal(cell.Value.ToString(CultureInfo.InvariantCulture), text.Value);
                seen.Add((cell.Value, Light(fill.Color)));
            }
            foreach (var (a, b) in from a in seen from b in seen where a.Value < b.Value select (a, b)) True(a.Light > b.Light, $"{a} {b}");
        }
    }

    [Fact]
    public static void DatesAndNumbersAreSortedAndNamesAreNot()
    {
        (object Column, string Row)[] cells = [(10, "Tue"), (9, "Tue"), (9.5, "Mon"), (10m, "Mon")];
        string texts = Texts(Show(Chart.HeatMap(null, cells, c => c.Column, c => c.Row, c => 1)).Page);
        True(texts.StartsWith("9|9.5|10|Tue|", StringComparison.Ordinal) && texts.IndexOf("Tue", StringComparison.Ordinal) < texts.IndexOf("Mon", StringComparison.Ordinal), texts);
        object[] dates = [D(3, 1), new DateTime(2027, 1, 1), D(2, 1)];
        texts = Texts(Show(Chart.HeatMap(null, dates, d => d, d => "Row", d => 1)).Page);
        True(texts.StartsWith("2027|Jan|Feb|Mar|", StringComparison.Ordinal), texts);
        var chart = Chart.HeatMap(null, dates, d => d, d => 5, d => 1);
        chart.LabelFormat = "yyyy-MM";
        texts = Texts(Show(chart).Page);
        True(texts.StartsWith("2027-01|2027-02|2027-03|5|", StringComparison.Ordinal), texts);
    }

    [Fact]
    public static void AMissingCellIsAnEmptyFrameAndNoZero()
    {
        var page = Show(Chart.HeatMap(null, new[] { (1, "A", 0), (2, "B", 5) }, c => c.Item1, c => c.Item2, c => c.Item3), 300, 80).Page;
        Equal(2, page.Fills.Count, "two cells;");
        Equal(8, page.Lines.Count, "two frames;");
        page = Show(Chart.HeatMap(null, new[] { (1, "A", (int?)null), (2, "B", 5) }, c => c.Item1, c => c.Item2, c => c.Item3), 300, 80).Page;
        Equal(1, page.Fills.Count, "one without a value is missing too;");
        Equal("No data", Texts(Show(Chart.HeatMap(null, new[] { 1 }, c => c, c => c, c => null)).Page));
        Equal("T|7|One|Only", string.Join("|", Texts(Show(Chart.HeatMap("T", new[] { 7 }, c => "Only", c => "One", c => c), 300, 60).Page).Split('|').Order(StringComparer.Ordinal).OrderBy(text => text != "T")), "one cell");
    }

    [Fact]
    public static void WhereNumbersHaveNoRoomThereIsALegendAndASignBelowZero()
    {
        var cells = (from a in Enumerable.Range(0, 7) from b in Enumerable.Range(0, 40) select (a, b, Value: (a * 40 + b) % 9 * 10 - 40)).ToList();
        var chart = Chart.HeatMap(null, cells, c => c.b, c => "Row " + c.a, c => c.Value);
        var (page, said) = Show(chart, 500, 200);
        Equal("", said);
        True(Texts(page).EndsWith("-40|-20|0|20|40", StringComparison.Ordinal), Texts(page));
        int below = cells.Count(c => c.Value < 0);
        Equal(below + 2, page.Lines.Count(line => line.IsHorizontal && line.Length < 8), "a minus in each cell below 0, and two in the legend;");
        // The colors of the legend are those of the cells.
        var legend = page.Fills.Where(fill => fill.Area is { Width: 8, Height: 8 }).ToList();
        Equal(5, legend.Count);
        foreach (var (value, square) in new[] { -40, -20, 0, 20, 40 }.Zip(legend))
            True(cells.Select((c, i) => (c.Value, i)).Where(one => one.Value == value).All(one => Same(page.Fills[one.i].Color, square.Color)), $"the color of {value}");
        // A range has its first and its last color for all beyond it.
        chart.ValueRange = (0, 20);
        page = Show(chart, 500, 200).Page;
        True(Texts(page).Contains("\u2264 0") && Texts(page).Contains("\u2265 20"), Texts(page));
        chart = Chart.HeatMap(null, cells, c => c.b, c => c.a, c => c.Value + 1000000);
        (page, said) = Show(chart, 101, 120);
        True(said.Contains("the numbers of its colors have no room") || Texts(page).Contains("1,000,0"), said + Texts(page));
    }

    [Fact]
    public static void ColorsGivenAreForBelowAndAboveZero()
    {
        var (red, green) = (PdfColor.FromHex("#A01020"), PdfColor.FromHex("#107040"));
        var chart = Chart.HeatMap(null, new[] { -10, 0, 10 }, v => v, v => "Row", v => v);
        chart.Colors = [red, green];
        var colors = Show(chart, 300, 60).Page.Fills.Select(fill => fill.Color).ToList();
        True(Same(colors[0], red) && Same(colors[2], green) && Light(colors[1]) > 0.9, string.Join(" ", colors));
        chart = Chart.HeatMap(null, new[] { 0, 10 }, v => v, v => "Row", v => v);
        chart.Colors = [green];
        colors = [.. Show(chart, 300, 60).Page.Fills.Select(fill => fill.Color)];
        True(Same(colors[1], green) && Light(colors[0]) > 0.8, string.Join(" ", colors));
    }

    [Fact]
    public static void ColumnNamesStandUprightWhereTheyHaveNoRoom()
    {
        string[] names = [.. Enumerable.Range(0, 12).Select(i => "Department number " + (char)('A' + i))];
        var (page, said) = Show(Chart.HeatMap(null, names, n => n, n => "Row", n => n.Length), 300, 200);
        Equal("", said);
        Equal(12, page.Upright.Count);
        for (int i = 0; i < 12; i++)
        {
            Equal(names[i], page.Upright[i].Value);
            Close(page.Fills[i].Area.X + page.Fills[i].Area.Width / 2, page.Upright[i].Room.X + page.Upright[i].Room.Width / 2, 1.5, "above its column");
            True(page.Upright[i].Room.Bottom < page.Fills[i].Area.Y && page.Upright[i].Room.Y > 39.9, "between the edge and the cells");
        }
        Close(page.Upright[0].Room.Bottom, page.Upright[11].Room.Bottom, 0.01, "all begin at the cells");
        // In another script too, measured as it is drawn.
        const string Name = "\u5C71\u7530\u592A\u90CE";
        page = Show(Chart.HeatMap(null, names, n => n == names[3] ? Name + " " + Name : n, n => Name, n => n.Length), 300, 200, font: ChartStepsTests.WithJapanese).Page;
        True(page.Texts.Exists(text => text.Value == Name && text.Font.StartsWith("TestKanji", StringComparison.Ordinal)), "the name of the row");
        True(page.Upright.Exists(text => text.Value.Contains(Name) && text.Font.StartsWith("TestKanji", StringComparison.Ordinal) && Math.Abs(text.Room.Bottom - page.Upright[0].Room.Bottom) < 0.01), "the name of the column");
        said = Show(Chart.HeatMap(null, names, n => n + new string('x', 40), n => "Row", n => n.Length), 300, 300).Said;
        True(said.Contains("12 texts were cut"), said);
        said = Show(Chart.HeatMap(null, Enumerable.Range(0, 100), n => "N" + n, n => "Row", n => n), 300, 300).Said;
        True(said.Contains("of the 100 names of its columns are not shown"), said);
    }

    [Fact]
    public static void TooManyColumnsAndTooLittleHeightAreSaid()
    {
        var (page, said) = Show(Chart.HeatMap(null, Enumerable.Range(0, 2000), i => i % 1000, i => "R" + i / 1000, i => i % 10 / 5), 400, 100);
        True(said.Contains("it has 1000 columns, more than its width can show"), said);
        True(page.Fills.Count < 500, $"{page.Fills.Count} shapes: cells that look the same are one");
        said = Show(Chart.HeatMap(null, Enumerable.Range(0, 80), i => 1, i => "R" + i, i => i), 400, 150).Said;
        True(said.Contains("of its 80 names are not shown. Give it more height, or add it to a section"), said);
        said = Show(Chart.HeatMap("T", Enumerable.Range(0, 80), i => "C" + i % 5, i => "R" + i, i => i), 400, 57).Said;
        True(said.Contains("57 points high"), said);
    }

    [Fact]
    public static void WhatCannotBeInAGridOrOnAnAxisIsRefused()
    {
        var section = new Document().AddSection();
        string twice = Refused<ArgumentException>(() => section.AddHeatMap("T", new[] { (1, "A"), (2, "A"), (1, "A") }, c => c.Item1, c => c.Item2, c => 1));
        True(twice.Contains("objects 1 and 3 are both for the cell in column \"1\" and row \"A\""), twice);
        True(Refused<ArgumentException>(() => section.AddHeatMap("T", new[] { "x" }, c => c, c => c, c => c)).Contains("object 1"), "a text");
        True(Refused<ArgumentException>(() => section.AddGanttChart("T", new[] { "x" }, c => c, c => D(1, 1), c => c)).Contains("The end of object 1 of this chart is of the type String"), "a text for a date");
        True(Refused<ArgumentException>(() => section.AddGanttChart("T", new[] { "x" }, c => c, c => 5, c => D(1, 1))).Contains("The start of object 1"), "a number for a date");
        foreach (var (name, act) in new (string, Action)[]
        {
            ("items", () => section.AddGanttChart<int>("T", null!, c => c, c => null, c => null)), ("label", () => section.AddGanttChart("T", new[] { 1 }, null!, c => null, c => null)),
            ("start", () => section.AddGanttChart("T", new[] { 1 }, c => c, null!, c => null)), ("end", () => section.AddGanttChart("T", new[] { 1 }, c => c, c => null, null!)),
            ("items", () => section.AddHeatMap<int>("T", null!, c => c, c => c, c => c)), ("column", () => section.AddHeatMap("T", new[] { 1 }, null!, c => c, c => c)),
            ("row", () => section.AddHeatMap("T", new[] { 1 }, c => c, null!, c => c)), ("value", () => section.AddHeatMap("T", new[] { 1 }, c => c, c => c, null!)),
        }) Equal(name, Assert.Throws<ArgumentNullException>(act).ParamName, "the name of what is missing;");
        True(Refused<ArgumentOutOfRangeException>(() => section.AddHeatMap("T", new[] { 1 }, c => c, c => c, c => c, height: -1)).Contains("height"), "height");
        True(Refused<ArgumentOutOfRangeException>(() => section.AddGanttChart("T", new[] { 1 }, c => c, c => null, c => null, width: double.NaN)).Contains("width"), "width");
        Equal(0, section.Blocks.Count);
    }

    [Fact]
    public static void AScreenReaderIsToldTheCellsOrTheLowestAndTheHighest()
    {
        Equal("Heat map: Visitors. Mon, 9: 12; Mon, 10: 31.5; Tue, 9: 8.", ChartStepsTests.Says(Chart.HeatMap("Visitors", new[] { ("Mon", 9, 12.0), ("Mon", 10, 31.5), ("Tue", 9, 8) }, c => c.Item2, c => c.Item1, c => c.Item3)));
        Equal("Heat map. 60 values in 4 rows and 15 columns; lowest R0, 1 Jan 2027: 0; highest R3, 15 Jan 2027: 59.", ChartStepsTests.Says(Chart.HeatMap(null, Enumerable.Range(0, 60), i => D(1, 1).AddDays(i % 15), i => "R" + i / 15, i => i)));
    }

    [Fact]
    public static void AnRtfFileHasTheirDescriptions()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddGanttChart("Plan", new[] { "Work" }, x => x, x => D(1, 1), x => D(1, 2));
        section.AddHeatMap("Map", new[] { 5 }, x => "C", x => "R", x => x);
        string rtf = doc.ToRtf();
        True(rtf.Contains("Gantt chart: Plan. Work: 1 Jan 2027") && rtf.Contains("Heat map: Map. R, C: 5."), rtf);
    }

    // ---- fonts, calendars, zones and long names -----------------------------------------------------------------------

    [Fact]
    public static void NamesInAnotherScriptAreMeasuredAndDrawnInTheirFont()
    {
        const string Name = "\u5C71\u7530\u592A\u90CE";
        var gantt = Gantt(new Job(Name, D(1, 1), D(1, 9)), new Job("Ada " + Name, D(1, 3), D(1, 9)));
        gantt.Title = Name;
        var (page, said) = Show(gantt, 300, 200, font: ChartStepsTests.WithJapanese);
        Equal("", said);
        var names = page.Texts.Where(text => text.Value == Name).ToList();
        True(names.Count == 3 && names.TrueForAll(text => text.Font.StartsWith("TestKanji", StringComparison.Ordinal)), Texts(page));
        // The bars begin beyond the longer name, which is measured in both fonts.
        Close(names.Max(text => text.Right) + 10, Bars(page).Min(bar => bar.X), 0.1, "the names and the bars");
    }

    [Theory]
    [InlineData("fa-IR")]
    [InlineData("ar-SA")]
    [InlineData("th-TH")]
    public static void MonthsAndYearsAreThoseOfTheCalendar(string language)
    {
        var culture = language switch { "fa-IR" => ChartStepsTests.In<PersianCalendar>(language), "ar-SA" => ChartStepsTests.In<UmAlQuraCalendar>(language), _ => ChartStepsTests.In<ThaiBuddhistCalendar>(language) };
        var calendar = culture.DateTimeFormat.Calendar;
        foreach (int days in new[] { 200, 2500 })
        {
            var start = D(1, 11);
            var chart = Gantt(new Job("All", start, start.AddDays(days - 1)));
            chart.Culture = culture;
            var page = Show(chart).Page;
            var bar = Bars(page).Single();
            var ticks = page.Lines.Where(line => line.IsVertical && Same(line.Color, GridLine)).Select(line => line.X1).ToList();
            True(ticks.Count > 4, $"{ticks.Count} lines");
            foreach (double x in ticks)
            {
                var day = start.ToDateTime(default).AddDays((x - bar.X) / bar.Width * days).AddHours(12).Date;
                Equal(1, calendar.GetDayOfMonth(day), $"{day:d} begins a month in {language};");
            }
        }
    }

    [Fact]
    public static void DatesBeyondACalendarAreWrittenInTheOther()
    {
        (PageContent Page, string Said) Dated(Chart chart)
        {
            chart.Culture = ChartStepsTests.In<UmAlQuraCalendar>("ar-SA");
            return Show(chart);
        }
        // The calendar of Saudi Arabia is from 1900 to 2077. Today is in the same one as the tasks.
        var chart = Gantt(new("A", D(1, 1, 2076), D(6, 1, 2076)), new("B", D(1, 1, 2078), D(6, 1, 2079)));
        chart.Today = new DateTime(2077, 5, 4);
        var (page, said) = Dated(chart);
        True(!said.Contains("chart"), said);
        True(page.Texts.Exists(text => text.Value.Contains("2078")) && ChartStepsTests.Says(chart).Contains("2079"), Texts(page));
        // The axis of these goes beyond its first and last day, and the tasks do not.
        foreach (var (from, to) in new[] { (D(5, 3, 1900), D(6, 1, 1900)), (D(5, 3, 1900), D(6, 1, 1905)), (D(10, 1, 2077), D(11, 16, 2077)), (D(5, 1, 1900), D(11, 16, 2077)) })
        {
            True(!Dated(Gantt(new("A", from, to), new("B", from, null))).Said.Contains("chart"), "all of it is shown");
            True(!Dated(Chart.HeatMap(null, new[] { from, to }, d => d, d => "Row", d => 1)).Said.Contains("chart"), "all of it is shown");
        }
        page = Dated(Chart.HeatMap(null, new[] { D(1, 1, 2076), D(1, 1, 2078) }, d => d, d => "Row", d => 1)).Page;
        True(page.Texts.Exists(text => text.Value == "2078"), Texts(page));
    }

    [Fact]
    public static void AFormatHasTheZoneOfTheDatesAndWholeNumbers()
    {
        // And not that of the computer.
        DateTimeOffset At(int day) => new(2027, 5, day, 9, 0, 0, TimeSpan.FromHours(-9.5));
        var chart = Gantt(new Job("A", At(3), At(5)), new Job("M", At(4), At(4), true));
        chart.LabelFormat = "d zzz";
        True(Texts(Show(chart).Page).Contains("4 -09:30"), Texts(Show(chart).Page));
        chart = Chart.HeatMap(null, new[] { 3, 4 }, d => At(d), d => "Row", d => d);
        chart.LabelFormat = "d zzz";
        True(Texts(Show(chart).Page).Contains("4 -09:30"), Texts(Show(chart).Page));
        chart = Chart.HeatMap(null, new[] { 3, 14 }, d => d, d => "Row", d => d);
        chart.LabelFormat = "D3";
        True(Texts(Show(chart).Page).Contains("003|014"), Texts(Show(chart).Page));
        foreach (string wrong in new[] { "{0:N0}", "yyyy", "N100" }) Refused<ArgumentException>(() => chart.LabelFormat = wrong);
        Refused<ArgumentException>(() => Gantt(new Job("A", At(3), At(5))).LabelFormat = "{0:d}");
    }

    [Fact]
    public static void AVeryLongNameIsCutInNoTime()
    {
        string name = new('n', 200_000);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        True(Show(Gantt(new Job(name, D(1, 1), D(1, 9)), new Job(name + "2", D(1, 1), D(1, 9)))).Said.Contains("2 texts were cut"), "a warning");
        True(Show(Chart.HeatMap(null, Enumerable.Range(0, 3), i => i + name, i => name, i => i)).Said.Contains("4 texts were cut"), "a warning");
        InTime(watch.Elapsed.TotalSeconds < 10, $"six names took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public static void DatesWithoutRoomAreSaid()
    {
        var chart = Gantt(new Job("A", D(1, 1), D(1, 2)));
        chart.LabelFormat = "dddd d MMMM yyyy 'and a long text after it'";
        True(Show(chart, 150, 80).Said.Contains("its dates have no room. Make it wider"), Show(chart, 150, 80).Said);
    }

    [Theory]
    [InlineData(220, "d MMM yyyy")]
    [InlineData(300, "dddd, d MMMM yyyy")]
    [InlineData(200, "d MMM")]
    [InlineData(150, "MMM yy")]
    [InlineData(150, null)]
    public static void ADateStandsAboveTheBarsOrIsSaidToHaveNoRoom(double width, string? format)
    {
        for (int days = 0; days < 12; days++)
            for (int day = 1; day < 8; day++)
            {
                DateOnly from = D(3, day, 2026), to = from.AddDays(days);
                var chart = Gantt(new Job("A", from, to), new Job("B", from.AddDays(days / 3), to));
                chart.LabelFormat = format;
                var (page, said) = Show(chart, width);
                var dates = page.Texts.Where(text => text.Value is not ("A" or "B")).ToList();
                Equal(dates.Count == 0, said.Contains("its dates have no room. Make it wider"), $"{from} to {to}: {Texts(page)} {said}");
                if (format is null or "MMM yy") continue;
                // Each is a day of the chart, and stands where that day begins or, over a single day, in it.
                foreach (var date in dates)
                    True(Enumerable.Range(0, days + 1).Any(d => from.AddDays(d).ToString(format, CultureInfo.GetCultureInfo("en-US")) == date.Value), $"{date.Value} is not in {from} to {to}");
            }
        var one = Gantt(new Job("A", D(3, 2, 2026), D(3, 5, 2026)), new Job("B", D(3, 3, 2026), D(3, 6, 2026)));
        one.LabelFormat = "d MMM yyyy";
        var shown = Show(one, 220).Page;
        Equal("2 Mar 2026", shown.Texts.Single(text => text.Value.Length > 1).Value);
        Close(Bars(shown)[0].X + 2.5, shown.Texts.Single(text => text.Value.Length > 1).X, 0.05, "where the chart begins");
    }

    [Fact]
    public static void AMilestoneThatEndsBeforeItStartsHasOneDateInAllPlaces()
    {
        var chart = Gantt(new Job("Work", D(3, 1), D(3, 20)), new Job("Done", D(3, 15), D(3, 5), true));
        var (page, said) = Show(chart);
        string date = page.Texts.Last().Value;
        True(date.Contains("15") && said.Contains($"\"Done\" ends before it starts. It is drawn on the later date, {date}") && !said.Contains("earlier"), date + said);
        True(ChartStepsTests.Says(chart).EndsWith("Done: 15 Mar 2027.", StringComparison.Ordinal), ChartStepsTests.Says(chart));
        // Its date has room at neither side, and that is counted by the date it is drawn on.
        chart = Gantt(new Job("Work", D(3, 1), D(3, 3)), new Job("Done", D(3, 2), D(3, 1), true));
        chart.LabelFormat = "dddd, d MMMM yyyy";
        (page, said) = Show(chart, 250);
        Equal(!page.Texts.Any(text => text.Value.Contains("2 March") && text.Y > Bars(page)[0].Bottom), said.Contains("the date of a milestone is not shown"), said);
    }

    [Theory]
    [InlineData(-20, 60)]
    [InlineData(-60, 20)]
    [InlineData(-17, 37)]
    public static void AValueBeyondARangeAroundZeroHasTheColorOfItsEnd(int from, int to)
    {
        var chart = Chart.HeatMap(null, Enumerable.Range(0, 101 * 3), i => i % 101 - 50, i => i / 101, i => i % 101 * 2 - 100);
        chart.ValueRange = (from, to);
        var (page, said) = Show(chart, 500, 200);
        Equal("", said);
        var legend = page.Fills.Where(fill => fill.Area is { Width: 8, Height: 8 }).ToList();
        var row = page.Fills.Where(fill => fill.Area.Height > 9).OrderBy(fill => fill.Area.Y).ThenBy(fill => fill.Area.X).ToList();
        True(Same(row[0].Color, legend[0].Color), "the lowest of all");
        True(Same(row.First(fill => Math.Abs(fill.Area.Y - row[0].Area.Y) < 1 && fill.Area.Right > 538).Color, legend[^1].Color), "the highest of all");
        True(Texts(page).Contains($"\u2264 {from}") && Texts(page).EndsWith($"\u2265 {to}", StringComparison.Ordinal), Texts(page));
        // The end that is further from 0 is the darkest, and the other as strong as its distance.
        True(Light(legend[0].Color) < Light(legend[^1].Color) == -from > to, "by both ends");
    }

    [Fact]
    public static void TheLegendEndsWhereTheRangeDoes()
    {
        string Legend(double from, double to)
        {
            var chart = Chart.HeatMap(null, Enumerable.Range(0, 101 * 3), i => i % 101, i => "Row " + i / 101, i => i % 101 - 10);
            chart.ValueRange = (from, to);
            return string.Join("|", Show(chart, 500, 200).Page.Texts.SkipWhile(text => text.Value != "Row 2").Skip(1).Select(text => text.Value));
        }
        Equal("\u2264 0|10|20|30|\u2265 40", Legend(0, 40));
        Equal("\u2264 0|10|20|30|\u2265 37", Legend(0, 37));
        // 40 is left out beside 41.
        Equal("\u2264 0|10|20|30|\u2265 41", Legend(0, 41));
        Equal("\u2264 0.25|10|20|30|\u2265 37.5", Legend(0.25, 37.5));
    }

    [Fact]
    public static void TheSameDistanceFromZeroIsAsStrongOnBothSides()
    {
        // -10 of a grid that goes to 40 is weak: as 10 is.
        var fills = Show(Chart.HeatMap(null, new[] { -10, 0, 40 }, i => i, i => "Row", i => i), 300, 60).Page.Fills;
        True(Light(fills[0].Color) > 0.75 && Light(fills[2].Color) < 0.3, $"{Light(fills[0].Color)} and {Light(fills[2].Color)}");
        // And 10 of one that goes down to -40.
        fills = Show(Chart.HeatMap(null, new[] { -40, 0, 10 }, i => i, i => "Row", i => i), 300, 60).Page.Fills;
        True(Light(fills[2].Color) > 0.6 && Light(fills[0].Color) < 0.45, $"{Light(fills[0].Color)} and {Light(fills[2].Color)}");
    }

    [Fact]
    public static void CellsThatTouchAndLookTheSameAreOneShape()
    {
        var page = Show(Chart.HeatMap(null, Enumerable.Range(0, 400), i => i, i => "Row", i => i / 100), 300, 80).Page;
        var cells = page.Fills.Where(fill => fill.Area.Height > 9).Select(fill => fill.Area).OrderBy(area => area.X).ToList();
        Equal(4, cells.Count);
        for (int i = 1; i < 4; i++) { Close(cells[i - 1].Right, cells[i].X, 0.02, "without a gap"); Close(cells[0].Width, cells[i].Width, 0.02, "as wide"); }
        Close(340, cells[3].Right, 0.05, "to the edge");
    }
}

using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>Waterfalls and progress bars (NUXPDF-233): where each bar is on the page, what is written at it, and what is said when something is not shown.</summary>
public static class ChartStepsTests
{
    private sealed record Step(object? Name, object? Value, bool IsTotal = false);

    private static readonly PdfColor Up = PdfColor.FromHex("#2864BB"), Down = PdfColor.FromHex("#D38000"), Whole = PdfColor.FromHex("#3F3F3F"), Track = PdfColor.FromHex("#ECECEC");
    private static bool Same(PdfColor a, PdfColor b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 0.001;
    private static void Close(double expected, double actual, double by, string what) => True(Math.Abs(expected - actual) <= by, $"{what}: {expected} expected, {actual} drawn");

    private static (PageContent Page, string Said) Show(Chart chart, double width = 460, double height = 300, string language = "en-US", PdfFontFamily? font = null)
    {
        var pdf = new PdfDocument { Language = language };
        pdf.AddPage(new PageSize(600, 800)).Graphics.DrawChart(chart, 40, 40, width, height, font);
        string said = string.Join("|", pdf.Warnings.Select(warning => warning.Message));
        return (PageContent.Of(RoundTrip(pdf).Pages[0]), said);
    }

    private static string Texts(PageContent page) => string.Join("|", page.Texts.Select(text => text.Value));
    private static List<PdfRect> Bars(PageContent page, params PdfColor[] colors) => [.. page.Fills.Where(fill => colors.Any(color => Same(color, fill.Color))).Select(fill => fill.Area)];
    private static Chart Waterfall(Step[] steps, bool totals = false, string? title = null) => totals ? Chart.Waterfall(title, steps, s => s.Name, s => s.Value, s => s.IsTotal) : Chart.Waterfall(title, steps, s => s.Name, s => s.Value);
    /// <summary>What a screen reader is told of a chart in a document, which an RTF file has in its place.</summary>
    internal static string Says(Chart chart, string language = "en-US")
    {
        var doc = new Document { Language = language };
        doc.AddSection().Add(chart);
        var pdf = RoundTrip(doc.Render());
        return ((NuxPdf.Objects.PdfString)Figures(pdf).Single().Get("Alt")!.Resolve()).ToText();
    }
    internal static List<NuxPdf.Objects.PdfDictionary> Figures(PdfDocument pdf)
    {
        var found = new List<NuxPdf.Objects.PdfDictionary>();
        void Look(NuxPdf.Objects.PdfDictionary element)
        {
            if (element.GetName("S") == "Figure") found.Add(element);
            var kids = element.Get("K")?.Resolve();
            foreach (var kid in kids is NuxPdf.Objects.PdfArray list ? list.Items.Select(item => item.Resolve()) : kids is null ? [] : [kids]) if (kid is NuxPdf.Objects.PdfDictionary child) Look(child);
        }
        Look(pdf.Catalog.GetDict("StructTreeRoot")!);
        return found;
    }

    // ---- waterfalls ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void EachStepGoesFromTheSumBeforeItToTheSumAfterIt(bool right)
    {
        var r = new Random(233);
        for (int round = 0; round < 200; round++)
        {
            Step[] steps = [.. Enumerable.Range(0, r.Next(2, 10)).Select(i => i > 0 && r.Next(4) == 0 ? new Step("N" + i, null, true) : new Step("N" + i, r.Next(1, 500) * (r.Next(2) == 0 ? -1 : 1)))];
            var chart = Waterfall(steps, totals: true);
            chart.Horizontal = right;
            var (page, said) = Show(chart, 500);
            Equal("", said);
            double Low(PdfRect bar) => right ? bar.X : -bar.Bottom;
            double High(PdfRect bar) => right ? bar.Right : -bar.Y;
            var all = page.Fills.Select(fill => (fill.Color, fill.Area)).ToList();
            // A total of nothing has no bar.
            double sum = 0;
            var expected = new List<(double From, double To, PdfColor Color, string Name)>();
            foreach (var step in steps)
            {
                double before = sum;
                if (!step.IsTotal) sum += (int)step.Value!;
                if (!step.IsTotal || sum != 0) expected.Add((step.IsTotal ? 0 : before, sum, step.IsTotal ? Whole : sum > before ? Up : Down, (string)step.Name!));
            }
            Equal(expected.Count, all.Count);
            // The first bar stands on 0 and gives the scale.
            double one = (High(all[0].Area) - Low(all[0].Area)) / Math.Abs(expected[0].To), zero = expected[0].To > 0 ? Low(all[0].Area) : High(all[0].Area);
            for (int i = 0; i < expected.Count; i++)
            {
                var (from, to, color, name) = expected[i];
                string what = $"round {round}, bar {i}";
                Close(zero + Math.Min(from, to) * one, Low(all[i].Area), 0.6, what);
                Close(zero + Math.Max(from, to) * one, High(all[i].Area), 0.6, what);
                True(Same(color, all[i].Color), what + " has its color");
                var text = page.Texts.Single(text => text.Value == name);
                Close(right ? all[i].Area.Y + all[i].Area.Height / 2 : all[i].Area.X + all[i].Area.Width / 2, right ? text.Y - text.Size * 0.36 : text.X + text.Width / 2, 0.1, what + ", its name");
            }
            True(expected[^1].To == 0 || High(all.MaxBy(bar => High(bar.Area)).Area) - Low(all.MinBy(bar => Low(bar.Area)).Area) > 150, "the bars take the room there is");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AThinLineLeadsFromEachBarToTheNext(bool right)
    {
        var chart = Waterfall([new("A", 10), new("B", 5), new("C", null), new("D", -8)]);
        chart.Horizontal = right;
        var page = Show(chart).Page;
        var bars = page.Fills.Select(fill => fill.Area).ToList();
        Equal(4, bars.Count, "the step without a value has none;");
        var lines = page.Lines.Where(line => line.Width < 0.7 && (right ? line.IsVertical : line.IsHorizontal)).ToList();
        Equal(4, lines.Count);
        // The level after A, after B, after C, which is that of B, and after D.
        double Level(PageContent.Line line) => right ? line.X1 : line.Y1;
        double End(PdfRect bar, bool up) => right ? up ? bar.Right : bar.X : up ? bar.Y : bar.Bottom;
        Close(End(bars[0], true), Level(lines[0]), 0.05, "after the first");
        Close(End(bars[1], true), Level(lines[1]), 0.05, "after the second");
        Close(End(bars[1], true), Level(lines[2]), 0.05, "after the one without a value");
        Close(End(bars[2], false), Level(lines[3]), 0.05, "after the step down");
        Close(right ? bars[2].Y : bars[2].X, right ? lines[2].Y2 : lines[2].X2, 0.05, "to the edge of the next bar");
    }

    [Fact]
    public static void TheStartIsATotalAndTheEndIsAdded()
    {
        Step[] steps = [new("Opening", 48200m), new("Sales", 31500m), new("Rent", -6200m), new("Repairs", 0m)];
        var (page, said) = Show(Waterfall(steps, title: "Cash"));
        Equal("", said);
        Equal("Cash|48,200|Opening|+31,500|Sales|-6,200|Rent|0|Repairs|73,500|Total", string.Join("|", page.Texts.Select((text, i) => (text, i)).OrderBy(one => one.i == 0 ? 0 : Math.Round(one.text.X + one.text.Width / 2)).ThenBy(one => one.text.Y).Select(one => one.text.Value)));
        Equal(2, Bars(page, Whole).Count);
        var chart = Waterfall(steps);
        chart.TotalText = "Endbestand";
        True(Texts(Show(chart).Page).Contains("Endbestand"), "its name in another language");
        chart.TotalText = null;
        page = Show(chart).Page;
        True(!Texts(page).Contains("73,500") && Bars(page, Whole).Count == 1, "none when it is not wanted");
        True(!Texts(Show(Waterfall(steps, totals: true)).Page).Contains("Total"), "none where the program says which are totals");
    }

    [Fact]
    public static void ATotalWithoutAValueIsTheSumSoFar()
    {
        var page = Show(Waterfall([new("Revenue", 90), new("Costs", -35), new("Gross", null, true), new("Taxes", -5.5), new("Net", null, true)], totals: true)).Page;
        True(Texts(page).Contains("55.0") && Texts(page).Contains("49.5"), Texts(page));
        // 0.1 + 0.2 - 0.3 is nothing.
        page = Show(Waterfall([new("A", 0.1), new("B", 0.2), new("C", -0.3), new("D", null, true)], totals: true)).Page;
        Equal(0, Bars(page, Whole).Count);
        True(page.Texts.Exists(text => text.Value is "0" or "0.0"), Texts(page));
    }

    [Fact]
    public static void AGivenTotalThatDoesNotAgreeIsDrawnAsItIsAndSaid()
    {
        var (page, said) = Show(Waterfall([new("Start", 100, true), new("Up", 50), new("End", 170, true), new("Down", -20)], totals: true));
        True(said.Contains("\"End\" is given as 170, and the steps before it come to 150"), said);
        var bars = page.Fills.Select(fill => fill.Area).ToList();
        Close(bars[0].Height * 1.7, bars[2].Height, 0.1, "as given");
        Close(bars[2].Y, bars[3].Y, 0.05, "the next step goes on from it");
        Equal("", Show(Waterfall([new("Start", 0.1, true), new("Up", 0.2), new("End", 0.3, true)], totals: true)).Said);
    }

    [Fact]
    public static void ATotalAtTheEndThatNobodySaidIsOneIsNoticed()
    {
        Step[] steps = [new("Start", 100), new("Up", 50), new("Down", -20), new("End", 130)];
        string said = Show(Waterfall(steps)).Said;
        True(said.Contains("\"End\"", StringComparison.Ordinal) && said.Contains("give total a function", StringComparison.Ordinal), said);
        Equal("", Show(Waterfall([.. steps[..3], new("End", 130, true)], totals: true)).Said);
        Equal("", Show(Waterfall(steps[..3])).Said);
        // Of two, the second is as large as the first by chance.
        Equal("", Show(Waterfall([new("A", 5), new("B", 5)])).Said);
    }

    [Fact]
    public static void NamesOrValuesWithoutRoomTurnItToTheRight()
    {
        bool Right(Step[] steps, double width) => Show(Waterfall(steps), width).Page is var page && Bars(page, Up, Down, Whole) is var bars && Math.Abs(bars[0].X - bars[^1].X) < 0.01;
        Step[] few = [new("A", 1000), new("B", -300)];
        True(!Right(few, 300), "upright");
        True(Right([new("Internationalisation of the shop", 1000), new("B", -300)], 180), "a long name");
        True(Right([.. Enumerable.Range(0, 9).Select(i => new Step("N" + i, 123456 + i))], 300), "long values");
        var (page, said) = Show(Waterfall([new("Internationalisation of the shop", 1000), new("B", -300)]), 180);
        True(said == "" && Texts(page).Contains("of the shop"), "all of it is there: " + Texts(page) + said);
    }

    [Fact]
    public static void WhatHasNoRoomIsLeftOutAndSaid()
    {
        Step[] many = [.. Enumerable.Range(0, 40).Select(i => new Step("Name " + i, 1000 + i))];
        var chart = Waterfall(many);
        chart.Horizontal = false;
        var (page, said) = Show(chart, 200);
        True(said.Contains("of its 41 names are not shown") && said.Contains("leave Horizontal out"), said);
        True(page.Lines.Count(line => line.IsHorizontal && Same(line.Color, PdfColor.FromHex("#DEDEDE"))) >= 3, "the axis stands for the values");
        (_, said) = Show(Waterfall(many), 300, 200);
        True(said.Contains("names are not shown") && said.Contains("too low for its values"), said);
        (page, said) = Show(Waterfall([new("A long name, a long name, a long name, a long name, a long name, a long name", 12)]), 110, 90);
        True(said.Contains("cut for want of room"), said);
        // Without a height it has room for all, but for a name longer than three lines.
        var doc = new Document();
        doc.AddSection().Add(Waterfall(many));
        doc.Render();
        Equal(0, doc.Warnings.Count);
    }

    [Fact]
    public static void VeryLargeAndVerySmallValuesAreDrawn()
    {
        foreach (double size in new[] { 1e-300, 1e-7, 1e8, 1e200, 1.7e308 })
        {
            var (page, _) = Show(Waterfall([new("A", size), new("B", size), new("C", -size)]));
            True(Bars(page, Up, Down, Whole).Count >= 3 && page.Texts.TrueForAll(text => !text.Value.Contains("\u221E") && !text.Value.Contains("NaN")), $"{size}: {Texts(page)}");
        }
    }

    [Fact]
    public static void ColorsAndRangeAndFormatAreThoseGiven()
    {
        var green = PdfColor.FromHex("#107040");
        var chart = Waterfall([new("A", 10), new("B", 5), new("C", -3)]);
        chart.Colors = [green];
        chart.Format = "C1";
        var page = Show(chart).Page;
        Equal((1, 1, 2), (Bars(page, green).Count, Bars(page, Down).Count, Bars(page, Whole).Count));
        True(Texts(page).Contains("+$5.0") && Texts(page).Contains("$12.0"), Texts(page));
        double before = Bars(page, Whole)[0].Height;
        chart.ValueRange = (0, 100);
        True(Bars(Show(chart).Page, Whole)[0].Height < before / 5, "with a range, bars of several charts can be compared");
        chart.Culture = CultureInfo.GetCultureInfo("sv-SE");
        chart.Format = null;
        True(Texts(Show(chart).Page).Contains(chart.Culture.NumberFormat.NegativeSign + "3"), "the minus of the culture");
    }

    [Fact]
    public static void ALowOneIsItsBarsAloneAndOneWithoutValuesSaysSo()
    {
        var page = Show(Waterfall([new("A", 10), new("B", 5)], title: "T"), 200, 40).Page;
        Equal((0, 3), (page.Texts.Count, page.Fills.Count));
        True(Bars(page, Up)[0].X > Bars(page, Whole)[0].Right, "side by side");
        Equal("T|No data", Texts(Show(Waterfall([], title: "T")).Page));
        Equal("T|No data", Texts(Show(Waterfall([new("A", null, true)], title: "T")).Page));
        Equal("Waterfall chart: T. No data.", Says(Waterfall([], title: "T")));
    }

    [Fact]
    public static void AScreenReaderIsToldEveryStepOrTheEnds()
    {
        Equal("Waterfall chart: Cash. Opening: 100; Sales: +20.5; Rent: -30; Gifts: \u2013; Total: 90.5.", Says(Waterfall([new("Opening", 100), new("Sales", 20.5), new("Rent", -30), new("Gifts", null)], title: "Cash.")));
        Equal("Waterfall chart. Jan 2027: 5; Feb 2028: +1; Total: 6.", Says(Waterfall([new(new DateOnly(2027, 1, 1), 5), new(new DateOnly(2028, 2, 1), 1)])));
        Equal("Waterfall chart. 41 values from N0: 1,000 to Total: 1,516; lowest step N7: -41; highest step N39: +39.",
            Says(Waterfall([.. Enumerable.Range(0, 40).Select(i => new Step("N" + i, i == 0 ? 1000 : i == 7 ? -41 : i > 34 || i < 7 ? i : i % 27))])));
    }

    [Fact]
    public static void WhatIsNoNumberIsRefusedAndNothingIsAdded()
    {
        var section = new Document().AddSection();
        string Refused<TError>(Action act) where TError : Exception => Assert.Throws<TError>(act).Message;
        True(Refused<ArgumentException>(() => section.AddWaterfallChart("T", new[] { "1", "2" }, x => x, x => x)).Contains("object 1"), "a text");
        True(Refused<ArgumentException>(() => section.AddWaterfallChart("T", new[] { 1, double.NaN }, x => x, x => x)).Contains("object 2"), "no number");
        True(Refused<ArgumentNullException>(() => section.AddWaterfallChart<int>("T", null!, x => x, x => x)).Contains("items"), "items");
        True(Refused<ArgumentNullException>(() => section.AddWaterfallChart("T", new[] { 1 }, null!, x => x)).Contains("label"), "label");
        True(Refused<ArgumentNullException>(() => section.AddWaterfallChart("T", new[] { 1 }, x => x, null!)).Contains("value"), "value");
        True(Refused<ArgumentOutOfRangeException>(() => section.AddWaterfallChart("T", new[] { 1 }, x => x, x => x, width: -1)).Contains("width"), "width");
        True(Refused<ArgumentException>(() => section.AddProgressBar("half", 1)).Contains("The value of a progress bar is of the type String"), "a text");
        True(Refused<ArgumentException>(() => section.AddProgressBar(1, double.PositiveInfinity)).Contains("The goal of a progress bar is Infinity"), "no end");
        True(Refused<ArgumentOutOfRangeException>(() => section.AddProgressBar(1, 1, height: double.NaN)).Contains("height"), "height");
        Equal(0, section.Blocks.Count);
        var chart = section.AddWaterfallChart("T", new[] { 1, 2 }, x => x, x => x, width: 200, height: 100);
        Equal((200.0, 100.0), (chart.Width!.Value, chart.Height!.Value));
        True(ReferenceEquals(chart, section.Blocks.Single()), "it is in the section");
    }

    // ---- progress bars ------------------------------------------------------------------------------------------------

    [Fact]
    public static void ABarIsAsLongAsItsShare()
    {
        for (int value = 1; value <= 100; value++)
        {
            var (page, said) = Show(Chart.ProgressBar(value * 3, 300m), 240, 12);
            Equal("", said);
            var frame = page.Lines.Where(line => line.IsVertical).Select(line => line.X1).ToList();
            var bar = Bars(page, Up).Single();
            Close(value / 100.0, (bar.Right - bar.X) / (frame.Max() - frame.Min() + 0.5), 0.003, value + "%");
            Equal(value + "%", page.Texts.Single().Value);
            Close(280, page.Texts.Single().Right, 0.05, "the percent ends at the right");
            Equal(0, page.Shapes.Count, "no point;");
            True(Bars(page, Track).Single().X < 41, "at the left");
        }
    }

    [Theory]
    [InlineData(172, 200, "86%", "86% (172 / 200)")]
    [InlineData(0, 200, "0%", "0% (0 / 200)")]
    [InlineData(0.4, 100, "<1%", "<1%")]
    [InlineData(99.6, 100, ">99%", ">99%")]
    [InlineData(199.999, 200, ">99%", ">99% (199.999 / 200)")]
    [InlineData(1, 1, "100%", "100%")]
    [InlineData(1.3, 1, "130%", "130%")]
    [InlineData(-5, 100, "-5%", "-5%")]
    [InlineData(-0.1, 100, "<0%", "<0%")]
    [InlineData(-0.0, 200, "0%", "0% (0 / 200)")]
    [InlineData(99.4, 100, ">99%", ">99%")]
    [InlineData(99.0, 100, "99%", "99%")]
    [InlineData(null, 200, "\u2013", "\u2013 (\u2013 / 200)")]
    [InlineData(12, null, "\u2013", "\u2013 (12 / \u2013)")]
    [InlineData(12, 0, "\u2013", "\u2013 (12 / 0)")]
    [InlineData(12, -4, "\u2013", "\u2013 (12 / -4)")]
    [InlineData(null, null, "\u2013", "\u2013")]
    public static void ThePercentIsNeverMoreThanIsTrue(object? value, object? goal, string text, string says)
    {
        var (page, said) = Show(Chart.ProgressBar(value, goal), 200, 14);
        Equal("", said);
        Equal(text, page.Texts.Single().Value);
        Equal(says, Says(Chart.ProgressBar(value, goal)));
        double share = value is null || goal is null || Convert.ToDouble(goal, CultureInfo.InvariantCulture) <= 0 ? 0 : Convert.ToDouble(value, CultureInfo.InvariantCulture) / Convert.ToDouble(goal, CultureInfo.InvariantCulture);
        Equal(share > 0 ? 1 : 0, Bars(page, Up).Count, "a bar only for something;");
        Equal(share > 1 ? 1 : 0, page.Shapes.Count, "a point beyond the goal;");
        if (share > 1) True(page.Shapes[0].Area.Right > page.Lines.Where(line => line.IsVertical).Max(line => line.X1) + 2 && page.Shapes[0].Area.Right < page.Texts[0].X, "it goes beyond the frame and not into the percent");
    }

    [Fact]
    public static void ASumThatMissesTheGoalByItsRoundingAloneHasReachedIt()
    {
        double sum = 0;
        for (int i = 0; i < 2000; i++) sum += 0.1;
        // Below the goal and above it.
        True(sum != 200 && 0.7 + 0.2 + 0.1 < 1 && 4.35 * 100 < 435, "they are not the goal itself");
        foreach (var (value, goal) in new (double, double)[] { (sum, 200), (200, sum), (0.7 + 0.2 + 0.1, 1), (4.35 * 100, 435) })
            foreach (string? format in new[] { null, "P1" })
            {
                var chart = Chart.ProgressBar(value, goal);
                chart.Format = format;
                var page = Show(chart, 200, 14).Page;
                Equal(format is null ? "100%" : "100.0%", page.Texts.Single().Value);
                Equal(0, page.Shapes.Count, "no point;");
            }
        // What is truly less or more stays so.
        Equal(">99%", Show(Chart.ProgressBar(999_999.99, 1_000_000), 200, 14).Page.Texts.Single().Value);
        Equal(1, Show(Chart.ProgressBar(1_000_000.01, 1_000_000), 200, 14).Page.Shapes.Count);
    }

    [Fact]
    public static void AProgressBarOfInfiniteWidthIsRefused()
    {
        var section = new Document().AddSection();
        Equal("width", Assert.Throws<ArgumentOutOfRangeException>(() => section.AddProgressBar(1, 2, double.PositiveInfinity)).ParamName);
    }

    [Fact]
    public static void StepsAsWrittenAreSeenAndComeToTheTotals()
    {
        string Written(string? format, params double[] amounts)
        {
            var chart = Waterfall([.. amounts.Select((amount, i) => new Step("Step " + i, (decimal)amount))]);
            chart.Format = format;
            return string.Join("|", Show(chart).Page.Texts.Where(text => text.Value != "Total" && !text.Value.StartsWith("Step", StringComparison.Ordinal)).OrderBy(text => text.X).Select(text => text.Value));
        }
        Equal("1,000.0|+0.4|+0.4|+0.4|1,001.2", Written(null, 1000, 0.4, 0.4, 0.4));
        Equal("698.8|+2.6|701.4", Written(null, 698.8, 2.6));
        Equal("1,000.00|+0.04|1,000.04", Written(null, 1000, 0.04));
        Equal("1,000.25|+1.25|1,001.50", Written(null, 1000.25, 1.25));
        // No more decimals than are needed, and none where two are not enough.
        Equal("1,000|+400|1,400", Written(null, 1000.2, 400.1));
        Equal("1,000|+0|1,000", Written(null, 1000, 0.004));
        Equal("1,000|+0|+0|+0|1,001", Written("N0", 1000, 0.4, 0.4, 0.4));
        // A total that is given and is another one has a warning, and the others still agree.
        var (page, said) = Show(Waterfall([new("Step A", 698.8m, true), new("Step B", 2.6m), new("Step C", null, true), new("Step D", 800, true)], totals: true));
        True(said.Contains("is given as 800") && page.Texts.Exists(text => text.Value == "701.4"), string.Join("|", Texts(page)));
        // Where the sums cannot agree, the decimals that show the smallest step.
        Equal("1,000.0|+0.3|+0.3|+0.3|1,001.0", Written(null, 1000, 0.3333, 0.3333, 0.3334));
    }

    [Fact]
    public static void ATotalThatIsWrongByLessThanOneIsSaid()
    {
        string said = Show(Waterfall([new("Start", 100, true), new("Up", 50), new("End", 150.4m, true)], totals: true)).Said;
        True(said.Contains("\"End\" is given as 150.4, and the steps before it come to 150"), said);
    }

    [Fact]
    public static void ASumBeyondTheLargestNumberIsSaid()
    {
        var chart = Chart.Waterfall(null, new[] { 1.7e308, 1.7e308, 1e308 }, v => "Step", v => v);
        True(Show(chart).Said.Contains("with \"Step\" its sum is larger than any number, and the largest number is drawn"), Show(chart).Said);
    }

    [Fact]
    public static void AFormatDecidesTheDecimalsAndStaysTrue()
    {
        string Of(double value, string format, string language = "en-US") { var chart = Chart.ProgressBar(value, 1); chart.Format = format; return Show(chart, 200, 14, language).Page.Texts.Single().Value; }
        Equal("99.6%", Of(0.996, "P1"));
        Equal("<100.0%", Of(0.9996, "P1"));
        Equal(">0.0%", Of(0.0001, "P1"));
        Equal("0.5", Of(0.5, "0.0"));
        Equal(0.45.ToString("P0", CultureInfo.GetCultureInfo("de-DE")), Of(0.45, "P0", "de-DE"));
    }

    [Fact]
    public static void InATableTheBarsAreEquallyLongAndOnTheLineOfTheText()
    {
        (string Name, int? Now)[] goals = [("One", 7), ("Two", 100), ("Three", null), ("Four", 130), ("Five", 999)];
        var doc = new Document { Title = "Goals", FontSize = 9 };
        var table = doc.AddSection().AddTable<(string Name, int? Now)>(CultureInfo.InvariantCulture);
        table.AddColumn("Name", goal => goal.Name);
        table.AddColumn("Reached", (cell, goal) => cell.AddProgressBar(goal.Now, 100).SpaceAfter = 0, width: 150);
        table.AddRows(goals);
        var page = PageContent.Of(RoundTrip(doc.Render()).Pages[0]);
        Equal(0, doc.Warnings.Count);
        var frames = Bars(page, Track);
        Equal(5, frames.Count);
        foreach (var frame in frames) { Close(frames[0].Width, frame.Width, 0.01, "as long as the first"); Close(frames[0].X, frame.X, 0.01, "one beneath the other"); }
        foreach (var (name, percent) in new[] { ("One", "7%"), ("Two", "100%"), ("Three", "\u2013"), ("Four", "130%"), ("Five", "999%") })
        {
            var (a, b) = (page.Texts.Single(text => text.Shown == name), page.Texts.Single(text => text.Shown == percent));
            Close(a.Y, b.Y, 0.05, "on one line");
            Close(9, b.Size, 0.001, "in the size of the text");
        }
        // Rows of a line of text do not become higher.
        double row = page.Texts.Single(text => text.Shown == "Two").Y - page.Texts.Single(text => text.Shown == "One").Y;
        var plain = new Document { Title = "Goals", FontSize = 9 };
        var names = plain.AddSection().AddTable<(string Name, int? Now)>(CultureInfo.InvariantCulture);
        names.AddColumn("Name", goal => goal.Name);
        names.AddRows(goals);
        var only = PageContent.Of(RoundTrip(plain.Render()).Pages[0]);
        Close(only.Texts.Single(text => text.Shown == "Two").Y - only.Texts.Single(text => text.Shown == "One").Y, row, 0.05, "the height of a row");
    }

    [Fact]
    public static void APercentWithoutRoomIsSaid()
    {
        var (page, said) = Show(Chart.ProgressBar(1, 2), 40, 12);
        Equal(0, page.Texts.Count);
        True(said.Contains("the percent, 50%, has no room beside its bar. Make it wider"), said);
        Close(0.5, Bars(page, Up).Single().Width / (Bars(page, Track).Single().Width + 0.5), 0.02, "the bar is there");
        (_, said) = Show(Chart.ProgressBar(1, 2), 100, 5);
        True(said.Contains("wider and higher"), said);
        foreach (double width in new[] { 0.5, 1, 3, 30 }) foreach (double height in new[] { 0.5, 2, 50 }) Show(Chart.ProgressBar(3, 2), width, height);
    }

    [Fact]
    public static void AnRtfFileHasTheirDescriptions()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddWaterfallChart("Cash", new[] { 5, -2 }, x => "N" + x, x => x);
        section.AddProgressBar(3, 4);
        string rtf = doc.ToRtf();
        True(rtf.Contains("Waterfall chart: Cash. N5: 5; N-2: -2; Total: 3.") && rtf.Contains("75% (3 / 4)"), rtf);
    }

    // ---- fonts --------------------------------------------------------------------------------------------------------

    /// <summary>A font that has the four characters of a Japanese name, and Arimo with it.</summary>
    internal static readonly PdfFontFamily WithJapanese = PdfFontFamily.Arimo.WithFallback(new PdfFontFamily(PdfFontFace.FromBytes(TestFonts.WithCharacters(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "Test Kanji", "\u5C71\u7530\u592A\u90CE ", "Regular"))));

    [Fact]
    public static void NamesInAnotherScriptAreInTheFontThatHasThem()
    {
        const string Name = "\u5C71\u7530\u592A\u90CE";
        foreach (var chart in new[] { Waterfall([new(Name, 10), new("Ada " + Name, -5)], title: Name), Chart.Bar(Name, new[] { Name, "Ada " + Name }, x => x, x => x.Length) })
            foreach (bool right in new[] { false, true })
            {
                chart.Horizontal = right;
                var pdf = new PdfDocument();
                pdf.AddPage(new PageSize(600, 800)).Graphics.DrawChart(chart, 40, 40, 300, 200, WithJapanese);
                Equal(0, pdf.Warnings.Count);
                var page = PageContent.Of(RoundTrip(pdf).Pages[0]);
                Equal(3, page.Texts.Count(text => text.Value == Name && text.Font.StartsWith("TestKanji", StringComparison.Ordinal)), Texts(page));
                if (right) continue;
                // Measured as they are drawn: "Ada" and the name are in the middle of their bar together.
                var bar = page.Fills[1].Area;
                var (ada, name) = (page.Texts.Single(text => text.Value == "Ada "), page.Texts.Last(text => text.Value == Name));
                Close(ada.Right, name.X, 0.05, "one after the other");
                Close(bar.X + bar.Width / 2, (ada.X + name.Right) / 2, 0.1, "in the middle");
            }
        var one = Show(Chart.ProgressBar(1, 2), 200, 14, font: WithJapanese).Page;
        Equal("50%", one.Texts.Single().Value);
    }

    /// <summary>A culture with one of its calendars. Which it has by itself differs with the language data of the computer.</summary>
    internal static CultureInfo In<TCalendar>(string name) where TCalendar : Calendar
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo(name).Clone();
        culture.DateTimeFormat.Calendar = culture.OptionalCalendars.OfType<TCalendar>().First();
        return culture;
    }

    [Fact]
    public static void DatesBeyondACalendarAreWrittenInTheOther()
    {
        // The calendar of Saudi Arabia ends in 2077.
        var chart = Chart.Waterfall("Cash", Enumerable.Range(0, 3), i => new DateOnly(2076 + i, 1, 1), i => i + 1);
        chart.Culture = In<UmAlQuraCalendar>("ar-SA");
        True(Says(chart).Contains("2078"), Says(chart));
        var page = Show(chart, 300, 200).Page;
        True(page.Texts.Exists(text => text.Value == "2078"), string.Join("|", page.Texts.Select(text => text.Value)));
    }

    [Fact]
    public static void AVeryLongNameIsCutInNoTime()
    {
        string name = new('n', 200_000);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Show(Chart.Waterfall(null, Enumerable.Range(0, 3), i => name + i, i => i + 1), 300, 200);
        InTime(watch.Elapsed.TotalSeconds < 5, $"three names took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public static void WaterfallsWithTheSameRangeHaveTheSameLengths()
    {
        var r = new Random(233);
        int axes = 0, mixed = 0, right = 0;
        for (int round = 0; round < 800; round++)
        {
            double width = r.Next(110, 420), height = r.Next(70, 240);
            int count = r.Next(1, 7), below = r.Next(3) == 0 ? -40 : 0;
            bool? asked = r.Next(3) switch { 0 => true, 1 => false, _ => null };
            string word = string.Join(" ", Enumerable.Repeat("Name", r.Next(1, 4)));
            var lengths = new List<(double Length, bool Axis)>();
            for (int k = 0; k < 2; k++)
            {
                // The values of the second one are wide, where that decides between an axis and values on the bars.
                var chart = Waterfall([.. Enumerable.Range(0, count + 1).Select(i => new Step($"{word} {i}", i == 0 ? 70 : Math.Round(r.NextDouble() * 20 / count, asked == false ? k * 5 : 0)))]);
                (chart.ValueRange, chart.Horizontal, chart.Format) = ((below, 100), asked, "0.#####");
                var page = Show(chart, width, height).Page;
                var bar = Bars(page, Whole)[0];
                bool across = Bars(page, Whole)[0].X == Bars(page, Whole)[1].X;
                right += across ? 1 : 0;
                lengths.Add((across ? bar.Width : bar.Height, page.Lines.Exists(line => Same(line.Color, PdfColor.FromHex("#DEDEDE")))));
            }
            Close(lengths[0].Length, lengths[1].Length, 0.02, $"round {round}, {width} x {height}, {count + 2} bars, to the right {asked}, below {below}, \"{word}\", {lengths[0].Axis} and {lengths[1].Axis}");
            foreach (var (_, axis) in lengths) axes += axis ? 1 : 0;
            mixed += lengths[0].Axis != lengths[1].Axis ? 1 : 0;
        }
        True(axes > 50 && mixed > 20 && right > 100, $"{axes} with an axis, {mixed} rounds with one of each, {right} to the right");
    }

    [Fact]
    public static void FortyValuesAreReadOutAndOfMoreTheEnds()
    {
        string of(int steps) => Says(Waterfall([.. Enumerable.Range(0, steps).Select(i => new Step("S" + i, 1))]));
        // The end is one of them.
        True(of(39).Contains("S20: +1") && !of(40).Contains("S20: +1") && of(40).Contains("41 values from S0: 1 to Total: 40"), of(40));
    }

    [Fact]
    public static void WithoutAnAxisTheHighestSumFillsTheRoom()
    {
        // 52 is far below the number at which an axis would end.
        foreach (int below in new[] { 0, -31 })
        {
            var chart = Waterfall([new("A", 52), new("B", below - 52), new("C", 1)]);
            foreach (double height in new[] { 200.0, 40 })
            {
                var page = Show(chart, 300, height).Page;
                var bars = Bars(page, Up, Down, Whole);
                double top = height < 56 ? 40.6 : 40 + page.Texts[0].Size * 1.25 + 0.1, bottom = height < 56 ? 40 + height - 0.6 : page.Texts.Find(text => text.Value == "A")!.Y - 2 * page.Texts[0].Size;
                True(bars.Min(bar => bar.Y) <= top && bars.Max(bar => bar.Bottom) >= bottom, $"{height} high, down to {below}: from {bars.Min(bar => bar.Y)} to {bars.Max(bar => bar.Bottom)}, and there is room from {top} to {bottom}");
            }
        }
    }

    [Fact]
    public static void TheNumbersOfAnAxisAreAtTheirHeight()
    {
        // The range ends between two numbers of the axis, and the first bar at one of them.
        var chart = Waterfall([new("A", 40), new("B", 1.123456), new("C", 2.123456)]);
        // With a range its wide values do not turn it to the right.
        (chart.ValueRange, chart.Format) = ((0, 55), "0.######");
        var page = Show(chart, 120, 200).Page;
        var bar = Bars(page, Whole)[0];
        var forty = page.Texts.Single(text => text.Value == "40");
        Close(bar.Y, page.Lines.Where(line => Same(line.Color, PdfColor.FromHex("#DEDEDE"))).MinBy(line => Math.Abs(line.Y1 - forty.Y))!.Y1, 0.05, "the line of 40");
        Close(bar.Y, forty.Y - forty.Size * 0.36, 0.2, "and its number");
    }
}

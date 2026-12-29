using System.Globalization;
using System.Numerics;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>Bar charts, line charts and pies (NUXPDF-190). Random ones, and whether their texts touch, are in <see cref="ChartRandomTests"/>.</summary>
public static class ChartTests
{
    private sealed record Row(object? Label, double? A, double? B = null, double? C = null);

    private static readonly PdfColor[] Usual = [.. new[] { "#2864BB", "#D38000", "#5F237D", "#A56A8F", "#5F1500", "#385A37" }.Select(InFile)];
    private static readonly PdfColor Grey = InFile("#465656"), White = PdfColor.White;

    /// <summary>The color as a file has it, with four decimals.</summary>
    private static PdfColor InFile(string hex) => PdfColor.FromHex(hex) is var c ? new PdfColor(Math.Round(c.R, 4), Math.Round(c.G, 4), Math.Round(c.B, 4)) : default;

    private static Row[] Rows(params double?[] values) => [.. values.Select((value, i) => new Row(((char)('A' + i)).ToString(), value))];
    private static Row[] Months(params double[] values) => [.. values.Select((value, i) => new Row(new DateOnly(2027, 1, 1).AddMonths(i), value))];

    private static (PageContent Page, string Said, Chart Chart, PdfDocument Pdf) Show(Func<Section, Chart> add, Action<Document>? change = null)
    {
        var doc = new Document();
        change?.Invoke(doc);
        var chart = add(doc.AddSection());
        var pdf = RoundTrip(doc.Render());
        return (PageContent.Of(pdf.Pages[0]), string.Join("|", doc.Warnings.Select(warning => $"{warning.Kind}: {warning.Message}")), chart, pdf);
    }

    private static string Texts(PageContent page) => string.Join("|", page.Texts.Select(text => text.Value));
    private static List<PageContent.Fill> Bars(PageContent page, int series = 0) => [.. page.Fills.Where(fill => fill.Color == Usual[series])];
    private static string Says(PdfDocument pdf) => string.Join("|", Elements(pdf).Where(element => element.Role == "Figure").Select(element => element.AltText));
    private static List<(string Role, string? AltText, PdfDictionary? Attributes)> Elements(PdfDocument pdf)
    {
        var all = new List<(string, string?, PdfDictionary?)>();
        void Walk(PdfDictionary element)
        {
            all.Add((element.GetName("S") ?? "", (element.Get("Alt")?.Resolve() as PdfString)?.ToText(), element.GetDict("A")));
            var kids = element.Get("K")?.Resolve();
            foreach (var kid in kids is PdfArray list ? list.Items.Select(item => item.Resolve()) : kids is null ? [] : [kids]) if (kid is PdfDictionary child) Walk(child);
        }
        Walk(pdf.Catalog.GetDict("StructTreeRoot")!);
        return all;
    }

    // ---- bars --------------------------------------------------------------------------------------------------------

    [Fact]
    public static void BarsAreAsHighAsTheirValuesAndCarryThem()
    {
        var (page, said, _, _) = Show(section => section.AddBarChart("Sales", Rows(10, 20, 40), r => r.Label, r => r.A));
        Equal("Sales|10|20|40|A|B|C", Texts(page));
        var bars = Bars(page);
        Equal(3, bars.Count);
        Near(bars[0].Area.Height * 2, bars[1].Area.Height, "twice the value");
        Near(bars[0].Area.Height * 4, bars[2].Area.Height, "four times the value");
        Near(bars[0].Area.Bottom, bars[2].Area.Bottom, "they stand on one line");
        for (int i = 0; i < 3; i++)
        {
            var (value, name) = (page.Texts[i + 1], page.Texts[i + 4]);
            Near(bars[i].Area.X + bars[i].Area.Width / 2, value.X + value.Width / 2, "the value is above the middle of its bar");
            Near(value.X + value.Width / 2, name.X + name.Width / 2, "and the name beneath it");
            True(value.Y < bars[i].Area.Y && name.Y > bars[i].Area.Bottom, "above and beneath");
        }
        Equal("", said);
    }

    [Fact]
    public static void ABarBelowZeroHangsFromTheLine()
    {
        var (page, _, _, _) = Show(section => section.AddBarChart(null, Rows(10, -5, null), r => r.Label, r => r.A));
        var bars = Bars(page);
        Equal(2, bars.Count, "nothing for a value that is not there;");
        Near(bars[0].Area.Bottom, bars[1].Area.Y, "they meet at 0");
        Near(bars[0].Area.Height, bars[1].Area.Height * 2);
        Equal("10|-5|A|B|C", Texts(page));
    }

    [Fact]
    public static void SeveralSeriesStandSideBySideOrOnEachOther()
    {
        Row[] rows = [new("Q1", 30, 20, 10), new("Q2", 40, 10, -10)];
        Chart Add(Section section, bool stacked)
        {
            var chart = section.AddBarChart("Orders", rows, r => r.Label).AddSeries("North", r => r.A).AddSeries("South", r => r.B).AddSeries("Online", r => r.C);
            chart.Stacked = stacked;
            return chart;
        }
        var beside = Show(section => Add(section, false)).Page;
        var legend = beside.Fills.Take(3).ToList();
        Equal("North|South|Online", string.Join("|", beside.Texts.Skip(1).Take(3).Select(text => text.Value)));
        True(legend.Select(fill => fill.Color).SequenceEqual(Usual.Take(3)), "the legend has the colors of the bars");
        var first = beside.Fills.Skip(3).Take(3).ToList();
        True(first[0].Area.Right <= first[1].Area.X && first[1].Area.Right <= first[2].Area.X, "side by side");

        var on = Show(section => Add(section, true)).Page.Fills.Skip(3).ToList();
        Equal(6, on.Count);
        Near(on[0].Area.X, on[1].Area.X, "on each other");
        True(on[1].Area.Bottom <= on[0].Area.Y + 0.01 && on[2].Area.Bottom <= on[1].Area.Y + 0.01, "each on the one before");
        Near(on[0].Area.Bottom, on[5].Area.Y, "one below 0 hangs from the line", 1.6);
    }

    private static void Near(double expected, double actual, string what = "", double by = 0.02) { if (Math.Abs(expected - actual) > by) throw new Exception($"{what}: expected {expected} but was {actual}"); }

    [Fact]
    public static void LongNamesTurnTheBarsAndADateNeverDoes()
    {
        var names = new[] { "Opening hours at the weekend and in the evening", "Delivery time", "Choice of vegetarian dishes in the canteen", "Parking", "Friendliness", "Internationalization of the website" };
        var rows = names.Select((name, i) => new Row(name, 60 - i * 8)).ToArray();
        var (page, said, _, _) = Show(section => section.AddBarChart("Answers", rows, r => r.Label, r => r.A));
        var bars = Bars(page);
        for (int i = 1; i < bars.Count; i++)
        {
            Near(bars[0].Area.X, bars[i].Area.X, "they begin on one line");
            True(bars[i].Area.Y > bars[i - 1].Area.Bottom && bars[i].Area.Width < bars[i - 1].Area.Width, "beneath each other, and shorter");
        }
        Equal("", said, "and every name is there;");
        Equal(string.Join(" ", names), string.Join(" ", page.Texts.Where(text => text.X < bars[0].Area.X && text.Value != "Answers").Select(text => text.Value)));

        var upright = Show(section => { var chart = section.AddBarChart("Answers", rows, r => r.Label, r => r.A); chart.Horizontal = false; return chart; });
        Near(Bars(upright.Page)[0].Area.Bottom, Bars(upright.Page)[5].Area.Bottom, "upright as asked");
        True(upright.Said.StartsWith("ChartIncomplete: Page 1: The chart \"Answers\": ", StringComparison.Ordinal) && upright.Said.Contains("cut for want of room", StringComparison.Ordinal), upright.Said);

        var many = Enumerable.Range(0, 48).Select(i => new Row(new DateOnly(2024, 1, 1).AddMonths(i), i + 1)).ToArray();
        var dates = Show(section => section.AddBarChart(null, many, r => r.Label, r => r.A));
        Near(Bars(dates.Page)[0].Area.Bottom, Bars(dates.Page)[47].Area.Bottom, "dates are beneath upright bars");
        Equal("", dates.Said, "a date that is left out follows from the others;");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public static void NumbersWiderThanTheRoomLeaveTheBarsWhereTheyBelong(int sign)
    {
        var pdf = new PdfDocument();
        var chart = Chart.Bar(null, Rows(6e14 * sign, 3e14 * sign), r => r.Label, r => r.A);
        (chart.Format, chart.Horizontal, chart.ValueRange) = ("P2", true, sign > 0 ? (0, 6e14) : (-6e14, 0));
        pdf.AddPage().Graphics.DrawChart(chart, 100, 100, 110, 100);
        var page = PageContent.Of(RoundTrip(pdf).Pages[0]);
        var bars = Bars(page);
        Near(bars[0].Area.Width, bars[1].Area.Width * 2, "one is twice as long as the other");
        Near(sign > 0 ? bars[0].Area.X : bars[0].Area.Right, sign > 0 ? bars[1].Area.X : bars[1].Area.Right, "from one line, on the side of their values");
        True(bars[0].Area.Width > 20 && page.Texts.All(text => text.X > 99 && text.X + text.Width < 211), Texts(page));
    }

    // ---- lines -------------------------------------------------------------------------------------------------------

    [Fact]
    public static void ALineKeepsTheDistancesOfDatesSortsThemAndHasGaps()
    {
        var start = new DateOnly(2027, 3, 1);
        Row[] rows = [new(start.AddDays(10), 4), new(start, 0), new(start.AddDays(2), 8), new(start.AddDays(4), null), new(start.AddDays(8), 8)];
        var (page, _, _, _) = Show(section => section.AddLineChart("Visitors", rows, r => r.Label, r => r.A));
        var line = page.Lines.Where(one => one.Color == Usual[0]).ToList();
        Equal(2, line.Count, "two parts, with a gap between them;");
        Near((line[1].X2 - line[1].X1) * 4, line[1].X1 - line[0].X2 - (line[0].X2 - line[0].X1) * 2 + (line[0].X2 - line[0].X1) * 3, "distances are true");
        Near(line[0].X2 - line[0].X1, line[1].X2 - line[1].X1, "two days are two days");
        Near(line[0].Y2, line[1].Y1, "8 is as high as 8");
        True(line[0].Y1 > line[1].Y2 && line[1].Y2 > line[1].Y1, "0 is lower than 4, and 4 than 8");
        Equal("Visitors|0|2|4|6|8|Mar 1|2027|Mar 3|Mar 5|Mar 9|Mar 11", Texts(page));
    }

    [Fact]
    public static void ASharpCornerOfALineHasNoPointBeyondItsValue()
    {
        var page = new PdfDocument().AddPage();
        page.Graphics.DrawChart(Chart.Line(null, Rows(1, 9, 1, 9), r => r.Label, r => r.A), 0, 0, 200, 100);
        page.Graphics.DrawLine(PdfPen.Black(1), 0, 0, 1, 1);
        string content = page.Graphics.ContentSoFar;
        int round = content.IndexOf("1 j", StringComparison.Ordinal), line = content.IndexOf(" RG", round, StringComparison.Ordinal);
        True(round > 0 && line > round && content.LastIndexOf("Q", StringComparison.Ordinal) > line, "round corners for the line, and for nothing that comes after the chart: " + content);
    }

    [Fact]
    public static void AValueBetweenTwoGapsIsADot()
    {
        var rows = Enumerable.Range(0, 200).Select(i => new Row(i, i % 2 == 0 ? i : null)).ToArray();
        var page = Show(section => section.AddLineChart(null, rows, r => r.Label, r => r.A)).Page;
        Equal(100, page.Shapes.Count(shape => shape.Color == Usual[0]));
    }

    [Fact]
    public static void ALineThatStartsFarAboveZeroIsNotPressedFlat()
    {
        True(!Texts(Show(section => section.AddLineChart(null, Rows(1012, 1015, 1009, 1021), r => r.Label, r => r.A)).Page).Split('|').Contains("0"), "0 is not on the axis of a line");
        True(Texts(Show(section => section.AddLineChart(null, Rows(12, 15, 1), r => r.Label, r => r.A)).Page).Split('|').Contains("0"), "where it would not be flat, 0 is");
    }

    [Fact]
    public static void ALineOfManyPointsIsThinnedAndKeepsItsHighestAndLowest()
    {
        const int Count = 100_000;
        var rows = Enumerable.Range(0, Count).Select(i => new Row(i, i == 40_003 ? 500 : i == 70_007 ? -500 : Math.Sin(i / 900.0) * 100 + i % 7)).ToArray();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var (page, _, _, pdf) = Show(section => section.AddLineChart("Measured", rows, r => r.Label, r => r.A));
        InTime(watch.Elapsed.TotalSeconds < 10, $"100,000 points took {watch.Elapsed}");
        var line = page.Lines.Where(one => one.Color == Usual[0]).ToList();
        True(line.Count is > 1000 and < 4000, $"{line.Count} parts");
        double Y(double value) => line.Min(one => Math.Min(one.Y1, one.Y2)) + (500 - value) / 1000 * (line.Max(one => Math.Max(one.Y1, one.Y2)) - line.Min(one => Math.Min(one.Y1, one.Y2)));
        True(line.Any(one => Math.Abs(Math.Min(one.Y1, one.Y2) - Y(500)) < 0.01) && line.Any(one => Math.Abs(Math.Max(one.Y1, one.Y2) - Y(-500)) < 0.01), "the ends are there");
        double left = line.Min(one => one.X1), wide = line.Max(one => one.X2) - left;
        True(line.Any(one => one.Y1 < Y(499) + 1 && Math.Abs(one.X1 - left - wide * 40_003 / Count) < 0.6 || one.Y2 < Y(499) + 1 && Math.Abs(one.X2 - left - wide * 40_003 / Count) < 0.6), "where they were");
        True(pdf.ToArray().Length < 60_000, $"{pdf.ToArray().Length} bytes");
    }

    // ---- pies --------------------------------------------------------------------------------------------------------

    [Fact]
    public static void APieHasTheSharesAndPutsTheSmallestTogether()
    {
        var (page, said, _, _) = Show(section => section.AddPieChart("Costs", Rows(50, 25, 25), r => r.Label, r => r.A));
        Equal(3, page.Shapes.Count);
        Equal("Costs|50%|25%|25%|A|50|50%|B|25|25%|C|25|25%", Texts(page));
        Near(page.Shapes[0].Area.Height, page.Shapes[1].Area.Height * 2, "a half is as high as the pie", 0.5);
        Equal("", said);

        var many = Show(section => { var chart = section.AddPieChart(null, Rows(1, 90, 2, 80, 3, 70, 60, 50), r => r.Label, r => r.A); chart.OtherText = "Andere"; return chart; });
        Equal(6, many.Page.Shapes.Count);
        Equal(Grey, many.Page.Shapes[^1].Color, "the rest is grey;");
        var names = Texts(many.Page).Split('|').Where(text => text.Length == 1 && char.IsLetter(text[0]) || text.StartsWith("Andere", StringComparison.Ordinal));
        Equal("B|D|F|G|H|Andere (3)", string.Join("|", names));
    }

    [Theory]
    [InlineData("33.3%|33.3%|33.3%", 1.0, 1.0, 1.0)]
    [InlineData("50%|50%", 7.0, 7.0)]
    [InlineData("62.5%|37.5%", 5.0, 3.0)]
    [InlineData("100%", 42.0)]
    [InlineData(">99%|<1%", 1e6, 1.0)]
    [InlineData("50%|50%", 1e308, 1e308)]
    public static void SharesAddUpToAHundred(string expected, params double[] values)
    {
        var page = Show(section => section.AddPieChart(null, Rows([.. values.Select(value => (double?)value)]), r => r.Label, r => r.A)).Page;
        Equal(expected, string.Join("|", page.Texts.TakeLast(values.Length * 3).Where((_, i) => i % 3 == 2).Select(text => text.Value)));
    }

    [Fact]
    public static void AValueBelowZeroHasNoSliceAndAWarning()
    {
        var (page, said, _, _) = Show(section => section.AddPieChart("Result", Rows(5, -2, 3), r => r.Label, r => r.A));
        Equal(2, page.Shapes.Count);
        Equal("ChartIncomplete: Page 1: The chart \"Result\": a value is below 0 and cannot be a slice; the shares are of the others. A bar chart shows such values.", said);
        True(Texts(page).EndsWith("B|-2|\u2013|C|3|37.5%", StringComparison.Ordinal), Texts(page));
    }

    // ---- hard values -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("0 0 0")]
    [InlineData("42")]
    [InlineData("-42")]
    [InlineData("7 7 7 7")]
    [InlineData("1.7976931348623157E+308 -1.7976931348623157E+308")]
    [InlineData("1.7976931348623157E+308 1.7976931348623157E+308 1.7976931348623157E+308")]
    [InlineData("5E-324")]
    [InlineData("1E-300 3E-300")]
    [InlineData("1E-300 1E+300")]
    [InlineData("0.1 0.2 0.30000000000000004")]
    [InlineData("1000000000000 1000000000001")]
    public static void EveryValueCanBeDrawnInEveryKindSizeAndFormat(string list)
    {
        double?[] values = [.. list.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(text => (double?)double.Parse(text, CultureInfo.InvariantCulture))];
        foreach (var (width, height) in new[] { (300.0, 180.0), (120, 70), (40, 20), (3, 3), (0, 50), (500, 0) })
            foreach (string? format in new[] { null, "N0", "C2", "P0" })
                foreach (int kind in new[] { 0, 1, 2, 3, 4 })
                {
                    var rows = Rows(values);
                    Chart chart = kind switch
                    {
                        0 => Chart.Bar("Values", rows, r => r.Label, r => r.A),
                        1 => Chart.Line("Values", rows, r => r.Label, r => r.A),
                        2 => Chart.Pie("Values", rows, r => r.Label, r => r.A),
                        3 => Chart.Line("Values", rows, r => r.A ?? 0, r => r.A),
                        _ => Chart.Bar("Values", rows, r => r.Label).AddSeries("One", r => r.A).AddSeries("Two", r => r.A),
                    };
                    (chart.Format, chart.Stacked, chart.Horizontal) = (format, kind == 4, width == 120 ? true : null);
                    var page = new PdfDocument().AddPage();
                    page.Graphics.DrawChart(chart, 50, 50, width, height);
                    string content = ContentOf(page);
                    True(!content.Contains("NaN", StringComparison.Ordinal) && !content.Contains("Inf", StringComparison.Ordinal), $"{list}, {width} x {height}, {format}, {kind}");
                }
    }

    [Fact]
    public static void AChartWithoutValuesSaysSo()
    {
        foreach (var rows in new[] { Rows(), Rows(null, null) })
        {
            var (page, said, _, pdf) = Show(section => { var chart = section.AddBarChart("Sales", rows, r => r.Label, r => r.A); chart.EmptyText = "Keine Werte"; return chart; });
            Equal("Sales|Keine Werte", Texts(page));
            Equal("Bar chart: Sales. Keine Werte.", Says(pdf));
            Equal("", said);
        }
        Equal("No data", Texts(Show(section => section.AddLineChart(null, Rows(1), r => r.Label)).Page), "no series was added;");
    }

    [Fact]
    public static void VeryLargeValuesAreDividedAndTheAxisSaysSo()
    {
        var page = Show(section => section.AddLineChart(null, Rows(0, 3e9), r => r.Label, r => r.A)).Page;
        Equal("\u00D7 1,000,000,000", page.Texts[0].Value);
        True(page.Texts.Any(text => text.Value == "3.0"), Texts(page));
    }

    [Fact]
    public static void EveryTickHasATextOfItsOwn()
    {
        foreach (string format in new[] { "N0", "0", "0.0" })
        {
            var page = Show(section => { var chart = section.AddLineChart(null, Rows(0.1, 0.9, 1.4), r => r.Label, r => r.A); chart.Format = format; return chart; }).Page;
            var numbers = page.Texts.Select(text => text.Value).Where(text => char.IsDigit(text[0])).ToList();
            True(numbers.Count >= 2 && numbers.Distinct().Count() == numbers.Count, $"{format}: {string.Join(" ", numbers)}");
        }
    }

    // ---- what is given -----------------------------------------------------------------------------------------------

    [Fact]
    public static void EveryKindOfNumberIsTakenAndNothingElse()
    {
        object[] numbers = [2.0, 2f, 2m, 2, 2L, (short)2, (byte)2, 2u, 2ul, (ushort)2, (sbyte)2, (Half)2, (nint)2, (nuint)2, (Int128)2, (UInt128)2, new BigInteger(2)];
        Equal(string.Join("|", numbers.Select(_ => "2")), Texts(Show(section => section.AddBarChart(null, numbers, _ => "", n => n)).Page));
        foreach (object wrong in new object[] { "2", 'a', true, DayOfWeek.Monday, DateTime.MinValue })
        {
            var section = new Document().AddSection();
            string message = Assert.Throws<ArgumentException>(() => section.AddBarChart(null, new[] { 1, wrong }, _ => "", n => n)).Message;
            True(message.StartsWith($"The value of object 2 of this chart is of the type {wrong.GetType().Name}. Give a number, or null", StringComparison.Ordinal), message);
            Equal(0, section.Blocks.Count, "nothing is added;");
        }
        foreach (double wrong in new[] { double.NaN, double.PositiveInfinity })
            Assert.Throws<ArgumentException>(() => Chart.Line(null, new[] { wrong }, _ => "", n => n));
        Assert.Throws<ArgumentException>(() => Chart.Line(null, new[] { BigInteger.Pow(10, 400) }, _ => "", n => n));
    }

    [Fact]
    public static void WhatCannotBeMeantIsRefusedAndLeavesTheChartAsItWas()
    {
        var section = new Document().AddSection();
        var rows = Months(1, 2);
        Equal("items", Assert.Throws<ArgumentNullException>(() => section.AddBarChart<Row>(null, null!, r => r.Label)).ParamName);
        Equal("label", Assert.Throws<ArgumentNullException>(() => section.AddLineChart(null, rows, null!)).ParamName);
        Equal("value", Assert.Throws<ArgumentNullException>(() => section.AddPieChart(null, rows, r => r.Label, null!)).ParamName);
        Equal("width", Assert.Throws<ArgumentOutOfRangeException>(() => section.AddBarChart(null, rows, r => r.Label, r => r.A, width: -1)).ParamName);
        Equal("height", Assert.Throws<ArgumentOutOfRangeException>(() => section.AddBarChart(null, rows, r => r.Label, r => r.A, height: double.NaN)).ParamName);
        Equal(0, section.Blocks.Count, "nothing was added;");

        var chart = section.AddLineChart("a", rows, r => r.Label, r => r.A);
        Assert.Throws<InvalidOperationException>(() => chart.AddSeries("b", r => r.A));
        Assert.Throws<InvalidOperationException>(() => section.AddPieChart("a", rows, r => r.Label, r => r.A).AddSeries("b", r => r.A));
        Assert.Throws<ArgumentException>(() => chart.Format = "D2");
        Assert.Throws<ArgumentException>(() => chart.LabelFormat = "Q");
        Assert.Throws<ArgumentException>(() => chart.Colors = []);
        Assert.Throws<ArgumentException>(() => chart.ValueRange = (5, 5));
        Assert.Throws<ArgumentException>(() => chart.ValueRange = (0, double.NaN));
        Assert.Throws<ArgumentNullException>(() => chart.EmptyText = null!);
        Assert.Throws<ArgumentNullException>(() => chart.OtherText = null!);
        Equal((null, null, null, null, "No data", "Other"), (chart.Format, chart.LabelFormat, chart.Colors, chart.ValueRange, chart.EmptyText, chart.OtherText));
        foreach (string format in new[] { "{0}", "{0:N0}", "abc", "%", "X", "x4", "C999999999", "N100" })
            True(Assert.Throws<ArgumentException>(() => chart.Format = format).Message.Contains("such as \"N0\""), format);
        chart.Format = "N99";
        chart.Format = null;
        True(Assert.Throws<ArgumentException>(() => chart.LabelFormat = "{0:MMM yyyy}").Message.Contains("such as \"MMM yyyy\""), "a right one");
        foreach (string format in new[] { "yyyy", "{0}", "D999999999" })
            Assert.Throws<ArgumentException>(() => section.AddBarChart(null, new[] { 0, 2 }, i => i, i => i).LabelFormat = format);
        section.AddBarChart(null, new[] { 0, 2 }, i => i, i => i).LabelFormat = "#";
        section.AddLineChart(null, new[] { 1, 2 }, i => i, i => i).LabelFormat = "D4";
        Assert.Throws<ArgumentException>(() => section.AddLineChart(null, new[] { 1.5, 2 }, i => i, i => i).LabelFormat = "D4");
        var huge = Assert.Throws<ArgumentException>(() => section.AddLineChart(null, new[] { BigInteger.Pow(10, 400) }, i => 1, i => i));
        True(huge.Message.Length < 200 && huge.Message.Contains("1000"), huge.Message);
        section.AddBarChart(null, new[] { 1, 2 }, i => i, i => i).LabelFormat = "D4";
    }

    [Fact]
    public static void TheColorsAreCopied()
    {
        var own = new[] { InFile("#112233"), InFile("#445566") };
        var (page, said, chart, _) = Show(section => { var made = section.AddPieChart(null, Rows(1, 1), r => r.Label, r => r.A); made.Colors = own; own[0] = White; return made; });
        Equal("#112233 #445566", string.Join(" ", page.Shapes.Select(shape => shape.Color == InFile("#112233") ? "#112233" : shape.Color == own[1] ? "#445566" : "?")));
        Equal("", said);
        True(chart.Colors is not PdfColor[], "and cannot be changed from outside");
    }

    [Fact]
    public static void MoreSeriesThanColorsHaveAWarning()
    {
        string Said(int series, int colors) => Show(section =>
        {
            var chart = section.AddLineChart("Many", Rows(1, 2), r => r.Label);
            for (int i = 0; i < series; i++) chart.AddSeries("S" + i, r => r.A);
            if (colors > 0) chart.Colors = [.. Usual.Take(colors)];
            return chart;
        }).Said;
        Equal("", Said(6, 0));
        Equal("ChartIncomplete: Page 1: The chart \"Many\": it has 7 series, and more than 6 cannot be told apart by their colors. Make two charts of it.", Said(7, 0));
        Equal("", Said(2, 2));
        Equal("ChartIncomplete: Page 1: The chart \"Many\": it has 3 series and 1 color, so some look the same. Give Colors more of them.", Said(3, 1));
    }

    // ---- numbers, dates and cultures ---------------------------------------------------------------------------------

    [Fact]
    public static void NumbersAndDatesFollowTheDocumentAndNeverTheComputer()
    {
        string In(string? language, CultureInfo? culture = null) => Texts(Show(section =>
        {
            var chart = section.AddBarChart(null, Months(12.5, 1000), r => r.Label, r => r.A);
            (chart.Culture, chart.Format) = (culture, "N1");
            return chart;
        }, doc => doc.Language = language).Page);
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            Equal("12.5|1,000.0|Jan|2027|Feb", In("en-US"));
            Equal("12,5|1.000,0|Jan|2027|Feb", In("de-DE"));
            Equal("12,5|1.000,0|Jan|2027|Feb", In("en-US", CultureInfo.GetCultureInfo("de-DE")));
            Equal(In("en-US"), In(null));
            Equal(In("en-US"), In("no language at all"));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public static void FormatsAreFollowed()
    {
        var page = Show(section =>
        {
            var chart = section.AddBarChart(null, Months(1200, 3400), r => r.Label, r => r.A);
            (chart.Format, chart.LabelFormat, chart.ValueTitle) = ("C0", "MMMM yyyy", "Net");
            return chart;
        }).Page;
        Equal("Net  |$1,200|$3,400|January 2027|February 2027", Texts(page));
    }

    [Fact]
    public static void YearsAreWrittenWithoutASeparator() =>
        True(Texts(Show(section => section.AddLineChart(null, Enumerable.Range(2020, 8), year => year, year => year % 7)).Page).Contains("2020|2021", StringComparison.Ordinal), "2020, not 2,020");

    // ---- the same axis for several charts ----------------------------------------------------------------------------

    [Fact]
    public static void ChartsWithTheSameRangeHaveTheSameScale()
    {
        Row[][] products = [Months(10, 20.5, 15), Months(180, 90, 120), Months(1, 2, 3)];
        foreach (bool line in new[] { false, true })
        {
            var doc = new Document();
            foreach (var product in products)
            {
                Chart chart = line ? doc.AddSection().AddLineChart(null, product, r => r.Label, r => r.A, height: 120) : doc.AddSection().AddBarChart(null, product, r => r.Label, r => r.A, height: 120);
                chart.ValueRange = (0, 200);
            }
            var pages = RoundTrip(doc.Render()).Pages.Select(PageContent.Of).ToList();
            Equal(line ? "0|100|200|Jan|2027|Feb|Mar" : "10.0|20.5|15.0|Jan|2027|Feb|Mar", Texts(pages[0]), "an axis for a line, and values on the bars;");
            if (line) foreach (var page in pages)
            {
                Equal(Texts(pages[0]), Texts(page));
                True(page.Texts.Select(text => (text.X, text.Y)).SequenceEqual(pages[0].Texts.Select(text => (text.X, text.Y))), "in the same places");
            }
            if (!line) Near(Bars(pages[0])[0].Area.Height * 18, Bars(pages[1])[0].Area.Height, "180 is 18 times 10 across two charts", 0.1);
        }
        // Values beyond the range are not cut off.
        var beyond = Show(section => { var chart = section.AddBarChart(null, Rows(300), r => r.Label, r => r.A); chart.ValueRange = (0, 200); return chart; }).Page;
        True(beyond.Texts.Any(text => text.Value == "300"), Texts(beyond));
        // Of a line, the range is all that is shown: 0 is not added.
        var high = Show(section => { var chart = section.AddLineChart(null, Rows(1010, 1500), r => r.Label, r => r.A); chart.ValueRange = (1000, 2000); return chart; }).Page;
        True(!Texts(high).Split('|').Contains("0"), Texts(high));
    }

    // ---- in a document -----------------------------------------------------------------------------------------------

    [Fact]
    public static void AChartHasItsPlaceInTheFlowInCellsHeadersAndFrames()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.Header.AddBarChart("Header", Rows(1), r => r.Label, r => r.A, height: 60);
        section.AddParagraph("Before");
        section.AddBarChart("Flow", Rows(1), r => r.Label, r => r.A, width: 200, height: 100).Alignment = TextAlignment.Right;
        section.AddParagraph("After");
        var cell = section.AddTable();
        cell.AddColumn();
        cell.AddColumn();
        cell.AddRow().AddCell().AddLineChart("Cell", Rows(1, 2), r => r.Label, r => r.A);
        var frame = section.AddTextFrame(72, 500, 150);
        frame.Content.AddPieChart("Frame", Rows(1, 2), r => r.Label, r => r.A);
        section.AddPageBreak();
        section.AddParagraph("Second page");
        var pdf = RoundTrip(doc.Render());
        Equal(0, doc.Warnings.Count, string.Join("|", doc.Warnings.Select(warning => warning.Message)));
        var pages = pdf.Pages.Select(PageContent.Of).ToList();
        PageContent.Text At(string text) => pages[0].Texts.First(one => one.Value == text);
        True(At("Before").Y < At("Flow").Y && At("Flow").Y + 100 < At("After").Y + 12 && At("After").Y < At("Cell").Y, "in their order");
        Near(pdf.Pages[0].Width - 72 - 200, At("Flow").X, "at the right");
        Near(144, At("Frame").X, "in the frame, 72 points from the margin");
        Equal("Header|1|A|Second page", Texts(pages[1]), "the header is on every page;");
        // What is in a header is no content for a screen reader.
        Equal("Bar chart: Flow. A: 1.|Line chart: Cell. A: 1; B: 2.|Pie chart: Frame. A: 1 (33%); B: 2 (67%).", string.Join("|", Says(pdf).Split('|').Order().OrderBy(text => text.Contains("Flow") ? 0 : text.Contains("Cell") ? 1 : 2)));
        True(At("Header").Artifact != null, "the chart of the header is furniture");
    }

    [Fact]
    public static void AChartIsOneFigureWithItsPlaceAndAllItsTextInside()
    {
        var (page, _, _, pdf) = Show(section => section.AddBarChart("Sales", Rows(1, 2), r => r.Label, r => r.A, width: 200, height: 100));
        var figure = Elements(pdf).Single(element => element.Role == "Figure");
        var box = figure.Attributes!.GetArray("BBox")!;
        Equal("72 620 272 720", string.Join(" ", Enumerable.Range(0, 4).Select(i => Math.Round(box.Number(i)))));
        True(page.Texts.All(text => text.Tag == "Figure" && text.Artifact is null) && page.Fills.All(fill => fill.Artifact is null), "everything belongs to the figure");

        var own = Show(section => { var chart = section.AddBarChart("Sales", Rows(1, 2), r => r.Label, r => r.A); chart.AltText = "Der Umsatz stieg."; return chart; });
        Equal("Der Umsatz stieg.", Says(own.Pdf));
        var untagged = Show(section => section.AddBarChart("Sales", Rows(1, 2), r => r.Label, r => r.A), doc => doc.Tagged = false);
        Equal("Sales|1|2|A|B", Texts(untagged.Page));
    }

    [Fact]
    public static void ALongListIsDescribedByItsEnds()
    {
        var rows = Months([.. Enumerable.Range(0, 41).Select(i => i == 7 ? -3.0 : i == 9 ? 99 : i)]);
        Equal("Line chart: Visitors. 41 values from Jan 2027: 0 to May 2030: 40; lowest Aug 2027: -3; highest Oct 2027: 99.", Says(Show(section => section.AddLineChart("Visitors", rows, r => r.Label, r => r.A)).Pdf));
        // Seven years of five departments are read out, each value with its name.
        var years = Enumerable.Range(2021, 7).ToList();
        string all = Says(Show(section =>
        {
            var chart = section.AddLineChart(null, years, year => year);
            for (int i = 1; i <= 5; i++) { int by = i; chart.AddSeries($"Department {i}", year => (year - 2020) * by); }
            return chart;
        }).Pdf);
        True(all.Contains("Department 4: 2021: 4; 2022: 8; 2023: 12; 2024: 16; 2025: 20; 2026: 24; 2027: 28.", StringComparison.Ordinal), all);
        Equal("Line chart: Two. North: Jan 2027: 1; Feb 2027: 2. South: Jan 2027: \u2013; Feb 2027: \u2013.",
            Says(Show(section => section.AddLineChart("Two", Months(1, 2), r => r.Label).AddSeries("North", r => r.A).AddSeries("South", r => r.B)).Pdf));
    }

    [Fact]
    public static void AHeadingStaysWithItsChartAndATallChartIsMadeLower()
    {
        double whole = 0, lowest = double.MaxValue;
        for (int above = 0; above < 60; above += 3)
        {
            var one = new Document();
            var section = one.AddSection();
            section.AddSpacer(above * 10);
            section.AddHeading("Sales by month");
            section.AddBarChart(null, Rows(1, 2), r => r.Label, r => r.A);
            var pages = RoundTrip(one.Render()).Pages.Select(PageContent.Of).ToList();
            var with = pages.Single(page => page.Texts.Any(text => text.Value == "Sales by month"));
            Equal(2, Bars(with).Count, $"the bars are on the page of the heading, {above * 10} points down;");
            double high = with.Texts.Single(text => text.Value == "A").Y - with.Texts[0].Y;
            (whole, lowest) = (Math.Max(whole, high), Math.Min(lowest, high));
        }
        Near(whole, lowest, "a page with room for both on the next one makes nothing lower");

        // A page with room for a chart and not for its heading too: the chart is lower by what is missing, up to a quarter.
        var heights = new List<double>();
        for (int room = 200; room >= 150; room -= 5)
        {
            var low = new Document();
            var section = low.AddSection();
            section.PageSetup.Size = new PageSize(400, room + 144);
            section.AddHeading("Sales by month");
            section.AddBarChart(null, Rows(1, 2), r => r.Label, r => r.A);
            var pages = RoundTrip(low.Render()).Pages.Select(PageContent.Of).ToList();
            Equal(1, pages.Count, $"room for {room} points;");
            Equal(0, low.Warnings.Count);
            heights.Add(Math.Round(pages[0].Texts.Single(text => text.Value == "A").Y - pages[0].Texts[0].Y));
        }
        True(heights[0] == heights[1] && heights[^1] < heights[0] - 8, string.Join(" ", heights));

        // So in a cell, where the space above the chart counts.
        var cells = new Document();
        cells.AddSection().PageSetup.Size = new PageSize(400, 330);
        var table = cells.Sections[0].AddTable();
        table.AddColumn();
        var cell = table.AddRow().AddCell();
        cell.AddHeading("Sales by month");
        cell.AddBarChart(null, Rows(1, 2), r => r.Label, r => r.A).SpaceBefore = 25;
        Equal(1, RoundTrip(cells.Render()).Pages.Count);
        Equal(0, cells.Warnings.Count, string.Join("|", cells.Warnings.Select(warning => warning.Message)));

        var doc = new Document();
        doc.AddSection().AddBarChart("Tall", Rows(1, 2), r => r.Label, r => r.A, height: 5000);
        var tall = RoundTrip(doc.Render());
        Equal(1, tall.Pages.Count);
        True(PageContent.Of(tall.Pages[0]).Texts.All(text => text.Y < 720.01), "as high as the page has room for");
    }

    [Fact]
    public static void AChartThatIsTooLowSaysHowItIsMended()
    {
        var (page, said, chart, _) = Show(section => section.AddBarChart("A title that is long enough for two lines", Rows(1, 2, 3), r => r.Label, r => r.A, width: 110, height: 58));
        True(said.StartsWith("ChartIncomplete: Page 1: The chart \"A title that is long enough for two line...\": it is 58 points high, and its title, legend and names leave no room for the values. Give it more height", StringComparison.Ordinal), said);
        Equal(3, Bars(page).Count, "its bars are there all the same;");
        var doc = new Document();
        doc.AddSection().Add(chart);
        doc.Render();
        Equal((object)chart, doc.Warnings.Single().Source);
    }

    [Fact]
    public static void AHeaderWarnsOnce()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.Header.AddPieChart("Result", Rows(5, -2), r => r.Label, r => r.A, height: 80);
        section.AddParagraph("One");
        section.AddPageBreak();
        section.AddParagraph("Two");
        doc.Render();
        Equal(1, doc.Warnings.Count);
    }

    [Fact]
    public static void AnRtfFileHasTheDescriptionInPlaceOfTheChart()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddBarChart("Sales", Rows(1, 2), r => r.Label, r => r.A);
        var row = section.AddTable();
        row.AddColumn();
        row.AddRow().AddCell().AddLineChart("Cell", Rows(3), r => r.Label, r => r.A);
        string rtf = doc.ToRtf();
        True(rtf.Contains("Bar chart: Sales. A: 1; B: 2.", StringComparison.Ordinal) && rtf.Contains("Line chart: Cell. A: 3.", StringComparison.Ordinal), rtf);
        Equal(2, section.Blocks.Count, "the document is as it was;");
        True(section.Blocks[0] is Chart, "with its chart");
    }

    [Fact]
    public static void AFamilyWithoutABoldFaceHasItImitatedInTheTitle()
    {
        var family = PdfFontFamily.FromFiles(Asset("DejaVuSans.ttf"));
        var page = new PdfDocument().AddPage();
        page.Graphics.DrawChart(Chart.Bar("Sales", Rows(1), r => r.Label, r => r.A), 72, 72, 200, 100, family);
        True(page.Graphics.ContentSoFar.Contains("2 Tr", StringComparison.Ordinal), "the letters are filled and stroked: " + page.Graphics.ContentSoFar);
    }

    // ---- at a fixed place --------------------------------------------------------------------------------------------

    [Fact]
    public static void AChartDrawnOnAPageLeavesThePageAsItWas()
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage();
        var font = new PdfFont(PdfFontFace.Helvetica, 10);
        page.Graphics.DrawChart(Chart.Pie("Costs", Rows(1, 3), r => r.Label, r => r.A), 100, 200, 300, 150);
        page.Graphics.DrawString("After", font, PdfColor.Black, 10, 20);
        var read = PageContent.Of(RoundTrip(pdf).Pages[0]);
        var after = read.Texts[^1];
        Equal(("After", 10.0, 20.0), (after.Value, after.X, after.Y));
        True(read.Texts.Take(read.Texts.Count - 1).All(text => text.X >= 99.9 && text.X + text.Width <= 400.1 && text.Y > 200 && text.Y < 350), "inside its rectangle");
        Equal(0, pdf.Warnings.Count);
    }

    [Fact]
    public static void WhatIsNotShownIsAWarningOfTheDocumentAndNotForEver()
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage();
        for (int i = 0; i < 105; i++) page.Graphics.DrawChart(Chart.Pie("Result " + i, Rows(1, -3), r => r.Label, r => r.A), 0, 0, 200, 100);
        Equal(101, pdf.Warnings.Count);
        Equal((PdfWarningKind.ChartIncomplete, "Page 1: The chart \"Result 0\": a value is below 0 and cannot be a slice; the shares are of the others. A bar chart shows such values."), (pdf.Warnings[0].Kind, pdf.Warnings[0].Message));
        True(pdf.Warnings[100].Message.StartsWith("More than 100 charts", StringComparison.Ordinal), pdf.Warnings[100].Message);
    }

    [Fact]
    public static void WhatIsRefusedLeavesNothingOnThePage()
    {
        var g = new PdfDocument().AddPage().Graphics;
        string before = g.ContentSoFar;
        var chart = Chart.Bar(null, Rows(1), r => r.Label, r => r.A);
        Equal("chart", Assert.Throws<ArgumentNullException>(() => g.DrawChart(null!, 0, 0, 10, 10)).ParamName);
        Equal("x", Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawChart(chart, double.NaN, 0, 10, 10)).ParamName);
        Equal("y", Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawChart(chart, 0, 1e300, 10, 10)).ParamName);
        Equal("width", Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawChart(chart, 0, 0, -1, 10)).ParamName);
        Equal("height", Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawChart(chart, 0, 0, 10, double.PositiveInfinity)).ParamName);
        Equal(before, g.ContentSoFar);
    }

    // ---- on several threads ------------------------------------------------------------------------------------------

    [Fact]
    public static void OneChartCanBeDrawnOnSeveralThreadsAtOnce()
    {
        var shared = new Chart[]
        {
            Chart.Bar("Bars", Months(1, 2.5, 3), r => r.Label, r => r.A),
            Chart.Line("Lines", Months(1, 2, 3), r => r.Label).AddSeries("a", r => r.A).AddSeries("b", r => r.B),
            Chart.Pie("Pie", Rows(1, 2, 3, 4, 5, 6, 7, 8), r => r.Label, r => r.A),
        };
        string Draw()
        {
            var page = new PdfDocument().AddPage();
            for (int i = 0; i < shared.Length; i++) page.Graphics.DrawChart(shared[i], 72, 72 + 200 * i, 300, 180);
            return page.Graphics.ContentSoFar;
        }
        var made = new string[64];
        Parallel.For(0, made.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => made[i] = Draw());
        string alone = Draw();
        True(made.All(one => one == alone), "each is as if it was drawn alone");

        byte[] Document()
        {
            var doc = new Document();
            var section = doc.AddSection();
            section.AddBarChart("Bars", Months(1, 2.5, 3), r => r.Label, r => r.A);
            section.AddPieChart("Pie", Rows(1, 2, 3), r => r.Label, r => r.A);
            return PageBytes(doc.Render());
        }
        static byte[] PageBytes(PdfDocument pdf) => System.Text.Encoding.Latin1.GetBytes(string.Concat(pdf.Pages.Select(ContentOf)));
        var documents = new byte[32][];
        Parallel.For(0, documents.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => documents[i] = Document());
        byte[] first = Document();
        True(documents.All(one => one.AsSpan().SequenceEqual(first)), "and so is each document");
    }
}

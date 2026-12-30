using System.Globalization;
using System.Numerics;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>One number with one format is the same text in a table, in each kind of chart, in its description and in an RTF file, whatever its type (NUXPDF-232).</summary>
public static class ChartNumberTests
{
    private static readonly string[] Formats = ["N0", "N1", "N2", "C", "C1", "P1", "#,0.0", "0.0;(0.0)"], Languages = ["en-US", "de-DE", "fr-FR", "sv-SE"];

    /// <summary>The texts of the cells of a table.</summary>
    private static string[] Table(IEnumerable<object> values, string? format, string language)
    {
        var doc = new Document();
        var table = doc.AddSection().AddTable<object>(CultureInfo.GetCultureInfo(language));
        table.AddColumn("Amount", value => value, format, alignment: TextAlignment.Left);
        table.AddRows(values);
        return [.. PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Texts.Skip(1).Select(text => text.Value)];
    }

    /// <summary>What a table is given to write.</summary>
    private static string[] Plain(IEnumerable<object> values, string? format, string language) => [.. values.Select(value => ((IFormattable)value).ToString(format, CultureInfo.GetCultureInfo(language)))];

    /// <summary>The same in a description, whose words are English: in English form, but with the money of the language (NUXPDF-276).</summary>
    private static string[] Spoken(IEnumerable<object> values, string? format, string language)
    {
        var (english, money) = ((CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone(), CultureInfo.GetCultureInfo(language).NumberFormat);
        if (!language.StartsWith("en", StringComparison.Ordinal)) (english.NumberFormat.CurrencySymbol, english.NumberFormat.CurrencyDecimalDigits) = (money.CurrencySymbol, money.CurrencyDecimalDigits);
        else english = CultureInfo.GetCultureInfo(language);
        return [.. values.Select(value => ((IFormattable)value).ToString(format, english))];
    }

    /// <summary>The texts of the page and the description, which an RTF file has too.</summary>
    private static (List<string> Page, string Says) Show(Chart chart, string? format, string language)
    {
        chart.Format = format;
        chart.Height = chart.Height is null ? 300 : chart.Height;
        var doc = new Document { Title = "Numbers", Tagged = true, Language = language };
        doc.AddSection().Add(chart);
        var pdf = RoundTrip(doc.Render());
        Equal(0, doc.Warnings.Count, string.Join("|", doc.Warnings));
        var alt = new List<string>();
        void Look(PdfObject? of)
        {
            if (of?.Resolve() is PdfArray list) foreach (var item in list.Items) Look(item);
            else if (of?.Resolve() is PdfDictionary tag) { if (tag.Get("Alt")?.Resolve() is PdfString text) alt.Add(text.ToText()); Look(tag.Get("K")); }
        }
        Look(pdf.Catalog.GetDict("StructTreeRoot")!.Get("K"));
        if (alt[0].All(char.IsAscii)) Assert.Contains(alt[0], doc.ToRtf());
        return ([.. PageContent.Of(pdf.Pages[0]).Texts.Select(text => text.Value)], alt.Single());
    }

    // Cents, every second one a half for one decimal, which is where a decimal and a double part.
    private static decimal Cents(Random random, int i, bool below) => (random.Next(1, 100_000) * 10 + (i % 2 == 0 ? 5 : random.Next(10))) / 100m * (below && random.Next(2) == 0 ? -1 : 1);

    /// <summary>Five amounts of one type, and the sum that a program gets for them.</summary>
    private static (object[] Values, object Sum) Amounts(Random random, int type, bool below)
    {
        decimal[] cents = [.. Enumerable.Range(0, 5).Select(i => Cents(random, i, below))];
        double[] doubles = Array.ConvertAll(cents, c => (double)c);
        float[] floats = Array.ConvertAll(cents, c => (float)c);
        long[] whole = Array.ConvertAll(cents, c => (long)(c * 100));
        return type switch
        {
            0 => ([.. cents.Cast<object>()], cents.Sum()), 1 => ([.. doubles.Cast<object>()], doubles.Sum()),
            2 => ([.. floats.Cast<object>()], floats.Sum()), _ => ([.. whole.Cast<object>()], whole.Sum()),
        };
    }

    private static void Has(string[] expected, List<string> page, string what)
    {
        var there = new List<string>(page);
        foreach (string text in expected) True(there.Remove(text), $"{what}: {text} is not among {string.Join("|", page)}");
    }

    private static string Listed(IEnumerable<string> texts) => string.Join("; ", texts.Select((text, n) => $"N{n}: {text}"));

    private static void InAll(int seed, Action<Random, string, string, int, string> check)
    {
        var random = new Random(seed);
        for (int round = 0; round < 3; round++)
            foreach (string format in Formats)
                foreach (string language in Languages)
                    for (int type = 0; type < 4; type++)
                        check(random, format, language, type, $"{format}, {language}, type {type}");
    }

    [Fact]
    public static void BarsLinesAndPiesWriteANumberAsATableDoes() => InAll(232, (random, format, language, type, what) =>
    {
        var (all, _) = Amounts(random, type, below: true);
        string[] cells = Table(all, format, language), plain = Spoken(all, format, language);
        var bars = Chart.Bar(null, all.Index(), one => "N" + one.Index, one => one.Item);
        bars.Horizontal = random.Next(2) == 0;
        var (page, says) = Show(bars, format, language);
        Has(cells, page, "bars " + what);
        Equal($"Bar chart. {Listed(plain)}.", says);
        Equal($"Line chart. {Listed(plain)}.", Show(Chart.Line(null, all.Index(), one => "N" + one.Index, one => one.Item), format, language).Says);
        // With a line over them the bars have an axis; the values are in the description.
        var over = Chart.Bar(null, all.Index(), one => "N" + one.Index).AddSeries("S", one => one.Item).AddLine("L", one => one.Item);
        Equal($"Bar chart. S: {Listed(plain)}. Line L: {Listed(plain)}.", Show(over, format, language).Says);

        var (above, sum) = Amounts(random, type, below: false);
        // Those that are large enough, so that each has room for its value.
        var parts = Chart.Bar(null, new[] { 0 }, _ => "N0");
        foreach (var (i, value) in above.Index()) parts.AddSeries("S" + i, _ => value);
        parts.Stacked = true;
        parts.Horizontal = true;
        page = Show(parts, format, language).Page;
        foreach (string text in Table(above, format, language).Where((_, i) => ShareOf(above, i) > 0.2)) True(page.Contains(text), $"stacked {what}: {text} is not among {string.Join("|", page)}");

        var pie = Chart.Pie(null, above.Index(), one => "N" + one.Index, one => one.Item);
        pie.Ring = random.Next(2) == 0;
        (page, says) = Show(pie, format, language);
        Has(Table(pie.Ring ? [.. above, sum] : above, format, language), page, "pie " + what);
        plain = Spoken(above, format, language);
        for (int n = 0; n < above.Length; n++) True(says.Contains($"N{n}: {plain[n]} ("), says);
        if (pie.Ring) True(says.EndsWith($"Total: {Spoken([sum], format, language)[0]}.", StringComparison.Ordinal), says);
    });

    private static double ShareOf(object[] values, int i) => Convert.ToDouble(values[i], CultureInfo.InvariantCulture) / values.Sum(v => Convert.ToDouble(v, CultureInfo.InvariantCulture));

    [Fact]
    public static void WaterfallsHeatMapsAndProgressBarsWriteANumberAsATableDoes() => InAll(233, (random, format, language, type, what) =>
    {
        // The steps have a sign, and the end is the sum of the program.
        var (all, sum) = Amounts(random, type, below: true);
        double[] signs = Array.ConvertAll(all, v => Convert.ToDouble(v, CultureInfo.InvariantCulture));
        string plus = CultureInfo.GetCultureInfo(language).NumberFormat.PositiveSign;
        string Signed(string text, int i) => i > 0 && i < all.Length && signs[i] > 0 ? plus + text : text;
        var steps = Chart.Waterfall(null, all.Index(), one => "N" + one.Index, one => one.Item);
        steps.Horizontal = random.Next(2) == 0;
        var (page, says) = Show(steps, format, language);
        Has([.. Table([.. all, sum], format, language).Select(Signed)], page, "waterfall " + what);
        plus = "+";
        string[] plain = [.. Spoken([.. all, sum], format, language).Select(Signed)];
        Equal($"Waterfall chart. {Listed(plain[..^1])}; Total: {plain[^1]}.", says);
        // With a total between them that is worked out, and steps after it.
        var between = Chart.Waterfall(null, all.Take(3).Append(null).Concat(all.Skip(3)).Append(null).Index(), one => "N" + one.Index, one => one.Item, one => one.Item is null);
        says = Show(between, format, language).Says;
        True(says.EndsWith($"N6: {plain[^1]}.", StringComparison.Ordinal), $"{what}: {says} and not {plain[^1]}");

        var map = Chart.HeatMap(null, all.Index(), one => "N" + one.Index, _ => "Row", one => one.Item);
        (page, says) = Show(map, format, language);
        Has(Table(all, format, language), page, "heat map " + what);
        Equal($"Heat map. {string.Join("; ", Spoken(all, format, language).Select((text, n) => $"Row, N{n}: {text}"))}.", says);

        // A share that is given as one, and what a screen reader is told of a value and its goal.
        object share = type switch { 0 => random.Next(20, 980) / 1000m, 1 => random.Next(20, 980) / 1000.0, 2 => random.Next(20, 980) / 1000f, _ => 1 };
        foreach (string percent in new[] { "P0", "P1" })
            Equal(Table([share], percent, language)[0], Show(Chart.ProgressBar(share, 1), percent, language).Page.Single(), $"{share} {what};");
        Equal($"({Plain([all[0]], "#,0.####", language)[0]} / {Plain([sum], "#,0.####", language)[0]})", Show(Chart.ProgressBar(all[0], sum), null, language).Says is var told ? told[told.IndexOf('(')..] : "");
    });

    [Fact]
    public static void WithoutAFormatANumberIsRoundedAsWithOne()
    {
        var random = new Random(5);
        for (int i = 0; i < 100; i++)
        {
            var (values, _) = Amounts(random, i % 4, below: true);
            var (page, says) = Show(Chart.Bar(null, values.Index(), one => "N" + one.Index, one => one.Item), null, "en-US");
            True(Enumerable.Range(0, 3).Any(d => Table(values, "N" + d, "en-US").All(page.Contains)), $"{string.Join("|", page)} for {string.Join("|", values)}");
            Equal($"Bar chart. {Listed(Plain(values, "#,0.####", "en-US"))}.", says);
        }
        // Nothing is "-0".
        True(Show(Chart.Bar(null, new[] { 999.6, -0.2 }.Index(), one => "N" + one.Index, one => one.Item), null, "en-US").Page is var texts && texts.Contains("1,000") && texts.Contains("0"), string.Join("|", texts));
    }

    [Fact]
    public static void ANumberOfAnyTypeHasAllItsDigits()
    {
        string Of(object value, string? format) => Show(Chart.Bar(null, new[] { value }, _ => "A", v => v), format, "en-US").Says["Bar chart. A: ".Length..^1];
        Equal(("535.6", "535.5", "535.5"), (Of(535.55m, "N1"), Of(535.55, "N1"), Of(535.55f, "N1")));
        foreach (object value in new object[] { 535.55m, 535.55, 535.55f, (Half)535.55, (byte)200, (short)-535, 1234567, 12345678901234567L, ulong.MaxValue, Int128.MaxValue, BigInteger.Pow(7, 40), 12345678901234567.89m, 0.000000000000000000012m, decimal.MaxValue })
            foreach (string format in new[] { "N2", "C", "E3", "G5", "R", "#,0.0" }) Equal(Plain([value], format, "en-US")[0], Of(value, format), value.GetType().Name + " " + format);
        Equal(("0", "0.0", "0"), (Of(0m, null), Of(-0.0, "N1"), Of(-0.0, null)));
        // Of very small ones, divided too: 0.0001245 is 124.5 of a millionth.
        True(Show(Chart.Bar(null, new[] { 0.0001245m, 0.000200m }.Index(), one => "N" + one.Index, one => one.Item), null, "en-US").Page.Contains("125"), "a half goes up");
        // Divided by a million, in the line above the chart.
        True(Show(Chart.Bar(null, new[] { 12_350_000m, 98_450_000m }.Index(), one => "N" + one.Index, one => one.Item), null, "en-US").Page is var page && page.Contains("12.4") && page.Contains("98.5") || page.Contains("12.35"), string.Join("|", page));
    }

    [Fact]
    public static void SumsAreThoseOfTheProgram()
    {
        // The first five stay, and the others are one slice.
        foreach (object[] values in new object[][] { [900m, 800m, 700m, 600m, 500m, 117.95m, 0.05m, 0.05m, 0.1m, 0.1m], [900.0, 800.0, 700.0, 600.0, 500.0, 117.95, 0.05, 0.05, 0.1, 0.1] })
        {
            object others = values[0] is decimal ? values.Skip(5).Cast<decimal>().Sum() : values.Skip(5).Cast<double>().Sum();
            True(Show(Chart.Pie(null, values.Index(), one => "N" + one.Index, one => one.Item), "N1", "en-US").Page.Contains(Table([others], "N1", "en-US")[0]), $"{others}");
        }
        // Too large for a decimal, and for a double.
        var large = Chart.Pie(null, new[] { decimal.MaxValue, decimal.MaxValue }.Index(), one => "N" + one.Index, one => one.Item);
        large.Ring = true;
        True(Show(large, "E2", "en-US").Says.EndsWith("Total: 1.58E+029.", StringComparison.Ordinal), "as a double");
    }

    [Fact]
    public static void WhatIsWorkedOutIsRoundedOneWay()
    {
        // 14.5 percent is 15, on the page and in the description, for each type; as a double 0.145 is a hair less.
        foreach (object[] values in new object[][] { [29m, 171m], [29.0, 171.0], [29, 171], [29f, 171f] })
        {
            var (page, says) = Show(Chart.Pie(null, values.Index(), one => "N" + one.Index, one => one.Item), null, "en-US");
            True(says.Contains("N0: 29 (14.5%); N1: 171 (85.5%)"), says);
            True(page.Contains("14.5%") && page.Contains("85.5%"), string.Join("|", page));
        }
        // The same of a progress bar, which has the value and the goal.
        foreach (var (now, goal) in new (object, object)[] { (29m, 200m), (29.0, 200.0), (29, 200), (29f, 200) }) Equal("15% (29 / 200)", Show(Chart.ProgressBar(now, goal), null, "en-US").Says);
        // The numbers of an axis with a format that has too few decimals.
        var line = Chart.Line(null, Enumerable.Range(0, 7), i => i, i => 0.05 * i);
        line.Format = "N2";
        True(Show(line, "N2", "en-US").Page is var axis && axis.Contains("0.05") && axis.Contains("0.30"), string.Join("|", axis));
        // A target can only be given as a double: beside decimals it is written as one.
        string Target<T>(T value) { var chart = Chart.Bar(null, new[] { value }, _ => "A", v => v).AddTarget("Goal", 535.55); return Show(chart, "N1", "en-US").Says; }
        Equal("Bar chart. A: 535.6. Target Goal: 535.6.", Target(535.55m));
        Equal("Bar chart. A: 535.5. Target Goal: 535.5.", Target(535.55));
        // So is the end of the range of a heat map.
        foreach (bool asDecimal in new[] { true, false })
        {
            var map = Chart.HeatMap(null, Enumerable.Range(0, 100), i => i, _ => "Row", i => asDecimal ? i * 10m : i * 10.0);
            map.ValueRange = (0, 535.55);
            True(Show(map, "N1", "en-US").Page[^1] == "\u2265 " + Table([asDecimal ? 535.55m : 535.55], "N1", "en-US")[0], "the end of the legend");
        }
    }

    [Fact]
    public static void NumbersThatAreNamesAreWrittenAsInATable()
    {
        foreach (object value in new object[] { 535.55m, 535.55, 535.55f })
        {
            var chart = Chart.Bar(null, new[] { value }, v => v, _ => 1);
            chart.LabelFormat = "N1";
            True(Show(chart, "N0", "en-US").Page.Contains(Table([value], "N1", "en-US")[0]), value.GetType().Name);
            var map = Chart.HeatMap(null, new[] { value }, v => v, v => v, _ => 1);
            map.LabelFormat = "N1";
            Equal(2, Show(map, "N0", "en-US").Page.Count(text => text == Table([value], "N1", "en-US")[0]), "as a column and as a row;");
        }
    }
}

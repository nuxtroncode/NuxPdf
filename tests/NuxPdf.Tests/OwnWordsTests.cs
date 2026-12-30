using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>The words that NuxPdf writes by itself: "No data", "Bar chart", "Signed by" (NUXPDF-276).</summary>
public static class OwnWordsTests
{
    private sealed record Row(string Name, double? Value, bool IsTotal = false);
    private sealed record Job(string Name, DateOnly From, DateOnly To);
    private sealed record Cell(int Column, int Row, double Value);

    private static readonly Row[] Few = [new("Nord", 3), new("Süd", 4.5)], Many = [.. Enumerable.Range(1, 48).Select(i => new Row("N" + i, i % 7 == 0 ? -i : i))];
    private static readonly DateOnly Day = new(2027, 3, 1);

    private static byte[] FileOf(string? language, Action<Section> build)
    {
        var doc = new Document { Language = language };
        build(doc.AddSection());
        return doc.ToArray();
    }

    /// <summary>The description of each figure, with the language it is marked with in front, where there is one.</summary>
    private static string Says(string? language, Action<Section> build)
    {
        using var pdf = PdfDocument.Open(FileOf(language, build));
        return string.Join("|", ChartStepsTests.Figures(pdf).Select(figure => (figure.GetText("Lang") is { } marked ? $"[{marked}] " : "") + figure.GetText("Alt")));
    }

    private static T WithUnchecked<T>(Func<T> work)
    {
        OwnWords.TakesUnchecked = true;
        try { return work(); }
        finally { OwnWords.TakesUnchecked = false; }
    }

    [Theory]
    [InlineData("en-US", "")]
    [InlineData("en-GB", "")]
    [InlineData("EN", "")]
    [InlineData("de-DE", "[en] ")]
    [InlineData("fi", "[en] ")]
    [InlineData("eng", "[en] ")]
    [InlineData(null, "[en] ")]
    public static void AnEnglishDescriptionIsMarkedAsEnglish(string? language, string mark)
    {
        Assert.StartsWith(mark + "Bar chart: Umsatz. Nord: 3; Süd: 4", Says(language, s => s.AddBarChart("Umsatz", Few, r => r.Name, r => r.Value)), StringComparison.Ordinal);
        Equal(mark + "QR code: 4711", Says(language, s => s.AddQrCode("4711")));
        Equal(mark + "Barcode: 4711", Says(language, s => s.AddBarcode("4711", BarcodeType.Code128)));
        // Words of nobody, a name, and what the program wrote.
        Equal("50%", Says(language, s => s.AddProgressBar(1, 2)).Replace("\u00A0", "").Replace(" ", "")[..3]);
        Equal("Data Matrix: 4711", Says(language, s => s.AddDataMatrix("4711")));
        Equal("Umsatz im Norden", Says(language, s => s.AddBarChart("Umsatz", Few, r => r.Name, r => r.Value).AltText = "Umsatz im Norden"));
        Equal("Zur Seite", Says(language, s => s.AddQrCode("4711").AltText = "Zur Seite"));
    }

    [Fact]
    public static void EachPartOfADividedChartIsMarked()
    {
        var jobs = Enumerable.Range(0, 120).Select(i => new Job("Job " + i, Day.AddDays(i), Day.AddDays(i + 2))).ToList();
        var parts = Says("de", s => s.AddGanttChart("Plan", jobs, j => j.Name, j => j.From, j => j.To)).Split('|');
        True(parts.Length > 1, "more than one page");
        Assert.All(parts, part => Assert.StartsWith("[en] Gantt chart: Plan. Tasks ", part, StringComparison.Ordinal));
    }

    /// <summary>An English voice reads "59.256" as a little more than 59: what is marked as English has its numbers and dates in English form, and the drawing has them in that of the document.</summary>
    [Fact]
    public static void NumbersAndDatesOfAnEnglishDescriptionAreEnglish()
    {
        Row[] large = [new("Nord", 59256), new("Süd", 1234.5)];
        void Bars(Section s) => s.AddBarChart("Umsatz", large, r => r.Name, r => r.Value).AddTarget("Plan", 60000.5);
        Equal("[en] Bar chart: Umsatz. Nord: 59,256; Süd: 1,234.5. Target Plan: 60,000.5.", Says("de-DE", Bars));
        Equal("Balkendiagramm: Umsatz. Nord: 59.256; Süd: 1.234,5. Ziel Plan: 60.000,5.", WithUnchecked(() => Says("de-DE", Bars)));
        Assert.Contains("|Plan: 60.000,5|", Texts(FileOf("de-DE", Bars)), StringComparison.Ordinal);
        // The money stays the same, and shares and steps follow.
        Assert.StartsWith("[en] Bar chart. Nord: €59,256; ", Says("de-DE", s => s.AddBarChart(null, large, r => r.Name, r => r.Value).Format = "C0"), StringComparison.Ordinal);
        Assert.StartsWith("[en] Pie chart. Nord: 3 (40%); Süd: 4.5 (60%)", Says("de-DE", s => s.AddPieChart(null, Few, r => r.Name, r => r.Value)), StringComparison.Ordinal);
        Equal("[en] Waterfall chart. Nord: 59,256; Süd: +1,234.5; Total: 60,490.5.", Says("de-DE", s => s.AddWaterfallChart(null, large, r => r.Name, r => r.Value)));
        // A culture that is set is that of the drawing. In an English document it is that of the description too, as before.
        Assert.Contains("59,256", Says("de-DE", s => s.AddBarChart(null, large, r => r.Name, r => r.Value).Culture = new("fr-FR")), StringComparison.Ordinal);
        Assert.Contains("59.256", Says("en-US", s => s.AddBarChart(null, large, r => r.Name, r => r.Value).Culture = new("de-DE")), StringComparison.Ordinal);

        DateOnly[] months = [new(2027, 5, 1), new(2027, 10, 1)];
        Equal("[en] Line chart. May 2027: 5; Oct 2027: 10.", Says("de-DE", s => s.AddLineChart(null, months, d => d, d => d.Month)));
        Equal("[en] Gantt chart. A: 3 May 2027 \u2013 9 Oct 2027. Today: 4 May 2027.", Says("de-DE", s => s.AddGanttChart(null, [new Job("A", new(2027, 5, 3), new(2027, 10, 9))], j => j.Name, j => j.From, j => j.To).Today = new DateTime(2027, 5, 4)));
        // Rows that are dates, over several pages: their names are those of the drawing nowhere in the description.
        var days = Enumerable.Range(0, 120).Select(i => (Day: new DateOnly(2027, 5, 1).AddDays(i), Hour: i % 2, Value: 1000.5 + i)).ToList();
        string parts = Says("de-DE", s => s.AddHeatMap(null, days, d => d.Hour, d => d.Day, d => d.Value));
        True(parts.Split('|') is { Length: > 1 } all && all.All(part => part.StartsWith("[en] Heat map. Rows ", StringComparison.Ordinal)), parts);
        True(parts.Contains("May") && !parts.Contains("Mai") && parts.Contains("1,000.5") && !parts.Contains("1.000"), parts);
    }

    /// <summary>The tag is in English for its description. The names that are drawn are German, and the page says so.</summary>
    [Fact]
    public static void WhatIsDrawnKeepsTheLanguageOfTheDocument()
    {
        static string Content(byte[] file) { using var pdf = PdfDocument.Open(file); return string.Join("\n", pdf.Pages[0].Dictionary.GetArray("Contents")!.Items.Select(part => System.Text.Encoding.Latin1.GetString(((PdfStream)part.Resolve()).Decode()))); }
        void Bars(Section s) => s.AddBarChart("Umsatz", Few, r => r.Name, r => r.Value);
        string german = Content(TestOutput.Record(FileOf("de-DE", Bars)));
        Equal(1, Regex.Matches(german, @"/Figure <</MCID \d+>> BDC\n/Span <</Lang <FEFF00640065002D00440045>>> BDC\n").Count);
        Equal(Regex.Matches(german, @"\bB[DM]C\b").Count, Regex.Matches(german, @"\bEMC\b").Count);
        foreach (string? language in new[] { "en-US", null }) Assert.DoesNotContain("/Lang", Content(FileOf(language, Bars)), StringComparison.Ordinal);
        Assert.DoesNotContain("/Lang", Content(FileOf("de-DE", s => s.AddBarChart("Umsatz", Few, r => r.Name, r => r.Value).AltText = "Umsatz im Norden")), StringComparison.Ordinal);
    }

    [Fact]
    public static void AnRtfFileMarksItToo()
    {
        var doc = new Document { Language = "de-DE" };
        doc.AddSection().AddBarChart("Umsatz", Few, r => r.Name, r => r.Value);
        Assert.Contains("\\lang1033", doc.ToRtf(), StringComparison.Ordinal);
        doc.Language = "en-US";
        Assert.DoesNotContain("\\lang1033", doc.ToRtf(), StringComparison.Ordinal);
    }

    [Fact]
    public static void NoListIsTakenThatNobodyChecked()
    {
        foreach (var words in OwnWords.All)
        {
            Equal(words.Checked ? words : OwnWords.English, OwnWords.For(words.Language));
            Equal(words, WithUnchecked(() => OwnWords.For(words.Language + "-XX")));
            Equal(words.Checked, WithUnchecked(() => OwnWords.MarkIn(words.Language)) is null && OwnWords.MarkIn(words.Language) is null);
        }
        Equal("nb", WithUnchecked(() => OwnWords.For("no-NO").Language));
        Equal("en", WithUnchecked(() => OwnWords.For("nn").Language));
    }

    [Fact]
    public static void EachListHasTheSamePlacesForValues()
    {
        static string Places(string text) => string.Join(",", Regex.Matches(text, @"\{\d\}").Select(m => m.Value).Order());
        foreach (var words in OwnWords.All)
            foreach (var property in typeof(OwnWords).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.PropertyType == typeof(string)))
            {
                string its = (string)property.GetValue(words)!;
                Equal(Places((string)property.GetValue(OwnWords.English)!), Places(its), $"{words.Language}.{property.Name}");
                // What stands on a page is drawn in a built-in font, and what is read has no space too many.
                True(PdfFontFamily.Arimo.Regular.CanDisplay(its) && PdfFontFamily.Cousine.Regular.CanDisplay(its), $"{words.Language}.{property.Name}: the fonts have it");
                True(its.Trim() == its && !its.Contains("  "), $"{words.Language}.{property.Name}: spaces");
            }
    }

    [Fact]
    public static void AGermanChartIsGerman()
    {
        string Of(Action<Section> build) => WithUnchecked(() => Says("de-DE", build));
        Equal("Balkendiagramm: Umsatz. Nord: 3; Süd: 4,5. Ziel Plan: 5.", Of(s => s.AddBarChart("Umsatz", Few, r => r.Name, r => r.Value).AddTarget("Plan", 5)));
        Equal("Balkendiagramm. Umsatz: Nord: 3; Süd: 4,5. Linie Plan: Nord: 3; Süd: 4,5.", Of(s => s.AddBarChart(null, Few, r => r.Name).AddSeries("Umsatz", r => r.Value).AddLine("Plan", r => r.Value)));
        Equal("Liniendiagramm. 48 Werte von N1: 1 bis N48: 48; niedrigster Wert N42: -42; höchster Wert N48: 48.", Of(s => s.AddLineChart(null, Many, r => r.Name, r => r.Value)).Replace('\u2212', '-'));
        Assert.EndsWith("Gesamt: 7,5.", Of(s => s.AddPieChart(null, Few, r => r.Name, r => r.Value).Ring = true), StringComparison.Ordinal);
        Equal("Wasserfalldiagramm. Nord: 3; Süd: +4,5; Gesamt: 7,5.", Of(s => s.AddWaterfallChart(null, Few, r => r.Name, r => r.Value)));
        Equal("QR-Code: 4711", Of(s => s.AddQrCode("4711")));
        // One row: no word that would need its form for one.
        Assert.StartsWith("Heatmap. 48 Werte, Zeilen: 1, Spalten: 48; niedrigster Wert ", Of(s => s.AddHeatMap(null, Enumerable.Range(1, 48).Select(i => new Cell(i, 1, i)), c => c.Column, c => c.Row, c => c.Value)), StringComparison.Ordinal);
        var gantt = Of(s => s.AddGanttChart("Plan", [new Job("A", Day, Day.AddDays(3)), new Job("B", Day, Day.AddDays(9))], j => j.Name, j => j.From, j => j.To).Today = Day.AddDays(2).ToDateTime(default));
        Assert.StartsWith("Gantt-Diagramm: Plan. A: 1 M", gantt, StringComparison.Ordinal);
        Assert.Contains(". Heute: 3 M", gantt, StringComparison.Ordinal);
    }

    private static string Texts(byte[] file) { using var pdf = PdfDocument.Open(file); return string.Join("|", PageContent.Of(pdf.Pages[0]).Texts.Select(text => text.Value)); }

    [Fact]
    public static void TheWordsOnThePageFollowAndThoseOfTheProgramStay()
    {
        var slices = Enumerable.Range(1, 9).Select(i => new Row("S" + i, i)).ToList();
        Equal("Keine Daten", WithUnchecked(() => Texts(FileOf("de", s => s.AddBarChart(null, Array.Empty<Row>(), r => r.Name, r => r.Value)))));
        Assert.Contains("Sonstige (4)", WithUnchecked(() => Texts(FileOf("de", s => s.AddPieChart(null, slices, r => r.Name, r => r.Value)))), StringComparison.Ordinal);
        Assert.Contains("Gesamt", WithUnchecked(() => Texts(FileOf("de", s => s.AddWaterfallChart(null, Few, r => r.Name, r => r.Value)))), StringComparison.Ordinal);

        // Also where the program sets the very word that is there without it.
        foreach (string own in new[] { "Nichts da", "No data" }) Equal(own, WithUnchecked(() => Texts(FileOf("de", s => s.AddBarChart(null, Array.Empty<Row>(), r => r.Name, r => r.Value).EmptyText = own))));
        Assert.Contains("Other (4)", WithUnchecked(() => Texts(FileOf("de", s => s.AddPieChart(null, slices, r => r.Name, r => r.Value).OtherText = "Other"))), StringComparison.Ordinal);
        foreach (string? own in new[] { null, "Total" })
        {
            string texts = WithUnchecked(() => Texts(FileOf("de", s => s.AddWaterfallChart(null, Few, r => r.Name, r => r.Value).TotalText = own)));
            True(!texts.Contains("Gesamt") && texts.Contains("Total") == (own != null), texts);
        }
        var chart = Chart.Bar(null, Few, r => r.Name, r => r.Value);
        Equal((null, null, "Total"), (chart.EmptyText, chart.OtherText, chart.TotalText));

        // Null is the word of NuxPdf again, also after another was set. In English it is there in every document until a list was checked.
        void SetAndTakenBack(Chart of) { (of.EmptyText, of.OtherText) = ("Nichts da", "Rest"); (of.EmptyText, of.OtherText) = (null, null); }
        byte[] Empty() => FileOf("de", s => SetAndTakenBack(s.AddBarChart(null, Array.Empty<Row>(), r => r.Name, r => r.Value)));
        byte[] Pie() => FileOf("de", s => SetAndTakenBack(s.AddPieChart(null, slices, r => r.Name, r => r.Value)));
        Equal(("Keine Daten", "No data"), (WithUnchecked(() => Texts(Empty())), Texts(Empty())));
        Assert.Contains("Sonstige (4)", WithUnchecked(() => Texts(Pie())), StringComparison.Ordinal);
        Assert.Contains("Other (4)", Texts(Pie()), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("de-DE", false, "Signed by Anna Example", "en")]
    [InlineData("de-DE", true, "Unterzeichnet von Anna Example", null)]
    [InlineData("en-US", true, "Signed by Anna Example", "en")]
    public static void TheBoxOfASignatureIsInTheLanguageOfTheFile(string language, bool alsoUnchecked, string words, string? marked)
    {
        var doc = new Document { Title = "Vertrag", Language = language, PdfUA = PdfUALevel.UA1 };
        doc.AddSection().AddHeading("Vertrag");
        byte[] file = doc.ToArray();
        byte[] signed = alsoUnchecked ? WithUnchecked(() => Sign(file)) : Sign(file);
        TestOutput.Record(signed);
        using var pdf = PdfDocument.Open(signed);
        var field = (PdfDictionary)pdf.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items.Single().Resolve();
        Assert.StartsWith(words + ", 20", field.GetText("TU"));
        var tag = (PdfDictionary)pdf.Catalog.GetDict("StructTreeRoot")!.GetArray("K")!.Items[^1].Resolve();
        Equal(marked, tag.GetText("Lang"));

        // What the box shows, as the only content of a page, where another program reads it.
        var page = pdf.Pages[0].Dictionary;
        page["Resources"] = new PdfDictionary { ["XObject"] = new PdfDictionary { ["Box"] = field.GetDict("AP")!["N"]! } };
        page["Contents"] = new PdfRef(PdfStream.Create("/Box Do"u8.ToArray()));
        Assert.StartsWith(words + " 20", IndependentReader.TextOf(pdf.ToArray()), StringComparison.Ordinal);
    }

    private static byte[] Sign(byte[] file) => new NuxPdf.Signing.PdfSigner(TestCertificates.Of("Anna Example")) { Box = new NuxPdf.Signing.PdfSignatureBox(0, new PdfRect(50, 300, 250, 50)) }.Sign(file);
}

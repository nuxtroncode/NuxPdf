using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>Where a Gantt chart or a heat map goes on over the next pages, and where it does not (NUXPDF-233). Random documents are in <see cref="ChartPartsRandomTests"/>.</summary>
public static class ChartPartsTests
{
    private static Chart Plan(int tasks, string? title = "Plan") => Chart.Gantt(title, Enumerable.Range(1, tasks), i => $"Task{i}.", i => new DateOnly(2027, 1, 1).AddDays(i), i => new DateOnly(2027, 1, 20).AddDays(i));
    private static Chart Map(int rows, string? title = "Map") => Chart.HeatMap(title, Enumerable.Range(0, rows * 5), i => "Column " + i % 5, i => $"Task{i / 5 + 1}.", i => i);
    private static List<PageContent> Pages(Document doc) => [.. RoundTrip(doc.Render()).Pages.Select(PageContent.Of)];
    private static List<int> Rows(PageContent page) => [.. page.Texts.Where(text => text.Value.StartsWith("Task", StringComparison.Ordinal) && text.Value.EndsWith('.')).Select(text => int.Parse(text.Value[4..^1], System.Globalization.CultureInfo.InvariantCulture))];
    private static string AltOf(PdfDictionary figure) => ((PdfString)figure.Get("Alt")!.Resolve()).ToText();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void EachPageHasAFigureThatSaysWhatItShows(bool heat)
    {
        var doc = new Document { Title = "Parts", Tagged = true };
        var section = doc.AddSection();
        section.AddParagraph("Before");
        section.Add(heat ? Map(90) : Plan(90));
        section.AddParagraph("After");
        var pdf = RoundTrip(doc.Render());
        Equal(0, doc.Warnings.Count);
        var rows = pdf.Pages.Select(page => Rows(PageContent.Of(page))).ToList();
        True(rows.Count == 3 && rows.SelectMany(one => one).SequenceEqual(Enumerable.Range(1, 90)), string.Join(" | ", rows.Select(one => one.Count)));
        var figures = ChartStepsTests.Figures(pdf);
        Equal(3, figures.Count);
        for (int i = 0; i < 3; i++)
        {
            int from = rows[i][0], to = rows[i][^1], lowest = (from - 1) * 5, highest = to * 5 - 1;
            string day(int d) => new DateOnly(2027, 1, 1).AddDays(d).ToString("d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
            string says = AltOf(figures[i]);
            Equal(heat
                ? $"Heat map: Map. Rows {from} to {to} of 90, Task{from}. \u2013 Task{to}.. {(to - from + 1) * 5} values in {to - from + 1} rows and 5 columns; lowest Task{from}., Column 0: {lowest}; highest Task{to}., Column 4: {highest}."
                : to - from >= 40 ? $"Gantt chart: Plan. Tasks {from} to {to} of 90, {day(from)} \u2013 {day(to + 19)}. First Task{from}.: {day(from)} \u2013 {day(from + 19)}; last Task{to}.: {day(to)} \u2013 {day(to + 19)}."
                : $"Gantt chart: Plan. Tasks {from} to {to} of 90. {string.Join("; ", Enumerable.Range(from, to - from + 1).Select(d => $"Task{d}.: {day(d)} \u2013 {day(d + 19)}"))}.", says);
        }
        // The tags are in the order of the text: before, the three parts, after.
        var kids = (PdfArray)((PdfDictionary)(pdf.Catalog.GetDict("StructTreeRoot")!.Get("K")!.Resolve() is PdfArray top ? top.Items[0].Resolve() : pdf.Catalog.GetDict("StructTreeRoot")!.Get("K")!.Resolve())).Get("K")!.Resolve();
        Equal("P Figure Figure Figure P", string.Join(" ", kids.Items.Select(kid => ((PdfDictionary)kid.Resolve()).GetName("S"))));
    }

    [Fact]
    public static void ADescriptionOfTheProgramSaysInEachPartWhichRowsItHas()
    {
        var doc = new Document { Title = "Parts", Tagged = true };
        var chart = Plan(90);
        chart.AltText = "The plan is tight in May";
        doc.AddSection().Add(chart);
        var pdf = RoundTrip(doc.Render());
        var first = Rows(PageContent.Of(pdf.Pages[0]));
        Equal($"The plan is tight in May (Task1. \u2013 Task{first[^1]}.)", AltOf(ChartStepsTests.Figures(pdf)[0]));
        // One that is on one page has it alone.
        chart = Plan(5);
        chart.AltText = "Short";
        Equal("Short", ChartStepsTests.Says(chart));
    }

    [Fact]
    public static void WithAHeightAndInACellItIsOnOnePageAndSaysWhatIsMissing()
    {
        foreach (bool inCell in new[] { false, true })
            foreach (var chart in new[] { Plan(200), Map(200) })
            {
                var doc = new Document { Title = "Parts" };
                var section = doc.AddSection();
                if (!inCell) { chart.Height = 5000; section.Add(chart); }
                else { var table = section.AddTable(); table.AddColumn(); table.AddRow("").Cells[0].Add(chart); }
                var pages = Pages(doc).Where(page => page.Fills.Count > 0).ToList();
                Equal(1, pages.Count, "one page;");
                True(pages[0].Fills.TrueForAll(fill => fill.Area.Bottom <= pages[0].Height - 71.9), "inside the margins");
                True(doc.Warnings.Count == 1 && doc.Warnings[0].Message.Contains("names are not shown. Give it more height, or add it to a section without a height: there it goes on over the next pages"), string.Join("|", doc.Warnings));
            }
    }

    [Fact]
    public static void AWarningIsForAllPartsAndGivenOnce()
    {
        var doc = new Document();
        string cut = string.Join(' ', Enumerable.Repeat("very long name", 30));
        doc.AddSection().AddGanttChart("Plan", Enumerable.Range(0, 120), i => i == 110 ? cut : "Task " + i, i => new DateOnly(2027, 1, 1 + (i == 115 ? 9 : 1)), i => new DateOnly(2027, 1, 5));
        True(Pages(doc).Count > 2, "several pages");
        Equal(1, doc.Warnings.Count);
        True(doc.Warnings[0].Message.Contains("\"Task 115\" ends before it starts") && doc.Warnings[0].Message.Contains("a text was cut for want of room, the first \"very long name"), doc.Warnings[0].Message);
        doc = new Document();
        doc.AddSection().AddHeatMap("Map", Enumerable.Range(0, 200), i => "C", i => i == 190 ? cut : "Row " + i, i => i);
        doc.Render();
        True(doc.Warnings.Single().Message.Contains("the first \"very long name"), doc.Warnings[0].Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheTitleIsOnTheFirstPartAndTheDatesOrColumnsAreAboveEach(bool heat)
    {
        var doc = new Document();
        doc.AddSection().Add(heat ? Map(120) : Plan(120));
        var pages = Pages(doc);
        True(pages.Count > 2, "several pages");
        for (int i = 0; i < pages.Count; i++)
        {
            Equal(i == 0 ? 1 : 0, pages[i].Texts.Count(text => text.Value == (heat ? "Map" : "Plan")), "the title;");
            double first = pages[i].Texts.Where(text => text.Value.StartsWith("Task", StringComparison.Ordinal)).Min(text => text.Y);
            foreach (string name in heat ? Enumerable.Range(0, 5).Select(c => "Column " + c) : ["Jan 2027", "Feb 2027", "Mar 2027"])
                True(pages[i].Texts.Exists(text => (heat ? text.Value == name : name.StartsWith(text.Value, StringComparison.Ordinal)) && text.Y < first), $"{name} above part {i + 1}");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void NoPartHasOneOrTwoRowsAlone(bool heat)
    {
        // So many as a page has, and one, two and three more.
        var doc = new Document();
        doc.AddSection().Add(heat ? Map(120) : Plan(120));
        int page = Rows(Pages(doc)[0]).Count;
        for (int more = 1; more <= 3; more++)
        {
            doc = new Document();
            doc.AddSection().Add(heat ? Map(page + more) : Plan(page + more));
            var pages = Pages(doc);
            Equal(2, pages.Count);
            Equal(3, Rows(pages[1]).Count, $"{more} more than a page;");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AHeadingAndThreeRowsAreTogetherOrOnTheNextPage(bool heat)
    {
        int together = 0, moved = 0;
        for (double space = 400; space < 640; space += 4)
        {
            var doc = new Document();
            var section = doc.AddSection();
            section.AddParagraph("Above").SpaceAfter = space;
            section.AddHeading("Heading");
            section.Add(heat ? Map(90) : Plan(90));
            var pages = Pages(doc);
            int at = pages.FindIndex(page => page.Texts.Exists(text => text.Value == "Heading"));
            True(Rows(pages[at]).Count >= 3, $"{space} points above: {Rows(pages[at]).Count} rows beneath the heading");
            if (at == 0) together++; else moved++;
        }
        True(together > 5 && moved > 5, $"{together} beneath the text and {moved} on the next page");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void OnALowPageAHeadingStandsAboveTheRowsThatHaveRoom(bool heat)
    {
        // Three rows have room on a page, and beneath the heading only one or two: then these stand there, and the heading is not alone.
        var beneath = new HashSet<int>();
        for (double height = 246; height < 300; height += 3)
        {
            var doc = new Document();
            var section = doc.AddSection();
            section.PageSetup = new PageSetup { Size = new PageSize(400, height) };
            section.AddParagraph("Above").SpaceAfter = 60;
            section.AddHeading("Heading");
            section.Add(heat ? Map(60) : Plan(60));
            int rows = Rows(Pages(doc).First(page => page.Texts.Exists(text => text.Value == "Heading"))).Count;
            True(rows > 0, $"{height} points high: the heading is alone");
            beneath.Add(rows);
        }
        True(beneath.Contains(2) && beneath.Contains(3), string.Join(" ", beneath));
    }

    [Fact]
    public static void AnotherChartIsNotDivided()
    {
        // Bars from left to right that are higher than a page are made lower, as they were.
        var doc = new Document();
        doc.AddSection().AddBarChart("Bars", Enumerable.Range(0, 100), i => "A name that turns the bars " + i, i => i);
        var pages = Pages(doc);
        Equal(1, pages.Count);
        True(doc.Warnings.Single().Message.Contains("names are not shown"), doc.Warnings[0].Message);
    }

    [Fact]
    public static void ALongOneTakesNoLongerForEachRow()
    {
        // What is the same in each part is worked out once, and not for each page.
        void Render(int rows)
        {
            var doc = new Document { Title = "Long" };
            doc.AddSection().Add(Plan(rows));
            doc.Render();
        }
        Render(500);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Render(20000);
        InTime(watch.Elapsed.TotalSeconds < 10, $"20,000 tasks took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public static void EachPartHasTheValuesOfItsRows()
    {
        var doc = new Document();
        doc.AddSection().Add(Map(90));
        foreach (var page in Pages(doc))
            foreach (var name in page.Texts.Where(text => text.Value.StartsWith("Task", StringComparison.Ordinal)))
            {
                int row = int.Parse(name.Value[4..^1], System.Globalization.CultureInfo.InvariantCulture) - 1;
                Equal(string.Join(" ", Enumerable.Range(row * 5, 5)), string.Join(" ", page.Texts.Where(text => text.X > name.Right && Math.Abs(text.Y - name.Y) < 1).OrderBy(text => text.X).Select(text => text.Value)));
            }
    }

    [Fact]
    public static void AHeadingIsWithTheFirstRowsHoweverManyThereAre()
    {
        foreach (bool heat in new[] { false, true })
            for (int rows = 1; rows < 60; rows++)
            {
                var doc = new Document();
                var section = doc.AddSection();
                section.AddHeading("Heading");
                var text = section.AddParagraph("A line that is kept with the chart.");
                text.KeepWithNext = true;
                section.Add(heat ? Map(rows) : Plan(rows));
                var pages = Pages(doc);
                True(Rows(pages[0]).Count >= Math.Min(3, rows), $"{rows} rows, heat {heat}: {Rows(pages[0]).Count} beneath the heading");
                Equal(0, doc.Warnings.Count);
            }
    }

    [Fact]
    public static void InAFrameAndAHeaderItIsInOnePiece()
    {
        foreach (bool heat in new[] { false, true })
        {
            // One that has room is whole there, on one page and without a warning.
            var doc = new Document();
            var section = doc.AddSection();
            section.AddTextFrame(100, 100, 300).Content.Add(heat ? Map(12) : Plan(12));
            section.AddParagraph("Text");
            var pages = Pages(doc);
            True(pages.Count == 1 && Rows(pages[0]).SequenceEqual(Enumerable.Range(1, 12)) && doc.Warnings.Count == 0, string.Join("|", doc.Warnings));
            // One that is higher than the page is not divided, and a frame with a height says so, as of any content.
            doc = new Document();
            section = doc.AddSection();
            var frame = section.AddTextFrame(100, 100, 300);
            frame.Height = 400;
            frame.Content.Add(heat ? Map(90) : Plan(90));
            section.AddParagraph("Text");
            pages = Pages(doc);
            Equal(1, pages.Count);
            True(doc.Warnings.Count > 0, "a warning of the frame");
            // In a header it is on each page, whole.
            doc = new Document();
            section = doc.AddSection();
            section.Header.Add(heat ? Map(4) : Plan(4));
            section.AddParagraph("One");
            section.AddPageBreak();
            section.AddParagraph("Two");
            pages = Pages(doc);
            True(pages.Count == 2 && pages.TrueForAll(page => Rows(page).SequenceEqual([1, 2, 3, 4])), "in the header of both pages");
        }
    }
}

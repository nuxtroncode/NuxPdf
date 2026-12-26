using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// A leader is laid out and drawn as one item, a number of dots and the distance between them, and not as one object
/// for each dot, so that what it costs does not grow with its dots (NUXPDF-92). Its dots are where they were when
/// each was drawn by itself.
/// </summary>
public static class LeaderCostTests
{
    private static Document Lines(int count, double size, PageSize paper)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = size };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = paper };
        for (int i = 0; i < count; i++)
        {
            var p = section.AddParagraph();
            p.TabStops.Add(TabStop.RightEdge(TabLeader.Dots));
            p.AddText("x").AddTab().AddText("y");
        }
        return doc;
    }

    private static (long Allocated, byte[] Pdf) Measured(Document doc)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] pdf = doc.Render().ToArray();
        return (GC.GetAllocatedBytesForCurrentThread() - before, TestOutput.Record(pdf));
    }

    [Fact]
    public static void ALeaderCostsLittleHoweverManyDotsItHas()
    {
        // 1,000 lines with a leader of 2,000 dots each, in text of 0.18 points: one object for each dot took 1,046 MB
        // and made a file of 8 MB.
        var (allocated, pdf) = Measured(Lines(1000, 0.18, PageSize.Letter));
        True(allocated < 32L << 20, $"1,000 leaders of 2,000 dots were laid out and saved with {allocated:N0} bytes");
        True(pdf.Length < 200_000, $"and make a file of {pdf.Length:N0} bytes");
        var pages = PageContent.OfAll(pdf);
        var leaders = pages.SelectMany(page => page.Texts).Where(text => text.Value.Length > 0 && text.Value.All(c => c == '.')).ToList();
        Equal(1000, leaders.Count, "runs of dots, one for each leader:");
        Assert.All(leaders, leader => Equal(2000, leader.Value.Length, "dots of a leader:"));

        // A contents list of 200 headings on a page a million points wide: 218 MB and 2.1 MB.
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(1e6, 800) };
        section.AddTableOfContents();
        for (int i = 0; i < 200; i++) section.AddHeading("Heading " + i);
        (allocated, pdf) = Measured(doc);
        True(allocated < 32L << 20, $"the contents list was laid out and saved with {allocated:N0} bytes");
        True(pdf.Length < 200_000, $"and makes a file of {pdf.Length:N0} bytes");
    }

    public static readonly TheoryData<string, double, bool> Cases = Make();

    private static TheoryData<string, double, bool> Make()
    {
        var cases = new TheoryData<string, double, bool>();
        foreach (string family in new[] { "Helvetica", "Times", "Courier", "Arimo", "Tinos", "Cousine" })
            // Sizes with more than the four decimals that page content holds as well: a size is written rounded.
            foreach (double size in new[] { 6, 7.5, 11, 15.5, 24, 10.0 / 3, 100.0 / 9, 9.99995 })
                cases.Add(family, size, size != 11);
        return cases;
    }

    private static PdfFontFamily Family(string name) => name switch
    {
        "Helvetica" => PdfFontFamily.Helvetica, "Times" => PdfFontFamily.Times, "Courier" => PdfFontFamily.Courier,
        "Arimo" => PdfFontFamily.Arimo, "Tinos" => PdfFontFamily.Tinos, _ => PdfFontFamily.Cousine,
    };

    /// <summary>The font of a run: the regular face of the family, or its bold one for a heading.</summary>
    private static PdfFont FontOf(PdfFontFamily family, PageContent.Text run) =>
        new(run.Font == family.Bold.Name ? family.Bold : family.Regular, run.Size);

    /// <summary>A contents list with titles short and long, at three levels, on pages of US Letter or A4.</summary>
    private static Document Contents(PdfFontFamily family, double size, PageSize paper, bool tagged)
    {
        var doc = new Document { Font = family, FontSize = size, Tagged = tagged };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = paper };
        section.AddTableOfContents();
        string[] titles = { "Introduction", "Scope and purpose of this document", "A", "Methods", "Results in detail, with every table and figure the study made", "W" };
        for (int i = 0; i < 24; i++)
        {
            section.AddHeading(titles[i % titles.Length] + " " + i, 1 + i % 3);
            if (i % 4 == 3) section.AddPageBreak();
        }
        return doc;
    }

    /// <summary>
    /// Where the dots of a contents list are: as the guide has it, on a grid of 1.6 times the width of a period that
    /// starts at the left margin, so that the dots of one line are under those of the line above; from the first
    /// point of the grid 2 points after the title on, and as many as end 2 points before the page number. That is
    /// where they were when each dot was drawn by itself, to 0.0001 points in every case of these and of all the
    /// built-in fonts at sizes from 6 to 24 points in steps of a half, which was compared with the files of the
    /// version before. The text after a leader is spaced as it was.
    /// </summary>
    [Theory, MemberData(nameof(Cases))]
    public static void TheDotsOfALeaderAreWhereTheyWereWhenEachWasDrawnByItself(string family, double size, bool tagged)
    {
        var face = Family(family).Regular;
        foreach (var paper in new[] { PageSize.Letter, PageSize.A4 })
        {
            var doc = Contents(Family(family), size, paper, tagged);
            // A reader goes by the width the file gives a period: for an embedded font, in thousandths to two decimals.
            double margin = doc.PageSetup.Margins.Left, pitch = 1.6 * face.GetAdvance('.') * size, dot = Math.Round(face.GetAdvance('.') * 1000, 2) / 1000 * size;
            var page = PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()))[0];
            foreach (var run in page.Texts.Where(text => !text.Value.All(c => c == '.')))
            {
                // Spaced by its characters and their kerning, with no spacing between them that a leader left behind.
                var font = FontOf(Family(family), run);
                for (int k = 1; k < run.Starts.Count; k++)
                    True(Math.Abs(run.Starts[k] - run.Starts[0] - font.MeasureWidth(run.Value[..(k + 1)]) + font.MeasureWidth(run.Value[k..(k + 1)])) < 0.01, $"\"{run.Value}\" is spaced by its characters");
            }
            // The leaders, a line each, with the title before and the page number after.
            var leaders = page.Dots.GroupBy(d => d.Y).ToList();
            True(leaders.Count >= 6, $"the first page of the contents has {leaders.Count} leaders");
            foreach (var leader in leaders)
            {
                var starts = leader.Select(d => d.X).ToList();
                var title = page.Texts.Last(text => text.Y == leader.Key && text.X < starts[0]);
                var number = page.Texts.Single(text => text.Y == leader.Key && text.X > starts[^1]);
                double titleEnd = title.X + FontOf(Family(family), title).MeasureWidth(title.Shown), last = number.X - 2 + 0.01;
                Assert.All(leader, d => TestSupport.Equal(tagged ? "" : null, d.Run.Artifact, "a leader is decoration in a tagged document:"));
                for (int k = 0; k < starts.Count; k++)
                {
                    double onGrid = (starts[k] - margin) / pitch;
                    True(Math.Abs(onGrid - Math.Round(onGrid)) * pitch < 0.001, $"a dot of \"{title.Value}\" is on the grid: {starts[k]}");
                    if (k > 0) True(Math.Abs(starts[k] - starts[k - 1] - pitch) < 0.001, $"a dot of \"{title.Value}\" is {pitch} points after the one before");
                }
                True(starts[0] >= titleEnd + 2 - 0.001 && starts[0] - pitch < titleEnd + 2 + 0.001, $"the first dot of \"{title.Value}\" is the first on the grid 2 points after the title, at {titleEnd}: {starts[0]}");
                // A page number takes the room of the widest one until the pages are known, so the tab can end before it.
                True(starts[^1] + dot <= last + 0.001, $"the last dot of \"{title.Value}\" ends 2 points before the page number at {number.X}: {starts[^1]}");
            }

            // The tab of a line by itself, where the layout ends it: as many dots as end 2 points before that, to 0.01.
            var line = Lines(1, size, paper);
            line.Font = Family(family);
            var paragraph = (Paragraph)line.Sections[0].Blocks[0];
            double width = paper.Width - line.PageSetup.Margins.Left - line.PageSetup.Margins.Right;
            var tab = LayoutEngine.LayoutParagraph(paragraph, width, new LayoutContext(), line.BaseTextStyle()).OfType<LineFragment>().Single().Pieces.Single(piece => piece.IsTab);
            page = PageContent.OfAll(TestOutput.Record(line.Render().ToArray()))[0];
            var dots = page.Dots;
            double first = Math.Ceiling((tab.X + 2) / pitch) * pitch;
            Equal((int)Math.Floor((tab.X + tab.Width - 2 + 0.01 - first) / pitch), dots.Count, "dots of a line by itself:");
            True(Math.Abs(margin + first - dots[0].X) < 0.001, $"the first dot of a line by itself is at {margin + first}: {dots[0].X}");
        }
    }

    /// <summary>
    /// A leader ends 2 points before its tab stop, and a dot that would end up to 0.01 points past that is drawn: ten
    /// dots where the tenth ends 0.005 points past it, nine where it would end 0.015 points past it.
    /// </summary>
    [Theory]
    [InlineData(0.005, 10)]
    [InlineData(0.015, 9)]
    public static void ALeaderHasTheDotsThatEndAtMostAHundredthOfAPointPastItsEnd(double past, int count)
    {
        var font = new PdfFont(PdfFontFace.Helvetica, 10);
        double pitch = 1.6 * font.MeasureWidth("."), start = Math.Ceiling((font.MeasureWidth("x") + 2) / pitch) * pitch;
        double stop = start + 10 * pitch - past + 2;
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 10 };
        var paragraph = doc.AddSection().AddParagraph();
        paragraph.TabStops.Add(new TabStop(stop, TabAlignment.Left, TabLeader.Dots));
        paragraph.AddText("x").AddTab().AddText("y");
        var tab = LayoutEngine.LayoutParagraph(paragraph, 400, new LayoutContext(), doc.BaseTextStyle()).OfType<LineFragment>().Single().Pieces.Single(piece => piece.IsTab);
        True(Math.Abs(tab.X + tab.Width - stop) < 1e-9, $"the tab ends at its stop, {stop}: {tab.X + tab.Width}");
        var dots = PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()))[0].Dots;
        Equal(count, dots.Count, "dots:");
        True(Math.Abs(dots[0].X - doc.PageSetup.Margins.Left - start) < 0.001, $"the first dot is at {start} from the margin: {dots[0].X}");
    }

    /// <summary>
    /// A reader gets the same text from a leader of one text operation as from the same dots drawn one at a time
    /// where it put them, as they were drawn before. The page drawn by hand has every other run of text where it is.
    /// </summary>
    [Theory]
    [InlineData("Helvetica", 11.0)]
    [InlineData("Arimo", 9.5)]
    [InlineData("Courier", 24.0)]
    public static void AReaderGetsTheSameTextFromALeaderAsFromItsDotsDrawnOneByOne(string family, double size)
    {
        byte[] pdf = TestOutput.Record(Contents(Family(family), size, PageSize.Letter, tagged: false).Render().ToArray());
        var page = PageContent.OfAll(pdf)[0];
        var byHand = new PdfDocument();
        using (var g = byHand.AddPage(PageSize.Letter).CreateGraphics())
            foreach (var run in page.Texts)
            {
                var font = FontOf(Family(family), run);
                if (run.Value.All(c => c == '.')) foreach (double x in run.Starts) g.DrawString(".", font, run.Color, x, run.Y);
                else g.DrawString(run.Value, font, run.Color, run.X, run.Y);
            }
        string expected = IndependentReader.TextOf(TestOutput.Record(byHand.ToArray()));
        True(expected.Contains(". . .") || expected.Contains("..."), "the page drawn by hand has dots: " + expected);
        Equal(expected, IndependentReader.TextOf(pdf, page: 1), $"the text {IndependentReader.Name} reads:");
    }
}

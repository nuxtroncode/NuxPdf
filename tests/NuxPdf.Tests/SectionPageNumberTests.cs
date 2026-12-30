using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Page numbers that start again with a section (<see cref="Section.FirstPageNumber"/>, NUXPDF-160). The sections from
/// one that sets it to the next that does are one run of numbers with a count of its own.
/// </summary>
public static class SectionPageNumberTests
{
    private static Document NewDocument(bool tagged = false) => new() { Font = PdfFontFamily.Helvetica, Tagged = tagged };

    private static Section Add(Document doc, int? first, int pages, bool footer = true)
    {
        var s = doc.AddSection();
        s.FirstPageNumber = first;
        if (footer) s.Footer.AddParagraph("<").AddPageNumber().AddText(" of ").AddPageCount().AddText(">");
        for (int i = 1; i < pages; i++) s.AddPageBreakAfter("text");
        return s;
    }

    private static void AddPageBreakAfter(this Section s, string text) { s.AddParagraph(text); s.AddPageBreak(); s.AddParagraph("more"); }

    /// <summary>The text of each page without spaces.</summary>
    private static List<string> TextsOf(PdfDocument pdf) =>
        PageContent.OfAll(TestOutput.Record(pdf.ToArray())).ConvertAll(page => string.Concat(page.Texts.Select(t => t.Value)).Replace(" ", ""));

    /// <summary>What stands between &lt; and &gt; on each page.</summary>
    private static string Marked(PdfDocument pdf) =>
        string.Join(" ", TextsOf(pdf).Select(text => string.Join("+", Regex.Matches(text, "<(.*?)>").Select(m => m.Groups[1].Value))));

    /// <summary>The ranges of page labels: "page from 0: first number". Empty without any.</summary>
    private static string LabelsOf(PdfDocument pdf)
    {
        if (pdf.Catalog.GetDict("PageLabels") is not { } labels) return "";
        var nums = labels.GetArray("Nums")!.Items;
        return string.Join(", ", Enumerable.Range(0, nums.Count / 2).Select(i =>
        {
            var range = (PdfDictionary)nums[2 * i + 1].Resolve();
            Equal("D", range.GetName("S"));
            return $"{((PdfNumber)nums[2 * i].Resolve()).Value}: {(range["St"] is PdfNumber start ? start.Value : 1)}";
        }));
    }

    // Each section: its pages, with "=n" where it sets the first number.
    [Theory]
    [InlineData("2 1", "1of3 2of3 3of3", "")]
    [InlineData("2=1 1", "1of3 2of3 3of3", "")]
    [InlineData("2=1 1=1 3=1", "1of2 2of2 1of1 1of3 2of3 3of3", "0: 1, 2: 1, 3: 1")]
    [InlineData("2 1=1", "1of2 2of2 1of1", "0: 1, 2: 1")]
    [InlineData("1=1 2 1 2=1 1", "1of4 2of4 3of4 4of4 1of3 2of3 3of3", "0: 1, 4: 1")]
    [InlineData("3=5", "5of7 6of7 7of7", "0: 5")]
    [InlineData("1 2=5 1", "1of1 5of7 6of7 7of7", "0: 1, 1: 5")]
    [InlineData("2 1=3", "1of2 2of2 3of3", "")]
    [InlineData("1=1000000000 1", "1000000000of1000000001 1000000001of1000000001", "0: 1000000000")]
    public static void EachRunHasItsNumbersItsCountAndItsLabels(string sections, string numbers, string labels)
    {
        foreach (bool tagged in new[] { false, true })
        {
            var doc = NewDocument(tagged);
            foreach (string[] section in sections.Split(' ').Select(s => s.Split('=')))
                Add(doc, section.Length > 1 ? int.Parse(section[1]) : null, int.Parse(section[0]));
            var pdf = RoundTrip(doc.Render());
            Equal(numbers, Marked(pdf));
            Equal(labels, LabelsOf(pdf));
            Assert.Empty(doc.Warnings);
        }
    }

    [Fact]
    public static void AnEmptySectionHasAPageOfItsRun()
    {
        var doc = NewDocument();
        Add(doc, 1, 1);
        foreach (int? first in new int?[] { 1, null, 1 })
        {
            var s = doc.AddSection();
            s.FirstPageNumber = first;
            s.Footer.AddParagraph("<").AddPageNumber().AddText(" of ").AddPageCount().AddText(">");
        }
        Equal("1of1 1of2 2of2 1of1", Marked(doc.Render()));
        // A document without any section is a page without a label.
        Equal("", LabelsOf(NewDocument().Render()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(1_000_000_001)]
    [InlineData(int.MaxValue)]
    public static void ANumberThatIsNoneIsRefusedAndTheOneBeforeStays(int number)
    {
        var s = new Section();
        True(s.FirstPageNumber is null, "it is null unless it is set");
        s.FirstPageNumber = 3;
        Assert.Contains("from 1 to", Assert.Throws<ArgumentOutOfRangeException>("value", () => s.FirstPageNumber = number).Message);
        Equal(3, s.FirstPageNumber);
        s.FirstPageNumber = null;
        True(s.FirstPageNumber is null, "it can be null again");
    }

    [Fact]
    public static void WithoutItOrWithOneInTheFirstSectionAFileIsTheSame()
    {
        byte[] With(int? first)
        {
            var doc = new Document { Title = "The same" };
            var s = Add(doc, first, 3);
            s.AddTableOfContents();
            s.AddHeading("Heading").AddPageCount();
            Add(doc, null, 2).AddTable().AddRow("a").AddCell().AddParagraph().AddPageNumber();
            var pdf = doc.Render();
            pdf.Reproducible = true;
            return pdf.ToArray();
        }
        Assert.Equal(With(null), With(1));
    }

    // ---- against a document for each run ----------------------------------------------------------------------

    /// <summary>Some sections with numbers and counts in every place there is, on 1 to about 40 pages.</summary>
    private static List<Section> RandomSections(Random r)
    {
        var doc = NewDocument();
        for (int n = 1 + r.Next(3); n > 0; n--)
        {
            var s = Add(doc, null, 1, footer: r.Next(4) != 0);
            s.PageSetup = new PageSetup { Size = new PageSize(200 + r.Next(400), 200 + r.Next(500)), Margins = new Margins(20 + r.Next(60)) };
            if (r.Next(3) == 0) s.Header.AddTable().AddRow("header").AddCell().AddParagraph().AddPageNumber().AddText("/").AddPageCount();
            if (r.Next(6) == 0) for (int i = 0; i < 60; i++) s.Header.AddParagraph("too tall ").AddPageCount();
            for (int blocks = r.Next(12); blocks > 0; blocks--)
                switch (r.Next(6))
                {
                    case 0: s.AddPageBreak(); break;
                    case 1: s.AddSpacer(r.Next(300)); break;
                    case 2: s.AddTextFrame(0, r.Next(100), 100).Content.AddParagraph("in a frame ").AddPageNumber().AddText(" of ").AddPageCount(); break;
                    case 3:
                        var t = s.AddTable();
                        t.AllowRowsToSplit = r.Next(2) == 0;
                        t.AddColumn(50 + r.Next(80));
                        t.AddHeaderRow().AddCell().AddParagraph("on ").AddPageNumber().AddText(" of ").AddPageCount();
                        for (int rows = r.Next(40); rows > 0; rows--)
                        {
                            var cell = t.AddRow().AddCell("row");
                            for (int k = r.Next(8) == 0 ? 60 : r.Next(3); k > 0; k--) cell.AddParagraph("row on ").AddPageNumber();
                        }
                        break;
                    default:
                        var p = s.AddParagraph(string.Concat(Enumerable.Repeat("word ", r.Next(400))));
                        (p.Alignment, p.KeepWithNext, p.WidowControl) = ((TextAlignment)r.Next(4), r.Next(3) == 0, r.Next(2) == 0);
                        for (int k = r.Next(3) == 0 ? r.Next(60) : 0; k > 0; k--) p.AddPageCount().AddText(" ").AddPageNumber().AddText(" ");
                        break;
                }
        }
        return doc.Sections.ToList();
    }

    /// <summary>In one file, each as a run from 1, random documents have on every page the content they have in a file of their own, byte for byte.</summary>
    [Fact]
    public static void ARunIsAsInADocumentOfItsOwn()
    {
        int pages = 0, longest = 0;
        for (int i = 0; i < 40; i++)
        {
            var r = new Random(160_000 + i);
            var together = NewDocument();
            var expected = new List<string>();
            var warnings = new List<(int, string)>();
            for (int run = 0; run < 4; run++)
            {
                var sections = RandomSections(r);
                var alone = NewDocument();
                foreach (var section in sections) alone.Sections.Add(section);
                var content = alone.Render().Pages.Select(ContentOf).ToList();
                warnings.AddRange(alone.Warnings.Select(w => (expected.Count + w.PageNumber, w.Kind.ToString())));
                expected.AddRange(content);
                longest = Math.Max(longest, content.Count);
                sections[0].FirstPageNumber = 1;
                foreach (var section in sections) together.Sections.Add(section);
            }
            var actual = together.Render().Pages.Select(ContentOf).ToList();
            Equal(expected.Count, actual.Count, $"pages of documents {i}:");
            for (int p = 0; p < expected.Count; p++) True(expected[p] == actual[p], $"page {p + 1} of documents {i} is another one than in a file of its own");
            Assert.Equal(warnings, together.Warnings.Select(w => (w.PageNumber, w.Kind.ToString())));
            pages += expected.Count;
        }
        True(pages > 500 && longest > 10, $"{pages} pages, {longest} in the longest run");
    }

    /// <summary>A count that moves the pages it is on, back and forth: PageBreakTests has the document. Or a reference to the last page.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ACountThatNeverSettlesIsWrittenAsItCameOutAndLeavesTheOtherRunsAlone(bool reference)
    {
        static string Lines(string text, int count) => string.Join('\n', Enumerable.Range(1, count).Select(i => $"{text}{i:000}"));
        void Unsettled(Document doc, int filler, string end)
        {
            var s = doc.AddSection();
            s.FirstPageNumber = 1;
            s.AddParagraph(Lines("F", filler));
            var p = s.AddParagraph(Lines("K", 46) + "\n");
            p.KeepWithNext = true;
            for (int k = 0; k < 40; k++) (reference ? p.AddPageReference(end) : p.AddPageCount()).AddText(" ");
            s.AddParagraph(Lines("N", 3));
            s.AddParagraph(Lines("T", 10)).Bookmark = end;
        }
        for (int filler = 352; filler < 364; filler++)
        {
            var doc = NewDocument();
            Add(doc, 1, 2);
            Unsettled(doc, filler, "a");
            // With the references only the footers show a count, so they are made again after the last layout.
            var between = Add(doc, 1, 3).AddParagraph("(");
            (reference ? between.AddText("3") : between.AddPageCount()).AddText(")");
            Unsettled(doc, filler, "b");
            var pages = PageContent.OfAll(doc.Render().ToArray());
            int ends = (pages.Count - 5) / 2;
            var texts = pages.ConvertAll(page => page.AllText.Replace(" of ", "of"));
            var own = texts.Slice(2, ends).Concat(texts.Slice(5 + ends, ends)).SelectMany(text => Regex.Matches(text, @"\b\d+\b").Select(m => m.Value)).ToList();
            Equal(80, own.Count);
            Equal(ends.ToString(), string.Join(",", own.Distinct()), $"the numbers with {filler} lines before:");
            string others = string.Concat(new[] { 0, 1, 2 + ends, 3 + ends, 4 + ends }.Select(i => texts[i])).Replace(" ", "");
            Assert.Equal(["<1of2>", "<2of2>", "<1of3>", "<2of3>", "<3of3>", "(3)"], Regex.Matches(others, @"<.*?>|\(.*?\)").Select(m => m.Value).OrderBy(m => m[0] == '('));
        }
    }

    // ---- places a number is in --------------------------------------------------------------------------------

    /// <summary>A row divided between pages, a header row and a nested table, each in a run that starts anew after 12 pages.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ANumberInATableIsThatOfItsPageInTheRun(bool tagged)
    {
        var doc = NewDocument(tagged);
        for (int run = 0; run < 2; run++)
        {
            var s = Add(doc, run == 0 ? null : 4, 1);
            var t = s.AddTable();
            t.AllowRowsToSplit = true;
            t.AddColumn();
            t.AddHeaderRow().AddCell().AddParagraph("[").AddPageNumber().AddText("/").AddPageCount().AddText("]");
            var cell = t.AddRow().AddCell();
            for (int i = 0; i < 300; i++) cell.AddParagraph("[").AddPageNumber().AddText("]");
            var inner = cell.AddTable();
            inner.AddColumn();
            for (int i = 0; i < 100; i++) inner.AddRow().AddCell().AddParagraph("[").AddPageNumber().AddText("]");
        }
        var texts = TextsOf(doc.Render());
        int each = texts.Count / 2;
        True(each >= 10, $"{each} pages in each run");
        for (int i = 0; i < texts.Count; i++)
        {
            int number = i < each ? i + 1 : i - each + 4, last = i < each ? each : each + 3;
            Assert.Contains($"<{number}of{last}>", texts[i]);
            var numbers = Regex.Matches(texts[i], @"\[(.*?)\]").Select(m => m.Groups[1].Value).ToList();
            Equal($"{number}/{last}", numbers[0], $"the header row on page {i + 1}");
            True(numbers.Count > 2 && numbers.Skip(1).All(n => n == number.ToString()), $"page {i + 1} shows {string.Join(" ", numbers.Distinct())}");
        }
    }

    /// <summary>
    /// What is beside the number of a header row is placed anew on each page: with the count of its own run, as in a
    /// document that has this run alone.
    /// </summary>
    [Fact]
    public static void TheCountBesideANumberInAHeaderRowIsThatOfItsRun()
    {
        static void Fill(Section s, int pages)
        {
            s.FirstPageNumber = 1;
            var t = s.AddTable();
            t.AddColumn(null, TextAlignment.Right);
            t.AddHeaderRow().AddCell().AddParagraph("page ").AddPageNumber().AddText(" of ").AddPageCount().AddText(" pages");
            for (int i = 0; i < pages; i++) t.AddRow("row").MinHeight = 600;
        }
        var together = NewDocument();
        var expected = new List<string>();
        foreach (int pages in new[] { 11, 104, 12 })
        {
            Fill(together.AddSection(), pages);
            var alone = NewDocument();
            Fill(alone.AddSection(), pages);
            expected.AddRange(alone.Render().Pages.Select(ContentOf));
        }
        Assert.Equal(expected, together.Render().Pages.Select(ContentOf));
        Equal(127, expected.Count);
    }

    /// <summary>
    /// The same table in two runs, the first the longer one. Its header row is laid out with room for the widest number,
    /// so no line passes the edge of the column.
    /// </summary>
    [Fact]
    public static void ATableInTwoRunsHasRoomForTheWidestNumber()
    {
        static double End(PageContent.Text text) => text.X + new PdfFont(text.Font == "Helvetica-Bold" ? PdfFontFace.HelveticaBold : PdfFontFace.Helvetica, text.Size).MeasureWidth(text.Value);
        for (double width = 20; width < 80; width += 1.5)
        {
            var doc = NewDocument();
            var shared = new Table { CellPadding = 0 };
            shared.AddColumn(width);
            shared.AddHeaderRow().AddCell().AddParagraph("aa bb ").AddPageNumber().AddText("x cc dd ee");
            for (int i = 0; i < 4; i++) shared.AddRow("r").MinHeight = 340;
            foreach (int first in new[] { 1000, 1 })
            {
                var s = doc.AddSection();
                s.FirstPageNumber = first;
                s.Add(shared);
            }
            var pages = PageContent.OfAll(doc.Render().ToArray());
            Assert.Equal(new[] { 1000, 1001, 1002, 1003, 1, 2, 3, 4 }.Select(n => $"aabb{n}xccddeer"), pages.Select(page => string.Concat(page.Texts.Select(t => t.Value)).Replace(" ", "")));
            Assert.All(pages.SelectMany(page => page.Texts), text => True(End(text) <= 72 + width + 0.01, $"\"{text.Value}\" ends at {End(text)} in a column of {width}"));
        }
    }

    /// <summary>One paragraph in the footers of all sections, and headers too tall for the page, which are laid out once for many pages.</summary>
    [Fact]
    public static void AReusedHeaderHasTheCountOfEachRun()
    {
        var doc = NewDocument();
        var shared = new Paragraph("<").AddPageNumber().AddText(" of ").AddPageCount().AddText(">");
        var count = new Paragraph("(").AddPageCount().AddText(")");
        foreach (int pages in new[] { 2, 12, 2, 1 })
        {
            var s = Add(doc, 1, pages, footer: false);
            s.PageSetup.Margins = new Margins(300, 72, 300, 72);
            for (int i = 0; i < 40; i++) s.Header.AddParagraph("tall");
            s.Header.Add(count);
            s.Header.Add(shared);
        }
        var texts = TextsOf(doc.Render());
        var expected = new[] { 2, 12, 2, 1 }.SelectMany(pages => Enumerable.Range(1, pages).Select(n => $"({pages})<{n}of{pages}>")).ToList();
        Equal(expected.Count, texts.Count);
        for (int i = 0; i < texts.Count; i++) Assert.Contains(expected[i], texts[i]);
        Assert.All(doc.Warnings, w => Equal(LayoutWarningKind.HeaderOrFooterTooTall, w.Kind));
    }

    /// <summary>The numbers of a contents list and of page references are those on the pages, and the links lead to the right ones of two pages with the same number.</summary>
    [Fact]
    public static void AContentsListAndPageReferencesHaveTheNumbersThatAreOnThePages()
    {
        var doc = NewDocument(tagged: true);
        var front = Add(doc, null, 1);
        front.AddTableOfContents();
        front.AddParagraph("[").AddPageReference("a").AddText("|").AddPageReference("b").AddText("|").AddPageReference("header").AddText("|").AddInternalLink("go", "b").AddText("]");
        for (int part = 0; part < 2; part++)
        {
            var s = Add(doc, part == 0 ? 1 : 9, 2);
            s.AddHeading("Part" + part).Bookmark = part == 0 ? "a" : "b";
            s.AddTable().AddRow().AddCell().AddParagraph("[").AddPageReference("a").AddText("]");
            if (part == 1) s.Header.AddParagraph("top").Bookmark = "header";
        }
        var pdf = RoundTrip(doc.Render());
        var texts = TextsOf(pdf);
        Assert.Matches(@"Part0\.*2Part1\.*10\[2\|10\|9\|go\]", texts[0]);
        Assert.Contains("[2]", texts[2]);
        Assert.Contains("[2]", texts[4]);
        var targets = pdf.Pages[0].Dictionary.GetArray("Annots")!.Items
            .Select(a => ((PdfDictionary)a.Resolve()).GetArray("Dest")![0].Resolve())
            .Select(page => pdf.Pages.ToList().FindIndex(p => ReferenceEquals(p.Dictionary, page))).Distinct().Order();
        Assert.Equal([2, 3, 4], targets);
        True(ReferenceEquals(pdf.Pages[4], pdf.Outline.Items[1].Page), "the bookmark leads to the fifth page of the file");
        Equal("0: 1, 1: 1, 3: 9", LabelsOf(pdf));
    }

    [Fact]
    public static void AWarningHasThePageOfTheFile()
    {
        var doc = NewDocument();
        Add(doc, 1, 2);
        Add(doc, 7, 2).AddParagraph("\u0416").AddPageReference("nowhere");
        doc.Render();
        Assert.Equal([4, 4], doc.Warnings.Select(w => w.PageNumber));
        Assert.All(doc.Warnings, w => Assert.Contains("page 4", w.Message));
    }

    [Fact]
    public static void MergingKeepsThePrintedNumbersAndTheLabels()
    {
        var doc = NewDocument();
        Add(doc, 1, 2);
        Add(doc, 1, 1);
        var merged = PdfDocument.Merge(doc.Render(), doc.Render());
        Equal("1of2 2of2 1of1 1of2 2of2 1of1", Marked(merged));
        // A viewer shows each page the number that is printed on it, as in the parts (NUXPDF-253).
        Equal("0: 1, 2: 1, 3: 1, 5: 1", LabelsOf(merged));
    }

    /// <summary>Several hundred letters in one file, each with its count in the text and in the footer.</summary>
    [Fact]
    public static void ManyRunsEachHaveTheirOwnCount()
    {
        var doc = NewDocument();
        for (int i = 0; i < 400; i++) Add(doc, 1, 1 + i % 4).AddParagraph("(").AddPageCount().AddText(")");
        var texts = TextsOf(doc.Render());
        int at = 0;
        for (int i = 0; i < 400; i++)
            for (int n = 1, of = 1 + i % 4; n <= of; n++, at++)
                True(texts[at].Contains($"<{n}of{of}>") && (n < of || texts[at].Contains($"({of})")), $"page {n} of letter {i} has: {texts[at]}");
        Equal(texts.Count, at);
    }

    // ---- RTF --------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("1 1", "NUMPAGES NUMPAGES", "- -")]
    [InlineData("1=1 1=1 1=1", "SECTIONPAGES SECTIONPAGES SECTIONPAGES", "1 1 1")]
    [InlineData("1 1=1 1", "SECTIONPAGES NUMPAGES NUMPAGES", "- 1 -")]
    [InlineData("1=1 1=5", "SECTIONPAGES NUMPAGES", "1 5")]
    [InlineData("1=1", "NUMPAGES", "1")]
    public static void RtfStartsTheNumbersAgainAndCountsThePagesOfASectionThatIsARun(string sections, string counts, string starts)
    {
        var doc = NewDocument();
        foreach (string[] section in sections.Split(' ').Select(s => s.Split('=')))
            Add(doc, section.Length > 1 ? int.Parse(section[1]) : null, 1);
        string[] written = Regex.Split(doc.ToRtf(), @"\\sectd").Skip(1).ToArray();
        Equal(counts, string.Join(" ", written.Select(s => Regex.Match(s, "NUMPAGES|SECTIONPAGES").Value)));
        Equal(starts, string.Join(" ", written.Select(s => Regex.Match(s, @"^[^{]*\\pgnrestart\\pgnstarts(\d+)[\\\n]") is { Success: true } m ? m.Groups[1].Value : "-")));
    }
}

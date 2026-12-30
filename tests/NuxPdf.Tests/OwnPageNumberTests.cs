using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// A paragraph in the text shows the number of the page it starts on, whatever brought it there (NUXPDF-268): the page breaker lays a block out
/// for the page it is filling, and has many ways to start it on a later one.
/// </summary>
public static class OwnPageNumberTests
{
    private static string Lines(string word, int count) => string.Join("\n", Enumerable.Repeat(word, count));

    /// <summary>What each page shows, in the order of its lines.</summary>
    private static List<string> Said(Document doc) => PageContent.OfAll(TestOutput.Record(doc.ToArray()))
        .ConvertAll(page => string.Concat(page.Texts.Where(text => text.Artifact is null).OrderBy(text => text.Y).ThenBy(text => text.X).Select(text => text.Value)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AParagraphOfBlocksThatAreDividedForTheirNotesShowsThePageItIsOn(bool inFrame)
    {
        var doc = new Document();
        var s = doc.AddSection();
        s.AddHeading("Terms", 1);
        var kept = s.AddKeepTogether();
        kept.AddParagraph(Lines("a", 39)).AddFootnote("first");
        var t = kept.AddParagraph("t1\nt2");
        t.KeepWithNext = true;
        t.AddFootnote(Lines("second ", 7));
        (inFrame ? kept.AddTextFrame(200, 300, 200).Content : kept).AddParagraph("This is page ").AddPageNumber().AddText(".");
        var pages = Said(doc);
        Equal(2, pages.Count);
        Assert.Contains("This is page 2.", pages[1]);
        Assert.DoesNotContain("This is page", pages[0]);
    }

    [Fact]
    public static void AParagraphThatStartsAPageBehindNotesThatFillOneShowsThePageItIsOn()
    {
        var doc = new Document();
        var s = doc.AddSection();
        s.AddParagraph("A").AddFootnote(Lines("n", 121));
        var p = s.AddParagraph("This is page ");
        p.AddPageNumber().AddText(" of ").AddPageCount().AddText(", ").AddDocumentPageNumber().AddText(" in the file.\nb1\nb2");
        p.PageBreakBefore = true;
        var pages = Said(doc);
        Equal(3, pages.Count);
        Assert.Contains("This is page 3 of 3, 3 in the file. b1 b2", pages[2]);
    }

    /// <summary>
    /// The number of the page the paragraph was laid out for, lxxxviii, is wider than that of the page it starts on, lxxxix. Where the lines would
    /// be broken elsewhere with that one, each keeps its words: the page breaker has placed them.
    /// </summary>
    [Fact]
    public static void TheNumberIsRightWhereItWouldBreakTheLinesElsewhere()
    {
        int[] starts = new int[3];
        for (int more = 0; more < 60; more++)
        {
            var doc = new Document();
            var s = doc.AddSection();
            (s.PageNumberFormat, s.FirstPageNumber) = ("i", 87);
            s.AddParagraph("A").AddFootnote(Lines("n", 121));
            var p = s.AddParagraph(string.Concat(Enumerable.Repeat("wwwww ", 7)) + new string('i', more) + " page ");
            p.AddPageNumber().AddText(" tail\nb1\nb2");
            p.PageBreakBefore = true;
            var pages = Said(doc).ConvertAll(page => page.Replace(" ", ""));
            Equal(3, pages.Count);
            // Where the notes leave the second page room for its first lines, the paragraph starts there.
            int on = pages.FindIndex(page => page.Contains("page"));
            Assert.Contains(on == 1 ? "pagelxxxviiitail" : "pagelxxxixtail", pages[on]);
            Assert.EndsWith("b1b2", pages[2]);
            starts[on]++;
            NothingWarned(doc);
        }
        True(starts[2] >= 30, $"{starts[2]} paragraphs start on the third page");
    }

    /// <summary>
    /// The number of the page the paragraph starts on, A-10, is wider than that of the page it was laid out for, A-9. Where the lines would be broken
    /// elsewhere with it and keep their words, what follows the number in another font makes room for it, and was drawn over by it. The line stays
    /// where its alignment and its tab stops have it.
    /// </summary>
    [Theory]
    [InlineData("left")]
    [InlineData("right")]
    [InlineData("center")]
    [InlineData("justify")]
    [InlineData("link")]
    [InlineData("tab after")]
    [InlineData("tab before")]
    [InlineData("center tab before")]
    [InlineData("tagged")]
    public static void WhatFollowsALongerNumberMakesRoomForIt(string kind)
    {
        int longer = 0;
        for (int more = 0; more < 60; more++)
        {
            var doc = new Document { Tagged = kind == "tagged", Title = "Numbers", Language = "en" };
            var s = doc.AddSection();
            (s.PageNumberFormat, s.FirstPageNumber) = ("A-1", 8);
            s.AddParagraph("A").AddFootnote(Lines("n", kind is "justify" || kind.Contains("tab before") ? 122 : 121));
            var p = s.AddParagraph(kind is "justify" || kind.Contains("tab before") ? "" : string.Concat(Enumerable.Repeat("wwwww ", 7)) + new string('i', more) + " pg:");
            p.PageBreakBefore = true;
            p.Alignment = kind switch { "right" => TextAlignment.Right, "center" => TextAlignment.Center, "justify" => TextAlignment.Justify, _ => TextAlignment.Left };
            if (kind == "tab after") p.TabStops.Add(new TabStop(468, TabAlignment.Right, TabLeader.Dots));
            if (kind == "tab before") p.TabStops.Add(new TabStop(300, TabAlignment.Right, TabLeader.Dots));
            if (kind == "center tab before") p.TabStops.Add(new TabStop(300, TabAlignment.Center, TabLeader.Dots));
            // The spaces of a line with more room than the longer number needs give it that room, and the line still ends at the edge.
            if (kind == "justify")
                p.AddText("first one two three pg:").AddPageNumber(new TextStyle { Bold = true }).AddText(" tail and " + new string('m', 35) + "\n" + string.Concat(Enumerable.Repeat("wwwww ", 7)) + new string('i', more) + " pg:");
            if (kind.Contains("tab before"))
            {
                p.TabStops.Add(new TabStop(400, TabAlignment.Left, TabLeader.Dots));
                p.AddText("in\tpg:").AddPageNumber(new TextStyle { Bold = true }).AddText("tail\tnext\n");
                // This line is the one that would be broken elsewhere.
                p.AddText(string.Concat(Enumerable.Repeat("wwwww ", 7)) + new string('i', more) + " pg:");
            }
            p.AddPageNumber(new TextStyle { Bold = true });
            if (kind == "link") p.AddLink("ZZtail and", "https://example.com/", new TextStyle { Underline = true }).AddText(" QQ1\nb1\nb2");
            else if (kind == "tab after") p.AddText("\tZZtail and QQ1\nb1\nb2");
            else if (kind == "justify") p.AddText("ZZtail and QQ1 " + string.Concat(Enumerable.Repeat("more ", 25)));
            else p.AddText("ZZtail and QQ1\nb1\nb2");
            foreach (var page in PageContent.OfAll(TestOutput.Record(doc.ToArray())))
                foreach (var texts in page.Texts.Where(text => text.Value.Trim().Length > 0).GroupBy(text => Math.Round(text.Y, 1)))
                {
                    var line = texts.OrderBy(text => text.X).ToList();
                    string what = $"{kind}, {more}: {string.Join("|", line.Select(text => $"{text.Shown} {text.X:0.##} to {text.ShownRight:0.##}"))}";
                    for (int i = 1; i < line.Count; i++) True(line[i].X >= line[i - 1].ShownRight - 0.3, what);
                    int number = line.FindIndex(text => text.Font.Contains("Bold"));
                    if (number < 0) continue;
                    if (line[number].Value.Contains("A-10")) longer++;
                    double start = line[0].X, end = line[^1].ShownRight;
                    if (kind == "right") True(Math.Abs(end - 540) < 0.3, what);
                    else if (kind == "center") True(Math.Abs((start + end) / 2 - 306) < 0.3, what);
                    else True(Math.Abs(start - 72) < 0.3, what);
                    if (line[0].Value.StartsWith("wwwww ")) True(line[0].Starts[6] - line[0].Starts[5] > 0.27 * line[0].Size, "a space is narrower than in other text, " + what);
                    if (kind == "justify") True(line[0].Value.StartsWith("first") ? Math.Abs(end - 540) < 0.3 : end is > 539.7 and < 547, what);
                    if (line[0].Value.StartsWith("in"))
                    {
                        Equal(7, line.Count);   // with the dots of both tabs
                        True(Math.Abs((kind == "tab before" ? line[^3].ShownRight : (line[^5].X + line[^3].ShownRight) / 2) - 372) < 0.3, what);
                        True(line[^4].X - line[^5].ShownRight < 0.3 && line[^3].X - line[^4].ShownRight < 0.3 && Math.Abs(line[^1].X - 472) < 0.3, what);
                    }
                    if (kind == "tab after" && line[^1].Value.Contains("ZZtail") && line[^1].Value.Contains("QQ1") && end < 540.3) True(Math.Abs(end - 540) < 0.3, what);
                    // Its gap is the leader's: the number and the text around it are next to one another.
                    if (kind is "right" or "center" or "left" or "link" or "tagged" && number + 1 < line.Count) True(line[number + 1].X - line[number].ShownRight < 0.3, what);
                }
        }
        True(longer >= 20, $"{longer} longer numbers were found");
    }

    /// <summary>A number that is wider than its line is cut. The one of the page the paragraph starts on, xc, is not: it is there once, and nothing is left of lxxxix.</summary>
    [Fact]
    public static void NothingIsLeftOfALongerNumberThatWasCut()
    {
        var doc = new Document();
        var s = doc.AddSection();
        (s.PageNumberFormat, s.FirstPageNumber) = ("i", 88);
        s.AddParagraph("A").AddFootnote(Lines("n", 122));
        var p = s.AddParagraph("in\n");
        (p.RightIndent, p.PageBreakBefore) = (443, true);
        p.AddPageNumber(new TextStyle { Bold = true }).AddText("e\nend");
        var texts = PageContent.OfAll(TestOutput.Record(doc.ToArray()))[2].Texts;
        Equal("in|xc|e|end", string.Join("|", texts.OrderBy(text => text.Y).Select(text => text.Value.Trim())));
        // What stood behind the rest starts its line now.
        True(texts.TrueForAll(text => Math.Abs(text.X - 72) < 0.1), string.Join("|", texts.Select(text => $"{text.Value} {text.X:0.##}")));
    }

    /// <summary>
    /// The last line of a justified paragraph is not justified, and with a shorter number its spaces do not become wider: it only ends sooner. Nor do
    /// those of a line that is aligned to the left.
    /// </summary>
    [Theory]
    [InlineData(TextAlignment.Justify)]
    [InlineData(TextAlignment.Left)]
    public static void TheSpacesOfALineThatIsNotJustifiedStayAsTheyAre(TextAlignment alignment)
    {
        int found = 0;
        for (int more = 0; more < 60; more++)
        {
            var doc = new Document();
            var s = doc.AddSection();
            // Laid out for lxxxviii and shown on lxxxix; the other line is the one that would be broken elsewhere.
            (s.PageNumberFormat, s.FirstPageNumber) = ("i", 87);
            s.AddParagraph("A").AddFootnote(Lines("n", 122));
            var p = s.AddParagraph("one two three pg:");
            (p.Alignment, p.PageBreakBefore) = (alignment, true);
            p.AddPageNumber(new TextStyle { Bold = true }).AddText(" tail\n" + string.Concat(Enumerable.Repeat("wwwww ", 7)) + new string('i', more) + " pg:");
            p.AddPageNumber(new TextStyle { Bold = true }).AddText("ZZtail and QQ1");
            foreach (var page in PageContent.OfAll(doc.ToArray()))
                if (page.Texts.Find(text => text.Value.StartsWith("one two")) is { } line && page.Texts.Exists(text => text.Value.Contains("lxxxix")))
                {
                    found++;
                    double space = line.Starts[4] - line.Starts[3];
                    True(Math.Abs(space - 0.278 * line.Size) < 0.05, $"{more}: a space is {space:0.##} wide in text of {line.Size:0.##}");
                }
        }
        True(found >= 20, $"{found} paragraphs were found");
    }

    /// <summary>
    /// Text that is larger than the rest is at the end of the first line, and with the longer number it would be on the second, which is not as high: the words stay on their lines.
    /// </summary>
    [Fact]
    public static void LargeTextStaysOnTheLineThatHasRoomForIt()
    {
        for (int more = 0; more < 60; more++)
        {
            var doc = new Document();
            var s = doc.AddSection();
            (s.PageNumberFormat, s.FirstPageNumber) = ("A-1", 8);
            s.AddParagraph("A").AddFootnote(Lines("n", 121));
            var p = s.AddParagraph(string.Concat(Enumerable.Repeat("wwwww ", 7)) + new string('i', more) + " pg:");
            p.PageBreakBefore = true;
            p.AddPageNumber().AddText(" ").AddText("BIG", new TextStyle { FontSize = 30 }).AddText(" small words that go on in the second line");
            foreach (var page in PageContent.OfAll(doc.ToArray()))
                if (page.Texts.Find(text => text.Value.Contains("BIG")) is { } big)
                    True(page.Texts.TrueForAll(text => text.Y > big.Y - 0.1 || text.Y < big.Y - 25), $"{more}: the large text is on the line above it");
        }
    }

    private static void NothingWarned(Document doc) => Equal("", string.Join("; ", doc.Warnings.Select(warning => warning.Message)));

    /// <summary>Every number of 300 random documents, in the text, in text frames, in cells and in header rows, is that of the page it is drawn on.</summary>
    [Fact]
    public static void EveryNumberOfRandomDocumentsIsThatOfItsPage()
    {
        var wrong = new List<string>();
        int numbers = 0;
        // The first three had a wrong number each: a paragraph that starts a page, and went on to the next one behind notes that waited for that page.
        foreach (int seed in (int[])[138, 220, 591, .. Enumerable.Range(0, LongRun.Cases(300))])
        {
            var pages = PageContent.OfAll(NumberedDocuments.Create(new Random(seed)).ToArray());
            for (int i = 0; i < pages.Count; i++)
            {
                // Line by line: a number in a narrow frame can stand beside the text of the page.
                foreach (var line in pages[i].Texts.GroupBy(text => Math.Round(text.Y, 1)))
                {
                    string said = string.Concat(line.OrderBy(text => text.X).Select(text => text.Value));
                    numbers += System.Text.RegularExpressions.Regex.Matches(said, @"N\d+:\d+;").Count;
                    wrong.AddRange(NumberedDocuments.Wrong(said, i + 1).Select(one => $"seed {seed}: {one}"));
                }
            }
        }
        True(numbers > LongRun.Cases(300) * 3, $"{numbers} numbers were read");
        Equal("", string.Join("; ", wrong.Take(20)));
    }
}

using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Headers and footers of the first page of a section, of its pages with an even number and of its last page
/// (<see cref="Section.FirstPageHeader"/> and the five beside it), NUXPDF-236.
/// </summary>
public static class OwnHeadersAndFootersTests
{
    /// <summary>Pages of 200 by 200 points with room for ten lines of 10 points between the margins of 50.</summary>
    private static Document NewDocument(bool tagged = false)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 8, Tagged = tagged, PageSetup = new PageSetup { Size = new PageSize(200, 200), Margins = new Margins(50), HeaderDistance = 10, FooterDistance = 10 } };
        doc.Styles.Normal.SpaceAfter = 0;
        return doc;
    }

    private static void Lines(BlockContainer to, int count, string text = "line ")
    {
        for (int i = 1; i <= count; i++) { var p = to.AddParagraph(text + i); p.LineHeight = 10; }
    }

    /// <summary>A block of an exact height in a header or a footer, or in the text.</summary>
    private static void Block(BlockContainer to, double height, string text)
    {
        var table = to.AddTable();
        (table.CellPadding, table.SpaceBefore, table.SpaceAfter) = (0, 0, 0);
        table.AddRow(text).Height = height;
    }

    private static List<PageContent> Render(Document doc, bool warns = false)
    {
        var pages = PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()));
        if (!warns) Assert.Empty(doc.Warnings);
        return pages;
    }

    private static string TextOf(PageContent page) => string.Join(" ", page.Texts.Select(text => text.Value.Trim()).Where(text => text.Length > 0));

    private static BlockContainer Part(Section s, char name) => name switch
    {
        'h' => s.Header, 'f' => s.Footer, 'F' => s.FirstPageHeader, 'g' => s.FirstPageFooter, 'E' => s.EvenPageHeader, 'e' => s.EvenPageFooter, 'L' => s.LastPageHeader, _ => s.LastPageFooter,
    };

    // The parts that are filled, each with its letter as text: h f for all pages, F g for the first, E e for even ones, L l for the last.
    // Then each page: its header, a dash where it has none, and its footer.
    [Theory]
    [InlineData("hfFgEeLl", 4, 1, "F1g E2e h3f L4l")]
    [InlineData("hfFgEeLl", 3, 1, "F1g E2e L3l")]
    [InlineData("hfFgEeLl", 1, 1, "F1l")]
    [InlineData("hfFgEeLl", 2, 2, "F2g L3l")]
    [InlineData("hfFgEe", 1, 2, "F2g")]
    [InlineData("hfEe", 3, 2, "E2e h3f E4e")]
    [InlineData("hfF", 3, 1, "F1f h2f h3f")]
    [InlineData("hfl", 3, 1, "h1f h2f h3l")]
    [InlineData("hfLg", 1, 1, "L1g")]
    [InlineData("hfe", 3, 1, "h1f h2e h3f")]
    [InlineData("F", 2, 1, "F1- -2-")]
    [InlineData("l", 2, 1, "-1- -2l")]
    [InlineData("E", 3, 1, "-1- E2- -3-")]
    public static void EachPageHasItsHeaderAndItsFooter(string filled, int count, int first, string expected)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.FirstPageNumber = first;
        foreach (char part in filled) Part(s, part).AddParagraph(part.ToString());
        Lines(s, count * 10);
        // Nothing passes on to the next section.
        doc.AddSection().AddParagraph("alone");
        var pages = Render(doc);
        Equal(expected + " alone", string.Join(" ", pages.Take(count).Select((page, i) => (page.Texts.Find(t => t.Y < 45)?.Value ?? "-") + (first + i) + (page.Texts.Find(t => t.Y > 155)?.Value ?? "-")).Append(TextOf(pages[^1]))));
    }

    [Fact]
    public static void AnEmptyParagraphIsNoHeaderAndNoFooter()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.Header.AddParagraph("header");
        s.Footer.AddParagraph("footer");
        s.FirstPageHeader.AddParagraph();
        s.FirstPageFooter.AddParagraph();
        Lines(s, 11, "l");
        Equal("l1 l2 l3 l4 l5 l6 l7 l8 l9 l10 | header l11 footer".Replace("header l11 footer", "header footer l11"), string.Join(" | ", Render(doc).Select(TextOf)));
    }

    // The room of a page is 100. The footer of the last page is this high: it starts above its place 10 above the end of the paper, and the text ends 4 above it.
    [Theory]
    [InlineData(5, 36, "5L", "it has room in the margin")]
    [InlineData(5, 80, "5L", "it has room beneath the text")]
    [InlineData(6, 76, "6L", "the text ends right above it")]
    [InlineData(6, 87, "5 1L", "the last line goes on")]
    [InlineData(10, 80, "9 1L", "so it does from a full page")]
    [InlineData(16, 80, "10 6 0L", "only that page changes")]
    [InlineData(15, 80, "10 5L", "and no page where it has room")]
    [InlineData(1, 126.5, "1 0L", "it has no room beneath one line, and nothing can move")]
    [InlineData(0, 80, "0L", "a section without text")]
    public static void TheFooterOfTheLastPageIsBeneathTheText(int lines, double height, string pages, string what)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.Footer.AddParagraph("footer");
        Block(s.LastPageFooter, height, "TERMS");
        for (int i = 1; i <= lines; i++) { var p = s.AddParagraph("l" + i); p.LineHeight = 10; }
        var made = Render(doc);
        string found = string.Join(" ", made.Select(page => page.Texts.Count(text => Regex.IsMatch(text.Value, "^l[0-9]")) + (page.Texts.Exists(text => text.Value == "TERMS") ? "L" : "")));
        if (lines == 16) pages = "10 5 1L"; // six lines have no room above it
        Equal(pages, found, what);
        Equal(lines, made.Sum(page => page.Texts.Count(text => text.Value.StartsWith('l'))), "lines");
        double top = 190 - height;
        foreach (var text in made[^1].Texts.Where(text => text.Value.StartsWith('l'))) True(text.Y <= top, $"{text.Value} is above the footer");
    }

    /// <summary>A row that has room on no page runs over the bottom of its page. A last header that takes no room adds no page to that.</summary>
    [Fact]
    public static void TextThatRunsOverTheBottomAnywayKeepsItsPage()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.LastPageHeader.AddParagraph("LAST");
        Block(s, 120, "tall");
        Equal("LAST tall", string.Join(" | ", Render(doc, warns: true).Select(TextOf)));
        Block(s.LastPageFooter, 80, "TERMS");
        Equal("tall | LAST TERMS", string.Join(" | ", Render(doc, warns: true).Select(TextOf)));
    }

    [Fact]
    public static void WhatIsKeptTogetherGoesOnTogether()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        Block(s.LastPageFooter, 80, "TERMS");
        Lines(s, 6, "l");
        s.AddHeading("Heading", 1).SpaceBefore = 0;
        Lines(s, 1, "end ");
        var pages = Render(doc);
        Assert.DoesNotContain("Heading", TextOf(pages[0]));
        Assert.Contains("Heading", TextOf(pages[1]));
        Assert.Contains("end 1", TextOf(pages[1]));

        // A paragraph takes two of its lines with it.
        doc = NewDocument();
        s = doc.AddSection();
        Block(s.LastPageFooter, 80, "TERMS");
        s.AddParagraph(string.Join('\n', Enumerable.Range(1, 7).Select(i => "l" + i))).LineHeight = 10;
        Equal("l1 l2 l3 l4 l5 | TERMS l6 l7", string.Join(" | ", Render(doc).Select(TextOf)));
    }

    [Fact]
    public static void AHeaderOfTheLastPageMovesTheTextOfThatPageOnly()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        Block(s.LastPageHeader, 60, "SUMMARY");
        Lines(s, 13, "l");
        var pages = Render(doc);
        Equal(2, pages.Count);
        double without = pages[0].Texts[0].Y;
        Near(without + 24, pages[1].Texts.First(text => text.Value == "l11").Y, "the text starts 4 beneath the header, which ends at 70:");
        doc = NewDocument();
        s = doc.AddSection();
        s.Header.AddParagraph("header");
        Block(s.Header, 60, "TALL");
        s.LastPageHeader.AddParagraph("low");
        Lines(s, 9, "l");
        pages = Render(doc);
        Equal(2, pages.Count);
        Near(without, pages[1].Texts.First(text => text.Value.StartsWith('l') && text.Value != "low").Y, "beneath a low one the text starts at the margin:");
    }

    // ---- pages with unlike room -------------------------------------------------------------------------------

    public static TheoryData<string, string> TallThings => new()
    {
        { "a row", "| tall" }, { "a row after text", "above | tall" }, { "a row beneath a header row", "| head tall" }, { "a row after rows", "above | tall" }, { "a line", "| X" },
        { "a heading kept with a row", "| Heading tall" }, { "a row with a note", "| tall 1 1 Note" }, { "joined rows", "| tall beside under" }, { "a row that may be divided, of a least height", "| tall" },
        { "a row in a chain", "| kept tall" }, { "a row that may be divided, of a least height, after text", "above | tall" },
        { "a row with a note beneath a header row", "| head tall 1 1 Note" },
    };

    /// <summary>The first page has room for 40 points beneath its letterhead, and what is 75 high goes on to the second. It ran over the bottom, without a warning.</summary>
    [Theory, MemberData(nameof(TallThings))]
    public static void WhatHasRoomOnlyOnARoomierPageGoesOnToIt(string what, string expected)
    {
        foreach (bool tagged in new[] { false, true })
        {
            var doc = NewDocument(tagged);
            var s = doc.AddSection();
            Block(s.FirstPageHeader, 96, "LETTERHEAD");
            if (what.EndsWith("after text")) Lines(s, 1, "above");
            if (what == "a line") s.AddParagraph("X").TextStyle = new TextStyle { FontSize = 70 };
            else
            {
                if (what == "a heading kept with a row") s.AddHeading("Heading", 3).SpaceBefore = 0;
                var t = s.AddTable();
                (t.CellPadding, t.SpaceBefore) = (0, 0);
                if (what.EndsWith("beneath a header row")) t.AddHeaderRow("head");
                if (what == "a row after rows") t.AddRow("above");
                if (what == "a row in a chain") t.AddRow("kept").KeepWithNext = true;
                var row = t.AddRow();
                var cell = row.AddCell();
                var p = cell.AddParagraph("tall");
                if (what.Contains("a note")) p.AddFootnote("Note");
                if (what.Contains("least height")) row.MinHeight = 75;
                else if (what == "joined rows")
                {
                    row.Height = 50;
                    cell.RowSpan = 2;
                    row.AddCell("beside");
                    t.AddRow("under").Height = 25;
                }
                else row.Height = what.Contains("note beneath") ? 60 : 75;
            }
            var pages = Render(doc);
            Equal(2, pages.Count, what);
            Equal(expected, string.Join(" | ", pages.Select(TextOf)).Replace("LETTERHEAD", "").Replace("above1", "above").Replace("  ", " ").Trim(), what);
        }
    }

    [Fact]
    public static void FromALowEvenPageItGoesOnToTheNextOdd()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        Block(s.EvenPageFooter, 96, "LOW");
        Lines(s, 9, "l");
        Block(s, 80, "tall");
        Lines(s, 1, "after");
        var pages = Render(doc);
        Equal(3, pages.Count);
        Equal("LOW", TextOf(pages[1]));
        Assert.Contains("tall", TextOf(pages[2]));
        Assert.Contains("after1", TextOf(pages[2]));
    }

    /// <summary>The first page and the second are too low for the row, and the third is not.</summary>
    [Theory]
    [InlineData(0, "FIRST | EVEN | odd row after1")]
    [InlineData(2, "FIRST l1 l2 | EVEN | odd row after1")]
    public static void ItGoesOnPastALowPage(int above, string expected)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.Header.AddParagraph("odd");
        Block(s.FirstPageHeader, 60, "FIRST");
        Block(s.EvenPageHeader, 60, "EVEN");
        Lines(s, above, "l");
        Block(s, 90, "row");
        Lines(s, 1, "after");
        Equal(expected, string.Join(" | ", Render(doc).Select(TextOf)));
    }

    /// <summary>To look at the pages ahead changes no number of the page the text is on.</summary>
    [Fact]
    public static void NumbersInTheTextBeneathATableAreThoseOfThePage()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.EvenPageHeader.AddParagraph("even");
        for (int i = 0; i < 8; i++)
        {
            Block(s, 20, "table");
            s.AddParagraph("on ").AddPageNumber().AddText(" ").AddDocumentPageNumber();
        }
        var pages = Render(doc).ConvertAll(TextOf);
        True(pages.Count > 2, $"{pages.Count} pages");
        for (int i = 0; i < pages.Count; i++) foreach (Match number in Regex.Matches(pages[i], @"on (\d) +(\d)")) Equal($"{i + 1} {i + 1}", number.Groups[1].Value + " " + number.Groups[2].Value);
        Equal(8, pages.Sum(page => Regex.Count(page, @"on \d +\d")));
    }

    /// <summary>Lines that are kept together have room on the first page, but not with their note.</summary>
    [Fact]
    public static void WhatIsKeptTogetherGoesOnWithItsNote()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        Block(s.FirstPageHeader, 76, "LETTERHEAD");
        Lines(s, 5, "l");
        foreach (var line in s.Blocks.Take(4).Cast<Paragraph>()) line.KeepWithNext = true;
        ((Paragraph)s.Blocks[4]).AddFootnote("Note");
        var pages = Render(doc);
        Equal(2, pages.Count);
        Equal("LETTERHEAD", TextOf(pages[0]));
        Assert.Matches("^l1 l2 l3 l4 l5.*Note$", TextOf(pages[1]));
    }

    /// <summary>What no page has room for is placed where it is, as in a section whose pages are alike, with the same warnings.</summary>
    [Fact]
    public static void WhatHasRoomOnNoPageIsPlacedAsBefore()
    {
        List<PageContent> Made(bool own, out string warnings)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            Block(own ? s.FirstPageHeader : s.Header, 96, "HEADER");
            if (own) Block(s.Header, 96, "HEADER");
            var t = s.AddTable();
            t.AddRow(string.Join('\n', Enumerable.Range(1, 30))).Height = 300;
            t.AddRow("after");
            var pages = Render(doc, warns: true);
            warnings = string.Join('\n', doc.Warnings);
            return pages;
        }
        var own = Made(true, out string warned);
        var alike = Made(false, out string expected);
        Equal(expected, warned);
        True(warned.Length > 0, "there is a warning");
        Equal(string.Join(" | ", alike.Select(TextOf)), string.Join(" | ", own.Select(TextOf)));
    }

    [Fact]
    public static void APictureInATableHasRoomOnTheLowestPage()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        Block(s.EvenPageHeader, 90, "LOW");
        var t = s.AddTable();
        t.CellPadding = 0;
        for (int i = 0; i < 4; i++) t.AddRow().AddCell().AddImage(PdfImage.FromFile(Asset("logo.png")), 100);
        foreach (var page in Render(doc, warns: true)) foreach (var picture in page.Pictures) True(picture.Area.Bottom <= 150.01, $"a picture ends at {picture.Area.Bottom}");
    }

    /// <summary>Its note goes on to the page after it, and the row does not stay on the low page for that.</summary>
    [Fact]
    public static void ARowWhoseNoteHasNoRoomBesideItGoesOnToo()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        Block(s.FirstPageHeader, 96, "LETTERHEAD");
        var t = s.AddTable();
        (t.CellPadding, t.SpaceBefore) = (0, 0);
        t.AddHeaderRow("head");
        var row = t.AddRow();
        row.Height = 85;
        row.AddCell().AddParagraph("tall").AddFootnote("Note");
        var pages = Render(doc, warns: true);
        Equal("FootnoteOnLaterPage", string.Join(", ", doc.Warnings.Select(warning => warning.Kind)));
        Equal(3, pages.Count);
        Assert.Contains("head tall", TextOf(pages[1]));
        Assert.Contains("Note", TextOf(pages[2]));
    }

    /// <summary>Low pages have room for less than the row, or for less than a line of it with the space around that. Each piece of it is on a page that has room for it.</summary>
    [Theory]
    [InlineData(56, 75)]
    [InlineData(121, 0)]
    [InlineData(121, 75)]
    public static void APieceOfARowIsNotOnAPageThatIsTooLowForIt(double low, double least)
    {
        for (int above = 0; above < 10; above++)
            for (int lines = 1; lines < 40; lines += lines < 6 ? 1 : 5)
                foreach (bool titled in new[] { false, true })
                {
                    if (least > 0 && lines > 5) continue;
                    var doc = NewDocument();
                    var s = doc.AddSection();
                    Block(s.EvenPageFooter, low, "LOW");
                    Lines(s, above, "above");
                    var t = s.AddTable();
                    t.SpaceBefore = 0;
                    if (titled) t.AddHeaderRow("head");
                    t.AddRow(string.Join('\n', Enumerable.Range(1, lines).Select(i => "l" + i)), string.Join('\n', Enumerable.Range(1, lines / 2))).MinHeight = least;
                    t.AddRow("after");
                    IReadOnlyList<Document.PageRecord> pages = [];
                    doc.PassStarts = list => pages = list;
                    Render(doc);
                    foreach (var page in pages)
                        foreach (var (f, _, y, _) in page.Items)
                            True(f is GapFragment || y + f.Height - f.TrailingSpace <= page.Floor + 0.01, $"{lines} lines beneath {above}{(titled ? " and a header row" : "")}: {f.GetType().Name} of {f.Height} at {y} on page {page.PageNumber}, whose room ends at {page.Floor}");
                }
    }

    /// <summary>Lines of a long note fill the foot of the pages after it. What would send them on starts the page after that, or the one after a low page.</summary>
    [Fact]
    public static void BesideALongNoteItGoesOnToAPageWithRoomToo()
    {
        for (int length = 5; length < 45; length++)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            Block(s.EvenPageFooter, 96, "LOW");
            Lines(s, 2, "l");
            s.AddParagraph("mark").AddFootnote(string.Join('\n', Enumerable.Range(1, length).Select(i => "n" + i)));
            var t = s.AddTable();
            (t.CellPadding, t.SpaceBefore) = (0, 0);
            if (length % 2 == 0) t.AddHeaderRow("head");
            t.AddRow("tall").Height = 75;
            Lines(s, 1, "after");
            var pages = Render(doc);
            Equal(length, pages.Sum(page => page.Texts.Count(text => text.Value.Trim().StartsWith('n'))), "lines of the note");
            int on = pages.FindIndex(page => page.Texts.Exists(text => text.Value == "tall"));
            True(on % 2 == 0, $"a note of {length} lines: it is on page {on + 1}, which has no room for it");
        }
    }

    /// <summary>
    /// Lines of a long note that fill the last page have less room above a taller footer of that page: the last of them
    /// go on to a page more, and none runs over the footer.
    /// </summary>
    [Fact]
    public static void LinesOfALongNoteThatHaveNoRoomAboveTheFooterOfTheLastPageGoOnToAPageMore()
    {
        foreach (double footer in new[] { 40.0, 70 })
            for (int length = 3; length < 50; length++)
            {
                var doc = NewDocument();
                var s = doc.AddSection();
                Block(s.LastPageFooter, footer, "TERMS");
                s.AddParagraph("mark").AddFootnote(string.Join('\n', Enumerable.Range(1, length).Select(i => "n" + i)));
                var pages = Render(doc);
                string what = $"a note of {length} lines and a footer of {footer} points on the last page";
                Equal(length, pages.Sum(page => page.Texts.Count(text => text.Value.Trim().StartsWith('n'))), "lines of " + what);
                Equal(pages.Count - 1, pages.FindIndex(page => page.Texts.Exists(text => text.Value == "TERMS")), "the page of the footer, " + what);
                double terms = pages[^1].Texts.Single(text => text.Value == "TERMS").Y;
                var over = pages[^1].Texts.Where(text => text.Value.Trim().StartsWith('n') && text.Y > terms - 1).Select(text => text.Value.Trim()).ToList();
                True(over.Count == 0, $"{what}: {string.Join(" ", over)} on page {pages.Count} is on the footer or beneath it");
                // The page is not there for the footer alone.
                True(pages[^1].Texts.Count > 1, $"{what}: page {pages.Count} holds the footer alone");
            }
    }

    /// <summary>
    /// A page that is not the last one any more, as lines of its note go on to one more, keeps the lines that the last page has no room for. Each page was
    /// cut to what the last has room for, and a note of 120 lines had 7 pages in place of 3.
    /// </summary>
    [Fact]
    public static void APageThatIsNoLongerTheLastKeepsItsLines()
    {
        for (int length = 100; length < 140; length++)
        {
            var doc = new Document();
            var s = doc.AddSection();
            s.LastPageFooter.AddParagraph(string.Join('\n', Enumerable.Repeat("last", 44)));
            s.AddParagraph("text").AddFootnote(string.Join('\n', Enumerable.Repeat("note", length)));
            var pages = Render(doc).ConvertAll(page => page.Texts.Count(text => text.Value.Contains("note")));
            Equal(length, pages.Sum());
            // The first two pages have room for 122 lines, and the last one for 10.
            string counts = string.Join(", ", pages);
            True(pages.Count <= (length <= 61 + 10 ? 2 : length <= 122 + 10 ? 3 : 4), $"{length} lines: {counts}");
            True(pages[^1] is > 0 and <= 10, $"{length} lines: {counts}");
        }
    }

    /// <summary>The lines that go on to one more page are in their order there, behind those that stay.</summary>
    [Fact]
    public static void LinesThatGoOnToAPageMoreKeepTheirOrder()
    {
        var doc = new Document();
        var s = doc.AddSection();
        s.LastPageFooter.AddParagraph(string.Join('\n', Enumerable.Repeat("last", 44)));
        s.AddParagraph("text").AddFootnote(string.Join('\n', Enumerable.Range(1, 120).Select(i => $"note{i}.")));
        var pages = Render(doc).ConvertAll(page => page.Texts.Where(text => text.Value.Contains("note")).OrderBy(text => text.Y).Select(text => text.Value.Trim()).ToList());
        Equal(3, pages.Count);
        Equal(10, pages[^1].Count);
        Equal(string.Join(" ", Enumerable.Range(1, 120).Select(i => $"note{i}.")), string.Join(" ", pages.SelectMany(page => page)));
    }

    /// <summary>
    /// The page that lines go on to has another header than the one they come from, and less room with it: only what has room there goes on. It
    /// was measured on the page they come from, and the lines went on once more, to a page that was not needed.
    /// </summary>
    [Theory]
    [InlineData(173, 60, "61, 60, 4, 48")]
    [InlineData(106, 100, "61, 1, 44")]     // the next page has room for all, and one stays: the page would be empty
    public static void LinesThatGoOnToAPageMoreHaveRoomBeneathItsHeader(int length, double evenHeader, string expected)
    {
        var doc = new Document();
        var s = doc.AddSection();
        Block(s.EvenPageHeader, evenHeader, "even");
        Block(s.LastPageFooter, 150, "last");
        s.AddParagraph("text").AddFootnote(string.Join('\n', Enumerable.Repeat("note", length)));
        Equal(expected, string.Join(", ", Render(doc).Select(page => page.Texts.Count(text => text.Value.Contains("note")))));
    }

    /// <summary>
    /// The page that lines go on to has less room before it is known to be the last one than as the last one: no more go on than it has room for then, as
    /// the others would go on once more.
    /// </summary>
    [Fact]
    public static void NoMoreLinesGoOnThanHaveRoomOnThePageBeforeItIsTheLast()
    {
        for (int length = 22; length < 30; length++)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            Block(s.EvenPageFooter, 90, "even");
            Block(s.LastPageFooter, 70, "TERMS");
            s.AddParagraph("mark").AddFootnote(string.Join('\n', Enumerable.Repeat("note", length)));
            var pages = Render(doc).ConvertAll(page => page.Texts.Count(text => text.Value.Trim() == "note"));
            Equal(length, pages.Sum());
            True(pages.Count <= 4, $"{length} lines: {string.Join(", ", pages)}");
        }
    }

    /// <summary>
    /// The header and the footer of the page that lines would go on to are too tall for a page, and those of the page they come from are not: no line goes
    /// on to stand beneath that footer.
    /// </summary>
    [Fact]
    public static void NoLineGoesOnToAPageWhoseHeaderAndFooterAreTooTall()
    {
        // The third page has more lines than have room above the footer, and room for all of them without it.
        for (int length = 22; length < 30; length++)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            Block(s.EvenPageHeader, 80, "even");
            Block(s.LastPageFooter, 90, "TERMS");
            s.AddParagraph("mark").AddFootnote(string.Join('\n', Enumerable.Repeat("note", length)));
            var pages = Render(doc, warns: true);
            Equal(length, pages.Sum(page => page.Texts.Count(text => text.Value.Trim() == "note")));
            Equal(4, pages.Count);
            Equal(0, pages[^1].Texts.Count(text => text.Value.Trim() == "note"), $"lines of a note of {length} on the last page:");
            Equal(LayoutWarningKind.HeaderOrFooterTooTall, doc.Warnings[^1].Kind);
        }
    }

    /// <summary>
    /// Above the footer of the last page not one line of the note has room: the footer has a page of its own, as beneath text. A line that went on to one more
    /// page had no room there either, and so on without end.
    /// </summary>
    [Fact]
    public static async Task WhereNoLineOfTheNoteHasRoomOnALastPageTheFooterHasAPageOfItsOwn()
    {
        int alone = 0;
        for (int footer = 60; footer <= 110; footer += 5)
        {
            var doc = NewDocument();
            doc.FontSize = 40;
            var s = doc.AddSection();
            Block(s.LastPageFooter, footer, "T");
            s.AddParagraph("mark").AddFootnote(string.Join('\n', Enumerable.Repeat("note", 30)));
            var rendering = Task.Run(() => Render(doc, warns: true), TestContext.Current.CancellationToken);
            True(await Task.WhenAny(rendering, Task.Delay(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken)) == rendering, $"a footer of {footer} points: the layout does not end");
            var pages = await rendering;
            Equal(30, pages.Sum(page => page.Texts.Count(text => text.Value.Trim() == "note")));
            var last = pages[^1].Texts.FindAll(text => text.Value.Trim().Length > 0);
            Equal(1, pages.Sum(page => page.Texts.Count(text => text.Value.Trim() == "T")));
            double top = last.Single(text => text.Value.Trim() == "T").Y;
            True(last.TrueForAll(text => text.Value.Trim() != "note" || text.Y < top - 25), $"a footer of {footer} points is on a note");
            if (last.Count == 1) alone++;
        }
        True(alone > 0, "no footer was alone on its page");
    }

    /// <summary>Margins that leave no room at all: a page more has none either, also without a line of a note on it, and the layout ends.</summary>
    [Fact]
    public static async Task WhereTheMarginsLeaveNoRoomTheLayoutOfALongNoteEnds()
    {
        var doc = NewDocument();
        doc.PageSetup.Margins = new Margins(101, 20, 101, 20);
        var s = doc.AddSection();
        s.LastPageFooter.AddParagraph("T");
        s.AddParagraph("mark").AddFootnote("note\nnote\nnote");
        var rendering = Task.Run(() => Render(doc, warns: true), TestContext.Current.CancellationToken);
        True(await Task.WhenAny(rendering, Task.Delay(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken)) == rendering, "the layout does not end");
        Equal(3, (await rendering).Sum(page => page.Texts.Count(text => text.Value.Trim() == "note")));
    }

    /// <summary>A footer of the last page that is too tall for any page is on the notes with one page more too: there is none, and the warning says it.</summary>
    [Fact]
    public static void AFooterThatIsTooTallForAnyPageGivesTheNotesNoPageMore()
    {
        int Pages(double footer)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            Block(s.LastPageFooter, footer, "T");
            s.AddParagraph("mark").AddFootnote(string.Join('\n', Enumerable.Repeat("note", 30)));
            int pages = Render(doc, warns: true).Count;
            Equal(footer > 100 ? 1 : 0, doc.Warnings.Count(warning => warning.Kind == LayoutWarningKind.HeaderOrFooterTooTall));
            return pages;
        }
        Equal(Pages(10), Pages(170));
    }

    /// <summary>The page is laid out once more as it was at first: a picture that fills it is not made smaller.</summary>
    [Fact]
    public static void WhereNothingCanMoveThePageStaysAsItWas()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        Block(s.FirstPageHeader, 86, "LETTERHEAD");
        Block(s.LastPageFooter, 80, "TERMS");
        s.AddImage(PdfImage.FromFile(Asset("logo.png")), 100);
        var pages = Render(doc);
        Equal(2, pages.Count);
        Near(50, pages[0].Pictures.Single().Area.Height);
    }

    // ---- blocks that stay together, boxes, page breaks that look for room ----------------------------------------

    /// <summary>Blocks that stay together do so where the next page or the one after it has room for them, and the last page is as high as it was for them.</summary>
    /// <param name="parts">The headers and footers, each with how much it leaves of the 100 points.</param>
    /// <param name="text">Lines of text; G and lines that stay together, B the same in a box, R a page break that looks for room for so many lines.</param>
    [Theory]
    [InlineData("F50", "G7", "50: | 100:ggggggg")]
    [InlineData("F50 E60", "x2 G9", "50:xx | 60: | 100:ggggggggg")]
    [InlineData("F50 E60", "x2 B9", "50:xx | 60: | 100:ggggggggg")]
    [InlineData("F50 E60", "x2 G6", "50:xx | 60:gggggg")]
    [InlineData("E50", "x6 G5 G9", "100:xxxxxx | 50:ggggg | 100:ggggggggg")]
    [InlineData("h50 F90", "x1 G7", "90:xggggggg")]                              // only here
    [InlineData("h50 F90", "x3 G7", "90:xxxgggggg | 50:g", true)]                // no page to come has room
    [InlineData("l40", "G9", "100:ggggggggg | 40:")]                             // the terms go on alone
    [InlineData("l40", "B9", "100:ggggggggg | 40:")]
    [InlineData("l40", "x4 G4", "100:xxxx | 40:gggg")]                           // the group goes on to the terms
    [InlineData("F50 E60", "R9 x2 R4 x1", "50:xx | 60:x")]                       // it is a wish: at the top of a page it starts no other
    [InlineData("F50 E60", "x2 R9 x1", "50:xx | 60:x")]
    [InlineData("l40", "x5 R4 x2", "100:xxxxx | 40:xx")]
    public static void BlocksStayTogetherOnAPageWithRoom(string parts, string text, string expected, bool divided = false)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        foreach (string part in parts.Split(' ')) Block(Part(s, part[0]), 136 - int.Parse(part[1..]), "");
        foreach (string one in text.Split(' '))
        {
            int count = one[1] - '0';
            if (one[0] == 'R') { s.AddPageBreak(unlessRoomFor: 10 * count); continue; }
            BlockContainer to = one[0] == 'x' ? s : s.AddKeepTogether();
            if (one[0] == 'B')
            {
                var side = to.AddSideBySide();
                (side.SpaceBefore, side.SpaceAfter) = (0, 0);
                to = side.AddBox();
            }
            for (; count > 0; count--) to.AddParagraph(one[0] == 'x' ? "x" : "g").LineHeight = 10;
        }
        IReadOnlyList<Document.PageRecord> pages = [];
        doc.PassStarts = list => pages = list;
        doc.Render();
        Equal(expected, string.Join(" | ", pages.Select(page => $"{page.Free.Bottom - page.Free.Top:0}:" + string.Concat(page.Items.SelectMany(item => PiecesOf(item.Fragment)).Select(piece => piece.Text)))));
        Equal(divided ? "KeepTogetherDivided" : "", string.Join(" ", doc.Warnings.Select(warning => warning.Kind)));
    }

    /// <summary>A heading goes on with the blocks that stay together beneath it, and their numbers are those of the page they come to.</summary>
    [Fact]
    public static void AHeadingAndItsGroupGoOnToAPageWithRoom()
    {
        var doc = NewDocument();
        (doc.Styles.Heading(1).SpaceBefore, doc.Styles.Heading(1).SpaceAfter, doc.Styles.Heading(1).FontSize) = (0, 0, 8);
        var s = doc.AddSection();
        s.PageNumberFormat = "i";
        Block(s.FirstPageHeader, 86, "FIRST");
        Block(s.EvenPageHeader, 76, "EVEN");
        s.LastPageFooter.AddParagraph("last ").AddPageNumber();
        s.AddHeading("Heading");
        var kept = s.AddKeepTogether();
        Lines(kept, 5, "l");
        kept.AddSideBySide().AddBox().AddParagraph("box on ").AddPageNumber();
        kept.AddParagraph("on ").AddPageNumber().AddText(" of ").AddPageCount();
        Equal("FIRST | EVEN | last iii Heading l1 l2 l3 l4 l5 box on iii on iii of iii", string.Join(" | ", Render(doc).Select(TextOf)));
    }

    /// <summary>The letterhead and the terms are read, so in PDF/UA they are held to what the text is held to.</summary>
    [Fact]
    public static void HeadersOfTheirOwnCanBeSavedAsPdfUA()
    {
        var doc = new Document { Title = "Offer", Language = "en-GB", Font = PdfFontFamily.Arimo, PdfUA = PdfUALevel.UA1, PdfA = PdfALevel.A2u };
        var s = doc.AddSection();
        s.PageNumberFormat = "A-i";
        s.FirstPageHeader.AddImage(PdfImage.FromFile(Asset("logo.png")), 60, altText: "Logo");
        var side = s.FirstPageHeader.AddSideBySide();
        side.AddBox().AddParagraph("Letterhead");
        side.AddBox().AddParagraph().AddLink("example.com", "https://example.com");
        s.EvenPageHeader.AddParagraph("even ").AddPageNumber();
        s.LastPageHeader.AddParagraph("last");
        s.LastPageFooter.AddKeepTogether().AddParagraph("Terms ").AddPageCount();
        s.AddHeading("Offer");
        for (int i = 0; i < 90; i++) s.AddKeepTogether().AddParagraph("text ").AddPageNumber();
        byte[] file = TestOutput.Record(doc.ToArray());
        string read = TagTree.Of(file);
        foreach (string word in new[] { "Figure", "Letterhead", "Terms" }) Assert.Contains(word, read);
        foreach (string word in new[] { "even", "last" }) Assert.DoesNotContain(word, read);
        s.FirstPageHeader.AddImage(PdfImage.FromFile(Asset("logo.png")), 60);
        Assert.ThrowsAny<InvalidOperationException>(() => doc.ToArray());
    }

    // ---- footnotes, sums, frames, numbers, bookmarks ----------------------------------------------------------

    [Fact]
    public static void NotesStandAboveTheFooterOfTheLastPage()
    {
        for (int lines = 3; lines <= 10; lines++)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            Block(s.LastPageFooter, 80, "TERMS");
            Lines(s, lines - 1, "l");
            s.AddParagraph("last").AddFootnote("Note");
            var pages = Render(doc);
            var last = pages[^1];
            var note = pages.SelectMany(page => page.Texts).Single(text => text.Value.Contains("Note"));
            var page = pages.Find(one => one.Texts.Contains(note))!;
            True(page.Texts.Exists(text => text.Value.StartsWith("last")), $"{lines} lines: the note is on the page of its mark");
            if (page == last) True(note.Y < 110 && note.Y > page.Texts.First(text => text.Value.StartsWith("last")).Y, $"{lines} lines: the note at {note.Y} is above the footer and beneath the text");
            Equal(1, pages.Count(one => one.Texts.Exists(text => text.Value == "TERMS")));
        }
    }

    [Fact]
    public static void NotesOfAPageThatEndsSoonerStayAtItsFoot()
    {
        double? foot = null;
        int sooner = 0;
        for (int lines = 2; lines <= 8; lines++)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            Block(s.LastPageFooter, 80, "TERMS");
            s.AddParagraph("first").AddFootnote("Note");
            Lines(s, lines, "l");
            var pages = Render(doc);
            if (pages.Count == 1) continue;
            sooner++;
            double y = pages[0].Texts.Single(text => text.Value.Contains("Note")).Y;
            Near(foot ??= y, y, $"{lines} lines: the place of the note");
            True(y > 140, $"the note is at the foot: {y}");
            Equal(1, pages[1].Texts.Count(text => text.Value.StartsWith('l')), $"{lines} lines: no more goes on than has to:");
        }
        True(sooner > 3, "the last lines go on");
    }

    [Fact]
    public static void SumsAreCarriedToTheLastPage()
    {
        for (int rows = 4; rows <= 24; rows++)
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            Block(s.LastPageFooter, 80, "TERMS");
            Block(s.FirstPageHeader, 70, "LETTERHEAD");
            var t = s.AddTable();
            t.CellPadding = 0;
            t.AddHeaderRow("head");
            t.AddCarriedForwardRow().AddCell().AddParagraph("forward ").AddCarriedValue();
            t.AddBroughtForwardRow().AddCell().AddParagraph("brought ").AddCarriedValue();
            for (int i = 1; i <= rows; i++) t.AddRow("r" + i).CarriedValues.Add(i.ToString());
            var pages = Render(doc);
            for (int i = 0; i < pages.Count; i++)
            {
                string text = TextOf(pages[i]);
                var shown = Regex.Matches(text, @"\br(\d+)").Select(m => m.Groups[1].Value).ToList();
                bool more = pages.Skip(i + 1).Any(page => Regex.IsMatch(TextOf(page), @"\br\d"));
                if (shown.Count == 0) continue;
                Equal(more ? shown[^1] : "", Regex.Match(text, @"forward (\d+)").Groups[1].Value, $"{rows} rows, carried forward on page {i + 1}");
                Equal(i > 0 ? (int.Parse(shown[0]) - 1).ToString() : "", Regex.Match(text, @"brought (\d+)").Groups[1].Value, $"{rows} rows, brought forward on page {i + 1}");
                Assert.All(pages[i].Texts.Where(one => one.Value.StartsWith('r')), one => True(one.Y < (i == pages.Count - 1 ? 110 : 150), $"{rows} rows: {one.Value} at {one.Y}"));
            }
            Equal(rows, pages.Sum(page => Regex.Count(TextOf(page), @"\br\d")), "rows");
        }
    }

    [Fact]
    public static void ATextFrameStaysWhereItIs()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        Block(s.LastPageHeader, 60, "SUMMARY");
        s.AddTextFrame(20, 120, 100).Content.AddParagraph("frame");
        Lines(s, 2, "l");
        double With() => Render(doc)[0].Texts.First(text => text.Value == "frame").Y;
        double own = With();
        doc = NewDocument();
        s = doc.AddSection();
        s.AddTextFrame(20, 120, 100).Content.AddParagraph("frame");
        Lines(s, 2, "l");
        Near(With(), own, "the place of the frame");
    }

    [Fact]
    public static void NumbersBookmarksAndReferencesAreThoseOfTheirPage()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.PageNumberFormat = "i";
        s.FirstPageHeader.AddParagraph("first ").AddPageNumber().AddText("/").AddPageCount().Bookmark = "first";
        s.EvenPageHeader.AddParagraph("even ").AddPageNumber().AddText("/").AddDocumentPageCount().Bookmark = "even";
        s.LastPageFooter.AddParagraph("last ").AddPageNumber().AddText("/").AddPageCount().Bookmark = "last";
        s.AddParagraph("to ").AddPageReference("first").AddText(" ").AddPageReference("even").AddText(" ").AddPageReference("last");
        Lines(s, 40, "l");
        var pages = Render(doc).ConvertAll(TextOf);
        Equal(5, pages.Count);
        Assert.StartsWith("first i/v to i ii v", pages[0]);
        Assert.StartsWith("even ii/5", pages[1]);
        Assert.StartsWith("even iv/5", pages[3]);
        Assert.Contains("last v/v", pages[4]);
    }

    /// <summary>A page is given its header and footer when it starts, and others if it turns out to be the last: a bookmark in the first of these is nowhere.</summary>
    [Fact]
    public static void ABookmarkInAHeaderThatNoPageShowsIsNowhere()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.Footer.AddParagraph("footer").Bookmark = "ordinary";
        s.EvenPageHeader.AddParagraph("even").Bookmark = "even";
        s.FirstPageFooter.AddParagraph("first").Bookmark = "first";
        s.LastPageHeader.AddParagraph("last").Bookmark = "last";
        s.LastPageFooter.AddParagraph("terms");
        s.AddParagraph("to ").AddPageReference("ordinary").AddText(" ").AddPageReference("even").AddText(" ").AddPageReference("first").AddText(" ").AddPageReference("last");
        Lines(s, 14, "l");
        var pages = Render(doc, warns: true);
        Equal(2, pages.Count);
        Assert.StartsWith("first to 0 0 1 2", TextOf(pages[0]));
        Equal("ordinary even", string.Join(" ", doc.Warnings.Select(warning => { Equal(LayoutWarningKind.MissingBookmark, warning.Kind); return Regex.Match(warning.Message, "bookmark \"(.*?)\"").Groups[1].Value; })));
    }

    [Theory]
    [InlineData("h", "The header of section 1 is too tall")]
    [InlineData("f", "The footer of section 1 is too tall")]
    [InlineData("F", "The header of the first page of section 1 is too tall")]
    [InlineData("g", "The footer of the first page of section 1 is too tall")]
    [InlineData("E", "The header of the even pages of section 1 is too tall")]
    [InlineData("e", "The footer of the even pages of section 1 is too tall")]
    [InlineData("L", "The header of the last page of section 1 is too tall")]
    [InlineData("l", "The footer of the last page of section 1 is too tall")]
    [InlineData("FEl", "The header of the first page of section 1 is too tall|The header of the even pages of section 1 is too tall|The footer of the last page of section 1 is too tall")]
    [InlineData("Fg", "The header of the first page of section 1 is too tall; and so is the footer")]
    [InlineData("Ff", "The header of the first page of section 1 is too tall; and so is the footer of section 1")]
    public static void TheWarningSaysWhichHeaderIsTooTall(string tall, string expected)
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        foreach (char part in "El") if (!tall.Contains(part)) Part(s, part).AddParagraph("low");
        foreach (char part in tall) Block(Part(s, part), 170, "TALL");
        for (int i = 0; i < 5; i++) { if (i > 0) s.AddPageBreak(); s.AddParagraph("text"); }
        Render(doc, warns: true);
        Equal(expected, string.Join("|", doc.Warnings.Select(warning => { Equal(LayoutWarningKind.HeaderOrFooterTooTall, warning.Kind); return Regex.Replace(Regex.Replace(warning.Message, @": it is .*?(?=; and|\. )", ""), @"(, which is .*)?\. The text.*", ""); })));
    }

    [Fact]
    public static void AFooterThatNoPageShowsIsNotTooTall()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        Block(s.Footer, 170, "TALL");
        s.LastPageFooter.AddParagraph("last");
        s.AddParagraph("text");
        Equal("last text", TextOf(Render(doc).Single()));
    }

    // ---- for a screen reader, PDF/A ---------------------------------------------------------------------------

    /// <summary>The letterhead is read first and the terms after the text, also where the section is laid out again for them, or the page counts are filled in later.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(9)]
    [InlineData(25)]
    public static void TheLetterheadAndTheTermsAreReadTheOthersAreNot(int lines)
    {
        var doc = NewDocument(tagged: true);
        doc.Font = PdfFontFamily.Arimo;
        for (int i = 0; i < 2; i++)
        {
            var s = doc.AddSection();
            s.FirstPageNumber = 1;
            foreach (char part in "hfgEeL") Part(s, part).AddParagraph("not read ").AddPageCount();
            s.FirstPageHeader.AddParagraph("LETTERHEAD ").AddPageCount();
            Block(s.LastPageFooter, 80, "TERMS");
            Lines(s, lines, "l");
            s.AddParagraph("note").AddFootnote("Note");
        }
        var pdf = doc.Render();
        pdf.PdfA = PdfALevel.A2u;
        string tags = TagTree.Of(TestOutput.Record(pdf.ToArray()));
        Assert.DoesNotContain("not read", tags);
        string letter = @"LETTERHEAD \d"".*""l1"".*""l" + lines + @""".*""note.*Note.*Table\[.*TERMS";
        Assert.Matches($"^Document.*?{letter}.*?{letter}", tags);
        Equal(2, Regex.Count(tags, "LETTERHEAD"));
        Equal(2, Regex.Count(tags, "TERMS"));
    }

    // ---- RTF --------------------------------------------------------------------------------------------------

    [Fact]
    public static void RtfHasTheFirstPageAndLeftAndRightPages()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.Header.AddParagraph("HEADER");
        s.Footer.AddParagraph("FOOTER");
        s.FirstPageHeader.AddParagraph("LETTERHEAD");
        s.LastPageFooter.AddParagraph("TERMS");
        s.LastPageHeader.AddParagraph("LASTHEADER");
        s.AddParagraph("text");
        string rtf = doc.ToRtf();
        Assert.Matches(@"(?s)\\titlepg.*\{\\header .*?HEADER.*\{\\footer .*?FOOTER.*\{\\headerf .*?LETTERHEAD.*\{\\footerf .*?FOOTER.*text.*TERMS", rtf);
        Assert.DoesNotContain("LASTHEADER", rtf);
        Assert.DoesNotContain("\\facingp", rtf);
        s.EvenPageFooter.AddParagraph("EVEN");
        doc.AddSection().Header.AddParagraph("SECOND");
        rtf = doc.ToRtf();
        Assert.Matches(@"(?s)\\facingp.*\{\\headerr .*?HEADER.*\{\\headerl .*?HEADER.*\{\\footerr .*?FOOTER.*\{\\footerl .*?EVEN.*\\sectd.*\{\\headerr .*?SECOND.*\{\\headerl .*?SECOND", rtf);
        Equal(1, Regex.Count(rtf, @"\\titlepg"), "only the first section has a first page of its own:");
        // A first page with an even number and no header of its own has that of even pages.
        s.FirstPageHeader.Blocks.Clear();
        s.FirstPageFooter.AddParagraph("FIRSTFOOTER");
        s.EvenPageHeader.AddParagraph("LEFT");
        s.FirstPageNumber = 2;
        Assert.Matches(@"\{\\headerf .*LEFT", doc.ToRtf());
        s.FirstPageNumber = 3;
        Assert.Matches(@"\{\\headerf .*HEADER", doc.ToRtf());
    }

    [Fact]
    public static void RtfHasTheBookmarksInThem()
    {
        var doc = NewDocument();
        var s = doc.AddSection();
        s.EvenPageFooter.AddParagraph("there").Bookmark = "there";
        s.AddParagraph("to ").AddPageReference("there");
        string rtf = doc.ToRtf();
        string name = Regex.Match(rtf, @"PAGEREF (\S+)").Groups[1].Value;
        Assert.Contains("\\bkmkstart " + name + "}", rtf);
    }

    [Fact]
    public static void WhatIsNestedTooDeepIsRefusedInThemToo()
    {
        foreach (char part in "FgEeLl")
        {
            var doc = NewDocument();
            var s = doc.AddSection();
            var content = Part(s, part);
            for (int i = 0; i < 200; i++) content = content.AddTable().AddRow().AddCell();
            content.AddParagraph("deep");
            Assert.Contains(char.IsUpper(part) ? "header" : "footer", Assert.Throws<InvalidOperationException>(() => doc.Render()).Message);
        }
    }

    // ---- random documents -------------------------------------------------------------------------------------

    /// <summary>
    /// Every section has one first page, one last and no text lost or twice. A row that is not divided, a line and a picture run over the bottom of their page only where
    /// no page of the section between the first and the last has room for them.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // with blocks that stay together, boxes and page breaks that look for room
    public static void RandomSectionsHaveOneLastPageAndLoseNothing(bool mixed)
    {
        int moved = 0, footnotes = 0;
        for (int seed = 0; seed < LongRun.Cases(400); seed++)
        {
            int words = 0;
            var doc = Random(new Random(236_000 + seed), ref words);
            if (mixed) PageNumberFormatTests.Mix(doc, new Random(seed), shortened: false);
            IReadOnlyList<Document.PageRecord> pages = [];
            doc.PassStarts = list => pages = list;
            doc.Render();
            var seen = pages.SelectMany(page => page.Items).Where(item => item.Artifact is null).SelectMany(item => Regex.Matches(string.Concat(PiecesOf(item.Fragment).Select(piece => piece.Text)), "w[0-9]+w")).Select(m => m.Value).ToList();
            Equal(words, seen.Distinct().Count(), $"document {seed}: words");
            Equal(words, seen.Count, $"document {seed}: words, with those that are there twice");
            footnotes += pages.Sum(page => page.Items.Count(item => item.Fragment is NoteLine));
            foreach (var section in doc.Sections)
            {
                var its = pages.Where(page => page.Section == section).ToList();
                Equal(1, its.Count(page => page.First), $"document {seed}: first pages");
                True(its[0].First, $"document {seed}: the first page is the first");
                bool own = section.LastPageHeader.Blocks.Count + section.LastPageFooter.Blocks.Count > 0;
                Equal(own ? 1 : 0, its.Count(page => page.Last), $"document {seed}: last pages");
                if (own) True(its[^1].Last, $"document {seed}: the last page is the last");
                if (own && its[^1].Items.Count == 0) moved++;
                // On a page of a few lines the header rows alone may have no room.
                Assert.Empty(OverTheBottom(its).Where(one => !one.Divisible && one.Page.Free.Bottom - one.Page.Free.Top >= 60).Select(one => $"document {seed}: {one.What}"));
            }
        }
        True(LongRun.Quick || moved > 20 && footnotes > 200, $"{moved} last pages without text, {footnotes} lines of footnotes");
    }

    /// <summary>What runs over the bottom of its page, though a page between the first and the last of the section has room for it beneath its header rows.</summary>
    private static List<(Document.PageRecord Page, bool Divisible, string What)> OverTheBottom(List<Document.PageRecord> its)
    {
        var over = new List<(Document.PageRecord, bool, string)>();
        double most = its.Where(page => !page.First && !page.Last).Select(page => page.Free.Bottom - page.Free.Top).DefaultIfEmpty(0).Max();
        foreach (var page in its)
            foreach (var (f, _, y, _) in page.Items)
            {
                double height = f.Height - f.TrailingSpace;
                if (f is GapFragment or FrameFragment or NoteLine or RuleFragment || y + height <= page.Floor + 0.02 || page.Free.Bottom - page.Free.Top > most - 0.02) continue;
                if (height + (f.RepeatOnNewPage?.Sum(row => row.Height) ?? 0) <= most) over.Add((page, f.MinimumHeight < f.Height, $"{f.GetType().Name} of {height} at {y - page.Top} on page {page.PageNumber}, and another has {most}"));
            }
        return over;
    }

    /// <summary>Random documents with a rare case each: a row of a least height, the lines of a note that wait for the next page, a piece of a row and a picture.</summary>
    [Theory]
    [InlineData(42)]
    [InlineData(169)]
    [InlineData(461)]
    [InlineData(693)]
    [InlineData(2414)]
    [InlineData(4016)]
    [InlineData(5022)]
    [InlineData(4943)]
    public static void InTheseTooEachPieceGoesOnToAPageWithRoom(int seed)
    {
        int words = 0;
        var doc = Random(new Random(236_000 + seed), ref words);
        IReadOnlyList<Document.PageRecord> pages = [];
        doc.PassStarts = list => pages = list;
        doc.Render();
        Assert.Empty(doc.Sections.SelectMany(section => OverTheBottom(pages.Where(page => page.Section == section).ToList())).Select(one => one.What));
    }

    private static IEnumerable<Piece> PiecesOf(Fragment fragment) => fragment switch
    {
        LineFragment line => line.Pieces,
        BorderedParagraphFragment box => box.Lines.SelectMany(PiecesOf),
        RowFragment row => row.Cells.SelectMany(cell => cell.Content).SelectMany(PiecesOf),
        SpanGroupFragment group => group.Rows.SelectMany(PiecesOf),
        _ => [],
    };

    private static Document Random(Random r, ref int words)
    {
        int made = words, notes = 0;
        string Counted(int n) => string.Join(" ", Enumerable.Range(0, n).Select(_ => $"w{made++}w"));
        string Any(int n) => string.Join(" ", Enumerable.Range(0, n).Select(_ => "xxxxxxxxx"[..(1 + r.Next(8))]));
        var doc = new Document { Tagged = r.Next(2) == 0, FontSize = 8 + r.Next(5), PageSetup = new PageSetup { Size = new PageSize(250 + r.Next(350), 250 + r.Next(450)), Margins = new Margins(20 + r.Next(30)) } };
        bool tall = r.Next(2) == 0;
        for (int sections = 1 + r.Next(3); sections > 0; sections--)
        {
            var s = doc.AddSection();
            if (r.Next(3) == 0) s.PageNumberFormat = new[] { "i", "A", "A-1", "1" }[r.Next(4)];
            if (r.Next(4) == 0) s.FirstPageNumber = 1 + r.Next(30);
            foreach (var (part, longest) in new[] { (s.Header, 9), (s.Footer, 9), (s.FirstPageHeader, 50), (s.FirstPageFooter, 30), (s.EvenPageHeader, 30), (s.EvenPageFooter, 9), (s.LastPageHeader, 30), (s.LastPageFooter, 90) })
                if (r.Next(2) == 0)
                    for (int k = r.Next(3); k >= 0; k--) part.AddParagraph(Any(r.Next(longest)) + " ").AddPageNumber().AddText("/").AddPageCount();
            for (int blocks = r.Next(4) == 0 ? r.Next(4) : r.Next(40); blocks > 0; blocks--)
                switch (r.Next(12))
                {
                    case 0: s.AddHeading(Counted(3), 1 + r.Next(2)); break;
                    case 1: case 2: case 3:
                        var t = s.AddTable();
                        t.AllowRowsToSplit = r.Next(2) == 0;
                        for (int k = r.Next(3); k > 0; k--) t.AddHeaderRow(Counted(2), Counted(1));
                        if (r.Next(3) == 0)
                        {
                            t.AddCarriedForwardRow("c").AddCell().AddParagraph().AddCarriedValue();
                            t.AddBroughtForwardRow("b").AddCell().AddParagraph().AddCarriedValue();
                        }
                        for (int k = 1 + r.Next(12); k > 0; k--)
                        {
                            var row = t.AddRow(Counted(r.Next(12)));
                            var p = row.AddCell().AddParagraph(Counted(r.Next(9)));
                            row.CarriedValues.Add(k.ToString());
                            row.KeepWithNext = r.Next(8) == 0;
                            if (r.Next(12) == 0 && notes++ < 30) p.AddFootnote(Any(1 + r.Next(40)));
                            if (tall && r.Next(6) == 0) row.Height = 30 + r.Next(400); else if (tall && r.Next(6) == 0) row.MinHeight = 30 + r.Next(400);
                            if (k > 1 && r.Next(9) == 0) { row.Cells[0].RowSpan = 2; k--; t.AddRow(Counted(2)); }
                        }
                        break;
                    case 4: s.AddImage(PdfImage.FromFile(Asset("logo.png")), 20 + r.Next(300)); break;
                    case 5: if (r.Next(3) == 0) s.AddPageBreak(); else s.AddSpacer(r.Next(100)); break;
                    case 6: s.AddTextFrame(r.Next(200), r.Next(300), 100).Content.AddParagraph(Any(9)); break;
                    case 7 when tall: s.AddParagraph("X").TextStyle = new TextStyle { FontSize = 20 + r.Next(300) }; break;
                    default:
                        var text = s.AddParagraph(Counted(r.Next(70)));
                        (text.KeepWithNext, text.WidowControl, text.PageBreakBefore) = (r.Next(5) == 0, r.Next(3) > 0, r.Next(20) == 0);
                        if (r.Next(6) == 0) text.Borders = Borders.All(new PdfPen(PdfColor.Black, 1));
                        if (r.Next(6) == 0) text.AddText(" ").AddPageNumber();
                        if (r.Next(6) == 0 && notes++ < 30) text.AddFootnote(Any(1 + r.Next(40)));
                        break;
                }
        }
        words = made;
        return doc;
    }
}

using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Where the text of a list item starts when its number or marker is wider than the indent (NUXPDF-127). Text is in
/// standard Helvetica, whose digits are 0.556 of the size wide and whose dot and space are 0.278.
/// </summary>
public static class ListMarkerTests
{
    private const double Margin = 20, Words = 0.4, Least = 0.1;
    private const string Long = "The text of this point goes on for a few lines, so that it is seen where each of its lines starts and ends.";

    private static Document Paper(out Section s, double size = 11, double width = 300, double height = 400)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = size };
        doc.PageSetup = new PageSetup { Size = new PageSize(width, height), Margins = new Margins(Margin) };
        s = doc.AddSection();
        return doc;
    }

    private static List<PageContent> Pages(Document doc) => PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()));
    private static PageContent Page(Document doc) => Assert.Single(Pages(doc));

    /// <summary>The width of a number with its dot, from the widths Helvetica has.</summary>
    private static double NumberWidth(int number, double size) => (0.556 * number.ToString().Length + 0.278) * size;

    /// <summary>The place where the text starts after "100." at 11 points in the usual indent.</summary>
    private static readonly double AfterHundred = Margin + NumberWidth(100, 11) + Words * 11;

    /// <summary>Where a run ends. The file gives no widths for a standard font, so the last character is measured.</summary>
    private static double End(PageContent.Text run) =>
        run.Starts[run.Shown.Length - 1] + new ResolvedStyle(PdfFontFamily.Helvetica, run.Size, PdfColor.Black, false, false, false).ToFont().MeasureWidth(run.Shown[^1..]);

    private static string Places(IEnumerable<PageContent.Text> texts) => string.Join("\n", texts.Select(t => $"{t.Shown} at {t.X:R}, {t.Y:R}, to {(t.Shown == "" ? t.X : End(t)):R}"));

    private static string Letters(IEnumerable<PageContent.Text> texts) => string.Concat(texts.Select(t => t.Shown)).Replace(" ", "");

    // ---- numbers of every width -----------------------------------------------------------------------------------

    public static TheoryData<int, double, int> Numbers()
    {
        var data = new TheoryData<int, double, int>();
        foreach (int number in new[] { 1, 9, 10, 99, 100, 999, 1000, 10000 })
            foreach (double size in new[] { 8.0, 11, 12, 14, 20 })
                for (int level = 0; level <= 2; level++) data.Add(number, size, level);
        return data;
    }

    [Theory]
    [MemberData(nameof(Numbers))]
    public static void TheTextStartsAtTheIndentOrAfterAWiderNumber(int number, double size, int level)
    {
        var doc = Paper(out var s, size);
        s.AddNumbered(number, Long, level);
        var texts = Page(doc).Texts;
        double indent = 18 * (level + 1), width = NumberWidth(number, size), at = Math.Max(0, indent - width - Words * size);
        bool fits = at + width + Least * size <= indent;
        Equal(number + ".", texts[0].Shown);
        Near(Margin + at, texts[0].X, "the number");
        Near(Margin + (fits ? indent : at + width + Words * size), texts[1].X, "the text");
        Near(texts[0].Y, texts[1].Y, "both are on one line");
        True(texts.Count > 2, "the text has more lines");
        foreach (var line in texts.Skip(2)) Near(Margin + indent, line.X, "a line beneath");
        foreach (var line in texts) True(End(line) <= 280.01, $"\"{line.Shown}\" ends at {End(line)}");
        Equal(number + "." + Long.Replace(" ", ""), Letters(texts));
    }

    [Theory]
    [InlineData(10, 12.0, true)]   // a gap of 1.32 points, 0.11 of the size
    [InlineData(10, 12.2, false)]  // 1.04 points, 0.085 of the size
    public static void AGapOfATenthOfTheSizeIsEnough(int number, double size, bool stays)
    {
        var doc = Paper(out var s, size);
        s.AddNumbered(number, "Text");
        Near(Margin + (stays ? 18 : NumberWidth(number, size) + Words * size), Page(doc).Texts[1].X, "the text");
    }

    [Fact]
    public static void AListOf1500PointsHasEveryNumberClearOfItsText()
    {
        var doc = Paper(out var s);
        for (int i = 1; i <= 1500; i++) s.AddNumbered(i, "Entry-" + i);
        var texts = Pages(doc).SelectMany(page => page.Texts).ToList();
        Equal(3000, texts.Count);
        for (int i = 1; i <= 1500; i++)
        {
            var (number, text) = (texts[2 * i - 2], texts[2 * i - 1]);
            Equal((i + ".", "Entry-" + i), (number.Shown, text.Shown));
            Near(i < 100 ? Margin + 18 : End(number) + Words * 11, text.X, "the text of " + i);
        }
    }

    // ---- what fits stays as it was --------------------------------------------------------------------------------

    [Theory]
    [InlineData(TextAlignment.Left)]
    [InlineData(TextAlignment.Center)]
    [InlineData(TextAlignment.Right)]
    [InlineData(TextAlignment.Justify)]
    public static void AMarkerThatFitsChangesNothingOfTheText(TextAlignment align)
    {
        List<PageContent.Text> Texts(string? marker)
        {
            var doc = Paper(out var s);
            var p = s.AddParagraph(Long);
            (p.ListMarker, p.LeftIndent, p.Alignment) = (marker, 18, align);
            return Page(doc).Texts;
        }
        Equal(Places(Texts(null)), Places(Texts("10.").Skip(1)));
    }

    [Theory]
    [InlineData(TextAlignment.Center, "Short", 0)]
    [InlineData(TextAlignment.Right, "Short", 0)]
    [InlineData(TextAlignment.Left, "  Short", 0)]    // two spaces take it 2.7 points clear of the number
    [InlineData(TextAlignment.Left, "Short", 10)]     // so does a first line that starts further right
    [InlineData(TextAlignment.Left, "\tShort", 0)]
    [InlineData(TextAlignment.Left, "\nShort", 0)]    // no text beside the number
    [InlineData(TextAlignment.Left, "", 0)]
    public static void TextThatIsClearOfAWideNumberStaysWhereItIs(TextAlignment align, string text, double firstLine)
    {
        List<PageContent.Text> Texts(string? marker)
        {
            var doc = Paper(out var s);
            var p = s.AddParagraph(text);
            (p.ListMarker, p.LeftIndent, p.FirstLineIndent, p.Alignment) = (marker, 18, firstLine, align);
            return Page(doc).Texts;
        }
        Equal(Places(Texts(null)), Places(Texts("100.").Skip(1)));
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\u200B")]
    public static void AMarkerThatShowsNothingMovesNothing(string marker)
    {
        var doc = Paper(out var s);
        s.AddParagraph("Text").ListMarker = marker;
        Near(Margin, Page(doc).Texts.Single(t => t.Shown == "Text").X, "the text");
    }

    [Fact]
    public static void TheSpacesAMarkerEndsWithAreNotPartOfItsWidth()
    {
        var doc = Paper(out var s);
        foreach (string marker in new[] { "10. ", "100.   " })
        {
            var p = s.AddParagraph("Text");
            (p.ListMarker, p.LeftIndent) = (marker, 18);
        }
        var texts = Page(doc).Texts.Where(t => t.Shown == "Text").ToList();
        Near(Margin + 18, texts[0].X, "a number that fits");
        Near(AfterHundred, texts[1].X, "a number that does not");
    }

    // ---- alignment, tabs and the first line indent ----------------------------------------------------------------

    [Theory]
    [InlineData(TextAlignment.Center)]
    [InlineData(TextAlignment.Right)]
    public static void AlignmentUsesTheRoomAfterTheNumber(TextAlignment align)
    {
        var doc = Paper(out var s);
        // Words this narrow leave less than one of them free on a full line, wherever it starts.
        string text = string.Join(" ", Enumerable.Repeat("i", 120));
        s.AddNumbered(100, text).Alignment = align;
        var texts = Page(doc).Texts;
        var first = texts[1];
        True(first.X >= AfterHundred - 0.01, $"the text starts at {first.X}");
        if (align == TextAlignment.Center) Near(AfterHundred + 280, first.X + End(first), "the middle of the first line");
        if (align == TextAlignment.Center) Near(Margin + 18 + 280, texts[2].X + End(texts[2]), "the middle of the second line");
        else if (align == TextAlignment.Right) foreach (var line in texts.Skip(1)) Near(280, End(line), "the end of a line");
        Equal("100." + text.Replace(" ", ""), Letters(texts));
    }

    [Fact]
    public static void AJustifiedFirstLineEndsAtTheRightEdge()
    {
        // Letters of one width: the spaces of the first line take what the line has left after the number.
        var doc = Paper(out var s);
        s.AddNumbered(100, string.Join(" ", Enumerable.Repeat("nnnnn", 30))).Alignment = TextAlignment.Justify;
        var first = Page(doc).Texts[1];
        int last = first.Value.TrimEnd().Length - 1;
        Near(AfterHundred, first.X, "the start");
        Near(280, first.Starts[last] + 0.556 * 11, "the end");
    }

    [Theory]
    [InlineData(60, 60)]  // the text is where the tab stop is
    [InlineData(22, 36)]  // a stop that the number leaves no gap before is passed: the next is half an inch from the margin
    public static void ATabAfterTheNumberLeadsToAStopThatIsClearOfIt(double stop, double at)
    {
        var doc = Paper(out var s);
        s.AddNumbered(100, "\tText").TabStops.Add(new TabStop(stop));
        Near(Margin + at, Page(doc).Texts[1].X, "the text");
    }

    [Fact]
    public static void DotsAndUnderlinesOfTheFirstLineStartAfterTheNumber()
    {
        var doc = Paper(out var s);
        var p = s.AddNumbered(100, "\tText");
        p.TabStops.Add(new TabStop(100, TabAlignment.Left, TabLeader.Dots));
        p = s.AddNumbered(100, "Underlined");
        p.TextStyle = new TextStyle { Underline = true };
        p = s.AddNumbered(100, "   ");
        p.TextStyle = new TextStyle { Underline = true };
        p.AddText("After spaces");
        p = s.AddNumbered(100, "Name\t12");
        p.TabStops.Add(TabStop.RightEdge(TabLeader.Dots));
        var page = Page(doc);
        True(page.Dots.Count > 3 && page.Dots.All(d => d.X >= AfterHundred), "the dots start after the number");
        Near(Margin + 100, page.Texts.Single(t => t.Shown == "Text").X, "the text at the stop");
        Near(AfterHundred, page.Lines[0].X1, "the stroke under text");
        Near(AfterHundred, page.Lines[1].X1, "the stroke under spaces");
        Near(280, End(page.Texts.Single(t => t.Shown == "12")), "the text at the right edge");
    }

    [Theory]
    [InlineData(36, -18, 100, 36)]     // the number leaves the indent free: the first line starts there, over no number
    [InlineData(18, -18, 1, 18)]
    [InlineData(18, -5, 10, 18)]
    [InlineData(18, -18, 100, 25.806)] // and does not here: after the number
    [InlineData(18, 4, 100, 25.806)]
    [InlineData(18, 5, 100, 23)]       // 1.6 points clear
    public static void TheFirstLineIndentCounts(double left, double firstLine, int number, double at)
    {
        var doc = Paper(out var s);
        var p = s.AddNumbered(number, Long);
        (p.LeftIndent, p.FirstLineIndent) = (left, firstLine);
        var texts = Page(doc).Texts;
        Near(Margin + at, texts[1].X, "the first line");
        Near(Margin + left, texts[2].X, "the second line");
    }

    // ---- markers of the program, and markers without room ---------------------------------------------------------

    [Theory]
    [InlineData(0, 50.248)]
    [InlineData(18, 50.248)]
    [InlineData(72, 72)]
    public static void AMarkerOfTheProgramFollowsTheSameRule(double indent, double at)
    {
        // The letters of "Article 12" are 4.168 of the size wide in Helvetica: 45.848 points, and the gap is 4.4.
        var doc = Paper(out var s);
        var p = s.AddParagraph(Long);
        (p.ListMarker, p.LeftIndent) = ("Article 12", indent);
        var texts = Page(doc).Texts;
        Near(Margin + at, texts[1].X, "the text");
        Near(Margin + indent, texts[2].X, "the second line");
    }

    [Theory]
    [InlineData("A marker that takes more than the whole width of the text area of its page")]
    [InlineData("A marker that takes nearly the whole width of it")] // no word fits after it
    public static void TextWithoutRoomAfterItsMarkerStartsOnTheNextLine(string marker)
    {
        var doc = Paper(out var s);
        var p = s.AddParagraph("Unbreakable, and more text that goes on to a third line of the point it is in.");
        (p.ListMarker, p.LeftIndent) = (marker, 18);
        var texts = Page(doc).Texts;
        Equal(marker, texts[0].Shown);
        Near(Margin + 18, texts[1].X, "the text");
        True(texts[1].Y > texts[0].Y + 5, "the text is beneath its marker");
        True(texts.Skip(1).All(t => End(t) <= 280.01), "nothing of the text is past the edge");
        Equal("Unbreakable,andmoretextthatgoesontoathirdlineofthepointitisin.", Letters(texts.Skip(1)));
        Equal(0, doc.Warnings.Count);
    }

    [Theory]
    [InlineData("i")]
    [InlineData("\ti")]
    [InlineData("  i")]
    [InlineData("i\ti i")]
    public static void ANarrowLetterIsNotDrawnPastTheEdgeEither(string text)
    {
        // At 2 points the letter is less than a point wide.
        var doc = Paper(out var s, 2);
        var p = s.AddParagraph(text);
        (p.ListMarker, p.LeftIndent) = (new string('W', 145), 18);
        var texts = Page(doc).Texts;
        True(End(texts[0]) > 280, "the marker is wider than the line");
        foreach (var t in texts.Skip(1)) True(End(t) <= 280.01, $"\"{t.Shown}\" ends at {End(t)}");
        Equal(text.Count(c => c == 'i'), Letters(texts.Skip(1)).Length);
    }

    [Theory]
    [InlineData(8)]    // less than the padding: a letter to a line
    [InlineData(25)]   // the number is as wide as the cell
    [InlineData(36)]
    [InlineData(50)]
    [InlineData(90)]
    public static void NumbersInNarrowCellsLoseNoText(double column)
    {
        var doc = Paper(out var s, height: 1000);
        var t = s.AddTable();
        t.AddColumn(column);
        t.AddColumn();
        var row = t.AddRow("", "beside");
        row[0].AddNumbered(100, "Some unbreakableword here");
        row[0].AddNumbered(1000, "https://example.org/one", 1);
        var texts = Page(doc).Texts;
        Equal("100.Someunbreakablewordhere1000.https://example.org/one", Letters(texts.Where(x => x.Shown != "beside")));
        foreach (var number in texts.Where(x => x.Shown is "100." or "1000."))
            foreach (var other in texts.Where(x => x != number && x.Shown != "beside" && Math.Abs(x.Y - number.Y) < 1))
                True(other.X >= End(number) + Least * 11, $"\"{other.Shown}\" touches {number.Shown} in a column of {column}");
        // One letter to a line is the least there is, and may be wider than the cell.
        foreach (var x in texts.Where(x => x.Shown.Trim().Length > 1 && !x.Shown.StartsWith('1') && x.Shown != "beside"))
            True(End(x) <= Margin + column - 4 + 0.01, $"\"{x.Shown}\" ends at {End(x)} in a column of {column}");
    }

    [Fact]
    public static void AMarkerOnALineOfItsOwnIsNotLeftAtTheEndOfAPage()
    {
        // Three lines of 11 points and a bit to a page: the marker would be the last of them.
        var doc = Paper(out var s, height: 2 * Margin + 40);
        s.AddParagraph("One\nTwo").SpaceAfter = 0;
        var p = s.AddParagraph("Text");
        (p.ListMarker, p.WidowControl) = (new string('W', 30), false);
        var pages = Pages(doc);
        Equal(2, pages.Count);
        Equal("One Two", pages[0].AllText);
        Equal(new string('W', 30) + " Text", pages[1].AllText);
    }

    [Theory]
    [InlineData(true)]   // a marker as wide as the line, whose text starts on the next one
    [InlineData(false)]  // an item that begins with a line break: its first line is empty by itself, and may end the page
    public static void NorIsOneInABorderedItem(bool wide)
    {
        // The page has room for one more line beneath the four paragraphs.
        var doc = Paper(out var s, height: 132);
        for (int i = 1; i <= 4; i++) s.AddParagraph("Before" + i);
        string marker = wide ? new string('W', 30) : "1.";
        var p = s.AddParagraph(wide ? "One\nTwo" : "\nOne\nTwo");
        (p.ListMarker, p.LeftIndent, p.WidowControl, p.Borders) = (marker, 18, false, Borders.All(PdfPen.Black()));
        var pages = Pages(doc);
        Equal(2, pages.Count);
        Equal("Before1 Before2 Before3 Before4" + (wide ? "" : " 1."), pages[0].AllText);
        Equal((wide ? marker + " " : "") + "One Two", pages[1].AllText);
    }

    /// <summary>
    /// NUXPDF-215: in a cell the number stayed behind where the item has a border, where all that is above it is to be kept
    /// with it, and at the start of a table in the cell. The pages have every height at which the item is divided.
    /// </summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public static void InACellAMarkerOnALineOfItsOwnIsNotLeftAtTheEndOfAPage(bool border, bool keptAbove, bool inner)
    {
        int moved = 0;
        for (double height = 90; height < 170; height++)
        {
            var doc = Paper(out var s, 11, 300, height);
            var table = s.AddTable();
            table.AddColumn(70);
            table.AddColumn(100);
            var row = table.AddRow("", string.Join("\n", Enumerable.Repeat("beside", 14)));
            for (int i = 0; i < 4; i++) row.Cells[0].AddParagraph("above").KeepWithNext = keptAbove;
            var cell = row.Cells[0];
            if (inner)
            {
                var table2 = new Table();
                table2.AddColumn(60);
                cell.Add(table2);
                cell = table2.AddRow("").Cells[0];
            }
            var item = cell.AddParagraph("Wordwords one two");
            (item.ListMarker, item.LeftIndent) = ("10000.", 5);
            if (border) item.Borders = Borders.All(PdfPen.Black(0.5));
            var pages = Pages(doc);
            Equal("aboveaboveaboveabove10000.Wordwordsonetwo", string.Concat(pages.Select(page => Letters(page.Texts.Where(t => t.X < 90 && !t.Shown.StartsWith("beside", StringComparison.Ordinal))))), $"what is in the cell, height {height}:");
            int at = pages.FindIndex(page => page.Texts.Any(t => t.Shown == "10000."));
            True(pages[at].Texts.Any(t => t.Shown.StartsWith("Word", StringComparison.Ordinal)), $"the text starts on the page of its number, height {height}");
            if (at > 0 && !pages[at].Texts.Any(t => t.Shown == "above")) moved++;
        }
        True(moved > 0, $"the item starts a page at {moved} heights");
    }

    /// <summary>What no page holds together is not kept together and starts where it is: the cell stayed empty for as long as the other one went on.</summary>
    [Theory]
    [InlineData(true, 0, true, "aaaaaa | 10000.Wordwordonetwo |  |  | ")]
    [InlineData(false, 0, true, "aaaaaa | 10000.Wordwordonetwo |  |  | ")]
    [InlineData(true, 1, true, "xaaaaaa | 10000.Wordwordonetwo |  |  | ")]
    [InlineData(true, 0, false, "aaaaaaaaaaaaaaaaaaaa")] // taller than a page by itself
    [InlineData(false, 1, false, "xaaaaaaaaaaaaaaaaaaaa")]
    public static void ACellDoesNotStayEmptyForWhatNoPageHoldsTogether(bool border, int above, bool fits, string expected)
    {
        var doc = Paper(out var s, 11, 300, 150);
        var table = s.AddTable();
        table.AddColumn(70);
        table.AddColumn(100);
        var cell = table.AddRow("", string.Join("\n", Enumerable.Repeat("beside", 40))).Cells[0];
        if (above > 0) cell.AddParagraph("x");
        cell.AddParagraph(string.Join("\n", Enumerable.Repeat("a", fits ? 6 : 20))).KeepWithNext = true;
        var item = cell.AddParagraph("Wordword one two");
        (item.ListMarker, item.LeftIndent) = ("10000.", 5);
        if (border) item.Borders = Borders.All(PdfPen.Black());
        var pages = Pages(doc).Select(page => Letters(page.Texts.Where(t => t.X < 90))).ToList();
        Equal(5, pages.Count, "pages");
        if (fits) Equal(expected, string.Join(" | ", pages), "the cell on each page:");
        else
        {
            Equal(expected + "10000.Wordwordonetwo", string.Concat(pages), "all of the cell:");
            True(pages.TakeWhile(text => text.Length > 0).Count() == pages.Count(text => text.Length > 0), "no page before its end is empty: " + string.Join(" | ", pages));
        }
    }

    [Fact]
    public static void AMarkerOnALineOfItsOwnStaysOnThePaperBeneathAHeaderThatLeavesNoRoom()
    {
        // The header leaves the text a third of the page, less than a line of this size: what starts there moves up onto the paper.
        double Marker(string text, string marker)
        {
            var doc = Paper(out var s, height: 100);
            doc.PageSetup.Margins = new Margins(5);
            s.Header.AddParagraph("1\n2\n3\n4\n5\n6\n7\n8\n9");
            var p = s.AddParagraph(text);
            (p.ListMarker, p.TextStyle.FontSize) = (marker, 40);
            return Pages(doc)[0].Texts.Single(t => t.Shown == marker).Y;
        }
        double beside = Marker("Text", "1."), alone = Marker("Text", "WWWWWWWW");
        True(beside < 95, $"the text is at {beside}");
        Near(beside, alone, "the marker without text beside it");
    }

    // ---- where the item is, and what goes with it -----------------------------------------------------------------

    [Fact]
    public static void AnItemThatGoesOnToTheNextPageGoesOnAtTheIndent()
    {
        var doc = Paper(out var s, height: 2 * Margin + 40);
        s.AddNumbered(100, Long + " " + Long);
        var pages = Pages(doc);
        True(pages.Count > 1, "the item is on two pages");
        Near(AfterHundred, pages[0].Texts[1].X, "the first line");
        foreach (var line in pages[0].Texts.Skip(2).Concat(pages.Skip(1).SelectMany(page => page.Texts))) Near(Margin + 18, line.X, "another line");
        Equal("100." + (Long + Long).Replace(" ", ""), Letters(pages.SelectMany(page => page.Texts)));
    }

    [Fact]
    public static void ItemsInHeadersFootersFramesAndCellsFollowTheRule()
    {
        var doc = Paper(out var s);
        doc.PageSetup.Margins = new Margins(60);
        s.Header.AddNumbered(100, "Header");
        // In the middle of its room, so that it is laid out to see where it starts.
        var footer = s.Footer.AddNumbered(100, "Of all the pages there are in this document, this is number ");
        footer.AddPageNumber().AddText(" of ").AddPageCount();
        footer.Alignment = TextAlignment.Center;
        s.AddTextFrame(100, 100, 100).Content.AddNumbered(100, "Frame");
        s.AddTable().AddRow("")[0].AddNumbered(100, "Cell");
        s.AddPageBreak();
        s.AddParagraph("Second page");
        var pages = Pages(doc);
        Equal(2, pages.Count);
        foreach (var page in pages) Near(60 + AfterHundred - Margin, page.Texts.Single(t => t.Shown == "Header").X, "the header");
        foreach (string text in new[] { "Frame", "Cell" })
        {
            var texts = pages[0].Texts;
            int at = texts.FindIndex(t => t.Shown == text);
            Equal("100.", texts[at - 1].Shown);
            Near(End(texts[at - 1]) + Words * 11, texts[at].X, text);
        }
        for (int i = 0; i < 2; i++)
        {
            var texts = pages[i].Texts;
            int at = texts.FindIndex(t => t.Shown.StartsWith("Of all"));
            True(texts[at].X >= End(texts[at - 1]) + Words * 11 - 0.01, "the footer is clear of its number");
            True(pages[i].AllText.Replace("  ", " ").Contains($"number {i + 1} of 2"), pages[i].AllText);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void BorderedAndKeptItemsFollowTheRule(bool borders)
    {
        var doc = Paper(out var s);
        var p = s.AddNumbered(100, Long);
        p.KeepWithNext = true;
        if (borders) (p.Borders, p.Padding) = (new Borders { Top = PdfPen.Black(), Left = PdfPen.Black() }, 2);
        s.AddParagraph("Next");
        var page = Page(doc);
        Near(AfterHundred, page.Texts[1].X, "the first line");
        Near(Margin + 18 + (borders ? 3 : 0), page.Texts[2].X, "the second line");
        if (borders) Near(Margin + 18, page.Lines.Where(l => l.IsHorizontal).Min(l => l.X1), "the box");
    }

    [Fact]
    public static void ALinkStartsWithItsText()
    {
        var doc = Paper(out var s);
        s.AddNumbered(100, "").AddLink("Linked", "https://example.org/");
        byte[] file = doc.Render().ToArray();
        var area = PdfDocument.Open(file).Pages[0].Dictionary.GetArray("Annots")![0].Resolve() as PdfDictionary;
        var text = PageContent.OfAll(file)[0].Texts[1];
        Near(AfterHundred, text.X, "the text");
        Near(AfterHundred, area!.GetArray("Rect")!.Number(0), "the area");
    }

    [Fact]
    public static void ARaisedFirstLineStartsAfterTheNumberBesideIt()
    {
        var doc = Paper(out var s);
        s.AddNumbered(100, "").AddText("Raised", new TextStyle { Superscript = true });
        var texts = Page(doc).Texts;
        Near(AfterHundred, texts[1].X, "the text");
        Near(texts[0].Y, texts[1].Y, "the number is beside it");
    }

    [Fact]
    public static void TheNumberIsTheLabelAndAllTheTextIsTheBody()
    {
        var doc = Paper(out var s);
        s.AddNumbered(100, Long);
        var p = s.AddParagraph("Text");
        (p.ListMarker, p.LeftIndent) = (new string('W', 30), 18);
        var texts = Page(doc).Texts;
        foreach (var t in texts) Equal(t.Shown == "100." || t.Shown[0] == 'W' ? "Lbl" : "LBody", t.Tag);
        Equal(2, texts.Count(t => t.Tag == "Lbl"));
    }

    [Fact]
    public static void TheContentsEntryOfAnItemIsWhereItWas()
    {
        var doc = Paper(out var s);
        s.AddTableOfContents();
        s.AddNumbered(100, "Heading").OutlineLevel = 1;
        var texts = Page(doc).Texts;
        Near(Margin, texts.First(t => t.Shown.StartsWith("100.", StringComparison.Ordinal)).X, "the entry");
        Near(AfterHundred, texts.Last(t => t.Shown == "Heading").X, "the item");
    }

    // ---- the number of a heading ---------------------------------------------------------------------------------

    [Theory]
    [InlineData("2.1", "2.1 Scope")]
    [InlineData(" Article 12 ", "Article 12 Scope")]
    [InlineData("a)", "a) Scope")]
    [InlineData("\u00B2", "\u00B2 Scope")]
    [InlineData("\u2022", "Scope")]
    [InlineData("--", "Scope")]
    [InlineData("", "Scope")]
    [InlineData(null, "Scope")]
    public static void TheNumberOfAHeadingIsInItsBookmarkAndInTheContents(string? marker, string title)
    {
        // NUXPDF-197: both had the text alone.
        var doc = Paper(out var s);
        s.AddTableOfContents();
        s.AddPageBreak();
        var heading = s.AddHeading("Scope");
        heading.ListMarker = marker;
        heading.LeftIndent = 90;
        var pdf = doc.Render();
        Equal(title, Assert.Single(pdf.Outline.Items).Title);
        var pages = PageContent.OfAll(pdf.ToArray());
        True(Letters(pages[0].Texts).StartsWith(title.Replace(" ", "") + ".", StringComparison.Ordinal), "the contents: " + Letters(pages[0].Texts));
        Equal("Scope" + (marker ?? "").Replace(" ", ""), Letters(pages[1].Texts.OrderBy(t => t.Shown != "Scope")), "the page:");
    }

    [Fact]
    public static void ANumberBelowZeroHasTheSameMinusSignInEveryCulture()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("en-US") { NumberFormat = { NegativeSign = "\u2212" } };
            Equal("-3.", Paper(out _).AddSection().AddNumbered(-3, "Item").ListMarker);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Theory]
    [InlineData("\u2460", "Scope", "\u2460 Scope")]
    [InlineData("\u2163", "Scope", "\u2163 Scope")]
    [InlineData("7.", "", "7.")]
    [InlineData("7.", " ", "7.")]
    public static void ANumberOfAnyKindIsInTheBookmark(string marker, string text, string title)
    {
        var doc = Paper(out var s);
        s.AddHeading(text).ListMarker = marker;
        Equal(title, Assert.Single(doc.Render().Outline.Items).Title);
    }
}

using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Page numbers of another kind (<see cref="Section.PageNumberFormat"/>), and the place of a page in the whole document
/// (<see cref="Paragraph.AddDocumentPageNumber"/>, <see cref="Paragraph.AddDocumentPageCount"/>), NUXPDF-237.
/// </summary>
public static class PageNumberFormatTests
{
    private static Document NewDocument(bool tagged = false) => new() { Font = PdfFontFamily.Helvetica, Tagged = tagged };

    /// <summary>A section of some pages with "&lt;number of count, place of all&gt;" in its footer.</summary>
    private static Section Add(Document doc, string? format, int? first = null, int pages = 1)
    {
        var s = doc.AddSection();
        (s.PageNumberFormat, s.FirstPageNumber) = (format, first);
        s.Footer.AddParagraph("<").AddPageNumber().AddText(" of ").AddPageCount().AddText(", ").AddDocumentPageNumber().AddText(" of ").AddDocumentPageCount().AddText(">");
        s.AddParagraph("text");
        for (int i = 1; i < pages; i++) { s.AddPageBreak(); s.AddParagraph("text"); }
        return s;
    }

    private static List<string> TextsOf(PdfDocument pdf) => PageContent.OfAll(TestOutput.Record(pdf.ToArray())).ConvertAll(page => string.Concat(page.Texts.Select(t => t.Value)));

    private static string Footers(PdfDocument pdf) => string.Join(" | ", TextsOf(pdf).Select(text => Regex.Match(text, "<(.*?)>").Groups[1].Value));

    /// <summary>The ranges of page labels: "page from 0: style prefix first number".</summary>
    private static string LabelsOf(PdfDocument pdf)
    {
        if (pdf.Catalog.GetDict("PageLabels") is not { } labels) return "";
        var nums = labels.GetArray("Nums")!.Items;
        return string.Join(", ", Enumerable.Range(0, nums.Count / 2).Select(i =>
        {
            var range = (PdfDictionary)nums[2 * i + 1].Resolve();
            return $"{((PdfNumber)nums[2 * i].Resolve()).Value}: {range.GetName("S")} {(range["P"] as PdfString)?.ToText()} {(range["St"] is PdfNumber start ? start.Value : 1)}";
        }));
    }

    // Each section: its pages, its format or "-", and its first number where it has one.
    [Theory]
    [InlineData("3 i", "i of iii, 1 of 3 | ii of iii, 2 of 3 | iii of iii, 3 of 3", "0: r  1")]
    [InlineData("1 I 4;1 -", "IV of V, 1 of 2 | V of V, 2 of 2", "0: R  4")]
    [InlineData("2 a 26", "z of aa, 1 of 2 | aa of aa, 2 of 2", "0: a  26")]
    [InlineData("1 A 53", "AAA of AAA, 1 of 1", "0: A  53")]
    [InlineData("1 i;1 1;2 A-1", "i of i, 1 of 4 | 1 of 1, 2 of 4 | A-1 of A-2, 3 of 4 | A-2 of A-2, 4 of 4", "0: r  1, 1: D  1, 2: D A- 1")]
    [InlineData("1 i;1 - 5;1 -", "i of i, 1 of 3 | 5 of 6, 2 of 3 | 6 of 6, 3 of 3", "0: r  1, 1: D  5")]
    [InlineData("1 -;1 B.i 9", "1 of 1, 1 of 2 | B.ix of B.ix, 2 of 2", "0: D  1, 1: r B. 9")]
    [InlineData("2 1", "1 of 2, 1 of 2 | 2 of 2, 2 of 2", "")]
    [InlineData("2 -", "1 of 2, 1 of 2 | 2 of 2, 2 of 2", "")]
    [InlineData("1 §1", "§1 of §1, 1 of 1", "0: D § 1")]
    // Where a kind of number ends, digits go on, with the prefix.
    [InlineData("2 x-i 3999", "x-mmmcmxcix of x-4000, 1 of 2 | x-4000 of x-4000, 2 of 2", "0: r x- 3999, 1: D x- 4000")]
    [InlineData("2 A 780", "ZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZ of 781, 1 of 2 | 781 of 781, 2 of 2", "0: A  780, 1: D  781")]
    public static void EachRunHasItsNumbersItsCountsAndItsLabels(string sections, string footers, string labels)
    {
        foreach (bool tagged in new[] { false, true })
        {
            var doc = NewDocument(tagged);
            foreach (string[] s in sections.Split(';').Select(s => s.Split(' ')))
                Add(doc, s[1] == "-" ? null : s[1], s.Length > 2 ? int.Parse(s[2]) : null, int.Parse(s[0]));
            var pdf = RoundTrip(doc.Render());
            Equal(footers, Footers(pdf));
            Equal(labels, LabelsOf(pdf));
            Assert.Empty(doc.Warnings);
        }
    }

    [Theory]
    [InlineData(4, "iv")]
    [InlineData(1994, "mcmxciv")]
    [InlineData(2026, "mmxxvi")]
    [InlineData(3888, "mmmdccclxxxviii")]
    [InlineData(444, "cdxliv")]
    public static void RomanNumbersAreWrittenByTheUsualRules(int number, string text)
    {
        Equal(text, PageNumberFormat.Read("i")!.Write(number));
        Equal(text.ToUpperInvariant(), PageNumberFormat.Read("I")!.Write(number));
    }

    [Theory]
    [InlineData("")]
    [InlineData("2")]
    [InlineData("vii")]
    [InlineData("ii")]
    [InlineData("Ai")]
    [InlineData("11")]
    [InlineData("A-")]
    [InlineData("Page 1")]
    [InlineData("\u00A01")]
    [InlineData("A\t1")]
    [InlineData("A\n1")]
    [InlineData("A\u200B1")]
    [InlineData("Appendix\u00AD1")]
    [InlineData("1.")]
    [InlineData("\uD83D\uDE001")]
    public static void WhatIsNoFormatIsRefusedAndTheOneBeforeStays(string format)
    {
        var s = new Section();
        True(s.PageNumberFormat is null, "it is null unless it is set");
        s.PageNumberFormat = "A-1";
        Assert.Contains("\"A-1\"", Assert.Throws<ArgumentException>("value", () => s.PageNumberFormat = format).Message);
        Equal("A-1", s.PageNumberFormat);
        s.PageNumberFormat = null;
        True(s.PageNumberFormat is null, "it can be null again");
    }

    // The first section has one page, as was guessed, so its own count stays while that of the file does not.
    [Fact]
    public static void TheCountOfAllPagesIsRightWhereThatOfTheSectionDoesNotChange()
    {
        var doc = NewDocument();
        foreach (int pages in new[] { 1, 3 }) Add(doc, "1", null, pages).Footer.AddParagraph("[").AddPageCount().AddText("/").AddDocumentPageCount().AddText("]");
        Equal("[1/4] [3/4] [3/4] [3/4]", string.Join(" ", TextsOf(doc.Render()).Select(text => Regex.Match(text, @"\[.*?\]").Value)));
    }

    [Fact]
    public static void TheFormat1InTheFirstSectionChangesNothing()
    {
        byte[] With(string? format)
        {
            var doc = NewDocument(tagged: true);
            var s = Add(doc, format, null, 3);
            s.AddTableOfContents();
            s.AddHeading("Heading ").AddPageCount();
            var t = Add(doc, null, null, 2).AddTable();
            t.AddHeaderRow().AddCell().AddParagraph().AddPageNumber().AddText(" of ").AddPageCount();
            for (int i = 0; i < 90; i++) t.AddRow("a").AddCell().AddParagraph().AddPageNumber();
            var pdf = doc.Render();
            pdf.Reproducible = true;
            return pdf.ToArray();
        }
        Assert.Equal(With(null), With("1"));
    }

    /// <summary>A contents list, page references, a heading, its bookmark in the viewer, a cell, a repeated header row, a footnote and a frame.</summary>
    [Fact]
    public static void EveryPlaceOfANumberHasTheFormatOfItsPage()
    {
        var doc = NewDocument(tagged: true);
        var front = Add(doc, "i", null, 2);
        front.AddTableOfContents();
        front.AddParagraph("[").AddPageReference("h").AddText("|").AddPageReference("front").AddText("]").Bookmark = "front";
        var s = Add(doc, "A-1");
        s.AddHeading("On ").AddPageNumber().AddText("/").AddPageCount().AddText("/").AddDocumentPageNumber().AddText("/").AddDocumentPageCount().Bookmark = "h";
        s.AddParagraph("note").AddFootnote(new Paragraph("(").AddPageNumber().AddText("+").AddDocumentPageNumber().AddText(")"));
        s.AddTextFrame(300, 300, 100).Content.AddParagraph("{").AddPageNumber().AddText("+").AddDocumentPageNumber().AddText("}");
        var t = s.AddTable();
        t.AddHeaderRow().AddCell().AddParagraph("#").AddPageNumber().AddText("+").AddDocumentPageNumber().AddText("#");
        for (int i = 0; i < 40; i++) t.AddRow().AddCell().AddParagraph("$").AddPageNumber().AddText("+").AddDocumentPageNumber().AddText("$");
        var pdf = RoundTrip(doc.Render());
        var texts = TextsOf(pdf);
        Equal(4, texts.Count);
        Assert.Matches(@"On A-1/A-2/3/4\s*\.*A-1\[A-1\|ii\]", texts[1]);
        Assert.Contains("On A-1/A-2/3/4", texts[2]);
        Equal("On A-1/A-2/3/4", pdf.Outline.Items.Single().Title);
        Assert.Contains("(A-1+3)", texts[2]);
        Assert.Contains("{A-1+3}", texts[2]);
        for (int page = 0; page < 2; page++)
        {
            Assert.Contains($"#A-{page + 1}+{page + 3}#", texts[page + 2]);
            Assert.Equal([$"$A-{page + 1}+{page + 3}$"], Regex.Matches(texts[page + 2], @"\$A.*?\$").Select(m => m.Value).Distinct());
        }
    }

    [Fact]
    public static void ANumberIsNotDividedAtTheHyphenOfItsPrefix()
    {
        for (double width = 64; width < 140; width += 3)
        {
            var doc = NewDocument(tagged: true);
            var s = Add(doc, "AB-i", 18);
            var t = s.AddTable();
            t.AddColumn(width);
            t.AddRow().AddCell().AddParagraph("word word ").AddPageNumber().AddText(" ").AddPageCount();
            var runs = PageContent.OfAll(doc.Render().ToArray())[0].Texts.Where(text => text.Artifact is null).Select(text => text.Value.Trim());
            Equal(2, runs.Sum(text => Regex.Count(text, "AB-xviii")), $"whole numbers in a column of {width}:");
        }
    }

    // ---- numbers that move the lines they are on ---------------------------------------------------------------

    private static readonly string[] Formats = ["i", "I", "a", "A", "1", "A-1", "AB-i"];
    private static readonly PdfColor Count = PdfColor.FromRgb(255, 0, 0), InAll = PdfColor.FromRgb(254, 0, 0), Own = PdfColor.FromRgb(0, 255, 0), Place = PdfColor.FromRgb(0, 254, 0), Reference = PdfColor.FromRgb(0, 0, 255);

    /// <summary>A document whose text, tables and footers are full of numbers, each kind in a color of its own.</summary>
    private static Document Numbered(Random r, double width, int highest, bool own)
    {
        var doc = new Document { Font = r.Next(2) == 0 ? PdfFontFamily.Helvetica : PdfFontFamily.Tinos, FontSize = 8 + r.Next(6), Tagged = false };
        doc.PageSetup = new PageSetup { Size = new PageSize(width + r.Next(250), 150 + r.Next(300)), Margins = new Margins(20) };
        int bookmarks = 0;
        for (int s = 1 + r.Next(3); s > 0; s--)
        {
            var section = doc.AddSection();
            if (s == 1 || r.Next(5) > 0) section.PageNumberFormat = Formats[r.Next(Formats.Length)];
            if (r.Next(4) == 0) section.FirstPageNumber = 1 + r.Next(highest);
            if (r.Next(2) == 0) Numbers(section.Footer.AddParagraph("p "), 2, own: false);
            if (own)
                foreach (var part in new[] { section.FirstPageHeader, section.FirstPageFooter, section.EvenPageHeader, section.EvenPageFooter, section.LastPageHeader, section.LastPageFooter })
                    if (r.Next(2) == 0) Numbers(part.AddParagraph(Words(r.Next(20)) + " "), 1 + r.Next(3), own: false);
            for (int b = 10 + r.Next(150); b > 0; b--)
                switch (r.Next(12))
                {
                    case 0 when bookmarks < 6: section.AddHeading(Words(3), 1).Bookmark = "b" + bookmarks++; break;
                    case 1:
                        var t = section.AddTable();
                        for (int c = 0; c < 2; c++) t.AddColumn(null, (TextAlignment)r.Next(4));
                        for (int rows = r.Next(30); rows >= 0; rows--)
                        {
                            var row = t.Rows.Count == 0 ? t.AddHeaderRow() : t.AddRow();
                            for (int c = 0; c < 2; c++) Numbers(row.AddCell().AddParagraph(Words(r.Next(9)) + " "), r.Next(3), own: true).AddText(Words(r.Next(3)));
                        }
                        break;
                    default:
                        var p = section.AddParagraph();
                        (p.Alignment, p.KeepWithNext, p.WidowControl) = ((TextAlignment)r.Next(4), r.Next(6) == 0, r.Next(2) == 0);
                        if (r.Next(5) == 0) p.TabStops.Add(new TabStop(20 + r.Next(100), (TabAlignment)r.Next(3)));
                        for (int k = 1 + r.Next(4); k > 0; k--) Numbers(p.AddText(Words(r.Next(25)) + (r.Next(5) == 0 ? "\t" : " ")), Math.Max(0, r.Next(6) - 2), own: false);
                        break;
                }
        }
        while (bookmarks < 6) doc.Sections[^1].AddParagraph("end").Bookmark = "b" + bookmarks++;
        if (r.Next(4) == 0) doc.Sections[0].AddTableOfContents();
        return doc;

        string Words(int n) => string.Join(" ", Enumerable.Range(0, n).Select(_ => new string((char)('a' + r.Next(26)), 1 + r.Next(9))));
        Paragraph Numbers(Paragraph p, int n, bool own)
        {
            for (; n > 0; n--)
            {
                TextStyle In(PdfColor color) => new() { Color = color, Bold = r.Next(4) == 0 ? true : null };
                switch (r.Next(own ? 5 : 3))
                {
                    case 0: p.AddPageCount(In(Count)); break;
                    case 1: p.AddDocumentPageCount(In(InAll)); break;
                    case 2: p.AddPageReference("b" + r.Next(6), In(Reference)); break;
                    case 3: p.AddPageNumber(In(Own)); break;
                    case 4: p.AddDocumentPageNumber(In(Place)); break;
                }
                p.AddText(r.Next(3) switch { 0 => " ", 1 => ", ", _ => "/" });
            }
            return p;
        }
    }

    /// <summary>
    /// Such numbers change the lines and so the pages they stand for, and a tenth of these documents never settled without a fixed room for each number.
    /// Each number is right in all of them. Where none is too wide for its line, which is then cut, so is the space beside it, in an aligned line and in the header row of a table too.
    /// </summary>
    [Theory]
    [InlineData(300, 60)]
    [InlineData(500, 60, true)]
    [InlineData(150, 900)]
    [InlineData(300, 60, false, true)]
    [InlineData(500, 60, true, true)]
    public static void EachNumberIsRightAndSoIsTheSpaceBesideIt(double width, int highest, bool ownHeaders = false, bool mixed = false)
    {
        bool narrow = width < 300;
        int numbers = 0, longDocuments = 0;
        for (int seed = 0; seed < LongRun.Cases(narrow || ownHeaders ? 40 : 120); seed++)
        {
            var doc = Numbered(new Random(237_000 + seed), width, highest, ownHeaders);
            if (mixed) Mix(doc, new Random(seed));
            int passes = 0;
            IReadOnlyList<Document.PageRecord> pages = [];
            doc.PassStarts = list => (passes, pages) = (passes + 1, list);
            doc.Render();
            if (!narrow) True(passes < 10, $"document {seed} did not settle");
            if (pages.Count > 100) longDocuments++;
            var bookmarks = new Dictionary<object, PageNo>();
            foreach (var page in pages) foreach (var item in page.Items) foreach (object key in item.Fragment.Anchors) bookmarks.TryAdd(key, page.Shown);
            var counts = pages.GroupBy(page => page.Run).ToDictionary(run => run.Key, run => run.Last().Shown.ToString());
            foreach (var page in pages)
                foreach (var line in page.Drawn().SelectMany(item => LinesOf(item.Fragment, page.Shown)))
                {
                    string what = $"document {seed}, page {page.PageNumber}, \"{string.Concat(line.Select(piece => piece.Text))}\"";
                    Piece? before = null;
                    foreach (var piece in line)
                    {
                        if (!narrow && before != null) Near(before.X + before.Width + piece.Kern, piece.X, $"{what}: the place of \"{piece.Text}\"");
                        if (!narrow && !piece.IsSpace && !piece.IsTab) Near(piece.Font.MeasureWidth(piece.Text), piece.Width, $"{what}: the width of \"{piece.Text}\"");
                        before = piece;
                        var color = piece.Style.Color;
                        string? number = color == Count ? counts[page.Run] : color == InAll ? pages.Count.ToString() : color == Own ? page.Shown.ToString()
                            : color == Place ? page.PageNumber.ToString() : color == Reference && piece.Target is { } to ? bookmarks[to].ToString() : null;
                        if (number is null || piece.Text.Length == 0 || piece is ShortenedPiece) continue;
                        numbers++;
                        // The rest of a number that was cut is that of the page its start is on, which can be the page before (NUXPDF-268).
                        if (narrow && color == Own && piece.Number is { DigitsBefore: > 0 } && page.PageNumber > 1 && pages[page.PageNumber - 2] is { } above && above.Run == page.Run
                            && above.Shown.ToString()[piece.Number.DigitsBefore..].StartsWith(piece.Text)) continue;
                        True(narrow ? number.Contains(piece.Text) : number == piece.Text, $"{what}: {piece.Text} in place of {number}");
                    }
                }
        }
        True(LongRun.Quick || ownHeaders || numbers > 20_000 && longDocuments > 15, $"{numbers} numbers, {longDocuments} long documents");
    }

    /// <summary>Puts blocks of the text into groups that stay together and into boxes side by side, and shortens some of the text.</summary>
    internal static void Mix(Document doc, Random r, bool shortened = true)
    {
        foreach (var section in doc.Sections)
        {
            var blocks = section.Blocks.ToList();
            section.Blocks.Clear();
            for (int i = 0; i < blocks.Count;)
            {
                if (!shortened && r.Next(12) == 0) section.AddPageBreak(unlessRoomFor: r.Next(400));
                // Sums cannot be carried out of a group or a box.
                if (blocks[i] is Table { CarriedForwardRow: not null })
                {
                    section.Blocks.Add(blocks[i++]);
                    continue;
                }
                BlockContainer to = section;
                int count = 1;
                if (r.Next(4) == 0) (to, count) = (section.AddKeepTogether(), 1 + r.Next(5));
                if (r.Next(4) == 0) to = to.AddSideBySide().AddBox();
                for (; count > 0 && i < blocks.Count && blocks[i] is not Table { CarriedForwardRow: not null }; count--, i++)
                {
                    if (shortened && blocks[i] is Paragraph { Bookmark: null } text && r.Next(3) == 0) text.MaxLines = 1 + r.Next(3);
                    to.Blocks.Add(blocks[i]);
                }
            }
        }
    }

    private static IEnumerable<List<Piece>> LinesOf(Fragment fragment, PageNo page) => fragment switch
    {
        LineFragment line => [line.OnPage?.Invoke(page).Pieces ?? line.Pieces],
        BorderedParagraphFragment box => box.Lines.SelectMany(line => LinesOf(line, page)),
        RowFragment row => row.Cells.SelectMany(cell => cell.Content).SelectMany(content => LinesOf(content, page)),
        _ => [],
    };

    /// <summary>In a header row on many pages a tab leads where it leads from the number of that page, and the number at the right edge ends there.</summary>
    [Fact]
    public static void ATabBesideANumberInARepeatedRowIsThatOfItsPage()
    {
        var doc = NewDocument(tagged: true);
        var s = doc.AddSection();
        s.PageNumberFormat = "i";
        var t = s.AddTable();
        t.CellPadding = 0;
        var row = t.AddHeaderRow();
        row.TextStyle.Bold = false;
        var p = row.AddCell().AddParagraph();
        p.TabStops.Add(TabStop.RightEdge());
        p.TabStops.Add(new TabStop(20));
        p.TabStops.Add(new TabStop(33));
        p.AddPageNumber().AddTab().AddText("beside").AddTab().AddPageNumber();
        for (int i = 0; i < 39; i++) t.AddRow("row").MinHeight = 500;
        var pages = PageContent.OfAll(doc.Render().ToArray());
        Equal(39, pages.Count);
        for (int i = 0; i < pages.Count; i++)
        {
            string number = PageNumberFormat.Read("i")!.Write(i + 1);
            var header = pages[i].Texts.Where(text => text.Value.Trim() is "beside" || text.Value.Trim() == number).ToList();
            double width = new PdfFont(PdfFontFace.Helvetica, header[0].Size).MeasureWidth(number);
            Equal("Helvetica", header[0].Font);
            Assert.Equal([number, "beside", number], header.Select(text => text.Value.Trim()));
            Near(72 + (width < 19.99 ? 20 : width < 32.99 ? 33 : width), header[1].X, $"the place of the text after the tab on page {number}:");
            Near(72 + 468, header[2].X + width, $"where the number of page {number} ends:");
        }
    }

    /// <summary>A number that is wider than its column is cut. Where the count never settles, each part is still a part of the right one.</summary>
    [Fact]
    public static void ACutNumberThatNeverSettlesIsWhole()
    {
        int unsettled = 0;
        for (int filler = 0; filler < 48; filler++)
        {
            var doc = NewDocument();
            doc.PageSetup = new PageSetup { Size = new PageSize(200, 200), Margins = new Margins(20) };
            var s = doc.AddSection();
            (s.PageNumberFormat, s.FirstPageNumber) = ("I", 871);
            s.AddParagraph(string.Join('\n', Enumerable.Repeat("f", 150 + filler)));
            var t = s.AddTable();
            t.CellPadding = 0;
            t.AddColumn(62);
            for (int i = 0; i < 20; i++) t.AddRow().AddCell().AddParagraph("[").AddPageCount().AddText("]");
            int passes = 0;
            doc.PassStarts = _ => passes++;
            var pdf = doc.Render();
            if (passes == 10) unsettled++;
            string text = string.Concat(TextsOf(pdf));
            string count = PageNumberFormat.Read("I")!.Write(870 + pdf.Pages.Count);
            Assert.Equal(Enumerable.Repeat(count, 20), Regex.Matches(text, @"\[(.*?)\]").Select(m => m.Groups[1].Value));
        }
        True(unsettled > 0, "none of the documents is one that never settles");
    }

    // ---- in blocks that stay together, in boxes and in shortened text ------------------------------------------

    [Fact]
    public static void InAKeptGroupAndInABoxANumberIsThatOfItsPage()
    {
        var doc = NewDocument();
        doc.PageSetup = new PageSetup { Size = new PageSize(300, 200), Margins = new Margins(50) };
        var s = doc.AddSection();
        s.PageNumberFormat = "A-i";
        s.AddParagraph("see ").AddPageReference("kept").AddText(" and ").AddPageReference("box");
        s.AddParagraph("text\ntext\ntext");
        // It has no room on the first page.
        var kept = s.AddKeepTogether();
        kept.AddParagraph("[kept ").AddPageNumber().AddText(" ").AddDocumentPageNumber().AddText(" of ").AddPageCount().AddText("]").Bookmark = "kept";
        kept.AddParagraph("text\ntext");
        var side = kept.AddSideBySide();
        side.AddBox().AddParagraph("[left ").AddPageNumber().AddText(" ").AddDocumentPageNumber().AddText(" of ").AddPageCount().AddText("]");
        // The second box goes on on the third page.
        s.AddPageBreak(unlessRoomFor: 50);
        side = s.AddSideBySide();
        side.AddBox().AddParagraph("text\ntext\ntext");
        var box = side.AddBox();
        box.AddParagraph(string.Join('\n', Enumerable.Repeat("text", 9)));
        box.AddParagraph("[right ").AddPageNumber().AddText(" ").AddDocumentPageNumber().AddText(" of ").AddPageCount().AddText("]").Bookmark = "box";
        var pages = TextsOf(doc.Render());
        Equal(4, pages.Count);
        Assert.Contains("see A-ii and A-iv", pages[0]);
        Assert.Contains("[kept A-ii 2 of A-iv]", pages[1]);
        Assert.Contains("[left A-ii 2 of A-iv]", pages[1]);
        Assert.Contains("[right A-iv 4 of A-iv]", pages[3]);
        Equal(2, Regex.Matches(doc.ToRtf(), "A-[^\n]{0,80}PAGEREF").Count, "references with their prefix in RTF:");
    }

    /// <summary>"xv…" would be another page than xviii: a number that has no room beside the "…" is left out whole.</summary>
    [Fact]
    public static void ShortenedTextHasAWholeNumberOrNone()
    {
        int whole = 0, none = 0;
        foreach (bool inCell in new[] { false, true })
            for (double width = 12; width < 160; width += 3)
            {
                var doc = NewDocument();
                doc.PageSetup = new PageSetup { Size = new PageSize(inCell ? 400 : width + 40, 400), Margins = new Margins(20) };
                var s = Add(doc, "AB-i", 18);
                s.Footer.Blocks.Clear();
                s.Blocks.Clear();
                BlockContainer to = s;
                if (inCell)
                {
                    var t = s.AddTable();
                    t.CellPadding = 0;
                    t.AddColumn(width);
                    to = t.AddRow().AddCell();
                }
                var p = to.AddParagraph().AddPageNumber().AddText(" ").AddPageCount().AddText(" ").AddPageNumber().AddText(" and more of it");
                p.MaxLines = 1;
                string text = string.Concat(TextsOf(doc.Render()));
                Assert.Matches("^(AB-xviii ?)*(and ?)?(more ?)?(of ?)?(it)?(…)?$", text);
                if (text.Contains("xviii")) whole++; else none++;
            }
        True(whole > 10 && none > 5, $"{whole} with a number, {none} without");
    }

    // ---- RTF --------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("i", "pgnlcrm", " \\\\* roman", "")]
    [InlineData("I", "pgnucrm", " \\\\* ROMAN", "")]
    [InlineData("a", "pgnlcltr", " \\\\* alphabetic", "")]
    [InlineData("A", "pgnucltr", " \\\\* ALPHABETIC", "")]
    [InlineData("1", "pgndec", "", "")]
    [InlineData("A-1", "pgndec", "", "A-")]
    [InlineData("{I", "pgnucrm", " \\\\* ROMAN", "\\{")]
    public static void RtfHasTheFormatAsAWordProcessorKnowsIt(string format, string word, string option, string prefix)
    {
        var doc = NewDocument();
        Add(doc, "i").AddParagraph("see ").AddPageReference("there");
        Add(doc, format).AddParagraph("there").Bookmark = "there";
        Add(doc, null);
        string rtf = doc.ToRtf();
        string[] sections = Regex.Split(rtf, @"\\sectd").Skip(1).ToArray();
        Assert.Contains("\\pgnrestart\\pgnstarts1\\" + word + "\\marg", sections[1]);
        // A section that goes on says so too: by itself each has the numbers 1, 2, 3.
        Assert.Contains("\\" + word + "\\marg", sections[2]);
        Assert.DoesNotContain("\\pgnrestart", sections[2]);
        Assert.Contains("NUMPAGES" + option, sections[1]);
        Assert.Contains("PAGE \\\\* Arabic", sections[1]);
        Assert.Contains("NUMPAGES \\\\* Arabic", sections[1]);
        Equal(prefix.Length == 0 ? 0 : 2, prefix.Length == 0 ? 0 : Regex.Count(sections[1], Regex.Escape(prefix + "}")), "prefixes, before the number and before the count:");
        if (prefix.Length > 0) Assert.Matches(Regex.Escape(prefix + "}") + @"[^A-Z]*PAGEREF", sections[0]);
    }

    /// <summary>
    /// Page 780 in letters is thirty of them, and page 781 is "781": a contents list on these pages never settles (NUXPDF-268). The numbers the last pass came
    /// to are written where it put the ones it guessed, and each ends at the right edge as those did: thirty letters began where "781" would, and ran off the paper.
    /// </summary>
    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public static void AContentsNumberThatNeverSettlesEndsAtTheRightEdge(int more)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 9, PageSetup = new PageSetup { Size = new PageSize(400, 300), Margins = new Margins(60, 30, 60, 30) } };
        var s = doc.AddSection();
        (s.PageNumberFormat, s.FirstPageNumber) = ("A", 779);
        s.AddTableOfContents();
        s.Header.AddParagraph("Hn0 [").AddPageNumber().AddText("|").AddPageCount().AddText("|1|8]");
        s.AddHeading("Headm0x0e");
        s.AddPageBreak();
        s.AddHeading("Headm0x1e");
        var t = doc.AddSection();
        (t.PageNumberFormat, t.FirstPageNumber) = ("1", 1);
        t.Header.AddParagraph("next");
        for (int i = 0; i < more; i++)
        {
            if (i > 0) t.AddPageBreak();
            t.AddHeading("Head" + i);
        }
        var pages = PageContent.OfAll(TestOutput.Record(doc.ToArray()));
        var font = new PdfFont(PdfFontFace.Helvetica, 9);
        // The entries of the two headings of the first section: their numbers are of thirty letters, or "781" and on.
        var numbers = pages[0].Texts.Where(text => text.Artifact is null && text.Value.Trim() is { Length: > 0 } value && (value.Distinct().Count() == 1 && value.Length > 3 || value.StartsWith("78"))).ToList();
        True(numbers.Count >= 2, $"{numbers.Count} numbers were found");
        foreach (var number in numbers) True(Math.Abs(number.X + font.MeasureWidth(number.Value.TrimEnd()) - 370) < 0.05, $"\"{number.Value}\" ends at {number.X + font.MeasureWidth(number.Value.TrimEnd())}");
    }

    /// <summary>
    /// The same with a reference in the middle of a tab stop: the thirty letters that are written last are in its middle too, and what follows them makes
    /// room, up to the next stop.
    /// </summary>
    [Theory]
    [InlineData(150)]
    [InlineData(210)]
    public static void AReferenceThatNeverSettlesStaysInTheMiddleOfItsTabStop(double stop)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 9, PageSetup = new PageSetup { Size = new PageSize(400, 280), Margins = new Margins(60, 30, 60, 30) } };
        var s = doc.AddSection();
        (s.PageNumberFormat, s.FirstPageNumber) = ("A", 779);
        var p = s.AddParagraph("see\t");
        p.TabStops.Add(new TabStop(stop, TabAlignment.Center));
        p.TabStops.Add(new TabStop(320, TabAlignment.Left, TabLeader.Dots));
        p.AddPageReference("there", new TextStyle { Bold = true }).AddText("end\tn");
        s.AddTableOfContents();
        s.Header.AddParagraph("Hn0 [").AddPageNumber().AddText("|").AddPageCount().AddText("|1|8]");
        s.AddHeading("Headm0x0e");
        s.AddPageBreak();
        s.AddHeading("Headm0x1e").Bookmark = "there";
        var t = doc.AddSection();
        (t.PageNumberFormat, t.FirstPageNumber) = ("1", 1);
        t.Header.AddParagraph("next");
        for (int i = 0; i < 4; i++)
        {
            if (i > 0) t.AddPageBreak();
            t.AddHeading("Head" + i);
        }
        var texts = PageContent.OfAll(TestOutput.Record(doc.ToArray()))[0].Texts;
        double y = texts.Single(text => text.Value.Trim() == "see").Y;
        var line = texts.Where(text => Math.Abs(text.Y - y) < 0.1 && text.Value.Trim().Length > 0).OrderBy(text => text.X).ToList();
        string what = string.Join("|", line.Select(text => $"{text.Value} {text.X:0.##}"));
        // "see", the number, "end", the dots and "n".
        Equal(5, line.Count, what);
        Equal(new string('Z', 30), line[1].Value, what);
        double numberEnd = line[1].X + new PdfFont(PdfFontFace.HelveticaBold, 9).MeasureWidth(line[1].Value), end = line[2].X + new PdfFont(PdfFontFace.Helvetica, 9).MeasureWidth("end");
        True(Math.Abs(numberEnd - line[2].X) < 0.05, what);
        True(Math.Abs((line[1].X + end) / 2 - 30 - stop) < 0.05, what);
        True(line[3].X > end - 0.05 && Math.Abs(line[4].X - 350) < 0.05, what);
    }

    /// <summary>
    /// A number behind a tab, which has room in its line but not with the "…" of a shortened text (<see cref="Paragraph.MaxLines"/>): it is left out, and
    /// so is not in the line when the last numbers are written. That stopped the save with an exception.
    /// </summary>
    [Theory]
    [InlineData(TabAlignment.Right, false)]
    [InlineData(TabAlignment.Right, true)]
    [InlineData(TabAlignment.Center, false)]
    [InlineData(TabAlignment.Center, true)]
    public static void ANumberThatNeverSettlesCanBeLeftOutOfAShortenedText(TabAlignment alignment, bool count)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 9, PageSetup = new PageSetup { Size = new PageSize(400, 280), Margins = new Margins(60, 30, 60, 30) } };
        var s = doc.AddSection();
        (s.PageNumberFormat, s.FirstPageNumber) = ("A", 779);
        s.Header.AddParagraph("Hn0 [").AddPageNumber().AddText("|").AddPageCount().AddText("|1|8]");
        var p = s.AddParagraph(new string('i', 85) + "\t");
        p.TabStops.Add(new TabStop(alignment == TabAlignment.Right ? 340 : 330, alignment));
        (count ? p.AddPageCount() : p.AddPageReference("there")).AddText("\nmore\nand more");
        p.MaxLines = 1;
        s.AddTableOfContents();
        s.AddHeading("Headm0x0e");
        s.AddPageBreak();
        s.AddHeading("Headm0x1e").Bookmark = "there";
        var t = doc.AddSection();
        (t.PageNumberFormat, t.FirstPageNumber) = ("1", 1);
        for (int i = 0; i < 4; i++)
        {
            if (i > 0) t.AddPageBreak();
            t.AddHeading("Head" + i);
        }
        int passes = 0;
        doc.PassStarts = _ => passes++;
        var texts = PageContent.OfAll(TestOutput.Record(doc.ToArray()))[0].Texts;
        Equal(10, passes, "passes: the numbers settled");
        double y = texts.Single(text => text.Value.StartsWith("iiii")).Y;
        Equal(new string('i', 85) + "…", string.Concat(texts.Where(text => Math.Abs(text.Y - y) < 0.1).OrderBy(text => text.X).Select(text => text.Value)).Replace(" ", ""));
    }
}

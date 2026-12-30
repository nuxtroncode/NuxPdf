using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Documents with text from right to left (NUXPDF-248): where it stands on the page, and in which order it is read by the tags. BidiTests has the order by itself.
/// As there, "A" stands for U+05D0, "B" for U+05D1 and so on, on the way in and on the way out.
/// </summary>
public static class RightToLeftLayoutTests
{
    private static string H(string text) => string.Concat(text.Select(c => c is >= 'A' and <= 'Z' ? (char)('\u05D0' + c - 'A') : c));
    private static string L(string text) => string.Concat(text.Select(c => c is >= '\u05D0' and <= '\u05E9' ? (char)('A' + c - '\u05D0') : c));

    /// <summary>In Cousine at 10 points each character is 6 points wide: a page has room for <paramref name="characters"/> of them between margins of 20 points.</summary>
    private static Document Page(string? language = "he", int characters = 40)
    {
        var doc = new Document { Font = PdfFontFamily.Cousine, FontSize = 10, Language = language };
        doc.AddSection().PageSetup = new PageSetup { Size = new PageSize(characters * 6 + 40.1, 600), Margins = new Margins(20) };
        return doc;
    }

    private static PageContent Drawn(Document doc) => PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()))[0];

    /// <summary>The lines as they are seen, each in the places of its characters, without the spaces at its right.</summary>
    private static string[] Seen(Document doc) => Seen(Drawn(doc));
    /// <summary>What the one drawing on a page has in it: that of a picture or of a field.</summary>
    private static PageContent Inside(byte[] pdf, Func<PdfStream, bool>? which = null)
    {
        var page = PdfDocument.Open(pdf).Pages[0];
        var form = page.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(value => value.Resolve()).OfType<PdfStream>().Single(which ?? (_ => true));
        page.Dictionary["Contents"] = new PdfRef(form);
        page.Dictionary["Resources"] = form.Dictionary.GetDict("Resources")!;
        return PageContent.Of(page);
    }

    private static string[] Seen(PageContent page, double left = 20) =>
        [.. page.Texts.GroupBy(text => Math.Round(text.Y)).OrderBy(line => line.Key).Select(line =>
        {
            var row = new StringBuilder(new string(' ', 200));
            foreach (var text in line)
                for (int i = 0; i < text.Value.Length; i++) if (text.Value[i] != ' ') row[(int)Math.Round((text.Starts[i] - left) / 6)] = text.Value[i];
            return L(row.ToString().TrimEnd());
        })];

    private static string[] Of(Action<Section> fill, string? language = "he", int characters = 40)
    {
        var doc = Page(language, characters);
        fill(doc.Sections[0]);
        return Seen(doc);
    }

    /// <summary>What is read by the tags, which are in the order of the text: the words in the order of their marked content.</summary>
    private static string Read(Document doc) =>
        L(string.Concat(Drawn(doc).Texts.Where(text => text.Mcid is not null).GroupBy(text => text.Mcid).OrderBy(part => part.Key)
            .Select(part => part.Any(text => text.Value.Any(c => c is >= '\u0590' and < '\u0600')) ? string.Concat(string.Concat(part.Select(text => text.Value)).Reverse()) : string.Concat(part.Select(text => text.Value)))));

    // ---- which side ------------------------------------------------------------------------------

    [Theory]
    [InlineData("he", null, "AB cd", 35, "cd BA")]
    [InlineData("he-IL", null, "AB cd", 35, "cd BA")]
    [InlineData("yi", null, "AB cd", 35, "cd BA")]
    [InlineData("he_IL.UTF-8", null, "AB cd", 35, "cd BA")]
    [InlineData("az-Arab", null, "AB cd", 35, "cd BA")]        // the script goes before the language
    [InlineData("he-Latn", null, "AB cd", 0, "BA cd")]
    [InlineData("en", true, "AB cd", 35, "cd BA")]             // the property goes before both
    [InlineData("he", false, "AB cd", 0, "BA cd")]
    [InlineData("en", null, "AB cd EF", 0, "FE cd BA")]        // nothing says it: the letters give the order, and the text stays at the left
    [InlineData("en", null, "ab CD ef", 0, "ab DC ef")]
    [InlineData(null, null, "AB cd EF", 0, "FE cd BA")]
    [InlineData("he", null, "f(x), version 1.0.", 22, "f(x), version 1.0.")] // Latin alone keeps its order
    [InlineData("he", null, "C# 14", 35, "C# 14")]
    [InlineData("he", null, "12.50", 35, "12.50")]
    [InlineData("he", null, "...", 37, "...")]
    public static void TheLanguageSaysWhereAParagraphBegins(string? language, bool? says, string text, int from, string seen)
    {
        var doc = Page(language);
        doc.RightToLeft = says;
        doc.Sections[0].AddParagraph(language == "he" && text.StartsWith('C') ? text : H(text));
        // Capitals of "C#" are Latin ones: they come out as they went in.
        Assert.Equal([new string(' ', from) + seen], Seen(doc));
    }

    [Fact]
    public static void AParagraphOfAnotherLanguageRunsAsThatDoes()
    {
        Assert.Equal(["cd BA"], Of(s => s.AddParagraph(H("AB cd")).Language = "he", "en").Select(line => line.Trim()));
        Assert.Equal([new string(' ', 35) + "cd BA"], Of(s => s.AddParagraph(H("AB cd")).Language = "he", "en"));
        Assert.Equal(["ab cd"], Of(s => s.AddParagraph("ab cd").Language = "en"));
    }

    [Theory]
    [InlineData(TextAlignment.Left, 0)]
    [InlineData(TextAlignment.Right, 35)]
    [InlineData(TextAlignment.Justify, 35)]
    public static void AnAlignmentThatIsSetIsASideOfThePaper(TextAlignment alignment, int from)
    {
        Assert.Equal([new string(' ', from) + "cd BA"], Of(s => s.AddParagraph(H("AB cd")).Alignment = alignment));
        var doc = Page();
        doc.Styles.Normal.Alignment = alignment;
        doc.Sections[0].AddParagraph(H("AB cd"));
        Assert.Equal([new string(' ', from) + "cd BA"], Seen(doc));
    }

    // ---- lines -----------------------------------------------------------------------------------

    [Fact]
    public static void LinesAreFilledInTheOrderOfReadingAndThenTurned()
    {
        Assert.Equal(["cd ef BA", "HG gh   ".TrimEnd()], Of(s => s.AddParagraph(H("AB cd ef gh GH")), characters: 8).Select(line => line.Trim()));
        // Every line begins at the right, and no space hangs there.
        Assert.Equal(["  CB A", "FED DE"], Of(s => s.AddParagraph(H("A BC ED DEF")), characters: 6));
        // A Latin sentence over two lines: its first words are in the first line.
        Assert.Equal(["one two BA", "  DC three"], Of(s => s.AddParagraph(H("AB one two three CD")), characters: 10));
        // A word that is divided at a soft hyphen has the hyphen where its line ends: at the left.
        Assert.Equal(["-CBA", "  ED"], Of(s => s.AddParagraph(H("ABC\u00ADDE")), characters: 4));
        Assert.Equal(["ab-", " cd"], Of(s => s.AddParagraph("ab\u00ADcd"), characters: 3));
    }

    [Fact]
    public static void AJustifiedLineReachesBothSidesAndTheLastOneTheRight()
    {
        var page = Drawn(With(s => s.AddParagraph(H("ABC DE FGH IJ")).Alignment = TextAlignment.Justify, 11));
        var first = page.Texts.Where(text => text.Y == page.Texts.Min(t => t.Y) && text.Value.Trim().Length > 0).ToList();
        Near(20, first.Min(text => text.X), "the left end:");
        Near(page.Width - 20, first.Max(text => text.Right), "the right end:");
        Near(page.Width - 20, page.Texts.Where(text => text.Y > first[0].Y).Max(text => text.Right), "the last line:");
    }

    /// <summary>A mark that changes the direction and shows nothing is a part of the line of its own, and a line can have many thousands of them.</summary>
    [Fact]
    public static void AParagraphOfMarksThatShowNothingTakesNoLongerThanOtherText()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (string language in new[] { "en", "he" })
            foreach (string marks in new[] { "\u200E\u200F", "\u200E\u200F\u061C", "\u2067\u2069\u200E" })
            {
                string text = "\u05D0" + string.Concat(Enumerable.Repeat(marks, 60_000 / marks.Length));
                With(s => s.AddParagraph(text), language: language).ToArray();
                With(s => { var table = s.AddTable(); table.AddColumn(100); table.AddRow(text); }, language: language).ToArray();
            }
        InTime(watch.Elapsed.TotalSeconds < 20, $"twelve texts of 60,000 marks took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    /// <summary>The space for those who read by the tags is there where a tab or the end of a line ends a word, however many marks that show nothing stand between.</summary>
    [Fact]
    public static void AWordEndsBeforeATabAlsoWithMarksBetween()
    {
        string Read(string text) => string.Concat(PageContent.OfAll(With(s => s.AddParagraph(text), language: "en").ToArray())[0].Texts.Select(run => run.Read));
        foreach (string marks in new[] { "", "\u200E\u200F\u200E\u200F" })
        {
            Assert.Contains("ab cd", Read("ab" + marks + "\t" + marks + "cd"));
            Assert.DoesNotContain("ab cd", Read("ab" + marks + "cd"));
            Assert.DoesNotContain("ab  cd", Read("ab" + marks + "\t" + marks + " cd"));
        }
    }

    /// <summary>The space at the end of a line is there for those who read by the tags. It lies within the line.</summary>
    [Fact]
    public static void NothingOfALineIsOutsideIt()
    {
        var page = Drawn(With(s => s.AddParagraph(H("ABCDE FGHIJ KLMNO")).Alignment = TextAlignment.Justify, 11));
        Assert.Contains(page.Texts, text => text.Value.Contains(' '));
        Assert.All(page.Texts, text => Assert.InRange(text.X, 19.99, page.Width - 19.99));
    }

    /// <summary>In a document from left to right the text of such a paragraph says itself where its order starts, after each line break again.</summary>
    [Fact]
    public static void RtfKeepsTheOrderOfAParagraphThatStaysAtTheLeft()
    {
        string Rtf(string? language, Action<Section> fill) => With(fill, language: language).ToRtf();
        string rtf = Rtf("en", s => { var p = s.AddParagraph(H("AB 12\nCD")); p.AddLineBreak(); p.AddText(H("EF")); });
        Assert.Equal(3, rtf.Split("\\u8235?").Length - 1);
        Assert.Matches(@"\\line \\u8235\?\\u1490\?", rtf);
        Assert.Matches(@"\\u8207\?\\u8236\?\}\\par", rtf);
        Assert.DoesNotContain("\\rtlpar", rtf);
        Assert.DoesNotContain("\\u8235?", Rtf("en", s => s.AddParagraph("Latin with one " + H("A"))));
        Assert.DoesNotContain("\\u8235?", Rtf("he", s => s.AddParagraph(H("AB 12"))));
        Assert.Contains("\\u8235?", Rtf("he", s => s.AddParagraph(H("AB")).AddFootnote(H("CD"))));
        Assert.DoesNotContain("\\u8235?", Rtf("he", s => s.AddParagraph(H("AB")).AddFootnote("cd")));
        Assert.DoesNotContain("\\ltrch", Rtf("en", s => s.AddParagraph("ab").AddFootnote("cd")));
    }

    private static Document With(Action<Section> fill, int characters = 40, string? language = "he") { var doc = Page(language, characters); fill(doc.Sections[0]); return doc; }

    [Fact]
    public static void IndentsTabsAndShortenedTextCountFromTheRight()
    {
        Assert.Equal(["   BA"], Of(s => { var p = s.AddParagraph(H("AB")); p.LeftIndent = 30; }, characters: 10));
        Assert.Equal(["A   ", "  CB"], Of(s => { var p = s.AddParagraph(H("A BC")); p.FirstLineIndent = 18; }, characters: 4).Select(line => line.PadRight(4)));
        Assert.Equal(["12.50............BA"], Of(s => { var p = s.AddParagraph(H("AB")); p.AddTab(); p.AddText("12.50"); p.TabStops.Add(TabStop.RightEdge(TabLeader.Dots)); }, characters: 19).Select(line => line.Replace(" ", ".")));
        // A tab divides the line, so that the Latin word before it and the one after it are no text of their own.
        Assert.Equal(["ef......cd.BA"], Of(s => { var p = s.AddParagraph(H("AB cd")); p.AddTab(); p.AddText("ef"); p.TabStops.Add(TabStop.RightEdge()); }, characters: 13).Select(line => line.Replace(' ', '.')));
        Assert.Equal(["\u2026DC BA"], Of(s => s.AddParagraph(H("AB CD EFGHI JKLM")).MaxLines = 1, characters: 6));
    }

    [Fact]
    public static void PartsWithALookOfTheirOwnGoWithTheirText()
    {
        var doc = With(s => { var p = s.AddParagraph(H("AB ")); p.AddLink(H("CD ef"), "https://example.com"); p.AddText(" "); p.AddText(H("GH"), new TextStyle { Underline = true, Highlight = PdfColor.FromGray(0.9) }); });
        Assert.Equal([new string(' ', 29) + "HG ef DC BA"], Seen(doc));
        var page = Drawn(doc);
        Near(20.1 + 29 * 6 - 0.01, page.Fills[0].Area.X, "the marking:"); Near(12, page.Fills[0].Area.Width, "its width:");
        Assert.Contains(page.Lines, line => Math.Abs(line.X1 - (20 + 29 * 6)) < 0.2 && Math.Abs(line.X2 - (20 + 31 * 6)) < 0.2);
        // The areas of the link are where its words are.
        var links = PdfDocument.Open(doc.Render().ToArray()).Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => ((PdfDictionary)item.Resolve()).GetArray("Rect")!).ToList();
        Near(20.1 + 32 * 6, links.Min(rect => rect.Number(0)), "from:"); Near(20.1 + 37 * 6, links.Max(rect => rect.Number(2)), "to:");
    }

    /// <summary>"code()" beside Hebrew keeps its brackets behind it, and a block of code runs from left to right.</summary>
    [Fact]
    public static void CodeKeepsItsOrder()
    {
        Assert.Equal(["f(x) BA"], Of(s => s.AddMarkdown(H("AB") + " `f(x)`"), characters: 20).Select(line => line.Trim()));
        Assert.Equal(["DC f() BA"], Of(s => s.AddMarkdown(H("AB") + " `f()` " + H("CD")), characters: 20).Select(line => line.Trim()));
        var page = Drawn(With(s => s.AddMarkdown("```\nx = f(1);\n```")));
        True(page.Texts[0].X < 40, "code begins at the left");
    }

    // ---- blocks ----------------------------------------------------------------------------------

    [Fact]
    public static void ListsHaveTheirMarkersAtTheRight()
    {
        var page = Drawn(With(s => { s.AddBullet(H("AB")); s.AddNumbered(2, H("CD")); s.AddBullet(H("EF"), 1); }));
        double right = page.Width - 20;
        var bullets = page.Texts.Where(text => text.Value.Contains('\u2022')).ToList();
        True(bullets[0].X > right - 18, $"the bullet at {bullets[0].X}");
        foreach (string item in new[] { "BA", "DC", "FE" }) True(page.Texts.Exists(text => L(text.Shown).Trim() == item && text.X < right - 12), item);
        True(bullets[1].X < bullets[0].X, "the deeper one is further to the left");
        Assert.Contains(page.Texts, text => text.Value.Trim() == "2." || text.Value.Trim() == ".");
    }

    [Theory]
    [InlineData(null, "      C B  A")]
    [InlineData(false, "A  B C")]
    public static void ATableHasItsFirstColumnAtTheRight(bool? says, string seen)
    {
        var doc = With(s =>
        {
            var t = s.AddTable();
            t.RightToLeft = says;
            t.CellPadding = 0;
            t.AddColumn(12); t.AddColumn(18, TextAlignment.Center); t.AddColumn(42);
            t.AddRow(H("A"), H("B"), H("C"));
        }, 12);
        Assert.Equal([seen], Seen(doc));
        // The tags have the cells in the order of the columns either way.
        Equal("ABC", Read(doc).Replace(" ", ""), "read:");
    }

    [Fact]
    public static void AColumnKeepsTheSideThatWasSet()
    {
        string Row(Action<Table> columns) => Of(s => { var t = s.AddTable(); t.CellPadding = 0; columns(t); t.AddRow("1", "2"); }, characters: 10)[0];
        Equal("    2    1", Row(t => { t.AddColumn(30); t.AddColumn(30); }), "nothing said:");
        Equal("2        1", Row(t => { t.AddColumn(30); t.AddColumn(30, TextAlignment.Left); }), "left as a parameter:");
        Equal("2        1", Row(t => { t.AddColumn(30); t.AddColumn(30).Alignment = TextAlignment.Left; }), "set to left:");
        Equal("    2    1", Row(t => { t.AddColumn(30); t.AddColumn(30, TextAlignment.Right); }), "right:");
    }

    [Fact]
    public static void BordersIndentsAndSpansTurnWithTheTable()
    {
        var page = Drawn(With(s =>
        {
            var t = s.AddTable();
            t.CellPadding = 0;
            t.Border = null;
            t.AddColumn(60); t.AddColumn(30); t.AddColumn(30);
            var row = t.AddRow();
            row.AddCell(H("AB"), columnSpan: 2).Borders = new Borders { Left = new PdfPen(PdfColor.Black, 2) };
            row.AddCell("1");
        }, 20));
        double right = page.Width - 20;
        Assert.Equal(["1", "BA"], page.Texts.OrderBy(text => text.X).Select(text => L(text.Shown)).ToArray());
        Near(right - 12, page.Texts.Single(text => text.Shown != "1").X, "the first cell begins at the right:");
        // The left border of a cell is where its text begins, as the indent of a paragraph is.
        Near(right, Assert.Single(page.Lines, line => line.IsVertical).X1, "the border:");
    }

    [Fact]
    public static void TextColumnsBoxesNotesAndPicturesBeginAtTheRight()
    {
        var page = Drawn(With(s =>
        {
            var columns = s.AddColumns(2);
            columns.AddParagraph(H("AB")); columns.AddColumnBreak(); columns.AddParagraph(H("CD"));
        }));
        True(X(page, "AB") > page.Width / 2 && X(page, "CD") < page.Width / 2, "the columns");

        page = Drawn(With(s => { var side = s.AddSideBySide(); side.AddBox(60).AddParagraph(H("AB")); side.AddBox().AddParagraph(H("CD")); }));
        True(X(page, "AB") > X(page, "CD"), "the boxes");

        page = Drawn(With(s => s.AddParagraph(H("AB")).AddFootnote(H("CD"))));
        double right = page.Width - 20;
        Near(right, Assert.Single(page.Lines, line => line.IsHorizontal).X2, "the line above the notes:");
        True(X(page, "CD") > page.Width / 2, "the note");

        page = Drawn(With(s => { s.AddImage(PdfImage.FromFile(Asset("graykey-13x9.png")), 30); s.AddImage(PdfImage.FromFile(Asset("graykey-13x9.png")), 30).Alignment = TextAlignment.Left; }));
        Near(right - 30, page.Pictures[0].Area.X, "a picture:"); Near(20, page.Pictures[1].Area.X, "one that is set to the left:");

        static double X(PageContent page, string word) => page.Texts.First(text => L(text.Shown).Trim() == string.Concat(word.Reverse())).X;
    }

    [Fact]
    public static void HeadersWithPageNumbersAreInTheOrderToo()
    {
        var doc = With(s =>
        {
            var p = s.Header.AddParagraph(H("AB "));
            p.AddPageNumber(); p.AddText(H(" CD ")); p.AddPageCount();
            s.AddParagraph(H("E"));
        });
        Assert.Equal(new string(' ', 31) + "1 DC 1 BA", Seen(doc)[0]);
    }

    /// <summary>The report on the layout, which also says what is lost beyond the edge of the paper, has the places that are seen.</summary>
    [Fact]
    public static void TheReportHasThePlacesThatAreSeen()
    {
        var doc = With(s => { s.AddParagraph(H("AB cd")); s.AddBullet(H("AB")); s.AddParagraph("ab").Alignment = TextAlignment.Left; });
        var boxes = doc.GetLayout().Boxes;
        double right = 260.1;
        Near(right - 30, boxes[0].Bounds.X, "a paragraph:"); Near(30, boxes[0].Bounds.Width, "its width:");
        Near(right - 30, boxes[1].Bounds.X, "a list item begins with its text at the left:");
        True(boxes[1].Bounds.Right <= right + 0.01 && boxes[1].Bounds.Right > right - 18, "and ends with its marker");
        Near(20, boxes[2].Bounds.X, "one that is set to the left:");
        Equal(H("AB cd"), boxes[0].Text, "its text in the order it is read in:");

        // Out over the right edge of the paper, and not over the left one.
        foreach (var (indent, off) in new[] { (180, false), (-60, true) })
        {
            var frame = With(s => s.AddTextFrame(0, 0, 240).AddParagraph(H("ABCD EFGH")).LeftIndent = indent);
            var warnings = frame.GetLayout().Warnings;
            Equal(off ? 1 : 0, warnings.Count, $"indent {indent}, warnings:");
            if (off) Assert.Contains("the right edge", warnings[0].Message);
        }
    }

    [Fact]
    public static void AContentsListHasItsPageNumbersAtTheLeft()
    {
        var doc = With(s =>
        {
            s.AddTableOfContents();
            for (int i = 0; i < 12; i++) { s.AddPageBreak(); s.AddHeading(H("AB CD")); s.AddParagraph(H("EF")); }
        });
        var texts = Drawn(doc).Texts;
        var lines = texts.GroupBy(text => Math.Round(text.Y)).Select(line => line.OrderBy(text => text.X).ToList()).Where(line => line.Count > 2).ToList();
        Equal(12, lines.Count, "entries:");
        for (int i = 0; i < 12; i++)
        {
            Equal($"{i + 2}", string.Concat(lines[i].Select(text => text.Value)).TrimStart().Split('.', ' ')[0], $"entry {i + 1} begins at the left with its page:");
            Near(20, lines[i][0].X, "at the edge:");
            Equal("DC BA", L(string.Concat(lines[i].Select(text => text.Value)))[^5..], "and has its text at the right:");
        }
    }

    /// <summary>A number that is only known when the page is made: the line is written again and turned again.</summary>
    [Fact]
    public static void APageNumberInTheTextIsThatOfItsPage()
    {
        var doc = With(s => { for (int i = 0; i < 11; i++) { if (i > 0) s.AddPageBreak(); s.AddParagraph(H("AB ")).AddPageNumber().AddText(H(" CD")); } });
        var pages = PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()));
        Assert.Equal(new string(' ', 33) + "DC 9 BA", Assert.Single(Seen(pages[8])));
        Assert.Equal(new string(' ', 32) + "DC 11 BA", Assert.Single(Seen(pages[10])));
    }

    [Fact]
    public static void AFileFromRightToLeftSaysSo()
    {
        var pdf = PdfDocument.Open(With(s => s.AddParagraph(H("AB"))).Render().ToArray());
        Equal("R2L", pdf.Catalog.GetDict("ViewerPreferences")!.GetName("Direction"));
        var root = (PdfDictionary)pdf.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0].Resolve();
        Equal("RlTb", root.GetDict("A")!.GetName("WritingMode"));
        pdf = PdfDocument.Open(With(s => s.AddParagraph("ab"), language: "en").Render().ToArray());
        Assert.Null(pdf.Catalog.GetDict("ViewerPreferences")!.GetName("Direction"));
    }

    // ---- order of reading ------------------------------------------------------------------------

    [Theory]
    [InlineData("AB cd EF")]
    [InlineData("ab CD ef 12 GH")]
    [InlineData("AB 1,250.00 cd (EF)")]
    [InlineData("AB CD EF")]
    public static void TheTagsHaveTheOrderOfTheText(string text)
    {
        foreach (string language in new[] { "he", "en" }) Equal(text, Mirrored(Read(With(s => s.AddParagraph(H(text)), language: language))).TrimEnd(), language + ":");
        // A bracket in a part from right to left is on the page as it is seen there.
        static string Mirrored(string read) => read.Contains(")EF(") ? read.Replace(")EF(", "(EF)") : read;
    }

    /// <summary>What takes the text out of a page without the tags finds the parts of a line from the left, each letter once and none from /ActualText.</summary>
    [Fact]
    public static void TheContentHasTheOrderThatIsSeen()
    {
        var page = Drawn(With(s => s.AddParagraph(H("AB cd EF gh"))));
        Equal("gh FE cd BA", L(string.Concat(page.Texts.Select(text => text.Value))).Trim(), "the content:");
        Assert.All(page.Texts, text => Assert.Null(text.ActualText));
        Assert.Contains("/ReversedChars BMC", ContentOf(PdfDocument.Open(With(s => s.AddParagraph(H("AB"))).Render().ToArray()).Pages[0]));
    }

    // ---- drawn text ------------------------------------------------------------------------------

    [Fact]
    public static void DrawnTextTakesTheSameRoomAndIsPutInOrder()
    {
        var font = new PdfFont(PdfFontFamily.Cousine.Regular, 10);
        string Drawn(string text, Action<PdfGraphics, string>? draw = null)
        {
            var doc = new PdfDocument();
            (draw ?? ((g, given) => g.DrawString(given, font, PdfColor.Black, 20, 50)))(doc.AddPage(PageSize.A5).Graphics, H(text));
            Assert.Empty(doc.Warnings);
            return Assert.Single(Seen(PageContent.OfAll(TestOutput.Record(doc.ToArray()))[0]));
        }
        Equal("cd BA", Drawn("cd AB"), "more letters from the left or as many:");
        Equal("cd CBA", Drawn("ABC cd"), "more from the right:");
        Equal("(12) CBA", Drawn("ABC (12)"), "a bracket:");
        Equal("FE cd BA", Drawn("AB cd EF", (g, text) => g.DrawText(text, font, PdfColor.Black, new PdfRect(20, 40, 200, 100))), "DrawText:");
        Equal("AB", Drawn("\u202DAB\u202C"), "kept as it is:");
        Near(30, font.MeasureWidth(H("AB cd")), "measured:");
    }

    [Fact]
    public static void TextOfAPictureRunsAsItSays()
    {
        // The letters from the left, and where they begin and end in units of the picture.
        (string Seen, int From, int To) Text(string attributes, string text)
        {
            var doc = new PdfDocument();
            doc.AddPage(PageSize.A5).Graphics.DrawImage(PdfImage.FromBytes(Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' width='240' height='20'><text y='12' font-size='10' font-family='monospace' {attributes}>{text}</text></svg>")), 20, 20, 240);
            var letters = Inside(TestOutput.Record(doc.ToArray())).Texts.SelectMany(run => run.Value.Select((c, i) => (c, run.Starts[i], run.Size))).Where(one => one.c != ' ').OrderBy(one => one.Item2).ToList();
            double unit = letters[0].Size / 10;
            return (L(string.Concat(letters.Select(one => one.c))), (int)Math.Round(letters[0].Item2 / unit), (int)Math.Round(letters[^1].Item2 / unit) + 6);
        }
        Assert.Equal(("BAcd", 0, 30), Text("x='0'", H("AB cd")));                                             // as nothing is said, from the left
        Assert.Equal(("cdBA", 30, 60), Text("x='60' direction='rtl'", H("AB cd")));                           // it begins at x and goes to the left
        Assert.Equal(("cdBA", 30, 60), Text("x='30' direction='rtl' text-anchor='end'", H("AB cd")));         // it ends there
        Assert.Equal(("efBA", 30, 60), Text("x='60' direction='rtl'", H("AB <tspan fill='red'>ef</tspan>"))); // in two parts
        Assert.Equal(("cdBA", 30, 60), Text("x='45' direction='rtl' text-anchor='middle'", H("AB cd")));
    }

    // ---- form fields -----------------------------------------------------------------------------

    [Fact]
    public static void AFieldShowsHebrewInItsOrderAndFromTheRight()
    {
        var doc = FlattenForms.Form();
        doc.Form["name"].SetValue(H("ABC (12) cd"));
        doc.Form.Flatten();
        var text = Assert.Single(Inside(TestOutput.Record(doc.ToArray()), form => Encoding.Latin1.GetString(form.Decode()).Contains("NuxF", StringComparison.Ordinal)).Texts);
        Equal("cd (12) CBA", L(text.Value), "seen:");
        True(text.X > 50, $"it stands at the right, not at {text.X}");
    }

    /// <summary>A field with one box for each character has them in the boxes from the right, and a chart its title at the right.</summary>
    [Fact]
    public static void BoxesOfAFieldAndTheTitleOfAChartBeginAtTheRight()
    {
        var doc = FlattenForms.Form(("name", "Ff", new PdfNumber(FlattenForms.Comb)), ("name", "MaxLen", new PdfNumber(5)));
        doc.Form["name"].SetValue(H("ABC"));
        doc.Form.Flatten();
        var letters = Inside(TestOutput.Record(doc.ToArray()), form => Encoding.Latin1.GetString(form.Decode()).Contains("NuxF", StringComparison.Ordinal)).Texts.OrderBy(text => text.X).ToList();
        Equal("CBA", L(string.Concat(letters.Select(text => text.Value))), "in the boxes:");
        True(letters[0].X > FlattenForms.Name.Width * 2 / 5 - 1, $"the first two boxes are empty: {letters[0].X}");

        double Title(string language) => Drawn(With(s => s.AddBarChart(H("AB"), new[] { ("a", 1.0), ("b", 2.0) }, one => one.Item1, one => one.Item2), language: language)).Texts.First(text => text.Value.Contains('\u05D0')).X;
        Near(20, Title("en"), "English:");
        True(Title("he") > 240, "Hebrew");
    }

    [Fact]
    public static void NewFieldsStandAtTheRightInSuchADocument()
    {
        PdfForm Form(string language)
        {
            var doc = With(s => { s.AddParagraph(H("AB ")).AddTextField("t", 60); s.Add(new DropDown("d", ["a", H("B")])); }, language: language);
            return PdfDocument.Open(TestOutput.Record(doc.Render().ToArray())).Form;
        }
        Equal(2, Form("he")["t"].Dictionary.GetInt("Q"), "Hebrew:");
        Equal(0, Form("en")["t"].Dictionary.GetInt("Q"), "English:");
        Assert.False(Form("he")["d"].Dictionary.ContainsKey("Q"));
    }

    // ---- RTF -------------------------------------------------------------------------------------

    [Fact]
    public static void RtfSaysTheDirectionOfParagraphsRunsAndTables()
    {
        string rtf = With(s => { s.AddParagraph(H("AB")).AddBold(" cd"); s.AddTable().AddRow(H("A"), "1"); s.AddParagraph("ab."); }).ToRtf();
        Assert.Contains("\\adeflang1037", rtf);
        Assert.Contains("\\rtlpar\\qr", rtf);
        Assert.Contains("\\rtlch\\af", rtf);
        Assert.Contains("\\trowd\\trqr\\rtlrow", rtf);
        // A paragraph of Latin letters alone stands at the right and keeps its order.
        Assert.Contains("\\ltrpar\\qr", rtf);
        rtf = With(s => s.AddParagraph("ab"), language: "en").ToRtf();
        foreach (string word in new[] { "rtl", "ltr", "\\lin", "adeflang" }) Assert.DoesNotContain(word, rtf);
        // A word processor puts the sign of a number behind it, unless a mark is before it.
        rtf = With(s => s.AddParagraph(H("AB -5 CD 10-7"))).ToRtf();
        Assert.Contains("\\u8206?-5", rtf);
        Equal(1, rtf.Split("\\u8206").Length - 1, "marks:");
        // In an English document: the paragraph stays, and the run says how it is written.
        rtf = With(s => s.AddParagraph("ab " + H("CD")), language: "en").ToRtf();
        Assert.Contains("\\rtlch", rtf);
        Assert.DoesNotContain("\\rtlpar", rtf);
    }

    // ---- the mirror image ------------------------------------------------------------------------

    /// <summary>
    /// A document of Hebrew letters is the mirror image of the same document with Latin ones, where every letter is as wide as every other: each letter, line and
    /// marking is as far from the right edge of the paper as it is there from the left one.
    /// </summary>
    [Fact]
    public static void ADocumentIsTheMirrorImageOfItsLikeFromLeftToRight()
    {
        for (int seed = 0; seed < (LongRun.Quick ? 40 : 200); seed++)
        {
            var (left, right) = (PageContent.OfAll(Any(seed, false).Render().ToArray()), PageContent.OfAll(Any(seed, true).Render().ToArray()));
            Equal(left.Count, right.Count, $"seed {seed}, pages:");
            for (int k = 0; k < left.Count; k++)
            {
                double wide = left[k].Width;
                static string At(double x, double y, string what) => $"{Math.Round(y, 1):0000.0} {Math.Round(x, 0):0000} {what}";
                static IEnumerable<(double X, double Y, double Width, string What)> Of(PageContent page) =>
                    page.Texts.SelectMany(text => text.Value.Select((c, i) => (text.Starts[i], text.Y, text.Size * 0.6001, c is ' ' or '.' ? "" : "letter")).Where(one => one.Item4.Length > 0))
                        .Concat(page.Lines.Select(line => (line.X1, line.Y1, line.X2 - line.X1, "line"))).Concat(page.Fills.Select(fill => (fill.Area.X, fill.Area.Y, fill.Area.Width, "fill")));
                var expected = Of(left[k]).Select(one => (one.X, one.Y, one.What)).Order().ToList();
                var actual = Of(right[k]).Select(one => (X: wide - one.X - one.Width, one.Y, one.What)).Order().ToList();
                // The dots of leaders stand beneath those of other lines, from the left edge in both.
                // The rounding of the places in the file is in both, so they are compared as sets of places a little apart.
                var there = actual.Select(one => At(one.X, one.Y, one.What)).ToHashSet();
                foreach (var one in expected)
                    True(new[] { -1, -0.5, 0, 0.5, 1 }.Any(x => new[] { -0.1, 0, 0.1 }.Any(y => there.Contains(At(one.X + x, one.Y + y, one.What)))), $"seed {seed}, page {k + 1}: {one} has nothing in its place");
                Equal(expected.Count, actual.Count, $"seed {seed}, page {k + 1}, things on it:");
            }
        }
    }

    private static Document Any(int seed, bool turned)
    {
        var r = new Random(seed);
        var doc = new Document { Font = PdfFontFamily.Cousine, FontSize = 10, Language = turned ? "he" : "en" };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(420, 500), Margins = new Margins(30) };
        section.Header.AddParagraph(Words(3)).AddTab().AddText(Words(1));
        for (int i = 2 + r.Next(8); i > 0; i--) Block(section, 0);
        return doc;

        string Words(int most) => string.Join(" ", Enumerable.Range(0, 1 + r.Next(most)).Select(_ => new string(turned ? '\u05D0' : 'x', 1 + r.Next(9)) + (r.Next(6) == 0 ? "," : "")));
        TextAlignment Side(TextAlignment side) => !turned ? side : side switch { TextAlignment.Left => TextAlignment.Right, TextAlignment.Right => TextAlignment.Left, _ => side };

        void Block(BlockContainer to, int depth)
        {
            switch (r.Next(depth == 0 ? 8 : 4))
            {
                case 0 or 1:
                    var p = to.AddParagraph(Words(30));
                    if (r.Next(2) == 0) p.AddText(" " + Words(6), new TextStyle { Underline = r.Next(2) == 0, Highlight = r.Next(2) == 0 ? PdfColor.LightGray : null, Strikethrough = r.Next(2) == 0, FontSize = r.Next(3) == 0 ? 14 : null });
                    // A paragraph that is set to the left in a cell has the alignment of its column, in any document.
                    if (r.Next(2) == 0) p.Alignment = depth > 0 ? r.Next(2) == 0 ? TextAlignment.Center : TextAlignment.Justify : Side((TextAlignment)r.Next(4));
                    if (r.Next(3) == 0) p.LeftIndent = r.Next(60);
                    if (r.Next(4) == 0) p.RightIndent = r.Next(60);
                    if (r.Next(3) == 0) p.FirstLineIndent = r.Next(30);
                    if (r.Next(4) == 0) p.Borders = new Borders { Left = new PdfPen(PdfColor.Red, 2), Bottom = new PdfPen(PdfColor.Black, 1) };
                    if (r.Next(5) == 0) p.MaxLines = 1 + r.Next(2);
                    if (depth == 0 && r.Next(4) == 0) p.AddFootnote(Words(8));
                    break;
                case 2: to.AddBullet(Words(20), r.Next(3)); break;
                case 3:
                    var tabbed = to.AddParagraph(Words(2)).AddTab().AddText(Words(1));
                    tabbed.TabStops.Add(r.Next(3) switch { 0 => TabStop.RightEdge(TabLeader.Dots), 1 => TabStop.RightEdge(), _ => new TabStop(150, TabAlignment.Center) });
                    break;
                case 4 or 5:
                    var table = to.AddTable();
                    int columns = 1 + r.Next(4);
                    for (int c = 0; c < columns; c++) table.AddColumn(r.Next(2) == 0 ? 40 + r.Next(50) : null, r.Next(3) == 0 ? TextAlignment.Center : null);
                    for (int k = 1 + r.Next(4); k > 0; k--)
                    {
                        var row = table.AddRow();
                        for (int c = 0; c < columns;)
                        {
                            int span = 1 + r.Next(columns - c);
                            var cell = row.AddCell(Words(5), columnSpan: span);
                            if (r.Next(4) == 0) cell.Background = PdfColor.LightGray;
                            if (r.Next(4) == 0) cell.Borders = new Borders { Left = new PdfPen(PdfColor.Red, 2) };
                            if (r.Next(4) == 0) Block(cell, 1);
                            c += span;
                        }
                    }
                    break;
                case 6:
                    var text = section.AddColumns(2 + r.Next(2));
                    for (int k = 1 + r.Next(3); k > 0; k--) Block(text, 1);
                    break;
                default:
                    var side = section.AddSideBySide();
                    for (int k = 2 + r.Next(2); k > 0; k--) Block(side.AddBox(r.Next(2) == 0 ? 60 + r.Next(40) : null), 1);
                    break;
            }
        }
    }
}

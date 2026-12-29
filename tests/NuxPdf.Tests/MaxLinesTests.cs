using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>Text that ends with "…" after the most lines it may have (NUXPDF-240).</summary>
public static class MaxLinesTests
{
    private const double Left = 50, Room = 200;
    private static readonly PdfFont Plain = new(PdfFontFamily.Arimo.Regular, 11);

    /// <summary>A document with text of the given width, and the paragraph in it.</summary>
    private static (Document Doc, Paragraph Text) Made(string text, int? most, double room = Room)
    {
        var doc = new Document { Language = "en" };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(room + 2 * Left, 2000), Margins = new Margins(Left) };
        var p = section.AddParagraph(text);
        p.MaxLines = most;
        return (doc, p);
    }

    private static PageContent Page(Document doc) => PageContent.Of(RoundTrip(doc.Render()).Pages[0]);

    /// <summary>The lines of a page as they are seen, or as a reader of the file is told them.</summary>
    private static List<string> Lines(PageContent page, bool told = false) => page.Texts.GroupBy(run => Math.Round(run.Y, 1)).OrderBy(line => line.Key)
        .Select(line => string.Concat(line.Select(run => told ? run.ActualText ?? run.Value : run.Value)).TrimEnd()).ToList();

    private static string Seen(Document doc) => string.Join(" | ", Lines(Page(doc)));
    private static string Told(Document doc) => string.Join(" ", string.Join(" ", Lines(Page(doc), told: true)).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static LayoutWarning Shortened(Document doc) => Assert.Single(doc.Warnings, warning => warning.Kind == LayoutWarningKind.TextShortened);

    private const string Words = "A table of solid oak with room for eight people, oiled twice by hand and delivered with its legs apart";

    // ---- where it ends ----

    [Fact]
    public static void TheLastLineEndsWithTheLastWholeWordThatHasRoomWithIt()
    {
        var (plain, _) = Made(Words, null);
        var all = Lines(Page(plain));
        Equal(3, all.Count, "lines of the whole text:");
        var (doc, p) = Made(Words, 2);
        var page = Page(doc);
        var lines = Lines(page);
        Equal(2, lines.Count, "lines:");
        Equal(all[0], lines[0], "the first line is as it was");
        True(lines[1].EndsWith('…') && all[1].StartsWith(lines[1][..^1]), $"the second line is \"{lines[1]}\"");
        string next = (all[1] + " " + all[2])[(lines[1].Length - 1)..].TrimStart().Split(' ')[0];
        True(page.Texts[^1].Right <= Left + Room + 0.01, "it is in the room of the text");
        True(Plain.MeasureWidth(lines[1][..^1] + " " + next + "…") > Room, $"the word \"{next}\" would have had no room");
        var warning = Shortened(doc);
        True(ReferenceEquals(p, warning.Source), "the source of the warning");
        Equal(1, warning.PageNumber);
        Assert.StartsWith("The text on page 1 that begins \"A table of solid oak", warning.Message);
        Assert.Contains("MaxLines", warning.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(3)]
    [InlineData(int.MaxValue)]
    public static void TextThatHasNoMoreLinesIsTheSameToTheByte(int? most)
    {
        static byte[] Bytes(Document doc) { var pdf = doc.Render(); pdf.Reproducible = true; return pdf.ToArray(); }
        var (doc, _) = Made(Words, most);
        Assert.Equal(Bytes(Made(Words, null).Doc), Bytes(doc));
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData("Oak, oiled\nand more", 1, "Oak, oiled…")]
    [InlineData("Oak, oiled,\nand more", 1, "Oak, oiled…")]
    [InlineData("Oak – \nand more", 1, "Oak…")]
    [InlineData("Oak (\nand more", 1, "Oak…")]
    [InlineData("Oak.\nand more", 1, "Oak.…")]
    [InlineData("one\n\nthree", 2, "one | …")]
    [InlineData("one\n\nthree", 1, "one…")]
    [InlineData("one\n \n", 1, "one")]        // nothing that shows is left out
    [InlineData("In 2027\n30 pieces", 1, "In…")] // "2027 30" could be one number
    [InlineData("Up to 12\npieces", 1, "Up to 12…")]
    [InlineData("a 1,250\n00 b", 1, "a…")]
    [InlineData("Up to 12 -\nor more", 1, "Up to 12…")]
    [InlineData("a\tb\nc", 1, "a b…")]
    [InlineData("a\t\nc", 1, "a…")]
    public static void NothingThatJoinsStandsBeforeItAndANumberIsWhole(string text, int most, string expected)
    {
        var (doc, _) = Made(text, most);
        Equal(expected, Seen(doc));
        Equal(expected.Contains('…') ? 1 : 0, doc.Warnings.Count, "warnings:");
        Equal(string.Join(" ", text.Split([' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)), Told(doc), "what a reader is told");
    }

    [Fact]
    public static void OneLongWordIsCutAndALongNumberIsNot()
    {
        string word = string.Concat(Enumerable.Repeat("Donaudampfschiff", 6));
        var (doc, _) = Made(word, 1);
        string seen = Seen(doc);
        True(seen.Length > 20 && seen[^1] == '…' && word.StartsWith(seen[..^1]), seen);
        True(Plain.MeasureWidth(seen) <= Room && Plain.MeasureWidth(word[..seen.Length] + "…") > Room, "as much of it as there is room for");
        Equal(word, Told(doc).Replace(" ", ""));

        Equal("…", Seen(Made(string.Concat(Enumerable.Repeat("1234567890", 8)), 1).Doc));
        Equal("…", Seen(Made("1,250,000 pieces", 1, room: 40).Doc));
        Equal("€…", Seen(Made("€1,250,000 pieces", 1, room: 40).Doc));
        // Never between a letter and its accent, nor inside a character of two halves.
        foreach (string unit in new[] { "x\u0301", "\U0001D400" })
            for (int room = 60; room < 80; room++)
            {
                var (spaced, p) = Made(string.Concat(Enumerable.Repeat(unit, 60)), 1, room);
                p.TextStyle.LetterSpacing = 3; // behind the accent too
                var end = Page(spaced).Texts[^1];
                Equal("…", end.Value);
                Assert.StartsWith(unit, end.ActualText);
            }
        // No room for anything: it still ends, with the "…" alone.
        Equal("…", Seen(Made("Oak table", 1, room: 1).Doc));
    }

    [Theory]
    [InlineData("2027-06-30")]
    [InlineData("30.06.2027")]
    [InlineData("30/06/2027")]
    [InlineData("10:30:15")]
    [InlineData("1.250.000,00")]
    [InlineData("555-1234-5678")]
    [InlineData("555\u20111234\u20115678")]
    [InlineData("0664 123 45 67")]
    public static void ADateOrATelephoneNumberIsNotCutEither(string number)
    {
        foreach (string before in new[] { "", "Reply by " })
            for (int room = 20; room < 160; room += 2)
            {
                string seen = Seen(Made(before + number + " to all of us", 1, room).Doc);
                True(!seen.Any(char.IsAsciiDigit) || seen.StartsWith(before + number), $"in {room} points: {seen}");
            }
    }

    [Fact]
    public static void AHyphenAtTheEndOfTheLineGoes()
    {
        var (doc, _) = Made("Donau\u00ADdampf\u00ADschiff", 1, room: 50);
        Equal("Donau…", Seen(doc));
        Equal("Donau\u00ADdampf\u00ADschiff", Told(doc));
    }

    // ---- how it looks ----

    [Fact]
    public static void ItLooksLikeTheWordsBeforeItAndIsNoPartOfTheirLink()
    {
        var (doc, p) = Made("", 1);
        p.AddText("Oak ").AddLink("our long page about tables of oak and other wood", "https://example.com/", new TextStyle { Bold = true, Color = PdfColor.Red, Size = 14 });
        var page = Page(doc);
        var end = page.Texts[^1];
        Equal("…", end.Value);
        Equal(PdfColor.Red, end.Color);
        Equal(14.0, end.Size);
        Assert.Contains("Bold", end.Font);
        var annotation = (PdfDictionary)doc.Render().Pages[0].Dictionary.GetArray("Annots")!.Items.Single().Resolve();
        Near(end.X, annotation.GetArray("Rect")!.Number(2), "the link ends where it starts");
    }

    [Fact]
    public static void TheSpacesOfAJustifiedLineAreAsWideAsEver()
    {
        var (doc, p) = Made(Words, 2);
        p.Alignment = TextAlignment.Justify;
        var (left, _) = Made(Words, 2);
        var (justified, plain) = (Page(doc).Texts, Page(left).Texts);
        True(justified[0].Right > Left + Room - 0.01, "the first line is full");
        Equal(Lines(Page(left))[1], Lines(Page(doc))[1]);
        Near(plain[^1].X, justified[^1].X, "the \"…\"");
    }

    [Theory]
    [InlineData(TextAlignment.Right, 1.0)]
    [InlineData(TextAlignment.Center, 0.5)]
    public static void TheLineIsAlignedWithIt(TextAlignment alignment, double share)
    {
        var (doc, p) = Made(Words, 1);
        p.Alignment = alignment;
        var line = Page(doc).Texts;
        Near(Left + share * (Room - (line[^1].Right - line[0].X)), line[0].X, "the start of the line");
    }

    [Fact]
    public static void AFontWithoutItGetsThreeDots()
    {
        var (doc, p) = Made("", 1);
        var letters = string.Concat(Words.Distinct()) + ".";
        p.TextStyle.Font = new PdfFontFamily(PdfFontFace.FromBytes(TestFonts.WithCharacters(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "Test Bare", letters, "Regular")));
        p.AddText(Words);
        Assert.EndsWith("...", Seen(doc));
        Shortened(doc);
    }

    [Fact]
    public static void AfterRaisedLettersItStandsOnTheLineInTheSizeOfTheText()
    {
        var (doc, p) = Made("Room for 12 m", 1);
        p.AddText("2", new TextStyle { Superscript = true }).AddLineBreak().AddText("and more");
        var texts = Page(doc).Texts;
        Equal("Room for 12 m2…", string.Concat(texts.Select(run => run.Value)));
        Equal((texts[0].Y, texts[0].Size), (texts[^1].Y, texts[^1].Size));
    }

    [Fact]
    public static void BehindATabItIsPartOfTheTextThatEndsThere()
    {
        var (doc, p) = Made("Oak\t990.00 EUR\nand more", 1);
        p.TabStops.Add(TabStop.RightEdge());
        var texts = Page(doc).Texts;
        Equal("…", texts[^1].Value);
        Near(Left + Room, texts[^1].Right, "the right edge of the text");
        Near(texts[^2].Right, texts[^1].X, "right after the word");
    }

    [Fact]
    public static void AMarkerThatHasALineToItselfIsNoLineOfTheText()
    {
        string word = "Donaudampfschiffe";
        var (doc, _) = Made("", null, room: Plain.MeasureWidth(word) + 25);
        var item = doc.Sections[0].AddNumbered(1_000_000_000, word + " and more of them");
        var whole = Lines(Page(doc));
        Equal("1000000000.", whole[0]);
        item.MaxLines = 1;
        var lines = Lines(Page(doc));
        Equal(2, lines.Count, "lines with that of the marker:");
        Assert.StartsWith("Donau", lines[1]);
        Assert.EndsWith("…", lines[1]);
        // As many lines as it may have.
        item.MaxLines = whole.Count - 1;
        Equal(string.Join("|", whole), string.Join("|", Lines(Page(doc))));
    }

    // ---- what is left out ----

    [Fact]
    public static void NoFootnoteIsLost()
    {
        var (doc, p) = Made("", 1);
        p.AddText("Oak").AddFootnote("From Austria.").AddText(" table for eight people, oiled by hand").AddFootnote("Twice.").AddText(" and more").AddFootnote("Ask us.").AddFootnote("Or write.");
        var page = Page(doc);
        var line = page.Texts.Where(run => Math.Abs(run.Y - page.Texts[0].Y) < 6).ToList();
        string seen = string.Concat(line.Select(run => run.Value));
        Assert.StartsWith("Oak1 table", seen);
        Assert.EndsWith("…2,3,4", seen);
        True(line[^1].Right <= Left + Room + 0.01, "the marks are in the room of the text too");
        string notes = string.Join(" ", page.Texts.Select(run => run.Value));
        foreach (string note in new[] { "Austria", "Twice", "Ask us", "write" }) Assert.Contains(note, notes);
    }

    [Fact]
    public static void AHeadingIsWholeInTheContentsAndTheBookmarks()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddTableOfContents();
        var heading = section.AddHeading(Words + " " + Words);
        heading.MaxLines = 1;
        var page = Page(doc);
        Assert.Contains(page.Texts, run => run.Value == "…");
        Assert.Contains("legs apart", string.Concat(page.Texts.TakeWhile(run => run.Value != "…").Select(run => run.Value + " ")));
        Equal(Words + " " + Words, doc.Render().Outline.Items[0].Title);
    }

    [Fact]
    public static void APageCountThatIsLeftOutIsTheRightOneForAReader()
    {
        var (doc, p) = Made("The offer has as many pages as it says here:\n", 1);
        p.AddPageCount();
        for (int i = 1; i < 12; i++) { doc.Sections[0].AddParagraph("next"); doc.Sections[0].AddPageBreak(); }
        var pdf = doc.Render();
        string count = pdf.Pages.Count.ToString();
        True(pdf.Pages.Count > 9, "pages of two digits");
        Assert.EndsWith(" " + count, Lines(PageContent.Of(RoundTrip(pdf).Pages[0]), told: true)[0]);
    }

    [Theory, InlineData(1), InlineData(null)]
    public static void AReferenceToNoBookmarkIsSaidAlsoWhereItIsLeftOut(int? most)
    {
        var (doc, p) = Made("The terms of delivery are at the end:\npage ", most);
        p.AddPageReference("terms").AddText(", and ").AddPageReference("prices");
        doc.Sections[0].AddParagraph("The prices").Bookmark = "prices";
        Page(doc);
        var warning = Assert.Single(doc.Warnings, one => one.Kind == LayoutWarningKind.MissingBookmark);
        Assert.Contains("\"terms\"", warning.Message);
        Equal(1, warning.PageNumber);
        Equal(most is null ? 1 : 2, doc.Warnings.Count, "warnings:");
        if (most != null) Assert.Contains("ends with \"…\", though all of it is still in the file.", Shortened(doc).Message);
    }

    [Fact]
    public static void AFieldThatTookTheRestOfItsLineMakesRoom()
    {
        var (doc, p) = Made("Name: ", 1);
        p.AddTextField("name").AddText(" " + new string('m', 14) + " and more");
        Equal(1, doc.Render().Form!.Fields.Count, "fields:");
        doc.Sections[0].AddParagraph("after");
        Equal("Name: …after", string.Concat(Page(doc).Texts.Select(run => run.Value)));
        // The line is as high as its field.
        var (plain, q) = Made("Name: ", null);
        q.AddTextField("name");
        plain.Sections[0].AddParagraph("after");
        Near(Page(plain).Texts[^1].Y, Page(doc).Texts[^1].Y, "the line beneath");
    }

    [Fact]
    public static void AFieldThatLeavesNoRoomForItIsLeftOut()
    {
        var (doc, p) = Made("", 1, room: 75);
        p.AddTextField("name").AddText(" and more");
        Equal("…", Seen(doc));
        True(doc.Render().Form is null or { Fields.Count: 0 }, "no field");
    }

    [Fact]
    public static void AFieldAndAWordAfterItShareTheLine()
    {
        var (doc, p) = Made("Name: ", 1);
        p.AddTextField("name").AddText(" as it is in your passport, with all of your first names");
        var pdf = doc.Render();
        Equal(1, pdf.Form!.Fields.Count, "fields:");
        Assert.EndsWith("…", Lines(Page(doc))[0]);
        True(Page(doc).Texts.Max(run => run.Right) <= Left + Room + 0.01, "in the room of the text");
    }

    // ---- where it is said ----

    [Fact]
    public static void TheParagraphComesBeforeItsStyleAndTheStyleBeforeTheColumn()
    {
        var doc = new Document();
        doc.Styles.Add("Two").MaxLines = 2;
        var table = doc.AddSection().AddTable();
        var column = table.AddColumn(100);
        column.MaxLines = 1;
        table.AddColumn();
        var row = table.AddRow();
        var cell = row.AddCell();
        for (int i = 0; i < 3; i++) cell.AddParagraph(Words);
        cell.Blocks.OfType<Paragraph>().ElementAt(1).Style = "Two";
        (cell.Blocks.OfType<Paragraph>().ElementAt(2).Style, cell.Blocks.OfType<Paragraph>().ElementAt(2).MaxLines) = ("Two", 3);
        // A table in the cell has columns of its own.
        var inner = cell.AddTable();
        inner.AddColumn();
        inner.AddRow("inner " + Words);
        row.AddCell(Words);
        var page = Page(doc);
        var ends = page.Texts.Where(run => run.Value == "…").Select(run => run.Y).ToList();
        Equal(3, ends.Count, "shortened texts:");
        var lines = page.Texts.Where(run => run.X < 170 && run.Value != "…").Select(run => Math.Round(run.Y, 1)).Distinct().Order().ToList();
        Equal("1, 3, 6", string.Join(", ", ends.Select(y => lines.IndexOf(Math.Round(y, 1)) + 1)), "the lines that end so");
        Equal(3, doc.Warnings.Count(warning => warning.Kind == LayoutWarningKind.TextShortened));
        Assert.Contains("apart", string.Concat(page.Texts[^1].Value));
    }

    [Fact]
    public static void APageNumberInACellIsThatOfItsPageAndTheTextIsStillShort()
    {
        var doc = new Document();
        var table = doc.AddSection().AddTable();
        table.AddColumn(120).MaxLines = 1;
        var header = table.AddHeaderRow().AddCell().AddParagraph("Page ");
        header.Alignment = TextAlignment.Center;
        header.AddPageNumber().AddText(" of the list of all that we have").AddFootnote(Words + "\n" + Words);
        for (int i = 0; i < 700; i++) table.AddRow("row " + i);
        var pages = PageContent.OfAll(doc.ToArray());
        True(pages.Count > 9, "pages");
        for (int i = 0; i < pages.Count; i++)
        {
            string first = string.Concat(pages[i].Texts.TakeWhile(run => !run.Value.StartsWith("row")).Select(run => run.Value));
            Assert.StartsWith($"Page {i + 1} of the", first);
            Assert.EndsWith("…1", first);
            var line = pages[i].Texts.TakeWhile(run => !run.Value.StartsWith("row")).ToList();
            int end = line.FindIndex(run => run.Value == "…");
            Near(line[end - 1].Right, line[end].X, "nothing is between the words and the \"…\"");
        }
        // The note is no text of the column.
        Equal(3, string.Concat(pages[0].Texts.Select(run => run.Value)).Split("apart").Length, "one more than the lines of the note:");
        Shortened(doc);
    }

    [Fact]
    public static void AMarkerOfAListIsNoLineOfText()
    {
        var (doc, _) = Made("", null);
        var item = doc.Sections[0].AddBullet(Words);
        item.MaxLines = 1;
        var lines = Lines(Page(doc));
        Equal(1, lines.Count, "lines:");
        Assert.StartsWith("•A table", lines[0].Replace(" ", "", StringComparison.Ordinal).Replace("•Atable", "•A table"));
        Assert.EndsWith("…", lines[0]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public static void LessThanOneLineIsRefused(int most)
    {
        var message = Assert.Throws<ArgumentOutOfRangeException>(() => new Paragraph().MaxLines = most).Message;
        Assert.Contains("1 or more", message);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Document().Styles.Normal.MaxLines = most);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Table().AddColumn().MaxLines = most);
    }

    [Fact]
    public static void AnRtfFileHasAllOfTheText()
    {
        var (doc, _) = Made(Words, 1);
        Assert.Contains("legs apart", doc.ToRtf());
        Assert.DoesNotContain("\\u8230", doc.ToRtf());
    }

    // ---- random texts ----

    [Fact]
    public static void NothingIsLostAndNothingIsTooWide()
    {
        string[] words = ["oak", "table,", "a", "–", "1,250,000", "€99.95", "Donaudampfschifffahrtsgesellschaft", "well-known", "https://example.com/a/long/way", "12", "500", "soft\u00ADen\u00ADed", "(all", "in)", "e\u0301te\u0301"];
        int cut = 0;
        for (int number = 0; number < 1500; number++)
        {
            var r = new Random(number);
            int most = 1 + r.Next(3);
            double room = 30 + r.Next(200);
            Document Make(int? lines, out Paragraph p, out int notes)
            {
                r = new Random(number + 100_000);
                (var doc, p) = Made("", lines, room);
                (p.Alignment, p.FirstLineIndent, notes) = ((TextAlignment)r.Next(4), r.Next(3) == 0 ? 12 : 0, 0);
                for (int i = 1 + r.Next(25); i > 0; i--)
                {
                    p.AddText(words[r.Next(words.Length)], r.Next(4) == 0 ? new TextStyle { Bold = r.Next(2) == 0, Size = 7 + r.Next(9), LetterSpacing = r.Next(3) } : null);
                    if (r.Next(12) == 0) { p.AddFootnote("note"); notes++; }
                    if (r.Next(15) == 0) p.AddLineBreak(); else if (r.Next(25) == 0) p.AddTab(); else if (r.Next(10) > 0) p.AddText(" ");
                }
                return doc;
            }
            string what = $"text {number}: ";
            var plain = Make(null, out _, out int all);
            var doc = Make(most, out var p, out _);
            PageContent full = Page(plain), page = Page(doc);
            // The text above the notes, by the paragraph's tag: the notes are in tags of their own.
            static List<PageContent.Text> Of(PageContent page) => page.Texts.Where(run => run.Tag != "Note").ToList();
            bool shortened = doc.Warnings.Any(warning => warning.Kind == LayoutWarningKind.TextShortened);
            Equal(all, page.Texts.Count(run => run.Value.Contains("note")), what + "notes");
            if (!shortened) continue;
            cut++;
            string wanted = Letters(Of(full), told: false), told = Letters(Of(page), told: true);
            Equal(wanted.Length, told.Length, what + "letters");
            var end = page.Texts.Single(run => run.Value is "…");
            double after = page.Texts.Where(run => Math.Abs(run.Y - end.Y) < 8 && run.X >= end.X && run.Tag != "Note").Max(run => run.Right);
            double shown = page.Texts.Where(run => Math.Abs(run.Y - end.Y) < 0.1 && run.X < end.X).Count();
            // The marks of many notes can be wider than a narrow line by themselves.
            True(end.X >= Left - 0.01 || shown == 0, what + "it starts left of the text");
            True(after <= Left + room + 3 || shown == 0, what + $"it ends at {after}, the text at {Left + room}");
            if (page.Texts.LastOrDefault(run => Math.Abs(run.Y - end.Y) < 0.1 && run.X < end.X) is { } before && before.Value.TrimEnd() is [.., >= '0' and <= '9'])
                True(end.ActualText is not [>= '0' and <= '9', ..] and not [',' or '.', >= '0' and <= '9', ..], what + $"\"{before.Value}\" is cut out of a number: {end.ActualText}");
        }
        True(cut > 700, $"{cut} texts were shortened: too few to say anything");

        // Without commas: two marks that come to stand beside one another have one between them.
        static string Letters(List<PageContent.Text> runs, bool told) =>
            string.Concat(string.Concat(runs.Select(run => told ? run.ActualText ?? run.Value : run.Value == "-" && run.ActualText != null ? "" : run.Value)).Where(c => !char.IsWhiteSpace(c) && c is not ('\u00AD' or ',')).Order());
    }
}

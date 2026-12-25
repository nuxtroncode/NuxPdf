using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Four things an ordinary program can do that lost something without a word (NUXPDF-132): saving a document without
/// pages, drawing a text with line breaks on one line, giving two paragraphs the same bookmark, and setting a page size
/// that is no size.
/// </summary>
public static class SilentLossTests
{
    // ---- a document without pages ------------------------------------------------------------------

    private static PdfDocument Saved(Document doc) => RoundTrip(doc.Render());

    [Fact]
    public static void ADocumentWithoutSectionsIsOneEmptyPageOfItsPageSetup()
    {
        var plain = new Document();
        var page = Assert.Single(Saved(plain).Pages);
        Equal(PageSize.Letter, page.Size);
        Assert.Empty(PageContent.Of(page).Texts);
        Equal(0, plain.Sections.Count, "the document is not changed: sections");
        Assert.Empty(plain.Warnings);

        var wide = new Document { Title = "Empty", Tagged = false, PageSetup = new PageSetup { Size = PageSize.A4, Landscape = true } };
        Equal(PageSize.A4.Landscape(), Assert.Single(Saved(wide).Pages).Size);
        // What is added afterwards takes the place of the empty page.
        wide.AddSection().AddParagraph("Text");
        Equal("Text", Assert.Single(PageContent.Of(Assert.Single(Saved(wide).Pages)).Texts).Value);
    }

    [Fact]
    public static async Task EveryWayToSaveAnEmptyLayoutDocumentGivesOnePage()
    {
        using var stream = new MemoryStream();
        new Document().Save(stream);
        Assert.Single(PdfDocument.Open(stream.ToArray()).Pages);
        using var later = new MemoryStream();
        await new Document().SaveAsync(later, TestContext.Current.CancellationToken);
        Assert.Single(PdfDocument.Open(later.ToArray()).Pages);
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".pdf");
        try
        {
            new Document().Save(path);
            Assert.Single(PdfDocument.Open(path).Pages);
            await new Document().SaveAsync(path, TestContext.Current.CancellationToken);
            Assert.Single(PdfDocument.Open(path).Pages);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public static void AnEmptySectionIsAPageWithItsHeaderAndFooter()
    {
        var doc = new Document();
        doc.AddSection();
        var second = doc.AddSection();
        second.PageSetup.Size = PageSize.A5;
        second.Header.AddParagraph("Header");
        second.Footer.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        var pages = Saved(doc).Pages;
        Assert.Equal([PageSize.Letter, PageSize.A5], pages.Select(page => page.Size));
        Assert.Empty(PageContent.Of(pages[0]).Texts);
        Equal("Header|Page 2 of 2", string.Join("|", PageContent.Of(pages[1]).Texts.Select(text => text.Value)));
    }

    public static TheoryData<string> WithoutPages => ["new", "merged", "merged of empty ones", "removed", "removed from a file", "opened without pages", "protected"];

    private static PdfDocument Without(string how)
    {
        PdfDocument Removed(PdfDocument doc) { while (doc.Pages.Count > 0) doc.RemovePage(0); return doc; }
        PdfDocument TwoPages() { var doc = new PdfDocument(); doc.AddPage(); doc.AddPage(); return doc; }
        switch (how)
        {
            case "merged": return PdfDocument.Merge();
            case "merged of empty ones": return PdfDocument.Merge(new PdfDocument(), new PdfDocument());
            case "removed": return Removed(TwoPages());
            case "removed from a file": return Removed(PdfDocument.Open(Asset("form.pdf")));
            case "opened without pages": return PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [] /Count 0>>"));
            case "protected": var locked = new PdfDocument(); locked.Security.Encrypt("", "owner"); return locked;
            default: return new PdfDocument();
        }
    }

    [Theory, MemberData(nameof(WithoutPages))]
    public static async Task ADocumentWithoutPagesIsRefusedBeforeAnythingIsWritten(string how)
    {
        var cancel = TestContext.Current.CancellationToken;
        var doc = Without(how);
        Equal(0, doc.Pages.Count);
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".pdf"), absent = path + ".absent.pdf";
        byte[] old = [1, 2, 3];
        File.WriteAllBytes(path, old);
        try
        {
            using var stream = new MemoryStream();
            foreach (var refused in new[]
            {
                Assert.Throws<InvalidOperationException>(() => doc.Save(path)), Assert.Throws<InvalidOperationException>(() => doc.Save(absent)),
                Assert.Throws<InvalidOperationException>(() => doc.Save(stream)), Assert.Throws<InvalidOperationException>(() => doc.ToArray()),
                await Assert.ThrowsAsync<InvalidOperationException>(() => doc.SaveAsync(path, cancel)), await Assert.ThrowsAsync<InvalidOperationException>(() => doc.SaveAsync(stream, cancel)),
            })
            {
                Assert.Contains("has no pages", refused.Message);
                Assert.Contains("AddPage()", refused.Message);
            }
            Equal(0L, stream.Length, "bytes in the stream:");
            Assert.Equal(old, File.ReadAllBytes(path));
            True(!File.Exists(absent), "no file is made");
        }
        finally { File.Delete(path); File.Delete(absent); }
        // The refusal leaves the document usable.
        doc.AddPage(PageSize.A5);
        if (how == "protected") doc.Security.RemoveEncryption();
        Equal(PageSize.A5, Assert.Single(RoundTrip(doc).Pages).Size);
    }

    [Fact]
    public static void RtfOfADocumentWithoutSectionsIsWhole()
    {
        string rtf = new Document().ToRtf();
        True(rtf.StartsWith(@"{\rtf1", StringComparison.Ordinal) && rtf.TrimEnd().EndsWith('}'), rtf);
        Equal(rtf.Count(c => c == '{'), rtf.Count(c => c == '}'), "groups opened and closed:");
    }

    // ---- line breaks and tabs in a text on one line --------------------------------------------------

    private static readonly PdfFontFace[] Faces =
        [PdfFontFace.Helvetica, PdfFontFamily.Arimo.Regular, PdfFontFamily.Cousine.Regular, PdfFontFace.FromFile(Asset("DejaVuSans.ttf"))];

    private static (string Content, PdfDocument Doc) Drawn(PdfFontFace face, string text)
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString(text, new PdfFont(face, 12), PdfColor.Black, 72, 72);
        var saved = RoundTrip(doc);
        return (ContentOf(saved.Pages[0]), doc);
    }

    [Theory]
    [InlineData("one\ntwo", "one two")]
    [InlineData("one\rtwo", "one two")]
    [InlineData("one\r\ntwo", "one two")]
    [InlineData("one\ttwo", "one two")]
    [InlineData("one\vtwo", "one two")]
    [InlineData("one\ftwo", "one two")]
    [InlineData("one\u2028two", "one two")]
    [InlineData("one\u2029two", "one two")]
    [InlineData("one\n\ntwo", "one  two")]
    [InlineData("one\r\n\r\ntwo", "one  two")]
    [InlineData("one\n\rtwo", "one  two")]
    [InlineData("one\r\r\ntwo", "one  two")]
    [InlineData("one \r\n\ttwo\r\n", "one   two ")]
    [InlineData("\r\n", " ")]
    [InlineData("A\nV", "A V")]
    public static void ALineBreakOrATabOnOneLineIsOneSpace(string text, string same)
    {
        foreach (var face in Faces)
        {
            var (content, doc) = Drawn(face, text);
            Equal(Drawn(face, same).Content, content, $"{face.Name}: what is drawn");
            Assert.Empty(doc.Warnings);
            True(face.CanDisplay(text), $"{face.Name}: CanDisplay");
            var font = new PdfFont(face, 12);
            Equal(font.MeasureWidth(same), font.MeasureWidth(text), $"{face.Name}: the width");
            Equal(font.MeasureWidth(same), new PdfDocument().AddPage().Graphics.MeasureString(text, font).Width, $"{face.Name}: MeasureString");
        }
    }

    [Fact]
    public static void AnotherReaderFindsTheWordsApart()
    {
        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        g.DrawString("Anna Meyer\r\nHill Road 5\u2028Springfield\tUSA", new PdfFont(PdfFontFamily.Arimo.Regular, 12), PdfColor.Black, 72, 72);
        Assert.Contains("Anna Meyer Hill Road 5 Springfield USA", IndependentReader.TextOf(TestOutput.Record(doc.ToArray())));
    }

    /// <summary>
    /// U+0085 is a line break in Unicode, and in nearly every text that has it an ellipsis of Windows-1252 read as
    /// ISO-8859-1. As a space the ellipsis would be lost without a word; it is a missing character, and the warning says why.
    /// </summary>
    [Fact]
    public static void TheControlCharacterThatIsMostlyAnEllipsisIsNoSpace()
    {
        foreach (var face in Faces)
        {
            var (content, doc) = Drawn(face, "wait\u0085");
            True(content != Drawn(face, "wait ").Content, $"{face.Name}: it is not drawn as a space");
            var warning = Assert.Single(doc.Warnings);
            Equal(PdfWarningKind.MissingCharacter, warning.Kind);
            Assert.Contains("U+0085", warning.Message);
            Assert.Contains("Windows-1252", warning.Message);
            True(!face.CanDisplay("\u0085"), $"{face.Name}: CanDisplay");
        }
    }

    [Fact]
    public static void AListMarkerOfTwoLinesKeepsItsWordsApart()
    {
        var doc = new Document();
        doc.AddSection().Add(new Paragraph("Text") { ListMarker = "Article\r\n12", LeftIndent = 100 });
        Equal("Article 12", PageContent.Of(Saved(doc).Pages[0]).Texts[0].Value);
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void DrawTextStillBreaksTheLine()
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawText("one\r\ntwo\u2028three", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, new PdfRect(72, 72, 300, 100));
        var texts = PageContent.Of(RoundTrip(doc).Pages[0]).Texts;
        Equal("one|two|three", string.Join("|", texts.Select(text => text.Value)));
        Equal(3, texts.Select(text => text.Y).Distinct().Count(), "lines:");
    }

    // ---- line breaks in a heading, and a carriage return alone ----------------------------------------

    /// <summary>What the outline and the contents list have for a heading, and the first line that is drawn of it.</summary>
    private static (string Outline, string Entry) Named(Action<Paragraph> fill, string text = "")
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddTableOfContents();
        section.AddPageBreak();
        fill(section.AddHeading(text));
        var saved = Saved(doc);
        var texts = PageContent.Of(saved.Pages[0]).Texts;
        Assert.Single(texts.Select(entry => entry.Y).Distinct());
        return (Assert.Single(saved.Outline.Items).Title, string.Concat(texts.TakeWhile(entry => entry.Value.Trim('.') is not ("" or "2")).Select(entry => entry.Value)));
    }

    public static TheoryData<string, string> Headings => new()
    {
        { "Part one|Methods", "Part one Methods" }, { "Part one>Methods", "Part one Methods" }, { "Part one||>|Methods", "Part one Methods" },
        { "Part one | Methods", "Part one Methods" }, { "|Part one|", "Part one" }, { "> Part one >", "Part one" }, { "1|2>3", "1 2 3" },
        { "Part one\nMethods", "Part one Methods" }, { "Part one\r\nMethods", "Part one Methods" }, { "Part one\rMethods", "Part one Methods" },
        { "Part one\tMethods", "Part one Methods" }, { "Part one\u2028Methods", "Part one Methods" }, { "Part one\n|\tMethods\n", "Part one Methods" },
        // Spaces that are at no break stay as they are.
        { "Part  one", "Part  one" }, { "Part  one|Methods  used", "Part  one Methods  used" },
    };

    /// <summary>In the text of the case, | is a line break that is added and &gt; a tab.</summary>
    [Theory, MemberData(nameof(Headings))]
    public static void ALineBreakOrATabInAHeadingIsOneSpaceInItsBookmarkAndInTheContentsList(string heading, string expected)
    {
        var (outline, entry) = Named(paragraph =>
        {
            foreach (string part in System.Text.RegularExpressions.Regex.Split(heading, "([|>])"))
                _ = part switch { "|" => paragraph.AddLineBreak(), ">" => paragraph.AddTab(), _ => paragraph.AddText(part) };
        });
        Equal(expected, outline, "the bookmark:");
        Equal(expected, entry, "the entry in the contents list:");
    }

    [Fact]
    public static void AMessageThatQuotesAParagraphKeepsItsWordsApart()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph("One").AddLineBreak().AddText("two").AddTab().AddText("three").Style = "None such";
        Assert.Contains("\"One two three\"", Assert.Throws<KeyNotFoundException>(() => doc.Render()).Message);

        doc = new Document();
        var table = doc.AddSection().AddTable();
        table.AddRow()[0].AddParagraph("One").AddLineBreak().AddText("two");
        table.AddColumn(400);
        table.AddColumn(400);
        doc.Render();
        Assert.Contains("\"One two\"", Assert.Single(doc.Warnings).Message);
    }

    private static string Lines(string text, Action<Paragraph>? more = null)
    {
        var doc = new Document();
        var paragraph = doc.AddSection().AddParagraph(text);
        more?.Invoke(paragraph);
        return string.Join("|", PageContent.Of(Saved(doc).Pages[0]).Texts.GroupBy(piece => piece.Y).Select(line => $"{line.Key:0.0} {string.Concat(line.Select(piece => piece.Value))}"));
    }

    [Theory]
    [InlineData("one\rtwo", "one\ntwo")]
    [InlineData("one\r\ntwo", "one\ntwo")]
    [InlineData("one\r\rtwo", "one\n\ntwo")]
    [InlineData("one\r\r\ntwo", "one\n\ntwo")]
    [InlineData("one\n\rtwo", "one\n\ntwo")]
    [InlineData("\rone \r two\r", "\none \n two\n")]
    [InlineData("one\r\r", "one\n\n")]
    public static void ACarriageReturnAloneBreaksTheLineAsALineFeedDoes(string text, string same)
    {
        Equal(Lines(same), Lines(text), "a paragraph:");
        True(!text.Contains("two") || Lines(text).Contains('|'), "it has two lines");
        (string, double) Box(string words)
        {
            var doc = new PdfDocument();
            double height = doc.AddPage().Graphics.DrawText(words, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, new PdfRect(72, 72, 300, 200));
            return (ContentOf(RoundTrip(doc).Pages[0]), height);
        }
        Equal(Box(same), Box(text), "DrawText:");
        string Rtf(string words) { var doc = new Document(); doc.AddSection().AddParagraph(words); return doc.ToRtf(); }
        // One that ends the paragraph is left out there: a word processor would show an empty line for it.
        Equal(Rtf(text.EndsWith('\r') ? same[..^1] : same), Rtf(text), "RTF:");
    }

    [Fact]
    public static void AVerticalTabOrFormFeedIsASpaceInRtfAsInThePdf()
    {
        static string Rtf(string words)
        {
            var doc = new Document();
            doc.AddSection().AddHeading(words);
            doc.Sections[0].AddParagraph(words);
            return doc.ToRtf();
        }
        Equal(Rtf("one two three"), Rtf("one\vtwo\fthree"));
        Equal(Lines("one two three"), Lines("one\vtwo\fthree"));
    }

    [Fact]
    public static void ABreakOfTwoCharactersInTwoPiecesOfTextIsOne()
    {
        Equal(Lines("one\ntwo"), Lines("one\r", paragraph => paragraph.AddText("").AddText("\ntwo")));
        // A file divided at its line feeds, with a break added after each line. What follows that break is another.
        Equal(Lines("one\ntwo"), Lines("one\r", paragraph => paragraph.AddLineBreak().AddText("two\r")));
        Equal(Lines("one\n\ntwo"), Lines("one\r", paragraph => paragraph.AddLineBreak().AddText("\ntwo")));
        // Anything else that follows is on the next line.
        Equal(Lines("one\n\ttwo"), Lines("one\r", paragraph => paragraph.AddTab().AddText("two")));
        Equal(Lines("one\n1"), Lines("one\r", paragraph => paragraph.AddPageNumber()));
        string Rtf(Action<Paragraph> fill)
        {
            var doc = new Document();
            fill(doc.AddSection().AddParagraph("one\r"));
            return doc.ToRtf();
        }
        int Breaks(string rtf) => rtf.Split("\\line ").Length - 1;
        Equal(1, Breaks(Rtf(paragraph => paragraph.AddText("").AddText("\ntwo"))), "RTF, two pieces:");
        Equal(1, Breaks(Rtf(paragraph => paragraph.AddLineBreak().AddText("two\r"))), "RTF, an added break:");
        Equal(2, Breaks(Rtf(paragraph => paragraph.AddLineBreak().AddText("\ntwo"))), "RTF, a break between them:");
        Equal(1, Breaks(Rtf(paragraph => paragraph.AddTab().AddText("two"))), "RTF, a tab:");
        Equal(1, Breaks(Rtf(paragraph => paragraph.AddText("two"))), "RTF, other text:");
        Equal(1, Breaks(Rtf(paragraph => paragraph.AddPageNumber())), "RTF, a page number:");
    }

    // ---- a bookmark that two paragraphs have ---------------------------------------------------------

    private static Document Two(Action<Section> between, out Section section)
    {
        var doc = new Document();
        section = doc.AddSection();
        section.AddParagraph("See ").AddPageReference("x").AddInternalLink("there", "x");
        section.AddParagraph("First").Bookmark = "x";
        between(section);
        section.AddParagraph("Second").Bookmark = "x";
        return doc;
    }

    private static string Reference(Document doc) => string.Concat(PageContent.Of(Saved(doc).Pages[0]).Texts.Select(text => text.Value));

    [Fact]
    public static void TwoParagraphsWithOneBookmarkGiveOneWarningWithTheNameAndBothPages()
    {
        var doc = Two(section => section.AddPageBreak(), out var section);
        Assert.StartsWith("See 2there", Reference(doc));
        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.DuplicateBookmark, warning.Kind);
        Equal(2, warning.PageNumber);
        Assert.Null(warning.Source);
        Equal("More than one paragraph has the bookmark \"x\": one is on page 1 and one on page 2, and links and page references lead to the one on page 2. Give each paragraph a bookmark of its own.", warning.Message);
        // The same in the next run, and one warning also for a third.
        doc.Render();
        Equal(warning, Assert.Single(doc.Warnings));
        section.AddPageBreak();
        section.AddParagraph("Third").Bookmark = "x";
        Assert.StartsWith("See 3there", Reference(doc));
        Assert.Contains("one is on page 1 and one on page 3, and links and page references lead to the one on page 3.", Assert.Single(doc.Warnings).Message);
        Equal(2, doc.Warnings[0].PageNumber);
    }

    [Fact]
    public static void TwoOnOnePageAreNamedToo()
    {
        var doc = Two(_ => { }, out _);
        doc.Render();
        Assert.Contains("two of them are on page 1, and links and page references lead to only one of the two.", Assert.Single(doc.Warnings).Message);
    }

    [Fact]
    public static void EachNameHasItsWarningInTheOrderOfThePages()
    {
        var doc = Two(section =>
        {
            section.AddParagraph("a").Bookmark = "a";
            section.AddParagraph("A").Bookmark = "A";
            section.AddPageBreak();
            section.AddParagraph("a").Bookmark = "a";
            section.AddParagraph("").AddPageReference("none");
            section.AddPageBreak();
        }, out var section);
        section.AddPageBreak();
        section.AddParagraph("").AddPageReference("nor this");
        doc.Render();
        Equal("2 MissingBookmark none, 2 DuplicateBookmark a, 3 DuplicateBookmark x, 4 MissingBookmark nor this",
            string.Join(", ", doc.Warnings.Select(w => $"{w.PageNumber} {w.Kind} {w.Message.Split('"')[1]}")));
    }

    [Fact]
    public static void OneParagraphShownSeveralTimesIsNoDuplicate()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.Header.AddParagraph("Header").Bookmark = "header";
        section.Footer.AddParagraph("Footer ").AddPageCount().Bookmark = "footer";
        var twice = section.AddParagraph("Twice");
        twice.Bookmark = "twice";
        section.Add(twice);
        section.AddParagraph("Pages: ").AddPageCount().AddText(", table on ").AddPageReference("row");
        section.AddTableOfContents();
        section.AddHeading("Heading").Bookmark = "heading";
        var table = section.AddTable();
        table.AddHeaderRow("Head")[0].AddParagraph("marked").Bookmark = "row";
        for (int i = 0; i < 150; i++) table.AddRow($"Row {i}");
        // A paragraph and a row that go on over pages.
        section.AddParagraph(string.Join(" ", Enumerable.Repeat("long", 3000))).Bookmark = "long";
        table.AddRow()[0].AddParagraph(string.Join(" ", Enumerable.Repeat("tall", 3000))).Bookmark = "tall";
        var pages = Saved(doc).Pages;
        True(pages.Count > 6, "the table and the texts go over several pages");
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void AParagraphThatIsNotShownIsNoDuplicate()
    {
        var doc = Two(section => section.AddPageBreak(), out var section);
        // Taken out again: only one is in the document.
        section.Blocks.RemoveAt(section.Blocks.Count - 1);
        doc.Render();
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void TheTextWinsOverAHeaderAndTheFirstHeaderOverALaterOne()
    {
        var doc = new Document();
        var first = doc.AddSection();
        first.Header.AddParagraph("One").Bookmark = "x";
        first.AddParagraph("See ").AddPageReference("x");
        var second = doc.AddSection();
        second.Header.AddParagraph("Two").Bookmark = "x";
        second.AddParagraph("Text");
        Assert.EndsWith("See 1", Reference(doc));
        Assert.Contains("one is on page 2 and one on page 1, and links and page references lead to the one on page 1.", Assert.Single(doc.Warnings).Message);

        second.AddPageBreak();
        second.AddParagraph("In the text").Bookmark = "x";
        second.AddPageBreak();
        second.AddParagraph("Beneath the same header");
        Assert.EndsWith("See 3", Reference(doc));
        Assert.Contains("one is on page 2 and one on page 3, and links and page references lead to the one on page 3.", Assert.Single(doc.Warnings).Message);
    }

    [Fact]
    public static void AHeaderRowIsWhereItIsShownFirst()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph("See ").AddPageReference("x");
        section.AddParagraph("First").Bookmark = "x";
        section.AddPageBreak();
        var table = section.AddTable();
        table.AddHeaderRow("Head")[0].AddParagraph("marked").Bookmark = "x";
        for (int i = 0; i < 150; i++) table.AddRow($"Row {i}");
        Equal("See 2First", Reference(doc));
        True(doc.Render().Pages.Count > 3, "the header row is repeated");
        Assert.Contains("one is on page 1 and one on page 2, and links and page references lead to the one on page 2.", Assert.Single(doc.Warnings).Message);
    }

    [Fact]
    public static void AParagraphBetweenTwoPlacesOfAnotherIsNamedWithTheOther()
    {
        var doc = new Document();
        var section = doc.AddSection();
        var again = section.AddParagraph("Again");
        again.Bookmark = "x";
        section.AddPageBreak();
        section.AddParagraph("Other").Bookmark = "x";
        section.AddPageBreak();
        section.Add(again);
        doc.Render();
        Assert.Contains("one is on page 2 and one on page 3, and links and page references lead to the one on page 3.", Assert.Single(doc.Warnings).Message);
    }

    [Fact]
    public static void ABookmarkThatIsNullIsRefusedAndNothingIsAdded()
    {
        var paragraph = new Paragraph("Text");
        Equal("bookmark", Assert.Throws<ArgumentNullException>(() => paragraph.AddPageReference(null!)).ParamName);
        Equal("bookmark", Assert.Throws<ArgumentNullException>(() => paragraph.AddInternalLink("text", null!)).ParamName);
        var doc = new Document();
        doc.AddSection().Add(paragraph);
        Equal("Text", Reference(doc));
    }

    // ---- a page size that is no size -----------------------------------------------------------------

    [Theory]
    [InlineData(double.NaN, 100)]
    [InlineData(100, double.NaN)]
    [InlineData(double.PositiveInfinity, 100)]
    [InlineData(100, double.NegativeInfinity)]
    [InlineData(0, 0)]
    [InlineData(0, 100)]
    [InlineData(100, 0)]
    [InlineData(1e-13, 100)]
    [InlineData(-612, 792)]
    [InlineData(612, -792)]
    [InlineData(2147483648d, 100)]
    public static void APageSetupTakesNoSizeThatIsNone(double width, double height)
    {
        var doc = new Document { PageSetup = new PageSetup { Size = PageSize.A4 } };
        var section = doc.AddSection();
        var size = new PageSize(width, height);
        foreach (var setup in new[] { doc.PageSetup, section.PageSetup })
        {
            var refused = Assert.Throws<ArgumentOutOfRangeException>(() => setup.Size = size);
            Equal("value", refused.ParamName);
            Assert.StartsWith("PageSetup.Size is ", refused.Message);
            Equal(PageSize.A4, setup.Size, "the size stays");
        }
        Equal(PageSize.A4, Saved(doc).Pages[0].Size);
    }

    [Fact]
    public static void AnUnusuallySmallPageIsStillTaken()
    {
        var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(0.5, 3000), Landscape = true } };
        doc.AddSection();
        Equal(new PageSize(3000, 0.5), Saved(doc).Pages[0].Size);
    }
}

using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>A line through the text, a color behind it and space between its letters (NUXPDF-238).</summary>
public static class MarkedTextTests
{
    private static readonly PdfColor Yellow = new(1, 0.9, 0.5);
    private static readonly TextStyle Struck = new() { Strikethrough = true }, Marked = new() { Highlight = Yellow };

    private static PageContent Page(Action<Section> build, bool tagged = true)
    {
        var doc = new Document { Tagged = tagged };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(400, 600), Margins = new Margins(50) };
        build(section);
        return PageContent.Of(RoundTrip(doc.Render()).Pages[0]);
    }

    private static PageContent.Text Run(PageContent page, string text) => page.Texts.Single(run => run.Shown == text);

    // ---- the line through the text ----

    [Fact]
    public static void TheLineGoesThroughTheMiddleOfItsWordsAndNoFurther()
    {
        var page = Page(s => s.AddParagraph("Oak table  ").AddText("£1,290.00", new TextStyle { Strikethrough = true, Color = PdfColor.Red }).AddText("  £990.00"));
        var (old, line) = (Run(page, "£1,290.00"), page.Lines.Single());
        Near(old.X, line.X1, "from");
        Near(old.X + PdfFont("£1,290.00"), line.X2, "to");
        Near(old.Y - 0.3 * old.Size, line.Y1, "in the middle of the letters");
        Equal(PdfColor.Red, line.Color, "in the color of its text");
        Equal("", line.Artifact, "it is decoration");

        static double PdfFont(string text) => new PdfFont(PdfFontFamily.Arimo.Regular, 11).MeasureWidth(text);
    }

    [Fact]
    public static void OneLineGoesOverWordsAndSpacesAndAnotherStartsWhereTheSizeChanges()
    {
        var page = Page(s =>
        {
            var p = s.AddParagraph();
            p.TextStyle.Strikethrough = true;
            p.AddText("one two ").AddText("bold ", new TextStyle { Bold = true }).AddText("large", new TextStyle { FontSize = 22 }).AddText(" not", new TextStyle { Strikethrough = false });
        });
        Equal(2, page.Lines.Count, "lines:");
        var (words, large) = (page.Lines[0], page.Lines[1]);
        Near(words.X2, large.X1, "with no gap between them");
        Near(Run(page, "large").Y - 0.3 * 22, large.Y1, "through the large letters");
        True(large.Width > words.Width, "a larger text has a thicker line");
        Near(Run(page, "large").X + new PdfFont(PdfFontFamily.Arimo.Regular, 22).MeasureWidth("large"), large.X2, "and it ends with them");
    }

    [Fact]
    public static void ATabIsNotStruckAloneAndARaisedTextHasItsLineWithIt()
    {
        var tabs = Page(s => { var p = s.AddParagraph("a"); p.TextStyle.Strikethrough = true; p.AddLineBreak().AddTab().AddTab(); });
        Equal(1, tabs.Lines.Count, "a line of tabs alone has none:");
        var raised = Page(s => s.AddParagraph("m").AddText("2", new TextStyle { Strikethrough = true, Superscript = true }));
        var two = Run(raised, "2");
        Near(two.Y - 0.3 * two.Size, raised.Lines.Single().Y1, "through the raised letters");
    }

    // ---- the color behind the text ----

    [Fact]
    public static void TheBandIsBehindItsWordsAsHighAsTheirLineAndIsDrawnBeforeThem()
    {
        var page = Page(s => s.AddParagraph("It ends ").AddText("on 30 June ", Marked).AddText("2027", new TextStyle { Highlight = Yellow, Bold = true }).AddText(" at the latest."));
        var band = page.Fills.Single();
        var (first, last) = (Run(page, "on 30 June"), Run(page, "2027"));
        Equal(Yellow, band.Color, "color");
        Equal("", band.Artifact, "it is decoration");
        Near(first.X, band.Area.X, "from");
        Near(last.Right, band.Area.Right, "to: over the space and the bold word");
        Near(new PdfFont(PdfFontFamily.Arimo.Regular, 11).LineHeight, band.Area.Height, "height");
        True(page.InOrder.IndexOf(band) < page.InOrder.IndexOf(first), "beneath its text");
    }

    [Fact]
    public static void BandsOfLinesBeneathOneAnotherDoNotCoverTheLineAbove()
    {
        foreach (double? height in new double?[] { null, 6, 30 })
        {
            var page = Page(s => { var p = s.AddParagraph(string.Join(" ", Enumerable.Repeat("words", 60))); p.TextStyle.Highlight = Yellow; p.LineHeight = height; p.Alignment = TextAlignment.Justify; });
            True(page.Fills.Count > 3, $"{page.Fills.Count} bands");
            foreach (var (above, beneath) in page.Fills.Zip(page.Fills.Skip(1))) True(beneath.Area.Y >= above.Area.Bottom - 0.01, $"line height {height}: a band covers the one above it");
            foreach (var band in page.Fills.SkipLast(1)) Near(300, band.Area.Width, $"line height {height}: a justified line has its band across it;");
        }
    }

    [Fact]
    public static void AStyleGivesItsColorAndWhiteTakesItAway()
    {
        var doc = new Document();
        var note = doc.Styles.Add("Note");
        note.Highlight = Yellow;
        doc.AddSection().AddParagraph("marked ", note).AddText("plain", new TextStyle { Highlight = PdfColor.White });
        Assert.Equal([Yellow, PdfColor.White], PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Fills.Select(fill => fill.Color));
    }

    // ---- the space between the letters ----

    [Theory]
    [InlineData(2)]
    [InlineData(-0.5)]
    public static void EachLetterIsThatMuchFurtherOn(double spacing)
    {
        string word = "DRAFT";
        var page = Page(s => { s.AddParagraph(word); s.AddParagraph(word).TextStyle.LetterSpacing = spacing; });
        for (int i = 0; i < word.Length; i++) Near(page.Texts[0].Starts[i] + i * spacing, page.Texts[1].Starts[i], $"letter {i + 1}");
    }

    [Fact]
    public static void TheSpaceIsNotCountedAfterTheLastLetterOfALine()
    {
        var page = Page(s =>
        {
            foreach (var alignment in new[] { TextAlignment.Right, TextAlignment.Center })
            {
                var p = s.AddParagraph("SPACED");
                (p.Alignment, p.TextStyle.LetterSpacing, p.TextStyle.Highlight, p.TextStyle.Strikethrough, p.TextStyle.Underline) = (alignment, 6, Yellow, true, true);
            }
            var tab = s.AddParagraph().AddTab().AddText("SPACED");
            tab.TextStyle.LetterSpacing = 6;
            tab.TabStops.Add(TabStop.RightEdge());
        });
        Near(350, page.Texts[0].Right - 6, "right-aligned text ends at the margin");
        Near(350, page.Texts[2].Right - 6, "and so does text after a tab");
        Near(200, (page.Texts[1].X + page.Texts[1].Right - 6) / 2, "centered text is in the middle");
        Near(350, page.Fills[0].Area.Right, "the band");
        foreach (var line in page.Lines.Take(2)) Near(350, line.X2, "the lines");
    }

    [Fact]
    public static void AWordThatFitsWithoutTheSpaceAfterItStaysOnTheLineAndNoLineIsWiderThanItsRoom()
    {
        double wide = new PdfFont(PdfFontFamily.Arimo.Regular, 11).MeasureWidth("SPACED") + 5 * 6;
        Equal(1, Lines(wide), "it fits to the point");
        Equal(2, Lines(wide - 0.1), "and not in less");

        static int Lines(double room) => Page(s => { var p = s.AddParagraph("SPACED"); p.TextStyle.LetterSpacing = 6; p.RightIndent = 300 - room; }).Texts.Count;
    }

    [Fact]
    public static void WhatFollowsHasNoSpacing()
    {
        var page = Page(s =>
        {
            s.AddParagraph("wide").TextStyle.LetterSpacing = 4;
            s.AddParagraph("plain");
        });
        Near(new PdfFont(PdfFontFamily.Arimo.Regular, 11).MeasureWidth("plain"), page.Texts[1].Width, "the next paragraph");
    }

    [Fact]
    public static void AReaderGetsWholeWordsHoweverFarApartTheLettersAre()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph("LETTER HEAD OF THE FIRM").TextStyle.LetterSpacing = 5;
        Equal("LETTER HEAD OF THE FIRM", IndependentReader.TextOf(TestOutput.Record(doc.ToArray())).Trim());
    }

    [Fact]
    public static void ANumberThatNoPageCanShowIsRefused()
    {
        foreach (double wrong in new[] { double.NaN, double.PositiveInfinity, 1e10 })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new TextStyle { LetterSpacing = wrong });
            Assert.Throws<ArgumentOutOfRangeException>(() => new Document().Styles.Add("x").LetterSpacing = wrong);
        }
        // Nonsense, but it ends.
        var page = Page(s => { var p = s.AddParagraph(string.Join(" ", Enumerable.Repeat("words", 50))); p.TextStyle.LetterSpacing = -50; p.TextStyle.Highlight = Yellow; });
        Equal(50 * 6 - 1, page.Texts.Sum(run => run.Shown.Length));
    }

    // ---- where the styles meet the rest of the layout ----

    [Fact]
    public static void FormFieldsNotesAndTheValueOfABarcodeHaveNoneOfIt()
    {
        var doc = new Document();
        (doc.Styles.Normal.Highlight, doc.Styles.Normal.LetterSpacing, doc.Styles.Normal.Strikethrough) = (Yellow, 3, true);
        var section = doc.AddSection();
        section.AddBarcode("12345");
        var plain = new Document();
        plain.AddSection().AddBarcode("12345");
        string Value(Document document) => PageContent.Of(RoundTrip(document.Render()).Pages[0]).Texts.Where(run => run.Value.Contains('5')).Select(run => $"{run.Value} {run.Width:F3}").Single();
        Equal(Value(plain), Value(doc), "the value beneath the bars");

        // A field that is alone in its text looks as it does without any of it.
        static string Field(TextStyle style)
        {
            var doc = new Document();
            var text = doc.AddSection().AddParagraph();
            text.TextStyle = style;
            text.AddTextField("name").AddText("");
            var pdf = RoundTrip(doc.Render());
            var page = PageContent.Of(pdf.Pages[0]);
            return $"{page.Fills.Count} bands, {page.Lines.Count} lines, {pdf.Form["name"].Dictionary.GetText("DA")}";
        }
        Equal(Field(new TextStyle()), Field(new TextStyle { Highlight = Yellow, Strikethrough = true, LetterSpacing = 3 }), "the field");
    }

    /// <summary>
    /// Pieces of text share their style. A cell that shows the number of its page is laid out again for each page it is drawn on, and with a
    /// footnote in it the size of the notes is asked for there too: this threw an exception while styles were first made to be shared.
    /// </summary>
    [Fact]
    public static void APageNumberInACellWithAFootnoteIsThatOfItsPage()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddSpacer(300);
        var table = section.AddTable();
        table.AddColumn();
        table.HeaderRowCount = 1;
        table.AddRow().AddCell().AddParagraph("page ").AddPageNumber().AddFootnote("The note of the head.").AddText(" of ").AddPageCount();
        for (int i = 0; i < 60; i++) table.AddRow().AddCell().AddParagraph($"row {i} on ").AddPageNumber().AddFootnote("Note " + i);
        var pages = PageContent.OfAll(TestOutput.Record(doc.ToArray()));
        True(pages.Count > 2, $"{pages.Count} pages");
        for (int i = 0; i < pages.Count; i++)
        {
            string text = string.Concat(pages[i].Texts.Select(run => run.Value));
            Assert.Contains($"page {i + 1}", text);
            Equal(0, System.Text.RegularExpressions.Regex.Matches(text, @"row \d+ on (\d)").Count(row => row.Groups[1].Value != $"{i + 1}"), $"rows of page {i + 1} with another number:");
        }
    }

    [Fact]
    public static void AnRtfFileHasAllThree()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph("plain ").AddText("all", new TextStyle { Strikethrough = true, Highlight = Yellow, LetterSpacing = 1.5 }).AddText(" closer", new TextStyle { LetterSpacing = -0.5 });
        string rtf = doc.ToRtf();
        Assert.Contains(@"\strike\chshdng0\chcbpat", rtf);
        Assert.Contains(@"\expnd6\expndtw30 all", rtf);
        Assert.Contains(@"\expnd-2\expndtw-10  closer", rtf);
        Equal(1, rtf.Split(@"\strike").Length - 1, "times struck:");
    }
}

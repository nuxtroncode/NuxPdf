using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// The lines of a paragraph (NUXPDF-30): every space is kept, a line is as wide as it is drawn, a justified line
/// is one run of text with its spaces in it, and an underlined tab draws its line. Most tests read the saved
/// page with <see cref="PageContent"/>, which measures what is drawn with the widths the file gives its font.
/// <see cref="ReferenceDefectTests"/> has the tests that first showed three of these faults.
/// </summary>
public static class LinesOfTextTests
{
    /// <summary>The text area of a new document: US Letter with a margin of one inch.</summary>
    private const double Left = 72, Right = 540;
    private static readonly TextStyle Underlined = new() { Underline = true };
    /// <summary>The width of the underline of 11-point text, as the page content has it.</summary>
    private static readonly double Pen = Math.Round(11 / 18.0, 4);

    /// <summary>
    /// A document in Cousine at 10 points: every character is 6 points wide (6.001, which is why the places of
    /// these tests are compared to a tenth of a point), so a place is a number of characters.
    /// </summary>
    private static Document Listing() => new() { Font = PdfFontFamily.Cousine, FontSize = 10 };
    private static readonly ResolvedStyle ListingStyle = new(PdfFontFamily.Cousine, 10, PdfColor.Black, false, false, false);

    private static PageContent Page(Document doc) => PageContent.OfAll(doc.Render().ToArray())[0];

    /// <summary>The runs of text of a page in the order they are drawn, each as its text and where it starts from the left margin.</summary>
    private static string Runs(PageContent page) => string.Join("|", page.Texts.Select(text => $"{text.Value}@{Math.Round(text.X - Left, 1)}"));

    private static List<LineFragment> Lines(Paragraph paragraph, double width, ResolvedStyle? style = null) =>
        LayoutEngine.LayoutParagraph(paragraph, width, new LayoutContext(), style ?? ListingStyle).OfType<LineFragment>().ToList();

    // ---- spaces --------------------------------------------------------------------------------------------

    [Theory]
    // After a line end the spaces a line starts with are kept. Those before a line end are not on either line.
    [InlineData("one   \n   after", TextAlignment.Left, "one@0|   after@0")]
    // Where a line is broken the spaces at that place are on neither line: one stands behind the last letter there, for those who
    // read by the tags (NUXPDF-204), and it has no part in the layout. So it is at a tab. The line holds ten characters.
    [InlineData("aaaa bbbb    cccc", TextAlignment.Left, "aaaa bbbb @0|cccc@0")]
    // A word that does not fit after the spaces its paragraph starts with starts the line itself.
    [InlineData("       wide", TextAlignment.Left, "wide@0")]
    // Spaces on both sides of a tab are kept. Without stops a tab ends at the next half inch.
    [InlineData("a  \t  b", TextAlignment.Left, "a  @0|  b@36")]
    // Spaces at the end of a paragraph are not counted: the text ends at the right edge. Those at its start are.
    [InlineData("  trail   ", TextAlignment.Right, "  trail@18")]
    [InlineData("  mid", TextAlignment.Center, "  mid@15")]
    // A line with a tab is left-aligned whatever its paragraph is, and the text after a tab is fitted from where
    // the tab ends. The line after it has the alignment of the paragraph.
    [InlineData("a\tbbbb cc", TextAlignment.Right, "a @0|bbbb @36|cc@48")]
    public static void SpacesAreKeptExceptWhereALineIsBrokenOrEnds(string text, TextAlignment alignment, string expected)
    {
        var doc = Listing();
        var paragraph = doc.AddSection().AddParagraph(text);
        paragraph.Alignment = alignment;
        // Room for ten characters.
        paragraph.RightIndent = Right - Left - 60;

        Equal(expected, Runs(Page(doc)));
    }

    [Fact]
    public static void SpacesBetweenRunsOfDifferentFormattingAreKept()
    {
        var doc = Listing();
        var section = doc.AddSection();
        // A run that is only spaces, between a bold run and a regular one, and at the start of a paragraph.
        section.AddParagraph().AddBold("aa").AddText("   ", new TextStyle { Italic = true }).AddText("bb");
        section.AddParagraph().AddText("  ", new TextStyle { Bold = true }).AddText("x");

        Equal("aa@0|   @12|bb@30|  @0|x@12", Runs(Page(doc)));
    }

    [Fact]
    public static void JustifyingLeavesTheSpacesALineStartsWithAsTheyAre()
    {
        // Twenty characters to a line. The first line is 18 characters and has five spaces after its first word,
        // two of them together: the 12 points that are left go to those five, 2.4 points each.
        var paragraph = new Paragraph("   aa bb  cc dd ee ff gg") { Alignment = TextAlignment.Justify };
        var first = Lines(paragraph, 120)[0];
        True(first.Justified, "the first line is justified");
        Equal("   :18|aa:12| :8.4|bb:12|  :16.8|cc:12| :8.4|dd:12| :8.4|ee:12", string.Join("|", first.Pieces.Select(piece => $"{piece.Text}:{Math.Round(piece.Width, 1)}")));
        Near(18, first.Pieces[1].X, "the first word starts after the three spaces, at");

        // What is drawn is as wide as what was measured: one run from the margin to the right indent.
        var doc = Listing();
        var onPage = doc.AddSection().AddParagraph("   aa bb  cc dd ee ff gg");
        onPage.Alignment = TextAlignment.Justify;
        onPage.RightIndent = Right - Left - 120;
        var texts = Page(doc).Texts;
        Equal("   aa bb  cc dd ee @0|ff gg@0", Runs(Page(doc)));
        Near(Left + 120, texts[0].ShownRight, "the justified line ends at");
        Near(5 * 6, texts[1].Width, "the last line is not justified; it is wide");
    }

    // ---- a line is as wide as it is drawn ------------------------------------------------------------------

    [Fact]
    public static void TextInSeveralPiecesIsMeasuredAsTheOneStringItIsDrawnAs()
    {
        // In Arimo "A" and "V" are kerned, and so are "A" and a space. The same text in one piece and in six, with
        // soft hyphens, which are not drawn, as a piece and at either end of one: both end at the right margin.
        var doc = new Document();
        var section = doc.AddSection();
        // The same words in Cousine first, which kerns nothing: each font is asked for its own kerning.
        section.AddParagraph().AddText("LAVA TAVA", new TextStyle { Font = PdfFontFamily.Cousine });
        section.AddParagraph("LAVA TAVA").Alignment = TextAlignment.Right;
        section.AddParagraph().AddText("LA\u00AD").AddText("\u00AD").AddText("\u00ADVA").AddText(" ").AddText("T").AddText("AVA").Alignment = TextAlignment.Right;
        var centred = section.AddParagraph().AddText("LAVA").AddText(" TAVA");
        centred.Alignment = TextAlignment.Center;
        section.AddParagraph().AddBold("LA").AddText("VA");
        var texts = Page(doc).Texts.Skip(1).ToList();

        Equal("LAVA TAVA|LAVA TAVA|LAVA TAVA|LA|VA", string.Join("|", texts.Select(text => text.Value)));
        // Text in other formatting is a run of its own: nothing is kerned between the two, in the file or in the measuring.
        Near(texts[3].Right, texts[4].X, "the text after a change of formatting starts at");
        True(new PdfFont(PdfFontFamily.Arimo.Regular, 11).MeasureWidth("LAVA TAVA") < texts[0].Width + 0.001 && texts[0].Width < 11 * 5.6, "the text is kerned");
        Near(Right, texts[0].Right, "text in one piece at the right ends at");
        Near(Right, texts[1].Right, "text in six pieces at the right ends at");
        Near((Left + Right) / 2, (texts[2].X + texts[2].Right) / 2, "the middle of centred text in two pieces is at");
    }

    [Fact]
    public static void TextFitsInTheRoomItIsDrawnIn()
    {
        // "A" and a space are kerned in Arimo, so this text is narrower as it is drawn than its words and spaces
        // are one by one. It is one line in the room it is drawn in, and two in a hair less.
        const string text = "AVA AVA AVA AVA";
        var style = new ResolvedStyle(PdfFontFamily.Arimo, 11, PdfColor.Black, false, false, false);
        double drawn = new PdfFont(PdfFontFamily.Arimo.Regular, 11).MeasureWidth(text);
        True(drawn < text.Split(' ').Sum(word => style.ToFont().MeasureWidth(word)) + 3 * style.ToFont().MeasureWidth(" ") - 1, "the text is kerned at its spaces");

        var line = Lines(new Paragraph(text), drawn + 0.02, style).Single();
        Near(drawn, line.Pieces[^1].X + line.Pieces[^1].Width, "the line is measured as wide as it is drawn:");
        Equal(2, Lines(new Paragraph(text), drawn - 0.02, style).Count, "lines in less room:");
    }

    [Fact]
    public static void EveryLineStartsAtTheIndentWhateverTheKerningAtItsBreak()
    {
        // A space and "A" are kerned, and so are "A" and "V". Neither pair counts across the end of a line: not
        // where the line is broken at a space, and not at a line end.
        var doc = new Document();
        var paragraph = doc.AddSection().AddParagraph("VA AV AV AV AV AV AV A\nVA AV");
        paragraph.RightIndent = Right - Left - 60;
        var texts = Page(doc).Texts;

        True(texts.Count > 3, "the text needs several lines");
        Assert.All(texts, text => Near(Left, text.X, $"\"{text.Value}\" starts at"));
        Assert.All(texts, text => True(text.ShownRight <= Left + 60.01, $"\"{text.Value}\" ends at {text.ShownRight}, past the right indent."));

        // At the right, each line ends at the right indent: also the one whose first piece is a soft hyphen, which
        // is not drawn, so that the kerning lost at the break is that of the piece after it.
        doc = new Document();
        paragraph = doc.AddSection().AddParagraph().AddText("VAVAVAVA ").AddText("\u00AD").AddText("AVA");
        paragraph.Alignment = TextAlignment.Right;
        paragraph.RightIndent = Right - Left - 60;
        texts = Page(doc).Texts;
        Equal("VAVAVAVA |AVA", string.Join("|", texts.Select(text => text.Value)));
        Assert.All(texts, text => Near(Left + 60, text.ShownRight, $"\"{text.Value}\" ends at"));
    }

    [Fact]
    public static void APartOfACutWordIsKernedOnlyAfterTextOnItsLine()
    {
        // One word of two runs in one style, "A"s and then "V"s, cut between characters because it is wider than the
        // line. A part of the "V"s keeps the kerning of "A" and "V" where it follows the "A"s on one line, and has
        // none where it starts a line.
        var arimo = new ResolvedStyle(PdfFontFamily.Arimo, 11, PdfColor.Black, false, false, false);
        Paragraph Word(int a, int v) { var p = new Paragraph(); p.AddText(new string('A', a)).AddText(new string('V', v)); return p; }
        var pair = Lines(Word(1, 1), 300, arimo).Single().Pieces;
        double kern = pair[1].Kern, width = pair[0].Width;
        True(kern < -0.1, $"\"A\" and \"V\" are kerned ({kern})");

        // Room for four characters. Two "A"s and two "V"s, kerned; then a line of two "V"s, not kerned.
        var lines = Lines(Word(2, 4), 4 * width + 0.005, arimo);
        Equal("AA|VV, VV", string.Join(", ", lines.Select(line => string.Join("|", line.Pieces.Select(piece => piece.Text)))));
        Near(kern, lines[0].Pieces[1].Kern, "the kerning of the part after the \"A\"s:");
        // Four "A"s fill the line, and the "V"s start the next one at its left edge.
        lines = Lines(Word(4, 4), 4 * width + 0.005, arimo);
        Equal("AAAA, VVVV", string.Join(", ", lines.Select(line => string.Join("|", line.Pieces.Select(piece => piece.Text)))));
        Assert.All(lines, line => Equal((0.0, 0.0), (line.Pieces[0].Kern, line.Pieces[0].X), "the kerning and the place of the first part of a line:"));
    }

    [Fact]
    public static void AnUnderlineAndALinkAreAsWideAsTheirText()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph().AddText("PA 16000", Underlined).Alignment = TextAlignment.Right;
        section.AddParagraph().AddText("Read ").AddLink("PA 16000", "https://example.org/").AddText(" AVA");
        section.AddParagraph().AddLink("AV", "https://example.org/a").AddLink("AV", "https://example.org/b");
        byte[] pdf = doc.Render().ToArray();
        var page = PageContent.OfAll(pdf)[0];

        // Underlined and at the right: the text ends at the margin and its underline starts and ends with it.
        var (text, underline) = (page.Texts[0], page.Lines[0]);
        Near(Right, text.Right, "the text ends at");
        Near(text.X, underline.X1, "the underline starts at");
        Near(Right, underline.X2, "the underline ends at");

        // The area of the link is the area of its text. A link is a run of its own, so nothing is kerned across its ends.
        var link = page.Texts.Single(run => run.Value == "PA 16000" && run.Tag == "Link");
        var rects = PdfDocument.Open(pdf).Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => ((NuxPdf.Objects.PdfDictionary)item.Resolve()).GetArray("Rect")!).ToList();
        var rect = rects[0];
        Near(link.X, rect.Number(0), "the link starts at");
        Near(link.Right, rect.Number(2), "the link ends at");
        Near(link.Right, page.Texts.Single(run => run.Value == " AVA").X, "the text after the link starts at");
        Near(link.Right, page.Lines[1].X2, "the underline of the link ends at");

        // Two links side by side look alike and are two runs, each with its area: "V" and "A" are not kerned across them.
        var pair = page.Texts.Where(run => run.Value == "AV").ToList();
        Equal((2, 3), (pair.Count, rects.Count));
        Near(pair[0].Right, pair[1].X, "the second of two links starts at");
        Near(pair[1].X, rects[2].Number(0), "the area of the second of two links starts at");
    }

    [Fact]
    public static void AJustifiedLineIsOneRunWithItsSpacesAndOneUnderline()
    {
        // "A" before and after a space is kerned in Arimo, so the spaces of this text have kerning on both sides.
        string sentence = string.Join(" ", Enumerable.Repeat("A VAT", 14));
        var doc = new Document();
        var paragraph = doc.AddSection().AddParagraph();
        paragraph.AddText(sentence, Underlined);
        paragraph.Alignment = TextAlignment.Justify;
        paragraph.RightIndent = Right - Left - 200;
        byte[] pdf = doc.Render().ToArray();
        var page = PageContent.OfAll(pdf)[0];

        True(page.Texts.Count >= 2, "the text needs more than one line");
        Equal(sentence, string.Concat(page.Texts.Select(text => text.Value)), "every line is one run with its spaces, and with the one it is broken at:");
        Equal(page.Texts.Count, page.Lines.Count, "one underline to a line:");
        for (int i = 0; i < page.Texts.Count; i++)
        {
            var (text, underline) = (page.Texts[i], page.Lines[i]);
            Near(Left, text.X, $"line {i + 1} starts at");
            // A full line ends at the right indent, as drawn: with its wider spaces and its kerning.
            if (i < page.Texts.Count - 1) Near(Left + 200, text.ShownRight, $"line {i + 1} ends at");
            Near(text.X, underline.X1, $"the underline of line {i + 1} starts at");
            Near(text.ShownRight, underline.X2, $"the underline of line {i + 1} ends at");
        }
        // Another reader gets the words with one space between them.
        Equal(sentence, IndependentReader.TextOf(pdf));
    }

    // ---- tabs ----------------------------------------------------------------------------------------------

    [Fact]
    public static void AnUnderlinedTabIsUnderlinedAsFarAsItGoes()
    {
        var doc = new Document();
        var section = doc.AddSection();
        // A left stop, the right edge with nothing after the tab, and a right stop with text after it.
        var toStop = section.AddParagraph().AddText("Name:\t", Underlined);
        toStop.TabStops.Add(new TabStop(200));
        var toEdge = section.AddParagraph().AddText("Name:\t", Underlined);
        toEdge.TabStops.Add(TabStop.RightEdge());
        var toText = section.AddParagraph().AddText("Name:\t", Underlined).AddText("Date:");
        toText.TabStops.Add(new TabStop(300, TabAlignment.Right));
        // A tab that is underlined between text that is not, in red at 18 points, and such text for comparison.
        var red = new TextStyle { Underline = true, Color = PdfColor.Red, FontSize = 18 };
        section.AddParagraph().AddText("from").AddText("\t", red).AddText("to");
        section.AddParagraph().AddText("word", red);
        // Underlines that differ in colour or in size are lines of their own, end to end.
        section.AddParagraph().AddText("ink", Underlined).AddText("\t", new TextStyle { Underline = true, Color = PdfColor.Red }).AddText("\t", red);
        byte[] pdf = doc.Render().ToArray();
        var page = PageContent.OfAll(pdf)[0];
        var lines = page.Lines.OrderBy(line => line.Y1).ToList();

        var last = lines.Skip(5).OrderBy(line => line.X1).ToList();
        Equal("black 0.6111 in the text, red 0.6111 beside it, red 1 beside it", string.Join(", ", last.Select(line =>
            $"{(line.Color == PdfColor.Red ? "red" : "black")} {line.Width} {(line.Artifact is null ? "in the text" : "beside it")}")), "the underlines that differ:");
        Near(last[0].X2, last[1].X1, "the second of them starts at");
        Near(last[1].X2, last[2].X1, "the third of them starts at");

        // One stroke under the text and its tab together, in the content of the text.
        lines = lines.Take(5).ToList();
        Assert.All(lines.Take(3), line => Equal((Left, Pen, PdfColor.Black, (string?)null), (Math.Round(line.X1, 2), line.Width, line.Color, line.Artifact)));
        Near(Left + 200, lines[0].X2, "at a left stop the underline ends at the stop:");
        Near(Right, lines[1].X2, "with nothing after it the tab ends at the right edge, and its underline:");
        var date = page.Texts.Single(text => text.Shown == "Date:");
        Near(Left + 300, date.Right, "the text after the tab ends at its right stop:");
        Near(date.X, lines[2].X2, "the underline ends where the text after the tab starts:");

        // A tab alone: from the end of the text before it to the start of the text after it, as decoration. It is
        // where the underline of text in its style is, as wide and in its colour.
        var (from, to, word) = (page.Texts.Single(text => text.Shown == "from"), page.Texts.Single(text => text.Value == "to"), page.Texts.Single(text => text.Value == "word"));
        Near(from.ShownRight, lines[3].X1, "the underline of a tab starts where the tab does:");
        Near(to.X, lines[3].X2, "the underline of a tab ends where the tab does:");
        Equal("", lines[3].Artifact, "a line under a tab alone is decoration:");
        Equal((lines[4].Width, lines[4].Color, Math.Round(lines[4].Y1 - word.Y, 3)), (lines[3].Width, lines[3].Color, Math.Round(lines[3].Y1 - from.Y, 3)));
        Equal((1.0, PdfColor.Red), (lines[3].Width, lines[3].Color));
        // Another reader gets the text on both sides of the line in its order.
        Assert.Contains("Name: Date: from to word", IndependentReader.TextOf(pdf));
    }

    [Fact]
    public static void ATabBeforeUnderlinedTextIsUnderlinedWithIt()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph().AddText("\tsigned", Underlined).TabStops.Add(new TabStop(100));
        var page = Page(doc);
        var (text, underline) = (page.Texts.Single(), page.Lines.Single());

        // One stroke from where the tab starts to where the text ends, in the content of the text.
        Near(Left + 100, text.X, "the text starts at its tab stop:");
        Equal((Left, Math.Round(text.Right, 2), (string?)null), (underline.X1, Math.Round(underline.X2, 2), underline.Artifact));
    }

    [Fact]
    public static void ALeaderAndAnUnderlineAreBothDrawn()
    {
        var doc = new Document();
        var paragraph = doc.AddSection().AddParagraph().AddText("Item").AddText("\t", Underlined).AddText("9.50");
        paragraph.TabStops.Add(TabStop.RightEdge(TabLeader.Dots));
        var page = Page(doc);
        var (item, price) = (page.Texts.First(), page.Texts.Last());

        Near(Right, price.Right, "the price ends at the right edge:");
        var underline = Assert.Single(page.Lines);
        Equal((Math.Round(item.ShownRight, 2), Math.Round(price.X, 2), ""), (Math.Round(underline.X1, 2), Math.Round(underline.X2, 2), underline.Artifact));
        var dots = page.Dots;
        True(dots.Count > 50, $"there are {dots.Count} leader dots");
        // Each dot starts after the item and ends 2 points before the tab does, so 2 points before the price at least, to 0.01 points.
        Equal(PdfFontFamily.Arimo.Regular.Name, dots[0].Run.Font, "the font of the dots:");
        double width = PdfFontFamily.Arimo.Regular.GetAdvance('.') * dots[0].Run.Size;        Assert.All(dots, dot => True(dot.Run.Artifact == "" && dot.X > item.ShownRight && dot.X + width <= price.X - 2 + 0.01, "a dot is decoration, between the item and the price"));
    }

    [Fact]
    public static void NoTabEndsBeyondTheRightEdge()
    {
        static List<Piece> Tabs(string text) => Lines(new Paragraph(text), 300).First().Pieces.Where(piece => piece.IsTab).ToList();
        // Ten tabs in 300 points: eight of half an inch, one of what is left, and one that has no room.
        Equal("36, 72, 108, 144, 180, 216, 252, 288, 300, 300", string.Join(", ", Tabs("\t\t\t\t\t\t\t\t\t\tX").Select(tab => Math.Round(tab.X + tab.Width, 4))));
        // However many there are, and with spaces between them: nothing takes long, and no tab is wider than the line.
        Assert.All(Tabs(new string('\t', 20_000)), tab => True(tab.X + tab.Width <= 300, "a tab ends beyond the right edge"));
        // With spaces between them, a tab stops at the right edge at the furthest, and one that starts at or past
        // the edge has no width: only the spaces after the edge reach past it.
        Assert.All(Tabs(string.Concat(Enumerable.Repeat(" \t", 10_000))), tab =>
        {
            True(tab.Width <= 36 && tab.Width >= 0, "a tab is wider than half an inch");
            True(tab.X + tab.Width <= Math.Max(300, tab.X), "a tab ends beyond the right edge");
            if (tab.X >= 300) Equal(0.0, tab.Width, "the width of a tab that starts at the edge:");
        });
        // Spaces alone are the end of their paragraph, and words without number fill their lines.
        Equal(0, Lines(new Paragraph(new string(' ', 200_000)), 300).Single().Pieces.Count, "pieces of a line of spaces:");
        var many = Lines(new Paragraph(string.Concat(Enumerable.Repeat("word ", 20_000))), 300);
        Assert.All(many, line => Equal("word word word word word word word word word word", string.Concat(line.Pieces.Select(piece => piece.Text))));
    }

    [Fact]
    public static void SpacesAfterATabAtTheEdgeAreAllThatReachPastIt()
    {
        // 100 points of room and forty underlined tabs with a space before each. Three tabs reach 36, 72 and the
        // edge at 100; the 37 spaces after that one stay on the line and are drawn past the edge, and the tabs
        // between them have no width. The word after them has no room and starts the next line.
        var doc = new Document();
        var paragraph = doc.AddSection().AddParagraph();
        paragraph.RightIndent = Right - Left - 100;
        paragraph.AddText("x" + string.Concat(Enumerable.Repeat(" \t", 40)) + "  y", Underlined);
        var page = Page(doc);

        var lines = page.Lines.OrderBy(line => line.Y1).ToList();
        Equal(2, lines.Count, "underlines:");
        var space = page.Texts.First(text => text.Value == " ").Width;
        var past = page.Texts.Where(text => text.Value == " " && text.X >= Left + 100 - 0.01).ToList();
        Equal(37, past.Count, "spaces past the edge:");
        Near(Left + 100 + 37 * space, lines[0].X2, "the underline ends after the spaces past the edge:");
        Near(Left + 100 + 37 * space, past.Max(text => text.Right), "the last space ends:");
        Equal("y@0", Runs(page).Split('|').Last());

        var pieces = Lines(new Paragraph("x" + string.Concat(Enumerable.Repeat(" \t", 40)) + "  y"), 100,
            new ResolvedStyle(PdfFontFamily.Arimo, 11, PdfColor.Black, false, false, false)).First().Pieces;
        var tabs = pieces.Where(piece => piece.IsTab).ToList();
        Equal("36, 72, 100", string.Join(", ", tabs.Take(3).Select(tab => Math.Round(tab.X + tab.Width, 4))));
        Assert.All(tabs.Skip(3), tab => Equal(0.0, tab.Width, "the width of a tab past the edge:"));
    }

    // ---- the same lines everywhere -------------------------------------------------------------------------

    [Theory]
    [InlineData("cell")]
    [InlineData("label")]
    [InlineData("frame")]
    [InlineData("header")]
    [InlineData("footer")]
    public static void TheRulesHoldWhereverAParagraphIs(string where)
    {
        var doc = Listing();
        var section = doc.AddSection();
        section.AddParagraph("In the text of the section.");
        Table Sheet() { var table = section.AddTable(); table.AddColumn(200); return table; }
        BlockContainer container = where switch
        {
            "cell" => Sheet().AddRow("")[0],
            // A label of a sheet: a cell of a row with an exact height.
            "label" => ExactRow(Sheet())[0],
            "frame" => section.AddTextFrame(100, 300, 200).Content,
            "header" => section.Header,
            _ => section.Footer,
        };
        static TableRow ExactRow(Table table) { var row = table.AddRow(""); row.Height = 72; return row; }
        container.AddParagraph("1007");
        container.AddParagraph().AddText("  7 ").AddText("\t", Underlined).AddText("to   ").AddText("end\nA  B");
        var page = Page(doc);
        var texts = page.Texts.SkipWhile(text => text.Value != "1007").ToList();
        double start = texts[0].X;

        // The line starts with its two spaces where the line above it starts, so the two 7s are in one column.
        // Its line ends in tagged content with the space for those who read by the tags; headers and footers are decoration.
        string end = where is "header" or "footer" ? "end" : "end ";
        Equal($"1007@0|  7 @0|to   {end}@36|A  B@0", string.Join("|", texts.Take(4).Select(text => $"{text.Value}@{Math.Round(text.X - start, 2)}")));
        // The tab between them is underlined from its start to its end.
        var underline = Assert.Single(page.Lines, line => line.Width == Math.Round(10 / 18.0, 4));
        Equal((24.0, 36.0), (Math.Round(underline.X1 - start, 2), Math.Round(underline.X2 - start, 2)));
    }
}

using System.Text;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Fonts for the characters another font lacks (NUXPDF-194): <see cref="PdfFontFamily.WithFallback"/> for a document and
/// <see cref="PdfFont.WithFallback"/> for drawing. The fonts with Japanese characters and emoji are made here from DejaVu Sans, whose lines
/// are higher than Arimo's: each character looks like a Latin letter.
/// </summary>
public static class FallbackFontTests
{
    private const string Kanji = "\u5C71\u7530\u592A\u90CE\u4E2D\u82B1\u5B50";      // yama ta ta rou naka hana ko
    private const string Yamada = "\u5C71\u7530", Tarou = "\u592A\u90CE", Check = "\u2713";
    private const string Thumb = "\U0001F44D", Dark = "\U0001F3FF";

    private static readonly byte[] DejaVu = File.ReadAllBytes(Asset("DejaVuSans.ttf"));
    private static readonly PdfFontFace Arimo = PdfFontFamily.Arimo.Regular;
    private static readonly PdfFontFace Japanese = Made("Test Kanji", Kanji + "()\u300C\u300D\u3001 -");
    private static readonly PdfFontFace Checks = Made("Test Checks", Check + "\u2605 " + Thumb);
    private static readonly PdfFontFace Emoji = Made("Test Emoji", Thumb + Dark + "\U0001F1EF\U0001F1F5\u2640\U0001F3C3\u20E3" + "1");
    private static readonly PdfFontFamily JapaneseFamily = new(Japanese, bold: Made("Test Kanji", Kanji + "()\u300C\u300D\u3001 ", "Bold"));
    private static readonly PdfFontFamily Text = PdfFontFamily.Arimo.WithFallback(JapaneseFamily, new PdfFontFamily(Checks));

    private static PdfFontFace Made(string family, string characters, string style = "Regular") => PdfFontFace.FromBytes(TestFonts.WithCharacters(DejaVu, family, characters, style));

    private static byte[] Saved(Document doc) => TestOutput.Record(doc.Render().ToArray());

    private static (byte[] Pdf, PageContent Page) Laid(Action<Section> add, PdfFontFamily? font = null, bool tagged = false, double width = 400)
    {
        var doc = new Document { Title = "Test", Font = font ?? Text, FontSize = 12, Tagged = tagged };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(width, 5000), Margins = new Margins(20) };
        add(section);
        var pdf = Saved(doc);
        Assert.Empty(doc.Warnings);
        return (pdf, PageContent.OfAll(pdf)[0]);
    }

    // The parts of a text, each with the number of its font: 0 is the one asked for.
    private static string Parts(string text, params PdfFontFace[] others)
    {
        var font = new PdfFont(Arimo, 10).WithFallback(others);
        return string.Join("|", font.Parts(text).Select(part => (ReferenceEquals(part.Font.Face, Arimo) ? 0 : Array.IndexOf(others, part.Font.Face) + 1) + ":" + part.Text));
    }

    // ---- how a text is divided -------------------------------------------------------------------

    [Theory]
    [InlineData("Ada Winter", "0:Ada Winter")]
    [InlineData("Ada " + Yamada, "0:Ada |1:" + Yamada)]
    // A space or a mark between two characters of one font is from that font, and so is a bracket whose partner is.
    [InlineData(Yamada + " " + Tarou, "1:" + Yamada + " " + Tarou)]
    [InlineData(Yamada + "(" + Tarou + ") Works", "1:" + Yamada + "(" + Tarou + ")|0: Works")]
    [InlineData("A (" + Yamada + ")" + Tarou, "0:A |1:(" + Yamada + ")" + Tarou)]
    [InlineData("Tanaka (" + Yamada + ")", "0:Tanaka (|1:" + Yamada + "|0:)")]
    [InlineData(Yamada + "(Taro) " + Tarou, "1:" + Yamada + "|0:(Taro) |1:" + Tarou)]
    [InlineData(Yamada + "((a) " + Tarou + ") x", "1:" + Yamada + "|0:((a) |1:" + Tarou + "|0:) x")]
    [InlineData(Yamada + "(" + Tarou + "] x", "1:" + Yamada + "(" + Tarou + "|0:] x")]
    [InlineData(")" + Yamada + "(", "0:)|1:" + Yamada + "|0:(")]
    // One that the other font lacks stays, and so do letters, digits and signs that the asked font has.
    [InlineData(Yamada + "! " + Tarou, "1:" + Yamada + "|0:!|1: " + Tarou)]
    [InlineData(Yamada + "a" + Tarou, "1:" + Yamada + "|0:a|1:" + Tarou)]
    [InlineData(Yamada + "+" + Tarou, "1:" + Yamada + "|0:+|1:" + Tarou)]
    // Each from the first that has it; the space between two of them is of neither.
    [InlineData(Yamada + " " + Check, "1:" + Yamada + "|0: |2:" + Check)]
    [InlineData("", "")]
    // No font has it.
    [InlineData("a\u65E5b", "0:a\u65E5b")]
    // What is not drawn does not divide a text.
    [InlineData(Yamada + "\u200B" + Tarou, "1:" + Yamada + "\u200B" + Tarou)]
    [InlineData(Yamada + "\u00AD" + Tarou, "1:" + Yamada + "\u00AD" + Tarou)]
    public static void EachCharacterIsFromTheFirstFontThatHasIt(string text, string parts) => Equal(parts, Parts(text, Japanese, Checks));

    [Fact]
    public static void WhatMakesOneCharacterIsNeverDivided()
    {
        // The accent alone is in no font here, and the letter with it is in the asked one.
        Equal("0:Zoe\u0308 ", Parts("Zoe\u0308 ", Japanese));
        // The thumb is in the font asked first, and with its color of skin only in the other.
        Equal("1:" + Thumb + "|0: |2:" + Thumb + Dark, Parts(Thumb + " " + Thumb + Dark, Checks, Emoji));
        // A flag; a digit in a key cap, whose digit the asked font has; a joined sequence.
        Equal("0:a |2:\U0001F1EF\U0001F1F5", Parts("a \U0001F1EF\U0001F1F5", Checks, Emoji));
        Equal("0:1 |1:1\uFE0F\u20E3", Parts("1 1\uFE0F\u20E3", Emoji));
        Equal("1:\U0001F3C3\u200D\u2640\uFE0F", Parts("\U0001F3C3\u200D\u2640\uFE0F", Emoji));
        // Nor in a document, where what shows nothing is taken out of a word before it is laid out: a font with the woman's sign alone comes first here.
        var sign = Made("Test Sign", "\u2640");
        var (_, page) = Laid(s => s.AddParagraph("Run \U0001F3C3\u200D\u2640\uFE0F."), PdfFontFamily.Arimo.WithFallback(new PdfFontFamily(sign), new PdfFontFamily(Emoji)));
        Equal("Arimo-Regular:Run |TestEmoji-Regular:\U0001F3C3\u2640|Arimo-Regular:.", string.Join("|", page.Texts.Select(text => text.Font + ":" + text.Value)));
        // Nor where the program gave the parts of it apart, in two formattings.
        (_, page) = Laid(s => s.AddParagraph(Thumb).AddText(Dark, new TextStyle { Color = PdfColor.Red }), PdfFontFamily.Arimo.WithFallback(new PdfFontFamily(Checks), new PdfFontFamily(Emoji)));
        Assert.All(page.Texts, text => Equal("TestEmoji-Regular", text.Font));
    }

    [Fact]
    public static void AMarkThatEveryFontDrawsBesideItsLetterIsDrawnWithTheLetter()
    {
        // The font has both and no character that is both. Better so than two boxes, and the warning is that for such a mark.
        var georgian = new PdfFontFamily(Made("Test Marks", "\u10D0\u0302"));
        var font = new PdfFont(Arimo, 10).WithFallback(georgian.Regular);
        Equal("\u10D0\u0302", font.Parts("a\u10D0\u0302").Last().Text);
        Assert.Same(georgian.Regular, font.Parts("a\u10D0\u0302").Last().Font.Face);
    }

    [Fact]
    public static void AJoinedEmojiWhosePartsAreInSeveralFontsIsDrawnAndMeasuredInThose()
    {
        // The star is in one font, the thumb in the other, and the two joined in neither.
        var emoji = Made("Test Emoji Alone", Thumb);
        const string Joined = "\u2605\u200D" + Thumb;
        Equal("0:a |1:\u2605\u200D|2:" + Thumb + "|0: b", Parts("a " + Joined + " b", Made("Test Star", "\u2605"), emoji));
        // What no font has is still a box of the font asked for.
        Equal("0:\u65E5\u200D|1:" + Thumb, Parts("\u65E5\u200D" + Thumb, emoji));
        var family = PdfFontFamily.Arimo.WithFallback(new PdfFontFamily(Made("Test Star", "\u2605")), new PdfFontFamily(emoji));
        var (_, page) = Laid(s => s.AddParagraph("End " + Joined).Alignment = TextAlignment.Right, family);
        Equal("Arimo-Regular:End |TestStar-Regular:\u2605|TestEmojiAlone-Regular:" + Thumb, string.Join("|", page.Texts.Select(text => text.Font + ":" + text.Value)));
        Near(380, page.Texts[^1].Right, "the end of the line");
    }

    [Fact]
    public static void ANumberThatNoFontHasAllOfIsMeasuredInTheFontItIsDrawnIn()
    {
        // A page number stays in one font. Here the first has the "1" of 17 and the other the "7", so the "7" is a box of the first.
        var doc = new Document { Font = new PdfFontFamily(Made("Test One", "1 End")).WithFallback(new PdfFontFamily(Made("Test Seven", "7"))), FontSize = 12 };
        var section = doc.AddSection();
        section.FirstPageNumber = 17;
        section.PageSetup = new PageSetup { Size = new PageSize(400, 400), Margins = new Margins(20) };
        section.AddParagraph("End ").AddPageNumber().Alignment = TextAlignment.Right;
        var runs = PageContent.OfAll(Saved(doc))[0].Texts;
        Assert.All(runs, run => Equal("TestOne-Regular", run.Font));
        Near(380, runs[^1].Right, "the end of the line");
        Assert.Contains("neither has its fallback font TestSeven", Assert.Single(doc.Warnings).Message);
    }

    [Fact]
    public static void AWordInAFontWithoutOthersBreaksAsInAnyParagraph()
    {
        // The mark of direction shows nothing, and the line can break at the hyphen before it.
        var cousine = new TextStyle { Font = PdfFontFamily.Cousine };
        string Lines(string first)
        {
            var (_, page) = Laid(s => s.AddParagraph(first).AddText("aaaaaaaaaa-\u200Ebbbbbbbbbb", cousine), width: 140);
            return string.Join("|", page.Texts.GroupBy(text => text.Y).Select(line => string.Concat(line.Select(text => text.Value))));
        }
        Equal("Y aaaaaaaaaa-|bbbbbbbbbb", Lines("Y "));
        Equal(Yamada[..1] + " aaaaaaaaaa-|bbbbbbbbbb", Lines(Yamada[..1] + " "));
    }

    [Fact]
    public static void TheDotsOfALeaderAreFromTheFirstFontThatHasADot()
    {
        var (_, page) = Laid(s =>
        {
            var p = s.AddParagraph(Yamada).AddTab().AddText(Tarou);
            p.TabStops.Add(TabStop.RightEdge(TabLeader.Dots));
        }, JapaneseFamily.WithFallback(PdfFontFamily.Cousine));
        var dots = page.Texts.Single(text => text.Value.Contains('.'));
        Equal("Cousine-Regular", dots.Font);
        Near(380, page.Texts[^1].Right, "the end of the line");
        True(dots.Right < page.Texts[^1].X, "the dots end before the text after them");
    }

    [Fact]
    public static void ABoldFaceThatLacksACharacterIsHelpedByAFamilyOfTheRegularOne()
    {
        var gap = new PdfFontFamily(Checks, bold: Made("Test Checks", "\u2605", "Bold"));
        var doc = new Document { Font = PdfFontFamily.Arimo.WithFallback(gap) };
        doc.AddSection().AddParagraph().AddBold(Check);
        doc.Render();
        Equal(1, doc.Warnings.Count);
        var (_, page) = Laid(s => s.AddParagraph().AddBold(Check), PdfFontFamily.Arimo.WithFallback(gap, new PdfFontFamily(Checks)));
        Equal("TestChecks-Regular", page.Texts.Single().Font);
    }

    [Theory]
    [InlineData("COLR")]
    [InlineData("SVG ")]
    [InlineData("sbix")]
    [InlineData("CBDT")]
    public static void ACharacterThatAFontHasOnlyInColorIsMissingFromIt(string table)
    {
        // NUXPDF-230. The thumb and the digit are empty; the star has an outline.
        const string Blank = Thumb + "1 \u00A0\u2003\u2800\uFFFC";
        var color = PdfFontFace.FromBytes(TestFonts.WithEmptyGlyphs(DejaVu, "Test Color", Blank + Check + "\u2605", Blank, table));
        Assert.False(color.CanDisplay(Thumb));
        Assert.False(color.CanDisplay("1"));
        // What is meant to be empty is there, and what shows nothing is never missing.
        True(color.CanDisplay("\u2605 \u00A0\u2003\u2800\uFFFC\u200D\uFE0F" + Check), "blanks and outlines");

        // Alone: the box, and a warning.
        var doc = new Document { Font = new PdfFontFamily(color) };
        doc.AddSection().AddParagraph("\u2605 " + Thumb);
        doc.Render();
        string message = Assert.Single(doc.Warnings).Message;
        Assert.StartsWith($"The font TestColor-Regular has the character '{Thumb}' (U+1F44D) only in color, which NuxPdf does not draw. It is first drawn on page 1", message);
        Assert.Contains("Use a font that has the character as an outline, or keep this one", message);
        // With others that have it no better, or only in color: the message says which font has it so.
        string Warning(PdfFontFamily font)
        {
            var other = new Document { Font = font };
            other.AddSection().AddParagraph(Thumb);
            other.Render();
            return Assert.Single(other.Warnings).Message;
        }
        var kanji = new PdfFontFamily(Japanese);
        Assert.Contains("only in color, which NuxPdf does not draw, and its fallback font TestKanji-Regular has no outline of it either.", Warning(new PdfFontFamily(color).WithFallback(kanji)));
        Assert.Contains("only in color, which NuxPdf does not draw, and none of its fallback fonts TestKanji-Regular and Arimo-Regular has an outline of it.", Warning(new PdfFontFamily(color).WithFallback(kanji, PdfFontFamily.Arimo)));
        message = Warning(PdfFontFamily.Arimo.WithFallback(new PdfFontFamily(color)));
        Assert.Contains($"Arimo-Regular has no glyph for the character '{Thumb}' (U+1F44D), and neither has its fallback font TestColor-Regular.", message);
        Assert.Contains(" TestColor-Regular has the character only in color, which NuxPdf does not draw. Add a font that has the character as an outline to the fallback fonts", message);
        // With another font that has it, on either side: that one draws it, and the digits stay readable.
        foreach (var family in new[] { new PdfFontFamily(color).WithFallback(new PdfFontFamily(Emoji)), PdfFontFamily.Arimo.WithFallback(new PdfFontFamily(color), new PdfFontFamily(Emoji)) })
        {
            var (_, page) = Laid(s => s.AddParagraph("1" + Thumb), family);
            Equal("1" + Thumb, string.Concat(page.Texts.Select(text => text.Value)));
            Equal("TestEmoji-Regular", page.Texts[^1].Font);
        }
    }

    [Fact]
    public static void AnEmptyGlyphOfAFontWithoutColorIsDrawnAsBefore()
    {
        var plain = PdfFontFace.FromBytes(TestFonts.WithEmptyGlyphs(DejaVu, "Test Plain", Thumb + Check, Thumb, table: null));
        True(plain.CanDisplay(Thumb + Check), "all characters");
    }

    [Fact]
    public static void AMarkInATextOfItsOwnIsTakenWithItsLetterFromTheFontThatHasBothAsOne()
    {
        // Each of the two texts alone is in the asked font, which has the letter and the mark and not the one character for both, and does not say where the mark goes.
        var family = new PdfFontFamily(Made("Test Apart", "\u304B\u3099x\u0308")).WithFallback(new PdfFontFamily(Made("Test Joined", "\u304C\u1E8D")));
        var (_, page) = Laid(s => s.AddParagraph("\u304B").AddText("\u3099").AddText("\u304B"), family);
        Equal("TestJoined-Regular:\u304C|TestApart-Regular:\u304B", string.Join("|", page.Texts.Select(text => text.Font + ":" + text.Value)));
        // An accent of a Latin letter it can place, so the letter stays in the font that was asked for (NUXPDF-279).
        (_, page) = Laid(s => s.AddParagraph("x").AddText("\u0308").AddText("x"), family);
        Assert.All(page.Texts, text => Equal("TestApart-Regular", text.Font));
    }

    [Fact]
    public static void ASoftHyphenIsOnlyInAFontWithAHyphen()
    {
        var without = Made("Test Without", Kanji);
        Equal("1:" + Yamada + "|0:\u00AD|1:" + Tarou, Parts(Yamada + "\u00AD" + Tarou, without));
        // Both ways the line ends with a hyphen. The word joiner keeps the line from ending one sign later.
        foreach (var (face, hyphen) in new[] { (without, "Arimo-Regular"), (Japanese, "TestKanji-Regular") })
        {
            var (_, page) = Laid(s => s.AddParagraph("Name: " + Yamada + "\u00AD" + Tarou[0] + "\u2060" + Tarou[1]), PdfFontFamily.Arimo.WithFallback(new PdfFontFamily(face)), width: 40 + 65);
            var drawn = page.Texts.Single(text => text.ActualText == "\u00AD");
            Equal("-", drawn.Value);
            Equal(hyphen, drawn.Font);
        }
    }

    // ---- the line --------------------------------------------------------------------------------

    [Fact]
    public static void AnotherFontChangesNeitherTheHeightOfALineNorItsBaseline()
    {
        const string Latin = "Words of Latin text that go on for some lines of the page. ";
        foreach (var style in new[] { new TextStyle(), new TextStyle { Bold = true }, new TextStyle { Superscript = true }, new TextStyle { Size = 20 } })
        {
            void Add(Section s, string word)
            {
                s.AddParagraph().AddText(word, style).AddText(" " + Latin + Latin + Latin);
                var table = s.AddTable();
                table.AddRow("1", word);
                s.AddParagraph("After it.");
            }
            var with = Laid(s => Add(s, Yamada + " " + Check)).Page;
            var without = Laid(s => Add(s, "Name x")).Page;
            Equal(Places(without), Places(with), "the lines");
        }
        // The same text in a family that is given for it makes the line higher, as it did.
        True(Places(Laid(s => s.AddParagraph(Latin + Latin).AddText(Yamada, new TextStyle { Font = JapaneseFamily }).AddText(Latin)).Page) != Places(Laid(s => s.AddParagraph(Latin + Latin + Yamada + Latin)).Page), "a font of its own");

        static string Places(PageContent page) => string.Join(" ", page.Texts.Select(text => Math.Round(text.Y, 2)).Distinct());
    }

    [Fact]
    public static void TheLetterAfterAnotherFontStandsWhereThatEnds()
    {
        var (_, page) = Laid(s => s.AddParagraph("Name " + Yamada + " " + Tarou + " and " + Check + "."));
        Equal(5, page.Texts.Count, "runs:");
        for (int i = 1; i < page.Texts.Count; i++) Near(page.Texts[i - 1].Right, page.Texts[i].X, "the start of run " + i);
        Equal("Name |" + Yamada + " " + Tarou + "| and |" + Check + "|.", string.Join("|", page.Texts.Select(text => text.Value)));
    }

    [Fact]
    public static void BoldAndItalicAreOfTheOtherFontToo()
    {
        var (pdf, page) = Laid(s => s.AddParagraph().AddBold(Yamada + " " + Check).AddItalic(Yamada));
        Equal("TestKanji-Bold, Arimo-Bold, TestChecks-Regular, TestKanji-Regular", string.Join(", ", page.Texts.Select(text => text.Font)));
        string content = ContentOf(PdfDocument.Open(pdf).Pages[0]);
        // The check mark is thickened and the second name slanted, as their families have no such face.
        Equal(1, content.Split("2 Tr").Length - 1, "thickened:");
        Equal(1, content.Split("1 0 0.2126 -1").Length - 1, "slanted:");
    }

    [Fact]
    public static void TheLineUnderATextIsOneStroke()
    {
        var (_, page) = Laid(s => s.AddParagraph("See ").AddText("the " + Yamada + " " + Check, new TextStyle { Underline = true }));
        var line = Assert.Single(page.Lines);
        Near(page.Texts[1].X, line.X1, "its start");
        Near(page.Texts[^1].Right, line.X2, "its end");
    }

    [Fact]
    public static void WordsOfTwoFontsAreJustifiedAndAlignedAsOthers()
    {
        string text = string.Join(" ", Enumerable.Repeat("some " + Yamada + " " + Tarou + " words" + Check, 12));
        foreach (var alignment in Enum.GetValues<TextAlignment>())
        {
            var (_, page) = Laid(s => s.AddParagraph(text).Alignment = alignment);
            var lines = page.Texts.GroupBy(run => run.Y).ToList();
            True(lines.Count > 3, "lines");
            foreach (var line in lines.SkipLast(1))
            {
                if (alignment != TextAlignment.Left) True(alignment == TextAlignment.Center || Math.Abs(line.Last().ShownRight - 380) < 0.02, "the right edge: " + line.Last().ShownRight);
                if (alignment is TextAlignment.Left or TextAlignment.Justify) Near(20, line.First().X, "the left edge");
                var runs = line.ToList();
                for (int i = 1; i < runs.Count; i++) True(Math.Abs(runs[i - 1].Right - runs[i].X) < 0.02, "no gap between two fonts");
            }
            Equal(text, string.Join(" ", lines.Select(line => string.Concat(line.Select(run => run.Value)).Trim())));
        }
    }

    // ---- links and tags --------------------------------------------------------------------------

    [Fact]
    public static void ALinkOverSeveralFontsHasOneAreaForEachLineAndOneTag()
    {
        string words = Yamada + " site " + Check;
        var (bytes, page) = Laid(s => s.AddParagraph("See ").AddLink(words, "https://example.org/").AddText("."), tagged: true);
        var pdf = PdfDocument.Open(bytes);
        Equal("Document[P[\"See \" Link[\"" + words + "\" @1] \".\"]]", TagTree.Of(pdf));
        var link = (PdfDictionary)Assert.Single(pdf.Pages[0].Dictionary.GetArray("Annots")!.Items).Resolve();
        Equal(words, link.GetText("Contents"));
        var area = link.GetArray("Rect")!;
        Near(page.Texts[1].X, area.Number(0), "its left edge");
        Near(page.Texts[^2].Right, area.Number(2), "its right edge");

        // Over two lines, two areas. One in a header, and one without tags, are as many.
        string both = Yamada + " site, the longest name of all " + Check + " there is";
        foreach (bool tagged in new[] { true, false })
        {
            pdf = PdfDocument.Open(Laid(s => { s.AddParagraph().AddLink(both, "https://example.org/"); s.Header.AddParagraph().AddLink(words, "https://example.org/"); }, tagged: tagged, width: 180).Pdf);
            Equal(words + "|" + Yamada + " site, the longest name|of all " + Check + " there is",
                string.Join("|", pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => ((PdfDictionary)item.Resolve()).GetText("Contents")).OrderBy(text => text != words)));
        }
        // Another formatting inside a link has an area of its own, as it has without this.
        pdf = PdfDocument.Open(Laid(s => s.AddParagraph().AddLink("The " + Yamada, "https://example.org/", new TextStyle { Bold = true }).AddLink(" site " + Check, "https://example.org/")).Pdf);
        Equal(2, pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Count, "areas of two formattings:");
    }

    [Fact]
    public static void AReaderGetsTheTextAsItWasWritten()
    {
        Assert.SkipWhen(IndependentReader.Name is null, "No independent reader is installed.");
        string[] texts = ["Ada " + Yamada + " " + Tarou + " and " + Check, Yamada + "(" + Tarou + ") Works", "Tanaka (" + Yamada + ")", "Zo\u00EB " + Check + Check + " end"];
        var (pdf, _) = Laid(s => { foreach (string text in texts) s.AddParagraph(text); }, tagged: true);
        Equal(string.Join(" ", texts), IndependentReader.TextOf(pdf).Trim());
    }

    // ---- warnings, and what is embedded ----------------------------------------------------------

    [Fact]
    public static void ACharacterThatNoFontHasIsListedWithTheFontsThatWereAsked()
    {
        var doc = new Document { Font = Text };
        doc.AddSection().AddParagraph("a \u65E5 b " + Yamada + " \u65E5");
        doc.Render();
        string message = Assert.Single(doc.Warnings).Message;
        Assert.StartsWith("The font Arimo-Regular has no glyph for the character '\u65E5' (U+65E5), and neither has any of its fallback fonts TestKanji-Regular and TestChecks-Regular. It is first drawn on page 1", message);
        Assert.Contains("Add a font that has the character to the fallback fonts (PdfFontFamily.WithFallback, or PdfFont.WithFallback for text that is drawn)", message);

        var pdf = new PdfDocument();
        pdf.AddPage().Graphics.DrawString("\u65E5 " + Yamada, new PdfFont(PdfFontFace.Helvetica, 12).WithFallback(Japanese), PdfColor.Black, 50, 50);
        Assert.StartsWith("The standard font Helvetica cannot show the character '\u65E5' (U+65E5): the standard fonts have only the characters of Windows-1252, and neither has its fallback font TestKanji-Regular. ",
            Assert.Single(pdf.Warnings).Message);
    }

    [Fact]
    public static void AFontIsEmbeddedOnceAndOnlyWhenACharacterIsFromIt()
    {
        // In three families, and drawn with: one font.
        var other = PdfFontFamily.Tinos.WithFallback(JapaneseFamily);
        var doc = new Document { Font = Text };
        doc.AddSection().AddParagraph(Yamada).AddText(Yamada, new TextStyle { Font = other }).AddText(Tarou, new TextStyle { Font = JapaneseFamily });
        var pdf = doc.Render();
        pdf.Pages[0].Graphics.DrawString(Kanji, new PdfFont(Arimo, 12).WithFallback(Checks, JapaneseFamily.Regular), PdfColor.Black, 50, 500);
        Assert.Single(FontPrograms(TestOutput.Record(pdf.ToArray())));
    }

    [Fact]
    public static void AFontFileIsLoadedOnlyWhenItIsAsked()
    {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ttf");
        File.WriteAllBytes(file, TestFonts.WithCharacters(DejaVu, "Test Late", Kanji));
        var late = new PdfFontCollection().AddFile(file).GetFamily("Test Late");
        File.Delete(file);
        var family = PdfFontFamily.Arimo.WithFallback(late);
        Laid(s => { s.AddParagraph("Latin text and a list"); s.AddBullet("One"); }, family);
        Assert.ThrowsAny<IOException>(() => Laid(s => s.AddParagraph(Yamada), family));
    }

    // ---- what changes nothing --------------------------------------------------------------------

    [Fact]
    public static void TextThatTheFontHasIsDrawnByteForByteAsWithoutTheOthers()
    {
        foreach (string name in new[] { ReferenceDocuments.Labels, ReferenceDocuments.Report, ReferenceDocuments.Signatures, ReferenceDocuments.Listing, ReferenceDocuments.Form })
        {
            byte[] Of(PdfFontFamily font)
            {
                var doc = ReferenceDocuments.Build(name);
                doc.Font = font;
                var pdf = doc.Render();
                pdf.Reproducible = true;
                return pdf.ToArray();
            }
            True(Of(PdfFontFamily.Arimo).AsSpan().SequenceEqual(Of(Text)), $"{name} is another");
        }
    }

    [Fact]
    public static void WithFallbackMakesANewFamilyAndLeavesTheOldOnes()
    {
        Assert.Null(PdfFontFamily.Arimo.Fallback);
        Assert.Same(PdfFontFamily.Arimo, PdfFontFamily.Arimo.WithFallback());
        Assert.Same(PdfFontFamily.Arimo.Bold, Text.Bold);
        Equal("Arimo", Text.Name);
        // Asked after those that are there, and each with its own.
        var longer = PdfFontFamily.Tinos.WithFallback(PdfFontFamily.Cousine).WithFallback(Text);
        Equal("Cousine, Arimo, Test Kanji, Test Checks", string.Join(", ", longer.Fallback!.Select(family => family.Name)));
        Throws<ArgumentNullException>(() => PdfFontFamily.Arimo.WithFallback(null!));
        Throws<ArgumentNullException>(() => PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Tinos, null!));

        var font = new PdfFont(Arimo, 12);
        Assert.Same(font, font.WithFallback());
        var both = font.WithFallback(Checks).WithFallback(Japanese);
        Equal("0:a |1:" + Check + "|0: |2:" + Yamada, string.Join("|", both.Parts("a " + Check + " " + Yamada).Select(part => (part.Font.Face == Arimo ? 0 : part.Font.Face == Checks ? 1 : 2) + ":" + part.Text)));
        Assert.Same(Arimo, both.Face);
        Equal((font.Ascent, font.Descent, font.LineHeight), (both.Ascent, both.Descent, both.LineHeight));
        Throws<ArgumentNullException>(() => font.WithFallback(null!));
        Throws<ArgumentNullException>(() => font.WithFallback(Checks, null!));
    }

    // ---- drawing ---------------------------------------------------------------------------------

    [Fact]
    public static void DrawnTextIsAsWideAsItMeasures()
    {
        foreach (var plain in new[] { new PdfFont(Arimo, 14), new PdfFont(Arimo, 14) { SyntheticBold = true, SyntheticItalic = true }, new PdfFont(PdfFontFace.Helvetica, 14) })
        {
            var font = plain.WithFallback(Japanese, Checks);
            var pdf = new PdfDocument();
            var g = pdf.AddPage().Graphics;
            string text = "AVA " + Yamada + "(" + Tarou + ") Works\t" + Check + "\r\n" + Yamada;
            var size = g.MeasureString(text, font);
            Equal(plain.LineHeight, size.Height);
            g.DrawString(text, font, PdfColor.Black, 50, 100);
            double height = g.DrawText(text, font, PdfColor.Black, new PdfRect(50, 200, 400, 100));
            Near(2 * plain.LineHeight, height, "two lines");
            byte[] bytes = TestOutput.Record(pdf.ToArray());
            Assert.Empty(pdf.Warnings);
            var texts = PageContent.OfAll(bytes)[0].Texts;
            var line = texts.Where(run => run.Y == 100).ToList();
            Equal("AVA |" + Yamada + "(" + Tarou + ")| Works |" + Check + "| |" + Yamada, string.Join("|", line.Select(run => run.Value)));
            if (plain.Face == Arimo) Near(50 + size.Width, line[^1].Right, "where it ends");
            string content = ContentOf(pdf.Pages[0]);
            Equal(plain.SyntheticBold ? texts.Count : 0, content.Split("2 Tr").Length - 1, "thickened runs:");
            Equal(plain.SyntheticItalic ? texts.Count : 0, content.Split("0.2126").Length - 1, "slanted runs:");
            // DrawText divides the text as DrawString does.
            Equal(string.Concat(line.Take(2).Select(run => run.Value)), string.Concat(texts.Where(run => run.Y > 150).Take(2).Select(run => run.Value)));
        }
    }

    [Fact]
    public static void ACallThatIsRefusedDrawsNoneOfTheFonts()
    {
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        string before = g.ContentSoFar;
        // The first run would be on the page and the second beyond what a page can hold.
        var font = new PdfFont(Arimo, 2_000_000_000).WithFallback(Japanese);
        Throws<ArgumentOutOfRangeException>(() => g.DrawString("WWWWW" + Yamada, font, PdfColor.Black, 0, 0));
        Equal(before, g.ContentSoFar);
    }

    // ---- the other parts of a document -----------------------------------------------------------

    [Fact]
    public static void NumbersMarkersNotesAndCodesAreTakenFromAFontThatHasThem()
    {
        // A font with no letters and no digits is asked first.
        var family = new PdfFontFamily(Checks).WithFallback(PdfFontFamily.Tinos, JapaneseFamily);
        var (bytes, page) = Laid(s =>
        {
            s.FirstPageNumber = 7;
            s.Header.AddParagraph().AddPageNumber().AddText(" of ").AddPageCount();
            var item = s.AddParagraph("A list");
            item.ListMarker = "(" + Yamada + ")";
            item.LeftIndent = 60;
            s.AddParagraph("With a note").AddFootnote("The note " + Yamada);
            s.AddTable().AddRow("Page").Cells[0].AddParagraph().AddPageNumber();
            s.AddBarcode("AB-12");
        }, family, tagged: true);
        string text = string.Concat(page.Texts.Select(run => run.Value));
        foreach (string part in new[] { "7 of 7", "(" + Yamada + ")", "The note " + Yamada, "AB-12", "Page7" }) Assert.Contains(part, text);
        True(page.Texts.TrueForAll(run => run.Font is "Tinos-Regular" or "TestKanji-Regular" or "TestChecks-Regular"), "fonts");
        // The marker is one text for a screen reader.
        Assert.Contains("Lbl[\"(" + Yamada + ")\"]", TagTree.Of(PdfDocument.Open(bytes)));
    }

    [Fact]
    public static void TheMarkerOfAListIsMeasuredInTheFontsItIsDrawnIn()
    {
        const double size = 12, indent = 90;
        var (_, page) = Laid(s =>
        {
            var item = s.AddParagraph("Text");
            item.ListMarker = "No. " + Yamada + Check;
            item.LeftIndent = indent;
        });
        Equal("No. |" + Yamada + "|" + Check + "|Text", string.Join("|", page.Texts.Select(run => run.Value)));
        // It ends 0.4 of the size before the text, and each part starts where the one before it ends.
        Near(20 + indent - 0.4 * size, page.Texts[2].Right, "the end of the marker");
        for (int i = 1; i < 3; i++) Near(page.Texts[i - 1].Right, page.Texts[i].X, "a part of the marker");
    }

    [Fact]
    public static void AFieldKeepsItsOneFontAndItsLabelTakesTheOthers()
    {
        var doc = new Document { Font = Text };
        var section = doc.AddSection();
        section.AddTextField("name", Yamada + " name").Value = "Ada";
        section.AddCheckBox("paid", "Paid " + Check);
        section.AddParagraph("Again: ").AddTextField("again");
        var pdf = PdfDocument.Open(Saved(doc));
        Assert.Empty(doc.Warnings);
        string text = string.Concat(PageContent.Of(pdf.Pages[0]).Texts.Select(run => run.Value));
        Assert.Contains(Yamada + " name", text);
        Assert.Contains("Paid " + Check, text);
        Equal("Ada", pdf.Form!.Fields.Single(field => field.Name == "name").Value);
        // The fields have Arimo, in the resources of the form, and nothing of the others.
        var fonts = pdf.Catalog.GetDict("AcroForm")!.GetDict("DR")!.GetDict("Font")!;
        Assert.DoesNotContain(fonts.Entries.Keys, key => fonts.GetDict(key)!.GetName("BaseFont")!.Contains("Test", StringComparison.Ordinal));

        // A value that this one font lacks is warned about, as it is without other fonts.
        List<string> Warned(PdfFontFamily font)
        {
            var one = new Document { Font = font };
            one.AddSection().AddTextField("name", "Name").Value = Yamada;
            one.Render();
            return one.Warnings.Select(warning => warning.Message).ToList();
        }
        Assert.NotEmpty(Warned(Text));
        Equal(string.Join("\n", Warned(PdfFontFamily.Arimo)), string.Join("\n", Warned(Text)));
    }

    private sealed record Guest(string Name, bool Paid);

    [Fact]
    public static void ATableFromObjectsAStyleAndATableOfContentsTakeThem()
    {
        var guests = new[] { new Guest("Ada", true), new Guest(Yamada + " " + Tarou, false) };
        var doc = new Document { Title = "Guests", FontSize = 12 };
        doc.Styles.Add("Guest").Font = Text;
        var section = doc.AddSection();
        section.AddTableOfContents();
        section.AddHeading(Yamada).TextStyle.Font = Text;
        section.AddParagraph(Check + " styled").Style = "Guest";
        var table = section.AddTable<Guest>(System.Globalization.CultureInfo.InvariantCulture);
        table.AddColumn("Name", guest => guest.Name);
        table.AddColumn("Paid", guest => guest.Paid ? Check : "-");
        table.AddRows(guests, "Nobody");
        doc.Font = Text;
        var page = PageContent.OfAll(Saved(doc))[0];
        Assert.Empty(doc.Warnings);
        string text = string.Concat(page.Texts.Select(run => run.Value));
        foreach (string part in new[] { Yamada + " " + Tarou, Check + " styled", "Paid" + "Ada" + Check }) Assert.Contains(part, text);
        Equal(2, page.Texts.Count(run => run.Value.Trim() == Yamada), "the heading, and its line in the contents:");
    }

    [Fact]
    public static void RtfNamesTheFontThatWasAskedFor()
    {
        var doc = new Document { Font = Text };
        doc.AddSection().AddParagraph("Ada " + Yamada);
        string rtf = doc.ToRtf();
        Assert.Contains("Arimo", rtf);
        Assert.DoesNotContain("Test Kanji", rtf);
    }

    // ---- threads, and text of any kind -----------------------------------------------------------

    [Fact]
    public static void ManyThreadsShareAFamily()
    {
        var family = PdfFontFamily.Arimo.WithFallback(new PdfFontFamily(Made("Test Kanji", Kanji + "() ")), new PdfFontFamily(Checks));
        byte[] Make(int n)
        {
            var doc = new Document { Font = family };
            var section = doc.AddSection();
            for (int i = 0; i < 40; i++) section.AddParagraph($"{n} {Yamada}({Tarou}) {Check} number {i}");
            var pdf = doc.Render();
            pdf.Reproducible = true;
            return pdf.ToArray();
        }
        var made = new byte[16][];
        var threads = Enumerable.Range(0, made.Length).Select(n => new Thread(() => made[n] = Make(n % 4))).ToList();
        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());
        for (int n = 0; n < made.Length; n++) True(made[n] is not null && made[n].AsSpan().SequenceEqual(Make(n % 4)), $"document {n}");
    }

    [Fact]
    public static void RandomTextInSeveralFontsKeepsItsCharactersAndItsPlaces()
    {
        string[] pieces = [Yamada, Tarou, Check, "word", "a-long-word", " ", " ", " ", "(", ")", "\u300C", "\u300D", ", ", "\u00AD", "\u200B", Thumb, Thumb + Dark, "e\u0301", "\u3001", "\t", "\n", "1,597,655.41", "https://example.org/a/b", "\u0416\u0416"];
        var family = Text.WithFallback(new PdfFontFamily(Emoji));
        for (int seed = 0; seed < 400; seed++)
        {
            var r = new Random(seed);
            var written = new StringBuilder();
            var (_, page) = Laid(s =>
            {
                for (int n = 0; n < 3; n++)
                {
                    var p = s.AddParagraph();
                    p.Alignment = (TextAlignment)r.Next(4);
                    for (int k = r.Next(1, 4); k > 0; k--)
                    {
                        string text = string.Concat(Enumerable.Range(0, r.Next(1, 14)).Select(_ => pieces[r.Next(pieces.Length)]));
                        written.Append(text);
                        var style = new TextStyle { Bold = r.Next(3) == 0, Underline = r.Next(3) == 0, Size = r.Next(4) == 0 ? 7 + r.Next(12) : null };
                        if (r.Next(4) == 0) p.AddLink(text, "https://example.org/"); else p.AddText(text, style);
                    }
                }
            }, family, width: 60 + r.Next(400));
            static string Seen(string text) => string.Concat(text.Replace("e\u0301", "\u00E9").Where(c => c is not (' ' or '\t' or '\n' or '\u00AD' or '\u200B')));
            Equal(Seen(written.ToString()), Seen(string.Concat(page.Texts.Where(run => run.ActualText is null).Select(run => run.Value))), $"the text of document {seed}");
            // On a line each run starts where the one before it ends, or after a tab.
            foreach (var line in page.Texts.GroupBy(run => run.Y))
            {
                var runs = line.OrderBy(run => run.X).ToList();
                for (int i = 1; i < runs.Count; i++) True(runs[i].X > runs[i - 1].Right - 0.05, $"runs over one another in document {seed}: \"{runs[i - 1].Value}\" and \"{runs[i].Value}\"");
            }
        }
    }

    // ---- charts (NUXPDF-190) ---------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AChartHasAllItsTextInTheFontsOfItsFamily(bool drawn)
    {
        PageContent Page(Chart chart, Func<Section, Chart> add)
        {
            if (!drawn) return Laid(s => add(s)).Page;
            var pdf = new PdfDocument();
            pdf.AddPage().Graphics.DrawChart(chart, 20, 20, 360, 200, Text);
            Assert.Empty(pdf.Warnings);
            return PageContent.OfAll(TestOutput.Record(pdf.ToArray()))[0];
        }
        (string Name, int Value)[] rows = [("A " + Tarou, 1), (Yamada, 2)];
        Chart Bars(Chart<(string Name, int Value)> chart, bool plain)
        {
            (chart.Format, chart.ValueTitle) = ("0\"" + Check + "\"", Tarou);
            return plain ? chart : chart.AddSeries("B " + Tarou, r => r.Value).AddSeries(Yamada, r => 3).AddTarget("Goal " + Yamada, 2);
        }
        var page = Page(Bars(Chart.Bar(Yamada + " title", rows, r => r.Name), false), s => Bars(s.AddBarChart(Yamada + " title", rows, r => r.Name), false));
        // The title, a name in the legend, the target, the title of the values, and the names.
        Equal(3, page.Texts.Count(text => text.Value == Tarou && text.Font.Contains("Kanji")), "beneath the bar, above the axis and in the legend;");
        Equal(4, page.Texts.Count(text => text.Value.StartsWith(Yamada, StringComparison.Ordinal) && text.Font.Contains("Kanji")), "the title, the legend, the target and beneath the bar;");
        True(page.Texts.Exists(text => text.Value.StartsWith(Yamada, StringComparison.Ordinal) && text.Font.Contains("Bold")), "the title is bold");
        True(page.Texts.Count(text => text.Value == Check && text.Font.Contains("Checks")) >= 4, "on the axis and in the target");

        // Measured as it is drawn: the values and names, each of two fonts, are above and beneath the middles of their bars.
        page = Page(Bars(Chart.Bar(null, rows, r => r.Name, r => r.Value), true), s => Bars(s.AddBarChart(null, rows, r => r.Name, r => r.Value), true));
        var bars = page.Fills;
        Equal(2, bars.Count);
        double middle = bars[0].Area.X + bars[0].Area.Width / 2;
        foreach (var (first, second) in new[] { ("1", Check), ("A ", Tarou) })
        {
            int at = page.Texts.FindIndex(text => text.Value == first);
            Equal(second, page.Texts[at + 1].Value);
            Near(Math.Round(middle, 1), Math.Round((page.Texts[at].X + page.Texts[at + 1].Right) / 2, 1), first + second);
        }

        Chart Pie(Chart chart) { (chart.Ring, chart.Format) = (true, "0\"" + Check + "\""); return chart; }
        page = Page(Pie(Chart.Pie(null, rows, r => r.Name, r => r.Value)), s => Pie(s.AddPieChart(null, rows, r => r.Name, r => r.Value)));
        int total = page.Texts.FindIndex(text => text.Value == "3" && text.Font.Contains("Bold"));
        True(total >= 0 && page.Texts[total + 1] is { Value: Check } mark && mark.Font.Contains("Checks") && Math.Abs(mark.Size - page.Texts[total].Size) < 0.01, "the total of the ring");
    }

    [Fact]
    public static void ALongNameOfAChartIsCutAsWideAsItIsDrawn()
    {
        // It breaks between any two signs, so it is cut only where it has no room on all the lines there are.
        string name = string.Concat(Enumerable.Repeat(Kanji, 60));
        var pdf = new PdfDocument();
        var chart = Chart.Bar(null, new[] { 1 }, i => name, i => i);
        chart.Horizontal = true;
        pdf.AddPage().Graphics.DrawChart(chart, 20, 20, 360, 100, Text);
        Assert.Single(pdf.Warnings);
        var page = PageContent.OfAll(TestOutput.Record(pdf.ToArray()))[0];
        var lines = page.Texts.Where(text => text.Font.Contains("Kanji")).ToList();
        True(lines.Count >= 1, "in the font that has it");
        foreach (var line in lines) True(line.X >= 19.9 && line.Right < page.Fills[0].Area.X, $"{line.X} to {line.Right}");
        True(page.Texts.Exists(text => text.Value.EndsWith('\u2026')) && lines[0].Width > 360 * 0.4 - 20, "all the room is used");
    }
}

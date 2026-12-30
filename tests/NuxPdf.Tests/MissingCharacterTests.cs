using System.Globalization;
using System.Text;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// A character drawn with a font that cannot show it is listed as a warning that names the character and the font
/// (NUXPDF-35), and <see cref="PdfFontFace.CanDisplay"/> says beforehand whether drawing a text would give one. What
/// is drawn is what was drawn before: '?' in a standard font, the font's box for a missing character in another.
/// The characters are written as escapes: CJK U+65E5, Greek U+0394, Cyrillic U+0416, Hebrew U+05D0, a snowman U+2603.
/// </summary>
public static class MissingCharacterTests
{
    private static readonly PdfFontFace Arimo = PdfFontFamily.Arimo.Regular;
    private const string Sun = "\U000065E5", Delta = "\U00000394", Zhe = "\U00000416", Alef = "\U000005D0", Snowman = "\U00002603";

    private static (PdfDocument Doc, PdfPage Page) Drawn(PdfFontFace face, params string[] texts)
    {
        var doc = new PdfDocument();
        var page = doc.AddPage(PageSize.Letter);
        using (var g = page.CreateGraphics())
            foreach (string text in texts) g.DrawString(text, new PdfFont(face, 12), PdfColor.Black, 72, 72);
        return (doc, page);
    }

    private static List<string> Missing(PdfDocument doc)
    {
        Assert.All(doc.Warnings, warning => Equal(PdfWarningKind.MissingCharacter, warning.Kind, "the kind:"));
        return doc.Warnings.Select(warning => warning.Message).ToList();
    }

    [Fact]
    public static void AStandardFontWarnsAndStillDrawsAQuestionMark()
    {
        var (doc, page) = Drawn(PdfFontFace.Helvetica, "A" + Sun + "B");
        var message = Assert.Single(Missing(doc));
        Assert.Equal("The standard font Helvetica cannot show the character '" + Sun + "' (U+65E5): the standard fonts have only the characters of Windows-1252. "
            + "It is first drawn on page 1, as '?'. Use an embedded font that has the character (the built-in Arimo, Tinos and Cousine have Latin, Greek, "
            + "Cyrillic and Vietnamese), or keep this one and add one as a fallback (PdfFontFamily.WithFallback, or PdfFont.WithFallback for text that is drawn); PdfFontFace.CanDisplay tells beforehand whether a font has every character of a text.", message);
        Assert.Contains("(A?B) Tj", ContentOf(page));
        TestOutput.Record(doc.ToArray());
    }

    [Fact]
    public static void AnEmbeddedFontWarnsOnThePageWhereTheCharacterIsFirstDrawn()
    {
        var doc = new PdfDocument();
        doc.AddPage(PageSize.Letter);
        var second = doc.AddPage(PageSize.Letter);
        using (var g = second.CreateGraphics())
        {
            g.DrawText("Text in a box, " + Delta + " and " + Sun + " in it", new PdfFont(Arimo, 12), PdfColor.Black, new PdfRect(72, 72, 300, 200));
            g.DrawString(Sun + " again", new PdfFont(Arimo, 12), PdfColor.Black, 72, 300);
        }
        var message = Assert.Single(Missing(doc));
        Assert.Equal($"The font {Arimo.Name} has no glyph for the character '{Sun}' (U+65E5). It is first drawn on page 2, as the font's box for a missing "
            + "character, and a reader of the file gets no text for it. Use a font that has the character, or keep this one and add one that has it as a "
            + "fallback (PdfFontFamily.WithFallback, or PdfFont.WithFallback for text that is drawn); PdfFontFace.CanDisplay tells beforehand whether "
            + "a font has every character of a text.", message);
        TestOutput.Record(doc.ToArray());
    }

    [Fact]
    public static void EachFontAndCharacterIsListedOnceHoweverOftenItIsDrawn()
    {
        var texts = Enumerable.Repeat("x" + Sun + "y", 1000).Append(Sun).ToArray();
        Equal(1, Missing(Drawn(Arimo, texts).Doc).Count, "one warning for a character drawn 1,001 times:");
        // A face and the one WithKerning gives for it are one font: 60 characters in both are 60, not 120 of which 100 are listed.
        string sixty = new(Enumerable.Range(0x4E00, 60).Select(cp => (char)cp).ToArray());
        var (doc, page) = Drawn(Arimo, sixty);
        using (var g = page.CreateGraphics()) g.DrawString(sixty, new PdfFont(Arimo.WithKerning(false), 12), PdfColor.Black, 72, 90);
        Equal(60, Missing(doc).Count, "60 for a font with and without kerning:");
        using (var g = page.CreateGraphics()) g.DrawString(sixty, new PdfFont(Arimo, 12), PdfColor.Black, 72, 90);
        Equal(60, Missing(doc).Count, "and still 60 when they are drawn again:");
        (doc, page) = Drawn(Arimo, Sun);
        // Two fonts are two warnings.
        using (var g = page.CreateGraphics()) g.DrawString(Sun, new PdfFont(PdfFontFace.TimesRoman, 12), PdfColor.Black, 72, 110);
        var both = Missing(doc);
        Equal(2, both.Count, "and one more for another font:");
        Assert.Contains("Times-Roman", both[1]);
    }

    /// <summary>The dots of a leader are drawn by a call of their own.</summary>
    [Fact]
    public static void ARowOfOneCharacterWarnsToo()
    {
        var (doc, page) = Drawn(Arimo);
        using (var g = page.CreateGraphics()) g.DrawRow(Sun[0], 20, 10, new PdfFont(Arimo, 12), PdfColor.Black, 72, 72);
        Assert.Contains("(U+65E5). It is first drawn on page 1", Assert.Single(Missing(doc)));
    }

    [Fact]
    public static void AfterAHundredCharactersOneWarningSaysThereAreMore()
    {
        var text = new StringBuilder();
        for (int i = 0; i < 300; i++) text.Append((char)(0x4E00 + i));
        var (doc, _) = Drawn(Arimo, text.ToString(), "\U00003042\U00003044");
        var messages = Missing(doc);
        Equal(101, messages.Count, "the first 100 and one that says there are more:");
        Assert.Contains("(U+4E63)", messages[99]);
        Equal("More than 100 characters are missing from the fonts of this document. The first 100 are listed, and the others are not.", messages[100]);

        // A layout document lists the same, also when many more are drawn.
        var layout = new Document { Font = PdfFontFamily.Arimo, Language = "zh" };
        layout.AddSection().AddParagraph(text.ToString() + text);
        Assert.Equal(messages, layout.Render().Warnings.Select(warning => warning.Message));
        Assert.Equal(messages, layout.Warnings.Select(warning => warning.Message));
    }

    [Fact]
    public static void ASurrogatePairIsOneCharacterAndALoneSurrogateIsTheReplacementCharacter()
    {
        var message = Assert.Single(Missing(Drawn(Arimo, "a\U0001F600b\U0001F600").Doc));
        Assert.Contains("'\U0001F600' (U+1F600)", message);
        Assert.False(Arimo.CanDisplay("\U0001F600"));
        message = Assert.Single(Missing(Drawn(PdfFontFace.Helvetica, "a" + (char)0xD800 + "b").Doc));
        Assert.Contains("'\U0000FFFD' (U+FFFD)", message);
    }

    [Fact]
    public static void AMarkIsShownOnACircleAndAControlCharacterByItsCode()
    {
        var messages = Missing(Drawn(PdfFontFace.Helvetica, "x\U00000301", "it\U00000092s", "\U0000009F", "\U0000007F").Doc);
        Equal(3, messages.Count, "the accent and the two control characters:");
        Assert.Contains("the character U+009F:", messages[2]);
        Assert.Contains("U+0080 to U+009F", messages[2]);
        Assert.Contains("the character '\U000025CC\U00000301' (U+0301)", messages[0]);
        Assert.Contains("A mark is drawn as one character with the letter before it where the font has that character", messages[0]);
        Assert.Contains("the character U+0092:", messages[1]);
        Assert.Contains("Windows-1252: U+0092 for \U00002019", messages[1]);
    }

    /// <summary>Characters that are not drawn, or drawn as something else, and are not missing: in a standard and an embedded font.</summary>
    [Theory]
    [InlineData("line\nbreak\r\n")]
    [InlineData("tab\there")]
    [InlineData("\0\a\U0000007F")]
    [InlineData("soft\U000000ADhyphen")]
    [InlineData("zero\U0000200Bwidth\U00002060joiner")]
    [InlineData("hy\U00002010phen\U00002011s")]
    [InlineData("no\U000000A0break\U0000202Fnarrow")]
    [InlineData("zwj\U0000200D\U0000200C\U0000200E\U0000200F")]
    [InlineData("bom\U0000FEFF")]
    [InlineData("selector\U0000FE0F\U0000180B")]
    [InlineData("bidi\U0000202A\U0000202E\U00002066\U00002069\U0000061C")]
    [InlineData("separators\U00002028\U00002029")]
    [InlineData("filler\U0000034F\U0000115F\U00003164\U0000FFA0")]
    [InlineData("khmer\U000017B4\U000017B5 specials\U0000FFF0\U0000FFF8")]
    [InlineData("tag\U000E0041\U000E007F\U000E01EF\U000E0FFF")]
    [InlineData("music\U0001D173")]
    public static void WhatIsNotDrawnOrDrawnAnotherWayIsNotMissing(string text)
    {
        foreach (var face in new[] { PdfFontFace.Helvetica, Arimo })
        {
            True(face.CanDisplay(text), $"{face.Name} can display it");
            Equal(0, Drawn(face, text).Doc.Warnings.Count, $"{face.Name} warns about nothing:");
        }
    }

    [Fact]
    public static void ADefaultIgnorableCharacterIsDroppedWithNoWidth()
    {
        const string text = "A\U0000200D\U0000FEFF\U0000FE0FB";
        var font = new PdfFont(PdfFontFace.Helvetica, 12);
        Near(font.MeasureWidth("AB"), font.MeasureWidth(text), "the width:");
        Assert.Contains("(AB) Tj", ContentOf(Drawn(PdfFontFace.Helvetica, text).Page));
        // Format characters that are shown are missing, not dropped: Arabic and Syriac signs, Kaithi and the interlinear annotation characters.
        foreach (int cp in new[] { 0x600, 0x605, 0x6DD, 0x70F, 0x890, 0x8E2, 0x110BD, 0x110CD, 0xFFF9, 0xFFFB, 0x13430 })
        {
            Assert.False(PdfFontFace.Helvetica.CanDisplay(char.ConvertFromUtf32(cp)), $"U+{cp:X4}");
            Assert.Contains($"U+{cp:X4}", Assert.Single(Missing(Drawn(PdfFontFace.Helvetica, char.ConvertFromUtf32(cp)).Doc)));
        }
        // One the font has is dropped as well: Arimo has a sign for the zero-width joiner and for U+FEFF.
        True(Arimo.Has(0x200D) && Arimo.Has(0xFEFF), "Arimo has the joiner");
        Equal(-1, Arimo.Printable(0x200D), "Arimo drops the joiner:");
        Equal(-1, Arimo.Printable(0xFEFF), "and U+FEFF:");
        Equal(-1, PdfFontFace.Helvetica.Printable(0x200D), "Helvetica drops it:");
        Assert.Contains("<> Tj", ContentOf(Drawn(Arimo, "\U0000200D").Page));
    }

    [Fact]
    public static void ANoBreakSpaceTheFontLacksIsASpace()
    {
        // The first font of this collection has no U+00A0, U+202F, U+2010 or U+2011.
        var face = PdfFontFace.FromFile(Asset("DejaVuSubset.ttc"));
        var font = new PdfFont(face, 12);
        True(!face.Has(0xA0) && face.Has(' '), "the font has a space and no no-break space");
        Near(font.MeasureWidth("a b c"), font.MeasureWidth("a\U000000A0b\U0000202Fc"), "the width:");
        Equal(face.CanDisplay("a b c-d"), face.CanDisplay("a\U000000A0b\U0000202Fc\U00002011d"), "CanDisplay:");
        // The font has no "-" either: the warning names what it would draw, the hyphen-minus.
        True(!face.Has('-'), "the font has no hyphen-minus");
        Assert.Contains("the character '-' (U+002D)", Assert.Single(Missing(Drawn(face, "a\U000000A0b\U0000202Fc\U00002011d").Doc)));
    }

    [Fact]
    public static void CanDisplayAnswersForEachKindOfFont()
    {
        var file = PdfFontFace.FromFile(Asset("DejaVuSans.ttf"));
        var otf = PdfFontFace.FromFile(Asset("lmroman10-regular.otf"));
        foreach (var face in new[] { PdfFontFace.Helvetica, PdfFontFace.CourierBold, Arimo, PdfFontFamily.Tinos.Regular, PdfFontFamily.Cousine.Regular, file, otf })
        {
            True(face.CanDisplay("") && face.CanDisplay("Plain ASCII, 1 + 2 = 3.") && face.CanDisplay("caf\U000000E9 \U000020AC5"), $"{face.Name} has Latin");
            True(!face.CanDisplay(Sun) && !face.CanDisplay("abc" + Sun) && !face.CanDisplay("\U00000092"), $"{face.Name} lacks CJK and C1");
            Assert.Throws<ArgumentNullException>(() => face.CanDisplay(null!));
        }
        True(!PdfFontFace.Helvetica.CanDisplay(Delta) && Arimo.CanDisplay(Delta + Zhe) && file.CanDisplay(Delta + Zhe), "Greek and Cyrillic in an embedded font only");
    }

    /// <summary>Code points of every class: what every font has, what some have, what none has, and what is never drawn.</summary>
    private static readonly int[] Pool =
    [
        'a', 'Z', '5', ' ', '.', '\t', '\n', '\r', 0, 0x7F, 0xA0, 0xAD, 0xE9, 0x80, 0x92, 0x9F, 0x2010, 0x2011, 0x202F, 0x200B, 0x200D, 0x200F, 0x2028, 0x2029,
        0x2060, 0x2065, 0xFEFF, 0xFE0F, 0x34F, 0x301, 0x394, 0x416, 0x5D0, 0x627, 0x600, 0x915, 0x93C, 0x1EA0, 0x20AC, 0x2603, 0x65E5, 0xFFFD, 0xFFF9,
        0xD800, 0x1F600, 0xE0041, 0xE000, 0x378, 0x1D173, 0x2019, 0x153,
    ];

    /// <summary>
    /// CanDisplay agrees with what drawing then warns about, over 2,000 random texts for each font: no warning when
    /// it says yes, and a warning for each character it would not show when it says no.
    /// </summary>
    [Fact]
    public static void CanDisplayAgreesWithWhatDrawingWarnsAbout()
    {
        var faces = new[]
        {
            PdfFontFace.Helvetica, PdfFontFace.TimesBold, PdfFontFace.Courier, Arimo, PdfFontFamily.Tinos.Regular, PdfFontFamily.Cousine.Regular,
            PdfFontFace.FromFile(Asset("DejaVuSans.ttf")), PdfFontFace.FromFile(Asset("lmroman10-regular.otf")), PdfFontFace.FromFile(Asset("DejaVuSubset.ttc")),
        };
        var random = new Random(35);
        // Every ASCII character, alone and in a text of ASCII alone: a font of a file may lack some of them.
        string ascii = new(Enumerable.Range(32, 95).Select(c => (char)c).ToArray());
        foreach (var face in faces)
        {
            int lacks = ascii.Count(c => !face.Has(c));
            Equal(lacks == 0, face.CanDisplay(ascii), $"{face.Name} lacks {lacks} ASCII characters: CanDisplay");
            Equal(lacks, Drawn(face, ascii).Doc.Warnings.Count, $"{face.Name}: warnings");
            foreach (char c in ascii) Equal(face.Has(c), face.CanDisplay(c.ToString()), $"{face.Name}, '{c}':");
        }
        True(faces.Any(face => ascii.Skip(20).Any(c => !face.Has(c))), "a font lacks an ASCII character");
        foreach (var face in faces)
            for (int i = 0; i < 2000; i++)
            {
                var text = new StringBuilder();
                for (int n = random.Next(1, 9); n > 0; n--)
                {
                    int cp = Pool[random.Next(Pool.Length)];
                    if (cp is >= 0xD800 and <= 0xDFFF) text.Append((char)cp); else text.Append(char.ConvertFromUtf32(cp));
                }
                string s = text.ToString();
                int before = -1, place = 0;
                string joined = face.Joined(s);
                var placed = LetterWithMarks.In(joined, face);
                var runes = joined.EnumerateRunes().Select(rune => (Rune: rune, At: (place += rune.Utf16SequenceLength) - rune.Utf16SequenceLength)).ToList();
                var expected = runes.Select(rune => face.IsBeside(rune.Rune.Value, ref before) && !LetterWithMarks.ArePlacedAt(placed, rune.At) ? rune.Rune.Value : face.Missing(rune.Rune.Value)).Where(cp => cp >= 0).Distinct()
                    .Select(cp => string.Create(CultureInfo.InvariantCulture, $"U+{cp:X4}")).ToList();
                // Two characters of a script that joins its letters give the other warning about text (NUXPDF-273). Of these, U+0627 is such a character.
                var all = Drawn(face, s).Doc.Warnings;
                var messages = all.Where(w => w.Kind == PdfWarningKind.MissingCharacter).Select(w => w.Message).ToList();
                Assert.All(all, w => True(w.Kind is PdfWarningKind.MissingCharacter or PdfWarningKind.ScriptNotSupported, $"{w.Kind} is about text"));
                var backwards = s.EnumerateRunes().Where(rune => rune.Value >= 0x600 && PdfDocument.IsRightToLeft(rune.Value) && face.Missing(rune.Value) < 0).ToList();
                Equal(messages.Count + (backwards.Count > 1 ? backwards.Distinct().Count() : 0), all.Count, "all warnings:");
                string shown = string.Join(" ", s.Select(c => ((int)c).ToString("X4", CultureInfo.InvariantCulture)));
                Equal(face.CanDisplay(s), messages.Count == 0, $"{face.Name}, {shown}: CanDisplay and no warning");
                Equal(expected.Count, messages.Count, $"{face.Name}, {shown}: one warning for each character it lacks:");
                for (int k = 0; k < expected.Count; k++) Assert.Contains(expected[k], messages[k]);

                // A paragraph of the text with soft hyphens in a narrow column breaks at them: no more is missing.
                // A text that starts with a mark is left out: after another text the mark belongs to the letter that one ends with.
                if (i % 10 != 0 || s.EnumerateRunes().FirstOrDefault(rune => face.Printable(rune.Value) >= 0).Value == 0x301) continue;
                var doc = new Document { Font = new PdfFontFamily(face) };
                var section = doc.AddSection();
                section.PageSetup = new PageSetup { Size = new PageSize(60, 2000), Margins = new Margins(5) };
                section.AddParagraph(string.Join("\U000000AD", Enumerable.Repeat(s, 4)) + " ab\U000000ADcd\U000000ADef\U000000ADgh");
                doc.Render();
                Equal(face.CanDisplay(s) && face.CanDisplay("abcdefgh"), doc.Warnings.All(w => w.Kind == LayoutWarningKind.ScriptNotSupported), $"{face.Name}, {shown} in a paragraph: CanDisplay and no warning");
                // The paragraph has the text four times, so one character that is shown is enough for two in it.
                bool any = s.EnumerateRunes().Any(rune => rune.Value >= 0x600 && PdfDocument.IsRightToLeft(rune.Value) && face.Missing(rune.Value) < 0);
                True(any || doc.Warnings.All(w => w.Kind == LayoutWarningKind.MissingCharacter), $"{face.Name}, {shown} in a paragraph: a warning of the script only where a character of it is shown");
            }
    }

    [Fact]
    public static void ADocumentListsItsMissingCharactersWithTheirPages()
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        section.Header.AddParagraph("Header " + Delta);
        section.Footer.AddParagraph("Footer " + Zhe + ", page ").AddPageNumber().AddText(" of ").AddPageCount();
        section.AddParagraph("Body " + Sun);
        section.AddTable().AddRow("Cell " + Alef, "plain");
        section.AddPageBreak();
        section.AddParagraph("Second " + Snowman);
        var pdf = doc.Render();
        var warnings = doc.Warnings;
        Assert.All(warnings, warning => Equal(LayoutWarningKind.MissingCharacter, warning.Kind, "the kind:"));
        Assert.All(warnings, warning => Assert.Null(warning.Source));
        Assert.All(warnings, warning => Assert.Contains($"on page {warning.PageNumber},", warning.Message));
        var found = warnings.Select(warning => (new[] { Delta, Zhe, Sun, Alef, Snowman }.Single(c => warning.Message.Contains($"'{c}'")), warning.PageNumber)).ToList();
        Assert.Equal([(Delta, 1), (Zhe, 1), (Sun, 1), (Alef, 1), (Snowman, 2)], found.OrderBy(f => f.PageNumber).ThenBy(f => Array.IndexOf(new[] { Delta, Zhe, Sun, Alef, Snowman }, f.Item1)));
        Equal(string.Join("\n", warnings.Select(w => w.Message)), string.Join("\n", pdf.Warnings.Select(w => w.Message)), "the PDF document lists the same:");
        TestOutput.Record(pdf.ToArray());

        doc.Render();
        Assert.Equal(warnings, doc.Warnings);
    }

    /// <summary>
    /// What is drawn on the rendered document afterwards is listed in its own warnings, with its own page, and not
    /// in a list the layout document handed out, which never changes.
    /// </summary>
    [Fact]
    public static void DrawingOnTheRenderedDocumentLeavesTheLayoutWarningsAlone()
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        section.AddParagraph("First " + Sun);
        section.AddPageBreak();
        section.AddParagraph("Second");
        section.AddPageBreak();
        section.AddParagraph("Third");
        var pdf = doc.Render();
        var first = doc.Warnings;
        using (var g = pdf.Pages[0].CreateGraphics()) g.DrawString("Stamp " + Snowman, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 30);
        Equal(1, first.Count, "the list handed out:");
        Assert.Same(first, doc.Warnings);
        Equal(2, pdf.Warnings.Count, "the document's own list:");
        Assert.Contains($"'{Snowman}' (U+2603): the standard fonts have only the characters of Windows-1252. It is first drawn on page 1,", pdf.Warnings[1].Message);

        // A second render lists the same, and drawing on the first document still changes neither list.
        var again = doc.Render();
        var second = doc.Warnings;
        Assert.Equal(first, second);
        using (var g = pdf.Pages[2].CreateGraphics()) g.DrawString(Delta, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 30);
        using (var g = again.Pages[1].CreateGraphics()) g.DrawString(Zhe, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 30);
        True(first.Count == 1 && second.Count == 1, "the two lists handed out have one warning each");
        Assert.Same(second, doc.Warnings);
        Assert.Contains("(U+0416): the standard fonts have only the characters of Windows-1252. It is first drawn on page 2,", again.Warnings[1].Message);
        Assert.Contains("(U+0394): the standard fonts have only the characters of Windows-1252. It is first drawn on page 3,", pdf.Warnings[2].Message);
    }

    [Fact]
    public static void TheSameFileLoadedForEachParagraphIsOneFont()
    {
        var doc = new Document();
        var section = doc.AddSection();
        byte[] file = File.ReadAllBytes(Asset("DejaVuSans.ttf"));
        for (int i = 0; i < 150; i++)
            section.AddParagraph().AddText("Paragraph " + Sun, new TextStyle { Font = new PdfFontFamily(PdfFontFace.FromBytes(file)) });
        var pdf = doc.Render();
        Equal(1, doc.Warnings.Count, "one font and one character:");
        Equal(1, pdf.Warnings.Count, "and in the PDF document:");
    }

    [Fact]
    public static void APageThatIsNotInTheDocumentIsNamedSo()
    {
        var doc = new PdfDocument();
        doc.AddPage(PageSize.Letter);
        doc.AddPage(PageSize.Letter);
        var gone = doc.Pages[0];
        doc.RemovePage(0);
        using (var g = gone.CreateGraphics()) g.DrawString(Sun, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 72);
        var message = Assert.Single(Missing(doc));
        Assert.Contains("It is first drawn on a page that is not in the document, as '?'.", message);
        Assert.DoesNotContain("page 0", message);
    }

    [Fact]
    public static void TheWarningGivesThePageDrawnOnNotTheLastPage()
    {
        var doc = new PdfDocument();
        var first = doc.AddPage(PageSize.Letter);
        doc.AddPage(PageSize.Letter);
        doc.AddPage(PageSize.Letter);
        using (var g = first.CreateGraphics()) g.DrawString(Sun, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 72);
        Assert.Contains("It is first drawn on page 1,", Assert.Single(Missing(doc)));
    }

    [Fact]
    public static void LineAndParagraphSeparatorsBreakTheLine()
    {
        foreach (string separator in new[] { "\n", "\U00002028", "\U00002029" })
        {
            var doc = new Document { Font = PdfFontFamily.Helvetica };
            doc.AddSection().AddParagraph("one" + separator + "two");
            var texts = PageContent.OfAll(doc.Render().ToArray())[0].Texts;
            Equal(2, texts.Count, $"U+{(int)separator[0]:X4}: lines");
            True(texts[0].Shown == "one" && texts[1].Shown == "two" && texts[1].Y > texts[0].Y, $"U+{(int)separator[0]:X4}: two words on two lines");
            Equal(0, doc.Warnings.Count, "warnings:");
        }
    }

    /// <summary>A single line cannot break: a separator the font lacks is a space there, so the words stay apart.</summary>
    [Fact]
    public static void OnASingleLineASeparatorTheFontLacksIsASpace()
    {
        foreach (var face in new[] { PdfFontFace.Helvetica, PdfFontFamily.Cousine.Regular })
            foreach (string separator in new[] { "\U00002028", "\U00002029" })
            {
                string what = $"{face.Name}, U+{(int)separator[0]:X4}";
                True(!face.Has(separator[0]) && face.CanDisplay("one" + separator + "two"), $"{what}: the font lacks it and CanDisplay says yes");
                Near(new PdfFont(face, 12).MeasureWidth("one two"), new PdfFont(face, 12).MeasureWidth("one" + separator + "two"), $"{what}: the width");
                var (doc, _) = Drawn(face, "one" + separator + "two");
                Equal(0, doc.Warnings.Count, $"{what}: warnings");
                Assert.Contains("one two", IndependentReader.TextOf(TestOutput.Record(doc.ToArray())));
            }
        // So it is in a font that has the character, whose glyph shows nothing.
        True(Arimo.Has(0x2028), "Arimo has U+2028");
        Equal(' ', Arimo.Printable(0x2028), "Arimo draws a space:");
    }

    [Fact]
    public static void ASoftHyphenBreakInAFontWithoutAHyphenDrawsNothingAndWarnsNothing()
    {
        var face = PdfFontFace.FromFile(Asset("DejaVuSubset.ttc"));
        True(!face.Has('-'), "the font has no hyphen");
        string word = "co\U000000ADop\U000000ADer\U000000ADa\U000000ADtion";
        True(face.CanDisplay(word), "CanDisplay");
        var doc = new Document { Font = new PdfFontFamily(face) };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(120, 400), Margins = new Margins(10) };
        section.AddParagraph(string.Join(" ", Enumerable.Repeat(word, 6)));
        var texts = PageContent.OfAll(doc.Render().ToArray())[0].Texts;
        True(texts.Count > 2, "the paragraph has lines");
        Equal(0, doc.Warnings.Count, "warnings:");
    }

    [Fact]
    public static void ABoldFaceTheFamilyLacksIsTheRegularOneThatIsNamed()
    {
        var family = PdfFontFamily.FromFiles(Asset("DejaVuSans.ttf"));
        var doc = new Document { Font = family };
        doc.AddSection().AddParagraph().AddBold("bold " + Sun);
        doc.Render();
        var warning = Assert.Single(doc.Warnings);
        Assert.Contains($"The font {family.Regular.Name} has no glyph for the character '{Sun}'", warning.Message);
    }

    [Fact]
    public static void AFileOpenedStrictlyListsAMissingCharacterAndDoesNotThrow()
    {
        var made = new PdfDocument();
        made.AddPage(PageSize.Letter);
        var doc = PdfDocument.Open(made.ToArray(), new PdfOpenOptions { Strict = true });
        using (var g = doc.Pages[0].CreateGraphics()) g.DrawString(Sun, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 72);
        Equal(PdfWarningKind.MissingCharacter, Assert.Single(doc.Warnings).Kind, "the kind:");
        TestOutput.Record(doc.ToArray());
    }

    /// <summary>A missing character changes nothing of a reproducible save: two documents made alike, and two saves of one, are the same bytes.</summary>
    [Fact]
    public static void AReproducibleDocumentWithAMissingCharacterSavesToTheSameBytes()
    {
        byte[] Made()
        {
            var (doc, _) = Drawn(Arimo, "A" + Sun + "B");
            using (var g = doc.Pages[0].CreateGraphics()) g.DrawString(Snowman, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 90);
            doc.Reproducible = true;
            Equal(2, Missing(doc).Count, "warnings:");
            byte[] first = doc.ToArray();
            Assert.Equal(first, doc.ToArray());
            return first;
        }
        Assert.Equal(Made(), TestOutput.Record(Made()));
    }

    /// <summary>Text with the characters it has, drawn as before.</summary>
    [Fact]
    public static void TextEveryFontHasIsWrittenAsBefore()
    {
        var (doc, page) = Drawn(PdfFontFace.Helvetica, "Plain text, caf\U000000E9 \U000020AC5\U000000A0and\ttab");
        Equal(0, doc.Warnings.Count, "warnings:");
        Assert.Contains("(Plain text, caf\\351 \\2005\\240and tab) Tj", ContentOf(page));
    }

    /// <summary>
    /// The processor time of the check against that of laying out and drawing the same text, as a ratio: on a
    /// 204-page document it was 0.09% for ASCII and 4.9% where every paragraph had characters missing.
    /// </summary>
    [Theory]
    [InlineData("ascii", 0.02)]
    [InlineData("greek", 0.10)]
    [InlineData("missing", 0.20)]
    public static void TheCheckCostsLittleBesideTheLayout(string kind, double bound)
    {
        const string greek = "\U00000391\U000003C5\U000003C4\U000003CC \U000003B5\U000003AF\U000003BD\U000003B1\U000003B9 \U000003AD\U000003BD\U000003B1";
        string Paragraph(int i) => kind switch
        {
            "ascii" => $"Paragraph {i} of plain text that goes on for a while so that it fills two or three lines of the page it is on, as text does.",
            "greek" => $"Paragraph {i}: {greek} {greek} {greek}, and text that goes on for a while to fill some lines.",
            _ => $"Paragraph {i}: " + new string(Enumerable.Range(0, 40).Select(k => (char)(0x4E00 + (i * 40 + k) % 300)).ToArray()) + " and plain text after it.",
        };
        var texts = Enumerable.Range(0, 1500).Select(Paragraph).ToList();
        var document = new Document { Font = PdfFontFamily.Arimo };
        var section = document.AddSection();
        foreach (string text in texts) section.AddParagraph(text);
        // By ThreadCpu.Ratio, which counts cycles on Windows. In the steps of 1/64 s that Windows has for the time of a
        // thread, the layout takes three or four, and a check that begins just before a step ends took "33%" of it.
        double ratio = ThreadCpu.Ratio(() =>
        {
            // A new document each time: it makes the message for a missing character once, which is part of the cost.
            var pdf = new PdfDocument();
            var page = pdf.AddPage(PageSize.Letter);
            var font = new PdfFont(Arimo, 11);
            foreach (string text in texts) pdf.CheckCharacters(page, font, text);
        }, () => document.Render(), pairs: 11);
        TestContext.Current.TestOutputHelper?.WriteLine($"{ratio:P2}");
        InTime(ratio < bound, $"the check of {kind} text took {ratio:P2} of the time of the layout, more than {bound:P0}");
    }
}

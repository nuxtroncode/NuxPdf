using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// What the tickets of the ninth preview do with one another and with text from right to left: marks on letters (NUXPDF-279), words in another language (NUXPDF-278),
/// a font of the program in a form (NUXPDF-283), the warning about the language (NUXPDF-284) and characters that share a glyph (NUXPDF-311).
/// </summary>
public static class LanguagesTogetherTests
{
    private const string Hebrew = "\u05E9\u05DC\u05D5\u05DD \u05DC\u05DB\u05D5\u05DC\u05DD \u05D5\u05D1\u05E8\u05D5\u05DB\u05D9\u05DD \u05D4\u05D1\u05D0\u05D9\u05DD";
    private const string Latin = "\u0259", Cyrillic = "\u04D9", Marks = "\u0323\u0301";

    private static string TextOf(PdfDocument pdf) => string.Join('\n', pdf.Pages.Select(page => page.ReadText().Text));

    private static List<PdfDictionary> Spans(PdfDocument pdf)
    {
        var found = new List<PdfDictionary>();
        void Look(PdfObject? at)
        {
            if (at?.Resolve() is PdfArray several) foreach (var one in several.Items) Look(one);
            else if (at?.Resolve() is PdfDictionary dict)
            {
                if (dict.GetName("S") == "Span") found.Add(dict);
                Look(dict.Get("K"));
            }
        }
        Look(pdf.Catalog.GetDict("StructTreeRoot"));
        return found;
    }

    [Theory]
    [InlineData("he", "de", "Treu und Glauben in einem langen Satz, der auf zwei Zeilen steht", false)]
    [InlineData("en", "he", Hebrew + " " + Hebrew + " " + Hebrew, true)]
    public static void WordsInALanguageThatRunsTheOtherWayHaveOneTagOverTheirLines(string document, string language, string words, bool fromTheRight)
    {
        string around = fromTheRight ? "The library says this to all its guests on each day of the year" : Hebrew + " " + Hebrew;
        var doc = new Document { Title = "Welcome", Language = document, PdfUA = PdfUALevel.UA1 };
        doc.AddSection().AddParagraph().AddText(around + " ").AddText(words, new TextStyle { Language = language }).AddText(" " + around);
        var pdf = RoundTrip(doc.Render());
        Equal(0, doc.Warnings.Count);
        var span = Spans(pdf).Single();
        Equal(language, span.GetText("Lang"));
        True(span.GetArray("K") is { Items.Count: >= 2 }, "the words are on two lines");
        Equal($"{around} {words} {around}", TextOf(pdf).ReplaceLineEndings(" "), "read in the order it was written in:");

        // A word processor takes the language of letters from right to left from another word than that of the others.
        string rtf = doc.ToRtf();
        Equal(fromTheRight, rtf.Contains("\\alang1037", StringComparison.Ordinal), "language of the Hebrew words");
        Assert.Contains(fromTheRight ? "\\lang1037" : "\\lang1031", rtf);
    }

    [Fact]
    public static void TheRtfOfAHebrewParagraphInAnEnglishDocumentNamesItsLanguage()
    {
        var doc = new Document { Language = "en" };
        var section = doc.AddSection();
        section.AddParagraph(Hebrew).Language = "he";
        Assert.Matches(@"\\rtlch\\af\d+\\afs22\\alang1037 ", doc.ToRtf());
        // The next paragraph says none, and the first word of it is not taken for Hebrew.
        section.AddParagraph(Hebrew);
        Equal(1, doc.ToRtf().Split("\\alang").Length - 1);
    }

    [Fact]
    public static void HebrewWordsWithTheirLanguageAreNoReasonForAWarning()
    {
        Document Made(TextStyle style)
        {
            var doc = new Document { Language = "en" };
            var section = doc.AddSection();
            section.AddParagraph().AddText(string.Join(" ", Enumerable.Repeat(Hebrew, 12)) + ".", style);
            doc.Render();
            return doc;
        }
        Equal(LayoutWarningKind.LanguageMismatch, Made(new TextStyle()).Warnings.Single().Kind);
        Equal(0, Made(new TextStyle { Language = "he" }).Warnings.Count);
    }

    [Fact]
    public static void LettersThatShareAGlyphKeepTheirMarksAndAreFoundEachAsItself()
    {
        string words = $"{Latin} {Cyrillic} {Latin}{Marks} {Cyrillic}{Marks}";
        var doc = new Document { Title = "Letters", Language = "az", PdfA = PdfALevel.A2u };
        var section = doc.AddSection();
        section.AddParagraph(words);
        section.AddTextField("one", "First");
        section.AddTextField("two", "Second");
        var pdf = RoundTrip(doc.Render());
        Equal(0, doc.Warnings.Count);
        Assert.StartsWith(words, TextOf(pdf));
        pdf.Form["one"].SetValue(words);
        pdf.Form["two"].SetValue($"{Cyrillic}{Marks} {Latin}{Marks}");
        pdf = RoundTrip(pdf);
        Equal(0, pdf.Warnings.Count);
        void Found(string when)
        {
            var text = pdf.Pages[0].ReadText();
            foreach (string letter in new[] { Latin, Cyrillic })
            {
                Equal(5, text.Find(letter).Count, $"{when}: {letter}, with and without marks");
                Equal(3, text.Find(letter + Marks).Count, $"{when}: {letter} with marks");
            }
        }
        Found("filled in");
        pdf.Form.Flatten();
        pdf = RoundTrip(pdf);
        Found("made flat");
    }

    /// <summary>Wherever on the page they come: the heading is above the start of its box, and the note on the page of its mark.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("he")]
    public static void AHeadingStaysWithABoxThatEndsWithAFootnote(string language)
    {
        for (int before = 30; before < 56; before++)
            for (int lines = 1; lines <= 4; lines++)
            {
                var doc = new Document { Language = language };
                doc.PageSetup.Size = PageSize.A4;
                var section = doc.AddSection();
                for (int i = 0; i < before; i++) section.AddParagraph("before " + i).SpaceAfter = 0;
                section.AddHeading("Heading");
                var box = section.AddSideBySide().AddBox();
                for (int i = 0; i < lines; i++) box.AddParagraph("inside " + i);
                box.AddParagraph("Marked").AddFootnote("Belongs to it");
                section.AddParagraph("after");
                var pages = RoundTrip(doc.Render()).Pages.Select(page => page.ReadText().Text).ToList();
                int On(string text) => pages.FindIndex(page => page.Contains(text, StringComparison.Ordinal));
                Equal((On("Heading"), On("Marked")), (On("inside 0"), On("Belongs to it")), $"{before} lines before, {lines} in the box");
            }
    }
}

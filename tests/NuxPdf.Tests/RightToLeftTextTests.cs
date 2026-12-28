using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// NuxPdf draws every text from left to right, so Hebrew, Arabic and the others read backwards. The built-in fonts have
/// the Hebrew letters, so nothing said so: now a warning does (NUXPDF-128).
/// The characters are written as escapes: the Hebrew word is U+05E9 U+05DC U+05D5 U+05DD, the Arabic one U+0633 U+0644
/// U+0627 U+0645.
/// </summary>
public static class RightToLeftTextTests
{
    private static readonly PdfFontFace Arimo = PdfFontFamily.Arimo.Regular;
    private const string Shalom = "\U000005E9\U000005DC\U000005D5\U000005DD", Salam = "\U00000633\U00000644\U00000627\U00000645";

    private static PdfDocument Drawn(PdfFontFace face, params string[] texts)
    {
        var doc = new PdfDocument();
        using (var g = doc.AddPage(PageSize.Letter).CreateGraphics())
            for (int i = 0; i < texts.Length; i++) g.DrawString(texts[i], new PdfFont(face, 12), PdfColor.Black, 72, 72 + 20 * i);
        return doc;
    }

    private static string Only(PdfDocument doc)
    {
        var warning = Assert.Single(doc.Warnings);
        Assert.Equal(PdfWarningKind.RightToLeftText, warning.Kind);
        return warning.Message;
    }

    private static void Quiet(string text) => Assert.Empty(Drawn(Arimo, text).Warnings);

    private static LayoutWarning Laid(Action<Section> fill)
    {
        var doc = new Document();
        fill(doc.AddSection());
        var pdf = doc.Render();
        TestOutput.Record(pdf.ToArray());
        var warning = Assert.Single(doc.Warnings);
        Assert.Equal(LayoutWarningKind.RightToLeftText, warning.Kind);
        Assert.Null(warning.Source);
        Assert.Contains($"\" on page {warning.PageNumber} has", warning.Message);
        Assert.Equal(warning.Message, Only(pdf));
        return warning;
    }

    // ---- what is said ---------------------------------------------------------------------------

    [Fact]
    public static void HebrewInABuiltInFontWarnsAndIsDrawnAsBefore()
    {
        var doc = Drawn(Arimo, "Dear " + Shalom + ",");
        Assert.Equal("The text that begins \"Dear " + Shalom + ",\" on page 1 has characters of a script written from right to left (the first is U+05E9), and NuxPdf draws it "
            + "from left to right, so they read backwards. Put such a text in as a picture (PdfImage): NuxPdf does not lay out text from right to left. "
            + "Where the program has put the characters in the order they are shown in, there is nothing to do.", Only(doc));
        // From left to right, in the order they were given.
        Assert.Equal("Dear " + Shalom + ",", Assert.Single(PageContent.OfAll(TestOutput.Record(doc.ToArray()))[0].Texts).Value);
    }

    [Fact]
    public static void ALongTextIsNamedByItsStartWithoutWhatWouldTurnTheMessage()
    {
        string message = Only(Drawn(Arimo, "  \U0000202B\U0000200FA \U0000202E " + string.Concat(Enumerable.Repeat(Shalom, 20))));
        Assert.StartsWith("The text that begins \"A " + string.Concat(Enumerable.Repeat(Shalom, 7)) + "...\" on page 1", message);
        // Not in the middle of a surrogate pair: Adlam is beyond the first plane, and no font here has it.
        var face = PdfFontFace.FromFile(Asset("DejaVuSans.ttf"));
        True(!face.Has(0x1E900), "the font lacks Adlam");
        message = Only(Drawn(Arimo, Shalom + new string('x', 25) + "\U0001E900\U0001E901"), missing: 2);
        Assert.StartsWith("The text that begins \"" + Shalom + new string('x', 25) + "...\"", message);

        static string Only(PdfDocument doc, int missing = 0)
        {
            Equal(missing, doc.Warnings.Count(w => w.Kind == PdfWarningKind.MissingCharacter), "missing:");
            return Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.RightToLeftText).Message;
        }
    }

    [Theory]
    [InlineData("\U000005E9")]
    [InlineData("Room \U000005D0, floor 2")]
    [InlineData("(\U000005D0)")]
    [InlineData("\U000005E9\U000005C1\U000005B8")]                    // one letter with two points on it
    [InlineData("\U0000200F\U0000200FA text\U0000200E\U0000200F")]
    [InlineData("\U0000061C\U0000061C\U0000200F\U0000200F\U0000202A\U0000202B\U0000202C\U0000202D\U0000202Eabc\U00002066\U00002067\U00002068\U00002069")]
    [InlineData("Plain, caf\U000000E9, \U00000394\U00000416, 5 \U000020AC")]
    public static void OneSuchCharacterAndMarksOfDirectionAloneGiveNoWarning(string text) => Quiet(text);

    [Theory]
    [InlineData("\U000005D0\U000005D1")]
    [InlineData("12 \U000005D0 34 - \U000005D1")]
    [InlineData("\U000005D0, abc \U000005D1")]
    [InlineData("abc \U0000200F\U000005D0\U000005B8\U000005D1")]
    public static void TwoOfThemWithAnythingBetweenGiveOne(string text) => Assert.Contains("(the first is U+05D0)", Only(Drawn(Arimo, text)));

    [Fact]
    public static void EverywhereTextIsDrawnOnAPageItIsSeen()
    {
        void One(Action<PdfGraphics, PdfFont> draw)
        {
            var doc = new PdfDocument();
            doc.AddPage(PageSize.Letter);
            using (var g = doc.AddPage(PageSize.Letter).CreateGraphics()) draw(g, new PdfFont(Arimo, 12));
            Assert.Contains(" on page 2 has", Only(doc));
        }
        One((g, font) => g.DrawString(Shalom, font, PdfColor.Black, 72, 72));
        One((g, font) => g.DrawText("Some text that goes on and on " + Shalom, font, PdfColor.Black, new PdfRect(72, 72, 80, 200)));
        One((g, font) => g.DrawSpacedString("a b " + Shalom, font, PdfColor.Black, 72, 72, 3, 0));
        One((g, font) => g.DrawReplacedString(Shalom, "x", font, PdfColor.Black, 72, 72));
        // One character many times is the same from either side.
        var row = new PdfDocument();
        using (var g = row.AddPage(PageSize.Letter).CreateGraphics()) g.DrawRow(Shalom[0], 20, 10, new PdfFont(Arimo, 12), PdfColor.Black, 72, 72);
        Assert.Empty(row.Warnings);
    }

    [Fact]
    public static void EverywhereInALayoutItIsSeen()
    {
        Assert.StartsWith("The text that begins \"" + Shalom + " one\"", Laid(s => s.AddParagraph(Shalom + " one")).Message);
        Laid(s => s.AddHeading(Shalom));
        Laid(s => s.AddTable().AddRow("a", Shalom));
        Laid(s => s.Header.AddParagraph(Shalom));
        Laid(s => s.Footer.AddParagraph(Shalom + " ").AddPageNumber());
        Laid(s => s.AddTextFrame(10, 10, 200).AddParagraph(Shalom));
        Laid(s => s.AddParagraph("plain ").AddBold(Shalom));
        Laid(s => s.AddParagraph("marked").ListMarker = Shalom);
        Laid(s => { s.AddParagraph("first"); s.AddPageBreak(); s.AddParagraph(Shalom); });
        // A row cut off at its height, and a justified line.
        var doc = new Document();
        var row = doc.AddSection().AddTable().AddRow(Shalom + "\n" + Shalom + "\n" + Shalom);
        row.Height = 20;
        doc.Render();
        Equal(1, doc.Warnings.Count(w => w.Kind == LayoutWarningKind.RightToLeftText), "in a row that is cut off:");
        Laid(s => s.AddParagraph(string.Join(' ', Enumerable.Repeat("word", 40)) + " " + Shalom).Alignment = TextAlignment.Justify);
    }

    /// <summary>A field with such a value is refused or left to the viewer, as before: nothing is drawn, and one warning says that it was left.</summary>
    [Fact]
    public static void AFormFieldLeavesItToTheViewerWithOneWarningOfThatKind()
    {
        var doc = FlattenForms.Form();
        var before = doc.Warnings.ToList();
        doc.Form!["name"].SetValue(Shalom);
        Assert.Contains("its text is written from right to left (U+05E9)", Assert.Throws<PdfNotSupportedException>(() => doc.Form.Flatten()).Message);
        Equal(PdfWarningKind.FieldNotDrawn, Assert.Single(doc.Warnings.Skip(before.Count)).Kind);
        Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.RightToLeftText);
    }

    // ---- with characters the font lacks ---------------------------------------------------------

    [Fact]
    public static void WhereTheFontLacksThemTheMissingCharacterSaysItAll()
    {
        var doc = Drawn(PdfFontFace.Helvetica, Shalom);
        Equal(4, doc.Warnings.Count, "one for each character:");
        Assert.All(doc.Warnings, w => Assert.Equal(PdfWarningKind.MissingCharacter, w.Kind));
        const string also = " The character is of a script written from right to left, and NuxPdf draws it from left to right in any font, so a text of them reads backwards.";
        Assert.All(doc.Warnings, w => Assert.EndsWith(also, w.Message));
        // Arimo has no Arabic.
        Assert.All(Drawn(Arimo, Salam).Warnings, w => Assert.True(w.Kind == PdfWarningKind.MissingCharacter && w.Message.EndsWith(also, StringComparison.Ordinal)));
        Assert.DoesNotContain("right to left", Assert.Single(Drawn(Arimo, "\U000065E5").Warnings).Message);
        // The one Hebrew letter that is shown stands among characters that are boxes.
        Assert.DoesNotContain(Drawn(Arimo, "\U000005D0" + Salam).Warnings, w => w.Kind == PdfWarningKind.RightToLeftText);
        Equal(1, Drawn(Arimo, Shalom + Salam).Warnings.Count(w => w.Kind == PdfWarningKind.RightToLeftText), "Hebrew that is shown beside Arabic that is not:");
    }

    // ---- how many -------------------------------------------------------------------------------

    [Fact]
    public static void EachPageListsItsFirstTextAndAHeaderIsListedOnce()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.Header.AddParagraph(Shalom);
        section.AddParagraph("nothing here");
        section.AddPageBreak();
        section.AddParagraph("Second " + Shalom);
        section.AddParagraph("Again " + Shalom);
        section.AddPageBreak();
        section.AddParagraph("nothing here");
        section.AddPageBreak();
        section.AddParagraph("Second " + Shalom);
        section.AddParagraph("Fourth " + Shalom);
        var pdf = doc.Render();
        Assert.Equal([(1, Shalom), (2, "Second " + Shalom), (4, "Fourth " + Shalom)], doc.Warnings.Select(w => (w.PageNumber, w.Message.Split('"')[1])));
        Assert.Equal(doc.Warnings.Select(w => w.Message), pdf.Warnings.Select(w => w.Message));
        var first = doc.Warnings;
        doc.Render();
        Assert.Equal(first, doc.Warnings);
        // What is drawn on the rendered document is in its own list alone.
        using (var g = pdf.Pages[2].CreateGraphics()) g.DrawString("Stamp " + Shalom, new PdfFont(Arimo, 12), PdfColor.Black, 72, 30);
        Assert.Contains("\"Stamp " + Shalom + "\" on page 3 has", pdf.Warnings[^1].Message);
        Equal(3, doc.Warnings.Count, "the list of the layout:");
    }

    [Fact]
    public static void ALongTextGivesOneForAPageAndAfterAHundredOneSaysThereAreMore()
    {
        var doc = new Document();
        var section = doc.AddSection();
        for (int i = 1; i <= 130; i++)
        {
            // Told apart by letters: numbers do not count.
            for (int k = 0; k < 5; k++) section.AddParagraph($"{(char)('a' + i / 26)}{(char)('a' + i % 26)}{k} {Shalom}");
            section.AddPageBreak();
        }
        var pdf = doc.Render();
        Equal(101, doc.Warnings.Count, "the first 100 and one more:");
        Assert.All(doc.Warnings, w => Assert.Equal(LayoutWarningKind.RightToLeftText, w.Kind));
        Assert.Equal(Enumerable.Range(1, 101), doc.Warnings.Select(w => w.PageNumber));
        Assert.Contains("\"dw0 " + Shalom + "\" on page 100 has", doc.Warnings[99].Message);
        Equal("More than 100 texts of this document have characters of a script written from right to left, which NuxPdf draws from left to right. The first 100 are listed, and the others are not.", doc.Warnings[100].Message);
        Equal(101, pdf.Warnings.Count, "the document lists as many:");
    }

    /// <summary>A footer with the page number in it is one text, and does not take the warning of each page from what is on it.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("a text so long that a page number of two digits moves its end")]
    public static void AFooterWithPageNumbersIsListedOnceAndTheTextOfTheOtherPagesIsSeen(string more)
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.Footer.AddParagraph(Shalom + " ").AddPageNumber().AddText(" " + Shalom + " ").AddPageCount().AddText(" " + more);
        for (int page = 1; page <= 13; page++)
        {
            if (page > 1) section.AddPageBreak();
            section.AddParagraph($"{(char)('a' + page)} {Shalom}");
        }
        doc.Render();
        Assert.Equal(Enumerable.Range(1, 13), doc.Warnings.Select(w => w.PageNumber));
        Assert.All(doc.Warnings, w => Assert.Equal(LayoutWarningKind.RightToLeftText, w.Kind));
        var texts = doc.Warnings.Select(w => w.Message.Split('"')[1]).ToList();
        Assert.StartsWith($"{Shalom} 1 {Shalom} 13", texts[0]);
        Assert.Equal(Enumerable.Range(2, 12).Select(page => $"{(char)('a' + page)} {Shalom}"), texts.Skip(1));
    }

    [Fact]
    public static void APageThatWasTakenOutIsNamedSoAndStrictMakesNoDifference()
    {
        var doc = new PdfDocument();
        var gone = doc.AddPage(PageSize.Letter);
        doc.AddPage(PageSize.Letter);
        doc.RemovePage(0);
        using (var g = gone.CreateGraphics()) g.DrawString(Shalom, new PdfFont(Arimo, 12), PdfColor.Black, 72, 72);
        Assert.Contains("\" on a page that is not in the document has", Only(doc));

        var strict = PdfDocument.Open(doc.ToArray(), new PdfOpenOptions { Strict = true });
        using (var g = strict.Pages[0].CreateGraphics()) g.DrawString(Shalom, new PdfFont(Arimo, 12), PdfColor.Black, 72, 72);
        Assert.Contains("\" on page 1 has", Only(strict));
    }

    // ---- which characters -----------------------------------------------------------------------

    /// <summary>
    /// The first and the last character of a stretch in DerivedBidiClass-17.0.0.txt with the class R or AL, and that what
    /// is before and after the stretch has another class.
    /// </summary>
    [Theory]
    [InlineData("Hebrew letters, with what is not assigned after them", 0x5C8, 0x5FF)]
    [InlineData("the Hebrew maqaf", 0x5BE, 0x5BE)]
    [InlineData("Arabic letters", 0x61D, 0x64A)]
    [InlineData("more Arabic letters", 0x671, 0x6D5)]
    [InlineData("Arabic letters and signs, and the Syriac letter alaph", 0x6FA, 0x710)]
    [InlineData("Syriac letters", 0x712, 0x72F)]
    [InlineData("Syriac, the Arabic supplement and Thaana", 0x74B, 0x7A5)]
    [InlineData("the last Thaana letter to the N'Ko letters", 0x7B1, 0x7EA)]
    [InlineData("N'Ko signs", 0x7FE, 0x815)]
    [InlineData("Samaritan punctuation and Mandaic letters", 0x82E, 0x858)]
    [InlineData("Syriac and Arabic beyond Mandaic", 0x85C, 0x88F)]
    [InlineData("the last Arabic letters of the first plane", 0x8A0, 0x8C9)]
    [InlineData("a Hebrew presentation form", 0xFB1D, 0xFB1D)]
    [InlineData("Hebrew and Arabic presentation forms", 0xFB2A, 0xFBC2)]
    [InlineData("Arabic ligatures", 0xFD50, 0xFD8F)]
    [InlineData("Arabic presentation forms B", 0xFE70, 0xFEFE)]
    [InlineData("Cypriot to Phoenician", 0x10800, 0x1091E)]
    [InlineData("Kharoshthi to Manichaean", 0x10A40, 0x10AE4)]
    [InlineData("Hanifi Rohingya and what is before it", 0x10B40, 0x10D23)]
    [InlineData("Yezidi and what is before it", 0x10E7F, 0x10EAA)]
    [InlineData("the end of the second plane's scripts", 0x10F86, 0x10FFF)]
    [InlineData("Mende Kikakui", 0x1E800, 0x1E8CF)]
    [InlineData("Adlam letters", 0x1E8D7, 0x1E943)]
    [InlineData("Arabic mathematical letters, after the two operators", 0x1EEF2, 0x1EFFF)]
    public static void EachScriptIsKnownFromItsFirstCharacterToItsLast(string what, int first, int last)
    {
        for (int c = first; c <= last; c++) True(PdfDocument.IsRightToLeft(c), $"{what}: U+{c:X4}");
        True(!PdfDocument.IsRightToLeft(first - 1), $"before {what}: U+{first - 1:X4}");
        True(!PdfDocument.IsRightToLeft(last + 1), $"after {what}: U+{last + 1:X4}");
    }

    [Fact]
    public static void DigitsMarksAndEverythingElseHaveNoDirectionFromRightToLeft()
    {
        foreach (int c in new[] { 'a', 0xE9, 0x394, 0x416, 0x58F, 0x5B0, 0x5C7, 0x600, 0x60C, 0x660, 0x669, 0x6F0, 0x6F9, 0x7EB, 0x900, 0x200E, 0x200F, 0x61C, 0x202B, 0x202E, 0x2067, 0x65E5, 0xFB1C, 0xFD3E, 0xFEFF, 0x10000, 0x1F600, 0x10FFFF })
            True(!PdfDocument.IsRightToLeft(c), $"U+{c:X4}");
        // As many as the file has, counted by a program of its own, without U+200F and U+061C: 5,360 and no other.
        Equal(5360, Enumerable.Range(0, 0x110000).Count(PdfDocument.IsRightToLeft), "characters with the class R or AL:");
    }

    /// <summary>Hebrew is no dearer to check than Greek (see MissingCharacterTests): a part of the time of the layout.</summary>
    [Fact]
    public static void TheCheckOfHebrewCostsLittleBesideTheLayout()
    {
        var texts = Enumerable.Range(0, 1500).Select(i => $"{i} " + string.Join(' ', Enumerable.Repeat(Shalom, 25))).ToList();
        // By ThreadCpu.Ratio, which counts cycles on Windows. In the steps of 1/64 s that Windows has for the time of a
        // thread, a check of one step beside a layout of five was a fifth.
        var pdf = new PdfDocument();
        var page = pdf.AddPage(PageSize.Letter);
        var font = new PdfFont(Arimo, 11);
        double ratio = ThreadCpu.Ratio(() => { foreach (string text in texts) pdf.CheckCharacters(page, font, text); }, () =>
        {
            var doc = new Document();
            var section = doc.AddSection();
            foreach (string text in texts) section.AddParagraph(text);
            doc.Render();
        });
        // It is about 5 % in a program that has run for a while. While the runtime still compiles, as when a program starts or
        // among many other tests, it was up to 18 %, because the look for marks (NUXPDF-130) is compiled later.
        InTime(ratio < 0.25, $"the check of Hebrew text took {ratio:P2} of the time of the layout");
    }
}

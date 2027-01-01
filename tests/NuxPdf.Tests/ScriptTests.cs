using System.Buffers.Binary;
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// One warning for each script that NuxPdf cannot write yet, and none for a language that comes out right (NUXPDF-273). The font of these tests has a glyph for every
/// character of the scripts, whatever it looks like: only the characters count for the warning.
/// </summary>
public static class ScriptTests
{
    private static readonly PdfFontFace All = PdfFontFace.FromBytes(HostileFiles.WithTable(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "cmap", HostileFiles.CharacterMapOfGroups(
        new[] { (0x20u, 0x7Eu, 3u), (0x590u, 0x1CFFu, 100u), (0xFB1Du, 0xFEFEu, 100u), (0x10800u, 0x10FFFu, 100u), (0x1E800u, 0x1EFFFu, 100u) })));

    /// <summary>A font whose Thai and Lao characters show nothing, so that it cannot be seen whether a mark runs into its letter.</summary>
    private static readonly PdfFontFace Blank = PdfFontFace.FromBytes(HostileFiles.WithTable(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "cmap",
        HostileFiles.CharacterMapOfGroups(Enumerable.Range(0xE00, 0x100).Select(c => ((uint)c, (uint)c, 3u)).ToArray())));

    private static PdfDocument Drawn(PdfFontFace face, params string[] texts)
    {
        var doc = new PdfDocument();
        using (var g = doc.AddPage(PageSize.Letter).CreateGraphics())
            for (int i = 0; i < texts.Length; i++) g.DrawString(texts[i], new PdfFont(face, 12), PdfColor.Black, 72, 72 + 20 * i);
        TestOutput.Record(doc.ToArray());
        return doc;
    }

    private static string Only(PdfDocument doc)
    {
        var warning = Assert.Single(doc.Warnings);
        Assert.Equal(PdfWarningKind.ScriptNotSupported, warning.Kind);
        Assert.False(warning.IsRepair);
        return warning.Message;
    }

    // ---- each script ----------------------------------------------------------------------------

    /// <summary>A word of each script, and how the warning names it.</summary>
    public static TheoryData<string, string> Words => new()
    {
        { "\u0633\u0644\u0627\u0645", "Arabic script (for Arabic, Persian and Urdu)" },
        { "\uFEB3\uFEFC", "Arabic script (for Arabic, Persian and Urdu)" },
        { "\u0710\u0712", "Syriac script" },
        { "\u0780\u07A8\u0788", "Thaana script (for Dhivehi)" },
        { "\u07CA\u07CB", "N'Ko script (for the Manden languages)" },
        { "\U0001E900\U0001E901", "a script that is written from right to left (the first character of it is U+1E900)" },
        { "\u0939\u093F\u0928\u094D\u0926\u0940", "Devanagari script (for Hindi, Marathi and Nepali)" },
        { "\u09B9\u09BF\u09A8\u09CD\u09A6\u09C0", "Bengali script (for Bengali and Assamese)" },
        { "\u0A2A\u0A70\u0A1C\u0A3E\u0A2C\u0A40", "Gurmukhi script (for Punjabi)" },
        { "\u0A97\u0AC1\u0A9C", "Gujarati script" },
        { "\u0B13\u0B21\u0B3C\u0B3F\u0B06", "Odia script" },
        { "\u0BB5\u0BA3\u0B95\u0BCD\u0B95\u0BAE\u0BCD", "Tamil script" },
        { "\u0C24\u0C46\u0C32\u0C41\u0C17\u0C41", "Telugu script" },
        { "\u0C95\u0CA8\u0CCD\u0CA8\u0CA1", "Kannada script" },
        { "\u0D15\u0D47\u0D30\u0D33\u0D02", "Malayalam script" },
        { "\u0DC3\u0DD2\u0D82\u0DC4\u0DBD", "Sinhala script" },
        { "\u0E17\u0E35\u0E48", "Thai script" },
        { "\u0E99\u0EC9\u0EB3", "Lao script" },
        { "\u0F56\u0F7C\u0F51", "Tibetan script (for Tibetan and Dzongkha)" },
        { "\u1019\u103C\u1014\u103A", "Myanmar script (for Burmese)" },
        { "\u1781\u17D2\u1798\u17C2\u179A", "Khmer script" },
    };

    [Theory]
    [MemberData(nameof(Words))]
    public static void EachScriptIsNamedOnceWithWhatIsWrong(string word, string named)
    {
        string message = Only(Drawn(All, "a", word, "b " + word));
        Assert.StartsWith($"The text that begins \"{word}\" on page 1 is in {(named.StartsWith('a') ? "" : "the ")}{named}, and {(word[0] is >= '\u0E00' and <= '\u0EFF' ? "the font " : "NuxPdf cannot ")}", message);
        var script = Assert.Single(PdfDocument.ScriptsNotDrawnRight, one => one.Name == named.Split(" script")[0] || one.Name.Length == 0 && named.StartsWith('a'));
        // In Thai and Lao it is the font that does not say where the marks go (NUXPDF-279).
        Assert.Contains(script.OnlyWhereMarksMeet ? $" stand: {script.Wrong}. Use a font that says it in its table GPOS. " : $" yet: {script.Wrong}. No other font helps. Put such a text in as a picture (PdfImage). ", message);
        Assert.EndsWith("This is said once for each script, however many texts are in it.", message);
        Equal(script.Unless is not null, message.Contains("they are drawn as they are given", StringComparison.Ordinal), "right where the program has turned it round:");
    }

    [Fact]
    public static void TheWordsAboveHaveEveryScriptOfTheTableAndTheGuideNamesTheLanguages()
    {
        var named = Words.Select(row => row.Data.Item2.Split(" script")[0]).ToHashSet();
        Assert.All(PdfDocument.ScriptsNotDrawnRight, script => True(script.Name.Length == 0 ? named.Contains("a") : named.Contains(script.Name), $"a word in {script.Name}"));
        string guide = File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, "docs", "guide", "fonts.md"));
        int from = guide.IndexOf("**Not working yet,**", StringComparison.Ordinal);
        string page = guide[from..guide.IndexOf("\n## ", from, StringComparison.Ordinal)];
        foreach (var script in PdfDocument.ScriptsNotDrawnRight.Where(script => script.Name.Length > 0))
            foreach (string language in script.Languages.Split([", ", " and "], StringSplitOptions.None))
                Assert.Contains(language.Replace("the ", "", StringComparison.Ordinal), page);
        // No character is of two of them.
        for (int c = 0; c <= 0x10FFFF; c++) True(PdfDocument.ScriptsNotDrawnRight.Count(script => script.Has(c)) < 2, $"U+{c:X4} is of one script");
    }

    [Fact]
    public static void TheWholeMessageOfAScriptWhoseLettersAreNotPutTogether() =>
        Equal("The text that begins \"\u0BB5\u0BA3\u0B95\u0BCD\u0B95\u0BAE\u0BCD\" on page 1 is in the Tamil script, and NuxPdf cannot put the letters of that script together yet: "
            + "vowel signs that belong before a letter stand after it, marks above and under a letter are not fitted to it, and joined letters are not formed. No other font helps. Put such a text in as a picture (PdfImage). "
            + "This is said once for each script, however many texts are in it.", Only(Drawn(All, "\u0BB5\u0BA3\u0B95\u0BCD\u0B95\u0BAE\u0BCD")));

    [Fact]
    public static void TwoScriptsInOneTextAreTwoWarnings() =>
        Assert.Equal(["Tamil", "Arabic"], Drawn(All, "\u05D0 \u0BB5\u0BA3\u0B95\u0BCD \u0628\u0628").Warnings.Select(w => PdfDocument.ScriptsNotDrawnRight.Single(one => one.Name.Length > 0 && w.Message.Contains($"the {one.Name} script")).Name));

    // ---- where there is none --------------------------------------------------------------------

    [Theory]
    [InlineData("\u0915\u092E\u0932")]              // Devanagari without a vowel sign
    [InlineData("\u0915\u093E \u0915\u0940 \u0915\u094B")] // vowel signs of Hindi that stand after the letter
    [InlineData("\u09AC\u09BE\u0982\u09B2\u09BE")]        // the same in Bengali, Punjabi, Gujarati, Odia, Tamil, Malayalam and Sinhala
    [InlineData("\u0A15\u0A3E \u0A95\u0ABE \u0B15\u0B3E \u0B95\u0BBE \u0D15\u0D3E \u0D9A\u0D82")]
    [InlineData("\u0E01\u0E32 \u0E01\u0E34 \u0E01\u0E38\u0E48")] // Thai: marks above and under a letter with room for them
    [InlineData("\u0E1B\u0E38 \u0E0D\u0E34 \u0E0D\u0E48")] // under a tall letter, and above one that reaches below the line
    [InlineData("\u0E23\u0E32\u0E04\u0E32")]        // Thai: no mark
    [InlineData("\u0E17\u0E35 \u0E01\u0E48\u0E32")] // a vowel above, and a tone mark above another letter
    [InlineData("\u0E01\u0E33")]                    // U+0E33 without a tone mark
    [InlineData("\u0E01\u0E38\u0E48")]              // a vowel beneath
    [InlineData("\u1780\u17B4\u1780\u17B5")]        // two vowels of Khmer that show nothing
    [InlineData("\u10D0\u10D1 \u1200\u1208")] // Georgian and Amharic
    [InlineData("\u05E9\u05DC\u05D5\u05DD \uFB2A\u05DC")] // Hebrew
    public static void WhatComesOutRightGivesNone(string text) =>
        Assert.Empty(Drawn(All, text).Warnings);

    /// <summary>Also where the font cannot tell whether there is room: these letters have it.</summary>
    [Fact]
    public static void ThaiMarksWithRoomGiveNoneInAnyFont() =>
        Assert.Empty(Drawn(Blank, "\u0E01\u0E32", "\u0E01\u0E34", "\u0E01\u0E38\u0E48", "\u0E1B\u0E38", "\u0E0D\u0E34", "\u0E0D\u0E48", "\u0E01\u0E33", "\u0E9A\u0EC8", "\u0E8D\u0EB8").Warnings);

    [Theory]
    [InlineData("\u0E01\u0E4D\u0E49")]
    [InlineData("\u0E01\u0E49\u0E33")]
    [InlineData("\u0E2A\u0E34\u0E17\u0E18\u0E34\u0E4C")]
    [InlineData("\u0E95\u0EC8\u0ECD")]
    [InlineData("\u0E99\u0EBB\u0EC9")]
    [InlineData("\u0E1B\u0E34")]        // into a tall letter
    [InlineData("\u0E1D\u0E48")]
    [InlineData("\u0E1F\u0E31")]
    [InlineData("\u0E2C\u0E4C")]
    [InlineData("\u0E1B\u0E33")]
    [InlineData("\u0E1D\u0E38\u0E48")] // with a vowel beneath it
    [InlineData("\u0E9B\u0EC8")]
    [InlineData("\u0E9D\u0EB9\u0EC9")]
    [InlineData("\u0E9F\u0EB3")]
    [InlineData("\u0E0D\u0E38")]        // into the part of a letter below the line
    [InlineData("\u0E0E\u0E39")]
    [InlineData("\u0E0F\u0E3A")]
    [InlineData("\u0E10\u0E38")]
    public static void AMarkThatRunsIntoAnotherOneOrIntoItsLetterInThaiAndLaoGivesOne(string text) => Only(Drawn(Blank, text));

    /// <summary>Whether a mark meets its letter is seen in the font: the bar of "Rod Sans" is 700 high and ends at 200, and its width is 300.</summary>
    [Theory]
    [InlineData(-250, 600, true, true)]    // from 50 to 150, and from 600 up
    [InlineData(-250, 700, false, false)]   // above it
    [InlineData(-100, 600, false, false)]   // beside it, on the right
    [InlineData(-400, 600, false, false)]   // and on the left
    [InlineData(-300, 600, false, true)]    // the letter is wider at the weight
    public static void AMarkOfThaiCountsWhereTheFontHasNoRoomForIt(int left, int bottom, bool stored, bool atTheWeight)
    {
        // The A is the tall letter and the V the mark, drawn at the weight 100, whose outlines are the stored ones, and at 400, where the A is 100 wider.
        foreach (bool weights in new[] { false, true })
        {
            var tables = VariableFont.Tables();
            foreach (string tag in weights ? new[] { "GPOS" } : ["fvar", "avar", "gvar", "HVAR", "MVAR", "GPOS"]) tables.Remove(tag);
            byte[] glyf = tables["glyf"], loca = tables["loca"], map = tables["cmap"];
            int at = BinaryPrimitives.ReadInt32BigEndian(loca.AsSpan(4 * VariableFont.V));
            // The box, and the first point of the four, which the others follow.
            foreach (var (place, value) in new[] { (2, left), (4, bottom), (6, left + 100), (8, bottom + 700), (19, left), (27, bottom) })
                BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(at + place), (short)value);
            for (int i = 1; i <= 2; i++)
                for (int k = 0; k < 2; k++) BinaryPrimitives.WriteUInt32BigEndian(map.AsSpan(28 + 12 * i + 4 * k), i == 1 ? 0xE1Bu : 0xE34u);
            BinaryPrimitives.WriteUInt32BigEndian(map.AsSpan(28 + 36), 0xE80);
            BinaryPrimitives.WriteUInt32BigEndian(map.AsSpan(28 + 40), 0xE80);
            var doc = Drawn(PdfFontFace.FromBytes(VariableFont.File(tables)), "\u0E1B\u0E34");
            Assert.Equal((weights ? atTheWeight : stored) ? [PdfWarningKind.ScriptNotSupported] : [], doc.Warnings.Select(w => w.Kind));
        }
    }

    /// <summary>The 49 languages of the README, wherever a text can stand: none of them has a warning, of a script or another.</summary>
    [Fact]
    public static void TheLanguagesOfTheBuiltInFontsGiveNoWarning()
    {
        foreach (var family in new[] { PdfFontFamily.Arimo, PdfFontFamily.Tinos, PdfFontFamily.Cousine.WithFallback(PdfFontFamily.Arimo) })
        {
            var doc = new Document { Font = family };
            var section = doc.AddSection();
            foreach (var language in Languages.All)
            {
                string text = $"{language.Name} {language.OwnName} {language.Sentence} {language.Letters}";
                section.AddParagraph(text).AddBold(text);
                var columns = section.AddColumns(2);
                columns.AddParagraph(string.Join('\u00AD', language.Sentence.EnumerateRunes()));
                columns.AddTable().AddRow(string.Join(' ', language.Letters.EnumerateRunes()), language.OwnName);
            }
            var pdf = doc.Render();
            TestOutput.Record(pdf.ToArray());
            Assert.Empty(doc.Warnings);
            Assert.Empty(pdf.Warnings);
        }
    }

    // ---- everywhere text can stand --------------------------------------------------------------

    private const string Hindi = "\u0939\u093F\u0928\u094D\u0926\u0940";

    [Fact]
    public static void ColumnsDividedWordsPicturesAndCodesAreSeenToo()
    {
        One(section => section.AddColumns(2).AddParagraph(Hindi));
        One(section => section.AddParagraph(string.Concat(Enumerable.Repeat(Hindi + "\u00AD", 60))));
        One(section => section.AddParagraph("a").AddFootnote(Hindi));
        One(section => section.AddTable().AddRow(Hindi, Hindi));
        var fonts = new PdfFontCollection().AddBytes(HostileFiles.WithTable(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "cmap", HostileFiles.CharacterMapOfGroups(new[] { (0x20u, 0x7Eu, 3u), (0x900u, 0x97Fu, 100u) })));
        One(section => section.AddImage(PdfImage.FromBytes(System.Text.Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' width='200' height='40'><text x='5' y='20' font-family='DejaVu Sans'>{Hindi}</text></svg>"), new PdfImageOptions { Fonts = fonts }), 200));
        // What a code holds is no text on the page.
        var code = new Document { Font = new PdfFontFamily(All) };
        code.AddSection().AddQrCode(Hindi);
        code.Render();
        Assert.Empty(code.Warnings);

        static void One(Action<Section> fill)
        {
            var doc = new Document { Font = new PdfFontFamily(All), Language = "hi" };
            fill(doc.AddSection());
            var pdf = doc.Render();
            TestOutput.Record(pdf.ToArray());
            var warning = Assert.Single(doc.Warnings);
            Equal(LayoutWarningKind.ScriptNotSupported, warning.Kind);
            Assert.Contains("the Devanagari script", warning.Message);
            Equal(warning.Message, Only(pdf));
            // Each time it is made.
            doc.Render();
            Assert.Single(doc.Warnings);
        }
    }

    // ---- with the other warnings ----------------------------------------------------------------

    /// <summary>Marks beside their letters ask for another font, which does not help these scripts, and does for the others.</summary>
    [Fact]
    public static void AMarkBesideItsLetterIsNotListedForAScriptThatNoFontHelps()
    {
        var beside = new[] { "\u0915\u0941", "\u0E01\u0E38", "a\u135D" }.Select(text => Drawn(All, text).Warnings.Select(w => w.Kind).ToList()).ToList();
        Assert.Equal([PdfWarningKind.ScriptNotSupported], beside[0]);
        Assert.Empty(beside[1]);
        Assert.Equal([PdfWarningKind.MissingCharacter], beside[2]);
    }

    [Fact]
    public static void AMarkTheFontLacksIsAMissingCharacterAndNoScript()
    {
        var doc = Drawn(PdfFontFamily.Arimo.Regular, Hindi);
        Equal(6, doc.Warnings.Count, "one for each character:");
        Assert.All(doc.Warnings, w => Equal(PdfWarningKind.MissingCharacter, w.Kind));
    }

    /// <summary>The kinds are numbers in a program that is built already: the new one has the place of the one it replaces, and the others keep theirs.</summary>
    [Fact]
    public static void TheKindHasTheNumberOfTheOneItReplaces()
    {
        Equal(21, (int)PdfWarningKind.ScriptNotSupported, "of a PdfDocument:");
        Equal(9, (int)LayoutWarningKind.ScriptNotSupported, "of a Document:");
    }
}

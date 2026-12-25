using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Text strings: titles, field names and values, bookmark titles and annotation text, as other producers write
/// them. They are in PDFDocEncoding unless they start with a mark for UTF-16BE or UTF-8.
/// </summary>
public static class TextStringTests
{
    // ISO 32000-1, Annex D, table D.2, "PDFDocEncoding character set": every code where the table has a
    // character that Latin-1 does not have at that code, with the Unicode value and name the table gives it.
    // Typed from the table for this test. The library has its own copy, in another form.
    private static readonly (byte Code, char Character, string Name)[] TableD2 =
    {
        (0x18, '˘', "BREVE"),
        (0x19, 'ˇ', "CARON"),
        (0x1A, 'ˆ', "MODIFIER LETTER CIRCUMFLEX ACCENT"),
        (0x1B, '˙', "DOT ABOVE"),
        (0x1C, '˝', "DOUBLE ACUTE ACCENT"),
        (0x1D, '˛', "OGONEK"),
        (0x1E, '˚', "RING ABOVE"),
        (0x1F, '˜', "SMALL TILDE"),
        (0x80, '•', "BULLET"),
        (0x81, '†', "DAGGER"),
        (0x82, '‡', "DOUBLE DAGGER"),
        (0x83, '…', "HORIZONTAL ELLIPSIS"),
        (0x84, '—', "EM DASH"),
        (0x85, '–', "EN DASH"),
        (0x86, 'ƒ', "LATIN SMALL LETTER F WITH HOOK"),
        (0x87, '⁄', "FRACTION SLASH"),
        (0x88, '‹', "SINGLE LEFT-POINTING ANGLE QUOTATION MARK"),
        (0x89, '›', "SINGLE RIGHT-POINTING ANGLE QUOTATION MARK"),
        (0x8A, '−', "MINUS SIGN"),
        (0x8B, '‰', "PER MILLE SIGN"),
        (0x8C, '„', "DOUBLE LOW-9 QUOTATION MARK"),
        (0x8D, '“', "LEFT DOUBLE QUOTATION MARK"),
        (0x8E, '”', "RIGHT DOUBLE QUOTATION MARK"),
        (0x8F, '‘', "LEFT SINGLE QUOTATION MARK"),
        (0x90, '’', "RIGHT SINGLE QUOTATION MARK"),
        (0x91, '‚', "SINGLE LOW-9 QUOTATION MARK"),
        (0x92, '™', "TRADE MARK SIGN"),
        (0x93, 'ﬁ', "LATIN SMALL LIGATURE FI"),
        (0x94, 'ﬂ', "LATIN SMALL LIGATURE FL"),
        (0x95, 'Ł', "LATIN CAPITAL LETTER L WITH STROKE"),
        (0x96, 'Œ', "LATIN CAPITAL LIGATURE OE"),
        (0x97, 'Š', "LATIN CAPITAL LETTER S WITH CARON"),
        (0x98, 'Ÿ', "LATIN CAPITAL LETTER Y WITH DIAERESIS"),
        (0x99, 'Ž', "LATIN CAPITAL LETTER Z WITH CARON"),
        (0x9A, 'ı', "LATIN SMALL LETTER DOTLESS I"),
        (0x9B, 'ł', "LATIN SMALL LETTER L WITH STROKE"),
        (0x9C, 'œ', "LATIN SMALL LIGATURE OE"),
        (0x9D, 'š', "LATIN SMALL LETTER S WITH CARON"),
        (0x9E, 'ž', "LATIN SMALL LETTER Z WITH CARON"),
        (0xA0, '€', "EURO SIGN"),
    };

    // The codes at which the table has no character.
    private static readonly byte[] Undefined = { 0x7F, 0x9F, 0xAD };

    private static string Read(params byte[] bytes) => new PdfString(bytes).ToText();

    /// <summary>The bytes that stand for these characters when each character is one byte: U+0084 is the byte 0x84.</summary>
    private static byte[] Bytes(string oneCharacterForEachByte) => Encoding.Latin1.GetBytes(oneCharacterForEachByte);

    private static byte[] Utf16(string text) => new byte[] { 0xFE, 0xFF }.Concat(Encoding.BigEndianUnicode.GetBytes(text)).ToArray();

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes);

    // ---- reading -----------------------------------------------------------------------------------------

    [Fact]
    public static void EveryByteIsReadAsTheTableOfTheStandardHasIt()
    {
        var table = TableD2.ToDictionary(row => row.Code);
        Equal(40, table.Count, "rows of the table that differ from Latin-1");
        var all = new StringBuilder();
        for (int code = 0; code <= 0xFF; code++)
        {
            // Everywhere else the table has the character Latin-1 has at that code, or no character at all.
            bool listed = table.TryGetValue((byte)code, out var row);
            char expected = listed ? row.Character : (char)code;
            string what = listed ? row.Name : Undefined.Contains((byte)code) ? "undefined in the table" : "as in Latin-1";
            string text = Read((byte)code);
            True(text.Length == 1 && text[0] == expected, $"byte 0x{code:X2} ({what}) should read as U+{(int)expected:X4} and reads as {string.Join(" ", text.Select(c => $"U+{(int)c:X4}"))}");
            all.Append(expected);
        }

        // And all of them in one string. It starts with a letter, so that its first bytes are not a mark.
        var bytes = new byte[257];
        bytes[0] = (byte)'x';
        for (int code = 0; code <= 0xFF; code++) bytes[code + 1] = (byte)code;
        Equal("x" + all, Read(bytes));
    }

    [Fact]
    public static void WellKnownCharactersAreAtTheirCodes()
    {
        // The table above and the library's were typed from the same page. These are written as the characters
        // themselves, the way a person would check a title in a viewer.
        Equal("•", Read(0x80), "bullet");
        Equal("†", Read(0x81), "dagger");
        Equal("…", Read(0x83), "ellipsis");
        Equal("—", Read(0x84), "em dash");
        Equal("–", Read(0x85), "en dash");
        Equal("ƒ", Read(0x86), "florin");
        Equal("−", Read(0x8A), "minus");
        Equal("‰", Read(0x8B), "per mille");
        Equal("„", Read(0x8C), "low double quote");
        Equal("“", Read(0x8D), "left double quote");
        Equal("”", Read(0x8E), "right double quote");
        Equal("‘", Read(0x8F), "left single quote");
        Equal("’", Read(0x90), "right single quote");
        Equal("™", Read(0x92), "trademark");
        Equal("ﬁ", Read(0x93), "fi ligature");
        Equal("ﬂ", Read(0x94), "fl ligature");
        Equal("Ł", Read(0x95), "L with stroke");
        Equal("Œ", Read(0x96), "OE");
        Equal("Š", Read(0x97), "S with caron");
        Equal("Ž", Read(0x99), "Z with caron");
        Equal("ı", Read(0x9A), "dotless i");
        Equal("ł", Read(0x9B), "l with stroke");
        Equal("œ", Read(0x9C), "oe");
        Equal("š", Read(0x9D), "s with caron");
        Equal("ž", Read(0x9E), "z with caron");
        Equal("€", Read(0xA0), "euro");
        Equal("˘", Read(0x18), "breve");
        Equal("ˇ", Read(0x19), "caron");
        Equal("˝", Read(0x1C), "double acute");
        Equal("¡", Read(0xA1), "inverted exclamation mark, where Latin-1 has it");
        Equal("ÿ", Read(0xFF), "y with diaeresis, where Latin-1 has it");
        Equal("Smörgåsbord – 5 € „billig“", Read(Bytes("Smörgåsbord \u0085 5 \u00A0 \u008Cbillig\u008D")));

        // And by number, because a dash and a minus, or two kinds of quotes, look alike on a screen.
        (byte Code, int Unicode, string Name)[] byNumber =
        {
            (0x18, 0x02D8, "breve"), (0x1F, 0x02DC, "small tilde"), (0x80, 0x2022, "bullet"), (0x83, 0x2026, "ellipsis"),
            (0x84, 0x2014, "em dash"), (0x85, 0x2013, "en dash"), (0x87, 0x2044, "fraction slash"), (0x8A, 0x2212, "minus"),
            (0x8C, 0x201E, "low double quote"), (0x8D, 0x201C, "left double quote"), (0x8E, 0x201D, "right double quote"),
            (0x8F, 0x2018, "left single quote"), (0x90, 0x2019, "right single quote"), (0x91, 0x201A, "low single quote"),
            (0x92, 0x2122, "trademark"), (0x93, 0xFB01, "fi ligature"), (0x94, 0xFB02, "fl ligature"),
            (0x95, 0x0141, "L with stroke"), (0x9A, 0x0131, "dotless i"), (0x9B, 0x0142, "l with stroke"), (0xA0, 0x20AC, "euro"),
        };
        foreach (var (code, unicode, name) in byNumber) Equal(unicode, (int)Read(code)[0], $"{name}, byte 0x{code:X2}");
    }

    [Fact]
    public static void TheCharactersOfTheTableAreTheOnesOtherEncodingsHaveOutsideLatin1()
    {
        // A check on the Unicode values that does not come from the table: PDFDocEncoding was made to hold every
        // character of the encodings PDF uses for fonts. .NET knows two of those, Windows-1252 and Mac OS Roman.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var expected = new SortedSet<char>();

        // Windows-1252 has 27 characters between 0x80 and 0x9F, and leaves five codes there unused.
        var windows = Encoding.GetEncoding(1252);
        for (int code = 0x80; code <= 0x9F; code++)
            if (code is not (0x81 or 0x8D or 0x8F or 0x90 or 0x9D)) expected.Add(windows.GetString(new[] { (byte)code })[0]);
        Equal(27, expected.Count, "characters of Windows-1252 that Latin-1 does not have");

        // Mac OS Roman adds the accents that stand alone, the two ligatures, the fraction slash and the dotless i.
        var mac = Encoding.GetEncoding(10000);
        foreach (byte code in new byte[] { 0xDA, 0xDE, 0xDF, 0xF5, 0xF9, 0xFA, 0xFB, 0xFD, 0xFE, 0xFF })
            expected.Add(mac.GetString(new[] { code })[0]);

        // Three more come from the Adobe standard Latin character set alone.
        expected.UnionWith("Łł−");

        Equal(string.Concat(expected), string.Concat(new SortedSet<char>(TableD2.Select(row => row.Character))), "the characters of the table");
        // And the library gives exactly these for the codes the table has them at.
        Equal(string.Concat(expected), string.Concat(new SortedSet<char>(TableD2.Select(row => Read(row.Code)[0]))), "the characters the library reads");
    }

    [Fact]
    public static void AByteTheTableLeavesUndefinedReadsAsTheCharacterOfTheSameNumber()
    {
        // Decided here, because the standard does not say: 0x7F, 0x9F and 0xAD, which the table leaves out, and
        // the control codes, which only the first edition of the standard lists, read as U+007F, U+009F, U+00AD
        // and the control characters. So no two bytes read as the same character.
        Equal("\u007F", Read(0x7F));
        Equal("\u009F", Read(0x9F));
        Equal("\u00AD", Read(0xAD));
        Equal("a\tb\r\nc", Read(Bytes("a\tb\r\nc")), "tab and line ends, which a form value may hold");
        for (int code = 0; code < 0x18; code++) Equal(((char)code).ToString(), Read((byte)code), $"control code 0x{code:X2}");

        var seen = new HashSet<string>();
        for (int code = 0; code <= 0xFF; code++) True(seen.Add(Read((byte)code)), $"byte 0x{code:X2} reads as a character that another byte reads as too");
    }

    [Fact]
    public static void Utf16IsReadWithItsSurrogatePairs()
    {
        Equal("Grüße, 日本語, 😀 and 𝄞", Read(Utf16("Grüße, 日本語, 😀 and 𝄞")));
        Equal("\U0001F600", Read(0xFE, 0xFF, 0xD8, 0x3D, 0xDE, 0x00), "one character from a pair of surrogates");

        // Half of a pair is not a character. It reads as U+FFFD, the character for "something was here".
        Equal("a�b", Read(0xFE, 0xFF, 0x00, 0x61, 0xD8, 0x3D, 0x00, 0x62), "a high surrogate without its low one");
        Equal("a�b", Read(0xFE, 0xFF, 0x00, 0x61, 0xDE, 0x00, 0x00, 0x62), "a low surrogate without its high one");
        Equal("a�", Read(0xFE, 0xFF, 0x00, 0x61, 0xD8, 0x3D), "a high surrogate at the end");

        // A last byte without its pair is left out: some producers end a string with one zero byte.
        Equal("ab", Read(0xFE, 0xFF, 0x00, 0x61, 0x00, 0x62, 0x00));

        // Not in the standard, but written by some producers: the low byte first, after the mark FF FE.
        Equal("a😀", Read(0xFF, 0xFE, 0x61, 0x00, 0x3D, 0xD8, 0x00, 0xDE));
    }

    [Fact]
    public static void ALanguageEscapeInUtf16IsNotPartOfTheText()
    {
        // U+001B, a language code, perhaps a country code, U+001B: it says which language the text after it
        // is in. ISO 32000-1, 7.9.2.2 gives the codes one byte for each letter.
        Equal("Hello", Read(0xFE, 0xFF, 0x00, 0x1B, (byte)'e', (byte)'n', 0x00, 0x1B, 0x00, 0x48, 0x00, 0x65, 0x00, 0x6C, 0x00, 0x6C, 0x00, 0x6F), "language");
        Equal("Hi", Read(0xFE, 0xFF, 0x00, 0x1B, (byte)'e', (byte)'n', (byte)'U', (byte)'S', 0x00, 0x1B, 0x00, 0x48, 0x00, 0x69), "language and country");
        Equal("Hi", Read(0xFE, 0xFF, 0x00, 0x1B, (byte)'e', (byte)'n', (byte)'-', (byte)'U', (byte)'S', 0x00, 0x1B, 0x00, 0x48, 0x00, 0x69), "with a hyphen, an odd number of bytes");

        // Two bytes for each letter, like the text around it, is also found.
        Equal("Hi", Read(Utf16("\u001Ben\u001BHi")), "letters of two bytes");
        Equal("Hi", Read(Utf16("\u001BenUS\u001BHi")), "language and country, letters of two bytes");

        // In the middle of a string, and more than once.
        Equal("Hello Welt", Read(Utf16("\u001Ben\u001BHello \u001Bde\u001BWelt")));
        Equal("😀 ja", Read(Utf16("😀 \u001Bnl\u001Bja")), "after a surrogate pair");
        Equal("é", Read(0xFF, 0xFE, 0x1B, 0x00, (byte)'f', (byte)'r', 0x1B, 0x00, 0xE9, 0x00), "with the low byte first");

        // U+001B that does not start a language code is a character of the text like any other.
        Equal("a\u001Bb", Read(Utf16("a\u001Bb")), "no second U+001B");
        Equal("a\u001B\u001Bb", Read(Utf16("a\u001B\u001Bb")), "nothing between the two");
        Equal("a\u001B 日本 \u001Bb", Read(Utf16("a\u001B 日本 \u001Bb")), "not a language code between the two");

        // In PDFDocEncoding the byte 0x1B is a character of its own, the dot above.
        Equal("˙en˙Hi", Read(Bytes("\u001Ben\u001BHi")));
    }

    [Fact]
    public static void Utf8IsReadAfterItsMark()
    {
        byte[] mark = { 0xEF, 0xBB, 0xBF };
        Equal("Zoë, 日本語, 😀", Read(mark.Concat(Encoding.UTF8.GetBytes("Zoë, 日本語, 😀")).ToArray()));
        Equal("a�b", Read(0xEF, 0xBB, 0xBF, (byte)'a', 0xFF, (byte)'b'), "a byte that is not UTF-8");
        // Without the mark the same bytes are PDFDocEncoding: two characters for the two bytes of "ë".
        Equal("ZoÃ«", Read(Encoding.UTF8.GetBytes("Zoë")));
    }

    [Fact]
    public static void AnEmptyStringAndAMarkWithNothingAfterItAreEmptyText()
    {
        Equal("", Read());
        Equal("", Read(0xFE, 0xFF), "the mark of UTF-16BE alone");
        Equal("", Read(0xEF, 0xBB, 0xBF), "the mark of UTF-8 alone");
        Equal("", Read(0xFF, 0xFE), "the mark of UTF-16 with the low byte first, alone");
        Equal("", Read(0xFE, 0xFF, 0x00), "a mark and half a character");
        // Part of a mark is not a mark.
        Equal("þ", Read(0xFE));
        Equal("ï»", Read(0xEF, 0xBB));
    }

    // ---- a file from another producer ----------------------------------------------------------------------

    private static readonly byte[] TitleBytes = Bytes("Q1 \u0084 Plan \u0080 \u008DDraft\u008E \u00A0 5 \u0092");
    private const string TitleText = "Q1 — Plan • “Draft” € 5 ™";
    private static readonly byte[] AuthorBytes = Bytes("Zoë \u0097koda & \u009Cuvre");
    private const string AuthorText = "Zoë Škoda & œuvre";
    private static readonly byte[] FieldNameBytes = Bytes("Preis\u00A0\u0085netto");
    private const string FieldNameText = "Preis€–netto";
    private static readonly byte[] FieldValueBytes = Bytes("\u008DJa\u008E \u0080 5 \u00A0\r\nzweite Zeile\u0083");
    private const string FieldValueText = "“Ja” • 5 €\r\nzweite Zeile…";
    private static readonly byte[] BookmarkBytes = Bytes("Kapitel 1 \u0085 \u008FStart\u0090");
    private const string BookmarkText = "Kapitel 1 – ‘Start’";
    private static readonly byte[] NoteBytes = Bytes("Prüfen \u0084 später\u0083 \u0093n");
    private const string NoteText = "Prüfen — später… ﬁn";
    // UTF-16BE with a language escape, and UTF-8 with its mark, as PDF 2.0 allows it.
    private static readonly byte[] SubjectBytes = new byte[] { 0xFE, 0xFF, 0x00, 0x1B, (byte)'j', (byte)'a', 0x00, 0x1B }.Concat(Encoding.BigEndianUnicode.GetBytes("日本語 😀")).ToArray();
    private const string SubjectText = "日本語 😀";
    private static readonly byte[] KeywordsBytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("naïve, 日本")).ToArray();
    private const string KeywordsText = "naïve, 日本";

    private const string PageText = "This page has text of its own.";

    /// <summary>
    /// A file with a title, an author, a form field, a bookmark and a note, each a text string in PDFDocEncoding
    /// written between parentheses with its bytes as they are, the way most producers write them.
    /// </summary>
    private static byte[] FileFromAnotherProducer() => RawPdf.Build("/Root 1 0 R /Info 10 0 R",
        "<</Type /Catalog /Pages 2 0 R /Outlines 8 0 R /AcroForm <</Fields [7 0 R] /DA (/Helv 0 Tf 0 g)>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <</Font <</F1 5 0 R>>>> /Contents 4 0 R /Annots [6 0 R 7 0 R]>>",
        RawPdf.Stream("", Encoding.ASCII.GetBytes($"BT /F1 12 Tf 20 250 Td ({PageText}) Tj ET")),
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>",
        $"<</Type /Annot /Subtype /Text /Rect [20 200 40 220] /Contents {RawPdf.Literal(NoteBytes)}>>",
        $"<</Type /Annot /Subtype /Widget /FT /Tx /Rect [20 150 200 170] /P 3 0 R /T {RawPdf.Literal(FieldNameBytes)} /V {RawPdf.Literal(FieldValueBytes)}>>",
        "<</Type /Outlines /First 9 0 R /Last 9 0 R /Count 1>>",
        $"<</Title {RawPdf.Literal(BookmarkBytes)} /Parent 8 0 R /Dest [3 0 R /Fit]>>",
        $"<</Title {RawPdf.Literal(TitleBytes)} /Author {RawPdf.Literal(AuthorBytes)} /Subject {RawPdf.Hex(SubjectBytes)} /Keywords {RawPdf.Hex(KeywordsBytes)}>>");

    private static PdfDictionary Bookmark(PdfDocument doc) => doc.Catalog.GetDict("Outlines")!.GetDict("First")!;
    private static PdfDictionary Note(PdfDocument doc) => (PdfDictionary)doc.Pages[0].Dictionary.GetArray("Annots")![0];

    [Fact]
    public static void TextOfAFileInPdfDocEncodingComesBackWithTheRightCharacters()
    {
        var doc = PdfDocument.Open(FileFromAnotherProducer());
        Equal(TitleText, doc.Info.Title, "title");
        Equal(AuthorText, doc.Info.Author, "author");
        Equal(SubjectText, doc.Info.Subject, "subject, in UTF-16BE with a language escape");
        Equal(KeywordsText, doc.Info.Keywords, "keywords, in UTF-8");

        var field = doc.Form!.Fields.Single();
        Equal(FieldNameText, field.Name, "field name");
        Equal(FieldValueText, field.Value, "field value");
        Equal(FieldValueText, doc.Form[FieldNameText].Value, "the field is found by its name");

        Equal(BookmarkText, Bookmark(doc).GetText("Title"), "bookmark title");
        Equal(NoteText, Note(doc).GetText("Contents"), "annotation text");
    }

    [Fact]
    public static void AFieldValueStoredAsAStreamIsReadAsATextString()
    {
        // A long value may be a stream. It is a text string all the same (ISO 32000-1, 7.9.3).
        static string? ValueOf(byte[] stored) => PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Annots [4 0 R]>>",
            "<</Type /Annot /Subtype /Widget /FT /Tx /Ff 4096 /Rect [20 150 200 170] /P 3 0 R /T (long) /V 5 0 R>>",
            RawPdf.Stream("", stored))).Form!["long"].Value;

        Equal(FieldValueText, ValueOf(FieldValueBytes), "PDFDocEncoding");
        Equal("Grüße — 日本語 😀", ValueOf(Utf16("Grüße — 日本語 😀")), "UTF-16BE");
    }

    [Fact]
    public static void TheDefaultAppearanceOfAFieldIsNotReadAsText()
    {
        // /DA is page content: a font name and operators. Its bytes go into the field's appearance as they are.
        // Read as a text string, the byte 0x84 in this font name would become a dash and then a question mark.
        // The form's resources have the font under the same name, there with the letter A that #41 stands for.
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R] /DR <</Font <</F\u0084A 5 0 R>>>>>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Annots [4 0 R]>>",
            "<</Type /Annot /Subtype /Widget /FT /Tx /Rect [20 150 200 170] /P 3 0 R /T (name) /DA (/F\u0084#41 9 Tf 0 g)>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>"));
        doc.Form!["name"].SetValue("Ada");
        var appearance = (PdfStream)PdfDocument.Open(doc.ToArray()).Form!["name"].Dictionary.GetDict("AP")!.Get("N")!;
        True(Hex(appearance.Decode()).Contains(Hex(Bytes("/F\u0084#41 9 Tf"))), "the font name has the bytes it had");
    }

    // ---- writing -------------------------------------------------------------------------------------------

    [Fact]
    public static void TextIsWrittenOneByteEachWhereThatIsSafeAndAsUtf16Otherwise()
    {
        static string Written(string text) => Hex(PdfString.FromText(text).Bytes);

        // One byte for each character, where PDFDocEncoding and Latin-1 have the same code for it.
        Equal(Hex(Bytes("Plain text, 100%")), Written("Plain text, 100%"));
        Equal(Hex(Bytes("Grüße, ¡señor! ÿ")), Written("Grüße, ¡señor! ÿ"));
        Equal(Hex(Bytes("two\r\nlines\tand a tab")), Written("two\r\nlines\tand a tab"));
        Equal("", Written(""));

        // UTF-16BE with its mark for everything else, also where PDFDocEncoding has the character: a program that
        // takes PDFDocEncoding for Latin-1 would show something else for these.
        Equal("FEFF2014", Written("—"));
        Equal("FEFF20AC", Written("€"));
        Equal("FEFF0041D83DDE00", Written("A😀"));
        Equal("FEFF65E5672C", Written("日本"));
        // Characters that have no code in PDFDocEncoding at all.
        Equal("FEFF006100AD0062", Written("a\u00ADb"));      // the soft hyphen: the table has nothing at 0xAD
        Equal("FEFF0001", Written("\u0001"));
        Equal("FEFF007F", Written("\u007F"));
        Equal("FEFF00A0", Written("\u00A0"));                // the no-break space: 0xA0 is the euro sign
        // Text that would begin with the bytes of a mark, and so be read as Unicode.
        Equal("FEFF00FE00FF0061", Written("þÿa"));
        Equal("FEFF00FF00FE0061", Written("ÿþa"));
        Equal("FEFF00EF00BB00BF0061", Written("ï»¿a"));
        Equal(Hex(Bytes("aþÿ")), Written("aþÿ"));  // not at the start: one byte each
    }

    [Fact]
    public static void WhatIsWrittenIsReadBackAsItWas()
    {
        var texts = new List<string>
        {
            "", "Plain", "Grüße", "þÿ", "ÿþ", "ï»¿", "þ", "a\u00ADb", "tab\tline\r\nend", "— • “ ” € ™", "日本語", "😀", "𝄞 and 😀",
            "˘ˇ", "\uFEFFmark as text", "\u00A0", "\u007F\u0080\u009F", "an escape character \u001B alone",
        };
        // Every character that fits in one UTF-16 unit, one at a time and next to a letter.
        for (int code = 0; code <= 0xFFFF; code++)
        {
            if (char.IsSurrogate((char)code)) continue;
            texts.Add(((char)code).ToString());
            if (code < 0x400) texts.Add("a" + (char)code + "b");
        }
        foreach (string text in texts)
        {
            var written = PdfString.FromText(text);
            if (written.ToText() != text)
                throw new Exception($"{string.Join(" ", text.Select(c => $"U+{(int)c:X4}"))} was written as <{Hex(written.Bytes)}> and reads back as {string.Join(" ", written.ToText().Select(c => $"U+{(int)c:X4}"))}");
        }

        // The one kind of text that does not come back as it was written: text that holds what a file means by a
        // language escape.
        Equal("Hi", PdfString.FromText("\u001Ben\u001BHi").ToText());
    }

    // ---- open and save -------------------------------------------------------------------------------------

    [Fact]
    public static void AStringThatIsNotChangedIsWrittenBackByteForByte()
    {
        var doc = PdfDocument.Open(FileFromAnotherProducer());
        // Reading the text changes nothing, and neither does setting a value to the text it has.
        _ = doc.Info.Title + doc.Form!.Fields[0].Value + Bookmark(doc).GetText("Title");
        doc.Info.Title = TitleText;
        doc.Info.Subject = SubjectText;
        Note(doc).SetText("Contents", NoteText);
        doc.CompressObjects = false;    // so that the strings can be looked for in the saved file
        byte[] saved = doc.ToArray();

        var back = PdfDocument.Open(saved);
        var info = back.Trailer.GetDict("Info")!;
        var expected = new (string What, byte[] Bytes, PdfObject? Read)[]
        {
            ("title", TitleBytes, info.Get("Title")),
            ("author", AuthorBytes, info.Get("Author")),
            ("subject", SubjectBytes, info.Get("Subject")),
            ("keywords", KeywordsBytes, info.Get("Keywords")),
            ("field name", FieldNameBytes, back.Form!.Fields[0].Dictionary.Get("T")),
            ("field value", FieldValueBytes, back.Form.Fields[0].Dictionary.Get("V")),
            ("bookmark title", BookmarkBytes, Bookmark(back).Get("Title")),
            ("annotation text", NoteBytes, Note(back).Get("Contents")),
        };
        string file = Encoding.Latin1.GetString(saved);
        foreach (var (what, bytes, read) in expected)
        {
            Equal(Hex(bytes), Hex(((PdfString)read!).Bytes), what);
            // In the file itself, not only as NuxPdf reads it back. A string with bytes that are not printable
            // ASCII is written in hexadecimal.
            True(file.Contains("<" + Hex(bytes) + ">"), $"the saved file has the bytes of the {what}");
        }
        Equal(SubjectText, back.Info.Subject, "the subject still reads without its language escape");
    }

    [Fact]
    public static void AChangedStringIsWrittenAnewAndTheOthersAreKept()
    {
        const string title = "Отчёт 日本語 😀 — “новый”", value = "Zoë — 5 €";
        var doc = PdfDocument.Open(FileFromAnotherProducer());
        doc.Info.Title = title;
        doc.Form!.Fields[0].SetValue(value);
        byte[] saved = doc.ToArray();

        var back = PdfDocument.Open(saved);
        Equal(title, back.Info.Title, "a title outside PDFDocEncoding");
        Equal(Hex(Utf16(title)), Hex(((PdfString)back.Trailer.GetDict("Info")!.Get("Title")!).Bytes), "written as UTF-16BE with its mark");
        Equal(value, back.Form!.Fields[0].Value, "the new field value");
        Equal(AuthorText, back.Info.Author, "the author, which was not changed");
        Equal(Hex(AuthorBytes), Hex(((PdfString)back.Trailer.GetDict("Info")!.Get("Author")!).Bytes), "and has the bytes it had");
        Equal(FieldNameText, back.Form.Fields[0].Name);
        Equal(BookmarkText, Bookmark(back).GetText("Title"));
        Equal(NoteText, Note(back).GetText("Contents"));
    }

    [Fact]
    public static void AnotherReaderStillReadsThePageAfterTheTitleWasChanged()
    {
        byte[] original = FileFromAnotherProducer();
        Assert.Contains(PageText, IndependentReader.TextOf(original));   // the file made by hand is one a reader accepts

        var doc = PdfDocument.Open(original);
        doc.Info.Title = "Отчёт 日本語 😀";
        Assert.Contains(PageText, IndependentReader.TextOf(doc.ToArray()));
    }
}

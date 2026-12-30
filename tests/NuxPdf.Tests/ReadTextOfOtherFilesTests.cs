using System.Globalization;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-260. What other programs put into files: encodings, maps, forms, layers, tags. Each file here is written by hand.</summary>
public static class ReadTextOfOtherFilesTests
{
    private const string Helvetica = "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>";

    /// <summary>A file with one page of 600 by 800. Object 4 is its content and 5 its font F; the others are numbered from 6.</summary>
    internal static byte[] File(string content, string font = Helvetica, string resources = "", string page = "", string catalog = "", params string[] others) => RawPdf.Build("/Root 1 0 R",
    [
        $"<</Type /Catalog /Pages 2 0 R {catalog}>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 4 0 R /Resources <</Font <</F 5 0 R>> {resources}>> {page}>>",
        Data(content), font, .. others,
    ]);

    internal static string Data(string content, string entries = "") => RawPdf.Stream(entries, Encoding.Latin1.GetBytes(content));

    private static PdfPageText Read(byte[] file) => PdfDocument.Open(file).Pages[0].ReadText();

    internal static string Shown(string shown, string font, params string[] others) => Read(File($"BT /F 12 Tf 72 700 Td {shown} Tj ET", font, others: others)).Text;

    [Fact]
    public static void EachOperatorThatShowsTextMovesOnAsItShould()
    {
        // Lines by Td, TD, T*, ' and ", and moves within TJ: a wide one is a space, a narrow one is not.
        var read = Read(File("BT /F 12 Tf 14 TL 72 700 Td (One) Tj 0 -14 Td (Two) Tj 0 -14 TD (Three) Tj T* (Four) Tj (Five) ' 5 1 (Six a) \" ET BT /F 12 Tf 1 0 0 1 72 600 Tm [(Se) 20 (ven) -300 (eight)] TJ ET"));
        Equal("One\nTwo\nThree\nFour\nFive\nSix a\nSeven eight", read.Text);
        // S 667, i 222, x 500 and the space 278, each with 1 point more, and 5 more for the space.
        Near(72 + 12 * 1.389 + 3 + 12 * 0.278 + 6, read.Lines[5].Words[1].Area.X, "the spaces of Tw and Tc:");
        // Scaled to half its width, in a state that is saved and given back.
        read = Read(File("q 2 0 0 2 0 0 cm BT /F 12 Tf 50 Tz 36 350 Td (WW) Tj ET Q BT /F 12 Tf 72 650 Td (End) Tj ET"));
        Near(12 * 0.944 * 2, read.Lines[0].Area.Width, "half as wide and twice as large:");
        Near(72, read.Lines[0].Area.X, "X:");
        Near(12 * (0.667 + 0.556 * 2), read.Lines[1].Area.Width, "after Q everything is as before:");
    }

    [Fact]
    public static void StringsAreReadHoweverTheyAreWritten()
    {
        Equal("a(b)c\\", Shown(@"(a\(b\)c\\)", Helvetica));
        Equal("a(b)c", Shown("(a(b)c)", Helvetica));
        Equal("AB1", Shown(@"(\101\1021)", Helvetica));
        Equal("ABC", Shown("(A\\\nB\\\r\nC)", Helvetica));
        Equal("Hej", Shown("<48 65 6A>", Helvetica));
        Equal("Hp", Shown("<48 7>", Helvetica));
    }

    [Fact]
    public static void TheMapToUnicodeSaysWhatACodeStandsFor()
    {
        const string Font = "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /ToUnicode 6 0 R>>";
        static string Map(string body) => Data("/CIDInit /ProcSet findresource begin begincmap 1 begincodespacerange <00> <FF> endcodespacerange " + body + " endcmap");
        Equal("xyz ß", Shown("(ABC D)", Font, Map("1 beginbfrange <41> <43> <0078> endbfrange 2 beginbfchar <44> <00DF> <20> <0020> endbfchar")));
        // A list of texts, one of them with letters that are drawn as one, and a character of two units.
        Equal("offi𝔸𝔹", Shown("(ABCD)", Font, Map("2 beginbfrange <41> <42> [<006F> <FB03>] <43> <44> <D835DD38> endbfrange")));
        // A character for private use says nothing. The font does not either, so that is told.
        Equal("�b", Shown("(\\001b)", Font, Map("1 beginbfchar <01> <F6C1> endbfchar")));
    }

    [Fact]
    public static void HalfACharacterIsNeverGiven()
    {
        // A range that counts on into the halves of characters of two units: such a text cannot be normalized, or written to a file.
        const string Font = "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /ToUnicode 6 0 R>>";
        string map = Data("begincmap 1 beginbfrange <41> <43> <D7FF> <44> <45> <FB01D7FF> endbfrange 1 beginbfchar <46> <D835> endbfchar endcmap");
        Equal("x\uFFFD\uFFFDx", Shown("(xBCx)", Font, map));
        Equal("fi\uFFFD", Shown("(E)", Font, map));
        // What is no character is as bad.
        Equal("fi\uFFFD\uFFFD", Shown("(AB)", Font, Data("begincmap 2 beginbfchar <41> <FB01FFFE> <42> <FFFF> endbfchar endcmap")));
        Equal("F", Shown("(F)", Font, map), "a half in the map itself counts as nothing said:");
        Equal("a𝔸b", Read(File("/Span <</ActualText <FEFF0061D835DD380062>>> BDC BT /F 12 Tf 72 700 Td (abc) Tj ET EMC")).Text, "shared out among three:");
        Equal("a\uFFFDb", Read(File("/Span <</ActualText <FEFF0061D8350062>>> BDC BT /F 12 Tf 72 700 Td (abc) Tj ET EMC")).Text);
    }

    [Fact]
    public static void PlacesAreInTheOrderOfThePageHoweverManyLinesItHas()
    {
        var content = new StringBuilder("BT /F 0.1 Tf ");
        // So many that a number made of line and word is larger than an int.
        for (int i = 0; i < 22_000; i++) content.Append(CultureInfo.InvariantCulture, $"1 0 0 1 {i % 2 * 300} {799 - i * 0.03:0.###} Tm (a{i % 10}) Tj ");
        var read = Read(File(content + "ET"));
        True(read.Lines.Count > 21_500, "lines: " + read.Lines.Count);
        var found = read.Find("a");
        Equal(read.Lines.Sum(line => line.Words.Count), found.Count);
        True(found.Zip(read.Lines.SelectMany(line => line.Words)).All(two => two.First.Areas[0].Y == two.Second.Area.Y), "the order");
    }

    [Fact]
    public static void TheNamesOfTheLettersAndTheEncodingsOfTheStandardAreKnown()
    {
        static string Font(string encoding, string name = "Helvetica") => $"<</Type /Font /Subtype /Type1 /BaseFont /{name} {(encoding.Length > 0 ? "/Encoding " + encoding : "")}>>";
        Equal("AÄŁß€", Shown("(ABCDE)", Font("<</Differences [66 /Adieresis /Lslash /germandbls /Euro]>>")));
        Equal("ĂffiΩ−", Shown("(ABCD)", Font("<</Differences [65 /uni0102 /f_f_i /Omega /minus]>>")));
        Equal("a1ș", Shown("(ABC)", Font("<</Differences [65 /a.sc /one.oldstyle /scommaaccent]>>")));
        Equal("�A�", Shown("(BAC)", Font("<</Differences [66 / /_.x]>>")), "a name of nothing:");
        Equal("��A", Shown("(BCA)", Font("<</Differences [66 /g123 /uniF1C1]>>")));
        Equal("“x”€", Shown("(\\223x\\224\\200)", Font("/WinAnsiEncoding")));
        Equal("é†Ω", Shown("(\\216\\240\\275)", Font("/MacRomanEncoding")));
        Equal("’fi–", Shown("('\\256\\261)", Font("/StandardEncoding")));
        Equal("αβ≤•", Shown("(ab\\243\\267)", Font("", "Symbol")));
        Equal("✔●", Shown("(4l)", Font("", "ZapfDingbats")));
    }

    [Fact]
    public static void WordWritesTheSignsOfTheFontSymbolForPrivateUse()
    {
        string map = Data("begincmap 1 beginbfchar <01> <F0B7> endbfchar endcmap");
        Equal("•", Shown("(\\001)", "<</Type /Font /Subtype /TrueType /BaseFont /ABCDEF+SymbolMT /ToUnicode 6 0 R>>", map));
        Equal("�", Shown("(\\001)", "<</Type /Font /Subtype /TrueType /BaseFont /ABCDEF+Wingdings /ToUnicode 6 0 R>>", map), "of another font the sign is not known:");
    }

    [Theory]
    [InlineData("UniJIS-UTF16-H", "<65E5672C8A9E>", "日本語")]
    [InlineData("UniGB-UCS2-H", "<4E2D6587>", "中文")]
    [InlineData("90ms-RKSJ-H", "<93FA967B8CEA41>", "日本語A")]
    [InlineData("GBK-EUC-H", "<D6D0CEC4>", "中文")]
    [InlineData("ETen-B5-H", "<A4A4A4E5>", "中文")]
    [InlineData("KSCms-UHC-H", "<C7D1B1DB>", "한글")]
    [InlineData("EUC-H", "<C6FCCBDC>", "日本")]
    public static void ChineseJapaneseAndKoreanAreReadByTheEncodingThatTheFileNames(string encoding, string shown, string expected) =>
        Equal(expected, Shown(shown, $"<</Type /Font /Subtype /Type0 /BaseFont /X /Encoding /{encoding} /DescendantFonts [<</Type /Font /Subtype /CIDFontType0 /BaseFont /X>>]>>"));

    [Fact]
    public static void TextThatRunsDownIsReadDown()
    {
        var read = Read(File("BT /F 20 Tf 400 700 Td <65E5672C> Tj ET BT /F 20 Tf 360 700 Td <8A9E> Tj ET",
            "<</Type /Font /Subtype /Type0 /BaseFont /X /Encoding /UniJIS-UTF16-V /DescendantFonts [<</Type /Font /Subtype /CIDFontType0 /BaseFont /X>>]>>"));
        Equal("日本\n語", read.Text);
        True(read.Lines[0].Area.Height > read.Lines[0].Area.Width * 1.5, $"the line is high: {read.Lines[0].Area}");
    }

    [Fact]
    public static void WidthsComeFromTheFontOfTheFile()
    {
        const string Composite = "<</Type /Font /Subtype /Type0 /BaseFont /X /Encoding /Identity-H /ToUnicode 6 0 R /DescendantFonts [<</Type /Font /Subtype /CIDFontType2 /BaseFont /X /DW 500 /W [65 [600 700] 67 70 800]>>]>>";
        var read = Read(File("BT /F 10 Tf 0 700 Td <00410042004400500051> Tj ET", Composite,
            others: Data("begincmap 1 begincodespacerange <0000> <FFFF> endcodespacerange 1 beginbfrange <0000> <00FF> <0000> endbfrange endcmap")));
        Equal("ABDPQ", read.Text);
        Near(6 + 7 + 8 + 5 + 5, read.Lines[0].Area.Width, "a list, a range and the usual width:");
        read = Read(File("BT /F 10 Tf 0 700 Td (AB) Tj ET", "<</Type /Font /Subtype /TrueType /BaseFont /X /FirstChar 65 /Widths [400] /FontDescriptor <</MissingWidth 900>>>>"));
        Near(4 + 9, read.Lines[0].Area.Width, "simple fonts:");
        // A Type 3 font has a measure of its own.
        read = Read(File("BT /F 10 Tf 0 700 Td (AA) Tj ET", "<</Type /Font /Subtype /Type3 /FontMatrix [0.01 0 0 0.01 0 0] /FontBBox [0 0 100 100] /FirstChar 65 /Widths [70] /Encoding <</Differences [65 /A]>>>>"));
        Equal("AA", read.Text);
        Near(14, read.Lines[0].Area.Width, "Type 3:");
    }

    [Fact]
    public static void WhatStandsInPlaceOfTheLettersIsTaken()
    {
        Equal("Zucker", Read(File("BT /F 12 Tf 72 700 Td (Zu) Tj /Span <</ActualText (c)>> BDC (k-) Tj EMC (ker) Tj ET")).Text);
        Equal("a rich fi", Read(File("BT /F 12 Tf 72 700 Td (a ) Tj /Span <</ActualText <FEFF0072006900630068>>> BDC (\\001) Tj EMC ( ) Tj /P1 /N BDC (x) Tj EMC ET", resources: "/Properties <</N <</ActualText (fi)>>>>")).Text);
        // One in another: the outer one counts.
        Equal("out", Read(File("BT /F 12 Tf 72 700 Td /Span <</ActualText (out)>> BDC (a) Tj /Span <</ActualText (in)>> BDC (b) Tj EMC EMC ET")).Text);
    }

    [Fact]
    public static void FormsAreReadWhereTheyAreDrawnAndNoneWithinItself()
    {
        string form = Data("BT /F 12 Tf 10 10 Td (Letterhead) Tj ET /X Do", "/Type /XObject /Subtype /Form /BBox [0 0 200 50] /Matrix [1 0 0 1 5 0] /Resources <</Font <</F 5 0 R>> /XObject <</X 6 0 R>>>>");
        var read = Read(File("q 1 0 0 1 100 700 cm /X Do Q q 1 0 0 1 100 500 cm /X Do Q", resources: "/XObject <</X 6 0 R>>", others: form));
        Equal("Letterhead\nLetterhead", read.Text);
        Near(115, read.Lines[0].Area.X, "X:");
        True(read.Lines[0].Area.Y is > 78 and < 90, $"Y: {read.Lines[0].Area}");
    }

    [Fact]
    public static void AHiddenLayerIsNotReadAndAShownOneIs()
    {
        const string Content = "BT /F 12 Tf 72 700 Td /OC /Off BDC (Draft) Tj EMC /OC /On BDC (Shown) Tj EMC 0 -20 Td /OC /Both BDC (Neither) Tj EMC ET /X Do";
        string form = Data("BT /F 12 Tf 72 600 Td (Hidden form) Tj ET", "/Type /XObject /Subtype /Form /BBox [0 0 600 800] /OC 6 0 R /Resources <</Font <</F 5 0 R>>>>");
        foreach (string settings in new[] { "/OFF [6 0 R]", "/BaseState /OFF /ON [7 0 R]" })
            Equal("Shown", Read(File(Content, resources: "/Properties <</Off 6 0 R /On 7 0 R /Both <</Type /OCMD /OCGs [6 0 R]>>>> /XObject <</X 8 0 R>>", catalog: $"/OCProperties <</OCGs [6 0 R 7 0 R] /D <<{settings}>>>>",
                others: ["<</Type /OCG /Name (Off)>>", "<</Type /OCG /Name (On)>>", form])).Text, settings);
    }

    [Fact]
    public static void AnnotationsAreReadAsTheyAreShown()
    {
        static string Stamp(string text) => Data($"BT /F 10 Tf 0 0 Td ({text}) Tj ET", "/Type /XObject /Subtype /Form /BBox [0 0 100 20] /Resources <</Font <</F 5 0 R>>>>");
        const string Annotations = "/Annots [<</Subtype /Stamp /Rect [100 500 300 540] /AP <</N 6 0 R>>>> <</Subtype /Stamp /F 2 /Rect [100 400 200 420] /AP <</N 7 0 R>>>> <</Subtype /Popup /Rect [100 300 200 320] /AP <</N 7 0 R>>>>"
            + " <</Subtype /Widget /Rect [100 200 200 220] /AS /On /AP <</N <</On 8 0 R /Off 7 0 R>>>>>>]";
        var read = Read(File("BT /F 12 Tf 72 700 Td (Page) Tj ET", page: Annotations, others: [Stamp("Approved"), Stamp("Not shown"), Stamp("Ticked")]));
        Equal("Page\nApproved\nTicked", read.Text);
        // Twice as large, as its rectangle is.
        Near(100, read.Lines[1].Area.X, "X:");
        Near(20 * (0.667 + 0.556 * 2 + 0.333 + 0.556 + 0.5 + 0.556 * 2), read.Lines[1].Area.Width, "Width:");
    }

    [Fact]
    public static void TagsGiveTheOrderWhereTheFileHasThem()
    {
        // Written from the bottom up, and the tags say the order. What has no tag comes in by its place.
        const string Content = "BT /F 12 Tf 72 600 Td /P <</MCID 0>> BDC (Second) Tj EMC ET BT /F 12 Tf 72 700 Td /P <</MCID 1>> BDC (First of all) Tj EMC ET BT /F 12 Tf 300 650 Td /P <</MCID 2>> BDC (Third one) Tj EMC ET BT /F 12 Tf 72 750 Td (Head) Tj ET";
        const string Tree = "/StructTreeRoot <</Type /StructTreeRoot /K [<</S /P /Pg 3 0 R /K 1>> <</S /Sect /Pg 3 0 R /K [0 <</Type /MCR /Pg 3 0 R /MCID 2>>]>>]>>";
        Equal("Head\nFirst of all\nSecond\nThird one", Read(File(Content, catalog: Tree)).Text);
        Equal("Head\nFirst of all\nThird one\nSecond", Read(File(Content)).Text, "without them by place:");
    }

    [Fact]
    public static void ALineInSeveralSizesIsOneLine()
    {
        // m² is one word. A figure with the number of a note is two, or 1,204 would read as 1,2041.
        Equal("12 m2 cost 1,204 1", Read(File("BT /F 12 Tf 72 700 Td (12 m) Tj 7 Ts /F 7 Tf (2) Tj 0 Ts /F 12 Tf ( cost 1,204) Tj 5 Ts /F 7 Tf (1) Tj ET")).Text);
    }

    [Fact]
    public static void TextDrawnTwiceToLookBoldIsReadOnce()
    {
        Equal("Total", Read(File("BT /F 12 Tf 72 700 Td (Total) Tj ET BT /F 12 Tf 72.3 700 Td (Total) Tj ET")).Text);
        Equal("Total\nTotal", Read(File("BT /F 12 Tf 72 700 Td (Total) Tj ET BT /F 12 Tf 72 680 Td (Total) Tj ET")).Text, "twice in two places:");
    }

    [Fact]
    public static void AnAccentThatIsDrawnOverItsLetterIsPartOfIt() =>
        Equal("Café", Read(File("BT /F 12 Tf 72 700 Td [(Caf) (e) 480 (\\264)] TJ ET")).Text);

    [Fact]
    public static void HebrewIsGivenInTheOrderInWhichItIsRead()
    {
        // As it stands on the page from left to right: 12, then the word from its last letter to its first.
        string map = Data("begincmap 1 beginbfrange <41> <5A> <05D0> endbfrange 1 beginbfrange <30> <39> <0030> endbfrange 1 beginbfchar <20> <0020> endbfchar endcmap");
        Equal("\u05D0\u05D1\u05D2 12", Shown("(12 CBA)", "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /ToUnicode 6 0 R>>", map));
    }

    [Fact]
    public static void TextOutsideThePageIsNotReadAndInvisibleTextIs()
    {
        Equal("In", Read(File("BT /F 12 Tf 72 700 Td (In) Tj 900 0 Td (Out) Tj ET")).Text);
        Equal("Behind the scan", Read(File("BT 3 Tr /F 12 Tf 72 700 Td (Behind the scan) Tj ET")).Text);
    }

    [Fact]
    public static void APictureInTheContentIsPassedOver()
    {
        Equal("After", Read(File("q 9 0 0 9 0 0 cm BI /W 4 /H 1 /BPC 8 /CS /G ID (EI\u00ff EI Q BT /F 12 Tf 72 700 Td (After) Tj ET")).Text);
        // Its data can have the two letters between spaces too. What stands behind them is no content then.
        Equal("Before\nAfter", Read(File("BT /F 12 Tf 72 700 Td (Before) Tj ET BI /W 30 /H 1 /BPC 8 /CS /G ID ab EI \u00ff\u0001 (picture) Tj \u00fe EI BT 72 600 Td (After) Tj ET")).Text);
    }

    [Fact]
    public static void TheSameTextTwiceInARowStaysTwice() =>
        Equal("Paid 1,204.50 1,204.50", Read(File("BT /F 12 Tf 72 700 Td (Paid) Tj 100 0 Td (1,204.50) Tj 100 0 Td (1,204.50) Tj ET")).Text);

    [Fact]
    public static void AFieldWithoutATagStandsInTheLineOfItsLabel()
    {
        const string Tree = "/StructTreeRoot <</Type /StructTreeRoot /K [<</S /P /Pg 3 0 R /K 0>> <</S /P /Pg 3 0 R /K 1>>]>>";
        string field = Data("BT /F 12 Tf 2 5 Td (Ada) Tj ET", "/Type /XObject /Subtype /Form /BBox [0 0 100 20] /Resources <</Font <</F 5 0 R>>>>");
        byte[] With(string flags) => File("BT /F 12 Tf 72 700 Td /P <</MCID 0>> BDC (Your name:) Tj EMC 0 -20 Td /P <</MCID 1>> BDC (Date:) Tj EMC ET",
            page: $"/Annots [<</Type /Annot /Subtype /Widget /Rect [140 695 240 715] /AP <</N 6 0 R>> {flags}>>]", catalog: Tree, others: field);
        Equal(2, Read(With("")).Lines.Count);
        Equal("Your name: Ada\nDate:", Read(With("")).Text);
        Equal("Your name:\nDate:", Read(With("/F 32")).Text, "one that no screen shows:");
        Equal("Your name:\nDate:", Read(With("/F 2")).Text, "a hidden one:");
    }

    [Fact]
    public static void TheNumbersOfAFormThatHasItsOwnAreNotThoseOfThePage()
    {
        // The form has a letter with the number 0 too. For one tag it is said that its number is that of a form.
        const string Tree = "/StructTreeRoot <</Type /StructTreeRoot /K [<</S /P /Pg 3 0 R /K <</Type /MCR /Stm 6 0 R /MCID 1>>>> <</S /P /Pg 3 0 R /K 0>> <</S /P /Pg 3 0 R /K 1>>]>>";
        string form = Data("BT /F 12 Tf 72 600 Td /P <</MCID 0>> BDC (Form) Tj EMC ET", "/Type /XObject /Subtype /Form /BBox [0 0 600 800] /StructParents 1 /Resources <</Font <</F 5 0 R>>>>");
        Equal("Zero\nOne\nForm", Read(File("BT /F 12 Tf 72 700 Td /P <</MCID 0>> BDC (Zero) Tj EMC 0 -20 Td /P <</MCID 1>> BDC (One) Tj EMC ET /X Do", resources: "/XObject <</X 6 0 R>>", catalog: Tree, others: form)).Text);
    }

    [Fact]
    public static void AHiddenLayerEndsWhereItEndsHoweverMuchIsInIt()
    {
        string deep = string.Concat(Enumerable.Repeat("/P BMC ", 10_050)), ends = string.Concat(Enumerable.Repeat("EMC ", 10_050));
        Equal("shown", Read(File($"BT /F 12 Tf 72 700 Td /OC /L BDC {deep}{ends}(hidden) Tj {deep.Replace("BMC", "<<>> BDC")}{ends}(hidden) Tj EMC (shown) Tj ET", resources: "/Properties <</L 6 0 R>>",
            catalog: "/OCProperties <</OCGs [6 0 R] /D <</OFF [6 0 R]>>>>", others: "<</Type /OCG /Name (L)>>")).Text);
    }

    [Fact]
    public static void ColumnsWhosePartsTakeTurnsInTheFileAreStillReadWhole()
    {
        // Left, right, left again: the second part of the left column goes on beside the right one, and is not a text beneath both.
        static string Lines(int x, int from, int count, string name) => string.Concat(Enumerable.Range(from, count).Select(i => $"1 0 0 1 {x} {700 - 14 * i} Tm ({name} line {i} of a text that runs on) Tj "));
        var read = Read(File("BT /F 10 Tf " + Lines(50, 0, 4, "Left") + Lines(320, 0, 8, "Right") + Lines(50, 4, 4, "Left") + "ET"));
        Equal(string.Join(' ', Enumerable.Repeat("Left", 8).Concat(Enumerable.Repeat("Right", 8))), string.Join(' ', read.Lines.Select(line => line.Words[0].Text)));
    }

    [Fact]
    public static void EveryKindOfWhiteSpaceEndsAWord()
    {
        const string Font = "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /ToUnicode 6 0 R>>";
        foreach (string space in new[] { "000B", "000C", "0085", "2028", "205F", "3000" })
        {
            var read = Read(File("BT /F 12 Tf 72 700 Td (aBc) Tj ET", Font, others: Data($"begincmap 1 beginbfchar <42> <{space}> endbfchar endcmap")));
            Equal("a c", read.Text, space);
            foreach (var word in read.Lines[0].Words) Equal(1, read.Find(word.Text).Count, space);
        }
    }

    [Fact]
    public static void ASoftHyphenThatThePageShowsIsAHyphen()
    {
        // In this encoding the code 0xAD is one. Alone, at the end of a word within a line, and at the end of a line.
        var read = Read(File("BT /F 12 Tf 72 700 Td (\u00ad pre\u00ad and post\u00ad) Tj 0 -14 Td (war co\u00adop) Tj ET", Helvetica.Replace("/Encoding /WinAnsiEncoding", "/ToUnicode 6 0 R"), others: Data("begincmap 1 beginbfchar <AD> <00AD> endbfchar endcmap")));
        Equal("- pre- and postwar coop", read.Text);
        Equal("- pre- and post-", read.Lines[0].Text);
        foreach (string wanted in new[] { "-", "pre-", "pre- and", "post-", "postwar", "coop" }) True(read.Find(wanted).Count >= 1, wanted);
        foreach (var word in read.Lines[0].Words) True(word.Text.Length > 0 && read.Find(word.Text).Count >= 1, word.Text);
    }

    [Fact]
    public static void OnlySpacesAreNoText()
    {
        var read = Read(File("/P <</MCID 0>> BDC BT /F 12 Tf 72 700 Td (   ) Tj ET EMC", catalog: "/StructTreeRoot <</Type /StructTreeRoot /K [<</S /P /Pg 3 0 R /K 0>>]>>"));
        Equal(("", 0), (read.Text, read.Lines.Count));
    }

    [Fact]
    public static void ContentInPiecesIsReadAsOne()
    {
        // Cut in the middle of an array and of a dictionary, as some programs do, and a large piece among them.
        string[] parts = [Data("BT /F 12 Tf 72 700 Td [(One)"), Data(" -300 (two)] TJ /Span <<"), Data("/ActualText (three)>> BDC ( x) Tj EMC"), Data(" 0 -20 Td (four) Tj [(fi) " + new string(' ', 1_100_000)), Data(" -1000 (ve)] TJ ET")];
        var file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents [5 0 R 6 0 R 7 0 R 8 0 R 9 0 R] /Resources <</Font <</F 4 0 R>>>>>>", Helvetica, .. parts]);
        Equal("One twothree\nfourfi ve", Read(file).Text);
        // Without white space between the pieces: they are divided between two words.
        file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents [5 0 R 6 0 R] /Resources <</Font <</F 4 0 R>>>>>>", Helvetica, Data("BT /F 12 Tf 72 700 Td (One) Tj"), Data("T* 0 -20 Td (two) Tj ET")]);
        Equal("One\ntwo", Read(file).Text);
    }

    [Fact]
    public static void WhatIsDamagedIsToldAndTheRestIsRead()
    {
        // The map of the font is no compressed data.
        var file = File("BT /F 12 Tf 72 700 Td (Hello) Tj ET", "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /ToUnicode 6 0 R>>", others: Data("this is not packed", "/Filter /FlateDecode"));
        var pdf = PdfDocument.Open(file);
        Equal("Hello", pdf.Pages[0].ReadText().Text);
        var warning = pdf.Warnings.Single();
        Equal(PdfWarningKind.StreamNotDecoded, warning.Kind);
        Equal(6, warning.ObjectNumber);
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, new PdfOpenOptions { Strict = true }).Pages[0].ReadText());

        // Packed in a way that is not known: nothing of the page can be read, and that is said.
        file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 4 0 R>>", Data("BT (Hello) Tj ET", "/Filter /Unknown"));
        pdf = PdfDocument.Open(file);
        Equal("", pdf.Pages[0].ReadText().Text);
        True(pdf.Warnings.Any(one => one.Kind == PdfWarningKind.StreamNotDecoded && one.Message.Contains("content of page 1")), string.Join('\n', pdf.Warnings));
        // Nonsense in the content is passed over.
        Equal("Hello", Read(File("] >> } 1 2 xx /A << /B BT /F 12 Tf 72 700 Td (Hello) Tj ET EMC Q Q")).Text);
    }

    /// <summary>The file that the fuzzer damages to test reading has all of this in it.</summary>
    [Fact]
    public static void TheFileThatIsDamagedInManyWaysIsReadWhole()
    {
        var pdf = PdfDocument.Open(DamagedPdfs.ToRead(), new PdfOpenOptions { Strict = true });
        Equal("A𝔸ab\nWords (one)\nSeven and Ä\nnext line\nlast\nck\n日本A\nIn a form\nIn a form", pdf.Pages[0].ReadText().Text);
        Equal(0, pdf.Warnings.Count);
    }

    [Fact]
    public static void TheSecondFileThatIsDamagedInManyWaysHasAllThatIsHard()
    {
        var pdf = PdfDocument.Open(DamagedPdfs.ToReadMore());
        string text = pdf.Pages[0].ReadText().Text;
        foreach (string part in new[] { "\u05D0\u05B8\u05D1", "(\u05D0\u05D1\u05D2\u05D3)", "abc", "AB\uFFFD", "state", "Drawn", "가나", "中", "ABC", "A αЖ\uFFFD" }) Assert.Contains(part, text);
        True(!text.Contains("Stamp"), text);
        Equal(0, pdf.Warnings.Count);
    }

    private static string Composite(string encoding, string cid = "", string more = "") => $"<</Type /Font /Subtype /Type0 /BaseFont /Some /Encoding {encoding} {more} /DescendantFonts [<</Type /Font /Subtype /CIDFontType2 /BaseFont /Some /CIDSystemInfo <</Registry (Adobe) /Ordering (Identity) /Supplement 0>> {cid}>>]>>";

    /// <summary>A TrueType font with nothing but its table of characters: Unicode ones with their glyphs, and codes of its own (3, 0) with theirs.</summary>
    internal static string TrueType((int Character, int Glyph)[]? unicode, (int Code, int Glyph)[]? own, int[]? names = null, params string[] called)
    {
        static byte[] Two(params int[] all) => [.. all.SelectMany(one => new[] { (byte)(one >> 8), (byte)one })];
        static byte[] Format4((int From, int Glyph)[] all)
        {
            var sorted = all.OrderBy(one => one.From).Append((From: 0xFFFF, Glyph: 0)).ToArray();
            int n = sorted.Length;
            return [.. Two(4, 16 + 8 * n, 0, 2 * n, 0, 0, 0), .. Two([.. sorted.Select(one => one.From)]), .. Two(0), .. Two([.. sorted.Select(one => one.From)]), .. Two([.. sorted.Select(one => one.Glyph - one.From & 0xFFFF)]), .. Two(new int[n])];
        }
        byte[] first = unicode is null ? [] : Format4(unicode), second = own is null ? [] : Format4(own);
        int tables = (unicode is null ? 0 : 1) + (own is null ? 0 : 1), at = 4 + 8 * tables;
        byte[] cmap = [.. Two(0, tables), .. unicode is null ? [] : Two(3, 1, 0, at), .. own is null ? [] : Two(3, 0, 0, at + first.Length), .. first, .. second];
        byte[] post = names is null ? [] : names.Length == 0 ? [.. Two(1, 0), .. new byte[28]] : [.. Two(2, 0), .. new byte[28], .. Two(names.Length + 1, 0), .. Two(names), .. called.SelectMany(one => new[] { (byte)one.Length }.Concat(Encoding.Latin1.GetBytes(one)))];
        byte[] file = [0, 1, 0, 0, .. Two(2, 0, 0, 0), .. "cmap"u8, 0, 0, 0, 0, .. Two(0, 44, 0, cmap.Length), .. names is null ? "none"u8 : "post"u8, 0, 0, 0, 0, .. Two(0, 44 + cmap.Length, 0, post.Length), .. cmap, .. post];
        return RawPdf.Stream("", file);
    }

    /// <summary>The number of a glyph in a file can be any, and those of a font have two bytes.</summary>
    [Theory]
    [InlineData("1 begincidrange <0000> <FFFF> 2000000000 endcidrange")]
    [InlineData("1 begincidrange <0000> <FFFF> 1073741823 endcidrange")]
    [InlineData("1 begincidrange <0000> <FFFF> 2147483647 endcidrange")]
    [InlineData("1 begincidrange <0000> <FFFF> -9 endcidrange")]
    [InlineData("1 begincidchar <0041> 2000000000 endcidchar")]
    [InlineData("")]
    public static void ANumberOfAGlyphThatNoFontHasIsPassedOver(string cids)
    {
        foreach (string codes in new[] { "<0000> <FFFF>", "<00000000> <FFFFFFFF>" })
        {
            string cmap = Data($"begincmap 1 begincodespacerange {codes} endcodespacerange {cids.Replace("<0000> <FFFF>", codes)} endcmap");
            foreach (string map in new[] { "/CIDToGIDMap 8 0 R", "" })
                Read(File("BT /F 12 Tf 72 700 Td <0041FFFF> Tj <FFFFFFFF80000000> Tj ET", Composite("6 0 R", $"/FontDescriptor <</Type /FontDescriptor /FontName /Some /Flags 4 /FontFile2 7 0 R>> /W [0 [500] 65000 70000 300] {map}"),
                    others: [cmap, TrueType([('A', 5)], []), Data("\0\u0005\0\u0005")]));
        }
    }

    [Fact]
    public static void FontsThatNameTheSameMapShareItAndLetItGo()
    {
        // 100 fonts with one map of 2 MB of zeros, which is small in the file.
        string zeros = RawPdf.Stream("/Filter /FlateDecode", NuxPdf.Objects.PdfStream.Create(new byte[2 << 20]).RawData.ToArray());
        string Font(int map) => Composite("/Identity-H", $"/CIDToGIDMap {map} 0 R /FontDescriptor <</Type /FontDescriptor /FontName /Some /Flags 4 /FontFile2 6 0 R>>");
        byte[] Many(bool same) => RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 4 0 R /Resources <</Font <<{string.Concat(Enumerable.Range(0, 40).Select(i => $"/F{i} {Font(same ? 7 : 7 + i)} "))}>>>>>>",
            Data("BT 9 9 Td " + string.Concat(Enumerable.Range(0, 40).Select(i => $"/F{i} 9 Tf <0041> Tj ")) + "ET"), Helvetica, TrueType([('A', 5)], []), .. Enumerable.Repeat(zeros, 40)]);
        foreach (bool same in new[] { true, false })
        {
            var pdf = PdfDocument.Open(Many(same));
            pdf.Pages[0].ReadText();
            True(pdf.ReadFonts.Held is var held && (same ? held < 3 << 20 : held > 80 << 20), $"{held:N0} bytes for one map: {same}");
            // More than may be held: it is let go before the next page.
            pdf.Pages[0].ReadText();
            if (same) continue;
            pdf.ReadFonts.LetGo();
            Equal(0L, pdf.ReadFonts.Held);
        }
    }

    [Theory]
    [InlineData("Wingdings", "", "", "\uFFFD\uFFFD")]
    [InlineData("ABCDEF+Wingdings-Regular", "/Encoding /WinAnsiEncoding", "", "\uFFFD\uFFFD")]
    [InlineData("ABCDEF+Webdings", "", "<A7> <F0A7> <FC> <F0FC>", "\uFFFD\uFFFD")]
    [InlineData("Wingdings", "", "<A7> <25AA> <FC> <2713>", "\u25AA\u2713")]
    [InlineData("ABCDEF+OfAFirm", "", "", "\uFFFD\uFFFD")]
    [InlineData("ABCDEF+OfAFirm", "", "<A7> <F0A7> <FC> <F0FC>", "\uFFFD\uFFFD")]
    [InlineData("ABCDEF+OfAFirm", "/Encoding /WinAnsiEncoding", "<A7> <F0A7> <FC> <F0FC>", "\uFFFD\uFFFD")]
    [InlineData("ABCDEF+OfAFirm", "/Encoding /WinAnsiEncoding", "", "§ü")]
    [InlineData("ABCDEF+OfAFirm", "/Encoding <</Differences [167 /check /arrowright 252 /checkmark]>>", "", "\uFFFD✓")]
    [InlineData("Symbol", "", "<A7> <F0A7> <FC> <F0FC>", "♣\uFFFD")]
    public static void ASignThatTheFileDoesNotExplainIsUnknown(string name, string encoding, string map, string expected)
    {
        foreach (string kind in new[] { "TrueType", "Type1" })
        {
            string font = $"<</Type /Font /Subtype /{kind} /BaseFont /{name} {encoding} {(map.Length > 0 ? "/ToUnicode 6 0 R" : "")} /FirstChar 32 /LastChar 32 /Widths [300] /FontDescriptor <</Type /FontDescriptor /FontName /{name} /Flags 4 /MissingWidth 600>>>>";
            string read = Shown("(\\247\\374)", font, Data($"begincmap 2 beginbfchar {map} endbfchar endcmap"));
            if (name == "Symbol") Equal(expected[0], read[0]); else Equal(expected, read);
        }
        // One that is no font for signs is read as before.
        Equal("§ü", Shown("(\\247\\374)", "<</Type /Font /Subtype /TrueType /BaseFont /Other /FontDescriptor <</Type /FontDescriptor /FontName /Other /Flags 32>>>>"));
        // Not even the code of a space is one where the font does not say so.
        Equal("\uFFFD\uFFFD\uFFFD", Shown("(a b)", "<</Type /Font /Subtype /TrueType /BaseFont /Wingdings>>"));
    }

    [Fact]
    public static void AFontForSignsThatExplainsItsCodesIsRead() =>
        Equal("Ab\uFFFD", Shown("(\\001\\002\\003)", "<</Type /Font /Subtype /TrueType /BaseFont /ABCDEF+Some /FontDescriptor <</Type /FontDescriptor /FontName /Some /Flags 4 /MissingWidth 600 /FontFile2 6 0 R>>>>",
            TrueType([('A', 5), ('b', 6)], [(0xF001, 5), (0xF002, 6), (0xF003, 7)])));

    /// <summary>A symbolic font without an encoding is read where its program says which characters it has.</summary>
    [Fact]
    public static void AFontProgramThatNamesItsCharactersIsRead()
    {
        static string Signs(string codes, string kind, string program, string file, int flags = 4) => Shown(codes, $"<</Type /Font /Subtype /{kind} /BaseFont /ABCDEF+Some /FontDescriptor <</Type /FontDescriptor /FontName /Some /Flags {flags} /MissingWidth 600 /{program} 6 0 R>>>>", file);
        // A table of Unicode alone: the codes are characters, and only those that it has.
        string unicode = TrueType([('A', 5), ('b', 6), (' ', 3), (0x3B1, 9)], null);
        Equal("A b\uFFFD", Signs("(A bC)", "TrueType", "FontFile2", unicode));
        // With a table of its codes beside it, that one says which codes it has.
        Equal("A\uFFFD", Signs("(\\001A)", "TrueType", "FontFile2", TrueType([('A', 5)], [(0xF001, 5)])));
        // A table of its codes, and names: one of its own, one of Macintosh fonts, one of the list of Adobe, and one that says nothing.
        Equal("ЖÄα\uFFFD\uFFFD", Signs("(\\001\\002\\003\\004\\005)", "TrueType", "FontFile2", TrueType(null, [(0xF001, 1), (0xF002, 2), (0xF003, 3), (0xF004, 4)], [258, 98, 259, 260], "uni0416", "alpha", "scroll")));
        // The glyphs of Macintosh fonts in their order, which need no names.
        Equal("A", Signs("(\\001)", "TrueType", "FontFile2", TrueType(null, [(0xF001, 36)], [])));
        // The same in a font with PostScript outlines, by itself and in an OpenType font.
        foreach (bool wrapped in new[] { false, true })
        {
            Equal("A αЖ\uFFFD\uFFFD", Signs("(\\001\\002\\003\\004\\005Z)", "Type1", "FontFile3", Cff(true, wrapped)));
            // The same names and codes in ranges, with one code more. Glyphs that have numbers in place of names say nothing.
            Equal("A αЖ\uFFFDB", Signs("(\\001\\002\\003\\004\\005\\011)", "Type1", "FontFile3", Cff(true, wrapped, ranges: true)));
            Equal("\uFFFD\uFFFD", Signs("(\\001\\002)", "Type1", "FontFile3", Cff(true, wrapped, numbered: true)));
            // Codes of its own count in a font for letters too.
            Equal("A αЖ\uFFFD\uFFFD", Signs("(\\001\\002\\003\\004\\005Z)", "Type1", "FontFile3", Cff(true, wrapped), 32));
            Equal("AZ", Signs("(AZ)", "Type1", "FontFile3", Cff(false, wrapped)));
        }
        // Cut off anywhere, or with any byte changed, it says less and stops nothing.
        foreach (string whole in new[] { Cff(true, false), Cff(true, true), unicode, TrueType(null, [(0xF001, 1)], [258, 300], "uni0416") })
        {
            int data = whole.IndexOf("stream\n", StringComparison.Ordinal) + 7, end = whole.LastIndexOf("\nendstream", StringComparison.Ordinal);
            string kind = whole.Contains("cmap") ? "FontFile2" : "FontFile3";
            for (int i = data; i < end; i++)
            {
                Signs("(\\001A)", kind == "FontFile2" ? "TrueType" : "Type1", kind, Data(whole[data..i]));
                foreach (char other in "\0\u0001\u007F\u00FF") Signs("(\\001A)", kind == "FontFile2" ? "TrueType" : "Type1", kind, Data(whole[data..i] + other + whole[(i + 1)..end]));
            }
        }
    }

    [Fact]
    public static void TheOrdersOfTheStandardFontsAreKnown()
    {
        // Adobe technical note 5176, appendix A.
        foreach (var (id, text) in new[] { (1, " "), (34, "A"), (95, "~"), (96, "¡"), (109, "\uFB01"), (149, "ß"), (150, "¹"), (170, "©"), (171, "Á"), (199, "Ž"), (200, "á"), (228, "ž") }) Equal(text, NuxPdf.Reading.NamesInFonts.Standard(id), id.ToString());
        Equal(null, NuxPdf.Reading.NamesInFonts.Standard(0));
        Equal(null, NuxPdf.Reading.NamesInFonts.Standard(229));
        // OpenType, "post".
        foreach (var (glyph, text) in new[] { (3, " "), (36, "A"), (97, "~"), (98, "Ä"), (189, "¤"), (225, "ˇ"), (226, "Ł"), (239, "−"), (257, "đ") }) Equal(text, NuxPdf.Reading.NamesInFonts.Macintosh(glyph), glyph.ToString());
        Equal(null, NuxPdf.Reading.NamesInFonts.Macintosh(258));
    }

    /// <summary>A font with PostScript outlines and the glyphs A, space, alpha, uni0416 and one with a name that says nothing, at the codes 1 to 5, or with the standard encoding.</summary>
    internal static string Cff(bool ownEncoding, bool wrapped, bool ranges = false, bool numbered = false)
    {
        static byte[] List(params byte[][] items)
        {
            var all = new List<byte> { 0, (byte)items.Length, 1, 1 };
            int at = 1;
            foreach (var item in items) all.Add((byte)(at += item.Length));
            return [.. all, .. items.SelectMany(one => one)];
        }
        static byte[] Latin(string text) => Encoding.Latin1.GetBytes(text);
        static byte[] Place(int value, byte what) => [29, 0, 0, (byte)(value >> 8), (byte)value, what];
        byte[] head = [1, 0, 4, 1, .. List(Latin("Some"))], strings = [.. List(Latin("alpha"), Latin("uni0416"), Latin("scroll")), 0, 0];
        // The matrix of a font of 1,000 units, with its real numbers, and a private dictionary that is empty.
        byte[] first = [.. numbered ? new byte[] { 139, 139, 139, 12, 30 } : [], 30, 0xA0, 0x01, 0xFF, 139, 139, 30, 0xA0, 0x01, 0xFF, 139, 139, 12, 7, 139, 139, 18];
        int charset = head.Length + 5 + first.Length + 18 + strings.Length;
        // Each glyph is a square.
        byte[] names = [0, 0, 34, 0, 1, 1, 135, 1, 136, 1, 137], codes = [0, 5, 1, 2, 3, 4, 5], glyphs = List([.. Enumerable.Repeat(new byte[] { 239, 239, 21, 248, 36, 6, 248, 36, 7, 252, 36, 6, 14 }, 6)]);
        if (ranges)
        {
            names = [1, 0, 34, 0, 0, 1, 0, 1, 135, 2];
            codes = [0x81, 1, 1, 4, 1, 9, 0, 35];   // and B at the code 9
        }
        byte[] top = [.. first, .. Place(charset, 15), .. Place(ownEncoding ? charset + names.Length : 0, 16), .. Place(charset + names.Length + codes.Length, 17)];
        byte[] cff = [.. head, .. List(top), .. strings, .. names, .. codes, .. glyphs];
        if (wrapped) cff = [.. "OTTO"u8, 0, 1, 0, 0, 0, 0, 0, 0, .. "CFF "u8, 0, 0, 0, 0, 0, 0, 0, 28, 0, 0, 0, (byte)cff.Length, .. cff];
        return RawPdf.Stream("", cff);
    }

    /// <summary>Numbers in the dictionary of a font can be any.</summary>
    [Fact]
    public static void NumbersOfAFontThatNoFontHasAreNoError()
    {
        foreach (string number in new[] { "-2147483600", "-2147483648", "2147483647", "2147483600", "-99999999999", "99999999999", "1e30", "-1" })
        {
            Equal("AB", Shown("(AB)", $"<</Type /Font /Subtype /Type1 /BaseFont /Some /FirstChar {number} /LastChar {number} /Widths [500 500]>>").Replace(" ", ""));
            Equal("AB", Shown("(AB)", $"<</Type /Font /Subtype /Type1 /BaseFont /Some /Encoding <</Differences [{number} /A /B]>> /FontDescriptor <</Type /FontDescriptor /Flags {number} /MissingWidth 500>>>>").Replace(" ", ""));
            Shown("<00410042>", Composite("/Identity-H", $"/DW {number} /W [{number} [500 500] {number} {number} 500 0 {number} 600]"));
            Read(File($"/P <</MCID {number}>> BDC BT /F 12 Tf {number} Tr {number} Tc 72 700 Td (AB) Tj ET EMC", page: $"/Annots [<</Subtype /Stamp /F {number} /Rect [0 {number} 9 9] /AP <</N 6 0 R>>>>]", others: Data("BT /F 9 Tf (x) Tj ET", $"/Type /XObject /Subtype /Form /BBox [0 0 {number} 9]")));
        }
        // A range of characters beyond the last one of Unicode.
        Equal("\uFFFD", Shown("<FFFFFFFF>", Composite("6 0 R", more: "/ToUnicode 7 0 R"), Data("begincmap 1 begincodespacerange <00000000> <FFFFFFFF> endcodespacerange endcmap"), Data("begincmap 1 beginbfrange <00000000> <FFFFFFFF> <D835DC41> endbfrange endcmap")));
    }

    [Theory]
    [InlineData("/Gone 12 Tf 72 700 Td (Hello) Tj", "the font /Gone", true)]
    [InlineData("/N 12 Tf 72 700 Td [(He) 5 (llo)] TJ", "the font /N", true)]
    [InlineData("72 700 Td (Hello) Tj", "no font", false)]
    [InlineData("12 Tf 72 700 Td (Hello) '", "no font", true)]
    public static void TextInAFontThatIsMissingIsTold(string shown, string expected, bool hasPlace)
    {
        var file = File($"BT {shown} ET BT /F 12 Tf 72 600 Td (there) Tj ET", resources: "").ToArray();
        file = System.Text.Encoding.Latin1.GetBytes(System.Text.Encoding.Latin1.GetString(file));
        if (shown.StartsWith("/N", StringComparison.Ordinal)) file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 4 0 R /Resources <</Font <</F 5 0 R /N (none)>>>>>>", Data($"BT {shown} ET BT /F 12 Tf 72 600 Td (there) Tj ET"), Helvetica);
        var pdf = PdfDocument.Open(file);
        Equal(hasPlace ? "\uFFFD\uFFFD\uFFFD\uFFFD\uFFFD\nthere" : "there", pdf.Pages[0].ReadText().Text);
        var warning = pdf.Warnings.Single();
        Equal(PdfWarningKind.ObjectUnreadable, warning.Kind);
        True(warning.Message.Contains(expected) && warning.Message.StartsWith("Page 1 ", StringComparison.Ordinal), warning.Message);
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, new PdfOpenOptions { Strict = true }).Pages[0].ReadText());
    }

    [Fact]
    public static void WhatNobodySeesNeedsNoFontAndOneOfTheStateIsUsed()
    {
        var pdf = PdfDocument.Open(File("BT /Gone 12 Tf () Tj ET /OC /L BDC BT /Gone 12 Tf (x) Tj ET EMC BT /F 12 Tf 72 700 Td (seen) Tj ET", resources: "/Properties <</L 6 0 R>>", catalog: "/OCProperties <</OCGs [6 0 R] /D <</OFF [6 0 R]>>>>", others: "<</Type /OCG /Name (Off)>>"));
        Equal("seen", pdf.Pages[0].ReadText().Text);
        Equal(0, pdf.Warnings.Count);
        // A font can come with the other things of the state.
        Equal("Hello", Read(File("BT /S gs 72 700 Td (Hello) Tj ET", resources: "/ExtGState <</S <</Font [5 0 R 12]>>>>")).Text);
    }

    [Fact]
    public static void AMapWithCodesOfTwoBytesServesAFontOfOne()
    {
        static string Font(string map) => Shown("(ABCD)", "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /ToUnicode 6 0 R>>", Data("begincmap " + map + " endcmap"));
        Equal("abcD", Font("1 beginbfrange <0041> <0043> <0061> endbfrange"));
        Equal("xyBD", Font("1 beginbfrange <0041> <0043> [<0078>] endbfrange 1 beginbfchar <0042> <0079> endbfchar 1 beginbfchar <43> <0042> endbfchar"));
        // A range that counts beyond the last character.
        Equal("\uFFFDBCD", Font("1 beginbfchar <41> <FFFF> endbfchar 1 beginbfrange <0042> <0044> <0042> endbfrange"));
    }

    /// <summary>A mark that is drawn above the line is no line of its own where the file says what it stands for together with its letter (NUXPDF-279).</summary>
    [Fact]
    public static void AMarkGoesWithItsLetterWhereTheFileTellsTheText()
    {
        string Shown(string actual, string drawn) => Read(File($"BT /F 12 Tf 72 700 Td (a) Tj /Span <</ActualText <FEFF{actual}>>> BDC {drawn} EMC (z) Tj ET")).Text;
        Equal("ax\u0301z", Shown("00780301", "(x) Tj 3 Ts [300 (')] TJ 0 Ts"), "one letter, and the glyph of the mark says nothing of it:");
        Equal("ax\u0301yz", Shown("007803010079", "(xy) Tj"), "a mark that has no glyph of its own is shared out:");
        // As before: nothing here says which glyphs are marks.
        Equal("aricz", Shown("007200690063", "(k-) Tj"));
        Equal("\u00E1z", Shown("0301", "(') Tj"));
        Equal("az", Shown("", "(x) Tj"));
    }

    [Fact]
    public static void AnActualTextWithoutLettersStandsWhereItIsDrawn()
    {
        const string Lines = "BT /F 12 Tf 72 700 Td (before) Tj 0 -200 Td (after) Tj ET ";
        var read = Read(File("/Span <</ActualText (A logo)>> BDC 72 600 100 20 re f EMC " + Lines));
        Equal("before\nA logo\nafter", read.Text);
        Near(180, read.Find("A logo").Single().Areas.Single().Y, "Y:");
        // A line, and a picture in the content.
        Equal("before\nLine\nafter", Read(File("/Span <</ActualText (Line)>> BDC 72 600 m 90 612 l S EMC " + Lines)).Text);
        Equal("before\nPicture\nafter", Read(File("/Span <</ActualText (Picture)>> BDC q 90 0 0 20 72 600 cm BI /W 1 /H 1 /BPC 8 /CS /G ID a EI Q EMC " + Lines)).Text);
        // Nothing is drawn, or what is drawn has letters that lie beside the page, or it is hidden.
        Equal("before\nafter", Read(File("/Span <</ActualText (No)>> BDC EMC /Span <</ActualText (No)>> BDC BT /F 9 Tf 9000 0 Td (x) Tj ET 72 600 9 9 re f EMC " + Lines)).Text);
        Equal("before\nafter", Read(File("/OC /L BDC /Span <</ActualText (No)>> BDC 72 600 9 9 re f EMC EMC " + Lines, resources: "/Properties <</L 6 0 R>>", catalog: "/OCProperties <</OCGs [6 0 R] /D <</OFF [6 0 R]>>>>", others: "<</Type /OCG /Name (Off)>>")).Text);
    }

    [Fact]
    public static void AnAnnotationOfAHiddenLayerIsNotRead()
    {
        string stamp = Data("BT /F 10 Tf (Stamp) Tj ET", "/Type /XObject /Subtype /Form /BBox [0 0 100 20] /Resources <</Font <</F 5 0 R>>>>");
        foreach (string off in new[] { "/OFF [7 0 R]", "" })
            Equal(off.Length > 0 ? "Page" : "Page\nStamp", Read(File("BT /F 12 Tf 72 700 Td (Page) Tj ET", page: "/Annots [<</Subtype /Stamp /OC 7 0 R /Rect [100 500 300 540] /AP <</N 6 0 R>>>>]", catalog: $"/OCProperties <</OCGs [7 0 R] /D <<{off}>>>>", others: [stamp, "<</Type /OCG /Name (Off)>>"])).Text);
    }

    [Theory]
    [InlineData("KSC-Johab-H", "<88619061>", "가나")]        // the first syllables of Korean, as this encoding puts them together
    [InlineData("GBK2K-H", "<D6D08130B63041>", "中\u05D0?")]
    public static void EncodingsWithCodesOfTheirOwnAreRead(string encoding, string shown, string expected)
    {
        string font = $"<</Type /Font /Subtype /Type0 /BaseFont /Some /Encoding /{encoding} /DescendantFonts [<</Type /Font /Subtype /CIDFontType0 /BaseFont /Some /CIDSystemInfo <</Registry (Adobe) /Ordering ({(encoding[0] == 'K' ? "Korea1" : "GB1")}) /Supplement 2>>>>]>>";
        var its = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(encoding[0] == 'K' ? 1361 : 54936)!;
        Equal(expected.Replace("\u05D0?", its.GetString([0x81, 0x30, 0xB6, 0x30]) + "A"), Shown(shown, font));
    }

    /// <summary>Chinese has no spaces, so a word can go on in the next line. A space within a line is one.</summary>
    [Fact]
    public static void ALineEndBesideChineseIsASpaceOrNone()
    {
        string map = Data("begincmap 1 beginbfrange <41> <5A> <4E00> endbfrange 1 beginbfrange <61> <7A> <0061> endbfrange 1 beginbfrange <30> <39> <0E01> endbfrange 1 beginbfrange <23> <25> <AC00> endbfrange endcmap");
        PdfPageText Two(string one, string two) => Read(File($"BT /F 12 Tf 72 700 Td ({one}) Tj 0 -14 Td ({two}) Tj ET", "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /ToUnicode 6 0 R>>", others: map));
        const string A = "\u4E00", B = "\u4E01", C = "\u4E02";
        var read = Two("ab ABC", "BA xy");
        Equal(1, read.Find(C + B).Count);
        Equal(1, read.Find(C + " " + B).Count);
        Equal(2, read.Find(A + B + C + B).Single().Areas.Count);
        Equal(A + B + C + B, read.Find(A + B + C + B).Single().Text);
        // The spaces within the lines are spaces.
        Equal(1, read.Find("ab " + A).Count);
        Equal(0, read.Find("ab" + A).Count);
        Equal(1, read.Find(C + B + A + " xy").Count);
        Equal(0, read.Find(B + " " + C).Count);
        // A Latin word beside it, and two of them, where a line end is a space.
        Equal(1, Two("AB", "xy").Find(B + "xy").Count);
        Equal(1, Two("AB", "xy").Find(B + " xy").Count);
        Equal(0, Two("ab", "xy").Find("abxy").Count);
        // Thai has none either, and Korean has.
        Equal(1, Two("012", "345").Find("\u0E03\u0E04").Count);
        Equal(0, Two("##$", "%#").Find("\uAC01\uAC02").Count);
        Equal(1, Two("##$", "%#").Find("\uAC01 \uAC02").Count);
        // The same again after one that was no match.
        Equal(1, Two("A AA", "xy").Find(A + A).Count);
    }

    /// <summary>The first row of a table that stands beneath two columns of text is one line.</summary>
    [Fact]
    public static void ATableBeneathColumnsKeepsItsFirstRow()
    {
        static string Lines(int x) => string.Concat(Enumerable.Range(0, 8).Select(i => $"1 0 0 1 {x} {700 - 14 * i} Tm (Line {i} of a text with words enough) Tj "));
        static string Row(int y, string one, string two) => $"1 0 0 1 72 {y} Tm ({one}) Tj 1 0 0 1 320 {y} Tm ({two}) Tj ";
        // The right column first, as some programs write it, or the left one.
        foreach (string columns in new[] { Lines(320) + Lines(72), Lines(72) + Lines(320) })
        {
            var lines = Read(File("BT /F 12 Tf " + columns + Row(580, "Item", "Price") + "1 0 0 1 72 560 Tm (The rent of the flat, which goes over the full width of the page and beyond) Tj ET")).Lines.Select(line => line.Text).ToList();
            Equal("Line 7 of a text with words enough", lines[7]);
            Equal("Item Price", lines[^2]);
        }
    }
}

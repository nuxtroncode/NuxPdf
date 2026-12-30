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
}

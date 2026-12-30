using System.Globalization;
using System.Text;
using NuxPdf;
using NuxPdf.Reading;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-260. Files that name a collection of glyphs or a glyph and say nothing more: the tables made from Adobe's data.</summary>
public static class ReadingTablesTests
{
    private static string Font(string ordering, string encoding = "Identity-H", string more = "") =>
        $"<</Type /Font /Subtype /Type0 /BaseFont /X /Encoding /{encoding} /DescendantFonts [<</Type /Font /Subtype /CIDFontType0 /BaseFont /X /CIDSystemInfo <</Registry (Adobe) /Ordering ({ordering}) /Supplement 2>> {more}>>]>>";

    // The numbers are those of Adobe's descriptions of the collections: a letter of the West, the first signs of each script.
    [Theory]
    [InlineData("Japan1", "<0022 034B 0465>", "Aあ亜")]
    [InlineData("GB1", "<0022 03AC>", "A啊")]
    [InlineData("CNS1", "<0022 0253>", "A一")]
    [InlineData("Korea1", "<0022 043E>", "A가")]
    public static void GlyphNumbersOfACollectionAreReadWithoutAMap(string ordering, string shown, string expected) =>
        Equal(expected, ReadTextOfOtherFilesTests.Shown(shown, Font(ordering)));

    [Fact]
    public static void AMapOfTheFileGoesFirstAndANumberThatIsNotInTheCollectionIsTold()
    {
        string map = ReadTextOfOtherFilesTests.Data("begincmap 1 beginbfchar <034B> <0058> endbfchar endcmap");
        Equal("X亜", ReadTextOfOtherFilesTests.Shown("<034B 0465>", Font("Japan1").Replace("/DescendantFonts", "/ToUnicode 6 0 R /DescendantFonts"), map));
        Equal("��", ReadTextOfOtherFilesTests.Shown("<0000 FFF0>", Font("Japan1")));
        Equal("�", ReadTextOfOtherFilesTests.Shown("<0465>", Font("Identity")), "of no collection:");
        Equal("�", ReadTextOfOtherFilesTests.Shown("<0465>", Font("Japan1").Replace("(Adobe)", "(Other)")), "of another maker:");
    }

    [Theory]
    // The letters of half the width are 231 and on, the others 1 and on; the widths of the file are given for both.
    [InlineData("Japan1", "90ms-RKSJ-H", "<4120889F>", "亜", true)]
    [InlineData("Japan1", "90msp-RKSJ-H", "<4120889F>", "亜", false)]
    [InlineData("Japan1", "UniJIS-UTF16-H", "<004100204E9C>", "亜", false)]
    [InlineData("Japan1", "UniJIS-UCS2-HW-H", "<004100204E9C>", "亜", true)]
    [InlineData("GB1", "GBK-EUC-H", "<4120D6D0>", "中", true)]
    [InlineData("GB1", "GBKp-EUC-H", "<4120D6D0>", "中", false)]
    [InlineData("CNS1", "ETen-B5-H", "<4120A4A4>", "中", true)]
    [InlineData("CNS1", "ETenms-B5-H", "<4120A4A4>", "中", false)]
    [InlineData("Korea1", "KSC-EUC-H", "<4120B0A1>", "가", true)]
    [InlineData("Korea1", "KSCms-UHC-H", "<4120B0A1>", "가", false)]
    public static void TheWidthsOfTheFileAreFoundByTheGlyphNumber(string ordering, string encoding, string shown, string sign, bool half)
    {
        string narrow = ordering switch { "Japan1" => "231 389", "GB1" => "814 907 500 7716 7716", "CNS1" => "13648 13742", _ => "8094 8190" };
        // The place of the second one tells how wide the first one is.
        var page = PdfDocument.Open(ReadTextOfOtherFilesTests.File($"BT /F 10 Tf 0 700 Td {shown} Tj {shown} Tj ET", Font(ordering, encoding, $"/DW 1000 /W [1 [300] 34 [600] {narrow} 500]"))).Pages[0].ReadText();
        Equal($"A {sign}A {sign}", page.Text);
        Near(half ? 20 : 19, page.Find("A")[1].Areas[0].X, "where the second one begins:");
    }

    [Fact]
    public static void ACharacterOfTwoUnitsIsOne()
    {
        var page = PdfDocument.Open(ReadTextOfOtherFilesTests.File("BT /F 10 Tf 0 700 Td <4E9CD842DFB74E9C> Tj 0 -20 Td <4E9CD842> Tj ET", Font("Japan1", "UniJIS-UTF16-H", "/DW 1000"))).Pages[0].ReadText();
        Equal("亜𠮷亜\n亜\uFFFD", page.Text);
        Near(30, page.Lines[0].Area.Width, "as wide as three:");
    }

    [Fact]
    public static void NamesOfTheListOfAdobeAreRead() => Equal("ЖΆ⅓",
        ReadTextOfOtherFilesTests.Shown("(ABC)", "<</Type /Font /Subtype /Type1 /BaseFont /X /Encoding <</Differences [65 /afii10024 /Alphatonos /onethird]>>>>"));

    [Fact]
    public static void TheSignsOfTheStandardFontsHaveTheirWidths()
    {
        var read = PdfDocument.Open(ReadTextOfOtherFilesTests.File("BT /F 10 Tf 0 700 Td (a) Tj ET", "<</Type /Font /Subtype /Type1 /BaseFont /Symbol>>")).Pages[0].ReadText();
        Near(6.31, read.Lines[0].Area.Width, "alpha:");
        read = PdfDocument.Open(ReadTextOfOtherFilesTests.File("BT /F 10 Tf 0 700 Td (4) Tj ET", "<</Type /Font /Subtype /Type1 /BaseFont /ZapfDingbats>>")).Pages[0].ReadText();
        Near(8.46, read.Lines[0].Area.Width, "the check mark:");
    }

    [Fact]
    public static void EveryTableIsWhole()
    {
        foreach (var (ordering, count, several) in new[] { ("CNS1", 18951, "\uD840\uDC4E"), ("GB1", 30283, "\uD83C\uDD14"), ("Japan1", 23054, "\uD842\uDFB7"), ("Korea1", 18074, null), ("KR", 22869, null) })
        {
            var table = GlyphCollection.Of(ordering)!;
            var texts = Enumerable.Range(0, 65536).Select(table.TextOf).Where(text => text is not null).ToList();
            Equal(count, texts.Count, ordering);
            True(texts.All(text => text!.Length is > 0 and < 12 && !text.Contains('\uFFFD')), ordering + " has a text that says nothing");
            Equal(null, table.TextOf(-1));
            Equal(null, table.TextOf(65536));
            Equal("A", table.TextOf(table.NumberOf("A")));
            Equal(-1, table.NumberOf("not there"));
        }
        Equal(null, GlyphCollection.Of("Other"));
        Equal(null, GlyphCollection.Of(null));
        Equal("Ж", ReadingTables.TextOf("afii10024"));
        Equal((250, 0, 0), (ReadingTables.WidthOf("Symbol", 32), ReadingTables.WidthOf("Symbol", 31), ReadingTables.WidthOf("ZapfDingbats", 256)));
    }

    /// <summary>The names in the source are the short list of <see cref="GlyphNames"/>, for which no table is loaded. They say what Adobe's list says.</summary>
    [Fact]
    public static void TheShortListAgreesWithTheLongOne()
    {
        // Letters that are drawn as one are given as those that somebody types, and a sign as the letter that looks the same: Delta is the Greek one here, and an increment there.
        Equal("Delta", string.Join(' ', GlyphNames.Short.Where(one => ReadingTables.TextOf(one.Key) is { } text && text.Normalize(NormalizationForm.FormKC) != one.Value.Normalize(NormalizationForm.FormKC)).Select(one => one.Key)));
    }
}

using System.Text;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// <see cref="PageContent"/>, the reader that the tests of the reference documents measure with, checked against
/// a page that was written out by hand. NuxPdf made none of it, and every position asserted here was worked out
/// from the PDF operators on paper, so a mistake in the reader is not hidden by the same mistake in the library.
/// </summary>
public static class PageContentTests
{
    // A page of 612 by 792 points. Its first part is in the page's own coordinates, with y going up from the
    // bottom edge. Its second part turns the page over first, as NuxPdf does, so that y goes down from the top.
    private const string Content =
        "% a red line, 2 points wide, 72 points beneath the top edge\n" +
        "1 0 0 RG 2 w 72 720 m 300 720 l S\n" +
        "% a rectangle with a blue outline: from 100 to 200 across, and from 600 to 650 above the bottom edge\n" +
        "0 0 1 RG 0.5 w [3 2] 0 d 100 600 100 50 re S [] 0 d\n" +
        "% a rectangle filled with grey\n" +
        "0.5 g 300 600 50 20 re f\n" +
        "% text in a simple font: five characters, each 0.6 of the size wide\n" +
        "BT /F1 12 Tf 72 700 Td (Hel\\154o) Tj ET\n" +
        "% text in a font with two-byte codes: A is 0.5 wide, B 0.6 and C 0.7, and C is moved 0.5 to the right\n" +
        "0 0.5 0 rg BT /F2 10 Tf 1 0 0 1 72 650 Tm [<00010002> -500 <0003>] TJ ET\n" +
        "q 1 0 0 -1 0 792 cm\n" +
        "  q 10 10 100 50 re W n\n" +
        "    BT /F2 20 Tf 1 0 0 -1 20 40 Tm <0001> Tj ET\n" +
        "  Q\n" +
        "  /Artifact <</Type /Pagination /Subtype /Footer>> BDC\n" +
        "    BT /F1 9 Tf 1 0 0 -1 72 760 Tm (Page 1) Tj ET\n" +
        "    0 G 0.75 w 72 765 m 72 780 l S\n" +
        "  EMC\n" +
        "  /TH <</MCID 0>> BDC BT /F1 9 Tf 1 0 0 -1 300 400 Tm (Name) Tj 12 0 Td (Role) Tj ET EMC\n" +
        "  /Artifact BMC 1 1 0 rg 300 410 40 10 re f EMC\n" +
        "  /Figure <</MCID 1>> BDC q 72 0 0 -36 400 108 cm /Im1 Do Q EMC\n" +
        "Q\n";

    private static byte[] File(string content) => RawPdf.Build("/Root 1 0 R",
        "<</Type /Catalog /Pages 2 0 R>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R " +
            "/Resources <</Font <</F1 5 0 R /F2 7 0 R>> /XObject <</Im1 11 0 R>>>>>>",
        RawPdf.Stream("", Encoding.Latin1.GetBytes(content)),
        // A simple font: the characters from space to ~ are each 600 wide.
        "<</Type /Font /Subtype /TrueType /BaseFont /Plain /FirstChar 32 /LastChar 126 /Widths [" +
            string.Join(" ", Enumerable.Repeat("600", 95)) + "] /FontDescriptor 6 0 R /Encoding /WinAnsiEncoding>>",
        "<</Type /FontDescriptor /FontName /Plain /Flags 32 /Ascent 800 /Descent -200 /CapHeight 700 /ItalicAngle 0 /StemV 80 /FontBBox [0 -200 600 800]>>",
        "<</Type /Font /Subtype /Type0 /BaseFont /ABCDEF+Wide /Encoding /Identity-H /DescendantFonts [8 0 R] /ToUnicode 10 0 R>>",
        "<</Type /Font /Subtype /CIDFontType2 /BaseFont /ABCDEF+Wide /CIDSystemInfo <</Registry (Adobe) /Ordering (Identity) /Supplement 0>> " +
            "/FontDescriptor 9 0 R /DW 1000 /W [1 [500 600] 3 3 700]>>",
        "<</Type /FontDescriptor /FontName /ABCDEF+Wide /Flags 4 /Ascent 900 /Descent -250 /CapHeight 700 /ItalicAngle 0 /StemV 80 /FontBBox [0 -250 1000 900]>>",
        RawPdf.Stream("", Encoding.Latin1.GetBytes(
            "/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /Adobe-Identity-UCS def /CMapType 2 def\n" +
            "1 begincodespacerange <0000> <FFFF> endcodespacerange\n" +
            "1 beginbfchar <0001> <0041> endbfchar\n" +
            "1 beginbfrange <0002> <0003> <0042> endbfrange\n" +
            "endcmap CMapName currentdict /CMap defineresource pop end end")),
        RawPdf.Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8", new byte[] { 0x80 }));

    private static PageContent Page(string content = Content) => PageContent.Of(PdfDocument.Open(File(content)).Pages[0]);

    [Fact]
    public static void ThePaperIsMeasuredFromItsTopLeftCorner()
    {
        var page = Page();

        Equal(612.0, page.Width);
        Equal(792.0, page.Height);
        // 720 points above the bottom edge of a page of 792 is 72 points beneath its top edge.
        var red = Assert.Single(page.Lines, line => line.Color == new PdfColor(1, 0, 0));
        Equal((72.0, 72.0, 300.0, 72.0), (red.X1, red.Y1, red.X2, red.Y2));
        Equal(2.0, red.Width);
        True(red.IsHorizontal && !red.IsVertical && !red.Dashed, "The red line is level and solid.");
        Equal(228.0, red.Length);
        Equal(null, red.Artifact);
    }

    [Fact]
    public static void AStrokedRectangleIsItsFourSides()
    {
        var sides = Page().Lines.Where(line => line.Color == new PdfColor(0, 0, 1)).ToList();

        // From 100 to 200 across; 650 and 600 above the bottom edge are 142 and 192 beneath the top edge.
        Equal(4, sides.Count);
        True(sides.All(side => side.Width == 0.5 && side.Dashed), "Each side has the width and the dashes of the pen.");
        Assert.Equal(new[] { 142.0, 192.0 }, sides.Where(side => side.IsHorizontal).Select(side => side.Y1).Order().ToArray());
        Assert.Equal(new[] { 100.0, 200.0 }, sides.Where(side => side.IsVertical).Select(side => side.X1).Order().ToArray());
        True(sides.Where(side => side.IsHorizontal).All(side => side.X1 == 100 && side.X2 == 200), "The level sides run from left to right.");
        True(sides.Where(side => side.IsVertical).All(side => side.Y1 == 142 && side.Y2 == 192), "The upright sides run from the top down.");
    }

    [Fact]
    public static void AFilledRectangleHasItsAreaAndItsColour()
    {
        var page = Page();

        var grey = Assert.Single(page.Fills, fill => fill.Color == PdfColor.FromGray(0.5));
        Equal(new PdfRect(300, 172, 50, 20), grey.Area);
        Equal(null, grey.Artifact);
        // The yellow one is drawn in the part that is turned over, as decoration.
        var yellow = Assert.Single(page.Fills, fill => fill.Color == new PdfColor(1, 1, 0));
        Equal(new PdfRect(300, 410, 40, 10), yellow.Area);
        Equal("", yellow.Artifact);
    }

    [Fact]
    public static void TextInASimpleFontHasItsPlaceItsWidthAndItsFont()
    {
        var hello = Assert.Single(Page().Texts, text => text.Value == "Hello");

        // \154 in the string is the letter l, written as an octal number.
        Equal((72.0, 92.0), (hello.X, hello.Y));
        Near(5 * 0.6 * 12, hello.Width, "Five characters of 0.6 of 12 points each:");
        Equal(12.0, hello.Size);
        Near(9.6, hello.Ascent);
        Near(2.4, hello.Descent);
        Equal("Plain", hello.Font);
        // Nothing set a colour after the grey rectangle, so the letters are filled with its grey.
        Equal(PdfColor.FromGray(0.5), hello.Color);
        Equal(("", (string?)null, (PdfRect?)null), (hello.Tag, hello.Artifact, hello.Clip));
        // A line of 20 points has 8 more than the 12 of the font: 4 above the letters, 4 beneath.
        Near(92 - 9.6 - 4, hello.TopOfLine(20));
        Near(92 - 9.6, hello.Box.Y, "The box starts at the ascent:");
        Near(12, hello.Box.Height, "The box is as high as the ascent and the descent together:");
        Equal((72.0, hello.Width), (hello.Box.X, hello.Box.Width));
    }

    [Fact]
    public static void TextInAFontWithTwoByteCodesIsReadThroughItsToUnicodeMap()
    {
        var abc = Assert.Single(Page().Texts, text => text.Value == "ABC");

        Equal((72.0, 142.0), (abc.X, abc.Y));
        // 0.5 + 0.6 + 0.7 of 10 points, and the 0.5 that the number in the array moves C to the right.
        Near(5 + 6 + 7 + 5, abc.Width);
        Equal("Wide", abc.Font);
        Equal(new PdfColor(0, 0.5, 0), abc.Color);
        Near(9.0, abc.Ascent);
        Near(2.5, abc.Descent);
    }

    [Fact]
    public static void TextOnAPageTurnedOverIsMeasuredTheSameWay()
    {
        var a = Assert.Single(Page().Texts, text => text.Value == "A");

        // "1 0 0 -1 0 792 cm" makes y go down from the top, and "1 0 0 -1 20 40 Tm" stands the letter up again.
        Equal((20.0, 40.0), (a.X, a.Y));
        Equal(20.0, a.Size);
        Near(10, a.Width);
        // What is painted of it is what falls inside the clipping rectangle.
        Equal(new PdfRect(10, 10, 100, 50), a.Clip);
        // The clipping ends with its Q: the text after it is not cut off.
        True(Page().Texts.Where(text => text.Value != "A").All(text => text.Clip is null), "Only the text between q and Q is clipped.");
    }

    [Fact]
    public static void MarkedContentSaysWhatIsContentAndWhatIsDecoration()
    {
        var page = Page();

        var footer = Assert.Single(page.Texts, text => text.Value == "Page 1");
        Equal(("Artifact", "Footer"), (footer.Tag, footer.Artifact));
        Equal((72.0, 760.0), (footer.X, footer.Y));
        var mark = Assert.Single(page.Lines, line => line.IsVertical && line.Color == PdfColor.Black);
        Equal("Footer", mark.Artifact);
        Equal((765.0, 780.0), (mark.Y1, mark.Y2));

        var name = Assert.Single(page.Texts, text => text.Value == "Name");
        Equal(("TH", (string?)null), (name.Tag, name.Artifact));
        // Td moves from the start of the line, not from the end of the text before it.
        var role = Assert.Single(page.Texts, text => text.Value == "Role");
        Equal((312.0, 400.0), (role.X, role.Y));
        // Nothing drawn before the footer is decoration.
        Equal(null, Assert.Single(page.Texts, text => text.Value == "Hello").Artifact);
    }

    [Fact]
    public static void WhatIsSeenOfATaggedRunIsWithoutTheSpaceItEndsWith()
    {
        // Each character is 6 points wide at a size of 10. The number before the last space moves it, as kerning does.
        var texts = Page("/P <</MCID 0>> BDC BT /F1 10 Tf 72 700 Td [(one) 100 ( )] TJ 0 -12 Td (two  ) Tj 0 -12 Td (three) Tj 0 -12 Td ( ) Tj ET EMC " +
            "/Artifact BMC BT /F1 10 Tf 72 600 Td (five ) Tj ET EMC BT /F1 10 Tf 72 500 Td (six ) Tj ET").Texts;

        // One is left out, and none in decoration, without a tag, or where it is all there is.
        Equal("one |two  |three| |five |six ", string.Join("|", texts.Select(text => text.Value)));
        Equal("one|two  |three| |five |six ", string.Join("|", texts.Select(text => text.Shown)));
        Near(72 + 18, texts[0].ShownRight, "where the letters end");
        Near(72 + 23, texts[0].Right, "where the space ends");
        Near(72 + 30, texts[1].ShownRight, "where two spaces end");
    }

    [Fact]
    public static void AnImageHasTheRectangleItIsDrawnIn()
    {
        var picture = Assert.Single(Page().Pictures);

        // "72 0 0 -36 400 108 cm" on the page turned over: 72 wide from 400, and 36 high upward from 108.
        Equal(new PdfRect(400, 72, 72, 36), picture.Area);
        Equal(("Figure", (string?)null), (picture.Tag, picture.Artifact));
    }

    [Fact]
    public static void TheTextOfThePageIsInTheOrderItIsDrawn()
    {
        Equal("Hello ABC A Page 1 Name Role", Page().AllText);
    }

    [Fact]
    public static void WhatTheReaderDoesNotKnowItRefuses()
    {
        // A wrong position is worse than no position, so nothing is skipped over.
        Assert.Throws<NotSupportedException>(() => Page("0 0 m 10 10 20 20 30 0 c S\n"));
        Assert.Throws<NotSupportedException>(() => Page("0 0 m 10 0 l 10 10 l h W n\n"));
        // A filled shape is read, by the ends of its lines and curves.
        Equal(new PdfRect(0, 782, 10, 10), Page("0 0 m 10 0 l 10 10 l f\n").Shapes.Single().Area);
        Equal(1, Page("0 0 m 10 10 20 20 30 0 c h f\n").Shapes.Count);
        Assert.Throws<NotSupportedException>(() => Page("BT /F1 12 Tf 0.9 0.1 -0.1 0.9 72 700 Tm (tilted) Tj ET\n"));
        Assert.Throws<InvalidDataException>(() => Page("q 1 0 0 1 0 0 cm\n"));
        Assert.Throws<InvalidDataException>(() => Page("/P <</MCID 0>> BDC\n"));
        Assert.Throws<InvalidDataException>(() => Page("(no font yet) Tj\n"));
    }
}

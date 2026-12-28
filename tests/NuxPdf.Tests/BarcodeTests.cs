using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Barcodes;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Code 128, EAN-13 and UPC-A: their bars, what is refused, and how they stand on a page (NUXPDF-188).
/// <see cref="BarcodeReadBackTests"/> has them read by other programs.
/// </summary>
public static class BarcodeTests
{
    private const string Ean = "4006381333931", Upc = "036000291452", Order = "DN-2027-00410";
    private const double Dot = 72 / 203.0;

    // ---- the bars ------------------------------------------------------------------------------

    /// <summary>The bars as a row of dark and light modules, without the light space at the sides.</summary>
    private static string Row(Bars bars)
    {
        var row = Enumerable.Repeat('0', bars.Width).ToArray();
        foreach (var bar in bars.All) Array.Fill(row, '1', bar.At, bar.Width);
        return string.Concat(row).Trim('0');
    }

    [Fact]
    public static void TheBarsAreTheOnesThatWereReadBack()
    {
        // As BarcodeReadBackTests had them read, for machines without a reader.
        Equal("11010010000" + "10010110000" + "10010000110" + "1100011101011", Row(new BarcodeBlock("a").Bars));
        Equal("101" + "0001101" + "0100111" + "0101111" + "0111101" + "0001001" + "0110011" + "01010" + "1000010" + "1000010" + "1000010" + "1110100" + "1000010" + "1100110" + "101",
            Row(new BarcodeBlock(Ean, BarcodeType.Ean13).Bars));
        // A UPC-A has the bars of the EAN-13 with a 0 before it.
        Equal(Row(new BarcodeBlock("0" + Upc, BarcodeType.Ean13).Bars), Row(new BarcodeBlock(Upc, BarcodeType.UpcA).Bars));
        // The bars at the ends and in the middle reach down between the digits, and those of the first and the last digit of a UPC-A.
        Equal("11,13,57,59,103,105", Reaching(Ean, BarcodeType.Ean13));
        Equal("9,11,15,18,55,57,94,97,101,103", Reaching(Upc, BarcodeType.UpcA));
        static string Reaching(string value, BarcodeType type) => string.Join(",", new BarcodeBlock(value, type).Bars.All.Where(bar => bar.Long).Select(bar => bar.At));
        Equal((113, 113), (new BarcodeBlock(Ean, BarcodeType.Ean13).Bars.Width, new BarcodeBlock(Upc, BarcodeType.UpcA).Bars.Width));
    }

    /// <summary>The modules of the symbols 0 to 105 of a Code 128 as the standard draws them, 1 for dark, in hexadecimal. The code has their widths.</summary>
    private static readonly int[] Symbols = """
        6CC 66C 666 498 48C 44C 4C8 4C4 464 648 644 624 59C 4DC 4CE 5CC 4EC 4E6 672 65C 64E 6E4 674 76E 74C 72C 726 764 734 732 6D8 6C6 636 518 458 446
        588 468 462 688 628 622 5B8 58E 46E 5D8 5C6 476 776 68E 62E 6E8 6E2 6EE 758 746 716 768 762 71A 77A 642 78A 530 50C 4B0 486 42C 426 590 584 4D0
        4C2 434 432 612 650 7BA 614 47A 53C 4BC 49E 5E4 4F4 4F2 7A4 794 792 6DE 6F6 7B6 578 51E 45E 5E8 5E2 7A8 7A2 5DE 5EE 75E 7AE 684 690 69C
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(symbol => Convert.ToInt32(symbol, 16)).ToArray();

    /// <summary>
    /// Every symbol of a Code 128, read by a few lines that know the standard and share nothing with the code that writes: where no other
    /// program is there to read it, a wrong bar is noticed all the same.
    /// </summary>
    [Fact]
    public static void EverySymbolOfACode128CanBeRead()
    {
        Equal(106, Symbols.Distinct().Count(), "symbols;");
        var seen = new HashSet<int>();
        string Read(string row)
        {
            True(row.EndsWith("1100011101011", StringComparison.Ordinal) && row.Length % 11 == 2, "the end");
            var symbols = row[..^13].Chunk(11).Select(bits => Array.IndexOf(Symbols, Convert.ToInt32(new string(bits), 2))).ToList();
            True(!symbols.Contains(-1), "a symbol that there is not");
            Equal(symbols[^1], symbols.Select((symbol, i) => symbol * Math.Max(1, i)).SkipLast(1).Sum() % 103, "the check symbol;");
            seen.UnionWith(symbols);
            var text = new System.Text.StringBuilder();
            char set = "ABC"[symbols[0] - 103];
            for (int i = 1; i < symbols.Count - 1; i++)
            {
                int symbol = symbols[i];
                char now = set;
                if (set != 'C' && symbol == 98) { now = set == 'A' ? 'B' : 'A'; symbol = symbols[++i]; }   // for one character
                else if (symbol == (set == 'C' ? 100 : set == 'A' ? 100 : -1)) { set = 'B'; continue; }
                else if (symbol == (set == 'A' ? -1 : 101)) { set = 'A'; continue; }
                else if (set != 'C' && symbol == 99) { set = 'C'; continue; }
                if (now == 'C') text.Append(symbol.ToString("00", System.Globalization.CultureInfo.InvariantCulture));
                else text.Append((char)(now == 'A' && symbol >= 64 ? symbol - 64 : symbol + 32));
            }
            return text.ToString();
        }
        var random = new Random(15417);
        string[] kinds = ["0123456789", "ABCXYZ -/", "abcxyz{}~\u007f", "\0\t\n\u001f"];
        var values = Enumerable.Range(0, 100).Select(pair => $"{pair:00}").Concat(Enumerable.Range(0, 128).Select(c => ((char)c).ToString())).Append("AB\tcd\tef").ToList();
        for (int i = 0; i < 1000; i++)
            values.Add(string.Concat(Enumerable.Range(0, random.Next(1, 5)).Select(_ => kinds[random.Next(4)]).SelectMany(kind => Enumerable.Range(0, random.Next(1, 6)).Select(_ => kind[random.Next(kind.Length)]))));
        foreach (string value in values) Equal(value, Read(Row(new BarcodeBlock(value).Bars)), "read back;");
        Equal(106, seen.Count, "symbols that were in a code;");
        True(Bars.SymbolsOf("ab\tcd").Contains(98), "a set is changed for one character");
    }

    /// <summary>Every digit in each half, and every first digit, from the modules of the standard and not their widths.</summary>
    [Fact]
    public static void EveryDigitOfAProductHasItsBars()
    {
        string[] left = ["0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011"];
        // Which digits of the left half have an even number of dark modules: a bit for each of the six.
        int[] even = [0, 0b001011, 0b001101, 0b001110, 0b010011, 0b011001, 0b011100, 0b010101, 0b010110, 0b011010];
        var random = new Random(15420);
        for (int i = 0; i < 100; i++)
        {
            int[] digits = [i % 10, .. Enumerable.Range(0, 11).Select(_ => random.Next(10))];
            digits = [.. digits, (10 - digits.Select((digit, at) => at % 2 == 0 ? digit : digit * 3).Sum() % 10) % 10];
            string Right(int digit) => string.Concat(left[digit].Select(module => module == '0' ? '1' : '0'));
            string expected = "101" + string.Concat(Enumerable.Range(0, 6).Select(at => (even[digits[0]] >> (5 - at) & 1) == 0 ? left[digits[at + 1]] : string.Concat(Right(digits[at + 1]).Reverse())))
                + "01010" + string.Concat(digits[7..].Select(Right)) + "101";
            string value = string.Concat(digits);
            Equal(expected, Row(new BarcodeBlock(value, BarcodeType.Ean13).Bars), value);
            if (digits[0] == 0) Equal(expected, Row(new BarcodeBlock(value[1..], BarcodeType.UpcA).Bars), value[1..]);
        }
    }

    /// <summary>Whatever changes of the set are possible, the code has as few symbols as the best of them.</summary>
    [Fact]
    public static void ACode128HasAsFewSymbolsAsThereCanBe()
    {
        static bool Has(int set, char c) => set == 0 ? c < 96 : c >= 32;
        // The symbols from here to the end, by trying every way.
        static int Fewest(string text, int at, int set)
        {
            if (at == text.Length) return 0;
            int fewest = int.MaxValue;
            for (int to = 0; to < 3; to++)
            {
                int change = to == set ? 0 : 1;
                if (to == 2) { if (at + 1 < text.Length && char.IsAsciiDigit(text[at]) && char.IsAsciiDigit(text[at + 1])) fewest = Math.Min(fewest, change + 1 + Fewest(text, at + 2, to)); }
                else if (Has(to, text[at])) fewest = Math.Min(fewest, change + 1 + Fewest(text, at + 1, to));
            }
            if (set != 2 && Has(1 - set, text[at])) fewest = Math.Min(fewest, 2 + Fewest(text, at + 1, set));
            return fewest;
        }
        var random = new Random(5);
        for (int i = 0; i < 300; i++)
        {
            string text = string.Concat(Enumerable.Range(0, random.Next(1, 9)).Select(_ => "0123456789\t\nAb"[random.Next(14)]));
            Equal(1 + Enumerable.Range(0, 3).Min(set => Fewest(text, 0, set)), Bars.SymbolsOf(text).Count, $"symbols of {Regex.Escape(text)};");
        }
        Equal(1 + 7, Bars.SymbolsOf("12345678901234").Count, "two digits in a symbol;");
    }

    // ---- what is refused -----------------------------------------------------------------------

    [Theory]
    [InlineData("", BarcodeType.Code128, "The value of a barcode is empty.")]
    [InlineData("", BarcodeType.Ean13, "The value of a barcode is empty.")]
    [InlineData("Müller-1", BarcodeType.Code128, "\"Müller-1\" cannot be a Code 128 barcode: 'ü' (character 2) is not an ASCII character. A QR code holds any text.")]
    [InlineData("a\u0085", BarcodeType.Code128, "\"a \" cannot be a Code 128 barcode: U+0085 (character 2) is not an ASCII character. A QR code holds any text.")]
    [InlineData("a\U0001F600", BarcodeType.Code128, "\"a\U0001F600\" cannot be a Code 128 barcode: '\U0001F600' (character 2) is not an ASCII character. A QR code holds any text.")]
    [InlineData("400638133393", BarcodeType.Ean13, "\"400638133393\" cannot be an EAN-13 barcode: it takes 13 digits, the check digit at the end among them, and this has 12. If the check digit at the end is missing, it is 1.")]
    [InlineData(Upc, BarcodeType.Ean13, "\"036000291452\" cannot be an EAN-13 barcode: it takes 13 digits, the check digit at the end among them, and this has 12. If the check digit at the end is missing, it is 2. If it is a whole UPC-A number, use BarcodeType.UpcA.")]
    [InlineData("123456789012", BarcodeType.Ean13, "\"123456789012\" cannot be an EAN-13 barcode: it takes 13 digits, the check digit at the end among them, and this has 12. If the check digit at the end is missing, it is 8. If it is a whole UPC-A number, use BarcodeType.UpcA.")]
    [InlineData("4006381333932", BarcodeType.Ean13, "\"4006381333932\" is not a valid EAN-13 number: by its other digits the last one, the check digit, is 1. One of the digits is wrong.")]
    [InlineData("4006381-33393", BarcodeType.Ean13, "\"4006381-33393\" cannot be an EAN-13 barcode: it takes 13 digits and nothing else, no spaces or hyphens either.")]
    [InlineData("٤٠٠٦٣٨١٣٣٣٩٣١", BarcodeType.Ean13, "\"٤٠٠٦٣٨١٣٣٣٩٣١\" cannot be an EAN-13 barcode: it takes 13 digits and nothing else, no spaces or hyphens either.")]
    [InlineData("03600029145", BarcodeType.UpcA, "\"03600029145\" cannot be a UPC-A barcode: it takes 12 digits, the check digit at the end among them, and this has 11. If the check digit at the end is missing, it is 2.")]
    [InlineData(Ean, BarcodeType.UpcA, "\"4006381333931\" cannot be a UPC-A barcode: it takes 12 digits, the check digit at the end among them, and this has 13. For 13 digits use BarcodeType.Ean13.")]
    [InlineData("036000291453", BarcodeType.UpcA, "\"036000291453\" is not a valid UPC-A number: by its other digits the last one, the check digit, is 2. One of the digits is wrong.")]
    [InlineData("123", BarcodeType.UpcA, "\"123\" cannot be a UPC-A barcode: it takes 12 digits, the check digit at the end among them, and this has 3.")]
    public static void WhatABarcodeCannotHoldIsRefusedAndNothingIsAddedOrDrawn(string value, BarcodeType type, string message)
    {
        var section = new Document().AddSection();
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        string before = g.ContentSoFar;
        foreach (var give in new Action[] { () => section.AddBarcode(value, type), () => g.DrawBarcode(value, type, 10, 10, 200, 50), () => _ = new BarcodeBlock(value, type) })
        {
            var refused = Assert.Throws<ArgumentException>(give);
            Equal(("value", message + " (Parameter 'value')"), (refused.ParamName, refused.Message));
        }
        Equal(0, section.Blocks.Count, "blocks;");
        Equal(before, g.ContentSoFar, "the page;");
        Equal(0, pdf.Warnings.Count, "warnings;");
    }

    [Fact]
    public static void NothingAndTooMuchAreRefused()
    {
        foreach (var give in new Action[] { () => new Document().AddSection().AddBarcode(null!), () => new PdfDocument().AddPage().Graphics.DrawBarcode(null!, BarcodeType.Ean13, 0, 0, 9, 9), () => _ = new BarcodeBlock(null!) })
            Equal("value", Assert.Throws<ArgumentNullException>(give).ParamName);
        _ = new BarcodeBlock(new string('a', 1000));
        string huge = new('a', 50_000_000);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Equal("The value is too long for a barcode: it has 50,000,000 characters, and more than 1,000 are wider than any scanner reads. A QR code has room for more. (Parameter 'value')",
            Assert.Throws<ArgumentException>(() => new BarcodeBlock(huge)).Message);
        True(GC.GetAllocatedBytesForCurrentThread() - before < 100_000, "it is refused before it is looked at");
    }

    /// <summary>Without the assembly of the built-in fonts, as a test makes it by loading the family another way: the advice is one for a page.</summary>
    [Fact]
    public static void AMissingFontsAssemblyIsSaidWithWhatToDoOnAPage()
    {
        var missing = Assert.Throws<InvalidOperationException>(() => PdfFontFamily.BuiltInForBarcode(() => throw new InvalidOperationException("not loaded", new FileNotFoundException("NuxPdf.Fonts"))));
        Equal("The value of a barcode is drawn in the built-in font Arimo, and NuxPdf.Fonts.dll, which holds the built-in fonts, is missing or damaged. "
            + "Deploy NuxPdf.Fonts.dll with the program, next to NuxPdf.dll: it is installed with the NuxPdf package. Or draw the barcode with showText: false, "
            + "and its value in another font with PdfGraphics.DrawString. Nothing has been drawn.", missing.Message);
        True(missing.InnerException is FileNotFoundException, "the reason is kept");
        Equal(PdfFontFamily.Arimo, PdfFontFamily.BuiltInForBarcode());
    }

    // ---- on the page ---------------------------------------------------------------------------

    private static List<PdfRect> CodesOn(PdfPage page) => PageContent.Of(page).Fills.Where(fill => fill.Color == PdfColor.White).Select(fill => fill.Area).ToList();

    private static Document Sheet(double width = 400, double height = 400) => new() { Language = "en", PageSetup = new PageSetup { Size = new PageSize(width, height), Margins = new Margins(20) } };

    [Fact]
    public static void ABarcodeIsOnePathOnWhitePaperWithItsValueBeneath()
    {
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        int before = g.ContentSoFar.Length;
        g.DrawBarcode("a", BarcodeType.Code128, 50, 60, 132, 40, showText: false);   // 46 modules and 10 at each side: 2 points each
        string drawn = g.ContentSoFar[before..];
        True(drawn.StartsWith("q 1 g 50 60 132 40 re f 0 g 2 0 0 40 50 60 cm\n10 0 2 1 re\n", StringComparison.Ordinal) && drawn.EndsWith(" re\nf\nQ\n", StringComparison.Ordinal), drawn);
        g.DrawBarcode(Ean, BarcodeType.Ean13, 50, 160, 226, 100);
        g.DrawBarcode(Upc, BarcodeType.UpcA, 50, 260, 226, 100);
        var texts = PageContent.Of(RoundTrip(pdf).Pages[0]).Texts;
        Equal("4,006381,333931,0,36000,29145,2", string.Join(",", texts.Select(text => text.Value)));
        // Within the rectangle, and between the bars that reach down: the light space of the EAN is 11 modules, each half 42.
        foreach (var (text, left, right) in texts.Zip([50, 78, 170, 50, 88, 166, 258], [70, 164, 256, 66, 160, 238, 276]))
            True(text.X >= left && text.Right <= right && text.Y < (text.Y < 260 ? 260 : 360), $"{text.Value} from {text.X} to {text.Right}, on {text.Y}");
    }

    [Fact]
    public static void WithoutASizeTheBarsAreThreeDotsOfALabelPrinterAndFitWhereTheyStand()
    {
        var doc = Sheet();
        doc.Font = PdfFontFamily.Cousine;
        var section = doc.AddSection();
        section.AddBarcode(Order).SpaceAfter = 0;
        var middle = section.AddBarcode(Ean, BarcodeType.Ean13);
        middle.Alignment = TextAlignment.Center;
        var right = section.AddBarcode(Order, width: 180, height: 30, showText: false);
        (right.Alignment, right.SpaceBefore) = (TextAlignment.Right, 4);
        var table = section.AddTable();
        table.CellPadding = 5;
        table.AddColumn(160);
        table.AddRow()[0].AddBarcode(Order);
        section.AddTextFrame(200, 300, 150).AddBarcode(Order);
        var page = RoundTrip(doc.Render()).Pages[0];
        var codes = CodesOn(page);
        int modules = new BarcodeBlock(Order).Bars.Width;
        Near(modules * 3 * Dot, codes[0].Width, "the usual width;");
        Near(36 + 9 * 1.18, codes[0].Height, "half an inch and the text;");
        Near(113 * 3 * Dot, codes[1].Width, "a product, width;");
        Near((69 + 10.4 * 0.96) * 3 * Dot, codes[1].Height, "a product, height;");
        Near(200, codes[1].X + codes[1].Width / 2, "in the middle;");
        Equal((200.0, 180.0, 30.0), (Math.Round(codes[2].X, 3), Math.Round(codes[2].Width, 3), Math.Round(codes[2].Height, 3)));
        Near(150, codes[3].Width, "in a cell;");
        Near(150, codes[4].Width, "in a frame;");
        // The order number is in the middle beneath the bars, in the font of the document.
        var text = PageContent.Of(page).Texts.First(text => text.Value == Order);
        Near(codes[0].X + codes[0].Width / 2, (text.X + text.Right) / 2, "the text;");
        Near(9 * Order.Length * 0.6, text.Right - text.X, "9 points of Cousine;", 0.05);
    }

    [Fact]
    public static void TextThatIsWiderThanItsPlaceIsMadeSmallerAndTheBarsBetweenDigitsReachDown()
    {
        // Two digits have the width of one symbol, so in a wide font a long number is wider than its bars.
        var doc = Sheet();
        doc.Font = PdfFontFamily.Cousine;
        string digits = new('0', 600);
        doc.AddSection().AddBarcode(digits, width: 360);
        var text = PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Texts.Single();
        True(text.Value == digits && text.X >= 19.99 && text.Right <= 380.01 && text.Right - text.X > 359, $"from {text.X} to {text.Right}");

        var g = new PdfDocument().AddPage().Graphics;
        int before = g.ContentSoFar.Length;
        g.DrawBarcode(Ean, BarcodeType.Ean13, 50, 160, 226, 100);
        // Bars of 80.032 points, and at the ends and in the middle five modules of 2 points more.
        Equal(6, Regex.Matches(g.ContentSoFar[before..], @"\n?\d+ 0 1 1\.12\d* re").Count, "long bars;");
    }

    private static void Near(double expected, double actual, string what, double within = 0.001) => True(Math.Abs(expected - actual) <= within, $"{what} expected {expected}, was {actual}");

    /// <summary>A barcode that is too high for its page, or leaves no room for its heading, has lower bars and keeps its width.</summary>
    [Theory]
    [InlineData(null, 1, 47.5)]
    [InlineData(60.0, 2, 60)]
    [InlineData(500.0, 2, 72)]
    public static void ABarcodeMakesRoomForItsHeadingAndKeepsItsWidth(double? height, int pages, double expected)
    {
        var doc = Sheet(500, 112);
        var section = doc.AddSection();
        var heading = section.AddHeading("Order");
        (heading.LineHeight, heading.SpaceBefore, heading.SpaceAfter) = (24.5, 0, 0);
        // 15% of 400 points and the text: 70.6 points; made smaller, 47.5 are left beneath the heading.
        var block = section.AddBarcode(Order, width: height is null ? 330 : null, height: height);
        block.SpaceAfter = 0;
        var pdf = RoundTrip(doc.Render());
        Equal(pages, pdf.Pages.Count, "pages;");
        var code = CodesOn(pdf.Pages[^1]).Single();
        Near(expected, code.Height, "the height;");
        Near(block.SizeIn(460).Width, code.Width, "the width;");
        Equal(0, doc.Warnings.Count, "warnings;");
    }

    [Fact]
    public static void InACellABarcodeMakesRoomForItsHeadingAndTheSpaceBetweenThem()
    {
        var doc = Sheet(500, 112);
        var table = doc.AddSection().AddTable();
        table.CellPadding = 0;
        table.AddColumn();
        var cell = table.AddRow()[0];
        var heading = cell.AddHeading("Order");
        (heading.LineHeight, heading.SpaceBefore, heading.SpaceAfter) = (20, 0, 0);
        var code = cell.AddBarcode(Order, width: 330);
        (code.SpaceBefore, code.SpaceAfter) = (6, 0);
        var pdf = RoundTrip(doc.Render());
        Equal(1, pdf.Pages.Count, "pages;");
        Near(72 - 20 - 6, CodesOn(pdf.Pages[0]).Single().Height, "the height;");
    }

    /// <summary>On a page with less than half an inch of room too, such as a label: the bars become lower, and keep their width.</summary>
    [Theory]
    [InlineData(40, 5, null, 0, 30, "")]
    [InlineData(40, 5, 300.0, 0, 30, "")]
    [InlineData(40, 5, 28.0, 4, 26, "")]      // in a cell with a padding of 4 points
    [InlineData(30, 5, null, 0, 20, "BarcodeTooSmall: Page 1: The barcode \"DN-2027-00410\" is 20 points high, so its bars are 3.5 mm high; below 5 mm many scanners do not find them. It needs a height of 24.8 points.")]
    [InlineData(11, 5, null, 0, 1, "BarcodeTooSmall: Page 1: The barcode \"DN-2027-00410\" is 1 point high, so its bars are 0.1 mm high; below 5 mm many scanners do not find them. It needs a height of 24.8 points.")]
    [InlineData(40, 20, null, 0, 46.62, "BarcodeTooSmall: Page 1: The barcode \"DN-2027-00410\" has no room: the margins of the page, with its header, its footer and the padding of a table cell, leave no height for it. It is drawn all the same, and may run off the paper. Give the page more room: a taller page, or smaller margins, header, footer or padding.")]
    public static void OnAVeryLowPageABarcodeHasLowerBarsAndIsListedWhereTheyAreTooLow(double page, double margin, double? height, double padding, double expected, string warnings)
    {
        var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(260, page), Margins = new Margins(margin) } };
        var section = doc.AddSection();
        BlockContainer place = section;
        if (padding > 0)
        {
            var table = section.AddTable();
            table.CellPadding = padding;
            table.AddColumn();
            place = table.AddRow()[0];
        }
        var block = place.AddBarcode(Order, height: height);
        var pdf = RoundTrip(doc.Render());
        var code = CodesOn(pdf.Pages.Single()).Single();
        Near(expected, code.Height, "the height;");
        Near(block.SizeIn(260 - 2 * margin - 2 * padding).Width, code.Width, "the width;");
        Equal(warnings, string.Join("|", doc.Warnings.Select(warning => $"{warning.Kind}: {warning.Message}")));
        True(expected > 46 || code.Y + code.Height <= page - margin + 0.001, "it ends in the margin");
    }

    // ---- too small -----------------------------------------------------------------------------

    [Fact]
    public static void ABarcodeTooSmallToBeReadIsDrawnAndListedWithASizeThatIsEnough()
    {
        var doc = Sheet();
        var section = doc.AddSection();
        var table = section.AddTable();
        table.CellPadding = 0;
        table.AddColumn(82);
        var narrow = table.AddRow()[0].AddBarcode(Order);
        var product = section.AddBarcode(Ean, BarcodeType.Ean13, width: 80);
        section.AddBarcode(Order, height: 20);
        var bare = section.AddBarcode(Order, height: 10, showText: false);
        Equal(4, CodesOn(RoundTrip(doc.Render()).Pages[0]).Count, "codes drawn;");
        Equal(4, doc.Warnings.Count, "warnings;");
        True(doc.Warnings.All(warning => warning.Kind == LayoutWarningKind.BarcodeTooSmall), "all of one kind");
        Equal((narrow, product, bare), (doc.Warnings[0].Source, doc.Warnings[1].Source, doc.Warnings[3].Source));
        Equal($"Page 1: The barcode \"{Order}\" is 82 points wide, so its narrowest bar is 0.15 mm wide; below 0.25 mm many scanners cannot read it. It needs a width of 132.6 points, or less text.", doc.Warnings[0].Message);
        Equal($"Page 1: The barcode \"{Ean}\" is 80 points wide, so its narrowest bar is 0.24 mm wide; below 0.264 mm many scanners cannot read it. It needs a width of 84.6 points.", doc.Warnings[1].Message);
        Equal($"Page 1: The barcode \"{Order}\" is 20 points high, so its bars are 3.5 mm high; below 5 mm many scanners do not find them. It needs a height of 24.8 points.", doc.Warnings[2].Message);
        Equal($"Page 1: The barcode \"{Order}\" is 10 points high, so its bars are 3.5 mm high; below 5 mm many scanners do not find them. It needs a height of 14.2 points.", doc.Warnings[3].Message);
        // The sizes that are named are enough, and a hundredth less is no reason for a warning.
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        foreach (double share in new[] { 1, 0.991 })
        {
            g.DrawBarcode(Order, BarcodeType.Code128, 0, 0, 132.6 * share, 50);
            g.DrawBarcode(Ean, BarcodeType.Ean13, 0, 0, 84.6 * share, 50);
            g.DrawBarcode(Order, BarcodeType.Code128, 0, 0, 200, 24.8);
            g.DrawBarcode(Order, BarcodeType.Code128, 0, 0, 200, 14.2 * share, showText: false);
        }
        Equal(0, pdf.Warnings.Count, "warnings with these sizes;");
        // Large bars have large digits, which take half of the height at most.
        g.DrawBarcode(Ean, BarcodeType.Ean13, 0, 0, 400, 20);
        string message = pdf.Warnings.Single().Message;
        True(message.StartsWith("Page 1: The barcode", StringComparison.Ordinal) && message.EndsWith("It needs a height of 28.4 points.", StringComparison.Ordinal), message);
        g.DrawBarcode(Ean, BarcodeType.Ean13, 0, 0, 400, 28.4);
        Equal(1, pdf.Warnings.Count);
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(200, 0)]
    [InlineData(1e-9, 1e-9)]
    public static void ABarcodeWithoutASizeToSpeakOfDrawsNothingAndIsListed(double width, double height)
    {
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        string before = g.ContentSoFar;
        foreach (bool text in new[] { true, false }) g.DrawBarcode("a", BarcodeType.Code128, 10, 10, width, height, text);
        Equal(before, g.ContentSoFar);
        True(pdf.Warnings.Count > 0 && pdf.Warnings.All(warning => warning.Kind == PdfWarningKind.BarcodeTooSmall), "it is listed");
        var doc = Sheet();
        doc.AddSection().AddBarcode("a", width: width, height: height);
        doc.Render();
        _ = doc.ToRtf();
        Equal(1, doc.Warnings.Count);
    }

    // ---- tags and RTF --------------------------------------------------------------------------

    [Fact]
    public static void ABarcodeIsAFigureWithADescription()
    {
        var doc = Sheet();
        var section = doc.AddSection();
        section.AddBarcode("a\tb");
        section.AddTextFrame(20, 200, 200).AddBarcode(Upc, BarcodeType.UpcA, altText: "The number of the article");
        var figures = new List<PdfStructureElement>();
        void Find(PdfStructureElement element)
        {
            if (element.Type == "Figure") figures.Add(element);
            foreach (var child in element.Kids.OfType<PdfStructureElement>()) Find(child);
        }
        var pdf = doc.Render();
        Find(pdf.Structure.Root);
        Equal("Barcode: a b|The number of the article", string.Join("|", figures.Select(figure => figure.AltText)));
        var box = figures[0].Attributes!.GetArray("BBox")!;
        var code = CodesOn(RoundTrip(pdf).Pages[0])[0];
        Near(code.X + code.Width, box.Number(2), "right;");
        Near(400 - code.Y - code.Height, box.Number(1), "bottom;");
        Equal("a b", PageContent.Of(pdf.Pages[0]).Texts[0].Value);
    }

    [Fact]
    public static void InRtfTheBarsAreAPictureWithTheValueBeneath()
    {
        var doc = Sheet();
        var block = doc.AddSection().AddBarcode("a{b\n", width: 200, height: 50);
        string rtf = doc.ToRtf();
        var image = PdfImage.FromBytes(QrCodeTests.PictureInRtf(rtf, out var size));
        Equal((block.Bars.Width * 8, 8), (image.PixelWidth, image.PixelHeight));
        Equal("4000 788", $"{size.Groups[3].Value} {size.Groups[4].Value}", "the bars, in twentieths of a point;");   // 50 less 9 * 1.18
        True(Regex.IsMatch(rtf, @"\}\\line\{\\f\d+\\fs18\\cf\d+ a\\\{b \}\\par"), rtf[^300..]);
        block.ShowText = false;
        rtf = doc.ToRtf();
        QrCodeTests.PictureInRtf(rtf, out size);
        Equal("1000", size.Groups[4].Value, "all of the height;");
        True(!rtf.Contains("\\line", StringComparison.Ordinal), "no text");
    }

    // ---- time and threads ----------------------------------------------------------------------

    [Fact]
    public static async Task ManyBarcodesTakeLittleAndABlockCanStandInManyDocumentsAtOnce()
    {
        static byte[] Labels()
        {
            var doc = Sheet();
            var section = doc.AddSection();
            for (int i = 0; i < 1000; i++) section.AddBarcode($"DN-2027-{i:D5}");
            return doc.ToArray();
        }
        Labels();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        byte[] file = Labels();
        InTime(watch.Elapsed.TotalSeconds < 3, $"1,000 barcodes took {watch.Elapsed.TotalSeconds:0.00} seconds");
        True(file.Length < 1000 * 450, $"1,000 barcodes take {file.Length:N0} bytes");

        var shared = new BarcodeBlock(Ean, BarcodeType.Ean13);
        string Made()
        {
            var doc = Sheet();
            doc.AddSection().Add(shared);
            for (int i = 0; i < 20; i++) doc.SectionList[0].AddBarcode($"{i}");
            return ContentOf(PdfDocument.Open(doc.ToArray()).Pages[0]);
        }
        var made = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(Made)));
        Equal(1, made.Append(Made()).Distinct().Count(), "different pages;");
    }
}

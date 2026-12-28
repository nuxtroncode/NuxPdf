using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Barcodes;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// QR codes: how they are made, by the example and the tables of ISO/IEC 18004, and how they stand on a page (NUXPDF-188).
/// <see cref="QrCodeReadBackTests"/> has them read by other programs.
/// </summary>
public static class QrCodeTests
{
    private const string Address = "https://example.com/orders/202"; // 30 characters
    private static readonly string Emoji = char.ConvertFromUtf32(0x1F600);

    // ---- the code ------------------------------------------------------------------------------

    /// <summary>The example of the standard (Annex I): the digits 01234567 with the level M.</summary>
    [Fact]
    public static void TheExampleOfTheStandardHasItsBytes()
    {
        var (data, version) = QrText.Encode("01234567", QrErrorCorrection.Medium, "text");
        Equal(1, version);
        Equal("10200C566180EC11EC11EC11EC11EC11", Convert.ToHexString(data), "the data;");
        Equal("10200C566180EC11EC11EC11EC11EC11" + "A524D4C1ED36C7872C55", Convert.ToHexString(QrCode.WithCorrection(data, 1, QrErrorCorrection.Medium)), "with the error correction;");
    }

    [Fact]
    public static void TheSquaresAreTheOnesThatWereReadBack()
    {
        // As QrCodeReadBackTests had it read, for machines without a reader.
        var code = new QrCodeBlock("01234567").Code;
        string squares = string.Join("\n", Enumerable.Range(0, code.Size).Select(y => string.Concat(Enumerable.Range(0, code.Size).Select(x => code[x, y] ? '#' : '.'))));
        Equal("""
            #######...###.#######
            #.....#.###...#.....#
            #.###.#..##...#.###.#
            #.###.#..#.##.#.###.#
            #.###.#.##.##.#.###.#
            #.....#....#..#.....#
            #######.#.#.#.#######
            .....................
            #.#.#.#...#.#...#..#.
            ##.#....#.##.#.#...#.
            ...##.###.##.###.###.
            ##..##.#.#.###.##..#.
            ..#..###.###.###....#
            ........#.#...#....#.
            #######.....#...#...#
            #.....#...#...#..#.##
            #.###.#.###.#.#.###.#
            #.###.#..#.#.#.#.###.
            #.###.#.##.#.###..#.#
            #.....#....###.###...
            #######.#..#.###..#.#
            """.ReplaceLineEndings("\n"), squares);
    }

    /// <summary>
    /// Which of the eight patterns lies over the data is chosen by the points of the standard (6.8.2). Readers take any, so this is what notices
    /// a change: the squares of 200 codes as one number.
    /// </summary>
    [Fact]
    public static void ThePatternIsTheOneWithTheFewestPoints()
    {
        using var all = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        for (int length = 1; length <= 200; length++)
        {
            var code = new QrCodeBlock(string.Concat(Enumerable.Range(0, length).Select(i => (char)('a' + i * i % 26))), (QrErrorCorrection)(length % 4)).Code;
            for (int y = 0; y < code.Size; y++) for (int x = 0; x < code.Size; x++) all.AppendData([code[x, y] ? (byte)1 : (byte)0]);
        }
        Equal("D9D6AA998DE7085F", Convert.ToHexString(all.GetHashAndReset(), 0, 8));
    }

    /// <summary>The most that fits into some versions (Table 7), as digits, capitals and bytes: one more character takes the next version.</summary>
    [Theory]
    [InlineData(1, QrErrorCorrection.Low, 41, 25, 17)]
    [InlineData(1, QrErrorCorrection.Medium, 34, 20, 14)]
    [InlineData(1, QrErrorCorrection.Quartile, 27, 16, 11)]
    [InlineData(1, QrErrorCorrection.High, 17, 10, 7)]
    [InlineData(10, QrErrorCorrection.Low, 652, 395, 271)]
    [InlineData(10, QrErrorCorrection.High, 288, 174, 119)]
    [InlineData(40, QrErrorCorrection.Low, 7089, 4296, 2953)]
    [InlineData(40, QrErrorCorrection.Medium, 5596, 3391, 2331)]
    [InlineData(40, QrErrorCorrection.Quartile, 3993, 2420, 1663)]
    [InlineData(40, QrErrorCorrection.High, 3057, 1852, 1273)]
    public static void ACodeHoldsWhatTheStandardSays(int version, QrErrorCorrection level, int digits, int capitals, int bytes)
    {
        foreach (var (character, count) in new[] { ('7', digits), ('A', capitals), ('a', bytes) })
        {
            Equal(version, new QrCodeBlock(new string(character, count), level).Code.Version, $"{count} times '{character}';");
            if (version < 40) Equal(version + 1, new QrCodeBlock(new string(character, count + 1), level).Code.Version, $"{count + 1} times '{character}';");
            else Assert.Throws<ArgumentException>(() => new QrCodeBlock(new string(character, count + 1), level));
        }
    }

    [Fact]
    public static void DigitsCapitalsAndBytesAreMixedSoThatTheBitsAreFewest()
    {
        static int Bits(string text, IEnumerable<(int Way, int Length)> parts, int version)
        {
            int bits = 0, at = 0, wide = version < 10 ? 0 : version < 27 ? 2 : 4;
            foreach (var (way, length) in parts)
            {
                bits += 4 + way switch
                {
                    0 => 10 + wide + length / 3 * 10 + (length % 3) switch { 0 => 0, 1 => 4, _ => 7 },
                    1 => 9 + wide + length / 2 * 11 + length % 2 * 6,
                    _ => (version < 10 ? 8 : 16) + 8 * Encoding.UTF8.GetByteCount(text.AsSpan(at, length)),
                };
                at += length;
            }
            return bits;
        }
        // Every way to divide the text, one character after another.
        static int Fewest(string text, int version, List<(int Way, int Length)> parts, int at)
        {
            if (at == text.Length) return Bits(text, parts, version);
            int fewest = int.MaxValue;
            for (int way = char.IsAsciiDigit(text[at]) ? 0 : char.IsAsciiLetterUpper(text[at]) ? 1 : 2; way < 3; way++)
            {
                bool goesOn = parts.Count > 0 && parts[^1].Way == way;
                var next = parts.ToList();
                if (goesOn) next[^1] = (way, next[^1].Length + 1);
                else next.Add((way, 1));
                fewest = Math.Min(fewest, Fewest(text, version, next, at + 1));
            }
            return fewest;
        }
        var random = new Random(3);
        for (int i = 0; i < 60; i++)
        {
            // Runs of one kind, as only those make it worth to change.
            string text = string.Concat(Enumerable.Range(0, 3).Select(_ => new string("0123456789ABCDEFGHIJabé"[random.Next(23)], random.Next(1, 6))));
            if (text.Length > 11) text = text[..11];
            int version = new[] { 1, 10, 27 }[i % 3];
            Equal(Fewest(text, version, [], 0), Bits(text, QrText.Parts(text, version).Select(part => (part.Way, part.Length)), version), $"{text} in version {version}:");
        }
        // An address in small letters with a long number takes a smaller code than its bytes alone would.
        string mixed = "https://example.com/" + new string('7', 60);
        True(new QrCodeBlock(mixed).Code.Version < new QrCodeBlock(new string('a', mixed.Length)).Code.Version, "digits take less room than letters");
    }

    // ---- what is refused -----------------------------------------------------------------------

    [Fact]
    public static void WhatNoCodeCanHoldIsRefusedAndNothingIsAddedOrDrawn()
    {
        var section = new Document().AddSection();
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        string before = g.ContentSoFar;
        void Refused(string text, QrErrorCorrection level, string message)
        {
            foreach (var give in new Action[] { () => section.AddQrCode(text, errorCorrection: level), () => g.DrawQrCode(text, 10, 10, 100, level), () => _ = new QrCodeBlock(text, level) })
            {
                var refused = Assert.Throws<ArgumentException>(give);
                Equal("text", refused.ParamName);
                Equal(message + " (Parameter 'text')", refused.Message);
            }
        }
        Refused("", QrErrorCorrection.Medium, "The text of a QR code is empty.");
        // The numbers are true for each text: digits, and capitals, take less than a byte each.
        void TooLong(string text, QrErrorCorrection level, string says) => Refused(text, level, $"The text is too long for a QR code: {says}. Put an address where the content is into the code instead.");
        TooLong(new string('a', 2332), QrErrorCorrection.Medium, "it takes 2,335 bytes in a code, and the largest has room for 2,334 with QrErrorCorrection.Medium, and for 2,956 with QrErrorCorrection.Low");
        TooLong(new string('a', 2954), QrErrorCorrection.Low, "it takes 2,957 bytes in a code, and the largest has room for 2,956 with QrErrorCorrection.Low");
        TooLong(new string('7', 5597), QrErrorCorrection.Medium, "it takes 2,335 bytes in a code, and the largest has room for 2,334 with QrErrorCorrection.Medium, and for 2,956 with QrErrorCorrection.Low");
        TooLong(new string('A', 4297), QrErrorCorrection.Low, "it takes 2,957 bytes in a code, and the largest has room for 2,956 with QrErrorCorrection.Low");
        TooLong(new string('7', 7090), QrErrorCorrection.Low, "its length is 7,090, and the largest code holds 7,089 digits, and less of anything else");
        foreach (var fits in new[] { new string('a', 2332), new string('7', 5597), new string('7', 7089), new string('A', 4296) }) _ = new QrCodeBlock(fits, QrErrorCorrection.Low);
        // The mark for UTF-8 takes a byte and a half.
        _ = new QrCodeBlock(new string('a', 2328) + "é");
        TooLong(new string('a', 2329) + "é", QrErrorCorrection.Medium, "it takes 2,335 bytes in a code, and the largest has room for 2,334 with QrErrorCorrection.Medium, and for 2,956 with QrErrorCorrection.Low");
        foreach (var (text, index) in new[] { ("a" + Emoji[..1], 1), (Emoji[1..] + "a", 0), (Emoji + Emoji[..1] + "b", 2) })
            Refused(text, QrErrorCorrection.Medium, $"The text of a QR code has half a character at index {index}: a character such as an emoji takes two places in a string, and one of them is missing. Was the text cut there?");
        foreach (var give in new Action[] { () => section.AddQrCode(null!), () => g.DrawQrCode(null!, 10, 10, 100), () => _ = new QrCodeBlock(null!) })
            Equal("text", Assert.Throws<ArgumentNullException>(give).ParamName);
        Equal("width", Assert.Throws<ArgumentOutOfRangeException>(() => section.AddQrCode("a", -1)).ParamName);
        Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawQrCode("a", int.MaxValue, 0, 100));
        Equal(0, section.Blocks.Count, "blocks;");
        Equal(before, g.ContentSoFar, "the page;");
        Equal(0, pdf.Warnings.Count, "warnings;");
    }

    [Fact]
    public static void ALevelTheTextIsTooLongForLeavesTheBlockAsItWas()
    {
        var block = new QrCodeBlock(new string('a', 2000));
        Equal("value", Assert.Throws<ArgumentException>(() => block.ErrorCorrection = QrErrorCorrection.High).ParamName);
        Equal(QrErrorCorrection.Medium, block.ErrorCorrection);
        int version = block.Code.Version;
        block.ErrorCorrection = QrErrorCorrection.Low;
        True(block.Code.Version < version && block.ErrorCorrection == QrErrorCorrection.Low, "less error correction makes a smaller code");
    }

    // ---- on the page ---------------------------------------------------------------------------

    /// <summary>The white squares beneath the codes of a page, each with its border.</summary>
    private static List<PdfRect> CodesOn(PdfPage page) => PageContent.Of(page).Fills.Where(fill => fill.Color == PdfColor.White).Select(fill => fill.Area).ToList();

    private static void Near(PdfRect expected, PdfRect actual, string what)
    {
        TestSupport.Near(expected.X, actual.X, what + ", left;");
        TestSupport.Near(expected.Y, actual.Y, what + ", top;");
        TestSupport.Near(expected.Width, actual.Width, what + ", width;");
        TestSupport.Near(expected.Height, actual.Height, what + ", height;");
    }

    private static Document Sheet(double width = 400, double height = 400) => new() { Language = "en", PageSetup = new PageSetup { Size = new PageSize(width, height), Margins = new Margins(20) } };

    [Fact]
    public static void ACodeIsOnePathOfWholeNumbersOnWhitePaper()
    {
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        int before = g.ContentSoFar.Length;
        g.DrawQrCode("01234567", 50, 60, 58);
        string drawn = g.ContentSoFar[before..];
        // 21 squares and a border of 4 at each side: 2 points for each.
        True(drawn.StartsWith("q 1 g 50 60 58 58 re f 0 g 2 0 0 2 58 68 cm\n0 0 7 1 re\n", StringComparison.Ordinal), drawn[..60]);
        True(drawn.EndsWith(" re\nf\nQ\n", StringComparison.Ordinal), "one fill for all, and the state of the page is as before");
        Equal(2, Regex.Matches(drawn, @"\bf\b").Count, "fills, that of the paper among them;");
        var page = RoundTrip(pdf).Pages[0];
        Near(new PdfRect(50, 60, 58, 58), CodesOn(page).Single(), "the code");
    }

    [Fact]
    public static void WithoutAWidthEachSquareIsTheSameAndTheCodeFitsWhereItStands()
    {
        var doc = Sheet();
        var section = doc.AddSection();
        section.AddQrCode(Address).SpaceAfter = 0;                                    // version 3, 29 squares and 8 of border
        section.AddQrCode(Address, 100).Alignment = TextAlignment.Center;
        var right = section.AddQrCode(Address, 58);
        (right.Alignment, right.QuietZone, right.SpaceBefore) = (TextAlignment.Right, false, 4);
        var table = section.AddTable();
        table.CellPadding = 5;
        table.AddColumn(60);
        table.AddRow()[0].AddQrCode(Address, 200);
        section.AddTextFrame(300, 300, 50).AddQrCode(Address);
        var page = RoundTrip(doc.Render()).Pages[0];
        var codes = CodesOn(page);
        Near(new PdfRect(20, 20, 37 * 1.92, 37 * 1.92), codes[0], "the usual size");
        Near(new PdfRect(150, 20 + 37 * 1.92, 100, 100), codes[1], "a width, in the middle");
        Near(new PdfRect(322, 20 + 37 * 1.92 + 100 + 6 + 4, 58, 58), codes[2], "without a border, at the right");
        TestSupport.Near(50, codes[3].Width, "in a cell;");
        Near(new PdfRect(320, 320, 50, 50), codes[4], "in a frame");
        // Without its border the first dark square is at the corner.
        True(ContentOf(page).Contains($"{PdfNumber.Format(codes[2].X)} {PdfNumber.Format(codes[2].Y)} {PdfNumber.Format(58)} 58 re f 0 g 2 0 0 2 {PdfNumber.Format(codes[2].X)} {PdfNumber.Format(codes[2].Y)} cm"), "no border");
    }

    /// <summary>As with an image: a heading is not left alone on the page before its code, and no code is taller than its page.</summary>
    [Theory]
    [InlineData(null, 1, 47.5)]
    [InlineData(60.0, 2, 60)]
    [InlineData(500.0, 2, 72)]
    public static void ACodeMakesRoomForItsHeadingAndFitsOnThePage(double? width, int pages, double expected)
    {
        var doc = Sheet(300, 112);
        var section = doc.AddSection();
        var heading = section.AddHeading("Track");
        (heading.LineHeight, heading.SpaceBefore, heading.SpaceAfter) = (24.5, 0, 0);
        section.AddQrCode("parcel 4711", width).SpaceAfter = 0;                        // 29 * 1.92 = 55.7 points
        var pdf = RoundTrip(doc.Render());
        Equal(pages, pdf.Pages.Count, "pages;");
        TestSupport.Near(expected, CodesOn(pdf.Pages[^1]).Single().Height, "the code;");
        Equal(0, doc.Warnings.Count, "warnings;");
    }

    /// <summary>On a page with less than half an inch of room too, as a label may be: a code that runs off the paper is not read at all.</summary>
    [Theory]
    [InlineData(70, 20, null, 0, 30, false)]
    [InlineData(70, 20, 200.0, 0, 30, false)]
    [InlineData(70, 20, 25.0, 0, 25, true)]
    [InlineData(70, 20, null, 4, 26, true)]     // in a cell: its padding of 4 points above the code takes room, and the one beneath may be in the margin
    [InlineData(40, 5, null, 0, 30, false)]
    [InlineData(21, 10, null, 0, 1, true)]
    public static void OnAVeryLowPageACodeIsMadeSmallerAndListedWhereItIsTooSmall(double height, double margin, double? width, double padding, double expected, bool listed)
    {
        var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(400, height), Margins = new Margins(margin) } };
        var section = doc.AddSection();
        BlockContainer place = section;
        if (padding > 0)
        {
            var table = section.AddTable();
            table.CellPadding = padding;
            table.AddColumn();
            place = table.AddRow()[0];
        }
        place.AddQrCode("parcel 4711", width);      // 29 squares: 27.6 points are enough
        var pdf = RoundTrip(doc.Render());
        var code = CodesOn(pdf.Pages.Single()).Single();
        TestSupport.Near(expected, code.Height, "the code;");
        True(code.Y + code.Height <= height - margin + 0.001, "it ends in the margin");
        Equal(listed ? $"BarcodeTooSmall: Page 1: The QR code \"parcel 4711\" is {(expected == 1 ? "1 point" : expected + " points")} wide" : "",
            string.Concat(doc.Warnings.Select(warning => $"{warning.Kind}: {warning.Message[..warning.Message.IndexOf(", so each", StringComparison.Ordinal)]}")));
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(35, 28)]
    public static void WhereAPageHasNoRoomAtAllACodeKeepsItsSizeAndIsListed(double padding, double margin)
    {
        var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(400, 60), Margins = new Margins(margin) } };
        var section = doc.AddSection();
        BlockContainer place = section;
        if (padding > 0)
        {
            var table = section.AddTable();
            table.CellPadding = padding;
            table.AddColumn();
            place = table.AddRow()[0];
        }
        var block = place.AddQrCode("parcel 4711");
        var pdf = doc.Render();
        TestSupport.Near(55.68, pdf.Pages.SelectMany(CodesOn).Single().Height, "the code;");
        var warning = doc.Warnings.Single(one => one.Kind == LayoutWarningKind.BarcodeTooSmall);
        Equal(block, warning.Source);
        Equal("Page 1: The QR code \"parcel 4711\" has no room: the margins of the page, with its header, its footer and the padding of a table cell, leave no height for it. It is drawn all the same, and may run off the paper. Give the page more room: a taller page, or smaller margins, header, footer or padding.", warning.Message);
    }

    [Fact]
    public static void ACodeInAHeaderHasItsOwnRoomOnEveryPage()
    {
        // The text has no room, and a header has a warning of its own.
        var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(400, 60), Margins = new Margins(30) } };
        var section = doc.AddSection();
        section.Header.AddQrCode("in the header");
        var body = section.AddQrCode("parcel 4711");
        section.AddPageBreak();
        section.AddParagraph("Second page");
        var pdf = RoundTrip(doc.Render());
        True(pdf.Pages.Count > 1 && CodesOn(pdf.Pages[1]).Count > 0, "the header on the next page");
        Equal((object)body, doc.Warnings.Single(one => one.Kind == LayoutWarningKind.BarcodeTooSmall).Source);
        True(doc.Warnings.Any(one => one.Kind == LayoutWarningKind.HeaderOrFooterTooTall), "the header is listed");
    }

    [Fact]
    public static void InACellACodeMakesRoomForItsHeadingAndTheSpaceBetweenThem()
    {
        var doc = Sheet(300, 112);
        var table = doc.AddSection().AddTable();
        table.CellPadding = 0;
        table.AddColumn();
        var cell = table.AddRow()[0];
        var heading = cell.AddHeading("Track");
        (heading.LineHeight, heading.SpaceBefore, heading.SpaceAfter) = (22.5, 0, 0);
        var code = cell.AddQrCode("parcel 4711");
        (code.SpaceBefore, code.SpaceAfter) = (6, 0);
        var pdf = RoundTrip(doc.Render());
        Equal(1, pdf.Pages.Count, "pages;");
        TestSupport.Near(72 - 22.5 - 6, CodesOn(pdf.Pages[0]).Single().Height, "the code;");
    }

    [Fact]
    public static void ACodeCutOffByItsRowGivesTheHeightThatTheRowNeeds()
    {
        var doc = Sheet();
        var table = doc.AddSection().AddTable();
        table.AddColumn(100);
        var row = table.AddRow();
        row.Height = 40;
        row[0].AddQrCode("a", 60);
        doc.Render();
        var warning = doc.Warnings.Single();
        Equal(LayoutWarningKind.ContentClipped, warning.Kind);
        True(warning.Message.Contains("a row height of 68 points shows all of it", StringComparison.Ordinal), warning.Message);   // the code and the padding
    }

    // ---- too small -----------------------------------------------------------------------------

    [Fact]
    public static void ACodeTooSmallToBeReadIsDrawnAndListed()
    {
        var doc = Sheet();
        var section = doc.AddSection();
        section.AddParagraph("First page");
        section.AddPageBreak();
        var table = section.AddTable();
        table.CellPadding = 0;
        table.AddColumn(30);
        var small = table.AddRow()[0].AddQrCode("https://example.com/orders\n2027/00410/and/more");
        // 37 squares need 35.52 points. A hundredth less is no reason for a warning; a little less than that is.
        section.AddQrCode(Address, 35.6);
        section.AddQrCode(Address, 35.2);
        section.AddQrCode(Address, 35.16);
        var pdf = RoundTrip(doc.Render());
        Equal(4, CodesOn(pdf.Pages[1]).Count, "codes drawn;");
        Equal(2, doc.Warnings.Count, "warnings;");
        var warning = doc.Warnings[0];
        Equal((LayoutWarningKind.BarcodeTooSmall, 2, small), (warning.Kind, warning.PageNumber, warning.Source));
        Equal("Page 2: The QR code \"https://example.com/orders 2027/00410/an...\" is 30 points wide, so each of its squares is 0.25 mm wide; below 0.34 mm many scanners and phones cannot read it. It needs a width of 39.4 points, or less text.", warning.Message);
        // Rounded up, the width would be one that gives no warning.
        True(doc.Warnings[1].Message.Contains("\" is 35.1 points wide", StringComparison.Ordinal), doc.Warnings[1].Message);
        // The width it names is enough.
        var enough = Sheet();
        enough.AddSection().AddQrCode(small.Text, 39.4);
        enough.Render();
        Equal(0, enough.Warnings.Count, "warnings with the width it needs;");
    }

    [Fact]
    public static void WithoutItsBorderACodeIsSmallerAndNeedsLess()
    {
        // 21 squares, and with the border 29.
        foreach (var (width, drawn, warnings) in new (double?, double, int)[] { (null, 21 * 1.92, 0), (20.2, 20.2, 0), (19.9, 19.9, 1) })
        {
            var doc = Sheet();
            doc.AddSection().AddQrCode("a", width).QuietZone = false;
            TestSupport.Near(drawn, CodesOn(RoundTrip(doc.Render()).Pages[0]).Single().Width, "the code;");
            Equal(warnings, doc.Warnings.Count, $"warnings at {width};");
            if (warnings > 0) True(doc.Warnings[0].Message.EndsWith("It needs a width of 20.2 points, or less text.", StringComparison.Ordinal), doc.Warnings[0].Message);
        }
    }

    [Fact]
    public static void ACodeOnEveryPageIsListedOnce()
    {
        var doc = Sheet();
        var section = doc.AddSection();
        section.Header.AddQrCode("header", 10);
        for (int i = 0; i < 3; i++) { section.AddParagraph("Text"); section.AddPageBreak(); }
        section.AddParagraph("End");
        var pdf = RoundTrip(doc.Render());
        True(pdf.Pages.Count == 4 && pdf.Pages.All(page => CodesOn(page).Count == 1), "a code on each page");
        Equal("Page 1", doc.Warnings.Single().Message[..6]);
    }

    [Fact]
    public static void ADrawnCodeThatIsTooSmallIsListedAndAfterAHundredOneWarningSaysThereAreMore()
    {
        var pdf = new PdfDocument();
        pdf.AddPage();
        var g = pdf.AddPage().Graphics;
        g.DrawQrCode("a", 10, 10, 72);
        Equal(0, pdf.Warnings.Count);
        g.DrawQrCode("a", 10, 10, 20);
        var warning = pdf.Warnings.Single();
        Equal(PdfWarningKind.BarcodeTooSmall, warning.Kind);
        True(!warning.IsRepair, "it is no damage");
        Equal("Page 2: The QR code \"a\" is 20 points wide, so each of its squares is 0.24 mm wide; below 0.34 mm many scanners and phones cannot read it. It needs a width of 27.9 points, or less text.", warning.Message);
        for (int i = 0; i < 150; i++) g.DrawQrCode($"{i}", 10, 10, 20);
        Equal(101, pdf.Warnings.Count, "warnings;");
        Equal("More than 100 codes of this document are too small to be read safely. The first 100 are listed, and the others are not.", pdf.Warnings[^1].Message);
        var read = PdfDocument.Open(pdf.ToArray(), new PdfOpenOptions { Strict = true });
        read.Pages[0].Graphics.DrawQrCode("a", 10, 10, 20);
        Equal(1, read.Warnings.Count, "a document that was opened strictly lists it too;");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1e-9)]
    public static void ACodeWithoutAWidthToSpeakOfDrawsNothingAndSaysWhatItNeeds(double width)
    {
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        string before = g.ContentSoFar;
        g.DrawQrCode("a", 10, 10, width);
        Equal(before, g.ContentSoFar);
        True(pdf.Warnings.Single().Message.Contains(" is 0 points wide, so each of its squares is 0.00 mm wide;", StringComparison.Ordinal) && pdf.Warnings[0].Message.EndsWith("It needs a width of 27.9 points, or less text.", StringComparison.Ordinal), pdf.Warnings[0].Message);
    }

    // ---- tags and RTF --------------------------------------------------------------------------

    [Fact]
    public static void ACodeIsAFigureWithItsPlaceAndADescription()
    {
        var doc = Sheet();
        var section = doc.AddSection();
        section.Header.AddQrCode("in the header", 40);
        section.AddQrCode("a\tb", 50);
        section.AddQrCode(new string('x', 99) + Emoji + "y", 90, " ");
        section.AddQrCode("a payment", 50, "QR code for the bank transfer");
        var figures = new List<PdfStructureElement>();
        void Find(PdfStructureElement element)
        {
            if (element.Type == "Figure") figures.Add(element);
            foreach (var child in element.Kids.OfType<PdfStructureElement>()) Find(child);
        }
        var pdf = doc.Render();
        Find(pdf.Structure.Root);
        Equal($"QR code: a b|QR code: {new string('x', 99)}...|QR code for the bank transfer", string.Join("|", figures.Select(figure => figure.AltText)));
        var box = figures[0].Attributes!.GetArray("BBox")!;
        var code = CodesOn(RoundTrip(pdf).Pages[0])[1];
        TestSupport.Near(code.X, box.Number(0), "left;");
        TestSupport.Near(400 - code.Y - 50, box.Number(1), "bottom;");
        TestSupport.Near(code.X + 50, box.Number(2), "right;");
        TestSupport.Near(400 - code.Y, box.Number(3), "top;");
        doc.Tagged = false;
        Equal(4, CodesOn(RoundTrip(doc.Render()).Pages[0]).Count, "codes without tags;");
    }

    /// <summary>The picture of a code in an RTF file: eight pixels for each square, as wide as the PDF has it.</summary>
    internal static byte[] PictureInRtf(string rtf, out Match size)
    {
        size = Regex.Match(rtf, @"\{\\pict\\pngblip\\picw(\d+)\\pich(\d+)\\picwgoal(\d+)\\pichgoal(\d+)\n([0-9A-F\n]+)\}");
        True(size.Success, "a picture is in the file");
        return Convert.FromHexString(size.Groups[5].Value.Replace("\n", ""));
    }

    [Fact]
    public static void InRtfACodeIsAPicture()
    {
        var doc = Sheet();
        var block = doc.AddSection().AddQrCode(Address, 74);
        (block.Alignment, block.SpaceBefore) = (TextAlignment.Center, 3);
        string rtf = doc.ToRtf();
        var image = PdfImage.FromBytes(PictureInRtf(rtf, out var size));
        Equal("296 296 1480 1480", string.Join(" ", size.Groups.Values.Skip(1).Take(4)), "pixels, and the size in twentieths of a point;");
        Equal((296, 296), (image.PixelWidth, image.PixelHeight));
        True(rtf.Contains("\\qc\\sb60\\sa120{\\pict", StringComparison.Ordinal), "its place");
        // Square by square, as readers read a mirrored code too. After the head of 33 bytes and 8 more stand the packed rows; a byte is a square.
        byte[] png = PictureInRtf(rtf, out _), rows = ImageWorkTests.Inflated(png[41..^16]);
        for (int y = 0; y < 296; y++)
            for (int x = 0; x < 37; x++)
                Equal(block.Code.IsDark(x - 4, y / 8 - 4) ? 0 : 255, rows[y * 38 + 1 + x], $"square {x} of row {y};");
        block.QuietZone = false;
        PictureInRtf(doc.ToRtf(), out size);
        Equal("232", size.Groups[1].Value, "without the border;");
    }

    // ---- time, memory and threads --------------------------------------------------------------

    [Fact]
    public static void ManyCodesAndHugeTextsTakeLittle()
    {
        Document Labels(bool codes)
        {
            var doc = Sheet();
            var section = doc.AddSection();
            for (int i = 0; i < 1000; i++)
                if (codes) section.AddQrCode($"https://example.com/orders/2027/{i:D5}");
                else section.AddParagraph($"https://example.com/orders/2027/{i:D5}");
            return doc;
        }
        Labels(true).ToArray();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        byte[] file = Labels(true).ToArray();
        InTime(watch.Elapsed.TotalSeconds < 3, $"1,000 codes took {watch.Elapsed.TotalSeconds:0.00} seconds");
        True(file.Length < 1000 * 600, $"1,000 codes take {file.Length:N0} bytes");
        string huge = new('a', 50_000_000);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<ArgumentException>(() => new QrCodeBlock(huge));
        True(GC.GetAllocatedBytesForCurrentThread() - before < 100_000, "a text that is too long is refused before it is divided");
    }

    [Fact]
    public static async Task OneBlockCanStandInManyDocumentsAtOnce()
    {
        var shared = new QrCodeBlock("https://example.com/shared", QrErrorCorrection.High) { AltText = "Shared" };
        string Made()
        {
            var doc = Sheet();
            doc.AddSection().Add(shared);
            for (int i = 0; i < 20; i++) doc.SectionList[0].AddQrCode($"{i}");
            return ContentOf(PdfDocument.Open(doc.ToArray()).Pages[0]);
        }
        var made = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(Made)));
        Equal(1, made.Append(Made()).Distinct().Count(), "different pages;");
    }
}

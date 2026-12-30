using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Barcodes;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>GS1 content, GS1-128 and GS1 QR Codes (NUXPDF-251): what is checked, what goes into the code and how it is drawn. <see cref="Gs1ReadBackTests"/> has them read by other programs.</summary>
public static class Gs1Tests
{
    // Invented, with the number range that GS1 keeps for examples.
    internal const string Product = "(01)09521234000129", Trade = "(02)09521234000129(15)271231(37)40", Pallet = "(00)395212340000004173";
    private const char End = '\x1D';

    private static Document Sheet(double width = 595, double height = 400) => new() { Language = "en", PageSetup = new PageSetup { Size = new PageSize(width, height), Margins = new Margins(20) } };

    // ---- what goes into the code ----------------------------------------------------------------

    [Theory]
    [InlineData(Product, "0109521234000129")]
    [InlineData("(01)09521234000129(17)271231(10)A1234", "0109521234000129" + "17271231" + "10A1234")]
    [InlineData("(10)A1234(01)09521234000129", "10A1234|0109521234000129")]
    [InlineData("(10)A(21)B(17)271200", "10A|21B|17271200")]
    [InlineData("(3103)001250(3922)1234(400)PO-7/8", "3103001250" + "39221234|400PO-7/8")]
    [InlineData("(8003)00952123400017(422)276", "800300952123400017|422276")]   // a length that is known is not enough: (8003) and (422) are not in GS1's table
    [InlineData("(410)9521234567899(20)01", "4109521234567899" + "2001")]
    public static void TheBracketsGoAndASeparatorStandsWhereGs1NeedsOne(string text, string data) => Equal(data.Replace('|', End), Gs1Text.Read(text, "text"));

    /// <summary>All identifiers of the General Specifications 26.0, each with its shortest and its longest value, and one character more or less.</summary>
    [Fact]
    public static void EveryIdentifierTakesWhatFitsAndNothingElse()
    {
        Equal(541, Gs1Text.Takes.Count, "identifiers;");
        foreach (var (identifier, takes) in Gs1Text.Takes)
        {
            var (least, most) = (Made(takes, longest: false), Made(takes, longest: true));
            foreach (string value in new[] { least, most })
                True(Gs1Text.Read($"({identifier}){value}", "text") == identifier + value, $"({identifier}){value}");
            foreach (string value in new[] { most + "1", least[..^1] })
                Assert.Throws<ArgumentException>(() => Gs1Text.Read($"({identifier}){value}", "text"));
            // A separator follows but for those whose length GS1 has fixed for good.
            bool alone = identifier[..2] is "00" or "01" or "02" or "03" or "04" or "11" or "12" or "13" or "14" or "15" or "16" or "17" or "18" or "19" or "20" or "31" or "32" or "33" or "34" or "35" or "36" or "41";
            string other = identifier == "99" ? "98" : "99";
            Equal(identifier + least + (alone ? "" : End) + other + "X", Gs1Text.Read($"({identifier}){least}({other})X", "text"));
        }

        static string Made(string takes, bool longest)
        {
            string all = "";
            foreach (string each in takes.Split(' '))
            {
                if (each[0] == '?' && !longest) continue;
                string part = each.TrimStart('?').TrimEnd('c');
                if (part is "d" or "e") all += "280229";
                else if (part == "D") all += "20280229";
                else if (part is "t" or "m" or "h") all += part == "h" ? "23" : "2359";
                else if (part is "l" or "u") all += part == "u" ? "5959" : longest ? "056276040250380" : "056";
                else if (part is "b" or "z" or "/" or "-") all += part is "b" or "z" ? "0" : part;
                else
                {
                    int count = !longest && char.IsAsciiLetterUpper(part[0]) ? part[0] == 'Y' ? 5 : 1 : int.Parse(part.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture);
                    string own = string.Concat(Enumerable.Range(0, count).Select(i => (char)((part[0] is 'n' or 'N' ? '0' : 'A') + i % 10)));
                    if (each[^1] == 'c') own = own[..^1] + (10 - own[..^1].Reverse().Select((digit, i) => (digit - '0') * (i % 2 == 0 ? 3 : 1)).Sum() % 10) % 10;
                    all += own;
                }
            }
            return all;
        }
    }

    /// <summary>What GS1's list of identifiers says of a value beyond its length (https://ref.gs1.org/ai/, General Specifications 26.0).</summary>
    [Theory]
    [InlineData("(423)056 056276 056276040250380", "(423)0562 (423)05627 (423)0562760402503")]
    [InlineData("(425)056 056276040250", "(425)05 (425)0562760402")]
    [InlineData("(4330)023020 000250-", "(4330)000250+ (4330)0002501 (4330)000250A (4330)-000250")]
    [InlineData("(4333)001000-", "(4333)001000_")]
    [InlineData("(4324)2712310930 2712000930 2712319999 2712009999", "(4324)2712319900 (4324)2712312400 (4324)2712310099")]
    [InlineData("(4325)2702009999", "(4325)2702309999")]
    [InlineData("(4326)271231", "(4326)271200")]
    [InlineData("(7003)2712310930", "(7003)2712319999 (7003)2712000930")]
    [InlineData("(4307)DE", "(4307)de (4307)D-")]
    [InlineData("(4321)0 1", "(4321)2")]
    [InlineData("(7250)19280229 20271231", "(7250)19270229 (7250)20271200 (7250)00001231")]
    [InlineData("(7251)202712310930", "(7251)202713010930")]
    [InlineData("(7258)1/2", "(7258)1-2 (7258)112")]
    [InlineData("(8003)00952123400017 00952123400017A-1", "(8003)10952123400014")]
    [InlineData("(8008)27123109 2712310959 271231095959", "(8008)27123109595 (8008)2712310960 (8008)271231095960")]
    [InlineData("(8010)9521234A-1/#", "(8010)9521234a (8010)9521")]
    [InlineData("(8030)aZ-_9", "(8030)a+b (8030)a/b")]
    [InlineData("(7041)A 1X2-", "(7041)A1B2C")]
    [InlineData("(717)A 12345678901234567890", "(717)123456789012345678901")]
    [InlineData("(8040)123456789012345", "(8040)12345678901234 (8040)1234567890123456")]
    [InlineData("(8041)123456789012345", "(8041)12345678901234X")]
    [InlineData("(8042)12345678901234567890123456789012", "(8042)1234567890123456789012345678901")]
    [InlineData("(8043)123456789012345678 1234567890123456789 12345678901234567890", "(8043)12345678901234567 (8043)123456789012345678901")]
    public static void AValueIsWhatGs1HasForIt(string right, string wrong)
    {
        string start = right[..(right.IndexOf(')', StringComparison.Ordinal) + 1)];
        foreach (string value in right[start.Length..].Split(' ')) Equal(start.Trim('(', ')') + value, Gs1Text.Read(start + value, "text"));
        foreach (string text in wrong.Split(' ')) True(Assert.Throws<ArgumentException>(() => Gs1Text.Read(text, "text")).Message.StartsWith($"\"{text}\"", StringComparison.Ordinal), text);
    }

    [Theory]
    [InlineData("", "The GS1 content of a code is empty.")]
    [InlineData("0109521234000129", "\"0109521234000129\" is not GS1 content: each application identifier stands in brackets before its value, as in \"(01)09506000134352(17)271231(10)ABC\".")]
    [InlineData("(05)1", "\"(05)\" in \"(05)1\" is not a GS1 application identifier that NuxPdf knows (GS1 General Specifications 26.0). A value cannot have brackets in it.")]
    [InlineData("(10)A(B)", "\"(B)\" in \"(10)A(B)\" is not a GS1 application identifier that NuxPdf knows (GS1 General Specifications 26.0). A value cannot have brackets in it.")]
    [InlineData("(01", "\"(01\" in \"(01\" is not a GS1 application identifier that NuxPdf knows (GS1 General Specifications 26.0). A value cannot have brackets in it.")]
    [InlineData("(01)", "(01) has no value after it.")]
    [InlineData("(10)A(10)B", "(10) is in \"(10)A(10)B\" twice. A code holds each application identifier once.")]
    [InlineData("(01)9521234000129", "\"(01)9521234000129\": (01) takes 14 digits, and this has 13. With zeros before it, it is (01)09521234000129.")]
    [InlineData("(01)0952123400012", "\"(01)0952123400012\": (01) takes 14 digits, and this has 13. If the check digit at the end is missing, it is 9.")]
    [InlineData("(01)09521234000128", "\"(01)09521234000128\" is not a valid number: by its other digits the last one, the check digit, is 9. One of the digits is wrong.")]
    [InlineData("(01)0952123400012X", "\"(01)0952123400012X\": (01) takes digits alone.")]
    [InlineData("(17)270230", "\"(17)270230\": 270230 is not a date. It is written as year, month and day, two digits each: 271231 is 31 December 2027. 00 as the day stands for the end of the month.")]
    [InlineData("(17)20271231", "\"(17)20271231\": (17) takes 6 digits, and this has 8. A date is written as year, month and day, two digits each: 271231.")]
    [InlineData("(7006)271200", "\"(7006)271200\": 271200 is not a date. It is written as year, month and day, two digits each: 271231 is 31 December 2027.")]
    [InlineData("(8008)27123124", "\"(8008)27123124\": 24 is not a time of day.")]
    [InlineData("(7003)2712312360", "\"(7003)2712312360\": 2360 is not a time of day.")]
    [InlineData("(4324)2712312400", "\"(4324)2712312400\": 2400 is not a time of day. Without a time it is 9999.")]
    [InlineData("(423)0562", "\"(423)0562\": each country has three digits, so (423) takes 3, 6, 9, 12 or 15, and this has 4.")]
    [InlineData("(10)A B", "\"(10)A B\": a space (character 2 of the value) cannot be in GS1 content, which has only A to Z, a to z, 0 to 9 and ! \" % & ' * + , - . / : ; < = > ? _")]
    [InlineData("(10)Größe", "\"(10)Größe\": 'ö' (character 3 of the value) cannot be in GS1 content, which has only A to Z, a to z, 0 to 9 and ! \" % & ' * + , - . / : ; < = > ? _")]
    [InlineData("(10)A\u001D21B", "\"(10)A 21B\": U+001D (character 2 of the value) cannot be in GS1 content, which has only A to Z, a to z, 0 to 9 and ! \" % & ' * + , - . / : ; < = > ? _")]
    [InlineData("(10)123456789012345678901", "\"(10)123456789012345678901\": (10) takes 1 to 20 characters, and this has 21.")]
    [InlineData("(4300)A)B", "\"(4300)A)B\": ')' (character 2 of the value) cannot be in GS1 content, which has only A to Z, a to z, 0 to 9 and ! \" % & ' * + , - . / : ; < = > ? _")]
    public static void WhatIsNotGs1ContentIsRefusedAndNothingIsAddedOrDrawn(string text, string message)
    {
        var section = Sheet().AddSection();
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        string before = g.ContentSoFar;
        foreach (var (parameter, give) in new (string, Action)[]
        {
            ("text", () => section.AddQrCode(text, gs1: true)), ("text", () => section.AddTextFrame(0, 0, 90).AddQrCode(text, gs1: true)), ("text", () => _ = new QrCodeBlock(text, gs1: true)),
            ("text", () => g.DrawQrCode(text, 0, 0, 90, gs1: true)), ("value", () => section.AddBarcode(text, BarcodeType.Gs1_128)), ("value", () => g.DrawBarcode(text, BarcodeType.Gs1_128, 0, 0, 300, 90)),
        })
        {
            var refused = Assert.Throws<ArgumentException>(give);
            string expected = text.Length == 0 && parameter == "value" ? "The value of a barcode is empty." : message;
            Equal((parameter, $"{expected} (Parameter '{parameter}')"), (refused.ParamName, refused.Message));
        }
        True(section.Blocks.All(block => block is TextFrame), "nothing is added");
        Equal(before, g.ContentSoFar, "the page;");
        Equal(0, pdf.Warnings.Count, "warnings;");
    }

    // ---- identifiers and values given apart --------------------------------------------------------

    [Fact]
    public static void ValuesGivenApartMakeTheSameContentForEveryCode()
    {
        string text = Gs1Content.Of(("01", "09521234000129"), ("17", "271231"), ("10", "A1234"));
        Equal("(01)09521234000129(17)271231(10)A1234", text);
        var section = Sheet().AddSection();
        Equal(text, section.AddBarcode(text, BarcodeType.Gs1_128).Value);
        True(section.AddQrCode(text, gs1: true).Gs1 && section.AddDataMatrix(text, gs1: true).Gs1, "GS1");
    }

    [Theory]
    [InlineData("10", "A7(17)301231", "The value \"A7(17)301231\" of (10) has a bracket in it, which NuxPdf does not take: it could not be told from the next identifier.")]
    [InlineData("10", "A7)", "The value \"A7)\" of (10) has a bracket in it, which NuxPdf does not take: it could not be told from the next identifier.")]
    [InlineData("10", "A7\u001D17301231", "\"(10)A7 17301231\": U+001D (character 3 of the value) cannot be in GS1 content, which has only A to Z, a to z, 0 to 9 and ! \" % & ' * + , - . / : ; < = > ? _")]
    [InlineData("10", "", "(10) has no value after it.")]
    [InlineData("01", "09521234000129", "(01) is in \"(01)09521234000129(01)09521234000129\" twice. A code holds each application identifier once.")]
    [InlineData("(10)", "A7", "\"(10)\" is not a GS1 application identifier that NuxPdf knows (GS1 General Specifications 26.0). It is given without brackets, as in \"01\".")]
    [InlineData("10)A(21", "A7", "\"10)A(21\" is not a GS1 application identifier that NuxPdf knows (GS1 General Specifications 26.0). It is given without brackets, as in \"01\".")]
    public static void AValueGivenApartNeverBringsAnIdentifierOfItsOwn(string identifier, string value, string message)
    {
        var refused = Assert.Throws<ArgumentException>(() => Gs1Content.Of(("01", "09521234000129"), (identifier, value)));
        Equal(("values", $"{message} (Parameter 'values')"), (refused.ParamName, refused.Message));
    }

    /// <summary>Whatever is typed, it ends in an exception or in a code with these two identifiers and no others.</summary>
    [Fact]
    public static void NoTypedValueChangesWhatElseIsInTheCode()
    {
        var random = new Random(251);
        const string signs = "A7()()10172130 \u001D\u001E*-é";
        int taken = 0;
        for (int i = 0; i < 20_000; i++)
        {
            string value = string.Concat(Enumerable.Range(0, random.Next(0, 9)).Select(_ => signs[random.Next(signs.Length)]));
            string text;
            try { text = Gs1Content.Of(("10", value), ("21", "S1")); }
            catch (ArgumentException) { continue; }
            taken++;
            Equal($"10{value}\u001D21S1", Gs1Text.Read(text, "text"));
        }
        True(taken > 1000, $"{taken} values were taken");
        Assert.Throws<ArgumentNullException>(() => Gs1Content.Of(null!));
        Assert.Throws<ArgumentNullException>(() => Gs1Content.Of(("10", null!)));
        Assert.Throws<ArgumentNullException>(() => Gs1Content.Of((null!, "A")));
        Assert.Throws<ArgumentException>(() => Gs1Content.Of());
    }

    // ---- GS1-128 --------------------------------------------------------------------------------

    [Fact]
    public static void AGs1128BeginsWithItsMarkAndHasItAsSeparator()
    {
        const int mark = 102;
        // The start in set C, the mark, and two digits in a symbol.
        Assert.Equal([105, mark, 1, 9, 52, 12, 34, 0, 1, 29], Bars.SymbolsOf(Gs1Text.Read(Product, "value"), gs1: true));
        // GS1's own example has 17 as its check symbol, with another way into the letter, which is as short.
        var symbols = Bars.SymbolsOf(Gs1Text.Read("(10)2503X", "value"), gs1: true);
        True(symbols is [105, mark, 10, 25, 3, 100 or 101, 56], string.Join(" ", symbols));
        // Between two numbers the mark leaves the code in set C.
        Assert.Equal([105, mark, 10, 12, 34, mark, 21, 56, 78], Bars.SymbolsOf(Gs1Text.Read("(10)1234(21)5678", "value"), gs1: true));
        // A Code 128 with the same characters has no mark.
        True(!Bars.SymbolsOf("10\u001D21").Contains(mark), "no mark in a Code 128");
    }

    [Fact]
    public static void AGs1128HasTheSizeThatAWarehouseReadsAndNoMoreThan48Characters()
    {
        var doc = Sheet();
        var section = doc.AddSection();
        section.AddBarcode(Pallet, BarcodeType.Gs1_128);
        section.AddBarcode("(01)09521234000129(10)ABCDEFGHIJKLMNOPQRST", BarcodeType.Gs1_128);
        var page = RoundTrip(doc.Render()).Pages[0];
        var codes = PageContent.Of(page).Fills.Where(fill => fill.Color == PdfColor.White).Select(fill => fill.Area).ToList();
        int modules = new BarcodeBlock(Pallet, BarcodeType.Gs1_128).Bars.Width;
        Near(modules * 4 * 72 / 203.0, codes[0].Width, "four dots for a bar;");
        Near(PdfUnit.Mm(31.75) + 12 * 1.18, codes[0].Height, "bars of 31.75 mm and the text;");
        Near(PdfUnit.Mm(165.1), codes[1].Width, "no wider than GS1 allows;");
        Equal(Pallet, PageContent.Of(page).Texts[0].Value, "the text beneath has its brackets");
        Equal(0, doc.Warnings.Count, "warnings;");

        // 48 characters with the separators, and one more.
        _ = new BarcodeBlock("(10)ABCDEFGHIJKLMNOPQRST(21)ABCDEFGHIJKLMNOPQR(20)11", BarcodeType.Gs1_128);
        var refused = Assert.Throws<ArgumentException>(() => new BarcodeBlock("(10)ABCDEFGHIJKLMNOPQRST(21)ABCDEFGHIJKLMNOPQRS(20)11", BarcodeType.Gs1_128));
        Equal("\"(10)ABCDEFGHIJKLMNOPQRST(21)ABCDEFGHIJKLMNOPQRS(20)11\" is too long for a GS1-128 barcode: it takes 49 characters without the brackets, and GS1 allows 48. Divide it into two barcodes, or use a Data Matrix with gs1: true. (Parameter 'value')", refused.Message);
    }

    [Fact]
    public static void ANarrowGs1128IsListedWithTheWidthItNeeds()
    {
        var doc = Sheet(200);
        doc.AddSection().AddBarcode(Trade, BarcodeType.Gs1_128, width: 120);
        doc.Render();
        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.BarcodeTooSmall, warning.Kind);
        var needed = Regex.Match(warning.Message, @"below 0\.25 mm many scanners cannot read it\. It needs a width of ([\d.]+) points, or less text\.");
        True(needed.Success, warning.Message);
        var pdf = new PdfDocument();
        pdf.AddPage().Graphics.DrawBarcode(Trade, BarcodeType.Gs1_128, 0, 0, double.Parse(needed.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 80);
        Equal(0, pdf.Warnings.Count, "with the width it names;");
    }

    /// <summary>The widths that the guide names, in barcodes.md.</summary>
    [Fact]
    public static void TheGuideHasTheWidthsOfTheLabels()
    {
        string Widths(string text)
        {
            var block = new BarcodeBlock(text, BarcodeType.Gs1_128);
            return $"{Math.Round(block.SizeIn(1000).Width)} {Math.Ceiling(PdfUnit.Mm(0.25) * block.Bars.Width)}";
        }
        string page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "guide", "barcodes.md"));
        foreach (var (name, text) in new[] { ("the number of a pallet", Pallet), ("a product with a date and a lot of 5 characters", "(01)09521234000129(17)271231(10)A1234") })
        {
            string[] widths = Widths(text).Split(' ');
            True(Regex.IsMatch(page, $@"\| GS1-128, {name} \| {widths[0]} points \(\d+ mm\) \| {widths[1]} points \|"), $"{name}: {string.Join(", ", widths)}");
        }
        double module = (PdfUnit.Mm(105) - 2 * PdfUnit.Mm(6)) / new BarcodeBlock(Trade, BarcodeType.Gs1_128).Bars.Width / PdfUnit.Mm(1);
        True(Math.Abs(module - 0.42) < 0.005, $"on a label of 105 mm: {module:0.000} mm");
    }

    // ---- GS1 QR Codes ---------------------------------------------------------------------------

    [Fact]
    public static void AGs1QrCodeSaysSoAndKeepsWhatItWasGiven()
    {
        // The mark 0101, seven letters in that way, and "%" as the separator between them.
        var (data, _) = QrText.Encode(Gs1Text.Read("(10)A(21)B", "text"), QrErrorCorrection.Medium, "text", gs1: true);
        string bits = string.Concat(data.Select(b => Convert.ToString(b, 2).PadLeft(8, '0')));
        True(bits.StartsWith("0101" + "0010" + "000000111", StringComparison.Ordinal), bits);
        string Two(char a, char b) => Convert.ToString("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:".IndexOf(a) * 45 + "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:".IndexOf(b), 2).PadLeft(11, '0');
        Equal(Two('1', '0') + Two('A', '%') + Two('2', '1'), bits[17..50]);
        // A real "%" is no separator: it is written as a byte.
        True(QrText.Parts("10A%B", 1, gs1: true).Any(part => part.Way != QrText.Parts("10AB", 1, gs1: true)[0].Way), "a part of another way");

        var block = new QrCodeBlock(Product, gs1: true);
        Equal((true, Product, "QR code: " + Product), (block.Gs1, block.Text, block.DescriptionIn("en-US")));
        block.ErrorCorrection = QrErrorCorrection.High;
        True(block.Gs1 && Same(block, new QrCodeBlock(Product, QrErrorCorrection.High, gs1: true)), "it stays a GS1 QR Code with another level");
        True(!Same(block, new QrCodeBlock(Product, QrErrorCorrection.High)), "and is another code than its plain text");
        True(!new QrCodeBlock(Product).Gs1, "plain");
    }

    private static bool Same(QrCodeBlock one, QrCodeBlock other) => one.Code.Size == other.Code.Size
        && Enumerable.Range(0, one.Code.Size * one.Code.Size).All(i => one.Code.IsDark(i % one.Code.Size, i / one.Code.Size) == other.Code.IsDark(i % one.Code.Size, i / one.Code.Size));

    /// <summary>The signatures of Preview 5 are there for programs that were built with it, and every way to write a call still has one meaning.</summary>
    [Fact]
    public static void ProgramsBuiltBeforeFindTheCallsTheyWereBuiltWith()
    {
        Type text = typeof(string), number = typeof(double?), place = typeof(double), level = typeof(QrErrorCorrection);
        foreach (var type in new[] { typeof(BlockContainer), typeof(TextFrame) }) True(type.GetMethod("AddQrCode", [text, number, text, level])?.ReturnType == typeof(QrCodeBlock), type.Name);
        True(typeof(PdfGraphics).GetMethod("DrawQrCode", [text, place, place, place, level]) != null, "DrawQrCode");
        True(typeof(QrCodeBlock).GetConstructor([text, level]) != null, "the constructor");

        var section = Sheet().AddSection();
        var frame = section.AddTextFrame(0, 0, 90);
        const QrErrorCorrection high = QrErrorCorrection.High;
        Func<string, double?, string?, QrErrorCorrection, QrCodeBlock> before = section.AddQrCode;
        QrCodeBlock[] plain = [section.AddQrCode("a"), section.AddQrCode("a", 80), section.AddQrCode("a", 80, "b"), section.AddQrCode("a", 80, "b", high), section.AddQrCode("a", errorCorrection: high), before("a", 80, "b", high),
            frame.AddQrCode("a"), frame.AddQrCode("a", 80, "b", high), new QrCodeBlock("a"), new QrCodeBlock("a", high)];
        True(plain.All(block => !block.Gs1), "plain");
        Equal("Medium Medium Medium High High High Medium High Medium High", string.Join(" ", plain.Select(block => block.ErrorCorrection)));
        QrCodeBlock[] trade = [section.AddQrCode(Product, gs1: true), section.AddQrCode(Product, 80, gs1: true), section.AddQrCode(Product, 80, "b", high, true), frame.AddQrCode(Product, 80, gs1: true), new QrCodeBlock(Product, gs1: true)];
        True(trade.All(block => block.Gs1), "GS1");
        var g = new PdfDocument().AddPage().Graphics;
        g.DrawQrCode("a", 0, 0, 90);
        g.DrawQrCode("a", 0, 0, 90, high);
        g.DrawQrCode(Product, 0, 0, 90, gs1: true);
    }

    // ---- GS1 content that was given as plain text -------------------------------------------------

    [Fact]
    public static void Gs1ContentGivenAsPlainTextIsListedOnce()
    {
        var doc = Sheet();
        var section = doc.AddSection();
        var inHeader = section.Header.AddQrCode(Product, 60);
        section.AddQrCode(Product, 60, gs1: true);
        section.AddPageBreak();
        section.AddParagraph("Two");
        doc.Render();
        var warning = Assert.Single(doc.Warnings);
        Equal((LayoutWarningKind.Gs1ContentAsText, 1, (object?)inHeader), (warning.Kind, warning.PageNumber, warning.Source));
        Equal($"Page 1: The QR code \"{Product}\" holds GS1 content as plain text, with its brackets, which scanners in shops, warehouses and pharmacies do not understand. Give gs1: true for a GS1 QR Code.", warning.Message);

        var pdf = new PdfDocument();
        pdf.AddPage();
        var g = pdf.AddPage().Graphics;
        g.DrawQrCode(Product, 0, 0, 90, gs1: true);
        Equal(0, pdf.Warnings.Count);
        g.DrawQrCode(Product, 0, 0, 90);
        Equal(warning.Message.Replace("Page 1", "Page 2"), pdf.Warnings.Single().Message);
        Equal((PdfWarningKind.Gs1ContentAsText, false), (pdf.Warnings[0].Kind, pdf.Warnings[0].IsRepair));
        for (int i = 0; i < 150; i++) g.DrawQrCode($"(10)LOT{i}(21)5", 0, 0, 90);
        Equal(101, pdf.Warnings.Count);
        Equal("More than 100 codes of this document hold GS1 content as plain text. The first 100 are listed, and the others are not.", pdf.Warnings[^1].Message);
    }

    /// <summary>The number of a product or a pallet is enough, or two others. What is wrong with the rest is said when the code is made as one of GS1.</summary>
    [Theory]
    [InlineData("(01)09521234000129")]
    [InlineData("(00)395212340000004173")]
    [InlineData("(01)09521234000129(17)271231(10)A1234")]
    [InlineData("(01)09521234000129(10)")]
    [InlineData("(01)09521234000129(17)271399")]
    [InlineData("(10)A1234(21)5(XX)5")]
    [InlineData("(713)555-1234(10)A")]
    public static void ACodeThatBeginsAsGs1ContentDoesIsListed(string text)
    {
        var doc = Sheet();
        var section = doc.AddSection();
        var plain = section.AddBarcode(text, showText: false);
        var (qr, matrix) = (section.AddQrCode(text), section.AddDataMatrix(text));
        section.AddBarcode(Product, BarcodeType.Gs1_128);
        var pdf = doc.Render();
        var all = doc.Warnings.Where(warning => warning.Kind != LayoutWarningKind.BarcodeTooSmall).ToList();
        Assert.Equal<object?>([plain, qr, matrix], all.Select(warning => warning.Source));
        var warning = all[0];
        Equal((LayoutWarningKind.Gs1ContentAsText, 1, (object?)plain), (warning.Kind, warning.PageNumber, warning.Source));
        Equal($"Page 1: The barcode \"{text}\" holds GS1 content as plain text, with its brackets, which scanners in shops, warehouses and pharmacies do not understand. Use BarcodeType.Gs1_128 for a GS1-128.", warning.Message);
        pdf.Pages[0].Graphics.DrawBarcode(Product, BarcodeType.Gs1_128, 0, 0, 500, 100);
        Equal(0, pdf.Warnings.Count);
        pdf.Pages[0].Graphics.DrawBarcode(text, BarcodeType.Code128, 0, 0, 500, 100);
        Equal((PdfWarningKind.Gs1ContentAsText, warning.Message), (pdf.Warnings.Single().Kind, pdf.Warnings[0].Message));
    }

    [Theory]
    [InlineData("(A) 12")]
    [InlineData("(713)555-0123")]                 // telephone numbers, each a right value for an identifier that GS1 has
    [InlineData("(425)5551234")]
    [InlineData("(240)5551234")]
    [InlineData("(240)12-A")]
    [InlineData("(10)A1234")]
    [InlineData("(10)A(10)B")]
    [InlineData("(10)A(XX)5")]
    [InlineData("(01) Bracket, steel")]
    [InlineData("(0800) 555 0100")]
    [InlineData("(20)2027")]
    [InlineData("(1) First (2) Second")]
    [InlineData("(01)09521234000128")]            // a wrong check digit: the number of something else
    [InlineData("(01)09521234000129 ")]
    [InlineData("Lot (10)A1234")]
    [InlineData("(10)A1234 (21)B")]
    [InlineData("(a+b)")]
    [InlineData("()")]
    [InlineData("(")]
    [InlineData("(10)")]
    [InlineData("0109521234000129")]
    [InlineData("https://example.com/01/09521234000129")]
    public static void OrdinaryTextWithBracketsGivesNoWarning(string text)
    {
        var doc = Sheet();
        var section = doc.AddSection();
        section.AddQrCode(text);
        section.AddBarcode(text, showText: false);
        section.AddDataMatrix(text);
        var pdf = doc.Render();
        pdf.Pages[0].Graphics.DrawQrCode(text, 0, 0, 100);
        pdf.Pages[0].Graphics.DrawDataMatrix(text, 0, 0, 100);
        pdf.Pages[0].Graphics.DrawBarcode(text, BarcodeType.Code128, 0, 0, 550, 100);
        Equal((0, 0), (doc.Warnings.Count, pdf.Warnings.Count), $"warnings of {text};");
    }

    // ---- in a document ----------------------------------------------------------------------------

    /// <summary>Beside Markdown, in columns, boxes, cells, a header and a frame; as PDF/A and PDF/UA, in the layout report and as RTF.</summary>
    [Fact]
    public static void Gs1CodesStandWhereverOthersDo()
    {
        var doc = new Document { Title = "Labels", Language = "en", PdfA = PdfALevel.A2u, PdfUA = PdfUALevel.UA1, PageSetup = new PageSetup { Size = PageSize.A4 } };
        var section = doc.AddSection();
        section.Header.AddQrCode(Product, 50, "Product", gs1: true);
        section.AddMarkdown("**Goods** for the *north* store:\n\n- 40 boxes");
        section.AddBarcode(Trade, BarcodeType.Gs1_128, altText: "Product and best before");
        var columns = section.AddColumns(2);
        columns.AddParagraph("In columns");
        columns.AddQrCode("(01)09521234000129(10)A1234", gs1: true);
        var table = section.AddTable();
        table.AddColumn(60);
        table.AddColumn();
        var row = table.AddRow();
        row[0].AddQrCode(Product, gs1: true);
        row[1].AddBarcode(Pallet, BarcodeType.Gs1_128, height: 60);
        section.AddTextFrame(400, 700, 100).AddQrCode(Product, gs1: true);
        var pdf = RoundTrip(doc.Render());
        Equal("", string.Join("\n", doc.Warnings.Select(warning => warning.Message)));
        Equal(1, pdf.Pages.Count);
        Equal(6, PageContent.Of(pdf.Pages[0]).Fills.Count(fill => fill.Color == PdfColor.White), "codes;");
        var boxes = doc.GetLayout().Boxes;
        Equal((2, 1), (boxes.Count(box => box.Kind == "QrCodeBlock"), boxes.Count(box => box.Kind == "BarcodeBlock")), "in the layout report, where a table is one part;");
        string rtf = doc.ToRtf();
        Equal(6, Regex.Count(rtf, @"\\pngblip"), "pictures in the RTF;");
        True(rtf.Contains(Pallet, StringComparison.Ordinal) && rtf.Contains(Trade, StringComparison.Ordinal), "the numbers beneath");
    }

    // ---- time and threads -------------------------------------------------------------------------

    [Fact]
    public static async Task ManyAndHugeTextsTakeLittleAndThreadsShareABlock()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 20_000; i++) Gs1Text.Read("(01)09521234000129(17)271231(10)A1234", "text");
        foreach (string huge in new[] { new string('(', 50_000_000), "(10)" + new string('A', 50_000_000), "(10)" + new string('(', 50_000_000) })
        {
            True(!Gs1Text.IsContent(huge), "content");
            Assert.Throws<ArgumentException>(() => new BarcodeBlock(huge, BarcodeType.Gs1_128));
            True(Assert.Throws<ArgumentException>(() => new QrCodeBlock(huge, gs1: true)).Message.Length < 400, "a short message");
        }
        InTime(watch.Elapsed.TotalSeconds < 5, $"it took {watch.Elapsed.TotalSeconds:0.0} seconds");

        var shared = new BarcodeBlock(Trade, BarcodeType.Gs1_128);
        string Made()
        {
            var doc = Sheet();
            var section = doc.AddSection();
            section.Add(shared);
            section.AddQrCode(Product, gs1: true);
            section.AddQrCode(Product);
            return ContentOf(PdfDocument.Open(doc.ToArray()).Pages[0]) + doc.Warnings.Single().Message;
        }
        string alone = Made();
        foreach (string one in await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(Made)))) Equal(alone, one);
    }
}

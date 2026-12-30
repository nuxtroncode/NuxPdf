using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>Payment codes for transfers in euro (NUXPDF-250). The account numbers and references are published examples.</summary>
public static class PaymentCodeTests
{
    private const string Name = "Example Cycles GmbH", Iban = "DE89370400440532013000";

    [Fact]
    public static void ASepaCodeHasALineForEachPartAndNothingAfterTheLast()
    {
        Equal("BCD\n002\n1\nSCT\n\nExample Cycles GmbH\nDE89370400440532013000\nEUR1249.50\n\n\nInvoice 2027-0042", PaymentCode.Sepa(Name, "de89 3704 0044 0532 0130 00", 1249.5m, "Invoice 2027-0042"));
        Equal("BCD\n002\n1\nSCT\nCOBADEFFXXX\nExample Cycles GmbH\nDE89370400440532013000\nEUR0.01\n\nRF18539007547034", PaymentCode.Sepa($" {Name} ", Iban, 0.01m, reference: "RF18 5390 0754 7034", bic: "cobadeffxxx"));
        Equal("BCD\n002\n1\nSCT\n\nExample Cycles GmbH\nDE89370400440532013000\nEUR999999999.99", PaymentCode.Sepa(Name, Iban, 999999999.99m));
        Equal("BCD\n002\n1\nSCT\n\nExample Cycles GmbH\nDE89370400440532013000", PaymentCode.Sepa(Name, Iban, null, message: " "));
        Equal("BCD\n002\n1\nSCT\n\nExample Cycles GmbH\nDE89370400440532013000\n\n\n\nInvoice 1", PaymentCode.Sepa(Name, Iban, null, "Invoice 1"));
    }

    [Fact]
    public static void TheAmountIsTheSameInEveryCulture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in new[] { "de-DE", "fa-IR", "ar-SA", "sv-SE" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                True(PaymentCode.Sepa(Name, Iban, 1249.500m).EndsWith("\nEUR1249.50", StringComparison.Ordinal), culture);
                Equal("RF18539007547034", PaymentCode.CreditorReference("539007547034"), culture);
            }
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    /// <summary>The first is a published example, and the others were worked out with whole numbers in another program.</summary>
    [Theory]
    [InlineData("539007547034", "RF18539007547034")]
    [InlineData("5390 0754 7034", "RF18539007547034")]
    [InlineData("inv2027a", "RF54INV2027A")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzz", "RF09ZZZZZZZZZZZZZZZZZZZZZ")]
    [InlineData("0", "RF040")]
    public static void ACreditorReferenceHasTheRightCheckDigits(string number, string expected)
    {
        Equal(expected, PaymentCode.CreditorReference(number));
        // What is made is taken.
        True(PaymentCode.Sepa(Name, Iban, 1, reference: expected).EndsWith(expected, StringComparison.Ordinal), "the reference in the code");
    }

    [Theory]
    [InlineData("DE89370400440532013000")]
    [InlineData("DE71110220330123456789")]
    [InlineData("CH5204835012345671000")]
    [InlineData("GB82 WEST 1234 5698 7654 32")]
    [InlineData("FR14 2004 1010 0505 0001 3M02 606")]
    [InlineData("MT84MALT011000012345MTLCAST001S")]
    [InlineData("NO93 8601 1117 947")]
    public static void AnIbanIsTakenAndEachWrongDigitIsNoticed(string iban)
    {
        string solid = iban.Replace(" ", "");
        True(PaymentCode.Sepa(Name, iban, 1).Contains($"\n{solid}\n"), "the account");
        for (int i = 0; i < solid.Length; i++)
            if (char.IsAsciiDigit(solid[i]))
                Throws<ArgumentException>(() => PaymentCode.Sepa(Name, solid[..i] + (char)('0' + (solid[i] - '0' + 1) % 10) + solid[(i + 1)..], 1));
        for (int i = 0; i + 1 < solid.Length; i++)
            if (solid[i] != solid[i + 1])
                Throws<ArgumentException>(() => PaymentCode.Sepa(Name, solid[..i] + solid[i + 1] + solid[i] + solid[(i + 2)..], 1));
    }

    /// <summary>The countries whose banks take part in SEPA, and an account in each: published examples, and the check digits of this test where one has none.</summary>
    [Fact]
    public static void AnIbanHasTheLengthOfItsCountryAndTheCountryIsInSepa()
    {
        const string lengths = "AD24 AL28 AT20 BE16 BG22 CH21 CY28 CZ24 DE22 DK18 EE20 ES24 FI18 FR27 GB22 GI23 GR27 HR21 HU28 IE22 IS26 IT27 LI21 LT20 LU20 LV21 MC27 MD24 ME22 MK19 MT31 NL18 NO15 PL28 PT25 RO24 RS22 SE24 SI19 SK24 SM27 VA22";
        // Made without the program that is tested: the number is read as a whole.
        static string Made(string country, int length)
        {
            string account = new string('0', length - 5) + "7";
            var number = System.Numerics.BigInteger.Parse(string.Concat((account + country + "00").Select(c => char.IsAsciiDigit(c) ? c.ToString() : (c - 'A' + 10).ToString(CultureInfo.InvariantCulture))), CultureInfo.InvariantCulture);
            return country + (98 - (int)(number % 97)).ToString("00", CultureInfo.InvariantCulture) + account;
        }
        var sepa = lengths.Split(' ').ToDictionary(one => one[..2], one => int.Parse(one[2..], CultureInfo.InvariantCulture));
        Equal(42, sepa.Count);
        for (char a = 'A'; a <= 'Z'; a++)
            for (char b = 'A'; b <= 'Z'; b++)
            {
                string country = $"{a}{b}";
                if (!sepa.TryGetValue(country, out int length)) { Throws<ArgumentException>(() => PaymentCode.Sepa(Name, Made(country, 22), 1)); continue; }
                True(PaymentCode.Sepa(Name, Made(country, length), 1).Contains(Made(country, length)), country);
                foreach (int other in new[] { length - 1, length + 1 }.Where(other => other >= 15))
                    True(Assert.Throws<ArgumentException>(() => PaymentCode.Sepa(Name, Made(country, other), 1)).Message.Contains($"starts with {country} has {length}."), $"{country} with {other}");
            }
        foreach (string example in new[] { "AT611904300234573201", "BE68539007547034", "BG80BNBG96611020345678", "CZ6508000000192000145399", "DK5000400440116243", "ES9121000418450200051332", "GR1601101250000000012300695", "IT60X0542811101000000123456", "NL91ABNA0417164300", "PL27114020040000300201355387", "SE3550000000054910000003" })
            True(PaymentCode.Sepa(Name, example, 1).Contains(example), example);
    }

    /// <summary>A QR-IBAN takes Swiss francs alone. It is known by the number of its bank, from 30000 to 31999, in Switzerland and Liechtenstein only.</summary>
    [Theory]
    [InlineData("CH", 29999, false)]
    [InlineData("CH", 30000, true)]
    [InlineData("LI", 31999, true)]
    [InlineData("LI", 32000, false)]
    [InlineData("HR", 30000, false)]
    public static void AQrIbanIsRefusedAsItIsNotForEuro(string country, int bank, bool refused)
    {
        var said = Enumerable.Range(2, 97).Select(check => $"{country}{check:00}{bank}000000000012").Select(iban =>
        {
            try { PaymentCode.Sepa(Name, iban, 1); return (Iban: iban, Message: ""); }
            catch (ArgumentException error) { return (Iban: iban, error.Message); }
        }).Single(one => !one.Message.Contains("do not match the rest"));
        Equal(refused ? $"\"{said.Iban}\" is a QR-IBAN, which takes payments in Swiss francs alone, and a SEPA code is for euro. Give the ordinary IBAN of the account. (Parameter 'iban')" : "", said.Message);
    }

    /// <summary>Check digits of 97 more or less leave the same rest, and are never right. So it is with those of a reference.</summary>
    [Fact]
    public static void CheckDigitsAreFrom02To98()
    {
        int tried = 0;
        for (int i = 0; i < 1000; i++)
        {
            string account = i.ToString("000000000000000000", CultureInfo.InvariantCulture), number = i.ToString("0000", CultureInfo.InvariantCulture);
            string right = PaymentCode.CreditorReference(number);
            string iban = Enumerable.Range(0, 100).Select(digits => $"DE{digits:00}{account}").Where(one => { try { PaymentCode.Sepa(Name, one, 1); return true; } catch (ArgumentException) { return false; } }).Single();
            foreach (string made in new[] { right, iban })
            {
                int digits = int.Parse(made.AsSpan(2, 2), CultureInfo.InvariantCulture), other = digits <= 2 ? digits + 97 : digits - 97;
                True(digits is >= 2 and <= 98, made);
                if (other is < 0 or > 99) continue;
                tried++;
                string wrong = made[..2] + other.ToString("00", CultureInfo.InvariantCulture) + made[4..];
                True(Assert.Throws<ArgumentException>(() => made == iban ? PaymentCode.Sepa(Name, wrong, 1) : PaymentCode.Sepa(Name, Iban, 1, reference: wrong)).Message.Contains("do not match the rest"), wrong);
            }
        }
        True(tried > 20, "check digits that have another with the same rest");
    }

    [Fact]
    public static void WhatNobodySeesIsRefusedInEachText()
    {
        foreach (var (hidden, code) in new[] { ("\u200B", "200B"), ("\u202E", "202E"), ("\u202A", "202A"), ("\uFEFF", "FEFF"), ("\u00AD", "00AD"), ("\u2060", "2060"), ("\uFE0F", "FE0F"), ("\u3164", "3164"), ("\uE000", "E000"), ("\U000E0041", "E0041") })
        {
            void Hidden(string parameter, string what, int at, Action make)
            {
                var error = Assert.Throws<ArgumentException>(make);
                Equal((parameter, $"{what} has an invisible character (U+{code}) at index {at}, which often comes along when a text is copied. Leave it out. (Parameter '{parameter}')"), (error.ParamName, error.Message));
            }
            Hidden("name", "The name", 7, () => PaymentCode.Sepa($"Example{hidden} Cycles", Iban, 1));
            Hidden("message", "The message", 0, () => PaymentCode.Sepa(Name, Iban, 1, hidden + "Invoice"));
            Hidden("iban", "The IBAN", 22, () => PaymentCode.Sepa(Name, Iban + hidden, 1));
            Hidden("reference", "The reference", 4, () => PaymentCode.Sepa(Name, Iban, 1, reference: $"RF18{hidden}539007547034"));
            Hidden("bic", "The BIC", 8, () => PaymentCode.Sepa(Name, Iban, 1, bic: "COBADEFF" + hidden));
            Hidden("number", "The number", 1, () => PaymentCode.CreditorReference($"2{hidden}7"));
        }
        foreach (string damaged in new[] { "a\uD83D", "a\uDEB2b", "a\uFFFDb" })
            foreach (var (parameter, make) in new (string, Action)[] { ("name", () => PaymentCode.Sepa(damaged, Iban, 1)), ("message", () => PaymentCode.Sepa(Name, Iban, 1, damaged)) })
                Equal($"The {parameter} has a damaged character at index 1: half of one, or the sign \uFFFD for one that was lost. Was the text cut there, or read with the wrong encoding? (Parameter '{parameter}')", Assert.Throws<ArgumentException>(make).Message);
    }

    /// <summary>Names as they are written in the languages of the countries of SEPA, also with the accents as characters of their own.</summary>
    [Fact]
    public static void NamesInEveryLanguageOfSepaAreTaken()
    {
        foreach (string name in new[]
                 {
                     "Çelësi Shpk", "Müller & Söhne GmbH", "Größe – „Mühle“", "Велосипеди Щастие ЕООД", "Forn Paral·lel, S.L.", "Željko Đurić d.o.o.", "Příliš žluťoučký kůň s.r.o.", "Smørrebrød Ærø A/S", "Fietsen ’t Hoekje België",
                     "Õunapuu Jäätis OÜ", "Pyörä Åkerlund Oy", "L’Œuvre à Noël – Garçon", "Ποδήλατα Αθήνα Α.Ε.", "Árvíztűrő Tükörfúrógép Kft.", "Þórður Æðarsson ehf.", "Ó Súilleabháin Teo.", "Perché Città S.r.l.", "Šķūņu Ģērbtuve SIA",
                     "Ąžuolų Šėlsmas UAB", "Ħobż u Żejt Ġdid Ltd", "Велосипеди Ќерка ДООЕЛ", "Бицикли Љубав Ђорђевић Џеп", "Sykkel Blåbærøy AS", "Zażółć Gęślą Jaźń Sp. z o.o.", "Pão & Coração, Lda.", "Știință și Țară S.R.L.", "Chasa Üsché", "Ľúbivé Kŕdle s.r.o.",
                     "Čebelica Šiška d.o.o.", "Niño y Cigüeña, S.A.", "Räksmörgås AB", "Llŷn Ŵy Cyf.", "Cafe\u0301 Mu\u0308ller", "№ 5 €", "A\u00A0B\u202FC", "I ♥ 🚲",
                 })
        {
            string text = PaymentCode.Sepa(name, Iban, 1, name);
            Equal((name, name), (text.Split('\n')[5], text.Split('\n')[10]));
            Equal(text, new QrCodeBlock(text).Text);
        }
    }

    /// <summary>Everything that is refused, with the whole message: it is what a developer, or an assistant, has to go on.</summary>
    [Fact]
    public static void WhatIsWrongIsRefusedWithWhatToDo()
    {
        void Refused(string parameter, string message, Action make)
        {
            var error = Assert.ThrowsAny<ArgumentException>(make);
            Equal(parameter, error.ParamName, message);
            Equal(message, error.Message.Replace($" (Parameter '{parameter}')", "").ReplaceLineEndings("\n").Split("\nActual value")[0]);
        }
        string x71 = new('x', 71), ue = new('ü', 140);
        Refused("name", "The name is empty, and the payment code needs it.", () => PaymentCode.Sepa(" ", Iban, 1));
        Refused("name", $"The name \"{new string('x', 60)}...\" has 71 characters, and a payment code has room for 70.", () => PaymentCode.Sepa(x71, Iban, 1));
        Refused("name", "The name \"Example Cycles\" has a line break, a tab or another control character. Write it on one line.", () => PaymentCode.Sepa("Example\nCycles", Iban, 1));
        Refused("message", "The message \"a b\" has a line break, a tab or another control character. Write it on one line.", () => PaymentCode.Sepa(Name, Iban, 1, "a\u2028b"));
        Refused("message", $"The message \"{new string('x', 60)}...\" has 141 characters, and a payment code has room for 140.", () => PaymentCode.Sepa(Name, Iban, 1, x71 + x71[1..]));
        Refused("iban", "\"DE89\" is no IBAN: that is two letters, two check digits and the account, 15 to 34 letters and digits together.", () => PaymentCode.Sepa(Name, "DE89", 1));
        Refused("iban", "\"DE89-3704-0044-0532-0130-00\" is no IBAN: that is two letters, two check digits and the account, 15 to 34 letters and digits together.", () => PaymentCode.Sepa(Name, "DE89-3704-0044-0532-0130-00", 1));
        Refused("iban", "The check digits of the IBAN \"DE89370400440532013001\" do not match the rest, so a letter or a digit in it is wrong. Copy it again from the bank.", () => PaymentCode.Sepa(Name, "DE89 3704 0044 0532 0130 01", 1));
        Refused("iban", "The IBAN \"DE5137040044053201300\" has 21 letters and digits, and one that starts with DE has 22. Copy it again from the bank.", () => PaymentCode.Sepa(Name, "DE5137040044053201300", 1));
        Refused("iban", "The IBAN \"TR330006100519786457841326\" starts with TR, and that is no country of SEPA, so no bank could make the transfer that the code asks for. Give an account in a SEPA country, or make no code and write the details of the bank on the invoice.", () => PaymentCode.Sepa(Name, "TR33 0006 1005 1978 6457 8413 26", 1));
        Throws<ArgumentException>(() => PaymentCode.Sepa(Name, "ZZ33123456789012345", 1));
        foreach (decimal amount in new[] { 0m, -5m, 0.009m, 1000000000m, decimal.MinValue })
            Refused("amount", "A payment code holds an amount from 0.01 to 999,999,999.99. Give null to let the payer fill it in, and make no code for a credit note.", () => PaymentCode.Sepa(Name, Iban, amount));
        Refused("amount", "The amount 10.005 has more than two decimals. Round it as the total on the invoice is rounded: decimal.Round(total, 2, MidpointRounding.AwayFromZero).", () => PaymentCode.Sepa(Name, Iban, 10.005m));
        Refused("reference", "\"2027-0042\" is no creditor reference, which starts with RF and has 5 to 25 letters and digits. PaymentCode.CreditorReference(\"your number\") makes one.", () => PaymentCode.Sepa(Name, Iban, 1, reference: "2027-0042"));
        Refused("reference", "The check digits of the reference \"RF19539007547034\" do not match the rest. PaymentCode.CreditorReference(\"539007547034\") makes it with the right ones.", () => PaymentCode.Sepa(Name, Iban, 1, reference: "RF19539007547034"));
        Refused("message", "A SEPA code holds a message or a reference, not both. Leave one of them out.", () => PaymentCode.Sepa(Name, Iban, 1, "Invoice 1", "RF18539007547034"));
        foreach (string bic in new[] { "", "COBADEF", "C0BADEFF", "COBADEFF-XX" })
            Refused("bic", $"\"{bic}\" is no BIC, which has 8 or 11 letters and digits. Leave it out inside the European Economic Area.", () => PaymentCode.Sepa(Name, Iban, 1, bic: bic));
        Refused("message", "The SEPA code would hold 400 bytes, and the guideline allows 331. Letters such as ü take two bytes: shorten the message or the name.", () => PaymentCode.Sepa(x71[1..], Iban, 12.34m, ue));
        Refused("number", "\"2027-0042\" cannot become a creditor reference: give 1 to 21 letters A to Z and digits, without other signs.", () => PaymentCode.CreditorReference("2027-0042"));
        Refused("number", "\"\" cannot become a creditor reference: give 1 to 21 letters A to Z and digits, without other signs.", () => PaymentCode.CreditorReference(" "));
        Equal("name", Assert.Throws<ArgumentNullException>(() => PaymentCode.Sepa(null!, Iban, 1)).ParamName);
        Equal("iban", Assert.Throws<ArgumentNullException>(() => PaymentCode.Sepa(Name, null!, 1)).ParamName);
        Equal("number", Assert.Throws<ArgumentNullException>(() => PaymentCode.CreditorReference(null!)).ParamName);
    }

    /// <summary>The longest text that is allowed fits the largest code that is allowed, version 13 with the usual error correction.</summary>
    [Fact]
    public static void TheLongestCodeHasTheVersionThatTheGuidelineAllows()
    {
        string fits = PaymentCode.Sepa(new string('x', 70), Iban, 999999999.99m, new string('ü', 96) + "x", bic: "COBADEFFXXX");
        Equal(331, System.Text.Encoding.UTF8.GetByteCount(fits));
        Equal(13, new QrCodeBlock(fits).Code.Version, "the version of the code");
        Throws<ArgumentException>(() => PaymentCode.Sepa(new string('x', 70), Iban, 999999999.99m, new string('ü', 96) + "xx", bic: "COBADEFFXXX"));
    }

    private static readonly Lazy<(List<string> Texts, List<CodeReader.Code?> Read, List<string?> ReadWithZBar)> Scanned = new(() =>
    {
        var random = new Random(250);
        string[] words = ["Müller", "Räder", "Żółć", "Señor", "Example", "GmbH", "&", "Co.", "Ελλάδα", "Søn", "№ 5", "€", "2027-0042", "\"Mill\""];
        string Words(int most)
        {
            string text = string.Join(' ', Enumerable.Range(0, random.Next(1, 12)).Select(_ => words[random.Next(words.Length)]));
            return (text.Length > most ? text[..most] : text).Trim();
        }
        var texts = new List<string>();
        while (texts.Count < 100)
        {
            bool reference = random.Next(3) == 0;
            texts.Add(PaymentCode.Sepa(Words(70), Iban, random.Next(5) == 0 ? null : random.Next(1, int.MaxValue) / 100m, reference || random.Next(4) == 0 ? null : Words(60),
                reference ? PaymentCode.CreditorReference(random.Next().ToString(CultureInfo.InvariantCulture)) : null, random.Next(2) == 0 ? "COBADEFF" : null));
        }
        // In a document as an invoice has it: in a box, beside its facts.
        var doc = new Document { Title = "Codes", Language = "en-GB", PdfUA = PdfUALevel.UA1, PdfA = PdfALevel.A2u, PageSetup = new PageSetup { Size = PageSize.A4 } };
        var section = doc.AddSection();
        for (int i = 0; i < texts.Count; i++)
        {
            if (i > 0) section.AddPageBreak();
            section.AddQrCode(texts[i], altText: "QR code for the bank transfer");
        }
        var pdf = doc.Render();
        Equal(0, doc.Warnings.Count, "warnings;");
        Equal(texts.Count, pdf.Pages.Count, "a page for each code");
        byte[] file = TestOutput.Record(pdf.ToArray());
        var pictures = new List<byte[]>();
        var read = CodeReader.Read(pdf.Pages.Select((_, i) => new CodeReader.Place(file, i + 1, Dpi: 150)).ToList(), pictures);
        return (texts, read, CodeReader.ReadWithZBar(pictures));
    });

    [Fact]
    public static void EveryCodeIsReadByZXing()
    {
        var (texts, read, _) = Scanned.Value;
        for (int i = 0; i < texts.Count; i++) Equal((texts[i], 0), (read[i]?.Text, read[i]?.Corrected ?? -1), $"code {i + 1};");
    }

    [Fact]
    public static void EveryCodeIsReadByZBar()
    {
        var (texts, _, read) = Scanned.Value;
        for (int i = 0; i < texts.Count; i++) Equal(texts[i], read[i], $"code {i + 1};");
    }

    [Fact]
    public static void EveryCallThatTakesTheTextOfACodeTakesIt()
    {
        string text = PaymentCode.Sepa(Name, Iban, 1249.50m, "Invoice 2027-0042");
        var doc = new Document { PageSetup = new PageSetup { Size = PageSize.A4 } };
        var section = doc.AddSection();
        var table = section.AddTable();
        table.AddColumn();
        table.AddRow()[0].AddQrCode(text);
        section.Footer.AddQrCode(text);
        section.AddTextFrame(PdfUnit.Mm(20), PdfUnit.Mm(100), PdfUnit.Mm(50)).AddQrCode(text);
        var pdf = doc.Render();
        pdf.Pages[0].Graphics.DrawQrCode(text, 300, 300, 120);
        Equal(0, doc.Warnings.Count, "warnings;");
        Equal(4, PageContent.Of(RoundTrip(pdf).Pages.Single()).Fills.Count(fill => fill.Color == PdfColor.White), "the light squares of the codes");
    }
}

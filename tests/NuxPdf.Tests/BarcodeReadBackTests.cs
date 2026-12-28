using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>Code 128, EAN-13 and UPC-A read back by programs that share no code with NuxPdf (NUXPDF-188): see <see cref="CodeReader"/>.</summary>
public static class BarcodeReadBackTests
{
    /// <summary>A number with its check digit, worked out here once more.</summary>
    private static string Product(Random random, int count)
    {
        string digits = string.Concat(Enumerable.Range(0, count - 1).Select(_ => (char)('0' + random.Next(10))));
        int sum = digits.Select((digit, i) => (digit - '0') * ((count - 1 - i) % 2 == 1 ? 3 : 1)).Sum();
        return digits + ((10 - sum % 10) % 10).ToString(CultureInfo.InvariantCulture);
    }

    private static readonly Lazy<(List<(string Value, BarcodeType Type)> Codes, List<CodeReader.Code?> Read, List<byte[]> Pictures)> Many = new(() =>
    {
        var random = new Random(128);
        var codes = new List<(string Value, BarcodeType Type)> { ("DN-2027-00410", BarcodeType.Code128), ("a", BarcodeType.Code128), ("4006381333931", BarcodeType.Ean13), ("036000291452", BarcodeType.UpcA) };
        // Every ASCII character, in all three sets.
        for (int c = 0; c < 128; c += 8) codes.Add((string.Concat(Enumerable.Range(c, 8).Select(i => (char)i)), BarcodeType.Code128));
        string[] kinds = ["0123456789", "ABCDEFGHIJKLMNOPQRSTUVWXYZ-./ ", "abcxyz{}~", "\t\n\r\u001d"];
        while (codes.Count < 120)
            codes.Add((string.Concat(Enumerable.Range(0, random.Next(1, 5)).Select(_ => kinds[random.Next(kinds.Length)]).SelectMany(kind => Enumerable.Range(0, random.Next(1, 7)).Select(_ => kind[random.Next(kind.Length)]))), BarcodeType.Code128));
        // Every first digit of an EAN, which has no bars of its own.
        for (int i = 0; i < 60; i++) codes.Add((i < 40 ? Product(random, 13) : Product(random, 12), i < 40 ? BarcodeType.Ean13 : BarcodeType.UpcA));
        Equal(10, codes.Where(code => code.Type == BarcodeType.Ean13).Select(code => code.Value[0]).Distinct().Count(), "first digits;");

        var pdf = new PdfDocument();
        foreach (var (value, type) in codes)
        {
            double width = 1.5 * new BarcodeBlock(value, type).Bars.Width;
            pdf.AddPage(new PageSize(width, 80)).Graphics.DrawBarcode(value, type, 0, 0, width, 80);
        }
        Equal(0, pdf.Warnings.Count, "warnings;");
        byte[] file = TestOutput.Record(pdf.ToArray());
        var pictures = new List<byte[]>();
        return (codes, CodeReader.Read(codes.Select((_, i) => new CodeReader.Place(file, i + 1, Dpi: 144)).ToList(), pictures), pictures);
    });

    [Fact]
    public static void EveryKindIsReadAsItWasWritten()
    {
        var (codes, read, _) = Many.Value;
        for (int i = 0; i < codes.Count; i++)
        {
            var (value, type) = codes[i];
            // An EAN-13 that begins with 0 is a UPC-A, and has the same bars.
            bool upc = type == BarcodeType.UpcA || type == BarcodeType.Ean13 && value[0] == '0';
            Equal((type == BarcodeType.Code128 ? "CODE_128" : upc ? "UPC_A" : "EAN_13", type == BarcodeType.Ean13 && upc ? value[1..] : value), (read[i]?.Format, read[i]?.Text), $"code {i};");
        }
    }

    [Fact]
    public static void ZBarReadsTheSameBarcodes()
    {
        var (codes, _, pictures) = Many.Value;
        var read = CodeReader.ReadWithZBar(pictures);
        // It gives a UPC-A as the EAN-13 with a 0 before it.
        for (int i = 0; i < codes.Count; i++) Equal((codes[i].Type == BarcodeType.UpcA ? "0" : "") + codes[i].Value, read[i], $"code {i};");
    }

    /// <summary>In the text, cells, headers, frames and turned pages, with a password too, as a screen and as printers with 203 and 300 dots to the inch have them.</summary>
    [Fact]
    public static void BarcodesAreReadWhereverTheyStand()
    {
        var places = new List<CodeReader.Place>();
        var expected = new List<string>();
        void Look(byte[] file, string password, int page, IEnumerable<(string Value, PdfRect Area)> codes)
        {
            foreach (var (dots, smooth) in new[] { (203, false), (300, false), (200, true) })
                foreach (var (value, area) in codes)
                {
                    places.Add(new(file, page, area.X, area.Y, area.Width, area.Height, dots, smooth, password));
                    expected.Add(value);
                }
        }

        var doc = new Document { PageSetup = new PageSetup { Size = PageSize.A4 } };
        var section = doc.AddSection();
        section.Header.AddBarcode("HEAD-1");
        section.AddBarcode("DN-2027-00410").Alignment = TextAlignment.Center;
        var table = section.AddTable();
        table.AddColumn(170);
        table.AddColumn();
        for (int i = 0; i < 3; i++)
        {
            var row = table.AddRow();
            row.Background = i == 1 ? PdfColor.FromHex("#203040") : null;
            row[0].AddBarcode($"PART-{i:D3}");
            row[1].AddBarcode("4006381333931", BarcodeType.Ean13);
        }
        section.AddBarcode("036000291452", BarcodeType.UpcA, showText: false);
        section.AddTextFrame(330.3, 620.7, 200).AddBarcode("FRAME 7");
        var made = doc.Render();
        Equal(1, made.Pages.Count);
        Equal(0, doc.Warnings.Count);
        string[] values = ["HEAD-1", "DN-2027-00410", "PART-000", "4006381333931", "PART-001", "4006381333931", "PART-002", "4006381333931", "036000291452", "FRAME 7"];
        foreach (string password in new[] { "", "open" })
        {
            if (password.Length > 0) made.Security.Encrypt(password, "owner");
            byte[] file = TestOutput.Record(made.ToArray(), password.Length > 0 ? password : null);
            var white = PageContent.Of(PdfDocument.Open(file, password).Pages.Single()).Fills.Where(fill => fill.Color == PdfColor.White).Select(fill => fill.Area).ToList();
            Equal(values.Length, white.Count, "codes in the file;");
            Look(file, password, 1, values.Zip(white));
        }

        var drawn = new PdfDocument();
        var at = new PdfRect(11.13, 17.77, 160.1, 50);
        foreach (int turn in new[] { 0, 90, 180, 270 })
        {
            var page = drawn.AddPage(new PageSize(200, 100));
            page.Graphics.DrawRectangle(null, PdfColor.FromHex("#D04020"), 0, 0, 200, 100);
            page.Graphics.DrawBarcode($"TURN {turn}", BarcodeType.Code128, at.X, at.Y, at.Width, at.Height);
            page.Rotation = turn;
        }
        byte[] turned = TestOutput.Record(drawn.ToArray());
        for (int page = 1; page <= 4; page++) Look(turned, "", page, [($"TURN {(page - 1) * 90}", new PdfRect(0, 0, 0, 0))]);

        places.Add(new(QrCodeTests.PictureInRtf(doc.ToRtf(), out _)));
        expected.Add("HEAD-1");
        var read = CodeReader.Read(places);
        var wrong = expected.Select((value, i) => (value, read[i]?.Text, places[i].Dpi, places[i].Page)).Where(code => code.value != code.Text).ToList();
        True(wrong.Count == 0, $"{wrong.Count} of {expected.Count} codes were not read as they were written: {string.Join(", ", wrong.Take(5))}");
    }
}

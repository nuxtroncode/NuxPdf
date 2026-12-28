using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>QR codes read back by programs that share no code with NuxPdf (NUXPDF-188): see <see cref="CodeReader"/>.</summary>
public static class QrCodeReadBackTests
{
    /// <summary>A page for each text, with nothing but its code: four dots of the picture for each square.</summary>
    private static List<CodeReader.Place> Pages(IEnumerable<(string Text, QrErrorCorrection Level)> codes)
    {
        var pdf = new PdfDocument();
        foreach (var (text, level) in codes)
        {
            double width = 2 * (new QrCodeBlock(text, level).Code.Size + 8);
            pdf.AddPage(new PageSize(width, width)).Graphics.DrawQrCode(text, 0, 0, width, level);
        }
        Equal(0, pdf.Warnings.Count, "warnings;");
        byte[] file = TestOutput.Record(pdf.ToArray());
        return pdf.Pages.Select((_, i) => new CodeReader.Place(file, i + 1, Dpi: 144)).ToList();
    }

    private static void Same(IReadOnlyList<string> expected, IReadOnlyList<string?> read)
    {
        var wrong = expected.Zip(read).Where(pair => pair.First != pair.Second).ToList();
        True(wrong.Count == 0, $"{wrong.Count} of {expected.Count} codes were not read as they were written. The first: {wrong.FirstOrDefault()}");
    }

    /// <summary>All 160 kinds of code there are, each filled to its last byte, so that every place of the data and its correction is used.</summary>
    [Fact]
    public static void EveryVersionAndLevelIsRead()
    {
        var random = new Random(188);
        var codes = new List<(string Text, QrErrorCorrection Level)>();
        foreach (var level in Enum.GetValues<QrErrorCorrection>())
            for (int version = 1; version <= 40; version++)
            {
                // Small letters are written as bytes. Before them stand 4 bits, and their number in 8 or 16.
                int room = NuxPdf.Barcodes.QrCode.DataBytes(version, level) - (version < 10 ? 2 : 3);
                codes.Add((string.Concat(Enumerable.Range(0, room).Select(_ => (char)random.Next('a', 'z' + 1))), level));
                Equal(version, new QrCodeBlock(codes[^1].Text, level).Code.Version, "the version;");
            }
        var read = CodeReader.Read(Pages(codes));
        Same(codes.Select(code => code.Text).ToList(), read.Select(code => code?.Text).ToList());
        True(read.TrueForAll(code => code is { Format: "QR_CODE", Identifier: "]Q1" }), "ASCII has no mark for UTF-8");
        // A code that is wrong in a few squares is read all the same: its error correction hides that.
        Equal("", string.Join(", ", read.Select((code, i) => (code, i)).Where(one => one.code!.Corrected != 0).Select(one => $"{one.i % 40 + 1} {codes[one.i].Level}: {one.code!.Corrected}")), "codes with errors;");
    }

    private static readonly Lazy<(List<string> Texts, List<CodeReader.Code?> Read, List<byte[]> Pictures)> Mixed = new(() =>
    {
        var random = new Random(1881);
        string[] kinds = ["0123456789", "ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:", "abcxyz,;&=?\"'<>\n\t", "äöüÄÖÜßéñ€", "漢字日本語中文", "😀🎉👍", "ЖяΩλאبไ"];
        var texts = new List<string> { "https://example.com/orders/2027/00410", "Müller", "漢字", "😀", "é", "0", "\u00FF\u0100", "a\0b" };
        while (texts.Count < 200)
        {
            var text = new StringBuilder();
            for (int parts = random.Next(1, 8); parts > 0; parts--)
            {
                var runes = kinds[random.Next(kinds.Length)].EnumerateRunes().ToArray();
                for (int count = random.Next(1, 20); count > 0; count--) text.Append(runes[random.Next(runes.Length)].ToString());
            }
            texts.Add(text.ToString());
        }
        var pictures = new List<byte[]>();
        return (texts, CodeReader.Read(Pages(texts.Select((text, i) => (text, (QrErrorCorrection)(i % 4)))), pictures), pictures);
    });

    [Fact]
    public static void AnyTextIsReadAndOnlyTextBeyondAsciiSaysThatItIsUtf8()
    {
        var (texts, read, _) = Mixed.Value;
        Same(texts, read.Select(code => code?.Text).ToList());
        for (int i = 0; i < texts.Count; i++) Equal((Ascii.IsValid(texts[i]) ? "]Q1" : "]Q2", 0), (read[i]!.Identifier, read[i]!.Corrected), $"\"{texts[i]}\";");
    }

    [Fact]
    public static void ZBarReadsTheSame()
    {
        var (texts, _, pictures) = Mixed.Value;
        Same(texts, CodeReader.ReadWithZBar(pictures));
    }
    /// <summary>
    /// Codes in the places a program puts them, each read where it stands on the page: smoothed as on a screen, and in dots of black and
    /// white as printers with 203 and 300 dots to the inch have them.
    /// </summary>
    [Fact]
    public static void CodesAreReadWhereverTheyStand()
    {
        const string address = "https://example.com/orders/2027/";
        var places = new List<CodeReader.Place>();
        var expected = new List<string>();
        void Look(byte[] file, string password, string[] codes, List<(int Page, PdfRect Area)> squares)
        {
            TestOutput.Record(file, password.Length > 0 ? password : null);
            Equal(codes.Length, squares.Count, "codes in the file;");
            foreach (var (dots, smooth) in new[] { (203, false), (300, false), (150, true) })
                for (int i = 0; i < codes.Length; i++)
                {
                    var (page, area) = squares[i];
                    places.Add(new(file, page, area.X, area.Y, area.Width, area.Height, dots, smooth, password));
                    expected.Add(codes[i]);
                }
        }

        static List<(int, PdfRect)> WhiteIn(byte[] file, string password) =>
            PageContent.Of(PdfDocument.Open(file, password).Pages.Single()).Fills.Where(fill => fill.Color == PdfColor.White).Select(fill => (1, fill.Area)).ToList();

        var doc = new Document { Language = "de", PageSetup = new PageSetup { Size = PageSize.A4 } };
        var section = doc.AddSection();
        section.Header.AddQrCode("Kopfzeile");
        section.Footer.AddQrCode("Fußzeile", 40).Alignment = TextAlignment.Right;
        section.AddQrCode(address + "1");
        var table = section.AddTable();
        table.AddColumn(90);
        table.AddColumn();
        for (int i = 0; i < 4; i++)
        {
            var row = table.AddRow();
            // On a dark row too: the light border comes along.
            row.Background = i % 2 == 0 ? PdfColor.FromHex("#203040") : null;
            row[0].AddQrCode(address + "row/" + i);
            row[1].AddQrCode(address + "row/" + i, 77.7, errorCorrection: QrErrorCorrection.High).Alignment = TextAlignment.Center;
        }
        section.AddTextFrame(300.3, 20.7, 90).AddQrCode("In einem Rahmen");
        string[] codes = ["Kopfzeile", "Fußzeile", address + "1", .. Enumerable.Range(0, 4).SelectMany(i => new[] { address + "row/" + i, address + "row/" + i }), "In einem Rahmen"];
        var made = doc.Render();
        Equal(1, made.Pages.Count);
        Equal(0, doc.Warnings.Count);
        byte[] plain = made.ToArray();
        Look(plain, "", codes, WhiteIn(plain, ""));
        made.CompressObjects = !made.CompressObjects;
        made.Security.Encrypt("open", "owner");
        byte[] locked = made.ToArray();
        Look(locked, "open", codes, WhiteIn(locked, "open"));

        // Pages that are turned, and codes at places and of widths that fall between the dots.
        var drawn = new PdfDocument();
        var at = new List<(int, PdfRect)>();
        foreach (int turn in new[] { 0, 90, 180, 270 })
        {
            var page = drawn.AddPage(new PageSize(300, 200));
            page.Rotation = turn;
            page.Graphics.DrawRectangle(null, PdfColor.FromHex("#D04020"), 0, 0, 300, 300);
            page.Graphics.DrawQrCode(address + turn, 11.13 + turn / 100.0, 17.77, 66.6);
            at.Add((drawn.Pages.Count, new PdfRect(11.13 + turn / 100.0, 17.77, 66.6, 66.6)));
        }
        Look(drawn.ToArray(), "", [address + 0, address + 90, address + 180, address + 270], at);

        // The picture in an RTF file.
        places.Add(new(QrCodeTests.PictureInRtf(doc.ToRtf(), out _)));
        expected.Add("Kopfzeile");
        Same(expected, CodeReader.Read(places).Select(code => code?.Text).ToList());
    }
}

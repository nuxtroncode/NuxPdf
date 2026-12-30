using NuxPdf;
using NuxPdf.Barcodes;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>Data Matrix codes read back by ZXing and by dmtxread, two programs that share no code with NuxPdf or with each other (NUXPDF-251): see <see cref="CodeReader"/>.</summary>
public static class DataMatrixReadBackTests
{
    private const char Mark = Gs1Text.Separator;

    private sealed record Made(string Text, bool Gs1, bool Rectangular)
    {
        /// <summary>What a reader gives.</summary>
        public string Held => Gs1 ? Mark + Gs1Text.Read(Text, "text") : Text;
        public string Identifier => Gs1 ? "]d2" : Text.All(c => c < 256) ? "]d1" : "]d4";
    }

    /// <summary>A page for each code, at the usual size.</summary>
    private static byte[] Pages(IEnumerable<Made> codes)
    {
        var pdf = new PdfDocument();
        foreach (var (text, gs1, rectangular) in codes)
        {
            var (width, height) = new DataMatrixBlock(text, gs1, rectangular).SizeIn(10_000);
            pdf.AddPage(new PageSize(width + 6, height + 6)).Graphics.DrawDataMatrix(text, 3, 3, width, gs1, rectangular);
        }
        Equal(0, pdf.Warnings.Count, "warnings;");
        return TestOutput.Record(pdf.ToArray());
    }

    /// <summary>The dots of printers with 203, 300 and 600 to the inch, in black and white, and a screen, smoothed.</summary>
    private static readonly (int Dots, bool Smooth)[] Resolutions = [(203, false), (300, false), (600, false), (150, true)];

    private sealed record Batch(List<Made> Codes, List<CodeReader.Code?> Read, List<byte[]> Pictures);

    private static Batch ReadAt(List<Made> codes, params (int Dots, bool Smooth)[] at)
    {
        byte[] file = Pages(codes);
        var pictures = new List<byte[]>();
        var read = CodeReader.Read([.. at.SelectMany(one => codes.Select((_, i) => new CodeReader.Place(file, i + 1, Dpi: one.Dots, Smooth: one.Smooth)))], pictures);
        return new([.. at.SelectMany(_ => codes)], read, pictures);
    }

    // ---- every size -------------------------------------------------------------------------------

    /// <summary>Each of the 29 sizes, filled to its last byte, one byte short of that, and with bytes to fill it up.</summary>
    private static readonly Lazy<Batch> Sizes = new(() =>
    {
        var random = new Random(16022);
        var codes = new List<Made>();
        foreach (var size in DataMatrix.Sizes)
        {
            bool rectangular = size.Rows != size.Columns;
            int smaller = DataMatrix.Sizes.Where(other => other.Rows != other.Columns == rectangular && other.Data < size.Data).Select(other => other.Data).DefaultIfEmpty(0).Max();
            foreach (int bytes in new[] { size.Data, size.Data - 1, smaller + 1 })
            {
                // Two digits take a byte.
                codes.Add(new(string.Concat(Enumerable.Range(0, 2 * bytes).Select(_ => random.Next(10))), false, rectangular));
                var code = new DataMatrixBlock(codes[^1].Text, rectangular: rectangular).Code;
                Equal((size.Rows, size.Columns), (code.Rows, code.Columns), "the size;");
            }
        }
        return ReadAt(codes, Resolutions);
    });

    [Fact]
    public static void ZXingReadsEverySize() => Check(Sizes.Value);

    /// <summary>With as many dots for each square there is nothing to correct: a square that is wrong would be hidden by the correction elsewhere.</summary>
    [Fact]
    public static void NoSizeHasASquareThatIsWrong()
    {
        var codes = Sizes.Value.Codes.Take(3 * DataMatrix.Sizes.Length).Concat(Texts.Value.Codes.Take(260)).ToList();
        var read = CodeReader.Read([.. codes.Select(made =>
        {
            var code = new DataMatrixBlock(made.Text, made.Gs1, made.Rectangular).Code;
            return new CodeReader.Place(CodePicture.Png(code.Columns + 4, code.Rows + 4, (x, y) => code.IsDark(x - 2, y - 2)).File);
        })]);
        for (int i = 0; i < codes.Count; i++) Equal((codes[i].Held, 0), (read[i]?.Text, read[i]?.Corrected ?? -1), $"code {i};");
    }

    [Fact]
    public static void DmtxReadsEverySize() => CheckWithDmtx(Sizes.Value);

    // ---- every way of writing -----------------------------------------------------------------------

    /// <summary>Texts of all kinds, in every way of writing and changing between them, square and low, and GS1 content.</summary>
    private static readonly Lazy<Batch> Texts = new(() =>
    {
        var random = new Random(251);
        string[] kinds = ["0123456789", "ABCDEFGHIJKLMNOPQRSTUVWXYZ 0123456789", "abcdefghijklmnopqrstuvwxyz 0123456789", "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~\u007f", "\t\n\r\u001b", "éñüßÄ£©\u00a0ÿ", "ЖяΩ漢字部品😀€"];
        var codes = new List<Made> { new("BRG-6204-2RS/0815", false, false), new("BRG-6204-2RS/0815", false, true), new("Größe 42, grün", false, false), new("Śruba M8 部品", false, true), new("a", false, false) };
        // Bytes as they are, in a run short and long enough for each way to say its length.
        foreach (int length in new[] { 1, 249, 250, 251, 700 }) codes.Add(new(string.Concat(Enumerable.Range(0, length).Select(_ => (char)random.Next(0xC0, 0x100))) + "12345678901234", false, false));
        while (codes.Count < 200)
        {
            bool rectangular = codes.Count % 3 == 0;
            string text = "";
            for (int parts = random.Next(1, rectangular ? 3 : 8); parts > 0; parts--)
            {
                var runes = kinds[random.Next(kinds.Length)].EnumerateRunes().ToArray();
                for (int count = random.Next(1, rectangular ? 7 : 20); count > 0; count--) text += runes[random.Next(runes.Length)];
            }
            if (!rectangular || DataMatrix.Bytes(text).Data.Count <= 49) codes.Add(new(text, false, rectangular));
        }
        codes.AddRange(Gs1ReadBackTests.Contents(60, 2511, 200).Select((text, i) => new Made(text, true, i % 3 == 0 && DataMatrix.Bytes(text, gs1: true).Data.Count <= 49)));
        return ReadAt(codes, (203, false), (300, false), (150, true));
    });

    [Fact]
    public static void ZXingReadsAnyTextAndGs1Content() => Check(Texts.Value);

    [Fact]
    public static void DmtxReadsAnyTextAndGs1Content() => CheckWithDmtx(Texts.Value);

    private static void Check(Batch batch)
    {
        var wrong = batch.Codes.Select((code, i) => (Expected: (code.Identifier, code.Held), Read: batch.Read[i] is { Format: "DATA_MATRIX" } read ? (read.Identifier, read.Text) : default)).Where(pair => pair.Expected != pair.Read).ToList();
        True(wrong.Count == 0, $"{wrong.Count} of {batch.Codes.Count} codes were not read as they were written. The first: {wrong.FirstOrDefault()}");
    }

    private static void CheckWithDmtx(Batch batch)
    {
        var read = CodeReader.ReadWithDmtx(batch.Pictures);
        var wrong = batch.Codes.Select((code, i) => (Expected: code.Held, Read: CodeReader.FromDmtx(read[i]))).Where(pair => pair.Expected != pair.Read).ToList();
        True(wrong.Count == 0, $"{wrong.Count} of {batch.Codes.Count} codes were not read as they were written. The first: {wrong.FirstOrDefault()}");
    }

    // ---- damaged codes ------------------------------------------------------------------------------

    private const int Tries = 3;

    /// <summary>
    /// In every size as many bytes of each block are damaged as its correction can cure, half of its own bytes: in the first of the three codes by all eight squares, in the others by one.
    /// With one byte more in each block the code is not read, which shows that the damage went to the limit.
    /// </summary>
    private static readonly Lazy<(List<string> Texts, List<byte[]> Cured, List<byte[]> Lost)> Damaged = new(() =>
    {
        var random = new Random(200);
        var (texts, cured, lost) = (new List<string>(), new List<byte[]>(), new List<byte[]>());
        foreach (var size in DataMatrix.Sizes)
            for (int all = 0; all < Tries; all++)
            {
                string text = string.Concat(Enumerable.Range(0, 2 * size.Data - random.Next(3)).Select(_ => random.Next(10)));
                var code = new DataMatrixBlock(text, rectangular: size.Rows != size.Columns).Code;
                texts.Add(text);
                int rows = size.Rows - 2 * size.Down, columns = size.Columns - 2 * size.Across, most = size.Correction / size.Blocks / 2;
                var places = DataMatrix.Places(rows, columns);
                foreach (int more in new[] { 0, 1 })
                {
                    var damaged = new HashSet<int>();
                    for (int block = 0; block < size.Blocks; block++)
                        damaged.UnionWith(Enumerable.Range(0, size.Data + size.Correction).Where(at => at % size.Blocks == block).OrderBy(_ => random.Next()).Take(most + more));
                    // Another square in each byte: dmtxread stumbles over errors that are all alike.
                    var bit = damaged.ToDictionary(at => at, _ => random.Next(8));
                    var flipped = new HashSet<(int X, int Y)>();
                    for (int at = 0; at < places.Length; at++)
                    {
                        if (places[at] < 0 || !damaged.Contains(places[at] >> 3) || all > 0 && (places[at] & 7) != bit[places[at] >> 3]) continue;
                        int y = at / columns, x = at % columns;
                        flipped.Add((x + x / (size.Columns / size.Across - 2) * 2 + 1, y + y / (size.Rows / size.Down - 2) * 2 + 1));
                    }
                    Equal((most + more) * size.Blocks * (all == 0 ? 8 : 1), flipped.Count, "squares that are changed;");
                    (more == 0 ? cured : lost).Add(CodePicture.Png(size.Columns + 4, size.Rows + 4, (x, y) => code.IsDark(x - 2, y - 2) != flipped.Contains((x - 2, y - 2))).File);
                }
            }
        return (texts, cured, lost);
    });

    [Fact]
    public static void ZXingReadsDamagedCodesUpToWhatTheCorrectionCures()
    {
        var (texts, cured, lost) = Damaged.Value;
        var read = CodeReader.Read([.. cured.Concat(lost).Select(picture => new CodeReader.Place(picture))]);
        for (int i = 0; i < texts.Count; i++)
        {
            var size = DataMatrix.Sizes[i / Tries];
            Equal((texts[i], size.Correction / size.Blocks / 2 * size.Blocks), (read[i]?.Text, read[i]?.Corrected ?? -1), $"{size}, and the bytes that were cured;");
            True(read[texts.Count + i]?.Text != texts[i], $"{size} with one more");
        }
    }

    /// <summary>
    /// Of codes that are damaged so much, dmtxread misses about one in twelve, of a size that it reads with the same damage elsewhere. ZXing reads them all, so here some of each size are enough.
    /// </summary>
    [Fact]
    public static void DmtxReadsMostCodesThatAreDamagedAsMuchAsCanBeCured()
    {
        var (texts, cured, _) = Damaged.Value;
        var read = CodeReader.ReadWithDmtx(cured);
        True(read.Zip(texts).All(pair => pair.First is null || pair.First == pair.Second), "none is read wrong");
        for (int size = 0; size < DataMatrix.Sizes.Length; size++) True(read.Skip(size * Tries).Take(Tries).Any(text => text != null), $"none is read of {DataMatrix.Sizes[size]}");
        int missed = read.Count(text => text is null);
        True(missed <= texts.Count / 5, $"{missed} of {texts.Count} were not read");
    }

    // ---- on pages ------------------------------------------------------------------------------------

    /// <summary>In the text, cells, headers, frames and turned pages, with a password too, and in an RTF file.</summary>
    [Fact]
    public static void CodesAreReadWhereverTheyStand()
    {
        const string medicine = "(01)09521234003458(21)K7M2Q9X4T1(17)271231(10)B2217";
        string held = Mark + Gs1Text.Read(medicine, "text");
        var places = new List<CodeReader.Place>();
        var expected = new List<string>();
        void Look(byte[] file, string password, int page, IEnumerable<(string Text, PdfRect Area)> codes)
        {
            foreach (var (dots, smooth) in new[] { (203, false), (300, false), (200, true) })
                foreach (var (text, area) in codes)
                {
                    places.Add(new(file, page, area.X, area.Y, area.Width, area.Height, dots, smooth, password));
                    expected.Add(text);
                }
        }
        var doc = new Document { PageSetup = new PageSetup { Size = PageSize.A4 } };
        var section = doc.AddSection();
        section.Header.AddDataMatrix("HEAD-1");
        section.AddDataMatrix(medicine, gs1: true).Alignment = TextAlignment.Center;
        var table = section.AddTable();
        table.AddColumn(120);
        table.AddColumn();
        for (int i = 0; i < 3; i++)
        {
            var row = table.AddRow();
            row.Background = i == 1 ? PdfColor.FromHex("#203040") : null;
            row[0].AddDataMatrix($"PART-{i:D3}/Größe", rectangular: true);
            row[1].AddDataMatrix($"PART-{i:D3}", 25);
        }
        section.AddTextFrame(330.3, 620.7, 200).AddDataMatrix("FRAME 7");
        var made = doc.Render();
        Equal((1, 0), (made.Pages.Count, doc.Warnings.Count));
        string[] texts = ["HEAD-1", held, "PART-000/Größe", "PART-000", "PART-001/Größe", "PART-001", "PART-002/Größe", "PART-002", "FRAME 7"];
        foreach (string password in new[] { "", "open" })
        {
            if (password.Length > 0) made.Security.Encrypt(password, "owner");
            byte[] file = TestOutput.Record(made.ToArray(), password.Length > 0 ? password : null);
            var white = PageContent.Of(PdfDocument.Open(file, password).Pages.Single()).Fills.Where(fill => fill.Color == PdfColor.White).Select(fill => fill.Area).ToList();
            Equal(texts.Length, white.Count, "codes in the file;");
            Look(file, password, 1, texts.Zip(white));
        }
        var drawn = new PdfDocument();
        foreach (int turn in new[] { 0, 90, 180, 270 })
        {
            var page = drawn.AddPage(new PageSize(200, 100));
            page.Graphics.DrawRectangle(null, PdfColor.FromHex("#D04020"), 0, 0, 200, 100);
            page.Graphics.DrawDataMatrix($"TURN {turn}", 11.13, 17.77, 40.1);
            page.Rotation = turn;
        }
        byte[] turned = TestOutput.Record(drawn.ToArray());
        // ZXing looks for a Data Matrix in the middle of what it is given, so it is given the code and a little of the red around it.
        PdfRect[] at = [new(9, 15, 44, 44), new(100 - 15 - 44, 9, 44, 44), new(200 - 9 - 44, 100 - 15 - 44, 44, 44), new(15, 200 - 9 - 44, 44, 44)];
        for (int page = 1; page <= 4; page++) Look(turned, "", page, [($"TURN {(page - 1) * 90}", at[page - 1])]);
        places.Add(new(QrCodeTests.PictureInRtf(doc.ToRtf(), out _)));
        expected.Add("HEAD-1");
        var read = CodeReader.Read(places);
        var wrong = expected.Select((text, i) => (text, read[i]?.Text, places[i].Dpi, places[i].Page)).Where(code => code.text != code.Text).ToList();
        True(wrong.Count == 0, $"{wrong.Count} of {expected.Count} codes were not read as they were written: {string.Join(", ", wrong.Take(5))}");
    }

    /// <summary>In text columns (NUXPDF-243) and in a round box with a gradient (NUXPDF-241), beside a payment code (NUXPDF-250): each has white around it and is read, and none has a warning.</summary>
    [Fact]
    public static void CodesAreReadInColumnsAndInRoundBoxes()
    {
        const string goods = "(01)09521234000129(10)A1234";
        string payment = PaymentCode.Sepa("Example Cycles GmbH", "DE89370400440532013000", 1249.50m, "Invoice 2027-0042"), held = Gs1Text.Read(goods, "text");
        var doc = new Document { Title = "Codes", Language = "en-GB", PdfUA = PdfUALevel.UA1, PdfA = PdfALevel.A2u, PageSetup = new PageSetup { Size = PageSize.A4 } };
        var section = doc.AddSection();
        var columns = section.AddColumns(2);
        var side = section.AddSideBySide();
        foreach (var place in new BlockContainer[] { columns, side.AddBox(), side.AddBox() })
        {
            if (place is Box box) (box.CornerRadius, box.Background, box.BackgroundEnd) = (20, PdfColor.FromHex("#D04020"), PdfColor.FromHex("#203040"));
            place.AddDataMatrix(goods, altText: "The goods", gs1: true);
            place.AddQrCode(payment, altText: "The payment");
            place.AddQrCode(goods, altText: "The goods", gs1: true);
            place.AddBarcode(goods, BarcodeType.Gs1_128, altText: "The goods");
        }
        byte[] file = TestOutput.Record(doc.ToArray());
        Assert.Empty(doc.Warnings);
        var white = PageContent.Of(PdfDocument.Open(file).Pages.Single()).Fills.Where(fill => fill.Color == PdfColor.White).Select(fill => fill.Area).ToList();
        Equal(12, white.Count, "codes in the file;");
        var read = CodeReader.Read([.. white.Select(area => new CodeReader.Place(file, 1, area.X, area.Y, area.Width, area.Height, Gs1: true))]);
        string[] expected = [Mark + held, payment, held, "]C1" + held];
        for (int i = 0; i < 12; i++) Equal(expected[i % 4], read[i]?.Text, $"code {i};");
    }
}

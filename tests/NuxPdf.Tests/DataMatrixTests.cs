using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Barcodes;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>Data Matrix (NUXPDF-251): its squares, what is refused, and how it stands on a page. <see cref="DataMatrixReadBackTests"/> has it read by other programs.</summary>
public static class DataMatrixTests
{
    private const string Part = "BRG-6204-2RS/0815", Medicine = "(01)09521234003458(21)K7M2Q9X4T1(17)271231(10)B2217";

    private static Document Sheet(double width = 400, double height = 400) => new() { Language = "en", PageSetup = new PageSetup { Size = new PageSize(width, height), Margins = new Margins(20) } };

    private static List<PdfRect> CodesOn(PdfPage page) => PageContent.Of(page).Fills.Where(fill => fill.Color == PdfColor.White).Select(fill => fill.Area).ToList();

    private static string[] Rows(DataMatrix code) => [.. Enumerable.Range(0, code.Rows).Select(y => string.Concat(Enumerable.Range(0, code.Columns).Select(x => code.IsDark(x, y) ? '#' : '.')))];

    // ---- the squares ----------------------------------------------------------------------------

    /// <summary>The examples that GS1 and Wikipedia publish: the bytes of data and of correction.</summary>
    [Fact]
    public static void ThePublishedExamplesHaveTheirBytes()
    {
        Assert.Equal([142, 164, 186, 114, 25, 5, 88, 102], DataMatrix.WithCorrection([142, 164, 186], 5, 1));
        // Taken from the squares: the text, what fills it up, and the correction.
        var code = new DataMatrixBlock("Wikipedia").Code;
        var places = DataMatrix.Places(14, 14);
        var bytes = new byte[24];
        for (int at = 0; at < places.Length; at++)
            if (places[at] >= 0 && code.IsDark(at % 14 + 1, at / 14 + 1)) bytes[places[at] >> 3] |= (byte)(0x80 >> (places[at] & 7));
        Equal(16, code.Rows);
        // Four squares hold nothing here, and no reader looks at them: the last one and the one across from it are dark.
        Equal(4, places.Count(place => place < 0));
        Assert.Equal([true, false, false, true], [code.IsDark(13, 13), code.IsDark(14, 13), code.IsDark(13, 14), code.IsDark(14, 14)]);
        Assert.Equal([88, 106, 108, 106, 113, 102, 101, 106, 98, 129, 251, 147, 104, 216, 88, 39, 233, 202, 71, 217, 26, 92, 25, 232], bytes);
        Assert.Equal([142, 164, 186], DataMatrix.Bytes("123456").Data);
    }

    [Fact]
    public static void TheSquaresAreTheOnesThatWereReadBack()
    {
        // As DataMatrixReadBackTests had them read, for machines without a reader.
        Assert.Equal(["#.#.#.#.#.", "##..#.##.#", "##.....#..", "##...###.#", "##....#...", "#.....####", "###.##....", "####.##..#", "#..###.#..", "##########"], Rows(new DataMatrixBlock("123456").Code));
        var low = new DataMatrixBlock("0815", rectangular: true).Code;
        Equal((8, 18), (low.Rows, low.Columns));
    }

    /// <summary>In every size each bit has one place, the four squares that are left over are at the corner, and each region has its frame.</summary>
    [Fact]
    public static void EachBitHasOnePlaceInEverySize()
    {
        Equal((23, 6), (DataMatrix.Sizes.Count(size => size.Rows == size.Columns), DataMatrix.Sizes.Count(size => size.Rows != size.Columns)));
        foreach (var size in DataMatrix.Sizes)
        {
            int rows = size.Rows - 2 * size.Down, columns = size.Columns - 2 * size.Across;
            var places = DataMatrix.Places(rows, columns);
            int bits = (size.Data + size.Correction) * 8;
            Assert.Equal(Enumerable.Range(0, bits), places.Where(place => place >= 0).Order());
            Equal(rows * columns - bits, places.Count(place => place < 0), $"left over in {size};");
            True(rows * columns - bits is 0 or 4 && size.Correction % size.Blocks == 0, $"{size}");

            var code = new DataMatrixBlock(new string('5', 2 * size.Data), rectangular: size.Rows != size.Columns).Code;
            Equal((size.Rows, size.Columns), (code.Rows, code.Columns), "the size that two digits a byte fill;");
            int high = size.Rows / size.Down, wide = size.Columns / size.Across;
            for (int y = 0; y < size.Rows; y++)
                for (int x = 0; x < size.Columns; x++)
                {
                    bool? frame = x % wide == 0 || y % high == high - 1 ? true : y % high == 0 ? x % wide % 2 == 0 : x % wide == wide - 1 ? y % high % 2 == 1 : null;
                    True(frame is null || frame == code.IsDark(x, y), $"the frame at {x}, {y} of {size}");
                }
        }
    }

    /// <summary>
    /// Each text takes as few bytes as the four ways of writing allow, by trying every way for short ones; and what is written is the text, read by a few lines that
    /// share nothing with the code that writes.
    /// </summary>
    [Fact]
    public static void TheBytesAreFewAndHoldTheText()
    {
        Equal(3, DataMatrix.Bytes("123456").Data.Count, "two digits in a byte;");
        Equal(1 + 6 + 1, DataMatrix.Bytes("ABCDEFGHI").Data.Count, "three capitals in two bytes, with the change there and back;");
        Equal(1 + 6 + 1, DataMatrix.Bytes("abcdefghi").Data.Count, "small letters too;");
        Equal(2 + 20, DataMatrix.Bytes(string.Concat(Enumerable.Repeat("éñ", 10))).Data.Count, "bytes as they are;");
        // A run of up to 249 bytes says its length in one byte, and a longer one in two.
        foreach (int length in new[] { 248, 249, 250, 251, 499, 500, 1000 })
        {
            string text = new string('é', length) + "12345678901234";
            var data = DataMatrix.Bytes(text).Data;
            Equal((length + 7 + (length > 249 ? 3 : 2), 231), (data.Count, (int)data[0]), $"{length} bytes as they are, and 14 digits;");
            Equal(text, Read(data));
        }
        var random = new Random(251);
        string[] kinds = ["0123456789", "ABCXYZ -/", "abcxyz{}~\u007f", "\0\t\n\u001d", "éÜ\u0080\u00ff", "Ж部😀"];
        for (int i = 0; i < 3000; i++)
        {
            string text = string.Concat(Enumerable.Range(0, random.Next(1, 6)).Select(_ => kinds[random.Next(i % 4 == 0 ? 6 : 5)]).SelectMany(kind => Enumerable.Range(0, random.Next(1, 8)).Select(_ =>
            {
                var runes = kind.EnumerateRunes().ToArray();
                return runes[random.Next(runes.Length)].ToString();
            })));
            Equal(text, Read(DataMatrix.Bytes(text).Data), $"text {i};");
        }
        Equal("\u001D0109521234003458" + "21K7M2Q9X4T1\u001D" + "17271231" + "10B2217", Read(DataMatrix.Bytes(Medicine, gs1: true).Data));
    }

    /// <summary>The text of the bytes of data.</summary>
    private static string Read(IReadOnlyList<byte> data)
    {
        var bytes = new List<byte>();
        bool unicode = false;
        for (int i = 0; i < data.Count;)
        {
            int b = data[i++];
            if (b == 241) { unicode = data[i++] == 27; continue; }
            if (b == 232) { bytes.Add(0x1D); continue; }
            if (b == 235) { bytes.Add((byte)(data[i++] + 127)); continue; }
            if (b <= 128) { bytes.Add((byte)(b - 1)); continue; }
            if (b is >= 130 and < 230) { bytes.AddRange(Encoding.ASCII.GetBytes($"{b - 130:00}")); continue; }
            if (b == 231)
            {
                int Open() { int value = data[i] - (149 * (i + 1) % 255 + 1); i++; return value < 0 ? value + 256 : value; }
                int count = Open();
                if (count > 249) count = (count - 249) * 250 + Open();
                for (; count > 0; count--) bytes.Add((byte)Open());
                continue;
            }
            True(b is 230 or 239, $"byte {b} at {i - 1}");
            var numbers = new List<int>();
            for (; i < data.Count && data[i] != 254; i += 2)
            {
                int value = data[i] * 256 + data[i + 1] - 1;
                numbers.AddRange([value / 1600, value / 40 % 40, value % 40]);
            }
            i++;
            int upper = 0;
            for (int n = 0; n < numbers.Count; n++)
            {
                const string signs = "!\"#$%&'()*+,-./:;<=>?@[\\]^_";
                int set = numbers[n] < 3 ? numbers[n] : 3, number = set < 3 ? numbers[++n] : numbers[n];
                if (set == 1 && number == 30) { upper = 128; continue; }
                char c = set switch
                {
                    0 => (char)number,
                    1 => number == 27 ? '\x1D' : signs[number],
                    2 => (char)(number + 96),
                    _ => number == 3 ? ' ' : number < 14 ? (char)('0' + number - 4) : (char)('A' + number - 14),
                };
                if (b == 239 && char.IsAsciiLetter(c)) c = (char)(c ^ 32);
                bytes.Add((byte)(c + upper));
                upper = 0;
            }
        }
        return (unicode ? Encoding.UTF8 : Encoding.Latin1).GetString([.. bytes]);
    }

    // ---- what is refused ------------------------------------------------------------------------

    [Theory]
    [InlineData("", false, false, "The text of a Data Matrix is empty.")]
    [InlineData("0109521234003458", true, false, "\"0109521234003458\" is not GS1 content: each application identifier stands in brackets before its value, as in \"(01)09506000134352(17)271231(10)ABC\".")]
    [InlineData("(01)09521234003457", true, false, "\"(01)09521234003457\" is not a valid number: by its other digits the last one, the check digit, is 8. One of the digits is wrong.")]
    public static void WhatACodeCannotHoldIsRefusedAndNothingIsAddedOrDrawn(string text, bool gs1, bool rectangular, string message)
    {
        var section = Sheet().AddSection();
        var frame = new TextFrame();
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        string before = g.ContentSoFar;
        foreach (var give in new Action[]
        {
            () => section.AddDataMatrix(text, gs1: gs1, rectangular: rectangular), () => frame.AddDataMatrix(text, gs1: gs1, rectangular: rectangular), () => _ = new DataMatrixBlock(text, gs1, rectangular),
            () => g.DrawDataMatrix(text, 0, 0, 90, gs1, rectangular),
        })
        {
            var refused = Assert.Throws<ArgumentException>(give);
            Equal(("text", message + " (Parameter 'text')"), (refused.ParamName, refused.Message));
        }
        Equal((0, 0), (section.Blocks.Count, frame.Content.Blocks.Count), "blocks;");
        Equal(before, g.ContentSoFar, "the page;");
        Equal("text", Assert.Throws<ArgumentNullException>(() => section.AddDataMatrix(null!)).ParamName);
        Equal("text", Assert.Throws<ArgumentNullException>(() => g.DrawDataMatrix(null!, 0, 0, 90)).ParamName);
    }

    [Fact]
    public static void HalfACharacterIsRefused()
    {
        foreach (var (text, at) in new[] { ("a\ud83d", 1), ("\ude00a", 0), ("\ud83d\ud83d\ude00", 0) })
            Equal($"The text of a Data Matrix has half a character at index {at}. Was the text cut there? (Parameter 'text')", Assert.Throws<ArgumentException>(() => new DataMatrixBlock(text)).Message);
    }

    /// <summary>The most that the largest codes hold, as the guide says, and one more.</summary>
    [Theory]
    [InlineData('7', false, 2608, "1,305")]
    [InlineData('A', false, 1954, "1,305")]
    [InlineData('7', true, 98, "50")]
    [InlineData('A', true, 72, "50")]
    public static void ACodeHoldsWhatTheGuideSays(char of, bool rectangular, int most, string needed)
    {
        var code = new DataMatrixBlock(new string(of, most), rectangular: rectangular).Code;
        Equal(rectangular ? (16, 48) : (132, 132), (code.Rows, code.Columns));
        var refused = Assert.Throws<ArgumentException>(() => new DataMatrixBlock(new string(of, most + 1), rectangular: rectangular));
        Equal(rectangular ? $"The text is too long for a rectangular Data Matrix: it takes {needed} bytes or more in a code, and the largest has room for 49. A square one has room for more. (Parameter 'text')"
            : $"The text is too long for a Data Matrix: it takes {needed} bytes or more in a code, and the largest has room for 1,304. Put an address where the content is into the code instead. (Parameter 'text')", refused.Message);
    }

    // ---- on the page ----------------------------------------------------------------------------

    [Fact]
    public static void ACodeIsOnePathOfWholeNumbersOnWhitePaper()
    {
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        int before = g.ContentSoFar.Length;
        g.DrawDataMatrix("123456", 50, 60, 24);
        string drawn = g.ContentSoFar[before..];
        True(drawn.StartsWith("q 1 g 50 60 24 24 re f 0 g 2 0 0 2 52 62 cm\n0 0 1 1 re\n2 0 1 1 re\n", StringComparison.Ordinal) && drawn.EndsWith("0 9 10 1 re\nf\nQ\n", StringComparison.Ordinal), drawn);
        g.DrawDataMatrix("0815", 50, 160, 40, rectangular: true);
        Equal(new PdfRect(50, 160, 40, 20), CodesOn(RoundTrip(pdf).Pages[0])[1]);
        Equal(0, pdf.Warnings.Count, "warnings;");
    }

    [Fact]
    public static void WithoutAWidthEachSquareIsHalfAMillimeterAndTheCodeFitsWhereItStands()
    {
        const double square = 4 * 72 / 203.0;
        var doc = Sheet();
        var section = doc.AddSection();
        section.AddDataMatrix(Part).SpaceAfter = 0;
        section.AddDataMatrix(Part, rectangular: true).Alignment = TextAlignment.Right;
        section.AddDataMatrix(Medicine, 60, gs1: true).Alignment = TextAlignment.Center;
        var table = section.AddTable();
        table.CellPadding = 5;
        table.AddColumn(30);
        table.AddRow()[0].AddDataMatrix(Medicine, gs1: true);
        section.AddTextFrame(200, 300, 25).AddDataMatrix(Part, 90);
        var codes = CodesOn(RoundTrip(doc.Render()).Pages[0]);
        Near(20 * square, codes[0].Width, "18 squares and the border;");
        Near(20 * square, codes[0].Height, "as high as wide;");
        Near(PdfUnit.Mm(10), codes[0].Width, "10 mm, as the guide says;", 0.1);
        Near(28 * square, codes[1].Width, "12 by 26 squares;");
        Near(14 * square, codes[1].Height, "low;");
        Near(380, codes[1].X + codes[1].Width, "at the right;");
        Near(200, codes[2].X + 30, "in the middle;");
        Equal((20.0, 25.0), (Math.Round(codes[3].Width, 3), Math.Round(codes[4].Width, 3)), "in a cell and in a frame;");
        Equal(0, doc.Warnings.Count, "warnings;");

        static void Near(double expected, double actual, string what, double within = 0.001) => True(Math.Abs(expected - actual) <= within, $"{what} expected {expected}, was {actual}");
    }

    /// <summary>A low and wide code keeps its form where the height of a page makes it smaller.</summary>
    [Fact]
    public static void OnALowPageACodeIsMadeSmallerAndKeepsItsForm()
    {
        foreach (bool rectangular in new[] { false, true })
        {
            var doc = Sheet(300, 60);
            doc.AddSection().AddDataMatrix(Part, 100, rectangular: rectangular);
            var code = CodesOn(RoundTrip(doc.Render()).Pages.Single()).Single();
            TestSupport.Near(20, code.Height, "the height of the page;");
            TestSupport.Near(rectangular ? 40 : 20, code.Width, "its form;");
        }
        // With no height at all it keeps its size and is listed.
        var none = Sheet(300, 40);
        none.AddSection().AddDataMatrix(Part);
        none.Render();
        var warning = Assert.Single(none.Warnings);
        True(warning.Kind == LayoutWarningKind.BarcodeTooSmall && warning.Message.StartsWith($"Page 1: The Data Matrix \"{Part}\" has no room:", StringComparison.Ordinal), warning.Message);
    }

    [Fact]
    public static void ACodeTooSmallToBeReadIsDrawnAndListedWithAWidthThatIsEnough()
    {
        var doc = Sheet();
        var narrow = doc.AddSection().AddDataMatrix(Part, 12);
        Equal(1, CodesOn(RoundTrip(doc.Render()).Pages[0]).Count, "it is drawn;");
        var warning = Assert.Single(doc.Warnings);
        Equal((LayoutWarningKind.BarcodeTooSmall, (object?)narrow), (warning.Kind, warning.Source));
        Equal($"Page 1: The Data Matrix \"{Part}\" is 12 points wide, so each of its squares is 0.21 mm wide; below 0.25 mm many scanners cannot read it. It needs a width of 14.2 points, or less text.", warning.Message);
        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        g.DrawDataMatrix(Part, 0, 0, 14.2);
        Equal(0, pdf.Warnings.Count, "with the width it names;");
        g.DrawDataMatrix(Part, 0, 0, 12);
        Equal((PdfWarningKind.BarcodeTooSmall, warning.Message), (pdf.Warnings.Single().Kind, pdf.Warnings[0].Message));
        string before = g.ContentSoFar;
        g.DrawDataMatrix(Part, 0, 0, 0);
        Equal(before, g.ContentSoFar, "nothing is drawn without a width;");
    }

    [Fact]
    public static void Gs1ContentGivenAsPlainTextIsListed()
    {
        var doc = Sheet();
        var section = doc.AddSection();
        section.AddDataMatrix(Medicine, gs1: true);
        section.AddDataMatrix("(1) Part (2) Shelf");
        var plain = section.AddDataMatrix(Medicine);
        var pdf = doc.Render();
        var warning = Assert.Single(doc.Warnings);
        Equal((LayoutWarningKind.Gs1ContentAsText, (object?)plain), (warning.Kind, warning.Source));
        Equal("Page 1: The Data Matrix \"(01)09521234003458(21)K7M2Q9X4T1(17)2712...\" holds GS1 content as plain text, with its brackets, which scanners in shops, warehouses and pharmacies do not understand. Give gs1: true for a GS1 DataMatrix.", warning.Message);
        Equal(0, pdf.Warnings.Count);
        pdf.Pages[0].Graphics.DrawDataMatrix(Medicine, 0, 0, 60);
        Equal((PdfWarningKind.Gs1ContentAsText, warning.Message), (pdf.Warnings.Single().Kind, pdf.Warnings[0].Message));
    }

    /// <summary>The sizes that the guide names, in barcodes.md.</summary>
    [Fact]
    public static void TheGuideHasTheSizesOfTheCodes()
    {
        string page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "guide", "barcodes.md"));
        foreach (var (name, text) in new[]
        {
            ("4 digits", "0815"), ("17 capitals, digits and signs", Part), ("GS1: product, date, lot", "(01)09521234000129(17)271231(10)A1234"), ("GS1: product, serial number, date, lot", Medicine),
        })
        {
            bool gs1 = text[0] == '(';
            var (square, low) = (new DataMatrixBlock(text, gs1), new DataMatrixBlock(text, gs1, rectangular: true).SizeIn(1000));
            static string Mm(double points) => $"{Math.Round(points / PdfUnit.Mm(1))}";
            string row = $"| {name} | {square.SizeIn(1000).Width:0} points ({Mm(square.SizeIn(1000).Width)} mm) | {low.Width:0} by {low.Height:0} points ({Mm(low.Width)} by {Mm(low.Height)} mm) | {Math.Ceiling(PdfUnit.Mm(0.25) * (square.Code.Columns + 2)):0} points |";
            True(page.Contains(row, StringComparison.Ordinal), row);
        }
    }

    // ---- tags, standards and RTF ------------------------------------------------------------------

    /// <summary>Beside Markdown, in columns, boxes, cells, a header and a frame; as PDF/A and PDF/UA, in the layout report and as RTF.</summary>
    [Fact]
    public static void CodesStandWhereverOthersDoWithADescription()
    {
        var doc = new Document { Title = "Parts", Language = "en", PdfA = PdfALevel.A2u, PdfUA = PdfUALevel.UA1, PageSetup = new PageSetup { Size = PageSize.A4 } };
        var section = doc.AddSection();
        section.Header.AddDataMatrix("HEAD", 20);
        section.AddMarkdown("**Parts** for the *north* store:\n\n- a bearing");
        section.AddDataMatrix(Part, altText: "Code of the bearing");
        section.AddDataMatrix(Medicine, gs1: true);
        var columns = section.AddColumns(2);
        columns.AddParagraph("In columns");
        columns.AddDataMatrix("COLUMN");
        var box = section.AddSideBySide().AddBox();
        box.AddDataMatrix("BOX", rectangular: true);
        var table = section.AddTable();
        table.AddColumn();
        table.AddRow()[0].AddDataMatrix("CELL");
        section.AddTextFrame(400, 700, 100).AddDataMatrix("FRAME");
        var made = doc.Render();
        var figures = new List<string?>();
        void Find(PdfStructureElement element)
        {
            if (element.Type == "Figure") figures.Add(element.AltText);
            foreach (var child in element.Kids.OfType<PdfStructureElement>()) Find(child);
        }
        Find(made.Structure.Root);
        foreach (string expected in new[] { "Code of the bearing", "Data Matrix: " + Medicine, "Data Matrix: COLUMN", "Data Matrix: BOX", "Data Matrix: CELL", "Data Matrix: FRAME" }) True(figures.Contains(expected), $"{expected} in {string.Join("|", figures)}");
        True(!figures.Contains("Data Matrix: HEAD"), "a header is decoration");
        var page = RoundTrip(made).Pages.Single();
        Equal("", string.Join("\n", doc.Warnings.Select(warning => warning.Message)));
        Equal(7, CodesOn(page).Count(area => area.Width < 60), "codes;");
        True(doc.GetLayout().Boxes.Count(one => one.Kind == "DataMatrixBlock") >= 2, "in the layout report");
        Equal(7, Regex.Count(doc.ToRtf(), @"\\pngblip"), "pictures in the RTF;");
    }

    [Fact]
    public static void InRtfACodeIsAPicture()
    {
        var doc = Sheet();
        var block = doc.AddSection().AddDataMatrix(Part, 56, rectangular: true);
        (block.Alignment, block.SpaceBefore) = (TextAlignment.Center, 3);
        string rtf = doc.ToRtf();
        var image = PdfImage.FromBytes(QrCodeTests.PictureInRtf(rtf, out var size));
        Equal("224 112 1120 560", string.Join(" ", size.Groups.Values.Skip(1).Take(4)), "pixels, and the size in twentieths of a point;");
        Equal((224, 112), (image.PixelWidth, image.PixelHeight));
        True(rtf.Contains("\\qc\\sb60\\sa120{\\pict", StringComparison.Ordinal), "its place");
        // Square by square, as a reader puts a small shift right by its error correction (QrCodeTests has the same).
        byte[] png = QrCodeTests.PictureInRtf(rtf, out _), rows = ImageWorkTests.Inflated(png[41..^16]);
        for (int y = 0; y < 112; y++)
            for (int x = 0; x < 28; x++)
                Equal(block.Code.IsDark(x - 1, y / 8 - 1) ? 0 : 255, rows[y * 29 + 1 + x], $"square {x} of row {y};");
    }

    // ---- time, memory and threads -----------------------------------------------------------------

    [Fact]
    public static async Task ManyCodesAndHugeTextsTakeLittleAndThreadsShareABlock()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var doc = Sheet();
        var section = doc.AddSection();
        for (int i = 0; i < 1000; i++) section.AddDataMatrix($"(01)09521234003458(21)K{i:D6}(17)271231(10)B2217", gs1: true);
        byte[] file = doc.ToArray();
        InTime(watch.Elapsed.TotalSeconds < 3, $"1,000 codes took {watch.Elapsed.TotalSeconds:0.00} seconds");
        True(file.Length < 1000 * 400, $"1,000 codes take {file.Length:N0} bytes");
        string huge = new('a', 50_000_000);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<ArgumentException>(() => new DataMatrixBlock(huge));
        True(GC.GetAllocatedBytesForCurrentThread() - before < 100_000, "a text that is too long is refused before it is looked at");

        var shared = new DataMatrixBlock(Part, rectangular: true);
        string Made()
        {
            var one = Sheet();
            one.AddSection().Add(shared);
            for (int i = 0; i < 20; i++) one.SectionList[0].AddDataMatrix($"{i} é 部");
            return ContentOf(PdfDocument.Open(one.ToArray()).Pages[0]);
        }
        string alone = Made();
        foreach (string made in await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(Made)))) Equal(alone, made);
    }
}

using System.Text;
using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-29. Streams packed with LZW (ISO 32000-1, 7.4.4): what is unpacked, what damaged data does, and that
/// the limits of <see cref="PdfOpenOptions.MaxDecodedSize"/> hold for it as they do for Flate. The data is
/// written by <see cref="LzwData"/>, or code by code where a test needs data no writer makes.
/// </summary>
public static partial class DamagedFileTests
{
    private const string LzwDamaged = "its compressed data is damaged or cut short";
    private const string LzwNoEnd = "its compressed data ends without the code that ends it, so it may be cut short";

    /// <summary>Data that takes the codes through all their widths: text, noise, and one byte again and again.</summary>
    private static byte[] LzwSample(string kind)
    {
        var noise = new byte[200_000];
        new Random(29).NextBytes(noise);
        return kind switch
        {
            "nothing" => Array.Empty<byte>(),
            "one byte" => new byte[] { 65 },
            // Just to where the codes get a bit wider, with and without /EarlyChange, and a byte to either side.
            "253 bytes" => noise[..253],
            "254 bytes" => noise[..254],
            "255 bytes" => noise[..255],
            "256 bytes" => noise[..256],
            "text" => Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 2_000).Select(i => $"q {i} 0 0 1 0 0 cm Q\n"))),
            // The table fills up dozens of times.
            "noise" => noise,
            // Every code but the first stands for what the one before stood for and its first byte again.
            "one byte repeated" => Enumerable.Repeat((byte)'a', 100_000).ToArray(),
            _ => throw new ArgumentException(kind),
        };
    }

    private static byte[] Codes(params int[] nineBitCodes)
    {
        var bits = new LzwData.Bits();
        foreach (int code in nineBitCodes) bits.Write(code, 9);
        return bits.ToArray();
    }

    [Theory]
    [MemberData(nameof(LzwSamples))]
    public static void LzwDataIsUnpackedAsItWasPacked(string kind, int? earlyChange)
    {
        byte[] data = LzwSample(kind);
        string entries = "/Filter /LZWDecode" + (earlyChange is { } stated ? $" /DecodeParms <</EarlyChange {stated}>>" : "");
        var doc = PdfDocument.Open(WithContent(entries, LzwData.Pack(data, early: earlyChange != 0)), Strict);
        True(Unpacked(doc).AsSpan().SequenceEqual(data), $"{data.Length} bytes come back as they went in");
        Equal(0, doc.Warnings.Count);
    }

    public static TheoryData<string, int?> LzwSamples()
    {
        var all = new TheoryData<string, int?>();
        foreach (string kind in new[] { "nothing", "one byte", "253 bytes", "254 bytes", "255 bytes", "256 bytes", "text", "noise", "one byte repeated" })
            foreach (int? early in new int?[] { null, 1, 0 })
                all.Add(kind, early);
        return all;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AnIndependentReaderReadsLzwDataAsItIsUnpackedHere(bool early)
    {
        // The writer of the test data and the library were written by the same hand, so that they agree proves
        // little. Here a reader that shares nothing with either reads a page whose content is packed with LZW:
        // 6,000 words that do not repeat, which takes the codes to 12 bits and fills the table more than twice.
        var random = new Random(early ? 1 : 2);
        string[] words = Enumerable.Range(0, 6_000).Select(_ => string.Concat(Enumerable.Range(0, 5).Select(_ => (char)('a' + random.Next(26))))).ToArray();
        var content = new StringBuilder("BT /F1 6 Tf 20 1980 Td 8 TL\n");
        foreach (var line in words.Chunk(25)) content.Append('(').Append(string.Join(' ', line)).Append(") Tj T*\n");
        byte[] drawn = Encoding.ASCII.GetBytes(content.Append("ET").ToString());
        byte[] packed = LzwData.Pack(drawn, early);
        // A table is full after 3,838 codes, which are 5,400 bytes or so.
        True(packed.Length > 12_000, $"the test data is long enough to fill the table twice: {packed.Length:N0} bytes");
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 1000 2000] /Resources <</Font <</F1 5 0 R>>>> /Contents 4 0 R>>",
            RawPdf.Stream("/Filter /LZWDecode" + (early ? "" : " /DecodeParms <</EarlyChange 0>>"), packed),
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>");
        True(Unpacked(PdfDocument.Open(file, Strict)).AsSpan().SequenceEqual(drawn), "NuxPdf unpacks what was packed");
        Assert.Equal(string.Join(' ', words), IndependentReader.TextOf(file));
    }

    [Theory]
    // Rows of three bytes as a PNG file filters them, each with the byte before it that says how: 2, from the row above.
    [InlineData("/Predictor 12 /Columns 3", new byte[] { 2, 1, 2, 3, 2, 1, 1, 1 }, new byte[] { 1, 2, 3, 2, 3, 4 })]
    // Rows of three bytes of which each has the one before it taken from it.
    [InlineData("/Predictor 2 /Columns 3", new byte[] { 10, 1, 1, 20, 2, 2 }, new byte[] { 10, 11, 12, 20, 22, 24 })]
    [InlineData("/Predictor 2 /Columns 3 /EarlyChange 0", new byte[] { 10, 1, 1, 20, 2, 2 }, new byte[] { 10, 11, 12, 20, 22, 24 })]
    [InlineData("/Predictor 1", new byte[] { 10, 1, 1 }, new byte[] { 10, 1, 1 })]
    public static void RowsThatWerePreparedForCompressionAreUndoneAfterLzwToo(string parms, byte[] rows, byte[] expected)
    {
        var doc = PdfDocument.Open(WithContent($"/Filter /LZWDecode /DecodeParms <<{parms}>>", LzwData.Pack(rows)), Strict);
        Equal(Convert.ToHexString(expected), Convert.ToHexString(Unpacked(doc)));
        // A picture's worth of rows comes out as it does with Flate.
        var many = new byte[301 * 200];
        new Random(5).NextBytes(many);
        for (int row = 0; row < 200; row++) many[row * 301] = (byte)(row % 5);
        const string png = "/DecodeParms <</Predictor 15 /Columns 100 /Colors 3>>";
        byte[] withFlate = Unpacked(PdfDocument.Open(WithContent("/Filter /FlateDecode " + png, Packed(many)), Strict));
        byte[] withLzw = Unpacked(PdfDocument.Open(WithContent("/Filter /LZWDecode " + png, LzwData.Pack(many)), Strict));
        Equal(300 * 200, withLzw.Length);
        True(withLzw.AsSpan().SequenceEqual(withFlate), "the rows are undone as they are after Flate");
    }

    /// <summary>The differences of the TIFF predictor are undone at 8 bits only. At another number the data is refused, and not given out wrong.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(16)]
    public static void TheTiffPredictorIsRefusedAtOtherThan8Bits(int bits)
    {
        var page = PdfDocument.Open(WithContent($"/Filter /FlateDecode /DecodeParms <</Predictor 2 /Columns 4 /BitsPerComponent {bits}>>", Packed(new byte[8]))).Pages[0];
        var refused = Assert.Throws<PdfNotSupportedException>(() => ((PdfStream)page.Dictionary.Get("Contents")!.Resolve()).Decode());
        True(refused.Message.EndsWith($" was prepared for compression with the TIFF predictor at {bits} bits for each component. NuxPdf undoes that predictor at 8 bits only."), refused.Message);
    }

    [Theory]
    [InlineData("/Filter /LZW", "lzw")]
    [InlineData("/Filter [/LZWDecode]", "lzw")]
    [InlineData("/Filter [/ASCIIHexDecode /LZWDecode]", "hex of lzw")]
    [InlineData("/Filter [/LZWDecode /FlateDecode]", "lzw of flate")]
    [InlineData("/Filter [/FlateDecode /LZWDecode] /DecodeParms [null <</EarlyChange 0>>]", "flate of late lzw")]
    [InlineData("/Filter [/LZW /LZWDecode] /DecodeParms [<</EarlyChange 0>> <</EarlyChange 1>>]", "late lzw of lzw")]
    public static void LzwIsUnpackedInAListOfFiltersAndUnderItsShortName(string entries, string kind)
    {
        byte[] data = LzwSample("text");
        byte[] stored = kind switch
        {
            "lzw" => LzwData.Pack(data),
            "hex of lzw" => Encoding.ASCII.GetBytes(Convert.ToHexString(LzwData.Pack(data)) + ">"),
            "lzw of flate" => LzwData.Pack(Packed(data)),
            "flate of late lzw" => Packed(LzwData.Pack(data, early: false)),
            _ => LzwData.Pack(LzwData.Pack(data), early: false),
        };
        var doc = PdfDocument.Open(WithContent(entries, stored), Strict);
        True(Unpacked(doc).AsSpan().SequenceEqual(data), "the data comes back as it went in");
        Equal(0, doc.Warnings.Count);
    }

    [Theory]
    // Half of the data: it ends between two codes or in the middle of one.
    [InlineData("cut", LzwNoEnd)]
    // Whole, but without the code that ends it. Nothing else tells this from data that was cut between two codes.
    [InlineData("no end", LzwNoEnd)]
    // After H and e the table has one code more, 258. Code 300 stands for nothing yet.
    [InlineData("a code beyond the table", LzwDamaged)]
    // The first code after the table was emptied can only be a byte.
    [InlineData("a made code first", LzwDamaged)]
    [InlineData("a made code after the table was emptied", LzwDamaged)]
    // One byte: fewer bits than a code has.
    [InlineData("one byte of data", LzwNoEnd)]
    public static void LzwDataThatIsDamagedIsUnpackedAsFarAsItGoesAndReported(string kind, string damage)
    {
        byte[] text = LzwSample("text");
        byte[] packed = LzwData.Pack(text);
        (byte[] stored, byte[]? expected) = kind switch
        {
            "cut" => (packed[..(packed.Length / 2)], (byte[]?)null),
            "no end" => (LzwData.Pack(text, end: false), text),
            "a code beyond the table" => (Codes(256, 'H', 'e', 300, 'l', 257), "He"u8.ToArray()),
            "a made code first" => (Codes(256, 258, 'l', 257), Array.Empty<byte>()),
            "a made code after the table was emptied" => (Codes(256, 'H', 'e', 256, 258, 257), "He"u8.ToArray()),
            _ => (new byte[] { 0x80 }, Array.Empty<byte>()),
        };
        byte[] file = WithContent("/Filter /LZWDecode", stored);
        var doc = PdfDocument.Open(file);
        byte[] given = Unpacked(doc);
        if (expected != null) Equal(Convert.ToHexString(expected), Convert.ToHexString(given), "what could be unpacked is given:");
        else True(given.Length > text.Length / 3 && given.Length < text.Length && text.AsSpan().StartsWith(given), $"the first {given.Length} of {text.Length} bytes are given");
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.StreamNotDecoded, warning.Kind);
        Equal(4, warning.ObjectNumber);
        Assert.Equal($"The data of the stream of object 4 is damaged: {damage}. What could be unpacked of it is used, which is {given.Length} bytes.", warning.Message);
        var refused = Assert.Throws<PdfFormatException>(() => Unpacked(PdfDocument.Open(file, Strict)));
        Assert.Equal(warning.Message + StrictAdvice, refused.Message);
    }

    [Theory]
    [InlineData("no clear code first")]
    [InlineData("no clear code when the table is full")]
    [InlineData("neither, late")]
    [InlineData("clear codes one after the other")]
    [InlineData("bytes after the end code")]
    [InlineData("no data at all")]
    public static void LzwDataThatIsWholeIsNotReportedWhateverItsWriterLeftOut(string kind)
    {
        // The table is empty before the first code, and data that goes on with a full table says nothing that can
        // be read two ways: nothing is lost in either, so nothing is said, as for the end marks of other filters.
        byte[] data = LzwSample("noise");
        string entries = "/Filter /LZWDecode";
        byte[] stored;
        switch (kind)
        {
            case "no clear code first": stored = LzwData.Pack(data, clearFirst: false); break;
            case "no clear code when the table is full": stored = LzwData.Pack(data, clearWhenFull: false); break;
            case "neither, late": stored = LzwData.Pack(data, early: false, clearFirst: false, clearWhenFull: false); entries += " /DecodeParms <</EarlyChange 0>>"; break;
            case "clear codes one after the other": data = "Hello"u8.ToArray(); stored = Codes(256, 256, 'H', 'e', 256, 256, 'l', 'l', 'o', 257); break;
            case "bytes after the end code": data = "Hello"u8.ToArray(); stored = Codes('H', 'e', 'l', 'l', 'o', 257, 300, 511, 258); break;
            default: data = Array.Empty<byte>(); stored = Array.Empty<byte>(); break;
        }
        var doc = PdfDocument.Open(WithContent(entries, stored), Strict);
        True(Unpacked(doc).AsSpan().SequenceEqual(data), $"{data.Length} bytes come back as they went in");
        Equal(0, doc.Warnings.Count);
    }

    [Theory]
    [InlineData("<</EarlyChange 2>>", "the /EarlyChange in its /DecodeParms is 2, where the format has 0 and 1, and was read as 1")]
    [InlineData("<</EarlyChange -1>>", "the /EarlyChange in its /DecodeParms is -1, where the format has 0 and 1, and was read as 1")]
    [InlineData("<</EarlyChange /No>>", "the /EarlyChange in its /DecodeParms is not a number, and was passed over")]
    [InlineData("(EarlyChange)", "its /DecodeParms is not a dictionary, and was passed over")]
    public static void AnEarlyChangeThatTheFormatDoesNotHaveIsReadAsTheUsualOneAndReported(string parms, string passedOver)
    {
        byte[] data = LzwSample("text");
        byte[] file = WithContent("/Filter /LZWDecode /DecodeParms " + parms, LzwData.Pack(data));
        var doc = PdfDocument.Open(file);
        True(Unpacked(doc).AsSpan().SequenceEqual(data), "the data is read as with /EarlyChange 1");
        var warning = Assert.Single(doc.Warnings);
        Assert.Equal($"The stream of object 4 says how its data was prepared for compression in a way that is not by the rules: {passedOver}. Its data may not be what the file meant.", warning.Message);
        Assert.Equal(warning.Message + StrictAdvice, Assert.Throws<PdfFormatException>(() => Unpacked(PdfDocument.Open(file, Strict))).Message);
        // What the parameter says is not a matter of form: data written the one way does not come out read the other way.
        var late = PdfDocument.Open(WithContent("/Filter /LZWDecode /DecodeParms <</EarlyChange 0>>", LzwData.Pack(data)));
        False(Unpacked(late).AsSpan().SequenceEqual(data), "data that widens its codes early comes out whole when read as widening them late");
        Equal(1, late.Warnings.Count);
    }

    private static void False(bool condition, string what) => True(!condition, what);

    [Theory]
    [InlineData("/Filter /LZWDecode", "lzw", 16_000, 16_000)]
    // The bytes that say how each row was prepared are unpacked too, and the limit holds for what is unpacked.
    [InlineData("/Filter /LZWDecode /DecodeParms <</Predictor 12 /Columns 100>>", "rows", 10_100, 10_000)]
    // Two filters: the limit holds for what each gives. The first gives the 16,000 bytes of the second.
    [InlineData("/Filter [/LZWDecode /LZWDecode]", "lzw of lzw", 16_000, 16_000)]
    [InlineData("/Filter [/ASCIIHexDecode /LZW]", "hex of lzw", 16_000, 16_000)]
    public static void TheLimitHoldsForLzwAsForEveryWayOfPacking(string entries, string kind, int unpacksTo, int gives)
    {
        byte[] stored = kind switch
        {
            "lzw" => LzwData.Pack(new byte[16_000]),
            "rows" => LzwData.Pack(new byte[101 * 100]),
            "lzw of lzw" => LzwData.Pack(LzwData.Pack(new byte[16_000])),
            _ => Encoding.ASCII.GetBytes(Convert.ToHexString(LzwData.Pack(new byte[16_000])) + ">"),
        };
        byte[] file = WithContent(entries, stored);
        Equal(gives, Unpacked(PdfDocument.Open(file, Limit(unpacksTo, strict: true))).Length, "with a limit as large as the data:");
        foreach (bool strict in new[] { false, true })
        {
            var doc = PdfDocument.Open(file, Limit(unpacksTo - 1, strict));
            var refused = Assert.Throws<PdfFormatException>(() => Unpacked(doc));
            Assert.Equal($"The stream of object 4 unpacks to more than {unpacksTo - 1:N0} bytes." + LimitOfTheFile, refused.Message);
            Equal(0, doc.Warnings.Count);
            // Drawing on the page reads its content: refused too, and not passed over with a warning.
            var drawn = PdfDocument.Open(file, Limit(unpacksTo - 1, strict));
            Assert.Equal(refused.Message, Assert.Throws<PdfFormatException>(() =>
            {
                drawn.Pages[0].Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 0, 0, 10, 10);
                drawn.ToArray();
            }).Message);
        }
    }

    [Fact]
    public static void AnLzwBombStopsAtTheLimitAndIsNotUnpackedFirstAndMeasuredAfterwards()
    {
        // 300 KB that would unpack to 512 MB, behind a limit of 1 MB and behind the default one of 256 MB.
        const int limit = 1 << 20;
        byte[] bomb = LzwData.Bomb(512L << 20);
        True(bomb.Length < 310_000, $"the bomb is small: {bomb.Length:N0} bytes");
        foreach (bool strict in new[] { false, true })
        {
            var doc = PdfDocument.Open(WithContent("/Filter /LZWDecode", bomb), Limit(limit, strict));
            var content = (PdfStream)doc.Pages[0].Dictionary.Get("Contents")!;
            PdfFormatException? refused = null;
            long allocated = Allocated(() => refused = Assert.Throws<PdfFormatException>(() => content.Decode()));
            Assert.Equal("The stream of object 4 unpacks to more than 1,048,576 bytes." + LimitOfTheFile, refused!.Message);
            True(allocated < 3 * limit, $"what was allocated stays near the limit of {limit:N0} bytes: {allocated:N0}");
            Equal(0, doc.Warnings.Count);
        }
        var byDefault = (PdfStream)PdfDocument.Open(WithContent("/Filter /LZWDecode", bomb)).Pages[0].Dictionary.Get("Contents")!;
        PdfFormatException? stopped = null;
        long most = Allocated(() => stopped = Assert.Throws<PdfFormatException>(() => byDefault.Decode()));
        Assert.Equal("The stream of object 4 unpacks to more than 268,435,456 bytes." + LimitOfTheFile, stopped!.Message);
        True(most < 1.2 * (256L << 20), $"unpacking stopped at the limit: {most:N0} bytes were allocated");
        // A bomb in a bomb: the inner one is stopped as the outer one is.
        var nested = PdfDocument.Open(WithContent("/Filter [/LZWDecode /LZWDecode]", LzwData.Pack(LzwData.Bomb(64 << 20))), Limit(limit));
        Assert.Equal("The stream of object 4 unpacks to more than 1,048,576 bytes." + LimitOfTheFile, Assert.Throws<PdfFormatException>(() => Unpacked(nested)).Message);
    }

    [Fact]
    public static void UnpackingLzwAllocatesAboutTwiceWhatTheDataUnpacksTo()
    {
        const int unpacksTo = 8_000_000;
        var doc = PdfDocument.Open(WithContent("/Filter /LZWDecode", LzwData.Bomb(unpacksTo)));
        var content = (PdfStream)doc.Pages[0].Dictionary.Get("Contents")!;
        int length = 0;
        long allocated = Allocated(() => length = content.Decode().Length);
        True(length >= unpacksTo && length < unpacksTo + 3839, $"{length:N0} bytes were unpacked");
        Equal(0, doc.Warnings.Count);
        True(allocated < 2.3 * length, $"unpacking {length:N0} bytes allocated {allocated:N0}, which is {allocated / (double)length:N2} times as much");
    }

    [Fact]
    public static void BytesThatAreNotLzwDataAndLzwDataThatWasChangedEndInWhatWasUnpackedOrARefusal()
    {
        // 30,000 cases: noise, and good data with bytes changed, taken out or cut off. Each is unpacked with a limit
        // of 100,000 bytes. Whatever the bytes are, what comes back is within the limit, or the limit refuses.
        var random = new Random(2029);
        byte[] good = LzwData.Pack(LzwSample("text").AsSpan(0, 6_000));
        var limit = DecodeLimit.Plain(100_000);
        int refused = 0, wrong = 0, ended = 0, whole = 0;
        for (int i = 0; i < 30_000; i++)
        {
            byte[] data;
            if (i % 3 == 0) { data = new byte[random.Next(0, 3_000)]; random.NextBytes(data); }
            else
            {
                data = (byte[])good.Clone();
                for (int changes = random.Next(1, 4); changes > 0; changes--) data[random.Next(data.Length)] ^= (byte)(1 << random.Next(8));
                if (i % 3 == 2) data = data[..random.Next(data.Length)];
            }
            // Many codes that are each as long as can be, at the end of some: what makes the most of few bytes.
            if (i % 10 == 0) data = data.Concat(Enumerable.Repeat((byte)0xFF, 3_000)).ToArray();
            try
            {
                var unpacked = Filters.Lzw(data, early: i % 2 == 0, limit, long.MaxValue, out bool wrongCode, out bool end);
                True(unpacked.Length <= 100_000 + 1, $"case {i}: {unpacked.Length} bytes came out");
                True(!(wrongCode && end), $"case {i}: data cannot both end and go wrong");
                if (wrongCode) wrong++; else if (end) ended++;
                unpacked.ToArray();
                whole++;
            }
            catch (PdfFormatException e)
            {
                Assert.StartsWith("Compressed data unpacks to more than 100,000 bytes", e.Message);
                refused++;
            }
        }
        True(wrong > 5_000 && ended > 500 && whole > 20_000, $"sanity: {wrong} with a code the table does not have, {ended} that ended, {refused} refused, {whole} given");

        // Data that is cut anywhere gives the start of what it stood for, and never something else.
        byte[] text = LzwSample("text")[..6_000];
        for (int cut = 1; cut < good.Length; cut += 7)
        {
            byte[] given = Filters.Lzw(good.AsSpan(0, cut), true, limit, long.MaxValue, out bool wrongCode, out bool end).ToArray();
            True(!wrongCode && !end && text.AsSpan().StartsWith(given), $"cut at {cut}: {given.Length} bytes that are the start of the text");
        }
    }

    [Fact]
    public static void ThreadsUnpackLzwStreamsOfOneDocumentAndOfTheirOwnAtTheSameTime()
    {
        byte[] noise = LzwSample("noise"), text = LzwSample("text");
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents [4 0 R 5 0 R]>>",
            RawPdf.Stream("/Filter /LZWDecode", LzwData.Pack(noise)), RawPdf.Stream("/Filter /LZWDecode /DecodeParms <</EarlyChange 0>>", LzwData.Pack(text, early: false)));
        var shared = PdfDocument.Open(file);
        var contents = (PdfArray)shared.Pages[0].Dictionary.Get("Contents")!;
        // A document is for one thread at a time, and reading an object for the first time changes it: both
        // streams are read before the threads start. Unpacking a stream that was read changes nothing.
        True(contents[0] is PdfStream && contents[1] is PdfStream, "the two streams of the shared document");
        var failures = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var start = new Barrier(8);
        var threads = Enumerable.Range(0, 8).Select(t => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                for (int round = 0; round < 20; round++)
                {
                    // Even threads read the streams of the one document, odd ones a document of their own.
                    var from = t % 2 == 0 ? contents : (PdfArray)PdfDocument.Open(file).Pages[0].Dictionary.Get("Contents")!;
                    if (!((PdfStream)from[(t / 2 + round) % 2]).Decode().AsSpan().SequenceEqual((t / 2 + round) % 2 == 0 ? noise : text)) failures.Enqueue($"thread {t}, round {round}: other bytes");
                }
            }
            catch (Exception e) { failures.Enqueue($"thread {t}: {e}"); }
        })).ToList();
        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());
        True(failures.IsEmpty, string.Join("\n", failures));
        Equal(0, shared.Warnings.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AnLzwStreamIsSavedImportedAndMergedAsTheFileHasIt(bool compressObjects)
    {
        byte[] text = LzwSample("text");
        byte[] packed = LzwData.Pack(text, early: false);
        byte[] file = WithContent("/Filter /LZWDecode /DecodeParms <</EarlyChange 0>>", packed);
        void SameStream(PdfDocument saved, int page, string how)
        {
            var content = saved.Pages[page].Dictionary.Get("Contents") is PdfArray list ? (PdfStream)list[1] : (PdfStream)saved.Pages[page].Dictionary.Get("Contents")!;
            True(content.RawData.Span.SequenceEqual(packed), how + ": the data is the file's own, byte for byte");
            Equal("LZWDecode", content.Dictionary.GetName("Filter"), how + ": the filter;");
            Equal(0, content.Dictionary.GetDict("DecodeParms")!.GetInt("EarlyChange", -1), how + ": its parameter;");
            True(content.Decode().AsSpan().SequenceEqual(text), how + ": and it unpacks to what it did");
            Equal(0, saved.Warnings.Count, how + ": warnings;");
        }
        byte[] Saved(PdfDocument doc)
        {
            doc.CompressObjects = compressObjects;
            Equal(0, doc.Warnings.Count);
            return TestOutput.Record(doc.ToArray());
        }
        SameStream(PdfDocument.Open(Saved(PdfDocument.Open(file)), Strict), 0, "saved");
        var target = new PdfDocument();
        target.AddPage();
        target.ImportPages(PdfDocument.Open(file, Strict));
        SameStream(PdfDocument.Open(Saved(target), Strict), 1, "imported");
        var merged = PdfDocument.Open(Saved(PdfDocument.Merge(PdfDocument.Open(file), PdfDocument.Open(file, Strict))), Strict);
        SameStream(merged, 0, "merged, first");
        SameStream(merged, 1, "merged, second");

        // Drawing on the page reads its content, to see what it leaves behind. Until NUXPDF-29 that could not be
        // done for LZW: a warning said the content could not be read, and strict mode refused the file.
        var drawnOn = PdfDocument.Open(file, Strict);
        drawnOn.Pages[0].Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 0, 0, 10, 10);
        var back = PdfDocument.Open(Saved(drawnOn), Strict);
        Equal(4, ((PdfArray)back.Pages[0].Dictionary.Get("Contents")!).Count, "the content, with what isolates it before and after, and what was drawn:");
        SameStream(back, 0, "drawn on");
    }

    [Fact]
    public static void AFileWhoseTableAndObjectStreamsArePackedWithLzwIsRead()
    {
        // The table of the file and a stream of objects are streams like any other, and may name any filter.
        // Until NUXPDF-29 such a file could not be opened: NotSupportedException.
        byte[] file = ModernFile(
            new[] { (1, Catalog), (4, Content), (5, ObjectStream(true, true, (2, Pages), (3, Page))) },
            new[] { (2, 5, 0), (3, 5, 1) }, packTable: true, lzw: true);
        True(Text(file).Contains("/Type /XRef /Size 7 /W [1 4 2] /Root 1 0 R /Filter /LZWDecode") && Text(file).Contains("/Type /ObjStm /N 2") && !Text(file).Contains("Flate"), "the test file is packed with LZW only");
        var doc = PdfDocument.Open(file, Strict);
        Equal(1, doc.Pages.Count);
        Equal(Drawn, Encoding.ASCII.GetString(Unpacked(doc)));
        var saved = PdfDocument.Open(TestOutput.Record(doc.ToArray()), Strict);
        Equal(300.0, saved.Pages[0].Box.Height);
        Equal(0, doc.Warnings.Count + saved.Warnings.Count);
        // All the object streams together unpack to no more than one stream may, as with Flate.
        var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Limit(20)).Pages.Count);
        Assert.StartsWith("The stream of object 6 unpacks to more than 20 bytes.", refused.Message);
    }

    [Theory]
    [InlineData("none", true)]
    [InlineData("Flate", true)]
    [InlineData("LZW", true)]
    [InlineData("none", false)]
    [InlineData("Flate", false)]
    [InlineData("LZW", false)]
    public static void ATableThatUnpacksAndIsWrongAboutAnObjectStreamIsSetAsideWithWhatItLedTo(string packing, bool catalogInTheStream)
    {
        // The table can be read, and has the object stream as an object the file gave up. So the stream was null
        // when the first object in it was asked for, and stayed null after the objects had been found by reading
        // through the file: the file was refused for having no catalog, or opened without its pages. A table in
        // LZW could not be unpacked before NUXPDF-29, which hid this: the file was read through from the start.
        var objects = catalogInTheStream
            ? new[] { (4, Content), (5, ObjectStream(false, (1, Catalog), (2, Pages), (3, Page))) }
            : new[] { (1, Catalog), (4, Content), (5, ObjectStream(false, (2, Pages), (3, Page))) };
        var packed = catalogInTheStream ? new[] { (1, 5, 0), (2, 5, 1), (3, 5, 2) } : new[] { (2, 5, 0), (3, 5, 1) };
        byte[] Made(bool damaged) => ModernFile(objects, packed, packTable: packing != "none", lzw: packing == "LZW", damageTable: damaged ? rows => rows[5 * 7] = 0 : null);
        byte[] file = Made(damaged: true);
        byte[] sound = Again(PdfDocument.Open(Made(damaged: false), Strict)), soundDrawnOn = DrawnOn(PdfDocument.Open(Made(damaged: false), Strict));

        var doc = PdfDocument.Open(file);
        Equal(1, doc.Pages.Count);
        Equal(Drawn, Encoding.ASCII.GetString(Unpacked(doc)));
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.CrossReferenceRebuilt, warning.Kind);
        int first = catalogInTheStream ? 1 : 2;
        Assert.Equal($"Object {first} could not be read from the place the cross-reference table gives for it: Object 5, which the table has as the object stream that holds it, is not a stream. The table was set aside, and the objects were found by reading through the whole file instead.", warning.Message);
        // What is saved is what the sound file gives, byte for byte: nothing that the wrong table led to is in it.
        True(Again(doc).AsSpan().SequenceEqual(sound), "the repaired file is saved as the sound one is");
        True(DrawnOn(PdfDocument.Open(file)).AsSpan().SequenceEqual(soundDrawnOn), "and so it is after the page was drawn on");
        Equal(1, PdfDocument.Open(TestOutput.Record(doc.ToArray()), Strict).Pages.Count);
        Assert.Equal(warning.Message + StrictAdvice, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict).Pages.Count).Message);

        static byte[] Again(PdfDocument doc)
        {
            doc.Reproducible = true;
            return doc.ToArray();
        }

        static byte[] DrawnOn(PdfDocument doc)
        {
            doc.Reproducible = true;
            doc.Pages[0].Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 0, 0, 10, 10);
            return doc.ToArray();
        }
    }

    [Fact]
    public static void AnObjectThatWasBeingReadWhenTheTableWasSetAsideIsReadAgainFromWhereItIs()
    {
        // The table has the catalog as the second object of object stream 5, where the page tree is, and gives a
        // place for the length of that stream where no object is. So the catalog is asked for, the stream is read
        // for it, its length cannot be read, and the objects are found by reading through the file. The catalog
        // must then come from where the file has it, not from the place the table gave.
        string header = "1 0 2 32 3 72 ", held = Catalog + " " + Pages + " " + Page + " ";
        Equal("1 0 2 32 3 72 ", $"1 0 2 {Catalog.Length + 1} 3 {Catalog.Length + Pages.Length + 2} ", "the places of the three objects in the stream:");
        string stream = $"<</Type /ObjStm /N 3 /First {header.Length} /Length 6 0 R>>\nstream\n{header}{held}\nendstream";
        byte[] file = ModernFile(
            new[] { (4, Content), (5, stream), (6, (header.Length + held.Length).ToString(System.Globalization.CultureInfo.InvariantCulture)) },
            new[] { (1, 5, 0), (2, 5, 1), (3, 5, 2) },
            damageTable: rows => { rows[1 * 7 + 6] = 1; rows.AsSpan(6 * 7 + 1, 4).Clear(); rows[6 * 7 + 4] = 3; });
        var doc = PdfDocument.Open(file);
        Equal("Catalog", doc.Catalog.GetName("Type"));
        Equal(1, doc.Pages.Count);
        Equal(Drawn, Encoding.ASCII.GetString(Unpacked(doc)));
        True(doc.Warnings.Any(w => w.Kind == PdfWarningKind.CrossReferenceRebuilt && w.ObjectNumber == 6), "the rebuild is reported: " + string.Join(" / ", doc.Warnings.Select(w => w.Message)));
        Equal(1, PdfDocument.Open(TestOutput.Record(doc.ToArray()), Strict).Pages.Count);
    }

    [Fact]
    public static void AnObjectThatWasChangedIsNotReadAgainWhenTheTableIsSetAsideLater()
    {
        // The table is wrong about object stream 6 only, which holds an object the page names. By the time that
        // object is asked for, the page has been changed. Reading through the file must leave the page as it is.
        byte[] file = ModernFile(
            new[] { (1, Catalog), (2, Pages), (3, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Piece 7 0 R /Gone 9 0 R>>"), (4, Content), (6, ObjectStream(false, (7, "(kept)"))) },
            new[] { (7, 6, 0) }, damageTable: rows => rows[6 * 7] = 0);
        var doc = PdfDocument.Open(file);
        var page = doc.Pages[0].Dictionary;
        page.Set("Marked", "Yes");
        // An object the file does not have is null. The program puts something in its place.
        True(page.Get("Gone") == null, "the file has no object 9");
        var gone = Assert.IsType<PdfRef>(page.Entries["Gone"]);
        gone.Value = new PdfString("put here"u8.ToArray());
        Equal(0, doc.Warnings.Count);
        Equal("kept", Assert.IsType<PdfString>(page.Get("Piece")).ToText());
        Equal(PdfWarningKind.CrossReferenceRebuilt, Assert.Single(doc.Warnings).Kind);
        True(ReferenceEquals(page, doc.Pages[0].Dictionary) && page.GetName("Marked") == "Yes", "the page is the object it was, with its change");
        Equal("put here", Assert.IsType<PdfString>(gone.Value).ToText(), "what was put in the place of the missing object:");
        var saved = PdfDocument.Open(TestOutput.Record(doc.ToArray()), Strict).Pages[0].Dictionary;
        Equal("Yes", saved.GetName("Marked"));
        Equal("kept", Assert.IsType<PdfString>(saved.Get("Piece")).ToText());
    }

    [Fact]
    public static void WhatTheProgramPutInThePlaceOfAMissingObjectStreamStaysWhenTheTableIsSetAside()
    {
        // The table has no object stream 6, and the page names that number. The program sees null there and
        // puts a value of its own. Object 7, which the table has in that stream, cannot be read by the table,
        // which is set aside for it. The value of the program stays, and object 7 is read from where the stream
        // was found (NUXPDF-106; before that it was lost).
        byte[] file = ModernFile(
            new[] { (1, Catalog), (2, Pages), (3, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Piece 7 0 R /Holder 6 0 R>>"), (4, Content), (6, ObjectStream(false, (7, "(kept)"))) },
            new[] { (7, 6, 0) }, damageTable: rows => rows[6 * 7] = 0);
        var doc = PdfDocument.Open(file);
        var page = doc.Pages[0].Dictionary;
        True(page.Get("Holder") == null, "the table has no object 6");
        var holder = Assert.IsType<PdfRef>(page.Entries["Holder"]);
        holder.Value = new PdfString("put here"u8.ToArray());
        Equal("kept", Assert.IsType<PdfString>(page.Get("Piece")).ToText(), "object 7:");
        Equal("CrossReferenceRebuilt", string.Join(", ", doc.Warnings.Select(w => w.Kind)), "warnings:");
        Equal("put here", Assert.IsType<PdfString>(holder.Value).ToText(), "what was put in the place of the missing stream:");
    }

    [Fact]
    public static void TheStartOfLzwDataTellsWhetherAStreamReadsAsMetadata()
    {
        // What tells whether a metadata stream of a protected file was left readable: see Filters.ReadsAsMetadata.
        byte[] packet = Encoding.UTF8.GetBytes("<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\">" + Encoding.ASCII.GetString(LzwSample("text")) + "</x:xmpmeta><?xpacket end=\"w\"?>");
        var dictionary = new PdfDictionary();
        dictionary.Set("Filter", "LZWDecode");
        byte[] packed = LzwData.Pack(packet);
        True(Filters.ReadsAsMetadata(dictionary, packed, true, out bool unpacks) && unpacks, "a packet packed with LZW reads as metadata");
        True(Filters.ReadsAsMetadata(dictionary, packed.AsSpan(0, 200), false, out unpacks) && unpacks, "and so does its start alone");
        False(Filters.ReadsAsMetadata(dictionary, packed.AsSpan(0, 60), true, out unpacks), "data that is all there and has no end reads as metadata");
        True(unpacks, "data that has no end unpacks all the same, which bytes that are not LZW data do not");
        // Bytes that begin with the code that ends the data give nothing. One encrypted stream in 512 begins so,
        // and it must not be taken for an empty packet that was left in the clear.
        False(Filters.ReadsAsMetadata(dictionary, Codes(257, 'x', 300, 12, 257), true, out unpacks) || unpacks, "bytes that begin with the end code read as metadata or unpack");
        // What a writer makes of no data, the code that empties the table and the code that ends the data, is an
        // empty packet. So few bytes tell nothing by unpacking: bytes of chance do that too often.
        True(Filters.ReadsAsMetadata(dictionary, Codes(256, 257), true, out unpacks) && !unpacks, "the two codes of no data are an empty packet");
        True(Filters.ReadsAsMetadata(dictionary, [.. Codes(256, 257), (byte)'\n'], true, out _), "and so they are with an end of line after them");
        False(Filters.ReadsAsMetadata(dictionary, Codes(256, 256, 257), true, out unpacks) || unpacks, "other codes that give nothing read as metadata or unpack");
        False(Filters.ReadsAsMetadata(dictionary, Codes(256), true, out unpacks) || unpacks, "the code that empties the table, alone, reads as metadata or unpacks");
        // The code that ends the data is the last thing in it. Of encrypted bytes one code in 512 is that code,
        // and the rest of the stream follows it: that is a fault, where the text before it begins as XML too.
        byte[] ending = Codes('<', 'x', '/', '>', 257);
        True(Filters.ReadsAsMetadata(dictionary, ending, true, out _) && Filters.ReadsAsMetadata(dictionary, [.. ending, 10], true, out _), "data that ends, with an end of line after it or not, reads as metadata");
        False(Filters.ReadsAsMetadata(dictionary, [.. ending, 10, 10], true, out unpacks) || unpacks, "data with two bytes after its end reads as metadata or unpacks");
        False(Filters.ReadsAsMetadata(dictionary, [.. Codes(' ', 257), .. new byte[40]], false, out unpacks) || unpacks, "the start of data that goes on after its end reads as metadata or unpacks");
        byte[] zeros = Codes(Enumerable.Repeat(0, 30).Append(257).ToArray());
        False(Filters.ReadsAsMetadata(dictionary, zeros, true, out unpacks), "zeros read as metadata");
        True(unpacks, "data of 24 bytes or more that ends as it should counts as unpacking");
        // Data without its end code that all unpacks tells something from 24 bytes on, and nothing below that.
        False(Filters.ReadsAsMetadata(dictionary, Codes(Enumerable.Repeat((int)'<', 21).ToArray()), true, out unpacks), "data without its end reads as metadata");
        True(unpacks, "24 bytes without their end count as unpacking");
        False(Filters.ReadsAsMetadata(dictionary, Codes(Enumerable.Repeat((int)'<', 20).ToArray()), true, out unpacks) || unpacks, "23 bytes without their end read as metadata or count as unpacking");
        False(Filters.ReadsAsMetadata(dictionary, Codes(256, 256, 256, 256), false, out unpacks) || unpacks, "clear codes alone, cut off, read as metadata or unpack");
        True(Filters.ReadsAsMetadata(dictionary, Array.Empty<byte>(), true, out unpacks) && !unpacks, "no bytes at all are an empty packet, as with Flate");
        // Encrypted bytes are noise, and noise has a code the table does not have within a few bytes.
        var noise = new byte[4_000];
        for (int seed = 0; seed < 50; seed++)
        {
            new Random(seed).NextBytes(noise);
            False(Filters.ReadsAsMetadata(dictionary, noise, seed % 2 == 0, out unpacks) || unpacks, $"noise {seed} reads as metadata or unpacks");
        }
        byte[] late = LzwData.Pack(packet, early: false);
        False(Filters.ReadsAsMetadata(dictionary, late, true, out _), "data that widens its codes late reads as metadata when read as early");
        var parms = new PdfDictionary();
        parms.Set("EarlyChange", 0L);
        dictionary["DecodeParms"] = parms;
        True(Filters.ReadsAsMetadata(dictionary, late, true, out _), "with /EarlyChange 0 it does");
        parms.Set("Predictor", 2L);
        False(Filters.ReadsAsMetadata(dictionary, late, true, out unpacks), "rows are looked at as text");
        True(unpacks, "rows unpack");
        // Only the start is unpacked, whatever the stream would unpack to.
        dictionary = new PdfDictionary();
        dictionary.Set("Filter", "LZWDecode");
        byte[] bomb = LzwData.Bomb(256 << 20)[..Filters.MetadataTrialInput];
        long allocated = Allocated(() => False(Filters.ReadsAsMetadata(dictionary, bomb, false, out unpacks), "zeros read as metadata"));
        True(unpacks, "the start of the bomb unpacks");
        True(allocated < 200_000, $"asking allocated {allocated:N0} bytes");
    }
}

/// <summary>NUXPDF-29. What unpacking LZW data costs: time that goes with what is unpacked, whatever the data.</summary>
public static class LzwCostTests
{
    /// <summary>The least of three runs: its seconds, for a limit, and what <see cref="ThreadCpu.Used"/> counts, for a ratio.</summary>
    private static (double Seconds, double Used) CostToUnpack(byte[] packed, int unpacksTo, bool early = true)
    {
        var limit = DecodeLimit.Plain(long.MaxValue);
        double leastSeconds = double.MaxValue, leastUsed = double.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            long length = 0;
            double started = ThreadCpu.Used();
            double seconds = ThreadCpu.Cost(() => length = Filters.Lzw(packed, early, limit, long.MaxValue, out _, out _).Length).Seconds;
            double used = ThreadCpu.Used() - started;
            True(length >= unpacksTo && length < unpacksTo + 3839, $"{length:N0} bytes were unpacked");
            leastSeconds = Math.Min(leastSeconds, seconds);
            leastUsed = Math.Min(leastUsed, used);
        }
        return (leastSeconds, leastUsed);
    }

    [Fact]
    public static void TheTimeToUnpackLzwGoesWithWhatIsUnpacked()
    {
        // Noise, which packs to more than it is and makes a new code with nearly every byte, and text.
        var noise = new byte[16 << 20];
        new Random(7).NextBytes(noise);
        byte[] text = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 900_000).Select(i => $"q {i} 0 0 1 0 0 cm Q\n")))[..(16 << 20)];
        foreach (var (name, data) in new[] { ("noise", noise), ("text", text) })
        {
            byte[] quarter = LzwData.Pack(data.AsSpan(0, 4 << 20)), whole = LzwData.Pack(data);
            var small = CostToUnpack(quarter, 4 << 20);
            var large = CostToUnpack(whole, 16 << 20);
            TestContext.Current.TestOutputHelper?.WriteLine($"{name}: 4 MB from {quarter.Length:N0} bytes in {small.Seconds * 1000:N0} ms, 16 MB from {whole.Length:N0} bytes in {large.Seconds * 1000:N0} ms");
            InTime(large.Used < 8 * small.Used, $"{name}: four times the data took {large.Used / small.Used:N1} times as long ({small.Seconds * 1000:N0} ms, {large.Seconds * 1000:N0} ms)");
            InTime(large.Seconds < 4, $"{name}: 16 MB took {large.Seconds:N2} s");
        }
    }

    [Fact]
    public static void AnLzwBombCostsWhatItUnpacksToAndNoMore()
    {
        // The data that unpacks to the most there can be for its length: 3,839 bytes for every 12 bits.
        byte[] smallBomb = LzwData.Bomb(32 << 20), largeBomb = LzwData.Bomb(128 << 20);
        var small = CostToUnpack(smallBomb, 32 << 20);
        var large = CostToUnpack(largeBomb, 128 << 20);
        TestContext.Current.TestOutputHelper?.WriteLine($"32 MB from {smallBomb.Length:N0} bytes in {small.Seconds * 1000:N0} ms, 128 MB from {largeBomb.Length:N0} bytes in {large.Seconds * 1000:N0} ms");
        InTime(large.Used < 8 * small.Used, $"four times the data took {large.Used / small.Used:N1} times as long ({small.Seconds * 1000:N0} ms, {large.Seconds * 1000:N0} ms)");
        InTime(large.Seconds < 4, $"128 MB took {large.Seconds:N2} s");
    }
}

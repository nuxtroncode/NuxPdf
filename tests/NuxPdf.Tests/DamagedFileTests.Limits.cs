using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-27. How much the compressed data of a file may unpack to: <see cref="PdfOpenOptions.MaxDecodedSize"/>.
/// A file of a few kilobytes can hold data that unpacks to gigabytes. Going over the limit is refused, with
/// strict mode or without, and unpacking stops at the limit.
/// </summary>
public static partial class DamagedFileTests
{
    private static PdfOpenOptions Limit(long bytes, bool strict = false) => new() { MaxDecodedSize = bytes, Strict = strict };

    private const string WhyItStops = " NuxPdf stops there, because a file can be made to use up memory this way.";

    /// <summary>What the message of a stream of the file that goes over the limit ends with.</summary>
    private const string LimitOfTheFile = WhyItStops +
        " That is the most one stream of this file unpacks to (PdfOpenOptions.MaxDecodedSize). To read a file you trust that holds this much, open it with a larger MaxDecodedSize.";

    private static byte[] Packed(byte[] data, CompressionLevel level = CompressionLevel.Optimal)
    {
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, level, leaveOpen: true)) z.Write(data);
        return packed.ToArray();
    }

    /// <summary>Compressed data that unpacks to this many bytes, all of them zero. A megabyte of it is a kilobyte.</summary>
    private static byte[] PackedZeros(long count)
    {
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var block = new byte[1 << 20];
            for (long left = count; left > 0; left -= block.Length) z.Write(block, 0, (int)Math.Min(block.Length, left));
        }
        return packed.ToArray();
    }

    /// <summary>What the thread allocates while it does something, in bytes.</summary>
    private static long Allocated(Action what)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        what();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    // ---- files with a cross-reference stream and object streams, written out by hand -------------------

    /// <summary>
    /// A file whose table is a cross-reference stream, as files of PDF 1.5 and later have. It is the last
    /// object, and its number is one more than the highest of the others.
    /// </summary>
    /// <param name="objects">The objects that stand in the file by themselves: number and text.</param>
    /// <param name="packed">The objects that are stored in object streams: number, the number of the stream, the place in it.</param>
    /// <param name="extraRows">Rows for objects the file does not have, at the end of the table, to make it large.</param>
    /// <param name="packTable">Whether the table is compressed.</param>
    /// <param name="lzw">It is compressed with LZW, not with Flate.</param>
    /// <param name="damageTable">Changes the rows of the table, seven bytes for each object, before they are compressed.</param>
    private static byte[] ModernFile(IEnumerable<(int Number, string Body)> objects, IEnumerable<(int Number, int Stream, int Index)>? packed = null, int extraRows = 0, bool packTable = false, bool lzw = false, Action<byte[]>? damageTable = null)
    {
        var sb = new StringBuilder("%PDF-1.7\n%âãÏÓ\n");
        var rows = new SortedDictionary<int, (int Type, long A, int B)> { [0] = (0, 0, 65535) };
        foreach (var (number, body) in objects)
        {
            rows[number] = (1, sb.Length, 0);
            sb.Append(number).Append(" 0 obj\n").Append(body).Append("\nendobj\n");
        }
        foreach (var (number, stream, index) in packed ?? Array.Empty<(int, int, int)>()) rows[number] = (2, stream, index);
        int table = rows.Keys.Max() + 1;
        rows[table] = (1, sb.Length, 0);
        int size = table + 1 + extraRows;
        var data = new byte[size * 7];
        foreach (var (number, (type, a, b)) in rows)
        {
            data[number * 7] = (byte)type;
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(number * 7 + 1), (uint)a);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(number * 7 + 5), (ushort)b);
        }
        damageTable?.Invoke(data);
        string entries = $"/Type /XRef /Size {size} /W [1 4 2] /Root 1 0 R";
        int start = sb.Length;
        sb.Append(table).Append(" 0 obj\n")
            .Append(packTable ? RawPdf.Stream(entries + (lzw ? " /Filter /LZWDecode" : " /Filter /FlateDecode"), lzw ? LzwData.Pack(data) : Packed(data)) : RawPdf.Stream(entries, data))
            .Append("\nendobj\nstartxref\n").Append(start).Append("\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    /// <summary>An object stream that holds these objects, in this order. Each is given with the number the stream says it has.</summary>
    private static string ObjectStream(bool pack, params (int Number, string Body)[] held) => ObjectStream(pack, false, held);

    private static string ObjectStream(bool pack, bool lzw, params (int Number, string Body)[] held)
    {
        var header = new StringBuilder();
        var bodies = new StringBuilder();
        foreach (var (number, body) in held)
        {
            header.Append(number).Append(' ').Append(bodies.Length).Append(' ');
            bodies.Append(body).Append(' ');
        }
        byte[] data = Encoding.Latin1.GetBytes(header.ToString() + bodies);
        string entries = $"/Type /ObjStm /N {held.Length} /First {header.Length}";
        return pack ? RawPdf.Stream(entries + (lzw ? " /Filter /LZWDecode" : " /Filter /FlateDecode"), lzw ? LzwData.Pack(data) : Packed(data)) : RawPdf.Stream(entries, data);
    }

    /// <summary>
    /// A file of one page whose catalog, page tree and page stand by themselves, and which has three object
    /// streams, 5, 6 and 7. Each holds one object, 8, 9 and 10, that is a string of about 40,000 bytes, and the
    /// page names all three, so saving the file reads them.
    /// </summary>
    private static byte[] ThreeObjectStreams()
    {
        string Long(char c) => "(" + new string(c, 40_000) + ")";
        return ModernFile(
            new[]
            {
                (1, Catalog), (2, Pages),
                (3, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /PieceA 8 0 R /PieceB 9 0 R /PieceC 10 0 R>>"), (4, Content),
                (5, ObjectStream(true, (8, Long('a')))), (6, ObjectStream(true, (9, Long('b')))), (7, ObjectStream(true, (10, Long('c')))),
            },
            new[] { (8, 5, 0), (9, 6, 0), (10, 7, 0) });
    }

    // ---- the tests ---------------------------------------------------------------------------------------

    [Fact]
    public static void TheLimitIs256MegabytesUnlessSetAndMustBeGreaterThanZero()
    {
        Equal(268_435_456L, new PdfOpenOptions().MaxDecodedSize, "the default:");
        Equal(1L, new PdfOpenOptions { MaxDecodedSize = 1 }.MaxDecodedSize);
        Equal(long.MaxValue, new PdfOpenOptions { MaxDecodedSize = long.MaxValue }.MaxDecodedSize);
        foreach (long wrong in new[] { 0L, -1L, long.MinValue })
        {
            var e = Assert.Throws<ArgumentOutOfRangeException>(() => new PdfOpenOptions { MaxDecodedSize = wrong });
            Assert.StartsWith("MaxDecodedSize is a number of bytes and must be greater than zero.", e.Message);
            Equal(wrong, (long)e.ActualValue!);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AStreamThatUnpacksToMoreThanTheLimitIsRefusedWithStrictModeAndWithout(bool strict)
    {
        string text = string.Concat(Enumerable.Repeat("q Q\n", 2_500));
        byte[] file = WithContent("/Filter /FlateDecode", Deflated(text));

        // Data that is as long as the limit is read.
        var whole = PdfDocument.Open(file, Limit(10_000, strict));
        Equal(10_000, Unpacked(whole).Length, "data as long as the limit:");
        Equal(0, whole.Warnings.Count);

        // One byte more than the limit is refused. The file opens: nothing unpacks the content of a page then.
        var doc = PdfDocument.Open(file, Limit(9_999, strict));
        Equal(1, doc.Pages.Count);
        string message = "The stream of object 4 unpacks to more than 9,999 bytes." + LimitOfTheFile;
        Assert.Equal(message, Assert.Throws<PdfFormatException>(() => Unpacked(doc)).Message);
        Assert.Equal(message, Assert.Throws<PdfFormatException>(() => Unpacked(doc)).Message);

        // Drawing on the page reads its content. That is refused too, and is not passed over with a warning.
        var drawn = PdfDocument.Open(file, Limit(9_999, strict));
        var refused = Assert.Throws<PdfFormatException>(() =>
        {
            drawn.Pages[0].Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 0, 0, 10, 10);
            drawn.ToArray();
        });
        Assert.Equal(message, refused.Message);
        Equal(0, doc.Warnings.Count + drawn.Warnings.Count, "a refusal is not a warning:");

        // Saving alone copies the data of a stream as it is, and unpacks nothing.
        Equal(1, PdfDocument.Open(PdfDocument.Open(file, Limit(9_999, strict)).ToArray()).Pages.Count);
    }

    [Theory]
    // 6,000 bytes written as 12,000 hexadecimal digits.
    [InlineData("/Filter /ASCIIHexDecode", "hex", 6_000, 6_000)]
    // 3,000 times 'z', each of which stands for four bytes of zero.
    [InlineData("/Filter /ASCII85Decode", "z", 12_000, 12_000)]
    // 100 runs: each is two bytes and stands for 128.
    [InlineData("/Filter /RunLengthDecode", "runs", 12_800, 12_800)]
    // 100 rows of 100 bytes, each with the byte before it that says how it was prepared: 10,100 bytes are
    // unpacked, and 10,000 are given. The limit holds for what is unpacked.
    [InlineData("/Filter /FlateDecode /DecodeParms <</Predictor 12 /Columns 100>>", "rows", 10_100, 10_000)]
    // Two filters, one after the other: the limit holds for what each of them gives.
    [InlineData("/Filter [/ASCIIHexDecode /FlateDecode]", "hex of packed", 20_000, 20_000)]
    [InlineData("/Filter [/FlateDecode /RunLengthDecode]", "packed runs", 12_800, 12_800)]
    public static void TheLimitHoldsForEveryWayOfPacking(string entries, string kind, int unpacksTo, int gives)
    {
        byte[] runs = Enumerable.Range(0, 100).SelectMany(_ => new byte[] { 129, (byte)'A' }).ToArray();
        byte[] stored = kind switch
        {
            "hex" => Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("41", 6_000)) + ">"),
            "z" => Encoding.ASCII.GetBytes(new string('z', 3_000) + "~>"),
            "runs" => runs.Append((byte)128).ToArray(),
            "rows" => Packed(new byte[101 * 100]),
            "hex of packed" => Encoding.ASCII.GetBytes(Convert.ToHexString(Packed(new byte[20_000])) + ">"),
            _ => Packed(runs.Append((byte)128).ToArray()),
        };
        byte[] file = WithContent(entries, stored);
        Equal(gives, Unpacked(PdfDocument.Open(file, Limit(unpacksTo, strict: true))).Length, "with a limit as large as the data:");
        foreach (bool strict in new[] { false, true })
        {
            var doc = PdfDocument.Open(file, Limit(unpacksTo - 1, strict));
            var refused = Assert.Throws<PdfFormatException>(() => Unpacked(doc));
            Assert.Equal($"The stream of object 4 unpacks to more than {unpacksTo - 1:N0} bytes." + LimitOfTheFile, refused.Message);
            Equal(0, doc.Warnings.Count);
        }
    }

    [Theory]
    [InlineData("/Filter /FlateDecode")]
    [InlineData("/Filter /FlateDecode /DecodeParms <</Predictor 12 /Columns 1000>>")]
    [InlineData("/Filter /RunLengthDecode")]
    public static void UnpackingStopsAtTheLimitAndDoesNotUnpackFirstAndMeasureAfterwards(string entries)
    {
        // 64 MB behind a limit of 1 MB. Unpacking all of it would allocate 64 MB at the least.
        const int size = 64 << 20, limit = 1 << 20;
        byte[] stored = entries.Contains("RunLength")
            ? Enumerable.Range(0, size / 128).SelectMany(_ => new byte[] { 129, 0 }).ToArray()
            : PackedZeros(size);
        var doc = PdfDocument.Open(WithContent(entries, stored), Limit(limit));
        var content = (PdfStream)doc.Pages[0].Dictionary.Get("Contents")!;
        long allocated = Allocated(() => Assert.Throws<PdfFormatException>(() => content.Decode()));
        True(allocated < 3 * limit, $"what was allocated stays near the limit of {limit:N0} bytes: {allocated:N0}");
    }

    [Theory]
    // Three sizes, each a quarter more than the one before. A buffer that doubles takes least just below a
    // doubling and most just above one, so one size alone could be a lucky one.
    [InlineData("/Filter /FlateDecode", 5_000_000)]
    [InlineData("/Filter /FlateDecode", 6_300_000)]
    [InlineData("/Filter /FlateDecode", 7_937_000)]
    // Rows of 1,000 bytes with a byte before each: what comes out is a thousandth less than what was unpacked.
    [InlineData("/Filter /FlateDecode /DecodeParms <</Predictor 12 /Columns 1000>>", 8_000_000)]
    [InlineData("/Filter /FlateDecode /DecodeParms <</Predictor 2 /Columns 1000>>", 8_000_000)]
    public static void UnpackingAllocatesAboutTwiceWhatTheDataUnpacksTo(string entries, int unpacksTo)
    {
        // The data is collected in blocks and copied once into the array that is given back. A buffer that
        // doubles as it grows, and is copied at the end, comes to three times and more.
        int stored = entries.Contains("Predictor 12") ? unpacksTo / 1000 * 1001 : unpacksTo;
        var doc = PdfDocument.Open(WithContent(entries, PackedZeros(stored)));
        var content = (PdfStream)doc.Pages[0].Dictionary.Get("Contents")!;
        int length = 0;
        long allocated = Allocated(() => length = content.Decode().Length);
        Equal(unpacksTo, length);
        Equal(0, doc.Warnings.Count);
        True(allocated < 2.3 * unpacksTo, $"unpacking {unpacksTo:N0} bytes allocated {allocated:N0}, which is {allocated / (double)unpacksTo:N2} times as much");
    }

    [Fact]
    public static void TheDefaultLimitRefusesAStreamOf300MegabytesAndStopsAt256()
    {
        // The file is 300 KB. Before there was a limit, a file like this one used up gigabytes.
        byte[] file = WithContent("/Filter /FlateDecode", PackedZeros(300L << 20));
        foreach (var doc in new[] { PdfDocument.Open(file), PdfDocument.Open(file, Strict), PdfDocument.Open(file, "") })
        {
            var content = (PdfStream)doc.Pages[0].Dictionary.Get("Contents")!;
            PdfFormatException? refused = null;
            long allocated = Allocated(() => refused = Assert.Throws<PdfFormatException>(() => content.Decode()));
            Assert.Equal("The stream of object 4 unpacks to more than 268,435,456 bytes." + LimitOfTheFile, refused!.Message);
            True(allocated < 1.2 * (256L << 20), $"unpacking stopped at the limit: {allocated:N0} bytes were allocated");
        }
    }

    [Fact]
    public static void AStreamTheProgramMadeItselfIsNotHeldToTheLimitOfAFile()
    {
        // NUXPDF-77. Made by the program, from data of its own: one byte more than a file may unpack to by
        // default. No file was opened, so no option could raise a limit for it, and it has none.
        const int size = (256 << 20) + 1;
        var made = new PdfStream(new PdfDictionary { ["Filter"] = new PdfName("FlateDecode") }, PackedZeros(size));
        int length = 0;
        long allocated = Allocated(() => length = made.Decode().Length);
        Equal(size, length);
        True(allocated < 2.3 * size, $"unpacking {size:N0} bytes allocated {allocated:N0}");
        Equal(100_000, PdfStream.Create(new byte[100_000]).Decode().Length);

        // What bounds it is what one array holds. The refusal gives the number and says that it cannot be raised.
        var limit = DecodeLimit.Of(made);
        Equal(2_147_483_591L, limit.Bytes);
        Equal((long)Array.MaxLength, limit.Bytes);
        Assert.Equal("A stream unpacks to more than 2,147,483,591 bytes. That is the most one array holds, and the data of a stream is unpacked into one array. "
            + "This limit cannot be raised: unpack data of that size in parts, with System.IO.Compression.", limit.Over().Message);
    }

    [Fact]
    public static void AStreamOfAFileKeepsTheLimitOfItsFileWhateverDataItIsGiven()
    {
        // The stream was read from a file, so it stays under the limit that file was opened with, also when the
        // program replaces its data. Only a stream that never belonged to a file has none.
        var doc = PdfDocument.Open(WithContent("/Filter /FlateDecode", PackedZeros(1_000)), Limit(5_000));
        var content = (PdfStream)doc.Pages[0].Dictionary.Get("Contents")!;
        Equal(1_000, content.Decode().Length);
        content.RawData = PackedZeros(5_001);
        Assert.Equal("The stream of object 4 unpacks to more than 5,000 bytes." + LimitOfTheFile, Assert.Throws<PdfFormatException>(() => content.Decode()).Message);
        content.RawData = PackedZeros(5_000);
        Equal(5_000, content.Decode().Length);
        // The same bytes in a stream the program made are unpacked.
        Equal(5_001, new PdfStream(new PdfDictionary { ["Filter"] = new PdfName("FlateDecode") }, PackedZeros(5_001)).Decode().Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheObjectStreamsOfAFileTogetherUnpackToNoMoreThanTheLimit(bool strict)
    {
        // Three object streams of a little over 40,000 bytes each: any one is below a limit of 100,000, and so
        // are two of them. The third goes past it.
        byte[] file = ThreeObjectStreams();
        var enough = PdfDocument.Open(file, Limit(130_000, strict));
        enough.ToArray();
        Equal(0, enough.Warnings.Count, "with a limit that all three fit in, the file is read:");
        Equal(40_000, ((PdfString)enough.Pages[0].Dictionary.Get("PieceC")!).Bytes.Length);

        var doc = PdfDocument.Open(file, Limit(100_000, strict));
        Equal(1, doc.Pages.Count, "the file opens: the page is in none of the object streams");
        string message = "The object streams of the file, which hold its objects in packed form, unpack to more than 100,000 bytes taken together: object stream 7 went past that."
            + WhyItStops + " That is the most they unpack to together (PdfOpenOptions.MaxDecodedSize). To read a file you trust that holds this much, open it with a larger MaxDecodedSize.";
        Assert.Equal(message, Assert.Throws<PdfFormatException>(() => doc.ToArray()).Message);
        Equal(0, doc.Warnings.Count, "it is refused, not repaired: the objects are not read as null");
        // Asking again is refused again. The object did not turn into null.
        Assert.Equal(message, Assert.Throws<PdfFormatException>(() => doc.Pages[0].Dictionary.Get("PieceC")).Message);

        // Importing the page reads the same objects, and so does merging.
        Assert.Equal(message, Assert.Throws<PdfFormatException>(() => new PdfDocument().ImportPages(PdfDocument.Open(file, Limit(100_000, strict)))).Message);
        Assert.Equal(message, Assert.Throws<PdfFormatException>(() => PdfDocument.Merge(PdfDocument.Open(file, Limit(100_000, strict)))).Message);

        // One object stream that is over the limit by itself is told about as that stream.
        var small = PdfDocument.Open(file, Limit(30_000, strict));
        Assert.Equal("The stream of object 5 unpacks to more than 30,000 bytes." + LimitOfTheFile,
            Assert.Throws<PdfFormatException>(() => small.ToArray()).Message);
    }

    [Fact]
    public static void AnObjectStreamThatIsUnpackedASecondTimeCountsOnce()
    {
        // The table gives the wrong place for the content of the page. When that is found, the objects are
        // looked for by reading through the file, and the object streams are unpacked again for that. With a
        // limit that the three fit in once, and not twice, the file is still read.
        byte[] good = ThreeObjectStreams();
        int content = At(good, "4 0 obj");
        var row = new byte[7];
        row[0] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(row.AsSpan(1), (uint)content);
        byte[] file = (byte[])good.Clone();
        int table = Text(good).LastIndexOf("\nstream\n", StringComparison.Ordinal) + 8;
        True(file.AsSpan(table + 4 * 7, 7).SequenceEqual(row), "the row of object 4 is where it is looked for");
        file[table + 4 * 7 + 4]++;

        var doc = PdfDocument.Open(file, Limit(130_000));
        _ = doc.Pages[0].Dictionary.Get("PieceA");
        _ = doc.Pages[0].Dictionary.Get("PieceB");
        _ = doc.Pages[0].Dictionary.Get("PieceC");
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]), "the content is found by reading through the file:");
        doc.ToArray();
        Equal(PdfWarningKind.CrossReferenceRebuilt, Assert.Single(doc.Warnings).Kind);
        Equal(40_000, ((PdfString)doc.Pages[0].Dictionary.Get("PieceC")!).Bytes.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ACrossReferenceStreamThatUnpacksToMoreThanTheLimitIsRefusedAndNotRebuilt(bool strict)
    {
        // A table with 10,000 rows for objects the file does not have: 70,000 bytes and more.
        byte[] file = ModernFile(new[] { (1, Catalog), (2, Pages), (3, Page), (4, Content) }, extraRows: 10_000, packTable: true);
        Equal(1, PdfDocument.Open(file, Limit(100_000, strict: true)).Pages.Count, "with room for the table, the file is read:");
        var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Limit(50_000, strict)));
        Assert.Equal("The stream of object 5 unpacks to more than 50,000 bytes." + LimitOfTheFile, refused.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void MetadataThatUnpacksToMoreThanTheLimitIsRefusedWhenTheFileIsSaved(bool strict)
    {
        // Saving unpacks the XMP metadata, to bring it up to date. Metadata that cannot be read is written back
        // as it is, with a warning; metadata that is over the limit is refused.
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /Metadata 5 0 R>>", Pages, Page, Content,
            RawPdf.Stream("/Type /Metadata /Subtype /XML /Filter /FlateDecode", PackedZeros(50_000)));
        var doc = PdfDocument.Open(file, Limit(10_000, strict));
        var refused = Assert.Throws<PdfFormatException>(() => doc.ToArray());
        Assert.Equal("The stream of object 5 unpacks to more than 10,000 bytes." + LimitOfTheFile, refused.Message);
        Equal(0, doc.Warnings.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheValueOfAFormFieldThatUnpacksToMoreThanTheLimitIsRefused(bool strict)
    {
        // A long value may be stored as a stream.
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R]>>>>", Pages,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Annots [5 0 R]>>", Content,
            "<</Type /Annot /Subtype /Widget /FT /Tx /T (notes) /Rect [10 10 100 30] /P 3 0 R /V 6 0 R>>",
            RawPdf.Stream("/Filter /FlateDecode", Packed(Encoding.ASCII.GetBytes(new string('n', 50_000)))));
        Equal(50_000, PdfDocument.Open(file, Limit(50_000, strict)).Form!["notes"].Value!.Length, "with room for it, the value is read:");
        var doc = PdfDocument.Open(file, Limit(10_000, strict));
        var refused = Assert.Throws<PdfFormatException>(() => doc.Form!["notes"].Value);
        Assert.Equal("The stream of object 6 unpacks to more than 10,000 bytes." + LimitOfTheFile, refused.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AStreamKeepsTheLimitOfItsFileWhenItsPageIsImported(bool strict)
    {
        string text = string.Concat(Enumerable.Repeat("q Q\n", 2_500));
        byte[] file = WithContent("/Filter /FlateDecode", Deflated(text));
        string message = "A stream, which was imported from another file, where it is object 4, unpacks to more than 9,999 bytes." + WhyItStops
            + " That is the most one stream of that file unpacks to (PdfOpenOptions.MaxDecodedSize). To read a file you trust that holds this much, open that file with a larger MaxDecodedSize.";

        var target = new PdfDocument();
        target.ImportPages(PdfDocument.Open(file, Limit(9_999, strict)));
        Assert.Equal(message, Assert.Throws<PdfFormatException>(() => Unpacked(target)).Message);
        // Drawing on the page reads its content, wherever the page is now.
        var refused = Assert.Throws<PdfFormatException>(() =>
        {
            target.Pages[0].Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 0, 0, 10, 10);
            target.ToArray();
        });
        Assert.Equal(message, refused.Message);
        Equal(0, target.Warnings.Count);

        // The same page from the file opened with room for it is read, in a document that has the default.
        var other = new PdfDocument();
        other.ImportPages(PdfDocument.Open(file, Limit(10_000, strict)));
        Equal(10_000, Unpacked(other).Length);
    }
}

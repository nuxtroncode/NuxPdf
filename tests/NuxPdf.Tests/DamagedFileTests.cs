using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-27. What a damaged file does: the default mode repairs it and says so in
/// <see cref="PdfDocument.Warnings"/>, strict mode refuses it with the same words, and an exception that is not
/// about the file is not passed off as damage. The files are written out by hand and damaged by hand, so each
/// test knows exactly what is wrong with its file.
/// </summary>
public static partial class DamagedFileTests
{
    /// <summary>What strict mode adds to the message of the warning it refuses with.</summary>
    private const string StrictAdvice =
        " The file was opened with PdfOpenOptions.Strict, which refuses a file that needs repair. Open it without Strict to let NuxPdf repair it, and read PdfDocument.Warnings to see what was repaired.";

    private static readonly PdfOpenOptions Strict = new() { Strict = true };

    // ---- a good file, and ways to damage it ------------------------------------------------------

    private const string Catalog = "<</Type /Catalog /Pages 2 0 R>>";
    private const string Pages = "<</Type /Pages /Kids [3 0 R] /Count 1>>";
    private const string Page = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R>>";
    private const string Drawn = "BT (Hello) Tj ET";
    private static readonly string Content = RawPdf.Stream("", Encoding.ASCII.GetBytes(Drawn));

    /// <summary>A file of one page: catalog 1, page tree 2, page 3, content 4, then whatever else is given.</summary>
    private static byte[] OnePage(params string[] more) => RawPdf.Build("/Root 1 0 R", new[] { Catalog, Pages, Page, Content }.Concat(more).ToArray());

    private static string Text(byte[] file) => Encoding.Latin1.GetString(file);

    private static int At(byte[] file, string text)
    {
        int at = Text(file).IndexOf(text, StringComparison.Ordinal);
        True(at >= 0, $"the file contains \"{text}\"");
        return at;
    }

    /// <summary>The file with one piece of its text replaced. The piece must be there once.</summary>
    private static byte[] Edit(byte[] file, string from, string to)
    {
        string text = Text(file);
        int at = At(file, from);
        True(text.IndexOf(from, at + 1, StringComparison.Ordinal) < 0, $"\"{from}\" is in the file once");
        return Encoding.Latin1.GetBytes(text[..at] + to + text[(at + from.Length)..]);
    }

    private static void Save(PdfDocument doc) => doc.ToArray();

    /// <summary>For a file that opens without pages, which can be read and not saved: it is given one and saved.</summary>
    private static void SaveWithAPage(PdfDocument doc)
    {
        Equal(0, doc.Pages.Count, "pages the file was opened with:");
        Assert.Throws<InvalidOperationException>(doc.ToArray);
        doc.AddPage();
        doc.ToArray();
    }

    private static void ReadContent(PdfDocument doc)
    {
        foreach (var page in doc.Pages) _ = ContentOf(page);
    }

    private static (PdfWarningKind Kind, string Message, int? Object, long? Offset) W(PdfWarningKind kind, string message, int? obj = null, long? offset = null) =>
        (kind, message, obj, offset);

    /// <summary>
    /// Opens the file in the default mode, does something with it, and checks that the warnings are exactly the
    /// ones given, in their order. Then the same in strict mode, which must refuse with the message of the
    /// first of them.
    /// </summary>
    /// <param name="file">The damaged file.</param>
    /// <param name="reach">What makes the reader meet the damage, after opening. Saving reads everything.</param>
    /// <param name="expected">Every warning the file gives: its kind, message, object number and offset.</param>
    private static PdfDocument Repaired(byte[] file, Action<PdfDocument> reach, params (PdfWarningKind Kind, string Message, int? Object, long? Offset)[] expected)
    {
        var doc = PdfDocument.Open(file);
        reach(doc);
        var got = doc.Warnings;
        string listed = string.Join("\n", got.Select(w => $"  {w.Kind} object {w.ObjectNumber?.ToString() ?? "-"} offset {w.Offset?.ToString() ?? "-"}: {w.Message}"));
        True(got.Count == expected.Length, $"{expected.Length} warnings were expected and there are {got.Count}:\n{listed}");
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].Message, got[i].Message);
            Equal(expected[i].Kind, got[i].Kind, $"the kind of warning {i + 1}:");
            Equal(expected[i].Object, got[i].ObjectNumber, $"the object number of warning {i + 1}:");
            Equal(expected[i].Offset, got[i].Offset, $"the offset of warning {i + 1}:");
            Equal(got[i].Message, got[i].ToString(), "a warning prints as its message:");
            True(got[i].IsRepair, $"warning {i + 1} is a repair, as strict mode refuses the file for it");
        }

        // Strict mode: the same thing done to the same file is refused, at the moment the first damage is met.
        var refused = Assert.Throws<PdfFormatException>(() => reach(PdfDocument.Open(file, Strict)));
        Assert.Equal(expected[0].Message + StrictAdvice, refused.Message);

        // What is saved after a repair is a file of this library's own making: it says what was used in the
        // place of what was wrong, and needs no repair when it is opened again. Two things are copied as they
        // are, and stay as they were: the data of a stream, and XMP metadata that cannot be read.
        if (expected.All(e => e.Kind is not (PdfWarningKind.StreamNotDecoded or PdfWarningKind.MetadataNotUpdated)))
        {
            var again = PdfDocument.Open(doc.ToArray(), Strict);
            ReadContent(again);
            again.ToArray();
            Equal(doc.Pages.Count, again.Pages.Count, "the pages of the file that was saved:");
        }
        return doc;
    }

    // ---- one test for each kind of warning --------------------------------------------------------

    [Fact]
    public static void BytesBeforeTheHeaderAreReported()
    {
        // As when a web response was saved with its headers. Every place the file names has moved by as much,
        // so the places are counted from the header and the table is used (NUXPDF-77).
        byte[] file = After("HTTP/1.1 200 OK\r\n\r\n", OnePage());
        var doc = Repaired(file, Save, W(PdfWarningKind.HeaderMisplaced, BytesBefore(19) + FromItsHeader, offset: 0));
        Equal(1, doc.Pages.Count, "the page is found:");
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]), "with its content:");
    }

    [Fact]
    public static void ATableThatIsNotWhereTheFileSaysIsRebuiltAndReported()
    {
        byte[] file = Encoding.Latin1.GetBytes(Regex.Replace(Text(OnePage()), @"startxref\n\d+", "startxref\n7"));
        var doc = Repaired(file, Save,
            W(PdfWarningKind.CrossReferenceRebuilt,
                "The cross-reference table of the file, which says where each object is, could not be used: Byte 7, where the table should be, has neither a table (the word 'xref') nor a cross-reference stream. The objects were found by reading through the whole file instead."));
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]), "the content is read:");
    }

    [Fact]
    public static void ATableThatNamesTheWrongPlaceForAnObjectIsRebuiltWhenThatObjectIsReached()
    {
        // The table is one byte off for the content of the page. Nothing asks for that object when the file is
        // opened, so the file opens without a warning, in strict mode too.
        byte[] good = OnePage();
        int content = At(good, "4 0 obj");
        byte[] file = Edit(good, content.ToString("D10") + " 00000 n", (content + 1).ToString("D10") + " 00000 n");
        Equal(0, PdfDocument.Open(file).Warnings.Count, "nothing is known when the file has just been opened:");
        Equal(1, PdfDocument.Open(file, Strict).Pages.Count, "strict mode opens it:");

        var doc = Repaired(file, ReadContent,
            W(PdfWarningKind.CrossReferenceRebuilt,
                $"Object 4 could not be read from the place the cross-reference table gives for it: A whole number should stand at byte {content + 4}, and 'obj' does. The table was set aside, and the objects were found by reading through the whole file instead.", obj: 4));
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]), "the object is found by reading through the file:");
    }

    [Fact]
    public static void AFileWithoutItsTrailerIsReported()
    {
        // The file ends after its last object: the table and the trailer are gone.
        byte[] good = RawPdf.Build("/Root 1 0 R /Info 5 0 R", Catalog, Pages, Page, Content, "<</Title (Kept in the trailer only)>>");
        byte[] file = good[..At(good, "xref\n")];
        var doc = Repaired(file, Save,
            W(PdfWarningKind.CrossReferenceRebuilt,
                "The cross-reference table of the file, which says where each object is, could not be used: The file has no 'startxref' line, which says where the table is: the end of the file is missing or damaged. The objects were found by reading through the whole file instead."),
            W(PdfWarningKind.TrailerRepaired,
                "The file has no trailer that could be read, which is where a PDF names its document catalog. Object 1, which says it is a catalog, is used. What only the trailer names is not available: the document information (title, author and so on) and the file identifier.", obj: 1));
        Equal(1, doc.Pages.Count, "the page is found:");
        True(doc.Info.Title is null, "the title, which only the trailer led to, is not available");
    }

    [Fact]
    public static void ATrailerThatDoesNotNameTheCatalogIsReported()
    {
        // The same number of bytes, so every place the table names is right.
        byte[] good = RawPdf.Build("/Root 1 0 R /Info 5 0 R", Catalog, Pages, Page, Content, "<</Title (Kept)>>");
        byte[] file = Edit(good, "/Root 1 0 R", "/Roox 1 0 R");
        var doc = Repaired(file, Save,
            W(PdfWarningKind.CrossReferenceRebuilt,
                "The cross-reference table of the file, which says where each object is, could not be used: The trailer it leads to does not name the document catalog (/Root). The objects were found by reading through the whole file instead."),
            W(PdfWarningKind.TrailerRepaired,
                "The trailer of the file does not lead to a document catalog (its /Root is missing or damaged). Object 1, which says it is a catalog, is used.", obj: 1));
        Equal("Kept", doc.Info.Title, "what the rest of the trailer names is still there:");
    }

    [Fact]
    public static void AnObjectThatCannotBeReadIsNullAndReported()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Annots 5 0 R>>", Content, "[<</Subtype /Link>> )]");
        int bracket = At(file, ")]");
        string reason = $"The character ')' at byte {bracket} in object 5 cannot start a value.";
        Equal(0, PdfDocument.Open(file).Warnings.Count, "nothing is known when the file has just been opened:");

        var doc = Repaired(file, Save,
            W(PdfWarningKind.CrossReferenceRebuilt,
                $"Object 5 could not be read from the place the cross-reference table gives for it: {reason} The table was set aside, and the objects were found by reading through the whole file instead.", obj: 5),
            W(PdfWarningKind.ObjectUnreadable,
                $"Object 5 could not be read and is treated as null, so what it held is missing from the document: {reason}", obj: 5));
        True(doc.Pages[0].Dictionary.Get("Annots") is null, "the object is null");
        Equal(1, PdfDocument.Open(doc.ToArray()).Pages.Count, "and the document is saved without it:");
    }

    [Fact]
    public static void AnObjectInAnObjectStreamThatCannotBeReadIsNullAndReported()
    {
        // Object 6 is stored in object stream 5, as "<</Subtype /Link /Rect ]>>". The file has no table that
        // could say so, which is the other thing wrong with it: the objects in the stream are found by reading it.
        string stored = "6 0 <</Subtype /Link /Rect ]>>";
        byte[] good = RawPdf.Build("/Root 1 0 R", Catalog, Pages,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Annots 6 0 R>>", Content,
            RawPdf.Stream("/Type /ObjStm /N 1 /First 4", Encoding.ASCII.GetBytes(stored)));
        byte[] file = Edit(good, "startxref", "startxrex");
        var doc = Repaired(file, Save,
            W(PdfWarningKind.CrossReferenceRebuilt,
                "The cross-reference table of the file, which says where each object is, could not be used: The file has no 'startxref' line, which says where the table is: the end of the file is missing or damaged. The objects were found by reading through the whole file instead."),
            W(PdfWarningKind.ObjectUnreadable,
                $"Object 6, which is stored in object stream 5, could not be read and is treated as null, so what it held is missing from the document: The character ']' at byte {stored.IndexOf(']')} of the unpacked data of object stream 5 in object 6 cannot start a value.", obj: 6));
        True(doc.Pages[0].Dictionary.Get("Annots") is null, "the object is null");
    }

    [Fact]
    public static void ANumberThatIsNoNumberIsReadAsZeroAndReported()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Rotate 9-0>>", Content);
        var doc = Repaired(file, Save,
            W(PdfWarningKind.ObjectRepaired, $"'9-0' at byte {At(file, "9-0")} in object 3 starts like a number and is none. It is read as 0.", obj: 3, offset: At(file, "9-0")));
        Equal(0, doc.Pages[0].Rotation, "the number is read as 0:");
    }

    [Fact]
    public static void AHexadecimalStringWithOtherCharactersIsReported()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 5 0 R", Catalog, Pages, Page, Content, "<</Title <48 zz 69>>>");
        var doc = Repaired(file, Save,
            W(PdfWarningKind.ObjectRepaired,
                $"The hexadecimal string that starts at byte {At(file, "<48")} in object 5 holds characters that are not hexadecimal digits. They were left out.", obj: 5, offset: At(file, "<48")));
        Equal("Hi", doc.Info.Title, "the digits are read:");
    }

    [Theory]
    // The name of a form field: 32 bytes, which is one block and what it is encrypted with. A byte less leaves
    // no whole block.
    [InlineData("/T <b572b396b026bb280fc933acd10afba158e78166b6aae5ffda5c37e058e88095>", 9, "A string of object 9 is 31 bytes long, which data encrypted with AES cannot be: it comes in blocks of 16 bytes, two at least. It is read as empty.")]
    // The appearance string of a field: 48 bytes. A byte less leaves one block of the two.
    [InlineData("58b188f06c41bc2e7a5ee1c77a4>", 7, "A string of object 7 is 47 bytes long, which data encrypted with AES cannot be: it comes in blocks of 16 bytes, two at least. Its last 15 bytes were left out.")]
    public static void EncryptedDataOfALengthThatCannotBeRightIsReported(string hex, int obj, string message)
    {
        // A file protected with AES, with the last byte of one string taken away. Two spaces stand in for its
        // two digits, so that every place the table names stays right.
        byte[] file = Edit(File.ReadAllBytes(Asset("enc-aes128.pdf")), hex, hex[..^3] + "  >");
        var doc = PdfDocument.Open(file, "owner");
        doc.ToArray();
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.ObjectRepaired, warning.Kind);
        Assert.Equal(message, warning.Message);
        Equal(obj, warning.ObjectNumber);

        var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, new PdfOpenOptions { Password = "owner", Strict = true }).ToArray());
        Assert.Equal(warning.Message + StrictAdvice, refused.Message);
    }

    [Theory]
    [InlineData("/Length 16>>", "/Length 99>>", "The stream of object 4 does not end where its /Length of 99 says.")]
    [InlineData("/Length 16>>", "/Length  7>>", "The stream of object 4 does not end where its /Length of 7 says.")]
    [InlineData("/Length 16>>", "/Lengtx 16>>", "The stream of object 4 does not say how long it is: it has no usable /Length.")]
    public static void AStreamWhoseLengthIsWrongIsFoundByItsEndAndReported(string from, string to, string wrong)
    {
        byte[] file = Edit(OnePage(), from, to);
        int data = At(file, Drawn), end = At(file, "\nendstream") + 1;
        Equal(0, PdfDocument.Open(file).Warnings.Count, "nothing is known when the file has just been opened:");
        var doc = Repaired(file, ReadContent,
            W(PdfWarningKind.StreamLengthRepaired,
                $"{wrong} Its end was taken to be the next 'endstream', at byte {end}, which makes it 16 bytes long. If its data holds that word, it is cut short there.", obj: 4, offset: data));
        Equal(Drawn + "\n", ContentOf(doc.Pages[0]), "the data is whole:");
    }

    private static byte[] Deflated(string text)
    {
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) z.Write(Encoding.ASCII.GetBytes(text));
        return packed.ToArray();
    }

    /// <summary>Text for the content of a page that does not compress to a few bytes: half of its compressed data is about half of it.</summary>
    private static readonly string LongContent = string.Join("\n", Enumerable.Range(0, 400).Select(i => $"BT ({i * 7919 % 10007}) Tj ET"));

    private static byte[] WithContent(string entries, byte[] data) => RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, RawPdf.Stream(entries, data));

    private static byte[] Unpacked(PdfDocument doc) => ((PdfStream)doc.Pages[0].Dictionary.Get("Contents")!).Decode();

    [Fact]
    public static void CompressedDataThatIsCutShortIsUnpackedAsFarAsItGoesAndReported()
    {
        byte[] packed = Deflated(LongContent);
        byte[] file = WithContent("/Filter /FlateDecode", packed[..(packed.Length / 2)]);
        Equal(0, PdfDocument.Open(file).Warnings.Count, "nothing is known when the file has just been opened:");
        var opened = PdfDocument.Open(file);
        opened.ToArray();
        Equal(0, opened.Warnings.Count, "saving copies the data of a stream as it is, and does not unpack it:");

        int unpacked = Unpacked(opened).Length;
        True(unpacked > 100 && unpacked < LongContent.Length, $"part of the data is unpacked ({unpacked} of {LongContent.Length} bytes)");
        var doc = Repaired(file, ReadContent,
            W(PdfWarningKind.StreamNotDecoded,
                $"The data of the stream of object 4 is damaged: its compressed data is cut short. What could be unpacked of it is used, which is {unpacked} bytes.", obj: 4));

        // Unpacked a second time, it is the same damage: the list has it once.
        ReadContent(doc);
        doc.Pages[0].Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 0, 0, 10, 10);
        doc.ToArray();
        Equal(1, doc.Warnings.Count, "the same damage is listed once:");
    }

    [Fact]
    public static void CompressedDataThatLostOnlyItsLastBytesIsReported()
    {
        // Everything unpacks, and the checksum at the end is not all there: the data stops four bytes early.
        byte[] packed = Deflated(LongContent);
        byte[] file = WithContent("/Filter /FlateDecode", packed[..^3]);
        Repaired(file, ReadContent,
            W(PdfWarningKind.StreamNotDecoded,
                $"The data of the stream of object 4 is damaged: its compressed data is cut short. What could be unpacked of it is used, which is {LongContent.Length} bytes.", obj: 4));
    }

    [Fact]
    public static void CompressedDataWithAChangedByteIsUnpackedAsFarAsItGoesAndReported()
    {
        byte[] packed = Deflated(LongContent);
        for (int i = packed.Length / 2; i < packed.Length / 2 + 40; i++) packed[i] = 0xFF;
        byte[] file = WithContent("/Filter /FlateDecode", packed);
        int unpacked = Unpacked(PdfDocument.Open(file)).Length;
        True(unpacked < LongContent.Length, $"not all of the data is unpacked ({unpacked} of {LongContent.Length} bytes)");
        Repaired(file, ReadContent,
            W(PdfWarningKind.StreamNotDecoded,
                $"The data of the stream of object 4 is damaged: its compressed data is damaged or cut short. What could be unpacked of it is used, which is {unpacked} bytes.", obj: 4));
    }

    [Fact]
    public static void CompressedDataWithoutItsHeaderIsUnpackedAndReported()
    {
        // The two bytes a zlib stream starts with are wrong. What follows them is whole.
        byte[] packed = Deflated(LongContent);
        packed[0] = 0; packed[1] = 0;
        byte[] file = WithContent("/Filter /FlateDecode", packed);
        var doc = Repaired(file, ReadContent,
            W(PdfWarningKind.StreamNotDecoded,
                $"The data of the stream of object 4 is damaged: its compressed data has no proper start. What could be unpacked of it is used, which is {LongContent.Length} bytes.", obj: 4));
        Equal(LongContent, Encoding.ASCII.GetString(Unpacked(doc)), "all of it is unpacked:");
    }

    [Fact]
    public static void CompressedDataThatIsWholeIsNotReportedWhateverComesAfterIt()
    {
        // Sizes on both sides of what the decompressor reads at a time, with and without bytes after the end
        // of the compressed data, which a wrong /Length brings along. None of it is damage.
        var rng = new Random(27);
        foreach (int size in new[] { 1, 16, 5000, 8180, 8181, 8192, 8200, 16370, 40_000, 300_000 })
        {
            var data = new byte[size];
            rng.NextBytes(data);   // random bytes do not compress, so the compressed size is close to this one
            using var stream = new MemoryStream();
            using (var z = new ZLibStream(stream, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
            byte[] packed = stream.ToArray();
            foreach (byte[] stored in new[] { packed, packed.Concat(new byte[] { 13, 10 }).ToArray(), packed.Concat(new byte[5000]).ToArray() })
            {
                var doc = PdfDocument.Open(WithContent("/Filter /FlateDecode", stored), Strict);
                True(Unpacked(doc).AsSpan().SequenceEqual(data), $"{size} bytes come back as they went in");
                Equal(0, doc.Warnings.Count);
            }
        }

        // A stream that names the compression and has no data at all: there was nothing to compress.
        var empty = PdfDocument.Open(WithContent("/Filter /FlateDecode", Array.Empty<byte>()), Strict);
        Equal(0, Unpacked(empty).Length);
        empty.Pages[0].Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 0, 0, 10, 10);
        empty.ToArray();
        Equal(0, empty.Warnings.Count);
    }

    [Theory]
    [InlineData("/Filter /ASCIIHexDecode", "48 65 zz 6C 6F>", "its hexadecimal data holds characters that are not hexadecimal digits, which were left out", 4)]
    [InlineData("/Filter /ASCII85Decode", "87cUR{D]i,\"Ebo80~>", "its ASCII85 data holds characters or groups that the encoding does not have, which were left out or cut", 12)]
    [InlineData("/Filter /RunLengthDecode", "\u0004Hello\u0005ab", "its run-length data ends in the middle of a run", 7)]
    [InlineData("/Filter /FlateDecode /DecodeParms <</Predictor 12 /Columns 4>>", "PNG rows", "its data ends in the middle of a row", 8)]
    public static void OtherPackedDataThatIsDamagedIsReported(string entries, string stored, string damage, int length)
    {
        // For the last case: two rows of four bytes, each with the byte before it that says how the row was
        // prepared, and three bytes of a third row.
        byte[] data = stored == "PNG rows" ? Deflated("\0abcd\0efgh\0ij") : Encoding.Latin1.GetBytes(stored);
        byte[] file = WithContent(entries, data);
        var doc = PdfDocument.Open(file);
        Equal(length, Unpacked(doc).Length, "what could be unpacked is given:");
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.StreamNotDecoded, warning.Kind);
        Equal(4, warning.ObjectNumber);
        Assert.Equal($"The data of the stream of object 4 is damaged: {damage}. What could be unpacked of it is used, which is {length} bytes.", warning.Message);
        var refused = Assert.Throws<PdfFormatException>(() => Unpacked(PdfDocument.Open(file, Strict)));
        Assert.Equal(warning.Message + StrictAdvice, refused.Message);
    }

    [Theory]
    [InlineData("/Filter /ASCIIHexDecode", "48 65 6C 6C 6F", "Hello")]             // no '>' after it
    [InlineData("/Filter /ASCII85Decode", "87cURD]i,\"Ebo80", "Hello World!")]     // no '~>' after it
    [InlineData("/Filter /RunLengthDecode", "\u0004Hello", "Hello")]                // no end mark after it
    public static void PackedDataWithoutItsEndMarkIsWholeAndNotReported(string entries, string stored, string text)
    {
        var doc = PdfDocument.Open(WithContent(entries, Encoding.Latin1.GetBytes(stored)), Strict);
        Equal(text, Encoding.Latin1.GetString(Unpacked(doc)));
        Equal(0, doc.Warnings.Count);
    }

    [Fact]
    public static void ContentThatCannotBeUnpackedIsReportedWhenThePageIsDrawnOn()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, RawPdf.Stream("/Filter /NoSuchDecode", Encoding.ASCII.GetBytes(Drawn)));
        static void Draw(PdfDocument doc)
        {
            doc.Pages[0].Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 0, 0, 10, 10);
            doc.ToArray();
        }
        var doc = Repaired(file, Draw,
            W(PdfWarningKind.StreamNotDecoded,
                "The content of page 1 could not be read: The stream of object 4 is packed with the filter 'NoSuchDecode', which NuxPdf cannot unpack. The content stays as it is. NuxPdf could not see whether it leaves the page turned, moved or scaled, so what is drawn over it may come out turned, moved, scaled or in other colors.", obj: 3));
        True(Text(doc.ToArray()).Contains(Drawn), "the content is still in the saved file");
    }

    [Fact]
    public static void SomethingInThePageTreeThatIsNotAPageIsSkippedAndReported()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 5 0 R 12] /Count 3>>", Page, Content, "42");
        var doc = Repaired(file, Save,
            W(PdfWarningKind.PageTreeNodeSkipped,
                "Entry 2 in the list of pages (/Kids) of object 2 is object 5, which is a number, not a page or a group of pages. It was skipped, so the document may have fewer pages than the file was meant to have.", obj: 5),
            W(PdfWarningKind.PageTreeNodeSkipped,
                "Entry 3 in the list of pages (/Kids) of object 2 is a number, not a page or a group of pages. It was skipped, so the document may have fewer pages than the file was meant to have."));
        Equal(1, doc.Pages.Count, "the page that is one is there:");
    }

    [Fact]
    public static void APageThatIsListedTwiceIsUsedOnceAndReported()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 3 0 R] /Count 2>>", Page, Content);
        var doc = Repaired(file, Save,
            W(PdfWarningKind.PageTreeNodeSkipped,
                "The page tree lists object 3 more than once. It is used where it comes first and was skipped after that, so the document may have fewer pages than a viewer shows for the file.", obj: 3));
        Equal(1, doc.Pages.Count);
    }

    [Fact]
    public static void AGroupOfPagesWithoutItsListIsReported()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 5 0 R] /Count 2>>", Page, Content, "<</Type /Pages /Parent 2 0 R /Count 1>>");
        var doc = Repaired(file, Save,
            W(PdfWarningKind.PageTreeNodeSkipped,
                "A group of pages in the page tree (object 5) has no list of the pages in it: its /Kids is missing or is not an array. It adds no pages to the document.", obj: 5));
        Equal(1, doc.Pages.Count);
    }

    [Fact]
    public static void ACatalogWithoutAPageTreeIsReported()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Lang (en)>>");
        var doc = Repaired(file, SaveWithAPage,
            W(PdfWarningKind.PageTreeNodeSkipped,
                "The document catalog does not lead to the pages of the document: its /Pages is missing or is not a dictionary. The document was opened without pages."));
        Equal(1, doc.Pages.Count);
    }

    [Theory]
    [InlineData("")]                         // no box at all
    [InlineData(" /MediaBox [0 0 200]")]     // three numbers
    [InlineData(" /MediaBox [0 0 /A 300]")]  // not four numbers
    [InlineData(" /CropBox 7")]              // a crop box is no substitute when it is no box either
    public static void APageWithoutASizeGetsLetterSizeAndIsReported(string box)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, $"<</Type /Page /Parent 2 0 R /Contents 4 0 R{box}>>", Content);
        var doc = Repaired(file, Save,
            W(PdfWarningKind.PageSizeAssumed,
                "Page 1 (object 3) does not say how large it is: neither it nor a node above it in the page tree has a /MediaBox of four numbers. The size of US Letter, 612 by 792 points, is used for it.", obj: 3));
        Equal(612.0, doc.Pages[0].Width);
        Equal(792.0, doc.Pages[0].Height);
        // The page is given the size that is used for it, so the file that is saved says it.
        var saved = PdfDocument.Open(doc.ToArray(), Strict);
        Equal(612.0, saved.Pages[0].Width);
        Equal(792.0, saved.Pages[0].Height);
        True(saved.Pages[0].Dictionary.GetArray("MediaBox") is { Count: 4 }, "the saved page has its /MediaBox");
    }

    [Fact]
    public static void ACropBoxThatIsNoBoxIsPassedOverWithoutAWarning()
    {
        // The page is then shown whole. Nothing is lost by that, so nothing is reported.
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /CropBox [1 2] /Contents 4 0 R>>", Content);
        var doc = PdfDocument.Open(file, Strict);
        doc.ToArray();
        Equal(200.0, doc.Pages[0].Width);
        Equal(300.0, doc.Pages[0].Height);
        Equal(0, doc.Warnings.Count);
    }

    private const string NoMediaBox = "neither it nor a node above it in the page tree has a /MediaBox of four numbers";
    private const string OwnMediaBox = "its own /MediaBox is not four numbers, and it stands in place of the /MediaBox that a node above it in the page tree has";

    [Fact]
    public static void APageWhoseOwnMediaBoxIsNoBoxGetsLetterSizeAndTheWarningSaysThatItsGroupHasOne()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R] /Count 1 /MediaBox [0 0 400 500]>>", "<</Type /Page /Parent 2 0 R /Contents 4 0 R /MediaBox [1 2 3]>>", Content);
        var doc = Repaired(file, Save,
            W(PdfWarningKind.PageSizeAssumed, $"Page 1 (object 3) does not say how large it is: {OwnMediaBox}. The size of US Letter, 612 by 792 points, is used for it.", obj: 3));
        Equal(612.0, doc.Pages[0].Width);
        Equal(792.0, doc.Pages[0].Height);
    }

    [Theory]   // NUXPDF-77
    [InlineData("", " /CropBox [10 20 210 320]", NoMediaBox)]
    [InlineData("", " /CropBox [10 20 210 320] /MediaBox [0 0 200]", NoMediaBox)]
    [InlineData("", " /MediaBox [5 5 5 5] /CropBox [10 20 210 320]", "its /MediaBox spans no area")]
    [InlineData(" /CropBox [10 20 210 320]", "", NoMediaBox)]                       // the crop box comes from the group of pages
    [InlineData(" /CropBox [10 20 210 320] /MediaBox 7", "", NoMediaBox)]
    // A box of the page's own that is no box stands in place of the one its group has, and the warning says there is one.
    [InlineData(" /MediaBox [0 0 400 500]", " /MediaBox [1 2 3] /CropBox [10 20 210 320]", OwnMediaBox)]
    public static void APageWithACropBoxAndNoMediaBoxGetsTheCropBoxAsItsMediaBoxAndIsReported(string ofTheGroup, string ofThePage, string why)
    {
        // The crop box says which part of the sheet is shown, the media box how large the sheet is, and a page
        // has to have the second. The page is shown as its crop box says, so that is the sheet it is given.
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, $"<</Type /Pages /Kids [3 0 R] /Count 1{ofTheGroup}>>", $"<</Type /Page /Parent 2 0 R /Contents 4 0 R{ofThePage}>>", Content);
        var doc = Repaired(file, Save,
            W(PdfWarningKind.PageSizeAssumed,
                $"Page 1 (object 3) does not say how large its sheet is: {why}. It does say which part is shown, with its /CropBox of [10 20 210 320]. That box is used as its /MediaBox as well, so the page is shown as before.", obj: 3));
        Equal(200.0, doc.Pages[0].Width);
        Equal(300.0, doc.Pages[0].Height);
        // The media box is a box of its own: changing one of the two does not change the other.
        True(!ReferenceEquals(doc.Pages[0].Dictionary.GetArray("MediaBox"), doc.Pages[0].Dictionary.GetArray("CropBox")), "the two boxes are two arrays");
        // The file that is saved has both boxes, and needs no repair.
        var saved = PdfDocument.Open(doc.ToArray(), Strict);
        foreach (string box in new[] { "MediaBox", "CropBox" })
            Assert.Equal(new[] { 10.0, 20, 210, 320 }, saved.Pages[0].Dictionary.GetArray(box)!.Items.Select(item => ((PdfNumber)item).Value));
        Equal(200.0, saved.Pages[0].Width);
        Equal(300.0, saved.Pages[0].Height);
        saved.ToArray();
        Equal(0, saved.Warnings.Count);
    }

    [Fact]
    public static void APageWithBothBoxesKeepsBoth()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 400 500] /CropBox [10 20 210 320] /Contents 4 0 R>>", Content);
        var doc = PdfDocument.Open(file, Strict);
        var saved = PdfDocument.Open(doc.ToArray(), Strict);
        Equal(0, doc.Warnings.Count);
        Assert.Equal(new[] { 0.0, 0, 400, 500 }, saved.Pages[0].Dictionary.GetArray("MediaBox")!.Items.Select(item => ((PdfNumber)item).Value));
        Assert.Equal(new[] { 10.0, 20, 210, 320 }, saved.Pages[0].Dictionary.GetArray("CropBox")!.Items.Select(item => ((PdfNumber)item).Value));
        Equal(200.0, saved.Pages[0].Width);
    }

    [Fact]
    public static void MetadataThatCannotBeReadIsWrittenBackAndReported()
    {
        const string packet = "This is not XML.";
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 6 0 R", "<</Type /Catalog /Pages 2 0 R /Metadata 5 0 R>>", Pages, Page, Content,
            RawPdf.Stream("/Type /Metadata /Subtype /XML", Encoding.ASCII.GetBytes(packet)), "<</Title (Old)>>");
        static void ChangeAndSave(PdfDocument doc)
        {
            doc.Info.Title = "New";
            doc.ToArray();
        }
        Equal(0, PdfDocument.Open(file).Warnings.Count, "nothing is known when the file has just been opened:");
        var doc = Repaired(file, ChangeAndSave,
            W(PdfWarningKind.MetadataNotUpdated,
                "The XMP metadata of the file could not be read, so saving did not bring it up to date with the document information. It is not well-formed XML with RDF in it, or it is written in a way that NuxPdf leaves alone: with a document type declaration, with elements nested more than 100 deep, or in another encoding than its XML declaration names. It was written back exactly as it was: the title, author and dates in it may now differ from those in the document information. What was changed or cleared there may still be in it as it was: Title.", obj: 5));
        byte[] saved = doc.ToArray();
        True(Text(saved).Contains(packet), "the packet is written back as it was");
        Equal("New", PdfDocument.Open(saved).Info.Title, "and the document information has the new title:");
        Equal(1, doc.Warnings.Count, "saved twice, it is the same warning once:");
    }

    [Fact]
    public static void BookmarksThatAreNotLinkedAndCountedByTheRulesAreRepaired()
    {
        // The root of the bookmarks, object 5, does not say which bookmark is its last, and counts two where
        // one shows. OutlineTests has the other ways in which bookmarks are damaged.
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /Outlines 5 0 R>>", Pages, Page, Content,
            "<</Type /Outlines /First 6 0 R /Count 2>>", "<</Title (Only) /Parent 5 0 R /Dest [3 0 R /Fit]>>");
        Equal(0, PdfDocument.Open(file).Warnings.Count, "the bookmarks are not read when the file is opened:");
        var doc = Repaired(file, read => _ = read.Outline,
            W(PdfWarningKind.OutlineRepaired, "The entries that link the bookmarks of the file to each other (/First, /Last, /Next, /Prev and /Parent) do not all lead where they have to: an entry is missing or leads elsewhere, a list of bookmarks goes round in a circle, or a bookmark is listed twice. The number of such entries is 1, and the first is in object 5. Each bookmark is shown once, where it was found first, and the entries are put right when the document is saved.", obj: 5),
            W(PdfWarningKind.OutlineRepaired, "The numbers that say how many bookmarks show beneath a bookmark, or in all (/Count), are not all the numbers there are. The number of them that differ is 1, and the first is in object 5. Whether a bookmark is open or closed is taken from the sign of its number, and the numbers are put right when the document is saved.", obj: 5));
        Equal("Only", doc.Outline.Items.Single().Title, "the bookmark is there:");
        Equal(1, PdfDocument.Open(doc.ToArray(), Strict).Catalog.GetDict("Outlines")!.GetInt("Count"), "and the file that is saved counts it once:");
    }

    [Fact]
    public static void WhatIsNoBookmarkIsLeftOutOfTheBookmarks()
    {
        // The list of bookmarks goes on from its one bookmark to the document information, object 7, which has a
        // title as a bookmark has.
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 7 0 R", "<</Type /Catalog /Pages 2 0 R /Outlines 5 0 R>>", Pages, Page, Content,
            "<</Type /Outlines /First 6 0 R /Last 6 0 R /Count 1>>", "<</Title (Only) /Parent 5 0 R /Next 7 0 R>>", "<</Title (About the file)>>");
        var doc = Repaired(file, Save,
            W(PdfWarningKind.OutlineItemSkipped, "The bookmarks of the file list what cannot be a bookmark, such as a page, the document catalog, a stream or a number. The number of such things is 1, and the first is object 7. Each was left out, and with it the bookmarks that only it led to.", obj: 7));
        Equal(1, doc.Outline.Items.Count, "the bookmark before it is there:");
        Equal("About the file", doc.Info.Title, "the document information is as it was:");
        True(doc.Trailer.GetDict("Info")!.Get("Prev") is null && doc.Outline.Items[0].Dictionary.Get("Next") is null, "nothing was written into it, and the bookmark no longer leads to it");
    }

    [Fact]
    public static void TheListKeepsTheFirstThousandWarningsAndSaysHowManyMoreThereWere()
    {
        // A page tree that lists 1,200 things that are not pages after the one that is.
        string junk = string.Concat(Enumerable.Repeat(" 0", 1200));
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, $"<</Type /Pages /Kids [3 0 R{junk}] /Count 1>>", Page, Content);
        var doc = PdfDocument.Open(file);
        var warnings = doc.Warnings;
        Equal(1001, warnings.Count, "the first thousand and one more:");
        True(warnings.Take(1000).All(w => w.Kind == PdfWarningKind.PageTreeNodeSkipped), "the first thousand are the warnings themselves");
        Assert.StartsWith("Entry 2 in the list of pages", warnings[0].Message);
        Assert.StartsWith("Entry 1001 in the list of pages", warnings[999].Message);
        Equal(PdfWarningKind.WarningsOmitted, warnings[1000].Kind);
        Assert.Equal("200 more warnings were left out: the list keeps the first 1,000. A file with this many is damaged throughout.", warnings[1000].Message);
        True(warnings[1000].ObjectNumber is null && warnings[1000].Offset is null, "the last one is about no one object");
        Equal(1, doc.Pages.Count, "the document opens all the same:");

        var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict));
        Assert.Equal(warnings[0].Message + StrictAdvice, refused.Message);
    }

    [Fact]
    public static void EveryKindOfWarningHasATestHere()
    {
        // A kind that is added gets a test with a damaged file, like the ones in this class, and is named there.
        // MissingCharacter and ScriptNotSupported are about drawn text, not a damaged file: MissingCharacterTests and
        // ScriptTests have their tests.
        // Nor is AttachmentsNotImported, which is about sound files: AttachmentImportTests has its tests. Nor AnnotationsNotDrawn: PlacedPageTests.
        // The two kinds of an XFA form are no damage either, nor is a field that was not drawn, or not in full: XfaFormTests,
        // NamesTheFontLacksTests and CutFormValueTests have theirs, and a value the form does not allow: FieldOptionTests. Nor is Thai in a field of several lines: ThaiInAFieldOfSeveralLinesTests. Usage rights that a save took out are none: UsageRightsTests. Nor is a signature that a save broke: BrokenSignatureTests. Nor is a code drawn too small: QrCodeTests, or one with GS1 content as plain text: Gs1Tests. Nor a chart with names that have no room: ChartTests. Nor are pages without tags beside others: ImportTagsTests. Nor is a file that no longer says that it is PDF/A: PdfAMarkTests. Nor is a photo that was not made smaller, whose damage is its own: MaxImageResolutionTests. Nor a font whose weights cannot be read: FontWeightTests. Nor is a stamp without room for its text: CommentTests. Nor is text that was turned by hand: RightToLeftTextTests.
        string source = string.Concat(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."), "DamagedFileTests*.cs").Select(File.ReadAllText));
        foreach (var kind in Enum.GetValues<PdfWarningKind>())
            True(source.Contains("W(PdfWarningKind." + kind + ",", StringComparison.Ordinal) || kind is PdfWarningKind.WarningsOmitted or PdfWarningKind.MissingCharacter or PdfWarningKind.ScriptNotSupported or PdfWarningKind.AttachmentsNotImported or PdfWarningKind.XfaFormNotRead or PdfWarningKind.XfaFormRemoved or PdfWarningKind.UsageRightsRemoved or PdfWarningKind.FieldValueCut or PdfWarningKind.FieldNotDrawn or PdfWarningKind.FieldValueNotAllowed or PdfWarningKind.AnnotationsNotDrawn or PdfWarningKind.BarcodeTooSmall or PdfWarningKind.ChartIncomplete or PdfWarningKind.ConformanceMarkRemoved or PdfWarningKind.SignatureBroken or PdfWarningKind.ImageIncomplete or PdfWarningKind.Gs1ContentAsText or PdfWarningKind.FontWeightNotDrawn or PdfWarningKind.TagsIncomplete or PdfWarningKind.CommentTextCut or PdfWarningKind.TextLooksReversed or PdfWarningKind.FieldMayShowEmpty,
                $"a test above damages a file so that it gives a {kind} warning");
    }

    // ---- what the list is like ----------------------------------------------------------------------

    [Fact]
    public static void AListThatWasReadDoesNotChangeWhenWarningsComeIn()
    {
        byte[] file = Edit(Edit(OnePage(), "/Length 16>>", "/Length 99>>"), "/MediaBox [0 0 200 300]", "/MediaBox [0 - 200 300]");
        var doc = PdfDocument.Open(file);
        var atOpen = doc.Warnings;
        Equal(1, atOpen.Count, "what is wrong with the page is known when the file is open:");
        True(ReferenceEquals(atOpen, doc.Warnings), "while nothing comes in, the same list is given");

        ReadContent(doc);
        Equal(2, doc.Warnings.Count, "reading the content finds what is wrong with it:");
        Equal(1, atOpen.Count, "the list that was read earlier is as it was:");
        Equal(atOpen[0], doc.Warnings[0], "and the new list starts with what the old one had:");
        Assert.Throws<NotSupportedException>(() => ((IList<PdfWarning>)doc.Warnings).Clear());
    }

    [Fact]
    public static void TheSameFileGivesEqualWarnings()
    {
        byte[] file = Edit(Edit(OnePage(), "/Length 16>>", "/Length 99>>"), "/MediaBox [0 0 200 300]", "/MediaBox [0 - 200 300]");
        var one = PdfDocument.Open(file);
        var other = PdfDocument.Open(new MemoryStream(file), new PdfOpenOptions());
        one.ToArray();
        other.ToArray();
        Equal(2, one.Warnings.Count);
        True(one.Warnings.SequenceEqual(other.Warnings), "two documents opened from the same bytes list equal warnings");
        True(!ReferenceEquals(one.Warnings[0], other.Warnings[0]), "they are not the same objects");
        Equal(one.Warnings[0].GetHashCode(), other.Warnings[0].GetHashCode(), "equal warnings have equal hash codes:");
        True(one.Warnings[0].Equals((object)other.Warnings[0]), "Equals(object) agrees");
        True(!one.Warnings[0].Equals(one.Warnings[1]) && !one.Warnings[0].Equals(null), "different warnings are not equal");
    }

    [Fact]
    public static void WarningsAreWrittenTheSameWayUnderEveryCulture()
    {
        // 12,345 bytes of padding move the content beyond byte 10,000: a culture must not put its own
        // separators into the numbers of a message.
        string padding = "% " + new string('x', 12345);
        byte[] file = Edit(RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, padding.Length > 0 ? "<</Padding (" + padding + ")>>" : "", Content.Replace("/Length 16", "/Length 99")), "/Contents 4 0 R", "/Contents 5 0 R");
        var before = CultureInfo.CurrentCulture;
        try
        {
            var messages = new List<string>();
            foreach (string culture in new[] { "en-US", "de-DE", "fr-FR", "ar-SA", "hi-IN" })
            {
                CultureInfo.CurrentCulture = new CultureInfo(culture);
                var doc = PdfDocument.Open(file);
                ReadContent(doc);
                messages.Add(Assert.Single(doc.Warnings).Message);
                var refused = Assert.Throws<PdfFormatException>(() => ReadContent(PdfDocument.Open(file, Strict)));
                Assert.Equal(messages[^1] + StrictAdvice, refused.Message);
            }
            True(messages.Distinct().Count() == 1, "the message is the same under every culture: " + string.Join(" | ", messages.Distinct()));
            Assert.Matches(@"at byte 12\d\d\d, which makes it 16 bytes long", messages[0]);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public static void ADocumentThatWasMadeHereHasNoWarnings()
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 0, 0, 10, 10);
        Equal(0, doc.Warnings.Count);
        doc.ToArray();
        Equal(0, doc.Warnings.Count);
    }

    [Fact]
    public static void WarningsStayWithTheDocumentTheyWereFoundIn()
    {
        // The pages of a damaged file are imported. What is wrong with the file is found while its objects are
        // copied, and is listed for the file, not for the document the pages go to.
        byte[] file = Edit(OnePage(), "/Length 16>>", "/Length 99>>");
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        target.ImportPages(source);
        target.ToArray();
        Equal(PdfWarningKind.StreamLengthRepaired, Assert.Single(source.Warnings).Kind);
        Equal(0, target.Warnings.Count, "the document that took the pages has no warnings of its own:");

        // In strict mode the import is where the damage is met, so that is what throws.
        var strict = PdfDocument.Open(file, Strict);
        var refused = Assert.Throws<PdfFormatException>(() => new PdfDocument().ImportPages(strict));
        Assert.Equal(source.Warnings[0].Message + StrictAdvice, refused.Message);
    }

    // ---- strict mode --------------------------------------------------------------------------------

    [Fact]
    public static void StrictModeRefusesAgainWhenTheDamagedObjectIsAskedForAgain()
    {
        // An object that could not be read in strict mode does not quietly become null the second time.
        byte[] file = Edit(OnePage(), "/Length 16>>", "/Length 99>>");
        var doc = PdfDocument.Open(file, Strict);
        string first = Assert.Throws<PdfFormatException>(() => ReadContent(doc)).Message;
        Equal(first, Assert.Throws<PdfFormatException>(() => ReadContent(doc)).Message, "asked for again, it is refused again:");
        Equal(first, Assert.Throws<PdfFormatException>(() => doc.ToArray()).Message, "and saving is refused too:");
        Equal(0, doc.Warnings.Count, "a strict document lists no warnings: it throws them");
    }

    [Fact]
    public static void StrictModeOpensAGoodFileThroughEveryOverload()
    {
        byte[] file = OnePage();
        string path = Path.Combine(Path.GetTempPath(), "nuxpdf-strict-" + Guid.NewGuid().ToString("N") + ".pdf");
        File.WriteAllBytes(path, file);
        try
        {
            foreach (var doc in new[] { PdfDocument.Open(file, Strict), PdfDocument.Open(new MemoryStream(file), Strict), PdfDocument.Open(path, Strict) })
            {
                Equal(Drawn + "\n", ContentOf(doc.Pages[0]));
                doc.ToArray();
                Equal(0, doc.Warnings.Count);
            }
            byte[] damaged = Edit(file, "/Type /Page /Parent 2 0 R /MediaBox [0 0 200 300]", "/Type /Page /Parent 2 0 R /MediaBox [0 - 200 300]");
            File.WriteAllBytes(path, damaged);
            Assert.Throws<PdfFormatException>(() => PdfDocument.Open(damaged, Strict));
            Assert.Throws<PdfFormatException>(() => PdfDocument.Open(new MemoryStream(damaged), Strict));
            Assert.Throws<PdfFormatException>(() => PdfDocument.Open(path, Strict));
            // The overloads that take a password are not strict.
            Equal(1, PdfDocument.Open(damaged).Warnings.Count);
            Equal(1, PdfDocument.Open(new MemoryStream(damaged), "").Warnings.Count);
            Equal(1, PdfDocument.Open(path, "").Warnings.Count);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public static void TheOptionsCarryThePassword()
    {
        byte[] file = File.ReadAllBytes(Asset("enc-aes256.pdf"));
        var options = new PdfOpenOptions { Password = "owner", Strict = true };
        // One options object for any number of files.
        for (int i = 0; i < 2; i++)
        {
            var doc = PdfDocument.Open(file, options);
            True(doc.Security.WasEncrypted && doc.Security.HasOwnerAccess, "opened with the owner password");
            Equal(3, doc.Form.Fields.Count);
        }
        True(!PdfDocument.Open(new MemoryStream(file), new PdfOpenOptions { Password = "user" }).Security.HasOwnerAccess, "the user password opens it for reading");
        Throws<PdfPasswordException>(() => PdfDocument.Open(file, new PdfOpenOptions()));
        Throws<PdfPasswordException>(() => PdfDocument.Open(file, new PdfOpenOptions { Password = "nope", Strict = true }));

        var defaults = new PdfOpenOptions();
        Equal("", defaults.Password, "no password by default:");
        True(!defaults.Strict, "not strict by default");
        Equal(0, WritableMembers(typeof(PdfOpenOptions)).Count, "options do not change once they are made, so one object can be used on many threads:");
        Equal(0, WritableMembers(typeof(PdfWarning)).Count, "a warning does not change either:");
    }

    // ---- messages a developer meets when a file cannot be opened at all -----------------------------

    [Fact]
    public static void TheMessagesOfFilesThatCannotBeOpenedSayWhatIsWrong()
    {
        static string Refusal(byte[] file, string password = "") => Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, password)).Message;

        Assert.Equal("This is not a PDF file: the header '%PDF-', which a PDF starts with, is not within its first 1,024 bytes.",
            Refusal(Encoding.ASCII.GetBytes("<html><body>Not found</body></html>")));
        Assert.Equal("This is not a PDF file: there is nothing in it, not a single byte.", Refusal(Array.Empty<byte>()));
        Assert.Equal("The file has no document catalog, which is what leads to its pages: none is named by its trailer, and none was found among its objects. The file is damaged beyond repair, or most of it is missing.",
            Refusal(Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<</Type /Cat")));

        // A page tree that leads back into itself without end.
        var nested = new List<string> { Catalog };
        for (int i = 2; i < 110; i++) nested.Add($"<</Type /Pages /Kids [{i + 1} 0 R]>>");
        nested.Add(Page);
        Assert.Equal("The page tree of the file is nested more than 100 levels deep, which no real file is. NuxPdf does not open such a file.",
            Refusal(RawPdf.Build("/Root 1 0 R", nested.ToArray())));

        byte[] protectedFile = File.ReadAllBytes(Asset("enc-rc4.pdf"));
        Assert.Equal("The file says it is encrypted (its trailer has /Encrypt), but its encryption dictionary, which says how, is missing or damaged. The file cannot be decrypted.",
            Refusal(Edit(protectedFile, "/Encrypt 31 0 R", "/Encrypt 99 0 R"), "owner"));
        Assert.Equal("The file is encrypted, and its end, which holds what is needed to decrypt it, is missing. The file cannot be opened.",
            Refusal(protectedFile[..(Text(protectedFile).LastIndexOf("\nxref\n", StringComparison.Ordinal) + 1)], "owner"));

        // What a stream says about its own data cannot be right: that is thrown where the data is asked for.
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, RawPdf.Stream("/Filter 12", Encoding.ASCII.GetBytes(Drawn)));
        Assert.Equal("The stream of object 4 does not say how its data is packed in a way that can be read: its /Filter is neither a name nor a list of names.",
            Assert.Throws<PdfFormatException>(() => ReadContent(PdfDocument.Open(file))).Message);
        file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, RawPdf.Stream("/Filter /FlateDecode /DecodeParms <</Predictor 99>>", Deflated(Drawn)));
        Assert.Equal("The stream of object 4 says its data was prepared for compression in a way that cannot be right: /DecodeParms has Predictor 99, Colors 1, BitsPerComponent 8 and Columns 1.",
            Assert.Throws<PdfFormatException>(() => ReadContent(PdfDocument.Open(file))).Message);
        Assert.Equal("The stream of object 4 is packed with the filter 'NoSuchDecode', which NuxPdf cannot unpack.",
            Assert.Throws<PdfNotSupportedException>(() => ReadContent(PdfDocument.Open(RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, RawPdf.Stream("/Filter /NoSuchDecode", Encoding.ASCII.GetBytes(Drawn)))))).Message);
    }

    // ---- a bug stays a bug ---------------------------------------------------------------------------

    /// <summary>A stream that fails the way a defect would: with an exception that has nothing to do with PDF.</summary>
    private sealed class FailingStream : MemoryStream
    {
        private readonly Exception _failure;
        public FailingStream(Exception failure) => _failure = failure;
        public FailingStream(byte[] data, Exception failure) : base(data) => _failure = failure;
        public override int Read(byte[] buffer, int offset, int count) => throw _failure;
        public override int Read(Span<byte> buffer) => throw _failure;
        public override void Write(byte[] buffer, int offset, int count) => throw _failure;
        public override void Write(ReadOnlySpan<byte> buffer) => throw _failure;
        public override void WriteByte(byte value) => throw _failure;
        public override void CopyTo(Stream destination, int bufferSize) => throw _failure;
    }

    /// <summary>The exception types that the library once took for damage in a file, whatever threw them.</summary>
    public static TheoryData<Type> OnceTakenForDamage() => new()
    {
        typeof(IndexOutOfRangeException), typeof(InvalidCastException), typeof(NullReferenceException), typeof(ArgumentException),
        typeof(ArgumentOutOfRangeException), typeof(KeyNotFoundException), typeof(ArithmeticException), typeof(OverflowException),
        typeof(DivideByZeroException), typeof(FormatException), typeof(InvalidDataException), typeof(InvalidOperationException),
    };

    private static Exception Make(Type type) => (Exception)Activator.CreateInstance(type, "a defect, not a damaged file")!;

    [Theory]
    [MemberData(nameof(OnceTakenForDamage))]
    public static void AnExceptionThatIsNotAboutTheFileIsNotReportedAsADamagedFile(Type type)
    {
        var defect = Make(type);
        byte[] file = OnePage();

        // While the file is read.
        True(ReferenceEquals(defect, Assert.Throws(type, () => PdfDocument.Open(new FailingStream(file, defect)))), "opening throws the exception itself");
        True(ReferenceEquals(defect, Assert.Throws(type, () => PdfDocument.Open(new FailingStream(file, defect), Strict))), "in strict mode too");

        // While a file that was opened is saved. Until NUXPDF-27 this came out as "A source PDF is damaged and
        // could not be written".
        var opened = PdfDocument.Open(file);
        True(ReferenceEquals(defect, Assert.Throws(type, () => opened.Save(new FailingStream(defect)))), "saving throws the exception itself");

        // Inside the library, while an object of the file is read: for a test, a reference whose loading fails
        // stands in for a defect in the reader. It was "The PDF is damaged" on every one of these paths.
        PdfRef Broken() => new(() => throw defect);
        var doc = PdfDocument.Open(file);
        doc.Catalog["Broken"] = Broken();
        True(ReferenceEquals(defect, Assert.Throws(type, () => doc.ToArray())), "saving does not turn it into a PdfFormatException");
        True(ReferenceEquals(defect, Assert.Throws(type, () => doc.ToArray())), "and it is thrown again when the object is asked for again, not turned into null");

        var source = PdfDocument.Open(file);
        source.Pages[0].Dictionary["Broken"] = Broken();
        True(ReferenceEquals(defect, Assert.Throws(type, () => new PdfDocument().ImportPages(source))), "importing throws the exception itself");

        var drawnOn = PdfDocument.Open(file);
        drawnOn.Pages[0].Dictionary["Contents"] = new PdfArray(new PdfObject[] { Broken() });
        True(ReferenceEquals(defect, Assert.Throws(type, () => { drawnOn.Pages[0].Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 0, 0, 1, 1); drawnOn.ToArray(); })), "drawing on a page throws the exception itself");

        var removedFrom = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 5 0 R] /Count 2>>", Page, Content, Page));
        removedFrom.Pages[1].Dictionary["Annots"] = new PdfArray(new PdfObject[] { Broken() });
        removedFrom.RemovePage(1);
        True(ReferenceEquals(defect, Assert.Throws(type, () => removedFrom.ToArray())), "removing a page throws the exception itself");

        var informed = PdfDocument.Open(file);
        informed.Trailer["Info"] = Broken();
        True(ReferenceEquals(defect, Assert.Throws(type, () => informed.Info.Title)), "reading the document information throws the exception itself");

        // Where the library catches damage to repair it, it catches damage only. Here the defect shows once,
        // while the data of a stream is unpacked: code that swallowed it would let the save go on.
        PdfRef BrokenOnce()
        {
            bool thrown = false;
            return new(() => { if (thrown) return PdfNull.Instance; thrown = true; throw defect; });
        }
        var unpacked = PdfDocument.Open(file);
        ((PdfStream)unpacked.Pages[0].Dictionary.Get("Contents")!).Dictionary["Filter"] = BrokenOnce();
        unpacked.Pages[0].Graphics.DrawLine(new PdfPen(PdfColor.Black, 1), 0, 0, 1, 1);
        True(ReferenceEquals(defect, Assert.Throws(type, () => unpacked.ToArray())), "unpacking the content of a page throws the exception itself");
        Equal(0, unpacked.Warnings.Count, "and it is not reported as a stream that could not be unpacked:");

        var described = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /Metadata 5 0 R>>", Pages, Page, Content,
            RawPdf.Stream("/Type /Metadata /Subtype /XML", Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x='adobe:ns:meta/'/>"))));
        ((PdfStream)described.Catalog.Get("Metadata")!).Dictionary["Filter"] = BrokenOnce();
        described.Info.Title = "Changed";
        True(ReferenceEquals(defect, Assert.Throws(type, () => described.ToArray())), "unpacking the XMP metadata throws the exception itself");
        Equal(0, described.Warnings.Count, "and it is not reported as metadata that could not be updated:");
    }

    [Fact]
    public static void TheCodeThatReadsAndSavesFilesCatchesOnlyWhatIsAboutTheFile()
    {
        // Most catches of the reader are around its own parsing, where no test can make a defect happen. So
        // the source is read. A catch of a general exception type is what NUXPDF-27 took out of this code:
        // it turns a defect of the library into "the file is damaged". Validate where the file's data is
        // read, and throw PdfFormatException there. Where an exception of another type can only come from
        // the file's data, write at the catch which statement throws it and why, and add the catch here.
        // Fonts, images, charts and the layout model are not covered: NUXPDF-28 does the readers of fonts and images.
        string source = Path.Combine(GuideSamples.RepositoryRoot, "src", "NuxPdf");
        string Name(string file) => Path.GetRelativePath(source, file).Replace('\\', '/');
        var files = Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories).Where(file => Name(file).Split('/')[0] is not ("Fonts" or "Imaging" or "Layout" or "Charts" or "bin" or "obj")).ToArray();
        True(files.Length >= 15 && files.Any(file => Name(file) == "IO/PdfReader.cs"), $"the source of the library is found: {files.Length} files under {source}");

        string[] aboutTheFile = { "PdfFormatException", "PdfFormatException", "PdfNotSupportedException" };
        // Each of these has a comment at the catch that says which statement throws and why only data can cause it.
        var narrow = new Dictionary<string, string>
        {
            ["IO/Filters.cs"] = "catch (Exception e) when (e is InvalidDataException or IOException)",
            ["Metadata/XmpPacket.cs"] = "catch (XmlException)|catch (DecoderFallbackException)",
            // An XFA form that is not XML is copied as it is, with a warning (NUXPDF-164).
            ["Metadata/PdfDocument.Metadata.cs"] = "catch (XmlException) { }",
            // The password did not fit an encryption dictionary that was repaired while it was read: the message tells of the damage too (NUXPDF-29).
            ["IO/PdfReader.cs"] = "catch (PdfPasswordException wrong) when (_password.Length > 0 && entry is PdfRef named && ",
            // A number of a field's appearance beyond what a reader reads: the field is left to the viewer (NUXPDF-91).
            ["Forms/PdfForm.cs"] = "catch (NumberBeyondTheLimit)",
            // Reads no file's data: a number of a program that page content cannot hold. What was written of the call is taken back, and it is thrown on (NUXPDF-283).
            ["Graphics/PdfGraphics.Marks.cs"] = "catch (ArgumentOutOfRangeException)",
            // Of two types that have no other in common, and only the refusals: the exception that Importer.Enter
            // threw for what is nested too deep, and that of a source in strict mode (NUXPDF-113).
            // The refusals of SetValue and SetChecked, repeated on the file as it was opened: they tell that something
            // else was changed before a field was set, and are thrown on as a refusal to save (NUXPDF-142). And a
            // password that no longer fits the bytes, which is told as bytes that were changed.
            ["PdfDocument.FilledForm.cs"] = "catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException or PdfNotSupportedException)|catch (PdfPasswordException) { }",
            // The same two for a file that goes by its own permissions, and the refusal of the first look, which is thrown on
            // unless the file permits what was changed (NUXPDF-315).
            ["PdfDocument.PermittedChanges.cs"] = "catch (PdfPasswordException e) { refused = e; }|catch (PdfPasswordException) { }|catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException or PdfNotSupportedException) { needed |= AField; }",
            // The refusal of a missing password in words for somebody who signs. And a finished file that NuxPdf's own reader does not
            // take, or whose signature does not fit: it is not given out (NUXPDF-192). None of them is told as damage of the file.
            ["Forms/PreparedSignature.cs"] = "catch (PdfPasswordException) when (_password.Length == 0)|catch (PdfException e) { throw Wrong(e.Message, e); }|catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or System.Formats.Asn1.AsnContentException) { throw Wrong(",
            // Reads no PDF: the XML of an invoice that the program gives, which is no XML (NUXPDF-249).
            ["PdfDocument.Invoice.cs"] = "catch (XmlException e)",
            // Reads no PDF: a photo that the program gives, whose data is damaged or takes too much to make smaller (NUXPDF-246).
            ["PdfDocument.MaxImageResolution.cs"] = "catch (JpegNotReadException e) { why = e; }",
            ["PdfDocument.Import.cs"] = "catch (Exception refusal) when (IsRefusal(refusal)",
            // Reads no file's data: a C library without statx or fchown, or a mode that cannot be set, makes a save
            // narrow the access of the group and of everyone else (NUXPDF-37).
            ["UnixFilePlacement.cs"] = "catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)|catch (Exception e) when (e is IOException or UnauthorizedAccessException)",
        };
        // PdfDocument.Async.cs is code of another kind (NUXPDF-37): it parses nothing. It reads a stream to its
        // end and hands the bytes to Open, and it puts a finished file in place. What it catches comes from the
        // file system: a folder that is missing, a file in use, access rules that cannot be read, a
        // cancellation. No catch there can turn a defect into "the file is damaged", because nothing there
        // reports a damaged file. So this is what is checked for it: it takes no exception for one about the
        // data (IsDataError, as everywhere), it neither throws nor catches a PdfFormatException, every catch
        // names a type, and every catch of all exceptions has a filter. The one without a filter is around
        // the writing: it removes the temporary file and throws again.
        const string putsFilesInPlace = "PdfDocument.Async.cs";
        True(files.Any(file => Name(file) == putsFilesInPlace), $"{putsFilesInPlace} is found");
        int ofTheFileSystem = 0, withoutAFilter = 0;
        var wrong = new List<string>();
        int found = 0;
        foreach (string file in files)
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                string code = lines[i].Trim();
                if (code.StartsWith("//", StringComparison.Ordinal)) continue;
                int comment = code.IndexOf(" // ", StringComparison.Ordinal);
                if (comment >= 0) code = code[..comment];
                string where = $"{Name(file)}, line {i + 1}: {code}";
                if (code.Contains("IsDataError(", StringComparison.Ordinal) && !code.Contains("static bool IsDataError(", StringComparison.Ordinal)) wrong.Add(where);
                if (Name(file) == putsFilesInPlace)
                {
                    if (code.Contains("PdfFormatException", StringComparison.Ordinal)) wrong.Add(where);
                    var caught = Regex.Match(code, @"\bcatch\b\s*(\((?<type>[A-Za-z.]+)[^)]*\))?(?<rest>.*)");
                    if (!caught.Success) continue;
                    ofTheFileSystem++;
                    if (caught.Groups["type"].Value.Length == 0) wrong.Add(where);
                    else if (caught.Groups["type"].Value == "Exception" && !caught.Groups["rest"].Value.TrimStart().StartsWith("when (", StringComparison.Ordinal)) withoutAFilter++;
                    continue;
                }
                var match = Regex.Match(code, @"\bcatch\b\s*(\((?<type>[A-Za-z.]+)[^)]*\))?(?<rest>.*)");
                if (!match.Success) continue;
                found++;
                string type = match.Groups["type"].Value;
                if (aboutTheFile.Contains(type)) continue;
                // What is caught to note something and thrown again is not swallowed.
                if (type.Length == 0 && match.Groups["rest"].Value.Contains("throw;", StringComparison.Ordinal)) continue;
                if (narrow.TryGetValue(Name(file), out string? allowed) && allowed.Split('|').Any(one => code.StartsWith(one, StringComparison.Ordinal))) continue;
                wrong.Add(where);
            }
        }
        True(found >= 15, $"the catches of the reader are found: {found}");
        True(ofTheFileSystem >= 10, $"the catches in {putsFilesInPlace} are found: {ofTheFileSystem}");
        Equal(1, withoutAFilter, $"catches of all exceptions without a filter in {putsFilesInPlace}; the one is around the writing, removes the temporary file and throws again:");
        True(wrong.Count == 0, "every catch in the code that reads and saves files is about the file's data, not a general exception type:\n" + string.Join("\n", wrong));
    }

    [Theory]
    [InlineData("D:00010101000000+14'00'")]      // the first hour of the calendar, in a time zone ahead of it
    [InlineData("D:00010101135959+14'00'")]
    [InlineData("D:99991231235959-14'00'")]      // the last hour, in a time zone behind it
    [InlineData("D:99991231100000-14'00'")]
    public static void ADateBeyondTheCalendarIsReadAsNoDate(string date)
    {
        // Such a moment is before or after every one a DateTimeOffset can hold. Reading it threw
        // ArgumentOutOfRangeException, which was then reported as a damaged file. It is a date that cannot be
        // read, like any other text that is no date: see ADateThatCannotBeReadIsLeftOutAndReported.
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 5 0 R", Catalog, Pages, Page, Content, $"<</Title (Dated) /CreationDate ({date}) /ModDate ({date})>>");
        string Message(string what, string key) =>
            $"The {what} in the document information of the file (/{key}) is a string, which is not a date as a PDF file writes one, D:20240131120000 for example. It was left out: the document is opened without a {what}, and is saved without it.";
        var doc = Repaired(file, Save,
            W(PdfWarningKind.ObjectRepaired, Message("creation date", "CreationDate"), obj: 5),
            W(PdfWarningKind.ObjectRepaired, Message("modification date", "ModDate"), obj: 5));
        Assert.Null(doc.Info.CreationDate);
        Equal("Dated", doc.Info.Title);
        // Saving reads the dates, to bring the XMP metadata in step with them.
        var again = PdfDocument.Open(doc.ToArray(), Strict);
        Assert.Null(again.Info.CreationDate);
        Equal("Dated", again.Info.Title);
        // The same day with a time that the time zone leaves inside the calendar is a date.
        var first = PdfDocument.Open(RawPdf.Build("/Root 1 0 R /Info 5 0 R", Catalog, Pages, Page, Content, "<</CreationDate (D:00010101140000+14'00')>>"));
        Equal(new DateTimeOffset(1, 1, 1, 14, 0, 0, TimeSpan.FromHours(14)), first.Info.CreationDate);
    }

    [Fact]
    public static void NullArgumentsAreTheCallersMistakeAndAreNamed()
    {
        byte[] file = OnePage();
        Equal("data", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open((byte[])null!)).ParamName);
        Equal("data", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open((byte[])null!, Strict)).ParamName);
        Equal("stream", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open((Stream)null!)).ParamName);
        Equal("stream", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open((Stream)null!, Strict)).ParamName);
        Equal("path", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open((string)null!)).ParamName);
        Equal("path", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open((string)null!, Strict)).ParamName);
        Equal("options", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open(file, (PdfOpenOptions)null!)).ParamName);
        Equal("options", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open(new MemoryStream(file), (PdfOpenOptions)null!)).ParamName);
        Equal("options", Assert.Throws<ArgumentNullException>(() => PdfDocument.Open("no-such-file.pdf", (PdfOpenOptions)null!)).ParamName);

        var doc = PdfDocument.Open(file);
        Equal("stream", Assert.Throws<ArgumentNullException>(() => doc.Save((Stream)null!)).ParamName);
        Equal("path", Assert.Throws<ArgumentNullException>(() => doc.Save((string)null!)).ParamName);
        Equal("source", Assert.Throws<ArgumentNullException>(() => doc.ImportPages(null!)).ParamName);
        Equal("documents", Assert.Throws<ArgumentNullException>(() => PdfDocument.Merge((PdfDocument[])null!)).ParamName);
        Equal("documents", Assert.Throws<ArgumentNullException>(() => PdfDocument.Merge(doc, null!)).ParamName);
        // A file that is not there is not a damaged file either.
        Assert.Throws<FileNotFoundException>(() => PdfDocument.Open("no-such-file.pdf"));
        Assert.Throws<FileNotFoundException>(() => PdfDocument.Open("no-such-file.pdf", Strict));
    }

    // ---- hostile files -------------------------------------------------------------------------------

    [Theory]
    [InlineData(2, 4, 8, 1073741824)]     // the size of a row overflows to 0: this never came back
    [InlineData(2, 2, 8, 2147483647)]     // and to -1: DivideByZeroException
    [InlineData(12, 4, 8, 1073741824)]
    [InlineData(15, 32, 16, 2147483647)]
    public static async Task APredictorWhoseRowSizeOverflowsNeitherHangsNorCrashes(int predictor, int colors, int bits, int columns)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page,
            RawPdf.Stream($"/Filter /FlateDecode /DecodeParms <</Predictor {predictor} /Colors {colors} /BitsPerComponent {bits} /Columns {columns}>>", Deflated(Drawn)));
        var cancel = TestContext.Current.CancellationToken;
        var decoding = Task.Run(() =>
        {
            var doc = PdfDocument.Open(file);
            try { return ((PdfStream)doc.Pages[0].Dictionary.Get("Contents")!).Decode().Length; }
            catch (PdfNotSupportedException) { return -1; }   // the TIFF predictor at 16 bits
        }, cancel);
        True(await Task.WhenAny(decoding, Task.Delay(TimeSpan.FromSeconds(30), cancel)) == decoding, "unpacking the stream ends");
        True(await decoding <= Drawn.Length, "and gives no more than there is");
    }

    [Fact]
    public static void ObjectsThatEachNeedTheNextOneDoNotUseUpTheStack()
    {
        // 30,000 streams, each with the next one as its /Length. Reading the first asks for the second, and so
        // on: one call inside the other, which once went on until the stack was used up and the process ended.
        const int count = 30_000;
        var objects = new List<string> { Catalog, Pages, Page };
        for (int i = 4; i < 4 + count; i++) objects.Add($"<</Length {i + 1} 0 R>>\nstream\nq Q\nendstream");
        objects.Add("3");
        byte[] file = RawPdf.Build("/Root 1 0 R", objects.ToArray());
        var doc = PdfDocument.Open(file);
        Equal("q Q\n", ContentOf(doc.Pages[0]), "the content is found by its end:");
        True(doc.Warnings.Any(w => w.Kind == PdfWarningKind.ObjectUnreadable && w.Message.Contains("more than 32 other objects would have to be read first")),
            "and the object where reading stopped is reported: " + string.Join(" | ", doc.Warnings.Take(3)));
        Assert.Throws<PdfFormatException>(() => ReadContent(PdfDocument.Open(file, Strict)));
    }

    [Fact]
    public static void AnObjectStreamThatNeedsAnObjectStoredInItselfIsReadWithoutThatObject()
    {
        // Object stream 5 gives its /Length as object 6, and object 6 is stored in stream 5.
        string stored = "6 0 11";
        byte[] good = RawPdf.Build("/Root 1 0 R", Catalog, Pages, Page, Content,
            $"<</Type /ObjStm /N 1 /First 4 /Length 6 0 R>>\nstream\n{stored}\nendstream");
        byte[] file = Edit(good, "startxref", "startxrex");
        var doc = PdfDocument.Open(file);
        doc.ToArray();
        Equal(1, doc.Pages.Count);
        Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict));
    }

    // ---- good files ----------------------------------------------------------------------------------

    public static TheoryData<string, string> AssetPdfs()
    {
        var data = new TheoryData<string, string>();
        foreach (string path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "assets"), "*.pdf").OrderBy(p => p, StringComparer.Ordinal))
            data.Add(Path.GetFileName(path), DamagedPdfs.PasswordOf(Path.GetFileName(path)));
        return data;
    }

    [Theory]
    [MemberData(nameof(AssetPdfs))]
    public static void AGoodFileHasNoWarningsAndOpensInStrictMode(string asset, string password)
    {
        byte[] file = File.ReadAllBytes(Asset(asset));
        for (int variant = 0; variant < 4; variant++)
        {
            var lenient = DamagedPdfs.Exercise(file, password, strict: false, variant);
            True(lenient.Refused is null, $"{asset} is read and saved in the default mode (variant {variant}): {lenient.Refused}");
            True(lenient.Warnings.Count == 0, $"{asset} has no warnings (variant {variant}): {string.Join(" | ", lenient.Warnings)}");
            True(lenient.Reopened, $"{asset} is opened again after it was saved");
            var strict = DamagedPdfs.Exercise(file, password, strict: true, variant);
            True(strict.Refused is null, $"{asset} is read and saved in strict mode (variant {variant}): {strict.Refused}");
        }
    }

    [Fact]
    public static void TheAssetsAreAllThere()
    {
        // The test above is made from what is in the folder. This one notices when the folder is empty.
        True(AssetPdfs().Count >= 8, "there are at least the eight PDF assets");
    }

    /// <summary>
    /// A small document of this library's own making, a different one for each number: laid out or drawn, with
    /// a table, tags, bookmarks, links, an image and a contents list, saved with its objects packed or plain,
    /// and one in three protected with a password.
    /// </summary>
    private static byte[] Written(int number, PdfImage image, out string password)
    {
        var rng = new Random(27_000 + number);
        PdfDocument pdf;
        if (number % 2 == 0)
        {
            var document = new Document { Title = "Document " + number, Tagged = rng.Next(2) == 0 };
            var section = document.AddSection();
            if (rng.Next(2) == 0) section.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
            if (rng.Next(3) == 0) section.AddTableOfContents();
            for (int block = 2 + rng.Next(6); block > 0; block--)
                switch (rng.Next(5))
                {
                    case 0: section.AddHeading("Heading " + block, 1 + rng.Next(3)); break;
                    case 1: section.AddParagraph().AddText("Text with a ").AddLink("link", "https://example.org/").AddText(" and more."); break;
                    case 2: section.AddImage(image, 20 + rng.Next(80), altText: "logo"); break;
                    case 3:
                        var table = section.AddTable();
                        table.AddHeaderRow("A", "B");
                        for (int row = rng.Next(40); row > 0; row--) table.AddRow("row " + row, "value " + rng.Next(1000));
                        break;
                    default: section.AddParagraph(string.Join(" ", Enumerable.Range(0, rng.Next(200)).Select(k => "word" + k))); break;
                }
            pdf = document.Render();
        }
        else
        {
            pdf = new PdfDocument();
            var font = new PdfFont(PdfFontFace.Helvetica, 8 + rng.Next(10));
            for (int p = 1 + rng.Next(4); p > 0; p--)
            {
                var page = pdf.AddPage(rng.Next(2) == 0 ? PageSize.A4 : PageSize.Letter);
                var g = page.Graphics;
                g.DrawString($"Page {p} of document {number}", font, PdfColor.Black, 40, 40 + rng.Next(600));
                g.DrawLine(new PdfPen(PdfColor.Red, 1 + rng.Next(3)), 0, 0, rng.Next(500), rng.Next(700));
                if (rng.Next(2) == 0) g.DrawImage(image, 100, 100, 50, 50);
                if (rng.Next(2) == 0) page.AddLink(new PdfRect(10, 10, 100, 20), "https://example.org/" + p);
                if (rng.Next(3) == 0) pdf.Outline.Items.Add(new PdfOutlineItem("Bookmark " + p, page));
            }
            pdf.Info.Title = "Drawn " + number;
            pdf.Info.Author = "An author ‹with› signs & more";
        }
        pdf.CompressObjects = rng.Next(2) == 0;
        password = "";
        if (number % 3 == 0) pdf.Security.Encrypt(rng.Next(2) == 0 ? "user" : "", password = "owner");
        return pdf.ToArray();
    }

    [Fact]
    public static void TheFilesThisLibraryWritesHaveNoWarningsAndOpenInStrictMode()
    {
        // A hundred and twenty documents, each read, changed, copied, saved and opened again in four ways. Every
        // one must come through strict mode, and through the default mode without a word.
        var image = PdfImage.FromFile(Asset("logo.png"));
        int files = 0, pages = 0;
        for (int i = 0; i < 120; i++)
        {
            byte[] file = Written(i, image, out string password);
            for (int variant = 0; variant < 4; variant++)
            {
                var strict = DamagedPdfs.Exercise(file, password, strict: true, variant);
                True(strict.Refused is null, $"document {i} is read and saved in strict mode (variant {variant}): {strict.Refused}");
                var lenient = DamagedPdfs.Exercise(file, password, strict: false, variant);
                True(lenient.Refused is null && lenient.Warnings.Count == 0 && lenient.Reopened, $"document {i} has no warnings (variant {variant}): {lenient.Refused} {string.Join(" | ", lenient.Warnings)}");
            }
            files++;
            pages += PdfDocument.Open(file, password).Pages.Count;
        }
        Equal(120, files);
        True(pages > 150, $"the documents have pages to read ({pages})");
    }
}

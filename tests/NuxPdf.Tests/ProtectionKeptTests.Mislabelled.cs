using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Objects;
using Xunit;
using static ProtectionKeptImportTests;
using static TestSupport;

/// <summary>
/// NUXPDF-93. In a file that leaves its metadata readable, only what is metadata and nothing else is saved
/// readable: a stream that merely says it is metadata, or that the catalog names as metadata while it is the
/// content of a page, is saved encrypted. And the smaller points of the protection-reading review: versions 1
/// and 2, /Perms against /EncryptMetadata, crypt filter entries of the wrong kind, packed metadata, signatures.
/// </summary>
public static partial class ProtectionKeptTests
{
    private static readonly string[] CryptFilterKinds = ["RC4 128, version 4", "AES-128", "AES-256, revision 5", "AES-256, revision 6"];
    public static TheoryData<string> KindsWithCryptFilters => [.. CryptFilterKinds];

    /// <summary>The warnings of the kind that saving gives for a stream it encrypts though the file had it readable.</summary>
    private static List<PdfWarning> Repairs(PdfDocument doc) => doc.Warnings.Where(warning => warning.Kind == PdfWarningKind.ObjectRepaired).ToList();

    private static int Count(byte[] pdf, string text) => Regex.Matches(Encoding.Latin1.GetString(pdf), Regex.Escape(text)).Count;

    private static PdfDocument Strict(byte[] pdf, string password) => PdfDocument.Open(pdf, new PdfOpenOptions { Password = password, Strict = true });

    // ---- 1: what is not certainly metadata is saved encrypted--------------------------------------------------------

    [Theory]
    [MemberData(nameof(KindsWithCryptFilters))]
    public static void TheContentOfAPageThatTheCatalogNamesAsItsMetadataIsSavedEncrypted(string name)
    {
        // The content of the page is encrypted in the file, and says nothing about being metadata. The catalog
        // names it as the metadata of the document, which such a file leaves readable.
        byte[] original = Replaced(Protected(KindNamed(name), new Options(EncryptMetadata: false)), "/Metadata 6 0 R", "/Metadata 5 0 R");
        False(Holds(original, Text), name + ": the test file has the content of the page in the clear");
        var doc = PdfDocument.Open(original, Owner);
        True(ContentOf(doc.Pages[0]).Contains($"({Text})"), name + ": the content of the page is read");
        byte[] saved = doc.ToArray();
        False(Holds(saved, Text), name + ": the content of the page can be read in the copy without a password");
        // It was encrypted and is encrypted: nothing to tell, and the document is as it was.
        Assert.Empty(Repairs(doc));
        True(ReferenceEquals(doc.Catalog.Get("Metadata"), doc.Pages[0].Dictionary.Get("Contents")), name + ": the catalog names what it named");
        byte[] again = doc.ToArray(), third = PdfDocument.Open(saved, Owner).ToArray();
        foreach (byte[] copy in new[] { saved, again, third })
        {
            False(Holds(copy, Text), name + ": the content of the page can be read in a later copy without a password");
            foreach (string password in new[] { User, Owner })
            {
                var opened = Strict(TestOutput.Record(copy, Owner), password);
                True(ContentOf(opened.Pages[0]).Contains($"({Text})") && opened.Info.Title == Title, $"{name}, '{password}': the copy reads right");
                True(ReferenceEquals(opened.Catalog.Get("Metadata"), opened.Pages[0].Dictionary.Get("Contents")), $"{name}, '{password}': the catalog of the copy names the stream");
                Assert.Empty(opened.Warnings);
            }
        }
    }

    public static TheoryData<string, string, bool> MislabelledStreams =>
        new(from name in CryptFilterKinds
            from use in new[] { "the content of the page and its metadata", "an entry that is not /Metadata", "the content of the page and the metadata of the document" }
            from packed in new[] { false, true }
            select (name, use, packed));

    /// <summary>
    /// A file whose object 8 says it is metadata (/Type /Metadata), holds what the content of the page holds, and
    /// is used as something that is not metadata. In the clear, as the file leaves its metadata, or encrypted.
    /// </summary>
    private static byte[] Mislabelled(string name, string use, bool packed, bool encrypted = false)
    {
        byte[] data = packed ? Filters.Deflate(Content) : Content;
        byte[] pdf = Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: Encoding.Latin1.GetString(data),
            PageMetadataEntries: packed ? " /Filter /FlateDecode" : "", PageMetadataEncrypted: encrypted));
        return use switch
        {
            "the content of the page and its metadata" => Replaced(pdf, "/Contents 5 0 R", "/Contents 8 0 R"),
            "an entry that is not /Metadata" => Replaced(pdf, "/Metadata 8 0 R", "/Attached 8 0 R"),
            _ => Replaced(Replaced(pdf, "/Contents 5 0 R", "/Contents 8 0 R"), "/Metadata 6 0 R", "/Metadata 8 0 R"),
        };
    }

    private static PdfStream MislabelledIn(PdfDocument doc, string use) =>
        Assert.IsType<PdfStream>(doc.Pages[0].Dictionary.Get(use == "an entry that is not /Metadata" ? "Attached" : "Contents"));

    [Theory]
    [MemberData(nameof(MislabelledStreams))]
    public static void AStreamThatSaysItIsMetadataAndIsUsedAsSomethingElseIsSavedEncryptedAndToldAbout(string name, string use, bool packed)
    {
        byte[] original = Mislabelled(name, use, packed);
        string what = $"{name}, {use}{(packed ? ", packed" : "")}";
        True(Holds(original, Text), what + ": the test file has the stream in the clear");
        var doc = PdfDocument.Open(original, Owner);
        Assert.Equal(Content, MislabelledIn(doc, use).Decode());
        Assert.Empty(Repairs(doc));
        byte[] saved = doc.ToArray();
        False(Holds(saved, Text), what + ": the stream can be read in the copy without a password");
        // Told once: the stream was readable, and is not in the copy.
        var told = Assert.Single(Repairs(doc));
        Equal(8, told.ObjectNumber, what + ": the object the warning is about");
        Assert.StartsWith("The stream of object 8 says it is metadata (/Type /Metadata) and was read as the file has it, without decrypting it: the file leaves its metadata readable (/EncryptMetadata false). It is saved encrypted like the other streams", told.Message);
        // The document is as it was: a stream that the catalog names stays named there.
        Equal(use.EndsWith("of the document", StringComparison.Ordinal), ReferenceEquals(doc.Catalog.Get("Metadata"), MislabelledIn(doc, use)), what + ": the catalog names the stream");
        byte[] again = doc.ToArray(), third = PdfDocument.Open(saved, Owner).ToArray();
        Assert.Single(Repairs(doc));
        foreach (byte[] copy in new[] { saved, again, third })
        {
            False(Holds(copy, Text), what + ": the stream can be read in a later copy without a password");
            // The copy does not say of the stream that it is metadata, and names no crypt filter for it: whichever
            // way a program reads /EncryptMetadata false, it takes the stream for encrypted.
            Equal(use.EndsWith("of the document", StringComparison.Ordinal) ? 0 : 1, Count(copy, "/Type /Metadata"), what + ": streams that say they are metadata in the copy");
            Equal(0, Count(copy, "/Crypt"), what + ": streams that name a crypt filter in the copy");
            foreach (string password in new[] { User, Owner })
            {
                var opened = Strict(TestOutput.Record(copy, Owner), password);
                Assert.Equal(Content, MislabelledIn(opened, use).Decode());
                True(opened.Info.Title == Title && opened.Security.Permissions == Allowed, $"{what}, '{password}': the copy reads right");
                Assert.Empty(opened.Warnings);
            }
        }
        // Strict mode refuses the save with the same words, every time; Encrypt settles it. Shown with a file whose catalog
        // names no metadata: the packet of these test files is one that saving cannot bring up to date, which
        // strict mode refuses before this. Not packed, nothing tells how the stream is to be read: refused then.
        if (!packed || use.EndsWith("of the document", StringComparison.Ordinal)) return;
        var strict = Strict(Replaced(original, "/Metadata 6 0 R", "/Nothing_ 6 0 R"), Owner);
        for (int time = 0; time < 3; time++)
            Assert.Contains("It is saved encrypted like the other streams", Assert.Throws<PdfFormatException>(() => strict.ToArray()).Message);
        strict.Security.Encrypt(User, Owner);
        False(Holds(strict.ToArray(), Text), what + ": the stream can be read after Encrypt");
        strict.Security.RemoveEncryption();
        True(Holds(strict.ToArray(), Text), what + ": the stream can be read after RemoveEncryption");
    }

    [Theory]
    [MemberData(nameof(KindsWithCryptFilters))]
    public static void AStreamThatSaysItIsMetadataAndIsNamedOnlyInAListIsSavedEncryptedAndTheMetadataOfThePageStaysReadable(string name)
    {
        // Object 8 is the metadata of the page; object 9 holds the same, says it is metadata, and only a list names it.
        byte[] original = Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: PagePacket, MoreMetadata: 1));
        Equal(2, Count(original, PagePacket), name + ": times the packet is in the clear in the test file");
        var doc = PdfDocument.Open(original, Owner);
        byte[] saved = doc.ToArray();
        Equal(1, Count(saved, PagePacket), name + ": times the packet is in the clear in the copy");
        Equal(9, Assert.Single(Repairs(doc)).ObjectNumber, name + ": the object the warning is about");
        Equal(1, Count(saved, "/Crypt"), name + ": streams that name a crypt filter in the copy");
        foreach (string password in new[] { User, Owner })
        {
            var opened = Strict(saved, password);
            Assert.Equal(Encoding.Latin1.GetBytes(PagePacket), OtherMetadataOf(opened, false));
            Assert.Equal(Encoding.Latin1.GetBytes(PagePacket), Assert.IsType<PdfStream>(Assert.IsType<PdfArray>(opened.Pages[0].Dictionary.Get("More"))[0]).Decode());
        }
        AssertKept(original, saved, name + ", a stream named only in a list");
    }

    [Theory]
    [InlineData("AES-128", "the content of the page and its metadata")]
    [InlineData("AES-256, revision 6", "the content of the page and the metadata of the document")]
    [InlineData("RC4 128, version 4", "the content of the page and its metadata")]
    public static void AnotherReaderReadsThePageOfACopyWhoseContentSaidItWasMetadata(string name, string use)
    {
        byte[] saved = PdfDocument.Open(Mislabelled(name, use, packed: true), Owner).ToArray();
        foreach (string password in new[] { User, Owner })
            Assert.Equal(Text, IndependentReader.TextOf(saved, password));
        byte[] named = PdfDocument.Open(Replaced(Protected(KindNamed(name), new Options(EncryptMetadata: false)), "/Metadata 6 0 R", "/Metadata 5 0 R"), Owner).ToArray();
        foreach (string password in new[] { User, Owner })
            Assert.Equal(Text, IndependentReader.TextOf(named, password));
    }

    // ---- 5: packed data tells how it is to be read, also where it is no XML ----------------------------------------

    [Theory]
    [MemberData(nameof(KindsWithCryptFilters))]
    public static void APackedStreamThatSaysItIsMetadataAndWasEncryptedIsDecryptedAndSavedEncryptedWithoutAWord(string name)
    {
        foreach (string use in new[] { "the content of the page and its metadata", "an entry that is not /Metadata" })
        {
            // A program that leaves only the metadata of the document readable encrypted this stream. It is no
            // XML either way; that it unpacks once it is decrypted, and not before, tells.
            byte[] original = Mislabelled(name, use, packed: true, encrypted: true);
            False(Holds(original, Text), $"{name}, {use}: the test file has the stream in the clear");
            foreach (string password in new[] { User, Owner })
                Assert.Equal(Content, MislabelledIn(Strict(original, password), use).Decode());
            var doc = PdfDocument.Open(original, Owner);
            byte[] saved = doc.ToArray();
            Assert.Empty(Repairs(doc));
            False(Holds(saved, Text), $"{name}, {use}: the stream can be read in the copy without a password");
            Assert.Equal(Content, MislabelledIn(Strict(TestOutput.Record(saved, Owner), User), use).Decode());
        }
    }

    [Theory]
    [MemberData(nameof(KindsWithCryptFilters))]
    public static void MetadataWhoseRowsWerePreparedForCompressionIsReadWhicheverWayItWasWritten(string name)
    {
        // /Predictor 12 with rows of 16 bytes, each filtered by "None": a byte 0, then the row as it is.
        byte[] packet = Encoding.Latin1.GetBytes(PagePacket.PadRight((PagePacket.Length + 15) / 16 * 16));
        byte[] rows = [.. packet.Chunk(16).SelectMany(row => (byte[])[0, .. row])];
        foreach (bool encrypted in new[] { false, true })
        {
            byte[] original = Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: Encoding.Latin1.GetString(Filters.Deflate(rows)),
                PageMetadataEntries: " /Filter /FlateDecode /DecodeParms <</Predictor 12 /Columns 16>>", PageMetadataEncrypted: encrypted));
            string what = $"{name}, {(encrypted ? "encrypted" : "in the clear")}";
            foreach (string password in new[] { User, Owner })
            {
                var doc = Strict(original, password);
                Assert.Equal(packet, OtherMetadataOf(doc, false));
                Assert.Empty(doc.Warnings);
            }
            // Rows are what pictures have, and are not looked at as text: it is not certain that this is metadata,
            // so the copy has it encrypted, and says so where the file had it readable.
            var opened = PdfDocument.Open(original, Owner);
            byte[] saved = opened.ToArray();
            Equal(0, Count(saved, "/Crypt"), what + ": streams that name a crypt filter in the copy");
            False(saved.AsSpan().IndexOf(Filters.Deflate(rows)) >= 0, what + ": the copy has the stream in the clear");
            Equal(encrypted ? "" : "8", string.Join(", ", Repairs(opened).Select(warning => warning.ObjectNumber)), what + ": the streams told about");
            Assert.Equal(packet, OtherMetadataOf(Strict(saved, User), false));
            AssertKept(original, saved, what);
        }
    }

    // ---- 4: /Perms against /EncryptMetadata ---------------------------------------------------------------------------

    /// <summary>What /Perms of a saved file holds under the key of the file: the permissions, and T or F for the metadata.</summary>
    private static (int P, char Metadata, string Mark) PermsOf(byte[] pdf)
    {
        var (encryption, _, key) = Protection(pdf);
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = key;
        byte[] held = aes.DecryptEcb(Entry(encryption, "Perms"), PaddingMode.None);
        return (BitConverter.ToInt32(held), (char)held[8], Encoding.Latin1.GetString(held[9..12]));
    }

    [Theory]
    [InlineData("AES-256, revision 5", true)]
    [InlineData("AES-256, revision 6", true)]
    [InlineData("AES-256, revision 5", false)]
    [InlineData("AES-256, revision 6", false)]
    public static void WhereEncryptMetadataContradictsWhatTheKeyProtectsMetadataIsReadByWhatItHoldsAndSavedEncrypted(string name, bool wasEncrypted)
    {
        // Encrypted metadata, and /EncryptMetadata false added to the dictionary afterwards; or metadata in the
        // clear, and the entry taken out. /Perms, which nobody edits without the key, says how the file was written.
        byte[] original = wasEncrypted
            ? Protected(KindNamed(name), new Options(PageMetadata: PagePacket, Defaults: "/EncryptMetadata false"))
            : Replaced(Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: PagePacket)), " /EncryptMetadata false", "");
        string what = $"{name}, metadata {(wasEncrypted ? "encrypted" : "in the clear")}";
        Equal(!wasEncrypted, Holds(original, "Words of the metadata") && Holds(original, "Words about the page"), what + ": the test file has its metadata in the clear");
        foreach (string password in new[] { User, Owner })
        {
            AssertOneFault(original, $"says in the clear that its metadata is {(wasEncrypted ? "not encrypted (/EncryptMetadata false)" : "encrypted (it has no /EncryptMetadata)")}, and the opposite under the key of the file (/Perms)", password);
            var read = PdfDocument.Open(original, password);
            AssertReadsRight(read, what);
            Assert.Equal(Encoding.Latin1.GetBytes(PagePacket), OtherMetadataOf(read, false));
        }
        var doc = PdfDocument.Open(original, Owner);
        byte[] saved = doc.ToArray();
        False(Holds(saved, "Words of the metadata") || Holds(saved, "Words about the page"), what + ": metadata can be read in the copy without a password");
        True(Protection(saved).Encryption.Get("EncryptMetadata") is null, what + ": the copy has no /EncryptMetadata");
        Equal((Stated, 'T', "adb"), PermsOf(saved), what + ": what /Perms holds in the copy");
        // The metadata that was readable is told about, stream by stream; what was encrypted stays so without a word.
        Equal(wasEncrypted ? "" : "6, 8", string.Join(", ", Repairs(doc).Skip(1).Select(warning => warning.ObjectNumber)), what + ": the streams told about");
        Assert.Equal(Encoding.Latin1.GetBytes(PagePacket), OtherMetadataOf(Strict(saved, User), false));
        AssertKept(original, saved, what);
    }

    [Fact]
    public static void ACopyOfAFileOfVersionTwoWhoseKeyWasMadeWithTheEntryOpensWithItsPasswords()
    {
        // Revision 4 makes the key of the file with /EncryptMetadata, also in a file of version 2, where the entry
        // means nothing else. The copy has no such entry, and its key is made as a file without it has it.
        var kind = new Kind("RC4 128, version 2 with revision 4", 2, 4, 16, null, PdfEncryptionAlgorithm.Rc4);
        byte[] original = Protected(kind, new Options(EncryptMetadata: false));
        AssertReadsRight(PdfDocument.Open(original, User), kind.Name);
        byte[] saved = PdfDocument.Open(original, Owner).ToArray();
        False(Encoding.Latin1.GetString(saved).Contains("/EncryptMetadata") || Holds(saved, "Words of the metadata"), kind.Name + ": the copy says its metadata is not encrypted, or has it readable");
        foreach (string password in new[] { User, Owner }) AssertReadsRight(Strict(saved, password), kind.Name + ", the copy");
        AssertKept(original, saved, kind.Name);
    }

    /// <summary>A file whose /Perms says of its metadata what <paramref name="value"/> is, whatever else the file says.</summary>
    private static byte[] WithPermsSaying(byte[] sound, int value)
    {
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = Protection(sound).Key;
        return WithEntry(sound, "Perms", bytes =>
        {
            byte[] held = aes.DecryptEcb(bytes, PaddingMode.None);
            Equal((byte)'F', held[8], "what the test file says of its metadata under the key");
            held[8] = (byte)value;
            return RawPdf.Hex(aes.EncryptEcb(held, PaddingMode.None));
        });
    }

    [Theory]
    [InlineData(100)]
    [InlineData(70_001)]
    public static void WhereTheFileContradictsItselfDataThatAesCannotHaveEncryptedIsNotDecrypted(int length)
    {
        // /Perms says the metadata is encrypted, so a stream that nothing tells about is decrypted. What AES
        // encrypted comes in blocks of 16 bytes: data of another length is kept, or decrypting would lose it.
        string words = string.Concat(Enumerable.Repeat("Not XML, and not encrypted. ", length / 28 + 1))[..length];
        byte[] original = WithPermsSaying(Protected(KindNamed("AES-256, revision 6"), new Options(EncryptMetadata: false, PageMetadata: words)), 'T');
        var doc = PdfDocument.Open(original, Owner);
        Assert.Equal(Encoding.Latin1.GetBytes(words), OtherMetadataOf(doc, false));
        Assert.Equal(Encoding.Latin1.GetBytes(words), OtherMetadataOf(PdfDocument.Open(doc.ToArray(), User), false));
    }

    [Theory]
    [InlineData("AES-256, revision 6", 0)]
    [InlineData("AES-256, revision 6", (int)'f')]
    public static void AByteInPermsThatIsNeitherTNorFSaysNothingAboutTheMetadata(string name, int value)
    {
        byte[] original = WithPermsSaying(Protected(KindNamed(name), new Options(EncryptMetadata: false)), value);
        AssertReadsRight(Strict(original, Owner), name);
        True(Holds(PdfDocument.Open(original, Owner).ToArray(), "Words of the metadata"), name + ": the metadata of the document is in the clear in the copy");
    }

    // ---- 2: /Perms taken out and /P edited ----------------------------------------------------------------------------

    [Theory]
    [InlineData("AES-256, revision 5")]
    [InlineData("AES-256, revision 6")]
    public static void WithoutPermsAnEditedPIsWhatThePermissionsAreAndTheCopySaysSoInBothPlaces(string name)
    {
        // Nothing is left to show that /P was edited: a warning says so, the file is read, and saving is not refused.
        byte[] original = Replaced(WithEntry(Protected(KindNamed(name)), "Perms", _ => "null"), P(Stated), "/P -4");
        foreach (string password in new[] { User, Owner })
        {
            AssertOneFault(original, "so nothing shows whether /P is as the file was protected. The permissions are those of /P", password);
            Equal(PdfPermissions.All, PdfDocument.Open(original, password).Security.Permissions, $"{name}, '{password}': the permissions");
        }
        byte[] saved = PdfDocument.Open(original, Owner).ToArray();
        Equal(-4, Protection(saved).Encryption.GetInt("P"), name + ": /P in the copy");
        Equal((-4, 'T', "adb"), PermsOf(saved), name + ": what /Perms holds in the copy");
        AssertKept(original, saved, name + ", no /Perms and /P edited");
    }

    // ---- 4: a crypt filter named by something that is no name --------------------------------------------------------

    [Theory]
    [InlineData("AES-128", "/StrF 7")]
    [InlineData("AES-256, revision 6", "/StrF [/StdCF]")]
    [InlineData("AES-256, revision 6", "/StrF <</CFM /AESV3>>")]
    public static void AFilterOfTheStringsThatIsNoNameIsReportedAndLeftOutOfTheCopy(string name, string entry)
    {
        // Read as missing, the strings are taken for not encrypted, which they are: they read as the file has them.
        byte[] original = Replaced(Protected(KindNamed(name)), "/StrF /StdCF", entry);
        AssertOneFault(original, "names the crypt filter of its strings (/StrF) with something that is not a name. It was read as if the entry were missing, which says they are not encrypted, and is saved without the entry");
        var doc = PdfDocument.Open(original, Owner);
        True(ContentOf(doc.Pages[0]).Contains($"({Text})") && doc.Info.Title != Title, name + ": the streams are read, the strings are as the file has them");
        byte[] saved = doc.ToArray();
        var encryption = Protection(saved).Encryption;
        True(encryption.Get("StrF") is null && encryption.GetName("StmF") == "StdCF", $"{name}, {entry}: the entries of the copy");
        var again = Strict(saved, User);
        True(ContentOf(again.Pages[0]).Contains($"({Text})") && again.Info.Title == doc.Info.Title, name + ": the copy reads as the file did");
    }

    // ---- 6: what is a signature ----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("/ByteRange [0 10 20 30] /Filter /Adobe.PPKLite /Contents <00>", true)]
    [InlineData("/Type /Sig /Contents <00>", true)]
    [InlineData("/Type /DocTimeStamp /Contents <00> /Length 5", true)]
    [InlineData("/ByteRange [0 10] /Filter /Adobe.PPKLite /Contents <00>", true)]
    // The dictionary of a stream: /Filter says how its data is packed.
    [InlineData("/ByteRange [0 10 20 30] /Filter /FlateDecode /Contents <00> /Length 5", false)]
    // A byte range is pairs of numbers.
    [InlineData("/ByteRange [] /Filter /Adobe.PPKLite /Contents <00>", false)]
    [InlineData("/ByteRange [0 10 20] /Filter /Adobe.PPKLite /Contents <00>", false)]
    [InlineData("/ByteRange [/A /B] /Filter /Adobe.PPKLite /Contents <00>", false)]
    [InlineData("/ByteRange [0 10 20 30] /Filter [/Adobe.PPKLite] /Contents <00>", false)]
    [InlineData("/ByteRange [0 10 20 30] /Filter /Adobe.PPKLite /Contents 5", false)]
    [InlineData("/Type /Annot /ByteRange [0 10 20 30] /Filter /Adobe.PPKLite /Contents <00>", false)]
    public static void OnlyASignatureHasAValueThatIsNotEncrypted(string entries, bool expected)
    {
        var reader = new PdfReader(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [] /Count 0>>", $"<<{entries}>>"));
        Equal(expected, NuxPdf.Decryptor.IsSignature(Assert.IsType<PdfDictionary>(reader.GetRef(3).Value)), entries);
    }

    [Theory]
    [InlineData("AES-256, revision 5")]
    [InlineData("AES-256, revision 6")]
    public static void AStringInADictionaryThatOnlyLooksLikeASignatureIsDecryptedAndSavedEncrypted(string name)
    {
        // No type, a handler and an empty byte range: no signature. Its /Contents is encrypted like any string.
        const string Words = "Words in a dictionary that is no signature";
        byte[] key = Protection(Protected(KindNamed(name))).Key;
        byte[] original = Protected(KindNamed(name), new Options(CatalogEntries: $" /Thing <</ByteRange [] /Filter /Mine /Contents {RawPdf.Hex(Aes(key, Encoding.Latin1.GetBytes(Words), 1))}>>"));
        Equal(Words, Strict(original, User).Catalog.GetDict("Thing")!.GetText("Contents"), name + ": the string");
        byte[] saved = PdfDocument.Open(original, Owner).ToArray();
        False(Holds(saved, Words) || Holds(saved, Convert.ToHexString(Encoding.Latin1.GetBytes(Words))), name + ": the string can be read in the copy without a password");
        Equal(Words, Strict(saved, User).Catalog.GetDict("Thing")!.GetText("Contents"), name + ": the string in the copy");
        AssertKept(original, saved, name + ", a dictionary that looks like a signature");
    }

    // ---- 6: what begins as XML -----------------------------------------------------------------------------------------

    [Fact]
    public static void TextWithAControlCharacterOtherThanWhiteSpaceDoesNotBeginAsXmlInAnyEncoding()
    {
        const string Packet = "<x:xmpmeta xmlns:x='adobe:ns:meta/'>words</x:xmpmeta>";
        var encodings = new (string Name, Func<string, byte[]> Bytes)[]
        {
            ("UTF-8", Encoding.UTF8.GetBytes),
            ("UTF-8 with a mark", text => [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)]),
            ("UTF-16, high byte first", text => [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(text)]),
            ("UTF-16, low byte first", text => [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)]),
            ("UTF-16 without a mark", Encoding.BigEndianUnicode.GetBytes),
            ("UTF-32", text => [0, 0, 0xFE, 0xFF, .. new UTF32Encoding(true, false).GetBytes(text)]),
            ("UTF-32 without a mark", Encoding.UTF32.GetBytes),
        };
        foreach (var (encoding, bytes) in encodings)
        {
            True(Filters.BeginsAsXml(bytes(Packet)), encoding + ": the packet begins as XML");
            for (int c = 0; c < 128; c++)
            {
                bool allowed = c >= 32 && c != 127 || c is '\t' or '\n' or '\f' or '\r';
                // In the middle of the text, at its end and before its first character. A zero byte before the
                // first character is left out: with the '<' after it, it is how UTF-16 begins.
                foreach (string text in new[] { Packet.Insert(20, ((char)c).ToString()), Packet + (char)c, (char)c + Packet }.Take(c == 0 ? 2 : 3))
                    Equal(allowed && (text[0] == '<' || char.IsWhiteSpace(text[0])), Filters.BeginsAsXml(bytes(text)), $"{encoding}, U+{c:X4} at {text.IndexOf((char)c)}");
            }
        }
        False(Filters.BeginsAsXml("words <a/>"u8), "text before the first element");
        // Encrypted bytes that happen to start as '<' does in UTF-16 or UTF-32 go on as no text does: with halves
        // of characters that have no other half, and with numbers that are no character.
        False(Filters.BeginsAsXml([0, 0x3C, 0, 0x78, 0xD8, 0x00, 0, 0x41, 0, 0x42]), "UTF-16 with half a character");
        False(Filters.BeginsAsXml([0x3C, 0, 0x78, 0, 0x41, 0xDC, 0x41, 0]), "UTF-16, low byte first, with half a character");
        False(Filters.BeginsAsXml([0, 0, 0, 0x3C, 0x12, 0x34, 0x56, 0x78, 0, 0, 0, 0x41]), "UTF-32 with a number that is no character");
        // A pair that the end of what is looked at cut in two is no sign of that.
        True(Filters.BeginsAsXml([0, 0x3C, 0, 0x78, 0xD8, 0x3D]), "UTF-16 that ends in the first half of a pair");
        True(Filters.BeginsAsXml(" \r\n\t\f"u8) && Filters.BeginsAsXml([]), "white space alone, and nothing");
    }
}

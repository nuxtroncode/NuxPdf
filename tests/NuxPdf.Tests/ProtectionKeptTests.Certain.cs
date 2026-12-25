using System.Text;
using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-93, after its review. A stream is left readable only where it is certain that it is metadata; where it
/// is not, it is encrypted. No stream is left out of the copy, saving does not change the document, and strict
/// mode refuses every save.
/// </summary>
public static partial class ProtectionKeptTests
{
    private const string AttachedWords = "Words of the attachment";
    /// <summary>An XMP packet that saving can bring up to date.</summary>
    private const string RdfPacket = "<?xpacket begin='' id='W5M0MpCehiHzreSzNTczkc9d'?><x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'>"
        + "<rdf:Description rdf:about='' xmlns:pdf='http://ns.adobe.com/pdf/1.3/'><pdf:Keywords>" + AttachedWords + "</pdf:Keywords></rdf:Description></rdf:RDF></x:xmpmeta><?xpacket end='w'?>";
    /// <summary>XML that saving leaves alone: it has a document type declaration.</summary>
    private const string OddXml = "<?xml version='1.0'?><!DOCTYPE x><x>Words of the odd metadata</x>";

    /// <summary>The file with a piece of its text replaced by another that takes the same room, so that every object stays where it is.</summary>
    private static byte[] Put(byte[] pdf, string from, string to)
    {
        True(to.Length <= from.Length, $"'{to}' fits in the room of '{from}'");
        return Replaced(pdf, from, to.PadRight(from.Length));
    }

    private static PdfStream MetadataOfTheDocument(PdfDocument doc) => Assert.IsType<PdfStream>(doc.Catalog.Get("Metadata"));

    // ---- a name that the file chose is not the entry of an object ------------------------------------------------

    private static readonly string[] MapsOfNames = ["a kind of resources", "the appearances of an annotation", "what a program keeps for itself"];

    public static TheoryData<string, string, bool> NamesInMaps =>
        new(from name in new[] { "RC4 128, version 4", "AES-128", "AES-256, revision 6" }
            from map in MapsOfNames
            from encrypted in new[] { false, true }
            select (name, map, encrypted));

    [Theory]
    [MemberData(nameof(NamesInMaps))]
    public static void AStreamThatADictionaryOfNamesCallsMetadataIsSavedEncrypted(string name, string map, bool encrypted)
    {
        // Object 9 says it is metadata and holds XML. A dictionary whose names the file chooses calls it
        // "Metadata": there it is a picture, an appearance or what a program keeps, whatever it says.
        byte[] sound = Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: PagePacket, MoreMetadata: map == MapsOfNames[2] ? 2 : 1, PageMetadataEncrypted: encrypted));
        byte[] original = map switch
        {
            "a kind of resources" => Put(sound, ">>>> /Metadata 8 0 R /More [9 0 R]", ">> /XObject <</Metadata 9 0 R>>>>"),
            "the appearances of an annotation" => Put(sound, " /Metadata 8 0 R /More [9 0 R]", " /N <</Metadata 9 0 R>>"),
            _ => Put(sound, " /Metadata 8 0 R /More [9 0 R 10 0 R]", " /PieceInfo <</A<</Metadata 9 0 R>>>>"),
        };
        PdfStream Named(PdfDocument doc)
        {
            var page = doc.Pages[0].Dictionary;
            var by = map switch { "a kind of resources" => page.GetDict("Resources")!.GetDict("XObject")!, "the appearances of an annotation" => page.GetDict("N")!, _ => page.GetDict("PieceInfo")!.GetDict("A")! };
            return Assert.IsType<PdfStream>(by.Get("Metadata"));
        }
        string what = $"{name}, {map}, {(encrypted ? "encrypted" : "in the clear")}";
        Equal(!encrypted, Holds(original, "Words about the page"), what + ": the test file has the stream in the clear");
        var opened = PdfDocument.Open(original, Owner);
        Assert.Equal(Encoding.Latin1.GetBytes(PagePacket), Named(opened).Decode());
        byte[] saved = opened.ToArray();
        False(Holds(saved, "Words about the page"), what + ": the stream can be read in the copy without a password");
        Equal(0, Count(saved, "/Crypt"), what + ": streams that name a crypt filter in the copy");
        Equal(encrypted ? "" : "9", string.Join(", ", Repairs(opened).Select(warning => warning.ObjectNumber)), what + ": the streams told about");
        foreach (string password in new[] { User, Owner })
            Assert.Equal(Encoding.Latin1.GetBytes(PagePacket), Named(Strict(TestOutput.Record(saved, Owner), password)).Decode());
    }

    // ---- what does not begin as XML is not certainly metadata ----------------------------------------------------

    [Theory]
    [InlineData("RC4 128, version 4", false)]
    [InlineData("AES-128", true)]
    [InlineData("AES-256, revision 6", false)]
    [InlineData("AES-256, revision 6", true)]
    public static void AStreamNamedAsMetadataThatDoesNotBeginAsXmlIsSavedEncrypted(string name, bool encrypted)
    {
        // What the content of a page holds, compressed as content is. It says it is metadata, and the page names
        // it as its metadata and as nothing else.
        byte[] stored = Filters.Deflate(Content);
        byte[] original = Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: Encoding.Latin1.GetString(stored), PageMetadataEntries: " /Filter /FlateDecode", PageMetadataEncrypted: encrypted));
        string what = $"{name}, {(encrypted ? "encrypted" : "in the clear")}";
        Equal(!encrypted, original.AsSpan().IndexOf(stored) >= 0, what + ": the test file has the stream in the clear");
        var doc = PdfDocument.Open(original, Owner);
        Assert.Equal(Content, OtherMetadataOf(doc, false));
        byte[] saved = doc.ToArray();
        False(saved.AsSpan().IndexOf(stored) >= 0, what + ": the copy has the stream in the clear");
        Equal(encrypted ? "" : "8", string.Join(", ", Repairs(doc).Select(warning => warning.ObjectNumber)), what + ": the streams told about");
        foreach (string password in new[] { User, Owner })
            Assert.Equal(Content, OtherMetadataOf(Strict(TestOutput.Record(saved, Owner), password), false));
    }

    [Fact]
    public static void RowsThatWerePreparedForCompressionAreNotLookedAtAsText()
    {
        // With /Predictor 2 the rows are stored as differences and have no byte before them: what unpacks is not
        // what the stream holds, though it may begin as XML does.
        var dictionary = new PdfDictionary();
        dictionary.Set("Filter", "FlateDecode");
        byte[] data = Filters.Deflate(Encoding.Latin1.GetBytes(PagePacket));
        True(Filters.ReadsAsMetadata(dictionary, data, true, out bool unpacks) && unpacks, "without a predictor it reads as metadata");
        var parms = new PdfDictionary();
        parms.Set("Predictor", 2L);
        dictionary["DecodeParms"] = parms;
        False(Filters.ReadsAsMetadata(dictionary, data, true, out unpacks), "with a predictor it reads as metadata");
        True(unpacks, "with a predictor it unpacks");
    }

    // ---- what the catalog names stays named, and no stream is left out -------------------------------------------

    [Theory]
    [MemberData(nameof(KindsWithCryptFilters))]
    public static void MetadataOfTheDocumentThatDoesNotSayItIsMetadataStaysNamedAndEncrypted(string name)
    {
        foreach (string words in new[] { OddXml, RdfPacket })
        {
            // Encrypted in the file, as a stream is that does not say it is metadata. The catalog names it, and nothing else does.
            byte[] original = Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: words, PageMetadataEncrypted: true));
            original = Replaced(Put(Replaced(original, "/Type /Metadata", "/Type /Nothing_"), " /Metadata 8 0 R", ""), "/Metadata 6 0 R", "/Metadata 8 0 R");
            string marker = words == OddXml ? "Words of the odd metadata" : AttachedWords, what = $"{name}, {marker}";
            False(Holds(original, marker), what + ": the test file has the stream in the clear");
            var doc = PdfDocument.Open(original, Owner);
            var before = MetadataOfTheDocument(doc);
            Assert.Equal(words, Encoding.Latin1.GetString(before.Decode()));
            foreach (byte[] saved in new[] { doc.ToArray(), doc.ToArray() })
            {
                False(Holds(saved, marker), what + ": the stream can be read in the copy without a password");
                Assert.Empty(Repairs(doc));
                // Saving did not change the document: what it could not bring up to date is the stream it was.
                if (words == OddXml) True(ReferenceEquals(before, doc.Catalog.Get("Metadata")), what + ": the catalog names what it named");
                foreach (string password in new[] { User, Owner })
                {
                    var opened = Strict(TestOutput.Record(saved, Owner), password);
                    string read = Encoding.Latin1.GetString(MetadataOfTheDocument(opened).Decode());
                    if (words == OddXml) Assert.Equal(words, read);
                    else Assert.Contains(marker, read);
                    Assert.Empty(opened.Warnings);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(KindsWithCryptFilters))]
    public static void MetadataOfTheDocumentThatAnotherEntryNamesTooStaysNamedAndIsSavedEncrypted(string name)
    {
        byte[] original = Protected(KindNamed(name), new Options(EncryptMetadata: false, CatalogEntries: " /Probe 6 0 R"));
        True(Holds(original, "Words of the metadata"), name + ": the test file has the stream in the clear");
        var doc = PdfDocument.Open(original, Owner);
        var before = MetadataOfTheDocument(doc);
        byte[] saved = doc.ToArray();
        False(Holds(saved, "Words of the metadata"), name + ": the stream can be read in the copy without a password");
        Equal(6, Assert.Single(Repairs(doc)).ObjectNumber, name + ": the object the warning is about");
        True(ReferenceEquals(before, doc.Catalog.Get("Metadata")) && ReferenceEquals(before, doc.Catalog.Get("Probe")), name + ": the catalog names what it named");
        foreach (string password in new[] { User, Owner })
        {
            var opened = Strict(TestOutput.Record(saved, Owner), password);
            AssertReadsRight(opened, name);
            True(ReferenceEquals(opened.Catalog.Get("Metadata"), opened.Catalog.Get("Probe")), $"{name}, '{password}': both entries of the copy name the stream");
        }
    }

    [Theory]
    [MemberData(nameof(KindsWithCryptFilters))]
    public static void AnAttachmentThatTheCatalogNamesAsItsMetadataIsNotWrittenAnewInTheClear(string name)
    {
        // Object 8 is used as something else, holds an XMP packet, does not say it is metadata and is encrypted.
        // The catalog names it as the metadata of the document, which saving brings up to date and writes anew.
        byte[] original = Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: RdfPacket, PageMetadataEncrypted: true));
        original = Replaced(Replaced(Replaced(original, "/Type /Metadata", "/Type /Nothing_"), " /Metadata 8 0 R", " /Attached 8 0 R"), "/Metadata 6 0 R", "/Metadata 8 0 R");
        False(Holds(original, AttachedWords), name + ": the test file has the stream in the clear");
        var doc = PdfDocument.Open(original, Owner);
        doc.Info.Title = "Another title";
        foreach (byte[] saved in new[] { doc.ToArray(), doc.ToArray() })
        {
            False(Holds(saved, AttachedWords) || Holds(saved, "Another title"), name + ": what the stream holds can be read in the copy without a password");
            Assert.Empty(Repairs(doc));
            foreach (string password in new[] { User, Owner })
            {
                var opened = Strict(TestOutput.Record(saved, Owner), password);
                Assert.Equal(RdfPacket, Encoding.Latin1.GetString(Assert.IsType<PdfStream>(opened.Pages[0].Dictionary.Get("Attached")).Decode()));
                string metadata = Encoding.Latin1.GetString(MetadataOfTheDocument(opened).Decode());
                True(metadata.Contains(AttachedWords) && metadata.Contains("Another title"), $"{name}, '{password}': the metadata of the copy is the packet, brought up to date");
                Assert.Empty(opened.Warnings);
            }
        }
    }

    // ---- versions 1 and 2; strict mode; a file that contradicts itself --------------------------------------------

    [Theory]
    [InlineData("RC4 40")]
    [InlineData("RC4 128")]
    public static void InVersionsOneAndTwoMetadataOfTheDocumentThatIsNoXmlIsKeptAsFound(string name)
    {
        // In the clear, as the file says it leaves its metadata, and no XML: decrypting it would make noise of it.
        byte[] original = Replaced(WithOtherMetadata(name, "empty", false, false), "<?xpacket begin", "#?xpacket begin");
        string expected = Encoding.Latin1.GetString(Xmp).Replace("<?xpacket begin", "#?xpacket begin");
        var doc = PdfDocument.Open(original, Owner);
        Assert.Equal(expected, Encoding.Latin1.GetString(MetadataOfTheDocument(doc).Decode()));
        Assert.Contains("It is kept as the file has it.", Assert.Single(doc.Warnings).Message);
        byte[] saved = doc.ToArray();
        False(Holds(saved, "#?xpacket begin"), name + ": the metadata can be read in the copy without a password");
        var told = Assert.Single(Repairs(doc));
        Equal(6, told.ObjectNumber, name + ": the object the warning is about");
        Assert.Contains($"which means nothing in encryption version {KindNamed(name).V}", told.Message);
        foreach (string password in new[] { User, Owner })
            Assert.Equal(expected, Encoding.Latin1.GetString(MetadataOfTheDocument(Strict(TestOutput.Record(saved, Owner), password)).Decode()));
    }

    [Theory]
    [InlineData("RC4 40")]
    [InlineData("RC4 128")]
    public static void StrictModeRefusesEverySaveThatEncryptsWhatWasReadable(string name)
    {
        // A sound packet in the clear in a file of version 1 or 2: saving writes it anew, and encrypted.
        string packet = "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'/></x:xmpmeta>".PadRight(Xmp.Length);
        var strict = Strict(Replaced(WithOtherMetadata(name, "empty", false, false), Encoding.Latin1.GetString(Xmp), packet), Owner);
        for (int time = 0; time < 3; time++)
            Assert.Contains("The stream of object 6, the metadata of the document, was read as the file has it", Assert.Throws<PdfFormatException>(() => strict.ToArray()).Message);
        strict.Security.Encrypt(User, Owner);
        False(Holds(strict.ToArray(), "adobe:ns:meta"), name + ": the metadata can be read after Encrypt");
    }

    [Theory]
    [InlineData("AES-256, revision 5")]
    [InlineData("AES-256, revision 6")]
    public static void WhereTheKeySaysMetadataIsNotEncryptedAStreamThatTellsNothingIsKeptAsFound(string name)
    {
        // /EncryptMetadata was taken out of a file that has its metadata in the clear; /Perms still says so. Three
        // blocks of 16 bytes that are no XML: nothing tells how they were written, and /Perms decides.
        string words = "Not XML, and in the clear.".PadRight(48, '.');
        byte[] original = Replaced(Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: words)), " /EncryptMetadata false", "");
        var doc = PdfDocument.Open(original, Owner);
        Assert.Equal(words, Encoding.Latin1.GetString(OtherMetadataOf(doc, false)));
        Assert.Contains("It is kept as the file has it, because the file says under its key (/Perms) that its metadata is not encrypted.",
            Assert.Single(doc.Warnings, warning => warning.Kind == PdfWarningKind.StreamNotDecoded).Message);
        // Saved, it is encrypted with all the metadata, and the warning says what the file has: no /EncryptMetadata false.
        byte[] saved = doc.ToArray();
        False(Holds(saved, words), name + ": the stream can be read in the copy without a password");
        foreach (var told in Repairs(doc).Skip(1))
            True(told.Message.Contains("the file contradicts itself on whether its metadata is encrypted") && !told.Message.Contains("/EncryptMetadata false"), name + ": what saving says of the file: " + told.Message);
        Equal("6, 8", string.Join(", ", Repairs(doc).Skip(1).Select(warning => warning.ObjectNumber)), name + ": the streams told about");
        Assert.Equal(words, Encoding.Latin1.GetString(OtherMetadataOf(Strict(TestOutput.Record(saved, Owner), User), false)));
    }
}

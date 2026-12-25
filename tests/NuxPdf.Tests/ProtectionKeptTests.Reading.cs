using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static ProtectionKeptImportTests;
using static ProtectionKeptTests;
using static TestSupport;

/// <summary>
/// NUXPDF-82. What the reader makes of a protected file's permissions, metadata, signatures and of an encryption
/// dictionary that leaves out or contradicts an entry, and what saving then writes.
/// </summary>
public static partial class ProtectionKeptTests
{
    private static readonly int Stated = unchecked((int)0xFFFFF0C0) | (int)Allowed;
    private static string P(int p) => FormattableString.Invariant($"/P {p}");

    /// <summary>The one warning about the encryption dictionary, which strict mode refuses with the same words.</summary>
    private static void AssertOneFault(byte[] pdf, string says, string password = Owner)
    {
        var doc = PdfDocument.Open(pdf, password);
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.ObjectRepaired, warning.Kind, "the kind of the warning");
        Assert.StartsWith("The encryption dictionary of the file ", warning.Message);
        Assert.Contains(says, warning.Message);
        var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(pdf, new PdfOpenOptions { Password = password, Strict = true }));
        Assert.Contains(says, refused.Message);
    }

    // ---- /Perms against /P ----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("AES-256, revision 5")]
    [InlineData("AES-256, revision 6")]
    public static void PermissionsThatWereEditedInTheClearAreTakenFromWhatTheKeyProtects(string name)
    {
        // /P says everything is allowed; /Perms, which is encrypted with the key of the file, says print and copy.
        byte[] original = Protected(KindNamed(name)), edited = Replaced(original, P(Stated), "/P -4");
        Equal(PdfPermissions.All, (PdfPermissions)(-4) & PdfPermissions.All, "what the edited /P would say");
        foreach (string password in new[] { User, Owner })
        {
            Equal(Allowed, PdfDocument.Open(edited, password).Security.Permissions, $"{name}, '{password}': the permissions");
            AssertOneFault(edited, FormattableString.Invariant($"(/P -4) than under the key of the file (/Perms says {Stated})"), password);
        }
        // Saved, /P is what /Perms says, and the copy opens in strict mode without a warning.
        byte[] saved = PdfDocument.Open(edited, Owner).ToArray();
        Equal(Stated, Protection(saved).Encryption.GetInt("P"), name + ": /P in the copy");
        Assert.Equal(Entry(Protection(original).Encryption, "Perms"), Entry(Protection(saved).Encryption, "Perms"));
        AssertKept(edited, saved, name + ", /P edited");
        Assert.Empty(PdfDocument.Open(original, Owner).Warnings);
    }

    [Theory]
    [InlineData("AES-256, revision 5")]
    [InlineData("AES-256, revision 6")]
    public static void PermissionsThatDifferOnlyInBitsThatMeanNothingAreNotReported(string name)
    {
        // Bits 7 and 8 are reserved. A writer that clears them in /P and sets them in /Perms contradicts nothing.
        int reserved = Stated & ~0xC0;
        byte[] edited = Replaced(Protected(KindNamed(name)), P(Stated), P(reserved));
        Equal(Allowed, PdfDocument.Open(edited, new PdfOpenOptions { Password = Owner, Strict = true }).Security.Permissions, name + ": the permissions");
        byte[] saved = PdfDocument.Open(edited, Owner).ToArray();
        Equal(reserved, Protection(saved).Encryption.GetInt("P"), name + ": /P goes back as it was");
        // Not recorded for the structure check of CI: the copy has /P as the file had it, and a checker that compares
        // all 32 bits with /Perms warns about that, as it would about the original.
        AssertKept(edited, saved, name + ", reserved bits", record: false);
    }

    // ---- RC4 40 ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(-64, PdfPermissions.None)]
    [InlineData(-64 | 4, PdfPermissions.Print | PdfPermissions.PrintHighQuality)]
    [InlineData(-64 | 8, PdfPermissions.Modify | PdfPermissions.Assemble)]
    [InlineData(-64 | 16, PdfPermissions.CopyContent | PdfPermissions.ExtractForAccessibility)]
    [InlineData(-64 | 32, PdfPermissions.Annotate | PdfPermissions.FillForms)]
    [InlineData(-4, PdfPermissions.All)]
    // Bits 9 to 12 clear, which later revisions read as four things forbidden: revision 2 has no such bits.
    [InlineData(unchecked((int)0xFFFFF0FC), PdfPermissions.All)]
    public static void Rc440ReportsItsFourPermissionsAndWhatGoesWithThemThere(int p, PdfPermissions expected)
    {
        byte[] pdf = Protected(KindNamed("RC4 40"), new Options(P: p));
        foreach (string password in new[] { User, Owner })
            Equal(expected, PdfDocument.Open(pdf, password).Security.Permissions, $"/P {p}, '{password}'");
        AssertKept(pdf, PdfDocument.Open(pdf, Owner).ToArray(), $"RC4 40, /P {p}");
        // Later revisions have a bit for each of the eight.
        foreach (string later in new[] { "RC4 128", "AES-128", "AES-256, revision 6" })
            Equal((PdfPermissions)p & PdfPermissions.All, PdfDocument.Open(Protected(KindNamed(later), new Options(P: p)), User).Security.Permissions, $"{later}, /P {p}");
    }

    // ---- /Extensions ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("", "ADBE 8")]
    [InlineData("/Theirs <</BaseVersion /1.7 /ExtensionLevel 3>>", "Theirs 3, ADBE 8")]
    [InlineData("/ADBE <</BaseVersion /1.7 /ExtensionLevel 3>> /Theirs <</BaseVersion /1.7 /ExtensionLevel 1>>", "ADBE 8, Theirs 1")]
    [InlineData("/ADBE <</BaseVersion /1.7 /ExtensionLevel 11>>", "ADBE 11")]
    public static void EncryptLeavesWhatOthersDeclaredInTheExtensionsOfTheCatalog(string declared, string expected)
    {
        var doc = PdfDocument.Open(Protected(KindNamed("AES-128"), new Options(CatalogEntries: declared.Length == 0 ? "" : $" /Extensions <<{declared}>>")), Owner);
        doc.Security.Encrypt("open-me", "change-me");
        foreach (byte[] saved in new[] { doc.ToArray(), doc.ToArray() })   // the second save finds what the first declared
        {
            var extensions = PdfDocument.Open(TestOutput.Record(saved, "change-me"), "open-me").Catalog.GetDict("Extensions")!;
            Equal(expected, string.Join(", ", extensions.Entries.Keys.Select(key => $"{key} {extensions.GetDict(key)!.GetInt("ExtensionLevel")}")), $"<<{declared}>>");
        }
    }

    // ---- /EncryptMetadata false -----------------------------------------------------------------------------------

    private const string PagePacket = "<?xpacket begin='' id='W5M0MpCehiHzreSzNTczkc9d'?><x:xmpmeta xmlns:x='adobe:ns:meta/'><!-- Words about the page --></x:xmpmeta><?xpacket end='w'?>";

    /// <summary>Metadata in the forms a file may hold it: what the stream decodes to, as it is stored, and the entries that go with that.</summary>
    private static (byte[] Decoded, byte[] Stored, string Entries) MetadataIn(string form)
    {
        byte[] plain = Encoding.Latin1.GetBytes(PagePacket);
        switch (form)
        {
            case "a packet": return (plain, plain, "");
            case "packed with Flate":
                using (var packed = new MemoryStream())
                {
                    using (var zlib = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Optimal)) zlib.Write(plain);
                    return (plain, packed.ToArray(), "/Filter /FlateDecode");
                }
            case "UTF-16": { byte[] wide = [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(PagePacket)]; return (wide, wide, ""); }
            case "UTF-16 with letters whose bytes are below 32": { byte[] wide = [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("<x:xmpmeta xmlns:x='adobe:ns:meta/'>Привет, мир ’ Ąę</x:xmpmeta>")]; return (wide, wide, ""); }
            case "UTF-16 with the low byte first and no mark": { byte[] wide = Encoding.Unicode.GetBytes("  " + PagePacket.Replace("Words", "Слова")); return (wide, wide, ""); }
            case "UTF-32": { byte[] wide = [0, 0, 0xFE, 0xFF, .. new UTF32Encoding(true, false).GetBytes(PagePacket.Replace("Words", "Слова ’"))]; return (wide, wide, ""); }
            case "UTF-32 without a mark": { byte[] wide = new UTF32Encoding(true, false).GetBytes(PagePacket.Replace("Words", "Слова ’")); return (wide, wide, ""); }
            case "with form feeds": { byte[] fed = Encoding.Latin1.GetBytes("\f\r\n" + PagePacket.Replace("><", ">\f<")); return (fed, fed, ""); }
            case "empty": return ([], [], "");
            case "white space alone": { byte[] blank = Encoding.Latin1.GetBytes(new string(' ', 40) + "\r\n\t\f" + new string(' ', 40)); return (blank, blank, ""); }
            case "UTF-8 with a byte-order mark": { byte[] marked = [0xEF, 0xBB, 0xBF, .. plain]; return (marked, marked, ""); }
            case "starting with rdf:RDF": { byte[] rdf = Encoding.Latin1.GetBytes("<rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'><!-- Words about the page --></rdf:RDF>"); return (rdf, rdf, ""); }
            default: { byte[] words = Encoding.Latin1.GetBytes("Words about the page that are no XML at all"); return (words, words, ""); }
        }
    }

    private static byte[] OtherMetadataOf(PdfDocument doc, bool ofTheFont)
    {
        var page = doc.Pages[0].Dictionary;
        var holder = ofTheFont ? page.GetDict("Resources")!.GetDict("Font")!.GetDict("F1")! : page;
        return Assert.IsType<PdfStream>(holder.Get("Metadata")).Decode();
    }

    private static readonly string[] FormsOfXml = ["a packet", "packed with Flate", "UTF-16", "UTF-8 with a byte-order mark", "starting with rdf:RDF",
        "UTF-16 with letters whose bytes are below 32", "UTF-16 with the low byte first and no mark", "UTF-32", "UTF-32 without a mark", "with form feeds", "empty", "white space alone"];

    public static TheoryData<string, string, bool, bool> MetadataInEveryFormAndPlace =>
        new(from name in new[] { "RC4 128, version 4", "AES-128", "AES-256, revision 5", "AES-256, revision 6" }
            from form in FormsOfXml
            from ofTheFont in new[] { false, true }
            from encrypted in new[] { false, true }
            select (name, form, ofTheFont, encrypted));

    internal static byte[] WithOtherMetadata(string name, string form, bool ofTheFont, bool encrypted)
    {
        var (_, stored, entries) = MetadataIn(form);
        return Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: Encoding.Latin1.GetString(stored), PageMetadataEntries: entries, MetadataOfTheFont: ofTheFont, PageMetadataEncrypted: encrypted));
    }

    [Theory]
    [MemberData(nameof(MetadataInEveryFormAndPlace))]
    public static void WhereMetadataIsLeftReadableMetadataElsewhereIsReadWhicheverWayItWasWrittenAndSavedSoThatEveryReaderReadsIt(string name, string form, bool ofTheFont, bool encrypted)
    {
        // /EncryptMetadata false leaves the metadata of the document in the clear. Of a metadata stream elsewhere,
        // some programs say the same and some encrypt it: what the stream holds, unpacked, tells which it is.
        var (decoded, stored, _) = MetadataIn(form);
        byte[] original = WithOtherMetadata(name, form, ofTheFont, encrypted);
        string what = $"{name}, metadata of the {(ofTheFont ? "font" : "page")}, {form}, {(encrypted ? "encrypted" : "in the clear")}";
        // Nothing, encrypted, is nothing with RC4, and 32 bytes with AES.
        if (stored.Length > 0) Equal(!encrypted, original.AsSpan().IndexOf(stored) >= 0, what + ": the test file has it in the clear");
        foreach (string password in new[] { User, Owner })
        {
            var doc = PdfDocument.Open(original, new PdfOpenOptions { Password = password, Strict = true });
            Assert.Equal(decoded, OtherMetadataOf(doc, ofTheFont));
            AssertReadsRight(doc, what);
        }
        // Saved, it is in the clear and says so itself, which every reader goes by: once, and saved again.
        byte[] saved = PdfDocument.Open(original, Owner).ToArray(), again = PdfDocument.Open(saved, Owner).ToArray();
        foreach (byte[] copy in new[] { saved, again })
        {
            True(Holds(copy, "Words of the metadata") && copy.AsSpan().IndexOf(stored) >= 0, what + ": what is in the clear in the copy");
            string marked = form == "packed with Flate" ? "/Filter [/Crypt /FlateDecode] /DecodeParms [<</Name /Identity>> null]" : "/Filter [/Crypt] /DecodeParms [<</Name /Identity>>]";
            Equal(1, Regex.Matches(Encoding.Latin1.GetString(copy), Regex.Escape("/Crypt")).Count, what + ": streams that name a crypt filter in the copy");
            Assert.Contains(marked, Encoding.Latin1.GetString(copy));
            foreach (string password in new[] { User, Owner })
                Assert.Equal(decoded, OtherMetadataOf(PdfDocument.Open(copy, password), ofTheFont));
            AssertKept(original, copy, what);
        }
    }

    [Theory]
    [InlineData("RC4 128, version 4")]
    [InlineData("AES-128")]
    [InlineData("AES-256, revision 6")]
    public static void MetadataElsewhereThatReadsNeitherWayIsKeptAsFoundWithAWarningAndSavedEncrypted(string name)
    {
        var (_, stored, _) = MetadataIn("no XML");
        foreach (bool encrypted in new[] { false, true })
        {
            // In the clear it is no XML; encrypted it is no XML either once decrypted. Nothing tells which it is.
            byte[] original = WithOtherMetadata(name, "no XML", false, encrypted);
            string what = $"{name}, no XML, {(encrypted ? "encrypted" : "in the clear")}";
            var doc = PdfDocument.Open(original, Owner);
            byte[] found = OtherMetadataOf(doc, false);
            Equal(!encrypted, found.AsSpan().SequenceEqual(stored), what + ": it is as the file has it");
            True(original.AsSpan().IndexOf(found) >= 0, what + ": it is as the file has it, byte for byte");
            var warning = Assert.Single(doc.Warnings);
            Equal(PdfWarningKind.StreamNotDecoded, warning.Kind, what);
            Assert.Contains("reads as metadata neither as it stands nor after decrypting", warning.Message);
            Assert.Contains("It is kept as the file has it.", warning.Message);
            var strict = PdfDocument.Open(original, new PdfOpenOptions { Password = Owner, Strict = true });
            Assert.Throws<PdfFormatException>(() => OtherMetadataOf(strict, false));
            // It is not certain that this is metadata, so the copy has these bytes encrypted, and saving says so:
            // read from the copy they are the same, and nothing is left to warn about.
            byte[] saved = doc.ToArray();
            False(saved.AsSpan().IndexOf(found) >= 0, what + ": the copy has it in the clear");
            Assert.Contains("It is saved encrypted like the other streams, because it is not certain that it is metadata", Assert.Single(doc.Warnings, warning => warning.Kind == PdfWarningKind.ObjectRepaired).Message);
            foreach (string password in new[] { User, Owner })
                Assert.Equal(found, OtherMetadataOf(PdfDocument.Open(saved, new PdfOpenOptions { Password = password, Strict = true }), false));
            AssertKept(original, saved, what);
        }
    }

    [Fact]
    public static void EncryptedMetadataWhoseFirstStoredByteHappensToBeAnAngleBracketIsNotTakenForClear()
    {
        // One file in 256 has it so. The permissions go into the key, so they are changed until the file is one of them.
        var kind = KindNamed("RC4 128, version 4");
        byte[] plain = Encoding.Latin1.GetBytes(PagePacket);
        for (int i = 0; i < 20000; i++)
        {
            byte[] original = Protected(kind, new Options(EncryptMetadata: false, PageMetadata: PagePacket, PageMetadataEncrypted: true, P: Stated ^ (i << 12)));
            string text = Encoding.Latin1.GetString(original);
            int at = text.IndexOf("stream\n", text.IndexOf("\n8 0 obj", StringComparison.Ordinal), StringComparison.Ordinal) + 7;
            if (original[at] != (byte)'<') continue;
            False(original.AsSpan().IndexOf(plain) >= 0, "the test file has the metadata of the page in the clear");
            foreach (string password in new[] { User, Owner })
                Assert.Equal(plain, OtherMetadataOf(PdfDocument.Open(original, new PdfOpenOptions { Password = password, Strict = true }), false));
            byte[] saved = PdfDocument.Open(original, Owner).ToArray();
            Assert.Equal(plain, OtherMetadataOf(PdfDocument.Open(TestOutput.Record(saved, Owner), User), false));
            return;
        }
        Assert.Fail("No file of 20,000 has encrypted metadata that starts with '<'.");
    }

    [Theory]
    [InlineData("AES-128")]
    [InlineData("AES-256, revision 6")]
    public static void ClearMetadataTooShortToBeEncryptedIsNotTakenForAnEncryptedEmptyPacket(string name)
    {
        // Decrypting with AES gives nothing for fewer than 32 bytes. That is no sign of an empty packet that was encrypted.
        foreach (string words in new[] { "Words", "Sixteen bytes ok", "Words about the page" })
        {
            byte[] original = Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: words));
            var doc = PdfDocument.Open(original, Owner);
            Assert.Equal(Encoding.Latin1.GetBytes(words), OtherMetadataOf(doc, false));
            Assert.Equal(Encoding.Latin1.GetBytes(words), OtherMetadataOf(PdfDocument.Open(TestOutput.Record(doc.ToArray(), Owner), User), false));
        }
    }

    [Theory]
    [InlineData("RC4 40")]
    [InlineData("RC4 128")]
    public static void InEncryptionVersionsOneAndTwoMetadataIsReadWhicheverWayItWasWrittenAndSavedEncrypted(string name)
    {
        // /EncryptMetadata is not theirs: their metadata is encrypted like any stream. A file that has the entry
        // all the same may have been written by a program that went by it. Both are read; the copy has every
        // stream encrypted and no such entry, so every program reads it the same way.
        foreach (string form in new[] { "a packet", "packed with Flate", "UTF-16", "empty", "no XML" })
            foreach (bool encrypted in new[] { false, true })
            {
                var (decoded, stored, entries) = MetadataIn(form);
                // Encrypted, as the format has it, with the entry that says otherwise; or in the clear, as the entry says.
                byte[] original = encrypted
                    ? Protected(KindNamed(name), new Options(PageMetadata: Encoding.Latin1.GetString(stored), PageMetadataEntries: entries, Defaults: "/EncryptMetadata false"))
                    : WithOtherMetadata(name, form, false, false);
                string what = $"{name}, {form}, {(encrypted ? "encrypted" : "in the clear")}";
                Equal(!encrypted, Holds(original, "Words of the metadata"), what + ": the test file has the metadata of the document in the clear");
                // What is no XML either way tells nothing about how it was written: it is kept as the file has it,
                // with a warning, so that what was in the clear is not decrypted into noise.
                bool unsure = form == "no XML";
                if (unsure)
                {
                    decoded = OtherMetadataOf(PdfDocument.Open(original, Owner), false);
                    Equal(!encrypted, decoded.AsSpan().SequenceEqual(stored), what + ": it is what was written");
                    True(original.AsSpan().IndexOf(decoded) >= 0, what + ": it is as the file has it, byte for byte");
                }
                foreach (string password in new[] { User, Owner })
                {
                    var read = PdfDocument.Open(original, password);
                    Assert.Equal(decoded, OtherMetadataOf(read, false));
                    AssertReadsRight(read, what);
                    Equal(unsure ? 1 : 0, read.Warnings.Count, what + ": warnings");
                    if (unsure) Assert.Contains("It is kept as the file has it.", read.Warnings[0].Message);
                }
                var doc = PdfDocument.Open(original, Owner);
                byte[] saved = doc.ToArray(), again = PdfDocument.Open(saved, Owner).ToArray();
                // What was read as the file has it and is encrypted in the copy is told about: the metadata of the
                // document, and that of the page where it holds anything.
                Equal(string.Join(", ", new[] { encrypted ? null : "6", (unsure || !encrypted) && stored.Length > 0 ? "8" : null }.Where(number => number != null)), string.Join(", ", doc.Warnings.Where(warning => warning.Kind == PdfWarningKind.ObjectRepaired).Select(warning => warning.ObjectNumber)), what + ": the streams told about");
                foreach (byte[] copy in new[] { saved, again })
                {
                    False(Encoding.Latin1.GetString(copy).Contains("/Crypt") || Encoding.Latin1.GetString(copy).Contains("/EncryptMetadata"), what + ": the copy names a crypt filter, or says its metadata is not encrypted");
                    False(Holds(copy, "Words of the metadata") || (stored.Length > 0 && copy.AsSpan().IndexOf(stored) >= 0), what + ": metadata can be read in the copy without a password");
                    foreach (string password in new[] { User, Owner })
                        Assert.Equal(decoded, OtherMetadataOf(PdfDocument.Open(copy, new PdfOpenOptions { Password = password, Strict = true }), false));
                    AssertKept(original, copy, what);
                }
            }
        // Metadata of the document that saving brings up to date, and so writes as another stream, is told about
        // all the same: it was readable, and is not in the copy.
        string packet = "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'/></x:xmpmeta>".PadRight(Xmp.Length);
        var anew = PdfDocument.Open(Replaced(WithOtherMetadata(name, "empty", false, false), Encoding.Latin1.GetString(Xmp), packet), Owner);
        byte[] written = anew.ToArray();
        Equal("ObjectRepaired 6", string.Join(", ", anew.Warnings.Select(warning => $"{warning.Kind} {warning.ObjectNumber}")), name + ": the warnings of a file whose metadata was written anew");
        False(Holds(written, "adobe:ns:meta"), name + ": the metadata that was written anew can be read without a password");
    }

    [Theory]
    [InlineData("AES-256, revision 6", true)]
    [InlineData("AES-128", true)]
    [InlineData("RC4 128, version 4", true)]
    [InlineData("AES-256, revision 6", false)]
    public static void TwoHundredStreamsMarkedAsMetadataThatEachUnpackToSixtyFourMegabytesAreToldApartWithoutUnpackingThem(string name, bool encrypted)
    {
        // Each begins as XML does and goes on for 64 MB. Telling whether it is encrypted takes its first bytes only.
        byte[] bomb;
        using (var packed = new MemoryStream())
        {
            using (var zlib = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Optimal))
            {
                zlib.Write("<x:xmpmeta xmlns:x='adobe:ns:meta/'>"u8);
                byte[] spaces = new byte[1024 * 1024];
                Array.Fill(spaces, (byte)' ');
                for (int i = 0; i < 64; i++) zlib.Write(spaces);
            }
            bomb = packed.ToArray();
        }
        True(bomb.Length > Encoding.Latin1.GetByteCount("x") * 60000, $"the packed data is {bomb.Length} bytes");
        byte[] original = Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: Encoding.Latin1.GetString(bomb), PageMetadataEntries: "/Filter /FlateDecode", PageMetadataEncrypted: encrypted, MoreMetadata: 199));
        // Opening reads on this thread: what it allocates is counted alone, not with what tests running beside it allocate.
        long before = GC.GetAllocatedBytesForCurrentThread();
        double started = ThreadCpu.Seconds();
        var doc = PdfDocument.Open(original, Owner);
        var streams = Assert.IsType<PdfArray>(doc.Pages[0].Dictionary.Get("More")).Items.Select(item => Assert.IsType<PdfStream>(item.Resolve())).ToList();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        double cpu = ThreadCpu.Seconds() - started;
        Equal(199, streams.Count, name);
        Assert.Empty(doc.Warnings);
        True(streams.TrueForAll(stream => stream.RawData.Span.SequenceEqual(bomb)), name + ": each is read as the packed data it is");
        // The file is 12 MB. Unpacking the streams would be 12.8 GB, twice where both readings are tried.
        string took = $"{name}: loading took {cpu * 1000:0} ms of processor time and {allocated / (1024 * 1024)} MB for a file of {original.Length / (1024 * 1024)} MB";
        True(allocated < 20L * original.Length, took);
        InTime(cpu < 5, took);
    }

    [Theory]
    [InlineData("AES-128", false)]
    [InlineData("AES-256, revision 6", true)]
    public static void AStreamMarkedAsMetadataThatUnpacksWithoutEndStaysWithinTheLimitAndIsNotSlow(string name, bool encrypted)
    {
        byte[] bomb;
        using (var packed = new MemoryStream())
        {
            using (var zlib = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Optimal)) zlib.Write(new byte[64 * 1024 * 1024]);
            bomb = packed.ToArray();
        }
        byte[] original = Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: Encoding.Latin1.GetString(bomb), PageMetadataEntries: "/Filter /FlateDecode", PageMetadataEncrypted: encrypted));
        double started = ThreadCpu.Seconds();
        var doc = PdfDocument.Open(original, new PdfOpenOptions { Password = Owner, MaxDecodedSize = 1024 * 1024 });
        var stream = Assert.IsType<PdfStream>(doc.Pages[0].Dictionary.Get("Metadata"));
        // It is no XML either way. That its start unpacks one way and not the other tells how it was written,
        // from the same few bytes; unpacking all of it is refused as for any stream.
        Assert.Empty(doc.Warnings);
        Assert.Contains("unpacks to more than 1,048,576 bytes", Assert.Throws<PdfFormatException>(() => stream.Decode()).Message);
        byte[] saved = doc.ToArray();
        double cpu = ThreadCpu.Seconds() - started;
        True(cpu < 20, $"{name}: took {cpu * 1000:0} ms of processor time");
        // It is no XML, so not certainly metadata: the copy has it encrypted, and saving says so where it was readable.
        False(saved.AsSpan().IndexOf(stream.RawData.Span) >= 0, name + ": the copy has it in the clear");
        Equal(encrypted ? 0 : 1, doc.Warnings.Count(warning => warning.Kind == PdfWarningKind.ObjectRepaired), name + ": streams told about");
        Assert.True(Assert.IsType<PdfStream>(PdfDocument.Open(saved, User).Pages[0].Dictionary.Get("Metadata")).RawData.Span.SequenceEqual(stream.RawData.Span));
    }

    [Theory]
    [InlineData("AES-128")]
    [InlineData("AES-256, revision 6")]
    public static void WhereMetadataIsEncryptedEveryMetadataStreamIsWhateverItHolds(string name)
    {
        foreach (string form in new[] { "a packet", "packed with Flate", "UTF-16" })
        {
            var (decoded, stored, entries) = MetadataIn(form);
            byte[] original = Protected(KindNamed(name), new Options(PageMetadata: Encoding.Latin1.GetString(stored), PageMetadataEntries: entries));
            byte[] saved = PdfDocument.Open(original, Owner).ToArray();
            foreach (byte[] file in new[] { original, saved })
            {
                False(file.AsSpan().IndexOf(stored) >= 0, $"{name}, {form}: the metadata of the page is in the clear");
                Assert.Equal(decoded, OtherMetadataOf(PdfDocument.Open(file, User), false));
            }
            AssertKept(original, saved, $"{name}, {form}, metadata encrypted");
        }
    }
}

/// <summary>
/// NUXPDF-82: another reader opens copies of files with metadata on a page or a font. A class of its own, so that it
/// runs beside the other tests of <see cref="ProtectionKeptTests"/> and not after them; the helpers are there.
/// </summary>
public static class ProtectionKeptReadingTests
{
    [Theory]
    [InlineData("RC4 128, version 4", "packed with Flate", false, false)]
    [InlineData("RC4 128, version 4", "a packet", false, true)]
    [InlineData("AES-128", "packed with Flate", false, false)]
    [InlineData("AES-128", "packed with Flate", false, true)]
    [InlineData("AES-128", "UTF-16", true, false)]
    [InlineData("AES-256, revision 6", "starting with rdf:RDF", false, true)]
    [InlineData("AES-256, revision 6", "packed with Flate", true, false)]
    [InlineData("AES-256, revision 6", "packed with Flate", false, true)]
    public static void AnotherReaderOpensTheCopyOfAFileWithMetadataOnAPageOrAFontWhicheverWayItWasWritten(string name, string form, bool ofTheFont, bool encrypted)
    {
        byte[] original = WithOtherMetadata(name, form, ofTheFont, encrypted);
        byte[] saved = PdfDocument.Open(original, Owner).ToArray();
        foreach (byte[] file in new[] { original, saved })
            foreach (string password in new[] { User, Owner })
                Assert.Equal(Text, IndependentReader.TextOf(file, password));
    }
}

public static partial class ProtectionKeptTests
{
    [Theory]
    [InlineData("AES-128")]
    [InlineData("AES-256, revision 6")]
    public static void TheMetadataOfTheDocumentIsReadAsItStandsWhateverItHoldsAndSavedEncryptedWhereItIsNoXml(string name)
    {
        // Not an XMP packet: it is read as it stands because the catalog names it, not because of what it looks like.
        byte[] original = Replaced(Protected(KindNamed(name), new Options(EncryptMetadata: false)), "<?xpacket begin", "#?xpacket begin");
        var doc = PdfDocument.Open(original, Owner);
        Assert.Equal(Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Xmp).Replace("<?xpacket begin", "#?xpacket begin")), Assert.IsType<PdfStream>(doc.Catalog.Get("Metadata")).Decode());
        Assert.Empty(doc.Warnings);   // nothing in it was looked at to tell
        // Saved, it is encrypted, because it does not begin as XML does and so is not certainly metadata. Saving
        // says so; the catalog names it still, and it reads the same.
        byte[] saved = doc.ToArray();
        False(Holds(saved, "#?xpacket begin"), name + ": the metadata of the document is in the clear in the copy");
        Assert.Contains("it does not begin as XML does", Assert.Single(doc.Warnings, warning => warning.Kind == PdfWarningKind.ObjectRepaired).Message);
        Assert.Equal(Assert.IsType<PdfStream>(doc.Catalog.Get("Metadata")).Decode(), Assert.IsType<PdfStream>(PdfDocument.Open(TestOutput.Record(saved, Owner), User).Catalog.Get("Metadata")).Decode());
    }

    // ---- a crypt filter of the other version ------------------------------------------------------------------------

    [Theory]
    [InlineData("RC4 128, version 4", "/CFM /V2", "/CFM /AESV3")]   // RC4 read as AES: PdfFormatException or noise, as before
    [InlineData("AES-256, revision 5", "/CFM /AESV3", "/CFM /V2")]
    [InlineData("AES-256, revision 6", "/CFM /AESV3", "/CFM /V2")]
    public static void Rc4NamedInAFileOfAes256IsRefused(string name, string from, string to)
    {
        byte[] pdf = Replaced(Protected(KindNamed(name)), from, to);
        if (KindNamed(name).V != 5) return;   // only version 5 can be told to contradict itself
        foreach (string password in new[] { User, Owner, "" })
        {
            var refused = Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Open(pdf, password));
            Assert.Contains("'V2', which is RC4, in a file of encryption version 5", refused.Message);
            Assert.Contains("version 5 encrypts with AES by a key of 256 bits, which RC4 does not take", refused.Message);
        }
    }

    [Theory]
    [InlineData("AES-128", "/CFM /AESV2", "/CFM /AESV3")]
    [InlineData("AES-256, revision 5", "/CFM /AESV3", "/CFM /AESV2")]
    [InlineData("AES-256, revision 6", "/CFM /AESV3", "/CFM /AESV2")]
    public static void AesUnderTheNameOfTheOtherVersionIsReadAndGoesBackAsItWas(string name, string from, string to)
    {
        // AES is AES under either name, and the key is the one the version gives: the file reads, and is not refused.
        byte[] original = Replaced(Protected(KindNamed(name)), from, to);
        foreach (string password in new[] { User, Owner })
            AssertReadsRight(PdfDocument.Open(original, new PdfOpenOptions { Password = password, Strict = true }), $"{name}, {to}, '{password}'");
        byte[] saved = PdfDocument.Open(original, Owner).ToArray();
        Assert.Contains(to, Encoding.Latin1.GetString(saved));
        // Not recorded for the structure check of CI: the copy names the method as the file did, which a checker may refuse.
        AssertKept(original, saved, $"{name}, {to}", record: false);
    }

    [Fact]
    public static void Rc4InAFileOfAes256ThatOnlyAStreamNamesIsRefusedWhenThatStreamIsRead()
    {
        var kind = KindNamed("AES-256, revision 6");
        // Defined and named by nothing: the file is read and saved as if it were not there.
        byte[] unused = Replaced(Protected(kind), "/CF <</StdCF", "/CF <</Other <</CFM /V2>> /StdCF");
        AssertKept(unused, PdfDocument.Open(unused, Owner).ToArray(), "a filter nobody names");
        // Named by the content of the page.
        byte[] named = Replaced(Protected(kind, new Options(ContentEntries: "/Filter /Crypt /DecodeParms <</Name /Other>>")), "/CF <</StdCF", "/CF <</Other <</CFM /V2>> /StdCF");
        var doc = PdfDocument.Open(named, Owner);
        Equal(Title, doc.Info.Title, "the rest of the file is read");
        Assert.Contains("'V2', which is RC4, in a file of encryption version 5", Assert.Throws<PdfNotSupportedException>(() => ContentOf(doc.Pages[0])).Message);
        Assert.Throws<PdfNotSupportedException>(() => doc.ToArray());
    }

    // ---- the value of a signature -----------------------------------------------------------------------------------

    private static (byte[] Value, string Reason) SignatureOf(PdfDocument doc)
    {
        var signature = Assert.IsType<PdfDictionary>(doc.Catalog.GetDict("Perms")!.Get("DocMDP"));
        return (Assert.IsType<PdfString>(signature.Get("Contents")).Bytes, Assert.IsType<PdfString>(signature.Get("Reason")).ToText());
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void TheValueOfASignatureIsReadAsItStandsAndSavedAsItStands(string name)
    {
        // A signature says what it is, a time stamp too, or it leaves its type out: spaces stand where "/Type /Sig" stood.
        byte[] typed = Protected(KindNamed(name), new Options(Signed: true));
        byte[] stamp = Protected(KindNamed(name), new Options(Signed: true, SignatureType: "DocTimeStamp"));
        foreach (var (how, original) in new[] { ("/Type /Sig", typed), ("/Type /DocTimeStamp", stamp), ("no type", Replaced(typed, "<</Type /Sig /Filter", "<<" + new string(' ', 11) + "/Filter")) })
        {
            string hex = Convert.ToHexString(SignatureValue);
            True(Encoding.Latin1.GetString(original).Contains($"/Contents <{hex}>") && !Holds(original, Reason), $"{name}, {how}: the test file has the value as it is and the reason encrypted");
            foreach (string password in new[] { User, Owner })
            {
                var (value, reason) = SignatureOf(PdfDocument.Open(original, new PdfOpenOptions { Password = password, Strict = true }));
                Assert.Equal(SignatureValue, value);
                Equal(Reason, reason, $"{name}, {how}, '{password}': the other strings of the signature are decrypted");
            }
            foreach (bool compress in new[] { false, true })
            {
                var doc = PdfDocument.Open(original, Owner);
                doc.CompressObjects = compress;
                byte[] saved = doc.ToArray();
                string what = $"{name}, {how}, object streams {compress}";
                // On its own the signature is an object whose strings are encrypted one by one, all but this one.
                if (!compress) True(Encoding.Latin1.GetString(saved).Contains($"/Contents <{hex}>"), what + ": the value is in the copy as it is");
                False(Holds(saved, Reason), what + ": the reason can be read in the copy");
                foreach (string password in new[] { User, Owner })
                {
                    var (value, reason) = SignatureOf(PdfDocument.Open(saved, password));
                    Assert.Equal(SignatureValue, value);
                    Equal(Reason, reason, $"{what}, '{password}': the reason");
                }
                // Recorded for the structure check of CI only where the signature says it is one: a checker that goes by
                // /Type /Sig alone would take the value of the others for an encrypted string.
                AssertKept(original, saved, what, record: original == typed);
            }
        }
    }

    [Fact]
    public static void EncryptWritesTheValueOfASignatureAsItIsAndEncryptsEveryOtherString()
    {
        var doc = new PdfDocument { CompressObjects = false };
        var page = doc.AddPage();
        var signature = new PdfDictionary { ["Type"] = new PdfName("Sig"), ["Filter"] = new PdfName("Adobe.PPKLite"), ["ByteRange"] = new PdfArray(0, 10, 20, 30), ["Contents"] = new PdfString(SignatureValue, hex: true), ["Reason"] = PdfString.FromText(Reason) };
        // Not a signature: /Contents is the text of a note here, and is encrypted like any string.
        var note = new PdfDictionary { ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Text"), ["Rect"] = new PdfArray(10, 10, 30, 30), ["Contents"] = PdfString.FromText("A note nobody may read") };
        var untyped = new PdfDictionary { ["ByteRange"] = new PdfArray(0, 1, 2, 3), ["Contents"] = PdfString.FromText("Words that are no signature") };
        doc.Catalog["Perms"] = new PdfDictionary { ["DocMDP"] = new PdfRef(signature), ["Other"] = new PdfRef(untyped) };
        page.Dictionary["Annots"] = new PdfArray(new PdfObject[] { new PdfRef(note) });
        doc.Security.Encrypt("open-me", "change-me");
        byte[] saved = TestOutput.Record(doc.ToArray(), "change-me");
        True(Encoding.Latin1.GetString(saved).Contains($"/Contents <{Convert.ToHexString(SignatureValue)}>"), "the value of the signature is in the file as it is");
        foreach (string secret in new[] { Reason, "A note nobody may read", "Words that are no signature" })
            False(Holds(saved, secret), $"'{secret}' can be read in the file");
        var again = PdfDocument.Open(saved, new PdfOpenOptions { Password = "open-me", Strict = true });
        Assert.Equal(SignatureValue, SignatureOf(again).Value);
        Equal(Reason, SignatureOf(again).Reason, "the reason");
        Equal("A note nobody may read", Assert.IsType<PdfString>(((PdfDictionary)again.Pages[0].Dictionary.GetArray("Annots")![0].Resolve()).Get("Contents")).ToText(), "the note");
        Equal("Words that are no signature", Assert.IsType<PdfString>(((PdfDictionary)again.Catalog.GetDict("Perms")!.Get("Other")!).Get("Contents")).ToText(), "a dictionary with a byte range and no handler");
    }

    // ---- an entry that is damaged, missing or of the wrong kind ----------------------------------------------------

    /// <summary>The file with the first hexadecimal digit of one entry of its encryption dictionary changed.</summary>
    private static byte[] Damaged(byte[] pdf, string entry) => WithEntry(pdf, entry, bytes => RawPdf.Hex([(byte)(bytes[0] ^ 0x80), .. bytes[1..]]));

    private const string BothCalls = "Call Security.Encrypt(...) to protect the saved file with AES-256 and passwords of your choice, or Security.RemoveEncryption() to save it without protection.";

    [Theory]
    [InlineData("AES-256, revision 5", "OE")]
    [InlineData("AES-256, revision 6", "OE")]
    [InlineData("AES-256, revision 5", "Perms")]
    [InlineData("AES-256, revision 6", "Perms")]
    public static void AKeyThatDoesNotFitWhatTheFileHoldsUnderItIsReportedAndNotWrittenBack(string name, string entry)
    {
        // With /OE damaged the owner password gives a wrong key, and the content reads as noise. Written back, the
        // copy would be encrypted with that key, and the user password, which opens the original, would not read it.
        byte[] original = Protected(KindNamed(name)), damaged = Damaged(original, entry);
        AssertOneFault(damaged, "/Perms, which is encrypted with the key of the file, does not decrypt to what it has to hold");
        var doc = PdfDocument.Open(damaged, Owner);
        Equal(entry == "Perms", doc.Info.Title == Title, $"{name}: the content reads right only where the key is right");
        foreach (var save in new Action[] { () => doc.ToArray(), () => doc.Save(new MemoryStream()) })
        {
            var refused = Assert.Throws<PdfNotSupportedException>(save);
            Assert.StartsWith("This file is protected in a way that NuxPdf reads and cannot write back: what its encryption dictionary holds under the key of the file (/Perms) does not fit the key that the password gave", refused.Message);
            Assert.EndsWith(BothCalls, refused.Message);
        }
        // The user password takes the key from /UE, which is whole: nothing to report where only /OE is damaged.
        var user = PdfDocument.Open(damaged, User);
        AssertReadsRight(user, $"{name}, damaged /{entry}, the user password");
        Equal(entry == "Perms" ? 1 : 0, user.Warnings.Count, $"{name}, damaged /{entry}: warnings with the user password");
        if (entry != "Perms") return;
        // Each of the two calls settles it.
        doc.Security.RemoveEncryption();
        AssertReadsRight(PdfDocument.Open(doc.ToArray(), new PdfOpenOptions { Strict = true }), name + ", saved without protection");
        var other = PdfDocument.Open(damaged, Owner);
        other.Security.Encrypt("open-me", "change-me");
        AssertReadsRight(PdfDocument.Open(TestOutput.Record(other.ToArray(), "change-me"), new PdfOpenOptions { Password = "open-me", Strict = true }), name + ", protected anew");
    }

    [Theory]
    [InlineData("AES-256, revision 5")]
    [InlineData("AES-256, revision 6")]
    public static void ADamagedUserKeyEntryCannotBeSeenWithTheOwnerPasswordAndGoesBackAsItWas(string name)
    {
        // The owner password takes the key from /OE, and /Perms fits it. Nothing shows that /UE is damaged.
        byte[] damaged = Damaged(Protected(KindNamed(name)), "UE");
        var doc = PdfDocument.Open(damaged, new PdfOpenOptions { Password = Owner, Strict = true });
        AssertReadsRight(doc, name + ", damaged /UE, the owner password");
        byte[] saved = PdfDocument.Open(damaged, Owner).ToArray();
        Assert.Equal(Entry(Protection(damaged).Encryption, "UE"), Entry(Protection(saved).Encryption, "UE"));
        AssertReadsRight(PdfDocument.Open(saved, Owner), name + ", the copy");
        // The user password shows it: the key it gives does not fit /Perms.
        AssertOneFault(damaged, "does not decrypt to what it has to hold", User);
    }

    /// <summary>Encryption dictionaries with a fault that is read all the same: what the warning says, and what the copy has.</summary>
    private static readonly (string What, int MinRevision, string Says, Func<Kind, byte[]> Pdf)[] Faults =
    [
        ("no /Filter", 2, "names no security handler (/Filter)", kind => Replaced(Protected(kind), "/Filter /Standard ", "")),
        ("/Filter a list", 2, "names no security handler (/Filter)", kind => Replaced(Protected(kind), "/Filter /Standard ", "/Filter [/Standard] ")),
        ("/Filter a dictionary", 2, "names no security handler (/Filter)", kind => Replaced(Protected(kind), "/Filter /Standard ", "/Filter <</Name /Standard>> ")),
        ("/Filter a reference to nothing", 2, "names no security handler (/Filter)", kind => Replaced(Protected(kind), "/Filter /Standard ", "/Filter 99 0 R ")),
        // Revisions 2 to 4 make the key of the file from /P: without it the file opens only where it was -1.
        ("no /P and everything allowed, the key made from it", -4, "does not give the permissions (/P). They were read as everything allowed", kind => Replaced(Protected(kind, new Options(P: -1)), "/P -1", "")),
        ("no /P and everything allowed, /P a list, the key made from it", -4, "does not give the permissions (/P). They were read as everything allowed", kind => Replaced(Protected(kind, new Options(P: -1)), "/P -1", "/P [-1]")),
        ("/Perms a list", 5, "(/Perms is missing, is not a string or is too short)", kind => WithEntry(Protected(kind), "Perms", _ => "[1 2]")),
        ("/Perms a dictionary", 5, "(/Perms is missing, is not a string or is too short)", kind => WithEntry(Protected(kind), "Perms", _ => "<</A 1>>")),
        ("/Perms a reference to nothing", 5, "(/Perms is missing, is not a string or is too short)", kind => WithEntry(Protected(kind), "Perms", _ => "99 0 R")),
        ("/P a list", 5, "does not give the permissions in the clear (/P)", kind => Replaced(Protected(kind), P(Stated), "/P [1 2]")),
        ("/P a dictionary", 5, "does not give the permissions in the clear (/P)", kind => Replaced(Protected(kind), P(Stated), "/P <</A 1>>")),
        ("/EncryptMetadata a list", 4, "(/EncryptMetadata) with something that is neither true nor false", kind => Protected(kind, new Options(Defaults: "/EncryptMetadata [false]"))),
        ("/EncryptMetadata a dictionary", 4, "(/EncryptMetadata) with something that is neither true nor false", kind => Protected(kind, new Options(Defaults: "/EncryptMetadata <</A false>>"))),
        ("no /Perms", 5, "(/Perms is missing, is not a string or is too short)", kind => WithEntry(Protected(kind), "Perms", _ => "null")),
        ("no /Perms, metadata left readable", 5, "(/Perms is missing, is not a string or is too short)", kind => WithEntry(Protected(kind, new Options(EncryptMetadata: false)), "Perms", _ => "null")),
        ("a short /Perms", 5, "(/Perms is missing, is not a string or is too short)", kind => WithEntry(Protected(kind), "Perms", bytes => RawPdf.Hex(bytes[..15]))),
        ("/Perms a number", 5, "(/Perms is missing, is not a string or is too short)", kind => WithEntry(Protected(kind), "Perms", _ => "7")),
        ("no /P", 5, "does not give the permissions in the clear (/P)", kind => Replaced(Protected(kind), P(Stated), "")),
        ("no /P and no /Perms", 5, "gives the permissions neither in the clear (/P) nor under the key of the file", kind => Replaced(WithEntry(Protected(kind), "Perms", _ => "null"), P(Stated), "")),
        ("/EncryptMetadata a number", 4, "(/EncryptMetadata) with something that is neither true nor false", kind => Protected(kind, new Options(Defaults: "/EncryptMetadata 0"))),
        // Read as missing, which for the streams means not encrypted: these files have their streams in the clear.
        ("/StmF a number", 4, "names the crypt filter of its streams (/StmF) with something that is not a name", kind => Replaced(Protected(kind, new Options(EncryptStreams: false)), "/StmF /Identity", "/StmF 7")),
        ("/StmF a list", 4, "names the crypt filter of its streams (/StmF) with something that is not a name", kind => Replaced(Protected(kind, new Options(EncryptStreams: false)), "/StmF /Identity", "/StmF [/StdCF]")),
        ("/StmF a string", 4, "names the crypt filter of its streams (/StmF) with something that is not a name", kind => Replaced(Protected(kind, new Options(EncryptStreams: false)), "/StmF /Identity", "/StmF (StdCF)")),
        ("/EFF a list", 4, "names the crypt filter of its attachments (/EFF) with something that is not a name. It was read as if the entry were missing, which leaves them to the crypt filter of the streams", kind => Replaced(Protected(kind), "/StrF /StdCF", "/StrF /StdCF /EFF [/StdCF]")),
        ("/EFF a dictionary", 4, "names the crypt filter of its attachments (/EFF) with something that is not a name", kind => Replaced(Protected(kind), "/StrF /StdCF", "/StrF /StdCF /EFF <</CFM /None>>")),
    ];

    // For the tests of the guide's table of exceptions: AES-256 files whose owner password is "owner".
    internal static byte[] Aes256WithADamagedEntry() => Damaged(Protected(KindNamed("AES-256, revision 6")), "Perms");
    internal static byte[] Aes256WithoutPerms() => Faults.Single(fault => fault.What == "no /Perms").Pdf(KindNamed("AES-256, revision 6"));

    public static TheoryData<string, string> FaultsOfEachKind =>
        new(from fault in Faults from kind in Kinds where fault.MinRevision < 0 ? kind.R <= -fault.MinRevision : kind.R >= fault.MinRevision select (fault.What, kind.Name));

    [Theory]
    [MemberData(nameof(FaultsOfEachKind))]
    public static void AFaultInTheEncryptionDictionaryIsReportedAndWrittenRight(string what, string name)
    {
        var (_, _, says, make) = Faults.Single(fault => fault.What == what);
        var kind = KindNamed(name);
        byte[] original = make(kind);
        foreach (string password in new[] { User, Owner }) AssertOneFault(original, says, password);
        var doc = PdfDocument.Open(original, Owner);
        AssertReadsRight(doc, $"{name}, {what}");
        Equal(what.StartsWith("no /P and", StringComparison.Ordinal) ? PdfPermissions.All : PdfDocument.Open(Protected(kind), Owner).Security.Permissions, doc.Security.Permissions, $"{name}, {what}: the permissions");
        byte[] saved = doc.ToArray();
        // The copy has every entry a reader asks for, and opens in strict mode with either password and no warning.
        var encryption = Protection(saved).Encryption;
        Equal("Standard", encryption.GetName("Filter"), $"{name}, {what}: /Filter in the copy");
        True(encryption.Get("P") is PdfNumber, $"{name}, {what}: /P in the copy");
        if (what.Contains("the key made from it")) Equal(-1, encryption.GetInt("P"), $"{name}, {what}: /P in the copy");
        True(encryption.Get("EncryptMetadata") is null or PdfBool, $"{name}, {what}: /EncryptMetadata in the copy");
        Equal(kind.Cfm is null || what.StartsWith("/StmF", StringComparison.Ordinal) ? "no /StmF, no /EFF" : "/StmF /StdCF, no /EFF", $"{(encryption.Get("StmF") is PdfName streams ? "/StmF /" + streams.Value : "no /StmF")}, {(encryption.Get("EFF") is null ? "no /EFF" : "/EFF")}", $"{name}, {what}: the crypt filters the copy names");
        if (kind.R >= 5)
        {
            using var aes = System.Security.Cryptography.Aes.Create();
            aes.Key = Protection(saved).Key;
            byte[] held = aes.DecryptEcb(Entry(encryption, "Perms"), System.Security.Cryptography.PaddingMode.None);
            Equal((encryption.GetInt("P"), "FFFFFFFF", what.EndsWith("left readable", StringComparison.Ordinal) ? "Fadb" : "Tadb"), (BitConverter.ToInt32(held), Convert.ToHexString(held[4..8]), Encoding.Latin1.GetString(held[8..12])), $"{name}, {what}: what /Perms holds in the copy");
        }
        AssertKept(original, saved, $"{name}, {what}");
    }

    [Theory]
    [InlineData("no /Filter", "RC4 128")]
    [InlineData("no /Filter", "AES-256, revision 6")]
    [InlineData("no /Perms", "AES-256, revision 6")]
    [InlineData("no /P", "AES-256, revision 5")]
    public static void AnotherReaderOpensTheCopyOfAFileWhoseEncryptionDictionaryHadAFault(string what, string name)
    {
        byte[] saved = PdfDocument.Open(Faults.Single(fault => fault.What == what).Pdf(KindNamed(name)), Owner).ToArray();
        foreach (string password in new[] { User, Owner })
            Assert.Equal(Text, IndependentReader.TextOf(saved, password));
        Assert.Throws<IndependentReaderException>(() => IndependentReader.TextOf(saved, "nope"));
    }

    [Fact]
    public static void AnotherReaderOpensTheCopyOfAFileWhosePermissionsWereEditedAndOfASignedFile()
    {
        byte[] edited = PdfDocument.Open(Replaced(Protected(KindNamed("AES-256, revision 6")), P(Stated), "/P -4"), Owner).ToArray();
        byte[] signed = PdfDocument.Open(Protected(KindNamed("AES-128"), new Options(Signed: true)), Owner).ToArray();
        foreach (byte[] saved in new[] { edited, signed })
            foreach (string password in new[] { User, Owner })
                Assert.Equal(Text, IndependentReader.TextOf(saved, password));
    }

    // ---- hostile encryption dictionaries ----------------------------------------------------------------------------

    /// <summary>
    /// The text of one entry in the encryption dictionary of a test file, with its key: "/R 6", "/O &lt;...&gt;",
    /// "/CF &lt;&lt;...&gt;&gt;". Null where the file has none. The crypt filter's own entries are found as well.
    /// </summary>
    private static Match EntryText(string file, string key) =>
        new Regex($@"/{key} (<<.*?>>>>|<[0-9A-F]*>|/\w+|-?\d+|true|false)").Match(file, file.IndexOf("/Encrypt <<", StringComparison.Ordinal));

    private static readonly string[] HostileValues =
        ["", "null", "7", "-1", "2147483648", "1.5", "/Name", "true", "<>", "<00>", "(text)", "[1 2]", "<<>>", "<</A <</B 1>>>>", "4 0 R", "99 0 R", "<" + new string('A', 8192) + ">"];

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void AnEncryptionDictionaryWithAnEntryMissingOrOfTheWrongKindOrLengthIsRefusedOrReadAndNeverSlow(string name)
    {
        var kind = KindNamed(name);
        string file = Encoding.Latin1.GetString(Protected(kind, new Options(Defaults: kind.R >= 4 ? "/EncryptMetadata true" : "")));
        int tried = 0, opened = 0, saved = 0;
        double started = ThreadCpu.Seconds();
        foreach (string key in new[] { "Filter", "V", "R", "Length", "O", "U", "OE", "UE", "Perms", "P", "CF", "CFM", "AuthEvent", "StmF", "StrF", "EncryptMetadata" })
        {
            var entry = EntryText(file, key);
            if (!entry.Success) continue;
            var values = new List<string>(HostileValues);
            // A string of every length around the ones the code asks for.
            if (entry.Value.Contains('<') && !entry.Value.Contains("<<")) values.AddRange(new[] { 15, 16, 31, 32, 33, 40, 47, 48, 49, 127 }.Select(length => "<" + new string('5', length * 2) + ">"));
            foreach (string value in values)
            {
                byte[] pdf = Encoding.Latin1.GetBytes(file[..entry.Index] + (value.Length == 0 ? "" : $"/{key} {value}") + file[(entry.Index + entry.Length)..]);
                string what = $"{name}, /{key} {(value.Length > 40 ? value[..40] + "..." : value)}";
                tried++;
                PdfDocument? Opened(string password)
                {
                    try { return PdfDocument.Open(pdf, password); }
                    catch (Exception e) when (e is PdfPasswordException or PdfFormatException or PdfNotSupportedException) { return null; }
                }
                PdfDocument? owner = Opened(Owner), user = Opened(User);
                if (owner != null || user != null) opened++;
                if (owner is null) continue;
                True(owner.Security.HasOwnerAccess, what + ": the owner password gives owner access");
                bool ownerReads = Reads(owner), userReads = user != null && Reads(user);
                byte[] copy;
                try { copy = owner.ToArray(); }
                catch (PdfNotSupportedException) { continue; }
                saved++;
                // What was written back opens for whom the original opened, and reads right where the original did.
                var again = PdfDocument.Open(copy, Owner);
                True(again.Security.HasOwnerAccess, what + ": the copy gives the owner access");
                if (ownerReads) True(Reads(again), what + ": the copy reads right with the owner password");
                // A copy is packed, so with a key that is wrong (a damaged /UE, which the owner password cannot show) it does not open at all.
                bool copyReads;
                try { copyReads = user != null && Reads(PdfDocument.Open(copy, User)); }
                catch (PdfFormatException) when (!userReads) { copyReads = false; }
                Equal(userReads, copyReads, what + ": the copy reads with the user password as the original did");
            }
        }
        True(tried > 100 && opened > 10 && saved > 10, $"{name}: {tried} files, {opened} opened, {saved} saved");
        double cpu = ThreadCpu.Seconds() - started;
        True(cpu < 60, $"{name}: {tried} files took {cpu * 1000:0} ms of processor time");
    }

    /// <summary>Whether everything of the sample is read as it was written. An exception that is not documented is not caught.</summary>
    private static bool Reads(PdfDocument doc)
    {
        try { return doc.Info.Title == Title && ContentOf(doc.Pages[0]).Contains($"({Text})") && doc.Catalog.Get("Metadata") is PdfStream metadata && metadata.Decode().AsSpan().SequenceEqual(Xmp); }
        catch (Exception e) when (e is PdfFormatException or PdfNotSupportedException) { return false; }
    }
}

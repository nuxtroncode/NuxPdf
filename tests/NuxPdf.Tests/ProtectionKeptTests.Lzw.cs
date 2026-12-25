using System.Text;
using NuxPdf;
using NuxPdf.IO;
using Xunit;
using static ProtectionKeptImportTests;
using static TestSupport;

/// <summary>
/// NUXPDF-29. Metadata packed with LZW in a file that leaves its metadata readable (/EncryptMetadata false): a
/// metadata stream of a page may be in the clear or encrypted, and the start of its data tells which.
/// </summary>
public static partial class ProtectionKeptTests
{
    private const string LzwEntries = " /Filter /LZWDecode";

    private static int StoredAt(byte[] file, int number)
    {
        string text = Encoding.Latin1.GetString(file);
        return text.IndexOf("stream\n", text.IndexOf($"\n{number} 0 obj", StringComparison.Ordinal), StringComparison.Ordinal) + 7;
    }

    [Fact]
    public static void EncryptedMetadataInLzwWhoseStoredBytesBeginWithTheEndCodeIsNotTakenForAnEmptyPacketInTheClear()
    {
        // Read as LZW, bytes that begin with the code that ends the data unpack to nothing without a fault. One
        // encrypted stream in 512 begins so. It was taken for an empty packet in the clear, and kept as it stood:
        // the metadata was lost without a word. The permissions go into the key, so they are changed until the
        // file is one of them.
        var kind = KindNamed("RC4 128, version 4");
        byte[] plain = Encoding.Latin1.GetBytes(PagePacket);
        string packed = Encoding.Latin1.GetString(LzwData.Pack(plain));
        for (int i = 0; i < 40000; i++)
        {
            byte[] original = Protected(kind, new Options(EncryptMetadata: false, PageMetadata: packed, PageMetadataEntries: LzwEntries, PageMetadataEncrypted: true, P: Stated ^ (i << 12)));
            int at = StoredAt(original, 8);
            // The end code is 257, in nine bits: 1000 0000 1.
            if (original[at] != 0x80 || original[at + 1] < 0x80) continue;
            foreach (string password in new[] { User, Owner })
            {
                var doc = PdfDocument.Open(original, new PdfOpenOptions { Password = password, Strict = true });
                Assert.Equal(plain, OtherMetadataOf(doc, false));
                Assert.Empty(doc.Warnings);
            }
            byte[] saved = PdfDocument.Open(original, Owner).ToArray();
            Assert.Equal(plain, OtherMetadataOf(PdfDocument.Open(TestOutput.Record(saved, Owner), User), false));
            return;
        }
        Assert.Fail("No file of 40,000 has encrypted metadata that begins with the end code of LZW.");
    }

    [Theory]
    [InlineData("RC4 128, version 4", true, true)]
    [InlineData("RC4 128, version 4", true, false)]
    [InlineData("RC4 128, version 4", false, true)]
    [InlineData("RC4 128, version 4", false, false)]
    [InlineData("AES-128", true, true)]
    [InlineData("AES-128", true, false)]
    [InlineData("AES-128", false, true)]
    [InlineData("AES-128", false, false)]
    [InlineData("AES-256, revision 6", true, false)]
    [InlineData("AES-256, revision 6", false, false)]
    public static void MetadataInLzwIsReadEncryptedOrInTheClearWithItsEndCodeAndWithoutIt(string name, bool encrypted, bool end)
    {
        // Without its end code the data does not read as metadata, since it may be cut short. That all of it
        // unpacks one way, and not the other, still tells whether it was encrypted. Before, such a stream was
        // kept as the file has it, and one that was encrypted stayed so.
        byte[] plain = Encoding.Latin1.GetBytes(PagePacket);
        string packed = Encoding.Latin1.GetString(LzwData.Pack(plain, end: end));
        byte[] original = Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: packed, PageMetadataEntries: LzwEntries, PageMetadataEncrypted: encrypted));
        Equal(!encrypted, original.AsSpan().IndexOf(Encoding.Latin1.GetBytes(packed)) >= 0, "the test file has the packed metadata of the page in the clear:");
        foreach (string password in new[] { User, Owner })
        {
            var doc = PdfDocument.Open(original, password);
            Assert.Equal(plain, OtherMetadataOf(doc, false));
            // Nothing is said about how the stream was told. Unpacking data without its end code is reported, as for any stream.
            Equal(end ? "" : "StreamNotDecoded", string.Join(", ", doc.Warnings.Select(w => w.Kind)), "warnings:");
        }
        byte[] saved = PdfDocument.Open(original, Owner).ToArray();
        Assert.Equal(plain, OtherMetadataOf(PdfDocument.Open(TestOutput.Record(saved, Owner), User), false));
    }

    [Theory]
    [InlineData("RC4 128, version 4", true)]
    [InlineData("RC4 128, version 4", false)]
    [InlineData("AES-128", true)]
    [InlineData("AES-128", false)]
    public static void AnEmptyPacketInLzwIsReadAsItIsEncryptedOrInTheClearUnderManyKeys(string name, bool encrypted)
    {
        // No data packs to two codes, three bytes. Left in the clear they did not read as metadata, and what
        // decrypting made of them, three bytes of chance, unpacked without a fault in one file of four: the
        // empty packet was decrypted into noise without a word. The permissions go into the key, so each file
        // has another.
        string packed = Encoding.Latin1.GetString(LzwData.Pack(default));
        Equal("804040", Convert.ToHexString(Encoding.Latin1.GetBytes(packed)), "what no data packs to:");
        for (int i = 0; i < 120; i++)
        {
            byte[] original = Protected(KindNamed(name), new Options(EncryptMetadata: false, PageMetadata: packed, PageMetadataEntries: LzwEntries, PageMetadataEncrypted: encrypted, P: Stated ^ (i << 12)));
            var doc = PdfDocument.Open(original, new PdfOpenOptions { Password = i % 2 == 0 ? User : Owner, Strict = true });
            Assert.Empty(OtherMetadataOf(doc, false));
            Assert.Empty(doc.Warnings);
        }
    }

    [Fact]
    public static void MetadataInLzwThatIsTooShortToTellIsKeptAsTheFileHasItWithAWarning()
    {
        // Without the code that ends them, a few bytes of LZW data tell nothing: half of all pairs of bytes
        // unpack without a fault. The code that empties the table, alone and in the clear, was decrypted into
        // noise in half the files. Where nothing tells, the stream is kept as the file has it and that is said.
        string packed = Encoding.Latin1.GetString(LzwData.Pack(default, end: false));
        Equal("8000", Convert.ToHexString(Encoding.Latin1.GetBytes(packed)), "what no data packs to without its end:");
        for (int i = 0; i < 120; i++)
        {
            byte[] original = Protected(KindNamed("RC4 128, version 4"), new Options(EncryptMetadata: false, PageMetadata: packed, PageMetadataEntries: LzwEntries, PageMetadataEncrypted: false, P: Stated ^ (i << 12)));
            var doc = PdfDocument.Open(original, i % 2 == 0 ? User : Owner);
            Assert.Empty(OtherMetadataOf(doc, false));
            True(doc.Warnings.Any(w => w.Kind == PdfWarningKind.StreamNotDecoded && w.Message.Contains("reads as metadata neither as it stands nor after decrypting") && w.Message.EndsWith("It is kept as the file has it.")),
                $"file {i}: it is said that nothing told: " + string.Join(" / ", doc.Warnings.Select(w => w.Message)));
        }
    }

    /// <summary>A protected file (passwords "user" and "owner") in which a digit of /O, which the owner password is checked against, is no digit.</summary>
    internal static byte[] WithADamagedOwnerEntry(string name = "AES-256, revision 6")
    {
        byte[] damaged = Protected(KindNamed(name), new Options(Indirect: true));
        damaged[Encoding.Latin1.GetString(damaged).IndexOf("/O <", StringComparison.Ordinal) + 20] = (byte)'o';
        return damaged;
    }

    /// <summary>A protected file whose trailer names an encryption dictionary that the file does not have.</summary>
    internal static byte[] WithoutItsEncryptionDictionary() =>
        Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Protected(KindNamed("AES-256, revision 6"), new Options(Indirect: true))).Replace("/Encrypt 8 0 R", "/Encrypt 9 0 R"));

    [Theory]
    [InlineData("RC4 128, version 4")]
    [InlineData("AES-128")]
    [InlineData("AES-256, revision 6")]
    public static void AWrongPasswordIsNotBlamedAloneWhereTheEncryptionDictionaryWasRepaired(string name)
    {
        const string Asked = "This PDF is password protected. Pass the password to PdfDocument.Open.", Wrong = "The password is not correct for this PDF. Give its user password or its owner password; capitals and small letters count.",
            Repaired = Wrong + " The file's encryption dictionary, which passwords are checked against, was damaged and had to be repaired, so the password may be right all the same.";
        // A digit of /O, which the owner password is checked against, is no digit. The string is read without
        // it, and the right owner password no longer fits. That may be the file's damage, and the message says so.
        // The dictionary is an object of its own, as most writers have it: what was repaired in it is known by its number.
        byte[] sound = Protected(KindNamed(name), new Options(Indirect: true));
        byte[] damaged = WithADamagedOwnerEntry(name);
        Equal(Repaired, Refused(damaged, Owner));
        // It is still an error about the password, and a program that opens the file without one is asked for it:
        // with AES-256 the user password is checked against /U alone, which is whole, and opens the file. Before
        // that, /O is part of what the key is made from, so the user password does not fit either.
        Equal(Asked, Refused(damaged, ""));
        Equal(Repaired, Refused(damaged, "not it"));
        if (name.StartsWith("AES-256")) Equal(1, PdfDocument.Open(damaged, User).Pages.Count);
        else Equal(Repaired, Refused(damaged, User));
        // Of a sound file it is said that the password is wrong, and no more.
        Equal(Wrong, Refused(sound, "not it"));
        Equal(1, PdfDocument.Open(sound, Owner).Pages.Count);
        // The same for one whose trailer asks for the dictionary with another generation: that is repaired, and it
        // is nothing the passwords are checked against.
        string text = Encoding.Latin1.GetString(sound);
        byte[] asked = Encoding.Latin1.GetBytes(text.Replace("/Encrypt 8 0 R", "/Encrypt 8 1 R"));
        False(asked.AsSpan().SequenceEqual(sound), "the trailer asks for the dictionary with another generation");
        Equal(Wrong, Refused(asked, "not it"));
        True(PdfDocument.Open(asked, Owner).Warnings.Any(w => w.Kind == PdfWarningKind.ObjectRepaired && w.ObjectNumber == 8), "the generation is warned of");
        // And for one in which another object was repaired: here the identifier, an object of its own.
        var id = System.Text.RegularExpressions.Regex.Match(text, @"/ID (\[.*?\])", System.Text.RegularExpressions.RegexOptions.Singleline);
        True(id.Success, "the trailer has an identifier");
        int table = text.LastIndexOf("\nxref", StringComparison.Ordinal) + 1;
        byte[] other = Encoding.Latin1.GetBytes(text[..table] + "99 0 obj\n" + id.Groups[1].Value.Replace("]", " <4G41>]") + "\nendobj\n" + text[table..].Replace(id.Value, "/ID 99 0 R"));
        True(PdfDocument.Open(other, Owner).Warnings.Any(w => w.Kind == PdfWarningKind.ObjectRepaired && w.ObjectNumber == 99), "the identifier was repaired");
        Equal(Wrong, Refused(other, "not it"));

        static string Refused(byte[] file, string password) => Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(file, password)).Message;
    }
}

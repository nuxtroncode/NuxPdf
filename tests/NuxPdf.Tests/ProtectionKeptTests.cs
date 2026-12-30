using System.Security.Cryptography;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static ProtectionKeptTests;
using static TestSupport;

/// <summary>
/// NUXPDF-64. A protected file that is opened with its owner password and saved keeps its protection: the same two
/// passwords, the same permissions, the same kind of encryption. Until this was done it was saved with no protection
/// at all. The protected files are written here by hand, from ISO 32000-1, 7.6, and ISO 32000-2, 7.6.4, so that
/// what NuxPdf writes back is not checked against NuxPdf's own writer alone.
/// </summary>
public static partial class ProtectionKeptTests
{
    internal const string User = "user", Owner = "owner", Title = "A title nobody may read", Text = "Readable page text";
    private static readonly byte[] Id = "0123456789abcdef"u8.ToArray();
    private static readonly byte[] Content = Encoding.Latin1.GetBytes($"BT /F1 12 Tf 20 100 Td ({Text}) Tj ET");
    // A packet without RDF is written back as it is, so it can be looked for in the bytes of the saved file.
    private static readonly byte[] Xmp = "<?xpacket begin='' id='W5M0MpCehiHzreSzNTczkc9d'?><x:xmpmeta xmlns:x='adobe:ns:meta/'><!-- Words of the metadata --></x:xmpmeta><?xpacket end='w'?>"u8.ToArray();
    internal const PdfPermissions Allowed = PdfPermissions.Print | PdfPermissions.CopyContent;
    // Revision 2 has four permissions, and what goes with printing and copying there is reported with them.
    private static PdfPermissions AllowedIn(Kind kind) => kind.R == 2 ? Allowed | PdfPermissions.PrintHighQuality | PdfPermissions.ExtractForAccessibility : Allowed;

    // ---- protected files, written from the standard -------------------------------------------------------------

    /// <summary>A kind of protection: its version, revision, length of key in bytes and crypt filter method.</summary>
    public sealed record Kind(string Name, int V, int R, int KeyBytes, string? Cfm, PdfEncryptionAlgorithm Algorithm)
    {
        public override string ToString() => Name;
    }

    private static readonly Kind[] Kinds =
    [
        new("RC4 40", 1, 2, 5, null, PdfEncryptionAlgorithm.Rc4),
        new("RC4 128", 2, 3, 16, null, PdfEncryptionAlgorithm.Rc4),
        new("RC4 128, version 4", 4, 4, 16, "V2", PdfEncryptionAlgorithm.Rc4),
        new("AES-128", 4, 4, 16, "AESV2", PdfEncryptionAlgorithm.Aes128),
        new("AES-256, revision 5", 5, 5, 32, "AESV3", PdfEncryptionAlgorithm.Aes256),
        new("AES-256, revision 6", 5, 6, 32, "AESV3", PdfEncryptionAlgorithm.Aes256),
    ];

    public static TheoryData<string> KindNames => [.. Kinds.Select(kind => kind.Name)];

    internal static Kind KindNamed(string name) => Kinds.Single(kind => kind.Name == name);

    /// <summary>What a test may change in a file: its passwords, whether it encrypts its metadata and its streams, and more.</summary>
    /// <param name="Indirect">The encryption dictionary is object 8, where it is written in the trailer otherwise.</param>
    /// <param name="StringsBy">For revision 4: the method of a crypt filter of their own for the strings (/StrF), which
    /// differs from the one of the streams.</param>
    /// <param name="PageMetadata">Metadata of the page, as object 8, each character a byte: encrypted, or in the clear
    /// where the file leaves its metadata in the clear.</param>
    /// <param name="MoreMetadata">So many more streams like that one, objects 9 and up, which the page lists under /More.</param>
    /// <param name="PageMetadataEncrypted">That stream is encrypted also where the file leaves its metadata in the
    /// clear: a writer that takes /EncryptMetadata false for the metadata of the document alone.</param>
    /// <param name="PageMetadataEntries">More entries of that stream, such as the filter it is packed with.</param>
    /// <param name="MetadataOfTheFont">That stream is the metadata of the font, not of the page.</param>
    /// <param name="P">The permissions (/P), where they are not print and copy only.</param>
    /// <param name="Signed">A signature is object 8, named by the catalog: its /Contents is not encrypted, as the
    /// format has it, and its /Reason is.</param>
    /// <param name="SignatureType">What the signature says it is (/Type).</param>
    /// <param name="More">More of the file, for a test that needs a form in it: given what encrypts a string and the
    /// data of a stream of the object with a number, it gives more entries of the catalog and of the page, and the
    /// objects 8 and up.</param>
    /// <param name="WholeXmp">The metadata is a packet that NuxPdf brings up to date when it saves, with a description in it.</param>
    internal sealed record Options(string User = User, string Owner = Owner, bool EncryptMetadata = true, bool EncryptStreams = true,
        string Defaults = "", string ContentEntries = "", string CatalogEntries = "", bool Indirect = false,
        string? StringsBy = null, string? PageMetadata = null, string PageMetadataEntries = "", bool MetadataOfTheFont = false, bool PageMetadataEncrypted = false, int MoreMetadata = 0, int? P = null, bool Signed = false,
        string SignatureType = "Sig", Func<Func<int, string, string>, Func<int, byte[], byte[]>, (string Catalog, string Page, string[] Objects)>? More = null, bool WholeXmp = false);

    /// <summary>A protected file of one kind with more in it, for the tests of filling in a form: see <see cref="Protected"/>.</summary>
    internal static byte[] ProtectedWith(string kind, int permissions, string user, bool encryptMetadata, bool certified, Func<Func<int, string, string>, Func<int, byte[], byte[]>, (string Catalog, string Page, string[] Objects)> more, bool wholeXmp = false) =>
        Protected(KindNamed(kind), new Options(User: user, P: permissions, EncryptMetadata: encryptMetadata, Signed: certified, More: more, WholeXmp: wholeXmp));

    /// <summary>A stream as many writers have it: /Length is the first entry of its dictionary, not the last.</summary>
    private static string LengthFirst(string stream)
    {
        int at = stream.IndexOf(" /Length ", StringComparison.Ordinal), end = stream.IndexOf(">>", StringComparison.Ordinal);
        return "<<" + stream[(at + 1)..end] + " " + stream[2..at] + stream[end..];
    }

    private static readonly byte[] WholeXmp = Encoding.ASCII.GetBytes("<?xpacket begin='' id='W5M0MpCehiHzreSzNTczkc9d'?><x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'>"
        + "<rdf:Description rdf:about='' xmlns:dc='http://purl.org/dc/elements/1.1/'><dc:format>application/pdf</dc:format></rdf:Description><!-- Words of the metadata --></rdf:RDF></x:xmpmeta><?xpacket end='w'?>");

    /// <summary>What a signature holds in the test files: bytes that are not text, written in hexadecimal and never encrypted.</summary>
    private static readonly byte[] SignatureValue = [0x30, 0x82, 0x01, 0x0A, .. Enumerable.Range(0, 60).Select(i => (byte)(i * 7 + 3)), 0, 0, 0, 0];
    private const string Reason = "A reason nobody may read";

    private static byte[] Aes(byte[] key, byte[] data, int num)
    {
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = key;
        byte[] start = MD5.HashData(BitConverter.GetBytes(num));   // the same file on every run
        return [.. start, .. aes.EncryptCbc(data, start, PaddingMode.PKCS7)];
    }

    /// <summary>
    /// A file of one page protected in this way: 1 the catalog, 2 and 3 the page, 4 its font, 5 its content, 6 the
    /// metadata, 7 the document information.
    /// </summary>
    internal static byte[] Protected(Kind kind, Options? options = null)
    {
        var o = options ?? new Options();
        int p = o.P ?? unchecked((int)0xFFFFF0C0) | (int)Allowed;
        string entries;
        Func<int, byte[], byte[]> encrypt, encryptString;
        if (kind.R <= 4)
        {
            int n = kind.KeyBytes;
            // Algorithm 3: /O, the padded user password encrypted with a key made from the owner password.
            byte[] ownerKey = MD5.HashData(RawPdf.Padded(o.Owner));
            if (kind.R >= 3) for (int i = 0; i < 50; i++) ownerKey = MD5.HashData(ownerKey.AsSpan(0, n));
            byte[] own = RawPdf.Padded(o.User);
            for (int i = 0; i < (kind.R == 2 ? 1 : 20); i++) own = RawPdf.Rc4(RawPdf.Xor(ownerKey[..n], i), own);
            // Algorithm 2: the key of the file.
            byte[] key = MD5.HashData([.. RawPdf.Padded(o.User), .. own, .. BitConverter.GetBytes(p), .. Id, .. kind.R >= 4 && !o.EncryptMetadata ? new byte[] { 255, 255, 255, 255 } : []]);
            if (kind.R >= 3) for (int i = 0; i < 50; i++) key = MD5.HashData(key.AsSpan(0, n));
            key = key[..n];
            // Algorithms 4 and 5: /U.
            byte[] u;
            if (kind.R == 2) u = RawPdf.Rc4(key, RawPdf.PasswordPadding);
            else
            {
                u = MD5.HashData([.. RawPdf.PasswordPadding, .. Id]);
                for (int i = 0; i < 20; i++) u = RawPdf.Rc4(RawPdf.Xor(key, i), u);
                u = [.. u, .. new byte[16]];
            }
            entries = $"/Filter /Standard /V {kind.V} /R {kind.R}{(kind.V >= 2 ? $" /Length {n * 8}" : "")} /O {RawPdf.Hex(own)} /U {RawPdf.Hex(u)} /P {p}";
            // Algorithm 1: a key of each object's own.
            byte[] By(bool aes, int num, byte[] data)
            {
                byte[] objectKey = MD5.HashData([.. key, (byte)num, (byte)(num >> 8), (byte)(num >> 16), 0, 0, .. aes ? "sAlT"u8.ToArray() : []])[..Math.Min(n + 5, 16)];
                return aes ? Aes(objectKey, data, num) : RawPdf.Rc4(objectKey, data);
            }
            encrypt = (num, data) => By(kind.Cfm == "AESV2", num, data);
            encryptString = o.StringsBy is null ? encrypt : (num, data) => By(o.StringsBy == "AESV2", num, data);
        }
        else
        {
            byte[] key = [.. Enumerable.Range(3, 32).Select(i => (byte)(i * 11))], salts = "saltSALTmoreSALT"u8.ToArray();
            byte[] Hash(string password, byte[] salt, byte[] userEntry) => kind.R == 5
                ? SHA256.HashData([.. Encoding.UTF8.GetBytes(password), .. salt, .. userEntry])
                : EncryptionTests.StandardHash(password, salt, userEntry, out _);
            byte[] Wrap(byte[] with)
            {
                using var aes = System.Security.Cryptography.Aes.Create();
                aes.Key = with;
                return aes.EncryptCbc(key, new byte[16], PaddingMode.None);
            }
            // Algorithms 8, 9 and 10 (8, 9 and 10 of the extension for revision 5, which hashes once).
            byte[] u = [.. Hash(o.User, salts[..8], []), .. salts], ue = Wrap(Hash(o.User, salts[8..], []));
            byte[] own = [.. Hash(o.Owner, salts[..8], u), .. salts], oe = Wrap(Hash(o.Owner, salts[8..], u));
            using var whole = System.Security.Cryptography.Aes.Create();
            whole.Key = key;
            byte[] perms = whole.EncryptEcb([.. BitConverter.GetBytes(p), 255, 255, 255, 255, (byte)(o.EncryptMetadata ? 'T' : 'F'), (byte)'a', (byte)'d', (byte)'b', 1, 2, 3, 4], PaddingMode.None);
            entries = $"/Filter /Standard /V 5 /R {kind.R} /Length 256 /O {RawPdf.Hex(own)} /U {RawPdf.Hex(u)} /OE {RawPdf.Hex(oe)} /UE {RawPdf.Hex(ue)} /Perms {RawPdf.Hex(perms)} /P {p}";
            encrypt = encryptString = (num, data) => Aes(key, data, num);
        }
        if (kind.Cfm != null)
            entries += o.StringsBy is null
                ? $" /CF <</StdCF <</CFM /{kind.Cfm} /AuthEvent /DocOpen /Length {kind.KeyBytes}>>>> /StmF /{(o.EncryptStreams ? "StdCF" : "Identity")} /StrF /StdCF"
                : $" /CF <</StdCF <</CFM /{kind.Cfm} /AuthEvent /DocOpen /Length {kind.KeyBytes}>> /StrCF <</CFM /{o.StringsBy} /AuthEvent /DocOpen /Length {kind.KeyBytes}>>>> /StmF /StdCF /StrF /StrCF";
        if (!o.EncryptMetadata) entries += " /EncryptMetadata false";

        byte[] Stream(int num, byte[] data) => o.EncryptStreams ? encrypt(num, data) : data;
        string String(int num, string text) => RawPdf.Hex(encryptString(num, Encoding.Latin1.GetBytes(text)));
        string encryption = $"<<{entries} {o.Defaults}>>";
        var more = o.More?.Invoke(String, Stream) ?? ("", "", []);
        string[] objects =
        [
            $"<</Type /Catalog /Pages 2 0 R /Metadata 6 0 R{(o.Signed ? $" /Perms <</DocMDP {8 + more.Objects.Length} 0 R>>" : "")}{o.CatalogEntries}{more.Catalog}>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Contents 5 0 R /Resources <</Font <</F1 4 0 R>>>>{(o.PageMetadata is null || o.MetadataOfTheFont ? "" : " /Metadata 8 0 R")}{(o.MoreMetadata > 0 ? $" /More [{string.Join(" ", Enumerable.Range(9, o.MoreMetadata).Select(number => $"{number} 0 R"))}]" : "")}{more.Page}>>",
            $"<</Type /Font /Subtype /Type1 /BaseFont /Helvetica{(o.PageMetadata != null && o.MetadataOfTheFont ? " /Metadata 8 0 R" : "")}>>",
            RawPdf.Stream(o.ContentEntries, Stream(5, Content)),
            o.WholeXmp ? LengthFirst(RawPdf.Stream("/Type /Metadata /Subtype /XML", o.EncryptMetadata ? Stream(6, WholeXmp) : WholeXmp))
                : RawPdf.Stream("/Type /Metadata /Subtype /XML", o.EncryptMetadata ? Stream(6, Xmp) : Xmp),
            $"<</Title {String(7, Title)} /Author {String(7, "An author")}>>",
            .. more.Objects,
        ];
        if (o.PageMetadata is { } words)
        {
            byte[] packet = Encoding.Latin1.GetBytes(words);
            objects = [.. objects, .. Enumerable.Range(8, 1 + o.MoreMetadata).Select(number => RawPdf.Stream("/Type /Metadata /Subtype /XML" + o.PageMetadataEntries, o.EncryptMetadata || o.PageMetadataEncrypted ? Stream(number, packet) : packet))];
        }
        if (o.Signed)
            objects = [.. objects, $"<</Type /{o.SignatureType} /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached /ByteRange [0 10 20 30] /Contents {RawPdf.Hex(SignatureValue)} /Reason {String(8 + more.Objects.Length, Reason)}>>"];
        return RawPdf.Build($"/Root 1 0 R /Info 7 0 R /ID [{RawPdf.Hex(Id)} {RawPdf.Hex(Id)}] /Encrypt {(o.Indirect ? "8 0 R" : encryption)}",
            o.Indirect ? [.. objects, encryption] : objects);
    }

    /// <summary>A protected file of one kind for the tests of damaged files: see <see cref="Protected"/>.</summary>
    /// <param name="indirect">The encryption dictionary is object 8, where it is written in the trailer otherwise.</param>
    internal static byte[] ProtectedFile(string kind, bool encryptMetadata = true, bool encryptStreams = true, bool indirect = false) =>
        Protected(KindNamed(kind), new Options(EncryptMetadata: encryptMetadata, EncryptStreams: encryptStreams, Indirect: indirect));

    /// <summary>The revision of a kind of protection.</summary>
    internal static int RevisionOf(string kind) => KindNamed(kind).R;

    /// <summary>The file with one piece of the text of its encryption dictionary replaced.</summary>
    private static byte[] Replaced(byte[] pdf, string from, string to)
    {
        string text = Encoding.Latin1.GetString(pdf);
        Assert.Contains(from, text);
        return Encoding.Latin1.GetBytes(text.Replace(from, to));
    }

    // ---- what a saved file is -----------------------------------------------------------------------------------

    /// <summary>The encryption dictionary and the first identifier of a file, as the reader finds them.</summary>
    internal static (PdfDictionary Encryption, byte[] Id, byte[] Key) Protection(byte[] pdf, string password = Owner)
    {
        var reader = new NuxPdf.IO.PdfReader(pdf, password);
        var encryption = Assert.IsType<PdfDictionary>(reader.Trailer.Get("Encrypt"));
        return (encryption, Assert.IsType<PdfString>(reader.Trailer.GetArray("ID")![0]).Bytes, reader.Decryptor!.Key);
    }

    internal static byte[] Entry(PdfDictionary encryption, string name) => Assert.IsType<PdfString>(encryption.Get(name)).Bytes;

    /// <summary>Everything of the sample is read as it was written.</summary>
    internal static void AssertReadsRight(PdfDocument doc, string what)
    {
        True(ContentOf(doc.Pages[0]).Contains($"({Text})"), what + ": the content of the page");
        Equal(Title, doc.Info.Title, what + ": the title");
        Assert.Equal(Xmp, Assert.IsType<PdfStream>(doc.Catalog.Get("Metadata")).Decode());
    }

    /// <summary>
    /// The saved file opens with each password, with the same access, permissions, kind and length of key as the
    /// original, and reads the same; it does not open without a password, or with a wrong one.
    /// </summary>
    internal static void AssertKept(byte[] original, byte[] saved, string what, string user = User, string owner = Owner, bool record = true)
    {
        if (record) TestOutput.Record(saved, owner);   // for the check of saved files in CI
        var before = PdfDocument.Open(original, owner);
        foreach (string password in new[] { user, owner }.Distinct())
        {
            var again = PdfDocument.Open(saved, new PdfOpenOptions { Password = password, Strict = true });
            string how = $"{what}, opened with '{password}'";
            True(again.Security.WasEncrypted && again.Security.WillEncrypt, how + ": protected");
            Equal(password == owner, again.Security.HasOwnerAccess, how + ": owner access");
            Equal(before.Security.Permissions, again.Security.Permissions, how + ": permissions");
            Equal(before.Security.Algorithm, again.Security.Algorithm, how + ": algorithm");
            Equal(before.Security.KeyLength, again.Security.KeyLength, how + ": key length");
            AssertReadsRight(again, how);
            Assert.Empty(again.Warnings);
        }
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(saved, "nope"));
        if (user.Length > 0) Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(saved));
        else False(PdfDocument.Open(saved).Security.HasOwnerAccess, what + ": anyone can open it, without the owner's rights");
    }

    internal static void False(bool condition, string what) => True(!condition, what);

    /// <summary>Whether this text is anywhere in the file: in its bytes, or in the data of a stream once it is unpacked.</summary>
    internal static bool Holds(byte[] pdf, string text)
    {
        byte[] wanted = Encoding.Latin1.GetBytes(text);
        if (pdf.AsSpan().IndexOf(wanted) >= 0) return true;
        string file = Encoding.Latin1.GetString(pdf);
        for (int at = file.IndexOf("stream\n", StringComparison.Ordinal); at >= 0; at = file.IndexOf("stream\n", at + 1, StringComparison.Ordinal))
        {
            int end = file.IndexOf("\nendstream", at, StringComparison.Ordinal);
            if (end < 0) break;
            try { if (NuxPdf.IO.Filters.Inflate(pdf.AsSpan(at + 7, end - at - 7)).AsSpan().IndexOf(wanted) >= 0) return true; }
            catch (Exception e) when (e is InvalidDataException or PdfFormatException) { }
        }
        return false;
    }

    // ---- E 1, 3, 6: each kind is saved with its passwords, permissions, algorithm and length of key ----------------

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void AProtectedFileSavedUntouchedNeedsTheSamePasswordsAndHasTheSamePermissions(string name)
    {
        var kind = KindNamed(name);
        foreach (var options in new Options[] { new(), new(User: "") })
        {
            byte[] original = Protected(kind, options);
            var doc = PdfDocument.Open(original, Owner);
            Equal(kind.Algorithm, doc.Security.Algorithm, name + ": the algorithm of the file");
            Equal(kind.KeyBytes * 8, doc.Security.KeyLength, name + ": the length of its key");
            True(doc.Security.WillEncrypt, name + ": it will be encrypted");
            Equal(AllowedIn(kind), doc.Security.Permissions, name + ": its permissions");
            AssertKept(original, doc.ToArray(), $"{name}, user password '{options.User}'", options.User);
        }
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void WhatIsSavedIsEncryptedWithTheAlgorithmAndKeyLengthTheFileHad(string name)
    {
        var kind = KindNamed(name);
        byte[] saved = PdfDocument.Open(Protected(kind), Owner).ToArray();
        var (encryption, _, key) = Protection(saved);
        Equal((kind.V, kind.R), (encryption.GetInt("V"), encryption.GetInt("R")), name + ": version and revision");
        Equal(kind.KeyBytes, key.Length, name + ": the length of the key");
        if (kind.V >= 2) Equal(kind.KeyBytes * 8, encryption.GetInt("Length"), name + ": /Length, in bits");
        var filter = encryption.GetDict("CF")?.GetDict("StdCF");
        Equal(kind.Cfm, filter?.GetName("CFM"), name + ": the method of the crypt filter");
        if (filter != null) Equal(kind.KeyBytes, filter.GetInt("Length"), name + ": the length the crypt filter states, in bytes");
        Equal(kind.Cfm is null ? null : "StdCF", encryption.GetName("StmF"), name + ": the filter of the streams");
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void AFileSavedTwiceAndAFileSavedOpenedAndSavedAgainStillOpenWithBothPasswords(string name)
    {
        var kind = KindNamed(name);
        byte[] original = Protected(kind);
        var doc = PdfDocument.Open(original, Owner);
        byte[] first = doc.ToArray(), second = doc.ToArray();
        AssertKept(original, first, name + ", the first save");
        AssertKept(original, second, name + ", the second save of the same document");
        // Saved by NuxPdf, the file has its objects in object streams: their strings are encrypted with the stream.
        byte[] again = PdfDocument.Open(first, Owner).ToArray();
        AssertKept(original, again, name + ", saved, opened and saved again");
        var plain = PdfDocument.Open(second, Owner);
        plain.CompressObjects = false;
        AssertKept(original, PdfDocument.Open(plain.ToArray(), Owner).ToArray(), name + ", without object streams and then with them");
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public static async Task AProtectedFileSavedAsynchronouslyKeepsItsProtection(string name)
    {
        byte[] original = Protected(KindNamed(name));
        using var stream = new MemoryStream();
        await PdfDocument.Open(original, Owner).SaveAsync(stream, TestContext.Current.CancellationToken);
        AssertKept(original, stream.ToArray(), name + ", saved asynchronously");
    }

    // ---- E 4, 5: how the key is made for the copy -------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void ASavedRc4OrAes128FileHasANewIdentifierAndANewKeyAndBothPasswordsStillOpenIt(string name)
    {
        var kind = KindNamed(name);
        if (kind.R >= 5) return;   // AES-256: the next test
        byte[] original = Protected(kind);
        byte[] first = PdfDocument.Open(original, Owner).ToArray(), second = PdfDocument.Open(original, Owner).ToArray();
        var (was, wasId, wasKey) = Protection(original);
        var (one, oneId, oneKey) = Protection(first);
        var (_, twoId, twoKey) = Protection(second);
        // /O and /P go back as they were; the identifier is new, and the key and /U are made from it.
        Assert.Equal(Entry(was, "O"), Entry(one, "O"));
        Equal(was.GetInt("P"), one.GetInt("P"), name + ": /P");
        Assert.NotEqual(wasId, oneId);
        Assert.NotEqual(oneId, twoId);
        Assert.NotEqual(wasKey, oneKey);
        Assert.NotEqual(oneKey, twoKey);
        Assert.NotEqual(Entry(was, "U"), Entry(one, "U"));
        AssertKept(original, first, name);
    }

    [Theory]
    [InlineData("AES-256, revision 5")]
    [InlineData("AES-256, revision 6")]
    public static void ASavedAes256FileHasThePasswordEntriesOfTheOriginalByteForByte(string name)
    {
        byte[] original = Protected(KindNamed(name));
        byte[] saved = PdfDocument.Open(original, Owner).ToArray();
        var (was, _, wasKey) = Protection(original);
        var (now, _, key) = Protection(saved);
        foreach (string entry in new[] { "O", "U", "OE", "UE", "Perms" })
            Assert.Equal(Entry(was, entry), Entry(now, entry));
        Equal(was.GetInt("P"), now.GetInt("P"), name + ": /P");
        Assert.Equal(wasKey, key);
        // Also with the user password alone the key is the file's: both passwords unwrap the same one.
        Assert.Equal(key, Protection(saved, User).Key);
    }

    [Fact]
    public static void TheAssetsThatAreProtectedAreSavedWithTheirProtection()
    {
        foreach (string asset in new[] { "enc-rc4.pdf", "enc-aes128.pdf", "enc-aes256.pdf", "enc-aes256-edge-checks.pdf", "enc-aes256-edge-keys.pdf" })
        {
            byte[] original = File.ReadAllBytes(Asset(asset));
            var doc = PdfDocument.Open(original, Owner);
            byte[] saved = doc.ToArray();
            foreach (string password in new[] { User, Owner })
            {
                var again = PdfDocument.Open(saved, password);
                Equal((doc.Security.Algorithm, doc.Security.KeyLength, doc.Security.Permissions, password == Owner),
                    (again.Security.Algorithm, again.Security.KeyLength, again.Security.Permissions, again.Security.HasOwnerAccess), $"{asset}, '{password}'");
                Equal(ContentOf(doc.Pages[0]), ContentOf(again.Pages[0]), $"{asset}, '{password}': the content");
            }
            Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(saved));
        }
    }

    // ---- E 2, 15: changes and imported pages come under the protection ---------------------------------------------

    [Theory]
    [InlineData("enc-rc4.pdf")]
    [InlineData("enc-aes128.pdf")]
    [InlineData("enc-aes256.pdf")]
    public static void AProtectedFileKeepsItsProtectionAfterAFieldIsFilledAStampIsDrawnAPageIsImportedAndAPageIsRemoved(string asset)
    {
        var doc = PdfDocument.Open(Asset(asset), Owner);
        int pages = doc.Pages.Count;
        doc.Form["name"].SetValue("A filled value");
        using (var g = doc.Pages[0].CreateGraphics()) g.DrawString("A stamp drawn here", new PdfFont(PdfFontFace.Helvetica, 9), PdfColor.Red, 10, 10);
        var other = new PdfDocument();
        other.AddPage().Graphics.DrawString("An imported page", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        doc.ImportPages(PdfDocument.Open(other.ToArray()));
        doc.RemovePage(pages - 1);
        byte[] saved = doc.ToArray();

        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(saved));
        foreach (string text in new[] { "A filled value", "A stamp drawn here", "An imported page", "Name:" })
            False(Holds(saved, text), $"{asset}: '{text}' can be read in the saved file");
        var again = PdfDocument.Open(saved, User);
        Equal("A filled value", again.Form["name"].Value, asset + ": the field");
        True(ContentOf(again.Pages[0]).Contains("A stamp drawn here"), asset + ": the stamp");
        True(ContentOf(again.Pages[^1]).Contains("An imported page"), asset + ": the imported page");
        Equal(pages, again.Pages.Count, asset + ": the pages");
    }

    [Fact]
    public static void PagesOfAnOpenFileImportedIntoAProtectedFileComeUnderItsProtection()
    {
        var other = new PdfDocument();
        other.Info.Title = "The other title";
        other.AddPage().Graphics.DrawString("Imported text", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        foreach (var kind in Kinds)
        {
            var doc = PdfDocument.Open(Protected(kind), Owner);
            doc.ImportPages(PdfDocument.Open(other.ToArray()));
            byte[] saved = doc.ToArray();
            False(Holds(saved, "Imported text"), kind.Name + ": the imported page can be read in the saved file");
            True(ContentOf(PdfDocument.Open(saved, User).Pages[1]).Contains("Imported text"), kind.Name + ": the imported page is there");
        }
    }

    // ---- E 7, 8, 9: who can open it, and what is in the clear ------------------------------------------------------

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void AFileThatAnyoneCanOpenStillOpensWithoutAPasswordAndKeepsItsOwnerPasswordAndPermissions(string name)
    {
        byte[] original = Protected(KindNamed(name), new Options(User: ""));
        var anyone = PdfDocument.Open(original);
        False(anyone.Security.HasOwnerAccess, name + ": no password gives no owner access");
        Assert.Throws<PdfPasswordException>(() => anyone.ToArray());
        byte[] saved = PdfDocument.Open(original, Owner).ToArray();
        var again = PdfDocument.Open(saved);
        True(again.Security.WasEncrypted && !again.Security.HasOwnerAccess, name + ": still opens without a password, without the owner's rights");
        Equal(AllowedIn(KindNamed(name)), again.Security.Permissions, name + ": the permissions");
        AssertReadsRight(again, name);
        True(PdfDocument.Open(saved, Owner).Security.HasOwnerAccess, name + ": the owner password still gives the owner's rights");
    }

    [Theory]
    [InlineData("AES-128")]
    [InlineData("RC4 128, version 4")]
    [InlineData("AES-256, revision 5")]
    [InlineData("AES-256, revision 6")]
    public static void MetadataThatWasLeftReadableStaysReadableAndNoOtherStreamIsWrittenInTheClear(string name)
    {
        var kind = KindNamed(name);
        foreach (bool encryptMetadata in new[] { false, true })
        {
            byte[] original = Protected(kind, new Options(EncryptMetadata: encryptMetadata));
            Equal(!encryptMetadata, Holds(original, "Words of the metadata"), name + ": the test file has the metadata in the clear or not");
            foreach (bool compress in new[] { true, false })
            {
                var doc = PdfDocument.Open(original, Owner);
                doc.CompressObjects = compress;
                byte[] saved = doc.ToArray();
                string what = $"{name}, /EncryptMetadata {encryptMetadata.ToString().ToLowerInvariant()}, object streams {compress}";
                Equal(!encryptMetadata, Holds(saved, "Words of the metadata"), what + ": the metadata can be read in the saved file");
                False(Holds(saved, Text) || Holds(saved, Title), what + ": the content or the title can be read in the saved file");
                Equal(encryptMetadata, Protection(saved).Encryption.Get("EncryptMetadata") is not PdfBool { Value: false }, what + ": /EncryptMetadata");
                AssertKept(original, saved, what);
            }
        }
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void NothingOfTheDocumentCanBeReadInTheSavedBytesWithOrWithoutObjectStreams(string name)
    {
        var kind = KindNamed(name);
        foreach (bool compress in new[] { true, false })
        {
            var doc = PdfDocument.Open(Protected(kind), Owner);
            doc.CompressObjects = compress;
            doc.Info.Subject = "A subject set before the save";
            byte[] saved = doc.ToArray();
            foreach (string text in new[] { Text, Title, "An author", "A subject set before the save", "Words of the metadata" })
                False(Holds(saved, text), $"{name}, object streams {compress}: '{text}' can be read in the saved file");
            Equal(compress, Encoding.Latin1.GetString(saved).Contains("/ObjStm"), $"{name}: object streams as asked");
        }
    }

    [Theory]
    [InlineData("AES-128")]
    [InlineData("AES-256, revision 6")]
    public static void StringsThatAreEncryptedInAFileWhoseStreamsAreNotStayEncrypted(string name)
    {
        // /StmF Identity, /StrF a filter: an object stream would carry the strings in the clear, so none is written.
        var kind = KindNamed(name);
        byte[] original = Protected(kind, new Options(EncryptStreams: false));
        True(Holds(original, Text) && !Holds(original, Title), name + ": the test file has its content in the clear and its title encrypted");
        byte[] saved = PdfDocument.Open(original, Owner).ToArray();
        True(Holds(saved, Text), name + ": the content stays as the file had it");
        False(Holds(saved, Title) || Holds(saved, "An author"), name + ": the strings are encrypted");
        False(Encoding.Latin1.GetString(saved).Contains("/ObjStm"), name + ": no object stream");
        AssertKept(original, saved, name);
    }

    /// <summary>The first 16 bytes of each string and stream encrypted in the objects of a file saved without object streams.</summary>
    private static List<string> EncryptedStarts(byte[] saved)
    {
        string text = Encoding.Latin1.GetString(saved);
        var starts = new List<string>();
        foreach (System.Text.RegularExpressions.Match obj in System.Text.RegularExpressions.Regex.Matches(text, @"\d+ 0 obj(.*?)endobj", System.Text.RegularExpressions.RegexOptions.Singleline))
        {
            string body = obj.Groups[1].Value;
            if (body.Contains("/Type /XRef")) continue;
            int at = body.IndexOf("stream\n", StringComparison.Ordinal);
            if (at >= 0) starts.Add(Convert.ToHexString(Encoding.Latin1.GetBytes(body.Substring(at + 7, 16))));
            foreach (System.Text.RegularExpressions.Match s in System.Text.RegularExpressions.Regex.Matches(at >= 0 ? body[..at] : body, "<([0-9A-F]{64,})>"))
                starts.Add(s.Groups[1].Value[..32]);
        }
        return starts;
    }

    [Theory]
    [InlineData("AES-128")]
    [InlineData("AES-256, revision 6")]
    public static void EachStringAndStreamThatIsSavedWithAesHasAStartOfItsOwn(string name)
    {
        // AES takes 16 random bytes for each string and each stream, which come first in what is written.
        var doc = PdfDocument.Open(Protected(KindNamed(name)), Owner);
        doc.CompressObjects = false;
        doc.Info.Subject = "A subject";
        byte[] first = doc.ToArray(), second = doc.ToArray();
        var starts = EncryptedStarts(first);
        True(starts.Count >= 5, $"{name}: {starts.Count} strings and streams found");
        Equal(starts.Count, starts.Distinct().Count(), name + ": strings and streams that start with the same 16 bytes");
        Assert.Empty(starts.Intersect(EncryptedStarts(second)));
        AssertKept(Protected(KindNamed(name)), first, name);
    }

    [Theory]
    [InlineData("AES-128", "V2")]
    [InlineData("RC4 128, version 4", "AESV2")]
    public static void AFileWhoseStringsGoByAnotherMethodThanItsStreamsKeepsBoth(string name, string strings)
    {
        var kind = KindNamed(name);
        byte[] original = Protected(kind, new Options(StringsBy: strings));
        foreach (bool compress in new[] { false, true })
        {
            var doc = PdfDocument.Open(original, Owner);
            AssertReadsRight(doc, name + ", the test file");
            doc.CompressObjects = compress;
            byte[] saved = doc.ToArray();
            var encryption = Protection(saved).Encryption;
            Equal($"StdCF {kind.Cfm} StrCF {strings}", $"{encryption.GetName("StmF")} {encryption.GetDict("CF")!.GetDict("StdCF")!.GetName("CFM")} {encryption.GetName("StrF")} {encryption.GetDict("CF")!.GetDict("StrCF")!.GetName("CFM")}",
                $"{name}, object streams {compress}: the filters of streams and strings");
            False(Holds(saved, Text) || Holds(saved, Title), $"{name}, object streams {compress}: the content or the title can be read");
            AssertKept(original, saved, $"{name}, strings by {strings}, object streams {compress}");
        }
    }

    [Theory]
    [InlineData("AES-128")]
    [InlineData("AES-256, revision 6")]
    public static void MetadataIsLeftInTheClearOnlyWhereTheFileLeftIt(string name)
    {
        foreach (bool encryptMetadata in new[] { false, true })
        {
            byte[] original = Protected(KindNamed(name), new Options(EncryptMetadata: encryptMetadata, PageMetadata: PagePacket));
            byte[] saved = PdfDocument.Open(original, Owner).ToArray();
            string what = $"{name}, /EncryptMetadata {encryptMetadata}";
            Equal(!encryptMetadata, Holds(saved, "Words of the metadata"), what + ": the metadata of the document can be read");
            Equal(!encryptMetadata, Holds(saved, "Words about the page"), what + ": the metadata of the page can be read");
        }
    }

    [Theory]
    [InlineData("/V 4 /R 4 /Length 128", "/V 4 /R 4 /Length 40")]
    [InlineData("/V 4 /R 4 /Length 128", "/V 4 /R 4")]
    public static void TheLengthOfTheKeyIsWrittenAsItIsAndNotAsTheFileStatedIt(string from, string to)
    {
        // The key of this AES-128 file is 128 bits long, whatever the top level says.
        byte[] original = Replaced(Protected(KindNamed("AES-128")), from, to);
        var doc = PdfDocument.Open(original, Owner);
        Equal(128, doc.Security.KeyLength, to + ": the length of the key");
        byte[] saved = doc.ToArray();
        Equal(128, Protection(saved).Encryption.GetInt("Length"), to + ": /Length in what is saved");
        AssertKept(original, saved, to);
    }

    // ---- E 10, 11, 12: the developer decides --------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void RemoveEncryptionThenSaveGivesAFileWithoutProtection(string name)
    {
        var doc = PdfDocument.Open(Protected(KindNamed(name)), Owner);
        doc.Security.RemoveEncryption();
        False(doc.Security.WillEncrypt, name + ": not to be encrypted");
        Equal(KindNamed(name).Algorithm, doc.Security.Algorithm, name + ": the algorithm still describes the file that was opened");
        byte[] saved = doc.ToArray();
        False(Encoding.Latin1.GetString(saved).Contains("/Encrypt"), name + ": no encryption dictionary");
        var plain = PdfDocument.Open(saved, new PdfOpenOptions { Strict = true });
        False(plain.Security.WasEncrypted, name + ": not protected");
        Equal(PdfEncryptionAlgorithm.None, plain.Security.Algorithm, name + ": no algorithm");
        Equal(0, plain.Security.KeyLength, name + ": no key");
        AssertReadsRight(plain, name);
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void EncryptReplacesTheProtectionOfAFileWithAes256AndTheNewPasswords(string name)
    {
        var doc = PdfDocument.Open(Protected(KindNamed(name), new Options(CatalogEntries: " /Extensions <</Theirs <</BaseVersion /1.7 /ExtensionLevel 3>>>>")), Owner);
        // Kept, the catalog's extensions are left alone.
        True(Protection(doc.ToArray()).Encryption is not null && PdfDocument.Open(doc.ToArray(), Owner).Catalog.GetDict("Extensions")!.GetDict("Theirs") is not null, name + ": the extensions are kept");
        doc.Security.Encrypt("open-me", "change-me", PdfPermissions.Print);
        True(doc.Security.WillEncrypt, name + ": to be encrypted");
        byte[] saved = doc.ToArray();
        foreach (string old in new[] { User, Owner }) Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(saved, old));
        var user = PdfDocument.Open(saved, "open-me");
        Equal((PdfEncryptionAlgorithm.Aes256, 256, PdfPermissions.Print, false), (user.Security.Algorithm, user.Security.KeyLength, user.Security.Permissions, user.Security.HasOwnerAccess), name + ": the new protection");
        AssertReadsRight(user, name);
        True(PdfDocument.Open(saved, "change-me").Security.HasOwnerAccess, name + ": the new owner password");
        Equal(6, Protection(saved, "change-me").Encryption.GetInt("R"), name + ": revision 6");
        // AES-256 came as an extension to PDF 1.7, and the catalog says so, beside what it had.
        var extension = user.Catalog.GetDict("Extensions")?.GetDict("ADBE");
        Equal("1.7 8", $"{extension?.GetName("BaseVersion")} {extension?.GetInt("ExtensionLevel")}", name + ": the extension that AES-256 needs");
        Equal(3, user.Catalog.GetDict("Extensions")?.GetDict("Theirs")?.GetInt("ExtensionLevel"), name + ": the extension another developer declared");
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public static void AFileOpenedWithItsUserPasswordStillCannotBeSavedOrHaveItsPagesCopied(string name)
    {
        foreach (var (options, password) in new[] { (new Options(), User), (new Options(User: "", P: unchecked((int)0xFFFFF0C0)), "") })
        {
            // One that opens without a password is refused where its permissions allow nothing: see PermittedChangeTests.
            var doc = PdfDocument.Open(Protected(KindNamed(name), options), password);
            var calls = new List<Action>
            {
                () => doc.ToArray(), () => doc.Save(new MemoryStream()), () => new PdfDocument().ImportPages(doc), () => PdfDocument.Merge(doc),
                () => { doc.Security.Encrypt("open-me", "change-me"); doc.ToArray(); },
                () => { doc.Security.RemoveEncryption(); doc.ToArray(); },
            };
            foreach (var call in calls)
            {
                var refused = Assert.Throws<PdfPasswordException>(call);
                Assert.Contains("protected and was opened without its owner password. Open it with the owner password to", refused.Message);
            }
        }
    }

    // ---- E 16, 17, 18, 20: files that are not written the usual way ------------------------------------------------

    [Fact]
    public static void AFileWhoseKeyLengthsDisagreeIsSavedWithTheLengthThatOpenedIt()
    {
        // The crypt filter says 5 bytes, the top level 128 bits, and the key is 128 bits long. Both places say 128
        // bits in what is saved, so that a reader that goes by either opens it.
        var kind = KindNamed("RC4 128, version 4");
        string text = Encoding.Latin1.GetString(Protected(kind));
        byte[] original = Encoding.Latin1.GetBytes(text.Replace("/CFM /V2 /AuthEvent /DocOpen /Length 16", "/CFM /V2 /AuthEvent /DocOpen /Length  5"));
        byte[] saved = PdfDocument.Open(original, Owner).ToArray();
        var (encryption, _, key) = Protection(saved);
        Equal((128, 16, 16), (encryption.GetInt("Length"), encryption.GetDict("CF")!.GetDict("StdCF")!.GetInt("Length"), key.Length), "the lengths saved");
        AssertKept(original, saved, "key lengths that disagree");
    }

    [Fact]
    public static void AFileWhoseKeyLengthsDisagreeIsSavedSoThatTheIndependentReaderOpensIt()
    {
        string text = Encoding.Latin1.GetString(Protected(KindNamed("RC4 128, version 4")));
        byte[] original = Encoding.Latin1.GetBytes(text.Replace("/CFM /V2 /AuthEvent /DocOpen /Length 16", "/CFM /V2 /AuthEvent /DocOpen /Length  5"));
        byte[] saved = PdfDocument.Open(original, Owner).ToArray();
        foreach (string password in new[] { User, Owner })
            Assert.Equal(Text, IndependentReader.TextOf(saved, password));
    }

    private static string Nested(int depth) => $"{string.Concat(Enumerable.Repeat("<</A ", depth))}1{string.Concat(Enumerable.Repeat(">>", depth))}";

    /// <summary>Files protected with AES-128 in a way NuxPdf reads and cannot write back, and what the message says about each.</summary>
    private static readonly (string What, string Says, Func<byte[]> Pdf)[] Unwritable =
    [
        ("attachments by another filter", "('Identity', /EFF)", () => Protected(KindNamed("AES-128"), new Options(Defaults: "/EFF /Identity"))),
        ("attachments only", "('StdCF', /EFF)", () => Protected(KindNamed("AES-128"), new Options(EncryptStreams: false, Defaults: "/EFF /StdCF"))),
        ("a stream that names its filter", "the stream of object 5 names a crypt filter of its own", () => Protected(KindNamed("AES-128"), new Options(ContentEntries: "/Filter /Crypt /DecodeParms <</Name /StdCF>>"))),
        ("a list in the encryption dictionary", "/Recipients, which is not a single value", () => Protected(KindNamed("AES-128"), new Options(Defaults: "/Recipients [<00>]"))),
        ("a reference in a crypt filter", "/Mine, which is a reference to another object", () => Replaced(Protected(KindNamed("AES-128")), "/CFM /AESV2 /AuthEvent", "/Mine 4 0 R /CFM /AESV2 /AuthEvent")),
        ("a dictionary nested deep", "/Deep, which is not a single value", () => Protected(KindNamed("AES-128"), new Options(Defaults: "/Deep " + Nested(150)))),
    ];

    public static TheoryData<string> UnwritableNames => [.. Unwritable.Select(file => file.What)];

    [Theory]
    [MemberData(nameof(UnwritableNames))]
    public static async Task AProtectionThatCannotBeWrittenBackMakesSaveThrowAndNamesBothCalls(string what)
    {
        var (_, says, make) = Unwritable.Single(file => file.What == what);
        byte[] original = make();
        // Refused also when nothing was read before the save, and found out only while it is written: still nothing
        // reaches the stream.
        using (var fresh = new MemoryStream())
        {
            Assert.Contains(says, Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Open(original, Owner).Save(fresh)).Message);
            Equal(0L, fresh.Length, "bytes written before the refusal");
        }
        var doc = PdfDocument.Open(original, Owner);
        AssertReadsRight(doc, what);
        void Refused(Exception e)
        {
            var refused = Assert.IsType<PdfNotSupportedException>(e);
            Assert.StartsWith("This file is protected in a way that NuxPdf reads and cannot write back: ", refused.Message);
            Assert.Contains(says, refused.Message);
            Assert.Contains("Call Security.Encrypt(...) to protect the saved file with AES-256 and passwords of your choice, or Security.RemoveEncryption() to save it without protection.", refused.Message);
        }
        // Nothing reaches the stream, and nothing reaches the file.
        using var stream = new MemoryStream();
        stream.Write("before"u8);
        Refused(Assert.ThrowsAny<Exception>(() => doc.Save(stream)));
        Assert.Equal("before"u8.ToArray(), stream.ToArray());
        Refused(await Assert.ThrowsAnyAsync<Exception>(() => doc.SaveAsync(stream, TestContext.Current.CancellationToken)));
        Assert.Equal("before"u8.ToArray(), stream.ToArray());
        string path = Path.Combine(Path.GetTempPath(), "nuxpdf-" + Guid.NewGuid().ToString("N") + ".pdf");
        Refused(Assert.ThrowsAny<Exception>(() => doc.Save(path)));
        False(File.Exists(path), what + ": no file was written");
        Refused(Assert.ThrowsAny<Exception>(() => doc.ToArray()));
        True(doc.Security.WillEncrypt, what + ": the document is as it was");

        // Each of the two calls settles it.
        doc.Security.RemoveEncryption();
        var plain = PdfDocument.Open(doc.ToArray());
        False(plain.Security.WasEncrypted, what + ": saved without protection");
        AssertReadsRight(plain, what);
        var other = PdfDocument.Open(original, Owner);
        other.Security.Encrypt("open-me", "change-me");
        AssertReadsRight(PdfDocument.Open(other.ToArray(), "open-me"), what);
    }

    [Fact]
    public static void AnObjectStreamThatNamesItsFilterIsNotSavedInTheClear()
    {
        // The objects that the object stream held come out in an object stream of the saved file, which goes by
        // /StmF. Saved, it would be in the clear where the original had it encrypted: refused.
        byte[] packed = PdfDocument.Open(Protected(KindNamed("AES-128")), Owner).ToArray();
        string text = Encoding.Latin1.GetString(packed);
        var stream = System.Text.RegularExpressions.Regex.Match(text, @"/Type /ObjStm /N \d+ /First \d+ /Filter /FlateDecode");
        Assert.True(stream.Success, "the saved file has an object stream");
        // The object stream is encrypted by /StmF, which is the filter it names now. The file is longer, so it is rebuilt.
        byte[] named = Encoding.Latin1.GetBytes(text.Replace(stream.Value, stream.Value.Replace("/Filter /FlateDecode", "/Filter [/Crypt /FlateDecode] /DecodeParms [<</Name /StdCF>> null]")));
        var doc = PdfDocument.Open(named, Owner);
        Equal(Title, doc.Info.Title, "the title, which the object stream holds");
        Assert.Contains("names a crypt filter of its own", Assert.Throws<PdfNotSupportedException>(() => doc.ToArray()).Message);
    }

    [Fact]
    public static void AnEncryptionDictionaryThatLoopsOrIsNestedDeepIsOpenedAndSavedWithoutHangingOrRunningOutOfMemory()
    {
        var kind = KindNamed("AES-128");
        var files = new (string What, byte[] Pdf, bool Kept)[]
        {
            // The encryption dictionary is object 8, and it names itself, at the top and in its crypt filter.
            ("a loop", Protected(kind, new Options(Indirect: true, Defaults: "/Self 8 0 R")), false),
            ("a loop in a crypt filter", Replaced(Protected(kind, new Options(Indirect: true)), "/CFM /AESV2 /AuthEvent", "/Loop 8 0 R /CFM /AESV2 /AuthEvent"), false),
            // A filter that is defined and not named is not written back, however deep it is.
            ("a filter nobody names, nested deep", Replaced(Protected(kind), "/CF <</StdCF", $"/CF <</Other {Nested(150)} /StdCF"), true),
            ("an entry nested deep", Protected(kind, new Options(Defaults: "/Deep " + Nested(150))), false),
            ("20,000 entries", Protected(kind, new Options(Defaults: string.Concat(Enumerable.Range(0, 20_000).Select(i => $"/E{i} {i}")))), true),
        };
        foreach (var (what, pdf, kept) in files)
        {
            double started = ThreadCpu.Seconds();
            long before = GC.GetAllocatedBytesForCurrentThread();
            var doc = PdfDocument.Open(pdf, Owner);
            if (kept) AssertReadsRight(PdfDocument.Open(doc.ToArray(), Owner), what);
            else
            {
                Assert.Contains("cannot write back", Assert.Throws<PdfNotSupportedException>(() => doc.ToArray()).Message);
                doc.Security.RemoveEncryption();
                AssertReadsRight(PdfDocument.Open(doc.ToArray()), what);
            }
            double cpu = ThreadCpu.Seconds() - started;
            True(cpu < 10, $"{what}: {cpu * 1000:0} ms of processor time");
            True(GC.GetAllocatedBytesForCurrentThread() - before < 512L * 1024 * 1024, $"{what}: allocated too much");
        }
    }

    [Theory]
    [InlineData("enc-rc4.pdf")]
    [InlineData("enc-aes128.pdf")]
    [InlineData("enc-aes256.pdf")]
    public static void AProtectedFileThatHadToBeRebuiltIsSavedWithItsProtection(string asset)
    {
        string text = Encoding.Latin1.GetString(File.ReadAllBytes(Asset(asset)));
        int at = text.LastIndexOf("startxref", StringComparison.Ordinal);
        byte[] damaged = Encoding.Latin1.GetBytes(text[..at] + "startxrex" + text[(at + 9)..]);
        var doc = PdfDocument.Open(damaged, Owner);
        Assert.Contains(doc.Warnings, warning => warning.Kind == PdfWarningKind.CrossReferenceRebuilt);
        byte[] saved = doc.ToArray();
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(saved));
        foreach (string password in new[] { User, Owner })
        {
            var again = PdfDocument.Open(saved, new PdfOpenOptions { Password = password, Strict = true });
            True(ContentOf(again.Pages[0]).Contains("Name:") && again.Form.Fields.Count == 3, $"{asset}, '{password}': read as before");
            Equal(password == Owner, again.Security.HasOwnerAccess, $"{asset}, '{password}': access");
        }
    }

    // ---- E 19: a file that was never protected ---------------------------------------------------------------------

    [Fact]
    public static void AFileThatWasNeverProtectedIsSavedAsBefore()
    {
        foreach (var doc in new[] { PdfDocument.Open(Asset("form.pdf")), new PdfDocument() })
        {
            if (doc.Pages.Count == 0) doc.AddPage();
            Equal((false, false, PdfEncryptionAlgorithm.None, 0), (doc.Security.WasEncrypted, doc.Security.WillEncrypt, doc.Security.Algorithm, doc.Security.KeyLength), "not protected");
            string text = Encoding.Latin1.GetString(doc.ToArray());
            False(text.Contains("/Encrypt") || text.Contains("/Extensions"), "nothing about protection is written");
            False(PdfDocument.Open(doc.ToArray()).Security.WasEncrypted, "it opens without a password");
            doc.Security.RemoveEncryption();
            False(doc.Security.WillEncrypt, "RemoveEncryption on a file that was not protected");
        }
    }
}

/// <summary>
/// NUXPDF-64: another reader opens what is saved. A class of its own, so that it runs beside the other tests of
/// <see cref="ProtectionKeptTests"/> and not after them; the helpers are there.
/// </summary>
public static class ProtectionKeptReaderTests
{
    // ---- another reader --------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(KindNames), MemberType = typeof(ProtectionKeptTests))]
    public static void AnotherReaderOpensWhatIsSavedWithEitherPasswordAndNotWithout(string name)
    {
        // The test files have one check of their own: another reader opens the original as well.
        var kind = KindNamed(name);
        foreach (var options in new Options[] { new(), new(User: "") })
        {
            byte[] original = Protected(kind, options);
            byte[] saved = PdfDocument.Open(original, Owner).ToArray();
            foreach (var pdf in new[] { original, saved })
            {
                foreach (string password in new[] { options.User, Owner })
                    Assert.Equal(Text, IndependentReader.TextOf(pdf, password));
                Assert.Throws<IndependentReaderException>(() => IndependentReader.TextOf(pdf, "nope"));
                if (options.User.Length > 0) Assert.Throws<IndependentReaderException>(() => IndependentReader.TextOf(pdf));
            }
        }
    }
}

public static partial class ProtectionKeptTests
{
    // ---- no secret in a message -------------------------------------------------------------------------------------

    [Fact]
    public static void NoMessageHoldsAPasswordAKeyOrWhatTheFileHolds()
    {
        var messages = new List<string>();
        var secrets = new List<string> { "open-me", "change-me", Text, Title, "Words of the metadata" };
        void Catch(Action action) { try { action(); } catch (Exception e) { for (var inner = e; inner != null; inner = inner.InnerException) messages.Add(inner.Message); } }
        foreach (var kind in Kinds)
        {
            var options = new Options(User: "open-me", Owner: "change-me");
            byte[] pdf = Protected(kind, options);
            secrets.Add(Convert.ToHexString(Protection(pdf, "change-me").Key));
            secrets.Add(Convert.ToHexString(Protection(pdf, "change-me").Key).ToLowerInvariant());
            Catch(() => PdfDocument.Open(pdf));
            Catch(() => PdfDocument.Open(pdf, "open-mf"));
            Catch(() => PdfDocument.Open(pdf, "open-me").ToArray());
            Catch(() => new PdfDocument().ImportPages(PdfDocument.Open(pdf, "open-me")));
            // Damaged copies: what is thrown, and every warning.
            var rng = new Random(64);
            for (int i = 0; i < 60; i++)
            {
                byte[] damaged = DamagedPdfs.Damage(pdf, rng);
                var outcome = DamagedPdfs.Exercise(damaged, "change-me", strict: false, variant: i % 4);
                if (outcome.Refused != null) messages.Add(outcome.Refused.Message);
                messages.AddRange(outcome.Warnings.Select(warning => warning.Message));
            }
        }
        foreach (var (_, _, make) in Unwritable) Catch(() => PdfDocument.Open(make(), Owner).ToArray());
        True(messages.Count > 100, $"enough messages to look at ({messages.Count})");
        foreach (string message in messages)
            foreach (string secret in secrets)
                False(message.Contains(secret, StringComparison.Ordinal), $"A message holds '{secret}': {message}");
    }
}

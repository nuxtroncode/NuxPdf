using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-80. A protected file can encrypt its attachments in another way than its other streams (/EFF), and a
/// stream can name a crypt filter of its own (/Filter /Crypt). Until this was fixed both were read as noise,
/// without a warning, and the noise was saved. The files are written here by hand, from ISO 32000-1, 7.6, and
/// ISO 32000-2, 7.6.4, so that NuxPdf's reader is not checked against its own writer.
/// </summary>
public static class CryptFilterTests
{
    private const string User = "user", Owner = "owner", Title = "A title", Id = "<30313233343536373839616263646566>";
    private const string AttachmentsOnly = "/StmF /Identity /StrF /Identity /EFF /StdCF", Everything = "/StmF /StdCF /StrF /StdCF";
    private static readonly byte[] Content = "BT /F1 12 Tf 20 100 Td (Readable page text) Tj ET"u8.ToArray();
    private static readonly byte[] Attached = [.. "The attachment, byte for byte."u8, 0, 255, 13, 10];

    // ---- protected files, written from the standard -------------------------------------------------------

    /// <summary>A password protection.</summary>
    /// <param name="Entries">Its encryption dictionary, without /CF, /StmF, /StrF and /EFF, which a test chooses.</param>
    /// <param name="StdCF">The crypt filter that a file protected this way defines.</param>
    /// <param name="Encrypt">The data of a string or a stream of the object with this number, encrypted.</param>
    private sealed record Protection(string Entries, string StdCF, Func<int, byte[], byte[]> Encrypt);

    // The same file is written on every run: the 16 bytes that start an encryption come from the object number.
    private static byte[] AesCbc(byte[] key, byte[] data, int num)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        byte[] start = MD5.HashData(BitConverter.GetBytes(num));
        return [.. start, .. aes.EncryptCbc(data, start, PaddingMode.PKCS7)];
    }

    /// <summary>RC4 or AES-128 by encryption version 4 (ISO 32000-1, 7.6.2 and 7.6.3, algorithms 1 to 5).</summary>
    private static Protection Version4(bool aes, int keyBytes = 16)
    {
        // Algorithm 3: /O, the user password encrypted with a key made from the owner password.
        byte[] ownerKey = MD5.HashData(RawPdf.Padded(Owner));
        for (int i = 0; i < 50; i++) ownerKey = MD5.HashData(ownerKey.AsSpan(0, keyBytes));
        byte[] o = RawPdf.Padded(User);
        for (int i = 0; i < 20; i++) o = RawPdf.Rc4(RawPdf.Xor(ownerKey[..keyBytes], i), o);
        // Algorithm 2: the key of the file. The permissions are -4: everything is allowed.
        byte[] key = MD5.HashData([.. RawPdf.Padded(User), .. o, .. BitConverter.GetBytes(-4), .. Convert.FromHexString(Id[1..^1])]);
        for (int i = 0; i < 50; i++) key = MD5.HashData(key.AsSpan(0, keyBytes));
        key = key[..keyBytes];
        // Algorithm 5: /U, from which a reader tells that the user password is right.
        byte[] u = MD5.HashData([.. RawPdf.PasswordPadding, .. Convert.FromHexString(Id[1..^1])]);
        for (int i = 0; i < 20; i++) u = RawPdf.Rc4(RawPdf.Xor(key, i), u);
        return new Protection(
            $"/Filter /Standard /V 4 /R 4 /Length {keyBytes * 8} /O {RawPdf.Hex(o)} /U {RawPdf.Hex([.. u, .. new byte[16]])} /P -4",
            $"<</CFM /{(aes ? "AESV2" : "V2")} /AuthEvent /DocOpen /Length {keyBytes}>>",
            (num, data) =>
            {
                // Algorithm 1: each object has a key of its own, made from the key of the file and the object's number.
                byte[] seed = [.. key, (byte)num, (byte)(num >> 8), (byte)(num >> 16), 0, 0, .. aes ? "sAlT"u8.ToArray() : []];
                byte[] objectKey = MD5.HashData(seed)[..Math.Min(keyBytes + 5, 16)];
                return aes ? AesCbc(objectKey, data, num) : RawPdf.Rc4(objectKey, data);
            });
    }

    /// <summary>AES-256 by encryption version 5, revision 6 (ISO 32000-2, 7.6.4, algorithms 1.A, 8, 9 and 10).</summary>
    private static Protection Version5(bool encryptMetadata = true)
    {
        byte[] key = [.. Enumerable.Range(1, 32).Select(i => (byte)(i * 7))], salts = "saltSALTmoreSALT"u8.ToArray();
        static byte[] Hash(string password, byte[] salt, byte[] userEntry) => EncryptionTests.StandardHash(password, salt, userEntry, out _);
        static byte[] Wrap(byte[] with, byte[] fileKey)
        {
            using var aes = Aes.Create();
            aes.Key = with;
            return aes.EncryptCbc(fileKey, new byte[16], PaddingMode.None);
        }
        // Algorithms 8 and 9: for each password a value to check it against, and the key of the file wrapped with it.
        byte[] u = [.. Hash(User, salts[..8], []), .. salts], ue = Wrap(Hash(User, salts[8..], []), key);
        byte[] o = [.. Hash(Owner, salts[..8], u), .. salts], oe = Wrap(Hash(Owner, salts[8..], u), key);
        // Algorithm 10: the permissions once more, encrypted, so that a reader can tell they were not changed.
        using var whole = Aes.Create();
        whole.Key = key;
        byte[] perms = whole.EncryptEcb([.. BitConverter.GetBytes(-4), 255, 255, 255, 255, (byte)(encryptMetadata ? 'T' : 'F'), (byte)'a', (byte)'d', (byte)'b', 1, 2, 3, 4], PaddingMode.None);
        return new Protection(
            $"/Filter /Standard /V 5 /R 6 /Length 256 /O {RawPdf.Hex(o)} /U {RawPdf.Hex(u)} /OE {RawPdf.Hex(oe)} /UE {RawPdf.Hex(ue)} /Perms {RawPdf.Hex(perms)} /P -4{(encryptMetadata ? "" : " /EncryptMetadata false")}",
            "<</CFM /AESV3 /AuthEvent /DocOpen /Length 32>>",
            (num, data) => AesCbc(key, data, num));
    }

    private static Protection Kind(string kind) => kind switch { "RC4" => Version4(aes: false), "AES-128" => Version4(aes: true), _ => Version5() };

    private static string Stream(Protection? encryptedBy, int num, string entries, byte[] data) =>
        RawPdf.Stream(entries, encryptedBy is null ? data : encryptedBy.Encrypt(num, data));

    private static string String(Protection? encryptedBy, int num, string text) =>
        RawPdf.Hex(encryptedBy is null ? Encoding.Latin1.GetBytes(text) : encryptedBy.Encrypt(num, Encoding.Latin1.GetBytes(text)));

    /// <summary>
    /// The objects of a file with one page and one attachment: 1 the catalog, 2 and 3 the page, 4 its font, 5 its
    /// content, 6 the file specification, 7 the attachment, 8 the document information. A test adds more.
    /// </summary>
    /// <param name="strings">What the strings are encrypted by, or null when the file leaves them in the clear.</param>
    private static List<string> Sample(Protection? strings, string content, string attachment, string files = "/EF <</F 7 0 R>>") =>
    [
        $"<</Type /Catalog /Pages 2 0 R /Names <</EmbeddedFiles <</Names [{String(strings, 1, "note.txt")} 6 0 R]>>>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Contents 5 0 R /Resources <</Font <</F1 4 0 R>>>>>>",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>",
        content,
        $"<</Type /Filespec /F {String(strings, 6, "note.txt")} {files}>>",
        attachment,
        $"<</Title {String(strings, 8, Title)}>>",
    ];

    private static string Trailer(Protection p, string defaults, string? filters = null) =>
        $"/Root 1 0 R /Info 8 0 R /ID [{Id} {Id}] /Encrypt <<{p.Entries} /CF {filters ?? $"<</StdCF {p.StdCF}>>"} {defaults}>>";

    private static byte[] Pdf(Protection p, string defaults, List<string> objects, string? filters = null) =>
        RawPdf.Build(Trailer(p, defaults, filters), [.. objects]);

    /// <summary>
    /// The same file with some of its objects in an object stream, which takes the next free number, and with a
    /// cross-reference stream after it in place of the table.
    /// </summary>
    /// <param name="seal">Given the number and the data of the object stream: more entries for its dictionary, and the data as it is stored.</param>
    private static byte[] PdfWithObjectStream(string trailer, List<string> objects, int[] packed, Func<int, byte[], (string Entries, byte[] Data)> seal)
    {
        int holder = objects.Count + 1, table = objects.Count + 2;
        StringBuilder head = new(), body = new(), file = new("%PDF-1.7\n%âãÏÓ\n");
        foreach (int number in packed)
        {
            head.Append(number).Append(' ').Append(body.Length).Append(' ');
            body.Append(objects[number - 1]).Append('\n');
        }
        var (entries, data) = seal(holder, Encoding.Latin1.GetBytes(head.ToString() + body));
        // A row of the cross-reference stream: 1 and where the object starts, or 2, the object stream and the place in it.
        byte[] rows = new byte[(table + 1) * 7];
        void Row(int number, byte type, int where, int index = 0)
        {
            rows[number * 7] = type;
            BinaryPrimitives.WriteInt32BigEndian(rows.AsSpan(number * 7 + 1), where);
            rows[number * 7 + 6] = (byte)index;
        }
        void Add(int number, string text)
        {
            Row(number, 1, file.Length);
            file.Append(number).Append(" 0 obj\n").Append(text).Append("\nendobj\n");
        }
        for (int number = 1; number <= objects.Count; number++)
            if (Array.IndexOf(packed, number) is var index and >= 0) Row(number, 2, holder, index);
            else Add(number, objects[number - 1]);
        Add(holder, RawPdf.Stream($"/Type /ObjStm /N {packed.Length} /First {head.Length} {entries}", data));
        int start = file.Length;
        Add(table, RawPdf.Stream($"/Type /XRef /W [1 4 2] /Size {table + 1} {trailer}", rows));
        return Encoding.Latin1.GetBytes(file.Append("startxref\n").Append(start).Append("\n%%EOF\n").ToString());
    }

    /// <summary>One file of each kind that is tested here, for the tests that put many files through the same steps.</summary>
    internal static IEnumerable<(string Name, byte[] Pdf)> Samples()
    {
        Protection rc4 = Version4(aes: false), aes128 = Version4(aes: true), aes256 = Version5();
        string plain = Stream(null, 5, "", Content), packed = "/Filter [/Crypt /FlateDecode] /DecodeParms [<</Name /StdCF>> null]";
        yield return ("only the attachment, AES-128", Pdf(aes128, AttachmentsOnly, Sample(null, plain, Stream(aes128, 7, "", Attached))));
        yield return ("only the attachment, AES-256, object stream",
            PdfWithObjectStream(Trailer(aes256, AttachmentsOnly), Sample(null, plain, Stream(aes256, 7, "/Type /EmbeddedFile", Attached)), [6, 8], (_, data) => ("", data)));
        var related = Sample(null, plain, Stream(rc4, 7, "", Attached), "/EF 9 0 R /RF 10 0 R");
        related.AddRange(["<</F 7 0 R>>", "<</F 11 0 R>>", "[(other.txt) 12 0 R]", Stream(rc4, 12, "", Attached)]);
        yield return ("only the attachments, RC4, named through objects", Pdf(rc4, AttachmentsOnly, related));
        yield return ("all but the attachment, AES-256", Pdf(aes256, Everything + " /EFF /Identity", Sample(aes256, Stream(aes256, 5, "", Content), Stream(null, 7, "", Attached))));
        yield return ("the content names its filter, AES-128", Pdf(aes128, Identity, Sample(null, Stream(aes128, 5, packed, NuxPdf.IO.Filters.Deflate(Content)), Stream(null, 7, "", Attached))));
        yield return ("the content says Identity, AES-256", Pdf(aes256, Everything, Sample(aes256, Stream(null, 5, "/Filter /Crypt /DecodeParms <</Name /Identity>>", Content), Stream(aes256, 7, "", Attached))));
        yield return ("the object stream names its filter, RC4",
            PdfWithObjectStream(Trailer(rc4, Identity), Sample(null, plain, Stream(null, 7, "", Attached)), [6, 8], (number, data) => ("/Filter /Crypt /DecodeParms <</Name /StdCF>>", rc4.Encrypt(number, data))));
    }

    // ---- reading them ---------------------------------------------------------------------------------------

    /// <summary>The file opened in the default mode and in strict mode: what is read must not differ.</summary>
    /// <summary>A file that opens, in which the content of the page names a crypt filter the file does not define.</summary>
    internal static byte[] AFileWithAStreamThatCannotBeRead()
    {
        var p = Version4(aes: true);
        return Pdf(p, Everything, Sample(p, Stream(p, 5, "/Filter /Crypt /DecodeParms <</Name /Nope>>", Content), Stream(p, 7, "", Attached)));
    }

    private static PdfDocument[] Opened(byte[] pdf, string password = Owner) =>
        [PdfDocument.Open(pdf, password), PdfDocument.Open(pdf, new PdfOpenOptions { Password = password, Strict = true })];

    private static PdfDictionary FileSpecification(PdfDocument doc) =>
        Assert.IsType<PdfDictionary>(doc.Catalog.GetDict("Names")!.GetDict("EmbeddedFiles")!.GetArray("Names")![1]);

    private static PdfStream Attachment(PdfDocument doc) => Assert.IsType<PdfStream>(FileSpecification(doc).GetDict("EF")!.Get("F"));

    private static PdfStream ContentStream(PdfDocument doc) => Assert.IsType<PdfStream>(doc.Pages[0].Dictionary.Get("Contents"));

    /// <summary>Everything of the sample is read as it was written, and nothing had to be repaired for it.</summary>
    private static void AssertReadsRight(PdfDocument doc)
    {
        Assert.Equal(Content, ContentStream(doc).Decode());
        Assert.Equal(Attached, Attachment(doc).Decode());
        Assert.Equal(Title, doc.Info.Title);
        Assert.Equal("note.txt", FileSpecification(doc).GetText("F"));
        Assert.Empty(doc.Warnings);
    }

    /// <summary>
    /// Whether saving cannot write the protection of the file back (NUXPDF-64): its attachments go by another filter
    /// than its other streams, or a stream names a crypt filter of its own other than Identity.
    /// </summary>
    internal static bool CannotBeWrittenBack(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        var attachments = System.Text.RegularExpressions.Regex.Match(text, @"/EFF /(\w+)");
        string streams = System.Text.RegularExpressions.Regex.Match(text, @"/StmF /(\w+)") is { Success: true } stmF ? stmF.Groups[1].Value : "Identity";
        return (attachments.Success && attachments.Groups[1].Value != streams)
            || System.Text.RegularExpressions.Regex.Matches(text, @"/Name /(\w+)").Any(name => name.Groups[1].Value != "Identity");
    }

    /// <summary>
    /// Read right with either password and in either mode, and still right in what is saved from it: with its
    /// protection, or, where that cannot be written back, without it once the developer has asked for that.
    /// </summary>
    private static void AssertReadsRightAndIsSavedRight(byte[] pdf)
    {
        foreach (string password in new[] { User, Owner })
            foreach (var doc in Opened(pdf, password)) AssertReadsRight(doc);
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(pdf, "nope"));
        var opened = PdfDocument.Open(pdf, Owner);
        if (CannotBeWrittenBack(pdf))
        {
            // Never saved under the wrong filter or in the clear without a word: the developer is asked to decide.
            var refused = Assert.Throws<PdfNotSupportedException>(() => opened.ToArray());
            Assert.Contains("cannot write back", refused.Message);
            Assert.Contains("Security.RemoveEncryption()", refused.Message);
            opened.Security.RemoveEncryption();
            var plain = PdfDocument.Open(opened.ToArray(), new PdfOpenOptions { Strict = true });
            Assert.False(plain.Security.WasEncrypted);
            AssertReadsRight(plain);
            return;
        }
        // Saved with its protection: what matters here is that no noise went into it.
        byte[] saved = opened.ToArray();
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(saved));
        foreach (string password in new[] { User, Owner })
        {
            var again = PdfDocument.Open(saved, new PdfOpenOptions { Password = password, Strict = true });
            Assert.True(again.Security.WasEncrypted);
            AssertReadsRight(again);
        }
    }

    // ---- attachments that are encrypted in another way than the rest ----------------------------------------

    [Theory]
    [InlineData("RC4", true)]
    [InlineData("RC4", false)]
    [InlineData("AES-128", true)]
    [InlineData("AES-128", false)]
    [InlineData("AES-256", true)]
    [InlineData("AES-256", false)]
    public static void AFileThatEncryptsOnlyItsAttachmentsIsReadWithTheAttachmentDecrypted(string kind, bool saysWhatItIs)
    {
        // /StmF and /StrF say Identity, so the content of the page and the strings are in the clear. /EFF names
        // the filter of the attachment. Its /Type is optional: without it only the /EF of the file specification
        // says that the stream is an attachment.
        var p = Kind(kind);
        byte[] pdf = Pdf(p, AttachmentsOnly, Sample(null, Stream(null, 5, "", Content), Stream(p, 7, saysWhatItIs ? "/Type /EmbeddedFile" : "", Attached)));

        AssertReadsRightAndIsSavedRight(pdf);
    }

    [Theory]
    [InlineData("AES-128", true)]
    [InlineData("AES-128", false)]
    [InlineData("AES-256", true)]
    [InlineData("AES-256", false)]
    public static void AFileThatEncryptsEverythingButItsAttachmentsIsReadWithTheAttachmentLeftAlone(string kind, bool saysWhatItIs)
    {
        var p = Kind(kind);
        byte[] pdf = Pdf(p, Everything + " /EFF /Identity", Sample(p, Stream(p, 5, "", Content), Stream(null, 7, saysWhatItIs ? "/Type /EmbeddedFile" : "", Attached)));

        AssertReadsRightAndIsSavedRight(pdf);
    }

    [Theory]
    [InlineData("AES-128")]
    [InlineData("AES-256")]
    public static void AnAttachmentIsFoundHoweverTheFileNamesIt(string kind)
    {
        var p = Kind(kind);
        string content = Stream(null, 5, "", Content), attachment = Stream(p, 7, "", Attached);

        // The dictionary of embedded files is an object of its own.
        var objects = Sample(null, content, attachment, "/EF 9 0 R");
        objects.Add("<</F 7 0 R>>");
        AssertReadsRightAndIsSavedRight(Pdf(p, AttachmentsOnly, objects));

        // The file specification and the document information are in an object stream, which /StmF leaves in the clear.
        byte[] packed = PdfWithObjectStream(Trailer(p, AttachmentsOnly), Sample(null, content, attachment), [6, 8], (_, data) => ("", data));
        AssertReadsRightAndIsSavedRight(packed);

        // A file that goes with the attachment (/RF) is an embedded file as well. Here the dictionary and the
        // list that lead to it are objects of their own.
        byte[] other = "The file that goes with it."u8.ToArray();
        objects = Sample(null, content, attachment, "/EF <</F 7 0 R>> /RF 10 0 R");
        objects.AddRange([Stream(p, 9, "", other), "<</F 11 0 R>>", "[(other.txt) 9 0 R]"]);
        byte[] related = Pdf(p, AttachmentsOnly, objects);
        AssertReadsRightAndIsSavedRight(related);
        foreach (var doc in Opened(related))
        {
            var list = Assert.IsType<PdfArray>(FileSpecification(doc).GetDict("RF")!.Get("F"));
            Assert.Equal(other, Assert.IsType<PdfStream>(list[1]).Decode());
        }
    }

    [Theory]
    [InlineData("RC4")]
    [InlineData("AES-256")]
    public static void OnlyAFileSpecificationSaysWhatAnAttachmentIs(string kind)
    {
        var p = Kind(kind);
        string content = Stream(null, 5, "", Content), attachment = Stream(p, 7, "", Attached);

        // A dictionary that is no file specification uses the key /EF, or /RF, for the content of the page. The
        // content is no attachment for that, with a /Type of its own or without any.
        foreach (string other in new[] { "/PieceInfo <</App <</EF <</F 5 0 R>>>>>>", "/PieceInfo <</Type /Mine /F (a) /EF <</F 5 0 R>>>>", "/PieceInfo <</App <</RF <</F [(a) 5 0 R]>>>>>>" })
        {
            var objects = Sample(null, content, attachment);
            objects[2] = objects[2].Replace("/Contents", other + " /Contents");
            AssertReadsRightAndIsSavedRight(Pdf(p, AttachmentsOnly, objects));
        }

        // A file specification may leave out its /Type when it names its file, under any of five keys, and may
        // leave out the name when it has the /Type. Here it stands inside the catalog, in a list, and is no
        // object of its own.
        foreach (string names in new[] { "/F (note.txt)", "/UF (note.txt)", "/DOS (NOTE.TXT)", "/Mac (note.txt)", "/Unix (note.txt)", "/Type /Filespec" })
        {
            var objects = Sample(null, content, attachment);
            objects[0] = objects[0].Replace("6 0 R", $"<<{names} /EF <</F 7 0 R>>>>");
            objects[5] = "null";
            byte[] pdf = Pdf(p, AttachmentsOnly, objects);
            if (names.StartsWith("/F ", StringComparison.Ordinal)) AssertReadsRightAndIsSavedRight(pdf);
            else foreach (var doc in Opened(pdf)) Assert.Equal(Attached, Attachment(doc).Decode());
        }

        // An object stream is never an attachment, whatever names it: here a file specification does, and the
        // object stream, which takes the number 9, holds the document information.
        var packed = Sample(null, content, attachment);
        packed[0] = packed[0].Replace("/Names <<", "/Odd <</F (odd) /EF <</F 9 0 R>>>> /Names <<");
        AssertReadsRightAndIsSavedRight(PdfWithObjectStream(Trailer(p, AttachmentsOnly), packed, [6, 8], (_, data) => ("", data)));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(10)]
    public static void AFileThatEncryptsOnlyItsAttachmentsOpensWhateverTheLengthOfItsKey(int keyBytes)
    {
        // Only the crypt filter of the attachments gives the length of the key: 56 and 80 bits here.
        var p = Version4(aes: false, keyBytes);
        p = p with { Entries = p.Entries.Replace($" /Length {keyBytes * 8}", "") };
        Assert.DoesNotContain("/Length", p.Entries);
        AssertReadsRightAndIsSavedRight(Pdf(p, AttachmentsOnly, Sample(null, Stream(null, 5, "", Content), Stream(p, 7, "", Attached))));
    }

    [Fact]
    public static void AnAttachmentIsFoundAgainAfterTheObjectsOfADamagedFileWereLookedForAnew()
    {
        // The cross-reference table has the file specification where the content of the page is. Reading the
        // content makes the reader go through the file for its attachments, and it finds none. Asking for the
        // file specification makes it look for the objects itself, and what it learned from the table before
        // that no longer counts: the attachment is found now, and decrypted.
        var p = Version4(aes: true);
        string text = Encoding.Latin1.GetString(Pdf(p, AttachmentsOnly, Sample(null, Stream(null, 5, "", Content), Stream(p, 7, "", Attached))));
        int table = text.IndexOf("xref\n0 9\n", StringComparison.Ordinal) + 9;
        byte[] pdf = Encoding.Latin1.GetBytes(text.Remove(table + 6 * 20, 10).Insert(table + 6 * 20, text.Substring(table + 5 * 20, 10)));

        var doc = PdfDocument.Open(pdf, Owner);
        Assert.Equal(Content, ContentStream(doc).Decode());
        Assert.Empty(doc.Warnings);
        Assert.Equal(Attached, Attachment(doc).Decode());
        Assert.Contains(doc.Warnings, warning => warning.Kind == PdfWarningKind.CrossReferenceRebuilt);

        // The same while the file is being gone through. The file specification is in an object stream, and the
        // table has it, and the list of filters that the object stream names (object 9), where the content of
        // the page is. Unpacking the object stream asks for that list, and so the objects are looked for anew
        // in the middle of the search, which has passed over the file specification by then.
        var objects = Sample(null, Stream(null, 5, "", Content), Stream(p, 7, "", Attached));
        objects.Add("[]");
        pdf = PdfWithObjectStream(Trailer(p, AttachmentsOnly), objects, [4, 6], (_, data) => ("/Filter 9 0 R", data));
        int rows = Encoding.Latin1.GetString(pdf).LastIndexOf("\nstream\n", StringComparison.Ordinal) + 8;
        foreach (int number in new[] { 6, 9 }) pdf.AsSpan(rows + 5 * 7, 7).CopyTo(pdf.AsSpan(rows + number * 7));

        doc = PdfDocument.Open(pdf, Owner);
        Assert.Empty(doc.Warnings);
        Assert.Equal(Content, ContentStream(doc).Decode());
        Assert.Contains(doc.Warnings, warning => warning.Kind == PdfWarningKind.CrossReferenceRebuilt);
        Assert.Equal(Attached, Attachment(doc).Decode());
    }

    [Fact]
    public static void AFileIsReadThroughForItsAttachmentsOnlyOnce()
    {
        // 6,000 streams that do not say what they are. Each one makes the reader ask whether it is an attachment,
        // and the answer for all of them comes from going through the file once. Once for each would take
        // 6,000 times as long: half a minute was measured, where this takes about a tenth of a second.
        var p = Version4(aes: true);
        var objects = Sample(null, Stream(null, 5, "", Content), Stream(p, 7, "", Attached));
        objects[2] = objects[2].Replace("/Contents 5 0 R", $"/Contents [5 0 R {string.Concat(Enumerable.Range(9, 6000).Select(n => $"{n} 0 R "))}]");
        objects.AddRange(Enumerable.Repeat(Stream(null, 0, "", "q Q"u8.ToArray()), 6000));
        byte[] pdf = Pdf(p, AttachmentsOnly, objects);

        double started = ThreadCpu.Seconds();
        var doc = PdfDocument.Open(pdf, Owner);
        Assert.Equal(Attached, Attachment(doc).Decode());
        Assert.Equal(6001, Assert.IsType<PdfArray>(doc.Pages[0].Dictionary.Get("Contents")).Count(part => part.Resolve() is PdfStream));
        double cpu = ThreadCpu.Seconds() - started;
        Assert.True(cpu < 2, $"{cpu * 1000:0} ms of processor time");
    }

    // ---- a stream that names its own crypt filter -----------------------------------------------------------

    private const string Identity = "/StmF /Identity /StrF /Identity";

    [Theory]
    // The streams of the file are not encrypted (/StmF /Identity), and one stream names the filter that encrypts it.
    [InlineData(Identity, "/Filter /Crypt /DecodeParms <</Type /CryptFilterDecodeParms /Name /StdCF>>", true)]
    [InlineData(Identity, "/Filter /Crypt /DecodeParms [<</Name /StdCF>>]", true)]
    [InlineData(Identity, "/Filter [/Crypt] /DecodeParms <</Name /StdCF>>", true)]
    [InlineData(Identity, "/Filter [/Crypt /FlateDecode] /DecodeParms [<</Name /StdCF>> null]", true)]
    [InlineData(Identity, "/Filter [/Crypt /FlateDecode] /DecodeParms [<</Name /StdCF>>]", true)]
    // The parameters of the filter that follows /Crypt stay with that filter.
    [InlineData(Identity, "/Filter [/Crypt /FlateDecode] /DecodeParms [<</Name /StdCF>> <</Predictor 12 /Columns 7>>]", true)]
    // A filter that is not the one the file names anywhere else.
    [InlineData(Identity, "/Filter /Crypt /DecodeParms <</Name /Mine>>", true)]
    [InlineData(Everything, "/Filter /Crypt /DecodeParms <</Name /Mine>>", true)]
    // The streams of the file are encrypted, and one stream says that it is not.
    [InlineData(Everything, "/Filter /Crypt /DecodeParms <</Name /Identity>>", false)]
    [InlineData(Everything, "/Filter /Crypt", false)]
    [InlineData(Everything, "/Filter [/Crypt /FlateDecode] /DecodeParms [<</Name /Identity>> null]", false)]
    public static void AStreamIsDecryptedWithTheCryptFilterItNames(string defaults, string entries, bool encrypted)
    {
        foreach (string kind in new[] { "RC4", "AES-128", "AES-256" })
        {
            var p = Kind(kind);
            // With the predictor each row of 7 bytes has a byte before it that says how it was changed: 0, not at all.
            byte[] rows = entries.Contains("/Predictor") ? [.. Content.Chunk(7).SelectMany(row => row.Prepend((byte)0))] : Content;
            byte[] data = entries.Contains("/FlateDecode") ? NuxPdf.IO.Filters.Deflate(rows) : Content;
            var strings = defaults == Everything ? p : null;
            // The attachment has no filter of its own, so it goes by /StmF.
            var objects = Sample(strings, Stream(encrypted ? p : null, 5, entries, data), Stream(strings, 7, "", Attached));
            byte[] pdf = Pdf(p, defaults, objects, $"<</StdCF {p.StdCF} /Mine {p.StdCF}>>");

            AssertReadsRightAndIsSavedRight(pdf);
            // The /Crypt filter is taken off with its parameters, so that what is saved does not name it.
            foreach (var doc in Opened(pdf))
            {
                var stream = ContentStream(doc).Dictionary;
                Assert.Equal(entries.Contains("/FlateDecode") ? "[/FlateDecode]" : "", string.Concat(stream.GetArray("Filter")?.Items.Select(f => $"[{f}]") ?? []));
                Assert.True(stream.Get("DecodeParms") is null or PdfArray { Count: <= 1 }, kind + ": the parameters of /Crypt are gone");
            }
        }
    }

    [Fact]
    public static void TwoStreamsThatShareOneListOfFiltersAreBothDecrypted()
    {
        // The list of filters and the list of their parameters are objects of their own, and both parts of the
        // page content name them. Taking /Crypt off the list for the first must not take it off for the second.
        var p = Version4(aes: true);
        var objects = Sample(null, Stream(p, 5, "/Filter 10 0 R /DecodeParms 11 0 R", NuxPdf.IO.Filters.Deflate(Content[..20])), Stream(null, 7, "", Attached));
        objects[2] = objects[2].Replace("/Contents 5 0 R", "/Contents [5 0 R 9 0 R]");
        objects.AddRange([Stream(p, 9, "/Filter 10 0 R /DecodeParms 11 0 R", NuxPdf.IO.Filters.Deflate(Content[20..])), "[/Crypt /FlateDecode]", "[<</Name /StdCF>> null]"]);
        byte[] pdf = Pdf(p, Identity, objects);

        // The streams name their crypt filter, so saving keeps the protection only once the developer asks for it.
        var unprotected = PdfDocument.Open(pdf, Owner);
        unprotected.Security.RemoveEncryption();
        foreach (var doc in Opened(pdf).Append(PdfDocument.Open(unprotected.ToArray())))
        {
            var parts = Assert.IsType<PdfArray>(doc.Pages[0].Dictionary.Get("Contents"));
            Assert.Equal(Content, parts.Items.SelectMany(part => Assert.IsType<PdfStream>(part.Resolve()).Decode()).ToArray());
            Assert.Empty(doc.Warnings);
        }
    }

    [Theory]
    [InlineData("AES-128")]
    [InlineData("AES-256")]
    public static void WhatAnObjectStreamHoldsIsDecryptedWithTheStreamAndNotAgain(string kind)
    {
        // The strings of the file are encrypted (/StrF), its streams are not (/StmF), and the object stream names
        // the filter that encrypts it as a whole. The strings inside it are not encrypted once more, so they
        // must not be decrypted once more: the title and the file name would come out as noise.
        var p = Kind(kind);
        var objects = Sample(null, Stream(null, 5, "", Content), Stream(null, 7, "", Attached));
        objects[0] = objects[0].Replace(String(null, 1, "note.txt"), String(p, 1, "note.txt"));
        byte[] pdf = PdfWithObjectStream(Trailer(p, "/StmF /Identity /StrF /StdCF"), objects, [6, 8],
            (number, data) => ("/Filter /Crypt /DecodeParms <</Name /StdCF>>", p.Encrypt(number, data)));

        AssertReadsRightAndIsSavedRight(pdf);
        foreach (var doc in Opened(pdf))
            Assert.Equal("note.txt", Assert.IsType<PdfString>(doc.Catalog.GetDict("Names")!.GetDict("EmbeddedFiles")!.GetArray("Names")![0]).ToText());

        // The usual way: the object stream goes by /StmF like every other stream. Nothing changed here.
        objects = Sample(null, Stream(p, 5, "", Content), Stream(p, 7, "", Attached));
        objects[0] = objects[0].Replace(String(null, 1, "note.txt"), String(p, 1, "note.txt"));
        AssertReadsRightAndIsSavedRight(PdfWithObjectStream(Trailer(p, Everything), objects, [6, 8], (number, data) => ("", p.Encrypt(number, data))));
    }

    [Fact]
    public static void AMetadataStreamGoesByTheFilterItNamesBeforeWhatTheFileSaysAboutMetadata()
    {
        // /EncryptMetadata false leaves the metadata of the file in the clear. A metadata stream that names a crypt
        // filter all the same is encrypted with that one.
        var p = Version5(encryptMetadata: false);
        byte[] xml = "<x:xmpmeta xmlns:x='adobe:ns:meta/'/>"u8.ToArray();
        foreach (bool namesOne in new[] { false, true })
        {
            var objects = Sample(p, Stream(p, 5, "", Content), Stream(p, 7, "", Attached));
            objects[0] = objects[0][..^2] + " /Metadata 9 0 R>>";
            objects.Add(Stream(namesOne ? p : null, 9, "/Type /Metadata /Subtype /XML" + (namesOne ? " /Filter /Crypt /DecodeParms <</Name /StdCF>>" : ""), xml));
            foreach (var doc in Opened(Pdf(p, Everything, objects)))
            {
                Assert.Equal(xml, Assert.IsType<PdfStream>(doc.Catalog.Get("Metadata")).Decode());
                AssertReadsRight(doc);
            }
        }
    }

    // ---- what cannot be decrypted is refused ----------------------------------------------------------------

    private static void AssertNotSupported(Action action, string names)
    {
        var refused = Assert.Throws<PdfNotSupportedException>(action);
        Assert.Contains("not supported", refused.Message);
        Assert.Contains(names, refused.Message);
        Assert.Contains("To read the file with NuxPdf", refused.Message);
    }

    [Theory]
    // A name that /CF does not have, for the streams, the strings and the attachments.
    [InlineData("/StmF /Nope /StrF /StdCF", "<</StdCF {0}>>", "'Nope'")]
    [InlineData("/StmF /StdCF /StrF /Nope", "<</StdCF {0}>>", "'Nope'")]
    [InlineData(AttachmentsOnly, "<</Other {0}>>", "'StdCF'")]
    // A method NuxPdf does not know, and None, which leaves the decryption to the program that protected the file.
    [InlineData("/StmF /StdCF /StrF /StdCF /EFF /Odd", "<</StdCF {0} /Odd <</CFM /AESV9>>>>", "'AESV9'")]
    [InlineData("/StmF /Theirs /StrF /Theirs", "<</Theirs <</CFM /None>>>>", "'Theirs'")]
    [InlineData("/StmF /Identity /StrF /Identity /EFF /Bare", "<</StdCF {0} /Bare <<>>>>", "'Bare'")]
    // A /CF that is not a dictionary of dictionaries.
    [InlineData(AttachmentsOnly, "5", "'StdCF'")]
    [InlineData(AttachmentsOnly, "<</StdCF /AESV2>>", "'StdCF'")]
    // A /CF that leads back to itself: the filter is the dictionary that holds it, and its method is the filter.
    [InlineData(AttachmentsOnly, "9 0 R", "'StdCF'")]
    [InlineData(AttachmentsOnly, "<</StdCF 10 0 R>>", "'StdCF'")]
    public static void AFileWhoseOwnCryptFiltersCannotBeAppliedIsRefusedWhenItIsOpened(string defaults, string filters, string names)
    {
        foreach (string kind in new[] { "AES-128", "AES-256" })
        {
            var p = Kind(kind);
            var objects = Sample(null, Stream(null, 5, "", Content), Stream(null, 7, "", Attached));
            objects.AddRange(["<</StdCF 9 0 R>>", "<</CFM 10 0 R>>"]);
            byte[] pdf = Pdf(p, defaults, objects, string.Format(filters, p.StdCF));
            // With any password and with none, in either mode: what the file is protected with comes before the password.
            foreach (string password in new[] { "", "nope", User, Owner })
            {
                AssertNotSupported(() => PdfDocument.Open(pdf, password), names);
                AssertNotSupported(() => PdfDocument.Open(pdf, new PdfOpenOptions { Password = password, Strict = true }), names);
            }
        }
    }

    [Theory]
    [InlineData("AES-128", "/Filter /Crypt /DecodeParms <</Name /Nope>>", "<</StdCF {0}>>", "'Nope'")]
    [InlineData("AES-256", "/Filter [/Crypt /FlateDecode] /DecodeParms [<</Name /Odd>>]", "<</StdCF {0} /Odd <</CFM /AESV9>>>>", "'AESV9'")]
    [InlineData("AES-128", "/Filter /Crypt /DecodeParms <</Name /Theirs>>", "<</StdCF {0} /Theirs <</CFM /None>>>>", "'Theirs'")]
    [InlineData("AES-256", "/Filter /Crypt /DecodeParms <</Name /Bare>>", "<</StdCF {0} /Bare <<>>>>", "'Bare'")]
    // /Crypt where it cannot be applied: after another filter, and twice.
    [InlineData("AES-128", "/Filter [/FlateDecode /Crypt] /DecodeParms [null <</Name /StdCF>>]", "<</StdCF {0}>>", "/Crypt")]
    [InlineData("AES-256", "/Filter [/Crypt /Crypt]", "<</StdCF {0}>>", "/Crypt")]
    // AES asked for by one stream of a file whose key is 40 bits long, which AES cannot take.
    [InlineData("RC4-40", "/Filter /Crypt /DecodeParms <</Name /Aes>>", "<</StdCF {0} /Aes <</CFM /AESV2>>>>", "40 bits")]
    public static void AStreamWhoseOwnCryptFilterCannotBeAppliedIsRefusedWhenItIsRead(string kind, string entries, string filters, string names)
    {
        var p = kind == "RC4-40" ? Version4(aes: false, keyBytes: 5) : Kind(kind);
        var objects = Sample(p, Stream(p, 5, entries, Content), Stream(p, 7, "", Attached));
        byte[] pdf = Pdf(p, Everything, objects, string.Format(filters, p.StdCF));

        foreach (var doc in Opened(pdf))
        {
            // The file opens, and everything else in it is read. The stream is refused when it is asked for, each
            // time it is asked for, and so is saving, which reads every object: no noise is written anywhere.
            Assert.Equal(Title, doc.Info.Title);
            Assert.Equal(Attached, Attachment(doc).Decode());
            for (int time = 0; time < 2; time++)
                AssertNotSupported(() => doc.Pages[0].Dictionary.Get("Contents"), "object 5");
            AssertNotSupported(() => doc.Pages[0].Dictionary.Get("Contents"), names);
            AssertNotSupported(() => doc.ToArray(), names);
            AssertNotSupported(() => new PdfDocument().ImportPages(doc), names);
            Assert.Empty(doc.Warnings);
        }
    }

    [Fact]
    public static void AnAttachmentThatGoesByAesInAFileWhoseKeyIsTooShortForItIsRefusedWhenItIsRead()
    {
        // /EFF names AES, and the key of the file is 40 bits long. The pages are read; the attachment is refused.
        var p = Version4(aes: false, keyBytes: 5);
        var objects = Sample(p, Stream(p, 5, "", Content), Stream(p, 7, "", Attached));
        byte[] pdf = Pdf(p, Everything + " /EFF /Aes", objects, $"<</StdCF {p.StdCF} /Aes <</CFM /AESV2>>>>");

        foreach (var doc in Opened(pdf))
        {
            Assert.Equal(Content, ContentStream(doc).Decode());
            AssertNotSupported(() => Attachment(doc), "40 bits");
            // Saved with its protection, the attachment would go by the filter of the other streams (NUXPDF-64).
            Assert.Contains("cannot write back: its attachments go by another crypt filter ('Aes', /EFF)", Assert.Throws<PdfNotSupportedException>(() => doc.ToArray()).Message);
            doc.Security.RemoveEncryption();
            AssertNotSupported(() => doc.ToArray(), "object 7");
        }
    }

    [Theory]
    [InlineData("itself", true)]
    [InlineData("a ring of references", true)]
    [InlineData("150 deep", false)]
    [InlineData("250 deep", true)]
    [InlineData("100,000 entries", false)]
    public static void AHostileListOfCryptFiltersIsDealtWithInTimeAndWithoutMuchMemory(string shape, bool isRefused)
    {
        var p = Version4(aes: true);
        string filters = shape switch
        {
            // The encryption dictionary, which is object 11 here, as its own list of filters.
            "itself" => "11 0 R",
            // Objects 9 and 10 each say that they are the other.
            "a ring of references" => "9 0 R",
            "100,000 entries" => $"<<{string.Concat(Enumerable.Range(0, 100_000).Select(i => $"/F{i} <</CFM /AESV2>>"))} /StdCF {p.StdCF}>>",
            _ => $"<</StdCF {p.StdCF} /Deep {string.Concat(Enumerable.Repeat("<</A ", int.Parse(shape[..3])))}1{string.Concat(Enumerable.Repeat(">>", int.Parse(shape[..3])))}>>",
        };
        var objects = Sample(null, Stream(null, 5, "", Content), Stream(p, 7, "", Attached));
        objects.AddRange(["10 0 R", "9 0 R", $"<<{p.Entries} /CF {filters} {AttachmentsOnly}>>"]);
        byte[] pdf = RawPdf.Build($"/Root 1 0 R /Info 8 0 R /ID [{Id} {Id}] /Encrypt 11 0 R", [.. objects]);
        // Only the attachments are encrypted, which saving cannot write back (NUXPDF-64): each save here is without protection.
        var first = PdfDocument.Open(Pdf(p, AttachmentsOnly, objects), Owner);
        first.Security.RemoveEncryption();
        first.ToArray();   // not timed: the first use of the code

        // The fastest of three goes: other tests run at the same time, and what is asked is what the file costs.
        long fastest = long.MaxValue, allocated = 0, parsing = long.MaxValue;
        Exception? refused = null;
        for (int go = 0; go < 3; go++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            double started = ThreadCpu.Seconds();
            try
            {
                var doc = PdfDocument.Open(pdf, Owner);
                Assert.Equal(Attached, Attachment(doc).Decode());
                doc.Security.RemoveEncryption();
                _ = doc.ToArray();
            }
            catch (Exception e) when (DamagedPdfs.IsDocumented(e)) { refused = e; }
            fastest = Math.Min(fastest, (long)((ThreadCpu.Seconds() - started) * 1000));
            allocated = Math.Max(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
            // What the bytes of the list cost to read wherever they stand in a file, on this machine at this moment.
            started = ThreadCpu.Seconds();
            try { new NuxPdf.IO.PdfParser(Encoding.Latin1.GetBytes(filters), null, 0).ParseObject(); } catch (PdfFormatException) { }
            parsing = Math.Min(parsing, (long)((ThreadCpu.Seconds() - started) * 1000));
        }

        // A second. The 100,000 entries take a good part of that to read once, and more while other tests run, so
        // for them it is ten times what reading the list alone takes at this moment: they are read when the file
        // is opened, and once more when it is read through for its attachments. What is allocated does not
        // depend on the machine: reading them twice takes about 140 MB.
        Assert.True(allocated < 256L * 1024 * 1024, $"{shape}: {allocated:N0} bytes were allocated");
        // What cannot lead to a filter, or cannot be read at all, is refused. What only looks hostile is read.
        Assert.Equal(isRefused, refused != null);
        TestSupport.InTime(fastest < Math.Max(1000, 10 * parsing), $"{shape}: {fastest} ms, and {parsing} ms to read the list alone");
    }

    // ---- many files through the same steps ------------------------------------------------------------------

    [Fact]
    public static void DamagedCopiesOfTheseFilesOnlyThrowDocumentedExceptions()
    {
        // The damage and the steps of ReadingTests.DamagedFilesOnlyThrowDocumentedExceptions, on the files of this
        // class: each copy is opened, read, changed, copied, saved and opened again, in the default mode and in
        // strict mode. An exception that is not documented is not caught by that.
        const int Cases = 420;
        var files = Samples().ToArray();
        foreach (var (name, pdf) in files)
        {
            // Variant 2 saves without protection. With it kept, a file whose protection cannot be written back is refused.
            var whole = DamagedPdfs.Exercise(pdf, Owner, strict: true, variant: 2);
            True(whole.Refused is null && whole.Reopened, $"{name}: the file as it was written comes through: {whole.Refused?.Message}");
            var kept = DamagedPdfs.Exercise(pdf, Owner, strict: true, variant: 3);
            True(CannotBeWrittenBack(pdf) ? kept.Refused is PdfNotSupportedException { Message: var m } && m.Contains("cannot write back") : kept.Refused is null && kept.Reopened,
                $"{name}: the file as it was written is saved with its protection, or refused: {kept.Refused?.Message}");
        }
        int read = 0, refused = 0;
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, Cases, index =>
        {
            // Each case has its own generator, so a case is the same file whatever the others did.
            var rng = new Random(20261213 + index * 7919);
            var (name, original) = files[index % files.Length];
            byte[] data = DamagedPdfs.Damage(original, rng);
            if (rng.Next(4) == 0) data = DamagedPdfs.Damage(data, rng);
            int variant = rng.Next(4);
            try
            {
                var lenient = DamagedPdfs.Exercise(data, Owner, strict: false, variant);
                var strict = DamagedPdfs.Exercise(data, Owner, strict: true, variant);
                if (lenient.Refused is null) Interlocked.Increment(ref read); else Interlocked.Increment(ref refused);
                if (DamagedPdfs.Disagreement(lenient, strict) is { } disagreement) failures.Add($"case {index} ({name}): {disagreement}");
            }
            catch (Exception e) { failures.Add($"case {index} ({name}): {e}"); }
        });
        True(failures.IsEmpty, $"{failures.Count} of {Cases} damaged files met an exception that is not documented, or were treated differently by the two modes. The first:\n{failures.OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault()}");
        True(read > 100 && refused > 50, $"both outcomes occur (read {read}, refused {refused})");
    }

    [Fact]
    public static void AnotherReaderReadsThePagesOfTheseFiles()
    {
        // The files are written by this class, so a mistake in how it protects a file could be matched by the same
        // mistake in NuxPdf. Another reader has to open them with either password too, and to refuse a wrong one.
        // Apache PDFBox 3.0.8 decrypts by /StmF and /StrF whatever a stream names, so it checks the files without
        // /Crypt. pdftotext (Xpdf 4.06) refuses a file whose /StmF is Identity, and takes any /Crypt for Identity.
        // Neither applies /EFF or a filter that a stream names: for those the standard is the only check there is.
        bool pdfBox = IndependentReader.Name == IndependentReader.PdfBox;
        int read = 0;
        foreach (var (_, pdf) in Samples())
        {
            string file = Encoding.Latin1.GetString(pdf);
            if (pdfBox ? file.Contains("/Crypt") : file.Contains("/StmF /Identity")) continue;
            foreach (string password in new[] { User, Owner })
                Assert.Equal("Readable page text", IndependentReader.TextOf(pdf, password));
            Assert.Throws<IndependentReaderException>(() => IndependentReader.TextOf(pdf, "nope"));
            read++;
        }
        Assert.Equal(pdfBox ? 4 : 2, read);
    }

    // ---- nothing changed for files that are protected the usual way --------------------------------------------

    /// <summary>A digest of everything a document holds, as it was read: names, numbers, the bytes of strings and the data of streams.</summary>
    private static string Digest(PdfDocument doc)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        void Walk(PdfObject o)
        {
            switch (o)
            {
                case PdfRef to: if (seen.Add(to.Value)) Walk(to.Value); break;
                case PdfStream stream: hash.AppendData(stream.RawData.Span); Walk(stream.Dictionary); break;
                case PdfDictionary d:
                    foreach (var (key, value) in d.Entries.OrderBy(entry => entry.Key, StringComparer.Ordinal)) { hash.AppendData(Encoding.UTF8.GetBytes(key)); Walk(value); }
                    break;
                case PdfArray list: foreach (var item in list.Items) Walk(item); break;
                case PdfString text: hash.AppendData(text.Bytes); break;
                default: hash.AppendData(Encoding.UTF8.GetBytes(o is PdfName name ? name.Value : o is PdfNumber number ? number.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : o.GetType().Name)); break;
            }
        }
        Walk(doc.Trailer);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    [Theory]
    [InlineData("enc-rc4.pdf", "B4F23342B606DC7C00611031BE3557B47B6239FEAA411E658D2823E1C367673A")]
    [InlineData("enc-aes128.pdf", "6342E4577A63A74ADAEC13260D2D80710744DA9DEC1C684ECB19179280997393")]
    [InlineData("enc-aes256.pdf", "70798D540396CFE9B4D2E32AC4D25420C04698DF995F6DD72742E1D8ECE0612E")]
    [InlineData("enc-aes256-edge-checks.pdf", "D1C622082081498E55A2642AEB0C4677681B84D5671BC6C729E96EF86C9236FE")]
    [InlineData("enc-aes256-edge-keys.pdf", "08E3FEA03F09C7467EB3B28FB9864C569DD5AF12111FB4FBACBDAF415D47E97F")]
    public static void AFileProtectedTheUsualWayIsReadAsItWasBefore(string asset, string digest)
    {
        // The digests were taken with the library as it was before this change (origin/main at 7222b47). Saving
        // is not pinned here: ProtectionKeptTests has what is written for a protected file (NUXPDF-64).
        foreach (string password in new[] { User, Owner })
            foreach (var doc in Opened(File.ReadAllBytes(Asset(asset)), password))
            {
                string read = Digest(doc);
                Assert.True(digest == read, $"{asset}, opened with the password '{password}', is read as {read}");
                Assert.Empty(doc.Warnings);
            }
    }
}

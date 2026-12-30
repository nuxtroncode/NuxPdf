using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Signing;
using Xunit;
using static SignedFiles;
using static TestSupport;

/// <summary>NUXPDF-255. Files that are made to keep a server busy, or to fill its memory, while it checks them. Anybody can send one, and anybody can sign one.</summary>
public static class PdfSignatureCheckerHostileTests
{
    private const PdfSignatureChanges All = PdfSignatureChanges.Signatures | PdfSignatureChanges.Proofs | PdfSignatureChanges.Fields | PdfSignatureChanges.Comments | PdfSignatureChanges.Properties;

    /// <summary>Checks a file on a thread with little stack, and holds it to a time that is far more than it takes, and to an amount of memory.</summary>
    private static PdfSignatureReport Within(byte[] file, string what, int seconds = 30, long megabytes = 1000)
    {
        PdfSignatureReport? report = null;
        Exception? thrown = null;
        long taken = 0;
        var clock = Stopwatch.StartNew();
        var thread = new Thread(() =>
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            try { report = new PdfSignatureChecker([Root]) { AcceptUnknownRevocation = true, AcceptedChanges = All }.Check(file); }
            catch (Exception e) { thrown = e; }
            taken = GC.GetAllocatedBytesForCurrentThread() - before;
        }, 512 * 1024);
        thread.Start();
        True(thread.Join(TimeSpan.FromSeconds(seconds)), $"{what}: it is not done after {seconds} seconds");
        True(thrown is null, $"{what}: {thrown}");
        TestContext.Current.TestOutputHelper?.WriteLine($"{what}: {file.Length:N0} bytes, {clock.ElapsedMilliseconds} ms, {taken >> 20} MB: {string.Join(" | ", report!.Problems.Take(2))}");
        True(taken >> 20 <= megabytes, $"{what}: it took {taken >> 20} MB");
        return report!;
    }

    private static void Refused(byte[] file, string what, string reason = "", long megabytes = 1000)
    {
        var report = Within(file, what, megabytes: megabytes);
        True(report.Problems.Any(problem => problem.Contains(reason, StringComparison.Ordinal)), $"{what}: \"{reason}\" is not among: {string.Join(" | ", report.Problems)}");
    }

    /// <summary>The contract with more objects that its catalog leads to, signed, and then saved again with others.</summary>
    private static byte[] Compared((int, string)[] signed, (int, string)[] later)
    {
        int size = signed.Concat(later).Max(one => one.Item1) + 1;
        byte[] file = Saved(Unsigned(), [(Catalog, Contract()[0][..^2] + " /More 100 0 R>>"), .. signed], size: size);
        file = ByHand(file, new Wanted(Anna), [(AnnaField, FieldOfAnna())]);
        return Saved(file, later, size: size);
    }

    [Fact]
    public static void VeryManySignaturesAreNotChecked()
    {
        byte[] file = Unsigned();
        string fields = string.Join(' ', Enumerable.Range(0, 65).Select(i => $"{200 + i} 0 R"));
        var many = Enumerable.Range(0, 65).Select(i => (200 + i, $"<</FT /Sig /T (s{i}) /V {300 + i} 0 R>>")).Concat(Enumerable.Range(0, 65).Select(i => (300 + i, "<</Type /Sig /SubFilter /ETSI.CAdES.detached /ByteRange [0 1 2 3] /Contents <00>>>")));
        var report = Within(Saved(file, [(Catalog, Contract()[0].Replace("9 0 R]", $"9 0 R {fields}]")), .. many], size: 1000), "65 signatures");
        Assert.Contains("64 at most", Assert.Single(report.Problems));
        Assert.Empty(report.Signatures);
    }

    [Fact]
    public static void AsManySignaturesAsAreCheckedDoNotTakeLong()
    {
        // The first one is compared with a document that was saved 63 times since, and so on.
        byte[] file = Unsigned();
        for (int i = 0; i < 64; i++) file = new PdfSigner(Anna).Sign(file);
        var report = Within(file, "64 signatures");
        Equal("64 ", report.Signatures.Count + " " + string.Join(" | ", report.Problems));
    }

    /// <summary>An honest file: a long document that many have signed, one after the other. All of it is looked through, and nothing is given up.</summary>
    [Fact]
    public static void ALongDocumentWithManySignaturesHasNoProblem()
    {
        const int Count = 1000, Signed = 50;
        string[] pages = [.. Enumerable.Range(3, Count).Select(_ => "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>>>>")];
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Kids [{string.Join(' ', Enumerable.Range(3, Count).Select(i => i + " 0 R"))}] /Count {Count}>>", .. pages]);
        for (int i = 0; i < Signed; i++) file = new PdfSigner(i % 2 == 0 ? Anna : Ben) { FieldName = "s" + i }.Sign(file);
        var report = Within(file, "many signatures");
        Equal(Signed, report.Signatures.Count, "signatures");
        True(report.Problems.Count == 0, string.Join(" | ", report.Problems.Take(3)));
    }

    [Fact]
    public static void LongPropertiesAreNotReadForEverySignatureWithoutEnd()
    {
        // What a save says of the document is compared for each signature. Here it is as long as is read, and different only at its end.
        static string Packet(int end) => RawPdf.Stream("/Type /Metadata /Subtype /XML", Encoding.ASCII.GetBytes("<a>" + string.Concat(Enumerable.Repeat("<b/>", 249_000)) + end + "</a>"));
        byte[] file = Saved(Unsigned(), [(Catalog, Contract()[0][..^2] + " /Metadata 50 0 R>>"), (50, Packet(1))]);
        for (int i = 0; i < 64; i++) file = new PdfSigner(Anna).Sign(file);
        Refused(Saved(file, [(50, Packet(2))], size: 500), "long properties and 64 signatures", "more to compare", megabytes: 1500);
    }

    [Fact]
    public static void RingsOfDifferentLengthsDoNotFillTheMemory()
    {
        // Compared step by step, two rings of 5,000 and 5,001 objects give 25 million pairs before they have all been met.
        (int, string)[] Ring(int length) => [.. Enumerable.Range(0, length).Select(i => (100 + i, $"<</Next {100 + (i + 1) % length} 0 R>>"))];
        Refused(Compared(Ring(5000), Ring(5001)), "two rings", "more to compare", megabytes: 400);
        // Each of many signatures is compared with what the file shows now.
        byte[] file = Compared(Ring(5000), []);
        for (int i = 0; i < 12; i++) file = new PdfSigner(Anna).Sign(file);
        Refused(Saved(file, Ring(5001), size: 5200), "two rings and 13 signatures", "more to compare", megabytes: 1000);
    }

    [Fact]
    public static void ALargeObjectIsNotComparedOverAndOver()
    {
        // Each entry of the catalog leads to the large object, and then to something that is different: nothing of what was met on that way is kept.
        const int Entries = 5000;
        string catalog = Contract()[0][..^2] + string.Concat(Enumerable.Range(0, Entries).Select(i => $" /A{i} {200 + i} 0 R")) + ">>";
        (int, string)[] Different(int now) => [.. Enumerable.Range(0, Entries).Select(i => (200 + i, $"<</Z {now} /Large 101 0 R>>"))];
        byte[] file = Saved(Unsigned(), [(Catalog, catalog), (101, RawPdf.Stream("", new byte[20_000_000])), .. Different(1)], size: 6000);
        file = ByHand(file, new Wanted(Anna), [(AnnaField, FieldOfAnna())]);
        Refused(Saved(file, Different(2), size: 6000), "a large object", "more to compare");
    }

    [Fact]
    public static void DeepObjectsAreCompared()
    {
        string deep = string.Concat(Enumerable.Repeat("[", 90)) + string.Concat(Enumerable.Repeat("]", 90));
        (int, string)[] chain = [.. Enumerable.Range(0, 50_000).Select(i => (100 + i, i == 49_999 ? deep : $"<</Next {101 + i} 0 R>>"))];
        var report = Within(Compared(chain, [(50_099, deep.Replace("[]", "[1]"))]), "a chain of 50,000 objects");
        Assert.Contains("/More", string.Join(' ', report.Problems));
    }

    [Fact]
    public static void AMessageWithVeryManyCertificatesIsRefused()
    {
        // All with one name, so that each could have issued each. They are looked through for a way to a root.
        byte[] With(int count) => ByHand(Unsigned(), new Wanted(Anna) { Value = content =>
        {
            var message = new SignedCms(new ContentInfo(content), true);
            using var mine = Named();
            var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, mine) { IncludeOption = X509IncludeOption.EndCertOnly };
            for (int i = 0; i < count; i++) signer.Certificates.Add(X509CertificateLoader.LoadCertificate(Named().RawData));
            signer.SignedAttributes.Add(Names(mine));
            message.ComputeSignature(signer);
            return message.Encode();
        } }, [(AnnaField, FieldOfAnna())], room: 100_000);
        Refused(With(90), "91 certificates with one name", "does not lead to a root");
        Refused(With(110), "111 certificates", "damaged");

        static X509Certificate2 Named()
        {
            var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=Same", key, HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            using var signs = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            return request.Create(new X500DistinguishedName("CN=Same"), X509SignatureGenerator.CreateForECDsa(signs), DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(9), RandomNumberGenerator.GetBytes(8)).CopyWithPrivateKey(key);
        }
    }

    [Fact]
    public static void AMessageThatIsNestedVeryDeepOrSaysAWrongLengthIsRefused()
    {
        byte[] deep = [.. Enumerable.Repeat<byte[]>([0x30, 0x80], 40_000).SelectMany(one => one), .. new byte[80_000]];
        foreach (var (what, value) in new (string, byte[])[] { ("deep", deep), ("a length of 2 GB", [0x30, 0x84, 0x7F, 0xFF, 0xFF, 0xFF, 1]), ("a length of 126 bytes", [0x30, 0xFE, 1, 1]), ("no end", [0x30, 0x80, 1]) })
            Refused(ByHand(Unsigned(), new Wanted(Anna) { Value = _ => value }, [(AnnaField, FieldOfAnna())], room: 400_000), what, "damaged");
    }

    [Fact]
    public static void ATableOrAStreamThatUnpacksToFarMoreIsRefused()
    {
        // Added after the signature: a cross-reference stream of 300 MB of zeros, packed in 300,000 bytes.
        using var packed = new MemoryStream();
        using (var zip = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.SmallestSize))
            for (int i = 0; i < 300; i++) zip.Write(new byte[1_000_000]);
        byte[] file = ByAnna();
        long before = new PdfReader(file).LastTableAt;
        string table = $"\n71 0 obj\n{RawPdf.Stream($"/Type /XRef /Size 80000000 /W [1 2 1] /Root 1 0 R /Info 13 0 R /Filter /FlateDecode /Prev {before}", packed.ToArray())}\nendobj\nstartxref\n{file.Length + 1}\n%%EOF\n";
        Assert.NotEmpty(Within([.. file, .. Encoding.Latin1.GetBytes(table)], "a table of 300 MB", megabytes: 1500).Problems);
    }

    // ---- a little that unpacks to very much ----

    private const string Twice = "/Filter [/FlateDecode /FlateDecode] ";

    /// <summary>Data that begins as given and goes on with one byte for 250 MB, packed twice: a thousand bytes or so. One stream of a file may unpack to that much.</summary>
    private static byte[] Much(string begin = "", byte with = (byte)' ', string end = "", int megabytes = 250)
    {
        byte[] part = new byte[1_000_000], data = Encoding.Latin1.GetBytes(begin);
        part.AsSpan().Fill(with);
        using var once = new MemoryStream();
        using (var zip = new System.IO.Compression.ZLibStream(once, System.IO.Compression.CompressionLevel.SmallestSize))
        {
            zip.Write(data);
            for (int i = 0; i < megabytes; i++) zip.Write(part);
            zip.Write(Encoding.Latin1.GetBytes(end));
        }
        using var twice = new MemoryStream();
        using (var zip = new System.IO.Compression.ZLibStream(twice, System.IO.Compression.CompressionLevel.SmallestSize)) zip.Write(once.ToArray());
        return twice.ToArray();
    }

    private static string Proofs(byte[] file, string certificates) => $"{CatalogOf(file)[..^2]} /DSS <</Certs [{certificates}]>>>>";

    [Fact]
    public static void CertificatesInTheFileAreNotUnpackedWithoutEnd()
    {
        // By somebody whom no root vouches for, so that an issuer is looked for in the whole file.
        byte[] file = ByHand(Unsigned(), new Wanted(Stranger), [(AnnaField, FieldOfAnna())]);
        string much = RawPdf.Stream(Twice, Much(with: 0));
        Refused(Saved(file, [(Catalog, Proofs(file, string.Concat(Enumerable.Repeat("50 0 R ", 100)))), (50, much)]), "one certificate of 250 MB, named 100 times", "does not lead to a root", megabytes: 60);
        Refused(Saved(file, [(Catalog, Proofs(file, string.Concat(Enumerable.Range(100, 100).Select(i => i + " 0 R ")))), .. Enumerable.Range(100, 100).Select(i => (i, much))], size: 300), "100 certificates of 250 MB", "does not lead to a root", megabytes: 60);
    }

    [Fact]
    public static void PackedObjectsOfASaveAreNotUnpackedWithoutEnd()
    {
        // Each lists no object, and nothing in the file leads to any of them.
        byte[] file = ByAnna();
        string much = RawPdf.Stream(Twice + "/Type /ObjStm /N 0 /First 0", Much());
        Refused(Saved(file, [.. Enumerable.Range(100, 30).Select(i => (i, much))], size: 200), "30 packed objects of 250 MB", "", megabytes: 400);
        // Each by itself is less than what is unpacked at most.
        much = RawPdf.Stream(Twice + "/Type /ObjStm /N 0 /First 0", Much(megabytes: 15));
        Refused(Saved(file, [.. Enumerable.Range(100, 30).Select(i => (i, much))], size: 200), "30 packed objects of 15 MB", "unpacks to more than NuxPdf looks through", megabytes: 150);
    }

    [Fact]
    public static void ATableOfVeryManyRowsIsNotKept()
    {
        byte[] file = ByAnna();
        string table = $"\n71 0 obj\n{RawPdf.Stream($"/Type /XRef /Size 250000000 /W [1 0 0] /Index [0 250000000] /Root 1 0 R /Info 13 0 R {Twice}/Prev {new PdfReader(file).LastTableAt}", Much(with: 0))}\nendobj\nstartxref\n{file.Length + 1}\n%%EOF\n";
        Refused([.. file, .. Encoding.Latin1.GetBytes(table)], "a table of 250 million rows", "", megabytes: 1500);
    }

    [Fact]
    public static void TheDrawingsOfTimeStampsAreNotUnpackedWithoutEnd()
    {
        // Whether a time stamp shows something is looked up in its drawing. All of these have the same one, and it is empty as far as anybody looks.
        byte[] file = ByAnna();
        const int Many = 60;
        string fields = string.Concat(Enumerable.Range(100, Many).Select(i => i + " 0 R "));
        var stamps = Enumerable.Range(100, Many).Select(i => (i, $"<</Type /Annot /Subtype /Widget /FT /Sig /T (s{i}) /Rect [0 0 0 0] /P 3 0 R /AP <</N 50 0 R>> /V <</Type /DocTimeStamp /SubFilter /ETSI.RFC3161>>>>"));
        byte[] later = Saved(file, [(Catalog, CatalogOf(file).Replace("9 0 R]", $"9 0 R {fields}]")), (50, RawPdf.Stream(Twice + "/Type /XObject /Subtype /Form /BBox [0 0 1 1]", Much())), .. stamps], size: 300);
        Refused(later, "60 time stamps with one drawing of 250 MB", "", megabytes: 400);
    }

    [Fact]
    public static void ADocumentThatUnpacksToVeryMuchIsNotReadAgainForEverySignature()
    {
        // The document has its catalog in a packed object of 250 MB. For each signature the document is read as it was then.
        string catalog = Contract()[0].Replace("9 0 R]", "9 0 R " + string.Concat(Enumerable.Range(16, 12).Select(i => i + " 0 R ")) + "]");
        byte[] plain = Unsigned();
        string pack = $"\n56 0 obj\n{RawPdf.Stream($"{Twice}/Type /ObjStm /N 1 /First 4", Much("1 0 " + catalog))}\nendobj\n";
        int at = plain.Length + pack.Length;
        byte[] rows = [2, 0, 0, 0, 56, 0, 0, 1, .. Place(plain.Length + 1), 0, 0, 1, .. Place(at), 0, 0];
        string table = $"57 0 obj\n{RawPdf.Stream($"/Type /XRef /Size 60 /W [1 4 2] /Index [1 1 56 2] /Root 1 0 R /Info 13 0 R /Prev {new PdfReader(plain).LastTableAt}", rows)}\nendobj\nstartxref\n{at}\n%%EOF\n";
        byte[] file = [.. plain, .. Encoding.Latin1.GetBytes(pack + table)];
        for (int i = 0; i < 12; i++) file = ByHand(file, new Wanted(Anna), [(16 + i, FieldOfAnna(30 + i).Replace("(anna)", $"(s{i})"))], number: 30 + i, room: 4000);
        Refused(file, "12 signatures", "takes far more than its size accounts for", megabytes: 3500);

        static byte[] Place(int at) => [(byte)(at >> 24), (byte)(at >> 16), (byte)(at >> 8), (byte)at];
    }
}

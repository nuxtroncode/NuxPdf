using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Objects;
using NuxPdf.Signing;
using System.Formats.Asn1;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-192. The signatures of certificates: what is in them, that Apache PDFBox with Bouncy Castle finds them valid, that nothing
/// wrong is taken for a signature, and that no wrong file is given out. Where a signature goes in a file and what
/// forbids it is in PreparedSignatureTests.
/// </summary>
public static class PdfSignerTests
{
    private static readonly string[] Keys = ["RSA 2048", "RSA 3072", "P-256", "P-384", "P-521"];

    private static byte[] Document(Action<PdfDocument>? change = null)
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString("An agreement", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        change?.Invoke(doc);
        return doc.ToArray();
    }

    private static PdfDictionary Signature(byte[] file, int at = 0) =>
        ((PdfDictionary)new PdfReader(file).Trailer.GetDict("Root")!.GetDict("AcroForm")!.GetArray("Fields")![at].Resolve()).GetDict("V")!;

    /// <summary>The message in a signature, and what it is for, by the byte range that the file states.</summary>
    private static (byte[] Message, byte[] Content) Parts(byte[] file, int at = 0)
    {
        var signature = Signature(file, at);
        var range = signature.GetArray("ByteRange")!;
        byte[] value = ((PdfString)signature.Get("Contents")!).Bytes;
        AsnDecoder.ReadEncodedValue(value, AsnEncodingRules.DER, out _, out _, out int length);
        return (value[..length], [.. file.AsSpan(0, (int)range.Number(1)), .. file.AsSpan((int)range.Number(2), (int)range.Number(3))]);
    }

    private static SignedCms Checked(byte[] file, int at = 0)
    {
        var (message, content) = Parts(file, at);
        var signed = new SignedCms(new ContentInfo(content), detached: true);
        signed.Decode(message);
        signed.CheckSignature(verifySignatureOnly: true);
        return signed;
    }

    [Fact]
    public static async Task EveryKindOfKeySignsInTheProgramAndOutsideOfIt()
    {
        byte[] file = Document();
        var signed = new List<(byte[], string)>();
        foreach (string key in Keys)
        {
            var certificate = TestCertificates.Of("Anna Example", key);
            signed.Add((TestOutput.Record(new PdfSigner(certificate).Sign(file)), ""));
            foreach (var form in key[0] == 'R' ? new[] { DSASignatureFormat.IeeeP1363FixedFieldConcatenation } : [DSASignatureFormat.IeeeP1363FixedFieldConcatenation, DSASignatureFormat.Rfc3279DerSequence])
            {
                int asked = 0, length = 0;
                var outside = new PdfSigner(TestCertificates.PublicPart(certificate), async (hash, cancel) =>
                {
                    await Task.Yield();
                    asked++;
                    length = hash.Length;
                    return TestCertificates.SignHash(certificate, hash.Span, form);
                });
                byte[] one = await outside.SignAsync(file, TestContext.Current.CancellationToken);
                Equal(1, asked, key + ": times the key was asked");
                Equal(key switch { "P-384" => 48, "P-521" => 64, _ => 32 }, length, key + ": bytes of the hash");
                Checked(one);
                signed.Add((one, ""));
            }
        }
        foreach (string found in SignatureReader.Read([.. signed])) Equal("valid whole", found);
    }

    /// <summary>ETSI EN 319 142-1, table 1 in clause 6.3, for the level B-B.</summary>
    [Fact]
    public static void TheMessageIsWhatPadesAsksFor()
    {
        var root = TestCertificates.Request("Root", "P-256");
        root.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var issuer = root.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(60));
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Anna Example", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var bare = request.Create(issuer.SubjectName, X509SignatureGenerator.CreateForECDsa(issuer.GetECDsaPrivateKey()!), DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), [1, 2, 3]);
        using var certificate = bare.CopyWithPrivateKey(key);
        var signer = new PdfSigner(certificate) { Reason = "I agree", Location = "Dublin" };
        signer.OtherCertificates.Add(TestCertificates.PublicPart(issuer));
        signer.OtherCertificates.Add(TestCertificates.PublicPart(issuer));       // twice, and that of the signer: each goes in once
        signer.OtherCertificates.Add(TestCertificates.PublicPart(certificate));
        byte[] file = signer.Sign(Document());
        var message = Checked(file);
        Equal("CN=Anna Example, CN=Root", string.Join(", ", message.Certificates.Select(one => one.Subject).Order()));
        var by = message.SignerInfos[0];
        Equal("2.16.840.1.101.3.4.2.1", by.DigestAlgorithm.Value);
        var attributes = by.SignedAttributes.Cast<CryptographicAttributeObject>().Select(attribute => attribute.Oid.Value).Order(StringComparer.Ordinal).ToList();
        // The kind of content, the hash, and which certificate signed; no time, which stands in the file.
        Equal("1.2.840.113549.1.9.16.2.47, 1.2.840.113549.1.9.3, 1.2.840.113549.1.9.4", string.Join(", ", attributes));
        byte[] which = by.SignedAttributes.Cast<CryptographicAttributeObject>().Single(attribute => attribute.Oid.Value == "1.2.840.113549.1.9.16.2.47").Values[0].RawData;
        True(which.AsSpan().IndexOf(SHA256.HashData(certificate.RawData)) > 0, "the hash of the certificate is signed");
        Equal("ETSI.CAdES.detached", Signature(file).GetName("SubFilter"));
        Equal("Anna Example", ((PdfString)Signature(file).Get("Name")!).ToText());
    }

    [Fact]
    public static void ASecondSignatureLeavesTheFirstValid()
    {
        foreach (string password in new[] { "", "user" })
        {
            byte[] file = Document(doc => { if (password.Length > 0) doc.Security.Encrypt(password, "owner"); });
            byte[] first = new PdfSigner(TestCertificates.Of("Anna Example", "RSA 2048")) { Password = password, Box = new PdfSignatureBox(0, new PdfRect(50, 100, 200, 60)), Reason = "I agree" }.Sign(file);
            byte[] second = new PdfSigner(TestCertificates.Of("Ben Example")) { Password = password, Box = new PdfSignatureBox(0, new PdfRect(300, 100, 200, 60)) }.Sign(first);
            if (password.Length == 0) TestOutput.Record(second);
            True(first.AsSpan().StartsWith(file) && second.AsSpan().StartsWith(first), "the bytes before");
            if (password.Length == 0) { Checked(second, 0); Checked(second, 1); }
            Equal("valid whole | valid part, valid whole", string.Join(" | ", SignatureReader.Read((first, password), (second, password))));
        }
    }

    /// <summary>
    /// NUXPDF-327. Files that 1.0.0-rc.1 protected have their catalog in an encrypted object stream, and Adobe Reader calls them damaged. Nothing in the catalog
    /// changes with these signatures, and it is written again by itself. The one that certifies, which allows signatures and no other change, stays valid.
    /// </summary>
    [Theory]
    [InlineData("packed-catalog.pdf", "valid whole", "valid part, valid whole")]
    [InlineData("packed-catalog-certified.pdf", "valid part, valid whole", "valid part, valid part, valid whole")]
    public static void SigningTakesThePackedCatalogOfAProtectedFileOutOfItsObjectStream(string asset, string afterOne, string afterTwo)
    {
        byte[] file = File.ReadAllBytes(Asset(Path.Combine("signed", asset)));
        PdfReader Read(byte[] pdf) => new(pdf, "owner", new PdfWarningLog(strict: true));
        int root = ((PdfRef)Read(file).Trailer["Root"]!).Number;
        True(Read(file).IsPacked(root), "the catalog is packed");
        bool certified = asset.Contains("certified");
        byte[] once = new PdfSigner(TestCertificates.Of("Ben Example")) { Password = "owner", FieldName = "ben" }.Sign(file);
        byte[] twice = new PdfSigner(TestCertificates.Of("Carl Example")) { Password = "owner", FieldName = "carl" }.Sign(once);
        foreach (byte[] signed in new[] { once, twice })
        {
            True(signed.AsSpan().StartsWith(file) && !Read(signed).IsPacked(root), "the bytes before, and the catalog by itself");
            Assert.Empty(PdfOutput.PackedOnTheWayToTheCatalog(Read(signed)));
            var report = new PdfSignatureChecker([]) { AcceptUnknownRevocation = true, Password = "owner" }.Check(signed);
            Equal(signed == once ? (certified ? 2 : 1) : (certified ? 3 : 2), report.Signatures.Count, "signatures:");
            True(report.Signatures.All(one => one is { FitsTheBytes: PdfFinding.Yes, ChangesPermitted: PdfFinding.Yes } && (one.Changes & ~PdfSignatureChanges.Signatures) == 0), string.Join(" | ", report.Problems));
        }
        True(Read(twice).Places.Single(place => place.Number == root).At < once.Length, "it is not written a second time");
        Equal(afterOne + " | " + afterTwo, string.Join(" | ", SignatureReader.Read((once, "owner"), (twice, "owner"))));
    }

    [Fact]
    public static void WhatIsSignedAndThenSavedIsNoLongerValid()
    {
        byte[] signed = new PdfSigner(TestCertificates.Of("Anna Example")).Sign(Document());
        var doc = PdfDocument.Open(signed);
        byte[] saved = doc.ToArray();
        Equal(PdfWarningKind.SignatureBroken, Assert.Single(doc.Warnings).Kind);
        // The signature is still in the file, and says of itself that it is for the bytes of another.
        var range = Signature(saved).GetArray("ByteRange")!;
        True((int)range.Number(2) + (int)range.Number(3) == signed.Length && saved.Length != signed.Length, "what it is for");
    }

    [Fact]
    public static void EveryChangedByteIsNoticed()
    {
        byte[] signed = new PdfSigner(TestCertificates.Of("Anna Example")).Sign(Document());
        var range = Signature(signed).GetArray("ByteRange")!;
        int first = (int)range.Number(1), second = (int)range.Number(2);
        var (message, content) = Parts(signed);
        var random = new Random(192);
        for (int i = 0; i < 60; i++)
        {
            byte[] changed = (byte[])content.Clone();
            changed[random.Next(changed.Length)] ^= (byte)(1 << random.Next(8));
            var one = new SignedCms(new ContentInfo(changed), detached: true);
            one.Decode(message);
            Assert.ThrowsAny<CryptographicException>(() => one.CheckSignature(true));
        }
        Equal(signed.Length, content.Length + second - first, "all but the value is signed");
    }

    // ---- certificates that do not sign ---------------------------------------------------------------------------

    [Fact]
    public static void AKeyThatIsNotSafeOrNotKnownIsRefused()
    {
        void Refused(string says, X509Certificate2 certificate)
        {
            Assert.Contains(says, Assert.Throws<ArgumentException>(() => new PdfSigner(certificate)).Message);
            Assert.Contains(says, Assert.Throws<ArgumentException>(() => new PdfSigner(certificate, (_, _) => Task.FromResult(Array.Empty<byte>()))).Message);
        }
        Refused("1024 bits", TestCertificates.New("Weak", "RSA 1024"));
        // Of the length of P-256, and another curve. Not every system has it.
        X509Certificate2? other = null;
        try { other = TestCertificates.New("Other", "secp256k1"); } catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException) { }
        if (other is not null) Refused("another elliptic curve", other);
        Assert.Contains("no private key", Assert.Throws<ArgumentException>(() => new PdfSigner(TestCertificates.PublicPart(TestCertificates.Of("Anna Example")))).Message);
        Assert.Throws<ArgumentNullException>(() => new PdfSigner(null!));
        Assert.Throws<ArgumentNullException>(() => new PdfSigner(TestCertificates.Of("Anna Example"), null!));
    }

    [Fact]
    public static void ACertificateThatIsNotValidTodayOrNotForSigningIsRefused()
    {
        byte[] file = Document();
        string Refused(X509Certificate2 certificate) => Assert.Throws<InvalidOperationException>(() => new PdfSigner(certificate).Sign(file)).Message;
        Assert.Contains("and not now", Refused(TestCertificates.New("Old", fromDay: -10, toDay: -1)));
        Assert.Contains("and not now", Refused(TestCertificates.New("New", fromDay: 1, toDay: 10)));
        Assert.Contains("something else than signing", Refused(TestCertificates.New("Mail", "RSA 2048", use: X509KeyUsageFlags.KeyEncipherment)));
        new PdfSigner(TestCertificates.New("Any", use: null)).Sign(file);
        new PdfSigner(TestCertificates.New("Documents", use: X509KeyUsageFlags.NonRepudiation)).Sign(file);
    }

    [Fact]
    public static void AnImpossiblePathIsNamedByItsParameter()
    {
        var signer = new PdfSigner(TestCertificates.Of("Anna Example", "P-256"));
        Assert.Equal("path", Assert.Throws<ArgumentException>(() => signer.Sign("a\0.pdf", "b.pdf")).ParamName);
        Assert.Equal("signedPath", Assert.Throws<ArgumentException>(() => signer.Sign("a.pdf", "b\0.pdf")).ParamName);
    }

    // ---- keys outside of the program -------------------------------------------------------------------------------

    [Fact]
    public static async Task WhatIsNoSignatureOfTheHashByTheKeyIsRefused()
    {
        byte[] file = Document();
        foreach (string key in new[] { "RSA 2048", "P-256" })
        {
            var mine = TestCertificates.Of("Anna Example", key);
            var another = TestCertificates.Of("Ben Example", key);
            async Task Refused(string says, Func<byte[], byte[]> sign)
            {
                var signer = new PdfSigner(TestCertificates.PublicPart(mine), (hash, _) => Task.FromResult(sign(hash.ToArray())));
                Assert.Contains(says, (await Assert.ThrowsAsync<InvalidOperationException>(() => signer.SignAsync(file, TestContext.Current.CancellationToken))).Message);
            }
            const string No = "not the signature of the hash";
            await Refused("returned null", _ => null!);
            var noTask = new PdfSigner(TestCertificates.PublicPart(mine), (_, _) => null!);
            Assert.Contains("returned null", (await Assert.ThrowsAsync<InvalidOperationException>(() => noTask.SignAsync(file, TestContext.Current.CancellationToken))).Message);
            await Refused(No, _ => []);
            await Refused(No, hash => hash);
            await Refused(No, hash => TestCertificates.SignHash(another, hash));
            await Refused(No, hash => TestCertificates.SignHash(mine, SHA256.HashData(hash)));          // hashed once more
            await Refused(No, hash => TestCertificates.SignHash(mine, hash)[1..]);
            if (key[0] == 'R') await Refused("PKCS #1 v1.5", hash => TestCertificates.SignHash(mine, hash, padding: RSASignaturePadding.Pss));
            else await Refused(No, hash => TestCertificates.SignHash(mine, hash, DSASignatureFormat.Rfc3279DerSequence)[..^1]);
        }
    }

    [Fact]
    public static async Task AKeyOutsideIsWaitedForAndNeverBlocks()
    {
        byte[] file = Document();
        var mine = TestCertificates.Of("Anna Example");
        var signer = new PdfSigner(TestCertificates.PublicPart(mine), (hash, _) => Task.FromResult(TestCertificates.SignHash(mine, hash.Span)));
        Assert.Contains("SignAsync", Assert.Throws<InvalidOperationException>(() => signer.Sign(file)).Message);

        using var cancelled = new CancellationTokenSource();
        CancellationToken given = default;
        var waits = new PdfSigner(TestCertificates.PublicPart(mine), async (_, cancel) => { given = cancel; cancelled.Cancel(); await Task.Delay(Timeout.Infinite, cancel); return []; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waits.SignAsync(file, cancelled.Token));
        Equal(cancelled.Token, given);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PdfSigner(mine).SignAsync(file, cancelled.Token));
        bool called = false;
        var late = new PdfSigner(TestCertificates.PublicPart(mine), (hash, _) => { called = true; return Task.FromResult(TestCertificates.SignHash(mine, hash.Span)); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => late.SignAsync(file, cancelled.Token));
        True(!called, "the key is not asked where the work was cancelled before");

        // A function that does not look at the token: what it returns is not used either.
        using var during = new CancellationTokenSource();
        var deaf = new PdfSigner(TestCertificates.PublicPart(mine), (hash, _) => { during.Cancel(); return Task.FromResult(TestCertificates.SignHash(mine, hash.Span)); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => deaf.SignAsync(file, during.Token));

        // What the service throws comes through as it is, and a function that changes the hash it was given changes nothing.
        var fails = new PdfSigner(TestCertificates.PublicPart(mine), (_, _) => throw new HttpRequestException("no answer"));
        await Assert.ThrowsAsync<HttpRequestException>(() => fails.SignAsync(file, TestContext.Current.CancellationToken));
        var meddles = new PdfSigner(TestCertificates.PublicPart(mine), (hash, _) =>
        {
            byte[] made = TestCertificates.SignHash(mine, hash.Span);
            System.Runtime.InteropServices.MemoryMarshal.AsMemory(hash).Span.Clear();
            return Task.FromResult(made);
        });
        Checked(await meddles.SignAsync(file, TestContext.Current.CancellationToken));
    }

    [Fact]
    public static async Task WhatChangesWhileTheKeyIsWaitedForIsNotSigned()
    {
        byte[] file = Document();
        var mine = TestCertificates.Of("Anna Example");
        PdfSigner signer = null!;
        signer = new PdfSigner(TestCertificates.PublicPart(mine), (hash, _) =>
        {
            signer.Reason = "Another";
            signer.OtherCertificates.Add(TestCertificates.PublicPart(TestCertificates.Of("Ben Example")));
            return Task.FromResult(TestCertificates.SignHash(mine, hash.Span));
        })
        { Reason = "I agree" };
        byte[] signed = await signer.SignAsync(file, TestContext.Current.CancellationToken);
        Equal("I agree", ((PdfString)Signature(signed).Get("Reason")!).ToText());
        Equal(1, Checked(signed).Certificates.Count, "certificates:");
        // The array itself: the file that was checked is not the one that was given.
        var changes = new PdfSigner(TestCertificates.PublicPart(mine), (hash, _) => { file[^10] ^= 1; return Task.FromResult(TestCertificates.SignHash(mine, hash.Span)); });
        Assert.Contains("changed meanwhile. No file was made.", (await Assert.ThrowsAsync<InvalidOperationException>(() => changes.SignAsync(file, TestContext.Current.CancellationToken))).Message);
    }

    // ---- the check before the file is given out ------------------------------------------------------------------------

    [Fact]
    public static void AMessageThatIsNotRightDoesNotPass()
    {
        var mine = TestCertificates.Of("Anna Example");
        var message = new SignatureMessage(mine, []);
        byte[] content = [1, 2, 3], right = message.Make(content);
        message.Verify(content, [.. right, 0, 0, 0]);
        True(right.Length < message.Room, "the room is enough");
        Assert.ThrowsAny<CryptographicException>(() => message.Verify([1, 2, 4], right));
        Assert.Contains("follows", Assert.ThrowsAny<CryptographicException>(() => message.Verify(content, [.. right, 0, 1])).Message);
        Assert.Contains("not signed by the certificate", Assert.ThrowsAny<CryptographicException>(() => message.Verify(content, new SignatureMessage(TestCertificates.Of("Ben Example"), []).Make(content))).Message);
        Assert.ThrowsAny<Exception>(() => message.Verify(content, [0, 0, 0]));
    }

    [Fact]
    public static void TheRoomIsEnoughForManyCertificatesAndLongNames()
    {
        var signer = new PdfSigner(TestCertificates.New(new string('N', 3000), "RSA 4096"));
        for (int i = 0; i < 12; i++) signer.OtherCertificates.Add(TestCertificates.PublicPart(TestCertificates.New("Between " + i)));
        Equal(13, Checked(signer.Sign(Document())).Certificates.Count, "certificates:");
    }

    // ---- files -------------------------------------------------------------------------------------------------------------

    [Fact]
    public static void AFileIsWrittenWholeOrNotAtAll()
    {
        string folder = Directory.CreateTempSubdirectory("nuxpdf-sign-").FullName;
        try
        {
            string from = Path.Combine(folder, "a.pdf"), to = Path.Combine(folder, "b.pdf");
            byte[] file = Document();
            File.WriteAllBytes(from, file);
            File.WriteAllBytes(to, [1, 2, 3]);
            var signer = new PdfSigner(TestCertificates.Of("Anna Example"));
            Assert.Throws<InvalidOperationException>(() => new PdfSigner(TestCertificates.Of("Anna Example")) { Box = new PdfSignatureBox(5, new PdfRect(0, 0, 9, 9)) }.Sign(from, to));
            Equal(3, File.ReadAllBytes(to).Length, "bytes of the file that was there, after a refusal:");
            signer.Sign(from, to);
            Checked(File.ReadAllBytes(to));
            True(File.ReadAllBytes(from).AsSpan().SequenceEqual(file), "the first file is as it was");
            signer.Sign(to, to);
            Checked(File.ReadAllBytes(to), 1);
            Equal(2, Directory.GetFiles(folder).Length, "files in the folder:");
            Assert.Throws<ArgumentException>(() => signer.Sign("", to));
            Assert.Throws<FileNotFoundException>(() => signer.Sign(Path.Combine(folder, "none.pdf"), to));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public static void TheSettingsReachTheFile()
    {
        var signer = new PdfSigner(TestCertificates.Of("Anna Example"))
        {
            FieldName = "tenant", Reason = "I agree", Location = "Köln",
            Box = new PdfSignatureBox(1, new PdfRect(20, 30, 100, 40)) { Draw = (graphics, size) => graphics.DrawRectangle(null, PdfColor.Black, 0, 0, size.Width, size.Height) },
        };
        byte[] signed = signer.Sign(Document(doc => doc.AddPage()));
        var doc = PdfDocument.Open(signed, new PdfOpenOptions { Strict = true });
        Equal("0 1", string.Join(" ", doc.Pages.Select(page => page.Dictionary.GetArray("Annots")?.Count ?? 0)));
        var signature = Signature(signed);
        Equal("I agree, Köln", ((PdfString)signature.Get("Reason")!).ToText() + ", " + ((PdfString)signature.Get("Location")!).ToText());
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfSignatureBox(-1, new PdfRect(0, 0, 9, 9)));
        Assert.Throws<ArgumentNullException>(() => signer.Sign(null!));
        Assert.Throws<ArgumentNullException>(() => { _ = signer.SignAsync(null!, TestContext.Current.CancellationToken); });
    }

    /// <summary>NuxPdf refers to no package beside its fonts; what signs has one more, from Microsoft.</summary>
    [Fact]
    public static void AFileOfACertificateWithTheKeyOfAnotherIsRefused()
    {
        foreach (string key in new[] { "RSA 2048", "P-256" })
        {
            var signer = new PdfSigner(TestCertificates.WithTheKeyOf(TestCertificates.Of("Anna Example", key), TestCertificates.Of("Ben Example", key)));
            string says = Assert.Throws<InvalidOperationException>(() => signer.Sign(Document())).Message;
            Assert.Contains("private key that came with the certificate is not the one that belongs to it", says);
        }
    }

    /// <summary>
    /// A form with a field for Ben, who locks the note when he signs, and a second note. Anna has certified it at a level, as other programs
    /// do: NuxPdf makes no certification. Without a level nobody has signed it.
    /// </summary>
    private static byte[] FormForBen(int level)
    {
        const string Text = "/Type /Annot /Subtype /Widget /FT /Tx /F 4 /P 3 0 R /DA (/F 12 Tf 0 g)";
        string value = $"<</Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached /Reference [<</Type /SigRef /TransformMethod /DocMDP /TransformParams <</Type /TransformParams /V /1.2 /P {level}>>>>] /ByteRange [0 AAAAAAAA BBBBBBBB CCCCCCCC] /Contents <{new string('0', 8000)}>>>";
        byte[] file = RawPdf.Build("/Root 1 0 R", $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R 5 0 R 6 0 R 7 0 R] /DR <</Font <</F 8 0 R>>>>{(level > 0 ? " /SigFlags 3" : "")}>>{(level > 0 ? " /Perms <</DocMDP 9 0 R>>" : "")}>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources <</Font <</F 8 0 R>>>> /Annots [4 0 R 5 0 R 6 0 R 7 0 R]>>",
            $"<</Type /Annot /Subtype /Widget /FT /Sig /T (anna) /F 132 /P 3 0 R /Rect [0 0 0 0]{(level > 0 ? " /V 9 0 R" : "")}>>",
            "<</Type /Annot /Subtype /Widget /FT /Sig /T (ben) /F 4 /P 3 0 R /Rect [72 520 282 580] /Lock <</Type /SigFieldLock /Action /Include /Fields [(note)]>>>>",
            $"<<{Text} /T (note) /Rect [120 650 400 672]>>", $"<<{Text} /T (other) /Rect [120 620 400 642]>>", "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", level > 0 ? value : "null");
        if (level == 0) return file;
        string written = Encoding.Latin1.GetString(file);
        int from = written.IndexOf("/Contents <", StringComparison.Ordinal) + 10, to = written.IndexOf('>', from) + 1;
        file = Encoding.Latin1.GetBytes(written.Replace("AAAAAAAA", $"{from,-8}").Replace("BBBBBBBB", $"{to,-8}").Replace("CCCCCCCC", $"{file.Length - to,-8}"));
        var message = new SignedCms(new ContentInfo([.. file[..from], .. file[to..]]), detached: true);
        message.ComputeSignature(new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, TestCertificates.Of("Anna Example")) { DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1"), IncludeOption = X509IncludeOption.EndCertOnly });
        Encoding.ASCII.GetBytes(Convert.ToHexString(message.Encode())).CopyTo(file, from + 1);
        return file;
    }

    /// <summary>The fields that a signature locks become read-only with it, and the certification of the file stays valid for programs that share no code with NuxPdf.</summary>
    [Fact]
    public static void WhatASignatureLocksIsReadOnlyAndTheCertificationStaysValid()
    {
        var protectedForm = PdfDocument.Open(FormForBen(0));
        protectedForm.Security.Encrypt("user", "owner");
        var files = new List<(byte[], string)>();
        foreach (var (file, password) in new[] { (FormForBen(2), ""), (FormForBen(3), ""), (FormForBen(0), ""), (protectedForm.ToArray(), "owner") })
        {
            byte[] signed = new PdfSigner(TestCertificates.Of("Ben Example")) { FieldName = "ben", Password = password }.Sign(file);
            if (password.Length == 0) TestOutput.Record(signed);
            True(signed.AsSpan().StartsWith(file), "the bytes before");
            var form = PdfDocument.Open(signed, new PdfOpenOptions { Password = password }).Form;
            Equal("note:True other:False", string.Join(' ', form.Fields.Where(field => field.Type == PdfFieldType.Text).Select(field => $"{field.Name}:{field.IsReadOnly}")));
            files.Add((signed, password));
        }
        Equal("valid part, valid whole | valid part, valid whole | valid whole | valid whole", string.Join(" | ", SignatureReader.Read([.. files])));
    }

    [Fact]
    public static void AnotherVersionOfNuxPdfIsNamed()
    {
        string both = SameVersion.WhatIsWrong("1.2.4", "1.2.3")!;
        Assert.Contains("NuxPdf 1.2.4 and NuxPdf.Signing 1.2.3", both);
        Assert.Null(SameVersion.WhatIsWrong("1.2.3", "1.2.3"));
        // Nothing is known where a program was trimmed, and then nothing is said.
        Assert.Null(SameVersion.WhatIsWrong(null, "1.2.3"));
        string version = SameVersion.Of(typeof(PdfDocument).Assembly)!;
        True(version.Length > 0 && !version.Contains('+'), version);
        Equal(version, SameVersion.Of(typeof(PdfSigner).Assembly));
        // The package with another version written into it, beside the NuxPdf of the tests: neither way to make a signer gives one.
        byte[] package = File.ReadAllBytes(typeof(PdfSigner).Assembly.Location), written = Encoding.UTF8.GetBytes(version);
        int at = 0, found = 0;
        for (; package.AsSpan(at).IndexOf(written) is >= 0 and var next; at += next + written.Length, found++) package[at + next + written.Length - 1] = (byte)'~';
        True(found > 0, "the version is in the package");
        var other = new AssemblyLoadContext("another version", isCollectible: true);
        try
        {
            var signer = other.LoadFromStream(new MemoryStream(package)).GetType(typeof(PdfSigner).FullName!)!;
            var constructors = signer.GetConstructors();
            Equal(2, constructors.Length);
            foreach (var constructor in constructors)
            {
                Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> never = (_, _) => throw new InvalidOperationException("not asked");
                object[] given = [TestCertificates.Of("Anna Example", "P-256"), never];
                var refused = Assert.IsType<InvalidOperationException>(Assert.Throws<TargetInvocationException>(() => constructor.Invoke(given[..constructor.GetParameters().Length])).InnerException);
                Assert.Contains("They work only in the same version", refused.Message);
            }
        }
        finally { other.Unload(); }
    }

    [Fact]
    public static void NuxPdfItselfDoesNotReferToThePackageThatSigns()
    {
        string[] References(Type type) => [.. type.Assembly.GetReferencedAssemblies().Select(name => name.Name!)];
        Assert.DoesNotContain("System.Security.Cryptography.Pkcs", References(typeof(PdfDocument)));
        Assert.Contains("System.Security.Cryptography.Pkcs", References(typeof(PdfSigner)));
    }
}

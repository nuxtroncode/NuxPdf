using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using NuxPdf.Signing;
using Xunit;
using static SignedFiles;
using static TestSupport;

/// <summary>NUXPDF-255. What honest files of other programs have that ours do not, each made here by hand, and beside each what somebody could make of it who wants to deceive.</summary>
public static class PdfSignatureCheckerOtherProgramsTests
{
    private const string Sha1 = "1.3.14.3.2.26", Sha256 = "2.16.840.1.101.3.4.2.1", TimeStamp = "1.2.840.113549.1.9.16.2.14";

    private static PdfSignatureReport Check(byte[] file, X509Certificate2? clock = null, params X509Certificate2[] roots)
    {
        var checker = new PdfSignatureChecker(roots.Length > 0 ? [.. roots] : [Root]) { AcceptUnknownRevocation = true };
        if (clock is not null) checker.TimestampRoots.Add(clock);
        return checker.Check(file);
    }

    private static string Told(IEnumerable<string> words) => string.Join(" | ", words);

    private static PdfSignatureReport Good(byte[] file, string what, X509Certificate2? clock = null, params X509Certificate2[] roots)
    {
        var report = Check(file, clock, roots);
        True(report.Problems.Count == 0, $"{what}: {Told(report.Problems)}");
        True(report.Signatures.All(one => one is { FitsTheBytes: PdfFinding.Yes, Trusted: PdfFinding.Yes, StrongAlgorithms: PdfFinding.Yes, ChangesPermitted: PdfFinding.Yes }), what + ": every fact is yes");
        return report;
    }

    private static PdfSignatureReport Bad(PdfSignatureReport report, string what, string reason)
    {
        True(report.Problems.Any(problem => problem.Contains(reason, StringComparison.Ordinal)), $"{what}: \"{reason}\" is not among: {Told(report.Problems)}");
        return report;
    }

    private static byte[] By(Wanted wanted) => ByHand(Unsigned(), wanted, [(AnnaField, FieldOfAnna())]);

    // ---- a wrong label ----

    private static readonly X509Certificate2 WithRsa = Issued("Rosa Example", "RSA 2048");

    private static byte[] Changed(byte[] message, byte[] old, byte[] now)
    {
        int at = message.AsSpan().LastIndexOf(old);
        True(at > 0 && old.Length == now.Length, "the part of the message is there");
        byte[] copy = [.. message];
        now.CopyTo(copy, at);
        return copy;
    }

    /// <summary>Writes "RSA with a hash" where the message says RSA. The last one in the message is that of the signature.</summary>
    private static byte[] Labelled(byte[] message, byte label = 5) => Changed(message, [6, 9, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 1, 1, 1], [6, 9, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 1, 1, label]);

    private static BigInteger Number(byte[] bytes) => new(bytes, isUnsigned: true, isBigEndian: true);

    /// <summary>Any value in place of the hash with its padding, as only who has the key can make it.</summary>
    private static byte[] Signed(byte[] padded)
    {
        var key = WithRsa.GetRSAPrivateKey()!.ExportParameters(true);
        byte[] bytes = BigInteger.ModPow(Number(padded), Number(key.D!), Number(key.Modulus!)).ToByteArray(isUnsigned: true, isBigEndian: true);
        return [.. new byte[256 - bytes.Length], .. bytes];
    }

    /// <summary>The hash with its padding: 00 01 FF ... FF 00 and the text that names the hash.</summary>
    private static byte[] Padded(byte[] named) => [0, 1, .. Enumerable.Repeat((byte)0xFF, 253 - named.Length), 0, .. named];

    private static byte[] Named(string oid, byte[] hash, bool nothing = true)
    {
        var made = new AsnWriter(AsnEncodingRules.DER);
        using (made.PushSequence())
        {
            using (made.PushSequence())
            {
                made.WriteObjectIdentifier(oid);
                if (nothing) made.WriteNull();
            }
            made.WriteOctetString(hash);
        }
        return made.Encode();
    }

    /// <summary>The attributes that are signed, as they are hashed.</summary>
    private static byte[] Attributes(byte[] message)
    {
        var all = new AsnReader(message, AsnEncodingRules.BER).ReadSequence();
        all.ReadObjectIdentifier();
        var data = all.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0)).ReadSequence();
        for (int i = 0; i < 4; i++) data.ReadEncodedValue();
        var signer = data.ReadSetOf().ReadSequence();
        for (int i = 0; i < 3; i++) signer.ReadEncodedValue();
        byte[] signed = signer.ReadEncodedValue().ToArray();
        signed[0] = 0x31;
        return signed;
    }

    private static byte[] Relabelled(Func<byte[], byte[]>? padded = null, string hash = Sha256, byte label = 5) => By(new Wanted(WithRsa)
    {
        Hash = hash,
        Value = content =>
        {
            byte[] message = Message(content, new Wanted(WithRsa) { Hash = hash });
            if (padded is not null)
            {
                var read = new SignedCms();
                read.Decode(message);
                message = Changed(message, read.SignerInfos[0].GetSignature(), Signed(padded(Attributes(message))));
            }
            return Labelled(message, label);
        },
    });

    [Fact]
    public static void AStrongSignatureThatIsLabelledSha1IsCheckedWithTheHashItIsMadeWith()
    {
        foreach (var (oid, name) in new[] { (Sha256, "SHA256"), ("2.16.840.1.101.3.4.2.2", "SHA384"), ("2.16.840.1.101.3.4.2.3", "SHA512") })
        {
            var report = Good(Relabelled(hash: oid), name);
            Assert.Contains("names SHA-1 as its algorithm, and that is wrong: it is made with " + name, Assert.Single(report.Notes));
        }
        Assert.Empty(Good(By(new Wanted(WithRsa)), "with the right label").Notes);
        // The helper of this test makes the same as .NET does.
        Good(Relabelled(signed => Padded(Named(Sha256, SHA256.HashData(signed)))), "made here");
    }

    [Fact]
    public static void AWrongLabelHelpsNobodyWhoForges()
    {
        const string Refused = "names SHA-1 and another hash at once";
        void No(byte[] file, string what, string reason = Refused) => Equal(PdfFinding.No, Bad(Check(file), what, reason).Signatures[0].FitsTheBytes, what);

        No(Relabelled(signed => Padded(Named(Sha1, SHA1.HashData(signed)))), "really made with SHA-1");
        No(Relabelled(signed => Padded(Named("2.16.840.1.101.3.4.2.2", SHA384.HashData(signed)))), "made with SHA-384, where the message says SHA-256");
        No(Relabelled(signed => Padded(Named(Sha256, SHA256.HashData([.. signed, 0])))), "the hash of something else");
        foreach (var (what, wrong) in NearlyRight()) No(Relabelled(wrong), what);

        // The bytes of the file, and an older hash that names them.
        byte[] good = Relabelled(), changed = [.. good];
        changed[good.AsSpan().IndexOf("100 euros"u8)] = (byte)'9';
        No(changed, "a changed byte", "they were changed afterwards");
        var old = Check(Relabelled(signed => Padded(Named(Sha256, SHA256.HashData(signed))), Sha1));
        Equal(PdfFinding.No, Bad(old, "SHA-1 for the bytes of the file, and SHA-256 for the signature", "was not made with the key").Signatures[0].FitsTheBytes);
        var weak = Check(Relabelled(hash: Sha1)).Signatures[0];
        True(weak is { FitsTheBytes: PdfFinding.Yes, StrongAlgorithms: PdfFinding.No }, "SHA-1 throughout is what it was: it fits, and is weak");

        // Without attributes that are signed, nothing says which hash was meant for the bytes. Another wrong label is none that a program is known for.
        No(By(new Wanted(WithRsa) { Value = content => Labelled(Message(content, new Wanted(WithRsa) { Signer = _ => { } })) }), "no attributes", "was not made with the key");
        No(Relabelled(label: 12), "labelled SHA-384", "was not made with the key");
        // The label of somebody else's signature, and the key of another certificate with the same name.
        using var other = Issued("Rosa Example", "RSA 2048");
        No(By(new Wanted(WithRsa) { Value = content => Labelled(Changed(Message(content, new Wanted(WithRsa)), SignatureOf(Message(content, new Wanted(WithRsa))), other.GetRSAPrivateKey()!.SignData(content, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))) }), "by another key");
    }

    private static byte[] SignatureOf(byte[] message)
    {
        var read = new SignedCms();
        read.Decode(message);
        return read.SignerInfos[0].GetSignature();
    }

    /// <summary>Values that a check that is not strict takes for a right one, and that can be made without the key where its exponent is small.</summary>
    private static IEnumerable<(string What, Func<byte[], byte[]> Make)> NearlyRight()
    {
        byte[] Right(byte[] signed) => Padded(Named(Sha256, SHA256.HashData(signed)));
        Func<byte[], byte[]> With(int at, byte value) => signed =>
        {
            byte[] all = Right(signed);
            all[at] = value;
            return all;
        };
        yield return ("something behind the hash", signed => [0, 1, .. Enumerable.Repeat((byte)0xFF, 8), 0, .. Named(Sha256, SHA256.HashData(signed)), .. new byte[194]]);
        yield return ("something behind the hash, at the full length of the padding", signed => [.. Right(signed)[..2], .. Right(signed)[3..], 0]);
        yield return ("something in the padding", With(100, 0xFE));
        yield return ("the padding for encryption", With(1, 2));
        yield return ("the padding begins with another byte", With(0, 0x01));
        yield return ("no end of the padding", With(204, 0xFF));
        yield return ("nothing is said where NULL has to stand", signed => Padded(Named(Sha256, SHA256.HashData(signed), nothing: false)));
        yield return ("something in place of NULL", signed =>
        {
            byte[] all = Right(signed);
            all[^36] = 4;
            return all;
        });
        yield return ("the hash alone", signed => Padded(SHA256.HashData(signed)));
    }

    /// <summary>.NET is strict on this system. The second look does not hang on that.</summary>
    [Fact]
    public static void TheFormOfTheHashIsHeldToEveryByte()
    {
        byte[] signed = [1, 2, 3], right = Padded(Named(Sha256, SHA256.HashData(signed)));
        True(MessageCheck.NamesExactly(HashAlgorithmName.SHA256, Signed(right), WithRsa), "the right one");
        True(!MessageCheck.NamesExactly(HashAlgorithmName.SHA384, Signed(right), WithRsa), "another hash");
        True(!MessageCheck.NamesExactly(HashAlgorithmName.SHA256, Signed(right)[1..], WithRsa), "too short");
        True(!MessageCheck.NamesExactly(HashAlgorithmName.SHA256, [0, .. Signed(right)], WithRsa), "too long");
        True(!MessageCheck.NamesExactly(HashAlgorithmName.SHA256, new byte[256], WithRsa), "zero");
        True(!MessageCheck.NamesExactly(HashAlgorithmName.SHA256, Signed(right), Anna), "a key of another kind");
        foreach (var (what, make) in NearlyRight()) True(!MessageCheck.NamesExactly(HashAlgorithmName.SHA256, Signed(make(signed)), WithRsa), what);
        // Each byte but those of the hash itself, which .NET compares. The first one is 0, or the value would be larger than the key allows.
        for (int at = 1; at < 256 - 32; at++)
        {
            byte[] wrong = [.. right];
            wrong[at] ^= 0x10;
            True(!MessageCheck.NamesExactly(HashAlgorithmName.SHA256, Signed(wrong), WithRsa), $"byte {at}");
        }
    }

    // ---- the tree of the pages ----

    [Fact]
    public static void AnUnknownWordInTheTreeOfThePagesChangesNothing()
    {
        byte[] file = ByAnna();
        byte[] Tree(string more, string count = "2", string type = "/Type /Pages ") => Saved(file, [(Pages, $"<<{type}/Kids [3 0 R 14 0 R] /Count {count} {more}>>"), (50, "<</A 1>>"), (51, "(x)")], alsoInTheTable: "");
        PdfSignatureChanges Of(byte[] later) => Check(later).Signatures[0].Changes;
        foreach (string more in new[] { "/MADEBY (2.1.7)", "/MADEBY 7", "/MADEBY <3132> /Other 1.5" })
        {
            byte[] later = Saved(file, [(Pages, $"<</Type /Pages /Kids [3 0 R 14 0 R] /Count 2 {more}>>")]);
            Assert.Contains("saved again", Assert.Single(Good(later, more).Notes));
            Good(new PdfSigner(Ben) { FieldName = "ben" }.Sign(later), more + ", and signed by Ben");
        }
        foreach (string more in new[] { "/MADEBY <</A 1>>", "/MADEBY [1]", "/MADEBY /Name", "/MADEBY true", "/MADEBY 50 0 R", "/MADEBY 51 0 R", "/MADEBY 4 0 R", "/MADEBY (" + new string('x', 101) + ")",
            "/Rotate 90", "/UserUnit 2", "/MediaBox [0 0 9 9]", "/Resources <<>>", "/JS (x)", "/URI (x)", "/Contents (x)", "/MADEBY (1) /Rotate 90" })
            Equal(PdfSignatureChanges.Other, Of(Tree(more)) & PdfSignatureChanges.Other, more);
        Equal(PdfSignatureChanges.Other, Of(Saved(file, [(Pages, "<</Type /Pages /Kids [3 0 R 14 0 R] /Count 1 /MADEBY (1)>>")])), "another count");
        Equal(PdfSignatureChanges.Other, Of(Saved(file, [(Pages, "<</Type /Pages /Kids [14 0 R 3 0 R] /Count 2 /MADEBY (1)>>")])) & PdfSignatureChanges.Other, "another order");
        Equal(PdfSignatureChanges.Other, Of(Saved(file, [(Page, PageBody[..^2] + " /MADEBY (1)>>")])), "in a page");
        Equal(PdfSignatureChanges.Other, Of(Saved(file, [(Catalog, CatalogOf(file)[..^2] + " /MADEBY (1)>>")])), "in the catalog");
    }

    // ---- issuers ----

    private static X509Certificate2 Middle(string name, X509Certificate2 by, int days = 30)
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        return request.Create(by.SubjectName, X509SignatureGenerator.CreateForECDsa(by.GetECDsaPrivateKey()!), DateTimeOffset.UtcNow.AddDays(-900), DateTimeOffset.UtcNow.AddDays(days), RandomNumberGenerator.GetBytes(8)).CopyWithPrivateKey(key);
    }

    private static byte[] AndBen(byte[] file, params X509Certificate2[] with) => ByHand(file, new Wanted(Ben) { Signer = signer =>
    {
        signer.SignedAttributes.Add(Names(Ben));
        foreach (var one in with) signer.Certificates.Add(one);
    } }, [(BenField, BenBody[..^2] + " /V 31 0 R>>")], number: 31);

    private static byte[] AndProofs(byte[] file, params byte[][] certificates) => Saved(file,
        [(Catalog, $"{CatalogOf(file)[..^2]} /DSS <</Certs [{string.Join(' ', certificates.Select((_, i) => $"{100 + i} 0 R"))}]>>>>"), .. certificates.Select((one, i) => (100 + i, RawPdf.Stream("", one)))], size: 101 + certificates.Length);

    [Fact]
    public static void AnIssuerInTheMiddleIsLookedForInTheWholeFile()
    {
        using var middle = Middle("Middle", Root);
        using var carla = Issued("Carla Example", by: middle);
        byte[] file = By(new Wanted(carla));
        const string Missing = "the certificate of the issuer \"Middle\" is neither in the file nor among those";
        Equal(PdfFinding.No, Bad(Check(file), "not there", Missing).Signatures[0].Trusted);
        Good(AndBen(file, middle), "in the message of another signature");
        Good(AndProofs(file, middle.RawData), "in the store of proofs");
        Good(AndProofs(file, "no certificate"u8.ToArray(), Anna.RawData, middle.RawData), "among others that are of no use");
        Good(file, "given by the program", null, Root, middle);
        Equal(PdfFinding.No, Bad(Check(file, null, middle), "the one in the middle, and no root", "does not lead to a root").Signatures[0].Trusted);
    }

    [Fact]
    public static void AnIssuerInTheStoreOfProofsCanBePacked()
    {
        using var middle = Middle("Middle", Root);
        using var carla = Issued("Carla Example", by: middle);
        byte[] file = By(new Wanted(carla));
        byte[] Packed(int times, string more = "")
        {
            byte[] data = middle.RawData;
            for (int i = 0; i < times; i++)
            {
                using var packed = new MemoryStream();
                using (var zip = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Optimal)) zip.Write(data);
                data = packed.ToArray();
            }
            return Saved(file, [(Catalog, CatalogOf(file)[..^2] + " /DSS <</Certs [50 0 R]>>>>"), (50, RawPdf.Stream($"/Filter [{string.Concat(Enumerable.Repeat("/FlateDecode ", times))}]{more}", data))]);
        }
        Good(Packed(1), "packed once");
        Good(Packed(4), "packed four times");
        Bad(Check(Packed(5)), "packed more often than anybody does", "neither in the file");
        Bad(Check(Packed(1, " /F (other.cer)")), "its data is in another file", "neither in the file");
    }

    [Fact]
    public static void ATimeStampWithAnEmptyDrawingShowsNothing()
    {
        using var clock = Issued("Clock", use: TestTimeStampServer.ForTimeStamps);
        var server = new TestTimeStampServer { Certificate = clock };
        PdfSignatureReport With(string entries, string drawing) =>
            Check(Stamped(ByHand(Saved(Unsigned(), [(50, RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9] " + entries, Encoding.ASCII.GetBytes(drawing)))]), new Wanted(Anna), [(AnnaField, FieldOfAnna())]), server, more: " /AP <</N 50 0 R>>"), Root);
        const string Shows = "A time stamp that shows something";
        True(With("", " \n").Problems.Count == 0, Told(With("", " \n").Problems));
        Bad(With("", "0 0 9 9 re f"), "a drawing", Shows);
        Bad(With("", new string(' ', 10_001)), "a long one", Shows);
        Bad(With("/Filter /ASCIIHexDecode", string.Concat(Enumerable.Repeat("20", 4_000)) + "zz>"), "a damaged one", Shows);
        Bad(With("/F (other.pdf)", ""), "one in another file", Shows);
    }

    [Fact]
    public static void AnIssuerFromTheFileIsNeverTrustedForItself()
    {
        void No(byte[] file, string what, string reason) => Equal(PdfFinding.No, Bad(Check(file), what, reason).Signatures[0].Trusted, what);
        // Somebody makes a root and an issuer with the names of the real ones, and puts them all into the file.
        var request = TestCertificates.Request("Test Root", "P-256");
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var falseRoot = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-9), DateTimeOffset.UtcNow.AddYears(9));
        using X509Certificate2 real = Middle("Middle", Root), falseMiddle = Middle("Middle", falseRoot);
        using var carla = Issued("Anna Example", by: falseMiddle);
        byte[] file = By(new Wanted(carla));
        No(AndBen(file, falseMiddle, falseRoot), "a false root in another message", "");
        No(AndProofs(file, falseMiddle.RawData, falseRoot.RawData), "a false root in the store of proofs", "");
        No(AndProofs(file, real.RawData), "the real issuer in the middle, which did not issue it", "");
        No(AndProofs(file, real.RawData, falseMiddle.RawData, falseRoot.RawData, Root.RawData), "all of them", "");
        // Whom the root vouches for, but not as an issuer, vouches for nobody.
        using var friend = Issued("Friend of Ben", by: Ben);
        No(AndBen(By(new Wanted(friend)), Ben), "issued by one who may not", "");
        // What was added cannot take away a way that is there: it is not asked.
        using var honest = Issued("Honest", by: real);
        byte[] complete = By(new Wanted(honest) { Signer = signer => { signer.SignedAttributes.Add(Names(honest)); signer.Certificates.Add(real); } });
        Good(AndProofs(complete, falseMiddle.RawData, falseRoot.RawData), "with its own issuer, and false ones added");
    }

    [Fact]
    public static void AFileFullOfCertificatesIsLookedThroughInShortTime()
    {
        using var middle = Middle("Middle", Root);
        using var carla = Issued("Carla Example", by: middle);
        byte[] file = By(new Wanted(carla));
        byte[][] others = [.. Enumerable.Range(0, 300).Select(_ => { using var one = Middle("Middle", Ben); return one.RawData; })];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // Only the first hundred are looked at.
        Bad(Check(AndProofs(file, [.. others, middle.RawData])), "the right one behind 300 others", "");
        Bad(Check(AndProofs(file, new byte[3_000_000])), "one that is far too long", "neither in the file");
        True(clock.Elapsed < TimeSpan.FromSeconds(60), $"it took {clock.Elapsed}");
    }

    // ---- time stamps ----

    private static byte[] WithStamp(X509Certificate2 by, TestTimeStampServer server, params X509Certificate2[] with) => By(new Wanted(by)
    {
        Value = content =>
        {
            var message = new SignedCms();
            message.Decode(Message(content, new Wanted(by) { Signer = signer =>
            {
                signer.SignedAttributes.Add(Names(by));
                foreach (var one in with) signer.Certificates.Add(one);
            } }));
            message.SignerInfos[0].AddUnsignedAttribute(new AsnEncodedData(new Oid(TimeStamp), Stamp(message.SignerInfos[0].GetSignature(), server)));
            return message.Encode();
        },
    });

    [Fact]
    public static void WhyATimeStampIsNotReliedOnIsSaidApart()
    {
        var then = DateTimeOffset.UtcNow.AddDays(-100);
        using X509Certificate2 clock = Issued("Clock", use: TestTimeStampServer.ForTimeStamps, fromDay: -900), stopped = Issued("Stopped Clock", use: TestTimeStampServer.ForTimeStamps, fromDay: -900, toDay: -20);
        using var old = Issued("Old", fromDay: -900, toDay: -30);
        // Nobody was asked about the time. That is no problem by itself, and is one more word where the time is what is missing.
        var report = Good(WithStamp(Anna, new TestTimeStampServer { Certificate = clock, Time = DateTimeOffset.UtcNow }), "no roots for time stamps");
        Assert.Contains("gave no TimestampRoots", Assert.Single(report.Notes));
        byte[] file = WithStamp(old, new TestTimeStampServer { Certificate = clock, Time = then });
        Bad(Check(file), "run out, and no roots for time stamps", "gave no TimestampRoots");
        Assert.Empty(Good(file, "with them", Root).Notes);
        // The certificate of the server has run out. Whether the time stamp was made before is what nobody can tell now.
        file = WithStamp(old, new TestTimeStampServer { Certificate = stopped, Time = then });
        report = Bad(Check(file, Root), "a server that has run out", "\"Stopped Clock\" of the time stamp server, or one that it leads to, has run out since");
        True(report.Signatures[0] is { ProvenTime: null, Trusted: PdfFinding.Unknown }, "it proves nothing");
        True(!Told(report.Problems).Contains("TimestampRoots", StringComparison.Ordinal), "the roots were given");
        report = Bad(Check(Stamped(By(new Wanted(Anna)), new TestTimeStampServer { Certificate = stopped, Time = then }), Root), "a time stamp for the whole file", "has run out since");
        True(report.Signatures[1] is { ProvenTime: null, Trusted: PdfFinding.Unknown }, "it proves nothing either");
    }

    [Fact]
    public static void TheIssuerOfATimeStampCanStandInTheSignature()
    {
        using var middle = Middle("Clocks", Root);
        using var clock = Issued("Clock", use: TestTimeStampServer.ForTimeStamps, by: middle);
        var server = new TestTimeStampServer { Certificate = clock, Time = DateTimeOffset.UtcNow };
        Bad(Check(WithStamp(Anna, server), Root), "it is nowhere", "the certificate of the issuer \"Clocks\" is neither in the file");
        True(Good(WithStamp(Anna, server, middle), "it is there", Root).Signatures[0].ProvenTime is not null, "the time is proven");
    }

    // ---- words ----

    [Fact]
    public static void ALaterSaveIsToldAlsoWhereItChangesNothing()
    {
        byte[] file = ByAnna(objects => objects[Info - 1] = "<</Title (Contract) /ModDate (D:20260101)>>"), later = Saved(file, [(Info, "<</Title (Contract) /ModDate (D:20260202)>>")]);
        PdfSigner ben = new(Ben) { FieldName = "ben" };
        Assert.Empty(Good(file, "signed").Notes);
        Assert.Empty(Good(ben.Sign(file), "signed twice").Notes);
        string note = Assert.Single(Good(later, "another date").Notes);
        True(note.StartsWith("Signature \"anna\": The file was saved again after it was signed.", StringComparison.Ordinal), note);
        Equal(PdfSignatureChanges.None, Check(later).Signatures[0].Changes);
        // For Ben, who signed after that save, nothing came later.
        Assert.StartsWith("Signature \"anna\"", Assert.Single(Good(ben.Sign(later), "another date, and then Ben").Notes));
        Equal(2, Good(Saved(ben.Sign(file), [(Info, "<</Title (Contract) /ModDate (D:20260202)>>")]), "Ben, and then another date").Notes.Count, "both are told:");
        // Also where the first one certifies that nothing may change.
        Assert.Contains("saved again", Assert.Single(Good(Saved(Certified(1), [(Info, "<</Title (Contract) /ModDate (D:20260202)>>")]), "certified").Notes));
        // What has a name of its own needs no note.
        Assert.Empty(Check(Saved(file, [(Info, "<</Title (Other)>>")])).Notes);
    }

    [Fact]
    public static void WhatIsNotReadIsSaidInWordsThatHelp()
    {
        byte[] file = ByAnna();
        string text = Encoding.Latin1.GetString(file);
        // The rest of a form of a web page.
        byte[] rest = Encoding.Latin1.GetBytes("\r\n-----------------------------7d91a2b3c--\r\n");
        var report = Bad(Check([.. file, .. rest]), "leftovers", $"{rest.Length - 2} bytes that belong to no save stand at the end");
        Equal(PdfSignatureChanges.Other, report.Signatures[0].Changes);
        // The mark at the end.
        byte[] ended = [.. file];
        ended[text.LastIndexOf("%%EOF", StringComparison.Ordinal) + 4] = (byte)'G';
        Equal(PdfFinding.No, Bad(Check(ended), "another end", "its bytes were changed afterwards").Signatures[0].FitsTheBytes);
        // A signature that the report cannot show.
        byte[] damaged = Encoding.Latin1.GetBytes(text.Replace("startxref\n", "startxrxf\n"));
        report = Bad(Check(damaged), "no way to the table", "what looks like a signature (/ByteRange), and none was checked");
        Assert.Empty(report.Signatures);
        byte[] gone = Saved(file, [(AnnaField, "<</Type /Annot /Subtype /Widget /FT /Sig /T (anna) /Rect [20 20 140 60] /P 3 0 R>>")]);
        report = Bad(Check(gone), "taken out", "nothing in the document leads to it");
        Assert.Empty(report.Signatures);
        Assert.Equal("The file has no signature.", Assert.Single(Check(Unsigned()).Problems));
    }
}

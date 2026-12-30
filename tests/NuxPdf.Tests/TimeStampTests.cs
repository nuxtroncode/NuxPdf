using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Layout;
using NuxPdf.Objects;
using NuxPdf.Signing;
using System.Formats.Asn1;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-254. Time stamps in signatures (PAdES B-T), from a server on this computer, and every wrong answer that is refused.</summary>
public static class TimeStampTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static byte[] File()
    {
        var doc = new Document { Title = "Agreement", Language = "en" };
        doc.AddSection().AddParagraph("Anna lets the garden shed to Ben.");
        return doc.Render().ToArray();
    }

    private static SignerInfo SignerOf(byte[] file, int at = 0)
    {
        var signature = ((PdfDictionary)new PdfReader(file).Trailer.GetDict("Root")!.GetDict("AcroForm")!.GetArray("Fields")![at].Resolve()).GetDict("V")!;
        var range = signature.GetArray("ByteRange")!;
        byte[] value = ((PdfString)signature.Get("Contents")!).Bytes;
        AsnDecoder.ReadEncodedValue(value, AsnEncodingRules.DER, out _, out _, out int length);
        var message = new SignedCms(new ContentInfo([.. file.AsSpan(0, (int)range.Number(1)), .. file.AsSpan((int)range.Number(2), (int)range.Number(3))]), detached: true);
        message.Decode(value.AsSpan(0, length));
        message.CheckSignature(verifySignatureOnly: true);
        return message.SignerInfos[0];
    }

    private static Rfc3161TimestampToken StampOf(byte[] file)
    {
        var by = SignerOf(file);
        var held = Assert.Single(by.UnsignedAttributes.Cast<CryptographicAttributeObject>());
        Equal("1.2.840.113549.1.9.16.2.14", held.Oid.Value);
        True(Rfc3161TimestampToken.TryDecode(Assert.Single(held.Values.Cast<AsnEncodedData>()).RawData, out var token, out _), "a time stamp");
        True(token!.VerifySignatureForSignerInfo(by, out _), "it is for this signature");
        return token;
    }

    [Fact]
    public static async Task ASignatureGetsATimeStampOverHttp()
    {
        var clock = new TestTimeStampServer();
        var (address, until) = clock.Listen();
        using (until)
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 100_000 };
            foreach (string key in new[] { "RSA 2048", "P-256", "P-521" })
            {
                var signer = new PdfSigner(TestCertificates.Of("Anna Example", key))
                {
                    Timestamp = async (question, cancel) =>
                    {
                        using var body = new ReadOnlyMemoryContent(question);
                        body.Headers.ContentType = new MediaTypeHeaderValue("application/timestamp-query");
                        using var answer = await http.PostAsync(address, body, cancel);
                        answer.EnsureSuccessStatusCode();
                        return await answer.Content.ReadAsByteArrayAsync(cancel);
                    },
                };
                byte[] file = TestOutput.Record(await signer.SignAsync(File(), Cancel));
                Equal(clock.Time.ToUnixTimeSeconds(), StampOf(file).TokenInfo.Timestamp.ToUnixTimeSeconds(), key);
                Equal("valid whole", SignatureReader.Read((file, ""))[0]);
            }
            Equal(3, clock.Asked);
        }
    }

    [Fact]
    public static async Task WithAKeyElsewhereAndASecondSignatureToo()
    {
        var certificate = TestCertificates.Of("Anna Example");
        var outside = new PdfSigner(TestCertificates.PublicPart(certificate), (hash, _) => Task.FromResult(TestCertificates.SignHash(certificate, hash.Span))) { Timestamp = new TestTimeStampServer().Ask };
        byte[] first = await outside.SignAsync(File(), Cancel);
        byte[] second = await new PdfSigner(TestCertificates.Of("Ben Example")) { Timestamp = new TestTimeStampServer().Ask }.SignAsync(first, Cancel);
        StampOf(first);
        StampOf(second);
        True(second.AsSpan().StartsWith(first), "the bytes before");
        Equal("valid part, valid whole", SignatureReader.Read((second, ""))[0]);
    }

    public static TheoryData<string> Wrong => new(Answers.Keys);

    private static readonly Dictionary<string, Func<ReadOnlyMemory<byte>, byte[]?>> Answers = new()
    {
        ["null"] = _ => null,
        ["empty"] = _ => [],
        ["a page"] = _ => "<html>Not found</html>"u8.ToArray(),
        ["too large"] = question => [.. new TestTimeStampServer().Answer(question), .. new byte[20_000]],
        ["something after it"] = question => [.. new TestTimeStampServer().Answer(question), 0],
        ["cut off"] = question => new TestTimeStampServer().Answer(question)[..^5],
        ["half of it"] = question => new TestTimeStampServer().Answer(question)[..400],
        ["the server refused"] = new TestTimeStampServer { Status = 2 }.Answer,
        ["another hash"] = new TestTimeStampServer { Hash = hash => SHA256.HashData(hash) }.Answer,
        ["another number"] = new TestTimeStampServer { Nonce = _ => new byte[] { 5, 6, 7 } }.Answer,
        ["no number"] = new TestTimeStampServer { Nonce = _ => null }.Answer,
        ["no certificate"] = new TestTimeStampServer { WithCertificate = false }.Answer,
        ["another certificate named"] = new TestTimeStampServer { Named = TestTimeStampServer.CertificateFor() }.Answer,
        ["certificate for something else"] = new TestTimeStampServer { Certificate = TestTimeStampServer.CertificateFor(["1.3.6.1.5.5.7.3.1"]) }.Answer,
        ["certificate without a use"] = new TestTimeStampServer { Certificate = TestTimeStampServer.CertificateFor([]) }.Answer,
        ["use not critical"] = new TestTimeStampServer { Certificate = TestTimeStampServer.CertificateFor(critical: false) }.Answer,
        ["certificate for other uses too"] = new TestTimeStampServer { Certificate = TestTimeStampServer.CertificateFor([TestTimeStampServer.ForTimeStamps, "1.3.6.1.5.5.7.3.1"]) }.Answer,
        ["certificate run out"] = new TestTimeStampServer { Certificate = TestTimeStampServer.CertificateFor(fromDay: -9, toDay: -2) }.Answer,
        ["two hours ahead"] = new TestTimeStampServer { Time = DateTimeOffset.UtcNow.AddHours(2) }.Answer,
        ["ten minutes behind"] = new TestTimeStampServer { Time = DateTimeOffset.UtcNow.AddMinutes(-10) }.Answer,
        ["two hours behind"] = new TestTimeStampServer { Time = DateTimeOffset.UtcNow.AddHours(-2) }.Answer,
        ["weak hash"] = new TestTimeStampServer { Certificate = TestTimeStampServer.CertificateFor(key: "RSA 2048"), Digest = "1.3.14.3.2.26" }.Answer,
        ["weak key"] = new TestTimeStampServer { Certificate = TestTimeStampServer.CertificateFor(key: "RSA 1024") }.Answer,
        ["one bit changed"] = question => { byte[] answer = new TestTimeStampServer().Answer(question); answer[^3] ^= 1; return answer; },
    };

    [Theory, MemberData(nameof(Wrong))]
    public static async Task AWrongAnswerMakesNoFile(string kind)
    {
        var signer = new PdfSigner(TestCertificates.Of("Anna Example")) { Timestamp = (question, _) => Task.FromResult(Answers[kind](question)!) };
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => signer.SignAsync(File(), Cancel));
        True(refused.Message.StartsWith("What came back as the time stamp cannot be used: ", StringComparison.Ordinal), refused.Message);
        // Refused before it is read, and not because of what is in it.
        if (kind == "too large") True(refused.Message.Contains("are not taken"), refused.Message);
    }

    /// <summary>How many signatures of a file have a time stamp that is theirs.</summary>
    internal static int StampsIn(byte[] file) => PdfDocument.Open(file).Form!.Fields.Select((field, at) => (field, at)).Count(one => one.field.Type == PdfFieldType.Signature
        && SignerOf(file, one.at) is var by && by.UnsignedAttributes.Cast<CryptographicAttributeObject>().Single().Values[0] is var held
        && Rfc3161TimestampToken.TryDecode(held.RawData, out var token, out _) && token.VerifySignatureForSignerInfo(by, out _));

    [Fact]
    public static void TheServerSaysThatItRefused()
    {
        var question = new TimeStampAnswer([1, 2, 3]);
        foreach (int status in new[] { 2, 3, 5 })
            True(Assert.Throws<InvalidOperationException>(() => question.Read(new TestTimeStampServer { Status = status }.Answer(question.Question), TestCertificates.Of("Anna Example"), DateTimeOffset.UtcNow))
                .Message.Contains($"refused and gave none (status {status})"), "the state");
        // 1 stands for a time stamp that differs a little from what was asked, and what counts is what it says.
        True(question.Read(new TestTimeStampServer { Status = 1 }.Answer(question.Question), TestCertificates.Of("Anna Example"), DateTimeOffset.UtcNow).Length > 500, "a time stamp");
    }

    /// <summary>The time stamp is checked again in the finished file: one that is missing there, or that of another signature, is refused.</summary>
    [Fact]
    public static async Task TheFinishedFileIsRefusedWithoutItsOwnTimeStamp()
    {
        var anna = TestCertificates.Of("Anna Example", "P-256");
        byte[] content = [1, 2, 3, 4];
        var message = new SignatureMessage(anna, []);
        byte[] plain = message.Make(content);
        byte[] stamped = await message.StampAsync(plain, new TestTimeStampServer().Ask, Cancel);
        message.Verify(content, stamped);
        // Without one: what a file would hold if the time stamp were lost on the way into it.
        Assert.Throws<CryptographicException>(() => message.Verify(content, plain));
        // With that of another signature of the same content by the same certificate. It is not signed with the message, so the message itself still fits.
        var other = new SignatureMessage(anna, []);
        var theirs = new SignedCms();
        theirs.Decode(await other.StampAsync(other.Make(content), new TestTimeStampServer().Ask, Cancel));
        var swapped = new SignedCms();
        swapped.Decode(plain);
        swapped.SignerInfos[0].AddUnsignedAttribute(theirs.SignerInfos[0].UnsignedAttributes[0].Values[0]);
        new SignatureMessage(anna, []).Verify(content, swapped.Encode());
        Assert.Throws<CryptographicException>(() => message.Verify(content, swapped.Encode()));
        // Two of them.
        var twice = new SignedCms();
        twice.Decode(stamped);
        twice.SignerInfos[0].AddUnsignedAttribute(theirs.SignerInfos[0].UnsignedAttributes[0].Values[0]);
        Assert.Throws<CryptographicException>(() => message.Verify(content, twice.Encode()));
    }

    [Fact]
    public static void TheTimeHasToBeOneWhenTheSignersCertificateWasValid()
    {
        var question = new TimeStampAnswer([1, 2, 3]);
        void Read(int minutes, int from, int to)
        {
            using var signer = TestCertificates.Request("Anna Example", "P-256").CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(from), DateTimeOffset.UtcNow.AddMinutes(to));
            question.Read(new TestTimeStampServer { Time = DateTimeOffset.UtcNow.AddMinutes(minutes) }.Answer(question.Question), signer, DateTimeOffset.UtcNow);
        }
        Read(-3, -40, 10);
        Read(30, -40, 40);
        True(Assert.Throws<InvalidOperationException>(() => Read(-3, -1, 10)).Message.Contains("certificate of the signer was not valid"), "before");
        True(Assert.Throws<InvalidOperationException>(() => Read(30, -10, 10)).Message.Contains("certificate of the signer was not valid"), "after");
    }

    /// <summary>An answer comes from outside. Whatever is wrong in it ends in the one exception, and nothing passes that another time or hash stands in.</summary>
    [Fact]
    public static void EveryChangedByteAndEveryCutIsRefusedOrChangesNothing()
    {
        var anna = TestCertificates.Of("Anna Example");
        var question = new TimeStampAnswer([1, 2, 3]);
        var server = new TestTimeStampServer();
        byte[] answer = server.Answer(question.Question);
        int passed = 0;
        for (int at = 0; at < answer.Length; at++)
        {
            byte[] other = (byte[])answer.Clone();
            other[at] ^= (byte)(at % 3 == 0 ? 0x01 : at % 3 == 1 ? 0x80 : 0xFF);
            byte[]? taken = null;
            try { taken = question.Read(other, anna, DateTimeOffset.UtcNow); }
            catch (InvalidOperationException) { }
            if (taken is null) continue;
            passed++;
            True(Rfc3161TimestampToken.TryDecode(taken, out var token, out _), "it can be read");
            Equal(server.Time.ToUnixTimeSeconds(), token!.TokenInfo.Timestamp.ToUnixTimeSeconds(), $"byte {at}");
            True(token.VerifySignatureForData(new byte[] { 1, 2, 3 }, out _), $"byte {at}: it is for the signature");
        }
        True(passed < answer.Length / 20, $"{passed} changes passed");
        for (int length = 0; length < answer.Length; length += 7)
            Assert.Throws<InvalidOperationException>(() => question.Read(answer[..length], anna, DateTimeOffset.UtcNow));
        // Nothing but the first bytes of many things in one another, as deep as the room allows.
        Assert.Throws<InvalidOperationException>(() => question.Read([.. Enumerable.Repeat(new byte[] { 0x30, 0x80 }, 8000).SelectMany(two => two)], anna, DateTimeOffset.UtcNow));
    }

    /// <summary>With the whole chain of large keys, as services send it, there is room.</summary>
    [Fact]
    public static async Task AChainOfLargeCertificatesHasRoom()
    {
        // One key for all: making one takes a second.
        using var key = RSA.Create(4096);
        X509Certificate2 Issuer(int number) => new CertificateRequest("CN=Issuer " + number, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(30));
        var server = new TestTimeStampServer { Certificate = TestTimeStampServer.CertificateFor(key: "RSA 4096"), Chain = [.. Enumerable.Range(0, 5).Select(Issuer)] };
        int length = 0;
        var signer = new PdfSigner(TestCertificates.Of("Anna Example")) { Timestamp = (question, _) => { byte[] answer = server.Answer(question); length = answer.Length; return Task.FromResult(answer); } };
        byte[] file = await signer.SignAsync(File(), Cancel);
        True(length > 7600, $"it is as large as the largest that were seen: {length}");
        StampOf(file);
    }

    [Fact]
    public static async Task AnOldAnswerIsRefused()
    {
        byte[]? old = null;
        var signer = new PdfSigner(TestCertificates.Of("Anna Example", "RSA 2048")) { Timestamp = (question, _) => Task.FromResult(old ??= new TestTimeStampServer().Answer(question)) };
        byte[] file = File();
        await signer.SignAsync(file, Cancel);
        await Assert.ThrowsAsync<InvalidOperationException>(() => signer.SignAsync(file, Cancel));
    }

    [Fact]
    public static async Task ItTakesSignAsyncAndCanBeCancelled()
    {
        var signer = new PdfSigner(TestCertificates.Of("Anna Example")) { Timestamp = async (_, cancel) => { await Task.Delay(Timeout.Infinite, cancel); return []; } };
        True(Assert.Throws<InvalidOperationException>(() => signer.Sign(File())).Message.Contains("SignAsync"), "says what to call");
        using var soon = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signer.SignAsync(File(), soon.Token));
    }
}

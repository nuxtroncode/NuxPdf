using System.Formats.Asn1;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

/// <summary>
/// NUXPDF-254. A time stamp server for the tests (RFC 3161), made of .NET's own classes, on this computer alone. It can be told to
/// answer wrongly, each time in one way.
/// </summary>
internal sealed class TestTimeStampServer
{
    public const string ForTimeStamps = "1.3.6.1.5.5.7.3.8";

    /// <summary>How the certificate is, whose key signs, and what stands in the time stamp.</summary>
    public X509Certificate2 Certificate { get; init; } = CertificateFor();
    public DateTimeOffset Time { get; init; } = DateTimeOffset.UtcNow;
    public Func<byte[], byte[]> Hash { get; init; } = hash => hash;
    public Func<ReadOnlyMemory<byte>?, ReadOnlyMemory<byte>?> Nonce { get; init; } = nonce => nonce;
    /// <summary>The certificate that the time stamp names, where that is not the one whose key signs.</summary>
    public X509Certificate2? Named { get; init; }
    public bool WithCertificate { get; init; } = true;
    public string Digest { get; init; } = "2.16.840.1.101.3.4.2.1";
    public X509Certificate2[] Chain { get; init; } = [];
    public int Status { get; init; }
    public int Asked { get; private set; }

    public static X509Certificate2 CertificateFor(string[]? uses = null, bool critical = true, int fromDay = -1, int toDay = 30, string key = "P-256")
    {
        var request = TestCertificates.Request("Clock Example", key);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        var purposes = new OidCollection();
        foreach (string use in uses ?? [ForTimeStamps]) purposes.Add(new Oid(use));
        if (purposes.Count > 0) request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(purposes, critical));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(fromDay), DateTimeOffset.UtcNow.AddDays(toDay));
    }

    public byte[] Answer(ReadOnlyMemory<byte> question)
    {
        Asked++;
        if (!Rfc3161TimestampRequest.TryDecode(question, out var request, out int read) || read != question.Length) throw new InvalidOperationException("The question is none.");
        var info = new Rfc3161TimestampTokenInfo(new Oid("1.3.6.1.4.1.99999.1"), request.HashAlgorithmId, Hash(request.GetMessageHash().ToArray()), new byte[] { 1, 2, 3 }, Time, nonce: Nonce(request.GetNonce()));
        var message = new SignedCms(new ContentInfo(new Oid("1.2.840.113549.1.9.16.1.4"), info.Encode()), detached: false);
        var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, Certificate) { IncludeOption = WithCertificate ? X509IncludeOption.EndCertOnly : X509IncludeOption.None, DigestAlgorithm = new Oid(Digest) };
        signer.Certificates.AddRange(Chain);
        var named = new AsnWriter(AsnEncodingRules.DER);
        using (named.PushSequence()) using (named.PushSequence()) using (named.PushSequence()) named.WriteOctetString(SHA256.HashData((Named ?? Certificate).RawData));
        signer.SignedAttributes.Add(new AsnEncodedData(new Oid("1.2.840.113549.1.9.16.2.47"), named.Encode()));
        message.ComputeSignature(signer);
        var answer = new AsnWriter(AsnEncodingRules.DER);
        using (answer.PushSequence())
        {
            using (answer.PushSequence()) answer.WriteInteger(Status);
            if (Status <= 1) answer.WriteEncodedValue(message.Encode());
        }
        return answer.Encode();
    }

    /// <summary>What a program gives the signer, without a network between.</summary>
    public Task<byte[]> Ask(ReadOnlyMemory<byte> question, CancellationToken cancel) => Task.FromResult(Answer(question));

    /// <summary>Answers questions over HTTP on this computer until it is disposed.</summary>
    public (Uri Address, IDisposable Until) Listen()
    {
        using var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        int port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        var address = new Uri($"http://localhost:{port}/");
        var listener = new HttpListener { Prefixes = { address.ToString() } };
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await listener.GetContextAsync(); }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
                var body = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(body);
                bool right = context.Request.HttpMethod == "POST" && context.Request.ContentType == "application/timestamp-query";
                context.Response.StatusCode = right ? 200 : 400;
                context.Response.ContentType = right ? "application/timestamp-reply" : "text/html";
                await context.Response.OutputStream.WriteAsync(right ? Answer(body.ToArray()) : "<html>?</html>"u8.ToArray());
                context.Response.Close();
            }
        });
        return (address, listener);
    }
}

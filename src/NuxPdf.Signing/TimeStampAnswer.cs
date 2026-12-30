using System.Formats.Asn1;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

namespace NuxPdf.Signing;

/// <summary>
/// NUXPDF-254. One question to a time stamp server and the check of its answer (RFC 3161, and RFC 5816 for the newer way to
/// name the certificate). The answer comes from outside: nothing in it is believed before it was compared with the question.
/// </summary>
[UnsupportedOSPlatform("browser")]
internal sealed class TimeStampAnswer
{
    /// <summary>The attribute of a signature that holds its time stamp (RFC 3161, appendix A).</summary>
    public const string Attribute = "1.2.840.113549.1.9.16.2.14";

    /// <summary>
    /// What is kept for a time stamp in the file. It has to be known before the file is signed, and so before the server is asked.
    /// Those with the whole chain that were seen in files of others had up to 7,600 bytes.
    /// </summary>
    public const int Room = 16_000;

    /// <summary>How far the time can lie after what the clock of this computer says. Beyond it one of the two is wrong, and the file would state both times.</summary>
    private static readonly TimeSpan MostApart = TimeSpan.FromHours(1);

    /// <summary>How far the time can lie before the question: clocks differ a little. Beyond it the file would say that it was signed after the time at which the signature is proven.</summary>
    private static readonly TimeSpan MostBefore = TimeSpan.FromMinutes(5);

    private readonly DateTimeOffset _asked = DateTimeOffset.UtcNow;
    private readonly Rfc3161TimestampRequest _request;
    private readonly byte[] _hash;

    /// <param name="signature">The value of the signature that is to be stamped.</param>
    public TimeStampAnswer(byte[] signature)
    {
        _hash = SHA256.HashData(signature);
        // A number of our own in the question: the answer has to repeat it, so an old one does not pass. The first byte is
        // from 1 to 127, as some servers cannot do with a number that is negative or begins with a zero.
        byte[] once = RandomNumberGenerator.GetBytes(16);
        once[0] = (byte)(once[0] % 127 + 1);
        _request = Rfc3161TimestampRequest.CreateFromHash(_hash, HashAlgorithmName.SHA256, requestedPolicyId: null, once, requestSignerCertificates: true);
    }

    /// <summary>The question, in the bytes that go to the server.</summary>
    public byte[] Question => _request.Encode();

    /// <summary>The time stamp in an answer.</summary>
    /// <param name="answer">What the function of the program returned.</param>
    /// <param name="signer">The certificate of the signature: a time at which it was not valid helps nobody.</param>
    /// <param name="now">The clock of this computer, in UTC.</param>
    /// <exception cref="InvalidOperationException">It is none for this question.</exception>
    public byte[] Read(byte[]? answer, X509Certificate2 signer, DateTimeOffset now)
    {
        if (answer is null) throw Wrong("the function returned null");
        // Before anything is read of it.
        if (answer.Length > Room) throw Wrong(FormattableString.Invariant($"it has {answer.Length} bytes, and more than {Room} are not taken"));
        // An address that is wrong answers with a page.
        if (answer.Length == 0 || answer[0] != 0x30) throw Wrong("it is no time stamp at all, as from an address that is not that of a time stamp server, or for a question that was not sent with the type application/timestamp-query");
        if (Refusal(answer) is { } status) throw Wrong(FormattableString.Invariant($"the server refused and gave none (status {status})"));
        Rfc3161TimestampToken token;
        try
        {
            // Compares the state, the hash, the number of the question and whether the certificate is there.
            token = _request.ProcessResponse(answer, out int read);
            if (read != answer.Length) throw Wrong("something follows it");
        }
        catch (CryptographicException e) { throw Wrong("it is damaged, or not for this question: another hash or number, or a certificate that is missing or not for time stamps", e); }
        byte[] made = token.AsSignedCms().Encode();
        RequireSound(token, _hash, signer);
        var time = token.TokenInfo.Timestamp;
        if (time < _asked - MostBefore)
            throw Wrong(FormattableString.Invariant($"its time is {time.UtcDateTime:u}, before the signature was made: the clock of this computer said {_asked.UtcDateTime:u}. One of the two clocks is wrong"));
        if (time - now > MostApart)
            throw Wrong(FormattableString.Invariant($"its time is {time.UtcDateTime:u}, and the clock of this computer says {now.UtcDateTime:u}. One of the two is wrong"));
        return made;
    }

    /// <summary>The state in the answer where it says that there is no time stamp in it, and null where it says something else (RFC 3161, 2.4.2).</summary>
    private static string? Refusal(byte[] answer)
    {
        try
        {
            var state = new AsnReader(answer, AsnEncodingRules.BER).ReadSequence().ReadSequence().ReadInteger();
            return state > 1 && state < 100 ? state.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        }
        catch (AsnContentException) { return null; }
    }

    /// <summary>Finds the time stamp of a signature in the finished file and checks it once more.</summary>
    /// <exception cref="CryptographicException">There is not exactly one, or it is not for this signature.</exception>
    public static void Verify(SignerInfo by, X509Certificate2 signer)
    {
        var stamps = by.UnsignedAttributes.Cast<CryptographicAttributeObject>().Where(one => one.Oid.Value == Attribute).SelectMany(one => one.Values.Cast<AsnEncodedData>()).ToList();
        if (stamps.Count != 1 || !Rfc3161TimestampToken.TryDecode(stamps[0].RawData, out var token, out int read) || read != stamps[0].RawData.Length) throw new CryptographicException("The time stamp is not in the signature.");
        try { RequireSound(token, SHA256.HashData(by.GetSignature()), signer); }
        catch (InvalidOperationException e) { throw new CryptographicException(e.Message, e); }
    }

    private static void RequireSound(Rfc3161TimestampToken token, byte[] hash, X509Certificate2 signer)
    {
        var message = token.AsSignedCms();
        if (message.SignerInfos.Count != 1) throw Wrong("it is not signed by one server");
        // Checks the signature, that the certificate is the one the time stamp names, that it was valid at that time, and that it is for time stamps.
        if (!token.VerifySignatureForHash(hash, HashAlgorithmName.SHA256, out var server, message.Certificates)) throw Wrong("its signature is wrong, or the certificate of the server is not one for time stamps that was valid at its time");
        // .NET lets one pass that is for other uses too, a web server for one (RFC 3161, 2.3: for this use alone).
        if (server.Extensions.OfType<X509EnhancedKeyUsageExtension>().Sum(use => use.EnhancedKeyUsages.Count) != 1) throw Wrong("the certificate of the server is for other uses than time stamps too");
        string? digest = message.SignerInfos[0].DigestAlgorithm.Value;
        if (digest is not ("2.16.840.1.101.3.4.2.1" or "2.16.840.1.101.3.4.2.2" or "2.16.840.1.101.3.4.2.3")) throw Wrong($"the server signs with a hash that is weak or not known ({digest})");
        using (var rsa = server.GetRSAPublicKey())
            if (rsa is { KeySize: < 2048 }) throw Wrong(FormattableString.Invariant($"the key of the server has {rsa.KeySize} bits. Fewer than 2,048 are not safe"));
        var time = token.TokenInfo.Timestamp;
        if (time < signer.NotBefore.ToUniversalTime() || time > signer.NotAfter.ToUniversalTime())
            throw Wrong(FormattableString.Invariant($"its time is {time.UtcDateTime:u}, when the certificate of the signer was not valid"));
    }

    private static InvalidOperationException Wrong(string what, Exception? cause = null) =>
        new($"What came back as the time stamp cannot be used: {what}. No file was made.", cause);
}

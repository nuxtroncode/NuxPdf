using System.Formats.Asn1;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

namespace NuxPdf.Signing;

/// <summary>The signature itself: a CMS message as PAdES B-B and B-T ask for it (ETSI EN 319 142-1, 6.3), made by Microsoft's package.</summary>
[UnsupportedOSPlatform("browser")]
internal sealed class SignatureMessage
{
    // The attribute that says which certificate signed (RFC 5035).
    private const string SigningCertificateV2 = "1.2.840.113549.1.9.16.2.47";

    private readonly X509Certificate2 _certificate;
    private readonly X509Certificate2Collection _others = [];
    private readonly RSA? _rsa;
    private readonly ECDsa? _ec;
    private readonly HashAlgorithmName _hash;

    public SignatureMessage(X509Certificate2 certificate, X509Certificate2Collection others)
    {
        _certificate = certificate;
        foreach (var other in others)
            if (!Same(other, certificate) && !_others.Any(one => Same(one, other))) _others.Add(other);
        (_rsa, _ec, _hash) = KeyOf(certificate);
    }

    private static bool Same(X509Certificate2 one, X509Certificate2 other) => one.RawDataMemory.Span.SequenceEqual(other.RawDataMemory.Span);

    // ---- the certificate ----

    /// <exception cref="ArgumentException">The key of the certificate is none that signs here.</exception>
    public static void RequireKnownKey(X509Certificate2 certificate)
    {
        var (rsa, ec, _) = KeyOf(certificate);
        rsa?.Dispose();
        ec?.Dispose();
    }

    private static (RSA?, ECDsa?, HashAlgorithmName) KeyOf(X509Certificate2 certificate)
    {
        if (certificate.GetRSAPublicKey() is { } rsa)
        {
            if (rsa.KeySize < 2048) throw new ArgumentException($"The RSA key of the certificate has {rsa.KeySize} bits. Fewer than 2,048 are not safe.", nameof(certificate));
            return (rsa, null, HashAlgorithmName.SHA256);
        }
        if (certificate.PublicKey.Oid.Value == "1.2.840.10045.2.1")
        {
            // By the certificate, not by the length of the key: other curves have the same lengths, and few viewers know them.
            HashAlgorithmName? hash = CurveOf(certificate) switch
            {
                "1.2.840.10045.3.1.7" => HashAlgorithmName.SHA256,
                "1.3.132.0.34" => HashAlgorithmName.SHA384,
                "1.3.132.0.35" => HashAlgorithmName.SHA512,
                _ => null,
            };
            if (hash is { } known && certificate.GetECDsaPublicKey() is { } ec) return (null, ec, known);
            throw new ArgumentException("The key of the certificate is on another elliptic curve than P-256, P-384 and P-521.", nameof(certificate));
        }
        throw new ArgumentException($"The certificate has a key of another kind than RSA and ECDSA ({certificate.PublicKey.Oid.FriendlyName ?? certificate.PublicKey.Oid.Value}).", nameof(certificate));
    }

    private static string? CurveOf(X509Certificate2 certificate)
    {
        try { return AsnDecoder.ReadObjectIdentifier(certificate.PublicKey.EncodedParameters?.RawData, AsnEncodingRules.DER, out _); }
        catch (AsnContentException) { return null; }
    }

    /// <exception cref="InvalidOperationException">The certificate is not valid now, or says that it is for something else.</exception>
    public void RequireUsable(DateTime now)
    {
        if (now < _certificate.NotBefore || now > _certificate.NotAfter)
            throw new InvalidOperationException(FormattableString.Invariant($"The certificate is valid from {_certificate.NotBefore.ToUniversalTime():u} to {_certificate.NotAfter.ToUniversalTime():u}, and not now."));
        if (_certificate.Extensions.OfType<X509KeyUsageExtension>().Any(use => (use.KeyUsages & (X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation)) == 0))
            throw new InvalidOperationException("The certificate says that its key is for something else than signing (its key usage has neither digitalSignature nor nonRepudiation).");
    }

    /// <summary>A file can hold a certificate with the private key of another one, and .NET puts the two together as they are.</summary>
    /// <exception cref="InvalidOperationException">The private key is not that of the certificate.</exception>
    private void RequireItsOwnKey()
    {
        using var rsa = _certificate.GetRSAPrivateKey();
        using var ec = _certificate.GetECDsaPrivateKey();
        bool own;
        try
        {
            own = rsa is not null ? _rsa!.ExportParameters(false).Modulus.AsSpan().SequenceEqual(rsa.ExportParameters(false).Modulus)
                : ec is null || Point(ec).SequenceEqual(Point(_ec!));
        }
        // What holds the key does not tell its public part. The signature is checked with the certificate in any case.
        catch (CryptographicException) { return; }
        if (!own) throw new InvalidOperationException("The private key that came with the certificate is not the one that belongs to it. Were two files put together wrongly?");

        static byte[] Point(ECDsa key) => key.ExportParameters(false).Q is var q ? [.. q.X!, .. q.Y!] : [];
    }

    // ---- the message ----

    /// <summary>More than the message can take: the certificates, the name of the issuer, the signature, and 2,000 bytes for the rest.</summary>
    public int Room => _certificate.RawData.Length + _others.Sum(other => other.RawData.Length) + _certificate.IssuerName.RawData.Length + (_rsa?.KeySize ?? _ec!.KeySize) / 4 + 2000;

    /// <summary>The message with the key that the certificate has.</summary>
    public byte[] Make(byte[] content)
    {
        RequireItsOwnKey();
        return Compute(content, null);
    }

    /// <summary>
    /// The message with a key that is elsewhere. Microsoft's class signs in one go and does not wait. So it is run twice
    /// over the same content: first to learn the hash that is to be signed, then with the signature that came back.
    /// </summary>
    public async Task<byte[]> MakeAsync(byte[] content, Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> signHash, CancellationToken cancellationToken)
    {
        byte[]? hash = null;
        try { Compute(content, StandIn(asked => { hash = asked; throw new Asked(); })); }
        catch (Asked) { }
        if (hash is null) throw new InvalidOperationException("No hash was asked for.");
        // The function gets a copy: what it does with the bytes changes nothing here.
        Task<byte[]>? asking = signHash((byte[])hash.Clone(), cancellationToken);
        byte[]? signature = asking is null ? null : await asking.ConfigureAwait(false);
        if (signature is null) throw new InvalidOperationException("The function that signs returned null.");
        signature = Checked(hash, signature);
        return Compute(content, StandIn(asked => asked.AsSpan().SequenceEqual(hash) ? signature : throw new InvalidOperationException("Another hash was asked for the second time.")));
    }

    /// <summary>The signature that came back in the form the message is made with, once it is seen to be one of this hash by this key.</summary>
    private byte[] Checked(byte[] hash, byte[] signature)
    {
        const string Wrong = "What the function that signs returned is not the signature of the hash by the key of this certificate";
        if (_rsa is not null)
            return Fits(() => _rsa.VerifyHash(hash, signature, _hash, RSASignaturePadding.Pkcs1)) ? signature : throw new InvalidOperationException(Wrong + ". For an RSA key it has to be made with the padding of PKCS #1 v1.5, and over the hash itself, which is not to be hashed again.");
        // Key services give it in one of two forms, and only the right one fits.
        if (Fits(() => _ec!.VerifyHash(hash, signature, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))) return signature;
        if (Fits(() => _ec!.VerifyHash(hash, signature, DSASignatureFormat.Rfc3279DerSequence))) return TwoNumbers(signature, (_ec!.KeySize + 7) / 8);
        throw new InvalidOperationException(Wrong + ". It has to be made over the hash itself, which is not to be hashed again.");

        static bool Fits(Func<bool> verify)
        {
            try { return verify(); }
            catch (CryptographicException) { return false; }
        }
    }

    private static byte[] TwoNumbers(byte[] der, int size)
    {
        var sequence = new AsnReader(der, AsnEncodingRules.DER).ReadSequence();
        var both = new byte[2 * size];
        for (int i = 1; i <= 2; i++)
        {
            byte[] number = sequence.ReadInteger().ToByteArray(isUnsigned: true, isBigEndian: true);
            number.CopyTo(both, i * size - number.Length);
        }
        return both;
    }

    // ---- the time stamp ----

    private bool _stamped;

    /// <summary>The message with a time stamp of its signature (PAdES B-T), which the program gets with the function it gave.</summary>
    public async Task<byte[]> StampAsync(byte[] made, Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> ask, CancellationToken cancellationToken)
    {
        var message = new SignedCms();
        message.Decode(made);
        var by = message.SignerInfos[0];
        var stamp = new TimeStampAnswer(by.GetSignature());
        Task<byte[]>? asking = ask(stamp.Question, cancellationToken);
        byte[]? answer = asking is null ? null : await asking.ConfigureAwait(false);
        by.AddUnsignedAttribute(new AsnEncodedData(new Oid(TimeStampAnswer.Attribute), stamp.Read(answer, _certificate, DateTimeOffset.UtcNow)));
        _stamped = true;
        return message.Encode();
    }

    private byte[] Compute(byte[] content, AsymmetricAlgorithm? key)
    {
        var message = new SignedCms(new ContentInfo(content), detached: true);
        var signer = key is null ? new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, _certificate) : new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, _certificate, key);
        // Only what the caller gave: to build the chain could ask the network for the certificates that are missing.
        signer.IncludeOption = X509IncludeOption.EndCertOnly;
        signer.Certificates.AddRange(_others);
        signer.DigestAlgorithm = new Oid(_hash.Name switch { "SHA384" => "2.16.840.1.101.3.4.2.2", "SHA512" => "2.16.840.1.101.3.4.2.3", _ => "2.16.840.1.101.3.4.2.1" });
        // Which certificate signed is signed too. No time: PAdES has it in the dictionary of the signature (/M).
        var attribute = new AsnWriter(AsnEncodingRules.DER);
        using (attribute.PushSequence())
        using (attribute.PushSequence())
        using (attribute.PushSequence())
            attribute.WriteOctetString(SHA256.HashData(_certificate.RawData));
        signer.SignedAttributes.Add(new AsnEncodedData(new Oid(SigningCertificateV2), attribute.Encode()));
        // Silent: a key that has to ask for a PIN fails, where a window would keep a server waiting for ever.
        message.ComputeSignature(signer, silent: true);
        return message.Encode();
    }

    /// <summary>Reads what stands in the file, the message with the zeros after it, and throws unless it is a signature of the content by this certificate.</summary>
    /// <exception cref="CryptographicException">It is none.</exception>
    public void Verify(byte[] content, byte[] value)
    {
        AsnDecoder.ReadEncodedValue(value, AsnEncodingRules.DER, out _, out _, out int length);
        if (value.AsSpan(length).ContainsAnyExcept((byte)0)) throw new CryptographicException("Something follows the message.");
        var message = new SignedCms(new ContentInfo(content), detached: true);
        message.Decode(value.AsSpan(0, length));
        message.CheckSignature(verifySignatureOnly: true);
        if (message.SignerInfos.Count != 1 || message.SignerInfos[0].Certificate is not { } by || !Same(by, _certificate))
            throw new CryptographicException("The message is not signed by the certificate that was given.");
        if (_stamped) TimeStampAnswer.Verify(message.SignerInfos[0], _certificate);
    }

    // ---- a key that stands in for the one that is elsewhere ----

    private sealed class Asked : CryptographicException;

    private AsymmetricAlgorithm StandIn(Func<byte[], byte[]> sign) => _rsa is not null ? new RsaStandIn(_rsa, sign) : new EcStandIn(_ec!, sign);

    private static CryptographicException NotHere() => new("The private key is not in the program.");

    private sealed class RsaStandIn(RSA known, Func<byte[], byte[]> sign) : RSA
    {
        public override int KeySize { get => known.KeySize; set => throw NotHere(); }
        public override RSAParameters ExportParameters(bool includePrivateParameters) => includePrivateParameters ? throw NotHere() : known.ExportParameters(false);
        public override void ImportParameters(RSAParameters parameters) => throw NotHere();
        public override byte[] SignHash(byte[] hash, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) =>
            padding == RSASignaturePadding.Pkcs1 ? sign(hash) : throw new CryptographicException("Another padding was asked for than PKCS #1 v1.5.");
        public override bool VerifyHash(byte[] hash, byte[] signature, HashAlgorithmName hashAlgorithm, RSASignaturePadding padding) => known.VerifyHash(hash, signature, hashAlgorithm, padding);
    }

    private sealed class EcStandIn(ECDsa known, Func<byte[], byte[]> sign) : ECDsa
    {
        public override int KeySize { get => known.KeySize; set => throw NotHere(); }
        public override ECParameters ExportParameters(bool includePrivateParameters) => includePrivateParameters ? throw NotHere() : known.ExportParameters(false);
        public override byte[] SignHash(byte[] hash) => sign(hash);
        public override bool VerifyHash(byte[] hash, byte[] signature) => known.VerifyHash(hash, signature);
    }
}

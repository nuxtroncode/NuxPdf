using System.Formats.Asn1;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

namespace NuxPdf.Signing;

/// <summary>NUXPDF-255. Checks the message in a signature against the bytes it is for, and certificates against the roots of the program. Nothing here goes online.</summary>
[UnsupportedOSPlatform("browser")]
internal static class MessageCheck
{
    private const string Data = "1.2.840.113549.1.7.1", SignedData = "1.2.840.113549.1.7.2", ForTimeStamps = "1.3.6.1.5.5.7.3.8", RsaWithSha1 = "1.2.840.113549.1.1.5";
    private const string ContentType = "1.2.840.113549.1.9.3", Digest = "1.2.840.113549.1.9.4", SigningTime = "1.2.840.113549.1.9.5";
    private const string SigningCertificate = "1.2.840.113549.1.9.16.2.12", SigningCertificateV2 = "1.2.840.113549.1.9.16.2.47", TimeStamp = "1.2.840.113549.1.9.16.2.14";
    /// <summary>More than any real signature takes, with its whole chain and proofs.</summary>
    private const int MostBytes = 4_000_000, MostCertificates = 100;
    /// <summary>How many certificates of the whole file are looked through for a missing issuer, and how long one of the store of proofs may be for that.</summary>
    public const int MostHelpers = 100, LongestHelper = 10_000;

    private static readonly HashSet<string> WeakSignatures = ["1.2.840.113549.1.1.2", "1.2.840.113549.1.1.4", "1.2.840.113549.1.1.5", "1.3.14.3.2.29", "1.2.840.10045.4.1", "1.2.840.10040.4.3"];
    // RSA with either padding, and ECDSA. What a message names is RSA alone, or RSA with a hash.
    private static readonly HashSet<string> KnownSignatures = ["1.2.840.113549.1.1.1", "1.2.840.113549.1.1.5", "1.2.840.113549.1.1.10", "1.2.840.113549.1.1.11", "1.2.840.113549.1.1.12", "1.2.840.113549.1.1.13",
        "1.2.840.10045.2.1", "1.2.840.10045.4.1", "1.2.840.10045.4.3.2", "1.2.840.10045.4.3.3", "1.2.840.10045.4.3.4"];

    private static HashAlgorithmName? HashOf(string? oid) => oid switch
    {
        "1.3.14.3.2.26" => HashAlgorithmName.SHA1,
        "2.16.840.1.101.3.4.2.1" => HashAlgorithmName.SHA256,
        "2.16.840.1.101.3.4.2.2" => HashAlgorithmName.SHA384,
        "2.16.840.1.101.3.4.2.3" => HashAlgorithmName.SHA512,
        _ => null,
    };

    /// <summary>Says something against a signature.</summary>
    private static PdfFinding Say(PdfCheckedSignature to, PdfFinding finding, string why)
    {
        to.Found.Add(why);
        return finding;
    }

    /// <summary>The hash of a file without the gap for the signature.</summary>
    private static byte[] Hash(byte[] file, int gap, int after, int end, HashAlgorithmName name)
    {
        using var hash = IncrementalHash.CreateHash(name);
        hash.AppendData(file, 0, gap);
        hash.AppendData(file, after, end - after);
        return hash.GetHashAndReset();
    }

    public static void Check(PdfCheckedSignature to, string? format, byte[] held, byte[] file, int gap, int after, int end, PdfSignatureChecker by, Func<X509Certificate2Collection> inTheFile)
    {
        try { Read(to, format, held, file, gap, after, end, by, inTheFile); }
        // .NET reads some parts of a message only when they are asked for, and throws then.
        catch (Exception e) when (e is CryptographicException or AsnContentException)
        {
            (to.Trusted, to.StrongAlgorithms, to.ProvenTime) = (PdfFinding.Unknown, PdfFinding.Unknown, null);
            to.FitsTheBytes = Say(to, PdfFinding.No, "The value of the signature is damaged or no signature.");
        }
    }

    private static void Read(PdfCheckedSignature to, string? format, byte[] held, byte[] file, int gap, int after, int end, PdfSignatureChecker by, Func<X509Certificate2Collection> inTheFile)
    {
        to.FitsTheBytes = PdfFinding.Unknown;
        if (format is not ("adbe.pkcs7.detached" or "ETSI.CAdES.detached" or "adbe.pkcs7.sha1" or "ETSI.RFC3161"))
        {
            Say(to, PdfFinding.Unknown, "The signature is of a format that NuxPdf does not read (/SubFilter).");
            return;
        }
        SignedCms message;
        byte[] bytes;
        try
        {
            if (held.Length > MostBytes) throw new CryptographicException();
            AsnDecoder.ReadEncodedValue(held, AsnEncodingRules.BER, out _, out _, out int length);
            if (held.AsSpan(length).ContainsAnyExcept((byte)0)) { to.FitsTheBytes = Say(to, PdfFinding.No, "Something that is no part of the signature stands in the room for it."); return; }
            bytes = held[..length];
            message = new SignedCms();
            message.Decode(bytes);
            if (message.Certificates.Count > MostCertificates) throw new CryptographicException();
        }
        catch (Exception e) when (e is CryptographicException or AsnContentException) { to.FitsTheBytes = Say(to, PdfFinding.No, "The value of the signature is damaged or no signature."); return; }
        if (message.SignerInfos.Count != 1) { to.FitsTheBytes = Say(to, PdfFinding.No, $"The signature is made by {message.SignerInfos.Count} signers, where a PDF has one for each signature."); return; }
        var signer = message.SignerInfos[0];
        to.Certificate = signer.Certificate;

        if (format == "ETSI.RFC3161")
        {
            var (fits, time, why) = Stamp(to, bytes, algorithm => Hash(file, gap, after, end, algorithm), by, inTheFile);
            to.FitsTheBytes = fits;
            if (fits != PdfFinding.Yes) { to.Found.Add(why!); return; }
            to.StatedTime = time;
            if (to.Trusted == PdfFinding.Yes) to.ProvenTime = time;
            return;
        }
        if (HashOf(signer.DigestAlgorithm.Value) is not { } hash || !KnownSignatures.Contains(signer.SignatureAlgorithm.Value ?? ""))
        {
            Say(to, PdfFinding.Unknown, $"The signature is made with an algorithm that NuxPdf does not know ({signer.DigestAlgorithm.Value}, {signer.SignatureAlgorithm.Value}).");
            return;
        }
        if (signer.Certificate is not { } certificate) { Say(to, PdfFinding.Unknown, "The certificate of who signed is not in the file, so the signature cannot be checked."); return; }

        // What the message says its content is. In the usual kind the content is the file and is not in the message: with a content of its own, any signed
        // message of the same person, a mail for one, would pass as a signature of any file.
        byte[] content = message.ContentInfo.Content;
        bool wrongLabel = false, unasked = false;
        if (format == "adbe.pkcs7.sha1")
        {
            if (message.ContentInfo.ContentType.Value != Data || !content.AsSpan().SequenceEqual(Hash(file, gap, after, end, HashAlgorithmName.SHA1))) { to.FitsTheBytes = Say(to, PdfFinding.No, "The bytes of the file are not those that were signed: they were changed afterwards."); return; }
        }
        else if (HasContent(bytes)) { to.FitsTheBytes = Say(to, PdfFinding.No, "The signature holds a content of its own, so it is not for the bytes of the file."); return; }
        else
        {
            byte[] real = Hash(file, gap, after, end, hash);
            if (Attribute(signer, Digest) is { } stated)
            {
                if (!Octets(stated).AsSpan().SequenceEqual(real)) { to.FitsTheBytes = Say(to, PdfFinding.No, "The bytes of the file are not those that were signed: they were changed afterwards."); return; }
                if (Attribute(signer, ContentType) is not { } type || !Is(type, Data)) { to.FitsTheBytes = Say(to, PdfFinding.No, "The signature is for something of another kind than a file."); return; }
            }
            else if (signer.SignedAttributes.Count > 0) { to.FitsTheBytes = Say(to, PdfFinding.No, "The signature does not say which bytes it is for."); return; }
            byte[] all = new byte[gap + end - after];
            file.AsSpan(0, gap).CopyTo(all);
            file.AsSpan(after, end - after).CopyTo(all.AsSpan(gap));
            message = new SignedCms(new ContentInfo(all), detached: true);
            // Some programs of 2010 to 2015 sign with SHA-256 and write "RSA with SHA-1" beside it. Nothing protects that label, and what counts is what was signed.
            wrongLabel = signer.SignatureAlgorithm.Value == RsaWithSha1 && hash != HashAlgorithmName.SHA1 && Attribute(signer, Digest) is not null;
            message.Decode(wrongLabel ? WithoutLabel(bytes) : bytes);
            signer = message.SignerInfos[0];
        }
        try
        {
            signer.CheckSignature(verifySignatureOnly: true);
            if (wrongLabel && !NamesExactly(hash, signer.GetSignature(), certificate)) throw new CryptographicException();
        }
        catch (CryptographicException)
        {
            to.FitsTheBytes = Say(to, PdfFinding.No, wrongLabel
                ? "The signature names SHA-1 and another hash at once, and does not fit these bytes and the key of its certificate with the other one."
                : "The signature was not made with the key of its certificate for these bytes.");
            return;
        }
        if (NamesAnother(signer, certificate)) { to.FitsTheBytes = Say(to, PdfFinding.No, "The signature names another certificate than the one that it comes with."); return; }
        to.FitsTheBytes = PdfFinding.Yes;
        if (wrongLabel) to.Told.Add($"The signature names SHA-1 as its algorithm, and that is wrong: it is made with {hash.Name}, and was checked with that.");
        if (format == "ETSI.CAdES.detached" && Attribute(signer, SigningCertificateV2) is null && Attribute(signer, SigningCertificate) is null)
            to.Found.Add("The signature does not say which certificate it was made with, as its format asks.");
        if (Attribute(signer, SigningTime) is { } at)
            try { to.StatedTime = new Pkcs9SigningTime(at.RawData).SigningTime.ToUniversalTime(); }
            catch (CryptographicException) { }

        to.StrongAlgorithms = PdfFinding.Yes;
        if (hash == HashAlgorithmName.SHA1 || format == "adbe.pkcs7.sha1") to.StrongAlgorithms = Say(to, PdfFinding.No, "The signature is made with SHA-1, for which two files with the same signature can be made.");
        Strength(to, certificate);

        // The time stamp first: it says at which time the certificate has to have been valid.
        var stamps = signer.UnsignedAttributes.Cast<CryptographicAttributeObject>().Where(one => one.Oid.Value == TimeStamp).SelectMany(one => one.Values.Cast<AsnEncodedData>()).ToList();
        if (stamps.Count > 1) to.Found.Add("The signature has more than one time stamp, and NuxPdf reads one.");
        else if (stamps.Count == 1)
        {
            var judged = new PdfCheckedSignature("");
            byte[] signature = signer.GetSignature();
            var (fits, time, why) = Stamp(judged, stamps[0].RawData, algorithm => CryptographicOperations.HashData(algorithm, signature), by, inTheFile);
            if (fits != PdfFinding.Yes) to.Found.Add("The time stamp of the signature proves nothing: " + why);
            else if (judged is { Trusted: PdfFinding.Yes, StrongAlgorithms: PdfFinding.Yes }) to.ProvenTime = time;
            // Without roots for time stamps the program has not asked for a proven time, and ProvenTime is null.
            else if (by.TimestampRoots.Count > 0) to.Found.Add("The time stamp of the signature is not relied on: " + string.Join(" ", judged.Found));
            else
            {
                unasked = true;
                to.Told.Add("The signature has a time stamp. The program gave no TimestampRoots, so nobody vouches for its time, and ProvenTime is empty.");
            }
        }
        to.Trusted = Trust(to, certificate, message.Certificates, inTheFile, by.TrustedRoots, to.ProvenTime, forStamps: false, unasked);
    }

    /// <summary>Checks a time stamp (RFC 3161), and puts what is to say of its certificate where it belongs.</summary>
    private static (PdfFinding Fits, DateTimeOffset Time, string? Why) Stamp(PdfCheckedSignature to, byte[] bytes, Func<HashAlgorithmName, byte[]> hash, PdfSignatureChecker by, Func<X509Certificate2Collection> inTheFile)
    {
        if (!Rfc3161TimestampToken.TryDecode(bytes, out var token, out int read) || read != bytes.Length) return (PdfFinding.No, default, "It is damaged or none.");
        var info = token.TokenInfo;
        if (HashOf(info.HashAlgorithmId.Value) is not { } name) return (PdfFinding.Unknown, default, $"It is made with a hash that NuxPdf does not know ({info.HashAlgorithmId.Value}).");
        var message = token.AsSignedCms();
        if (message.SignerInfos.Count != 1 || message.Certificates.Count > MostCertificates) return (PdfFinding.No, default, "It is not signed by one server.");
        // Checks the signature, the certificate that the time stamp names, that it is for time stamps and that it was valid at that time.
        if (!token.VerifySignatureForHash(hash(name), name, out var server, message.Certificates) || server is null) return (PdfFinding.No, default, "It is for something else, or its signature or its certificate is wrong.");
        if (server.Extensions.OfType<X509EnhancedKeyUsageExtension>().Sum(use => use.EnhancedKeyUsages.Count) != 1) return (PdfFinding.No, default, "The certificate of the server is for other uses than time stamps too.");
        to.Certificate = server;
        to.StrongAlgorithms = PdfFinding.Yes;
        if (name == HashAlgorithmName.SHA1 || HashOf(message.SignerInfos[0].DigestAlgorithm.Value) is not { } own || own == HashAlgorithmName.SHA1) to.StrongAlgorithms = Say(to, PdfFinding.No, "The time stamp is made with a hash that is weak or not known.");
        Strength(to, server);
        to.Trusted = Trust(to, server, message.Certificates, inTheFile, by.TimestampRoots, null, forStamps: true);
        return (PdfFinding.Yes, info.Timestamp, null);
    }

    // ---- certificates ----

    /// <summary>Gives the certificates that a message holds, and those of the time stamp in it, to help find the way to a root. What cannot be read has none.</summary>
    public static void Collect(byte[] held, Action<X509Certificate2> add)
    {
        if (held.Length > MostBytes) return;
        try
        {
            AsnDecoder.ReadEncodedValue(held, AsnEncodingRules.BER, out _, out _, out int length);
            var message = new SignedCms();
            message.Decode(held.AsSpan(0, length));
            foreach (var one in message.Certificates) add(one);
            if (message.SignerInfos.Count != 1) return;
            var stamp = message.SignerInfos[0].UnsignedAttributes.Cast<CryptographicAttributeObject>().Where(one => one.Oid.Value == TimeStamp).SelectMany(one => one.Values.Cast<AsnEncodedData>()).FirstOrDefault();
            if (stamp is null) return;
            message = new SignedCms();
            message.Decode(stamp.RawData);
            foreach (var one in message.Certificates) add(one);
        }
        catch (Exception e) when (e is CryptographicException or AsnContentException) { }
    }

    private static void Strength(PdfCheckedSignature to, X509Certificate2 certificate)
    {
        using var rsa = certificate.GetRSAPublicKey();
        using var ec = certificate.GetECDsaPublicKey();
        int bits = rsa?.KeySize ?? ec?.KeySize ?? 0;
        if (bits < (rsa is not null ? 2048 : 256)) to.StrongAlgorithms = Say(to, PdfFinding.No, FormattableString.Invariant($"The key of the certificate \"{NameOf(certificate)}\" has {bits} bits, which is too weak or of a kind that is not known."));
    }

    private static string NameOf(X509Certificate2 certificate, bool issuer = false) => certificate.GetNameInfo(X509NameType.SimpleName, issuer) is { Length: > 0 } name ? name.Length > 80 ? name[..80] : name : "without a name";

    private static PdfFinding Trust(PdfCheckedSignature to, X509Certificate2 certificate, X509Certificate2Collection others, Func<X509Certificate2Collection> inTheFile, X509Certificate2Collection roots, DateTimeOffset? proven, bool forStamps, bool unasked = false)
    {
        string who = $"The certificate \"{NameOf(certificate)}\"";
        if (!forStamps)
        {
            if (certificate.Extensions.OfType<X509KeyUsageExtension>().Any(use => (use.KeyUsages & (X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation)) == 0)
                || certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().Select(use => use.EnhancedKeyUsages.Cast<Oid>().Select(one => one.Value)).Any(uses => !uses.Any(ForDocuments)))
                return Say(to, PdfFinding.No, who + " is for something else than signing documents.");
        }
        if (roots.Count == 0) return Say(to, PdfFinding.Unknown, who + (forStamps ? " cannot be judged: the program gave no roots for time stamps." : " cannot be judged: the program gave no roots."));
        var at = proven ?? DateTimeOffset.UtcNow;
        // First with what the message itself has, so that nothing that was added to the file can spoil a way that is there. Only where that leads to none of the roots
        // are the certificates looked through that the file has elsewhere. They help to find the way, and no more: it has to end at a root of the program all the same.
        bool Build(X509Chain chain, bool all, out X509ChainStatusFlags wrong)
        {
            var policy = chain.ChainPolicy;
            policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            policy.CustomTrustStore.AddRange(roots);
            policy.ExtraStore.AddRange(others);
            if (all) policy.ExtraStore.AddRange(inTheFile());
            // Neither for lists of withdrawn certificates nor for certificates that are missing: a stranger's file names the addresses.
            policy.RevocationMode = X509RevocationMode.NoCheck;
            policy.DisableCertificateDownloads = true;
            policy.VerificationTime = at.LocalDateTime;
            if (forStamps) policy.ApplicationPolicy.Add(new Oid(ForTimeStamps));
            bool leads = chain.Build(certificate);
            wrong = chain.ChainStatus.Aggregate(X509ChainStatusFlags.NoError, (before, one) => before | one.Status);
            return leads;
        }
        const X509ChainStatusFlags NoRoot = X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.PartialChain;
        using X509Chain first = new(), second = new();
        var chain = first;
        bool leads;
        X509ChainStatusFlags wrong;
        try
        {
            leads = Build(first, false, out wrong);
            if ((wrong & NoRoot) != 0) leads = Build(chain = second, true, out wrong);
        }
        catch (CryptographicException) { return Say(to, PdfFinding.Unknown, who + " cannot be judged on this computer."); }
        try
        {
            if (leads && wrong == X509ChainStatusFlags.NoError)
            {
                // The root is trusted for itself. How the others are signed is what the trust hangs on.
                foreach (var element in chain.ChainElements.SkipLast(1))
                {
                    if (element.Certificate.SignatureAlgorithm.Value is { } by && WeakSignatures.Contains(by)) to.StrongAlgorithms = Say(to, PdfFinding.No, $"The certificate \"{NameOf(element.Certificate)}\" is signed in a way that is too weak.");
                    if (!element.Certificate.RawDataMemory.Span.SequenceEqual(certificate.RawDataMemory.Span)) Strength(to, element.Certificate);
                }
                return PdfFinding.Yes;
            }
            if (forStamps && (wrong & ~X509ChainStatusFlags.NotTimeValid) == 0 && chain.ChainElements.Any(element => element.Certificate.NotAfter < at.LocalDateTime))
                return Say(to, PdfFinding.Unknown, who + " of the time stamp server, or one that it leads to, has run out since. NuxPdf reads no proofs that the time stamp was good before that, so it proves no time any more.");
            if ((wrong & ~X509ChainStatusFlags.NotTimeValid) == 0)
                return Say(to, proven is null ? PdfFinding.Unknown : PdfFinding.No, proven is null
                    ? who + " or one that it leads to is not valid now, and nothing proves that the signature was made while it was." + (unasked ? " It has a time stamp, which was not relied on: the program gave no TimestampRoots." : "")
                    : who + " or one that it leads to was not valid at the time of the time stamp.");
            if ((wrong & NoRoot) != 0)
            {
                // Where the way ends at a certificate that another one issued, that one is missing. It is no sign of anything good: whoever made the file wrote the name.
                var last = chain.ChainElements.Count == 0 ? certificate : chain.ChainElements[^1].Certificate;
                return Say(to, PdfFinding.No, who + " does not lead to a root that the program trusts" + (last.IssuerName.RawData.AsSpan().SequenceEqual(last.SubjectName.RawData) ? "."
                    : $": the certificate of the issuer \"{NameOf(last, issuer: true)}\" is neither in the file nor among those that the program gave."));
            }
            return Say(to, PdfFinding.No, $"{who} is not good ({wrong}).");
        }
        finally { foreach (var element in first.ChainElements.Concat(second.ChainElements)) element.Certificate.Dispose(); }

        // For documents (RFC 9336), for any use, for mail, and the two older ones of Adobe and Microsoft for documents.
        static bool ForDocuments(string? use) => use is "1.3.6.1.5.5.7.3.36" or "2.5.29.37.0" or "1.3.6.1.5.5.7.3.4" or "1.2.840.113583.1.1.5" or "1.3.6.1.4.1.311.10.3.12";
    }

    // ---- the message ----

    /// <summary>Whether the message holds a content (RFC 5652, 5.1 and 5.2).</summary>
    private static bool HasContent(byte[] message)
    {
        var all = new AsnReader(message, AsnEncodingRules.BER).ReadSequence();
        if (all.ReadObjectIdentifier() != SignedData) return true;
        var data = all.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0)).ReadSequence();
        data.ReadInteger();
        data.ReadSetOf();
        var content = data.ReadSequence();
        content.ReadObjectIdentifier();
        return content.HasData;
    }

    /// <summary>
    /// The same message, with its signature labelled as RSA alone in place of RSA with SHA-1. That means that the hash is the one which the message names for its bytes,
    /// and .NET checks it so.
    /// </summary>
    private static byte[] WithoutLabel(byte[] message)
    {
        byte[] copy = [.. message];
        var all = new AsnReader(copy, AsnEncodingRules.BER).ReadSequence();
        all.ReadObjectIdentifier();
        var data = all.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0)).ReadSequence();
        data.ReadInteger();
        data.ReadSetOf();
        data.ReadSequence();
        // The certificates and the lists of withdrawn ones have tags of their own.
        while (data.PeekTag().TagClass == TagClass.ContextSpecific) data.ReadEncodedValue();
        var signer = data.ReadSetOf().ReadSequence();
        signer.ReadInteger();
        signer.ReadEncodedValue();
        signer.ReadSequence();
        while (signer.PeekTag().TagClass == TagClass.ContextSpecific) signer.ReadEncodedValue();
        var label = signer.ReadSequence().PeekEncodedValue();
        if (AsnDecoder.ReadObjectIdentifier(label.Span, AsnEncodingRules.BER, out _) != RsaWithSha1 || !MemoryMarshal.TryGetArray(label, out var at) || !ReferenceEquals(at.Array, copy)) throw new CryptographicException();
        copy[at.Offset + at.Count - 1] = 1;
        return copy;
    }

    /// <summary>
    /// Whether the value of an RSA signature, opened with the key, is a hash of this kind in the one form that PKCS #1 has for it (RFC 8017, 9.2), to the last byte. .NET has checked
    /// it before. But how strictly depends on the system it runs on, and forms that were only nearly right have been used to forge signatures.
    /// </summary>
    internal static bool NamesExactly(HashAlgorithmName hash, byte[] signature, X509Certificate2 certificate)
    {
        int size = hash == HashAlgorithmName.SHA256 ? 32 : hash == HashAlgorithmName.SHA384 ? 48 : 64;
        // SEQUENCE { SEQUENCE { 2.16.840.1.101.3.4.2.x, NULL }, OCTET STRING }
        byte[] named = [0x30, (byte)(17 + size), 0x30, 13, 6, 9, 0x60, 0x86, 0x48, 1, 0x65, 3, 4, 2, (byte)(size == 32 ? 1 : size == 48 ? 2 : 3), 5, 0, 4, (byte)size];
        using var rsa = certificate.GetRSAPublicKey();
        if (rsa is null) return false;
        var key = rsa.ExportParameters(false);
        int length = key.Modulus!.Length, begin = length - size - named.Length;
        var (value, modulus) = (Number(signature), Number(key.Modulus));
        if (signature.Length != length || begin < 11 || value >= modulus) return false;
        byte[] bytes = BigInteger.ModPow(value, Number(key.Exponent!), modulus).ToByteArray(isUnsigned: true, isBigEndian: true), opened = new byte[length];
        bytes.CopyTo(opened, length - bytes.Length);
        return opened[0] == 0 && opened[1] == 1 && !opened.AsSpan(2, begin - 3).ContainsAnyExcept((byte)0xFF) && opened[begin - 1] == 0 && opened.AsSpan(begin, named.Length).SequenceEqual(named);

        static BigInteger Number(byte[] bytes) => new(bytes, isUnsigned: true, isBigEndian: true);
    }

    /// <summary>The one value of a signed attribute; null where it is not there. One that is there twice counts as wrong.</summary>
    private static AsnEncodedData? Attribute(SignerInfo signer, string oid)
    {
        var all = signer.SignedAttributes.Cast<CryptographicAttributeObject>().Where(one => one.Oid.Value == oid).ToList();
        return all.Count == 0 ? null : all is [{ Values.Count: 1 }] ? all[0].Values[0] : new AsnEncodedData([]);
    }

    private static byte[] Octets(AsnEncodedData value)
    {
        try { return AsnDecoder.ReadOctetString(value.RawData, AsnEncodingRules.BER, out _); }
        catch (AsnContentException) { return []; }
    }

    private static bool Is(AsnEncodedData value, string oid)
    {
        try { return AsnDecoder.ReadObjectIdentifier(value.RawData, AsnEncodingRules.BER, out _) == oid; }
        catch (AsnContentException) { return false; }
    }

    /// <summary>Whether the attribute that names the certificate (RFC 5035) names another one: two certificates can have the same key.</summary>
    private static bool NamesAnother(SignerInfo signer, X509Certificate2 certificate)
    {
        try
        {
            if (Attribute(signer, SigningCertificateV2) is { } newer)
            {
                var first = new AsnReader(newer.RawData, AsnEncodingRules.BER).ReadSequence().ReadSequence().ReadSequence();
                var hash = HashAlgorithmName.SHA256;
                if (first.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence)) hash = HashOf(first.ReadSequence().ReadObjectIdentifier()) ?? throw new AsnContentException();
                if (!first.ReadOctetString().AsSpan().SequenceEqual(CryptographicOperations.HashData(hash, certificate.RawData))) return true;
            }
            if (Attribute(signer, SigningCertificate) is { } older)
                return !new AsnReader(older.RawData, AsnEncodingRules.BER).ReadSequence().ReadSequence().ReadSequence().ReadOctetString().AsSpan().SequenceEqual(SHA1.HashData(certificate.RawData));
            return false;
        }
        catch (AsnContentException) { return true; }
    }
}

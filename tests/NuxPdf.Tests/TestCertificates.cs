using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;

/// <summary>Certificates for the tests, made up when they are asked for and never written to a disk.</summary>
internal static class TestCertificates
{
    private static readonly Dictionary<string, X509Certificate2> Made = [];

    /// <summary>A certificate that signed itself, for a key "RSA 2048", "P-256" and so on; the same one for the same name and key.</summary>
    public static X509Certificate2 Of(string name, string key = "P-256")
    {
        lock (Made) return Made.TryGetValue(name + key, out var made) ? made : Made[name + key] = New(name, key);
    }

    /// <summary>The same certificate without its private key, as a program has it whose key is elsewhere.</summary>
    public static X509Certificate2 PublicPart(X509Certificate2 certificate) => X509CertificateLoader.LoadCertificate(certificate.RawData);

    public static CertificateRequest Request(string name, string key)
    {
        if (key.StartsWith("RSA ", StringComparison.Ordinal)) return new CertificateRequest($"CN={name}", RSA.Create(int.Parse(key[4..])), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var curve = key switch { "P-256" => ECCurve.NamedCurves.nistP256, "P-384" => ECCurve.NamedCurves.nistP384, "P-521" => ECCurve.NamedCurves.nistP521, _ => ECCurve.CreateFromFriendlyName(key) };
        return new CertificateRequest($"CN={name}", ECDsa.Create(curve), HashAlgorithmName.SHA256);
    }

    public static X509Certificate2 New(string name, string key = "P-256", int fromDay = -1, int toDay = 30, X509KeyUsageFlags? use = X509KeyUsageFlags.DigitalSignature)
    {
        var request = Request(name, key);
        if (use is { } uses) request.CertificateExtensions.Add(new X509KeyUsageExtension(uses, critical: true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(fromDay), DateTimeOffset.UtcNow.AddDays(toDay));
    }

    /// <summary>A certificate from a file (PFX) that holds the private key of another one.</summary>
    public static X509Certificate2 WithTheKeyOf(X509Certificate2 certificate, X509Certificate2 other)
    {
        var both = new Pkcs12SafeContents();
        var id = new Pkcs9LocalKeyId([1]);
        both.AddCertificate(PublicPart(certificate)).Attributes.Add(id);
        both.AddShroudedKey((AsymmetricAlgorithm?)other.GetRSAPrivateKey() ?? other.GetECDsaPrivateKey()!, "x", new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000)).Attributes.Add(id);
        var file = new Pkcs12Builder();
        file.AddSafeContentsUnencrypted(both);
        file.SealWithMac("x", HashAlgorithmName.SHA256, 1000);
        return X509CertificateLoader.LoadPkcs12(file.Encode(), "x");
    }

    /// <summary>What a key service does: signs a hash with the key, which the program does not have.</summary>
    public static byte[] SignHash(X509Certificate2 certificate, ReadOnlySpan<byte> hash, DSASignatureFormat form = DSASignatureFormat.IeeeP1363FixedFieldConcatenation, RSASignaturePadding? padding = null)
    {
        using var rsa = certificate.GetRSAPrivateKey();
        if (rsa is not null) return rsa.SignHash(hash, HashAlgorithmName.SHA256, padding ?? RSASignaturePadding.Pkcs1);
        using var ec = certificate.GetECDsaPrivateKey()!;
        return ec.SignHash(hash, form);
    }
}

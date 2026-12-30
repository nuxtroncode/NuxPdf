using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using NuxPdf.Forms;

namespace NuxPdf.Signing;

/// <summary>
/// Signs PDF files with a certificate. The signature is added to the end of the file and no byte of the file changes, so
/// the signatures that it has stay valid. It is of the kind PAdES B-B, and with a <see cref="Timestamp"/> B-T (ETSI EN 319 142-1).
/// </summary>
/// <remarks>
/// <para>
/// Give it a finished file: a document made with NuxPdf is saved first, then signed. Saving a signed file with
/// <see cref="PdfDocument.Save(string)"/> afterwards breaks its signatures.
/// </para>
/// <para>
/// <b>What a signature shows.</b> That the file was not changed since, and which certificate signed it. Without a
/// <see cref="Timestamp"/> the date is what the clock of this computer said, and nobody vouches for it: once the certificate has run out or
/// was withdrawn, a viewer can no longer tell whether it was good on the day, and may stop calling the signature
/// valid. With a time stamp the server vouches for the time, to those who trust it. It does not hold the proofs about the certificates, which a viewer still has to find years later. Whether a signature binds anybody is a question of law and of the certificate, and NuxPdf says nothing about it.
/// </para>
/// <para>
/// <b>What is signed.</b> The file as it is, with all that is in it. NuxPdf does not look for content that was prepared to
/// look different later. Before you sign a file that came from somebody else, open it with NuxPdf and save it, which leaves out what nothing refers to, and look at the result.
/// </para>
/// <para>
/// Every signed file is read back and checked before it is given out. A signer can be used for many files, by one thread at a time. It does not dispose of the certificate.
/// </para>
/// <para>
/// It does not work in a browser (Blazor WebAssembly), where .NET has neither certificates nor signatures. Sign on a server.
/// </para>
/// </remarks>
[UnsupportedOSPlatform("browser")]
public sealed class PdfSigner
{
    private readonly X509Certificate2 _certificate;
    private readonly Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>>? _signHash;

    /// <summary>What both of the others do first. The tests call it to see what it says in a browser.</summary>
    internal PdfSigner(bool inABrowser)
    {
        if (inABrowser)
            throw new PdfNotSupportedException($"NuxPdf cannot sign in a browser (Blazor WebAssembly), also not with a key that is elsewhere: .NET has neither certificates nor signatures there. The PDF can be made in the browser. Sign it {Crypto.OnAServer}.");
        _certificate = null!;
    }

    /// <summary>Signs with a certificate that has its private key, from a file with both (PFX) or from the store of the system.</summary>
    /// <param name="certificate">The certificate. Its key is RSA with 2,048 bits or more, or ECDSA on the curve P-256, P-384 or P-521.</param>
    /// <exception cref="ArgumentException">The certificate has no private key with it, or a key of another kind.</exception>
    /// <exception cref="InvalidOperationException">The program has NuxPdf in another version than NuxPdf.Signing.</exception>
    /// <exception cref="PdfNotSupportedException">The program runs in a browser (Blazor WebAssembly).</exception>
    public PdfSigner(X509Certificate2 certificate) : this(OperatingSystem.IsBrowser())
    {
        ArgumentNullException.ThrowIfNull(certificate);
        SameVersion.Require();
        SignatureMessage.RequireKnownKey(certificate);
        if (!certificate.HasPrivateKey) throw new ArgumentException("The certificate has no private key with it. Load it from a file that has both (PFX), or give a function that signs with the key where it is.", nameof(certificate));
        _certificate = certificate;
    }

    /// <summary>Signs with a key that is not in the program, for example in a key service.</summary>
    /// <param name="certificate">The certificate, without its private key.</param>
    /// <param name="signHash">
    /// Is given a hash and returns the signature of it. The hash is SHA-256, and SHA-384 or SHA-512 for a key on the curve P-384 or P-521.
    /// An RSA key signs with the padding of PKCS #1 v1.5. The signature of an ECDSA key can be in either of its two forms: DER, or the two numbers one after the other.
    /// It is called once for each file, and what it returns is checked against the certificate.
    /// </param>
    /// <exception cref="ArgumentException">The certificate has a key of another kind than RSA with 2,048 bits or more, or ECDSA on P-256, P-384 or P-521.</exception>
    /// <exception cref="InvalidOperationException">The program has NuxPdf in another version than NuxPdf.Signing.</exception>
    /// <exception cref="PdfNotSupportedException">The program runs in a browser (Blazor WebAssembly).</exception>
    public PdfSigner(X509Certificate2 certificate, Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> signHash) : this(OperatingSystem.IsBrowser())
    {
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentNullException.ThrowIfNull(signHash);
        SameVersion.Require();
        SignatureMessage.RequireKnownKey(certificate);
        (_certificate, _signHash) = (certificate, signHash);
    }

    /// <summary>
    /// The certificates between that of the signer and the root, which go into the file, so that a viewer can follow them
    /// to an issuer it trusts. NuxPdf does not look for them, neither on this computer nor on the network.
    /// </summary>
    public X509Certificate2Collection OtherCertificates { get; } = [];

    /// <summary>Why the document is signed, as "I agree". Null for no reason.</summary>
    public string? Reason { get; set; }

    /// <summary>Where the document is signed, as "Dublin". Null for no place.</summary>
    public string? Location { get; set; }

    /// <summary>
    /// The full name of the signature field to sign: an empty one that the file has, or, where it has no empty one at all, a new one.
    /// Where it has empty ones and none of that name, signing throws <see cref="ArgumentException"/>, which names them.
    /// Null for a new one with a name that is free. In a certified file only the fields that it has can be signed.
    /// </summary>
    public string? FieldName { get; set; }

    /// <summary>Where a new signature field shows. Null for a signature that shows on no page. A field that the file has keeps its place, so no box can be given for it.</summary>
    public PdfSignatureBox? Box { get; set; }

    /// <summary>
    /// The password of a protected file. The file stays protected as it is. With the owner password every protected file can be signed, and with the user password one that permits it: filling in the form
    /// for a field that it has, annotating and modifying for a new one.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    /// Gets a time stamp for the signature from a server that you choose, which vouches for the time (PAdES B-T). The function is given a question,
    /// posts it to the server as <c>application/timestamp-query</c> (RFC 3161), and returns the bytes of the answer. Null for no time stamp.
    /// </summary>
    /// <remarks>
    /// <para>
    /// NuxPdf never goes online, so the function does: give it a time limit. It takes <see cref="SignAsync"/>, is called once for each file, and is given a hash of the signature and nothing of the file.
    /// The file gets about 32,000 bytes larger.
    /// </para>
    /// <para>
    /// The answer is refused unless it is for this signature and this question, has 16,000 bytes at most, is signed with a certificate that is for time stamps alone, and has a time
    /// from 5 minutes before the question to an hour after the clock of this computer. Then there is an exception and no file. Whether others trust the server, NuxPdf cannot tell.
    /// </para>
    /// <para>The date that a <see cref="Box"/> shows is that of this computer all the same: it is drawn before the server is asked.</para>
    /// </remarks>
    public Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>>? Timestamp { get; set; }

    /// <summary>Signs a file that is in memory.</summary>
    /// <param name="pdf">The file. The array is not changed.</param>
    /// <returns>The signed file: the bytes that were given, and the signature after them.</returns>
    /// <exception cref="PdfFormatException">The file is damaged at a place that signing needs. A signature can be added only to a file that is in order.</exception>
    /// <exception cref="PdfPasswordException">The password is missing or wrong, or the file does not permit signing without its owner password.</exception>
    /// <exception cref="PdfNotSupportedException">The file cannot be signed as it is: a signature that it has forbids another, or viewers would show it differently afterwards.</exception>
    /// <exception cref="ArgumentException">The file has empty signature fields, and none is called <see cref="FieldName"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// The settings do not fit the file, such as a field that is signed or a box that is not on the page. Or the certificate is not valid today
    /// or not for signing. Or the key is outside of the program, or there is a <see cref="Timestamp"/> to get: call <see cref="SignAsync"/>.
    /// </exception>
    /// <exception cref="System.Security.Cryptography.CryptographicException">The key could not be used: what holds it, such as a card or the store of the system, failed or refused, or would have to ask for a PIN.</exception>
    public byte[] Sign(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (_signHash is not null) throw new InvalidOperationException($"The key of this signer is outside of the program, and to wait for it takes {nameof(SignAsync)}.");
        if (Timestamp is not null) throw new InvalidOperationException($"The signer gets a time stamp ({nameof(Timestamp)}), and to wait for it takes {nameof(SignAsync)}.");
        var (prepared, message) = Prepare(pdf);
        return prepared.Finish(message.Make(prepared.Content), message.Verify);
    }

    /// <summary>
    /// Signs a file and writes the signed one. It is written whole or not at all, as <see cref="PdfDocument.Save(string)"/> does it.
    /// </summary>
    /// <param name="path">The file to sign.</param>
    /// <param name="signedPath">The file to write. One that is there is replaced; it can be the same as the first.</param>
    /// <exception cref="PdfFormatException">See <see cref="Sign(byte[])"/>.</exception>
    /// <exception cref="PdfPasswordException">See <see cref="Sign(byte[])"/>.</exception>
    /// <exception cref="PdfNotSupportedException">See <see cref="Sign(byte[])"/>.</exception>
    /// <exception cref="ArgumentException">See <see cref="Sign(byte[])"/>.</exception>
    /// <exception cref="InvalidOperationException">See <see cref="Sign(byte[])"/>.</exception>
    /// <exception cref="System.Security.Cryptography.CryptographicException">See <see cref="Sign(byte[])"/>.</exception>
    public void Sign(string path, string signedPath)
    {
        string from = PdfDocument.FullPath(path), to = PdfDocument.FullPath(signedPath);
        PdfDocument.WriteFile(to, [Sign(File.ReadAllBytes(from))]);
    }

    /// <summary>Signs a file that is in memory, with a key that can be outside of the program.</summary>
    /// <param name="pdf">The file. The array is not changed, and must not be until the task has ended.</param>
    /// <param name="cancellationToken">Ends the work. It is passed on to the function that signs and to <see cref="Timestamp"/>.</param>
    /// <returns>The signed file: the bytes that were given, and the signature after them.</returns>
    /// <exception cref="PdfFormatException">See <see cref="Sign(byte[])"/>.</exception>
    /// <exception cref="PdfPasswordException">See <see cref="Sign(byte[])"/>.</exception>
    /// <exception cref="PdfNotSupportedException">See <see cref="Sign(byte[])"/>.</exception>
    /// <exception cref="ArgumentException">See <see cref="Sign(byte[])"/>.</exception>
    /// <exception cref="InvalidOperationException">See <see cref="Sign(byte[])"/>. Or the function returned something else than the signature of the hash by the key of the certificate, or <see cref="Timestamp"/> something else than a time stamp for it.</exception>
    /// <exception cref="System.Security.Cryptography.CryptographicException">See <see cref="Sign(byte[])"/>. What the functions throw comes through as it is.</exception>
    /// <exception cref="OperationCanceledException">The work was cancelled.</exception>
    public Task<byte[]> SignAsync(byte[] pdf, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        return Core();

        async Task<byte[]> Core()
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stamp = Timestamp;
            var (prepared, message) = Prepare(pdf);
            byte[] made = _signHash is null ? message.Make(prepared.Content) : await message.MakeAsync(prepared.Content, _signHash, cancellationToken).ConfigureAwait(false);
            if (stamp is not null) made = await message.StampAsync(made, stamp, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return prepared.Finish(made, message.Verify);
        }
    }

    /// <summary>Everything that the settings say is read here, so a change of them while the key is waited for does nothing.</summary>
    private (PreparedSignature, SignatureMessage) Prepare(byte[] pdf)
    {
        var message = new SignatureMessage(_certificate, OtherCertificates);
        message.RequireUsable(DateTime.Now);
        string name = _certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
        return (new PreparedSignature(pdf, new SignatureWanted(name.Length > 0 ? name : _certificate.Subject, message.Room + (Timestamp is null ? 0 : TimeStampAnswer.Room))
        {
            Password = Password, Reason = Reason, Location = Location, FieldName = FieldName,
            PageIndex = Box?.PageIndex ?? 0, Area = Box?.Area, Draw = Box?.Draw,
        }), message);
    }
}

using System.Security.Cryptography.X509Certificates;

namespace NuxPdf.Signing;

/// <summary>The answer to one question about a signature. What could not be found out is <see cref="Unknown"/>, never yes and never no.</summary>
public enum PdfFinding
{
    /// <summary>It could not be found out. Treat it as you treat <see cref="No"/>, and tell people the difference.</summary>
    Unknown,
    /// <summary>Yes.</summary>
    Yes,
    /// <summary>No.</summary>
    No,
}

/// <summary>What was added to a file after a signature was made. Later versions may have more: ask for a value with <see cref="Enum.HasFlag"/>, and take what you do not know for a change.</summary>
[Flags]
public enum PdfSignatureChanges
{
    /// <summary>Nothing that changes the document.</summary>
    None = 0,
    /// <summary>Further signatures, each with a check of its own in the report. Their boxes can cover what a page shows.</summary>
    Signatures = 1,
    /// <summary>Time stamps for the whole file, and the certificates and answers of issuers that a checker needs years later.</summary>
    Proofs = 2,
    /// <summary>Form fields were filled in, or the form got fonts or defaults that a field or a text box could be drawn with. Whether a field shows the value that it has is not compared.</summary>
    Fields = 4,
    /// <summary>Comments were added, with their tags for screen readers, or changed or removed. A comment can cover what a page shows, and look like a part of it.</summary>
    Comments = 8,
    /// <summary>
    /// The title, the author, the language, a claim to be PDF/A or PDF/UA or another property of the document. The date of the last change, the name of the program that saved
    /// (Producer) and the number of the version in the XMP are not named: programs write them anew with every signature.
    /// </summary>
    Properties = 16,
    /// <summary>Anything else, such as pages or what they show, or something that could not be judged.</summary>
    Other = 32,
}

/// <summary>What was found out about one signature of a file, or about one time stamp for a whole file.</summary>
public sealed class PdfCheckedSignature
{
    internal PdfCheckedSignature(string fieldName) => FieldName = fieldName;
    internal readonly List<string> Found = [], Told = [];

    /// <summary>The full name of the signature field. Empty for a signature that no field of the form has.</summary>
    public string FieldName { get; }

    /// <summary>Whether this is a time stamp for the whole file (DocTimeStamp). It says when the file existed, and nothing about who agreed to it.</summary>
    public bool IsTimestamp { get; internal set; }

    /// <summary>
    /// Whether the signature fits the bytes that it is for, and these are the file from its first byte to <see cref="SignedLength"/> without a gap other
    /// than the signature itself. Yes says nothing about who signed, and nothing about what was added after them.
    /// </summary>
    public PdfFinding FitsTheBytes { get; internal set; }

    /// <summary>
    /// How many bytes at the beginning of the file the signature is for: <c>pdf[..SignedLength]</c> is the document that was signed, as the signer had it.
    /// 0 where the signature does not say it in a way that can be used.
    /// </summary>
    public int SignedLength { get; internal set; }

    /// <summary>What was added to the file since. <see cref="PdfSignatureChanges.Other"/> where it could not be judged.</summary>
    public PdfSignatureChanges Changes { get; internal set; }

    /// <summary>Whether this signature allows what was added (its certification and the fields it locks). Unknown where it says nothing of such a change.</summary>
    public PdfFinding ChangesPermitted { get; internal set; }

    /// <summary>The certificate of who signed. Its name is worth something only where <see cref="FitsTheBytes"/> and <see cref="Trusted"/> are both yes. Null where none was found.</summary>
    public X509Certificate2? Certificate { get; internal set; }

    /// <summary>
    /// Whether the certificate leads to a root that the program gave, and was valid at <see cref="ProvenTime"/>, or, without one, is valid now.
    /// Whether it was withdrawn is not known: NuxPdf never goes online.
    /// </summary>
    public PdfFinding Trusted { get; internal set; }

    /// <summary>Whether the algorithms and keys are strong enough today, in the signature and in the certificates that lead to the root.</summary>
    public PdfFinding StrongAlgorithms { get; internal set; }

    /// <summary>The time that the signer's own computer stated. Nobody vouches for it. Null where there is none.</summary>
    public DateTimeOffset? StatedTime { get; internal set; }

    /// <summary>The time of a time stamp that fits and that the program trusts (<see cref="PdfSignatureChecker.TimestampRoots"/>). Null in every other case.</summary>
    public DateTimeOffset? ProvenTime { get; internal set; }

    /// <summary>Why this signature is not to be relied on, in words. Empty where there is nothing to say against it.</summary>
    public IReadOnlyList<string> Problems => Found;
}

/// <summary>
/// What was found out about the signatures of a file. <see cref="Problems"/> is empty only for a file that has a signature and where nothing speaks against any of them.
/// Then look at who signed: <see cref="PdfCheckedSignature.Certificate"/>.
/// </summary>
public sealed class PdfSignatureReport
{
    internal PdfSignatureReport(IReadOnlyList<PdfCheckedSignature> signatures, IReadOnlyList<string> problems, IReadOnlyList<string> notes) => (Signatures, Problems, Notes) = (signatures, problems, notes);

    /// <summary>The signatures and the time stamps for the whole file, in the order they were made.</summary>
    public IReadOnlyList<PdfCheckedSignature> Signatures { get; }

    /// <summary>Everything that speaks against relying on the file, those of each signature too. A file without a signature has a problem.</summary>
    public IReadOnlyList<string> Problems { get; }

    /// <summary>
    /// What is worth knowing and speaks against nothing: that the file was saved again after it was signed, that a signature names a wrong algorithm, or that it has a time stamp
    /// and <see cref="PdfSignatureChecker.TimestampRoots"/> is empty. Show them to people, and refuse no file for them. A file is not good because it has none.
    /// </summary>
    public IReadOnlyList<string> Notes { get; }
}

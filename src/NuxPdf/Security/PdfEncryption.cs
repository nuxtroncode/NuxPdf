using System.Security.Cryptography;
using System.Text;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// Thrown when a PDF needs a password that was not given or is wrong: to open it, or, for a document that was opened
/// without its owner password, to save it or to copy its pages.
/// </summary>
/// <remarks>
/// <para>The methods named Open and OpenAsync of <see cref="PdfDocument"/> throw it when the file does not open with the
/// password. Ask for the password again.</para>
/// <para>The Save methods, <see cref="PdfDocument.ToArray"/>, <see cref="PdfDocument.ImportPages(PdfDocument, int, int)"/> and
/// <see cref="PdfDocument.Merge(PdfDocument[])"/> throw it when the file did open, with its user password or with none,
/// and the owner password is needed. <see cref="PdfSecurity.HasOwnerAccess"/> is false for such a document, so a
/// program can ask as soon as it has opened the file. A file that opens without a password needs it only for what its
/// permissions do not allow, and the message names the permission. A form that the file permits to fill in is saved without it,
/// with nothing but the values of fields changed: see <see cref="PdfSecurity"/>.</para>
/// </remarks>
public sealed class PdfPasswordException : PdfException
{
    /// <summary>
    /// Makes the exception with a message. NuxPdf throws it; a program needs this only to throw one itself, as in a
    /// test.
    /// </summary>
    public PdfPasswordException(string message) : base(message) { }
    /// <summary>Makes the exception with a message and the exception that was the cause of it.</summary>
    public PdfPasswordException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>What people who open a protected document with the user password may do.</summary>
[Flags]
public enum PdfPermissions
{
    /// <summary>Nothing but opening the document and reading it on screen.</summary>
    None = 0,
    /// <summary>
    /// Print the document. Without <see cref="PrintHighQuality"/> a viewer may print it only at a low quality.
    /// </summary>
    Print = 1 << 2,
    /// <summary>
    /// Change the document in ways the other permissions do not name, such as editing the text of a page.
    /// </summary>
    Modify = 1 << 3,
    /// <summary>Copy text and pictures out of the document.</summary>
    CopyContent = 1 << 4,
    /// <summary>
    /// Add and change comments, and fill in form fields. <see cref="FillForms"/> allows only the second.
    /// </summary>
    Annotate = 1 << 5,
    /// <summary>Fill in the form fields that are there and sign, also without <see cref="Annotate"/>.</summary>
    FillForms = 1 << 8,
    /// <summary>
    /// Read the text out for screen readers and other aids, also without <see cref="CopyContent"/>. Leave it in:
    /// without it a viewer may keep the text from a person who needs it read aloud.
    /// </summary>
    ExtractForAccessibility = 1 << 9,
    /// <summary>Insert, turn and remove pages and change bookmarks, also without <see cref="Modify"/>.</summary>
    Assemble = 1 << 10,
    /// <summary>Print at full quality. It means something only together with <see cref="Print"/>.</summary>
    PrintHighQuality = 1 << 11,
    /// <summary>
    /// All of the above, which is what <see cref="PdfSecurity.Encrypt"/> allows unless it is told otherwise.
    /// </summary>
    All = Print | Modify | CopyContent | Annotate | FillForms | ExtractForAccessibility | Assemble | PrintHighQuality,
}

/// <summary>How the strings and streams of a protected file are encrypted.</summary>
public enum PdfEncryptionAlgorithm
{
    /// <summary>Not encrypted: the file was not protected, or its protection encrypts nothing.</summary>
    None,
    /// <summary>RC4, with a key of 40 to 128 bits. It no longer keeps a file's content secret.</summary>
    Rc4,
    /// <summary>AES with a key of 128 bits.</summary>
    Aes128,
    /// <summary>AES with a key of 256 bits.</summary>
    Aes256,
}

/// <summary>Password protection of a document: how the file was protected, and how it is protected when it is saved.</summary>
/// <remarks>
/// <para>A document opened from a protected file is saved with that protection: the same user and owner
/// passwords, the same permissions and the same kind of encryption (<see cref="Algorithm"/> and
/// <see cref="KeyLength"/>). <see cref="Encrypt"/> replaces it with AES-256 and passwords of your choice;
/// <see cref="RemoveEncryption"/> saves the document without protection. A document that was made here, or
/// opened from a file that was not protected, is saved without protection unless <see cref="Encrypt"/> is
/// called.</para>
/// <para>Protection belongs to the document that is saved, never to pages. A document that received pages of a
/// protected file that its own protection does not cover is not saved until <see cref="Encrypt"/> or
/// <see cref="RemoveEncryption"/> is called: see <see cref="PdfDocument.ImportPages(PdfDocument, int, int)"/>.</para>
/// <para><b>A file that opens without a password</b> goes by its permissions when it was opened so. Copying its pages takes
/// <see cref="PdfPermissions.CopyContent"/>. It is saved, under the protection it has, with the changes it permits:
/// <see cref="PdfPermissions.FillForms"/> or <see cref="PdfPermissions.Annotate"/> for the values of fields,
/// <see cref="PdfPermissions.Annotate"/> for comments, <see cref="PdfPermissions.Assemble"/> for adding, removing, moving and turning
/// pages and for bookmarks, <see cref="PdfPermissions.Modify"/> for everything else, and both <see cref="PdfPermissions.Modify"/> and
/// <see cref="PdfPermissions.Annotate"/> for new fields and for links. To replace the protection or take it off always takes the owner password.</para>
/// <para>The pages of a file that was opened with a user password are copied, and it is saved, only with its owner password, with one exception.</para>
/// <para><b>Filling in a form without the owner password.</b> Many forms are published so that everybody can
/// open them and nobody but the publisher can change them, and permit filling in. Such a document is saved when
/// the file permits filling in its form (<see cref="PdfPermissions.FillForms"/> or
/// <see cref="PdfPermissions.Annotate"/> in <see cref="Permissions"/>) and nothing but the values of fields was
/// changed, by <see cref="PdfFormField.SetValue"/> and <see cref="PdfFormField.SetChecked"/>. The copy keeps the
/// protection of the file: the same passwords, permissions and kind of encryption. Everything else is refused when
/// the document is saved, as before, whatever way it was done, the dictionaries of the document included:
/// drawing on a page, flattening the form, adding, moving, removing or importing pages, bookmarks, the document
/// information, attachments, setting a field that the file marks as read-only, and another protection or none.
/// So is a file that is signed or certified, as saving would break the signature, and a file that had to be
/// repaired to be read (<see cref="PdfDocument.Warnings"/>), as the copy would differ from the file in more than
/// the values. To tell, saving reads the file a second time, repeats the calls that set fields on it, and
/// compares what the two would write. One such save takes nearly twice as long as one with the owner password, and
/// needs memory for the file once more while it lasts, about twice the size of the file for AES-256. To fill in one
/// form for many people, one document can be set and saved for each: from its second save on, a document keeps that
/// second reading in memory, until <see cref="PdfDocument.Dispose"/> or its end, and a save takes the same time
/// however many came before it. A value stays until it is set again. Only reading <see cref="PdfPage.Graphics"/> or
/// <see cref="PdfDocument.Structure"/> counts as a change. The rule
/// holds for a document that one thread uses at a time, like everything else of a document: a program that
/// changes the document from another thread while it is being saved is not covered by it.</para>
/// </remarks>
public sealed class PdfSecurity
{
    // A document makes its own, which is PdfDocument.Security.
    internal PdfSecurity() { }

    /// <summary>For the tests: saving does as it does in a browser, where .NET has no AES.</summary>
    internal bool AsInABrowser { get; set; }

    internal string? UserPassword, OwnerPassword;
    internal PdfPermissions NewPermissions;

    // What the next save writes: the protection the file was opened with (Keep), the protection Encrypt asked for
    // (Replace), none because RemoveEncryption asked for that (Remove), or none because there never was any (None).
    private enum Plan { None, Keep, Replace, Remove }
    private Plan _plan;
    // The protection of the file that was opened, as the reader holds it.
    private Decryptor? _opened;
    // What stands for the protection Encrypt asked for: passwords of its own, which match no other.
    private object? _replacement;
    // The protections of the pages this document received that its own does not cover: Decryptor.Identity of their
    // file, or what stands for an Encrypt. Saving is refused while there are any, until Encrypt or RemoveEncryption.
    private HashSet<object>? _undecided;

    /// <summary>True when the file that was opened was encrypted.</summary>
    public bool WasEncrypted { get; internal set; }
    /// <summary>
    /// True when the file was opened with its owner password (or was not protected at all). Without it a file that opens
    /// without a password can be copied from and changed as its permissions allow. The pages of any other
    /// cannot be copied into another document, and it can be saved only with form fields filled in,
    /// where the file permits that: see the remarks of <see cref="PdfSecurity"/>.
    /// </summary>
    public bool HasOwnerAccess { get; internal set; } = true;
    /// <summary>
    /// The permissions of the file that was opened: what a viewer lets a person do who opens it with the user
    /// password. <see cref="PdfPermissions.All"/> for a file that was not protected.
    /// </summary>
    /// <remarks>
    /// A file of the oldest kind (RC4 with a key of 40 bits, security handler revision 2) has four permissions:
    /// <see cref="PdfPermissions.Print"/>, <see cref="PdfPermissions.Modify"/>, <see cref="PdfPermissions.CopyContent"/>
    /// and <see cref="PdfPermissions.Annotate"/>. What the other four name goes with them there, and is reported
    /// with them: <see cref="PdfPermissions.PrintHighQuality"/> with printing, <see cref="PdfPermissions.Assemble"/>
    /// with modifying, <see cref="PdfPermissions.ExtractForAccessibility"/> with copying and
    /// <see cref="PdfPermissions.FillForms"/> with annotating. A file protected with AES-256 holds its permissions
    /// twice, in the clear and encrypted with the key of the file. Where the two differ, the encrypted ones are
    /// reported, and <see cref="PdfDocument.Warnings"/> says so.
    /// </remarks>
    public PdfPermissions Permissions { get; internal set; } = PdfPermissions.All;
    /// <summary>
    /// How the file that was opened is encrypted: <see cref="PdfEncryptionAlgorithm.None"/> for a file that was not
    /// protected and for a document that was made here. Like <see cref="Permissions"/> it describes the file that
    /// was opened, and it does not change when <see cref="Encrypt"/> or <see cref="RemoveEncryption"/> is called.
    /// Saving keeps it unless one of them is: check it, and call <see cref="Encrypt"/>, to move a file protected
    /// with RC4 to AES-256.
    /// </summary>
    public PdfEncryptionAlgorithm Algorithm { get; private set; }
    /// <summary>The length in bits of the key of the file that was opened, 40 to 256; 0 where <see cref="Algorithm"/> is <see cref="PdfEncryptionAlgorithm.None"/>.</summary>
    public int KeyLength { get; private set; }
    /// <summary>
    /// True when the document will be encrypted when it is saved: it was opened from a protected file and neither
    /// <see cref="RemoveEncryption"/> nor <see cref="Encrypt"/> was called, or <see cref="Encrypt"/> was called last.
    /// </summary>
    public bool WillEncrypt => _plan is Plan.Keep or Plan.Replace;

    /// <summary>Whether <see cref="Encrypt"/> was called without the permission that software which reads aloud goes by.</summary>
    internal bool ShutsOutAssistiveSoftware => _plan is Plan.Replace && !NewPermissions.HasFlag(PdfPermissions.ExtractForAccessibility);

    /// <summary>Takes over the protection of the file the document was opened from, which saving keeps.</summary>
    internal void Opened(Decryptor? decryptor)
    {
        if (decryptor is null) return;
        _opened = decryptor;
        _plan = Plan.Keep;
        Algorithm = decryptor.Algorithm;
        KeyLength = Algorithm == PdfEncryptionAlgorithm.None ? 0 : decryptor.KeyBits;
    }

    /// <summary>
    /// Encrypts the document with AES-256 when it is saved, in place of any protection the file had. Viewers ask
    /// for the user password to open it (leave it empty to let anyone open it) and apply the permissions; the owner
    /// password lifts them.
    /// </summary>
    /// <remarks>
    /// <para>A document that was opened without its owner password is not saved after this call: its protection cannot be replaced.</para>
    /// <para>Characters that can be typed in several ways, such as an é that is one character or two, are put into the one spelling
    /// that the PDF standard asks for (SASLprep, RFC 4013), so that the file opens with each of them. A password that has no such
    /// spelling, as with a control character in it, is used as it is.</para>
    /// <para>In a browser (Blazor WebAssembly) saving throws <see cref="PdfNotSupportedException"/> after this call: .NET has no AES there. Protect the document on a server.</para>
    /// </remarks>
    /// <param name="userPassword">The password that opens the file; empty, or null, lets anyone open it. At most 127 bytes
    /// in UTF-8, which is 127 letters of English and fewer of other languages.</param>
    /// <param name="ownerPassword">The password that gives full access. Required. At most 127 bytes in UTF-8 too.</param>
    /// <param name="permissions">What a viewer lets a person who opens the file with the user password do.</param>
    /// <exception cref="ArgumentException"><paramref name="ownerPassword"/> is null or empty, or one of the passwords is longer
    /// than 127 bytes in UTF-8. The protection of the document stays as it was.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var pdf = PdfDocument.Open("a.pdf");
    /// pdf.Security.Encrypt("open-me", "change-me", PdfPermissions.Print | PdfPermissions.ExtractForAccessibility);
    /// pdf.Save("protected.pdf");
    /// </code>
    /// </example>
    public void Encrypt(string userPassword, string ownerPassword, PdfPermissions permissions = PdfPermissions.All)
    {
        if (string.IsNullOrEmpty(ownerPassword))
            throw new ArgumentException($"An owner password is required, and {nameof(ownerPassword)} is null or empty. It is what lifts the restrictions, so give one that differs from the user password.", nameof(ownerPassword));
        RefuseTooLong(userPassword ?? "", nameof(userPassword));
        RefuseTooLong(ownerPassword, nameof(ownerPassword));
        UserPassword = userPassword ?? "";
        OwnerPassword = ownerPassword;
        NewPermissions = permissions;
        _plan = Plan.Replace;
        _replacement = new object();
        _undecided = null;
    }

    private static void RefuseTooLong(string password, string parameter)
    {
        int length = Encoding.UTF8.GetByteCount(Crypto.Spelled(password));
        if (length > Crypto.LongestPassword)
            throw new ArgumentException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"The password is {length} bytes long in UTF-8, and a PDF takes {Crypto.LongestPassword} at most: what comes after them would protect nothing. An English letter is 1 byte, other characters are 2 to 4."), parameter);
    }

    /// <summary>
    /// Saves the document without protection: the protection of the file it was opened from is taken off, and
    /// what <see cref="Encrypt"/> asked for is forgotten. A document that was opened without its owner password is
    /// not saved after this call: its protection cannot be taken off.
    /// </summary>
    public void RemoveEncryption()
    {
        UserPassword = OwnerPassword = null;
        _plan = Plan.Remove;
        _undecided = null;
    }

    /// <summary>
    /// The protections the pages of this document are under, as another document receives them: none once
    /// <see cref="RemoveEncryption"/> was called; the protection of the file it was opened from, or the one
    /// <see cref="Encrypt"/> asked for; and those of pages it received and has not decided on.
    /// </summary>
    private IEnumerable<object> OfPages()
    {
        if (_plan == Plan.Keep) yield return _opened!.Identity;
        if (_plan == Plan.Replace) yield return _replacement!;
        foreach (var protection in _undecided ?? []) yield return protection;
    }

    /// <summary>
    /// Takes note of pages that are imported from <paramref name="source"/>, before they are. They come under the
    /// protection of this document where <see cref="Encrypt"/> or <see cref="RemoveEncryption"/> was called, and,
    /// where it keeps the protection of its file, when they are under that same protection or none. Any other
    /// protection makes saving ask for one of the two calls.
    /// </summary>
    internal void Receives(PdfSecurity source)
    {
        if (_plan is Plan.Replace or Plan.Remove) return;
        foreach (var protection in source.OfPages().ToList())
            if (!(_plan == Plan.Keep && protection.Equals(_opened!.Identity)))
                (_undecided ??= new HashSet<object>()).Add(protection);
    }

    /// <summary>Refuses a save that would write pages of a protected file under no protection, or under another, that nobody asked for.</summary>
    /// <exception cref="InvalidOperationException">Such pages were imported, and neither of the two calls was made since.</exception>
    internal void RequireDecided()
    {
        if (_undecided is { Count: > 0 } && !HasOwnerAccess)
            throw new InvalidOperationException("Pages of a file that is protected in another way were imported into this document, which keeps its own protection because it was opened without its owner password. Open it with that password, or import the pages of both into a new document.");
        if (_undecided is { Count: > 0 })
            throw new InvalidOperationException($"Pages of a protected file were imported into this document, and nothing says how the result is to be protected. Call {nameof(PdfDocument.Security)}.{nameof(Encrypt)}(...) to protect it with passwords of your choice, or {nameof(PdfDocument.Security)}.{nameof(RemoveEncryption)}() to save it without protection.");
    }

    /// <summary>
    /// The one place that makes the exception for what a document opened without its owner password may not do:
    /// copying its pages out, and saving it when that is not allowed.
    /// </summary>
    /// <param name="rest">What follows the sentence that says how the document was opened.</param>
    /// <param name="cause">The exception that told of it, if one did.</param>
    private static PdfPasswordException WithoutOwner(string rest, Exception? cause = null)
    {
        string message = $"This document is protected and was opened without its owner password. {rest}";
        return cause is null ? new(message) : new(message, cause);
    }

    /// <summary>
    /// The file goes by its permissions: anyone can open it, and it was opened so, without a password. One that was opened
    /// with a user password goes by its owner password alone, but for filling in its form.
    /// </summary>
    private bool GoesByPermissions => !HasOwnerAccess && _opened is { OpenedByAnyone: true };

    /// <summary>Refuses to copy pages or text out of a file that was opened without its owner password, unless its permissions allow it.</summary>
    /// <exception cref="PdfPasswordException">The document was opened without its owner password, and copying is not permitted.</exception>
    internal void RequirePermissionToCopy(string action)
    {
        if (HasOwnerAccess) return;
        if (!Permissions.HasFlag(PdfPermissions.CopyContent))
            throw WithoutOwner($"Open it with the owner password to {action}. Without that password it takes the permission {nameof(PdfPermissions.CopyContent)}, and the file permits {Permissions}.");
        if (!GoesByPermissions) throw WithoutOwner($"Open it with the owner password to {action}.");
        if (_opened!.PermissionsAreUncertain) throw WithoutOwner($"{Uncertain} Open it with the owner password to {action}.");
    }

    private const string Uncertain = "Its permissions are not certain: the file does not repeat them under its key (/Perms), and anyone can change what it says in the clear (/P).";

    /// <summary>
    /// True when the file permits filling in its form: <see cref="PdfPermissions.FillForms"/>, or
    /// <see cref="PdfPermissions.Annotate"/>, which allows it as well in every revision of the security handler
    /// (ISO 32000-1, table 22: bit 6 lets a person "add or modify text annotations, fill in interactive form
    /// fields", and bit 9 fill them in "even if bit 6 is clear").
    /// </summary>
    internal bool PermitsFilling => (Permissions & (PdfPermissions.FillForms | PdfPermissions.Annotate)) != 0;

    // Annotate allows filling in as well.
    private const PdfPermissions EveryChange = PdfPermissions.Modify | PdfPermissions.Assemble | PdfPermissions.Annotate;

    /// <summary>True when the file permits a change beside that of the values of its fields.</summary>
    internal bool PermitsMoreThanFilling => (Permissions & EveryChange) != 0;

    /// <summary>What a save of the document may write, by the password it was opened with and the permissions of its file.</summary>
    internal enum MayWrite
    {
        /// <summary>Everything: with the owner password, for a file that was not protected, and for one that anyone can open and that permits every change.</summary>
        Everything,
        /// <summary>The file with the values of its fields changed, and nothing else (PdfDocument.RequireOnlyFilled).</summary>
        FilledFields,
        /// <summary>What the permissions of the file allow (PdfDocument.RequirePermitted).</summary>
        WhatIsPermitted,
    }

    /// <summary>
    /// Asked before a save. Without the owner password nothing may have asked for another protection or none, and the file
    /// has to permit what was changed, which the caller finds out where it is not everything.
    /// </summary>
    /// <exception cref="PdfPasswordException">The document was opened without its owner password, and its file does not permit saving it, or its protection was to be replaced or taken off.</exception>
    internal MayWrite WhatASaveMayWrite()
    {
        if (HasOwnerAccess) return MayWrite.Everything;
        if (!PermitsFilling && !(GoesByPermissions && PermitsMoreThanFilling))
            throw WithoutOwner($"Open it with the owner password to save a copy. Without that password a copy can be saved only of a file that permits {(GoesByPermissions ? $"changes ({nameof(PdfPermissions.Modify)}, {nameof(PdfPermissions.Assemble)}, {nameof(PdfPermissions.Annotate)} or {nameof(PdfPermissions.FillForms)})" : "filling in its form")}, and this one does not: it permits {Permissions}.");
        if (_plan != Plan.Keep)
        {
            string found = $"{nameof(PdfDocument.Security)}.{(_plan == Plan.Replace ? nameof(Encrypt) : nameof(RemoveEncryption))} was called, and the protection of the file can be {(_plan == Plan.Replace ? "replaced" : "taken off")} only with its owner password";
            throw PermitsFilling && !(GoesByPermissions && PermitsMoreThanFilling) ? NotOnlyFilled(found) : WithoutOwner($"It was not saved, because {found}.");
        }
        if (!GoesByPermissions) return MayWrite.FilledFields;
        // What the file says in the clear is believed no further than before: for filling in, and that is refused as a repair.
        if (_opened!.PermissionsAreUncertain) return PermitsFilling ? MayWrite.FilledFields : throw WithoutOwner($"{Uncertain} Open it with the owner password to save a copy.");
        return (Permissions & EveryChange) == EveryChange ? MayWrite.Everything : MayWrite.WhatIsPermitted;
    }

    /// <summary>The refusal to save a document with a change that its file does not permit, which names the permissions that are missing.</summary>
    /// <param name="missing">The permissions that the changes take and the file does not give.</param>
    /// <param name="filled">Whether fields were set, and the file permits neither of the two that allow it.</param>
    /// <param name="refused">What was found where the file permits filling in its form, and more than that was changed.</param>
    internal PdfPasswordException NotPermitted(PdfPermissions missing, bool filled, PdfPasswordException? refused)
    {
        var names = Enum.GetValues<PdfPermissions>().Where(one => one is not (PdfPermissions.None or PdfPermissions.All) && missing.HasFlag(one)).Select(one => one.ToString()).ToList();
        // Annotate, where it is missing as well, allows filling in too.
        if (filled && !missing.HasFlag(PdfPermissions.Annotate)) names.Add($"{nameof(PdfPermissions.FillForms)} or {nameof(PdfPermissions.Annotate)}");
        string needs = $"hat was changed takes a permission that the file does not give: {string.Join(", and ", names)}. It permits {Permissions}.";
        return refused is null ? WithoutOwner($"It was not saved, because w{needs} Open the file with its owner password to save a copy with other changes.") : new($"{refused.Message} W{needs}", refused);
    }

    /// <summary>What <see cref="NotOnlyFilled"/> says of a file that was repaired, with the first repair that was told.</summary>
    internal static string Repaired(string repair) =>
        $"the file had to be repaired to be read or to be saved, so a copy would differ from it in more than the values of its fields. The first repair: {repair}";

    /// <summary>The refusal to save a document that was opened without its owner password: what is allowed, and what was found instead.</summary>
    /// <param name="found">What was found, as a sentence goes on after "It was not saved, because ".</param>
    /// <param name="cause">The exception that told of it, if one did.</param>
    internal static PdfPasswordException NotOnlyFilled(string found, Exception? cause = null) => WithoutOwner(
        $"Its file permits filling in the form, so it can be saved with fields that were set by {nameof(PdfFormField)}.{nameof(PdfFormField.SetValue)} and {nameof(PdfFormField.SetChecked)}, with nothing else changed, under the protection the file has. It was not saved, because {found}{(found.EndsWith('.') ? "" : ".")} Open the file with its owner password to save a copy with other changes.", cause);

    /// <summary>
    /// Refuses a save that would have to write back a protection that cannot be written back. Called before
    /// anything is written, and once more when everything was read.
    /// </summary>
    /// <exception cref="PdfNotSupportedException">The protection of the file cannot be written back, or the program runs in a browser.</exception>
    internal void RequireWritable()
    {
        if (WillEncrypt && (AsInABrowser || OperatingSystem.IsBrowser()))
            throw new PdfNotSupportedException($"This document is to be saved with a password, and NuxPdf cannot do that in a browser (Blazor WebAssembly): .NET has no AES there, and encrypting takes it. Nothing was saved. Protect the document {Crypto.OnAServer}. Or call {nameof(PdfDocument.Security)}.{nameof(RemoveEncryption)}() to save it without protection.");
        if (_plan != Plan.Keep) return;
        string? what = _opened!.CannotWriteBack
            ?? (_opened.NamedFilterIn is int number ? FormattableString.Invariant($"the stream of object {number} names a crypt filter of its own (/Crypt), and NuxPdf writes every stream with the filter the file names for its streams (/StmF)") : null);
        if (what != null)
            throw new PdfNotSupportedException($"This file is protected in a way that NuxPdf reads and cannot write back: {what}. {(HasOwnerAccess ? "Call" : "It was opened without its owner password: open it with its owner password and call")} {nameof(PdfDocument.Security)}.{nameof(Encrypt)}(...) to protect the saved file with AES-256 and passwords of your choice, or {nameof(PdfDocument.Security)}.{nameof(RemoveEncryption)}() to save it without protection.");
    }

    /// <summary>
    /// The document is saved with the protection of its file, and that is RC4 or AES-128, whose key is made from the
    /// first file identifier: a new key needs a new identifier. AES-256 does not use it.
    /// </summary>
    internal bool KeyComesFromTheIdentifier => _plan == Plan.Keep && _opened!.Revision < 5;

    /// <summary>The document is saved with the protection of its file, which leaves metadata readable (/EncryptMetadata false).</summary>
    internal bool KeepsMetadataReadable => _plan == Plan.Keep && _opened is { MetadataInTheClear: true };

    /// <summary>What encrypts the document as it is saved, or null when it is saved without protection.</summary>
    /// <param name="id">The first file identifier of the file that is written.</param>
    /// <param name="catalog">The document catalog, which is told about AES-256 where <see cref="Encrypt"/> asked for it.</param>
    /// <param name="trailer">The trailer of the document, which leads to everything that is written.</param>
    /// <param name="log">The warnings of the document.</param>
    internal Encryptor? EncryptorFor(byte[] id, PdfDictionary catalog, PdfDictionary trailer, PdfWarningLog? log)
    {
        switch (_plan)
        {
            case Plan.Keep:
                return new Encryptor(_opened!, id, catalog, trailer, log);
            case Plan.Replace:
                // AES-256 was introduced as an extension to PDF 1.7; declare it for older readers.
                // What others declared there stays, and so does a higher level of this one.
                var extensions = catalog.GetDict("Extensions");
                if (extensions is null) catalog["Extensions"] = extensions = new PdfDictionary();
                if (extensions.GetDict("ADBE") is not { } declared || declared.GetInt("ExtensionLevel") < 8)
                {
                    var adobe = new PdfDictionary();
                    adobe.Set("BaseVersion", "1.7");
                    adobe.Set("ExtensionLevel", 8L);
                    extensions["ADBE"] = adobe;
                }
                return new Encryptor(UserPassword!, OwnerPassword!, NewPermissions);
            default:
                return null;
        }
    }
}

internal static class Crypto
{
    public static readonly byte[] Padding =
    {
        0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
        0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A,
    };

    public static byte[] Rc4(byte[] key, ReadOnlySpan<byte> data)
    {
        var s = new byte[256];
        for (int i = 0; i < 256; i++) s[i] = (byte)i;
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + s[i] + key[i % key.Length]) & 255;
            (s[i], s[j]) = (s[j], s[i]);
        }
        var output = new byte[data.Length];
        for (int k = 0, i = 0, j = 0; k < data.Length; k++)
        {
            i = (i + 1) & 255;
            j = (j + s[i]) & 255;
            (s[i], s[j]) = (s[j], s[i]);
            output[k] = (byte)(data[k] ^ s[(s[i] + s[j]) & 255]);
        }
        return output;
    }

    // .NET has neither AES nor MD5 in a browser. A file that needs one of them is refused there before it comes to these
    // three, with more to the point: Decryptor and PdfSecurity.RequireWritable.
    private static PdfNotSupportedException NotInABrowser() => new($"Passwords do not work in a browser (Blazor WebAssembly): .NET has no AES and no MD5 there. Do this {OnAServer}.");

    /// <summary>Where a program does what cannot be done in a browser, as a message goes on after "do it".</summary>
    public const string OnAServer = "in a program on a server, for example in a web API that the page calls";

    public static byte[] Md5(ReadOnlySpan<byte> data)
    {
        if (OperatingSystem.IsBrowser()) throw NotInABrowser();
        return MD5.HashData(data);
    }

    public static byte[] AesCbc(byte[] key, byte[] iv, ReadOnlySpan<byte> data, bool encrypt, PaddingMode padding)
    {
        if (OperatingSystem.IsBrowser()) throw NotInABrowser();
        using var aes = Aes.Create();
        aes.Key = key;
        return encrypt ? aes.EncryptCbc(data, iv, padding) : aes.DecryptCbc(data, iv, padding);
    }

    public static byte[] AesEcb(byte[] key, ReadOnlySpan<byte> data, bool encrypt)
    {
        if (OperatingSystem.IsBrowser()) throw NotInABrowser();
        using var aes = Aes.Create();
        aes.Key = key;
        return encrypt ? aes.EncryptEcb(data, PaddingMode.None) : aes.DecryptEcb(data, PaddingMode.None);
    }

    public static byte[] Concat(params byte[]?[] parts)
    {
        var result = new byte[parts.Sum(p => p?.Length ?? 0)];
        int at = 0;
        foreach (var p in parts) { if (p is null) continue; p.CopyTo(result, at); at += p.Length; }
        return result;
    }

    /// <summary>The password hash of security handler revisions 5 and 6 (ISO 32000-2, algorithm 2.B).</summary>
    public static byte[] Hash(int revision, byte[] password, byte[] salt, byte[]? userEntry)
    {
        var k = SHA256.HashData(Concat(password, salt, userEntry));
        if (revision < 6) return k;
        // At least 64 rounds, then on until the last byte of a round's output is no more than the number of
        // rounds done, less 32. The count is taken after the round: the first test, after the 64th round, is
        // against 64 - 32, which is how Apache PDFBox and Xpdf count. Testing against 63 - 32 there gives the
        // same result unless the byte lands exactly on the edge, about 1 hash in 38. Then other readers refuse
        // the files NuxPdf writes, and NuxPdf refuses theirs (NUXPDF-55).
        for (int roundsDone = 1; ; roundsDone++)
        {
            var block = Concat(password, k, userEntry);
            var k1 = new byte[block.Length * 64];
            for (int i = 0; i < 64; i++) block.CopyTo(k1, i * block.Length);
            var e = AesCbc(k[..16], k[16..32], k1, encrypt: true, PaddingMode.None);
            int mod = 0;
            for (int i = 0; i < 16; i++) mod += e[i];
            k = (mod % 3) switch { 0 => SHA256.HashData(e), 1 => SHA384.HashData(e), _ => SHA512.HashData(e) };
            if (roundsDone >= 64 && e[^1] <= roundsDone - 32) break;
        }
        return k[..32];
    }

    /// <summary>The most bytes of a password that count with AES-256 (ISO 32000-2, 7.6.4.3.3).</summary>
    public const int LongestPassword = 127;

    /// <summary>
    /// The password as AES-256 asks for it (<see cref="SaslPrep"/>). One that has no such spelling counts as it was typed, as
    /// other programs take it.
    /// </summary>
    public static string Spelled(string password) => Ascii.IsValid(password) ? password : SaslPrep.Prepared(password) ?? password;

    /// <summary>
    /// The bytes of a password that count with AES-256. One that is too long is refused for a new file, and cut
    /// here for a file that is there: its maker may have cut it so, as the first preview of NuxPdf did. It is cut after
    /// 127 bytes, within a letter too, as other programs do.
    /// </summary>
    public static byte[] ModernPassword(string password) => Cut(Spelled(password));

    /// <summary>
    /// The passwords to try on a file that is there: as it is spelled by the rules, and then as it was typed, which is what
    /// programs that do not spell it, and NuxPdf up to Preview 8, protected the file with.
    /// </summary>
    public static byte[][] ModernPasswords(string password)
    {
        byte[] spelled = ModernPassword(password), typed = Cut(password);
        return spelled.AsSpan().SequenceEqual(typed) ? [typed] : [spelled, typed];
    }

    private static byte[] Cut(string password)
    {
        var bytes = Encoding.UTF8.GetBytes(password);
        return bytes.Length > LongestPassword ? bytes[..LongestPassword] : bytes;
    }
}

/// <summary>How a crypt filter encrypts: not at all (Identity), with RC4, or with AES.</summary>
internal enum CryptMethod { None, Rc4, Aes }

/// <summary>Decrypts the objects of a file protected by the standard security handler.</summary>
internal sealed class Decryptor
{
    private readonly byte[] _key;
    private readonly bool _perObjectKeys, _encryptMetadata;
    // How the strings, the streams and the attachments (embedded file streams) are encrypted, unless a stream
    // names a crypt filter of its own.
    private readonly CryptMethod _strings, _streams, _attachments;
    // The crypt filters the file defines (/CF), by name. Versions 1 and 2 have none.
    private readonly PdfDictionary? _filters;

    public bool OwnerAccess { get; }
    public PdfPermissions Permissions { get; }
    /// <summary>The file was opened without a password, as anyone can open it, and not with an owner password that is empty.</summary>
    public bool OpenedByAnyone { get; }
    /// <summary>An AES-256 file that has its permissions in the clear alone, where anyone can change them. In the other kinds the key is made from them.</summary>
    public bool PermissionsAreUncertain { get; }

    // ---- what saving needs to write the protection back --------------------------------------------------------

    /// <summary>The version (/V) and revision (/R) of the security handler.</summary>
    public int Version { get; }
    public int Revision { get; }
    /// <summary>The key of the file. For revisions 5 and 6 saving reuses it; for 2 to 4 it makes one of its own.</summary>
    public byte[] Key => _key;
    // Every metadata stream is read by what it holds, the document's too, and all are saved encrypted: in a file
    // of encryption version 1 or 2 that says /EncryptMetadata false, where the entry means nothing, and in a file
    // that says one thing in /EncryptMetadata and the other under its key (/Perms).
    private readonly bool _metadataByContent;
    // What a metadata stream is taken for where its content does not tell: encrypted, in the clear, or, with
    // null, as the file has it, with a warning.
    private readonly bool? _unsure;
    /// <summary>
    /// The file leaves its metadata in the clear, and so does a copy of it: /EncryptMetadata false in a file of
    /// encryption version 4 or 5 that does not contradict it.
    /// </summary>
    public bool MetadataInTheClear => !_encryptMetadata && !_metadataByContent;
    /// <summary>What /EncryptMetadata says in the copy that saving writes, where the entry is left out for false: the key of revision 4 is made with that.</summary>
    public bool EncryptMetadataInTheCopy => !MetadataInTheClear;
    // The streams that say they are metadata and were read as the file has them, not decrypted, by their numbers;
    // and those of them that saving has told about, because it encrypts them.
    private readonly HashSet<int> _readAsFound = new(ByNumber.Instance), _told = new(ByNumber.Instance);
    public bool WasReadAsFound(int num) => _readAsFound.Contains(num);
    /// <summary>
    /// The number of the metadata of the document where that was read as the file has it by what it holds. Saving
    /// writes that metadata anew, as another stream, and still tells that it is no longer readable.
    /// </summary>
    public int? DocumentMetadataReadAsFound { get; private set; }
    /// <summary>True the first time it is asked about a stream: what saving does to it is told once for a document.</summary>
    public bool TellOnce(int num) => _told.Add(num);
    /// <summary>Whether <see cref="TellOnce"/> was called for the object. Asked before a warning that strict mode throws, so that every save throws it.</summary>
    public bool WasTold(int num) => _told.Contains(num);
    /// <summary>What the file says of its metadata, for a warning about a stream that was read as the file has it.</summary>
    public string SaysOfItsMetadata => MetadataInTheClear ? "the file leaves its metadata readable (/EncryptMetadata false)"
        : Version < 4 ? FormattableString.Invariant($"the file says it leaves its metadata readable (/EncryptMetadata false), which means nothing in encryption version {Version}")
        : "the file contradicts itself on whether its metadata is encrypted (/EncryptMetadata and /Perms)";
    public CryptMethod Strings => _strings;
    public CryptMethod Streams => _streams;
    /// <summary>Revisions 2 to 4: /O, the permissions as the key is made from them, and the padded user password.</summary>
    public byte[] OwnerEntry { get; } = [];
    /// <summary>The permissions as the file has them: /P, or for AES-256 what /Perms says where the two differ.</summary>
    public int P { get; }
    public byte[]? PaddedUserPassword { get; }
    public int KeyBits => _key.Length * 8;
    /// <summary>The encryption dictionary as it is written back, without the length of the key and, for revisions 2 to 4, without /U.</summary>
    public PdfDictionary ForWriting { get; }
    /// <summary>Why the protection cannot be written back, as a message goes on after "cannot write back: ", or null.</summary>
    public string? CannotWriteBack { get; private set; }
    // The entries that the passwords are checked against (/O, /U, and for AES-256 /OE and /UE), as the file has them.
    private readonly string _passwordEntries;

    /// <summary>
    /// The protection of the file, written as text: the version and revision, the length of the key, the permissions
    /// (/P), how the strings and the streams are encrypted, whether the metadata is, and the entries that the
    /// passwords are checked against (/O, /U, and for AES-256 /OE and /UE) byte for byte. Two files with the same
    /// text are protected in the same way with the same passwords: the same file, opened twice. None of it is a
    /// password, and nothing is learnt from it that the file does not show.
    /// </summary>
    public string Identity => FormattableString.Invariant($"V{Version} R{Revision} {KeyBits} bits P{P} strings {_strings} streams {_streams} metadata {_encryptMetadata} {_passwordEntries}");
    /// <summary>The first stream that was read and names a crypt filter of its own other than Identity.</summary>
    public int? NamedFilterIn { get; private set; }

    public PdfEncryptionAlgorithm Algorithm =>
        Revision >= 5 ? PdfEncryptionAlgorithm.Aes256
        : (_streams != CryptMethod.None ? _streams : _strings != CryptMethod.None ? _strings : _attachments) switch
        {
            CryptMethod.Rc4 => PdfEncryptionAlgorithm.Rc4,
            CryptMethod.Aes => PdfEncryptionAlgorithm.Aes128,
            _ => PdfEncryptionAlgorithm.None,
        };

    public Decryptor(PdfDictionary enc, byte[] id, string password, bool asInABrowser = false)
    {
        if (enc.GetName("Filter") is { } filter && filter != "Standard")
            throw new PdfNotSupportedException($"The file is encrypted by the security handler '{IO.PdfParser.Shown(filter)}', which is not supported: NuxPdf opens files that are protected with a password by the standard handler. {SaveACopy}");
        int v = enc.GetInt("V"), r = enc.GetInt("R");
        Version = v;
        Revision = r;
        if (v is 1 or 2) _strings = _streams = _attachments = CryptMethod.Rc4;
        else if (v is 4 or 5)
        {
            _filters = enc.GetDict("CF");
            _strings = FilterMethod(enc.GetName("StrF"), "The file is encrypted, and names for its strings (/StrF)");
            _streams = FilterMethod(enc.GetName("StmF"), "The file is encrypted, and names for its streams (/StmF)");
            // Attachments go by the filter of the streams unless the file names one for them.
            _attachments = enc.GetName("EFF") is { } named ? FilterMethod(named, "The file is encrypted, and names for its attachments (/EFF)") : _streams;
        }
        else throw new PdfNotSupportedException(FormattableString.Invariant($"The file is encrypted in a way that is not supported: its encryption dictionary gives version {v} (/V), and NuxPdf decrypts versions 1, 2, 4 and 5. {SaveACopy}"));
        // The revision picks how the key is made. One this code does not know, or one that does not go with the
        // version, would give a wrong key and unreadable text, not an error.
        if (r is < 2 or > 6 || (v == 5) != (r >= 5))
            throw new PdfNotSupportedException(FormattableString.Invariant($"The file is encrypted in a way that is not supported: its encryption dictionary gives revision {r} (/R) with version {v} (/V), which do not go together or are not known to NuxPdf. {SaveACopy}"));
        if (asInABrowser || OperatingSystem.IsBrowser())
            throw new PdfNotSupportedException($"This PDF is protected with a password, and NuxPdf cannot open such a file in a browser (Blazor WebAssembly): .NET has no AES and no MD5 there, and decrypting takes them. Open the file {Crypto.OnAServer}.");

        var o = (enc.Get("O") as PdfString)?.Bytes ?? throw new PdfFormatException("The file is encrypted, but its encryption dictionary is damaged: the entry that the owner password is checked against (/O) is missing. The file cannot be decrypted.");
        var u = (enc.Get("U") as PdfString)?.Bytes ?? throw new PdfFormatException("The file is encrypted, but its encryption dictionary is damaged: the entry that the user password is checked against (/U) is missing. The file cannot be decrypted.");
        int p = (int)(long)(enc.GetNumber("P") ?? -1);
        Permissions = Granted(p, r);
        _encryptMetadata = enc.Get("EncryptMetadata") is not PdfBool { Value: false };
        // Versions 1 and 2 are older than the entry, and their metadata is encrypted like any stream. A file
        // that has it all the same may have been written either way: what tells neither way is kept as found.
        if (v < 4 && !_encryptMetadata) _metadataByContent = true;
        P = p;
        OwnerEntry = o;
        _passwordEntries = string.Join("/", new[] { o, u, (enc.Get("OE") as PdfString)?.Bytes, (enc.Get("UE") as PdfString)?.Bytes }.Select(entry => entry is null ? "" : Convert.ToHexString(entry)));
        ForWriting = CopyForWriting(enc, v, out string? cannot);
        // What the file leaves out or gets wrong, and was read all the same, is written right.
        if (enc.GetName("Filter") is null)
        {
            Fault("names no security handler (/Filter). It was read as protected with a password by the standard handler, and is saved saying so");
            ForWriting.Set("Filter", "Standard");
        }
        if (enc.Get("EncryptMetadata") is not (null or PdfBool))
        {
            Fault("says whether the metadata is encrypted (/EncryptMetadata) with something that is neither true nor false. It was read as true, which is what holds without the entry, and is saved without it");
            ForWriting.Remove("EncryptMetadata");
        }
        if (enc.GetNumber("P") is null && r < 5)
        {
            Fault("does not give the permissions (/P). They were read as everything allowed, which is what the key of the file was made with, and are saved so");
            ForWriting.Set("P", -1L);
        }
        // The copy of a file of version 1 or 2 has every stream encrypted, and does not say otherwise: see
        // EncryptMetadataInTheCopy for the key of a revision that is made with the entry.
        if (_metadataByContent) ForWriting.Remove("EncryptMetadata");
        foreach (var (key, what, missing) in new[] { ("StrF", "strings", "which says they are not encrypted"), ("StmF", "streams", "which says they are not encrypted"), ("EFF", "attachments", "which leaves them to the crypt filter of the streams") })
            if (v >= 4 && enc.Get(key) is not (null or PdfName))
                Fault($"names the crypt filter of its {what} (/{key}) with something that is not a name. It was read as if the entry were missing, {missing}, and is saved without the entry");
        // Saving writes every stream by /StmF. Attachments that go by another filter would come out under the wrong
        // one, or in the clear.
        string streams = enc.GetName("StmF") ?? "Identity";
        if (v >= 4 && enc.GetName("EFF") is { } attachments && attachments != streams)
            cannot = $"its attachments go by another crypt filter ('{IO.PdfParser.Shown(attachments)}', /EFF) than its other streams ('{IO.PdfParser.Shown(streams)}', /StmF)";
        CannotWriteBack = cannot;

        if (r >= 5)
        {
            var oe = (enc.Get("OE") as PdfString)?.Bytes;
            var ue = (enc.Get("UE") as PdfString)?.Bytes;
            if (o.Length < 48 || u.Length < 48 || oe is null || ue is null || oe.Length < 32 || ue.Length < 32) throw new PdfFormatException("The file is encrypted with AES-256, but its encryption dictionary is damaged: the entries that the passwords are checked against (/O, /U, /OE and /UE) are missing or too short. The file cannot be decrypted.");
            var u48 = u[..48];
            // Every spelling as the owner password first, which gives more.
            var passwords = Crypto.ModernPasswords(password);
            if (Array.Find(passwords, pw => Crypto.Hash(r, pw, o[32..40], u48).AsSpan().SequenceEqual(o.AsSpan(0, 32))) is { } owner)
            {
                _key = Crypto.AesCbc(Crypto.Hash(r, owner, o[40..48], u48), new byte[16], oe.AsSpan(0, 32), false, PaddingMode.None);
                OwnerAccess = true;
            }
            else if (Array.Find(passwords, pw => Crypto.Hash(r, pw, u[32..40], null).AsSpan().SequenceEqual(u.AsSpan(0, 32))) is { } user)
                _key = Crypto.AesCbc(Crypto.Hash(r, user, u[40..48], null), new byte[16], ue.AsSpan(0, 32), false, PaddingMode.None);
            else throw WrongPassword(password);
            OpenedByAnyone = password.Length == 0 && !OwnerAccess;

            // /Perms holds the permissions once more, encrypted with the key of the file (ISO 32000-2, 7.6.4.4.12).
            // It tells whether the key is the right one, and whether /P, which anyone can edit, is as it was written.
            var perms = (enc.Get("Perms") as PdfString)?.Bytes;
            byte[]? said = perms is { Length: >= 16 } ? Crypto.AesEcb(_key, perms.AsSpan(0, 16), false) : null;
            if (said is null)
            {
                PermissionsAreUncertain = true;
                Fault(enc.GetNumber("P") is null
                    ? "gives the permissions neither in the clear (/P) nor under the key of the file (/Perms is missing, is not a string or is too short). They were read as everything allowed, and are saved so in both places"
                    : "does not repeat the permissions under the key of the file (/Perms is missing, is not a string or is too short), so nothing shows whether /P is as the file was protected. The permissions are those of /P, and /Perms is made from them when the file is saved");
                ForWriting.Set("P", (long)p);
                var made = new byte[16];
                BitConverter.TryWriteBytes(made, p);
                made.AsSpan(4, 4).Fill(0xFF);
                made[8] = (byte)(_encryptMetadata ? 'T' : 'F');
                "adb"u8.CopyTo(made.AsSpan(9));
                RandomNumberGenerator.Fill(made.AsSpan(12));
                ForWriting["Perms"] = new PdfString(Crypto.AesEcb(_key, made, true), hex: true);
            }
            else if (!said.AsSpan(9, 3).SequenceEqual("adb"u8))
            {
                // With one password the entries of the other cannot be made again, so this cannot be put right.
                Fault("has a damaged entry: /Perms, which is encrypted with the key of the file, does not decrypt to what it has to hold. Either /Perms is damaged, or the entry the key was taken from (/OE or /UE) is, and then the content of the file reads as noise");
                CannotWriteBack ??= "what its encryption dictionary holds under the key of the file (/Perms) does not fit the key that the password gave, so one of its entries is damaged and a copy might not open with the other password";
            }
            else
            {
                if (enc.GetNumber("P") is null || ((BitConverter.ToInt32(said) ^ p) & (int)PdfPermissions.All) != 0)
                {
                    // Only the bits that mean something are compared: writers differ in the reserved ones.
                    P = BitConverter.ToInt32(said);
                    Permissions = Granted(P, r);
                    Fault(enc.GetNumber("P") is null
                        ? FormattableString.Invariant($"does not give the permissions in the clear (/P). They are those it holds under the key of the file (/Perms says {P}), and /P is saved as {P}")
                        : FormattableString.Invariant($"gives other permissions in the clear (/P {p}) than under the key of the file (/Perms says {P}): /P was changed after the file was protected, or written wrongly. The permissions are those of /Perms, and /P is saved as {P}"));
                    ForWriting.Set("P", (long)P);
                }
                // /Perms also says whether the metadata is encrypted: T or F. Anyone can edit /EncryptMetadata, and
                // going by an edited one would read the metadata as noise, or save in the clear what was encrypted.
                if (said[8] == (byte)(_encryptMetadata ? 'F' : 'T'))
                {
                    Fault($"says in the clear that its metadata is {(_encryptMetadata ? "" : "not ")}encrypted ({(enc.Get("EncryptMetadata") is null ? "it has no /EncryptMetadata" : "/EncryptMetadata " + (_encryptMetadata ? "true" : "false"))}), and the opposite under the key of the file (/Perms): /EncryptMetadata was changed after the file was protected, or one of the two was written wrongly. Each metadata stream is read by what it holds, and the file is saved with its metadata encrypted and with both entries saying so");
                    _metadataByContent = true;
                    _unsure = !_encryptMetadata;
                    ForWriting.Remove("EncryptMetadata");
                    said[8] = (byte)'T';
                    ForWriting["Perms"] = new PdfString(Crypto.AesEcb(_key, said, true), hex: true);
                }
            }
            return;
        }

        _perObjectKeys = true;
        var padded = Pad(password);
        // The length of the key decides the key. A file can state it in two places, or in none, and readers do not
        // agree on which one counts. So each length the file may mean is tried, five at most: the password check
        // tells which one made the file's key, and a wrong length passes it about as often as a wrong password does.
        foreach (int keyLength in KeyLengths(enc, v, r, _strings == CryptMethod.Aes || _streams == CryptMethod.Aes))
        {
            // Try the password as the owner password first: it yields the user password, which yields the key.
            var fromOwner = UserPasswordFromOwner(padded, o, r, keyLength);
            if (TryUserPassword(fromOwner, o, u, p, id, r, keyLength, out var key)) { _key = key; OwnerAccess = true; PaddedUserPassword = fromOwner; return; }
            if (TryUserPassword(padded, o, u, p, id, r, keyLength, out key)) { _key = key; PaddedUserPassword = padded; OpenedByAnyone = password.Length == 0; return; }
        }
        throw WrongPassword(password);
    }

    /// <summary>
    /// What a viewer lets a person do who opened the file with the user password. Revision 2 has four permissions,
    /// and what the four later flags name goes with them there (ISO 32000-1, table 22): filling in forms with
    /// annotating, extracting for accessibility with copying, assembling with modifying, and printing is never
    /// of low quality. The bits of the later flags are reserved in revision 2 and say nothing.
    /// </summary>
    private static PdfPermissions Granted(int p, int revision)
    {
        var granted = (PdfPermissions)p & PdfPermissions.All;
        if (revision != 2) return granted;
        granted &= PdfPermissions.Print | PdfPermissions.Modify | PdfPermissions.CopyContent | PdfPermissions.Annotate;
        if (granted.HasFlag(PdfPermissions.Print)) granted |= PdfPermissions.PrintHighQuality;
        if (granted.HasFlag(PdfPermissions.Modify)) granted |= PdfPermissions.Assemble;
        if (granted.HasFlag(PdfPermissions.CopyContent)) granted |= PdfPermissions.ExtractForAccessibility;
        if (granted.HasFlag(PdfPermissions.Annotate)) granted |= PdfPermissions.FillForms;
        return granted;
    }

    private readonly List<string> _faults = [];
    /// <summary>
    /// What the encryption dictionary leaves out or contradicts, and how it was read all the same: a warning each,
    /// which strict mode refuses.
    /// </summary>
    public IReadOnlyList<string> Faults => _faults;
    private void Fault(string what) => _faults.Add("The encryption dictionary of the file " + what + ".");

    // The entries of the encryption dictionary that the code above reads, and so resolves where they are references.
    // Any other reference is not followed here: an object that is loaded before the decryption is set up is kept
    // as it was read, not decrypted.
    private static readonly HashSet<string> Resolved = new(StringComparer.Ordinal) { "Filter", "V", "R", "O", "U", "OE", "UE", "P", "Perms", "EncryptMetadata", "Length", "StmF", "StrF", "EFF" };

    /// <summary>
    /// A copy of the encryption dictionary as saving writes it back: its entries that are one value each, and for
    /// versions 4 and 5 the crypt filters that /StmF, /StrF and /EFF name, with their entries that are one value
    /// each. Two levels, never deeper. Anything else in it cannot be written back, and is the reason given.
    /// </summary>
    private PdfDictionary CopyForWriting(PdfDictionary enc, int v, out string? cannot)
    {
        cannot = null;
        string? why = null;
        PdfDictionary Copy(PdfDictionary from, Func<string, bool> follow, string where)
        {
            var to = new PdfDictionary();
            foreach (var (key, value) in from.Entries)
            {
                if (where.Length == 0 && key is ("CF" or "StmF" or "StrF" or "EFF") && v < 4) continue;   // versions 1 and 2 have no crypt filters
                if (where.Length == 0 && key == "CF") continue;
                var held = follow(key) ? value.Resolve() : value;
                // An entry of these that is not what it has to be was read as if it were missing, and is
                // written by what it was read as: see the faults in the constructor.
                if (where.Length == 0 && key switch { "Filter" or "StmF" or "StrF" or "EFF" => held is not PdfName, "EncryptMetadata" => held is not PdfBool, "P" => held is not PdfNumber, "Perms" => held is not PdfString, _ => false }) continue;
                switch (held)
                {
                    case PdfNull: break;
                    case PdfString s: to[key] = new PdfString(s.Bytes.ToArray(), s.Hex); break;
                    case PdfNumber or PdfName or PdfBool: to[key] = held; break;
                    default: why ??= $"its encryption dictionary has {where}/{IO.PdfParser.Shown(key)}, which is {(held is PdfRef ? "a reference to another object" : "not a single value")}"; break;
                }
            }
            return to;
        }
        var copy = Copy(enc, Resolved.Contains, "");
        if (v >= 4)
        {
            var filters = new PdfDictionary();
            foreach (string? name in new[] { enc.GetName("StmF"), enc.GetName("StrF"), enc.GetName("EFF") })
                // A name that is not defined was refused above: what is named here is a dictionary.
                if (name is not (null or "Identity") && !filters.ContainsKey(name))
                    filters[name] = Copy(_filters!.GetDict(name)!, key => key is "CFM" or "Length", $"in the crypt filter '{IO.PdfParser.Shown(name)}' ");
            copy["CF"] = filters;
        }
        cannot = why;
        return copy;
    }

    /// <summary>
    /// The lengths in bytes that the file's key may have, for revisions 2 to 4, the likeliest first. A wrong length
    /// gives a wrong key, and a wrong key reads as a wrong password.
    /// </summary>
    internal static IReadOnlyList<int> KeyLengths(PdfDictionary enc, int v, int r, bool aes)
    {
        // AES-128 has one key size. Whatever the dictionary says or leaves out, no other length can be meant, and a
        // shorter key would not be one AES can take. This comes first so that it holds for every revision.
        if (aes) return [16];
        if (r == 2) return [5];
        // Up to version 3 the top-level /Length gives the length, in bits, and 40 is its default.
        if (v < 4) return [Math.Clamp(enc.GetInt("Length", 40) / 8, 5, 16)];

        // Version 4. The crypt filter may give the length: in bytes (16) by the standard handler's own rule, in bits
        // (128) from some writers. The top-level /Length is not required. With neither, 128 bits is what version 4
        // files use, and 40 bits is what the default of the earlier versions would mean.
        var lengths = new List<int>();
        void Add(int length) { if (length is >= 5 and <= 16 && !lengths.Contains(length)) lengths.Add(length); }
        string? name = enc.GetName("StmF") is { } stream && stream != "Identity" ? stream : enc.GetName("StrF");
        // The filter of the attachments counts as well: in a file that encrypts nothing else it is the only one.
        foreach (string? named in new[] { name, enc.GetName("EFF") })
        {
            int filter = named is null or "Identity" ? 0 : enc.GetDict("CF")?.GetDict(named)?.GetInt("Length") ?? 0;
            Add(filter >= 40 ? filter / 8 : filter);
        }
        if (enc.Get("Length") is PdfNumber top) Add(top.AsInt / 8);
        Add(16);
        Add(5);
        return lengths;
    }

    /// <summary>What a caller can do about a file that is protected in a way that is not supported.</summary>
    private const string SaveACopy = "To read the file with NuxPdf, save a copy of it in the program that made it, protected with a password by RC4 or AES, or not protected.";

    private static PdfPasswordException WrongPassword(string given) =>
        new(given.Length == 0
            ? $"This PDF is password protected. Pass the password to {nameof(PdfDocument)}.{nameof(PdfDocument.Open)}."
            : "The password is not correct for this PDF. Give its user password or its owner password; capitals and small letters count.");

    /// <summary>How the crypt filter of this name encrypts. Identity, and no name at all, stand for "not encrypted".</summary>
    /// <param name="name">The name, as /StmF, /StrF, /EFF or a stream gives it.</param>
    /// <param name="namedBy">How a message starts that says who names the filter.</param>
    /// <exception cref="PdfNotSupportedException">The filter is not one NuxPdf can apply.</exception>
    private CryptMethod FilterMethod(string? name, string namedBy)
    {
        if (name is null or "Identity") return CryptMethod.None;
        // A filter that is named has to be one that can be applied. Taking any other for "not encrypted" would
        // hand out the encrypted bytes as if they were the content.
        const string Methods = "NuxPdf decrypts RC4 (V2) and AES (AESV2 and AESV3)";
        PdfNotSupportedException Refused(string what, string why) => new(
            $"{namedBy} the crypt filter '{IO.PdfParser.Shown(name)}', {what}. That is not supported: {why}. "
            + SaveACopy);
        var filter = _filters?.GetDict(name)
            ?? throw Refused("which the file does not define: its encryption dictionary has no entry of that name under /CF", "nothing says how to decrypt what goes by this filter");
        return filter.GetName("CFM") switch
        {
            "V2" when Version == 4 => CryptMethod.Rc4,
            // Version 5 has one key of 256 bits for the whole file, and RC4 takes none that long: read by RC4 the
            // content is noise. AES is AES under either name, with the key the version gives.
            "V2" => throw Refused(
                FormattableString.Invariant($"whose method (/CFM) is 'V2', which is RC4, in a file of encryption version {Version} (/V)"),
                "version 5 encrypts with AES by a key of 256 bits, which RC4 does not take, so the file contradicts itself"),
            "AESV2" or "AESV3" => CryptMethod.Aes,
            null or "None" => throw Refused("which leaves the decryption to the program that protected the file: its method (/CFM) is None, or it gives none", Methods),
            var cfm => throw Refused($"whose method (/CFM) is '{IO.PdfParser.Shown(cfm)}'", Methods),
        };
    }

    private static byte[] Pad(string password)
    {
        var result = new byte[32];
        var bytes = Encoding.Latin1.GetBytes(password);
        int n = Math.Min(32, bytes.Length);
        Array.Copy(bytes, result, n);
        Array.Copy(Crypto.Padding, 0, result, n, 32 - n);
        return result;
    }

    private static byte[] UserPasswordFromOwner(byte[] paddedOwner, byte[] o, int r, int keyLength)
    {
        var hash = Crypto.Md5(paddedOwner);
        if (r >= 3) for (int i = 0; i < 50; i++) hash = Crypto.Md5(hash.AsSpan(0, keyLength));
        var key = hash[..keyLength];
        var data = o.Length >= 32 ? o[..32] : o;
        if (r == 2) return Crypto.Rc4(key, data);
        for (int i = 19; i >= 0; i--)
        {
            var k = new byte[keyLength];
            for (int j = 0; j < keyLength; j++) k[j] = (byte)(key[j] ^ i);
            data = Crypto.Rc4(k, data);
        }
        return data;
    }

    private bool TryUserPassword(byte[] padded, byte[] o, byte[] u, int p, byte[] id, int r, int keyLength, out byte[] key)
    {
        key = FileKey(padded, o, p, id, r, keyLength, _encryptMetadata);
        var check = UserEntry(key, id, r);
        return r == 2 ? check.AsSpan().SequenceEqual(u.AsSpan(0, Math.Min(32, u.Length))) : u.Length >= 16 && check.AsSpan(0, 16).SequenceEqual(u.AsSpan(0, 16));
    }

    /// <summary>Revisions 2 to 4: the key of the file, from the padded user password (ISO 32000-1, 7.6.3.3, algorithm 2).</summary>
    public static byte[] FileKey(byte[] paddedUser, byte[] o, int p, byte[] id, int r, int keyLength, bool encryptMetadata)
    {
        var input = Crypto.Concat(paddedUser, o.Length >= 32 ? o[..32] : o, BitConverter.GetBytes(p), id, r >= 4 && !encryptMetadata ? new byte[] { 255, 255, 255, 255 } : null);
        var hash = Crypto.Md5(input);
        if (r >= 3) for (int i = 0; i < 50; i++) hash = Crypto.Md5(hash.AsSpan(0, keyLength));
        return hash[..keyLength];
    }

    /// <summary>
    /// Revisions 2 to 4: /U for this key (algorithms 4 and 5): 32 bytes, of which revisions 3 and 4 check the first
    /// 16 and leave the rest free; here they are zero.
    /// </summary>
    public static byte[] UserEntry(byte[] key, byte[] id, int r)
    {
        if (r == 2) return Crypto.Rc4(key, Crypto.Padding);
        var check = Crypto.Md5(Crypto.Concat(Crypto.Padding, id));
        for (int i = 0; i < 20; i++)
        {
            var k = new byte[key.Length];
            for (int j = 0; j < key.Length; j++) k[j] = (byte)(key[j] ^ i);
            check = Crypto.Rc4(k, check);
        }
        return Crypto.Concat(check, new byte[16]);
    }

    /// <summary>Revisions 2 to 4: the key for the strings and streams of one object (algorithm 1).</summary>
    public static byte[] ObjectKey(byte[] key, int num, int gen, CryptMethod method)
    {
        var seed = new List<byte>(key) { (byte)num, (byte)(num >> 8), (byte)(num >> 16), (byte)gen, (byte)(gen >> 8) };
        if (method == CryptMethod.Aes) seed.AddRange("sAlT"u8.ToArray());
        return Crypto.Md5(seed.ToArray())[..Math.Min(key.Length + 5, 16)];
    }

    private byte[] Decrypt(ReadOnlySpan<byte> data, int num, int gen, CryptMethod method, IO.PdfReader? file, string what)
    {
        if (method == CryptMethod.None || data.Length == 0) return data.ToArray();
        var key = _perObjectKeys ? ObjectKey(_key, num, gen, method) : _key;
        if (method == CryptMethod.Rc4) return Crypto.Rc4(key, data);
        // The streams and strings of a file whose key is shorter are encrypted with RC4, or the key would have been
        // made 128 bits long. Only a filter that a stream or the attachments name apart from them leads here.
        if (key.Length is not (16 or 32))
            throw new PdfNotSupportedException(FormattableString.Invariant($"{what} of object {num} goes by a crypt filter that encrypts with AES, and the key of the file is {_key.Length * 8} bits long, which is too short for AES. That is not supported: the file contradicts itself, and this object cannot be decrypted. {SaveACopy}"));
        // Data that AES encrypted is 16 bytes to start the decryption with and then blocks of 16 bytes, one at
        // least. Whole blocks are decrypted; anything else is damage, and what is lost by it is reported.
        // The 16 bytes alone, with no block after them, are how some writers store empty data. Nothing is lost.
        if (data.Length == 16) return Array.Empty<byte>();
        int usable = data.Length / 16 * 16;
        if (usable != data.Length || usable < 32)
            file?.Warn(PdfWarningKind.ObjectRepaired,
                PdfWarningLog.Say($"{what} of object {num} is {data.Length} bytes long, which data encrypted with AES cannot be: it comes in blocks of 16 bytes, two at least. ")
                + (usable < 32 ? "It is read as empty." : PdfWarningLog.Say($"Its last {data.Length - usable} bytes were left out.")), num);
        return usable < 32 ? Array.Empty<byte>() : TryAes(key, data[..usable]);
    }

    private static byte[] TryAes(byte[] key, ReadOnlySpan<byte> data)
    {
        var plain = Crypto.AesCbc(key, data[..16].ToArray(), data[16..], false, PaddingMode.None);
        // The last byte says how many bytes of padding end the data, and they are taken off by hand. Where it
        // says a number that cannot be right, nothing is taken off: writers that pad in their own way exist,
        // and their files open in other readers too. No byte of the data is lost by that.
        int pad = plain.Length > 0 ? plain[^1] : 0;
        return pad is >= 1 and <= 16 && pad <= plain.Length ? plain[..^pad] : plain;
    }

    /// <summary>Decrypts the strings and stream data of one indirect object.</summary>
    /// <param name="obj">The object as it was read.</param>
    /// <param name="num">Its object number.</param>
    /// <param name="gen">Its generation.</param>
    /// <param name="file">The file the object was read from, which is told about data that cannot be decrypted whole.</param>
    public PdfObject DecryptObject(PdfObject obj, int num, int gen, IO.PdfReader? file = null)
    {
        switch (obj)
        {
            case PdfString s:
                return new PdfString(Decrypt(s.Bytes, num, gen, _strings, file, "A string"), s.Hex);
            case PdfArray a:
                for (int i = 0; i < a.Items.Count; i++) a.Items[i] = DecryptObject(a.Items[i], num, gen, file);
                return a;
            case PdfStream st:
                string? type = st.Dictionary.GetName("Type");
                if (type == "XRef") return st; // cross-reference streams are never encrypted
                DecryptObject(st.Dictionary, num, gen, file);
                CryptMethod method;
                // The stream's own crypt filter comes before everything the file says about its streams.
                bool named = TakeCryptFilter(st.Dictionary, num, out string name);
                if (named) method = FilterMethod(name, FormattableString.Invariant($"The stream of object {num} names for itself"));
                // /EncryptMetadata false leaves the metadata of the document in the clear: the stream the catalog
                // names. For a metadata stream elsewhere, programs differ: some leave it in the clear as well and
                // some encrypt it. What the stream holds decides, read both ways: see TellMetadata. It decides for
                // every metadata stream, the document's too, where the file's word on its metadata does not count:
                // see _metadataByContent.
                else if (type == "Metadata" && (MetadataInTheClear || _metadataByContent))
                {
                    if (_streams == CryptMethod.None) return st;
                    if (_metadataByContent || file is null || !file.IsDocumentMetadata(num)) return TellMetadata(st, num, gen, file);
                    _readAsFound.Add(num);
                    return st;
                }
                else method = _attachments != _streams && IsAttachment(type, num, file) ? _attachments : _streams;
                st.RawData = Decrypt(st.RawData.Span, num, gen, method, file, "The stream");
                // Saving cannot write such a stream back as it was: it would come out under /StmF.
                if (named && method != CryptMethod.None) NamedFilterIn ??= num;
                return st;
            case PdfDictionary d:
                bool signature = IsSignature(d);
                foreach (var key in d.Entries.Keys.ToArray())
                    if (!(signature && key == "Contents")) d.Entries[key] = DecryptObject(d.Entries[key], num, gen, file);
                return d;
            default:
                return obj;
        }
    }

    /// <summary>
    /// A metadata stream, not the document's, of a file that leaves its metadata readable: in the clear if its
    /// start reads as metadata as it stands, decrypted if it does so only then, and kept as the file has it, with
    /// a warning, if it does neither. Only the start of the data is decrypted and unpacked to tell, a few
    /// thousand bytes, however much the stream holds or would unpack to.
    /// </summary>
    private PdfStream TellMetadata(PdfStream st, int num, int gen, IO.PdfReader? file)
    {
        var found = st.RawData.Span;
        int most = IO.Filters.MetadataTrialInput;
        _readAsFound.Add(num);
        bool some = found.Length > 0;
        PdfStream AsFound()
        {
            if (some && file != null && file.IsDocumentMetadata(num)) DocumentMetadataReadAsFound = num;
            return st;
        }
        if (IO.Filters.ReadsAsMetadata(st.Dictionary, found[..Math.Min(found.Length, most)], found.Length <= most, out bool foundUnpacks)) return AsFound();
        var key = _perObjectKeys ? ObjectKey(_key, num, gen, _streams) : _key;
        byte[] start;
        bool whole = found.Length <= most + 32 || (_streams == CryptMethod.Aes && key.Length is not (16 or 32));
        if (whole) start = Decrypt(found, num, gen, _streams, null, "The stream");
        // RC4 decrypts byte by byte and AES block by block from the start, so the start alone can be decrypted.
        else if (_streams == CryptMethod.Rc4) start = Crypto.Rc4(key, found[..most]);
        else start = Crypto.AesCbc(key, found[..16].ToArray(), found.Slice(16, most), false, PaddingMode.None);
        // Decrypting gives nothing for data that is too short to be encrypted at all. Only what AES makes of no
        // data, 16 bytes to start with and one block of padding, is an empty packet that was encrypted.
        bool nothing = start.Length == 0 && !(_streams == CryptMethod.Aes && found.Length == 32);
        bool decryptedUnpacks = false, told = false;
        bool? encrypted;
        if (!nothing && IO.Filters.ReadsAsMetadata(st.Dictionary, start, whole, out decryptedUnpacks)) encrypted = true;
        // Where neither begins as XML, compressed data that unpacks one way and not the other still tells which it is.
        else if (!nothing && foundUnpacks != decryptedUnpacks) encrypted = decryptedUnpacks;
        // What AES encrypted comes in blocks of 16 bytes, two at least: other data is not taken for it unseen.
        else if (_unsure == true && (nothing || (_streams == CryptMethod.Aes && found.Length % 16 != 0))) encrypted = false;
        // Nothing tells. The stream is taken for what _unsure says, and that is told.
        else { encrypted = _unsure; told = true; }
        if (told)
            file?.Warn(PdfWarningKind.StreamNotDecoded, FormattableString.Invariant($"The metadata stream of object {num} is in a file that ")
                + (_unsure is null ? "leaves its metadata readable (/EncryptMetadata false)" : "contradicts itself on whether its metadata is encrypted")
                + ", and it reads as metadata neither as it stands nor after decrypting: it does not unpack, or does not begin as XML does. "
                + (_unsure is null ? "It is kept as the file has it."
                    : _unsure == true ? "It was decrypted, because the file says under its key (/Perms) that its metadata is encrypted."
                    : "It is kept as the file has it, because the file says under its key (/Perms) that its metadata is not encrypted."), num);
        if (encrypted != true) return AsFound();
        _readAsFound.Remove(num);
        st.RawData = whole ? start : Decrypt(found, num, gen, _streams, file, "The stream");
        return st;
    }

    /// <summary>
    /// Whether a dictionary is a signature, whose value (/Contents) is the one string of a protected file that is
    /// never encrypted (ISO 32000-2, 7.6.2): the bytes that are signed are counted around it, so it is written
    /// last, as it is. A signature says what it is (/Type /Sig, or /DocTimeStamp for a time stamp), or leaves its
    /// type out and has the byte range that is signed, which is pairs of numbers, and the name of its handler. The
    /// dictionary of a stream, which gives the length of its data, is no signature whatever else it holds: its
    /// /Filter says how the data is packed. Only what the dictionary holds itself is looked at: nothing is loaded.
    /// </summary>
    internal static bool IsSignature(PdfDictionary d) =>
        d["Contents"] is PdfString && d["Type"] switch
        {
            PdfName type => type.Value is "Sig" or "DocTimeStamp",
            null => d["ByteRange"] is PdfArray { Count: > 0 } range && range.Count % 2 == 0 && range.Items.TrueForAll(item => item is PdfNumber)
                && d["Filter"] is PdfName && !d.ContainsKey("Length"),
            _ => false,
        };

    /// <summary>
    /// Whether a stream is an embedded file stream, which is what an attachment is stored in. It says so itself
    /// (/Type /EmbeddedFile), or a file specification names it as one, which only the file as a whole can tell:
    /// see <see cref="IO.PdfReader.IsEmbeddedFile"/>. An object stream is never one.
    /// </summary>
    private static bool IsAttachment(string? type, int num, IO.PdfReader? file) =>
        type == "EmbeddedFile" || (type != "ObjStm" && file != null && file.IsEmbeddedFile(num));

    /// <summary>
    /// Takes the /Crypt filter off a stream that has one, alone or as the first of its filters. Such a stream is
    /// encrypted with the crypt filter that the parameters of /Crypt name, and not with the file's. The data is
    /// left as it is here: the caller decrypts it.
    /// </summary>
    /// <param name="d">The dictionary of the stream.</param>
    /// <param name="num">The number of the stream, for a message.</param>
    /// <param name="name">The crypt filter that is named. Without a name it is Identity: not encrypted.</param>
    /// <exception cref="PdfNotSupportedException">/Crypt stands where it cannot be applied: after another filter, or twice.</exception>
    private static bool TakeCryptFilter(PdfDictionary d, int num, out string name)
    {
        name = "Identity";
        static bool IsCrypt(PdfObject? o) => o?.Resolve() is PdfName { Value: "Crypt" };
        PdfObject? filter = d.Get("Filter"), parms = d.Get("DecodeParms");
        var filters = filter as PdfArray;
        bool taken = IsCrypt(filter) || (filters is { Count: > 0 } && IsCrypt(filters.Items[0]));
        // Lists are made anew: the ones in the file may be objects that other streams name as well.
        var rest = filters is null ? new List<PdfObject>() : filters.Items.Skip(taken ? 1 : 0).ToList();
        if (rest.Exists(IsCrypt))
            throw new PdfNotSupportedException(FormattableString.Invariant($"The stream of object {num} has the filter /Crypt, which says how the stream is encrypted, after another filter or more than once. That is not supported: /Crypt has to be the first filter of a stream, and nothing says how to decrypt this one. {SaveACopy}"));
        if (!taken) return false;
        // One dictionary beside a list of filters is taken for each of them, as the code that unpacks has it.
        if (((parms is PdfArray list ? (list.Count > 0 ? list[0] : null) : parms) as PdfDictionary)?.GetName("Name") is { } named) name = named;
        if (rest.Count == 0) { d.Remove("Filter"); d.Remove("DecodeParms"); return true; }
        d["Filter"] = new PdfArray(rest);
        if (parms is PdfArray all) d["DecodeParms"] = new PdfArray(all.Items.Skip(1));
        return true;
    }
}

/// <summary>
/// Encrypts the strings and streams of a document as it is written: with AES-256 (security handler revision 6) and
/// new passwords, or with the protection of the file the document was opened from.
/// </summary>
internal sealed class Encryptor
{
    private readonly byte[] _key;
    private readonly bool _perObjectKeys;
    private readonly CryptMethod _strings = CryptMethod.Aes, _streams = CryptMethod.Aes;
    // A file that leaves its metadata in the clear (/EncryptMetadata false) has the metadata of the document
    // written as it is. A metadata stream elsewhere is written as it is too and says so itself, with the crypt
    // filter Identity, because programs differ in whether they take such a stream for encrypted. Metadata is what
    // says it is (/Type /Metadata), is named as the /Metadata of something, and is named in no other way: see
    // FindMetadata. A stream that only says it is metadata is encrypted like any stream, and written without
    // those words, which would make a program take it for readable. Versions 1 and 2 have no such entry and no
    // crypt filters: there every stream is encrypted. Where it is not certain that a stream is metadata, it is
    // encrypted: nothing is written in the clear that the file had encrypted, and no stream is left out.
    private readonly PdfStream? _documentMetadata;
    private readonly HashSet<PdfStream>? _clearMetadata;
    private readonly PdfWarningLog? _log;
    private readonly Decryptor? _kept;
    private const string AllEncrypted = "It is saved encrypted like the other streams: the saved file has all its metadata encrypted.";

    /// <summary>
    /// The keys whose dictionary maps names that the file chooses to what is used by that name: the kinds of
    /// resources, the glyphs of a font, the appearances of an annotation by state, the named destinations. A
    /// stream that such a dictionary names "Metadata" is a picture, a glyph or an appearance, not metadata.
    /// </summary>
    private static readonly System.Collections.Frozen.FrozenSet<string> Maps = System.Collections.Frozen.FrozenSet.ToFrozenSet(
        ["XObject", "Pattern", "Shading", "ColorSpace", "Font", "ExtGState", "Properties", "CharProcs", "Dests", "N", "R", "D"], StringComparer.Ordinal);

    /// <summary>
    /// The streams that are metadata and nothing else, among everything <paramref name="trailer"/> leads to. Each
    /// says it is metadata (/Type /Metadata). An object names it as its /Metadata: not a dictionary of names that
    /// the file chooses (see <see cref="Maps"/>), and nothing that a program keeps for itself (/PieceInfo and all
    /// below it). Nothing names it in another way, as the content of a page, an attachment, a font file or an item
    /// of a list would be. And its start reads as metadata: <see cref="IO.Filters.ReadsAsMetadata"/>, which looks
    /// at a few thousand bytes. Every object is visited twice at the most, and is read if it was not yet: saving
    /// reads them all anyway.
    /// </summary>
    private static HashSet<PdfStream> FindMetadata(PdfDictionary trailer)
    {
        var same = ReferenceEqualityComparer.Instance;
        var more = new HashSet<PdfStream>(same);
        HashSet<PdfObject> seen = new(same), maps = new(same), kept = new(same);
        var named = new List<(PdfObject By, PdfStream Stream)>();
        var open = new Stack<PdfObject>();
        // Found below /PieceInfo after it was found elsewhere, an object is gone through once more, for what is below it.
        void Named(PdfObject by, bool byKept, string? key, PdfObject value)
        {
            var held = value.Resolve();
            if (held is PdfStream stream) { if (key == "Metadata") named.Add((by, stream)); else more.Add(stream); }
            if (held is not (PdfDictionary or PdfArray or PdfStream)) return;
            if (held is PdfDictionary && key != null && Maps.Contains(key)) maps.Add(held);
            bool below = (byKept || key == "PieceInfo") && kept.Add(held);
            if (seen.Add(held) || below) open.Push(held);
        }
        open.Push(trailer);
        while (open.TryPop(out var next))
        {
            bool byKept = kept.Contains(next);
            if (next is PdfArray list) foreach (var item in list.Items) Named(next, byKept, null, item);
            else foreach (var (key, value) in (next as PdfStream)?.Dictionary.Entries ?? ((PdfDictionary)next).Entries) Named(next, byKept, key, value);
        }
        var metadata = new HashSet<PdfStream>(same);
        foreach (var (by, stream) in named)
            (stream.Dictionary.GetName("Type") == "Metadata" && !maps.Contains(by) && !kept.Contains(by) ? metadata : more).Add(stream);
        metadata.ExceptWith(more);
        int most = IO.Filters.MetadataTrialInput;
        metadata.RemoveWhere(stream => !IO.Filters.ReadsAsMetadata(stream.Dictionary, stream.RawData.Span[..Math.Min(stream.RawData.Length, most)], stream.RawData.Length <= most, out _));
        return metadata;
    }

    public PdfDictionary Dictionary { get; } = new();

    /// <summary>
    /// False when strings are encrypted and streams are not. Packed into an object stream, a string is encrypted
    /// only with the stream, so it would be in the clear: each object then has to be written on its own.
    /// </summary>
    public bool MayPackObjects => !(_strings != CryptMethod.None && _streams == CryptMethod.None);

    /// <summary>AES-256, revision 6, with new passwords and a new key.</summary>
    public Encryptor(string userPassword, string ownerPassword, PdfPermissions permissions)
    {
        _key = RandomNumberGenerator.GetBytes(32);
        var user = Crypto.ModernPassword(userPassword);
        var owner = Crypto.ModernPassword(ownerPassword);
        var uSalts = RandomNumberGenerator.GetBytes(16);
        var u = Crypto.Concat(Crypto.Hash(6, user, uSalts[..8], null), uSalts);
        var ue = Crypto.AesCbc(Crypto.Hash(6, user, uSalts[8..], null), new byte[16], _key, true, PaddingMode.None);
        var oSalts = RandomNumberGenerator.GetBytes(16);
        var o = Crypto.Concat(Crypto.Hash(6, owner, oSalts[..8], u), oSalts);
        var oe = Crypto.AesCbc(Crypto.Hash(6, owner, oSalts[8..], u), new byte[16], _key, true, PaddingMode.None);

        // Reserved bits must be set; the value is stored as a signed 32-bit number.
        int p = unchecked((int)0xFFFFF0C0) | (int)(permissions & PdfPermissions.All);
        var perms = new byte[16];
        BitConverter.GetBytes(p).CopyTo(perms, 0);
        perms[4] = perms[5] = perms[6] = perms[7] = 0xFF;
        perms[8] = (byte)'T'; perms[9] = (byte)'a'; perms[10] = (byte)'d'; perms[11] = (byte)'b';
        RandomNumberGenerator.GetBytes(4).CopyTo(perms, 12);

        var d = Dictionary;
        d.Set("Filter", "Standard");
        d.Set("V", 5L);
        d.Set("R", 6L);
        d.Set("Length", 256L);
        var filter = new PdfDictionary();
        filter.Set("CFM", "AESV3");
        filter.Set("AuthEvent", "DocOpen");
        filter.Set("Length", 32L);
        d["CF"] = new PdfDictionary { ["StdCF"] = filter };
        d.Set("StmF", "StdCF");
        d.Set("StrF", "StdCF");
        d["O"] = new PdfString(o, hex: true);
        d["U"] = new PdfString(u, hex: true);
        d["OE"] = new PdfString(oe, hex: true);
        d["UE"] = new PdfString(ue, hex: true);
        d["Perms"] = new PdfString(Crypto.AesEcb(_key, perms, true), hex: true);
        d.Set("P", (long)p);
    }

    /// <summary>
    /// The protection of the file that was opened, written back: the same passwords, permissions, methods and
    /// length of key. AES-256 keeps the key of the file and its password entries byte for byte, because with one
    /// password the entries of the other cannot be made again. RC4 and AES-128 make the key anew from the user
    /// password and the identifier of the file that is written, which is new on every save: a key that was kept
    /// would not match the new identifier, and with the old identifier kept as well, the original and the copy
    /// would encrypt objects of the same number with the same RC4 key stream.
    /// </summary>
    /// <param name="kept">The protection the file was opened with, opened with the owner password.</param>
    /// <param name="id">The first identifier of the file that is written.</param>
    /// <param name="catalog">The document catalog.</param>
    /// <param name="trailer">The trailer, which leads to everything that is written.</param>
    /// <param name="log">Where a stream that was made here is told about.</param>
    public Encryptor(Decryptor kept, byte[] id, PdfDictionary catalog, PdfDictionary trailer, PdfWarningLog? log)
    {
        _log = log;
        _kept = kept;
        _strings = kept.Strings;
        _streams = kept.Streams;
        if (kept.MetadataInTheClear && _streams != CryptMethod.None)
        {
            // The document is not changed: a stream that the catalog names and that is not left readable stays
            // where it is, encrypted like any stream.
            _clearMetadata = FindMetadata(trailer);
            _documentMetadata = catalog.Get("Metadata") as PdfStream;
        }
        // The metadata of the document that was readable in the file, and is encrypted in the copy with all the
        // rest: told here, because saving may have written it anew as another stream. Told before it is noted as
        // told: strict mode throws here, on every save.
        else if (_streams != CryptMethod.None && kept.DocumentMetadataReadAsFound is int number && !kept.WasTold(number))
        {
            log?.Add(PdfWarningKind.ObjectRepaired, FormattableString.Invariant($"The stream of object {number}, the metadata of the document, was read as the file has it, without decrypting it: {kept.SaysOfItsMetadata}. {AllEncrypted}"), number);
            kept.TellOnce(number);
        }
        var d = Dictionary;
        foreach (var (key, value) in kept.ForWriting.Entries)
            d[key] = value is PdfDictionary filters ? CopyFilters(filters, kept) : value;
        if (kept.Revision >= 5)
        {
            _key = kept.Key;
            d.Set("Length", 256L);
            return;
        }
        _perObjectKeys = true;
        _key = Decryptor.FileKey(kept.PaddedUserPassword!, kept.OwnerEntry, kept.P, id, kept.Revision, kept.Key.Length, kept.EncryptMetadataInTheCopy);
        d["U"] = new PdfString(Decryptor.UserEntry(_key, id, kept.Revision), hex: true);
        // The length that opened the file, in bits; revision 2 has no other.
        if (kept.Version >= 2) d.Set("Length", (long)kept.KeyBits);
    }

    /// <summary>For adding to a protected file: the very key of the file, and nothing of its protection changed.</summary>
    public Encryptor(Decryptor kept)
    {
        (_kept, _strings, _streams, _key, _perObjectKeys) = (kept, kept.Strings, kept.Streams, kept.Key, kept.Revision < 5);
    }

    /// <summary>The crypt filters of the file, each saying the length of the key that opened it, in bytes.</summary>
    private static PdfDictionary CopyFilters(PdfDictionary filters, Decryptor kept)
    {
        var copy = new PdfDictionary();
        foreach (var (name, value) in filters.Entries)
        {
            var filter = new PdfDictionary((PdfDictionary)value);
            filter.Set("Length", (long)kept.Key.Length);
            copy[name] = filter;
        }
        return copy;
    }

    private byte[] Encrypt(ReadOnlySpan<byte> data, int num, CryptMethod method)
    {
        var key = _perObjectKeys ? Decryptor.ObjectKey(_key, num, 0, method) : _key;
        if (method == CryptMethod.Rc4) return Crypto.Rc4(key, data);
        var iv = RandomNumberGenerator.GetBytes(16);
        return Crypto.Concat(iv, Crypto.AesCbc(key, iv, data, true, PaddingMode.PKCS7));
    }

    /// <summary>A string of the object with this number, encrypted; null when strings are not encrypted.</summary>
    public byte[]? EncryptString(ReadOnlySpan<byte> data, int num) => _strings == CryptMethod.None ? null : Encrypt(data, num, _strings);

    /// <summary>The data of a stream, the object with this number, encrypted; null when it is written as it is.</summary>
    public byte[]? EncryptStream(PdfStream stream, int num)
    {
        if (_streams == CryptMethod.None || _clearMetadata?.Contains(stream) == true) return null;
        // A stream that the file had in the clear, because it says it is metadata, and that the copy has encrypted:
        // nothing of it is lost, and whoever read it without a password no longer can. Told once for a document.
        // Told before it is noted as told: strict mode throws here, on every save.
        if (_kept != null && stream.RawData.Length > 0 && stream.Dictionary.GetName("Type") == "Metadata" && stream.Origin?.Decryptor is { } from && from.WasReadAsFound(stream.OriginNumber) && !from.WasTold(stream.OriginNumber))
        {
            IO.Filters.Report(stream, _log, PdfWarningKind.ObjectRepaired, $"{IO.Filters.Capital(IO.Filters.Describe(stream))} says it is metadata (/Type /Metadata) and was read as the file has it, without decrypting it: {from.SaysOfItsMetadata}. "
                + (_clearMetadata is null ? AllEncrypted
                    : "It is saved encrypted like the other streams, because it is not certain that it is metadata: no object names it as its metadata (/Metadata), it is used as something else as well, or it does not begin as XML does. The saved file does not say of it that it is metadata."));
            from.TellOnce(stream.OriginNumber);
        }
        return Encrypt(stream.RawData.Span, num, _streams);
    }

    /// <summary>
    /// The dictionary a stream is written with. Metadata that is left in the clear, other than the document's,
    /// names the crypt filter Identity for itself: see <see cref="MarkedAsClear"/>. A stream that says it is
    /// metadata and is encrypted, in a file that leaves its metadata in the clear, is written without saying so:
    /// a program that takes every metadata stream of such a file for readable would read it as noise. Both are
    /// copies: the stream is not changed.
    /// </summary>
    public PdfDictionary DictionaryFor(PdfStream stream)
    {
        if (_clearMetadata is null || stream.Dictionary.GetName("Type") != "Metadata") return stream.Dictionary;
        if (_clearMetadata.Contains(stream)) return ReferenceEquals(stream, _documentMetadata) ? stream.Dictionary : MarkedAsClear(stream.Dictionary);
        var copy = new PdfDictionary(stream.Dictionary);
        copy.Remove("Type");
        return copy;
    }

    /// <summary>
    /// The dictionary of a stream with /Crypt put before its filters, and the name Identity as the parameter of
    /// that: the stream is not encrypted, whatever the file says of its streams. A copy: the stream is not changed.
    /// </summary>
    public static PdfDictionary MarkedAsClear(PdfDictionary of)
    {
        var copy = new PdfDictionary();
        foreach (var (key, value) in of.Entries)
            if (key is not ("Filter" or "DecodeParms" or "DP")) copy[key] = value;
        PdfObject? filter = of.Get("Filter"), parms = of.Get("DecodeParms") ?? of.Get("DP");
        var filters = new List<PdfObject> { new PdfName("Crypt") };
        if (filter is PdfArray list) filters.AddRange(list.Items);
        else if (filter != null) filters.Add(filter);
        var all = new List<PdfObject> { new PdfDictionary { ["Name"] = new PdfName("Identity") } };
        // One dictionary beside a list of filters is taken for each of them, as the code that unpacks has it.
        for (int i = 1; i < filters.Count; i++)
            all.Add((parms is PdfArray each ? (i - 1 < each.Count ? each[i - 1] : null) : parms) ?? PdfNull.Instance);
        copy["Filter"] = new PdfArray(filters);
        copy["DecodeParms"] = new PdfArray(all);
        return copy;
    }
}

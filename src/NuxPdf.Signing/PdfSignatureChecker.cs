using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using NuxPdf.Forms;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf.Signing;

/// <summary>
/// Checks the signatures of a PDF file: whether each fits the bytes of the file, what was added since, who signed, and whether the certificate leads to a root that you trust.
/// </summary>
/// <remarks>
/// <para>
/// Rely on a file only where <see cref="PdfSignatureReport.Problems"/> is empty, and where everybody who signed is somebody you expect. A file that anybody signed has no problems either if you trust the issuer of the certificate, and the box of a further signature can cover the text.
/// </para>
/// <para>
/// NuxPdf never goes online. So it does not know whether a certificate was withdrawn, and says so as a problem unless <see cref="AcceptUnknownRevocation"/> is set. It says nothing about the effect of a signature in law.
/// The page "Check signed PDFs" of the guide has a whole program, and says what no check can find.
/// </para>
/// </remarks>
[UnsupportedOSPlatform("browser")]
public sealed class PdfSignatureChecker
{
    // As many as there are saves that are looked through: each signature is a save of its own.
    private const int MostSignatures = 64;
    private const string TooMuch = "To read the file as it was at each signature takes far more than its size accounts for.";
    private PdfSignatureChanges _accepted = PdfSignatureChanges.Signatures | PdfSignatureChanges.Proofs;

    /// <summary>A checker that trusts the issuers you name.</summary>
    /// <param name="trustedRoots">The certificates of the issuers at the top (roots) whose word you take for who signed. With none of them no signature is trusted. Give the certificates of issuers in the middle with them where files lack those: they help to find the way to a root, and are trusted for nothing else.</param>
    public PdfSignatureChecker(X509Certificate2Collection trustedRoots)
    {
        ArgumentNullException.ThrowIfNull(trustedRoots);
        if (OperatingSystem.IsBrowser()) throw new PdfNotSupportedException("NuxPdf cannot check signatures in a browser (Blazor WebAssembly): .NET has no certificates there.");
        SameVersion.Require();
        TrustedRoots = [.. trustedRoots];
    }

    internal X509Certificate2Collection TrustedRoots { get; }

    /// <summary>The roots of the time stamp servers whose clock you trust. With none of them no time is proven. A time stamp proves its time only as long as the certificate of the server has not run out.</summary>
    public X509Certificate2Collection TimestampRoots { get; } = [];

    /// <summary>
    /// What may have been added after a signature without being a problem, where the signature does not forbid it. Further signatures and proofs, unless you set
    /// something else. <see cref="PdfSignatureChanges.Other"/> cannot be accepted.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value has <see cref="PdfSignatureChanges.Other"/> in it, or is none of the values.</exception>
    public PdfSignatureChanges AcceptedChanges
    {
        get => _accepted;
        set
        {
            if (((int)value & ~31) != 0) throw new ArgumentOutOfRangeException(nameof(value), value, "Changes of other kinds cannot be accepted: what they do to the document is not known.");
            _accepted = value;
        }
    }

    /// <summary>
    /// True to say that you know that NuxPdf cannot tell whether a certificate was withdrawn, and that it is no problem for you, or that your program asks the issuer itself.
    /// </summary>
    public bool AcceptUnknownRevocation { get; set; }

    /// <summary>The password of a protected file.</summary>
    public string? Password { get; set; }

    /// <summary>Checks a file that is in memory.</summary>
    /// <param name="pdf">The file. It is not changed, and must not be while it is checked.</param>
    /// <returns>What was found out. A file that is damaged, or has no signature, has a problem that says so.</returns>
    /// <exception cref="PdfPasswordException">The password is missing or wrong.</exception>
    public PdfSignatureReport Check(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        var problems = new List<string>();
        var checks = new List<PdfCheckedSignature>();
        Work? work = null;
        try
        {
            var file = Open(pdf);
            var found = Find(file);
            var values = found.Select(one => one.Value).ToList();
            work = new Work(new AddedPart(pdf, file), file, values, Math.Max(1_000_000_000, 200L * pdf.Length));
            // Each is checked against the whole file, so a file could be made to keep a server busy with very many of them.
            if (found.Count > MostSignatures) problems.Add(FormattableString.Invariant($"The file has {found.Count} signatures. NuxPdf checks {MostSignatures} at most, so none was checked."));
            else foreach (var (name, value) in found) checks.Add(One(pdf, file, name, value, values, work));
            if (found.Count > MostSignatures) { }
            else if (checks.Count == 0) problems.Add("The file has no signature." + (Hints(pdf) ? " Its bytes hold what looks like one (/ByteRange), and nothing in the document leads to it: it was taken out, or the file is damaged." : ""));
            else if (checks.All(check => check.IsTimestamp)) problems.Add("Nobody signed the file: it has a time stamp and no signature.");
        }
        catch (PdfPasswordException) { throw; }
        catch (PdfException e) { problems.Add("The file is not in order, so what it shows cannot be compared with what was signed. " + Why(e) + (checks.Count == 0 && Hints(pdf) ? " Its bytes hold what looks like a signature (/ByteRange), and none was checked." : "")); }
        finally { work?.Dispose(); }
        checks = [.. checks.OrderBy(check => check.SignedLength)];
        var notes = new List<string>();
        foreach (var check in checks)
        {
            string which = $"{(check.IsTimestamp ? "Time stamp" : "Signature")} \"{PdfForm.Cut(check.FieldName)}\": ";
            problems.AddRange(check.Problems.Select(problem => which + problem));
            notes.AddRange(check.Told.Select(note => which + note));
        }
        return new PdfSignatureReport(checks, problems, notes);
    }

    /// <summary>What went wrong, without the advice for a program that opens or signs the file.</summary>
    private static string Why(PdfException e) =>
        e.Message.Replace(PdfWarningLog.StrictAdvice, "", StringComparison.Ordinal).Replace(PreparedSignature.CannotSign + PreparedSignature.SaveFirst, "", StringComparison.Ordinal);

    /// <summary>What one call has done so far. A file can have many signatures, and what is found for one of them serves the others.</summary>
    private sealed class Work(AddedPart added, PdfReader file, List<PdfDictionary> signatures, long most) : IDisposable
    {
        private readonly List<PdfReader> _earlier = [];
        /// <summary>Counts what is unpacked for the file as it was at an earlier time. It can be all of the file, for each signature and each save again.</summary>
        public PdfReader Keep(PdfReader earlier)
        {
            _earlier.Add(earlier);
            return earlier;
        }
        /// <summary>The file as it was after a save, by where that ends.</summary>
        public Dictionary<int, PdfReader> States { get; } = [];
        public PdfReader At(int end, Func<PdfReader> open) => States.TryGetValue(end, out var state) ? state : States[end] = Keep(open());
        /// <summary>For a save, by where it ends: whether it added nothing but signatures and proofs to what the file was before it, and whether a signature field is among that.</summary>
        public Dictionary<int, (bool Same, bool NewField)> Steady { get; } = [];
        /// <summary>Whether that is more than can have a reason.</summary>
        public bool IsTooMuch => _earlier.Sum(one => one.UnpackedBytes) > most;
        private X509Certificate2Collection? _certificates;
        /// <summary>The certificates that the file has anywhere: in its signatures and time stamps, and in its store of proofs. Whoever made the file chose them.</summary>
        public X509Certificate2Collection Certificates() => _certificates ??= CertificatesOf(file, signatures);
        public AddedPart Added => added;
        /// <summary>
        /// The saves, by where they end, of which every object is known to belong to the document, and how many tables without a name nothing in it leads to.
        /// An earlier signature is followed by more of these than a later one, by the same and others.
        /// </summary>
        public Dictionary<int, int> Whole { get; } = [];
        /// <summary>For the state of the file after a save, by where that ends: the signatures it shows, each by its value.</summary>
        public Dictionary<int, List<(string Name, string Value)>> Shown { get; } = [];
        /// <summary>How many values have been compared.</summary>
        public long Steps;

        public void Dispose()
        {
            foreach (var one in _certificates ?? []) one.Dispose();
        }
    }

    /// <summary>Whether bytes look as if there were a signature in them.</summary>
    private static bool Hints(byte[] pdf) => pdf.AsSpan().IndexOf("/ByteRange"u8) >= 0;

    private static X509Certificate2Collection CertificatesOf(PdfReader file, List<PdfDictionary> signatures)
    {
        var all = new X509Certificate2Collection();
        var met = new HashSet<string>();
        void Add(X509Certificate2 one)
        {
            if (all.Count < MessageCheck.MostHelpers && met.Add(one.Thumbprint)) all.Add(one);
            else one.Dispose();
        }
        // The same value or stream can be named very many times. Each is read once.
        foreach (var held in signatures.Select(one => one.Get("Contents")).OfType<PdfString>().Distinct(ReferenceEqualityComparer.Instance).Cast<PdfString>())
            if (all.Count < MessageCheck.MostHelpers) MessageCheck.Collect(held.Bytes, Add);
        foreach (var stream in (Catalog(file).GetDict("DSS")?.GetArray("Certs")?.Items.Take(MessageCheck.MostHelpers) ?? []).Select(item => item.Resolve()).OfType<PdfStream>().Distinct(ReferenceEqualityComparer.Instance).Cast<PdfStream>())
            try { if (stream.RawData.Length <= MessageCheck.LongestHelper) Add(X509CertificateLoader.LoadCertificate(Unpacking.Unpack(stream, MessageCheck.LongestHelper))); }
            catch (Exception e) when (e is PdfException or System.Security.Cryptography.CryptographicException) { }
        return all;
    }

    private PdfReader Open(byte[] file)
    {
        try { return new(file, Password ?? "", new PdfWarningLog(strict: true), noteKeysTwice: true); }
        catch (PdfPasswordException) when (string.IsNullOrEmpty(Password)) { throw new PdfPasswordException("This PDF is password protected, and without the password it cannot be checked. Give the checker its Password."); }
    }

    private static PdfDictionary Catalog(PdfReader file) => file.Trailer.Get("Root") as PdfDictionary ?? throw new PdfFormatException("The file has no catalog.");

    /// <summary>Every signature that the file has: those of its fields, a certification, and those that only a page shows.</summary>
    private static List<(string Name, PdfDictionary Value)> Find(PdfReader file)
    {
        var catalog = Catalog(file);
        var fields = new PreparedSignature.FieldWalk(file, catalog.GetDict("AcroForm")).Fields;
        return [.. PreparedSignature.Signatures(file, catalog, fields).Select(one => (fields.Find(field => ReferenceEquals(field.Value, one.Value))?.Name ?? "", one.Value))];
    }

    private PdfCheckedSignature One(byte[] pdf, PdfReader file, string name, PdfDictionary value, List<PdfDictionary> all, Work work)
    {
        var check = new PdfCheckedSignature(name) { IsTimestamp = RevisionComparison.IsTimestamp(value) == true };
        var (gap, after, end, number, why) = Range(pdf, file, value);
        if (why is not null)
        {
            check.FitsTheBytes = PdfFinding.No;
            check.Changes = PdfSignatureChanges.Other;
            check.Found.Add("The signature is not for the file from its first byte on: " + why + ".");
            return check;
        }
        if (end != pdf.Length && work.IsTooMuch)
        {
            check.Changes = PdfSignatureChanges.Other;
            check.Found.Add(TooMuch + " This signature was not checked.");
            return check;
        }
        // The document that was signed has to be one by itself, with this signature in it.
        PdfReader signed;
        PdfDictionary its;
        try
        {
            byte[] whole = end == pdf.Length ? pdf : pdf[..end];
            signed = end == pdf.Length ? file : work.Keep(Open(whole));
            if (PlaceOf(signed, number) != PlaceOf(file, number) || SignatureIn(signed.GetRef(number)) is not { } same)
                throw new PdfFormatException("The signature is not one of the document that it is for.");
            var shown = Find(signed);
            work.Shown.TryAdd(EndOf(pdf, end), [.. shown.Select(one => (one.Name, ValueOf(one.Value)))]);
            if (!shown.Exists(one => ReferenceEquals(one.Value, same)))
                throw new PdfFormatException("The signature is not one of the document that it is for.");
            its = same;
            if (!Ends(whole)) throw new PdfFormatException("It does not end with the mark at the end of every file (%%EOF): its bytes were changed afterwards, or only a part of a file was signed.");
        }
        catch (PdfException e)
        {
            check.FitsTheBytes = PdfFinding.No;
            check.Changes = PdfSignatureChanges.Other;
            check.Found.Add("What was signed is no document by itself. " + Why(e));
            return check;
        }
        check.SignedLength = end;
        if (RevisionComparison.IsTimestamp(its) is null) check.Found.Add("It says that it is a signature and a time stamp at once (/Type and /SubFilter), so what it stands for is not known.");
        else MessageCheck.Check(check, its.GetName("SubFilter"), ((PdfString)its.Get("Contents")!).Bytes, pdf, gap, after, end, this, work.Certificates);
        check.StatedTime ??= PdfDocumentInfo.ParseDate(its.GetText("M"));
        Since(check, pdf, signed, file, its, all, work);
        if (check.FitsTheBytes == PdfFinding.Yes && !AcceptUnknownRevocation) check.Found.Add("Whether the certificate was withdrawn is not known: NuxPdf never goes online.");
        return check;
    }

    // ---- which bytes ----

    /// <summary>The bytes that a signature is for, or why it is for none that count. The gap is from <c>Gap</c> to <c>After</c>.</summary>
    private static (int Gap, int After, int End, int Number, string? Why) Range(byte[] pdf, PdfReader file, PdfDictionary value)
    {
        (int, int, int, int, string?) No(string why) => (0, 0, 0, 0, why);
        if (file.KeysTwice!.ContainsKey(value)) return No("it has an entry twice, and which of the two counts is not known");
        if (value.Get("ByteRange") is not PdfArray { Count: 4 } range || range.Items.Any(item => item.Resolve() is not PdfNumber { IsInteger: true, Value: >= 0 and <= int.MaxValue })) return No("it does not say which bytes it is for");
        long first = ((PdfNumber)range[0]).AsLong, gap = ((PdfNumber)range[1]).AsLong, after = ((PdfNumber)range[2]).AsLong, end = after + ((PdfNumber)range[3]).AsLong;
        if (first != 0 || gap <= 0 || after < gap + 2 || end <= after || end > pdf.Length) return No("the bytes it names are not two parts of the file with one gap");
        if (value.Get("Contents") is not PdfString held) return No("it has no value");
        var left = pdf.AsSpan((int)gap, (int)(after - gap));
        if (left[0] != '<' || left[^1] != '>' || left[1..^1].ContainsAnyExcept("0123456789ABCDEFabcdef"u8)) return No("something else than the signature stands in the gap that it leaves");
        if (left.Length % 2 != 0 || !Convert.FromHexString(System.Text.Encoding.ASCII.GetString(left[1..^1])).AsSpan().SequenceEqual(held.Bytes)) return No("the gap that it leaves is not its own value");
        // The gap has to be in this very signature, not in a copy of it that stands elsewhere.
        int number = file.Places.Where(place => place.At < gap).OrderByDescending(place => place.At).Select(place => place.Number).FirstOrDefault();
        if (number == 0) return No("no object of the file is where it says");
        var at = new PdfParser(pdf, file, (int)PlaceOf(file, number));
        try { if (at.ParseIndirect(out _) != number || at.Pos < after || !ReferenceEquals(SignatureIn(file.GetRef(number)), value)) return No("the gap that it leaves is in another object"); }
        catch (PdfException) { return No("the object it stands in cannot be read"); }
        return ((int)gap, (int)after, (int)end, number, null);
    }

    /// <summary>The signature that an object is, or that is written into the field that it is.</summary>
    private static PdfDictionary? SignatureIn(PdfObject value) => value.Resolve() is not PdfDictionary one ? null : one.ContainsKey("ByteRange") ? one : one["V"] as PdfDictionary;

    private static long PlaceOf(PdfReader file, int number) => file.Places.FirstOrDefault(place => place.Number == number, (0, -1)).At;

    /// <summary>Whether bytes end as a file does: %%EOF, and a line end or none.</summary>
    private static bool Ends(ReadOnlySpan<byte> file) => file.TrimEnd("\r\n "u8).EndsWith("%%EOF"u8);

    // ---- what was added since ----

    private void Since(PdfCheckedSignature check, byte[] pdf, PdfReader signed, PdfReader file, PdfDictionary its, List<PdfDictionary> all, Work work)
    {
        check.ChangesPermitted = PdfFinding.Yes;
        if (check.SignedLength == pdf.Length) return;
        // What was found before something could not be judged counts all the same.
        RevisionComparison? compared = null;
        long? level = null;
        bool said = false, newField = false, judged = false, again = false;
        try
        {
            var saves = work.Added.Read(check.SignedLength, signed.LastTableAt, Math.Min(signed.Trailer.GetInt("Size"), signed.HighestNumber + 1L), Math.Max(signed.Trailer.GetInt("Size"), signed.HighestNumber + 1L));
            if (saves.Count == 0) return;
            (level, var locks) = Rules(signed, its);
            // Those that were in the signed document are no further ones, this one too.
            var further = Further(file, all, check.SignedLength);
            compared = new RevisionComparison(signed, file, further, locks, ref work.Steps);
            check.Changes = compared.Changes;
            check.ChangesPermitted = Permitted(compared, level);
            newField = compared.NewSignatureField;
            if (said = compared.Other.Count > 0) check.Found.Add("The document was changed after it was signed: " + string.Join("; ", compared.Other) + ".");
            RequireNoneTwice(file);
            RequireNoneGone(pdf, file, saves, all, work);
            // A change that a later save took back was made all the same: the file still has what it showed then.
            int from = EndOf(pdf, check.SignedLength);
            work.States.TryAdd(from, signed);
            foreach (var save in saves.SkipLast(1))
            {
                var then = work.At(save.End, () => Open(pdf[..save.End]));
                // Most saves add a signature or proofs to the one before. Such a save is looked at once for all signatures, or many signatures would take very long.
                if (!work.Steady.TryGetValue(save.End, out var steady))
                {
                    var step = new RevisionComparison(work.States[from], then, Further(then, SignaturesOf(then), from), new PreparedSignature.Locks(), ref work.Steps);
                    RequireNoneTwice(then);
                    work.Steady[save.End] = steady = ((step.Changes & ~(PdfSignatureChanges.Signatures | PdfSignatureChanges.Proofs)) == 0, step.NewSignatureField);
                }
                from = save.End;
                if (steady.Same && (!steady.NewField || newField || level is null)) continue;
                var before = new RevisionComparison(signed, then, Further(then, SignaturesOf(then), check.SignedLength), locks, ref work.Steps);
                check.Changes |= before.Changes;
                newField |= before.NewSignatureField;
                var permitted = Permitted(before, level);
                if (permitted == PdfFinding.No || check.ChangesPermitted == PdfFinding.Yes) check.ChangesPermitted = permitted;
                if (before.Other.Except(compared.Other).ToList() is { Count: > 0 } back)
                {
                    said = true;
                    check.Found.Add("The document was changed after it was signed, and a later save changed it again: " + string.Join("; ", back) + ".");
                }
                if (before.Locked is { } locked && compared.Locked is null)
                {
                    said = true;
                    check.Found.Add($"The form field \"{PdfForm.Cut(locked)}\" was changed for a time, which this signature locks.");
                }
            }
            (judged, again) = (true, saves.Count > further.Count);
        }
        catch (PdfException e)
        {
            check.Changes |= PdfSignatureChanges.Other;
            if (check.ChangesPermitted != PdfFinding.No) check.ChangesPermitted = PdfFinding.Unknown;
            check.Found.Add("What was added after it was signed cannot be judged. " + Why(e));
        }
        if (compared is null) return;
        // Each further signature is a save of its own. What another one did has a name in Changes, or it is one of the things that are let pass.
        if (judged && again && (check.Changes & ~PdfSignatureChanges.Signatures) == 0)
            check.Told.Add("The file was saved again after it was signed. No change of the document was found: at most the date of the last change, the name of a program, or a part that nothing uses.");
        var beyond = check.Changes & ~AcceptedChanges & ~PdfSignatureChanges.Other;
        if (beyond != 0) check.Found.Add($"Something was added after it was signed that you did not accept: {beyond}.");
        if (compared.Locked is { } field) check.Found.Add($"The form field \"{PdfForm.Cut(field)}\" was changed, which this signature locks.");
        else if (check.ChangesPermitted == PdfFinding.No && !said) check.Found.Add("Something was added after it was signed that this signature does not permit.");
        // Of comments and properties a signature need not say anything. Then it is for the program to accept them or not.
        else if (level is not null && newField && check.ChangesPermitted == PdfFinding.Unknown) check.Found.Add("A new signature field was added, and whether this certification permits that is not known.");
    }

    private static void RequireNoneTwice(PdfReader file)
    {
        if (file.KeysTwice!.Count > 0) throw new PdfFormatException("A part of the file has an entry twice, and which of the two counts is not known.");
    }

    private static IEnumerable<PdfDictionary> SignaturesOf(PdfReader file) => Find(file).Select(one => one.Value);

    /// <summary>Those of the signatures of a file that were written to it from a place on.</summary>
    private static List<PdfDictionary> Further(PdfReader file, IEnumerable<PdfDictionary> all, int from)
    {
        var since = file.WrittenFrom(from).Select(number => SignatureIn(file.GetRef(number))).ToHashSet(ReferenceEqualityComparer.Instance);
        return [.. all.Where(since.Contains)];
    }

    private static PdfFinding Permitted(RevisionComparison compared, long? level)
    {
        const PdfSignatureChanges Always = PdfSignatureChanges.Proofs;
        var changes = compared.Changes;
        if ((changes & PdfSignatureChanges.Other) != 0 || compared.Locked is not null) return PdfFinding.No;
        if ((changes & ~Always) == 0) return PdfFinding.Yes;
        if (level is 1) return PdfFinding.No;
        if (level is 2 && (changes & PdfSignatureChanges.Comments) != 0) return PdfFinding.No;
        // No rule names these: comments where the signature says nothing, properties, and a new field in a certified document.
        if (level is null && (changes & PdfSignatureChanges.Comments) != 0 || (changes & PdfSignatureChanges.Properties) != 0 || level is not null && compared.NewSignatureField) return PdfFinding.Unknown;
        return PdfFinding.Yes;
    }

    /// <summary>What a signature says about later changes: 1 for none, 2 for filling in and signing, 3 for comments too, null where it says nothing; and the fields it locks.</summary>
    private static (long? Level, PreparedSignature.Locks Locks) Rules(PdfReader signed, PdfDictionary its)
    {
        long? level = null;
        var locks = new PreparedSignature.Locks();
        bool certifies = false;
        var references = its.Get("Reference") switch { PdfArray many => many.Items, PdfDictionary one => [one], null or PdfNull => [], _ => throw Unclear() };
        foreach (var item in references)
        {
            if (item.Resolve() is not PdfDictionary reference) throw Unclear();
            string? method = reference.GetName("TransformMethod");
            if (method is not ("DocMDP" or "FieldMDP")) continue;
            if (reference.Get("TransformParams") is not PdfDictionary parameters) throw Unclear();
            if (signed.KeysTwice!.ContainsKey(reference) || signed.KeysTwice.ContainsKey(parameters)) throw Unclear();
            certifies |= method == "DocMDP";
            if (parameters.Get("P") is { } says and not PdfNull)
                level = says is PdfNumber { IsInteger: true, AsLong: >= 1 and <= 3 and var stated } ? Math.Min(stated, level ?? 3) : throw Unclear();
            else if (method == "DocMDP") level = Math.Min(2, level ?? 3);
            if (method != "FieldMDP") continue;
            string? action = parameters.GetName("Action");
            if (action is not ("All" or "Include" or "Exclude")) throw Unclear();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var name in parameters.GetArray("Fields")?.Items ?? []) names.Add((name.Resolve() as PdfString)?.ToText() ?? throw Unclear());
            locks.Add(action, names);
        }
        if (!certifies && ReferenceEquals(Catalog(signed).GetDict("Perms")?.GetDict("DocMDP"), its)) throw Unclear();
        return (level, locks);

        static PdfFormatException Unclear() => new("What the signature says about later changes cannot be read.");
    }

    /// <summary>Refuses a signature that one of the later saves had and that the file no longer shows, and an object that such a save hides.</summary>
    private void RequireNoneGone(byte[] pdf, PdfReader file, List<AddedPart.OneSave> saves, List<PdfDictionary> all, Work work)
    {
        var there = all.Select(ValueOf).ToHashSet();
        var unnamed = new HashSet<int>();
        foreach (var save in saves)
        {
            int end = save.End;
            if (save.Unnamed > 0) unnamed.Add(save.Unnamed);
            bool last = end == saves[^1].End, known = work.Shown.TryGetValue(end, out var shown);
            if (!work.Whole.TryGetValue(end, out int tables) || tables < unnamed.Count || !last && !known)
            {
                if (!last && work.IsTooMuch) throw new PdfFormatException(TooMuch);
                var then = last ? file : work.At(end, () => Open(pdf[..end]));
                RequireUsed(then, save.Numbers, unnamed, work);
                work.Whole[end] = unnamed.Count;
                if (!last && !known) work.Shown[end] = shown = [.. Find(then).Select(one => (one.Name, ValueOf(one.Value)))];
            }
            if (last) continue;
            foreach (var (name, value) in shown!)
                if (!there.Contains(value)) throw new PdfFormatException($"The signature \"{PdfForm.Cut(name)}\" was in the file and is no longer.");
        }
    }

    /// <summary>Refuses an object that the document does not lead to, and that another program could take for a part of it; and a table that is no object to its own save, and that the document leads to.</summary>
    private static void RequireUsed(PdfReader file, IReadOnlyList<int> numbers, HashSet<int> unnamed, Work work)
    {
        var wanted = numbers.ToHashSet();
        var met = new HashSet<int>();
        var open = new Stack<PdfObject>();
        foreach (string key in new[] { "Info", "Encrypt" }) if (file.Trailer[key] is { } from) open.Push(from);
        // Objects that are only references can lead to the catalog, and a save can write them and it again. That it is the same catalog is asked elsewhere.
        // Anywhere else such an object is told: other programs do not all follow it.
        var root = file.Trailer["Root"];
        for (int steps = 0; steps < PdfObject.LongestChain && root is PdfRef one && met.Add(one.Number); steps++, root = one.Value) wanted.Remove(one.Number);
        if (file.Trailer.Get("Root") is { } catalog) open.Push(catalog);
        while ((wanted.Count > 0 || unnamed.Count > 0) && open.TryPop(out var next))
        {
            RevisionComparison.Count(ref work.Steps, 1, file);
            if (next is PdfRef to) { if (met.Add(to.Number)) { wanted.Remove(to.Number); open.Push(to.Resolve()); } }
            else if (next is PdfArray list) foreach (var item in list.Items) open.Push(item);
            else if (((next as PdfStream)?.Dictionary ?? next as PdfDictionary) is { } dict) foreach (var item in dict.Entries.Values) open.Push(item);
        }
        foreach (int number in unnamed)
            if (met.Contains(number) && file.GetRef(number).Resolve() is PdfNull) throw new PdfFormatException(FormattableString.Invariant($"The document leads to object {number}, which the table says is not there."));
        // Programs that fill in a form leave a font or a description of the form behind that nothing uses. What has data of its own, or could be taken for the
        // beginning of a document or for a page, is not left behind like that.
        foreach (int number in wanted.Order())
            if (file.GetRef(number).Resolve() is PdfStream || file.GetRef(number).Resolve() is PdfDictionary one && (one.GetName("Type") is "Catalog" or "Pages" or "Page" or "ObjStm" or "XRef" || one.ContainsKey("MediaBox") || one.ContainsKey("Pages") || one.ContainsKey("Kids") || one.ContainsKey("Root")))
                throw new PdfFormatException(FormattableString.Invariant($"Object {number} was added, and nothing in the document leads to it."));
    }

    private static string ValueOf(PdfDictionary signature) => signature.Get("Contents") is PdfString held ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(held.Bytes)) : "";

    /// <summary>The place behind the last %%EOF before an end, whatever white space follows it.</summary>
    private static int EndOf(byte[] pdf, int end) => pdf.AsSpan(0, end).TrimEnd("\0\t\n\f\r "u8).Length;
}

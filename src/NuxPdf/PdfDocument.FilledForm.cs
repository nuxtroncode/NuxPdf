using System.Security.Cryptography;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    // For a document that was opened without its owner password, and for no other: what was done to it that a save
    // may write, in the order it was done. A call of SetValue or SetChecked that succeeded, with the place of its
    // field among the entries of the file; or, with no call, a save and its time, and 1 where the document counted as changed then. Nothing else is ever added: what a
    // program does to the document in any other way is found by the comparison below, and refused.
    private readonly List<(int Entry, Action<PdfFormField>? Call, DateTimeOffset SavedAt)>? _filled;

    // The time a save of such a document writes as the time of saving, so that two documents can be saved at one time.
    private DateTimeOffset? _savingAt;

    /// <summary>For tests: the clock a save of such a document reads once, in place of the computer's.</summary>
    internal Func<DateTimeOffset>? Clock { get; set; }

    internal void NoteFilled(int entry, Action<PdfFormField> call) => _filled?.Add((entry, call, default));

    // The second reading of the file that the save before this one compared with (see RequireOnlyFilled), so that a
    // save does not repeat every save before it: the document it is, how many entries of _filled it has been taken
    // through, and the SHA-256 of the bytes of the file as they were whenever it read them. Nothing outside
    // RequireOnlyFilled reaches it, and nothing of it is an object of this document. It is here only when it has
    // been taken through all of those entries, the writing of the last save included: a save that fails part of the
    // way leaves none, and the next one reads the file anew. The first save of a document keeps none: most documents
    // are saved once, and that one save should not hash the file nor hold a second document while it writes.
    // Dispose lets go of it.
    private (PdfDocument Twin, int Through, byte[] Bytes)? _secondReading;

    // How many saves of this document have come as far as the comparison, the one that is going on included.
    private int _savesCompared;

    /// <summary>For tests: how often a save has read the file a second time from its beginning.</summary>
    internal int SecondReadings { get; private set; }

    /// <summary>For tests: every save reads the file a second time from its beginning, as every save did before NUXPDF-151.</summary>
    internal bool KeepsNoSecondReading { get; set; }

    /// <summary>
    /// Lets a save go on only if the document is the file it was opened from with form fields filled in, and nothing
    /// else: the rule for a file that permits filling in and was opened without its owner password (NUXPDF-142).
    /// <para>It is decided by what would be written, not by what was called. The file is read a second time from the
    /// same bytes, the calls in <see cref="_filled"/> are repeated on that second document, and it is taken through
    /// every save this document went through, at the same times. Then both are written, not encrypted and without the
    /// file identifier, to a hash for each object. Where every hash is the same, this document is what the file gives
    /// with those calls alone. A change made in any other way, through a public dictionary as much as through a
    /// method, makes them differ, and so does a way of setting a field that somebody forgot to note.</para>
    /// <para>From the second save of a document on, the second document is kept for the next save (NUXPDF-151), which
    /// then repeats on it only what was noted since. That is the same document as a new reading taken through the whole list would be, because the kept one
    /// went through the same steps in the same order, and from the same bytes: the bytes are hashed at every save,
    /// and when they are not what the kept document was read from, it is dropped and the file is read anew, as it is
    /// after a save that failed while the second document was worked on. So a save decides what it decided when
    /// every save began with a new reading, and takes the time of one save, however many came before it.</para>
    /// <para>Called when the document is ready to be written, before anything is.</para>
    /// </summary>
    /// <exception cref="PdfPasswordException">Something else was changed; or the file was repaired when it was read, is signed or certified, or marks a field that was set as read-only.</exception>
    private void RequireOnlyFilled()
    {
        // A save that was refused or that failed counts: whoever saves again uses the document for more than one save.
        bool again = ++_savesCompared > 1;
        var mine = AsWritten();
        // Every object has been read now, so every repair is known. A repair leaves something out or reads it by a
        // guess: the copy would differ from the file by more than values, and a file damaged on purpose would be a way
        // to a changed copy under the protection of its publisher.
        if (_log.FirstRepair is { } repair)
            throw PdfSecurity.NotOnlyFilled(PdfSecurity.Repaired(repair));

        (List<byte[]> Hashes, List<PdfObject> Objects, PdfOutput Output)? written = null;
        // The bytes are the caller's where the document was opened from an array, and are read as they are now: the
        // second reading of an earlier save stands for them only while they are the bytes it was read from. No code of
        // the caller runs from here to the end of this method, so they are these bytes for all of it. A first save
        // keeps nothing, and so has nothing to hash for.
        byte[]? bytes = again ? _file!.HashOfTheBytes() : null;
        // Taken out while it is worked on: it comes back when it has been through every entry, and not otherwise.
        var kept = _secondReading;
        _secondReading = null;
        if (KeepsNoSecondReading || kept is { } earlier && !earlier.Bytes.AsSpan().SequenceEqual(bytes)) kept = null;
        PdfDocument? twin = kept?.Twin;
        // What stands in the way before anything is compared, as a sentence goes on after "It was not saved, because ".
        string? found = null;
        if (kept is null)
        {
            SecondReadings++;
            try { twin = new PdfDocument(_file!.Again()); }
            // The password opened the file once, and does not fit it now: it is another file. That is said below.
            catch (PdfPasswordException) { }
            // They may be the bytes of a file that is protected in another way, or not at all.
            if (twin?._file!.Decryptor is not { } lockNow || lockNow.Identity != _file!.Decryptor!.Identity)
                throw PdfSecurity.NotOnlyFilled("the bytes the document was opened from were changed since, and are no longer the same protected file");
        }

        try
        {
            // Asked of the file as it was opened. The kept one was asked then, and no call that is repeated signs.
            if (kept is null && twin!.SignedBy() is { } signature)
                found = $"the file is {signature}, and a copy with other values would no longer be what was signed";
            for (int at = kept?.Through ?? 0; found is null && at < _filled!.Count; at++)
            {
                var (entry, call, savedAt) = _filled[at];
                int left = _filled.Count - 1 - at;
                if (call is null)
                {
                    twin!._savingAt = savedAt;
                    twin._changedAsOpened = entry != 0;
                    twin.MakeReadyToWrite()();
                    // Writing changes the document as well: it sets /Length in the dictionary of every stream. So an
                    // earlier save is written here too, as this document was; the save that is going on is the last
                    // entry, and is written below.
                    if (left > 0) twin.AsWritten();
                    continue;
                }
                var field = twin!.OwnForm?.EntryAt(entry) ?? throw new InvalidOperationException("The file as it was opened has no such field.");
                // A viewer does not let a person change such a field, and the file permits what a person may do. The
                // call sets every entry of the name, so none of them may be read-only.
                if (field.AnyEntryIsReadOnly)
                {
                    found = $"the field '{PdfForm.Cut(field.Name)}' was set, and the file marks it as read-only (/Ff)";
                    break;
                }
                call(field);
            }
            if (found is null) written = twin!.AsWritten();
        }
        // A call that succeeded on this document and is refused on the file as it was opened: SetValue, SetChecked or
        // the line above throws one of these for a field that is not there, is of another kind or has no such option
        // in every place, so the document was not as the file had it when the field was set. They read no data of the file. Any other
        // exception goes on as it is, and the document is not saved either.
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException or PdfNotSupportedException)
        {
            throw PdfSecurity.NotOnlyFilled($"setting its fields again on the file as it was opened failed, so something else was changed before a field was set: {e.Message}", e);
        }
        if (found is not null) throw PdfSecurity.NotOnlyFilled(found);
        var theirs = written!.Value;
        // It has been through everything this document was to go through, whatever the comparison finds.
        if (bytes is not null) _secondReading = (twin!, _filled!.Count, bytes);

        int same = 0;
        while (same < mine.Hashes.Count && same < theirs.Hashes.Count && mine.Hashes[same].AsSpan().SequenceEqual(theirs.Hashes[same])) same++;
        if (same == mine.Hashes.Count && same == theirs.Hashes.Count) return;
        throw PdfSecurity.NotOnlyFilled("something other than the values of fields was changed. " + Difference(mine.Objects, mine.Output, theirs.Objects, theirs.Output, same));
    }

    /// <summary>
    /// The document as it is written without protection and without a file identifier: the hash of each object in
    /// the order of their numbers, then one of what follows them, the table and the trailer; and the objects.
    /// </summary>
    private (List<byte[]> Hashes, List<PdfObject> Objects, PdfOutput Output) AsWritten()
    {
        TrailerAsItIs.Remove("ID");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var hashes = new List<byte[]>();
        var objects = new List<PdfObject>();
        var output = new PdfOutput(new HashingStream(hash), _file);
        output.Wrote = value => { hashes.Add(hash.GetHashAndReset()); objects.Add(value); };
        // Each object by itself, so that the first one that differs can be named.
        output.WriteDocument(TrailerAsItIs, compress: false);
        hashes.Add(hash.GetHashAndReset());
        return (hashes, objects, output);
    }

    /// <summary>
    /// How the file is signed, or null: a signature field that has a signature, on a page or in the form, or a
    /// certification (/Perms /DocMDP). Usage rights (/Perms /UR3) are not looked at: every save takes them out of
    /// any document, this one and the second reading alike (RemoveUsageRights).
    /// </summary>
    private string? SignedBy()
    {
        if (CatalogAsItIs.GetDict("Perms") is { } rights && rights.Get("DocMDP") is not (null or PdfNull)) return "certified (/Perms /DocMDP)";
        static bool Signed(PdfDictionary? field)
        {
            bool signature = false, value = false;
            for (int level = 0; field is not null && level < 32; level++, field = field.GetDict("Parent"))
            {
                signature |= field.GetName("FT") == "Sig";
                value |= field.Get("V") is PdfDictionary;
            }
            return signature && value;
        }
        var fields = OwnForm?.Entries.Select(entry => entry.Dict) ?? [];
        CountAnnotations();
        var widgets = _pages.SelectMany(page => page.Dict.GetArray("Annots")?.Items ?? []).Select(item => item.Resolve() as PdfDictionary);
        return fields.Concat(widgets).Any(Signed) ? "signed (a signature field has a signature)" : null;
    }

    /// <summary>What the first object that differs is, and which of its entries differ, as far as that can be told.</summary>
    private string Difference(List<PdfObject> mine, PdfOutput written, List<PdfObject> theirs, PdfOutput writtenThere, int at)
    {
        if (at >= mine.Count)
            return at >= theirs.Count ? "The trailer of the document differs: an entry of it, or what it names as the catalog or as the document information."
                : "The document has fewer objects than the file with its fields set: something was taken out.";
        var changed = mine[at];
        var dict = changed as PdfDictionary ?? (changed as PdfStream)?.Dictionary;
        int page = _pages.FindIndex(one => ReferenceEquals(one.Dict, dict) || changed is PdfStream && (one.Dict.Get("Contents") is var content && ReferenceEquals(content, changed) || content is PdfArray parts && parts.Items.Exists(part => ReferenceEquals(part.Resolve(), changed))));
        string what = ReferenceEquals(dict, CatalogAsItIs) ? "the document catalog"
            : ReferenceEquals(dict, TrailerAsItIs.GetDict("Info")) ? "the document information"
            : page >= 0 ? PdfWarningLog.Say($"{(changed is PdfStream ? "the content of " : "")}page {page + 1}")
            : dict?.GetName("Type") == "Pages" ? "the list of the pages"
            : dict?.GetText("T") is { } name ? $"the form field or widget '{PdfForm.Cut(name)}'"
            : dict?.GetName("Subtype") is { } subtype && dict.ContainsKey("Rect") ? $"an annotation of the kind {PdfName.Token(subtype)}"
            : HoldsItself.Named(changed);
        string first = PdfWarningLog.Say($"The first difference is in {what} (object {at + 1} of the file that would be written)");
        if (at >= theirs.Count) return first + ", which the file with its fields set does not have.";
        var there = theirs[at] as PdfDictionary ?? (theirs[at] as PdfStream)?.Dictionary;
        if (dict is null || there is null) return first + ".";
        var differing = dict.Entries.Keys.Union(there.Entries.Keys).Where(key => key != "Length"
            && !(dict.Entries.GetValueOrDefault(key) is { } a ? there.Entries.GetValueOrDefault(key) is { } b && written.AsWritten(a).AsSpan().SequenceEqual(writtenThere.AsWritten(b)) : false)).ToList();
        return first + (differing.Count > 0 ? ": " + string.Join(", ", differing.Take(8).Select(PdfName.Token)) + (differing.Count > 8 ? " and more" : "") + (differing.Count == 1 ? " differs." : " differ.")
            : changed is PdfStream stream && theirs[at] is PdfStream other && !stream.RawData.Span.SequenceEqual(other.RawData.Span) ? ": its data differs."
            : !dict.Entries.Keys.SequenceEqual(there.Entries.Keys) ? ": the order of its entries differs."
            : ".");
    }
}

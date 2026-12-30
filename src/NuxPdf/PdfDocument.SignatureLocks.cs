using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// NUXPDF-254. What the signature fields lock (/Lock), kept right when fields come later: a lock names fields, and the names change when
/// pages are imported. A lock that left all signature fields of its document open leaves all of them open that the document has now.
/// </summary>
public sealed partial class PdfDocument
{
    /// <summary>Whether signature fields may have come with imported pages, whose locks still have the names of their own document.</summary>
    private bool _signatureFieldsCame;
    private bool _signatureFieldsPlaced;
    // The names of all signature fields, in the lock that those have in common which leave them open; null where none does.
    private PdfArray? _staysOpen;
    private PdfRef? _commonLock;
    // The locks that were written with new names for imported fields, each with the lock that came.
    private readonly Dictionary<PdfDictionary, PdfDictionary> _locksThatCame = new(ReferenceEqualityComparer.Instance);

    /// <summary>To be called before a signature field is placed: from here on it is told from those that the locks of the file knew.</summary>
    internal void BeforeSignatureField()
    {
        if (!_signatureFieldsPlaced) SettleLocks();
        _signatureFieldsPlaced = true;
    }

    /// <summary>To be called with the name of a signature field once it is in the form. Returns the lock for one that locks the form.</summary>
    internal PdfRef? AfterSignatureField(string name, bool locks)
    {
        if (locks && _staysOpen is null)
        {
            _ = CommonLock;
            NameOpenFields();
        }
        else _staysOpen?.Add(PdfString.FromText(name));
        return locks ? _commonLock : null;
    }

    /// <summary>Not "All", which would lock the empty signature fields too, and the next person could not sign.</summary>
    private PdfRef CommonLock
    {
        get
        {
            if (_commonLock is not null) return _commonLock;
            var locks = new PdfDictionary { ["Fields"] = _staysOpen ??= new PdfArray() };
            locks.Set("Type", "SigFieldLock");
            locks.Set("Action", "Exclude");
            return _commonLock = new PdfRef(locks);
        }
    }

    private void NameOpenFields()
    {
        if (_staysOpen is not { } open) return;
        open.Items.Clear();
        foreach (var one in OwnForm?.Fields ?? [])
            if (one.Type == PdfFieldType.Signature) open.Add(PdfString.FromText(one.Name));
    }

    /// <summary>Brings the locks up to date before the document is written or its pages are imported elsewhere. One that no signature field came to is left alone.</summary>
    private void SettleLocksIfNeeded()
    {
        if (_signatureFieldsCame || _signatureFieldsPlaced) SettleLocks();
    }

    /// <summary>
    /// A lock follows the signature fields when it leaves open every one that its document had, and nothing else. One that locks some of them, as somebody else
    /// may have wanted it, keeps doing so, with the names that imported fields have here. The lock of a field that is signed is never changed.
    /// </summary>
    private void SettleLocks()
    {
        var signatures = (OwnForm?.Fields ?? []).Where(field => field.Type == PdfFieldType.Signature).ToList();
        if (signatures.Exists(field => field.Dictionary.ContainsKey("Lock")))
        {
            var from = new Dictionary<PdfDictionary, Importer>(ReferenceEqualityComparer.Instance);
            if (_signatureFieldsCame) foreach (var importer in _importers.Values) importer.TellOfSignatureFields(from);
            var names = signatures.Select(field => field.Name).ToHashSet(StringComparer.Ordinal);
            var written = new Dictionary<(PdfDictionary, Importer?), PdfRef?>();
            foreach (var group in signatures.GroupBy(field => from.GetValueOrDefault(field.Dictionary)))
            {
                var ofThese = group.Select(field => field.Name).ToHashSet(StringComparer.Ordinal);
                foreach (var field in group)
                {
                    if (field.Dictionary.Get("V") is not (null or PdfNull) || field.Dictionary.GetDict("Lock") is not { } locks) continue;
                    if (locks.GetArray("Fields") is not { } fields || ReferenceEquals(fields, _staysOpen)) continue;
                    locks = _locksThatCame.GetValueOrDefault(locks, locks);
                    if (!written.TryGetValue((locks, group.Key), out var settled)) written[(locks, group.Key)] = settled = Settled(locks, group.Key, ofThese, names);
                    if (settled is not null) field.Dictionary["Lock"] = settled;
                }
            }
        }
        NameOpenFields();
    }

    /// <summary>The lock as it has to be here, or null where it is right as it is.</summary>
    private PdfRef? Settled(PdfDictionary locks, Importer? from, HashSet<string> ofThese, HashSet<string> signatures)
    {
        var had = (locks.GetArray("Fields")?.Items ?? []).Select(item => (item.Resolve() as PdfString)?.ToText()).OfType<string>().ToList();
        // A field that did not come along is not here, and another can have its name.
        var has = from is null ? had : had.Select(from.NameHere).OfType<string>().ToList();
        if (locks.GetName("Action") == "Exclude" && ofThese.IsSubsetOf(has) && has.TrueForAll(name => signatures.Contains(name) || OwnForm!.FindField(name) is null))
        {
            if (locks.Entries.All(entry => entry.Key is "Type" or "Action" or "Fields")) return CommonLock;
            _staysOpen ??= new PdfArray();
            return new PdfRef(With(_staysOpen));
        }
        if (has.SequenceEqual(had)) return null;
        var renamed = With(new PdfArray(has.Select(PdfString.FromText)));
        _locksThatCame[renamed] = locks;
        return new PdfRef(renamed);

        PdfDictionary With(PdfArray fields)
        {
            var copy = new PdfDictionary();
            foreach (var (key, value) in locks.Entries) copy[key] = value;
            copy["Fields"] = fields;
            return copy;
        }
    }

    private sealed partial class Importer
    {
        /// <summary>Takes note of a field of the source that may be a signature field. Nothing is resolved for it: a source in strict mode could refuse that.</summary>
        private void NoteSignature(PdfDictionary field)
        {
            if (field["FT"] is PdfName { Value: "Sig" } or PdfRef) _target._signatureFieldsCame = true;
        }

        /// <summary>Says which signature fields of the target this importer and those for later copies brought.</summary>
        public void TellOfSignatureFields(Dictionary<PdfDictionary, Importer> from)
        {
            foreach (var importer in _later.Prepend(this))
                foreach (var field in importer._known.Values)
                    if ((field.Group ?? field.Copy)?.Value is PdfDictionary copy && TypeOf(field) == "Sig") from[copy] = importer;
        }

        /// <summary>The name that a field of the source has in the target, or null for one that has not come.</summary>
        public string? NameHere(string name)
        {
            if (_names.TryGetValue(name, out var here)) return here;
            int dot = name.IndexOf('.');
            return dot > 0 && _names.TryGetValue(name[..dot], out here) ? here + name[dot..] : null;
        }
    }
}

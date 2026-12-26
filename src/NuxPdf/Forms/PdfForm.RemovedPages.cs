using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfForm
{
    // As deep as a save goes into the tree of the fields (see RemovedPages).
    private const int MostLevels = 100;

    // What went with removed pages: annotations, and the fields that were nowhere else.
    private readonly HashSet<PdfDictionary> _went = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfDictionary> _pagesGone = new(ReferenceEqualityComparer.Instance);
    // How many removed pages the fields were held against.
    private int _followed;

    /// <summary>Whether a field, or a place of one, went with a page that was removed. Asked after <see cref="Follow"/>.</summary>
    internal bool Went(PdfDictionary what) => _went.Contains(what);

    /// <summary>
    /// Whether the document no longer has a field that this form had. After an import the form is read anew, and a program can hold a
    /// field of the one from before, which is set as before while the document has it.
    /// </summary>
    internal bool Lost(PdfDictionary field)
    {
        var now = _doc.FormAsRead;
        return now != this && (now ?? _doc.Form)?.Has(field) != true;
    }

    private bool Has(PdfDictionary field)
    {
        Follow();
        _dictionaries ??= new(_entries.Select(entry => entry.Dictionary), ReferenceEqualityComparer.Instance);
        return _dictionaries.Contains(field) && !Went(field);
    }

    private HashSet<PdfDictionary>? _dictionaries;

    /// <summary>
    /// Takes the fields out of <see cref="Fields"/> that were only on pages removed since this was last asked. A save takes
    /// the same ones out of the file (<see cref="RemovedPages"/>); nothing of the file is changed here. The save asks this
    /// first, because the lists of places are emptied then.
    /// </summary>
    internal void Follow()
    {
        var removed = _doc.PagesRemoved;
        if (_followed == removed.Count) return;
        _doc.CountAnnotations();
        // The catalog and the pages that are left never go, whatever a damaged file names them as.
        var stay = new HashSet<PdfDictionary>(_doc.Pages.Select(page => page.Dictionary), ReferenceEqualityComparer.Instance) { _doc.CatalogAsItIs };
        // What only the pages removed since then list. Nothing is kept of it before all of it was read.
        var gone = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        for (int i = _followed; i < removed.Count; i++)
            if (!stay.Contains(removed[i]))
                foreach (var annotation in Listed(removed[i]))
                    if (!stay.Contains(annotation) && (annotation.GetName("Subtype") == "Widget" || annotation.GetName("Type") is null or "Annot")) gone.Add(annotation);
        if (gone.Count > 0) foreach (var page in stay) foreach (var annotation in Listed(page)) gone.Remove(annotation);
        _went.UnionWith(gone);
        foreach (var page in removed) if (!stay.Contains(page)) _pagesGone.Add(page);

        var met = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var lists = new Dictionary<PdfArray, bool>(ReferenceEqualityComparer.Instance);
        var whole = new Stack<PdfDictionary>();
        HashSet<PdfDictionary>? shown = null;
        if (_acro.GetArray("Fields") is { } roots) AllGo(roots, 0);
        // What is part of a field that goes itself goes with it, wherever it is shown, unless it is in another list too.
        while (whole.TryPop(out var next))
            foreach (var item in next.GetArray("Kids")?.Items ?? [])
                if (item.Resolve() is PdfDictionary kid && met.Add(kid))
                {
                    _went.Add(kid);
                    whole.Push(kid);
                }
        if (!_doc.ValuesNotDrawn.None)
        {
            foreach (var what in _went) _doc.ValuesNotDrawn.Say(_doc.Log, what, null);
            AskNoLonger();
        }
        _followed = removed.Count;
        if (_fields.Exists(field => field.SomeWent)) ListAnew();

        static IEnumerable<PdfDictionary> Listed(PdfDictionary page) => (page.GetArray("Annots")?.Items ?? []).Select(item => item.Resolve()).OfType<PdfDictionary>();
        // Every field of a list is looked at, also after one that stays.
        bool AllGo(PdfArray list, int depth)
        {
            if (lists.TryGetValue(list, out bool known)) return known;
            lists[list] = false;
            int left = 0;
            foreach (var item in list.Items) if (item.Resolve() is not PdfDictionary field || !Goes(field, depth)) left++;
            // One that was empty as it came says nothing of a removed page.
            return lists[list] = left == 0 && list.Count > 0;
        }
        bool Goes(PdfDictionary field, int depth)
        {
            bool itself = _went.Contains(field);
            if (!met.Add(field)) return itself;
            // A place that no page lists is on the page it names.
            itself = itself || field.Get("P") is PdfDictionary page && _pagesGone.Contains(page)
                && !(shown ??= new(stay.SelectMany(Listed), ReferenceEqualityComparer.Instance)).Contains(field);
            if (!itself && (depth >= MostLevels || field.GetArray("Kids") is not { } kids || !AllGo(kids, depth + 1))) return false;
            _went.Add(field);
            if (itself) whole.Push(field);
            return true;
        }
    }

    /// <summary>
    /// Makes the list of the fields anew, without the entries that went. A program may hold a list it was given, or go
    /// through it, so that one stays as it is. Of several entries of one name, the first that is left stands for the field now, in
    /// the same <see cref="PdfFormField"/>.
    /// </summary>
    private void ListAnew()
    {
        var fields = new List<PdfFormField>(_fields.Count);
        foreach (var field in _fields)
        {
            var before = field.Dictionary;
            bool stays = field.LeaveOutWhatWent(_entries);
            if (stays) fields.Add(field);
            if (stays && field.Dictionary == before) continue;
            foreach (var warnings in new[] { _doc.CutValues, _doc.ValuesNotAllowed })
            {
                string? said = warnings.Of(before);
                warnings.Say(_doc.Log, before, null);
                if (stays) warnings.Say(_doc.Log, field.Dictionary, said);
            }
        }
        // In the order of the file, as they are after it was saved and opened again.
        fields.Sort((a, b) => a.Place.CompareTo(b.Place));
        _fields = fields;
        _fieldsShown = fields.AsReadOnly();
        _named.Clear();
        foreach (var entry in _entries) if (!Went(entry.Dictionary)) _named.TryAdd(entry.Name, entry);
    }
}

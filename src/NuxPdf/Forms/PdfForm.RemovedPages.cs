using NuxPdf.Objects;

namespace NuxPdf;

internal sealed partial class FormAsRead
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
        return now != this && (now ?? _doc.OwnForm)?.Has(field) != true;
    }

    private bool Has(PdfDictionary field)
    {
        Follow();
        _dictionaries ??= new(_entries.Select(entry => entry.Dict), ReferenceEqualityComparer.Instance);
        return _dictionaries.Contains(field) && !Went(field);
    }

    private HashSet<PdfDictionary>? _dictionaries;

    /// <summary>
    /// Takes the fields out of <see cref="Fields"/> that were only on pages removed since this was last asked. A save takes
    /// the same ones out of the file (<see cref="RemovedPages"/>); nothing of the file is changed here. The save asks this
    /// first, because the lists of places are emptied then.
    /// </summary>
    /// <remarks>
    /// Going through all pages and fields for each removed page would make a loop that removes pages the square of the
    /// document. So the second time what was met is kept (<see cref="Places"/>), and from then on only the fields of the
    /// removed page are looked at, until something else changes the fields or may have.
    /// </remarks>
    internal void Follow()
    {
        var removed = _doc.PagesRemoved;
        if (_followed == removed.Count) return;
        if (_places is { } places && places.At == _doc.FieldTreeChanges && !_doc.HandedOut)
        {
            var went = new List<PdfDictionary>();
            for (; _followed < removed.Count; _followed++) places.Remove(removed[_followed], _went, _pagesGone, went);
            _doc.FieldsLookedAt += went.Count;
            LeaveOut(went, places);
            return;
        }
        _places = null;
        // Without it nobody knows which fields share a name.
        _namesOld |= _unsure.Count > 0;
        WalkAll(removed);
        if (_doc.HandedOut) return;
        if (_walkedAt == _doc.FieldTreeChanges) _places = Places.Of(this);
        _walkedAt = _doc.FieldTreeChanges;
    }

    // What the way from a removed page to its fields is kept in, and when all was gone through last.
    private Places? _places;
    private int _walkedAt = -1;

    /// <summary>Goes through every page and the whole tree of the fields, as a save does.</summary>
    private void WalkAll(IReadOnlyList<PdfDictionary> removed)
    {
        _doc.CountAnnotations();
        _doc.FieldsLookedAt += _entries.Count;
        // The catalog and the pages that are left never go, whatever a damaged file names them as.
        var stay = new HashSet<PdfDictionary>(_doc.Pages.Select(page => page.Dict), ReferenceEqualityComparer.Instance) { _doc.CatalogAsItIs };
        // What only the pages removed since then list. Nothing is kept of it before all of it was read.
        var gone = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        for (int i = _followed; i < removed.Count; i++)
            if (!stay.Contains(removed[i]))
                foreach (var annotation in Listed(removed[i]))
                    if (!stay.Contains(annotation) && GoesWithItsPage(annotation)) gone.Add(annotation);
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

    private static IEnumerable<PdfDictionary> Listed(PdfDictionary page) => (page.GetArray("Annots")?.Items ?? []).Select(item => item.Resolve()).OfType<PdfDictionary>();

    private static bool GoesWithItsPage(PdfDictionary annotation) => annotation.GetName("Subtype") == "Widget" || annotation.GetName("Type") is null or "Annot";

    /// <summary>
    /// Leaves the entries that went out of every field, and has the list of the fields made anew. Of several entries of one
    /// name, the first that is left stands for the field now, in the same <see cref="PdfFormField"/>.
    /// </summary>
    private void ListAnew()
    {
        foreach (var field in _fields) LeaveOut(field, all: true);
        _listOld = _namesOld = true;
    }

    /// <summary>The same for what went with the last pages alone.</summary>
    private void LeaveOut(List<PdfDictionary> went, Places places)
    {
        if (!_doc.ValuesNotDrawn.None)
        {
            foreach (var what in went) _doc.ValuesNotDrawn.Say(_doc.Log, what, null);
            AskNoLonger();
        }
        var fields = new HashSet<PdfFormField>();
        foreach (var what in went) if (places.FieldOf.TryGetValue(what, out var field)) fields.Add(field);
        if (fields.Count == 0) return;
        // In the order of the file, in which their warnings are put anew.
        foreach (var field in fields.OrderBy(field => field.Place).ToList())
        {
            LeaveOut(field, all: false);
            if (places.OfOneName.ContainsKey(field.Name)) _unsure.Add(field.Name);
            else if (Went(field.Dict)) _named.Remove(field.Name);
        }
        _listOld = true;
    }

    private void LeaveOut(PdfFormField field, bool all)
    {
        var before = field.Dict;
        bool stays = field.LeaveOutWhatWent(_entries, all);
        if (stays && field.Dict == before) return;
        foreach (var warnings in new[] { _doc.CutValues, _doc.ValuesNotAllowed, _doc.MayShowEmpty })
        {
            string? said = warnings.Of(before);
            warnings.Say(_doc.Log, before, null);
            if (stays) warnings.Say(_doc.Log, field.Dict, said);
        }
    }

    // Whether fields went since the list and the names were made. The list is made anew when somebody asks for it: a program
    // that only goes on with a field it holds, or asks for one by its name, does not pay for it after each page.
    private bool _listOld, _namesOld;
    // The names of which a field went and another field may be left.
    private readonly HashSet<string> _unsure = new(StringComparer.Ordinal);

    /// <summary>
    /// Makes the list of the fields anew, without those that went. A program may hold a list it was given, or go through it,
    /// so that one stays as it is.
    /// </summary>
    private void FreshList()
    {
        Follow();
        if (!_listOld) return;
        _listOld = false;
        // In the order of the file, as they are after it was saved and opened again.
        var fields = _fields.FindAll(field => !Went(field.Dict));
        fields.Sort((a, b) => a.Place.CompareTo(b.Place));
        _fields = fields;
        _fieldsShown = fields.AsReadOnly();
    }

    /// <summary>Has the names lead to the first field left of each: all of them, or only the one that is asked for.</summary>
    private void FreshNames(string? asked = null)
    {
        Follow();
        if (_namesOld)
        {
            _namesOld = false;
            _doc.FieldsLookedAt += _entries.Count;
            _unsure.Clear();
            _named.Clear();
            foreach (var entry in _entries) if (!Went(entry.Dict)) _named.TryAdd(entry.Name, entry);
        }
        else if (asked is not null && _unsure.Remove(asked))
        {
            var left = _places!.OfOneName[asked];
            left.RemoveAll(field => Went(field.Dict));
            if (left.MinBy(field => field.Place) is { } first) _named[asked] = first; else _named.Remove(asked);
        }
    }

    /// <summary>
    /// The way from a page to the fields that go with it, for a form in which every field is in one list and every page is there
    /// once. It is right as long as nothing but <see cref="PdfDocument.RemovePage"/> changes the pages and the fields.
    /// </summary>
    private sealed class Places
    {
        /// <summary>What <see cref="PdfDocument.FieldTreeChanges"/> was when this was read.</summary>
        public int At { get; private init; }
        /// <summary>The field that each entry of the file belongs to.</summary>
        public readonly Dictionary<PdfDictionary, PdfFormField> FieldOf = new(ReferenceEqualityComparer.Instance);
        /// <summary>The fields of each name that several have, as fields of different types do.</summary>
        public readonly Dictionary<string, List<PdfFormField>> OfOneName = new(StringComparer.Ordinal);

        // For each annotation how many of the pages that are left list it, and for each field or place the one above it,
        // or null at the top, and how many of its own list are left.
        private readonly Dictionary<PdfDictionary, int> _pages = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<PdfDictionary, PdfDictionary?> _above = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<PdfDictionary, int> _left = new(ReferenceEqualityComparer.Instance);
        // The fields and places that name a page as theirs, which counts when no page lists them.
        private readonly Dictionary<PdfDictionary, List<PdfDictionary>> _naming = new(ReferenceEqualityComparer.Instance);

        /// <summary>Reads it from a form that was just gone through whole, or gives null for one that is not as it has to be.</summary>
        public static Places? Of(FormAsRead form)
        {
            form.FreshList();
            form.FreshNames();
            var doc = form._doc;
            var places = new Places { At = doc.FieldTreeChanges };
            var pages = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
            foreach (var page in doc.Pages)
            {
                if (!pages.Add(page.Dict)) return null;
                foreach (var annotation in Listed(page.Dict).Distinct<PdfDictionary>(ReferenceEqualityComparer.Instance))
                    if (doc.IsOrWasPage(annotation) || annotation == doc.CatalogAsItIs) return null;
                    else places._pages[annotation] = places._pages.GetValueOrDefault(annotation) + 1;
            }
            foreach (var page in doc.PagesRemoved) if (pages.Contains(page)) return null;
            var todo = new Stack<(PdfArray List, PdfDictionary? Of, int Depth)>();
            if (form._acro.GetArray("Fields") is { } roots) todo.Push((roots, null, 0));
            while (todo.TryPop(out var next))
            {
                if (next.Depth >= MostLevels) return null;
                int left = 0;
                foreach (var item in next.List.Items)
                {
                    if (item.Resolve() is not PdfDictionary field) { left++; continue; }
                    // One that is in two lists, or in a list that two fields share, ends it here.
                    if (!places._above.TryAdd(field, next.Of) || doc.IsOrWasPage(field) || field == doc.CatalogAsItIs) return null;
                    if (!form.Went(field)) left++;
                    if (field.Get("P") is PdfDictionary page)
                    {
                        if (!places._naming.TryGetValue(page, out var naming)) places._naming[page] = naming = new();
                        naming.Add(field);
                    }
                    if (field.GetArray("Kids") is { } kids) todo.Push((kids, field, next.Depth + 1));
                }
                if (next.Of is not null) places._left[next.Of] = left;
            }
            foreach (var field in form._fields)
            {
                foreach (var entry in field.Entries()) places.FieldOf[entry.Dict] = field;
                var first = form._named[field.Name];
                if (first == field) continue;
                if (!places.OfOneName.TryGetValue(field.Name, out var all)) places.OfOneName[field.Name] = all = [first];
                all.Add(field);
            }
            return places;
        }

        /// <summary>Adds what goes with a page to all that went, and to the list of what went now.</summary>
        public void Remove(PdfDictionary page, HashSet<PdfDictionary> gone, HashSet<PdfDictionary> pagesGone, List<PdfDictionary> now)
        {
            pagesGone.Add(page);
            var unlisted = new List<PdfDictionary>();
            foreach (var annotation in Listed(page).Distinct<PdfDictionary>(ReferenceEqualityComparer.Instance))
            {
                // One that is not known is a link that was made since, on this page alone.
                if ((_pages[annotation] = _pages.GetValueOrDefault(annotation, 1) - 1) > 0) continue;
                if (GoesWithItsPage(annotation)) Go(annotation); else unlisted.Add(annotation);
            }
            if (_naming.TryGetValue(page, out var naming)) unlisted.AddRange(naming);
            // What no page lists is on the page it names.
            foreach (var one in unlisted)
                if (_above.ContainsKey(one) && _pages.GetValueOrDefault(one) == 0 && one.Get("P") is PdfDictionary its && pagesGone.Contains(its)) Go(one);

            // What goes itself takes all beneath it along, and what is above it once nothing else is left there.
            void Go(PdfDictionary one)
            {
                if (!gone.Add(one)) return;
                now.Add(one);
                if (!_above.TryGetValue(one, out var above)) return;
                var beneath = new Stack<PdfDictionary>([one]);
                while (beneath.TryPop(out var next))
                    foreach (var item in next.GetArray("Kids")?.Items ?? [])
                        if (item.Resolve() is PdfDictionary kid)
                        {
                            if (gone.Add(kid)) now.Add(kid);
                            beneath.Push(kid);
                        }
                for (; above is not null && --_left[above] == 0 && gone.Add(above); above = _above[above]) now.Add(above);
            }
        }
    }
}

using System.Collections.Frozen;
using System.Text;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>What a tag holds once the content of pages that are no longer in the document is set aside.</summary>
internal enum Holds
{
    /// <summary>Content on a page of the document, in it or beneath it.</summary>
    Something,
    /// <summary>It never held content, like the tag of an empty table cell. It stays if the tag it is in stays.</summary>
    Nothing,
    /// <summary>All it held was on pages that are no longer in the document. It goes, with the text it holds.</summary>
    OnlyRemoved,
}

/// <summary>Takes what belongs to removed pages out of a document before it is saved.</summary>
/// <remarks>
/// <para>Taking a page out of the page list does not take it out of the file: the writer saves every object that
/// something still refers to. A link on another page, a bookmark, a named destination, the action that runs when
/// the file is opened, a form field or a tag can each keep the page, with its content, in the saved file. People
/// remove pages to withhold them.</para>
/// <para>Each of those is cut in the way that suits it. A link or a bookmark to a removed page goes, and the
/// bookmarks beneath it that lead to pages that stay move up into its place. A bookmark of a removed page goes
/// with its title also where no list of bookmarks holds it, when it can be nothing but a bookmark: what could
/// be content is never cut for looking like one. A form field goes when every one of
/// its widgets was on removed pages, and a tag goes when everything it tagged was there.
/// Then the whole document is walked once, and a reference to a removed page that is still found, in a structure
/// this code does not know, is cut as well, as is one to what a field that went had in an object of its own. The guarantee rests on that last walk.</para>
/// <para>It runs only when a page has been removed, because it reads every object of the document. It runs on
/// every save after that, and has to leave a document it has already been through as it is.</para>
/// <para>It also takes out what a tagged file says of comments that were removed (<see cref="PdfComment.Remove"/>).</para>
/// </remarks>
internal sealed class RemovedPages
{
    // Field trees, name trees and tag trees of real files are a few levels deep. Beyond this depth a
    // tree is left as it is, and the last walk, which does not recurse, still cuts the references in it. So a
    // removed page is not saved however deep a tree is. What is not done beyond this depth is the tidying: a
    // name deeper in a name tree is not remembered, and a link that gives that name stays, leading nowhere.
    private const int MaxDepth = 100;

    private readonly PdfDocument _doc;
    private readonly IReadOnlyCollection<PdfDictionary> _removed;
    // Removed pages, their annotations, and whatever is cut because all of it belonged to them.
    private readonly HashSet<PdfObject> _gone = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfObject> _liveAnnotations = new(ReferenceEqualityComparer.Instance);
    // What the saved file cannot do without: the document catalog and the pages that stay. A damaged or hostile
    // file can name them where an annotation, a tag, a bookmark or a form field should stand, and so make them
    // look like something that goes with a removed page. They are never cut, whatever names them.
    private readonly HashSet<PdfObject> _stays = new(ReferenceEqualityComparer.Instance);
    // The fields, tags and tree nodes that have been looked at. A damaged or hostile file can make one
    // of them its own descendant, or give it two parents. Each is looked at once, and left alone after that.
    private readonly HashSet<PdfObject> _visited = new(ReferenceEqualityComparer.Instance);
    // What was found in each tag that was gone through, and in each list of what is beneath tags: that is another thing for
    // a tag of a removed page than for one of a page that stays. Tags can share a list, and then share what is made of it.
    private readonly Dictionary<PdfDictionary, Holds> _holds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfArray, KidList> _kidLists = new(ReferenceEqualityComparer.Instance);
    // The tags that went, but not yet those beneath them.
    private readonly List<PdfDictionary> _tagsWent = new();
    // What was left of the kids of fields: the places in the list as it was. Fields can share the list, and that of the values beside it.
    private readonly Dictionary<PdfArray, (int Count, List<int>? Stay)> _fieldKids = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(PdfArray Options, PdfArray Kids), PdfRef> _optionsLeft = new();
    // The numbers under which the tag tree looks up the removed pages and annotations.
    private readonly HashSet<int> _goneKeys = new(ByNumber.Instance);
    // The names of the destinations that were on removed pages. A file keeps destinations by name in two places,
    // one keyed by names and one by strings, and a link or bookmark can give its destination as either.
    private readonly HashSet<string> _goneNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _goneStrings = new(StringComparer.Ordinal);
    // What the fields that went had in objects of their own.
    private readonly FieldValues _held = new();
    private HashSet<PdfObject>? _needed;
    // Each kind of resources (UsedResources.Kinds) that removed pages have, and whether it is more than fonts. Pages can
    // share it, or the list of resources that it is in.
    private readonly Dictionary<PdfObject, bool> _kinds = new(ReferenceEqualityComparer.Instance);
    // What removed pages showed and nothing that stays shows, as far as lists that stay name it, and the kinds of those lists
    // that name it: a page can have a list of its own that names what all pages show (NUXPDF-174).
    private readonly HashSet<PdfObject> _shownByRemoved = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfObject> _own = new(ReferenceEqualityComparer.Instance);
    // The parts of a print job that stay, when a page may have been removed from one.
    private HashSet<PdfObject>? _parts;
    // What a page names as its part: of these, what does not stay goes, whatever it says that it is. Those in the tree were cut there.
    private readonly HashSet<PdfObject> _partsOfPages = new(ReferenceEqualityComparer.Instance);
    // Whether a field of the form went with the pages.
    private bool _fieldWent;

    /// <param name="doc">The document.</param>
    /// <param name="removed">The pages.</param>
    /// <param name="comments">Comments that were taken off pages that stay: their tags hold their words too.</param>
    public static void Drop(PdfDocument doc, IReadOnlyCollection<PdfDictionary> removed, IReadOnlyCollection<PdfDictionary> comments)
    {
        if (removed.Count > 0 || comments.Count > 0) new RemovedPages(doc, removed, comments).Run();
    }

    private RemovedPages(PdfDocument doc, IReadOnlyCollection<PdfDictionary> removed, IReadOnlyCollection<PdfDictionary> comments)
    {
        _doc = doc;
        _removed = removed;
        _stays.Add(doc.Catalog);
        foreach (var page in doc.Pages)
        {
            _stays.Add(page.Dictionary);
            if (page.Dictionary.GetArray("Annots") is { } annots)
                foreach (var item in annots.Items) _liveAnnotations.Add(item.Resolve());
        }
        foreach (var comment in comments) Gone(comment, "StructParent");
        foreach (var page in removed)
        {
            // A file can list one page object twice. Removing one of the two leaves the page in the document.
            if (_stays.Contains(page)) continue;
            Gone(page, "StructParents");
            if (page.GetDict("Resources") is { } list)
                foreach (string kind in UsedResources.Kinds) if (list.GetDict(kind) is { Entries.Count: > 0 } names) _kinds[names] = kind != "Font" || _kinds.GetValueOrDefault(names);
            // The annotations of a removed page are read here, perhaps for the first time. Damage in them does
            // not stop the save: the reader gives null for an object it cannot read, and says so in the
            // warnings of the document. Nothing is caught here. For a file that was opened strict the reader
            // throws PdfFormatException, and that is meant to reach the caller.
            if (page.GetArray("Annots") is not { } annots) continue;
            foreach (var item in annots.Items)
                if (item.Resolve() is PdfDictionary annotation && !_liveAnnotations.Contains(annotation) && CanBeAnAnnotation(annotation)) Gone(annotation, "StructParent");
        }
    }

    /// <summary>
    /// What a damaged or hostile file lists among the annotations of a page need not be an annotation: it can be
    /// a font, a bookmark or anything else in the file. Only what can be an annotation goes with the page: a
    /// dictionary that does not say it is something else, or that is the place of a field, whatever type it gives. What says nothing of itself,
    /// as the root of the tags may, is looked for among what the document needs.
    /// </summary>
    private bool CanBeAnAnnotation(PdfDictionary listed) => listed.GetName("Subtype") == "Widget"
        || (listed.GetName("Type") is null or "Annot" && (listed.ContainsKey("Subtype") || NeededObjects.IsAField(listed) || !(_needed ??= NeededObjects.Of(_doc)).Contains(listed)));

    // The tag tree finds a page's tags, and an annotation's tag, through a number the page or annotation holds.
    private void Gone(PdfDictionary what, string parentTreeKey)
    {
        if (!Cut(what)) return;
        if (what.Get(parentTreeKey) is PdfNumber key) _goneKeys.Add(key.AsInt);
    }

    /// <summary>Marks an object as gone with the removed pages, unless the file cannot do without it. False when it was gone already, or stays.</summary>
    private bool Cut(PdfObject what) => !_stays.Contains(what) && _gone.Add(what);

    // Only what is known to have gone counts. A page object that is in no page list is not cut for that alone:
    // a file may keep such pages on purpose, as templates.
    private bool IsGone(PdfObject? reference) => reference is not (null or PdfRef { IsFontNotMadeYet: true }) && _gone.Contains(reference.Resolve());

    private static string Key(PdfString text) => Encoding.Latin1.GetString(text.Bytes);

    /// <summary>
    /// Whether a destination, or an action that goes to one, leads to a removed page. A destination is an array
    /// that starts with its page, or the name of one that the document keeps by name. A dictionary holds either
    /// under D: that is the form a "go to" action takes, and a form a named destination may take.
    /// </summary>
    private bool LeadsToGone(PdfObject? where)
    {
        var value = where?.Resolve();
        if (value is PdfDictionary holder)
        {
            // S says what kind of action it is. One that goes to another file names a place in that file.
            if (holder.GetName("S") is { } kind && kind != "GoTo") return false;
            value = holder.Get("D");
        }
        return value switch
        {
            PdfArray { Count: > 0 } destination => IsGone(destination.Items[0]),
            PdfName name => _goneNames.Contains(name.Value),
            PdfString text => _goneStrings.Contains(Key(text)),
            _ => false,
        };
    }

    private void Run()
    {
        var catalog = _doc.Catalog;

        // Named destinations come first. A link or a bookmark may give its destination by name, so which names
        // led to removed pages has to be known before links and bookmarks are looked at.
        if (catalog.GetDict("Dests") is { } named)
        {
            foreach (string name in named.Entries.Keys.ToList())
            {
                if (!LeadsToGone(named.Entries[name])) continue;
                named.Remove(name);
                _goneNames.Add(name);
            }
        }
        if (catalog.GetDict("Names") is { } names && names.GetDict("Dests") is { } tree)
        {
            bool OnRemovedPage(PdfObject key, PdfObject value)
            {
                if (!LeadsToGone(value)) return false;
                if (key.Resolve() is PdfString text) _goneStrings.Add(Key(text));
                return true;
            }
            if (PruneTree(tree, "Names", OnRemovedPage, _visited) is { Empty: true, Changed: true }) names.Remove("Dests");
        }

        RemoveParts();   // before the links, which can lead to one
        RemoveLinks();

        // The bookmarks are pruned where they are kept, and written as every save writes them. A bookmark of a
        // removed page that is in no list of bookmarks is looked for where nothing but a bookmark can be.
        _doc.Outline.Prune(LeadsToGone, item => Cut(item), OutsideTheLists);

        if (LeadsToGone(catalog["OpenAction"])) catalog.Remove("OpenAction");

        if (catalog.GetDict("AcroForm") is { } form)
        {
            bool onlyXfa = FormAsRead.OnlyXfa(_doc, form);
            // An XFA form can only show what the file had when it was opened: not a page that was added or imported and removed again.
            if (onlyXfa && _doc.RemovedAPageOfTheFile) _doc.Log.Note(PdfWarningKind.XfaFormNotRead, FormAsRead.XfaMayKeepRemoved);
            if (form.GetArray("Fields") is { Count: > 0 } fields)
            {
                PruneFields(fields, 0);
                if (_fieldWent) FormAsRead.XfaIsBehind(_doc, form, fields.Count == 0 ? null : FormAsRead.XfaKeepsRemoved);
                // A form without fields is no form, as after flattening.
                if (fields.Count == 0 && !onlyXfa) _doc.RemoveForm();
            }
            // After the fields, which is when it is known which of them went.
            if (form.GetArray("CO") is { } calculationOrder) calculationOrder.Items.RemoveAll(IsGone);
        }

        if (catalog.GetDict("StructTreeRoot") is { } structure)
        {
            var kids = structure["K"]?.Resolve();
            if (kids is PdfArray several)
            {
                // A tag can have this very list, so it is not changed while it is gone through.
                var those = several.Items.ToList();
                if (those.RemoveAll(kid => kid.Resolve() is PdfDictionary element && PruneElement(element, 0) == Holds.OnlyRemoved) > 0) Replace(several, those);
            }
            else if (kids is PdfDictionary only && PruneElement(only, 0) == Holds.OnlyRemoved) structure.Remove("K");
            TakeAlong(structure["K"]);
            if (structure.GetDict("ParentTree") is { } parents)
            {
                var keys = KeysOfWhatWent();
                PruneTree(parents, "Nums", (key, _) => key.Resolve() is PdfNumber number && keys.Contains(number.AsInt), _visited);
            }
            if (structure.GetDict("IDTree") is { } ids)
                PruneTree(ids, "Names", (_, value) => _gone.Contains(value.Resolve()), _visited);
        }

        if (_fieldWent) _held.Add(_doc.XfaTakenOut);
        var read = new UsedResources();
        FindWhatOnlyRemovedPagesShow(read);
        if (_kinds.Count > 0 || _own.Count > 0) TakeOutOfLists(read);
        CutWhatIsLeft();
        TellOfTheFormsList(read);
        RemoveLayers();
    }

    /// <summary>
    /// Pages can share a list of resources, and what a removed page showed is then still named by the list of the
    /// others. Whatever draws with such a list gets a new one, with what is used of it (<see cref="UsedResources"/>).
    /// The list there was stays as it is for the removed page, which can still be drawn on another
    /// (<see cref="PdfGraphics.DrawPage(PdfPage, double, double, double, double)"/>).
    /// </summary>
    /// <remarks>
    /// The document is walked as it will be saved: into a shared list only by the names that are used, because a form that
    /// only removed pages show can draw with that list itself. Those that share a list share the new one, so a later save finds
    /// nothing to do, unless nothing could be taken out. Nothing is changed before all of it was read, which a
    /// document opened in strict mode can refuse.
    /// </remarks>
    private void TakeOutOfLists(UsedResources read)
    {
        var drawWith = new Dictionary<PdfDictionary, (UsedResources.Users Users, List<PdfDictionary> Holders)>(ReferenceEqualityComparer.Instance);
        // What is used of each kind of resources, by everything that has it, or null for all of it.
        var used = new Dictionary<PdfDictionary, HashSet<string>?>(ReferenceEqualityComparer.Instance);
        var streamOf = new Dictionary<PdfDictionary, PdfStream>(ReferenceEqualityComparer.Instance);
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<PdfObject>();
        // How many names of each list were gone into.
        var taken = new Dictionary<PdfDictionary, int>(ReferenceEqualityComparer.Instance);
        // The lists of the pages, of all that they draw, and of what was met: see DrawingNames. All are known before a name is followed.
        var drawing = new DrawingNames();
        foreach (var page in _doc.Pages) drawing.AddPage(page.Dictionary);
        foreach (var page in _removed) drawing.AddPage(page);
        void Visit(PdfObject reference)
        {
            if (reference is PdfRef { IsFontNotMadeYet: true }) return;
            if (reference.Resolve() is var value && value is PdfDictionary or PdfArray or PdfStream && !_gone.Contains(value) && !_kinds.ContainsKey(value) && !_own.Contains(value) && seen.Add(value)) todo.Push(value);
        }

        Visit(_doc.Trailer);
        while (todo.TryPop(out var next))
        {
            if (next is PdfArray array) { foreach (var item in array.Items) Visit(item); continue; }
            if (next is PdfStream stream) { streamOf[stream.Dictionary] = stream; Visit(stream.Dictionary); continue; }
            var holder = (PdfDictionary)next;
            foreach (var value in holder.Entries.Values) Visit(value);
            var list = ListOf(holder);
            drawing.Add(list);
            if (list is null || !UsedResources.Kinds.Any(kind => list.GetDict(kind) is { } names && (_kinds.ContainsKey(names) || _own.Contains(names)))) continue;

            if (!drawWith.TryGetValue(list, out var group)) drawWith[list] = group = (read.Of(list), []);
            group.Holders.Add(holder);
            var users = group.Users;
            if (IsPage(holder)) users.Page(holder);
            else if (streamOf.TryGetValue(holder, out var drawn)) users.Holder(drawn);
            else if (holder.ContainsKey("CharProcs")) users.Holder(holder);
            // Nothing is drawn by a node above pages.
            else if (holder.GetName("Type") != "Pages") users.Doubt ??= "Something that NuxPdf does not know has the same list of resources as a page that was removed.";
            // What a form, a font or an appearance draws under a name that the list lacks can draw with the list.
            if (!IsPage(holder)) users.Doubt ??= users.FollowMissingNames(drawing);
            int from = taken.GetValueOrDefault(list);
            taken[list] = users.Names.Count;
            foreach (string kind in UsedResources.Kinds)
            {
                if (list.GetDict(kind) is not { } names || !(_kinds.ContainsKey(names) || _own.Contains(names))) continue;
                bool known = used.TryGetValue(names, out var those);
                // What a list of its own names that no removed page showed stays in it, used or not, and leads on.
                if (!known && _own.Contains(names))
                    foreach (var value in names.Entries.Values) if (!_shownByRemoved.Contains(value)) Visit(value);
                if (known && those is null) continue;
                if (users.Doubt is not null)
                {
                    used[names] = null;
                    foreach (var value in names.Entries.Values) Visit(value);
                    continue;
                }
                if (!known) used[names] = those = new(StringComparer.Ordinal);
                for (int i = from; i < users.Names.Count; i++)
                    if (those!.Add(users.Names[i]) && names[users.Names[i]] is { } value) Visit(value);
            }
        }
        foreach (var (_, group) in drawWith) if (group.Users.Doubt is { } doubt) _doc.CannotTell(doubt, _doc);

        var less = new Dictionary<PdfDictionary, PdfRef>(ReferenceEqualityComparer.Instance);
        var lessOfOwn = new Dictionary<PdfDictionary, (PdfDictionary Left, PdfRef? Place)>(ReferenceEqualityComparer.Instance);
        foreach (var (names, those) in used)
        {
            if (_own.Contains(names))
            {
                if (those is not null && NamedByPages.Without(names, those, _shownByRemoved.Contains) is { } left) lessOfOwn[names] = (left, null);
                continue;
            }
            if (those is not null && UsedResources.Only(names, those) is { } some) less[names] = new PdfRef(some);
            // Nothing that only removed pages show is in this one, or it was told of.
            else _kinds.Remove(names);
        }
        foreach (var (list, group) in drawWith)
        {
            PdfDictionary? made = null;
            bool ofRemoved = false;
            foreach (string kind in UsedResources.Kinds)
            {
                if (list.GetDict(kind) is not { } names) continue;
                if (less.TryGetValue(names, out var some)) ((made ??= new PdfDictionary(list))[kind], ofRemoved) = (some, true);
                else if (lessOfOwn.TryGetValue(names, out var own))
                {
                    // Written back where it stood, in the list or as an object, so that no object is added.
                    if (list[kind] is PdfRef && own.Place is null) lessOfOwn[names] = own = (own.Left, new PdfRef(own.Left));
                    (made ??= new PdfDictionary(list))[kind] = list[kind] is PdfRef ? own.Place! : own.Left;
                }
            }
            if (made is null) continue;
            PdfRef? place = ofRemoved ? new PdfRef(made) : null;
            foreach (var holder in group.Holders) holder["Resources"] = ofRemoved || holder["Resources"] is not PdfDictionary ? place ??= new PdfRef(made) : made;
        }
    }

    /// <summary>
    /// The settings of the form (/DR) can have a list of their own that names what a removed page showed. A viewer uses it for the
    /// words of settings and for appearances that it makes, so nothing is taken out of it. What nothing that stays draws is told of.
    /// </summary>
    private void TellOfTheFormsList(UsedResources read)
    {
        if (_doc.Catalog.GetDict("AcroForm")?.GetDict("DR") is not { } list) return;
        var named = new HashSet<PdfObject>(UsedResources.OnlyDrawn.Where(kind => list.GetDict(kind) is { } names && !_kinds.ContainsKey(names))
            .SelectMany(kind => list.GetDict(kind)!.Entries.Values.OfType<PdfRef>()), ReferenceEqualityComparer.Instance);
        if (named.Count == 0) return;
        var shown = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        foreach (var page in _removed)
        {
            if (_stays.Contains(page) || page.GetDict("Resources") is not { } resources
                || !UsedResources.OnlyDrawn.Any(kind => resources.GetDict(kind)?.Entries.Values.Any(named.Contains) == true)) continue;
            var users = read.Of(resources);
            users.Page(page);
            foreach (string kind in UsedResources.OnlyDrawn)
                foreach (var (name, value) in resources.GetDict(kind)?.Entries ?? [])
                    if (named.Contains(value) && (users.Doubt is not null || users.Names.Contains(name))) shown.Add(value.Resolve());
        }
        if (shown.Count == 0) return;
        shown.ExceptWith(Drawn());
        if (shown.Count > 0) _doc.Log.Note(PdfWarningKind.StreamNotDecoded, UsedResources.KeptInTheForm);
    }

    /// <summary>The list of resources that something draws with. A page that is not among the pages of the document, a template for one, can have it from a node above it.</summary>
    private PdfDictionary? ListOf(PdfDictionary holder)
    {
        var list = holder.GetDict("Resources");
        if (list is null && IsPage(holder))
            for (var (up, steps) = (holder.GetDict("Parent"), 0); up is not null && list is null && steps < MaxDepth; up = up.GetDict("Parent"), steps++) list = up.GetDict("Resources");
        return list;
    }

    /// <summary>
    /// A page, or a form, can have a list of its own that names what a removed page showed: some programs name the pictures of
    /// all pages in the list of each. Finds what removed pages showed that such lists name and no page that stays shows
    /// (<see cref="_shownByRemoved"/>), and the lists (<see cref="_own"/>), from which <see cref="TakeOutOfLists"/> then takes it.
    /// </summary>
    /// <remarks>
    /// Most files end this early and without reading any content: when no list that stays names what the lists of the removed
    /// pages name, or once a page that stays was found to show each such thing, as with a logo that all pages have.
    /// </remarks>
    private void FindWhatOnlyRemovedPagesShow(UsedResources read)
    {
        IEnumerable<(PdfDictionary Names, PdfRef Named, string Name)> Named(PdfDictionary? list)
        {
            foreach (string kind in NamedByPages.Kinds)
                if (list?.GetDict(kind) is { } names)
                    foreach (var (name, value) in names.Entries) if (value is PdfRef named) yield return (names, named, name);
        }
        var removed = _removed.Where(page => !_stays.Contains(page)).ToList();
        var candidates = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        foreach (var page in removed) foreach (var (_, named, _) in Named(page.GetDict("Resources"))) candidates.Add(named);
        if (candidates.Count == 0) return;

        // The lists that stay and name one of them, whatever they are the lists of.
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<PdfObject>();
        var lists = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        void Visit(PdfObject reference)
        {
            if (reference is PdfRef { IsFontNotMadeYet: true }) return;
            if (reference.Resolve() is var value && value is PdfDictionary or PdfArray or PdfStream && !_gone.Contains(value) && seen.Add(value)) todo.Push(value);
        }
        Visit(_doc.Trailer);
        while (todo.TryPop(out var next))
        {
            if (next is PdfArray array) { foreach (var item in array.Items) Visit(item); continue; }
            if (next is PdfStream stream) { Visit(stream.Dictionary); continue; }
            var holder = (PdfDictionary)next;
            foreach (var value in holder.Entries.Values) Visit(value);
            if (ListOf(holder) is not { } list || !lists.Add(list)) continue;
            foreach (var (names, named, _) in Named(list))
                if (!_kinds.ContainsKey(names) && candidates.Contains(named)) { _shownByRemoved.Add(named); _own.Add(names); }
        }
        if (_own.Count == 0) return;

        // Not what a page that stays shows: a page that does not name it in its list cannot show it. This comes first, as most
        // files end here, with a logo that the first page that stays shows, and the removed pages are not read at all.
        foreach (var page in _doc.Pages)
        {
            if (_shownByRemoved.Count == 0) break;
            var list = page.Dictionary.GetDict("Resources");
            if (!Named(list).Any(one => _own.Contains(one.Names) && _shownByRemoved.Contains(one.Named))) continue;
            var users = read.Of(list!);
            _doc.PagesReadForListsOfTheirOwn++;
            users.Page(page.Dictionary);
            if (users.Doubt is not null) continue;
            foreach (string name in users.Names)
                foreach (string kind in NamedByPages.Kinds) if (list!.GetDict(kind)?[name] is PdfRef named) _shownByRemoved.Remove(named);
        }
        if (_shownByRemoved.Count == 0) { _own.Clear(); return; }

        // Of these, what the removed pages show, themselves or by a form or font with a list of its own. Where content cannot be read, that may be all that the list names.
        var shown = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var asked = new HashSet<(PdfObject, PdfDictionary)>();
        void Shows(PdfObject by, PdfDictionary list, int depth)
        {
            if (depth > MaxDepth || !asked.Add((by, list))) return;
            var users = read.Of(list);
            if (depth == 0) { _doc.PagesReadForListsOfTheirOwn++; users.Page((PdfDictionary)by); } else users.Holder(by);
            var used = users.Doubt is null ? new HashSet<string>(users.Names, StringComparer.Ordinal) : null;
            foreach (string kind in UsedResources.Kinds)
            {
                if (list.GetDict(kind) is not { } names) continue;
                foreach (var (name, value) in names.Entries)
                {
                    if (used?.Contains(name) == false) continue;
                    if (value is PdfRef) shown.Add(value);
                    Below(value, list, depth + 1);
                }
            }
        }
        // What has a list of its own shows what it uses of that: a form or a pattern, a font and each of its glyphs, and what a graphics
        // state draws by itself, which are the form of its mask, its font and, for a pattern that is a shading, the state of that.
        void Below(PdfObject value, PdfDictionary? list, int depth)
        {
            if (depth > MaxDepth) return;
            switch (value.Resolve())
            {
                case PdfStream drawn when drawn.Dictionary.GetName("Subtype") != "Image":
                    if (drawn.Dictionary.GetDict("Resources") is { } own && !ReferenceEquals(own, list)) Shows(drawn, own, depth);
                    break;
                case PdfDictionary font when font.GetDict("CharProcs") is { } glyphs:
                    var ofFont = font.GetDict("Resources");
                    if (ofFont is not null && !ReferenceEquals(ofFont, list)) Shows(font, ofFont, depth);
                    // Each glyph is asked once, whatever leads to the font: one with a list of its own shows what it uses of that.
                    if (!asked.Add((glyphs, glyphs))) break;
                    foreach (var glyph in glyphs.Entries.Values)
                        if (glyph.Resolve() is PdfStream drawing && drawing.Dictionary.GetDict("Resources") is { } ofGlyph && !ReferenceEquals(ofGlyph, ofFont)) Shows(drawing, ofGlyph, depth);
                    break;
                case PdfDictionary state when state.ContainsKey("SMask") || state.ContainsKey("ExtGState") || state.ContainsKey("Font"):
                    if (!asked.Add((state, list ?? state))) break;
                    if (state.Get("SMask") is PdfDictionary mask && mask["G"] is { } group) Below(group, list, depth + 1);
                    if (state.Get("ExtGState") is PdfDictionary inner) Below(inner, list, depth + 1);
                    if (state.GetArray("Font") is { Count: > 0 } set) Below(set.Items[0], list, depth + 1);
                    break;
            }
        }
        void Looks(PdfObject look) => Below(look, null, 1);
        foreach (var page in removed)
        {
            if (page.GetDict("Resources") is { } list) Shows(page, list, 0);
            // What its annotations look like, where that has a list of its own: each for a state or not, and the icons of a button.
            foreach (var item in page.GetArray("Annots")?.Items ?? [])
                foreach (string key in new[] { "AP", "MK" })
                    foreach (var (_, look) in (item.Resolve() as PdfDictionary)?.GetDict(key)?.Entries ?? [])
                    {
                        if (look.Resolve() is PdfDictionary states) foreach (var state in states.Entries.Values) Looks(state);
                        else Looks(look);
                    }
        }
        _shownByRemoved.IntersectWith(shown);

        _own.RemoveWhere(names => !((PdfDictionary)names).Entries.Values.Any(_shownByRemoved.Contains));
    }

    /// <summary>
    /// The pages of a print job can be divided into parts, one for each recipient for example, which say whom they are for
    /// (<c>/DPartRoot</c>, ISO 32000-2, 14.12). A part goes when all of its pages were removed, and so does what is
    /// left without parts. A part that stays begins and ends with pages that stay.
    /// </summary>
    private void RemoveParts()
    {
        // The pages of each part, by what they say: the first and the last that stay, or none for one that only removed pages name.
        var pages = new Dictionary<PdfDictionary, (PdfPage First, PdfPage Last)?>(ReferenceEqualityComparer.Instance);
        foreach (var page in _removed) if (!_stays.Contains(page) && page.GetDict("DPart") is { } part) pages[part] = null;
        foreach (var page in _doc.Pages)
            if (page.Dictionary.GetDict("DPart") is { } part) pages[part] = (pages.GetValueOrDefault(part)?.First ?? page, page);
        if (pages.Count == 0 && _doc.Catalog.GetDict("DPartRoot") is null) return;

        // Whether each part stays, null while it is looked at: one that holds itself does not stay for that.
        var stays = new Dictionary<PdfDictionary, bool?>(ReferenceEqualityComparer.Instance);
        var lists = new Dictionary<PdfArray, bool>(ReferenceEqualityComparer.Instance);
        bool Stays(PdfObject reference, int depth)
        {
            if (reference.Resolve() is not PdfDictionary part) return true;
            if (stays.TryGetValue(part, out var known)) return known == true;
            if (depth > MaxDepth) { Cut(part); return false; }
            stays[part] = null;
            bool stay = part.GetArray("DParts") is { } groups ? Left(groups, depth) : Leaf(part);
            if (!stay) Cut(part);
            stays[part] = stay;
            return stay;
        }
        // The parts in a part are in lists in a list. One that was empty as it came says nothing of a removed page.
        // Parts can share a list: it is gone through once, and what is left without parts goes with each of them.
        bool Left(PdfArray groups, int depth) => Keep(groups, item => item.Resolve() is PdfArray group ? Keep(group, part => Stays(part, depth + 1)) : Stays(item, depth + 1));
        bool Keep(PdfArray list, Func<PdfObject, bool> stay)
        {
            if (lists.TryGetValue(list, out bool known)) return known;
            // One that is in itself holds nothing for that.
            lists[list] = false;
            var left = list.Items.FindAll(item => stay(item));
            if (left.Count == list.Count) return lists[list] = true;
            Replace(list, left);
            return lists[list] = left.Count > 0;
        }
        bool Leaf(PdfDictionary part)
        {
            bool first = IsGone(part["Start"]), last = IsGone(part["End"]);
            if (pages.TryGetValue(part, out var named) && named is var (from, to))
            {
                if (first) part["Start"] = from.Ref;
                if (last || (first && !ReferenceEquals(from, to))) part["End"] = to.Ref;
                return true;
            }
            // No page that stays names it, as its pages have to. It stays for one of its ends that does stay, and one that
            // no page was ever in says nothing of a removed one.
            if (first && !last && part.Get("End") is not null) (part["Start"], first) = (part["End"], false);
            else if (last && !first && part.Get("Start") is not null) (part["End"], last) = (part["Start"], false);
            return !first && !last && (part.Get("Start") is not null || !pages.ContainsKey(part));
        }

        if (_doc.Catalog.GetDict("DPartRoot") is { } root && root["DPartRootNode"] is { } node && !Stays(node, 0)) _doc.Catalog.Remove("DPartRoot");
        // A part that is not in the tree leads to others that nobody looks after: neither a page nor a link keeps it.
        _parts = new(stays.Where(part => part.Value == true).Select(part => part.Key), ReferenceEqualityComparer.Instance);
        if (_doc.Catalog.GetDict("DPartRoot") is { } stayed) _parts.Add(stayed);
        _partsOfPages.UnionWith(pages.Keys);
        foreach (var page in _doc.Pages)
            if (page.Dictionary.GetDict("DPart") is { } part && !_parts.Contains(part)) page.Dictionary.Remove("DPart");
    }

    /// <param name="reference">What may be a part.</param>
    /// <param name="link">It is what a link to a part names.</param>
    private bool IsPartThatGoes(PdfObject reference, bool link = false)
    {
        if (_parts is null && !link || reference is PdfRef { IsFontNotMadeYet: true } || reference.Resolve() is not PdfDictionary part) return false;
        // Without a print job a link can still lead to a part, which says whom its pages were for. It goes with the last of its ends, one of which an earlier save can have cut.
        if (_parts is null) return (IsGone(part["Start"]) || IsGone(part["End"])) && new[] { "Start", "End" }.All(end => part.Get(end) is null or PdfNull || IsGone(part[end]));
        return !_parts.Contains(part) && (link || _partsOfPages.Contains(part) || part.GetName("Type") is "DPart" or "DPartRoot");
    }

    private bool IsPage(PdfDictionary what) => _doc.IsOrWasPage(what) || what.GetName("Type") is "Page" or "Template";

    /// <summary>
    /// Takes out of the settings for layers (<c>/OCProperties</c>) each layer that a removed page led to and that
    /// nothing leads to any more: its name says what was on the page. A layer that no page led to stays.
    /// </summary>
    private void RemoveLayers()
    {
        if (_doc.Catalog.GetDict("OCProperties") is not { } properties) return;
        // What only the removed pages lead to. The settings themselves name every layer, so they do not count.
        var stay = LedTo([_doc.Trailer], properties, null);
        var gone = LedTo(_removed, properties, _stays.Contains);
        gone.ExceptWith(stay);
        if (gone.Count == 0) return;
        var layers = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var looked = new Dictionary<PdfArray, bool>(ReferenceEqualityComparer.Instance);

        // Whether a list was left with nothing but a heading. One that several entries share is gone through once.
        bool Emptied(PdfArray list, bool nests, int depth)
        {
            if (looked.TryGetValue(list, out bool known)) return known;
            looked[list] = false;
            // Nothing is made for a list from which nothing goes.
            List<PdfObject>? keep = null;
            bool under = false;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list.Items[i];
                var value = item.Resolve();
                bool goes = value is PdfDictionary or PdfStream && gone.Contains(value);
                if (goes) layers.Add(value);
                else if (value is PdfArray inner && depth < MaxDepth)
                {
                    goes = Emptied(inner, nests, depth + 1);
                    // The list under a layer that went must not come to be under the one before it.
                    if (!goes && nests && under && inner.Count > 0 && inner[0] is not PdfString) inner.Items.Insert(0, PdfDocument.NoHeading);
                }
                // The entries of /AS hold a list each.
                else if (value is PdfDictionary use && use.GetArray("OCGs") is { } used) goes = Emptied(used, nests: false, depth + 1);
                under = goes && value is not PdfArray;
                if (goes) keep ??= list.Items.GetRange(0, i); else keep?.Add(item);
            }
            if (keep is null) return false;
            list.Items.Clear();
            list.Items.AddRange(keep);
            return looked[list] = list.Count == 0 || (list.Count == 1 && list[0] is PdfString);
        }

        // How each is shown now, for when it comes back.
        var config = properties.GetDict("D");
        HashSet<PdfObject> In(string key) => new((config?.GetArray(key)?.Items ?? []).Select(item => item.Resolve()), ReferenceEqualityComparer.Instance);
        var (on, off, baseOff) = (In("ON"), In("OFF"), config?.GetName("BaseState") == "OFF");

        if (properties.GetArray("OCGs") is { } all) Emptied(all, nests: false, 0);
        var configs = (properties.GetArray("Configs")?.Items ?? []).Prepend(properties["D"] ?? PdfNull.Instance);
        foreach (var one in configs.Select(item => item.Resolve()).OfType<PdfDictionary>())
            foreach (string key in new[] { "ON", "OFF", "Order", "RBGroups", "Locked", "AS" })
                if (one.GetArray(key) is { } list && Emptied(list, key == "Order", 0)) one.Remove(key);
        if (layers.Count == 0) return;
        foreach (var layer in layers) _doc.LayersTakenOut[layer] = off.Contains(layer) || (baseOff && !on.Contains(layer));
        _doc.LayerRemovals++;
        // Settings for no layer say nothing, unless content names one that they do not list.
        if (properties.GetArray("OCGs") is { Count: 0 } && !stay.Any(what => what is PdfDictionary dict && dict.GetName("Type") is "OCG" or "OCMD")) _doc.Catalog.Remove("OCProperties");
    }

    /// <summary>The dictionaries and streams that some objects lead to. It does not go into the settings for layers, nor, where something is left out, into that or up a tree.</summary>
    private static HashSet<PdfObject> LedTo(IEnumerable<PdfObject> from, PdfObject settings, Func<PdfObject, bool>? leftOut)
    {
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance) { settings };
        var todo = new Stack<PdfObject>(from);
        while (todo.TryPop(out var next))
        {
            if (next is PdfRef { IsFontNotMadeYet: true }) continue;
            var value = next.Resolve();
            if (value is PdfArray or PdfDictionary or PdfStream && leftOut?.Invoke(value) != true && seen.Add(value))
            {
                if (value is PdfArray list) foreach (var item in list.Items) todo.Push(item);
                else foreach (var (key, entry) in (value as PdfDictionary ?? ((PdfStream)value).Dictionary).Entries) if (leftOut is null || key != "Parent") todo.Push(entry);
            }
        }
        seen.Remove(settings);
        return seen;
    }

    // A link that leads to a removed page, or to a part of a print job that goes, is removed, as it is when a page is imported without its target.
    private void RemoveLinks()
    {
        foreach (var page in _doc.Pages)
        {
            if (page.Dictionary.GetArray("Annots") is not { } annots) continue;
            int removed = annots.Items.RemoveAll(item =>
            {
                if (item.Resolve() is not PdfDictionary annotation || annotation.GetName("Subtype") != "Link") return false;
                if (!LeadsToGone(annotation["Dest"]) && !LeadsToGone(annotation["A"]) && !(annotation.GetDict("A") is { } action
                    && action.Entries.Any(entry => PdfDocument.LeadsToPart(action, entry.Key) && IsPartThatGoes(entry.Value, link: true)))) return false;
                Gone(annotation, "StructParent");   // so that its tag goes with it
                _liveAnnotations.Remove(annotation);
                return true;
            });
            if (removed > 0 && annots.Count == 0) page.Dictionary.Remove("Annots");
        }
    }

    /// <summary>
    /// Removes entries from a name tree or a number tree, the sorted key and value lists that named destinations
    /// and the tag tree's lookups are stored in, and drops the nodes that are left with nothing.
    /// </summary>
    /// <remarks>Nodes can share a list, and a node can be in several: each is gone through once, and what became of it counts for all that have it.</remarks>
    internal static (bool Empty, bool Changed) PruneTree(PdfDictionary root, string pairsKey, Func<PdfObject, PdfObject, bool> gone, HashSet<PdfObject> visited)
    {
        var nodes = new Dictionary<PdfDictionary, (bool Empty, bool Changed, KeyRange Has)>(ReferenceEqualityComparer.Instance);
        var pairsOf = new Dictionary<PdfArray, bool>(ReferenceEqualityComparer.Instance);
        var kidsOf = new Dictionary<PdfArray, (bool Changed, KeyRange Has)>(ReferenceEqualityComparer.Instance);
        // The keys that went. Many nodes can name one, which can be long, so each object is looked at once.
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var looked = new Dictionary<PdfObject, bool>(ReferenceEqualityComparer.Instance);
        var result = Prune(root, 0);
        // Limits says which keys a node holds, and a reader uses it to find its way. A key that went is not to stay in it,
        // also not where it was wrong before. Where what a node holds cannot be told, it says nothing.
        if (result.Changed)
            foreach (var (node, (_, changed, has)) in nodes.Append(new(root, result)))
                if (node.ContainsKey("Limits") && (changed || node.GetArray("Limits") is { } limits && Went(limits)))
                    node["Limits"] = has is { Known: true, First: { } first, Last: { } last } ? new PdfArray(new[] { first, last }) : null;
        return (result.Empty, result.Changed);

        static string? Text(PdfObject key) => key switch
        {
            PdfString text => "(" + System.Text.Encoding.Latin1.GetString(text.Bytes),
            PdfNumber number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => null,
        };

        bool Went(PdfObject limit)
        {
            var key = limit.Resolve();
            if (!looked.TryGetValue(key, out bool went)) looked[key] = went = key is PdfArray limits ? limits.Items.Exists(item => item.Resolve() is not PdfArray && Went(item)) : Text(key) is { } text && keys.Contains(text);
            return went;
        }

        (bool Empty, bool Changed, KeyRange Has) Prune(PdfDictionary node, int depth)
        {
            bool changed = false;
            var has = new KeyRange(null, null, true);
            if (node.GetArray(pairsKey) is { } pairs)
            {
                if (!pairsOf.TryGetValue(pairs, out changed)) pairsOf[pairs] = changed = PrunePairs(pairs);
                if (pairs.Count > 1) has = new(pairs.Items[0], pairs.Items[(pairs.Count - 2) / 2 * 2], true);
            }
            if (node.GetArray("Kids") is { } kids)
            {
                // A list that is in itself, or that lies too deep, is not known.
                (bool Changed, KeyRange Has) below = (false, new(null, null, false));
                if (depth < MaxDepth && !kidsOf.TryGetValue(kids, out below))
                {
                    kidsOf[kids] = (false, new(null, null, false));
                    below.Has = new(null, null, true);
                    var left = kids.Items.FindAll(kid =>
                    {
                        if (kid.Resolve() is not PdfDictionary child) return true;
                        var of = visited.Add(child) ? nodes[child] = Prune(child, depth + 1) : nodes.GetValueOrDefault(child);
                        below.Changed |= of.Changed;
                        if (of.Empty && of.Changed) return false;
                        below.Has = below.Has.And(of.Has);
                        return true;
                    });
                    if (left.Count < kids.Count) Replace(kids, left);
                    kidsOf[kids] = below;
                }
                changed |= below.Changed;
                has = has.And(below.Has);
            }
            bool empty = (node.GetArray(pairsKey)?.Count ?? 0) == 0 && (node.GetArray("Kids")?.Count ?? 0) == 0;
            return (empty, changed, has);
        }

        bool PrunePairs(PdfArray pairs)
        {
            bool changed = false;
            var keep = new List<PdfObject>(pairs.Count);
            for (int i = 0; i + 1 < pairs.Count; i += 2)
            {
                if (gone(pairs.Items[i], pairs.Items[i + 1]))
                {
                    changed = true;
                    if (pairs.Items[i].Resolve() is var key && looked.TryAdd(key, true) && Text(key) is { } text) keys.Add(text);
                    continue;
                }
                keep.Add(pairs.Items[i]);
                keep.Add(pairs.Items[i + 1]);
            }
            if (changed) Replace(pairs, keep);
            return changed;
        }
    }

    /// <summary>The first and the last key that a node of a tree holds, none for one with nothing in it, and whether that could be told.</summary>
    private readonly record struct KeyRange(PdfObject? First, PdfObject? Last, bool Known)
    {
        public KeyRange And(KeyRange next) => new(First ?? next.First, next.Last ?? Last, Known && next.Known);
    }

    private static void Replace(PdfArray list, List<PdfObject> items)
    {
        list.Items.Clear();
        list.Items.AddRange(items);
    }

    /// <summary>
    /// Removes the widgets that were on removed pages, and the fields that are left without any. Such a field
    /// can no longer be seen or filled in, and its value would stay in the file.
    /// </summary>
    private void PruneFields(PdfArray fields, int depth)
    {
        // A field, and not only one of the places where it is shown.
        bool Went(PdfDictionary field)
        {
            Cut(field);
            if (_gone.Contains(field)) _held.AddThoseOf(field);
            _fieldWent |= depth == 0 || field.ContainsKey("T") || field.ContainsKey("V");
            return true;
        }
        // A field in the list can have this very list as its kids.
        _fieldKids[fields] = (fields.Count, null);
        fields.Items.RemoveAll(item =>
        {
            if (item.Resolve() is not PdfDictionary field) return false;
            if (_gone.Contains(field)) return Went(field);
            if (!_visited.Add(field)) return false;
            // A widget names its page. One that a page that stays lists as well is still shown there.
            if (!_liveAnnotations.Contains(field) && IsGone(field["P"]))
                return Went(field);
            if (depth >= MaxDepth || field.GetArray("Kids") is not { } kids) return false;
            // Fields can share the list: what became of it counts for each of them.
            if (!_fieldKids.TryGetValue(kids, out var left))
            {
                var before = kids.Items.ToArray();
                PruneFields(kids, depth + 1);
                List<int>? stay = null;
                if (kids.Count < before.Length)
                {
                    var those = new HashSet<PdfObject>(kids.Items, ReferenceEqualityComparer.Instance);
                    stay = Enumerable.Range(0, before.Length).Where(i => those.Contains(before[i])).ToList();
                }
                _fieldKids[kids] = left = (before.Length, stay);
            }
            if (left.Stay is { Count: 0 }) return Went(field);
            // The buttons of a radio group can have a list of values beside them, one for each button. The values of the
            // buttons that went go with them, and each button that stays keeps its own.
            if (left.Stay is { } places && field.GetArray("Opt") is { } options && options.Count == left.Count && IsButton(field))
                field["Opt"] = OptionsLeft(options, kids, places);
            return false;
        });
    }

    /// <summary>The values of the buttons that stay. The second field that shares them, and the buttons, refers to those of the first.</summary>
    private PdfObject OptionsLeft(PdfArray options, PdfArray kids, List<int> places)
    {
        if (_optionsLeft.TryGetValue((options, kids), out var known)) return known;
        return (_optionsLeft[(options, kids)] = new PdfRef(new PdfArray(places.Select(i => options.Items[i])))).Value;
    }

    /// <summary>Whether a field is a button: a field has its type itself or takes it from a field above it.</summary>
    private static bool IsButton(PdfDictionary field)
    {
        for (int up = 0; up < MaxDepth; up++)
        {
            if (field.GetName("FT") is { } type) return type == "Btn";
            if (field.GetDict("Parent") is not { } above) return false;
            field = above;
        }
        return false;
    }

    /// <summary>
    /// Removes from a tag what it tagged on removed pages: marked content, annotations, and the tags beneath it
    /// that are left with nothing. A tag holds text of its own, such as the description of a picture.
    /// </summary>
    private Holds PruneElement(PdfDictionary element, int depth)
    {
        if (_gone.Contains(element)) return Holds.OnlyRemoved;
        // One that is beneath two tags is looked at once. While that goes on, or beyond the depth, it is taken to hold something.
        if (!_visited.Add(element) || depth >= MaxDepth) return _holds.GetValueOrDefault(element, Holds.Something);

        bool pageGone = IsGone(element["Pg"]);
        // A kid is a number (marked content on the tag's own page), a reference to marked content or to an
        // annotation, which may name a page of its own, or another tag.
        Holds Kid(PdfObject kid) => kid.Resolve() switch
        {
            PdfNumber => pageGone ? Holds.OnlyRemoved : Holds.Something,
            // The drawing of a field that went, for one.
            PdfDictionary d when NeededObjects.StreamOf(d) is { } stream && !Drawn().Contains(stream) => Holds.OnlyRemoved,
            PdfDictionary d when d.GetName("Type") == "MCR" =>
                (d.ContainsKey("Pg") ? IsGone(d["Pg"]) : pageGone) ? Holds.OnlyRemoved : Holds.Something,
            PdfDictionary d when d.GetName("Type") == "OBJR" =>
                IsGone(d["Obj"]) || (d.ContainsKey("Pg") ? IsGone(d["Pg"]) : pageGone) ? Holds.OnlyRemoved : Holds.Something,
            PdfDictionary d => PruneElement(d, depth + 1),
            _ => Holds.Nothing,
        };

        var k = element["K"];
        var result = Holds.Nothing;
        if (k?.Resolve() is PdfArray kids)
        {
            if (!_kidLists.TryGetValue(kids, out var list)) _kidLists[kids] = list = new KidList(pageGone);
            if (list.Of(pageGone) is { } known) result = known.Holds;
            else
            {
                // A tag beneath this one can have the list too.
                list.Set(pageGone, Holds.Something, null);
                // As it was: what the first tags with the list left of it is not what these have.
                var had = list.Had ?? kids.Items;
                var each = had.ConvertAll(Kid);
                result = each.Contains(Holds.Something) ? Holds.Something : each.Contains(Holds.OnlyRemoved) ? Holds.OnlyRemoved : Holds.Nothing;
                PdfRef? own = null;
                bool isFirst = pageGone == list.First;
                // While the first tag with the list is not done, it is not known what will be left of it.
                if (result == Holds.Something && (each.Contains(Holds.OnlyRemoved) || !isFirst && (list.Had is not null || !list.FirstDone)))
                {
                    var kept = new List<PdfObject>(had.Count);
                    for (int i = 0; i < each.Count; i++) if (each[i] != Holds.OnlyRemoved) kept.Add(had[i]);
                    if (!isFirst) own = new PdfRef(new PdfArray(kept));
                    else
                    {
                        list.Had = had.ToList();
                        Replace(kids, kept);
                    }
                }
                list.Set(pageGone, result, own);
                list.FirstDone |= isFirst;
            }
            if (list.Of(pageGone)!.Value.Own is { } others) element["K"] = others;
        }
        else if (k is not (null or PdfNull)) result = Kid(k);
        // A tag that holds nothing, like that of an empty table cell, still says which page it is on.
        if (result == Holds.Nothing && pageGone) result = Holds.OnlyRemoved;

        _holds[element] = result;
        if (result == Holds.OnlyRemoved && Cut(element)) _tagsWent.Add(element);
        // What is left is on other pages, and says so itself.
        if (result == Holds.Something && pageGone) element.Remove("Pg");
        return result;
    }

    /// <summary>A list of what is beneath tags, and what it holds for those of a page that stays and for those of a removed one.</summary>
    /// <param name="first">Whether the page of the tag that was met first with it was removed. The list is changed for such tags, and the others get one of their own.</param>
    private sealed class KidList(bool first)
    {
        private (Holds Holds, PdfRef? Own)? _stays, _removed;
        public bool First => first;
        /// <summary>What was in the list, once something was taken out.</summary>
        public List<PdfObject>? Had;
        public bool FirstDone;
        public (Holds Holds, PdfRef? Own)? Of(bool pageGone) => pageGone ? _removed : _stays;
        public void Set(bool pageGone, Holds holds, PdfRef? own) { if (pageGone) _removed = (holds, own); else _stays = (holds, own); }
    }

    private HashSet<PdfObject>? _drawn;

    /// <summary>What is drawn by something that stays. Asked for only where a tag names a drawing as its content.</summary>
    private HashSet<PdfObject> Drawn() => _drawn ??= NeededObjects.Drawn(Reached(new(ReferenceEqualityComparer.Instance), _ => null), _gone, []);

    /// <summary>A tag that goes takes the tags beneath it along. Those held nothing, or went already. One that is beneath a tag that stays as well stays with that.</summary>
    /// <param name="stay">The tags that stay.</param>
    private void TakeAlong(PdfObject? stay)
    {
        if (_tagsWent.Count == 0) return;
        var beneath = Beneath(_tagsWent.ConvertAll(tag => tag["K"]), tag => !_stays.Contains(tag));
        beneath.RemoveAll(_gone.Contains);
        if (beneath.Count == 0) return;
        var staying = new HashSet<PdfObject>(Beneath([stay], tag => !_gone.Contains(tag)), ReferenceEqualityComparer.Instance);
        foreach (var tag in beneath) if (!staying.Contains(tag)) Cut(tag);
    }

    /// <summary>The tags that some entries for what is beneath a tag (/K) lead to, each once.</summary>
    private static List<PdfDictionary> Beneath(IEnumerable<PdfObject?> kids, Func<PdfDictionary, bool> followed)
    {
        var tags = new List<PdfDictionary>();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<PdfObject?>(kids);
        while (todo.TryPop(out var next))
        {
            var value = next?.Resolve();
            if (value is PdfArray list && seen.Add(list)) foreach (var kid in list.Items) { if (kid.Resolve() is PdfDictionary) todo.Push(kid); }
            else if (value is PdfDictionary tag && tag.GetName("Type") is not ("MCR" or "OBJR") && followed(tag) && seen.Add(tag))
            {
                tags.Add(tag);
                todo.Push(tag["K"]);
            }
        }
        return tags;
    }

    /// <summary>
    /// The numbers under which the tag tree looks up what went. A number that a page or an annotation that stays
    /// uses is not one of them. When the library builds the tag tree it gives the numbers out anew on each save,
    /// and a removed page keeps the number it had before.
    /// </summary>
    private HashSet<int> KeysOfWhatWent()
    {
        var keys = new HashSet<int>(_goneKeys, ByNumber.Instance);
        foreach (var page in _doc.Pages)
        {
            if (page.Dictionary.Get("StructParents") is PdfNumber ofPage) keys.Remove(ofPage.AsInt);
            if (page.Dictionary.GetArray("Annots") is not { } annots) continue;
            foreach (var item in annots.Items)
                if (item.Resolve() is PdfDictionary annotation && annotation.Get("StructParent") is PdfNumber ofAnnotation) keys.Remove(ofAnnotation.AsInt);
        }
        return keys;
    }

    /// <summary>
    /// What the document would save that can be nothing but a bookmark and is in no list of bookmarks, and
    /// every dictionary that links to another as bookmarks are linked. A file can hold a bookmark of a removed
    /// page under a key the format does not define, in an array, behind an action or written into another
    /// object. Losing content is worse than leaving a title, so a dictionary is taken for a bookmark only when
    /// it is not a stream, has no entry that a bookmark does not have, and no entry that the format defines
    /// leads to it: only entries it does not define, in the trailer, the catalog, the document information, a
    /// page, an action or a bookmark that is shown, or something that is itself reached only so. In anything
    /// else every entry counts as defined. The document is walked twice from the trailer, as
    /// <see cref="CutWhatIsLeft"/> walks it, and nothing is changed. What went already is not gone into: what
    /// only a removed page defines is not kept by it.
    /// </summary>
    /// <param name="shown">The dictionaries of the bookmarks that are shown, and of their root.</param>
    private (List<PdfDictionary> Bookmarks, List<PdfDictionary> Linked) OutsideTheLists(HashSet<PdfObject> shown)
    {
        var info = _doc.Trailer.Get("Info");
        var defined = Reached(shown, d =>
            ReferenceEquals(d, _doc.Trailer) ? OfTheTrailer
            : ReferenceEquals(d, _doc.Catalog) ? OfTheCatalog
            : ReferenceEquals(d, info) ? OfTheInformation
            : shown.Contains(d) ? LedToByABookmark
            : d.GetName("Type") is "Page" or "Pages" || _doc.IsOrWasPage(d) ? OfAPage
            : d.GetName("S") is { } does && Actions.Contains(does) && d.GetName("Type") is null or "Action" ? OfAnAction
            : null);
        var bookmarks = new List<PdfDictionary>();
        var linked = new List<PdfDictionary>();
        foreach (var reached in Reached(shown, _ => null))
        {
            if (reached is not PdfDictionary d) continue;
            bool links = false, more = false;
            foreach (var (key, value) in d.Entries)
            {
                if (!OfABookmark.Contains(key)) more = true;
                else if (key is "First" or "Last" or "Next" or "Prev" && value.Resolve() is PdfDictionary) links = true;
            }
            if (links) linked.Add(d);
            if (!more && !defined.Contains(d)) bookmarks.Add(d);
        }
        return (bookmarks, linked);
    }

    private static FrozenSet<string> Keys(string names) => names.Split(' ').ToFrozenSet(StringComparer.Ordinal);
    internal static readonly FrozenSet<string>OfABookmark = Keys("Title Parent Prev Next First Last Count Dest A SE C F Type");
    private static readonly FrozenSet<string>LedToByABookmark = Keys("Dest A SE");
    private static readonly FrozenSet<string>OfTheTrailer = Keys("Root Info Encrypt");
    internal static readonly FrozenSet<string>OfTheInformation = Keys("Title Author Subject Keywords Creator Producer CreationDate ModDate Trapped");
    internal static readonly FrozenSet<string>OfTheCatalog = Keys(
        "Type Version Extensions Pages PageLabels Names Dests ViewerPreferences PageLayout PageMode Outlines Threads OpenAction AA URI AcroForm " +
        "Metadata StructTreeRoot MarkInfo Lang SpiderInfo OutputIntents PieceInfo OCProperties Perms Legal Requirements Collection NeedsRendering DSS AF DPartRoot");
    internal static readonly FrozenSet<string>OfAPage = Keys(
        "Type Parent Kids Count LastModified Resources MediaBox CropBox BleedBox TrimBox ArtBox BoxColorInfo Contents Rotate Group Thumb B Dur Trans " +
        "Annots AA Metadata PieceInfo StructParents ID PZ SeparationInfo Tabs TemplateInstantiated PresSteps UserUnit VP AF OutputIntents DPart");
    internal static readonly FrozenSet<string>Actions = Keys(
        "GoTo GoToR GoToE GoToDp Launch Thread URI Sound Movie Hide Named SubmitForm ResetForm ImportData JavaScript SetOCGState Rendition Trans GoTo3DView RichMediaExecute");
    internal static readonly FrozenSet<string>OfAnAction = Keys(
        "Type S Next D SD F NewWindow T URI IsMap N H JS Fields Flags Sound Volume Synchronous Repeat Mix Annotation Operation State PreserveRB " +
        "R AN OP TA V Trans Base B Win Mac Unix O P A DP TI CI CP Dp CMD CharSet");

    /// <summary>
    /// Every dictionary, array and stream that the trailer and the bookmarks that are shown lead to by the
    /// entries that are followed, without what went. The bookmarks are started from as well because they are
    /// not linked yet as they will be saved: one that stays may be behind one that went. The dictionary of a
    /// stream is not among what is found: the stream is.
    /// </summary>
    /// <param name="shown">The dictionaries of the bookmarks that are shown, and of their root.</param>
    /// <param name="followed">The keys of a dictionary that are followed, or null for all of them.</param>
    private HashSet<PdfObject> Reached(HashSet<PdfObject> shown, Func<PdfDictionary, FrozenSet<string>?> followed)
    {
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<PdfObject>();
        void Visit(PdfObject reference)
        {
            if (reference is PdfRef { IsFontNotMadeYet: true }) return;
            if (reference.Resolve() is var value && value is PdfDictionary or PdfArray or PdfStream && !_gone.Contains(value) && seen.Add(value)) todo.Push(value);
        }

        Visit(_doc.Trailer);
        foreach (var bookmark in shown) Visit(bookmark);
        while (todo.TryPop(out var next))
        {
            if (next is PdfArray array) foreach (var item in array.Items) Visit(item);
            if ((next as PdfStream)?.Dictionary is { } ofStream) foreach (var value in ofStream.Entries.Values) Visit(value);
            if (next is not PdfDictionary dictionary) continue;
            var keys = followed(dictionary);
            foreach (var (key, value) in dictionary.Entries) if (keys is null || keys.Contains(key)) Visit(value);
        }
        return seen;
    }

    /// <summary>
    /// Walks everything the document will save and cuts each reference to a removed page, or to something that
    /// went with one, that is still there. It does not recurse, so the depth of the document does not matter.
    /// </summary>
    private void CutWhatIsLeft()
    {
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<PdfObject>();
        var holders = new List<PdfObject>();
        void Visit(PdfObject value)
        {
            if (value is PdfDictionary or PdfArray or PdfStream && seen.Add(value)) todo.Push(value);
        }

        Visit(_doc.Trailer);
        while (todo.Count > 0)
        {
            var next = todo.Pop();
            bool holds = false;
            switch (next)
            {
                case PdfStream stream:
                    Visit(stream.Dictionary);
                    break;
                case PdfArray array:
                    for (int i = 0; i < array.Items.Count; i++)
                    {
                        if (IsGone(array.Items[i]) || IsPartThatGoes(array.Items[i])) array.Items[i] = PdfNull.Instance;
                        else Follow(array.Items[i]);
                    }
                    break;
                case PdfDictionary dictionary:
                    List<string>? cut = null;
                    foreach (var (key, value) in dictionary.Entries)
                    {
                        if (IsGone(value) || IsPartThatGoes(value, PdfDocument.LeadsToPart(dictionary, key))) (cut ??= new List<string>()).Add(key);
                        else Follow(value);
                    }
                    if (cut != null) foreach (string key in cut) dictionary.Remove(key);
                    // What draws with it has another by now. The settings of the form (/DR) can have it as well.
                    if (_kinds.GetValueOrDefault(dictionary)) _doc.Log.Note(PdfWarningKind.StreamNotDecoded, UsedResources.KeptBeside);
                    break;
            }
            if (holds) holders.Add(next);
            void Follow(PdfObject reference)
            {
                holds |= _held.Has(reference);
                if (reference is PdfRef { IsFontNotMadeYet: true }) return;
                Visit(reference.Resolve());
            }
        }
        _held.CutFrom(_doc, holders, seen, _gone);
    }
}

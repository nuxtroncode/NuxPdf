using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    // What was read of a source once, for as long as it is as it was opened: a page a call must not read it all in every call.
    private Dictionary<string, PdfObject>? _namedPlaces;
    private BookmarkList? _bookmarksOnce;

    private const int MostNamedPlaces = 1_000_000;

    /// <summary>
    /// The destination that a name or a text stands for, as an array that starts with its page, or null. Names in the catalog (/Dests) and texts in
    /// the tree of names are kept apart, as the format does. The tree is read once, each node once, and no more than a million entries.
    /// </summary>
    private PdfArray? PlaceNamed(PdfObject? given)
    {
        string? key = given?.Resolve() switch { PdfName name => "/" + name.Value, PdfString text => "(" + System.Text.Encoding.Latin1.GetString(text.Bytes), _ => null };
        if (key is null) return null;
        _namedPlaces ??= NamedPlaces();
        var found = _namedPlaces.GetValueOrDefault(key)?.Resolve();
        return (found is PdfDictionary holder ? holder.Get("D") : found) as PdfArray is { Count: > 0 } led ? led : null;
    }

    private Dictionary<string, PdfObject> NamedPlaces()
    {
        var places = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
        int left = MostNamedPlaces;
        try
        {
            if (CatalogAsItIs.GetDict("Dests") is { } old)
                foreach (var (name, place) in old.Entries) { if (left-- <= 0) break; places.TryAdd("/" + name, place); }
            // A tree can lead back to itself: each node and list is read once.
            var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
            var open = new Stack<PdfObject>();
            if (CatalogAsItIs.GetDict("Names")?["Dests"] is { } tree) open.Push(tree);
            while (left-- > 0 && open.TryPop(out var next))
            {
                if (next.Resolve() is not PdfDictionary node || !seen.Add(node)) continue;
                if (node.GetArray("Names") is { } pairs && seen.Add(pairs))
                    for (int i = 1; i < pairs.Count && left-- > 0; i += 2)
                        if (pairs[i - 1] is PdfString name) places.TryAdd("(" + System.Text.Encoding.Latin1.GetString(name.Bytes), pairs.Items[i]);
                if (node.GetArray("Kids") is { } kids && seen.Add(kids))
                    for (int i = 0; i < kids.Count && left-- > 0; i++) open.Push(kids.Items[i]);
            }
        }
        // The file unpacks to more than is allowed. The pages may come all the same, with the names found so far.
        catch (PdfFormatException) when (!_log.Strict) { }
        return places;
    }

    /// <summary>The bookmarks of a source in their order, each with what it says and the page it leads to.</summary>
    private sealed class BookmarkList
    {
        public sealed record Entry(PdfOutlineItem Item, int Above, PdfPage? Page, bool Gone, PdfDictionary Says, List<PdfObject> View);
        public readonly List<Entry> All = [];
        public readonly Dictionary<PdfPage, List<int>> Of = [];
        /// <summary>What is long, or an object of its own in the source, and may be named by many bookmarks: a reference that stands for the one copy.</summary>
        public readonly Dictionary<PdfObject, PdfRef?> Shared = new(ReferenceEqualityComparer.Instance);
    }

    /// <summary>What describes the pages of a source, read before one of them comes. Null for what stays behind or is not there.</summary>
    private sealed record Describing(BookmarkList? Bookmarks, Func<int, PageLabel>? Labels, List<AttachedFile>? Files, TagList? Tags, bool Unread);

    /// <summary>
    /// Reads what describes the pages, all of it, so that a source in strict mode refuses the import here and not when half of it is done. In another only
    /// a limit on what the file unpacks to can stop it: the pages then come without the rest.
    /// </summary>
    private Describing ReadWhatDescribes(PdfImportOptions options, bool whole)
    {
        if (!AsOpened) _namedPlaces = null;
        BookmarkList? bookmarks = null;
        Func<int, PageLabel>? labels = null;
        bool unread = false;
        try
        {
            if (options.Bookmarks) bookmarks = ReadBookmarks();
            labels = LabelsAsTheyAre();
        }
        catch (PdfFormatException) when (!_log.Strict) { unread = true; }
        TagList? tags;
        try { tags = ReadTags(); }
        catch (PdfFormatException) when (!_log.Strict) { tags = new() { Why = "unpacks to more than MaxDecodedSize allows" }; }
        List<AttachedFile>? files = null;
        try { if (whole && options.AttachedFiles) files = ReadAttachedFiles(tags?.Files); }
        // The warning says that they stay behind.
        catch (PdfFormatException) when (!_log.Strict) { }
        return new(bookmarks, labels, files, tags, unread);
    }

    private BookmarkList ReadBookmarks()
    {
        if (AsOpened && _bookmarksOnce is { } known) return known;
        var read = new BookmarkList();
        // Reading them hands nothing out: a source that is as it was opened stays so.
        var outline = (_outline ??= new PdfOutline(this)).Fresh();
        var open = new Stack<(PdfOutlineItem Item, int Above)>();
        for (int i = outline.Items.Count - 1; i >= 0; i--) open.Push((outline.Items[i], -1));
        while (open.TryPop(out var next))
        {
            var (item, above) = next;
            PdfPage? page = item.Page;
            PdfArray? place = null;
            bool gone = false;
            if (page is null)
            {
                // By name, or the array itself where its page is none of the document: that page was removed.
                var given = item.Dict.Get("Dest") ?? (item.Dict.GetDict("A") is { } action && action.GetName("S") == "GoTo" ? action.Get("D") : null);
                place = given as PdfArray ?? PlaceNamed(given);
                page = PageOf(place?[0]);
                gone = page is null && place is not null;
            }
            int at = read.All.Count;
            read.All.Add(new(item, above, page, gone, Says(item, page is not null, read), page is null ? [] : View(place ?? (item.Dict.Get("Dest") ?? item.Dict.GetDict("A")?.Get("D")) as PdfArray)));
            if (page is not null)
            {
                if (!read.Of.TryGetValue(page, out var those)) read.Of[page] = those = [];
                those.Add(at);
            }
            for (int i = item.Children.Count - 1; i >= 0; i--) open.Push((item.Children[i], at));
        }
        if (AsOpened) _bookmarksOnce = read;
        return read;
    }

    /// <summary>
    /// The entries of a bookmark that come: its title and its look. Of the actions only those that open an address or another file; no scripts. Each only as
    /// what the format has there, which is small: one value of a file can be named by all of its bookmarks, and must not be copied for each.
    /// </summary>
    private static PdfDictionary Says(PdfOutlineItem item, bool hasPage, BookmarkList read)
    {
        var from = item.Dict;
        var says = new PdfDictionary { ["Title"] = Text(from["Title"]) ?? PdfString.FromText("") };
        if (Few(from["C"]) is { } colour) says["C"] = colour;
        if (from.Get("F") is PdfNumber look) says["F"] = look;
        if (hasPage || from.GetDict("A") is not { } action || action.GetName("S") is not ("URI" or "GoToR")) return says;
        says["A"] = Once(from["A"]!, _ =>
        {
            var does = new PdfDictionary();
            foreach (string key in new[] { "S", "URI", "F", "D", "NewWindow" })
                if ((key == "F" && action.Get(key) is PdfDictionary file ? Once(action[key]!, _ => File(file)) : Text(action[key]) ?? Few(action[key])) is { } said) does[key] = said;
            return does;
        })!;
        return says;

        // What is an object of its own is one in the target too, however many bookmarks name it.
        PdfObject? Once(PdfObject value, Func<PdfObject, PdfObject?> make)
        {
            var held = value.Resolve();
            if (value is not PdfRef) return make(held);
            return read.Shared.TryGetValue(held, out var known) ? known : read.Shared[held] = make(held) is { } made ? new PdfRef(made) : null;
        }

        PdfDictionary File(PdfDictionary file)
        {
            var named = new PdfDictionary();
            foreach (string key in new[] { "Type", "FS", "F", "UF", "Desc" }) if ((Text(file[key]) ?? PlainCopy.Few(file[key])) is { } said) named[key] = said;
            return named;
        }

        PdfObject? Text(PdfObject? value) => value?.Resolve() is not PdfString text ? null
            : text.Bytes.Length <= (value is PdfRef ? PlainCopy.ShortText : PlainCopy.LongestText) ? PlainCopy.Of(text) : Once(value as PdfRef ?? new PdfRef(text), _ => PlainCopy.Of(text));

        // A number, a name, or a short list of them: a colour, or a place in another file.
        PdfObject? Few(PdfObject? value) => value?.Resolve() is not PdfArray list ? PlainCopy.Few(value) : Once(value, _ =>
        {
            var items = list.Items.Take(9).Select(PlainCopy.Few).OfType<PdfObject>().ToList();
            return list.Count <= 8 && items.Count == list.Count ? new PdfArray(items) : null;
        });
    }

    /// <summary>How a place shows its page, without the page: a kind of view and at most four numbers.</summary>
    private static List<PdfObject> View(PdfArray? place)
    {
        var view = new List<PdfObject>();
        for (int i = 1; i < Math.Min(place?.Count ?? 0, 6); i++) view.Add(place![i] is PdfNumber or PdfName { Value.Length: <= PlainCopy.ShortText } ? place[i] : PdfNull.Instance);
        if (view.Count == 0) view.Add(new PdfName("Fit"));
        return view;
    }

    private sealed partial class Importer
    {
        /// <summary>What came of the source as a whole into a row of pages of the target. One for each time that a page is listed, which is once in a sound file.</summary>
        private sealed class Part
        {
            public readonly Dictionary<PdfOutlineItem, PdfOutlineItem> Bookmarks = [];
            public readonly TagsBrought Tags = new();
        }
        private readonly Dictionary<int, Part> _parts = [];
        private readonly HashSet<PdfDictionary> _pagesOfPart = new(ReferenceEqualityComparer.Instance);
        private PdfOutlineItem? _heading;
        private PdfPage? _lastPage;

        /// <summary>Brings what belongs to the source as a whole and describes the pages that have just come. Called once the pages are in the target.</summary>
        /// <param name="from">The pages of the source.</param>
        /// <param name="start">The index of the first of them there.</param>
        /// <param name="added">Their copies, the last pages of the target.</param>
        /// <param name="what">What was read of the source.</param>
        /// <param name="options">What is wanted.</param>
        public void BringWhatDescribes(List<PdfPage> from, int start, List<PdfPage> added, Describing what, PdfImportOptions options)
        {
            if (added.Count == 0) return;
            if (what.Unread)
                _target._log.Note(PdfWarningKind.ObjectUnreadable, PdfWarningLog.Say($"The bookmarks or the page labels of the document that page {_target._pages.Count - added.Count + 1} of this one was imported from were left behind: reading them unpacks more than MaxDecodedSize allows."));
            // Pages that come one call after the other go on with the same part. Once something else came between them, a new part begins.
            int before = _target._pages.Count - added.Count;
            if (options.BookmarkTitle is not null || before == 0 || !ReferenceEquals(_target._pages[before - 1], _lastPage))
            {
                _parts.Clear();
                _pagesOfPart.Clear();
                _heading = null;
            }
            _lastPage = added[^1];

            if (what.Files is { } files) BringAttachedFiles(files);

            // A page that comes once more begins a new part, so that what describes it stays in the order of the pages.
            if (from.Exists(page => _pagesOfPart.Contains(page.Dict))) { _parts.Clear(); _pagesOfPart.Clear(); }
            // A damaged file can list one page twice: each time is a part of its own.
            var times = new SortedDictionary<int, Dictionary<PdfPage, PdfPage>>();
            var met = new Dictionary<PdfDictionary, int>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < from.Count; i++)
            {
                _pagesOfPart.Add(from[i].Dict);
                int time = met.GetValueOrDefault(from[i].Dict);
                met[from[i].Dict] = time + 1;
                if (!times.TryGetValue(time, out var those)) times[time] = those = [];
                those[from[i]] = added[i];
            }
            Part PartOf(int time) => _parts.TryGetValue(time, out var part) ? part : _parts[time] = new Part();

            for (int i = 0; i < added.Count; i++)
                (added[i].DrawnWithoutTag, added[i].PictureWithoutWords, added[i].FieldWithoutWords) = (from[i].DrawnWithoutTag, from[i].PictureWithoutWords, from[i].FieldWithoutWords);
            if (what.Tags is { } tags)
            {
                // Who has copied each page: the first copies of all pages are of one, the second ones of another.
                var makers = new Dictionary<PdfPage, Importer>();
                var later = new Dictionary<PdfDictionary, int>(ReferenceEqualityComparer.Instance);
                for (int i = from.Count - 1; i >= 0; i--)
                {
                    int copy = _copiesMade[from[i].Dict] - (later[from[i].Dict] = later.GetValueOrDefault(from[i].Dict) + 1);
                    makers[added[i]] = copy == 0 ? this : _later[copy - 1];
                }
                foreach (var (time, pages) in times) BringTags(tags, PartOf(time).Tags, makers, pages, whole: pages.Count == _source._pages.Count && _source._removedPages.Count == 0);
            }
            _target.TellOfPagesWithoutTags(added);
            _target.BringPageLabels(start, what.Labels, added);
            if (options.BookmarkTitle is { } title)
                _heading = PdfOutline.Add(_target.OutlineAsItIs.Items, _target, title, added[0], 0);
            if (what.Bookmarks is { All.Count: > 0 } bookmarks)
                foreach (var (time, pages) in times) BringBookmarks(bookmarks, PartOf(time), pages, whole: pages.Count == _source._pages.Count);
        }

        // For the target, what stands for something that many bookmarks name.
        private readonly Dictionary<PdfRef, PdfRef> _saidOnce = new(ReferenceEqualityComparer.Instance);

        private PdfDictionary CopyOf(PdfDictionary says)
        {
            var copy = new PdfDictionary();
            foreach (var (key, value) in says.Entries) copy[key] = Copied(value);
            return copy;

            PdfObject Copied(PdfObject value) => value switch
            {
                PdfDictionary held => CopyOf(held),
                PdfArray list => new PdfArray(list.Items),
                PdfString text => PlainCopy.Of(text),
                PdfRef one => _saidOnce.TryGetValue(one, out var known) ? known : _saidOnce[one] = new PdfRef(Copied(one.Value!)),
                _ => value,
            };
        }

        /// <summary>
        /// The bookmarks that lead to the pages. One whose page does not come stays behind with its title, which describes that page, and what is beneath it
        /// moves up, as when a page is removed. A heading without a page comes with the first bookmark beneath it, and all of them when the whole document comes.
        /// </summary>
        private void BringBookmarks(BookmarkList read, Part part, Dictionary<PdfPage, PdfPage> pages, bool whole)
        {
            var come = new SortedSet<int>();
            if (whole) for (int i = 0; i < read.All.Count; i++) { if (read.All[i] is { Gone: false } one && (one.Page is null || pages.ContainsKey(one.Page))) come.Add(i); }
            else
                foreach (var page in pages.Keys)
                    foreach (int i in read.Of.GetValueOrDefault(page) ?? [])
                        for (int at = i; at >= 0; at = read.All[at].Above)
                            if (at == i || read.All[at] is { Page: null, Gone: false }) { if (!come.Add(at)) break; }
            if (come.Count == 0) return;

            var outline = _target.OutlineAsItIs;
            foreach (int i in come)
            {
                var (item, above, page, _, says, view) = read.All[i];
                if (part.Bookmarks.ContainsKey(item)) continue;
                if (outline.Total >= _target.OutlineLimit)
                {
                    _target._log.Note(PdfWarningKind.OutlineItemSkipped, PdfWarningLog.Say($"A document can have {_target.OutlineLimit:N0} bookmarks. The rest of those that came with imported pages were left out."));
                    return;
                }
                PdfOutlineItem? holder = null;
                for (int at = above; holder is null && at >= 0; at = read.All[at].Above) part.Bookmarks.TryGetValue(read.All[at].Item, out holder);
                holder ??= _heading;
                // One level more than the source has, beneath the heading: the deepest go beside the ones above them.
                int level = 1;
                for (var up = holder; up is not null; up = up.Above as PdfOutlineItem) level++;
                if (level > PdfOutline.MaxDepth) holder = holder!.Above as PdfOutlineItem;

                var entries = CopyOf(says);
                if (page is not null) entries["Dest"] = new PdfArray([pages[page].RefAsItIs, .. view]);
                var copy = new PdfOutlineItem(_target, entries, null) { Open = item.Open, NoCount = item.NoCount };
                if (page is not null && item.OwnPage is not null) (copy.OwnPage, copy.OwnTop) = (pages[page], item.OwnTop);
                (holder?.Children ?? outline.Items).Add(copy);
                part.Bookmarks[item] = copy;
            }
        }
    }

    /// <summary>The bookmarks for the library itself: no mark is left that the program may hold them.</summary>
    private PdfOutline OutlineAsItIs => (_outline ??= new PdfOutline(this)).Fresh();
}

/// <summary>Copies of what is small in every sound file. What may be large and is named from many places is copied by who knows of them, once.</summary>
internal static class PlainCopy
{
    /// <summary>The longest text, in bytes, that is copied for each that holds it, and the longest for each that only names it.</summary>
    public const int LongestText = 2000, ShortText = 100;
    /// <summary>The longest name: the format allows 127 bytes.</summary>
    public const int LongestName = 255;

    public static PdfString Of(PdfString text) => new((byte[])text.Bytes.Clone(), text.Hex);

    /// <summary>The value itself, where it is a number, a name or one of the fixed words. Null for anything else.</summary>
    public static PdfObject? Scalar(PdfObject? value) => value is PdfNumber or PdfBool or PdfNull or PdfName { Value.Length: <= LongestName } ? value : null;

    /// <summary>That value as each holder can have it. A name that is only named, and longer than what names it by far, is none that a sound file has.</summary>
    public static PdfObject? Few(PdfObject? value) => Scalar(value?.Resolve()) is { } one && !(value is PdfRef && one is PdfName { Value.Length: > ShortText }) ? one : null;
}

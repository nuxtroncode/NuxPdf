using System.Collections.Frozen;
using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    /// <summary>For a file that was tagged when it was opened: the tags of the pages that came since. A save puts them beside those of the file.</summary>
    private PdfStructureTree? _joinedTags;
    /// <summary>The program asked for the tags of this document, so what it draws on a page may get one of its own.</summary>
    private bool _structureAsked;
    private TagList? _tagsOnce;
    /// <summary>Goes up when a tag that NuxPdf makes or brings gets something or loses it, and what was read of them for an import, and when.</summary>
    internal int TagChanges;
    private int _tagsReadAt;
    // Pages without tags came, the first of them; and a warning said that some pages have none.
    private PdfPage? _cameWithoutTags;
    private bool _toldOfTags;

    internal PdfStructureTree? JoinedTags => _joinedTags;

    /// <summary>The document is saved with tags.</summary>
    private bool HasTags => _structure is not null && !TagsUnwanted || HasForeignStructure;

    /// <summary>
    /// Whether what is on a page has tags or is marked as decoration, as far as NuxPdf knows. A document that is tagged itself is taken at its word, and so is
    /// a file. In one that only has the tags of its parts, a page that the program drew on without tags has none.
    /// </summary>
    private bool HasTagsFor(PdfPage page) => page.CameWithTheFile ? HasForeignStructure && CatalogAsItIs.GetDict("MarkInfo")?.Get("Marked") is PdfBool { Value: true }
        : page.Imported ? page.TagsCame : HasForeignStructure || _structure is { OnlyParts: false } && !TagsUnwanted || !page.DrawnWithoutTag;

    /// <summary>Whether that is so of each page.</summary>
    internal bool AllHaveTags() => _pages.TrueForAll(HasTagsFor);

    /// <summary>Warns, once, when pages came and some have tags and others have none. Called for the pages that have just come, and by a save for all.</summary>
    private void TellOfPagesWithoutTags(List<PdfPage>? added = null)
    {
        if (added is not null && _cameWithoutTags is null) _cameWithoutTags = added.Find(page => !page.TagsCame);
        if (_toldOfTags || _importers.Count == 0 || !HasTags) return;
        var without = added is null ? _pages.Find(page => !HasTagsFor(page))
            : _cameWithoutTags ?? (_pages[0] is { CameWithTheFile: true } first && !HasForeignStructure ? first : null);
        // It can have been removed again.
        if (without is null || PlaceOf(without) is not (>= 0 and var at)) return;
        _toldOfTags = true;
        _log.Note(PdfWarningKind.TagsIncomplete, PdfWarningLog.Say($"Page {at + 1} has no tags for screen readers, or came from a document that does not say that all of its content has them, and other pages of this document have tags. ")
            + "Somebody who has the file read aloud may not be told what is on that page. Tag every part before you merge them.");
    }

    /// <summary>What is drawn on the page is decoration to the tags that it came with, as on a page of a file that is tagged.</summary>
    internal bool StampsAreDecoration(PdfPage page) => HasForeignStructure || page.TagsCame && !_structureAsked;

    /// <summary>The tags of a source as they are for an import: read once, from the top down and without a method that calls itself.</summary>
    private sealed class TagList
    {
        // More than any real file has. One with more is imported without its tags, as a part of a tree says less than none.
        public const int MostTags = 1_000_000, MostEntries = 5_000_000;

        /// <summary>A tag: the dictionary that the file has for it, or the element that was made here.</summary>
        public sealed class Tag
        {
            public required object Key;
            public Tag? Above;
            public int Order, Depth;
            /// <summary>It holds something that is on a page, itself or in a tag beneath it.</summary>
            public bool Holds => Under > 0;
            /// <summary>How many things on pages it holds, itself and in the tags beneath it: in the document, and on the pages of this call.</summary>
            public int Under, Now, CountedBy;
            public List<Tag>? Bare;
            /// <summary>The call that takes it along, by its number.</summary>
            public int TakenBy;
        }

        /// <summary>What a tag holds of a page: marked content by its number, an annotation, or a drawing or a part of one.</summary>
        public readonly record struct Held(Tag Of, int Order, int Mcid, PdfObject? What, bool Annotation);

        public readonly Dictionary<PdfDictionary, List<Held>> ByPage = new(ReferenceEqualityComparer.Instance);
        private readonly List<Tag> _all = [];
        public PdfDictionary? Root, Roles, Classes;
        /// <summary>The attached files that tags name, such as the formula that a picture of it stands for (/AF).</summary>
        public readonly List<PdfObject> Files = [];
        private readonly HashSet<PdfObject> _files = new(ReferenceEqualityComparer.Instance);
        /// <summary>Why the tags stay behind, or null.</summary>
        public string? Why;
        private int _tags, _entries, _order;
        /// <summary>How many things on pages the tags hold.</summary>
        public int Total;
        private Dictionary<string, Tag>? _named;
        /// <summary>How many calls took tags along.</summary>
        public int Calls;

        /// <summary>Takes one more entry of a tree. False when there are too many.</summary>
        private bool Count() => Why is null && (++_entries <= MostEntries || Stop(PdfWarningLog.Say($"has more than {MostEntries:N0} entries")));
        private bool Stop(string why) { Why ??= why; return false; }

        private Tag? Add(object key, Tag? above)
        {
            if (++_tags > MostTags) { Stop(PdfWarningLog.Say($"has more than {MostTags:N0} tags")); return null; }
            var tag = new Tag { Key = key, Above = above, Order = ++_order, Depth = (above?.Depth ?? 0) + 1 };
            // One level is for the tag that holds all parts.
            if (tag.Depth >= PdfStructureElement.MaxDepth) { Stop(PdfWarningLog.Say($"is nested more than {PdfStructureElement.MaxDepth - 1} levels deep")); return null; }
            _all.Add(tag);
            return tag;
        }

        private void Hold(PdfDictionary? page, Tag tag, int mcid, PdfObject? what = null, bool annotation = false)
        {
            if (page is null) return;
            if (!ByPage.TryGetValue(page, out var those)) ByPage[page] = those = [];
            those.Add(new(tag, ++_order, mcid, what, annotation));
            tag.Under++;
            Total++;
        }

        private void Name(PdfObject? files)
        {
            // Many tags can name one list.
            if (files is null || files.Resolve() is not { } held || !_files.Add(held)) return;
            foreach (var file in held is PdfArray list ? list.Items : [files])
            {
                if (!Count()) return;
                if (file.Resolve() is PdfDictionary && (ReferenceEquals(file, files) || _files.Add(file.Resolve()))) Files.Add(file);
            }
        }

        /// <summary>Reads all that the tags say, for a source in strict mode: it refuses what is damaged here and not when half of the pages have come.</summary>
        public void ReadAll()
        {
            var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
            var open = new Stack<PdfObject>();
            if (Roles is not null) open.Push(Roles);
            if (Classes is not null) open.Push(Classes);
            foreach (var tag in _all)
                if ((tag.Key as PdfDictionary ?? (tag.Key as PdfStructureElement)?.More) is { } says)
                    foreach (var (key, value) in says.Entries) if (key is not ("P" or "K" or "Pg" or "AF" or "Ref")) open.Push(value);
            while (open.TryPop(out var next) && Count())
            {
                var held = next.Resolve();
                if (held is PdfArray or PdfDictionary && !seen.Add(held)) continue;
                if (held is PdfArray list) foreach (var item in list.Items) open.Push(item);
                else if (held is PdfDictionary dict) foreach (var value in dict.Entries.Values) open.Push(value);
            }
        }

        /// <summary>The tree of a file. Each tag and each list is gone through once, where it is met first: a damaged one can lead back to itself.</summary>
        public void Read(PdfDictionary root)
        {
            Root = root;
            Roles = root.GetDict("RoleMap");
            Classes = root.GetDict("ClassMap");
            var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance) { root };
            var open = new Stack<(PdfObject Item, Tag? In, PdfDictionary? Page)>();
            void Beneath(PdfObject? kids, Tag? tag, PdfDictionary? page)
            {
                if (kids?.Resolve() is not PdfArray list) { if (kids is not null) open.Push((kids, tag, page)); return; }
                if (!seen.Add(list)) return;
                for (int i = list.Count - 1; i >= 0 && Count(); i--) open.Push((list.Items[i], tag, page));
            }
            Beneath(root["K"], null, null);
            while (Why is null && open.TryPop(out var next))
            {
                if (!Count()) break;
                var (item, tag, page) = next;
                var value = item.Resolve();
                if (value is PdfNumber { IsInteger: true, Value: >= 0 and < int.MaxValue } mcid && tag is not null) { Hold(page, tag, mcid.AsInt); continue; }
                if (value is not PdfDictionary dict) continue;
                if (dict.GetName("Type") is "MCR" or "OBJR" && !dict.ContainsKey("S"))
                {
                    if (tag is null) continue;
                    var on = dict.GetDict("Pg") ?? page;
                    if (dict["Obj"] is { } held) Hold(on, tag, -1, held, held.Resolve() is PdfDictionary);
                    else if (dict.Get("MCID") is PdfNumber { IsInteger: true, Value: >= 0 and < int.MaxValue } number) Hold(on, tag, number.AsInt, dict.Get("Stm") is PdfStream ? dict["Stm"] : null);
                    continue;
                }
                if (dict.GetName("S") is null || !seen.Add(dict)) continue;
                if (Add(dict, tag) is not { } made) break;
                Name(dict["AF"]);
                Beneath(dict["K"], made, dict.GetDict("Pg") ?? page);
            }
        }

        /// <summary>The tree of a document that was made here, or of pages that came with their tags.</summary>
        public void Read(PdfStructureTree tree)
        {
            var open = new Stack<(object Item, Tag? In)>();
            // The first element of a document that has nothing but parts is not one of a part: it would be one more in each merge.
            if (tree.OnlyParts) for (int i = tree.Root.Kids.Count - 1; i >= 0; i--) open.Push((tree.Root.Kids[i], null));
            else open.Push((tree.Root, null));
            while (Why is null && open.TryPop(out var next))
            {
                if (!Count()) break;
                switch (next.Item)
                {
                    case PdfStructureElement element:
                        if (Add(element, next.In) is not { } made) break;
                        Name(element.More?["AF"]);
                        for (int i = element.Kids.Count - 1; i >= 0; i--) open.Push((element.Kids[i], made));
                        break;
                    case PdfStructureElement.Content content: Hold(content.Page.Dict, next.In!, content.Mcid); break;
                    case PdfStructureElement.Annotation annotation: Hold(annotation.Page.Dict, next.In!, -1, annotation.Annot, true); break;
                    case PdfStructureElement.Drawing drawing: Hold(drawing.Page.Dict, next.In!, drawing.Mcid, drawing.What); break;
                }
            }
        }

        /// <summary>Notes with each tag the tags right beneath it that hold nothing, such as empty cells: they come with it.</summary>
        public void Finish()
        {
            // Each comes after the one it is in.
            for (int i = _all.Count - 1; i >= 0; i--) if (_all[i].Above is { } holder) holder.Under += _all[i].Under;
            foreach (var tag in _all) if (!tag.Holds && tag.Above is { } above) (above.Bare ??= []).Add(tag);
        }

        /// <summary>The first tag with an identifier, or null.</summary>
        public Tag? Named(string id)
        {
            if (_named is null)
            {
                _named = new(StringComparer.Ordinal);
                foreach (var tag in _all)
                    if (tag.Key is PdfStructureElement { Id: { } own }) _named.TryAdd(own, tag);
                    else if (tag.Key is PdfDictionary dict && Importer.IdIn(dict["ID"]) is { } name) _named.TryAdd(name, tag);
            }
            return _named.GetValueOrDefault(id);
        }

        /// <summary>
        /// How long the list is that the file itself has for the marks of a page, or 0. One that several pages of a damaged file name is that of the first,
        /// so all of them together are no longer than what the file holds.
        /// </summary>
        public int LengthOfList(PdfDictionary page)
        {
            try
            {
                if (_lists is null)
                {
                    _lists = [];
                    foreach (var (key, list) in PdfStructureTree.Entries(Root?.GetDict("ParentTree"), "Nums")) if (key is PdfNumber { IsInteger: true, Value: >= 0 and < int.MaxValue } number) _lists.TryAdd(number.AsInt, list);
                }
                return page.Get("StructParents") is PdfNumber { IsInteger: true, Value: >= 0 and < int.MaxValue } own && _lists.GetValueOrDefault(own.AsInt)?.Resolve() is PdfArray held
                    && (_listOf.TryAdd(held, page) || ReferenceEquals(_listOf[held], page)) ? held.Count : 0;
            }
            // It unpacks to more than is allowed. The pages are coming, so this does not stop them.
            catch (PdfFormatException) { return 0; }
        }
        private Dictionary<int, PdfObject>? _lists;
        private readonly Dictionary<PdfArray, PdfDictionary> _listOf = new(ReferenceEqualityComparer.Instance);

        /// <summary>All identifiers of the tags.</summary>
        public List<string> Ids() { Named(""); return [.. _named!.Keys]; }

        /// <summary>Counts for each tag how much of what it holds is on these pages. Returns whether everything that the tags hold is.</summary>
        public bool CountOn(IEnumerable<PdfPage> pages)
        {
            var there = pages.Select(page => ByPage.GetValueOrDefault(page.Dict)).OfType<List<Held>>().ToList();
            if (there.Sum(those => (long)those.Count) == Total) return true;
            var counted = new List<Tag>();
            foreach (var those in there)
                foreach (var one in those)
                {
                    for (var up = one.Of; up is not null && up.CountedBy != Calls; up = up.Above) { (up.CountedBy, up.Now) = (Calls, 0); counted.Add(up); }
                    one.Of.Now++;
                }
            counted.Sort((a, b) => b.Order.CompareTo(a.Order));
            foreach (var tag in counted) if (tag.Above is { } above) above.Now += tag.Now;
            return false;
        }
    }

    private TagList? ReadTags()
    {
        // A document that was made here can be split a page a call, as a file can.
        bool stays = AsOpened || _structure is not null && !TagsUnwanted;
        if (stays && _tagsOnce is { } known && _tagsReadAt == TagChanges) return known;
        _tagsOnce = null;
        var read = new TagList();
        if (_structure is { } own && !TagsUnwanted) read.Read(own);
        else if (HasForeignStructure && CatalogAsItIs.GetDict("StructTreeRoot") is { } root)
        {
            read.Read(root);
            if (_joinedTags is { } joined) read.Read(joined);
        }
        else return null;
        if (_log.Strict && read.Why is null) read.ReadAll();
        read.Finish();
        if (_log.Strict && read.Why is { } why)
            throw PdfFormatException.Refusal($"The tags for screen readers of the document cannot come along: their tree {why}. The document was opened with PdfOpenOptions.Strict. Open it without, and its pages come without their tags.", null);
        if (stays) (_tagsOnce, _tagsReadAt) = (read, TagChanges);
        return read;
    }

    /// <summary>The tags of one part that have come so far: what stands for each in the target, and what was renamed.</summary>
    private sealed class TagsBrought
    {
        public readonly Dictionary<object, PdfStructureElement> Of = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<string, string> Roles = new(StringComparer.Ordinal), Classes = new(StringComparer.Ordinal), Ids = new(StringComparer.Ordinal);
        public readonly Dictionary<PdfObject, PdfRef?> Shared = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<PdfDictionary, PdfRef> Namespaces = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<PdfDictionary, PdfRef> RolesOfNamespaces = new(ReferenceEqualityComparer.Instance);
        /// <summary>All pages of the source come in this call, with all that its tags hold.</summary>
        public bool Everything;
        /// <summary>What was read of the source for this call.</summary>
        public TagList Read = null!;
        public AttributeCopies? WithWords, WithoutWords;
        /// <summary>The names that were given for an identifier which no tag has had so far.</summary>
        public readonly HashSet<string> IdsUsed = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// The attributes of the tags of one part, copied. What is an object of its own in the source is one in the target too, and is copied once: values that name
    /// one another again and again would otherwise make gigabytes of a small file. So all copies together are no larger than what the source has.
    /// </summary>
    /// <param name="words">Whether texts come. Without them an attribute that has one stays behind, such as the summary of a table.</param>
    /// <param name="header">What a cell names as its header becomes this, or nothing.</param>
    /// <param name="space">The copy of a namespace.</param>
    private sealed class AttributeCopies(bool words, Func<string, string?> header, Func<PdfDictionary, PdfRef> space)
    {
        private const int MostLevels = 8;
        private readonly Dictionary<PdfObject, PdfObject?> _sets = new(ReferenceEqualityComparer.Instance), _values = new(ReferenceEqualityComparer.Instance), _headers = new(ReferenceEqualityComparer.Instance);

        /// <summary>One set of attributes, or a list of them, each of which can have its revision after it.</summary>
        public PdfObject? Attributes(PdfObject? value) => value?.Resolve() is not (PdfDictionary or PdfArray) ? null : Once(value, _sets, held =>
        {
            if (held is PdfDictionary one) return Set(one);
            if (held is not PdfArray list) return null;
            var sets = new PdfArray();
            foreach (var item in list.Items)
                if (item.Resolve() is PdfNumber revision) { if (sets.Count > 0) sets.Add(revision); }
                else if (item.Resolve() is PdfDictionary && Once(item, _sets, set => Set((PdfDictionary)set)) is { } set) sets.Add(set);
            return sets.Count > 0 ? sets : null;
        });

        private PdfDictionary? Set(PdfDictionary from)
        {
            // Texts of the program that made the file, each with its name.
            if (!words && from.GetName("O") == "UserProperties") return null;
            var set = new PdfDictionary();
            foreach (var (key, value) in from.Entries)
                if ((key == "Headers" ? Once(value, _headers, Headers) : key == "NS" && value.Resolve() is PdfDictionary named ? space(named) : Value(value, 0)) is { } kept) set[key] = kept;
            return set.Entries.Count > 0 ? set : null;
        }

        private PdfArray? Headers(PdfObject held)
        {
            var kept = new PdfArray((held is PdfArray list ? list.Items : [held])
                .Select(id => Importer.IdIn(id) is { } text && header(text) is { } name ? PdfString.FromText(name) : null).OfType<PdfObject>());
            return kept.Count > 0 ? kept : null;
        }

        private PdfObject? Value(PdfObject value, int level) => level > MostLevels ? null : Once(value, _values, held =>
        {
            switch (held)
            {
                case PdfString text: return words ? PlainCopy.Of(text) : null;
                case PdfArray list:
                    var items = new PdfArray();
                    foreach (var item in list.Items) { if (Value(item, level + 1) is not { } one) return null; items.Add(one); }
                    return items;
                case PdfDictionary dict:
                    var entries = new PdfDictionary();
                    foreach (var (key, entry) in dict.Entries) { if (Value(entry, level + 1) is not { } one) return null; entries[key] = one; }
                    return entries;
                default: return null;
            }
        });

        private static PdfObject? Once(PdfObject value, Dictionary<PdfObject, PdfObject?> known, Func<PdfObject, PdfObject?> make)
        {
            var held = value.Resolve();
            if (PlainCopy.Scalar(held) is not null) return PlainCopy.Few(value);
            if (value is not PdfRef) return make(held);
            if (!known.TryGetValue(held, out var copy)) known[held] = copy = make(held) is { } made ? new PdfRef(made) : null;
            return copy;
        }
    }

    // What a list of the marks of a page is longer than they are many. The tags of a document that numbers its marks through all of its pages have such lists.
    // Beyond this bound such a list comes only where the source has it as well, so that a small file does not become a large one.
    private const int MostEmptyMarks = 4_000_000;
    private int _emptyMarks;

    private sealed partial class Importer
    {
        private bool _toldOfTags;

        /// <summary>The copy of an attached file that a tag names, where it came: with the others of the document, or with a page that has it too.</summary>
        private PdfRef? FileBrought(PdfObject file) => _filesBrought.GetValueOrDefault(file.Resolve()) ?? (file is PdfRef named && _map.ContainsKey(named) ? PlaceOf(named) as PdfRef : null);

        /// <summary>
        /// The tags of the pages that came: each tag that holds something on one of them, and those above it. Of a table that goes over two pages the
        /// rows of the page come, in a table. The marks in the content stay as they are, as their numbers count for each page alone.
        /// </summary>
        private void BringTags(TagList read, TagsBrought part, Dictionary<PdfPage, Importer> makers, Dictionary<PdfPage, PdfPage> pages, bool whole)
        {
            if (read.Why is { } why)
            {
                if (!_toldOfTags)
                    _target._log.Note(PdfWarningKind.TagsIncomplete, PdfWarningLog.Say($"The tags for screen readers of the document that page {pages.Values.Min(_target.PlaceOf) + 1} was imported from were left behind: their tree {why}."));
                _toldOfTags = _target._toldOfTags = true;
                return;
            }

            int call = ++read.Calls;
            bool all = read.CountOn(pages.Keys);
            part.Everything = all && whole;
            // What a page has of a tag, and the copy of the annotation or the drawing that it is.
            var held = new List<(TagList.Held One, PdfPage To, PdfRef? What)>();
            PdfPage? cut = null;
            foreach (var (from, to) in pages)
            {
                to.TagsCame = _source.HasTagsFor(from);
                if (!read.ByPage.TryGetValue(from.Dict, out var those)) continue;
                var numbers = new HashSet<int>();
                int highest = _target.HighestMark(read, from.Dict, those);
                Dictionary<PdfObject, PdfRef>? annotations = null;
                foreach (var one in those)
                    if (one.What is null) { if (one.Mcid > highest) { to.TagsCame = false; cut ??= to; } else if (numbers.Add(one.Mcid)) held.Add((one, to, null)); }
                    // A tag can name an annotation that its page does not list, as an editor leaves it behind: that is none.
                    else if (one.Annotation) { if ((annotations ??= AnnotationsOf(from, to)).TryGetValue(one.What.Resolve(), out var copy)) held.Add((one, to, copy)); }
                    else if (one.What is PdfRef drawing && makers[to].PlaceOf(drawing) is PdfRef { Value: PdfStream } place && one.Mcid < 1_000_000) held.Add((one, to, place));
            }
            if (cut is not null)
            {
                if (!_toldOfTags)
                    _target._log.Note(PdfWarningKind.TagsIncomplete, PdfWarningLog.Say($"Some tags for screen readers were left behind, those of page {_target.PlaceOf(cut) + 1} first. The marks on that page have numbers that are far higher than the page has marks, and the list of the tags of a page is as long as its highest number. ")
                        + PdfWarningLog.Say($"NuxPdf fills up such lists with at most {MostEmptyMarks:N0} empty places in one document, except where the imported file has them itself."));
                _toldOfTags = _target._toldOfTags = true;
            }
            if (held.Count == 0)
            {
                // All on them is decoration, and a document of such pages is tagged all the same.
                if (!_target.HasForeignStructure && pages.Values.Any(page => page.TagsCame)) _target.TreeForParts();
                return;
            }

            // The tags that come for the first time, those above them first, and then all in the order in which they are read.
            var tags = new List<TagList.Tag>();
            bool Take(TagList.Tag tag)
            {
                if (tag.TakenBy == call) return false;
                tag.TakenBy = call;
                tags.Add(tag);
                return true;
            }
            var bare = new Stack<TagList.Tag>();
            foreach (var (one, _, _) in held)
                for (var up = one.Of; up is not null && up.TakenBy != call && !part.Of.ContainsKey(up.Key) && Take(up); up = up.Above)
                    foreach (var beneath in up.Bare ?? []) bare.Push(beneath);
            while (bare.TryPop(out var tag))
            {
                // The words of one that holds nothing can be about a page that does not come.
                if (!part.Everything && HasWords(tag.Key) || !Take(tag)) continue;
                foreach (var beneath in tag.Bare ?? []) bare.Push(beneath);
            }

            var tree = _target.TreeForParts();
            _target.TagChanges++;
            part.Read = read;
            part.WithWords ??= new(true, id => IdOfHeader(id, part, tree), space => Namespace(space, part, tree));
            part.WithoutWords ??= new(false, id => IdOfHeader(id, part, tree), space => Namespace(space, part, tree));
            // Sorted by their numbers alone, which is fast: the tags first in the row, and then what they hold.
            int[] orders = new int[tags.Count + held.Count], work = new int[orders.Length];
            for (int i = 0; i < work.Length; i++) (orders[i], work[i]) = (i < tags.Count ? tags[i].Order : held[i - tags.Count].One.Order, i);
            Array.Sort(orders, work);
            part.Of.EnsureCapacity(part.Of.Count + tags.Count);

            HashSet<PdfStructureElement>? silent = null;
            foreach (int at in work)
            {
                if (at < tags.Count)
                {
                    var tag = tags[at];
                    var copy = new PdfStructureElement(TypeOf(tag.Key, part, read, tree), tag.Above is { } above ? part.Of[above.Key] : tree.Root);
                    // One that holds nothing can be about any page.
                    bool words = part.Everything || tag.Holds && (all || tag.Now == tag.Under);
                    Describe(copy, tag.Key, part, read, tree, words);
                    if (!words && copy.Type is "Figure" or "Formula" && HasWords(tag.Key)) (silent ??= []).Add(copy);
                    if (tag.Above is null) copy.Language ??= _source.LanguageGuessed ? null : _source.Language;
                    copy.Attach();
                    part.Of[tag.Key] = copy;
                    continue;
                }
                var (one, to, what) = held[at - tags.Count];
                part.Of[one.Of.Key].Kids.Add(what is null ? new PdfStructureElement.Content(to, one.Mcid)
                    : one.Annotation ? new PdfStructureElement.Annotation(to, what) : new PdfStructureElement.Drawing(to, what, one.Mcid));
                if (silent?.Contains(part.Of[one.Of.Key]) == true) to.PictureWithoutWords = true;
                if (what is null) to.HighestMcidThatCame = Math.Max(to.HighestMcidThatCame, one.Mcid);
            }
        }

        private static bool HasWords(object tag) => tag switch
        {
            PdfStructureElement element => element.AltText is { Length: > 0 } || element.More?.Entries.Count > 0,
            PdfDictionary dict => dict.ContainsKey("Alt") || dict.ContainsKey("ActualText") || dict.ContainsKey("T") || dict.ContainsKey("E") || dict.ContainsKey("Phoneme"),
            _ => false,
        };

        /// <summary>The copies of the annotations of a page: its list was copied entry for entry.</summary>
        private static Dictionary<PdfObject, PdfRef> AnnotationsOf(PdfPage from, PdfPage to)
        {
            var found = new Dictionary<PdfObject, PdfRef>(ReferenceEqualityComparer.Instance);
            if (from.Dict.GetArray("Annots") is { } theirs && to.Dict.GetArray("Annots") is { } ours && theirs.Count == ours.Count)
                for (int i = 0; i < theirs.Count; i++) if (ours.Items[i] is PdfRef copy) found.TryAdd(theirs[i], copy);
            return found;
        }

        // ---- what a tag says ------------------------------------------------------------------------------

        // The types that ISO 32000-1, 14.8.4, defines. A file must not say that one of them is another, and one that does would change the tags of the other parts.
        private static readonly FrozenSet<string> Standard = ("Document Part Art Sect Div BlockQuote Caption TOC TOCI Index NonStruct Private P H H1 H2 H3 H4 H5 H6 L LI Lbl LBody "
            + "Table TR TH TD THead TBody TFoot Span Quote Note Reference BibEntry Code Link Annot Ruby RB RT RP Warichu WT WP Figure Formula Form").Split(' ').ToFrozenSet(StringComparer.Ordinal);

        private static string TypeOf(object tag, TagsBrought part, TagList read, PdfStructureTree tree)
        {
            string type = tag is PdfStructureElement element ? element.Type : ((PdfDictionary)tag).GetName("S")!;
            if (type.Length > PlainCopy.LongestName) return "NonStruct";
            // The role map is for the types of PDF 1.7: a namespace has its own.
            if ((tag as PdfDictionary ?? (tag as PdfStructureElement)?.More)?.GetDict("NS") is not null || read.Roles is not { } roles && !tree.Roles.ContainsKey(type)) return type;
            return Role(type, part, read, tree);
        }

        /// <summary>A type of the source as the target has it. One that both parts have, each for something else, gets another name in this one: Heading_2.</summary>
        private static string Role(string type, TagsBrought part, TagList read, PdfStructureTree tree)
        {
            if (part.Roles.TryGetValue(type, out var known)) return known;
            // Heading is a Title is an H1, each a type of the file.
            var chain = new List<string>();
            string at = type;
            while (chain.Count < 32 && !chain.Contains(at) && read.Roles?.GetName(at) is { Length: <= PlainCopy.LongestName } next && next != at) { chain.Add(at); at = next; }
            // One that leads round in a circle stands for nothing.
            string becomes = chain.Contains(at) ? "NonStruct" : part.Roles.GetValueOrDefault(at, at);
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                string name = chain[i];
                if (part.Roles.TryGetValue(name, out var before)) { becomes = before; continue; }
                if (Standard.Contains(name)) { part.Roles[name] = becomes; continue; }
                string free = name;
                for (int n = 2; tree.Roles.TryGetValue(free, out var other) && other != becomes; n++) free = name + "_" + n;
                tree.Roles[free] = becomes;
                part.Roles[name] = becomes = free;
            }
            return part.Roles[type] = becomes;
        }

        /// <summary>What a tag says of itself, for its copy. Its words come only where all that it holds does: otherwise they can tell of a page that stays behind.</summary>
        private void Describe(PdfStructureElement copy, object tag, TagsBrought part, TagList read, PdfStructureTree tree, bool words)
        {
            var from = tag as PdfDictionary;
            var copies = words ? part.WithWords! : part.WithoutWords!;
            if (tag is PdfStructureElement element)
            {
                (copy.AltText, copy.Language) = (words ? element.AltText : null, element.Language);
                if (element.Id is { } own) copy.Id = IdFor(own, part, tree, ofTag: true);
                copy.OwnAttributes = copies.Attributes(element.OwnAttributes) as PdfDictionary;
                from = element.More;
                if (from is null) return;
            }
            else
            {
                copy.Language = from!.Get("Lang") is PdfString { Bytes.Length: <= PlainCopy.ShortText } language ? language.ToText() : null;
                if (words && from.Get("Alt") is PdfString alt && alt.Bytes.Length <= (from["Alt"] is PdfRef ? PlainCopy.ShortText : LongText)) copy.AltText = alt.ToText();
                if (IdIn(from["ID"]) is { } id) copy.Id = IdFor(id, part, tree, ofTag: true);
            }
            PdfDictionary? more = null;
            foreach (var (key, value) in from.Entries)
            {
                // Each only as what the format has there.
                PdfObject? kept = key switch
                {
                    "Alt" when copy.AltText is null && words => Text(value, part),
                    "ActualText" or "E" or "T" or "Phoneme" when words => Text(value, part),
                    "R" => value.Resolve() as PdfNumber,
                    "PhoneticAlphabet" => value.Resolve() is PdfName alphabet ? PlainCopy.Scalar(alphabet) : null,
                    "A" when copy.OwnAttributes is null => copies.Attributes(value),
                    "C" => ClassesOf(value, part, read, tree),
                    "AF" => FilesOf(value, part),
                    "NS" => value.Resolve() is PdfDictionary space ? Namespace(space, part, tree) : null,
                    _ => null,
                };
                if (kept is null) continue;
                if (key == "A" && kept is PdfDictionary direct) copy.OwnAttributes = direct; else (more ??= new())[key] = kept;
            }
            copy.More = more;
        }

        private PdfObject? FilesOf(PdfObject value, TagsBrought part) => Once(value, part, held =>
            (held is PdfArray list ? list.Items : [value]).Select(FileBrought).OfType<PdfRef>().Distinct().ToArray() is { Length: > 0 } files ? new PdfArray(files) : null);

        // In bytes: the longest text that each tag has for itself, and the longest identifier.
        internal const int LongText = 1000, LongestId = 512;

        /// <summary>An identifier. One that is an object of its own can be named by each tag, so it has to be short.</summary>
        internal static string? IdIn(PdfObject? value) => value?.Resolve() is PdfString id && id.Bytes.Length <= (value is PdfRef ? PlainCopy.ShortText : LongestId) ? id.ToText() : null;

        /// <summary>A text. A long one, or one that is an object of its own, is one in the target too, however many tags name it.</summary>
        private static PdfObject? Text(PdfObject value, TagsBrought part)
        {
            if (value.Resolve() is not PdfString text) return null;
            if (text.Bytes.Length <= (value is PdfRef ? PlainCopy.ShortText : LongText)) return PlainCopy.Of(text);
            if (!part.Shared.TryGetValue(text, out var known)) part.Shared[text] = known = new PdfRef(PlainCopy.Of(text));
            return known;
        }

        /// <summary>What a list of the source becomes. For one that is an object of its own it is made once, and is one object in the target too.</summary>
        private static PdfObject? Once(PdfObject value, TagsBrought part, Func<PdfObject, PdfObject?> make)
        {
            var held = value.Resolve();
            if (value is not PdfRef || held is not PdfArray) return make(held);
            if (!part.Shared.TryGetValue(held, out var known)) part.Shared[held] = known = make(held) is { } made ? new PdfRef(made) : null;
            return known;
        }

        /// <summary>The identifier that a cell names as its header, as the target has it. Null where the header is on a page that does not come.</summary>
        private static string? IdOfHeader(string id, TagsBrought part, PdfStructureTree tree) =>
            part.Everything || part.Read.Named(id) is { } tag && (tag.TakenBy == part.Read.Calls || part.Of.ContainsKey(tag.Key)) ? IdFor(id, part, tree, ofTag: false) : null;

        /// <summary>An identifier that no other tag of the target has. Every document of NuxPdf with a footnote has a footnote-1.</summary>
        private static string IdFor(string id, TagsBrought part, PdfStructureTree tree, bool ofTag)
        {
            if (!part.Ids.TryGetValue(id, out var name))
            {
                name = tree.FreeId(id);
                part.Ids[id] = name;
            }
            // Two tags of a damaged file with one identifier: what names it means the first.
            return !ofTag || part.IdsUsed.Add(name) ? name : tree.FreeId(id);
        }

        /// <summary>The classes of a tag, each a set of attributes that the root has by its name.</summary>
        private static PdfObject? ClassesOf(PdfObject value, TagsBrought part, TagList read, PdfStructureTree tree) => Once(value, part, held =>
        {
            var names = held is PdfArray list ? list.Items.Take(100).Select(PlainCopy.Few).ToList() : [held];
            var kept = new PdfArray();
            foreach (var one in names)
            {
                if (one is PdfNumber && kept.Count > 0) { kept.Add(one); continue; }
                if (one is not PdfName { Value: { Length: <= PlainCopy.LongestName } name }) continue;
                if (!part.Classes.TryGetValue(name, out var called))
                {
                    if (read.Classes?[name] is not { } attributes || (part.Everything ? part.WithWords! : part.WithoutWords!).Attributes(attributes) is not { } copy) continue;
                    called = tree.AddClass(name, copy);
                    part.Classes[name] = called;
                }
                kept.Add(new PdfName(called));
            }
            return kept.Count switch { 0 => null, 1 => kept.Items[0], _ => kept };
        });

        private static PdfRef Namespace(PdfDictionary space, TagsBrought part, PdfStructureTree tree)
        {
            if (part.Namespaces.TryGetValue(space, out var known)) return known;
            string name = space.Get("NS") is PdfString { Bytes.Length: <= LongText } address ? address.ToText() : "";
            var roles = space.GetDict("RoleMapNS");
            if (roles is null && tree.PlainNamespaces.TryGetValue(name, out var same)) return part.Namespaces[space] = same;
            var copy = new PdfDictionary();
            var place = part.Namespaces[space] = new PdfRef(copy);
            tree.Namespaces.Add(place);
            copy.Set("Type", "Namespace");
            copy["NS"] = Text(space["NS"] ?? PdfNull.Instance, part) ?? PdfString.FromText("");
            if (roles is null) return tree.PlainNamespaces[name] = place;
            if (part.RolesOfNamespaces.TryGetValue(roles, out var there)) { copy["RoleMapNS"] = there; return place; }
            var mapped = new PdfDictionary();
            copy["RoleMapNS"] = part.RolesOfNamespaces[roles] = new PdfRef(mapped);
            foreach (var (type, role) in roles.Entries.Take(10_000))
                if (role.Resolve() is PdfName { Value.Length: <= PlainCopy.LongestName } to) mapped[type] = to;
                // A type of another namespace. One that has roles of its own is left: a chain of them can be as long as the file.
                else if (role.Resolve() is PdfArray { Count: 2 } pair && pair[0] is PdfName { Value.Length: <= PlainCopy.LongestName } its && pair[1] is PdfDictionary other && (ReferenceEquals(other, space) || !other.ContainsKey("RoleMapNS")))
                    mapped[type] = new PdfArray { its, Namespace(other, part, tree) };
            return place;
        }
    }

    /// <summary>The highest number of the marks of a page whose list can come: lists as long as the numbers are high have a bound for the whole document.</summary>
    private int HighestMark(TagList read, PdfDictionary page, List<TagList.Held> those)
    {
        var numbers = those.Where(one => one.What is null).Select(one => one.Mcid).Distinct().ToArray();
        Array.Sort(numbers);
        int many = numbers.Length;
        if (many > 0 && numbers[^1] - (many - 1) > MostEmptyMarks - _emptyMarks && numbers[^1] < read.LengthOfList(page)) return numbers[^1];
        // Before each number there are as many places as it says, and some are filled.
        while (many > 0 && numbers[many - 1] - (many - 1) > MostEmptyMarks - _emptyMarks) many--;
        if (many == 0) return -1;
        _emptyMarks += numbers[many - 1] - (many - 1);
        return numbers[many - 1];
    }

    private static List<string> IdsOf(PdfDictionary root)
    {
        var read = new TagList();
        // It can unpack to more than is allowed. The pages are already here, so this does not stop them.
        try { read.Read(root); return read.Ids(); }
        catch (PdfFormatException) { return []; }
    }

    /// <summary>The tree that the tags of imported pages are put into: that of this document, or one beside that of the file it was opened from.</summary>
    private PdfStructureTree TreeForParts()
    {
        if (HasForeignStructure)
        {
            if (_joinedTags is { } there) return there;
            _joinedTags = new PdfStructureTree(this) { HasParts = true, OnlyParts = true };
            if (CatalogAsItIs.GetDict("StructTreeRoot") is { } root)
            {
                _joinedTags.Beside(root, this);
                // A file without the list of its identifiers can have some all the same.
                if (root.GetDict("IDTree") is null) foreach (string id in IdsOf(root)) _joinedTags.Reserve(id);
            }
            return _joinedTags;
        }
        if (_structure is null) _structure = new PdfStructureTree(this) { OnlyParts = true };
        _structure.HasParts = true;
        return _structure;
    }
}

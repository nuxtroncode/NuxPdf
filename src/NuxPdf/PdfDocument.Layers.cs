using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    /// <summary>
    /// The settings of a document's layers (optional content, ISO 32000-1, 8.11) as an import needs them: which
    /// layers are hidden, and in which lists of the default configuration (<c>/OCProperties /D</c>) each one is.
    /// </summary>
    /// <remarks>
    /// <para>A layer is an object that content, forms, pictures and annotations name. Nothing in it says whether
    /// it is shown: the catalog does. So each layer that is copied with a page is entered into the target's own
    /// configuration, with the state it has in that of its source. A layer is what the settings list, whatever the
    /// object says it is: readers go by the list. Only where there is no such list does its type count.</para>
    /// <para>Every layer has a copy of its own in the target, so what one source says never reaches the layers of
    /// another, whatever their names. Only one thing holds for a whole configuration: the purposes (<c>/Intent</c>)
    /// it is made for. A layer that was made for none of them is shown whatever its state. Where source and target
    /// differ there, the target gets the purposes of both. A hidden layer then stays hidden, and one that is
    /// switched off and was shown for this reason is hidden too, which a warning says.</para>
    /// <para>An entry that is damaged is read as if it were not there, as readers do, so that what the source shows
    /// the target shows. It is reported when a layer comes along, and not before.</para>
    /// </remarks>
    internal sealed class LayerSettings
    {
        // Lists of layers are nested a few levels deep. What lies deeper than this is not in the list of the target.
        private const int MaxDepth = 100;
        // A layer is in the list that a viewer shows once, and in a few groups that exclude each other. A file made to
        // do harm can list it a million times.
        private const int MaxPlaces = 100;
        // How many layers, and characters of categories, are read of the uses (/AS), each list once for a kind of use.
        private const long MostOfUses = 1_000_000;

        /// <summary>A list of the configuration that holds layers, or lists of them.</summary>
        public sealed class LayerList
        {
            public required PdfArray Source;
            /// <summary>What it is part of: an entry of the configuration, with the use for a list in <c>/AS</c>. Two entries of a file can share one array.</summary>
            public required string Key;
            /// <summary>The list this one is in, and its place among everything in these lists.</summary>
            public LayerList? In;
            public int Order;
            /// <summary>In the list that a viewer shows: the heading of this part, or the layer it is nested under.</summary>
            public PdfString? Heading;
            public PdfObject? Under;
            /// <summary>For layers that are switched by their usage (<c>/AS</c>): the entry that holds this list, without it.</summary>
            public PdfDictionary? Use;
        }

        /// <summary>A place of a layer in a list, and the list that is nested under it there.</summary>
        public sealed class Place
        {
            public required LayerList List;
            public int Order;
            public LayerList? Beneath;
        }

        private readonly PdfDocument _source;
        // Compared by reference: a layer is an object, a dictionary as a rule.
        private readonly HashSet<PdfObject> _listed = new(ReferenceEqualityComparer.Instance), _on = new(ReferenceEqualityComparer.Instance), _off = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<PdfObject, List<Place>> _places = new(ReferenceEqualityComparer.Instance);
        private readonly bool _baseOff, _goByType;
        private readonly string? _damaged;
        private readonly Exception? _refusal;
        private int _count;
        // What was read, for a source that may be changed: see StillHolds.
        private readonly List<(PdfDictionary From, string Key, PdfObject? Value)>? _entries;
        private readonly List<(PdfArray List, PdfObject[] Items, PdfObject?[] Held)>? _lists;
        private readonly HashSet<PdfArray> _watched = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<IO.PdfReader> _files = new();
        private long _replaced;
        private bool _madeHere;

        /// <summary>The document has settings for its layers.</summary>
        public readonly bool Present;
        /// <summary>It has other configurations beside the one it is shown with.</summary>
        public readonly bool HasOthers;
        /// <summary>The purposes the settings are made for; and as the configuration has them, null where it says nothing.</summary>
        public readonly List<string> Intent;
        public readonly bool SaysIntent;
        public readonly PdfName? ListMode;

        public LayerSettings(PdfDocument source)
        {
            _source = source;
            if (!source.AsOpened) (_entries, _lists) = (new(), new());
            PdfDictionary? config = null;
            PdfArray? all = null;
            if (Read<PdfDictionary>(source.CatalogAsItIs, "OCProperties") is { } properties)
            {
                Present = true;
                Mark(all = Read<PdfArray>(properties, "OCGs"), "OCGs", _listed);
                HasOthers = Read<PdfArray>(properties, "Configs", required: false) is { Count: > 0 };
                config = Read<PdfDictionary>(properties, "D");
            }
            _goByType = all is null;
            if (config is not null)
            {
                _baseOff = Read<PdfName>(config, "BaseState")?.Value == "OFF";
                Mark(Read<PdfArray>(config, "ON"), "ON", _on);
                Mark(Read<PdfArray>(config, "OFF"), "OFF", _off);
                foreach (string key in new[] { "Order", "RBGroups", "Locked" })
                    if (Read<PdfArray>(config, key, required: false) is { } list)
                        Walk(new LayerList { Source = list, Key = key }, new HashSet<PdfArray>(ReferenceEqualityComparer.Instance) { list }, new(ReferenceEqualityComparer.Instance), 0);
                if (Read<PdfArray>(config, "AS") is { } uses) ReadUses(uses);
                ListMode = Read<PdfName>(config, "ListMode", required: false);
                SaysIntent = Read<PdfObject>(config, "Intent", required: false) is { } intent and not PdfNull;
                if (SaysIntent && config.Get("Intent") is PdfArray several) Watch(several);
            }
            Intent = IntentOf(config);
            _damaged = _firstDamage;
            _refusal = _firstRefusal;
            _replaced = _files.Sum(file => file.Replaced);
        }

        // The first fault that was met: the entry, and what a source in strict mode refused it with.
        private string? _firstDamage;
        private Exception? _firstRefusal;
        private bool _tooManyUses;

        /// <summary>
        /// An entry of the settings, or null for one that is not there or is something else. The second is damage
        /// when the entry says what is shown, and so is an object that could not be read.
        /// </summary>
        private T? Read<T>(PdfDictionary from, string key, bool required = true, string? partOf = null) where T : PdfObject
        {
            var value = ValueOf(from[key], out var refusal);
            _entries?.Add((from, key, value));
            if (value is T found) return found;
            // Null, or an object the file does not have, is the same as no entry. An object that could not be read
            // is null as well, and the source has said so.
            if (_firstDamage is null && (refusal is not null || required) && (refusal is not null || value is not (null or PdfNull)
                || (value is not null && from[key] is PdfRef { Number: > 0 and var number } && _source.Warnings.Any(w => w.Kind == PdfWarningKind.ObjectUnreadable && w.ObjectNumber == number))))
                (_firstDamage, _firstRefusal) = (partOf ?? key, refusal);
            return null;
        }

        /// <summary>What an entry holds. A source in strict mode refuses an object it cannot read: that is kept for when a layer comes.</summary>
        private static PdfObject? ValueOf(PdfObject? entry, out Exception? refusal)
        {
            refusal = null;
            try { return entry?.Resolve(); }
            catch (PdfFormatException e) when (e.IsRefusal) { refusal = e; return null; }
        }

        /// <summary>The same for something in a list.</summary>
        private PdfObject? ItemOf(PdfObject item, string key)
        {
            var value = ValueOf(item, out var refusal);
            if (refusal is not null && _firstDamage is null) (_firstDamage, _firstRefusal) = (key, refusal);
            return value;
        }

        private void Mark(PdfArray? list, string key, HashSet<PdfObject> set)
        {
            if (list is null) return;
            Watch(list);
            set.EnsureCapacity(Math.Min(list.Count, 1 << 16));
            foreach (var item in list.Items) if (ItemOf(item, key) is { } layer and (PdfDictionary or PdfStream)) set.Add(layer);
        }

        private void Watch(PdfArray list)
        {
            if (_lists is null || !_watched.Add(list)) return;
            _lists.Add((list, list.Items.ToArray(), list.Items.Select(item => ValueOf(item, out _)).ToArray()));
            foreach (var item in list.Items)
                if (item is PdfRef { File: var file }) { if (file is null) _madeHere = true; else _files.Add(file); }
        }

        /// <summary>
        /// Whether the settings of a source that may have been changed since are still what was read. It compares the
        /// entries that were read and everything in the lists, by reference, which takes a fraction of reading
        /// them. So it notices a list or an entry that was replaced, and a layer that was added to a list, taken out,
        /// moved or replaced. What the references in the lists hold is compared too; for those of a file that
        /// was opened, only after one of its objects was replaced (<see cref="PdfRef.Value"/>).
        /// </summary>
        private bool StillHolds()
        {
            if (_lists is null) return false;
            foreach (var (from, key, value) in _entries!)
                if (!ReferenceEquals(ValueOf(from[key], out _), value)) return false;
            long replaced = _files.Sum(file => file.Replaced);
            foreach (var (list, items, held) in _lists)
            {
                var now = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list.Items);
                if (now.Length != items.Length) return false;
                for (int i = 0; i < now.Length; i++) if (!ReferenceEquals(now[i], items[i])) return false;
                if (_madeHere || replaced != _replaced) for (int i = 0; i < now.Length; i++) if (!ReferenceEquals(ValueOf(now[i], out _), held[i])) return false;
            }
            _replaced = replaced;
            return true;
        }

        /// <summary>The settings of a source as they are now. They are read again only when they may have changed and did.</summary>
        public static LayerSettings Of(PdfDocument source)
        {
            source.PlaceLayers();
            if (source._layerSettings is { } read && (source.AsOpened || read.StillHolds())) return read;
            return source._layerSettings = new LayerSettings(source);
        }

        private void Enter(PdfObject layer, Place place)
        {
            if (!_places.TryGetValue(layer, out var places)) _places[layer] = places = new List<Place>();
            places.Add(place);
        }

        private void Walk(LayerList list, HashSet<PdfArray> seen, Dictionary<PdfObject, int> times, int depth)
        {
            Watch(list.Source);
            (PdfObject Layer, Place Place)? before = null;
            foreach (var item in list.Source.Items)
                switch (ItemOf(item, list.Key))
                {
                    case PdfDictionary or PdfStream:
                        var layer = item.Resolve();
                        ref int count = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(times, layer, out _);
                        // Locked is a set. Else a layer that is listed again has another place.
                        if (++count > (list.Key == "Locked" ? 1 : MaxPlaces)) { before = null; break; }
                        before = (layer, new Place { List = list, Order = _count++ });
                        Enter(layer, before.Value.Place);
                        break;
                    // Each list once. One that was made in a program can hold itself without a reference.
                    case PdfArray inner when depth < MaxDepth && seen.Add(inner):
                        var nested = new LayerList { Source = inner, Key = list.Key, In = list, Order = _count++, Heading = inner.Count > 0 ? ItemOf(inner.Items[0], list.Key) as PdfString : null };
                        if (nested.Heading is null && before is { } above) (nested.Under, above.Place.Beneath) = (above.Layer, nested);
                        before = null;
                        Walk(nested, seen, times, depth + 1);
                        break;
                }
        }

        /// <summary>
        /// The layers that are switched by what they are used for: on screen, in print, in an export. Entries for the
        /// same event and categories say one thing, so they are one entry here.
        /// </summary>
        private void ReadUses(PdfArray uses)
        {
            Watch(uses);
            var root = new LayerList { Source = uses, Key = "AS" };
            var lists = new Dictionary<(string Event, int Kinds), (LayerList List, PdfArray Last, HashSet<PdfArray> Read, HashSet<PdfObject> In)>();
            // A file can name one use, one list of categories or one list of layers thousands of times. Each is read once.
            var read = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
            var categories = new Dictionary<PdfArray, (int Number, List<PdfName> Names, string Text)>(ReferenceEqualityComparer.Instance);
            var numbers = new Dictionary<string, int>(StringComparer.Ordinal) { [""] = 0 };
            // Uses that differ can still share long lists. What goes past this is read as if it were not there.
            long left = MostOfUses;
            foreach (var item in uses.Items)
            {
                if (ItemOf(item, "AS") is not PdfDictionary use || !read.Add(use) || Read<PdfArray>(use, "OCGs", partOf: "AS") is not { } layers) continue;
                var when = Read<PdfName>(use, "Event", required: false, partOf: "AS");
                (int Number, List<PdfName>? Names, string Text) kinds = (0, null, "");
                if (Read<PdfArray>(use, "Category", required: false, partOf: "AS") is { } list)
                {
                    if (!categories.TryGetValue(list, out var known))
                    {
                        // Counted before the names are put together: each use can have a list of its own of one long name.
                        if ((left -= list.Count) < 0) { _tooManyUses = true; break; }
                        Watch(list);
                        var names = list.Items.Select(kind => ItemOf(kind, "AS")).OfType<PdfName>().ToList();
                        if ((left -= names.Sum(kind => kind.Value.Length + 2L)) < 0) { _tooManyUses = true; break; }
                        string text = string.Concat(names.Select(kind => " " + kind));
                        if (!numbers.TryGetValue(text, out int number)) numbers[text] = number = numbers.Count;
                        categories[list] = known = (number, names, text);
                    }
                    kinds = known;
                }
                left -= 1 + (when?.Value.Length ?? 0) / 16;
                bool isNew = !lists.TryGetValue((when?.Value ?? "", kinds.Number), out var made);
                if (isNew) left -= kinds.Text.Length + (when?.Value.Length ?? 0);
                if (left >= 0 && (isNew || !made.Read.Contains(layers))) left -= layers.Count;
                if (left < 0) { _tooManyUses = true; break; }
                if (isNew)
                {
                    var entry = new PdfDictionary();
                    if (when is not null) entry["Event"] = when;
                    if (kinds.Names is not null) entry["Category"] = new PdfArray(kinds.Names);
                    made = (new LayerList { Source = uses, Key = "AS /" + when?.Value + kinds.Text, In = root, Order = _count++, Use = entry }, new PdfArray(), new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance));
                }
                lists[(when?.Value ?? "", kinds.Number)] = made with { Last = layers };
                if (!made.Read.Add(layers)) continue;
                Watch(layers);
                // Files repeat one list for many entries.
                if (made.Last.Items.SequenceEqual(layers.Items)) continue;
                foreach (var one in layers.Items)
                    if (ItemOf(one, "AS") is { } layer and (PdfDictionary or PdfStream) && made.In.Add(layer)) Enter(layer, new Place { List = made.List, Order = _count++ });
            }
        }

        /// <summary>Whether an object is a layer: the settings list it, or there is no list and it says so.</summary>
        public bool IsLayer(PdfObject what) => _listed.Contains(what) || _on.Contains(what) || _off.Contains(what)
            || (_goByType && what is PdfDictionary dict && dict.GetName("Type") == "OCG");

        /// <summary>Whether a layer is hidden when the document is opened: ON is applied first and OFF after it.</summary>
        public bool Hides(PdfObject layer) => _off.Contains(layer) || (_baseOff && !_on.Contains(layer));

        /// <summary>The places of a layer in the lists of the configuration.</summary>
        public List<Place>? PlacesOf(PdfObject layer) => _places.GetValueOrDefault(layer);

        /// <summary>Reports damage in the settings, when a layer comes along: in the source, which refuses it in strict mode, and in the target.</summary>
        public void Report(PdfDocument target)
        {
            if (_tooManyUses)
            {
                string many = PdfWarningLog.Say($"the entry /AS of its settings for layers (/OCProperties) names more than {MostOfUses:N0} layers and categories. What comes after them was left out, because a file can be made to use up time and memory this way.");
                _source._log.Add(PdfWarningKind.ObjectRepaired, "The file has layers, and " + many);
                target._log.Note(PdfWarningKind.ObjectRepaired, "Pages with layers were imported from a file, and " + many, isRepair: true);
            }
            if (_damaged is null) return;
            string what = (_damaged == "OCProperties"
                ? "its settings for layers (/OCProperties) are damaged. They were read as if they were not there"
                : $"the entry /{_damaged} of its settings for layers (/OCProperties) is damaged. It was read as if it were not there")
                + ", as viewers do: which layers are shown may not be what was meant.";
            _source._log.Add(PdfWarningKind.ObjectRepaired, "The file has layers, and " + what, cause: _refusal);
            target._log.Note(PdfWarningKind.ObjectRepaired, "Pages with layers were imported from a file, and " + what, isRepair: true);
        }

        /// <summary>The purposes a configuration is made for: viewing, when it says nothing.</summary>
        public static List<string> IntentOf(PdfDictionary? config) => (config is null ? null : ValueOf(config["Intent"], out _)) switch
        {
            PdfName one => [one.Value],
            PdfArray some => some.Items.Select(item => ValueOf(item, out _)).OfType<PdfName>().Select(name => name.Value).Distinct().ToList(),
            _ => ["View"],
        };
    }

    // Read by the first import that asks, and kept while it holds.
    private LayerSettings? _layerSettings;

    // Importers that have entered layers here and not put them into the lists that a viewer shows yet.
    private List<Importer>? _layersToPlace;

    /// <summary>
    /// The layers that a save took out of the settings, because only removed pages led to them, and how often that
    /// was done. With each is whether it was hidden then. When a page that leads to one is imported again, the layer
    /// is entered again.
    /// </summary>
    internal readonly Dictionary<PdfObject, bool> LayersTakenOut = new(ReferenceEqualityComparer.Instance);
    internal int LayerRemovals;

    /// <summary>
    /// Stands for the layer that a nested list is under when that layer is not in the document: without a heading
    /// the list would be nested under whatever comes before it.
    /// </summary>
    internal static readonly PdfString NoHeading = new(Array.Empty<byte>());

    /// <summary>
    /// Puts the layers that imports brought into the lists that say how layers are listed and switched. An import
    /// enters each layer as shown or hidden at once. The rest waits until somebody can look at it, when the catalog
    /// is asked for or the document is saved: done in every call, it cost the square of the layers.
    /// </summary>
    private void PlaceLayers()
    {
        if (_layersToPlace is not { } importers) return;
        _layersToPlace = null;
        foreach (var importer in importers) importer.PlaceLayers();
    }

    private sealed partial class Importer
    {
        /// <summary>What this importer put into a list of the target.</summary>
        private sealed class Placed
        {
            /// <summary>The list in the target. Null for an entry of the configuration, which is asked for each time: it has layers of others too.</summary>
            public PdfArray? List;
            /// <summary>What stands for it in the list above: itself, or the entry of <c>/AS</c> that holds it.</summary>
            public PdfObject? Item;
            public List<(int Order, PdfObject Item)> Items = new(), Coming = new();
            /// <summary>It is in the list above, as of so many removals of layers from the target.</summary>
            public int InPlace = -1;
        }

        // What was copied that is a layer and is not entered into the settings of the target yet. It is empty
        // between two calls, unless a call failed half way. None of these is made for a source without layers: a
        // file can be split into thousands of documents, each with an importer.
        private List<(PdfObject From, PdfRef Copy)>? _layersCame;
        // The layer of the source that a copy was made of, and a copy of each.
        private Dictionary<PdfRef, (PdfObject From, bool Hidden)>? _layerOf;
        private Dictionary<PdfObject, PdfRef>? _layerCopies;
        private Dictionary<(PdfArray, string), Placed>? _layerLists;
        // Long titles of groups in the order of the layers. Many groups can name one: from the second on they have one object for it.
        private Dictionary<PdfString, PdfRef?>? _longHeadings;
        private List<(LayerSettings.Place Place, PdfRef Copy)>? _layersToPlace;
        // The settings of the source in the call that is running; null when there is nothing to look for.
        private LayerSettings? _layers;
        // What was searched for layers that came before, as long as the settings of the source and the removals of
        // layers are the same: each object is gone through once. A page a call otherwise went through all that the
        // pages share in every call.
        private HashSet<PdfObject>? _searched;
        private (LayerSettings? Settings, int Removals) _searchedFor;
        private bool _sourceChanged;
        // Pages came while the source had no settings, so the layers among the copies are not known.
        private bool _cameWithout;
        // For which settings and purposes of the target JoinIntent has done its work.
        private (LayerSettings?, PdfDictionary?, PdfObject?) _joined;

        /// <summary>
        /// Reads the settings for a call. A source that has some now and had none at an earlier call showed the layers
        /// that came with it: those are found among the copies, so that one it hides now is hidden.
        /// </summary>
        private void ReadLayers()
        {
            // Asked for only where one of the two documents says something of layers: no other pays for them.
            _layers = _source.CatalogAsItIs.ContainsKey("OCProperties") || _target.CatalogAsItIs.ContainsKey("OCProperties") ? LayerSettings.Of(_source) : null;
            if (_layers is not { Present: true } settings) { _cameWithout = true; return; }
            if (!_cameWithout) return;
            _cameWithout = false;
            _layerOf ??= new(ReferenceEqualityComparer.Instance);
            foreach (var importer in _later.Prepend(this))
                foreach (var (from, copy) in importer._map)
                    if (copy is PdfRef { Value: not PdfNull } place && settings.IsLayer(from.Resolve()) && _layersCame?.Exists(layer => layer.Copy == place) != true) _sourceChanged |= _layerOf.TryAdd(place, (from.Resolve(), false));
        }

        /// <summary>Takes note of a copied object that is a layer.</summary>
        private void NoteLayer(PdfObject value, PdfRef copy)
        {
            var importer = _first ?? this;
            if (importer._layers is not { } settings) return;
            // An object can be only a reference to the layer. What names it then names that object, so both are entered.
            if (value is PdfRef) value = value.Resolve();
            if (settings.IsLayer(value)) (importer._layersCame ??= new()).Add((value, copy));
        }

        /// <summary>
        /// Enters the layers that came along with the pages of the call into the settings of the target: each is
        /// hidden or shown as it is in the source. Layers that did not come along are not mentioned.
        /// </summary>
        /// <param name="pages">The copies that the call made.</param>
        /// <param name="left">A call before this one failed half way and left layers, which count only if these pages lead to them.</param>
        private void EnterLayers(List<PdfDictionary> pages, bool left)
        {
            if (_layers is not { } settings) return;
            // A layer that went with a removed page comes back with a page that leads to its copy, and one that came
            // before can have another state in the source now. Both are found by going through the pages.
            bool back = _target.LayersTakenOut.Count > 0;
            _sourceChanged |= _layerOf is not null && _searchedFor.Settings is { } before && !ReferenceEquals(before, settings);
            if (!left && !back && !_sourceChanged && _layersCame is not { Count: > 0 }) return;
            var searchedFor = (settings, _target.LayerRemovals);
            var searched = _searchedFor == searchedFor ? _searched : null;
            (_searched, _searchedFor) = (null, searchedFor);
            var coming = _layersCame ?? new();
            List<PdfRef>? otherState = null;
            if (left || back || _sourceChanged)
            {
                var reached = new HashSet<PdfRef>(Reached(pages, searched ??= new(ReferenceEqualityComparer.Instance)), ReferenceEqualityComparer.Instance);
                _target.FollowedForLayers += reached.Count;
                coming = left ? coming.FindAll(layer => reached.Contains(layer.Copy)) : coming.ToList();
                foreach (var place in reached)
                {
                    (PdfObject From, bool Hidden) known = default;
                    bool came = _layerOf is not null && _layerOf.TryGetValue(place, out known);
                    if (back && _target.LayersTakenOut.ContainsKey(place.Resolve())) coming.Add((came ? known.From! : place.Resolve(), place));
                    else if (came && known.Hidden != settings.Hides(known.From!)) (otherState ??= new()).Add(place);
                }
            }
            if (coming.Count == 0 && otherState is null) { _searched = searched; return; }
            // This may be refused, in strict mode: the layers then wait, and the next call that brings them is
            // refused as well.
            settings.Report(_target);
            // What the target has is read before anything is changed: it may be refused too.
            var catalog = _target.CatalogAsItIs;
            var config = catalog.GetDict("OCProperties")?.GetDict("D");
            foreach (string key in new[] { "ON", "OFF", "BaseState", "Intent" }) config?.Get(key);
            // Viewers go by the list of layers only where there is one. The target gets one now, so the layers its own
            // pages lead to have to be in it, or what is in them could be hidden. Those of removed pages can come back;
            // the next save takes them out.
            var own = new HashSet<PdfRef>(ReferenceEqualityComparer.Instance);
            if ((settings.Present || catalog.ContainsKey("OCProperties")) && catalog.GetDict("OCProperties")?.GetArray("OCGs") is null)
            {
                bool IsLayer(PdfRef place) => place.Resolve() is PdfDictionary dict && dict.GetName("Type") == "OCG";
                own.UnionWith(Reached(_target._pages.Select(page => page.Dict)).Where(IsLayer));
                // One that was in the settings and went with its page stays out until a page brings it back.
                own.UnionWith(Reached(_target._removedPages).Where(place => IsLayer(place) && !_target.LayersTakenOut.ContainsKey(place.Resolve())));
                own.ExceptWith(coming.Select(layer => layer.Copy));
            }
            _searched = searched;

            if (ReferenceEquals(coming, _layersCame)) _layersCame = null;
            else if (_layersCame is not null)
            {
                var done = new HashSet<PdfRef>(coming.Select(layer => layer.Copy), ReferenceEqualityComparer.Instance);
                _layersCame.RemoveAll(layer => done.Contains(layer.Copy));
            }
            // Without settings in either document no viewer hides anything, and there is nothing to say.
            if (!settings.Present && !catalog.ContainsKey("OCProperties")) return;

            var properties = catalog.GetOrCreateDict("OCProperties");
            bool first = config is null;
            config = properties.GetOrCreateDict("D");
            if (settings.Present) JoinIntent(settings, config, first);
            if (settings.HasOthers)
                _target._log.Note(PdfWarningKind.ObjectRepaired, "A file that pages were imported from has several settings for its layers (/OCProperties, /Configs). Its layers came with the one the file is shown with, which says what is hidden. The others were not brought along.");

            _layerOf ??= new(ReferenceEqualityComparer.Instance);
            _layerCopies ??= new(ReferenceEqualityComparer.Instance);
            bool sayShown = config.Get("BaseState") is not (null or PdfName { Value: "ON" });
            foreach (var place in own)
            {
                ListIn(properties, "OCGs").Add(place);
                if (_target.LayersTakenOut.GetValueOrDefault(place.Resolve())) ListIn(config, "OFF").Add(place);
            }
            foreach (var place in otherState ?? [])
            {
                var (from, hidden) = _layerOf![place];
                if (!ListIn(properties, "OCGs").Contains(place)) ListIn(properties, "OCGs").Add(place);
                if (!hidden) ListIn(config, "OFF").Add(place);
                _layerOf[place] = (from, true);
                _target._log.Note(PdfWarningKind.ObjectRepaired, "A file that pages were imported from several times showed one of its layers at one time and hid it at another. The layer is hidden in all the pages that came from it.");
            }
            foreach (var (from, copy) in coming)
            {
                // Of one that this importer did not enter, only the target can say how it was shown.
                bool hidden = settings.Hides(from) || (!_layerOf.ContainsKey(copy) && _target.LayersTakenOut.GetValueOrDefault(copy.Resolve()));
                ListIn(properties, "OCGs").Add(copy);
                if (hidden) ListIn(config, "OFF").Add(copy);
                else if (sayShown) ListIn(config, "ON").Add(copy);
                _layerOf[copy] = (from, hidden);
                _layerCopies[from] = copy;
                if (settings.PlacesOf(from) is { } places)
                    foreach (var place in places) (_layersToPlace ??= new()).Add((place, copy));
            }
            foreach (var copy in own.Concat(coming.Select(layer => layer.Copy))) _target.LayersTakenOut.Remove(copy.Resolve());
            if (_layersToPlace is null) return;
            var waiting = _target._layersToPlace ??= new();
            if (!waiting.Contains(this)) waiting.Add(this);
        }

        /// <summary>A list of the target's settings, to add to. One that is an object of its own can be several lists at once, all layers and the shown ones, so it is copied first.</summary>
        private static List<PdfObject> ListIn(PdfDictionary dict, string key)
        {
            if (dict[key] is not PdfArray list) dict[key] = list = new PdfArray(dict.GetArray(key)?.Items ?? []);
            return list.Items;
        }

        /// <summary>The purposes of the settings hold for every layer. The first source gives its own; after that the target has those of all.</summary>
        private void JoinIntent(LayerSettings settings, PdfDictionary config, bool first)
        {
            if (_joined == (settings, config, config["Intent"])) return;
            if (first && settings.ListMode is { } mode) config["ListMode"] = mode;
            var ours = first ? settings.Intent : LayerSettings.IntentOf(config);
            bool same = ours.ToHashSet().SetEquals(settings.Intent);
            if (first ? settings.SaysIntent : !same) config["Intent"] = new PdfArray(ours.Union(settings.Intent).Select(name => new PdfName(name)));
            if (!same)
                _target._log.Note(PdfWarningKind.ObjectRepaired, "The settings for layers of a file that pages were imported from are made for another purpose (/OCProperties, /Intent) than those this document has. They now hold for the purposes of both. A layer that is switched off, and was shown because it was made for another purpose, is now hidden.");
            _joined = (settings, config, config["Intent"]);
        }

        /// <summary>Puts the layers that wait into the copies of the lists they are in, in the order of the source.</summary>
        public void PlaceLayers()
        {
            var coming = _layersToPlace;
            _layersToPlace = null;
            if (coming is null || _target.CatalogAsItIs.GetDict("OCProperties")?.GetDict("D") is not { } config) return;
            _layerLists ??= new();
            // What comes into each list, in the order of the source: the list itself comes into the one above first.
            var touched = new List<(LayerSettings.LayerList Of, Placed List)>();
            var sorted = coming.ToArray();
            Array.Sort(coming.ConvertAll(one => one.Place.Order).ToArray(), sorted);
            LayerSettings.LayerList? latest = null;
            Placed? latestMade = null;
            foreach (var (place, copy) in sorted)
            {
                // Most of a list comes one after the other.
                if (ReferenceEquals(place.List, latest)) latestMade!.Coming.Add((place.Order, copy));
                else latestMade = Come(latest = place.List, place.Order, copy);
                if (place.Beneath is { } nested && _layerLists.TryGetValue((nested.Source, nested.Key), out var made)) touched.Add((nested, made));
            }
            Placed Come(LayerSettings.LayerList list, int order, PdfObject item)
            {
                if (!_layerLists.TryGetValue((list.Source, list.Key), out var made))
                {
                    _layerLists[(list.Source, list.Key)] = made = new Placed();
                    if (list.In is not null)
                    {
                        made.List = new PdfArray();
                        if (list.Heading is not null) made.List.Add(HeadingOf(list.Heading));
                        made.Item = list.Use is null ? made.List : new PdfDictionary(list.Use) { ["OCGs"] = made.List };
                    }
                }
                if (made.Coming.Count == 0) touched.Add((list, made));
                // A list that became empty when layers were taken out is not in the one above any more.
                if (list.In is not null && made.InPlace != _target.LayerRemovals)
                {
                    made.InPlace = _target.LayerRemovals;
                    Come(list.In, list.Order, made.Item!);
                }
                made.Coming.Add((order, item));
                return made;
            }
            foreach (var (of, list) in touched)
            {
                Join(list, list.List?.Items ?? ListIn(config, of.Key));
                if (of.Key != "Order" || of.In is null || of.Heading is not null) continue;
                bool alone = of.Under is null || !_layerCopies!.TryGetValue(of.Under, out var under) || _target.LayersTakenOut.ContainsKey(under.Resolve());
                bool says = list.List!.Count > 0 && ReferenceEquals(list.List.Items[0], NoHeading);
                if (alone && !says) list.List.Items.Insert(0, NoHeading);
                else if (says && !alone) list.List.Items.RemoveAt(0);
            }
        }

        private PdfObject HeadingOf(PdfString heading)
        {
            if (heading.Bytes.Length <= 100) return Copy(heading);
            _longHeadings ??= new(ReferenceEqualityComparer.Instance);
            if (_longHeadings.TryAdd(heading, null)) return Copy(heading);
            return _longHeadings[heading] ??= new PdfRef(Copy(heading));
        }

        /// <summary>Joins what comes into a list with what this importer has in it, in the order of the source, and leaves everything else where it is.</summary>
        private static void Join(Placed list, List<PdfObject> into)
        {
            var coming = list.Coming;
            if (coming.Count == 0) return;
            list.Coming = new();
            // Most of the time all of it goes after what is there.
            if (list.Items.Count == 0 || (coming[0].Order > list.Items[^1].Order && ReferenceEquals(into.LastOrDefault(), list.Items[^1].Item)))
            {
                into.AddRange(coming.Select(one => one.Item));
                list.Items.AddRange(coming);
                return;
            }
            // What was taken out of the list since stays out, and a list that is there already is not put in twice.
            var there = new HashSet<PdfObject>(into, ReferenceEqualityComparer.Instance);
            var ours = list.Items.Where(one => there.Contains(one.Item)).ToList();
            ours.AddRange(coming.Where(one => !there.Contains(one.Item)));
            list.Items = ours.OrderBy(one => one.Order).ToList();
            var moved = new HashSet<PdfObject>(list.Items.Select(one => one.Item), ReferenceEqualityComparer.Instance);
            int at = into.FindIndex(moved.Contains);
            into.RemoveAll(moved.Contains);
            into.InsertRange(at < 0 ? into.Count : at, list.Items.Select(one => one.Item));
        }
    }
}

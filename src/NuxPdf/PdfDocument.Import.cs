using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    /// <summary>
    /// Copies pages of one document into another. Everything is copied while the pages are imported, so what is
    /// done to the source afterwards does not reach the copy, and each object of the source is copied once.
    /// Form fields come along with the pages they are shown on, and only with those. An annotation of a page
    /// that was not imported is not copied, whatever names it. Layers come along with what names them, hidden or
    /// shown as they are in the source (<see cref="LayerSettings"/>).
    /// </summary>
    /// <remarks>
    /// <para>A page that is imported again is copied again, and the copy has annotations and form fields of its
    /// own. The importer that the target keeps for a source makes the first copy of each of its pages. The second
    /// copy of each page is made by a second importer, the third by a third, and so on, each by the rules above.
    /// So the form fields and annotations of the second copies of a document's pages are to each other what those
    /// of the first copies are. A field with widgets on several pages is one field on the second copies of those
    /// pages. When only one of its pages has a second copy, that copy has a second field with one widget and the
    /// value the source has at that time, and the widget of another page joins that field when that page is
    /// imported a second time. A field that is shown on no page comes a second time once every page has been
    /// imported twice. The fields of a later copy are renamed like those of another document.</para>
    /// <para>A copy that the target has removed still counts. When its page is imported again, the next importer
    /// makes a further copy. Its fields are new ones, which do not join what the fields of the removed copy left
    /// on the copies of other pages.</para>
    /// <para>The copies share what does not have to differ: content, fonts and images are copied once, by the
    /// first importer, however many copies of a page there are. Resources that were drawn into since they were copied
    /// are copied anew, without the fonts and images in them. A later copy has for itself its annotations,
    /// their appearances and its fields, and whatever leads to one of those or to a page.</para>
    /// <para>Links to pages do not go by which copy they are on. The pages have their places in the first
    /// importer, whichever copy they are, and for each page it has the place of the copy that was made last. A
    /// link to a page leads to the copy of that page that is made in the same call. When the page is not among
    /// the pages of the call, it leads to the copy that was made last, and when there is none yet, to the one
    /// that is made next. So when the first page is imported twice and then the second page twice, in a call
    /// each, the link to the first page on the first copy of the second page leads to the second copy of the
    /// first page, and the link to the second page on the second copy of the first page leads to the first copy
    /// of the second page.</para>
    /// </remarks>
    private sealed partial class Importer
    {
        // Field trees of real files are a few levels deep. What lies deeper than this is not brought along.
        private const int MaxDepth = 100;
        // Settings a field takes from the form when neither it nor a field above it has them.
        private static readonly string[] FormDefaults = { "DA", "Q" };

        private readonly PdfDocument _source, _target;
        private readonly Dictionary<PdfRef, PdfObject> _map = new(ReferenceEqualityComparer.Instance);
        private readonly Queue<(PdfRef From, PdfRef To)> _pending = new();
        private readonly HashSet<PdfDictionary> _sourcePages = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<PdfDictionary> _importedPages = new(ReferenceEqualityComparer.Instance);
        // The annotations of the pages imported so far, and of the pages of the call that is running. A widget
        // is shown on the page that lists it.
        private readonly HashSet<PdfDictionary> _shown = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<PdfDictionary> _arriving = new(ReferenceEqualityComparer.Instance);
        // The annotations of the pages that have not been imported, as the source is in this call, and what
        // waits for one of those pages.
        private readonly HashSet<PdfRef> _elsewhere = new(ReferenceEqualityComparer.Instance);
        private readonly List<(PdfRef From, PdfRef To)> _held = new();
        // For a source that is as it was opened, in place of _sourcePages and _elsewhere: what the source read of
        // its pages once, how often the pages this importer has imported list each annotation, and what the
        // pages of the call that is running list. Reading every page in every call made importing a file a page
        // a call cost the square of its pages (NUXPDF-97: 20,000 pages, 40 seconds).
        private PagesRead? _asOpened;
        private readonly Dictionary<PdfRef, int> _brought = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<PdfRef> _taken = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<PdfRef> _waiting = new(ReferenceEqualityComparer.Instance);

        private PdfDictionary? _sourceForm;
        // For a source that is as it was opened: its form as it was read once. The fields of it are taken up one
        // by one, when a page shows them or something names them, in place of all of them in every call. What is
        // taken up is in _known and, in the order of the form, in _fields, _roots and the kids of its field.
        private FormRead? _form;
        private int _unlisted;
        // And for a target that has only been imported into: what FieldListsChanged was when this importer left
        // the lists of fields as its runs say, or -1; where its fields are in the form's list; and the names
        // that the fields of others have there.
        private int _settled = -1;
        // The number of the call that is running. What a field needs refuses only the call that the field arrives in.
        private int _call;
        private readonly Run _rootRun = new();
        private HashSet<string>? _foreign;
        // Every field and widget of the source's form as it is in this call. One that has others beneath it
        // comes before them.
        private readonly List<Field> _fields = new();
        private readonly List<Field> _roots = new();
        private readonly HashSet<PdfDictionary> _walked = new(ReferenceEqualityComparer.Instance);
        // The lists of kids that were gone through: many fields can name one, and its kids are of the first.
        private readonly HashSet<PdfArray> _walkedLists = new(ReferenceEqualityComparer.Instance);
        // Every field and widget met in any call. Each has one copy in the target, and keeps it.
        private readonly Dictionary<PdfDictionary, Field> _known = new(ReferenceEqualityComparer.Instance);
        // The tops of the field trees met in any call. One that the form lists no more, or never listed, is
        // still read: widgets of imported pages name it.
        private readonly List<PdfObject> _tops = new();
        private readonly HashSet<PdfObject> _placed = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<string> _sourceNames = new();
        private readonly Dictionary<string, string> _names = new();
        // How many names of the source have each name that _names gives.
        private readonly Dictionary<string, int> _given = new();
        // The names of its fields that are long: any number of fields can have one.
        private readonly FieldTexts _texts = new();
        // Long texts that are put into many copies, each an object of its own, once.
        private readonly Dictionary<PdfString, (PdfRef Copy, int Call)> _longTexts = new(ReferenceEqualityComparer.Instance);

        // The importer that makes the first copy of each page, or null in that importer itself. It keeps the
        // ones that make the later copies, and how many copies of each page have been made. A copy that the
        // target has removed since still counts.
        private readonly Importer? _first;
        private readonly List<Importer> _later = new();
        private readonly Dictionary<PdfDictionary, int> _copiesMade = new(ReferenceEqualityComparer.Instance);
        // The places of objects that the source, opened in strict mode, refused to give, each with the object. They
        // stay empty. A later call that brings a page which leads to one of them is refused as the first was.
        private readonly Dictionary<PdfRef, PdfRef> _refused = new(ReferenceEqualityComparer.Instance);
        // In an importer that makes later copies: whether it has an object for itself. What it does not have
        // for itself is the copy that the first importer made.
        private readonly Dictionary<PdfRef, bool> _own = new(ReferenceEqualityComparer.Instance);

        /// <summary>A field of the source's form, or a widget of one.</summary>
        private sealed class Field
        {
            public required PdfDictionary Dict;
            /// <summary>The entry that listed it when it was first met: in the form's fields, or in the kids of the field above.</summary>
            public required PdfObject Item;
            public Field? Parent;
            /// <summary>Its place among the kids of the field above, and how many kids it lists itself.</summary>
            public int Index, KidCount;
            /// <summary>For a source that is as it was opened: its place among all the fields of the form.</summary>
            public int Order;
            public readonly List<Field> Kids = new();
            /// <summary>Reached from the form's list of fields. A widget can also name a field the form does not list.</summary>
            public bool Listed;
            /// <summary>For one with kids: where its copy is. The copy is filled in once one of its widgets comes along.</summary>
            public PdfRef? Group;
            /// <summary>For one without kids: where its copy is, empty until the field comes along.</summary>
            public PdfRef? Copy;
            /// <summary>Comes along; and in the call that is running: a page that shows it, or something beneath it, is imported, or it comes for the first time.</summary>
            public bool Kept, Arrives;
            public bool Cut, Made, Filled, Placed;
            /// <summary>The names in the default appearance of its copy are those of the target.</summary>
            public bool Named;
            /// <summary>The last call that it arrived in, with a page that shows it or something beneath it, or as one that no page shows.</summary>
            public int Call;
            /// <summary>For one with kids, of a source that is as it was opened: the kids in the list of its copy.</summary>
            public Run? Run;
        }

        /// <summary>The fields that this importer has put into one list of the target, in the order of the source and of the list, and where the first is.</summary>
        private sealed class Run
        {
            public List<Field> Fields = new();
            public int At;
        }

        public Importer(PdfDocument source, PdfDocument target, Importer? first = null) { _source = source; _target = target; _first = first; }

        /// <summary>Copies pages of the source. It is called on the importer that makes the first copies.</summary>
        public List<PdfPage> Import(List<PdfPage> pages)
        {
            try { return Copies(pages); }
            catch (PdfFormatException refusal) when (refusal.IsRefusal)
            {
                if (OfAnotherPage(pages.ConvertAll(page => page.Dict), refusal) is { } told) throw told;
                throw;
            }
        }

        /// <summary>
        /// A refusal by a source in strict mode, with what it does not say itself: that the damage is not in the pages of the call
        /// but in another page, and in which. A call reads the lists of resources and of annotations of the other pages as well,
        /// to tell what belongs to which page, so damage there refuses it (NUXPDF-200). Null where that is not known: nothing is
        /// said unless everything that the pages of the call lead to can be read, and another page leads to an object that is
        /// refused in the same words. Only objects are read for it, no content, and no more than some hundred thousand.
        /// </summary>
        private PdfFormatException? OfAnotherPage(List<PdfDictionary> pages, PdfFormatException refusal)
        {
            // Without strict mode a refusal is about a limit, and reading here would add warnings to the source.
            if (!_source._log.Strict) return null;
            int left = 200_000;
            var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
            var open = new Stack<PdfObject>();
            // What a page leads to without going through another page: null when all of it can be read, or the refusal that was met. False when it is too much.
            bool Reads(PdfDictionary page, bool withInherited, out PdfFormatException? met)
            {
                met = null;
                open.Clear();
                foreach (var (key, value) in page.Entries) if (key != "Parent") open.Push(value);
                try
                {
                    // What the page takes from the nodes above it is its own as well.
                    for (var (up, steps) = (page.GetDict("Parent"), 0); withInherited && up is not null && steps < 32; up = up.GetDict("Parent"), steps++)
                        foreach (string key in Inherited) if (up[key] is { } taken) open.Push(taken);
                    while (open.TryPop(out var at))
                    {
                        if (at is not (PdfRef or PdfDictionary or PdfArray or PdfStream) || !seen.Add(at)) continue;
                        if (--left < 0) return false;
                        switch (at)
                        {
                            case PdfRef named: if (named.Resolve() is var held && !IsPage(held)) open.Push(held); break;
                            case PdfArray list: foreach (var item in list.Items) open.Push(item); break;
                            case PdfStream stream: open.Push(stream.Dictionary); break;
                            case PdfDictionary dict: if (!IsPage(dict)) foreach (var entry in dict.Entries.Values) open.Push(entry); break;
                        }
                    }
                }
                catch (PdfFormatException other) when (other.IsRefusal) { met = other; }
                // Anything else that reading throws tells nothing, and must not take the place of the refusal.
                catch (PdfFormatException) { return false; }
                return true;
            }
            var here = new HashSet<PdfDictionary>(pages, ReferenceEqualityComparer.Instance);
            foreach (var page in here) if (!Reads(page, withInherited: true, out var met) || met is not null) return null;
            for (int i = 0; i < _source._pages.Count + _source._removedPages.Count; i++)
            {
                var page = i < _source._pages.Count ? _source._pages[i].Dict : _source._removedPages[i - _source._pages.Count];
                if (here.Contains(page)) continue;
                if (!Reads(page, withInherited: false, out var met)) return null;
                if (met?.Message != refusal.Message) continue;
                string which = i < _source._pages.Count ? PdfWarningLog.Say($"page {i + 1} of that document") : "a page that was removed from that document";
                return PdfFormatException.Refusal(refusal.Message + $" What was refused is not in the pages that were to be imported or drawn: everything that they lead to can be read. It is {which} that leads to it. NuxPdf also reads the lists of resources and of annotations of the other pages, to tell what belongs to which page.", refusal);
            }
            return null;
        }
        private static readonly string[] Inherited = ["Resources", "MediaBox", "CropBox", "Rotate"];

        private List<PdfPage> Copies(List<PdfPage> pages)
        {
            if (pages.Count == 0) return new List<PdfPage>();
            bool layersLeft = Begin();

            // A page that has been imported before is copied again, by the importer that makes that copy of
            // every page: this one for the first, the first of the later ones for the second, and so on.
            var makers = new SortedDictionary<int, List<int>>();
            for (int i = 0; i < pages.Count; i++)
            {
                _copiesMade.TryGetValue(pages[i].Dict, out int before);
                _copiesMade[pages[i].Dict] = before + 1;
                while (_later.Count < before) _later.Add(new Importer(_source, _target, this));
                if (!makers.TryGetValue(before, out var theirs)) makers[before] = theirs = new List<int>();
                theirs.Add(i);
            }
            Importer Maker(int copiesBefore) => copiesBefore == 0 ? this : _later[copiesBefore - 1];

            // The pages of the source, their annotations and its form are read in every call: any of them may
            // have changed since the last one. Only the pages of a source that is as it was opened are not.
            foreach (int copiesBefore in makers.Keys) Maker(copiesBefore).Read();
            CountLists(pages);

            // Each page of this call gets its place before anything is copied, so that a link from one of them to
            // another finds it. A place may be waiting already: a page imported earlier may lead to this one.
            var copies = new List<(PdfPage From, PdfRef Ref, PdfDictionary Dict)>(pages.Count);
            foreach (var page in pages)
            {
                page.Flush();
                // What the page names as its content is copied with it: what is no content is told now, by the source.
                page.CheckContent();
                var dict = new PdfDictionary();
                var place = Mapped(page.RefAsItIs, out var waiting) && waiting is PdfRef { Value: PdfNull } free ? free : new PdfRef(dict);
                place.Value = dict;
                _map[page.RefAsItIs] = place;
                copies.Add((page, place, dict));
            }
            bool came = false;
            try
            {
                foreach (var (copiesBefore, theirs) in makers) Maker(copiesBefore).Bring(theirs.ConvertAll(i => copies[i]));
                End(copies.ConvertAll(copy => copy.Dict), layersLeft);
                came = true;
            }
            finally
            {
                // A call that is refused brings no page, so it leaves no field either: one that no page shows would be filled and exported with the form.
                if (!came)
                {
                    TakeBackFields();
                    foreach (var later in _later) later.TakeBackFields();
                    TakeBackForm();
                }
                _formAsItWas = null;
            }
            return copies.ConvertAll(copy =>
            {
                var page = new PdfPage(_target, copy.Ref, copy.Dict, loaded: true) { From = _source };
                page.SizeAsOf(copy.From);
                page.HasWhatIsOn(copy.From);
                page.NoteImagesOf(copy.From, 1);
                return page;
            });
        }

        /// <summary>
        /// What comes first in a call: the settings for layers are read and the fonts of the source brought up to date. It says
        /// whether a call before this one left layers, for <see cref="End"/>.
        /// </summary>
        private bool Begin()
        {
            bool layersLeft = _layersCame is { Count: > 0 };
            ReadLayers();

            BringFontsUpToDate();
            return layersLeft;
        }

        /// <summary>What comes last in a call, once everything is copied.</summary>
        /// <param name="copies">The pages that the call made, or the form it made of one.</param>
        /// <param name="layersLeft">What <see cref="Begin"/> said.</param>
        private void End(List<PdfDictionary> copies, bool layersLeft)
        {
            // What a list that was cut gets after all is copied like everything else of the call.
            for (bool whole = true; whole;)
            {
                whole = false;
                foreach (var importer in _later.Prepend(this)) whole |= importer.MakeWhole();
                if (whole) foreach (var importer in _later.Prepend(this)) importer.Drain();
            }
            if (HasRefused) AskAgainForWhatWasRefused(copies);
            if (_layers is not null) EnterLayers(copies, layersLeft);
        }

        private bool HasRefused => _refused.Count > 0 || _later.Exists(later => later._refused.Count > 0);

        /// <summary>
        /// What was refused, in this call or in one before, by a source in strict mode or because it is nested too
        /// deep: whether what arrives now leads to its place. It is asked for again, and refused again unless it was
        /// put right. Without this the page would come without the object, a font for one, because the place is known
        /// and nothing asks anew. What nothing that arrives leads to stops nothing.
        /// </summary>
        /// <remarks>
        /// Everything that is given is gone through, once in a call, and only in a target that has had such a refusal
        /// from this source: no call into another pays for it. It is called on the importer that makes the first copies.
        /// </remarks>
        /// <param name="arrives">The pages of the call, or what the fields that arrive with them need.</param>
        private void AskAgainForWhatWasRefused(List<PdfDictionary> arrives)
        {
            // What others left behind stops nothing.
            foreach (var importer in _later.Prepend(this)) importer.Drain(needed: false);
            bool given;
            do
            {
                given = false;
                foreach (var place in Reached(arrives))
                    foreach (var importer in _later.Prepend(this))
                        if (importer._refused.TryGetValue(place, out var from))
                        {
                            // Thrown here, by the source, as it was the first time.
                            if (from.Value is PdfRef) from.Resolve();
                            // Given after all: it is brought now, and what it leads to is looked at then.
                            importer._refused.Remove(place);
                            importer._pending.Enqueue((from, place));
                            given = true;
                        }
                if (given) foreach (var importer in _later.Prepend(this)) importer.Drain();
            }
            while (given);
        }

        /// <summary>The references that pages of the target lead to, each once. What one holds is looked at after it was given.</summary>
        /// <param name="pages">The pages to start from.</param>
        /// <param name="seen">What earlier walks have been through, which is not gone through again.</param>
        private static IEnumerable<PdfRef> Reached(IEnumerable<PdfDictionary> pages, HashSet<PdfObject>? seen = null)
        {
            seen ??= new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
            var open = new Stack<PdfObject>(pages);
            while (open.TryPop(out var o))
            {
                if (o is not (PdfRef or PdfDictionary or PdfArray or PdfStream) || !seen.Add(o)) continue;
                if (o is PdfRef place)
                {
                    yield return place;
                    // An empty place is filled when what belongs there comes along.
                    if (place.Value is PdfNull) seen.Remove(place); else open.Push(place.Value);
                }
                else if (o is PdfArray list) foreach (var item in list.Items) open.Push(item);
                else foreach (var (key, value) in (o as PdfDictionary ?? ((PdfStream)o).Dictionary).Entries)
                    // Up the tree of pages lies the rest of the target, which is not what this page brings.
                    if (key != "Parent") open.Push(value);
            }
        }

        /// <summary>Reads the pages of the source, their annotations and its form as they are now.</summary>
        private void Read()
        {
            // A source that is as it was opened cannot have changed: what it read of its pages once still holds.
            var before = _asOpened;
            _asOpened = _source.PagesAsOpened();
            if (_source.AnnotationsMayBeShared) _target.AnnotationsMayBeShared = true;
            if (_asOpened is null)
            {
                // The pages that were met while the source was as it was opened stay met.
                if (before is not null) _sourcePages.UnionWith(before.Pages);
                _elsewhere.Clear();
                _source.CountAnnotations();
                // Pages can share one list of annotations, which is gone through once.
                var lists = _source.PagesShareAnnotations() ? new HashSet<PdfArray>(ReferenceEqualityComparer.Instance) : null;
                foreach (var page in _source._pages) Meet(page.Dict, lists);
                foreach (var removed in _source._removedPages) Meet(removed, lists);
                // The form is read in every call from now on, by an importer that has all of it, as one has
                // that read it in every call from the first. A field that has left the form since is known
                // only so: a widget that names it must not bring it along as something that is no field.
                if (_form is { } form)
                {
                    foreach (var node in form.Nodes) TakeUp(node);
                    _sourceNames.UnionWith(form.Names);
                    _tops.InsertRange(0, form.Tops);
                    _form = null;
                }
                IndexForm();
                return;
            }
            // Nor can its form have changed: it is read once, for every import from the source.
            _form ??= _asOpened.Form ??= ReadForm(_source);
            _sourceForm = _form.Dict;
        }

        /// <summary>The form of a source that is as it was opened, walked as <see cref="IndexForm"/> and <see cref="Index"/> walk it in a first call.</summary>
        private static FormRead ReadForm(PdfDocument source)
        {
            var read = new FormRead { Dict = source.CatalogAsItIs.GetDict("AcroForm") };
            if (read.Dict?.GetArray("Fields") is not { } fields) return read;
            var open = new Stack<(PdfObject Item, FormRead.Node? Parent, int Index, int Depth)>();
            var lists = new HashSet<PdfArray>(ReferenceEqualityComparer.Instance);
            var names = new LongNames();
            foreach (var top in fields.Items)
            {
                if (top.Resolve() is PdfDictionary root && !read.Of.ContainsKey(root))
                {
                    read.Tops.Add(top);
                    if (root.Get("T") is PdfString name && names.IsNew(name)) read.Names.Add(name.ToText());
                }
                open.Push((top, null, 0, 0));
                while (open.Count > 0)
                {
                    var (item, parent, index, depth) = open.Pop();
                    if (item.Resolve() is not PdfDictionary dict || read.Of.ContainsKey(dict)) continue;
                    var kids = dict.GetArray("Kids") is { Count: > 0 } some ? some : null;
                    var node = new FormRead.Node { Dict = dict, Item = item, Parent = parent, Index = index, Order = read.Nodes.Count, Group = kids is not null && depth < MaxDepth, Cut = kids is not null && depth >= MaxDepth };
                    read.Of[dict] = node;
                    read.Nodes.Add(node);
                    if (item is PdfRef reference) read.ByItem[reference] = node;
                    if (!node.Group) continue;
                    node.KidCount = kids!.Count;
                    if (lists.Add(kids)) for (int i = kids.Count - 1; i >= 0; i--) open.Push((kids.Items[i], node, i, depth + 1));
                }
            }
            return read;
        }

        /// <summary>
        /// Takes up a field of a form that was read once, with the fields above it: what <see cref="Index"/> does
        /// for a field it meets for the first time. Nothing has asked for the field or its place before, so it
        /// makes no difference that it is taken up later than the others.
        /// </summary>
        private Field TakeUp(FormRead.Node node)
        {
            if (_known.TryGetValue(node.Dict, out var field)) return field;
            var parent = node.Parent is null ? null : TakeUp(node.Parent);
            NoteSignature(node.Dict);
            _known[node.Dict] = field = new Field { Dict = node.Dict, Item = node.Item, Parent = parent, Index = node.Index, KidCount = node.KidCount, Order = node.Order, Listed = true, Cut = node.Cut };
            InOrder(_fields, field);
            InOrder(parent is null ? _roots : parent.Kids, field);
            if (node.Group)
            {
                field.Group = new PdfRef(new PdfDictionary());
                if (node.Item is PdfRef reference) _map[reference] = field.Group;
            }
            else if (node.Item is PdfRef self)
            {
                if (!node.Cut && _map.TryGetValue(self, out var have) && have is PdfRef copied) { field.Copy = copied; field.Filled = true; }
                else if (node.Cut) _map[self] = new PdfRef(PdfNull.Instance);
                else _map[self] = field.Copy = new PdfRef(PdfNull.Instance);
            }
            return field;
        }

        /// <summary>Puts a field into a list that is in the order of the form, and says where.</summary>
        private static int InOrder(List<Field> list, Field field)
        {
            int low = 0, high = list.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (list[middle].Order < field.Order) low = middle + 1; else high = middle;
            }
            list.Insert(low, field);
            return low;
        }

        /// <summary>A field or widget of the source's form, taken up if it was not yet.</summary>
        private Field? Known(PdfDictionary dict) =>
            _known.TryGetValue(dict, out var field) ? field : _form is not null && _form.Of.TryGetValue(dict, out var node) ? TakeUp(node) : null;

        private bool IsKnown(PdfDictionary dict) => _known.ContainsKey(dict) || (_form is not null && _form.Of.ContainsKey(dict));

        /// <summary>What a reference of the source has in the target. A field that was not taken up yet has its place from now on.</summary>
        private bool Mapped(PdfRef reference, out PdfObject? value)
        {
            if (_map.TryGetValue(reference, out value)) return true;
            if (_form is null || !_form.ByItem.TryGetValue(reference, out var node)) return false;
            TakeUp(node);
            return _map.TryGetValue(reference, out value);
        }

        /// <summary>Whether a page that this importer has not imported lists the annotation, and no page of the call that is running does.</summary>
        private bool Elsewhere(PdfRef annotation) => _asOpened is null
            ? _elsewhere.Contains(annotation)
            : !_taken.Contains(annotation) && _asOpened.Listed.TryGetValue(annotation, out int listed) && listed > _brought.GetValueOrDefault(annotation);

        /// <summary>Fills in the copies of the pages that this importer makes in the call that is running.</summary>
        // What the call that is running put into the lists of fields of the target: into the form, and into a field that has others beneath it.
        private readonly List<(List<PdfObject> List, PdfObject Item)> _putInThisCall = [];

        /// <summary>
        /// Takes out of the form of the target what a call that is refused put there. The fields are known as before, so they
        /// come again, once, when a page that shows them does: as after a page was removed from the target.
        /// </summary>
        private void TakeBackFields()
        {
            if (_putInThisCall.Count == 0) return;
            for (int i = _putInThisCall.Count - 1; i >= 0; i--)
            {
                var (list, item) = _putInThisCall[i];
                int at = list.FindLastIndex(one => ReferenceEquals(one, item));
                if (at >= 0) list.RemoveAt(at);
            }
            _putInThisCall.Clear();
            _target._form = null;
            _target.FieldListsChanged++;
        }

        // In the importer that makes the first copies: what the form of the target said before the call that is running put anything into it.
        private FormAsItWas? _formAsItWas;

        /// <summary>
        /// The form of a target as a call found it: what the catalog had for it, and the entries of the form and of its resources (/DR),
        /// and of each kind of them that the call put something into or took something out of.
        /// </summary>
        private sealed record FormAsItWas(PdfObject? InCatalog, List<(PdfDictionary Of, KeyValuePair<string, PdfObject>[] Entries)> Parts, HashSet<(string Kind, string Name)>? Missing)
        {
            public HashSet<PdfDictionary>? Kinds;
        }

        /// <summary>
        /// Takes note of the form of the target, once in a call and before its first field is put there. Only a call that brings
        /// fields does it. The fonts and other kinds of resources are noted when the call first changes one: see <see cref="NoteKind"/>.
        /// </summary>
        private void NoteForm()
        {
            var first = _first ?? this;
            if (first._formAsItWas is not null) return;
            var catalog = _target.CatalogAsItIs;
            List<(PdfDictionary, KeyValuePair<string, PdfObject>[])> parts = [];
            if (catalog.GetDict("AcroForm") is { } form)
            {
                parts.Add((form, [.. form.Entries]));
                if (form.GetDict("DR") is { } resources) parts.Add((resources, [.. resources.Entries]));
            }
            first._formAsItWas = new(catalog["AcroForm"], parts, _target._missingFormNames is { } missing ? new(missing) : null);
        }

        /// <summary>
        /// Takes note of one kind of the resources of the target's form, the fonts for one, before the call that is running first changes
        /// it. A call that finds every font of its source there already, as each call after the first from one file does, notes none.
        /// </summary>
        private void NoteKind(PdfDictionary names)
        {
            NoteForm();
            if ((_first ?? this)._formAsItWas is { } was && (was.Kinds ??= new(ReferenceEqualityComparer.Instance)).Add(names)) was.Parts.Add((names, [.. names.Entries]));
        }

        /// <summary>
        /// Gives the form of the target back what it said before a call that is refused: its default look (/DA, /Q), its resources
        /// (/DR), the request to draw the fields anew (/NeedAppearances), and no form at all where there was none. The fields
        /// themselves are taken out by <see cref="TakeBackFields"/>. An XFA form that the call took out stays out, as the warning says.
        /// </summary>
        private void TakeBackForm()
        {
            if (_formAsItWas is not { } was) return;
            foreach (var (of, entries) in was.Parts)
            {
                bool hadXfa = of.ContainsKey("XFA");
                of.Entries.Clear();
                foreach (var (key, value) in entries) if (key != "XFA" || hadXfa || !ReferenceEquals(was.Parts[0].Of, of)) of.Entries[key] = value;
            }
            if (was.InCatalog is null) _target.CatalogAsItIs.Remove("AcroForm"); else _target.CatalogAsItIs["AcroForm"] = was.InCatalog;
            _target._missingFormNames = was.Missing;
            _target._form = null;
            _target.FieldListsChanged++;
        }

        private void Bring(List<(PdfPage From, PdfRef Ref, PdfDictionary Dict)> copies)
        {
            _putInThisCall.Clear();
            // A call that fails half way leaves fields that have arrived and were not looked at.
            int left = _settled;
            _settled = -1;
            _arriving.Clear();
            _taken.Clear();
            // What waits can only come now, in a source that is as it was opened, when a page of this call lists it.
            bool comes = _asOpened is null;
            foreach (var (from, _, _) in copies)
            {
                _importedPages.Add(from.Dict);
                // Each copy of a page has a list of annotations of its own, an empty one too: a link that is
                // added to one copy later must not show on the others.
                if (_first is not null && from.Dict["Annots"] is PdfRef list) _own[list] = true;
                if (from.Dict.GetArray("Annots") is not { } annotations) continue;
                // Counted before any of them is read: reading one may throw, and the page is imported all the same.
                if (_asOpened is not null)
                    foreach (var item in annotations.Items)
                        if (item is PdfRef listed) _brought[listed] = _brought.GetValueOrDefault(listed) + 1;
                foreach (var item in annotations.Items)
                {
                    // One that another page lists as well comes with the first of its pages that is imported.
                    if (item is PdfRef here && _asOpened is null) _elsewhere.Remove(here);
                    else if (item is PdfRef taken && _taken.Add(taken)) comes |= _waiting.Contains(taken);
                    if (item.Resolve() is not PdfDictionary annotation) continue;
                    _arriving.Add(annotation);
                    // A widget that is shown is taken up from a form that was read once: every field that comes is.
                    if (_shown.Add(annotation))
                    {
                        Known(annotation);
                        IndexFieldOf(annotation);
                    }
                    if (_first is not null) OwnAppearance(annotation);
                }
            }
            // What a call that was refused left behind. If this one needs it, it is asked for again.
            Drain(needed: false);
            // What waited for one of these pages is copied with it.
            for (int i = comes ? _held.Count - 1 : -1; i >= 0; i--)
            {
                if (Elsewhere(_held[i].From)) continue;
                _pending.Enqueue(_held[i]);
                _waiting.Remove(_held[i].From);
                _held.RemoveAt(i);
            }
            foreach (var (from, _, dict) in copies)
            {
                CopyResourcesAnew(from.Dict);
                foreach (var entry in from.Dict.Entries)
                {
                    // The page tree, article threads and tags belong to the document the page came from. So do the
                    // parts of a print job (/DPart, ISO 32000-2, 14.12): a part leads to all others, with what they say of whom they are for.
                    if (entry.Key is "Parent" or "B" or "StructParents" or "DPart") continue;
                    dict[entry.Key] = CopyInto(from.Dict, entry.Key == "Resources" ? WhatIsUsed(entry.Value, from.Dict, page: true) : entry.Value);
                }
            }
            Drain();
            BringFields(left);
        }

        // In the importer that makes the first copies: the resources, and the kinds of them, that were compared with their
        // copy and found in it, as they were then. Pages can share long lists, and each may come in a call of its own.
        private readonly Dictionary<PdfDictionary, Compared> _compared = new(ReferenceEqualityComparer.Instance);
        // How many copies this importer and the later ones have let go of. A list that names one is to name the next.
        private int _letGo;

        /// <summary>A list that its copy holds: the copy and how many entries it had, the entries of the list, and how often the source had been touched and a copy let go of.</summary>
        private sealed record Compared(PdfDictionary Copy, int CopyCount, KeyValuePair<string, PdfObject>[] Entries, int Touches, int LetGo);

        /// <summary>
        /// Whether a list and its copy are as they were when they were compared. What an entry holds itself, not by a
        /// reference, is not looked at: it is compared again once the source was asked for an object of it.
        /// </summary>
        private bool IsAsCompared(Compared seen, PdfDictionary now, PdfDictionary copy)
        {
            if (!ReferenceEquals(seen.Copy, copy) || copy.Entries.Count < seen.CopyCount || seen.Touches != _source.Touches
                || seen.LetGo != (_first ?? this)._letGo || now.Entries.Count != seen.Entries.Length) return false;
            int i = 0;
            foreach (var (key, value) in now.Entries)
                if (seen.Entries[i++] is var was && !(ReferenceEquals(was.Value, value) && was.Key == key)) return false;
            return true;
        }

        /// <summary>
        /// What is drawn on a page of the source is entered into its resources, which can be objects that were copied
        /// before. The content of the page would come with what was drawn, and the names it uses would lead nowhere
        /// (NUXPDF-162). So the resources, and each kind of them, are copied into a new place when they hold something
        /// that their copy lacks. The copy that is there stays as it is, with the pages that have it. What they name,
        /// the fonts and the pictures, is not copied again.
        /// </summary>
        private void CopyResourcesAnew(PdfDictionary page)
        {
            // Of a source that is as it was opened nothing can have changed.
            if (_asOpened is not null || page["Resources"] is not { } entry) return;
            // The kinds first: the copy of the resources lacks a kind that gets a new place.
            if (entry.Resolve() is PdfDictionary resources)
                foreach (var kind in resources.Entries.Values) ForgetIfChanged(kind);
            ForgetIfChanged(entry);
        }

        /// <summary>Lets go of the copy of a dictionary that holds more or something else now, so that it is copied anew when it is next asked for.</summary>
        private void ForgetIfChanged(PdfObject entry)
        {
            // An object can be only a reference to the dictionary: then all on the way there are copied anew.
            var way = new List<PdfRef>();
            for (; entry is PdfRef at && way.Count < PdfObject.LongestChain; entry = at.Value) way.Add(at);
            if (way.Count == 0 || entry is not PdfDictionary now || IsPage(now) || IsKnown(now)) return;
            // One whose place is empty was refused, and is asked for again as it is.
            if (PlaceOf(way[^1])?.Resolve() is not PdfDictionary copy) return;
            var first = _first ?? this;
            if (first._compared.TryGetValue(now, out var seen) && IsAsCompared(seen, now, copy)) return;
            _source.ListsCompared++;
            if (Holds(copy, now, 0))
            {
                first._compared[now] = new(copy, copy.Entries.Count, [.. now.Entries], _source.Touches, first._letGo);
                return;
            }
            first._letGo++;
            foreach (var at in way) if (!_map.Remove(at)) _first?._map.Remove(at);
        }

        /// <summary>What a reference of the source has in the target already: here, or in the importer that makes the first copies.</summary>
        private PdfObject? PlaceOf(PdfRef from) => _map.GetValueOrDefault(from) ?? _first?._map.GetValueOrDefault(from);

        /// <summary>Whether a copy has everything that one made now would have. What was put into it since does not matter.</summary>
        private bool Holds(PdfObject? copy, PdfObject from, int depth)
        {
            // Deeper than that nothing is copied, and what holds itself has no end: copying it anew refuses both.
            if (depth > PdfObject.MaxNesting) return false;
            return from switch
            {
                PdfRef named => PlaceOf(named) is { } place && ReferenceEquals(copy, place),
                PdfDictionary dict => copy is PdfDictionary have && dict.Entries.All(one => Holds(have[one.Key], one.Value, depth + 1)),
                PdfArray list => copy is PdfArray have && have.Count == list.Count && !list.Items.Where((item, i) => !Holds(have.Items[i], item, depth + 1)).Any(),
                PdfStream stream => (_first ?? this)._direct.TryGetValue(stream, out var held) && PlaceOf(held) is { } place && ReferenceEquals(copy, place),
                PdfString text => copy is PdfString have && have.Bytes.AsSpan().SequenceEqual(text.Bytes),
                // Names, numbers, booleans and null are the same object in the copy.
                _ => ReferenceEquals(copy, from),
            };
        }

        // ---- resources that pages share ----------------------------------------------------------------------

        // In the importer that makes the first copies: how many pages of the source have each list of resources, how many of
        // those are in the call that is running.
        private Dictionary<PdfObject, int> _lists = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<PdfObject, int> _listsHere = new(ReferenceEqualityComparer.Instance);
        private UsedResources _used = new();
        private readonly LongLists _long = new(shareInner: false);
        // The lists of the forms, fonts and appearances that were copied: see DrawingNames.
        private DrawingNames _met = new();
        // What the lists of all pages of the source have under each name, gone through for this call when a lacking name is first asked for.
        // Never kept for the next call: a program can put another form under a name in a list that it holds, and no sign of that reaches the document.
        private DrawingNames? _drawn;
        // What the lists of the pages of the source name, and what those lists name that only pages of the call have.
        private NamedByPages? _named;
        private readonly Dictionary<PdfObject, int> _namedHere = new(ReferenceEqualityComparer.Instance);
        private bool _toldOfLists;
        // The calls so far, in the importer that makes the first copies.
        private int _callOfLists;
        // The pages of the call, and what their lists have under each name: in the importer that makes the first copies.
        private List<PdfDictionary> _pagesHere = [];
        private DrawingNames? _namesHere;
        // The lists that this importer has cut for forms and fonts whose content draws under a name that the list lacks, by each such name: see MakeWhole.
        private readonly Dictionary<string, List<CutList>> _lacked = new(StringComparer.Ordinal);
        // The one that WhatIsUsed has just made, until the copy that gets it is there.
        private CutList? _cut;

        /// <summary>A list of its own that a form or a font got with less than it names, and what it does not have of it.</summary>
        private sealed class CutList(int call, PdfDictionary from, List<(string Kind, string Name, PdfObject Value)> left, IReadOnlyList<string> lacking)
        {
            public readonly int Call = call;
            public readonly PdfDictionary From = from;
            public readonly IReadOnlyList<string> Lacking = lacking;
            // What was left out, until the copy has it after all.
            public List<(string Kind, string Name, PdfObject Value)>? Left = left;
            // The copy of what draws with the list.
            public PdfDictionary? Holder;
        }

        /// <summary>Takes note of the copy that draws with a list that was cut.</summary>
        private void Got(CutList? cut, PdfDictionary holder)
        {
            _cut = null;
            if (cut is null || cut.Holder is not null) return;
            cut.Holder = holder;
            foreach (string name in cut.Lacking)
            {
                if (!_lacked.TryGetValue(name, out var those)) _lacked[name] = those = [];
                those.Add(cut);
            }
        }

        /// <summary>
        /// Gives forms and fonts of earlier calls the whole of their lists, at the end of a call. A form is copied once, with the
        /// entries of its list that it uses, and the pages of every later call draw the same copy. What it shows under a name
        /// that its list lacks is whatever the list of the page that draws it has there, and that can draw with the names of the
        /// form. In the call that copied the form, the name was followed through the lists as they were. A program that holds a
        /// list can put something else under the name between two calls, and no sign of that reaches the document. So in a
        /// later call from a source that is no longer as it was opened, a copy gets what was left out of its list as soon as a
        /// list of a page of the call has the name, or a list of anything that the call copied. Nothing that the copy has is
        /// changed, and no second copy is made. That is told, since more comes than the pages need: see <see cref="SayThatMoreCame"/>. What a list names is either copied in the call, and its list is among those,
        /// or it has its copy from an earlier call, which looked at it in the same way.
        /// </summary>
        /// <returns>Whether a list got something.</returns>
        private bool MakeWhole()
        {
            if (_lacked.Count == 0 || _source.AsOpened) return false;
            var first = _first ?? this;
            bool any = false;
            foreach (var lists in new[] { first._met, first._namesHere ??= _source.NamesOf(first._pagesHere) })
            {
                // Null where the lists name more than is gone through: then every name counts as found.
                var names = lists.Names();
                // The shorter of the two is gone through.
                if (names is not null && names.Count < _lacked.Count) foreach (string name in names) any |= MakeWhole(name, first._callOfLists);
                else foreach (string name in _lacked.Keys.ToList()) if (names?.Contains(name) != false) any |= MakeWhole(name, first._callOfLists);
            }
            return any;
        }

        /// <summary>
        /// Says, once in a call, that a form or a font of an earlier call got back what was left out of its list: that can be the picture
        /// of a page that was never imported, which nobody asked for (NUXPDF-200). A source in strict mode refuses the call instead.
        /// </summary>
        private void SayThatMoreCame(int call)
        {
            var first = _first ?? this;
            if (first._saidThatMoreCame == call) return;
            if (_source._log.Strict) throw PdfFormatException.Refusal(MoreRefused, null);
            first._saidThatMoreCame = call;
            _target._log.Note(PdfWarningKind.StreamNotDecoded, MoreCame, isRepair: true);
        }
        private int _saidThatMoreCame;
        private const string MoreWhy = "Pages were imported from a document that the program has taken a page or another object from, and may have changed since an earlier import. A form object, or a Type 3 font, that the earlier import brought draws under a name that its own list of resources lacks, and what stands under that name can be something else by now. ";
        private const string MoreHow = " To avoid that, import all the pages in one call, or import them before the program takes a page or another object from that document, or open that document again for the later import.";
        private const string MoreCame = MoreWhy + "So it got back everything that its list names in the file, and content of pages that were not imported can have come along: a picture that only such a page shows, for one." + MoreHow;
        private const string MoreRefused = MoreWhy + "It would get back everything that its list names in the file, and content of pages that were not imported could come along: a picture that only such a page shows, for one. So the import is refused, and what the earlier imports brought is as it was." + MoreHow +
            $" The document was opened with {nameof(PdfOpenOptions)}.{nameof(PdfOpenOptions.Strict)}, which refuses where NuxPdf would otherwise go on with a warning. Nothing in the file is damaged: without {nameof(PdfOpenOptions.Strict)} the import goes through, and {nameof(PdfDocument)}.{nameof(Warnings)} of the document that was imported into tells that more can have come.";

        private bool MakeWhole(string name, int call)
        {
            if (!_lacked.TryGetValue(name, out var cuts)) return false;
            bool any = false;
            int stay = 0;
            for (int i = 0; i < cuts.Count; i++)
            {
                var cut = cuts[i];
                // In the call that made it, the name was followed.
                if (cut.Call == call) { cuts[stay++] = cut; continue; }
                if (cut.Left is null) continue;
                var list = cut.Holder!["Resources"]?.Resolve();
                if ((list as PdfDictionary ?? (list as PdfStream)?.Dictionary) is { } whole)
                    foreach (var (kind, entry, value) in cut.Left)
                    {
                        var names = whole[kind]?.Resolve() as PdfDictionary;
                        if (names is null ? whole.ContainsKey(kind) : names.ContainsKey(entry)) continue;
                        // Before the first entry of the call comes back: a source in strict mode refuses here, and no copy is changed.
                        SayThatMoreCame(call);
                        if (names is null) whole[kind] = names = new PdfDictionary();
                        names[entry] = CopyInto(cut.From, value, levels: 2);
                    }
                cut.Left = null;
                any = true;
            }
            if (stay == 0) _lacked.Remove(name);
            else cuts.RemoveRange(stay, cuts.Count - stay);
            return any;
        }

        // The lists that were made in this call for fonts. A font can be in the very list that it names, and be no object of its own: the reference ends that ring.
        private readonly Dictionary<PdfObject, PdfRef> _listsOfFonts = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// Takes note of which lists of resources the pages of a call have, and which the other pages of the source, those
        /// that were removed from it too: what is in a list that both have is brought only as far as it is used.
        /// </summary>
        private void CountLists(List<PdfPage> pages)
        {
            _lists = _source.PagesOfLists();
            _listsHere.Clear();
            // What one call may read and look up is limited, and it reads anew what the program can have changed since the last one.
            _used = _source.ContentRead();
            _listsOfFonts.Clear();
            _callOfLists++;
            var here = pages.Select(page => page.Dict).Distinct<PdfDictionary>(ReferenceEqualityComparer.Instance).ToList();
            (_pagesHere, _namesHere) = (here, null);
            foreach (var page in here) UsedResources.Count(page, _listsHere);
            // A page can also have a list of its own that names what other pages show. With every page of the source in the call, nothing is of others.
            _namedHere.Clear();
            _toldOfLists = false;
            (_met, _drawn) = (new DrawingNames(), null);
            _glance = Math.Min(GlanceOfACall, (long)Glance * Math.Max(1, here.Count));
            _named = _source.NamedByItsPages();
            if (here.Count >= _named.Pages) _named = null;
            else if (here.Count > 0)
            {
                // Only the lists that no other page has are gone through: they are copied whole anyway. What the others name is of other pages.
                var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
                long steps = 0;
                foreach (var page in here) NamedByPages.Count(page, _lists, _namedHere, seen, ref steps, list => _listsHere.GetValueOrDefault(list) >= _lists.GetValueOrDefault(list));
            }
        }

        /// <summary>
        /// Whether a page that is not in the call names something in a list. Null when that is not known: after a look that was to
        /// end, or because it cannot be told, which is said once for a call.
        /// </summary>
        private bool? IsNamedElsewhere(PdfRef what, long until = long.MaxValue)
        {
            if (_named is null) return false;
            var named = _named.ByMoreThan(what, _namedHere.GetValueOrDefault(what), until);
            if (named is null && _named.Spent && !_toldOfLists)
            {
                _toldOfLists = true;
                _source.CannotTell(DrawingNames.Doubt(spent: true), _target);
            }
            return named;
        }

        // How much of the lists of the pages of a source is gone through, in all its calls, before the content is read instead: see NamesWhatOthersName.
        // It is this much for each page of the call, up to a hundred pages: one page is read sooner than the lists of a long file are counted,
        // and for many pages the count is less work than reading each.
        private const int Glance = 2_000, GlanceOfACall = 200_000;
        private long _glance = Glance;

        /// <summary>The kinds of a list that are the own of what draws with it and name something by a reference: only that can be of another page too.</summary>
        private List<string>? KindsOfItsOwn(PdfDictionary list)
        {
            List<string>? kinds = null;
            if (_named is null || IsElsewhere(list)) return null;
            foreach (string kind in NamedByPages.Kinds)
                if (list[kind] is { } entry && !IsElsewhere(entry) && list.GetDict(kind) is { } names && names.Entries.Values.Any(value => value is PdfRef)) (kinds ??= []).Add(kind);
            return kinds;
        }

        /// <summary>
        /// Whether a list of its own names something that a page which does not come names too: the pictures of all pages, in the
        /// files of some programs. Null when that is not known.
        /// </summary>
        /// <param name="list">The list.</param>
        /// <param name="kinds">Its kinds: see <see cref="KindsOfItsOwn"/>.</param>
        /// <param name="glance">
        /// Whether to go through no more than 2,000 entries of the lists for each page of the call, and 200,000 at most. Where the pages name the same, the second
        /// list tells. Where they name nothing of each other, every list is needed for the first page, and beyond that many it is less work to see that the page uses all that it names.
        /// </param>
        private bool? NamesWhatOthersName(PdfDictionary list, List<string> kinds, bool glance)
        {
            long until = glance ? _glance : long.MaxValue;
            foreach (string kind in kinds)
                foreach (var value in list.GetDict(kind)!.Entries.Values)
                    if (value is PdfRef named && IsNamedElsewhere(named, until) is not false and var elsewhere) return elsewhere;
            return false;
        }

        /// <summary>Whether a page that is not in the call that is running has a list of resources. It is given as it stands where it is named.</summary>
        private bool IsElsewhere(PdfObject list)
        {
            // It is about to be copied, so nothing is read here for the first time that would not be. A reference that was not read leads nowhere yet.
            list.Resolve();
            for (int steps = 0; steps <= PdfObject.LongestChain; steps++)
            {
                if (_lists.TryGetValue(list, out int pages) && pages > _listsHere.GetValueOrDefault(list)) return true;
                if (list is not PdfRef { AsRead: { } next }) break;
                list = next;
            }
            return false;
        }

        /// <summary>
        /// The resources to copy for something that draws. Where a page that does not come has them as well, that is a
        /// new list with what is used of them, made for this copy alone (for a font, for this call): it is in no map, as the next page that comes
        /// uses something else. What it names is copied once, like everything. Otherwise it is what was given.
        /// </summary>
        /// <param name="entry">The entry that gives the resources.</param>
        /// <param name="by">What draws with them.</param>
        /// <param name="page">That is a page.</param>
        private PdfObject WhatIsUsed(PdfObject entry, PdfObject by, bool page = false)
        {
            var first = _first ?? this;
            _cut = null;
            if (first._listsOfFonts.TryGetValue(by, out var made)) return made;
            bool refused = true;
            try
            {
                var list = entry.Resolve() as PdfDictionary ?? (entry.Resolve() as PdfStream)?.Dictionary;
                if (!page) first._met.Add(list);
                if (list is null) { refused = false; return entry; }
                // Whether a page that does not come has the list, or one kind of it; and for a list of its own, whether one names something in it.
                bool shared = first.IsElsewhere(list) || UsedResources.Kinds.Any(kind => list[kind] is { } names && first.IsElsewhere(names));
                var own = first.KindsOfItsOwn(list);
                bool? ofOthers = own is null ? false : first.NamesWhatOthersName(list, own, glance: true);
                if (!shared && ofOthers == false) { refused = false; return entry; }
                UsedResources.Users? found = null;
                UsedResources.Users Find()
                {
                    var users = found = first._used.Of(list);
                    if (page) users.Page((PdfDictionary)by);
                    else
                    {
                        users.Holder(by);
                        // What it draws under a name that the list lacks can draw with the list.
                        users.Doubt ??= users.FollowMissingNames(first._met, first._drawn ??= _source.NamesThatDraw());
                    }
                    return users;
                }
                var names = page ? _source.UsedBy((PdfDictionary)by, list, annotations: true, Find) : new UsedNames(Find());
                // A list that names nothing of other pages comes as it is, whatever its content is like: that is known before a doubt is told.
                if (!shared && names.Doubt is not null && (ofOthers ??= first.NamesWhatOthersName(list, own!, glance: false)) != true) { refused = false; return entry; }
                if (names.Doubt is { } doubt) _source.CannotTell(doubt, _target);
                // Only from the kinds that other pages have too: what is unused in one that only this page has is its own, and stays as it is.
                var used = names.Doubt is null ? UsedResources.Without(list, names, first.IsElsewhere) : null;
                if (names.Doubt is null && own is not null)
                {
                    // From a list of its own, only what a page that does not come names too: the rest is its own, used or not.
                    // What is used under another name comes along in any case, so nothing is asked about it.
                    var named = new HashSet<string>(names.Names, StringComparer.Ordinal);
                    var inUse = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
                    foreach (string kind in own)
                        foreach (var (name, value) in list.GetDict(kind)!.Entries) if (value is PdfRef && named.Contains(name)) inUse.Add(value);
                    // Where the lists of the pages are too long to tell it of every entry, which is told of, the list stays whole.
                    bool told = true;
                    List<(string Kind, PdfDictionary Some)>? less = null;
                    foreach (string kind in own)
                        if (NamedByPages.Without(list.GetDict(kind)!, named, one => !inUse.Contains(one) && first.IsNamedElsewhere(one) is var elsewhere && (told &= elsewhere is not null) && elsewhere == true) is { } some) (less ??= []).Add((kind, some));
                    if (told && less is not null)
                    {
                        // What it draws under a name that it lacks is not its own, and can be another thing in a later call: see MakeWhole.
                        List<(string, string, PdfObject)>? left = !page && found?.Lacking.Count > 0 ? [] : null;
                        foreach (var (kind, some) in less)
                        {
                            (used ??= new PdfDictionary(list))[kind] = some;
                            if (left is not null) foreach (var (name, value) in list.GetDict(kind)!.Entries) if (!some.ContainsKey(name)) left.Add((kind, name, value));
                        }
                        if (left is { Count: > 0 }) _cut = new CutList(first._callOfLists, list, left, found!.Lacking);
                    }
                }
                refused = false;
                // NUXPDF-140. A list can be one of its own kinds, and a name that is used is then the whole list, with what other pages show.
                if (_stays is null && shared && names.Doubt is null && UsedResources.Kinds.Any(kind => list.GetDict(kind) is { } those && names.Names.Any(name => those[name] is PdfRef one && first.IsElsewhere(one))))
                    _target._log.Note(PdfWarningKind.StreamNotDecoded, UsedResources.KeptBeside);
                if (used is null) return entry;
                // Other pages may take the same of it.
                foreach (var (kind, some) in used.Entries.ToList()) if (some is not PdfRef) used[kind] = first._long.Once(list[kind]!.Resolve(), some, _source.Touches, _source.AsOpened);
                // There are eight kinds, and any number of entries that mean nothing.
                var all = used.Entries.Count > 100 ? first._long.Once(list, used, _source.Touches, _source.AsOpened) : used;
                if (!page && by is PdfDictionary) return first._listsOfFonts[by] = all as PdfRef ?? new PdfRef(all);
                return all;
            }
            // As in Enter: a later call that leads here is refused as well.
            finally { if (refused) NotFilled(); }
        }

        /// <summary>
        /// Whether the resources of a form (/DR) are those of pages that do not come, and hold more than fonts. What uses them
        /// are the words of settings and appearances that a viewer makes, so nothing is taken out of them.
        /// </summary>
        private bool HasListsOfPages(PdfDictionary resources) =>
            UsedResources.Kinds.Any(kind => kind != "Font" && resources[kind] is { } names && resources.GetDict(kind) is { Entries.Count: > 0 } && (_first ?? this) is var first && (first.IsElsewhere(resources) || first.IsElsewhere(names)));

        /// <summary>Takes note of a page of the source. Its annotations stay behind until the page itself is imported.</summary>
        private void Meet(PdfDictionary page, HashSet<PdfArray>? lists)
        {
            _source.PagesAskedByImports++;
            _sourcePages.Add(page);
            if (_importedPages.Contains(page) || page.GetArray("Annots") is not { } annotations || lists?.Add(annotations) == false) return;
            foreach (var item in annotations.Items)
                if (item is PdfRef annotation) _elsewhere.Add(annotation);
        }

        private bool IsPage(PdfObject value) =>
            value is PdfDictionary dict && ((_asOpened?.Pages ?? _sourcePages).Contains(dict) || dict.GetName("Type") is "Page" or "Pages");

        /// <summary>
        /// Whether what a file lists as an annotation of a page is one. A file can list anything there, a font
        /// that another page uses for one. What says that it is something else is not an annotation, and what
        /// does not say what it is counts as one.
        /// </summary>
        private static bool IsAnnotation(PdfDictionary dict) => dict.GetName("Type") is null or "Annot" || dict.ContainsKey("Rect");

        /// <summary>
        /// Whether an importer that makes later copies has an object for itself. It has the annotations of the
        /// pages, their appearances and the fields, and whatever leads to one of those or to a page: an action
        /// that goes to a page, for one, goes to another page in each copy. Everything else it takes from the
        /// first importer. Page content, fonts and images are of that kind, which is what keeps a file with
        /// many copies of a page small.
        /// </summary>
        private bool Own(PdfRef asked)
        {
            if (_own.TryGetValue(asked, out bool known)) return known;
            if (BelongsToAPage(asked)) return _own[asked] = true;
            // Everything it leads to is looked at, as far as what is known already and what belongs to a page.
            // Then the answer goes back along the way that led there, so that a ring of objects does not matter.
            var reached = new List<PdfRef>();
            var namedBy = new Dictionary<PdfRef, List<PdfRef>>(ReferenceEqualityComparer.Instance);
            var seen = new HashSet<PdfRef>(ReferenceEqualityComparer.Instance) { asked };
            var open = new Stack<PdfRef>();
            var inside = new Stack<PdfObject>();
            // An array or a dictionary that holds itself has no end. So once an object has shown more parts than
            // any ordinary one has, each array and dictionary in it is gone into once only.
            var within = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
            int parts = 0;
            bool Once(PdfObject container, int entries) => (parts < 10_000 && (parts += entries) < 10_000) || within.Add(container);
            var own = new Stack<PdfRef>();
            open.Push(asked);
            while (open.TryPop(out var at))
            {
                reached.Add(at);
                if (BelongsToAPage(at)) { own.Push(at); continue; }
                if (parts >= 10_000) within = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
                parts = 0;
                inside.Push(at.Value);
                while (inside.TryPop(out var part))
                {
                    switch (part)
                    {
                        case PdfRef named:
                            if (_own.TryGetValue(named, out bool decided)) { if (decided) own.Push(at); break; }
                            if (!namedBy.TryGetValue(named, out var those)) namedBy[named] = those = new List<PdfRef>();
                            those.Add(at);
                            if (seen.Add(named)) open.Push(named);
                            break;
                        case PdfStream stream: inside.Push(stream.Dictionary); break;
                        case PdfDictionary dict when Once(dict, dict.Entries.Count): foreach (var value in dict.Entries.Values) inside.Push(value); break;
                        case PdfArray array when Once(array, array.Count): foreach (var item in array.Items) inside.Push(item); break;
                    }
                }
            }
            var leads = new HashSet<PdfRef>(ReferenceEqualityComparer.Instance);
            while (own.TryPop(out var next))
            {
                if (!leads.Add(next) || !namedBy.TryGetValue(next, out var those)) continue;
                foreach (var each in those) own.Push(each);
            }
            foreach (var each in reached) _own[each] = leads.Contains(each);
            return _own[asked];
        }

        /// <summary>A page of the source, an annotation of one, or a field.</summary>
        private bool BelongsToAPage(PdfRef reference)
        {
            if (reference.Value is not PdfDictionary dict) return false;
            if (IsPage(dict) || IsKnown(dict)) return true;
            return (Elsewhere(reference) || _shown.Contains(dict)) && IsAnnotation(dict);
        }

        /// <summary>
        /// The appearance of an annotation is its own in every copy of its page. A field that is filled in is
        /// drawn anew, and a program that draws it into the appearance it has must not draw on the other copies.
        /// What an appearance is drawn with, its fonts and images, is shared like that of the page.
        /// </summary>
        private void OwnAppearance(PdfDictionary annotation)
        {
            if (annotation["AP"] is not { } entry) return;
            if (entry is PdfRef whole) _own[whole] = true;
            if (entry.Resolve() is not PdfDictionary appearance) return;
            // The normal, the rollover and the down appearance: each one stream, or one stream for each state.
            foreach (var kind in appearance.Entries.Values)
            {
                if (kind is PdfRef one) _own[one] = true;
                else if (kind is PdfStream held) _own[Held(held)] = true;
                if (kind.Resolve() is not PdfDictionary states) continue;
                foreach (var state in states.Entries.Values)
                {
                    if (state is PdfRef each) _own[each] = true;
                    else if (state is PdfStream held) _own[Held(held)] = true;
                }
            }
        }

        private PdfObject Copy(PdfObject o)
        {
            switch (o)
            {
                case PdfRef r:
                    if (_stays?.Contains(r) == true) return PdfNull.Instance;
                    // The pages have their places in the first importer, and it has the copy of everything that
                    // the copies of a page share.
                    if (_first is not null && (IsPage(r.Value) || (!Mapped(r, out _) && !Own(r)))) return _first.Copy(r);
                    if (Mapped(r, out var mapped)) return mapped!;
                    // A stream that something held itself has its copy, under the reference that was made for it.
                    if (r.AsRead is PdfStream body && (_first ?? this)._direct.TryGetValue(body, out var held) && !ReferenceEquals(held, r))
                    {
                        var same = Copy(held);
                        _map[r] = same;
                        return same;
                    }
                    if (CopyOfFont(r) is { } ours)
                    {
                        _map[r] = ours;
                        return ours;
                    }
                    // The place is made now and filled in by Drain, so that a long chain of objects is not a deep
                    // chain of calls.
                    var place = new PdfRef(PdfNull.Instance);
                    _map[r] = place;
                    // What holds the stream itself gets this copy, also before the place is filled.
                    if (r.AsRead is PdfStream known) (_first ?? this)._direct.TryAdd(known, r);
                    IsPicture(r, place);
                    _pending.Enqueue((r, place));
                    return place;
                case PdfStream or PdfDictionary when _stays is not null && (StaysBehind(o) || IsTag(o)): return PdfNull.Instance;
                case PdfStream s when !ReferenceEquals(s, _filled):
                    // A stream that a dictionary or an array holds itself, which only a program can make: it is copied once,
                    // as it is saved once, and each place that holds it gets a reference to the copy.
                    return Copy(Held(s));
                case PdfStream s:
                    _filled = null;
                    // The copy remembers the file it came from: how much its data may unpack to, whether damage
                    // in it is refused, and its number there for a message. Damage that is found in it from now
                    // on is a matter of the document it is copied into.
                    _cut = null;
                    var entries = s.Dictionary["Resources"] is { } listed && WhatIsUsed(listed, s) is var used && !ReferenceEquals(used, listed)
                        ? new PdfDictionary(s.Dictionary) { ["Resources"] = used } : s.Dictionary;
                    var cut = _cut;
                    _cut = null;
                    var data = s.RawData;
                    if (_stays is not null && _source.WithoutNumbers(s) is { } without) (entries, data) = (PackedAnew(entries), without);
                    var copy = new PdfStream(CopyEntries(entries, ofStream: true), data) { Origin = s.Origin, OriginNumber = s.OriginNumber, Home = _target.Log };
                    Got(cut, copy.Dictionary);
                    return copy;
                case PdfDictionary d: return CopyEntries(d);
                case PdfArray a:
                    Enter(a, a.Count);
                    var na = new PdfArray(a.Items.Select(Copy));
                    _depth--;
                    return na;
                case PdfString t:
                    // Whoever holds a string can write to its bytes, so the two documents get an array each.
                    return new PdfString((byte[])t.Bytes.Clone(), t.Hex);
                default:
                    return o; // names, numbers, booleans and null cannot be changed
            }
        }

        /// <summary>
        /// The copy of a dictionary, which is not asked what it is: that of a stream can say anything of itself, an annotation for
        /// one, and viewers draw it as the picture or the form that it is.
        /// </summary>
        private PdfDictionary CopyEntries(PdfDictionary d, bool ofStream = false)
        {
            Enter(d, d.Entries.Count);
            var nd = new PdfDictionary();
            foreach (var (key, given) in d.Entries)
            {
                // What a link names there is a part of a print job, whatever it says of itself.
                if (PdfDocument.LeadsToPart(d, key)) continue;
                if (_stays is null && key is "StructParent" or "StructParents" && (ofStream || HasATag(d)) && IsTagNumber(given)) continue;
                // Of what is no stream, a Type 3 font draws with resources.
                var entry = key == "Resources" && d.ContainsKey("CharProcs") ? WhatIsUsed(given, d) : given;
                if (key == "Resources" && d.ContainsKey("CharProcs")) Got(_cut, nd);
                // A place that is given by its name is one of the source: the copy names the place itself (NUXPDF-253).
                if (_stays is null && (key == "Dest" && d.GetName("Subtype") == "Link" || key == "D" && d.GetName("S") == "GoTo")
                    && _source.PlaceNamed(given) is { } place) entry = place;
                if (_stays is null) nd[key] = Copy(entry);
                else if (WhatDraws(d, key, entry) is { } drawn) nd[key] = drawn;
            }
            _depth--;
            return nd;
        }

        /// <summary>
        /// Whether an entry is the number under which the tag tree of the source has the tag of what holds it (ISO 32000-1,
        /// 14.7.4.4). In the target the number is that of something else, or of nothing: a save gives those whose tags came along new ones.
        /// </summary>
        private static bool IsTagNumber(PdfObject value)
        {
            try { return value.Resolve() is PdfNumber; }
            // A source in strict mode refuses to give it. It is copied like any other entry, which refuses the call.
            catch (PdfFormatException refusal) when (refusal.IsRefusal) { return false; }
        }

        /// <summary>
        /// Whether a dictionary that is no stream is taken for an annotation or a field: one that a page lists or the form has, or that
        /// has a place on a page (/Rect) or says that it is an annotation. In any other an entry of that name can mean anything, and
        /// stays. What a program keeps for itself (/PieceInfo) is judged in the same way: a stream in it, or a dictionary with a /Rect, loses the entry.
        /// </summary>
        private bool HasATag(PdfDictionary dict) => _shown.Contains(dict) || dict.ContainsKey("Rect") || dict.GetName("Type") == "Annot" || IsKnown(dict);

        // The streams of the source that something holds itself, each with the reference that stands for it: in the importer that makes the first copies.
        private readonly Dictionary<PdfStream, PdfRef> _direct = new(ReferenceEqualityComparer.Instance);
        // The stream that Drain is copying into its place, which is the object itself and not something that holds it.
        private PdfStream? _filled;

        /// <summary>The reference that stands for a stream of the source which something holds itself: the one it has, where a reference to it was copied before.</summary>
        private PdfRef Held(PdfStream stream)
        {
            var direct = (_first ?? this)._direct;
            if (!direct.TryGetValue(stream, out var held)) direct[stream] = held = new PdfRef(stream);
            return held;
        }

        // The arrays and dictionaries that are being copied, each in the one before, and the outermost of them.
        private int _depth;
        private PdfObject? _outermost;
        // The place that Drain is filling.
        private (PdfRef From, PdfRef To)? _filling;

        /// <summary>Copies what is put into a dictionary that was made here for the copy of another.</summary>
        /// <param name="holder">The dictionary of the source it comes from, for the message of a refusal.</param>
        /// <param name="value">What is copied.</param>
        /// <param name="levels">How many arrays and dictionaries, one in another, the copy is inside.</param>
        private PdfObject CopyInto(PdfDictionary holder, PdfObject value, int levels = 1)
        {
            (_depth, _outermost) = (levels, holder);
            var copy = Copy(value);
            _depth = 0;
            return copy;
        }

        /// <summary>
        /// What Save would refuse is refused: an object that holds itself, which would use up the stack here too, or
        /// one that is nested too deep. The place of one that is refused is remembered as in <see cref="Drain"/>, so
        /// that a later call does not bring a page without it.
        /// </summary>
        private void Enter(PdfObject container, int entries)
        {
            if (_depth++ == 0) _outermost = container;
            if (_depth > IO.StackLeft.NotAskedUpTo)
            {
                try { IO.StackLeft.IsEnough(); }
                catch (PdfFormatException tooLittle) { (_first ?? this)._noStack = tooLittle; NotFilled(); throw; }
            }
            if (_depth < PdfObject.MaxNesting || entries == 0) return;
            NotFilled();
            throw (_first ?? this)._tooDeep = HoldsItself.Refusal(_outermost!, $"so {ThePageThatLeadsTo(_outermost!)} cannot be {(_stays is null ? "imported" : "drawn on another")}");
        }

        /// <summary>How a message names the page of the call that leads to an object, by its place in the source. Only what was read already is looked at.</summary>
        private string ThePageThatLeadsTo(PdfObject what)
        {
            var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
            var todo = new Stack<PdfObject>();
            foreach (var page in (_first ?? this)._pagesHere)
            {
                todo.Push(page);
                while (todo.TryPop(out var next))
                {
                    if (next is PdfRef reference) { if (reference.AsRead is { } read) todo.Push(read); continue; }
                    if (ReferenceEquals(next, what)) return _source._pages.FindIndex(one => ReferenceEquals(one.Dict, page)) is var at and >= 0 ? PdfWarningLog.Say($"page {at + 1}, which leads to it,") : "its page";
                    // Up the tree of the pages lie the others, and a link can lead to one.
                    if (next is not (PdfArray or PdfDictionary or PdfStream) || !ReferenceEquals(next, page) && IsPage(next) || !seen.Add(next)) continue;
                    if (next is PdfArray list) foreach (var item in list.Items) todo.Push(item);
                    else foreach (var value in (next as PdfDictionary ?? ((PdfStream)next).Dictionary).Entries.Values) todo.Push(value);
                }
            }
            return "its page";
        }

        /// <summary>What is being copied is refused: its place, if it has one, is remembered.</summary>
        private void NotFilled()
        {
            if (_filling is { } place) _refused[place.To] = place.From;
            (_depth, _filling) = (0, null);
        }

        /// <summary>Copies what has a place and is not there yet.</summary>
        /// <param name="needed">
        /// Whether something that is refused refuses the call. If not, its place is remembered and stays empty: see
        /// <see cref="AskAgainForWhatWasRefused"/>.
        /// </param>
        private void Drain(bool needed = true)
        {
            while (_pending.TryDequeue(out var next))
            {
                PdfObject value;
                try
                {
                    value = next.From.Value;
                    // An object that is only a reference to another: where that leads to no object, the source
                    // says so now, and null is copied.
                    if (value is PdfRef) { next.From.Resolve(); value = next.From.Value; }
                }
                catch (PdfFormatException refusal) when (refusal.IsRefusal)
                {
                    // A source in strict mode refuses to give the object. Its place is remembered: a later call
                    // whose pages lead to it is refused for it as well, and does not bring a page without it.
                    _refused[next.To] = next.From;
                    if (!needed) continue;
                    throw;
                }
                if (value is PdfDictionary dict)
                {
                    // A page that was not imported is not brought along by a link or a widget that names it. Its
                    // place stays empty, and is filled if the page is imported later.
                    if (IsPage(dict)) continue;
                    // Nor is a part of a print job.
                    if (_source.IsPartOfJob(dict)) continue;
                    // Nor is an annotation of such a page: a button can name a note on another page to hide it,
                    // and the note belongs to its own page. It waits for that page. A file can list anything as
                    // an annotation, a font that this page uses for one, so what says that it is something else
                    // is copied. What does not say what it is waits, even if this page uses it for something.
                    if (Elsewhere(next.From) && IsAnnotation(dict))
                    {
                        _held.Add(next);
                        _waiting.Add(next.From);
                        continue;
                    }
                    // A field with kids is copied by BringFields, which leaves out the kids that stay behind.
                    // Here it was reached through a second reference to it.
                    if (Known(dict) is { Group: not null } known) { next.To.Value = known.Group.Value; continue; }
                }
                _filling = next;
                // What holds this stream itself, from now on, gets the same copy.
                if ((_filled = value as PdfStream) is { } stream) (_first ?? this)._direct.TryAdd(stream, next.From);
                // An object of a file that is only a reference stays one, as a save of the file writes it: viewers do not all follow
                // such an object, and a page would show more, or less, than it did. What a program made is written as the object it leads to.
                if (value is PdfRef && next.From.File is not null) next.To.OnlyAReferenceInItsFile = true;
                try { NoteFont(next.To.Value = Copy(value)); }
                catch (Exception refusal) when (IsRefusal(refusal) && !needed)
                {
                    _refused[next.To] = next.From;
                    (_depth, _filling) = (0, null);
                    continue;
                }
                _filling = null;
                // Not one that was refused: it is noted when it comes after all.
                NoteLayer(value, next.To);
            }
            // What a later copy takes from the first importer is copied there.
            _first?.Drain(needed);
        }

        // The last refusal by Enter, in the importer that makes the first copies.
        private InvalidOperationException? _tooDeep;

        /// <summary>
        /// Whether an exception is a refusal: the one that <see cref="Enter"/> threw, or that of a source in strict mode.
        /// Both are about what the source holds. Any other, a defect of the library for one, is not caught here.
        /// </summary>
        private bool IsRefusal(Exception exception) => ReferenceEquals(exception, (_first ?? this)._tooDeep) || exception is PdfFormatException { IsRefusal: true } && !ReferenceEquals(exception, (_first ?? this)._noStack);

        // The last refusal because the thread has too little stack. It says nothing of the source, so nothing is left out for it: the call is refused.
        private PdfFormatException? _noStack;

        /// <summary>Copies a value into a dictionary that was made here, as <see cref="CopyInto"/> does. One that is refused is left out, unless it is needed.</summary>
        private bool Put(PdfDictionary into, string key, PdfDictionary holder, PdfObject value, int levels = 1, bool needed = false)
        {
            try { into[key] = CopyInto(holder, value, levels); }
            catch (Exception refusal) when (IsRefusal(refusal) && !needed) { _depth = 0; return false; }
            return true;
        }

        // ---- form fields ----

        /// <summary>
        /// Reads the source's form as it is now. It is read in every call, because fields and widgets may have
        /// been added to the source since the last one. What was copied in an earlier call keeps its copy.
        /// </summary>
        private void IndexForm()
        {
            _fields.Clear();
            _roots.Clear();
            _walked.Clear();
            _walkedLists.Clear();
            _sourceForm = _source.CatalogAsItIs.GetDict("AcroForm");
            // Any number of fields can have one text as their name.
            var names = new LongNames();
            if (_sourceForm?.GetArray("Fields") is { } fields)
                foreach (var item in fields.Items)
                {
                    // One that was met in an earlier call is among the tops, and its name is known.
                    if (item.Resolve() is PdfDictionary root && !_known.ContainsKey(root))
                    {
                        _tops.Add(item);
                        if (root.Get("T") is PdfString name && names.IsNew(name)) _sourceNames.Add(name.ToText());
                    }
                    Index(item, listed: true);
                }
            // A field that was taken off the form's list since it was met still gets the widgets that come.
            foreach (var top in _tops) Index(top, listed: false);
        }

        /// <summary>Records a field and everything beneath it, and gives each one that has kids a place for its copy.</summary>
        private void Index(PdfObject top, bool listed)
        {
            var open = new Stack<(PdfObject Item, Field? Parent, int Index, int Depth)>();
            open.Push((top, null, 0, 0));
            while (open.Count > 0)
            {
                var (item, parent, index, depth) = open.Pop();
                // One that is listed twice, or that leads back to itself, is taken where it was met first.
                // Of a form that was read once, every field was walked: the ones it lists, and the ones met here before.
                if (item.Resolve() is not PdfDictionary dict || (_form is null ? !_walked.Add(dict) : IsKnown(dict))) continue;
                bool met = _known.TryGetValue(dict, out var field);
                if (!met) NoteSignature(dict);
                if (!met) _known[dict] = field = new Field { Dict = dict, Item = item, Order = _form is null ? 0 : _form.Nodes.Count + _unlisted++ };
                field!.Parent = parent;
                field.Index = index;
                field.Listed = listed;
                field.KidCount = 0;
                field.Kids.Clear();
                _fields.Add(field);
                if (parent is null) _roots.Add(field); else parent.Kids.Add(field);
                if (field.Cut) continue;

                var kids = dict.GetArray("Kids") is { Count: > 0 } some ? some : null;
                if (field.Group is null && kids is not null && field.Filled && depth < MaxDepth && field.Copy?.Value is PdfDictionary whole)
                {
                    // It was copied whole in an earlier call, when it listed no kids. That copy becomes the
                    // copy of the group, and gets the kids that come along.
                    field.Group = field.Copy;
                    field.Copy = null;
                    field.Made = true;
                    whole["Kids"] = new PdfArray();
                }
                if (field.Group is null && (kids is null || field.Filled))
                {
                    // Whatever names this field, a button that resets it for one, finds an empty place for as
                    // long as the field has not come along with a page.
                    if (met || item is not PdfRef leaf) continue;
                    if (_map.TryGetValue(leaf, out var have) && have is PdfRef copied) { field.Copy = copied; field.Filled = true; }
                    else _map[leaf] = field.Copy = new PdfRef(PdfNull.Instance);
                    continue;
                }
                if (field.Group is null)
                {
                    if (depth >= MaxDepth)
                    {
                        // Too deep to follow. Neither it nor what is beneath it comes along, whatever names them.
                        field.Cut = true;
                        if (!met && item is PdfRef self) _map[self] = new PdfRef(PdfNull.Instance);
                        continue;
                    }
                    // It may have been met without kids in an earlier call. What named it then has its place,
                    // and finds the copy there.
                    field.Group = field.Copy ?? new PdfRef(PdfNull.Instance);
                    field.Group.Value = new PdfDictionary();
                    field.Copy = null;
                    if (item is PdfRef reference) _map[reference] = field.Group;
                }
                if (kids is null || depth >= MaxDepth) continue;
                field.KidCount = kids.Count;
                if (_walkedLists.Add(kids)) for (int i = kids.Count - 1; i >= 0; i--) open.Push((kids.Items[i], field, i, depth + 1));
            }
        }

        /// <summary>
        /// A widget names the field it belongs to. Copying that field as it stands would bring every widget of it
        /// along, so a field the form does not list is recorded like the others before anything is copied.
        /// </summary>
        private void IndexFieldOf(PdfDictionary annotation)
        {
            if (annotation["Parent"] is not { } above || above.Resolve() is not PdfDictionary at || IsKnown(at)) return;
            // Up to the highest field that is not recorded yet and lists kids. What is above that one lists
            // none, or is recorded already.
            PdfObject item = above;
            PdfObject? top = null;
            for (int steps = 0; ; steps++)
            {
                if (at.GetArray("Kids") is { Count: > 0 }) top = item;
                if (at["Parent"] is not { } next || next.Resolve() is not PdfDictionary up || IsKnown(up)) break;
                if (steps >= MaxDepth)
                {
                    // Too far up to follow: the widget comes without the field it names.
                    if (above is PdfRef named) _map.TryAdd(named, new PdfRef(PdfNull.Instance));
                    return;
                }
                item = next;
                at = up;
            }
            if (top is null) return;
            _tops.Add(top);
            Index(top, listed: false);
        }

        private static string? TypeOf(Field field)
        {
            for (var at = field; at != null; at = at.Parent)
                if (at.Dict.GetName("FT") is { } type) return type;
            return null;
        }

        /// <summary>The copy of a field that comes along. One without kids is copied here, the first time it is asked for.</summary>
        private PdfRef CopyOf(Field field)
        {
            if (field.Group is not null) return field.Group;
            if (!field.Filled)
            {
                field.Filled = true;
                // Listed through a reference, as fields should be, or written out in the list itself.
                if (field.Copy is not null) _pending.Enqueue(((PdfRef)field.Item, field.Copy));
                else _pending.Enqueue((new PdfRef(field.Dict), field.Copy = new PdfRef(PdfNull.Instance)));
            }
            return field.Copy!;
        }

        /// <summary>
        /// Puts into a list those of the given fields that are not in it, in the order of the source and next to
        /// the ones from the same source that are there. One that was put there before and has been taken out
        /// since, with a page that was removed, is put back only when a page that shows it is imported again.
        /// </summary>
        /// <remarks>
        /// With <paramref name="settled"/> the list is as this importer left it, and <paramref name="kept"/> are
        /// only the fields that arrive: every field it placed is there, in the order of the source, from the
        /// place its run says. The new ones go in between, which is what making the list anew comes to.
        /// With <paramref name="nothingThere"/> nothing of this importer is in the list.
        /// </remarks>
        private bool Place(List<PdfObject> list, List<Field> kept, Run? run = null, bool settled = false, bool nothingThere = false)
        {
            if (!kept.Exists(field => !field.Placed || field.Arrives)) return false;
            bool added = false;
            if (settled)
            {
                if (run!.Fields.Count == 0) run.At = list.Count;
                foreach (var field in kept)
                {
                    var item = CopyOf(field);
                    _placed.Add(item);
                    if (field.Placed) continue;
                    list.Insert(run.At + InOrder(run.Fields, field), item);
                    _putInThisCall.Add((list, item));
                    field.Placed = added = true;
                }
                return added;
            }
            var present = new HashSet<PdfObject>(nothingThere ? [] : list, ReferenceEqualityComparer.Instance);
            var ours = new List<PdfObject>(kept.Count);
            var theirs = run is null ? null : new List<Field>(kept.Count);
            foreach (var field in kept)
            {
                var item = CopyOf(field);
                if (!present.Contains(item))
                {
                    if (field.Placed && !field.Arrives) continue;
                    _putInThisCall.Add((list, item));
                    added = true;
                }
                field.Placed = true;
                _placed.Add(item);
                ours.Add(item);
                theirs?.Add(field);
            }
            if (!added) return false;
            // What is in the list from an earlier call and is not among these fields now stays where it is.
            int at = nothingThere ? -1 : list.FindIndex(_placed.Contains);
            if (!nothingThere)
            {
                var moved = new HashSet<PdfObject>(ours, ReferenceEqualityComparer.Instance);
                list.RemoveAll(moved.Contains);
            }
            at = at < 0 ? list.Count : Math.Min(at, list.Count);
            list.InsertRange(at, ours);
            if (run is not null) (run.Fields, run.At) = (theirs!, at);
            return true;
        }

        /// <summary>
        /// Brings along the fields that are shown on the pages imported so far. A field shown on several pages
        /// comes with the widgets on those pages only. A field that is not shown anywhere belongs to no page: it
        /// comes along once every page of the source has been imported.
        /// </summary>
        /// <remarks>
        /// It looks at every field there is. Only when the lists of the target are as this importer left them
        /// (<paramref name="left"/>, <see cref="OnlyImportedInto"/>) and the form of the source was read once,
        /// it looks at the fields that arrive now and the ones above them: nothing has changed for the others. A page a call into one document otherwise cost the square of the fields.
        /// </remarks>
        private void BringFields(int left)
        {
            bool changed = false, fresh = _placed.Count == 0;
            // Merging thousands of forms, each a source of its own: what is at the top of the form of the target is not gone through for each.
            TopNames? top = null;
            var arrived = new List<PdfDictionary>();
            // The pages are counted first: fewer imported than there are cannot be all of them, and asking each
            // page in every call was half the square of the pages again.
            bool everyPage = _importedPages.Count >= _source._pages.Count && _source._pages.TrueForAll(page => ++_source.PagesAskedByImports > 0 && _importedPages.Contains(page.Dict));
            // Then the fields that no page shows come too: all of a form that was read once are taken up for it.
            if (everyPage && _form is { } read)
                foreach (var node in read.Nodes) TakeUp(node);
            // Every field is looked at, too, when the last page has come: then the fields that no page shows come.
            bool asLeft = _target.OnlyImportedInto && left == _target.FieldListsChanged;
            bool settled = asLeft && _form is not null && !everyPage;
            // The fields to look at, each after the fields above it. Copying one can take up another of a form
            // that was read once, which does not come in this call: so not the list of them itself.
            // In a settled call: the ones that arrive and the ones above them. Every other field that comes is
            // in its list, and one with kids is looked at again when a kid of it arrives.
            var work = _form is null ? _fields : settled ? new List<Field>() : new List<Field>(_fields);
            if (settled)
            {
                var found = new HashSet<Field>();
                foreach (var annotation in _arriving)
                    for (var at = _known.GetValueOrDefault(annotation); at is not null && found.Add(at); at = at.Parent) work.Add(at);
                work.Sort((one, other) => one.Order.CompareTo(other.Order));
            }
            // Of each field that has others beneath it, in a settled call: the ones that come and are looked at.
            var beneath = settled ? new Dictionary<Field, List<Field>>() : null;

            _call++;
            // A name can have been written over in its own bytes since the last call.
            if (!_source.AsOpened || !_target.OnlyImportedInto) _texts.Forget();
            void Arrives(Field? field) { for (; field is not null && field.Call != _call; field = field.Parent) field.Call = _call; }
            foreach (var annotation in _arriving) Arrives(_known.GetValueOrDefault(annotation));

            // From the widgets up: every field comes after the fields above it in the list. One with kids
            // comes when one of them does, which stays so for a form that was read once.
            foreach (var field in work)
            {
                if (field.Group is null) continue;
                field.Arrives = false;
                field.Kept &= settled;
            }
            for (int i = work.Count - 1; i >= 0; i--)
            {
                var field = work[i];
                if (!field.Cut && field.Group is null)
                {
                    // A widget of a page that was not imported has a place on that page and stays with it. That
                    // holds for a page that was removed from the source too, which is never imported.
                    field.Kept |= _shown.Contains(field.Dict) || (everyPage && !field.Dict.ContainsKey("Subtype") && !field.Dict.ContainsKey("Rect"));
                    field.Arrives = field.Kept && (!field.Placed || _arriving.Contains(field.Dict));
                    if (field.Kept && everyPage && !_shown.Contains(field.Dict)) Arrives(field);
                }
                if (field.Parent is not { } above) continue;
                above.Kept |= field.Kept;
                above.Arrives |= field.Arrives;
                if (beneath is null || !field.Kept) continue;
                if (!beneath.TryGetValue(above, out var those)) beneath[above] = those = new List<Field>();
                those.Add(field);
            }

            foreach (var field in work)
            {
                if (!field.Kept || field.Group is null) continue;
                var copy = (PdfDictionary)field.Group.Value;
                if (!field.Made)
                {
                    // One of a call that was refused can lack something. It is asked for when the field arrives again.
                    bool whole = true;
                    foreach (var entry in field.Dict.Entries)
                        if (entry.Key is not ("Kids" or "Parent") && !copy.ContainsKey(entry.Key) && !(entry.Key is "StructParent" or "StructParents" && IsTagNumber(entry.Value))) whole &= Put(copy, entry.Key, field.Dict, entry.Value, needed: field.Call == _call);
                    if (field.Parent?.Group is { } above) copy["Parent"] = above;
                    if (!copy.ContainsKey("Kids")) copy["Kids"] = new PdfArray();
                    field.Made = whole;
                }
                if (copy["Kids"] is not PdfArray kids) continue; // taken away since
                if (_form is not null) field.Run ??= new Run();
                var coming = beneath is null ? field.Kids.FindAll(kid => kid.Kept) : beneath.GetValueOrDefault(field);
                if (coming is null || !Place(kids.Items, coming, field.Run, settled)) continue;
                changed = true;
                TrimOptions(field, copy, kids);
            }

            var roots = (settled ? work : _roots).FindAll(root => root.Parent is null && root.Listed && root.Kept);
            if (roots.Exists(root => !root.Placed || root.Arrives))
            {
                foreach (var root in roots) CopyOf(root);
                // Not needed, here and below: what an arriving page or field leads to is asked for at the end.
                Drain(needed: false);
                if ((_first ?? this) is { HasRefused: true } importer)
                {
                    // Before anything is put into the form: what the widgets that arrive are missing refuses the call,
                    // and a field that is missing itself, of a call that was refused before, stays out of the form.
                    importer.AskAgainForWhatWasRefused(_arriving.Select(_known.GetValueOrDefault).Where(field => field?.Copy is not null).Select(field => new PdfDictionary { ["Field"] = field!.Copy! }).ToList());
                    bool Lacks(Field field) => field.Group is null ? field.Copy?.Value is PdfNull : field.Kids.Exists(kid => kid.Kept && !kid.Cut && Lacks(kid));
                    roots.RemoveAll(root => root.Call != _call && !root.Cut && Lacks(root));
                }
                // The target was marked when the call began, and the form is not handed out here.
                NoteForm();
                var form = _target.CatalogAsItIs.GetOrCreateDict("AcroForm");
                if (form.GetArray("Fields") is not { } fields) form["Fields"] = fields = new PdfArray();
                _target.FindMissingFormNames(form);
                if (fresh && _form is not null && _target.OnlyImportedInto) top = _target._topNames is { } known && known.Lists == _target.FieldListsChanged ? known : _target._topNames = new(fields.Items);
                // Nothing of an importer that has placed nothing is in the list.
                var present = settled ? null : new HashSet<PdfObject>(top is null ? fields.Items : [], ReferenceEqualityComparer.Instance);
                // Names that fields of other documents, or of the target itself, have at the top of the form.
                // In a settled call they are the ones that were there when this importer last looked.
                var taken = settled ? _foreign : top?.Names;
                if (taken is null)
                {
                    _foreign = taken = new HashSet<string>();
                    var names = new LongNames();
                    foreach (var item in fields.Items)
                        if (!_placed.Contains(item) && item.Resolve() is PdfDictionary other && other.Get("T") is PdfString name && names.IsNew(name)) taken.Add(name.ToText());
                }
                // The name for each long one, by its text: it is looked for once, and is one object where it is another.
                var named = new Dictionary<string, (string Name, PdfString Text, PdfObject? Has)>(ReferenceEqualityComparer.Instance);
                foreach (var root in roots)
                {
                    // Only the ones that are put into the list now. In a settled call the list has what was placed.
                    if ((present?.Contains(CopyOf(root)) ?? root.Placed) || (root.Placed && !root.Arrives)) continue;
                    if (CopyOf(root).Resolve() is not PdfDictionary copy) continue;
                    if (_texts.Of(root.Dict.Get("T") as PdfString) is { } name)
                    {
                        if (name.Length <= 1000)
                        {
                            if (NameFor(name, taken, top) is var chosen && copy.GetText("T") != chosen) copy.SetText("T", chosen);
                        }
                        else
                        {
                            if (!named.TryGetValue(name, out var known))
                            {
                                string has = NameFor(name, taken, top);
                                named[name] = known = (has, PdfString.FromText(has), null);
                            }
                            var had = copy.Get("T");
                            if (had is null || !ReferenceEquals(had, known.Has))
                            {
                                if (_texts.Of(had as PdfString) == known.Name) named[name] = known with { Has = had }; else copy["T"] = Shared(known.Text);
                            }
                        }
                    }
                    // What the fields took from their own form they keep, whatever the target's form says.
                    foreach (var key in FormDefaults)
                        if (!copy.ContainsKey(key) && _sourceForm![key] is { } value)
                            if (value is PdfString { Bytes.Length: > 1000 } text) copy[key] = Shared(text); else Put(copy, key, _sourceForm, value, needed: root.Call == _call);
                    // A form that does not say how text is aligned has it at the left.
                    if (!copy.ContainsKey("Q") && form.GetInt("Q") != 0 && TypeOf(root) is not ("Btn" or "Sig")) copy.Set("Q", 0);
                    if (top is not null) arrived.Add(copy);
                }
                bool first = fields.Count == 0;
                // Asked before the first field comes: after that nothing tells the form's own fields from imported ones.
                if (FormAsRead.OnlyXfa(_target, form)) _target.FormWasOnlyXfa = true;
                if (Place(fields.Items, roots, _form is null ? null : _rootRun, settled, nothingThere: top is not null))
                {
                    CopyFormSettings(form, first);
                    FormAsRead.XfaIsBehind(_target, form, FormAsRead.XfaLacksImported);
                    if (_target.FormWasOnlyXfa) _target.Log.Note(PdfWarningKind.XfaFormNotRead, FormAsRead.XfaBesideImported);
                    changed = true;
                }
            }

            // Whatever became of the source's form between two calls, an annotation of an imported page is
            // copied with its page.
            foreach (var annotation in _arriving)
                if (Known(annotation) is { Group: null, Cut: false } field) CopyOf(field);
            Drain(needed: false);
            NameResources(work);
            if (changed)
            {
                _target._form = null;
                _target.FieldListsChanged++;
                if (top is not null)
                {
                    foreach (var copy in arrived) top.Add(copy);
                    top.Lists = _target.FieldListsChanged;
                }
            }
            if (_form is null) return;
            // The lists are as the runs say if they were so before, or if nothing of this importer was in any.
            if ((asLeft || fresh) && _target.OnlyImportedInto) _settled = _target.FieldListsChanged;
        }

        /// <summary>
        /// Two documents can each bring a field of the same name, and a viewer would take them for one field with
        /// one value. The one that comes later gets a number after its name: name_2, name_3 and so on.
        /// </summary>
        /// <param name="name">The name in the source.</param>
        /// <param name="taken">The names that are taken.</param>
        /// <param name="top">The same names, where they are those of the target.</param>
        private string NameFor(string name, HashSet<string> taken, TopNames? top)
        {
            if (_names.TryGetValue(name, out var chosen) && !taken.Contains(chosen)) return chosen;
            chosen = name;
            for (int n = top?.FirstFree(name) ?? 2; taken.Contains(chosen) || (chosen != name && ((_form?.Names ?? _sourceNames).Contains(chosen) || _given.ContainsKey(chosen))); n++)
                chosen = name + "_" + n;
            if (_names.TryGetValue(name, out var before) && --_given[before] == 0) _given.Remove(before);
            _given[chosen] = _given.GetValueOrDefault(chosen) + 1;
            return _names[name] = chosen;
        }

        /// <summary>A text to put into a copy. A long one that may come into many is an object of its own, so that it is saved once.</summary>
        private PdfObject Shared(PdfString text)
        {
            if (text.Bytes.Length <= 1000) return text;
            // Whoever holds a string can write to its bytes, so the copy has its own, and in a later call it is looked at again.
            if (!_longTexts.TryGetValue(text, out var one) || (one.Call != _call && !((PdfString)one.Copy.Value).Bytes.AsSpan().SequenceEqual(text.Bytes)))
                one.Copy = new PdfRef(new PdfString((byte[])text.Bytes.Clone(), text.Hex));
            if (one.Call != _call) _longTexts[text] = (one.Copy, _call);
            return one.Copy;
        }

        /// <summary>
        /// The buttons of a radio group can have a list of values beside them, one for each button. When buttons
        /// stay behind, their values do too, so that each button that came along keeps its own.
        /// </summary>
        private void TrimOptions(Field group, PdfDictionary copy, PdfArray kids)
        {
            if (group.Dict.GetArray("Opt") is not { } options || options.Count != group.KidCount || TypeOf(group) != "Btn") return;
            var sources = new Dictionary<PdfObject, Field>(ReferenceEqualityComparer.Instance);
            foreach (var kid in group.Kids) if (kid.Kept) sources[CopyOf(kid)] = kid;
            var trimmed = new PdfArray();
            foreach (var item in kids.Items)
            {
                if (!sources.TryGetValue(item, out var kid)) return;
                trimmed.Add(CopyInto(group.Dict, options.Items[kid.Index], levels: 2));
            }
            copy["Opt"] = trimmed;
        }

        // How many dictionaries, one in another, hold what is put into the form of the target, into its resources and
        // into one kind of them, counted from the nearest object of its own. The last two are asked once the
        // dictionary is there: one that is made new is in the one that holds it, also where a reference led nowhere.
        private int InForm => _target.CatalogAsItIs["AcroForm"] is PdfRef ? 1 : 2;
        private int InResources(PdfDictionary form) => form["DR"] is PdfRef ? 1 : InForm + 1;
        private int InKind(PdfDictionary form, string kind) => form.GetDict("DR")![kind] is PdfRef ? 1 : InResources(form) + 1;

        /// <summary>
        /// Gives the target's form what the fields need from their own. What the target's form has stays: where that
        /// is something else than the source has under the same name, see <see cref="NameResources(List{Field})"/>.
        /// </summary>
        /// <param name="form">The form of the target.</param>
        /// <param name="first">The form had no fields before these.</param>
        private void CopyFormSettings(PdfDictionary form, bool first)
        {
            if (_sourceForm is not { } source) return;
            bool words = false;
            foreach (var key in FormDefaults)
                // Fields that are there and say nothing of their alignment have their text at the left, and keep it.
                if (!form.ContainsKey(key) && source[key] is { } value && (key != "Q" || first || source.GetInt(key) == 0))
                {
                    // What a field takes from here it has already. One that is refused is left out.
                    words |= Put(form, key, source, value, InForm) && key == "DA";
                }
            if (source.Get("NeedAppearances") is PdfBool { Value: true }) form["NeedAppearances"] = PdfBool.True;
            CopyFormResources(form, source);
            if (!words) return;
            Drain(needed: false);
            if (form.Get("DA") is not PdfString appearance) return;
            try
            {
                if (Renamed(appearance, (kind, name) => SoundNameInForm(form, kind, name)) is var named && !ReferenceEquals(named, appearance)) form["DA"] = named;
            }
            catch (Exception refusal) when (IsRefusal(refusal)) { form.Remove("DA"); }
        }

        /// <summary>
        /// The fonts and other resources that the fields' text settings name, where the target's form has nothing under
        /// their names. What is refused is left out: a field that names it asks for it, in <see cref="SoundNameInForm"/>.
        /// </summary>
        private void CopyFormResources(PdfDictionary form, PdfDictionary source)
        {
            if (source.GetDict("DR") is not { } resources) return;
            var first = _first ?? this;
            // In a list of its own (/DR), what a page that does not come names too, and that no page has brought.
            var ofOthers = first._named is not { } named || HasListsOfPages(resources) ? []
                : UsedResources.OnlyDrawn.SelectMany(kind => resources.GetDict(kind)?.Entries.Values.OfType<PdfRef>() ?? [])
                    .Where(one => PlaceOf(one) is null && named.ByMoreThan(one, first._namedHere.GetValueOrDefault(one)) == true).ToList();
            CopyThem(form, source, resources);
            // What is an object of its own is copied when its turn comes, and can be refused then: its entry would name nothing.
            Drain(needed: false);
            if (ofOthers.Exists(one => PlaceOf(one) is not null)) _target._log.Note(PdfWarningKind.StreamNotDecoded, UsedResources.KeptInTheForm);
            if (!first.HasRefused || form.GetDict("DR") is not { } copied) return;
            foreach (var kind in copied.Entries)
            {
                if (kind.Value.Resolve() is not PdfDictionary names) continue;
                foreach (var entry in names.Entries.ToList())
                    if (entry.Value is PdfRef place && first._later.Prepend(first).Any(importer => importer._refused.ContainsKey(place)))
                    {
                        NoteKind(names);
                        names.Remove(entry.Key);
                        LeftOut(kind.Key, entry.Key);
                    }
            }
        }

        // No field that came names it, or its page would have been refused. One that is added later finds nothing under the name.
        private void LeftOut(string kind, string name) =>
            _target._log.Note(PdfWarningKind.ObjectUnreadable, PdfWarningLog.Say($"The form of the document that pages were imported from has something among its resources (/DR) that cannot be copied, /{PdfForm.Cut(kind)} /{PdfForm.Cut(name)}: it is damaged, or nested deeper than a file is saved. It was left out of the form of this document. No field that came names it."));

        private void CopyThem(PdfDictionary form, PdfDictionary source, PdfDictionary resources)
        {
            if (HasListsOfPages(resources)) _target._log.Note(PdfWarningKind.StreamNotDecoded, UsedResources.KeptBeside);
            // One that a field which came before is missing is not given to it, but comes under another name.
            bool Clashes(PdfDictionary theirs, string kind) => _target._missingFormNames is not null && theirs.Entries.Any(entry => IsMissing(kind, entry.Key, entry.Value));
            if (form.GetDict("DR") is not { } have)
            {
                if (!resources.Entries.Any(kind => kind.Value.Resolve() is PdfDictionary theirs && Clashes(theirs, kind.Key)) && Put(form, "DR", source, source["DR"]!, InForm)) return;
                form["DR"] = have = new PdfDictionary();
            }
            foreach (var kind in resources.Entries)
            {
                if (kind.Value.Resolve() is not PdfDictionary theirs) continue;
                if (have.GetDict(kind.Key) is not { } ours)
                {
                    if (!Clashes(theirs, kind.Key) && Put(have, kind.Key, resources, kind.Value, InResources(form))) continue;
                    have[kind.Key] = ours = new PdfDictionary();
                }
                foreach (var entry in theirs.Entries)
                {
                    if (ours.ContainsKey(entry.Key) || IsMissing(kind.Key, entry.Key, entry.Value)) continue;
                    NoteKind(ours);
                    if (!Put(ours, entry.Key, theirs, entry.Value, InKind(form, kind.Key))) LeftOut(kind.Key, entry.Key);
                }
            }
        }
    }
}

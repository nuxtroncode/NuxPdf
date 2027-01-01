using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>A PDF document: create a new one, or open, change and merge existing ones.</summary>
/// <remarks>
/// A document holds memory and nothing else. A file is read to its end when it is opened, and is not kept open. So a
/// document does not have to be disposed, and <c>using var pdf = PdfDocument.Open("a.pdf");</c> works as well: see
/// <see cref="Dispose"/>.
/// <para>A document, with its pages and everything else that belongs to it, is for one thread at a time; which one makes no difference.
/// A call that draws, changes the document or saves it throws <see cref="InvalidOperationException"/> while such a call of another
/// thread runs, and changes nothing. So does asking for what can be changed: <see cref="Form"/>, <see cref="Outline"/>,
/// <see cref="Structure"/>, <see cref="Catalog"/>, <see cref="Trailer"/> and <see cref="PdfPage.Dictionary"/>. Other reading, such as
/// the size of a page, is not looked at. Any number of documents can be made at the same time.</para>
/// </remarks>
public sealed partial class PdfDocument : IDisposable
{
    private readonly List<PdfPage> _pages = new();
    // The page of each page dictionary of the document, kept as the pages are: a bookmark finds its page here.
    private readonly Dictionary<PdfDictionary, PdfPage> _pageOf = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfDictionary> _wasPage = new(ReferenceEqualityComparer.Instance);
    // Pages taken out with RemovePage. Saving cuts everything that would still carry them into the file.
    private readonly List<PdfDictionary> _removedPages = new();
    internal IReadOnlyList<PdfDictionary> PagesRemoved => _removedPages;
    private PdfOutline? _outline;
    private readonly Dictionary<PdfFontFace, FontBinding> _fonts = new();
    private readonly Dictionary<PdfImage, PdfRef> _images = new();
    // How often each long address was written for a link, and the action its links share from then on, if they do.
    private readonly Dictionary<string, (int Copies, PdfRef? Shared)> _longAddresses = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<double, PdfRef> _opacity = new();
    private readonly Dictionary<PdfDocument, Importer> _importers = new();
    private readonly Dictionary<PdfDocument, PlacedPages> _placedPages = new();
    // What a program has, one for the document, and the form as it was read, which is null as long as nothing asked for it and where there is none.
    private PdfForm? _formShown;
    private FormAsRead? _form;
    internal FormAsRead? FormAsRead => _form;

    /// <summary>
    /// The fields whose value does not show in full, those that were set to a value the form does not allow them, and those that a viewer may show empty.
    /// Kept here, as importing pages makes the form anew.
    /// </summary>
    internal readonly FormAsRead.FieldWarnings CutValues = new(PdfWarningKind.FieldValueCut), ValuesNotAllowed = new(PdfWarningKind.FieldValueNotAllowed), CutComments = new(PdfWarningKind.CommentTextCut),
        MayShowEmpty = new(PdfWarningKind.FieldMayShowEmpty);

    /// <summary>The places of fields whose value could not be drawn when it was set.</summary>
    internal readonly FormAsRead.FieldWarnings ValuesNotDrawn = new(PdfWarningKind.FieldNotDrawn);

    /// <summary>
    /// Set while NuxPdf has a form ask viewers to draw its fields (/NeedAppearances) and the file did not: the form, what it had under
    /// the key, and <see cref="FieldListsChanged"/> at that time.
    /// </summary>
    internal (PdfDictionary Form, PdfObject? Before, int Lists)? AskedViewers { get; set; }
    private PdfStructureTree? _structure;

    /// <summary>The trailer dictionary (holds /Root and /Info).</summary>
    [Experimental(LowLevel.Id, Message = LowLevel.Message)]
    public PdfDictionary Trailer { get { HandsOut(); return OwnTrailer; } }
    /// <summary>The document catalog, for low-level access.</summary>
    [Experimental(LowLevel.Id, Message = LowLevel.Message)]
    public PdfDictionary Catalog { get { HandsOut(); return OwnCatalog; } }

    /// <summary>The two for a property that reads or changes something in them, and hands neither to the program.</summary>
    internal PdfDictionary OwnTrailer { get { Touch(); PlaceLayers(); return TrailerAsItIs; } }
    internal PdfDictionary OwnCatalog { get { Touch(); PlaceLayers(); return CatalogAsItIs; } }
    /// <summary>
    /// The title, author, dates and other information about the document, to read or to change. A new document has
    /// the producer "NuxPdf" and the time it was made, and no title.
    /// </summary>
    public PdfDocumentInfo Info { get; }
    /// <summary>
    /// The pages in their order, the first at index 0. The list always shows the pages as they are now and cannot be
    /// changed itself: use <see cref="AddPage()"/>, <see cref="InsertPage"/>, <see cref="RemovePage"/>,
    /// <see cref="MovePage"/> and <see cref="ImportPages(PdfDocument, int, int)"/>.
    /// </summary>
    public IReadOnlyList<PdfPage> Pages => _pagesView ??= new PageView(_pages);

    /// <summary>
    /// What <see cref="Pages"/> hands out: the pages as they are at any time, in a view that cannot be changed. The
    /// list itself, handed out, could be cast back and changed without the document knowing (NUXPDF-97). It reads
    /// the list directly, so that indexing costs what it did, and it is a list that says it is read-only, so that
    /// whatever asks a list for its count or its last element in one step still does.
    /// </summary>
    private sealed class PageView(List<PdfPage> pages) : IReadOnlyList<PdfPage>, IList<PdfPage>
    {
        public PdfPage this[int index]
        {
            get
            {
                CheckPlaceOfAPage(index, pages.Count, nameof(index));
                return pages[index];
            }
        }
        PdfPage IList<PdfPage>.this[int index] { get => this[index]; set => throw ReadOnly(); }
        public int Count => pages.Count;
        public bool IsReadOnly => true;
        public bool Contains(PdfPage item) => pages.Contains(item);
        public int IndexOf(PdfPage item) => pages.IndexOf(item);
        public void CopyTo(PdfPage[] array, int arrayIndex) => pages.CopyTo(array, arrayIndex);
        public IEnumerator<PdfPage> GetEnumerator() => pages.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => pages.GetEnumerator();
        void ICollection<PdfPage>.Add(PdfPage item) => throw ReadOnly();
        void ICollection<PdfPage>.Clear() => throw ReadOnly();
        bool ICollection<PdfPage>.Remove(PdfPage item) => throw ReadOnly();
        void IList<PdfPage>.Insert(int index, PdfPage item) => throw ReadOnly();
        void IList<PdfPage>.RemoveAt(int index) => throw ReadOnly();
        private static NotSupportedException ReadOnly() => new($"The pages of a document are changed through the document: {nameof(AddPage)}, {nameof(InsertPage)}, {nameof(RemovePage)}, {nameof(MovePage)} and {nameof(ImportPages)}.");
    }

    // One for the document, made when it is first asked for.
    private PageView? _pagesView;

    /// <summary>The trailer and the catalog for what only reads them: asking for them is no sign that the document may have been changed.</summary>
    internal PdfDictionary TrailerAsItIs { get; }
    internal PdfDictionary CatalogAsItIs { get; }

    /// <summary>
    /// True for a document that was opened from a file, for as long as nothing can have changed its pages or the
    /// annotations they list. Once false it stays false: an object that was handed out can be changed at any
    /// time after. An import reads the pages of such a source once (<see cref="PagesAsOpened"/>) where it
    /// otherwise reads them in every call (NUXPDF-97).
    /// <para>It is decided by marks (<see cref="Touch"/>), so every way to an object of the document has to leave
    /// one. Of the document: <see cref="Catalog"/>, <see cref="Trailer"/>, <see cref="Form"/>, <see cref="Outline"/>,
    /// <see cref="Structure"/>, setting <see cref="Language"/> or <see cref="PrintScaling"/>, adding, removing or
    /// moving a page, importing into it, saving it. Of a page: <see cref="PdfPage.Dictionary"/>, its reference
    /// (<see cref="PdfPage.Ref"/>, which a link or a bookmark takes to lead to the page), a drawing
    /// surface, a link, setting its size or rotation. Left as it is: <see cref="Pages"/>, <see cref="Info"/>,
    /// <see cref="Warnings"/>, <see cref="Security"/>, reading the language, the print scaling or the size or
    /// rotation of a page, being the source of an import, and having a page drawn on another
    /// (<see cref="PdfGraphics.DrawPage(PdfPage, double, double, double, double)"/>). Code of the library that only reads uses
    /// <see cref="CatalogAsItIs"/>, <see cref="TrailerAsItIs"/>, <see cref="PdfPage.Dict"/> and
    /// <see cref="PdfPage.RefAsItIs"/>, and must not put what they give where a caller can reach it. A test calls
    /// every public member and holds each to one of the two lists (EveryWayToAnObjectOfASourceTellsTheSource).</para>
    /// </summary>
    internal bool AsOpened { get; private set; }

    /// <summary>
    /// True for as long as nothing but imports into the document can have changed it: no object of it was handed
    /// out, by the same marks as <see cref="AsOpened"/>. The lists of fields that an import left in such a
    /// document are as it left them, unless another import changed one (<see cref="FieldListsChanged"/>): the
    /// next call adds to them, where it otherwise makes them anew from every field so far (NUXPDF-98).
    /// </summary>
    internal bool OnlyImportedInto { get; private set; }
    /// <summary>Counted for the tests of what an import costs: a list of resources compared with its copy.</summary>
    internal int ListsCompared;
    /// <summary>How often an object of the document may have been handed out.</summary>
    internal int Touches { get; private set; }
    internal int FieldListsChanged;

    /// <summary>
    /// The names at the top of the form of a document that has only been imported into, for the next document whose fields come:
    /// with thousands of them, going through the form for each cost the square of their number.
    /// </summary>
    private sealed class TopNames
    {
        private LongNames _long;   // not readonly: it is a struct that remembers
        // For a name that is taken, the first number that may be free for name_2, name_3 and so on.
        private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
        public readonly HashSet<string> Names = new();
        /// <summary>What <see cref="FieldListsChanged"/> was when this was so.</summary>
        public int Lists;

        public TopNames(List<PdfObject> fields) { foreach (var item in fields) if (item.Resolve() is PdfDictionary field) Add(field); }

        public void Add(PdfDictionary field) { if (field.Get("T") is PdfString name && _long.IsNew(name)) Names.Add(name.ToText()); }

        public int FirstFree(string name)
        {
            if (!Names.Contains(name)) return 2;
            int n = _numbers.GetValueOrDefault(name, 2);
            while (Names.Contains(name + "_" + n)) n++;
            return _numbers[name] = n;
        }
    }

    private TopNames? _topNames;

    /// <summary>
    /// Whether the program may hold a dictionary of the document, and so may change anything at any time. What NuxPdf asks for
    /// itself can count too, which costs time and changes nothing.
    /// </summary>
    internal bool HandedOut { get; set; }

    /// <summary>
    /// Takes note that a dictionary is given to the program. What asks in the middle of a call is NuxPdf itself, unless the call
    /// runs something of the program (<see cref="RunOfTheProgram"/>).
    /// </summary>
    internal void HandsOut()
    {
        if (_programRuns || Volatile.Read(ref _changedBy) != Environment.CurrentManagedThreadId) HandedOut = true;
    }

    private bool _programRuns;

    /// <summary>
    /// Runs what the program gave a call, or what leads to it: the callback of <see cref="PdfGraphics.DrawPath"/>, and the writing to a
    /// stream, which can be a class of the program. It can ask the document for its dictionaries, as between two calls.
    /// </summary>
    internal void RunOfTheProgram(Action run)
    {
        bool before = _programRuns;
        _programRuns = true;
        try { run(); }
        finally { _programRuns = before; }
    }

    /// <summary>Counted when pages come, the document is saved or the form is flattened: when the fields and the pages they are on change in another way than by removing pages.</summary>
    internal int FieldTreeChanges;
    /// <summary>Counted for the tests of what removed pages cost: fields that were held against them, or whose names were read anew.</summary>
    internal long FieldsLookedAt;

    /// <summary>The arrays of content streams that <see cref="PdfPage.CheckContent"/> has looked at: pages can share one.</summary>
    internal readonly HashSet<PdfArray> ContentArraysChecked = new(ReferenceEqualityComparer.Instance);
    /// <summary>Counted for the tests of what <see cref="PdfPage.CheckContent"/> costs: a page looked at, an entry of an array, a page numbered.</summary>
    internal long ContentChecks;

    /// <summary>
    /// The place of a page among the pages, from 0, or -1 for one that is not among them. A page remembers where
    /// it was found, so that asking for every page in turn does not count through the pages for each: they are
    /// counted through once, and again only after pages have been moved.
    /// </summary>
    internal int PlaceOf(PdfPage page)
    {
        bool There() => (uint)page.PlaceHint < (uint)_pages.Count && ReferenceEquals(_pages[page.PlaceHint], page);
        if (There()) return page.PlaceHint;
        ContentChecks += _pages.Count;
        for (int i = 0; i < _pages.Count; i++) _pages[i].PlaceHint = i;
        return There() ? page.PlaceHint : -1;
    }

    /// <param name="drawing">A page is drawn on, which hands out no object. A name that is new in its resources is told by itself.</param>
    internal void Touch(bool drawing = false)
    {
        RequireNoOtherTurn();
        // The one place that says a document was changed, or can be: every way to change one comes through here, drawing too.
        _touchedSinceSave = true;
        if (!drawing) Touches++;
        OnlyImportedInto = false;
        if (!AsOpened) return;
        AsOpened = false;
        _pagesAsOpened = null;
        _namesAsOpened = null;
        UsedByItsPages = null;
    }

    /// <summary>The pages of a document that is as it was opened, and for each annotation how many of them list it.</summary>
    internal sealed class PagesRead
    {
        public readonly HashSet<PdfDictionary> Pages = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<PdfRef, int> Listed = new(ReferenceEqualityComparer.Instance);
        /// <summary>How many of the pages have each list of resources: see <see cref="UsedResources.ListsOf"/>.</summary>
        public readonly Dictionary<PdfObject, int> Lists = new(ReferenceEqualityComparer.Instance);
        /// <summary>The form of the document, read by the first import that asks for it.</summary>
        public FormRead? Form;
    }

    /// <summary>
    /// The form of a document that is as it was opened: every field and widget that its list of fields leads to,
    /// as an import meets them, one that has others beneath it before them. An import reads the form of such a
    /// source once, here, and takes from it the fields that the pages it imports show, where it otherwise reads
    /// the whole form in every call: a file with a field on every page, split a page a call, cost the square of
    /// its pages (NUXPDF-98).
    /// </summary>
    internal sealed class FormRead
    {
        public PdfDictionary? Dict;
        public readonly List<Node> Nodes = new();
        public readonly Dictionary<PdfDictionary, Node> Of = new(ReferenceEqualityComparer.Instance);
        /// <summary>By the reference that lists it, for what names a field that no imported page shows.</summary>
        public readonly Dictionary<PdfRef, Node> ByItem = new(ReferenceEqualityComparer.Instance);
        /// <summary>The entries of the form's list that are fields, and the names they have.</summary>
        public readonly List<PdfObject> Tops = new();
        public readonly HashSet<string> Names = new();

        public sealed class Node
        {
            public required PdfDictionary Dict;
            public required PdfObject Item;
            public Node? Parent;
            /// <summary>Its place among the kids of the field above, how many kids it lists itself, and its place among all.</summary>
            public int Index, KidCount, Order;
            /// <summary>It has kids; and it lies too deep for them to be followed.</summary>
            public bool Group, Cut;
        }
    }

    private PagesRead? _pagesAsOpened;
    private (Dictionary<PdfObject, int> Lists, int Touches)? _pagesOfLists;
    private (UsedResources Read, int Touches)? _contentRead;
    /// <summary>What its pages use of the resources they have, for as long as the document is <see cref="AsOpened"/>.</summary>
    internal UsedByPages? UsedByItsPages;

    /// <summary>What a page uses of its resources: see <see cref="UsedByPages.Of"/>.</summary>
    internal UsedNames UsedBy(PdfDictionary page, PdfDictionary resources, bool annotations, Func<UsedResources.Users> find) =>
        AsOpened ? (UsedByItsPages ??= new()).Of(page, resources, annotations, find) : new(find());

    /// <summary>
    /// What the content of this document names, for one call of an import. The next call, for another page, finds what this one read, as
    /// long as nothing was touched: the pages can have a stream in common.
    /// </summary>
    private UsedResources ContentRead()
    {
        if (_contentRead is not { } known || known.Touches != Touches) _contentRead = known = (new UsedResources(), Touches);
        known.Read.BeginAgain();
        return known.Read;
    }
    /// <summary>For the tests of what an import costs: how often the lists of resources of all pages were counted.</summary>
    internal int ListsCounted;

    /// <summary>
    /// How many pages, those that were removed too, have each list of resources. Counted once for a state of the document, as each page can be
    /// imported in a call of its own: again once it was touched, which is also when pages come or go and when it is saved.
    /// </summary>
    private Dictionary<PdfObject, int> PagesOfLists()
    {
        if (PagesAsOpened() is { } read) return read.Lists;
        if (_pagesOfLists is { } known && known.Touches == Touches) return known.Lists;
        ListsCounted++;
        var lists = new Dictionary<PdfObject, int>(ReferenceEqualityComparer.Instance);
        foreach (var page in _pages.Select(page => page.Dict).Concat(_removedPages).Distinct(ReferenceEqualityComparer.Instance)) UsedResources.Count((PdfDictionary)page!, lists);
        _pagesOfLists = (lists, Touches);
        return lists;
    }

    /// <summary>
    /// What the lists of the pages, those that were removed too, and of everything they draw have under the names of what can draw, as the
    /// document is now. The lists of a file may name about as much as the file has bytes: a file can pack long lists into little, and
    /// then all of a list is kept, as where its content cannot be read.
    /// </summary>
    /// <remarks>
    /// It is made anew for each call of an import, and gone through only when a name is asked for. An answer of an earlier call could
    /// be old: whoever was given a list of the document can write to it later, without a sign of that, and a form that came to stand
    /// under a name since would not be followed, so that what it draws would be cut from a list. Only a document that is
    /// <see cref="AsOpened"/> keeps it for its calls: nothing of it was handed out, so nothing of it can have changed.
    /// </remarks>
    internal DrawingNames NamesThatDraw()
    {
        if (AsOpened && _namesAsOpened is { } kept) return kept;
        var names = new DrawingNames(_file is null ? long.MaxValue : ListEntriesFree + _file.Length / BytesPerListEntry);
        foreach (var page in _pages.Select(page => page.Dict).Concat(_removedPages)) names.AddPage(page);
        _namesAsOpened = AsOpened ? names : null;
        return names;
    }
    private DrawingNames? _namesAsOpened;
    /// <summary>What the lists of some pages alone have under each name, as they are now: not the lists of what they name.</summary>
    internal DrawingNames NamesOf(IEnumerable<PdfDictionary> pages)
    {
        var names = new DrawingNames(_file is null ? long.MaxValue : ListEntriesFree + _file.Length / BytesPerListEntry, below: false);
        foreach (var page in pages) names.AddPage(page);
        return names;
    }
    /// <summary>For the tests: whether what the lists have under each name is kept for the next call.</summary>
    internal bool KeepsNamesThatDraw => AsOpened && _namesAsOpened is not null;
    internal const long ListEntriesFree = 100_000, BytesPerListEntry = 2;

    private (NamedByPages Named, int Touches, bool AsOpened, ulong Print)? _namedByPages;
    /// <summary>For the tests of what an import costs: how many entries of the lists of the pages were gone through to see what they name.</summary>
    internal long ListEntriesCounted => _namedByPages?.Named.Steps ?? 0;
    /// <summary>For the tests of what a save after RemovePage costs: how many pages, removed ones and ones that stay, were read to see what leaves lists of their own.</summary>
    internal int PagesReadForListsOfTheirOwn;
    /// <summary>For the same tests: how often that count was begun anew.</summary>
    internal int NamedCountedAnew;

    /// <summary>
    /// What the lists of the pages name, those of removed pages too, for a state of the document as <see cref="PagesOfLists"/>, and within the same bound as <see cref="NamesThatDraw"/>.
    /// </summary>
    /// <remarks>
    /// <para>The count decides nothing about what a page shows. An entry leaves a list only when the content that draws with the
    /// list does not name it, which is found out for each call; the count then says whether it is another page's, and so goes,
    /// or the page's own, and so stays. A count that is old or wrong can therefore keep an entry that could go, or take out
    /// one that nothing names, and never one that is shown.</para>
    /// <para>So it is kept over a touch: a program that splits a file can touch it between the calls, or remove a page of it, and
    /// all lists of the file would be counted again each time. What was counted holds while the same pages, removed ones too,
    /// have the same lists with the same kinds and as many entries in each, which a sum over the pages tells; in which order the
    /// pages stand does not matter, as removed pages count. An entry that a program put in the place of another is not seen.</para>
    /// </remarks>
    private NamedByPages NamedByItsPages()
    {
        if (_namedByPages is { } known && known.Touches == Touches && known.AsOpened == AsOpened) return known.Named;
        var pages = _pages.Select(page => page.Dict).Concat(_removedPages).Distinct<PdfDictionary>(ReferenceEqualityComparer.Instance).ToList();
        static int Id(object? one) => one is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(one);
        ulong same = (ulong)pages.Count;
        foreach (var page in pages)
        {
            var list = page.GetDict("Resources");
            ulong print = unchecked((ulong)(uint)Id(page) * 0x9E3779B97F4A7C15UL + (uint)Id(list));
            if (list is not null)
                foreach (string kind in NamedByPages.Kinds)
                {
                    var names = list.GetDict(kind);
                    print = unchecked((print ^ (print >> 29)) * 0xBF58476D1CE4E5B9UL + (uint)Id(names));
                    print = unchecked((print ^ (print >> 32)) * 0x94D049BB133111EBUL + (uint)(names?.Entries.Count ?? 0));
                }
            // A sum: the same pages in another order are the same.
            same = unchecked(same + (print ^ (print >> 31)));
        }
        if (_namedByPages is { } before && before.AsOpened == AsOpened && before.Print == same)
        {
            _namedByPages = (before.Named, Touches, AsOpened, same);
            return before.Named;
        }
        var named = new NamedByPages(pages, PagesOfLists(), _file is null ? long.MaxValue : ListEntriesFree + _file.Length / BytesPerListEntry);
        NamedCountedAnew++;
        _namedByPages = (named, Touches, AsOpened, same);
        return named;
    }

    /// <summary>How often imports from this document have asked one of its pages something, whatever was imported. For tests of what an import costs.</summary>
    internal long PagesAskedByImports;
    /// <summary>For the tests: how many references of this document were followed by imports in search of layers.</summary>
    internal long FollowedForLayers;

    /// <summary>
    /// What an import reads of the pages of its source, read once for a source that is <see cref="AsOpened"/> and
    /// shared by every import from it, into however many documents. Null for any other source.
    /// </summary>
    internal PagesRead? PagesAsOpened()
    {
        if (!AsOpened || _pagesAsOpened is not null) return _pagesAsOpened;
        var read = new PagesRead();
        long listed = 0;
        foreach (var page in _pages)
        {
            PagesAskedByImports++;
            if (read.Pages.Add(page.Dict)) UsedResources.Count(page.Dict, read.Lists);
            if (page.Dict.GetArray("Annots") is not { } annotations) continue;
            RefuseTooManyListed(listed += annotations.Count);
            foreach (var item in annotations.Items)
                if (item is PdfRef annotation) read.Listed[annotation] = read.Listed.GetValueOrDefault(annotation) + 1;
        }
        _annotationsCounted = true;
        // Reading an object of the file does not hand it out: the document is as it was opened still.
        return _pagesAsOpened = read;
    }

    /// <summary>What was found out about the content of a page that is one stream, and what drawing over it puts around it: see PdfPage.Settle.</summary>
    /// <param name="InFront">How many graphics states are saved in front of it.</param>
    /// <param name="Closing">What closes what it leaves open.</param>
    /// <param name="Unclosed">How many graphics states it leaves saved.</param>
    /// <param name="Balanced">What stands in its place where it restores more than it saved, or null.</param>
    internal sealed record ContentSettled(int InFront, byte[] Closing, int Unclosed, PdfObject? Balanced)
    {
        /// <summary>What the stream was then: a program can give it other data.</summary>
        public (ReadOnlyMemory<byte> Data, PdfObject? Filter, PdfObject? Parms) Of { get; init; }
    }

    // The content streams of pages that were read, each with the first page that has it, and with what was found out about it where that
    // is kept: a few numbers. None of their data is.
    private readonly Dictionary<PdfStream, (PdfPage First, ContentSettled? Found)> _contentStreams = new(ReferenceEqualityComparer.Instance);

    private static (ReadOnlyMemory<byte>, PdfObject?, PdfObject?) StateOf(PdfStream stream) => (stream.RawData, stream.Dictionary["Filter"], stream.Dictionary["DecodeParms"]);

    internal ContentSettled? SettledContent(PdfStream stream) =>
        _contentStreams.TryGetValue(stream, out var known) && known.Found is { } found && found.Of.Equals(StateOf(stream)) ? found : null;

    internal void Settled(PdfStream stream, PdfPage page, ContentSettled found) => _contentStreams[stream] = (page, found with { Of = StateOf(stream) });

    /// <summary>Whether another page that has this stream was read before.</summary>
    internal bool ContentIsShared(PdfStream stream, PdfPage page) => !_contentStreams.TryAdd(stream, (page, null)) && !ReferenceEquals(_contentStreams[stream].First, page);

    /// <summary>
    /// What was found out about a content stream that a second page has, so that it need not be unpacked for the third: whether what is
    /// around it can be read without it, and how it is put into the form of a page.
    /// </summary>
    internal sealed class SharedContent
    {
        public required (ReadOnlyMemory<byte>, PdfObject?, PdfObject?) Of { get; init; }
        /// <summary>Whether it leaves nothing but saved states behind (<see cref="ContentEnd.Settled"/>): then what is around it can be read without it, where nothing else is open before it.</summary>
        public required bool ByItself { get; set; }
        /// <summary>Whether it restores more than it saved. That can only be told without what is before it where no state is saved there.</summary>
        public bool RestoresTooMuch { get; init; }
        /// <summary>What stands in its place on pages that are drawn on, where it restores more than it saved.</summary>
        public PdfObject? Balanced { get; init; }
        /// <summary>How many graphics states it leaves saved.</summary>
        public int Unclosed { get; init; }
        /// <summary>How many bytes it unpacks to.</summary>
        public int Length { get; init; }
        /// <summary>The content as a part of the form of a page, packed, and the names in it. Made when a page is drawn on another.</summary>
        public (IO.Filters.Packed Data, (HashSet<string> All, long Cost) Names)? InForm;
    }

    // Content of a few bytes is read again sooner than it is looked up. What is left open would be written for each page.
    internal const int LeastShared = 4096, MostSharedUnclosed = 100;
    private readonly Dictionary<PdfStream, SharedContent> _sharedContent = new(ReferenceEqualityComparer.Instance);

    internal SharedContent? SharedContentOf(PdfStream stream) => _sharedContent.TryGetValue(stream, out var known) && known.Of.Equals(StateOf(stream)) ? known : null;

    /// <summary>
    /// Looks at the content of a stream that a page before had too, and says whether that is the first look. The reading for it
    /// happens once for each stream, so it is not counted: invoices of three pages merged into one file each have a letterhead.
    /// </summary>
    internal bool LookAtShared(PdfStream stream, ReadOnlySpan<byte> data)
    {
        if (data.Length < LeastShared || SharedContentOf(stream) is not null) return false;
        var end = ContentEnd.Of(data);
        bool byItself = end.Settled && end.Unclosed <= MostSharedUnclosed;
        PdfObject? balanced = null;
        if (byItself && end.ExtraRestores.Count > 0)
        {
            using var with = new MemoryStream(data.Length + 2 * end.ExtraRestores.Count);
            end.WriteBalanced(with, data, 0, data.Length);
            balanced = new PdfRef(PdfStream.Create(with.ToArray()));
        }
        _sharedContent[stream] = new() { Of = StateOf(stream), ByItself = byItself, RestoresTooMuch = end.ExtraRestores.Count > 0, Balanced = balanced, Unclosed = end.Unclosed, Length = data.Length };
        return true;
    }

    // Shared content that cannot be left out is unpacked again for each page, and thousands of pages can share a stream that unpacks to
    // 60 MB. That has an end, which goes with the number of pages. What unpacks to more than 20 times its size, as text and drawings
    // do not, counts for eight times as much.
    private const long FreeToReadAgain = 160L << 20, ReadAgainForEachPage = 64 << 10;
    private const int OrdinaryRatio = 20, BeyondIt = 7;
    private long _readAgain, _mayReadAgain = FreeToReadAgain;

    // What the forms of pages may take together of content that the pages share, packed: each has a copy. The copies are not held in
    // memory, so this is a bound on what is written: 5,000 letters with a drawn letterhead of 660 KB, packed, are below it.
    private const long MostSharedInForms = 4L << 30;
    private long _sharedInForms;
    internal bool TakeSharedInForm(long packed) => (_sharedInForms += packed) <= MostSharedInForms;

    internal static long CostOfReadingAgain(PdfStream stream, long unpacked) => unpacked + BeyondIt * Math.Max(0, unpacked - (long)OrdinaryRatio * stream.RawData.Length);

    internal void PageContentIsRead() => _mayReadAgain += ReadAgainForEachPage;
    internal void ReadContentAgain(long bytes) => _readAgain += bytes;
    internal bool ContentReadAgainIsTooMuch => _readAgain > _mayReadAgain;

    // The arrays that pages which were drawn on have as their content, and how many entries of them were gone through again for another page.
    private readonly HashSet<PdfArray> _contentArrays = new(ReferenceEqualityComparer.Instance);
    private long _contentEntriesAgain;
    private const long FreeContentEntries = 1_000_000, ContentEntriesForEachPage = 10;

    /// <summary>
    /// Refuses a document whose pages share an array of so many content streams that drawing on them would go through it, and write
    /// it, far more often than there is content. Asked once for a page, before anything is changed.
    /// </summary>
    /// <exception cref="PdfFormatException">A refusal, which nothing here catches.</exception>
    internal void CountContentEntries(PdfArray streams)
    {
        if (_contentArrays.Add(streams)) return;
        if ((_contentEntriesAgain += streams.Count) > FreeContentEntries + ContentEntriesForEachPage * _pages.Count)
            throw PdfFormatException.Refusal(PdfWarningLog.Say($"The pages of the document share an array of {streams.Count:N0} content streams (/Contents), and drawing on each of them, or drawing them on other pages, would go through more than {FreeContentEntries + ContentEntriesForEachPage * _pages.Count:N0} entries of such arrays. NuxPdf stops there, because a file can be made to use up time and memory this way."), null);
    }

    private bool _annotationsCounted;

    // Whether pages have one list of annotations together, and how many pages there were when that was looked at.
    private (int Pages, bool Share) _listsShared = (-1, false);

    /// <summary>Whether pages have one list of annotations together, so that whoever goes through the lists of all pages does well to leave out what was there.</summary>
    internal bool PagesShareAnnotations()
    {
        int pages = _pages.Count + _removedPages.Count;
        if (_listsShared.Pages == pages) return _listsShared.Share;
        var lists = new HashSet<PdfArray>(ReferenceEqualityComparer.Instance);
        return (_listsShared = (pages, _pages.Select(page => page.Dict).Concat(_removedPages).Any(page => page.GetArray("Annots") is { } annotations && !lists.Add(annotations)))).Share;
    }

    private bool? _annotationsMayBeShared;

    /// <summary>
    /// Whether pages of the file, or of a file that pages were imported from, have one list of annotations together. It is looked at once,
    /// and not again for each page that is added.
    /// </summary>
    internal bool AnnotationsMayBeShared
    {
        get => _annotationsMayBeShared ??= _file is not null && PagesShareAnnotations();
        set => _annotationsMayBeShared = value;
    }

    /// <summary>
    /// Refuses a file whose pages together list far more annotations than it can hold. Its pages can share one list, and then a file of
    /// some hundred kilobytes has thousands of pages with thousands of annotations each. What goes through the annotations
    /// of all pages asks this first. Opening the file and saving it do not, and need not.
    /// </summary>
    /// <exception cref="PdfFormatException">They list more: a refusal, which nothing here catches.</exception>
    internal void CountAnnotations()
    {
        // A document that was made here has pages of files that were asked when the pages were imported.
        if (_annotationsCounted || _file is null) return;
        long listed = 0;
        foreach (var page in _pages.Select(page => page.Dict).Concat(_removedPages))
            if (page.GetArray("Annots") is { } annotations) RefuseTooManyListed(listed += annotations.Count);
        _annotationsCounted = true;
    }

    /// <summary>Refuses a file when this many entries in the lists of annotations of its pages are more than a real file has.</summary>
    internal void RefuseTooManyListed(long listed)
    {
        if (_file is not null && listed > 1_000_000 + _file.Length)
            throw PdfFormatException.Refusal(PdfWarningLog.Say($"The pages of the file share their lists of annotations (/Annots), and list more than {1_000_000 + _file.Length:N0} annotations taken together, which is more than a file of {_file.Length:N0} bytes can hold. NuxPdf does not go through them, because a file can be made to use up time this way."), null);
    }

    /// <summary>
    /// Makes a document without pages, to be drawn on page by page. It needs a page before it can be saved. For text that flows over pages by itself, use
    /// <see cref="Layout.Document"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var pdf = new PdfDocument();
    /// var page = pdf.AddPage(PageSize.A4);
    /// var font = new PdfFont(PdfFontFamily.Arimo.Regular, 12);
    /// page.Graphics.DrawString("Hello", font, PdfColor.Black, 72, 72);
    /// pdf.Save("hello.pdf");
    /// </code>
    /// </example>
    public PdfDocument()
    {
        CatalogAsItIs = new PdfDictionary();
        Catalog.Set("Type", "Catalog");
        TrailerAsItIs = new PdfDictionary { ["Root"] = new PdfRef(Catalog) };
        Info = new PdfDocumentInfo(this);
        Info.Producer = "NuxPdf";
        Info.StampCreationDate(DateTimeOffset.Now);
        _log = new PdfWarningLog(strict: false);
        OnlyImportedInto = true;
        HandedOut = false;
    }

    // The file it was opened from: saving refuses the objects of any other. Null for a document that was made here.
    private readonly PdfReader? _file;

    /// <summary>NUXPDF-210. For the form: tells of an entry that was left out of a field. See <see cref="PdfReader.EntryLost"/>.</summary>
    internal void EntryLost(PdfObject? reference, PdfDictionary dictionary, string[] names, Func<string, string> more) => _file?.EntryLost(reference, dictionary, names, more);

    /// <summary>Whether an object was read without an entry and is not yet told of as one that lost it. False for a sound file.</summary>
    internal bool AnEntryWasLeftOut => _file is { AnEntryWasLeftOut: true };

    /// <summary>What names the object that the dictionary of the form stands in: the form, or the catalog where the form is written into it.</summary>
    internal PdfObject? WhereTheFormStands => CatalogAsItIs["AcroForm"] is PdfRef named ? named : _file?.Trailer["Root"];

    private PdfDocument(PdfReader reader)
    {
        _file = reader;
        // One list for the file and the document: the reader adds to it whenever an object is first read.
        _log = reader.Log;
        TrailerAsItIs = new PdfDictionary();
        foreach (var key in new[] { "Root", "Info" })
            if (reader.Trailer[key] is { } v) Trailer[key] = v;
        // The reader does not return without a catalog.
        CatalogAsItIs = (PdfDictionary)reader.Trailer.Get("Root")!;
        reader.EntryLost(reader.Trailer["Root"], CatalogAsItIs, LostFromACatalog, name => "The object is the document catalog, and this entry leads to " + name switch
        {
            "AcroForm" => "the form: the document was opened as one without form fields.",
            "Outlines" => "the bookmarks: the document was opened without them.",
            "Names" => "what the document has by name, attached files among it: the document was opened without that.",
            _ => "the tags, which say what the content is for those who cannot see it: the document was opened as one that is not tagged.",
        });
        Info = new PdfDocumentInfo(this);
        _informationAsOpened = ReadInformationAsOpened();
        _firstIdAsOpened = FirstIdOf(reader.Trailer);
        Security.WasEncrypted = reader.Encrypted;
        Security.HasOwnerAccess = reader.OwnerAccess;
        Security.Permissions = reader.Permissions;
        Security.Opened(reader.Decryptor);
        if (!reader.OwnerAccess) _filled = [];
        if (Catalog.Get("Pages") is PdfDictionary root) CollectPages(Catalog["Pages"]!, root, new PdfDictionary(), new PageTreeWalk(), parent: null, index: 0);
        else _log.Add(PdfWarningKind.PageTreeNodeSkipped, "The document catalog does not lead to the pages of the document: its /Pages is missing or is not a dictionary. The document was opened without pages.", (Catalog["Pages"] as PdfRef)?.Number is > 0 and var number ? number : null);
        // Strict mode refuses a file when it is opened. The bookmarks are otherwise read when they are first
        // used, so for strict mode they are read here, by the same code: the two modes cannot disagree about
        // which file needs repair.
        if (_log.Strict) _ = Outline;
        // Nothing of it has been handed out yet.
        _touchedSinceSave = false;
        AsOpened = OnlyImportedInto = true;
        HandedOut = false;
    }

    private readonly PdfWarningLog _log;

    /// <summary>Where the warnings of this document are collected.</summary>
    internal PdfWarningLog Log => _log;

    /// <summary>
    /// What was wrong with the file this document was opened from and did not stop it from being read: each
    /// thing NuxPdf repaired, and each part it went on without. The list is empty for a file with nothing
    /// wrong, and for a document that was made here. An application that takes files from other people can
    /// log the list, or refuse a file that has one; <see cref="PdfOpenOptions.Strict"/> refuses such a file
    /// at once.
    /// <para>
    /// <b>When it is filled.</b> A file is read as it is needed. What is wrong with the file as a whole, its
    /// header, its cross-reference table, its trailer and its page tree, is in the list as soon as
    /// <c>Open</c> returns. What is wrong with one object is added when that object is first read: when a
    /// page is drawn on, a form field is read, the pages are imported into another document. Whether what a
    /// page names as its content is a stream or an array of streams, as it has to be, is looked at when the page
    /// is drawn on, imported or saved. What is wrong
    /// with the bookmarks of the file is added when <see cref="Outline"/> is first used, or when the document
    /// is saved. Saving the
    /// document, with <see cref="Save(string)"/>, <see cref="Save(Stream)"/> or <see cref="ToArray"/>, reads
    /// every object that is written, so after a save the list is complete for what was saved. Saving does not
    /// unpack the data of streams, the content of a page for one: damage inside compressed data is found only
    /// by what unpacks it, as <see cref="Objects.PdfStream.Decode"/> does, or drawing on the page.
    /// </para>
    /// <para>
    /// The warnings are in the order in which they were found, and each is listed once. The list keeps the
    /// first 1,000; when there were more, one last warning of the kind
    /// <see cref="PdfWarningKind.WarningsOmitted"/> says how many were left out. A list that was read earlier
    /// does not change: when warnings come in, the next read gives a new list. Opening the same bytes and
    /// doing the same with them gives equal lists (<see cref="PdfWarning"/> says when two warnings are equal).
    /// </para>
    /// <para>
    /// <b>Imported pages.</b> A warning is listed for the document that was being read when the damage was
    /// found. What <see cref="ImportPages(PdfDocument, int, int)"/> and <see cref="Merge(PdfDocument[])"/> find while they read the pages of a
    /// damaged file is listed for that file, the source: read its list after the import, it is not copied.
    /// What is found on such a page later, once it is a page of this document, is listed here: when the
    /// page is drawn on and its content turns out to be damaged, for one. The message of such a warning
    /// names the page and the number the object has in the file it came from, and the warning has no
    /// <see cref="PdfWarning.ObjectNumber"/>, because the object has no number in this document yet. A page
    /// keeps the mode of the file it came from: if that file was opened with
    /// <see cref="PdfOpenOptions.Strict"/>, damage that is found on the page later is thrown as a
    /// <see cref="PdfFormatException"/> here too, and nothing is listed.
    /// </para>
    /// <para>
    /// <b>Drawn text.</b> A character drawn that its font cannot show is listed too, as a
    /// <see cref="PdfWarningKind.MissingCharacter"/> warning, when it is drawn, and so is a script
    /// that NuxPdf cannot write yet, as <see cref="PdfWarningKind.ScriptNotSupported"/>: also for a document that was made
    /// here, and also for one opened with <see cref="PdfOpenOptions.Strict"/>.
    /// </para>
    /// <para>
    /// <b>XFA forms.</b> A form that is there only as XFA (<see cref="PdfWarningKind.XfaFormNotRead"/>), and an XFA form
    /// that was taken out because the fields changed (<see cref="PdfWarningKind.XfaFormRemoved"/>), are no damage. They
    /// are listed also for a document opened with <see cref="PdfOpenOptions.Strict"/>. So is a value of a form field
    /// that could not be drawn (<see cref="PdfWarningKind.FieldNotDrawn"/>), and so are usage rights that a save
    /// took out because the saved file is written anew (<see cref="PdfWarningKind.UsageRightsRemoved"/>), and a signature
    /// that no longer fits for the same reason (<see cref="PdfWarningKind.SignatureBroken"/>). So is a value
    /// that was cut off because the field has no room for it (<see cref="PdfWarningKind.FieldValueCut"/>), and one
    /// that the form does not allow the field (<see cref="PdfWarningKind.FieldValueNotAllowed"/>). Each of these three about a value
    /// goes out of the list again when the field is set to a value that can be drawn, that shows in full, or that is allowed.
    /// </para>
    /// <para>
    /// Like everything else of a document, the list is for one thread at a time.
    /// </para>
    /// </summary>
    public IReadOnlyList<PdfWarning> Warnings
    {
        get
        {
            // Where the fields of a removed page cannot be read, whoever asks for the fields or saves is told.
            try { FollowRemovedPages(); }
            catch (PdfFormatException) { }
            TellOfLostFieldEntries();
            return _log.Snapshot();
        }
    }

    /// <summary>
    /// NUXPDF-210. An object that was read without an entry is told of as a repair of the object until something
    /// knows what the object is. Whether it is a form field is looked up here, before the warnings are handed
    /// out, which nothing but <see cref="Warnings"/> does: so a program that looks at them right after
    /// <c>Open</c>, or at any time later, never sees the repair first and an
    /// <see cref="PdfWarningKind.EntryLost"/> in its place afterwards. Only where an object was read so since the
    /// last time, and the entry can be one of a form or a field by its name: a file with nothing left out pays
    /// one comparison, and one with a repair elsewhere does not have its form read for it. The form itself is not made by this, and
    /// what cannot be read on the way is left to <see cref="Form"/>, which says or throws it as it would have.
    /// </summary>
    private void TellOfLostFieldEntries()
    {
        if (_file is null || !_file.TakeLeftOutSince(FormAsRead.LostFromAForm)) return;
        try { if (CatalogAsItIs.GetDict("AcroForm") is { } acro) FormAsRead.TellOfLostEntries(this, acro); }
        // Reading a field can be refused: it is in an object stream that unpacks to more than is allowed, for one.
        // Whoever asks for the warnings is not thrown that: Form throws it when the form is asked for.
        catch (PdfFormatException) { }
    }

    /// <summary>The fields that were only on removed pages leave the form, and what was said of their values goes with them.</summary>
    private void FollowRemovedPages()
    {
        if (_removedPages.Count == 0) return;
        // After an import the form is read anew when it is asked for.
        var form = _form ?? (ValuesNotDrawn.None && CutValues.None && ValuesNotAllowed.None && MayShowEmpty.None ? null : OwnForm);
        form?.Follow();
    }

    // The removed comments that something else can still lead to: another page that lists them, or a tag with their words.
    private readonly HashSet<PdfDictionary> _goneComments = new(ReferenceEqualityComparer.Instance);

    internal void CommentRemoved(PdfDictionary gone) => _goneComments.Add(gone);

    // Whether a comment was removed since the pages were last looked through.
    private bool _isCommentLeaving;

    internal void CommentLeaves() => _isCommentLeaving = true;

    // Pages of a file can list one comment together, or have one list.
    private void FollowRemovedComments()
    {
        PagesAskedByImports += _pages.Count;
        // Asked first: that is when the last ones are taken out.
        foreach (var page in _pages) _ = page.Dict;
        if (_goneComments.Count > 0) foreach (var page in _pages) page.Lose(_goneComments);
        _isCommentLeaving = false;
    }

    /// <summary>
    /// Whether the document needs something whatever comments it has (<see cref="NeededObjects.ButForComments"/>). Looked for once, and again after pages came: then
    /// what the pages before them need is known, for a program can merge a thousand files and take the comments out of each.
    /// </summary>
    internal bool NeedsWithoutComments(PdfObject what)
    {
        if (_neededByTheRest is null)
        {
            try { NeededObjects.ButForComments(this, _pages.Select(page => page.DictAsItIs), null, _neededByPages); }
            // A file opened strict was refused half way: the next search starts anew.
            catch { _neededByPages.Clear(); throw; }
            var rest = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
            NeededObjects.ButForComments(this, [TrailerAsItIs], _neededByPages, rest);
            _neededByTheRest = rest;
        }
        return _neededByPages.Contains(what) || _neededByTheRest.Contains(what);
    }
    private readonly HashSet<PdfObject> _neededByPages = new(ReferenceEqualityComparer.Instance);
    private HashSet<PdfObject>? _neededByTheRest;

    /// <summary>True when the file came with a structure tree that this library did not build.</summary>
    internal bool HasForeignStructure => _structure is null && CatalogAsItIs.ContainsKey("StructTreeRoot");

    /// <summary>
    /// The logical structure used to make the document accessible. Draw content for an element with
    /// <see cref="PdfGraphics.BeginMarkedContent"/>. Flow documents fill this in automatically.
    /// </summary>
    /// <exception cref="PdfNotSupportedException">The document was opened from a file that is tagged already.</exception>
    public PdfStructureTree Structure
    {
        get
        {
            using var turn = TakeTurn();
            if (HasForeignStructure) throw new PdfNotSupportedException($"This PDF is tagged already, and NuxPdf cannot add to its structure. Draw on its pages without {nameof(PdfGraphics.BeginMarkedContent)}; {nameof(PdfGraphics.BeginArtifact)} marks what is decoration.");
            Touch();
            _structureAsked = true;
            _structure ??= new PdfStructureTree(this);
            _structure.OnlyParts = false;
            return _structure;
        }
    }

    /// <summary>
    /// The bookmarks shown in a viewer's navigation panel: those of the file the document was opened from, and
    /// those that are added. A bookmark that is added comes after those that are there.
    /// </summary>
    /// <remarks>
    /// <para>The bookmarks of a file are read when this is first used, or when the document is saved, and what is
    /// wrong with them is added to <see cref="Warnings"/> then: an entry that links two bookmarks is missing or
    /// leads to the wrong one, a number that says how many bookmarks show (/Count) is not the number there is,
    /// something is listed that is no bookmark. The bookmarks are saved put right. A file that was opened with
    /// <see cref="PdfOpenOptions.Strict"/> has its bookmarks read by <c>Open</c>, which refuses the file if they
    /// need repair.</para>
    /// <para><see cref="ImportPages(PdfDocument, int, int)"/> and <see cref="Merge(PdfDocument[])"/> bring the bookmarks of the source along, unless
    /// <see cref="PdfImportOptions.Outline"/> is false. A bookmark leads to a page of its own document: for one of your own, give the copy of the page.</para>
    /// </remarks>
    /// <exception cref="PdfFormatException">The document was opened with <see cref="PdfOpenOptions.Strict"/>, /Outlines of the catalog was replaced since, and what it names now needs repair.</exception>
    /// <exception cref="PdfNotSupportedException">A bookmark of the file is kept in a way NuxPdf cannot read, such as a packing it does not have.</exception>
    public PdfOutline Outline
    {
        get
        {
            using var turn = TakeTurn();
            // A bookmark hands out its dictionary, which leads to its page.
            Touch();
            return (_outline ??= new PdfOutline(this)).Fresh();
        }
    }

    /// <summary>The bookmarks, where they were read: until the document is saved, nothing else may lead to them.</summary>
    internal IEnumerable<PdfOutlineItem> BookmarksRead
    {
        get
        {
            if (_outline is null) yield break;
            var todo = new Stack<PdfOutlineItem>(_outline.Items);
            while (todo.TryPop(out var next))
            {
                yield return next;
                foreach (var below in next.Children) todo.Push(below);
            }
        }
    }

    /// <summary>The page of this document that a page dictionary is, or null: for what is no page, and for a page that was removed.</summary>
    internal PdfPage? PageOf(PdfObject? what) => what is PdfDictionary dictionary && _pageOf.TryGetValue(dictionary, out var page) ? page : null;

    /// <summary>Whether a dictionary is a page of this document, or was one until it was removed.</summary>
    internal bool IsOrWasPage(PdfDictionary what) => _pageOf.ContainsKey(what) || _wasPage.Contains(what);

    /// <summary>
    /// Whether something is a part of a print job (ISO 32000-2, 14.12) or the root of the parts: by its <c>/Type</c>, or because it is in the tree
    /// of the parts, which each part leads up in. A <c>/Start</c> or <c>/DParts</c> alone says nothing: a program can have
    /// such an entry in data of its own.
    /// </summary>
    internal bool IsPartOfJob(PdfDictionary what)
    {
        if (what.GetName("Type") is "DPart" or "DPartRoot") return true;
        if (CatalogAsItIs.GetDict("DPartRoot") is not { } root) return false;
        if (ReferenceEquals(what, root)) return true;
        if (!what.ContainsKey("Parent") || !(what.ContainsKey("DParts") || what.ContainsKey("Start") || what.ContainsKey("DPM"))) return false;
        var up = what.GetDict("Parent");
        for (int steps = 0; up is not null && steps < 100; up = up.GetDict("Parent"), steps++) if (ReferenceEquals(up, root)) return true;
        return false;
    }

    /// <summary>Whether an entry is that of a link to a part of a print job.</summary>
    internal static bool LeadsToPart(PdfDictionary action, string key) => key is "Dp" or "DP" && action.GetName("S") == "GoToDp";

    /// <summary>How many bookmarks of a file are read. A test sets it lower, so as not to write a million.</summary>
    internal int OutlineLimit = PdfOutline.MaxItems;

    /// <summary>Tells viewers that the document is read from right to left, which matters where they show two pages beside one another.</summary>
    internal void ReadFromRight() => OwnCatalog.GetOrCreateDict("ViewerPreferences").Set("Direction", "R2L");

    /// <summary>
    /// Whether the viewer's print dialog may scale pages to fit the paper (the default). Set it to false for
    /// documents that must print at exact size, such as label sheets and forms fed into pre-printed stock.
    /// </summary>
    public bool PrintScaling
    {
        get => CatalogAsItIs.GetDict("ViewerPreferences")?.GetName("PrintScaling") != "None";
        set
        {
            if (!value) OwnCatalog.GetOrCreateDict("ViewerPreferences").Set("PrintScaling", "None");
            else OwnCatalog.GetDict("ViewerPreferences")?.Remove("PrintScaling");
        }
    }

    /// <summary>The document's natural language as a BCP 47 tag such as "en-US".</summary>
    public string? Language
    {
        get => CatalogAsItIs.GetText("Lang");
        set { OwnCatalog.SetText("Lang", value); LanguageGuessed = LanguageCame = false; }
    }

    /// <summary>The language is that of the pages that were imported, and nobody has set it here. It goes when pages in another one follow.</summary>
    internal bool LanguageCame;

    /// <summary>For PDF/UA: the language is the one that a <see cref="Layout.Document"/> starts with, and nobody has named it.</summary>
    internal bool LanguageGuessed;
    /// <summary>The tags are there only so that a refusal can name all that is in the way: the <see cref="Layout.Document"/> was to have none.</summary>
    internal bool TagsUnwanted;

    /// <summary>
    /// Stores the document's objects in compressed form (PDF 1.5 object streams), which makes tagged
    /// documents many times smaller. On by default; turn it off only for software older than PDF 1.5.
    /// </summary>
    public bool CompressObjects { get; set; } = true;

    /// <summary>Password protection: how the file was opened and whether it is encrypted when saved.</summary>
    public PdfSecurity Security { get; } = new();

    /// <summary>
    /// Opens a PDF file. A file that is damaged is repaired where that can be done, and
    /// <see cref="Warnings"/> then lists what was wrong with it; use the overload that takes a
    /// <see cref="PdfOpenOptions"/> with <see cref="PdfOpenOptions.Strict"/> to refuse such a file.
    /// </summary>
    /// <param name="path">The file to read.</param>
    /// <param name="password">User or owner password of a protected file. Null or empty for a file that needs none.</param>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="PdfFormatException">
    /// The file is not a PDF, or is damaged beyond repair. The message says what is wrong and where. A protected file
    /// that lost its end, and with it what is needed to decrypt it, is one of these, whatever password is given.
    /// </exception>
    /// <exception cref="PdfPasswordException">The file is protected and the password is missing or wrong.</exception>
    /// <exception cref="PdfNotSupportedException">The file needs something NuxPdf does not have, such as another kind of encryption. Or it is protected, and the program runs in a browser (Blazor WebAssembly).</exception>
    public static PdfDocument Open(string path, string? password = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Read(File.ReadAllBytes(path), password, strict: false);
    }

    /// <summary>Opens a PDF from a stream, which is read to its end and left open. See <see cref="Open(string, string)"/>.</summary>
    /// <param name="stream">The stream to read the file from.</param>
    /// <param name="password">User or owner password of a protected file. Null or empty for a file that needs none.</param>
    /// <exception cref="ArgumentNullException">The stream is null.</exception>
    /// <exception cref="ArgumentException">The stream cannot be read.</exception>
    /// <exception cref="PdfFormatException">The file is not a PDF, or is damaged beyond repair.</exception>
    /// <exception cref="PdfPasswordException">The file is protected and the password is missing or wrong.</exception>
    /// <exception cref="PdfNotSupportedException">The file needs something NuxPdf does not have.</exception>
    public static PdfDocument Open(Stream stream, string? password = null)
    {
        RequireReadable(stream);
        return Read(ReadToEnd(stream), password, strict: false);
    }

    /// <summary>Opens a PDF from its bytes. The array is not copied: do not change it while the document, or another that took pages from it, is still to be saved or read. See <see cref="Open(string, string)"/>.</summary>
    /// <param name="data">The bytes of the file.</param>
    /// <param name="password">User or owner password of a protected file. Null or empty for a file that needs none.</param>
    /// <exception cref="ArgumentNullException">The data is null.</exception>
    /// <exception cref="PdfFormatException">The file is not a PDF, or is damaged beyond repair.</exception>
    /// <exception cref="PdfPasswordException">The file is protected and the password is missing or wrong.</exception>
    /// <exception cref="PdfNotSupportedException">The file needs something NuxPdf does not have.</exception>
    public static PdfDocument Open(byte[] data, string? password = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Read(data, password, strict: false);
    }

    /// <summary>
    /// Opens a PDF file with options: the password, and whether a file that needs repair is refused
    /// (<see cref="PdfOpenOptions.Strict"/>).
    /// </summary>
    /// <remarks>
    /// Where the second argument could be either a password or options, this overload is the one that is
    /// taken, and so are the two beside it for a stream and for bytes: <c>PdfDocument.Open(path, new())</c>
    /// opens with options that are all at their defaults. A <c>null</c> or <c>default</c> written there is
    /// taken for options as well, and is refused with <see cref="ArgumentNullException"/>. This holds for a
    /// caller that is compiled as C# 13 or later, which .NET 9 and later are by default. With an earlier
    /// language version such a call does not compile (CS0121): write <c>new PdfOpenOptions()</c> there. A variable
    /// that is a string is the password, also when it is null, and so is what is written as <c>password: null</c>.
    /// </remarks>
    /// <param name="path">The file to read.</param>
    /// <param name="options">How to open it.</param>
    /// <exception cref="ArgumentNullException">The path or the options are null.</exception>
    /// <exception cref="PdfFormatException">
    /// The file is not a PDF, or is damaged beyond repair; with <see cref="PdfOpenOptions.Strict"/>, also when
    /// it is damaged in a way that could be repaired. The message says what is wrong and where.
    /// </exception>
    /// <exception cref="PdfPasswordException">The file is protected and the password is missing or wrong.</exception>
    /// <exception cref="PdfNotSupportedException">The file needs something NuxPdf does not have, such as another kind of encryption. Or it is protected, and the program runs in a browser (Blazor WebAssembly).</exception>
    [OverloadResolutionPriority(1)]
    public static PdfDocument Open(string path, PdfOpenOptions options)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(options);
        return Read(File.ReadAllBytes(path), options.Password, options.Strict, options.MaxDecodedSize, options.AsInABrowser);
    }

    /// <summary>Opens a PDF from a stream, which is read to its end and left open, with options. See <see cref="Open(string, PdfOpenOptions)"/>.</summary>
    /// <param name="stream">The stream to read the file from.</param>
    /// <param name="options">How to open it.</param>
    /// <exception cref="ArgumentNullException">The stream or the options are null.</exception>
    /// <exception cref="ArgumentException">The stream cannot be read.</exception>
    /// <exception cref="PdfFormatException">The file is not a PDF or is damaged beyond repair, or it needs repair and the options are strict.</exception>
    /// <exception cref="PdfPasswordException">The file is protected and the password is missing or wrong.</exception>
    /// <exception cref="PdfNotSupportedException">The file needs something NuxPdf does not have.</exception>
    [OverloadResolutionPriority(1)]
    public static PdfDocument Open(Stream stream, PdfOpenOptions options)
    {
        RequireReadable(stream);
        ArgumentNullException.ThrowIfNull(options);
        return Read(ReadToEnd(stream), options.Password, options.Strict, options.MaxDecodedSize, options.AsInABrowser);
    }

    /// <summary>Opens a PDF from its bytes, with options. The array is not copied: do not change it while the document, or another that took pages from it, is still to be saved or read. See <see cref="Open(string, PdfOpenOptions)"/>.</summary>
    /// <param name="data">The bytes of the file.</param>
    /// <param name="options">How to open it.</param>
    /// <exception cref="ArgumentNullException">The data or the options are null.</exception>
    /// <exception cref="PdfFormatException">The file is not a PDF or is damaged beyond repair, or it needs repair and the options are strict.</exception>
    /// <exception cref="PdfPasswordException">The file is protected and the password is missing or wrong.</exception>
    /// <exception cref="PdfNotSupportedException">The file needs something NuxPdf does not have.</exception>
    [OverloadResolutionPriority(1)]
    public static PdfDocument Open(byte[] data, PdfOpenOptions options)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(options);
        return Read(data, options.Password, options.Strict, options.MaxDecodedSize, options.AsInABrowser);
    }

    /// <summary>Says what to do where a stream gave nothing because it stands behind what it holds.</summary>
    internal static void RefuseSpentStream(Stream stream, byte[] data)
    {
        if (data.Length == 0 && stream.CanSeek && stream.Position > 0)
            throw new PdfFormatException($"{IO.PdfReader.NothingInIt} The stream holds nothing from where it stands, so set {nameof(Stream.Position)} to 0 before the call.");
    }

    /// <exception cref="ArgumentNullException">The stream is null.</exception>
    /// <exception cref="ArgumentException">The stream cannot be read.</exception>
    internal static void RequireReadable(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead) throw new ArgumentException("The stream cannot be read: a PDF can only be opened from a stream that can.", nameof(stream));
    }

    private static byte[] ReadToEnd(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        byte[] data = ms.ToArray();
        RefuseSpentStream(stream, data);
        return data;
    }

    // Nothing is caught here. The reader checks what the file says and throws PdfFormatException itself; any
    // other exception out of it is a defect of this library, and reaches the caller as what it is.
    private static PdfDocument Read(byte[] data, string? password, bool strict, long maxDecodedSize = PdfOpenOptions.DefaultMaxDecodedSize, bool asInABrowser = false) =>
        new(new PdfReader(data, password ?? "", new PdfWarningLog(strict), maxDecodedSize, asInABrowser: asInABrowser));

    private static readonly string[] Inheritable = { "Resources", "MediaBox", "CropBox", "Rotate" };

    // NUXPDF-210. The entries whose loss changes what the document shows or holds: see PdfWarningKind.EntryLost. A
    // group of pages hands down four of them, and nothing else of it is of its pages.
    private static readonly string[] LostFromACatalog = { "AcroForm", "Outlines", "Names", "StructTreeRoot" };
    private static readonly string[] LostFromAPage = { "MediaBox", "CropBox", "Rotate", "Contents", "Resources", "Annots", "UserUnit" };

    private void TellOfALostEntry(PdfObject nodeRef, PdfDictionary node, bool isLeaf, PdfDictionary inherited) =>
        _file!.EntryLost(nodeRef, node, isLeaf ? LostFromAPage : Inheritable, name => isLeaf
            ? PdfWarningLog.Say($"The object is page {_pages.Count + 1} of the document as the file was opened, which without this entry {WithoutIts(name)}") + (Array.IndexOf(Inheritable, name) >= 0 && inherited[name] != null ? ": what a group of pages above it says is used in its place." : ".")
            : PdfWarningLog.Say($"The object is a group of pages, which says this for the pages in it that do not say it themselves: each of those {WithoutIts(name)}."));

    /// <summary>What a page is without an entry, as a message says it.</summary>
    private static string WithoutIts(string name) => name switch
    {
        "MediaBox" => "can have another size",
        "CropBox" => "can show more of its sheet than it did",
        "Rotate" => "can be shown turned another way",
        "Contents" => "is empty",
        "Resources" => "can be shown without its fonts and pictures",
        "UserUnit" => "can be larger or smaller on paper than it was",
        _ => "has no form fields, links and comments",
    };

    // The resources that a group of pages gives to the pages beneath it, where they are part of the group and no object of their
    // own, with these pages. All have the one dictionary here, and in the file each has a copy.
    private readonly Dictionary<PdfDictionary, List<PdfDictionary>> _handedDown = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Makes the resources that a page has from the group above it an object of its own, for all pages that have them. What is
    /// drawn on any of the pages is named in them: written with each page, that is the square of the pages.
    /// </summary>
    private void NameHandedDown(PdfDictionary page)
    {
        if (page["Resources"] is not PdfDictionary own || !_handedDown.Remove(own, out var pages) || pages.Count == 1) return;
        var one = new PdfRef(own);
        // A program can have given a page others.
        foreach (var each in pages) if (ReferenceEquals(each["Resources"], own)) each["Resources"] = one;
    }

    /// <summary>
    /// Whether an object takes no more than some 1,000 bytes in the file. What it refers to is not part of it. This is asked
    /// for every field that is drawn, as a program can change what it names: it goes no further than the 1,000 and allocates nothing.
    /// </summary>
    internal static bool IsShort(PdfObject what)
    {
        int left = 1_000;
        return Fits(what, ref left);

        // Each object takes some of what is left, so that no file and no program can nest them too deep for this.
        static bool Fits(PdfObject of, ref int left)
        {
            left -= 6 + (of switch { PdfString s => s.Bytes.Length, PdfName n => n.Value.Length, _ => 0 });
            if (left < 0) return false;
            if (of is PdfArray a) { foreach (var item in a.Items) if (!Fits(item, ref left)) return false; }
            else if (of is PdfDictionary d)
                foreach (var (key, value) in d.Entries)
                {
                    left -= key.Length;
                    if (!Fits(value, ref left)) return false;
                }
            return true;
        }
    }

    // More levels than any real file has. A tree of a million pages, ten to a node, is six deep.
    private const int DeepestPageTree = 100;

    /// <summary>An object of the file as a message names it: by its number when it has one.</summary>
    private static string Named(PdfObject reference, string otherwise) =>
        reference is PdfRef { Number: > 0 } r ? PdfWarningLog.Say($"object {r.Number}") : otherwise;

    private static int? NumberOf(PdfObject reference) => reference is PdfRef { Number: > 0 } r ? r.Number : null;

    internal static string KindOf(PdfObject value) => value switch
    {
        PdfNull => "null, or an object that is missing or could not be read",
        PdfDictionary => "a dictionary",
        PdfStream => "a stream",
        PdfArray => "an array",
        PdfNumber => "a number",
        PdfString => "a string",
        PdfName => "a name",
        _ => "a truth value",
    };

    /// <summary>What reading the page tree keeps track of: the nodes it has taken, and those it is inside of.</summary>
    private sealed class PageTreeWalk
    {
        public readonly HashSet<PdfDictionary> Seen = new(ReferenceEqualityComparer.Instance);
        public readonly HashSet<PdfDictionary> Above = new(ReferenceEqualityComparer.Instance);
        /// <summary>The lists of kids that were gone through.</summary>
        public readonly HashSet<PdfArray> Lists = new(ReferenceEqualityComparer.Instance);
        /// <summary>What was said to be listed more than once. A file can list one page a million times, and it is said once.</summary>
        public readonly HashSet<PdfObject> SaidTwice = new(ReferenceEqualityComparer.Instance);
    }

    /// <summary>The place where the page tree lists a node, as a message starts with it.</summary>
    /// <param name="parent">The group of pages that lists it, or null for the root, which the catalog names.</param>
    /// <param name="index">Where it is in the list of that group, counted from 0.</param>
    private static string ListedAt(PdfObject? parent, int index) => parent is null
        ? "What the document catalog names as the pages of the document (/Pages)"
        : PdfWarningLog.Say($"Entry {index + 1} in the list of pages (/Kids) of {Named(parent, "a group of pages")}");

    private static string AndSo(PdfObject? parent) => parent is null
        ? " The document was opened without pages."
        : " It was skipped, so the document may have fewer pages than the file was meant to have.";

    private void CollectPages(PdfObject nodeRef, PdfDictionary node, PdfDictionary inherited, PageTreeWalk walk, PdfObject? parent, int index, int depth = 0)
    {
        if (depth > DeepestPageTree)
            throw new PdfFormatException(PdfWarningLog.Say($"The page tree of the file is nested more than {DeepestPageTree} levels deep, which no real file is. NuxPdf does not open such a file."));
        if (depth > StackLeft.NotAskedUpTo) StackLeft.IsEnough();
        string? type = node.GetName("Type");
        // A node says what it is with /Type. A file that is damaged, or made to do harm, can list any dictionary
        // as a page: the document catalog, or a font. Taking such a thing for a page would write the entries of
        // a page into it when the file is saved. So what is the catalog, or says it is something else than a
        // page or a group of pages, is no page.
        bool isCatalog = ReferenceEquals(node, Catalog);
        if (isCatalog || type is not (null or "Page" or "Pages"))
        {
            // What a protected file holds is not quoted: whoever reads the warnings may not have its password.
            string what = isCatalog ? "the document catalog" : _file is { Encrypted: true } ? "a dictionary that says it is of another type (/Type)"
                : PdfWarningLog.Say($"a dictionary that says it is of the type '{PdfParser.Shown(type!)}' (/Type)");
            _log.Add(PdfWarningKind.PageTreeNodeSkipped,
                PdfWarningLog.Say($"{ListedAt(parent, index)} is {(nodeRef is PdfRef { Number: > 0 } r ? PdfWarningLog.Say($"object {r.Number}, which is ") : "")}{what}, not a page or a group of pages.{AndSo(parent)}"),
                NumberOf(nodeRef));
            return;
        }
        if (!walk.Seen.Add(node))
        {
            // A page that is listed twice would be one page object at two places in the document, and a group
            // that is listed beneath itself would never end.
            bool beneathItself = walk.Above.Contains(node);
            if (!beneathItself && !walk.SaidTwice.Add(nodeRef)) return;
            _log.Add(PdfWarningKind.PageTreeNodeSkipped, beneathItself
                ? PdfWarningLog.Say($"{ListedAt(parent, index)} is {Named(nodeRef, "a group of pages")}, a group of pages that this entry is itself beneath. It was skipped, because a group cannot be one of the pages it holds.")
                : PdfWarningLog.Say($"The page tree lists {Named(nodeRef, "one of its nodes")} more than once. It is used where it comes first and was skipped after that, so the document may have fewer pages than a viewer shows for the file."),
                NumberOf(nodeRef));
            return;
        }
        // A node that does not say what it is, is taken for a page when it has no list of kids, and for a
        // group of pages when it has one: files whose pages leave /Type out exist, and reading them so loses
        // nothing. That is not reported.
        // One that says that it is a page, and shows nothing and lists pages, is the group of them, unless they say that they belong to another (NUXPDF-322).
        bool listsPages = type == "Page" && ListsPages(node, walk, itsOwn: false);
        bool isLeaf = type is null ? node.Get("Kids") is null : type == "Page"
            && !(listsPages && node.Get("Contents") is null or PdfNull && node.Get("Annots") is null or PdfNull && ListsPages(node, walk, itsOwn: true));
        // Asked first, so that a file with nothing left out pays nothing for this.
        if (_file is { AnEntryWasLeftOut: true }) TellOfALostEntry(nodeRef, node, isLeaf, inherited);
        // Resources that are not a dictionary, null, a number or a reference to an object that is missing among them,
        // are none: a page under such a node, or a page that has such resources itself, takes those of the nodes above.
        // Resources that are a stream are read from its dictionary, as viewers read them, without what makes it a stream.
        if (node.ContainsKey("Resources") && node["Resources"]!.Resolve() is PdfStream held)
        {
            var kept = new PdfDictionary();
            foreach (var (key, value) in held.Dictionary.Entries)
                if (key is not ("Length" or "Filter" or "DecodeParms" or "F" or "FFilter" or "FDecodeParms" or "DL")) kept[key] = value;
            node["Resources"] = kept;
        }
        if (node.ContainsKey("Resources") && node["Resources"]!.Resolve() is not PdfDictionary) node.Remove("Resources");
        if (isLeaf)
        {
            // Make the page self-contained so it can be moved or copied without its ancestors.
            // A box of its own that cannot be used still stands in place of the one a node above has, as it
            // does in a viewer. A warning about the size of such a page says that there is one above.
            bool hidesAMediaBox = node.ContainsKey("MediaBox") && PdfPage.FourNumbers(inherited, "MediaBox") is not null;
            const string NoMediaBox = "neither it nor a node above it in the page tree has a /MediaBox of four numbers";
            const string OwnMediaBox = "its own /MediaBox is not four numbers, and it stands in place of the /MediaBox that a node above it in the page tree has";
            foreach (var key in Inheritable)
                if (!node.ContainsKey(key) && inherited[key] is { } v)
                {
                    node[key] = v;
                    if (key != "Resources" || v is not PdfDictionary direct) continue;
                    if (!_handedDown.TryGetValue(direct, out var pages)) _handedDown[direct] = pages = new();
                    pages.Add(node);
                }
            // A page has to say that it is one, and has to have resources, if only none (ISO 32000-1, 7.7.3.3). A
            // damaged file can leave both out. The file that is saved says them, as it says the size below.
            if (type is null) node.Set("Type", "Page");
            // With a list of pages in it, other programs take a page for a group.
            if (listsPages)
                _log.Add(PdfWarningKind.PageTreeNodeSkipped,
                    PdfWarningLog.Say($"{ListedAt(parent, index)} is {Named(nodeRef, "a dictionary")}, which says that it is a page (/Type) and has a list of other pages (/Kids) as well. It is used as a page, and the list was skipped, so the document may have fewer pages than the file was meant to have."),
                    NumberOf(nodeRef));
            node.Remove("Kids");
            if (!node.ContainsKey("Resources")) node["Resources"] = new PdfDictionary();
            if (PdfPage.UsableBox(node, "MediaBox") is null && PdfPage.UsableBox(node, "CropBox") is { } shown)
            {
                // A page has to have a media box, the size of its sheet (ISO 32000-1, 7.7.3.3); the crop box
                // only says which part of the sheet is shown. A page that has the second and not the first is
                // shown as its crop box says, so that box is the smallest sheet it can have. Nothing changes
                // in how the page looks, and the file that is saved has what the format asks for.
                string box = PdfWarningLog.Say($"[{PdfNumber.Format(shown.Number(0))} {PdfNumber.Format(shown.Number(1))} {PdfNumber.Format(shown.Number(2))} {PdfNumber.Format(shown.Number(3))}]");
                string why = PdfPage.FourNumbers(node, "MediaBox") is not null
                    ? "its /MediaBox spans no area"
                    : hidesAMediaBox ? OwnMediaBox : NoMediaBox;
                _log.Add(PdfWarningKind.PageSizeAssumed,
                    PdfWarningLog.Say($"Page {_pages.Count + 1} ({Named(nodeRef, "which has no object number")}) does not say how large its sheet is: {why}. It does say which part is shown, with its /CropBox of {box}. That box is used as its /MediaBox as well, so the page is shown as before."),
                    NumberOf(nodeRef));
                node["MediaBox"] = new PdfArray(shown.Number(0), shown.Number(1), shown.Number(2), shown.Number(3));
            }
            else if (PdfPage.UsableBox(node, "MediaBox") is null)
            {
                // Four numbers that span no area, as [0 0 0 0] does, are no size: the page would be nothing.
                string why = PdfPage.FourNumbers(node, "MediaBox") is { } flat
                    ? PdfWarningLog.Say($"its /MediaBox, [{PdfNumber.Format(flat.Number(0))} {PdfNumber.Format(flat.Number(1))} {PdfNumber.Format(flat.Number(2))} {PdfNumber.Format(flat.Number(3))}], spans no area")
                    : hidesAMediaBox ? OwnMediaBox : NoMediaBox;
                _log.Add(PdfWarningKind.PageSizeAssumed,
                    PdfWarningLog.Say($"Page {_pages.Count + 1} ({Named(nodeRef, "which has no object number")}) does not say how large it is: {why}. The size of US Letter, 612 by 792 points, is used for it."),
                    NumberOf(nodeRef));
                // The page is given the size that is used for it, so that the file that is saved says it and
                // needs no repair when it is opened again.
                node["MediaBox"] = new PdfArray(0, 0, PageSize.Letter.Width, PageSize.Letter.Height);
            }
            var page = new PdfPage(this, nodeRef as PdfRef ?? new PdfRef(node), node, loaded: true) { CameWithTheFile = true };
            // A page is turned by a multiple of 90 degrees or not at all. Anything else is read as the nearest
            // of them, and what is not a number as not turned.
            if (node.Get("Rotate") is { } turn && !(turn is PdfNumber { } degrees && degrees.Value % 90 == 0 && Math.Abs(degrees.Value) <= int.MaxValue))
            {
                int used = page.Rotation;
                _log.Add(PdfWarningKind.PageRotationAssumed,
                    PdfWarningLog.Say($"Page {_pages.Count + 1} ({Named(nodeRef, "which has no object number")}) says how far it is turned when it is shown (/Rotate) with {(turn is PdfNumber number ? PdfWarningLog.Say($"{PdfNumber.Format(number.Value)}, which is not a multiple of 90 degrees") : PdfWarningLog.Say($"{KindOf(turn)}, where a number of degrees has to stand"))}. It is read as turned by {used} degrees."),
                    NumberOf(nodeRef));
                // As with the size: the file that is saved says what was used.
                node.Set("Rotate", (long)used);
            }
            _pages.Add(page);
            _pageOf[node] = page;
            return;
        }
        var passDown = new PdfDictionary(inherited);
        foreach (var key in Inheritable)
            // What is long is one object for all pages beneath, and not a copy in each.
            if (node[key] is { } v) passDown[key] = v is PdfRef || IsShort(v) ? v : new PdfRef(v);
        if (node.Get("Kids") is not PdfArray kids)
        {
            _log.Add(PdfWarningKind.PageTreeNodeSkipped,
                PdfWarningLog.Say($"A group of pages in the page tree ({Named(nodeRef, "which has no object number")}) has no list of the pages in it: its /Kids is missing or is not an array. It adds no pages to the document."),
                NumberOf(nodeRef));
            return;
        }
        // Whatever a list holds was taken where the list came first. Thousands of groups can share one of thousands.
        if (!walk.Lists.Add(kids))
        {
            if (kids.Count > 0)
                _log.Add(PdfWarningKind.PageTreeNodeSkipped,
                    PdfWarningLog.Say($"{ListedAt(parent, index)} is {Named(nodeRef, "a group of pages")}, a group of pages whose list of pages (/Kids) is that of another group too. The pages in it are used where the list comes first and were skipped after that, so the document may have fewer pages than a viewer shows for the file."),
                    NumberOf(nodeRef));
            return;
        }
        walk.Above.Add(node);
        for (int i = 0; i < kids.Items.Count; i++)
        {
            var kid = kids.Items[i];
            var value = kid.Resolve();
            if (value is PdfDictionary kd) CollectPages(kid, kd, passDown, walk, nodeRef, i, depth + 1);
            else
                _log.Add(PdfWarningKind.PageTreeNodeSkipped,
                    PdfWarningLog.Say($"{ListedAt(nodeRef, i)} is {(kid is PdfRef { Number: > 0 } r ? PdfWarningLog.Say($"object {r.Number}, which is ") : "")}{KindOf(value)}, not a page or a group of pages.{AndSo(nodeRef)}"),
                    NumberOf(kid));
        }
        walk.Above.Remove(node);
    }

    /// <summary>Whether a node that says that it is a page has a list with a page or a group of pages that was not met yet. Looks at the first hundred: a file can have thousands of such nodes with one long list.
    /// With <paramref name="itsOwn"/> only where none of them says that it belongs to another group (/Parent).</summary>
    private static bool ListsPages(PdfDictionary node, PageTreeWalk walk, bool itsOwn)
    {
        if (node.Get("Kids") is not PdfArray kids) return false;
        bool any = false;
        for (int i = 0; i < Math.Min(kids.Count, 100); i++)
        {
            if (kids.Items[i].Resolve() is not PdfDictionary kid || kid.GetName("Type") is not ("Page" or "Pages") || walk.Seen.Contains(kid)) continue;
            if (!itsOwn) return true;
            if (kid.GetDict("Parent") is { } parent && !ReferenceEquals(parent, node)) return false;
            any = true;
        }
        return any;
    }

    // ---- pages ----------------------------------------------------------------------------

    /// <summary>
    /// Adds an empty page of US Letter size, portrait, at the end and returns it. For another size give one:
    /// <c>AddPage(PageSize.A4)</c>.
    /// </summary>
    public PdfPage AddPage() => AddPage(PageSize.Letter);
    /// <summary>Adds an empty page of the size, in points, at the end and returns it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The width or the height is not a number from 0.000000000001 to 2,147,483,647. No page is added.
    /// </exception>
    public PdfPage AddPage(PageSize size)
    {
        using var turn = TakeTurn();
        return InsertPage(_pages.Count, size);
    }

    /// <summary>Adds an empty page before the page that is at an index now and returns it.</summary>
    /// <param name="index">The index the new page gets, counted from 0. The number of pages puts it at the
    /// end.</param>
    /// <param name="size">The size of the page in points.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is below 0 or above the number of pages, or the width or the height is not a
    /// number from 0.000000000001 to 2,147,483,647. No page is added.
    /// </exception>
    public PdfPage InsertPage(int index, PageSize size)
    {
        using var turn = TakeTurn();
        PdfPage.CheckNewSize(size, nameof(size));
        if (index < 0 || index > _pages.Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"A page cannot be inserted at {index}: the document has {Counted(_pages.Count)}, so {nameof(index)} is 0 to {_pages.Count}."));
        return Insert(index, size);
    }

    /// <summary>
    /// For the layout of a <see cref="Layout.Document"/>, whose page sizes come from its page setup: they were
    /// checked when they were set there.
    /// </summary>
    internal PdfPage AddLaidOutPage(PageSize size) => Insert(_pages.Count, size);

    private PdfPage Insert(int index, PageSize size)
    {
        using var turn = TakeTurn();
        var dict = new PdfDictionary();
        dict.Set("Type", "Page");
        dict["MediaBox"] = new PdfArray(0, 0, size.Width, size.Height);
        dict["Resources"] = new PdfDictionary();
        var page = new PdfPage(this, new PdfRef(dict), dict, loaded: false);
        Touch();
        _pages.Insert(index, page);
        _pageOf[dict] = page;
        return page;
    }

    /// <summary>
    /// Takes a page out of the document. When the document is saved, what belonged to the page goes with it:
    /// links and bookmarks that lead to it, named destinations, form fields that were only on it, its tags, the
    /// layers that nothing else in the document names, and pictures, forms and fonts that no other page uses.
    /// The bookmarks beneath a bookmark that goes move up into its place when they lead to pages that stay.
    /// Until the save, a bookmark that led to the page is still in <see cref="Outline"/>, and its
    /// <see cref="PdfOutlineItem.Page"/> is null. A form field that was only on removed pages is no longer in
    /// <see cref="PdfForm.Fields"/> at once, and setting one that the program still holds throws <see cref="InvalidOperationException"/>.
    /// </summary>
    /// <remarks>
    /// Pages of a file can share one list of the pictures, forms and fonts that all of them show. The first save after one of them was
    /// removed then reads the content of all the others, to see what they use. Where content cannot be read, everything
    /// in the list is kept, with a warning of the kind <see cref="PdfWarningKind.StreamNotDecoded"/>. In a document
    /// opened with <see cref="PdfOpenOptions.Strict"/> the save throws <see cref="PdfFormatException"/>.
    /// <para>An embedded TrueType font that NuxPdf wrote is saved without the glyphs that only removed pages showed. It keeps them
    /// where the content that is left cannot be followed with certainty, and where a form field is typed in with it.</para>
    /// </remarks>
    public void RemovePage(int index)
    {
        using var turn = TakeTurn();
        CheckPlaceOfAPage(index, _pages.Count, nameof(index));
        var page = _pages[index];
        Touch();
        _pages.RemoveAt(index);
        _pageOf.Remove(page.Dictionary);
        _wasPage.Add(page.Dictionary);
        _removedPages.Add(page.Dictionary);
        if (!CutComments.None)
            foreach (var item in page.Dict.GetArray("Annots")?.Items ?? []) if (item.Resolve() is PdfDictionary annotation) CutComments.Say(Log, annotation, null);
        RemovedAPageOfTheFile |= page.CameWithTheFile;
    }

    /// <summary>Whether a page was removed that the file had when it was opened: not one that was added or imported since.</summary>
    internal bool RemovedAPageOfTheFile { get; private set; }

    /// <summary>
    /// Moves a page to another place; the pages between move up or down by one. Links and bookmarks still lead to the
    /// page they led to.
    /// </summary>
    /// <param name="from">The index of the page now, counted from 0.</param>
    /// <param name="to">The index the page has afterwards.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="from"/> or <paramref name="to"/> is not the index of a page. The pages stay as they were.
    /// </exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var pdf = PdfDocument.Open("a.pdf");
    /// // The last page becomes the first.
    /// pdf.MovePage(pdf.Pages.Count - 1, 0);
    /// pdf.Save("reordered.pdf");
    /// </code>
    /// </example>
    public void MovePage(int from, int to)
    {
        using var turn = TakeTurn();
        CheckPlaceOfAPage(from, _pages.Count, nameof(from));
        CheckPlaceOfAPage(to, _pages.Count, nameof(to));
        var p = _pages[from];
        Touch();
        _pages.RemoveAt(from);
        _pages.Insert(to, p);
    }

    private static void CheckPlaceOfAPage(int index, int pages, string parameter)
    {
        if (index < 0 || index >= pages)
            throw new ArgumentOutOfRangeException(parameter, index, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"There is no page at {index}: the document has {Counted(pages)}, counted from 0."));
    }

    private static string Counted(int pages) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{pages} {(pages == 1 ? "page" : "pages")}");

    /// <summary>
    /// Copies pages from another document to the end of this one. The copy is made now: what is done to the
    /// source afterwards does not change it, and the source need not have been saved.
    /// </summary>
    /// <remarks>
    /// <para>Form fields come along with the pages they are shown on. A field shown on several pages comes with its
    /// widgets on the imported pages only, and a field shown on none of them stays behind. When this document has
    /// a field of the same name at the top of its form already, from another document, the one that comes later
    /// is renamed: name_2, name_3 and so on. Links to pages that are not imported are removed when saving.</para>
    /// <para>A page that is imported again is copied again. Each copy has annotations and form fields of its own,
    /// so a field on one copy is filled in without changing the other, and the fields of a later copy are renamed
    /// in the same way: name_2, name_3 and so on. The copies share their content, fonts and images, so each copy
    /// adds little to the file.</para>
    /// <para>The form fields of the second copies of a document's pages belong together as those of the first
    /// copies do, in however many calls the copies are made. A field that is shown on several pages is one field
    /// on the second copies of those pages. When only one of its pages is imported a second time, that copy has
    /// a second field with the one widget and the value the source has then, and the widget of another page
    /// joins that field when that page is imported a second time. The same holds for the third copies, and so
    /// on.</para>
    /// <para>A copy that has been removed from this document still counts: when its page is imported again, that
    /// is a further copy. Its fields are new ones, which do not join a field that the removed copy shared with
    /// copies of other pages, and each gets the first name that is free, so name_2 can stand beside other_3.</para>
    /// <para>Links do not go by which copy they are on. A link to a page of the source, its own page or another,
    /// leads to the copy of that page that is made in the same call. When that page is not among the pages of the
    /// call, the link leads to the copy of it that was made last, or, when there is none yet, to the one that is
    /// made next. So when the pages of a document are imported a second time in one call, the links of the second
    /// copies stay among the second copies. When the first page is imported twice and then the second page
    /// twice, in a call each, the link to the first page on the first copy of the second page leads to the second
    /// copy of the first page, which was made last. A link that gives its target by name leads to the page itself in the
    /// copy, also when two sources use the same name. The names are not copied: a link from another file to one of them leads nowhere.</para>
    /// <para>Layers (optional content) that the pages name come along, hidden or shown as they are when the source is
    /// opened, printed or exported. Each has a copy of its own here, also beside one of the same name. Layers that
    /// the pages do not name stay behind. The other sets of layer settings a file may have (<c>/Configs</c>) are not
    /// copied, and when the settings of two files are made for different purposes (<c>/Intent</c>), a layer that is
    /// switched off is hidden for all of them: <see cref="Warnings"/> of this document says either. An entry of
    /// the settings that is damaged is read as if it were not there, as viewers do. When a layer comes along, both
    /// documents have a warning of it, and a source opened with <see cref="PdfOpenOptions.Strict"/> refuses it.</para>
    /// <para>Pages of a file can share one list of the pictures, forms and fonts that all of them show. When not all of
    /// them are imported, those that are bring what their content names. Where content cannot be read, everything in the list comes along,
    /// with a warning of the kind <see cref="PdfWarningKind.StreamNotDecoded"/> in this document; a source opened with
    /// <see cref="PdfOpenOptions.Strict"/> refuses it.</para>
    /// <para>Documents that were just made share what they have in common here: text in the same embedded <see cref="PdfFontFace"/>
    /// has one font in the saved file, unless a glyph stands for different characters in two of them, and the same
    /// <see cref="PdfImage"/> is there once. In memory each document that came keeps its own. The fonts and pictures of
    /// opened files are copied for each file. When only some pages of a file that NuxPdf wrote are imported, its embedded TrueType fonts
    /// are saved with the glyphs that these pages show.</para>
    /// <para>The tags for screen readers come along with what they stand for, so a document whose parts are all tagged is tagged. The tags of each source
    /// follow those that are there, and a type, a class or an identifier that means something else in another part gets another name, such as Heading_2. Of a tag
    /// that goes over several pages, such as a table, the part on the imported pages comes. When only some pages have tags, <see cref="Warnings"/> says so
    /// (<see cref="PdfWarningKind.TagsIncomplete"/>), and so it does when the tags of a source are damaged or more than NuxPdf reads and stay behind: more than 1,000,000, or nested 500 levels deep.
    /// What the program draws on a page that came with its tags is decoration, unless it uses <see cref="Structure"/> of this document.</para>
    /// <para>A new document without a <see cref="Language"/> gets that of the pages, for as long as all that come have the same one. One that is set stays.</para>
    /// <para>Bookmarks that lead to the pages come along and follow those of this document. One whose page does not come stays behind,
    /// and those beneath it move up. A bookmark without a page comes with one beneath it, and one that opens a web address or another
    /// file when all pages come in one call. Scripts behind a bookmark never come. <see cref="PdfImportOptions"/> puts the bookmarks of the source
    /// beneath one with a title you give, or leaves them out. When the pages of a source come in several calls and nothing else in between, its bookmarks stay one tree.</para>
    /// <para>Page labels, the numbers such as "iv" that a viewer shows for the pages, come along: each page keeps the one it had. A page of a document
    /// without labels has its place there as its label. When no document has labels, none are made. Once labels came, they
    /// also stay with their pages when pages are moved or removed.</para>
    /// <para>Files that are attached to the source as a whole are not copied: <see cref="Warnings"/> of this document
    /// says so, once for each source and with their number
    /// (<see cref="PdfWarningKind.AttachmentsNotImported"/>). <see cref="PdfImportOptions.AttachedFiles"/> brings them, when all pages of the source come in one call. A file that belongs to a page comes along with it: one in an annotation for an
    /// attached file, and one that the page names as an associated file (<c>/AF</c>).</para>
    /// <para>Protection belongs to the document that is saved, never to pages. Pages of a protected file come under
    /// the protection of this document when <see cref="PdfSecurity.Encrypt"/> or
    /// <see cref="PdfSecurity.RemoveEncryption"/> was called on it, before the import or after it, and when it was
    /// opened from a file protected in the same way with the same passwords: the same file opened again (a copy
    /// saved again counts only under AES-256, which keeps its key and its entries). Otherwise, in a document
    /// without protection and in one protected in another way (other passwords, permissions or encryption), saving throws
    /// <see cref="InvalidOperationException"/> until one of the two calls is made. That holds for pages that were
    /// removed since, and for pages that came from a document that holds such pages itself. A source on which
    /// <see cref="PdfSecurity.RemoveEncryption"/> was called counts as not protected; one on which
    /// <see cref="PdfSecurity.Encrypt"/> was called, as protected with passwords of its own.</para>
    /// <para><b>A page a call.</b> The pages of a file may be imported one in a call, into one document or into a
    /// document for each. While the source is as it was opened from its file, its pages and its form are read once,
    /// and a call costs by the pages it imports, with two kinds of form left out: a field that the form does not
    /// list, with a widget on every page, is read whole for every target (2,000 pages into a document each: about
    /// 2.5 seconds and 2 GB of allocations; 4,000: 8 seconds and 6 GB), and a group of radio buttons with a
    /// button on every page and a list of values beside them is gone through for every button (0.4 GB for 2,000
    /// pages, 1.4 GB for 4,000). Every call reads all the pages and the form of the source again,
    /// to see which annotations belong to pages that are not imported, once the source may have changed: after its
    /// <see cref="Catalog"/>, <see cref="Trailer"/>, <see cref="Form"/>, <see cref="Outline"/> or
    /// <see cref="Structure"/> was asked for or its <see cref="Language"/> or <see cref="PrintScaling"/> was set;
    /// after the <see cref="PdfPage.Dictionary"/> of one of its pages was asked for, a page was drawn on
    /// (<see cref="PdfPage.Graphics"/>, <see cref="PdfPage.CreateGraphics"/>), given a link or made the target of
    /// one, or its size or rotation was set; after a page was added, removed or moved or pages
    /// were imported into it; after it was saved; and for a source that was not opened from a file. Reading a
    /// property that is a value, such as <see cref="Info"/>, <see cref="Language"/> or the size of a page, changes
    /// nothing. A page a call then costs the square of the pages: import the pages that go into one document in
    /// one call, or split the file before anything else is done with it.</para>
    /// <para>Into one document, a call adds its fields to the lists of fields that the call before left, and costs
    /// by its pages, if nothing was ever done to this document but importing into it, the call before that brought
    /// fields was for the same source and the same copy of its pages, and the call does not bring the last page of
    /// the source. Otherwise it makes the lists anew from every field that has come: after one of the things above
    /// was done to this document, when pages of two sources come in turn, and when each page is imported twice in
    /// turn (2,000 such calls: 0.6 GB of allocations; 4,000: 2.3 GB and 16 seconds).</para>
    /// </remarks>
    /// <param name="source">Document to copy from; it is not modified.</param>
    /// <param name="start">Zero-based index of the first page.</param>
    /// <param name="count">Number of pages, or -1 for all remaining pages.</param>
    /// <exception cref="ArgumentNullException">The source is null.</exception>
    /// <exception cref="PdfFormatException">
    /// The source was opened with <see cref="PdfOpenOptions.Strict"/> and what its pages need is damaged, or its bookmarks, page labels or tags are. No page has come then. The
    /// objects of a file are read when they are first needed, which for many of them is now. Without Strict
    /// the damage is added to the <see cref="Warnings"/> of the source. A page keeps the mode of the file it
    /// came from: damage that is found on it later, in this document, is thrown here if the source was opened
    /// with Strict, and is added to the <see cref="Warnings"/> of this document if it was not. It is also
    /// thrown, with Strict or without, when what the pages need unpacks to more than
    /// <see cref="PdfOpenOptions.MaxDecodedSize"/> allows.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">
    /// A stream that the pages need is protected in a way NuxPdf cannot read. Such a stream is refused when it
    /// is read, which for the pages of the source is now, with Strict or without.
    /// </exception>
    /// <exception cref="PdfPasswordException">
    /// The source was opened from a protected file without its owner password: its <see cref="PdfSecurity.HasOwnerAccess"/>
    /// is false. A file that opens without a password is copied from where it permits <see cref="PdfPermissions.CopyContent"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Something the pages need cannot be copied, and could not be saved: a dictionary or an array that holds itself, or
    /// a value that is inside 200 or more of them. The message says where. An object of another file that was put into
    /// the source is not noticed: it is copied with the page.
    /// </exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var merged = PdfDocument.Open("a.pdf");
    /// merged.ImportPages(PdfDocument.Open("b.pdf"));
    /// merged.Save("merged.pdf");
    /// </code>
    /// </example>
    public IReadOnlyList<PdfPage> ImportPages(PdfDocument source, int start = 0, int count = -1) => ImportPages(source, PdfImportOptions.Default, start, count);

    /// <summary>The same as <see cref="ImportPages(PdfDocument, int, int)"/>, which describes it, with a say in what comes along with the pages.</summary>
    /// <param name="source">Document to copy from; it is not modified.</param>
    /// <param name="options">What comes along, such as a bookmark for the source.</param>
    /// <param name="start">Zero-based index of the first page.</param>
    /// <param name="count">Number of pages, or -1 for all remaining pages.</param>
    /// <returns>The copies, in the order of the pages of the source.</returns>
    /// <exception cref="ArgumentNullException">The source or the options are null.</exception>
    /// <exception cref="ArgumentException">The source is this document.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The source does not have these pages.</exception>
    /// <exception cref="PdfFormatException">The source is damaged: see <see cref="ImportPages(PdfDocument, int, int)"/>.</exception>
    /// <exception cref="PdfNotSupportedException">A stream that the pages need cannot be read.</exception>
    /// <exception cref="PdfPasswordException">The source was opened from a protected file without its owner password, and its file does not permit copying: see <see cref="PdfSecurity"/>.</exception>
    /// <exception cref="InvalidOperationException">Something the pages need cannot be copied: see <see cref="ImportPages(PdfDocument, int, int)"/>.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var merged = new PdfDocument();
    /// merged.ImportPages(PdfDocument.Open("a.pdf"), new PdfImportOptions { OutlineTitle = "Contract" });
    /// merged.ImportPages(PdfDocument.Open("b.pdf"), new PdfImportOptions { OutlineTitle = "Terms" });
    /// merged.Save("merged.pdf");
    /// </code>
    /// </example>
    public IReadOnlyList<PdfPage> ImportPages(PdfDocument source, PdfImportOptions options, int start = 0, int count = -1)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        if (ReferenceEquals(source, this)) throw new ArgumentException($"A document cannot import its own pages. To copy a page, open what {nameof(ToArray)}() gives as a second document and import from that one.", nameof(source));
        // The source too: its fonts are finished, and its objects are read.
        using var turn = TakeTurn();
        using var ofSource = source.TakeTurn();
        source.Security.RequirePermissionToCopy("copy its pages");
        int has = source._pages.Count;
        bool isEmpty = _pages.Count == 0 && Language is null;
        if (start < 0 || start > has)
            throw new ArgumentOutOfRangeException(nameof(start), start, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"Pages cannot be imported from index {start}: {nameof(source)} has {Counted(has)}, counted from 0."));
        if (count < 0) count = has - start;
        // Not start + count: the sum of two large numbers is negative.
        else if (count > has - start)
            throw new ArgumentOutOfRangeException(nameof(count), count, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{count} {(count == 1 ? "page" : "pages")} cannot be imported from index {start}: {nameof(source)} has {Counted(has)}, so {nameof(count)} is at most {has - start} there, or -1 for all the rest."));
        // Before the pages come, so that what an import that fails half way copied counts too.
        if (count > 0) Security.Receives(source.Security);
        // An import hands nothing out: what it adds to is still as the imports left it.
        bool only = OnlyImportedInto;
        Touch();
        OnlyImportedInto = only;
        FieldTreeChanges++;
        // What was said of a field that went with its page goes first: the request to draw the fields is not carried on for it.
        try { source.FollowRemovedPages(); }
        catch (PdfFormatException) { }
        // Not in every call, which would go through all pages of the source for each page that comes.
        if (source._isCommentLeaving) source.FollowRemovedComments();
        // What describes the pages is read before one of them comes: a source in strict mode refuses it here.
        var comes = source.ReadWhatDescribes(options, whole: count == has);
        source.SettleLocksIfNeeded();
        if (!_importers.TryGetValue(source, out var importer)) _importers[source] = importer = new Importer(source, this);
        // The objects of an opened file are read on demand, so damage in what the pages need is found here. The
        // reader reports it as a warning of the source, or throws PdfFormatException for a source that was
        // opened strict. Nothing is caught: any other exception is a defect of this library.
        var from = source._pages.GetRange(start, count);
        var added = importer.Import(from);
        _pages.AddRange(added);
        foreach (var page in added) _pageOf[page.Dict] = page;
        _neededByTheRest = null;
        importer.BringWhatDescribes(from, start, added, comes, options);
        if (added.Count > 0 && (isEmpty || LanguageCame))
        {
            // One that nobody named is none.
            string? its = source.LanguageGuessed ? null : source.Language;
            // Not by the property, which marks this document as changed by more than imports.
            if (isEmpty && its is not null) { CatalogAsItIs.SetText("Lang", its); LanguageCame = true; }
            else if (LanguageCame && its != Language) { CatalogAsItIs.Remove("Lang"); LanguageCame = false; }
        }
        if (added.Count > 0) importer.TellOfAttachments(_pages.Count - added.Count + 1, asked: comes.Files is not null, comes.Tags?.Files);
        return added;
    }

    /// <summary>
    /// Concatenates documents into a new one. See <see cref="ImportPages(PdfDocument, int, int)"/> for what comes along with the pages. A
    /// document that is given twice is there twice, and each copy has form fields of its own. Of no documents, or of
    /// documents without pages, it makes one without pages, which cannot be saved until a page is added.
    /// </summary>
    /// <remarks>
    /// Files that are attached to the documents are not copied: <see cref="Warnings"/> of the new document says so for
    /// each document that has some. <see cref="PdfImportOptions.AttachedFiles"/> brings them.
    /// The new document has no title. It has the <see cref="Language"/> of the documents where all have the same, and is saved as PDF/UA where all of them are to be (<see cref="PdfUA"/>).
    /// The new document is saved as PDF/A where all of the documents are to be, at the same level (<see cref="PdfA"/>): a document that was opened is not.
    /// The new document has no protection. When pages of a protected file come along, saving it throws
    /// <see cref="InvalidOperationException"/> until <see cref="PdfSecurity.Encrypt"/> or
    /// <see cref="PdfSecurity.RemoveEncryption"/> is called on it: see <see cref="ImportPages(PdfDocument, int, int)"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The list, or a document in it, is null.</exception>
    /// <exception cref="PdfFormatException">A document is damaged where its pages are read: see <see cref="ImportPages(PdfDocument, int, int)"/>.</exception>
    /// <exception cref="PdfNotSupportedException">A stream that the pages need cannot be read: see <see cref="ImportPages(PdfDocument, int, int)"/>.</exception>
    /// <exception cref="PdfPasswordException">
    /// A document was opened from a protected file without its owner password: see <see cref="ImportPages(PdfDocument, int, int)"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The pages of a document need a dictionary or an array that holds itself or a value that is inside 200 or more of
    /// them: see <see cref="ImportPages(PdfDocument, int, int)"/>.
    /// </exception>
    public static PdfDocument Merge(params PdfDocument[] documents) => Merge(PdfImportOptions.Default, documents);

    /// <summary>The same as <see cref="Merge(PdfDocument[])"/>, which describes it, with a say in what comes along with the pages.</summary>
    /// <param name="options">What comes along. It holds for each of the documents.</param>
    /// <param name="documents">The documents, in the order in which their pages are to stand.</param>
    /// <returns>A new document with the pages of all.</returns>
    /// <exception cref="ArgumentNullException">The options, the list, or a document in it, are null.</exception>
    /// <exception cref="PdfFormatException">A document is damaged where its pages are read: see <see cref="ImportPages(PdfDocument, int, int)"/>.</exception>
    /// <exception cref="PdfNotSupportedException">A stream that the pages need cannot be read.</exception>
    /// <exception cref="PdfPasswordException">A document was opened from a protected file without its owner password, and its file does not permit copying: see <see cref="PdfSecurity"/>.</exception>
    /// <exception cref="InvalidOperationException">Something the pages need cannot be copied: see <see cref="ImportPages(PdfDocument, int, int)"/>.</exception>
    public static PdfDocument Merge(PdfImportOptions options, params PdfDocument[] documents)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(documents);
        for (int i = 0; i < documents.Length; i++)
            if (documents[i] is null)
                throw new ArgumentNullException(nameof(documents), string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{nameof(documents)}[{i}] is null: every document to merge has to be given."));
        var result = new PdfDocument();
        foreach (var d in documents) result.ImportPages(d, options);
        if (documents.Length > 0 && documents.All(d => d.PdfA == documents[0].PdfA)) result.PdfA = documents[0].PdfA;
        if (documents.Length > 0 && documents.All(d => d.PdfUA == documents[0].PdfUA)) result.PdfUA = documents[0].PdfUA;
        // For the tags, which say what is read aloud, and for ReadText, which reads a row of numbers by it: where all are in one language, so is the whole.
        // A language that nobody named is of use to the tags alone.
        bool guessed = documents.Any(d => d.LanguageGuessed);
        if (documents.Length > 0 && (result._structure is not null || !guessed) && documents[0].Language is { } language && documents.All(d => d.Language == language))
            (result.Language, result.LanguageGuessed) = (language, guessed);
        else result.CatalogAsItIs.Remove("Lang");
        if (documents.Length > 0 && documents.All(d => d.MaxImageResolution == documents[0].MaxImageResolution)) result.MaxImageResolution = documents[0].MaxImageResolution;
        return result;
    }

    /// <summary>The interactive form. In a document without form fields it is there too, with no <see cref="PdfForm.Fields"/>.</summary>
    /// <exception cref="PdfFormatException">
    /// The form is damaged and the document was opened with <see cref="PdfOpenOptions.Strict"/>; or the file was made so
    /// that reading its form takes far more than its size: the names of its fields have more than 50 million characters
    /// together, and 100 for each field, or its fields name the same places on the pages more than 100,000 times again, and 10
    /// times for each field.
    /// </exception>
    public PdfForm Form
    {
        get
        {
            using var turn = TakeTurn();
            _ = OwnForm;
            return _formShown ??= new PdfForm(this);
        }
    }

    /// <summary>The form as it was read, or null for a document without one, which is not changed by the question.</summary>
    internal FormAsRead? OwnForm
    {
        get
        {
            using var turn = TakeTurn();
            if (_form is null && CatalogAsItIs.GetDict("AcroForm") is null) return null;
            // A field hands out its dictionary, which leads to its widgets and their pages.
            Touch();
            if (_form is null && OwnCatalog.GetDict("AcroForm") is { } acro) _form = new FormAsRead(this, acro);
            return _form;
        }
    }

    /// <summary>The same for a program that has the form already: it was told of as a change when the program was given it.</summary>
    internal FormAsRead? FormNow => _form ?? OwnForm;

    /// <summary>See <see cref="PdfForm.Font"/>.</summary>
    internal PdfFontFamily? FontOfForm => _formShown?.Font;

    /// <summary>The structure that NuxPdf makes for the document, or null: for one without tags, and for a file that came with its own.</summary>
    internal PdfStructureTree? OwnStructure => _structure;

    /// <summary>What makes form fields in this document.</summary>
    internal NewFields NewFields => _newFields ??= new(this);
    private NewFields? _newFields;

    /// <summary>The form that new fields go into: the one the document has, or a new one. The reasons to refuse a field have been looked at before.</summary>
    internal FormAsRead FormForNewFields()
    {
        var catalog = OwnCatalog;
        if (catalog.GetDict("AcroForm") is not { } acro)
        {
            // A form whose last field went with its page is not this one.
            _form = null;
            catalog["AcroForm"] = new PdfRef(acro = new PdfDictionary { ["Fields"] = new PdfArray() });
        }
        // Asked first: after that nothing tells the form's own fields from new ones.
        else if (FormAsRead.OnlyXfa(this, acro)) FormWasOnlyXfa = true;
        var form = OwnForm!;
        FormAsRead.XfaIsBehind(this, acro, FormAsRead.XfaLacksNew);
        if (FormWasOnlyXfa) Log.Note(PdfWarningKind.XfaFormNotRead, FormAsRead.XfaBesideNew);
        return form;
    }

    /// <summary>Whether the document had an XFA form and no fields when the first fields were imported into it.</summary>
    internal bool FormWasOnlyXfa { get; set; }

    /// <summary>The XFA form that was taken out of the document: with the fields, whatever else refers to it goes too.</summary>
    internal PdfObject? XfaTakenOut { get; set; }

    internal void RemoveForm()
    {
        // Without its XFA form there is nothing to make the pages from, and nothing may ask for it.
        if (Catalog.GetDict("AcroForm") is { } acro) FormAsRead.TakeOutXfa(this, acro);
        Catalog.Remove("AcroForm");
        _form = null;
    }

    // ---- resources ------------------------------------------------------------------------

    // Registers an object in a page's resources and returns its name there. Names are chosen per page
    // because pages that were opened or imported may already use any name, including ones we generated earlier.
    internal static string Register(PdfPage page, string category, string prefix, PdfRef obj)
    {
        // The name the page remembers counts for as long as its resources hold the object under it. A caller may
        // have replaced the resources or given the name to another object, through PdfPage.Dictionary: the page
        // then forgets the name, and the object is named anew, so that it is never drawn as another's picture.
        page.Document.Touch(drawing: true);
        if (page.ResourceNames.TryGetValue(obj, out var known))
        {
            if (ReferenceEquals(page.Dict.GetDict("Resources")?.GetDict(category)?[known], obj)) return known;
            page.ResourceNames.Remove(obj);
        }
        page.Document.NameHandedDown(page.Dict);
        var dict = page.Dict.GetOrCreateDict("Resources").GetOrCreateDict(category);
        var names = page.Document._resourceNames.GetOrCreateValue(dict);
        // The name the dictionary has for the object already: the first, in the order of its entries.
        // A name that no longer holds the object was changed elsewhere, so the dictionary is read again.
        if (names.Hold(dict).Of.TryGetValue(obj, out string? name) && !ReferenceEquals(dict[name], obj))
            name = names.Read(dict).Of.GetValueOrDefault(obj);
        bool added = name is null;
        if (name is null)
        {
            // The first name of the prefix that is free. Those below the number kept were taken when it was kept.
            int n = names.Next.GetValueOrDefault(prefix, 1);
            do name = prefix + n++; while (dict.ContainsKey(name));
            dict[name] = obj;
            page.Document.Touch();
            (names.Next[prefix], names.Of[obj], names.Count) = (n, name, dict.Entries.Count);
        }
        page.ResourceNames[obj] = name;
        page.Registered.Add((dict, name, obj, added));
        return name;
    }

    /// <summary>
    /// What <see cref="Register"/> knows of one dictionary of resources, so that a name costs the same whatever the
    /// dictionary holds: looking through it for each object, and trying each name from 1 again, made the work the
    /// square of the number of objects (NUXPDF-96: 13.7 GB to flatten 20,000 fields). It is kept for the dictionary
    /// and not for the page, because pages of a file may share one dictionary; by the document, for as long as the
    /// dictionary lives.
    /// <para>For a document that is changed only through the library's own calls, the names are those that looking
    /// through the dictionary gave. Once a caller edits a resource dictionary directly, through
    /// <see cref="PdfPage.Dictionary"/>, a name may differ: a new number where an old one was used again, or the
    /// reverse. A name that differs still leads to the object it was given for, and the file is sound. Three cases
    /// are known. The caller gives an entry another object and leaves the number of entries as it was: that object
    /// gets a second name when a page that has not used it draws it. The caller takes a name of a prefix out and
    /// puts another entry in: the name is not given again, and the next object gets the next number. A callback of
    /// a drawing call draws an object, gives the same object a second name in the dictionary, and the call is
    /// refused: the next page that draws the object gets a new name, not the caller's.</para>
    /// </summary>
    private sealed class ResourceNames
    {
        /// <summary>The name of each object in the dictionary: the first, in the order of its entries.</summary>
        public readonly Dictionary<PdfRef, string> Of = new(ReferenceEqualityComparer.Instance);
        /// <summary>For each prefix, the number from which a free name is looked for.</summary>
        public readonly Dictionary<string, int> Next = new(StringComparer.Ordinal);
        /// <summary>The entries the dictionary had when it was read: another number, and it was changed elsewhere.</summary>
        public int Count = -1;

        /// <summary>This, read again if the dictionary has gained or lost an entry since.</summary>
        public ResourceNames Hold(PdfDictionary dict) => Count == dict.Entries.Count ? this : Read(dict);

        public ResourceNames Read(PdfDictionary dict)
        {
            Of.Clear();
            Next.Clear();
            foreach (var (name, value) in dict.Entries)
                if (value is PdfRef held) Of.TryAdd(held, name);
            Count = dict.Entries.Count;
            return this;
        }
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PdfDictionary, ResourceNames> _resourceNames = new();

    /// <summary>
    /// Takes a name that <see cref="Register"/> added out of a dictionary of resources again, for a drawing call that
    /// was refused. What is known of the dictionary is kept and put right, so that a refused call costs the same
    /// whatever the dictionary holds: the object has no name, and its name is the first that is looked at for the
    /// next object. A dictionary that was changed elsewhere since it was read is still read again when it is next asked.
    /// </summary>
    internal void TakeBack(PdfDictionary resources, string name, PdfRef obj)
    {
        if (!resources.Remove(name) || !_resourceNames.TryGetValue(resources, out var names)) return;
        // One entry fewer on both sides: a count that differed before differs still.
        names.Count--;
        if (names.Of.TryGetValue(obj, out string? held) && held == name) names.Of.Remove(obj);
        foreach (string prefix in names.Next.Keys.ToArray())
            if (name.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(name.AsSpan(prefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number))
                names.Next[prefix] = Math.Min(names.Next[prefix], number);
    }

    internal (FontBinding Binding, string Name) BindFont(PdfPage page, PdfFontFace face)
    {
        var b = BindFace(face);
        b.FirstOn ??= page;
        return (b, Register(page, "Font", "UbF", b.Ref));
    }

    /// <summary>
    /// The action of a link that opens the address. Each link has one of its own, as long as the copies of a long
    /// address take less than 64 KB. After that the links with that address share one: a link has an area for each of
    /// its lines, and an address of 80,000 characters behind a text of 27,000 lines was 2 GB otherwise. Links have the
    /// same address where they were given the same string: that is found without reading it.
    /// </summary>
    internal PdfObject ActionOfLink(string uri)
    {
        const int longAddress = 256, mostInCopies = 65536;
        if (uri.Length <= longAddress) return PdfPage.UriAction(uri);
        var (copies, shared) = _longAddresses.GetValueOrDefault(uri);
        if (copies == 0 || (copies + 1L) * uri.Length <= mostInCopies)
        {
            _longAddresses[uri] = (copies + 1, null);
            return PdfPage.UriAction(uri);
        }
        if (shared is null) _longAddresses[uri] = (copies, shared = new PdfRef(PdfPage.UriAction(uri)));
        return shared;
    }

    /// <summary>The document's font for a face, made now where it has none.</summary>
    internal FontBinding BindFace(PdfFontFace face)
    {
        // A face and the one WithKerning gives for it are one font in the file: one font object, one subset.
        var loaded = face.Loaded;
        if (!_fonts.TryGetValue(loaded, out var b))
        {
            _fonts[loaded] = b = loaded.Bind(this);
            _bindingOf[b.Ref] = (loaded, b);
            CheckWeight(loaded);
        }
        return b;
    }

    internal string BindImage(PdfPage page, PdfImage image)
    {
        if (!_images.TryGetValue(image, out var xobject))
        {
            _images[image] = xobject = image.CreateXObject();
            _imageOf[xobject] = image;
        }
        return Register(page, "XObject", "UbI", xobject);
    }

    internal string OpacityResource(PdfPage page, double opacity)
    {
        if (!_opacity.TryGetValue(opacity, out var gsRef))
        {
            var gs = new PdfDictionary();
            gs.Set("Type", "ExtGState");
            gs.Set("ca", opacity);
            gs.Set("CA", opacity);
            _opacity[opacity] = gsRef = new PdfRef(gs);
        }
        return Register(page, "ExtGState", "UbG", gsRef);
    }

    private readonly Dictionary<(PdfColor, PdfColor), PdfRef> _gradients = new();

    /// <summary>A shading that goes from one color at 0 to another at 1, across. Nothing in it is transparent.</summary>
    internal string GradientResource(PdfPage page, PdfColor from, PdfColor to)
    {
        if (!_gradients.TryGetValue((from, to), out var shading))
        {
            var function = new PdfDictionary();
            function.Set("FunctionType", 2L);
            function["Domain"] = new PdfArray(0, 1);
            function["C0"] = new PdfArray(from.R, from.G, from.B);
            function["C1"] = new PdfArray(to.R, to.G, to.B);
            function.Set("N", 1L);
            var gradient = new PdfDictionary();
            gradient.Set("ShadingType", 2L);
            gradient.Set("ColorSpace", "DeviceRGB");
            gradient["Coords"] = new PdfArray(0, 0, 1, 0);
            gradient["Function"] = function;
            // It goes on past both ends, so that no viewer leaves a thin line open at an edge that is between two dots.
            gradient["Extend"] = new PdfArray { PdfBool.True, PdfBool.True };
            _gradients[(from, to)] = shading = new PdfRef(gradient);
        }
        return Register(page, "Shading", "UbS", shading);
    }

    internal void FlushGraphics() { foreach (var p in _pages) p.Flush(); }

    // ---- saving ---------------------------------------------------------------------------

    /// <summary>
    /// Makes saving give the same bytes every time for the same document: nothing in the file is taken from the
    /// clock or from chance. Off by default.
    /// </summary>
    /// <remarks>
    /// <para><b>What is fixed.</b> A date that nobody set is not written. A new document is saved without the
    /// creation date NuxPdf gave it when it was made, no save writes the time of saving, and the time an earlier
    /// save without this option wrote is left out again: in the document information and in the XMP metadata
    /// alike. A file that was opened keeps the dates it was opened with, in both, and gets none it did not have.
    /// A date that was set or cleared through <see cref="Info"/> is written as it is, in both. The file identifier
    /// (/ID) is made from the content, with SHA-256: the second identifier always, and the first too for a document
    /// that was not opened from a file with one. So the same document, made by the same program, saved in two
    /// processes, on two days, under any culture, with <see cref="Save(Stream)"/>, <see cref="ToArray"/> or the
    /// asynchronous methods, gives the same bytes with the same version of NuxPdf and the same .NET build.</para>
    /// <para><b>What is not.</b> Another version of NuxPdf may write the same document differently. So may another
    /// .NET build, because the compressor is that of .NET: another version, or the same version from another maker,
    /// such as the package of a Linux distribution instead of Microsoft's build. A build that uses the zlib of the
    /// system may also change when that zlib does. With another .NET build the content is the same and may be
    /// compressed differently, and the file identifier, which is made from the bytes, then differs too. A date,
    /// text or image that differs between two runs of a program differs in the files.</para>
    /// <para><b>Protection.</b> Encryption needs keys, salts and starting values that nobody can predict, so a
    /// document that would be saved protected is refused with <see cref="InvalidOperationException"/>, and nothing
    /// is written. Call <see cref="PdfSecurity.RemoveEncryption"/> to save it without protection, or switch this
    /// off to save it protected.</para>
    /// <para>Saving takes longer with this on: the document is written twice, once to find its identifier.</para>
    /// </remarks>
    public bool Reproducible { get; set; }

    /// <summary>The first file identifier of the file this document was opened from; null where it had none that is a string of at least one byte.</summary>
    private readonly byte[]? _firstIdAsOpened;

    private static byte[]? FirstIdOf(PdfDictionary trailer) =>
        // Written directly in the trailer, as the format has it. Anything else is read as no identifier: the file is given a new one.
        trailer["ID"] is PdfArray { Count: > 0 } ids && ids.Items[0] is PdfString { Bytes.Length: > 0 } first ? first.Bytes : null;

    /// <summary>
    /// Writes the document to a file. The file is written under a temporary name in the same folder first and is
    /// then renamed over the target, so the target is never a part of a file.
    /// </summary>
    /// <remarks>
    /// <para>The rule is that of <see cref="SaveAsync(string, CancellationToken)"/>, which describes it in full. A
    /// save that fails leaves an existing file exactly as it was and removes the temporary file. The file after a
    /// save is a new file under the old name: it keeps its permissions as described there, and other hard links to
    /// the old file keep the old content. When a file is replaced, the save waits until the new content is on the
    /// disk, which takes some milliseconds, and can take longer for a large file or on a network share.</para>
    /// <para>The folder must allow new files, also when the file is there already. On Windows a file that another
    /// program has open is not replaced: the save tries for about one second and then fails. To write into an
    /// existing file in place, open it as a stream and use <see cref="Save(Stream)"/>.</para>
    /// <para>A pipe or a device, such as <c>NUL</c>, or <c>/dev/stdout</c> when it leads to a pipe or a terminal, is
    /// written straight into. A save that fails part-way has then written a part.</para>
    /// </remarks>
    /// <param name="path">The file to write. A relative path is resolved against the current directory once, when
    /// the method is called.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or not a valid path.</exception>
    /// <exception cref="DirectoryNotFoundException">The folder of the file does not exist.</exception>
    /// <exception cref="IOException">The file cannot be written; or, on Windows, the file is in use or may not be
    /// replaced by this account, or its access rules cannot be read; or it is a single file that is mounted into a
    /// container.</exception>
    /// <exception cref="UnauthorizedAccessException">The target is read-only or is a folder; or no file may be
    /// created in its folder; or the new file would be open to more accounts than the old one.</exception>
    /// <exception cref="PdfFormatException">See <see cref="Save(Stream)"/>.</exception>
    /// <exception cref="PdfNotSupportedException">See <see cref="Save(Stream)"/>.</exception>
    /// <exception cref="PdfPasswordException">See <see cref="Save(Stream)"/>.</exception>
    /// <exception cref="InvalidOperationException">See <see cref="Save(Stream)"/>.</exception>
    public void Save(string path) => SaveToFile(path, wrap: null);

    /// <summary><see cref="Save(string)"/>, with a way for the tests to wrap the file.</summary>
    internal void SaveToFile(string path, Func<Stream, Stream>? wrap)
    {
        string fullPath = FullPath(path);
        WriteFile(fullPath, Serialize().Chunks, wrap);
        Delivered();
    }

    /// <summary>The document as the bytes of a PDF file.</summary>
    /// <exception cref="PdfFormatException">See <see cref="Save(Stream)"/>.</exception>
    /// <exception cref="PdfNotSupportedException">See <see cref="Save(Stream)"/>.</exception>
    /// <exception cref="PdfPasswordException">See <see cref="Save(Stream)"/>.</exception>
    /// <exception cref="InvalidOperationException">See <see cref="Save(Stream)"/>.</exception>
    /// <exception cref="IOException">The file is larger than 2 GB, which is more than an array holds. Save it to a file.</exception>
    public byte[] ToArray()
    {
        byte[] file = Serialize(first: 4096).ToArray();
        Delivered();
        return file;
    }

    /// <summary>
    /// It is there so that a document can stand in a <c>using</c> statement; no program has to call it.
    /// It does not save the document: call <see cref="Save(string)"/> before the end of the <c>using</c>.
    /// </summary>
    /// <remarks>
    /// A document has no file open and holds nothing that must be given back, and its memory is freed when nothing
    /// refers to it any more. It can be used after this call as before it. The one thing the call lets go of is the
    /// second reading of its file that a document keeps which was opened without its owner password and saved more
    /// than once (see <see cref="PdfSecurity"/>): a save after the call reads the file anew, and decides as before.
    /// That a document can still be used is on purpose: a document whose pages
    /// were taken into another one, with <see cref="ImportPages(PdfDocument, int, int)"/> or <see cref="Merge(PdfDocument[])"/>, is still
    /// read when that other document is saved, and may have been disposed by then.
    /// <para>A stream that the document was opened from or saved to is not closed by this call: it is the caller's.</para>
    /// <para>A project that turns on the analyzer rule CA2000 is told to dispose each document, and <c>using var</c>
    /// answers it.</para>
    /// </remarks>
    public void Dispose() => _secondReading = null;

    /// <summary>
    /// Writes the document to a stream, which is left open. For a document that was opened from a file this
    /// reads every object that is written, so <see cref="Warnings"/> is complete afterwards.
    /// </summary>
    /// <remarks>
    /// A document opened from a protected file is saved with its protection unless
    /// <see cref="PdfSecurity.Encrypt"/> or <see cref="PdfSecurity.RemoveEncryption"/> was called; see
    /// <see cref="PdfSecurity"/>. Such a document is made whole in memory before anything is written to the
    /// stream, so a save that is refused leaves the stream as it was. Any other document is written as it is made: a
    /// save that is refused on the way leaves part of a file in the stream. <see cref="Save(string)"/>,
    /// <see cref="ToArray"/> and <see cref="SaveAsync(Stream, CancellationToken)"/> give a whole file or nothing.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The stream is null.</exception>
    /// <exception cref="ArgumentException">The stream cannot be written to.</exception>
    /// <exception cref="PdfPasswordException">
    /// The document is protected and was opened without its owner password, with its user password or with none, and
    /// its file does not permit what was changed: see <see cref="PdfSecurity"/>. The message says what is allowed and what was
    /// found. Nothing is written.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Pages of a protected file were imported into it, and nothing says how it is to be protected: see
    /// <see cref="ImportPages(PdfDocument, int, int)"/>. Nothing is written; call <see cref="PdfSecurity.Encrypt"/> or
    /// <see cref="PdfSecurity.RemoveEncryption"/> first. Or <see cref="Reproducible"/> is on and the document would be
    /// saved protected: nothing is written. Or <see cref="PdfA"/> is set and something is in the way: the message names all of it, and
    /// nothing is written. Or the document has no pages, which no PDF file may be without: nothing is
    /// written; call <see cref="AddPage()"/> first. Or the document holds an object of another file that was opened, put into
    /// one of its dictionaries or arrays; or a dictionary or an array that holds itself, or a value that is inside 200
    /// or more of them. The message says where. These are found while the document is written.
    /// </exception>
    /// <exception cref="PdfFormatException">
    /// The document was opened with <see cref="PdfOpenOptions.Strict"/>, and an object that is read only now
    /// is damaged. Without Strict the damage is added to <see cref="Warnings"/> and the document is saved
    /// without what could not be read.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">
    /// A stream of a file that was opened is protected in a way NuxPdf cannot read. Such a stream is refused
    /// when it is read, which for a stream nothing asked for before is now, with Strict or without. Or the
    /// document keeps the protection of its file, and NuxPdf reads that protection and cannot write it back:
    /// the attachments go by another crypt filter than the other streams, a stream names a crypt filter of its
    /// own, or the encryption dictionary holds more than single values and the crypt filters. The message says
    /// which; call <see cref="PdfSecurity.Encrypt"/> or <see cref="PdfSecurity.RemoveEncryption"/> first. Or the document
    /// is to be saved with a password in a browser (Blazor WebAssembly), where .NET has no AES: nothing is written.
    /// </exception>
    public void Save(Stream stream)
    {
        RequireWritable(stream);
        using var turn = TakeTurn();
        _changedAsOpened |= _touchedSinceSave;
        // Saving takes out of the pages what leads nowhere. That is no change of the program's, also where the save is refused below.
        Touch();
        _touchedSinceSave = false;
        // Objects of opened and imported files are read on demand, so damage can be found only now. The reader
        // reports it as a warning or, for a file that was opened strict, throws PdfFormatException. Nothing is
        // caught here: any other exception, from this library or from the stream, reaches the caller as it is.
        var may = Security.WhatASaveMayWrite();
        bool compared = may != PdfSecurity.MayWrite.Everything;
        Security.RequireDecided();
        if (Reproducible && Security.WillEncrypt)
            throw new InvalidOperationException($"This document is to be saved protected, and {nameof(Reproducible)} asks for the same bytes on every save. Both cannot be done: encryption needs keys and starting values that nobody can predict, and the same bytes every time would make them predictable. "
                + (!Security.HasOwnerAccess ? $"Set {nameof(Reproducible)} to false to save it protected: it was opened without its owner password, so its protection cannot be taken off."
                    : $"Call {nameof(Security)}.{nameof(PdfSecurity.RemoveEncryption)}() to save it without protection, or set {nameof(Reproducible)} to false to save it protected."));
        Security.RequireWritable();
        if (_pages.Count == 0)
            throw new InvalidOperationException("This document has no pages, and a PDF file has to have at least one: the programs that open it refuse a file without. Nothing was saved. Call AddPage() first, or ImportPages() for the pages of another document.");
        // What a protected file holds may be refused only once it is read, while it is written: it is written to
        // memory first. The async methods hand in a buffer of this kind, which they drop when a save fails.
        if (Security.WasEncrypted && stream is not ChunkedBuffer { Length: 0 })
        {
            var whole = new ChunkedBuffer();
            Save(whole);
            RunOfTheProgram(() => { foreach (var chunk in whole.Chunks) stream.Write(chunk.Span); });
            Delivered();
            return;
        }
        // A save of a document that was opened without its owner password is noted with its time before it changes
        // anything, so that the file as it was opened can be taken through the same steps: see RequireOnlyFilled.
        if (compared) _filled!.Add((_changedAsOpened ? 1 : 0, null, (_savingAt = Clock?.Invoke() ?? DateTimeOffset.Now).Value));
        Action? putBack = null;
        bool writes = false;
        try
        {
            putBack = MakeReadyToWrite();
            if (may == PdfSecurity.MayWrite.FilledFields) RequireOnlyFilled();
            if (may == PdfSecurity.MayWrite.WhatIsPermitted) RequirePermitted();

            // The first identifier names the document for its whole life, and the second this save of it. An
            // opened file keeps its first, except where the key of its protection is made from it: RC4 and AES-128
            // get a new key on every save, and so a new first identifier.
            byte[]? first = Security.KeyComesFromTheIdentifier ? null : _firstIdAsOpened;
            byte[] second;
            var fewerLetters = FontsWithFewerLetters();
            var (smaller, notRead) = MakeImagesSmaller();
            foreach (var (_, _, message) in notRead) _log.Note(PdfWarningKind.ImageIncomplete, message);
            ListGlyphsLeftAsStored();
            if (Reproducible)
            {
                // Made from the file as it is written without an identifier. Nothing is encrypted: that was refused.
                // The identifier goes last, also where an earlier save wrote one before /Info was made.
                var rest = Trailer.Entries.Where(entry => entry.Key != "ID").ToList();
                Trailer.Entries.Clear();
                foreach (var (key, value) in rest) Trailer.Entries[key] = value;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                new PdfOutput(new HashingStream(hash), _file) { Shared = new(this, fewerLetters, smaller) }.WriteDocument(Trailer, CompressObjects);
                second = hash.GetHashAndReset()[..16];
            }
            else second = Guid.NewGuid().ToByteArray();
            var id = new PdfString(first ?? second, hex: true);
            Trailer["ID"] = new PdfArray(new PdfObject[] { id, new PdfString(second, hex: true) });
            var output = new PdfOutput(stream, _file) { Shared = new(this, fewerLetters, smaller), Encryptor = Security.EncryptorFor(id.Bytes, Catalog, Trailer, _log) };
            var trailer = Trailer;
            // From here on only the program can touch the document, whose stream it may be: that is a change for the next save.
            _touchedSinceSave = false;
            writes = true;
            RunOfTheProgram(() => output.WriteDocument(trailer, CompressObjects && output.Encryptor?.MayPackObjects != false));
            _signatureBroken = output.WroteASignature;
            // Some repairs are told only while the file is encrypted: metadata that the file left readable and the
            // copy does not. What was written is in memory, and is dropped with this.
            if (compared && !(may == PdfSecurity.MayWrite.WhatIsPermitted && Security.Permissions.HasFlag(PdfPermissions.Modify)) && _log.FirstRepair is { } late) throw PdfSecurity.NotOnlyFilled(PdfSecurity.Repaired(late));
        }
        finally
        {
            bool byTheProgram = writes && _touchedSinceSave;
            putBack?.Invoke();
            _savingAt = null;
            _touchedSinceSave = byTheProgram;
        }
        // Every object that was written has been read now, and every stream that names a crypt filter of its own with it.
        Security.RequireWritable();
        // A buffer of this kind is on its way to a stream or a file, and whoever takes it there tells of it.
        if (stream is not ChunkedBuffer) Delivered();
    }

    /// <summary>
    /// A save has given its bytes to the stream or the file of the caller. Usage rights that a save took out of the
    /// document are told of now, and so are a statement that the file is PDF/A or PDF/UA, and a signature that is in the file and no longer
    /// fits it; not by a save that was refused or that failed while it wrote. The same warning is listed once, however often the document is saved.
    /// </summary>
    private void Delivered()
    {
        if (_usageRightsOut) _log.Note(PdfWarningKind.UsageRightsRemoved, UsageRightsTakenOut);
        foreach (string said in _marksOut.Values) _log.Note(PdfWarningKind.ConformanceMarkRemoved, said);
        if (_signatureBroken) _log.Note(PdfWarningKind.SignatureBroken, SignatureNoLongerFits);
    }

    // The last save wrote a signature that was in a file before.
    private bool _signatureBroken;

    private const string SignatureNoLongerFits = "The document has a digital signature, and the saved file breaks it. A signature is over the bytes of the file it was made for, and saving writes the file anew, also where nothing was changed. "
        + "The signature is still in the saved file, and a viewer says that it is not valid or that the document was changed. To keep a signature valid, pass on the file as you received it.";

    // A save took the usage rights out of this document. Told as a warning when a file was written without them.
    private bool _usageRightsOut;

    private const string UsageRightsTakenOut = "The document had usage rights: a signature of its publisher over the whole file (/Perms /UR3 or /UR in the document catalog) that lets Adobe Reader offer more than it does otherwise, such as saving a filled-in form. "
        + "A saved file is written anew, so the signature would no longer fit, and Adobe Reader would tell its reader that the document was changed. The usage rights were taken out: every viewer opens the saved file, and what they added in Adobe Reader is no longer offered.";

    /// <summary>
    /// Takes the usage rights out of the catalog: /UR3 in /Perms (ISO 32000-1, 12.8.2.3 and table 258, which has
    /// only /DocMDP and /UR3), and /UR, which Adobe's earlier PDF Reference had beside it. /UR3 is a signature over
    /// the bytes of the file as its publisher wrote it, and every save writes other bytes, also one of a document
    /// that nothing was done to. So they go at every save, and not after a change only. Nothing else of /Perms is
    /// touched: a certification (/DocMDP) stays where it is. The signature itself is an object that nothing names
    /// any more, and is not written. A document opened without its owner password is read a second time when it is
    /// saved, and this is done to that second document as well, so it is the one change beside the values of fields
    /// that such a save writes.
    /// <para>The warning is not told here but when a file was written (<see cref="Delivered"/>): a save that is
    /// refused has taken them out of the document all the same, and has saved nothing.</para>
    /// </summary>
    private void RemoveUsageRights()
    {
        if (CatalogAsItIs.GetDict("Perms") is not { } perms) return;
        _usageRightsOut |= perms.Remove("UR3") | perms.Remove("UR");
        // Also at a later save: one that was refused may have left /Perms with something else in it that is gone
        // now, and the second reading of a locked form, which has no such thing in it, is without /Perms.
        if (_usageRightsOut && perms.Entries.Count == 0) CatalogAsItIs.Remove("Perms");
    }

    /// <summary>
    /// What saving does to the document before it is written: the drawings and fonts are finished, the pages are put
    /// in one list, the modification date, the metadata, the tags and the bookmarks are brought up to date, and what
    /// leads nowhere is taken out. Returns what puts back the dates that a reproducible file is written without.
    /// </summary>
    private Action MakeReadyToWrite()
    {
        FlushGraphics();
        RemoveUsageRights();
        foreach (var f in _fonts.Values) f.Finish();

        var tree = new PdfDictionary();
        var treeRef = new PdfRef(tree);
        tree.Set("Type", "Pages");
        tree.Set("Count", (long)_pages.Count);
        var kids = new PdfArray();
        foreach (var p in _pages)
        {
            p.Dictionary["Parent"] = treeRef;
            kids.Add(p.Ref);
        }
        tree["Kids"] = kids;
        Catalog["Pages"] = treeRef;
        // The catalog of a damaged file can have lost what it says it is.
        if (Catalog.GetName("Type") != "Catalog") Catalog.Set("Type", "Catalog");

        foreach (var p in _pages) if (p.Imported) p.RemoveDanglingLinks();
        // The dates NuxPdf stamped, the creation date of a new document and the time of an earlier save, are left
        // out of a reproducible file while it is written, and only then: what was there before comes back for it.
        Action putBack = Reproducible ? Info.LeaveOutStamps() : () => { };
        bool ready = false;
        try
        {
            WriteMetadata();
            _structure?.Build(this);
            _joinedTags?.Build(this);
            TellOfPagesWithoutTags();
            Outline.Build();
            WritePageLabels();
            // After the two above, so that the tags and bookmarks they have just built are covered as well.
            if (_removedPages.Count > 0) CountAnnotations();
            FollowRemovedPages();
            FollowRemovedComments();
            SettleLocksIfNeeded();
            FieldTreeChanges++;
            RemovedPages.Drop(this, _removedPages, _file is null ? [] : _goneComments);
            _goneComments.Clear();
            // A damaged file can have a bookmark that stays beneath a tag of a removed page as well, and every
            // reference to it was cut with the tag. The bookmarks are linked and counted as they are shown (NUXPDF-119).
            if (_removedPages.Count > 0) Outline.Build();
            // What a page of a file names as its content is looked at before the page is written, if nothing
            // has looked yet. Last of all, so that what else is wrong with the file is found in the order it was.
            foreach (var p in _pages) p.CheckContent();
            putBack += MeetStandards();
            ready = true;
        }
        finally
        {
            if (!ready) putBack();
        }
        return putBack;
    }
}

/// <summary>Document metadata (the /Info dictionary).</summary>
/// <remarks>
/// <para><b>Where the values come from.</b> A file can hold its title, author and dates twice: in the document
/// information dictionary and in its XMP metadata. These properties read and write the dictionary. The XMP is not
/// read: when the two disagree in a file, the properties give what the dictionary says, and a title that a file
/// has only in its XMP is not returned.</para>
/// <para><b>The modification date.</b> Every save writes it: the date that was set with
/// <see cref="ModificationDate"/>, or else the time of saving. <see cref="PdfDocument.Reproducible"/> writes no time
/// of saving: there a date that was not set is not written, and a file that was opened keeps the one it has. It is
/// written to the dictionary and, in a file with XMP, to <c>xmp:ModifyDate</c> and <c>xmp:MetadataDate</c>, so the two agree. A file that has no document
/// information dictionary is not given one for it.</para>
/// <para><b>What saving does to the XMP of a file that was opened.</b> The properties that were changed since the
/// file was opened, or since the save before this one when the document is saved more than once, are set in the
/// XMP packet too: the title (<c>dc:title</c>), author (<c>dc:creator</c>), subject (<c>dc:description</c>),
/// keywords (<c>pdf:Keywords</c>), creator (<c>xmp:CreatorTool</c>), producer (<c>pdf:Producer</c>) and
/// creation date (<c>xmp:CreateDate</c>). A property that was set to null is removed from the packet, also when only
/// the packet had it. Everything
/// else in the packet keeps its bytes, other schemas included. The statement that the file is PDF/A or PDF/UA stays
/// where nothing but these properties was changed: see <see cref="PdfWarningKind.ConformanceMarkRemoved"/>. A property
/// that was not changed is not touched, even when the packet says something else than the dictionary. So a
/// save that changes none of these properties gives back the packet byte for byte apart from the two dates. The
/// packet is written without compression, unless it is larger than 1 MB and was compressed in the file.</para>
/// <para>A document that was made here gets a packet that says what these properties say, anew on every save. One that the
/// program put in <see cref="PdfDocument.Catalog"/> itself is written as it is, and these properties do not change it.</para>
/// <para><b>The old value goes from every property that repeats it.</b> A title or a subject is a text in several
/// languages in XMP. The new text goes to the item for <c>x-default</c>, or in a packet that has none to the item that
/// says what this property said before, and to the items that have the same text; the items with another text,
/// translations of the old one, are taken out. The items of <c>dc:subject</c> that have no words but those of the
/// old keywords give way to the new keywords, one item for each, and an item that is the old subject, and no keyword, to
/// the new subject. The other items stay. Some files have their keywords in <c>dc:subject</c> alone, and nothing says which
/// items are keywords. <see cref="Keywords"/> set to null, or to an empty text, then takes out all of <c>dc:subject</c>, and a new value
/// leaves it as it is.
/// An item of <c>dc:date</c> that is the old creation date is taken out, and so are the names that early packets have
/// for these properties, such as <c>pdf:Author</c> and <c>xmp:Title</c>. An empty text takes the old value out as null does.
/// What the packet says of another resource, such as a picture with a title of its own, is not the document's.</para>
/// <para><b>What stays:</b> entries of the dictionary that have no property here, properties of the packet that a
/// producer made up, the history of the packet (<c>xmpMM:History</c>), and the XMP of pictures and pages. An XFA form
/// (<c>/XFA</c>) can have the old values too. It is not changed: where it has one of them, saving adds a warning of the kind
/// <see cref="PdfWarningKind.MetadataNotUpdated"/> that names the property.</para>
/// <para><b>A packet that cannot be read.</b> A packet that is not well-formed XML, that has a document type
/// declaration, that holds no RDF, whose elements are nested more than 100 deep, or whose XML declaration names
/// another encoding than the one it is in, is never replaced and never dropped: it is written back exactly as it
/// was, and so is a metadata stream that cannot be unpacked. The dictionary gets the new values and the packet
/// does not, not even the modification date: the two may then disagree, and nothing in the packet is lost.</para>
/// <para>Zero bytes and white space after the end of a packet do not make it unreadable: they are kept, and the
/// packet is changed like any other. A byte that is not UTF-8, in a packet that is UTF-8 otherwise, does not
/// make it unreadable where it stands in the text of an element, in the value of an attribute or in a comment:
/// the packet is changed and that byte stays as it is. Where it stands in the name of an element or an
/// attribute, or outside the outermost element, in the padding or at the very end, the packet is not
/// well-formed and is written back as it was.</para>
/// <para>A packet whose wrapper marks it as read-only (<c>end="r"</c>) is changed like any other, and keeps the
/// marker. The marker is for programs that change a packet in place without reading the file around it; saving
/// writes the whole file anew.</para>
/// <para><b>Characters XML cannot hold.</b> XML has no way to write a control character other than tab, line
/// feed and carriage return. A value that holds one is written to the packet without it. The dictionary keeps
/// it. Half of a surrogate pair is no character: a value that is set with one has U+FFFD in its place, in the
/// dictionary and in the packet.</para>
/// <para>A document that was made here, not opened, gets a new packet from its document information each time
/// it is saved.</para>
/// </remarks>
public sealed class PdfDocumentInfo
{
    private readonly PdfDocument _doc;
    internal PdfDocumentInfo(PdfDocument doc) => _doc = doc;

    private PdfDictionary? Dict(bool create)
    {
        // The information leads to no page, and its texts are all that is handed out of it.
        var d = _doc.TrailerAsItIs.GetDict("Info");
        if (d is null && create) { d = new PdfDictionary(); _doc.TrailerAsItIs["Info"] = new PdfRef(d); }
        return d;
    }

    private string? Get(string key) => Dict(false)?.GetText(key);
    private void Set(string key, string? value)
    {
        using var turn = _doc.TakeTurn();
        Dict(true)!.SetText(key, value);
        if (value is null) _cleared.Add(key);
    }

    // The entries that were set to null, also when they were not there: the XMP may have them.
    private readonly HashSet<string> _cleared = new(StringComparer.Ordinal);
    internal bool WasCleared(string key) => _cleared.Contains(key);

    /// <summary>The title. In XMP it is <c>dc:title</c>, where it is written without the control characters that XML cannot hold.</summary>
    /// <remarks>Half of a surrogate pair, which is no character, is written as U+FFFD, in the dictionary and in XMP.</remarks>
    public string? Title { get => Get("Title"); set => Set("Title", value); }
    /// <summary>The author. In XMP it is <c>dc:creator</c>, where it is written without the control characters that XML cannot hold.</summary>
    /// <remarks>Half of a surrogate pair, which is no character, is written as U+FFFD, in the dictionary and in XMP.</remarks>
    public string? Author { get => Get("Author"); set => Set("Author", value); }
    /// <summary>The subject. In XMP it is <c>dc:description</c>, where it is written without the control characters that XML cannot hold.</summary>
    /// <remarks>Half of a surrogate pair, which is no character, is written as U+FFFD, in the dictionary and in XMP.</remarks>
    public string? Subject { get => Get("Subject"); set => Set("Subject", value); }
    /// <summary>The keywords. In XMP they are <c>pdf:Keywords</c>, where they are written without the control characters that XML cannot hold.</summary>
    /// <remarks>Half of a surrogate pair, which is no character, is written as U+FFFD, in the dictionary and in XMP.</remarks>
    public string? Keywords { get => Get("Keywords"); set => Set("Keywords", value); }
    /// <summary>The program the document was written in. In XMP it is <c>xmp:CreatorTool</c>, where it is written without the control characters that XML cannot hold.</summary>
    /// <remarks>Half of a surrogate pair, which is no character, is written as U+FFFD, in the dictionary and in XMP.</remarks>
    public string? Creator { get => Get("Creator"); set => Set("Creator", value); }
    /// <summary>The program that made the PDF. In XMP it is <c>pdf:Producer</c>, where it is written without the control characters that XML cannot hold.</summary>
    /// <remarks>Half of a surrogate pair, which is no character, is written as U+FFFD, in the dictionary and in XMP.</remarks>
    public string? Producer { get => Get("Producer"); set => Set("Producer", value); }

    /// <summary>When the document was created. In XMP it is <c>xmp:CreateDate</c>.</summary>
    /// <remarks>A new document is given the time it was made. <see cref="PdfDocument.Reproducible"/> leaves that out of the file, and not a date that is set here.</remarks>
    public DateTimeOffset? CreationDate
    {
        get => ParseDate(Get("CreationDate"));
        set
        {
            Set("CreationDate", FormatDate(value));
            _stamps.Remove("CreationDate");
        }
    }

    // The dates NuxPdf put in itself, a time nobody chose: for each entry (/CreationDate, /ModDate) the text it
    // wrote, and what the entry held before NuxPdf first wrote one there, since the caller or the file last gave it
    // a value. Nothing that saving does makes a date of NuxPdf's a date somebody chose.
    private readonly Dictionary<string, (string Text, PdfObject? Before)> _stamps = new(StringComparer.Ordinal);

    /// <summary>Writes the time as a date nobody chose: the creation date of a new document, or the time of a save.</summary>
    private void Stamp(string key, DateTimeOffset when)
    {
        var info = Dict(true)!;
        PdfObject? before = IsStamped(key) ? _stamps[key].Before : info[key];
        Set(key, FormatDate(when));
        _stamps[key] = (Get(key)!, before);
    }

    /// <summary>The entry holds the date NuxPdf put there, not one the caller set, the file had or was written in the dictionary.</summary>
    private bool IsStamped(string key) => _stamps.TryGetValue(key, out var stamp) && Get(key) == stamp.Text;

    /// <summary>Gives a new document the time it was made as its creation date: a date nobody chose.</summary>
    internal void StampCreationDate(DateTimeOffset now) => Stamp("CreationDate", now);

    /// <summary>
    /// Puts back, in the document information, what the dates were before NuxPdf stamped them, for a reproducible
    /// save: a date that nobody chose is left out, and a date of the file stays as the file has it. Returns what
    /// takes the stamps back in again, after the save.
    /// </summary>
    internal Action LeaveOutStamps()
    {
        var info = Dict(false);
        var put = new List<(string Key, PdfObject Stamp)>();
        foreach (string key in new[] { "CreationDate", "ModDate" })
        {
            if (info is null || !IsStamped(key)) continue;
            put.Add((key, info[key]!));
            // A null entry is not written; the key keeps its place, so the stamp goes back where it was.
            info[key] = _stamps[key].Before ?? PdfNull.Instance;
        }
        return () => { foreach (var (key, stamp) in put) info![key] = stamp; };
    }

    /// <summary>When the document was last changed. In XMP it is <c>xmp:ModifyDate</c>.</summary>
    /// <remarks>
    /// Saving sets it to the time of saving, unless a date was set here after the document was made or opened.
    /// A date that was set is written as the modification date in the document information and as both dates of
    /// the XMP, <c>xmp:ModifyDate</c> and <c>xmp:MetadataDate</c>, on this save and on every later one. So a
    /// document that is saved twice with a date that was set has the same dates in both files. (The files still
    /// differ in their file identifier; see <see cref="PdfDocument.Reproducible"/>.) Set it to null and saving
    /// uses the time of saving again. A date is kept to the second.
    /// </remarks>
    public DateTimeOffset? ModificationDate
    {
        get => ParseDate(Get("ModDate"));
        set
        {
            Set("ModDate", FormatDate(value));
            ModificationDateIsSet = value is not null;
            ModificationDateWasGiven = true;
            _stamps.Remove("ModDate");
        }
    }

    /// <summary>True once <see cref="ModificationDate"/> was set to a date. Saving then writes that date, not the time of saving.</summary>
    internal bool ModificationDateIsSet { get; private set; }

    /// <summary>True once <see cref="ModificationDate"/> was set, to a date or to null.</summary>
    internal bool ModificationDateWasGiven { get; private set; }

    /// <summary>Sets the modification date for a save. That is not a date somebody chose, so the next save sets it again.</summary>
    internal void StampModificationDate(DateTimeOffset timeOfSaving) => Stamp("ModDate", timeOfSaving);

    internal static string? FormatDate(DateTimeOffset? d)
    {
        if (d is not { } v) return null;
        var off = v.Offset;
        string sign = off < TimeSpan.Zero ? "-" : "+";
        return "D:" + v.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + sign + Math.Abs(off.Hours).ToString("00") + "'" + Math.Abs(off.Minutes).ToString("00") + "'";
    }

    internal static DateTimeOffset? ParseDate(string? s)
    {
        if (s is null) return null;
        if (s.StartsWith("D:", StringComparison.Ordinal)) s = s[2..];
        int count = 0;
        while (count < s.Length && char.IsDigit(s[count])) count++;
        if (count < 4) return null;
        // The year in four digits, then month, day, hour, minute and second in two each. What a date leaves
        // out is the first of January and midnight. The dates of a file are read each time one is opened, to
        // see that they are dates, so the digits are read where they stand: no text is put together for it.
        const string LeftOut = "0101000000";
        Span<int> parts = stackalloc int[6];
        for (int at = 0, part = 0; part < 6; part++)
        {
            int value = 0;
            for (int end = at + (part == 0 ? 4 : 2); at < end; at++)
            {
                char c = at < count ? s[at] : LeftOut[at - 4];
                // The digit of another script is a digit to char.IsDigit, and is none in a date.
                if (c is < '0' or > '9') return null;
                value = value * 10 + (c - '0');
            }
            parts[part] = value;
        }
        if (parts[0] < 1 || parts[1] is < 1 or > 12 || parts[2] < 1 || parts[2] > DateTime.DaysInMonth(parts[0], parts[1])
            || parts[3] > 23 || parts[4] > 59 || parts[5] > 59) return null;
        var dt = new DateTime(parts[0], parts[1], parts[2], parts[3], parts[4], parts[5]);
        string rest = count < s.Length ? s[count..].Replace("'", "") : "";
        var offset = TimeSpan.Zero;
        // Read by the rules of no country: the same digits are the same hours on every machine, and nothing
        // about the culture of the thread has to be loaded to open a file.
        if (rest.Length >= 3 && (rest[0] == '+' || rest[0] == '-') && int.TryParse(rest.AsSpan(1, 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) && h <= 14)
        {
            int m = rest.Length >= 5 && int.TryParse(rest.AsSpan(3, 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mm) && mm < 60 && h < 14 ? mm : 0;
            offset = new TimeSpan(h, m, 0);
            if (rest[0] == '-') offset = -offset;
        }
        // A date in the first or the last hours of the calendar, with a time zone that takes it beyond them, is
        // no date a DateTimeOffset can hold. It is read like any other text that is not a date.
        long utc = dt.Ticks - offset.Ticks;
        if (utc < DateTime.MinValue.Ticks || utc > DateTime.MaxValue.Ticks) return null;
        return new DateTimeOffset(dt, offset);
    }
}

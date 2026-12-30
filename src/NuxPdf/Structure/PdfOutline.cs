using System.Diagnostics.CodeAnalysis;
using System.Collections.ObjectModel;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>An entry in the bookmark panel of a PDF viewer.</summary>
/// <remarks>
/// A bookmark of a file that was opened is the file's own dictionary with this class around it: its colour, its
/// style, an action and whatever else the file wrote there are in <see cref="Dictionary"/>, and are saved as
/// they are. A bookmark that says it is another kind of object, with a /Subtype, /S, /FT or /Kids, or with a
/// /Type other than /OutlineItem or /Outlines, is the exception: it is a copy without those entries, and the
/// file's own object is not changed.
/// </remarks>
public sealed class PdfOutlineItem
{
    internal readonly PdfDocument Document;
    /// <summary>The object the bookmark is saved as.</summary>
    internal readonly PdfRef Ref;
    /// <summary>For a bookmark that was read into a copy: the dictionary the file has. It is not saved as a bookmark, and something else in the file may still name it.</summary>
    internal PdfDictionary? Source;
    /// <summary>The bookmark or the <see cref="PdfOutline"/> it is beneath, or null while it is in no list.</summary>
    internal object? Above;
    /// <summary>A target that was set here: it is written as /Dest when the document is saved. While there is none, the target is what the dictionary says.</summary>
    internal PdfPage? OwnPage;
    internal double OwnTop;
    internal bool Open = true;
    /// <summary>Read from a file with bookmarks beneath it and no /Count: it is closed, and stays without one while it is.</summary>
    internal bool NoCount;
    /// <summary>While saving: how many bookmarks show beneath it when it is open.</summary>
    internal int Shown;

    /// <summary>Makes a bookmark that leads to a page. It is put into an outline with <c>Items.Add</c>, or beneath another bookmark with <c>Children.Add</c>.</summary>
    /// <exception cref="ArgumentNullException">The title or the page is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="top"/> is infinite, not a number, or beyond 6.81E+38 either way, the most that a place in a PDF comes to.</exception>
    public PdfOutlineItem(string title, PdfPage page, double top = 0)
        : this((page ?? throw new ArgumentNullException(nameof(page))).Document, new PdfDictionary(), null)
    {
        Dict["Title"] = PdfString.FromText(title ?? throw new ArgumentNullException(nameof(title)));
        (OwnPage, OwnTop) = (page, CheckTop(top, nameof(top)));
    }

    internal PdfOutlineItem(PdfDocument document, PdfDictionary dictionary, PdfRef? reference)
    {
        (Document, Dict, Ref) = (document, dictionary, reference ?? new PdfRef(dictionary));
        Children = new PdfOutlineItemList(this);
    }

    /// <summary>
    /// The bookmark's dictionary, for low-level access: its colour (/C), its style (/F), an action (/A) or a
    /// target that is given by name (/Dest). The entries that link bookmarks to each other (/Parent, /Prev,
    /// /Next, /First, /Last and /Count) are written when the document is saved, and so is the /Dest of a target
    /// that was set with <see cref="Page"/> or <see cref="Top"/>.
    /// </summary>
    [Experimental(LowLevel.Id, Message = LowLevel.Message)]
    public PdfDictionary Dictionary { get { Document.HandsOut(); return Dict; } }

    /// <summary>The dictionary for what does not hand it to the program.</summary>
    internal PdfDictionary Dict { get; }

    /// <summary>The text of the bookmark. A bookmark of a file that has no title, or something that is no text as its title, reads as "".</summary>
    /// <exception cref="ArgumentNullException">It is set to null.</exception>
    public string Title
    {
        get => Dict.Get("Title") is PdfString text ? text.ToText() : "";
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            // The same text writes nothing, so a title that was read from a file keeps its bytes.
            if (value != Title) Dict["Title"] = PdfString.FromText(value);
        }
    }

    /// <summary>
    /// The page the bookmark leads to. Null when it leads to no page of this document that NuxPdf can name:
    /// its target is given by name, it leads to another file or to a web address, it has no target, or its page
    /// was removed. Such a target stays in <see cref="Dictionary"/> as it is. Setting another page replaces the
    /// target, an action included; setting the page it has, or null where it is null, changes nothing.
    /// </summary>
    /// <exception cref="ArgumentException">The page belongs to another document.</exception>
    public PdfPage? Page
    {
        get => Document.PageOf(OwnPage != null ? OwnPage.Dictionary : Destination()?.Items[0].Resolve());
        set
        {
            if (ReferenceEquals(value, Page)) return;
            if (value != null && !ReferenceEquals(value.Document, Document)) throw new ArgumentException(PdfOutline.OtherDocument, nameof(value));
            (OwnTop, OwnPage) = (value is null ? 0 : Top, value);
            Dict.Remove("A");
            if (value is null) Dict.Remove("Dest");
        }
    }

    private static double CheckTop(double top, string parameter) => GivenNumber.InFile(top, "The place on the page that a bookmark leads to", parameter);

    /// <summary>
    /// Distance from the top of the page, as it is shown, to scroll to. For a bookmark of a file it is read from
    /// its target where that gives a place on the page, and is 0 otherwise.
    /// </summary>
    /// <exception cref="InvalidOperationException">It is set to another value while <see cref="Page"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The value is infinite, not a number, or beyond 6.81E+38 either way, the most that a place in a PDF comes to.</exception>
    public double Top
    {
        get
        {
            if (OwnPage != null) return OwnTop;
            if (Destination() is not { } target || Document.PageOf(target.Items[0].Resolve()) is not { } page) return 0;
            // After the page comes the kind of target, and then its numbers: which of them is a place across
            // the page, and which a place up the page. 0 stands for neither.
            var (x, y) = (target.Count > 1 ? (target[1] as PdfName)?.Value : null) switch
            {
                "XYZ" => (2, 3),
                "FitR" => (2, 5),
                "FitH" or "FitBH" => (0, 2),
                "FitV" or "FitBV" => (2, 0),
                _ => (0, 0),
            };
            double? Number(int at) => at > 0 && at < target.Count && target[at] is PdfNumber number ? number.Value : null;
            return page.TopOf(Number(x), Number(y));
        }
        set
        {
            CheckTop(value, nameof(value));
            if (value.Equals(Top)) return;
            OwnPage ??= Page ?? throw new InvalidOperationException("The bookmark leads to no page of the document, so there is no place on a page to scroll to. Set Page first.");
            OwnTop = value;
            Dict.Remove("A");
        }
    }

    /// <summary>
    /// Whether the bookmarks beneath this one are shown when the file is opened. A bookmark with nothing beneath
    /// it has no place in a file to say that it is closed: it reads as open once the file is saved and opened.
    /// </summary>
    public bool Expanded { get => Open; set => Open = value; }

    /// <summary>
    /// The bookmarks beneath this one. A bookmark is in one list at a time: adding one that is in a list already,
    /// one that this bookmark is itself beneath, one of another document, or one that would be more than 100
    /// levels deep throws <see cref="ArgumentException"/>. Adding one that would give the document more than
    /// 1,000,000 bookmarks throws <see cref="InvalidOperationException"/>, as <see cref="PdfOutline.Items"/> says.
    /// </summary>
    public Collection<PdfOutlineItem> Children { get; }

    /// <summary>Adds a bookmark beneath this one, after those that are there.</summary>
    /// <exception cref="ArgumentException">The page belongs to another document.</exception>
    /// <exception cref="InvalidOperationException">The document would have more than 1,000,000 bookmarks.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="top"/> is infinite, not a number, or beyond 6.81E+38 either way, the most that a place in a PDF comes to.</exception>
    public PdfOutlineItem Add(string title, PdfPage page, double top = 0) => PdfOutline.Add(Children, Document, title, page, top);

    /// <summary>
    /// The target as the dictionary has it, when it names its page: an array that starts with the page, as /Dest
    /// or as what a "go to" action leads to. A target that is given by name is none.
    /// </summary>
    private PdfArray? Destination()
    {
        var value = Dict.Get("Dest");
        if (value is null && Dict.Get("A") is PdfDictionary action && action.GetName("S") == "GoTo") value = action.Get("D");
        return value is PdfArray { Count: > 0 } array ? array : null;
    }
}

/// <summary>The bookmarks beneath one bookmark, or at the top of an outline. It keeps them a tree of one document.</summary>
internal sealed class PdfOutlineItemList : Collection<PdfOutlineItem>
{
    private readonly object _owner;   // a PdfOutlineItem or the PdfOutline

    public PdfOutlineItemList(object owner) => _owner = owner;

    private PdfDocument Document => _owner is PdfOutlineItem above ? above.Document : ((PdfOutline)_owner).Document;

    protected override void InsertItem(int index, PdfOutlineItem item)
    {
        using var turn = Document.TakeTurn();
        Take(item);
        base.InsertItem(index, item);
    }

    protected override void SetItem(int index, PdfOutlineItem item)
    {
        using var turn = Document.TakeTurn();
        if (ReferenceEquals(this[index], item)) return;
        Take(item, inPlaceOf: this[index]);
        Gone(this[index]);
        base.SetItem(index, item);
    }

    protected override void RemoveItem(int index)
    {
        using var turn = Document.TakeTurn();
        Gone(this[index]);
        base.RemoveItem(index);
    }

    protected override void ClearItems()
    {
        using var turn = Document.TakeTurn();
        foreach (var item in Items) Gone(item);
        Items.Clear();
    }

    private void Take(PdfOutlineItem item, PdfOutlineItem? inPlaceOf = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Above != null)
            throw new ArgumentException("The bookmark is in a list of bookmarks already. Remove it from where it is before adding it elsewhere, or make a new one.", nameof(item));
        if (!ReferenceEquals(item.Document, Document))
            throw new ArgumentException(PdfOutline.OtherDocument, nameof(item));
        int level = 1;
        for (object? at = _owner; at is PdfOutlineItem ancestor; at = ancestor.Above, level++)
            if (ReferenceEquals(ancestor, item)) throw new ArgumentException("A bookmark cannot be beneath itself.", nameof(item));
        // The bookmark and what is beneath it, level after level: a file is read no deeper, so none is written deeper.
        for (var row = new List<PdfOutlineItem> { item }; row.Count > 0; row = row.SelectMany(each => each.Children).ToList(), level++)
            if (level > PdfOutline.MaxDepth)
                throw new ArgumentException(PdfWarningLog.Say($"Bookmarks can be nested {PdfOutline.MaxDepth} levels deep, and this one would be deeper."), nameof(item));
        if (Outline() is { } outline)
        {
            // No more than are read from a file: what is saved here is all there when the file is opened.
            int limit = item.Document.OutlineLimit, size = Size(item);
            if (size - (inPlaceOf is null ? 0 : Size(inPlaceOf)) > limit - outline.Total)
                throw new InvalidOperationException(PdfWarningLog.Say($"A document can have {limit:N0} bookmarks, and this would make more. No more than that are read from a file: the rest would be left out when the saved file is opened."));
            (outline.Total, outline.Changed) = (outline.Total + size, true);
        }
        item.Above = _owner;
    }

    /// <summary>The outline this list is part of, if it is part of one: a bookmark that is in no list, with what is beneath it, is part of none.</summary>
    private PdfOutline? Outline()
    {
        object? at = _owner;
        while (at is PdfOutlineItem item) at = item.Above;
        return at as PdfOutline;
    }

    /// <summary>A bookmark and all that is beneath it, counted without a method that calls itself.</summary>
    private static int Size(PdfOutlineItem item)
    {
        int size = 0;
        var todo = new Stack<PdfOutlineItem>();
        todo.Push(item);
        while (todo.TryPop(out var next))
        {
            size++;
            foreach (var below in next.Children) todo.Push(below);
        }
        return size;
    }

    // A bookmark leaves this list: the outline the list is part of, if it is part of one, has that many fewer.
    private void Gone(PdfOutlineItem item)
    {
        if (Outline() is { } outline) (outline.Total, outline.Changed) = (outline.Total - Size(item), true);
        item.Above = null;
    }

    /// <summary>Replaces what the list holds, without the checks and the count: for bookmarks that are read from a file, or moved up when a page was removed.</summary>
    internal void Fill(IEnumerable<PdfOutlineItem> items)
    {
        var kept = items.ToList();
        foreach (var item in Items) item.Above = null;
        Items.Clear();
        foreach (var item in kept) Append(item);
    }

    internal void Append(PdfOutlineItem item)
    {
        item.Above = _owner;
        Items.Add(item);
    }

    internal void ReverseFrom(int index) => ((List<PdfOutlineItem>)Items).Reverse(index, Count - index);
}

/// <summary>The bookmarks of a document: those of the file it was opened from, and those that are added.</summary>
/// <remarks>
/// <para>The bookmarks of a file are read when <see cref="PdfDocument.Outline"/> is first used, or when the
/// document is saved, and what is wrong with them is added to <see cref="PdfDocument.Warnings"/> then. Saving
/// writes the entries that link them only where what the file has is not right, so the bookmarks of a sound
/// file are saved entry for entry as they were.</para>
/// <para>A file made to do harm can nest its bookmarks thousands deep, or have millions. Bookmarks deeper than
/// 100 levels are shown at level 100, so code that goes through <see cref="PdfOutlineItem.Children"/> by
/// calling itself cannot run out of stack, and the bookmarks after the first 1,000,000 are left out. Both are
/// reported as warnings. No more bookmarks than are read can be added: see <see cref="Items"/>.</para>
/// </remarks>
public sealed class PdfOutline
{
    internal const int MaxDepth = 100, MaxItems = 1_000_000;

    internal const string OtherDocument =
        $"The page belongs to another document. A bookmark leads to a page of its own document: copy the page with {nameof(PdfDocument.ImportPages)}, which returns the copies, and give the bookmark the copy.";

    // What a bookmark does not have, and an annotation, an action, a form field, a font or a node of a tree does.
    private static readonly string[] OfSomethingElse = { "Type", "Subtype", "S", "FT", "Kids" };

    /// <summary>
    /// Whether an entry of a dictionary that is listed as a bookmark says it is another kind of object. A /Type
    /// that names a bookmark or a list of bookmarks says nothing else than what the dictionary is listed as.
    /// </summary>
    private static bool SaysSomethingElse(PdfDictionary d, string key) =>
        d.Get(key) is { } value && !(key == "Type" && value is PdfName { Value: "OutlineItem" or "Outlines" });

    internal readonly PdfDocument Document;
    /// <summary>Bookmarks were added, removed or moved since they were read or last saved.</summary>
    internal bool Changed;
    /// <summary>How many bookmarks the lists here hold, at every level. It is kept as bookmarks are read, added, taken out and cut.</summary>
    internal int Total;
    private bool _read;
    // /Outlines of the catalog as it was when the bookmarks were read or last saved.
    private PdfObject? _entry;
    private PdfDictionary? _root;
    private PdfRef? _rootRef;
    // Whether the root says how many bookmarks show. The root of a file that does not say it stays without.
    private bool _rootCount;
    // What the catalog names is no list of bookmarks. It is not saved.
    private bool _notAList;
    /// <summary>
    /// Where reading the bookmarks of the file stopped: a page, the catalog or another dictionary that is listed
    /// and cannot be a bookmark, and what was not read because the file has too many. What these lead to is in
    /// no list here, and is still in the file where something else names it.
    /// </summary>
    private readonly List<PdfDictionary> _leftOut = new();
    private static readonly string[] Links = { "First", "Last", "Next", "Prev" };

    /// <summary>
    /// Notes what a dictionary leads to by the entries that link bookmarks, where that is not read.
    /// </summary>
    private void NotRead(PdfDictionary of)
    {
        foreach (string key in Links) if (of.Get(key) is PdfDictionary listed) _leftOut.Add(listed);
    }


    internal PdfOutline(PdfDocument document)
    {
        Document = document;
        Items = new PdfOutlineItemList(this);
    }

    /// <summary>
    /// The bookmarks at the top level. A bookmark is in one list at a time: adding one that is in a list already,
    /// or one of another document, throws <see cref="ArgumentException"/>. A document takes 1,000,000 bookmarks
    /// at all levels together, which is as many as are read from a file: adding one, here or beneath another,
    /// that would make more throws <see cref="InvalidOperationException"/> and changes nothing. The bookmarks
    /// beneath the one that is added count with it.
    /// </summary>
    public Collection<PdfOutlineItem> Items { get; }

    /// <summary>Adds a bookmark at the top level, after those that are there.</summary>
    /// <exception cref="ArgumentException">The page belongs to another document.</exception>
    /// <exception cref="InvalidOperationException">The document would have more than 1,000,000 bookmarks.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="top"/> is infinite, not a number, or beyond 6.81E+38 either way, the most that a place in a PDF comes to.</exception>
    public PdfOutlineItem Add(string title, PdfPage page, double top = 0) => Add(Items, Document, title, page, top);

    internal static PdfOutlineItem Add(Collection<PdfOutlineItem> to, PdfDocument document, string title, PdfPage page, double top)
    {
        var item = new PdfOutlineItem(title, page, top);
        if (!ReferenceEquals(page.Document, document)) throw new ArgumentException(OtherDocument, nameof(page));
        to.Add(item);
        return item;
    }

    /// <summary>
    /// The outline with the bookmarks of the document in it. They are read the first time, and again when
    /// /Outlines of the catalog was replaced by hand while the bookmarks here were not changed.
    /// </summary>
    internal PdfOutline Fresh()
    {
        if (_read && (Changed || ReferenceEquals(Document.CatalogAsItIs["Outlines"], _entry))) return this;
        // A read that strict mode refuses is not taken for done: what uses the outline next is refused as well.
        _read = false;
        Read();
        _read = true;
        return this;
    }

    // ---- reading ----------------------------------------------------------------------------------

    /// <summary>One kind of fault in the bookmarks of a file: how many there are, and the first object that has it.</summary>
    private struct Fault
    {
        public int Count;
        public int? Object;

        public void Add(PdfObject? reference)
        {
            if (Count++ == 0 && reference is PdfRef { Number: > 0 } numbered) Object = numbered.Number;
        }
    }

    /// <summary>What reading the bookmarks of a file keeps track of.</summary>
    private sealed class Reading
    {
        /// <summary>The root, every dictionary that was taken as a bookmark, and what was left out. Each is met once.</summary>
        public readonly HashSet<PdfObject> Met = new(ReferenceEqualityComparer.Instance);
        /// <summary>For a bookmark that was read into a copy: the dictionary of the file, and what led to it.</summary>
        public readonly Dictionary<PdfOutlineItem, (PdfDictionary Dictionary, PdfObject Entry)> Copies = new();
        public Fault NotBookmarks, Deeper, SomethingElse, Links, Counts;
        /// <summary>A list led to a bookmark that was taken already: it goes round in a circle, or the bookmark is listed twice.</summary>
        public bool Again;
        public bool Full;

        public PdfDictionary Source(PdfOutlineItem item) => Copies.TryGetValue(item, out var copy) ? copy.Dictionary : item.Dictionary;
        public PdfObject RefOf(PdfOutlineItem item) => Copies.TryGetValue(item, out var copy) ? copy.Entry : item.Ref;
    }

    /// <summary>
    /// What cannot be a bookmark or a list of bookmarks, whatever a damaged or hostile file says: linking would
    /// write the entries of a bookmark into it. A page is one whether or not it says so, and also when it was
    /// removed: nothing of a removed page is to be saved as a bookmark.
    /// </summary>
    private bool Foreign(PdfDictionary d) =>
        ReferenceEquals(d, Document.CatalogAsItIs) || ReferenceEquals(d, Document.TrailerAsItIs.Get("Info")) || d.GetName("Type") is "Page" or "Pages" || Document.IsOrWasPage(d);

    private void Read()
    {
        var log = Document.Log;
        ((PdfOutlineItemList)Items).Fill(Array.Empty<PdfOutlineItem>());
        (Changed, Total, _root, _rootRef, _notAList, _entry) = (false, 0, null, null, false, Document.CatalogAsItIs["Outlines"]);
        _leftOut.Clear();
        var named = _entry?.Resolve();
        // A reference to an object the file does not have is null by the rules of the format: no bookmarks.
        if (named is null or PdfNull) return;
        if (named is not PdfDictionary root || Foreign(root))
        {
            _notAList = true;
            if (named is PdfDictionary listing) NotRead(listing);
            string what = named is not PdfDictionary ? PdfDocument.KindOf(named) : ReferenceEquals(named, Document.CatalogAsItIs) ? "the document catalog itself" : "the document information, a page or a group of pages";
            log.Add(PdfWarningKind.OutlineItemSkipped,
                PdfWarningLog.Say($"What the document catalog names as the bookmarks of the document (/Outlines) is {(_entry is PdfRef { Number: > 0 } r ? PdfWarningLog.Say($"object {r.Number}, which is ") : "")}{what}, not a list of bookmarks. The document was opened without bookmarks, and /Outlines is left out when it is saved."),
                (_entry as PdfRef)?.Number is > 0 and var number ? number : null);
            return;
        }
        (_root, _rootRef, _rootCount) = (root, _entry as PdfRef, root.Get("Count") != null);

        var reading = new Reading();
        reading.Met.Add(root);
        int taken = 0, limit = Document.OutlineLimit;
        // The lists that are still to be read: the dictionary whose /First and /Last name the list, the bookmark
        // it is, where its bookmarks go, and their level. Nothing here calls itself, so how deep a file nests
        // its bookmarks does not matter.
        var lists = new Stack<(PdfDictionary Of, PdfOutlineItem? Owner, PdfOutlineItemList Into, int Level)>();
        lists.Push((root, null, (PdfOutlineItemList)Items, 1));
        while (!reading.Full && lists.TryPop(out var list))
        {
            int from = list.Into.Count;
            // Forward from /First by /Next. Where that ends before the bookmark that /Last names, the rest is
            // read back from /Last by /Prev: a list that lost one /Next is whole again.
            for (int pass = 0; pass < 2 && !reading.Full; pass++)
            {
                bool back = pass == 1;
                int start = list.Into.Count;
                var entry = list.Of[back ? "Last" : "First"];
                while (entry?.Resolve() is { } value and not PdfNull)
                {
                    if (value is not PdfDictionary d || Foreign(d))
                    {
                        if (reading.Met.Add(value))
                        {
                            reading.NotBookmarks.Add(entry);
                            if (value is PdfDictionary left) _leftOut.Add(left);
                        }
                        break;
                    }
                    // Going back, the bookmarks that were read going forward are where the list ends.
                    if (!reading.Met.Add(d)) { reading.Again |= !back; break; }
                    if (taken == limit)
                    {
                        reading.Full = true;
                        _leftOut.Add(d);
                        NotRead(list.Of);
                        break;
                    }
                    Total = ++taken;
                    // A dictionary that says it is something else, that names another object as the one it is
                    // beneath, or that has no title may be a form field, an annotation or an action that the
                    // file lists here. It is read into a copy, so that saving does not write into the object.
                    bool other = OfSomethingElse.Any(key => SaysSomethingElse(d, key));
                    bool copied = other || d.Get("Title") is not PdfString || (d.Get("Parent") is { } parent && !ReferenceEquals(parent, list.Of));
                    var item = new PdfOutlineItem(Document, copied ? new PdfDictionary(d) : d, copied ? null : entry as PdfRef);
                    if (copied)
                    {
                        foreach (string key in OfSomethingElse) if (SaysSomethingElse(d, key)) item.Dictionary.Remove(key);
                        reading.Copies[item] = (d, entry);
                        item.Source = d;
                        if (other) reading.SomethingElse.Add(entry);
                    }
                    list.Into.Append(item);
                    entry = d[back ? "Prev" : "Next"];
                }
                if (back) list.Into.ReverseFrom(start);
            }

            if (list.Owner is { } owner && !ReferenceEquals(list.Into, owner.Children))
                for (int i = from; i < list.Into.Count; i++) reading.Deeper.Add(reading.RefOf(list.Into[i]));
            else if (list.Owner != null)
            {
                // Open or closed is the sign of /Count. Without one a bookmark is closed.
                var count = list.Of.Get("Count");
                bool some = list.Into.Count > 0;
                (list.Owner.Open, list.Owner.NoCount) = (!some || count is PdfNumber { Value: > 0 }, some && count is null);
            }

            // The lists beneath these bookmarks come next, the first bookmark's first. At the deepest level they
            // go into this list, after the bookmarks that are there.
            bool deepest = list.Level == MaxDepth;
            for (int i = list.Into.Count - 1; i >= from; i--)
            {
                var item = list.Into[i];
                var of = reading.Source(item);
                if (of.Get("First") != null || of.Get("Last") != null)
                    lists.Push((of, item, deepest ? list.Into : (PdfOutlineItemList)item.Children, deepest ? MaxDepth : list.Level + 1));
            }
        }

        foreach (var unread in lists) NotRead(unread.Of);

        // Where bookmarks were moved up or left out, the links and the numbers are written anew in any case.
        if (!reading.Full && reading.Deeper.Count == 0) Link(write: false, reading);

        // One warning for each kind of fault, which says how many there are and where the first one is.
        void Tell(PdfWarningKind kind, Fault fault, string before, string first, string after)
        {
            if (fault.Count == 0) return;
            string where = fault.Object is { } number ? PdfWarningLog.Say($", and the first is {first}object {number}") : "";
            log.Add(kind, PdfWarningLog.Say($"{before} is {fault.Count:N0}{where}. {after}"), fault.Object);
        }
        Tell(PdfWarningKind.OutlineItemSkipped, reading.NotBookmarks,
            "The bookmarks of the file list what cannot be a bookmark, such as a page, the document catalog, a stream or a number. The number of such things", "",
            "Each was left out, and with it the bookmarks that only it led to.");
        if (reading.Full)
            log.Add(PdfWarningKind.OutlineItemSkipped,
                PdfWarningLog.Say($"The file has more than {limit:N0} bookmarks, which no real file has. The first {limit:N0} are shown and saved, and the rest were left out."));
        Tell(PdfWarningKind.OutlineRepaired, reading.Deeper,
            PdfWarningLog.Say($"The bookmarks of the file are nested more than {MaxDepth} levels deep, which those of no real file are. The number of bookmarks that are deeper"), "",
            PdfWarningLog.Say($"Each is shown at level {MaxDepth}, after the bookmarks that are there, and is saved there."));
        Tell(PdfWarningKind.OutlineRepaired, reading.SomethingElse,
            "The bookmarks of the file list objects that say they are something else: each has a /Subtype, /S, /FT or /Kids, which a bookmark does not have, or a /Type that is not that of a bookmark. The number of them", "",
            "Each is shown as a bookmark and is saved as a copy without those entries, so that the object itself is not changed.");
        Tell(PdfWarningKind.OutlineRepaired, reading.Links,
            "The entries that link the bookmarks of the file to each other (/First, /Last, /Next, /Prev and /Parent) do not all lead where they have to: an entry is missing or leads elsewhere, a list of bookmarks goes round in a circle, or a bookmark is listed twice. The number of such entries", "in ",
            "Each bookmark is shown once, where it was found first, and the entries are put right when the document is saved.");
        // Where something was left out, or a bookmark is shown in one of the two places that list it, the numbers
        // of the file count another tree than this one: that they differ says nothing more.
        if (!reading.Again && reading.NotBookmarks.Count == 0)
            Tell(PdfWarningKind.OutlineRepaired, reading.Counts,
                "The numbers that say how many bookmarks show beneath a bookmark, or in all (/Count), are not all the numbers there are. The number of them that differ", "in ",
                "Whether a bookmark is open or closed is taken from the sign of its number, and the numbers are put right when the document is saved.");
    }

    // ---- saving -----------------------------------------------------------------------------------

    /// <summary>Called by every save, after the bookmarks were read if they had not been. Where a page was removed, <see cref="Prune"/> does it once more.</summary>
    internal void Build() => Write();

    private void Write()
    {
        var catalog = Document.Catalog;
        if (_notAList)
        {
            // What is saved needs no repair, and what could not be read as bookmarks is not saved as the
            // bookmarks of the document. Only /Outlines says that it is, and only it goes: where what it named
            // is saved all the same, as a page, the document information or the catalog itself is, that object
            // keeps its entries. What they lead to goes where it describes a page that is removed, as Prune says.
            catalog.Remove("Outlines");
            (_notAList, _entry) = (false, null);
        }
        if (Items.Count > 0 && _root is null)
        {
            _root = new PdfDictionary();
            _root.Set("Type", "Outlines");
            (_rootRef, _rootCount) = (null, true);
        }
        if (_root != null) Link(write: true, null);
        if (Items.Count == 0)
        {
            // Every bookmark was removed, or led to a page that is no longer there: no bookmarks, and no empty
            // list of them. A list that the file has empty stays.
            if (Changed) catalog.Remove("Outlines");
        }
        else if (!(catalog["Outlines"] is PdfRef named && ReferenceEquals(named.Resolve(), _root)))
            catalog["Outlines"] = _rootRef ??= new PdfRef(_root!);
        (_entry, Changed) = (catalog["Outlines"], false);
    }

    /// <summary>Whether two references that lead to the same value do so by the same object, straight or by way of an object that is only a reference.</summary>
    private static bool SameObject(PdfRef a, PdfRef b)
    {
        while (a.Value is PdfRef next) a = next;
        while (b.Value is PdfRef next) b = next;
        return ReferenceEquals(a, b);
    }

    /// <summary>
    /// Goes through every list of bookmarks and compares the entries that link them, and the numbers that say
    /// how many show, with the tree as it is here. When saving, an entry that is not right is written, and what
    /// is right is left as the file has it. When reading, what is not right is counted, to be reported.
    /// </summary>
    private void Link(bool write, Reading? reading)
    {
        var root = _root!;

        void Entry(PdfOutlineItem? holder, string key, PdfOutlineItem? to, bool toRoot = false)
        {
            var d = holder?.Dictionary ?? root;
            var have = d[key];
            var target = toRoot ? root : to is null ? null : reading?.Source(to) ?? to.Dictionary;
            // A bookmark is an object of its own, so what leads to it is a reference. In a damaged file two numbers can lead to one
            // dictionary, which is saved as an object for each of them: the entry has to give the number the bookmark is listed by.
            var listed = toRoot ? _rootRef : to is null ? null : reading?.RefOf(to) ?? to.Ref;
            if (target is null ? have is null || have.Resolve() is PdfNull
                : have is PdfRef leads && ReferenceEquals(leads.Resolve(), target) && (listed is not PdfRef by || SameObject(leads, by))) return;
            // An entry of a list that leads to what cannot be a bookmark was counted when the list was read.
            bool counted = key != "Parent" && have?.Resolve() is { } led and not PdfNull && (led is not PdfDictionary other || Foreign(other));
            if (!counted) reading?.Links.Add(holder is null ? _rootRef : reading.RefOf(holder));
            if (!write) return;
            if (toRoot) d[key] = _rootRef ??= new PdfRef(root);
            else if (to is null) d.Remove(key);
            else d[key] = to.Ref;
        }

        // Every bookmark, each after the one it is beneath. A new bookmark gets its entries in the order /Parent,
        // /Prev, /Next, /Dest, /First, /Last, /Count.
        var order = new List<PdfOutlineItem>();
        for (int at = -1; at < order.Count; at++)
        {
            var above = at < 0 ? null : order[at];
            var list = above is null ? Items : above.Children;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                Entry(item, "Parent", above, toRoot: above is null);
                Entry(item, "Prev", i > 0 ? list[i - 1] : null);
                Entry(item, "Next", i + 1 < list.Count ? list[i + 1] : null);
                // A target that was set here is written at each save: it follows the size and the rotation the
                // page has then.
                if (write && item.OwnPage is { } page) item.Dictionary["Dest"] = page.Destination(item.OwnTop);
                order.Add(item);
            }
            Entry(above, "First", list.Count > 0 ? list[0] : null);
            Entry(above, "Last", list.Count > 0 ? list[^1] : null);
        }

        // /Count: how many bookmarks show beneath one when it is open, with a minus when it is closed.
        for (int at = order.Count - 1; at >= -1; at--)
        {
            var above = at < 0 ? null : order[at];
            var list = above is null ? Items : above.Children;
            int shown = 0;
            for (int i = 0; i < list.Count; i++) shown += 1 + (list[i].Open ? list[i].Shown : 0);
            if (above != null) above.Shown = shown;
            var d = above?.Dictionary ?? root;
            bool open = above?.Open ?? true;
            long want = open ? shown : -shown;
            var have = d.Get("Count");
            if (have is PdfNumber number ? number.Value == want : have is null && (shown == 0 || (above is null ? !_rootCount : !open && above.NoCount))) continue;
            reading?.Counts.Add(above is null ? _rootRef : reading.RefOf(above));
            if (!write) continue;
            if (shown == 0) d.Remove("Count"); else d.Set("Count", want);
        }
    }

    /// <summary>
    /// Takes out the bookmarks that lead to removed pages, with their titles: a title describes the page it
    /// leads to. The bookmarks beneath one of them that lead to pages that stay move up into its place, and a
    /// bookmark that leads nowhere itself, a heading for the ones beneath it, goes when all of them went. Then
    /// the bookmarks are written as <see cref="Build"/> writes them.
    /// </summary>
    /// <param name="leadsToGone">Whether a destination or an action leads to a removed page.</param>
    /// <param name="cut">Told each dictionary that goes, so that whatever else refers to it is cut as well.</param>
    /// <param name="outside">Given the dictionaries that are shown, finds what else the document would save that can be nothing but a bookmark, and every dictionary that links to another as bookmarks are linked.</param>
    internal void Prune(Func<PdfObject?, bool> leadsToGone, Action<PdfDictionary> cut, Func<HashSet<PdfObject>, (List<PdfDictionary> Bookmarks, List<PdfDictionary> Linked)> outside)
    {
        // Every bookmark, each after the one it is beneath, and then from the last one back: a list is gone
        // through when the lists beneath it have been.
        var order = new List<PdfOutlineItem>(Items);
        for (int at = 0; at < order.Count; at++) order.AddRange(order[at].Children);
        var emptied = new HashSet<PdfOutlineItem>();
        var went = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        for (int at = order.Count - 1; at >= -1; at--)
        {
            var list = (PdfOutlineItemList)(at < 0 ? Items : order[at].Children);
            List<PdfOutlineItem>? kept = null;
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                var d = item.Dictionary;
                bool goes = item.OwnPage is { } page
                    ? leadsToGone(page.Destination(item.OwnTop))
                    : leadsToGone(d["Dest"]) || leadsToGone(d["A"]) || (emptied.Contains(item) && Absent(d["Dest"]) && Absent(d["A"]));
                if (!goes) { kept?.Add(item); continue; }
                kept ??= list.Take(i).ToList();
                kept.AddRange(item.Children);
                ((PdfOutlineItemList)item.Children).Fill(Array.Empty<PdfOutlineItem>());
                Total--;
                went.Add(d);
                cut(d);
                if (item.Source != null) cut(item.Source);
            }
            if (kept is null) continue;
            list.Fill(kept);
            Changed = true;
            if (kept.Count == 0 && at >= 0) emptied.Add(order[at]);
        }
        CutWhatIsNotShown(order, outside, went, leadsToGone, cut);
        Write();
    }

    /// <summary>
    /// The bookmarks of removed pages that the file has and the lists here do not. They are looked for in three
    /// places: the file's own dictionary of a bookmark that was read into a copy; whatever a page, the catalog
    /// or another thing that is no bookmark leads to from the lists by the entries that link bookmarks; and,
    /// anywhere else in what the document would save, what has a title and can be nothing but a bookmark. Something
    /// in the file may name such a dictionary, the catalog or a bookmark that stays under a key of its own, an
    /// action as the one after it, and it would be saved with its title. What could be content is not among
    /// them, and stays whole. A heading among them goes as
    /// one that is shown does: when it leads nowhere itself and all the bookmarks beneath it went, among them
    /// the bookmarks that were shown and went. Where one went out of a list, the list is linked past it, whatever
    /// holds the list, so that the ones in it that stay can be reached as before, and what holds it counts
    /// them; what was beneath the one that went is not moved up.
    /// What is shown is not gone through again: what the lists here keep stays. Nothing here calls itself.
    /// </summary>
    private void CutWhatIsNotShown(List<PdfOutlineItem> shown, Func<HashSet<PdfObject>, (List<PdfDictionary> Bookmarks, List<PdfDictionary> Linked)> outside, HashSet<PdfObject> went, Func<PdfObject?, bool> leadsToGone, Action<PdfDictionary> cut)
    {
        var left = new List<PdfDictionary>();
        var walked = new List<PdfDictionary>();
        var todo = new Stack<PdfDictionary>(_leftOut);
        var inLists = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        if (_root != null) inLists.Add(_root);
        foreach (var item in shown)
        {
            inLists.Add(item.Dictionary);
            if (item.Source != null) todo.Push(item.Source);
        }
        var seen = new HashSet<PdfObject>(inLists, ReferenceEqualityComparer.Instance);
        void Judge(PdfDictionary d)
        {
            if (leadsToGone(d["Dest"]) || leadsToGone(d["A"]))
            {
                went.Add(d);
                cut(d);
            }
            else if (Absent(d["Dest"]) && Absent(d["A"]) && (d.Get("First") ?? d.Get("Last")) is PdfDictionary) left.Add(d);
        }
        while (todo.TryPop(out var d))
        {
            if (!seen.Add(d)) continue;
            walked.Add(d);
            if (!Foreign(d)) Judge(d);
            foreach (string key in Links) if (d.Get(key) is PdfDictionary next) todo.Push(next);
        }
        var (bookmarks, linked) = outside(inLists);
        foreach (var d in bookmarks) if (seen.Add(d) && !Foreign(d) && d.Get("Title") is PdfString) Judge(d);
        var holders = new HashSet<PdfObject>(walked, ReferenceEqualityComparer.Instance);
        // What is shown is linked and counted when it is written, after this.
        foreach (var d in linked) if (!inLists.Contains(d) && holders.Add(d)) walked.Add(d);

        // The headings that are left. One goes when its list, read from /First by /Next and from /Last by /Prev,
        // has only what went. A heading of headings goes a round after them, and the rounds end at the depth
        // to which bookmarks are read.
        for (int round = 0, before = -1; round < MaxDepth && before != went.Count; round++)
        {
            before = went.Count;
            var forward = new Dictionary<PdfObject, bool>(ReferenceEqualityComparer.Instance);
            var back = new Dictionary<PdfObject, bool>(ReferenceEqualityComparer.Instance);
            foreach (var heading in left)
            {
                if (!AllWent(heading["First"], "Next", went, forward) || !AllWent(heading["Last"], "Prev", went, back)) continue;
                went.Add(heading);
                cut(heading);
            }
        }

        // An entry that led to one that went leads to the next one in its direction that stays. Where there is
        // none, it is left: it is cut with every other reference to what went.
        var onward = new Dictionary<PdfObject, PdfObject?>(ReferenceEqualityComparer.Instance);
        var backward = new Dictionary<PdfObject, PdfObject?>(ReferenceEqualityComparer.Instance);
        foreach (var d in walked)
        {
            if (went.Contains(d)) continue;
            foreach (string key in Links)
            {
                if (d[key] is not { } entry || entry.Resolve() is not PdfDictionary led || !went.Contains(led)) continue;
                bool forward = key is "First" or "Next";
                if (Past(entry, forward ? "Next" : "Prev", went, forward ? onward : backward) is { } stays && stays.Resolve() is PdfDictionary) d[key] = stays;
            }
        }

        // What held one that went, and says how many it holds, holds that many fewer: the one that went and
        // what it showed beneath it.
        foreach (var one in went)
        {
            var gone = (PdfDictionary)one;
            if (gone.Get("Parent") is not PdfDictionary above || !holders.Contains(above) || went.Contains(above) || Foreign(above)) continue;
            if (above.Get("Count") is not PdfNumber { IsInteger: true } count) continue;
            long now = Math.Abs(count.AsLong) - 1 - (gone.Get("Count") is PdfNumber { IsInteger: true, Value: > 0 } open ? open.AsLong : 0);
            if (now <= 0) above.Remove("Count"); else above.Set("Count", count.Value < 0 ? -now : now);
        }
    }

    /// <summary>
    /// What a list leads to past the bookmarks that went, from an entry on in one direction: the entry itself
    /// where it leads to none of them. What is found for a bookmark that went is kept, so that lists that share
    /// bookmarks are walked once, and a list that goes round in a circle of what went leads nowhere.
    /// </summary>
    private static PdfObject? Past(PdfObject? entry, string by, HashSet<PdfObject> went, Dictionary<PdfObject, PdfObject?> known)
    {
        var passed = new List<PdfObject>();
        while (entry?.Resolve() is PdfDictionary on && went.Contains(on))
        {
            if (known.TryGetValue(on, out entry)) break;
            known[on] = null;
            passed.Add(on);
            entry = on[by];
        }
        foreach (var one in passed) known[one] = entry;
        return entry;
    }

    private static bool Absent(PdfObject? entry) => entry is null || entry.Resolve() is PdfNull;

    /// <summary>
    /// Whether a list has only bookmarks that went, from one of its ends on. What is known of a bookmark and
    /// those after it is kept, so that lists that share bookmarks, or go round in a circle, are walked once.
    /// </summary>
    private static bool AllWent(PdfObject? from, string by, HashSet<PdfObject> went, Dictionary<PdfObject, bool> known)
    {
        var walked = new List<PdfObject>();
        bool all = true;
        for (var at = from?.Resolve(); at is not (null or PdfNull); at = ((PdfDictionary)at)[by]?.Resolve())
        {
            if (at is not PdfDictionary || !went.Contains(at)) { all = false; break; }
            if (known.TryGetValue(at, out bool rest)) { all = rest; break; }
            // A circle that comes back here has only what went.
            known[at] = true;
            walked.Add(at);
        }
        if (!all) foreach (var one in walked) known[one] = false;
        return all;
    }
}

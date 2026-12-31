using System.Diagnostics.CodeAnalysis;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// A node of the logical structure tree that makes a PDF accessible ("tagged"): a paragraph, heading,
/// table cell, figure and so on. Elements join the tree when content is first drawn for them, so the
/// tree follows reading order.
/// </summary>
public sealed class PdfStructureElement
{
    internal sealed record Content(PdfPage Page, int Mcid);
    internal sealed record Annotation(PdfPage Page, PdfRef Annot);
    /// <summary>A form object or a picture that a page shows, or marked content in a form object. Only tags that came with imported pages have one.</summary>
    internal sealed record Drawing(PdfPage Page, PdfRef What, int Mcid);

    internal readonly List<object> Kids = new();
    internal readonly PdfRef Ref = new(PdfNull.Instance);
    internal bool Attached;
    /// <summary>Whether the last <see cref="PdfStructureTree.Build"/> put it into the file.</summary>
    internal bool Written => Ref.Value is PdfDictionary;
    // How many elements this one is beneath, and the document whose tree it is in: null in a tree made on its own.
    private readonly int _depth;
    internal readonly PdfDocument? Document;

    /// <summary>
    /// How deep elements may be in one another. The tree is written without a method that calls itself, so this many do on a small stack too.
    /// </summary>
    internal const int MaxDepth = 500;

    /// <summary>The standard structure type, such as "P", "H1", "Table", "TR", "TD", "L", "LI", "Figure" or "Link".</summary>
    public string Type { get; }
    /// <summary>
    /// The element this one was added to with <see cref="AddChild"/>; null for the
    /// <see cref="PdfStructureTree.Root"/>.
    /// </summary>
    public PdfStructureElement? Parent { get; }
    /// <summary>Text read by assistive technology in place of the content (required for figures).</summary>
    public string? AltText { get; set; }
    /// <summary>Language of this element when it differs from the document's, e.g. "es".</summary>
    public string? Language { get; set; }
    /// <summary>Layout or table attributes written to the element's /A entry.</summary>
    [Experimental(LowLevel.Id, Message = LowLevel.Message)]
    public PdfDictionary? Attributes
    {
        get { if (OwnAttributes is not null) Document?.HandsOut(); return OwnAttributes; }
        // The program has the dictionary that it gives.
        set { if (value is not null) Document?.HandsOut(); OwnAttributes = value; }
    }

    /// <summary>The same for NuxPdf itself, which hands nothing out.</summary>
    internal PdfDictionary? OwnAttributes;

    /// <summary>What a tag that came with an imported page says besides: /ActualText, /C and others, as they are written.</summary>
    internal PdfDictionary? More;

    /// <summary>Its identifier, which no other element of the document has. Null for none.</summary>
    internal string? Id;

    internal PdfStructureElement(string type, PdfStructureElement parent) : this(type, parent.Document) => (Parent, _depth) = (parent, parent._depth + 1);
    internal PdfStructureElement(string type, PdfDocument? document) => (Type, Document) = (type, document);

    /// <summary>Creates a child element. It becomes part of the tree once it or a descendant receives content.</summary>
    /// <exception cref="InvalidOperationException">The child would be more than 500 levels beneath the <see cref="PdfStructureTree.Root"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is null.</exception>
    public PdfStructureElement AddChild(string type) => _depth < MaxDepth ? new(type ?? throw new ArgumentNullException(nameof(type)), this)
        : throw new InvalidOperationException(PdfWarningLog.Say($"Structure elements can be nested {MaxDepth} levels deep, and this one would be deeper. No sound document needs that: add it to an element further up."));

    /// <summary>For words in another language: the element that this one ends with, where that is for words in the same language, or a new one.</summary>
    internal PdfStructureElement ForWordsIn(string language) =>
        Kids is [.., PdfStructureElement { Type: "Span", _forWords: true } last] && last.Language == language ? last : new("Span", this) { Language = language, _forWords = true };
    private bool _forWords;

    /// <summary>Adds the element to the tree now, even if it stays empty (an empty table cell, for example).</summary>
    public void Attach()
    {
        using var turn = Document is { } document ? document.TakeTurn() : default;
        if (Attached) return;
        Attached = true;
        Changed();
        if (Parent != null) { Parent.Attach(); Parent.Kids.Add(this); }
    }

    /// <summary>What is in the tree is not as it was: an import that read it reads it again.</summary>
    private void Changed() { if (Document is { } document) document.TagChanges++; }

    internal void AddContent(PdfPage page, int mcid) { Attach(); Changed(); Kids.Add(new Content(page, mcid)); }

    /// <summary>
    /// <see cref="AddContent"/>, which returns what takes it back: the content, and the elements it added to the tree.
    /// The actions of several calls are run newest first.
    /// </summary>
    internal Action AddContentToTakeBack(PdfPage page, int mcid)
    {
        var attached = new List<PdfStructureElement>();
        for (var e = this; e is { Attached: false }; e = e.Parent) attached.Add(e);
        AddContent(page, mcid);
        object content = Kids[^1];
        return () =>
        {
            Changed();
            Kids.RemoveAt(Kids.FindLastIndex(kid => ReferenceEquals(kid, content)));
            // An element is left where it is when something else was put in it since, by another page for one.
            foreach (var e in attached)
            {
                if (e.Kids.Count > 0) break;
                e.Attached = false;
                e.Parent?.Kids.RemoveAt(e.Parent.Kids.FindLastIndex(kid => ReferenceEquals(kid, e)));
            }
        };
    }
    internal void AddAnnotation(PdfPage page, PdfRef annot) { Attach(); Changed(); Kids.Add(new Annotation(page, annot)); }
}

/// <summary>The logical structure of a document.</summary>
public sealed class PdfStructureTree
{
    // A document makes its own, which is PdfDocument.Structure.
    internal PdfStructureTree(PdfDocument document) => Root = new PdfStructureElement("Document", document) { Attached = true };

    /// <summary>The top-level "Document" element.</summary>
    public PdfStructureElement Root { get; }

    // ---- tags that came with imported pages (NUXPDF-253) -----------------------------------------------------

    /// <summary>Tags came with imported pages; and nothing else is in the tree, so its first element is only there to hold them.</summary>
    internal bool HasParts, OnlyParts;
    internal readonly Dictionary<string, string> Roles = new(StringComparer.Ordinal);
    internal readonly List<PdfRef> Namespaces = [];
    /// <summary>Those that have no roles, by their names: one is enough for all parts.</summary>
    internal readonly Dictionary<string, PdfRef> PlainNamespaces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PdfObject> _classes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _nextId = new(StringComparer.Ordinal);
    // The root of the tags of the file, where these are put beside them, and what the last save put there.
    private PdfDictionary? _file;
    private PdfDictionary? _fileLeaf;
    private readonly HashSet<PdfObject> _fileTops = new(ReferenceEqualityComparer.Instance);
    // The one Document element that a file has at the top, as PDF/UA-2 asks: the parts go into it. Null where the top is another.
    private PdfRef? _fileHolder;
    private readonly List<PdfDictionary> _numbered = [];
    // The first number that no page of the file says it has.
    private int _firstFree;
    private const int MostInATree = 5_000_000;

    /// <summary>Has its tags put beside those that a file has, and the names that are there taken.</summary>
    internal void Beside(PdfDictionary root, PdfDocument document)
    {
        _file = root;
        var top = root["K"];
        if (top?.Resolve() is PdfArray { Count: 1 } one) top = one.Items[0];
        if (top is PdfRef { Value: PdfDictionary only } && only.GetName("S") == "Document") _fileHolder = (PdfRef)top;
        if (root.GetDict("RoleMap") is { } roles) foreach (string type in roles.Entries.Keys) if (roles.GetName(type) is { } role) Roles[type] = role;
        if (root.GetDict("ClassMap") is { } classes) foreach (var (name, attributes) in classes.Entries) _classes[name] = attributes;
        foreach (var (key, _) in Entries(root.GetDict("IDTree"), "Names")) if (key is PdfString id) _ids.Add(id.ToText());
        // Of a damaged file: the list of the numbers can have lost some that its pages still say.
        if (root.GetNumber("ParentTreeNextKey") is >= 0 and < int.MaxValue / 2 and var next) _firstFree = (int)next;
        foreach (var page in document.Pages) if (page.Dict.Get("StructParents") is PdfNumber { IsInteger: true, Value: >= 0 and < int.MaxValue / 2 } number) _firstFree = Math.Max(_firstFree, number.AsInt + 1);
    }

    /// <summary>The entries of a tree of names or numbers, each node once.</summary>
    internal static IEnumerable<(PdfObject Key, PdfObject Value)> Entries(PdfDictionary? tree, string kind)
    {
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var open = new Stack<PdfObject>();
        if (tree is not null) open.Push(tree);
        int left = MostInATree;
        while (left-- > 0 && open.TryPop(out var next))
        {
            if (next.Resolve() is not PdfDictionary node || !seen.Add(node)) continue;
            if (node.GetArray(kind) is { } pairs && seen.Add(pairs)) for (int i = 1; i < pairs.Count && left-- > 0; i += 2) yield return (pairs[i - 1], pairs.Items[i]);
            if (node.GetArray("Kids") is { } kids && seen.Add(kids)) foreach (var kid in kids.Items) if (left-- > 0) open.Push(kid);
        }
    }

    /// <summary>Says that a tag has this identifier.</summary>
    internal void Reserve(string id) => _ids.Add(id);

    /// <summary>An identifier that no tag has: the one given, or name_2, name_3 and so on.</summary>
    internal string FreeId(string id)
    {
        // Those that NuxPdf gave its own tags. They are few, and are asked for only here.
        if (_nextId.Count == 0) foreach (string own in OwnIds()) _ids.Add(own);
        int n = _nextId.GetValueOrDefault(id, 1);
        string name = n == 1 ? id : id + "_" + n;
        while (!_ids.Add(name)) name = id + "_" + ++n;
        _nextId[id] = n;
        return name;
    }

    private IEnumerable<string> OwnIds()
    {
        var open = new Stack<PdfStructureElement>([Root]);
        while (open.TryPop(out var next))
        {
            if (next.Id is { } id) yield return id;
            foreach (object kid in next.Kids) if (kid is PdfStructureElement more) open.Push(more);
        }
    }

    /// <summary>Puts a class where none of the name is, or one that says the same, and gives the name it has there.</summary>
    internal string AddClass(string name, PdfObject attributes)
    {
        string free = name;
        for (int n = 2; _classes.TryGetValue(free, out var there) && !Same(there, attributes); n++) free = name + "_" + n;
        _classes.TryAdd(free, attributes);
        return free;
    }

    private static bool Same(PdfObject a, PdfObject b)
    {
        // Values that name one another again and again are not compared to their end.
        int left = 1000;
        return Same(a, b, 0, ref left);
    }

    private static bool Same(PdfObject a, PdfObject b, int level, ref int left)
    {
        if (level > 8 || left-- <= 0) return false;
        switch (a.Resolve(), b.Resolve())
        {
            case (PdfDictionary one, PdfDictionary two):
                if (one.Entries.Count != two.Entries.Count) return false;
                foreach (var (key, value) in one.Entries) if (two[key] is not { } other || !Same(value, other, level + 1, ref left)) return false;
                return true;
            case (PdfArray one, PdfArray two):
                if (one.Count != two.Count) return false;
                for (int i = 0; i < one.Count; i++) if (!Same(one.Items[i], two.Items[i], level + 1, ref left)) return false;
                return true;
            case (PdfName one, PdfName two): return one.Value == two.Value;
            case (PdfNumber one, PdfNumber two): return one.Value.Equals(two.Value) && one.AsLong == two.AsLong;
            case (PdfString one, PdfString two): return one.Bytes.AsSpan().SequenceEqual(two.Bytes);
            case (var one, var two): return ReferenceEquals(one, two);
        }
    }

    // Called only for a document that asked for its structure: a tagged Document, or a PdfDocument whose Structure was
    // used. Such a document is saved as tagged even when nothing in it got a tag, such as one that holds only
    // pictures without a description, which are decoration: its Document element is then empty.
    internal void Build(PdfDocument doc)
    {
        var pages = new HashSet<PdfPage>(doc.Pages);
        var byMcid = new Dictionary<PdfPage, PdfObject[]>();
        var annotEntries = new List<(PdfPage Page, PdfDictionary Annot, PdfRef Element)>();
        var ids = new SortedDictionary<string, PdfRef>(StringComparer.Ordinal);
        var treeRoot = _file ?? new PdfDictionary();
        var treeRef = _file is not null && doc.Catalog["StructTreeRoot"] is PdfRef there ? there : new PdfRef(treeRoot);
        var inForms = new Dictionary<PdfDictionary, SortedDictionary<int, PdfRef>>(ReferenceEqualityComparer.Instance);
        var drawn = new List<(PdfDictionary Drawing, PdfRef Element)>();
        foreach (var one in _numbered) { one.Remove("StructParents"); one.Remove("StructParent"); }
        _numbered.Clear();

        // Whether an annotation is still on its page. A link that led to a removed page was taken off its page
        // when the document was saved, and the element that tagged it is still in this tree.
        var listed = new Dictionary<PdfPage, HashSet<PdfObject>>();
        bool OnItsPage(PdfStructureElement.Annotation a)
        {
            if (!pages.Contains(a.Page)) return false;
            if (!listed.TryGetValue(a.Page, out var annotations))
            {
                listed[a.Page] = annotations = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
                if (a.Page.Dictionary.GetArray("Annots") is { } annots)
                    foreach (var item in annots.Items) if (item is not null) annotations.Add(item.Resolve());
            }
            return annotations.Contains(a.Annot.Resolve());
        }

        // An element is written when something beneath it is on a page of the document. One that never held
        // anything, like an empty table cell, is written when the element it is in is written. One whose content
        // was all on pages that are no longer in the document is not written: an element holds text of its own,
        // such as the description of a picture.
        // The elements that are being written, each in the one before. A thread can have too small a stack for a method that calls itself for each.
        var open = new Stack<Open>();
        void Begin(PdfStructureElement e, PdfRef parent)
        {
            var d = new PdfDictionary();
            d.Set("S", e.Type); // /Type /StructElem is optional and would only add bulk
            if (e.More != null) foreach (var (name, value) in e.More.Entries) d[name] = value;
            d["P"] = parent;
            if (e.AltText != null) d.SetText("Alt", e.AltText);
            if (e.Language != null) d.SetText("Lang", e.Language);
            if (e.OwnAttributes != null) d["A"] = e.OwnAttributes;
            PdfPage? first = null;
            foreach (var kid in e.Kids)
                if (kid is PdfStructureElement.Content c && pages.Contains(c.Page)) { first = c.Page; break; }
            open.Push(new(e, d, first));
        }

        Begin(Root, treeRef);
        while (open.TryPeek(out var at))
        {
            var (e, d, first) = at;
            if (at.Next < e.Kids.Count)
            {
                switch (e.Kids[at.Next++])
                {
                    case PdfStructureElement child:
                        Begin(child, _file is not null && ReferenceEquals(e, Root) ? _fileHolder ?? treeRef : e.Ref);
                        break;
                    case PdfStructureElement.Content c when pages.Contains(c.Page):
                        at.Something = true;
                        if (!byMcid.TryGetValue(c.Page, out var slots))
                        {
                            byMcid[c.Page] = slots = new PdfObject[Math.Max(c.Page.NextMcid, c.Page.HighestMcidThatCame + 1)];
                            Array.Fill(slots, PdfNull.Instance);
                        }
                        slots[c.Mcid] = e.Ref;
                        if (ReferenceEquals(c.Page, first)) at.Kids.Add(new PdfNumber((long)c.Mcid));
                        else
                        {
                            var mcr = new PdfDictionary();
                            mcr.Set("Type", "MCR");
                            mcr["Pg"] = c.Page.Ref;
                            mcr.Set("MCID", (long)c.Mcid);
                            at.Kids.Add(mcr);
                        }
                        break;
                    case PdfStructureElement.Annotation a when OnItsPage(a):
                        at.Something = true;
                        var objr = new PdfDictionary();
                        objr.Set("Type", "OBJR");
                        objr["Obj"] = a.Annot;
                        objr["Pg"] = a.Page.Ref;
                        at.Kids.Add(objr);
                        if (a.Annot.Value is PdfDictionary ad) annotEntries.Add((a.Page, ad, e.Ref));
                        break;
                    case PdfStructureElement.Drawing { What.Value: PdfStream { Dictionary: var drawing } } shown when pages.Contains(shown.Page):
                        at.Something = true;
                        var part = new PdfDictionary();
                        part.Set("Type", shown.Mcid < 0 ? "OBJR" : "MCR");
                        part["Pg"] = shown.Page.Ref;
                        part[shown.Mcid < 0 ? "Obj" : "Stm"] = shown.What;
                        at.Kids.Add(part);
                        if (shown.Mcid < 0) { drawn.Add((drawing, e.Ref)); break; }
                        part.Set("MCID", (long)shown.Mcid);
                        if (!inForms.TryGetValue(drawing, out var numbers)) inForms[drawing] = numbers = [];
                        numbers.TryAdd(shown.Mcid, e.Ref);
                        break;
                    default:
                        at.Removed = true;   // content or an annotation that is no longer in the document
                        break;
                }
                continue;
            }
            open.Pop();
            open.TryPeek(out var above);
            if (at.Removed && !at.Something && above is not null)
            {
                above.Removed = true;
                e.Ref.Value = PdfNull.Instance;   // it can have been written by an earlier save
                continue;
            }
            if (first != null) d["Pg"] = first.Ref;
            if (!HasParts || at.Kids.Count > 0) d["K"] = at.Kids;
            if (e.Id != null)
            {
                d.SetText("ID", e.Id);
                ids.Add(e.Id, e.Ref);
            }
            e.Ref.Value = d;
            if (above is null) break;
            above.Kids.Add(e.Ref);
            above.Something |= at.Something;
        }

        // The parent tree lets a viewer go from marked content on a page back to its element.
        var nums = new PdfArray();
        int key = _file is null ? 0 : MakeRoomInTheFile();
        int firstKey = key;
        foreach (var page in doc.Pages)
        {
            if (_file is null || page.Imported) page.Dictionary.Remove("StructParents");
            if (!byMcid.TryGetValue(page, out var slots)) continue;
            page.Dictionary.Set("StructParents", (long)key);
            page.Dictionary.Set("Tabs", "S");
            nums.Add(new PdfNumber((long)key++));
            nums.Add(new PdfRef(new PdfArray(slots)));
        }
        foreach (var (page, annot, element) in annotEntries)
        {
            page.Dictionary.Set("Tabs", "S");   // also where nothing else on the page has a tag
            annot.Set("StructParent", (long)key);
            nums.Add(new PdfNumber((long)key++));
            nums.Add(element);
        }
        // The list of a drawing is as long as its highest number. What all of them are longer than there are marks has a bound.
        int empty = 4_000_000;
        foreach (var (drawing, numbers) in inForms)
        {
            int count = 0, highest = -1;
            foreach (int mcid in numbers.Keys) { if (mcid - count > empty) break; highest = mcid; count++; }
            empty -= highest + 1 - count;
            var slots = new PdfObject[highest + 1];
            Array.Fill(slots, PdfNull.Instance);
            foreach (var (mcid, element) in numbers) if (mcid < slots.Length) slots[mcid] = element;
            drawing.Set("StructParents", (long)key);
            _numbered.Add(drawing);
            nums.Add(new PdfNumber((long)key++));
            nums.Add(new PdfRef(new PdfArray(slots)));
        }
        foreach (var (drawing, element) in drawn)
        {
            if (drawing.ContainsKey("StructParent")) continue;
            drawing.Set("StructParent", (long)key);
            _numbered.Add(drawing);
            nums.Add(new PdfNumber((long)key++));
            nums.Add(element);
        }
        if (_file is not null)
        {
            PutIntoTheFile(nums, firstKey, key, ids);
            return;
        }
        var parentTree = new PdfDictionary { ["Nums"] = nums };
        if (doc.PdfUA != PdfUALevel.None && key > 0)
        {
            // A signature adds a number of its own to such a file. In a tree of parts it writes that part, and not all numbers once more.
            parentTree["Limits"] = new PdfArray(0, key - 1);
            parentTree = new PdfDictionary { ["Kids"] = new PdfArray(new PdfObject[] { new PdfRef(parentTree) }) };
        }
        treeRoot.Set("Type", "StructTreeRoot");
        treeRoot["K"] = new PdfArray(new PdfObject[] { Root.Ref });
        treeRoot["ParentTree"] = new PdfRef(parentTree);
        treeRoot.Set("ParentTreeNextKey", (long)key);
        if (ids.Count > 0) treeRoot["IDTree"] = new PdfRef(new PdfDictionary { ["Names"] = new PdfArray(ids.SelectMany(id => new PdfObject[] { PdfString.FromText(id.Key), id.Value }).ToArray()) });
        if (HasParts) WriteNames(treeRoot);
        doc.Catalog["StructTreeRoot"] = treeRef;
        doc.Catalog["MarkInfo"] = new PdfDictionary { ["Marked"] = PdfBool.Of(!HasParts || doc.AllHaveTags()) };
        doc.Catalog.GetOrCreateDict("ViewerPreferences")["DisplayDocTitle"] = PdfBool.True;
    }

    /// <summary>The types, classes and namespaces of the tags that came, beside those the root has.</summary>
    private void WriteNames(PdfDictionary root)
    {
        if (Roles.Count > 0) { var map = root.GetOrCreateDict("RoleMap"); foreach (var (type, role) in Roles) if (!map.ContainsKey(type)) map.Set(type, role); }
        if (_classes.Count > 0) { var map = root.GetOrCreateDict("ClassMap"); foreach (var (name, attributes) in _classes) if (!map.ContainsKey(name)) map[name] = attributes; }
        if (Namespaces.Count == 0) return;
        if (root.GetArray("Namespaces") is not { } spaces) root["Namespaces"] = spaces = new PdfArray();
        var there = new HashSet<PdfObject>(spaces.Items, ReferenceEqualityComparer.Instance);
        foreach (var space in Namespaces) if (there.Add(space)) spaces.Add(space);
    }

    /// <summary>Takes out what the last save put into the tree of the file.</summary>
    internal void TakeOutOfTheFile()
    {
        if (_fileLeaf is not null) MakeRoomInTheFile();
    }

    /// <summary>Takes out what the last save put into the tree of the file, and gives the first number that is free in it.</summary>
    private int MakeRoomInTheFile()
    {
        var numbers = _file!.GetOrCreateDict("ParentTree");
        if (_fileLeaf is not null) numbers.GetArray("Kids")?.Items.RemoveAll(kid => ReferenceEquals(kid.Resolve(), _fileLeaf));
        if (_fileTops.Count > 0 && Holder.GetArray("K") is { } tops) tops.Items.RemoveAll(top => _fileTops.Contains(top));
        _fileTops.Clear();
        long most = -1, least = long.MaxValue;
        foreach (var (key, _) in Entries(numbers, "Nums"))
            if (key is PdfNumber { IsInteger: true, Value: >= 0 and < int.MaxValue / 2 } number) (least, most) = (Math.Min(least, number.AsLong), Math.Max(most, number.AsLong));
        if (numbers["Nums"] is { } all)
        {
            // A root has numbers or kids. The numbers of the file become the first kid.
            numbers.Remove("Nums");
            var kids = new PdfArray();
            if (most >= 0) kids.Add(new PdfRef(new PdfDictionary { ["Limits"] = new PdfArray(least, most), ["Nums"] = all }));
            numbers["Kids"] = kids;
        }
        return Math.Max((int)most + 1, _firstFree);
    }

    private PdfDictionary Holder => _fileHolder?.Value as PdfDictionary ?? _file!;

    private void PutIntoTheFile(PdfArray nums, int firstKey, int key, SortedDictionary<string, PdfRef> ids)
    {
        var root = _file!;
        var tops = Root.Kids.OfType<PdfStructureElement>().Where(top => top.Written).Select(top => (PdfObject)top.Ref).ToList();
        // The list may be another tag's too, in a damaged file: this one gets its own.
        var kids = new PdfArray(Holder["K"] is not { } there ? [] : there.Resolve() is PdfArray list ? list.Items : [there]);
        if (tops.Count > 0) Holder["K"] = kids;
        foreach (var top in tops) { kids.Add(top); _fileTops.Add(top); }
        if (key > firstKey)
        {
            _fileLeaf = new PdfDictionary { ["Limits"] = new PdfArray(firstKey, key - 1), ["Nums"] = nums };
            var numbers = root.GetOrCreateDict("ParentTree");
            if (numbers.GetArray("Kids") is not { } nodes) numbers["Kids"] = nodes = new PdfArray();
            nodes.Add(new PdfRef(_fileLeaf));
            root.Set("ParentTreeNextKey", (long)Math.Max(key, root.GetNumber("ParentTreeNextKey") is >= 0 and < int.MaxValue and var next ? next : 0));
        }
        if (ids.Count > 0)
        {
            var all = new SortedDictionary<byte[], PdfObject>(Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b)));
            foreach (var (id, tag) in Entries(root.GetDict("IDTree"), "Names")) if (id is PdfString name) all.TryAdd(name.Bytes, tag);
            foreach (var (id, tag) in ids) all[PdfString.FromText(id).Bytes] = tag;
            root["IDTree"] = new PdfRef(new PdfDictionary { ["Names"] = new PdfArray(all.SelectMany(one => new PdfObject[] { new PdfString(one.Key), one.Value })) });
        }
        WriteNames(root);
    }

    /// <summary>An element that is being written.</summary>
    /// <param name="Element">The element.</param>
    /// <param name="Dict">What it is written into.</param>
    /// <param name="First">The page of the first content in it that is in the document.</param>
    private sealed record Open(PdfStructureElement Element, PdfDictionary Dict, PdfPage? First)
    {
        public readonly PdfArray Kids = new();
        // The kid that comes next, and whether anything in it is on a page of the document, or was on one that is no longer in it.
        public int Next;
        public bool Something, Removed;
    }
}

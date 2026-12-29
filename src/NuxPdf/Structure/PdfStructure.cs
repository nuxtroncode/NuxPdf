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

    /// <summary>Its identifier, which no other element of the document has. Null for none.</summary>
    internal string? Id;

    internal PdfStructureElement(string type, PdfStructureElement parent) : this(type, parent.Document) => (Parent, _depth) = (parent, parent._depth + 1);
    internal PdfStructureElement(string type, PdfDocument? document) => (Type, Document) = (type, document);

    /// <summary>Creates a child element. It becomes part of the tree once it or a descendant receives content.</summary>
    /// <exception cref="InvalidOperationException">The child would be more than 500 levels beneath the <see cref="PdfStructureTree.Root"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is null.</exception>
    public PdfStructureElement AddChild(string type) => _depth < MaxDepth ? new(type ?? throw new ArgumentNullException(nameof(type)), this)
        : throw new InvalidOperationException(PdfWarningLog.Say($"Structure elements can be nested {MaxDepth} levels deep, and this one would be deeper. No sound document needs that: add it to an element further up."));

    /// <summary>Adds the element to the tree now, even if it stays empty (an empty table cell, for example).</summary>
    public void Attach()
    {
        using var turn = Document is { } document ? document.TakeTurn() : default;
        if (Attached) return;
        Attached = true;
        if (Parent != null) { Parent.Attach(); Parent.Kids.Add(this); }
    }

    internal void AddContent(PdfPage page, int mcid) { Attach(); Kids.Add(new Content(page, mcid)); }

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
    internal void AddAnnotation(PdfPage page, PdfRef annot) { Attach(); Kids.Add(new Annotation(page, annot)); }
}

/// <summary>The logical structure of a document.</summary>
public sealed class PdfStructureTree
{
    // A document makes its own, which is PdfDocument.Structure.
    internal PdfStructureTree(PdfDocument document) => Root = new PdfStructureElement("Document", document) { Attached = true };

    /// <summary>The top-level "Document" element.</summary>
    public PdfStructureElement Root { get; }

    // Called only for a document that asked for its structure: a tagged Document, or a PdfDocument whose Structure was
    // used. Such a document is saved as tagged even when nothing in it got a tag, such as one that holds only
    // pictures without a description, which are decoration: its Document element is then empty.
    internal void Build(PdfDocument doc)
    {
        var pages = new HashSet<PdfPage>(doc.Pages);
        var byMcid = new Dictionary<PdfPage, PdfObject[]>();
        var annotEntries = new List<(PdfPage Page, PdfDictionary Annot, PdfRef Element)>();
        var ids = new SortedDictionary<string, PdfRef>(StringComparer.Ordinal);
        var treeRoot = new PdfDictionary();
        var treeRef = new PdfRef(treeRoot);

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
                        Begin(child, e.Ref);
                        break;
                    case PdfStructureElement.Content c when pages.Contains(c.Page):
                        at.Something = true;
                        if (!byMcid.TryGetValue(c.Page, out var slots))
                        {
                            byMcid[c.Page] = slots = new PdfObject[c.Page.NextMcid];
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
            d["K"] = at.Kids;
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
        int key = 0;
        foreach (var page in doc.Pages)
        {
            page.Dictionary.Remove("StructParents");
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
        doc.Catalog["StructTreeRoot"] = treeRef;
        doc.Catalog["MarkInfo"] = new PdfDictionary { ["Marked"] = PdfBool.True };
        doc.Catalog.GetOrCreateDict("ViewerPreferences")["DisplayDocTitle"] = PdfBool.True;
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

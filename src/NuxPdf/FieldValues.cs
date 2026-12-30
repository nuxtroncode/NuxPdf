using System.Collections.Frozen;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// What fields that went had in objects of their own: values, options and drawings. They are not saved with the fields,
/// and another entry of the file that refers to one would keep it. Such a reference is taken out too, except where the
/// object is drawn by something that stays, or where the format gives it a place in something that stays: a damaged or
/// hostile file can name the document catalog as the value of a field, and a note can share its text with one.
/// </summary>
internal sealed class FieldValues
{
    private static readonly string[] Values = ["V", "DV", "RV", "Opt"];

    private readonly HashSet<PdfRef> _held = new(ReferenceEqualityComparer.Instance);

    public bool Has(PdfObject reference) => reference is PdfRef held && _held.Contains(held);

    /// <summary>Takes note of what a field, or a place where one is shown, refers to.</summary>
    public void AddThoseOf(PdfDictionary field)
    {
        foreach (string key in Values) Add(field[key]);
        // The list of the drawings is read, where it is an object of its own: an entry that NuxPdf does not know can name one of them.
        try { field.Get("AP"); }
        // A document in strict mode refuses to give it. What it named is not known then.
        catch (PdfFormatException refusal) when (refusal.IsRefusal) { }
        Add(field["AP"], levels: 2);
    }

    /// <summary>
    /// Takes note of an object that is referred to, and of those that a list or, so many levels deep, a dictionary refers
    /// to. Nothing more is read for it: what a field has and nobody asked for may be damaged, and goes unread. So what stands
    /// in a list or a dictionary that was not read is not known here.
    /// </summary>
    public void Add(PdfObject? value, int levels = 0)
    {
        var todo = new Stack<(PdfObject? Value, int Levels)>();
        todo.Push((value, levels));
        HashSet<PdfObject>? lists = null;
        while (todo.TryPop(out var next))
        {
            if (next.Value is PdfRef reference)
            {
                if (_held.Add(reference)) todo.Push((reference.AsRead, next.Levels));
            }
            else if (next.Value is PdfArray list && (lists ??= new(ReferenceEqualityComparer.Instance)).Add(list)) foreach (var item in list.Items) todo.Push((item, 0));
            // A list of drawings has no type. What says it is something else is no such list, whatever names it as one.
            else if (next.Value is PdfDictionary d && next.Levels > 0 && !d.ContainsKey("Type")) foreach (var entry in d.Entries.Values) todo.Push((entry, next.Levels - 1));
        }
    }

    /// <summary>Whether an object can be nothing but what a field has as its drawings: a dictionary of streams, or of such dictionaries.</summary>
    private static bool AreDrawings(PdfObject value) => value is PdfDictionary { Entries.Count: > 0 } d && !d.ContainsKey("Type")
        && d.Entries.Values.All(entry => entry.Resolve() is PdfStream || entry.Resolve() is PdfDictionary { Entries.Count: > 0 } states && states.Entries.Values.All(state => state.Resolve() is PdfStream))
        // The files of an attachment (/EF) are streams in a dictionary too. They say so, as a rule.
        && !d.Entries.Values.Any(entry => entry.Resolve() is PdfStream file && file.Dictionary.GetName("Type") == "EmbeddedFile");

    /// <summary>Takes out the references to what fields had.</summary>
    /// <param name="doc">The document.</param>
    /// <param name="holders">The dictionaries and arrays that have such a reference.</param>
    /// <param name="met">All dictionaries and arrays of the document.</param>
    /// <param name="gone">What is no longer part of the document.</param>
    public void CutFrom(PdfDocument doc, List<PdfObject> holders, IEnumerable<PdfObject> met, HashSet<PdfObject> gone)
    {
        // The objects that are to go, until it is found that something that stays needs them.
        var go = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        foreach (var holder in holders)
            foreach (var reference in holder is PdfArray list ? list.Items : (IEnumerable<PdfObject>)((PdfDictionary)holder).Entries.Values)
                if (Has(reference)) go.Add(reference.Resolve());
        if (go.Count > 0) go.ExceptWith(NeededObjects.Drawn(met, gone, []));
        // A list of drawings that a damaged file has where a tag should be, for one, is needed nowhere else.
        if (go.Count > 0) go.ExceptWith(NeededObjects.Of(doc, gone).Where(needed => !AreDrawings(needed)));
        if (go.Count == 0) return;
        bool Goes(PdfObject reference) => Has(reference) && go.Contains(reference.Resolve());
        foreach (var holder in holders)
        {
            if (holder is PdfArray list)
            {
                for (int i = 0; i < list.Count; i++) if (Goes(list.Items[i])) list.Items[i] = PdfNull.Instance;
            }
            else if (holder is PdfDictionary d) foreach (string key in d.Entries.Where(entry => Goes(entry.Value)).Select(entry => entry.Key).ToList()) d.Remove(key);
        }
    }
}

/// <summary>Finds what a document cannot do without, for the code that takes fields out of it: a damaged or hostile file can name any object as a field, or as what a field has.</summary>
internal static class NeededObjects
{
    private static FrozenSet<string> Keys(string names) => names.Split(' ').ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> OfTheTrailer = Keys("Root Info Encrypt ID");
    private static readonly FrozenSet<string> OfTheTagsRoot = Keys("K IDTree ParentTree RoleMap ClassMap Namespaces PronunciationLexicon AF");
    // Without the texts and attributes: such a text can be that of a field, and none of them is needed.
    private static readonly FrozenSet<string> OfATag = Keys("P Pg K S ID R NS AF Ref");
    private static readonly FrozenSet<string> OfATreeOfTags = Keys("Kids Nums Names Limits");
    private static readonly FrozenSet<string> OfTheTreeOfPages = Keys("Parent Resources");
    // Without what leads to another annotation, which can be a field.
    private static readonly FrozenSet<string> OfAnAnnotation = Keys(
        "Rect Contents P NM M F AP AS Border C OC AF BM Lang A AA Dest H PA QuadPoints T Subj RC RT IT CreationDate ExData DA Q DS CL BE BS LE RD " +
        "L LL LLE IC Cap LLO CP Measure CO Vertices InkList Sy Name State StateModel OverlayText Repeat RO FS Sound Movie MK Path " +
        "3DD 3DV 3DA 3DI 3DB 3DU RichMediaContent RichMediaSettings FixedPrint");
    // What leads to an annotation, as T does in an action that hides one, and the private parts of a file.
    private static readonly FrozenSet<string> LeadsToAComment = Keys("Annots IRT Popup Obj Annotation AN TA T PieceInfo");
    private static readonly FrozenSet<string> OfAField = Keys("Kids Parent FT TU TM Ff V DV RV Opt MaxLen TI I Lock SV DR");
    private static readonly FrozenSet<string> OfAForm = Keys("Fields NeedAppearances SigFlags CO DR DA Q XFA");
    private static readonly FrozenSet<string> OfTheNames = Keys("Dests AP JavaScript Pages Templates IDS URLS EmbeddedFiles AlternatePresentations Renditions");
    private static readonly FrozenSet<string> OfATreeOfNames = Keys("Kids Names Limits"), OfTheTreeOfLabels = Keys("Kids Nums Limits"), OfALabel = Keys("Type S P St");
    private static readonly FrozenSet<string> OfTheLayers = Keys("OCGs D Configs"), OfTheUseOfLayers = Keys("Event OCGs Category");
    private static readonly FrozenSet<string> OfSettingsForLayers = Keys("Name Creator BaseState ON OFF Intent AS Order ListMode RBGroups Locked");
    private static readonly FrozenSet<string> OfALayer = Keys("Type Name Intent Usage"), OfAGroupOfLayers = Keys("Type OCGs P VE");
    private static readonly FrozenSet<string> OfTheMarks = Keys("Marked UserProperties Suspects");
    private static readonly FrozenSet<string> OfTheViewer = Keys(
        "HideToolbar HideMenubar HideWindowUI FitWindow CenterWindow DisplayDocTitle NonFullScreenPageMode Direction ViewArea ViewClip PrintArea PrintClip " +
        "PrintScaling Duplex PickTrayByPDFSize PrintPageRange NumCopies Enforce");
    private static readonly FrozenSet<string> OfTheEvents = Keys("E X D U Fo Bl PO PC PV PI O C K F V WC WS DS WP DP");
    // What an action names is a field, or a text that names one.
    private static readonly FrozenSet<string> LeadsToAField = Keys("T Fields AN Annotation");

    /// <summary>The entries that the format gives the dictionary, or the dictionaries of a list, that an entry holds, where they do not say themselves what they are.</summary>
    private static FrozenSet<string>? KindOf(FrozenSet<string>? of, string key)
    {
        if (of == RemovedPages.OfTheCatalog) return key switch
        {
            "Names" => OfTheNames,
            "PageLabels" => OfTheTreeOfLabels,
            "OCProperties" => OfTheLayers,
            "ViewerPreferences" => OfTheViewer,
            "MarkInfo" => OfTheMarks,
            "Outlines" => RemovedPages.OfABookmark,
            "AA" => OfTheEvents,
            _ => null,
        };
        if (of == OfTheNames) return OfATreeOfNames;
        if (of == OfATreeOfNames) return key == "Kids" ? OfATreeOfNames : null;
        if (of == OfTheTreeOfLabels) return key switch { "Kids" => OfTheTreeOfLabels, "Nums" => OfALabel, _ => null };
        if (of == OfTheLayers) return key is "D" or "Configs" ? OfSettingsForLayers : null;
        if (of == OfSettingsForLayers) return key == "AS" ? OfTheUseOfLayers : null;
        if (of == RemovedPages.OfABookmark) return key is "First" or "Last" or "Next" or "Prev" or "Parent" ? RemovedPages.OfABookmark : null;
        return key == "AA" && (of == RemovedPages.OfAPage || of == OfAnAnnotation || of == OfAField) ? OfTheEvents : null;
    }

    /// <summary>
    /// Everything that the document leads to but by way of the annotations of a page, for the code that takes comments out: a file made to do harm can list its
    /// form, its tags or a font as a comment. In the catalog and in pages, an entry that the format does not define is not followed.
    /// </summary>
    /// <param name="doc">The document.</param>
    /// <param name="from">What to start from.</param>
    /// <param name="known">What was found before, and is not gone through again.</param>
    /// <param name="seen">Gets what is found.</param>
    public static void ButForComments(PdfDocument doc, IEnumerable<PdfDictionary> from, HashSet<PdfObject>? known, HashSet<PdfObject> seen)
    {
        var todo = new Stack<PdfObject>();
        void Visit(PdfObject reference)
        {
            if (reference is not PdfRef { IsFontNotMadeYet: true } && reference.Resolve() is var value && value is PdfDictionary or PdfArray or PdfStream && known?.Contains(value) != true && seen.Add(value)) todo.Push(value);
        }
        foreach (var start in from) Visit(start);
        while (todo.TryPop(out var next))
        {
            if (next is PdfArray list) { foreach (var item in list.Items) Visit(item); continue; }
            var d = next as PdfDictionary ?? ((PdfStream)next).Dictionary;
            var keys = ReferenceEquals(d, doc.TrailerAsItIs) ? OfTheTrailer : ReferenceEquals(d, doc.CatalogAsItIs) ? RemovedPages.OfTheCatalog : doc.IsOrWasPage(d) ? RemovedPages.OfAPage : null;
            foreach (var (key, value) in d.Entries) if (!LeadsToAComment.Contains(key) && keys?.Contains(key) != false) Visit(value);
        }
    }

    /// <summary>Whether a dictionary says itself that it is a field, or a place where one is shown.</summary>
    public static bool IsSurelyAField(PdfDictionary d) => (d.ContainsKey("Subtype") && d.GetName("Subtype") == "Widget") || (d.ContainsKey("FT") && d.GetName("FT") is "Tx" or "Ch" or "Btn" or "Sig");

    /// <summary>Whether what is listed as a field, or as a part of one, has what a field has. Fields that others are part of often have a name alone and those others.</summary>
    public static bool IsAField(PdfDictionary d)
    {
        if (IsSurelyAField(d)) return true;
        if (d.GetName("Type") is not (null or "Annot")) return false;
        bool part = d.ContainsKey("Parent"), has = part || d.ContainsKey("Kids") || d.ContainsKey("V") || d.ContainsKey("DV") || d.ContainsKey("RV") || d.ContainsKey("Opt") || d.ContainsKey("TU");
        return has && d.Get("T") is PdfString || part && (d.ContainsKey("V") || d.ContainsKey("DV") || d.ContainsKey("RV") || d.ContainsKey("Opt") || d.ContainsKey("AP"));
    }

    /// <summary>The stream that a tag names as what holds its content, or as its content: a drawing. Null for all else that stands beneath a tag.</summary>
    public static PdfObject? StreamOf(PdfDictionary kid) => kid.GetName("Type") is null or "MCR" or "OBJR" && !kid.ContainsKey("S") ? (kid.Get("Stm") ?? kid.Get("Obj")) as PdfStream : null;

    /// <summary>What the content, the resources and the drawings of what stays lead to.</summary>
    /// <param name="met">All dictionaries and arrays of the document.</param>
    /// <param name="gone">What is no longer part of it.</param>
    /// <param name="more">What else will be drawn.</param>
    public static HashSet<PdfObject> Drawn(IEnumerable<PdfObject> met, HashSet<PdfObject> gone, IEnumerable<PdfObject> more)
    {
        var used = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<PdfObject>();
        void Visit(PdfObject? reference)
        {
            if (reference?.Resolve() is { } value && value is PdfString or PdfArray or PdfDictionary or PdfStream && !gone.Contains(value) && used.Add(value)) todo.Push(value);
        }
        foreach (var d in met.OfType<PdfDictionary>())
        {
            Visit(d["Contents"]);
            Visit(d["Resources"]);
            if (d.ContainsKey("Rect")) Visit(d["AP"]);
        }
        foreach (var drawing in more) Visit(drawing);
        while (todo.TryPop(out var next))
        {
            if (next is PdfArray list) foreach (var item in list.Items) Visit(item);
            else if ((next as PdfDictionary ?? (next as PdfStream)?.Dictionary) is { } d) foreach (var value in d.Entries.Values) Visit(value);
        }
        return used;
    }

    /// <summary>
    /// Everything that the document leads to by entries the format gives a meaning: the catalog, the pages, the
    /// document information, the tags, the bookmarks, the annotations, the actions, the settings for layers, and what
    /// they have. An entry that the format does not define is not followed in these. In others, such as a font or an
    /// attached file, every entry is. A private part of the file (<c>/PieceInfo</c>), the list of drawings by name, a
    /// certification, and a text or an attribute of a tag are not followed either, as each can repeat what a field has.
    /// A dictionary that such an entry holds is needed all the same, and not what is in it.
    /// </summary>
    /// <param name="doc">The document.</param>
    /// <param name="gone">What is no longer part of it, with the fields that are still in the form being needed as well. Without it no field is needed, nor the form.</param>
    public static HashSet<PdfObject> Of(PdfDocument doc, HashSet<PdfObject>? gone = null)
    {
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var alone = new List<PdfObject>();
        var todo = new Stack<PdfObject>();
        var pages = new HashSet<PdfObject>(doc.Pages.Select(page => page.Dictionary), ReferenceEqualityComparer.Instance);
        var info = doc.Trailer.Get("Info");
        var root = doc.Catalog.Get("StructTreeRoot") as PdfDictionary;
        var names = doc.Catalog.Get("Names");
        var form = gone is null ? null : doc.Catalog.Get("AcroForm");
        // The tags, which often do not say that they are tags, what stands beneath them, and the trees that lead to them, with
        // their lists. In a damaged file the value of a field can stand where a tag should: that is not needed.
        HashSet<PdfObject> tags = new(ReferenceEqualityComparer.Instance), trees = new(ReferenceEqualityComparer.Instance);

        // What a dictionary is, or those of a list are, by the entry that led to it.
        var kinds = new Dictionary<PdfObject, FrozenSet<string>>(ReferenceEqualityComparer.Instance);

        void Visit(PdfObject? reference, bool itself = false, FrozenSet<string>? kind = null)
        {
            if (reference?.Resolve() is not { } value || value is not (PdfString or PdfArray or PdfDictionary or PdfStream) || gone?.Contains(value) == true) return;
            if (value is PdfDictionary d && (doc.IsOrWasPage(d) && !pages.Contains(d) || gone is null && !pages.Contains(d) && d != doc.Catalog && IsSurelyAField(d))) return;
            // What is needed itself may be met again where it is needed with what is in it.
            if (itself) { if (value is PdfDictionary) alone.Add(value); }
            else if (seen.Add(value))
            {
                todo.Push(value);
                if (kind is not null) kinds[value] = kind;
            }
        }

        void VisitTags(PdfObject? reference, HashSet<PdfObject> kind)
        {
            var value = reference?.Resolve();
            if (value is not PdfDictionary && !(value is PdfArray list && list.Items.Exists(item => item.Resolve() is PdfDictionary or PdfNumber))) return;
            kind.Add(value);
            Visit(value);
        }

        Visit(doc.Trailer);
        Visit(doc.Catalog);
        foreach (var page in pages) Visit(page);
        foreach (var bookmark in doc.BookmarksRead) Visit(bookmark.Dictionary, kind: RemovedPages.OfABookmark);
        while (todo.TryPop(out var next))
        {
            if (next is PdfArray list)
            {
                foreach (var item in list.Items) if (tags.Contains(list)) VisitTags(item, tags); else if (trees.Contains(list)) VisitTags(item, trees); else Visit(item, kind: kinds.GetValueOrDefault(list));
                continue;
            }
            if ((next as PdfDictionary ?? (next as PdfStream)?.Dictionary) is not { } d) continue;
            FrozenSet<string>? keys = null, also = null;
            if (d == doc.Trailer) keys = OfTheTrailer;
            else if (d == doc.Catalog) keys = RemovedPages.OfTheCatalog;
            else if (d == info) keys = RemovedPages.OfTheInformation;
            else if (d == root) keys = OfTheTagsRoot;
            else if (d == form) keys = OfAForm;
            else if (pages.Contains(d)) keys = RemovedPages.OfAPage;
            else if (d.GetName("Type") == "Pages") keys = OfTheTreeOfPages;
            else if (tags.Contains(d)) keys = OfATag;
            else if (trees.Contains(d)) keys = OfATreeOfTags;
            else if (kinds.TryGetValue(d, out var kind)) keys = kind;
            else if (next is PdfStream) keys = null;
            else if (d.GetName("Type") == "OCG") keys = OfALayer;
            else if (d.GetName("Type") == "OCMD") keys = OfAGroupOfLayers;
            else if (d.ContainsKey("Rect") && d.ContainsKey("Subtype")) (keys, also) = (OfAnAnnotation, gone is null ? null : OfAField);
            else if (gone is not null && IsAField(d)) (keys, also) = (OfAField, OfAnAnnotation);
            bool action = keys is null && d.GetName("S") is { } does && RemovedPages.Actions.Contains(does);
            if (action) keys = RemovedPages.OfAnAction;
            foreach (var (key, value) in d.Entries)
            {
                bool ofTags = keys == OfTheTagsRoot || keys == OfATag;
                if (keys is not null && !keys.Contains(key) && also?.Contains(key) != true)
                {
                    if (ofTags) Visit(value, itself: true);
                    continue;
                }
                if (keys == OfATreeOfTags ? key == "Kids" : keys == OfTheTagsRoot && key is "ParentTree" or "IDTree") { VisitTags(value, trees); continue; }
                if (keys == OfATreeOfTags ? key == "Nums" : ofTags && key is "K" or "P" or "Pg" or "Ref") { VisitTags(value, tags); continue; }
                // Each name with its tag.
                if (keys == OfATreeOfTags && key == "Names" && value.Resolve() is PdfArray pairs)
                {
                    seen.Add(pairs);
                    for (int i = 0; i + 1 < pairs.Count; i += 2) { Visit(pairs.Items[i]); VisitTags(pairs.Items[i + 1], tags); }
                    continue;
                }
                if (action && LeadsToAField.Contains(key)) continue;
                // The tree of the pages is made anew when it is saved: what leads down it are the pages.
                bool only = d == doc.Catalog ? key is "Perms" or "PieceInfo" || key == "AcroForm" && gone is null : key == "PieceInfo" || d == names && key == "AP";
                Visit(value, only, KindOf(keys, key));
            }
        }
        seen.UnionWith(alone);
        return seen;
    }
}

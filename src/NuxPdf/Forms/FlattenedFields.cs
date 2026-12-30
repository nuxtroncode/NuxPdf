using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>What a field shows, on its way onto the page: its drawing, where it goes, and what it is to the tags.</summary>
internal sealed class FlattenedDrawing(PdfPage page, PdfDictionary widget, PdfRef appearance, string place, PdfRef? layer)
{
    public PdfPage Page => page;
    public PdfDictionary Widget => widget;
    public PdfRef Appearance => appearance;
    public string Place => place;
    public PdfRef? Layer => layer;

    /// <summary>The operators before the drawing that say which tag it is content of, or that it is decoration. Null in a file without tags.</summary>
    public string? Mark { get; set; }
}

/// <summary>Takes the fields of a form out of a document when the form is flattened, and puts what is drawn in their place into the tags.</summary>
/// <remarks>
/// <para>Taking the fields off their pages and out of the form does not take them out of the file: the writer saves
/// every object that something still refers to, and a tag of a tagged file, a script, a pop-up note or an entry the
/// format does not define can each keep a field, with its value. That value may be a password, or one that is
/// hidden or cut off on the page.</para>
/// <para>So the whole document is walked once, and every reference to a field or to a place where one was shown is
/// taken out, whatever holds it: the guarantee rests on that walk and not on a list of places. The same goes for what
/// a field alone held in an object of its own, its values, options and drawings, except a drawing that something
/// still draws. The tags are put right first, as a reference cut out of them would leave a tag that says nothing.</para>
/// <para>It is done when the form is flattened and not when the document is saved, so that it holds for every way
/// of writing or copying the document from then on.</para>
/// </remarks>
internal sealed class FlattenedFields
{
    // The list of a page that lacks numbers of its content is filled up to the highest of them. A damaged or hostile file
    // can name any number, on any number of pages, so there is a limit for all pages together.
    private const int MostUnlisted = 50_000;
    private const int MaxDepth = 32;

    private readonly PdfDocument _doc;
    private readonly PdfDictionary _form;
    private readonly Func<PdfDictionary, PdfFormField> _fieldOf;
    private readonly Func<PdfFormField, bool> _isCut;
    private readonly List<FlattenedDrawing> _drawings;

    // What the document cannot do without, whatever a damaged or hostile file names it as.
    private readonly HashSet<PdfObject> _stays = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfObject> _gone = new(ReferenceEqualityComparer.Instance);
    // The lists of what is below a field that were gone through: many fields can name one.
    private readonly HashSet<PdfArray> _below = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfString, PdfRef> _longTexts = new(ReferenceEqualityComparer.Instance);
    private readonly FieldValues _held = new();
    // Every dictionary and array that something other than a field leads to.
    private readonly List<PdfObject> _met = new();

    // The tags, each before those beneath it, with what refers to it. Null in a file without tags.
    private List<PdfDictionary>? _tags;
    private readonly Dictionary<PdfDictionary, PdfRef> _refOf = new(ReferenceEqualityComparer.Instance);
    // Tags that were written into the one above them, and are objects of their own now.
    // What tags name as their content that is drawn nowhere.
    private readonly HashSet<PdfObject> _undrawn = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfDictionary> _ownNow = new(ReferenceEqualityComparer.Instance);
    // The lists of what is beneath a tag, with the highest number of content in each that is on the page of the tag, and those
    // that several tags have. Of these: what is left for a tag that no drawing is put into, by what kind of tag it is.
    private readonly Dictionary<PdfArray, PdfNumber?> _kidLists = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfArray> _shared = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(PdfArray? List, int Kind), (PdfRef? Left, bool Lost)> _left = new();
    private readonly Dictionary<PdfObject, int> _highest = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, PdfObject> _looksUp = new(ByNumber.Instance);
    private readonly HashSet<int> _goneKeys = new(ByNumber.Instance), _liveKeys = new(ByNumber.Instance);
    private readonly List<(int Key, PdfArray Slots)> _added = new();
    private readonly Dictionary<PdfPage, (PdfArray Slots, int Next)?> _slots = new();
    private long _nextKey;
    private int _unlisted;
    // The layers whose state is made from what is said of their use, and those that are set by themselves.
    private HashSet<PdfObject>? _on, _off;
    private readonly Dictionary<PdfObject, Use> _byUse = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfObject, bool> _hidden = new(ReferenceEqualityComparer.Instance);
    private HashSet<PdfObject>? _needed;

    /// <summary>Finds everything, and changes nothing: whatever cannot be read refuses the call here.</summary>
    /// <param name="doc">The document.</param>
    /// <param name="form">Its form (/AcroForm).</param>
    /// <param name="fieldOf">The field of each place where one is shown.</param>
    /// <param name="isCut">Whether a part of what a field has is known not to show.</param>
    /// <param name="keep">The annotations that stay on the pages.</param>
    /// <param name="drawings">What will be drawn for the fields.</param>
    public FlattenedFields(PdfDocument doc, PdfDictionary form, Func<PdfDictionary, PdfFormField> fieldOf, Func<PdfFormField, bool> isCut, IEnumerable<PdfObject> keep, List<FlattenedDrawing> drawings)
    {
        (_doc, _form, _fieldOf, _isCut, _drawings) = (doc, form, fieldOf, isCut, drawings);
        _stays.Add(doc.Trailer);
        _stays.Add(doc.Catalog);
        foreach (var page in doc.Pages) _stays.Add(page.Dictionary);
        foreach (var item in keep)
        {
            _stays.Add(item.Resolve());
            if (item.Resolve() is PdfDictionary annotation && annotation.Get("StructParent") is PdfNumber key) _liveKeys.Add(key.AsInt);
        }
        FindFields();
        Walk();
        // The tags that came with imported pages are put right where they are kept, and the next save writes them anew.
        var joined = doc.HasForeignStructure ? doc.JoinedTags : null;
        joined?.TakeOutOfTheFile();
        if (doc.HasForeignStructure && doc.Catalog.GetDict("StructTreeRoot") is { } root) ReadTags(root);
        if ((doc.OwnStructure ?? joined) is { } own) FindInOwn(own.Root);
    }

    // ---- what goes ----------------------------------------------------------------------------------

    /// <summary>Whether a dictionary that no form lists says itself that it is a field, or a place where one is shown.</summary>
    private static bool SaysItIsOne(PdfDictionary d) => NeededObjects.IsSurelyAField(d) && d.GetName("Type") is null or "Annot";

    private void FindFields()
    {
        // A damaged file can have one object as its form and as the root of its tags.
        if (!_stays.Contains(_form) && _form != _doc.Catalog.Get("StructTreeRoot")) _gone.Add(_form);
        _held.Add(_form["XFA"]);
        _held.Add(_doc.XfaTakenOut);
        if (_form.Get("Fields") is PdfArray fields) foreach (var item in fields.Items) Goes(item.Resolve());
        foreach (var page in _doc.Pages)
            if (page.Dictionary.Get("Annots") is PdfArray annotations)
                foreach (var item in annotations.Items) if (item.Resolve() is PdfDictionary d && d.GetName("Subtype") == "Widget") Goes(d);
    }

    /// <summary>Marks a field as gone, with the fields it is part of, those that are part of it, and what they hold.</summary>
    private void Goes(PdfObject? field)
    {
        var todo = new Stack<PdfObject?>();
        todo.Push(field);
        while (todo.TryPop(out var next))
        {
            if (next is not PdfDictionary d || _stays.Contains(d) || _gone.Contains(d)) continue;
            // A damaged file can name anything as a field. What it says its type is counts for little: a field of a wrong
            // type is drawn and taken off its page as every other.
            if (!NeededObjects.IsAField(d) && (_needed ??= NeededObjects.Of(_doc)).Contains(d)) continue;
            _gone.Add(d);
            if (d.Get("StructParent") is PdfNumber key) _goneKeys.Add(key.AsInt);
            _held.AddThoseOf(d);
            todo.Push(d.Get("Parent"));
            if (d.Get("Kids") is PdfArray kids && _below.Add(kids)) foreach (var kid in kids.Items) todo.Push(kid.Resolve());
        }
    }

    /// <summary>
    /// Goes to everything that the document leads to but by way of a field, and finds the fields that nothing but
    /// their own words show to be fields: one that a tag has, for one, and no form. The bookmarks that
    /// were read are gone through too: they are linked when they are saved.
    /// </summary>
    private void Walk()
    {
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<PdfObject>();
        void Visit(PdfObject reference)
        {
            var value = reference.Resolve();
            if ((value as PdfStream)?.Dictionary is { } ofStream) value = ofStream;
            if (value is not (PdfDictionary or PdfArray) || _gone.Contains(value) || !seen.Add(value)) return;
            // A page that was removed is not saved, whatever leads to it.
            if (value is PdfDictionary page && !_stays.Contains(page) && _doc.IsOrWasPage(page)) return;
            if (value is PdfDictionary d && !_stays.Contains(d) && SaysItIsOne(d)) Goes(d); else todo.Push(value);
        }

        Visit(_doc.Trailer);
        foreach (var page in _doc.Pages) Visit(page.Dictionary);
        foreach (var bookmark in _doc.BookmarksRead) Visit(bookmark.Dictionary);
        foreach (var drawing in _drawings)
        {
            Visit(drawing.Appearance);
            if (drawing.Layer is { } layer) Visit(layer);
        }
        while (todo.TryPop(out var next))
        {
            _met.Add(next);
            if (next is PdfArray list) foreach (var item in list.Items) Visit(item);
            else foreach (var (key, value) in ((PdfDictionary)next).Entries)
            {
                // The tree of the pages is made anew when the document is saved, and may lead to pages that were removed.
                if (ReferenceEquals(next, _doc.Catalog) ? key != "Pages" : key != "Parent" || !_stays.Contains(next)) Visit(value);
            }
        }
    }

    /// <summary>Takes out every reference to what went. To be called when the pages hold their drawings and the tags are put right.</summary>
    public void Cut()
    {
        // Those that hold something that was a field's too: it stays where something draws it.
        var holders = new List<PdfObject>();
        // The lists without gaps that were gone through: many actions can name one.
        var tidied = new HashSet<PdfArray>(ReferenceEqualityComparer.Instance);
        // A damaged file can list a field as a bookmark. That was read into a copy, which has what the field had.
        foreach (var bookmark in _doc.BookmarksRead)
            if (bookmark.Source is { } source && _gone.Contains(source))
                foreach (string key in bookmark.Dictionary.Entries.Keys.Except(["Title", "Dest", "A"]).ToList()) bookmark.Dictionary.Remove(key);
        foreach (var container in _met)
        {
            bool holds = false;
            if (container is PdfArray list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (_gone.Contains(list.Items[i].Resolve())) list.Items[i] = PdfNull.Instance; else holds |= _held.Has(list.Items[i]);
                }
            }
            else
            {
                List<string>? cut = null;
                foreach (var (key, entry) in ((PdfDictionary)container).Entries)
                {
                    var value = entry.Resolve();
                    // Lists in which the place of an entry says nothing: what went leaves no gap.
                    if (key is "Annots" or "Fields" or "T" && value is PdfArray items && tidied.Add(items)) items.Items.RemoveAll(item => _gone.Contains(item.Resolve()));
                    if (_gone.Contains(value)) (cut ??= new()).Add(key); else holds |= _held.Has(entry);
                }
                if (cut is not null) foreach (string key in cut) ((PdfDictionary)container).Remove(key);
            }
            if (holds) holders.Add(container);
        }
        _held.CutFrom(_doc, holders, _met, _gone);
        // A certification of the document was the value of a signature field.
        if (_doc.Catalog.Get("Perms") is PdfDictionary { Entries.Count: 0 }) _doc.Catalog.Remove("Perms");
    }

    // ---- the tags -----------------------------------------------------------------------------------

    private static IReadOnlyList<PdfObject> KidsOf(PdfDictionary tag) => tag["K"] is not { } k ? [] : k.Resolve() is PdfArray several ? several.Items : [k];

    /// <summary>Whether what stands beneath a tag names an object of a page, such as a field, and is no tag.</summary>
    private static bool NamesAnObject(PdfDictionary kid) => kid.GetName("Type") is { } type ? type == "OBJR" : !kid.ContainsKey("S") && kid.ContainsKey("Obj");

    private void ReadTags(PdfDictionary root)
    {
        _tags = new() { root };
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance) { root };
        HashSet<PdfObject>? drawn = null;
        for (int at = 0; at < _tags.Count; at++)
        {
            var tag = _tags[at];
            var page = tag.Get("Pg");
            foreach (string later in new[] { "S", "A", "Alt" }) tag.Get(later);
            var list = tag.Get("K") as PdfArray;
            // Only the page that its bare numbers are on differs from one tag with a list to the next.
            if (list is not null && _kidLists.TryGetValue(list, out var known))
            {
                _shared.Add(list);
                Highest(page, known);
                continue;
            }
            PdfNumber? highest = null;
            void OfTheTag(PdfNumber? number)
            {
                Highest(page, number);
                if (number is not null && (highest is null || number.AsInt > highest.AsInt)) highest = number;
            }
            foreach (var item in KidsOf(tag))
            {
                switch (item.Resolve())
                {
                    // The drawing of a hidden field, for one, and that of the value a field had before.
                    case PdfDictionary d when NeededObjects.StreamOf(d) is { } stream && !(drawn ??= NeededObjects.Drawn(_met, _gone, _drawings.Select(drawing => drawing.Appearance))).Contains(stream):
                        _gone.Add(d);
                        _undrawn.Add(d);
                        break;
                    case PdfNumber number: OfTheTag(number); break;
                    case PdfDictionary d when d.GetName("Type") == "MCR":
                        if (d.ContainsKey("Stm")) break;
                        if (d.Get("Pg") is { } its) Highest(its, d.Get("MCID") as PdfNumber); else OfTheTag(d.Get("MCID") as PdfNumber);
                        break;
                    case PdfDictionary d when NamesAnObject(d): d.Get("Obj"); break;
                    case PdfDictionary d when !_gone.Contains(d) && seen.Add(d):
                        _tags.Add(d);
                        if (item is PdfRef reference) _refOf[d] = reference;
                        break;
                }
            }
            if (list is not null) _kidLists[list] = highest;
        }
        if (_shared.Count > 0) _tags = InOrder(root);
        void Highest(PdfObject? on, PdfNumber? number)
        {
            if (on is not null && number is not null) _highest[on] = Math.Max(_highest.GetValueOrDefault(on, -1), number.AsInt);
        }

        // The tree that leads from a number of a page or an annotation to its tags, and the one of the names of tags.
        _nextKey = Math.Max(0, root.GetInt("ParentTreeNextKey"));
        foreach (string name in new[] { "ParentTree", "IDTree" })
        {
            var nodes = new Stack<PdfObject?>();
            nodes.Push(root.Get(name));
            while (nodes.TryPop(out var next))
            {
                if (next is not PdfDictionary node || !seen.Add(node)) continue;
                node.GetArray("Limits");
                if (node.GetArray("Kids") is { } kids) foreach (var kid in kids) nodes.Push(kid.Resolve());
                if (node.GetArray(name == "IDTree" ? "Names" : "Nums") is not { } pairs) continue;
                for (int i = 0; i + 1 < pairs.Count; i += 2)
                {
                    var value = pairs[i + 1];
                    if (name == "IDTree" || pairs[i] is not PdfNumber key) continue;
                    _looksUp.TryAdd(key.AsInt, value);
                    _nextKey = Math.Max(_nextKey, key.AsInt + 1L);
                }
            }
        }
        foreach (int key in _liveKeys) _nextKey = Math.Max(_nextKey, key + 1L);
        foreach (var page in _doc.Pages)
        {
            if (page.Dictionary.Get("StructParents") is not PdfNumber key) continue;
            _liveKeys.Add(key.AsInt);
            _nextKey = Math.Max(_nextKey, key.AsInt + 1L);
        }
        // What is said of the fields in their tags.
        ReadLayers();
        foreach (var drawing in _drawings)
        {
            ToolTip(drawing.Widget);
            drawing.Widget.Get("AS");
            _ = _fieldOf(drawing.Widget).ShowsText;
        }
        root.GetDict("RoleMap")?.Entries.Values.ToList().ForEach(role => role.Resolve());
    }

    /// <summary>
    /// The tags, each before those beneath it, also where tags share a list of these: what is left of such a list is made
    /// once for all of them, and what became of the tags in it has to be known by then. Each list is gone through once.
    /// </summary>
    private List<PdfDictionary> InOrder(PdfDictionary root)
    {
        var known = new HashSet<PdfObject>(_tags!, ReferenceEqualityComparer.Instance);
        var order = new List<PdfDictionary>();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var open = new Stack<(PdfObject What, bool Done)>();
        open.Push((root, false));
        while (open.TryPop(out var next))
        {
            if (next.Done) order.Add((PdfDictionary)next.What);
            else if (!seen.Add(next.What)) continue;
            else if (next.What is PdfArray list)
            {
                foreach (var kid in list.Items) if (kid.Resolve() is PdfDictionary tag && known.Contains(tag)) open.Push((tag, false));
            }
            else
            {
                open.Push((next.What, true));
                if (((PdfDictionary)next.What).Get("K") is { } beneath && (beneath is PdfArray || known.Contains(beneath))) open.Push((beneath, false));
            }
        }
        order.Reverse();
        return order;
    }

    /// <summary>
    /// Puts the drawing of each field into the tag that the field was in, in the place of the field. A tag of a field
    /// that shows nothing goes, and with it what it says of the field. What had no tag, and what is in a layer that is
    /// hidden, is marked as decoration, as all that NuxPdf draws on a page that another program tagged. Nothing is done in a file without tags.
    /// </summary>
    public void PutIntoTags()
    {
        PutIntoOwn();
        if (_tags is null) return;
        var root = _tags[0];
        // What waits for the tag of each field. It is asked for once: a damaged file can draw one field many times, and name it in many tags.
        var of = _drawings.Where(drawing => drawing.Layer?.Resolve() is not PdfDictionary layer || !IsHidden(layer))
            .GroupBy(drawing => drawing.Widget, ReferenceEqualityComparer.Instance).ToDictionary(group => group.Key!, group => group.ToList(), ReferenceEqualityComparer.Instance);
        // From the last one back: a tag is looked at when those beneath it have been.
        for (int at = _tags.Count - 1; at >= 0; at--)
        {
            var tag = _tags[at];
            // Of the fields in a list that tags share, the first tag that may have them takes them all, and which may depends on
            // the kind of tag alone. So for the tags of a kind after that one the same is left of the list.
            var shared = _shared.Count > 0 && tag.Get("K") is PdfArray list && _shared.Contains(list) ? list : null;
            var key = shared is null ? default : (List: shared, Kind: at == 0 ? 0 : !IsForm(tag, root) ? 1 : tag.Get("Alt") is PdfString ? 2 : 3);
            if (shared is not null && _left.TryGetValue(key, out var known))
            {
                if (known.Left is not { Value: PdfArray left }) continue;
                if (left.Count == 0) tag.Remove("K"); else tag["K"] = known.Left;
                if (at == 0) continue;
                if (left.Count == 0 && key.Kind != 1) _gone.Add(tag);
                if (known.Lost) tag.Remove("ActualText");
                continue;
            }
            List<PdfObject>? kids = null;
            var put = new List<FlattenedDrawing>();
            bool lost = false;
            var had = KidsOf(tag);
            for (int i = 0; i < had.Count; i++)
            {
                var item = had[i];
                if (item.Resolve() is PdfDictionary kid)
                {
                    if (NamesAnObject(kid) && kid.Get("Obj") is PdfDictionary field && _gone.Contains(field))
                    {
                        kids ??= had.Take(i).ToList();
                        lost = true;
                        if (at == 0 || !of.TryGetValue(field, out var waiting) || !MayBeRead(field, tag, root)) continue;
                        of.Remove(field);
                        foreach (var drawing in waiting)
                        {
                            if (NewContent(drawing.Page, tag) is not { } number) continue;
                            put.Add(drawing);
                            drawing.Mark = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            kids.Add(ReferenceEquals(tag.Get("Pg"), drawing.Page.Dictionary) ? new PdfNumber((long)number)
                                : new PdfDictionary { ["Type"] = new PdfName("MCR"), ["Pg"] = drawing.Page.Ref, ["MCID"] = new PdfNumber((long)number) });
                        }
                        continue;
                    }
                    if (_gone.Contains(kid)) { kids ??= had.Take(i).ToList(); lost |= _undrawn.Contains(kid); continue; }
                    if (_ownNow.Contains(kid)) { kids ??= had.Take(i).ToList(); item = _refOf[kid]; }
                }
                kids?.Add(item);
            }
            // The drawing is content of the page now. A tag that named the content in it as well would have it read twice.
            if (put.Count > 0)
            {
                var drawn = new HashSet<PdfObject>(put.Select(drawing => drawing.Appearance.Resolve()), ReferenceEqualityComparer.Instance);
                kids!.RemoveAll(kid => kid.Resolve() is PdfDictionary named && NeededObjects.StreamOf(named) is { } stream && drawn.Contains(stream));
            }
            if (shared is not null && put.Count == 0) _left[key] = (kids is null ? null : new PdfRef(new PdfArray(kids)), lost);
            if (kids is null) continue;
            if (kids.Count == 0) tag.Remove("K");
            else tag["K"] = kids.Count == 1 ? kids[0] : new PdfArray(kids);
            if (at == 0) continue;
            bool form = IsForm(tag, root);
            // The cell of a table, or a paragraph, stays: the page has it, with nothing in it.
            if (kids.Count == 0 && form) _gone.Add(tag);
            if (!lost) continue;
            // A text that stands for the content said what the field had when the tag was made.
            tag.Remove("ActualText");
            if (form && put.Count > 0) Describe(tag, put);
            // A name has 127 bytes at most by the PDF specification. A longer one would be written for every drawing.
            string name = PdfName.Token(tag.GetName("S") is { Length: <= 127 } type ? type : "Span");
            foreach (var drawing in put) drawing.Mark = $"{name} <</MCID {drawing.Mark}>> BDC ";
        }
        foreach (var drawing in _drawings) drawing.Mark ??= "/Artifact BMC ";
        LookUp(root);
    }

    // The fields that were made here in a document whose tags are not written yet: the tag of each, and the number of its drawing on the page.
    private readonly List<(PdfStructureElement Tag, FlattenedDrawing Drawing, int Number)> _inOwn = new();

    /// <summary>Finds the drawings of the fields that have a tag in the structure that NuxPdf makes. What a page of a file holds is read for the numbers.</summary>
    private void FindInOwn(PdfStructureElement root)
    {
        var of = new Dictionary<PdfDictionary, FlattenedDrawing>(ReferenceEqualityComparer.Instance);
        foreach (var drawing in _drawings) of.TryAdd(drawing.Widget, drawing);
        var todo = new Stack<PdfStructureElement>();
        todo.Push(root);
        while (todo.TryPop(out var tag))
            foreach (var kid in tag.Kids)
                if (kid is PdfStructureElement below) todo.Push(below);
                else if (kid is PdfStructureElement.Annotation { Annot.Value: PdfDictionary field } && of.Remove(field, out var drawing)) _inOwn.Add((tag, drawing, drawing.Page.TakeMcid()));
    }

    /// <summary>Makes those drawings the content of their tags. The tag of a field that shows nothing is left out when the document is saved, as that of a link of a removed page.</summary>
    private void PutIntoOwn()
    {
        foreach (var (tag, drawing, number) in _inOwn)
        {
            _doc.TagChanges++;
            tag.Kids[tag.Kids.FindIndex(kid => kid is PdfStructureElement.Annotation a && ReferenceEquals(a.Annot.Value, drawing.Widget))] = new PdfStructureElement.Content(drawing.Page, number);
            // Described as a tag of a file is.
            var described = new PdfDictionary();
            described.Set("S", tag.Type);
            if (tag.AltText is { } alt) described.SetText("Alt", alt);
            Describe(described, [drawing]);
            tag.AltText = described.GetText("Alt");
            tag.OwnAttributes = described["A"] as PdfDictionary;
            drawing.Mark = PdfWarningLog.Say($"{PdfName.Token(tag.Type)} <</MCID {number}>> BDC ");
        }
    }

    /// <summary>
    /// Whether a drawing may be content of a tag. That of a value that is cut off on the page holds the whole value, so it
    /// may only where a text stands for it, which is read in its place.
    /// </summary>
    private bool MayBeRead(PdfDictionary widget, PdfDictionary tag, PdfDictionary root) => !_isCut(_fieldOf(widget))
        || IsForm(tag, root) && (tag.Get("Alt") is PdfString || ToolTip(widget) is not null);

    private bool IsCut(FlattenedDrawing drawing) => _isCut(_fieldOf(drawing.Widget));

    /// <summary>The number of new marked content of a page that belongs to a tag, or null where the file leaves none to give.</summary>
    private int? NewContent(PdfPage page, PdfDictionary tag)
    {
        if (!_slots.TryGetValue(page, out var known))
        {
            int next = _highest.GetValueOrDefault(page.Dictionary, -1) + 1;
            var slots = page.Dictionary.Get("StructParents") is PdfNumber number ? _looksUp.GetValueOrDefault(number.AsInt) as PdfArray : null;
            long lacks = Math.Max(0, (long)next - (slots?.Count ?? 0));
            if (next >= 0 && _unlisted + lacks <= MostUnlisted && (slots is not null || _nextKey < int.MaxValue))
            {
                if (slots is null)
                {
                    _added.Add(((int)_nextKey, slots = new PdfArray()));
                    page.Dictionary.Set("StructParents", _nextKey++);
                }
                _unlisted += (int)lacks;
                known = (slots, next);
            }
            _slots[page] = known;
        }
        if (known is not { } of) return null;
        if (!_refOf.TryGetValue(tag, out var reference))
        {
            _refOf[tag] = reference = new PdfRef(tag);
            _ownNow.Add(tag);
        }
        int mcid = Math.Max(of.Next, of.Slots.Count);
        while (of.Slots.Count < mcid) of.Slots.Add(PdfNull.Instance);
        of.Slots.Add(reference);
        _slots[page] = (of.Slots, mcid + 1);
        return mcid;
    }

    private static bool IsForm(PdfDictionary tag, PdfDictionary root)
    {
        string? role = tag.GetName("S") is { Length: <= 1000 } type ? type : null;
        for (int i = 0; i < MaxDepth && role is not (null or "Form"); i++) role = root.GetDict("RoleMap")?.GetName(role);
        return role == "Form";
    }

    /// <summary>
    /// Says what a tag of the type Form holds now. Without a field it is that of a form that cannot be filled in, for
    /// which the format has attributes (ISO 32000-1, 14.8.5.6): what kind of field it shows, whether a box is
    /// ticked, and what the field is for. A tag that holds several boxes does not say which of them are ticked: the
    /// format has one attribute for a tag. A text that stands for the content would be read in place of a value, so
    /// one is there only where the drawing has no value that could be read, or one that does not show in full.
    /// </summary>
    private void Describe(PdfDictionary tag, List<FlattenedDrawing> drawings)
    {
        static string? RoleOf(PdfFieldType type) => type switch
        {
            PdfFieldType.Text or PdfFieldType.Choice => "tv",
            PdfFieldType.CheckBox => "cb",
            PdfFieldType.RadioGroup => "rb",
            PdfFieldType.PushButton => "pb",
            _ => null,
        };
        var roles = drawings.Select(drawing => RoleOf(_fieldOf(drawing.Widget).Type)).Distinct().ToList();
        var tooltip = ToolTip(drawings[0].Widget);
        // With one that is cut off among them, the text stands for all.
        bool value = !drawings.Exists(IsCut) && drawings.Exists(drawing => _fieldOf(drawing.Widget).ShowsText);
        if (roles is [{ } role])
        {
            var print = new PdfDictionary { ["O"] = new PdfName("PrintField"), ["Role"] = new PdfName(role) };
            if (role is "cb" or "rb" && drawings.Count == 1) print["checked"] = new PdfName(drawings[0].Widget.GetName("AS") is null or "Off" ? "off" : "on");
            if ((tooltip ?? tag.Get("Alt")) is PdfString text) print["Desc"] = Shared(text);
            tag["A"] = tag["A"] is not { } others || others.Resolve() is PdfNull ? print
                : new PdfArray((others.Resolve() is PdfArray several ? several.Items : [others]).Append(print));
        }
        // A signature, or fields of several kinds: the format has no such form.
        else tag.Set("S", "Span");
        if (value) tag.Remove("Alt");
        else if (tooltip is not null && !tag.ContainsKey("Alt")) tag["Alt"] = Shared(tooltip);
    }

    /// <summary>A text to put into a tag. One that is long is an object of its own, once: any number of fields can have it.</summary>
    private PdfObject Shared(PdfString text)
    {
        if (text.Bytes.Length <= 1000) return text;
        if (!_longTexts.TryGetValue(text, out var one)) _longTexts[text] = one = new PdfRef(text);
        return one;
    }

    private static PdfString? ToolTip(PdfDictionary widget)
    {
        PdfDictionary? d = widget;
        for (int up = 0; up < MaxDepth && d is not null; up++, d = d.Get("Parent") as PdfDictionary)
            if (d.Get("TU") is PdfString { Bytes.Length: > 0 } text) return text;
        return null;
    }

    /// <summary>
    /// Finds how the layers are shown when the file is opened: on or off, or as is said of their use (<c>/AS</c>), such as
    /// at one zoom or in one language only.
    /// </summary>
    private void ReadLayers()
    {
        var config = _doc.Catalog.GetDict("OCProperties")?.GetDict("D");
        HashSet<PdfObject> In(PdfObject? list) => new((list as PdfArray)?.Items.Select(item => item.Resolve()) ?? [], ReferenceEqualityComparer.Instance);
        (_on, _off) = (config?.GetName("BaseState") == "OFF" ? In(config.Get("ON")) : null, In(config?.Get("OFF")));
        var read = new HashSet<(PdfObject, Use)>();
        // For the screen. What is said of printing alone hides nothing there. Of the use of a layer only the categories that are named here count.
        foreach (var use in (config?.Get("AS") as PdfArray)?.Items.Select(item => item.Resolve()).OfType<PdfDictionary>() ?? [])
            if (use.GetName("Event") is not ("Print" or "Export") && use.Get("OCGs") is PdfArray layers && Named(use) is var named && read.Add((layers, named)))
                foreach (var layer in In(layers)) _byUse[layer] = _byUse.GetValueOrDefault(layer) | named;

        // One that does not say which it means, as it has to, is taken to mean all.
        static Use Named(PdfDictionary use) => use.Get("Category") is not PdfArray { Count: > 0 } those ? Use.All
            : those.Items.Aggregate(Use.None, (all, one) => all | (one.Resolve() is PdfName name ? name.Value switch { "Zoom" => Use.Zoom, "User" => Use.User, "Language" => Use.Language, "View" => Use.View, "Print" => Use.Print, "Export" => Use.Export, _ => Use.None } : Use.None));
    }

    /// <summary>The categories of what a layer says of its use (/Usage).</summary>
    [Flags]
    private enum Use { None = 0, Zoom = 1, User = 2, Language = 4, View = 8, Print = 16, Export = 32, All = 63 }

    /// <summary>
    /// Whether a layer is hidden, or may be, when the file is opened. One that depends on others counts as hidden when one of
    /// them is, or when it says so in a way that is not looked at; so does one that is shown by its use, for a use that is not known here.
    /// </summary>
    private bool IsHidden(PdfDictionary d)
    {
        if (_hidden.TryGetValue(d, out bool known)) return known;
        return _hidden[d] = d.GetName("Type") != "OCMD" ? Hidden(d) : d.ContainsKey("VE") || d.GetName("P") is "AllOff" or "AnyOff" || OneIs(d["OCGs"]?.Resolve());

        // Many groups can share one list.
        bool OneIs(PdfObject? of) => of is not null && (_hidden.TryGetValue(of, out bool one) ? one : _hidden[of] = of is PdfArray several ? several.Items.Exists(item => Hidden(item.Resolve())) : Hidden(of));
        bool Hidden(PdfObject one) => _off!.Contains(one) || _on?.Contains(one) == false || one is PdfDictionary layer && layer.GetDict("Usage") is { } usage && HiddenByUse(usage, _byUse.GetValueOrDefault(one));
        static bool HiddenByUse(PdfDictionary usage, Use by) => (by & Use.Zoom) != 0 && usage.ContainsKey("Zoom") || (by & Use.User) != 0 && usage.ContainsKey("User") || (by & Use.Language) != 0 && usage.ContainsKey("Language")
            || (by & Use.View) != 0 && usage.GetDict("View")?.GetName("ViewState") == "OFF" || (by & Use.Print) != 0 && usage.GetDict("Print")?.GetName("PrintState") == "OFF"
            || (by & Use.Export) != 0 && usage.GetDict("Export")?.GetName("ExportState") == "OFF";
    }

    /// <summary>Brings the trees up to date that lead from a page to its tags and from a name to a tag.</summary>
    private void LookUp(PdfDictionary root)
    {
        _goneKeys.ExceptWith(_liveKeys);
        var visited = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        if (root.GetDict("ParentTree") is { } numbers)
            RemovedPages.PruneTree(numbers, "Nums", (key, value) => _gone.Contains(value.Resolve()) || (value.Resolve() is not PdfArray && key.Resolve() is PdfNumber number && _goneKeys.Contains(number.AsInt)), visited);
        if (root.GetDict("IDTree") is { } names) RemovedPages.PruneTree(names, "Names", (_, value) => _gone.Contains(value.Resolve()), visited);
        if (_added.Count == 0) return;
        var tree = root.GetOrCreateDict("ParentTree");
        var nums = new PdfArray(_added.SelectMany(one => new PdfObject[] { new PdfNumber((long)one.Key), new PdfRef(one.Slots) }));
        // The numbers are higher than all others, so they go last.
        if (tree.GetArray("Kids") is { } kids) kids.Add(new PdfRef(new PdfDictionary { ["Limits"] = new PdfArray(new[] { nums.Items[0], nums.Items[^2] }), ["Nums"] = nums }));
        else if (tree.GetArray("Nums") is { } there) there.Items.AddRange(nums.Items);
        else tree["Nums"] = nums;
        root.Set("ParentTreeNextKey", _nextKey);
    }
}

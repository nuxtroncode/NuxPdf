using NuxPdf.Fonts;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// Documents that are merged share their fonts in the file (NUXPDF-176). When such a file is opened again, and pages are
/// removed from it or some of them taken into another document, a font has letters that only the other pages showed. This
/// finds the codes that are still used of each font that NuxPdf wrote, and makes the font without the rest, as it would
/// have been made for these pages alone.
/// </summary>
/// <remarks>
/// <para>It is asked while a file is written, and changes nothing in memory. Everything that will be written is gone through:
/// a font can be used by the content of pages, forms, patterns, glyphs of Type 3 fonts and appearances of annotations.</para>
/// <para>A letter too many costs some bytes, and one too few would be missing on a page. So a font stays whole when
/// something else than a list of resources with its content holds it, such as the settings of a form, or when a field is typed in
/// with it. And all stay whole when some content is not well formed beyond question (<see cref="ShownText"/>), as viewers
/// make of it what they like.</para>
/// </remarks>
internal sealed class LettersInUse
{
    private sealed class Font(EmbeddedLetters letters)
    {
        public readonly EmbeddedLetters Letters = letters;
        // What is shown with it. Many fonts can have the text of one content, so the codes are joined for one font at a time.
        public readonly HashSet<ShownText.Text> Shown = [];

        /// <summary>The codes that are used, or null when putting them together takes more than is spent on it for a file.</summary>
        public HashSet<int>? Used(ref long left)
        {
            foreach (var text in Shown) left -= text.Codes.Count;
            if (left < 0) return null;
            var used = new HashSet<int>();
            foreach (var text in Shown) used.UnionWith(text.Codes);
            return used;
        }
        public readonly HashSet<PdfDictionary> Holders = new(ReferenceEqualityComparer.Instance);
        public bool Whole;
    }

    private readonly Dictionary<PdfDictionary, Font> _fonts = new(ReferenceEqualityComparer.Instance);
    // Where a font is named: by each of these the object that has fewer letters is written.
    private readonly Dictionary<PdfRef, PdfDictionary> _named = new(ReferenceEqualityComparer.Instance);
    // The lists of fonts whose content was gone through, and those that something else uses as well.
    private readonly HashSet<PdfDictionary> _lists = new(ReferenceEqualityComparer.Instance), _others = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfDictionary> _ofStreams = new(ReferenceEqualityComparer.Instance);
    // Pages can share their content, each with a list of its own: the content is read once.
    private readonly Dictionary<PdfObject, ShownText?> _read = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<(PdfObject Content, PdfDictionary? Fonts)> _looked = [];
    // Parts of fonts, and how many hold each: what fonts share stays whole, as each would get a part of its own.
    private readonly Dictionary<PdfObject, int> _partOf = new(ReferenceEqualityComparer.Instance);
    // The names of the fonts that fields are typed in with, and those that the settings of a form have.
    private readonly HashSet<string> _typed = new(StringComparer.Ordinal), _inForm = new(StringComparer.Ordinal);
    private readonly UnpackBudget _budget;
    private readonly HashSet<PdfObject> _seen = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<PdfObject> _todo = new();
    // Lists that were gone through, and what for: thousands of objects can name one list with thousands of entries.
    private readonly HashSet<(PdfObject List, string For)> _walked = [];
    // Where one list has to be gone through again, as with other resources: how many entries that were.
    private int _again;
    private const int MostAgain = 1_000_000;
    // As many as a hundred thousand pages have with two hundred different letters each.
    private const int MostCodes = 20_000_000;
    // Whether a list of fonts has one of those looked for.
    private readonly Dictionary<PdfDictionary, bool> _hasOurs = new(ReferenceEqualityComparer.Instance);
    private bool _doubt;

    private LettersInUse(UnpackBudget budget) => _budget = budget;

    /// <summary>The fonts that are written with fewer letters: for each reference to one what is written in its place, or null when there are none.</summary>
    /// <param name="trailer">Leads to everything that is written.</param>
    /// <param name="fonts">Fonts that may have letters too many. Those that NuxPdf did not write are passed over.</param>
    public static Dictionary<PdfRef, PdfRef>? Of(PdfDictionary trailer, IEnumerable<PdfDictionary> fonts)
    {
        var budget = new UnpackBudget();
        var all = new LettersInUse(budget);
        var reader = new EmbeddedLetters.Reader(budget);
        foreach (var font in fonts)
            if (!all._fonts.ContainsKey(font) && reader.Read(font) is { } letters) all._fonts[font] = new Font(letters);
        if (all._fonts.Count == 0) return null;
        all.GoThrough(trailer);
        if (all._doubt) return null;
        all._lists.ExceptWith(all._others);
        all._typed.ExceptWith(all._inForm);
        all.KeepWhatIsTypedWith();
        long left = MostCodes;
        var made = new Dictionary<PdfDictionary, PdfRef>(ReferenceEqualityComparer.Instance);
        foreach (var (dictionary, font) in all._fonts)
            // One that nothing holds is not written.
            if (!font.Whole && font.Holders.Count > 0 && font.Holders.All(all._lists.Contains)
                && !font.Letters.Parts.Any(part => all._partOf.GetValueOrDefault(part) > 1)
                && font.Used(ref left) is { } used && font.Letters.With(used, budget) is { } cut)
                made[dictionary] = new PdfRef(cut);
        if (made.Count == 0) return null;
        var fewer = new Dictionary<PdfRef, PdfRef>(ReferenceEqualityComparer.Instance);
        foreach (var (name, dictionary) in all._named)
            if (made.TryGetValue(dictionary, out var cut)) fewer[name] = cut;
        return fewer;
    }

    /// <summary>The fonts with two bytes for each code that pages which were removed draw with, and what they show: forms, patterns, annotations.</summary>
    public static List<PdfDictionary> FontsOf(IEnumerable<PdfDictionary> pages)
    {
        var found = new List<PdfDictionary>();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<PdfObject>();
        void Add(PdfObject? value)
        {
            if (value is null or PdfRef { IsFontNotMadeYet: true }) return;
            try { value = value.Resolve(); }
            // It is not written for this, and what is written is asked for when it is.
            catch (PdfFormatException) { return; }
            if (value is PdfDictionary or PdfStream or PdfArray && seen.Add(value)) todo.Push(value);
        }
        foreach (var page in pages)
        {
            Add(page["Resources"]);
            Add(page["Annots"]);
        }
        while (todo.TryPop(out var next))
        {
            if (next is PdfArray array) { array.Items.ForEach(Add); continue; }
            var d = (next as PdfStream)?.Dictionary ?? (PdfDictionary)next;
            string? kind = (d["Subtype"] as PdfName)?.Value;
            if (kind == "Type0") { found.Add(d); continue; }
            Add(d["Resources"]);
            Add(d["AP"]);
            Add(d["SMask"]);
            Add(d["G"]);
            // Lists of names, or one stream in place of a list of the states of an annotation. That of a graphics state is an array.
            foreach (string key in (string[])["Font", "XObject", "Pattern", "ExtGState", "CharProcs", "N", "R", "D"])
            {
                if (d[key] is not { } named) continue;
                PdfObject list;
                try { list = named.Resolve(); }
                catch (PdfFormatException) { continue; }
                if (list is PdfStream || key == "Font" && list is PdfArray) Add(list);
                else if (list is PdfDictionary names && seen.Add(names)) foreach (var value in names.Entries.Values) Add(value);
            }
        }
        return found;
    }

    private void GoThrough(PdfDictionary trailer)
    {
        Visit(trailer);
        while (!_doubt && _todo.TryPop(out var next))
        {
            switch (next)
            {
                case PdfArray array:
                    foreach (var item in array.Items)
                    {
                        // As in the font of a graphics state.
                        if (Follow(item) is { } held) held.Whole = true;
                    }
                    break;
                case PdfStream stream:
                    var d = stream.Dictionary;
                    _ofStreams.Add(d);
                    Visit(d);
                    bool draws = d.ContainsKey("BBox") || d.ContainsKey("FormType") || d.ContainsKey("PatternType") || d.GetName("Subtype") == "Form" || _drawn.Contains(stream);
                    if (d.GetName("Subtype") == "Image")
                    {
                        // One that says something else besides may be drawn as that.
                        if (draws || d.ContainsKey("Resources")) _doubt = true;
                        break;
                    }
                    if (d.GetDict("Resources") is { } own) Look(stream, own);
                    // Old files have forms and patterns that take what they draw with from where they are drawn.
                    else if (draws) Look(stream, null);
                    break;
                case PdfDictionary dictionary:
                    foreach (var value in dictionary.Entries.Values) Follow(value)?.Holders.Add(dictionary);
                    CountParts(dictionary);
                    // What is painted with is content, whether it says so or not.
                    if (dictionary.GetDict("Pattern") is { } patterns && _walked.Add((patterns, "Pattern"))) foreach (var pattern in patterns.Entries.Values) IsDrawn(pattern);
                    if (dictionary.GetDict("AP") is { } appearance) OfAnnotation(dictionary, appearance);
                    if (dictionary.Get("DA") is PdfString settings && _walked.Add((settings, "DA"))) NoteTyped(settings);
                    // What people type with, and the text that a form names its fonts in.
                    if (dictionary.GetDict("DR")?.GetDict("Font") is { } ofForm && _walked.Add((ofForm, "DR")))
                    {
                        _others.Add(ofForm);
                        _inForm.UnionWith(ofForm.Entries.Keys);
                    }
                    if (_ofStreams.Contains(dictionary)) break;
                    if (dictionary.GetName("Type") is "Page" or "Template") OfPage(dictionary);
                    else if (dictionary.GetDict("CharProcs") is { } glyphs)
                    {
                        var ofFont = dictionary.GetDict("Resources");
                        // Fonts that share their glyphs, each with resources of its own.
                        if (!_walked.Add((glyphs, "CharProcs")) && (_again += glyphs.Entries.Count) > MostAgain) { _doubt = true; break; }
                        foreach (var glyph in glyphs.Entries.Values)
                            if (glyph.Resolve() is PdfStream drawing) OfGlyph(drawing, drawing.Dictionary.GetDict("Resources"), ofFont);
                    }
                    // Of a node of the page tree, or whatever has resources and does not say what it draws.
                    else if (dictionary.GetDict("Resources")?.GetDict("Font") is { } unknown) _others.Add(unknown);
                    break;
            }
        }
    }

    // The parts that a font is made of: whoever holds one is counted.
    private void CountParts(PdfDictionary holder)
    {
        void Count(PdfObject? part)
        {
            if (part is not null) _partOf[part] = _partOf.GetValueOrDefault(part) + 1;
        }
        if (holder.Get("DescendantFonts") is PdfArray inner)
        {
            Count(inner);
            // What another font holds as well is not cut, whatever is in it.
            if (_partOf[inner] == 1) foreach (var font in inner.Items) Count(font.Resolve());
        }
        if (holder.ContainsKey("ToUnicode")) Count(holder.Get("ToUnicode"));
        if (holder.ContainsKey("FontDescriptor")) Count(holder.Get("FontDescriptor"));
        if (holder.ContainsKey("FontFile2")) Count(holder.Get("FontFile2"));
    }

    private readonly HashSet<PdfStream> _drawn = new(ReferenceEqualityComparer.Instance);

    // One that was gone through as something else before is gone through again.
    private void IsDrawn(PdfObject value)
    {
        if (value.Resolve() is not PdfStream stream || !stream.Dictionary.ContainsKey("Resources") && stream.Dictionary.ContainsKey("ShadingType")) return;
        if (!_drawn.Add(stream)) return;
        _seen.Add(stream);
        _todo.Push(stream);
    }

    // Each appearance is a stream, or a list of one for each state.
    private void OfAnnotation(PdfDictionary annotation, PdfDictionary appearance)
    {
        bool typed = annotation.GetName("Subtype") == "Widget" && KindOfField(annotation) is not ("Btn" or "Sig");
        foreach (string key in (string[])["N", "R", "D"])
        {
            var streams = appearance.Get(key) switch
            {
                PdfStream one => [one],
                PdfDictionary states when _walked.Add((states, typed ? "typed" : "AP")) => states.Entries.Values.Select(state => state.Resolve()),
                _ => [],
            };
            foreach (var stream in streams.OfType<PdfStream>())
            {
                IsDrawn(stream);
                // A field is typed in with the font it has, and that is not only for what it says now.
                if (typed && stream.Dictionary.GetDict("Resources")?.GetDict("Font") is { } list) _others.Add(list);
            }
        }
    }

    private static string? KindOfField(PdfDictionary field)
    {
        PdfDictionary? at = field;
        for (int levels = 0; at is not null && levels < 32; levels++, at = at.GetDict("Parent"))
            if (at.GetName("FT") is { } kind) return kind;
        return null;
    }

    // The default appearance of a field, a form or a note: content that names the font to type with.
    private void NoteTyped(PdfString appearance)
    {
        var d = appearance.Bytes.AsSpan();
        for (int i = 0; i < d.Length; i++)
        {
            if (d[i] != '/') continue;
            int from = i + 1;
            while (i + 1 < d.Length && !PdfParser.IsWs(d[i + 1]) && !PdfParser.IsDelim(d[i + 1])) i++;
            _typed.Add(NameText.Written(d[from..(i + 1)]));
        }
    }

    // Where the settings of the form do not have the font that a field names, a viewer may find it elsewhere.
    private void KeepWhatIsTypedWith()
    {
        if (_typed.Count == 0) return;
        foreach (var list in _fonts.Values.SelectMany(font => font.Holders).ToHashSet<PdfDictionary>(ReferenceEqualityComparer.Instance))
            foreach (var (name, value) in list.Entries)
                if (_typed.Contains(name) && Ours(value) is { } font) font.Whole = true;
    }

    // Viewers look for a name in the resources of the glyph, in those of the font, or in both.
    private void OfGlyph(PdfStream glyph, PdfDictionary? own, PdfDictionary? ofFont)
    {
        if (own is not null && ofFont is not null && !ReferenceEquals(own, ofFont) && (own.GetDict("Font"), ofFont.GetDict("Font")) is var (mine, theirs) && !ReferenceEquals(mine, theirs))
        {
            if (mine is null || theirs is null || mine.Entries.Count != theirs.Entries.Count || (_again += mine.Entries.Count) > MostAgain
                || !mine.Entries.All(entry => theirs[entry.Key] is { } other && ReferenceEquals(other.Resolve(), entry.Value.Resolve()))) { _doubt = true; return; }
        }
        Look(glyph, own ?? ofFont);
    }

    // The font that is there, if it is one of those looked for.
    private Font? Follow(PdfObject value)
    {
        // It leads to nothing but its own parts, and is made for this document alone.
        if (value is PdfRef { IsFontNotMadeYet: true }) return null;
        var there = value.Resolve();
        Visit(there);
        if (there is not PdfDictionary dictionary || !_fonts.TryGetValue(dictionary, out var font)) return null;
        if (value is PdfRef name) _named[name] = dictionary;
        // Written where it is, in what holds it.
        else font.Whole = true;
        return font;
    }

    private void Visit(PdfObject value)
    {
        if (value is PdfDictionary or PdfArray or PdfStream && _seen.Add(value)) _todo.Push(value);
    }

    private void OfPage(PdfDictionary page)
    {
        var resources = page.GetDict("Resources");
        // Nothing is around a page that could lend it a font: content that has none of them is not read.
        bool uses = false;
        if (resources?.GetDict("Font") is { } list && !_hasOurs.TryGetValue(list, out uses))
            _hasOurs[list] = uses = list.Entries.Values.Any(font => Ours(font) is not null);
        if (uses && page.Get("Contents") is PdfStream or PdfArray) Look(page.Get("Contents")!, resources);
        else if (uses) _lists.Add(resources!.GetDict("Font")!);
    }

    // One that is not made yet is none of them, and is not to be made for this.
    private Font? Ours(PdfObject font) => font is not PdfRef { IsFontNotMadeYet: true } && font.Resolve() is PdfDictionary one ? _fonts.GetValueOrDefault(one) : null;

    private void Look(PdfObject content, PdfDictionary? resources)
    {
        // Many files have each content in an array by itself.
        if (content is PdfArray { Count: 1 } single && single.Items[0].Resolve() is PdfStream only) content = only;
        var fonts = resources?.GetDict("Font");
        if (_doubt || !_looked.Add((content, fonts))) return;
        if (fonts is not null) _lists.Add(fonts);
        if (!_read.TryGetValue(content, out var shown)) _read[content] = shown = Read(content);
        if (shown is null) { _doubt = true; return; }
        foreach (var (name, text) in shown.ByFont)
        {
            // Without a font that can be there, a viewer goes on with another.
            if (fonts?[name] is not { } set || !IsFont(set) || Ours(set) is var font && font is not null && text.Unclear) { _doubt = true; return; }
            font?.Shown.Add(text);
        }
    }

    private readonly HashSet<PdfObject> _areFonts = new(ReferenceEqualityComparer.Instance);

    private bool IsFont(PdfObject value)
    {
        if (value is PdfRef { IsFontNotMadeYet: true }) return true;
        if (value.Resolve() is not PdfDictionary font) return false;
        if (_areFonts.Contains(font)) return true;
        bool sound = font.GetName("Subtype") switch
        {
            "Type0" => font.GetArray("DescendantFonts") is { Count: 1 } inner && inner.Items[0].Resolve() is PdfDictionary && font.ContainsKey("Encoding"),
            "Type1" or "MMType1" or "TrueType" => font.GetName("BaseFont") is not null,
            "Type3" => font.GetDict("CharProcs") is not null,
            _ => false,
        };
        return sound && _areFonts.Add(font);
    }

    private static bool IsOfWord(byte b) => !PdfParser.IsWs(b) && !PdfParser.IsDelim(b);

    private ShownText? Read(PdfObject content)
    {
        var ends = new List<int>();
        if (content is PdfStream stream) return _budget.Unpack(stream) is { } data ? ShownText.Of(data, ends) : null;
        using var together = new MemoryStream();
        foreach (var item in ((PdfArray)content).Items)
        {
            if (item.Resolve() is not PdfStream part || _budget.Unpack(part) is not { } bytes) return null;
            // Nothing is between the two around it either, for those that put nothing between streams.
            if (bytes.Length == 0) continue;
            if (together.Length > 0)
            {
                // Two halves of a word to one viewer are one word to another.
                if (IsOfWord(bytes[0]) && IsOfWord(together.GetBuffer()[together.Length - 1])) return null;
                ends.Add((int)together.Length);
                together.WriteByte((byte)'\n');
            }
            together.Write(bytes);
        }
        return ShownText.Of(together.GetBuffer().AsSpan(0, (int)together.Length), ends);
    }
}

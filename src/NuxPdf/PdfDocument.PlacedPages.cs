using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// Pages drawn on pages (<see cref="PdfGraphics.DrawPage(PdfPage, double, double, double, double)"/>). The content of the
/// page becomes a form, which PDF draws as it draws a picture (ISO 32000-1, 8.10).
/// </summary>
public sealed partial class PdfDocument
{
    /// <summary>What this document has of the pages of one document that were drawn here.</summary>
    private sealed class PlacedPages
    {
        /// <summary>Copies what the pages need. Null when they are pages of this document, which has it.</summary>
        public Importer? Importer;
        /// <summary>For each page its last form, what the page was when it was made, and the form that draws that one as a whole, once it was needed.</summary>
        public readonly Dictionary<PdfPage, (List<object?> Made, PdfRef Form, PdfRef? AsOne)> Forms = new();
        public bool Told;
        /// <summary>Whether it was said that numbers of marked content may have come along.</summary>
        public bool ToldOfNumbers;
        /// <summary>How many annotations the pages that were drawn list, each page counted once.</summary>
        public long Listed;
    }

    /// <summary>
    /// The form that draws a page, one unit wide and high and upright. There is one for a page, however often it is
    /// drawn, until the page is changed: then it gets another, and what was drawn before stays as it was.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="asOne">For a page that is drawn with an opacity: it is to fade as a whole, and not each thing on it by itself.</param>
    /// <returns>
    /// The form, and whether it is to be drawn inside a clip of its unit square. The form cuts off what lies outside the page by itself
    /// (ISO 32000-1, 8.10.2), but some readers do not where it is a transparency group and is drawn turned.
    /// </returns>
    internal (PdfRef Form, bool Clip) FormOf(PdfPage page, bool asOne = false)
    {
        var source = page.Document;
        using var turn = source.TakeTurn();
        bool same = ReferenceEquals(source, this);
        if (!same) source.Security.RequireOwnerAccess("draw its pages on others");
        // What is still being drawn on the page belongs to it, and a box that cannot be drawn by is put right.
        page.Flush();
        page.CheckSize();
        page.CheckContent();
        page.CountContent();
        if (!_placedPages.TryGetValue(source, out var placed))
            _placedPages[source] = placed = new PlacedPages { Importer = same ? null : new Importer(source, this, placing: true) };

        var now = StateOf(page);
        bool first = !placed.Forms.ContainsKey(page);
        if (!placed.Forms.TryGetValue(page, out var last) || !last.Made.SequenceEqual(now))
        {
            source.BeginNumbers();
            var content = ContentOfForm(page);
            var form = new PdfDictionary();
            form.Set("Type", "XObject");
            form.Set("Subtype", "Form");
            var (x, y, w, h) = (page.Box.X, page.Box.Y, page.Box.Width, page.Box.Height);
            form["BBox"] = new PdfArray(x, y, x + w, y + h);
            form["Matrix"] = page.Rotation switch
            {
                90 => new PdfArray(0, -1 / w, 1 / h, 0, -y / h, (x + w) / w),
                180 => new PdfArray(-1 / w, 0, 0, -1 / h, (x + w) / w, (y + h) / h),
                270 => new PdfArray(0, 1 / w, -1 / h, 0, (y + h) / h, -x / w),
                _ => new PdfArray(1 / w, 0, 0, 1 / h, -x / w, -y / h),
            };
            if (placed.Importer is { } importer) importer.BringForForm(page, form, UsedBy(page, content));
            else ShareWithForm(page, form, UsedBy(page, content));
            last = placed.Forms[page] = (now, new PdfRef(content.With(form)), null);
            if (source.EndNumbers() is { } why && !placed.ToldOfNumbers)
            {
                placed.ToldOfNumbers = true;
                _log.Note(PdfWarningKind.StreamNotDecoded, PdfWarningLog.Say(
                    $"{IO.Filters.Capital(InWords(page))} was drawn on a page, and numbers of marked content (/MCID) may still be in what was drawn: {why} It looks as it should, but a screen reader may take it for other content of the page that has a tag. This is said once for each document that pages are drawn from."));
            }
        }
        // Once the page is here: one that was refused has brought nothing, and asks for no protection.
        if (!same) Security.Receives(source.Security);
        if (first && !placed.Told) source.RefuseTooManyListed(placed.Listed += AnnotationsListedBy(page));
        if (!placed.Told && VisibleAnnotationsOf(page) is > 0 and var left)
        {
            placed.Told = true;
            _log.Note(PdfWarningKind.AnnotationsNotDrawn, PdfWarningLog.Say(
                $"{IO.Filters.Capital(InWords(page))} was drawn on a page without {left:N0} thing{(left == 1 ? "" : "s")} that a viewer shows on it: stamps, comments and form fields lie on top of a page and are no part of its content. Flatten the form of its document first to have the fields drawn too, or copy the whole page with {nameof(ImportPages)}. This is said once for each document that pages are drawn from."));
        }
        // A page that is a transparency group by itself, as those of many programs are, needs nothing for that.
        // A second group around it would keep what blends on it from what is beneath the page.
        if ((last.Form.Value as PdfStream)?.Dictionary.GetDict("Group")?.GetName("S") == "Transparency") return (last.Form, true);
        if (!asOne) return (last.Form, false);
        if (last.AsOne is null) placed.Forms[page] = last = last with { AsOne = new PdfRef(AsOne(last.Form)) };
        return (last.AsOne!, false);
    }

    /// <summary>
    /// A form that does nothing but draw the form of a page, and is a transparency group: the opacity it is drawn with holds for the result,
    /// and inside it begins at 1 (ISO 32000-1, 11.6.6). The form of the page itself is no group, as it has to draw the same as ever without
    /// an opacity. The group is not isolated, so that a page that blends with what is beneath it does so here too.
    /// </summary>
    private static PdfStream AsOne(PdfRef page)
    {
        var form = new PdfDictionary();
        form.Set("Type", "XObject");
        form.Set("Subtype", "Form");
        form["BBox"] = new PdfArray(0, 0, 1, 1);
        form["Resources"] = new PdfDictionary { ["XObject"] = new PdfDictionary { ["UbP1"] = page } };
        var group = new PdfDictionary();
        group.Set("Type", "Group");
        group.Set("S", "Transparency");
        form["Group"] = group;
        return PdfStream.Create("/UbP1 Do"u8.ToArray(), compress: false, dict: form);
    }

    private string InWords(PdfPage page)
    {
        string which = page.Document.PlaceOf(page) is var place and >= 0 ? PdfWarningLog.Say($"page {place + 1}") : "a page that was removed";
        return which + (ReferenceEquals(page.Document, this) ? " of this document" : " of another document");
    }

    /// <summary>
    /// What the form of a page is made of, to compare: the content, the resources and each kind of them, the box, the
    /// rotation and the group, by reference; and which layers its document shows, and how often this one lost some.
    /// </summary>
    private List<object?> StateOf(PdfPage page)
    {
        var state = new List<object?> { page.Box, page.Rotation, page.Dict["Group"], page.Dict["Contents"], LayerRemovals };
        if (page.Document.CatalogAsItIs.ContainsKey("OCProperties")) state.Add(LayerSettings.Of(page.Document));
        foreach (var item in page.Streams().Items)
        {
            state.Add(item);
            if (item.Resolve() is PdfStream stream) { state.Add(stream); state.Add(stream.RawData); }
        }
        if (page.Dict.GetDict("Resources") is { } resources)
        {
            bool asOpened = page.Document.AsOpened;
            var entries = StateOf(resources, asOpened);
            state.Add(entries);
            foreach (var (_, kind) in entries)
                if (kind.Resolve() is PdfDictionary names) state.Add(StateOf(names, asOpened));
        }
        return state;
    }

    // The entries of each list of resources of a page that was drawn on another. Pages can share a long list: it is kept once.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PdfDictionary, KeyValuePair<string, PdfObject>[]> _listStates = new();

    /// <summary>
    /// The entries of a list, the same array for as long as nothing in the list changed. A name that the library has added
    /// since is no change: what is drawn on a page adds names to a list that other pages may share, and a page that uses
    /// a new name has new content as well.
    /// </summary>
    /// <param name="list">The list.</param>
    /// <param name="asOpened">Its document is as it was opened, so nothing in it has changed.</param>
    private KeyValuePair<string, PdfObject>[] StateOf(PdfDictionary list, bool asOpened)
    {
        if (_listStates.TryGetValue(list, out var known))
        {
            if (asOpened) return known;
            int same = 0, added = 0;
            foreach (var (key, value) in list.Entries)
            {
                if (same < known.Length && ReferenceEquals(known[same].Value, value) && known[same].Key == key) same++;
                else if (IsNameOfTheLibrary(key, value)) added++;
                else break;
            }
            if (same == known.Length && same + added == list.Entries.Count) return known;
        }
        known = [.. list.Entries];
        _listStates.AddOrUpdate(list, known);
        return known;
    }

    /// <summary>Whether an entry can be one that <see cref="Register"/> has made, or a kind of resources that was made for it.</summary>
    private static bool IsNameOfTheLibrary(string key, PdfObject value) => value is PdfRef ? key.StartsWith("Ub", StringComparison.Ordinal)
        : value is PdfDictionary kind && key is "Font" or "XObject" or "ExtGState" or "Properties" && kind.Entries.All(entry => entry.Value is PdfRef && IsNameOfTheLibrary(entry.Key, entry.Value));

    /// <summary>The content of a page, unpacked, that closes what it opens and restores no more than it saved, so that it reaches nothing outside its form.</summary>
    private FormContent ContentOfForm(PdfPage page)
    {
        var streams = page.Streams();
        // Content that other pages have too is put in as it was packed for the first of them.
        var read = page.ReadContent(streams, 0, streams.Count, out var unread, without: true);
        if (read is { } less && less.Parts.Exists(part => part.Shared is not null))
        {
            if (WithShared(page, streams, less) is { } made) return made;
            read = page.ReadContent(streams, 0, streams.Count, out unread, onceMore: true);
        }
        if (read is not { } all)
            throw new PdfNotSupportedException(
                $"{IO.Filters.Capital(InWords(page))} cannot be drawn on another page, because its content could not be read: {unread!.Value.Why} {nameof(ImportPages)} copies the page as it is, without reading its content.", unread.Value.Cause);
        return Whole(all.Data, page.Document);
    }

    private static FormContent Whole(MemoryStream data, PdfDocument source)
    {
        var d = data.GetBuffer().AsSpan(0, (int)data.Length);
        var end = ContentEnd.Of(d);
        // Whether the page is content or decoration is said where it is drawn. Decoration inside a tagged figure is an
        // error of PDF/UA, so what the page marks as decoration is marked as nothing in particular, in as many bytes.
        foreach (int at in end.Artifacts) "Span    "u8.CopyTo(d[at..]);
        end.TakeNumbersOut(d);
        if (end.NumbersInDoubt) source._numbersLeft ??= InDoubt;
        using var content = new MemoryStream(d.Length + end.Closing.Length + 2 * (end.Unclosed + end.Doubtful + end.ExtraRestores.Count) + 1);
        ContentEnd.Repeat(content, "q "u8, end.Doubtful);
        end.WriteBalanced(content, d, 0, d.Length);
        content.Write(end.Closing);
        ContentEnd.Repeat(content, "Q "u8, end.Unclosed);
        return new(content.ToArray(), [], null);
    }

    /// <summary>The content of the form of a page.</summary>
    /// <param name="Data">The content, without what other pages have too.</param>
    /// <param name="OfShared">The names in that.</param>
    /// <param name="Packed">All of the content, packed, where it was put together from parts.</param>
    private sealed record FormContent(byte[] Data, List<(HashSet<string> All, long Cost)> OfShared, List<IO.Filters.Packed>? Packed)
    {
        public PdfStream With(PdfDictionary form) => Packed is null ? PdfStream.Create(Data, dict: form) : PdfStream.OfParts(form, Packed);
    }

    /// <summary>The same as <see cref="Whole"/> for content of which parts were left out. Null when they cannot be, or when that is no less work.</summary>
    private static FormContent? WithShared(PdfPage page, PdfArray streams, (MemoryStream Data, List<(int Index, int Start, int Length, bool Damaged, SharedContent? Shared)> Parts) read)
    {
        var d = read.Data.GetBuffer().AsSpan(0, (int)read.Data.Length);
        var end = ContentEnd.Of(d);
        if (end.DoubtsImages) return null;
        foreach (int at in end.Artifacts) "Span    "u8.CopyTo(d[at..]);
        end.TakeNumbersOut(d);
        var source = page.Document;
        var parts = new List<IO.Filters.Packed>();
        var names = new List<(HashSet<string>, long)>();
        using var own = new MemoryStream();
        int packed = 0;
        void Pack()
        {
            if (own.Length > packed) parts.Add(IO.Filters.DeflatePart(own.GetBuffer().AsSpan(packed, (int)own.Length - packed)));
            packed = (int)own.Length;
        }
        ContentEnd.Repeat(own, "q "u8, end.Doubtful);
        foreach (var part in read.Parts)
        {
            if (part.Shared is { } shared)
            {
                var stream = (PdfStream)streams.Items[part.Index].Resolve();
                if (shared.InForm is not { } inForm)
                {
                    // Once for all pages. It was read without damage before.
                    byte[] data = IO.Filters.Decode(stream, IO.DecodeLimit.Here(stream, int.MaxValue), out _, out _);
                    if (UsedResources.NamesIn(data) is not { } found) { shared.ByItself = false; return null; }
                    var alone = ContentEnd.Of(data);
                    foreach (int at in alone.Artifacts) "Span    "u8.CopyTo(data.AsSpan(at));
                    alone.TakeNumbersOut(data);
                    if (alone.ExtraRestores.Count > 0)
                    {
                        using var with = new MemoryStream(data.Length + 2 * alone.ExtraRestores.Count);
                        alone.WriteBalanced(with, data, 0, data.Length);
                        data = with.ToArray();
                    }
                    shared.InForm = inForm = (IO.Filters.DeflatePart(data), found);
                }
                if (read.Parts.Count > 1 && !source.TakeSharedInForm(inForm.Data.Data.Length))
                    throw new PdfNotSupportedException(PdfWarningLog.Say($"The pages of a document share their content, and drawn on other pages it takes more than {MostSharedInForms:N0} bytes, as each of them gets a copy. NuxPdf stops there, because a file can be made to use up memory this way. {nameof(ImportPages)} copies the pages with one copy of what they share. Or draw them in parts, each from the document opened anew and into a document of its own, which is saved before the next."));
                if (source.ContentReadAgainIsTooMuch) return null;
                Pack();
                parts.Add(inForm.Data);
                names.Add(inForm.Names);
            }
            else end.WriteBalanced(own, d, part.Start, part.Start + part.Length);
            own.WriteByte((byte)'\n');
        }
        own.Write(end.Closing);
        ContentEnd.Repeat(own, "Q "u8, end.Unclosed);
        Pack();
        return new(own.ToArray(), names, parts);
    }

    /// <summary>
    /// What the form of a page takes of a kind of the page's resources: what its content can use, as pages can share one
    /// list, and the rest would come along with what other pages show. All of it where that cannot be told.
    /// </summary>
    private Func<string, PdfDictionary, PdfDictionary> UsedBy(PdfPage page, FormContent content)
    {
        var resources = page.Dict.GetDict("Resources") ?? new PdfDictionary();
        var used = page.Document.UsedBy(page.Dict, resources, annotations: false, () =>
        {
            // Pages can draw one form, such as a background. The names in it are read once; what they lead to is looked up for each
            // page, as a name that the form has not itself is one of the page.
            var read = page.Document._namesInForms = page.Document.AsOpened ? page.Document.ContentRead() : new UsedResources();
            var users = read.Of(resources);
            users.Content(content.Data);
            foreach (var names in content.OfShared)
            {
                // Pages that share the content but not the list look its names up again each.
                page.Document.ReadContentAgain(32 * names.Cost);
                users.Content(names);
            }
            return users;
        });
        if (used.Doubt is { } doubt) page.Document.CannotTell(doubt, this);
        return (kind, all) => used.Doubt is null && UsedResources.Kinds.Contains(kind) ? used.Only(all) ?? all : all;
    }

    /// <summary>Tells that everything was kept because it cannot be told what is used. A document that was opened in strict mode refuses.</summary>
    /// <param name="doubt">Why it cannot be told.</param>
    /// <param name="into">The document that everything was kept in.</param>
    internal void CannotTell(string doubt, PdfDocument into)
    {
        if (_log.Strict) _log.Add(PdfWarningKind.StreamNotDecoded, UsedResources.Kept(doubt));
        into._log.Note(PdfWarningKind.StreamNotDecoded, UsedResources.Kept(doubt), isRepair: true);
    }

    // For the pages of this document that are drawn on others of it.
    private readonly LongLists _longLists = new(shareInner: true);

    /// <summary>Gives a form the resources of a page of the same document. The two lists of names are its own: what is drawn on the page later adds to them, and could be this very form.</summary>
    private void ShareWithForm(PdfPage page, PdfDictionary form, Func<string, PdfDictionary, PdfDictionary> used)
    {
        var resources = new PdfDictionary();
        var met = new Dictionary<PdfObject, PdfObject>(ReferenceEqualityComparer.Instance);
        foreach (var (key, value) in page.Dict.GetDict("Resources")?.Entries ?? [])
        {
            // What stands in the entries is not copied, so it does not matter whether it changed.
            var kind = value.Resolve() as PdfDictionary;
            var taken = _longLists.Once(kind ?? value, kind is null ? value : used(key, kind), 0, AsOpened);
            bool any = false;
            // A form that draws itself is changed in any case, and only where there are numbers is that kept.
            if (WithoutNumbers(key, taken, met, 0, ref any) is var without && any) taken = without;
            resources[key] = kind is not null && taken is PdfDictionary names ? new PdfDictionary(names) : taken;
        }
        form["Resources"] = resources;
        form["Group"] = page.Dict["Group"];
        // The page may have been removed, and a save have taken its layers out of the settings.
        if (LayersTakenOut.Count > 0) new Importer(this, this, placing: true).EnterLayersAgain(form);
    }

    private static int AnnotationsListedBy(PdfPage page)
    {
        try { return page.Dict.GetArray("Annots")?.Count ?? 0; }
        // As below.
        catch (PdfFormatException e) when (!e.IsRefusal) { return 0; }
        catch (PdfNotSupportedException) { return 0; }
    }

    /// <summary>
    /// How many annotations of a page a viewer shows and the drawn page lacks. A link shows nothing but a frame, and a
    /// pop-up belongs to its comment. A field counts when it shows a value or has a border or a background. Comments and
    /// shapes without an appearance are drawn by the viewer itself.
    /// </summary>
    private static int VisibleAnnotationsOf(PdfPage page)
    {
        int count = 0;
        try
        {
            foreach (var item in page.Dict.GetArray("Annots")?.Items ?? [])
            {
                if (item.Resolve() is not PdfDictionary annotation || annotation.GetName("Subtype") is not { } kind || kind is "Link" or "Popup") continue;
                // Hidden (2), or neither on the screen (32) nor in print (4).
                int flags = annotation.GetInt("F");
                if ((flags & 2) != 0 || (flags & 36) == 32 || PdfPage.UsableBox(annotation, "Rect") is null) continue;
                var normal = annotation.GetDict("AP")?.Get("N");
                string? state = annotation.GetName("AS");
                bool drawn = (normal is PdfDictionary states && state is not null ? states.Get(state) : normal) is PdfStream;
                if (kind == "Widget") drawn = drawn && (state is not (null or "Off") || annotation.GetDict("MK") is { Entries.Count: > 0 }) || state is null && HasValue(annotation);
                else drawn |= normal is null && kind is "Text" or "FreeText" or "Line" or "Square" or "Circle" or "Polygon" or "PolyLine" or "Ink"
                    or "Highlight" or "Underline" or "Squiggly" or "StrikeOut" or "FileAttachment";
                if (drawn) count++;
            }
        }
        // Damage in an annotation, of a source in strict mode, is no reason to refuse the page, which is drawn without it.
        catch (PdfFormatException) { }
        catch (PdfNotSupportedException) { }
        return count;
    }

    private static bool HasValue(PdfDictionary field)
    {
        for (int up = 0; field is not null && up < 100; up++, field = field.GetDict("Parent")!)
            if (field.Get("V") is { } value) return value is not (PdfString { Bytes.Length: 0 } or PdfArray { Count: 0 });
        return false;
    }

    /// <summary>
    /// The importer that brings what a page draws with when it is drawn on another. It imports no page, so by the rules of <see cref="Importer"/>
    /// no page, annotation or field comes along, whatever names it. What else is of the source as a document and
    /// not drawn stays behind too, where damaged or careless files name it among their resources.
    /// </summary>
    private sealed partial class Importer
    {
        /// <summary>For an importer of this kind, and null in any other: what the catalog and the trailer of the source name, and so is no resource.</summary>
        private readonly HashSet<PdfObject>? _stays;

        public Importer(PdfDocument source, PdfDocument target, bool placing) : this(source, target)
        {
            if (placing) _stays = new(ReferenceEqualityComparer.Instance);
        }

        /// <summary>Copies the resources and the group of a page into its form.</summary>
        public void BringForForm(PdfPage page, PdfDictionary form, Func<string, PdfDictionary, PdfDictionary> used)
        {
            try { FillForm(page, form, used); }
            catch (PdfFormatException refusal) when (refusal.IsRefusal)
            {
                if (OfAnotherPage([page.Dict], refusal) is { } told) throw told;
                throw;
            }
        }

        private void FillForm(PdfPage page, PdfDictionary form, Func<string, PdfDictionary, PdfDictionary> used)
        {
            bool layersLeft = Begin();
            Read();
            CountLists([]);
            _pagesHere = [page.Dict];
            _stays!.Clear();
            // By reference where they are references: nothing is read for this.
            foreach (var value in _source.CatalogAsItIs.Entries.Values.Concat(_source.TrailerAsItIs.Entries.Values))
                if (value is PdfRef or PdfDictionary) _stays.Add(value);
            _stays.Add(_source.CatalogAsItIs);
            // What a call that was refused left behind. If this one needs it, it is asked for again.
            Drain(needed: false);
            // The resources and each kind of them are made anew for every form: they may have grown since the last.
            form["Resources"] = page.Dict["Resources"] is { } theirs && Comes(theirs) is PdfDictionary list ? ListOf(list, "Resources", used) : new PdfDictionary();
            if (page.Dict["Group"] is { } group) form["Group"] = CopyInto(page.Dict, group);
            Drain();
            End([form], layersLeft);
        }

        // What a page is drawn with is made of these entries, by the format (ISO 32000-1, 7.3.8, 7.4, 7.10, 8.4 to 8.11, 9.6
        // to 9.10 and 11.4 to 11.6), and of lists of names, for which see ListOf. Nothing else of a dictionary comes along, so
        // what the source holds as a document stays behind whether or not it says what it is.
        private static readonly System.Collections.Frozen.FrozenSet<string> Drawn = System.Collections.Frozen.FrozenSet.ToFrozenSet((
            "Type Subtype Name " +
            // Streams and their filters; the short names are those that viewers also read in a picture.
            "Length Filter DecodeParms DL DP Predictor Colors Columns EarlyChange K EndOfLine EncodedByteAlign Rows EndOfBlock BlackIs1 DamagedRowsBeforeError JBIG2Globals ColorTransform FFilter FDecodeParms " +
            // Pictures, forms and groups.
            "Width Height ColorSpace BitsPerComponent Intent ImageMask Mask Decode Interpolate Alternates Image DefaultForPrinting SMask SMaskInData Matte OC W H CS BPC IM D I " +
            "FormType BBox Matrix Group S Level1 " +
            // Patterns, shadings, functions and color spaces.
            "PatternType PaintType TilingType XStep YStep Shading ExtGState ShadingType Background AntiAlias Function Domain Coords Extend BitsPerCoordinate BitsPerFlag VerticesPerRow " +
            "FunctionType Range Size BitsPerSample Order Encode C0 C1 N Functions Bounds WhitePoint BlackPoint Gamma Alternate Process Components MixingHints PrintingOrder " +
            // States, soft masks and halftones.
            "LW LC LJ ML RI OP op OPM Font BG BG2 UCR UCR2 TR TR2 HT HTO HTP FL SM SA BM CA ca AIS TK UseBlackPtComp G BC " +
            "HalftoneType HalftoneName Frequency Angle SpotFunction AccurateScreens TransferFunction Xsquare Ysquare Width2 Height2 " +
            // Fonts.
            "BaseFont FirstChar LastChar Widths FontDescriptor Encoding ToUnicode BaseEncoding Differences DescendantFonts CIDSystemInfo Registry Ordering Supplement DW DW2 W2 CIDToGIDMap " +
            "FontBBox FontMatrix FontName FontFamily FontStretch FontWeight Flags ItalicAngle Ascent Descent Leading CapHeight XHeight StemV StemH AvgWidth MaxWidth MissingWidth " +
            "FontFile FontFile2 FontFile3 CharSet Style Panose Lang CIDSet Length1 Length2 Length3 CMapName WMode UseCMap " +
            // Layers, and what a mark in the content says of the text in it, without the number of its tag (/MCID), which stays behind.
            "OCGs P VE Usage CreatorInfo Creator Language Preferred Export ExportState Zoom min max Print PrintState View ViewState PageElement User ActualText Alt E").Split(' '), StringComparer.Ordinal);

        // Lists of resources: a list by its name, or by the reference to it. More than one form can have the same.
        private readonly Dictionary<(PdfRef From, string Kind), PdfRef> _listsCopied = new();

        /// <summary>The copy of an entry of something that a page is drawn with, or null for one that draws nothing.</summary>
        private PdfObject? WhatDraws(PdfDictionary holder, string key, PdfObject value)
        {
            // A halftone made of one for each colorant, by the names of these, which can be any.
            bool ofColorants = holder["HalftoneType"] is PdfNumber { Value: 5 };
            if (ofColorants && value.Resolve() is var part && ((part as PdfStream)?.Dictionary ?? part as PdfDictionary)?.ContainsKey("HalftoneType") == true) return Copy(value);
            if (key is "Resources" or "CharProcs" or "Colorants" or "Solidities" or "DotGain" or "FD")
            {
                if (value is PdfRef known && _listsCopied.TryGetValue((known, key), out var copied)) return copied;
                bool refused = true;
                PdfRef? place = null;
                try
                {
                    PdfObject? copy = null;
                    if (Comes(value) is PdfDictionary list)
                    {
                        // Its place first: a font in it can name the list again.
                        if (value is PdfRef from) _listsCopied[(from, key)] = place = new PdfRef(PdfNull.Instance);
                        copy = ListOf(list, key);
                        if (place is not null) { place.Value = copy; copy = place; }
                    }
                    refused = false;
                    return copy;
                }
                // As in Enter: a later call that leads here is refused as well, and finds no empty list.
                finally { if (refused) { if (place is not null) _listsCopied.Remove(((PdfRef)value, key)); NotFilled(); } }
            }
            // The short name of the filters, or a file outside, which is named by a string or a dictionary.
            if (key == "F") return value is PdfName || value is PdfArray { Items: var filters } && filters.TrueForAll(filter => filter is PdfName) ? Copy(value) : null;
            return Drawn.Contains(key) ? Copy(value) : null;
        }

        /// <summary>The copy of a list of names, with those that lead to something of its kind.</summary>
        /// <param name="list">The list.</param>
        /// <param name="kind">Its name: Resources, a kind of these, or one of the lists of names in a font, its descriptor or a color space.</param>
        /// <param name="used">For the resources of a page: what the page uses of a kind. Every kind is copied into a new list, but a long one once for all pages that use the same of it.</param>
        private PdfDictionary ListOf(PdfDictionary list, string kind, Func<string, PdfDictionary, PdfDictionary>? used = null)
        {
            Enter(list, list.Entries.Count);
            var copy = new PdfDictionary();
            foreach (var (name, value) in list.Entries)
            {
                if (kind == "Resources" && name is "Font" or "XObject" or "Pattern" or "Shading" or "ExtGState" or "ColorSpace" or "Properties")
                {
                    if (used is null && value is PdfRef from && _listsCopied.TryGetValue((from, name), out var known)) { copy[name] = known; continue; }
                    if (Comes(value) is not PdfDictionary names) continue;
                    var taken = used is null ? value : _long.Once(names, used(name, names), _source.Touches, _source.AsOpened);
                    if (used is not null && taken is PdfRef one && _listsCopied.TryGetValue((one, name), out known)) { copy[name] = known; continue; }
                    var made = ListOf(used is null ? names : (PdfDictionary)taken.Resolve(), name);
                    copy[name] = taken is not PdfRef where ? made : _listsCopied[(where, name)] = new PdfRef(made);
                    continue;
                }
                var what = Comes(value);
                var entries = what as PdfDictionary ?? (what as PdfStream)?.Dictionary;
                bool fits = kind switch
                {
                    "Resources" => name == "ProcSet" && what is PdfArray or PdfName,
                    "Font" => what is PdfDictionary && (entries!.ContainsKey("Subtype") || entries.ContainsKey("BaseFont")),
                    "XObject" => what is PdfStream && (entries!.GetName("Subtype") is "Form" or "Image" or "PS" || !entries.ContainsKey("Subtype") && (entries.ContainsKey("BBox") || entries.ContainsKey("Width"))),
                    "Pattern" => entries?.ContainsKey("PatternType") == true,
                    "Shading" => entries?.ContainsKey("ShadingType") == true,
                    "ColorSpace" or "Colorants" => what is PdfName or PdfArray,
                    "Properties" or "ExtGState" or "FD" => what is PdfDictionary,
                    "CharProcs" => what is PdfStream,
                    _ => what is not null,
                };
                if (fits) copy[name] = Copy(used is null ? value : _long.Once(value, value, _source.Touches, _source.AsOpened));
            }
            _depth--;
            return copy;
        }

        /// <summary>What an entry leads to, or null for something that may not come along: by the rules of <see cref="Drain"/>, or because it says that it belongs to the source as a document.</summary>
        private PdfObject? Comes(PdfObject entry)
        {
            for (int steps = 0; entry is PdfRef at && steps < PdfObject.LongestChain; steps++, entry = at.Value)
                if (_stays!.Contains(at) || (Elsewhere(at) && at.Resolve() is PdfDictionary annotation && IsAnnotation(annotation))) return null;
            return entry is PdfRef or PdfNull || StaysBehind(entry) || (entry is PdfDictionary dict && (IsPage(dict) || IsKnown(dict))) ? null : entry;
        }

        /// <summary>
        /// Whether something is the catalog of the source, or says that it is something of it as a document. The type of
        /// the value tells, not the name it goes by: a picture can be named Metadata. It is asked of lists of names too,
        /// where /Type can be the name of a font or a color space, but never holds one of these words.
        /// </summary>
        private bool StaysBehind(PdfObject value) => value switch
        {
            PdfStream stream => stream.Dictionary.GetName("Type") is "EmbeddedFile" or "Metadata",
            PdfDictionary dict => _stays!.Contains(dict) || dict.GetName("Type") is "Catalog" or "StructTreeRoot" or "StructElem" or "Outlines" or "Filespec" or "Annot",
            _ => false,
        };

        /// <summary>
        /// Whether something is a tag that does not say so: it has a kind and a parent. Not to be asked of a list of names,
        /// in which S and P are two names like any other (a Type 3 font has a glyph for each letter).
        /// </summary>
        private static bool IsTag(PdfObject value) => value is PdfDictionary dict && dict.GetName("S") is not null && dict["P"]?.Resolve() is PdfDictionary;

        /// <summary>For a page of the target itself: enters the layers that it leads to and that a save took out of the settings.</summary>
        public void EnterLayersAgain(PdfDictionary form)
        {
            _target.CatalogAsItIs.GetOrCreateDict("OCProperties");
            ReadLayers();
            EnterLayers([form], left: false);
            // No layers in this page after all.
            if (_target.CatalogAsItIs.GetDict("OCProperties") is { Entries.Count: 0 }) _target.CatalogAsItIs.Remove("OCProperties");
        }
    }
}

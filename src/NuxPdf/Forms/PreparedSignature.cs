using System.Globalization;
using System.Text;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf.Forms;

/// <summary>What a signature says, and where it goes.</summary>
/// <param name="Name">Who signs, as the certificate has it.</param>
/// <param name="Room">The most bytes that the message with the signature can take.</param>
internal sealed record SignatureWanted(string Name, int Room)
{
    public string? Password { get; init; }
    public string? Reason { get; init; }
    public string? Location { get; init; }
    /// <summary>An empty signature field of the file, or the name of a new one. Null for a new one with a name made here.</summary>
    public string? FieldName { get; init; }
    /// <summary>The page of a new field, and where it shows there; null where it does not show.</summary>
    public int PageIndex { get; init; }
    public PdfRect? Area { get; init; }
    public Action<PdfGraphics, PdfSize>? Draw { get; init; }
}

/// <summary>
/// NUXPDF-192. A file to which a signature field and room for a signature were added, after the bytes that were given.
/// NuxPdf.Signing makes the signature. The file is given out by <see cref="Finish"/> alone, once it was read back.
/// </summary>
/// <remarks>
/// It reads the file strictly and for itself, not as a <see cref="PdfDocument"/>, which changes things on its own. It
/// changes the objects it names: the page, the catalog, the form, the field, and the flags of the fields that the field
/// locks. No others can come into the file.
/// </remarks>
internal sealed class PreparedSignature
{
    internal const string SaveFirst = " If the file has no signature yet: open it with PdfDocument.Open, save it, look at it, and sign the saved file.";
    internal const string CannotSign = " So the file cannot be signed as it is.";
    private const string FlattenFirst = " If the file has no signature yet: open it with PdfDocument.Open, make its fields part of the pages with Form.Flatten, save it, and sign the saved file.";
    private const int RangeLength = 40;

    private readonly byte[] _original;
    private readonly string _password;
    private readonly PdfReader _file;
    private readonly HashSet<PdfRef> _changed = new(ReferenceEqualityComparer.Instance);
    private readonly PdfRoom _range = new(RangeLength), _value;
    // All of them, and those of the fields that the form lists.
    private readonly (int All, int Listed) _signaturesBefore;
    private readonly string _field;
    // The fields that the signature locks and that could be filled in so far, or places of them. Nothing but their flags changes.
    private readonly HashSet<PdfRef> _nowReadOnly = new(ReferenceEqualityComparer.Instance);
    private readonly Locks _earlier = new();
    private int _looked;
    private long _names;
    private readonly byte[] _whole;

    /// <summary>What is to be signed: the whole file but the value of the signature, with the brackets around it.</summary>
    public byte[] Content { get; }

    /// <exception cref="PdfFormatException">The file is damaged at a place that has to be read or changed.</exception>
    /// <exception cref="PdfPasswordException">The password is missing or wrong, or the file does not permit signing.</exception>
    /// <exception cref="PdfNotSupportedException">A signature cannot be added to this file: an earlier one forbids it, or it would not hold.</exception>
    /// <exception cref="InvalidOperationException">What was asked for does not fit the file: a field that is signed, a page it does not have.</exception>
    public PreparedSignature(byte[] pdf, SignatureWanted wanted)
    {
        _original = pdf;
        _password = wanted.Password ?? "";
        _value = new PdfRoom(2 * wanted.Room + 2);
        try
        {
            try { _file = new PdfReader(pdf, _password, new PdfWarningLog(strict: true), noteKeysTwice: true); }
            catch (PdfPasswordException) when (_password.Length == 0)
            {
                throw new PdfPasswordException("This PDF is password protected, and without the password it cannot be signed. Give the signer its Password.");
            }
            if (PdfOutput.WhyNotAppend(_file) is { } why) throw new PdfNotSupportedException($"This file cannot be signed as it is: {why}." + SaveFirst);
            (_field, _signaturesBefore, var drawing) = Add(wanted);
            _changed.UnionWith(PdfOutput.PackedOnTheWayToTheCatalog(_file));
            RequireKeysOnce(_file.Trailer, "The trailer");
            foreach (var one in _changed) RequireKeysOnce(one.Value, FormattableString.Invariant($"Object {one.Number}"));
            var to = new ChunkedBuffer();
            PdfOutput.Append(to, _file, _changed, drawing);
            _whole = to.ToArray();
        }
        // What is needed is read when it is needed, and strictly: a file is refused where it is damaged at a place that signing touches.
        catch (PdfFormatException e) { throw new PdfFormatException("The file is damaged, and a signature can be added only to one that is in order. " + e.Message + SaveFirst, e); }

        long after = _value.At + _value.Length;
        string range = FormattableString.Invariant($"[0 {_value.At} {after} {_whole.Length - after}]");
        if (range.Length > _range.Length) throw new InvalidOperationException("The byte range does not fit into its room.");
        Encoding.ASCII.GetBytes(range).CopyTo(_whole, _range.At);
        Content = new byte[_whole.Length - _value.Length];
        _whole.AsSpan(0, (int)_value.At).CopyTo(Content);
        _whole.AsSpan((int)after).CopyTo(Content.AsSpan((int)_value.At));
    }

    // ---- what is added -----------------------------------------------------------------------------------

    private (string Field, (int, int) SignaturesBefore, PdfReader? Drawing) Add(SignatureWanted wanted)
    {
        var catalogRef = (PdfRef)_file.Trailer["Root"]!;
        while (catalogRef.Value is PdfRef next) catalogRef = next;
        var catalog = Dictionary(catalogRef, "the catalog");
        var form = catalog.GetDict("AcroForm");
        var fields = new FieldWalk(_file, form).Fields;
        var signatures = Signatures(_file, catalog, fields);
        var into = wanted.FieldName is null ? null : fields.Find(field => field.Name == wanted.FieldName);
        RequireTheRight(into is not null);
        RequireAllowed(signatures, catalog.GetDict("Perms")?.GetDict("DocMDP"), into, wanted.FieldName);
        if (into is null && wanted.FieldName is not null) RequireNoEmptyField(fields, wanted.FieldName);
        RequireSettledContent(catalog, form);

        _language = catalog.GetText("Lang");
        var now = DateTimeOffset.Now;
        var signature = new PdfDictionary();
        signature.Set("Type", "Sig");
        signature.Set("Filter", "Adobe.PPKLite");
        signature.Set("SubFilter", "ETSI.CAdES.detached");
        // Before everything that has text of the caller's: a reader that looks for the first of them finds the right ones.
        signature["ByteRange"] = _range;
        signature["Contents"] = _value;
        signature["M"] = new PdfString(Encoding.ASCII.GetBytes("D:" + now.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z"));
        signature.SetText("Name", wanted.Name);
        signature.SetText("Reason", wanted.Reason);
        signature.SetText("Location", wanted.Location);

        var before = (signatures.Count, Listed(fields));
        PdfReader? drawing;
        string name;
        if (into is not null)
        {
            name = into.Name;
            drawing = IntoField(into, fields, signature, wanted, now);
        }
        else
        {
            name = wanted.FieldName ?? NewName(fields);
            if (name.Length == 0 || name.Contains('.')) throw new InvalidOperationException("The name of a new signature field has to have at least one character and no full stop.");
            string beneath = name + ".";
            if (fields.Exists(field => field.Name.StartsWith(beneath, StringComparison.Ordinal))) throw new InvalidOperationException($"\"{PdfForm.Cut(name)}\" is the name of a group of fields of the form, and no signature field.");
            var widget = NewField(name, signature, wanted, now, out drawing);
            Tag(widget, catalog, wanted, now);
            if (form is null)
            {
                catalog["AcroForm"] = form = new PdfDictionary();
                _changed.Add(catalogRef);
            }
            PdfRef formAt = Last(catalog["AcroForm"]!) ?? catalogRef;
            if (form.GetArray("Fields") is { } list)
            {
                list.Add(widget);
                _changed.Add(Last(form["Fields"]!) ?? formAt);
            }
            else
            {
                form["Fields"] = new PdfArray([widget]);
                _changed.Add(formAt);
            }
        }
        // 1: there are signatures. 2: a program that saves the file has to add to it.
        if (form!.GetInt("SigFlags") is var flags && (flags & 3) != 3)
        {
            form.Set("SigFlags", flags | 3);
            _changed.Add(Last(catalog["AcroForm"]!) ?? catalogRef);
        }
        // The signature is of a kind that came after the format it is named for (ETSI EN 319 142-1, 5.6). Not said
        // in a file that is signed: the catalog would change for it, which nobody who signed has allowed. Nor in a file of
        // PDF 2.0, which has that kind itself: there the entry "shall not be used" (V1.3.1 of the same, 5.6.2).
        if (signatures.Count == 0 && !IsPdf2(catalog) && catalog.GetDict("Extensions")?.ContainsKey("ESIC") != true)
        {
            var extension = new PdfDictionary();
            extension.Set("BaseVersion", "1.7");
            extension.Set("ExtensionLevel", 2L);
            // A copy, written in the catalog: that of the file can be an object of its own.
            if (catalog.GetDict("Extensions") is { } known) RequireKeysOnce(known, "The list of extensions (/Extensions)");
            catalog["Extensions"] = new PdfDictionary(catalog.GetDict("Extensions") ?? new PdfDictionary()) { ["ESIC"] = extension };
            _changed.Add(catalogRef);
        }
        return (name, before, drawing);
    }

    /// <summary>Whether the file is one of PDF 2.0, by its first line or by its catalog, of which the later version counts (ISO 32000-2, 7.5.2).</summary>
    private bool IsPdf2(PdfDictionary catalog)
    {
        var start = _original.AsSpan(0, Math.Min(_original.Length, 1024));
        int at = start.IndexOf("%PDF-"u8);
        return at >= 0 && start[(at + 5)..].StartsWith("2."u8) || catalog.GetName("Version")?.StartsWith("2.", StringComparison.Ordinal) == true;
    }

    private static string NewName(List<Field> fields)
    {
        var taken = fields.Select(field => field.Name.IndexOf('.') is > 0 and var end ? field.Name[..end] : field.Name).ToHashSet();
        int number = 1;
        while (taken.Contains(FormattableString.Invariant($"Signature{number}"))) number++;
        return FormattableString.Invariant($"Signature{number}");
    }

    /// <summary>
    /// A name that no field has is taken for a wrong one where the file has empty signature fields: the signature would go into a new
    /// field that shows nowhere, and the one that was meant would stay empty.
    /// </summary>
    private static void RequireNoEmptyField(List<Field> fields, string wanted)
    {
        const int Shown = 10;
        var empty = fields.Where(static field => field.Type == "Sig" && field.Value is null).Select(static field => field.Name).ToList();
        if (empty.Count == 0) return;
        string names = string.Join(", ", empty.Take(Shown).Select(static name => $"\"{PdfForm.Cut(name)}\"")) + (empty.Count > Shown ? $" and {empty.Count - Shown} more" : "");
        throw new ArgumentException($"The file has no signature field \"{PdfForm.Cut(wanted)}\". The empty ones that it has: {names}. Set {nameof(SignatureWanted.FieldName)} to one of them, or to null for a new field.");
    }

    private PdfReader? IntoField(Field into, List<Field> fields, PdfDictionary signature, SignatureWanted wanted, DateTimeOffset now)
    {
        string name = PdfForm.Cut(into.Name);
        if (into.Type != "Sig") throw new InvalidOperationException($"The field \"{name}\" is no signature field.");
        if (into.Value is not null) throw new InvalidOperationException($"The field \"{name}\" is signed already.");
        if (wanted.Area is not null) throw new InvalidOperationException($"The field \"{name}\" has its place in the file, so the signature cannot be given a box of its own.");
        if (into.Dict.GetDict("SV") is { } asks) RequireKeysOnce(asks, $"What the signature field \"{name}\" asks for (/SV)");
        if (into.Dict.GetDict("SV") is { } seed && (seed.GetInt("Ff") != 0 || seed.ContainsKey("MDP") || seed.GetDict("Cert")?.GetInt("Ff") is not (null or 0)))
            throw new PdfNotSupportedException($"The field \"{name}\" asks for a certain kind of signature (/SV), and NuxPdf does not look at what it asks for.");
        if (into.Dict.Get("Lock") is not (null or PdfNull)) 
        {
            var locks = into.Dict.GetDict("Lock");
            signature["Reference"] = new PdfArray([Locked(locks, name)]);
            MakeReadOnly(fields, locks!);
        }
        var (widget, at) = (into.Dict, into.Ref);
        if (into.Dict.GetArray("Kids") is { Count: > 0 } kids)
        {
            if (kids.Count > 1) throw new PdfNotSupportedException($"The signature field \"{name}\" shows at {kids.Count} places. A signature has one.");
            widget = Dictionary(kids.Items[0], "the place where the signature field shows");
            at = Last(kids.Items[0]) ?? into.Ref;
        }
        into.Dict["V"] = new PdfRef(signature);
        _changed.Add(into.Ref);

        var area = widget.GetArray("Rect");
        double width = area is null ? 0 : Math.Abs(area.Number(2) - area.Number(0)), height = area is null ? 0 : Math.Abs(area.Number(3) - area.Number(1));
        if (!(width > 0 && height > 0)) return null;
        long turned = widget.GetDict("MK")?.GetInt("R") ?? 0;
        turned = ((turned % 360) + 360) % 360;
        var size = turned is 90 or 270 ? new PdfSize(height, width) : new PdfSize(width, height);
        widget["AP"] = new PdfDictionary { ["N"] = Drawn(size, (int)turned, wanted, now, _language, out var drawing) };
        _changed.Add(at);
        return drawing;
    }

    /// <summary>What the field says of the fields that its signature locks, as the signature has to say it (ISO 32000-2, 12.7.5.5).</summary>
    private PdfDictionary Locked(PdfDictionary? locks, string name)
    {
        if (locks?.GetName("Action") is not ("All" or "Include" or "Exclude")) throw new PdfNotSupportedException($"The signature field \"{name}\" locks fields in a way that is not known (/Lock).");
        RequireKeysOnce(locks, $"The lock of the signature field \"{name}\" (/Lock)");
        var parameters = new PdfDictionary();
        parameters.Set("Type", "TransformParams");
        foreach (string key in (string[])["Action", "Fields", "P"])
            if (locks[key] is { } value) parameters[key] = value;
        parameters.Set("V", "1.2");
        var reference = new PdfDictionary { ["TransformParams"] = parameters };
        reference.Set("Type", "SigRef");
        reference.Set("TransformMethod", "FieldMDP");
        return reference;
    }

    /// <summary>
    /// Makes the fields that the signature locks read-only. The lock alone lets a viewer report a change afterwards, and some let
    /// people type all the same (ISO 32000-1, 12.7.4.5: locked fields cannot be changed in a viewer).
    /// </summary>
    /// <remarks>
    /// Only what a person fills in. A signature field stays open: read-only, it would keep the next person from signing. A push
    /// button has no value. What an earlier signature locks is left as it is, because a change there would break that signature.
    /// </remarks>
    private void MakeReadOnly(List<Field> fields, PdfDictionary lockOfField)
    {
        var now = new Locks();
        now.Add(lockOfField.GetName("Action"), Names(lockOfField));
        foreach (var field in fields)
        {
            if (field.Type is not ("Tx" or "Ch" or "Btn") || field.Type == "Btn" && (field.Flags & PushButton) != 0) continue;
            if (!now.Covers(field.Name) || _earlier.Covers(field.Name)) continue;
            if ((field.Flags & ReadOnly) == 0) Flag(field.Ref, field.Dict, field.Flags);
            // A place where the field shows can have flags too, which it should not, and some viewers take them.
            foreach (var kid in field.Dict.GetArray("Kids")?.Items ?? [])
                if (kid.Resolve() is PdfDictionary place && Last(kid) is { } at && place.Get("Ff") is PdfNumber { AsInt: var own } && (own & ReadOnly) == 0) Flag(at, place, own);
        }

        void Flag(PdfRef at, PdfDictionary dict, int flags)
        {
            dict.Set("Ff", (long)(flags | ReadOnly));
            _nowReadOnly.Add(at);
            _changed.Add(at);
        }
    }

    private const int ReadOnly = 1, PushButton = 1 << 16;

    /// <summary>The names of fields in a lock. Many signatures can have one long list or one long name in common, so there is a limit.</summary>
    private HashSet<string> Names(PdfDictionary? locks)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in locks?.GetArray("Fields")?.Items ?? [])
        {
            if (++_looked > FieldWalk.Most) throw FieldWalk.TooMany();
            if (entry.Resolve() is not PdfString text) continue;
            if ((_names += text.Bytes.Length) > FieldWalk.MostNames) throw FieldWalk.TooLong();
            if (text.ToText() is { Length: > 0 } name) names.Add(name);
        }
        return names;
    }

    /// <summary>The fields that signatures lock, all together. A name stands for the fields beneath it as well.</summary>
    internal sealed class Locks
    {
        private readonly HashSet<string> _included = new(StringComparer.Ordinal);
        // How many of the locks "all but these" leave a name out. One that not all of them leave out is locked.
        private readonly Dictionary<string, int> _leftOut = new(StringComparer.Ordinal);
        private bool _all;
        private int _allBut;
        private long _compared;

        public void Add(string? action, HashSet<string> names)
        {
            if (action == "Include") _included.UnionWith(names);
            else if (action == "Exclude")
            {
                _allBut++;
                var known = names.GetAlternateLookup<ReadOnlySpan<char>>();
                // Each lock counts once for a field: a name beneath another of the same list says nothing more.
                foreach (string name in names)
                    if (Count(name, part => part.Length < name.Length && known.Contains(part) ? 1 : 0) == 0) _leftOut[name] = _leftOut.GetValueOrDefault(name) + 1;
            }
            else _all = true;
        }

        public bool Covers(string field)
        {
            if (_all) return true;
            var included = _included.GetAlternateLookup<ReadOnlySpan<char>>();
            var leftOut = _leftOut.GetAlternateLookup<ReadOnlySpan<char>>();
            return _included.Count > 0 && Count(field, part => included.Contains(part) ? 1 : 0) > 0
                || _allBut > 0 && Count(field, part => leftOut.TryGetValue(part, out int by) ? by : 0) < _allBut;
        }

        private delegate int Look(ReadOnlySpan<char> part);

        /// <summary>Looks at a name and at those of the groups that it is beneath.</summary>
        private int Count(string name, Look look)
        {
            int found = 0;
            for (int end = name.IndexOf('.'); ; end = name.IndexOf('.', end + 1))
            {
                int length = end < 0 ? name.Length : end;
                // A name can be nothing but full stops.
                if ((_compared += length) > 10 * FieldWalk.MostNames) throw FieldWalk.TooLong();
                found += look(name.AsSpan(0, length));
                if (end < 0) return found;
            }
        }
    }

    /// <summary>The language that the file says it is in: the words in the box go by it.</summary>
    private string? _language;

    /// <summary>A new signature field on a page. It is one object with its place there: some viewers find no signature where they are two.</summary>
    private PdfRef NewField(string name, PdfDictionary signature, SignatureWanted wanted, DateTimeOffset now, out PdfReader? drawing)
    {
        drawing = null;
        var widget = new PdfDictionary();
        widget.Set("Type", "Annot");
        widget.Set("Subtype", "Widget");
        widget.Set("FT", "Sig");
        widget.Set("F", 132L); // printed, and not to be moved
        widget["V"] = new PdfRef(signature);
        widget.SetText("T", name);
        // The pages are those of a second reading, so that nothing but what is meant can change here. Strictly: in a
        // file whose list of pages is damaged, which page has the number is a guess.
        using var second = PdfDocument.Open(_original, new PdfOpenOptions { Password = _password, Strict = true });
        if (wanted.PageIndex < 0 || wanted.PageIndex >= second.Pages.Count) throw new InvalidOperationException(FormattableString.Invariant($"The document has {second.Pages.Count} pages, counted from 0, and none with the number {wanted.PageIndex}."));
        var shown = second.Pages[wanted.PageIndex];
        if (shown.RefAsItIs.Number <= 0) throw new PdfNotSupportedException("The page is no object of its own in the file, so nothing can be added to it." + SaveFirst);
        var page = _file.GetRef(shown.RefAsItIs.Number);
        var entries = Dictionary(page, "the page");
        widget["P"] = page;
        if (wanted.Area is { } area)
        {
            if (!(area.Width > 0 && area.Height > 0 && area.X >= 0 && area.Y >= 0 && area.Right <= shown.Width && area.Bottom <= shown.Height))
                throw new InvalidOperationException(FormattableString.Invariant($"The box of a signature has to have a size and to lie on the page, which is {shown.Width:0.##} points wide and {shown.Height:0.##} high as it is seen."));
            widget["Rect"] = shown.AnnotationRect(area);
            if (shown.Rotation != 0)
            {
                var look = new PdfDictionary();
                look.Set("R", (long)shown.Rotation);
                widget["MK"] = look;
            }
            widget["AP"] = new PdfDictionary { ["N"] = Drawn(new PdfSize(area.Width, area.Height), shown.Rotation, wanted, now, _language, out drawing) };
        }
        else widget["Rect"] = new PdfArray(0, 0, 0, 0);
        var made = new PdfRef(widget);
        // A new list: that of the file can be one that several pages have in common.
        entries["Annots"] = new PdfArray([.. entries.GetArray("Annots")?.Items ?? [], made]);
        _changed.Add(page);
        return made;
    }

    /// <summary>
    /// Gives a new field what PDF/UA asks for, in a file that says it is that: words for a screen reader, a tag (Form) after those of the document, and its number in
    /// the tree that leads from what is on a page to the tags. A file whose tags cannot be followed is no PDF/UA, and is left as it is.
    /// </summary>
    private void Tag(PdfRef field, PdfDictionary catalog, SignatureWanted wanted, DateTimeOffset now)
    {
        if (!SaysPdfUA(catalog) || catalog.GetDict("StructTreeRoot") is not { } root || Last(catalog["StructTreeRoot"]!) is not { } rootAt || root.GetDict("ParentTree") is not { } numbers) return;
        // The numbers are sorted, so the last one is the highest.
        var last = numbers;
        for (int guard = 0; guard < 32 && last?.GetArray("Kids") is { Count: > 0 } kids; guard++) last = kids.Items[^1].Resolve() as PdfDictionary;
        if (last?.GetArray("Nums") is not { } pairs) return;
        long key = Math.Max(root.GetInt("ParentTreeNextKey"), pairs.Count < 2 ? 0 : (long)pairs.Number(pairs.Count - 2) + 1);

        var (widget, page) = ((PdfDictionary)field.Value, ((PdfDictionary)field.Value)["P"]!);
        widget.SetText("TU", Words(wanted, now, _language).ReplaceLineEndings(", "));
        widget.Set("StructParent", key);
        ((PdfDictionary)page.Resolve()).Set("Tabs", "S");

        var place = new PdfDictionary { ["Obj"] = field, ["Pg"] = page };
        place.Set("Type", "OBJR");
        var tag = new PdfDictionary { ["P"] = rootAt, ["Pg"] = page, ["K"] = place };
        tag.Set("S", "Form");
        if (string.IsNullOrEmpty(wanted.Reason) && OwnWords.For(_language) == OwnWords.English) tag.SetText("Lang", "en");   // The reason in them is the signer's, in a language that nobody told.
        var made = new PdfRef(tag);
        // Beside the tag that holds the others, and not in it: that would be written once more, with a number for each paragraph.
        Add(root, rootAt, "K", made);
        if (numbers.ContainsKey("Kids")) Add(numbers, Last(root["ParentTree"]!) ?? rootAt, "Kids", new PdfRef(new PdfDictionary { ["Limits"] = new PdfArray(key, key), ["Nums"] = new PdfArray([new PdfNumber(key), made]) }));
        else Add(numbers, Last(root["ParentTree"]!) ?? rootAt, "Nums", new PdfNumber(key), made);
        root.Set("ParentTreeNextKey", key + 1);
        _changed.Add(rootAt);

        static IList<PdfObject> Held(PdfDictionary dict, string name) => dict.Get(name) switch { PdfArray many => many.Items, null or PdfNull => [], _ => [dict[name]!] };

        // A new list: that of the file can be one that others have in common.
        void Add(PdfDictionary dict, PdfRef at, string name, params PdfObject[] more)
        {
            dict[name] = new PdfArray([.. Held(dict, name), .. more]);
            _changed.Add(at);
        }
    }

    private static bool SaysPdfUA(PdfDictionary catalog)
    {
        bool says = false;
        try
        {
            if (catalog.Get("Metadata") is PdfStream packet)
                XmpPacket.Update(packet.Decode(), [], keepsMark: (standard, _) => { says |= standard == XmpPacket.PdfUaNamespace; return true; });
        }
        // Metadata that cannot be read has never kept a file from being signed.
        catch (PdfFormatException) { }
        catch (PdfNotSupportedException) { }
        return says;
    }

    /// <summary>What the box says where the program does not draw it itself.</summary>
    private static string Words(SignatureWanted wanted, DateTimeOffset now, string? language) =>
        $"{OwnWords.With(OwnWords.For(language).SignedBy, wanted.Name)}\n{now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}" + (string.IsNullOrEmpty(wanted.Reason) ? "" : "\n" + wanted.Reason);

    /// <summary>What a box shows, drawn as the page of a small document of its own, whose objects are then added.</summary>
    private static PdfRef Drawn(PdfSize size, int turned, SignatureWanted wanted, DateTimeOffset now, string? language, out PdfReader drawing)
    {
        var (width, height) = (size.Width, size.Height);
        var small = new PdfDocument();
        var graphics = small.AddPage(new PageSize(width, height)).Graphics;
        if (wanted.Draw is not null) wanted.Draw(graphics, size);
        else
        {
            string text = Words(wanted, now, language);
            var area = new PdfRect(3, 2, Math.Max(1, width - 6), Math.Max(1, height - 4));
            var tried = new PdfDocument().AddPage(new PageSize(width, height)).Graphics;
            double points = 12;
            while (points > 4 && tried.DrawText(text, new PdfFont(PdfFontFamily.Arimo.Regular, points), PdfColor.Black, area) > area.Height) points -= 0.5;
            graphics.DrawRectangle(new PdfPen(PdfColor.FromGray(0.4), 0.75), null, 0.5, 0.5, Math.Max(0.1, width - 1), Math.Max(0.1, height - 1));
            graphics.DrawText(text, new PdfFont(PdfFontFamily.Arimo.Regular, points), PdfColor.Black, area);
        }
        byte[] whole = small.ToArray();
        if (small.Warnings.Count > 0) throw new InvalidOperationException($"The box of the signature would not show what it should: {small.Warnings[0].Message} The box can be drawn by the program itself (Draw), with a font that has the characters.");
        drawing = new PdfReader(whole);
        var page = (PdfDictionary)drawing.Trailer.GetDict("Root")!.GetDict("Pages")!.GetArray("Kids")![0].Resolve();
        var content = new MemoryStream();
        foreach (var part in page.Get("Contents") switch { PdfStream one => [one], PdfArray many => many.Items.Select(item => item.Resolve()).OfType<PdfStream>(), _ => Array.Empty<PdfStream>() })
        {
            content.Write(part.Decode());
            content.WriteByte((byte)'\n');
        }
        var look = new PdfDictionary();
        look.Set("Type", "XObject");
        look.Set("Subtype", "Form");
        look["BBox"] = new PdfArray(0, 0, width, height);
        if (turned != 0)
            look["Matrix"] = turned switch { 90 => new PdfArray(0, 1, -1, 0, height, 0), 180 => new PdfArray(-1, 0, 0, -1, width, height), _ => new PdfArray(0, -1, 1, 0, 0, width) };
        if (page.Get("Resources") is { } resources) look["Resources"] = resources;
        return new PdfRef(PdfStream.Create(content.ToArray(), compress: true, look));
    }

    // ---- whether it may be added ---------------------------------------------------------------------------

    /// <summary>
    /// Asks a protected file. With the owner password everything may be done. Without it, signing in a field that is
    /// there needs what filling it in needs, and a new field needs both to annotate and to modify (ISO 32000-2, table 22, bits 4, 6 and 9).
    /// </summary>
    private void RequireTheRight(bool inAFieldOfTheFile)
    {
        if (_file.OwnerAccess) return;
        var granted = _file.Permissions;
        const PdfPermissions Both = PdfPermissions.Annotate | PdfPermissions.Modify;
        if (inAFieldOfTheFile ? (granted & (PdfPermissions.FillForms | PdfPermissions.Annotate)) != 0 : (granted & Both) == Both) return;
        throw new PdfPasswordException($"This document is protected and was opened without its owner password. It permits {granted}, and "
            + (inAFieldOfTheFile ? "signing needs the permission to fill in its form." : "a new signature field needs the permissions to annotate and to modify it.") + " Give the owner password to sign it.");
    }

    /// <summary>Refuses what viewers would show in another way, or no longer, once the file is signed.</summary>
    private static void RequireSettledContent(PdfDictionary catalog, PdfDictionary? form)
    {
        if (form?.Get("XFA") is not (null or PdfNull)) throw new PdfNotSupportedException("The file has an XFA form, which some viewers show in place of its pages: what they show would not be what is signed." + FlattenFirst);
        if (form?.Get("NeedAppearances") is PdfBool { Value: true }) throw new PdfNotSupportedException("The file asks viewers to draw its form fields anew (/NeedAppearances), so what they show could differ from what is signed." + FlattenFirst);
        if (catalog.GetDict("Perms") is { } rights && rights.Get("UR3") is not (null or PdfNull)) throw new PdfNotSupportedException("The file has usage rights (/Perms /UR3), which end when anything is added to it." + SaveFirst);
    }

    /// <summary>
    /// The signatures of the file, each once: those of the fields, a certification that no field has, and those that a page shows and
    /// the form does not list, which some viewers show as signatures too.
    /// </summary>
    internal static List<(string By, PdfDictionary Value)> Signatures(PdfReader file, PdfDictionary catalog, List<Field> fields)
    {
        Once(file, catalog, "The catalog");
        if (catalog.GetDict("Perms") is { } permissions) Once(file, permissions, "The list of permissions (/Perms)");
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var all = new List<(string, PdfDictionary)>();
        foreach (var field in fields)
            // One without a type is a mistake of the file, and its signature is one all the same.
            if (field.Value is { } value && (field.Type == "Sig" || value.ContainsKey("ByteRange")) && seen.Add(value)) all.Add(($"The signature \"{PdfForm.Cut(field.Name)}\"", value));
        if (catalog.GetDict("Perms")?.Get("DocMDP") is not (null or PdfNull) and var certified)
        {
            if (certified is not PdfDictionary certification) throw new PdfFormatException("The certification of the document (/Perms /DocMDP) is no signature.");
            if (seen.Add(certification)) all.Add(("The certification of the document", certification));
        }
        foreach (var widget in Widgets(file, catalog))
        {
            // The value can be that of the field above the place where it shows.
            PdfDictionary? field = widget;
            for (int up = 0; up < 32 && field is not null && field.Get("V") is null or PdfNull; up++)
            {
                field = field!.GetDict("Parent");
                if (field is not null) Once(file, field, "A form field that a page shows");
            }
            if (field?.GetDict("V") is not { } value || !(value.ContainsKey("ByteRange") || value.GetName("Type") == "Sig" || field.GetName("FT") == "Sig")) continue;
            if (seen.Add(value)) all.Add(($"The signature \"{PdfForm.Cut(NameOf(widget))}\", which a page shows and the form does not list,", value));
        }
        return all;

        static string NameOf(PdfDictionary? field)
        {
            string name = "";
            for (int up = 0; up < 32 && field is not null && name.Length < 200; (up, field) = (up + 1, field.GetDict("Parent")))
                if (field.Get("T") is PdfString { Bytes.Length: < 200 } own) name = name.Length == 0 ? own.ToText() : own.ToText() + "." + name;
            return name;
        }
    }

    private static int Listed(List<Field> fields) => fields.Count(field => field.Value is not null);

    /// <summary>The places of form fields that the pages show. Every page and every list of a page is met once, however many share it.</summary>
    private static IEnumerable<PdfDictionary> Widgets(PdfReader file, PdfDictionary catalog)
    {
        var met = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var open = new Stack<PdfObject>();
        if (catalog["Pages"] is { } pages) open.Push(pages);
        int looked = 0;
        while (open.TryPop(out var next))
        {
            if (next.Resolve() is not PdfDictionary node || !met.Add(node)) continue;
            Once(file, node, "A page, or the list of the pages,");
            if (node.GetArray("Kids") is { } kids && met.Add(kids)) foreach (var kid in kids.Items) open.Push(kid);
            if (node.GetArray("Annots") is not { } shown || !met.Add(shown)) continue;
            foreach (var item in shown.Items)
            {
                if (++looked > FieldWalk.Most) throw new PdfNotSupportedException("The pages of the file have more annotations than NuxPdf looks through.");
                if (item.Resolve() is not PdfDictionary widget) continue;
                // Before it is asked what it is: that can be the key that is there twice.
                Once(file, widget, "An annotation that a page shows");
                if (widget.GetName("Subtype") == "Widget") yield return widget;
            }
        }
    }

    /// <summary>
    /// Asks the signatures of the file whether another may be added: a certification by its level, any other by the fields it locks.
    /// A certification that does not say what it allows is refused.
    /// </summary>
    private void RequireAllowed(List<(string By, PdfDictionary Value)> signatures, PdfDictionary? certification, Field? into, string? newName)
    {
        foreach (var (by, value) in signatures)
        {
            bool certifies = false;
            RequireKeysOnceIn(value, by);
            IEnumerable<PdfObject> references = value.Get("Reference") switch { PdfArray many => many.Items, PdfDictionary one => [one], _ => [] };
            foreach (var item in references)
            {
                // Many signatures can have one long list in common.
                if (++_looked > FieldWalk.Most) throw FieldWalk.TooMany();
                if (item.Resolve() is not PdfDictionary reference) continue;
                RequireKeysOnceIn(reference, by);
                var parameters = reference.GetDict("TransformParams");
                if (parameters is not null) RequireKeysOnceIn(parameters, by);
                string? method = reference.GetName("TransformMethod");
                if (method is not ("DocMDP" or "FieldMDP")) continue;
                // 1: nothing may change. 2 and 3: fields may be filled in and signed, which is what no number means too.
                if (parameters?.Get("P") is { } level and not PdfNull && level is not PdfNumber { AsLong: 2 or 3 })
                    throw new PdfNotSupportedException($"{by} allows no change of the document, and another signature is one.");
                if (method == "DocMDP")
                {
                    if (parameters is null && reference.Get("TransformParams") is not (null or PdfNull)) throw Unclear(by);
                    if (into is null) throw new PdfNotSupportedException($"{by} certifies it and allows signing in the signature fields that it has, not in a new one. Give the name of an empty one.");
                    certifies = true;
                    continue;
                }
                _earlier.Add(parameters?.GetName("Action"), Names(parameters));
                if (_earlier.Covers(into?.Name ?? newName ?? "")) throw new PdfNotSupportedException($"{by} locks {(into is null ? "fields of the form in a way that leaves no room for a new one" : $"the field \"{PdfForm.Cut(into.Name)}\"")}.");
            }
            if (!certifies && ReferenceEquals(value, certification))
                throw Unclear(by);
        }

        static PdfNotSupportedException Unclear(string by) => new($"{by} certifies the document (/DocMDP) and does not say in a way that can be read what it allows, so whether another signature may be added is not known.");
    }

    /// <summary>
    /// Refuses a value that is written again and in which a dictionary has a key twice. NuxPdf reads the last of the two and would write
    /// it alone, and a viewer that took the first showed something else before.
    /// </summary>
    private void RequireKeysOnce(PdfObject value, string what)
    {
        if (_file.KeysTwice!.Count == 0) return;
        if (value is PdfArray list) foreach (var item in list.Items) RequireKeysOnce(item, what);
        if (value is not PdfDictionary dict) return;
        RequireKeysOnceIn(dict, what);
        // No further than what is written in place: the reader has a limit to how deep that is.
        foreach (var held in dict.Entries.Values) RequireKeysOnce(held, what);
    }

    private void RequireKeysOnceIn(PdfDictionary dict, string what) => Once(_file, dict, what);

    /// <summary>The same for a dictionary by itself, which is read to decide whether the file can be signed. The finished file was not read for it.</summary>
    private static void Once(PdfReader file, PdfDictionary dict, string what)
    {
        if (file.KeysTwice is { } twice && twice.TryGetValue(dict, out string? key))
            throw new PdfNotSupportedException($"{what} has the entry /{PdfForm.Cut(key)} twice, and which of the two counts is not known." + CannotSign + SaveFirst);
    }

    // ---- the finished file -----------------------------------------------------------------------------------

    /// <summary>Puts the message with the signature into its room, reads the file back as a stranger would, and only then gives it out.</summary>
    /// <param name="message">The message, in DER.</param>
    /// <param name="verify">Throws if the value of the signature, the room that was left over with it, is no signature of the content by the certificate that signed.</param>
    /// <exception cref="InvalidOperationException">The message is too long, or the file did not pass its check.</exception>
    public byte[] Finish(byte[] message, Action<byte[], byte[]> verify)
    {
        if (2 * message.Length + 2 > _value.Length) throw new InvalidOperationException(FormattableString.Invariant($"The signature takes {message.Length} bytes, and {(_value.Length - 2) / 2} were kept for it."));
        var room = _whole.AsSpan((int)_value.At, _value.Length);
        room.Fill((byte)'0');
        room[0] = (byte)'<';
        Encoding.ASCII.GetBytes(Convert.ToHexString(message)).CopyTo(room[1..]);
        room[^1] = (byte)'>';
        Check(verify);
        return _whole;
    }

    private void Check(Action<byte[], byte[]> verify)
    {
        if (!_whole.AsSpan().StartsWith(_original)) throw Wrong("the bytes of the file that was given are not at its beginning, as if they had been changed meanwhile");
        PdfDictionary value;
        (int All, int Listed) signatures;
        try
        {
            var again = new PdfReader(_whole, _password, new PdfWarningLog(strict: true));
            var catalog = Dictionary(again.Trailer["Root"]!, "the catalog");
            var fields = new FieldWalk(again, catalog.GetDict("AcroForm")).Fields;
            signatures = (Signatures(again, catalog, fields).Count, Listed(fields));
            value = fields.Find(field => field.Name == _field && field.Type == "Sig")?.Value ?? throw Wrong("the field has no signature");
            var allowed = _changed.Select(one => one.Number).ToHashSet();
            int highest = _file.HighestNumber;
            if (again.WrittenFrom(_original.Length).Any(number => number <= highest && !allowed.Contains(number))) throw Wrong("an object of the file was changed that has nothing to do with the signature");
            var before = _nowReadOnly.Count == 0 ? null : new PdfReader(_original, _password, new PdfWarningLog(strict: true));
            foreach (var one in _nowReadOnly)
            {
                var (was, isNow) = (Dictionary(before!.GetRef(one.Number), "a field"), Dictionary(again.GetRef(one.Number), "a field"));
                // Flags that the field did not have itself are those of the group that it is in.
                was.Set("Ff", (long)(was.GetInt("Ff", ((PdfDictionary)one.Value).GetInt("Ff")) | ReadOnly));
                if (!Same(was, isNow)) throw Wrong("more was changed of a field that the signature locks than that it is read-only");
            }
        }
        // Only the reader and the walk above throw these, about the file that was just made. No original is blamed: Wrong is no error about a file.
        catch (PdfException e) { throw Wrong(e.Message, e); }
        if (signatures != (_signaturesBefore.All + 1, _signaturesBefore.Listed + 1)) throw Wrong("it has another number of signatures than it should");
        if (value.GetArray("ByteRange") is not { Count: 4 } range) throw Wrong("the signature does not say which bytes it is for");
        long first = (long)range.Number(1), second = (long)range.Number(2), rest = (long)range.Number(3);
        if (range.Number(0) != 0 || first < _original.Length || second < first + 2 || second > _whole.Length || rest != _whole.Length - second) throw Wrong("the signature is not for all of the file");
        var gap = _whole.AsSpan((int)first, (int)(second - first));
        if (gap[0] != '<' || gap[^1] != '>' || gap[1..^1].ContainsAnyExcept("0123456789ABCDEF"u8)) throw Wrong("something else is where the signature should be");
        if (value.Get("Contents") is not PdfString held || !Convert.ToHexString(held.Bytes).AsSpan().SequenceEqual(Encoding.ASCII.GetString(gap[1..^1]))) throw Wrong("the value of the signature is not the one that was left out");
        // What the finished file names is what was signed, byte for byte.
        if (!Content.AsSpan(0, (int)first).SequenceEqual(_whole.AsSpan(0, (int)first)) || !Content.AsSpan((int)first).SequenceEqual(_whole.AsSpan((int)second))) throw Wrong("the bytes that the signature names are not those that were signed");
        try { verify(Content, held.Bytes); }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or System.Formats.Asn1.AsnContentException) { throw Wrong("the signature does not fit the file", e); }

        // As far as they are written in place: what a reference leads to is compared where it is written.
        static bool Same(PdfObject? one, PdfObject? other) => (one, other) switch
        {
            (PdfRef a, PdfRef b) => a.Number == b.Number,
            // An entry that is null is the same as none, and is not written.
            (PdfDictionary a, PdfDictionary b) => a.Entries.Count(entry => entry.Value is not PdfNull) == b.Entries.Count(entry => entry.Value is not PdfNull)
                && a.Entries.All(entry => entry.Value is PdfNull || b.Entries.TryGetValue(entry.Key, out var there) && Same(entry.Value, there)),
            (PdfArray a, PdfArray b) => a.Count == b.Count && a.Items.Zip(b.Items).All(pair => Same(pair.First, pair.Second)),
            (PdfString a, PdfString b) => a.Bytes.AsSpan().SequenceEqual(b.Bytes),
            (PdfName a, PdfName b) => a.Value == b.Value,
            // More digits than NuxPdf writes are far beyond what a viewer can tell.
            (PdfNumber a, PdfNumber b) => Math.Abs(a.Value - b.Value) < 1e-11,
            (PdfBool a, PdfBool b) => a.Value == b.Value,
            (PdfNull, PdfNull) => true,
            _ => false,
        };

        static InvalidOperationException Wrong(string what, Exception? cause = null) => new($"The signed file did not pass the check that is made before it is given out: {what}. No file was made.", cause);
    }

    // ---- reading ---------------------------------------------------------------------------------------------

    internal sealed record Field(string Name, string? Type, PdfRef Ref, PdfDictionary Dict, PdfDictionary? Value, int Flags);

    /// <summary>
    /// The fields of a form at the ends of its tree. In a hostile file a field can be beneath many others, so that a few
    /// stand for billions, and one long list or name can be shared by all: each field is met once, and there is a limit
    /// to the entries that are looked at and to the names.
    /// </summary>
    internal sealed class FieldWalk
    {
        public const int Most = 150_000;
        public const long MostNames = 50_000_000;
        private readonly HashSet<PdfDictionary> _seen = new(ReferenceEqualityComparer.Instance);
        private int _looked;
        private long _names;

        public List<Field> Fields { get; } = [];

        public static PdfNotSupportedException TooMany() => new("The form of the file, with the signatures in it, has more entries than NuxPdf looks through.");
        public static PdfNotSupportedException TooLong() => new("The names of the fields of the form are longer together than NuxPdf reads.");

        private readonly PdfReader _of;

        public FieldWalk(PdfReader file, PdfDictionary? form)
        {
            _of = file;
            if (form is not null) Once(file, form, "The form");
            var list = form?.Get("Fields");
            if (list is PdfArray top) Walk(top, "", null, null, 0, 0);
            else if (list is not (null or PdfNull)) throw new PdfFormatException("The fields of the form (/Fields) are no list.");
        }

        private void Walk(PdfArray list, string prefix, string? type, PdfDictionary? value, int flags, int depth)
        {
            if (depth > 32) throw new PdfNotSupportedException("The fields of the form lie more than 32 levels deep.");
            foreach (var item in list.Items)
            {
                if (++_looked > Most) throw TooMany();
                if (item.Resolve() is not PdfDictionary field) continue;
                if (Last(item) is not { } at) throw new PdfFormatException("A field of the form is written into the list of the fields and is no object of its own.");
                Meet(field);
                var text = field.Get("T") as PdfString;
                // Of the bytes too: many fields can have one long text in common that says little.
                if ((_names += text?.Bytes.Length ?? 0) > MostNames) throw TooLong();
                string? own = text?.ToText();
                string name = own is null ? prefix : prefix.Length == 0 ? own : prefix + "." + own;
                if ((_names += name.Length) > MostNames) throw TooLong();
                string? kind = field.GetName("FT") ?? type;
                var held = field.Get("V") is null or PdfNull ? value : field.GetDict("V");
                int all = field.GetInt("Ff", flags);
                if (field.GetArray("Kids") is { } kids && HasFields(kids)) Walk(kids, name, kind, held, all, depth + 1);
                else
                {
                    // The value of a signature can be at the place where it shows, and other programs find it there.
                    foreach (var place in field.GetArray("Kids")?.Items ?? [])
                        if ((place.Resolve() as PdfDictionary)?.GetArray("Kids") is { Count: > 0 })
                            throw new PdfNotSupportedException($"Beneath the field \"{PdfForm.Cut(name)}\" are fields under one without a name, and NuxPdf does not look for signatures there.");
                        else if ((place.Resolve() as PdfDictionary)?.GetDict("V") is { } there && !ReferenceEquals(held ??= there, there))
                            throw new PdfNotSupportedException($"The field \"{PdfForm.Cut(name)}\" has more than one value, so which of them counts is not known.");
                    Fields.Add(new Field(name, kind, at, field, held, all));
                }
            }
        }

        private void Meet(PdfDictionary field)
        {
            Once(_of, field, "A field of the form");
            if (!_seen.Add(field)) throw new PdfFormatException("The form has a field at two places, so its fields are no tree.");
        }

        /// <summary>Whether what lies beneath a field are fields, which have names, or only the places where it shows.</summary>
        private bool HasFields(PdfArray kids)
        {
            foreach (var kid in kids.Items)
            {
                if (++_looked > Most) throw TooMany();
                if (kid.Resolve() is PdfDictionary one && one.ContainsKey("T")) return true;
            }
            foreach (var kid in kids.Items)
                if (kid.Resolve() is PdfDictionary place) Meet(place);
            return false;
        }
    }

    private static PdfDictionary Dictionary(PdfObject value, string what) =>
        value.Resolve() as PdfDictionary ?? throw new PdfFormatException($"In the file {what} is not what it has to be.");

    /// <summary>The object that a reference leads to, by the last reference to it; null for what is written in place.</summary>
    internal static PdfRef? Last(PdfObject value)
    {
        PdfRef? last = null;
        for (int guard = 0; value is PdfRef next && guard < PdfObject.LongestChain; guard++) (last, value) = (next, next.Value);
        return last;
    }
}

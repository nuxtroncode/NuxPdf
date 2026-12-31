using System.Runtime.CompilerServices;
using NuxPdf.Forms;
using NuxPdf.IO;
using NuxPdf.Objects;
using static NuxPdf.Forms.PreparedSignature;

namespace NuxPdf.Signing;

/// <summary>
/// NUXPDF-255. Compares the document that was signed with the document that the file shows now: everything that the catalog leads to, object by object.
/// It does not ask what was written to the file but what is different, so it makes no difference how a change was brought in. What
/// is known to be harmless is named here. Everything else is <see cref="PdfSignatureChanges.Other"/>.
/// </summary>
internal sealed class RevisionComparison
{
    // Objects can lead to each other in rings, so that two files of a few thousand objects give millions of pairs. What is
    // looked through is held to what a real file of that size can have, for all signatures of the file together, and what is kept for each.
    private const long LeastSteps = 50_000_000, LeastPairs = 2_000_000;
    private const int StepsForAPair = 10;
    private readonly long _mostPairs;
    private readonly PdfReader _now;
    // Comparing so many bytes takes about as long as comparing two numbers.
    private const int MostOfAnEmptyDrawing = 10_000, BytesForAStep = 256, StepsForAByteOfXml = 4;
    // Those that comment on a page. Not Redact, which takes content away, and none that plays or runs something.
    private static readonly HashSet<string> Comments = ["Text", "FreeText", "Line", "Square", "Circle", "Polygon", "PolyLine", "Highlight", "Underline", "Squiggly", "StrikeOut", "Stamp", "Caret", "Ink", "Popup"];

    // The further signatures, each with the field that has it. One signature in two fields is one that somebody did not make.
    private readonly Dictionary<PdfDictionary, object?> _signatures = new(ReferenceEqualityComparer.Instance);
    private readonly Locks _locks;
    private readonly HashSet<(PdfObject, PdfObject)> _judged = new(new ByIdentity());
    private readonly HashSet<PdfDictionary> _addedFields = new(ReferenceEqualityComparer.Instance), _addedComments = new(ReferenceEqualityComparer.Instance), _placesOfFields = new(ReferenceEqualityComparer.Instance);
    private long _steps;

    public PdfSignatureChanges Changes { get; private set; }
    /// <summary>What was found that is not harmless, for people.</summary>
    public List<string> Other { get; } = [];
    /// <summary>A field was changed that the signature locks.</summary>
    public string? Locked { get; private set; }
    /// <summary>A signature field was added that the signed document did not have.</summary>
    public bool NewSignatureField { get; private set; }

    /// <param name="was">The signed document.</param>
    /// <param name="now">The document that the file shows.</param>
    /// <param name="signatures">The signatures of <paramref name="now"/> that were made since, and that are checked too.</param>
    /// <param name="locks">The fields that the signature locks.</param>
    /// <param name="steps">How many values were compared for the file so far. It is held to a bound for all its signatures together.</param>
    public RevisionComparison(PdfReader was, PdfReader now, IEnumerable<PdfDictionary> signatures, Locks locks, ref long steps)
    {
        _steps = steps;
        _now = now;
        _mostPairs = Math.Max(LeastPairs, now.TheBytes.Length / 8);
        _locks = locks;
        try { Compare(was, now, signatures); }
        finally { steps = _steps; }
    }

    private void Compare(PdfReader was, PdfReader now, IEnumerable<PdfDictionary> signatures)
    {
        foreach (var one in signatures) _signatures.TryAdd(one, null);
        if (Last(was.Trailer["Root"]!)?.Number != Last(now.Trailer["Root"]!)?.Number) { Differs("The file has another catalog"); return; }
        if (!Equal(was.Trailer["Encrypt"], now.Trailer["Encrypt"])) Differs("The protection of the file");
        var (a, b) = ((PdfDictionary)was.Trailer.Get("Root")!, (PdfDictionary)now.Trailer.Get("Root")!);
        _judged.Add((a, b));

        // First which objects belong together, then what is different: every way to such an object leads to the same comparison.
        var pages = Pages(a, b);
        var (formA, formB) = (a.GetDict("AcroForm") ?? new PdfDictionary(), b.GetDict("AcroForm") ?? new PdfDictionary());
        var fields = new List<FieldPair>();
        PairFields(formA.GetArray("Fields"), formB.GetArray("Fields"), null, fields, 0);
        var (tagsA, tagsB) = (a.GetDict("StructTreeRoot"), b.GetDict("StructTreeRoot"));
        bool tags = tagsA is not null && tagsB is not null && _judged.Add((tagsA, tagsB));
        if (tags && tagsA!.GetDict("ParentTree") is { } numbersA && tagsB!.GetDict("ParentTree") is { } numbersB) _judged.Add((numbersA, numbersB));

        foreach (string key in Different(a, b))
            switch (key)
            {
                case "AcroForm": break;
                case "Pages" when a.ContainsKey(key): break;
                case "StructTreeRoot" when tags: break;
                case "DSS" when ProofsAlone(b.GetDict(key)): Changes |= PdfSignatureChanges.Proofs; break;
                case "Extensions" when VersionsAlone(b.GetDict(key)): Changes |= PdfSignatureChanges.Proofs; break;
                case "Metadata" when PropertiesComparison.SameXmp(a[key], b[key], bytes => Step(StepsForAByteOfXml * bytes)): break;
                case "Metadata": Changes |= PdfSignatureChanges.Properties; break;
                default: Differs($"The entry /{key} of the document"); break;
            }
        if (!PropertiesComparison.SameInfo(was.Trailer["Info"], now.Trailer["Info"], Equal)) Changes |= PdfSignatureChanges.Properties;
        Form(formA, formB, fields, pages);
        foreach (var field in fields) Field(field);
        foreach (var (pageA, pageB) in pages) Page(pageA, pageB);
        if (tags) Tags(tagsA!, tagsB!);
    }

    private void Differs(string what)
    {
        Changes |= PdfSignatureChanges.Other;
        if (Other.Count < 5 && !Other.Contains(what)) Other.Add(what);
    }

    /// <summary>Whether a value is a further signature that no other field has.</summary>
    private bool Holds(object field, PdfDictionary? value)
    {
        if (value is null || !_signatures.TryGetValue(value, out var known) || known is not null && !ReferenceEquals(known, field)) return false;
        _signatures[value] = field;
        return true;
    }

    private void Step(long count = 1)
    {
        Count(ref _steps, count, _now);
        if (_judged.Count > _mostPairs) throw TooMuch();
    }

    private static PdfNotSupportedException TooMuch() => new("The file has more to compare than NuxPdf looks through.");

    /// <summary>Counts what was looked at for a file, and stops where that is more than a real file of its size needs.</summary>
    public static void Count(ref long steps, long more, PdfReader file)
    {
        if ((steps += more) > Math.Max(LeastSteps, 10L * file.TheBytes.Length)) throw TooMuch();
    }

    /// <summary>Whether the store of proofs holds certificates and the answers of issuers, and nothing beside them.</summary>
    private bool ProofsAlone(PdfDictionary? store)
    {
        return store is not null && store.Entries.Keys.All(key => key switch
        {
            "Type" => store.GetName(key) == "DSS",
            "Certs" or "OCSPs" or "CRLs" => Streams(store.Get(key)),
            "VRI" => store.GetDict(key) is { } each && each.Entries.Keys.All(name => name == "Type" || each.GetDict(name) is { } one && one.Entries.Keys.All(part => part switch
            {
                "Type" => one.GetName(part) == "VRI",
                "Cert" or "OCSP" or "CRL" => Streams(one.Get(part)),
                "TU" => one.Get(part) is PdfString,
                "TS" => one.Get(part) is PdfStream,
                _ => false,
            })),
            _ => false,
        });

        bool Streams(PdfObject? value)
        {
            if (value is not PdfArray list) return value is null or PdfNull;
            Step(list.Count);
            return list.Items.All(item => item.Resolve() is PdfStream);
        }
    }

    /// <summary>Whether the extensions of the format that a file names are names and numbers alone.</summary>
    private static bool VersionsAlone(PdfDictionary? extensions) => extensions is not null && extensions.Entries.Keys.All(key =>
        extensions.Get(key) is PdfName || (extensions.Get(key) is PdfArray many ? many.Items : [extensions.Get(key) ?? PdfNull.Instance]).All(item =>
            item.Resolve() is PdfDictionary one && one.Entries.Values.All(value => value.Resolve() is PdfName or PdfNumber or PdfString)));

    /// <summary>Whether a signature is a time stamp for the whole file. Its type and its format both say so or neither does; null where they do not agree. Nothing else decides it.</summary>
    public static bool? IsTimestamp(PdfDictionary signature)
    {
        bool stamp = signature.GetName("SubFilter") == "ETSI.RFC3161";
        return signature.Get("Type") switch { null or PdfNull or PdfName { Value: "Sig" } when !stamp => false, PdfName { Value: "DocTimeStamp" } when stamp => true, _ => null };
    }

    // ---- pages ----

    private List<(PdfDictionary, PdfDictionary)> Pages(PdfDictionary a, PdfDictionary b)
    {
        var all = new List<(PdfDictionary, PdfDictionary)>();
        var open = new Stack<(PdfObject?, PdfObject?)>();
        open.Push((a["Pages"], b["Pages"]));
        while (open.TryPop(out var next))
        {
            Step();
            if (next.Item1?.Resolve() is not PdfDictionary one || next.Item2?.Resolve() is not PdfDictionary other) { Differs("The pages of the document"); continue; }
            if (!_judged.Add((one, other))) continue;
            all.Add((one, other));
            var (kidsA, kidsB) = (one.GetArray("Kids"), other.GetArray("Kids"));
            if (kidsA is null && kidsB is null) continue;
            if (kidsA?.Count != kidsB?.Count) Differs("The number of pages, or their order");
            for (int i = 0; i < Math.Min(kidsA?.Count ?? 0, kidsB?.Count ?? 0); i++) open.Push((kidsA!.Items[i], kidsB!.Items[i]));
        }
        return all;
    }

    private void Page(PdfDictionary a, PdfDictionary b)
    {
        foreach (string key in Different(a, b))
        {
            if (key == "Annots") Annotations(a.GetArray(key), b.GetArray(key));
            else if (key == "Kids") continue;   // paired one by one
            // The order of the tab key, which a new field or comment asks for in a document with tags.
            else if (key == "Tabs" && Adds(b) && b.GetName(key) == "S") continue;
            else if (UnknownInTheTree(a, b, key)) continue;
            else Differs(a.GetArray("Kids") is null ? "What a page shows, or how" : "The list of the pages");
        }
    }

    // What the format gives a meaning in a page, in the tree of the pages, in a stream or in the catalog. Most of it means nothing in the tree, and none of it is let pass there.
    private static readonly HashSet<string> Known = ["Type", "Subtype", "Parent", "Kids", "Count", "LastModified", "Resources", "MediaBox", "CropBox", "BleedBox", "TrimBox", "ArtBox", "BoxColorInfo", "Contents",
        "Rotate", "Group", "Thumb", "B", "Dur", "Trans", "Annots", "AA", "A", "Metadata", "PieceInfo", "StructParent", "StructParents", "ID", "PZ", "SeparationInfo", "Tabs", "TemplateInstantiated", "PresSteps",
        "UserUnit", "VP", "AF", "OutputIntents", "DPart", "Length", "Filter", "DecodeParms", "F", "FFilter", "FDecodeParms", "DL", "Names", "Nums", "Limits", "Dests", "Pages", "PageLabels", "PageMode", "PageLayout",
        "ViewerPreferences", "Outlines", "Threads", "OpenAction", "URI", "S", "JS", "AcroForm", "StructTreeRoot", "MarkInfo", "Lang", "SpiderInfo", "Version", "Extensions", "Legal", "Perms", "Requirements",
        "Collection", "NeedsRendering", "DSS", "OC", "OCProperties", "Prev", "Next", "First", "Last", "Root", "Size"];

    /// <summary>
    /// Whether a key in the tree of the pages means nothing to the format, and its value can lead nowhere: a short text or a number that stands there itself. Some programs leave
    /// their version there.
    /// </summary>
    private static bool UnknownInTheTree(PdfDictionary a, PdfDictionary b, string key)
    {
        return !Known.Contains(key) && Node(a) && Node(b) && Plain(a[key]) && Plain(b[key]);

        static bool Node(PdfDictionary one) => one.GetName("Type") == "Pages" && one.GetArray("Kids") is not null;
        static bool Plain(PdfObject? value) => value is null or PdfNumber or PdfString { Bytes.Length: <= 100 };
    }

    /// <summary>Whether a new signature field or a new comment lies on a page.</summary>
    private bool Adds(PdfDictionary page) => page.GetArray("Annots")?.Items.Any(item => item.Resolve() is PdfDictionary one && (_addedFields.Contains(one) || _addedComments.Contains(one))) == true;

    private void Annotations(PdfArray? a, PdfArray? b)
    {
        foreach (var (one, other) in Paired(a, b, "The order of what lies on a page"))
        {
            if (one is not null && other is not null)
            {
                if (_judged.Contains((one, other)) || Equal(one, other)) continue;
                if (IsComment(one) && IsComment(other)) Changes |= PdfSignatureChanges.Comments;
                else Differs("A link, a form field or another thing that lies on a page");
            }
            else if (other is not null && _addedFields.Contains(other)) continue;
            else if (IsComment(one ?? other!))
            {
                Changes |= PdfSignatureChanges.Comments;
                if (other is not null) _addedComments.Add(other);
            }
            else Differs(one is null ? "Something new lies on a page that is neither a comment nor a signature" : "Something that lay on a page is gone");
        }

        static bool IsComment(PdfDictionary one) => one.GetName("Subtype") is { } kind && Comments.Contains(kind) && !one.ContainsKey("AA") && !one.ContainsKey("A");
    }

    /// <summary>The entries of two lists, those with the same object number together. What is on one side only stands alone.</summary>
    private List<(PdfDictionary?, PdfDictionary?)> Paired(PdfArray? a, PdfArray? b, string order)
    {
        var all = new List<(PdfDictionary?, PdfDictionary?)>();
        var first = new Dictionary<int, (int At, PdfDictionary Value)>();
        for (int i = 0; i < (a?.Count ?? 0); i++)
            if (a![i] is PdfDictionary one && !first.TryAdd(Number(a, i), (i, one))) throw Twice();
        int before = -1;
        var seen = new HashSet<int>();
        for (int i = 0; i < (b?.Count ?? 0); i++)
        {
            Step();
            if (b![i] is not PdfDictionary other) { if (b[i] is not PdfNull) Differs(order); continue; }
            int number = Number(b, i);
            if (!seen.Add(number)) throw Twice();
            if (!first.Remove(number, out var there)) { all.Add((null, other)); continue; }
            if (there.At < before) Differs(order);
            before = there.At;
            all.Add((there.Value, other));
        }
        foreach (var (_, gone) in first.Values) all.Add((gone, null));
        return all;

        // What is written in the list itself has no number, and is known by its place.
        static int Number(PdfArray list, int i) => Last(list.Items[i])?.Number ?? -1 - i;
        static PdfFormatException Twice() => new("A list of the file has the same object twice.");
    }

    // ---- the form ----

    private sealed class FieldPair(PdfDictionary was, PdfDictionary now, FieldPair? above)
    {
        public PdfDictionary Was => was;
        public PdfDictionary Now => now;
        public FieldPair? Above => above;
        public string Name { get; } = Join(above?.Name, now);
        public string? Type => Was.GetName("FT") ?? Above?.Type;
        public PdfObject? ValueWas => Was.Get("V") ?? Above?.ValueWas;
        public PdfObject? ValueNow => Now.Get("V") ?? Above?.ValueNow;
        /// <summary>This field, or the one above it that has the value.</summary>
        public FieldPair HasValue => Now.Get("V") is null or PdfNull && Above is not null ? Above.HasValue : this;
        public int Flags => Was.Get("Ff") is PdfNumber own ? own.AsInt : Above?.Flags ?? 0;
        /// <summary>What the field says of the font that it is written in, or one above it.</summary>
        public PdfObject? Look => Was.Get("DA") is { } own and not PdfNull ? own : Above?.Look;
        /// <summary>Whether the value of the field is another one now. Set on the field itself, which comes before the places where it shows.</summary>
        public bool Filled { get; set; }
    }

    private static string Join(string? above, PdfDictionary field) =>
        field.GetText("T") is not { } own ? above ?? "" : string.IsNullOrEmpty(above) ? own : above + "." + own;

    private void PairFields(PdfArray? a, PdfArray? b, FieldPair? above, List<FieldPair> all, int depth)
    {
        if (depth > 32) throw new PdfNotSupportedException("The fields of the form lie more than 32 levels deep.");
        foreach (var (one, other) in Paired(a, b, "The order of the form fields"))
        {
            if (one is not null && other is not null)
            {
                if (!_judged.Add((one, other))) continue;
                var pair = new FieldPair(one, other, above);
                all.Add(pair);
                PairFields(one.GetArray("Kids"), other.GetArray("Kids"), pair, all, depth + 1);
            }
            else if (one is not null) Differs("A form field is gone");
            else if (above is not null) Differs("A form field has more parts, or shows at more places");
            else Added(other!, a);
        }
    }

    // What the box of a signature has. Not a layer that it can be switched on and off with, and nothing that runs.
    private static readonly HashSet<string> OfABox = ["Type", "Subtype", "FT", "T", "TU", "TM", "V", "DV", "F", "Ff", "Rect", "P", "AP", "AS", "MK", "BS", "Border", "C", "H", "M", "NM", "Q", "DA", "DR", "Lock", "SV", "Contents", "Lang", "StructParent"];

    /// <summary>Whether a new field shows anything on a page: it has a place there, or a drawing.</summary>
    private bool Shows(PdfDictionary field) =>
        field.Get("Rect") is { } place and not PdfNull && !(place is PdfArray { Count: 4 } sides && sides.Items.All(side => side.Resolve() is PdfNumber { Value: 0 }))
        || field.Get("AP") is { } looks and not PdfNull && !(looks is PdfDictionary { Entries.Count: 1 } one && one.Get("N") is PdfStream drawing && Empty(drawing));

    /// <summary>Whether a drawing has nothing in it. One that is long, or cannot be read, is not taken for an empty one.</summary>
    private bool Empty(PdfStream drawing)
    {
        Step(MostOfAnEmptyDrawing / BytesForAStep);
        if (drawing.RawData.Length > MostOfAnEmptyDrawing) return false;
        try { return !Unpacking.Unpack(drawing, MostOfAnEmptyDrawing).AsSpan().ContainsAnyExcept("\0\t\n\f\r "u8); }
        catch (PdfException) { return false; }
    }

    /// <summary>A new field is harmless only as what holds a further signature, or a time stamp that shows nowhere.</summary>
    private void Added(PdfDictionary field, PdfArray? before)
    {
        bool? stamp = field.GetDict("V") is { } value ? IsTimestamp(value) : false;
        string? name = field.GetText("T");
        if (field.GetName("FT") != "Sig" || !Holds(field, field.GetDict("V")) || field.ContainsKey("Kids") || field.ContainsKey("Parent") || field.ContainsKey("A") || field.ContainsKey("AA")
            || string.IsNullOrEmpty(name) || field.GetName("Subtype") is not (null or "Widget"))
        {
            Differs("A new form field that holds no signature");
            return;
        }
        if (stamp is null) { Differs("A new field for something that is neither plainly a signature nor plainly a time stamp"); return; }
        if (field.Entries.Keys.FirstOrDefault(key => !OfABox.Contains(key)) is { } more) { Differs($"A new signature field with the entry /{PdfForm.Cut(more)}"); return; }
        for (int i = 0; i < (before?.Count ?? 0); i++)
            if ((before![i] as PdfDictionary)?.GetText("T") == name) { Differs("A new signature field with the name of another one"); return; }
        if (stamp == true && Shows(field)) { Differs("A time stamp that shows something on a page"); return; }
        _addedFields.Add(field);
        if (stamp == true) Changes |= PdfSignatureChanges.Proofs;
        else
        {
            Changes |= PdfSignatureChanges.Signatures;
            NewSignatureField = true;
        }
        if (_locks.Covers(name)) Locked ??= name;
    }

    private void Field(FieldPair field)
    {
        var different = Different(field.Was, field.Now).Where(key => key != "Kids").ToHashSet();
        field.Filled = field.Above?.Filled == true || different.Contains("V");
        if (different.Count == 0) return;
        string shown = "\"" + PdfForm.Cut(field.Name) + "\"";
        if (_locks.Covers(field.Name)) Locked ??= field.Name;
        // A signature that locks fields makes them read-only, which takes something away and adds nothing.
        if (different.Contains("Ff") && (field.Was.Get("Ff") is PdfNumber own ? own.AsInt : field.Flags) is var flags && field.Now.GetInt("Ff") == (flags | 1))
        {
            different.Remove("Ff");
            Changes |= _signatures.Count > 0 ? PdfSignatureChanges.Signatures : PdfSignatureChanges.Fields;
        }
        if (different.Count == 0) return;
        switch (field.Type)
        {
            case "Sig":
                if (field.ValueWas is not (null or PdfNull)) Differs($"The signature field {shown}, which was signed already");
                else if (field.ValueNow is not PdfDictionary value || !Holds(field.HasValue, value) || !different.IsSubsetOf(["V", "AP", "M"])) Differs($"The signature field {shown}, without a signature in it");
                else if (IsTimestamp(value) != false) Differs($"The signature field {shown}, which holds a time stamp now, or what may be one");
                else Changes |= PdfSignatureChanges.Signatures;
                break;
            case "Tx" or "Ch" when different.IsSubsetOf(["V", "AP", "I", "RV", "M"]) && field.Filled:
            // The looks of a box that is ticked and of one that is not are there before. Only which of them shows changes.
            case "Btn" when (field.Flags & 1 << 16) == 0 && different.IsSubsetOf(["V", "AS", "M"]):
                Changes |= PdfSignatureChanges.Fields;
                break;
            default: Differs($"How the form field {shown} looks or works, and not only its value"); break;
        }
    }

    private void Form(PdfDictionary a, PdfDictionary b, List<FieldPair> fields, List<(PdfDictionary Was, PdfDictionary Now)> pages)
    {
        bool looked = false;
        // These say how fields are drawn that do not say it themselves, or all of them where the form asks viewers to draw them. A name that is added is also what a field or
        // a text box means that uses it already. Where there is nothing of that kind they change nothing that shows: they come with the box of a further signature.
        void Defaults()
        {
            if (looked) return;
            looked = true;
            if (a.Get("NeedAppearances") is PdfBool { Value: true } || Matter()) Changes |= PdfSignatureChanges.Fields;
        }

        bool Matter()
        {
            var had = a.GetDict("DR");
            var words = new HashSet<string>(StringComparer.Ordinal);
            Said(a["DA"]);
            var known = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
            foreach (var field in fields)
            {
                known.Add(field.Was);
                Said(field.Was["DA"]);
                if (field.Type != "Sig" && field.Was.GetArray("Kids") is not { Count: > 0 } && !DefaultLooks.SaysAFont(field.Look, had)) return true;
            }
            foreach (var (page, _) in pages)
                foreach (var item in page.GetArray("Annots")?.Items ?? [])
                {
                    Step();
                    if (item.Resolve() is not PdfDictionary box || known.Contains(box)) continue;
                    Said(box["DA"]);
                    // One that lies on the page and is not in the form. A viewer may draw it like the others.
                    if (box.GetName("Subtype") == "Widget" && box.GetName("FT") != "Sig" && !DefaultLooks.SaysAFont(box["DA"], had)) return true;
                }
            return b.GetDict("DR") is { } has && has.Entries.Keys.Any(kind => !Equal(had?[kind], has[kind]) && kind != "ProcSet"
                && (has.GetDict(kind) is not { } names || names.Entries.Keys.Any(name => had?.GetDict(kind)?.ContainsKey(name) != true && DefaultLooks.Meant(name, words))));

            void Said(PdfObject? da)
            {
                if (da?.Resolve() is PdfString text) Step(text.Bytes.Length);
                DefaultLooks.Words(da, words);
            }
        }
        foreach (string key in Different(a, b))
        {
            if (key == "Fields") continue;   // paired one by one
            if (key == "SigFlags" && b.GetInt(key) == (a.GetInt(key) | 3) && _signatures.Count > 0) continue;
            // Fonts for what is filled in. Those that were there stay what they were.
            if (key == "DR" && Grown(a.GetDict(key) ?? new PdfDictionary(), b.GetDict(key))) { Defaults(); continue; }
            if (key == "DA" && !a.ContainsKey(key) && b.Get(key) is PdfString) { Defaults(); continue; }
            Differs($"The entry /{key} of the form");
        }

        bool Grown(PdfDictionary before, PdfDictionary? after) => after is not null && before.Entries.Keys.All(kind =>
            Equal(before[kind], after[kind]) || before.GetDict(kind) is { } had && after.GetDict(kind) is { } has && had.Entries.Keys.All(name => Equal(had[name], has[name])));
    }

    // ---- tags ----

    /// <summary>The tags for a new signature field or a new comment, in a document that has tags: they are added at the end, and none is changed.</summary>
    private void Tags(PdfDictionary a, PdfDictionary b)
    {
        foreach (string key in Different(a, b))
        {
            bool fine = key switch
            {
                "K" => Longer(Held(a, key), Held(b, key), Tag),
                "ParentTreeNextKey" => _addedFields.Count + _addedComments.Count > 0 && b.GetInt(key) > a.GetInt(key),
                _ => false,
            };
            if (!fine) Differs("The tags for screen readers");
        }
        // The two trees are judged here and not above, as they belong together.
        long highest = Math.Max(Highest(a.GetDict("ParentTree")), a.GetInt("ParentTreeNextKey") - 1L);
        if (a.GetDict("ParentTree") is { } one && b.GetDict("ParentTree") is { } other)
            foreach (string key in Different(one, other))
                if (!(key switch
                {
                    "Kids" => Longer(Held(one, key), Held(other, key), item => item.Resolve() is PdfDictionary more && more.Entries.Keys.All(name => name is "Limits" or "Nums") && more.GetArray("Nums") is { } its && Pairs(its.Items)
                        && more.GetArray("Limits") is { Count: 2 } limits && Equal(limits.Items[0], its.Items[0]) && Equal(limits.Items[1], its.Items[^2])),
                    "Nums" => Longer(Held(one, key), Held(other, key), _ => true) && Pairs([.. Held(other, key).Skip(Held(one, key).Count)]),
                    _ => false,
                })) Differs("The tags for screen readers");

        // Each number is above those before it. One that is there already would give what is on a page another tag.
        bool Pairs(IList<PdfObject> added)
        {
            if (added.Count == 0 || added.Count % 2 != 0) return false;
            for (int i = 0; i < added.Count; i += 2)
            {
                if (added[i].Resolve() is not PdfNumber { IsInteger: true } number || number.AsLong <= highest || !Tag(added[i + 1])
                    || Held((PdfDictionary)added[i + 1].Resolve(), "K")[0].Resolve() is not PdfDictionary place || !Equal(place.GetDict("Obj")!["StructParent"], number)) return false;
                highest = number.AsLong;
            }
            return true;
        }
        bool Tag(PdfObject item) => item.Resolve() is PdfDictionary tag && tag.GetName("S") is ("Form" or "Annot") && tag.Entries.Keys.All(name => name is "S" or "P" or "Pg" or "K" or "Type" or "Lang")
            && ReferenceEquals(tag.Get("P"), b) && Held(tag, "K") is [var held] && held.Resolve() is PdfDictionary place && place.GetName("Type") == "OBJR" && place.GetDict("Obj") is { } what && (tag.GetName("S") == "Form" ? _addedFields : _addedComments).Contains(what);
        bool Longer(IList<PdfObject> before, IList<PdfObject> after, Func<PdfObject, bool> mayBeAdded) =>
            after.Count >= before.Count && before.Zip(after).All(pair => Equal(pair.First, pair.Second)) && after.Skip(before.Count).All(mayBeAdded);
        // The numbers are sorted, so the last one is the highest.
        static long Highest(PdfDictionary? numbers)
        {
            for (int guard = 0; guard < 32 && numbers?.GetArray("Kids") is { Count: > 0 } kids; guard++) numbers = kids.Items[^1].Resolve() as PdfDictionary;
            return numbers?.GetArray("Nums") is { Count: >= 2 } pairs && pairs[pairs.Count - 2] is PdfNumber last ? last.AsLong : -1;
        }
        static IList<PdfObject> Held(PdfDictionary dict, string name) => dict.Get(name) switch { PdfArray many => many.Items, null or PdfNull => [], _ => [dict[name]!] };
    }

    // ---- whether two values are the same ----

    private List<string> Different(PdfDictionary a, PdfDictionary b) => [.. a.Entries.Keys.Union(b.Entries.Keys).Where(key => !Equal(a[key], b[key]))];

    /// <summary>Whether two values are the same, with all that they lead to. Those that are judged by themselves count as the same here.</summary>
    private bool Equal(PdfObject? first, PdfObject? second)
    {
        var met = new List<(PdfObject, PdfObject)>();
        var open = new Stack<(PdfObject?, PdfObject?)>();
        open.Push((first, second));
        bool same = true;
        while (same && open.TryPop(out var next))
        {
            Step();
            var (a, b) = (next.Item1?.Resolve() ?? PdfNull.Instance, next.Item2?.Resolve() ?? PdfNull.Instance);
            switch (a, b)
            {
                case (PdfStream one, PdfStream other):
                    if (!Meet(one, other)) break;
                    Step(Math.Min(one.RawData.Length, other.RawData.Length) / BytesForAStep);
                    same = one.RawData.Span.SequenceEqual(other.RawData.Span);
                    open.Push((one.Dictionary, other.Dictionary));
                    break;
                case (PdfDictionary one, PdfDictionary other):
                    if (!Meet(one, other)) break;
                    foreach (var (key, value) in one.Entries) open.Push((value, other[key]));
                    foreach (var (key, value) in other.Entries) if (!one.ContainsKey(key)) open.Push((null, value));
                    break;
                case (PdfArray one, PdfArray other):
                    if (!Meet(one, other)) break;
                    same = one.Count == other.Count;
                    for (int i = 0; same && i < one.Count; i++) open.Push((one.Items[i], other.Items[i]));
                    break;
                case (PdfString one, PdfString other):
                    Step(Math.Min(one.Bytes.Length, other.Bytes.Length) / BytesForAStep);
                    same = one.Bytes.AsSpan().SequenceEqual(other.Bytes);
                    break;
                case (PdfName one, PdfName other): same = one.Value == other.Value; break;
                case (PdfNumber one, PdfNumber other): same = one.Value.Equals(other.Value) && one.AsLong == other.AsLong; break;
                case (PdfBool one, PdfBool other): same = one.Value == other.Value; break;
                case (PdfNull, PdfNull): break;
                default: same = false; break;
            }
        }
        // Where something is different, what was met on the way may be so too.
        if (!same) foreach (var pair in met) _judged.Remove(pair);
        return same;

        bool Meet(PdfObject a, PdfObject b)
        {
            if (!_judged.Add((a, b))) return false;
            Step(StepsForAPair);
            met.Add((a, b));
            return true;
        }
    }

    private sealed class ByIdentity : IEqualityComparer<(PdfObject, PdfObject)>
    {
        public bool Equals((PdfObject, PdfObject) x, (PdfObject, PdfObject) y) => ReferenceEquals(x.Item1, y.Item1) && ReferenceEquals(x.Item2, y.Item2);
        public int GetHashCode((PdfObject, PdfObject) pair) => HashCode.Combine(RuntimeHelpers.GetHashCode(pair.Item1), RuntimeHelpers.GetHashCode(pair.Item2));
    }
}

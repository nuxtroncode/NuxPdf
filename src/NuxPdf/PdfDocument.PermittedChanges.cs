using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf;

public sealed partial class PdfDocument
{
    /// <summary>
    /// Lets a save go on when the file permits what was changed: the rule for a file that anyone can open and that was opened
    /// without its owner password. The file is read a second time and taken through the calls that set fields, as
    /// <see cref="RequireOnlyFilled"/> does, and the two documents are compared place by place. Where they differ says which
    /// permission it takes, whatever way the change was made.
    /// <para>Called when the document is ready to be written, before anything is.</para>
    /// </summary>
    /// <exception cref="PdfPasswordException">Something was changed that the file does not permit.</exception>
    private void RequirePermitted()
    {
        PdfPasswordException? refused = null;
        if (Security.PermitsFilling)
        {
            try
            {
                RequireOnlyFilled();
                return;
            }
            // More than values was changed. Which permission that takes is found below, and this is thrown on where there is none.
            catch (PdfPasswordException e) { refused = e; }
        }
        // So that every repair is known, and what cannot be written is told before anything is compared.
        else AsWritten();
        var (needed, filled) = NeededPermissions();
        var missing = needed & ~Security.Permissions;
        filled &= !Security.PermitsFilling;
        if (missing != 0 || filled) throw Security.NotPermitted(missing, filled, refused);
        // A difference that takes no permission, such as another order of entries, is one all the same where nothing but filling in is permitted.
        if (refused is not null && !Security.PermitsMoreThanFilling) throw refused;
    }

    /// <summary>The permissions that this document as it is takes, compared with its file, and whether fields were set.</summary>
    private (PdfPermissions Needed, bool Filled) NeededPermissions()
    {
        const PdfPermissions AField = PdfPermissions.Modify | PdfPermissions.Annotate;
        PdfDocument? twin = null;
        try { twin = new PdfDocument(_file!.Again()); }
        // The password opened the file once, and does not fit it now: it is another file.
        catch (PdfPasswordException) { }
        if (twin?._file!.Decryptor is not { } lockNow || lockNow.Identity != _file!.Decryptor!.Identity)
            throw PdfSecurity.NotOnlyFilled("the bytes the document was opened from were changed since, and are no longer the same protected file");

        PdfPermissions needed = 0;
        bool filled = false;
        // Written anew, a damaged file is another than it was, and so is a signature that no longer fits its file.
        // Smaller pictures are made only while the file is written.
        if (_log.FirstRepair is not null || twin.SignedBy() is not null || MaxImageResolution is not null) needed |= PdfPermissions.Modify;

        var here = new HashSet<int>(_pages.Select(NumberInTheFile));
        for (int at = 0; at < _filled!.Count; at++)
        {
            var (entry, call, savedAt) = _filled[at];
            if (call is null)
            {
                // A page that was taken out is taken out there too: what led to it goes with it, and that is part of taking it out.
                if (at == _filled.Count - 1)
                    for (int page = twin._pages.Count - 1; page >= 0; page--)
                        if (!here.Contains(NumberInTheFile(twin._pages[page])))
                        {
                            twin.RemovePage(page);
                            needed |= PdfPermissions.Assemble;
                        }
                twin._savingAt = savedAt;
                twin._changedAsOpened = entry != 0;
                twin.MakeReadyToWrite()();
                continue;
            }
            filled = true;
            // As in RequireOnlyFilled: a call that cannot be repeated is found below as a difference.
            try
            {
                if (twin.OwnForm?.EntryAt(entry) is not { } field) continue;
                if (field.AnyEntryIsReadOnly) needed |= AField;
                call(field);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException or PdfNotSupportedException) { needed |= AField; }
        }

        // The pages of the file that are in both, which are compared by themselves, and so are the comments on them.
        var pairs = new List<(PdfPage Mine, PdfPage Theirs)>();
        var theirs = new Dictionary<int, PdfPage>();
        foreach (var page in twin._pages) theirs.TryAdd(NumberInTheFile(page), page);
        foreach (var page in _pages)
            if (theirs.Remove(NumberInTheFile(page), out var there)) pairs.Add((page, there));
        // A page that is no object of the file, or is listed twice, cannot be told from one that was added.
        if (twin._pages.Exists(page => NumberInTheFile(page) == 0) || twin._pages.DistinctBy(NumberInTheFile).Count() < twin._pages.Count) needed |= PdfPermissions.Modify;
        bool samePages = pairs.Count == _pages.Count && pairs.Count == twin._pages.Count && pairs.Select(pair => pair.Theirs).SequenceEqual(twin._pages);
        if (!samePages) needed |= PdfPermissions.Assemble;

        var comparison = new Comparison();
        comparison.Pair(CatalogAsItIs, twin.CatalogAsItIs);
        comparison.Pair(CatalogAsItIs.GetDict("Pages")!, twin.CatalogAsItIs.GetDict("Pages")!);
        var annotations = new List<(Annotations Mine, Annotations Theirs)>();
        foreach (var (mine, there) in pairs)
        {
            comparison.Pair(mine.Dict, there.Dict);
            var (a, b) = (new Annotations(mine.Dict), new Annotations(there.Dict));
            annotations.Add((a, b));
            foreach (var (number, comment) in a.Numbers)
                if (b.Numbers.TryGetValue(number, out var same)) comparison.Pair(comment, same);
        }

        // Asked only where the answer can add something, so that no object is gone through again for each page that has it.
        void Unless(bool same, PdfPermissions takes) => needed |= same ? 0 : takes;
        bool Has(PdfPermissions all) => (needed & all) == all;
        void Compare(PdfObject? mine, PdfObject? there, PdfPermissions takes)
        {
            if (!Has(takes)) Unless(comparison.Same(mine, there), takes);
        }
        void Entries(PdfDictionary mine, PdfDictionary there, Func<string, PdfPermissions?> takes)
        {
            foreach (string key in mine.Entries.Keys.Union(there.Entries.Keys).ToList())
                if (takes(key) is { } right) Compare(mine.Entries.GetValueOrDefault(key), there.Entries.GetValueOrDefault(key), right);
        }
        Entries(TrailerAsItIs, twin.TrailerAsItIs, key => key is "Root" or "ID" ? null : PdfPermissions.Modify);
        Entries(CatalogAsItIs, twin.CatalogAsItIs, key => key switch
        {
            "Pages" => null,
            "Outlines" => PdfPermissions.Assemble,
            // The numbers move with the pages.
            "PageLabels" => samePages ? PdfPermissions.Modify : PdfPermissions.Assemble,
            "AcroForm" => AField,
            _ => PdfPermissions.Modify,
        });
        for (int i = 0; i < pairs.Count; i++)
        {
            Entries(pairs[i].Mine.Dict, pairs[i].Theirs.Dict, key => key switch
            {
                "Parent" or "Annots" => null,
                "Rotate" => PdfPermissions.Assemble,
                _ => PdfPermissions.Modify,
            });
            var (mine, there) = annotations[i];
            if (!Has(PdfPermissions.Annotate)) Unless(comparison.SameOnes(mine.Comments, there.Comments), PdfPermissions.Annotate);
            if (!Has(AField)) Unless(comparison.SameOnes(mine.Others, there.Others), AField);
        }
        return (needed, filled);
    }

    /// <summary>The number a page has in the file this document was opened from: 0 for a page that was added, and for one that the file has no object for.</summary>
    private static int NumberInTheFile(PdfPage page) => page.RefAsItIs is { Number: > 0 } named && ReferenceEquals(named.File, page.Document._file) ? named.Number : 0;

    /// <summary>What lies on a page, comments apart from the rest: links, fields, media, and a comment that does something when it is clicked.</summary>
    private sealed class Annotations
    {
        private static bool IsAComment(string kind) => kind is "Text" or "FreeText" or "Line" or "Square" or "Circle" or "Polygon" or "PolyLine" or "Highlight" or "Underline" or "Squiggly" or "StrikeOut" or "Stamp" or "Caret" or "Ink" or "Popup";

        public readonly List<PdfObject> Comments = [], Others = [];
        /// <summary>The comments that are objects of the file, by their numbers.</summary>
        public readonly Dictionary<int, PdfDictionary> Numbers = [];

        public Annotations(PdfDictionary page)
        {
            if (page.Get("Annots") is not (null or PdfNull) and not PdfArray and var odd) Others.Add(odd);
            foreach (var item in page.GetArray("Annots")?.Items ?? [])
            {
                bool comment = item.Resolve() is PdfDictionary d && d.GetName("Subtype") is { } kind && IsAComment(kind) && !d.ContainsKey("A") && !d.ContainsKey("AA") && !d.ContainsKey("FT");
                (comment ? Comments : Others).Add(item);
                if (comment && item is PdfRef { File: not null, Number: > 0 } named) Numbers.TryAdd(named.Number, (PdfDictionary)named.Resolve());
            }
        }
    }

    /// <summary>Whether two documents have the same at a place, with everything it leads to.</summary>
    private sealed class Comparison
    {
        private readonly Dictionary<PdfDictionary, PdfDictionary> _pairs = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<PdfDictionary> _paired = new(ReferenceEqualityComparer.Instance);
        // What was found to be the same, or is being compared: objects can lead back to themselves.
        private readonly HashSet<(PdfObject, PdfObject)> _same = new(ByReference.Instance);

        /// <summary>Two dictionaries that stand for each other: they are compared by themselves, and not where something leads to them.</summary>
        public void Pair(PdfDictionary mine, PdfDictionary theirs)
        {
            _pairs[mine] = theirs;
            _paired.Add(theirs);
        }

        /// <summary>Whether two lists have the same things, each compared even where it is one of a pair.</summary>
        public bool SameOnes(List<PdfObject> mine, List<PdfObject> theirs) =>
            mine.Count == theirs.Count && mine.Zip(theirs).All(pair => Same(pair.First, pair.Second, itself: true));

        public bool Same(PdfObject? mine, PdfObject? theirs, bool itself = false)
        {
            var added = new List<(PdfObject, PdfObject)>();
            // Not by calls in calls: a chain of objects can be as long as the file.
            var left = new Stack<(PdfObject?, PdfObject?)>();
            left.Push((mine, theirs));
            while (left.TryPop(out var next))
            {
                if (!One(next.Item1?.Resolve() ?? PdfNull.Instance, next.Item2?.Resolve() ?? PdfNull.Instance, itself, left, added))
                {
                    foreach (var pair in added) _same.Remove(pair);
                    return false;
                }
                itself = false;
            }
            return true;
        }

        private bool One(PdfObject a, PdfObject b, bool itself, Stack<(PdfObject?, PdfObject?)> left, List<(PdfObject, PdfObject)> added)
        {
            switch (a, b)
            {
                case (PdfNull, PdfNull): return true;
                case (PdfBool x, PdfBool y): return x.Value == y.Value;
                case (PdfNumber x, PdfNumber y): return x.IsInteger == y.IsInteger && x.Value.Equals(y.Value) && x.AsLong == y.AsLong;
                case (PdfName x, PdfName y): return x.Value == y.Value;
                case (PdfString x, PdfString y): return x.Bytes.AsSpan().SequenceEqual(y.Bytes);
                case (PdfDictionary x, PdfDictionary y) when !itself && (_pairs.ContainsKey(x) || _paired.Contains(y)):
                    return _pairs.TryGetValue(x, out var pair) && ReferenceEquals(pair, y);
                case (PdfArray x, PdfArray y):
                    if (x.Count != y.Count) return false;
                    if (!New(x, y)) return true;
                    for (int i = 0; i < x.Count; i++) left.Push((x.Items[i], y.Items[i]));
                    return true;
                case (PdfDictionary x, PdfDictionary y):
                    if (New(x, y)) Entries(x, y);
                    return true;
                case (PdfStream x, PdfStream y):
                    if (!New(x, y)) return true;
                    if (!x.RawData.Span.SequenceEqual(y.RawData.Span)) return false;
                    Entries(x.Dictionary, y.Dictionary, "Length");
                    return true;
                default: return false;
            }

            bool New(PdfObject x, PdfObject y)
            {
                if (!_same.Add((x, y))) return false;
                added.Add((x, y));
                return true;
            }
            // An entry that is there on one side alone is compared with null, which counts as missing.
            void Entries(PdfDictionary x, PdfDictionary y, string? but = null)
            {
                foreach (var (key, value) in x.Entries) if (key != but) left.Push((value, y.Entries.GetValueOrDefault(key)));
                foreach (var (key, value) in y.Entries) if (key != but && !x.Entries.ContainsKey(key)) left.Push((null, value));
            }
        }

        private sealed class ByReference : IEqualityComparer<(PdfObject, PdfObject)>
        {
            public static readonly ByReference Instance = new();
            public bool Equals((PdfObject, PdfObject) a, (PdfObject, PdfObject) b) => ReferenceEquals(a.Item1, b.Item1) && ReferenceEquals(a.Item2, b.Item2);
            public int GetHashCode((PdfObject, PdfObject) pair) => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(pair.Item1), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(pair.Item2));
        }
    }
}

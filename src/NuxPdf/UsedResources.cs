using System.Runtime.InteropServices;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// Finds which entries of a list of resources (<c>/Resources</c>) content can use, so that a page takes along what it
/// shows, and not what other pages that share the list show (NUXPDF-166).
/// </summary>
/// <remarks>
/// <para>Every name in the content counts, whatever stands around it: also one in a string, a comment or the data of
/// a picture, and in every kind of resource that has an entry of that name. That can keep too much and never too
/// little, and no operator has to be understood for it.</para>
/// <para>Content that a page leads to and that has no resources of its own takes its names from the page, or from
/// what it is drawn by: old files have such forms, patterns, glyphs of Type 3 fonts and appearances of annotations.
/// So their names count too, and so does a name that resources of its own lack: some viewers look for it there.</para>
/// <para>Where it cannot be told, because content is damaged or there is too much of it, <see cref="Users.Doubt"/> says
/// why. The caller then keeps everything.</para>
/// </remarks>
internal sealed class UsedResources
{
    /// <summary>
    /// The kinds of resources from which entries are taken out: what can hold data of a page, and fonts, for their size. The others,
    /// colours for the most part, hold none, and some of them are used without being named (/DefaultRGB).
    /// </summary>
    public static readonly string[] Kinds = ["XObject", "Pattern", "Properties", "Font", "ExtGState"];

    private static readonly int Properties = Array.IndexOf(Kinds, "Properties");

    // One content stream, or those of one page, may unpack to this much, and its names may take about as many bytes as the second.
    private const int Limit = 64 * 1024 * 1024, NamesLimit = 16 * 1024 * 1024;
    // How deep forms, patterns and the like may lie in one another.
    private const int MaxDepth = 100;
    // What one call or one save may do in all, however many pages and forms it looks at: unpack so many bytes and look
    // up so many names (a long one counts for several), and more for each byte that the content has in the file. That is a second or two of work.
    // Text and drawings unpack to 5 or 10 times their size, and stay below in a file of any size. Content that says the
    // same over and over, such as white bitmaps in it, can unpack to some hundred times its size: a few hundred megabytes or more
    // of that can be over it. Then everything is kept, with a warning, and a document opened in strict mode refuses.
    private const long FreeBytes = 256L << 20, BytesPerByte = 100, FreeSteps = 4_000_000, StepsPerByte = 4;

    /// <summary>What one content stream names. The ends are for a name that is divided over two streams of a page: what follows its last slash, if nothing ends it, and what stands before the first white space or delimiter.</summary>
    private sealed record Names(HashSet<string> All, long Cost, byte[]? Tail, byte[] Head, bool HeadIsAll, int Length, string? Doubt, (ReadOnlyMemory<byte> Data, PdfObject? Filter, PdfObject? Parms) From);

    // What was read. It is let go when it holds much, and read again then, which counts again.
    private readonly Dictionary<PdfStream, Names> _read = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfArray, (HashSet<string> All, long Cost, string? Doubt)> _readTogether = new(ReferenceEqualityComparer.Instance);
    private long _held, _heldTogether;

    /// <summary>
    /// What tells whether pages share a list of resources: the list, and each of <see cref="Kinds"/> in it as it stands there,
    /// which is a reference where it is an object of its own. Nothing is read from the file for it.
    /// </summary>
    public static IEnumerable<PdfObject> ListsOf(PdfDictionary page)
    {
        if (page.GetDict("Resources") is not { } resources) yield break;
        yield return resources;
        foreach (string kind in Kinds) if (resources[kind] is { } entry and not PdfNull) yield return entry;
    }

    /// <summary>Counts a page for each list that it has.</summary>
    public static void Count(PdfDictionary page, Dictionary<PdfObject, int> pages)
    {
        foreach (var list in ListsOf(page)) pages[list] = pages.GetValueOrDefault(list) + 1;
    }

    /// <summary>What is said where <see cref="Users.Doubt"/> kept everything.</summary>
    public static string Kept(string doubt) => doubt + " So NuxPdf cannot tell which pictures, forms and other resources are used there. Everything in the list of resources was kept, and what other pages show, removed ones or ones that were not imported, may still be in it.";

    /// <summary>What is said where the settings of a form have the list of pages that are not there.</summary>
    public const string KeptBeside = "Something beside the pages, such as the settings of the form fields (/DR), has the same list of resources as pages that were removed or not imported. NuxPdf cannot tell what is used of it, so everything in it was kept, and what those pages show may still be in it.";

    /// <summary>Collects what is used of one list of resources, by one page or by several that have the same.</summary>
    public Users Of(PdfDictionary resources) => new(this, resources);

    /// <summary>
    /// The list without the entries of <see cref="Kinds"/> that are not used, or null when all are used. The list itself stays as it is.
    /// </summary>
    /// <param name="resources">The list.</param>
    /// <param name="used">What is used of it.</param>
    /// <param name="cuts">Whether entries are taken out of a kind, given as it stands in the list.</param>
    public static PdfDictionary? Without(PdfDictionary resources, UsedNames used, Func<PdfObject, bool> cuts)
    {
        PdfDictionary? kept = null;
        // The list of names that are used is gone through and not the entries: pages can share a list of any length.
        foreach (string kind in Kinds)
            if (resources[kind] is { } entry && cuts(entry) && resources.GetDict(kind) is { } all && used.Only(all) is { } some)
                (kept ??= new PdfDictionary(resources))[kind] = some;
        return kept;
    }

    /// <summary>The entries whose names are used, each of which is given once, in the order of their names, or null when all are.</summary>
    public static PdfDictionary? Only(PdfDictionary entries, IReadOnlyCollection<string> used)
    {
        var names = used.Where(entries.ContainsKey).ToList();
        if (names.Count == entries.Entries.Count) return null;
        names.Sort(StringComparer.Ordinal);
        var kept = new PdfDictionary();
        foreach (string name in names) kept[name] = entries[name];
        return kept;
    }

    /// <summary>What is used of one list of resources.</summary>
    internal sealed class Users(UsedResources read, PdfDictionary resources)
    {
        private readonly HashSet<string> _known = new(StringComparer.Ordinal);
        private readonly List<string> _names = [];
        // Content that was looked at, each with the resources of its own, and pages' contents and annotations.
        private readonly HashSet<(PdfObject, PdfDictionary?)> _seen = [];
        private readonly HashSet<PdfObject> _contents = new(ReferenceEqualityComparer.Instance);
        private readonly PdfDictionary?[] _kinds = KindsOf(resources);
        // The other lists that content has, and the names that some content found in no list of its own.
        private readonly HashSet<PdfDictionary> _inner = new(ReferenceEqualityComparer.Instance);
        private readonly List<PdfDictionary?[]> _lists = [];
        private readonly HashSet<string> _lacking = new(StringComparer.Ordinal);
        private readonly List<string> _lackingInOrder = [];

        /// <summary>The names that are used, each once, in the order they were found.</summary>
        public IReadOnlyList<string> Names => _names;

        /// <summary>Why it cannot be told what is used, as the start of a sentence, or null when it can.</summary>
        public string? Doubt { get; set; }

        /// <summary>How much was looked up to find them, also names that are none of this list.</summary>
        public long Steps { get; private set; }

        /// <summary>A page that has these resources: its content and what its annotations look like.</summary>
        public void Page(PdfDictionary page)
        {
            if (!Goes(1)) return;
            switch (page.Get("Contents"))
            {
                case PdfStream one when _contents.Add(one): Take(read.Read(one)); break;
                case PdfArray several when _contents.Add(several): Take(read.Read(several)); break;
            }
            foreach (var item in page.GetArray("Annots")?.Items ?? [])
            {
                if (!Goes(1)) return;
                if (item.Resolve() is not PdfDictionary annotation || !_contents.Add(annotation)) continue;
                // Its appearances, each for a state or not, and the icons of a button.
                foreach (string key in new[] { "AP", "MK" })
                    foreach (var (_, look) in annotation.GetDict(key)?.Entries ?? [])
                    {
                        if (look.Resolve() is PdfDictionary states) foreach (var state in states.Entries.Values) Visit(state, 1);
                        else Visit(look, 1);
                    }
                if (annotation.Get("DA") is PdfString text) Content(text.Bytes);
            }
        }

        /// <summary>A form, a pattern, an appearance or a Type 3 font that has these resources.</summary>
        public void Holder(PdfObject holder) => Visit(holder, 0);

        /// <summary>
        /// Goes on with the names that content draws with and that neither this list has nor a list of its own. For a form, a font or an
        /// appearance, a viewer takes such a name from what it is drawn by, a page for one. A form found there that has no list
        /// draws with the names of this one, which its own content does not show. So what lists of pages, and of what was met,
        /// have under such a name is looked at as if this drew it: see <see cref="DrawingNames"/>.
        /// </summary>
        /// <returns>Why it cannot be told what is used, where a name leads to more than is looked at, or null.</returns>
        public string? FollowMissingNames(DrawingNames met, DrawingNames? ofPages = null)
        {
            for (; _asked < _lackingInOrder.Count && Doubt is null; _asked++)
            {
                string name = _lackingInOrder[_asked];
                if (_asked % 8 == 0 && !Goes(1)) break;
                bool here = false;
                foreach (var kind in _kinds) here |= Has(kind, name);
                if (here) continue;
                for (var from = met; from is not null; from = ReferenceEquals(from, met) ? ofPages : null)
                {
                    if (from.Under(name) is not { } found) return DrawingNames.Doubt(from.Spent);
                    foreach (var one in found) Visit(one, 1);
                }
            }
            return null;
        }
        private int _asked;

        /// <summary>
        /// Lets go of what read the content, when a call is over. What was found stays: the names, and what was looked at, which stands
        /// for the copy that was made then, whatever a program does to the source afterwards.
        /// </summary>
        public void Rest() => read = null!;

        /// <summary>
        /// Goes on in a later call, for a copy that was made with the names so far: every name that was lacking is looked for in the lists
        /// as they are now, and what was not under it before is looked at as if this drew it. <see cref="Names"/> grows by what that uses.
        /// </summary>
        /// <param name="now">What reads content in this call.</param>
        /// <param name="lists">The lists to look in.</param>
        /// <param name="also">Things that were not drawn with this list so far and are now, the entries that a copy has got since.</param>
        /// <returns>Why it cannot be told what is used, or null.</returns>
        public string? FollowAgain(UsedResources now, IReadOnlyList<DrawingNames> lists, IEnumerable<PdfObject>? also = null)
        {
            read = now;
            foreach (var one in also ?? []) Visit(one, 1);
            // What is found under one name can lack another, which the lists before it are asked for too.
            for (int lacking = -1; lacking < _lackingInOrder.Count && Doubt is null;)
            {
                lacking = _lackingInOrder.Count;
                foreach (var from in lists)
                {
                    _asked = 0;
                    if ((Doubt ??= FollowMissingNames(from)) is not null) break;
                }
            }
            return Doubt;
        }

        /// <summary>The names that content which draws with the list has in no list of its own.</summary>
        public IReadOnlyList<string> Lacking => _lackingInOrder;

        /// <summary>Content that was read already.</summary>
        public void Content(ReadOnlySpan<byte> content) => Take(read.Scan(content) is var (all, cost) ? (all, cost, null) : ([], 0, "The content of a page names more than NuxPdf keeps here."));

        /// <summary>The same for content whose names were read: see <see cref="NamesIn"/>.</summary>
        public void Content((HashSet<string> All, long Cost) names) => Take((names.All, names.Cost, null));

        private void Take(Names of) => Take((of.All, of.Cost, of.Doubt));

        private void Take((HashSet<string> All, long Cost, string? Doubt) of)
        {
            Doubt ??= of.Doubt;
            if (!Goes(of.Cost)) return;
            foreach (string name in of.All) Use(name, 0);
        }

        /// <summary>Whether there is no doubt, also not for the work that is about to be done.</summary>
        private bool Goes(long steps)
        {
            read.Work(steps);
            Steps += steps;
            return (Doubt ??= read._spent) is null;
        }

        private void Use(string name, int depth)
        {
            if (Doubt is not null || !_known.Add(name)) return;
            _names.Add(name);
            LookUp(name, _kinds, depth);
        }

        /// <summary>Goes on with what a name stands for: it may be drawn with names of the page. What only holds a layer or a list of properties leads no further.</summary>
        private void LookUp(string name, PdfDictionary?[] kinds, int depth)
        {
            for (int kind = 0; kind < Kinds.Length; kind++)
                if (kind != Properties && kinds[kind]?[name] is { } entry) Visit(entry, depth + 1);
        }

        /// <summary>Looks at something that can be drawn, or that holds such a thing.</summary>
        /// <param name="what">A form, a pattern, a font or a graphics state. Anything else, a picture for one, has no names.</param>
        /// <param name="depth">How deep it lies.</param>
        private void Visit(PdfObject what, int depth)
        {
            if (!Goes(1)) return;
            if (depth > MaxDepth) { Doubt = PdfWarningLog.Say($"Forms or patterns of a page are nested more than {MaxDepth} deep."); return; }
            switch (what.Resolve())
            {
                case PdfStream drawn when drawn.Dictionary.GetName("Subtype") != "Image": Drawn(drawn, drawn.Dictionary.GetDict("Resources"), depth); break;
                case PdfDictionary font when font.GetDict("CharProcs") is { } glyphs:
                    if (!_seen.Add((font, null))) break;
                    var own = font.GetDict("Resources");
                    // A glyph can lack a name in a list of its own that the font has.
                    if (own is not null) Within(own, depth);
                    foreach (var glyph in glyphs.Entries.Values)
                        if (Goes(1) && glyph.Resolve() is PdfStream drawing) Drawn(drawing, drawing.Dictionary.GetDict("Resources") ?? own, depth + 1);
                    break;
                case PdfDictionary state when state.ContainsKey("SMask") || state.ContainsKey("ExtGState") || state.ContainsKey("Font"):
                    if (!_seen.Add((state, null))) break;
                    if (state.Get("SMask") is PdfDictionary mask && mask["G"] is { } group) Visit(group, depth + 1);
                    // The graphics state of a pattern that is a shading, and the font that a state sets.
                    if (state.Get("ExtGState") is PdfDictionary inner) Visit(inner, depth + 1);
                    if (state.GetArray("Font") is { Count: > 0 } set) Visit(set.Items[0], depth + 1);
                    break;
            }
        }

        /// <summary>
        /// Content with resources of its own, or none. Some viewers take a name that its own list lacks from what it is drawn by, and in the
        /// end from the page. So such a name counts for the page as well, and is looked up in every list that was met on the way.
        /// A name that its own list has, in the kinds that the page has it in too, is not one of the page.
        /// </summary>
        private void Drawn(PdfStream stream, PdfDictionary? own, int depth)
        {
            if (!_seen.Add((stream, own))) return;
            var names = read.Read(stream);
            Doubt ??= names.Doubt;
            if (!Goes(names.Cost)) return;
            var kinds = own is null || ReferenceEquals(own, resources) ? null : Within(own, depth);
            foreach (string name in names.All)
            {
                bool found = false, ofPage = kinds is null;
                for (int kind = 0; kind < Kinds.Length; kind++)
                {
                    bool here = Has(_kinds[kind], name);
                    if (kinds is null) found |= here && own is not null;
                    else if (Has(kinds[kind], name)) found = true;
                    else ofPage |= here;
                }
                if (ofPage) Use(name, depth);
                if (kinds is not null && found) LookUp(name, kinds, depth);
                if (!found) Lacks(name, depth);
                if (Doubt is not null) return;
            }
        }

        /// <summary>Whether a list has something by a name. One that is null, or that refers to no object, is none.</summary>
        private static bool Has(PdfDictionary? entries, string name) => entries?[name] is { } entry && entry.Resolve() is not PdfNull;

        /// <summary>A name that content has in no list of its own.</summary>
        private void Lacks(string name, int depth)
        {
            if (!_lacking.Add(name)) return;
            _lackingInOrder.Add(name);
            // One that comes to it while this goes on looks for the name itself.
            int lists = _lists.Count;
            for (int i = 0; i < lists && Goes(1); i++) LookUp(name, _lists[i], depth);
        }

        /// <summary>A list that content below the page has. What was lacking so far is looked up in it.</summary>
        private PdfDictionary?[] Within(PdfDictionary own, int depth)
        {
            var kinds = KindsOf(own);
            if (ReferenceEquals(own, resources) || !_inner.Add(own)) return kinds;
            _lists.Add(kinds);
            int lacking = _lackingInOrder.Count;
            for (int kind = 0; kind < Kinds.Length; kind++)
            {
                if (kind == Properties || kinds[kind] is not { } entries) continue;
                // The shorter of the two is gone through.
                if (!Goes(Math.Min(entries.Entries.Count, lacking))) break;
                if (entries.Entries.Count <= lacking)
                {
                    foreach (var (name, entry) in entries.Entries) if (_lacking.Contains(name)) Visit(entry, depth + 1);
                }
                else for (int i = 0; i < lacking; i++) if (entries[_lackingInOrder[i]] is { } entry) Visit(entry, depth + 1);
            }
            return kinds;
        }

        private static PdfDictionary?[] KindsOf(PdfDictionary list) => [.. Kinds.Select(list.GetDict)];
    }

    // What the call or the save has unpacked and looked up so far, for how many bytes of the file, and what is said when that is too much.
    private readonly HashSet<PdfStream> _paid = new(ReferenceEqualityComparer.Instance);
    private long _unpacked, _steps, _raw;
    private string? _spent;

    // Said of a sound file too, where form objects lie many deep in one another and each has a list of its own: every one of them is
    // looked at from each that leads to it, so a thousand of them, a hundred deep, come to some ten million look-ups.
    private static readonly string TooMuchToLookUp = PdfWarningLog.Say($"The pages and the forms in them name more than NuxPdf looks up here: over {FreeSteps:N0} look-ups in one call or one save, and {StepsPerByte} more for each byte of their content, which form objects that lie many deep in one another come to when each has a list of its own.");

    private void Work(long steps)
    {
        if ((_steps += steps) > FreeSteps + StepsPerByte * _raw) _spent ??= TooMuchToLookUp;
    }

    private void Pay(PdfStream stream) { if (_paid.Add(stream)) _raw += stream.RawData.Length; }

    /// <summary>Another call goes on with what was read, and has all of its own allowance.</summary>
    public void BeginAgain()
    {
        _paid.Clear();
        (_unpacked, _steps, _raw, _spent) = (0, 0, 0, null);
        // An array can have another stream in it by now. And not more than some 40 MB is kept between the calls.
        _readTogether.Clear();
        _held -= _heldTogether;
        _heldTogether = 0;
        if (_held > 500_000) { _read.Clear(); _held = 0; }
    }

    private static long Held(Names names) => names.Cost + (names.Head.Length + (names.Tail?.Length ?? 0)) / 64;

    private void Unpacked(PdfStream stream, long bytes)
    {
        // Data that is read again, because it was let go or many pages have it, gives nothing more.
        Pay(stream);
        if ((_unpacked += bytes) > FreeBytes + BytesPerByte * _raw) _spent ??= "The content of the pages, with the forms in it, unpacks to more than NuxPdf reads here.";
    }

    /// <summary>What the content streams of a page name together.</summary>
    private (HashSet<string> All, long Cost, string? Doubt) Read(PdfArray streams)
    {
        if (_readTogether.TryGetValue(streams, out var known)) return known;
        var all = new HashSet<string>(StringComparer.Ordinal);
        string? doubt = null;
        long length = 0, cost = 0;
        // The start of a name that the streams so far broke off in. Viewers read a line end between two streams, or do not.
        List<byte>? broken = null;
        void Joined()
        {
            if (broken is null) return;
            // It is made anew with each stream that goes on with it.
            Work(broken.Count / 8);
            cost += Add(all, CollectionsMarshal.AsSpan(broken));
        }
        foreach (var item in streams.Items)
        {
            if (item.Resolve() is not PdfStream stream) continue;
            var names = Read(stream);
            Work(1 + names.Cost);
            cost += names.Cost;
            if ((doubt ??= names.Doubt ?? _spent) is not null) break;
            all.UnionWith(names.All);
            if ((length += names.Length) > Limit) doubt ??= PdfWarningLog.Say($"The content of a page unpacks to more than {Limit:N0} bytes, which is more than NuxPdf reads here.");
            if (doubt is not null) break;
            if (broken is not null)
            {
                broken.AddRange(names.Head);
                Joined();
                if (names.HeadIsAll) continue;
            }
            broken = names.Tail is null ? null : [.. names.Tail];
        }
        Hold(cost);
        _heldTogether += cost;
        return _readTogether[streams] = (all, cost, doubt);
    }

    /// <summary>What one content stream names, read once.</summary>
    private Names Read(PdfStream stream)
    {
        var from = (stream.RawData, stream.Dictionary.Get("Filter"), stream.Dictionary.Get("DecodeParms"));
        if (_read.TryGetValue(stream, out var known) && known.From.Equals(from)) { Pay(stream); return known; }
        var limit = DecodeLimit.Here(stream, Limit);
        Names Doubtful(string why) => new([], 1, null, [], false, 0, why, from);
        // How far it was unpacked is not known. One byte can stand for a thousand or so, and through several filters for any number.
        Names Refused(string why)
        {
            Unpacked(stream, stream.Dictionary.Get("Filter") is PdfArray { Count: > 1 } ? limit.Bytes : Math.Min(limit.Bytes, 1100L * stream.RawData.Length));
            return Doubtful(why);
        }
        Names names;
        try
        {
            // Nothing is reported by this: what it means that the content cannot be read, the caller says.
            byte[] data = Filters.Decode(stream, limit, out string? damage, out string? passedOver);
            Unpacked(stream, Math.Max(limit.Made, data.Length));
            string Which() => Filters.Capital(Filters.Describe(stream));
            if (stream.Dictionary.Get("F") is PdfString or PdfDictionary) names = Doubtful($"{Which()} has its data in another file.");
            else if ((damage ?? passedOver) is { } why) names = Doubtful($"The data of {Filters.Describe(stream)} is damaged: {why}.");
            else if (Scan(data) is not var (all, cost)) names = Doubtful($"{Which()} names more than NuxPdf keeps here.");
            else
            {
                int head = 0, last = data.Length;
                while (head < data.Length && InName(data[head])) head++;
                while (last > 0 && InName(data[last - 1])) last--;
                names = new(all, cost, last > 0 && data[last - 1] == '/' ? data[last..] : null, data[..head], head == data.Length, data.Length, null, from);
            }
        }
        // Also over a limit that the program gave for the file: that is no reason to refuse what never asked for the data before.
        catch (PdfFormatException e) { names = Refused(e.Message); }
        catch (PdfNotSupportedException e) { names = Refused(e.Message); }
        Hold(Held(names));
        return _read[stream] = names;
    }

    /// <summary>Whether a stream can have a name in it: false only where it was read whole and does not.</summary>
    public bool CanName(PdfStream stream, string name) => !_read.TryGetValue(stream, out var known) || known.Doubt is not null || known.All.Contains(name)
        || !known.From.Equals((stream.RawData, stream.Dictionary.Get("Filter"), stream.Dictionary.Get("DecodeParms")));

    private void Hold(long names)
    {
        if ((_held += names) < 1_000_000) return;
        _read.Clear();
        _readTogether.Clear();
        (_held, _heldTogether) = (names, 0);
    }

    // A brace ends a name by the standard, and is part of it for some viewers.
    private static bool InName(byte b) => !PdfParser.IsWs(b) && (!PdfParser.IsDelim(b) || b is (byte)'{' or (byte)'}');

    /// <summary>Every name in some content, as <see cref="Users"/> takes them, or null when there are too many.</summary>
    public static (HashSet<string> All, long Cost)? NamesIn(ReadOnlySpan<byte> content) => new UsedResources().Scan(content);

    /// <summary>Every name in some bytes, with what it costs to look them up, or null when there are too many.</summary>
    private (HashSet<string> All, long Cost)? Scan(ReadOnlySpan<byte> d)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        long cost = 1, found = 0;
        for (int at = d.IndexOf((byte)'/'); at >= 0;)
        {
            int start = ++at;
            while (at < d.Length && InName(d[at])) at++;
            found++;
            if ((cost += Add(all, d[start..at])) > NamesLimit / 32) return null;
            int next = d[at..].IndexOf((byte)'/');
            at = next < 0 ? -1 : at + next;
        }
        // Each is made and looked for, also one that is there many times.
        Work(found / 10);
        return (all, cost);
    }

    /// <summary>Adds a name as content writes it, with each #xx as the byte it stands for, and up to a brace in it as well. What that costs is told: 1 for each 32 bytes, or nothing when it is there.</summary>
    private static long Add(HashSet<string> all, ReadOnlySpan<byte> name)
    {
        long cost = all.Add(NameText.Written(name)) ? 1 + name.Length / 32 : 0;
        int brace = name.IndexOfAny((byte)'{', (byte)'}');
        return brace >= 0 && all.Add(NameText.Written(name[..brace])) ? cost + 1 + brace / 32 : cost;
    }
}

/// <summary>
/// Which pictures, forms, patterns and graphics states the lists of the pages of a document name, and how many pages
/// name each (NUXPDF-174). Some programs give every page a list of its own that names what all pages show: a page then
/// has what another page shows in a list that is no one else's.
/// </summary>
/// <remarks>
/// Only what a list names by a reference counts: what stands in the list itself is in no other. The pages are gone through
/// one after the other, and only as far as a question needs it, so a page of a file whose pages name the same things is
/// answered after two lists. The lists of a file may name about as much as the file has bytes. A file can pack long lists
/// into little; then it is not told, and the caller keeps everything.
/// </remarks>
internal sealed class NamedByPages(IReadOnlyList<PdfDictionary> pages, Dictionary<PdfObject, int> lists, long most)
{
    /// <summary>
    /// The kinds of resources that are looked at. Not fonts: the settings of a field can name one that no content names.
    /// Not layers and lists of properties, which hang on the settings of the document.
    /// </summary>
    public static readonly string[] Kinds = ["XObject", "Pattern", "ExtGState"];

    private readonly Dictionary<PdfObject, int> _named = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfObject> _seen = new(ReferenceEqualityComparer.Instance);
    private int _next;

    /// <summary>How many entries of lists were gone through. For the tests of what it costs, too.</summary>
    internal long Steps;

    /// <summary>How many pages there are.</summary>
    public int Pages => pages.Count;

    /// <summary>Whether the lists name more than may be gone through.</summary>
    public bool Spent => Steps > most;

    /// <summary>
    /// Whether more pages name something than a number of them. Null when that is not known: because the lists name more than may be
    /// gone through (<see cref="Spent"/>), or because the look was to end at some number of <see cref="Steps"/>.
    /// </summary>
    public bool? ByMoreThan(PdfRef what, int here, long until = long.MaxValue)
    {
        while (_named.GetValueOrDefault(what) <= here)
        {
            if (_next == pages.Count) return false;
            if (Spent || Steps > until) return null;
            Count(pages[_next++], lists, _named, _seen, ref Steps);
        }
        return true;
    }

    /// <summary>
    /// Counts what the lists of a page name, each list once, for as many pages as have it.
    /// </summary>
    /// <param name="page">The page.</param>
    /// <param name="lists">How many pages have each list: see <see cref="UsedResources.Count"/>.</param>
    /// <param name="named">The count.</param>
    /// <param name="seen">The lists that were counted.</param>
    /// <param name="steps">Grows by what was gone through.</param>
    /// <param name="only">Which lists count, each given as it stands in the page's resources, or null for all.</param>
    public static void Count(PdfDictionary page, Dictionary<PdfObject, int> lists, Dictionary<PdfObject, int> named, HashSet<PdfObject> seen, ref long steps, Func<PdfObject, bool>? only = null)
    {
        steps++;
        if (page.GetDict("Resources") is not { } resources) return;
        foreach (string kind in Kinds)
        {
            if (resources[kind] is not { } entry || only?.Invoke(entry) == false || resources.GetDict(kind) is not { } names || !seen.Add(names)) continue;
            int has = Math.Max(1, lists.GetValueOrDefault(entry));
            steps += names.Entries.Count;
            foreach (var value in names.Entries.Values) if (value is PdfRef) named[value] = named.GetValueOrDefault(value) + has;
        }
    }

    /// <summary>
    /// The entries of a list without those that are not used and that a page which is not there names too, in their order.
    /// Null when none of that kind is in it.
    /// </summary>
    public static PdfDictionary? Without(PdfDictionary entries, HashSet<string> used, Func<PdfRef, bool> ofOthers)
    {
        PdfDictionary? kept = null;
        int at = 0;
        foreach (var (name, value) in entries.Entries)
        {
            bool goes = value is PdfRef named && !used.Contains(name) && ofOthers(named);
            if (goes && kept is null)
            {
                kept = new PdfDictionary();
                kept.Entries.EnsureCapacity(entries.Entries.Count - 1);
                foreach (var (before, its) in entries.Entries.Take(at)) kept[before] = its;
            }
            else if (!goes && kept is not null) kept[name] = value;
            at++;
        }
        return kept;
    }
}

/// <summary>
/// What lists of resources have under each name that can draw: a form, a pattern, a font or a graphics state.
/// </summary>
/// <remarks>
/// A form, a font or an appearance with a list of its own can draw under a name that this list lacks. Viewers then look in
/// the list of what it is drawn by. A form found there that has no list draws with the names of the list it was
/// drawn within, so that list is used in a way that its own content does not show. What a name can lead to is asked here:
/// whatever a list of a page, of anything that the pages draw, or of something met so far has under it. The lists are gone
/// through only when the first name is asked for, and all of them before it is answered. A name that leads to more than a few different things is not followed: then all of the list is kept.
/// </remarks>
/// <param name="most">How much of the lists is gone through.</param>
/// <param name="below">Whether the lists of what a list names, and of what the annotations of a page look like, are gone through with it.</param>
internal sealed class DrawingNames(long most = long.MaxValue, bool below = true)
{
    private static readonly string[] Drawing = ["XObject", "Pattern", "Font", "ExtGState"];
    private const int Few = 8;
    private static readonly PdfObject[] None = [];

    private readonly List<PdfDictionary> _lists = [];
    private readonly List<PdfDictionary> _pages = [];
    private readonly HashSet<PdfDictionary> _known = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, List<PdfObject>?> _names = new(StringComparer.Ordinal);
    private int _read, _pagesRead;
    private long _steps;
    private bool _deep;

    /// <summary>A list of resources that content can be drawn with. The lists of what it names are found with it.</summary>
    public void Add(PdfDictionary? list) { if (list is not null) _lists.Add(list); }

    /// <summary>A page: its list, which can come from a node above it, and those of what its annotations look like.</summary>
    public void AddPage(PdfDictionary page) => _pages.Add(page);

    /// <summary>Whether the lists name more than may be gone through.</summary>
    public bool Spent => _steps > most;

    /// <summary>
    /// What the lists have under a name, each thing once. Null when that is more than a few, or when the lists name more than may be gone through.
    /// Every list that was added is gone through before the first answer, and every list that a form, a pattern, a font or a
    /// graphics state named there has: an answer does not depend on which of them was met first.
    /// </summary>
    public IReadOnlyList<PdfObject>? Under(string name)
    {
        while (!Spent && !_deep)
        {
            if (_read < _lists.Count) Take(_lists[_read++]);
            else if (_pagesRead < _pages.Count) OfPage(_pages[_pagesRead++]);
            else break;
        }
        if (Spent || _deep) return null;
        return _names.TryGetValue(name, out var found) ? found : None;
    }

    /// <summary>Every name that the lists have something under, or null where they name more than may be gone through.</summary>
    public IReadOnlyCollection<string>? Names() => Under("") is null ? null : _names.Keys;

    private void Take(PdfDictionary list)
    {
        if (!_known.Add(list)) return;
        foreach (string kind in Drawing)
        {
            if (list.GetDict(kind) is not { } entries || !_known.Add(entries)) continue;
            _steps += 1 + entries.Entries.Count;
            foreach (var (key, value) in entries.Entries)
            {
                if (!_names.TryGetValue(key, out var those)) _names[key] = [value];
                else if (those is not null && !those.Exists(one => ReferenceEquals(one, value))) { if (those.Count < Few) those.Add(value); else _names[key] = null; }
                if (below) Below(value, 0);
            }
        }
    }

    private void OfPage(PdfDictionary page)
    {
        _steps++;
        var list = page.GetDict("Resources");
        for (var (up, steps) = (page.GetDict("Parent"), 0); up is not null && list is null && steps < 32; up = up.GetDict("Parent"), steps++) list = up.GetDict("Resources");
        Add(list);
        if (!below || page.GetArray("Annots") is not { } annotations) return;
        _steps += annotations.Count;
        foreach (var item in annotations.Items)
        {
            if (item.Resolve() is not PdfDictionary annotation || !_known.Add(annotation)) continue;
            foreach (string key in Looks)
                foreach (var (_, look) in annotation.GetDict(key)?.Entries ?? [])
                {
                    if (look.Resolve() is PdfDictionary states) foreach (var state in states.Entries.Values) Below(state, 0);
                    else Below(look, 0);
                }
        }
    }
    private static readonly string[] Looks = ["AP", "MK"];

    /// <summary>The lists of something that a list names, and of what it draws by itself: the glyphs of a font, the mask and the font of a graphics state.</summary>
    private void Below(PdfObject value, int depth)
    {
        _steps++;
        switch (value.Resolve())
        {
            case PdfStream drawn when drawn.Dictionary.GetName("Subtype") != "Image": Add(drawn.Dictionary.GetDict("Resources")); break;
            case PdfDictionary font when font.GetDict("CharProcs") is { } glyphs:
                if (!_known.Add(font)) break;
                Add(font.GetDict("Resources"));
                _steps += glyphs.Entries.Count;
                foreach (var glyph in glyphs.Entries.Values) if (glyph.Resolve() is PdfStream drawing) Add(drawing.Dictionary.GetDict("Resources"));
                break;
            case PdfDictionary state when state.ContainsKey("SMask") || state.ContainsKey("ExtGState") || state.ContainsKey("Font"):
                if (depth > Few) { _deep = true; break; }
                if (state.Get("SMask") is PdfDictionary mask && mask["G"] is { } group) Below(group, depth + 1);
                if (state.Get("ExtGState") is PdfDictionary inner) Below(inner, depth + 1);
                if (state.GetArray("Font") is { Count: > 0 } set) Below(set.Items[0], depth + 1);
                break;
        }
    }

    /// <summary>Why everything of a list is kept where <see cref="Under"/> gives nothing to follow.</summary>
    public static string Doubt(bool spent) => spent
        ? "The lists of resources of the pages name more than NuxPdf looks up here."
        : "A form, a font or an appearance draws under a name that its own list of resources lacks, and the pages have more under that name than NuxPdf looks at.";
}

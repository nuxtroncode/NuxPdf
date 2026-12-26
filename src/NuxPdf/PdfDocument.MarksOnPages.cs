using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// The numbers of marked content (/MCID, ISO 32000-1, 14.7.4) that pages of opened and imported files hold already. The tags they
/// belonged to are gone, and new content with the same number would share its tag with the old.
/// </summary>
/// <remarks>
/// New content gets the lowest numbers that the page does not hold, and not those above its highest: the tag tree has a list for each page
/// with a place for every number up to the highest that is used, and a file can name a number of two thousand million. For the same
/// reason more may be found than there is, which only leaves a number out: a number is taken wherever /MCID stands before it, in a
/// string too, and in a form whether or not that has numbers of its own (/StructParents), which not every reader tells apart.
/// </remarks>
public sealed partial class PdfDocument
{
    /// <summary>What one content stream holds. A set is null where there is nothing in it, as for most.</summary>
    /// <param name="Numbers">The numbers that stand in it.</param>
    /// <param name="Drawn">The names it draws.</param>
    /// <param name="Properties">The names of the properties it marks content with.</param>
    /// <param name="Last">A name at the end, of which the next stream of the page says what it is for.</param>
    /// <param name="First">The first word, for the stream before, up to four letters of it. Null when there is none in it.</param>
    /// <param name="FirstNumber">The number that the first word is.</param>
    /// <param name="Of">What the stream was when it was read.</param>
    private sealed record MarksInStream(HashSet<int>? Numbers, HashSet<string>? Drawn, HashSet<string>? Properties, string? Last, string? First, int? FirstNumber,
        (ReadOnlyMemory<byte>, PdfObject?, PdfObject?) Of);

    // Each stream is read once, however many pages have it.
    private readonly Dictionary<PdfStream, MarksInStream> _marks = new(ReferenceEqualityComparer.Instance);

    // What is read for this in all, as in UsedResources; and what pages do again with what was read for another: numbers that are put
    // together, forms that are looked at and places left empty in the tag tree. What is read once has no such limit, however much it is.
    private const int MostInOneStream = 64 * 1024 * 1024;
    private const long FreeMarkBytes = 256L << 20, MarkBytesPerByte = 100, FreeMarkSteps = 1_000_000, MarkStepsPerPage = 1_000;
    private long _markBytes, _mayReadMarks = FreeMarkBytes, _markSteps;

    /// <summary>Counts work that pages can ask for again and again of what they share, and refuses the document when it is far more than it can need.</summary>
    internal void CountMarkSteps(long steps)
    {
        if ((_markSteps += steps) > FreeMarkSteps + MarkStepsPerPage * _pages.Count)
            throw PdfFormatException.Refusal(PdfWarningLog.Say($"The pages of the document share content with numbers of marked content (/MCID) and forms, which are more than {FreeMarkSteps + MarkStepsPerPage * _pages.Count:N0} when they are counted for each page. NuxPdf does not add tagged content to them, because a file can be made to use up time and memory this way."), null);
    }

    /// <summary>The numbers of marked content that a page holds, in its content and in the forms that this draws.</summary>
    /// <param name="page">The page.</param>
    /// <param name="ofItsOwn">How many of them are in content that no page before had.</param>
    internal HashSet<int> NumbersOnPage(PdfPage page, out int ofItsOwn)
    {
        HashSet<int>? all = null;
        // Whether that is a set of this page, and not the one of a stream, which other pages use and is not changed.
        bool own = false, allAgain = false;
        int fresh = 0;
        void Take(HashSet<int>? some, bool again)
        {
            if (some is null or { Count: 0 }) return;
            if (!again) fresh += some.Count;
            if (all is null) { (all, allAgain) = (some, again); return; }
            if (!own)
            {
                if (allAgain) CountMarkSteps(all.Count);
                (all, own) = ([.. all], true);
            }
            if (again) CountMarkSteps(some.Count);
            all.UnionWith(some);
        }
        var single = new HashSet<int>();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var open = new Stack<(List<PdfStream> Streams, PdfDictionary? Resources)>();
        open.Push((page.Streams().Items.Select(item => item.Resolve()).OfType<PdfStream>().ToList(), page.Dict.GetDict("Resources")));
        while (open.TryPop(out var content))
        {
            string? last = null;
            void Is(MarksInStream next)
            {
                if (last == "MCID") { if (next.FirstNumber is { } number) single.Add(number); }
                else if (next.First == "Do") Form(last!);
                else if (next.First == "BDC") Property(last!);
            }
            void Form(string name)
            {
                if (content.Resources?.GetDict("XObject")?.Get(name) is not PdfStream form || form.Dictionary.GetName("Subtype") == "Image" || !seen.Add(form)) return;
                open.Push(([form], form.Dictionary.GetDict("Resources") ?? content.Resources));
            }
            void Property(string name)
            {
                if (content.Resources?.GetDict("Properties")?.Get(name) is PdfDictionary given && given.Get("MCID") is PdfNumber number) single.Add(number.AsInt);
            }
            foreach (var stream in content.Streams)
            {
                var marks = MarksIn(stream, out bool again);
                if (again) CountMarkSteps(1 + ((marks.Drawn?.Count ?? 0) + (marks.Properties?.Count ?? 0)) / 10);
                if (last is not null && marks.First is not null) Is(marks);
                if (marks.First is not null) last = marks.Last;
                Take(marks.Numbers, again);
                foreach (string name in marks.Drawn ?? []) Form(name);
                foreach (string name in marks.Properties ?? []) Property(name);
            }
        }
        Take(single, again: false);
        ofItsOwn = fresh;
        return all ?? [];
    }

    /// <param name="stream">The stream.</param>
    /// <param name="again">Whether it was read before.</param>
    private MarksInStream MarksIn(PdfStream stream, out bool again)
    {
        var state = StateOf(stream);
        again = _marks.TryGetValue(stream, out var known) && known.Of.Equals(state);
        if (again) return known!;
        _mayReadMarks += MarkBytesPerByte * stream.RawData.Length;
        var found = new MarksInStream(null, null, null, null, null, null, state);
        (string Why, Exception? Cause)? unread = null;
        var limit = DecodeLimit.Here(stream, MostInOneStream);
        try
        {
            if (_markBytes > _mayReadMarks) unread = ("The content of the pages unpacks to more than NuxPdf reads here.", null);
            else
            {
                // Of damaged data as much as can be read, as viewers show it.
                byte[] data = Filters.Decode(stream, limit, out _, out _);
                _markBytes += data.Length;
                found = Look(data, state);
            }
        }
        catch (PdfFormatException e) { unread = (e.Message, e); }
        catch (PdfNotSupportedException e) { unread = (e.Message, e); }
        if (unread is var (why, cause))
        {
            _markBytes += Math.Min(limit.Bytes, 1100L * stream.RawData.Length);
            Filters.Report(stream, _log, PdfWarningKind.StreamNotDecoded, Filters.Capital(Filters.Describe(stream)) + " could not be read: " + why
                + " The content stays as it is. NuxPdf could not see whether it holds marked content, which a screen reader may then take for what is drawn here with a tag.", null, cause);
        }
        // A file has some bytes for each number. Packed twice and more, a few can stand for millions, and those count.
        if (found.Numbers is { } many && many.Count > stream.RawData.Length) CountMarkSteps(many.Count - stream.RawData.Length);
        return _marks[stream] = found;
    }

    // A page that is drawn on another becomes a form there. Its tags do not come along, so the numbers of its content lead to nothing. By
    // the standard each content stream counts its own, but there are readers that take those in a form for numbers of the page, and give
    // its text to the tag of other content. Content that is drawn can come before what has the tag or after it, so they are left out of it.

    // Forms that drawn pages draw: what each was when it was read, and its data without numbers, packed. Null where it has none, or where they stay in it, and why.
    private readonly Dictionary<PdfStream, ((ReadOnlyMemory<byte>, PdfObject?, PdfObject?) Of, byte[]? Without, string? Left)> _withoutNumbers = new(ReferenceEqualityComparer.Instance);
    // Copies in this document of forms, of properties of marked content and of lists of these, and what each was made from.
    private readonly Dictionary<PdfObject, (List<object?> Made, PdfRef Copy)> _copiesWithoutNumbers = new(ReferenceEqualityComparer.Instance);
    // Content with marks unpacks to 5 or 10 times its size.
    private const long FormBytesPerByte = 20;
    private long _formBytes, _mayReadForms = FreeMarkBytes, _formSteps;
    private const int MostFormsInOneAnother = 100;
    private const string InDoubt = "it has a picture in its content of which NuxPdf cannot tell where it ends.";
    private const string TooMuch = "the forms in it hold more than NuxPdf reads here.";

    // While a page is drawn: what was read of the names in its forms, and why numbers may have stayed in one.
    private UsedResources? _namesInForms;
    private string? _numbersLeft;

    private void BeginNumbers() => (_namesInForms, _numbersLeft) = (AsOpened ? _contentRead?.Read : null, null);

    private string? EndNumbers()
    {
        string? left = _numbersLeft;
        (_namesInForms, _numbersLeft) = (null, null);
        return left;
    }

    /// <summary>The data of a form without the numbers of its marked content, packed anew (/FlateDecode), or null when it stays as it is: it has none, or it cannot be read whole.</summary>
    private byte[]? WithoutNumbers(PdfStream form)
    {
        var entries = form.Dictionary;
        // A pattern has a box too, and is no content of the page. With /F the data is in another file.
        if (!entries.ContainsKey("BBox") || entries.ContainsKey("PatternType") || entries.GetName("Subtype") is "Image" or "PS") return null;
        // Most forms were read for their names already.
        if (_namesInForms?.CanName(form, "MCID") == false) return null;
        var state = StateOf(form);
        if (_withoutNumbers.TryGetValue(form, out var known) && known.Of.Equals(state))
        {
            _numbersLeft ??= known.Left;
            return known.Without;
        }
        byte[]? without = null;
        string? left = null;
        _mayReadForms += FormBytesPerByte * form.RawData.Length;
        if (entries.ContainsKey("F")) left = $"{Filters.Describe(form)} has its data in another file.";
        else if (_formBytes > _mayReadForms) left = TooMuch;
        else
        {
            var limit = DecodeLimit.Here(form, MostInOneStream);
            try
            {
                byte[] data = Filters.Decode(form, limit, out string? damage, out string? passedOver);
                // What unpacks to far more than text does counts for more.
                _formBytes += CostOfReadingAgain(form, data.Length);
                if ((damage ?? passedOver) is { } wrong) left = $"the data of {Filters.Describe(form)} is damaged: {wrong}.";
                // Any letter of the name can be written as #4x.
                else if ((data.AsSpan().IndexOf("MCID"u8) >= 0 || data.AsSpan().IndexOf("#4"u8) >= 0)
                    && ContentEnd.Of(data) is var end)
                {
                    if (end.NumbersInDoubt) left = InDoubt;
                    if (end.Numbers.Count > 0)
                    {
                        end.TakeNumbersOut(data);
                        without = Filters.Deflate(data);
                    }
                }
            }
            // It is drawn as it is, as far as a viewer can.
            catch (PdfFormatException e) { left = Unread(e); }
            catch (PdfNotSupportedException e) { left = Unread(e); }
            string Unread(Exception e)
            {
                _formBytes += Math.Min(limit.Bytes, 1100L * form.RawData.Length);
                return e.Message;
            }
        }
        _withoutNumbers[form] = (state, without, left);
        _numbersLeft ??= left;
        return without;
    }

    /// <summary>The entries of a stream for data that was packed anew.</summary>
    private static PdfDictionary PackedAnew(PdfDictionary entries)
    {
        var anew = new PdfDictionary(entries);
        foreach (string key in (string[])["DecodeParms", "DP", "DL"]) anew.Remove(key);
        anew.Set("Filter", "FlateDecode");
        return anew;
    }

    /// <summary>
    /// A kind of resources for a page of this document that is drawn on another of it: the forms and the properties of marked content in
    /// it that have numbers are replaced by copies without. The page itself keeps what it has. The same object when there are none.
    /// </summary>
    /// <param name="kind">The name of the kind.</param>
    /// <param name="list">The list, or a reference to it.</param>
    /// <param name="met">What was looked at for this page.</param>
    /// <param name="depth">In how many forms the list is.</param>
    /// <param name="any">Set when a number was found.</param>
    private PdfObject WithoutNumbers(string kind, PdfObject list, Dictionary<PdfObject, PdfObject> met, int depth, ref bool any)
    {
        if (kind is not ("XObject" or "Properties") || list.Resolve() is not PdfDictionary names) return list;
        Dictionary<string, PdfObject>? changed = null;
        // Pages can share long lists. Beyond this the rest stays as it is.
        if (depth > MostFormsInOneAnother || (_formSteps += names.Entries.Count) > FreeMarkSteps + MarkStepsPerPage * _pages.Count)
        {
            _numbersLeft ??= TooMuch;
            return list;
        }
        foreach (var (name, entry) in names.Entries)
        {
            var other = entry;
            try
            {
                switch (entry.Resolve())
                {
                    case PdfStream form when kind == "XObject": other = WithoutNumbers(form, entry, met, depth, ref any); break;
                    // A layer is known by its object.
                    case PdfDictionary given when kind == "Properties" && given.ContainsKey("MCID") && given.GetName("Type") != "OCG":
                        any = true;
                        other = Kept(given, [StateOf(given, AsOpened)], () => { var copy = new PdfDictionary(given); copy.Remove("MCID"); return copy; });
                        break;
                }
            }
            // Of a file in strict mode. A save says so.
            catch (PdfFormatException) { }
            catch (PdfNotSupportedException) { }
            if (!ReferenceEquals(other, entry)) (changed ??= new(StringComparer.Ordinal))[name] = other;
        }
        if (changed is null) return list;
        PdfDictionary Copy()
        {
            var copy = new PdfDictionary(names);
            foreach (var (name, other) in changed) copy[name] = other;
            return copy;
        }
        return list is PdfRef ? Kept(names, [names.Entries.Count, StateOf(names, AsOpened), .. changed.Values], Copy) : Copy();
    }

    private PdfObject WithoutNumbers(PdfStream form, PdfObject entry, Dictionary<PdfObject, PdfObject> met, int depth, ref bool any)
    {
        if (met.TryGetValue(form, out var known)) return known;
        // A form that draws itself: viewers stop there, as they know the object. They would go on in a copy that leads to the original.
        met[form] = PdfNull.Instance;
        byte[]? data = WithoutNumbers(form);
        any |= data is not null;
        PdfDictionary? resources = null;
        var made = new List<object?> { data, StateOf(form.Dictionary, AsOpened) };
        if (form.Dictionary.GetName("Subtype") != "Image" && form.Dictionary.GetDict("Resources") is { } own)
        {
            made.Add(own.Entries.Count);
            made.Add(StateOf(own, AsOpened));
            foreach (string kind in (string[])["XObject", "Properties"])
            {
                if (own[kind] is not { } list || WithoutNumbers(kind, list, met, depth + 1, ref any) is var other && ReferenceEquals(other, list)) continue;
                (resources ??= new PdfDictionary(own))[kind] = other;
                made.Add(other is PdfRef ? other : null);
                if (other is PdfDictionary names) made.AddRange(names.Entries.Values);
            }
        }
        if (data is null && resources is null) return met[form] = entry;
        return met[form] = Kept(form, made, () =>
        {
            var entries = data is null ? new PdfDictionary(form.Dictionary) : PackedAnew(form.Dictionary);
            if (resources is not null) entries["Resources"] = resources;
            // By the numbers of the tags the original is found.
            entries.Remove("StructParents");
            entries.Remove("StructParent");
            return new PdfStream(entries, data ?? form.RawData) { Origin = form.Origin, OriginNumber = form.OriginNumber, Home = form.Home };
        });
    }

    /// <summary>The copy of something, the same for as long as what it is made from is the same.</summary>
    private PdfRef Kept(PdfObject of, List<object?> made, Func<PdfObject> make)
    {
        if (_copiesWithoutNumbers.TryGetValue(of, out var known) && known.Made.SequenceEqual(made)) return known.Copy;
        var copy = new PdfRef(make());
        _copiesWithoutNumbers[of] = (made, copy);
        return copy;
    }

    private static MarksInStream Look(ReadOnlySpan<byte> d, (ReadOnlyMemory<byte>, PdfObject?, PdfObject?) state)
    {
        HashSet<int>? numbers = null;
        HashSet<string>? drawn = null, properties = null;
        string? last = null;
        var words = new Words(d);
        words.GoTo(0);
        string? first = words.Word.IsEmpty ? null : System.Text.Encoding.Latin1.GetString(words.Word[..Math.Min(4, words.Word.Length)]);
        int? firstNumber = words.Number;
        for (int at = d.IndexOf((byte)'/'); at >= 0;)
        {
            int start = ++at;
            while (at < d.Length && !PdfParser.IsWs(d[at]) && !PdfParser.IsDelim(d[at])) at++;
            var name = d[start..at];
            words.GoTo(at);
            if (words.Word.IsEmpty) last = NameText.Written(name);
            else if (name.SequenceEqual("MCID"u8) || (name.Contains((byte)'#') && NameText.Written(name) == "MCID"))
            {
                if (words.Number is { } number) (numbers ??= []).Add(number);
            }
            else if (words.Word.SequenceEqual("Do"u8)) (drawn ??= new(StringComparer.Ordinal)).Add(NameText.Written(name));
            else if (words.Word.SequenceEqual("BDC"u8)) (properties ??= new(StringComparer.Ordinal)).Add(NameText.Written(name));
            int next = d[at..].IndexOf((byte)'/');
            at = next < 0 ? -1 : at + next;
        }
        return new(numbers, drawn, properties, last, first, firstNumber, state);
    }

    /// <summary>
    /// What comes next in some content, behind white space and comments. It is asked for from one place after another, and a comment
    /// can hold any number of these: so what was passed over once, and the word that was found behind it, is not gone through again.
    /// </summary>
    private ref struct Words(ReadOnlySpan<byte> content)
    {
        private readonly ReadOnlySpan<byte> _d = content;
        // The part of a line whose end is known, what was passed over last, and where the word is that was read last.
        private int _lineFrom, _lineEnd, _passedFrom, _passedTo, _wordAt = -1;

        /// <summary>The word, or one byte of what is none. Empty where nothing comes.</summary>
        public ReadOnlySpan<byte> Word { get; private set; }

        /// <summary>The number that it is. Null for one that is none, or beyond any that is given to new content.</summary>
        public int? Number { get; private set; }

        public void GoTo(int from)
        {
            int at = from;
            while (at < _d.Length && (PdfParser.IsWs(_d[at]) || _d[at] == '%'))
            {
                // Each line end in what was passed over led to the same word.
                if (_d[at] is (byte)'\r' or (byte)'\n' && at >= _passedFrom && at < _passedTo) at = _passedTo;
                else if (_d[at] != '%') at++;
                else
                {
                    if (at < _lineFrom || at >= _lineEnd)
                    {
                        int end = _d[at..].IndexOfAny((byte)'\r', (byte)'\n');
                        (_lineFrom, _lineEnd) = (at, end < 0 ? _d.Length : at + end);
                    }
                    at = _lineEnd;
                }
            }
            (_passedFrom, _passedTo) = (from, at);
            if (at == _wordAt) return;
            _wordAt = at;
            int stop = at;
            while (stop < _d.Length && !PdfParser.IsWs(_d[stop]) && !PdfParser.IsDelim(_d[stop])) stop++;
            Word = _d[at..(stop == at && at < _d.Length ? at + 1 : stop)];
            Number = double.TryParse(Word, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out double number)
                && number is > -1 and < int.MaxValue ? (int)number : null;
        }
    }
}

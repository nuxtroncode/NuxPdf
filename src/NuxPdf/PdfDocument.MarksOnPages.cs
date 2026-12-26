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

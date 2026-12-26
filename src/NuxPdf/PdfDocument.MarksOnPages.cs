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
    /// <summary>What one content stream holds.</summary>
    /// <param name="Numbers">The numbers that stand in it.</param>
    /// <param name="Drawn">The names it draws.</param>
    /// <param name="Properties">The names of the properties it marks content with.</param>
    /// <param name="Last">A name at the end, of which the next stream of the page says what it is for.</param>
    /// <param name="First">The first word, for the stream before. Null when there is none in it.</param>
    /// <param name="Of">What the stream was when it was read.</param>
    private sealed record MarksInStream(HashSet<int> Numbers, HashSet<string> Drawn, HashSet<string> Properties, string? Last, string? First,
        (ReadOnlyMemory<byte>, PdfObject?, PdfObject?) Of);

    // Each stream is read once, however many pages have it. What nothing was found in shares one set.
    private readonly Dictionary<PdfStream, MarksInStream> _marks = new(ReferenceEqualityComparer.Instance);
    private static readonly HashSet<int> NoNumbers = [];
    private static readonly HashSet<string> NoNames = [];

    // What is read for this in all, as in UsedResources; and how many forms of pages are looked at and places left empty, which each page
    // can have of what all pages share.
    private const int MostInOneStream = 64 * 1024 * 1024;
    private const long FreeMarkBytes = 256L << 20, MarkBytesPerByte = 100, FreeMarkSteps = 1_000_000, MarkStepsPerPage = 1_000;
    private long _markBytes, _mayReadMarks = FreeMarkBytes, _markSteps;

    /// <summary>Counts work that pages can ask for again and again of what they share, and refuses the document when it is far more than it can need.</summary>
    internal void CountMarkSteps(long steps)
    {
        if ((_markSteps += steps) > FreeMarkSteps + MarkStepsPerPage * _pages.Count)
            throw PdfFormatException.Refusal(PdfWarningLog.Say($"The pages of the document hold more than {FreeMarkSteps + MarkStepsPerPage * _pages.Count:N0} numbers of marked content (/MCID) and forms, counted for each page. NuxPdf does not add tagged content to them, because a file can be made to use up time and memory this way."), null);
    }

    /// <summary>The numbers of marked content that a page holds, in its content and in the forms that this draws.</summary>
    internal HashSet<int> NumbersOnPage(PdfPage page)
    {
        HashSet<int> all = NoNumbers;
        void Take(HashSet<int> some)
        {
            if (some.Count == 0) return;
            if (all.Count == 0) { all = some; return; }   // of the stream itself, which is not changed
            CountMarkSteps(some.Count);
            all = [.. all, .. some];
        }
        var single = new HashSet<int>();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var open = new Stack<(List<PdfStream> Streams, PdfDictionary? Resources)>();
        open.Push((page.Streams().Items.Select(item => item.Resolve()).OfType<PdfStream>().ToList(), page.Dict.GetDict("Resources")));
        while (open.TryPop(out var content))
        {
            string? last = null;
            void Is(string? word)
            {
                if (last == "MCID") { if (NumberIn(word) is { } number) single.Add(number); }
                else if (word == "Do") Form(last!);
                else if (word == "BDC") Property(last!);
            }
            void Form(string name)
            {
                if (content.Resources?.GetDict("XObject")?.Get(name) is not PdfStream form || form.Dictionary.GetName("Subtype") == "Image" || !seen.Add(form)) return;
                CountMarkSteps(1);
                open.Push(([form], form.Dictionary.GetDict("Resources") ?? content.Resources));
            }
            void Property(string name)
            {
                if (content.Resources?.GetDict("Properties")?.Get(name) is PdfDictionary given && given.Get("MCID") is PdfNumber number) single.Add(number.AsInt);
            }
            foreach (var stream in content.Streams)
            {
                var marks = MarksIn(stream);
                if (last is not null && marks.First is not null) Is(marks.First);
                if (marks.First is not null) last = marks.Last;
                Take(marks.Numbers);
                CountMarkSteps((marks.Drawn.Count + marks.Properties.Count) / 10);
                foreach (string name in marks.Drawn) Form(name);
                foreach (string name in marks.Properties) Property(name);
            }
        }
        Take(single);
        return all;
    }

    private MarksInStream MarksIn(PdfStream stream)
    {
        var state = StateOf(stream);
        if (_marks.TryGetValue(stream, out var known) && known.Of.Equals(state)) return known;
        _mayReadMarks += MarkBytesPerByte * stream.RawData.Length;
        var found = new MarksInStream(NoNumbers, NoNames, NoNames, null, null, state);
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
        return _marks[stream] = found;
    }

    private static MarksInStream Look(ReadOnlySpan<byte> d, (ReadOnlyMemory<byte>, PdfObject?, PdfObject?) state)
    {
        HashSet<int>? numbers = null;
        HashSet<string>? drawn = null, properties = null;
        string? last = null;
        for (int at = d.IndexOf((byte)'/'); at >= 0;)
        {
            int start = ++at;
            while (at < d.Length && !PdfParser.IsWs(d[at]) && !PdfParser.IsDelim(d[at])) at++;
            var name = d[start..at];
            var word = Word(d, at);
            if (word.IsEmpty) last = NameText.Written(name);
            else if (name.SequenceEqual("MCID"u8) || (name.Contains((byte)'#') && NameText.Written(name) == "MCID"))
            {
                if (NumberIn(word) is { } number) (numbers ??= []).Add(number);
            }
            else if (word.SequenceEqual("Do"u8)) (drawn ??= new(StringComparer.Ordinal)).Add(NameText.Written(name));
            else if (word.SequenceEqual("BDC"u8)) (properties ??= new(StringComparer.Ordinal)).Add(NameText.Written(name));
            int next = d[at..].IndexOf((byte)'/');
            at = next < 0 ? -1 : at + next;
        }
        var first = Word(d, 0);
        return new(numbers ?? NoNumbers, drawn ?? NoNames, properties ?? NoNames, last, first.IsEmpty ? null : System.Text.Encoding.Latin1.GetString(first), state);
    }

    /// <summary>What comes next in some content, behind white space and comments, up to 20 bytes of it. Empty when nothing does.</summary>
    private static ReadOnlySpan<byte> Word(ReadOnlySpan<byte> d, int at)
    {
        while (at < d.Length && (PdfParser.IsWs(d[at]) || d[at] == '%'))
        {
            if (d[at] != '%') { at++; continue; }
            int end = d[at..].IndexOfAny((byte)'\r', (byte)'\n');
            if (end < 0) return default;
            at += end;
        }
        int start = at;
        while (at < d.Length && at < start + 20 && !PdfParser.IsWs(d[at]) && !PdfParser.IsDelim(d[at])) at++;
        return d[start..(at == start && at < d.Length ? at + 1 : at)];
    }

    private static int? NumberIn(string? word) => word is null ? null : NumberIn(System.Text.Encoding.Latin1.GetBytes(word));

    /// <summary>The number that a word is. Null for one that is none, or beyond any that is given to new content.</summary>
    private static int? NumberIn(ReadOnlySpan<byte> word) =>
        double.TryParse(word, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out double number)
            && number is > -1 and < int.MaxValue ? (int)number : null;
}

using System.Buffers;
using System.Text;

namespace NuxPdf.Fonts;

/// <summary>
/// The order in which the characters of a line are shown where the text has letters from right to left: Unicode's
/// bidirectional algorithm (UAX 9), written from its text, with all of its rules but P1, as a paragraph is one here.
/// </summary>
internal static partial class Bidi
{
    /// <summary>The deepest level of what is embedded (BD2).</summary>
    private const int MostDepth = 125;

    private static readonly SearchValues<char> Plain = Layout.LineBreaks.Below('\u0590');

    /// <summary>
    /// Whether a text has a letter or a number that runs from right to left. Latin, Greek and Cyrillic text is answered at once. A text of other letters
    /// alone never has another order, whatever signs that steer the direction are in it: they are left out, as they always were.
    /// </summary>
    public static bool Needs(ReadOnlySpan<char> text)
    {
        int at = text.IndexOfAnyExcept(Plain);
        if (at < 0) return false;
        for (text = text[at..]; text.Length > 0;)
        {
            Rune.DecodeFromUtf16(text, out var rune, out int length);
            // Nothing between U+08FF and U+FB1D runs from right to left: Indic scripts, Chinese, Japanese and Korean are there.
            if (rune.Value is >= 0x590 and not (0x200F or 0x061C or >= 0x900 and < 0xFB1D) && Of(rune.Value) is Kind.R or Kind.AL or Kind.AN) return true;
            text = text[length..];
        }
        return false;
    }

    /// <summary>What a character is.</summary>
    internal static Kind Of(int c)
    {
        if (c > 0xFFFF)
        {
            var large = LargeRanges;
            int from = 0, to = large.Length / 3 - 1;
            while (from <= to)
            {
                int middle = (from + to) / 2;
                if (c < large[3 * middle]) to = middle - 1;
                else if (c > large[3 * middle + 1]) from = middle + 1;
                else return (Kind)large[3 * middle + 2];
            }
            return Kind.L;
        }
        int low = 0, high = Ranges.Length / 3 - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (c < Ranges[3 * middle]) high = middle - 1;
            else if (c > Ranges[3 * middle + 1]) low = middle + 1;
            else return (Kind)Ranges[3 * middle + 2];
        }
        return Kind.L;
    }

    /// <summary>The character that is drawn for one in text from right to left: "(" for ")". The character itself where it has no image.</summary>
    public static int Mirror(int c)
    {
        if (c > 0xFFFF) return c;
        int at = Mirrored.AsSpan().BinarySearch((char)c);
        return at < 0 ? c : Images[at];
    }

    /// <summary>How many letters of a text run from right to left, and how many from left to right.</summary>
    public static (int RightToLeft, int LeftToRight) Letters(ReadOnlySpan<char> text)
    {
        int right = 0, left = 0;
        foreach (var rune in text.EnumerateRunes())
            switch (Of(rune.Value))
            {
                case Kind.R or Kind.AL: right++; break;
                case Kind.L when Rune.IsLetter(rune): left++; break;
            }
        return (right, left);
    }

    /// <summary>
    /// The level of each character: an even one is shown from left to right and an odd one from right to left. Both halves of a surrogate pair
    /// have the same. Signs that steer the direction have <see cref="None"/>: they are not shown (X9).
    /// </summary>
    /// <param name="text">The text of a paragraph.</param>
    /// <param name="paragraph">Its direction: 1 for right to left, and 0.</param>
    public static byte[] Levels(string text, int paragraph)
    {
        var characters = new List<int>(text.Length);
        foreach (var rune in text.EnumerateRunes()) characters.Add(rune.Value);
        var kinds = new Kind[characters.Count];
        for (int i = 0; i < kinds.Length; i++) kinds[i] = Of(characters[i]);
        // UAX 9 leaves such a rule to a program (4.3, HL1): a sign that stands directly before a number, and after nothing, is of the number, so that "-5" and
        // "+972" are not shown as "5-" and "972+".
        for (int i = 0; i + 1 < kinds.Length; i++)
            if (characters[i] is '-' or '+' or 0x2212 && kinds[i + 1] == Kind.EN && (i == 0 || kinds[i - 1] is Kind.WS or Kind.S or Kind.B || characters[i - 1] is '(' or '[')) kinds[i] = Kind.EN;
        var levels = Levels(kinds, characters, paragraph);
        if (characters.Count == text.Length) return levels;
        var all = new byte[text.Length];
        for (int i = 0, at = 0; i < levels.Length; i++)
        {
            all[at++] = levels[i];
            if (characters[i] > 0xFFFF) all[at++] = levels[i];
        }
        return all;
    }

    /// <summary>Whether the character here is a sign that the rule above gives to the number after it.</summary>
    public static bool IsSignOfNumber(string text, int at) => text[at] is '-' or '+' or '\u2212' && at + 1 < text.Length && Of(text[at + 1]) == Kind.EN
        && (at == 0 || Of(text[at - 1]) is Kind.WS or Kind.S or Kind.B || text[at - 1] is '(' or '[');

    public const byte None = 255;

    internal static byte[] Levels(Kind[] original, IReadOnlyList<int>? characters, int paragraph)
    {
        int n = original.Length;
        var levels = new byte[n];
        var kinds = (Kind[])original.Clone();

        // BD9: the partner of each isolate initiator and each PDI, or -1.
        var partner = new int[n];
        Array.Fill(partner, -1);
        var open = new Stack<int>();
        for (int i = 0; i < n; i++)
            if (IsInitiator(original[i])) open.Push(i);
            else if (original[i] == Kind.PDI && open.Count > 0) { int from = open.Pop(); (partner[from], partner[i]) = (i, from); }

        // P2 and P3 within an isolate, for U+2068, which goes by the first letter in it: for each place the direction that the first letter from there on gives, up to the end of
        // the isolate the place is in, and not looking into others. Found from the end on, so that each character is looked at once.
        byte[]? firsts = null;
        if (Array.IndexOf(original, Kind.FSI) >= 0)
        {
            firsts = new byte[n + 1];
            for (int i = n - 1; i >= 0; i--)
                firsts[i] = original[i] switch
                {
                    Kind.L or Kind.PDI => 0,
                    Kind.R or Kind.AL => 1,
                    Kind.LRI or Kind.RLI or Kind.FSI => partner[i] < 0 ? (byte)0 : firsts[partner[i] + 1],
                    _ => firsts[i + 1],
                };
        }

        // X1 to X8
        var stack = new Stack<(byte Level, Kind? Override, bool Isolate)>();
        stack.Push(((byte)paragraph, null, false));
        int overflowIsolates = 0, overflowEmbeddings = 0, validIsolates = 0;
        for (int i = 0; i < n; i++)
        {
            var kind = original[i];
            switch (kind)
            {
                case Kind.RLE or Kind.LRE or Kind.RLO or Kind.LRO:
                {
                    int next = Next(stack.Peek().Level, kind is Kind.RLE or Kind.RLO);
                    if (next <= MostDepth && overflowIsolates == 0 && overflowEmbeddings == 0)
                        stack.Push(((byte)next, kind == Kind.RLO ? Kind.R : kind == Kind.LRO ? Kind.L : null, false));
                    else if (overflowIsolates == 0) overflowEmbeddings++;
                    levels[i] = None;
                    break;
                }
                case Kind.RLI or Kind.LRI or Kind.FSI:
                {
                    var (level, @override, _) = stack.Peek();
                    levels[i] = level;
                    if (@override is { } given) kinds[i] = given;
                    bool right = kind == Kind.RLI || kind == Kind.FSI && firsts![i + 1] == 1;
                    int next = Next(level, right);
                    if (next <= MostDepth && overflowIsolates == 0 && overflowEmbeddings == 0)
                    {
                        validIsolates++;
                        stack.Push(((byte)next, null, true));
                    }
                    else overflowIsolates++;
                    break;
                }
                case Kind.PDI:
                {
                    if (overflowIsolates > 0) overflowIsolates--;
                    else if (validIsolates > 0)
                    {
                        overflowEmbeddings = 0;
                        while (!stack.Peek().Isolate) stack.Pop();
                        stack.Pop();
                        validIsolates--;
                    }
                    var (level, @override, _) = stack.Peek();
                    levels[i] = level;
                    if (@override is { } given) kinds[i] = given;
                    break;
                }
                case Kind.PDF:
                    if (overflowIsolates > 0) { }
                    else if (overflowEmbeddings > 0) overflowEmbeddings--;
                    else if (!stack.Peek().Isolate && stack.Count >= 2) stack.Pop();
                    levels[i] = None;
                    break;
                case Kind.B: levels[i] = (byte)paragraph; break;
                case Kind.BN: levels[i] = None; break;
                default:
                {
                    var (level, @override, _) = stack.Peek();
                    levels[i] = level;
                    if (@override is { } given) kinds[i] = given;
                    break;
                }
            }
        }

        // X10: the level runs, joined over isolates.
        var embedded = (byte[])levels.Clone();
        var sequence = new List<int>();
        var runs = new List<(int From, int To)>();      // over what is left after X9; To is after the last
        var runAt = new int[n];
        for (int i = 0; i < n;)
        {
            if (levels[i] == None) { i++; continue; }
            int from = i, last = i;
            for (int k = i; k < n && (levels[k] == None || levels[k] == levels[from]); k++) if (levels[k] != None) { last = k; runAt[k] = runs.Count; }
            runs.Add((from, last + 1));
            i = last + 1;
        }
        for (int r = 0; r < runs.Count; r++)
        {
            int first = runs[r].From;
            if (original[first] == Kind.PDI && partner[first] >= 0) continue;   // it goes on with the run of its partner
            sequence.Clear();
            int level = embedded[first], at = r;
            while (true)
            {
                for (int k = runs[at].From; k < runs[at].To; k++) if (levels[k] != None) sequence.Add(k);
                int end = sequence[^1];
                if (!IsInitiator(original[end]) || partner[end] < 0) break;
                at = runAt[partner[end]];
            }
            int before = first - 1, after = sequence[^1] + 1;
            while (before >= 0 && levels[before] == None) before--;
            while (after < n && levels[after] == None) after++;
            // An isolate that nothing ends has the end of the paragraph after it.
            int afterLevel = after >= n || IsInitiator(original[sequence[^1]]) ? paragraph : embedded[after];
            Resolve(sequence, kinds, original, characters, level, Of(Math.Max(level, before < 0 ? paragraph : embedded[before])), Of(Math.Max(level, afterLevel)));
            foreach (int k in sequence)
                levels[k] = (byte)(level + (level % 2 == 0 ? kinds[k] == Kind.R ? 1 : kinds[k] is Kind.AN or Kind.EN ? 2 : 0 : kinds[k] is Kind.L or Kind.EN or Kind.AN ? 1 : 0));
        }
        return levels;

        static Kind Of(int level) => level % 2 == 0 ? Kind.L : Kind.R;
        static int Next(int level, bool right) => right ? level + 1 | 1 : level + 2 & ~1;
    }

    private static bool IsInitiator(Kind kind) => kind is Kind.LRI or Kind.RLI or Kind.FSI;

    // W1 to W7, N0 to N2, for one isolating run sequence.
    private static void Resolve(List<int> at, Kind[] kinds, Kind[] original, IReadOnlyList<int>? characters, int level, Kind start, Kind end)
    {
        int n = at.Count;
        var previous = start;
        foreach (int k in at)   // W1
        {
            if (kinds[k] == Kind.NSM) kinds[k] = previous is Kind.LRI or Kind.RLI or Kind.FSI or Kind.PDI ? Kind.ON : previous;
            previous = kinds[k];
        }
        var strong = start;
        foreach (int k in at)   // W2, W3
        {
            if (kinds[k] is Kind.L or Kind.R or Kind.AL) strong = kinds[k];
            else if (kinds[k] == Kind.EN && strong == Kind.AL) kinds[k] = Kind.AN;
        }
        foreach (int k in at) if (kinds[k] == Kind.AL) kinds[k] = Kind.R;
        for (int i = 1; i < n - 1; i++)     // W4
        {
            var (one, other) = (kinds[at[i - 1]], kinds[at[i + 1]]);
            if (one == other && (kinds[at[i]] is Kind.ES or Kind.CS && one == Kind.EN || kinds[at[i]] == Kind.CS && one == Kind.AN)) kinds[at[i]] = one;
        }
        for (int i = 0; i < n; i++)     // W5, W6
        {
            if (kinds[at[i]] != Kind.ET) { if (kinds[at[i]] is Kind.ES or Kind.CS) kinds[at[i]] = Kind.ON; continue; }
            int to = i;
            while (to < n && kinds[at[to]] == Kind.ET) to++;
            var become = i > 0 && kinds[at[i - 1]] == Kind.EN || to < n && kinds[at[to]] == Kind.EN ? Kind.EN : Kind.ON;
            for (; i < to; i++) kinds[at[i]] = become;
            i--;
        }
        strong = start;
        foreach (int k in at)   // W7
        {
            if (kinds[k] is Kind.L or Kind.R) strong = kinds[k];
            else if (kinds[k] == Kind.EN && strong == Kind.L) kinds[k] = Kind.L;
        }

        var embedding = level % 2 == 0 ? Kind.L : Kind.R;
        if (characters != null) PairBrackets(at, kinds, original, characters, embedding, start);    // N0
        for (int i = 0; i < n; i++)     // N1, N2
        {
            if (!IsNeutral(kinds[at[i]])) continue;
            int to = i;
            while (to < n && IsNeutral(kinds[at[to]])) to++;
            Kind before = i == 0 ? start : Strong(kinds[at[i - 1]]), after = to == n ? end : Strong(kinds[at[to]]);
            for (; i < to; i++) kinds[at[i]] = before == after ? before : embedding;
            i--;
        }
    }

    private static bool IsNeutral(Kind kind) => kind is Kind.B or Kind.S or Kind.WS or Kind.ON or Kind.LRI or Kind.RLI or Kind.FSI or Kind.PDI;
    private static Kind Strong(Kind kind) => kind is Kind.EN or Kind.AN ? Kind.R : kind;

    /// <summary>The most brackets that wait for their partners (BD16).</summary>
    private const int MostOpen = 63;

    private static void PairBrackets(List<int> at, Kind[] kinds, Kind[] original, IReadOnlyList<int> characters, Kind embedding, Kind start)
    {
        List<(int Open, int Close)>? pairs = null;
        List<(int Closing, int At)>? open = null;
        for (int i = 0; i < at.Count; i++)
        {
            int c = characters[at[i]];
            if (c > 0xFFFF || kinds[at[i]] != Kind.ON) continue;
            int partner = Mirror(c);
            if (partner == c) continue;
            if (Opening.AsSpan().BinarySearch((char)c) >= 0)
            {
                if ((open ??= []).Count == MostOpen) break;
                open.Add((Same(partner), i));
            }
            else if (Opening.AsSpan().BinarySearch((char)partner) >= 0 && open != null)
                for (int k = open.Count - 1; k >= 0; k--)
                    if (open[k].Closing == Same(c))
                    {
                        (pairs ??= []).Add((open[k].At, i));
                        open.RemoveRange(k, open.Count - k);
                        break;
                    }
        }
        if (pairs is null) return;
        pairs.Sort();
        foreach (var (from, to) in pairs)
        {
            bool other = false, same = false;
            for (int i = from + 1; i < to && !same; i++)
                if (Strong(kinds[at[i]]) is (Kind.L or Kind.R) and var kind) (same, other) = (kind == embedding, other || kind != embedding);
            Kind become;
            if (same) become = embedding;
            else if (!other) continue;
            else
            {
                var before = start;
                for (int i = from - 1; i >= 0; i--)
                    if (Strong(kinds[at[i]]) is (Kind.L or Kind.R) and var kind) { before = kind; break; }
                become = before != embedding ? before : embedding;
            }
            Set(from);
            Set(to);

            void Set(int i)
            {
                kinds[at[i]] = become;
                for (i++; i < at.Count && original[at[i]] == Kind.NSM; i++) kinds[at[i]] = become;
            }
        }

        // The angle brackets U+2329 and U+232A are canonically those of U+3008 and U+3009.
        static int Same(int c) => c == 0x232A ? 0x3009 : c == 0x2329 ? 0x3008 : c;
    }

    /// <summary>L1: what a line ends with, and what is before a tab, has the level of the paragraph.</summary>
    public static void AtLineEnd(Span<byte> levels, Func<int, Kind> original, int paragraph)
    {
        bool ends = true;
        for (int i = levels.Length - 1; i >= 0; i--)
        {
            var kind = original(i);
            if (kind is Kind.S or Kind.B) ends = true;
            else if (kind is not (Kind.WS or Kind.LRI or Kind.RLI or Kind.FSI or Kind.PDI) && levels[i] != None) ends = false;
            if (ends && levels[i] != None) levels[i] = (byte)paragraph;
        }
    }

    /// <summary>L2: the places of the parts of a line, from the left.</summary>
    public static int[] Order(ReadOnlySpan<byte> levels)
    {
        var order = new int[levels.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        int most = 0, least = int.MaxValue;
        foreach (byte level in levels) (most, least) = (Math.Max(most, level), level % 2 == 1 ? Math.Min(least, level) : least);
        for (int level = most; level >= least; level--)
            for (int i = 0; i < levels.Length; i++)
            {
                int to = i;
                while (to < levels.Length && levels[to] >= level) to++;
                if (to == i) continue;
                Array.Reverse(order, i, to - i);
                i = to;
            }
        return order;
    }
}

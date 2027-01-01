using System.Globalization;
using System.Text;
using NuxPdf.Fonts;

namespace NuxPdf.Reading;

/// <summary>
/// A line with letters from right to left, as Hebrew has: a page tells where each letter stands and not in which order they are read. So a text is
/// put together that could be the one, and laid out again by the rules that every program follows (<see cref="Bidi"/>). It is taken when
/// it stands then as the page has it. Where two texts look the same, what the tags say, or the order in which the file draws them, decides.
/// </summary>
internal static class RightToLeftLine
{
    /// <summary>A letter with its marks, or several that are drawn as one.</summary>
    /// <param name="Text">What it stands for.</param>
    /// <param name="Area">Its place.</param>
    /// <param name="Order">When the file draws it.</param>
    /// <param name="Tag">Where the tags have it, or -1.</param>
    /// <param name="Word">Which of the words of the line it is in, as they stand from left to right. One letter of the file can be in two of them, when its text has a space.</param>
    internal readonly record struct Unit(string Text, PdfRect Area, int Order, int Tag, int Word = -1);

    /// <summary>The words in the order in which they are read, and their letters too.</summary>
    /// <param name="words">The words as they stand from left to right.</param>
    /// <param name="notes">Which of them are the number of a note that stands at the right of a number. It is no part of what is read from the right: it follows its number.</param>
    /// <param name="isRight">Whether the document says that its language is written from right to left.</param>
    /// <param name="work">What this takes is counted there.</param>
    public static List<List<Unit>> Logical(List<List<Unit>> words, HashSet<int> notes, bool isRight, ReadingWork work)
    {
        // Without tags, the sign of a list at the left stands before a text of its own: in a line from the right it would stand at the right, and with its point in front.
        // Two of them are cells of a table.
        if (!isRight && words.Count > 1 && !notes.Contains(0) && !notes.Contains(1) && IsSignOfAList(words[0], words[1][0]) && !(words.Count > 2 && IsSignOfAList(words[1], words[2][0])))
            return [words[0], .. OneText(words.GetRange(1, words.Count - 1), notes.Select(i => i - 1).ToHashSet(), isRight, work)];
        return OneText(words, notes, isRight, work);
    }

    private static List<List<Unit>> OneText(List<List<Unit>> words, HashSet<int> notes, bool isRight, ReadingWork work)
    {
        var units = new List<Unit>();
        for (int i = 0; i < words.Count; i++)
        {
            if (notes.Contains(i))
            {
                // Its first figure stays while the rest is put in order: 2026. with a note behind the point is written like 2026.1, and without it the point would stand at the left.
                if (Bidi.Of(units[^1].Text[0]) is Bidi.Kind.EN or Bidi.Kind.ET or Bidi.Kind.CS or Bidi.Kind.ES) units.Add(words[i][0] with { Word = i });
                continue;
            }
            if (units.Count > 0) units.Add(new Unit(" ", default, -1, -1));
            foreach (var one in words[i]) units.Add(one with { Word = i });
        }
        var read = new List<List<Unit>> { new() };
        foreach (var one in InOrder(units, isRight, work, null))
        {
            if (one.Text == " ") { if (read[^1].Count > 0) read.Add([]); }
            else read[^1].Add(one);
        }
        if (read[^1].Count == 0) read.RemoveAt(read.Count - 1);
        return notes.Count == 0 ? read : WithNotes(read, words, notes);
    }

    private static bool IsSignOfAList(List<Unit> word, Unit next)
    {
        if (word.Count > 4 || word[0].Tag >= 0 || word.Exists(one => one.Text.Length != 1)) return false;
        if (word.Count == 1) return word[0].Text[0] is '\u2022' or '\u25E6' or '\u25AA' or '\u25AB' or '\u25CF' or '\u25CB' or '\u25A0' or '\u25A1' or '\u2023' or '\u00B7';
        for (int i = 0; i < word.Count - 1; i++) if (!char.IsAsciiDigit(word[i].Text[0])) return false;
        // A bracket is turned in a line from the right, and "(5" at the end of one looks like "5)": there the gap has to be that of a list.
        return word[^1].Text[0] == '.' || word[^1].Text[0] == ')' && next.Area.X - word[^1].Area.Right > next.Area.Height * 0.7;
    }

    private static List<List<Unit>> WithNotes(List<List<Unit>> read, List<List<Unit>> words, HashSet<int> notes)
    {
        foreach (var word in read) word.RemoveAll(one => notes.Contains(one.Word));
        read.RemoveAll(word => word.Count == 0);
        // The last of the words read now that has a letter of each word.
        var places = new int[words.Count];
        Array.Fill(places, -1);
        for (int i = 0; i < read.Count; i++) foreach (var one in read[i]) places[one.Word] = i;
        var behind = new List<List<Unit>>?[read.Count];
        int at = 0;
        for (int i = 0; i < words.Count; i++)
        {
            if (notes.Contains(i)) (behind[at] ??= []).Add(words[i]);
            else if (places[i] >= 0) at = places[i];
        }
        var all = new List<List<Unit>>(words.Count);
        for (int i = 0; i < read.Count; i++)
        {
            all.Add(read[i]);
            if (behind[i] is { } its) all.AddRange(its);
        }
        return all;
    }

    /// <summary>Letters and the spaces between words, from the left, in the order in which they are read.</summary>
    private static List<Unit> InOrder(List<Unit> units, bool isRight, ReadingWork work, int? direction)
    {
        work.Take(200L * units.Count);
        // One character for each: what it is to the rules.
        var shown = new char[units.Count];
        var kinds = new Bidi.Kind[units.Count];
        int right = 0, left = 0;
        for (int i = 0; i < shown.Length; i++)
        {
            string text = units[i].Text;
            int first = char.IsSurrogatePair(text, 0) ? char.ConvertToUtf32(text[0], text[1]) : text[0];
            var kind = Bidi.Of(first);
            shown[i] = first > 0xFFFF || text.Length > 1 && kind == Bidi.Kind.L ? kind is Bidi.Kind.R or Bidi.Kind.AL ? 'א' : 'a' : text[0];
            // What steers the direction, or marks nothing, is no letter that is shown.
            if (kind is not (Bidi.Kind.L or Bidi.Kind.R or Bidi.Kind.AL or Bidi.Kind.EN or Bidi.Kind.AN or Bidi.Kind.ES or Bidi.Kind.ET or Bidi.Kind.CS or Bidi.Kind.WS or Bidi.Kind.ON)) (shown[i], kind) = ('•', Bidi.Kind.ON);
            kinds[i] = kind;
            if (kind is Bidi.Kind.R or Bidi.Kind.AL) right++;
            else if (kind == Bidi.Kind.L && char.IsLetter(shown[i])) left++;
        }
        var numbers = Numbers(shown, kinds);
        int likely = direction ?? (isRight || right > left ? 1 : 0);
        (int[] Order, bool[] Mirrored)? best = null;
        (int, int, int) least = (int.MaxValue, 0, 0);
        bool drawnInOrder = IsDrawnFromTheLeft(units, kinds);
        foreach (int paragraph in new[] { likely, 1 - likely })
            foreach (bool numbersFollow in new[] { true, false })
            {
                var order = Guess(shown, kinds, numbers, paragraph, numbersFollow, out var mirrored);
                if (!StandsSo(shown, order, mirrored, paragraph, out byte[] levels)) { best ??= (order, mirrored); continue; }
                var against = Against(units, shown, order, levels, mirrored, drawnInOrder);
                if (against.CompareTo(least) < 0) (best, least) = ((order, mirrored), against);
            }
        var read = new List<Unit>(units.Count);
        foreach (int i in best!.Value.Order)
        {
            var one = units[i];
            read.Add(best.Value.Mirrored[i] && one.Text.Length == 1 && one.Text != " " ? one with { Text = ((char)Bidi.Mirror(one.Text[0])).ToString() } : one);
        }
        // The tags know which part comes first. No one text may do it: in a row of a table each cell is a text of its own, and so are the sign of a list and what stands behind it.
        if (direction is not null) return read;
        bool differs = least.Item1 > 0 || least.Item2 > 0;
        // Quotation marks at both ends of a line can go in pairs and still be those of other words: "one "two three" four" for one "two" "three" four.
        bool torn = !HaveSameWords(read, units);
        if ((differs || torn || Odd(read, quotes: true) > 0) && ByTags(units, likely, isRight, work) is { } byTags)
        {
            if (least.Item1 > 0 || differs && Odd(byTags) < Odd(read)) return byTags;
            // Quotation marks say less than the marks at the end of a sentence do: each word has to be one that stands on the page.
            if (Odd(byTags, quotes: true) - (torn ? 1 : 0) < Odd(read, quotes: true) && HaveSameWords(byTags, units)) return byTags;
        }
        return read;
    }

    // Whether two orders of the same letters have the same words, apart from the order of those and of the letters within them.
    private static bool HaveSameWords(List<Unit> one, List<Unit> other)
    {
        static List<(int Word, int Letters)> Words(List<Unit> units)
        {
            var words = new List<(int, int)>();
            for (int i = 0, start = 0; i <= units.Count; i++)
            {
                if (i < units.Count && units[i].Text != " ") continue;
                // One that has letters of two is none of those that stand on the page.
                if (i > start) words.Add((units[start].Word == units[i - 1].Word ? units[start].Word : -2, i - start));
                start = i + 1;
            }
            words.Sort();
            return words;
        }
        return Words(one).SequenceEqual(Words(other));
    }

    // How many words of a text begin with a mark that ends one, and how many brackets have no other half. With quotes, also how many quotation marks have none.
    private static int Odd(List<Unit> read, bool quotes = false)
    {
        int odd = 0, open = 0, begun = 0;
        for (int i = 0; i < read.Count; i++)
        {
            char c = read[i].Text[0];
            if (IsEnd(c) && (i == 0 || read[i - 1].Text == " " || Bracket(read[i - 1].Text[0]) > 0)) odd++;
            open += Bracket(c);
            if (open < 0) { odd++; open = 0; }
            if (!quotes || !IsQuote(c)) continue;
            bool begins = i == 0 || read[i - 1].Text == " " || Bracket(read[i - 1].Text[0]) > 0, ends = i + 1 == read.Count || read[i + 1].Text == " " || IsEnd(read[i + 1].Text[0]) || Bracket(read[i + 1].Text[0]) < 0;
            if (begins == ends) continue;
            // An apostrophe can stand alone: at the end of a short form in Hebrew, and at both ends of a Latin word.
            bool alone = c is '\'' or '\u2019';
            if (begins && !(alone && char.IsAsciiLetter(read[i + 1].Text[0]))) begun++;
            else if (ends && begun > 0) begun--;
            else if (ends && !alone) odd++;
        }
        return odd + open + begun;
    }

    private static bool IsQuote(char c) => c is '"' or '\'' or '\u00AB' or '\u00BB' or >= '\u2018' and <= '\u201F' or '\u2039' or '\u203A';

    private static bool IsEnd(char c) => c is '.' or ',' or ':' or ';' or '?' or '!';

    /// <summary>The parts with a tag of their own, one after the other as the tags have them. Null where some have none, or all have the same.</summary>
    private static List<Unit>? ByTags(List<Unit> units, int direction, bool isRight, ReadingWork work)
    {
        var parts = new SortedDictionary<int, (List<Unit> Units, int From, int To)>();
        for (int i = 0; i < units.Count; i++)
        {
            // A space within a part is one of it.
            int tag = units[i].Text != " " ? units[i].Tag : i > 0 && i + 1 < units.Count && units[i - 1].Tag == units[i + 1].Tag ? units[i - 1].Tag : -2;
            if (tag == -1) return null;
            if (tag == -2) continue;
            if (!parts.TryGetValue(tag, out var its)) its = ([], i, i);
            its.Units.Add(units[i]);
            parts[tag] = (its.Units, its.From, i);
        }
        if (parts.Count < 2) return null;
        var each = parts.Values.ToArray();
        // -1 for Latin letters, 1 for Hebrew ones and numbers, 0 for a part of signs alone, which goes by those around it.
        var sides = Array.ConvertAll(each, part => Side(part.Units));
        var rights = Array.ConvertAll(each, part => part.Units.Exists(one => Bidi.Of(char.IsSurrogatePair(one.Text, 0) ? char.ConvertToUtf32(one.Text[0], one.Text[1]) : one.Text[0]) is Bidi.Kind.R or Bidi.Kind.AL));
        var read = new List<Unit>(units.Count);
        (int From, int To)? before = null;
        for (int i = 0; i < each.Length; i++)
        {
            var (all, from, to) = each[i];
            // Parts that touch are one word: a bracket and what is in it.
            if (before is { } last && from != last.To + 1 && to != last.From - 1) read.Add(new Unit(" ", default, -1, -1));
            // A part that has Hebrew and no Latin letter is written from the right, whatever stands beside it.
            int its = sides[i] == 1 && rights[i] || sides[i] == 0 && i > 0 && i + 1 < each.Length && sides[i - 1] == 1 && sides[i + 1] == 1 ? 1 : direction;
            // Numbers alone with a space between them are a cell of their own, and run as the document does. Without one they can be a piece of a text in Hebrew.
            if (sides[i] == 1 && !rights[i] && !isRight && all.Exists(one => one.Text == " ")) its = 0;
            read.AddRange(InOrder(all, false, work, its));
            before = (from, to);
        }
        return read;
    }

    private static int Side(List<Unit> part)
    {
        int side = 0;
        foreach (var one in part)
        {
            var kind = Bidi.Of(char.IsSurrogatePair(one.Text, 0) ? char.ConvertToUtf32(one.Text[0], one.Text[1]) : one.Text[0]);
            if (kind == Bidi.Kind.L) return -1;
            if (kind is Bidi.Kind.R or Bidi.Kind.AL or Bidi.Kind.EN or Bidi.Kind.AN) side = 1;
        }
        return side;
    }

    // For each character the number it is part of, with its sign, its percent and what divides its digits, or 0.
    private static int[] Numbers(char[] shown, Bidi.Kind[] kinds)
    {
        var part = new int[shown.Length];
        int count = 0;
        for (int i = 0; i < shown.Length; i++)
        {
            if (kinds[i] is not (Bidi.Kind.EN or Bidi.Kind.AN)) continue;
            int from = i, to = i;
            while (to + 1 < shown.Length && (kinds[to + 1] is Bidi.Kind.EN or Bidi.Kind.AN || kinds[to + 1] is Bidi.Kind.CS or Bidi.Kind.ES && to + 2 < shown.Length && kinds[to + 2] is Bidi.Kind.EN or Bidi.Kind.AN)) to++;
            int digits = to;
            while (to + 1 < shown.Length && kinds[to + 1] == Bidi.Kind.ET) to++;
            // A figure right behind it, as that of a note, is of the same number to the rules.
            if (to > digits) while (to + 1 < shown.Length && kinds[to + 1] is Bidi.Kind.EN or Bidi.Kind.AN) to++;
            while (from > 0 && part[from - 1] == 0 && kinds[from - 1] == Bidi.Kind.ET) from--;
            // A sign: not the dash between a word and a number, which stands at its other side.
            if (from == i && from > 0 && part[from - 1] == 0 && shown[from - 1] is '-' or '+' or '\u2212') from--;
            count++;
            for (int k = from; k <= to; k++) part[k] = count;
            i = Math.Max(to, digits);
        }
        return part;
    }

    /// <summary>A text for what is shown, in a paragraph of a direction: its characters by their places from the left. What was turned round is mirrored.</summary>
    private static int[] Guess(char[] shown, Bidi.Kind[] kinds, int[] numbers, int paragraph, bool numbersFollow, out bool[] mirrored)
    {
        int n = shown.Length;
        mirrored = new bool[n];
        // The parts that run against the paragraph, from the left.
        var parts = new List<(int From, int To)>();
        bool Runs(int i) => paragraph == 1 ? kinds[i] == Bidi.Kind.L : kinds[i] is Bidi.Kind.R or Bidi.Kind.AL;
        bool Stops(int i) => paragraph == 0 ? kinds[i] == Bidi.Kind.L : kinds[i] is Bidi.Kind.R or Bidi.Kind.AL;
        for (int i = 0; i < n; i++)
        {
            if (!Runs(i)) continue;
            int from = i, to = i;
            for (int k = i + 1; k < n && !Stops(k); k++) if (Runs(k)) to = k;
            int next = to;
            // What follows such a part in the text stands at its right in a paragraph from the right, and else at its left: numbers, and the bracket that closes one in it.
            int step = paragraph == 1 ? 1 : -1, end = paragraph == 1 ? to : from;
            int floor = parts.Count > 0 ? parts[^1].To : -1;
            int open = 0;
            bool isBeside = true;
            for (int k = from; k <= to; k++) open += Bracket(shown[k]) * step;
            for (int k = end + step; k > floor && k < n && !Stops(k); k += step)
            {
                if (numbers[k] > 0 && numbersFollow) end = k;
                int bracket = Bracket(shown[k]) * step;
                if (bracket < 0 && open > 0 && isBeside) end = k;
                isBeside &= shown[k] != ' ' && (numbers[k] == 0 || end == k);
                open += bracket;
            }
            if (paragraph == 1) next = to = end; else from = end;
            parts.Add((from, to));
            i = next;
        }

        var order = new List<int>(n);
        // Numbers run from left to right in both.
        void Backwards(int from, int to)
        {
            for (int i = to; i >= from; i--)
            {
                int first = i;
                if (numbers[i] > 0) while (first > from && numbers[first - 1] == numbers[i]) first--;
                for (int k = first; k <= i; k++) order.Add(k);
                i = first;
            }
        }
        if (paragraph == 1)
        {
            Array.Fill(mirrored, true);
            int last = n - 1;
            for (int p = parts.Count - 1; p >= 0; p--)
            {
                Backwards(parts[p].To + 1, last);
                for (int k = parts[p].From; k <= parts[p].To; k++) { order.Add(k); mirrored[k] = false; }
                last = parts[p].From - 1;
            }
            Backwards(0, last);
        }
        else
        {
            int at = 0;
            foreach (var (from, to) in parts)
            {
                for (; at < from; at++) order.Add(at);
                Backwards(from, to);
                for (; at <= to; at++) mirrored[at] = true;
            }
            for (; at < n; at++) order.Add(at);
        }
        return [.. order];
    }

    private static int Bracket(char c) => c is '(' or '[' or '{' ? 1 : c is ')' or ']' or '}' ? -1 : 0;

    /// <summary>Whether a text stands on the page as this one does.</summary>
    private static bool StandsSo(char[] shown, int[] order, bool[] mirrored, int paragraph, out byte[] levels)
    {
        var text = new char[order.Length];
        for (int i = 0; i < text.Length; i++) text[i] = mirrored[order[i]] ? (char)Bidi.Mirror(shown[order[i]]) : shown[order[i]];
        levels = Bidi.Levels(new string(text), paragraph);
        Bidi.AtLineEnd(levels, i => Bidi.Of(text[i]), paragraph);
        var places = Bidi.Order(levels);
        for (int i = 0; i < places.Length; i++)
            if (order[places[i]] != i || levels[places[i]] % 2 == 1 != mirrored[i] && Bidi.Mirror(shown[i]) != shown[i]) return false;
        return true;
    }

    // Many programs draw a line from left to right whatever it says, and then that tells nothing.
    private static bool IsDrawnFromTheLeft(List<Unit> units, Bidi.Kind[] kinds)
    {
        int before = -1;
        for (int i = 0; i < units.Count;)
        {
            int least = int.MaxValue, from = i;
            bool right = kinds[i] is Bidi.Kind.R or Bidi.Kind.AL;
            for (; i < units.Count && (i == from || kinds[i] is Bidi.Kind.R or Bidi.Kind.AL == right); i++) if (units[i].Order >= 0) least = Math.Min(least, units[i].Order);
            if (least == int.MaxValue) continue;
            if (least < before) return false;
            before = least;
        }
        return true;
    }

    /// <summary>What speaks against a text: that it goes back in the order of the tags, tears a word, begins one with a comma or closes a bracket that is not open, or goes back in the order in which the file draws.</summary>
    private static (int, int, int) Against(List<Unit> units, char[] shown, int[] order, byte[] levels, bool[] mirrored, bool drawnFromTheLeft)
    {
        int odd = 0, open = 0;
        var word = new int[shown.Length];
        for (int i = 1; i < word.Length; i++) word[i] = word[i - 1] + (shown[i] == ' ' ? 1 : 0);
        for (int i = 0; i < order.Length; i++)
        {
            char c = shown[order[i]];
            char previous = i > 0 ? shown[order[i - 1]] : ' ';
            // After a space or a bracket that opens.
            bool begins = previous == ' ' || Bracket(previous) == (mirrored[order[i - 1]] ? -1 : 1);
            if (begins && IsEnd(c)) odd++;
            if (char.IsLetterOrDigit(c) && char.IsLetterOrDigit(previous) && word[order[i]] != word[order[i - 1]]) odd++;
            open += mirrored[order[i]] ? -Bracket(c) : Bracket(c);
            if (open < 0) { odd++; open = 0; }
        }
        odd += open;

        int back = 0, before = -1;
        bool tags = false;
        foreach (int i in order)
        {
            if (units[i].Tag < 0) continue;
            if (before >= 0 && units[i].Tag != before) { tags = true; if (units[i].Tag < before) back++; }
            before = units[i].Tag;
        }
        if (tags)
        {
            // Within a part of Latin letters and numbers the file draws them as they are read.
            var hebrew = new HashSet<int>();
            for (int i = 0; i < units.Count; i++) if (Bidi.Of(shown[i]) is Bidi.Kind.R or Bidi.Kind.AL) hebrew.Add(units[i].Tag);
            int last = -1;
            foreach (int i in order)
            {
                if (units[i].Tag < 0 || hebrew.Contains(units[i].Tag) || !char.IsLetterOrDigit(shown[i])) continue;
                if (last >= 0 && units[last].Tag == units[i].Tag && units[last].Order > units[i].Order) back++;
                last = i;
            }
        }
        if (tags || drawnFromTheLeft) return (back, odd, 0);
        (back, before) = (0, -1);
        for (int i = 0; i < order.Length;)
        {
            int least = int.MaxValue, from = i;
            for (; i < order.Length && levels[i] == levels[from]; i++) if (units[order[i]].Order >= 0) least = Math.Min(least, units[order[i]].Order);
            if (least == int.MaxValue) continue;
            if (least < before) back++;
            before = least;
        }
        return (0, odd, back);
    }

    /// <summary>
    /// Puts the marks of these scripts, such as the points of Hebrew, to their letters. They are drawn on their own, above, beneath or in a letter, and some fonts give
    /// them no width. The file draws a mark right after its letter, or right before it, or all that are moved up or down at the end.
    /// </summary>
    public static List<ShownLetter> WithMarks(List<ShownLetter> letters, Func<double, double, double> along)
    {
        if (!letters.Exists(one => IsMark(one.Text))) return letters;
        var bases = letters.Where(one => !IsMark(one.Text) && !string.IsNullOrWhiteSpace(one.Text)).OrderBy(one => one.Order).ToArray();
        if (bases.Length == 0) return letters;
        var orders = Array.ConvertAll(bases, one => one.Order);
        var from = Array.ConvertAll(bases, one => Math.Min(along(one.X, one.Y), along(one.EndX, one.EndY)));
        var to = Array.ConvertAll(bases, one => Math.Max(along(one.X, one.Y), along(one.EndX, one.EndY)));
        var byPlace = Enumerable.Range(0, bases.Length).OrderBy(i => from[i]).ToArray();
        var starts = Array.ConvertAll(byPlace, i => from[i]);
        var alone = new List<ShownLetter>();
        var marks = new StringBuilder?[bases.Length];
        foreach (var mark in letters)
        {
            if (!IsMark(mark.Text)) { if (string.IsNullOrWhiteSpace(mark.Text)) alone.Add(mark); continue; }
            double at = (along(mark.X, mark.Y) + along(mark.EndX, mark.EndY)) / 2;
            double Far(int i) => i < 0 || i >= bases.Length ? double.MaxValue : Math.Max(0, Math.Max(from[i] - at, at - to[i]));
            int next = ~Array.BinarySearch(orders, mark.Order), before = next - 1;
            int place = Array.BinarySearch(starts, at);
            if (place < 0) place = ~place - 1;
            int under = place >= 0 ? byPlace[place] : byPlace[0];
            if (place + 1 < bases.Length && place >= 0 && Far(byPlace[place + 1]) < Far(under)) under = byPlace[place + 1];
            int its = Far(before) == 0 ? before : Far(next) == 0 ? next : Far(before) < mark.Size * 0.35 ? before : Far(next) < mark.Size * 0.35 ? next : under;
            if (Far(its) > mark.Size) { alone.Add(mark); continue; }
            (marks[its] ??= new()).Append(mark.Text);
            bases[its].Area = PageLines.Around(bases[its].Area, mark.Area);
        }
        for (int i = 0; i < bases.Length; i++) if (marks[i] is { } its) bases[i].Text += its;
        return [.. bases.Concat(alone).OrderBy(one => along(one.X, one.Y))];
    }

    private static bool IsMark(string text) => text.Length > 0 && text[0] is >= '\u0591' and <= '\u08FF' or '\uFB1E' && char.GetUnicodeCategory(text[0]) == UnicodeCategory.NonSpacingMark;
}

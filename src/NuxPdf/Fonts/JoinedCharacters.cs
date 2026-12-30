using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace NuxPdf.Fonts;

/// <summary>
/// The characters that are a letter and its marks in one: U+00E9 for "e" and U+0301. A text can have the two apart, as
/// the names of files on macOS do, and a font places a mark that is a glyph of its own where it likes, so both are
/// drawn as the one glyph where the font has it (NUXPDF-130).
/// </summary>
/// <remarks>
/// string.Normalize is not used: without ICU (InvariantGlobalization) it returns the text as it is and says nothing, it
/// refuses half of a surrogate pair, and it also changes characters that stand alone, such as U+212B.
/// </remarks>
internal static partial class JoinedCharacters
{
    /// <summary>
    /// The most marks at one letter that are looked at. No writing has more than a few; a letter with more is left as it is,
    /// so that no text costs more than its length.
    /// </summary>
    internal const int MostMarks = 30;

    private static readonly SearchValues<char> Joining = SearchValues.Create(Marks);

    // A set, not IndexOfAnyExceptInRange, which allocates in a program that has just started: see LineBreaks.WithoutHidden.
    private static readonly SearchValues<char> BeforeMarks = NuxPdf.Layout.LineBreaks.Below('\u0300');

    /// <summary>The characters up to the Hebrew letters that are no marks, but for a few signs.</summary>
    private static readonly SearchValues<char> WithoutMarks = SearchValues.Create(
        string.Concat(new[] { (0, 0x2FF), (0x370, 0x482), (0x48A, 0x58F), (0x5D0, 0x5EA) }.SelectMany(range => Enumerable.Range(range.Item1, range.Item2 - range.Item1 + 1)).Select(c => (char)c)));

    // Made the first time a text has a mark that can be joined: most programs never need it.
    private static class Table
    {
        private static readonly (char Letter, char Mark, char One)[] All =
            Pairs.SelectMany((pairs, m) => pairs.Chunk(2).Select(pair => (pair[0], Marks[m], pair[1]))).ToArray();
        internal static readonly FrozenDictionary<(char Letter, char Mark), char> Joined = All.ToFrozenDictionary(one => (one.Letter, one.Mark), one => one.One);
        internal static readonly FrozenDictionary<char, (char Letter, char Mark)> Parts = All.ToFrozenDictionary(one => one.One, one => (one.Letter, one.Mark));
    }

    internal static bool IsMark(char c) => c >= 0x300
        && CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    /// <summary>Whether a text has a mark, or one of the two vowel signs with a mark in them, U+0E33 and U+0EB3: most have none, and then there is nothing to ask about their characters.</summary>
    internal static bool HasMarks(string text)
    {
        int at = text.AsSpan().IndexOfAnyExcept(BeforeMarks);
        if (at < 0) return false;
        // Greek, Cyrillic and Hebrew letters are passed over without a look-up each.
        int other = text.AsSpan(at).IndexOfAnyExcept(WithoutMarks);
        if (other < 0) return false;
        for (at += other; at < text.Length; at++)
            // Half of a surrogate pair may be of a mark.
            if (text[at] >= '\u0300' && (IsMark(text[at]) || text[at] is '\u0E33' or '\u0EB3' || char.IsSurrogate(text[at]))) return true;
        return false;
    }

    /// <summary>
    /// The text with each letter and its marks as the one character the face has for them, or for the letter and some of
    /// them. Everything else stays as it is, and so does the text object where there is nothing to join. What was
    /// joined once is not changed by joining it again.
    /// </summary>
    internal static string In(string text, PdfFontFace face)
    {
        // Most text has nothing from U+0300 on, which is found out fastest.
        int found = text.AsSpan().IndexOfAnyExcept(BeforeMarks);
        if (found < 0) return text;
        int first = text.AsSpan(found).IndexOfAny(Joining);
        if (first < 0) return text;
        found += first;
        StringBuilder? joined = null;
        int done = 0;   // what comes before is in "joined", when there is one
        while (found >= 0)
        {
            int letter = found - 1, end = found + 1;
            while (letter >= done && IsMark(text[letter])) letter--;
            while (end < text.Length && IsMark(text[end])) end++;
            // A mark with nothing before it, at the start of the text, has no letter.
            if (letter >= done && end - letter - 1 <= MostMarks && Join(text.AsSpan(letter, end - letter), face) is { } one)
            {
                (joined ??= new StringBuilder(text.Length)).Append(text, done, letter - done).Append(one);
                done = end;
            }
            int next = text.AsSpan(end).IndexOfAny(Joining);
            found = next < 0 ? -1 : end + next;
        }
        return joined is null ? text : joined.Append(text, done, text.Length - done).ToString();
    }

    /// <summary>A letter with its marks, joined as far as the face has the characters; null where it has none that takes a mark away.</summary>
    private static string? Join(ReadOnlySpan<char> given, PdfFontFace face)
    {
        // The letter without the marks it has in it already: a U+00EA with a dot below is the same as a U+1EB9 with a circumflex.
        char letter = given[0];
        var marks = new List<char>(given.Length + 3);
        while (Table.Parts.TryGetValue(letter, out var parts)) { marks.Insert(0, parts.Mark); letter = parts.Letter; }
        marks.AddRange(given[1..]);
        // The order of Unicode: by class, those of one class as they are, and nothing past a mark of class 0.
        for (int i = 1; i < marks.Count; i++)
            for (int k = i; k > 0 && Class(marks[k]) is > 0 and var own && Class(marks[k - 1]) > own; k--) (marks[k], marks[k - 1]) = (marks[k - 1], marks[k]);

        // All that Unicode joins, if the face has that character, also where it lacks one on the way to it. Else mark by
        // mark, over the characters the face has.
        var (whole, left) = Compose(letter, marks, null);
        if (left.Count >= given.Length - 1 || !face.Has(whole)) (whole, left) = Compose(letter, marks, face);
        return left.Count < given.Length - 1 && face.Has(whole) ? whole + string.Concat(left) : null;
    }

    /// <summary>The letter joined with one mark after another, only over characters the face has where one is given, and the marks that are left.</summary>
    private static (char Letter, List<char> Left) Compose(char letter, List<char> marks, PdfFontFace? face)
    {
        var left = new List<char>();
        bool shut = false;   // a mark of class 0 is left: nothing after it reaches the letter
        foreach (char mark in marks)
        {
            // A mark that is left stands between the letter and those of its own class after it.
            bool reaches = !shut && (left.Count == 0 || Class(left[^1]) < Class(mark));
            if (reaches && Table.Joined.TryGetValue((letter, mark), out char one) && (face is null || face.Has(one))) letter = one;
            else { left.Add(mark); shut |= Class(mark) == 0; }
        }
        return (letter, left);
    }

    /// <summary>The combining class of a mark. One of a script whose classes are not listed has 0 here: nothing is joined past it.</summary>
    private static int Class(char mark) => mark is >= '\u0300' and <= '\u036F' ? Classes[mark - 0x300] : mark switch
    {
        '\u0653' or '\u0654' => 230,
        '\u0655' => 220,
        '\u093C' => 7,
        '\u3099' or '\u309A' => 8,
        _ => 0,
    };
}

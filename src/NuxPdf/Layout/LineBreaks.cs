using System.Buffers;
using System.Globalization;
using System.Text;

namespace NuxPdf.Layout;

/// <summary>
/// Where a line may break inside a word: the text between two runs of spaces. The rules are those of the section
/// "Where a line breaks" of the guide's page on text and paragraphs; a run of spaces (rule 1) is a break place of
/// its own, which the layout of a paragraph handles. Written from the Unicode character properties alone.
/// </summary>
internal static class LineBreaks
{
    public const char SoftHyphen = '\u00AD';
    /// <summary>U+2028 and U+2029, which break a line of a paragraph as a line end does.</summary>
    public const char LineSeparator = (char)0x2028, ParagraphSeparator = (char)0x2029;

    /// <summary>The characters after which a line may break inside a word: hyphens, slashes, dashes, the soft hyphen and the zero-width space.</summary>
    private static readonly SearchValues<char> Breakers = SearchValues.Create("-/\\\u2010\u2013\u2014\u00AD\u200B");

    /// <summary>
    /// The characters before U+034F, the first that shows nothing but for the soft hyphen. A set of them, not
    /// IndexOfAnyExceptInRange: until the runtime has fully compiled that generic method, each call of it allocates, and a
    /// program that writes one document and ends may never get that far.
    /// </summary>
    private static readonly SearchValues<char> Shown = Below('\u034F');

    /// <summary>The set of the characters before <paramref name="end"/>.</summary>
    internal static SearchValues<char> Below(char end)
    {
        var all = new char[end];
        for (int i = 0; i < all.Length; i++) all[i] = (char)i;
        return SearchValues.Create(all);
    }

    /// <summary>Whether a text has a character that can make a place to break. Most words have none, and are not looked at further.</summary>
    public static bool MayBreak(string text) => text.AsSpan().IndexOfAny(Breakers) >= 0;

    /// <summary>
    /// Adds the places of <paramref name="text"/> where a line may break, in order. A place is the index of the
    /// character the next line would start with; neither end of the text is one.
    /// </summary>
    public static void Find(string text, List<int> places)
    {
        // A place has something drawn on both sides of it: a word that starts or ends with a soft hyphen or a
        // zero-width space has no place there, where a line would end with nothing but a hyphen.
        int first = text.AsSpan().IndexOfAnyExcept(Unseen), last = text.AsSpan().LastIndexOfAnyExcept(Unseen);
        for (int i = Math.Max(first, 0); ; i++)
        {
            int k = text.AsSpan(i).IndexOfAny(Breakers);
            if (k < 0) return;
            i += k;
            if (i >= last) return;
            if (IsPlace(text, i)) places.Add(i + 1);
        }
    }

    /// <summary>The characters that are never drawn: the soft hyphen, the zero-width space and the word joiner.</summary>
    private static readonly SearchValues<char> Unseen = SearchValues.Create("\u00AD\u200B\u2060");

    /// <summary>Whether a line may break after the character at <paramref name="i"/>, which is one of <see cref="Breakers"/> and not the last.</summary>
    private static bool IsPlace(string text, int i)
    {
        switch (text[i])
        {
            // Rules 4 and 5, and rule 6: never beside a character that holds its neighbours together.
            case SoftHyphen or '\u200B':
                return !Joins(text[i + 1]) && (i == 0 || !Joins(text[i - 1]));
            // Rule 3: after a dash that a letter follows.
            case '\u2013' or '\u2014':
                return LettersFrom(text, i + 1, 1);
            // Rule 2: two letters directly before and two directly after.
            default:
                return LettersBefore(text, i) && LettersFrom(text, i + 1, 2);
        }
    }

    /// <summary>Rule 6: the no-break space, the narrow no-break space, the non-breaking hyphen and the word joiner.</summary>
    private static bool Joins(char c) => c is '\u00A0' or '\u202F' or '\u2011' or '\u2060';

    // The characters of the basic plane that show nothing, and what the others are written with. Made the first time a word
    // has a character from U+034F on.
    private static class Hidden
    {
        internal static readonly SearchValues<char> All = SearchValues.Create(Enumerable.Range(0, 0x10000).Select(c => (char)c)
            .Where(c => char.IsHighSurrogate(c) || !char.IsSurrogate(c) && IsHidden(c)).ToArray());
    }

    /// <summary>
    /// What shows nothing and has no part in where a line breaks: all but the zero-width space, the word joiner and the
    /// Hangul fillers, which can have a width.
    /// </summary>
    private static bool IsHidden(int c) => PdfFontFace.IsNeverShown(c) && c is not (0x200B or 0x2060) && !PdfFontFace.IsFiller(c);

    /// <summary>
    /// A word without the characters that show nothing, such as the marks of direction that come with a copied phone
    /// number: the line breaks, and the word is cut, as if they were not there. One that a mark follows stays, as it keeps
    /// the mark apart from the letter before; it is not drawn. The word object itself where there is nothing to take out.
    /// </summary>
    public static string WithoutHidden(string word)
    {
        // Latin text is answered fastest, and it is most of it.
        int from = word.AsSpan().IndexOfAnyExcept(Shown);
        if (from < 0) return word;
        int at = word.AsSpan(from).IndexOfAny(Hidden.All);
        if (at < 0) return word;
        at += from;
        var kept = new StringBuilder(word.Length).Append(word, 0, at);
        int waiting = -1;   // where the hidden characters start whose next character is not known yet
        while (at < word.Length)
        {
            bool sound = Rune.DecodeFromUtf16(word.AsSpan(at), out var rune, out int length) == OperationStatus.Done;
            if (sound && IsHidden(rune.Value)) { if (waiting < 0) waiting = at; }
            else
            {
                if (waiting >= 0 && sound && IsMark(rune)) kept.Append(word, waiting, at - waiting);
                waiting = -1;
                kept.Append(word, at, length);
            }
            at += length;
        }
        return kept.ToString();
    }

    /// <summary>Whether a character is a combining mark, which belongs to the letter before it.</summary>
    internal static bool IsMark(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    /// <summary>Whether <paramref name="count"/> letters start at <paramref name="at"/>, each with its combining marks.</summary>
    private static bool LettersFrom(string text, int at, int count)
    {
        for (int n = 0; n < count; n++)
        {
            if (at >= text.Length || Rune.DecodeFromUtf16(text.AsSpan(at), out var rune, out int length) != OperationStatus.Done || !Rune.IsLetter(rune)) return false;
            at += length;
            while (at < text.Length && Rune.DecodeFromUtf16(text.AsSpan(at), out rune, out length) == OperationStatus.Done && IsMark(rune)) at += length;
        }
        return true;
    }

    /// <summary>Whether two letters, each with its combining marks, end directly before <paramref name="at"/>.</summary>
    private static bool LettersBefore(string text, int at)
    {
        for (int n = 0; n < 2; n++)
        {
            Rune rune;
            int length;
            while (at > 0 && Rune.DecodeLastFromUtf16(text.AsSpan(0, at), out rune, out length) == OperationStatus.Done && IsMark(rune)) at -= length;
            if (at == 0 || Rune.DecodeLastFromUtf16(text.AsSpan(0, at), out rune, out length) != OperationStatus.Done || !Rune.IsLetter(rune)) return false;
            at -= length;
        }
        return true;
    }

    /// <summary>
    /// Rule 8: the characters after which a part that has no place to break, and is wider than a line, is
    /// preferably cut: those that end the pieces of an address, a path or a number.
    /// </summary>
    public static bool IsCutAfter(int c) => c is '/' or '\\' or '-' or '.' or ',' or ':' or ';' or '@' or '_' or '?' or '&' or '=' or '#';
}

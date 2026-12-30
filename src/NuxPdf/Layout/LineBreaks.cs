using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NuxPdf.Layout;

/// <summary>
/// Where a line may break inside a word: the text between two runs of spaces. The rules are those of the section
/// "Where a line breaks" of the guide's page on text and paragraphs; a run of spaces (rule 1) is a break place of
/// its own, which the layout of a paragraph handles. Written from the Unicode character properties alone.
/// </summary>
internal static partial class LineBreaks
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

    /// <summary>Whether a text has a character that can make a place to break, other than a Chinese or Japanese one. Most words have none, and are not looked at further.</summary>
    public static bool MayBreak(string text) => text.AsSpan().IndexOfAny(Breakers) >= 0;

    /// <summary>
    /// Adds the places of <paramref name="text"/> where a line may break, in order. A place is the index of the
    /// character the next line would start with; neither end of the text is one.
    /// </summary>
    public static void Find(string text, List<int> places)
    {
        if (MayHaveIdeographs(text)) { FindAmongIdeographs(text, places); return; }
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
                // Nor beside a space that holds two words together: the line breaks at that, if anywhere.
                return !Joins(text[i + 1]) && text[i + 1] != ' ' && (i == 0 || !Joins(text[i - 1]) && text[i - 1] != ' ');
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
    public static string WithoutHidden(string word, bool keepSteering = false)
    {
        if (keepSteering && word.AsSpan().IndexOfAny(Steering) >= 0) return word;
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

    private static readonly SearchValues<char> Steering = SearchValues.Create("\u200E\u200F\u061C\u202A\u202B\u202C\u202D\u202E\u2066\u2067\u2068\u2069");

    /// <summary>Whether a character is a combining mark, which belongs to the letter before it.</summary>
    internal static bool IsMark(Rune rune) => Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    /// <summary>Whether no line begins with a character where words are divided anywhere: a mark, and the vowels U+0E33 of Thai and U+0EB3 of Lao, which have a ring in them that stands on the letter before.</summary>
    internal static bool StaysWithLetter(Rune rune) => rune.Value is 0xE33 or 0xEB3 || IsMark(rune);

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

    /// <summary>The most characters of a text without a place to break that counts as a word or a number. No column is made for a longer one.</summary>
    public const int LongestWord = 60;
    /// <summary>From this length on, a text of letters and digits mixed is a key or a checksum, which is cut as an address is.</summary>
    private const int LongCode = 32;

    /// <summary>
    /// Whether a word or a number that is cut in two at <paramref name="at"/> can be misread, or looks like a fault, so that
    /// a warning is due, unless it is part of an address (<see cref="IsAddress"/>). That is so inside a number, a date and a word. It is not so where
    /// the text goes on after a mark that ends a piece of it, as in "AB-|1234", in a long code, beside a character of a
    /// script that is written without spaces, or in a row of dots or lines.
    /// </summary>
    public static bool IsHarmfulCut(string text, int at)
    {
        int end = at;
        Rune before;
        do
        {
            if (Rune.DecodeLastFromUtf16(text.AsSpan(0, end), out before, out int length) != OperationStatus.Done) return false;
            end -= length;
        }
        while (end > 0 && IsMark(before));
        if (Rune.DecodeFromUtf16(text.AsSpan(at), out var after, out _) != OperationStatus.Done) return false;
        if (IsWithoutSpaces(before.Value) || IsWithoutSpaces(after.Value) || !Rune.IsLetterOrDigit(before) && !Rune.IsLetterOrDigit(after)) return false;
        bool letters = false, digits = false;
        foreach (char c in text)
        {
            letters |= char.IsLetter(c);
            digits |= char.IsDigit(c);
        }
        if (IsCutAfter(before.Value))
        {
            if (!Rune.IsDigit(after)) return false;
            char previous = end > 0 ? text[end - 1] : ' ';
            // A sign or a decimal point that is left alone in front of its digits.
            if (!char.IsLetterOrDigit(previous)) return before.Value is '-' or '.' or ',';
            return char.IsDigit(previous) && (!letters || before.Value is '.' or ',' or ':');
        }
        return !(letters && digits && text.Length >= LongCode);
    }

    /// <summary>
    /// Whether the text between two runs of spaces has the shape of the address of a page or a mailbox, or of a path:
    /// null where it has not. False where it has no more than the shape, as "N/A/1,597,655.41" and "qty3@1,597,655.41"
    /// have, so that an amount in it counts as one; true where it is nothing else. A date with slashes has no letters.
    /// </summary>
    public static bool? IsAddress(string text)
    {
        int at = text.IndexOf('@');
        bool sure = text.Contains("://", StringComparison.Ordinal) || text.Contains("www.", StringComparison.OrdinalIgnoreCase);
        bool shape = sure || at > 0 && at < text.Length - 1 || text.AsSpan().Count('/') > 1 || text.AsSpan().Count('\\') > 1;
        if (!shape || !text.Any(char.IsLetter)) return null;
        // Besides those: a path from its root, from where a program is or with a drive.
        return sure || text[0] is '/' or '\\' or '.' or '~' || text[1] == ':' && text[2] is '/' or '\\'
            || text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || BeginsWithHost(text) || BeginsWithHost(text.AsSpan(at + 1));
    }

    private static readonly SearchValues<char> HostCharacters = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-.");

    /// <summary>Whether a text begins with the name of a computer on the internet, such as "example.com", and ends there or goes on with a path.</summary>
    private static bool BeginsWithHost(ReadOnlySpan<char> text)
    {
        int end = text.IndexOfAny("/:?#");
        if (end >= 0) text = text[..end];
        int dot = text.LastIndexOf('.');
        return dot > 0 && dot < text.Length - 2 && text.IndexOfAnyExcept(HostCharacters) < 0 && text[(dot + 1)..].IndexOfAnyInRange('0', '9') < 0;
    }

    /// <summary>
    /// Whether <paramref name="at"/> is inside an amount written with separators: a comma, an apostrophe or a no-break space
    /// between groups of three digits, with or without decimals ("1,597,655.41"), points with decimals after a comma
    /// ("1.597.655,41"), or commas as in India ("15,97,655.41"). Points alone are none: "10.120.130.140" and "2.100.200"
    /// are an address and a version.
    /// </summary>
    public static bool IsInAmount(string text, int at)
    {
        // What is around the place, as far as a number can reach: a text can be long, and is cut often.
        int from = Math.Max(0, at - LongestWord);
        foreach (var amount in Amount().EnumerateMatches(text.AsSpan(from, Math.Min(text.Length, at + LongestWord) - from)))
            if (from + amount.Index < at && at < from + amount.Index + amount.Length) return true;
        return false;
    }

    [GeneratedRegex(@"(?<![0-9.,])[0-9]{1,3}(?:(?:([,'\u2019\u00A0\u202F])[0-9]{3}(?:\1[0-9]{3})*|,[0-9]{2}(?:,[0-9]{2})*,[0-9]{3})(?:[.,][0-9]+)?|(?:\.[0-9]{3})+,[0-9]+)(?![0-9]|[.,][0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Amount();

    /// <summary>
    /// The characters of the scripts that are written without spaces between words, or that go on in the next line after
    /// any syllable: Thai, Lao, Tibetan, Burmese, Khmer, Chinese, Japanese, Korean and Yi, with their punctuation.
    /// </summary>
    private static bool IsWithoutSpaces(int c) => c >= 0x0E00 && c is <= 0x109F or (>= 0x1100 and <= 0x11FF) or (>= 0x1780 and <= 0x17FF) or (>= 0x1950 and <= 0x19FF)
        or (>= 0x1A20 and <= 0x1AAF) or (>= 0x2E80 and <= 0xA4CF) or (>= 0xA960 and <= 0xA97F) or (>= 0xAA60 and <= 0xAADF) or (>= 0xAC00 and <= 0xD7FF)
        or (>= 0xF900 and <= 0xFAFF) or (>= 0xFE30 and <= 0xFE4F) or (>= 0xFF00 and <= 0xFFEF) or (>= 0x16FE0 and <= 0x18DFF) or (>= 0x1AFF0 and <= 0x1B2FF) or (>= 0x20000 and <= 0x3FFFF);
}

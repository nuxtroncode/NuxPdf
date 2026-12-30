using System.Buffers;
using System.Text;

namespace NuxPdf.Layout;

/// <summary>
/// Where a line may break beside a Chinese or Japanese character, and which words stay with the one before or after them
/// though a space is between them. These are the rules of Unicode's Standard Annex 14 that speak of such places, and no
/// others: between two other characters the rules of <see cref="Find"/> hold, so text in Latin letters is not changed.
/// </summary>
internal static partial class LineBreaks
{
    /// <summary>
    /// The most spaces in a row that hold the words beside them together. It is more than any language asks, and bounds the
    /// work where such words turn out to be wider than the line and are taken apart again.
    /// </summary>
    public const int MostHeld = 8;

    /// <summary>Whether a text may have a Chinese or Japanese character: from U+2E80 on, with the halves of the characters after the basic plane.</summary>
    public static bool MayHaveIdeographs(string text) => text.AsSpan().IndexOfAnyInRange('\u2E80', '\uFFFF') >= 0;

    /// <summary>
    /// Whether a character is written with Chinese and Japanese: ideographs, kana, bopomofo, Yi and the wide marks. Korean
    /// syllables are not: Korean is written with spaces, and a line breaks at those.
    /// </summary>
    private static bool IsIdeographic(int c) => c >= 0x2E80 && c is <= 0x3130 or (>= 0x3190 and <= 0xA4CF) or (>= 0xF900 and <= 0xFAFF)
        or (>= 0xFE10 and <= 0xFE1F) or (>= 0xFE30 and <= 0xFE6F) or (>= 0xFF01 and <= 0xFF9F) or (>= 0xFFE0 and <= 0xFFE6)
        or (>= 0x16FE0 and <= 0x18DFF) or (>= 0x1AFF0 and <= 0x1B2FF) or (>= 0x1F200 and <= 0x1F2FF) or (>= 0x20000 and <= 0x3FFFD);

    private static Class ClassOf(Rune rune)
    {
        int c = rune.Value;
        // The digits of the wide forms are ideographs for Unicode, which would divide a number after any of them.
        if (c is >= 0xFF10 and <= 0xFF19 || Rune.IsDigit(rune)) return Class.Digit;
        if (c >= 0x300 && IsMark(rune)) return Class.Mark;
        if (c > 0xFFFF) return IsLargeNonStarter(c) ? Class.NonStarter : IsIdeographic(c) ? Class.Ideograph : Class.Letter;
        int low = 0, high = ClassRanges.Length / 3 - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (c < ClassRanges[middle * 3]) high = middle - 1;
            else if (c > ClassRanges[middle * 3 + 1]) low = middle + 1;
            else return (Class)ClassRanges[middle * 3 + 2];
        }
        return IsIdeographic(c) ? Class.Ideograph : Class.Letter;
    }

    /// <summary>A character with the marks after it: its class, and whether it is written with Chinese and Japanese.</summary>
    private readonly record struct Letter(int At, int Length, int Character, Class Class, bool Wide);

    private static Letter LetterAt(string text, int at)
    {
        if (at >= text.Length) return new(at, 0, -1, Class.Letter, false);
        Rune.DecodeFromUtf16(text.AsSpan(at), out var rune, out int length);
        int first = rune.Value, end = at + length;
        var own = ClassOf(rune);
        // A mark after a soft hyphen or a zero-width space is none of theirs: the line may break before it.
        while (first is not (SoftHyphen or '\u200B') && end < text.Length && text[end] >= '\u0300' && Rune.DecodeFromUtf16(text.AsSpan(end), out rune, out length) == OperationStatus.Done && IsMark(rune)) end += length;
        return new(at, end - at, first, own, IsIdeographic(first));
    }

    /// <summary>The places of a text with Chinese or Japanese characters, as <see cref="Find"/> gives them for others.</summary>
    private static void FindAmongIdeographs(string text, List<int> places)
    {
        // Wide spaces that a text starts with are its indent, and are not left alone on a line.
        int first = text.AsSpan().IndexOfAnyExcept("\u00AD\u200B\u2060\u3000"), last = text.AsSpan().LastIndexOfAnyExcept(Unseen);
        if (first < 0) return;
        var (before, a, b) = (new Letter(0, 0, -1, Class.Letter, false), LetterAt(text, 0), default(Letter));
        // 1 in a number, 2 after the bracket that closes one.
        int number = a.Class == Class.Digit ? 1 : 0;
        while (a.At + a.Length <= last)
        {
            b = LetterAt(text, a.At + a.Length);
            var next = LetterAt(text, b.At + b.Length);
            bool own = b.At > first && (a.Character is not (SoftHyphen or '\u200B') && (a.Wide || b.Wide)
                ? MayPart(before, a, b, next, number)
                : Breakers.Contains(text[b.At - 1]) && IsPlace(text, b.At - 1));
            if (own) places.Add(b.At);
            number = b.Class == Class.Digit ? 1 : number == 1 && b.Character is '.' or ',' or '/' or ':' or '\uFF0C' or '\uFF0E' ? 1 : number == 1 && b.Class == Class.Close ? 2 : 0;
            (before, a) = (a, b);
        }
    }

    /// <summary>
    /// Whether a line may break between two characters of which one is Chinese or Japanese. The numbers are those of the
    /// rules in Unicode's Standard Annex 14, revision 17.0.0.
    /// </summary>
    private static bool MayPart(Letter before, Letter a, Letter b, Letter next, int number)
    {
        if (b.Character is SoftHyphen or '\u200B' or ' ' || a.Character == ' ') return false;                       // 7, 21
        if (a.Class == Class.Glue || b.Class == Class.Glue || a.Class == Class.Mark && a.At == 0) return false;     // 11, 12
        if (b.Class is Class.Close or Class.Exclamation or Class.NonStarter || a.Class is Class.Open or Class.Before) return false; // 13, 14, 16, 21, 22
        if (b.Class == Class.Quote && (!IsFirstQuote(b.Character) || !a.Wide || !next.Wide)) return false;           // 19, 19a
        if (a.Class == Class.Quote && (!IsLastQuote(a.Character) || !b.Wide || !before.Wide)) return false;
        bool money = a.Class is Class.Prefix or Class.Postfix;
        return !(a.Class == Class.Prefix && b.Class == Class.Ideograph || a.Class == Class.Ideograph && b.Class == Class.Postfix // 23a
            || money && b.Class is Class.Letter or Class.Digit || a.Class == Class.Letter && b.Class is Class.Prefix or Class.Postfix // 24, 25
            || number > 0 && b.Class is Class.Prefix or Class.Postfix || number == 1 && b.Class == Class.Digit
            || money && b.Class == Class.Open && next.Class == Class.Digit
            || a.Class is Class.Letter or Class.Digit && b.Class is Class.Letter or Class.Digit                     // 23, 28
            || a.Class is Class.Letter or Class.Digit && b.Class == Class.Open && !b.Wide                           // 30
            || a.Class == Class.Close && a.Character is ')' or ']' && b.Class is Class.Letter or Class.Digit);
    }

    private static bool IsFirstQuote(int c) => Rune.IsValid(c) && Rune.GetUnicodeCategory(new Rune(c)) == System.Globalization.UnicodeCategory.InitialQuotePunctuation;
    private static bool IsLastQuote(int c) => Rune.IsValid(c) && Rune.GetUnicodeCategory(new Rune(c)) == System.Globalization.UnicodeCategory.FinalQuotePunctuation;

    private static readonly SearchValues<char> Holding = SearchValues.Create("?!:;\u00AB\u00BB\u2039\u203A");

    /// <summary>Whether a text has a mark that <see cref="StaysWithBefore"/> or <see cref="KeepsNext"/> can speak of, after a space or at its start. Most have none.</summary>
    public static bool MayHoldWords(string text)
    {
        for (int at = 0; text.AsSpan(at).IndexOfAny(Holding) is >= 0 and var next; at++)
        {
            at += next;
            if (at == 0 || text[at - 1] == ' ' || text[at] is '\u00AB' or '\u2039') return true;
        }
        return false;
    }

    /// <summary>
    /// Whether a word stays on the line of the word before it, though a space is between them: marks that stand alone, as
    /// in the French "Où est-il ?" and "« oui »", or a word that a Chinese or Japanese closing mark starts. A mark that
    /// more text follows, as in " ?page=2" or " :8080", is a word of its own.
    /// </summary>
    public static bool StaysWithBefore(string word)
    {
        char c = word[0];
        if (c is >= 'A' and <= 'z') return false;   // most words
        if (c is '?' or '!' or ':' or ';' or '\u00BB' or '\u203A') return word.Length == 1 || word.AsSpan().IndexOfAnyExcept("?!:;\u00BB\u203A.,)]\u2026\u201D\u2019\"") < 0;
        return c >= '\u3001' && IsIdeographic(c) && ClassOf(new Rune(c)) is Class.Close or Class.Exclamation;
    }

    /// <summary>Whether the word after a word stays on its line: it is an opening mark that stands alone, as in "« oui »", or ends with a Chinese or Japanese one.</summary>
    public static bool KeepsNext(string word)
    {
        char c = word[^1];
        if (c < '\u00AB') return false;     // most words
        if (c is '\u00AB' or '\u2039') return word.Length == 1 || word.AsSpan().IndexOfAnyExcept("\u00AB\u2039([\u201C\u2018\"") < 0;
        return c >= '\u3001' && !char.IsSurrogate(c) && IsIdeographic(c) && ClassOf(new Rune(c)) == Class.Open;
    }

    /// <summary>Whether one of the two characters beside a place is written with Chinese and Japanese. Marks belong to the letter before them.</summary>
    private static bool IsBesideIdeograph(string text, int place)
    {
        if (LetterAt(text, place).Wide) return true;
        while (place > 0 && Rune.DecodeLastFromUtf16(text.AsSpan(0, place), out var rune, out int length) == OperationStatus.Done)
        {
            if (!IsMark(rune) && rune.Value is not (SoftHyphen or 0x200B or 0x2060)) return IsIdeographic(rune.Value);
            place -= length;
        }
        return false;
    }

    /// <summary>
    /// The parts of a text between which a line may break, for text that is wrapped without a paragraph: its words, each with a
    /// space before it but the first, and the parts of Chinese and Japanese ones. Words that a space holds together are one part.
    /// </summary>
    public static List<string> Parts(string text)
    {
        var parts = new List<string>();
        string? before = null;
        int held = 0;
        List<int>? places = null;
        foreach (string word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            bool holds = before != null && held < MostHeld && (StaysWithBefore(word) || KeepsNext(before));
            before = word;
            held = holds ? held + 1 : 0;
            string own = parts.Count == 0 ? word : " " + word;
            if (holds)
            {
                own = parts[^1] + own;
                parts.RemoveAt(parts.Count - 1);
            }
            int from = 0;
            if (MayHaveIdeographs(word))
            {
                (places ??= []).Clear();
                Find(own, places);
                foreach (int place in places)
                {
                    // A hyphen for a soft hyphen is drawn in paragraphs alone, and a space stays with the word after it.
                    // Beside other characters, Korean ones too, text that is wrapped without a paragraph breaks at its spaces alone.
                    if (own[place - 1] is SoftHyphen or ' ' || !IsBesideIdeograph(own, place)) continue;
                    parts.Add(own[from..place]);
                    from = place;
                }
            }
            parts.Add(own[from..]);
        }
        return parts;
    }

    /// <summary>
    /// The text of each inline of a paragraph with no-break spaces after the words of one letter, for a program that breaks the
    /// lines itself. What <paramref name="inlines"/> has besides text ends a word, or is one that is no letter. Null where no text is in a language
    /// that asks for it: <paramref name="language"/>, or that of an inline.
    /// </summary>
    public static string[]? WithHeldLetters(List<Inline> inlines, string? language)
    {
        bool around = IsForOneLetterWords(language);
        bool IsAsked(Inline inline) => inline.Style?.Language is { } its ? IsForOneLetterWords(its) : around;
        if (!inlines.Exists(IsAsked)) return null;
        var texts = new string[inlines.Count];
        var all = new StringBuilder();
        foreach (var inline in inlines)
            all.Append(inline.Kind switch
            {
                InlineKind.Text => inline.IsCode ? new string('0', inline.Text.Length) : inline.Text,
                InlineKind.LineBreak or InlineKind.Tab or InlineKind.Field => "\n",
                _ => "0",
            });
        // The words of the other languages, which have to be there as what the letters stand beside.
        bool[]? asked = null;
        if (inlines.Exists(inline => !IsAsked(inline)))
        {
            asked = new bool[all.Length];
            int from = 0;
            foreach (var inline in inlines)
            {
                int length = inline.Kind == InlineKind.Text ? inline.Text.Length : 1;
                asked.AsSpan(from, length).Fill(IsAsked(inline));
                from += length;
            }
        }
        string text = all.ToString();
        for (int at = 0; at < text.Length;)
        {
            int end = at;
            while (end < text.Length && !EndsWord(text[end])) end++;
            int next = end;
            while (next < text.Length && text[next] == ' ') next++;
            if (end > at && next > end && next < text.Length && !EndsWord(text[next]) && asked?[end - 1] != false && IsOneLetter(text[at..end]))
                for (int i = end; i < next; i++) all[i] = '\u00A0';
            at = Math.Max(next, at + 1);
        }
        int start = 0;
        for (int n = 0; n < texts.Length; n++)
        {
            int length = inlines[n].Kind == InlineKind.Text ? inlines[n].Text.Length : 1;
            texts[n] = inlines[n].Kind != InlineKind.Text || inlines[n].IsCode ? inlines[n].Text : all.ToString(start, length);
            start += length;
        }
        return texts;

        static bool EndsWord(char c) => c is ' ' or '\t' or '\n' or '\r' or LineSeparator or ParagraphSeparator;
    }

    /// <summary>Whether a word is a single letter, with or without an opening bracket or quotation mark: "w", "(z".</summary>
    public static bool IsOneLetter(string word)
    {
        int at = 0;
        while (at < word.Length - 1 && word[at] is '(' or '[' or '"' or '\u201E' or '\u201C' or '\u00AB') at++;
        return at == word.Length - 1 && char.IsLetter(word[at]);
    }

    /// <summary>Whether a one-letter word is not left at the end of a line in the language: Polish, Czech and Slovak.</summary>
    public static bool IsForOneLetterWords(string? language) =>
        language is { Length: >= 2 } && (language.Length == 2 || language[2] == '-') && language[..2].ToLowerInvariant() is "pl" or "cs" or "sk";
}

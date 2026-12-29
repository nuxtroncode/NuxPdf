using System.Buffers;
using System.Globalization;
using System.Text;

namespace NuxPdf.Layout;

/// <summary>
/// Where the words of one language can be divided at the end of a line, read from a pattern file. Added to
/// <see cref="Document.Hyphenation"/>, it turns hyphenation on for the text in that language.
/// </summary>
/// <remarks>
/// A pattern is a piece of a word with digits between its letters, and a dot where the word starts or ends. All patterns that occur in a word are
/// laid over it, the highest digit at each place wins, and the word can be divided where that is odd. One object can be used for many documents, on
/// several threads too, as long as nothing is set on it meanwhile.
/// </remarks>
// Written from the description of the method in Franklin M. Liang, "Word Hy-phen-a-tion by Com-put-er" (Stanford, 1983), and from nobody's code.
public sealed class HyphenationPatterns
{
    // A tree of letters: the node that a letter leads to from another node, by both of them, so that a step takes as long however many letters there are.
    // And for each node where its digits start in _digits (0 for none). Node 0 is the root.
    private readonly Dictionary<long, int> _next = [];
    private readonly List<int> _digitsAt = [0];
    private readonly List<byte> _digits = [0];
    private readonly Dictionary<string, int[]> _exceptions = new(StringComparer.Ordinal);

    /// <summary>The longest word, in letters, that is looked at. A longer one is no word.</summary>
    private const int LongestWord = 100;
    /// <summary>The longest pattern, in characters. Those that are published have 14 letters at most.</summary>
    private const int LongestPattern = 64;
    /// <summary>The most characters of a text of patterns, and the most different letters in it: a text with more is not one.</summary>
    private const int MostText = 2_000_000, MostLetters = 2_000;

    /// <summary>Reads the patterns of a language. For some languages the package NuxPdf.Hyphenation has them ready: <c>LanguagePatterns.For("de")</c>.</summary>
    /// <param name="language">
    /// The language they are for, such as "de" or "en-GB". They are used for text in that language and in those whose names go on from
    /// it: "de" for "de", "de-DE" and "de-AT", but "en-GB" not for "en-US".
    /// </param>
    /// <param name="patterns">
    /// The text of a pattern file: one that TeX reads, with <c>\patterns{...}</c> and <c>\hyphenation{...}</c>, or the patterns alone with
    /// spaces or line ends between them.
    /// </param>
    /// <exception cref="ArgumentNullException">One of the two is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="language"/> is no name of a language, or <paramref name="patterns"/> holds none, something that is no pattern, or more than 2,000,000 characters, 2,000 different letters or 64 letters in a pattern.</exception>
    public HyphenationPatterns(string language, string patterns)
    {
        ArgumentNullException.ThrowIfNull(language);
        ArgumentNullException.ThrowIfNull(patterns);
        Language = Paragraph.CheckLanguage(language, nameof(language))!;
        if (patterns.Length > MostText)
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"The text given for \"{language}\" has {patterns.Length:N0} characters. Hyphenation patterns have {MostText:N0} at most: give the text of one pattern file."), nameof(patterns));
        string text = WithoutComments(patterns);
        var letters = new HashSet<char>();
        bool forTex = text.Contains("\\patterns", StringComparison.Ordinal);
        foreach (string pattern in Words(forTex ? Groups(text, "\\patterns") : text)) AddPattern(pattern, letters);
        if (_digits.Count == 1) throw new ArgumentException($"There are no hyphenation patterns in the text given for \"{language}\". Give the text of the pattern file, not its path.", nameof(patterns));
        if (forTex) foreach (string word in Words(Groups(text, "\\hyphenation"))) AddException(word);
        _next.TrimExcess();
    }

    /// <summary>The same patterns, with a <see cref="LettersBefore"/> and <see cref="LettersAfter"/> of their own. Nothing is read or copied: what was read never changes.</summary>
    internal HyphenationPatterns(HyphenationPatterns same) =>
        (Language, _next, _digitsAt, _digits, _exceptions) = (same.Language, same._next, same._digitsAt, same._digits, same._exceptions);

    /// <summary>The language the patterns are for, as it was given.</summary>
    public string Language { get; }

    /// <summary>The least letters of a word that stay on the line, before the hyphen: 2 unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int LettersBefore { get => _before; set => _before = AtLeastOne(value); }
    private int _before = 2;
    /// <summary>The least letters of a word that go to the next line: 3 unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int LettersAfter { get => _after; set => _after = AtLeastOne(value); }
    private int _after = 3;
    private static int AtLeastOne(int value) => value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "At least one letter of a word is on each side of the hyphen.");

    /// <summary>How well the patterns fit a language: the length of their name where the language's starts with it, else 0.</summary>
    internal int Fits(string? language) => language != null && Fits(Language, language) ? Language.Length : 0;

    /// <summary>Whether patterns of this name are for the language: "de" for "de" and "de-AT".</summary>
    internal static bool Fits(string name, string language) =>
        language.StartsWith(name, StringComparison.OrdinalIgnoreCase) && (language.Length == name.Length || language[name.Length] == '-');

    // ---- reading ------------------------------------------------------------------------------

    private static string WithoutComments(string text)
    {
        if (!text.Contains('%')) return text;
        var kept = new StringBuilder(text.Length);
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            int comment = line.IndexOf('%');
            kept.Append(comment < 0 ? line : line[..comment]).Append('\n');
        }
        return kept.ToString();
    }

    /// <summary>What stands in the braces after a command of TeX, wherever the text has it.</summary>
    private static string Groups(string text, string command)
    {
        var all = new StringBuilder();
        for (int at = 0; (at = text.IndexOf(command, at, StringComparison.Ordinal)) >= 0;)
        {
            int open = text.IndexOf('{', at), close = open < 0 ? -1 : text.IndexOf('}', open);
            if (close < 0) break;
            all.Append(text, open + 1, close - open - 1).Append(' ');
            at = close;
        }
        return all.ToString();
    }

    private static string[] Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private void AddPattern(string pattern, HashSet<char> different)
    {
        // The digits stand before the letter they are given with; the last one after the last letter.
        Span<byte> digits = stackalloc byte[LongestPattern + 1];
        digits.Clear();
        int node = 0, letters = 0;
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            bool digit = char.IsAsciiDigit(c);
            // A dot is the start or the end of a word, and two digits stand nowhere side by side: "hyph-de-1996.tex" is the name of a file.
            if (letters == LongestPattern && !digit)
                throw new ArgumentException($"\"{PdfForm.Cut(pattern)}\" is no hyphenation pattern: it has more than {LongestPattern} letters. Give the text of a pattern file, with spaces or line ends between the patterns.", "patterns");
            if (digit ? i > 0 && char.IsAsciiDigit(pattern[i - 1])
                : !(IsOfAWord(c) || c is '-' || c == '.' && (letters == 0 || pattern.AsSpan(i + 1).IndexOfAnyExceptInRange('0', '9') < 0)))
                throw new ArgumentException($"\"{PdfForm.Cut(pattern)}\" is no hyphenation pattern: those have letters with single digits between them, and a dot at the start or the end, such as \".ab3sch\". Give the text of a pattern file.", "patterns");
            if (digit) { digits[letters] = (byte)(c - '0'); continue; }
            c = Simple(c);
            if (different.Add(c) && different.Count > MostLetters)
                throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"The text has more than {MostLetters:N0} different letters, which no language has patterns for. Give the text of one pattern file."), "patterns");
            if (!_next.TryGetValue(Step(node, c), out int child))
            {
                _next[Step(node, c)] = child = _digitsAt.Count;
                _digitsAt.Add(0);
            }
            node = child;
            letters++;
        }
        int used = letters + 1;
        while (used > 0 && digits[used - 1] == 0) used--;
        if (letters == 0 || used == 0) return;
        _digitsAt[node] = _digits.Count;
        _digits.Add((byte)used);
        for (int i = 0; i < used; i++) _digits.Add(digits[i]);
    }

    private static long Step(int node, char c) => (long)node << 16 | c;

    // "ta-ble": the word may be divided there and nowhere else. One without a hyphen is never divided.
    private void AddException(string word)
    {
        var places = new List<int>();
        var letters = new StringBuilder(word.Length);
        foreach (char c in word)
            if (c == '-') places.Add(letters.Length);
            else letters.Append(Simple(c));
        _exceptions[letters.ToString()] = [.. places];
    }

    /// <summary>A letter, a mark on one, or an apostrophe.</summary>
    private static bool IsOfAWord(char c) => char.IsLetter(c) || IsApostrophe(c) || IsMark(c);
    private static bool IsApostrophe(char c) => c is '\'' or '\u2019';
    private static bool IsMark(char c) => char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
    /// <summary>A character as the patterns are compared: a small letter, and one kind of apostrophe.</summary>
    private static char Simple(char c) => c == '\u2019' ? '\'' : char.ToLowerInvariant(c);

    // ---- dividing -----------------------------------------------------------------------------

    /// <summary>The characters that no word has: a text between two spaces with one of them is a number, an address, a name in a program, or is to stay whole (U+2060).</summary>
    private static readonly SearchValues<char> NotInWords = SearchValues.Create("0123456789@_\\#=\u2060");

    /// <summary>
    /// Adds the places of a text between two spaces where a word of it can be divided: the index of the character that the next
    /// line starts with. None in a number, an address, a word in capitals or with one inside, and a word that has a place the program chose.
    /// </summary>
    internal void Find(string text, List<int> places)
    {
        if (text.Length < LettersBefore + LettersAfter || text.AsSpan().IndexOfAny(NotInWords) >= 0 || LineBreaks.IsAddress(text) != null) return;
        // "example.com/page", "guide.pdf": a dot between two letters is in no word.
        for (int i = text.IndexOf('.'); i >= 0 && i < text.Length - 1; i = text.IndexOf('.', i + 1))
            if (i > 0 && char.IsLetter(text[i - 1]) && char.IsLetter(text[i + 1])) return;
        for (int i = 0; i < text.Length;)
        {
            if (!char.IsLetter(text[i])) { i++; continue; }
            int start = i;
            bool chosen = false, capital = false;
            for (i++; i < text.Length; i++)
            {
                char c = text[i];
                if (c is LineBreaks.SoftHyphen or '\u200B') chosen = true;
                else if (IsApostrophe(c) ? i == text.Length - 1 || !char.IsLetter(text[i + 1]) : !IsOfAWord(c)) break;
                // "L'Aquila" is a name like others: its capital stands at the start.
                else capital |= char.IsUpper(c) && !IsApostrophe(text[i - 1]);
            }
            if (!chosen && !capital) FindInWord(text.AsSpan(start, i - start), start, places);
        }
    }

    private void FindInWord(ReadOnlySpan<char> word, int offset, List<int> places)
    {
        if (word.Length > LongestWord) return;
        Span<char> letters = stackalloc char[word.Length + 2];
        letters[0] = letters[^1] = '.';
        for (int i = 0; i < word.Length; i++) letters[i + 1] = Simple(word[i]);
        // The highest digit before each of them.
        Span<byte> highest = stackalloc byte[letters.Length + 1];
        highest.Clear();
        if (_exceptions.Count > 0 && _exceptions.TryGetValue(letters[1..^1].ToString(), out var given)) foreach (int place in given) highest[place + 1] = 1;
        else
            for (int from = 0; from < letters.Length; from++)
                for (int at = from, node = 0; at < letters.Length && _next.TryGetValue(Step(node, letters[at]), out node); at++)
                {
                    int digits = _digitsAt[node];
                    if (digits == 0) continue;
                    for (int d = 0, used = _digits[digits]; d < used; d++) highest[from + d] = Math.Max(highest[from + d], _digits[digits + 1 + d]);
                }
        for (int place = LettersBefore; place <= word.Length - LettersAfter; place++)
        {
            if ((highest[place + 1] & 1) == 0 || !char.IsLetter(word[place])) continue;
            // The letters on each side count from an apostrophe: "l'a-" is one letter. So nothing is divided beside one either.
            int apostrophe = word[..place].LastIndexOfAny('\'', '\u2019'), next = word[place..].IndexOfAny('\'', '\u2019');
            if (place - apostrophe - 1 >= LettersBefore && (next < 0 ? word.Length - place : next) >= LettersAfter) places.Add(offset + place);
        }
    }
}

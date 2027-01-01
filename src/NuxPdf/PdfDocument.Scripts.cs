using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

// Scripts that NuxPdf cannot write yet (NUXPDF-273).
public sealed partial class PdfDocument
{
    /// <summary>A script that comes out wrong.</summary>
    /// <param name="Name">Its name in English.</param>
    /// <param name="Languages">The languages that are written in it.</param>
    /// <param name="Wrong">What is wrong with it.</param>
    /// <param name="At">Its characters, each stretch with its last one.</param>
    internal sealed record Script(string Name, string Languages, string Wrong, params (int First, int Last)[] At)
    {
        /// <summary>For a script whose letters join: what a program may have done that makes it right. Null for the others.</summary>
        public string? Unless { get; init; }

        /// <summary>For Thai and Lao: only a mark that runs into another one or into its letter comes out wrong, in a font that has no place for it.</summary>
        public bool OnlyWhereMarksMeet { get; init; }

        public bool Has(int codePoint)
        {
            foreach (var (first, last) in At) if (codePoint >= first && codePoint <= last) return true;
            return false;
        }
    }

    private const string NotJoined = "its letters are not joined", InForm = "in their joined forms",
        BeforeAndAround = "vowel signs that belong before a letter stand after it, marks above and under a letter are not fitted to it",
        Joined = BeforeAndAround + ", and joined letters are not formed",
        Under = BeforeAndAround + ", and letters that belong under another one are not put there",
        UnderAlone = "vowel signs are not joined to their letters, and letters that belong under another one are not put there",
        Tones = "a mark runs into another one or into its letter";

    /// <summary>
    /// The scripts that come out wrong. A change that draws one of them right takes its line out, and with it goes the warning; the
    /// guide names them too. What is wrong was checked with the chapters of the Unicode Standard 17.0 about them.
    /// </summary>
    internal static readonly Script[] ScriptsNotDrawnRight =
    [
        new("Arabic", "Arabic, Persian and Urdu", NotJoined, (0x600, 0x6FF), (0x750, 0x77F), (0x870, 0x8FF), (0xFB50, 0xFDFF), (0xFE70, 0xFEFF), (0x10EC0, 0x10EFF), (0x1EE00, 0x1EEFF)) { Unless = InForm },
        new("Syriac", "Syriac", NotJoined, (0x700, 0x74F), (0x860, 0x86F)) { Unless = InForm },
        new("Thaana", "Dhivehi", "the vowel signs above and under a letter may not be fitted to it", (0x780, 0x7BF)),
        new("N'Ko", "the Manden languages", NotJoined, (0x7C0, 0x7FF)) { Unless = InForm },
        // Every other script of IsRightToLeft: Adlam, Samaritan, Hanifi Rohingya and those that only scholars write.
        new("", "", "its letters are not joined where they should be") { Unless = InForm },
        new("Devanagari", "Hindi, Marathi and Nepali", Joined, (0x900, 0x97F)),
        new("Bengali", "Bengali and Assamese", Joined, (0x980, 0x9FF)),
        new("Gurmukhi", "Punjabi", Under, (0xA00, 0xA7F)),
        new("Gujarati", "Gujarati", Joined, (0xA80, 0xAFF)),
        new("Odia", "Odia", Joined, (0xB00, 0xB7F)),
        new("Tamil", "Tamil", Joined, (0xB80, 0xBFF)),
        new("Telugu", "Telugu", UnderAlone, (0xC00, 0xC7F)),
        new("Kannada", "Kannada", UnderAlone, (0xC80, 0xCFF)),
        new("Malayalam", "Malayalam", Joined, (0xD00, 0xD7F)),
        new("Sinhala", "Sinhala", Joined, (0xD80, 0xDFF)),
        new("Thai", "Thai", Tones, (0xE00, 0xE7F)) { OnlyWhereMarksMeet = true },
        new("Lao", "Lao", Tones, (0xE80, 0xEFF)) { OnlyWhereMarksMeet = true },
        new("Tibetan", "Tibetan and Dzongkha", "letters that belong under one another are not put together", (0xF00, 0xFFF)),
        new("Myanmar", "Burmese", Under, (0x1000, 0x109F)),
        new("Khmer", "Khmer", Under, (0x1780, 0x17FF)),
    ];

    // One bit for each of them that was listed.
    private int _scriptsListed;

    /// <summary>Lists the scripts of the characters of a text that are written from right to left and that its font shows, but for Hebrew, which comes out right.</summary>
    private void ListScripts(PdfPage page, PdfFontFace face, string text)
    {
        // The scripts from right to left stand first in the table, and the last of them takes every other one. Most characters are in the block of the
        // one before, whose script is listed by then: they are passed over.
        int first = 0, last = 0x5FF;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c < 0x600 || c >= first && c <= last || c is >= '\uFB1D' and <= '\uFB4F') continue;
            if (!System.Text.Rune.TryGetRuneAt(text, i, out var rune) || !IsRightToLeft(rune.Value)) continue;
            int at = 0;
            while (ScriptsNotDrawnRight[at].At.Length > 0 && !ScriptsNotDrawnRight[at].Has(rune.Value)) at++;
            if ((_scriptsListed & 1 << at) == 0)
            {
                if (face.Missing(rune.Value) >= 0) continue;
                ListScript(page, text, at, rune.Value);
            }
            if (ScriptsNotDrawnRight[at].At is [var block, ..]) (first, last) = block;
        }
    }

    /// <summary>
    /// Lists the script of a character from U+0900 to U+17FF where it is a mark that comes out wrong: a text without marks is right in these scripts, and so is
    /// one whose marks all stand after their letter.
    /// </summary>
    /// <param name="page">The page the text is drawn on.</param>
    /// <param name="face">Its font.</param>
    /// <param name="text">The text.</param>
    /// <param name="letter">The letter the mark belongs to, or a mark above it; 0 for none.</param>
    /// <param name="before">The character before this one in it, or 0.</param>
    /// <param name="codePoint">The character.</param>
    /// <returns>Whether it is a mark of such a script: it is then not listed as a mark beside its letter, which asks for another font. None helps, and the marks
    /// of Thai fonts stand at the right end of a letter, which looks like beside it.</returns>
    private bool IsOfScriptNotDrawnRight(PdfPage page, PdfFontFace face, string text, int letter, int before, int codePoint)
    {
        // The two vowel signs of U+0E33 and U+0EB3 have a mark in them and are none.
        if (!Fonts.JoinedCharacters.IsMark((char)codePoint) && codePoint is not (0xE33 or 0xEB3) || PdfFontFace.IsNeverShown(codePoint)) return false;
        int at = Array.FindIndex(ScriptsNotDrawnRight, script => script.Has(codePoint));
        if (at < 0) return false;
        var script = ScriptsNotDrawnRight[at];
        if ((_scriptsListed & 1 << at) != 0 || StandsAfterItsLetter(codePoint) || face.Missing(codePoint) >= 0) return true;
        if (!script.OnlyWhereMarksMeet || RunsIntoAnother(face, letter, before, codePoint, script.At[0].First)) ListScript(page, text, at, codePoint, face);
        return true;
    }

    private static bool RunsIntoAnother(PdfFontFace face, int letter, int before, int mark, int block) =>
        IsAboveAnother(before - block, mark - block) || MeetsItsLetter(face, letter, mark, block);

    /// <summary>Whether a character is a mark of Thai or Lao: they stand above or under the letter before them as they come, but where two of them meet.</summary>
    internal static bool IsThaiOrLaoMark(int codePoint) => codePoint is >= 0xE00 and <= 0xEFF && Fonts.JoinedCharacters.IsMark((char)codePoint);

    /// <summary>As for the text of a page, for the value of a form field: Thai and Lao are listed where a mark runs into another one or into its letter. The value is not in the message.</summary>
    internal void CheckMarksOfField(PdfFontFace face, List<string> lines, string field)
    {
        foreach (string line in lines)
        {
            if (!Fonts.JoinedCharacters.HasMarks(line)) continue;
            int before = 0, letter = 0, index = 0;
            var letters = Fonts.LetterWithMarks.In(line, face);
            foreach (char c in line)
            {
                bool placed = Fonts.LetterWithMarks.ArePlacedAt(letters, index++);
                int at = c is < '\u0E00' or > '\u0EFF' ? -1 : Array.FindIndex(ScriptsNotDrawnRight, script => script.Has(c));
                if (at >= 0 && !placed && (_scriptsListed & 1 << at) == 0 && (IsThaiOrLaoMark(c) || c is '\u0E33' or '\u0EB3')
                    && RunsIntoAnother(face, letter, before, c, ScriptsNotDrawnRight[at].At[0].First))
                {
                    _scriptsListed |= 1 << at;
                    var script = ScriptsNotDrawnRight[at];
                    _log.Note(PdfWarningKind.ScriptNotSupported, $"The value of the form field '{field}' is in the {script.Name} script, and the font {face.For(letter).Name} does not say where the marks of a letter stand: {script.Wrong}. "
                        + "The value is drawn like that. Use a font that says it in its table GPOS. This is said once for each script, however many texts are in it.");
                }
                before = c;
                if (!IsUnder(c)) letter = c;
            }
        }
    }

    /// <summary>Whether a character is a vowel sign of Thai or Lao beneath its letter: a mark above that letter goes by the letter all the same.</summary>
    private static bool IsUnder(int c) => c is (>= 0xE38 and <= 0xE3A) or (>= 0xEB8 and <= 0xEBA) or 0xEBC;

    /// <summary>
    /// Whether a mark is a sign that stands after its letter as a character of its own, which is how it is drawn: the vowel signs and end signs
    /// with the place "Right" in IndicPositionalCategory.txt of Unicode 17.0, without those that change their form or that of the letter.
    /// </summary>
    private static bool StandsAfterItsLetter(int codePoint) => codePoint is 0x903 or 0x93B or 0x93E or 0x940 or 0x949 or 0x94A or 0x94B or 0x94C or 0x94F // Devanagari
        or 0x982 or 0x983 or 0x9BE or 0x9C0                      // Bengali
        or 0xA03 or 0xA3E or 0xA40                               // Gurmukhi
        or 0xA83 or 0xABE or 0xAC0 or 0xAC9 or 0xACB or 0xACC    // Gujarati
        or 0xB02 or 0xB03 or 0xB3E or 0xB40                      // Odia
        or 0xBBE                                                 // Tamil
        or 0xD02 or 0xD03 or 0xD3E                               // Malayalam
        or 0xD82 or 0xD83;                                       // Sinhala

    /// <summary>
    /// Whether a Thai or Lao mark runs into its letter: one above a letter with a tall end, or one under a Thai letter that reaches below the line. A font that has
    /// room for it is right; where that cannot be seen, it is taken to be wrong.
    /// </summary>
    private static bool MeetsItsLetter(PdfFontFace face, int letter, int mark, int block)
    {
        bool thai = block == 0xE00;
        bool pair = (mark - block) switch
        {
            0x31 or 0x33 or (>= 0x34 and <= 0x37) or 0x3B or (>= 0x47 and <= 0x4E) => letter - block is 0x1B or 0x1D or 0x1F || thai && letter == 0xE2C,
            >= 0x38 and <= 0x3A => thai && letter is >= 0xE0D and <= 0xE10,
            _ => false,
        };
        // Of U+0E33 and U+0EB3 the ring counts, which is U+0E4D and U+0ECD, and not the part after the letter.
        return pair && face.MarkMeets(letter, mark == block + 0x33 ? block + 0x4D : mark) != false;
    }

    /// <summary>Whether a Thai or Lao mark comes above another one, where the font's own place for it is taken. (The two blocks are laid out alike.)</summary>
    private static bool IsAboveAnother(int before, int mark) =>
        mark is >= 0x47 and <= 0x4E && before is 0x31 or (>= 0x34 and <= 0x37) or 0x3B or (>= 0x47 and <= 0x4E)
        || mark == 0x33 && before is >= 0x48 and <= 0x4B;

    private bool _turnedListed;

    /// <summary>
    /// Lists a Hebrew text that a program seems to have turned around itself, as it had to for older versions: it would be turned back. Such a text has
    /// words that begin with a letter that only ends words. Said once.
    /// </summary>
    internal void LooksReversed(PdfPage page, string text)
    {
        if (_turnedListed || text.AsSpan().IndexOfAny("\u05DA\u05DD\u05DF\u05E3\u05E5") < 0) return;
        bool inWord = false;
        for (int i = 0; i + 1 < text.Length; i++)
        {
            bool letter = IsHebrewLetter(text[i]);
            if (letter && !inWord && text[i] is '\u05DA' or '\u05DD' or '\u05DF' or '\u05E3' or '\u05E5' && IsHebrewLetter(text[i + 1]))
            {
                _turnedListed = true;
                int number = NumberOf(page);
                string message = $"The text that begins \"{Beginning(text)}\" {(number > 0 ? Say($"on page {number}") : "on a page that is not in the document")} has a Hebrew word that begins with a letter which only ends words. "
                    + "It seems that the program turns the text around itself. NuxPdf now does that, so the text reads backwards. Give it in the order it is read in, "
                    + "or put U+202D before it and U+202C after it, which keeps it as it is. This is said once, however many texts are like that.";
                _log.Note(PdfWarningKind.TextLooksReversed, message);
                _textWarningListed?.Invoke(PdfWarningKind.TextLooksReversed, message);
                return;
            }
            if (!Fonts.JoinedCharacters.IsMark(text[i])) inWord = letter || inWord && text[i] is '"' or '\'' or '\u05F3' or '\u05F4';
        }

        static bool IsHebrewLetter(char c) => c is >= '\u05D0' and <= '\u05EA';
    }

    private void ListScript(PdfPage page, string text, int at, int codePoint, PdfFontFace? face = null)
    {
        if ((_scriptsListed & 1 << at) != 0) return;
        _scriptsListed |= 1 << at;
        var (name, languages, wrong, _) = ScriptsNotDrawnRight[at];
        string? unless = ScriptsNotDrawnRight[at].Unless;
        int number = NumberOf(page);
        string where = number > 0 ? Say($"on page {number}") : "on a page that is not in the document";
        string script = name.Length == 0 ? Say($"a script that is written from right to left (the first character of it is U+{codePoint:X4})")
            : name == languages ? $"the {name} script" : $"the {name} script (for {languages})";
        string message = face is not null && ScriptsNotDrawnRight[at].OnlyWhereMarksMeet
            ? $"The text that begins \"{Beginning(text)}\" {where} is in {script}, and the font {face.Name} does not say where the marks of a letter stand: {wrong}. "
            + $"Use a font that says it in its table GPOS. This is said once for each script, however many texts are in it."
            : $"The text that begins \"{Beginning(text)}\" {where} is in {script}, and NuxPdf cannot put the letters of that script together yet: {wrong}. "
            + $"No other font helps. Put such a text in as a picture ({nameof(PdfImage)}). "
            + (unless is null ? "" : $"Where the program has put the letters {unless}, they are drawn as they are given, and a search in the PDF may not find the words. ")
            + "This is said once for each script, however many texts are in it.";
        _log.Note(PdfWarningKind.ScriptNotSupported, message);
        _textWarningListed?.Invoke(PdfWarningKind.ScriptNotSupported, message);
    }
}

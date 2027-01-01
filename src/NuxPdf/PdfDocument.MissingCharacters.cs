using System.Globalization;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

// Characters a text is drawn with that its font cannot show (NUXPDF-35).
public sealed partial class PdfDocument
{
    /// <summary>How many characters a document lists as missing. One more warning then says there are more.</summary>
    internal const int MostMissingCharacters = 100;

    // Each font and character that was listed, and when the list is full, one more: then nothing is added. A font is
    // known by its kind and name, which the message gives: the same file loaded twice is one font to the reader.
    private HashSet<(bool Standard, string Font, int CodePoint)>? _missingCharacters;

    // Told each warning about drawn text while a layout document renders into this one.
    private Action<PdfWarningKind, string>? _textWarningListed;

    /// <summary>
    /// Tells <paramref name="listed"/> the kind and the message of each warning about drawn text
    /// (<see cref="PdfWarningKind.MissingCharacter"/>, <see cref="PdfWarningKind.ScriptNotSupported"/>, <see cref="PdfWarningKind.FontWeightNotDrawn"/>)
    /// until the result is disposed: a layout document lists them as well while it renders, and not after.
    /// </summary>
    internal IDisposable ListTextWarnings(Action<PdfWarningKind, string> listed)
    {
        _textWarningListed = listed;
        return new Unlisten(this);
    }

    private sealed class Unlisten(PdfDocument doc) : IDisposable
    {
        public void Dispose() => doc._textWarningListed = null;
    }

    /// <summary>
    /// Lists each character of a text that the face would draw without a glyph of its own: before anything of the
    /// text is written, so that what is done about it can also be to refuse the text. A text with two characters or
    /// more that are written from right to left is listed too, where their letters join: one alone has none to join with. Those the face
    /// lacks do not count, as nothing of them is there to be read: the message for a missing character says it of them.
    /// A mark that is drawn beside its letter (<see cref="PdfFontFace.IsBeside"/>) is listed as well, also where the letter
    /// is in a text of its own before this one, but for the scripts that come out wrong in any font: these are listed by their name. Gives whether the text has marks.
    /// </summary>
    internal bool CheckCharacters(PdfPage page, PdfFont font, string text, bool continues = false)
    {
        var face = font.Face;
        if (face.HasAscii && System.Text.Ascii.IsValid(text)) return false;
        if (Fonts.JoinedCharacters.HasMarks(text)) { CheckWithMarks(page, font, text, continues); return true; }
        int notJoined = 0;
        foreach (var rune in text.EnumerateRunes())
            if (face.Missing(rune.Value) is int missing and >= 0) CharacterMissing(page, font, text, missing);
            else if (IsNotJoined(rune.Value)) notJoined++;
        if (notJoined > 1) ListScripts(page, face, text);
        return false;
    }

    /// <summary>
    /// The same for a text with marks. It is apart because few texts have any: <see cref="CheckCharacters"/> stays small
    /// enough for the runtime to compile it into its caller, which makes it faster while a program starts.
    /// </summary>
    private void CheckWithMarks(PdfPage page, PdfFont font, string text, bool continues)
    {
        var face = font.Face;
        int before = continues ? 0 : -1, notJoined = 0, last = 0, letter = 0, at = 0;
        var letters = Fonts.LetterWithMarks.In(text, face);
        foreach (var rune in text.EnumerateRunes())
        {
            bool placed = Fonts.LetterWithMarks.ArePlacedAt(letters, at);
            at += rune.Utf16SequenceLength;
            bool listed = !placed && rune.Value is >= 0x900 and <= 0x17FF && IsOfScriptNotDrawnRight(page, face, text, letter, last, rune.Value);
            last = rune.Value;
            // A mark above a letter goes by the letter, also where a vowel sign of Thai or Lao is beneath it.
            if (!IsUnder(last)) letter = last;
            if (face.IsBeside(rune.Value, ref before)) { if (!listed && !placed) CharacterMissing(page, font, text, rune.Value, before); }
            else if (face.Missing(rune.Value) is int missing and >= 0) CharacterMissing(page, font, text, missing);
            else if (IsNotJoined(rune.Value)) notJoined++;
        }
        if (notJoined > 1) ListScripts(page, face, text);
    }

    /// <summary>A script whose letters none of the built-in fonts has, and the font in a package beside NuxPdf has all of (NUXPDF-286, NUXPDF-325).</summary>
    /// <param name="Name">What its letters are called.</param>
    /// <param name="Language">What the package, NuxPdf.Fonts.Georgian, and the property it adds, PdfFontFamily.Georgian, are called after.</param>
    /// <param name="Letter">Its first letter: a font without it does not have the script.</param>
    /// <param name="At">Its characters, each stretch with its last one.</param>
    private sealed record ScriptOfAPackage(string Name, string Language, int Letter, params (int First, int Last)[] At)
    {
        public bool Has(int codePoint)
        {
            foreach (var (first, last) in At) if (codePoint >= first && codePoint <= last) return true;
            return false;
        }
    }

    private static readonly ScriptOfAPackage[] ScriptsOfPackages =
    [
        new("Georgian", "Georgian", 0x10D0, (0x10A0, 0x10FF), (0x1C90, 0x1CBF), (0x2D00, 0x2D2F)),
        new("Armenian", "Armenian", 0x561, (0x530, 0x58F), (0xFB13, 0xFB17)),
        new("Ethiopic", "Amharic", 0x1200, (0x1200, 0x139F), (0x2D80, 0x2DDF), (0xAB00, 0xAB2F), (0x1E7E0, 0x1E7FF)),
    ];

    // One bit for each of them that was listed.
    private int _packageScriptsListed;

    private void CharacterMissing(PdfPage page, PdfFont font, string text, int codePoint, int letter = -1)
    {
        var face = font.Face;
        // A mark beside its letter is a character that the font has.
        if (letter < 0)
        {
            page.LacksCharacterOf ??= face.Name;
            if (IsOfScriptOfAPackage(page, font, text, codePoint)) return;
        }
        var listed = _missingCharacters ??= new();
        if (listed.Count > MostMissingCharacters || !listed.Add((face is Fonts.StandardFontFace, face.Name, codePoint))) return;
        string message = listed.Count > MostMissingCharacters
            ? Say($"More than {MostMissingCharacters} characters are missing from the fonts of this document. The first {MostMissingCharacters} are listed, and the others are not.")
            : letter >= 0 ? MarkBesideMessage(face, codePoint, letter, NumberOf(page))
            : MissingCharacterMessage(face, codePoint, NumberOf(page), font.FallbackFaces());
        _log.Note(PdfWarningKind.MissingCharacter, message);
        _textWarningListed?.Invoke(PdfWarningKind.MissingCharacter, message);
    }

    /// <summary>
    /// Whether a missing character is of a script that a package has a font for and this font and its others have no letters of. The script is then listed, once
    /// for the document: a warning for each letter would say thirty times what one line of the program puts right. A font with the script that lacks one
    /// character of it is another matter, and the character is listed as any other.
    /// </summary>
    private bool IsOfScriptOfAPackage(PdfPage page, PdfFont font, string text, int codePoint)
    {
        int at = 0;
        while (!ScriptsOfPackages[at].Has(codePoint)) if (++at == ScriptsOfPackages.Length) return false;
        var (name, language, first, _) = ScriptsOfPackages[at];
        var others = font.FallbackFaces() ?? [];
        if (font.Face.Missing(first) < 0 || Array.Exists(others, other => other.Missing(first) < 0)) return false;
        if ((_packageScriptsListed & 1 << at) != 0) return true;
        _packageScriptsListed |= 1 << at;
        int number = NumberOf(page);
        string nor = others.Length switch
        {
            0 => "",
            1 => $", and neither has its fallback font {others[0].Name}",
            _ => $", and neither has any of its fallback fonts {string.Join(", ", others[..^1].Select(other => other.Name))} and {others[^1].Name}",
        };
        // Not of the sign of a currency after an amount.
        string letters = System.Text.Rune.IsLetter(new(codePoint)) ? "letters" : "characters";
        string message = $"The font {font.Face.Name} has no {name} {letters}{(name != language ? $", which {language} is written in" : "")}{nor}. The text that begins \"{Beginning(text)}\" {(number > 0 ? Say($"on page {number}") : "on a page that is not in the document")} has them, and each is drawn as "
            + (font.Face is Fonts.StandardFontFace ? "'?'. " : "the font's box for a missing character, and a reader of the file gets no text for it. ")
            + $"Add the package NuxPdf.Fonts.{language}, and put its font behind yours, after any that is there: doc.Font = {nameof(PdfFontFamily)}.{nameof(PdfFontFamily.Arimo)}.{nameof(PdfFontFamily.WithFallback)}({nameof(PdfFontFamily)}.{language}), "
            + $"or {nameof(PdfFont)}.{nameof(PdfFont.WithFallback)}({nameof(PdfFontFamily)}.{language}.Regular) for text that is drawn. VB, F# and C# before version 14 write {language}FontFamily.get_{language}() for {nameof(PdfFontFamily)}.{language}. Another font that has the {letters} does as well. "
            + "This is said once for each script, however many texts are in it.";
        _log.Note(PdfWarningKind.MissingCharacter, message);
        _textWarningListed?.Invoke(PdfWarningKind.MissingCharacter, message);
        return true;
    }

    /// <summary>The message for a mark a face draws beside its letter, which is 0 where it is in a text before the one with the mark.</summary>
    internal static string MarkBesideMessage(PdfFontFace face, int mark, int letter, int pageNumber)
    {
        string shown = $"'\U000025CC{char.ConvertFromUtf32(mark)}' ({Say($"U+{mark:X4}")})";
        string where = pageNumber > 0 ? Say($"on page {pageNumber}") : "on a page that is not in the document";
        return (letter == 0
            ? $"The mark {shown} has other formatting or another link than the character before it, so the two are not joined into one character, and the font {face.Name} draws the mark beside the letter and not on it, first {where}. Give a letter and its marks the same formatting and link."
            : $"The font {face.Name} has no character that is '{char.ConvertFromUtf32(letter)}' and the mark {shown} in one, and draws the mark beside the letter and not on it, first {where}. Use a font that has the character, or one that places its marks on the letter before them; {nameof(PdfFontFace)}.{nameof(PdfFontFace.CanDisplay)} tells beforehand whether a font has every character of a text.");
    }

    /// <summary>The message for a character a face lacks, first drawn on a page; 0 for a page that is not in the document.</summary>
    internal static string MissingCharacterMessage(PdfFontFace face, int codePoint, int pageNumber, PdfFontFace[]? others = null)
    {
        bool standard = face is Fonts.StandardFontFace;
        var category = CharUnicodeInfo.GetUnicodeCategory(codePoint);
        bool mark = category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
        string code = Say($"U+{codePoint:X4}"), character = char.ConvertFromUtf32(codePoint);
        // A mark is shown on a dotted circle, as Unicode shows one alone; what shows nothing is named by its code alone.
        string shown = mark ? $"'\U000025CC{character}' ({code})"
            : category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                ? code : $"'{character}' ({code})";
        bool inColor = face.HasOnlyInColor(codePoint);
        string nor = others?.Select(other => other.Name).ToArray() switch
        {
            null => "",
            [var one] => inColor ? $", and its fallback font {one} has no outline of it either" : $", and neither has its fallback font {one}",
            { } all when inColor => $", and none of its fallback fonts {string.Join(", ", all[..^1])} and {all[^1]} has an outline of it",
            { } all => $", and neither has any of its fallback fonts {string.Join(", ", all[..^1])} and {all[^1]}",
        };
        // A page taken out of the document has no number.
        string where = pageNumber > 0 ? Say($"It is first drawn on page {pageNumber}") : "It is first drawn on a page that is not in the document";
        string what = standard
            ? Say($"The standard font {face.Name} cannot show the character {shown}: the standard fonts have only the characters of Windows-1252{nor}. {where}, as '?'.")
            : Say($"The font {face.Name} {(inColor ? $"has the character {shown} only in color, which NuxPdf does not draw" : $"has no glyph for the character {shown}")}{nor}. {where}, as the font's box for a missing character, and a reader of the file gets no text for it.");
        if (!inColor && others?.FirstOrDefault(other => other.HasOnlyInColor(codePoint)) is { } colored)
        {
            what += $" {colored.Name} has the character only in color, which NuxPdf does not draw.";
            inColor = true;
        }
        string has = inColor ? "has the character as an outline" : "has the character";
        if (mark) what += " A mark is drawn as one character with the letter before it where the font has that character and the two have the same formatting and link.";
        if (codePoint is >= 0x80 and <= 0x9F)
            what += " A control character of U+0080 to U+009F is nearly always text read as ISO-8859-1 that was written in Windows-1252: U+0092 for \U00002019, for example.";
        const string Fallback = $"{nameof(PdfFontFamily)}.{nameof(PdfFontFamily.WithFallback)}, or {nameof(PdfFont)}.{nameof(PdfFont.WithFallback)} for text that is drawn";
        what += others is not null ? $" Add a font that {has} to the fallback fonts ({Fallback}); {nameof(PdfFontFace)}.{nameof(PdfFontFace.CanDisplay)} tells beforehand whether a font has every character of a text."
            : standard
            ? $" Use an embedded font that {has} (the built-in Arimo, Tinos and Cousine have Latin, Greek, Cyrillic and Vietnamese), or keep this one and add one as a fallback ({Fallback}); {nameof(PdfFontFace)}.{nameof(PdfFontFace.CanDisplay)} tells beforehand whether a font has every character of a text."
            : $" Use a font that {has}, or keep this one and add one that has it as a fallback ({Fallback}); {nameof(PdfFontFace)}.{nameof(PdfFontFace.CanDisplay)} tells beforehand whether a font has every character of a text.";
        // Said here, so that a font that has the character is not looked for in vain.
        if (IsNotJoined(codePoint)) what += " The letters of its script join, and NuxPdf does not join them in any font.";
        return what;
    }
}

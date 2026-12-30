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
    /// more that are written from right to left is listed too: one alone reads the same either way. Those the face
    /// lacks do not count, as nothing of them is there to be read: the message for a missing character says it of them.
    /// A mark that is drawn beside its letter (<see cref="PdfFontFace.IsBeside"/>) is listed as well, also where the letter
    /// is in a text of its own before this one, but for the scripts that come out wrong in any font: these are listed by their name.
    /// </summary>
    internal void CheckCharacters(PdfPage page, PdfFont font, string text, bool continues = false)
    {
        var face = font.Face;
        if (face.HasAscii && System.Text.Ascii.IsValid(text)) return;
        if (Fonts.JoinedCharacters.HasMarks(text)) { CheckWithMarks(page, font, text, continues); return; }
        int rightToLeft = 0;
        foreach (var rune in text.EnumerateRunes())
            if (face.Missing(rune.Value) is int missing and >= 0) CharacterMissing(page, font, missing);
            else if (IsRightToLeft(rune.Value)) rightToLeft++;
        if (rightToLeft > 1) ReadsBackwards(page, face, text);
    }

    /// <summary>
    /// The same for a text with marks. It is apart because few texts have any: <see cref="CheckCharacters"/> stays small
    /// enough for the runtime to compile it into its caller, which makes it faster while a program starts.
    /// </summary>
    private void CheckWithMarks(PdfPage page, PdfFont font, string text, bool continues)
    {
        var face = font.Face;
        int before = continues ? 0 : -1, rightToLeft = 0, last = 0, letter = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            bool listed = rune.Value is >= 0x900 and <= 0x17FF && IsOfScriptNotDrawnRight(page, face, text, letter, last, rune.Value);
            last = rune.Value;
            // A mark above a letter goes by the letter, also where a vowel sign of Thai or Lao is beneath it.
            if (last is not ((>= 0xE38 and <= 0xE3A) or (>= 0xEB8 and <= 0xEBA) or 0xEBC)) letter = last;
            if (face.IsBeside(rune.Value, ref before)) { if (!listed) CharacterMissing(page, font, rune.Value, before); }
            else if (face.Missing(rune.Value) is int missing and >= 0) CharacterMissing(page, font, missing);
            else if (IsRightToLeft(rune.Value)) rightToLeft++;
        }
        if (rightToLeft > 1) ReadsBackwards(page, face, text);
    }

    private void CharacterMissing(PdfPage page, PdfFont font, int codePoint, int letter = -1)
    {
        var face = font.Face;
        // A mark beside its letter is a character that the font has.
        if (letter < 0) page.LacksCharacterOf ??= face.Name;
        var listed = _missingCharacters ??= new();
        if (listed.Count > MostMissingCharacters || !listed.Add((face is Fonts.StandardFontFace, face.Name, codePoint))) return;
        string message = listed.Count > MostMissingCharacters
            ? Say($"More than {MostMissingCharacters} characters are missing from the fonts of this document. The first {MostMissingCharacters} are listed, and the others are not.")
            : letter >= 0 ? MarkBesideMessage(face, codePoint, letter, NumberOf(page))
            : MissingCharacterMessage(face, codePoint, NumberOf(page), font.FallbackFaces());
        _log.Note(PdfWarningKind.MissingCharacter, message);
        _textWarningListed?.Invoke(PdfWarningKind.MissingCharacter, message);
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
        if (IsRightToLeft(codePoint)) what += " The character is of a script written from right to left, and NuxPdf draws it from left to right in any font, so a text of them reads backwards.";
        return what;
    }
}

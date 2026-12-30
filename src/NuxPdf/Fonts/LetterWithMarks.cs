namespace NuxPdf.Fonts;

/// <summary>
/// A letter and the marks after it as a font draws them: each glyph with the text it stands for and its place from the letter on, in units of the font size (NUXPDF-279).
/// </summary>
/// <param name="Glyphs">The glyphs, the letter first.</param>
/// <param name="AllPlaced">Whether every mark stands where the font wants it, or by its outline over or under the letter.</param>
internal sealed record LetterWithMarks(IReadOnlyList<LetterWithMarks.Glyph> Glyphs, bool AllPlaced)
{
    /// <param name="Number">Its number in the font.</param>
    /// <param name="Text">What it stands for.</param>
    /// <param name="X">How far its origin is from that of the letter.</param>
    /// <param name="Y">How far above the baseline.</param>
    /// <param name="Written">Its width as the file of a document gives it.</param>
    /// <param name="Face">Its font, where a text is drawn in several (<see cref="FontsInOrder"/>).</param>
    internal readonly record struct Glyph(int Number, string Text, double X, double Y, double Written, PdfFontFace? Face = null);

    /// <summary>The characters that fonts take a letter with marks apart into, besides those of the text: letters without their dot, and the parts of U+0E33 and U+0EB3.</summary>
    internal static readonly int[] Parts = ['i', 'j', 0x131, 0x237, 0xE4D, 0xE32, 0xECD, 0xEB2];

    /// <summary>
    /// The script of a letter as OpenType names it, or 0 for one that marks are not placed in: of the scripts that NuxPdf cannot put together yet, a mark in its place alone does not make a word right.
    /// </summary>
    internal static uint ScriptOf(int c) => c switch
    {
        <= 0x20 or 0xA0 or 0xAD => 0,
        < 0x370 or (>= 0x1D00 and <= 0x1EFF) or (>= 0x2C60 and <= 0x2C7F) or (>= 0xA720 and <= 0xA7FF) or (>= 0xAB30 and <= 0xAB6F) => 0x6C61746E,    // "latn"
        < 0x400 or (>= 0x1F00 and <= 0x1FFF) => 0x6772656B,                                 // "grek"
        < 0x530 or (>= 0x1C80 and <= 0x1C8F) or (>= 0xA640 and <= 0xA69F) => 0x6379726C,    // "cyrl"
        < 0x590 => 0x61726D6E,                                                              // "armn"
        >= 0xE00 and <= 0xE7F => 0x74686169,                                                // "thai"
        >= 0xE80 and <= 0xEFF => 0x6C616F20,                                                // "lao "
        (>= 0x10A0 and <= 0x10FF) or (>= 0x1C90 and <= 0x1CBF) or (>= 0x2D00 and <= 0x2D2F) => 0x67656F72,    // "geor"
        (>= 0x1200 and <= 0x139F) or (>= 0x2D80 and <= 0x2DDF) or (>= 0xAB00 and <= 0xAB2F) => 0x65746869,    // "ethi"
        // Signs, such as the dotted circle that a mark is shown on: of any script.
        >= 0x2010 and <= 0x2BFF and not (>= 0x2028 and <= 0x202F) and not (>= 0x205F and <= 0x206F) => 0x44464C54,
        _ => 0,
    };

    /// <summary>Whether a character is a mark that is placed at the letter before it: those of the scripts above, and U+0E33 and U+0EB3, which have one in them.</summary>
    internal static bool Takes(char c) => c is >= '\u0300' and <= '\u036F' or (>= '\u0483' and <= '\u0489') or '\u0E31' or (>= '\u0E33' and <= '\u0E3A') or (>= '\u0E47' and <= '\u0E4E')
        or '\u0EB1' or (>= '\u0EB3' and <= '\u0EBC') or (>= '\u0EC8' and <= '\u0ECE') or (>= '\u135D' and <= '\u135F') or (>= '\u1AB0' and <= '\u1AFF') or (>= '\u1DC0' and <= '\u1DFF')
        or (>= '\u20D0' and <= '\u20F0') or (>= '\u2DE0' and <= '\u2DFF') or (>= '\uA66F' and <= '\uA69F') or (>= '\uFE20' and <= '\uFE2F');

    /// <summary>Whether a Thai or Lao letter has a tall end, which a mark goes beside.</summary>
    internal static bool IsTall(int c) => c is 0xE1B or 0xE1D or 0xE1F or 0xE2C or 0xE9B or 0xE9D or 0xE9F;

    /// <summary>Where an accent goes that a font has no place for: 1 above the letter, -1 beneath it, 0 for one that goes elsewhere (of U+0300 to U+036F the combining classes 230 and 220, with the cedilla, the ogonek and the iota beneath a Greek letter).</summary>
    internal static int SideOf(int c) => c switch
    {
        0x315 or 0x31A or 0x31B => 0,
        >= 0x300 and <= 0x314 or (>= 0x33D and <= 0x344) or 0x346 or (>= 0x34A and <= 0x34C) or (>= 0x350 and <= 0x352) or 0x357 or 0x35B or (>= 0x363 and <= 0x36F) => 1,
        (>= 0x316 and <= 0x319) or (>= 0x31C and <= 0x320) or (>= 0x323 and <= 0x326) or (>= 0x329 and <= 0x333) or (>= 0x339 and <= 0x33C) or (>= 0x347 and <= 0x349)
            or 0x327 or 0x328 or 0x345 or 0x34D or 0x34E or (>= 0x353 and <= 0x356) or 0x359 or 0x35A => -1,
        _ => 0,
    };

    /// <summary>Whether the character at a place of a text is in one of these letters, and all marks of the letter have their place.</summary>
    internal static bool ArePlacedAt(List<(int From, int To, LetterWithMarks It)>? letters, int at)
    {
        if (letters is null) return false;
        int low = 0, high = letters.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (at < letters[middle].From) high = middle - 1;
            else if (at >= letters[middle].To) low = middle + 1;
            else return letters[middle].It.AllPlaced;
        }
        return false;
    }

    /// <summary>The letters with marks of a text that a face draws so, each with where it is; null where there are none.</summary>
    internal static List<(int From, int To, LetterWithMarks It)>? In(string text, PdfFontFace face)
    {
        List<(int From, int To, LetterWithMarks It)>? all = null;
        for (int at = 0; at < text.Length;)
        {
            if (!Takes(text[at])) { at++; continue; }
            int from = at - 1, to = at + 1;
            while (to < text.Length && Takes(text[to])) to++;
            if (from > 0 && char.IsLowSurrogate(text[from]) && char.IsHighSurrogate(text[from - 1])) from--;
            if (from >= 0 && to - at <= JoinedCharacters.MostMarks && ScriptOf(text[from]) != 0 && face.WithMarks(text[from..to]) is { } it) (all ??= []).Add((from, to, it));
            at = to;
        }
        return all;
    }
}

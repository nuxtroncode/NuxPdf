using System.Globalization;
using System.Text;

namespace NuxPdf.Fonts;

/// <summary>
/// Divides a text among the font it is given and the fonts for the characters that one lacks
/// (<see cref="PdfFontFamily.WithFallback"/>). Only text of a font that has such others comes here.
/// </summary>
internal static class FontRuns
{
    /// <summary>
    /// Says for each character of a text which font it is drawn in: 0 for the font asked for, 1 for the first of the others.
    /// </summary>
    /// <remarks>
    /// A character with all that belongs to it, an extended grapheme cluster, goes as a whole to the first font that has all of it: a
    /// letter with its marks, an emoji with its color of skin, a flag. Where none has, the parts of a
    /// joined emoji go each to the first font that has it, and anything else to the font asked for. Then a space or a
    /// punctuation mark between two characters of one of the others goes to that font too, where that has it, and
    /// so does a bracket whose partner is in it.
    /// </remarks>
    /// <param name="text">The text, which ends where a line certainly does.</param>
    /// <param name="fonts">How many fonts there are, with the one asked for.</param>
    /// <param name="face">The face of a font for the character at a place of the text: bold text has another than what is beside it.</param>
    public static int[] Divide(string text, int fonts, Func<int, int, PdfFontFace> face)
    {
        var taken = new int[text.Length];
        List<int>? open = null;     // where the opening brackets are whose partner has not come yet
        List<(int Open, int Close)>? pairs = null;
        int last = 0, waiting = 0;  // the font of the last character that is no space or mark, and where those after it start
        for (int at = 0, length; at < text.Length; at += length)
        {
            length = StringInfo.GetNextTextElementLength(text.AsSpan(at));
            string unit = text.Substring(at, length);
            int font = FirstWith(unit, at, fonts, face);
            if (font < 0 && unit.IndexOf('\u200D') is >= 0 and var joiner)
            {
                // What the joiners hold together, no font has. Its parts are then taken as if they stood apart.
                length = joiner + 1;
                unit = unit[..length];
                font = FirstWith(unit, at, fonts, face);
            }
            font = Math.Max(font, 0);
            Array.Fill(taken, font, at, length);
            if (length == 1 && char.GetUnicodeCategory(text[at]) is var category and (UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation))
            {
                if (category == UnicodeCategory.OpenPunctuation) (open ??= new()).Add(at);
                else if (open is { Count: > 0 } && ArePartners(text[open[^1]], text[at]))
                {
                    (pairs ??= new()).Add((open[^1], at));
                    open.RemoveAt(open.Count - 1);
                }
            }
            if (font == 0 && StandsBetween(unit, face(at, 0))) continue;
            if (font > 0 && font == last)
                for (int k = waiting, more; k < at; k += more)
                {
                    more = StringInfo.GetNextTextElementLength(text.AsSpan(k));
                    if (Shows(face(k, font), text.Substring(k, more))) Array.Fill(taken, font, k, more);
                }
            (last, waiting) = (font, at + length);
        }
        if (pairs is not null)
            foreach (var (one, other) in pairs)
            {
                if (taken[one] == 0 && taken[other] is > 0 and var its && face(one, its).Has(text[one])) taken[one] = its;
                else if (taken[other] == 0 && taken[one] is > 0 and var the && face(other, the).Has(text[other])) taken[other] = the;
            }
        return taken;
    }

    /// <summary>Where the characters that are drawn in one font with the one at <paramref name="from"/> end.</summary>
    public static int End(int[] taken, int from)
    {
        int next = taken.AsSpan(from).IndexOfAnyExcept(taken[from]);
        return next < 0 ? taken.Length : from + next;
    }

    // -1 where none has it.
    private static int FirstWith(string unit, int at, int fonts, Func<int, int, PdfFontFace> face)
    {
        for (int k = 0; k < fonts; k++) if (face(at, k).HasItself(unit)) return k;
        for (int k = 0; k < fonts; k++) if (face(at, k).CanDisplay(unit)) return k;
        // A mark that every font draws beside its letter: better so than as two boxes.
        if (unit.Length > 1)
            for (int k = 0; k < fonts; k++)
            {
                var its = face(at, k);
                bool all = true;
                foreach (var rune in its.Joined(unit).EnumerateRunes()) all &= its.Missing(rune.Value) < 0;
                if (all) return k;
            }
        return -1;
    }

    /// <summary>Whether a character has no script of its own: a space, a punctuation mark, or one that only steers the layout.</summary>
    private static bool StandsBetween(string unit, PdfFontFace face)
    {
        foreach (var rune in unit.EnumerateRunes())
            if (!Rune.IsPunctuation(rune) && !Rune.IsWhiteSpace(rune) && face.Printable(rune.Value) >= 0) return false;
        return true;
    }

    // At a soft hyphen the line may end with a hyphen, which is drawn in the font of the soft hyphen.
    private static bool Shows(PdfFontFace face, string unit) => face.CanDisplay(unit) && (unit != "\u00AD" || face.Has('-'));

    /// <summary>Whether two brackets belong together: "(" and ")", or those of East Asian writing. A pair has numbers that differ by 1 or 2.</summary>
    private static bool ArePartners(char open, char close) => close - open is 1 or 2;
}

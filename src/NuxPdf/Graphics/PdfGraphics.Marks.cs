using System.Text;
using NuxPdf.Fonts;
using NuxPdf.Objects;

namespace NuxPdf;

// Glyphs that each have a place of their own: letters with marks (NUXPDF-279), and text from right to left (NUXPDF-248).
public sealed partial class PdfGraphics
{
    /// <summary>One glyph of a line: the character it is drawn for, or the glyph itself, and where its origin is from the start of the line on and above the baseline, in points.</summary>
    /// <param name="Character">The character, where there is no <paramref name="Glyph"/>.</param>
    /// <param name="Glyph">The glyph of a letter with marks.</param>
    /// <param name="X">From the start of the line.</param>
    /// <param name="Y">Above the baseline.</param>
    /// <param name="Actual">For the first glyph of a letter with marks: the text of it.</param>
    /// <param name="End">For the last glyph of such a text: where the letter ends.</param>
    internal readonly record struct Placed(int Character, LetterWithMarks.Glyph? Glyph, double X, double Y, string? Actual = null, double? End = null);

    /// <summary>
    /// Draws a text as <see cref="DrawSpacedString"/> does, where it has letters whose marks the font has a place for. Gives false, and draws nothing, where it has none.
    /// </summary>
    private bool DrawWithMarks(string text, PdfFont font, PdfColor color, double x, double y, double spaceExtra, int from, bool spaceAdded, FontBinding binding, string name, bool isSaid)
    {
        if (WithMarks(text, font.Face, font.Size, font.LetterSpacing, spaceExtra, from, spaceAdded, isSaid) is not { } glyphs) return false;
        Write(glyphs, font, color, x, y, binding, name, wordByWord: false);
        return true;
    }

    /// <summary>The glyphs of a text from left to right, each in its place, or null where the font has no place for any of its marks.</summary>
    private static List<Placed>? WithMarks(string text, PdfFontFace face, double size, double letterSpacing, double spaceExtra, int from, bool spaceAdded, bool isSaid)
    {
        var letters = LetterWithMarks.In(text, face);
        if (letters is null && !text.Any(c => face.TakesNoRoom(c))) return null;
        var glyphs = new List<Placed>(text.Length);
        double pen = 0;
        int previous = -1, index = 0, next = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            int at = index, c = face.Printable(rune.Value);
            index += rune.Utf16SequenceLength;
            if (letters is not null && next < letters.Count && at >= letters[next].To) next++;
            bool within = letters is not null && next < letters.Count && at >= letters[next].From;
            if (c < 0) continue;
            if (previous >= 0) pen += face.GetKerning(previous, c) * size;
            if (!within) glyphs.Add(new(c, null, pen, 0));
            else if (at == letters![next].From)
            {
                var (first, end, it) = letters[next];
                string its = text[first..end];
                // Programs that take out the text go by where glyphs are, and put a mark that was moved behind the next letter: so they are told what the letter is.
                bool say = !isSaid && (it.Glyphs.Count > 1 || it.Glyphs[0].Text != its);
                for (int i = 0; i < it.Glyphs.Count; i++)
                    glyphs.Add(new(0, it.Glyphs[i], pen + it.Glyphs[i].X * size, it.Glyphs[i].Y * size, say && i == 0 ? its : null, say && i == it.Glyphs.Count - 1 ? pen + face.GetAdvance(c) * size : null));
            }
            pen += face.GetAdvance(c) * size + letterSpacing;
            if (c == ' ' && at >= from && !(spaceAdded && at == text.Length - 1)) pen += spaceExtra;
            previous = c;
        }
        return glyphs.Count == 0 ? null : glyphs;
    }

    /// <summary>
    /// The glyphs of a line in a form field (NUXPDF-283), which can run both ways, in the order they are seen in from the left; null where the font has no place for any of its marks.
    /// </summary>
    internal static List<Placed>? PlacedOfLine(string line, PdfFontFace face, double size, int direction)
    {
        if (!Bidi.Needs(line)) return WithMarks(line, face, size, 0, 0, 0, spaceAdded: false, isSaid: false);
        var parts = PartsOf(line, direction);
        var seen = new List<Placed>(line.Length);
        double left = 0;
        foreach (int k in Bidi.Order(parts.ConvertAll(static part => part.Level).ToArray()))
        {
            string part = line[parts[k].From..parts[k].To];
            double wide = new PdfFont(face, size).MeasureWidth(part), at = left;
            var its = parts[k].Level % 2 == 1 ? FromRight(part, face, size, 0, wide, 0, 0, spaceAdded: false)
                : WithMarks(part, face, size, 0, 0, 0, spaceAdded: false, isSaid: false) ?? OneByOne(part);
            seen.AddRange(its.Select(one => one with { X = one.X + at, End = one.End + at }));
            left += wide;
        }
        return seen.Count == 0 ? null : seen;

        List<Placed> OneByOne(string part)
        {
            var all = new List<Placed>(part.Length);
            double pen = 0;
            foreach (var rune in part.EnumerateRunes())
                if (face.Printable(rune.Value) is >= 0 and var c) { all.Add(new(c, null, pen, 0)); pen += face.GetAdvance(c) * size; }
            return all;
        }
    }

    /// <summary>Writes glyphs, given from the left, into the content as one text object.</summary>
    private void Write(List<Placed> seen, PdfFont font, PdfColor color, double x, double y, FontBinding binding, string name, bool wordByWord, double letterSpacing = 0)
    {
        _sb.Append("BT ").Append(PdfName.Token(name)).Append(' ');
        Num(font.Size);
        _sb.Append(font.SyntheticItalic ? "Tf 1 0 0.2126 -1 " : "Tf 1 0 0 -1 ");
        Num(x + seen[0].X); Num(y); _sb.Append("Tm ");
        if (font.SyntheticBold) Bolder(font, color);
        if (letterSpacing != 0) { Num(letterSpacing); _sb.Append("Tc "); }
        try { WriteGlyphs(_sb, seen, font.Face, font.Size, binding, wordByWord, letterSpacing); }
        catch (ArgumentOutOfRangeException)
        {
            // As in Checked: nothing of the call stays.
            (_sb.Length, _changed) = (_mark, _changedAtMark);
            throw;
        }
        if (letterSpacing != 0) _sb.Append(" 0 Tc");
        Op(font.SyntheticBold ? " 0 Tr ET" : " ET");
    }

    /// <summary>Writes glyphs from the place of the first one on: what stands in a text object behind its font and its place. The letter spacing is what is set there (Tc); not with glyphs that have an <see cref="Placed.End"/>, which set their own.</summary>
    internal static void WriteGlyphs(StringBuilder sb, List<Placed> seen, PdfFontFace face, double size, FontBinding binding, bool wordByWord, double letterSpacing = 0)
    {
        double reader = seen[0].X, rise = 0;      // where the program that shows the page is
        bool open = false, hex = false, ends = false;
        var one = new StringBuilder();
        foreach (var (c, glyph, at, up, actual, end) in seen)
        {
            if (actual is not null)
            {
                if (open) sb.Append("] TJ ");
                open = hex = false;
                AppendActualText(sb.Append("/Span <<"), actual).Append(">> BDC ");
            }
            if (Math.Abs(up - rise) > 0.0005 * size)
            {
                if (open) sb.Append("] TJ ");
                open = hex = ends = false;
                Num(sb, up); sb.Append("Ts ");
                rise = up;
            }
            one.Clear();
            if (glyph is { } its) binding.Encode(its, one);
            else binding.Encode(c < 0x10000 ? ((char)c).ToString() : char.ConvertFromUtf32(c), one, kerning: false);
            // Another font, where a value is drawn in several: its name stands before the text (DrawnInOrder).
            if (one[0] == '/')
            {
                int named = one.ToString().IndexOf(DrawnInOrder.ChangesFont, StringComparison.Ordinal) + DrawnInOrder.ChangesFont.Length;
                sb.Append(open ? "] TJ " : "").Append(one, 0, named);
                one.Remove(0, named);
                open = hex = ends = false;
            }
            if (!open) { sb.Append('['); open = true; }
            double back = Math.Round((reader - at) * 1000 / size);
            if (double.IsFinite(back) && back != 0) { sb.Append(hex ? " " : ""); Num(sb, back); reader -= back * size / 1000; hex = false; }
            // A word a string: such a string may begin or end with a space, and has none within (ISO 32000-1, 14.8.2.3.3).
            if (ends) { sb.Append("] TJ ["); hex = ends = false; }
            // The width of the last glyph is taken for the end of the text that stands for a letter with marks, and a mark has none: programs would see a space there.
            double wide = (glyph?.Written ?? face.WrittenAdvance(c)) * size, more = end - at - wide ?? 0;
            if (more > 0.05 * size)
            {
                sb.Append("] TJ ");
                Num(sb, more); sb.Append("Tc [");
                hex = false;
            }
            else more = 0;
            // "<0011> Tj" or "(x) Tj"
            if (one[0] == '<' && hex) { sb.Length--; sb.Append(one, 1, one.Length - 4); }
            else sb.Append(one, 0, one.Length - 3);
            hex = one[0] == '<';
            reader += wide + more + letterSpacing;
            ends = wordByWord && c == ' ';
            if (end is not null)
            {
                sb.Append(more > 0 ? "] TJ 0 Tc EMC " : "] TJ EMC ");
                open = hex = false;
            }
        }
        if (open) sb.Append("] TJ");
        if (rise != 0) sb.Append(" 0 Ts");
    }
}

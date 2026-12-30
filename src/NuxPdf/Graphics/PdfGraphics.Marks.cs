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
    private readonly record struct Placed(int Character, LetterWithMarks.Glyph? Glyph, double X, double Y, string? Actual = null, double? End = null);

    /// <summary>
    /// Draws a text as <see cref="DrawSpacedString"/> does, where it has letters whose marks the font has a place for. Gives false, and draws nothing, where it has none.
    /// </summary>
    private bool DrawWithMarks(string text, PdfFont font, PdfColor color, double x, double y, double spaceExtra, int from, bool spaceAdded, FontBinding binding, string name, bool isSaid)
    {
        var face = font.Face;
        var letters = LetterWithMarks.In(text, face);
        if (letters is null && !text.Any(c => face.TakesNoRoom(c))) return false;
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
            if (previous >= 0) pen += face.GetKerning(previous, c) * font.Size;
            if (!within) glyphs.Add(new(c, null, pen, 0));
            else if (at == letters![next].From)
            {
                var (first, end, it) = letters[next];
                string its = text[first..end];
                // Programs that take out the text go by where glyphs are, and put a mark that was moved behind the next letter: so they are told what the letter is.
                bool say = !isSaid && (it.Glyphs.Count > 1 || it.Glyphs[0].Text != its);
                for (int i = 0; i < it.Glyphs.Count; i++)
                    glyphs.Add(new(0, it.Glyphs[i], pen + it.Glyphs[i].X * font.Size, it.Glyphs[i].Y * font.Size, say && i == 0 ? its : null, say && i == it.Glyphs.Count - 1 ? pen + face.GetAdvance(c) * font.Size : null));
            }
            pen += face.GetAdvance(c) * font.Size + font.LetterSpacing;
            if (c == ' ' && at >= from && !(spaceAdded && at == text.Length - 1)) pen += spaceExtra;
            previous = c;
        }
        if (glyphs.Count == 0) return false;
        Write(glyphs, font, color, x, y, binding, name, wordByWord: false);
        return true;
    }

    /// <summary>Writes glyphs, given from the left, into the content as one text object.</summary>
    private void Write(List<Placed> seen, PdfFont font, PdfColor color, double x, double y, FontBinding binding, string name, bool wordByWord)
    {
        _sb.Append("BT ").Append(PdfName.Token(name)).Append(' ');
        Num(font.Size);
        _sb.Append(font.SyntheticItalic ? "Tf 1 0 0.2126 -1 " : "Tf 1 0 0 -1 ");
        Num(x + seen[0].X); Num(y); _sb.Append("Tm ");
        if (font.SyntheticBold) Bolder(font, color);
        double reader = seen[0].X, rise = 0;      // where the program that shows the page is
        bool open = false, hex = false, ends = false;
        var one = new StringBuilder();
        foreach (var (c, glyph, at, up, actual, end) in seen)
        {
            if (actual is not null)
            {
                if (open) _sb.Append("] TJ ");
                open = hex = false;
                AppendActualText(_sb.Append("/Span <<"), actual).Append(">> BDC ");
            }
            if (Math.Abs(up - rise) > 0.0005 * font.Size)
            {
                if (open) _sb.Append("] TJ ");
                open = hex = ends = false;
                Num(up); _sb.Append("Ts ");
                rise = up;
            }
            if (!open) { _sb.Append('['); open = true; }
            double back = Math.Round((reader - at) * 1000 / font.Size);
            if (double.IsFinite(back) && back != 0) { _sb.Append(hex ? " " : ""); Num(back); reader -= back * font.Size / 1000; hex = false; }
            // A word a string: such a string may begin or end with a space, and has none within (ISO 32000-1, 14.8.2.3.3).
            if (ends) { _sb.Append("] TJ ["); hex = ends = false; }
            // The width of the last glyph is taken for the end of the text that stands for a letter with marks, and a mark has none: programs would see a space there.
            double wide = (glyph?.Written ?? font.Face.WrittenAdvance(c)) * font.Size, more = end - at - wide ?? 0;
            if (more > 0.05 * font.Size)
            {
                _sb.Append("] TJ ");
                Num(more); _sb.Append("Tc [");
                hex = false;
            }
            else more = 0;
            one.Clear();
            if (glyph is { } its) binding.Encode(its, one);
            else binding.Encode(c < 0x10000 ? ((char)c).ToString() : char.ConvertFromUtf32(c), one, kerning: false);
            // "<0011> Tj" or "(x) Tj"
            if (one[0] == '<' && hex) { _sb.Length--; _sb.Append(one, 1, one.Length - 4); }
            else _sb.Append(one, 0, one.Length - 3);
            hex = one[0] == '<';
            reader += wide + more;
            ends = wordByWord && c == ' ';
            if (end is not null)
            {
                _sb.Append(more > 0 ? "] TJ 0 Tc EMC " : "] TJ EMC ");
                open = hex = false;
            }
        }
        if (open) _sb.Append("] TJ");
        if (rise != 0) _sb.Append(" 0 Ts");
        Op(font.SyntheticBold ? " 0 Tr ET" : " ET");
    }
}

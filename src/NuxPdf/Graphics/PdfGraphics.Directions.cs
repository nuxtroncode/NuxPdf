using System.Text;
using NuxPdf.Fonts;

namespace NuxPdf;

// Text that runs from right to left, wholly or in part (NUXPDF-248).
public sealed partial class PdfGraphics
{
    /// <summary>Where the next part of a line begins in the content. It has its own marked content, so that it can be put elsewhere.</summary>
    internal int StartPart()
    {
        CloseTag();
        return _sb.Length;
    }

    /// <summary>Puts the parts of a line, which follow one another from here to the end of the content, in the order they are seen in from the left.</summary>
    internal void PutInOrder(List<(int At, double Left)> parts)
    {
        int end = StartPart(), start = parts[0].At;
        string all = _sb.ToString(start, end - start);
        _sb.Length = start;
        foreach (int k in Enumerable.Range(0, parts.Count).OrderBy(k => parts[k].Left))
            _sb.Append(all, parts[k].At - start, (k + 1 < parts.Count ? parts[k + 1].At : end) - parts[k].At);
    }

    /// <summary>
    /// The direction of a text that nothing says one for: from right to left where more of its letters run that way, and 0, from left to right, otherwise.
    /// </summary>
    internal static int DirectionOf(string text) => Bidi.Letters(text) is var (right, left) && right > left ? 1 : 0;

    /// <summary>The parts of one line of text that each run in one direction, in the order they are read in.</summary>
    internal static List<(int From, int To, byte Level)> PartsOf(string text, int direction)
    {
        var levels = Bidi.Levels(text, direction);
        Bidi.AtLineEnd(levels, i => char.IsLowSurrogate(text[i]) ? Bidi.Kind.ON : Bidi.Of(text[i]), direction);
        var parts = new List<(int From, int To, byte Level)>();
        for (int i = 0; i < text.Length; i++)
        {
            byte level = levels[i] == Bidi.None ? parts.Count > 0 ? parts[^1].Level : (byte)direction : levels[i];
            if (parts.Count > 0 && parts[^1].Level == level) parts[^1] = (parts[^1].From, i + 1, level);
            else parts.Add((i, i + 1, level));
        }
        return parts;
    }

    /// <summary>Draws one line of text with the parts of it in the order they are read in. (x, y) is the left end of the baseline whatever the direction.</summary>
    internal void DrawInOrder(string text, PdfFont font, PdfColor color, double x, double y, int direction)
    {
        text = PdfFontFace.LineEndsAsOne(text).Replace('\t', ' ');
        var parts = PartsOf(text, direction);
        using var turn = Begin();
        AsOne(() =>
        {
            var widths = parts.ConvertAll(part => font.MeasureWidth(text[part.From..part.To]));
            var at = new double[parts.Count];
            foreach (int k in Bidi.Order(parts.ConvertAll(static part => part.Level).ToArray())) (at[k], x) = (x, x + widths[k]);
            // What the font lacks is listed in the order the text is read in.
            if (font.Fallback is null) _page.Document.CheckCharacters(_page, font, font.Face.Joined(text));
            // From the left: this content has no tags that say another order.
            foreach (int k in Enumerable.Range(0, parts.Count).OrderBy(k => at[k]))
            {
                string part = text[parts[k].From..parts[k].To];
                bool right = parts[k].Level % 2 == 1;
                if (font.Fallback is null || font.Face.CanDisplay(part)) One(font, font.Face.Joined(part), at[k], widths[k], right);
                else
                {
                    double from = right ? at[k] + widths[k] : at[k];
                    foreach (var (words, its) in font.Parts(part))
                    {
                        double wide = its.MeasureWidth(words);
                        One(its, its.Face.Joined(words), right ? from - wide : from, wide, right);
                        from += right ? -wide : wide;
                    }
                }
            }
            return 0;
        });

        void One(PdfFont its, string part, double left, double wide, bool right)
        {
            if (right) DrawRightToLeft(part, its, color, left, y, wide, 0, 0);
            else DrawSpacedString(part, its, color, left, y, 0, 0);
        }
    }

    /// <summary>
    /// Draws text that runs from right to left as a whole, given in the order it is read in, in one font. It takes <paramref name="width"/> points from
    /// <paramref name="x"/> on, as <see cref="PdfFont.MeasureWidth"/> says, with what its spaces from the character at <paramref name="from"/> on are wider by.
    /// </summary>
    internal void DrawRightToLeft(string text, PdfFont font, PdfColor color, double x, double y, double width, double spaceExtra, int from, bool spaceAdded = false)
    {
        using var turn = Begin();
        Checked(x); Checked(y); Checked(font.Size);
        if (text.Length == 0) return;
        _page.Document.CheckCharacters(_page, font, text);
        _page.Document.LooksReversed(_page, text);
        _page.LongestText = Math.Max(_page.LongestText, text.Length);
        var face = font.Face;
        var (binding, name) = _page.Document.BindFont(_page, face);

        // Each character with its place, from the right end on: where its glyph begins, seen from x.
        var glyphs = new List<(int Character, double X, double Y)>(text.Length);
        double pen = width;
        int previous = -1, letter = -1, index = 0;   // the letter: which glyph it is
        foreach (var rune in text.EnumerateRunes())
        {
            int at = index;
            index += rune.Utf16SequenceLength;
            int c = face.Printable(rune.Value);
            if (c < 0) continue;
            if (letter >= 0 && Layout.LineBreaks.IsMark(rune)) { glyphs.Add((c, glyphs[letter].X, 0)); previous = c; continue; }
            PlaceMarks();
            if (previous >= 0) pen -= face.GetKerning(previous, c) * font.Size;
            pen -= face.GetAdvance(c) * font.Size + font.LetterSpacing;
            if (c == ' ' && at >= from) pen -= spaceExtra;
            int mirrored = Bidi.Mirror(c);
            glyphs.Add((mirrored != c && face.Has(mirrored) ? mirrored : c, pen, 0));
            (previous, letter) = (c, c == ' ' ? -1 : glyphs.Count - 1);
        }
        PlaceMarks();
        // For those who read by the tags: it takes no room in the layout, and lies on the last letter, so that nothing is outside the line.
        if (spaceAdded) glyphs.Add((' ', pen, 0));
        if (glyphs.Count == 0) return;

        Fill(color);
        // The glyphs are in the content in the order they are seen in, which those who take the text out of a page expect, and the file says so (ISO 32000-1,
        // 14.8.2.3.3). With /ActualText beside them such programs turn the text twice. A mark comes after its letter.
        _sb.Append("/ReversedChars BMC\n");
        var seen = new List<(int Character, double X, double Y)>(glyphs.Count);
        for (int to = glyphs.Count; to > 0;)
        {
            int start = to - 1;
            while (start > 0 && Layout.LineBreaks.IsMark(new Rune(glyphs[start].Character))) start--;
            seen.AddRange(glyphs.GetRange(start, to - start));
            to = start;
        }
        _sb.Append("BT ").Append(Objects.PdfName.Token(name)).Append(' ');
        Num(font.Size);
        _sb.Append(font.SyntheticItalic ? "Tf 1 0 0.2126 -1 " : "Tf 1 0 0 -1 ");
        Num(x + seen[0].X); Num(y); _sb.Append("Tm ");
        if (font.SyntheticBold) Bolder(font, color);
        double reader = seen[0].X, rise = 0;      // where the program that shows the page is
        bool open = false, hex = false, ends = false;
        var one = new StringBuilder();
        foreach (var (c, at, up) in seen)
        {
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
            one.Clear();
            binding.Encode(c < 0x10000 ? ((char)c).ToString() : char.ConvertFromUtf32(c), one, kerning: false);
            // "<0011> Tj" or "(x) Tj"
            if (one[0] == '<' && hex) { _sb.Length--; _sb.Append(one, 1, one.Length - 4); }
            else _sb.Append(one, 0, one.Length - 3);
            hex = one[0] == '<';
            reader += face.WrittenAdvance(c) * font.Size;
            ends = c == ' ';
        }
        _sb.Append("] TJ");
        if (rise != 0) _sb.Append(" 0 Ts");
        Op(font.SyntheticBold ? " 0 Tr ET" : " ET");
        Op("EMC");
        Drawn();

        // The marks after a letter go where the font wants them. Where it has a glyph for the letter with one of them, that is drawn: the dot of "\u05E9\u05C1" is part of it.
        void PlaceMarks()
        {
            if (letter < 0 || letter == glyphs.Count - 1) return;
            var (its, left, _) = glyphs[letter];
            var marks = Enumerable.Range(letter + 1, glyphs.Count - letter - 1).OrderBy(k => MarkPlaces.Rank(glyphs[k].Character)).ToList();
            for (int k = 0; k < marks.Count;)
                if (MarkPlaces.Join(its, glyphs[marks[k]].Character) is > 0 and var both && face.Has(both)) { its = both; glyphs[marks[k]] = (-1, 0, 0); marks.RemoveAt(k); }
                else k++;
            glyphs[letter] = (its, left, 0);
            if (marks.Count > 0 && face.PlacesOfMarks([its, .. marks.Select(k => glyphs[k].Character)]) is { } places)
                for (int k = 0; k < marks.Count; k++) glyphs[marks[k]] = (glyphs[marks[k]].Character, left + places[k + 1].X * font.Size, places[k + 1].Y * font.Size);
            for (int k = glyphs.Count - 1; k > letter; k--) if (glyphs[k].Character < 0) glyphs.RemoveAt(k);
        }
    }
}

using System.Text;
using System.Text.RegularExpressions;

/// <summary>A picture of a page in greys, from Poppler's pdftoppm.</summary>
sealed class Picture
{
    const int Dpi = 200;
    readonly byte[] _grey;
    readonly int _start, _width, _height;

    Picture(byte[] file)
    {
        // "P5", the width, the height and 255, then a byte for each point.
        var head = Regex.Match(Encoding.Latin1.GetString(file, 0, 40), @"^P5\s+(\d+)\s+(\d+)\s+255\s");
        if (!head.Success) throw new CannotCheck("pdftoppm made no picture that can be read");
        (_grey, _start, _width, _height) = (file, head.Length, int.Parse(head.Groups[1].Value), int.Parse(head.Groups[2].Value));
    }

    public static List<Picture> Of(string path)
    {
        string folder = Directory.CreateTempSubdirectory("agent-trial-").FullName;
        try
        {
            Tool.Run("pdftoppm", "-gray", "-r", $"{Dpi}", path, Path.Combine(folder, "page"));
            return [.. Directory.GetFiles(folder).OrderBy(name => name.Length).ThenBy(name => name, StringComparer.Ordinal).Select(name => new Picture(File.ReadAllBytes(name)))];
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>
    /// Where a part of the page, in points from its top left corner, has something else than its background:
    /// the first and the last place from left to right, or null when it is of one color.
    /// </summary>
    public (double Left, double Right)? Ink(double left, double top, double right, double bottom, double backgroundTop, double backgroundBottom)
    {
        static int Point(double at, int most) => Math.Clamp((int)Math.Round(at * Dpi / 72), 0, most - 1);
        var (x1, x2, y1, y2) = (Point(left, _width), Point(right, _width), Point(top, _height), Point(bottom, _height));
        var counts = new int[256];
        for (int y = Point(backgroundTop, _height); y <= Point(backgroundBottom, _height); y++)
            for (int x = x1; x <= x2; x++) counts[_grey[_start + y * _width + x]]++;
        int background = Array.IndexOf(counts, counts.Max());
        int first = int.MaxValue, last = -1;
        for (int y = y1; y <= y2; y++)
            for (int x = x1; x <= x2; x++)
                if (Math.Abs(_grey[_start + y * _width + x] - background) > 20) (first, last) = (Math.Min(first, x), Math.Max(last, x));
        return last < 0 ? null : (first * 72.0 / Dpi, (last + 1) * 72.0 / Dpi);
    }
}

/// <summary>What the checks of the longer tasks share: finding text wherever its lines are broken, and faults no page should have.</summary>
static class Look
{
    /// <summary>A text without white space and without the marks that only say where a word may be divided.</summary>
    public static string Plain(string text) => Regex.Replace(text.Normalize(NormalizationForm.FormKC), @"[\s\u00AD\u200B\u2060]", "");

    /// <summary>
    /// Every place where a text stands, as one box around it. It may be broken into lines, and a word of it too, as
    /// in the cell of a table: other than <see cref="Page.Find"/> this goes by where the words are and not by their order in the file.
    /// </summary>
    public static List<Word> Locate(this Page page, string text, bool anyCase = false)
    {
        var how = anyCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var found = new List<Word>();
        foreach (var first in page.Words) if (From(first, Plain(text)) is { } box) found.Add(box with { Text = text });
        return found;

        Word? From(Word word, string rest)
        {
            string here = Plain(word.Text);
            if (here.Length == 0) return null;
            if (here.StartsWith(rest, how) && (here.Length == rest.Length || !char.IsLetterOrDigit(here[rest.Length]) || !char.IsLetterOrDigit(rest[^1]))
                // "2" does not stand in "2,5".
                && !(here.Length > rest.Length + 1 && char.IsDigit(rest[^1]) && char.IsDigit(here[rest.Length + 1]))) return word;
            string? left = rest.StartsWith(here, how) ? rest[here.Length..] : here.Length > 1 && here[^1] is '-' or '\u2010' && rest.StartsWith(here[..^1], how) ? rest[(here.Length - 1)..] : null;
            if (string.IsNullOrEmpty(left)) return null;
            double height = word.Bottom - word.Top;
            var beside = page.Words.Where(next => next.Left > word.Left && next.Left > word.Right - 1 && next.Left < word.Right + 2 * height && SameLine(word, next)).MinBy(next => next.Left);
            // On the next line only from the last word of a line to the first of one: no other word is close beside them.
            bool ends = beside is null || beside.Left > word.Right + height * 0.32;
            var beneath = page.Words.Where(next => ends && next.Top > word.Top + height / 2 && next.Top < word.Top + height * 2.2 && next.Left < word.Right
                && !page.Words.Any(other => other.Left < next.Left && other.Right > next.Left - height * 0.32 && SameLine(other, next)));
            foreach (var next in beneath.Prepend(beside))
                if (next is not null && From(next, left) is { } more)
                    return new Word("", Math.Min(word.Left, more.Left), Math.Min(word.Top, more.Top), Math.Max(word.Right, more.Right), Math.Max(word.Bottom, more.Bottom));
            return null;
        }
    }

    static double Middle(Word word) => (word.Top + word.Bottom) / 2;

    public static bool SameLine(Word one, Word other) => Math.Abs(Middle(one) - Middle(other)) < Math.Min(one.Bottom - one.Top, other.Bottom - other.Top) / 2;

    /// <summary>The first place of a text that is in the row of this box, whatever its line there, and to the right of a place.</summary>
    public static Word? InRow(this Page page, Word row, string text, double after = double.NegativeInfinity) =>
        page.Locate(text).Where(box => Middle(box) > row.Top - 1 && Middle(box) < row.Bottom + 1 && box.Left > after - 1).MinBy(box => box.Left);

    /// <summary>The lines of a page, from top to bottom: what stands at one height, with one space between two words.</summary>
    public static List<Word> Lines(this Page page)
    {
        var lines = new List<List<Word>>();
        foreach (var word in page.Words.OrderBy(Middle))
            if (lines.LastOrDefault() is { } line && SameLine(line[0], word)) line.Add(word); else lines.Add([word]);
        return [.. lines.Select(line => new Word(string.Join(' ', line.OrderBy(word => word.Left).Select(word => word.Text)),
            line.Min(word => word.Left), line.Min(word => word.Top), line.Max(word => word.Right), line.Max(word => word.Bottom)))];
    }

    /// <summary>
    /// Text that is outside the page, too near to its edge for a printer, over other text or cut off. Each of these
    /// goes by letters and digits and by the middle of a line, so that close lines, a line through a word, dots
    /// between two columns and the empty part of a letter's box are no fault.
    /// </summary>
    public static void Faults(Pdf pdf, string path, Action<FormattableString> wrong, int firstPage = 1)
    {
        var pictures = Picture.Of(path);
        if (pictures.Count != pdf.Pages.Count) throw new CannotCheck($"pdftoppm painted {pictures.Count} of {pdf.Pages.Count} pages");
        for (int n = firstPage; n <= pdf.Pages.Count; n++)
        {
            var page = pdf.Pages[n - 1];
            var words = page.Words.Where(word => word.Text.Any(char.IsLetterOrDigit)).ToList();
            // Most printers leave 3 to 5 mm at the edges white.
            foreach (var word in words.Where(word => word.Left < 8 || word.Right > page.Width - 8 || Middle(word) < 8 || Middle(word) > page.Height - 8).Take(3))
                wrong($"page {n}: '{word.Text}' is too near to the edge of the page, or beyond it");
            int over = 0;
            for (int a = 0; a < words.Count; a++)
                for (int b = a + 1; b < words.Count; b++)
                    if (Over(words[a], words[b]) && over++ < 3) wrong($"page {n}: '{words[a].Text}' and '{words[b].Text}' are drawn over each other");
            int cut = 0;
            foreach (var word in words) if (Cut(word, pictures[n - 1]) && cut++ < 3) wrong($"page {n}: '{word.Text}' is cut off, or cannot be seen");
        }

        // pdftotext leaves out what is outside the page, and PDFBox does not.
        static int Letters(string text) => text.Count(char.IsLetterOrDigit);
        if (firstPage == 1 && Letters(pdf.PdfBoxText()) is var all && pdf.Pages.Sum(page => page.Words.Sum(word => Letters(word.Text))) is var shown && all > shown)
            wrong($"{all - shown} letters are outside the page");

        static bool Over(Word one, Word other)
        {
            double across = Math.Min(one.Right, other.Right) - Math.Max(one.Left, other.Left);
            double down = Math.Min(one.Bottom - Quarter(one), other.Bottom - Quarter(other)) - Math.Max(one.Top + Quarter(one), other.Top + Quarter(other));
            // The same word drawn twice at one place is a way to make it bold.
            return across > 1 && down > 0.5 && !(one.Text == other.Text && Math.Abs(one.Left - other.Left) < 1.5);
        }
        static double Quarter(Word word) => (word.Bottom - word.Top) / 4;
        static bool Cut(Word word, Picture picture)
        {
            double height = word.Bottom - word.Top;
            // Text that is turned has its foot at another side. One letter can have it too, so it is not judged by it.
            if (word.Text.Length > 2 && height > word.Right - word.Left) return false;
            // Every letter and digit reaches the line it stands on, a fifth to a quarter of the height above the bottom of the box.
            if (picture.Ink(word.Left, word.Bottom - 0.33 * height, word.Right, word.Bottom - 0.16 * height, word.Top, word.Bottom) is null) return true;
            var ink = picture.Ink(word.Left, word.Top, word.Right, word.Bottom, word.Top, word.Bottom);
            return ink is not { } seen || (char.IsLetterOrDigit(word.Text[^1]) && seen.Right < word.Right - 0.5 * height) || (char.IsLetterOrDigit(word.Text[0]) && seen.Left > word.Left + 0.5 * height);
        }
    }

    public static bool Near(double a, double b, double by = 1.5) => Math.Abs(a - b) <= by;
}

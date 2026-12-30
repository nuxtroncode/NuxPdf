using System.Text;

namespace NuxPdf;

/// <summary>The text of a page, as <see cref="PdfPage.ReadText"/> read it: its words and lines, with the place of each on the page.</summary>
public sealed class PdfPageText
{
    internal PdfPageText(List<PdfTextLine> lines, bool isScanned) => (Lines, IsScanned) = (lines.AsReadOnly(), isScanned);

    /// <summary>The lines of the page in the order in which they are read.</summary>
    public IReadOnlyList<PdfTextLine> Lines { get; }

    /// <summary>The whole text, a line end (<c>\n</c>) after each line but the last. Empty for a page without text. A word that the file says is divided at the end of a line is put together.</summary>
    public string Text => _text ??= Joined();
    private string? _text;

    /// <summary>True when the page has no text and pictures cover at least half of it, as on a scanned page: its words are in the picture, and NuxPdf does not read pictures.</summary>
    public bool IsScanned { get; }

    private string Joined()
    {
        var text = new StringBuilder();
        for (int i = 0; i < Lines.Count; i++)
        {
            var words = Lines[i].Words;
            for (int w = 0; w < words.Count; w++)
            {
                string word = words[w].Raw;
                bool divided = word.Length > 1 && word[^1] == '\u00AD' && w == words.Count - 1 && i + 1 < Lines.Count;
                text.Append(divided ? word.Replace("\u00AD", "") : words[w].Text);
                if (w < words.Count - 1) text.Append(' ');
                else if (!divided && i + 1 < Lines.Count) text.Append('\n');
            }
        }
        return text.ToString();
    }

    /// <summary>Every place where the page has a text. Any white space in it stands for any other, line ends included, and a word that is divided at the end of a line is found whole.</summary>
    /// <param name="text">What is looked for. It may be a part of a word or several words.</param>
    /// <param name="matchCase">Whether capital letters are told from small ones. They are not unless it is true.</param>
    /// <exception cref="ArgumentException">The text is empty or white space.</exception>
    public IReadOnlyList<PdfFoundText> Find(string text, bool matchCase = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        string wanted = string.Join(' ', Reading.PageLines.Composed(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Replace("\u00AD", "");
        if (wanted.Length == 0) return [];
        var known = new HashSet<(int, int, int)>();
        var at = new List<((int, int, int) Place, PdfFoundText Found)>();
        // With the hyphen at the end of a line as part of the word, and without it.
        foreach (bool without in new[] { true, false })
        {
            var all = new StringBuilder();
            var places = new List<(int Line, int Word, int Char)>();
            for (int l = 0; l < Lines.Count; l++)
                for (int w = 0; w < Lines[l].Words.Count; w++)
                {
                    string word = Lines[l].Words[w].Raw;
                    bool last = w == Lines[l].Words.Count - 1, hyphen = last && word.Length > 1 && word[^1] is '-' or '\u00AD' or '\u2010' && char.IsLetterOrDigit(word[^2]);
                    for (int c = 0; c < word.Length; c++)
                    {
                        // At the end of a word the page shows a hyphen, and within one nothing.
                        if (c < word.Length - 1 ? word[c] == '\u00AD' : hyphen && without) continue;
                        all.Append(word[c] == '\u00AD' ? '-' : word[c]);
                        places.Add((l, w, c));
                    }
                    if (hyphen) continue;
                    all.Append(' ');
                    places.Add((l, w, -1));
                }
            string whole = all.ToString();
            for (int i = 0; (i = whole.IndexOf(wanted, i, matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)) >= 0; i += wanted.Length)
            {
                if (!known.Add(places[i])) continue;
                var areas = new List<PdfRect>();
                int line = -1;
                for (int k = i; k < i + wanted.Length; k++)
                {
                    var (l, w, c) = places[k];
                    if (c < 0) continue;
                    var area = Lines[l].Words[w].AreaOf(c);
                    if (l == line) areas[^1] = Reading.PageLines.Around(areas[^1], area); else areas.Add(area);
                    line = l;
                }
                at.Add((places[i], new PdfFoundText(whole.Substring(i, wanted.Length), areas)));
            }
        }
        return at.OrderBy(one => one.Place).Select(one => one.Found).ToList().AsReadOnly();
    }

    /// <summary>The same as <see cref="Text"/>.</summary>
    public override string ToString() => Text;
}

/// <summary>A line of text on a page.</summary>
public sealed class PdfTextLine
{
    internal PdfTextLine(List<PdfWord> words) => (Words, Area) = (words.AsReadOnly(), words.Select(word => word.Area).Aggregate(Reading.PageLines.Around));

    /// <summary>The words of the line with one space between them.</summary>
    public string Text => string.Join(' ', Words.Select(word => word.Text));

    /// <summary>The rectangle around the line, in points from the top left corner of the page as it is shown.</summary>
    public PdfRect Area { get; }

    /// <summary>The words of the line in the order in which they are read.</summary>
    public IReadOnlyList<PdfWord> Words { get; }

    /// <summary>The same as <see cref="Text"/>.</summary>
    public override string ToString() => Text;
}

/// <summary>A word on a page: what stands between two spaces, with the punctuation at it.</summary>
public sealed class PdfWord
{
    private readonly int[] _starts;
    private readonly PdfRect[] _areas;
    internal PdfWord(string text, int[] starts, PdfRect[] areas) => (Raw, _starts, _areas, Area) = (Reading.PageLines.Composed(text), starts, areas, areas.Aggregate(Reading.PageLines.Around));

    internal string Raw { get; }

    /// <summary>The word. A character that the file shows without telling which one it is stands as U+FFFD (�).</summary>
    public string Text => Raw[^1] == '\u00AD' ? Raw[..^1].Replace("\u00AD", "") + "-" : Raw.Replace("\u00AD", "");

    /// <summary>The rectangle around the word, in points from the top left corner of the page as it is shown, as <see cref="PdfPage.Graphics"/> draws.</summary>
    public PdfRect Area { get; }

    internal PdfRect AreaOf(int character)
    {
        int at = Array.BinarySearch(_starts, character);
        return _areas[Math.Clamp(at < 0 ? ~at - 1 : at, 0, _areas.Length - 1)];
    }

    // For a word that runs from right to left: its letters the other way round, but numbers in it as they are.
    internal PdfWord Reversed()
    {
        var parts = new List<(string Text, PdfRect Area)>();
        for (int i = 0; i < _starts.Length; i++) parts.Add((Raw[Math.Min(_starts[i], Raw.Length)..Math.Min(i + 1 < _starts.Length ? _starts[i + 1] : Raw.Length, Raw.Length)], _areas[i]));
        parts.Reverse();
        static bool Forward(string text) => text.Length > 0 && (char.IsAsciiLetterOrDigit(text[0]) || char.IsDigit(text[0]));
        static bool Mark(string text) => text.Length > 0 && char.GetUnicodeCategory(text[0]) == System.Globalization.UnicodeCategory.NonSpacingMark;
        for (int i = 0; i < parts.Count; i++)
        {
            int end = i;
            while (end < parts.Count && (Forward(parts[end].Text) || end > i && end + 1 < parts.Count && parts[end].Text is "." or "," or "/" or ":" or "-" && Forward(parts[end + 1].Text))) end++;
            if (end - i > 1) { parts.Reverse(i, end - i); i = end - 1; }
            else if (i > 0 && Mark(parts[i - 1].Text) && !Mark(parts[i].Text)) (parts[i - 1], parts[i]) = (parts[i], parts[i - 1]);
        }
        var text = new StringBuilder();
        var starts = new int[parts.Count];
        for (int i = 0; i < parts.Count; i++) { starts[i] = text.Length; text.Append(parts[i].Text); }
        return new PdfWord(text.ToString(), starts, parts.Select(part => part.Area).ToArray());
    }

    /// <summary>The same as <see cref="Text"/>.</summary>
    public override string ToString() => Text;
}

/// <summary>A place where a page has a text that was looked for.</summary>
public sealed class PdfFoundText
{
    internal PdfFoundText(string text, List<PdfRect> areas) => (Text, Areas) = (text, areas.AsReadOnly());

    /// <summary>The text as the page has it.</summary>
    public string Text { get; }

    /// <summary>The rectangle around it, or one for each line where it goes on over the end of a line.</summary>
    public IReadOnlyList<PdfRect> Areas { get; }

    /// <summary>The same as <see cref="Text"/>.</summary>
    public override string ToString() => Text;
}

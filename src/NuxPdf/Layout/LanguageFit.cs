using System.Globalization;
using System.Text;

namespace NuxPdf.Layout;

/// <summary>
/// Whether the letters of a document are those of its language (NUXPDF-284). <see cref="Document.Language"/> is "en-US" until it is set, so a program that writes
/// Russian and never sets it makes a file that a screen reader reads aloud as English. It is only seen by the alphabet: German marked as English is not.
/// </summary>
internal static class LanguageFit
{
    /// <summary>
    /// Fewer letters than this say nothing: a form in English with a few names and an address in Japanese has less. And so many times as many as of the language's own
    /// letters there have to be: names, quotations and a second language beside the first stay beneath that.
    /// </summary>
    internal const int FewestLetters = 100, TimesAsMany = 3;

    /// <summary>
    /// A text in an alphabet of its own holds many Latin letters that are no text: the numbers of articles, addresses of the web. So Latin letters only count against
    /// such a language where it has next to none of its own: fewer than one in twenty.
    /// </summary>
    internal const int TimesAsManyLatin = 20;

    /// <summary>
    /// The letters that count together, what they are called, and the languages that are written in them. A language that is written in more than one of them, such as Serbian or
    /// Kazakh, or that is not here, is not judged.
    /// </summary>
    private static readonly (string Name, string Languages, (int First, int Last)[] At)[] Alphabets =
    [
        ("Latin letters", "en de fr es it pt nl sv da nb nn no fi is et lv lt pl cs sk sl hr hu ro tr vi id ms fil tl sw af ca eu gl cy ga gd mt sq lb fo eo zu xh so ha yo ig", [(0x41, 0x5A), (0x61, 0x7A), (0xC0, 0x24F), (0x1E00, 0x1EFF), (0xFF21, 0xFF3A), (0xFF41, 0xFF5A)]),
        ("Cyrillic letters", "ru uk be bg mk ky tg", [(0x400, 0x52F)]),
        ("Greek letters", "el", [(0x370, 0x3FF), (0x1F00, 0x1FFF)]),
        ("Chinese or Japanese characters", "zh ja yue ko", [(0x3041, 0x30FF), (0x3105, 0x312F), (0x3400, 0x4DBF), (0x4E00, 0x9FFF), (0xF900, 0xFAFF), (0xFF66, 0xFF9F), (0x20000, 0x3FFFF)]),
        ("Korean letters", "ko", [(0x1100, 0x11FF), (0x3131, 0x318E), (0xAC00, 0xD7A3)]),
        ("Hebrew letters", "he iw yi", [(0x5D0, 0x5EA), (0xFB1D, 0xFB4F)]),
        ("Arabic letters", "ar fa ur ps ckb ug sd", [(0x620, 0x64A), (0x66E, 0x6D3), (0x750, 0x77F), (0xFB50, 0xFDFB), (0xFE70, 0xFEFC)]),
        ("letters of the Devanagari script", "hi mr ne", [(0x904, 0x97F)]),
        ("Bengali letters", "bn as", [(0x980, 0x9FF)]),
        ("letters of the Gurmukhi script", "pa", [(0xA00, 0xA7F)]),
        ("Gujarati letters", "gu", [(0xA80, 0xAFF)]),
        ("Odia letters", "or", [(0xB00, 0xB7F)]),
        ("Tamil letters", "ta", [(0xB80, 0xBFF)]),
        ("Telugu letters", "te", [(0xC00, 0xC7F)]),
        ("Kannada letters", "kn", [(0xC80, 0xCFF)]),
        ("Malayalam letters", "ml", [(0xD00, 0xD7F)]),
        ("Sinhala letters", "si", [(0xD80, 0xDFF)]),
        ("Thai letters", "th", [(0xE01, 0xE4E)]),
        ("Lao letters", "lo", [(0xE81, 0xEDF)]),
        ("Burmese letters", "my", [(0x1000, 0x109F)]),
        ("Khmer letters", "km", [(0x1780, 0x17D3)]),
        ("Georgian letters", "ka", [(0x10A0, 0x10FF), (0x1C90, 0x1CBF)]),
        ("Armenian letters", "hy", [(0x531, 0x587)]),
        ("letters of the Ethiopic script", "am ti", [(0x1200, 0x139F)]),
    ];

    /// <summary>The language itself of a tag such as "en-US" or "zh_CN", in small letters. Empty where the tag names a script, as "sr-Latn" does: that is written on purpose.</summary>
    private static string Primary(string? tag)
    {
        if (tag is null) return "";
        var parts = tag.Split('-', '_', '.', '@');
        return parts.Skip(1).Any(part => part.Length == 4 && char.IsAsciiLetter(part[0]) && part.ToLowerInvariant() is not ("hans" or "hant" or "jpan" or "kore")) ? "" : parts[0].ToLowerInvariant();
    }

    /// <summary>What to say about the language of a document, or null where it fits its letters or cannot be judged.</summary>
    public static string? Problem(Document document)
    {
        string language = Primary(document.Language);
        if (language.Length == 0 || !Array.Exists(Alphabets, alphabet => Has(alphabet.Languages, language))) return null;
        var letters = new long[Alphabets.Length];
        foreach (var section in document.SectionList)
            foreach (var container in section.OwnHeaders.Concat(section.OwnFooters).Append(section.Header).Append(section).Append(section.Footer)) Count(document, container, letters, said: false);
        int most = Array.IndexOf(letters, letters.Max());
        long fit = 0;
        for (int i = 0; i < letters.Length; i++) if (Has(Alphabets[i].Languages, language)) fit += letters[i];
        // Beside the letters of the text there can be those of a third alphabet: only the ones that are most in number count.
        if (Has(Alphabets[most].Languages, language) || letters[most] < FewestLetters || letters[most] < fit * (most == 0 ? TimesAsManyLatin : TimesAsMany)) return null;
        string example = Alphabets[most].Languages.Split(' ')[0];
        return $"Most of the text is in {Alphabets[most].Name}, but the language of the document is \"{PdfForm.Cut(document.Language!)}\". A screen reader reads the text aloud by that language, and charts write numbers and dates by it. "
            + $"Set {nameof(Document)}.{nameof(Document.Language)} to the language of the text, such as \"{example}\". A paragraph or some words in another language can have one of their own ({nameof(Paragraph)}.{nameof(Paragraph.Language)}, {nameof(TextStyle)}.{nameof(TextStyle.Language)}).";
    }

    private static bool Has(string languages, string language)
    {
        foreach (var one in languages.AsSpan().Split(' ')) if (languages.AsSpan(one).SequenceEqual(language)) return true;
        return false;
    }

    // said: whether a table or a frame around it says the language of the text in it. ContentNesting has looked at the document before: nothing in it is null, holds itself or is nested without end.
    private static void Count(Document document, BlockContainer container, long[] letters, bool said)
    {
        foreach (var block in container.BlockList)
            switch (block)
            {
                case Paragraph paragraph: Count(document, paragraph, null, letters, said); break;
                case Table table:
                    foreach (var row in table.RowList.Append(table.CarriedForwardRow).Append(table.BroughtForwardRow))
                        if (row is not null) foreach (var cell in row.CellList) Count(document, cell, letters, said || (cell.TextStyle.Language ?? row.TextStyle.Language ?? table.TextStyle.Language) is not null);
                    break;
                case SideBySide side: foreach (var box in side.BoxList) Count(document, box, letters, said); break;
                case KeptBlocks kept: Count(document, kept.Content, letters, said); break;
                case ColumnsBlock columns: Count(document, columns.Content, letters, said); break;
                case TextFrame frame: Count(document, frame.Content, letters, said || frame.TextStyle.Language is not null); break;
            }
    }

    private static void Count(Document document, Paragraph paragraph, Paragraph? marked, long[] letters, bool said)
    {
        // One with a language of its own says what it is, and so do words with one (NUXPDF-278).
        bool ofDocument = !said && document.Styles.LanguageOf(paragraph, marked).Language is null;
        foreach (var inline in paragraph.Inlines)
        {
            if (inline.Target is Footnote note && marked is null) Count(document, note.Text, paragraph, letters, said);
            if (ofDocument && !inline.IsCode && inline.Style?.Language is null) Count(inline.Text, letters);
        }
    }

    internal static void Count(string text, long[] letters)
    {
        int last = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int c = text[i];
            if (c < 0x80)
            {
                if ((uint)((c | 0x20) - 'a') < 26) letters[0]++;
                continue;
            }
            if (char.IsHighSurrogate((char)c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) c = char.ConvertToUtf32((char)c, text[++i]);
            // Most characters are in the alphabet of the one before.
            if (!In(last, c))
            {
                int at = Array.FindIndex(Alphabets, alphabet => Array.Exists(alphabet.At, stretch => c >= stretch.First && c <= stretch.Last));
                if (at < 0) continue;
                last = at;
            }
            letters[last]++;
        }

        static bool In(int alphabet, int c)
        {
            foreach (var (first, end) in Alphabets[alphabet].At) if (c >= first && c <= end) return true;
            return false;
        }
    }

    /// <summary>Whether .NET runs without its data about languages and countries, as it does with InvariantGlobalization: it then writes numbers and dates one way for all.</summary>
    internal static bool NoCultures => Lacking.Value;
    private static readonly Lazy<bool> Lacking = new(() =>
    {
        try { return CultureInfo.GetCultureInfo("de-DE").NumberFormat.NumberDecimalSeparator != ","; }
        catch (CultureNotFoundException) { return true; }
    });

    /// <summary>What to say about a chart whose numbers or dates are not written the way of the language of its document, as there is no data about it; or null.</summary>
    public static string? Problem(Chart chart, string? language, bool noCultures)
    {
        if (chart.Culture is not null || Primary(language) is "" or "en" || !noCultures || !chart.HasNumbersOrDatesToWrite) return null;
        return $"The chart writes its numbers and dates in one way for all languages, such as 1,234.5, and not in that of the document (\"{PdfForm.Cut(language!)}\"): this program runs without the data .NET has about languages (InvariantGlobalization). "
            + "Take InvariantGlobalization out of the project file, and see that ICU is installed where the program runs, which small images for containers leave out. "
            + $"Or give the chart a {nameof(Chart.Culture)}: a copy of CultureInfo.InvariantCulture with the signs you want in its NumberFormat.";
    }
}

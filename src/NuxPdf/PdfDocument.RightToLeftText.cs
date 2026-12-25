using System.Globalization;
using System.Text;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

// Text of a script written from right to left, which is drawn from left to right (NUXPDF-128).
public sealed partial class PdfDocument
{
    /// <summary>How many texts written from right to left a document lists. One more warning then says there are more.</summary>
    internal const int MostRightToLeftTexts = 100;

    // The first letters of each listed text, so that a header or a footer is not listed again on every page, whatever page
    // number is in it; and when the list is full, one more.
    private HashSet<string>? _rightToLeftTexts;

    /// <summary>
    /// Lists a text with characters of a script written from right to left that its font shows: the first of each
    /// page, and not one that begins as a text already listed does. Digits and spaces do not count in that.
    /// </summary>
    private void ReadsBackwards(PdfPage page, string text, int codePoint)
    {
        var listed = _rightToLeftTexts ??= new();
        if (page.ListedRightToLeft || listed.Count > MostRightToLeftTexts) return;
        Span<char> letters = stackalloc char[30];
        int count = 0;
        foreach (char c in text)
        {
            if (count == letters.Length) break;
            if (!char.IsWhiteSpace(c) && char.GetUnicodeCategory(c) is not (UnicodeCategory.DecimalDigitNumber or UnicodeCategory.Format or UnicodeCategory.Control)) letters[count++] = c;
        }
        // No string is made for a text that is in the list, as every line of a page may be.
        if (!listed.GetAlternateLookup<ReadOnlySpan<char>>().Add(letters[..count])) return;
        string beginning = Beginning(text);
        page.ListedRightToLeft = true;
        int number = _pages.IndexOf(page) + 1;
        string where = number > 0 ? Say($"on page {number}") : "on a page that is not in the document";
        string message = listed.Count > MostRightToLeftTexts
            ? Say($"More than {MostRightToLeftTexts} texts of this document have characters of a script written from right to left, which NuxPdf draws from left to right. The first {MostRightToLeftTexts} are listed, and the others are not.")
            : Say($"The text that begins \"{beginning}\" {where} has characters of a script written from right to left (the first is U+{codePoint:X4}), and NuxPdf draws it from left to right, so they read backwards. ")
                + $"Put such a text in as a picture ({nameof(PdfImage)}): NuxPdf does not lay out text from right to left. Where the program has put the characters in the order they are shown in, there is nothing to do.";
        _log.Note(PdfWarningKind.RightToLeftText, message);
        _textWarningListed?.Invoke(PdfWarningKind.RightToLeftText, message);
    }

    /// <summary>
    /// How a text begins, for a message: about 30 characters, without line ends and without the characters that
    /// steer the direction, which would turn the rest of the message round.
    /// </summary>
    private static string Beginning(string text)
    {
        const int length = 30;
        var sb = new StringBuilder();
        foreach (char c in text)
        {
            if (sb.Length > length) break;
            if (char.IsWhiteSpace(c)) { if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' '); }
            else if (char.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.Control)) sb.Append(c);
        }
        string start = sb.ToString().TrimEnd();
        if (start.Length <= length) return start;
        int cut = char.IsHighSurrogate(start[length - 1]) ? length - 1 : length;
        return start[..cut].TrimEnd() + "...";
    }

    /// <summary>
    /// Whether a character has a direction from right to left of its own: the Bidi_Class R or AL of Unicode 17.0.0
    /// (DerivedBidiClass.txt), with the characters not assigned yet that the file gives one of the two. Marks, digits and
    /// punctuation of these scripts have another class. U+200F and U+061C, the right-to-left mark and the
    /// Arabic letter mark, have R and AL and are left out: they show nothing.
    /// </summary>
    internal static bool IsRightToLeft(int codePoint)
    {
        // Most text ends here: Latin, Greek and Cyrillic come before the first range, and what lies between the ranges
        // up to U+08FF and those from U+FB1D, Chinese for one, needs no search.
        if (codePoint < 0x590 || codePoint is > 0x8FF and < 0xFB1D) return false;
        // The number of bounds that are not after the character is odd inside a range.
        int at = RightToLeftRanges.BinarySearch(codePoint);
        return ((at >= 0 ? at + 1 : ~at) & 1) != 0;
    }

    /// <summary>The first character of each range, and the first after it.</summary>
    private static ReadOnlySpan<int> RightToLeftRanges =>
    [
        // Hebrew
        0x590, 0x591, 0x5BE, 0x5BF, 0x5C0, 0x5C1, 0x5C3, 0x5C4, 0x5C6, 0x5C7, 0x5C8, 0x600,
        // Arabic, Syriac and Thaana
        0x608, 0x609, 0x60B, 0x60C, 0x60D, 0x60E, 0x61B, 0x61C, 0x61D, 0x64B, 0x66D, 0x670, 0x671, 0x6D6, 0x6E5, 0x6E7, 0x6EE, 0x6F0,
        0x6FA, 0x711, 0x712, 0x730, 0x74B, 0x7A6, 0x7B1, 0x7EB,
        // N'Ko, Samaritan, Mandaic and more of Syriac and Arabic
        0x7F4, 0x7F6, 0x7FA, 0x7FD, 0x7FE, 0x816, 0x81A, 0x81B, 0x824, 0x825, 0x828, 0x829, 0x82E, 0x859, 0x85C, 0x890,
        0x892, 0x897, 0x8A0, 0x8CA,
        // The presentation forms of Hebrew and Arabic
        0xFB1D, 0xFB1E, 0xFB1F, 0xFB29, 0xFB2A, 0xFBC3, 0xFBD3, 0xFD3E, 0xFD50, 0xFD90, 0xFD92, 0xFDC8, 0xFDF0, 0xFDFD, 0xFE70, 0xFEFF,
        // The scripts of the second plane from Cypriot to Elymaic
        0x10800, 0x1091F, 0x10920, 0x10A01, 0x10A04, 0x10A05, 0x10A07, 0x10A0C, 0x10A10, 0x10A38, 0x10A3B, 0x10A3F, 0x10A40, 0x10AE5, 0x10AE7, 0x10B39,
        0x10B40, 0x10D24, 0x10D28, 0x10D30, 0x10D3A, 0x10D40, 0x10D4A, 0x10D69, 0x10D6F, 0x10E60, 0x10E7F, 0x10EAB, 0x10EAD, 0x10ED0, 0x10ED9, 0x10EFA,
        0x10F00, 0x10F46, 0x10F51, 0x10F82, 0x10F86, 0x11000,
        // Mende Kikakui, Adlam and the Arabic mathematical letters
        0x1E800, 0x1E8D0, 0x1E8D7, 0x1E944, 0x1E94B, 0x1EEF0, 0x1EEF2, 0x1F000,
    ];
}

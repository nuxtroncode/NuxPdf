using System.Globalization;
using System.Text;

namespace NuxPdf;

// Which characters are written from right to left (NUXPDF-128). PdfDocument.Scripts.cs lists a text with them.
public sealed partial class PdfDocument
{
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
    internal static bool IsRightToLeft(int codePoint) =>
        // Most text ends at the first: Latin, Greek and Cyrillic come before these scripts, and Chinese is between them.
        codePoint >= 0x590 && codePoint is not (0x61C or 0x200F or >= 0x900 and < 0xFB1D) && Fonts.Bidi.Of(codePoint) is Fonts.Bidi.Kind.R or Fonts.Bidi.Kind.AL;

    /// <summary>Whether a character is of a script from right to left that does not come out right yet: of each of them but Hebrew.</summary>
    internal static bool IsNotJoined(int codePoint) => codePoint >= 0x600 && codePoint is not (>= 0xFB1D and <= 0xFB4F) && IsRightToLeft(codePoint);
}

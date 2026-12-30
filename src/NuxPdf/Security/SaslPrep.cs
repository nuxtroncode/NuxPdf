using System.IO.Compression;
using System.Text;
using NuxPdf.Fonts;

namespace NuxPdf;

/// <summary>
/// The one spelling of a password that can be typed in several ways, as AES-256 asks for it (ISO 32000-2, 7.6.4.3.2):
/// SASLprep, RFC 4013. An e with an accent is one character on one keyboard and two on another.
/// </summary>
/// <remarks>
/// string.Normalize is not used: without ICU (InvariantGlobalization) it returns the text as it is and says nothing, so the
/// same password would protect a file differently on two machines. The table is of Unicode 15, not of 3.2 as in the RFC of
/// 2005: other programs go by the Unicode of their time, and what a character stands for never changes once it has one.
/// </remarks>
internal static class SaslPrep
{
    /// <summary>
    /// The password as it counts, or null where the rules have no spelling for it: it holds a character that they prohibit,
    /// such as a tab or one for private use, or runs both ways, or nothing of it would be left. A character that Unicode
    /// has not assigned is let through, as the RFC has it for a password that is asked for.
    /// </summary>
    public static string? Prepared(string password)
    {
        var mapped = new List<int>(password.Length);
        // Half of a surrogate pair comes as U+FFFD, which is prohibited.
        foreach (var rune in password.EnumerateRunes())
        {
            int c = rune.Value;
            if (c is 0xA0 or 0x1680 or >= 0x2000 and <= 0x200B or 0x202F or 0x205F or 0x3000) mapped.Add(' ');
            else if (c is not (0xAD or 0x34F or 0x1806 or >= 0x180B and <= 0x180D or 0x200C or 0x200D or 0x2060 or >= 0xFE00 and <= 0xFE0F or 0xFEFF)) mapped.Add(c);
        }
        var characters = Normalized(mapped);
        if (characters.Count == 0 || characters.Exists(Prohibited)) return null;
        // Text that runs from right to left begins and ends so, and has no letter that runs the other way.
        if (characters.Exists(RightToLeft) && (!RightToLeft(characters[0]) || !RightToLeft(characters[^1]) || characters.Exists(c => Bidi.Of(c) == Bidi.Kind.L))) return null;
        var text = new StringBuilder();
        foreach (int c in characters) text.Append(char.ConvertFromUtf32(c));
        return text.ToString();
    }

    private static bool RightToLeft(int c) => Bidi.Of(c) is Bidi.Kind.R or Bidi.Kind.AL;

    // RFC 3454, tables C.2 to C.9, without what was mapped before.
    private static bool Prohibited(int c) => c is < 0x20 or >= 0x7F and <= 0x9F or 0x6DD or 0x70F or 0x180E or 0x200E or 0x200F
        or >= 0x2028 and <= 0x202E or >= 0x2061 and <= 0x2063 or >= 0x206A and <= 0x206F or >= 0x2FF0 and <= 0x2FFB
        or >= 0xE000 and <= 0xF8FF or >= 0xFDD0 and <= 0xFDEF or >= 0xFFF9 and <= 0xFFFD or >= 0x1D173 and <= 0x1D17A
        or 0xE0001 or >= 0xE0020 and <= 0xE007F or >= 0xF0000 || (c & 0xFFFE) == 0xFFFE;

    // Hangul: the first of the syllables, of the leading consonants, of the vowels, and the one before the first of the
    // trailing consonants, with how many there are.
    private const int Syllables = 0xAC00, Leading = 0x1100, Vowels = 0x1161, Trailing = 0x11A7, VowelCount = 21, TrailingCount = 28, SyllableCount = 11172;

    /// <summary>Normalization form KC of Unicode: taken apart, the marks in their order, and put together again.</summary>
    private static List<int> Normalized(List<int> text)
    {
        var apart = new List<int>(text.Count);
        foreach (int c in text)
        {
            if (c - Syllables is >= 0 and < SyllableCount and var syllable)
            {
                apart.Add(Leading + syllable / (VowelCount * TrailingCount));
                apart.Add(Vowels + syllable / TrailingCount % VowelCount);
                if (syllable % TrailingCount != 0) apart.Add(Trailing + syllable % TrailingCount);
            }
            else if (Table.Apart.TryGetValue(c, out var parts)) apart.AddRange(parts);
            else apart.Add(c);
        }
        // Marks of different classes stand in the order of the classes; those of one class stay as they are.
        for (int i = 0; i < apart.Count; i++)
        {
            int end = i;
            while (end < apart.Count && ClassOf(apart[end]) != 0) end++;
            if (end - i > 1)
            {
                var ordered = apart.GetRange(i, end - i).OrderBy(ClassOf).ToList();
                for (int j = 0; j < ordered.Count; j++) apart[i + j] = ordered[j];
            }
            i = Math.Max(i, end);
        }
        var result = new List<int>(apart.Count);
        int letter = -1, before = 0;
        foreach (int c in apart)
        {
            int its = ClassOf(c);
            // A mark joins its letter unless one of its class, or a higher one, stands between them.
            if (letter >= 0 && (letter == result.Count - 1 || before != 0 && before < its) && Joined(result[letter], c) is { } one)
            {
                result[letter] = one;
                continue;
            }
            if (its == 0) letter = result.Count;
            before = its;
            result.Add(c);
        }
        return result;
    }

    private static int ClassOf(int c) => Table.Classes.GetValueOrDefault(c);

    private static int? Joined(int first, int second)
    {
        if (first - Leading is >= 0 and < 19 and var leading && second - Vowels is >= 0 and < VowelCount and var vowel)
            return Syllables + (leading * VowelCount + vowel) * TrailingCount;
        if (first - Syllables is >= 0 and < SyllableCount and var syllable && syllable % TrailingCount == 0 && second - Trailing is > 0 and < TrailingCount and var trailing)
            return first + trailing;
        return Table.Pairs.TryGetValue((first, second), out int one) ? one : null;
    }

    // Unpacked for the first password that is not plain ASCII. Made by tools/gen_password_tables.py, which says what is in it.
    private static class Table
    {
        public static readonly Dictionary<int, int[]> Apart = [];
        public static readonly Dictionary<(int, int), int> Pairs = [];
        public static readonly Dictionary<int, int> Classes = [];

        static Table()
        {
            using var packed = typeof(SaslPrep).Assembly.GetManifestResourceStream("NuxPdf.Security.SaslPrep.bin")!;
            using var reader = new StreamReader(new ZLibStream(packed, CompressionMode.Decompress), Encoding.UTF8);
            var lines = reader.ReadToEnd().Split('\n').Select(line => line.EnumerateRunes().Select(rune => rune.Value).ToArray()).ToArray();
            for (int i = 0; i < lines[0].Length;)
            {
                int end = Array.IndexOf(lines[0], '\t', i);
                Apart[lines[0][i]] = lines[0][(i + 1)..end];
                i = end + 1;
            }
            foreach (var pair in lines[1].Chunk(3)) Pairs[(pair[0], pair[1])] = pair[2];
            foreach (var mark in lines[2].Chunk(2)) Classes[mark[0]] = mark[1] - 256;
        }
    }
}

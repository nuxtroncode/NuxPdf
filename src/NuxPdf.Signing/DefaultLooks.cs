using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf.Objects;

namespace NuxPdf.Signing;

/// <summary>
/// NUXPDF-255. In which font a viewer draws a field or a text box that it draws itself: /DA says a name, and the resources of the form (/DR) say what the name means.
/// So a name that is added to them can change what shows, without a change of the field.
/// </summary>
internal static partial class DefaultLooks
{
    private const string Ends = @"\x00\t\n\f\r ";

    [GeneratedRegex(@"/([^/()<>\[\]{}%" + Ends + @"]+)[" + Ends + @"]+[-+]?[0-9.]+[" + Ends + @"]+Tf(?![A-Za-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Font();

    /// <summary>Whether a /DA says a font plainly, and the resources of the form have it. If not, each viewer takes a font as it likes, and maybe one that is added.</summary>
    public static bool SaysAFont(PdfObject? da, PdfDictionary? resources)
    {
        if (da?.Resolve() is not PdfString text) return false;
        string all = Encoding.Latin1.GetString(text.Bytes);
        var fonts = Font().Matches(all);
        return fonts.Count > 0 && all.AsSpan().Count("Tf") == fonts.Count && all.AsSpan().IndexOfAny("()%") < 0
            && fonts.All(font => Decoded(font.Groups[1].Value) is var name && Ascii.IsValid(name) && resources?.GetDict("Font")?.GetDict(name) is not null);
    }

    /// <summary>
    /// Adds each word of a /DA that a program could take for a name: as it is written and with its #xx read. Signs, spaces and capitals are left out, as a program may be lenient
    /// with them. What cannot be read gives the empty word, which stands for any.
    /// </summary>
    public static void Words(PdfObject? da, HashSet<string> words)
    {
        if (da?.Resolve() is null or PdfNull) return;
        if (da.Resolve() is not PdfString text) { words.Add(""); return; }
        string all = Encoding.Latin1.GetString(text.Bytes);
        // The second time as text of two bytes for each letter.
        foreach (string way in new[] { all, all.Replace("\0", "", StringComparison.Ordinal) })
            foreach (string word in way.Split([.. "\0\t\n\f\r ()<>[]{}/%"], StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (string one in new[] { Plain(word), Plain(Decoded(word)) }) if (one.Length > 0) words.Add(one);
            }
    }

    /// <summary>Whether a name that was added to the resources is one of the words.</summary>
    public static bool Meant(string added, HashSet<string> words) =>
        words.Count > 0 && (words.Contains("") || Plain(added) is not { Length: > 0 } plain || words.Contains(plain));

    private static string Plain(string word) => string.Concat(word.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();

    private static string Decoded(string word)
    {
        if (!word.Contains('#', StringComparison.Ordinal)) return word;
        var read = new StringBuilder();
        for (int i = 0; i < word.Length; i++)
            if (word[i] == '#' && i + 2 < word.Length && byte.TryParse(word.AsSpan(i + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte code)) { read.Append((char)code); i += 2; }
            else read.Append(word[i]);
        return read.ToString();
    }
}

using System.Globalization;

namespace NuxPdf.Layout;

/// <summary>
/// How the numbers of pages are written, read from <see cref="Section.PageNumberFormat"/>: what stands before the number, and
/// one of 1, i, I, a and A for the number itself.
/// </summary>
internal sealed record PageNumberFormat(string Prefix, char Kind)
{
    /// <summary>The format a program gave as its first number, such as "A-1"; null where it is none.</summary>
    public static PageNumberFormat? Read(string text)
    {
        if (text.Length == 0 || text[^1] is not ('1' or 'i' or 'I' or 'a' or 'A')) return null;
        string prefix = text[..^1];
        // Before a letter or a roman number stands no letter, and before a 1 no digit: "vii", "Appendix a" and "11" are something else.
        if (prefix.Length > 0 && (text[^1] == '1' ? char.IsAsciiDigit(prefix[^1]) : char.IsLetterOrDigit(prefix[^1]))) return null;
        // A soft hyphen shows only where a line is broken at it, and a number is not divided.
        foreach (char c in prefix) if (char.IsWhiteSpace(c) || char.IsControl(c) || char.IsSurrogate(c) || c == '\u00AD' || PdfFontFace.IsNeverShown(c)) return null;
        return new PageNumberFormat(prefix, text[^1]);
    }

    /// <summary>Whether the number is written in this kind. Roman numbers end at 3,999 and letters at 30 of one, as nobody reads longer ones: digits go on from there.</summary>
    public bool Reaches(int number) => Kind == '1' || number <= (Kind is 'i' or 'I' ? 3_999 : 30 * 26);

    public string Write(int number) => Prefix + (!Reaches(number) ? Digits(number) : Kind switch
    {
        'i' => Roman(number).ToLowerInvariant(),
        'I' => Roman(number),
        // As viewers write them: a to z, then aa to zz.
        'a' or 'A' => new string((char)(Kind + (number - 1) % 26), (number - 1) / 26 + 1),
        _ => Digits(number),
    });

    private static string Digits(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static string Roman(int number)
    {
        ReadOnlySpan<int> values = [1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1];
        string[] signs = ["M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I"];
        string text = "";
        for (int i = 0; i < values.Length; i++) for (; number >= values[i]; number -= values[i]) text += signs[i];
        return text;
    }
}

/// <summary>The number of a page: as the page shows it, and its place in the file. 0 stands for a page that is not known.</summary>
internal readonly record struct PageNo(int Shown, PageNumberFormat? Format, int InFile)
{
    public override string ToString() => Format is null || Shown == 0 ? Shown.ToString() : Format.Write(Shown);
    public string Text(bool inFile) => inFile ? InFile.ToString() : ToString();

    /// <summary>The number that takes more room in a font, and the higher place: for a number that is on many pages.</summary>
    public static PageNo Wider(PageNo a, PageNo b, PdfFont font)
    {
        double wider = a.Format is null && b.Format is null ? 0 : font.MeasureWidth(a.ToString()) - font.MeasureWidth(b.ToString());
        return (wider > 0 || wider == 0 && a.Shown >= b.Shown ? a : b) with { InFile = Math.Max(a.InFile, b.InFile) };
    }
}

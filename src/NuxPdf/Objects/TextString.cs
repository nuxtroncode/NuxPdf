using System.Text;

namespace NuxPdf.Objects;

/// <summary>
/// Turns the bytes of a PDF text string into text, and text into the bytes of a text string.
/// </summary>
/// <remarks>
/// <para>A text string is a string that is meant for a person: a title, the name and the value of a form field,
/// the title of a bookmark, the text of an annotation. Its first bytes say how it is encoded (ISO 32000-2,
/// 7.9.2.2): FE FF for UTF-16BE, EF BB BF for UTF-8, and anything else for PDFDocEncoding, one byte for each
/// character. Strings that are not text, such as a file identifier, an encryption key, a destination name or a
/// string in page content, are not read with this class: their bytes mean something else.</para>
/// <para><b>Reading.</b> PDFDocEncoding is read by its table (ISO 32000-1, Annex D, table D.2). It is Latin-1
/// except for 0x18 to 0x1F, which are eight accents, and 0x80 to 0xA0, which are dashes, the bullet, curly
/// quotes, ligatures, some letters and the euro sign. The table leaves 0x7F, 0x9F and 0xAD undefined, and
/// ISO 32000-2 also the control codes below 0x18 other than tab, line feed and carriage return. An undefined byte
/// is read as the character with the same number, which is what the first edition of the standard lists for the
/// control codes. So every byte gives a character of its own, and two field names that differ in such a byte
/// stay two names.</para>
/// <para>In UTF-16 a pair of surrogates is one character. A surrogate without its partner is read as U+FFFD,
/// and a last byte without its pair is left out. A language escape, which is U+001B, a language code, an
/// optional country code and U+001B again, says in which language the text after it is written. It is not part
/// of the text and is left out. Its letters may be one byte each, as the standard describes it, or two.
/// A string that starts with FF FE is read as UTF-16 with the low byte first. The standard does not have it,
/// some producers write it, and PDFDocEncoding text does not start with these two letters. In UTF-8, bytes that
/// are not UTF-8 are read as U+FFFD.</para>
/// <para><b>Writing.</b> Text is written one byte for each character when every character has the same code in
/// PDFDocEncoding and in Latin-1: tab, line feed, carriage return, U+0020 to U+007E and U+00A1 to U+00FF without
/// the soft hyphen U+00AD. Such a string is read correctly also by a program that takes PDFDocEncoding for
/// Latin-1. Any other text is written as UTF-16BE with its mark, and so is text that would begin with the bytes
/// of a mark.</para>
/// <para>The bytes of a string that was read are kept (<see cref="PdfString.Bytes"/>), and text is made from
/// them when it is asked for. A string that is not changed is therefore written back as it was read.</para>
/// </remarks>
internal static class TextString
{
    // ISO 32000-1, Annex D, table D.2: where PDFDocEncoding differs from Latin-1.
    // 0x18 to 0x1F: breve, caron, circumflex, dot above, double acute, ogonek, ring above, small tilde.
    private const string Accents = "˘ˇˆ˙˝˛˚˜";

    // 0x80 to 0xA0. The table has no character at 0x9F.
    private const string Upper =
        "•†‡…—–ƒ⁄" +   // bullet, dagger, double dagger, ellipsis, em dash, en dash, florin, fraction slash
        "‹›−‰„“”‘" +   // single guillemets, minus, per mille, low double quote, double quotes, left single quote
        "’‚™ﬁﬂŁŒŠ" +   // right single quote, low single quote, trademark, fi, fl, L with stroke, OE, S with caron
        "ŸŽıłœšž\u009F" +   // Y with diaeresis, Z with caron, dotless i, l with stroke, oe, s with caron, z with caron, (undefined)
        "€";                                              // euro sign

    // The longest language or country code that is taken for one, in letters.
    private const int LongestCode = 8;

    /// <summary>The character PDFDocEncoding has at a code. An undefined code gives the character of the same number.</summary>
    public static char FromPdfDocEncoding(byte code) => code switch
    {
        >= 0x18 and <= 0x1F => Accents[code - 0x18],
        >= 0x80 and <= 0xA0 => Upper[code - 0x80],
        _ => (char)code,
    };

    /// <summary>The text of a text string, whichever of its encodings it is in.</summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return DecodeUtf16(bytes[2..], highByteAt: 0);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return DecodeUtf16(bytes[2..], highByteAt: 1);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes[3..]);

        Span<char> text = bytes.Length <= 256 ? stackalloc char[bytes.Length] : new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++) text[i] = FromPdfDocEncoding(bytes[i]);
        return new string(text);
    }

    private static string DecodeUtf16(ReadOnlySpan<byte> bytes, int highByteAt)
    {
        int lowByteAt = 1 - highByteAt;
        var text = new StringBuilder(bytes.Length / 2);
        int i = 0;
        while (i + 1 < bytes.Length)
        {
            char c = (char)(bytes[i + highByteAt] << 8 | bytes[i + lowByteAt]);
            if (c == '\u001B' && LanguageEscapeEnd(bytes, i + 2, highByteAt) is var end && end > 0) { i = end; continue; }
            i += 2;
            if (!char.IsSurrogate(c)) { text.Append(c); continue; }
            char next = i + 1 < bytes.Length ? (char)(bytes[i + highByteAt] << 8 | bytes[i + lowByteAt]) : '\0';
            if (char.IsHighSurrogate(c) && char.IsLowSurrogate(next)) { text.Append(c).Append(next); i += 2; }
            else text.Append('\uFFFD');
        }
        return text.ToString();
    }

    /// <summary>
    /// Where the text goes on after a language escape whose first U+001B ends at <paramref name="from"/>, or -1
    /// when what follows is not a language code closed by a second U+001B. Then the U+001B is text.
    /// </summary>
    private static int LanguageEscapeEnd(ReadOnlySpan<byte> bytes, int from, int highByteAt)
    {
        int lowByteAt = 1 - highByteAt;

        // One byte for each letter: "a 2-byte ISO 639 language code", as the standard has it.
        int i = from;
        while (i < bytes.Length && i - from < LongestCode && IsCodeLetter(bytes[i])) i++;
        if (i > from && i + 1 < bytes.Length && bytes[i + highByteAt] == 0 && bytes[i + lowByteAt] == 0x1B) return i + 2;

        // Two bytes for each letter, like the text around it.
        i = from;
        while (i + 1 < bytes.Length && i - from < 2 * LongestCode && bytes[i + highByteAt] == 0 && IsCodeLetter(bytes[i + lowByteAt])) i += 2;
        if (i > from && i + 1 < bytes.Length && bytes[i + highByteAt] == 0 && bytes[i + lowByteAt] == 0x1B) return i + 2;

        return -1;
    }

    private static bool IsCodeLetter(byte b) => b is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'0' and <= (byte)'9' or (byte)'-' or (byte)'_';

    /// <summary>The bytes of a text string that holds the text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="utf16">True when the bytes are UTF-16BE with its mark, false when they are one byte for each character.</param>
    public static byte[] Encode(string text, out bool utf16)
    {
        utf16 = !FitsOneByteEach(text);
        if (!utf16) return Encoding.Latin1.GetBytes(text);
        var bytes = new byte[2 + Encoding.BigEndianUnicode.GetByteCount(text)];
        bytes[0] = 0xFE; bytes[1] = 0xFF;
        Encoding.BigEndianUnicode.GetBytes(text, bytes.AsSpan(2));
        return bytes;
    }

    private static bool FitsOneByteEach(string text)
    {
        foreach (char c in text)
        {
            bool sameInBoth = c is >= ' ' and <= '~' or '\t' or '\n' or '\r' || (c is >= '\u00A1' and <= '\u00FF' && c != '\u00AD');
            if (!sameInBoth) return false;
        }
        // Written one byte each, these would be the bytes of a mark, and the string would be read as Unicode.
        return !(text.StartsWith("\u00FE\u00FF", StringComparison.Ordinal) || text.StartsWith("\u00FF\u00FE", StringComparison.Ordinal)
            || text.StartsWith("\u00EF\u00BB\u00BF", StringComparison.Ordinal));
    }
}

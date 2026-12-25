using System.Text;

namespace NuxPdf.Objects;

/// <summary>
/// Writes the address of a link with the characters a URI may hold, and nothing else (RFC 3986).
/// </summary>
/// <remarks>
/// <para>A link's address goes into a PDF as a string of 7-bit ASCII, and into RTF inside a quoted field
/// instruction. A character a URI may not hold, such as ü, a space, a double quote, a backslash or a brace, is
/// written as the percent-encoded bytes of its UTF-8 form: ü becomes %C3%BC. That is how RFC 3986 writes such a
/// character, so a viewer that follows the link gets the address that was meant.</para>
/// <para>A percent sign that already starts an encoded byte (% and two hex digits) is kept, so an address that is
/// already encoded is not encoded twice. Every character a URI may hold is kept as it is, in every part of the
/// address: a relative address stays relative, and nothing is made lower case. A host name with characters outside
/// ASCII is percent-encoded like the rest, which RFC 3986 allows for a registered name; it is not turned into its
/// "xn--" form.</para>
/// </remarks>
internal static class LinkAddress
{
    /// <summary>The address with every character a URI may not hold percent-encoded. The result is ASCII.</summary>
    public static string Encode(string address)
    {
        int i = 0;
        while (i < address.Length && Allowed(address, i)) i++;
        if (i == address.Length) return address;

        // The length of the result is counted first, so that a long address is built once, without growing.
        int first = i;
        long size = first;
        while (i < address.Length)
        {
            if (Allowed(address, i)) { size++; i++; continue; }
            var (rune, length) = CharacterAt(address, i);
            size += 3 * rune.Utf8SequenceLength;
            i += length;
        }

        var sb = new StringBuilder((int)Math.Min(size, int.MaxValue));
        sb.Append(address, 0, first);
        Span<byte> utf8 = stackalloc byte[4];
        for (i = first; i < address.Length;)
        {
            if (Allowed(address, i)) { sb.Append(address[i++]); continue; }
            var (rune, length) = CharacterAt(address, i);
            int n = rune.EncodeToUtf8(utf8);
            for (int k = 0; k < n; k++) sb.Append('%').Append(Hex[utf8[k] >> 4]).Append(Hex[utf8[k] & 15]);
            i += length;
        }
        return sb.ToString();
    }

    private const string Hex = "0123456789ABCDEF";

    // A character on its own, or a pair of surrogates that make one. A surrogate without its partner is no
    // character; it is written as the replacement character, U+FFFD.
    private static (Rune Rune, int Length) CharacterAt(string s, int i)
    {
        int length = char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? 2 : 1;
        return (Rune.TryGetRuneAt(s, i, out var r) ? r : Rune.ReplacementChar, length);
    }

    // RFC 3986, section 2: the unreserved characters, the reserved ones (gen-delims and sub-delims), and a percent
    // sign that starts a percent-encoded byte.
    private static bool Allowed(string s, int i)
    {
        char c = s[i];
        if (char.IsAsciiLetterOrDigit(c)) return true;
        if (c == '%') return i + 2 < s.Length && char.IsAsciiHexDigit(s[i + 1]) && char.IsAsciiHexDigit(s[i + 2]);
        return "-._~:/?#[]@!$&'()*+,;=".Contains(c);
    }
}

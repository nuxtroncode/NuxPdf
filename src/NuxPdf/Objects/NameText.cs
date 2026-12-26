using System.Buffers;
using System.Text;

namespace NuxPdf.Objects;

/// <summary>
/// Turns the bytes of a PDF name into the text the library works with, and back, without losing a byte.
/// </summary>
/// <remarks>
/// <para>A name in a PDF is a sequence of bytes. Most names are ASCII, and the standard asks that the rest be
/// read as UTF-8, but files from older producers and from Chinese, Japanese and Korean ones hold names in other
/// encodings. A page's content refers to its fonts and images by those same bytes, so a name that comes back
/// with different bytes after open and save no longer matches, and the font or image is lost.</para>
/// <para>Well-formed UTF-8 is decoded as UTF-8. A byte that is not part of well-formed UTF-8 is kept as a low
/// surrogate without its high one, U+DC80 to U+DCFF for the bytes 0x80 to 0xFF. Decoded UTF-8 never contains
/// such a character, so writing can tell the two apart and put the byte back.</para>
/// </remarks>
internal static class NameText
{
    private const int EscapeBase = 0xDC00;

    /// <summary>The text for a name's bytes. <see cref="Encode"/> gives the same bytes back.</summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        int ascii = 0;
        while (ascii < bytes.Length && bytes[ascii] < 0x80) ascii++;
        if (ascii == bytes.Length) return Encoding.ASCII.GetString(bytes);

        var text = new StringBuilder(bytes.Length);
        text.Append(Encoding.ASCII.GetString(bytes[..ascii]));
        for (int i = ascii; i < bytes.Length;)
        {
            var status = Rune.DecodeFromUtf8(bytes[i..], out Rune rune, out int consumed);
            if (status == OperationStatus.Done)
            {
                text.Append(rune.ToString());
            }
            else
            {
                // Not UTF-8 here: keep each of these bytes as it is. Only bytes of 0x80 and above can be invalid.
                consumed = Math.Max(consumed, 1);
                for (int k = 0; k < consumed; k++) text.Append((char)(EscapeBase + bytes[i + k]));
            }
            i += consumed;
        }
        return text.ToString();
    }

    /// <summary>Whether a name has a byte that is not part of UTF-8, which <see cref="Decode"/> kept.</summary>
    public static bool HasOtherBytes(string name)
    {
        // The second half of a pair, as in an emoji, is a part of a character.
        for (int i = 0; i < name.Length; i++)
            if (name[i] is >= (char)(EscapeBase + 0x80) and <= (char)(EscapeBase + 0xFF) && (i == 0 || !char.IsHighSurrogate(name[i - 1]))) return true;
        return false;
    }

    /// <summary>
    /// A name for a person to read. One that is not UTF-8 is read as a text string is, which is how the programs that make
    /// forms write it: with one byte for each character, or in UTF-16 with its mark. It cannot be turned back into the name.
    /// </summary>
    public static string Readable(string name) => HasOtherBytes(name) ? TextString.Decode(Encode(name)) : name;

    /// <summary>The text for a name as content writes it, without its slash: each #xx stands for a byte.</summary>
    public static string Written(ReadOnlySpan<byte> name)
    {
        if (name.IndexOf((byte)'#') < 0) return Decode(name);
        var bytes = new List<byte>(name.Length);
        for (int i = 0; i < name.Length; i++)
            if (name[i] == '#' && i + 2 < name.Length && char.IsAsciiHexDigit((char)name[i + 1]) && char.IsAsciiHexDigit((char)name[i + 2]))
                bytes.Add((byte)(Convert.FromHexString([(char)name[++i], (char)name[++i]])[0]));
            else bytes.Add(name[i]);
        return Decode(bytes.ToArray());
    }

    /// <summary>The bytes of a name: UTF-8, except that a byte kept by <see cref="Decode"/> is written as itself.</summary>
    public static byte[] Encode(string name)
    {
        bool plain = true;
        foreach (char c in name) if (c >= 0x80) { plain = false; break; }
        if (plain) return Encoding.ASCII.GetBytes(name);

        var bytes = new List<byte>(name.Length + 8);
        Span<byte> utf8 = stackalloc byte[4];
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (char.IsHighSurrogate(c) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]))
            {
                int n = new Rune(c, name[++i]).EncodeToUtf8(utf8);
                for (int k = 0; k < n; k++) bytes.Add(utf8[k]);
            }
            else if (c is >= (char)(EscapeBase + 0x80) and <= (char)(EscapeBase + 0xFF))
            {
                bytes.Add((byte)(c - EscapeBase));
            }
            else
            {
                // Any other surrogate on its own is not text; it is written as the replacement character.
                Rune rune = Rune.TryCreate(c, out var r) ? r : Rune.ReplacementChar;
                int n = rune.EncodeToUtf8(utf8);
                for (int k = 0; k < n; k++) bytes.Add(utf8[k]);
            }
        }
        return bytes.ToArray();
    }
}

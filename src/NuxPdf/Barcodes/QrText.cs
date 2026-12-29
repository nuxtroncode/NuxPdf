using System.Globalization;
using System.Text;

namespace NuxPdf.Barcodes;

/// <summary>
/// Writes a text as the data of a QR code (ISO/IEC 18004, 6.4). A code has three ways to write characters that matter here: digits
/// alone, the 45 characters of <see cref="Letters"/>, and bytes. The text is divided among them so that the code is as small as it can be.
/// </summary>
internal static class QrText
{
    private const string Letters = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";
    /// <summary>The numbers of the three ways, which are also the places of their bits in the mark that begins a part.</summary>
    private const int Digits = 0, Alphanumeric = 1, Bytes = 2;
    /// <summary>The most characters any QR code holds: digits, with the least error correction (Table 7).</summary>
    private const int MostCharacters = 7089;

    /// <summary>The data for a text and the smallest version, 1 to 40, that has room for it.</summary>
    /// <exception cref="ArgumentException">The text is empty, too long, or has half a character.</exception>
    public static (byte[] Data, int Version) Encode(string text, QrErrorCorrection level, string parameter, bool gs1 = false)
    {
        if (text.Length == 0) throw new ArgumentException("The text of a QR code is empty.", parameter);
        // No text of so many characters fits. Refused before anything goes through them one by one.
        if (text.Length > MostCharacters)
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"The text is too long for a QR code: its length is {text.Length:#,0}, and the largest code holds {MostCharacters:#,0} digits, and less of anything else. {Instead}"), parameter);
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsSurrogate(text[i])) continue;
            if (i + 1 < text.Length && char.IsSurrogatePair(text[i], text[i + 1])) { i++; continue; }
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                $"The text of a QR code has half a character at index {i}: a character such as an emoji takes two places in a string, and one of them is missing. Was the text cut there?"), parameter);
        }
        // Text beyond ASCII is written in UTF-8, and a mark at the start says so (ECI 26). A reader may take it for ISO 8859-1 without.
        bool marked = !Ascii.IsValid(text);
        int bits = 0;
        // How many bits the length of a part takes depends on the version, and so where it is best to change from one way to another.
        foreach (var (from, to) in new[] { (1, 9), (10, 26), (27, 40) })
        {
            var parts = Parts(text, from, gs1);
            bits = marked ? 12 : gs1 ? 4 : 0;
            foreach (var part in parts) bits += 4 + LengthBits(part.Way, from) + BodyBits(text.AsSpan(part.Start, part.Length), part.Way);
            for (int version = from; version <= to; version++)
                if (bits <= QrCode.DataBytes(version, level) * 8) return (Write(text, parts, marked, version, level, gs1), version);
        }
        // What it takes is counted as in the largest code, so the numbers are true for digits and capitals too, which take less than a byte each.
        string Room(QrErrorCorrection one) => string.Create(CultureInfo.InvariantCulture, $"{QrCode.DataBytes(40, one):#,0} with {nameof(QrErrorCorrection)}.{one}");
        string less = level == QrErrorCorrection.Low ? "" : $", and for {Room(QrErrorCorrection.Low)}";
        throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
            $"The text is too long for a QR code: it takes {(bits + 7) / 8:#,0} bytes in a code, and the largest has room for {Room(level)}{less}. {Instead}"), parameter);
    }

    /// <summary>
    /// The number of a character among <see cref="Letters"/>, or -1. In GS1 content "%" stands for the separator there, and so a real "%" is written as a byte.
    /// </summary>
    private static int Letter(char c, bool gs1) => !gs1 ? Letters.IndexOf(c) : c == '%' ? -1 : Letters.IndexOf(c == Gs1Text.Separator ? '%' : c);

    private const string Instead = "Put an address where the content is into the code instead.";

    private static int LengthBits(int way, int version) => (way, version) switch
    {
        (Bytes, < 10) => 8,
        (Bytes, _) => 16,
        _ => (way == Digits ? 10 : 9) + (version < 10 ? 0 : version < 27 ? 2 : 4),
    };

    private static int BodyBits(ReadOnlySpan<char> part, int way) => way switch
    {
        Digits => part.Length / 3 * 10 + (part.Length % 3) switch { 0 => 0, 1 => 4, _ => 7 },
        Alphanumeric => part.Length / 2 * 11 + part.Length % 2 * 6,
        _ => Encoding.UTF8.GetByteCount(part) * 8,
    };

    /// <summary>
    /// Divides a text into parts, each written in one way, so that they take the fewest bits. From the first character to the last, and for
    /// each way, it knows the least that the text up to there takes when that character is written in that way. It counts in
    /// sixths of a bit, as a digit takes 10/3 bits and a letter 11/2.
    /// </summary>
    internal static List<(int Way, int Start, int Length)> Parts(string text, int version, bool gs1 = false)
    {
        const int never = int.MaxValue / 4;
        // For each character and way, the way of the character before it.
        var before = new byte[text.Length, 3];
        Span<int> least = stackalloc int[3], next = stackalloc int[3];
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            for (int way = 0; way < 3; way++)
            {
                next[way] = never;
                int own = way switch
                {
                    Digits => char.IsAsciiDigit(c) ? 20 : never,
                    Alphanumeric => Letter(c, gs1) >= 0 ? 33 : never,
                    // One to three bytes, or half of the four that a pair of surrogates makes.
                    _ => c < 0x80 ? 48 : c < 0x800 || char.IsSurrogate(c) ? 96 : 144,
                };
                if (own == never) continue;
                int start = (4 + LengthBits(way, version)) * 6;
                if (i == 0) { next[way] = start + own; continue; }
                for (int last = 0; last < 3; last++)
                {
                    // A part that ends takes whole bits.
                    int all = (last == way ? least[last] : (least[last] + 5) / 6 * 6 + start) + own;
                    if (all < next[way]) (next[way], before[i, way]) = (all, (byte)last);
                }
            }
            next.CopyTo(least);
        }
        int now = 0;
        for (int way = 1; way < 3; way++) if (least[way] < least[now]) now = way;
        var parts = new List<(int, int, int)>();
        for (int i = text.Length - 1, end = text.Length; i >= 0; i--)
        {
            if (i > 0 && before[i, now] == now) continue;
            parts.Add((now, i, end - i));
            (end, now) = (i, before[i, now]);
        }
        parts.Reverse();
        return parts;
    }

    private static byte[] Write(string text, List<(int Way, int Start, int Length)> parts, bool marked, int version, QrErrorCorrection level, bool gs1)
    {
        var data = new byte[QrCode.DataBytes(version, level)];
        int at = 0;
        void Put(int value, int bits)
        {
            for (int bit = bits - 1; bit >= 0; bit--, at++)
                if ((value >> bit & 1) != 0) data[at >> 3] |= (byte)(0x80 >> (at & 7));
        }
        if (marked) { Put(0b0111, 4); Put(26, 8); }
        if (gs1) Put(0b0101, 4);   // FNC1 in the first position
        foreach (var (way, start, length) in parts)
        {
            var part = text.AsSpan(start, length);
            Put(1 << way, 4);
            Put(way == Bytes ? Encoding.UTF8.GetByteCount(part) : length, LengthBits(way, version));
            switch (way)
            {
                case Digits:
                    for (; part.Length > 0; part = part[Math.Min(3, part.Length)..])
                    {
                        int count = Math.Min(3, part.Length), number = 0;
                        foreach (char c in part[..count]) number = number * 10 + c - '0';
                        Put(number, count * 3 + 1);
                    }
                    break;
                case Alphanumeric:
                    for (; part.Length > 1; part = part[2..]) Put(Letter(part[0], gs1) * 45 + Letter(part[1], gs1), 11);
                    if (part.Length > 0) Put(Letter(part[0], gs1), 6);
                    break;
                default:
                    foreach (byte b in Encoding.UTF8.GetBytes(part.ToArray())) Put(b, 8);
                    break;
            }
        }
        // The end is four zeros, or as many as there is room for, and zeros up to a whole byte. Two bytes in turn fill what is left.
        int used = (Math.Min(at + 4, data.Length * 8) + 7) / 8;
        for (int i = used; i < data.Length; i++) data[i] = (byte)((i - used) % 2 == 0 ? 0xEC : 0x11);
        return data;
    }
}

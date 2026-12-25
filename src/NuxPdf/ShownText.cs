using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using System.Text;
using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// The text that content shows, by the names of the fonts it is shown with. It is read only from content that is well formed
/// beyond question: every operator is one of the standard and has the operands that the standard gives it (ISO 32000-1, annex A). Viewers
/// read anything else in ways of their own, and what one of them shows would be missed.
/// </summary>
internal sealed class ShownText
{
    // For each operator its operands: a number, a name (/), a string (s), an array of numbers (a), one of strings and numbers
    // (t), and a name or a dictionary (p).
    private static readonly FrozenDictionary<int, string> Operators = Table(
        " b B b* B* f F f* h n S s W W* BT ET EMC BX EX q Q T*", "n G g i j J w M Tc TL Tr Ts Tw Tz", "nn d0 l m Td TD", "nnn RG rg",
        "nnnn K k v y re", "nnnnnn c cm d1 Tm", "/ gs Do cs CS ri sh MP BMC", "/p DP BDC", "an d", "/n Tf", "s Tj '", "nns \"", "t TJ", "* SC sc SCN scn");

    private static FrozenDictionary<int, string> Table(params string[] lines) => lines.Select(line => line.Split(' '))
        .SelectMany(line => line.Skip(1).Select(name => (Name: Packed(Encoding.ASCII.GetBytes(name)), Operands: line[0]))).ToFrozenDictionary(one => one.Name, one => one.Operands);

    private static int Packed(ReadOnlySpan<byte> token) =>
        token.Length switch { 1 => token[0], 2 => token[0] | token[1] << 8, 3 => token[0] | token[1] << 8 | token[2] << 16, _ => 0 };

    // More is not needed, and each takes memory.
    private const int MostSaved = 1000, MostWithin = 100, MostOperands = 40;

    /// <summary>What is shown with a font, if it has codes of two bytes.</summary>
    public sealed class Text
    {
        public readonly HashSet<int> Codes = [];
        /// <summary>The strings are no codes of two bytes, or viewers read them in different ways.</summary>
        public bool Unclear;

        // The low codes, in which most text is, are looked up faster than in a set.
        private readonly ulong[] _low = new ulong[16];

        public void Add(int code)
        {
            if (code < 1024)
            {
                if ((_low[code >> 6] & 1UL << code) != 0) return;
                _low[code >> 6] |= 1UL << code;
            }
            Codes.Add(code);
        }
    }

    /// <summary>For each name that is set as a font, what is shown with it.</summary>
    public readonly Dictionary<string, Text> ByFont = new(StringComparer.Ordinal);

    private ShownText() { }

    /// <summary>Reads content, or gives null where it is not certain what a viewer makes of it.</summary>
    /// <param name="d">The content; that of several streams with one line end between them.</param>
    /// <param name="ends">Where these line ends are. Nothing may go on over one: some viewers put a space there, and others nothing.</param>
    // These two are run once over all the content of a file, and so are compiled for speed at once.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static ShownText? Of(ReadOnlySpan<byte> d, List<int> ends)
    {
        var shown = new ShownText();
        Text? now = null;
        var saved = new Stack<Text?>();
        var within = new Stack<bool>();   // true for a dictionary
        // The operands since the last operator, each as in the table, with x for what no operator takes.
        Span<char> operands = stackalloc char[MostOperands];
        int count = 0, dictionaries = 0, end = 0;
        char array = 'a';
        string name = "";
        bool inText = false;
        for (int i = 0; i < d.Length;)
        {
            byte c = d[i];
            if (PdfParser.IsWs(c)) { i++; continue; }
            int start = i;
            char kind;
            if (c == '%')
            {
                while (i < d.Length && d[i] != '\n' && d[i] != '\r') i++;
                if (i < d.Length && GoesOver(ends, ref end, start, i + 1)) return null;
                continue;
            }
            if (c == '[')
            {
                if (within.Count == 0) array = 'a';
                else if (dictionaries == 0) array = 'x';
                within.Push(false);
                if (within.Count > MostWithin) return null;
                i++;
                continue;
            }
            if (c == '<' && i + 1 < d.Length && d[i + 1] == '<')
            {
                if (within.Count > 0 && dictionaries == 0) array = 'x';
                within.Push(true);
                dictionaries++;
                if (within.Count > MostWithin) return null;
                i += 2;
                continue;
            }
            if (c == ']')
            {
                if (!within.TryPop(out bool dictionary) || dictionary) return null;
                kind = array;
                i++;
            }
            else if (c == '>')
            {
                if (i + 1 >= d.Length || d[i + 1] != '>' || !within.TryPop(out bool dictionary) || !dictionary) return null;
                dictionaries--;
                kind = 'd';
                i += 2;
            }
            else if (c is (byte)'<' or (byte)'(')
            {
                bool counts = dictionaries == 0;
                if (counts && now is null) return null;
                if (!(c == '<' ? Hex(d, ref i, counts ? now : null) : Literal(d, ref i, counts ? now : null)) || GoesOver(ends, ref end, start, i)) return null;
                kind = 's';
            }
            else if (c == '/')
            {
                i++;
                while (i < d.Length && !PdfParser.IsWs(d[i]) && !PdfParser.IsDelim(d[i])) i++;
                if (within.Count == 0)
                {
                    // Names are short, and an escape in one is read by some viewers only.
                    if (i - start is 1 or > 200 || d[start..i].Contains((byte)'#')) return null;
                    name = NameText.Decode(d[(start + 1)..i]);
                }
                kind = '/';
            }
            // A brace, or the end of a string that did not begin.
            else if (PdfParser.IsDelim(c)) return null;
            else
            {
                while (i < d.Length && !PdfParser.IsWs(d[i]) && !PdfParser.IsDelim(d[i])) i++;
                var token = d[start..i];
                if (IsNumber(token)) kind = 'n';
                else if (token.SequenceEqual("true"u8) || token.SequenceEqual("false"u8) || token.SequenceEqual("null"u8)) kind = 'x';
                else
                {
                    int op = Packed(token);
                    if (within.Count > 0 || !Operators.TryGetValue(op, out string? takes) || !Fits(takes, operands[..count])) return null;
                    count = 0;
                    switch (op)
                    {
                        case 'B' | 'T' << 8:
                        case 'E' | 'T' << 8:
                            if (inText == (op == ('B' | 'T' << 8))) return null;
                            inText = !inText;
                            break;
                        // The standard has none of these within a text object, and what a viewer does there is its own affair.
                        case 'q' or 'Q' or 'D' | 'o' << 8 when inText: return null;
                        case 'q':
                            if (saved.Count == MostSaved) return null;
                            saved.Push(now);
                            break;
                        case 'Q':
                            if (!saved.TryPop(out now)) return null;
                            break;
                        case 'T' | 'f' << 8:
                            if (!shown.ByFont.TryGetValue(name, out now)) shown.ByFont[name] = now = new Text();
                            break;
                        case 'T' | 'j' << 8 or 'T' | 'J' << 8 or '\'' or '"' when !inText: return null;
                    }
                    continue;
                }
            }
            if (within.Count > 0)
            {
                if (dictionaries == 0 && array != 'x') array = kind switch { 'n' => array, 's' => 't', _ => 'x' };
                continue;
            }
            if (count == MostOperands) return null;
            operands[count++] = kind;
        }
        return within.Count == 0 && !inText && count == 0 ? shown : null;
    }

    private static bool Fits(string takes, ReadOnlySpan<char> operands)
    {
        if (takes == "*")
        {
            // A color, or the name of a pattern after the color it is painted in.
            if (operands.Length > 0 && operands[^1] == '/') operands = operands[..^1];
            else if (operands.Length == 0) return false;
            return operands.IndexOfAnyExcept('n') < 0;
        }
        if (takes.Length != operands.Length) return false;
        for (int i = 0; i < takes.Length; i++)
            if (operands[i] != takes[i] && !(takes[i] == 't' && operands[i] == 'a') && !(takes[i] == 'p' && operands[i] is '/' or 'd')) return false;
        return true;
    }

    // Whether what was read from one place to before another has the end of a stream in it. It is asked in the order of the content.
    private static bool GoesOver(List<int> ends, ref int next, int from, int to)
    {
        while (next < ends.Count && ends[next] < from) next++;
        return next < ends.Count && ends[next] < to;
    }

    // Digits with one sign before them and one point among them. Viewers pass over an operator with a whole number that
    // 32 bits do not hold, so none is taken that is larger, with a fraction or without, or that has more digits than such a number,
    // or more decimals than programs write. What NuxPdf writes is within this: see PdfGraphics.MaxNumber.
    private static bool IsNumber(ReadOnlySpan<byte> token)
    {
        if (token[0] is (byte)'+' or (byte)'-') token = token[1..];
        int whole = 0, decimals = 0;
        long value = 0;
        bool point = false;
        foreach (byte b in token)
        {
            if (b == '.' && !point) { point = true; continue; }
            if (b is < (byte)'0' or > (byte)'9') return false;
            if (point) decimals++;
            else (value, whole) = (value * 10 + b - '0', whole + 1);
            if (whole > 10 || decimals > 17) return false;
        }
        return whole + decimals > 0 && value <= int.MaxValue;
    }

    // The value of each hexadecimal digit, and 255 for any other byte.
    private static readonly byte[] Digits = [.. Enumerable.Range(0, 256).Select(b => char.IsAsciiHexDigit((char)b) ? Convert.ToByte(((char)b).ToString(), 16) : (byte)255)];

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool Hex(ReadOnlySpan<byte> d, ref int i, Text? to)
    {
        int digits = 0, code = 0;
        var values = Digits;
        for (i++; i < d.Length; i++)
        {
            // Four digits at a time, as nearly all of them come.
            while (digits % 4 == 0 && i + 4 < d.Length)
            {
                int a = values[d[i]], b1 = values[d[i + 1]], b2 = values[d[i + 2]], b3 = values[d[i + 3]];
                if ((a | b1 | b2 | b3) > 15) break;
                to?.Add(a << 12 | b1 << 8 | b2 << 4 | b3);
                digits += 4;
                i += 4;
            }
            byte b = d[i];
            if (b == '>')
            {
                i++;
                if (digits % 4 != 0 && to is not null) to.Unclear = true;
                return true;
            }
            if (PdfParser.IsWs(b)) continue;
            int digit = values[b];
            if (digit > 15) return false;
            code = (code << 4 | digit) & 0xFFFF;
            if (++digits % 4 == 0) to?.Add(code);
        }
        return false;
    }

    // Escapes that are not in the standard, and line ends, make a string unclear. Where it ends is clear all the same.
    private static bool Literal(ReadOnlySpan<byte> d, ref int i, Text? to)
    {
        int nest = 1, bytes = 0, code = 0;
        bool clear = true;
        for (i++; i < d.Length; i++)
        {
            int c = d[i];
            if (c == '(') nest++;
            else if (c == ')')
            {
                if (--nest == 0)
                {
                    i++;
                    if ((!clear || bytes % 2 != 0) && to is not null) to.Unclear = true;
                    return true;
                }
            }
            else if (c is '\r' or '\n') clear = false;
            else if (c == '\\')
            {
                if (++i >= d.Length) return false;
                c = d[i];
                if (c is >= '0' and <= '7')
                {
                    c -= '0';
                    for (int digits = 1; digits < 3 && i + 1 < d.Length && d[i + 1] is >= (byte)'0' and <= (byte)'7'; digits++) c = c * 8 + d[++i] - '0';
                    if (c > 255) (clear, c) = (false, 0);
                }
                else if (c is not ('(' or ')' or '\\'))
                {
                    c = c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', _ => -1 };
                    if (c < 0) (clear, c) = (false, 0);
                }
            }
            code = (code << 8 | c) & 0xFFFF;
            if (++bytes % 2 == 0) to?.Add(code);
        }
        return false;
    }
}

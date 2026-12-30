using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf.Signing;

/// <summary>
/// NUXPDF-255. Reads what follows a signed part byte by byte. Programs read a file in different ways: most go by its tables, and look through the bytes for objects as
/// soon as a table is not quite as it should be. So what was added is accepted only where every way leads to the same: whole saves, each made of objects, a table that has
/// just these objects at just these places, and the line that leads to the table. Nothing else may stand there, and nothing in it may look like a part of a file.
/// </summary>
internal sealed class AddedPart(byte[] d, PdfReader reader)
{
    private const int MostSaves = 64;
    // How many numbers a program may leave unused at the end of a table. Each makes other programs keep room for an object.
    private const int MostMissing = 1000;
    private const int LongestRemark = 200;
    // How far from the end of a file every program still finds the line that leads to its table.
    private const int EndOfAFile = 1000;

    /// <summary>A save: where it ends and its table begins, how many objects its table has to allow for and how many it says there are, the objects that something in the file has to lead to,
    /// and the number of the table where that says of itself that it is no object, or 0. Nothing may lead to that one.</summary>
    public sealed record OneSave(int End, int Table, long LeastSize, long Size, IReadOnlyList<int> Numbers, int Unnamed);

    // Each signature is followed by the saves of those after it. A save is read once for all of them.
    private readonly Dictionary<(int, long, long), (OneSave? Read, PdfException? Fault)> _read = [];
    // For the packed objects and tables of all saves together. Text packs to a fifth or a tenth of its size.
    private readonly Unpacking _unpacking = new(Math.Max(20_000_000, 10L * d.Length));

    /// <summary>The saves from a place on.</summary>
    /// <exception cref="PdfFormatException">The part is made in another way.</exception>
    public List<OneSave> Read(int from, long tableBefore, long leastSize, long signedSize)
    {
        var saves = new List<OneSave>();
        int at = from;
        while (White(ref at))
        {
            if (saves.Count == MostSaves) throw No("more saves than are looked through");
            var key = (at, tableBefore, leastSize);
            if (!_read.TryGetValue(key, out var known))
            {
                try { known = (Save(at, tableBefore, leastSize), null); }
                catch (PdfException e) { known = (null, e); }
                _read[key] = known;
            }
            var save = known.Read ?? throw known.Fault!;
            if (save.Size > Math.Max(save.LeastSize, signedSize) + MostMissing) throw No(N($"the table says that there are {save.Size} objects, and the last one is {save.LeastSize - 1}"));
            saves.Add(save);
            (at, tableBefore, leastSize) = (save.End, save.Table, save.LeastSize);
        }
        if (d.Length - d.AsSpan().LastIndexOf("startxref"u8) > EndOfAFile) throw No("the line that leads to the table is too far from the end of the file");
        return saves;
    }

    private static PdfFormatException No(string what) => new($"What was added is not made of whole saves that every program reads in the same way: {what}.");
    /// <summary>Where nothing behind a place ends a save, there is none that could be read. A file that was sent with a form of a web page can have the rest of that behind its end.</summary>
    private PdfFormatException NoObject(int at) => d.AsSpan(at).IndexOf("startxref"u8) >= 0 ? No(N($"something that is no object at byte {at}"))
        : new(N($"{d.Length - at} bytes that belong to no save stand at the end, from byte {at} on: leftovers of something that is no PDF, or a save that is damaged."));
    private static PdfFormatException NoTable() => No("the table cannot be read");
    private static string N(FormattableString text) => FormattableString.Invariant(text);

    // ---- one save ----

    private readonly record struct Row(int Number, int Type, long A, long B);

    /// <summary>What was found where it belongs. The same words at any other place are refused.</summary>
    private sealed class Belongs
    {
        public readonly HashSet<int> Words = [];
        public readonly List<(int Start, int End)> Data = [];
        /// <summary>The data of streams alone, in the order of the file.</summary>
        public readonly List<(int Start, int End)> Streams = [];
        public readonly Dictionary<int, (int End, string Kind)> Kinds = [];
    }

    private OneSave Save(int from, long tableBefore, long leastSize)
    {
        var written = new Dictionary<int, (int At, long Generation)>();
        var packed = new Dictionary<int, int[]>();
        var known = new Belongs();
        PdfDictionary trailer;
        List<Row> rows;
        int table, at = from, tables = 0, unnamed = 0;
        while (true)
        {
            if (!White(ref at)) throw No("the end of a save is missing");
            table = at;
            if (Is(at, "xref"u8))
            {
                known.Words.Add(at);
                at += 4;
                rows = Table(ref at);
                known.Words.Add(at);
                var p = new PdfParser(d, reader, at + 7);
                trailer = p.ParseObject() as PdfDictionary ?? throw No("the trailer cannot be read");
                at = p.Pos;
                break;
            }
            var (number, generation, value) = Object(ref at, known);
            if (!written.TryAdd(number, (table, generation))) throw No(N($"object {number} is there twice"));
            if (value is PdfStream { Dictionary: var says } stream && says.GetName("Type") == "XRef")
            {
                known.Kinds[table] = (at, "/XRef");
                if (generation != 0) throw NoTable();
                // The table is an object like the others: its number is that of no other one, and it has a row that leads to it.
                (rows, trailer, tables) = (Packed(stream), says, number);
                break;
            }
            if (value is PdfStream { Dictionary: var holds } pack && holds.GetName("Type") == "ObjStm")
            {
                known.Kinds[table] = (at, "/ObjStm");
                packed[number] = generation == 0 && reader.Decrypted(pack, number, 0) is PdfStream open ? Listed(open, number) : throw No(N($"packed object {number} cannot be read"));
            }
        }

        if (trailer.ContainsKey("XRefStm")) throw No("a table for old programs and another one for new ones");
        var seen = new HashSet<int>();
        int taken = 0;
        long size = trailer["Size"] is PdfNumber { IsInteger: true } stated ? stated.AsLong : throw No("the table does not say how many objects there are");
        foreach (var (number, type, a, b) in rows)
        {
            if (!seen.Add(number)) throw No(N($"the table has object {number} twice"));
            if (number >= size) throw No(N($"the table has object {number}, and says that there are only {size}"));
            if (type == 1)
            {
                if (!written.TryGetValue(number, out var place) || place.At != a) throw No(N($"the table has object {number} at byte {a}, which is not where this save has it"));
                if (place.Generation != b) throw No(N($"the table has object {number} with the generation {b}, and the object says {place.Generation}"));
            }
            if (type == 2)
            {
                if (a > int.MaxValue || !packed.TryGetValue((int)a, out int[]? list)) throw No(N($"the table has object {number} in a packed object that is not of this save"));
                if (b >= list.Length || list[b] != number) throw No(N($"the table has object {number} at a place of packed object {a} where that has another one"));
                taken++;
            }
            // Some programs write the row of the table for itself as that of an object that is not there. For a number that only tables ever had this says nothing wrong.
            if (number == tables && type == 0 && (a, b) == (0, ushort.MaxValue) && number >= leastSize) unnamed = number;
            else if (type != 1 && written.ContainsKey(number)) throw No(N($"the table does not lead to object {number}, which this save has"));
        }
        if (written.Keys.FirstOrDefault(number => !seen.Contains(number)) is var lost and > 0) throw No(N($"object {lost} is in no table"));
        if (taken != packed.Values.Sum(list => list.Length)) throw No("a packed object holds more than the table says");
        if (trailer["Prev"] is not PdfNumber { IsInteger: true } before || before.AsLong != tableBefore) throw No("the table does not lead to the one before it");
        if (size < leastSize) throw No("the table says that there are fewer objects than before");
        leastSize = Math.Max(leastSize, rows.Where(row => row.Number != tables).Select(row => row.Number + 1L).DefaultIfEmpty().Max());
        if (trailer["Root"] is not PdfRef root || reader.Trailer["Root"] is not PdfRef last || root.Number != last.Number) throw No("a save leads to another catalog");
        if (trailer.ContainsKey("Encrypt") != reader.Trailer.ContainsKey("Encrypt")) throw No("one save is protected and another is not");

        if (White(ref at) && d[at] == '%') Remark(ref at, known);
        if (!White(ref at) || !Is(at, "startxref"u8)) throw No("the line that leads to the table is missing");
        known.Words.Add(at + 5);
        at += 9;
        if (!White(ref at) || Number(ref at) != table) throw No("the last line does not lead to the table");
        if (!White(ref at) || !Is(at, "%%EOF"u8)) throw No("the end of a save is missing");
        NothingHidden(from, at, known);
        return new(at + 5, table, leastSize, size, [.. rows.Where(row => row.Type != 0 && row.Number != tables && !packed.ContainsKey(row.Number)).Select(row => row.Number)], unnamed);
    }

    /// <summary>
    /// Passes over one comment behind the table, in a line of its own, where some programs write their name. It is in letters that everybody can read, and is looked through for
    /// what may be hidden like everything else. A comment at any other place is refused.
    /// </summary>
    private void Remark(ref int at, Belongs known)
    {
        int start = at;
        while (at < d.Length && d[at] is >= (byte)' ' and <= (byte)'~') at++;
        if (at == d.Length || d[at] is not ((byte)'\n' or (byte)'\r') || d[start - 1] is not ((byte)'\n' or (byte)'\r') || at - start > LongestRemark || Is(start, "%PDF"u8) || Is(start, "%FDF"u8) || Is(start, "%!"u8)) throw Hidden(start);
        known.Data.Add((start, at));
    }

    /// <summary>An object from its number to the word that ends it.</summary>
    private (int Number, long Generation, PdfObject Value) Object(ref int at, Belongs known)
    {
        int start = at;
        if (d[at] is < (byte)'1' or > (byte)'9') throw NoObject(start);
        long number = Number(ref at);
        if (!White(ref at)) throw No("the end of a save is missing");
        long generation = Number(ref at);
        if (!White(ref at) || !Is(at, "obj"u8) || number > int.MaxValue || generation > ushort.MaxValue) throw NoObject(start);
        known.Words.Add(at);
        var p = new PdfParser(d, reader, start);
        p.ParseIndirect(out var value);
        if (value is PdfStream)
        {
            if (p.Data is not { } data || d[data.Start - 1] != '\n') throw No(N($"the stream of object {number} does not begin or end where it says"));
            known.Data.Add(data);
            known.Streams.Add(data);
            int end = data.End;
            White(ref end);
            known.Words.Add(end);
        }
        at = p.Pos;
        if (!White(ref at) || !Is(at, "endobj"u8)) throw No(N($"object {number} has no end"));
        known.Words.Add(at + 3);
        at += 6;
        return ((int)number, generation, value);
    }

    /// <summary>The numbers of the objects that a packed object holds, which stand in it one after the other and nothing between them.</summary>
    private int[] Listed(PdfStream pack, int number)
    {
        PdfFormatException Wrong() => No(N($"packed object {number} is not made of the objects that it lists"));
        if (pack.Dictionary.ContainsKey("Extends")) throw Wrong();
        byte[] data = _unpacking.Unpack(pack);
        if (pack.Dictionary["N"] is not PdfNumber { IsInteger: true, AsLong: >= 0 and var count } || pack.Dictionary["First"] is not PdfNumber { IsInteger: true, AsLong: >= 0 and var first } || first > data.Length || count > first) throw Wrong();
        var list = new (int Number, long Offset)[count];
        var inside = new AddedPart(data, reader);
        int at = 0;
        for (int i = 0; i < count; i++)
        {
            if (!inside.White(ref at)) throw Wrong();
            long one = inside.Number(ref at);
            if (one > int.MaxValue || !inside.White(ref at)) throw Wrong();
            list[i] = ((int)one, inside.Number(ref at));
        }
        if (at > first || data.AsSpan(at, (int)first - at).ContainsAnyExcept("\t\n\f\r "u8)) throw Wrong();
        at = (int)first;
        foreach (var (_, offset) in list)
        {
            if (!inside.White(ref at) || at != first + offset) throw Wrong();
            var p = new PdfParser(data, reader, at);
            p.ParseObject();
            at = p.Pos;
        }
        if (inside.White(ref at)) throw Wrong();
        inside.NoComment((int)first, data.Length, []);
        return [.. list.Select(one => one.Number)];
    }

    // ---- tables ----

    /// <summary>The rows of a table. Each has 20 bytes: a program that finds another one there looks for the objects by itself.</summary>
    private List<Row> Table(ref int at)
    {
        var list = new List<Row>();
        while (White(ref at) && !Is(at, "trailer"u8))
        {
            long first = Number(ref at);
            if (!White(ref at)) throw NoTable();
            long count = Number(ref at);
            if (first + count > int.MaxValue || count > (d.Length - at) / 20) throw NoTable();
            if (count > 0 && !White(ref at)) throw NoTable();
            for (long i = 0; i < count; i++, at += 20)
            {
                var row = d.AsSpan(at, Math.Min(20, d.Length - at));
                if (row.Length < 20 || row[..10].ContainsAnyExceptInRange((byte)'0', (byte)'9') || row[10] != ' ' || row[11..16].ContainsAnyExceptInRange((byte)'0', (byte)'9') || row[16] != ' '
                    || row[17] is not ((byte)'n' or (byte)'f') || !(row[18..].SequenceEqual(" \n"u8) || row[18..].SequenceEqual(" \r"u8) || row[18..].SequenceEqual("\r\n"u8))) throw NoTable();
                int number = at, generation = at + 11;
                list.Add(new((int)(first + i), row[17] == 'n' ? 1 : 0, Number(ref number), Number(ref generation)));
            }
        }
        return at < d.Length ? list : throw NoTable();
    }

    private List<Row> Packed(PdfStream table)
    {
        byte[] data = _unpacking.Unpack(table);
        if (table.Dictionary.GetArray("W") is not { Count: 3 } widths || widths.Items.Any(item => item is not PdfNumber { IsInteger: true, AsLong: >= 0 and <= 8 })) throw NoTable();
        int[] w = [.. widths.Items.Select(item => ((PdfNumber)item).AsInt)];
        var index = table.Dictionary.GetArray("Index") ?? new PdfArray(0, table.Dictionary.GetInt("Size"));
        if (index.Count % 2 != 0 || index.Items.Any(item => item is not PdfNumber { IsInteger: true, AsLong: >= 0 and <= int.MaxValue })) throw NoTable();
        var list = new List<Row>();
        int at = 0, width = w.Sum();
        for (int k = 0; k < index.Count; k += 2)
        {
            long first = ((PdfNumber)index[k]).AsLong, count = ((PdfNumber)index[k + 1]).AsLong;
            if (width == 0 || count > (data.Length - at) / width || first + count > int.MaxValue) throw NoTable();
            for (long i = 0; i < count; i++)
            {
                long type = w[0] == 0 ? 1 : Field(w[0]), a = Field(w[1]), b = Field(w[2]);
                if (type is < 0 or > 2 || a < 0 || b < 0) throw No("the table has an entry of a kind that is not known");
                list.Add(new((int)(first + i), (int)type, a, b));
            }
        }
        return at == data.Length ? list : throw NoTable();

        long Field(int bytes)
        {
            long value = 0;
            for (int i = 0; i < bytes; i++) value = value << 8 | data[at++];
            return value;
        }
    }

    // ---- hiding places ----

    /// <summary>
    /// Refuses the words that a file is made of wherever they do not belong: in the data of a stream, in a text or in a comment. A program that looks through the
    /// bytes for objects takes what stands there for one, and shows another document.
    /// </summary>
    private void NothingHidden(int from, int to, Belongs known)
    {
        NoComment(from, to, known.Data);
        int stream = 0;
        foreach (int at in Places("obj", from, to))
        {
            if (known.Words.Contains(at)) continue;
            while (stream < known.Streams.Count && known.Streams[stream].End <= at) stream++;
            var data = stream < known.Streams.Count ? known.Streams[stream] : (to, to);
            bool inData = at >= data.Item1 && at + 3 <= data.Item2;
            if (d.AsSpan(from, at - from).EndsWith("end"u8) || (inData ? BeginsAnObject(data.Item1, at) : AfterANumber(at))) throw Hidden(at);
        }
        foreach (int at in Places("xref", from, to))
            if (!known.Words.Contains(at) && (d.AsSpan(from, at - from).EndsWith("start"u8) || at + 4 is var next && PdfParser.IsWs(d[next]) && White(ref next) && char.IsAsciiDigit((char)d[next]))) throw Hidden(at);
        foreach (int at in Places("endstream", from, to))
            if (!known.Words.Contains(at)) throw Hidden(at);
        foreach (int at in Places("trailer", from, to))
        {
            int next = at + 7;
            if (!known.Words.Contains(at) && White(ref next) && Is(next, "<<"u8)) throw Hidden(at);
        }
        if (Places("%%EOF", from, to).FirstOrDefault(-1) is var end and >= 0) throw Hidden(end);
        // What says of itself that it is a table or a packed object is one, and says it once and plainly.
        foreach (string kind in new[] { "/XRef", "/ObjStm" })
        {
            var places = Places(kind, from, to).Where(at => PdfParser.IsWs(d[at + kind.Length]) || PdfParser.IsDelim(d[at + kind.Length])).ToList();
            foreach (var (start, (stop, its)) in known.Kinds)
                if (its == kind && places.RemoveAll(at => at >= start && at < stop) != 1) throw No(N($"the object at byte {start} does not say plainly what it is"));
            if (places.Count > 0) throw Hidden(places[0]);
        }

        // In the data of a stream, which is as long as it says and which the table leads to, only a program that puts the file together anew looks for objects. Data that is packed
        // or encrypted is as good as random, and has a digit right before these three letters once in 500 MB. That alone is no object. Everything still counts that such a program
        // could take for one: a number and white space before the word, two numbers, or a number or a comment and behind the word what a value begins with.
        bool BeginsAnObject(int start, int at)
        {
            int one = at;
            bool number = Number(ref one);
            int two = one;
            return at > start && IsWhiteToSome(d[at - 1]) && AfterANumber(at) || number && (Number(ref two) || Comment(one)) || (number || Comment(at)) && AValueAt(at + 3);

            // A number, and the white space behind it. Two have white space between them, or they are one.
            bool Number(ref int i)
            {
                int stop = i;
                while (i > start && IsWhiteToSome(d[i - 1])) i--;
                if (stop < at && i == stop) return false;
                int digits = i;
                while (i > start && char.IsAsciiDigit((char)d[i - 1])) i--;
                return i < digits;
            }

            // Whether the line before this one has a comment, behind which an object can go on.
            bool Comment(int i)
            {
                while (i > start && d[i - 1] is not ((byte)'\n' or (byte)'\r') && IsWhiteToSome(d[i - 1])) i--;
                if (i == start || d[i - 1] is not ((byte)'\n' or (byte)'\r')) return false;
                while (i > start && IsWhiteToSome(d[i - 1])) i--;
                int line = d.AsSpan(start, i - start).LastIndexOfAny((byte)'\n', (byte)'\r');
                return d.AsSpan(start + line + 1, i - start - line - 1).Contains((byte)'%');
            }
        }

        bool AValueAt(int at)
        {
            if (Is(at, "true"u8) || Is(at, "false"u8) || Is(at, "null"u8)) return true;
            int first = at;
            while (at < d.Length && IsWhiteToSome(d[at])) at++;
            if (at >= d.Length) return false;
            return d[at] switch
            {
                (byte)'(' or (byte)'[' or (byte)'/' or (byte)'%' => true,
                (byte)'<' => at + 1 < d.Length && (d[at + 1] is (byte)'<' or (byte)'>' || IsWhiteToSome(d[at + 1]) || char.IsAsciiHexDigit((char)d[at + 1])),
                // Right behind the word they would belong to it, as in "obj7".
                (byte)'+' or (byte)'-' or (byte)'.' or (>= (byte)'0' and <= (byte)'9') => at > first,
                (byte)'t' or (byte)'f' or (byte)'n' => Is(at, "true"u8) || Is(at, "false"u8) || Is(at, "null"u8),
                _ => false,
            };
        }

        // Two numbers stand before the word where an object begins. One is enough, whatever stands before that, unless the word goes on, as in "2 objects".
        bool AfterANumber(int at)
        {
            int i = at;
            while (i > from && IsWhiteToSome(d[i - 1])) i--;
            int digits = i;
            while (i > from && char.IsAsciiDigit((char)d[i - 1])) i--;
            if (i == digits) return false;
            if (!char.IsAsciiLetter((char)d[at + 3]) || Is(at + 3, "true"u8) || Is(at + 3, "false"u8) || Is(at + 3, "null"u8)) return true;
            int space = i;
            while (i > from && IsWhiteToSome(d[i - 1])) i--;
            return i < space && i > from && char.IsAsciiDigit((char)d[i - 1]);
        }
    }

    /// <summary>
    /// White space, and the four other bytes that some program takes for it when it looks for objects by itself. Found by trying every byte but the printable characters: with 80 or FF the hidden object
    /// takes the place of the right one, with 0B or A0 the right one is gone.
    /// </summary>
    private static bool IsWhiteToSome(byte b) => PdfParser.IsWs(b) || b is 0x0B or 0x80 or 0xA0 or 0xFF;

    private static PdfFormatException Hidden(int at) => No(N($"at byte {at} something is hidden that another program can take for a part of the file"));

    private IEnumerable<int> Places(string word, int from, int to)
    {
        byte[] bytes = System.Text.Encoding.ASCII.GetBytes(word);
        for (int at = from; at < to; at++)
        {
            int next = d.AsSpan(at, to - at).IndexOf(bytes);
            if (next < 0) yield break;
            yield return at += next;
        }
    }

    /// <summary>Refuses a comment, which can hold anything, and a byte 0 where white space stands.</summary>
    private void NoComment(int from, int to, List<(int Start, int End)> data)
    {
        int stream = 0;
        for (int i = from; i < to; i++)
        {
            if (stream < data.Count && i == data[stream].Start) i = data[stream++].End;
            if (i >= to) return;
            switch (d[i])
            {
                case (byte)'%' or 0: throw Hidden(i);
                case (byte)'(':
                    for (int depth = 1; depth > 0 && ++i < to;)
                        if (d[i] == '\\') i++;
                        else if (d[i] == '(') depth++;
                        else if (d[i] == ')') depth--;
                    break;
                case (byte)'<' when i + 1 < to && d[i + 1] == '<': i++; break;
                case (byte)'<':
                    while (++i < to && d[i] != '>') if (!char.IsAsciiHexDigit((char)d[i]) && d[i] is not ((byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t')) throw Hidden(i);
                    break;
            }
        }
    }

    // ---- bytes ----

    private bool Is(int at, ReadOnlySpan<byte> word) => d.AsSpan(at).StartsWith(word);

    /// <summary>Passes over white space. A comment is none: some programs find things in it.</summary>
    private bool White(ref int at)
    {
        while (at < d.Length && PdfParser.IsWs(d[at])) at++;
        return at < d.Length;
    }

    /// <summary>A number of digits alone, as every program reads it.</summary>
    private long Number(ref int at)
    {
        int start = at;
        long value = 0;
        while (at < d.Length && char.IsAsciiDigit((char)d[at]) && at - start < 18) value = value * 10 + d[at++] - '0';
        return at > start && (at == d.Length || !char.IsAsciiDigit((char)d[at])) ? value : throw No(N($"a number should stand at byte {start}"));
    }
}

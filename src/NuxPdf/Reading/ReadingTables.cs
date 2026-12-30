using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;

namespace NuxPdf.Reading;

/// <summary>
/// What the glyph numbers of a collection for Chinese, Japanese or Korean stand for. A file can name such a collection and give nothing
/// else. The tables come from Adobe's data: see tools/gen_reading_tables.py and THIRD-PARTY-NOTICES.md. Each is unpacked when the first file
/// asks for it, and then kept for all: 65 KB to 260 KB, and up to 1.6 MB more where the way back is needed. All of them together are 7 MB.
/// </summary>
internal sealed class GlyphCollection
{
    private readonly char[] _characters;
    private readonly Dictionary<int, string> _several = [];
    private readonly Lazy<Dictionary<string, int>> _numbers;

    private static readonly Dictionary<string, Lazy<GlyphCollection>> All =
        new[] { "CNS1", "GB1", "Japan1", "Korea1", "KR" }.ToDictionary(name => name, name => new Lazy<GlyphCollection>(() => new GlyphCollection(ReadingTables.Unpacked(name))), StringComparer.Ordinal);

    /// <summary>The collection of a name such as Japan1, or null for another name.</summary>
    public static GlyphCollection? Of(string? ordering) => ordering is not null && All.TryGetValue(ordering, out var table) ? table.Value : null;

    /// <summary>Whether the table was unpacked, for the tests.</summary>
    internal static bool IsLoaded(string ordering) => All[ordering].IsValueCreated;

    private GlyphCollection(byte[] d)
    {
        int count = BinaryPrimitives.ReadInt32BigEndian(d), several = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(4));
        _characters = new char[count];
        int before = 0;
        for (int i = 0; i < count; i++) _characters[i] = (char)(before = before + (d[8 + i] | d[8 + count + i] << 8) & 0xFFFF);
        for (int at = 8 + 2 * count; several-- > 0;)
        {
            var units = new char[d[at + 2]];
            for (int k = 0; k < units.Length; k++) units[k] = (char)BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at + 3 + 2 * k));
            _several[BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at))] = new string(units);
            at += 3 + 2 * units.Length;
        }
        _numbers = new(() =>
        {
            var numbers = new Dictionary<string, int>(count, StringComparer.Ordinal);
            for (int i = 0; i < count; i++) if (TextOf(i) is { } text) numbers.TryAdd(text, i);
            return numbers;
        });
    }

    /// <summary>What a glyph stands for, or null.</summary>
    public string? TextOf(int number) =>
        _several.TryGetValue(number, out string? text) ? text : number >= 0 && number < _characters.Length && _characters[number] != 0 ? _characters[number].ToString() : null;

    /// <summary>The first glyph that stands for a text, or -1.</summary>
    public int NumberOf(string text) => _numbers.Value.GetValueOrDefault(text, -1);
}

/// <summary>Names of glyphs that are not in the short list of <see cref="GlyphNames"/>, and the widths of the two standard fonts for signs. Unpacked when a file needs them, 0.8 MB.</summary>
internal static class ReadingTables
{
    private static readonly Lazy<(Dictionary<string, string> Names, Dictionary<string, int[]> Widths)> Table = new(Read);

    internal static bool IsLoaded => Table.IsValueCreated;

    /// <summary>What the glyph of a name shows, or null.</summary>
    public static string? TextOf(string name) => Table.Value.Names.GetValueOrDefault(name);

    /// <summary>The width of a code of Symbol or ZapfDingbats, in thousandths of an em, or 0 where it has none.</summary>
    public static int WidthOf(string font, int code) => code is >= 32 and < 256 ? Table.Value.Widths[font][code - 32] : 0;

    private static (Dictionary<string, string>, Dictionary<string, int[]>) Read()
    {
        var names = new Dictionary<string, string>(4400, StringComparer.Ordinal);
        var widths = new Dictionary<string, int[]>(StringComparer.Ordinal);
        foreach (string line in System.Text.Encoding.ASCII.GetString(Unpacked("names")).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int at = line.IndexOf(';');
            if (line[0] == '=') widths[line[1..at]] = [.. line[(at + 1)..].Split(' ').Select(one => int.Parse(one, CultureInfo.InvariantCulture))];
            else names[line[..at]] = string.Concat(line[(at + 1)..].Split(' ').Select(one => ((char)ushort.Parse(one, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)).ToString()));
        }
        return (names, widths);
    }

    internal static byte[] Unpacked(string name)
    {
        using var packed = typeof(ReadingTables).Assembly.GetManifestResourceStream($"NuxPdf.Reading.{name}.bin")!;
        using var plain = new MemoryStream();
        using (var unpack = new ZLibStream(packed, CompressionMode.Decompress)) unpack.CopyTo(plain);
        return plain.ToArray();
    }
}

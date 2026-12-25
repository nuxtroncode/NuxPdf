using System.Buffers.Binary;
using System.Text;
using NuxPdf;
using NuxPdf.Fonts;
using Xunit;
using static TestSupport;

/// <summary>What kerning costs, whatever the text and whatever the font (NUXPDF-171).</summary>
public static class KerningCostTests
{
    /// <summary>The kerning of a font file, and how many glyphs the font has.</summary>
    private static (KerningData Kerning, int Glyphs) Of(byte[] font)
    {
        (int, int)? Table(string tag)
        {
            for (int i = 0; i < BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4)); i++)
            {
                var record = font.AsSpan(12 + 16 * i, 16);
                if (Encoding.ASCII.GetString(record[..4]) == tag) return (BinaryPrimitives.ReadInt32BigEndian(record[8..]), BinaryPrimitives.ReadInt32BigEndian(record[12..]));
            }
            return null;
        }
        return (new KerningData(font, Table("GPOS"), Table("kern")), BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(Table("maxp")!.Value.Item1 + 4)));
    }

    private static byte[] WithKerning() => File.ReadAllBytes(Asset("DejaVuSans.ttf"));

    [Fact]
    public static void AFaceDoesNotKeepEveryPairItIsAskedFor()
    {
        var (kerning, glyphs) = Of(WithKerning());
        True(glyphs > 1000, "glyphs");
        kerning.Get(1, 2);
        // It was 113 MB, much of it held as long as the face, and the built-in faces are there as long as the program.
        var (_, bytes) = ThreadCpu.Cost(() => { for (int left = 0; left < 1000; left++) for (int right = 0; right < 1000; right++) kerning.Get(left, right); });
        True(bytes < 1 << 20, $"a million different pairs allocated {bytes:N0} bytes");
    }

    private static KerningData Legacy(IReadOnlyList<(uint Pair, short Value)> pairs)
    {
        var kern = new byte[18 + 6 * pairs.Count];
        BinaryPrimitives.WriteUInt16BigEndian(kern.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(kern.AsSpan(6), (ushort)(kern.Length - 4));
        BinaryPrimitives.WriteUInt16BigEndian(kern.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16BigEndian(kern.AsSpan(10), (ushort)pairs.Count);
        for (int i = 0; i < pairs.Count; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(kern.AsSpan(18 + 6 * i), pairs[i].Pair);
            BinaryPrimitives.WriteInt16BigEndian(kern.AsSpan(22 + 6 * i), pairs[i].Value);
        }
        return new KerningData(kern, null, (0, kern.Length));
    }

    [Fact]
    public static void ALegacyTableIsReadInAnyOrderAndTheLastOfAPairCounts()
    {
        var kerning = Legacy([(0xFFFF_FFFF, 5), (0x0002_0003, -7), (0, 9), (0x0002_0003, -8), (0x0002_0001, 1), (0x0002_0003, -9)]);
        Equal("5 -9 9 1 0 0", string.Join(' ', new[] { (0xFFFF, 0xFFFF), (2, 3), (0, 0), (2, 1), (2, 2), (3, 2) }.Select(pair => kerning.Get(pair.Item1, pair.Item2))));
        True(!kerning.IsEmpty && Legacy([]).IsEmpty, "a table without pairs is no kerning");
    }

    [Fact]
    public static void NoChoiceOfPairsMakesALegacyTableSlow()
    {
        // 56,900 pairs, which a hash table with room for them had in one place: 1.4 s to load, and 84 microseconds a letter.
        double Seconds(uint apart)
        {
            var pairs = Enumerable.Range(0, 56_900).Select(i => ((uint)i * apart, (short)-50)).ToList();
            double least = double.MaxValue;
            for (int round = 0; round < 3; round++) least = Math.Min(least, ThreadCpu.Cost(() =>
            {
                var kerning = Legacy(pairs);
                for (int i = 0; i < 5000; i++) Equal(-50, kerning.Get((int)(pairs[^(i + 1)].Item1 >> 16), (int)(pairs[^(i + 1)].Item1 & 0xFFFF)));
            }).Seconds);
            return least;
        }
        double ordinary = Seconds(1), chosen = Seconds(75_431);
        InTime(chosen <= 10 * Math.Max(ordinary, 1 / 64.0), $"pairs chosen to be in one place took {chosen:0.000} s and others {ordinary:0.000}");
    }

    /// <summary>One feature of lookups that are all the same table, of subtables that are all the same one: it kerns glyph 1 with itself by -50.</summary>
    private static byte[] SharedSubtables(int lookups, int subtables, int length)
    {
        var table = new byte[length];
        int at = 0;
        void Put(params int[] values) { foreach (int value in values) { BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(at), (ushort)value); at += 2; } }
        int features = 24 + 2 * lookups;
        Put(1, 0, 0, 10, features, 1, 0x6B65, 0x726E, 8, 0, lookups);
        for (int i = 0; i < lookups; i++) Put(i);
        at = features;
        Put(lookups);
        for (int i = 0; i < lookups; i++) Put(2 + 2 * lookups);
        Put(2, 0, subtables);
        for (int i = 0; i < subtables; i++) Put(6 + 2 * subtables);
        Put(1, 12, 4, 0, 1, 18, 1, 1, 1, 1, 1, 0xFFCE); // format 1, coverage at 12, advance, one set at 18; the coverage; the set
        return table;
    }

    [Fact]
    public static void AFontMayNameOnlySoManySubtablesOfPairs()
    {
        byte[] Font(int lookups, int subtables) => HostileFiles.WithTable(TestFonts.Small(), "GPOS", SharedSubtables(lookups, subtables, 250_000));
        // Within a lookup the first subtable with the pair counts, and the lookups are added up.
        var (kerning, _) = Of(Font(32, 32));
        Equal(32 * -50, kerning.Get(1, 1));
        Equal(0, kerning.Get(1, 2));
        foreach (byte[] font in new[] { Font(25, 41), Font(1, 1025), Font(349, 349) })
        {
            string reason = Assert.Throws<PdfNotSupportedException>(() => PdfFontFace.FromBytes(font)).Message;
            True(reason.Contains("more than 1,024 subtables of kerning pairs"), reason);
            Assert.Throws<PdfNotSupportedException>(() => new PdfFontCollection().AddBytes(font));
        }
    }

    [Fact]
    public static async Task ManyThreadsGetTheKerningOfTheirOwnPairs()
    {
        byte[] font = WithKerning();
        var (kerning, _) = Of(font);
        // Each of these from a table that was asked for nothing else, so that nothing it keeps can be wrong.
        const int glyphs = 300;
        var expected = new int[glyphs * glyphs];
        for (int left = 0; left < glyphs; left++)
        {
            var fresh = Of(font).Kerning;
            for (int right = 0; right < glyphs; right++) expected[left * glyphs + right] = fresh.Get(left, right);
        }
        True(expected.Count(value => value != 0) > 500 && expected.Distinct().Count() > 5, "pairs that are kerned");
        await Task.WhenAll(Enumerable.Range(0, 8).Select(seed => Task.Run(() =>
        {
            var random = new Random(seed);
            for (int i = 0; i < 300_000; i++)
            {
                // Half of them among few pairs, which are found again, and half among more than are kept.
                int left = random.Next(i % 2 == 0 ? 60 : glyphs), right = random.Next(i % 2 == 0 ? 60 : glyphs);
                int got = kerning.Get(left, right);
                if (got != expected[left * glyphs + right]) throw new Exception($"glyphs {left} and {right}: {got} and not {expected[left * glyphs + right]}");
            }
        })));
    }

    /// <summary>
    /// A kept pair answers only for itself. Of 50,000 pairs that differ in one glyph, a face keeps 16,384, so whatever place
    /// a pair has, it shares it with others that have the same first glyph, or the same second one.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void APairThatTookThePlaceOfAnotherAnswersOnlyForItself(bool sameSecond)
    {
        const int count = 50_000, other = 7;
        static short Value(int glyph) => (short)(glyph * 7919 % 30011 - 15000);
        var kern = new byte[18 + 6 * count];
        BinaryPrimitives.WriteUInt16BigEndian(kern.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(kern.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16BigEndian(kern.AsSpan(10), count);
        for (int i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(kern.AsSpan(18 + 6 * i), (ushort)(sameSecond ? i : other));
            BinaryPrimitives.WriteUInt16BigEndian(kern.AsSpan(20 + 6 * i), (ushort)(sameSecond ? other : i));
            BinaryPrimitives.WriteInt16BigEndian(kern.AsSpan(22 + 6 * i), Value(i));
        }
        var kerning = new KerningData(kern, null, (0, kern.Length));
        int wrong = 0;
        // Up, down, and in steps: each pair is asked for after another has had its place.
        foreach (int step in new[] { 1, count - 1, 7919 })
            for (int k = 0, i = 0; k < count; k++, i = (i + step) % count)
                if ((sameSecond ? kerning.Get(i, other) : kerning.Get(other, i)) != Value(i)) wrong++;
        Assert.True(wrong == 0, $"{wrong} of {3 * count} pairs had the value of another pair");
    }
}

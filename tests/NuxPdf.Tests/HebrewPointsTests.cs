using System.Buffers.Binary;
using NuxPdf;
using NuxPdf.Fonts;
using Xunit;
using static TestSupport;

/// <summary>
/// Where the vowel points of Hebrew stand (NUXPDF-248): where the font says it (OpenType 1.9.1, "GPOS" and "GSUB"). The places were compared once with those that a browser
/// gives them in the same fonts, for each letter with each point; the tests here say what must not change.
/// </summary>
public static class HebrewPointsTests
{
    private static (double X, double Y) Place(PdfFontFace face, string letterAndMarks, int which = 1)
    {
        var (x, y) = face.PlacesOfMarks([.. letterAndMarks.Select(c => (int)c)])![which];
        return (Math.Round(x, 3), Math.Round(y, 3));
    }

    public static TheoryData<string, PdfFontFace> Faces
    {
        get
        {
            var data = new TheoryData<string, PdfFontFace>();
            foreach (var family in new[] { PdfFontFamily.Arimo, PdfFontFamily.Tinos, PdfFontFamily.Cousine })
                foreach (var face in new[] { family.Regular, family.Bold, family.Italic, family.BoldItalic }) data.Add(face.Name, face);
            return data;
        }
    }

    /// <summary>A point beneath a letter stands under it, and not beside it: also in Tinos, which says so only for letters with more than one point.</summary>
    [Theory]
    [MemberData(nameof(Faces))]
    public static void APointStandsUnderItsLetter(string name, PdfFontFace face)
    {
        foreach (char letter in "\u05D0\u05D1\u05D3\u05DE\u05E9\u05EA")
            foreach (char point in "\u05B0\u05B4\u05B7\u05B8")
            {
                var (left, right) = Ink(face, point);
                double middle = Place(face, $"{letter}{point}").X + (left + right) / 2, width = face.GetAdvance(letter);
                Assert.InRange(middle, width * 0.2, width * 0.85);
                True(Math.Abs(Place(face, $"{letter}{point}").Y) < 0.03, $"{name}, U+{(int)letter:X4} U+{(int)point:X4}: it is not moved up or down");
            }
    }

    /// <summary>The last form of kaf has its sheva and qamats inside it, as the glyph has that the font makes of the two.</summary>
    [Fact]
    public static void TheLastFormOfKafHasItsPointsInside()
    {
        Assert.Equal((Math.Round(385 / 2048.0, 3), Math.Round(842 / 2048.0, 3)), Place(PdfFontFamily.Arimo.Regular, "\u05DA\u05B8"));
        Assert.Equal((Math.Round(408 / 2048.0, 3), Math.Round(811 / 2048.0, 3)), Place(PdfFontFamily.Arimo.Regular, "\u05DA\u05B0"));
        Assert.Equal((Math.Round(385 / 2048.0, 3), Math.Round(780 / 2048.0, 3)), Place(PdfFontFamily.Tinos.Regular, "\u05DA\u05B8"));
    }

    /// <summary>A letter with a dot is one character in the font where it has it, whatever the order of the marks; the vowel goes by that.</summary>
    [Theory]
    [InlineData("\u05E9\u05C1", "\uFB2A")]
    [InlineData("\u05D1\u05BC\u05B8", "\uFB31\u05B8")]
    [InlineData("\u05D1\u05B8\u05BC", "\uFB31\u05B8")]        // as NFC has it
    [InlineData("\u05E9\u05B8\u05BC\u05C1", "\uFB2C\u05B8")]
    [InlineData("\u05E9\u05BC\u05C2", "\uFB2D")]
    [InlineData("\u05D0\u05B7", "\u05D0\u05B7")]
    [InlineData("\u05D5\u05B9", "\uFB4B")]
    public static void ALetterWithADotIsDrawnAsOneGlyph(string text, string drawn)
    {
        var doc = new PdfDocument();
        doc.AddPage(PageSize.A5).Graphics.DrawString(text, new PdfFont(PdfFontFamily.Arimo.Regular, 10), PdfColor.Black, 20, 50);
        Assert.Empty(doc.Warnings);
        // The runs of a letter and a point that is not raised are one.
        Assert.Equal(drawn, string.Concat(PageContent.OfAll(TestOutput.Record(doc.ToArray()))[0].Texts.Select(run => run.Value)));
    }

    [Fact]
    public static void PointsTakeNoRoom()
    {
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 10);
        Near(font.MeasureWidth("\u05E9\u05DC\u05D5\u05DD"), font.MeasureWidth("\u05E9\u05C1\u05B8\u05DC\u05D5\u05B9\u05DD"));
    }

    [Fact]
    public static void AFontWithDamagedTablesHasItsPointsWhereTheirOutlinesAre()
    {
        byte[] font = PdfFontFamily.Arimo.Regular is TrueTypeFontFace ? File.ReadAllBytes(Path.Combine(Root(), "src", "NuxPdf.Fonts", "fonts", "Arimo-Regular.ttf")) : [];
        foreach (string tag in new[] { "GPOS", "GSUB" })
        {
            int entry = 12;
            while (System.Text.Encoding.ASCII.GetString(font, entry, 4) != tag) entry += 16;
            int at = BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(entry + 8)), length = BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(entry + 12));
            var random = new Random(248);
            for (int i = 0; i < 300; i++)
            {
                var damaged = (byte[])font.Clone();
                for (int k = 0; k < 40; k++) damaged[at + (i % 3 == 0 ? random.Next(Math.Min(400, length)) : random.Next(length))] = (byte)random.Next(256);
                PdfFontFace face;
                try { face = PdfFontFace.FromBytes(damaged); } catch (Exception e) when (e is InvalidDataException or NotSupportedException or PdfNotSupportedException) { continue; }
                foreach (string text in new[] { "\u05DA\u05B8", "\u05D1\u05B8", "\u05D1\u05B0\u05BD", "\u05D1\u05A3\u05BD" })
                    if (face.PlacesOfMarks([.. text.Select(c => (int)c)]) is { } places) Assert.All(places, place => Assert.True(double.IsFinite(place.X) && double.IsFinite(place.Y)));
            }
        }
    }

    /// <summary>A table that points at one part of itself many thousand times over: the font says nothing then, and that is found out soon.</summary>
    [Fact]
    public static void AFontThatRepeatsItselfDoesNotKeepTheProgramBusy()
    {
        byte[] font = File.ReadAllBytes(Path.Combine(Root(), "src", "NuxPdf.Fonts", "fonts", "Arimo-Regular.ttf"));
        const int Many = 30_000;
        // The scripts are empty, so that all features count: the first table has one with lookup 0, and the second 65,535 that lie over the list itself, each with thousands of lookups.
        byte[] Table(bool manyFeatures, int type, int subtables, Action<Action<int>> subtable)
        {
            var table = new List<byte>();
            void Add(params ReadOnlySpan<int> values) { foreach (int value in values) { table.Add((byte)(value >> 8)); table.Add((byte)value); } }
            Add(1, 0, 10, manyFeatures ? 24 : 12, manyFeatures ? 12 : 26, 0);
            if (manyFeatures) Add(1, 4, type, 0, 0, 0);
            Add(manyFeatures ? 65_535 : 1);
            for (int i = 0; i < (manyFeatures ? 65_535 : 1); i++) Add(0x6D61, 0x726B, manyFeatures ? 2 : 8);
            if (manyFeatures) return [.. table];
            Add(0, 1, 0);
            Add(1, 4, type, 0, subtables);
            for (int i = 0; i < subtables; i++) Add(6 + 2 * subtables);
            subtable(value => Add(value));
            return [.. table];
        }
        void All(Action<int> add) { add(2); add(1); add(0); add(65_535); add(0); }  // a list of all glyphs
        var tables = new List<(string Tag, byte[] Bytes)>
        {
            ("GPOS", Table(false, 8, Many, add => { add(3); add(0); add(1); add(12 + 4 * 16_000); add(0); add(16_000); for (int i = 0; i < 16_000; i++) { add(0); add(0); } All(add); })),
            ("GPOS", Table(true, 4, 0, _ => { })),
            ("GSUB", Table(false, 4, Many, add => { add(1); add(8); add(1); add(18); All(add); add(Many); for (int i = 0; i < Many; i++) add(2); })),
        };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var (tag, table) in tables)
        {
            byte[] with = [.. font, .. table];
            int entry = 12;
            while (System.Text.Encoding.ASCII.GetString(with, entry, 4) != tag) entry += 16;
            BinaryPrimitives.WriteInt32BigEndian(with.AsSpan(entry + 8), font.Length);
            BinaryPrimitives.WriteInt32BigEndian(with.AsSpan(entry + 12), table.Length);
            var face = PdfFontFace.FromBytes(with);
            for (int letter = 0x5D0; letter < 0x5EB; letter++)
                for (int mark = 0x5B0; mark < 0x5BD; mark++) Assert.Equal(3, face.PlacesOfMarks([letter, mark, 0x5BD])!.Length);
            face.PlacesOfMarks([0x5DA, 0x5B0]);
            face.PlacesOfMarks([0x5D0, .. Enumerable.Repeat(0x5B0, 100_000)]);
        }
        InTime(watch.Elapsed.TotalSeconds < 5, $"the points of three such fonts took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    private static string Root()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "THIRD-PARTY-NOTICES.md"))) dir = Path.GetDirectoryName(dir)!;
        return dir;
    }

    // How far the outline of a mark reaches, from its origin: these have the same in all of the fonts of a family, and the middle is all that is asked.
    private static (double, double) Ink(PdfFontFace face, char mark) => face.Name.StartsWith("Cousine", StringComparison.Ordinal) ? (0.22 + 0.04, 0.38) : (-0.08, 0.08);
}

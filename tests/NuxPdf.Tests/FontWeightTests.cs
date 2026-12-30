using System.Buffers.Binary;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A font with all weights in one file is drawn in its regular weight, and bold text in its own bold (NUXPDF-272). The font is
/// made by <see cref="VariableFont"/>, where the expected numbers are worked out.
/// </summary>
public static class FontWeightTests
{
    private const string Text = "AV \u00C1A";

    private static TrueTypeFontFace Face(Dictionary<string, byte[]>? tables = null) => (TrueTypeFontFace)PdfFontFace.FromBytes(VariableFont.File(tables ?? VariableFont.Tables()));
    private static TrueTypeFontFace BoldOf(PdfFontFace face) => (TrueTypeFontFace)new PdfFontFamily(face).Bold;

    private static int S16(byte[] d, int at) => BinaryPrimitives.ReadInt16BigEndian(d.AsSpan(at));
    private static int U16(byte[] d, int at) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at));
    private static int U32(byte[] d, int at) => (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(at));

    private static byte[] Words(params int[] numbers) => numbers.SelectMany(n => new[] { (byte)(n >> 8), (byte)n }).ToArray();

    /// <summary>What an embedded font says, read apart from the library.</summary>
    private sealed class Embedded(byte[] d)
    {
        public Dictionary<string, (int At, int Length)> Tables { get; } = Enumerable.Range(0, U16(d, 4)).Select(i => 12 + 16 * i)
            .ToDictionary(at => System.Text.Encoding.ASCII.GetString(d, at, 4), at => (U32(d, at + 8), U32(d, at + 12)));

        public (int Width, int Left) Width(int glyph)
        {
            Equal(VariableFont.Glyphs, U16(d, Tables["hhea"].At + 34), "each glyph has a width of its own:");
            return (U16(d, Tables["hmtx"].At + 4 * glyph), S16(d, Tables["hmtx"].At + 4 * glyph + 2));
        }

        public (int, int, int, int) FontBox => (S16(d, Tables["head"].At + 36), S16(d, Tables["head"].At + 38), S16(d, Tables["head"].At + 40), S16(d, Tables["head"].At + 42));

        private int At(int glyph) => Tables["glyf"].At + U32(d, Tables["loca"].At + 4 * glyph);
        public int LengthOf(int glyph) => U32(d, Tables["loca"].At + 4 * glyph + 4) - U32(d, Tables["loca"].At + 4 * glyph);
        public (int, int, int, int) Box(int glyph) => (S16(d, At(glyph) + 2), S16(d, At(glyph) + 4), S16(d, At(glyph) + 6), S16(d, At(glyph) + 8));

        /// <summary>The points of a glyph with one contour.</summary>
        public (int X, int Y)[] Points(int glyph)
        {
            int p = At(glyph);
            Equal(1, S16(d, p), "contours:");
            int count = U16(d, p + 10) + 1;
            Equal(0, U16(d, p + 12), "bytes of instructions:");
            p += 14;
            var flags = new List<byte>();
            while (flags.Count < count)
            {
                byte flag = d[p++];
                flags.Add(flag);
                if ((flag & 8) != 0) for (int again = d[p++]; again > 0; again--) flags.Add(flag);
            }
            int[] Read(int isShort, int same)
            {
                var values = new int[count];
                for (int i = 0, value = 0; i < count; values[i++] = value)
                    if ((flags[i] & isShort) != 0) value += (flags[i] & same) != 0 ? d[p++] : -d[p++];
                    else if ((flags[i] & same) == 0) { value += S16(d, p); p += 2; }
                return values;
            }
            return Read(2, 16).Zip(Read(4, 32)).ToArray();
        }

        /// <summary>The place of the second of two parts that are placed in bytes.</summary>
        public int SecondPart(int glyph)
        {
            int p = At(glyph) + 10;
            Assert.Equal((0x22, VariableFont.A, 2, VariableFont.V), (U16(d, p), U16(d, p + 2), U16(d, p + 6), U16(d, p + 8)));
            return (sbyte)d[p + 10];
        }
    }

    private static Embedded Subset(TrueTypeFontFace face) => new(face.BuildSubset(Enumerable.Range(0, VariableFont.Glyphs)).Program);

    // ---- what is drawn --------------------------------------------------------------------------

    [Fact]
    public static void NormalTextHasTheRegularWeightAndBoldTextTheFontsOwnBold()
    {
        var regular = Face();
        var bold = BoldOf(regular);
        Assert.Equal(("RodSans-Regular", "RodSans-Bold"), (regular.Name, bold.Name));
        True(regular.WeightProblem is null && bold.WeightProblem is null, "both weights are read");
        Assert.Same(bold, BoldOf(regular));

        // Half of the change in regular, eight tenths in bold.
        foreach (var (face, right, top, moved, width, space) in new[] { (regular, 300, 800, 70, 400, 280), (bold, 360, 740, 82, 460, 298) })
        {
            var font = Subset(face);
            Assert.Equal([(100, 0), (100, 700), (right, 700), (right, 0)], font.Points(VariableFont.A));
            Assert.Equal([(100, 0), (100, top), (200, top), (200, 0)], font.Points(VariableFont.V));
            Equal(moved, font.SecondPart(VariableFont.Composite), "the V in \u00C1:");
            Assert.Equal((100, 0, Math.Max(right, 200 + moved), top), font.Box(VariableFont.Composite));
            Assert.Equal((100, 0, Math.Max(right, 200 + moved), top), font.FontBox);
            Equal(0, font.LengthOf(VariableFont.Space), "the space:");
            Assert.Equal([(500, 0), (space, 0), (width, 100), (300, 100), (width, 100)], Enumerable.Range(0, VariableFont.Glyphs).Select(font.Width));
            // A static font: nothing of the weights, and no instructions, which are for the stored outlines.
            Assert.Equal(["glyf", "head", "hhea", "hmtx", "loca", "maxp"], font.Tables.Keys.Order(StringComparer.Ordinal));
            Assert.Equal((width / 1000.0, 0.3, space / 1000.0), (face.GetAdvance('A'), face.GetAdvance('V'), face.GetAdvance(' ')));
        }
        // Kerning, the heights of a line and of capital letters.
        Assert.Equal((-0.1, -0.13), (regular.GetKerning('A', 'V'), bold.GetKerning('A', 'V')));
        Assert.Equal((0.85, 0.225, 0.88, 0.24), (regular.Ascent, regular.Descent, bold.Ascent, bold.Descent));
    }

    /// <summary>A point that the font does not name moves with the named ones before and after it, by its place between them on each axis.</summary>
    [Fact]
    public static void PointsThatAreNotNamedFollowTheirNeighbors()
    {
        // Six points: the first, the third and the fifth are named, and go 40, 200 and 100 to the right at the weight 900, half of that in regular.
        int[] x = [0, 50, 100, 150, 100, -20];
        var outline = new List<byte> { 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5, 0, 0, 1, 1, 1, 1, 1, 1 };
        for (int i = 0; i < 6; i++) Add(x[i] - (i == 0 ? 0 : x[i - 1]));
        for (int i = 0; i < 6; i++) Add(i == 0 ? 0 : 100);
        var tables = VariableFont.Tables();
        VariableFont.Parts(tables, "loca", "glyf", [[], [], outline.ToArray(), [], []]);
        tables["gvar"] = VariableFont.Gvar(1, [0x2000], [[], [], VariableFont.Changes([(0xA000, [0x4000], [3, 2, 0, 2, 2, 0x42, 0, 40, 0, 200, 0, 100, 0x82])]), [], []]);
        Assert.Equal(
        [
            (20, 0),
            (110, 100),    // in the middle of two that go 20 and 100: 60
            (200, 200),
            (150, 300),    // its two neighbors are in one place and go different ways: it stays
            (150, 400),
            (0, 500),      // outside the two: as the nearer one, 20
        ], Subset(Face(tables)).Points(VariableFont.A));

        void Add(int number) => outline.AddRange([(byte)(number >> 8), (byte)number]);
    }

    /// <summary>The fonts of a PDF: the name without the letters of the subset, the widths by glyph, and the descriptor.</summary>
    private static Dictionary<string, (Dictionary<int, double> Widths, PdfDictionary Descriptor)> FontsIn(byte[] pdf)
    {
        var fonts = new Dictionary<string, (Dictionary<int, double>, PdfDictionary)>();
        var doc = PdfDocument.Open(pdf, new PdfOpenOptions { Strict = true });
        foreach (var page in doc.Pages)
            foreach (var (_, value) in page.Dictionary.GetDict("Resources")?.GetDict("Font")?.Entries ?? [])
            {
                if (((PdfDictionary)value.Resolve()).Get("DescendantFonts") is not PdfArray of) continue;
                var font = (PdfDictionary)of.Items[0].Resolve();
                var widths = new Dictionary<int, double>();
                var w = ((PdfArray)font.Get("W")!).Items;
                for (int i = 0; i < w.Count; i += 2) widths[(int)((PdfNumber)w[i].Resolve()).Value] = ((PdfNumber)((PdfArray)w[i + 1].Resolve()).Items[0]).Value;
                fonts[font.GetName("BaseFont")![7..]] = (widths, font.GetDict("FontDescriptor")!);
            }
        return fonts;
    }

    [Fact]
    public static void ADocumentHasTwoRealFontsAndNoThickenedOne()
    {
        var doc = new Document { Font = new PdfFontFamily(Face()) };
        doc.AddSection().AddParagraph(Text + " ").AddBold(Text);
        byte[] pdf = TestOutput.Record(doc.ToArray());
        Assert.Empty(doc.Warnings);
        var fonts = FontsIn(pdf);
        Assert.Equal(["RodSans-Bold", "RodSans-Regular"], fonts.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((400, 460), (fonts["RodSans-Regular"].Widths[VariableFont.A], fonts["RodSans-Bold"].Widths[VariableFont.A]));
        // What the PDF says of the font as a whole: its box and its heights are those of the weight.
        Assert.Equal([100.0, 0, 300, 800], ((PdfArray)fonts["RodSans-Regular"].Descriptor.Get("FontBBox")!).Items.Select(n => ((PdfNumber)n).Value));
        Assert.Equal([100.0, 0, 360, 740], ((PdfArray)fonts["RodSans-Bold"].Descriptor.Get("FontBBox")!).Items.Select(n => ((PdfNumber)n).Value));
        Assert.Equal((850, -240, 710, 716), (Number("RodSans-Regular", "Ascent"), Number("RodSans-Bold", "Descent"), Number("RodSans-Regular", "CapHeight"), Number("RodSans-Bold", "CapHeight")));
        Assert.DoesNotContain(" 2 Tr", ContentOf(PdfDocument.Open(pdf).Pages[0]));

        double Number(string font, string key) => ((PdfNumber)fonts[font].Descriptor.Get(key)!).Value;
    }

    [Fact]
    public static void TheOneFileCanBeGivenTwiceAndAnItalicFileHasItsBoldToo()
    {
        var upright = Face();
        var slanted = Face(VariableFont.Tables(italic: true));
        var family = new PdfFontFamily(upright, upright, slanted, slanted);
        Assert.Equal(["RodSans-Regular", "RodSans-Bold", "RodSans-Italic", "RodSans-BoldItalic"], new[] { family.Regular, family.Bold, family.Italic, family.BoldItalic }.Select(face => face.Name));
        family = new PdfFontFamily(upright, italic: slanted);
        Equal("RodSans-BoldItalic", family.BoldItalic.Name);
        Assert.Equal((false, false), (family.Resolve(true, true).FakeBold, family.Resolve(true, true).FakeItalic));
        // Without an italic file bold italic is the real bold, slanted.
        Assert.Equal(("RodSans-Bold", false, true), Named(new PdfFontFamily(upright).Resolve(true, true)));
        // A file of its own for bold comes first.
        Equal("Arimo-Bold", new PdfFontFamily(upright, PdfFontFamily.Arimo.Bold).Bold.Name);
        // The bold face has kerning as the regular one has.
        True(!new PdfFontFamily(upright.WithKerning(false)).Bold.Kerning && new PdfFontFamily(upright).Bold.Kerning, "kerning of the bold face");
    }

    private static (string, bool, bool) Named((PdfFontFace Face, bool Bold, bool Italic) one) => (one.Face.Name, one.Bold, one.Italic);

    [Theory]
    [InlineData(100, 100, 900, 400, 700)]
    [InlineData(100, 400, 900, 400, 700)]
    [InlineData(500, 500, 800, 500, 700)]
    [InlineData(100, 100, 650, 400, 650)]
    [InlineData(100, 100, 599, 400, 0)]    // not semi-bold: bold is imitated
    [InlineData(100, 200, 300, 300, 0)]
    [InlineData(700, 700, 900, 700, 0)]    // nothing heavier than regular
    [InlineData(400, 400, 400, 400, 0)]
    public static void TheWeightIsTheNearestTheFontHas(double least, double stored, double most, int regular, int bold)
    {
        var face = Face(VariableFont.Tables(least: least, stored: stored, most: most, names: false));
        // A font without names for its weights gets the number behind its own name, except at the weight that is stored.
        Equal("RodSans-Thin" + (regular == stored ? "" : $"-wght{regular}"), face.Name);
        Equal(bold > 0, face.HasBoldInFile, "a bold face in the file:");
        if (bold > 0) Equal($"RodSans-Thin-wght{bold}", BoldOf(face).Name);
        Equal(bold == 0, new PdfFontFamily(face).Resolve(true, false).FakeBold, "imitated:");
        // A font collection says the same without loading it.
        var described = Assert.Single(FontFileReader.Describe(new FontBytes.InMemory(VariableFont.File(VariableFont.Tables(least: least, stored: stored, most: most)))));
        Assert.Equal((regular, bold), (described.Weight, described.Bold));
    }

    [Fact]
    public static void WhereTheStoredOutlinesAreTheRegularOnesTheyAreUsedAsTheyAre()
    {
        var tables = VariableFont.Tables(stored: 400);
        var face = Face(tables);
        var without = Face(tables.Where(one => one.Key != "fvar").ToDictionary());
        Assert.Equal(without.BuildSubset([2, 3, 4]).Program, face.BuildSubset([2, 3, 4]).Program);
        Equal("RodSans-Bold", BoldOf(face).Name);
        // Without an axis of weight there is nothing to choose.
        tables["fvar"][16] = (byte)'x';
        Assert.Equal((false, null), (Face(tables).HasBoldInFile, Face(tables).WeightProblem));
        Equal("RodSans-Thin", Face(tables).Name);
    }

    /// <summary>Where the stored outlines are the regular ones, damage would only show when a bold text comes: it is looked for before.</summary>
    [Fact]
    public static void ABoldThatCannotBeReadIsKnownBeforeItIsAskedFor()
    {
        var tables = VariableFont.Tables(stored: 400);
        tables.Remove("gvar");
        var face = Face(tables);
        Assert.Contains("no 'gvar' table", face.WeightProblem);
        True(!face.HasBoldInFile, "no bold is promised");
    }

    /// <summary>An axis of width beside that of weight, stored narrow: the text has the normal width.</summary>
    [Fact]
    public static void TheWidthIsTheNormalOneWhateverIsStored()
    {
        var tables = VariableFont.Tables();
        foreach (string tag in new[] { "avar", "HVAR", "MVAR", "GDEF", "GPOS" }) tables.Remove(tag);
        tables["fvar"] = [.. Words(1, 0, 16, 2, 2, 20, 0, 12),
            .. "wght"u8, .. Words(100, 0, 100, 0, 900, 0, 0, 300),
            .. "wdth"u8, .. Words(50, 0, 50, 0, 150, 0, 0, 301)];
        // At the full width each of the four points of the A, and the second one its width goes by, is 80 further to the right. 100 is halfway.
        byte[] wider = VariableFont.Changes([(0xA000, [0, 0x4000], [0, 7, 80, 80, 80, 80, 0, 80, 0, 0, 0x87])]);
        tables["gvar"] = VariableFont.Gvar(2, [0, 0x2000], [[], [], wider, [], []]);
        var face = Face(tables);
        Assert.Equal([(140, 0), (140, 700), (240, 700), (240, 0)], Subset(face).Points(VariableFont.A));
        Equal(0.34, face.GetAdvance('A'), "the width of the A:");
    }

    [Fact]
    public static void AFontCollectionHasBothWeightsUnderOneName()
    {
        var fonts = new PdfFontCollection().AddBytes(VariableFont.File(VariableFont.Tables())).AddBytes(VariableFont.File(VariableFont.Tables(italic: true)));
        var family = fonts.GetFamily("Rod Sans");
        Assert.Equal(["RodSans-Regular", "RodSans-Bold", "RodSans-Italic", "RodSans-BoldItalic"], new[] { family.Regular, family.Bold, family.Italic, family.BoldItalic }.Select(face => face.Name));
        True(!fonts.GetFont("Rod Sans", 12, bold: true).SyntheticBold, "bold is real");
        Equal("RodSans-Bold", fonts.GetFace("Rod Sans", bold: true).Name);
        // Beside a black face of the family the bold in the file is still the nearest, and beside a bold one of 600 too.
        fonts.AddBytes(TestFonts.Renamed(TestFonts.BuiltIn("Arimo-Bold"), "Rod Sans Black", "Regular", 900, typographicFamily: "Rod Sans", typographicStyle: "Black"));
        Equal("RodSans-Bold", fonts.GetFamily("Rod Sans").Bold.Name);
        // A face that is nearer than what the file has comes first.
        var light = new PdfFontCollection().AddBytes(VariableFont.File(VariableFont.Tables(most: 620, names: false)))
            .AddBytes(TestFonts.Renamed(TestFonts.BuiltIn("Arimo-Bold"), "Rod Sans", "Bold", 700, typographicFamily: "Rod Sans"));
        Equal("RodSans-Bold", light.GetFamily("Rod Sans").Bold.Name);
        light = new PdfFontCollection().AddBytes(VariableFont.File(VariableFont.Tables(most: 620, names: false)));
        Equal("RodSans-Thin-wght620", light.GetFamily("Rod Sans").Bold.Name);
    }

    [Fact]
    public static void AsAFallbackFontItHasBothWeightsAndDrawnTextTakesTheFaceItIsGiven()
    {
        var own = Face(VariableFont.Tables(family: "Rod Two"));
        var doc = new Document { Font = new PdfFontFamily(Face()).WithFallback(PdfFontFamily.Arimo) };
        doc.AddSection().AddParagraph("A b ").AddBold("A b");
        var fonts = FontsIn(TestOutput.Record(doc.ToArray()));
        Assert.Equal(["Arimo-Bold", "Arimo-Regular", "RodSans-Bold", "RodSans-Regular"], fonts.Keys.Order(StringComparer.Ordinal));
        var only = PdfFontFace.FromBytes(TestFonts.WithCharacters(TestFonts.BuiltIn("Arimo-Regular"), "Only B", "B "));
        doc = new Document { Font = new PdfFontFamily(only).WithFallback(new PdfFontFamily(own)) };
        doc.AddSection().AddParagraph("BA ").AddBold("BA");
        Assert.Equal(["OnlyB-Regular", "RodTwo-Bold", "RodTwo-Regular"], FontsIn(TestOutput.Record(doc.ToArray())).Keys.Order(StringComparer.Ordinal));

        // Text that is drawn is in the face that is given, thickened where the program says so: nothing looks for a bold one.
        var pdf = new PdfDocument();
        var g = pdf.AddPage(PageSize.Letter).Graphics;
        g.DrawText("AV", new PdfFont(own, 12) { SyntheticBold = true }, PdfColor.Black, new PdfRect(72, 72, 200, 100));
        g.DrawString("BA", (new PdfFont(only, 12) { SyntheticBold = true }).WithFallback(own), PdfColor.Black, 72, 200);
        Assert.Equal(["OnlyB-Regular", "RodTwo-Regular"], FontsIn(TestOutput.Record(pdf.ToArray())).Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public static void AFormFieldPdfAAndAMergeHaveTheWeightToo()
    {
        var face = Face(VariableFont.Tables(ascii: true));
        True(face.CanBeTypedIn, "people can type in it");
        var typed = (PdfStream)face.ForTyping(out int left).GetDict("FontDescriptor")!.Get("FontFile2")!;
        Assert.Equal((0, (400, 100)), (left, new Embedded(typed.Decode()).Width(VariableFont.A)));

        var doc = new Document { Font = new PdfFontFamily(face), PdfA = PdfALevel.A2u, Title = "Weights", Language = "en" };
        doc.AddSection().AddParagraph("Ab ").AddBold("Ab");
        byte[] made = TestOutput.Record(doc.ToArray());
        Assert.Empty(doc.Warnings);

        // Two documents with one face have one font of each weight together.
        var other = new Document { Font = new PdfFontFamily(face) };
        other.AddSection().AddParagraph("V").AddBold("V");
        var merged = PdfDocument.Merge(doc.Render(), other.Render());
        Assert.Equal(["RodSans-Bold", "RodSans-Regular"], FontsIn(TestOutput.Record(merged.ToArray())).Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["RodSans-Bold", "RodSans-Regular"], FontsIn(TestOutput.Record(PdfDocument.Merge(PdfDocument.Open(made), PdfDocument.Open(other.ToArray())).ToArray())).Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public static void TextInColumnsDividedWordsAndPicturesHaveTheWeightToo()
    {
        var fonts = new PdfFontCollection().AddBytes(VariableFont.File(VariableFont.Tables(ascii: true)));
        var doc = new Document { Font = fonts.GetFamily("Rod Sans") };
        var section = doc.AddSection();
        var columns = section.AddColumns(3);
        columns.AddParagraph("Aaaaaaaaaaaaaaaaaaaaaaaa\U000000ADbbbbbbbbbbbbbbbbbbbbbbb ").AddBold("Aaaaaaaaaaaaaaaaaaaaaaaa\U000000ADbbbbbbbbbbbbbbbbbbbbb");
        section.AddImage(PdfImage.FromBytes("<svg xmlns='http://www.w3.org/2000/svg' width='200' height='40'><text x='5' y='20' font-family='Rod Sans'>A<tspan font-weight='700'>A</tspan></text></svg>"u8.ToArray(), new PdfImageOptions { Fonts = fonts }), 200);
        byte[] pdf = TestOutput.Record(doc.ToArray());
        Assert.Empty(doc.Warnings);
        Assert.Equal(["RodSans-Bold", "RodSans-Regular"], FontsIn(pdf).Keys.Order(StringComparer.Ordinal));
        Assert.Equal(2, FontPrograms(pdf).Count);
        var page = PdfDocument.Open(pdf).Pages[0];
        var picture = (PdfStream)Assert.Single(page.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries).Value.Resolve();
        string drawn = ContentOf(page) + System.Text.Encoding.Latin1.GetString(picture.Decode());
        Assert.Contains(" Tj", System.Text.Encoding.Latin1.GetString(picture.Decode()));
        Assert.DoesNotContain(" 2 Tr", drawn);
    }

    [Fact]
    public static void WithoutTheTableOfWidthsTheyComeFromTheOutlines()
    {
        var tables = VariableFont.Tables();
        tables.Remove("HVAR");
        var face = Face(tables);
        Assert.Equal([0.28, 0.4, 0.3, 0.4], " AV\u00C1".Select(c => face.GetAdvance(c)));
        Assert.Equal([0.298, 0.46, 0.3, 0.46], " AV\u00C1".Select(c => BoldOf(face).GetAdvance(c)));
        // The other tables that a font need not have: nothing changes then, and there is no warning.
        foreach (string tag in new[] { "MVAR", "GDEF", "GPOS", "avar", "name", "post", "OS/2" })
        {
            tables = VariableFont.Tables();
            tables.Remove(tag);
            face = Face(tables);
            True(face.WeightProblem is null && face.HasBoldInFile, $"without {tag}");
            Equal(tag == "avar" ? 0.375 : 0.4, face.GetAdvance('A'), $"without {tag}:");
            Equal(tag == "GPOS" ? 0 : tag == "GDEF" ? -0.05 : tag == "avar" ? -0.087 : -0.1, face.GetKerning('A', 'V'), $"without {tag}, kerning:");
            Equal(tag is "MVAR" or "OS/2" ? 0.8 : tag == "avar" ? 0.838 : 0.85, face.Ascent, $"without {tag}, height:");
        }
        // The heights of OS/2 are not those of hhea, which the lines go by: then the changes are not for these.
        tables = VariableFont.Tables();
        tables["OS/2"][69] ^= 1;
        Equal(0.8, Face(tables).Ascent);
    }

    [Fact]
    public static void AFontWithPostScriptOutlinesInOneFileIsRefusedWithWhatToUse()
    {
        var tables = VariableFont.Tables();
        tables.Remove("glyf");
        tables["CFF2"] = [2, 0, 5, 0, 0];
        byte[] file = VariableFont.File(tables, 0x4F54544F);
        const string message = "It holds all weights of the font in one file with PostScript outlines (CFF2), which NuxPdf does not read. Use the font's TrueType file (.ttf), with all weights or with one, or its .otf file for one weight, such as Regular.";
        Assert.Equal(message, Assert.Throws<PdfNotSupportedException>(() => PdfFontFace.FromBytes(file)).Message);
        Assert.EndsWith(message, Assert.Throws<PdfNotSupportedException>(() => new PdfFontCollection().AddBytes(file)).Message);
    }

    // ---- what cannot be read --------------------------------------------------------------------

    private static string WarningOf(byte[] file, string font)
    {
        var face = PdfFontFace.FromBytes(file);
        var doc = new Document { Font = new PdfFontFamily(face) };
        doc.AddSection().AddParagraph("A ").AddBold("A");
        doc.AddSection().AddParagraph("V");
        byte[] pdf = TestOutput.Record(doc.ToArray());
        var warning = Assert.Single(doc.Warnings);
        Assert.Equal((LayoutWarningKind.FontWeightNotDrawn, 1, null), (warning.Kind, warning.PageNumber, warning.Source));
        Equal(font, Assert.Single(FontsIn(pdf)).Key);
        Assert.Contains(" 2 Tr", ContentOf(PdfDocument.Open(pdf).Pages[0]));

        // The same in a font collection, which does not promise a bold face that is not there.
        var family = new PdfFontCollection().AddBytes(file).GetFamily("Rod Sans");
        True(family.Resolve(true, false).FakeBold, "bold is imitated");
        // For text that is drawn, once for the document, though the file is loaded twice.
        var drawn = new PdfDocument();
        var g = drawn.AddPage(PageSize.Letter).Graphics;
        g.DrawString("A", new PdfFont(face, 12), PdfColor.Black, 72, 72);
        g.DrawString("V", new PdfFont(family.Regular, 12), PdfColor.Black, 72, 90);
        drawn.ToArray();
        var one = Assert.Single(drawn.Warnings);
        Assert.Equal((PdfWarningKind.FontWeightNotDrawn, warning.Message, false), (one.Kind, one.Message, one.IsRepair));
        return warning.Message;
    }

    [Fact]
    public static void AFontWhoseWeightsCannotBeReadIsDrawnAsStoredWithAWarning()
    {
        Assert.Equal("The font RodSans-Thin holds all its weights in one file, and NuxPdf cannot read them: The font has axes and no 'gvar' table that says how its outlines change along them. "
            + "It is drawn in the weight its outlines are stored in, which may be the thinnest, and bold text is imitated by thickening. "
            + "Use the font's file for one weight, such as Regular, and its Bold file as the bold face (PdfFontFamily.FromFiles).", WarningOf(VariableFont.With("gvar", _ => null), "RodSans-Thin"));
        static byte[] Set(byte[] table, int at, params byte[] to) { to.CopyTo(table, at); return table; }
        foreach (var (tag, change, found) in new (string, Func<byte[], byte[]?>, string)[]
        {
            ("fvar", t => t[..30], "The font's 'fvar' table"),
            ("fvar", t => Set(t, 0, 0, 2), "The font's 'fvar' table is damaged: its version is 2"),
            ("fvar", t => Set(t, 8, 0, 65), "'fvar' table is damaged: it claims 65 axes. A font of more than 64 is not read."),
            ("fvar", t => Set(t, 10, 0, 19), "its axes are 19 bytes long."),
            ("fvar", t => Set(t, 20, 0x7F), "the default of an axis lies outside its range."),
            ("avar", t => t[..20], "The font's 'avar' table"),
            ("avar", t => Set(t, 0, 0, 2), "'avar' table is damaged: its version is 2"),
            ("gvar", t => t[..18], "The font's 'gvar' table"),
            ("gvar", t => t[..^4], "'gvar' table is damaged: what it has for glyph 5 does not lie after what it has for the one before, or lies outside the table."),
            ("gvar", t => Set(t, 5, 2), "it is made for another number of axes or glyphs than the font has."),
            ("gvar", t => Set(t, 13, 4), "it is made for another number of axes or glyphs than the font has."),
            ("gvar", t => Set(t, 24, 0x7F), "what it has for glyph 1 does not lie after what it has for the one before"),
            ("HVAR", t => t[..40], "The font's 'HVAR' table"),
            ("HVAR", t => Set(t, 32, 0, 2), "'HVAR' table is damaged: it is made for another number of axes than the font has."),
            ("HVAR", t => Set(t, 44, 0, 0, 0x20, 0), "a part claims 8,192 columns. At most 4,096 are read."),
            ("MVAR", t => Set(t, 7, 4), "'MVAR' table is damaged: its records are 4 bytes long."),
            ("MVAR", t => t[..^1], "The font's 'MVAR' table"),
            ("GDEF", t => t[..^1], "The font's 'GDEF' table"),
        })
        {
            string message = WarningOf(VariableFont.With(tag, change), "RodSans-Thin");
            True(message.Contains(found, StringComparison.Ordinal), $"{tag}: expected \"{found}\" in: {message}");
        }
        // A table of widths that names a place for each glyph lies outside the table.
        Assert.Contains("'HVAR' table", WarningOf(VariableFont.With("HVAR", t => Set(t, 8, 0, 0, 0, 90)), "RodSans-Thin"));
    }

    [Fact]
    public static void OneDamagedGlyphStaysAsStoredWithAWarningWhenTheDocumentIsSaved()
    {
        // The A names a shared place that is not there.
        byte[] damaged = VariableFont.With("gvar", t => { int at = Find(t); t[at] = 0x20; t[at + 1] = 9; return t; });
        static int Find(byte[] t) { int at = U32(t, 16) + U32(t, 20 + 4 * VariableFont.A) + 4 + 2; Equal(0xA000, U16(t, at)); return at; }
        var face = PdfFontFace.FromBytes(damaged);
        var doc = new Document { Font = new PdfFontFamily(face) };
        doc.AddSection().AddParagraph("V");
        doc.AddSection().AddParagraph("VA");
        doc.Render();
        Assert.Empty(doc.Warnings);   // it is found when the outlines are made
        byte[] pdf = TestOutput.Record(doc.ToArray());
        var warning = Assert.Single(doc.Warnings);
        Assert.Equal((LayoutWarningKind.FontWeightNotDrawn, 1), (warning.Kind, warning.PageNumber));
        const string message = "The font RodSans-Regular holds all its weights in one file, and what it has for one glyph is damaged or costs more than NuxPdf reads. "
            + "The rest of the text has the right weight, and these are drawn in the weight they are stored in, which may be the thinnest. "
            + "Use the font's file for one weight, such as Regular, and its Bold file as the bold face (PdfFontFamily.FromFiles).";
        Equal(message, warning.Message);
        var program = new Embedded(FontPrograms(pdf)[0].Decode());
        Assert.Equal([(100, 0), (100, 700), (200, 700), (200, 0)], program.Points(VariableFont.A));
        Assert.Equal([(100, 0), (100, 800), (200, 800), (200, 0)], program.Points(VariableFont.V));

        // Drawn on a page: listed at the first save, and once.
        var drawn = new PdfDocument();
        drawn.AddPage(PageSize.Letter);
        drawn.AddPage(PageSize.Letter).Graphics.DrawString("AV", new PdfFont(face, 12), PdfColor.Black, 72, 72);
        Assert.Empty(drawn.Warnings);
        drawn.ToArray();
        drawn.ToArray();
        Assert.Equal((PdfWarningKind.FontWeightNotDrawn, message), Assert.Single(drawn.Warnings.Select(w => (w.Kind, w.Message))));
        // Nothing of the A is used: nothing is said.
        var other = new PdfDocument();
        other.AddPage(PageSize.Letter).Graphics.DrawString("V", new PdfFont(face, 12), PdfColor.Black, 72, 72);
        other.ToArray();
        Assert.Empty(other.Warnings);
    }

    /// <summary>Loads, registers, draws in both weights and saves. The two ways to a font say the same of it.</summary>
    private static void Use(byte[] file, string what, string tag)
    {
        try
        {
            PdfFontFace? face = null;
            var refused = Record.Exception(() => face = PdfFontFace.FromBytes(file));
            PdfFontFamily? family = null;
            var refusedHere = Record.Exception(() => family = new PdfFontCollection().AddBytes(file).GetFamily("Rod Sans"));
            True(refused is null or PdfNotSupportedException, $"{what}: {refused}");
            // A font whose name is damaged is known by another one, or in a collection by none.
            if (tag == "name" && refusedHere is PdfNotSupportedException or PdfFontNotFoundException) (refusedHere, family) = (null, new PdfFontFamily(face!));
            Equal(refused is null, refusedHere is null, $"{what}: loaded and registered: {refused?.Message} {refusedHere?.Message}");
            if (refused is not null) return;
            Equal(face!.HasBoldInFile, !family!.Resolve(true, false).FakeBold, $"{what}: a bold face:");
            var doc = new Document { Font = family };
            doc.AddSection().AddParagraph(Text + " ").AddBold(Text);
            doc.ToArray();
        }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException) { throw new Exception($"{what}: {e}"); }
    }

    /// <summary>Each table cut short at every place, and every byte of it changed to several others.</summary>
    [Theory]
    [InlineData("fvar")]
    [InlineData("avar")]
    [InlineData("gvar")]
    [InlineData("HVAR")]
    [InlineData("MVAR")]
    [InlineData("GDEF")]
    [InlineData("GPOS")]
    [InlineData("glyf")]
    [InlineData("name")]
    public static void NoDamageOfATableStopsTheDocument(string tag)
    {
        int length = VariableFont.Tables()[tag].Length;
        for (int cut = 0; cut < length; cut++) Use(VariableFont.With(tag, t => t[..cut]), $"{tag} cut at {cut}", tag);
        for (int at = 0; at < length; at++)
            foreach (int to in new[] { 0, 0x7F, 0xFF })
                Use(VariableFont.With(tag, t => { if (t[at] == to) t[at] ^= 0x20; else t[at] = (byte)to; return t; }), $"{tag}, byte {at} to {to}", tag);
        var random = new Random(tag.Length * 7 + tag[0]);
        for (int i = 0; i < 150; i++)
            Use(VariableFont.With(tag, t => { for (int k = random.Next(2, 9); k > 0; k--) t[random.Next(t.Length)] = (byte)random.Next(256); return t; }), $"{tag}, round {i}", tag);
    }

    // ---- what a file can cost -------------------------------------------------------------------

    /// <summary>
    /// A few bytes for each glyph say that it has thousands of points, or that they move many times over. What is spent on it ends at a
    /// limit: of the points that are written with one set of changes for a glyph, and of the points that are moved with many.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    public static void AFontMadeToCostMuchEndsAtTheLimit(int sets)
    {
        const int glyphs = 60, points = 20_000;
        var tables = VariableFont.Tables(ascii: true);
        byte[] outline = ManyPoints(points);
        // Each set moves every point by nothing, 64 points in a byte.
        byte[] nothing = [0, .. Enumerable.Repeat((byte)0xBF, 2 * ((points + 4 + 63) / 64))];
        byte[] costly = VariableFont.Changes(Enumerable.Range(0, sets).Select(_ => (0xA000, new[] { 0x4000 }, nothing)).ToArray());
        VariableFont.Parts(tables, "loca", "glyf", [.. Enumerable.Repeat(Array.Empty<byte>(), 2), .. Enumerable.Repeat(outline, glyphs - 2)]);
        tables["gvar"] = VariableFont.Gvar(1, [0x2000], [.. Enumerable.Repeat(Array.Empty<byte>(), 2), .. Enumerable.Repeat(costly, glyphs - 2)]);
        tables.Remove("HVAR");
        BinaryPrimitives.WriteUInt16BigEndian(tables["maxp"].AsSpan(4), glyphs);
        BinaryPrimitives.WriteUInt16BigEndian(tables["hhea"].AsSpan(34), 1);
        // A character for each glyph.
        BinaryPrimitives.WriteUInt32BigEndian(tables["cmap"].AsSpan(16), 0);
        int n = U32(tables["cmap"], 24);
        for (int i = 0; i < n; i++) BinaryPrimitives.WriteUInt32BigEndian(tables["cmap"].AsSpan(28 + 12 * i + 8), (uint)Math.Min(i, glyphs - 1));
        byte[] file = VariableFont.File(tables);

        var pdf = new PdfDocument();
        var (seconds, bytes) = ThreadCpu.Cost(() =>
        {
            var face = PdfFontFace.FromBytes(file);
            string all = string.Concat(Enumerable.Range(0x21, 90).Select(c => (char)c));
            pdf.AddPage(PageSize.Letter).Graphics.DrawString(all, new PdfFont(face, 5), PdfColor.Black, 20, 72);
            pdf.ToArray();
        });
        var warning = Assert.Single(pdf.Warnings, w => w.Kind == PdfWarningKind.FontWeightNotDrawn);
        int stayed = int.Parse(System.Text.RegularExpressions.Regex.Match(warning.Message, "what it has for ([0-9]+) glyphs is damaged or costs more").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        // 65,536 points are written of a small file: three glyphs. Of 20 million points that move, 19 glyphs take a million each.
        Equal(glyphs - 2 - (sets == 1 ? 3 : 19), stayed, "glyphs left as they are stored:");
        True(bytes < 150_000_000, $"a file of {file.Length:N0} bytes took {bytes:N0} bytes of memory");
        InTime(seconds < 5, $"a file of {file.Length:N0} bytes took {seconds:F1} s");
    }

    /// <summary>
    /// Whether a mark lies beside its letter goes by its outline at the weight. That outline can have 65,535 points that move 4,095 times over,
    /// in a file of 27 KB: it is made once for a face, however many marks there are, and different ones count together. The same for one that has only the points.
    /// </summary>
    [Theory]
    [InlineData(4095, 100, 1)]
    [InlineData(4095, 100, 100)]
    [InlineData(0, 10_000, 1)]
    public static void MarksThatCostMuchEndAtALimitForTheFace(int sets, int marks, int different)
    {
        const int points = 65_535;
        var tables = VariableFont.Tables(ascii: true);
        byte[] nothing = [0, .. Enumerable.Repeat((byte)0xBF, 2 * ((points + 4 + 63) / 64))];
        // Every set of changes takes the same bytes: each says that it has none of its own, and the data is what all share.
        var costly = new List<byte> { (byte)(sets >> 8), (byte)sets, (byte)((4 + 6 * sets) >> 8), (byte)(4 + 6 * sets) };
        for (int i = 0; i < sets; i++) costly.AddRange([0, 0, 0xA0, 0, 0x40, 0]);
        costly.AddRange(nothing);
        VariableFont.Parts(tables, "loca", "glyf", [.. Enumerable.Repeat(Array.Empty<byte>(), 4), .. Enumerable.Repeat(ManyPoints(points), different)]);
        tables["gvar"] = VariableFont.Gvar(1, [0x2000], [[], [], [], [], .. Enumerable.Repeat(sets == 0 ? [] : costly.ToArray(), different)]);
        BinaryPrimitives.WriteUInt16BigEndian(tables["maxp"].AsSpan(4), (ushort)(4 + different));
        tables["hmtx"] = [.. tables["hmtx"], .. new byte[2 * different]];
        // The last group of the character map, that of the composite glyph, becomes the accents from the grave one on.
        int last = tables["cmap"].Length - 12;
        BinaryPrimitives.WriteUInt32BigEndian(tables["cmap"].AsSpan(last), 0x300);
        BinaryPrimitives.WriteUInt32BigEndian(tables["cmap"].AsSpan(last + 4), (uint)(0x300 + different - 1));
        byte[] file = VariableFont.File(tables);

        var (seconds, _) = ThreadCpu.Cost(() =>
        {
            var pdf = new PdfDocument();
            pdf.AddPage(PageSize.Letter).Graphics.DrawString(string.Concat(Enumerable.Range(0, marks).Select(i => "A" + (char)(0x300 + i % different))), new PdfFont(PdfFontFace.FromBytes(file), 5), PdfColor.Black, 20, 72);
            Assert.NotEmpty(pdf.Warnings);
        });
        InTime(seconds < 3, $"{marks:N0} marks in a file of {file.Length:N0} bytes took {seconds:F1} s");
    }

    /// <summary>A mark that is stored beside its letter and lies on it at the weight: the answer stays the same, however often it is asked for.</summary>
    [Fact]
    public static void WhereAMarkLiesAtTheWeightIsKept()
    {
        var tables = VariableFont.Tables();
        // The bar of the V, in place of the \u00C1, becomes the acute accent: 800 further to the left at the boldest weight: 400 in regular. Its middle is stored at 150.
        int last = tables["cmap"].Length - 12;
        for (int i = 0; i < 3; i++) BinaryPrimitives.WriteUInt32BigEndian(tables["cmap"].AsSpan(last + 4 * i), i < 2 ? 0x301u : VariableFont.V);
        byte[] left = VariableFont.Changes([(0xA000, [0x4000], [0, 0x43, 0xFC, 0xE0, 0xFC, 0xE0, 0xFC, 0xE0, 0xFC, 0xE0, 0x83, 0x87])]);
        tables["gvar"] = VariableFont.Gvar(1, [0x2000], [[], [], [], left, []]);
        var pdf = new PdfDocument();
        var font = new PdfFont(PdfFontFace.FromBytes(VariableFont.File(tables)), 5);
        // More than the 65,536 points that are made of a small file, at four for each mark.
        pdf.AddPage(PageSize.Letter).Graphics.DrawString(string.Concat(Enumerable.Repeat("A\u0301", 20_000)), font, PdfColor.Black, 20, 72);
        Assert.Empty(pdf.Warnings);
        tables.Remove("gvar");
        pdf = new PdfDocument();
        pdf.AddPage(PageSize.Letter).Graphics.DrawString("A\u0301", new PdfFont(PdfFontFace.FromBytes(VariableFont.File(tables)), 5), PdfColor.Black, 20, 72);
        // The accent has a width of its own in this font, and takes none on a letter.
        Equal(0.0, PdfFontFace.FromBytes(VariableFont.File(tables)).GetAdvance(0x301), "its width:");
        // In the weight that is stored it lies beside the letter, and is put on it.
        Assert.DoesNotContain(pdf.Warnings, w => w.Kind == PdfWarningKind.MissingCharacter);
        Assert.Contains(PageContent.OfAll(pdf.ToArray())[0].Texts, text => text.Rise != 0);
    }

    /// <summary>An outline of many points in one place: each point is a flag that says that nothing moves, repeated 256 times.</summary>
    private static byte[] ManyPoints(int points)
    {
        var outline = new List<byte> { 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, (byte)((points - 1) >> 8), (byte)(points - 1), 0, 0 };
        for (int left = points; left > 0; left -= 256) outline.AddRange([0x39, (byte)(Math.Min(left, 256) - 1)]);
        if (outline.Count % 2 != 0) outline.Add(0);
        return outline.ToArray();
    }

    /// <summary>
    /// Without a table of widths, a glyph that costs too much can use up what may be spent on widths. The glyphs after it keep the
    /// width they are stored with, so they keep the outline too, and the warning counts them. One before it has both at the weight.
    /// </summary>
    [Fact]
    public static void AGlyphWhoseWidthIsNotReadKeepsItsStoredOutlineToo()
    {
        const int points = 60_000;
        var tables = VariableFont.Tables();
        tables.Remove("HVAR");
        byte[] glyf = tables["glyf"], gvar = tables["gvar"];
        byte[] Piece(int glyph) => glyf[U32(tables["loca"], 4 * glyph)..U32(tables["loca"], 4 * glyph + 4)];
        byte[] Change(int glyph) => gvar[(U32(gvar, 16) + U32(gvar, 20 + 4 * glyph))..(U32(gvar, 16) + U32(gvar, 24 + 4 * glyph))];
        byte[] nothing = [0, .. Enumerable.Repeat((byte)0xBF, 2 * ((points + 4 + 63) / 64))];
        byte[] a = Piece(VariableFont.A), v = Piece(VariableFont.V), changeA = Change(VariableFont.A), changeV = Change(VariableFont.V), space = Change(VariableFont.Space);
        VariableFont.Parts(tables, "loca", "glyf", [[], [], a, v, ManyPoints(points)]);
        tables["gvar"] = VariableFont.Gvar(1, [0x2000], [[], space, changeA, changeV, VariableFont.Changes(Enumerable.Range(0, 400).Select(_ => (0xA000, new[] { 0x4000 }, nothing)).ToArray())]);
        var face = PdfFontFace.FromBytes(VariableFont.File(tables));
        Equal(0.3, face.GetAdvance('V'));
        Equal(0.3, face.GetAdvance('\u00C1'));   // it costs too much
        Equal(0.3, face.GetAdvance('A'));        // 0.4 at the weight, but nothing is left to spend
        var pdf = new PdfDocument();
        pdf.AddPage(PageSize.Letter).Graphics.DrawString("VA", new PdfFont(face, 12), PdfColor.Black, 72, 72);
        var program = new Embedded(FontPrograms(TestOutput.Record(pdf.ToArray()))[0].Decode());
        Assert.Equal([(100, 0), (100, 800), (200, 800), (200, 0)], program.Points(VariableFont.V));
        Assert.Equal([(100, 0), (100, 700), (200, 700), (200, 0)], program.Points(VariableFont.A));
        Equal((300, 100), program.Width(VariableFont.A));
        Assert.Contains("what it has for one glyph is damaged or costs more than NuxPdf reads", Assert.Single(pdf.Warnings).Message);
    }

    /// <summary>The place a glyph starts at can move too: then its left bearing changes and its outline does not.</summary>
    [Fact]
    public static void WhereTheStartOfAGlyphMovesItsBearingFollows()
    {
        var tables = VariableFont.Tables();
        tables.Remove("HVAR");
        // Of the four points of the outline none moves; the start and the end of the width go 40 to the right at the weight 900.
        tables["gvar"] = VariableFont.Gvar(1, [0x2000], [[], [], VariableFont.Changes([(0xA000, [0x4000], [0, 7, 0, 0, 0, 0, 40, 40, 0, 0, 0x87])]), [], []]);
        var font = Subset(Face(tables));
        Assert.Equal([(100, 0), (100, 700), (200, 700), (200, 0)], font.Points(VariableFont.A));
        Assert.Equal((300, 80), font.Width(VariableFont.A));
    }

    /// <summary>A glyph of eight points, those of its width included, that says nine of them move.</summary>
    [Fact]
    public static void AGlyphThatMovesMorePointsThanItHasStaysAsItIsStored()
    {
        var tables = VariableFont.Tables();
        tables["gvar"] = VariableFont.Gvar(1, [0x2000], [[], [], VariableFont.Changes([(0xA000, [0x4000], [9, 8, 0, 1, 1, 1, 1, 1, 1, 1, 1, 0x88, 0x88])]), [], []]);
        var (_, _, left) = Face(tables).BuildSubset([VariableFont.A]);
        Equal(1, left, "glyphs left as they are stored:");
    }

    /// <summary>Glyphs that are each made of the next one: the box of the first is not looked for through all of them, which would take the whole stack.</summary>
    [Fact]
    public static void ALongChainOfGlyphsMadeOfOneAnotherIsNotFollowedToItsEnd()
    {
        const int glyphs = 60_000;
        var tables = VariableFont.Tables();
        VariableFont.Parts(tables, "loca", "glyf", [[], [], .. Enumerable.Range(3, glyphs - 3).Select(next => new byte[] { 0xFF, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, (byte)(next >> 8), (byte)next, 0, 0 }), []]);
        tables["gvar"] = VariableFont.Gvar(1, [0x2000], [.. Enumerable.Repeat(Array.Empty<byte>(), glyphs)]);
        BinaryPrimitives.WriteUInt16BigEndian(tables["maxp"].AsSpan(4), glyphs);
        BinaryPrimitives.WriteUInt16BigEndian(tables["hhea"].AsSpan(34), 1);
        var pdf = new PdfDocument();
        var (seconds, _) = ThreadCpu.Cost(() =>
        {
            pdf.AddPage(PageSize.Letter).Graphics.DrawString("A", new PdfFont(PdfFontFace.FromBytes(VariableFont.File(tables)), 5), PdfColor.Black, 20, 72);
            pdf.ToArray();
        });
        InTime(seconds < 5, $"{glyphs:N0} glyphs took {seconds:F1} s");
    }

    [Fact]
    public static void TablesThatLieOnTopOfOneAnotherAreNotRead()
    {
        // Every table for the weights is the whole file.
        byte[] file = VariableFont.File(VariableFont.Tables());
        int tables = U16(file, 4);
        for (int i = 0; i < tables; i++)
            if (System.Text.Encoding.ASCII.GetString(file, 12 + 16 * i, 4) is "HVAR" or "MVAR")
            {
                BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(12 + 16 * i + 8), 0);
                BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(12 + 16 * i + 12), (uint)file.Length);
            }
        Assert.Contains("Its tables for the weights lie on top of one another", WarningOf(file, "RodSans-Thin"));

        // Three thousand parts of a store that are the same 4,096 columns: 100 MB of numbers from 28 KB.
        const int parts = 3000, columns = 4096;
        byte[] store = [.. Words(1, 0, 8 + 4 * parts, parts), .. Enumerable.Range(0, parts).SelectMany(_ => Words(0, 8 + 4 * parts + 10)), .. Words(1, 1, 0, 0x4000, 0x4000), .. Words(0, 0, columns), .. new byte[2 * columns]];
        Assert.Contains("'GDEF' table is damaged: its parts lie on top of one another.", WarningOf(VariableFont.With("GDEF", _ => [.. Words(1, 3, 0, 0, 0, 0, 0, 0, 18), .. store]), "RodSans-Thin"));
        // The fonts of a collection file with the same tables are read once.
        var many = FontFileReader.Describe(new FontBytes.InMemory(TestFonts.CollectionOfOneFont(VariableFont.File(VariableFont.Tables()), 1)));
        Assert.Equal((400, 700), (many[0].Weight, many[0].Bold));
    }

    [Fact]
    public static void ThreadsShareTheBoldFaceAndItsWidths()
    {
        for (int round = 0; round < 50; round++)
        {
            var family = new PdfFontFamily(Face());
            var faces = new PdfFontFace[8];
            var widths = new double[8];
            Parallel.For(0, 8, i => { faces[i] = family.Bold; widths[i] = new PdfFont(faces[i], 1000).MeasureWidth(Text); });
            Assert.All(faces, face => Assert.Same(faces[0], face));
            // 460 + 300 - 130 + 298 + 460 + 460
            Assert.All(widths, width => Near(1848, width));
        }
    }
}

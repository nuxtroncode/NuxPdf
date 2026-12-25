using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Font files that are damaged, or made to cost more than their size: each is refused when it is loaded or
/// registered, with <see cref="PdfNotSupportedException"/>, or it works; and neither takes long or much memory.
/// </summary>
public static class HostileFontTests
{
    private static byte[] Damaged(string name) => File.ReadAllBytes(Asset(Path.Combine("damaged", name)));

    private static void W16(byte[] d, int at, int value) => BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(at), (ushort)value);
    private static void W32(byte[] d, int at, uint value) => BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(at), value);
    private static int U16(byte[] d, int at) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at));

    /// <summary>What an action threw, how long it took, and how much its thread allocated for it.</summary>
    private static (Exception? Thrown, double Seconds, long Allocated) Cost(Action action)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        double started = ThreadCpu.Seconds();
        var thrown = Record.Exception(action);
        return (thrown, ThreadCpu.Seconds() - started, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>
    /// The font is refused with the documented exception, at once and without much memory. The time allowed is
    /// generous, for a busy machine; refusing a font takes a few hundredths of a second.
    /// </summary>
    private static void RefusedCheaply((Exception? Thrown, double Seconds, long Allocated) cost, string inMessage, string what, long mostBytes = 8_000_000)
    {
        True(cost.Thrown is PdfNotSupportedException, $"{what}: {cost.Thrown?.GetType().Name ?? "no exception"}: {cost.Thrown?.Message}");
        True(cost.Thrown!.Message.Contains(inMessage), $"{what}: the message says what was found. It is: {cost.Thrown.Message}");
        True(cost.Seconds < 10, $"{what}: refused at once, took {cost.Seconds:F1} s");
        True(cost.Allocated < mostBytes, $"{what}: refused without much memory, allocated {cost.Allocated:N0} bytes");
    }

    /// <summary>Loads a font and does with it what the review's program did: names, measuring, drawing, a laid-out document, saving.</summary>
    private static void UseFont(byte[] fontFile)
    {
        var face = PdfFontFace.FromBytes(fontFile);
        _ = face.Name; _ = face.FamilyName;
        var font = new PdfFont(face, 11);
        _ = font.MeasureWidth("AVATAR Wave To Yo LT \u00E9\u0416\u4E2D");
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString("AVATAR Wave To Yo LT \u00E9\u0416\u4E2D fi", font, PdfColor.Black, 20, 40);
        var laidOut = new Document { Font = new PdfFontFamily(face) };
        laidOut.AddSection().AddParagraph("Kerned Text: AV To Wa Yo LT ").AddBold("bold").AddItalic(" italic");
        _ = laidOut.Render().ToArray();
        _ = doc.ToArray();
    }

    // ---- the findings of the code review: each of these fails on the library as it was before NUXPDF-28 ----

    [Fact]
    public static void TheSamplesOfTheReviewAreWhatTheReviewMade()
    {
        // The three files in tests/assets/damaged are the review's samples as its program wrote them. They are
        // made from the DejaVu test fonts by the changes below, which is how the review described them.
        var exchanged = File.ReadAllBytes(Asset("DejaVuSans-Bold.ttf"));
        for (int i = 0; i < 60; i++) (exchanged[47721 + i], exchanged[441194 + i]) = (exchanged[441194 + i], exchanged[47721 + i]);
        True(exchanged.AsSpan().SequenceEqual(Damaged("DejaVuSans-Bold-bytes-exchanged.ttf")), "two runs of 60 bytes exchanged");

        var whole = File.ReadAllBytes(Asset("DejaVuSubset.ttc"));
        True(whole[..14681].Concat(whole[(14681 + 117)..]).SequenceEqual(Damaged("DejaVuSubset-bytes-cut-out.ttc")), "117 bytes cut out");

        var classes = File.ReadAllBytes(Asset("DejaVuSans-Bold.ttf"));
        Array.Fill(classes, (byte)0xFF, 35663, 11);
        True(classes.AsSpan().SequenceEqual(Damaged("DejaVuSans-Bold-kerning-classes-65535.ttf")), "eleven bytes of 0xFF that end on the class counts");
    }

    [Fact]
    public static void TheFontWithExchangedBytesOfTheReviewIsRefusedWhenItIsLoaded()
    {
        // Before: the font loaded, and measuring text with it threw ArgumentOutOfRangeException after 27 MB.
        // The exchange put outline bytes into the character map, whose ranges then cover the same characters
        // thousands of times.
        byte[] font = Damaged("DejaVuSans-Bold-bytes-exchanged.ttf");
        RefusedCheaply(Cost(() => UseFont(font)), "'cmap' table is damaged", "used as the review used it");
        RefusedCheaply(Cost(() => new PdfFontCollection().AddBytes(font)), "'cmap' table is damaged", "registered");
        Equal<string?>(null, HostileFiles.UseFont(font, out _), "registered, loaded and used");
    }

    [Fact]
    public static void TheCollectionWithMissingBytesOfTheReviewIsRefusedWhenItIsLoaded()
    {
        // Before: the font loaded, and reading its name threw ArgumentOutOfRangeException. With 117 bytes gone,
        // every table after them is not where the list of tables says, and the kerning table points outside itself.
        byte[] font = Damaged("DejaVuSubset-bytes-cut-out.ttc");
        RefusedCheaply(Cost(() => UseFont(font)), "'GPOS' table is cut short", "used as the review used it");
        // Registering reads the names of every font in the file, and the names of the first are gone too.
        RefusedCheaply(Cost(() => new PdfFontCollection().AddBytes(font)), "not a font that can be used", "registered");
        Equal<string?>(null, HostileFiles.UseFont(font, out _), "registered, loaded and used");
    }

    [Fact]
    public static void FourChangedBytesInAFontNoLongerAllocateHundredsOfMegabytes()
    {
        // The review's four changed bytes: the first class-based kerning subtable of the font claims 20,000 by
        // 20,000 classes. Before, the font loaded, and the first text measured with it allocated a table of
        // that size: 800 MB. The review's fuzz sample claims 65,535 by 65,535, which was 8 GB.
        const int classCounts = 35670;
        var fourBytes = File.ReadAllBytes(Asset("DejaVuSans-Bold.ttf"));
        True(HostileFiles.KerningClassCounts(fourBytes).Contains(classCounts), "the four bytes are the class counts of a class-based kerning subtable");
        Equal((5, 2), (U16(fourBytes, classCounts), U16(fourBytes, classCounts + 2)), "the class counts of the unchanged font");
        W16(fourBytes, classCounts, 20000);
        W16(fourBytes, classCounts + 2, 20000);

        RefusedCheaply(Cost(() => UseFont(fourBytes)), "claims 20,000 by 20,000 classes of glyphs", "20,000 by 20,000 classes");
        RefusedCheaply(Cost(() => UseFont(Damaged("DejaVuSans-Bold-kerning-classes-65535.ttf"))), "'GPOS' table", "the review's fuzz sample, 65,535 by 65,535 classes");
        RefusedCheaply(Cost(() => new PdfFontCollection().AddBytes(fourBytes)), "claims 20,000 by 20,000 classes of glyphs", "registered");
    }

    [Fact]
    public static void GlyphsThatAreMadeOfEachOtherDoNotStopASave()
    {
        // Every glyph of the font that has an outline is made of the next such glyph and of itself, and the
        // last one of glyph 0. Before, a save that had drawn a character the font lacks (which is glyph 0)
        // never ended: glyph 0 was followed every time it was named. Now each glyph is followed once.
        byte[] font = HostileFiles.WithGlyphsMadeOfEachOther(File.ReadAllBytes(Asset("DejaVuSans.ttf")), out int inTheCircle);
        True(inTheCircle > 5000, $"sanity: {inTheCircle} glyphs are in the circle");
        byte[] saved = Array.Empty<byte>();
        var cost = Cost(() =>
        {
            var doc = new PdfDocument();
            doc.AddPage().Graphics.DrawString("A \u4E2D", new PdfFont(PdfFontFace.FromBytes(font), 11), PdfColor.Black, 20, 40);
            saved = doc.ToArray();
        });
        True(cost.Thrown is null, $"the font works: {cost.Thrown}");
        True(cost.Seconds < 20, $"the save ends, took {cost.Seconds:F1} s");
        // Every glyph is reached from every other, so the whole font is embedded, and no more than that.
        int embedded = FontPrograms(saved).Single().Decode().Length;
        True(embedded > 500_000 && embedded < font.Length, $"the embedded font holds every glyph once: {embedded:N0} bytes of {font.Length:N0}");
        True(cost.Allocated < 30L * font.Length, $"allocated {cost.Allocated:N0} bytes for a font of {font.Length:N0}");
    }

    [Fact]
    public static void AGlyphIndexThatRunsBackwardsOrLaysGlyphsOverEachOtherIsRefused()
    {
        // Glyphs that share their bytes: every glyph is all of the outlines. Before, such a font loaded, and
        // saving copied the outlines once for every glyph that was used, and for every glyph those are made of.
        byte[] original = File.ReadAllBytes(Asset("DejaVuSans.ttf"));
        var loca = HostileFiles.TableOf(original, "loca");
        var glyf = HostileFiles.TableOf(original, "glyf");
        int glyphs = U16(original, HostileFiles.TableOf(original, "maxp").Offset + 4);

        byte[] overlaid = (byte[])original.Clone();
        for (int glyph = 0; glyph <= glyphs; glyph++) W32(overlaid, loca.Offset + glyph * 4, glyph % 2 == 0 ? 0 : (uint)glyf.Length);
        RefusedCheaply(Cost(() => PdfFontFace.FromBytes(overlaid)), "'loca' table is damaged: glyph 1 starts at byte", "every glyph laid over all the outlines");
        RefusedCheaply(Cost(() => new PdfFontCollection().AddBytes(overlaid)), "'loca' table is damaged", "registered");

        byte[] backwards = (byte[])original.Clone();
        for (int glyph = 0; glyph <= glyphs; glyph++) W32(backwards, loca.Offset + glyph * 4, (uint)(glyf.Length - glyph * 4));
        RefusedCheaply(Cost(() => PdfFontFace.FromBytes(backwards)), "before it starts", "an index that runs backwards");

        // The format of the index is 0 or 1; anything else was read as 1.
        byte[] format = (byte[])original.Clone();
        W16(format, HostileFiles.TableOf(format, "head").Offset + 50, 7);
        RefusedCheaply(Cost(() => PdfFontFace.FromBytes(format)), "gives 7 as the format of its glyph index", "an unknown format of the index");

        // Glyphs that end outside the file are empty, as they were: fonts are known whose last glyphs do.
        byte[] beyond = (byte[])original.Clone();
        W32(beyond, loca.Offset + glyphs * 4, uint.MaxValue);
        Equal<string?>(null, HostileFiles.UseFont(beyond, out bool accepted), "a last glyph that ends outside the file");
        True(accepted, "the font with a last glyph that ends outside the file is used");
    }

    // ---- the character map ----

    [Fact]
    public static void ACharacterMapMayHoldEveryCharacterOnceAndNoMore()
    {
        byte[] small = TestFonts.Small();
        Equal(0x110000, CharacterMap.MostCharacters, "the limit: every character there is");

        // Format 4. Seventeen ranges of 65,536 characters are exactly the limit; the eighteenth is over it.
        var seventeen = Cost(() => UseFont(HostileFiles.WithTable(small, "cmap", HostileFiles.CharacterMapOfWholeRanges(17))));
        True(seventeen.Thrown is null, $"1,114,112 characters in ranges: {seventeen.Thrown}");
        RefusedCheaply(Cost(() => PdfFontFace.FromBytes(HostileFiles.WithTable(small, "cmap", HostileFiles.CharacterMapOfWholeRanges(18)))),
            "add up to more than 1,114,112 characters", "1,179,648 characters in ranges");
        RefusedCheaply(Cost(() => new PdfFontCollection().AddBytes(HostileFiles.WithTable(small, "cmap", HostileFiles.CharacterMapOfWholeRanges(18)))),
            "add up to more than 1,114,112 characters", "1,179,648 characters in ranges, registered");

        // Format 12. One group that is every character, with the glyphs the font has for its first ones.
        var all = Cost(() =>
        {
            var face = PdfFontFace.FromBytes(HostileFiles.WithTable(small, "cmap", HostileFiles.CharacterMapOfGroups(new[] { (0u, 0x10FFFFu, 0u) })));
            True(face.GetAdvance('A') > 0, "the font is used");
        });
        True(all.Thrown is null, $"a group of every character: {all.Thrown}");
        RefusedCheaply(Cost(() => PdfFontFace.FromBytes(HostileFiles.WithTable(small, "cmap", HostileFiles.CharacterMapOfGroups(new[] { (0u, 0x10FFFFu, 0u), (65u, 65u, 3u) })))),
            "add up to more than 1,114,112 characters", "a group of every character and one character more");

        // A hundred thousand groups that each cover every character. Before, each was read out to 131,072
        // characters: thirteen thousand million steps, for a table of 1.2 MB.
        var many = Enumerable.Repeat((0u, 0xFFFFFFFFu, 1u), 100_000).ToArray();
        RefusedCheaply(Cost(() => PdfFontFace.FromBytes(HostileFiles.WithTable(small, "cmap", HostileFiles.CharacterMapOfGroups(many)))),
            "add up to more than 1,114,112 characters", "100,000 groups of every character", mostBytes: 16_000_000);

        // A count that the table has no room for is refused before anything is read by it.
        RefusedCheaply(Cost(() => PdfFontFace.FromBytes(HostileFiles.WithTable(small, "cmap", HostileFiles.CharacterMapOfGroups(new[] { (65u, 66u, 3u) }, claimed: uint.MaxValue)))),
            "claims 4,294,967,295 groups of characters of 12 bytes each", "four thousand million groups in a table of 40 bytes");
        RefusedCheaply(Cost(() =>
        {
            byte[] ranges = HostileFiles.CharacterMapOfWholeRanges(2);
            W16(ranges, 18, 0xFFFE);
            PdfFontFace.FromBytes(HostileFiles.WithTable(small, "cmap", ranges));
        }), "'cmap' table is damaged: it claims", "32,767 ranges in a table of 44 bytes");

        // A glyph the font does not have is not a glyph: the character has none, and the saved file names none.
        var beyond = PdfFontFace.FromBytes(HostileFiles.WithTable(small, "cmap", HostileFiles.CharacterMapOfGroups(new[] { (65u, 70u, 0x12345u) })));
        Equal(beyond.GetAdvance(0x4E2D), beyond.GetAdvance('A'), "a character that is mapped to glyph 74,565 is drawn as a missing one");
    }

    // ---- kerning ----

    [Fact]
    public static void KerningClassesHaveToFitTheirTable()
    {
        // The limit is the table itself: a class-based subtable holds a value for every pair of classes, and
        // those have to lie inside the table. As many classes as just fit are read; one more is refused.
        var font = File.ReadAllBytes(Asset("DejaVuSans-Bold.ttf"));
        var gpos = HostileFiles.TableOf(font, "GPOS");
        int counts = HostileFiles.KerningClassCounts(font)[0], subtable = counts - 12;
        int valueSize = 2 * (int.PopCount(U16(font, subtable + 4)) + int.PopCount(U16(font, subtable + 6)));
        int second = U16(font, counts + 2);
        int most = (gpos.Offset + gpos.Length - (subtable + 16)) / (valueSize * second);
        True(most > U16(font, counts) && most < 65535, $"sanity: the table has room for {most} classes of first glyphs, and the font has {U16(font, counts)}");

        W16(font, counts, most);
        var fits = Cost(() => UseFont(font));
        True(fits.Thrown is null, $"{most} classes fit the table: {fits.Thrown}");

        W16(font, counts, most + 1);
        RefusedCheaply(Cost(() => UseFont(font)), $"claims {most + 1:N0} by {second} classes of glyphs", "one class more than fits");
        RefusedCheaply(Cost(() => new PdfFontCollection().AddBytes(font)), "classes of glyphs", "one class more than fits, registered");
    }

    /// <summary>The small test font with this legacy kerning table in place of its MATH table, and without kerning of the newer kind.</summary>
    private static byte[] WithLegacyKerning(byte[] kern) => HostileFiles.WithLegacyKerning(TestFonts.Small(), kern, inPlaceOf: "MATH");

    [Fact]
    public static void LegacyKerningSubtablesThatLieOnTopOfOneAnotherAreRefused()
    {
        // One subtable whose pairs fill the table: read.
        const int length = 60_000;
        var one = Cost(() => UseFont(WithLegacyKerning(HostileFiles.LegacyKerning(1, length - 4, (length - 18) / 6, length))));
        True(one.Thrown is null, $"a table of one subtable that fills it: {one.Thrown}");

        // Subtables that each claim to be 14 bytes long, and to have the pairs of the whole table: each starts
        // inside the one before it. Before, the pairs were read once for every subtable: 4,000 times 10,000.
        RefusedCheaply(Cost(() => PdfFontFace.FromBytes(WithLegacyKerning(HostileFiles.LegacyKerning(4000, 14, 60000, length)))),
            "'kern' table is damaged: its subtables lie on top of one another", "4,000 subtables on top of one another");
        RefusedCheaply(Cost(() => new PdfFontCollection().AddBytes(WithLegacyKerning(HostileFiles.LegacyKerning(4000, 14, 60000, length)))),
            "'kern' table is damaged", "4,000 subtables on top of one another, registered");

        // A table too short for its own header holds no kerning, and the font is used without it.
        var empty = Cost(() => UseFont(WithLegacyKerning(new byte[3])));
        True(empty.Thrown is null, $"a kerning table of three bytes: {empty.Thrown}");
    }

    [Fact]
    public static void AKerningTableThatNamesItsPartsOverAndOverIsRefused()
    {
        byte[] small = TestFonts.Small();
        // What may be followed is one entry for every byte of the table. Four features that share a list of
        // 21 lookups are 84 entries in a table of 84 bytes; with 22 lookups they are 88 in a table of 86.
        Equal(84, HostileFiles.KerningFeaturesThatShareTheirLookups(4, 21).Length, "the length of a table of 4 features that share 21 lookups");
        var few = Cost(() => UseFont(HostileFiles.WithTable(small, "GPOS", HostileFiles.KerningFeaturesThatShareTheirLookups(4, 21))));
        True(few.Thrown is null, $"84 entries in a table of 84 bytes: {few.Thrown}");
        RefusedCheaply(Cost(() => PdfFontFace.FromBytes(HostileFiles.WithTable(small, "GPOS", HostileFiles.KerningFeaturesThatShareTheirLookups(4, 22)))),
            "names more parts than the table", "88 entries in a table of 86 bytes");

        // 5,000 features that share 15,000 lookups: 75 million entries in a table of 60 KB.
        RefusedCheaply(Cost(() => PdfFontFace.FromBytes(HostileFiles.WithTable(small, "GPOS", HostileFiles.KerningFeaturesThatShareTheirLookups(5000, 15000)))),
            "names more parts than the table", "75 million entries in a table of 60 KB");
        RefusedCheaply(Cost(() => new PdfFontCollection().AddBytes(HostileFiles.WithTable(small, "GPOS", HostileFiles.KerningFeaturesThatShareTheirLookups(5000, 15000)))),
            "names more parts than the table", "75 million entries, registered");
    }

    [Fact]
    public static void KerningIsWhatItWasForTheTestFonts()
    {
        // Kerning is now looked up in the font file, where it was copied into tables before. The numbers are
        // those the library gave before the change, for every pair of the first 300 characters each font has:
        // how many pairs are kerned, and what their kerning adds up to, in parts of the font size.
        foreach (var (file, index, characters, pairs, sum) in new[]
        {
            ("DejaVuSans.ttf", 0, 300, 1956, -75.470215),
            ("DejaVuSans-Bold.ttf", 0, 300, 1000, -51.821777),
            ("lmroman10-regular.otf", 0, 300, 3161, -90.511000),
            ("DejaVuSubset.ttc", 0, 96, 174, -9.240723),
            ("DejaVuSubset.ttc", 1, 96, 112, -7.300781),
        })
        {
            var face = PdfFontFace.FromFile(Asset(file), index);
            var points = new List<int>();
            for (int cp = 32; cp < 0x3000 && points.Count < 300; cp++)
                if (cp < 128 || face.GetAdvance(cp) != face.GetAdvance(0xFFFF)) points.Add(cp);
            Equal(characters, points.Count, $"{file}: characters");
            int kerned = 0;
            double total = 0;
            foreach (int left in points)
                foreach (int right in points)
                {
                    double kerning = face.GetKerning(left, right);
                    if (kerning == 0) continue;
                    kerned++;
                    total += kerning;
                }
            Equal(pairs, kerned, $"{file}: kerned pairs");
            True(Math.Abs(sum - total) < 0.000001, $"{file}: the kerning of all pairs adds up to {total:F6}, and was {sum:F6}");
        }
    }

    // ---- names and the OS/2 table ----

    [Fact]
    public static void AFontIsEmbeddedUnderTheNamesItIsRegisteredUnder()
    {
        // Two spellings of each name: a German one first, then the English one. And a font whose only names are
        // for the Macintosh, with an accented letter. Before, the embedding code took the first record whatever
        // its language, and read Macintosh text as Latin-1; registering chose the English record and read
        // Macintosh Roman. Now both use the same code.
        byte[] small = TestFonts.Small();
        byte[] german = Encoding.BigEndianUnicode.GetBytes("Schrift"), english = Encoding.BigEndianUnicode.GetBytes("Quill");
        byte[] germanPs = Encoding.BigEndianUnicode.GetBytes("Schrift-Normal"), englishPs = Encoding.BigEndianUnicode.GetBytes("Quill-Regular");
        var texts = german.Concat(english).Concat(germanPs).Concat(englishPs).ToArray();
        byte[] twoLanguages = TestFonts.WithNameRecords(small, new[]
        {
            new TestFonts.NameRecord(3, 1, 0x0407, 1, german.Length, 0),
            new TestFonts.NameRecord(3, 1, 0x0407, 6, germanPs.Length, german.Length + english.Length),
            TestFonts.NameRecord.Windows(1, english.Length, german.Length),
            TestFonts.NameRecord.Windows(6, englishPs.Length, german.Length + english.Length + germanPs.Length),
        }, texts);
        var face = PdfFontFace.FromBytes(twoLanguages);
        Equal("Quill", face.FamilyName, "family name: the English spelling");
        Equal("Quill-Regular", face.Name, "PostScript name: the English spelling");
        var registered = new PdfFontCollection().AddBytes(twoLanguages);
        True(registered.FamilyNames.Contains("Quill") && !registered.FamilyNames.Contains("Schrift"), "registered under the same family name: " + string.Join(", ", registered.FamilyNames));
        Equal("Quill-Regular", registered.GetFamily("Quill").Regular.Name, "and it is the font that is asked for by that name");

        // "Cafe" with an accent on its e, for the Macintosh: that letter is the byte 0x8E in Macintosh Roman.
        byte[] cafe = { (byte)'C', (byte)'a', (byte)'f', 0x8E };
        byte[] macintosh = TestFonts.WithNameRecords(small, new[] { TestFonts.NameRecord.Macintosh(1, 4, 0), TestFonts.NameRecord.Macintosh(6, 4, 0) }, cafe);
        var mac = PdfFontFace.FromBytes(macintosh);
        Equal("Caf\u00E9", mac.FamilyName, "family name read as Macintosh Roman");
        Equal("Caf", mac.Name, "PostScript name: the characters that can stand in a PDF name");
        var registeredMac = new PdfFontCollection().AddBytes(macintosh);
        True(registeredMac.FamilyNames.Contains("Caf\u00E9"), "registered under the same family name: " + string.Join(", ", registeredMac.FamilyNames));
    }

    [Fact]
    public static void AnOs2TableThatIsCutShortIsNotReadPastItsEnd()
    {
        // The permission to embed is at bytes 8 and 9 of the OS/2 table. Before, they were read wherever the
        // table started, however short it was: from the next table, or from past the end of the file.
        byte[] small = TestFonts.Small();
        var os2 = HostileFiles.TableOf(small, "OS/2");
        for (int length = 0; length <= 12; length++)
        {
            byte[] font = (byte[])small.Clone();
            W32(font, os2.Record + 12, (uint)length);
            W16(font, os2.Offset + 8, 0x0002);   // "may not be embedded", where a table that is long enough says it
            var thrown = Record.Exception(() => UseFont(font));
            if (length >= 10) True(thrown is PdfNotSupportedException && thrown.Message.Contains("do not permit embedding"), $"a table of {length} bytes says the font may not be embedded: {thrown}");
            else True(thrown is null, $"a table of {length} bytes does not say whether the font may be embedded, and the font is used: {thrown}");
            Equal(thrown is null, Record.Exception(() => new PdfFontCollection().AddBytes(font)) is null, $"a table of {length} bytes: registering and loading agree");
        }

        // The table at the very end of the file, four bytes long.
        byte[] atTheEnd = HostileFiles.WithTable(small, "OS/2", new byte[] { 0, 4, 1, 244 });
        True(Record.Exception(() => UseFont(atTheEnd)) is null, "a table of four bytes at the end of the file");
    }

    [Fact]
    public static void ACollectionOfFontsWithPostScriptOutlinesIsRefusedWithAReasonThatSaysWhatToUse()
    {
        // What the guide says a developer gets for a .ttc or .otc file whose fonts have PostScript outlines.
        const string reason = "Collections of CFF-flavoured OpenType fonts are not supported; use a single .otf file.";
        byte[] collection = TestFonts.CollectionOfOneFont(File.ReadAllBytes(Asset("lmroman10-regular.otf")), 2, aListForEach: true);

        var loading = Record.Exception(() => PdfFontFace.FromBytes(collection));
        True(loading is PdfNotSupportedException, $"loading: {loading}");
        Equal(reason, loading!.Message, "loading");

        var registering = Record.Exception(() => new PdfFontCollection().AddBytes(collection, "the fonts of customer 12"));
        True(registering is PdfNotSupportedException, $"registering: {registering}");
        True(registering!.Message.Contains("the fonts of customer 12") && registering.Message.EndsWith(reason), "registering names the bytes and gives the reason: " + registering.Message);

        // The same whichever of its two extensions the file has.
        using var folder = new TestFonts.Folder();
        var fonts = new PdfFontCollection().AddFolder(folder.Write(new Dictionary<string, byte[]>
            { ["Roman.otc"] = collection, ["Roman.ttc"] = collection, ["good.ttf"] = TestFonts.Small() }));
        Equal(2, fonts.SkippedFiles.Count, "a folder leaves both files out");
        foreach (string name in new[] { "Roman.otc", "Roman.ttc" })
        {
            var skipped = fonts.SkippedFiles.Single(file => file.Source.EndsWith(name));
            True(skipped.Reason.EndsWith(reason), $"a folder lists the file it left out with the reason: {skipped.Source}: {skipped.Reason}");
            var fromFile = Record.Exception(() => new PdfFontCollection().AddFile(folder.PathOf(name)));
            True(fromFile is PdfNotSupportedException && fromFile.Message.Contains(name) && fromFile.Message.EndsWith(reason), $"a file: {fromFile}");
            var loaded = Record.Exception(() => PdfFontFace.FromFile(folder.PathOf(name)));
            True(loaded is PdfNotSupportedException && loaded.Message == reason, $"a file that is loaded: {loaded}");
        }
    }

    [Fact]
    public static void AFamilyWithoutARegularFaceFailsWhereItIsMade()
    {
        var thrown = Record.Exception(() => new PdfFontFamily(null!));
        True(thrown is ArgumentNullException { ParamName: "regular" }, $"new PdfFontFamily(null) throws ArgumentNullException for 'regular': {thrown}");
        True(Record.Exception(() => new PdfFontFamily(null!, PdfFontFace.Helvetica)) is ArgumentNullException, "also when another face is given");
    }

    // ---- registering ----

    /// <summary>Fonts that cannot be loaded, each for another reason that is found in a table that is read when a font is used.</summary>
    private static IEnumerable<(string What, byte[] Font, string InMessage)> FontsThatCannotBeLoaded()
    {
        byte[] small = TestFonts.Small(), bold = File.ReadAllBytes(Asset("DejaVuSans-Bold.ttf"));
        yield return ("character ranges that repeat", HostileFiles.WithTable(small, "cmap", HostileFiles.CharacterMapOfWholeRanges(18)), "'cmap' table");
        byte[] backwards = (byte[])small.Clone();
        var loca = HostileFiles.TableOf(small, "loca");
        W16(backwards, loca.Offset + 2, 0x7000);
        yield return ("a glyph that ends before it starts", backwards, "'loca' table");
        byte[] classes = (byte[])bold.Clone();
        W16(classes, 35670, 20000);
        yield return ("kerning classes beyond the table", classes, "'GPOS' table");
        yield return ("legacy kerning on top of itself", WithLegacyKerning(HostileFiles.LegacyKerning(4000, 14, 60000, 60000)), "'kern' table");
        yield return ("a character map that is cut short", HostileFiles.WithTable(small, "cmap", new byte[] { 0, 0, 0, 1, 0, 3 }), "'cmap' table");
    }

    [Fact]
    public static void AFontThatCannotBeLoadedIsNotRegistered()
    {
        // What is wrong with these fonts is in tables that are read when a font is used. Before, registering
        // read the names only, so each was registered, and failed when it was first drawn with. Now registering
        // makes the checks that loading makes, and says the same.
        using var folder = new TestFonts.Folder();
        var files = new Dictionary<string, byte[]> { ["good.ttf"] = TestFonts.Small() };
        var reasons = new Dictionary<string, string>();
        foreach (var (what, font, inMessage) in FontsThatCannotBeLoaded())
        {
            var loading = Record.Exception(() => PdfFontFace.FromBytes(font));
            True(loading is PdfNotSupportedException && loading.Message.Contains(inMessage), $"{what}, loaded: {loading}");
            var registering = Record.Exception(() => new PdfFontCollection().AddBytes(font));
            True(registering is PdfNotSupportedException, $"{what}, registered: {registering}");
            True(registering!.Message.Contains(loading!.Message), $"{what}: registering gives the reason that loading gives. Registering: {registering.Message} Loading: {loading.Message}");
            True(Record.Exception(() => new PdfFontCollection().AddStream(new MemoryStream(font))) is PdfNotSupportedException, $"{what}, registered from a stream");
            files[$"bad {files.Count}.ttf"] = font;
            reasons[$"bad {files.Count - 1}.ttf"] = loading.Message;
        }

        // From a folder, such a file is left out and listed with the reason; the good one beside it is registered.
        var fonts = new PdfFontCollection().AddFolder(folder.Write(files));
        Equal(new PdfFontCollection().FamilyNames.Count + 1, fonts.FamilyNames.Count, "families after the folder: the built-in ones and the good font");
        Equal(reasons.Count, fonts.SkippedFiles.Count, "files left out");
        foreach (var skipped in fonts.SkippedFiles)
            Equal(reasons[Path.GetFileName(skipped.Source)], skipped.Reason, $"why {Path.GetFileName(skipped.Source)} was left out");
        foreach (string family in fonts.FamilyNames) _ = fonts.GetFamily(family).Regular.Name;
    }

    [Fact]
    public static void RegisteringReadsTheTablesOfACollectionOnceHoweverManyFontsShareThem()
    {
        // A collection of 4,000 entries that all name the same tables: the tables are checked once.
        byte[] bold = File.ReadAllBytes(Asset("DejaVuSans-Bold.ttf"));
        byte[] shared = TestFonts.CollectionOfOneFont(bold, 4000);
        var cost = Cost(() => Equal(1, FontFileReader.Describe(new FontBytes.InMemory(shared)).Count, "fonts described"));
        True(cost.Thrown is null && cost.Seconds < 10 && cost.Allocated < 4_000_000, $"4,000 entries for one font: {cost.Thrown}, {cost.Seconds:F1} s, {cost.Allocated:N0} bytes");

        // Entries with lists of their own, each of which says the kerning table is a little longer than the one
        // before: every one is a table that has not been checked yet. What may be read for the checks of one
        // file is four times the file, and the font's kerning table is a twentieth of it, so about 80 such
        // fonts are read, and a file of more is refused.
        byte[] Stretched(int entries)
        {
            byte[] file = TestFonts.CollectionOfOneFont(bold, entries, aListForEach: true);
            for (int i = 0; i < entries; i++)
            {
                int list = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(12 + 4 * i));
                for (int record = list + 12; record < list + 12 + 16 * U16(file, list + 4); record += 16)
                    if (Encoding.ASCII.GetString(file, record, 4) == "GPOS") W32(file, record + 12, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(record + 12)) + (uint)i);
            }
            return file;
        }
        Equal(40, FontFileReader.Describe(new FontBytes.InMemory(Stretched(40))).Count, "fonts of a collection whose checks read less than four times the file");
        RefusedCheaply(Cost(() => FontFileReader.Describe(new FontBytes.InMemory(Stretched(400)))),
            "lay their tables on top of one another: checking them would read more than four times", "400 fonts that each stretch the kerning table", mostBytes: 16_000_000);
        // Loading one font of such a file reads the tables of that one font.
        _ = PdfFontFace.FromBytes(Stretched(400), 399).Name;
    }

    // ---- the second round of NUXPDF-28 ----

    [Fact]
    public static void ACharacterMapTakesMemoryInProportionToItsFile()
    {
        // A font of 65,535 glyphs whose character map names every character there is in 17 groups: 133 KB of
        // file. The map was a table with an entry for each of the 1,114,078 characters, and loading the font
        // allocated 55 MB. It is kept as the 17 groups now.
        byte[] wide = HostileFiles.WithEveryCharacterMapped(TestFonts.Small());
        True(wide.Length < 150_000, $"the file is small: {wide.Length:N0} bytes");
        PdfFontFace? face = null;
        var cost = Cost(() => face = PdfFontFace.FromBytes(wide));
        True(cost.Thrown is null, $"the font is loaded: {cost.Thrown}");
        True(cost.Allocated < 4 * wide.Length, $"loading allocated {cost.Allocated:N0} bytes for a file of {wide.Length:N0}");
        var loaded = Assert.IsType<TrueTypeFontFace>(face);
        // Group g holds the characters g x 65,536 to g x 65,536 + 65,533, with the glyphs 1 to 65,534.
        Equal(1, loaded.GlyphFor(0), "the first character of the first group");
        Equal(66, loaded.GlyphFor('A'), "a character in it");
        Equal(65_534, loaded.GlyphFor(65_533), "its last");
        Equal(0, loaded.GlyphFor(65_534), "a character between two groups");
        Equal(1, loaded.GlyphFor(0x10000), "the first character of the second group");
        Equal(0x4E2D + 1, loaded.GlyphFor(0x24E2D), "a character of the third");
        Equal(65_534, loaded.GlyphFor(0x10FFFD), "the last character of the last group");
        Equal(0, loaded.GlyphFor(0x10FFFF), "the last character there is");
        Equal(0, loaded.GlyphFor(0x110000), "a number that is no character");
        Equal(0, loaded.GlyphFor(-1), "nor is this one");

        // Registered, measured with, drawn with and saved at the same cost.
        cost = Cost(() =>
        {
            var fonts = new PdfFontCollection().AddBytes(wide, "wide");
            UseFont(wide);
        });
        True(cost.Thrown is null && cost.Allocated < 8_000_000 && cost.Seconds < 10, $"used: {cost.Thrown}, {cost.Allocated:N0} bytes, {cost.Seconds:F1} s");

        // The other kind of map (format 4) has 65,535 characters at the most, each with a glyph of its own.
        byte[] whole = HostileFiles.WithTable(TestFonts.Small(), "cmap", HostileFiles.CharacterMapOfWholeRanges(1));
        cost = Cost(() => face = PdfFontFace.FromBytes(whole));
        True(cost.Thrown is null && cost.Allocated < 6_000_000, $"a map of format 4 for every character it can hold: {cost.Thrown}, {cost.Allocated:N0} bytes");
    }

    /// <summary>The glyph of every character as reading the groups one after another into a table gives it: how the map was kept before.</summary>
    private static Dictionary<int, int> ReadOneAfterAnother((uint First, uint Last, uint Glyph)[] groups, int numGlyphs)
    {
        var map = new Dictionary<int, int>();
        foreach (var (first, lastOfGroup, glyph) in groups)
        {
            long last = Math.Min(lastOfGroup, 0x10FFFF);
            for (long c = first; c <= last && glyph + (c - first) < numGlyphs; c++)
                if (glyph + (c - first) != 0) map[(int)c] = (int)(glyph + (c - first));
        }
        return map;
    }

    [Fact]
    public static void GroupsOfACharacterMapThatOverlapGiveACharacterTheGlyphOfTheLastOne()
    {
        // A well-made map has its groups in the order of their characters, and apart. One that has not is
        // read as it always was: a character that several groups hold has the glyph of the group that comes
        // last in the file. Two hundred maps of groups drawn at random, against the old way of reading them.
        var random = new Random(28);
        for (int i = 0; i < 200; i++)
        {
            // A font has 65,535 glyphs at the most: the number is two bytes of its 'maxp' table.
            int numGlyphs = i % 9 == 0 ? 65_535 : 1 + random.Next(i % 2 == 0 ? 300 : 65_535);
            int span = i % 3 == 0 ? 400 : 3000;
            var groups = new (uint First, uint Last, uint Glyph)[1 + random.Next(i % 4 == 0 ? 6 : 60)];
            for (int g = 0; g < groups.Length; g++)
            {
                uint first = (uint)random.Next(span);
                uint last = random.Next(8) == 0 ? first : first + (uint)random.Next(random.Next(4) == 0 ? span : 40);
                if (random.Next(15) == 0) (first, last) = (last + 1, first);                 // a group that ends before it starts
                uint glyph = random.Next(6) == 0 ? 0u : random.Next(12) == 0 ? (uint)numGlyphs - 1 + (uint)random.Next(3) : (uint)random.Next(numGlyphs + 5);
                if (random.Next(40) == 0) glyph = 0xFFFFFFF0;
                groups[g] = (first, last, glyph);
            }
            if (i % 5 == 0) Array.Sort(groups, (a, b) => a.First.CompareTo(b.First));   // in order, and overlapping all the same
            if (i % 7 == 0) groups[^1] = (0x10FFF0, 0xFFFFFFFF, 3);                       // one that runs past the last character there is

            byte[] table = HostileFiles.CharacterMapOfGroups(groups);
            var map = CharacterMap.Read(table, 0, table.Length, numGlyphs, keep: true)!;
            var expected = ReadOneAfterAnother(groups, numGlyphs);
            for (int c = -2; c <= span * 2 + 50; c++)
                Equal(expected.GetValueOrDefault(c), map.GlyphOf(c), $"map {i}, character {c}, groups {string.Join(" ", groups.Select(g => $"{g.First}-{g.Last}:{g.Glyph}"))}");
            foreach (int c in new[] { 0x10FFEF, 0x10FFF0, 0x10FFF5, 0x10FFFF, 0x110000, int.MaxValue })
                Equal(expected.GetValueOrDefault(c), map.GlyphOf(c), $"map {i}, character {c:X}");
            True(map.Entries <= 2 * groups.Length, $"map {i}: {map.Entries} runs are kept for {groups.Length} groups");
            // Checking the table without keeping the map makes nothing.
            True(CharacterMap.Read(table, 0, table.Length, numGlyphs, keep: false) is null, "a check gives no map");
        }

        // Many groups on top of one another cost what their number costs, not what their characters do:
        // 90,000 groups of 12 characters each that all start within the same 60 (a table of 1 MB).
        var many = new (uint First, uint Last, uint Glyph)[90_000];
        for (int g = 0; g < many.Length; g++) many[g] = ((uint)(g % 60), (uint)(g % 60 + 11), (uint)(1 + g % 200));
        byte[] big = HostileFiles.CharacterMapOfGroups(many);
        CharacterMap? kept = null;
        var cost = Cost(() => kept = CharacterMap.Read(big, 0, big.Length, 300, keep: true));
        True(cost.Thrown is null && cost.Seconds < 10 && cost.Allocated < 16 * big.Length, $"90,000 groups: {cost.Thrown}, {cost.Seconds:F2} s, {cost.Allocated:N0} bytes for a table of {big.Length:N0}");
        var old = ReadOneAfterAnother(many, 300);
        for (int c = 0; c < 80; c++) Equal(old.GetValueOrDefault(c), kept!.GlyphOf(c), $"90,000 groups, character {c}");
    }

    [Fact]
    public static void TheFamilyNameIsTheSpellingInUsEnglishWhereverItStandsInTheFile()
    {
        // A font spells its names for several systems and languages, in any order. Since NUXPDF-28 a face that
        // is loaded takes the spelling a collection has always listed the font under; before, it took the
        // first one in the file. The three files of Microsoft JhengHei (msjh.ttc, msjhbd.ttc, msjhl.ttc) put
        // the Chinese spelling first, so their first face had the family name of five Chinese characters
        // there, and has "Microsoft JhengHei" now. This is that case with a font made here.
        byte[] small = TestFonts.Small();
        byte[] Font(params (int Platform, int Encoding, int Language, int Id, string Text)[] names)
        {
            var records = new List<TestFonts.NameRecord>();
            var texts = new List<byte>();
            foreach (var (platform, encoding, language, id, text) in names)
            {
                byte[] bytes = platform == 1 ? Encoding.Latin1.GetBytes(text) : Encoding.BigEndianUnicode.GetBytes(text);
                records.Add(new TestFonts.NameRecord(platform, encoding, language, id, bytes.Length, texts.Count));
                texts.AddRange(bytes);
            }
            return TestFonts.WithNameRecords(small, records, texts.ToArray());
        }
        string Family(params (int Platform, int Encoding, int Language, int Id, string Text)[] names)
        {
            byte[] font = Font(names);
            string family = PdfFontFace.FromBytes(font).FamilyName;
            var registered = new PdfFontCollection().AddBytes(font).FamilyNames;
            True(registered.Contains(family), $"a collection lists the font under the family name of the face, \"{family}\": {string.Join(", ", registered)}");
            return family;
        }
        const string chinese = "\u5FAE\u8EDF\u6B63\u9ED1\u9AD4";
        var inChinese = (3, 1, 0x0404, 1, chinese);            // Windows, Chinese of Taiwan
        var inUsEnglish = (3, 1, 0x0409, 1, "Probe Sans");     // Windows, English of the United States
        var inBritishEnglish = (3, 1, 0x0809, 1, "Probe Sans GB");
        var forUnicode = (0, 3, 0, 1, "Probe Sans Unicode");
        var forTheMacintosh = (1, 0, 0, 1, "Probe Sans Mac");  // Macintosh, Roman script, English
        var forTheMacintoshInJapanese = (1, 1, 11, 1, "\u0083\u0076");

        // The case of Microsoft JhengHei: Chinese first, English after it.
        Equal("Probe Sans", Family(inChinese, inUsEnglish), "Chinese, then US English");
        Equal("Probe Sans", Family(inUsEnglish, inChinese), "US English, then Chinese");
        // The order of preference, whatever the order in the file: US English for Windows; another English
        // for Windows; a name for Unicode; the English one for the Macintosh; any other for Windows.
        Equal("Probe Sans", Family(forTheMacintosh, forUnicode, inChinese, inBritishEnglish, inUsEnglish), "all five");
        Equal("Probe Sans GB", Family(forTheMacintosh, forUnicode, inChinese, inBritishEnglish), "without US English");
        Equal("Probe Sans Unicode", Family(forTheMacintosh, inChinese, forUnicode), "without English for Windows");
        Equal("Probe Sans Mac", Family(inChinese, forTheMacintosh), "the English of the Macintosh before another language for Windows");
        Equal(chinese, Family(inChinese), "a font with a Chinese name only is known by it");
        Equal(chinese, Family(forTheMacintoshInJapanese, inChinese), "a name in a script of the Macintosh that is not read does not count");
        // Of two spellings that are preferred alike, the first in the file.
        Equal("First", Family((3, 1, 0x0409, 1, "First"), (3, 1, 0x0409, 1, "Second")), "two for Windows in US English");

        // The family is the typographic family (name 16) when the font has one, and the family that programs
        // of four styles show (name 1) otherwise; each in the spelling that is preferred for it.
        Equal("Probe", Family((3, 1, 0x0409, 1, "Probe Light"), (3, 1, 0x0409, 16, "Probe")), "a typographic family");
        Equal("Probe", Family((3, 1, 0x0409, 16, "Probe"), (3, 1, 0x0404, 16, chinese), (3, 1, 0x0409, 1, "Probe Light")), "in US English");
        Equal(chinese, Family((3, 1, 0x0404, 16, chinese), (3, 1, 0x0409, 1, "Probe Light")), "a typographic family in Chinese only is the family all the same");
    }

    [Fact]
    public static void TheNameOfATableIsShownSoThatItCannotBreakAMessage()
    {
        // The list of tables gives four bytes as the name of each, and they come out of the file. A table that
        // lies outside the file is named in the error; its name was put into the message as it was, with a
        // line break and the start of a terminal command in it if the file had them there.
        byte[] font = TestFonts.Small();
        byte[] Named(params byte[] tag)
        {
            byte[] bad = (byte[])font.Clone();
            tag.CopyTo(bad, 12);                 // the name of the first table in the list
            W32(bad, 12 + 8, 0x7FFFFFF0);        // and where it is said to be
            return bad;
        }
        string Refused(byte[] bad)
        {
            var thrown = Record.Exception(() => PdfFontFace.FromBytes(bad));
            True(thrown is PdfNotSupportedException, $"refused: {thrown}");
            var registering = Record.Exception(() => new PdfFontCollection().AddBytes(bad, "upload"));
            Equal("'upload' is not a font that can be used: " + thrown!.Message, registering?.Message, "the same when it is registered");
            True(!thrown.Message.Any(c => c < ' ' || c > '~'), "nothing but letters, digits and signs in the message");
            return thrown.Message;
        }
        Equal(@"The font's '\x0D\x0A\x1B[' table lies outside the file.", Refused(Named(0x0D, 0x0A, 0x1B, (byte)'[')));
        Equal(@"The font's '\x27\x5C\xFFa' table lies outside the file.", Refused(Named((byte)'\'', (byte)'\\', 0xFF, (byte)'a')));
        Equal(@"The font's '\x00\x7F\x80 ' table lies outside the file.", Refused(Named(0, 0x7F, 0x80, (byte)' ')));
        Equal("The font's 'OS/2' table lies outside the file.", Refused(Named("OS/2"u8.ToArray())), "a name of the usual kind is shown as it is");
    }

    [Fact]
    public static void AFileOfOneFontHasTheIndexZeroAndNoOther()
    {
        // An index above 0 for a file that is not a collection was not looked at: the one font was loaded,
        // and a mistake in the call went unnoticed.
        byte[] one = TestFonts.Small();
        Equal(PdfFontFace.FromBytes(one).Name, PdfFontFace.FromBytes(one, 0).Name, "index 0 is the font");
        using var folder = new TestFonts.Folder();
        string file = folder.PathOf("one.ttf");
        File.WriteAllBytes(file, one);
        foreach (int index in new[] { 1, 2, 5, -1, int.MaxValue, int.MinValue })
            foreach (var load in new Func<PdfFontFace>[] { () => PdfFontFace.FromBytes(one, index), () => PdfFontFace.FromFile(file, index) })
            {
                var thrown = Record.Exception(() => load()) as ArgumentOutOfRangeException;
                Equal("faceIndex", thrown?.ParamName, $"index {index}: the exception names the parameter");
                Equal(index, (int?)thrown!.ActualValue, "and gives its value");
                True(thrown.Message.StartsWith("The file holds one font, which has the index 0. Only a font collection (.ttc, .otc) has fonts with other indexes."), thrown.Message);
            }

        // A collection has the indexes from 0 to one less than the number of its fonts.
        byte[] two = File.ReadAllBytes(Asset("DejaVuSubset.ttc"));
        True(PdfFontFace.FromBytes(two, 0).Name != PdfFontFace.FromBytes(two, 1).Name, "the two fonts of the collection");
        foreach (int index in new[] { 2, -1, int.MaxValue })
        {
            var thrown = Record.Exception(() => PdfFontFace.FromBytes(two, index)) as ArgumentOutOfRangeException;
            Equal("faceIndex", thrown?.ParamName, $"collection, index {index}");
            True(thrown!.Message.StartsWith("The collection contains 2 fonts, so faceIndex is 0 to 1."), thrown.Message);
        }
    }

    [Fact]
    public static void ARegisteredFileThatIsDamagedInsideLaterIsRefusedWhenItIsFirstUsed()
    {
        // A font is loaded when it is first used. A file that has gone by then, or that holds another font,
        // gives an IOException (FontCollectionTests). A file that still holds the font that was registered,
        // by its names and its list of tables, and that is damaged inside a table by then, is found to be
        // damaged when it is loaded: PdfNotSupportedException, with the font, the file and what was found.
        using var folder = new TestFonts.Folder();
        folder.Write(TestFonts.QuillSans());
        string file = folder.PathOf("QuillSans-Regular.ttf");
        byte[] good = File.ReadAllBytes(file);
        var fonts = new PdfFontCollection().AddFile(file);
        var family = fonts.GetFamily("Quill Sans");

        // Two glyphs change places in the index of the glyphs: one of them now ends before it starts.
        byte[] damaged = (byte[])good.Clone();
        var loca = HostileFiles.TableOf(damaged, "loca");
        bool longIndex = U16(damaged, HostileFiles.TableOf(damaged, "head").Offset + 50) != 0;
        int entry = longIndex ? 4 : 2, a = loca.Offset + 40 * entry, b = loca.Offset + 41 * entry;
        True(!damaged.AsSpan(a, entry).SequenceEqual(damaged.AsSpan(b, entry)), "sanity: glyph 40 has an outline");
        for (int i = 0; i < entry; i++) (damaged[a + i], damaged[b + i]) = (damaged[b + i], damaged[a + i]);
        File.WriteAllBytes(file, damaged);

        var thrown = Record.Exception(() => fonts.GetFace("Quill Sans"));
        True(thrown is PdfNotSupportedException, $"PdfNotSupportedException when the font is first used: {thrown}");
        True(thrown!.Message.StartsWith($"The font \"Quill Sans Regular\" could not be loaded from the file '{file}': The font's 'loca' table is damaged: glyph 40 starts at byte "), thrown.Message);
        True(thrown.InnerException is PdfNotSupportedException, "the reason is kept");
        True(Record.Exception(() => _ = family.Regular) is PdfNotSupportedException, "the same through the family that was asked for before");
        var doc = new Document { Font = family };
        doc.AddSection().AddParagraph("Text");
        True(Record.Exception(() => doc.Render()) is PdfNotSupportedException, "and when a document is laid out with it");
        // What is damaged here is a table that registering checks, so the same file is not registered now.
        True(Record.Exception(() => new PdfFontCollection().AddFile(file)) is PdfNotSupportedException, "registering the damaged file");

        // The failure is not remembered: with the file as it was, the font loads.
        File.WriteAllBytes(file, good);
        Equal("QuillSans-Regular", fonts.GetFace("Quill Sans").Name, "the file as it was");
    }
}

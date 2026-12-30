using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Text in OpenType fonts with PostScript outlines (NUXPDF-147). In a font whose Top DICT has the operator ROS a code
/// is a character identifier (CID), which the viewer looks up in the font's charset; in any other it is the number of
/// the glyph (ISO 32000-1, 9.7.4.2). <see cref="CidFont"/> makes the fonts.
/// </summary>
public static class CidKeyedFontTests
{
    /// <summary>CIDs with a gap, a run, a step back and the highest one there is: 11 glyphs with glyph 0.</summary>
    private static readonly int[] Mixed = [1, 5, 6, 7, 900, 901, 300, 2, 65534, 65535];
    private static int[] MixedWithZero => [0, .. Mixed];

    private static PdfFontFace Face(CidFont font) => PdfFontFace.FromBytes(font.File());

    private static PdfDocument Draw(PdfFontFace face, string text, double size = 20)
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString(text, new PdfFont(face, size), PdfColor.Black, 20, 50);
        return doc;
    }

    /// <summary>What a file says of the one font of a page: the codes of the page's text, and the width and the text of each code.</summary>
    private sealed record Written(string Codes, string Widths, string Texts, PdfDictionary Font, PdfDictionary Descendant);

    private static Written Read(PdfPage page) => Read(ContentOf(page), (PdfDictionary)page.Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values.Single().Resolve());

    private static Written Read(string content, PdfDictionary font)
    {
        static int Hex(string digits) => int.Parse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var descendant = (PdfDictionary)font.GetArray("DescendantFonts")![0].Resolve();
        var codes = Regex.Matches(content, "<([0-9A-F]+)>").SelectMany(match => match.Groups[1].Value.Chunk(4).Select(four => Hex(new string(four))));
        var w = descendant.GetArray("W")!;
        var widths = Enumerable.Range(0, w.Count / 2).Select(i => $"{w.Number(2 * i)}:{((PdfArray)w[2 * i + 1]).Number(0)}");
        string map = Encoding.Latin1.GetString(((PdfStream)font.Get("ToUnicode")!).Decode());
        map = map[map.IndexOf("endcodespacerange", StringComparison.Ordinal)..];
        var texts = Regex.Matches(map, "<([0-9A-F]{4})> <([0-9A-F]+)>\n").Select(match => $"{Hex(match.Groups[1].Value)}:{Encoding.BigEndianUnicode.GetString(Convert.FromHexString(match.Groups[2].Value))}");
        return new Written(string.Join(" ", codes), string.Join(" ", widths), string.Join(" ", texts), font, descendant);
    }

    /// <summary>What <see cref="Read(PdfPage)"/> is to find when these glyphs were drawn, in a font whose glyphs have these codes.</summary>
    private static void Holds(Written written, int[] codes, params int[] glyphs)
    {
        Equal(string.Join(" ", glyphs.Select(glyph => codes[glyph])), written.Codes, "the codes of the text");
        int[] inOrder = glyphs.Distinct().OrderBy(glyph => codes[glyph]).ToArray();
        Equal(string.Join(" ", inOrder.Select(glyph => $"{codes[glyph]}:{CidFont.Width(glyph)}")), written.Widths, "the widths");
        Equal(string.Join(" ", inOrder.Where(glyph => glyph != 0).Select(glyph => $"{codes[glyph]}:{CidFont.Character(glyph)}")), written.Texts, "the map to Unicode");
    }

    // ---- what is written --------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public static void TheCodesTheWidthsAndTheMapToUnicodeGoByTheCharset(int format, bool charsetLast)
    {
        // The places in the lists before the charset have one to four bytes.
        for (int size = 1; size <= 4; size++) GoByTheCharset(new CidFont(Mixed) { Format = format, CharsetLast = charsetLast, PlaceSize = size });
    }

    private static void GoByTheCharset(CidFont font)
    {
        var page = RoundTrip(Draw(Face(font), CidFont.Characters(9, 1, 2, 3, 4, 5, 6, 7, 8, 10, 2))).Pages[0];
        var written = Read(page);
        Holds(written, MixedWithZero, 9, 1, 2, 3, 4, 5, 6, 7, 8, 10, 2);
        Equal("CIDFontType0", written.Descendant.GetName("Subtype"), "the kind of font");
        Equal("Identity-H", written.Font.GetName("Encoding"), "the encoding");
        Equal("Identity", Encoding.ASCII.GetString(((PdfString)written.Descendant.GetDict("CIDSystemInfo")!.Get("Ordering")!).Bytes), "the ordering");
        var program = (PdfStream)written.Descendant.GetDict("FontDescriptor")!.Get("FontFile3")!;
        Equal("CIDFontType0C", program.Dictionary.GetName("Subtype"), "the kind of font program");
        True(program.Decode().AsSpan().SequenceEqual(font.Cff().Table), "the 'CFF ' table is embedded as it is");
    }

    [Theory]
    [InlineData(1, 256)]
    [InlineData(1, 257)]
    [InlineData(2, 256)]
    [InlineData(2, 257)]
    [InlineData(2, 900)]
    public static void ARangeOfTheCharsetHoldsAsManyGlyphsAsItSays(int format, int run)
    {
        // A run of the length, and one glyph after it whose CID is not the next one.
        int[] cids = [.. Enumerable.Range(40, run), 7];
        var page = RoundTrip(Draw(Face(new CidFont(cids) { Format = format }), CidFont.Characters(1, run - 1, run, run + 1))).Pages[0];
        Holds(Read(page), [0, .. cids], 1, run - 1, run, run + 1);
    }

    [Fact]
    public static void AFontWhoseLastGlyphAloneHasItsNumberAsCidIsWrittenWithCids() =>
        Holds(Read(RoundTrip(Draw(Face(new CidFont(2, 1, 3)), CidFont.Characters(1, 2))).Pages[0]), [0, 2, 1, 3], 1, 2);

    [Fact]
    public static void TheLastRangeMayReachPastTheLastGlyph()
    {
        // Glyphs 1 to 3 by a range that says it holds 200, from a CID that would pass the highest one with all of them.
        var font = new CidFont(1, 2, 3) { Charset = [1, 0xFF, 0xF0, 199] };
        Holds(Read(RoundTrip(Draw(Face(font), CidFont.Characters(1, 2, 3))).Pages[0]), [0, 0xFFF0, 0xFFF1, 0xFFF2], 1, 2, 3);
    }

    [Fact]
    public static void AFontThatIsNotCidKeyedHasTheNumbersOfItsGlyphsAsCodes()
    {
        // The same charset without the operator ROS is a list of names, which has nothing to do with the codes.
        int[] numbers = Enumerable.Range(0, 11).ToArray();
        Holds(Read(RoundTrip(Draw(Face(new CidFont(Mixed) { CidKeyed = false }), CidFont.Characters(9, 2, 8))).Pages[0]), numbers, 9, 2, 8);
        // Nor does it matter what such a font says of its charset and outlines: they were never read, and are not now.
        foreach (var odd in new[] { new CidFont(Mixed) { CidKeyed = false, CharsetAt = 1 << 30 }, new CidFont(Mixed) { CidKeyed = false, OutlinesAt = -5 }, new CidFont(Mixed) { CidKeyed = false, GlyphsSaid = 12 } })
            Holds(Read(RoundTrip(Draw(Face(odd), CidFont.Characters(9, 2, 8))).Pages[0]), numbers, 9, 2, 8);

        // A font as it is sold: Latin Modern, whose charset is not in the order of its glyphs either.
        var latin = Assert.IsType<TrueTypeFontFace>(PdfFontFace.FromFile(Asset("lmroman10-regular.otf")));
        Equal(string.Join(" ", "Modern".Select(c => latin.GlyphFor(c))), Read(RoundTrip(Draw(latin, "Modern")).Pages[0]).Codes, "Latin Modern");
    }

    [Fact]
    public static void AFontWhoseCidsAreItsGlyphNumbersIsWrittenAsBefore()
    {
        int[] numbers = Enumerable.Range(0, 11).ToArray();
        var fonts = new List<CidFont>();
        for (int format = 0; format <= 2; format++) fonts.Add(new CidFont(numbers[1..]) { Format = format });
        fonts.Add(new CidFont(numbers[1..]) { NamesCharset = false });   // the charset a font has that names none
        fonts.Add(new CidFont(numbers[1..]) { CharsetAt = 0 });
        foreach (var font in fonts)
            Holds(Read(RoundTrip(Draw(Face(font), CidFont.Characters(9, 2, 8))).Pages[0]), numbers, 9, 2, 8);
        // The CIDs are checked in an array that was used before, whose first place, for glyph 0, the charset does not fill.
        ushort[] used = ArrayPool<ushort>.Shared.Rent(numbers.Length);
        Array.Fill(used, (ushort)0xFFFF);
        ArrayPool<ushort>.Shared.Return(used);
        var program = (PdfStream)Read(RoundTrip(Draw(Face(fonts[0]), CidFont.Characters(9, 2, 8))).Pages[0]).Descendant.GetDict("FontDescriptor")!.Get("FontFile3")!;
        Equal("OpenType", program.Dictionary.GetName("Subtype"), "the kind of font program");
        True(program.Decode().AsSpan().SequenceEqual(fonts[0].File()), "the font is embedded in its file");
        _ = Face(new CidFont([.. Enumerable.Range(1, 228)]) { NamesCharset = false });
    }

    [Fact]
    public static void OtherEntriesOfTheTopDictArePassedOver()
    {
        // Numbers of every form, with bytes in them that would be operators by themselves; -2.25e-3 as a real number.
        byte[] before = [139, 247, 15, 254, 17, 28, 15, 15, 29, 15, 12, 30, 17, 13, 30, 0xE2, 0xA2, 0x5C, 0x3F, 12, 3, 30, 0x15, 0xFF, 12, 8];
        foreach (var font in new[] { new CidFont(Mixed) { DictStart = before }, new CidFont(Mixed) { DictEnd = before } })
            Holds(Read(RoundTrip(Draw(Face(font), CidFont.Characters(9, 2))).Pages[0]), MixedWithZero, 9, 2);
        Holds(Read(RoundTrip(Draw(Face(new CidFont(Mixed) { CidKeyed = false, DictStart = before }), CidFont.Characters(9, 2))).Pages[0]), [.. Enumerable.Range(0, 11)], 9, 2);

        // A real number that ends in the first half of a byte. What is in the second half does not count.
        Holds(Read(RoundTrip(Draw(Face(new CidFont(Mixed) { DictStart = [30, 0x12, 0xF0] }), CidFont.Characters(9, 2))).Pages[0]), MixedWithZero, 9, 2);

        // The place of the charset in each form a number can have. The font is made longer until its charset lies there.
        foreach (var (place, number) in new (int, byte[])[] { (1000, [250, 124]), (3000, [28, 0x0B, 0xB8]), (3000, [29, 0, 0, 0x0B, 0xB8]) })
        {
            var plain = new CidFont(Mixed) { NamesCharset = false, DictEnd = [.. number, 15] };
            byte[] table = plain.Cff().Table;
            var longer = new byte[Math.Max(table.Length, place + 50)];
            table.CopyTo(longer, 0);
            byte[] charset = CidFont.CharsetOf(Mixed, 0);
            // Over the outlines of the last glyphs, or after the table: this test does not draw them.
            charset.CopyTo(longer, place);
            Holds(Read(RoundTrip(Draw(PdfFontFace.FromBytes(plain.File(longer)), CidFont.Characters(9, 2))).Pages[0]), MixedWithZero, 9, 2);
        }
    }

    // ---- what goes by the glyph and what by the code -------------------------------------------------------

    [Fact]
    public static void MeasuringAndKerningGoByTheGlyph()
    {
        // Glyphs 1 and 2 are kerned. Their CIDs are 2 and 1, so that a look-up by the code would find no pair.
        var face = Face(new CidFont(2, 1, 9) { Kerned = true });
        var font = new PdfFont(face, 1000);
        Equal(CidFont.Width(1) + CidFont.Width(2) - 300.0, Math.Round(font.MeasureWidth(CidFont.Characters(1, 2)), 6), "a kerned pair");
        Equal(CidFont.Width(1) + CidFont.Width(2), Math.Round(font.MeasureWidth(CidFont.Characters(2, 1)), 6), "the same glyphs the other way round");
        string content = ContentOf(RoundTrip(Draw(face, CidFont.Characters(1, 2, 1))).Pages[0]);
        True(content.Contains("[<0002> 300 <00010002>] TJ"), content);
        True(ContentOf(RoundTrip(Draw(face.WithKerning(false), CidFont.Characters(1, 2, 1))).Pages[0]).Contains("<000200010002> Tj"), "without kerning");
        // Characters at a fixed distance are placed by the width in the file.
        Equal(CidFont.Width(3) / 1000.0, face.WrittenAdvance(CidFont.FirstCharacter + 2), "the width that is written");
    }

    [Fact]
    public static void ACharacterTheFontLacksIsDrawnAsGlyph0AndWarnedAbout()
    {
        var doc = Draw(Face(new CidFont(Mixed)), "x" + CidFont.Character(4));
        var saved = RoundTrip(doc);
        Equal(PdfWarningKind.MissingCharacter, doc.Warnings.Single().Kind, "the warning");
        Holds(Read(saved.Pages[0]), MixedWithZero, 0, 4);
    }

    [Fact]
    public static void GlyphsThatAreTakenBackAreTheOnesThatWereGiven()
    {
        // CIDs that are the numbers of other glyphs: taking back a glyph by the wrong one of the two numbers takes another.
        var face = Face(new CidFont(2, 3, 1));
        var binding = face.Bind(new PdfDocument());
        var text = new StringBuilder();
        binding.Encode(CidFont.Character(1), text, kerning: false);
        int mark = binding.Mark();
        binding.Encode(CidFont.Characters(1, 2, 3), text, kerning: false);
        binding.Forget(mark);
        binding.Finish();
        Holds(Read("<0002>", (PdfDictionary)binding.Ref.Resolve()), [0, 2, 3, 1], 1);
    }

    /// <summary>Letters whose glyphs are 1, 2 and so on. The CIDs run the other way, so that each is the number of another glyph.</summary>
    private static readonly CidFont Accented = new(11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1) { Letters = "AZ\u00C9\u00E9\u0301\u200D\u202A\u304B\u304C\u3099\u3164" };

    [Fact]
    public static void AnAccentThatIsJoinedAndACharacterThatIsDroppedGoByTheCharsetToo()
    {
        var face = Face(Accented);
        // "E" is not in the font: nothing but the joined letter can be drawn for it. The font has glyphs for the joiner and
        // the mark of direction, and for the accents, none of which is to be drawn. The Hangul filler is.
        const string text = "A\u202AE\u0301\u200DZ\u304B\u3099\u3164";
        int[] glyphs = [1, 3, 2, 9, 11];
        var doc = Draw(face, text);
        Assert.Empty(doc.Warnings);
        var written = Read(RoundTrip(doc).Pages[0]);
        Equal("11 9 10 3 1", written.Codes, "the codes");
        Equal(string.Join(" ", glyphs.OrderBy(glyph => 12 - glyph).Select(glyph => $"{12 - glyph}:{CidFont.Width(glyph)}")), written.Widths, "the widths");
        Equal("1:\u3164 3:\u304C 9:\u00C9 10:Z 11:A", written.Texts, "the map to Unicode");
        Equal((double)glyphs.Sum(CidFont.Width), Math.Round(new PdfFont(face, 1000).MeasureWidth(text), 6), "the width of the text");
    }

    [Fact]
    public static void TheLettersAFormFieldMayNeedAreSavedUnderTheirCids()
    {
        var binding = Face(Accented).Bind(new PdfDocument());
        var text = new StringBuilder();
        binding.Encode("\u304BZ", text, kerning: false);
        binding.ForTyping = true;
        binding.Finish();
        var written = Read(text.ToString(), (PdfDictionary)binding.Ref.Resolve());
        Equal("4 10", written.Codes, "the codes");
        // What was drawn (glyphs 8 and 2), and of the letters of European languages the font has A, Z and two with an accent.
        Equal(string.Join(" ", new[] { 8, 4, 3, 2, 1 }.Select(glyph => $"{12 - glyph}:{CidFont.Width(glyph)}")), written.Widths, "the widths");
        Equal("4:\u304B 8:\u00E9 9:\u00C9 10:Z 11:A", written.Texts, "the map to Unicode");
    }

    [Fact]
    public static void ATaggedDocumentTwoDocumentsOfOneFaceAndACopiedPageSayTheSame()
    {
        var family = new PdfFontFamily(Face(new CidFont(Mixed)));
        PdfDocument Laid(params int[] glyphs)
        {
            var doc = new Document { Font = family, Title = "CID", Language = "ja" };
            doc.AddSection().AddParagraph(CidFont.Characters(glyphs));
            return doc.Render();
        }
        // One face in two documents: each has the glyphs of its own text and no others.
        var first = RoundTrip(Laid(9, 2, 5));
        var second = RoundTrip(Laid(4, 7));
        Holds(Read(first.Pages[0]), MixedWithZero, 9, 2, 5);
        Holds(Read(second.Pages[0]), MixedWithZero, 4, 7);
        // Copied and merged pages take their font along, and new text on one is written the same way.
        var merged = PdfDocument.Merge(first, second);
        merged.AddPage().Graphics.DrawString(CidFont.Characters(10, 1), new PdfFont(family.Regular, 12), PdfColor.Black, 20, 50);
        var back = RoundTrip(merged);
        Holds(Read(back.Pages[0]), MixedWithZero, 9, 2, 5);
        Holds(Read(back.Pages[1]), MixedWithZero, 4, 7);
        Holds(Read(back.Pages[2]), MixedWithZero, 10, 1);
        var stamped = new PdfDocument();
        stamped.ImportPages(second);
        Holds(Read(RoundTrip(stamped).Pages[0]), MixedWithZero, 4, 7);
    }

    [Fact]
    public static void ManyThreadsThatUseANewFaceFirstWriteTheSame()
    {
        byte[] font = new CidFont(Mixed).File();
        for (int round = 0; round < 20; round++)
        {
            var face = PdfFontFace.FromBytes(font);
            var contents = new string[8];
            using var together = new Barrier(contents.Length);
            var threads = Enumerable.Range(0, contents.Length).Select(i => new Thread(() =>
            {
                var doc = new PdfDocument();
                var page = doc.AddPage();
                together.SignalAndWait();
                page.Graphics.DrawString(CidFont.Characters(9, 10, 1), new PdfFont(face, 12), PdfColor.Black, 20, 50);
                contents[i] = page.Graphics.ContentSoFar;
            })).ToArray();
            foreach (var thread in threads) thread.Start();
            foreach (var thread in threads) thread.Join();
            Assert.All(contents, content => Assert.Contains("<FFFEFFFF0001>", content));
        }
    }

    // ---- what another program makes of it --------------------------------------------------------------------

    /// <summary>The number each glyph of a line shows in a picture of the page: see <see cref="CidFont"/>.</summary>
    private static string Shown(RenderedPage picture, double size, double x, double baseline, params int[] glyphs)
    {
        var shown = new List<int>();
        foreach (int glyph in glyphs)
        {
            int number = 0;
            for (int bit = 0; bit < CidFont.Bits; bit++)
            {
                bool Ink(double height)
                {
                    var (column, row) = picture.ToPixels(x + (50 + bit * CidFont.Column + CidFont.Bar / 2) * size / 1000, baseline + height * size / 1000);
                    return picture.Pixel((int)column, (int)row).R < 128;
                }
                if (!Ink(CidFont.Low / 2)) return $"no glyph is drawn after {string.Join(" ", shown)}";
                if (Ink((CidFont.Low + CidFont.High) / 2)) number |= 1 << bit;
            }
            shown.Add(number);
            x += CidFont.Width(glyph) * size / 1000;
        }
        return string.Join(" ", shown);
    }

    [Fact]
    public static void AnIndependentReaderDrawsTheGlyphsThatWereMeantAndFindsTheText()
    {
        // A page for each font: the three formats of a charset, CIDs that are the glyph numbers, and a font that is not CID-keyed.
        int[] region = [.. Enumerable.Range(1, 95), .. Enumerable.Range(1200, 300)], glyphs = [1, 95, 96, 97, 394, 395];
        CidFont[] fonts =
        [
            new(region), new(region) { Format = 1 }, new(region) { Format = 2 },
            new([.. Enumerable.Range(1, 395)]) { Format = 2 }, new(region) { CidKeyed = false },
        ];
        var doc = new PdfDocument();
        foreach (var font in fonts)
            doc.AddPage().Graphics.DrawString(CidFont.Characters(glyphs), new PdfFont(Face(font), 72), PdfColor.Black, 40, 200);
        byte[] saved = TestOutput.Record(doc.ToArray());
        var pictures = IndependentReader.RenderAll(saved, 144);
        // DrawString counts from the top of the page, and the picture is asked from the bottom.
        double baseline = doc.Pages[0].Height - 200;
        for (int page = 0; page < fonts.Length; page++)
            Equal(string.Join(" ", glyphs), Shown(pictures[page], 72, 40, baseline, glyphs), $"the glyphs on page {page + 1}");
        string text = IndependentReader.TextOf(saved);
        Equal(fonts.Length, Regex.Matches(text.Replace(" ", ""), CidFont.Characters(glyphs)).Count, "the text of every page: " + text);
    }

    // ---- damaged fonts -------------------------------------------------------------------------------------

    /// <summary>The font is refused when it is loaded and when it is registered, for the same reason.</summary>
    private static void Refused(byte[] file, string reason)
    {
        Assert.Contains(reason, Assert.Throws<PdfNotSupportedException>(() => PdfFontFace.FromBytes(file)).Message);
        Assert.Contains(reason, Assert.Throws<PdfNotSupportedException>(() => new PdfFontCollection().AddBytes(file)).Message);
        using var folder = new TestFonts.Folder();
        File.WriteAllBytes(folder.PathOf("damaged.otf"), file);
        var skipped = new PdfFontCollection().AddFolder(folder.Path).SkippedFiles.Single();
        Assert.Contains(reason, skipped.Reason);
    }

    [Fact]
    public static void AFontWhoseCharsetCannotBeReliedOnIsRefused()
    {
        void Font(CidFont font, string reason) => Refused(font.File(), reason);
        var good = new CidFont(Mixed);
        // Two glyphs with one CID, in a list and by two ranges, and a glyph with the CID of the missing character.
        Font(new CidFont(1, 7, 8, 7), "'CFF ' table is damaged: two of its glyphs have the character identifier 7.");
        Font(new CidFont(1, 2, 3, 4) { Charset = [1, 0, 5, 1, 0, 6, 1] }, "two of its glyphs have the character identifier 6.");
        Font(new CidFont(3, 0), "two of its glyphs have the character identifier 0.");
        // A charset that ends before the last glyph, in each format.
        for (int format = 0; format <= 2; format++)
        {
            byte[] charset = CidFont.CharsetOf(Mixed, format);
            foreach (int kept in new[] { charset.Length - 1, charset.Length - 2 - format, 1 })
                Font(good with { Charset = charset[..kept], CharsetLast = true }, "'CFF ' table is cut short or damaged");
        }
        Font(good with { Charset = [], CharsetLast = true }, "as the place of its charset, and it is");
        Font(good with { Charset = [3, .. new byte[40]] }, "its charset has the format 3.");
        Font(good with { Charset = [2, 0xFF, 0xF8, 0, 20] }, "its charset has the character identifier 65,537, and the highest there can be is 65,535.");
        // Places outside the table, and none.
        Font(good with { CharsetAt = -1 }, "gives byte -1 as the place of its charset");
        Font(good with { NamesCharset = false, DictEnd = [252, 1, 15] }, "gives byte -365 as the place of its charset");
        Font(good with { NamesCharset = false, DictEnd = [28, 0xFF, 0xFF, 15] }, "gives byte -1 as the place of its charset");
        Font(good with { CharsetAt = int.MaxValue }, "gives byte 2,147,483,647 as the place of its charset");
        Font(good with { OutlinesAt = 1 << 24 }, "gives byte 16,777,216 as the place of its outlines");
        Font(good with { NamesCharset = false, DictEnd = [15] }, "gives no whole number as the place of its charset");
        Font(good with { NamesCharset = false, DictEnd = [30, 0x15, 0xFF, 15] }, "gives no whole number as the place of its charset");
        // The charsets that a font can name without holding them.
        Font(good with { CharsetAt = 1 }, "names a charset for them (number 1)");
        Font(good with { CharsetAt = 2 }, "names a charset for them (number 2)");
        Font(new CidFont([.. Enumerable.Range(1, 229)]) { NamesCharset = false }, "that does not have those of its 230 glyphs");
        // More glyphs than outlines, and fewer.
        Font(good with { GlyphsSaid = 12 }, "it has the outlines of 11 glyphs, and the font says it has 12 glyphs.");
        Font(good with { GlyphsSaid = 10 }, "it has the outlines of 11 glyphs, and the font says it has 10 glyphs.");
    }

    [Fact]
    public static void AFontWhoseTopDictCannotBeReadIsRefused()
    {
        var good = new CidFont(Mixed);
        Refused((good with { DictEnd = [28, 1] }).File(), "its Top DICT ends in the middle of an entry.");
        Refused((good with { DictEnd = [30, 0x11] }).File(), "its Top DICT ends in the middle of an entry.");
        Refused((good with { DictEnd = [12] }).File(), "its Top DICT ends in the middle of an entry.");
        foreach (byte none in new byte[] { 22, 27, 31, 255 })
            Refused((good with { DictStart = [none] }).File(), $"its Top DICT has the byte {none} where an entry starts");
        Refused((good with { DictStart = Enumerable.Repeat((byte)139, CidCharset.MostBytesInATopDict).ToArray() }).File(), "One of more than 65,536 bytes is not read.");

        byte[] Changed(params (int At, byte Value)[] bytes)
        {
            byte[] table = good.Cff().Table;
            foreach (var (at, value) in bytes) table[at] = value;
            return good.File(table);
        }
        // The list of names starts at byte 4: its count, the size of its places, two places of four bytes and the name of seven.
        const int dicts = 4 + 3 + 8 + 7;
        Refused(Changed((0, 2)), "'CFF ' table has the version 2. Only version 1 is read.");
        Refused(Changed((2, 255)), "'CFF ' table");
        Refused(Changed((6, 0)), "a list in it has places of 0 bytes.");
        Refused(Changed((6, 5)), "a list in it has places of 5 bytes.");
        Refused(Changed((10, 2)), "the pieces of a list in it do not follow one another.");
        Refused(Changed((dicts + 10, 0)), "the pieces of a list in it do not follow one another.");
        // Two names, of which the second ends before it starts: the last of the three places is at byte 15.
        var two = good with { Names = ["One", "Two"] };
        byte[] names = two.Cff().Table;
        names[18] = 2;
        Refused(two.File(names), "the pieces of a list in it do not follow one another.");
        Refused(Changed((11, 0xFF)), "'CFF ' table is cut short or damaged");
        Refused(Changed((dicts, 0), (dicts + 1, 0)), "it holds no font.");
        Refused(Changed((dicts + 7, 0x7F)), "'CFF ' table");
        foreach (int length in new[] { 0, 1, 3, 5, 12, 30, 60 }) Refused(good.File(good.Cff().Table[..length]), "'CFF ' table is cut short or damaged");
        // Outlines of the second version of the format, which have a table of another name.
        Refused(HostileFiles.WithTableInPlaceOf(good.File(), "CFF ", "CFF2", good.Cff().Table), "with PostScript outlines (CFF2), which NuxPdf does not read.");
    }

    /// <summary>The CIDs a charset gives, read the plain way. Null when it does not give every glyph one of its own.</summary>
    private static int[]? PlainlyRead(ReadOnlySpan<byte> charset, int glyphs)
    {
        var cids = new List<int> { 0 };
        int format = charset[0], at = 1;
        if (format > 2) return null;
        while (cids.Count < glyphs)
        {
            if (at + 2 + format > charset.Length) return null;
            int first = charset[at] << 8 | charset[at + 1], more = format == 0 ? 0 : format == 1 ? charset[at + 2] : charset[at + 2] << 8 | charset[at + 3];
            for (int i = 0; i <= more && cids.Count < glyphs; i++) cids.Add(first + i);
            at += 2 + format;
        }
        return cids.Any(cid => cid > 0xFFFF) || cids.Distinct().Count() < glyphs ? null : cids.ToArray();
    }

    [Fact]
    public static void AFontThatIsDamagedAtRandomIsRefusedOrItsCodesAreThoseOfItsCharset()
    {
        int refused = 0, accepted = 0;
        for (int number = 0; number < 3000; number++)
        {
            var random = new Random(number);
            var font = new CidFont(Mixed) { Format = number % 3, CharsetLast = random.Next(2) == 0 };
            var (table, charsetAt) = font.Cff();
            bool inCharset = random.Next(3) != 0;
            int from = inCharset ? charsetAt : 0, to = inCharset ? charsetAt + CidFont.CharsetOf(Mixed, font.Format).Length : 170;
            for (int i = random.Next(1, 4); i > 0; i--)
                table[random.Next(from, to)] = random.Next(3) == 0 ? (byte)random.Next(256) : (byte)random.Next(4);
            byte[] file = font.File(table);
            string? fault = HostileFiles.UseFont(file, out bool works);
            True(fault is null, $"font {number}: {fault}");
            if (works) accepted++; else refused++;
            if (!inCharset) continue;
            int[]? cids = PlainlyRead(table.AsSpan(charsetAt), font.Glyphs);
            Equal(cids is not null, works, $"font {number} is accepted");
            if (cids is null) continue;
            var face = Assert.IsType<TrueTypeFontFace>(PdfFontFace.FromBytes(file));
            for (int glyph = 0; glyph < font.Glyphs; glyph++) Equal(cids[glyph], face.CodeOf(glyph), $"font {number}, glyph {glyph}");
        }
        True(refused > 300 && accepted > 300, $"both happen: {refused} refused, {accepted} accepted");
    }

    // ---- what it costs --------------------------------------------------------------------------------------

    [Fact]
    public static void TheListOfAFontWithAsManyGlyphsAsThereCanBeIsMadeWhenTextIsWritten()
    {
        const int glyphs = 65535;
        // Every CID but 1 is there, so that no CID after it is the number of its glyph.
        byte[] font = new CidFont([.. Enumerable.Range(2, glyphs - 1)]) { Format = 2 }.File(), listed = new CidFont([.. Enumerable.Range(2, glyphs - 1)]).File();
        static long Allocated(Action action)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        foreach (byte[] file in new[] { font, listed })
        {
            _ = PdfFontFace.FromBytes(file);   // the buffers that are used again are there from now on
            _ = new PdfFontCollection().AddBytes(file);
            PdfFontFace? face = null;
            long loading = Allocated(() => face = PdfFontFace.FromBytes(file)) - file.Length;
            True(loading < glyphs, $"loading takes {loading:N0} bytes besides the file, and the list is {2 * glyphs:N0} bytes long");
            _ = new PdfFont(face!, 10).MeasureWidth(CidFont.Characters(1, 2, 3));
            var saved = Draw(face!, CidFont.Characters(1, 50, 20000));
            Holds(Read(RoundTrip(saved).Pages[0]), [0, .. Enumerable.Range(2, glyphs - 1)], 1, 50, 20000);
            long again = Allocated(() => Draw(face!, CidFont.Characters(1, 50, 20000)));
            True(again < 100_000, $"text of another document takes {again:N0} bytes: the list is there");
        }
    }
}

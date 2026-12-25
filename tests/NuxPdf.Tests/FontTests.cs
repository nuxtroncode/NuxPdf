using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

public static class FontTests
{
    [Fact]
    public static void StandardFontMetricsMatchAdobe()
    {
        var f = new PdfFont(PdfFontFace.Helvetica, 10);
        Near(2.78, f.MeasureWidth(" "));
        Near(6.67 + 5.56, f.MeasureWidth("Aa"));
        Near(10.0, f.MeasureWidth("—"), "em dash");
        Near(6.0 * 3, new PdfFont(PdfFontFace.Courier, 10).MeasureWidth("abc"));
        Near(7.22, new PdfFont(PdfFontFace.TimesBold, 10).MeasureWidth("A"));
    }

    [Fact]
    public static void TrueTypeFontIsSubsetAndSearchable()
    {
        var face = PdfFontFace.FromFile(Asset("DejaVuSans.ttf"));
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString("Ελληνικά ✓", new PdfFont(face, 12), PdfColor.Black, 50, 50);
        var bytes = doc.ToArray();
        True(bytes.Length < 40_000, $"subset should be small, was {bytes.Length} bytes");
        var back = PdfDocument.Open(bytes);
        var font = back.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values.Select(v => (PdfDictionary)v.Resolve()).Single();
        Equal("Type0", font.GetName("Subtype"));
        var toUnicode = Encoding.ASCII.GetString(((PdfStream)font.Get("ToUnicode")!).Decode());
        True(toUnicode.Contains("<2713>"), "ToUnicode maps the check mark");
        True(new PdfFont(face, 10).MeasureWidth("W") > new PdfFont(face, 10).MeasureWidth("i"), "proportional widths");
    }

    [Fact]
    public static void KerningMatchesTheFontTables()
    {
        // Expected values were computed independently with fontTools from each font's GPOS table.
        var dejavu = PdfFontFace.FromFile(Asset("DejaVuSans.ttf"));
        var f = new PdfFont(dejavu, 2048);
        Near(-131, f.MeasureWidth("AV") - f.MeasureWidth("A") - f.MeasureWidth("V"), "DejaVu AV");
        Near(-348, f.MeasureWidth("To") - f.MeasureWidth("T") - f.MeasureWidth("o"), "DejaVu To");
        Near(0, f.MeasureWidth("ab") - f.MeasureWidth("a") - f.MeasureWidth("b"), "DejaVu ab");
        var lm = new PdfFont(PdfFontFace.FromFile(Asset("lmroman10-regular.otf")), 1000);
        Near(-111, lm.MeasureWidth("AV") - lm.MeasureWidth("A") - lm.MeasureWidth("V"), "Latin Modern AV");
        Near(-83, lm.MeasureWidth("LT") - lm.MeasureWidth("L") - lm.MeasureWidth("T"), "Latin Modern LT");

        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString("AVATAR", new PdfFont(dejavu, 12), PdfColor.Black, 50, 50);
        True(ContentOf(RoundTrip(doc).Pages[0]).Contains("] TJ"), "kerned text is written as a TJ array");
    }

    [Fact]
    public static void KerningIsSwitchedOffWithoutChangingTheFace()
    {
        // A face is shared by every document that uses the font, so it cannot be changed. There is one face of
        // the font for each setting of kerning, and each of the two gives the other.
        var kerned = PdfFontFace.FromFile(Asset("DejaVuSans.ttf"));
        var plain = kerned.WithKerning(false);
        True(kerned.Kerning && !plain.Kerning, "the face without kerning has it off, the one it came from still has it on");
        True(!ReferenceEquals(kerned, plain), "the two settings are two objects");
        True(ReferenceEquals(kerned, kerned.WithKerning(true)) && ReferenceEquals(plain, plain.WithKerning(false)), "asking for what a face already has gives that face");
        True(ReferenceEquals(plain, kerned.WithKerning(false)), "asking again gives the same face without kerning");
        True(ReferenceEquals(kerned, plain.WithKerning(true)), "switching kerning on again gives the face that was loaded");
        Equal(kerned.Name, plain.Name, "both are the same font");

        static double Pull(PdfFontFace face) { var f = new PdfFont(face, 2048); return f.MeasureWidth("AV") - f.MeasureWidth("A") - f.MeasureWidth("V"); }
        Near(0, Pull(plain), "nothing is taken off the width without kerning");
        Near(-131, Pull(kerned), "the face that was loaded still kerns");

        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        g.DrawString("AVATAR", new PdfFont(plain, 12), PdfColor.Black, 50, 50);
        string withoutKerning = ContentOf(RoundTrip(doc).Pages[0]);
        True(withoutKerning.Contains("> Tj") && !withoutKerning.Contains("] TJ"), "text in the face without kerning is written as one string");
        g = doc.Pages[0].Graphics;
        g.DrawString("AVATAR", new PdfFont(kerned, 12), PdfColor.Black, 50, 80);
        byte[] saved = doc.ToArray();
        var back = PdfDocument.Open(saved);
        True(ContentOf(back.Pages[0]).Contains("] TJ"), "text in the kerned face of the same document is still kerned");
        Equal(1, back.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Count, "the two settings are one font in the document");
        Equal(1, FontPrograms(saved).Count, "which is embedded once");

        // The standard and built-in fonts are one object for the whole process. They stay as they are too,
        // and the whole process has one face of each without kerning.
        var arimo = PdfFontFamily.Arimo.Regular;
        True(!arimo.WithKerning(false).Kerning && arimo.Kerning && ReferenceEquals(arimo, PdfFontFamily.Arimo.Regular), "the built-in face is not changed");
        True(ReferenceEquals(arimo.WithKerning(false), PdfFontFamily.Arimo.Regular.WithKerning(false)), "the built-in face has one face without kerning");
        True(!PdfFontFace.Helvetica.WithKerning(false).Kerning && PdfFontFace.Helvetica.Kerning, "the standard face is not changed");
        True(ReferenceEquals(PdfFontFace.Helvetica.WithKerning(false), PdfFontFace.Helvetica.WithKerning(false)), "the standard face has one face without kerning");
        True(ReferenceEquals(PdfFontFace.Helvetica, PdfFontFace.Helvetica.WithKerning(false).WithKerning(true)), "and that one gives the standard face back");
        True(Pull(arimo) < -1 && Math.Abs(Pull(arimo.WithKerning(false))) < 0.01, "a built-in font can be used without kerning");
    }

    [Fact]
    public static void AFontIsEmbeddedOnceHoweverItsKerningIsAskedFor()
    {
        // Five pages, each with one line of text. Which face a page is drawn with is the only difference between
        // the documents, and each document loads the font for itself.
        static byte[] FivePages(Func<PdfFontFace, Func<int, PdfFontFace>> faces)
        {
            var faceOfPage = faces(PdfFontFace.FromFile(Asset("DejaVuSans.ttf")));
            var doc = new PdfDocument { CompressObjects = false };
            for (int page = 0; page < 5; page++)
                doc.AddPage().Graphics.DrawString("AVATAR Wave To Yo, page 01234", new PdfFont(faceOfPage(page), 12), PdfColor.Black, 50, 50);
            return doc.ToArray();
        }

        var files = new (string Name, byte[] File)[]
        {
            ("kerned on every page", FivePages(loaded => _ => loaded)),
            ("without kerning, from one face that is kept", FivePages(loaded => { var kept = loaded.WithKerning(false); return _ => kept; })),
            ("without kerning, asked for on every page", FivePages(loaded => _ => loaded.WithKerning(false))),
            ("kerned and not, page by page", FivePages(loaded => page => page % 2 == 0 ? loaded : loaded.WithKerning(false))),
            ("there and back before every page", FivePages(loaded => page => loaded.WithKerning(false).WithKerning(true).WithKerning(page % 2 == 0))),
        };

        // The same glyphs are used in all of them, so they embed the same subset: once, and byte for byte the same.
        byte[] program = FontPrograms(files[0].File).Single().RawData.ToArray();
        True(program.Length > 5_000, "sanity: the font program is most of a file like this");
        foreach (var (name, file) in files)
        {
            var programs = FontPrograms(file);
            True(programs.Count == 1, $"The document drawn {name} embeds {programs.Count} font programs in {file.Length} bytes; one is enough.");
            True(programs[0].RawData.Span.SequenceEqual(program), $"The document drawn {name} embeds the same subset as the others.");
            // What is left to differ is five lines of text, written as one string or as kerned pieces.
            True(Math.Abs(file.Length - files[0].File.Length) < 600, $"The document drawn {name} is {file.Length} bytes; kerned on every page it is {files[0].File.Length}.");
        }
        Equal(files[1].File.Length, files[2].File.Length, "asking on every page gives the file that one kept face gives");
        Equal(files[3].File.Length, files[4].File.Length, "going there and back gives the file that asking once gives");

        // A flow document that takes a family without kerning for some of its paragraphs.
        var face = PdfFontFace.FromFile(Asset("DejaVuSans.ttf"));
        var flow = new Document { Font = new PdfFontFamily(face) };
        var section = flow.AddSection();
        for (int i = 0; i < 6; i++)
        {
            var paragraph = section.AddParagraph("AVATAR Wave To Yo, paragraph " + i);
            if (i % 2 == 1) paragraph.TextStyle.Font = new PdfFontFamily(face.WithKerning(false));
        }
        Equal(1, FontPrograms(flow.Render().ToArray()).Count, "font programs in a flow document that uses both settings");
    }

    [Fact]
    public static void TextInBothSettingsOfKerningIsPlacedAsInADocumentThatHasOnlyOne()
    {
        // The two settings share one font in a document. What each text is measured and drawn with must still be
        // its own setting: kerned text is narrower, so right-aligned and justified text sits elsewhere.
        const string line = "AVATAR Wave To Yo";
        string longText = string.Concat(Enumerable.Repeat("AVATAR Wave To Yo LT. ", 12));

        static PdfFontFace Load(bool kerning) => PdfFontFace.FromFile(Asset("DejaVuSans.ttf")).WithKerning(kerning);
        PdfDocument Drawn(params PdfFontFace[] faceOfPage)
        {
            var doc = new PdfDocument();
            foreach (var face in faceOfPage)
            {
                var g = doc.AddPage().Graphics;
                g.DrawString(line, new PdfFont(face, 12), PdfColor.Black, 50, 50);
                g.DrawText(longText, new PdfFont(face, 9), PdfColor.Black, new PdfRect(50, 80, 220, 300), TextAlignment.Justify);
                g.DrawText(line, new PdfFont(face, 9), PdfColor.Black, new PdfRect(50, 400, 220, 50), TextAlignment.Right);
            }
            return doc;
        }
        PdfDocument Flowed(params PdfFontFace[] faceOfPage)
        {
            var doc = new Document();
            var section = doc.AddSection();
            for (int i = 0; i < faceOfPage.Length; i++)
            {
                if (i > 0) section.AddPageBreak();
                var family = new PdfFontFamily(faceOfPage[i]);
                var justified = section.AddParagraph(longText);
                justified.TextStyle.Font = family;
                justified.Alignment = TextAlignment.Justify;
                var right = section.AddParagraph(line);
                right.TextStyle.Font = family;
                right.Alignment = TextAlignment.Right;
            }
            return doc.Render();
        }

        foreach (var make in new Func<PdfFontFace[], PdfDocument>[] { Drawn, Flowed })
        {
            var loaded = Load(true);
            byte[] saved = make(new[] { loaded, loaded.WithKerning(false), loaded }).ToArray();
            var both = PdfDocument.Open(saved);
            string kerned = ContentOf(RoundTrip(make(new[] { Load(true) })).Pages[0]);
            string plain = ContentOf(RoundTrip(make(new[] { Load(false) })).Pages[0]);
            // A justified line is written in pieces in both, for its wider spaces. Text that is not justified is in
            // pieces only where it is kerned: without kerning it is one string.
            True(kerned.Contains("] TJ") && !kerned.Contains("> Tj") && plain.Contains("> Tj"), "sanity: only the kerned text is written in kerned pieces");

            SameContent(kerned, ContentOf(both.Pages[0]), "the kerned page before the page without kerning");
            SameContent(plain, ContentOf(both.Pages[1]), "the page without kerning");
            SameContent(kerned, ContentOf(both.Pages[2]), "the kerned page after the page without kerning");
            Equal(1, FontPrograms(saved).Count, "font programs in the document with both settings");
        }

        var g = new PdfDocument().AddPage().Graphics;
        var face = Load(true);
        True(g.MeasureString(line, new PdfFont(face, 12)).Width < g.MeasureString(line, new PdfFont(face.WithKerning(false), 12)).Width - 1, "kerned text is measured narrower than the same text without kerning");

        static void SameContent(string alone, string together, string what)
        {
            if (alone != together) throw new Exception($"In a document that uses both settings of kerning, {what} is not what it is in a document of its own.\n  alone:    {alone}\n  together: {together}");
        }
    }

    [Fact]
    public static void OpenTypeAndCollectionFontsEmbed()
    {
        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        g.DrawString("Latin Modern", new PdfFont(PdfFontFace.FromFile(Asset("lmroman10-regular.otf")), 12), PdfColor.Black, 50, 50);
        var regular = PdfFontFace.FromFile(Asset("DejaVuSubset.ttc"), 0);
        var bold = PdfFontFace.FromFile(Asset("DejaVuSubset.ttc"), 1);
        g.DrawString("Collection", new PdfFont(bold, 12), PdfColor.Black, 50, 80);
        True(regular.Name != bold.Name, $"collection faces differ: {regular.Name} / {bold.Name}");
        True(new PdfFont(bold, 10).MeasureWidth("W") > new PdfFont(regular, 10).MeasureWidth("W"), "bold face is wider");
        Throws<ArgumentOutOfRangeException>(() => PdfFontFace.FromFile(Asset("DejaVuSubset.ttc"), 5));
        var fonts = RoundTrip(doc).Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values.Select(v => (PdfDictionary)v.Resolve()).ToList();
        var descendants = fonts.Select(x => (PdfDictionary)x.GetArray("DescendantFonts")![0]).ToList();
        True(descendants.Any(d => d.GetName("Subtype") == "CIDFontType0" && d.GetDict("FontDescriptor")!.Get("FontFile3") is PdfStream), "CFF font embedded as FontFile3");
        True(descendants.Any(d => d.GetName("Subtype") == "CIDFontType2" && d.GetDict("FontDescriptor")!.Get("FontFile2") is PdfStream), "TrueType face from the collection embedded");
    }

    [Fact]
    public static void MissingBoldAndItalicAreImitated()
    {
        var regularOnly = PdfFontFamily.FromFiles(Asset("DejaVuSans.ttf"));
        var withBold = PdfFontFamily.FromFiles(Asset("DejaVuSans.ttf"), bold: Asset("DejaVuSans-Bold.ttf"));
        string Render(PdfFontFamily family)
        {
            var doc = new Document { Font = family, Tagged = false };
            doc.AddSection().AddParagraph().AddText("plain ").AddBold("bold ").AddItalic("italic");
            return ContentOf(RoundTrip(doc.Render()).Pages[0]);
        }
        string faked = Render(regularOnly), real = Render(withBold), builtIn = Render(PdfFontFamily.Helvetica);
        True(faked.Contains("2 Tr") && faked.Contains("0.2126"), "a family with only a regular file still shows bold and italic");
        True(!real.Contains("2 Tr") && real.Contains("0.2126"), "a real bold file is used when there is one; italic is still imitated");
        True(!builtIn.Contains("2 Tr") && !builtIn.Contains("0.2126"), "families with all four faces are never imitated");
    }

    // ---- from the code review. These were known defects until NUXPDF-28; HostileFontTests has more on each. ----

    /// <summary>What the review's fuzzing did with every damaged font: load it, measure with it, draw with it, save.</summary>
    private static void UseFont(byte[] fontFile)
    {
        var face = PdfFontFace.FromBytes(fontFile);
        _ = face.Name; _ = face.FamilyName;
        var font = new PdfFont(face, 11);
        _ = font.MeasureWidth("AVATAR Wave To Yo LT \u00E9\u0416\u4E2D");
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString("AVATAR Wave To Yo LT \u00E9\u0416 fi", font, PdfColor.Black, 20, 40);
        var laidOut = new Document { Font = new PdfFontFamily(face) };
        laidOut.AddSection().AddParagraph("Kerned Text: AV To Wa Yo LT ").AddBold("bold").AddItalic(" italic");
        _ = laidOut.Render().ToArray();
        _ = doc.ToArray();
    }

    /// <summary>The README promises that damaged input is either accepted or rejected with one of these.</summary>
    private static bool AcceptedOrDocumented(Exception? thrown) => thrown is null or PdfNotSupportedException or PdfFormatException;
    private static bool RejectedAsDocumented(Exception? thrown) => thrown is PdfNotSupportedException or PdfFormatException;

    [Fact]
    public static void AFontWithExchangedBytesFailsOnlyWithADocumentedException()
    {
        // The review's sample fuzz-media-01: DejaVuSans-Bold.ttf with two runs of 60 bytes exchanged.
        var font = File.ReadAllBytes(Asset("DejaVuSans-Bold.ttf"));
        for (int i = 0; i < 60; i++) (font[47721 + i], font[441194 + i]) = (font[441194 + i], font[47721 + i]);
        var thrown = Record.Exception(() => UseFont(font));

        // Before NUXPDF-28 the font loaded, and measuring text with it threw ArgumentOutOfRangeException.
        Assert.True(AcceptedOrDocumented(thrown), $"undocumented exception: {thrown?.GetType().Name}");
    }

    [Fact]
    public static void AFontCollectionWithMissingBytesFailsOnlyWithADocumentedException()
    {
        // The review's sample fuzz-media-02: DejaVuSubset.ttc with 117 bytes cut out.
        var whole = File.ReadAllBytes(Asset("DejaVuSubset.ttc"));
        var font = whole[..14681].Concat(whole[(14681 + 117)..]).ToArray();
        var thrown = Record.Exception(() => UseFont(font));

        // Before NUXPDF-28 the font loaded, and reading its name threw ArgumentOutOfRangeException.
        Assert.True(AcceptedOrDocumented(thrown), $"undocumented exception: {thrown?.GetType().Name}");
    }

    [Fact]
    public static void KerningClassCountsAreCheckedWhenAFontIsLoaded()
    {
        // Both fonts below claim far more kerning classes than their table holds. They are only loaded here,
        // never used: before NUXPDF-28 the first measurement of text allocated a classes-by-classes table,
        // 763 MB for the first font and 8 GB for the second.
        const int classCounts = 35670;   // two 16-bit counts of the first class-based kerning subtable
        var original = File.ReadAllBytes(Asset("DejaVuSans-Bold.ttf"));
        Equal(5, original[classCounts] << 8 | original[classCounts + 1], "first class count of the unchanged font");
        Equal(2, original[classCounts + 2] << 8 | original[classCounts + 3], "second class count of the unchanged font");

        // The review's four changed bytes: 20000 x 20000 classes.
        var fourBytes = (byte[])original.Clone();
        fourBytes[classCounts] = fourBytes[classCounts + 2] = 20000 >> 8;
        fourBytes[classCounts + 1] = fourBytes[classCounts + 3] = 20000 & 0xFF;
        // The review's sample fuzz-media-03: eleven bytes of 0xFF that end on the class counts, 65535 x 65535.
        var fuzzSample = (byte[])original.Clone();
        Array.Fill(fuzzSample, (byte)0xFF, 35663, 11);

        var fourBytesThrown = Record.Exception(() => PdfFontFace.FromBytes(fourBytes));
        var fuzzSampleThrown = Record.Exception(() => PdfFontFace.FromBytes(fuzzSample));

        // Before NUXPDF-28 both fonts loaded without complaint. Either documented exception is a correct
        // rejection, and it comes at load.
        Assert.True(RejectedAsDocumented(fourBytesThrown), $"four changed bytes: {fourBytesThrown?.GetType().Name ?? "loaded without error"}");
        Assert.True(RejectedAsDocumented(fuzzSampleThrown), $"fuzz sample: {fuzzSampleThrown?.GetType().Name ?? "loaded without error"}");
    }

    /// <summary>
    /// True when a property of a shared object can be set from outside. The value written is the one the
    /// property already has, so tests that run at the same time are not disturbed.
    /// </summary>
    private static bool AcceptsAWrite(object shared, string property)
    {
        var p = shared.GetType().GetProperty(property)!;
        var setter = p.SetMethod;
        if (setter is null || !setter.IsPublic) return false;
        if (setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit))) return false;   // init-only
        try { setter.Invoke(shared, new[] { p.GetValue(shared) }); return true; }
        catch (System.Reflection.TargetInvocationException) { return false; }
    }

    [Fact]
    public static void SharedStandardFontsCannotBeChanged()
    {
        // The review's finding L7: both objects are the same for every caller, and both had a public setter, so
        // one caller could change the font for every document in the process.
        True(ReferenceEquals(PdfFontFace.Helvetica, PdfFontFace.Helvetica), "every caller gets the same standard face");
        True(ReferenceEquals(PdfFontFamily.Helvetica, PdfFontFamily.Helvetica), "every caller gets the same standard family");
        Assert.False(AcceptsAWrite(PdfFontFace.Helvetica, nameof(PdfFontFace.Kerning)), "PdfFontFace.Helvetica is shared and its Kerning can be set");
        Assert.False(AcceptsAWrite(PdfFontFamily.Helvetica, nameof(PdfFontFamily.Name)), "PdfFontFamily.Helvetica is shared and its Name can be set");
    }

    /// <summary>The font objects that are one and the same for every document and thread in the process.</summary>
    private static IEnumerable<(string Name, object Shared)> SharedFontObjects()
    {
        foreach (var property in typeof(PdfFontFace).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            if (property.PropertyType == typeof(PdfFontFace)) yield return ("PdfFontFace." + property.Name, property.GetValue(null)!);
        foreach (var property in typeof(PdfFontFamily).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
        {
            if (property.PropertyType != typeof(PdfFontFamily)) continue;
            var family = (PdfFontFamily)property.GetValue(null)!;
            yield return ("PdfFontFamily." + property.Name, family);
            foreach (var (style, face) in new[] { ("Regular", family.Regular), ("Bold", family.Bold), ("Italic", family.Italic), ("BoldItalic", family.BoldItalic) })
                yield return ($"PdfFontFamily.{property.Name}.{style}", face);
        }
    }

    [Fact]
    public static void NoSharedFontObjectHasAnythingACallerCanSet()
    {
        var shared = SharedFontObjects().ToList();
        // Twelve standard faces, and six families of four faces each: three standard, three built in.
        Equal(12 + 6 * 5, shared.Count, "shared font objects");
        foreach (var (name, value) in shared)
        {
            Assert.True(TestSupport.WritableMembers(value.GetType()).Count == 0, $"{name} can be changed through {string.Join(", ", TestSupport.WritableMembers(value.GetType()))}");
            // Asking again gives the same object, so what one caller could change, every caller would see.
            object again = name.Split('.') switch
            {
                ["PdfFontFace", var face] => typeof(PdfFontFace).GetProperty(face)!.GetValue(null)!,
                ["PdfFontFamily", var family] => typeof(PdfFontFamily).GetProperty(family)!.GetValue(null)!,
                ["PdfFontFamily", var family, var style] => typeof(PdfFontFamily).GetProperty(style)!.GetValue(typeof(PdfFontFamily).GetProperty(family)!.GetValue(null))!,
                _ => throw new InvalidOperationException(name),
            };
            True(ReferenceEquals(value, again), name + " is one object for the whole process");
        }
    }

    [Fact]
    public static void AFamilyIsNamedWhenItIsMade()
    {
        var face = PdfFontFace.FromFile(Asset("DejaVuSans.ttf"));
        Equal("DejaVu Sans", new PdfFontFamily(face).Name, "a family takes its name from the regular face");
        var named = new PdfFontFamily(face) { Name = "House Sans" };
        Equal("House Sans", named.Name);
        var doc = new Document { Font = named };
        doc.AddSection().AddParagraph("x");
        True(doc.ToRtf().Contains("House Sans"), "the name given to the family is the one written to RTF");
    }

    [Fact]
    public static void AFontKeepsACopyOfTheBytesItWasLoadedFrom()
    {
        byte[] file = File.ReadAllBytes(Asset("DejaVuSans.ttf"));
        var face = PdfFontFace.FromBytes(file);
        // The caller's array is theirs again once the font is loaded: clearing it must not reach the font.
        Array.Clear(file);

        static byte[] Embedded(PdfFontFace font)
        {
            var doc = new PdfDocument();
            doc.AddPage().Graphics.DrawString("AVATAR Wave To Yo ЖΩ", new PdfFont(font, 12), PdfColor.Black, 50, 50);
            var written = RoundTrip(doc).Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values.Select(v => (PdfDictionary)v.Resolve()).Single();
            var descriptor = ((PdfDictionary)written.GetArray("DescendantFonts")![0]).GetDict("FontDescriptor")!;
            return ((PdfStream)descriptor.Get("FontFile2")!).Decode();
        }
        var untouched = PdfFontFace.FromFile(Asset("DejaVuSans.ttf"));
        Equal("DejaVuSans", face.Name);
        Near(new PdfFont(untouched, 10).MeasureWidth("AVATAR Wave"), new PdfFont(face, 10).MeasureWidth("AVATAR Wave"), "widths and kerning are read after the array was cleared");
        True(Embedded(untouched).SequenceEqual(Embedded(face)), "the embedded font is the one that was loaded, not the cleared array");
        Throws<ArgumentNullException>(() => PdfFontFace.FromBytes(null!));
    }
}

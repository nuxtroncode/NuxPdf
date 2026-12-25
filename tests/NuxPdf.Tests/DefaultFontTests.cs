using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;

/// <summary>The font a document uses when it names none, and the built-in families asked for by name.</summary>
public static class DefaultFontTests
{
    private static byte[] Saved(Document doc)
    {
        using var saved = new MemoryStream();
        doc.Save(saved);
        return TestOutput.Record(saved.ToArray());
    }

    /// <summary>The saved file as text, with its objects written out one by one so that their keys can be searched.</summary>
    private static string Uncompressed(Document doc)
    {
        var pdf = doc.Render();
        pdf.CompressObjects = false;
        return Encoding.Latin1.GetString(pdf.ToArray());
    }

    /// <summary>The distinct fonts the pages of a document use, read back from the saved file, in name order.</summary>
    private static List<PdfDictionary> FontsOf(Document doc) =>
        PdfDocument.Open(Saved(doc)).Pages
            .SelectMany(page => page.Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values)
            .Select(font => (PdfDictionary)font.Resolve())
            .DistinctBy(font => font.GetName("BaseFont"))
            .OrderBy(font => WithoutSubsetTag(font.GetName("BaseFont")!), StringComparer.Ordinal)
            .ToList();

    /// <summary>A font name without the six letters and plus sign that mark an embedded subset.</summary>
    private static string WithoutSubsetTag(string baseFont) => Regex.Replace(baseFont, "^[A-Z]{6}\\+", "");

    /// <summary>The name of an embedded font, which must carry a subset tag.</summary>
    private static string NameOf(PdfDictionary font)
    {
        string name = font.GetName("BaseFont")!;
        Assert.Matches("^[A-Z]{6}\\+", name);
        return WithoutSubsetTag(name);
    }

    private static PdfDictionary DescriptorOf(PdfDictionary font) =>
        ((PdfDictionary)font.GetArray("DescendantFonts")![0].Resolve()).GetDict("FontDescriptor")!;

    private static string ToUnicodeOf(PdfDictionary font) =>
        Encoding.ASCII.GetString(((PdfStream)font.Get("ToUnicode")!.Resolve()).Decode());

    private static void AssertEmbedded(PdfDictionary font)
    {
        Assert.Equal("Type0", font.GetName("Subtype"));
        var file = Assert.IsType<PdfStream>(DescriptorOf(font).Get("FontFile2")?.Resolve());
        Assert.True(file.Decode().Length > 1000, "the font program is in the file");
    }

    /// <summary>
    /// The text of each page as a reader gets it: the glyph numbers in the page content, turned back into
    /// characters with the character map of the font that is selected at that point.
    /// </summary>
    /// <remarks>
    /// This shows that the text can be found, copied and read aloud. It cannot show that a glyph has the right
    /// shape: the map and the glyph numbers come from the same lookup. A glyph the font does not have is not in
    /// the map, so text with a missing character makes this throw.
    /// </remarks>
    private static List<string> TextOf(Document doc)
    {
        var pages = new List<string>();
        foreach (var page in PdfDocument.Open(Saved(doc)).Pages)
        {
            var maps = new Dictionary<string, Dictionary<string, string>>();
            foreach (var (name, font) in page.Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries)
            {
                var characters = maps[name] = new Dictionary<string, string>();
                foreach (Match section in Regex.Matches(ToUnicodeOf((PdfDictionary)font.Resolve()), "beginbfchar(.*?)endbfchar", RegexOptions.Singleline))
                    foreach (Match entry in Regex.Matches(section.Groups[1].Value, "<([0-9A-F]{4})> <([0-9A-F]+)>"))
                        characters[entry.Groups[1].Value] = Encoding.BigEndianUnicode.GetString(Convert.FromHexString(entry.Groups[2].Value));
            }
            var text = new StringBuilder();
            Dictionary<string, string>? selected = null;
            // Either a font being selected ("/F1 11 Tf") or a string of four-digit glyph numbers being shown.
            foreach (Match step in Regex.Matches(TestSupport.ContentOf(page), @"/(\S+)\s+[0-9.]+\s+Tf|<([0-9A-Fa-f]+)>"))
            {
                if (step.Groups[1].Success) selected = maps[step.Groups[1].Value];
                else
                    foreach (var glyph in step.Groups[2].Value.ToUpperInvariant().Chunk(4))
                        text.Append(selected![new string(glyph)]);
            }
            pages.Add(text.ToString());
        }
        return pages;
    }

    [Fact]
    public static void TextInTheDefaultFontReadsBackAsWritten()
    {
        const string text = "Hello, Ελληνικά, Кириллица — “quoted” €5 AVATAR";
        var doc = new Document();
        doc.AddSection().AddParagraph(text);

        Assert.Equal([text], TextOf(doc));
    }

    [Fact]
    public static void TheDefaultFontFlowsOverPagesWithItsFooter()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        for (int i = 1; i <= 120; i++) section.AddParagraph($"Paragraph {i}.");

        var pages = TextOf(doc);

        Assert.InRange(pages.Count, 2, 6);
        for (int i = 0; i < pages.Count; i++) Assert.Contains($"Page {i + 1} of {pages.Count}", pages[i]);
        Assert.Contains("Paragraph 1.", pages[0]);
        Assert.Contains("Paragraph 120.", pages[^1]);
        // Every paragraph is there once, and they are in order.
        string all = string.Concat(pages);
        int at = 0;
        for (int i = 1; i <= 120; i++)
        {
            Assert.Single(Regex.Matches(all, Regex.Escape($"Paragraph {i}.")));
            at = all.IndexOf($"Paragraph {i}.", at, StringComparison.Ordinal);
            Assert.True(at >= 0, $"paragraph {i} is out of order");
        }
    }

    // The next three repeat layout tests that LayoutTests runs in the standard font, because the default font
    // is what most documents use.

    [Fact]
    public static void ATableHeaderInTheDefaultFontRepeatsOnEveryPage()
    {
        var doc = new Document();
        var table = doc.AddSection().AddTable();
        table.AddColumn(100);
        table.AddColumn();
        table.AddHeaderRow("Key", "HeaderMarker");
        for (int i = 0; i < 150; i++) table.AddRow("k" + i, "v" + i);

        var pages = TextOf(doc);

        Assert.True(pages.Count >= 3, $"the table spans pages, found {pages.Count}");
        Assert.All(pages, page => Assert.StartsWith("KeyHeaderMarker", page));
        Assert.All(pages, page => Assert.Single(Regex.Matches(page, "HeaderMarker")));
        Assert.StartsWith("KeyHeaderMarkerk0v0k1v1", pages[0]);
        Assert.EndsWith("k149v149", pages[^1]);
    }

    [Fact]
    public static void AHeadingInTheDefaultFontStaysWithTheParagraphAfterIt()
    {
        // Push the heading down one line at a time, across the end of the first page and beyond. Wherever it
        // lands, its paragraph starts on the same page, so it is never the last thing on a page.
        var pageCounts = new HashSet<int>();
        for (int lines = 20; lines <= 70; lines++)
        {
            var doc = new Document();
            var section = doc.AddSection();
            for (int i = 0; i < lines; i++) section.AddParagraph("Filler");
            section.AddHeading("KeepMe", 2);
            section.AddParagraph("FollowsTheHeading");

            var pages = TextOf(doc);

            var withHeading = Assert.Single(pages, page => page.Contains("KeepMe"));
            Assert.Contains("KeepMeFollowsTheHeading", withHeading);
            pageCounts.Add(pages.Count);
        }
        // The heading did cross a page boundary on the way.
        Assert.Contains(1, pageCounts);
        Assert.Contains(2, pageCounts);
    }

    [Fact]
    public static void AContentsListInTheDefaultFontNamesHeadingsWithTheirPage()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddTableOfContents();
        section.AddHeading("First");
        section.AddPageBreak();
        section.AddHeading("Second");
        section.AddParagraph("Body");

        var pages = TextOf(doc);

        Assert.Equal(2, pages.Count);
        // The contents list: each heading, its leader dots, its page number. Then the first heading itself.
        Assert.Matches(@"^First[. ]*1Second[. ]*2First$", pages[0]);
        Assert.Equal("SecondBody", pages[1]);
    }

    [Fact]
    public static void DocumentsInTheDefaultFontRenderTheSameFromManyThreads()
    {
        // Every document in the process shares the one built-in font, as the requests of a web application do.
        // The font is loaded before the threads start; this is about using it, not about loading it.
        static Document Build(int seed)
        {
            var doc = new Document();
            var section = doc.AddSection();
            for (int i = 0; i < 40 + seed; i++) section.AddParagraph($"Wave To Yo AVATAR {seed} Ελληνικά {i} Кириллица");
            return doc;
        }
        // The page content holds the glyph numbers and the kerning between them, so it is compared whole.
        static List<string> Contents(Document doc) => PdfDocument.Open(Saved(doc)).Pages.Select(TestSupport.ContentOf).ToList();
        var expected = Enumerable.Range(0, 4).Select(seed => Contents(Build(seed))).ToList();
        Assert.Contains("] TJ", expected[0][0]);   // kerned text is there to be compared
        var results = new List<string>[48];

        Parallel.For(0, results.Length, new ParallelOptions { MaxDegreeOfParallelism = 12 }, i => results[i] = Contents(Build(i % 4)));

        for (int i = 0; i < results.Length; i++) Assert.Equal(expected[i % 4], results[i]);
    }

    [Fact]
    public static void ADocumentThatNamesNoFontEmbedsArimo()
    {
        // The whole "hello" a new user writes: no font is set anywhere.
        var doc = new Document();
        doc.AddSection().AddParagraph("Hello, Ελληνικά, Кириллица");

        var font = Assert.Single(FontsOf(doc));

        Assert.Equal("Arimo-Regular", NameOf(font));
        AssertEmbedded(font);
        // The search that TheStandardFontsAreUsedWhenAskedFor relies on does find an embedded font.
        Assert.Contains("/FontFile2", Uncompressed(doc));
        // Greek and Cyrillic are drawn with real glyphs and can be searched and copied.
        string toUnicode = ToUnicodeOf(font);
        Assert.Contains("> <0395>", toUnicode); // Ε
        Assert.Contains("> <03AC>", toUnicode); // ά
        Assert.Contains("> <041A>", toUnicode); // К
        Assert.Contains("> <0446>", toUnicode); // ц
    }

    [Fact]
    public static void TheDefaultFontKeepsASmallDocumentSmall()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph("Hello, PDF");

        // Only the glyphs that are used are embedded, not the 440 KB font.
        Assert.InRange(Saved(doc).Length, 2_000, 30_000);
    }

    [Fact]
    public static void BoldAndItalicTextUseTheBuiltInBoldAndItalicFaces()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph().AddText("plain ").AddBold("bold ").AddItalic("italic ")
            .AddText("both", new TextStyle { Bold = true, Italic = true });

        var fonts = FontsOf(doc);

        Assert.Equal(["Arimo-Bold", "Arimo-BoldItalic", "Arimo-Italic", "Arimo-Regular"], fonts.Select(NameOf));
        Assert.All(fonts, AssertEmbedded);
    }

    [Fact]
    public static void HeadingsAndTablesUseTheDefaultFontToo()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddHeading("Report");
        var table = section.AddTable();
        table.AddColumn();
        table.AddHeaderRow("Item");
        table.AddRow("Widgets");
        section.Footer.AddParagraph("Page ").AddPageNumber();

        var fonts = FontsOf(doc);

        Assert.All(fonts, font => Assert.StartsWith("Arimo-", NameOf(font)));
        Assert.All(fonts, AssertEmbedded);
    }

    public static TheoryData<string, string> StandardFamilies => new()
    {
        { "Helvetica", "Helvetica" },
        { "Times", "Times-Roman" },
        { "Courier", "Courier" },
    };

    [Theory]
    [MemberData(nameof(StandardFamilies))]
    public static void TheStandardFontsAreUsedWhenAskedFor(string family, string baseFont)
    {
        var standard = family switch { "Helvetica" => PdfFontFamily.Helvetica, "Times" => PdfFontFamily.Times, _ => PdfFontFamily.Courier };
        var doc = new Document { Font = standard };
        doc.AddSection().AddParagraph("Hello");

        var font = Assert.Single(FontsOf(doc));

        Assert.Equal("Type1", font.GetName("Subtype"));
        Assert.Equal(baseFont, font.GetName("BaseFont"));
        Assert.Null(font.Get("FontDescriptor"));
        // Nothing is embedded: no font program anywhere in the file.
        Assert.DoesNotContain("/FontFile", Uncompressed(doc));
    }

    public static TheoryData<string> OtherBuiltInFamilies => new() { "Tinos", "Cousine" };

    [Theory]
    [MemberData(nameof(OtherBuiltInFamilies))]
    public static void TinosAndCousineAreAvailableByName(string family)
    {
        var doc = new Document { Font = family == "Tinos" ? PdfFontFamily.Tinos : PdfFontFamily.Cousine };
        doc.AddSection().AddParagraph().AddText("plain ").AddBold("bold");

        var fonts = FontsOf(doc);

        Assert.Equal([$"{family}-Bold", $"{family}-Regular"], fonts.Select(NameOf));
        Assert.All(fonts, AssertEmbedded);
    }

    [Fact]
    public static void ABuiltInFamilyIsLoadedOnceAndHasFourRealFaces()
    {
        Assert.Same(PdfFontFamily.Arimo, PdfFontFamily.Arimo);
        Assert.Same(PdfFontFamily.Tinos, PdfFontFamily.Tinos);
        Assert.Same(PdfFontFamily.Cousine, PdfFontFamily.Cousine);

        foreach (var (family, name) in new[] { (PdfFontFamily.Arimo, "Arimo"), (PdfFontFamily.Tinos, "Tinos"), (PdfFontFamily.Cousine, "Cousine") })
        {
            Assert.Equal(name, family.Name);
            Assert.Equal($"{name}-Regular", family.Regular.Name);
            Assert.Equal($"{name}-Bold", family.Bold.Name);
            Assert.Equal($"{name}-Italic", family.Italic.Name);
            Assert.Equal($"{name}-BoldItalic", family.BoldItalic.Name);
            // Bold and italic are the fonts' own faces, never an imitation made from the regular one.
            foreach (var (bold, italic) in new[] { (true, false), (false, true), (true, true) })
            {
                var (face, fakeBold, fakeItalic) = family.Resolve(bold, italic);
                Assert.Same(family.Get(bold, italic), face);
                Assert.False(fakeBold || fakeItalic, $"{name} bold={bold} italic={italic} is imitated");
            }
        }
    }

    public static TheoryData<string, string> Scripts => new()
    {
        { "Latin with accents", "Crème brûlée, Ærøskøbing, Łódź, İstanbul" },
        { "Greek", "Ελληνικά άέήίόύώ" },
        { "Cyrillic", "Кириллица Ёжик Її" },
        { "Hebrew letters", "עברית" },
        { "Vietnamese", "Tiếng Việt" },
        { "Symbols", "€ £ ¥ © ® ™ – — … “ ” • °" },
    };

    [Theory]
    [MemberData(nameof(Scripts))]
    public static void EveryBuiltInFaceHasTheCharactersItsDescriptionNames(string script, string sample)
    {
        foreach (var family in new[] { PdfFontFamily.Arimo, PdfFontFamily.Tinos, PdfFontFamily.Cousine })
            foreach (var face in new[] { family.Regular, family.Bold, family.Italic, family.BoldItalic })
            {
                var font = Assert.IsType<TrueTypeFontFace>(face);
                foreach (var rune in sample.EnumerateRunes().Where(rune => !Rune.IsWhiteSpace(rune)))
                    Assert.True(font.GlyphFor(rune.Value) != 0, $"{face.Name} has no glyph for '{rune}' (U+{rune.Value:X4}), {script}.");
            }
    }

    [Fact]
    public static void TheDocumentFontCannotBeSetToNothing()
    {
        var doc = new Document();

        Assert.Throws<ArgumentNullException>(() => doc.Font = null!);

        Assert.Same(PdfFontFamily.Arimo, doc.Font);
    }

    [Fact]
    public static void RtfNamesAFontEveryComputerHasForABuiltInFamily()
    {
        var builtIn = new Document();
        builtIn.AddSection().AddParagraph("Hello");
        var standard = new Document { Font = PdfFontFamily.Helvetica };
        standard.AddSection().AddParagraph("Hello");
        var serif = new Document { Font = PdfFontFamily.Tinos };
        serif.AddSection().AddParagraph().AddText("Hello ").AddText("code", new TextStyle { Font = PdfFontFamily.Cousine });

        // Arimo is rarely installed. Arial has the same character widths, so lines break in nearly the same places.
        Assert.Contains("{\\fonttbl{\\f0\\fnil Arimo{\\*\\falt Arial};}}", builtIn.ToRtf());
        // The standard Helvetica has always been written to RTF as Arial, with nothing to fall back to.
        Assert.Contains("{\\fonttbl{\\f0\\fnil Arial;}}", standard.ToRtf());
        Assert.Contains("{\\fonttbl{\\f0\\fnil Tinos{\\*\\falt Times New Roman};}{\\f1\\fnil Cousine{\\*\\falt Courier New};}}", serif.ToRtf());
    }
}

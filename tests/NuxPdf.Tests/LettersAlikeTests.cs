using System.Buffers.Binary;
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
/// Characters that share one glyph in a font, such as the Latin and the Cyrillic schwa (NUXPDF-311): where a document has both, each is copied and searched as itself.
/// </summary>
public static class LettersAlikeTests
{
    private const string Pairs = "\u0259\u04D9 \u018F\u04D8 ;\u037E";
    private static readonly PdfFontFamily[] Families = [PdfFontFamily.Arimo, PdfFontFamily.Tinos, PdfFontFamily.Cousine];

    private static PdfDocument Drawn(PdfFontFace face, params string[] pages)
    {
        var pdf = new PdfDocument();
        foreach (string text in pages) pdf.AddPage(new PageSize(400, 100)).Graphics.DrawString(text, new PdfFont(face, 20), PdfColor.Black, 20, 40);
        return pdf;
    }

    private static PdfDictionary FontOf(PdfPage page) => (PdfDictionary)page.Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values.Single().Resolve();
    private static PdfDictionary CidFontOf(PdfPage page) => (PdfDictionary)FontOf(page).GetArray("DescendantFonts")!.Items[0].Resolve();

    /// <summary>What the codes of a page stand for by the font's map, one after the other.</summary>
    private static string Said(PdfPage page)
    {
        var map = Regex.Matches(Encoding.ASCII.GetString(((PdfStream)FontOf(page).Get("ToUnicode")!).Decode()), "(?m)^<([0-9A-F]{4})> <([0-9A-F]{4})>$")
            .Where(match => match.Groups[1].Value != "0000").ToDictionary(match => match.Groups[1].Value, match => (char)Convert.ToInt32(match.Groups[2].Value, 16));
        string codes = string.Concat(Regex.Matches(Regex.Replace(ContentOf(page), "/ActualText <[0-9A-F]+>", ""), "<([0-9A-F]+)>").Select(match => match.Groups[1].Value));
        return string.Concat(Enumerable.Range(0, codes.Length / 4).Select(i => map[codes.Substring(i * 4, 4)]));
    }

    [Fact]
    public static void EachIsReadAsItself()
    {
        string[] texts = [Pairs, "a b\u00A0c d\u00A0e"], turned = [string.Concat(Pairs.Reverse()), "a\u00A0b c"];
        foreach (var family in Families)
            foreach (var face in new[] { family.Regular, family.Bold!, family.Italic!, family.BoldItalic! })
                foreach (var pages in new[] { texts, turned })
                {
                    byte[] file = TestOutput.Record(Drawn(face, pages).ToArray());
                    using (var read = PdfDocument.Open(file)) Equal(string.Concat(pages), string.Concat(read.Pages.Select(Said)), $"{face.Name}:");
                    if (ReferenceEquals(face, family.Regular)) Assert.StartsWith(pages[0], IndependentReader.TextOf(file), StringComparison.Ordinal);
                }
    }

    /// <summary>
    /// Every character the built-in fonts have, all in one document, but for the marks that go onto a letter: those say what they stand for with their letter,
    /// for which LettersWithMarksTests has the tests. Hebrew is drawn from right to left, so the order on a page is left out of it.
    /// </summary>
    [Fact]
    public static void NoCharacterOfTheBuiltInFontsIsReadAsAnother()
    {
        foreach (var family in Families)
        {
            var all = Enumerable.Range(0x21, 0xD800 - 0x21).Where(c => family.Regular.Printable(c) == c && family.Regular.Has(c)).Select(c => (char)c)
                .Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)).ToArray();
            True(all.Length > 1000, "characters");
            var pdf = Drawn(family.Regular, all.Chunk(200).Select(some => new string(some)).ToArray());
            using var read = PdfDocument.Open(TestOutput.Record(pdf.ToArray()));
            Equal(string.Concat(all), string.Concat(read.Pages.SelectMany(Said).Order()), family.Regular.Name);
        }
    }

    /// <summary>The second glyph is the first one again: the same drawing with the same width, in the table of the font file too.</summary>
    [Fact]
    public static void BothLookTheSame()
    {
        const string latin = "\u0259 \u018F ; a b", other = "\u04D9 \u04D8 \u037E a\u00A0b";
        foreach (var family in Families)
        {
            byte[] file = TestOutput.Record(Drawn(family.Regular, latin, other).ToArray());
            var pictures = IndependentReader.RenderEveryPage(file);
            True(pictures[0].Rgb.AsSpan().SequenceEqual(pictures[1].Rgb), $"{family.Regular.Name}: the two pages look the same");
            True(pictures[0].Rgb.Any(b => b < 128), "something is drawn");
            using var read = PdfDocument.Open(file);
            WidthsAgree(read.Pages[0]);
        }
    }

    private static void WidthsAgree(PdfPage page)
    {
        var cid = CidFontOf(page);
        byte[] font = ((PdfStream)cid.GetDict("FontDescriptor")!.Get("FontFile2")!).Decode();
        int Table(string tag) { for (int at = 12; ; at += 16) if (Encoding.ASCII.GetString(font, at, 4) == tag) return BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(at + 8)); }
        int U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(at));
        int glyphs = U16(Table("maxp") + 4), metrics = U16(Table("hhea") + 34), unit = U16(Table("head") + 18);
        var widths = cid.GetArray("W")!;
        for (int i = 0; i < widths.Count; i += 2)
        {
            int code = ((PdfNumber)widths.Items[i]).AsInt;
            True(code < glyphs, $"the font file has glyph {code}");
            Near(((PdfNumber)((PdfArray)widths.Items[i + 1]).Items[0]).Value, U16(Table("hmtx") + 4 * Math.Min(code, metrics - 1)) * 1000.0 / unit, $"glyph {code}, width");
        }
    }

    /// <summary>The number of a second glyph depends on the character alone, so documents share the font whatever else they have; and a part that is cut off keeps what it shows.</summary>
    [Fact]
    public static void MergedDocumentsShareTheFont()
    {
        var face = PdfFontFamily.Tinos.Regular;
        string[] texts = ["a b\u00A0c", "\u0259\u04D9 a b", ";\u037E \u0259\u04D9 b\u00A0c"];
        var merged = RoundTrip(PdfDocument.Merge(texts.Select(text => Drawn(face, text)).ToArray()));
        Assert.Single(FontPrograms(merged.ToArray()));
        for (int i = 0; i < texts.Length; i++) Equal(texts[i], Said(merged.Pages[i]));
        for (int i = 0; i < texts.Length; i++)
        {
            var part = new PdfDocument();
            part.ImportPages(merged, i, 1);
            var saved = RoundTrip(part);
            Equal(texts[i], Said(saved.Pages[0]));
            Equal(texts[i].Distinct().Count(), CidFontOf(saved.Pages[0]).GetArray("W")!.Count / 2, "letters in the font of the part:");
            Equal(Regex.Replace(texts[i], @"\s", " "), IndependentReader.TextOf(saved.ToArray()));
        }
    }

    [Fact]
    public static void AFontWithAllWeightsHasThemInItsWeight()
    {
        // B has the glyph of A in this font.
        var face = PdfFontFace.FromBytes(VariableFont.File(VariableFont.Tables(ascii: true)));
        foreach (var one in new[] { face, face.BoldInFile })
        {
            byte[] file = Drawn(one, "AAA", "BBB").ToArray();
            using var read = PdfDocument.Open(file);
            Equal("AAA", Said(read.Pages[0]));
            Equal("BBB", Said(read.Pages[1]));
            WidthsAgree(read.Pages[0]);
            var pictures = IndependentReader.RenderEveryPage(file);
            True(pictures[0].Rgb.AsSpan().SequenceEqual(pictures[1].Rgb), $"{one.Name}: the two pages look the same");
        }
    }

    /// <summary>The signs that Cousine has from another font keep their numbers before the second glyphs.</summary>
    [Fact]
    public static void BorrowedSignsAndSecondGlyphsGoTogether()
    {
        const string text = "\u20BD\u0259\u04D9\u20B8";
        byte[] file = TestOutput.Record(Drawn(PdfFontFamily.Cousine.Regular, text, "\u20BD\u04D9\u0259\u20B8").ToArray());
        using var read = PdfDocument.Open(file);
        Equal(text, Said(read.Pages[0]));
        WidthsAgree(read.Pages[0]);
        var pictures = IndependentReader.RenderEveryPage(file);
        True(pictures[0].Rgb.AsSpan().SequenceEqual(pictures[1].Rgb), "the two pages look the same");
    }

    /// <summary>A letter with an accent that Unicode has no one character for: its letter stands for itself too, not only the text that is said for the whole (/ActualText).</summary>
    [Fact]
    public static void WithAnAccentEachIsItselfToo()
    {
        const string text = "\u0259\u04D9\u0301 \u04D9 \u0259\u0301", other = "\u04D9\u0301 \u0259\u0301";
        foreach (var family in Families)
        {
            byte[] file = TestOutput.Record(Drawn(family.Regular, text, other).ToArray());
            using var read = PdfDocument.Open(file);
            Equal(text, Said(read.Pages[0]), $"{family.Regular.Name}:");
            Equal(other, Said(read.Pages[1]), $"{family.Regular.Name}:");
            Equal(text, read.Pages[0].ReadText().Text, $"{family.Regular.Name}, read:");
            WidthsAgree(read.Pages[0]);
        }
        // Without the other one there is no second glyph.
        Equal(2, CidFontOf(RoundTrip(Drawn(PdfFontFamily.Tinos.Regular, "\u04D9\u0301")).Pages[0]).GetArray("W")!.Count / 2, "glyphs:");
    }

    /// <summary>With one of the two there is no second glyph, whichever it is.</summary>
    [Fact]
    public static void ADocumentWithOneOfThemHasOneGlyph()
    {
        byte[] Program(string text) { using var read = PdfDocument.Open(Drawn(PdfFontFamily.Arimo.Regular, text).ToArray()); return ((PdfStream)CidFontOf(read.Pages[0]).GetDict("FontDescriptor")!.Get("FontFile2")!).Decode(); }
        Assert.Equal(Program("a\u0259"), Program("a\u04D9"));
        True(Program("\u0259\u04D9").Length > Program("\u0259").Length, "with both, there are two");
    }

    /// <summary>A field that a program fills in, before and after it is flattened.</summary>
    [Fact]
    public static void AFieldShowsBoth()
    {
        using var form = FlattenForms.Form(("/font", "BaseFont", new PdfName("Helvetica")));
        form.Form!["name"].SetValue("\u0259\u04D9");
        Assert.Empty(form.Warnings);
        TestOutput.Record(form.ToArray());
        form.Form.Flatten();
        Assert.Contains("\u0259\u04D9", IndependentReader.TextOf(TestOutput.Record(form.ToArray())), StringComparison.Ordinal);
    }

    /// <summary>Outlines in CFF are embedded as they are: there the first of the two still stands for both.</summary>
    [Fact]
    public static void AFontWithPostScriptOutlinesStaysAsItWas()
    {
        // A font of 27 characters that look like A to Z, and the last like A again.
        var face = PdfFontFace.FromBytes(TestFonts.WithCharacters(File.ReadAllBytes(Asset("lmroman10-regular.otf")), "Two Alike", string.Concat(Enumerable.Range(0x4E00, 27).Select(c => (char)c))));
        using var read = PdfDocument.Open(TestOutput.Record(Drawn(face, "\u4E00\u4E1A").ToArray()));
        Equal("CIDFontType0", CidFontOf(read.Pages[0]).GetName("Subtype"));
        Equal("\u4E00\u4E00", Said(read.Pages[0]));
    }
}

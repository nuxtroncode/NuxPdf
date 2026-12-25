using System.Text;
using NuxPdf;
using NuxPdf.Fonts;
using Xunit;

/// <summary>
/// Arimo, Tinos and Cousine are drawn to the character widths of Arial, Times New Roman and Courier New, so a
/// document laid out for a standard font keeps its line breaks. These tests pin how far that holds against the
/// standard fonts' own metrics, over Windows-1252, the character set the standard fonts can show.
/// </summary>
public static class BuiltInFontWidthTests
{
    /// <summary>Every character Windows-1252 defines, from the space on.</summary>
    private static readonly char[] Characters = Windows1252Characters();

    private static char[] Windows1252Characters()
    {
        var windows1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        int[] undefined = [0x7F, 0x81, 0x8D, 0x8F, 0x90, 0x9D];
        return Enumerable.Range(0x20, 0x100 - 0x20).Where(b => !undefined.Contains(b))
            .Select(b => windows1252.GetString([(byte)b])[0]).ToArray();
    }

    private static PdfFontFace BuiltIn(string family, string style)
    {
        var fonts = family switch { "Arimo" => PdfFontFamily.Arimo, "Tinos" => PdfFontFamily.Tinos, _ => PdfFontFamily.Cousine };
        return style switch { "Regular" => fonts.Regular, "Bold" => fonts.Bold, "Italic" => fonts.Italic, _ => fonts.BoldItalic };
    }

    private static PdfFontFace Standard(string family, string style) => (family, style) switch
    {
        ("Arimo", "Regular") => PdfFontFace.Helvetica,
        ("Arimo", "Bold") => PdfFontFace.HelveticaBold,
        ("Arimo", "Italic") => PdfFontFace.HelveticaOblique,
        ("Arimo", _) => PdfFontFace.HelveticaBoldOblique,
        ("Tinos", "Regular") => PdfFontFace.TimesRoman,
        ("Tinos", "Bold") => PdfFontFace.TimesBold,
        ("Tinos", "Italic") => PdfFontFace.TimesItalic,
        ("Tinos", _) => PdfFontFace.TimesBoldItalic,
        (_, "Regular") => PdfFontFace.Courier,
        (_, "Bold") => PdfFontFace.CourierBold,
        (_, "Italic") => PdfFontFace.CourierOblique,
        _ => PdfFontFace.CourierBoldOblique,
    };

    /// <summary>Family, style, and the characters whose width is NOT the standard font's.</summary>
    public static TheoryData<string, string, string> Faces => new()
    {
        { "Arimo", "Regular", "ƒ¯±µ·÷" },
        { "Arimo", "Bold", "ƒ¯±µ·÷" },
        { "Arimo", "Italic", "ƒ¯±µ·÷" },
        { "Arimo", "BoldItalic", "ƒ¯±µ·÷" },
        { "Tinos", "Regular", "¯±µ·÷" },
        { "Tinos", "Bold", "¯±µ·÷" },
        { "Tinos", "Italic", "¯±µ÷" },
        { "Tinos", "BoldItalic", "¯±÷" },
        { "Cousine", "Regular", "" },
        { "Cousine", "Bold", "" },
        { "Cousine", "Italic", "" },
        { "Cousine", "BoldItalic", "" },
    };

    [Fact]
    public static void TheComparisonCoversAllOfWindows1252()
    {
        // Written out here, so that the list does not rest only on the runtime's code page table: the 95
        // characters of ASCII, the 96 of the second half of Latin-1, and the 27 that Windows-1252 adds.
        var expected = Enumerable.Range(0x20, 95).Concat(Enumerable.Range(0xA0, 96)).Select(c => (char)c)
            .Concat("€‚ƒ„…†‡ˆ‰Š‹ŒŽ‘’“”•–—˜™š›œžŸ")
            .Order().ToArray();

        Assert.Equal(218, expected.Length);
        Assert.Equal(expected, Characters.Order());
    }

    [Theory]
    [MemberData(nameof(Faces))]
    public static void BothFontsHaveEveryCharacterThatIsCompared(string family, string style, string differing)
    {
        // Without this, two widths could be equal for the wrong reason: a built-in font draws a character it
        // does not have with its "missing character" glyph, and a standard font measures a character it does
        // not know as a question mark. Cousine's missing-character glyph is as wide as every Courier character.
        _ = differing;
        var builtIn = Assert.IsType<TrueTypeFontFace>(BuiltIn(family, style));
        var standard = Standard(family, style);

        foreach (char c in Characters)
        {
            Assert.True(builtIn.GlyphFor(c) != 0, $"{builtIn.Name} has no glyph for '{c}' (U+{(int)c:X4}).");
            Assert.True(StandardFontFace.ToWinAnsi(c) >= 32, $"The standard fonts do not know '{c}' (U+{(int)c:X4}).");
            Assert.True(standard.GetAdvance(c) > 0, $"{standard.Name} has no width for '{c}' (U+{(int)c:X4}).");
        }
    }

    [Fact]
    public static void ACharacterAFontDoesNotHaveIsRecognisedAsMissing()
    {
        // What the check above relies on, shown with a character that neither kind of font has.
        Assert.Equal(0, Assert.IsType<TrueTypeFontFace>(PdfFontFamily.Cousine.Regular).GlyphFor('日'));
        Assert.Equal(-1, StandardFontFace.ToWinAnsi('日'));
        // And such a character does measure the same in both, which is why the check is needed.
        Assert.Equal(PdfFontFace.Courier.GetAdvance('日'), PdfFontFamily.Cousine.Regular.GetAdvance('日'), 3);
    }

    [Fact]
    public static void TheLargestDifferenceIsArimosFlorin()
    {
        // The fonts documentation says so. Arimo draws ƒ as narrow as its f; Helvetica's is twice as wide.
        PdfFontFace arimo = PdfFontFamily.Arimo.Regular, helvetica = PdfFontFace.Helvetica;
        double Difference(char c) => Math.Abs(arimo.GetAdvance(c) - helvetica.GetAdvance(c));

        Assert.Equal(0.556, helvetica.GetAdvance('ƒ'), 3);
        Assert.Equal(arimo.GetAdvance('f'), arimo.GetAdvance('ƒ'), 2);
        Assert.Equal(0.5, arimo.GetAdvance('ƒ') / helvetica.GetAdvance('ƒ'), 2);
        Assert.Equal('ƒ', Characters.MaxBy(Difference));
    }

    [Theory]
    [MemberData(nameof(Faces))]
    public static void CharacterWidthsAreTheStandardFontsExceptForAFewSymbols(string family, string style, string differing)
    {
        PdfFontFace builtIn = BuiltIn(family, style), standard = Standard(family, style);

        // The standard metrics are whole thousandths of the font size and the built-in fonts use 2048 units, so
        // equal widths can be up to half a thousandth apart. A real difference of one unit is a whole thousandth.
        // The differences that are pinned are small, except one: Arimo's ƒ is as wide as its f (0.279), half the
        // width of Helvetica's (0.556).
        var different = string.Concat(Characters.Where(c => Math.Abs(builtIn.GetAdvance(c) - standard.GetAdvance(c)) > 0.0006));

        Assert.Equal(differing, different);
    }

    [Theory]
    [InlineData("Arimo", 1.150)]
    [InlineData("Tinos", 1.150)]
    [InlineData("Cousine", 1.133)]   // about 1.5% closer than the standard Courier's 1.15
    public static void LineSpacingIsTheStandardFontsExceptForCousine(string family, double lineSpacing)
    {
        foreach (var style in new[] { "Regular", "Bold", "Italic", "BoldItalic" })
        {
            // Read from the font file.
            Assert.Equal(lineSpacing, BuiltIn(family, style).LineHeightFactor, 3);
            // A fixed value in the library, not a measurement; it is here so that a change to it shows up.
            Assert.Equal(1.150, Standard(family, style).LineHeightFactor, 3);
        }
    }
}

using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>The languages that the README and the guide say the built-in fonts work with (NUXPDF-289); <see cref="Languages"/> has a sentence in each.</summary>
public static class LanguageTests
{
    private static readonly Dictionary<string, PdfFontFamily> Families = new()
    {
        ["Arimo"] = PdfFontFamily.Arimo, ["Tinos"] = PdfFontFamily.Tinos, ["Cousine"] = PdfFontFamily.Cousine,
    };

    /// <summary>The money signs that the guide says Cousine lacks.</summary>
    private const string NotInCousine = "₹₽₺₸₼₾";

    // The letters stand apart, as people read an alphabet.
    private static string TextOf(Languages.Language language) => $"{language.Sentence} {string.Join(' ', language.Letters.EnumerateRunes())} {language.OwnName}";

    private static IEnumerable<PdfFontFace> Faces(PdfFontFamily family) => new[] { family.Regular, family.Bold, family.Italic, family.BoldItalic }.OfType<PdfFontFace>();

    [Fact]
    public static void EveryFaceHasEveryCharacterButTheMoneySignsTheGuideNames()
    {
        foreach (var (name, family) in Families)
        {
            Equal(4, Faces(family).Count(), $"{name}, faces:");
            foreach (var face in Faces(family))
                foreach (var language in Languages.All)
                {
                    string missing = string.Concat(TextOf(language).EnumerateRunes().Select(rune => rune.ToString()).Where(c => !face.CanDisplay(c)));
                    string known = name == "Cousine" ? string.Concat(language.Sentence.Where(NotInCousine.Contains)) : "";
                    Equal(known, missing, $"{face.Name}, {language.Name}, characters that are missing:");
                }
        }
    }

    /// <summary>The way round that the guide gives: Cousine with Arimo behind it has all six signs, in each face, and they can be read back.</summary>
    [Fact]
    public static void CousineTakesTheMoneySignsItLacksFromArimo()
    {
        const string signs = "$€£¥¢₤₦₩₪₫₱₴₵₡₲₮" + NotInCousine;
        foreach (var family in new[] { PdfFontFamily.Arimo, PdfFontFamily.Tinos }) foreach (var face in Faces(family)) Equal("", string.Concat(signs.Where(c => !face.CanDisplay(c.ToString()))), $"{face.Name} lacks:");
        foreach (var face in Faces(PdfFontFamily.Cousine)) Equal(NotInCousine, string.Concat(signs.Where(c => !face.CanDisplay(c.ToString()))), $"{face.Name} lacks:");

        var doc = new Document { Font = PdfFontFamily.Cousine.WithFallback(PdfFontFamily.Arimo) };
        var section = doc.AddSection();
        string text = string.Join(' ', NotInCousine.Select(sign => $"1250.00 {sign}"));
        for (int k = 0; k < 4; k++) section.AddParagraph().AddText(text, new TextStyle { Bold = k % 2 == 1, Italic = k > 1 });
        string read = IndependentReader.TextOf(TestOutput.Record(doc.ToArray()));
        Equal(0, doc.Warnings.Count, "warnings:");
        Equal(string.Join(' ', Enumerable.Repeat(text, 4)), read);

        foreach (string file in new[] { "README.md", "docs/guide/fonts.md" })
        {
            string page = Regex.Replace(File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, file)), @"\s+", " ");
            True(page.Contains($"lacks six money signs: {string.Join(", ", NotInCousine.SkipLast(1))} and {NotInCousine[^1]}.", StringComparison.Ordinal), $"{file} names the signs that Cousine lacks");
        }
    }

    /// <summary>Each text on a line of its own, regular and bold, with its accents joined and apart: no warning, and another program reads what was written.</summary>
    [Theory]
    [InlineData("Arimo")]
    [InlineData("Tinos")]
    [InlineData("Cousine")]
    public static void TheTextIsReadBackAsItWasWritten(string name)
    {
        var family = Families[name];
        // The Latin and the Cyrillic schwa are one glyph in these fonts, so Kazakh is not in one file with Azerbaijani.
        foreach (var languages in Languages.All.GroupBy(language => language.Code == "kk"))
        {
            var pdf = new PdfDocument();
            var written = new List<string>();
            foreach (var language in languages)
                foreach (var (face, other) in new[] { (family.Regular, PdfFontFamily.Arimo.Regular), (family.Bold!, PdfFontFamily.Arimo.Bold!) })
                {
                    string text = TextOf(language);
                    using var g = pdf.AddPage(new PageSize(4000, 80)).CreateGraphics();
                    var font = new PdfFont(face, 12).WithFallback(other);
                    g.DrawString(text, font, PdfColor.Black, 20, 30);
                    g.DrawString(text.Normalize(NormalizationForm.FormD), font, PdfColor.Black, 20, 60);
                    written.Add(text);
                    written.Add(text);
                }
            Equal(0, pdf.Warnings.Count, "warnings:");
            string read = IndependentReader.TextOf(TestOutput.Record(pdf.ToArray()));
            Assert.Equal(Regex.Replace(string.Join(' ', written), @"\s+", " "), read);
        }
    }

    [Fact]
    public static void TheReadmeAndTheGuideNameTheseLanguagesAndTheirNumber()
    {
        var names = Languages.All.Select(language => language.Name).Distinct().ToList();
        Assert.Equal(names.Order(StringComparer.Ordinal), names);
        string list = $"{names.Count} languages: {string.Join(", ", names.SkipLast(1))} and {names[^1]}.";
        foreach (string file in new[] { "README.md", "docs/guide/fonts.md" })
        {
            string page = Regex.Replace(File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, file)), @"\s+", " ");
            True(page.Contains(list, StringComparison.Ordinal), $"{file} says: {list}");
        }
    }
}

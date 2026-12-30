using System.Reflection;
using System.Security.Cryptography;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>The fonts in the package NuxPdf.Fonts.MoreLanguages, their notices, and the warning that names the package (NUXPDF-286).</summary>
public static class LanguageFontsTests
{
    private const string Georgian = "ინვოისი", Armenian = "Հաշիվ", Amharic = "ደረሰኝ";

    private static readonly Assembly Package = typeof(LanguageFonts).Assembly;
    private static readonly string Folder = Path.Combine(GuideSamples.RepositoryRoot, "src", "NuxPdf.Fonts.MoreLanguages");

    private static byte[] Resource(string name)
    {
        using var stream = Package.GetManifestResourceStream(name) ?? throw new Exception("no resource " + name);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    // Size and SHA-256 of each file as its maker published it, recorded when it was copied (the releases are in the README of the package).
    // A mismatch means a file was changed, damaged or replaced since.
    public static TheoryData<string, int, string> PinnedFiles => new()
    {
        { "NotoSansGeorgian-Regular", 35300, "f4b229b126859725b75031dd8c051335d20c85e4eb6d525af28f3e83e471baa4" },
        { "NotoSansGeorgian-Bold", 35820, "517722454bbe6587ada79a0509db8c9b292b6a40b025eebe69c151a6508efc7e" },
        { "NotoSansArmenian-Regular", 18772, "73bde9f3c63aa5ed39236e8a2837224605210a98b54d65724676c0119fcaa24c" },
        { "NotoSansArmenian-Bold", 18752, "1dd206046cd3f41efddec93359a8d6590e5e2d5fcb036b9025725b560cefe6c6" },
        { "NotoSansEthiopic-Regular", 289244, "86b9c07c049e68438388d00a34033fa28cabeef91b26e1bbed67512d360166d4" },
        { "NotoSansEthiopic-Bold", 288828, "6b06274ea730962522b1fcbfdcb16cb5a385aa36734f31f5c9d0ca910541e880" },
    };

    [Theory]
    [MemberData(nameof(PinnedFiles))]
    public static void EachFileIsByteForByteTheFileThatWasCopied(string name, int length, string sha256)
    {
        var bytes = Resource(name + ".ttf");
        Equal(length, bytes.Length);
        Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        Equal(name, PdfFontFace.FromBytes(bytes).Name);
    }

    [Fact]
    public static void ThePackageHoldsTheseFilesAndTheirLicencesAndNothingElse()
    {
        string[] licences = ["OFL-NotoSansArmenian.txt", "OFL-NotoSansEthiopic.txt", "OFL-NotoSansGeorgian.txt"];
        Assert.Equal(PinnedFiles.Select(row => row.Data.Item1 + ".ttf").Concat(licences).Order(StringComparer.Ordinal), Package.GetManifestResourceNames().Order(StringComparer.Ordinal));
        string readme = File.ReadAllText(Path.Combine(Folder, "README.md"));
        foreach (string file in licences)
        {
            var text = System.Text.Encoding.UTF8.GetString(Resource(file));
            string script = file["OFL-NotoSans".Length..^".txt".Length], notice = $"Copyright 2022 The Noto Project Authors (https://github.com/notofonts/{script.ToLowerInvariant()})";
            Assert.StartsWith(notice, text);
            Assert.Contains("SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007", text);
            Assert.Contains("TERMINATION", text);
            // No name is reserved, so a subset embedded in a PDF may keep the font's name.
            Assert.DoesNotContain("with Reserved Font Name", text);
            Assert.Equal(File.ReadAllBytes(Path.Combine(Folder, "fonts", "licenses", file)), Resource(file));
            Assert.Contains($"- Noto Sans {script}: {notice}", readme);
            Assert.Contains($"- Noto Sans {script}: {notice}", File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, "THIRD-PARTY-NOTICES.md")));
        }
    }

    [Fact]
    public static void EachFamilyIsMadeOnceAndTheArrayOfAllIsANewOne()
    {
        Assert.Same(LanguageFonts.Georgian, LanguageFonts.Georgian);
        Assert.Equal([LanguageFonts.Georgian, LanguageFonts.Armenian, LanguageFonts.Ethiopic], LanguageFonts.All);
        LanguageFonts.All[0] = PdfFontFamily.Tinos;
        Assert.Same(LanguageFonts.Georgian, LanguageFonts.All[0]);
    }

    [Theory]
    [InlineData(PdfALevel.None)]
    [InlineData(PdfALevel.A2u)]
    public static void ADocumentInTheThreeScriptsHasNoWarningAndIsReadBack(PdfALevel level)
    {
        var doc = new Document { Title = "Three scripts", Language = "en-GB", Font = PdfFontFamily.Arimo.WithFallback(LanguageFonts.All), PdfA = level };
        doc.AddSection().AddParagraph($"No. 42, {Georgian}, {Armenian}, ").AddBold(Amharic);
        var pdf = PdfDocument.Open(TestOutput.Record(doc.ToArray()));
        Assert.Empty(doc.Warnings);
        var texts = PageContent.Of(pdf.Pages.Single()).Texts;
        foreach (var (font, text) in new[] { ("NotoSansGeorgian-Regular", Georgian), ("NotoSansArmenian-Regular", Armenian), ("NotoSansEthiopic-Bold", Amharic) })
            Assert.Contains(texts, one => one.Font == font && one.Value.Contains(text, StringComparison.Ordinal));
    }

    // ---- without the package --------------------------------------------------------------------

    private static PdfDocument Drawn(PdfFont font, params string[] texts)
    {
        var doc = new PdfDocument();
        using (var g = doc.AddPage(PageSize.Letter).CreateGraphics())
            for (int i = 0; i < texts.Length; i++) g.DrawString(texts[i], font, PdfColor.Black, 72, 72 + 20 * i);
        return doc;
    }

    private static readonly PdfFont Arimo = new(PdfFontFamily.Arimo.Regular, 12);

    [Theory]
    [InlineData(Georgian, "Georgian letters. ", "Georgian")]
    [InlineData("ᲘᲜᲕᲝᲘᲡᲘ", "Georgian letters. ", "Georgian")]
    [InlineData(Armenian, "Armenian letters. ", "Armenian")]
    [InlineData(Amharic, "Ethiopic letters, which Amharic is written in. ", "Ethiopic")]
    public static void AScriptOfThePackageIsNamedOnceWithThePackageAndTheLine(string text, string letters, string family)
    {
        // Two texts and two fonts, with many letters: one warning.
        var doc = Drawn(Arimo, "No. 42: " + text, text + text);
        using (var g = doc.AddPage(PageSize.Letter).CreateGraphics()) g.DrawString(text, new PdfFont(PdfFontFamily.Tinos.Bold, 12), PdfColor.Black, 72, 72);
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.MissingCharacter, warning.Kind);
        Equal($"The font Arimo-Regular has no {letters}The text that begins \"No. 42: {text}\" on page 1 has them, and each is drawn as the font's box for a missing character, and a reader of the file gets no text for it. "
            + "Add the package NuxPdf.Fonts.MoreLanguages, and put its fonts behind yours: doc.Font = PdfFontFamily.Arimo.WithFallback(LanguageFonts.All), "
            + $"or PdfFont.WithFallback(LanguageFonts.{family}.Regular) for text that is drawn. Another font that has the letters does as well. This is said once for each script, however many texts are in it.", warning.Message);
        // What the message says of drawn text is so.
        var families = LanguageFonts.All.ToDictionary(one => one.Regular.Name["NotoSans".Length..^"-Regular".Length]);
        Assert.Empty(Drawn(Arimo.WithFallback(families[family].Regular), "No. 42: " + text).Warnings);
    }

    [Fact]
    public static void EveryCharacterOfAScriptIsInTheFontThatTheWarningNames()
    {
        // The warning stands for every character of these stretches, so the package has to have each that Unicode 17.0 assigns or this .NET knows.
        foreach (var (family, stretches) in new[]
        {
            (LanguageFonts.Georgian, new[] { (0x10A0, 0x10FF), (0x1C90, 0x1CBF), (0x2D00, 0x2D2F) }),
            (LanguageFonts.Armenian, [(0x530, 0x58F), (0xFB13, 0xFB17)]),
            (LanguageFonts.Ethiopic, [(0x1200, 0x139F), (0x2D80, 0x2DDF), (0xAB00, 0xAB2F), (0x1E7E0, 0x1E7FF)]),
        })
            foreach (var (first, last) in stretches)
                for (int c = first; c <= last; c++)
                {
                    if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.OtherNotAssigned) continue;
                    string character = char.ConvertFromUtf32(c);
                    True(family.Regular.CanDisplay(character) && family.Bold.CanDisplay(character), $"U+{c:X4} is in {family.Regular.Name} and its bold");
                    Assert.Contains("NuxPdf.Fonts.MoreLanguages", Assert.Single(Drawn(Arimo, character).Warnings).Message);
                }
    }

    [Theory]
    [InlineData("Price 100 \u058F", "Armenian")]
    [InlineData("1 \u1369", "Ethiopic")]
    public static void ASignOrADigitAloneIsNotCalledLetters(string text, string script)
    {
        string message = Assert.Single(Drawn(Arimo, text).Warnings).Message;
        Assert.StartsWith($"The font Arimo-Regular has no {script} characters", message);
        Assert.Contains("Another font that has the characters does as well.", message);
    }

    [Fact]
    public static void ADocumentListsEachScriptOnceAndOtherCharactersAsBefore()
    {
        var doc = new Document { Title = "Names", Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Tinos, PdfFontFamily.Cousine) };
        var section = doc.AddSection();
        section.AddParagraph(Georgian).AddText(" and ").AddBold(Georgian);
        section.AddParagraph(Armenian + " " + Amharic + " 山");
        section.AddParagraph(Amharic);
        var pdf = doc.Render();
        Equal(4, doc.Warnings.Count);
        Assert.All(doc.Warnings, warning => Equal(LayoutWarningKind.MissingCharacter, warning.Kind));
        Assert.Equal(pdf.Warnings.Select(warning => warning.Message), doc.Warnings.Select(warning => warning.Message));
        Assert.StartsWith("The font Arimo-Regular has no Georgian letters, and neither has any of its fallback fonts Tinos-Regular and Cousine-Regular. ", doc.Warnings[0].Message);
        Equal(1, doc.Warnings.Count(warning => warning.Message.Contains("'山' (U+5C71)", StringComparison.Ordinal)));
        Assert.StartsWith("The font Arimo-Regular has no Georgian letters, and neither has its fallback font Tinos-Regular. ",
            Assert.Single(Drawn(Arimo.WithFallback(PdfFontFamily.Tinos.Regular), Georgian).Warnings).Message);
    }

    [Fact]
    public static void AStandardFontDrawsAQuestionMark() =>
        Assert.Contains("has them, and each is drawn as '?'. Add the package", Assert.Single(Drawn(new PdfFont(PdfFontFamily.Helvetica.Regular, 12), Georgian).Warnings).Message);

    /// <summary>A font with Georgian that lacks one letter of it: the letter is what the reader of the warning needs to know.</summary>
    [Fact]
    public static void AFontThatHasTheScriptAndLacksOneLetterNamesTheLetter()
    {
        var some = PdfFontFace.FromBytes(HostileFiles.WithTable(File.ReadAllBytes(Asset("DejaVuSans.ttf")), "cmap", HostileFiles.CharacterMapOfGroups([(0x20u, 0x7Eu, 3u), (0x10D0u, 0x10D5u, 100u)])));
        foreach (var font in new[] { new PdfFont(some, 12), Arimo.WithFallback(some) })
        {
            string message = Assert.Single(Drawn(font, "აბჰ").Warnings).Message;
            Assert.Contains("'ჰ' (U+10F0)", message);
            Assert.DoesNotContain("MoreLanguages", message);
        }
    }

    [Fact]
    public static void AFileInPdfAIsRefusedAllTheSame()
    {
        var doc = new Document { Title = "Georgian", PdfA = PdfALevel.A2u };
        doc.AddSection().AddParagraph(Georgian);
        Assert.Contains("has a character that its font lacks (Arimo-Regular)", Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message);
        Assert.Contains("NuxPdf.Fonts.MoreLanguages", Assert.Single(doc.Warnings).Message);
    }
}

using System.Security.Cryptography;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;

/// <summary>Tests for the font files that ship in the NuxPdf.Fonts package.</summary>
public static class BundledFontFilesTests
{
    // Size and SHA-256 of each file, recorded when it was copied from its source repository (the
    // commits are in src/NuxPdf.Fonts/README.md; each file's git hash matched the repository's
    // listing at that moment). A mismatch means a file was changed, damaged or replaced since.
    public static TheoryData<string, int, string> PinnedFiles => new()
    {
        { "Arimo-Regular", 478712, "41b22bc8f0b51f932825d37bc55b5eb6ba67dfe599a626e4aff2b43b624f9f8c" },
        { "Arimo-Bold", 485872, "d7a8b187cf8444d4cfee102e8eae9e3043682fd5106d5d33ed677fe268a0e2ba" },
        { "Arimo-Italic", 502332, "ffdf690e4357a392e4edcc3df0b3adb0302920f75e54f2e6eec355afbe7edcba" },
        { "Arimo-BoldItalic", 508508, "77c967d49d4ef4a63c39fbcd1e27892102e503e35a20983cb058430c4f268b34" },
        { "Tinos-Regular", 521588, "60a0e8ef0c04dd5dd69ffe91025fa2ae5836cbd35600a82ba031977557e2cb61" },
        { "Tinos-Bold", 597880, "393269dbab8899f938db19783eca5eac92eb431f7ae0ab45b8349ca895f1a06b" },
        { "Tinos-Italic", 565016, "5942266ed398b155d7dc23e36833e7ec6be988f2439bdbeb8ef1bede808eaa91" },
        { "Tinos-BoldItalic", 578976, "a5de79f0fe863ea0954757acb3d47b3ccd0a930ce3dd5b97230cd3866790a06e" },
        { "Cousine-Regular", 296856, "5a57f0184000371cb22fe3fcea4c500354cab1a69efaf7beaf3e6eca6ecfefea" },
        { "Cousine-Bold", 298048, "331215ec6445f41e98d8971251bb6237e722907f4101faae990583accfe79545" },
        { "Cousine-Italic", 306880, "afb869eee8643d09915c3286edb61dad66278ceb1511c79b474ce21548421bcd" },
        { "Cousine-BoldItalic", 308292, "7f804549c941ceaac0a9635389ed09c4bbc86e4bfe37589191dacd1b5b0e26a5" },
    };

    [Fact]
    public static void TheTwelveFacesAreListedFamilyByFamily()
    {
        Assert.Equal(["Arimo", "Tinos", "Cousine"], BundledFontFiles.Families);
        Assert.Equal(
            [
                "Arimo-Regular", "Arimo-Bold", "Arimo-Italic", "Arimo-BoldItalic",
                "Tinos-Regular", "Tinos-Bold", "Tinos-Italic", "Tinos-BoldItalic",
                "Cousine-Regular", "Cousine-Bold", "Cousine-Italic", "Cousine-BoldItalic",
            ],
            BundledFontFiles.Names);
        Assert.Equal(BundledFontFiles.Names.Order(), PinnedFiles.Select(row => row.Data.Item1).Order());
    }

    [Theory]
    [MemberData(nameof(PinnedFiles))]
    public static void EachFileIsByteForByteTheFileThatWasCopied(string name, int length, string sha256)
    {
        var bytes = BundledFontFiles.Read(name);

        Assert.Equal(length, bytes.Length);
        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    [Theory]
    [MemberData(nameof(PinnedFiles))]
    public static void EachFileLoadsAsItsFaceAndCoversLatinGreekAndCyrillic(string name, int length, string sha256)
    {
        _ = (length, sha256);
        var face = Assert.IsType<TrueTypeFontFace>(PdfFontFace.FromBytes(BundledFontFiles.Read(name)));

        Assert.Equal(name, face.Name);
        Assert.Equal(name[..name.IndexOf('-')], face.FamilyName);
        foreach (var character in "Az09 .,;:!?()&@%€£©—“”ÄÖÜßéèçñøÅŁžőΑΩαωάΆЖжЯяЁёЇї")
        {
            if (character == ' ') continue;
            Assert.True(face.GlyphFor(character) != 0, $"{name} has no glyph for '{character}' (U+{(int)character:X4}).");
            Assert.True(face.GetAdvance(character) > 0, $"{name} gives '{character}' no width.");
        }
    }

    [Theory]
    [MemberData(nameof(PinnedFiles))]
    public static void ABuiltInFaceHoldsItsFileOnce(string name, int length, string sha256)
    {
        _ = sha256;
        string family = name[..name.IndexOf('-')], style = name[(name.IndexOf('-') + 1)..];
        // The least of five runs. One run can allocate some kilobytes more than the work needs: a buffer that is
        // reused from call to call is made anew after a garbage collection, and other tests run beside this one.
        static long Allocated(Action make)
        {
            long least = long.MaxValue;
            for (int run = 0; run < 5; run++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                make();
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            return least;
        }

        // Each call is made once before it is measured, so that what a first call allocates is not counted.
        byte[] first = BundledFontFiles.Read(name), second = BundledFontFiles.Read(name);
        _ = PdfFontFace.FromOwnedBytes(first);
        _ = PdfFontFamily.BundledFace(family, style);

        // What a face allocates beside the bytes of its file: its character map and its table of tables.
        long reading = Allocated(() => PdfFontFace.FromOwnedBytes(second));
        long whole = Allocated(() => PdfFontFamily.BundledFace(family, style));

        // The file is read from the assembly into a new array, which the face keeps. It is not copied again:
        // the twelve files are over five megabytes together. The two measurements are of different calls, so they
        // are compared with some room: a second copy of the smallest file would be 296,856 bytes more.
        long forTheFile = whole - reading;
        Assert.True(Math.Abs(forTheFile - length) < 16_384,
            $"Making the built-in face {name} allocated {whole} bytes, {reading} of them to read the font. The other {forTheFile} should be its file of {length} bytes, once.");
    }

    [Fact]
    public static void CousineIsMonospacedAndTheOthersAreNot()
    {
        static double[] Widths(string name)
        {
            var face = PdfFontFace.FromBytes(BundledFontFiles.Read(name));
            return "iMW.1".Select(c => face.GetAdvance(c)).Distinct().ToArray();
        }

        Assert.Single(Widths("Cousine-Regular"));
        Assert.True(Widths("Arimo-Regular").Length > 1);
        Assert.True(Widths("Tinos-Regular").Length > 1);
    }

    [Fact]
    public static void ReadReturnsANewArrayEachTime()
    {
        var first = BundledFontFiles.Read("Cousine-Regular");
        var second = BundledFontFiles.Read("Cousine-Regular");

        Assert.NotSame(first, second);
        first[0] ^= 0xFF;   // a caller that changes its copy must not affect the next caller
        Assert.Equal(second, BundledFontFiles.Read("Cousine-Regular"));
    }

    [Theory]
    [InlineData("Arimo")]
    [InlineData("arimo-regular")]
    [InlineData("Arimo-Regular.ttf")]
    [InlineData("OFL-Arimo")]
    [InlineData("")]
    public static void AnUnknownFontNameIsRejectedAndTheMessageListsTheRealOnes(string name)
    {
        var e = Assert.Throws<ArgumentException>(() => BundledFontFiles.Read(name));

        Assert.Equal("name", e.ParamName);
        Assert.Contains("Arimo-Regular", e.Message);
        Assert.Contains("Cousine-BoldItalic", e.Message);
    }

    [Theory]
    [InlineData("Arimo")]
    [InlineData("Tinos")]
    [InlineData("Cousine")]
    public static void EachFamilyCarriesItsCopyrightNoticeAndTheOpenFontLicence(string family)
    {
        var text = BundledFontFiles.LicenseText(family);

        // The notice as each project's own licence file gives it. (Arimo's font files say 2020.)
        Assert.StartsWith($"Copyright 2026 The {family} Project Authors", text);
        Assert.Contains("SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007", text);
        Assert.Contains("PERMISSION & CONDITIONS", text);
        Assert.Contains("TERMINATION", text);
        // No name is reserved, so a subset embedded in a PDF may keep the font's name.
        Assert.DoesNotContain("with Reserved Font Name", text);
    }

    [Fact]
    public static void AnUnknownFamilyHasNoLicenceText()
    {
        var e = Assert.Throws<ArgumentException>(() => BundledFontFiles.LicenseText("Arimo-Regular"));
        Assert.Equal("family", e.ParamName);
    }

    [Fact]
    public static void ABuiltInFamilyIsEmbeddedInADocumentWithGreekAndCyrillicText()
    {
        PdfFontFace Face(string style) => PdfFontFace.FromBytes(BundledFontFiles.Read($"Arimo-{style}"));
        var doc = new Document { Title = "Built-in fonts", Language = "en", Font = new PdfFontFamily(Face("Regular"), Face("Bold"), Face("Italic"), Face("BoldItalic")) };
        var section = doc.AddSection();
        section.AddParagraph().AddText("Hello ").AddBold("Γειά σου ").AddText("Привет");

        var stream = new MemoryStream();
        doc.Save(stream);
        var saved = PdfDocument.Open(stream.ToArray());

        var descriptors = saved.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values
            .Select(font => (PdfDictionary)font.Resolve())
            .Select(font => (PdfDictionary)font.GetArray("DescendantFonts")![0].Resolve())
            .Select(descendant => descendant.GetDict("FontDescriptor")!)
            .ToList();
        Assert.Equal(2, descriptors.Count);   // regular and bold were used; the italic faces were not
        Assert.All(descriptors, d => Assert.IsType<PdfStream>(d.Get("FontFile2"), exactMatch: false));
        Assert.Contains(descriptors, d => d.GetName("FontName")!.EndsWith("Arimo-Regular"));
        Assert.Contains(descriptors, d => d.GetName("FontName")!.EndsWith("Arimo-Bold"));
        // A subset is embedded, not the two whole files of about 480 KB each.
        Assert.True(stream.Length < 60_000, $"The document is {stream.Length} bytes; the fonts were not subset.");
    }
}

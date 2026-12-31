using System.Text;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>A password that can be typed in several ways is one password under AES-256: SASLprep, RFC 4013 (ISO 32000-2, 7.6.4.3.2).</summary>
public static class PasswordSpellingTests
{
    private const string User = "Stra\u00DFe \u2163 \uFB01", Owner = "cafe\u0301 a\u00A0b";
    private const string UserSpelled = "Stra\u00DFe IV fi", OwnerSpelled = "caf\u00E9 a b";

    private static byte[] Protected(string user, string owner)
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawString("Hello there", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        doc.Security.Encrypt(user, owner);
        return doc.ToArray();
    }

    private static bool? OpensAsOwner(byte[] pdf, string password)
    {
        try { return PdfDocument.Open(pdf, password).Security.HasOwnerAccess; }
        catch (PdfPasswordException) { return null; }
    }

    /// <summary>What RFC 4013 gives as examples in its section 3, and more. Null: the rules have no spelling for it.</summary>
    [Theory]
    [InlineData("I\u00ADX", "IX")]
    [InlineData("user", "user")]
    [InlineData("USER", "USER")]
    [InlineData("\u00AA", "a")]
    [InlineData("\u2168", "IX")]
    [InlineData("\u0007", null)]
    [InlineData("\u0627\u0031", null)]
    [InlineData(User, UserSpelled)]
    [InlineData(Owner, OwnerSpelled)]
    [InlineData("a\u3000b\u200Bc", "a b c")]
    [InlineData("a\u200Db\uFE0F", "ab")]
    [InlineData("\u0627\u0644", "\u0627\u0644")]          // Arabic alone
    [InlineData("\u05D0b\u05D0", null)]                   // Hebrew with a Latin letter
    [InlineData("a\tb\u00A0", null)]
    [InlineData("\uE000\u00A0", null)]                   // for private use
    [InlineData("\uD800\u00A0", null)]                   // half of a pair
    [InlineData("\u00AD", null)]                          // nothing would be left, and an empty password opens for anyone
    [InlineData("\U0001F600\u00A0", "\U0001F600 ")]      // newer than the Unicode of the RFC
    [InlineData("\u1100\u1161\u11A8", "\uAC01")]
    [InlineData("a\u0301\u0323", "\u1EA1\u0301")]
    [InlineData("a\u0305\u0301", "a\u0305\u0301")]
    public static void APasswordIsSpelledAsTheRulesSay(string typed, string? spelled)
    {
        Equal(spelled, SaslPrep.Prepared(typed));
        Equal(spelled ?? typed, Crypto.Spelled(typed));
    }

    /// <summary>The table against the one that .NET has. NuxPdf goes by its own, as .NET does nothing without ICU.</summary>
    [Fact]
    public static void EveryCharacterIsSpelledAsDotNetNormalizesIt()
    {
        Assert.SkipUnless("e\u0301".Normalize() == "\u00E9", "This machine has no ICU: string.Normalize() returns the text as it is.");
        int compared = 0;
        List<string> known = [], newer = [];
        for (int c = 0xA1; c < 0x323B0; c++)
        {
            if (!Rune.IsValid(c) || Rune.GetUnicodeCategory(new Rune(c)) == System.Globalization.UnicodeCategory.OtherNotAssigned) continue;
            string one = char.ConvertFromUtf32(c);
            if (SaslPrep.Prepared(one) is not { } spelled) continue;
            if (spelled is " " || c is >= 0x1CCD6 and <= 0x1CCF9 or 0xA7F1) continue; // mapped to a space, or newer than Unicode 15
            Equal(one.Normalize(NormalizationForm.FormKC), spelled, $"U+{c:X4}:");
            compared++;
            // A mark that came after Unicode 15 has no place among other marks in our table, and has one on a machine with newer data.
            string besideAnother = "a" + one + "\u0334";
            if (SaslPrep.Prepared(besideAnother) is { } placed && placed != besideAnother.Normalize(NormalizationForm.FormKC)) { newer.Add($"U+{c:X4}"); continue; }
            if (one.Normalize(NormalizationForm.FormKD) != one || Rune.GetUnicodeCategory(new Rune(c)) == System.Globalization.UnicodeCategory.NonSpacingMark) known.Add(one);
        }
        True(compared > 100_000, $"{compared} characters");
        // U+1E5EF is a mark since Unicode 16. A machine that does not know it knows no other new one either.
        bool newerData = "a\U0001E5EF\u0334".Normalize(NormalizationForm.FormKC) != "a\U0001E5EF\u0334";
        True(newer.Count <= (newerData ? 100 : 0), string.Join(' ', newer));
        var random = new Random(1);
        for (int i = 0; i < 100_000; i++)
        {
            string text = string.Concat(Enumerable.Range(0, 6).Select(_ => known[random.Next(known.Count)]));
            if (SaslPrep.Prepared(text) is { } spelled && !text.Any(c => c is '\u034F' or (>= '\u180B' and <= '\u180D') or (>= '\uFE00' and <= '\uFE0F') || c is (>= '\u2000' and <= '\u200B')))
                Equal(text.Normalize(NormalizationForm.FormKC), spelled, string.Join(' ', text.Select(c => $"{(int)c:X4}")));
        }
    }

    [Fact]
    public static void AFileOpensWithEverySpellingOfItsPasswords()
    {
        byte[] pdf = TestOutput.Record(Protected(User, Owner), OwnerSpelled);
        foreach (string password in new[] { User, UserSpelled }) Equal((bool?)false, OpensAsOwner(pdf, password), password);
        foreach (string password in new[] { Owner, OwnerSpelled }) Equal((bool?)true, OpensAsOwner(pdf, password), password);
        Equal(null, OpensAsOwner(pdf, "cafe a b"));
        // Another program that goes by the rules, and one that takes the password as it comes.
        // On Windows, Java gets what stands on its command line in the code page of the system, which has no U+2163: there it is asked with the spelled ones alone.
        foreach (string password in IndependentReader.Name == IndependentReader.PdfBox && !OperatingSystem.IsWindows() ? new[] { User, Owner, UserSpelled } : [UserSpelled, OwnerSpelled])
            Assert.Contains("Hello there", IndependentReader.TextOf(pdf, password));
    }

    /// <summary>One file that Apache PDFBox 3.0.8 protected, which spells passwords, and one of qpdf, which does not, as NuxPdf up to Preview 8.</summary>
    [Fact]
    public static void FilesOfOtherProgramsOpenWithWhatWasTyped()
    {
        foreach (string name in new[] { "spelled-pdfbox.pdf", "as-typed-qpdf.pdf" })
        {
            byte[] pdf = File.ReadAllBytes(Asset(Path.Combine("passwords", name)));
            Equal(((bool?)false, (bool?)true), (OpensAsOwner(pdf, User), OpensAsOwner(pdf, Owner)), name);
            // The copy keeps the passwords that the file had.
            byte[] copy = PdfDocument.Open(pdf, Owner).ToArray();
            Equal(((bool?)false, (bool?)true), (OpensAsOwner(copy, User), OpensAsOwner(copy, Owner)), name + ", copy:");
        }
    }

    [Theory]
    [InlineData("a\tb")]
    [InlineData("\uE000\u00A0")]
    [InlineData("\u05D0b")]
    [InlineData("\u00AD")]
    [InlineData("\U0001F600")]
    [InlineData("\u0378")]                                // not assigned
    public static void APasswordTheRulesHaveNoSpellingForWorksAsItWasTyped(string password)
    {
        byte[] pdf = Protected("open", password);
        Equal((bool?)true, OpensAsOwner(pdf, password));
        pdf = Protected(password, "own");
        Equal((bool?)false, OpensAsOwner(pdf, password));
        Equal(null, OpensAsOwner(pdf, ""));
    }

    /// <summary>The limit of 127 bytes is on the password as it is spelled, which can be longer or shorter than what was typed.</summary>
    [Fact]
    public static void TheLengthIsThatOfTheSpelledPassword()
    {
        // One character that stands for 18, with 33 bytes.
        string grows = string.Concat(Enumerable.Repeat("\uFDFA", 4));
        var refused = Assert.Throws<ArgumentException>(() => Protected("open", grows));
        Assert.StartsWith("The password is 132 bytes long in UTF-8", refused.Message);
        string shrinks = string.Concat(Enumerable.Repeat("e\u0301", 63));
        Equal(189, Encoding.UTF8.GetByteCount(shrinks));
        byte[] pdf = Protected("open", shrinks);
        Equal((bool?)true, OpensAsOwner(pdf, new string('\u00E9', 63)));
        Equal(null, OpensAsOwner(pdf, shrinks[..^2]));
        // For a file that is there it is spelled first and cut then.
        Assert.Equal(Encoding.UTF8.GetBytes(SaslPrep.Prepared(grows)!)[..127], Crypto.ModernPassword(grows));
    }
}

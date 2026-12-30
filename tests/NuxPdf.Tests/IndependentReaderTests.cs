using NuxPdf;
using NuxPdf.Layout;
using Xunit;

/// <summary>
/// What a reader that is not NuxPdf finds in the files NuxPdf writes. See <see cref="IndependentReader"/> for
/// which reader that is. Each test is skipped, with the reason, on a machine that has none.
/// </summary>
public static class IndependentReaderTests
{
    private static byte[] Saved(Document doc)
    {
        using var saved = new MemoryStream();
        doc.Save(saved);
        return TestOutput.Record(saved.ToArray());
    }

    [Fact]
    public static void TextInTheDefaultFontIsFound()
    {
        // The default font is embedded and its text is written as glyph numbers, so a reader gets the characters
        // back only through the character map NuxPdf writes next to the font.
        const string text = "Hello, Ελληνικά, Кириллица — “quoted” €5 AVATAR";
        var doc = new Document();
        doc.AddSection().AddParagraph(text);

        Assert.Equal(text, IndependentReader.TextOf(Saved(doc)));
    }

    [Fact]
    public static void TextOfDocumentsMergedWithoutSavingThemFirstIsFound()
    {
        // Each page keeps the embedded font of the document it came from, and neither document was ever saved.
        const string first = "First document, in the default font.";
        const string second = "Second document: Ελληνικά, Кириллица.";
        var one = new Document();
        one.AddSection().AddParagraph(first);
        var two = new Document();
        two.AddSection().AddParagraph(second);
        byte[] merged = PdfDocument.Merge(one.Render(), two.Render()).ToArray();

        Assert.Contains(first, IndependentReader.TextOf(merged, page: 1));
        Assert.Contains(second, IndependentReader.TextOf(merged, page: 2));
    }

    [Fact]
    public static void TextInAStandardFontIsFound()
    {
        // Nothing is embedded here; the reader has to know the font's Windows-1252 encoding.
        const string text = "Crème brûlée for €5 — “fresh” daily";
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        doc.AddSection().AddParagraph(text);

        Assert.Equal(text, IndependentReader.TextOf(Saved(doc)));
    }

    [Fact]
    public static void TextThatChangesFontMidSentenceIsReadInOrder()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph().AddText("plain ").AddBold("bold ").AddItalic("italic ")
            .AddText("serif ", new TextStyle { Font = PdfFontFamily.Tinos })
            .AddText("code ", new TextStyle { Font = PdfFontFamily.Cousine })
            .AddText("standard", new TextStyle { Font = PdfFontFamily.Times });

        Assert.Equal("plain bold italic serif code standard", IndependentReader.TextOf(Saved(doc)));
    }

    [Fact]
    public static void EachPageIsReadWithItsOwnBodyAndFooter()
    {
        string[] bodies = ["First page body.", "Second page body.", "Third page body."];
        var doc = new Document();
        var section = doc.AddSection();
        section.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        section.AddParagraph(bodies[0]);
        section.AddPageBreak();
        section.AddParagraph(bodies[1]);
        section.AddPageBreak();
        section.AddParagraph(bodies[2]);
        byte[] pdf = Saved(doc);

        // The whole file, front to back.
        string all = IndependentReader.TextOf(pdf);
        int first = all.IndexOf(bodies[0], StringComparison.Ordinal);
        int second = all.IndexOf(bodies[1], StringComparison.Ordinal);
        int third = all.IndexOf(bodies[2], StringComparison.Ordinal);
        Assert.True(first >= 0 && second > first && third > second, $"The pages are out of order in: {all}");

        // Then one page at a time: its own body and its own page number, and nobody else's.
        for (int page = 1; page <= 3; page++)
        {
            string text = IndependentReader.TextOf(pdf, page: page);
            Assert.Contains(bodies[page - 1], text);
            Assert.Contains($"Page {page} of 3", text);
            foreach (int other in new[] { 1, 2, 3 }.Where(other => other != page))
            {
                Assert.DoesNotContain(bodies[other - 1], text);
                Assert.DoesNotContain($"Page {other} of 3", text);
            }
        }
    }

    [Fact]
    public static void ATableIsReadRowByRow()
    {
        var doc = new Document();
        var table = doc.AddSection().AddTable();
        table.AddColumn(200);
        table.AddColumn(100);
        table.AddHeaderRow("Item", "Quantity");
        table.AddRow("Widgets", "3");
        table.AddRow("Gadgets", "12");

        Assert.Equal("Item Quantity Widgets 3 Gadgets 12", IndependentReader.TextOf(Saved(doc)));
    }

    [Fact]
    public static void TextTooSmallAndPaleToSeeIsStillFound()
    {
        // How an electronic-signing service is told where a signature goes: an anchor word in white, tiny type
        // next to the signature line. A person does not see it; the service finds it in the text.
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph("Signed by the applicant:");
        section.AddParagraph().AddText("/sig-applicant-1/", new TextStyle { FontSize = 7, Color = PdfColor.White });
        section.AddParagraph("Date:");

        Assert.Equal("Signed by the applicant: /sig-applicant-1/ Date:", IndependentReader.TextOf(Saved(doc)));
    }

    private const string ProtectedText = "Protected: Ελληνικά and Кириллица";

    private static byte[] Protected(PdfPermissions permissions)
    {
        var doc = new Document();
        doc.AddSection().AddParagraph(ProtectedText);
        var pdf = doc.Render();
        pdf.Security.Encrypt("open-sesame", "owner-key", permissions);
        return pdf.ToArray();
    }

    /// <summary>Fails with what the reader printed, which is where it says why it gave something else.</summary>
    private static void AssertReads(string expected, byte[] pdf, string password)
    {
        var reading = IndependentReader.Read(pdf, password);
        Assert.True(expected == reading.Text,
            $"With the password \"{password}\", {IndependentReader.Name} gave \"{reading.Text}\" and not \"{expected}\". It printed: {reading.Messages}");
    }

    [Fact]
    public static void AProtectedFileIsReadWithEitherPassword()
    {
        byte[] bytes = Protected(PdfPermissions.All);

        AssertReads(ProtectedText, bytes, "open-sesame");
        AssertReads(ProtectedText, bytes, "owner-key");
        // Without a password the reader refuses, and says the password is why.
        var refused = Assert.Throws<IndependentReaderException>(() => IndependentReader.TextOf(bytes));
        Assert.Contains("password", refused.Messages, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<IndependentReaderException>(() => IndependentReader.TextOf(bytes, "wrong-password"));
    }

    /// <summary>
    /// The two sample files of NUXPDF-55, whose password hashes stop exactly on the edge of the standard's test.
    /// The reader found that defect; this keeps it reading the case that showed it, on every run.
    /// </summary>
    [Theory]
    [InlineData("enc-aes256-edge-checks.pdf")]
    [InlineData("enc-aes256-edge-keys.pdf")]
    public static void AFileWhosePasswordHashesStopOnTheEdgeIsReadWithEitherPassword(string asset)
    {
        byte[] bytes = File.ReadAllBytes(TestSupport.Asset(asset));

        AssertReads("Edge case sample", bytes, "user");
        AssertReads("Edge case sample", bytes, "owner");
        Assert.Throws<IndependentReaderException>(() => IndependentReader.TextOf(bytes, "wrong-password"));
    }

    /// <summary>
    /// NUXPDF-24. An AES-128 file may leave out the top-level /Length. NuxPdf refused such a file with the right
    /// password. This shows that another reader takes the file, so opening it is the behaviour to match.
    /// </summary>
    [Fact]
    public static void AnAes128FileWithoutItsKeyLengthIsReadWithEitherPassword()
    {
        var bytes = EncryptionTests.WithEncryptionDictionary("enc-aes128.pdf", "/Filter /Standard /Length 128", "/Filter /Standard");
        foreach (var password in new[] { "user", "owner" })
        {
            var reading = IndependentReader.Read(bytes, password);
            Assert.True(reading.Text.Contains("Name:", StringComparison.Ordinal),
                $"With the password \"{password}\", {IndependentReader.Name} gave \"{reading.Text}\". It printed: {reading.Messages}");
        }
        Assert.Throws<IndependentReaderException>(() => IndependentReader.TextOf(bytes, "wrong-password"));
    }

    [Fact]
    public static void AFileThatForbidsCopyingIsReadWithTheOwnerPassword()
    {
        // Printing is allowed, copying text out is not. The owner password lifts every restriction.
        AssertReads(ProtectedText, Protected(PdfPermissions.Print), "owner-key");
    }

    [Fact]
    public static void AFileThatForbidsCopyingGivesNoTextToTheUserPassword()
    {
        byte[] bytes = Protected(PdfPermissions.Print);
        // Read once first: with no reader at all, this is what skips the test, or fails it in CI, and says why.
        AssertReads(ProtectedText, bytes, "owner-key");
        // A reader that honours the restriction hands over nothing. PDFBox does. pdftotext as built for Git for
        // Windows hands over the text all the same, so this is checked with PDFBox only, which is what CI runs.
        Assert.SkipUnless(IndependentReader.Name == IndependentReader.PdfBox,
            $"{IndependentReader.Name} does not honour the restriction on copying; this is checked with Apache PDFBox.");

        string given;
        string printed;
        try
        {
            var reading = IndependentReader.Read(bytes, "open-sesame");
            (given, printed) = (reading.Text, reading.Messages);
        }
        catch (IndependentReaderException refused) { (given, printed) = ("", refused.Messages); }
        Assert.True(given.Length == 0, $"PDFBox gave \"{given}\" although copying is not allowed. It printed: {printed}");
        Assert.Contains("permission", printed, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public static void AFileThatWasOpenedAndSavedAgainStillReadsTheSame()
    {
        const string text = "Round trip: Ελληνικά, Кириллица, “quotes”";
        var doc = new Document();
        doc.AddSection().AddParagraph(text);

        byte[] savedAgain = PdfDocument.Open(Saved(doc)).ToArray();

        Assert.Equal(text, IndependentReader.TextOf(savedAgain));
    }

    [Fact]
    public static void SomethingThatIsNotAPdfIsAnErrorAndNotAnEmptyRead()
    {
        // A test that checks text is absent must not be satisfied by a reader that could not read the file.
        var refused = Assert.Throws<IndependentReaderException>(() => IndependentReader.TextOf("This is not a PDF file."u8.ToArray()));
        Assert.NotEqual("", refused.Messages);
    }

    [Fact]
    public static void CIUsesThePinnedReader()
    {
        // On a developer's machine any reader will do, and none is a skip. CI names the one it downloaded and
        // verified, and must not end up using another or none.
        Assert.SkipUnless(IndependentReader.IsRequired, $"This is not GitHub Actions and {IndependentReader.RequiredVariable} is not set, so no particular reader is required here.");

        Assert.False(string.IsNullOrEmpty(Environment.GetEnvironmentVariable(IndependentReader.JarVariable)), $"{IndependentReader.JarVariable} is not set.");
        Assert.Equal(IndependentReader.PdfBox, IndependentReader.Name);
    }
}

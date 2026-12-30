using NuxPdf;
using NuxPdf.Layout;
using Xunit;

/// <summary>The paper of a document whose program sets no size: that of the country in its language (NUXPDF-292).</summary>
public static class PaperOfTheCountryTests
{
    private static PageSize PaperOf(Document doc)
    {
        var pdf = PdfDocument.Open(doc.ToArray());
        return new PageSize(Math.Round(pdf.Pages[0].Width, 1), Math.Round(pdf.Pages[0].Height, 1));
    }

    private static readonly PageSize A4 = new(Math.Round(PageSize.A4.Width, 1), Math.Round(PageSize.A4.Height, 1)), Letter = PageSize.Letter;

    [Theory]
    // With a country, in any spelling, and with a script, an extension of the language, a variant or a private part.
    [InlineData("en-US", true)]
    [InlineData("en-us", true)]
    [InlineData("en_US", true)]
    [InlineData("en-CA", true)]
    [InlineData("fr-CA", true)]
    [InlineData("es-MX", true)]
    [InlineData("es-US", true)]
    [InlineData("es-CL", true)]
    [InlineData("fil-PH", true)]
    [InlineData("en-PR", true)]
    [InlineData("en-GU", true)]
    [InlineData("es-419", true)]
    [InlineData("zh-Hant-US", true)]
    [InlineData("en-US-u-rg-gbzzzz", true)]
    [InlineData("en-x-gb", true)]
    [InlineData("de-DE", false)]
    [InlineData("de-1996", false)]
    [InlineData("en-GB", false)]
    [InlineData("en-UK", false)]
    [InlineData("en-AU", false)]
    [InlineData("en-001", false)]
    [InlineData("es-ES", false)]
    [InlineData("es-AR", false)]
    [InlineData("pt-BR", false)]
    [InlineData("zh-Hant-TW", false)]
    [InlineData("sr-Latn-RS", false)]
    // A country without a language, and a language as a computer names it.
    [InlineData("und-DE", false)]
    [InlineData("und-US", true)]
    [InlineData(" de-DE", false)]
    [InlineData("en_GB.UTF-8", false)]
    [InlineData("en_US.UTF-8", true)]
    [InlineData("de_DE@euro", false)]
    // Without one.
    [InlineData("en", true)]
    [InlineData("fil", true)]
    [InlineData("de", false)]
    [InlineData("es", false)]
    [InlineData("fr", false)]
    [InlineData("ja", false)]
    // What names no language says nothing, and stays as it was.
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("und", true)]
    [InlineData("English", true)]
    [InlineData("x-own", true)]
    [InlineData("-", true)]
    public static void ThePaperGoesByTheLanguage(string? language, bool letter)
    {
        var doc = new Document { Language = language };
        doc.AddSection().AddParagraph("Text");

        Assert.Equal(letter ? Letter : A4, PaperOf(doc));
        Assert.Equal(letter ? PageSize.Letter : PageSize.A4, doc.PageSetup.Size);
        Assert.Contains(letter ? "\\paperw12240\\paperh15840" : "\\paperw11906\\paperh16838", doc.ToRtf(), StringComparison.Ordinal);
    }

    /// <summary>What the property says is what the page is, whichever way the section came into the document.</summary>
    [Fact]
    public static void ASectionSaysThePaperOfTheDocumentItIsIn()
    {
        var german = new Document { Language = "de-DE" };
        var put = new Section();
        put.AddParagraph("Text");
        german.Sections.Add(put);
        Assert.Equal(PageSize.A4, put.PageSetup.Size);
        Assert.Equal(A4, PaperOf(german));

        // Its settings first, and then the list; and over the place of another.
        var early = new Section();
        Assert.Equal(PageSize.Letter, early.PageSetup.Size);
        german.Sections[0] = early;
        Assert.Equal(PageSize.A4, early.PageSetup.Size);

        // From one document to another.
        var american = new Document();
        var moved = american.AddSection();
        moved.AddParagraph("Text");
        Assert.Equal(PageSize.Letter, moved.PageSetup.Size);
        american.Sections.Remove(moved);
        german.Sections.Clear();
        german.Sections.Add(moved);
        Assert.Equal(PageSize.A4, moved.PageSetup.Size);
        Assert.Equal(A4, PaperOf(german));
    }

    [Fact]
    public static void SettingsOfTwoDocumentsSayThePaperOfTheOneTheyAreReadFrom()
    {
        var both = new PageSetup { Landscape = true };
        Document german = new() { Language = "de-DE", PageSetup = both }, american = new() { PageSetup = both };
        var section = german.AddSection();
        section.PageSetup = both;
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(PageSize.A4, german.PageSetup.Size);
            Assert.Equal(PageSize.Letter, american.PageSetup.Size);
            Assert.Equal(PageSize.A4, section.PageSetup.Size);
            Assert.Equal(PageSize.Letter, american.PageSetup.Size);
        }
        Assert.Equal(new PageSize(A4.Height, A4.Width), PaperOf(german));
        american.AddSection();
        Assert.Equal(new PageSize(Letter.Height, Letter.Width), PaperOf(american));
    }

    [Fact]
    public static void ASizeThatIsSetStays()
    {
        var doc = new Document { Language = "de-DE", PageSetup = { Size = PageSize.Letter } };
        doc.AddSection().AddParagraph("Text");
        Assert.Equal(Letter, PaperOf(doc));

        doc = new Document { Language = "en-US", PageSetup = new PageSetup { Size = PageSize.A4 } };
        doc.AddSection().AddParagraph("Text");
        Assert.Equal(A4, PaperOf(doc));
    }

    [Fact]
    public static void TheLanguageCanComeLast()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph("Text");
        section.PageSetup.Margins = new Margins(50); // the section has settings of its own from here on
        Assert.Equal(PageSize.Letter, section.PageSetup.Size);
        doc.Language = "de-DE";

        Assert.Equal(PageSize.A4, section.PageSetup.Size);
        Assert.Equal(A4, PaperOf(doc));
    }

    [Fact]
    public static void MarginsAndLandscapeAloneSetNoSize()
    {
        var doc = new Document { Language = "fr-FR", PageSetup = new PageSetup { Landscape = true, Margins = new Margins(40) } };
        doc.AddSection().AddParagraph("Text");
        Assert.Equal(new PageSize(A4.Height, A4.Width), PaperOf(doc));

        // New settings for one section, which the document sized otherwise.
        doc = new Document { Language = "fr-FR", PageSetup = { Size = PageSize.A5 } };
        var section = doc.AddSection();
        section.AddParagraph("Text");
        section.PageSetup = new PageSetup { Landscape = true };
        Assert.Equal(new PageSize(A4.Height, A4.Width), PaperOf(doc));
        Assert.Equal(PageSize.A4, section.PageSetup.Size);
    }

    [Fact]
    public static void OneSetupInTwoDocumentsGoesByEach()
    {
        var shared = new PageSetup { Margins = new Margins(40) };
        Document german = new() { Language = "de-DE", PageSetup = shared }, american = new() { PageSetup = shared };
        german.AddSection().AddParagraph("Text");
        american.AddSection().AddParagraph("Text");

        Assert.Equal(A4, PaperOf(german));
        Assert.Equal(Letter, PaperOf(american));
        Assert.Equal(A4, PaperOf(german));
    }

    [Fact]
    public static void ASectionThatWasPutIntoTheListGoesByTheDocument()
    {
        var doc = new Document { Language = "de-DE" };
        var section = new Section { PageSetup = new PageSetup { Margins = new Margins(40) } };
        section.AddParagraph("Text");
        doc.Sections.Add(section);

        Assert.Equal(A4, PaperOf(doc));
    }

    [Fact]
    public static void ADrawnPageWithoutASizeStaysLetter()
    {
        // Its places are given in points by the program: another width would cut off what it draws.
        var pdf = new PdfDocument { Language = "de-DE" };
        Assert.Equal(PageSize.Letter.Width, pdf.AddPage().Width);
    }
}

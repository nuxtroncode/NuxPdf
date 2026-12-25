using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// What holds for each of the five reference documents of samples/Reference: the same bytes whenever it is
/// built, pages of US Letter, and what the guide's page on accessibility asks a document to supply. The tests
/// of each document, the classes whose names start with "Reference", check what is on its pages.
/// </summary>
public static class ReferenceDocumentTests
{
    [Theory]
    [MemberData(nameof(ReferenceDocuments.Names), MemberType = typeof(ReferenceDocuments))]
    public static void ItIsTheSameBytesWhenItIsBuiltAgainLater(string name)
    {
        var first = ReferenceDocuments.Get(name);
        // More than a second later, so that a time of day written into the file would be another one.
        var wait = first.BuiltAt.AddSeconds(1.2) - DateTime.UtcNow;
        if (wait > TimeSpan.Zero) Thread.Sleep(wait);

        byte[] again = ReferenceDocuments.Save(ReferenceDocuments.Build(name));

        // Everything but the file identifier, which is random: see WithoutFileIdentifier, and NUXPDF-20.
        byte[] a = ReferenceDocuments.WithoutFileIdentifier(first.Pdf), b = ReferenceDocuments.WithoutFileIdentifier(again);
        Assert.True(a.AsSpan().SequenceEqual(b), $"Two builds of {name} differ outside the file identifier. {ReferenceDocuments.FirstDifference(a, b)}");
        // The identifier is what differs. If this fails, saves have become the same without help, and the
        // masking can go.
        Assert.False(first.Pdf.AsSpan().SequenceEqual(again), $"Two builds of {name} are the same bytes, file identifier included.");
    }

    [Fact]
    public static void WithoutDatesOfItsOwnADocumentIsNotTheSameASecondLater()
    {
        // Why the tests set the dates: a save writes the time it happens at, as the creation date of a new
        // document, as its modification date, and in its metadata.
        static byte[] Saved() => ReferenceDocuments.WithoutFileIdentifier(ReferenceDocuments.Build(ReferenceDocuments.Form).Render().ToArray());
        byte[] first = Saved();
        Thread.Sleep(1200);
        byte[] second = Saved();

        Assert.False(first.AsSpan().SequenceEqual(second), "Two saves a second apart are the same although no date was set.");
    }

    [Fact]
    public static void MaskingTheFileIdentifierChangesNothingElse()
    {
        byte[] pdf = ReferenceDocuments.Get(ReferenceDocuments.Form).Pdf;
        byte[] masked = ReferenceDocuments.WithoutFileIdentifier(pdf);

        Equal(pdf.Length, masked.Length);
        // 64 digits: two identifiers of 16 bytes each, written in hexadecimal. A digit that was 0 already stays.
        int changed = Enumerable.Range(0, pdf.Length).Count(i => pdf[i] != masked[i]);
        Assert.InRange(changed, 32, 64);
        string zeros = new('0', 32);
        Assert.Contains($"/ID [<{zeros}> <{zeros}>]", System.Text.Encoding.Latin1.GetString(masked));
        // And the file is still the document.
        Equal("Membership renewal form", PdfDocument.Open(masked).Info.Title);
    }

    [Theory]
    [InlineData(ReferenceDocuments.Labels, "Mailing labels")]
    [InlineData(ReferenceDocuments.Report, "Staff directory")]
    [InlineData(ReferenceDocuments.Signatures, "Signature page")]
    [InlineData(ReferenceDocuments.Listing, "Example Valley Spring Open 2027: scores")]
    [InlineData(ReferenceDocuments.Form, "Membership renewal form")]
    public static void ItHasATitleALanguageAndTheDatesItWasGiven(string name, string title)
    {
        var saved = PdfDocument.Open(ReferenceDocuments.Get(name).Pdf);

        Equal(title, saved.Info.Title);
        Equal("en-US", saved.Language);
        // A viewer shows the title, not the file name, in its title bar.
        True(saved.Catalog.GetDict("ViewerPreferences")?.Get("DisplayDocTitle") is PdfBool { Value: true }, "The viewer is asked to show the title.");
        Equal(ReferenceDocuments.Date, saved.Info.CreationDate);
        Equal(ReferenceDocuments.Date, saved.Info.ModificationDate);
    }

    [Theory]
    [MemberData(nameof(ReferenceDocuments.Names), MemberType = typeof(ReferenceDocuments))]
    public static void EveryPageIsUSLetter(string name)
    {
        var pages = ReferenceDocuments.Get(name).Pages;

        for (int i = 0; i < pages.Count; i++)
        {
            // Only the first part of the listing is on landscape pages: its first three.
            bool landscape = name == ReferenceDocuments.Listing && i < 3;
            var expected = landscape ? (ReferenceDocuments.LetterHeight, ReferenceDocuments.LetterWidth) : (ReferenceDocuments.LetterWidth, ReferenceDocuments.LetterHeight);
            Equal(expected, (pages[i].Width, pages[i].Height), $"Page {i + 1} of {name}:");
        }
        int count = name switch { ReferenceDocuments.Labels => 3, ReferenceDocuments.Report => 6, ReferenceDocuments.Listing => 5, _ => 1 };
        Equal(count, pages.Count, $"Pages of {name}:");
    }

    /// <summary>The structure elements of a saved file, in reading order, each with its type.</summary>
    private static List<(string Type, PdfDictionary Element)> Structure(byte[] pdf)
    {
        var saved = PdfDocument.Open(pdf);
        True(saved.Catalog.GetDict("MarkInfo")?.Get("Marked") is PdfBool { Value: true }, "The document is marked as tagged.");
        var elements = new List<(string, PdfDictionary)>();
        void Walk(PdfDictionary element)
        {
            elements.Add((element.GetName("S")!, element));
            // /K is one kid or an array of kids; a kid is an element, a number or a reference to marked content.
            var kids = element.Get("K") switch { PdfArray array => array.Items.Select(item => item.Resolve()), PdfObject one => new[] { one }, _ => Array.Empty<PdfObject>() };
            foreach (var kid in kids)
                if (kid is PdfDictionary child && child.ContainsKey("S") && child.GetName("Type") is not ("MCR" or "OBJR")) Walk(child);
        }
        Walk((PdfDictionary)saved.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0]);
        return elements;
    }

    [Theory]
    [MemberData(nameof(ReferenceDocuments.Names), MemberType = typeof(ReferenceDocuments))]
    public static void AllOfItsTextIsTaggedOrMarkedAsDecoration(string name)
    {
        var document = ReferenceDocuments.Get(name);

        Assert.All(document.Pages, page => Assert.All(page.Texts, text => Assert.True(text.Tag.Length > 0, $"\"{text.Value}\" is in no marked content.")));
        // The fonts are embedded, which a tagged document needs: none of the standard fonts that are not.
        Assert.All(document.Pages, page => Assert.All(page.Texts, text => Assert.True(text.Font.StartsWith("Arimo") || text.Font.StartsWith("Cousine"), $"\"{text.Value}\" is in {text.Font}.")));
        Assert.NotEmpty(FontPrograms(document.Pdf));
        Assert.NotEmpty(Structure(document.Pdf));
    }

    [Theory]
    [InlineData(ReferenceDocuments.Labels, 0, 0)]
    [InlineData(ReferenceDocuments.Report, 1, 2)]
    [InlineData(ReferenceDocuments.Signatures, 1, 0)]
    [InlineData(ReferenceDocuments.Listing, 2, 0)]
    [InlineData(ReferenceDocuments.Form, 1, 2)]
    public static void ItsHeadingsAreRealHeadingsInOrder(string name, int level1, int level2)
    {
        var types = Structure(ReferenceDocuments.Get(name).Pdf).Select(element => element.Type).ToList();

        Equal(level1, types.Count(type => type == "H1"), "Headings of level 1:");
        Equal(level2, types.Count(type => type == "H2"), "Headings of level 2:");
        Assert.DoesNotContain(types, type => type is "H3" or "H4" or "H5" or "H6" or "H");
        // Level 2 beneath level 1: no heading of level 2 comes before the first of level 1.
        if (level2 > 0) Assert.True(types.IndexOf("H1") < types.IndexOf("H2"), "A heading of level 2 comes before the first heading of level 1.");
    }

    [Theory]
    [InlineData(ReferenceDocuments.Report, 8)]      // five columns of people, three of departments
    [InlineData(ReferenceDocuments.Form, 3)]
    public static void TheHeaderCellsOfItsTablesAreMarkedAsHeaders(string name, int headerCells)
    {
        var headers = Structure(ReferenceDocuments.Get(name).Pdf).Where(element => element.Type == "TH").ToList();

        Equal(headerCells, headers.Count, "Header cells:");
        // Each says that it is the header of its column.
        Assert.All(headers, header => Equal("Column", header.Element.GetDict("A")?.GetName("Scope")));
    }

    [Fact]
    public static void TheLogoOfTheReportHasAlternativeText()
    {
        var structure = Structure(ReferenceDocuments.Get(ReferenceDocuments.Report).Pdf);

        var figure = Assert.Single(structure, element => element.Type == "Figure");
        Equal("Logo of the Example Valley Residents' Association", figure.Element.GetText("Alt"));
        // No other document has a picture.
        foreach (string name in new[] { ReferenceDocuments.Labels, ReferenceDocuments.Signatures, ReferenceDocuments.Listing, ReferenceDocuments.Form })
            Assert.DoesNotContain(Structure(ReferenceDocuments.Get(name).Pdf), element => element.Type == "Figure");
    }

    [Fact]
    public static void TheGridOfTheListingIsNotInItsStructure()
    {
        // The grid is a table, but it is decoration: it is in the header of its section, and a screen reader that
        // met 21 rows of empty cells on every page would read them out.
        var types = Structure(ReferenceDocuments.Get(ReferenceDocuments.Listing).Pdf).Select(element => element.Type).ToList();

        Assert.DoesNotContain(types, type => type is "Table" or "TR" or "TD" or "TH");
        // What is left is the two titles and a paragraph for each other line.
        var lines = ReferenceDocuments.Get(ReferenceDocuments.Listing).Pages.Sum(page => page.Texts.Count);
        Equal(lines - 2, types.Count(type => type == "P"), "Paragraphs:");
    }
}

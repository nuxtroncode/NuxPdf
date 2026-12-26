using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-204. Headers and footers are decoration, but a link in one has a tag, as PDF/UA asks of every link: one for all the
/// pages it is on, behind the content of the document.
/// </summary>
public static class LinksInHeadersAndFootersTests
{
    private static PdfDocument Letter(int pages, Action<Section>? more = null)
    {
        var doc = new Document { Title = "Letter" };
        var section = doc.AddSection();
        section.Header.AddParagraph("Example Ltd ").AddLink("www.example.org", "https://www.example.org/").AddText(" ").AddLink("info@example.org", "mailto:info@example.org");
        section.Footer.AddParagraph().AddInternalLink("To the start", "start");
        section.AddParagraph("Dear reader").Bookmark = "start";
        more?.Invoke(section);
        for (int i = 1; i < pages; i++) { section.AddPageBreak(); section.AddParagraph("Page"); }
        return PdfDocument.Open(TestOutput.Record(doc.Render().ToArray()));
    }

    private static PdfDictionary Root(PdfDocument pdf) => (PdfDictionary)pdf.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0];
    private static List<PdfDictionary> Kids(PdfDictionary element) => element.GetArray("K")!.Items.Select(kid => kid.Resolve()).OfType<PdfDictionary>().ToList();

    [Fact]
    public static void ALinkInAHeaderOrAFooterHasOneTagForAllPagesBehindTheContent()
    {
        var pdf = Letter(3);
        var parents = pdf.Catalog.GetDict("StructTreeRoot")!.GetDict("ParentTree")!.GetArray("Nums")!;
        var links = Kids(Kids(Root(pdf))[^1]);

        Equal("P P P P", string.Join(" ", Kids(Root(pdf)).Select(kid => kid.GetName("S"))), "three paragraphs and the one that holds the links:");
        Equal("Link Link Link", string.Join(" ", links.Select(kid => kid.GetName("S"))));
        var described = new List<string>();
        foreach (var link in links)
        {
            var references = Kids(link);
            Equal(3, references.Count, "one annotation for each page");
            for (int page = 0; page < 3; page++)
            {
                var annotation = references[page].GetDict("Obj")!;
                Equal("OBJR", references[page].GetName("Type"));
                True(pdf.Pages[page].Dictionary.GetArray("Annots")!.Items.Any(item => ReferenceEquals(item.Resolve(), annotation)), $"the annotation is on page {page + 1}");
                int key = annotation.GetInt("StructParent", -1);
                int at = Enumerable.Range(0, parents.Count / 2).Single(i => (int)parents.Number(2 * i) == key);
                True(ReferenceEquals(parents[2 * at + 1].Resolve(), link), "the annotation leads back to its tag");
                if (page == 0) described.Add(annotation.GetText("Contents")!);
            }
        }
        Equal("www.example.org|info@example.org|To the start", string.Join("|", described));
        // The letterhead stays decoration.
        foreach (var page in pdf.Pages.Select(PageContent.Of))
            Equal("Header Header Header Header Footer", string.Join(" ", page.Texts.Where(text => text.Artifact != null).Select(text => text.Artifact)));
    }

    [Fact]
    public static void AnotherAddressOrOtherWordsAreAnotherLink()
    {
        var pdf = Letter(1, section => section.Footer.AddParagraph().AddLink("www.example.org", "https://www.example.org/").AddText(" ").AddLink("our site", "https://www.example.org/").AddText(" ").AddLink("our site", "https://example.org/other"));

        Equal("2 1 1 1 1", string.Join(" ", Kids(Kids(Root(pdf))[^1]).Select(link => Kids(link).Count)), "the annotations of each link:");
    }

    [Fact]
    public static void APageWithNothingElseTaggedIsTabbedByTheStructureToo()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.Header.AddParagraph().AddLink("www.example.org", "https://www.example.org/");
        section.AddImage(PdfImage.FromFile(Asset("logo.png")), 50);     // decoration
        var pdf = RoundTrip(doc.Render());

        Equal("S", pdf.Pages[0].Dictionary.GetName("Tabs"));
        Equal(1, Kids(Kids(Root(pdf)).Single()).Count, "links");
    }

    [Fact]
    public static void WithoutTagsOrLinksThereIsNoSuchParagraph()
    {
        var doc = new Document { Tagged = false };
        doc.AddSection().Header.AddParagraph().AddLink("www.example.org", "https://www.example.org/");
        True(RoundTrip(doc.Render()).Catalog.Get("StructTreeRoot") is null, "no tags");

        doc = new Document();
        doc.AddSection().Header.AddParagraph("Header");
        doc.Sections[0].AddParagraph("Text");
        Equal(1, Kids(Root(RoundTrip(doc.Render()))).Count, "elements");
    }

    [Fact]
    public static void TheLinksOfARemovedPageGoWithIt()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.Header.AddParagraph().AddLink("www.example.org", "https://www.example.org/");
        section.AddParagraph("one");
        section.AddPageBreak();
        section.AddParagraph("two");
        var pdf = doc.Render();
        pdf.RemovePage(0);
        pdf = RoundTrip(pdf);

        Equal(1, Kids(Kids(Kids(Root(pdf))[^1]).Single()).Count, "annotations of the link");
    }
}

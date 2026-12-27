using System.Runtime.CompilerServices;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;

/// <summary>What the layout of a document with many pages keeps in memory (NUXPDF-207).</summary>
public static class HeaderMemoryTests
{
    /// <summary>A contents list, whose page numbers take more than one pass, and pages with a header and a footer.</summary>
    private static Document WithContents(int pages, Action<Section> fill)
    {
        var doc = new Document();
        var section = doc.AddSection();
        fill(section);
        section.AddTableOfContents();
        for (int i = 0; i < pages; i++) section.AddHeading("Part " + i, 1).PageBreakBefore = true;
        return doc;
    }

    [Fact]
    public static void APassOfTheLayoutStartsWithoutThePagesOfTheOneBefore()
    {
        var doc = WithContents(20, section => section.Footer.AddParagraph("Footer"));
        var passes = new List<WeakReference>();
        var alive = new List<int>();
        doc.PassStarts = pages =>
        {
            GC.Collect();
            alive.Add(passes.Count(pass => pass.IsAlive));
            passes.Add(new WeakReference(pages));
        };
        doc.Render();
        Assert.True(passes.Count > 1, "The contents list took one pass, so the test shows nothing.");
        Assert.All(alive, count => Assert.Equal(0, count));
    }

    private static string Long(string word) => string.Join(' ', Enumerable.Repeat(word, 200));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void PagesShareWhatIsTheSameInTheirHeadersAndFooters(bool tagged)
    {
        var doc = WithContents(20, section =>
        {
            section.Header.AddParagraph(Long("header"));
            section.Header.AddTable().AddRow("A", "table");
            section.Footer.AddParagraph(Long("footer")).AddPageCount();
            section.Footer.AddParagraph("Page ").AddPageNumber();
        });
        doc.Tagged = tagged;
        IReadOnlyList<Document.PageRecord> last = [];
        doc.PassStarts = pages => last = pages;
        doc.Render();
        Assert.True(last.Count > 20);
        foreach (var page in last)
        {
            Assert.Equal(4, page.Furniture.Count);
            for (int block = 0; block < 3; block++) Assert.Same(last[0].Furniture[block].Pieces, page.Furniture[block].Pieces);
        }
        // The page number is another on each page.
        Assert.Equal(last.Count, last.Select(page => page.Furniture[3].Pieces).Distinct().Count());
    }

    [Fact]
    public static void EachLineOfAHeaderIsAnArtifactOfItsOwnOnEveryPage()
    {
        // So it was when each page had a header of its own: what the pages share does not change the file.
        var doc = WithContents(5, section => section.Header.AddParagraph(Long("header")));
        doc.Tagged = true;
        IReadOnlyList<Document.PageRecord> last = [];
        doc.PassStarts = pages => last = pages;
        var pdf = TestSupport.RoundTrip(doc.Render());
        int lines = last[0].Furniture[0].Pieces.Count;
        Assert.True(lines > 5);
        Assert.All(pdf.Pages.Skip(1), page => Assert.Equal(lines, TestSupport.ContentOf(page).Split("/Subtype /Header").Length - 1));
    }

    [Fact]
    public static void SectionsThatAreNumberedApartShowTheirOwnPageCounts()
    {
        var doc = new Document();
        foreach (int pages in new[] { 3, 5 })
        {
            var section = doc.AddSection();
            section.FirstPageNumber = 1;
            section.Footer.AddParagraph("Of ").AddPageCount();
            for (int i = 0; i < pages; i++) section.AddParagraph("Text").PageBreakBefore = i > 0;
        }
        Assert.Equal(["Of 3", "Of 3", "Of 3", "Of 5", "Of 5", "Of 5", "Of 5", "Of 5"],
            TestSupport.RoundTrip(doc.Render()).Pages.Select(page => PageContent.Of(page).Texts[0].Value));
    }

    [Fact]
    public static void AHeaderChangedBetweenTwoSavesIsDrawnAsItIsThen()
    {
        var doc = WithContents(3, section => section.Header.AddParagraph("Before"));
        doc.Render();
        ((Paragraph)doc.Sections[0].Header.Blocks[0]).AddText(" and after");
        Assert.All(TestSupport.RoundTrip(doc.Render()).Pages, page => Assert.Equal("Before and after", PageContent.Of(page).Texts[0].Value));
    }

    /// <summary>One table object in two places with another room in each: the warning is about the place it names, whichever was laid out last.</summary>
    [Theory]
    [InlineData(true, "a text frame on page 1", "room for 200, so each was made narrower, to 33.33 %")]
    [InlineData(false, "the header on page 1", "room for 468, so each was made narrower, to 78 %")]
    public static void ATableInTwoPlacesIsReportedWithTheRoomOfThePlaceThatIsNamed(bool frameInHeader, string place, string room)
    {
        var doc = new Document();
        var section = doc.AddSection();
        var table = new Table();
        table.AddColumn(300);
        table.AddColumn(300);
        table.AddRow("a", "b");
        if (frameInHeader) section.Header.AddTextFrame(0, 0, 200).Content.Add(table); else section.Header.Add(table);
        if (frameInHeader) section.Add(table); else section.AddTextFrame(0, 0, 200).Content.Add(table);
        for (int i = 0; i < 3; i++) section.AddParagraph("Text").PageBreakBefore = i > 0;
        doc.Render();
        var warning = Assert.Single(doc.Warnings);
        Assert.Equal(LayoutWarningKind.TableMadeNarrower, warning.Kind);
        Assert.Contains(place, warning.Message);
        Assert.Contains(room, warning.Message);
    }

    [Fact]
    public static void AColumnWithoutRoomIsReportedWhereItHasNoneThoughTheTableIsMadeNarrowerElsewhere()
    {
        var doc = new Document();
        var section = doc.AddSection();
        var table = new Table();
        table.AddColumn(300);
        table.AddColumn();
        table.AddRow("a", "b");
        section.Header.AddTextFrame(0, 0, 300).Content.Add(table);
        section.AddTextFrame(0, 200, 200).Content.Add(table);
        doc.Render();
        Assert.Equal([LayoutWarningKind.ColumnWithoutRoom, LayoutWarningKind.TableMadeNarrower], doc.Warnings.Select(warning => warning.Kind));
        Assert.Contains("leave it 0 of the 300 points", doc.Warnings[0].Message);
        Assert.Contains("room for 200", doc.Warnings[1].Message);
    }
}

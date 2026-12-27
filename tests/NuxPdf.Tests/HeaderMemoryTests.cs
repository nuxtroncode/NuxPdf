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
}

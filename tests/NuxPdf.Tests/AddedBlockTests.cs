using System.Reflection;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>Every Add method of a section, cell, header, footer or text frame gives back what it added.</summary>
public static class AddedBlockTests
{
    [Fact]
    public static void NoAddMethodOfAContainerReturnsNothing()
    {
        var adds = typeof(BlockContainer).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(method => method.Name.StartsWith("Add", StringComparison.Ordinal)).ToList();
        True(adds.Count > 5, $"the Add methods are found: {adds.Count}");
        Equal("", string.Join(", ", adds.Where(method => method.ReturnType == typeof(void)).Select(method => method.Name)), "Add methods that return nothing;");
    }

    [Fact]
    public static void APageBreakAndASpacerAreReturnedAsTheyStandInTheSection()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph("First page");
        PageBreak pageBreak = section.AddPageBreak();
        section.AddParagraph("Above");
        Spacer spacer = section.AddSpacer(10);
        section.AddParagraph("Beneath");
        True(section.Blocks[1] == pageBreak && section.Blocks[3] == spacer && spacer.Height == 10, "what is returned is in the section");

        double Apart()
        {
            var texts = PageContent.Of(RoundTrip(doc.Render()).Pages[1]).Texts;
            return Math.Abs(texts[1].Y - texts[0].Y);
        }
        double before = Apart();
        spacer.Height = 60;
        Near(before + 50, Apart(), "the space grows with the height of the returned spacer:");
    }

    [Fact]
    public static void ToArrayOfADocumentGivesTheFileAndTheWarnings()
    {
        var doc = new Document { Title = "Bytes" };
        doc.AddSection().AddParagraph("Text");
        var opened = PdfDocument.Open(TestOutput.Record(doc.ToArray()), new PdfOpenOptions { Strict = true });
        Equal("Bytes", opened.Info.Title, "the title;");
        Equal("Text", PageContent.Of(opened.Pages.Single()).Texts.Single().Value, "the text;");
        Equal(0, doc.Warnings.Count, "warnings of a document that fits;");

        var wide = doc.AddSection().AddTable();
        wide.AddColumn(2000);
        wide.AddRow("a");
        doc.ToArray();
        True(doc.Warnings.Count > 0, "a table wider than the page is in Warnings after ToArray, as after Save");

        var broken = new Document();
        broken.AddSection().AddParagraph("Text").Style = "No such style";
        Throws<KeyNotFoundException>(() => broken.ToArray());
    }
}

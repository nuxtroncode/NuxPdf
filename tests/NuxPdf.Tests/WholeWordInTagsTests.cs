using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-75. A word that is divided between two lines, at a slash of an address or where a narrow column cuts it, is one
/// word to software that reads by the tags: its parts follow each other in the content of their element with nothing
/// between them, since NUXPDF-204 puts a space only where a word ends. So nothing stands for the word in the file
/// (/ActualText), which would be copied and found in place of what the page shows.
/// </summary>
public static class WholeWordInTagsTests
{
    private const string Address = "https://www.example.org/reports/2027/quarterly/index.html", Word = "Internationalization";

    private static Document Narrow(bool tagged = true)
    {
        var doc = new Document { Font = PdfFontFamily.Cousine, FontSize = 10, Tagged = tagged };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(300, 400), Margins = new Margins(20) };
        // Ten characters to a line.
        section.AddParagraph(Address + " and " + Word).RightIndent = 200;
        var table = section.AddTable();
        table.CellPadding = 0;
        table.AddColumn(60);
        table.AddColumn(60);
        table.AddRow(Address, Word + " twice");
        return doc;
    }

    [Fact]
    public static void AWordDividedBetweenLinesIsReadAsOneWord()
    {
        byte[] pdf = TestOutput.Record(Narrow().Render().ToArray());
        var texts = PageContent.OfAll(pdf)[0].Texts;

        True(texts.Count(text => text.Value.StartsWith("Internat", StringComparison.Ordinal) && text.Value.Length <= 10) == 2, "the word is cut in the paragraph and in the cell:\n" + string.Join("\n", texts.Select(text => text.Value)));
        True(texts.Count(text => text.Value == "https://") == 2, "the address is divided at its slashes in both");
        Equal($"Document[P[\"{Address} and {Word}\"] Table[TR[TD[\"{Address}\"] TD[\"{Word} twice\"]]]]", TagTree.Of(pdf));
        True(texts.All(text => text.ActualText is null), "nothing stands for what is shown");
    }

    /// <summary>What a program that reads the page line by line gets is what it gets without tags, but for the spaces at the ends of lines.</summary>
    [Fact]
    public static void WhatIsCopiedFromThePageIsWhatItShows()
    {
        string tagged = IndependentReader.TextOf(Narrow().Render().ToArray()), plain = IndependentReader.TextOf(Narrow(tagged: false).Render().ToArray());

        Equal(plain, tagged);
        True(tagged.Contains("https://", StringComparison.Ordinal) && !tagged.Contains(Address + " " + Address, StringComparison.Ordinal), "each part is on the page once: " + tagged);
    }
}

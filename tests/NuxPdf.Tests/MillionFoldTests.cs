using System.Globalization;
using System.Text;
using Xunit;

namespace NuxPdf.Tests;

/// <summary>Files that are small for what they have a million of. They take neither the time nor the memory that somebody wants them to take.</summary>
public static class MillionFoldTests
{
    private const string Pages = "<</Type/Pages/Kids[3 0 R]/Count 1>>", Page = "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]>>";

    [Theory, InlineData("<</A", " 1", ">>"), InlineData("<</A", "", ""), InlineData("<</A", " (", ""), InlineData("<</A", " <", ""), InlineData("[", "", "]")]
    public static void ACatalogWithAMillionNestedValuesIsRefusedAtOnceAndTheMessageSaysWhy(string open, string inside, string close)
    {
        byte[] file = File($"<</Type/Catalog/Pages 2 0 R/X {Many(open, 1_000_000)}{inside}{Many(close, 1_000_000)}>>", Pages, Page);
        double before = ThreadCpu.Seconds();
        string message = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file)).Message;
        Assert.InRange(ThreadCpu.Seconds() - before, 0, 1.5);
        Assert.StartsWith("The file has no document catalog that can be read", message);
        Assert.Contains("nested more than 200 deep", message);
        Assert.Contains("in object 1", message);
    }

    /// <summary>
    /// Each of the 200 dictionaries that are read says for itself that the value in it cannot be mended. That takes next to nothing of the stack: on
    /// Windows, where 200 of them each caught the exception and threw it again, the stack of a thread was used up, which ends the process.
    /// </summary>
    [Theory, InlineData("<</A", " 1", ">>"), InlineData("<</A", "", ""), InlineData("<</A", " (", "")]
    public static void ACatalogWithAMillionNestedValuesIsRefusedOnTheStackOfAnOrdinaryThread(string open, string inside, string close)
    {
        byte[] file = File($"<</Type/Catalog/Pages 2 0 R/X {Many(open, 1_000_000)}{inside}{Many(close, 1_000_000)}>>", Pages, Page);
        Assert.Contains("nested more than 200 deep", Assert.IsType<PdfFormatException>(OpenedWithAStackOf(1024, file)).Message);
    }

    /// <summary>NUXPDF-322. On a smaller stack too the process does not end, and a file that is not read is refused.</summary>
    [Theory, InlineData("closed"), InlineData("open"), InlineData("arrays"), InlineData("broken"), InlineData("twice broken"), InlineData("pages")]
    public static void NestedValuesAndPagesDoNotEndTheProcessOnASmallStack(string what)
    {
        string value = what switch
        {
            "closed" => $"{Many("<</A", 1_000_000)} 1{Many(">>", 1_000_000)}",
            "open" => Many("<</A", 1_000_000),
            "arrays" => Many("[", 1_000_000) + Many("]", 1_000_000),
            "broken" => $"{Many("<</A", 190)} zzz{Many(">>", 190)}",
            "twice broken" => $"{Many("<</A", 190)} zzz /B yyy{Many(">>", 190)}",
            _ => "1",
        };
        byte[] file = what != "pages" ? File($"<</Type/Catalog/Pages 2 0 R/X {value}>>", Pages, Page)
            : File(["<</Type/Catalog/Pages 2 0 R>>", .. Enumerable.Range(2, 99).Select(i => $"<</Type/Pages/Count 1/Kids[{i + 1} 0 R]>>"), $"<</Type/Page/MediaBox[0 0 200 100]/X {Many("<</A", 190)} zzz{Many(">>", 190)}>>"]);
        // What a level takes of the stack depends on how far the runtime has optimized the code, so those that are not nested too deep can be read as well. None ends the process.
        bool tooDeep = what is "closed" or "open" or "arrays";
        foreach (int kilobytes in new[] { 192, 256, 512 })
            if (OpenedWithAStackOf(kilobytes, file) is var thrown && (tooDeep || thrown is not null)) Assert.IsType<PdfFormatException>(thrown);
    }

    [Fact]
    public static void WhatIsNestedAsRealFilesNestItIsReadOnASmallStack()
    {
        byte[] file = File($"<</Type/Catalog/Pages 2 0 R/X {Many("<</A[", 7)} 1{Many("]>>", 7)}>>", "<</Type/Pages/Kids[3 0 R]/Count 1>>",
            "<</Type/Pages/Parent 2 0 R/Kids[4 0 R]/Count 1>>", "<</Type/Pages/Parent 3 0 R/Kids[5 0 R]/Count 1>>", "<</Type/Page/Parent 4 0 R/MediaBox[0 0 200 100]>>");
        Assert.Null(OpenedWithAStackOf(128, file));
    }

    /// <summary>NUXPDF-322. What was opened on a large stack is merged on a small one: refused or done, and the process does not end.</summary>
    [Theory, InlineData("<</A", ">>"), InlineData("[", "]")]
    public static void NestedValuesAreMergedOrRefusedOnASmallStack(string open, string close)
    {
        byte[] file = File("<</Type/Catalog/Pages 2 0 R>>", Pages, $"<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]/X {Many(open, 190)} 1{Many(close, 190)}>>");
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        // On the smallest the runtime never says that there is enough left.
        Assert.IsType<PdfFormatException>(OnAStackOf(128, () => target.ImportPages(source)));
        Assert.Empty(target.Pages);
        foreach (int kilobytes in new[] { 144, 160, 192, 256 })
            if (OnAStackOf(kilobytes, () => PdfDocument.Merge(source)) is { } thrown) Assert.IsType<PdfFormatException>(thrown);
        // The refusal says nothing of the source: the same call is done where there is room.
        target.ImportPages(source);
        Assert.True(Assert.Single(target.Pages).Dictionary.ContainsKey("X"));
        Assert.Contains(Many(open, 20), Encoding.Latin1.GetString(Plain(target)).Replace(" ", "").Replace("\n", ""));
    }

    private static byte[] Plain(PdfDocument doc)
    {
        doc.CompressObjects = false;
        return doc.ToArray();
    }

    private static Exception? OpenedWithAStackOf(int kilobytes, byte[] file) => OnAStackOf(kilobytes, () => PdfDocument.Open(file));

    private static Exception? OnAStackOf(int kilobytes, Action work)
    {
        Exception? thrown = null;
        var thread = new Thread(() => { try { work(); } catch (Exception e) { thrown = e; } }, kilobytes * 1024);
        thread.Start();
        thread.Join();
        return thrown;
    }

    [Fact]
    public static void APageThatIsListedAMillionTimesIsWarnedOfOnceAndTakesLittleMemory()
    {
        byte[] file = File("<</Type/Catalog/Pages 2 0 R>>", $"<</Type/Pages/Count 1/Kids[{Many("3 0 R ", 1_000_000)}]>>", Page);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var pdf = PdfDocument.Open(file);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 250_000_000);
        Assert.Single(pdf.Pages);
        Assert.Contains("more than once", Assert.Single(pdf.Warnings).Message);
    }

    [Fact]
    public static void AListOfManyItemsInTheXmpMetadataTakesLittleMemoryWhenTheInformationIsSet()
    {
        const int Items = 300_000;
        string xmp = "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'><rdf:Description rdf:about='' xmlns:dc='http://purl.org/dc/elements/1.1/'>"
            + $"<dc:subject><rdf:Bag>{Many("<rdf:li>a</rdf:li>", Items)}</rdf:Bag></dc:subject></rdf:Description></rdf:RDF></x:xmpmeta>";
        byte[] file = File("<</Type/Catalog/Pages 2 0 R/Metadata 4 0 R>>", Pages, Page, $"<</Type/Metadata/Subtype/XML/Length {xmp.Length}>>\nstream\n{xmp}\nendstream");
        var pdf = PdfDocument.Open(file);
        pdf.Info.Title = "Set";
        pdf.Info.Keywords = "b";
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] saved = pdf.ToArray();
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 34L * xmp.Length);
        Assert.Equal("Set", PdfDocument.Open(saved).Info.Title);
    }

    private static string Many(string text, int times) => new StringBuilder(text.Length * times).Insert(0, text, times).ToString();

    private static byte[] File(params string[] objects)
    {
        var file = new StringBuilder("%PDF-1.7\n");
        var places = new List<int>();
        foreach (string body in objects)
        {
            places.Add(file.Length);
            file.Append(CultureInfo.InvariantCulture, $"{places.Count} 0 obj\n{body}\nendobj\n");
        }
        int table = file.Length;
        file.Append(CultureInfo.InvariantCulture, $"xref\n0 {places.Count + 1}\n0000000000 65535 f \n");
        foreach (int place in places) file.Append(CultureInfo.InvariantCulture, $"{place:D10} 00000 n \n");
        file.Append(CultureInfo.InvariantCulture, $"trailer\n<</Size {places.Count + 1}/Root 1 0 R>>\nstartxref\n{table}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(file.ToString());
    }
}

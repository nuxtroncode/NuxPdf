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
        Exception? thrown = null;
        var thread = new Thread(() => { try { PdfDocument.Open(file); } catch (Exception e) { thrown = e; } }, 1024 * 1024);
        thread.Start();
        thread.Join();
        Assert.Contains("nested more than 200 deep", Assert.IsType<PdfFormatException>(thrown).Message);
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

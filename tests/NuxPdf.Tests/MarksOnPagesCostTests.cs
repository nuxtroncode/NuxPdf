using System.Text;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-209. Drawing for a tag on a page of a file reads what the page holds, which costs what there is to read. A comment that holds
/// a million names, and a page of thousands of streams or forms, took a minute and 95 GB of allocations.
/// </summary>
public static class MarksOnPagesCostTests
{
    private const int MB = 1 << 20, Count = 20_000;

    /// <summary>The time is that of the thread. It takes a twentieth of the limit or less.</summary>
    private static int FirstNumber(byte[] file, int most)
    {
        var doc = PdfDocument.Open(file);
        var element = doc.Structure.Root.AddChild("P");
        var g = doc.Pages[0].Graphics;
        var (seconds, bytes) = ThreadCpu.Cost(() => g.BeginMarkedContent(element));
        True(bytes < (long)most * MB, $"it took {bytes / MB} MB, and may take {most}");
        InTime(seconds < 3, $"it took {seconds:0.0} s, and may take 3");
        return doc.Pages[0].NextMcid - 1;
    }

    private static byte[] Page(string contents, string resources, params string[] more) => RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents {contents} /Resources <<{resources}>>>>", .. more]);
    private static string Stream(string data, string entries = "") => RawPdf.Stream(entries, Encoding.Latin1.GetBytes(data));
    private static string Times(string what, int count) => new StringBuilder(what.Length * count).Insert(0, what, count).ToString();
    private static string Marks(int i) => string.Concat(Enumerable.Range(10 * i, 10).Select(number => $"/P <</MCID {number}>> BDC EMC "));

    /// <summary>One comment, comments without anything between them, and behind them a word that is as long.</summary>
    [Theory, InlineData("/%", ""), InlineData("%/MCID\n", ""), InlineData("/MCID%", "\n"), InlineData("%/MCID\n", "long")]
    public static void NamesInComments(string what, string behind)
    {
        string last = behind == "long" ? Times("0", 1_000_000) : behind + "/MCID 0";
        Equal(1, FirstNumber(Page("4 0 R", "", Stream(Times(what, 400_000) + last)), 40), "the number;");
    }

    [Fact]
    public static void StreamsOfAPage() =>
        Equal(10 * Count, FirstNumber(Page($"[{string.Join(" ", Enumerable.Range(4, Count).Select(i => i + " 0 R"))}]", "", [.. Enumerable.Range(0, Count).Select(i => Stream(Marks(i)))]), 250), "the number;");

    [Fact]
    public static void FormsOfAPage() =>
        Equal(10 * Count, FirstNumber(Page("4 0 R", $"/XObject <<{string.Concat(Enumerable.Range(0, Count).Select(i => $"/F{i} {5 + i} 0 R "))}>>",
            [Stream(string.Concat(Enumerable.Range(0, Count).Select(i => $"/F{i} Do "))), .. Enumerable.Range(0, Count).Select(i => Stream(Marks(i), "/Type /XObject /Subtype /Form /BBox [0 0 9 9]"))]), 250), "the number;");
}

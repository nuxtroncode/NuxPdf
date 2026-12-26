using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;

/// <summary>
/// Random documents of marked lines (<see cref="MarkedDocument"/>) are laid out with every line exactly once, in
/// PDF and RTF alike, every cell tagged, and nothing beneath the bottom margin without a warning that says why
/// (NUXPDF-95). The first seeds are documents with a defect that NUXPDF-95 fixed, so that a quick run lays them out
/// and fails where a fix is undone.
/// </summary>
public static class MarkedDocumentTests
{
    // Before NUXPDF-95 these drew lines of a piece of a cell beneath the space above it, past the bottom margin of a
    // page that has no warning (rule B). In these no line may be beneath the margin of a page without a warning.
    private static readonly int[] BeneathSpace = [47, 307, 309, 317];

    // Before NUXPDF-95 these left a page holding only space before something that needs more than a page to start
    // (rule C). In these no page may be empty.
    private static readonly int[] SpaceAlone = [221, 208, 281, 311];

    // Before NUXPDF-95 these lost the text of tables nested two deep from the RTF.
    private static readonly int[] NestedInRtf = [3, 8, 27, 63, 41, 43];

    // Before NUXPDF-114 these drew a paragraph with borders, or a row with an exact height, in a nested table beneath the
    // bottom margin of a page that has no warning. So did 281, which is in the list above.
    private static readonly int[] BeneathTheMargin = [231, 271];

    private static readonly int[] DefectSeeds = [.. BeneathTheMargin, .. BeneathSpace, .. SpaceAlone, .. NestedInRtf];

    private static IEnumerable<int> Seeds(int count) => DefectSeeds.Concat(Enumerable.Range(1, int.MaxValue - 1).Except(DefectSeeds)).Take(count);

    private static readonly Lazy<PdfImage> Image = new(() => PdfImage.FromFile(TestSupport.Asset("logo.png")));

    [Fact]
    public static void EveryLineIsThereOnceAndNothingIsBeneathTheMarginWithoutAWarning()
    {
        var failures = new List<string>();
        // About 50 ms a document: 16 s in full, 2 s in a quick run.
        foreach (int seed in Seeds(LongRun.Cases(320)))
        {
            var problems = Problems(seed, onItsPage: BeneathSpace.Contains(seed), noEmptyPage: SpaceAlone.Contains(seed));
            if (problems.Count > 0) failures.Add($"seed {seed}: {string.Join("; ", problems)}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public static void ADocumentWithACellThatNoColumnIsLeftForIsRefusedInPdfAndRtf()
    {
        int refused = 0;
        foreach (int seed in Enumerable.Range(1, LongRun.Cases(160)))
        {
            var marked = new MarkedDocument(seed, Image.Value, overfull: true);
            if (!marked.HasCellWithoutAColumn) continue;
            refused++;
            var pdf = Assert.Throws<InvalidOperationException>(() => marked.Document.Render());
            var rtf = Assert.Throws<InvalidOperationException>(() => marked.Document.ToRtf());
            Assert.Equal(pdf.Message, rtf.Message);
            Assert.Contains("has no column left", pdf.Message);
        }
        Assert.True(refused >= LongRun.Cases(160) / 4, $"documents with a cell too many: {refused}");
    }

    private static readonly Regex MarkerPattern = new(@"m(\d+)_(\d{3})", RegexOptions.CultureInvariant);    private static readonly Regex PiecePattern = new(@"^[m0-9_]+$", RegexOptions.CultureInvariant);

    /// <summary>What is wrong with the document of a seed, if anything.</summary>
    /// <param name="onItsPage">Whether only a warning about the same page excuses such lines, not one anywhere.</param>
    /// <param name="noEmptyPage">Whether a page that shows nothing but the header and footer counts.</param>
    internal static List<string> Problems(int seed, bool onItsPage = false, bool noEmptyPage = false)
    {
        var marked = new MarkedDocument(seed, Image.Value);
        var doc = marked.Document;
        var problems = new List<string>();
        byte[]? pdf = null;
        // Laying out terminates: a document takes about 100 ms of processor time, so 5 s is a hang. The time is that
        // of the thread that lays it out, which a busy machine does not lengthen. Only a layout that never ends is
        // given up on by the clock, after two minutes. The layout runs on a thread of its own, not one of the pool:
        // a pool thread waiting for another would hold back the tasks of other tests that run beside this one.
        double seconds = 0;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                double started = ThreadCpu.Seconds();
                pdf = doc.Render().ToArray();
                seconds = ThreadCpu.Seconds() - started;
            }
            catch (Exception e) { error = e; }
        }) { IsBackground = true };
        thread.Start();
        if (!thread.Join(TimeSpan.FromMinutes(2))) return [$"not laid out in two minutes ({marked.Description})"];
        if (error is { } e) return [$"{e.GetType().Name}: {e.Message} ({marked.Description})"];
        if (seconds > 5) return [$"laid out in {seconds:0.0} s of processor time ({marked.Description})"];

        var pages = PageContent.OfAll(pdf!);
        // A line divided in a narrow column is drawn as pieces, one after the other, on one page or two: the
        // pieces of marked lines run together have the marker whole. Headers, footers and header rows are left out.
        var all = new StringBuilder();
        var under = new List<string>();
        for (int p = 0; p < pages.Count; p++)
        {
            var page = pages[p];
            var marks = page.Texts.Where(text => PiecePattern.IsMatch(text.Shown)).ToList();
            foreach (var text in marks) all.Append(text.Shown);
            // Where the header and footer leave the page less room than a line or two, a piece that cannot be
            // divided runs over the bottom margin, as the guide says, without a warning.
            double bottom = page.Height - marked.Margin + 0.01;
            var footer = page.Texts.Where(text => text.Shown.StartsWith("FTR", StringComparison.Ordinal) || text.Shown.StartsWith("PG", StringComparison.Ordinal)).ToList();
            var header = page.Texts.Where(text => text.Shown == "HDR").ToList();
            double top = header.Count == 0 ? marked.Margin : Math.Max(marked.Margin, header.Max(text => text.Y) + header[0].Size / 2);
            double end = footer.Count == 0 ? bottom : Math.Min(bottom, footer.Min(text => text.Y) - footer[0].Size);
            if (end - top < 2 * marked.LineHeight) continue;
            // A warning says why lines are beneath the margin: one about anything, or one about this page, such as
            // a row with an exact height taller than the page. That a header is too tall says nothing of such lines.
            if (onItsPage ? doc.Warnings.Any(warning => warning.PageNumber == p + 1) : doc.Warnings.Any(warning => warning.Kind != LayoutWarningKind.HeaderOrFooterTooTall)) continue;
            foreach (var text in marks)
                if (text.Y > bottom && MarkerPattern.Match(text.Shown) is { Success: true } m)
                    under.Add($"{text.Shown} at {text.Y:0.#} on page {p + 1} of {page.Height:0.#}, in {marked.Where[int.Parse(m.Groups[1].Value)]}");
        }
        var count = new Dictionary<string, int>();
        foreach (Match m in MarkerPattern.Matches(all.ToString())) count[m.Value] = count.GetValueOrDefault(m.Value) + 1;
        // RTF ignores the ends of its lines, which the writer puts anywhere.
        string rtf = doc.ToRtf().Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal);
        var missing = new List<string>();
        var twice = new List<string>();
        var notInRtf = new List<string>();
        foreach (var (id, lines) in marked.Lines)
            for (int line = 1; line <= lines; line++)
            {
                string marker = MarkedDocument.Marker(id, line);
                int n = count.GetValueOrDefault(marker);
                if (n == 0 && !marked.MayBeClipped.Contains(id)) missing.Add(marker);
                if (n > 1) twice.Add(marker);
                if (!rtf.Contains(marker, StringComparison.Ordinal)) notInRtf.Add(marker);
            }
        if (missing.Count > 0) problems.Add($"{missing.Count} lines missing, such as {string.Join(", ", missing.Take(3))}");
        if (twice.Count > 0) problems.Add($"{twice.Count} lines drawn twice, such as {string.Join(", ", twice.Take(3))}");
        if (notInRtf.Count > 0) problems.Add($"{notInRtf.Count} lines missing from the RTF, such as {string.Join(", ", notInRtf.Take(3))}");
        if (noEmptyPage)
            for (int p = 0; p < pages.Count; p++)
                if (pages[p] is { Lines.Count: 0, Fills.Count: 0, Pictures.Count: 0 } empty && !empty.Texts.Any(text => PiecePattern.IsMatch(text.Shown) || text.Shown == "HROW"))
                    problems.Add($"page {p + 1} shows nothing but the header and footer");
        if (under.Count > 0)
            problems.Add($"{under.Count} lines beneath the bottom margin without a warning, such as {string.Join(", ", under.Take(3))}");
        if (doc.Tagged)
        {
            var saved = PdfDocument.Open(pdf!);
            int cells = GuideTests.Elements(saved.Catalog.Get("StructTreeRoot")).Count(element => element.GetName("S") is "TD" or "TH");
            if (cells != marked.Cells) problems.Add($"{cells} cells tagged of {marked.Cells}");
        }
        if (problems.Count > 0) problems.Add(marked.Description);
        return problems;
    }
}

using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// What the layout of random documents may cost in processor time. A document is long because it shows much, and
/// what it costs then goes with the size of its file: 0.12 to 0.41 seconds for each million bytes where it was
/// measured, whatever the page size, while the cost of a page differs by a factor of sixty. Each document may
/// take about five times the most of that, so that a slower machine passes, and all together about five times
/// their mean of 0.2. The time is that of the thread that lays the document out, so it stays the time of one
/// document, and the sum that of all, where several are laid out at the same time. Collecting memory is not in it:
/// the tests run with server garbage collection, which has threads of its own for that. It was in it before, when
/// the same documents took about twice the time and the limits for a million bytes were twice as high.
/// </summary>
internal sealed class LayoutCost
{
    private readonly Lock _gate = new();
    private double _seconds, _millions;

    /// <summary>Lays a document out, adds what that cost, and returns the file as it is read back.</summary>
    /// <param name="document">The document.</param>
    /// <param name="number">Its number, which every failure names.</param>
    /// <param name="wait">How long to wait on the wall clock, only to end a layout that never returns; 15 minutes by default.</param>
    /// <param name="within">What the failure says of that wait.</param>
    public async Task<PdfDocument> LayOut(Document document, int number, TimeSpan? wait = null, string within = "")
    {
        // The limit is on the processor time of the thread that lays the document out, which a busy machine does
        // not lengthen, and grows with the size of the file, so that a document that is long because it shows all
        // of its content passes.
        var cancel = TestContext.Current.CancellationToken;
        var task = Task.Run(() =>
        {
            double started = ThreadCpu.Seconds();
            byte[] bytes = document.Render().ToArray();
            return (Bytes: bytes, Seconds: ThreadCpu.Seconds() - started);
        }, cancel);
        var first = await Task.WhenAny(task, Task.Delay(wait ?? TimeSpan.FromMinutes(15), cancel));
        True(first == task, $"document {number} did not finish laying out{within}");
        var (file, seconds) = await task;
        var pdf = PdfDocument.Open(file);
        True(pdf.Pages.Count >= 1, $"document {number} has pages");
        Add($"document {number} of {pdf.Pages.Count} pages", seconds, file.Length);
        return pdf;
    }

    public void Add(string document, double seconds, int bytes)
    {
        double millions = bytes / 1e6, most = 5 + 2 * millions;
        lock (_gate)
        {
            _seconds += seconds;
            _millions += millions;
        }
        InTime(seconds < most, $"{document} took {seconds:F1} s of processor time to lay out a file of {millions:F1} million bytes; at most {most:F0} s");
    }

    /// <summary>Checks the time of all the documents together. Called when the last of them is done.</summary>
    public void CheckTotal()
    {
        double most = 10 + _millions;
        InTime(_seconds < most, $"the documents took {_seconds:F1} s of processor time together, for {_millions:F1} million bytes; at most {most:F0} s");
    }
}

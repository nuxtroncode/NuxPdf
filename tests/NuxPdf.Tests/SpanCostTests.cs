using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>What it costs to divide rows joined by a cell that spans them (NUXPDF-94).</summary>
public static class SpanCostTests
{
    /// <summary>
    /// Rows joined by a cell cost about as much each however many there are: a part after a cut shares the rows of
    /// the whole.
    /// </summary>
    [Fact]
    public static void TheCostOfDividingGrowsWithTheNumberOfRowsAndNotFaster()
    {
        static Document Of(int rows)
        {
            var doc = new Document { Font = PdfFontFamily.Helvetica };
            var t = doc.AddSection().AddTable();
            t.AddColumn(80);
            t.AddColumn();
            for (int i = 0; i < rows; i++)
            {
                var row = t.AddRow();
                if (i == 0) row.AddCell("L001", 1, rows);
                row.AddCell("V");
            }
            return doc;
        }
        Of(2000).Render();
        // The least of a few runs of each, taken in turn, so that a pause or a busy machine does not count. Four times
        // the rows should take four times as long, and sixteen times where each part goes through all the rows. A
        // machine of GitHub's came to 6.4 without a fault, perhaps because its cache holds 5,000 rows and not 20,000,
        // so ten is the limit. Memory does not depend on the machine: it notices first where rows are copied. The
        // least time is one step of the clock that Windows has for a thread, so that no run counts as none.
        const double step = 1 / 64.0;
        (double Seconds, long Bytes) few = (double.MaxValue, long.MaxValue), many = few;
        for (int round = 0; round < 3 || round < 12 && many.Seconds > 10 * Math.Max(few.Seconds, step); round++)
        {
            var (one, other) = (Of(5000), Of(20000));
            var (seconds, bytes) = ThreadCpu.Cost(() => one.Render());
            few = (Math.Min(few.Seconds, seconds), Math.Min(few.Bytes, bytes));
            (seconds, bytes) = ThreadCpu.Cost(() => other.Render());
            many = (Math.Min(many.Seconds, seconds), Math.Min(many.Bytes, bytes));
        }
        True(many.Bytes <= 5 * few.Bytes, $"20,000 joined rows allocated {many.Bytes:N0} bytes and 5,000 allocated {few.Bytes:N0}");
        InTime(many.Seconds <= 10 * Math.Max(few.Seconds, step), $"20,000 joined rows took {many.Seconds:0.000} s of processor time and 5,000 took {few.Seconds:0.000}");
    }
}

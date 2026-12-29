using System.Diagnostics;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

public static class KeepTogetherCostTests
{
    [Fact]
    public static void ManyBlocksThatNoPageHoldsTakeATimeThatGrowsWithTheirNumber()
    {
        static double Seconds(int groups)
        {
            var doc = new Document { Tagged = false, PageSetup = new PageSetup { Size = new PageSize(200, 100), Margins = new Margins(10) } };
            var section = doc.AddSection();
            for (int i = 0; i < groups; i++)
            {
                var kept = section.AddKeepTogether();
                for (int j = 0; j < 8; j++) kept.AddParagraph("A line");
            }
            var watch = Stopwatch.StartNew();
            Equal(groups, doc.Render() is null ? 0 : doc.Warnings.Count, "warnings:");
            return watch.Elapsed.TotalSeconds;
        }
        Seconds(500);
        double few = Seconds(3000), many = Seconds(12_000);
        InTime(many < 9 * few + 0.5, $"12,000 took {many:F2} s and 3,000 {few:F2} s");
    }
}

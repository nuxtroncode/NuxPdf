using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

public static class CarriedForwardSamples
{
    public static void CarriedForward()
    {
        #region Sample: CarriedForward
        foreach (int count in new[] { 0, 1, 500 })
        {
            Statement($"statement-{count}.pdf", Enumerable.Range(1, count).Select(n => ($"Payment {n}", 10.25m)).ToList());
        }

        static void Statement(string file, List<(string Text, decimal Amount)> payments)
        {
            var doc = new Document { Title = "Statement" };
            var section = doc.AddSection();
            section.Header.AddParagraph("Statement");

            // A table for each page. With no payments there is one, with a total of nothing.
            var pages = payments.Chunk(27).DefaultIfEmpty([]).ToList();
            decimal sum = 0;
            for (int page = 0; page < pages.Count; page++)
            {
                if (page > 0) section.AddPageBreak();
                var table = section.AddTable();
                table.AddColumn();
                table.AddColumn(100, TextAlignment.Right);
                table.AddHeaderRow("Payment", "Amount");

                if (page > 0) Add("Brought forward", sum);
                foreach (var (text, amount) in pages[page])
                {
                    Add(text, amount);
                    sum += amount;
                }
                Add(page < pages.Count - 1 ? "Carried forward" : "Total", sum);
                // 30 rows of 21 points fit the 648 points between the margins of Letter paper.
                foreach (var row in table.Rows) row.Height = 21;

                void Add(string text, decimal amount) => table.AddRow(text, amount.ToString("N2", CultureInfo.GetCultureInfo("en-US")));
            }
            doc.Save(file);
            // Says so when a text needs more than its row.
            foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
        }
        #endregion
    }
}

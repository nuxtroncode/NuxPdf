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

            var table = section.AddTable();
            table.AddColumn();
            table.AddColumn(100, TextAlignment.Right);
            table.AddHeaderRow("Payment", "Amount");

            // Each has a second cell, which shows the sum of the rows above it.
            var carried = table.AddCarriedForwardRow("Carried forward");
            carried.AddCell().AddParagraph().AddCarriedValue();
            carried.TextStyle.Italic = true;
            var brought = table.AddBroughtForwardRow("Brought forward");
            brought.AddCell().AddParagraph().AddCarriedValue();
            brought.TextStyle.Italic = true;

            decimal sum = 0;
            foreach (var (text, amount) in payments)
            {
                sum += amount;
                var row = table.AddRow(text, Shown(amount));
                row.CarriedValues.Add(Shown(sum));
            }
            // The last payment is on the page of the total.
            if (payments.Count > 0) table.Rows[^1].KeepWithNext = true;
            table.AddRow("Total", Shown(sum)).TextStyle.Bold = true;
            doc.Save(file);
        }

        static string Shown(decimal amount) => amount.ToString("N2", CultureInfo.GetCultureInfo("en-US"));
        #endregion
    }

    public static void CarriedForwardOverSeveralColumns()
    {
        #region Sample: CarriedForwardOverSeveralColumns
        var culture = CultureInfo.GetCultureInfo("en-US");
        var doc = new Document { Title = "Journal" };
        var table = doc.AddSection().AddTable();
        table.AddColumn(70);
        table.AddColumn(60);
        table.AddColumn();
        table.AddColumn(90, TextAlignment.Right);
        table.AddHeaderRow("Date", "Number", "Text", "Amount");

        // The label is over the first three columns, and the sum is beneath the amounts.
        var carried = table.AddCarriedForwardRow();
        carried.AddCell("Carried forward", columnSpan: 3);
        carried.AddCell().AddParagraph().AddCarriedValue();
        var brought = table.AddBroughtForwardRow();
        brought.AddCell("Brought forward", columnSpan: 3);
        brought.AddCell().AddParagraph().AddCarriedValue();

        decimal sum = 0;
        for (int number = 1; number <= 60; number++)
        {
            sum += 12.50m;
            var row = table.AddRow("1 March", number.ToString(culture), "Entrance fee", "12.50");
            row.CarriedValues.Add(sum.ToString("N2", culture));
        }

        doc.Save("journal.pdf");
        #endregion
    }
}

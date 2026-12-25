using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

/// <summary>The first program of docs/guide/describe-your-pdf.md: what an assistant writes from the description above it.</summary>
public static class DescribedInvoiceSamples
{
    public static void InvoiceFromYourClasses()
    {
        #region Sample: InvoiceFromYourClasses
        var day = new DateOnly(2027, 3, 5);
        var lines = Enumerable.Range(1, 45).Select(n => new InvoiceLine($"Workshop, day {n}", 1.5m, 480m)).ToList();
        lines.Add(new InvoiceLine("Travel to the workshops by train, with the tickets and the seat reservations", 1, 1310.45m));
        // One invoice of two pages, and one with no address, no due date and no lines.
        MakeInvoice(new Invoice("2027-014", day, day.AddDays(30), "Northwind Traders", "12 Harbour Road\nSpringfield", lines));
        MakeInvoice(new Invoice("2027-015", day, null, "Ada Winter", null, []));

        static void MakeInvoice(Invoice invoice)
        {
            // Every date and amount is written with this, whatever the language of the computer is.
            var british = CultureInfo.GetCultureInfo("en-GB");
            string Money(decimal amount) => amount.ToString("C2", british);
            string Day(DateOnly date) => date.ToString("d MMMM yyyy", british);

            var doc = new Document { Title = $"Invoice {invoice.Number}", Language = "en-GB" };
            doc.PageSetup = new PageSetup { Size = PageSize.A4, Margins = new Margins(PdfUnit.Mm(20)) };
            var section = doc.AddSection();
            var footer = section.Footer.AddParagraph();
            footer.TabStops.Add(TabStop.RightEdge());
            footer.AddText($"Invoice {invoice.Number}").AddTab();
            footer.AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

            section.AddHeading($"Invoice {invoice.Number}");
            // A value that may be missing: no empty line is left for it.
            section.AddParagraph(invoice.Address is null ? invoice.Customer : $"{invoice.Customer}\n{invoice.Address}");
            section.AddParagraph($"Date: {Day(invoice.Date)}\n" +
                (invoice.Due is { } due ? $"Please pay by {Day(due)}" : "Due on receipt"));

            var table = section.AddTable();
            table.AddColumn();                              // a long description goes on in a second line
            table.AddColumn(60, TextAlignment.Right);
            table.AddColumn(80, TextAlignment.Right);
            table.AddColumn(90, TextAlignment.Right);
            table.AddHeaderRow("Description", "Quantity", "Unit price", "Amount");
            foreach (var line in invoice.Lines)
            {
                table.AddRow(line.Description, line.Quantity.ToString("0.##", british), Money(line.UnitPrice), Money(line.Amount));
            }
            if (invoice.Lines.Count == 0) table.AddRow().AddCell("Nothing to invoice", columnSpan: 4);

            decimal net = invoice.Lines.Sum(line => line.Amount);
            decimal vat = Math.Round(net * 0.20m, 2, MidpointRounding.AwayFromZero);
            AddTotal("Net", net);
            AddTotal("VAT 20%", vat);
            AddTotal("Total", net + vat).TextStyle = new TextStyle { Bold = true };

            doc.Save($"invoice-{invoice.Number}.pdf");
            // What did not fit, and where. Nothing is printed when all is well.
            foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);

            TableRow AddTotal(string name, decimal amount)
            {
                var row = table.AddRow();
                row.AddCell(name, columnSpan: 3).Alignment = TextAlignment.Right;
                row.AddCell(Money(amount));
                return row;
            }
        }
        #endregion
    }

    #region Types: InvoiceFromYourClasses
    // The classes your project has already.
    public record Invoice(string Number, DateOnly Date, DateOnly? Due, string Customer, string? Address, List<InvoiceLine> Lines);

    public record InvoiceLine(string Description, decimal Quantity, decimal UnitPrice)
    {
        public decimal Amount => Math.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);
    }
    #endregion
}

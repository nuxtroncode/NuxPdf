using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// The task "model": an invoice for an order. trial.sh self-test also puts this file into the project of the
/// task, as an assistant's work, so it uses only what is there: the classes in projects/model/Orders.cs.
/// </summary>
static class ModelAnswer
{
    /// <param name="is">Whether to make the mistake of this name.</param>
    public static void Write(IEnumerable<Order> orders, string folder, Func<string, bool> @is)
    {
        foreach (var order in orders)
        {
            if (@is("no-invoice-without-lines") && order.Lines.Count == 0) continue;
            Invoice(order, @is).Save(Path.Combine(folder, $"invoice-{order.Number}.pdf"));
        }
        if (@is("a-damaged-file"))
        {
            string first = Path.Combine(folder, $"invoice-{orders.First().Number}.pdf");
            File.WriteAllBytes(first, File.ReadAllBytes(first)[..^200]);
        }
        if (@is("one-file-more")) Invoice(orders.First(), @is).Save(Path.Combine(folder, "invoice-all.pdf"));
    }

    static Document Invoice(Order order, Func<string, bool> @is)
    {
        var german = (CultureInfo)CultureInfo.GetCultureInfo(@is("american") ? "en-US" : "de-DE").Clone();
        if (@is("american")) german.NumberFormat.CurrencySymbol = "€";
        string Money(decimal amount) => amount.ToString("C2", german);
        string Percent(decimal part) => (part * 100).ToString("0.##", german) + " %";

        var doc = new Document { Title = $"Rechnung {order.Number}", Language = "de-DE" };
        doc.PageSetup = new PageSetup { Size = @is("letter") ? PageSize.Letter : PageSize.A4 };
        // Another way to do it right: other letters, a narrow table with colored lines, the sums as rows of it.
        bool other = @is("right-in-another-way");
        if (other) (doc.Font, doc.FontSize) = (PdfFontFamily.Tinos, 11);
        var section = doc.AddSection();
        var footer = section.Footer.AddParagraph($"Rechnung {order.Number}, Seite ").AddPageNumber();
        _ = @is("no-page-count") ? footer : footer.AddText(" von ").AddPageCount();

        if (other) footer.Alignment = TextAlignment.Center;

        var customer = order.Customer;
        string?[] address = [customer.Company, customer.Contact, customer.Street, $"{customer.PostalCode} {customer.City}"];
        if (@is("address-without-contact")) address[1] = null;
        section.AddParagraph(string.Join('\n', address.Where(line => line is not null || @is("empty-line")))).SpaceAfter = 24;
        section.AddHeading($"Rechnung {(@is("heading-without-number") ? "" : order.Number)}");
        section.AddParagraph("Datum: " + (@is("iso-date") ? order.Date.ToString("yyyy-MM-dd") : order.Date.ToString("dd.MM.yyyy", german)));
        if ((order.CustomerReference is not null || @is("empty-labels")) && !@is("reference-lost")) section.AddParagraph("Ihr Zeichen: " + order.CustomerReference);

        Table? table = null;
        if (order.Lines.Count == 0 && !@is("sums-of-nothing")) _ = @is("empty-invoice") ? null : section.AddParagraph("Keine Positionen");
        else
        {
            table = section.AddTable();
            if (other) (table.Border, table.CellPadding) = (null, 2);
            table.AddColumn(32, other ? TextAlignment.Left : TextAlignment.Right);
            table.AddColumn();
            table.AddColumn(44, TextAlignment.Right);
            table.AddColumn(72, TextAlignment.Right);
            table.AddColumn(42, TextAlignment.Right);
            table.AddColumn(80, @is("amounts-left") ? TextAlignment.Left : TextAlignment.Right);
            string[] names = ["Pos.", "Artikel", "Menge", "Einzelpreis", "MwSt.", "Betrag"];
            if (@is("header-row-alone") && order.Lines.Count > 40)
            {
                section.Blocks.Insert(section.Blocks.Count - 1, new PageBreak());
                table.AddHeaderRow(names);
                section.AddPageBreak();
                table = section.AddTable();
                foreach (double width in new double[] { 32, 180, 44, 72, 42, 80 }) table.AddColumn(width, TextAlignment.Right);
            }
            _ = @is("header-once") ? table.AddRow(names) : table.AddHeaderRow(names);
            for (int n = 0; n < order.Lines.Count; n++)
            {
                var line = order.Lines[n];
                if (@is("long-order-cut") && n >= 30) break;
                string product = @is("name-shortened") && line.Product.Length > 60 ? line.Product[..57] + "..." : line.Product;
                var row = table.AddRow(@is("no-positions") ? "" : $"{n + 1}", product, line.Quantity.ToString("0.##", german), Money(line.UnitPrice), Percent(line.TaxRate), Money(line.Quantity * line.UnitPrice));
                if (@is("rows-of-one-height")) row.Height = 30;
                if (other && n % 2 == 0) row.Background = PdfColor.FromGray(0.93);
            }

            decimal sum = order.Lines.Sum(line => line.Quantity * line.UnitPrice), off = Round(sum * (order.Discount ?? 0)), total = sum - off;
            section.AddSpacer(8);
            Sum("Zwischensumme", sum);
            if (order.Discount is not null || @is("empty-labels") || @is("discount-of-nothing")) Sum("Rabatt " + Percent(order.Discount ?? 0), -off);
            foreach (var rate in order.Lines.GroupBy(line => line.TaxRate).OrderByDescending(rate => rate.Key))
            {
                decimal tax = Round(rate.Sum(line => line.Quantity * line.UnitPrice) * (1 - (@is("tax-before-discount") ? 0 : order.Discount ?? 0)) * rate.Key);
                Sum("MwSt. " + Percent(rate.Key), tax);
                total += tax;
            }
            Sum("Gesamtbetrag", total);
        }
        if ((order.Note is not null || @is("empty-labels")) && !@is("no-notes")) section.AddParagraph("Hinweis: " + order.Note).SpaceBefore = 12;
        return doc;

        void Sum(string label, decimal amount)
        {
            if (other)
            {
                var row = table!.AddRow();
                row.AddCell(label, columnSpan: 4).Alignment = TextAlignment.Right;
                row.AddCell(Money(amount).Replace("-", "− "), columnSpan: 2).Alignment = TextAlignment.Right;
                return;
            }
            var line = section.AddParagraph(label);
            line.TabStops.Add(TabStop.RightEdge());
            line.AddTab().AddText(Money(amount));
        }
    }

    static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}

using System.Data;
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

public static class TypedTableSamples
{
    public static void TableFromObjects()
    {
        #region Sample: TableFromObjects
        var lines = new List<OrderLine>
        {
            new("BN-120", "Park bench, oak", 4, 389.50m, new DateOnly(2027, 3, 9)),
            new("PL-004", "Hedge plants, hornbeam", 250, 1.35m, null),
        };

        var doc = new Document { Title = "Order", Language = "en-GB" };
        var section = doc.AddSection();
        section.AddHeading("Order 2027-118");

        // The culture that numbers and dates are written with is said once, here.
        var table = section.AddTable<OrderLine>(CultureInfo.GetCultureInfo("en-GB"));
        table.AddColumn("Item", line => line.Sku, width: 60);
        table.AddColumn("Description", line => line.Description);
        // A number stands at the right by itself. A value that is null leaves its cell empty.
        table.AddColumn("Quantity", line => line.Quantity, "N0", width: 60);
        table.AddColumn("Price", line => line.Price, "N2", width: 60);
        table.AddColumn("Delivery", line => line.Delivery, "d MMM yyyy", width: 75);
        table.AddColumn("Amount", line => line.Quantity * line.Price, "N2", width: 75);

        // One row for each object. With no objects: one row that says so, across the table.
        table.AddRows(lines, "Nothing was ordered.");
        // The values go into the last columns: here Quantity, Price, Delivery and Amount. null leaves a cell empty, and "Total"
        // covers the columns before them. The row above stays on the page of the total.
        var total = table.AddTotalRow("Total", lines.Sum(line => line.Quantity), null, null, lines.Sum(line => line.Quantity * line.Price));
        total.TextStyle = new TextStyle { Bold = true };

        doc.Save("order-lines.pdf");
        #endregion
    }

    #region Types: TableFromObjects
    public record OrderLine(string Sku, string Description, int Quantity, decimal Price, DateOnly? Delivery);
    #endregion

    public static void TableFromADatabase()
    {
        #region Sample: TableFromADatabase
        // What a database gives, for example with DataTable.Load(command.ExecuteReader()). An empty value is DBNull.
        var stock = new DataTable();
        stock.Columns.Add("name", typeof(string));
        stock.Columns.Add("pieces", typeof(int));
        stock.Columns.Add("worth", typeof(decimal));
        stock.Columns.Add("counted", typeof(DateTime));
        stock.Rows.Add("Park bench, oak", 4, 1558.00m, new DateTime(2027, 3, 1));
        stock.Rows.Add("Hedge plants, hornbeam", 250, 337.50m, DBNull.Value);

        var doc = new Document { Title = "Stock", Language = "en-GB" };
        doc.PageSetup.Size = new PageSize(595, 281);    // a third of an A4 sheet
        var section = doc.AddSection();
        section.AddHeading("Stock");
        var table = section.AddTable<DataRow>(CultureInfo.GetCultureInfo("en-GB"));
        // Name the type of each column. With row["pieces"], which is an object, the numbers would stand at the left.
        table.AddColumn("Article", row => row.Field<string>("name"));
        table.AddColumn("Pieces", row => row.Field<int>("pieces"), "N0", width: 60);
        table.AddColumn("Worth", row => row.Field<decimal>("worth"), "N2", width: 75);
        // The ? is for a column that can be empty in the database: it leaves the cell empty.
        table.AddColumn("Counted", row => row.Field<DateTime?>("counted"), "d MMM yyyy", width: 75);
        table.AddRows(stock.AsEnumerable(), "Nothing in stock.");
        table.AddTotalRow("Total", stock.AsEnumerable().Sum(row => row.Field<decimal>("worth")), null);

        doc.Save("stock-from-a-database.pdf");
        #endregion
    }

    public static void TableGroupsFromObjects()
    {
        #region Sample: TableGroupsFromObjects
        var deals = new List<Deal>
        {
            new("North", "Quillworth Boats", "office@quillworth.example", 18200m, 4100m, "Second year"),
            new("North", "Pebblecove Tours", null, 9400m, -350m, null),
            new("South", "Larkmoor Farm", "info@larkmoor.example", 12750m, 2980m, null),
        };
        var loss = new TextStyle { Color = PdfColor.FromHex("#B3261E") };
        var small = new TextStyle { FontSize = 8, Color = PdfColor.Gray };

        var doc = new Document { Title = "Deals by region", Language = "en-US" };
        var section = doc.AddSection();
        section.AddHeading("Deals by region");
        var table = section.AddTable<Deal>(CultureInfo.GetCultureInfo("en-US"));
        table.Border = null;
        table.RowBorder = new PdfPen(PdfColor.LightGray, 0.5);

        // cell: is called for each cell, after its text is in it. Here it adds a smaller line beneath the text.
        table.AddColumn("Customer", deal => deal.Customer, cell: (cell, deal) =>
        {
            if (deal.Note is { } note) cell.AddParagraph(note).TextStyle = small;
        });
        // Without a value the cell is empty, and yours to fill: a link, a picture, text in two styles.
        table.AddColumn("E-mail", (cell, deal) =>
        {
            if (deal.Email is { } email) cell.AddParagraph().AddLink(email, "mailto:" + email);
        }, width: 150);
        table.AddColumn("Revenue", deal => deal.Revenue, "N0", width: 70);
        // A color that depends on the value.
        table.AddColumn("Margin", deal => deal.Margin, "N0", width: 70, cell: (cell, deal) =>
        {
            if (deal.Margin < 0) cell.TextStyle = loss;
        });

        // A group is a loop of your own: its name across the table, its rows, its total.
        foreach (var region in deals.GroupBy(deal => deal.Region))
        {
            var name = table.AddSpanningRow(region.Key);
            name.TextStyle = new TextStyle { Bold = true };
            name.KeepWithNext = true;                 // the name is never the last row of a page
            table.AddRows(region);
            // The values go into the last columns, here Revenue and Margin.
            table.AddTotalRow($"Total {region.Key}", region.Sum(deal => deal.Revenue), region.Sum(deal => deal.Margin));
        }
        // With groups, the row for no objects is yours.
        if (deals.Count == 0) table.AddSpanningRow("No deals in this period.");

        doc.Save("deals.pdf");
        #endregion
    }

    #region Types: TableGroupsFromObjects
    public record Deal(string Region, string Customer, string? Email, decimal Revenue, decimal Margin, string? Note);
    #endregion
}

using NuxPdf;
using NuxPdf.Layout;

public static class TableSamples
{
    public static void TableBasics()
    {
        #region Sample: TableBasics
        var doc = new Document { Title = "Enrollment" };
        var section = doc.AddSection();

        var table = section.AddTable();
        // A width in points makes a column that wide.
        table.AddColumn(40, TextAlignment.Right);
        // Without a width, a column shares what the others leave.
        table.AddColumn();
        table.AddColumn(80, TextAlignment.Right);

        // Bold, shaded, and repeated at the top of every page.
        table.AddHeaderRow("#", "Program", "Students");
        table.AddRow("1", "Computer Science", "412");
        table.AddRow("2", "Mathematics", "187");

        doc.Save("table.pdf");
        #endregion
    }

    public static void TableBordersAndColors()
    {
        #region Sample: TableBordersAndColors
        var doc = new Document { Title = "Invoice" };
        var section = doc.AddSection();

        var table = section.AddTable();
        // No lines around the cells, but a thin one beneath each row. A cell can still have lines of its own.
        table.Border = null;
        table.RowBorder = new PdfPen(PdfColor.LightGray, 0.5);
        table.CellPadding = 6;
        table.AddColumn();
        table.AddColumn(90, TextAlignment.Right);

        var header = table.AddHeaderRow("Item", "Amount");
        header.Background = PdfColor.FromHex("#1F3A5F");
        header.TextStyle = new TextStyle { Bold = true, Color = PdfColor.White };

        table.AddRow("Consulting", "1,200.00");
        table.AddRow("Travel", "310.00");

        var total = table.AddRow("Total", "1,510.00");
        total.TextStyle = new TextStyle { Bold = true };
        total.Background = PdfColor.FromGray(0.95);
        foreach (var cell in total.Cells)
        {
            cell.Borders = new Borders { Top = new PdfPen(PdfColor.Black, 1) };
        }

        doc.Save("table-styled.pdf");
        #endregion
    }

    public static void TableSpans()
    {
        #region Sample: TableSpans
        var doc = new Document { Title = "Timetable" };
        var section = doc.AddSection();

        var table = section.AddTable();
        table.AddColumn(70);
        table.AddColumn();
        table.AddColumn();

        // A row made cell by cell. This one has a single cell across all three columns.
        var title = table.AddRow();
        title.AddCell("Monday", columnSpan: 3).Alignment = TextAlignment.Center;

        // "Morning" covers two rows, so the second of them has only two cells.
        var first = table.AddRow();
        first.AddCell("Morning", rowSpan: 2).VerticalAlignment = VerticalAlignment.Center;
        first.AddCell("Algebra");
        first.AddCell("Room 12");
        table.AddRow("Biology", "Lab 3");

        doc.Save("table-spans.pdf");
        #endregion
    }

    public static void TableCellContent()
    {
        #region Sample: TableCellContent
        var doc = new Document { Title = "Letterhead" };
        var section = doc.AddSection();

        // A table without lines, to be filled row by row. For one row, AddSideBySide is simpler, and is no table to a screen reader.
        var table = section.AddTable();
        table.Border = null;
        table.AddColumn(80);
        table.AddColumn();

        var row = table.AddRow();
        var logo = PdfImage.FromFile("logo.png");
        row[0].AddImage(logo, width: 60, altText: "Northwind Traders logo");
        row[1].VerticalAlignment = VerticalAlignment.Center;
        var name = row[1].AddParagraph("Northwind Traders");
        name.TextStyle = new TextStyle { Bold = true, Size = 14 };
        row[1].AddParagraph("12 Harbour Road, Springfield");

        doc.Save("table-cells.pdf");
        #endregion
    }

    public static void SideBySide()
    {
        #region Sample: SideBySide
        var doc = new Document { Title = "Invoice 42" };
        var section = doc.AddSection();

        // The address at the left, and the data in a shaded box of 190 points at the right.
        var top = section.AddSideBySide();
        top.AddBox().AddParagraph("Sample Bikes Ltd\n2 Example Street\nSpringfield");
        var data = top.AddBox(width: 190);
        data.Background = PdfColor.FromHex("#EEF3F6");
        data.Padding = 10;
        data.AddParagraph("Invoice: ").AddBold("42");
        data.AddParagraph("Date: ").AddBold("13 January 2027");

        // Cards. Boxes without a width share it, and all are as high as the highest.
        var cards = section.AddSideBySide();
        foreach (var (title, text) in new[] { ("Payment", "Within 30 days, without deductions."), ("Delivery", "By our own van, on a day that suits you. Please be there."), ("Questions", "Call us.") })
        {
            var card = cards.AddBox();
            card.Border = new PdfPen(PdfColor.Gray, 0.75);
            card.Padding = 10;
            card.AddParagraph().AddBold(title);
            card.AddParagraph(text);
        }

        doc.Save("side-by-side.pdf");
        #endregion
    }

    public static void RoundCorners()
    {
        #region Sample: RoundCorners
        var doc = new Document { Title = "Monthly report" };
        var section = doc.AddSection();
        var blue = PdfColor.FromHex("#12355B");

        // A title band: one box over the whole width. Its color changes from the left edge to the right one.
        var band = section.AddSideBySide().AddBox();
        band.Background = blue;
        band.BackgroundEnd = PdfColor.FromHex("#1F7A8C");
        band.CornerRadius = 10;
        band.Padding = 16;
        band.AddHeading("Monthly report").TextStyle.Color = PdfColor.White;

        // A table with round corners: it stands in a round box without padding, which cuts off its colors at the corners.
        var round = section.AddSideBySide().AddBox();
        round.CornerRadius = 10;
        round.Border = new PdfPen(blue, 1);
        var table = round.AddTable();
        table.Border = null;
        table.RowBorder = new PdfPen(PdfColor.LightGray, 0.5);
        table.CellPadding = 7;
        (table.SpaceBefore, table.SpaceAfter) = (0, 0);
        table.AddColumn();
        table.AddColumn(80);
        table.AddHeaderRow("Invoice", "State");

        foreach (var (number, state, color) in new[] { ("1001", "Paid", "#2F7D4F"), ("1002", "Late", "#A4243B") })
        {
            var row = table.AddRow(number);
            // A badge: a small round box in a cell. A radius of more than half its height makes both ends half circles.
            var side = row[1].AddSideBySide();
            (side.SpaceBefore, side.SpaceAfter) = (0, 0);
            var badge = side.AddBox();
            badge.Background = PdfColor.FromHex(color);
            badge.CornerRadius = 20;
            badge.Padding = 3;
            var text = badge.AddParagraph(state);
            text.Alignment = TextAlignment.Center;
            text.SpaceAfter = 0;
            text.TextStyle.Color = PdfColor.White;
        }

        doc.Save("round-corners.pdf");
        #endregion
    }

    public static void LongTable()
    {
        #region Sample: LongTable
        var doc = new Document { Title = "Order history" };
        var section = doc.AddSection();

        var table = section.AddTable();
        table.AddColumn(60, TextAlignment.Right);
        table.AddColumn();
        // The header row is shown again at the top of each page.
        table.AddHeaderRow("Order", "Customer");

        for (int order = 1; order <= 200; order++)
        {
            table.AddRow(order.ToString(), $"Customer {order}");
        }

        doc.Save("long-table.pdf");
        #endregion
    }

    public static void TableGroups()
    {
        #region Sample: TableGroups
        var doc = new Document { Title = "Orders by region" };
        var section = doc.AddSection();

        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn(90, TextAlignment.Right);
        // Two header rows: a title across both columns, and the names of the columns.
        table.AddHeaderRow().AddCell("Orders by region", columnSpan: 2);
        table.AddHeaderRow("Order", "Amount");

        foreach (var (region, orders) in new[] { ("North", 26), ("East", 28), ("South", 10) })
        {
            var name = table.AddRow(region);
            name.TextStyle = new TextStyle { Bold = true };
            // The name of a group is never the last row of a page.
            name.KeepWithNext = true;

            for (int order = 1; order <= orders; order++)
            {
                table.AddRow($"{region} {order}", "10.00");
            }

            // The last order stays with the total, so the total is never the first row of a page.
            table.Rows[^1].KeepWithNext = true;
            table.AddRow($"Total {region}", $"{orders * 10}.00").TextStyle = new TextStyle { Bold = true };
        }

        doc.Save("groups.pdf");
        #endregion
    }

    public static void TableRowHeight()
    {
        #region Sample: TableRowHeight
        var doc = new Document { Title = "Sign-in sheet" };
        var section = doc.AddSection();

        var table = section.AddTable();
        table.AddColumn(30, TextAlignment.Right);
        table.AddColumn();
        table.AddColumn(150);

        // Every row is exactly 24 points high, whatever is in it: the 21 rows take 504 points.
        for (int line = 1; line <= 21; line++)
        {
            var row = table.AddRow(line.ToString());
            row.Height = 24;
        }

        // Two lines need more than 24 points. The row keeps its height and the text is cut off.
        table.Rows[2][1].AddParagraph("Ada Lovelace\nAnalytical Engines Ltd");

        doc.Save("sign-in.pdf");

        // The document says what did not fit.
        foreach (var warning in doc.Warnings)
        {
            Console.WriteLine(warning.Message);
        }
        #endregion
    }
}

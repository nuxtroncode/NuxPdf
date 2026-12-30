using NuxPdf;
using NuxPdf.Layout;

public static class TableSamples
{
    public static void TableBasics()
    {
        #region Sample: TableBasics
        var doc = new Document { Title = "Enrollment" };
        var section = doc.AddSection();
        section.AddHeading("Enrollment, autumn 2027");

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
        table.AddRow("3", "Mechanical Engineering", "356");
        table.AddRow("4", "Biology", "274");
        table.AddRow("5", "Economics", "318");
        table.AddRow("6", "Music", "64");

        doc.Save("table.pdf");
        #endregion
    }

    public static void TableBordersAndColors()
    {
        #region Sample: TableBordersAndColors
        var doc = new Document { Title = "Invoice" };
        var section = doc.AddSection();
        section.AddHeading("Invoice 2027-031");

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

        table.AddRow("Consulting, two days", "1,200.00");
        table.AddRow("Travel", "310.00");
        table.AddRow("Printed handbooks, 12 copies", "174.00");
        table.AddRow("Follow-up call", "90.00");

        var total = table.AddRow("Total", "1,774.00");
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
        section.AddHeading("Timetable, class 7B");

        var table = section.AddTable();
        table.CellPadding = 6;
        table.AddColumn(70);
        for (int day = 1; day <= 3; day++) table.AddColumn();

        // A row made cell by cell. This one has a single cell across all four columns.
        var title = table.AddHeaderRow();
        title.AddCell("Week of 11 January 2027", columnSpan: 4).Alignment = TextAlignment.Center;
        table.AddHeaderRow("", "Monday", "Tuesday", "Wednesday");

        // "Morning" covers two rows, so the second of them has only three cells.
        var first = table.AddRow();
        first.AddCell("Morning", rowSpan: 2).VerticalAlignment = VerticalAlignment.Center;
        first.AddCell("Algebra, room 12");
        first.AddCell("English, room 4");
        first.AddCell("History, room 7");
        table.AddRow("Biology, lab 3", "Algebra, room 12", "Music, hall");

        var afternoon = table.AddRow("Afternoon", "Sport, gym");
        afternoon.AddCell("Project days in the workshop", columnSpan: 2).Background = PdfColor.FromHex("#E8F1E4");

        doc.Save("table-spans.pdf");
        #endregion
    }

    public static void TableCellContent()
    {
        #region Sample: TableCellContent
        var doc = new Document { Title = "Trips" };
        var section = doc.AddSection();
        section.AddHeading("Trips from the harbour");

        var table = section.AddTable();
        table.CellPadding = 8;
        table.AddColumn(150);
        table.AddColumn();
        table.AddColumn(140);
        table.AddHeaderRow("Trip", "What you will see", "Prices");

        var row = table.AddRow();
        // A picture with a line of text beneath it.
        row[0].AddImage(PdfImage.FromFile("photo.jpg"), width: 134, altText: "The harbour at sunrise");
        row[0].AddParagraph("Two hours, from 6:30");
        // Several paragraphs, and a list.
        row[1].AddParagraph().AddBold("Sunrise on the water");
        row[1].AddParagraph("We leave in the dark and are out in the bay when the sun comes up.");
        foreach (string sight in new[] { "the old lighthouse", "seals on the sandbank" }) row[1].AddBullet(sight);
        // A table in the cell.
        var prices = row[2].AddTable();
        prices.AddRow("Adults", "24.00");
        prices.AddRow("Children", "12.00");
        prices.AddRow("Families", "60.00");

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
        string[] customers = ["Fairhaven Boats", "Hillside Farm", "Tidewater Tours", "Mill Lane Bakery", "Old Town Books"];

        var doc = new Document { Title = "Order history" };
        var section = doc.AddSection();
        section.AddHeading("Order history");

        var table = section.AddTable();
        table.AddColumn(60, TextAlignment.Right);
        table.AddColumn();
        table.AddColumn(90, TextAlignment.Right);
        // The header row is shown again at the top of each page.
        table.AddHeaderRow("Order", "Customer", "Amount");

        for (int order = 1; order <= 200; order++)
        {
            table.AddRow(order.ToString(), customers[order * 7 % 5], $"{40 + order * 37 % 460}.00");
        }

        doc.Save("long-table.pdf");
        #endregion
    }

    public static void TableGroups()
    {
        #region Sample: TableGroups
        string[] customers = ["Fairhaven Boats", "Hillside Farm", "Tidewater Tours", "Mill Lane Bakery", "Old Town Books"];

        var doc = new Document { Title = "Orders by region" };
        var section = doc.AddSection();

        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn(90, TextAlignment.Right);
        // Two header rows: a title across both columns, and the names of the columns.
        table.AddHeaderRow().AddCell("Orders by region", columnSpan: 2);
        table.AddHeaderRow("Customer", "Amount");

        foreach (var (region, orders) in new[] { ("North", 26), ("East", 28), ("South", 10) })
        {
            var name = table.AddRow(region);
            name.TextStyle = new TextStyle { Bold = true };
            // The name of a group is never the last row of a page.
            name.KeepWithNext = true;

            int sum = 0;
            for (int order = 1; order <= orders; order++)
            {
                int amount = 40 + order * 37 % 460;
                sum += amount;
                table.AddRow(customers[order * 7 % 5], $"{amount}.00");
            }

            // The last order stays with the total, so the total is never the first row of a page.
            table.Rows[^1].KeepWithNext = true;
            table.AddRow($"Total {region}", $"{sum}.00").TextStyle = new TextStyle { Bold = true };
        }

        doc.Save("groups.pdf");
        #endregion
    }

    public static void TableRowHeight()
    {
        #region Sample: TableRowHeight
        var doc = new Document { Title = "Sign-in sheet" };
        var section = doc.AddSection();
        section.AddHeading("Visitors, 12 March 2027");

        var table = section.AddTable();
        table.AddColumn(30, TextAlignment.Right);
        table.AddColumn();
        table.AddColumn(150);
        table.AddHeaderRow("", "Name", "Signature");

        // Every row is exactly 24 points high, whatever is in it: the 21 rows take 504 points.
        string[] expected = ["Rosa Winter", "Ben Okafor", "Eva Lindgren\nFriends of the Old Lighthouse", "Jules Fairhaven"];
        for (int line = 1; line <= 21; line++)
        {
            var row = table.AddRow(line.ToString(), line <= expected.Length ? expected[line - 1] : "");
            row.Height = 24;
        }

        // Eva Lindgren's two lines need more than 24 points. The row keeps its height and the text is cut off.
        section.AddParagraph("The second line of row 3 is cut off, because every row keeps its height.");

        doc.Save("sign-in.pdf");

        // The document says what did not fit.
        foreach (var warning in doc.Warnings)
        {
            Console.WriteLine(warning.Message);
        }
        #endregion
    }
}

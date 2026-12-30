using NuxPdf;
using NuxPdf.Layout;

public static class LabelSamples
{
    public static void ACertificate()
    {
        #region Sample: ACertificate
        var blue = PdfColor.FromHex("#1F4E79");
        var doc = new Document { Title = "Certificates", Language = "en-US" };
        doc.PageSetup = new PageSetup { Size = PageSize.A4, Landscape = true, Margins = new Margins(PdfUnit.Mm(20)) };
        // The room between the margins. The page is landscape, so it is as wide as A4 is high.
        double width = PageSize.A4.Height - PdfUnit.Mm(40), height = PageSize.A4.Width - PdfUnit.Mm(40);

        foreach (string name in new[] { "Ada Winter", "Dr. Maximiliane Featherstonehaugh-Winterbottom" })
        {
            // A table of one cell that fills the page, with what it holds in its middle.
            var table = doc.AddSection().AddTable();
            table.Border = new PdfPen(blue, 4);    // the frame
            table.TextStyle = new TextStyle { FontSize = 16 };
            table.CellPadding = 0;
            table.AddColumn();
            var row = table.AddRow();
            row.Height = height;
            var cell = row[0];
            cell.Alignment = TextAlignment.Center;
            cell.VerticalAlignment = VerticalAlignment.Center;

            // On one line whatever its length: 60 points, or less for a name that would be too wide.
            double at60 = new PdfFont(PdfFontFamily.Arimo.Bold, 60).MeasureWidth(name);
            double size = Math.Min(60, 60 * 0.95 * width / at60);

            cell.AddParagraph("This certifies that");
            cell.AddParagraph(name).TextStyle = new TextStyle { Bold = true, FontSize = size, Color = blue };
            cell.AddParagraph("took part in the course Safety on the Water on 12 June 2027.");

            // A line to sign on, and who signs.
            cell.AddParagraph("______________________________").SpaceBefore = 70;
            cell.AddParagraph("Eva Lindgren, head of the harbour school");
        }

        doc.Save("attendance.pdf");
        #endregion
    }

    public static void LabelSheet()
    {
        #region Sample: LabelSheet
        // A Letter sheet of 30 labels: three across and ten down,
        // each 2 5/8 inches wide and 1 inch high.
        string[] first = ["Ada", "Ben", "Eva", "Jon", "Rosa"], last = ["Birch", "Example", "Hill", "Lindgren", "Okafor", "Winter"];
        var recipients = Enumerable.Range(0, 30).Select(n => $"{first[n % 5]} {last[n / 5]}").ToList();

        // Without this it would be a sheet with nothing on it.
        if (recipients.Count == 0)
        {
            Console.WriteLine("There is nobody to print labels for.");
            return;
        }

        var doc = new Document { Title = "Mailing labels" };
        // Ask the viewer to print at exact size.
        doc.PrintScaling = false;
        doc.PageSetup = new PageSetup
        {
            Size = PageSize.Letter,
            // The edges of the sheet: top, right, bottom, left.
            Margins = new Margins(
                PdfUnit.Inch(0.5), PdfUnit.Inch(0.1875), PdfUnit.Inch(0.5), PdfUnit.Inch(0.1875)),
        };

        var table = doc.AddSection().AddTable();
        table.Border = null;
        // From the edges of a label to its text.
        table.CellPadding = PdfUnit.Inch(0.125);
        for (int label = 0; label < 3; label++)
        {
            // A narrow column for the gap between two labels, then the label.
            if (label > 0) table.AddColumn(PdfUnit.Inch(0.125));
            table.AddColumn(PdfUnit.Inch(2.625));
        }

        for (int i = 0; i < recipients.Count; i += 3)
        {
            var row = table.AddRow();
            row.Height = PdfUnit.Inch(1);
            for (int label = 0; label < 3 && i + label < recipients.Count; label++)
            {
                // Every other column is a gap.
                var cell = row[label * 2];
                cell.VerticalAlignment = VerticalAlignment.Center;

                var name = cell.AddParagraph(recipients[i + label]);
                name.TextStyle = new TextStyle { Bold = true };
                // An exact line height, so nothing drifts down the sheet.
                name.LineHeight = 14;
                name.SpaceAfter = 0;

                var address = cell.AddParagraph("100 Example Street\nSpringfield, PA 16000");
                address.TextStyle = new TextStyle { FontSize = 10 };
                address.LineHeight = 12;
                address.SpaceAfter = 0;
            }
        }

        doc.Save("labels.pdf");
        #endregion
    }

    public static void BoxesAtFixedPositions()
    {
        #region Sample: BoxesAtFixedPositions
        var doc = new Document { Title = "Registration form" };
        var section = doc.AddSection();

        // In the top right corner of the paper: measured from the edges of the
        // page, wherever the margins are.
        var office = section.AddTextFrame(left: 426, top: 18, width: 150);
        office.HorizontalReference = FrameReference.Page;
        office.VerticalReference = FrameReference.Page;
        office.Border = new PdfPen(PdfColor.Gray, 0.75);
        office.Background = PdfColor.FromGray(0.95);
        office.Padding = 6;
        office.TextStyle = new TextStyle { FontSize = 9 };
        office.AddParagraph("Office use only").TextStyle = new TextStyle { Bold = true };
        office.AddParagraph("Received: ________");

        // A frame takes no room in the text, so the heading still starts at the
        // top margin.
        section.AddHeading("Registration");
        section.AddParagraph("Fill in this form and return it by 1 March.");
        foreach (string what in new[] { "Name", "Street", "Town", "Telephone", "Boat" }) section.AddParagraph($"{what}: ______________________________");

        // Measured from the margins, which is the default: 6 inches beneath the
        // top margin.
        var signature = section.AddTextFrame(left: 0, top: PdfUnit.Inch(6), width: 260);
        signature.AddParagraph("Signature: ______________________");
        signature.AddParagraph("Date: ____________");

        doc.Save("frames.pdf");
        #endregion
    }
}

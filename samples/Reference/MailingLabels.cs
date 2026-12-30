using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// Reference document 1: sheets of mailing labels on US Letter paper. Two
/// labels across and five down, each 4 inches wide and 2 inches high. That
/// is the common stock of ten labels to a sheet: half an inch above the
/// first row, 0.156 inch at each side and 0.188 inch between the columns.
/// </summary>
public static class MailingLabels
{
    /// <summary>Thirty invented addresses, which is three sheets.</summary>
    public static List<string[]> Addresses()
    {
        string[] first =
        {
            "Alex", "Bailey", "Casey", "Dana", "Ellis", "Jules",
        };
        string[] last =
        {
            "Ashgrove", "Brookvale", "Coldwater", "Dunmore", "Eastlake",
        };

        var addresses = new List<string[]>();
        for (int i = 0; i < 30; i++)
        {
            var lines = new List<string> { $"{first[i % 6]} {last[i % 5]}" };
            // Some addresses have an organisation, some a suite, some both:
            // three to five lines.
            if (i % 3 == 0) lines.Add("Example Valley Residents' Association");
            lines.Add($"{100 + 7 * i} Example Street");
            if (i % 4 == 1) lines.Add($"Suite {i + 1}");
            lines.Add("Springfield, PA 16000");
            addresses.Add(lines.ToArray());
        }

        // One address that is too long for its label: the third label of the
        // second sheet.
        addresses[12] = new[]
        {
            "Dr. Casey Coldwater-Kingsbridge, Honorary Secretary",
            "Example Valley Residents' Association, Standing Committee on " +
                "Footpaths, Hedgerows, Allotments and Public Benches",
            "Room 12, The Old Reading Room",
            "1200 Example Street",
            "Springfield, PA 16000",
        };
        return addresses;
    }

    public static Document Build()
    {
        var doc = new Document { Title = "Mailing labels", Language = "en-US" };
        // A viewer that scales the page to fit the printer moves every label,
        // so ask it to print at exact size.
        doc.PrintScaling = false;
        doc.PageSetup = new PageSetup
        {
            Size = PageSize.Letter,
            // The edges of the sheet: top, right, bottom, left.
            Margins = new Margins(
                PdfUnit.Inch(0.5), PdfUnit.Inch(0.156),
                PdfUnit.Inch(0.5), PdfUnit.Inch(0.156)),
        };

        // A table without lines makes the grid: a column for each label and
        // one for the gap between them.
        var table = doc.AddSection().AddTable();
        table.Border = null;
        table.SpaceBefore = 0;
        // A quarter of an inch between the edge of a label and its text.
        table.CellPadding = PdfUnit.Inch(0.25);
        table.AddColumn(PdfUnit.Inch(4));
        table.AddColumn(PdfUnit.Inch(0.188));
        table.AddColumn(PdfUnit.Inch(4));

        var addresses = Addresses();
        for (int i = 0; i < addresses.Count; i += 2)
        {
            var row = table.AddRow();
            // An exact height. Text that is too tall for a label is cut off
            // at the edge of the label, and the labels beneath stay where
            // they are. doc.Warnings then says which row it was.
            row.Height = PdfUnit.Inch(2);

            for (int label = 0; label < 2; label++)
            {
                // The last sheet may have a label left over.
                if (i + label == addresses.Count) break;
                // The column between the two labels is the gap.
                var cell = row[label * 2];
                string[] lines = addresses[i + label];

                var name = cell.AddParagraph(lines[0]);
                name.TextStyle = new TextStyle { Bold = true, FontSize = 14 };
                // An exact line height, so nothing drifts down the sheet.
                name.LineHeight = 18;
                name.SpaceAfter = 0;

                var rest = cell.AddParagraph(string.Join("\n", lines.Skip(1)));
                rest.TextStyle = new TextStyle { FontSize = 12 };
                rest.LineHeight = 16;
                rest.SpaceAfter = 0;
            }
        }

        return doc;
    }
}

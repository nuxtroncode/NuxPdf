using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// Reference document 3: one page that 24 people sign through an electronic
/// signing service. The service is told where each signature and each date
/// goes by an anchor string in the text of the page: /sig1/ to /sig24/ and
/// /date1/ to /date24/. The anchors are white and 7 points high, so a
/// person does not see them.
/// </summary>
public static class SignaturePage
{
    /// <summary>The 24 invented signers: a name and a role each.</summary>
    public static List<(string Name, string Role)> Signers()
    {
        string[] first =
        {
            "Alex", "Bailey", "Casey", "Dana", "Ellis", "Jules",
        };
        string[] last = { "Fairhaven", "Greenhill", "Highmoor", "Ironwood" };
        string[] roles = { "Chair", "Treasurer", "Secretary", "Member" };

        var signers = new List<(string, string)>();
        for (int i = 0; i < 24; i++)
        {
            string name = $"{first[i % 6]} {last[i / 6]}";
            signers.Add((name, roles[Math.Min(i, 3)]));
        }
        return signers;
    }

    public static Document Build()
    {
        var doc = new Document
        {
            Title = "Signature page",
            Language = "en-US",
        };
        doc.PageSetup = new PageSetup
        {
            Size = PageSize.Letter,
            Margins = new Margins(PdfUnit.Inch(0.75)),
        };
        var section = doc.AddSection();

        section.AddHeading("Signature page");
        var intro = section.AddParagraph(
            "The members of the committee of the Example Valley Residents' " +
            "Association confirm the minutes of the meeting of 12 March 2027.");
        intro.TextStyle = new TextStyle { FontSize = 10 };

        // What the signing service looks for. A person does not see it.
        var anchor = new TextStyle { FontSize = 7, Color = PdfColor.White };
        var small = new TextStyle { FontSize = 8, Color = PdfColor.DarkGray };

        // Two signers side by side: a table without lines, two columns.
        var table = section.AddTable();
        table.Border = null;
        table.CellPadding = 6;
        table.AddColumn();
        table.AddColumn();

        var signers = Signers();
        for (int i = 0; i < signers.Count; i += 2)
        {
            var row = table.AddRow();
            // Room to sign in. The row is taller only if its text needs it.
            row.MinHeight = 50;

            for (int column = 0; column < 2; column++)
            {
                int number = i + column + 1;
                var cell = row[column];
                // The text is at the bottom, the room to sign is above it.
                cell.VerticalAlignment = VerticalAlignment.Bottom;

                // The rule to sign on is the bottom line of the paragraph
                // that holds the two anchors: the signature starts at the
                // left end of the rule and the date 150 points along it.
                var rule = cell.AddParagraph();
                rule.Borders = new Borders
                {
                    Bottom = new PdfPen(PdfColor.Black, 0.75),
                };
                rule.Padding = 1;
                rule.TabStops.Add(new TabStop(150));
                rule.AddText($"/sig{number}/", anchor).AddTab();
                rule.AddText($"/date{number}/", anchor);
                rule.SpaceAfter = 2;
                // The three lines of a signer are never on two pages.
                rule.KeepWithNext = true;

                var name = cell.AddParagraph();
                name.TextStyle = new TextStyle { FontSize = 9 };
                name.TabStops.Add(new TabStop(150));
                name.AddBold(signers[number - 1].Name).AddTab().AddText("Date");
                name.SpaceAfter = 0;
                name.KeepWithNext = true;

                var role = cell.AddParagraph(signers[number - 1].Role);
                role.TextStyle = small;
                role.SpaceAfter = 0;
            }
        }

        return doc;
    }
}

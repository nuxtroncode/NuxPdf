using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// Reference document 2: a report. A logo beside the title, a table of 120
/// people that runs over several pages with its header row at the top of
/// each, a second part that starts on a page of its own, and a footer with
/// "Page N of M" on every page.
/// </summary>
public static class DirectoryReport
{
    public static readonly string[] Departments =
    {
        "Finance", "Grounds", "Library", "Membership", "Events",
    };

    /// <summary>The 120 invented people of the directory.</summary>
    public static List<(string Name, string Department, int Extension,
        bool TeamLead, bool OnLeave)> People()
    {
        string[] first =
        {
            "Alex", "Bailey", "Casey", "Dana", "Ellis", "Frankie",
            "Gray", "Harley", "Indigo", "Jules", "Kit", "Lane",
        };
        string[] last =
        {
            "Ashgrove", "Brookvale", "Coldwater", "Dunmore", "Eastlake",
            "Fairhaven", "Greenhill", "Highmoor", "Ironwood", "Kingsbridge",
        };

        var people = new List<(string, string, int, bool, bool)>();
        for (int i = 0; i < 120; i++)
        {
            string name = $"{last[i / 12]}, {first[i % 12]}";
            // The first person listed for a department leads its team.
            people.Add((name, Departments[i % 5], 2000 + 7 * i, i < 5,
                i % 17 == 16));
        }
        return people;
    }

    /// <param name="logoFile">The path of the logo, a PNG or JPEG file.</param>
    public static Document Build(string logoFile)
    {
        var doc = new Document
        {
            Title = "Staff directory",
            Author = "Example Valley Residents' Association",
            Language = "en-US",
        };
        var section = doc.AddSection();

        // "Staff directory" at the left and "Page 2 of 5" at the right
        // margin, on every page.
        var footer = section.Footer.AddParagraph();
        footer.TextStyle = new TextStyle { FontSize = 9, Color = PdfColor.DarkGray };
        footer.TabStops.Add(TabStop.RightEdge());
        footer.AddText("Staff directory").AddTab();
        footer.AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

        // The logo beside the title: a table without lines.
        var top = section.AddTable();
        top.Border = null;
        top.CellPadding = 0;
        top.AddColumn(84);
        top.AddColumn();
        var banner = top.AddRow();
        banner[0].AddImage(PdfImage.FromFile(logoFile), width: 72,
            altText: "Logo of the Example Valley Residents' Association");
        banner[1].VerticalAlignment = VerticalAlignment.Center;
        banner[1].AddHeading("Staff directory").SpaceAfter = 0;
        var owner = banner[1].AddParagraph(
            "Example Valley Residents' Association, spring 2027");
        owner.TextStyle = new TextStyle { Color = PdfColor.DarkGray };

        section.AddHeading("People", level: 2);

        var navy = PdfColor.FromHex("#1F3A5F");
        var strong = new PdfPen(navy, 1.25);
        var light = new PdfPen(PdfColor.FromGray(0.75), 0.5);
        var onLeave = new TextStyle
        {
            Bold = true, Underline = true, Color = PdfColor.Red,
        };
        var mark = new TextStyle { Superscript = true };

        var table = section.AddTable();
        // No lines around the cells. Each cell gets the lines it needs.
        table.Border = null;
        table.AddColumn(36, TextAlignment.Right);
        table.AddColumn();
        table.AddColumn(110);
        table.AddColumn(60, TextAlignment.Right);
        table.AddColumn(70);

        // Bold, shaded, and shown again at the top of every page.
        var header = table.AddHeaderRow(
            "No.", "Name", "Department", "Ext.", "Status");
        header.Background = PdfColor.FromHex("#DCE6F2");
        header.TextStyle = new TextStyle { Bold = true, Color = navy };
        foreach (var cell in header.Cells)
        {
            cell.Borders = new Borders { Top = strong, Bottom = strong };
        }

        var people = People();
        for (int i = 0; i < people.Count; i++)
        {
            var person = people[i];
            var row = table.AddRow();
            row.AddCell((i + 1).ToString());

            var name = row.AddCell().AddParagraph();
            name.AddBold(person.Name);
            // The footnote mark, raised above the line.
            if (person.TeamLead) name.AddText("1", mark);

            row.AddCell(person.Department);
            row.AddCell(person.Extension.ToString());

            var status = row.AddCell().AddParagraph();
            if (person.OnLeave) status.AddText("On leave", onLeave);

            // A thin grey line under each row, and the strong line again
            // under the last.
            var beneath = i == people.Count - 1 ? strong : light;
            foreach (var cell in row.Cells)
            {
                cell.Borders = new Borders { Bottom = beneath };
            }
        }

        var note = section.AddParagraph();
        note.TextStyle = new TextStyle { FontSize = 9 };
        note.AddText("1", mark).AddText(" Leads the team of the department.");

        // The second part starts on a new page, wherever the table ended.
        section.AddPageBreak();
        section.AddHeading("Departments", level: 2);

        var summary = section.AddTable();
        summary.AddColumn();
        summary.AddColumn(80, TextAlignment.Right);
        summary.AddColumn(80, TextAlignment.Right);
        summary.AddHeaderRow("Department", "People", "On leave");
        foreach (string department in Departments)
        {
            var staff = people.Where(p => p.Department == department).ToList();
            summary.AddRow(department, staff.Count.ToString(),
                staff.Count(p => p.OnLeave).ToString());
        }

        return doc;
    }
}

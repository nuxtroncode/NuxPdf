using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// Reference document 5: a form that is printed with its values filled in,
/// to be signed by hand. One page: a rule across the page, labels with
/// underlined values, indented paragraphs, a shaded table whose rows have an
/// exact height, and a line each for the signature and the date.
/// </summary>
public static class FilledForm
{
    /// <summary>The labels of the form and the values filled in.</summary>
    public static readonly (string Label, string Value)[] Fields =
    {
        ("Full name:", "Jules Fairhaven"),
        ("Address:", "1200 Example Street, Springfield, PA 16000"),
        ("Telephone:", "555-0142"),
        ("Member since:", "12 March 2027"),
        ("Membership:", "Household, two adults"),
        ("Allotment plot:", "Number 17, Old Mill Field"),
    };

    public static Document Build()
    {
        var doc = new Document
        {
            Title = "Membership renewal form",
            Language = "en-US",
        };
        doc.PageSetup = new PageSetup { Size = PageSize.Letter };
        var section = doc.AddSection();

        section.AddHeading("Membership renewal");

        // A rule across the page: the bottom line of a paragraph. The page
        // is 6.5 inches wide between its margins, and so is the rule.
        var owner = section.AddParagraph(
            "Example Valley Residents' Association, form M-1");
        owner.TextStyle = new TextStyle { FontSize = 9, Color = PdfColor.DarkGray };
        owner.Borders = new Borders
        {
            Bottom = new PdfPen(PdfColor.Black, 1),
        };
        owner.Padding = 4;
        owner.SpaceAfter = 14;

        // A label, and its value underlined, 110 points from the margin.
        // The same style underlines the lines to write on further down.
        var value = new TextStyle { Underline = true };
        foreach (var (label, text) in Fields)
        {
            var field = section.AddParagraph();
            field.TabStops.Add(new TabStop(110));
            field.AddBold(label).AddTab().AddText(text, value);
            field.SpaceAfter = 8;
        }

        section.AddHeading("Declaration", level: 2);

        // Indented half an inch on both sides, the first line a quarter of
        // an inch more.
        string[] declaration =
        {
            "I confirm that the details above are correct, and that I will " +
            "tell the membership secretary within one month when any of " +
            "them changes.",
            "I have read the rules of the association and agree to keep to " +
            "them. I understand that the plot named above is let for one " +
            "season at a time.",
        };
        foreach (string text in declaration)
        {
            var paragraph = section.AddParagraph(text);
            paragraph.Alignment = TextAlignment.Justify;
            paragraph.LeftIndent = PdfUnit.Inch(0.5);
            paragraph.RightIndent = PdfUnit.Inch(0.5);
            paragraph.FirstLineIndent = PdfUnit.Inch(0.25);
        }

        section.AddHeading("For the office", level: 2);

        // A shaded table. Every row is exactly 22 points high, whatever is
        // written into it by hand later. Each cell has a strong line above
        // and beneath and a thin one between it and the next cell.
        var strong = new PdfPen(PdfColor.Black, 1);
        var thin = new PdfPen(PdfColor.Gray, 0.5);
        var office = section.AddTable();
        office.Border = null;
        office.AddColumn(150);
        office.AddColumn();
        office.AddColumn(120);
        var header = office.AddHeaderRow("Step", "Note", "Initials");
        header.Background = PdfColor.FromGray(0.8);
        var received = office.AddRow("Received", "By post, 2 April 2027", "");
        var paid = office.AddRow("Fee paid", "", "");
        var entered = office.AddRow("Entered in the register", "", "");
        foreach (var row in office.Rows)
        {
            row.Height = 22;
            if (row != header) row.Background = PdfColor.FromGray(0.93);
            for (int column = 0; column < 3; column++)
            {
                row[column].VerticalAlignment = VerticalAlignment.Center;
                row[column].Borders = new Borders
                {
                    Top = row == header || row == received ? strong : thin,
                    Bottom = row == header || row == entered ? strong : thin,
                    Right = column < 2 ? thin : null,
                };
            }
        }

        // A line to sign on and a line for the date, side by side. Each is
        // an underlined tab: its underline runs as far as the tab does. The
        // first tab ends at its stop, 260 points from the margin. A tab that
        // is not underlined leaves a gap of 40 points, and the second line
        // is 150 points long.
        var lines = section.AddParagraph();
        // The room to sign in is 60 points: 49 above the paragraph, and 11
        // from the top of its line of text down to its underline.
        lines.SpaceBefore = 49;
        lines.SpaceAfter = 2;
        lines.TabStops.Add(new TabStop(260));
        lines.TabStops.Add(new TabStop(300));
        lines.TabStops.Add(new TabStop(450));
        lines.AddText("\t", value).AddTab().AddText("\t", value);

        // What each line is for is written beneath it.
        var labels = section.AddParagraph();
        labels.TextStyle = new TextStyle { FontSize = 9 };
        labels.TabStops.Add(new TabStop(300));
        labels.AddText("Signature of the member").AddTab().AddText("Date");

        return doc;
    }
}

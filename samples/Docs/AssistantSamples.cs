using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// The five programs of docs/guide/ai-assistants.md: the tasks an assistant is asked for most. Each is whole,
/// so that it can be pasted and run as it is. The page may be 300 lines long, so they are kept short.
/// </summary>
public static class AssistantSamples
{
    public static void ReportWithATable()
    {
        #region Sample: ReportWithATable
        var doc = new Document { Title = "Staff directory", Language = "en-US" };
        // Without this the paper is Letter, as the language is that of the United States, with margins of one inch.
        doc.PageSetup = new PageSetup { Size = PageSize.A4, Margins = new Margins(PdfUnit.Mm(20)) };
        var section = doc.AddSection();

        // On every page: a header, and a footer with "Page 2 of 5" at the right margin.
        section.Header.AddParagraph("Example Valley Residents' Association").Alignment = TextAlignment.Right;
        var footer = section.Footer.AddParagraph();
        footer.TabStops.Add(TabStop.RightEdge());
        footer.AddText("Staff directory").AddTab();
        footer.AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

        // Your color: from the logo or the project, or else one that suits the business.
        var accent = PdfColor.FromHex("#3B4A6B");
        section.AddHeading("Staff directory").TextStyle = new TextStyle { Color = accent };
        var table = section.AddTable();
        table.AddColumn(40, TextAlignment.Right);    // 40 points wide
        table.AddColumn();                           // shares the width that is left
        table.AddColumn(60, TextAlignment.Right);
        // The look, for any table: no boxes, room around the text, a colored head, a thin line beneath each row.
        table.Border = null;
        table.RowBorder = new PdfPen(PdfColor.FromHex("#D0D5D8"), 0.5);
        table.CellPadding = 6;
        var head = table.AddHeaderRow("No.", "Name", "Ext.");    // shown again at the top of every page
        head.Background = accent;
        head.TextStyle = new TextStyle { Bold = true, Color = PdfColor.White };
        // Your data: here 120 names, put together from two lists.
        string[] last = ["Abbott", "Birch", "Example", "Fairhaven", "Hill", "Lindgren", "Marsh", "Okafor", "Reed", "Stone", "Winter", "Young"];
        string[] first = ["Ada", "Ben", "Carla", "Eva", "Jon", "Jules", "Mary", "Omar", "Rosa", "Tom"];
        for (int i = 0; i < 120; i++) table.AddRow($"{i + 1}", $"{last[i / 10]}, {first[i % 10]}", $"{2001 + i}");

        doc.Save("report.pdf");
        #endregion
    }

    public static void MailingLabels()
    {
        #region Sample: MailingLabels
        // A Letter sheet of 30 labels: 3 across and 10 down, each 2 5/8 inches wide and 1 inch high.
        string[] first = ["Ada", "Ben", "Eva", "Jon", "Rosa"], last = ["Birch", "Example", "Hill", "Lindgren", "Okafor", "Winter"];
        var addresses = Enumerable.Range(0, 30).Select(n => $"{first[n % 5]} {last[n / 5]}\n{n + 1} Example Street\nSpringfield");

        // PrintScaling = false asks the viewer to print at exact size.
        var doc = new Document { Title = "Mailing labels", PrintScaling = false };
        // From the edges of the sheet to the labels: top, right, bottom, left.
        var edges = new Margins(PdfUnit.Inch(0.5), PdfUnit.Inch(0.1875), PdfUnit.Inch(0.5), PdfUnit.Inch(0.1875));
        doc.PageSetup = new PageSetup { Size = PageSize.Letter, Margins = edges };

        var table = doc.AddSection().AddTable();
        table.Border = null;                     // no lines around the cells
        table.CellPadding = PdfUnit.Inch(0.125);
        // A column for each label, and a narrow one for the gap between two labels.
        foreach (double inches in new[] { 2.625, 0.125, 2.625, 0.125, 2.625 }) table.AddColumn(PdfUnit.Inch(inches));

        foreach (string[] three in addresses.Chunk(3))
        {
            var row = table.AddRow();
            // Exactly one inch. Text that is too tall is cut off, and doc.Warnings says so.
            row.Height = PdfUnit.Inch(1);
            for (int n = 0; n < three.Length; n++)
            {
                // row[index] makes the cell. Every other column is a gap.
                var address = row[n * 2].AddParagraph(three[n]);
                address.LineHeight = 12;         // an exact distance from line to line
            }
        }

        doc.Save("mailing-labels.pdf");
        #endregion
    }

    public static void TextAtFixedPositions()
    {
        #region Sample: TextAtFixedPositions
        var pdf = new PdfDocument();
        pdf.Info.Title = "Visitor pass";
        // Asks the viewer to print at exact size.
        pdf.PrintScaling = false;
        // Positions are in points from the top-left corner of the page. y grows downwards.
        var g = pdf.AddPage(new PageSize(612, 264)).Graphics;
        var small = new PdfFont(PdfFontFamily.Arimo.Bold, 9);
        var normal = new PdfFont(PdfFontFamily.Arimo.Regular, 11);

        // One line of text. y is the line the letters stand on, not the top of the text.
        g.DrawString("VISITOR", small, PdfColor.Gray, 72, 100);
        g.DrawString("Rosa Winter", normal, PdfColor.Black, 72, 116);
        g.DrawLine(new PdfPen(PdfColor.Black, 0.5), 72, 120, 300, 120);

        // Ending at x = 540: measure the text, and start it that far to the left.
        string until = "Valid until 17:00";
        g.DrawString(until, normal, PdfColor.Black, 540 - g.MeasureString(until, normal).Width, 116);

        // Text wrapped in a box. The outline, no fill, then x, y, width and height: y is the top.
        g.DrawRectangle(new PdfPen(PdfColor.Gray, 0.75), null, 72, 150, 468, 48);
        string rules = "Wear this pass where everybody can see it. In case of fire, follow your host to the " +
            "meeting point. Please hand it back when you leave.";
        g.DrawText(rules, normal, PdfColor.Black, new PdfRect(78, 156, 456, 36));

        pdf.Save("pass.pdf");
        #endregion
    }

    public static void MergeIntoOneFile()
    {
        #region Sample: MergeIntoOneFile
        // A cover page made here, then pages of two files, in this order.
        var cover = new Document { Title = "Board papers" };
        var front = cover.AddSection();
        front.AddHeading("Board papers, March 2027");
        front.AddImage(PdfImage.FromFile("photo.jpg"), width: 468, altText: "The harbour at sunrise");

        var merged = new PdfDocument();
        // Render() gives the PdfDocument of a Document. Nothing has to be saved first.
        merged.ImportPages(cover.Render());
        // Every page of a.pdf.
        merged.ImportPages(PdfDocument.Open("a.pdf"));
        // The first page of b.pdf only. Pages are counted from 0.
        merged.ImportPages(PdfDocument.Open("b.pdf"), start: 0, count: 1);

        // A merged file has no title and no language until you give it them.
        merged.Info.Title = "Board papers";
        merged.Language = "en-US";
        merged.Save("board-papers.pdf");
        #endregion
    }

    public static void APictureAndAFontOfYourOwn()
    {
        #region Sample: APictureAndAFontOfYourOwn
        // When the application starts: register the font files of a folder, once, and keep the
        // collection. Fonts that are installed on the computer are not looked up.
        var fonts = new PdfFontCollection().AddFolder("fonts");
        // Load a picture once too. PNG, JPEG and SVG are read.
        var logo = PdfImage.FromFile("logo.png");

        var doc = new Document { Title = "Welcome letter", Language = "en-US" };
        // The name of the family as the font file gives it, not the name of the file.
        doc.Font = fonts.GetFamily("DejaVu Sans");
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();

        // The width is in points and the height follows. altText is what a screen reader says.
        section.AddImage(logo, width: 120, altText: "Logo of the residents' association");
        section.AddHeading("Welcome");
        section.AddParagraph().AddText("Regular and ").AddBold("bold").AddText(" are your font.");
        // Another family for one piece of text: Cousine comes with NuxPdf.
        var code = new TextStyle { Font = PdfFontFamily.Cousine };
        section.AddParagraph().AddText("Member number ").AddText("EV-0042", code);

        doc.Save("welcome.pdf");
        #endregion
    }
}

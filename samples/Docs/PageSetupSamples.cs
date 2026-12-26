using NuxPdf;
using NuxPdf.Layout;

public static class PageSetupSamples
{
    public static void PageSizeAndMargins()
    {
        #region Sample: PageSizeAndMargins
        var doc = new Document { Title = "A4 landscape" };
        doc.PageSetup = new PageSetup
        {
            // Without this, the paper is PageSize.Letter.
            Size = PageSize.A4,
            Landscape = true,
            // All four margins. Or: new Margins(top, right, bottom, left).
            Margins = new Margins(PdfUnit.Mm(20)),
        };

        doc.AddSection().AddParagraph("A4, landscape, with 20 mm margins.");
        doc.Save("a4-landscape.pdf");
        #endregion
    }

    public static void HeaderAndFooter()
    {
        #region Sample: HeaderAndFooter
        var doc = new Document { Title = "Annual report" };
        var section = doc.AddSection();

        section.Header.AddParagraph("Annual report").Alignment = TextAlignment.Right;

        // The name on the left, and "Page 2 of 3" at the right margin.
        var footer = section.Footer.AddParagraph();
        footer.TabStops.Add(TabStop.RightEdge());
        footer.AddText("Northwind Traders").AddTab();
        footer.AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

        for (int i = 1; i <= 80; i++)
        {
            section.AddParagraph($"Paragraph {i} of the report.");
        }

        doc.Save("header-footer.pdf");
        #endregion
    }

    public static void PageNumbersThatStartAgain()
    {
        #region Sample: PageNumbersThatStartAgain
        // Any data will do: here the number of a delivery note, and how many articles it has.
        var notes = new[] { (Number: "D-1001", Articles: 40), (Number: "D-1002", Articles: 3) };

        var doc = new Document { Title = "Delivery notes of 5 March 2027" };
        foreach (var note in notes)
        {
            var section = doc.AddSection();
            section.FirstPageNumber = 1;
            section.AddHeading($"Delivery note {note.Number}");

            var table = section.AddTable();
            table.AddHeaderRow("Article", "Quantity");
            for (int i = 1; i <= note.Articles; i++) table.AddRow($"Article {i}", "1");

            // "Page 1 of 2" and "Page 2 of 2" on the first note, "Page 1 of 1" on the second.
            section.Footer.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        }

        doc.Save("delivery-notes.pdf");
        #endregion
    }

    public static void SectionsWithTheirOwnPageSetup()
    {
        #region Sample: SectionsWithTheirOwnPageSetup
        var doc = new Document { Title = "Report with a wide appendix" };
        doc.PageSetup = new PageSetup { Size = PageSize.A4 };

        var report = doc.AddSection();
        report.Footer.AddParagraph("Report");
        report.AddParagraph("This section is portrait.");

        // A section starts on a new page. Its page setup is the document's until you change it here.
        var appendix = doc.AddSection();
        appendix.PageSetup.Landscape = true;
        appendix.Footer.AddParagraph("Appendix");
        appendix.AddParagraph("This section is landscape and has a footer of its own.");

        doc.Save("sections.pdf");
        #endregion
    }
}

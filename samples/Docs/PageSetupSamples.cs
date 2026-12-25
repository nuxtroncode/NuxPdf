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

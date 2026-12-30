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
            // Without this, the paper goes by doc.Language: PageSize.Letter for "en-US".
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

    public static void LetterheadAndTerms()
    {
        #region Sample: LetterheadAndTerms
        var doc = new Document { Title = "Quotation 2027-0113" };
        var letter = doc.AddSection();

        // Only on the first page.
        letter.FirstPageHeader.AddHeading("Northwind Traders");
        letter.FirstPageHeader.AddParagraph("12 Harbor Street, Portland");
        // On the pages after it.
        letter.Header.AddParagraph("Northwind Traders, quotation 2027-0113");

        letter.Footer.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        // Only on the last page. It takes the place of the footer, so the page number is in it too.
        letter.LastPageFooter.AddParagraph("Terms: this quotation is valid for 30 days. Payment is due 14 days after delivery.");
        letter.LastPageFooter.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();

        for (int i = 1; i <= 50; i++) letter.AddParagraph($"Item {i} of the quotation.");

        doc.Save("quotation.pdf");
        #endregion
    }

    public static void LeftAndRightPages()
    {
        #region Sample: LeftAndRightPages
        var doc = new Document { Title = "Printed on both sides" };
        var section = doc.AddSection();

        // On pages 1, 3, 5: the number on the right. On pages 2, 4, 6: on the left.
        section.Footer.AddParagraph().AddPageNumber().Alignment = TextAlignment.Right;
        section.EvenPageFooter.AddParagraph().AddPageNumber();

        // A title page without a header and a footer: one that is empty stays empty with an empty paragraph.
        section.Header.AddParagraph("Annual report");
        section.FirstPageHeader.AddParagraph();
        section.FirstPageFooter.AddParagraph();

        section.AddHeading("Annual report");
        section.AddPageBreak();
        for (int i = 1; i <= 80; i++) section.AddParagraph($"Paragraph {i} of the report.");

        doc.Save("both-sides.pdf");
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

    public static void RomanNumbersAndAPrefix()
    {
        #region Sample: RomanNumbersAndAPrefix
        var doc = new Document { Title = "Water report" };

        // i, ii, iii: give the first number as it is written.
        var front = doc.AddSection();
        front.PageNumberFormat = "i";
        front.AddTableOfContents();

        // 1, 2, 3. A section that sets a format starts its numbers again.
        var report = doc.AddSection();
        report.PageNumberFormat = "1";
        report.AddHeading("Results");

        // A-1, A-2, with the place in the whole document beside it.
        var appendix = doc.AddSection();
        appendix.PageNumberFormat = "A-1";
        appendix.AddHeading("Appendix A: Measurements");
        appendix.AddParagraph("This is page ").AddDocumentPageNumber().AddText(" of ").AddDocumentPageCount().AddText(" in the file.");

        foreach (var section in doc.Sections) section.Footer.AddParagraph("Page ").AddPageNumber();

        doc.Save("water-report.pdf");
        #endregion
    }

    public static void BlocksThatStayTogether()
    {
        #region Sample: BlocksThatStayTogether
        var doc = new Document { Title = "Hire agreement" };
        var section = doc.AddSection();
        section.AddHeading("Hire agreement");
        for (int i = 1; i <= 24; i++) section.AddParagraph($"{i}. A term that both sides agree to.");

        // A new page, unless this one has room for 200 points: the heading, the table and some text.
        section.AddPageBreak(unlessRoomFor: 200);
        section.AddHeading("What is hired", 2);
        // A table with its title above and its note beneath, on one page.
        var hired = section.AddKeepTogether();
        hired.AddParagraph().AddBold("Table 1: The rooms");
        var table = hired.AddTable();
        table.AddHeaderRow("Room", "Seats");
        table.AddRow("Hall", "120");
        table.AddRow("Kitchen", "8");
        hired.AddParagraph("Seats as the fire officer allows them.");
        for (int i = 25; i <= 36; i++) section.AddParagraph($"{i}. Another term that both sides agree to.");

        // The signatures are never on two pages.
        var signatures = section.AddKeepTogether();
        signatures.AddParagraph("Both sides have read this agreement.");
        foreach (string who in new[] { "The owner", "The hirer" })
        {
            signatures.AddSpacer(30);
            signatures.AddHorizontalLine();
            signatures.AddParagraph($"{who}: place, date and signature");
        }

        doc.Save("hire-agreement.pdf");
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

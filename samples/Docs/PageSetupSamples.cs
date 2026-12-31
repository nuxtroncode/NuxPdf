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

        var section = doc.AddSection();
        section.AddParagraph("A4, landscape, with 20 mm margins.");
        section.AddImage(PdfImage.FromFile("photo.jpg"), width: 560, altText: "The harbour at sunrise");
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
        footer.AddText("Tillerby Traders").AddTab();
        footer.AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

        for (int i = 1; i <= 80; i++)
        {
            section.AddParagraph($"Day {i}: {20 + i * 37 % 60} boats called, and {3 + i * 7 % 15} of them stayed for the night.");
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
        letter.FirstPageHeader.AddHeading("Tillerby Traders");
        letter.FirstPageHeader.AddParagraph("12 Harbour Road, Springfield");
        // On the pages after it.
        letter.Header.AddParagraph("Tillerby Traders, quotation 2027-0113");

        letter.Footer.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        // Only on the last page. It takes the place of the footer, so the page number is in it too.
        letter.LastPageFooter.AddParagraph("Terms: this quotation is valid for 30 days. Payment is due 14 days after delivery.");
        letter.LastPageFooter.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();

        for (int i = 1; i <= 50; i++) letter.AddParagraph($"Cabin {i}: new lamps and cables, {180 + i * 45 % 130}.00 dollars.");

        doc.Save("quotation.pdf");
        #endregion
    }

    public static void LetterForAWindowEnvelope()
    {
        #region Sample: LetterForAWindowEnvelope
        var doc = new Document { Title = "Your order 118", Language = "en-GB" };    // A4 paper, for the country
        var letter = doc.AddSection();
        letter.FirstPageHeader.AddParagraph().AddBold("Tillerby Traders").AddText(", 12 Harbour Road, Springfield");

        // The address, where the window of the envelope is: measured from the edges of the paper. Measure your envelope.
        var address = letter.AddTextFrame(left: PdfUnit.Mm(25), top: PdfUnit.Mm(50), width: PdfUnit.Mm(80));
        address.HorizontalReference = FrameReference.Page;
        address.VerticalReference = FrameReference.Page;
        address.Height = PdfUnit.Mm(30);    // that of the window: a longer address gives a warning
        address.AddParagraph("Ada Winter\n1 Quay Street\nLittleport\nCB6 1AA");

        // A frame takes no room, so the text needs space above it: from the top margin to 95 mm beneath the edge.
        letter.AddSpacer(PdfUnit.Mm(95) - doc.PageSetup.Margins.Top);
        letter.AddParagraph("1 March 2027").Alignment = TextAlignment.Right;
        letter.AddHeading("Your order 118");
        letter.AddParagraph("Dear Ada Winter,");
        letter.AddParagraph("Thank you for your order. We deliver it on 9 March, between eight and twelve, and call you the day before.");
        letter.AddParagraph("Kind regards");
        letter.AddParagraph("Eva Lindgren").SpaceBefore = 36;    // room to sign

        doc.Save("window-letter.pdf");
        // Empty when the address has room in the window.
        foreach (var warning in doc.Warnings) Console.WriteLine(warning);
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
        section.AddImage(PdfImage.FromFile("photo.jpg"), width: 468, altText: "The harbour at sunrise");
        section.AddPageBreak();
        for (int i = 1; i <= 80; i++) section.AddParagraph($"Day {i}: {20 + i * 37 % 60} boats called, and {3 + i * 7 % 15} of them stayed for the night.");

        doc.Save("both-sides.pdf");
        #endregion
    }

    public static void PageNumbersThatStartAgain()
    {
        #region Sample: PageNumbersThatStartAgain
        // Any data will do: here the number of a delivery note, and how many articles it has.
        var notes = new[] { (Number: "D-1001", Articles: 40), (Number: "D-1002", Articles: 12) };

        var doc = new Document { Title = "Delivery notes of 5 March 2027" };
        foreach (var note in notes)
        {
            var section = doc.AddSection();
            section.FirstPageNumber = 1;
            section.AddHeading($"Delivery note {note.Number}");

            var table = section.AddTable();
            table.AddHeaderRow("Article", "Quantity");
            for (int i = 1; i <= note.Articles; i++) table.AddRow($"Mooring rope, {i * 5} m", $"{1 + i % 4}");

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
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet

        // i, ii, iii: give the first number as it is written.
        var front = doc.AddSection();
        front.PageNumberFormat = "i";
        front.AddParagraph().AddBold("Contents");
        front.AddTableOfContents();

        // 1, 2, 3. A section that sets a format starts its numbers again.
        var report = doc.AddSection();
        report.PageNumberFormat = "1";
        report.AddHeading("Results");
        foreach (string part in new[] { "Clear water", "After rain", "Next year" }) report.AddHeading(part, level: 2);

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
        for (int i = 1; i <= 24; i++) section.AddParagraph($"{i}. Rule {i} of the house rules is part of this agreement.");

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
        for (int i = 25; i <= 36; i++) section.AddParagraph($"{i}. Rule {i} of the house rules is part of this agreement.");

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
        report.AddHeading("Harbour report");
        report.AddParagraph("This section is portrait.");
        report.AddParagraph("The year was a good one. More boats called than in any year before, and the new pontoon was ready in May.");

        // A section starts on a new page. Its page setup is the document's until you change it here.
        var appendix = doc.AddSection();
        appendix.PageSetup.Landscape = true;
        appendix.Footer.AddParagraph("Appendix");
        appendix.AddHeading("Appendix");
        appendix.AddParagraph("This section is landscape and has a footer of its own.");
        appendix.AddImage(PdfImage.FromFile("photo.jpg"), width: 480, altText: "The harbour at sunrise");

        doc.Save("sections.pdf");
        #endregion
    }
}

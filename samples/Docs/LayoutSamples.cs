using NuxPdf;
using NuxPdf.Layout;

public static class LayoutSamples
{
    public static void LayoutAsText()
    {
        #region Sample: LayoutAsText
        var doc = new Document { Title = "Offer 46", FontSize = 10, PageSetup = { Size = PageSize.A4 } };
        var section = doc.AddSection();
        section.AddHeading("Offer 46");
        section.AddParagraph("The work is done in the weeks agreed with you, between eight and five, " +
            "and the rooms are left clean each evening.");

        // Too low: the frame reaches into the text.
        var frame = section.AddTextFrame(left: 300, top: 25, width: 150);
        frame.AddParagraph("Date: 13 January 2027");

        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn(80, TextAlignment.Right);
        table.AddHeaderRow("Item", "Price");
        for (int i = 1; i <= 33; i++) table.AddRow($"Shelf no. {i}", $"{120 + i}.00");

        Console.WriteLine(doc.GetLayout());

        // The same to look at: a frame and a name around every block.
        doc.ShowLayout = true;
        doc.Save("layout.pdf");
        #endregion
    }

    public static void LayoutBoxes()
    {
        #region Sample: LayoutBoxes
        var doc = new Document { Title = "Offer 47" };
        var section = doc.AddSection();
        var table = section.AddTable();
        table.AddColumn();
        for (int i = 1; i <= 60; i++) table.AddRow($"Shelf no. {i}");
        var total = section.AddParagraph("Total: 8,070.00");

        var boxes = doc.GetLayout().Boxes;
        var end = boxes.Last(box => box.Source == table);
        var sum = boxes.Single(box => box.Source == total);
        if (sum.PageNumber != end.LastPage) throw new Exception("The total is not on the page where the table ends.");
        Console.WriteLine($"The table goes from page {end.FirstPage} to page {end.LastPage}, and ends {end.Bounds.Bottom:0} points beneath the top.");
        #endregion
    }
}

using NuxPdf;
using NuxPdf.Layout;

public static class TestSamples
{
    public static void TestYourPdf()
    {
        #region Sample: TestYourPdf
        foreach (var (orders, pages) in new[] { (0, 1), (1, 1), (200, 7) })
        {
            var doc = OrderList(orders);
            byte[] file = doc.Render().ToArray();
            Check(doc.Warnings.Count == 0, "all text fits, and the font has every character");

            var pdf = PdfDocument.Open(file);
            Check(pdf.Warnings.Count == 0, "the file is read without a repair");
            Check(pdf.Pages.Count == pages, $"{orders} orders take {pages} pages, not {pdf.Pages.Count}");
            Check(pdf.Pages.All(page => page.Width < page.Height), "every page is upright");
            Check(pdf.Info.Title == "Orders" && pdf.Language == "en-GB", "the title and the language");
            Check(pdf.Outline.Items.Single().Title == "Orders", "the heading is a bookmark");
        }

        // The part of your program that is tested.
        static Document OrderList(int orders)
        {
            var doc = new Document { Title = "Orders", Language = "en-GB", PageSetup = { Size = PageSize.A4 } };
            var section = doc.AddSection();
            section.AddHeading("Orders");
            var table = section.AddTable();
            table.AddColumn();
            table.AddHeaderRow("Order");
            for (int i = 1; i <= orders; i++) table.AddRow($"Order {i}");
            if (orders == 0) table.AddRow("No orders");
            return doc;
        }

        // In a test project, an assertion of your test framework.
        static void Check(bool holds, string what)
        {
            if (!holds) throw new Exception(what);
        }
        #endregion
    }
}

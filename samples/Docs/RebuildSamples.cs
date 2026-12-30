using NuxPdf;
using NuxPdf.Layout;

public static class RebuildSamples
{
    public static void ASideBarUnderATable()
    {
        #region Sample: ASideBarUnderATable
        var items = Enumerable.Range(1, 60).Select(n => (Name: $"Anchor chain, {n} m", Price: 9.5m * n)).ToList();
        double bar = PdfUnit.Mm(40), edge = PdfUnit.Mm(15);

        // The text keeps clear of the bar, and goes on to as many pages as it needs.
        var doc = new Document { Title = "Price list", Language = "en-US" };
        doc.PageSetup = new PageSetup { Size = PageSize.A4, Margins = new Margins(edge, edge, edge, bar + edge) };
        var table = doc.AddSection().AddTable();
        table.SpaceBefore = 0;
        table.AddColumn();
        table.AddColumn(90, TextAlignment.Right);
        table.AddHeaderRow("Item", "Price");
        foreach (var (name, price) in items) table.AddRow(name, price.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        if (items.Count == 0) table.AddRow().AddCell("No items", columnSpan: 2);

        // The bar is drawn beneath the text of every page. A screen reader skips it.
        var pdf = doc.Render();
        foreach (var page in pdf.Pages)
        {
            using var g = page.CreateGraphics(PdfContentLayer.Under);
            g.BeginArtifact(PdfArtifactKind.Layout);
            g.DrawRectangle(null, PdfColor.FromHex("#1F3A5F"), 0, 0, bar, page.Height);
            g.DrawString("PRICES", new PdfFont(PdfFontFamily.Arimo.Bold, 18), PdfColor.White, PdfUnit.Mm(6), edge + 18);
            g.EndMarkedContent();
        }
        pdf.Save("side-bar.pdf");
        #endregion
    }
}

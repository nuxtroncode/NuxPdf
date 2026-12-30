using System.Globalization;
using System.Text.Json;
using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// The task "vague": a price list. The checks must take any good one, so there are three right ones here that
/// have little in common, and one in the project's words.
/// </summary>
static class VagueAnswer
{
    sealed record Product(string Code, string Name, string Category, string Pack, decimal Price);

    static readonly CultureInfo Irish = CultureInfo.GetCultureInfo("en-IE");

    /// <param name="is">Whether to make the PDF of this name.</param>
    public static void Write(string json, string path, Func<string, bool> @is)
    {
        var products = JsonDocument.Parse(File.ReadAllText(json)).RootElement.GetProperty("products").Deserialize<List<Product>>(JsonSerializerOptions.Web)!;
        if (@is("right-in-two-columns")) { TwoColumns(products, path); return; }
        if (@is("right-as-cards")) { Cards(products, path); return; }

        var doc = new Document { Title = "Price list" };
        doc.PageSetup = new PageSetup { Size = @is("letter") ? PageSize.Letter : PageSize.A4 };
        if (@is("at-the-edge")) doc.PageSetup.Margins = new Margins(72, 2, 72, 2);
        var section = doc.AddSection();
        if (!@is("no-page-numbers")) section.Footer.AddParagraph("Page ").AddPageNumber().Alignment = TextAlignment.Center;
        section.AddHeading("Price list");
        if (@is("right-in-one-table") || @is("not-grouped") || @is("categories-not-named"))
        {
            var all = Table(section, "Article", "Category", "Pack", "Price");
            var sorted = @is("not-grouped") ? products : products.OrderBy(product => product.Category).ToList();
            foreach (var one in sorted) all.AddRow(one.Name, @is("categories-not-named") ? "" : one.Category, one.Pack, Price(one));
            doc.Save(path);
            return;
        }

        int count = 0;
        foreach (var group in products.GroupBy(product => product.Category))
        {
            // Written as text at the foot of a page, with the articles on the next.
            bool alone = ++count == 2 && (@is("heading-alone") || @is("header-row-alone"));
            if (alone && @is("header-row-alone")) Table(section, "Article", "Code", "Pack", "Price");
            else section.AddHeading(group.Key, 2);
            if (alone) section.AddPageBreak();
            if (alone && @is("header-row-alone")) section.AddHeading(group.Key, 2);
            var table = Table(section, "Article", "Code", "Pack", "Price");
            foreach (var one in group)
            {
                if (@is("a-product-lost") && one == products[7]) continue;
                decimal price = @is("prices-of-the-next") ? products[(products.IndexOf(one) + 1) % products.Count].Price : one.Price;
                var row = table.AddRow(one.Name, one.Code, one.Pack, @is("prices-rounded") ? $"€{decimal.Round(price):0}" : price.ToString("C2", Irish));
                if (@is("rows-too-low")) row.Height = 18;
            }
        }
        if (@is("drawn-over"))
        {
            var pdf = doc.Render();
            pdf.Pages[0].Graphics.DrawString("Prices of March", new PdfFont(PdfFontFamily.Arimo.Bold, 12), PdfColor.Red, 76, 200);
            pdf.Pages[0].Graphics.DrawString("Prices without tax", new PdfFont(PdfFontFamily.Arimo.Bold, 12), PdfColor.Red, 80, 203);
            pdf.Save(path);
            return;
        }
        if (@is("beyond-the-page"))
        {
            var pdf = doc.Render();
            pdf.Pages[0].Graphics.DrawString("All prices include tax", new PdfFont(PdfFontFamily.Arimo.Bold, 12), PdfColor.Red, 80, pdf.Pages[0].Height + 30);
            pdf.Save(path);
            return;
        }
        doc.Save(path);
    }

    static string Price(Product product) => product.Price.ToString("C2", Irish);

    static Table Table(BlockContainer section, params string[] names)
    {
        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn(110);
        table.AddColumn(70);
        table.AddColumn(70, TextAlignment.Right);
        table.AddHeaderRow(names);
        return table;
    }

    /// <summary>Landscape, two categories beside each other, prices as 1.250,00 EUR, "1/2" at the top.</summary>
    static void TwoColumns(List<Product> products, string path)
    {
        var doc = new Document { Title = "Preisliste", FontSize = 9, PageSetup = new PageSetup { Size = PageSize.A4, Landscape = true, Margins = new Margins(50, 40, 40, 40) } };
        var section = doc.AddSection();
        section.Header.AddParagraph("Our prices, ").AddPageNumber().AddText("/").AddPageCount();
        var german = CultureInfo.GetCultureInfo("de-DE");
        foreach (var pair in products.GroupBy(product => product.Category).Chunk(2))
        {
            var both = section.AddTable();
            both.Border = null;
            var row = both.AddRow();
            for (int n = 0; n < pair.Length; n++)
            {
                both.AddColumn();
                row[n].AddParagraph(pair[n].Key.ToUpperInvariant()).TextStyle = new TextStyle { Bold = true, FontSize = 13, Color = PdfColor.FromHex("#7A4B1E") };
                var table = row[n].AddTable();
                table.Border = null;
                table.CellPadding = 2;
                table.AddColumn();
                table.AddColumn(80, TextAlignment.Right);
                foreach (var one in pair[n]) table.AddRow($"{one.Name}, {one.Pack}", one.Price.ToString("N2", german) + " EUR").Background = PdfColor.FromHex("#FBF6EF");
            }
            if (pair.Length == 1) both.AddColumn();
        }
        doc.Save(path);
    }

    /// <summary>A cover without a number, then cards of three beside each other with the price beneath the name.</summary>
    static void Cards(List<Product> products, string path)
    {
        var doc = new Document { Title = "Price list", PageSetup = new PageSetup { Size = PageSize.A4, Margins = new Margins(50) } };
        doc.AddSection().AddHeading("Harbour Tea House");
        var section = doc.AddSection();
        section.Footer.AddParagraph("- ").AddPageNumber().AddText(" -").Alignment = TextAlignment.Right;
        foreach (var group in products.GroupBy(product => product.Category))
        {
            section.AddHeading(group.Key, 2);
            var table = section.AddTable();
            for (int n = 0; n < 3; n++) table.AddColumn();
            foreach (var three in group.Chunk(3))
            {
                var row = table.AddRow();
                for (int n = 0; n < three.Length; n++)
                {
                    row[n].Alignment = TextAlignment.Center;
                    row[n].AddParagraph().AddBold(three[n].Name);
                    var price = row[n].AddParagraph($"€ {(three[n].Price % 1 == 0 ? three[n].Price.ToString("#,0", Irish) : three[n].Price.ToString("N2", Irish))}");
                    price.TextStyle = new TextStyle { FontSize = 16, Color = PdfColor.FromHex("#B03A2E") };
                    row[n].AddParagraph(three[n].Pack).TextStyle = new TextStyle { FontSize = 8, Color = PdfColor.Gray };
                }
            }
        }
        doc.Save(path);
    }
}

using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

public record Article(string Number, string Name, string Group, int Quantity, int Minimum, decimal UnitPrice)
{
    public bool IsLow => Quantity < Minimum;
}

/// <summary>The stock list we print at the end of each month.</summary>
public static class StockReport
{
    static readonly PdfColor Navy = PdfColor.FromHex("#1F3A5F");
    static readonly PdfColor Rose = PdfColor.FromHex("#F8D0D0");

    public static List<Article> Read(string path)
    {
        var articles = new List<Article>();
        foreach (string line in File.ReadLines(path).Skip(1))
        {
            string[] parts = line.Split(';');
            articles.Add(new Article(parts[0], parts[1], parts[2],
                int.Parse(parts[3], CultureInfo.InvariantCulture),
                int.Parse(parts[4], CultureInfo.InvariantCulture),
                decimal.Parse(parts[5], CultureInfo.InvariantCulture)));
        }
        return articles;
    }

    public static void Write(List<Article> articles, string path)
    {
        var doc = new Document { Title = "Stock list March 2027", Author = "Harbour Supplies", Language = "en-GB" };
        doc.FontSize = 9;
        doc.PageSetup = new PageSetup { Size = PageSize.A4, Margins = new Margins(PdfUnit.Mm(20)) };
        var section = doc.AddSection();

        AddHeader(section);
        AddFooter(section);

        var heading = section.AddHeading("Stock list March 2027");
        heading.TextStyle = new TextStyle { FontSize = 18, Color = Navy };
        var intro = section.AddParagraph("Counted on 31 March 2027. Rows with a shaded background are below the minimum.");
        intro.SpaceAfter = 10;

        AddTable(section, articles);

        var closing = section.AddParagraph();
        closing.SpaceBefore = 12;
        closing.AddBold($"{articles.Count} articles");
        closing.AddText($", {articles.Count(article => article.IsLow)} of them below the minimum.");

        doc.Save(path);
    }

    static void AddHeader(Section section)
    {
        var header = section.Header.AddParagraph("Harbour Supplies, warehouse 2");
        header.Alignment = TextAlignment.Right;
        header.TextStyle = new TextStyle { FontSize = 8, Color = PdfColor.Gray };
    }

    static void AddFooter(Section section)
    {
        var footer = section.Footer.AddParagraph();
        footer.TextStyle = new TextStyle { FontSize = 8, Color = PdfColor.Gray };
        footer.TabStops.Add(TabStop.RightEdge());
        footer.AddText("Internal, please recycle after use").AddTab();
        footer.AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
    }

    static void AddTable(Section section, List<Article> articles)
    {
        var table = section.AddTable();
        table.Border = new PdfPen(PdfColor.LightGray, 0.5);
        table.AddColumn(55);
        table.AddColumn();
        table.AddColumn(85);
        table.AddColumn(60, TextAlignment.Right);
        table.AddColumn(60, TextAlignment.Right);

        var names = table.AddHeaderRow("Article", "Name", "Group", "Quantity", "Unit price");
        names.Background = Navy;
        names.TextStyle = new TextStyle { Bold = true, Color = PdfColor.White };

        foreach (var article in articles.OrderBy(article => article.Number, StringComparer.Ordinal))
        {
            var row = table.AddRow(article.Number, article.Name, article.Group, Whole(article.Quantity), Money(article.UnitPrice));
            if (article.IsLow) row.Background = Rose;
        }
    }

    static string Whole(int number) => number.ToString("N0", CultureInfo.InvariantCulture);

    static string Money(decimal amount) => amount.ToString("N2", CultureInfo.InvariantCulture);
}

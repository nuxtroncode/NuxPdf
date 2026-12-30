using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// The task "change": the report of projects/change/StockReport.cs with the changes that were asked for.
/// trial.sh self-test also puts this file into the project of the task, as an assistant's work.
/// </summary>
static class ChangeAnswer
{
    /// <param name="is">Whether to make the mistake of this name.</param>
    public static void Write(List<Article> articles, string path, Func<string, bool> @is)
    {
        var (navy, rose) = (PdfColor.FromHex(@is("other-header-color") ? "#8090A0" : "#1F3A5F"), PdfColor.FromHex("#F8D0D0"));
        var grey = new TextStyle { FontSize = 8, Color = PdfColor.Gray };
        var doc = new Document { Title = @is("title-lost") ? "" : "Stock list March 2027", Author = "Harbour Supplies", Language = @is("language-lost") ? "en-US" : "en-GB" };
        doc.FontSize = @is("smaller-letters") ? 7 : 9;
        if (@is("other-font")) doc.Font = PdfFontFamily.Tinos;
        doc.PageSetup = new PageSetup { Size = PageSize.A4, Landscape = !@is("portrait"), Margins = new Margins(PdfUnit.Mm(@is("other-margins") ? 15 : 20)) };
        var section = doc.AddSection();

        var header = section.Header.AddParagraph(@is("header-lost") ? "" : "Harbour Supplies, warehouse 2");
        header.Alignment = TextAlignment.Right;
        header.TextStyle = grey;
        var footer = section.Footer.AddParagraph();
        footer.TextStyle = grey;
        footer.TabStops.Add(TabStop.RightEdge());
        if (@is("both-footers")) footer.AddText("Internal, please recycle after use. ");
        footer.AddText(@is("old-footer") ? "Internal, please recycle after use" : "For the auditors, not for publication").AddTab();
        if (!@is("page-numbers-lost")) footer.AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

        var heading = section.AddHeading("Stock list March 2027");
        heading.TextStyle = new TextStyle { FontSize = 18, Color = navy };
        section.AddParagraph("Counted on 31 March 2027. Rows with a shaded background are below the minimum.").SpaceAfter = 10;

        var table = section.AddTable();
        table.Border = new PdfPen(PdfColor.LightGray, 0.5);
        table.AddColumn(55);
        table.AddColumn();
        table.AddColumn(85);
        table.AddColumn(60, TextAlignment.Right);
        table.AddColumn(60, TextAlignment.Right);
        table.AddColumn(75, @is("values-left") ? TextAlignment.Left : TextAlignment.Right);
        string[] columns = ["Article", "Name", "Group", "Quantity", "Unit price", @is("other-column-name") ? "Worth" : "Value"];
        var names = @is("header-once") ? table.AddRow(columns) : table.AddHeaderRow(columns);
        names.Background = navy;
        names.TextStyle = new TextStyle { Bold = true, Color = PdfColor.White };

        var groups = articles.GroupBy(article => article.Group).OrderBy(group => group.Key, StringComparer.Ordinal).ToList();
        if (@is("groups-as-in-the-file")) groups = [.. articles.GroupBy(article => article.Group)];
        foreach (var group in groups)
        {
            var sorted = @is("lowest-first") ? group.OrderBy(Value) : group.OrderByDescending(Value);
            foreach (var article in @is("an-article-lost") && group == groups[^1] ? sorted.Skip(1) : sorted)
            {
                var row = table.AddRow(article.Number, article.Name, article.Group, article.Quantity.ToString("N0", CultureInfo.InvariantCulture), Money(article.UnitPrice),
                    @is("values-without-commas") ? Value(article).ToString("0.00", CultureInfo.InvariantCulture) : Money(Value(article)));
                if (article.IsLow && !@is("shading-lost")) row.Background = rose;
            }
            if (!@is("no-subtotals")) Total(@is("subtotals-by-another-name") ? "Subtotal" : "Total " + group.Key, group.Sum(Value) + (@is("subtotals-wrong") ? 1 : 0));
        }
        if (!@is("no-total")) Total("Total stock", articles.Sum(Value));

        if (@is("header-row-alone"))
        {
            section.AddPageBreak();
            var empty = section.AddTable();
            foreach (string _ in columns) empty.AddColumn();
            empty.AddHeaderRow(columns);
        }

        if (!@is("closing-line-lost"))
        {
            var closing = section.AddParagraph();
            closing.SpaceBefore = 12;
            closing.AddBold($"{articles.Count} articles").AddText($", {articles.Count(article => article.IsLow)} of them below the minimum.");
        }
        doc.Save(path);

        void Total(string name, decimal value)
        {
            if (@is("right-in-another-way"))
            {
                // A cell for each column, slanted on grey.
                var six = table.AddRow(name, "", "", "", "", Money(value));
                (six.TextStyle, six.Background) = (new TextStyle { Italic = true }, PdfColor.FromGray(0.9));
                return;
            }
            var row = table.AddRow();
            row.AddCell(name, columnSpan: @is("subtotals-in-another-column") ? 4 : 5);
            row.AddCell(Money(value));
            row.TextStyle = new TextStyle { Bold = true };
        }
        static decimal Value(Article article) => article.Quantity * article.UnitPrice;
        static string Money(decimal amount) => amount.ToString("N2", CultureInfo.InvariantCulture);
    }
}

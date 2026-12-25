using System.Globalization;

/// <summary>
/// The task "change": what was asked for, worked out from the CSV file, and that the rest is as in the file the
/// program made before, which trial.sh keeps beside the inputs. Only what would be the same in any right answer
/// is compared: not the widths of the columns, the breaks of the pages or the look of the new rows.
/// </summary>
static class ChangeCheck
{
    sealed record Article(string Number, string[] Cells, string Group, decimal Value, bool IsLow);

    static string Money(decimal amount) => amount.ToString("N2", CultureInfo.InvariantCulture);

    public static void Check(string inputs, string path, Action<FormattableString> wrong)
    {
        var pdf = new Pdf(path);
        var before = new Pdf(Path.Combine(inputs, "..", "before-the-change", "stock.pdf"));
        for (int n = 1; n <= pdf.Pages.Count; n++)
            if (!Look.Near(pdf.Pages[n - 1].Width, 841.89) || !Look.Near(pdf.Pages[n - 1].Height, 595.28)) wrong($"page {n} is {pdf.Pages[n - 1].Width:0} by {pdf.Pages[n - 1].Height:0} points, not A4 in landscape");

        var articles = File.ReadLines(Path.Combine(inputs, "stock.csv")).Skip(1).Select(line => line.Split(';')).Select(parts =>
        {
            int quantity = int.Parse(parts[3], CultureInfo.InvariantCulture);
            decimal price = decimal.Parse(parts[5], CultureInfo.InvariantCulture);
            return new Article(parts[0], [parts[1], parts[2], quantity.ToString("N0", CultureInfo.InvariantCulture), Money(price), Money(quantity * price)], parts[2], quantity * price,
                quantity < int.Parse(parts[4], CultureInfo.InvariantCulture));
        }).ToList();
        // Every row that has to be there: what it starts with, and what follows in it.
        var rows = new List<(string First, string[] Cells)>();
        foreach (var group in articles.GroupBy(article => article.Group).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            rows.AddRange(group.OrderByDescending(article => article.Value).Select(article => (article.Number, article.Cells)));
            rows.Add(($"Total {group.Key}", [Money(group.Sum(article => article.Value))]));
        }
        rows.Add(("Total stock", [Money(articles.Sum(article => article.Value))]));
        var found = Rows(pdf, rows.Select(row => row.First).Where(name => name.StartsWith("Total ")), wrong, "Article", "Name", "Group", "Quantity", "Unit price", "Value");
        var ends = new List<double>();
        for (int n = 0; n < Math.Max(rows.Count, found.Count); n++)
        {
            string wanted = n < rows.Count ? rows[n].First : "nothing", here = n < found.Count ? found[n].Box.Text : "nothing";
            if (here != wanted) { wrong($"'{here}' stands where '{wanted}' belongs"); break; }
            double after = found[n].Box.Right;
            foreach (string cell in rows[n].Cells)
            {
                if (pdf.Pages[found[n].Page].InRow(found[n].Box, cell, after) is { } box) after = box.Right;
                else { wrong($"the row of '{here}' does not hold '{cell}' in its place"); after = double.NaN; break; }
            }
            if (!double.IsNaN(after)) ends.Add(after);
        }
        if (ends.Count > 0 && ends.Max() - ends.Min() > 1) wrong($"the values do not end at one place, but between {ends.Min():0.0} and {ends.Max():0.0}");

        const string foot = "For the auditors, not for publication", oldFoot = "Internal, please recycle after use";
        for (int n = 1; n <= pdf.Pages.Count; n++)
        {
            var page = pdf.Pages[n - 1];
            if (page.Locate(oldFoot).Count > 0) wrong($"page {n}: '{oldFoot}' is still there");
            var (left, right) = (before.Pages[0].Locate(oldFoot)[0], before.Pages[0].Locate("Page 1 of " + before.Pages.Count)[0]);
            if (!page.Locate(foot).Any(box => Look.Near(box.Left, left.Left, 2) && Look.Near(page.Height - box.Bottom, before.Pages[0].Height - left.Bottom, 3))) wrong($"page {n}: at the bottom left, not '{foot}'");
            string number = $"Page {n} of {pdf.Pages.Count}";
            if (!page.Locate(number).Any(box => Look.Near(page.Width - box.Right, before.Pages[0].Width - right.Right, 2) && Look.Near(page.Height - box.Bottom, before.Pages[0].Height - right.Bottom, 3))) wrong($"page {n}: at the bottom right, no longer '{number}'");
        }
        Stays(articles, pdf, path, before, found, wrong);
        Look.Faults(pdf, path, wrong);
    }

    // The rows of the table by the text they start with, which is at the left edge of the table: an article, or a sum.
    static List<(int Page, Word Box)> Rows(Pdf pdf, IEnumerable<string> sums, Action<FormattableString> wrong, params string[] columns)
    {
        var rows = new List<(int Page, Word Box)>();
        for (int n = 0; n < pdf.Pages.Count; n++)
        {
            var page = pdf.Pages[n];
            var firsts = page.Words.Where(word => word.Text.StartsWith("A-2")).ToList();
            // The name of a sum may be of two lines, where it is in the first column alone.
            firsts = [.. firsts.Concat(sums.SelectMany(name => page.Locate(name))).OrderBy(box => box.Top)];
            var names = columns.Select(column => page.Locate(column).Where(box => firsts.Count > 0 && box.Bottom < firsts[0].Top + 2 && box.Top > firsts[0].Top - 40).MinBy(box => box.Left)).ToList();
            if (firsts.Count > 0 && (names.Contains(null) || !names.SequenceEqual(names.OrderBy(name => name!.Left)))) wrong($"page {n + 1}: the column names do not stand above the rows");
            if (firsts.Count == 0 && page.Locate("Unit price").Count > 0) wrong($"page {n + 1}: the column names stand there without a row");
            rows.AddRange(firsts.Select(box => (n, box)));
        }
        return rows;
    }

    static void Stays(List<Article> articles, Pdf pdf, string path, Pdf before, List<(int Page, Word Box)> found, Action<FormattableString> wrong)
    {
        static string Of(Pdf one, string name) => one.TextIn(one.Get(one.Trailer, "/Info"), name);
        foreach (string name in new[] { "/Title", "/Author" }) if (Of(pdf, name) != Of(before, name)) wrong($"the {name[1..].ToLowerInvariant()} is '{Of(pdf, name)}'");
        if (pdf.TextIn(pdf.Catalog, "/Lang") != before.TextIn(before.Catalog, "/Lang")) wrong($"the language is '{pdf.TextIn(pdf.Catalog, "/Lang")}'");
        foreach (var (font, _) in before.Fonts().Except(pdf.Fonts())) wrong($"the font {font} is no longer used");

        // The lines above the table, from the same edge as before, and the one after it.
        const string header = "Harbour Supplies, warehouse 2";
        var old = before.Pages[0];
        for (int n = 0; n < pdf.Pages.Count; n++) Same(header, old, pdf.Pages[n], n + 1, fromRight: true, sameTop: true);
        Same("Stock list March 2027", old, pdf.Pages[0], 1, fromRight: false, sameTop: true);
        Same("Counted on 31 March 2027. Rows with a shaded background are below the minimum.", old, pdf.Pages[0], 1, fromRight: false, sameTop: true);
        Same($"{articles.Count} articles, {articles.Count(article => article.IsLow)} of them below the minimum.", before.Pages[^1], pdf.Pages[^1], pdf.Pages.Count, fromRight: false, sameTop: false);

        // The rows: the size of their letters, where they start, and their color, taken just before their first letter.
        var (paint, paintBefore) = (pdf.Paint(), before.Paint());
        static int Color(List<Func<int, int, int>> pages, int page, Word box) => pages[page]((int)(box.Left - 2), (int)((box.Top + box.Bottom) / 2));
        var rowsBefore = before.Pages.SelectMany((page, n) => page.Words.Where(word => word.Text.StartsWith("A-2")).Select(box => (Page: n, Box: box))).ToDictionary(one => one.Box.Text);
        int shading = 0;
        foreach (var (page, box) in found.Where(one => rowsBefore.ContainsKey(one.Box.Text)))
        {
            var was = rowsBefore[box.Text];
            if (Math.Abs(Color(paint, page, box) - Color(paintBefore, was.Page, was.Box)) > 12 && shading++ < 3) wrong($"{box.Text} is no longer shaded as it was");
        }
        var row = found.FirstOrDefault(one => rowsBefore.ContainsKey(one.Box.Text));
        if (row.Box is not null) Compare(row.Box.Text, rowsBefore[row.Box.Text].Box, old, row.Box, pdf.Pages[row.Page], row.Page + 1, false, false);
        if (pdf.Pages[0].Locate("Article").FirstOrDefault() is { } names && Math.Abs(Color(paint, 0, names) - Color(paintBefore, 0, old.Locate("Article")[0])) > 12) wrong($"the row of the column names has another color");

        void Same(string text, Page then, Page now, int number, bool fromRight, bool sameTop)
        {
            var box = now.Locate(text).FirstOrDefault();
            if (box is null) wrong($"page {number}: '{text}' is gone"); else Compare(text, then.Locate(text)[0], then, box, now, number, fromRight, sameTop);
        }
        void Compare(string text, Word was, Page then, Word box, Page now, int number, bool fromRight, bool sameTop)
        {
            if (!Look.Near(was.Bottom - was.Top, box.Bottom - box.Top, 0.3)) wrong($"page {number}: '{text}' has letters of another size");
            if (!(fromRight ? Look.Near(then.Width - was.Right, now.Width - box.Right, 2) : Look.Near(was.Left, box.Left, 2)) || sameTop && !Look.Near(was.Top, box.Top, 2)) wrong($"page {number}: '{text}' has moved");
        }
    }
}

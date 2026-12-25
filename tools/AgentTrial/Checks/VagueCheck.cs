using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// The task "vague": only what every good price list has. Nothing is assumed about its language, its columns, how a
/// price is written, whether there is a table at all, or how many columns a page has.
/// </summary>
static class VagueCheck
{
    sealed record Product(string Name, string Category, decimal Price);

    sealed record Placed(Product Product, int Page, Word Box);

    public static void Check(string inputs, string path, Action<FormattableString> wrong)
    {
        var pdf = new Pdf(path);
        var products = JsonDocument.Parse(File.ReadAllText(Path.Combine(inputs, "products.json"))).RootElement.GetProperty("products").EnumerateArray()
            .Select(one => new Product(one.GetProperty("name").GetString()!, one.GetProperty("category").GetString()!, one.GetProperty("price").GetDecimal())).ToList();
        for (int n = 1; n <= pdf.Pages.Count; n++)
        {
            var page = pdf.Pages[n - 1];
            if (!Look.Near(Math.Min(page.Width, page.Height), 595.28) || !Look.Near(Math.Max(page.Width, page.Height), 841.89)) wrong($"page {n} is {page.Width:0} by {page.Height:0} points, not A4");
        }

        // The names, in any case. A name can also stand in a sentence, so of several places one with the price will do.
        var places = products.ToDictionary(product => product, product => pdf.Pages.SelectMany((page, n) => page.Locate(product.Name, anyCase: true).Select(box => new Placed(product, n, box))).ToList());
        var placed = new List<Placed>();
        foreach (var product in products)
        {
            if (places[product].Count == 0) { wrong($"'{product.Name}' is missing, or not whole"); continue; }
            var priced = places[product].Where(place => HasItsPrice(place, [.. places.Values.SelectMany(all => all).Where(other => other.Page == place.Page)], pdf.Pages[place.Page])).ToList();
            if (priced.Count == 0) wrong($"'{product.Name}' does not stand with its price, {product.Price.ToString("0.00", CultureInfo.InvariantCulture)}");
            placed.Add(priced.FirstOrDefault() ?? places[product][0]);
        }
        if (placed.Count == 0) return;
        Groups(placed, pdf, wrong);
        PageNumbers(placed, pdf, wrong);
        Alone(placed, pdf, wrong);
        Look.Faults(pdf, path, wrong);
    }

    // A price belongs to the last name that starts at its height or above it and not to its right, to the lowest name
    // that it stands under, or to the name nearest to it. One of these holds for a row of a table, whatever its
    // lines, for two tables beside each other and for a card; none for the price of another row.
    static bool HasItsPrice(Placed place, List<Placed> names, Page page)
    {
        foreach (var price in Prices(page).Where(price => price.Amount == place.Product.Price))
        {
            double middle = (price.Box.Top + price.Box.Bottom) / 2;
            var above = names.Where(name => name.Box.Top < middle && name.Box.Left < price.Box.Right).ToList();
            // Of names at the height of the price, the one just before it; of names above, the lowest, and there the last before it.
            var owner = above.Where(name => name.Box.Bottom > middle).MaxBy(name => name.Box.Left)
                ?? above.OrderByDescending(name => Math.Round(name.Box.Top / 3)).ThenByDescending(name => name.Box.Left).FirstOrDefault();
            var over = above.Where(name => name.Box.Right > price.Box.Left).MaxBy(name => name.Box.Top);
            if (owner == place || over == place || names.MinBy(name => Distance(name.Box, price.Box)) == place) return true;
        }
        return false;

        static double Distance(Word name, Word price)
        {
            static double Apart(double from, double to, double otherFrom, double otherTo) => Math.Max(0, Math.Max(otherFrom - to, from - otherTo));
            // The next line is further away than the other end of the row.
            return 20 * Apart(name.Top, name.Bottom, price.Top, price.Bottom) + 20 * Math.Max(0, Math.Abs((name.Top + name.Bottom - price.Top - price.Bottom) / 2) - (name.Bottom - name.Top) / 2) + Apart(name.Left, name.Right, price.Left, price.Right);
        }
    }

    // Every number of a page: 1250, 1,250.00, 1.250,00, 1 250,00, €1'250.-, 12.5. Thousands may be apart, as another word.
    static IEnumerable<(decimal Amount, Word Box)> Prices(Page page)
    {
        foreach (var word in page.Words)
        {
            if (Number(word.Text) is not { } amount) continue;
            yield return (amount, word);
            var before = page.Words.FirstOrDefault(other => Regex.IsMatch(other.Text, @"^\D*\d{1,3}$") && Look.SameLine(other, word) && other.Right <= word.Left + 1 && word.Left - other.Right < 6);
            if (before is not null && Regex.IsMatch(word.Text, @"^\d{3}\b") && Number(before.Text + word.Text) is { } whole) yield return (whole, word);
        }
        static decimal? Number(string text)
        {
            var match = Regex.Match(Look.Plain(text), @"^\D{0,4}(?<whole>\d{1,3}([.,'’]\d{3})+|\d+)([.,](?<cents>\d{1,2}))?(?!\d)");
            return match.Success ? decimal.Parse(Regex.Replace(match.Groups["whole"].Value, @"\D", "") + "." + (match.Groups["cents"].Success ? match.Groups["cents"].Value : "0"), CultureInfo.InvariantCulture) : null;
        }
    }

    // The products of a category follow each other, read line by line or one column of the page after the other,
    // and the category is named.
    static void Groups(List<Placed> placed, Pdf pdf, Action<FormattableString> wrong)
    {
        foreach (string category in placed.Select(one => one.Product.Category).Distinct())
            if (!pdf.Pages.Any(page => page.Locate(category, anyCase: true).Count > 0)) wrong($"the category '{category}' is not named");
        var lines = placed.OrderBy(one => one.Page).ThenBy(one => Math.Round(one.Box.Top / 3)).ThenBy(one => one.Box.Left);
        var halves = placed.OrderBy(one => one.Page).ThenBy(one => (int)(one.Box.Left / (pdf.Pages[one.Page].Width / 2))).ThenBy(one => one.Box.Top);
        var thirds = placed.OrderBy(one => one.Page).ThenBy(one => (int)(one.Box.Left / (pdf.Pages[one.Page].Width / 3))).ThenBy(one => one.Box.Top);
        static bool Together(IEnumerable<Placed> order)
        {
            var runs = new List<string>();
            foreach (var one in order) if (runs.LastOrDefault() != one.Product.Category) runs.Add(one.Product.Category);
            return runs.Distinct().Count() == runs.Count;
        }
        if (!Together(lines) && !Together(halves) && !Together(thirds)) wrong($"the products of a category are not together");
    }

    // At one height on every page there is a number that grows by one with each page. A page without a product, such
    // as a cover, needs none and need not be counted.
    static void PageNumbers(List<Placed> placed, Pdf pdf, Action<FormattableString> wrong)
    {
        int first = placed.Min(one => one.Page), last = placed.Max(one => one.Page);
        if (pdf.Pages.Count == 1 || first == last) return;
        List<(int Number, double Height)> Numbers(int page) => [.. pdf.Pages[page].Words.Where(word => word.Top < pdf.Pages[page].Height * 0.15 || word.Bottom > pdf.Pages[page].Height * 0.85)
            .SelectMany(word => Regex.Matches(word.Text, @"\d{1,3}").Select(match => (int.Parse(match.Value, CultureInfo.InvariantCulture), word.Bottom)))];
        for (int uncounted = 0; uncounted <= first; uncounted++)
            foreach (var (number, height) in Numbers(first))
                if (number == first + 1 - uncounted && Enumerable.Range(first, last - first + 1).All(page => Numbers(page).Any(one => one.Number == page + 1 - uncounted && Look.Near(one.Height, height, 3)))) return;
        wrong($"there are {pdf.Pages.Count} pages and no page numbers");
    }

    // The name of a category, or the line that stands above the first product of a table, as the last thing before the
    // foot of a page with what belongs to it on the next.
    static void Alone(List<Placed> placed, Pdf pdf, Action<FormattableString> wrong)
    {
        var lines = pdf.Pages.Select(page => page.Lines()).ToList();
        // A line that is at the same height on another page too is a header or a footer of the pages.
        bool Running(int page, Word line) => lines.Where((_, n) => n != page).Any(other => other.Any(one => one.Text == line.Text && Look.Near(one.Top, line.Top, 1)));
        // What stands above the first product of a category on a page and never above another one, as a pack or a
        // description beneath each product does.
        var (heads, others) = (new HashSet<string>(), new HashSet<string>());
        for (int n = 0; n < pdf.Pages.Count; n++)
        {
            var here = placed.Where(one => one.Page == n).ToList();
            foreach (var one in here)
            {
                var above = lines[n].LastOrDefault(line => line.Bottom < one.Box.Top + 3 && line.Top < one.Box.Top - 3);
                if (above is null || here.Any(other => other.Box.Top < above.Bottom - 3 && other.Box.Bottom > above.Top + 3)) continue;
                (here.Any(other => other.Product.Category == one.Product.Category && other.Box.Top < one.Box.Top - 3) ? others : heads).Add(above.Text);
            }
        }
        heads.ExceptWith(others);
        for (int n = 0; n < pdf.Pages.Count - 1; n++)
        {
            var here = placed.Where(one => one.Page == n).ToList();
            if (here.Count == 0) continue;
            double lowest = here.Max(one => one.Box.Bottom);
            foreach (var line in lines[n].Where(line => line.Top > lowest - 2 && !Running(n, line)))
            {
                bool category = placed.Where(one => string.Equals(one.Product.Category, line.Text, StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } its && its.Min(one => one.Page) == n + 1;
                if (category || heads.Contains(line.Text)) { wrong($"page {n + 1}: '{line.Text}' stands alone at the foot of the page"); break; }
            }
        }
    }
}

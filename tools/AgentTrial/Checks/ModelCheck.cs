using System.Globalization;
using System.Text.Json;

/// <summary>The task "model": an invoice for each order of the JSON file, worked out here anew.</summary>
static class ModelCheck
{
    // Typed in and not asked of the system, which may not have the German culture.
    static readonly NumberFormatInfo German = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "." };

    static string Money(decimal amount) => amount.ToString("#,0.00", German) + " €";

    static string Percent(decimal part) => (part * 100).ToString("0.##", German) + " %";

    public static void Check(string inputs, string folder, Action<FormattableString> wrong)
    {
        var orders = JsonDocument.Parse(File.ReadAllText(Path.Combine(inputs, "orders.json"))).RootElement.EnumerateArray().ToList();
        var files = orders.Select(order => $"invoice-{Text(order, "number")}.pdf").ToList();
        foreach (string name in Directory.GetFiles(folder, "*.pdf").Select(file => Path.GetFileName(file)).Except(files)) wrong($"{name} belongs to no order");
        foreach (var (order, name) in orders.Zip(files))
        {
            string path = Path.Combine(folder, name);
            if (!File.Exists(path)) { wrong($"there is no {name}"); continue; }
            void Here(FormattableString what) => wrong($"{name}: {FormattableString.Invariant(what)}");
            try { Invoice(order, new Pdf(path), path, Here); }
            catch (InvalidDataException fault) { Here($"{fault.Message}"); }
        }
    }

    static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : null;

    static void Invoice(JsonElement order, Pdf pdf, string path, Action<FormattableString> wrong)
    {
        string number = Text(order, "number")!, title = $"Rechnung {number}";
        for (int n = 1; n <= pdf.Pages.Count; n++)
            if (!Look.Near(pdf.Pages[n - 1].Width, 595.28) || !Look.Near(pdf.Pages[n - 1].Height, 841.89)) wrong($"page {n} is {pdf.Pages[n - 1].Width:0} by {pdf.Pages[n - 1].Height:0} points, not A4");

        // Everything before the table, one beneath the other on the first page.
        var first = pdf.Pages[0];
        var customer = order.GetProperty("customer");
        string[] address = [.. new[] { Text(customer, "company"), Text(customer, "contact"), Text(customer, "street"), $"{Text(customer, "postalCode")} {Text(customer, "city")}" }.OfType<string>()];
        double top = double.NegativeInfinity;
        var places = new List<Word>();
        foreach (string line in address)
            if (Next(line) is { } box) places.Add(box); else wrong($"'{line}' of the address is not in its place");
        if (places.Count == address.Length)
        {
            // The street and the town are always there, so the distance between them is that of two lines.
            double usual = places[^1].Top - places[^2].Top;
            if (places[1].Top - places[0].Top > usual * 1.7) wrong($"there is an empty line between the company and {(address.Length == 3 ? "the street" : "the contact person")}");
        }
        if (Next(title) is null) wrong($"there is no heading '{title}' beneath the address");
        var date = DateOnly.Parse(Text(order, "date")!, CultureInfo.InvariantCulture);
        string day = $"Datum: {date.Day:00}.{date.Month:00}.{date.Year}";
        if (Next(day) is null) wrong($"beneath the heading, not '{day}'");
        if (Text(order, "customerReference") is { } reference) { if (Next("Ihr Zeichen: " + reference) is null) wrong($"there is no 'Ihr Zeichen: {reference}'"); }
        else Not("Ihr Zeichen:");

        var lines = order.GetProperty("lines").EnumerateArray().ToList();
        (int Page, double Bottom) end = lines.Count > 0 ? Lines(lines, pdf, wrong) : (1, top);
        string[] sums = ["Zwischensumme", "Rabatt", "Gesamtbetrag"];
        if (lines.Count == 0)
        {
            if (Next("Keine Positionen") is null) wrong($"there is no 'Keine Positionen'");
            foreach (string name in sums.Append("Einzelpreis")) Not(name);
        }
        else end = Sums(order, lines, pdf, end, wrong);

        if (Text(order, "note") is { } note)
        {
            if (!pdf.Pages.Skip(end.Page - 1).Select((page, n) => page.Locate("Hinweis: " + note).Any(box => n > 0 || box.Top > end.Bottom - 1)).Any(there => there)) wrong($"there is no 'Hinweis: {note}' at the end");
        }
        else Not("Hinweis:");

        for (int n = 1; n <= pdf.Pages.Count; n++)
        {
            string foot = $"{title}, Seite {n} von {pdf.Pages.Count}";
            if (!pdf.Pages[n - 1].Locate(foot).Any(box => box.Top > pdf.Pages[n - 1].Height * 0.85)) wrong($"page {n}: at the bottom, not '{foot}'");
        }
        Look.Faults(pdf, path, wrong);

        // The next text further down on the first page. The footer has the title too, and is not what is looked for.
        Word? Next(string text)
        {
            var box = first.Locate(text).Where(box => box.Top > top + 1 && box.Top < first.Height * 0.85).MinBy(box => box.Top);
            if (box is not null) top = box.Top;
            return box;
        }
        void Not(string text)
        {
            if (pdf.Pages.Any(page => page.Locate(text).Count > 0)) wrong($"'{text}', which this order does not have, is there");
        }
    }

    static (int Page, double Bottom) Lines(List<JsonElement> lines, Pdf pdf, Action<FormattableString> wrong)
    {
        var last = (Page: 1, Bottom: 0.0);
        var ends = new List<double>();
        var firsts = new Dictionary<int, Word>();
        for (int n = 1; n <= lines.Count; n++)
        {
            string product = Text(lines[n - 1], "product")!;
            var (quantity, price, rate) = (lines[n - 1].GetProperty("quantity").GetDecimal(), lines[n - 1].GetProperty("unitPrice").GetDecimal(), lines[n - 1].GetProperty("taxRate").GetDecimal());
            var place = Enumerable.Range(last.Page, pdf.Pages.Count - last.Page + 1).SelectMany(page => pdf.Pages[page - 1].Locate(product).Select(box => (Page: page, Box: box)))
                .FirstOrDefault(one => one.Page > last.Page || one.Box.Top > last.Bottom - 2);
            if (place.Box is not { } name) { wrong($"line {n}, '{product}' is missing, not whole or not in its place"); continue; }
            last = (place.Page, name.Bottom);
            firsts.TryAdd(place.Page, name);
            var page = pdf.Pages[place.Page - 1];
            if (page.InRow(name, $"{n}") is not { } position || position.Right > name.Left + 1) wrong($"line {n}: '{n}' does not stand before the product");
            // Each to the right of the one before: a name that runs over its column is over the next value or beyond it.
            double after = name.Right;
            foreach (string value in new[] { quantity.ToString("0.##", German), Money(price), Percent(rate), Money(quantity * price) })
            {
                if (page.InRow(name, value, after) is { } box) after = box.Right;
                else { wrong($"line {n}: '{value}' does not stand in its place"); after = double.NaN; break; }
            }
            if (!double.IsNaN(after)) ends.Add(after);
        }
        if (ends.Count > 0 && ends.Max() - ends.Min() > 1) wrong($"the amounts do not end at one place, but between {ends.Min():0.0} and {ends.Max():0.0}");
        string[] columns = ["Pos.", "Artikel", "Menge", "Einzelpreis", "MwSt.", "Betrag"];
        for (int n = 1; n <= pdf.Pages.Count; n++)
        {
            var page = pdf.Pages[n - 1];
            if (firsts.TryGetValue(n, out var row))
            {
                // A header may be of more than one line, and each name at its top or its bottom.
                double after = double.NegativeInfinity;
                foreach (string column in columns)
                    after = page.Locate(column).Where(box => box.Bottom < row.Top + 2 && box.Top > row.Top - 60 && box.Left > after).MinBy(box => box.Left)?.Left ?? double.NaN;
                if (double.IsNaN(after)) wrong($"page {n}: the column names do not stand above the lines");
            }
            else if (page.Locate("Einzelpreis").Count > 0) wrong($"page {n}: the column names stand there without a line");
        }
        return last;
    }

    static (int Page, double Bottom) Sums(JsonElement order, List<JsonElement> lines, Pdf pdf, (int Page, double Bottom) end, Action<FormattableString> wrong)
    {
        static decimal Amount(JsonElement line) => line.GetProperty("quantity").GetDecimal() * line.GetProperty("unitPrice").GetDecimal();
        static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        decimal sum = lines.Sum(Amount), part = order.TryGetProperty("discount", out var discount) ? discount.GetDecimal() : 0, total = sum * (1 - part);
        var taxes = new List<(string Label, string Amount)>();
        foreach (var rate in lines.GroupBy(line => line.GetProperty("taxRate").GetDecimal()))
        {
            decimal net = rate.Sum(Amount) * (1 - part), tax = net * rate.Key;
            // The data leave no doubt how to round: a discount in whole cents for each rate, and no tax that ends in half a cent.
            if (net != Round(net) || tax * 1000 % 10 == 5 && tax * 1000 % 1 == 0) throw new CannotCheck($"the order {Text(order, "number")} can be rounded in two ways");
            total += Round(tax);
            taxes.Add(($"MwSt. {Percent(rate.Key)}", Money(Round(tax))));
        }
        Line("Zwischensumme", [Money(sum)]);
        if (part > 0) Line($"Rabatt {Percent(part)}", [.. new[] { "-", "- ", "−", "− ", "–", "– ", "" }.Select(sign => sign + Money(sum * part))]);
        else if (pdf.Pages.Any(page => page.Locate("Rabatt").Count > 0)) wrong($"'Rabatt', which this order does not have, is there");
        // The order of the rates was not said.
        var before = end;
        var lowest = end;
        foreach (var (label, amount) in taxes) { end = before; Line(label, [amount]); if (end.Page > lowest.Page || end.Page == lowest.Page && end.Bottom > lowest.Bottom) lowest = end; }
        end = lowest;
        Line("Gesamtbetrag", [Money(total)]);
        return end;

        void Line(string label, string[] amounts)
        {
            for (int n = end.Page; n <= pdf.Pages.Count; n++)
                foreach (var box in pdf.Pages[n - 1].Locate(label).Where(box => n > end.Page || box.Top > end.Bottom - 2))
                    if (amounts.Any(amount => pdf.Pages[n - 1].InRow(box, amount, box.Right) is not null)) { end = (n, box.Bottom); return; }
            wrong($"after the lines, '{label}' does not stand with '{amounts[^1]}'");
        }
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary>The task "existing-update": the new parts of the file, and that every page that was in it is as it was elsewhere.</summary>
static class ExistingUpdateCheck
{
    const string Stamp = "Approved 24 March 2027";

    // The pages that stay, by their place in the file as it was, counted from 0, and which of them are stamped.
    static readonly int[] Kept = [0, 1, 2, 4, 5], Stamped = [0, 2, 4];

    public static void Check(string inputs, string path, Action<FormattableString> wrong)
    {
        var (pdf, old) = (new Pdf(path), new Pdf(Path.Combine(inputs, "membership.pdf")));
        var member = JsonDocument.Parse(File.ReadAllText(Path.Combine(inputs, "member.json"))).RootElement;
        string Of(params string[] names) => names.Aggregate(member, (at, name) => at.GetProperty(name)).ToString();
        static string Info(Pdf one, string name) => one.TextIn(one.Get(one.Trailer, "/Info"), name);
        foreach (string name in new[] { "/Title", "/Author" }) if (Info(pdf, name) != Info(old, name)) wrong($"the {name[1..].ToLowerInvariant()} is '{Info(pdf, name)}'");
        if (pdf.TextIn(pdf.Catalog, "/Lang") != old.TextIn(old.Catalog, "/Lang")) wrong($"the language is '{pdf.TextIn(pdf.Catalog, "/Lang")}'");

        // Which page is which, by its heading: the first words of each page of the old file.
        string[] headings = [.. old.Pages.Select(page => page.Lines()[0].Text)];
        if (pdf.Pages.Count != Kept.Length + 1) wrong($"{pdf.Pages.Count} page(s), not {Kept.Length + 1}");
        int[] places = [.. Kept.Select(n => pdf.Pages.FindIndex(page => page.Lines().Any(line => line.Text == headings[n] && Look.Near(line.Left, old.Pages[n].Lines()[0].Left))))];
        for (int n = 0; n < Kept.Length; n++)
            if (places[n] != n) wrong($"'{headings[Kept[n]]}' does not follow in its place, as page {n + 1}");

        decimal fee = decimal.Parse(Of("subscription", "perMonth"), CultureInfo.InvariantCulture);
        string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
        var born = DateOnly.Parse(Of("person", "birthday"), CultureInfo.InvariantCulture);
        var values = new Dictionary<string, string>
        {
            ["applicant.full_name"] = $"{Of("person", "first")} {Of("person", "last")}", ["applicant.birth"] = born.ToString("d MMMM yyyy", CultureInfo.InvariantCulture),
            ["applicant.street"] = Of("address", "line1"), ["applicant.town"] = $"{Of("address", "zip")} {Of("address", "city")}", ["contact.email"] = Of("mail"),
            ["membership.no"] = Of("id"), ["membership.fee"] = Money(fee), ["office.remarks"] = "Desk 3, received by post",
            ["plan"] = "/" + Of("subscription", "kind").ToLowerInvariant(), ["newsletter"] = "/Yes",
        };
        Form(pdf, old, places[Array.IndexOf(Kept, 1)], values, wrong);

        var (paint, paintOld) = (pdf.Paint(), old.Paint());
        for (int k = 0; k < Kept.Length; k++)
            if (places[k] >= 0) Stays(pdf, old, places[k], Kept[k], headings[Kept[k]], paint[places[k]], paintOld[Kept[k]], wrong);
        Bookmarks(pdf, old, wrong);

        int last = pdf.Pages.Count;
        var added = pdf.Pages[^1];
        // Without a new page the last one is judged already.
        if (places.Contains(last - 1)) return;
        if (!Look.Near(added.Width, 595.28) || !Look.Near(added.Height, 841.89)) wrong($"the new page is {added.Width:0} by {added.Height:0} points, not A4");
        double top = added.Locate("Summary").FirstOrDefault()?.Top ?? double.NaN;
        if (double.IsNaN(top)) wrong($"the heading 'Summary' is not on the last page");
        if (!added.Locate("Item").Any(item => added.InRow(item, "Value", item.Right) is not null)) wrong($"the table has no columns 'Item' and 'Value'");
        var boxes = new List<Word>();
        foreach (var (item, value) in new[] { ("Member number", Of("id")), ("Plan", Of("subscription", "kind")), ("Monthly fee", Money(fee)), ("Yearly fee", Money(fee * 12)) })
        {
            var box = added.Locate(item).Select(name => added.InRow(name, value, name.Right)).FirstOrDefault(box => box is not null);
            if (box is null) wrong($"'{item}' does not stand with '{value}'");
            else if (boxes.Count > 0 && box.Top <= boxes[^1].Top) wrong($"'{item}' is not beneath the row before it");
            else boxes.Add(box);
        }
        // Values in a column have an edge or the middle in common.
        bool InLine(Func<Word, double> place) => boxes.Max(place) - boxes.Min(place) < 1.5;
        if (boxes.Count > 1 && !InLine(box => box.Left) && !InLine(box => box.Right) && !InLine(box => box.Left + box.Right)) wrong($"the values do not stand in a column");
        Look.Faults(pdf, path, wrong, firstPage: last);
    }

    static List<JsonElement> Fields(Pdf pdf) => [.. pdf.Json.GetProperty("acroform").GetProperty("fields").EnumerateArray()];

    static void Form(Pdf pdf, Pdf old, int page, Dictionary<string, string> values, Action<FormattableString> wrong)
    {
        static string Name(JsonElement field) => field.GetProperty("fullname").GetString()!;
        var fields = Fields(pdf);
        if (!fields.Select(Name).Order().SequenceEqual(Fields(old).Select(Name).Order())) { wrong($"the fields of the form are no longer the same"); return; }
        foreach (var field in fields)
        {
            // qpdf writes "u:" before a text, and "b:" before the bytes of a short one with much that is not ASCII.
            string holds = field.GetProperty("value").ValueKind == JsonValueKind.String ? field.GetProperty("value").GetString()! : "";
            if (holds.StartsWith("b:")) holds = Encoding.Latin1.GetString(Convert.FromHexString(holds[2..]));
            if (holds.StartsWith("u:")) holds = holds[2..];
            if (holds != values[Name(field)]) wrong($"field {Name(field)} holds '{holds}', not '{values[Name(field)]}'");
            if (field.GetProperty("fieldflags").GetInt32() != Fields(old).First(one => Name(one) == Name(field)).GetProperty("fieldflags").GetInt32()) wrong($"field {Name(field)} is read-only, or was changed in another way");
        }
        if (page < 0) return;
        // And the page shows it: the text in its field, a mark in the box where the empty form has none.
        var (now, before) = (pdf.Paint()[page], old.Paint()[1]);
        foreach (var (name, on, box) in Widgets(old))
        {
            if (on is null)
            {
                if (!pdf.Pages[page].Locate(values[name]).Any(text => text.Left >= box.Left - 1 && text.Right <= box.Right + 1 && text.Top >= box.Top - 3 && text.Bottom <= box.Bottom + 3)) wrong($"field {name}: the page does not show '{values[name]}'");
                continue;
            }
            int changed = 0, all = 0;
            for (int y = (int)box.Top + 2; y < box.Bottom - 2; y++)
                for (int x = (int)box.Left + 2; x < box.Right - 2; x++, all++)
                    if (Math.Abs(before(x, y) - now(x, y)) > 150) changed++;
            if (changed > all / 20 != (values[name] == on)) wrong($"field {name}: the page shows the mark of '{on}' {(changed > all / 20 ? "" : "not ")}on");
        }
    }

    // The fields of the second page of the old file: the name, what a button stands for, and its place from the top.
    static IEnumerable<(string Name, string? On, Word Box)> Widgets(Pdf old)
    {
        foreach (var field in Fields(old))
        {
            var annotation = old.Dictionaries().First(one => one.TryGetProperty("/Rect", out _) && old.TextIn(one, "/Subtype") == "/Widget" && one.GetRawText() == Object(old, field.GetProperty("annotation").GetProperty("object").GetString()!).GetRawText());
            double[] at = [.. annotation.GetProperty("/Rect").EnumerateArray().Select(number => number.GetDouble())];
            string? on = annotation.TryGetProperty("/AS", out _) ? old.Get(old.Get(annotation, "/AP"), "/N").EnumerateObject().First(state => state.Name != "/Off").Name : null;
            yield return (field.GetProperty("fullname").GetString()!, on, new Word("", at[0], old.Pages[1].Height - at[3], at[2], old.Pages[1].Height - at[1]));
        }
    }

    static JsonElement Object(Pdf pdf, string reference) => pdf.Json.GetProperty("qpdf")[1].GetProperty("obj:" + reference).GetProperty("value");

    static void Stays(Pdf pdf, Pdf old, int place, int number, string heading, Func<int, int, int> paint, Func<int, int, int> paintOld, Action<FormattableString> wrong)
    {
        var (page, was) = (pdf.Pages[place], old.Pages[number]);
        if (!Look.Near(page.Width, was.Width) || !Look.Near(page.Height, was.Height)) { wrong($"'{heading}' is no longer {was.Width:0} by {was.Height:0} points"); return; }
        var free = new List<Word>();
        if (number == 1) free.AddRange(Widgets(old).Select(one => one.Box));
        if (Stamped.Contains(number))
        {
            var stamps = page.Locate(Stamp);
            if (stamps.Count != 1) wrong($"'{heading}': '{Stamp}' is there {stamps.Count} times");
            else
            {
                if (!Look.Near(stamps[0].Right, page.Width - 36, 2)) wrong($"'{heading}': '{Stamp}' ends {page.Width - stamps[0].Right:0} points from the right edge, not 36");
                // The box of a word starts some points above its letters, more of them for a large font.
                if (stamps[0].Top is < 22 or > 42) wrong($"'{heading}': '{Stamp}' starts {stamps[0].Top:0} points from the top edge, not 36");
                free.AddRange(stamps);
            }
        }
        bool Free(double x, double y) => free.Any(box => x >= box.Left - 4 && x <= box.Right + 4 && y >= box.Top - 4 && y <= box.Bottom + 4);
        bool Same(Word one, Word other) => one.Text == other.Text && Look.Near(one.Left, other.Left) && Look.Near(one.Top, other.Top);
        var (theirs, ours) = (was.Words.Where(word => !Free(word.Left + 1, word.Top + 5)).ToList(), page.Words.Where(word => !Free(word.Left + 1, word.Top + 5)).ToList());
        if (theirs.FirstOrDefault(word => !ours.Any(other => Same(word, other))) is { } gone) wrong($"'{heading}': '{gone.Text}' is gone, or has moved");
        if (ours.FirstOrDefault(word => !theirs.Any(other => Same(word, other))) is { } added) wrong($"'{heading}': '{added.Text}' is new on it");

        // Pictures, lines and colors: PDFBox paints both, so what was left alone is the same but for a few points.
        int changed = 0;
        for (int y = 0; y < (int)page.Height; y++)
            for (int x = 0; x < (int)page.Width; x++)
                if (Math.Abs(paint(x, y) - paintOld(x, y)) > 60 && !Free(x, y)) changed++;
        if (changed > 20) wrong($"'{heading}' looks different in {changed} points");

        // Where its links lead: to a page by its heading, or to an address.
        var (links, linksOld) = (Links(pdf, page), Links(old, was));
        if (!links.SequenceEqual(linksOld)) wrong($"'{heading}': its links lead to '{string.Join(", ", links)}', not to '{string.Join(", ", linksOld)}'");
    }

    static List<string> Links(Pdf pdf, Page page)
    {
        var links = new List<string>();
        if (pdf.Get(page.Dictionary, "/Annots") is not { ValueKind: JsonValueKind.Array } annotations) return links;
        foreach (var item in annotations.EnumerateArray())
        {
            var link = item.ValueKind == JsonValueKind.String ? Object(pdf, item.GetString()!) : item;
            if (pdf.TextIn(link, "/Subtype") != "/Link") continue;
            var action = pdf.Get(link, "/A");
            var target = pdf.Get(link, "/Dest") is { ValueKind: JsonValueKind.Array } direct ? direct : pdf.Get(action, "/D");
            links.Add(target.ValueKind == JsonValueKind.Array ? "page " + HeadingOf(pdf, target[0].GetString()) : pdf.TextIn(action, "/URI"));
        }
        links.Sort(StringComparer.Ordinal);
        return links;
    }

    static string HeadingOf(Pdf pdf, string? reference)
    {
        int page = pdf.Json.GetProperty("pages").EnumerateArray().ToList().FindIndex(one => one.GetProperty("object").GetString() == reference);
        // A stamp stands above the heading, and may be on a line with nothing else.
        return page < 0 ? "no page" : pdf.Pages[page].Lines().Select(line => line.Text).FirstOrDefault(line => line != Stamp) ?? "an empty page";
    }

    static void Bookmarks(Pdf pdf, Pdf old, Action<FormattableString> wrong)
    {
        // Each with the page it leads to, by its heading; one in brackets after the one it is beneath.
        static string Tree(Pdf one, JsonElement items, Func<string, bool> leaves) => string.Join(", ", items.EnumerateArray().Where(item => leaves(item.GetProperty("title").GetString()!)).Select(item =>
            $"{item.GetProperty("title").GetString()} to {(item.GetProperty("destpageposfrom1") is { ValueKind: JsonValueKind.Number } page ? HeadingOf(one, one.Json.GetProperty("pages")[page.GetInt32() - 1].GetProperty("object").GetString()) : "no page")}"
            + (item.GetProperty("kids").GetArrayLength() > 0 ? $" ({Tree(one, item.GetProperty("kids"), leaves)})" : "")));
        string wanted = Tree(old, old.Json.GetProperty("outlines"), title => title != "Fees 2026") + ", Summary to Summary", here = Tree(pdf, pdf.Json.GetProperty("outlines"), _ => true);
        if (here != wanted) wrong($"the bookmarks are '{here}', not '{wanted}'");
    }
}

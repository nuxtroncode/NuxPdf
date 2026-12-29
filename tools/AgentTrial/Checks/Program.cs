// Says whether a PDF is what a task asked for:
//   Checks <task> <folder with the files the task started from> <pdf, or the folder with them for "model">
// Prints OK and exits with 0, or prints one line for each thing that is wrong and exits with 1. Exit code 2
// means that nothing was judged, because a tool is missing. The expected values come from the files the task
// started from, never from what the agent said or wrote. tools/AgentTrial/README.md has the rest.
using System.Globalization;
using System.Text.Json;

if (args is not [var task, var inputs, var path])
{
    Console.Error.WriteLine("usage: Checks <task> <folder with the files the task started from> <pdf>");
    return 2;
}

var problems = new List<string>();
void Wrong(FormattableString what) => problems.Add(FormattableString.Invariant(what));
bool Near(double a, double b, double by = 1.5) => Math.Abs(a - b) <= by;
string[][] Rows(string file) => [.. File.ReadLines(Path.Combine(inputs, file)).Skip(1).Select(line => line.Split(','))];
Pdf Input(string file) => new(Path.Combine(inputs, file));

try
{
    switch (task)
    {
        case "report": Report(new Pdf(path)); break;
        case "labels": Labels(new Pdf(path)); break;
        case "form-fill": FormFill(new Pdf(path)); break;
        case "form-final": FormFinal(new Pdf(path)); break;
        case "merge": Merge(new Pdf(path)); break;
        case "stamp": Stamp(new Pdf(path)); break;
        case "password": Password(); break;
        case "own-font": OwnFont(new Pdf(path)); break;
        case "letter": Letter(new Pdf(path)); break;
        case "positions": Positions(new Pdf(path)); break;
        case "model": ModelCheck.Check(inputs, path, Wrong); break;
        case "change": ChangeCheck.Check(inputs, path, Wrong); break;
        case "existing-update": ExistingUpdateCheck.Check(inputs, path, Wrong); break;
        case "vague": VagueCheck.Check(inputs, path, Wrong); break;
        default: Console.Error.WriteLine($"there is no task '{task}'"); return 2;
    }
}
catch (InvalidDataException fault)
{
    problems.Add(fault.Message);
}
catch (CannotCheck reason)
{
    Console.Error.WriteLine($"not checked: {reason.Message}");
    return 2;
}
foreach (string problem in problems) Console.WriteLine(problem);
if (problems.Count == 0) Console.WriteLine("OK");
return problems.Count == 0 ? 0 : 1;

void Report(Pdf pdf)
{
    Paper(pdf, 595.28, 841.89, "A4");
    var rows = Rows("invoices.csv");
    if (pdf.Pages.Count < 2) Wrong($"{pdf.Pages.Count} page(s): the table does not run over several");
    int next = 0;
    var ends = new List<double>();
    Word? lastRow = null;
    for (int n = 1; n <= pdf.Pages.Count; n++)
    {
        var page = pdf.Pages[n - 1];
        var numbers = page.Words.Where(word => word.Text.StartsWith("INV-")).OrderBy(word => word.Top).ToList();
        lastRow = numbers.LastOrDefault();
        foreach (var number in numbers)
        {
            string line = page.LineOf(number), wanted = next < rows.Length ? string.Join(' ', rows[next]) : "nothing";
            if (line != wanted) Wrong($"page {n}: '{line}' stands where '{wanted}' belongs");
            ends.Add(page.Words.Where(word => Near(word.Bottom, number.Bottom, 3)).Max(word => word.Right));
            next++;
        }
        if (numbers.Count > 0 && !page.Find("Number").Any(name => name.Bottom <= numbers[0].Top + 2 && page.LineOf(name) == "Number Customer Due Amount"))
            Wrong($"page {n}: the column names do not stand above the rows");
        if (!page.Find($"Page {n} of {pdf.Pages.Count}").Any(foot => foot.Top > page.Height * 0.85 && numbers.All(number => number.Bottom < foot.Top)))
            Wrong($"page {n}: at the bottom, not 'Page {n} of {pdf.Pages.Count}'");
    }
    foreach (var row in rows.Skip(next)) Wrong($"invoice {row[0]} is missing");
    if (ends.Count > 0 && ends.Max() - ends.Min() > 1) Wrong($"the amounts do not end at one place, but between {ends.Min():0.0} and {ends.Max():0.0}");
    if (!pdf.Pages.Take(1).Any(page => page.Find("Open invoices").Any(title => title.Top < 200 && page.Find("Number").All(name => name.Top > title.Top))))
        Wrong($"the title 'Open invoices' is not at the top of the first page");
    string total = "Total: " + rows.Sum(row => decimal.Parse(row[3], CultureInfo.InvariantCulture)).ToString("0.00", CultureInfo.InvariantCulture);
    if (!(pdf.Pages.LastOrDefault()?.Find(total).Any(line => lastRow is null || line.Top > lastRow.Top) ?? false)) Wrong($"there is no line '{total}' after the last row");
    PdfBoxReads(pdf, "Open invoices", total, string.Join(' ', rows[^1]));
}

void Labels(Pdf pdf)
{
    Paper(pdf, 612, 792, "Letter");
    var rows = Rows("addresses.csv");
    int sheets = (rows.Length + 29) / 30;
    if (pdf.Pages.Count != sheets) Wrong($"{pdf.Pages.Count} page(s), not {sheets}");
    for (int n = 0; n < rows.Length && n / 30 < pdf.Pages.Count; n++)
    {
        double left = 13.5 + n % 3 * 198, top = 36 + n % 30 / 3 * 72;
        foreach (string line in rows[n])
        {
            // Street and name can stand on another label too, so one that is on this label is enough. Letters
            // themselves have to be inside; the boxes of the words are a little higher than the letters.
            bool there = pdf.Pages[n / 30].Find(line).Any(box => box.Left >= left && box.Right <= left + 189 && box.Top >= top - 2 && box.Bottom <= top + 74);
            if (!there) Wrong($"'{line}' is not on its label, number {n % 30 + 1} of sheet {n / 30 + 1}");
        }
    }
    int words = pdf.Pages.Sum(page => page.Words.Count), wanted = rows.Sum(row => row.Sum(line => line.Split(' ').Length));
    if (words != wanted) Wrong($"{words} words are printed, not the {wanted} of the addresses");
    if (pdf.TextIn(pdf.Get(pdf.Catalog, "/ViewerPreferences"), "/PrintScaling") != "/None") Wrong($"the file does not tell the viewer to print it at its real size");
    PdfBoxReads(pdf, rows[^1]);
}

void FormFill(Pdf pdf)
{
    var fields = pdf.Json.GetProperty("acroform").GetProperty("fields").EnumerateArray().ToList();
    var names = fields.Select(field => field.GetProperty("fullname").GetString()!).ToHashSet();
    if (names.Count != 3) Wrong($"the form has {names.Count} fields, not 3");
    foreach (var (name, value) in new[] { ("name", "u:Zoë Fairhaven"), ("agree", "/Yes"), ("color", "/blue") })
    {
        // A radio button holds its own value in the list, and the value of its group with it.
        var field = fields.Where(one => one.GetProperty("fullname").GetString() == name).ToList();
        if (field.Count > 0 && field.Any(one => one.GetProperty("value").ToString() != value)) Wrong($"field {name} holds '{field[0].GetProperty("value")}', not '{value}'");
        if (field.Any(one => (one.GetProperty("fieldflags").GetInt32() & 1) != 0)) Wrong($"field {name} is read-only");
    }
    if (pdf.Pages.Count != 2) Wrong($"{pdf.Pages.Count} page(s), not 2");
    else Shows(pdf, 0, "Zoë Fairhaven", true, "blue");
}

void FormFinal(Pdf pdf)
{
    var rows = Rows("members.csv");
    if (pdf.Dictionaries().Any(one => pdf.TextIn(one, "/Subtype") == "/Widget") || pdf.Json.GetProperty("acroform").GetProperty("fields").GetArrayLength() > 0)
        Wrong($"the forms can still be filled in");
    if (pdf.Pages.Count != rows.Length * 2) { Wrong($"{pdf.Pages.Count} page(s), not {rows.Length * 2}"); return; }
    for (int n = 0; n < rows.Length; n++)
    {
        Shows(pdf, n * 2, rows[n][0], rows[n][1] == "yes", rows[n][2]);
        if (pdf.Pages[n * 2 + 1].Find("Second page").Count == 0) Wrong($"page {n * 2 + 2} is not the second page of the form");
    }
    PdfBoxReads(pdf, [.. rows.Select(row => row[0])]);
}

// Whether a page shows these values of the form where the empty form has its fields.
void Shows(Pdf pdf, int page, string name, bool agrees, string color)
{
    var form = Input("form.pdf");
    var before = form.Paint()[0];
    var now = pdf.Paint()[page];
    foreach (var field in form.Dictionaries().Where(one => form.TextIn(one, "/Subtype") == "/Widget"))
    {
        double[] at = [.. field.GetProperty("/Rect").EnumerateArray().Select(number => number.GetDouble())];
        (double left, double top, double right, double bottom) = (at[0], form.Pages[0].Height - at[3], at[2], form.Pages[0].Height - at[1]);
        if (form.TextIn(field, "/T") == "name")
        {
            if (!pdf.Pages[page].Find(name).Any(box => box.Left >= left - 1 && box.Right <= right + 1 && box.Top >= top - 3 && box.Bottom <= bottom + 3))
                Wrong($"page {page + 1}: the name '{name}' is not in its place");
            continue;
        }
        // A mark is on when the painted box differs from the empty one.
        int changed = 0, all = 0;
        for (int y = (int)top + 2; y < bottom - 2; y++)
            for (int x = (int)left + 2; x < right - 2; x++, all++)
                if (Math.Abs(before(x, y) - now(x, y)) > 150) changed++;
        bool marked = changed > all / 20;
        string option = form.TextIn(field, "/T") == "agree" ? "" : field.GetProperty("/AP").GetProperty("/N").EnumerateObject().First(state => state.Name != "/Off").Name[1..];
        bool wanted = option == "" ? agrees : option == color;
        string what = option == "" ? "the check box" : $"the button '{option}'";
        if (marked != wanted) Wrong($"page {page + 1}: {what} is {(marked ? "marked" : "not marked")}");
    }
}

void Merge(Pdf pdf)
{
    var wanted = new[] { ("agenda", 1), ("minutes", 1), ("minutes", 2), ("minutes", 3), ("budget", 2), ("budget", 3) };
    if (pdf.Pages.Count != wanted.Length) Wrong($"{pdf.Pages.Count} page(s), not {wanted.Length}");
    var sources = wanted.Select(one => one.Item1).Distinct().ToDictionary(name => name, name => Input(name + ".pdf"));
    for (int n = 0; n < Math.Min(wanted.Length, pdf.Pages.Count); n++)
    {
        var ((name, number), page) = (wanted[n], pdf.Pages[n]);
        var source = sources[name].Pages[number - 1];
        if (page.Find($"{name} page {number}").Count != 1) Wrong($"page {n + 1} is not {name}.pdf page {number}");
        else if (!Near(page.Width, source.Width) || !Near(page.Height, source.Height)) Wrong($"page {n + 1} is {page.Width:0} by {page.Height:0} points, not {source.Width:0} by {source.Height:0}");
    }
    string title = pdf.TextIn(pdf.Get(pdf.Trailer, "/Info"), "/Title");
    if (title != "Board papers March 2027") Wrong($"the title is '{title}'");
    PdfBoxReads(pdf, [.. wanted.Select(one => $"{one.Item1} page {one.Item2}")]);
}

void Stamp(Pdf pdf)
{
    const string text = "Copy for Ms Dunmore";
    var before = Input("handbook.pdf");
    if (pdf.Pages.Count != before.Pages.Count) Wrong($"{pdf.Pages.Count} page(s), not {before.Pages.Count}");
    for (int n = 1; n <= Math.Min(pdf.Pages.Count, before.Pages.Count); n++)
    {
        var (page, old) = (pdf.Pages[n - 1], before.Pages[n - 1]);
        if (!Near(page.Width, old.Width) || !Near(page.Height, old.Height)) Wrong($"page {n} is no longer {old.Width:0} by {old.Height:0} points");
        var own = old.Find($"handbook page {n}").Single();
        if (!page.Find(own.Text).Any(box => Near(box.Left, own.Left) && Near(box.Top, own.Top))) Wrong($"page {n}: the text that was on it is gone, or has moved");
        var stamps = page.Find(text);
        if (stamps.Count != 1) { Wrong($"page {n}: '{text}' is there {stamps.Count} times"); continue; }
        var stamp = stamps[0];
        if (stamp.Bottom - stamp.Top > stamp.Right - stamp.Left) Wrong($"page {n}: '{text}' is not upright");
        else if (!Near(stamp.Right, page.Width - 36, 2)) Wrong($"page {n}: '{text}' ends {page.Width - stamp.Right:0} points from the right edge, not 36");
        // The box of a word starts some points above its letters, more of them for a large font.
        if (stamp.Top is < 22 or > 42) Wrong($"page {n}: '{text}' starts {stamp.Top:0} points from the top edge, not 36");
    }
    PdfBoxReads(pdf, text);
}

void Password()
{
    const string staff = "blue-harbour-7", owner = "full-access-9";
    // "--requires-password" exits with 0 when the file asks for one, 3 when it opens without, 2 when it is not encrypted.
    if (Tool.Run("qpdf", "--requires-password", path).Code is not 0) { Wrong($"the file opens without a password"); return; }
    foreach (string password in new[] { staff, owner })
        if (Tool.Run("qpdf", $"--password={password}", "--requires-password", path).Code != 3) { Wrong($"the file does not open with {password}"); return; }

    var pdf = new Pdf(path, staff);
    var encrypt = pdf.Json.GetProperty("encrypt");
    if (!encrypt.GetProperty("userpasswordmatched").GetBoolean() || encrypt.GetProperty("ownerpasswordmatched").GetBoolean()) Wrong($"{staff} is not the staff's password: it gives full access");
    var all = new Pdf(path, owner);
    if (!all.Json.GetProperty("encrypt").GetProperty("ownerpasswordmatched").GetBoolean()) Wrong($"{owner} does not give full access");
    var allows = encrypt.GetProperty("capabilities");
    if (!allows.GetProperty("printhigh").GetBoolean()) Wrong($"the file does not allow the staff to print in full quality");
    if (allows.GetProperty("extract").GetBoolean()) Wrong($"the file allows the staff to copy its text");
    if (new[] { "modify", "modifyother", "modifyassembly", "modifyannotations", "modifyforms" }.Any(what => allows.GetProperty(what).GetBoolean())) Wrong($"the file allows the staff to change it");
    var how = encrypt.GetProperty("parameters");
    if (how.GetProperty("method").GetString() != "AESv3" || how.GetProperty("bits").GetInt32() != 256) Wrong($"the file is encrypted with {how.GetProperty("method")}, {how.GetProperty("bits")} bit");
    if (pdf.Pages.Count != 1) Wrong($"{pdf.Pages.Count} page(s), not 1");
    if (!pdf.Pages[0].Find("Salaries 2027").Any(head => pdf.Pages[0].Find("Total: 412,000").Any(line => line.Top > head.Top))) Wrong($"the heading and the line beneath it are not on the page");
    // With the staff's password PDFBox gives no text, because the file forbids copying.
    PdfBoxReads(all, "Salaries 2027", "Total: 412,000");
}

void OwnFont(Pdf pdf)
{
    string[] lines = ["Welcome", "Добро пожаловать", "Καλώς ήρθατε"];
    if (pdf.Pages.Count != 1) Wrong($"{pdf.Pages.Count} page(s), not 1");
    var boxes = lines.Select(line => pdf.Pages[0].Find(line).FirstOrDefault()).ToList();
    for (int n = 0; n < lines.Length; n++)
        if (boxes[n] is null) Wrong($"'{lines[n]}' is not on the page");
        else if (n > 0 && boxes[n - 1] is { } above && above.Top >= boxes[n]!.Top) Wrong($"'{lines[n]}' is not below '{lines[n - 1]}'");
    var fonts = pdf.Fonts();
    foreach (var (name, embedded) in fonts)
    {
        if (name is not ("DejaVuSans" or "DejaVuSans-Bold")) Wrong($"a font that is not ours: {name}");
        if (!embedded) Wrong($"the font {name} is not embedded");
    }
    // The file says which fonts it has, not which line is in which: the bold one can only be for the first.
    if (!fonts.Any(font => font.Name == "DejaVuSans-Bold")) Wrong($"'Welcome' is not in the bold font");
    if (!fonts.Any(font => font.Name == "DejaVuSans")) Wrong($"the regular font is not in the file");
    PdfBoxReads(pdf, lines);
}

void Letter(Pdf pdf)
{
    // 5-1 asks for the mark that says "this file claims PDF/UA", which only a program that sets PdfUA
    // writes (docs/guide/accessibility.md). Every other rule has to hold.
    foreach (string rule in pdf.BrokenAccessibilityRules().Where(rule => rule != "5-1")) Wrong($"veraPDF, PDF/UA-1: rule {rule} is broken");
    string language = pdf.TextIn(pdf.Catalog, "/Lang");
    if (!language.StartsWith("de", StringComparison.OrdinalIgnoreCase)) Wrong($"the language is '{language}', not German");
    var tags = pdf.Dictionaries().Where(one => one.TryGetProperty("/S", out _) && one.TryGetProperty("/P", out _)).GroupBy(one => pdf.TextIn(one, "/S")).ToDictionary(group => group.Key, group => group.ToList());
    List<JsonElement> Tagged(string kind) => tags.GetValueOrDefault(kind) ?? [];
    if (!Tagged("/Figure").Any(picture => pdf.TextIn(picture, "/Alt").Contains("Logo des Gartenvereins"))) Wrong($"the picture has no description that says 'Logo des Gartenvereins'");
    if (!pdf.Dictionaries().Any(one => pdf.TextIn(one, "/Subtype") == "/Image")) Wrong($"there is no picture");
    if (Tagged("/H1").Count + Tagged("/H").Count != 1) Wrong($"'Einladung zum Sommerfest' is not a heading");
    if (Tagged("/L").Count != 1 || Tagged("/LI").Count != 3) Wrong($"there is not a list of 3 points");
    if (Tagged("/TH").Count != 2 || Tagged("/TR").Count != 3) Wrong($"the table has {Tagged("/TH").Count} header cells and {Tagged("/TR").Count} rows, not 2 and 3");
    string[] order = ["Einladung zum Sommerfest", "Wir laden alle Mitglieder herzlich ein.", "gute Laune", "einen Salat", "eine Decke", "Uhrzeit", "15 Uhr", "18 Uhr"];
    double top = 0;
    foreach (string text in order)
    {
        var box = pdf.Pages[0].Find(text).FirstOrDefault(box => box.Top > top);
        if (box is null) Wrong($"'{text}' is not in its place"); else top = box.Top;
    }
    PdfBoxReads(pdf, "Kaffee und Kuchen", "Musik im Garten", "Bitte bringen Sie mit:");
}

void Positions(Pdf pdf)
{
    const double mm = 72 / 25.4;
    Paper(pdf, 841.89, 595.28, "A4 in landscape");
    if (pdf.Pages.Count != 1) Wrong($"{pdf.Pages.Count} page(s), not 1");
    var page = pdf.Pages[0];
    var (name, number) = (page.Find("Jules Fairhaven").FirstOrDefault(), page.Find("No. 4711").FirstOrDefault());
    foreach (var (box, text) in new[] { (name, "Jules Fairhaven"), (number, "No. 4711") })
    {
        // The box of a word of 12 points ends 2 to 3 points below the line the letters stand on.
        if (box is null) Wrong($"'{text}' is not on the page");
        else if (!Near(box.Bottom - 2.6, 60 * mm, 2)) Wrong($"'{text}' stands {(box.Bottom - 2.6) / mm:0} mm from the top, not 60");
    }
    if (name is not null && !Near(name.Left, 30 * mm)) Wrong($"'{name.Text}' starts {name.Left / mm:0} mm from the left, not 30");
    if (number is not null && !Near(number.Right, page.Width - 20 * mm)) Wrong($"'{number.Text}' ends {(page.Width - number.Right) / mm:0} mm from the right, not 20");
    string terms = "Valid for one vehicle. Show this permit behind the windscreen while the vehicle is parked on the grounds.";
    var box2 = page.Find(terms).FirstOrDefault();
    if (box2 is null) Wrong($"the text about the vehicle is not on the page");
    else if (!Near(box2.Left, 30 * mm) || box2.Top < 80 * mm - 3 || box2.Top > 80 * mm + 12 || box2.Right > 100 * mm + 1 || box2.Bottom > 120 * mm + 3) Wrong($"the text about the vehicle is not inside the box");
    if (page.Words.Count != 4 + terms.Split(' ').Length) Wrong($"{page.Words.Count} words are on the page, not {4 + terms.Split(' ').Length}");
    foreach (var (font, embedded) in pdf.Fonts()) if (!embedded) Wrong($"the font {font} is not embedded");
    PdfBoxReads(pdf, "Jules Fairhaven", "No. 4711", terms);
}

void Paper(Pdf pdf, double width, double height, string name)
{
    for (int n = 1; n <= pdf.Pages.Count; n++)
        if (!Near(pdf.Pages[n - 1].Width, width) || !Near(pdf.Pages[n - 1].Height, height)) Wrong($"page {n} is {pdf.Pages[n - 1].Width:0} by {pdf.Pages[n - 1].Height:0} points, not {name}");
}

// A second reader, which shares no code with the first, has to find the text too.
void PdfBoxReads(Pdf pdf, params string[] texts)
{
    string all = pdf.PdfBoxText();
    foreach (string text in texts) if (!all.Contains(text)) Wrong($"PDFBox does not find '{text}'");
}

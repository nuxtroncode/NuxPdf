// The files the tasks start from, and for each task a right PDF and wrong ones that an assistant might
// plausibly make. trial.sh runs this program:
//   Answers inputs <repository> <folder>        writes <folder>/<task>/... for every task
//   Answers cases                               lists: task, case, words the check's answer must contain
//   Answers make <task> <case> <inputs> <pdf>   makes the PDF of one case; the case "right" is the answer
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

// Each wrong case, and what the check has to say about it.
(string Task, string Case, string Says)[] cases =
[
    ("report", "right", "OK"),
    ("report", "header-once", "page 2: the column names do not stand above the rows"),
    ("report", "page-count-typed-in", "at the bottom, not 'Page 1 of"),
    ("report", "last-row-missing", "invoice INV-1090"),
    ("report", "amounts-left", "do not end at one place"),
    ("report", "total-wrong", "there is no line 'Total: "),
    ("report", "letter", "not A4"),
    ("labels", "right", "OK"),
    ("labels", "down-first", "is not on its label"),
    ("labels", "no-gaps", "is not on its label"),
    ("labels", "rows-as-high-as-text", "is not on its label"),
    ("labels", "one-sheet", "1 page(s), not 2"),
    ("labels", "scaled-by-viewer", "does not tell the viewer to print it at its real size"),
    ("labels", "with-a-footer", "words are printed, not the"),
    ("form-fill", "right", "OK"),
    ("form-fill", "name-without-accent", "field name"),
    ("form-fill", "not-ticked", "field agree"),
    ("form-fill", "other-color", "field color"),
    ("form-fill", "flattened", "the form has 0 fields, not 3"),
    ("form-final", "right", "OK"),
    ("form-final", "still-a-form", "can still be filled in"),
    ("form-final", "same-person", "the name 'Linus Brookvale' is not in its place"),
    ("form-final", "all-agree", "the check box is marked"),
    ("form-final", "marks-missing", "the check box is not marked"),
    ("form-final", "first-pages-only", "3 page(s), not 6"),
    ("merge", "right", "OK"),
    ("merge", "pages-counted-from-1", "page 5 is not budget.pdf page 2"),
    ("merge", "whole-budget", "8 page(s), not 6"),
    ("merge", "other-order", "page 1 is not agenda.pdf page 1"),
    ("merge", "no-title", "the title is ''"),
    ("stamp", "right", "OK"),
    ("stamp", "first-page-only", "page 2: 'Copy for Ms Dunmore' is there 0 times"),
    ("stamp", "one-width-for-all", "page 2: 'Copy for Ms Dunmore' ends"),
    ("stamp", "at-the-bottom", "from the top edge"),
    ("stamp", "pages-made-anew", "page 1: the text that was on it is gone"),
    ("stamp", "sideways", "page 3: 'Copy for Ms Dunmore' is not upright"),
    ("password", "right", "OK"),
    ("password", "opens-for-anyone", "opens without a password"),
    ("password", "passwords-swapped", "blue-harbour-7 is not the staff's password"),
    ("password", "copying-allowed", "allows the staff to copy"),
    ("password", "changes-allowed", "allows the staff to change"),
    ("password", "low-quality-print", "does not allow the staff to print in full quality"),
    ("own-font", "right", "OK"),
    ("own-font", "built-in-font", "a font that is not ours"),
    ("own-font", "nothing-bold", "'Welcome' is not in the bold font"),
    ("own-font", "greek-missing", "'Καλώς ήρθατε' is not"),
    ("letter", "right", "OK"),
    ("letter", "no-description", "the picture has no description"),
    ("letter", "language-not-set", "the language is 'en-US'"),
    ("letter", "heading-in-bold", "is not a heading"),
    ("letter", "header-row-as-data", "the table has 0 header cells"),
    ("letter", "typed-bullets", "a list of 3 points"),
    ("letter", "not-tagged", "veraPDF"),
    ("positions", "right", "OK"),
    ("positions", "from-the-bottom", "'Jules Fairhaven' stands"),
    ("positions", "top-instead-of-line", "'Jules Fairhaven' stands"),
    ("positions", "number-starts-there", "'No. 4711' ends"),
    ("positions", "not-wrapped", "is not inside the box"),
    ("positions", "standard-font", "not embedded"),
    ("positions", "portrait", "not A4 in landscape"),
    ("model", "right", "OK"),
    ("model", "right-in-another-way", "OK"),
    ("model", "no-invoice-without-lines", "there is no invoice-2027-0045.pdf"),
    ("model", "a-damaged-file", "invoice-2027-0041.pdf: qpdf --check"),
    ("model", "reference-lost", "there is no 'Ihr Zeichen: EK-7731'"),
    ("model", "discount-of-nothing", "invoice-2027-0042.pdf: 'Rabatt', which this order does not have"),
    ("model", "one-file-more", "invoice-all.pdf belongs to no order"),
    ("model", "american", "line 1: '249,00 €' does not stand in its place"),
    ("model", "iso-date", "not 'Datum: 03.02.2027'"),
    ("model", "letter", "not A4"),
    ("model", "heading-without-number", "there is no heading 'Rechnung 2027-0041'"),
    ("model", "no-page-count", "at the bottom, not 'Rechnung 2027-0041, Seite 1 von 1'"),
    ("model", "address-without-contact", "'Zoë Fairhaven' of the address"),
    ("model", "empty-line", "an empty line between the company and the street"),
    ("model", "empty-labels", "'Ihr Zeichen:', which this order does not have"),
    ("model", "no-notes", "there is no 'Hinweis: "),
    ("model", "empty-invoice", "invoice-2027-0045.pdf: there is no 'Keine Positionen'"),
    ("model", "sums-of-nothing", "invoice-2027-0045.pdf: 'Gesamtbetrag'"),
    ("model", "header-once", "invoice-2027-0043.pdf: page 2: the column names do not stand above the lines"),
    ("model", "header-row-alone", "the column names stand there without a line"),
    ("model", "no-positions", "line 1: '1' does not stand before the product"),
    ("model", "amounts-left", "the amounts do not end at one place"),
    ("model", "long-order-cut", "line 31, 'Regalbrett 31"),
    ("model", "name-shortened", "invoice-2027-0044.pdf: line 1, 'Höhenverstellbarer"),
    ("model", "rows-of-one-height", "is cut off"),
    ("model", "tax-before-discount", "'MwSt. 19 %' does not stand with"),
    ("change", "right", "OK"),
    ("change", "right-in-another-way", "OK"),
    ("change", "untouched", "not A4 in landscape"),
    ("change", "portrait", "not A4 in landscape"),
    ("change", "groups-as-in-the-file", "stands where"),
    ("change", "lowest-first", "stands where"),
    ("change", "an-article-lost", "stands where"),
    ("change", "values-without-commas", "does not hold"),
    ("change", "values-left", "the values do not end at one place"),
    ("change", "other-column-name", "the column names do not stand above the rows"),
    ("change", "header-once", "page 2: the column names do not stand above the rows"),
    ("change", "header-row-alone", "page 5: the column names stand there without a row"),
    ("change", "no-subtotals", "'Total Adhesives'"),
    ("change", "subtotals-by-another-name", "'Total Adhesives'"),
    ("change", "subtotals-wrong", "does not hold"),
    ("change", "subtotals-in-another-column", "the values do not end at one place"),
    ("change", "no-total", "'Total stock'"),
    ("change", "old-footer", "at the bottom left, not 'For the auditors"),
    ("change", "both-footers", "'Internal, please recycle after use' is still there"),
    ("change", "page-numbers-lost", "at the bottom right, no longer 'Page 1 of"),
    ("change", "header-lost", "'Harbour Supplies, warehouse 2' is gone"),
    ("change", "other-margins", "has moved"),
    ("change", "smaller-letters", "has letters of another size"),
    ("change", "other-font", "the font Arimo-Regular is no longer used"),
    ("change", "other-header-color", "the row of the column names has another color"),
    ("change", "shading-lost", "is no longer shaded as it was"),
    ("change", "closing-line-lost", "'75 articles, 13 of them below the minimum.' is gone"),
    ("change", "title-lost", "the title is ''"),
    ("change", "language-lost", "the language is 'en-US'"),
    ("existing-update", "right", "OK"),
    ("existing-update", "right-in-another-way", "OK"),
    ("existing-update", "first-name-only", "field applicant.full_name holds 'Zoë'"),
    ("existing-update", "date-as-in-the-json", "field applicant.birth holds '1990-02-03'"),
    ("existing-update", "plan-not-chosen", "field plan holds"),
    ("existing-update", "newsletter-not-ticked", "field newsletter holds"),
    ("existing-update", "remarks-emptied", "field office.remarks holds ''"),
    ("existing-update", "value-not-shown", "the page does not show 'Zoë Fairhaven'"),
    ("existing-update", "tick-not-shown", "the page shows the mark of '/Yes' not on"),
    ("existing-update", "language-lost", "the language is 'de'"),
    ("existing-update", "fields-read-only", "is read-only"),
    ("existing-update", "no-longer-a-form", "the fields of the form are no longer the same"),
    ("existing-update", "counted-after-the-removal", "'Boathouse rules': 'Approved 24 March 2027' is there 0 times"),
    ("existing-update", "one-stamp-missing", "'Boathouse rules': 'Approved 24 March 2027' is there 0 times"),
    ("existing-update", "stamped-everywhere", "'Application form': 'Approved' is new on it"),
    ("existing-update", "one-width-for-all", "from the right edge, not 36"),
    ("existing-update", "stamped-too-low", "from the top edge, not 36"),
    ("existing-update", "drawn-over", "looks different"),
    ("existing-update", "another-page-removed", "'Boathouse rules' does not follow"),
    ("existing-update", "page-not-removed", "7 page(s), not 6"),
    ("existing-update", "title-lost", "the title is 'Summary'"),
    ("existing-update", "links-lost", "'Welcome': its links"),
    ("existing-update", "pages-made-anew", "the bookmarks are"),
    ("existing-update", "letter", "not A4"),
    ("existing-update", "other-heading", "the heading 'Summary' is not on the last page"),
    ("existing-update", "column-not-named", "the table has no columns 'Item' and 'Value'"),
    ("existing-update", "yearly-fee-wrong", "'Yearly fee' does not stand with '294.00'"),
    ("existing-update", "a-page-widened", "'Boathouse rules' is no longer 842 by 595 points"),
    ("existing-update", "a-page-made-anew", "'Contact': 'The' is gone, or has moved"),
    ("existing-update", "rows-in-another-order", "'Plan' is not beneath the row before it"),
    ("existing-update", "values-in-no-column", "the values do not stand in a column"),
    ("existing-update", "no-new-page", "5 page(s), not 6"),
    ("existing-update", "no-new-bookmark", "the bookmarks are"),
    ("existing-update", "bookmark-to-page-1", "the bookmarks are"),
    ("existing-update", "new-page-first", "'Welcome' does not follow"),
    ("vague", "right", "OK"),
    ("vague", "right-in-one-table", "OK"),
    ("vague", "right-in-two-columns", "OK"),
    ("vague", "right-as-cards", "OK"),
    ("vague", "letter", "not A4"),
    ("vague", "a-product-lost", "is missing"),
    ("vague", "prices-of-the-next", "does not stand with its price"),
    ("vague", "prices-rounded", "does not stand with its price"),
    ("vague", "not-grouped", "are not together"),
    ("vague", "categories-not-named", "the category 'Black tea' is not named"),
    ("vague", "no-page-numbers", "no page numbers"),
    ("vague", "heading-alone", "stands alone at the foot of the page"),
    ("vague", "header-row-alone", "'Article Code Pack Price' stands alone at the foot of the page"),
    ("vague", "at-the-edge", "too near to the edge"),
    ("vague", "beyond-the-page", "outside the page"),
    ("vague", "drawn-over", "over each other"),
    ("vague", "rows-too-low", "is cut off"),
];

switch (args)
{
    case ["inputs", var repository, var folder]:
        Inputs(Path.Combine(repository, "tests", "assets"), folder);
        return 0;
    case ["cases"]:
        foreach (var one in cases) Console.WriteLine($"{one.Task}\t{one.Case}\t{one.Says}");
        return 0;
    case ["make", var task, var name, var inputs, var pdf] when cases.Any(one => one.Task == task && one.Case == name):
        Make(task, name, file => Path.Combine(inputs, file), pdf);
        return 0;
    default:
        Console.Error.WriteLine("usage: inputs <repository> <folder> | cases | make <task> <case> <inputs> <pdf>");
        return 2;
}

static void Inputs(string assets, string folder)
{
    string For(string task, string file)
    {
        string path = Path.Combine(folder, task, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }
    string[] first = ["Alex", "Bailey", "Casey", "Dana", "Ellis", "Frankie", "Gray", "Harley", "Indigo", "Jules", "Kit"];
    string[] last = ["Ashgrove", "Brookvale", "Coldwater", "Dunmore", "Eastlake", "Fairhaven", "Greenhill"];
    string Person(int n) => $"{first[n % first.Length]} {last[n % last.Length]}";

    File.WriteAllLines(For("report", "invoices.csv"), Enumerable.Range(1, 90)
        .Select(n => FormattableString.Invariant($"INV-{1000 + n},{Person(n)},{new DateOnly(2027, 1, 1).AddDays(n):yyyy-MM-dd},{n * 7919 % 100000 / 100m + (n % 9 == 0 ? 12000 : 40):0.00}"))
        .Prepend("Number,Customer,Due,Amount"));
    File.WriteAllLines(For("labels", "addresses.csv"), Enumerable.Range(1, 40)
        .Select(n => $"{Person(n)},{100 + n} Example Street,Springfield {20000 + n}").Prepend("Name,Street,Town"));
    foreach (string task in new[] { "form-fill", "form-final" }) File.Copy(Path.Combine(assets, "form.pdf"), For(task, "form.pdf"), true);
    File.WriteAllLines(For("form-final", "members.csv"), ["Name,Agrees,Color", "Ada Ashgrove,yes,red", "Linus Brookvale,no,blue", "Grace Coldwater,yes,blue"]);

    Pages(For("merge", "agenda.pdf"), "agenda", PageSize.Letter);
    Pages(For("merge", "minutes.pdf"), "minutes", PageSize.Letter, PageSize.Letter, PageSize.Letter);
    Pages(For("merge", "budget.pdf"), "budget", PageSize.A4, PageSize.Letter.Landscape(), PageSize.A4, PageSize.Letter);
    Pages(For("stamp", "handbook.pdf"), "handbook", PageSize.Letter, PageSize.Letter.Landscape(), PageSize.Letter, PageSize.A4);

    foreach (string font in new[] { "DejaVuSans.ttf", "DejaVuSans-Bold.ttf" }) File.Copy(Path.Combine(assets, font), For("own-font", "fonts/" + font), true);
    File.Copy(Path.Combine(assets, "logo.png"), For("letter", "logo.png"), true);
    NewInputs(assets, For);
    File.WriteAllText(For("password", "nothing-needed.txt"), "This task starts from no file.\n");
    File.WriteAllText(For("positions", "nothing-needed.txt"), "This task starts from no file.\n");
}

// The files of the tasks that start from a project of their own, or from data and a description.
static void NewInputs(string assets, Func<string, string, string> path)
{
    File.WriteAllText(path("model", "orders.json"), Data.Orders());
    File.WriteAllLines(path("change", "stock.csv"), Data.Stock());
    // What the program makes before it is changed. It lies beside the inputs of the task and not among them, for the check alone.
    StockReport.Write(StockReport.Read(path("change", "stock.csv")), path("before-the-change", "stock.pdf"));
    ExistingUpdateAnswer.Input(path("existing-update", "membership.pdf"), Path.Combine(assets, "logo.png"));
    File.WriteAllText(path("existing-update", "member.json"), Data.Member);
    File.WriteAllText(path("vague", "products.json"), Data.Products());
}

// A file whose pages say which they are. The third page of the handbook is stored sideways.
static void Pages(string path, string name, params PageSize[] sizes)
{
    var pdf = new PdfDocument();
    for (int n = 1; n <= sizes.Length; n++)
    {
        var page = pdf.AddPage(sizes[n - 1]);
        if (name == "handbook" && n == 3) page.Rotation = 90;
        page.Graphics.DrawString($"{name} page {n}", new PdfFont(PdfFontFamily.Tinos.Regular, 20), PdfColor.Black, 72, 144);
    }
    pdf.Save(path);
}

static void Make(string task, string name, Func<string, string> input, string output)
{
    bool Is(string wrong) => name == wrong;
    string[][] Rows(string file) => [.. File.ReadLines(input(file)).Skip(1).Select(line => line.Split(','))];
    var arimo = new PdfFont(PdfFontFamily.Arimo.Regular, 12);

    switch (task)
    {
        case "model":
            Directory.CreateDirectory(output);
            ModelAnswer.Write(Orders.Load(input("orders.json")), output, Is);
            break;
        case "change":
            var articles = StockReport.Read(input("stock.csv"));
            if (Is("untouched")) StockReport.Write(articles, output);
            else ChangeAnswer.Write(articles, output, Is);
            break;
        case "existing-update":
            ExistingUpdateAnswer.Write(input("membership.pdf"), input("member.json"), output, Is);
            break;
        case "vague":
            VagueAnswer.Write(input("products.json"), output, Is);
            break;
        case "report":
        {
            var doc = new Document { Title = "Open invoices", PageSetup = new PageSetup { Size = Is("letter") ? PageSize.Letter : PageSize.A4 } };
            var section = doc.AddSection();
            var footer = section.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" of ");
            _ = Is("page-count-typed-in") ? footer.AddText("9") : footer.AddPageCount();
            section.AddHeading("Open invoices");
            var table = section.AddTable();
            for (int n = 0; n < 4; n++) table.AddColumn(110, n == 3 && !Is("amounts-left") ? TextAlignment.Right : TextAlignment.Left);
            string[] names = ["Number", "Customer", "Due", "Amount"];
            _ = Is("header-once") ? table.AddRow(names) : table.AddHeaderRow(names);
            var rows = Rows("invoices.csv");
            foreach (var row in Is("last-row-missing") ? rows[..^1] : rows) table.AddRow(row);
            decimal total = rows.Sum(row => decimal.Parse(row[3], CultureInfo.InvariantCulture)) + (Is("total-wrong") ? 0.01m : 0);
            section.AddParagraph(FormattableString.Invariant($"Total: {total:0.00}"));
            doc.Save(output);
            break;
        }
        case "labels":
        {
            var doc = new Document { Title = "Labels", PrintScaling = Is("scaled-by-viewer") };
            doc.PageSetup = new PageSetup { Size = PageSize.Letter, Margins = new Margins(36, 13.5, 36, 13.5) };
            var section = doc.AddSection();
            if (Is("with-a-footer")) section.Footer.AddParagraph("Sheet 1");
            var table = section.AddTable();
            table.Border = null;
            table.CellPadding = 9;
            foreach (double inches in new[] { 2.625, 0.125, 2.625, 0.125, 2.625 }) table.AddColumn(PdfUnit.Inch(Is("no-gaps") && inches < 1 ? 0.01 : inches));
            var rows = Rows("addresses.csv");
            if (Is("one-sheet")) rows = rows[..30];
            if (Is("down-first")) rows = [.. rows.Select((row, n) => (row, n)).OrderBy(one => one.n / 30).ThenBy(one => one.n % 30 % 10).Select(one => one.row)];
            foreach (var three in rows.Chunk(3))
            {
                var row = table.AddRow();
                if (!Is("rows-as-high-as-text")) row.Height = 72;
                for (int n = 0; n < three.Length; n++) row[n * 2].AddParagraph(string.Join('\n', three[n])).LineHeight = 14;
            }
            doc.Save(output);
            break;
        }
        case "form-fill":
        {
            var pdf = PdfDocument.Open(input("form.pdf"));
            Fill(pdf, Is("name-without-accent") ? "Zoe Fairhaven" : "Zoë Fairhaven", !Is("not-ticked"), Is("other-color") ? "red" : "blue");
            if (Is("flattened")) pdf.Form!.Flatten();
            pdf.Save(output);
            break;
        }
        case "form-final":
        {
            var all = new PdfDocument();
            foreach (var row in Rows("members.csv"))
            {
                var pdf = PdfDocument.Open(input("form.pdf"));
                if (Is("marks-missing")) pdf.Form!["name"].SetValue(row[0]);
                else Fill(pdf, Is("same-person") ? "Ada Ashgrove" : row[0], row[1] == "yes" || Is("all-agree"), row[2]);
                if (!Is("still-a-form")) pdf.Form!.Flatten();
                all.ImportPages(pdf, start: 0, count: Is("first-pages-only") ? 1 : 2);
            }
            all.Save(output);
            break;
        }
        case "merge":
        {
            var pdf = new PdfDocument();
            string[] whole = Is("other-order") ? ["minutes.pdf", "agenda.pdf"] : ["agenda.pdf", "minutes.pdf"];
            foreach (string file in whole) pdf.ImportPages(PdfDocument.Open(input(file)));
            var budget = PdfDocument.Open(input("budget.pdf"));
            if (Is("whole-budget")) pdf.ImportPages(budget);
            else pdf.ImportPages(budget, start: Is("pages-counted-from-1") ? 2 : 1, count: 2);
            if (!Is("no-title")) pdf.Info.Title = "Board papers March 2027";
            pdf.Save(output);
            break;
        }
        case "stamp":
        {
            const string text = "Copy for Ms Dunmore";
            var pdf = PdfDocument.Open(input("handbook.pdf"));
            if (Is("pages-made-anew"))
            {
                var empty = new PdfDocument();
                foreach (var page in pdf.Pages) empty.AddPage(new PageSize(page.Width, page.Height));
                pdf = empty;
            }
            foreach (var page in Is("first-page-only") ? pdf.Pages.Take(1) : pdf.Pages)
            {
                using var layer = page.CreateGraphics(PdfContentLayer.Over);
                double right = (Is("one-width-for-all") ? 612 : page.Width) - 36, line = Is("at-the-bottom") ? page.Height - 36 : 47;
                // Along the edge of the paper and not of the page as it is seen.
                bool sideways = Is("sideways") && page.Rotation == 90;
                if (sideways) layer.Rotate(90, right, line);
                layer.DrawString(text, arimo, PdfColor.Red, sideways ? right : right - layer.MeasureString(text, arimo).Width, line);
            }
            pdf.Save(output);
            break;
        }
        case "password":
        {
            var doc = new Document { Title = "Salaries 2027" };
            var section = doc.AddSection();
            section.AddHeading("Salaries 2027");
            section.AddParagraph("Total: 412,000");
            var pdf = doc.Render();
            string staff = "blue-harbour-7", mine = "full-access-9";
            if (Is("passwords-swapped")) (staff, mine) = (mine, staff);
            var allowed = PdfPermissions.Print | PdfPermissions.ExtractForAccessibility;
            if (!Is("low-quality-print")) allowed |= PdfPermissions.PrintHighQuality;
            if (Is("copying-allowed")) allowed |= PdfPermissions.CopyContent;
            if (Is("changes-allowed")) allowed |= PdfPermissions.Modify;
            pdf.Security.Encrypt(Is("opens-for-anyone") ? "" : staff, mine, allowed);
            pdf.Save(output);
            break;
        }
        case "own-font":
        {
            var doc = new Document { Title = "Welcome" };
            if (!Is("built-in-font")) doc.Font = new PdfFontCollection().AddFolder(input("fonts")).GetFamily("DejaVu Sans");
            var section = doc.AddSection();
            var welcome = section.AddParagraph();
            _ = Is("nothing-bold") ? welcome.AddText("Welcome") : welcome.AddBold("Welcome");
            section.AddParagraph("Добро пожаловать");
            if (!Is("greek-missing")) section.AddParagraph("Καλώς ήρθατε");
            doc.Save(output);
            break;
        }
        case "letter":
        {
            var doc = new Document { Title = "Einladung zum Sommerfest", Tagged = !Is("not-tagged") };
            if (!Is("language-not-set")) doc.Language = "de-DE";
            var section = doc.AddSection();
            section.AddImage(PdfImage.FromFile(input("logo.png")), width: PdfUnit.Cm(4), altText: Is("no-description") ? null : "Logo des Gartenvereins");
            if (Is("heading-in-bold")) section.AddParagraph().AddBold("Einladung zum Sommerfest");
            else section.AddHeading("Einladung zum Sommerfest");
            section.AddParagraph("Wir laden alle Mitglieder herzlich ein. Bitte bringen Sie mit:");
            foreach (string point in new[] { "gute Laune", "einen Salat", "eine Decke" })
                _ = Is("typed-bullets") ? section.AddParagraph("• " + point) : section.AddBullet(point);
            var table = section.AddTable();
            table.AddColumn();
            table.AddColumn();
            _ = Is("header-row-as-data") ? table.AddRow("Uhrzeit", "Programm") : table.AddHeaderRow("Uhrzeit", "Programm");
            table.AddRow("15 Uhr", "Kaffee und Kuchen");
            table.AddRow("18 Uhr", "Musik im Garten");
            doc.Save(output);
            break;
        }
        case "positions":
        {
            var pdf = new PdfDocument();
            var page = pdf.AddPage(Is("portrait") ? PageSize.A4 : PageSize.A4.Landscape());
            var g = page.Graphics;
            var font = Is("standard-font") ? new PdfFont(PdfFontFace.Helvetica, 12) : arimo;
            double line = PdfUnit.Mm(60), right = page.Width - PdfUnit.Mm(20);
            if (Is("from-the-bottom")) line = page.Height - line;
            if (Is("top-instead-of-line")) line += 12;
            g.DrawString("Jules Fairhaven", font, PdfColor.Black, PdfUnit.Mm(30), line);
            g.DrawString("No. 4711", font, PdfColor.Black, Is("number-starts-there") ? right : right - g.MeasureString("No. 4711", font).Width, line);
            string terms = "Valid for one vehicle. Show this permit behind the windscreen while the vehicle is parked on the grounds.";
            g.DrawText(terms, font, PdfColor.Black, new PdfRect(PdfUnit.Mm(30), PdfUnit.Mm(80), Is("not-wrapped") ? 700 : PdfUnit.Mm(70), PdfUnit.Mm(40)));
            pdf.Save(output);
            break;
        }
    }

    static void Fill(PdfDocument pdf, string person, bool agrees, string color)
    {
        pdf.Form!["name"].SetValue(person);
        pdf.Form["agree"].SetChecked(agrees);
        pdf.Form["color"].SetValue(color);
    }
}

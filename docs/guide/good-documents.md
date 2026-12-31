---
title: Good documents
description: What an invoice, a report, a letter, a price list and other common documents need, and three designed looks in whole programs to start from.
order: 9
---

# Good documents

For a new PDF from a short request: see what its kind needs, then start from one of the [three looks](#three-looks-to-start-from).

## What each kind needs

This is what is usual, not legal advice: what an invoice or a contract has to say differs by country. What the
document needs and the project does not have, such as the sender, stands on the page as a placeholder in square brackets. Leave
the rest out, and tell the user both. Doubts and what you know of the law go into your message, not onto the page. Do not make anything up: only rows marked "Sample" may hold names and prices of your own.

| Kind | What it usually has | Easily forgotten |
|---|---|---|
| Invoice | The word "Invoice", number, date; who sends it and who pays, with addresses; lines with quantity, unit price and amount; net, tax, total; how to pay | The due date, the date of the work or delivery, the seller's tax number, the tax rate beside the tax, the reference to pay with |
| Quote | As an invoice, with the word "Quote" and no request to pay | Until when it is valid, what is not included, a place to sign or say yes |
| Report | Title, period, date; the main figures first; then sections with headings; tables with units | Where the figures come from and as of when, a sentence on what they mean, the figures of the period before, a table of contents from about five pages |
| Letter to many | Sender, address, date, subject, greeting, text, name of the signer; a new page for each | People without an address or a first name, the address where the window of the envelope is, room for a signature |
| Price list, menu | Groups with headings; name, a short description, price at the right edge | The currency, whether tax is included, from when it holds, allergens on a menu, a group kept together on one page |
| Certificate | Landscape, one page; the name as the largest text; what for; date; who gives it | A very long name on one line, a line to sign on, a number to look it up by |
| Packing slip | Order number, date, address to deliver to, items with quantity | No prices and no internal notes; what follows later, the number of parcels |
| Payslip | Employer, employee and number, period, pay date; earnings with hours and rate; gross, each deduction, net pay as the largest figure | The employee's tax or insurance number, a month without pay, a file for each person, no notes of a manager |
| Shift plan, timetable | Landscape, a row for each person and a column for each day; the times of each shift once, above; a table, so that more people go on to the next page | Two shifts on one day, a night that ends the next morning, "Away" without the reason, no phone numbers on a wall |
| Expense claim | Who, what for, from when to when; a row for each receipt with its date and kind; the total | The total is the sum of the rows, also when another was named; what has no receipt; lines for two signatures |
| Labels | The exact size of the sheet and of each label, and nothing else | `PrintScaling = false`, the longest address, a sheet that is partly used, a trial print on plain paper |
| Form to print | A line or a box for each answer, with its label above or before it; what to do with it when it is filled in | Enough room to write by hand (24 points a line), date and signature |
| Form to fill in on screen | A field for each answer, with its label; which are needed, marked with a star; where to send it. See [Make PDF forms](make-forms.md) | `IsRequired = true` beside the star, a drop-down or buttons where the answers are known, a `Description` for a field in a table, a name for each field that a program can use |

## What makes a page look designed

- **One accent color,** for the title and the head of the table: from the logo or the project, or else one that suits the business,
  and not the one of the program you copy. Text on it is white, and everything else is black or dark gray.
- **Three or four sizes of text:** a title of 22 to 28 points, headings of 13 to 15, text of 10 to 11.5, small print of 8.5 or more.
- **Space instead of lines.** Rows with 6 or 7 points of padding, and a thin line or a pale color, not a box around every cell.
- **Rows of one kind look alike.** Where a page has lines to write on, draw the line beneath every row, also beneath one that
  has its value already: a row without its line looks like a mistake.
- **Only what its reader needs.** A paper that leaves the company holds no cost prices, internal numbers or notes.
- **Numbers at the right, text at the left,** each with the head of its column on the same side.
- **The logo at the top,** 80 to 120 points wide. Without a logo, write the name in the accent color. Never draw a logo of your own.
- **Contrast.** Text needs 4.5 to 1 against what is behind it. All text below has it, the small gray one (`#595959`) too. Do
  not say anything by color alone.

## Three looks to start from

Take the look, not the words: put the user's data and texts in. The colors stand at the top of each program:
change them, and check white text on them.

### Clean: invoices, quotes, orders, slips

A logo, the facts side by side, and a table without boxes.

```csharp sample=ACleanBusinessLook
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

// The whole look is in these lines: put your own color here, and every part follows.
var accent = PdfColor.FromHex("#1F5F3B");
var quiet = PdfColor.FromHex("#595959");
var hairline = new PdfPen(PdfColor.FromHex("#D0D5D8"), 0.5);
var label = new TextStyle { FontSize = 8.5, Color = quiet };
var culture = CultureInfo.GetCultureInfo("en-GB");

var work = new List<(string What, string Detail, decimal Hours, decimal Rate)>
{
    ("Brakes", "New pads front and rear, cables replaced", 1.5m, 42m),
    ("Wheels", "Both trued, one spoke replaced at the rear", 1m, 42m),
    ("Gears", "", 0.5m, 42m),
};

var doc = new Document { Title = "Repair order R-1042", Language = "en-GB" };
doc.PageSetup = new PageSetup { Size = PageSize.A4, Margins = new Margins(PdfUnit.Mm(20)) };
doc.Styles.Normal.FontSize = 10;
doc.Styles.Heading1.FontSize = 24;
doc.Styles.Heading1.Color = accent;
var section = doc.AddSection();

// The head: the logo at the left, or the name while there is none, and the address at the right.
var head = section.AddTable();
head.Border = null;
head.CellPadding = 0;
head.AddColumn();
head.AddColumn(200, TextAlignment.Right);
var top = head.AddRow();
if (File.Exists("logo.png")) top[0].AddImage(PdfImage.FromFile("logo.png"), width: 90, altText: "Example Cycles");
else top[0].AddParagraph("Example Cycles").TextStyle = new TextStyle { Bold = true, FontSize = 16, Color = accent };
top[1].AddParagraph("12 Harbour Road\nSpringfield\nrepairs@example.com").TextStyle = label;

section.AddHeading("Repair order").SpaceBefore = 28;

// The facts a reader looks for first, side by side: a small label with its value beneath.
var facts = section.AddTable();
facts.Border = null;
facts.CellPadding = 0;
facts.SpaceAfter = 24;
var values = facts.AddRow();
foreach (var (name, value) in new[] { ("Number", "R-1042"), ("Customer", "Jules Fairhaven"), ("Ready on", "12 March 2027") })
{
    facts.AddColumn();
    var cell = values.AddCell("");
    var small = cell.AddParagraph(name);
    small.TextStyle = label;
    small.SpaceAfter = 2;
    cell.AddParagraph(value).TextStyle = new TextStyle { Bold = true, FontSize = 11 };
}

// No boxes: a colored header row, a thin line beneath each row, and room around the text.
var table = section.AddTable();
table.Border = null;
table.CellPadding = 7;
table.AddColumn();
foreach (double width in new double[] { 55, 75, 85 }) table.AddColumn(width, TextAlignment.Right);
var header = table.AddHeaderRow("Work", "Hours", "Rate", "Amount");
header.Background = accent;
header.TextStyle = new TextStyle { Bold = true, Color = PdfColor.White };
foreach (var (what, detail, hours, rate) in work)
{
    var row = table.AddRow(what, hours.ToString("0.0", culture), Money(rate), Money(hours * rate));
    if (detail != "") row[0].AddParagraph(detail).TextStyle = label;
    foreach (var cell in row.Cells) cell.Borders = new Borders { Bottom = hairline };
}
if (work.Count == 0) table.AddRow().AddCell("No work was needed", columnSpan: 4);
else table.Rows[^1].KeepWithNext = true;     // the total never stands alone on a page

var total = table.AddRow();
total.AddCell("Total", columnSpan: 3).Alignment = TextAlignment.Right;
total.AddCell(Money(work.Sum(line => line.Hours * line.Rate)));
total.TextStyle = new TextStyle { Bold = true, FontSize = 12, Color = accent };

// At the foot of every page, small and gray.
var foot = section.Footer.AddParagraph();
foot.TextStyle = label;
foot.TabStops.Add(TabStop.RightEdge());
foot.AddText("Example Cycles, repair order R-1042").AddTab().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

doc.Save("clean.pdf");
foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);

string Money(decimal amount) => amount.ToString("C2", culture);
```

### Bold: reports, summaries, offers

A band of color across the top of the first page, large figures on cards, and a striped table.

```csharp sample=ABoldReportLook
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

MakeReport("bold.pdf", "The library in spring", "Visits and loans, March to May 2027",
    [("Central", 18240, 9310), ("Harbour", 7415, 4120), ("Mill Lane", 3980, 2655)]);
// A long title, and no figures.
MakeReport("bold-long.pdf", "Sales and service report for the northern region, November 2026", "Visits and loans", []);

static void MakeReport(string file, string title, string period, List<(string Branch, int Visits, int Loans)> visits)
{
    var dark = PdfColor.FromHex("#1B2A41");
    var accent = PdfColor.FromHex("#B3400E");
    var pale = PdfColor.FromHex("#F3F5F8");
    var culture = CultureInfo.GetCultureInfo("en-US");

    var doc = new Document { Title = title, Language = "en-US" };
    doc.PageSetup = new PageSetup { Size = PageSize.Letter, Margins = new Margins(54) };
    doc.Styles.Normal.FontSize = 10.5;
    doc.Styles.Normal.LineSpacing = 1.25;
    doc.Styles.Heading2.Color = accent;
    doc.Styles.Heading2.SpaceBefore = 18;
    var section = doc.AddSection();

    // A band across the top of the first page, from edge to edge of the paper, as high as its text needs.
    double edge = doc.PageSetup.Margins.Left, width = PageSize.Letter.Width - 2 * edge;
    var band = section.AddTextFrame(left: 0, top: 0, width: PageSize.Letter.Width);
    band.HorizontalReference = band.VerticalReference = FrameReference.Page;
    band.Background = dark;
    band.Padding = edge;
    band.TextStyle = new TextStyle { Color = PdfColor.White };
    var heading = band.Content.AddHeading(title);
    heading.TextStyle = new TextStyle { FontSize = 28, Color = PdfColor.White };
    heading.SpaceBefore = 0;
    heading.SpaceAfter = 8;
    band.AddParagraph(period).SpaceAfter = 0;
    // The frame takes no room in the text: leave as much as its two texts need, and a gap.
    section.AddSpacer(edge + Height(title, new PdfFont(PdfFontFamily.Arimo.Bold, 28)) + 8
        + Height(period, new PdfFont(PdfFontFamily.Arimo.Regular, 10.5)) + 22);

    // The figures to remember: large, each on a pale card, with a gap between two cards.
    var cards = section.AddTable();
    cards.Border = null;
    cards.CellPadding = 12;
    var row = cards.AddRow();
    var figures = new[] { ("Visits", visits.Sum(v => v.Visits)), ("Loans", visits.Sum(v => v.Loans)), ("Branches", visits.Count) };
    foreach (var (name, figure) in figures)
    {
        if (cards.Columns.Count > 0)
        {
            cards.AddColumn(12);
            row.AddCell("");
        }
        cards.AddColumn();
        var card = row.AddCell("");
        card.Background = pale;
        var large = card.AddParagraph(figure.ToString("N0", culture));
        large.TextStyle = new TextStyle { Bold = true, FontSize = 22, Color = accent };
        large.SpaceAfter = 0;
        card.AddParagraph(name).SpaceAfter = 0;
    }

    section.AddHeading("What stands out", level: 2);
    // Computed, so that it stays true when the figures change.
    string finding = "No visits were counted.";
    if (visits.Count > 0)
    {
        var busiest = visits.MaxBy(v => v.Visits);
        double share = (double)busiest.Visits / Math.Max(1, visits.Sum(v => v.Visits));
        finding = $"{busiest.Branch} was the busiest branch, with {share.ToString("P0", culture)} of all visits.";
    }
    section.AddParagraph(finding);

    section.AddHeading("By branch", level: 2);
    var table = section.AddTable();
    table.Border = null;
    table.CellPadding = 6;
    table.AddColumn();
    table.AddColumn(90, TextAlignment.Right);
    table.AddColumn(90, TextAlignment.Right);
    var header = table.AddHeaderRow("Branch", "Visits", "Loans");
    header.Background = dark;
    header.TextStyle = new TextStyle { Bold = true, Color = PdfColor.White };
    foreach (var (branch, count, loans) in visits)
    {
        // Every other row is pale, which leads the eye along a long row.
        bool even = table.Rows.Count % 2 == 0;
        var line = table.AddRow(branch, count.ToString("N0", culture), loans.ToString("N0", culture));
        if (even) line.Background = pale;
    }
    if (visits.Count == 0) table.AddRow().AddCell("No visits were counted", columnSpan: 3);

    var foot = section.Footer.AddParagraph();
    foot.TextStyle = new TextStyle { FontSize = 8.5, Color = PdfColor.FromHex("#595959") };
    foot.TabStops.Add(TabStop.RightEdge());
    foot.AddText(title).AddTab().AddPageNumber().AddText(" / ").AddPageCount();

    doc.Save(file);
    foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);

    // Drawn on a page that is thrown away, a text says how high it is when it is wrapped.
    double Height(string text, PdfFont font) => doc.Styles.Normal.LineSpacing!.Value *
        new PdfDocument().AddPage(PageSize.Letter).Graphics.DrawText(text, font, dark, new PdfRect(0, 0, width, 700));
}
```

### Classic: programs, menus, invitations, certificates

A serif font, everything around the middle, a thin frame on every page, and dots that lead to the right edge.

```csharp sample=AClassicLook
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

MakeProgram("classic.pdf",
[
    ("Before the interval", [("String quartet in G", "Four movements", "19:30"), ("Three songs of the sea", "For voice and piano", "20:05")]),
    ("After the interval", [("Piano trio in D minor", "", "20:50"), ("Dances from the valley", "Arranged for the whole ensemble", "21:25")]),
]);
MakeProgram("classic-empty.pdf", []);

static void MakeProgram(string file, List<(string Part, List<(string Piece, string About, string Time)> Pieces)> evening)
{
    var accent = PdfColor.FromHex("#7A1F2B");
    var quiet = PdfColor.FromHex("#595959");

    var doc = new Document { Title = "An evening of chamber music", Language = "en-GB" };
    doc.PageSetup = new PageSetup { Size = PageSize.A5, Margins = new Margins(PdfUnit.Mm(20)) };
    doc.Font = PdfFontFamily.Tinos;     // the serif family that comes with NuxPdf
    doc.Styles.Normal.FontSize = 11.5;
    doc.Styles.Heading1.FontSize = 22;
    doc.Styles.Heading1.Color = accent;
    doc.Styles.Heading1.Alignment = TextAlignment.Center;
    doc.Styles.Heading2.FontSize = 14;
    doc.Styles.Heading2.Color = accent;
    doc.Styles.Heading2.Alignment = TextAlignment.Center;
    doc.Styles.Heading2.SpaceBefore = 20;
    doc.Styles.Heading2.SpaceAfter = 10;
    var section = doc.AddSection();

    // A thin frame on every page, halfway into the margins. In the header, it repeats.
    double edge = PdfUnit.Mm(10);
    var frame = section.Header.AddTextFrame(edge, edge, PageSize.A5.Width - 2 * edge);
    frame.HorizontalReference = frame.VerticalReference = FrameReference.Page;
    frame.Height = PageSize.A5.Height - 2 * edge;
    frame.Border = new PdfPen(accent, 0.75);

    Centered("Example Valley Music Society", new TextStyle { FontSize = 10, Color = quiet }).SpaceBefore = 14;
    section.AddHeading("An evening of chamber music");
    var when = Centered("Saturday, 20 March 2027, in the Old Mill", new TextStyle { Italic = true });
    // A rule beneath, shorter than the text is wide.
    when.Borders = new Borders { Bottom = new PdfPen(accent, 0.75) };
    when.Padding = 12;
    when.LeftIndent = when.RightIndent = 40;

    if (evening.Count == 0) Centered("The program is not known yet.", new TextStyle()).SpaceBefore = 20;
    foreach (var (part, pieces) in evening)
    {
        section.AddHeading(part, level: 2);
        foreach (var (piece, about, time) in pieces)
        {
            // Dots lead from the name to what belongs to it at the right edge.
            var line = section.AddParagraph();
            line.TabStops.Add(TabStop.RightEdge(TabLeader.Dots));
            line.AddBold(piece).AddTab().AddText(time);
            line.SpaceAfter = about == "" ? 10 : 1;
            if (about == "") continue;
            line.KeepWithNext = true;
            var note = section.AddParagraph(about);
            note.TextStyle = new TextStyle { Italic = true, FontSize = 10, Color = quiet };
            note.SpaceAfter = 10;
        }
    }

    doc.Save(file);
    foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);

    Paragraph Centered(string text, TextStyle style)
    {
        var paragraph = section.AddParagraph(text);
        paragraph.Alignment = TextAlignment.Center;
        paragraph.TextStyle = style;
        return paragraph;
    }
}
```

## Not supported

- There are no ready-made themes to choose by name: a look is code, as above, in your project.
- A box can have [round corners and a gradient](tables.md#round-corners-and-gradients) from left to right, but no shadow. Text does not flow around a picture.

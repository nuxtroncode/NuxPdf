---
title: Describe your PDF
description: Describe the PDF you want to the AI assistant in your project, and it writes the C# with NuxPdf. What a good description holds, with three to copy.
order: 7
---

# Describe your PDF

You describe a PDF, with which of your data goes where. The AI coding assistant that works in your
project writes the C# for it, and the program is yours to read, change and test. NuxPdf itself contains no
AI: it is the library that the program calls, and the guide in its package is written for assistants too.
To write the program yourself, see [Getting started](getting-started.md#or-write-it-yourself).

**Tested with Claude and OpenAI Codex on real jobs:** reports, invoices, labels, forms, merges, letters. The installed package was
all they had to learn from. An assistant can be wrong, so look at the PDF, and try the program with your own data.

## Three steps

1. Install the package in your project:

```text
dotnet add package NuxPdf --prerelease
```

2. Copy this line into your project, once, so that your assistant uses NuxPdf and reads its guide:

```text
PDFs in this project are made in C# with the NuGet package NuxPdf. Before you make or change one, read AGENTS.md and docs/guide/ai-assistants.md in the package folder: ~/.nuget/packages/nuxpdf/<version>/
```

Claude Code reads `CLAUDE.md` and Codex reads `AGENTS.md`, both in the folder of your project: put the line into the file of
your assistant, or into both. On Windows, `~` is your user folder, such as `C:\Users\Ada`. Leave `<version>` as
it is written. If your packages are in another folder, `dotnet nuget locals global-packages --list` prints which. You add the line
yourself: NuxPdf writes nothing into your project.

Or copy the skill that lies in the package, in place of the line: the folder `skills/nuxpdf` of the package folder, to
`.claude/skills/nuxpdf` in your project for Claude Code, or to `.agents/skills/nuxpdf` for Codex. You copy it yourself: having the
package does not load the skill.

3. Describe the PDF to your assistant:

> Use NuxPdf to write a method that makes a PDF with a table with four rows: our four offices, with name, city and phone number.

The guide for assistants is in the folder of your NuGet packages, outside the project. If your assistant asks for
permission to read there, allow it.

**A short request is enough to begin,** such as "I need our price list as a PDF". The assistant decides the paper and the look, and
asks or marks what it does not know. With the line or the skill in the project, it knows to use
NuxPdf for it. The more you say, the less is assumed.

In place of the line you can tell your assistant once, and later requests need no name, also in a new conversation:

> Make PDFs with NuxPdf, in C#, in this project, also when I only ask for "a PDF". Leave the program here. Please remember
> that.

From then on "a nice looking pdf menu for our restaurant" is usually enough. In our tests, Codex wrote the tip into the project's `AGENTS.md`, where
it is for everyone who works on the project. Claude Code kept it in its own memory, for you on this computer only.

## What to say

The assistant decides whatever you leave out, or asks. In our trials it had to assume the paper size, the
currency, whether a discount was an amount or a percentage, and whether "bottom right" meant the table or the
page. Read what it says it assumed, and settle such things in the description.

In a project without NuxPdf code yet, name NuxPdf or ask for C# code in this project. Without either, an assistant
sometimes made the PDF with something else on the computer. A change to a program that uses NuxPdf needs neither. Asked
only for a file, an assistant sometimes left no program, also with NuxPdf named: ask for C# code in the project.

| Say | For example |
|---|---|
| That you want the code | "Write a method that makes ...", or "Write it as C# code in this project" |
| Paper, and which way up | A4, margins of 20 mm. Without it the paper goes by the country of the language: Letter for American English, A4 for British |
| The parts, in their order, and where each stands | Heading, address, a table, the total beneath its last column |
| Which data goes where, by the names in your code | The column "Unit price" is `InvoiceLine.UnitPrice` |
| How dates, numbers and money are written | "5 March 2027", pounds with two decimals, as in Britain |
| What is calculated, and how it is rounded | VAT is 20% of the net amount, rounded to the penny. The discount is a percentage |
| What happens with no rows, with nobody to write to, or a value that is missing | One row "Nothing to invoice". No file, and a message. Leave the line out |
| What happens with a very long value | It goes on in a second line |
| What repeats on each page | The column names, and "Page 1 of 2" at the foot |
| The language of the text | British English. A screen reader goes by it |
| Where the program takes the data from, and the name of the file | The class `Invoice`. `invoice-<number>.pdf` |

You have a PDF that looks as it should, or a picture of one? Give it to the assistant in place of the description:
[Rebuild a PDF from an example](rebuild-from-an-example.md).

## Three descriptions to copy

Under each is a program that does what it says. Change the names to those in your project.

### An invoice from your own classes

> Use NuxPdf to write a method that makes a PDF from our class `Invoice`. A4, margins of 20 mm, British English.
> At the top a heading "Invoice" with `Number`, then `Customer` and beneath it `Address`, which can be missing.
> Then "Date:" with `Date`, and "Please pay by" with `Due`, both like "5 March 2027". Without `Due`, write "Due on
> receipt". Then a table of `Lines`: `Description`, `Quantity`, `UnitPrice` and `Amount`, the numbers at the
> right, the column names again on every page. A long description goes on in a second line. Without lines, one row
> "Nothing to invoice". Beneath it the net amount, 20% VAT rounded to the penny, and the total in bold. Money in
> pounds with two decimals. At the foot of every page the number of the invoice at the left, and "Page 1 of 2"
> at the right. Save it as `invoice-<Number>.pdf`. Try it with 46 lines, and with none.

```csharp sample=InvoiceFromYourClasses
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

var day = new DateOnly(2027, 3, 5);
var lines = Enumerable.Range(1, 45).Select(n => new InvoiceLine($"Workshop, day {n}", 1.5m, 480m)).ToList();
lines.Add(new InvoiceLine("Travel to the workshops by train, with the tickets and the seat reservations", 1, 1310.45m));
// One invoice of two pages, and one with no address, no due date and no lines.
MakeInvoice(new Invoice("2027-014", day, day.AddDays(30), "Tillerby Traders", "12 Harbour Road\nSpringfield", lines));
MakeInvoice(new Invoice("2027-015", day, null, "Ada Winter", null, []));

static void MakeInvoice(Invoice invoice)
{
    // Every date and amount is written with this, whatever the language of the computer is.
    var british = CultureInfo.GetCultureInfo("en-GB");
    string Money(decimal amount) => amount.ToString("C2", british);
    string Day(DateOnly date) => date.ToString("d MMMM yyyy", british);

    var doc = new Document { Title = $"Invoice {invoice.Number}", Language = "en-GB" };
    doc.PageSetup = new PageSetup { Size = PageSize.A4, Margins = new Margins(PdfUnit.Mm(20)) };
    var section = doc.AddSection();
    var footer = section.Footer.AddParagraph();
    footer.TabStops.Add(TabStop.RightEdge());
    footer.AddText($"Invoice {invoice.Number}").AddTab();
    footer.AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

    section.AddHeading($"Invoice {invoice.Number}");
    // A value that may be missing: no empty line is left for it.
    section.AddParagraph(invoice.Address is null ? invoice.Customer : $"{invoice.Customer}\n{invoice.Address}");
    section.AddParagraph($"Date: {Day(invoice.Date)}\n" +
        (invoice.Due is { } due ? $"Please pay by {Day(due)}" : "Due on receipt"));

    var table = section.AddTable();
    table.AddColumn();                              // a long description goes on in a second line
    table.AddColumn(60, TextAlignment.Right);
    table.AddColumn(80, TextAlignment.Right);
    table.AddColumn(90, TextAlignment.Right);
    table.AddHeaderRow("Description", "Quantity", "Unit price", "Amount");
    foreach (var line in invoice.Lines)
    {
        table.AddRow(line.Description, line.Quantity.ToString("0.##", british), Money(line.UnitPrice), Money(line.Amount));
    }
    if (invoice.Lines.Count == 0) table.AddRow().AddCell("Nothing to invoice", columnSpan: 4);

    decimal net = invoice.Lines.Sum(line => line.Amount);
    decimal vat = Math.Round(net * 0.20m, 2, MidpointRounding.AwayFromZero);
    AddTotal("Net", net);
    AddTotal("VAT 20%", vat);
    AddTotal("Total", net + vat).TextStyle = new TextStyle { Bold = true };

    doc.Save($"invoice-{invoice.Number}.pdf");
    // What did not fit, and where. Nothing is printed when all is well.
    foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);

    TableRow AddTotal(string name, decimal amount)
    {
        var row = table.AddRow();
        row.AddCell(name, columnSpan: 3).Alignment = TextAlignment.Right;
        row.AddCell(Money(amount));
        return row;
    }
}

// The classes your project has already.
public record Invoice(string Number, DateOnly Date, DateOnly? Due, string Customer, string? Address, List<InvoiceLine> Lines);

public record InvoiceLine(string Description, decimal Quantity, decimal UnitPrice)
{
    public decimal Amount => Math.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);
}
```

### Letters from JSON

> Use NuxPdf to write a program that makes `member-letters.pdf` from `members.json`, with a letter to each member on a page of its own. Letter paper,
> American English. At the top `name`, `street` and `city`, a line for each, with no empty line where one is
> missing. Then "Dear" with the name, and "You have been a member since April 2019. Thank you." from `joined`. When
> `due` is more than 0: "Please pay $45.50 by March 31, 2027." When it is 0 or missing: "Your membership is paid
> for this year." Signed "Example Valley Residents' Association". Stop with an error when a name, a street or a
> date is missing. With no members, make no file and say so.

```json
[
  { "name": "Ada Winter", "street": "1 Mill Lane", "city": "Springfield", "joined": "2019-04-01", "due": 45.5 },
  { "name": "Ben Okafor", "street": "7 High Street", "city": null, "joined": "2024-11-15" }
]
```

```csharp sample=LettersFromJson
using System.Globalization;
using System.Text.Json;
using NuxPdf;
using NuxPdf.Layout;

// Names such as "joined" in the file go to Joined. A name that is missing, or null where the
// record does not allow it, throws a JsonException instead of leaving a gap in the letter.
var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
};
var members = JsonSerializer.Deserialize<List<Member>>(File.ReadAllText("members.json"), options) ?? [];
if (members.Count == 0)
{
    Console.WriteLine("There are no members, so there is no letter.");
    return;
}

var american = CultureInfo.GetCultureInfo("en-US");
var doc = new Document { Title = "Letters to members", Language = "en-US" };
foreach (var member in members)
{
    // Each section starts on a new page.
    var letter = doc.AddSection();
    string?[] address = [member.Name, member.Street, member.City];
    var to = letter.AddParagraph(string.Join("\n", address.Where(line => !string.IsNullOrWhiteSpace(line))));
    to.SpaceAfter = 36;

    letter.AddParagraph($"Dear {member.Name},");
    letter.AddParagraph($"You have been a member since {member.Joined.ToString("MMMM yyyy", american)}. Thank you.");
    letter.AddParagraph(member.Due > 0
        ? $"Please pay {member.Due.ToString("C2", american)} by March 31, 2027."
        : "Your membership is paid for this year.");
    letter.AddParagraph("Example Valley Residents' Association").SpaceBefore = 24;
}

doc.Save("member-letters.pdf");
foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);

// A value with a default may be missing in the file.
public record Member(string Name, string Street, DateOnly Joined, string? City = null, decimal Due = 0);
```

For labels instead of letters, describe the sheet: its size, how many labels across and down, their size and
the gaps. See [Labels and fixed positions](labels-and-fixed-positions.md).

### A form filled in from an object

> Use NuxPdf to write a program that fills in `form.pdf` from our class `Registration`. The field `name` gets `FullName`, `agree` is checked when
> `AcceptsRules` is true, and `color` is "red" for `Team.North` and "blue" for `Team.South`; with no team, choose
> nothing. It stays a form. When a value does not show in full, or the form does not allow it, say so
> and save nothing. Save it as `registration-<Id>.pdf`.

You need not know the names of the fields: ask the assistant to list them first. The program for that is on
[Fill in PDF forms](forms.md#see-what-fields-a-form-has).

```csharp sample=FormFromAnObject
using NuxPdf;

var registration = new Registration(17, "Rosa Winter", AcceptsRules: true, Team.South);

var pdf = PdfDocument.Open("form.pdf");

// On the left the name of a field in the form, on the right what goes into it.
var values = new Dictionary<string, string?>
{
    ["name"] = registration.FullName,
    // A group of radio buttons takes the name of one of its options.
    ["color"] = registration.Team switch { Team.North => "red", Team.South => "blue", _ => null },
};
foreach (var (field, value) in values)
{
    // A name that the form does not have throws KeyNotFoundException, which names it.
    if (value is not null) pdf.Form[field].SetValue(value);
}
pdf.Form["agree"].SetChecked(registration.AcceptsRules);

// One that has no room, cannot be drawn, or is none that the form allows.
var bad = pdf.Warnings.Where(warning => warning.Kind is PdfWarningKind.FieldValueCut or PdfWarningKind.FieldNotDrawn
    or PdfWarningKind.FieldValueNotAllowed).ToList();
if (bad.Count > 0)
{
    foreach (var warning in bad) Console.WriteLine(warning.Message);
    return;
}
pdf.Save($"registration-{registration.Id}.pdf");

public enum Team { North, South }

public record Registration(int Id, string FullName, bool AcceptsRules, Team? Team);
```

## Change a PDF that your program makes

Change the program, not the PDF. Name the method or the file, say what changes, and say that the rest
stays:

> In `MakeInvoice`, add a column "VAT rate" between "Unit price" and "Amount", 50 points wide, the numbers at
> the right, from the new property `InvoiceLine.VatRate`. The totals still end beneath "Amount". Change nothing else.

A PDF that NuxPdf saved opens as pages, like any other: the paragraphs and tables of the program cannot be got
back from it.

## Change a PDF that exists

Say which file, which pages, and what happens to them:

> Use NuxPdf to write a C# program in this project that takes `contract.pdf`, removes its first page, writes "COPY" in red
> at the top right of every other page, appends `terms.pdf`, and saves it as `contract-copy.pdf`.

Ask for the program, as this does. An assistant that is asked only for the changed file may make it with something
else on the computer, and leave no program.

- **This works:** filling in the fields of a form, adding text, lines and pictures to a page, merging files,
  taking out, moving and turning pages, protecting a file with a password. See
  [Merge, split and stamp existing PDFs](existing-pdfs.md) and [Fill in PDF forms](forms.md).
- **This does not:** changing or deleting text that is on a page already. What is drawn over old
  text hides it from the eye only: it is still in the file. Say where to write by its place on the page, such as
  "20 mm from the top", or by words that are there, such as "beside `Signature:`": a program can
  [look for them](read-text.md) and learns where they stand.

## Check the result

An assistant can be wrong, and a program that runs can still make a wrong page.

- Open the PDF and look at it, with your real data: the shortest and the longest value, no rows, many rows.
- Compare the sums and the dates with your data.
- Have the program report `doc.Warnings` after it has saved, or `pdf.Warnings` for a file it opened. They name
  text that was cut off, characters the font does not have, and values a field does not show. They do not see
  everything, and do not know what you meant.
- Ask for a test, as below.

### Test your PDF

A unit test can open the PDF it made and check what NuxPdf reads: the number and size of the pages, the warnings,
the title and the language, and the bookmarks.

```csharp sample=TestYourPdf
using NuxPdf;
using NuxPdf.Layout;

foreach (var (orders, pages) in new[] { (0, 1), (1, 1), (200, 7) })
{
    var doc = OrderList(orders);
    byte[] file = doc.Render().ToArray();
    Check(doc.Warnings.Count == 0, "all text fits, and the font has every character");

    var pdf = PdfDocument.Open(file);
    Check(pdf.Warnings.Count == 0, "the file is read without a repair");
    Check(pdf.Pages.Count == pages, $"{orders} orders take {pages} pages, not {pdf.Pages.Count}");
    Check(pdf.Pages.All(page => page.Width < page.Height), "every page is upright");
    Check(pdf.Info.Title == "Orders" && pdf.Language == "en-GB", "the title and the language");
    Check(pdf.Outline.Items.Single().Title == "Orders", "the heading is a bookmark");
}

// The part of your program that is tested.
static Document OrderList(int orders)
{
    var doc = new Document { Title = "Orders", Language = "en-GB", PageSetup = { Size = PageSize.A4 } };
    var section = doc.AddSection();
    section.AddHeading("Orders");
    var table = section.AddTable();
    table.AddColumn();
    table.AddHeaderRow("Order");
    for (int i = 1; i <= orders; i++) table.AddRow($"Order {i}");
    if (orders == 0) table.AddRow("No orders");
    return doc;
}

// In a test project, an assertion of your test framework.
static void Check(bool holds, string what)
{
    if (!holds) throw new Exception(what);
}
```

- Of a form that was filled in, `pdf.Form["name"].Value` is the value of a field.
- `pdf.Pages[0].ReadText().Text` is the text of a page: see [Test your own document](read-text.md#test-your-own-document). How the page
  looks no test tells you, so look at it too.

## Not supported

What NuxPdf cannot do, an assistant cannot do with it: turning HTML into PDF is
among them. It can [read the text of a PDF](read-text.md), but not of a scan, and not know what a number in it means. For a list of the invoices you received, give it their numbers and totals as data, such as an export. A program can take values out of PDFs of one layout that you know: check what it read from somebody else's file. See [What NuxPdf does not do](getting-started.md#what-nuxpdf-does-not-do).

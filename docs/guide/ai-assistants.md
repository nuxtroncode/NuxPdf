---
title: For AI assistants
description: What an AI assistant reads before it writes code with NuxPdf. What the library is, where its guide is, whole programs, mapping data, and mistakes to avoid.
order: 5
---

# For AI assistants

NuxPdf is a .NET library that makes PDF files and changes PDF files that exist. It lays out text,
tables and pictures into pages, draws at exact positions, and merges, stamps, fills in and protects
existing PDFs. It does not turn HTML into PDF, read the text of a PDF, sign a PDF, or make charts,
barcodes or new form fields.

**NuxPdf needs .NET 10.** In a project for an older version, say so before anything else. Then move the project to `net10.0`,
or add a small `net10.0` program to the solution that makes the PDF. Do not hand over a PDF from a temporary project.

Code needs two `using` lines: `using NuxPdf;` and `using NuxPdf.Layout;`. Write only classes
and methods that this guide shows, or that are public in `NuxPdf.xml`, which is in the package too. A
name you expect may not exist here, and a few lines compile and do something you did not mean: see [Mistakes to avoid](#mistakes-to-avoid).

## Where the rest is

The whole guide for the installed version is inside the package, and nothing is copied into the
project. NuGet unpacks the package in its global packages folder, which this command prints:

```text
dotnet nuget locals global-packages --list
```

It prints one line, such as `global-packages: /home/ada/.nuget/packages/`. Under that folder, with
the name of the package in lower case:

| Path | What it is |
|---|---|
| `nuxpdf/<version>/docs/guide/` | The guide. `index.md` lists every page with a line on what it covers |
| `nuxpdf/<version>/lib/net10.0/NuxPdf.xml` | The documentation comments of the public classes and methods |

`<version>` is the version the project uses: `dotnet list package` prints it under "Resolved". The
file `obj/project.assets.json` in the project says all of this without a command: the folder under
`packageFolders`, and the files of the package under `libraries`, in `NuxPdf/<version>`.

Were you given a PDF or a picture to rebuild? Read [Rebuild a PDF from an example](rebuild-from-an-example.md) too.

## The five most common tasks

Each program is whole: pasted into the `Program.cs` of a .NET 10 console project it runs, given the
files it names. The tests of NuxPdf run all five.

### 1. A report with a table, a header, a footer and page numbers

```csharp sample=ReportWithATable
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Staff directory", Language = "en-US" };
// Without this the paper is Letter with margins of one inch.
doc.PageSetup = new PageSetup { Size = PageSize.A4, Margins = new Margins(PdfUnit.Mm(20)) };
var section = doc.AddSection();

// On every page: a header, and a footer with "Page 2 of 4" at the right margin.
section.Header.AddParagraph("Example Valley Residents' Association").Alignment = TextAlignment.Right;
var footer = section.Footer.AddParagraph();
footer.TabStops.Add(TabStop.RightEdge());
footer.AddText("Staff directory").AddTab();
footer.AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

section.AddHeading("Staff directory");
var table = section.AddTable();
table.AddColumn(40, TextAlignment.Right);    // 40 points wide
table.AddColumn();                           // shares the width that is left
table.AddColumn(60, TextAlignment.Right);
// Bold, shaded, and shown again at the top of every page.
table.AddHeaderRow("No.", "Name", "Ext.");
for (int i = 1; i <= 120; i++)
{
    table.AddRow(i.ToString(), $"Person {i}", (2000 + i).ToString());
}

doc.Save("report.pdf");
```

### 2. A sheet of mailing labels

```csharp sample=MailingLabels
using NuxPdf;
using NuxPdf.Layout;

// A Letter sheet of 30 labels: 3 across and 10 down, each 2 5/8 inches wide and 1 inch high.
var addresses = Enumerable.Range(1, 30).Select(n => $"Recipient {n}\n{n} Example Street\nSpringfield");

// PrintScaling = false asks the viewer to print at exact size.
var doc = new Document { Title = "Mailing labels", PrintScaling = false };
// From the edges of the sheet to the labels: top, right, bottom, left.
var edges = new Margins(PdfUnit.Inch(0.5), PdfUnit.Inch(0.1875), PdfUnit.Inch(0.5), PdfUnit.Inch(0.1875));
doc.PageSetup = new PageSetup { Size = PageSize.Letter, Margins = edges };

var table = doc.AddSection().AddTable();
table.Border = null;                     // no lines around the cells
table.CellPadding = PdfUnit.Inch(0.125);
// A column for each label, and a narrow one for the gap between two labels.
foreach (double inches in new[] { 2.625, 0.125, 2.625, 0.125, 2.625 }) table.AddColumn(PdfUnit.Inch(inches));

foreach (string[] three in addresses.Chunk(3))
{
    var row = table.AddRow();
    // Exactly one inch. Text that is too tall is cut off, and doc.Warnings says so.
    row.Height = PdfUnit.Inch(1);
    for (int n = 0; n < three.Length; n++)
    {
        // row[index] makes the cell. Every other column is a gap.
        var address = row[n * 2].AddParagraph(three[n]);
        address.LineHeight = 12;         // an exact distance from line to line
    }
}

doc.Save("mailing-labels.pdf");
```

### 3. Text at fixed positions on a page

```csharp sample=TextAtFixedPositions
using NuxPdf;
using NuxPdf.Layout;

var pdf = new PdfDocument();
pdf.Info.Title = "Parking permit";
// Asks the viewer to print at exact size.
pdf.PrintScaling = false;
// Positions are in points from the top-left corner of the page. y grows downwards.
var g = pdf.AddPage(PageSize.Letter).Graphics;
var small = new PdfFont(PdfFontFamily.Arimo.Bold, 9);
var normal = new PdfFont(PdfFontFamily.Arimo.Regular, 11);

// One line of text. y is the line the letters stand on, not the top of the text.
g.DrawString("NAME", small, PdfColor.Gray, 72, 100);
g.DrawString("Jules Fairhaven", normal, PdfColor.Black, 72, 116);
g.DrawLine(new PdfPen(PdfColor.Black, 0.5), 72, 120, 300, 120);

// Ending at x = 540: measure the text, and start it that far to the left.
string fee = "Fee paid: 125.00";
g.DrawString(fee, normal, PdfColor.Black, 540 - g.MeasureString(fee, normal).Width, 116);

// Text wrapped in a box. The outline, no fill, then x, y, width and height: y is the top.
g.DrawRectangle(new PdfPen(PdfColor.Gray, 0.75), null, 72, 150, 468, 48);
string terms = "Valid for one vehicle. Show this permit behind the windscreen while the " +
    "vehicle is parked on the grounds.";
g.DrawText(terms, normal, PdfColor.Black, new PdfRect(78, 156, 456, 36));

pdf.Save("permit.pdf");
```

What is drawn like this is not tagged for screen readers. For boxes of text at fixed positions in a
tagged `Document`, use `section.AddTextFrame(left, top, width)`: see
[Labels and fixed positions](labels-and-fixed-positions.md).

### 4. Merge existing PDFs into one

```csharp sample=MergeIntoOneFile
using NuxPdf;
using NuxPdf.Layout;

// A cover page made here, then pages of two files, in this order.
var cover = new Document { Title = "Board papers" };
cover.AddSection().AddHeading("Board papers, March 2027");

var merged = new PdfDocument();
// Render() gives the PdfDocument of a Document. Nothing has to be saved first.
merged.ImportPages(cover.Render());
// Every page of a.pdf.
merged.ImportPages(PdfDocument.Open("a.pdf"));
// The first page of b.pdf only. Pages are counted from 0.
merged.ImportPages(PdfDocument.Open("b.pdf"), start: 0, count: 1);

// A merged file has no title and no language until you give it them.
merged.Info.Title = "Board papers";
merged.Language = "en-US";
merged.Save("board-papers.pdf");
```

`PdfDocument.Merge(first, second)` does the same for whole documents. Imported pages lose their
tags and their bookmarks.

### 5. A picture and a font of your own

```csharp sample=APictureAndAFontOfYourOwn
using NuxPdf;
using NuxPdf.Layout;

// When the application starts: register the font files of a folder, once, and keep the
// collection. Fonts that are installed on the computer are not looked up.
var fonts = new PdfFontCollection().AddFolder("fonts");
// Load a picture once too. PNG and JPEG are read.
var logo = PdfImage.FromFile("logo.png");

var doc = new Document { Title = "Welcome letter", Language = "en-US" };
// The name of the family as the font file gives it, not the name of the file.
doc.Font = fonts.GetFamily("DejaVu Sans");
var section = doc.AddSection();

// The width is in points and the height follows. altText is what a screen reader says.
section.AddImage(logo, width: 120, altText: "Logo of the residents' association");
section.AddHeading("Welcome");
section.AddParagraph().AddText("Regular and ").AddBold("bold").AddText(" are your font.");
// Another family for one piece of text: Cousine comes with NuxPdf.
var code = new TextStyle { Font = PdfFontFamily.Cousine };
section.AddParagraph().AddText("Member number ").AddText("EV-0042", code);

doc.Save("welcome.pdf");
```

Three families come with NuxPdf and need no files: `PdfFontFamily.Arimo` (sans-serif, the default),
`PdfFontFamily.Tinos` (serif) and `PdfFontFamily.Cousine` (monospaced). They have Latin, Greek, Cyrillic and Vietnamese
letters. Names in Chinese or another script need a font file that has them: [Fonts](fonts.md) has a program that picks
a font for each name, under "A font that has the characters".

## From a description to a program

**What the description leaves out.** Ask when the answer changes what the PDF says: which field goes where, how
an amount is calculated or rounded, what is written when a value is missing. Decide the rest, and say in a
line what you decided:

- Make the PDF with NuxPdf, which the project has, also when the request does not name it. The program stays in the
  project, unless you were told otherwise: a PDF alone is not what was asked for.
- The program runs from the project alone. Copy fonts and pictures into the project, and write no path of your own computer.
  Do not start Python or another program for a part of the work without telling the user.
- Paper and language as the project's other PDFs have them, or else by the country of the data: set both.
- No rows: a row that says so, not a table with nothing in it. An empty value: leave its line out.
- A file for each person, or a merge, with nobody in it: a document without pages is not saved, `Save` throws. Write a message, or a page that says so.
- A long value: a cell without `row.Height` grows, and a column added with `AddColumn()` takes the width that is left.
- More rows than a page holds: a header row, page numbers in the footer, and `KeepWithNext = true` on the row above a total.

**Mapping data.** NuxPdf takes text and has no data binding: a loop over the data and `table.AddRow` is all there is.

- Write each date and number as text with a culture you name, as in
  `amount.ToString("C2", CultureInfo.GetCultureInfo("en-GB"))`. Without one, it changes with the computer.
- Sort, group and add up before you add rows. Use `decimal` for money.
- [Describe your PDF](describe-your-pdf.md) has three whole programs, from classes, from JSON and into a form.
- For a form, find out the names first: run a program that prints `Name`, `Type`, `Value`, `States`, `Options` and `MaxLength` of each field in
  `pdf.Form.Fields`. Do not guess them from what the page shows.

**Changing a program that uses NuxPdf.** Read the whole method first, and change only what was asked for. A new column
also needs a value in the header row, in every `AddRow`, and one more in each `columnSpan` that covers it: nothing warns
when one is forgotten. A named style or `doc.PageSetup` changes the whole document. Make the PDF before and after, and compare the two.

**Checking.** Run the program. Print `doc.Warnings` after the save (`pdf.Warnings` for a file you opened). The two
hold different types, `LayoutWarning` and `PdfWarning`, so `Concat` of them does not compile: print one after the other, or
join their texts, `doc.Warnings.Select(w => w.Message).Concat(pdf.Warnings.Select(w => w.Message))`. An empty list does not
prove the page right: open the PDF and look at every kind of page. Say what you could not look at.
In narrow columns look for words, dates and amounts that are broken in the middle: no warning says so. Make the column wider.
Try the program with data it was not given. [Describe your PDF](describe-your-pdf.md) has a unit test to start from, under "Test your PDF":

- nobody in the data, more rows than a page holds, a very long name, a missing optional value;
- a `/` in a name that becomes part of a file name: replace what `Path.GetInvalidFileNameChars()` lists, and `/` and `\`;
- a file without a form, where a form is filled in: `pdf.Form` is `null`.

## Mistakes to avoid

Each row was tried against this version, and a test of NuxPdf carries each row and shows it. On the
left is what an assistant may assume. On the right is what NuxPdf does, and the right call.

| Do not assume | In NuxPdf |
|---|---|
| That a size has a type of its own, or is written as text with its unit | Every size and position is a `double` in points, 72 to the inch: `PdfUnit.Cm(2)`, `PdfUnit.Mm(20)`, `PdfUnit.Inch(0.5)` |
| That the paper is A4, or that a new `PageSetup` starts from the document's | The paper is Letter with margins of 72 points until you set `doc.PageSetup`, and `section.PageSetup` starts as a copy of that, made when you first read it: in an A4 document, `section.PageSetup.Landscape = true` gives A4 landscape, for this section alone. Do not test it for `null`: reading it, also in a debugger or a serializer, makes the section's own copy. A new `PageSetup` starts from Letter and 72 points again: `section.PageSetup = new PageSetup { Landscape = true }` gives Letter landscape there. Margins are `new Margins(top, right, bottom, left)` |
| That y is measured upwards from the bottom of the page | `page.Graphics` measures from the top-left corner, and y grows downwards. Text drawn off the page is not reported |
| That `DrawString` takes a box and an alignment, or that its y is the top of the text | `g.DrawString(text, font, color, x, y)` draws one line that stands on y, with a space for each line break and tab. For a box: `g.DrawText(text, font, color, new PdfRect(x, y, width, height), TextAlignment.Center)` |
| That a font is found by the name of one installed on the computer | Installed fonts are never used. Built in: `new PdfFont(PdfFontFamily.Arimo.Bold, 12)`, `doc.Font = PdfFontFamily.Tinos`. From your files: `new PdfFontCollection().AddFolder("fonts").GetFamily("DejaVu Sans")`, which throws `PdfFontNotFoundException` for a name that is not registered |
| That the parts of a color go from 0 to 255, or that a fill is an object of a kind of its own | The three parts of a `PdfColor` go from 0 to 1, and a larger one is refused: `new PdfColor(31, 58, 95)` compiles and throws `ArgumentOutOfRangeException` when it runs. Use `PdfColor.FromRgb(31, 58, 95)` or `PdfColor.FromHex("#1F3A5F")`. A shape takes a pen and a fill color, and either can be `null`: `g.DrawRectangle(pen, fill, x, y, width, height)` |
| That a document has to be disposed or closed, or that a second object is needed to turn it into a file | Neither is needed: a document holds only memory. `using var pdf = PdfDocument.Open(path)` is allowed, and does not save. `doc.Save(path)` writes the file, `doc.ToArray()` gives its bytes, and `doc.Render()` the `PdfDocument`. A `page.Graphics` kept from before a save throws `ObjectDisposedException`: ask the page for it again |
| That a new row already has a cell for each column | `row.Cells` has only the cells made so far, so on a new row `row.Cells[0]` throws `ArgumentOutOfRangeException`. `table.AddRow("a", "b")` makes a row from text, and `row[0]` gives the first cell and makes it when it is not there. A row beneath a cell with `rowSpan: 2` has cells only for the columns left free: one with text and no column left makes `Render` throw `InvalidOperationException` |
| That a row has a property that makes it a header row, that a section has more than one kind of header, or that a page number is an object you make first | `table.AddHeaderRow("No.", "Name")` adds a row that is repeated on every page of the table. A section has one header and one footer: `section.Header`, `section.Footer`. In a paragraph, `AddPageNumber()` and `AddPageCount()` write the numbers. They start again, with a count of their own, in a section with `section.FirstPageNumber = 1`: letters in one file need no merge for that |
| That `row.Height` is the least height of a row | `row.Height` is exact: taller content is cut off, and only `doc.Warnings` says so. `row.MinHeight` lets the row grow |
| That a new table has no lines, or that paragraphs follow each other without a gap | A new table has thin grey lines and 4 points of padding: `table.Border = null`, `table.CellPadding = 0`. A paragraph has 6 points after it: `paragraph.SpaceAfter = 0`, or one paragraph with `"\n"` between its lines |
| That a picture is added by the path of its file, or that any kind of picture file is read | `section.AddImage(PdfImage.FromFile("logo.png"), width: 120, altText: "...")`. A file that is not PNG or JPEG throws `PdfNotSupportedException` |
| That a PDF is made accessible in a step at the end, or that something warns when a title or a description is missing | A `Document` is tagged as it is built, unless you set `Tagged = false`. A picture is tagged only when it has an `altText`: without one it counts as decoration, and a document that holds nothing but such pictures is tagged all the same. Give the document a `Title`, and a `Language` when the text is not American English (it starts as `"en-US"`). Use `AddHeading` and `AddHeaderRow`. Nothing warns when one is missing |
| That pages are counted from 1, or that `AddPage` takes a page of another document | Pages are counted from 0: `target.ImportPages(source, start: 0, count: 1)`, `pdf.RemovePage(0)`. `pdf.Pages.Count` says how many there are. `AddPage` only makes an empty page, of the size you give: `pdf.AddPage(PageSize.A4.Landscape())` |
| That a frame has `AddBullet` or `AddHorizontalLine`, a style `FontSize`, that there is a `Cell`, a `PdfPoint` or a `VerticalAlignment.Middle`, or that a padding takes `Margins` and a font a family | What goes into a frame beside `AddParagraph` is added to its content: `frame.Content.AddBullet("First")`. The size of a style is `Size`: `new TextStyle { Size = 14 }`. A `TextStyle` cannot be `null`: `new TextStyle()` changes nothing. A cell is a `TableCell`, and its middle is `VerticalAlignment.Center`. A point is a pair: `g.DrawPolygon(pen, fill, (100, 200), (150, 100), (200, 200))`. `Padding` and `CellPadding` are one number for all sides: `table.CellPadding = 4`. A font is made of a face: `new PdfFont(PdfFontFamily.Arimo.Regular, 12)`. An item of a low-level `PdfArray` is set through its list: `array.Items[0] = value` |
| That a file NuxPdf cannot open gives `null` or a `NotSupportedException`, or that a damaged file is always refused | `PdfDocument.Open` throws `PdfFormatException` for a file that is no PDF or cannot be repaired, `PdfPasswordException` for a missing or wrong password, and `PdfNotSupportedException` for protection it cannot open. `catch (PdfException e)` covers all three. A damaged file that can be repaired opens, and `pdf.Warnings` lists the repairs. A file opened with its user password throws `PdfPasswordException` when its pages are imported, and when it is saved, unless it permits filling in its form and only values of fields were changed. One opened with its owner password is saved with its protection, and `Save` throws `PdfNotSupportedException` for protection NuxPdf cannot write back: call `pdf.Security.RemoveEncryption()` or `pdf.Security.Encrypt(...)` first. Pages of a protected file merged or imported into another document, other than the same file opened again, make `Save` throw `InvalidOperationException` until one of the two is called on that document |

## Which page to read

| You want to | Read |
|---|---|
| Programs written from a description: an invoice from classes, letters from JSON, a form from an object | [Describe your PDF](describe-your-pdf.md) |
| Code for a page like an example: a PDF, a screenshot, a photo | [Rebuild a PDF from an example](rebuild-from-an-example.md) |
| Install NuxPdf, a first small program, what NuxPdf does not do | [Getting started](getting-started.md) |
| Save to a stream or to bytes, return a PDF from a web request, what a save does to a file that is there | [Saving](saving.md) |
| Share fonts, images and documents between threads or requests | [How NuxPdf works](how-nuxpdf-works.md) |
| Headings, bold and italic, alignment, lists, links, tab stops, borders around a paragraph, named styles (`doc.Styles`) | [Text and paragraphs](text-and-paragraphs.md) |
| Column widths, borders and colors, cells that span, rows of an exact height, long tables, rows kept together | [Tables](tables.md) |
| Paper size, landscape, margins, headers, footers, page numbers, sections | [Page size, margins, headers and footers](page-setup.md) |
| Pictures from a file, a stream or bytes | [Images](images.md) |
| The built-in fonts, your own fonts by name, a font name that is not there, text in Chinese and other scripts | [Fonts](fonts.md) |
| Sheets of labels, boxes of text at fixed positions | [Labels and fixed positions](labels-and-fixed-positions.md) |
| Lines, shapes, text and pictures at exact positions, measuring text, links, a page of another PDF under or on a page | [Drawing on a page](drawing.md) |
| Merge, split, remove, move and stamp pages, take hidden data out of a file, open a file you do not trust | [Merge, split and stamp existing PDFs](existing-pdfs.md) |
| List, fill in and flatten the fields of a PDF form, where a field stands, its size of text | [Fill in PDF forms](forms.md) |
| Protect a PDF with a password, open a protected PDF | [Password protection](password-protection.md) |
| What makes a PDF readable with a screen reader, and what is not claimed | [Accessibility](accessibility.md) |

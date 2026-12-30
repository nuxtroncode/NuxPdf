---
title: Labels and fixed positions
description: Print a sheet of labels at exact size, and put boxes of text at fixed positions on a page for forms that are printed.
order: 70
---

# Labels and fixed positions

## A sheet of labels

```csharp sample=LabelSheet
using NuxPdf;
using NuxPdf.Layout;

// A Letter sheet of 30 labels: three across and ten down,
// each 2 5/8 inches wide and 1 inch high.
string[] first = ["Ada", "Ben", "Eva", "Jon", "Rosa"], last = ["Birch", "Example", "Hill", "Lindgren", "Okafor", "Winter"];
var recipients = Enumerable.Range(0, 30).Select(n => $"{first[n % 5]} {last[n / 5]}").ToList();

// Without this it would be a sheet with nothing on it.
if (recipients.Count == 0)
{
    Console.WriteLine("There is nobody to print labels for.");
    return;
}

var doc = new Document { Title = "Mailing labels" };
// Ask the viewer to print at exact size.
doc.PrintScaling = false;
doc.PageSetup = new PageSetup
{
    Size = PageSize.Letter,
    // The edges of the sheet: top, right, bottom, left.
    Margins = new Margins(
        PdfUnit.Inch(0.5), PdfUnit.Inch(0.1875), PdfUnit.Inch(0.5), PdfUnit.Inch(0.1875)),
};

var table = doc.AddSection().AddTable();
table.Border = null;
// From the edges of a label to its text.
table.CellPadding = PdfUnit.Inch(0.125);
for (int label = 0; label < 3; label++)
{
    // A narrow column for the gap between two labels, then the label.
    if (label > 0) table.AddColumn(PdfUnit.Inch(0.125));
    table.AddColumn(PdfUnit.Inch(2.625));
}

for (int i = 0; i < recipients.Count; i += 3)
{
    var row = table.AddRow();
    row.Height = PdfUnit.Inch(1);
    for (int label = 0; label < 3 && i + label < recipients.Count; label++)
    {
        // Every other column is a gap.
        var cell = row[label * 2];
        cell.VerticalAlignment = VerticalAlignment.Center;

        var name = cell.AddParagraph(recipients[i + label]);
        name.TextStyle = new TextStyle { Bold = true };
        // An exact line height, so nothing drifts down the sheet.
        name.LineHeight = 14;
        name.SpaceAfter = 0;

        var address = cell.AddParagraph("100 Example Street\nSpringfield, PA 16000");
        address.TextStyle = new TextStyle { FontSize = 10 };
        address.LineHeight = 12;
        address.SpaceAfter = 0;
    }
}

doc.Save("labels.pdf");
```

- **With nobody in the list, make no file and say so, as this program does, or a page with one line that says so.** Never
  a blank sheet, which is what the program would save without its check. A program that draws badges or tickets on a
  `PdfDocument`, with `AddPage()` for each, then has no page at all, and `Save` throws `InvalidOperationException`.
- `PrintScaling = false` asks the viewer to print at exact size. Without it, most viewers shrink the
  page a little to fit the printer, and the labels drift.
- The margins are those of the sheet: the distance from the edge of the paper to the first label.
- A table without lines makes the grid: one column for each label, and one for each gap between two.
- `Height` gives every row exactly the height of a label, whatever is in it, and `LineHeight` puts
  every line of text at an exact distance from the one before.
- A line that is too wide for its label goes on in the next line and never runs into the label beside it. A
  word that is too wide by itself is cut in two there.
- Text that is taller than a label is cut off at the edge of the label, and the labels beneath stay
  where they are. `doc.Warnings` then says which row it is and what height it needs. With `MinHeight`
  in place of `Height` the row would grow and push the rows beneath it down the sheet.
- When the columns and the gaps come to more than the width between the margins, all of them are made
  a little narrower and the labels are printed beside their places. `doc.Warnings` then has a warning
  of the kind `TableMadeNarrower`, with both widths.
- A screen reader is told of a table here too. See
  [A table that is only layout](accessibility.md#a-table-that-is-only-layout).

## Boxes at fixed positions

```csharp sample=BoxesAtFixedPositions
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Registration form" };
var section = doc.AddSection();

// In the top right corner of the paper: measured from the edges of the
// page, wherever the margins are.
var office = section.AddTextFrame(left: 426, top: 18, width: 150);
office.HorizontalReference = FrameReference.Page;
office.VerticalReference = FrameReference.Page;
office.Border = new PdfPen(PdfColor.Gray, 0.75);
office.Background = PdfColor.FromGray(0.95);
office.Padding = 6;
office.TextStyle = new TextStyle { FontSize = 9 };
office.AddParagraph("Office use only").TextStyle = new TextStyle { Bold = true };
office.AddParagraph("Received: ________");

// A frame takes no room in the text, so the heading still starts at the
// top margin.
section.AddHeading("Registration");
section.AddParagraph("Fill in this form and return it by 1 March.");
foreach (string what in new[] { "Name", "Street", "Town", "Telephone", "Boat" }) section.AddParagraph($"{what}: ______________________________");

// Measured from the margins, which is the default: 6 inches beneath the
// top margin.
var signature = section.AddTextFrame(left: 0, top: PdfUnit.Inch(6), width: 260);
signature.AddParagraph("Signature: ______________________");
signature.AddParagraph("Date: ____________");

doc.Save("frames.pdf");
```

- A text frame is placed by its left and top, measured from the margins or, with
  `FrameReference.Page`, from the edges of the paper.
- It takes no room in the text. What comes before and after it is laid out as if it were not there.
- It can hold paragraphs, tables and images, and it can have a `Border`, a `Background`, a `Padding`
  and a `Height`. In a frame that is too narrow for its padding, the padding at the left and the right is
  smaller, so that the content starts inside the frame. `CornerRadius` and `BackgroundEnd` give it
  [round corners and a gradient](tables.md#round-corners-and-gradients), as they do for a box.
- A frame without a `Height` is as tall as its content. With one, content that is taller runs past the bottom
  edge of the frame, and off the paper if there is much of it: nothing is cut off. `doc.Warnings` then has a
  warning of the kind `TextFrameTooSmall`, with the page, how the text of the frame begins, the height it has
  and the height it needs. Content that reaches into the padding at the bottom,
  but not past the edge, gives none.
- What is off the paper cannot be seen. `doc.Warnings` then has a warning of the kind `ContentClipped`, with the page, how the
  text of the frame begins, and how far it runs off which edge. It is given for words, charts, codes and form
  fields. A background, a border or a line may run over the edge without one, and so may a picture that has no
  `altText`, goes over by no more than a quarter of an inch, or reaches across the whole page: they are often meant so. A picture that is off
  the paper altogether always gives one.
- A frame in a header or footer is repeated on every page.

## One page with its text in the middle

For a certificate or a sign, a table of one cell with the height of the page holds the text in the middle:

```csharp sample=ACertificate
using NuxPdf;
using NuxPdf.Layout;

var blue = PdfColor.FromHex("#1F4E79");
var doc = new Document { Title = "Certificates", Language = "en-US" };
doc.PageSetup = new PageSetup { Size = PageSize.A4, Landscape = true, Margins = new Margins(PdfUnit.Mm(20)) };
// The room between the margins. The page is landscape, so it is as wide as A4 is high.
double width = PageSize.A4.Height - PdfUnit.Mm(40), height = PageSize.A4.Width - PdfUnit.Mm(40);

foreach (string name in new[] { "Ada Winter", "Dr. Maximiliane Featherstonehaugh-Winterbottom" })
{
    // A table of one cell that fills the page, with what it holds in its middle.
    var table = doc.AddSection().AddTable();
    table.Border = new PdfPen(blue, 4);    // the frame
    table.TextStyle = new TextStyle { FontSize = 16 };
    table.CellPadding = 0;
    table.AddColumn();
    var row = table.AddRow();
    row.Height = height;
    var cell = row[0];
    cell.Alignment = TextAlignment.Center;
    cell.VerticalAlignment = VerticalAlignment.Center;

    // On one line whatever its length: 60 points, or less for a name that would be too wide.
    double at60 = new PdfFont(PdfFontFamily.Arimo.Bold, 60).MeasureWidth(name);
    double size = Math.Min(60, 60 * 0.95 * width / at60);

    cell.AddParagraph("This certifies that");
    cell.AddParagraph(name).TextStyle = new TextStyle { Bold = true, FontSize = size, Color = blue };
    cell.AddParagraph("took part in the course Safety on the Water on 12 June 2027.");

    // A line to sign on, and who signs.
    cell.AddParagraph("______________________________").SpaceBefore = 70;
    cell.AddParagraph("Eva Lindgren, head of the harbour school");
}

doc.Save("attendance.pdf");
```

The second page shows a very long name: it is made smaller, so that it stays on one line and inside the frame.
`MeasureWidth` gives the width of a text on one line, in points.

## Not supported

- Text does not flow around a frame, and content that is taller than a frame is not carried on to the
  next page.

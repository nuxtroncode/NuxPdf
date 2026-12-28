---
title: QR codes
description: Put a QR code into a document, a table or a label with NuxPdf, large enough to be scanned, with a payment code for an invoice as an example.
order: 55
---

# QR codes

`section.AddQrCode("https://example.com")` is all it takes. The same call works in a table cell, a header, a footer and a text
frame, and `page.Graphics` has `DrawQrCode` for a fixed place. The size, the light border that a scanner needs and the error
correction come by themselves.

## A payment code on an invoice

```csharp sample=QrCodeForAPayment
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

decimal total = 1249.50m;

// What a European bank transfer needs, a line for each part (EPC069-12). NuxPdf does not check it.
string payment = string.Join("\n",
    "BCD", "002", "1", "SCT",
    "",                                      // the BIC, which is not needed in Europe
    "Example Cycles GmbH", "DE89370400440532013000",
    "EUR" + total.ToString("0.00", CultureInfo.InvariantCulture),
    "", "",                                  // a purpose, and a reference in place of the next line
    "Invoice 2027-0042");

var doc = new Document { Title = "Invoice 2027-0042", Language = "en-GB" };
doc.PageSetup = new PageSetup { Size = PageSize.A4 };
var section = doc.AddSection();
section.AddHeading("Invoice 2027-0042");

// The code and the text beside it: a table of one row, without lines.
var pay = section.AddTable();
pay.Border = null;
pay.AddColumn(PdfUnit.Mm(42));
pay.AddColumn();
var row = pay.AddRow();
// Say what the code is for, not what it holds.
row[0].AddQrCode(payment, width: PdfUnit.Mm(38), altText: "QR code for the bank transfer");
row[1].VerticalAlignment = VerticalAlignment.Center;
row[1].AddParagraph("Pay with your banking app: scan the code.");

doc.Save("invoice-with-code.pdf");
// Empty when every code is large enough to be scanned.
foreach (var warning in doc.Warnings) Console.WriteLine(warning);
```

- The code holds the text exactly as you give it. What a bank, a ticket gate or a customs form expects in it is a matter of their
  rules: build that text yourself, and try the printed code with the app it is for. NuxPdf knows no payment rules and checks none.
- Any text can be in it: digits, letters, line breaks, Chinese, emoji. The largest code has room for 2,331 bytes with the usual error
  correction, or for 5,596 digits. For more, put an address where the content is into the code.
- Text beyond ASCII is written in UTF-8, and the code says so, as its standard asks.
- Without an `altText` a screen reader says "QR code: " and the first 100 characters of the text. Say what the code is for instead,
  in the language of the document. An image without one counts as decoration, and a code does not.

## A code in each row of a table

```csharp sample=QrCodesInATable
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

var parts = new List<Part> { new("Brake cable", "A-07", 120), new("Saddle, black", "C-12", 8) };

var doc = new Document { Title = "Stock", Language = "en-GB" };
var table = doc.AddSection().AddTable<Part>(CultureInfo.GetCultureInfo("en-GB"));
table.AddColumn("Part", part => part.Name);
table.AddColumn("In stock", part => part.Count, "N0", width: 70);
// A column that is drawn. The code has its usual width, 56 points: the column has room for 62 without the padding.
table.AddColumn("Shelf", (cell, part) => cell.AddQrCode($"SHELF:{part.Shelf}", altText: $"Shelf {part.Shelf}"), width: 70);
table.AddRows(parts);

doc.Save("stock.pdf");

public record Part(string Name, string Shelf, int Count);
```

## A code at a fixed place

```csharp sample=QrCodeAtAFixedPlace
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

// A label of 4 by 6 inches. PrintScaling = false asks the viewer to print at exact size.
var pdf = new PdfDocument { PrintScaling = false };
var g = pdf.AddPage(new PageSize(PdfUnit.Inch(4), PdfUnit.Inch(6))).Graphics;
g.DrawString("Parcel 4711", new PdfFont(PdfFontFamily.Arimo.Bold, 20), PdfColor.Black, 18, 40);

// What it holds, the left and the top edge, and the width, with the light border.
g.DrawQrCode("https://example.com/track/4711", 18, 60, 100);
// For a label that gets dirty: up to 30% of the code can be damaged.
g.DrawQrCode("https://example.com/track/4711", 150, 60, 120, QrErrorCorrection.High);

pdf.Save("parcel.pdf");
```

`DrawQrCode` tags nothing by itself, as `DrawImage` does not. In a file for a screen reader, draw it
[between `BeginMarkedContent` and `EndMarkedContent`](accessibility.md#tag-what-you-draw-yourself).

## How large a code has to be

A code is made of squares, and a longer text needs more of them. `width` is the width of everything, the light border of four squares
at each side included. Leave it out where you can: each square is then 1.92 points (0.68 mm) wide, which phones and hand scanners
read easily.

| Characters, such as an address | Without a `width` | The least without a warning |
|---|---|---|
| up to 14 | 56 points (20 mm) | 28 points |
| up to 26 | 63 points (22 mm) | 32 points |
| up to 42 | 71 points (25 mm) | 36 points |
| up to 84 | 86 points (30 mm) | 44 points |
| up to 213 | 125 points (44 mm) | 63 points |
| up to 666 | 202 points (71 mm) | 101 points |

The table is for small letters and the usual error correction. Digits alone, or capitals and digits, take less room.

- **For a label printer leave `width` out.** The least width is for a good printer. We had 150 codes read by two programs, ZBar and
  ZXing, in the black and white dots of a printer. With 203 dots to the inch they read 150 and 143 at the usual width, but only 144
  and 11 at the least. With 300 dots they read 150 and 149 at the usual width, and 150 and 130 at the least.
- **In a cell, a frame or on a page with less room the code is made smaller**, as an image is. When its squares become narrower
  than 0.34 mm, it is still drawn, and `doc.Warnings` has a warning of the kind `BarcodeTooSmall`, with the width it needs.
  For `DrawQrCode` it is in `pdf.Warnings`. Look there before you print a thousand labels.
  So it is on a page whose margins leave no height at all: the code keeps its size there, and may run off the paper.
- A row with an exact `Height` that is too low cuts the code off, with a `ContentClipped` warning. A code with a part missing is not read.
- `errorCorrection` says how much of the code may be dirty or damaged: `QrErrorCorrection.Low` (about 7%), `Medium` (15%, unless
  you say otherwise), `Quartile` (25%) and `High` (30%). More makes more squares, so at the same width they are smaller.
- `AddQrCode` returns its block, which has `Alignment`, `SpaceBefore` and `SpaceAfter` as an image has.
- Some rules give the size of a code without its light border. Set `QuietZone = false` on the block for them: `width` is then the code
  alone. Keep four squares around it free yourself, or a scanner may not find the code.
- Print at exact size: `doc.PrintScaling = false` asks the viewer for it.

## Text that is refused

`AddQrCode` and `DrawQrCode` throw where they are called, and nothing is added or drawn, so a loop can catch one bad row and go on:

- `ArgumentException` for an empty text, one that is too long, and one that was cut in the middle of a character such as an emoji.
  The message says which it is, and how much the largest code holds.
- `ArgumentNullException` for `null`, and `ArgumentOutOfRangeException` for a `width` below 0 or NaN.

## Not supported

- Bars, such as EAN and Code 128, and other codes made of squares, such as Data Matrix.
- Colors, round squares, and a logo in the middle. A code is black on white, also on a colored row.
- A code inside a line of text. It stands between paragraphs, as an image does. To put text beside it, use a table of one row.
- Reading codes.
- An RTF file has the code as a picture, and nothing warns when it is too small.

QR Code is a registered trademark of DENSO WAVE INCORPORATED.

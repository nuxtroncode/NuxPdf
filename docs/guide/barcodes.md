---
title: Barcodes and QR codes
description: Put QR codes, Code 128, EAN-13 and UPC-A barcodes into a document, a table or a label with NuxPdf, large enough to be scanned.
order: 55
---

# Barcodes and QR codes

`section.AddQrCode("https://example.com")` and `section.AddBarcode("DN-2027-00410")` are all it takes. The same calls work in a table
cell, a header, a footer and a text frame, and `page.Graphics` has `DrawQrCode` and `DrawBarcode` for a fixed place. The size, the light
border that a scanner needs, the error correction and the number beneath the bars come by themselves.

| For | Use |
|---|---|
| An address, a payment, a ticket, any text; read by phones | `AddQrCode(text)` |
| Your own numbers: orders, parcels, stock, delivery notes; read by hand scanners | `AddBarcode(value)`, which is `BarcodeType.Code128`: letters, digits and signs of ASCII |
| The number of a product in shops | `AddBarcode(value, BarcodeType.Ean13)`, 13 digits |
| The same in the USA and Canada | `AddBarcode(value, BarcodeType.UpcA)`, 12 digits |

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

## Barcodes in each row of a table

```csharp sample=BarcodesInATable
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

var parts = new List<Part>
{
    new("Brake cable", "4006381333931", "A-07"),
    new("Saddle, black", "4006381333948", "C-12"),
};

var doc = new Document { Title = "Stock", Language = "en-GB" };
var table = doc.AddSection().AddTable<Part>(CultureInfo.GetCultureInfo("en-GB"));
table.AddColumn("Part", part => part.Name);
// Columns that are drawn. A code is made smaller to fit its column: leave it the width it needs, and the padding.
table.AddColumn("In shops", (cell, part) => cell.AddBarcode(part.Ean, BarcodeType.Ean13), width: 135);
table.AddColumn("Shelf", (cell, part) => cell.AddQrCode($"SHELF:{part.Shelf}", altText: $"Shelf {part.Shelf}"), width: 70);
table.AddRows(parts);

doc.Save("stock.pdf");
// Empty when every code is large enough to be scanned.
foreach (var warning in doc.Warnings) Console.WriteLine(warning);

public record Part(string Name, string Ean, string Shelf);
```

## Codes at a fixed place

```csharp sample=CodesAtAFixedPlace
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
// The value and its kind, the left and the top edge, the width and the height, with the number beneath.
g.DrawBarcode("PARCEL-4711", BarcodeType.Code128, 18, 200, 252, 90);

pdf.Save("parcel.pdf");
```

Both need a width here, as no text is around them that could give one. Take the width that a code has without one from the tables below,
for [a QR code](#how-large-a-qr-code-has-to-be) and for [a barcode](#how-large-a-barcode-has-to-be), or more. Between two rows of
a table take the larger, and with `QrErrorCorrection.High` a third more. For the height of a barcode, with the number beneath, take 50 points for Code 128 and 85 for the number of a product.

`DrawQrCode` and `DrawBarcode` tag nothing by themselves, as `DrawImage` does not. In a file for a screen reader, draw it
[between `BeginMarkedContent` and `EndMarkedContent`](accessibility.md#tag-what-you-draw-yourself).

## How large a QR code has to be

A code is made of squares, and a longer text needs more of them. `width` is the width of everything, the light border of four squares
at each side included. With `AddQrCode` leave it out where you can: each square is then 1.92 points (0.68 mm) wide, which phones and hand scanners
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

- **For a label printer leave out the `width` of `AddQrCode`.** `DrawQrCode` has to have one: give it that of the middle column. The least width is for a good printer. We had 150 codes read by two programs, ZBar and
  ZXing, in the black and white dots of a printer. With 203 dots to the inch they read 150 and 143 at the usual width, but only 144
  and 11 at the least. With 300 dots they read 150 and 149 at the usual width, and 150 and 130 at the least.
- **In a cell, a frame or on a page with less room the code is made smaller**, as an image is. When its squares become narrower
  than 0.34 mm, it is still drawn, and `doc.Warnings` has a warning of the kind `BarcodeTooSmall`, with the width it needs.
  For `DrawQrCode` and `DrawBarcode` it is in `pdf.Warnings`. Look there before you print a thousand labels.
  So it is on a page whose margins leave no height at all: the code keeps its size there, and may run off the paper.
- A row with an exact `Height` that is too low cuts the code off, with a `ContentClipped` warning. A code with a part missing is not read.
- `errorCorrection` says how much of the code may be dirty or damaged: `QrErrorCorrection.Low` (about 7%), `Medium` (15%, unless
  you say otherwise), `Quartile` (25%) and `High` (30%). More makes more squares, so at the same width they are smaller.
- `AddQrCode` returns its block, which has `Alignment`, `SpaceBefore` and `SpaceAfter` as an image has.
- Some rules give the size of a code without its light border. Set `QuietZone = false` on the block for them: `width` is then the code
  alone. Keep four squares around it free yourself, or a scanner may not find the code.
- Print at exact size: `doc.PrintScaling = false` asks the viewer for it.

## How large a barcode has to be

`width` includes the light space at both sides. With `AddBarcode` leave it out where you can: the narrowest bar is then 0.375 mm wide, exactly three dots
of a label printer with 203 dots to the inch. With a width of your own its bars can come out uneven there.

| Barcode | Without a `width` | The least without a warning |
|---|---|---|
| Code 128, 8 letters and digits | 153 points (54 mm) | 102 points |
| Code 128, 12 letters and digits | 199 points (70 mm) | 133 points |
| Code 128, 20 letters and digits | 293 points (103 mm) | 195 points |
| Code 128, 12 digits alone | 129 points (45 mm) | 86 points |
| Code 128, 20 digits alone | 176 points (62 mm) | 117 points |
| EAN-13 and UPC-A | 121 points (42 mm) | 85 points |

- **For a label printer leave out the `width` of `AddBarcode` too.** `DrawBarcode` has to have one: give it that of the middle column. The same two programs read 150 barcodes of each kind in the dots of a printer. At
  the usual width they read every one, with 203 and with 300 dots to the inch. At the least width and 203 dots ZBar read 145 of the Code 128
  and 28 of the EAN-13, and ZXing none; at 300 dots only ZXing missed some, 73 of the EAN-13.
- A barcode with a narrowest bar below 0.25 mm, or 0.264 mm for the number of a product, is still drawn, with a `BarcodeTooSmall`
  warning that has the width it needs. So is one with bars lower than 5 mm.
- `height` includes the number beneath. Without it the bars are half an inch high, or 15% of the width where that is more. For the
  number of a product, bars and digits are about an inch high, as shops want them.
- Where a page has less room, as a low label has, the bars become lower and keep their width.
- `showText: false` leaves out the number beneath. Otherwise it is in the font of the document, and with `DrawBarcode` in Arimo.
- `AddBarcode` returns its block, with `Alignment`, `SpaceBefore`, `SpaceAfter` and `AltText`. Without an `altText` a screen reader says
  "Barcode: " and the value.

## What is refused

The four calls throw where they are called, and nothing is added or drawn, so a loop can catch one bad row and go on.
`ArgumentException` says in its message what is wrong and, where it can be known, what to do:

- **QR code:** an empty text, one that is too long, and one that was cut in the middle of a character such as an emoji.
- **Code 128:** an empty value, one with a character that is not ASCII, such as `ü`, and one of more than 1,000 characters.
- **EAN-13 and UPC-A:** anything but digits, another number of them, and a wrong check digit. **The last digit is the check digit, and you
  give it:** NuxPdf does not add it, because 12 digits can be an EAN-13 without it or a whole UPC-A, and a guess could put a wrong number on
  the goods. When it is missing, the message says which it is.

`null` throws `ArgumentNullException`, and a `width` or `height` below 0 or NaN `ArgumentOutOfRangeException`.

## Not supported

- Other kinds: GS1-128, which has rules of its own for what follows what, EAN-8, UPC-E, ITF-14, Code 39, Data Matrix and PDF417.
- Colors, round squares, and a logo in the middle. A code is black on white, also on a colored row.
- A code inside a line of text. It stands between paragraphs, as an image does. To put text beside it, use a table of one row.
- Reading codes.
- An RTF file has the code as a picture, and nothing warns when it is too small. The number of a barcode is a line of text beneath it, which
  starts where the picture does, and the bars of a product are all of one height.

QR Code is a registered trademark of DENSO WAVE INCORPORATED.

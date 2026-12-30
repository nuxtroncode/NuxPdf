---
title: Barcodes and QR codes
description: Put QR codes, Data Matrix, Code 128, GS1-128, EAN-13 and UPC-A barcodes into a document, a table or a label with NuxPdf, large enough to be scanned.
order: 55
---

# Barcodes and QR codes

`section.AddQrCode("https://example.com")` and `section.AddBarcode("DN-2027-00410")` are all it takes. The same calls work in a table
cell, a header, a footer and a text frame, and `page.Graphics` has `DrawQrCode`, `DrawDataMatrix` and `DrawBarcode` for a fixed place. The size, the light
border that a scanner needs, the error correction and the number beneath the bars come by themselves.

| For | Use |
|---|---|
| An address, a payment, a ticket, any text; read by phones | `AddQrCode(text)` |
| Your own numbers: orders, parcels, stock, delivery notes; read by hand scanners | `AddBarcode(value)`, which is `BarcodeType.Code128`: letters, digits and signs of ASCII |
| The number of a product in shops | `AddBarcode(value, BarcodeType.Ean13)`, 13 digits |
| The same in the USA and Canada | `AddBarcode(value, BarcodeType.UpcA)`, 12 digits |
| Cartons and pallets, for a warehouse: GS1 content | [`AddBarcode(content, BarcodeType.Gs1_128)`](#gs1-content-for-shops-and-warehouses) |
| Medicine and other goods with GS1 content in a small code | [`AddDataMatrix(content, gs1: true)`](#data-matrix-for-parts-and-medicine), or `AddQrCode(content, gs1: true)` |
| Parts and tools, where there is little room; read by scanners with a camera | [`AddDataMatrix(text)`](#data-matrix-for-parts-and-medicine) |

## A payment code on an invoice

`section.AddQrCode(PaymentCode.Sepa("Example Cycles GmbH", "DE89370400440532013000", 1249.50m, "Invoice 2027-0042"))`: a banking app fills in the transfer. See
[Payment codes on invoices](payment-codes.md).

## What a QR code holds

- The code holds the text exactly as you give it. What a ticket gate or a customs form expects in it is a matter of their
  rules: build that text yourself, and try the printed code with the program it is for.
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
    new("Brake cable", "9521234000013", "A-07"),
    new("Saddle, black", "9521234000020", "C-12"),
    new("Bell, brass", "9521234000037", "A-02"),
    new("Pump", "9521234000044", "D-01"),
    new("Front light", "9521234000051", "B-05"),
    new("Lock with two keys", "9521234000068", "B-11"),
};

var doc = new Document { Title = "Stock", Language = "en-GB" };
var section = doc.AddSection();
section.AddHeading("Spare parts");
var table = section.AddTable<Part>(CultureInfo.GetCultureInfo("en-GB"));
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

## GS1 content for shops and warehouses

GS1 is the organization behind the numbers of products and pallets. Its codes hold several values, each after a number that says what the
value is: (01) a product, (10) a lot, (17) an expiry date. Companies get the numbers of their products and pallets from GS1, usually for a fee; those in the examples on this page are made up, in the range that GS1 keeps for examples. Write it as people read it, with those numbers in brackets:

```csharp sample=ALabelForAPallet
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

// Invented numbers: a company has its own from GS1. The last digit of each is its check digit.
string product = "09521234000129", pallet = "395212340000004173";
int cartons = 40;
var bestBefore = new DateOnly(2027, 12, 31);

var doc = new Document { Title = "Label for a pallet", Language = "en-GB", PrintScaling = false };
doc.PageSetup = new PageSetup { Size = new PageSize(PdfUnit.Mm(148), PdfUnit.Mm(210)), Margins = new Margins(PdfUnit.Mm(6)) };
var section = doc.AddSection();
section.AddHeading("Example Foods Ltd");
section.AddParagraph($"Product {product}, {cartons} cartons, best before {bestBefore.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}");

// (02) the product in the cartons, (15) best before, (37) how many. NuxPdf checks each value and takes the brackets out of the code.
string date = bestBefore.ToString("yyMMdd", CultureInfo.InvariantCulture);
section.AddBarcode($"(02){product}(15){date}(37){cartons}", BarcodeType.Gs1_128, altText: "Barcode of the product, its date and the number of cartons");
// The number of the pallet has a barcode of its own.
section.AddBarcode($"(00){pallet}", BarcodeType.Gs1_128, altText: "Barcode of the number of the pallet");

doc.Save("pallet-label.pdf");
// Empty when every code is large enough to be scanned.
foreach (var warning in doc.Warnings) Console.WriteLine(warning);
```

NuxPdf leaves the brackets out of the code, puts a separator where GS1 needs one, and marks the code as one of GS1. The barcode has the text with its brackets
beneath. For a QR code and a Data Matrix, say `gs1: true`: `section.AddQrCode("(01)09521234000129(10)A1234", gs1: true)`.

- **Do not forget `gs1: true`.** Without it the code holds the brackets as plain text, which a scanner in a shop does not understand. `doc.Warnings` then has a warning of the kind
  `Gs1ContentAsText`, and for `DrawQrCode`, `DrawDataMatrix` and `DrawBarcode` it is in `pdf.Warnings`. A barcode that is given
  `(01)...` without `BarcodeType.Gs1_128` is an ordinary Code 128 with the brackets in it, and has the same warning.
  It is for text that begins with (00), (01) or (02), or with two numbers in brackets, each with a value that is right for it. A telephone number such as `(713)555-0123` has none.
- **What is checked:** that GS1 has the number in brackets (all 541 of January 2026), the length and the characters of each value, check digits, dates and times. A date is year, month and
  day, two digits each. Letters, digits and the signs ``! " % & ' * + , - . / : ; < = > ? _`` are allowed, and no spaces.
- **Refuse `(` in a value that comes from outside**, such as a lot number that somebody typed. GS1 allows brackets in a value, and NuxPdf does not: a `(` always begins the next number. So a lot of
  `A7(17)301231` is no error. It puts an expiry date into the code that your program never gave.
  `Gs1Content.Of` refuses it for you, as it takes each value apart: `section.AddDataMatrix(Gs1Content.Of(("01", product), ("10", lot)), gs1: true)`. What it gives is good for all three codes.
- **What is not checked:** which values belong together, codes of countries and currencies, places on the map, bank accounts, coupons, and whether a number is yours.
- **A GS1-128 has room for 48 characters**, brackets not counted. The number of a pallet, (00), has a barcode of its own, as in the example.
- To save room, put values that always have the same length first, such as (01) and (17), and those that do not, such as (10) and (21), last.

These are the widths that GS1 asks for, of the narrowest bar or of one square (General Specifications 26.0, January 2026):

| Where it is scanned | Code | Width | What to do |
|---|---|---|---|
| The till of a shop | EAN-13 or UPC-A | 0.264 mm or more | Leave the `width` out |
| The same, beside the EAN-13 | GS1 DataMatrix, GS1 QR Code | 0.396 to 0.99 mm | Leave the `width` out. **The EAN-13 stays** until every till can read the other |
| A warehouse: a pallet | GS1-128 | 0.495 to 0.94 mm, bars 31.75 mm high | Leave `width` and `height` out, and take a label of 148 mm or wider for the one in the example |
| A pharmacy: medicine | GS1 DataMatrix | 0.396 to 0.99 mm | Leave the `width` out |
| Medicine that is scanned in a warehouse too | GS1 DataMatrix | 0.75 mm | Give a `width`: one and a half times that of the table [below](#how-large-a-data-matrix-has-to-be) |

**A label that is too narrow for a pallet gives no warning.** Without a `width` the narrowest bar is 0.5 mm wide where there is room. On a label of 105 mm the first barcode of the example is made
narrower, to about 0.42 mm: scanners still read it, and it is below what GS1 asks for. NuxPdf warns below 0.25 mm. Ask your customer, or GS1 in your country, what a label has to have, and have a printed one tested.

A QR code with an address that has the number in it, which GS1 calls a Digital Link, is an ordinary address: `AddQrCode("https://example.com/01/09521234000129")`.

## Data Matrix for parts and medicine

A Data Matrix holds the same as a QR code in less room, and is what medicine and spare parts have. It is for scanners with a camera. For people with a phone take a QR code.

```csharp sample=AMedicineBoxAndAPart
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

// Invented numbers. The last digit of the product number is its check digit.
string product = "09521234003458", serial = "K7M2Q9X4T1", lot = "B2217";
var expiry = new DateOnly(2027, 12, 31);
var culture = CultureInfo.InvariantCulture;

var doc = new Document { Title = "Labels", Language = "en-GB", PrintScaling = false };
doc.PageSetup = new PageSetup { Size = new PageSize(PdfUnit.Mm(105), PdfUnit.Mm(100)), Margins = new Margins(PdfUnit.Mm(6)) };
var section = doc.AddSection();
section.AddHeading("Exampril 10 mg");

// The code, and the same facts beside it for people.
var row = section.AddTable();
row.Border = null;
row.AddColumn(PdfUnit.Mm(20));
row.AddColumn();
var cells = row.AddRow();
cells[0].AddDataMatrix($"(01){product}(21){serial}(17){expiry.ToString("yyMMdd", culture)}(10){lot}", altText: "Code with the product, serial number, expiry date and lot", gs1: true);
cells[1].AddParagraph($"PC {product}\nSN {serial}\nEXP {expiry.ToString("MM.yyyy", culture)}\nLOT {lot}");

// A part: any text, without gs1. A low and wide code is for a narrow place.
section.AddParagraph("Bearing 6204, order 0815");
section.AddDataMatrix("BRG-6204-2RS/0815", altText: "Code of the bearing");
section.AddDataMatrix("BRG-6204-2RS/0815", altText: "Code of the bearing", rectangular: true);

doc.Save("small-labels.pdf");
// Empty when every code is large enough to be scanned.
foreach (var warning in doc.Warnings) Console.WriteLine(warning);
```

- Any text can be in it, up to 1,304 bytes: 2,608 digits, or 1,954 capitals and digits. Text beyond the letters of Western Europe is written in UTF-8, and the code says so. **Some readers do not
  know that sign:** for parts, keep to ASCII.
- `rectangular: true` makes a low and wide code for the edge of a part or a narrow label. It has room for 98 digits or 72 capitals.
- Nothing stands beneath it. Put the text beside it, as in the example: for medicine GS1 wants the facts there for people too.
- Its error correction is fixed, so there is no `errorCorrection` to set: about a quarter of a small code can be damaged, and 14% of the largest.
- **For medicine, give the real last day of the month.** GS1 allows day 00 for "the end of the month" elsewhere, and since January 2025 no longer there. NuxPdf takes both, as it cannot know what the code is for.
  Which facts have to be on a box is a matter of the law of each country, which NuxPdf does not know.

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

They need a width here, as no text is around them that could give one. Take the width that a code has without one from the tables below,
for [a QR code](#how-large-a-qr-code-has-to-be), [a Data Matrix](#how-large-a-data-matrix-has-to-be) and for [a barcode](#how-large-a-barcode-has-to-be), or more. Between two rows of
a table take the larger, and with `QrErrorCorrection.High` a third more. For the height of a barcode, with the number beneath, take 50 points for Code 128 and 85 for the number of a product.

`DrawQrCode`, `DrawDataMatrix` and `DrawBarcode` tag nothing by themselves, as `DrawImage` does not. In a file for a screen reader, draw it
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

## How large a Data Matrix has to be

`width` includes the light border of one square. With `AddDataMatrix` leave it out where you can: each square is then 0.5 mm wide, four dots of a label printer with 203 dots to the inch.

| What it holds | Without a `width` | Low and wide | The least width without a warning |
|---|---|---|---|
| 4 digits | 17 points (6 mm) | 28 by 14 points (10 by 5 mm) | 9 points |
| 17 capitals, digits and signs | 28 points (10 mm) | 40 by 20 points (14 by 7 mm) | 15 points |
| GS1: product, date, lot | 28 points (10 mm) | 54 by 20 points (19 by 7 mm) | 15 points |
| GS1: product, serial number, date, lot | 34 points (12 mm) | 54 by 26 points (19 by 9 mm) | 18 points |

- **For a label printer leave out the `width` of `AddDataMatrix`.** `DrawDataMatrix` has to have one: give it that of the table. Two programs, ZXing and dmtxread, read every size at the usual width in the black
  and white dots of printers with 203, 300 and 600 dots to the inch. At the least width ZXing read 533 of 536 codes with 300 dots, and with 203 dots only 302.
- In a cell, a frame or on a page with less room the code is made smaller. When its squares become narrower than 0.25 mm it is still drawn, with a `BarcodeTooSmall` warning that has the width it needs.
- `AddDataMatrix` returns its block, with `Alignment`, `SpaceBefore`, `SpaceAfter` and `AltText`. Without an `altText` a screen reader says "Data Matrix: " and the first 100 characters of the text.

## How large a barcode has to be

`width` includes the light space at both sides. With `AddBarcode` leave it out where you can: the narrowest bar is then 0.375 mm wide, exactly three dots
of a label printer with 203 dots to the inch, and that of a GS1-128 0.5 mm, four dots, or less where the barcode would be wider than the 165.1 mm that GS1 allows. With a width of your own its bars can come out uneven there.

| Barcode | Without a `width` | The least without a warning |
|---|---|---|
| Code 128, 8 letters and digits | 153 points (54 mm) | 102 points |
| Code 128, 12 letters and digits | 199 points (70 mm) | 133 points |
| Code 128, 20 letters and digits | 293 points (103 mm) | 195 points |
| Code 128, 12 digits alone | 129 points (45 mm) | 86 points |
| Code 128, 20 digits alone | 176 points (62 mm) | 117 points |
| EAN-13 and UPC-A | 121 points (42 mm) | 85 points |
| GS1-128, the number of a pallet | 250 points (88 mm) | 125 points |
| GS1-128, a product with a date and a lot of 5 characters | 375 points (132 mm) | 188 points |

- **For a label printer leave out the `width` of `AddBarcode` too.** `DrawBarcode` has to have one: give it that of the middle column. The same two programs read 150 barcodes of each kind in the dots of a printer. At
  the usual width they read every one, with 203 and with 300 dots to the inch. At the least width and 203 dots ZBar read 145 of the Code 128
  and 28 of the EAN-13, and ZXing none; at 300 dots only ZXing missed some, 73 of the EAN-13.
- A barcode with a narrowest bar below 0.25 mm, or 0.264 mm for the number of a product, is still drawn, with a `BarcodeTooSmall`
  warning that has the width it needs. So is one with bars lower than 5 mm.
- `height` includes the number beneath. Without it the bars are half an inch high, or 15% of the width where that is more. For the
  number of a product, bars and digits are about an inch high, as shops want them, and the bars of a GS1-128 are 31.75 mm high, as GS1 wants them on a pallet.
- Where a page has less room, as a low label has, the bars become lower and keep their width.
- `showText: false` leaves out the number beneath. Otherwise it is in the font of the document, and with `DrawBarcode` in Arimo.
- `AddBarcode` returns its block, with `Alignment`, `SpaceBefore`, `SpaceAfter` and `AltText`. Without an `altText` a screen reader says
  "Barcode: " and the value.

## What is refused

The calls throw where they are called, and nothing is added or drawn, so a loop can catch one bad row and go on.
`ArgumentException` says in its message what is wrong and, where it can be known, what to do:

- **QR code:** an empty text, one that is too long, and one that was cut in the middle of a character such as an emoji.
- **Data Matrix:** the same.
- **Code 128:** an empty value, one with a character that is not ASCII, such as `ü`, and one of more than 1,000 characters.
- **EAN-13 and UPC-A:** anything but digits, another number of them, and a wrong check digit. **The last digit is the check digit, and you
  give it:** NuxPdf does not add it, because 12 digits can be an EAN-13 without it or a whole UPC-A, and a guess could put a wrong number on
  the goods. When it is missing, the message says which it is.
- **GS1 content:** what is [checked above](#gs1-content-for-shops-and-warehouses), for a GS1-128 also more than 48 characters. For a product number of 13 digits
  the message has the one of 14 to use.

`null` throws `ArgumentNullException`, and a `width` or `height` below 0 or NaN `ArgumentOutOfRangeException`.

## Not supported

- Other kinds: EAN-8, UPC-E, ITF-14, Code 39, Aztec and PDF417. Of Data Matrix the largest square, 144 by 144, and the newer long rectangles.
- Colors, round squares, and a logo in the middle. A code is black on white, also on a colored row.
- A code inside a line of text. It stands between paragraphs, as an image does. To put text beside it, use a table of one row.
- Reading codes.
- An RTF file has the code as a picture, and nothing warns when it is too small. The number of a barcode is a line of text beneath it, which
  starts where the picture does, and the bars of a product are all of one height.

QR Code is a registered trademark of DENSO WAVE INCORPORATED. GS1 is a registered trademark of GS1 AISBL, and GS1 DataMatrix and GS1 QR Code are names of its codes. GS1 has not
tested or approved NuxPdf. The Data Matrix of NuxPdf was written from free descriptions of it and checked with the two programs above; the standard itself, ISO/IEC 16022, was not read, and conformity with it is not claimed.

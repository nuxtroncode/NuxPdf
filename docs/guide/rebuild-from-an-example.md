---
title: Rebuild a PDF from an example
description: Give an AI assistant a PDF, a screenshot or a photo, and have it write the code that makes the same page from your own data.
order: 8
---

# Rebuild a PDF from an example

You have a PDF, or a picture of one, and want code that makes it from your own data. Give the assistant the example,
and the class or the JSON that the data comes in, and say:

> Here is an example of our invoice, sample.pdf. Use NuxPdf to write a method that makes this from our Order class,
> looking the same.

- **A PDF file is best:** it says exactly where everything stands. A screenshot is close.
- **A photo of paper is a starting point.** Small print in it can be read wrongly: check every name and number.
- **With a picture, say how large the paper is.** A picture does not show it: a small ticket came out at the wrong size.
- **Say what can change:** "up to 200 lines", "the address can be missing".

Tested with Claude and Codex: from a file or a screenshot, the words typically stood where the example has them, and from
photos of paper close to it. Then try your own data, long names above all.

The rest of this page is for the assistant.

## Sort what you see

| In the example | In the code |
|---|---|
| Values that are in the class | From the data, never typed in |
| Totals, VAT, percentages, page numbers | Computed. Check the rule against the figures of the example |
| Company name, headings, terms that are not in the class | Constants, together in one place |
| A box, a mark or a color that depends on a value | A condition. Think of the other case: nothing to pay, no discount |

`page.ReadText()` gives the words of a PDF and [where each stands](read-text.md). Take colors and fonts from the file with what the computer has, and
look at a picture of the page too. From a picture:

- Height by width of 1.414 is A4 (595.3 by 841.9 points), and 1.294 is Letter (612 by 792). For another shape, take a
  width that makes the ordinary text 8 to 11 points.
- Leave out the window, the grey surround and the shadow of the page.
- A photo is turned and distorted: measure from the corners of the paper. Read each name and number twice.

## Choose what to build with

| In the example | Use |
|---|---|
| Rows that come from data: an invoice, a shift plan, a list | A `Document` with a `Table`, `AddHeaderRow`, and page numbers in the footer |
| The same head or foot on every page | `section.Header`, `section.Footer` |
| A side bar, a colored band, a frame around the page | The same `Document`, with the bar drawn beneath the text: the program below |
| Everything at a fixed place: a form, a label, a ticket | `pdf.AddPage()` and [drawing](drawing.md) |
| A code of bars or squares | `AddQrCode`, `AddDataMatrix` or `AddBarcode` with the value from the data: see [Barcodes and QR codes](barcodes.md). Never copy the bars of the example |

A code of squares with a large square in three of its corners is a QR code, and one with a solid line along its left and lower edge a Data Matrix.
Bars of only two widths suggest Code 39, which NuxPdf does not make. Bars of up to four widths suggest Code 128, or GS1-128 (`BarcodeType.Gs1_128`)
where numbers in brackets such as `(01)` stand beneath them, or EAN-13 or UPC-A with 13 or 12 digits beneath. Ask when you are not sure.

```csharp sample=ASideBarUnderATable
using NuxPdf;
using NuxPdf.Layout;

var items = Enumerable.Range(1, 60).Select(n => (Name: $"Anchor chain, {n} m", Price: 9.5m * n)).ToList();
double bar = PdfUnit.Mm(40), edge = PdfUnit.Mm(15);

// The text keeps clear of the bar, and goes on to as many pages as it needs.
var doc = new Document { Title = "Price list", Language = "en-US" };
doc.PageSetup = new PageSetup { Size = PageSize.A4, Margins = new Margins(edge, edge, edge, bar + edge) };
var table = doc.AddSection().AddTable();
table.SpaceBefore = 0;
table.AddColumn();
table.AddColumn(90, TextAlignment.Right);
table.AddHeaderRow("Item", "Price");
foreach (var (name, price) in items) table.AddRow(name, price.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
if (items.Count == 0) table.AddRow().AddCell("No items", columnSpan: 2);

// The bar is drawn beneath the text of every page. A screen reader skips it.
var pdf = doc.Render();
foreach (var page in pdf.Pages)
{
    using var g = page.CreateGraphics(PdfContentLayer.Under);
    g.BeginArtifact(PdfArtifactKind.Layout);
    g.DrawRectangle(null, PdfColor.FromHex("#1F3A5F"), 0, 0, bar, page.Height);
    g.DrawString("PRICES", new PdfFont(PdfFontFamily.Arimo.Bold, 18), PdfColor.White, PdfUnit.Mm(6), edge + 18);
    g.EndMarkedContent();
}
pdf.Save("side-bar.pdf");
```

To meet the places of the example:

- A table has 4 points of space before it, 10 after it and 4 of padding in its cells. A paragraph has 6 after it. Set
  `SpaceBefore`, `SpaceAfter` and `CellPadding`.
- The header starts 36 points from the top of the paper, and the footer ends 36 from the bottom: `HeaderDistance` and
  `FooterDistance` of the `PageSetup`.
- Arimo has the character widths of Arial and Helvetica, Tinos those of Times New Roman, and Cousine those of Courier New.
  For another font, ask for its [file](fonts.md#a-font-of-your-own), and say what you took instead.
- NuxPdf moves some pairs of letters closer together. When drawn lines come out a little shorter than in the example, use
  `PdfFontFamily.Arimo.Regular.WithKerning(false)`.

## Make it hold for other data

Try no rows, 3 rows, 60 rows, a name of 60 letters and an amount of nine digits before you finish.

- **More rows go on, on the next page,** beneath the header row.
- **A long text wraps,** and what stands beneath it moves down.
- **Nothing is made smaller than 6 points, and nothing is cut without a word.** For a box that cannot grow, take
  `DrawFitted` of [Text that must fit a box](drawing.md#text-that-must-fit-a-box) with `smallest: 6`, and say which value it
  can shorten.
- **An amount never breaks.** Make its column as wide as the longest: `font.MeasureWidth(text)`, and the padding.

## Compare, and say what you assumed

Run the program with the values of the example, and lay the two pages side by side, one part at a time. Correct what
differs. Take the values of the example out of the project again.

Then tell the developer, in a short list: the paper size and the fonts you took, what is a constant, formats that the
example does not show, what happens with an empty value, what you left out, and what you could not read for certain. Where the example and
the data disagree, such as in a total, name both values and say which one the page shows.

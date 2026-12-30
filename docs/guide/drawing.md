---
title: Drawing on a page
description: Place text, lines, shapes and images at exact positions on a PDF page, measure text, and add links and bookmarks.
order: 80
---

# Drawing on a page

## Shapes, text and images

```csharp sample=DrawOnAPage
using NuxPdf;

var pdf = new PdfDocument();
pdf.Info.Title = "Drawing";
var page = pdf.AddPage(PageSize.Letter);

// Positions are in points from the top-left corner. y grows downwards.
var g = page.Graphics;

// The outline, the fill, then x, y, width and height.
var yellow = PdfColor.FromHex("#FFE08A");
g.DrawRectangle(PdfPen.Black(), yellow, 72, 72, 200, 80);

var heading = new PdfFont(PdfFontFamily.Arimo.Bold, 18);
g.DrawString("Hello", heading, PdfColor.Black, 84, 120);

g.DrawLine(new PdfPen(PdfColor.Blue, 2), 72, 170, 272, 170);

// No outline, only a fill.
g.DrawEllipse(null, PdfColor.Green, 300, 72, 80, 80);

// Text in a box is wrapped to the width of the box.
var body = new PdfFont(PdfFontFamily.Arimo.Regular, 11);
g.DrawText(
    "Text in a box is wrapped to its width, and can be aligned or justified.",
    body, PdfColor.Black, new PdfRect(72, 190, 200, 100), TextAlignment.Justify);

g.DrawImage(PdfImage.FromFile("logo.png"), 72, 300, width: 150);

// A bookmark in the viewer's side panel.
pdf.Outline.Add("First page", page);

pdf.Save("drawing.pdf");
```

- `AddPage(PageSize.A4.Landscape())` adds a page across, and `AddPage(new PageSize(300, 200))` one of a size of
  your own, in points. `AddPage()` adds a Letter page, whatever the language.
- Positions are in points from the top-left corner of the page. `x` grows to the right and `y` grows
  downwards.
- `DrawString` draws one line. Its `x` and `y` are the left end of the line the letters stand on. To place
  text by its top, add `font.Ascent` to `y`. That is how far the font reaches up, not the height of its
  capitals: these start a little lower, in Arimo by about a fifth of the font size.
- `DrawText` wraps text to the width of a rectangle and returns the height the text took. The first line begins at the
  top edge, so its capitals start a little lower, as above. Text taller than
  the rectangle is drawn all the same, without a warning: past the bottom edge, past the top with
  `VerticalAlignment.Bottom`, past both with `Center`. So compare the height it returns with that of the rectangle.
- `DrawImage` with a width keeps the shape of the image and returns the height it took. The shape is
  that of its pixels, unless the file states another resolution across than down. To mirror an image, draw it after `g.Scale(-1, 1)`: a width below 0 is refused.
- A `PdfPen` is a color and a line width, and can have a `DashPattern`. Pass `null` for the pen to
  fill a shape without an outline, or `null` for the fill to draw only the outline.
- Colors: `PdfColor.FromHex("#1F3A5F")` (six digits, with one `#` or none), `PdfColor.FromRgb(31, 58, 95)` (parts from 0 to 255), `PdfColor.FromGray(0.5)`, and
  names such as `PdfColor.Black`.

| To draw | Use |
|---|---|
| Lines and shapes | `DrawLine`, `DrawRectangle`, `DrawRoundedRectangle`, `DrawEllipse`, `DrawPolygon`, `DrawPath` |
| Text | `DrawString`, `DrawText`, `MeasureString` |
| Images | `DrawImage` |
| [Barcodes and QR codes](barcodes.md) | `DrawBarcode`, `DrawQrCode`, `DrawDataMatrix` |
| [Charts](charts.md) | `DrawChart` |
| See-through, turned or scaled | `SetOpacity`, `Rotate`, `Scale`, `Translate`, with `Save` before and `Restore` after |
| Only inside an area | `ClipRectangle` |

## Measure text, and add a link

```csharp sample=MeasureAndPlaceText
using NuxPdf;

var pdf = new PdfDocument();
var page = pdf.AddPage(PageSize.A4);
var g = page.Graphics;
var font = new PdfFont(PdfFontFamily.Arimo.Regular, 12);

// Measure a line first, to end it 20 mm from the right edge of the page.
string text = "Invoice 2027-0042";
double x = page.Width - PdfUnit.Mm(20) - g.MeasureString(text, font).Width;
g.DrawString(text, font, PdfColor.Black, x, PdfUnit.Mm(25));

// A link over an area of the page.
g.DrawString("www.nuxpdf.com", font, PdfColor.Blue, PdfUnit.Mm(20), PdfUnit.Mm(40));
var area = new PdfRect(PdfUnit.Mm(20), PdfUnit.Mm(36), 100, 16);
page.AddLink(area, "https://www.nuxpdf.com");

pdf.Save("measured.pdf");
```

## A name in any script

A character that the font lacks can come from another one:

```csharp sample=ANameInAnyScript
using NuxPdf;

var fonts = new PdfFontCollection().AddFolder("fonts");
// A bold face, and the bold face of another family for the characters it lacks.
var font = new PdfFont(PdfFontFamily.Arimo.Bold, 28).WithFallback(fonts.GetFace("DejaVu Sans", bold: true));

var pdf = new PdfDocument();
var badge = new PageSize(PdfUnit.Mm(90), PdfUnit.Mm(55));
foreach (string name in new[] { "Ada Winter", "Գրիգոր ✓" })
{
    var g = pdf.AddPage(badge).Graphics;
    // Measured in the fonts that it is drawn in, so it is in the middle.
    g.DrawString(name, font, PdfColor.Black, (badge.Width - g.MeasureString(name, font).Width) / 2, 85);
}
pdf.Save("badges.pdf");
```

`DrawString`, `DrawText` and `MeasureString` then go by the same division of the text into fonts, whose rules are in
[Fonts](fonts.md#characters-from-another-font). `Ascent`, `Descent`, `LineHeight` and the size are those of the first face. Give a bold face
with a bold font: none is looked for.

## Text that must fit a box

Wrapped first, then made smaller, and shortened only when the smallest size you allow is too large:

```csharp sample=FitTextIntoABox
using NuxPdf;

var pdf = new PdfDocument();
var g = pdf.AddPage(new PageSize(294, 288)).Graphics;
// Text is measured by drawing it on a page that is never saved.
var trial = new PdfDocument().AddPage(PageSize.Letter).Graphics;

string name = "The Honourable Society of Example Valley Residents";
string[] texts = ["Ada Winter", name, string.Join(" and ", Enumerable.Repeat(name, 9))];
for (int i = 0; i < texts.Length; i++)
{
    var box = new PdfRect(72, 72 + i * 60, 150, 40);
    g.DrawRectangle(PdfPen.Black(0.5), null, box.X, box.Y, box.Width, box.Height);
    DrawFitted(texts[i], PdfFontFamily.Arimo.Regular, largest: 14, smallest: 7, box);
}
pdf.Save("fitted.pdf");

void DrawFitted(string text, PdfFontFace face, double largest, double smallest, PdfRect box)
{
    // Wrapped at the largest size, and smaller while a word is too wide or the lines are too many.
    var font = new PdfFont(face, largest);
    while (font.Size > smallest && (!Fits(text) || text.Split(' ', '\n').Any(word => font.MeasureWidth(word) > box.Width)))
    {
        font = new PdfFont(face, Math.Max(smallest, font.Size - 0.5));
    }

    // Still too much at the smallest size: as much as fits, with three dots.
    if (!Fits(text))
    {
        int fits = 0, tooMany = text.Length;
        while (tooMany - fits > 1)
        {
            int half = (fits + tooMany) / 2;
            if (Fits(text[..half] + "...")) fits = half; else tooMany = half;
        }
        text = text[..fits].TrimEnd() + "...";
    }
    g.DrawText(text, font, PdfColor.Black, box);

    bool Fits(string some) => trial.DrawText(some, font, PdfColor.Black, box) <= box.Height;
}
```

## A page of another PDF on a page

`g.DrawPage(page, x, y, width, height)` draws a page on another, as `DrawImage` draws a picture: a letterhead under a
letter, or two slides on a sheet. `g.DrawPage(page, x, y, width)` keeps the shape of the page and returns the height.
A width is always needed: there is no `DrawPage(page, x, y)`.

```csharp sample=APageOnAPage
using NuxPdf;

// A letterhead under every page of a letter.
var letter = PdfDocument.Open("our-letter.pdf");
var paper = PdfDocument.Open("letterhead.pdf").Pages[0];
foreach (var page in letter.Pages)
{
    using var g = page.CreateGraphics(PdfContentLayer.Under);
    // As large as fits, in its own shape: a letterhead of another size is not stretched, and nothing of it is cut off.
    double width = Math.Min(page.Width, paper.Width * page.Height / paper.Height);
    g.DrawPage(paper, (page.Width - width) / 2, 0, width);
}
letter.Save("on-letterhead.pdf");

// Two pages to a sheet, one above the other, each as large as fits.
var slides = PdfDocument.Open("slides.pdf");
var handout = new PdfDocument();
for (int i = 0; i < slides.Pages.Count; i++)
{
    if (i % 2 == 0) handout.AddPage(PageSize.A4);
    var (sheet, slide) = (handout.Pages[^1], slides.Pages[i]);
    double half = sheet.Height / 2, edge = PdfUnit.Mm(10);
    // A wide slide is as wide as the sheet allows, and a high one as high as its half.
    double scale = Math.Min((sheet.Width - 2 * edge) / slide.Width, (half - 2 * edge) / slide.Height);
    double width = slide.Width * scale, height = slide.Height * scale;
    sheet.Graphics.DrawPage(slide, (sheet.Width - width) / 2, i % 2 * half + (half - height) / 2, width, height);
}
handout.Save("two-to-a-sheet.pdf");
```

- The page may be turned or cropped, and is drawn as a viewer shows it. It may be a page of the same document, but not
  the page that is drawn on: that throws `ArgumentException`.
- It has no paper of its own: what is beneath it shows where nothing is on it. For a white sheet behind it, call
  `g.DrawRectangle(null, PdfColor.White, x, y, width, height)` first.
- It looks as it does by itself, whatever was drawn before it: colors, pens and fonts that you used change nothing in it.
  `SetOpacity` before it fades it as a whole, as it does a picture: what is covered on the page stays covered.
  A page that blends with what is beneath it (Multiply, Lighten and the like) has other colors there in some viewers when
  it is drawn with an opacity. A page that is a transparency group by itself (`/Group`) has them without an opacity too.
- Its text stays text, and the page is in the file once, on however many pages it is drawn. What you draw on it
  afterwards does not show: call `DrawPage` again for that. The call ends the graphics that are open on the page.
- Only what is on the page is drawn. Its links, comments, stamps and form fields are not, nor its tags and their
  reading order. When something that can be seen is left out, `Warnings` of the document you draw on has the kind
  `AnnotationsNotDrawn`, once for each source document; the frame that a viewer draws around a link does not count. For the fields, call `Form.Flatten()` on the source
  first; [`ImportPages`](existing-pdfs.md) copies whole pages with everything.
- A screen reader skips it. To give it a text, draw it as a figure, see [Accessibility](accessibility.md). Write that text
  from what the page shows. For a form, take the fields you know by name: `Form.Fields` lists hidden and password fields
  too, and what you put into `AltText` is in the file for everybody who opens it.
- In a letter that keeps its own tags, the letterhead under it changes nothing for a screen reader.
- The page of a protected file has to be allowed out, and the document you draw on asks at `Save` how it is to be
  protected: as with [`ImportPages`](existing-pdfs.md).
- A page whose content cannot be unpacked, or is more than 64 MB, throws `PdfNotSupportedException`. `ImportPages`
  copies such a page as it is.
- A `Document` has no block for a page: `Render()` gives a `PdfDocument` to draw on. A page that states a unit of its own
  (`/UserUnit`) has the size that `page.Width` gives.

## Good to know

- `DrawString` draws one line. Each line break in the text (`"\n"`, or `"\r\n"` as one) and each tab is drawn as one
  space, and `MeasureString` measures it so. No warning says it. `DrawText` starts a new line at a line break.
- `MeasureString` returns a `PdfSize`: the `Width` that the text takes on one line, and as its `Height` the height of
  a line of the font, which is the same for every text. Add it to `y` for the next line. It is not the height of the
  letters themselves. For a text of several lines, `DrawText` returns the height.
  Written into a text, a `PdfSize` reads as `PdfSize { Width = 30.5, Height = 13.8 }`, so write `size.Width` there.
- **Text from right to left,** such as Hebrew, is put in the order it is read in. `x` stays the left end of the line, so subtract the width to end at the right, or give
  `DrawText` the alignment `TextAlignment.Right`. A line runs from the right where more of its letters do. See
  [Text from right to left](text-and-paragraphs.md#text-from-right-to-left).
- A font is a face and a size: `new PdfFont(PdfFontFamily.Arimo.Bold, 18)`. See [Fonts](fonts.md).
- `SetOpacity` takes a number from 0, transparent, to 1, opaque. Another number, such as 50 for half, throws
  `ArgumentOutOfRangeException`: write 0.5.
- A link address may be relative, and may hold characters outside ASCII: `AddLink` writes such a
  character, a space or a double quote as percent-encoded UTF-8, so `docs/übersicht.pdf` becomes
  `docs/%C3%BCbersicht.pdf`. Percent codes already in it are not encoded a second time. An absolute
  address is written in its standard form: scheme and host in lower case, a default port and `.` and
  `..` parts removed. In an address with `http`, `https` or `file`, a backslash in the path becomes a slash; in a query, a
  fragment or any other address it is percent-encoded (`%5C`). A relative address keeps its text: `/orders?id=7`
  is written so on every system. Every scheme is written as it is given, `javascript:` and `file:` too, so a
  program that takes an address from a user checks the scheme itself first, and lets through `http`,
  `https` and `mailto`, for example.
- `page.AddLink(area, otherPage)` leads to another page of the same document. A page of another document
  throws `ArgumentException`: copy it with [`ImportPages`](existing-pdfs.md) first, and link to the copy
  that returns.
- `page.Rotation` turns a page by a multiple of 90 degrees as it is shown: 360 is kept as 0, -90 as 270
  and 450 as 90. Any other number throws `ArgumentOutOfRangeException`.
- What you draw later lies on top. Of several graphics from `page.CreateGraphics(PdfContentLayer.Over)`, the one that is
  disposed last is on top, whatever was drawn first. `page.Graphics` ends when the document is saved, so it lies
  over all of them.
- What you draw is not tagged for screen readers by itself. A flowing `Document` is. See
  [Accessibility](accessibility.md).
- To mark what you draw as decoration that a screen reader skips, call `g.BeginArtifact()` before it
  and `g.EndMarkedContent()` after it. `g.BeginArtifact(PdfArtifactKind.Footer)` also says what it is:
  a `Header`, `Footer`, `Watermark`, other `Pagination`, `Layout` or a mark of the printed `Page`.
- To draw on the pages of a PDF that exists, see [Merge, split and stamp existing PDFs](existing-pdfs.md).

## Numbers that are refused

Every number you draw with has to be a number, and at most 2,147,483,647 either way: the largest
whole number that a reader of PDF has to read. A call that is given, or works out, any other number
throws `ArgumentOutOfRangeException`, whose message names the limit. Nothing of that call is drawn,
and what was drawn before it stays. A picture or a font that only the refused call used is not saved
with the page. A font that the document uses elsewhere keeps the characters of the refused call: they
are embedded with it, because another page may have been given the same ones in the meantime.

| Call | Throws when |
|---|---|
| `DrawLine`, `DrawRectangle`, `DrawRoundedRectangle`, `DrawEllipse`, `DrawPolygon`, `DrawPath` | A coordinate or size, the pen's width or a length of its dashes is NaN, infinite or beyond the limit |
| `DrawRoundedRectangle` | The radius is NaN or below 0. A radius of more than half the width or the height, an infinite one included, is drawn as that half |
| `DrawString`, `DrawText` | The position, the place of the area or the font size is NaN, infinite or beyond the limit, the width or height of the area is NaN, or a line of the text would be drawn beyond the limit. An infinite or very large width or height is no limit to the text |
| `DrawPage` | The position, the width or the height is NaN, infinite or beyond the limit |
| `DrawQrCode`, `DrawDataMatrix` | The position or the width is NaN, infinite or beyond the limit, or the width is below 0 |
| `DrawImage`, `DrawBarcode`, `DrawChart` | The position, the width or the height is NaN, infinite or beyond the limit, or the width or the height is below 0 |
| `Translate`, `Scale`, `Rotate`, `Transform` | A number is NaN, infinite or beyond the limit, or the turn or scale comes to one |
| `ClipRectangle` | A coordinate or size is NaN, infinite or beyond the limit |
| `page.Graphics` | The page is taller than the limit, or wider than it when it is turned |

A size that can never be meant is refused before anything is drawn, where it is given: `new PdfFont(face, size)`
with a size, and `PdfPen` with a width or a length of a dash, that is below 0, NaN, infinite or beyond the limit.
So are a dash pattern of nothing but zeros (`ArgumentException`), an alignment or a layer that is not one of the values there are,
and an area or a target of `page.AddLink` that holds NaN, an infinite number or one beyond 6.81E+38 either way,
the most that a place in a PDF comes to.

Colors and `SetOpacity` have limits of their own: from 0 to 1.

A drawing call that is given `null` for what it needs throws `ArgumentNullException`: the pen of
`DrawLine`, the text or the font of `DrawString` and `DrawText`, the image of `DrawImage`, the text of `DrawQrCode` and `DrawDataMatrix`, the value of `DrawBarcode`, the chart of `DrawChart`, the page of
`DrawPage`, the points of `DrawPolygon`, the callback of `DrawPath` and the element of `BeginMarkedContent`.
Nothing of that call is drawn. Where `null` means no outline or no fill, as in `DrawRectangle`, it is taken.

`DrawPath` gives its callback a builder of the path. A path starts with `MoveTo` or `Rectangle`: one
that starts with `LineTo` or `CurveTo` has no point to go on from, and the builder throws
`InvalidOperationException`. When that happens, or a number given to the builder is refused,
nothing of the path is drawn, also when the callback catches the exception: `DrawPath` throws it
again when the callback returns. When the callback throws, nothing of the path is drawn and the
exception goes on to your code. The builder draws only while the callback runs: used after it, it
throws `InvalidOperationException`. What the callback opened or ended with `g.Save()`, `g.Restore()`,
`g.BeginMarkedContent`, `g.BeginArtifact` or `g.EndMarkedContent` is taken back too when the path is
not drawn: what was open before the call is open after it, and nothing else is.

## Not supported

- Gradients and patterns. A box in a `Document` can have [a gradient](tables.md#round-corners-and-gradients).

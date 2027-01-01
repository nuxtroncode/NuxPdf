---
title: How NuxPdf works
description: The two ways to make a PDF, sizes and defaults, what stands where on each page, what threads and requests can share, and why there is nothing to set up.
order: 140
---

# How NuxPdf works

You do not need this page to begin. It is for when you build something larger.

## Two ways to make a PDF

| You want to | Use | Namespace |
|---|---|---|
| Write a report, a letter, a form to print, a sheet of labels | `Document` | `NuxPdf.Layout` |
| Place text, shapes and images at exact positions on a page | `PdfDocument` and `page.Graphics` | `NuxPdf` |
| Open, merge, split, stamp, fill in or protect a PDF that exists | `PdfDocument` | `NuxPdf` |

`Document.Render()` gives the `PdfDocument` of a flowing document, so the two work together: lay out a
report, then merge it with other files, draw on its pages or protect it with a password.

## Documents, sizes and defaults

- A `Document` is text that flows. You add headings, paragraphs, tables and images, and NuxPdf breaks them
  into lines and pages.
- A document has one or more sections. Most documents have one.
- Sizes are in points, and there are 72 points to an inch. `PdfUnit.Inch(1)`, `PdfUnit.Mm(25.4)` and
  `PdfUnit.Cm(2.54)` all give 72.
- Unless you say otherwise, the language is American English and the paper Letter with margins of one inch, the text is
  11-point Arimo, and the file is tagged for screen readers. With another `doc.Language` the paper is the one that is
  usual in its country: see [Page size](page-setup.md).
- A program that uses NuxPdf can be published trimmed, and as a single file.

## See where everything stands

When a page does not look as you meant it, or when nobody can look at it, such as a test or an AI assistant that sees no
pictures, `doc.GetLayout()` tells what is on each page and where. It writes no file.

```csharp sample=LayoutAsText
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Offer 46", FontSize = 10, PageSetup = { Size = PageSize.A4 } };
var section = doc.AddSection();
section.AddHeading("Offer 46");
section.AddParagraph("The work is done in the weeks agreed with you, between eight and five, " +
    "and the rooms are left clean each evening.");

// Too low: the frame reaches into the text.
var frame = section.AddTextFrame(left: 300, top: 25, width: 150);
frame.AddParagraph("Date: 13 January 2027");

var table = section.AddTable();
table.AddColumn();
table.AddColumn(80, TextAlignment.Right);
table.AddHeaderRow("Item", "Price");
for (int i = 1; i <= 33; i++) table.AddRow($"Shelf no. {i}", $"{120 + i}.00");

Console.WriteLine(doc.GetLayout());

// The same to look at: a frame and a name around every block.
doc.ShowLayout = true;
doc.Save("layout.pdf");
```

It prints:

```text output=LayoutAsText
Layout in points from the top left corner of each page: left top width height, what it is, "its first words". A line with ! names something that is probably wrong: content off the paper, a text frame and other content drawn over each other, and the warnings of the layout. Judge the rest by the numbers. What is in the cells of a table is not listed.

Page 1 of 2, 595 x 842. Room for text: 72 to 523 across, 72 to 770 down, the last 10 empty.
72 72 75 23 Heading 1, 20 point bold "Offer 46"
72 103 443 23 Paragraph "The work is done in the weeks agreed wit..."
372 97 150 11 TextFrame
! This text frame and the Paragraph at 72 103 are drawn over each other.
  372 97 101 11 Paragraph "Date: 13 January 2027"
72 136 451 624 Table, rows 1 to 31 of 33, columns 371+80, goes on to page 2 "Shelf no. 1 | 121.00"

Page 2 of 2, 595 x 842. Room for text: 72 to 523 across, 72 to 770 down, the last 639 empty.
72 72 451 58 Table, rows 32 to 33 of 33, columns 371+80, from page 1 "Shelf no. 32 | 152.00"
```

- **The text is for reading.** Here it shows at once that the frame with the date is over the text, and that two rows of the table
  stand alone on page 2. Its form may change in any version, so no program should take it apart; `Boxes` is for programs.
- **A line with `!`** names what is probably wrong: something off the paper, a text frame and other content drawn over each other, or a
  warning of `doc.Warnings`. Of the first two only a text frame that runs off the paper is in `doc.Warnings` too. A frame beside a text, around it
  or behind it gives none. Behind a text is a background drawn before it, and a picture drawn before it on which each line of the text that touches
  the picture lies whole: a letterhead over the page gives none, and a logo that covers a part of a line gives one. No such line does not mean that the page is right: judge the numbers too.
- **A long document** gives a long text. An empty line stands above each page, so this prints page 3 alone:
  `Console.WriteLine(doc.GetLayout().ToString().Split("\n\n")[3]);`
  A warning of `doc.Warnings` stands only on the first page it is about, so print `doc.Warnings` too.
  A text frame that is off the paper on later pages as well, as in a header, has a short line with `!` there.
- **`doc.ShowLayout = true`** draws a frame around each block with its name, over the finished pages. Nothing moves, and screen readers
  skip the frames. Take it out before the file is sent. It is only for the PDF, and changes nothing in RTF.

For a test there are the same blocks as objects. `Source` is the block you added, so you can ask where your table is:

```csharp sample=LayoutBoxes
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Offer 47" };
var section = doc.AddSection();
var table = section.AddTable();
table.AddColumn();
for (int i = 1; i <= 60; i++) table.AddRow($"Shelf no. {i}");
var total = section.AddParagraph("Total: 8,070.00");

var boxes = doc.GetLayout().Boxes;
var end = boxes.Last(box => box.Source == table);
var sum = boxes.Single(box => box.Source == total);
if (sum.PageNumber != end.LastPage) throw new Exception("The total is not on the page where the table ends.");
Console.WriteLine($"The table goes from page {end.FirstPage} to page {end.LastPage}, and ends {end.Bounds.Bottom:0} points beneath the top.");
```

A block that goes over several pages has a box on each, and `FirstPage` and `LastPage` say which. `Kind` and `Details` are text for people.

What is in a text frame, in boxes side by side (`AddSideBySide`) and in columns of text (`AddColumns`), is listed beneath them, moved to the right. Blocks that stay together (`AddKeepTogether`) are listed
one by one. Where they had to be divided, or a text was shortened (`MaxLines`), a line with `!` has the warning.

Headers and footers are listed too, on every page they are on.

**Not told:** what is inside the cells of a table, also a text frame there; whether a text frame in a box is over other content; colors and borders; single lines of text. Drawing on the pages after
`doc.Render()`, and files you opened, have no layout. The box of a text is as wide as its longest line, and may be white elsewhere.

## Threads

In short: make a new document for each request, and load fonts and images once and share them.

Many documents can be made at the same time. Each public class is of one of three kinds:

- **Shared freely.** A font face (`PdfFontFace`), a font family (`PdfFontFamily`), a font at a size
  (`PdfFont`) and an image (`PdfImage`) do not change after they are made; they have nothing a caller
  can set. Load them once and use them in any number of documents on any number of threads at the
  same time. The standard fonts and the built-in families are single objects that every document in
  the process uses, and they are safe for the same reason. A different setting is another object:
  `face.WithKerning(false)` gives the font's one face without kerning, the same object whenever and
  on whatever thread it is asked for, and `new PdfFontFamily(regular) { Name = "..." }` names a family
  when it is made. `WithFallback` gives a new family or font too. `FromBytes` copies the array it is given, and a pen copies its dash pattern. The
  small values `PdfColor`, `PdfRect`, `PdfSize`, `PageSize`, `Margins`, `TabStop` and `PdfPen` do not change
  either, and neither do a `PdfOpenOptions`, which is set when it is made and can be kept for every
  call to `Open`, and a `PdfWarning`. Static methods and properties can be called from any thread;
  what is passed to them still follows these rules, so a document given to `PdfDocument.Merge` is in
  use by that call. No setting is kept for the process: how a file is opened is said in each call.
  A `PdfFontCollection` is shared freely too, although it changes: any number of threads can register
  fonts and ask for them at the same time. Make one when the application starts and keep it for as
  long as the application runs. Asking for a font takes no lock: it waits neither for a registration
  nor for another thread, also not for one that asks for a name that is not there. A font is loaded
  by the thread that uses it first, and threads that ask for it at the same moment get the same face.
- **One thread at a time.** A `PdfDocument` and everything reached through it: its pages, a page's
  `PdfGraphics`, the form, the outline, the structure tree and the low-level objects. Create or open
  one for each request. Reading counts as use, because objects are read from the file when they are
  first asked for. So does being the source of `ImportPages` or `Merge`, which finishes the fonts
  and pages of the source; once that call has returned, the two documents have no object in common
  that can be changed. `PdfDocument.Warnings` is read on the thread that uses the document; the list
  it gives does not change afterwards, so that list can be handed to another thread, and opening the
  same bytes and doing the same with them gives an equal list. A `Document` (the flow model) with its sections, paragraphs, tables and
  styles is for one thread too while it is being built or changed. Nothing is tied to the thread
  that made it: documents made in parallel can be handed to one thread that merges them, as long as
  only one thread uses a document at any moment. Async code may go on on another thread after an `await`,
  as it does in a web application. Do not draw on the pages of one document in parallel, as
  with `Parallel.ForEach(pdf.Pages, ...)`: see [Two threads in one document](#two-threads-in-one-document).
  A named style (`ParagraphStyle`) belongs to the one
  document whose `Styles` it was added to and cannot be used in another, so no two documents share
  one. For the same styles in every document, write a method that adds them and call it for each.
- **Shared while nothing changes it.** A finished `Document` can be rendered, saved and exported to
  RTF by several threads at once; each `Render()` returns a `PdfDocument` that belongs to its caller.
  `GetLayout()` is a render too, and gives each caller a report of its own.
  `Document.Warnings` can be read meanwhile: every render of an unchanged document gives an equal
  list and puts it in place whole when it ends, so the list is that of the document whichever render
  ended last. Laying a document out reads its named styles and writes nothing to them or to its
  paragraphs, and reading the properties of its paragraphs meanwhile is reading too.
  The same goes for a `TextStyle`, a `PageSetup` or a `Borders` used in several documents. To
  reuse an existing PDF as a template, keep its bytes and call `PdfDocument.Open(bytes)` for each
  request, which is cheap because objects are read on demand. Any number of documents can be open
  from one array at once. Keep the array unchanged while a document opened from it, or a document
  its pages were imported into, is in use.

The culture of the thread makes no difference: the same document gives the same PDF and the same RTF
under every `CultureInfo.CurrentCulture`.

### Two threads in one document

When two threads use one `PdfDocument` at the same moment, the call that comes second throws
`InvalidOperationException` with a message that starts "Another thread is using this PdfDocument at this
moment". It changes nothing, and the call of the other thread goes on undisturbed. From `Parallel.ForEach` the
exception comes in an `AggregateException`. The remedy is in the program: draw one page after the other, or
[make a document on each thread and merge them](existing-pdfs.md#build-in-parallel-then-merge).

- **What is caught.** Drawing and ending a drawing, adding, moving, removing and importing pages, being the source of
  `ImportPages`, `Merge` or `DrawPage`, saving, links, adding and removing bookmarks, setting or flattening form
  fields, setting the document information, the language, or the size or rotation of a page, and asking for what
  leads to the parts of a document: `pdf.Form`, `pdf.Outline`, `pdf.Structure`, `pdf.Catalog`, `pdf.Trailer` or
  `page.Dictionary`.
- **What is not caught.** Two calls that do not overlap, so a program with this mistake can work in one run and
  throw in the next: a test that passes does not show that it is right. Two threads that draw on one page in turn
  get their drawing in any order. Reading, such as `page.Width`, `field.Value` or `pdf.Warnings`, changes
  to the objects that `page.Dictionary` and `pdf.Catalog` give, and `pdf.Security` are not
  looked at. A change to a single bookmark, such as `item.Page`, is refused in some cases and not in others. Nor
  is a `Document` of the flow model that one thread changes while another changes or renders it.
- The callback of `DrawPath` is part of that call. While it runs, no other thread can use the document.

## No setup, and nothing global

NuxPdf has nothing to set up before the first document, and no setting for the whole program.
`new Document()` and `new PdfDocument()` start from the same built-in defaults in every program, and
nothing elsewhere in the process can change them. What a document says about itself, such as its
font, language and author, is set on that document. Limits and strict reading are passed with each
call that reads a file: `PdfOpenOptions` to `PdfDocument.Open` and `OpenAsync`, `PdfImageOptions` to
`PdfImage.FromFile`, `FromStream` and `FromBytes`. Both are fixed when they are made, so one object can
be kept in a variable and used by every request.

```csharp sample=NoSetup
using NuxPdf;
using NuxPdf.Layout;

// Nothing to set up first. What a document says is set on the document itself.
var letter = new Document { Title = "Welcome", Language = "en-GB", FontSize = 12 };
letter.AddSection().AddParagraph("Welcome to the association.");
letter.Save("no-setup.pdf");

// Limits and strict reading are given to each call that reads a file.
var strict = new PdfOpenOptions { Strict = true, MaxDecodedSize = 16 * 1024 * 1024 };
var opened = PdfDocument.Open("no-setup.pdf", strict);
var logo = PdfImage.FromFile("logo.png", new PdfImageOptions { MaxPixels = 8_000_000 });
Console.WriteLine($"{opened.Pages.Count} page; the logo is {logo.PixelWidth} by {logo.PixelHeight} pixels.");
```

It prints:

```text output=NoSetup
1 page; the logo is 600 by 300 pixels.
```

What every document of an application should have, such as one author or one language, goes in a
method of the application that makes such a document, as `static Document NewLetter() => new() { Language = "en-GB" };`.

## Native AOT

NuxPdf, with `NuxPdf.Signing`, `NuxPdf.Hyphenation`, `NuxPdf.Fonts.Georgian`, `NuxPdf.Fonts.Armenian` and `NuxPdf.Fonts.Amharic`, works in a program that is published with Native AOT (`PublishAot`). Tried on Linux (x64) with .NET 10 and .NET 11; Windows
and macOS were not tried. Publishing needs a compiler beside the .NET SDK: on Linux for example `clang`,
on Windows the workload "Desktop development with C++" of Visual Studio. There is nothing to set in NuxPdf.

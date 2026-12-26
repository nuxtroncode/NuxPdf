---
title: How NuxPdf works
description: The two ways to make a PDF, sizes and defaults, what threads and requests can share, and why there is nothing to set up.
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
- Unless you say otherwise, the paper is Letter with margins of one inch, the text is 11-point Arimo, and
  the file is tagged for screen readers.
- A program that uses NuxPdf can be published trimmed, and as a single file.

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
  when it is made. `FromBytes` copies the array it is given, and a pen copies its dash pattern. The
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
under every `CultureInfo.CurrentCulture`. One exception: `AddNumbered` with a number below 0 writes the minus
sign of the culture at the moment you call it.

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
1 page; the logo is 240 by 120 pixels.
```

What every document of an application should have, such as one author or one language, goes in a
method of the application that makes such a document, as `static Document NewLetter() => new() { Language = "en-GB" };`.

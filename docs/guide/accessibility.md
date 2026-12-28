---
title: Accessibility
description: What NuxPdf does to make a PDF readable with a screen reader, what you have to supply, and what is not claimed.
order: 120
---

# Accessibility

A PDF is accessible when it carries tags: a hidden structure that tells a screen reader what is a
heading, a paragraph, a table cell or a picture, and in which order to read them. NuxPdf writes these
tags for every flowing `Document` unless you switch them off.

## What you have to supply

```csharp sample=AnAccessibleDocument
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document
{
    // What a screen reader announces first.
    Title = "Enrollment report",
    // So the text is read in the right language.
    Language = "en-US",
};
var section = doc.AddSection();

// Real headings, not paragraphs in bold.
section.AddHeading("Enrollment report");
section.AddHeading("By college", level: 2);

// Say what the picture tells, not what it is.
section.AddImage(PdfImage.FromFile("chart.png"), width: 200,
    altText: "Bar chart: Engineering has 412 students and Science has 187.");

var table = section.AddTable();
table.AddColumn();
table.AddColumn(80, TextAlignment.Right);
// A header row is marked as header cells for a screen reader.
table.AddHeaderRow("College", "Students");
table.AddRow("Engineering", "412");
table.AddRow("Science", "187");

doc.Save("accessible.pdf");
```

- A `Title`, and the `Language` of the text when it is not American English.
- Real headings, made with `AddHeading`, in order: level 2 beneath level 1.
- An `altText` for every picture that tells the reader something. A picture without one counts as
  decoration: it gets no tag, a screen reader skips it, and nothing warns of it. A document that
  holds nothing but such pictures is still saved with tags. A
  [barcode or a QR code](barcodes.md) without one is read as "Barcode: " or "QR code: " and what it holds, and a [chart](charts.md) as its title and its values.
- A header row for every table of data, made with `AddHeaderRow`.
- What each form field is for, where neither a `Label` nor the text beside the field in its line says it, as in a table: its `Description`.
- An embedded font. The built-in fonts and fonts from your own files are embedded. The standard
  `Helvetica`, `Times` and `Courier` are not.

## What NuxPdf does

- Headings, paragraphs, lists, tables with their header cells, pictures with their descriptions, links,
  [form fields](make-forms.md) and a table of contents are tagged, in reading order.
- A link has one tag, which holds all of its text: also where the link runs over several lines or on to the next page,
  and where it has more than one formatting. Texts that you add one after the other with `AddLink` for the same address, or
  with `AddInternalLink` and `AddPageReference` for the same bookmark, are one link. With anything between them that is
  shown, or a tab or a line break that you add, they are two.
- A [footnote](text-and-paragraphs.md#footnotes) has a tag of its own (`Note`) in that of the paragraph with its number, so it is read
  after the text the paragraph has on that page. The number is a link to it. Where a header row is repeated, its note is read once.
- [Carried forward and brought forward rows](tables.md#carried-forward-brought-forward) are marked as decoration, as repeated header rows are: a
  screen reader goes from the last row of a page to the next row of the table. The total at its end is an ordinary row.
- Where a line wraps, or you break it, and where a tab stands between two texts, there is a space for software that reads
  the tags, so that the words on both sides stay apart. Where a word is divided there is none.
- List items that follow each other, of every level, are tagged as one list. Anything between two items, such as
  a paragraph without a marker, starts another.
- Each cell of a header row is tagged as the header of its column (`Scope`). A cell cannot be marked as the
  header of its row.
- A row that has no cell of its own, because cells joined from the rows above cover all of it, is no row for a screen
  reader: the cells that cover it are tagged as joined over one row fewer.
- Headers, footers, borders, backgrounds and the dots before a page number are marked as decoration,
  so a screen reader skips them.
- A link in a header or a footer has a tag all the same, as every link must. The same link on all pages has one, after the
  content of the document, so that it is not read on every page.
- The language, the title and the metadata of the document are written.

## A table that is only layout

A table that only puts things side by side, such as a picture beside text or a sheet of labels, holds
no data in rows and columns. NuxPdf has no setting that says so: every table is tagged as a table, and
a screen reader announces it as one, with its rows and cells. What you can do:

- Put the content in the order in which it is to be read. A table is read row by row, and each row from
  the first cell to the last, so the text must make sense in that order without the grid.
- Do not use `AddHeaderRow` in such a table. It tells a screen reader that the row names the columns.
- Where you can, use what is not tagged as a table. For two or three pieces of text on one line, use a
  paragraph with tab stops. For a box at a fixed place on the page, use a text frame: its paragraphs
  are read where the frame was added. For lines around text, use the `Borders` of a paragraph.
- For output that is only printed, such as labels, `Tagged = false` leaves out all tags of the document.

## Without tags

```csharp sample=WithoutTags
using NuxPdf;
using NuxPdf.Layout;

// Smaller and faster to make, but a screen reader gets no structure from it.
var doc = new Document { Title = "Scratch", Tagged = false };
doc.AddSection().AddParagraph("A file that only a program will read.");
doc.Save("untagged.pdf");
```

## Tag what you draw yourself

```csharp sample=TagWhatYouDraw
using NuxPdf;
using NuxPdf.Layout;

var pdf = new PdfDocument { Language = "en-US" };
pdf.Info.Title = "Certificate";
var g = pdf.AddPage(PageSize.Letter).Graphics;

// An element of the structure, and what is drawn between Begin and End belongs to it.
var heading = pdf.Structure.Root.AddChild("H1");
g.BeginMarkedContent(heading);
g.DrawString("Certificate", new PdfFont(PdfFontFamily.Arimo.Bold, 24), PdfColor.Black, 72, 90);
g.EndMarkedContent();

// Decoration, which a screen reader skips.
g.BeginArtifact();
g.DrawLine(PdfPen.Black(), 72, 100, 540, 100);
g.EndMarkedContent();

// A picture needs a description.
var figure = pdf.Structure.Root.AddChild("Figure");
figure.AltText = "Seal of the association";
g.BeginMarkedContent(figure);
g.DrawImage(PdfImage.FromFile("logo.png"), 72, 120, width: 120);
g.EndMarkedContent();

pdf.Save("certificate.pdf");
```

- An element is added with `AddChild` and the name of its type in the PDF standard, such as `H1`, `P` or
  `Figure`, in the order in which it is to be read. Every `BeginMarkedContent` and `BeginArtifact` needs an
  `EndMarkedContent`.
- Set the `Title` and the `Language` of the `PdfDocument` yourself: it starts without them.
- For text in another language than that of the document, set the `Language` of its element:
  `element.Language = "es"`. A flowing `Document` has one `Language` for all of its text and no way to give a
  paragraph another.

## Say that a file is PDF/UA

NuxPdf writes no PDF/UA identifier, the entry in the metadata by which a file says that it conforms. It is your
statement, not NuxPdf's: add it to a file that you have checked with a validator and read through yourself, and
have the validator check the new file too. Without the identifier a validator reports at least that it is missing.

```csharp sample=SayThatItIsPdfUa
using NuxPdf;

// A file that you have checked.
var pdf = PdfDocument.Open("accessible.pdf");

pdf.AddMetadata("http://www.aiim.org/pdfua/ns/id/", "pdfuaid", new Dictionary<string, string> { ["part"] = "1" });

pdf.Save("accessible-ua.pdf");
```

A file that you open and that says it is PDF/UA goes on saying so when it is only saved, also with another title or author. After any other change,
or when you asked for something it can be changed with, such as `Form`, `Outline` or the `Graphics` of a page, saving takes the statement out, and
`pdf.Warnings` has a `ConformanceMarkRemoved` that gives the reason: a drawing or a page without tags is enough to make it untrue. It
goes too when you clear the title, or protect the file without `PdfPermissions.ExtractForAccessibility`. When you have
checked the new file, say it again as above. A program that calls `AddMetadata` with that line keeps the statement whatever it changes.

In a program that saves as [PDF/A](pdf-a.md), call `AddMetadata` with the same line before you save. NuxPdf then writes the description of
it that PDF/A asks for, and the file can say both. Put there in another way, the identifier makes a PDF/A file fail its own check.

## What is not claimed

- NuxPdf does not claim that its output conforms to PDF/UA, the accessibility standard for PDF. Its
  sample files are checked against the PDF/UA-1 rules with veraPDF on every change, and they do not
  pass all of them.
- A table cannot be marked as layout only: see [above](#a-table-that-is-only-layout).
- [PDF/A](pdf-a.md), the standard for archiving, is about other things: a file that NuxPdf saves as PDF/A says nothing about its tags by that.
- A program can only check part of what makes a document accessible. Whether a description fits its
  picture, and whether the headings make sense, is for a person to judge.
- What you draw yourself with `page.Graphics` is not tagged unless you tag it. A picture drawn with
  `g.DrawImage` is tagged only inside `g.BeginMarkedContent` for an element you made, and its
  description is that element's `AltText`. Nothing warns when it is missing. A link made with
  `page.AddLink` has no tag. A `PdfDocument`
  whose `Structure` you have used is saved with tags, even when nothing in it got one. The element has to
  come from the `Structure` of the document you draw on: one of another document throws
  `ArgumentException`. Elements can be in one another 500 deep.
- Tags of pages imported from another PDF are not carried over, nor are those of the links and form fields on them. The
  document that receives the pages keeps its own tags as they are. What you draw on such a page with
  `g.BeginMarkedContent` gets its tag, and the text that was there stays without one.

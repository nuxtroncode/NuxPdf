---
title: Accessibility
description: Save as PDF/UA. What NuxPdf does to make a PDF readable with a screen reader, what you have to supply, and what only a person can check.
order: 120
---

# Accessibility

A PDF is accessible when it carries tags: a hidden structure that tells a screen reader what is a
heading, a paragraph, a table cell or a picture, and in which order to read them. NuxPdf writes these
tags for every flowing `Document` unless you switch them off.

**`PdfUA` makes the file say that it is PDF/UA-1,** the standard for such files, and stops you where NuxPdf can see that it is not. That is what a
program can check. Whether a description fits, the headings are right and the order makes sense, only a person can tell. Read the file through, best with a
screen reader, before you send it. By setting `PdfUA` you make the statement. It is no legal confirmation.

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
    // Saving then names what is missing, and the file says that it is PDF/UA.
    PdfUA = PdfUALevel.UA1,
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

- A `Title`, and the `Language` of the text. It starts as `"en-US"`; for `PdfUA` you have to set it, also to that.
  Where most of the text is in another alphabet than that language, such as Russian in a document that is still `"en-US"`, `doc.Warnings` has a warning of the kind
  `LanguageMismatch`. Only sentences outside of tables count for that: names, addresses, lists of parts, quotations and a second language beside the first are no reason for it. German that is marked as English is not found out: both have the same letters.
- Real headings, made with `AddHeading`, in order: level 2 beneath level 1. One without text does not count.
- An `altText` for every picture that tells the reader something. A picture without one counts as
  decoration: it gets no tag, a screen reader skips it, and nothing warns of it. With `PdfUA` it is refused, and
  `altText: ""` says that it is decoration. A document that holds nothing but such pictures is still saved with tags. A
  [barcode or a QR code](barcodes.md) without one is read as "Barcode: ", "QR code: " or "Data Matrix: " and what it holds, and a [chart](charts.md) as its title and its values.
- A header row for every table of data, made with `AddHeaderRow`.
- What each form field is for, where neither a `Label` nor the text in its line says it, as in a table: its `Description`. The text that counts stands right before
  a text field or a drop-down, and right after a check box or a radio button.
- An embedded font. The built-in fonts and fonts from your own files are embedded. The standard
  `Helvetica`, `Times` and `Courier` are not.

## Save as PDF/UA

Set `PdfUA = PdfUALevel.UA1` on a `Document`, as above, or on a `PdfDocument`. For a file that is also to be kept for years, set
[`PdfA`](pdf-a.md) beside it: one file can be both. What is in the way stops the save with an `InvalidOperationException`, and nothing is written. The
message names everything at once, for both standards, each with the first page that has it and with what to do:

| In the way | Does a validator see it? |
|---|---|
| No title, no tags; no language, or one that is not written like `"en"` or `"en-US"`, of the document or of a tag; a heading that leaves out a level, or a first one that is not of level 1 | Yes |
| **A language that nobody set.** A German text would pass as American English, and be read aloud so | **No** |
| **A picture whose `AltText` is null** | **No** |
| **A form field or a radio button with no `Label`, no `Description` and no text right before it in its line,** or right after it for a check box and a radio button. It would be read as its name or value, such as "f12" | **No** |
| Something drawn that has no tag and is not marked as decoration | Yes; of a page placed with `DrawPage`, no |
| A tag of the type `Form` that is not that of a form field | Yes |
| A link made with `page.AddLink`; a tag the standard does not have, or a part of a table or list outside of one; a figure without a description | Yes |
| Text in a standard font such as Helvetica; a character the font lacks | Yes |
| Protection without `PdfPermissions.ExtractForAccessibility` | Yes |
| A file that was opened, pages imported from one or from a document without tags, low-level objects that were asked for | In part. NuxPdf does not check them |

And this is left to you. No program tells you of it:

| PDF/UA asks | What NuxPdf does | Look at |
|---|---|---|
| The order makes sense | Tags follow the order in which you add things | Text frames, which are read where they were added |
| Headings are headings | `AddHeading` | Bold paragraphs that ought to be headings |
| Descriptions help | Charts and codes get one, pictures must have one | Whether it says what the picture tells |
| Tables have header cells | `AddHeaderRow` | Tables without one: they are not refused |
| Each part names its language | One for a `Document`, and one for a paragraph that you give its own; one for each tag when you draw | Quotations in another language |
| Meaning not by color alone, enough contrast | Nothing | All colors |
| Decoration is decoration | Headers, footers and lines are | A notice that is only in a header is not read, but in that of the first page it is |
| Links say where they lead | The address is the description | Texts such as "click here" |

`PdfDocument.Merge` keeps the setting where all documents have it: give the merged file a title, and it is PDF/UA too. Pages of a file that was opened are refused. A file that is saved as PDF/UA can be [signed](signing.md) afterwards and stays PDF/UA.

## Merge accessible documents

`PdfDocument.Merge` and `ImportPages` bring the tags of the pages along, also from files that another program tagged. The parts follow one another, each with the tags it had
and in its own language. Three things to look at:

- **A part without tags.** `Warnings` then has one of the kind `TagsIncomplete`, and a file made with `Merge` does not say that all of it is tagged. Tag every part.
- **The title and the language** of the whole. Set `Info.Title`. `Merge` sets `Language` where all parts have the same, and so does `ImportPages` into a `new PdfDocument()`.
- **Pages taken out of a document.** Of a table that goes over two pages, the second page comes without the header row, which is on the first. And the first heading that is left can be
  one of level 2. A tag that also holds something on a page that stays behind comes without its words, such as the description of a picture or the summary of
  a table: they can tell what is on that page.
- **Marks with very high numbers.** The list of the tags of a page is as long as the highest number of a mark on it. NuxPdf fills up such lists with at most 4,000,000 empty places in one
  document, except where the file has them itself. Tags beyond that stay behind, and `Warnings` says so.

What you draw on an imported page that has tags is decoration, such as a page number or a stamp, and is not read aloud. To have it read, use the
`Structure` of the merged document, as on a page of your own. The tags of a file can lead to one another (`/Ref`), and these links are not kept.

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
  a paragraph without a marker, starts another. The lists of a [Markdown text](markdown.md) are tagged as they are in one another: what is in a point,
  also a second paragraph, a table or a list, is in the tag of that point.
- Each cell of a header row is tagged as the header of its column (`Scope`). A cell cannot be marked as the
  header of its row.
- A row that has no cell of its own, because cells joined from the rows above cover all of it, is no row for a screen
  reader: the cells that cover it are tagged as joined over one row fewer.
- Headers, footers, borders, backgrounds and the dots before a page number are marked as decoration,
  so a screen reader skips them. Two are read, as they are there once: the [header of the first page](page-setup.md#another-header-or-footer-on-the-first-page-on-even-pages-or-on-the-last-page)
  of a section, before its text, and the footer of the last page, after it.
- A link in a header or a footer has a tag all the same, as every link must. The same link on all pages has one, after the
  content of the document, so that it is not read on every page.
- The language, the title and the metadata of the document are written.

## A table that is only layout

Every table is tagged as a table, and a screen reader announces it as one, with its rows and cells. A picture beside text or the address
beside the data of an invoice is no table: use [`AddSideBySide`](tables.md#side-by-side-without-a-table). A screen reader reads its first box from
top to end, then the next, and says nothing of a table.

Where it has to be a table, such as the grid for a sheet of labels:

- Put the content in the order in which it is to be read. A table is read row by row, and each row from
  the first cell to the last, so the text must make sense in that order without the grid.
- Do not use `AddHeaderRow` in such a table. It tells a screen reader that the row names the columns.
- For two or three pieces of text on one line, use a paragraph with tab stops. For a box at a fixed place on the page, use a text frame: its paragraphs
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
- With `pdf.PdfUA = PdfUALevel.UA1` a save is refused where something was drawn outside of a tag and not marked as decoration. Set it before you add
  form fields with `page.AddField` or [comments](comments.md) with `page.AddComment`, so that they get their tags. A table cannot have header cells here, which only the tables of a `Document` have.
- For text in another language than that of the document, set the `Language` of its element:
  `element.Language = "es"`. In a flowing `Document`, set the `Language` of the paragraph: `paragraph.Language = "es"`, and for
  some words of it `AddText("buena fe", new TextStyle { Language = "es" })`: see [Words in another language](text-and-paragraphs.md#words-in-another-language).

## Say that a file is PDF/UA

For a document that you make, [set `PdfUA`](#save-as-pdf-ua). A file that you open cannot be saved with it, as NuxPdf does not check what is in a file. Where you
have checked such a file with a validator and read it through yourself, you can add the entry in the metadata by which it says that it conforms. Have the
validator check the new file too.

```csharp sample=SayThatItIsPdfUa
using NuxPdf;

// A file that you have checked.
var pdf = PdfDocument.Open("certificate.pdf");

pdf.AddMetadata("http://www.aiim.org/pdfua/ns/id/", "pdfuaid", new Dictionary<string, string> { ["part"] = "1" });

pdf.Save("certificate-ua.pdf");
```

A file that you open and that says it is PDF/UA goes on saying so when it is only saved, also with another title or author. After any other change,
or when you asked for something it can be changed with, such as `Form`, `Outline` or the `Graphics` of a page, saving takes the statement out, and
`pdf.Warnings` has a `ConformanceMarkRemoved` that gives the reason: a drawing or a page without tags is enough to make it untrue. It
goes too when you clear the title, or protect the file without `PdfPermissions.ExtractForAccessibility`. When you have
checked the new file, say it again as above. A program that calls `AddMetadata` with that line keeps the statement whatever it changes.

## What is not claimed

- That a file saved with `PdfUA` is accessible, or meets a law. It passes what a program can check: a sample that uses it is held to the PDF/UA-1 rules with
  veraPDF on every change. NuxPdf itself does not replace a validator. PDF/UA-2 is not written.
- A `Document` without `PdfUA` does not say that it is PDF/UA, and nothing is checked.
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
- Tags of pages imported from another PDF come along: see [Merge accessible documents](#merge-accessible-documents).

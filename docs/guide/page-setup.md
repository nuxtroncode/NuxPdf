---
title: Page size, margins, headers and footers
description: Paper size, landscape pages, margins, headers and footers with page numbers, and sections with a page setup of their own.
order: 40
---

# Page size, margins, headers and footers

## Page size and margins

```csharp sample=PageSizeAndMargins
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "A4 landscape" };
doc.PageSetup = new PageSetup
{
    // Without this, the paper is PageSize.Letter.
    Size = PageSize.A4,
    Landscape = true,
    // All four margins. Or: new Margins(top, right, bottom, left).
    Margins = new Margins(PdfUnit.Mm(20)),
};

doc.AddSection().AddParagraph("A4, landscape, with 20 mm margins.");
doc.Save("a4-landscape.pdf");
```

- `PageSize` has `Letter`, `Legal`, `Tabloid`, `A3`, `A4` and `A5`. For any other size write
  `new PageSize(width, height)`, in points. A width or height that is 0, below 0, NaN or infinite is no size:
  setting `PageSetup.Size` to it throws `ArgumentOutOfRangeException`.
- The margins are one inch (72 points) on every side unless you set them.
- `PdfUnit.Inch`, `PdfUnit.Mm` and `PdfUnit.Cm` turn a measure into points.

## Headers, footers and page numbers

```csharp sample=HeaderAndFooter
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Annual report" };
var section = doc.AddSection();

section.Header.AddParagraph("Annual report").Alignment = TextAlignment.Right;

// The name on the left, and "Page 2 of 3" at the right margin.
var footer = section.Footer.AddParagraph();
footer.TabStops.Add(TabStop.RightEdge());
footer.AddText("Northwind Traders").AddTab();
footer.AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

for (int i = 1; i <= 80; i++)
{
    section.AddParagraph($"Paragraph {i} of the report.");
}

doc.Save("header-footer.pdf");
```

- `section.Header` and `section.Footer` take what a section takes: paragraphs, tables, images.
- `AddPageNumber()` writes the number of the page, and `AddPageCount()` the number of pages in the
  document. The count is known only once the document is laid out, so it is laid out again until the
  count stays the same, six times at most. Where a count in the text of a page moves pages, so that it
  never stays the same, the count of the last layout is written where that layout left room for it: the
  number is right, and it may have the space of one digit more beside it. Page references
  (`AddPageReference`) are made the same way.
- `AddPageNumber()` in a table in the text writes the number of the page its line stands on, in a row that
  is divided between pages too. In a header row that is repeated it is the number of each page. The row has
  room for the widest of these, so its text is broken into lines at the same places on every page. On a page
  with a shorter number a line may end a little short of its edge.
- `PageSetup.HeaderDistance` and `FooterDistance` say how far the header and the footer are from the
  edge of the paper. Both are half an inch (36 points) unless you set them.
- A header that reaches past the top margin moves the text down, and a footer that reaches past the
  bottom margin ends it higher. Where they would leave less than one line of text at `doc.FontSize`, the
  text gets a third of the height between the margins and is drawn over the header or footer that is too
  tall. A line or a picture that starts a page beneath a tall header and would pass the edge of the paper
  starts higher, over the header, if the paper is high enough for it. A table row does so only where its
  text or a picture in it would pass the edge. In all these cases `doc.Warnings` has a warning of the kind
  `HeaderOrFooterTooTall` with the number of the section, the height of the header or footer and the room
  there is for it. Where the margins themselves leave less than a line, the warning says that instead.

## Sections with a page setup of their own

```csharp sample=SectionsWithTheirOwnPageSetup
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Report with a wide appendix" };
doc.PageSetup = new PageSetup { Size = PageSize.A4 };

var report = doc.AddSection();
report.Footer.AddParagraph("Report");
report.AddParagraph("This section is portrait.");

// A section starts on a new page. Its page setup is the document's until you change it here.
var appendix = doc.AddSection();
appendix.PageSetup.Landscape = true;
appendix.Footer.AddParagraph("Appendix");
appendix.AddParagraph("This section is landscape and has a footer of its own.");

doc.Save("sections.pdf");
```

Every section starts on a new page, and one you leave empty is a page with its header and footer. A document
without any section is saved as one empty page, so a report with nothing to say still opens. A section has its own header and footer, and uses the document's
`PageSetup` until it has one of its own.

- `section.PageSetup` is never `null`. Reading it for the first time gives the section a copy of the
  document's, so what you change on it is changed for this section alone. Do not test it for `null`:
  any reading makes that copy, also by a debugger or a serializer.
- Set the document's `PageSetup` first. A section that has its own copy does not follow a later change
  to the document's. A section whose `PageSetup` you never read or set follows it, and so does one
  whose `PageSetup` you set back to `null`.
- A new `PageSetup` does not start from the document's. It is Letter with margins of one inch, so
  `appendix.PageSetup = new PageSetup { Landscape = true }` would put the appendix of this A4 report on
  Letter paper.

## Not supported

- A section has one header and one footer. There is no different header for the first page or for odd
  and even pages.
- Page numbers count through the document and do not start again with a section. Where they have to, make a document for
  each part and [merge them](existing-pdfs.md#merge-documents-you-just-made): each keeps its own "Page 1 of 3". The merged
  file has no tags for screen readers.
- In a paragraph of the text itself, `AddPageNumber()` gives the page the paragraph starts on, also where
  the paragraph goes on to the next page.

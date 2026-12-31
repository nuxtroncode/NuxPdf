---
title: Page size, margins, headers and footers
description: Paper size, landscape, margins, headers and footers with page numbers, blocks kept on one page, sections with a page setup of their own.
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
    // Without this, the paper goes by doc.Language: PageSize.Letter for "en-US".
    Size = PageSize.A4,
    Landscape = true,
    // All four margins. Or: new Margins(top, right, bottom, left).
    Margins = new Margins(PdfUnit.Mm(20)),
};

var section = doc.AddSection();
section.AddParagraph("A4, landscape, with 20 mm margins.");
section.AddImage(PdfImage.FromFile("photo.jpg"), width: 560, altText: "The harbour at sunrise");
doc.Save("a4-landscape.pdf");
```

- **Without a size the paper goes by `doc.Language`,** by the country in it: Letter for the United States, Canada, Mexico, the
  Philippines and nine other countries of America (Belize, Chile, Colombia, Costa Rica, El Salvador, Guatemala, Nicaragua,
  Panama, Venezuela), and A4 for all others. The list is that of Unicode (CLDR). A language without a country is taken for its
  main one: "en" has Letter, "de", "fr" and "es" have A4. "es-419", Latin America, has Letter. A size you set always wins.
- The language can be set after the sections. Set it before you work out places from `doc.PageSetup.Size`: that is
  the size at the moment you read it. For labels, forms on printed paper and frames at fixed places, set the size too.
- `PageSize` has `Letter`, `Legal`, `Tabloid`, `A3`, `A4` and `A5`. For any other size write
  `new PageSize(width, height)`, in points. A width or height that is 0, below 0, NaN or infinite is no size:
  setting `PageSetup.Size` to it throws `ArgumentOutOfRangeException`.
- The margins are one inch (72 points) on every side unless you set them. Margins that leave no room are taken as they
  are, and there is no warning for that. Where they leave no width, each line has one letter; where they leave no height,
  each page has one line. A table row is not divided there: when text of it is beneath the paper, `doc.Warnings` says so. A
  left margin wider than the page, or a top margin higher than it, puts all text off the paper.
- A page can be of any size, without a warning. The PDF standard's notes on what viewers can handle give 14,400 units
  (200 inches, 5.08 m) for the longest side, so a longer banner or drawing may not be shown everywhere.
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
footer.AddText("Tillerby Traders").AddTab();
footer.AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();

for (int i = 1; i <= 80; i++)
{
    section.AddParagraph($"Day {i}: {20 + i * 37 % 60} boats called, and {3 + i * 7 % 15} of them stayed for the night.");
}

doc.Save("header-footer.pdf");
```

- `section.Header` and `section.Footer` take what a section takes: paragraphs, tables, images.
- `AddPageNumber()` writes the number of the page, and `AddPageCount()` the number of pages in the
  document, unless [the numbers start again](#page-numbers-that-start-again). The count is known only once the document is laid out, so it is laid out again until the
  count stays the same, six times at most. Where a count in the text of a page moves pages, so that it
  never stays the same, the count of the last layout is written where that layout left room for it: the
  number is right, and it may have the space of one digit more beside it. Page references
  (`AddPageReference`) are made the same way. With [numbers of another kind](#roman-numbers-letters-and-a-prefix) it is laid out ten times at most.
- `AddPageNumber()` in a table in the text writes the number of the page its line stands on, in a row that
  is divided between pages too. In a header row that is repeated it is the number of each page. The row has
  room for the widest of these, so its text is broken into lines at the same places on every page. On a page
  with a shorter number a line may end a little short of its edge. A number that is wider than its column is cut
  and goes on in the next line. Where the page ends between the two lines, both show the number of the page
  the number starts on.
- `PageSetup.HeaderDistance` and `FooterDistance` say how far the header and the footer are from the
  edge of the paper. Both are half an inch (36 points) unless you set them.
- A header that reaches past the top margin moves the text down, and a footer that reaches past the
  bottom margin ends it higher. Where they would leave less than one line of text at `doc.FontSize`, the
  text gets a third of the height between the margins and is drawn over the header or footer that is too
  tall. A line or a picture that starts a page beneath a tall header and would pass the edge of the paper
  starts higher, over the header, if the paper is high enough for it. A table row does so only where its
  text or a picture in it would pass the edge. In all these cases `doc.Warnings` has a warning of the kind
  `HeaderOrFooterTooTall` with the number of the section, the pages it is on where the section has headers or
  footers of its own for some, the height of the header or footer and the room there is for it. Where the margins themselves leave less than a line, the warning says that instead.

## Another header or footer on the first page, on even pages or on the last page

A letter with a letterhead on its first page and terms on its last:

```csharp sample=LetterheadAndTerms
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Quotation 2027-0113" };
var letter = doc.AddSection();

// Only on the first page.
letter.FirstPageHeader.AddHeading("Tillerby Traders");
letter.FirstPageHeader.AddParagraph("12 Harbour Road, Springfield");
// On the pages after it.
letter.Header.AddParagraph("Tillerby Traders, quotation 2027-0113");

letter.Footer.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();
// Only on the last page. It takes the place of the footer, so the page number is in it too.
letter.LastPageFooter.AddParagraph("Terms: this quotation is valid for 30 days. Payment is due 14 days after delivery.");
letter.LastPageFooter.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();

for (int i = 1; i <= 50; i++) letter.AddParagraph($"Cabin {i}: new lamps and cables, {180 + i * 45 % 130}.00 dollars.");

doc.Save("quotation.pdf");
```

A letterhead that is a PDF already, from a designer for one, is drawn under the finished letter: see
[A page of another PDF on a page](drawing.md#a-page-of-another-pdf-on-a-page).

A letter for an envelope with a window has the address at a fixed place, in a [text frame](labels-and-fixed-positions.md#boxes-at-fixed-positions):

```csharp sample=LetterForAWindowEnvelope
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Your order 118", Language = "en-GB" };    // A4 paper, for the country
var letter = doc.AddSection();
letter.FirstPageHeader.AddParagraph().AddBold("Tillerby Traders").AddText(", 12 Harbour Road, Springfield");

// The address, where the window of the envelope is: measured from the edges of the paper. Measure your envelope.
var address = letter.AddTextFrame(left: PdfUnit.Mm(25), top: PdfUnit.Mm(50), width: PdfUnit.Mm(80));
address.HorizontalReference = FrameReference.Page;
address.VerticalReference = FrameReference.Page;
address.Height = PdfUnit.Mm(30);    // that of the window: a longer address gives a warning
address.AddParagraph("Ada Winter\n1 Quay Street\nLittleport\nCB6 1AA");

// A frame takes no room, so the text needs space above it: from the top margin to 95 mm beneath the edge.
letter.AddSpacer(PdfUnit.Mm(95) - doc.PageSetup.Margins.Top);
letter.AddParagraph("1 March 2027").Alignment = TextAlignment.Right;
letter.AddHeading("Your order 118");
letter.AddParagraph("Dear Ada Winter,");
letter.AddParagraph("Thank you for your order. We deliver it on 9 March, between eight and twelve, and call you the day before.");
letter.AddParagraph("Kind regards");
letter.AddParagraph("Eva Lindgren").SpaceBefore = 36;    // room to sign

doc.Save("window-letter.pdf");
// Empty when the address has room in the window.
foreach (var warning in doc.Warnings) Console.WriteLine(warning);
```

For many letters, make a section like this for each person.

A report that is printed on both sides, with a title page:

```csharp sample=LeftAndRightPages
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Printed on both sides" };
var section = doc.AddSection();

// On pages 1, 3, 5: the number on the right. On pages 2, 4, 6: on the left.
section.Footer.AddParagraph().AddPageNumber().Alignment = TextAlignment.Right;
section.EvenPageFooter.AddParagraph().AddPageNumber();

// A title page without a header and a footer: one that is empty stays empty with an empty paragraph.
section.Header.AddParagraph("Annual report");
section.FirstPageHeader.AddParagraph();
section.FirstPageFooter.AddParagraph();

section.AddHeading("Annual report");
section.AddImage(PdfImage.FromFile("photo.jpg"), width: 468, altText: "The harbour at sunrise");
section.AddPageBreak();
for (int i = 1; i <= 80; i++) section.AddParagraph($"Day {i}: {20 + i * 37 % 60} boats called, and {3 + i * 7 % 15} of them stayed for the night.");

doc.Save("both-sides.pdf");
```

- `section.FirstPageHeader` and `FirstPageFooter`, `EvenPageHeader` and `EvenPageFooter`, and `LastPageHeader` and `LastPageFooter` are filled as
  `Header` and `Footer` are. Each takes the place of the ordinary one on its page, so a page number has to be in it too. One that you leave empty changes
  nothing: that page has the same as the others. For no header at all add an empty paragraph to it.
- They are those of one section. For terms at the end of the document, fill `LastPageFooter` of the last section.
- The first page and the last go before an even one. A page that is first and last, as in a letter of one page, has the header of the first and the footer of
  the last. Even is the number that the page shows: a section that starts with page 2 starts with an even page.
- The last page is the one the text ends on. Where the last footer has no room beneath the text, the end of the text goes on to one more page: two
  lines of a paragraph, the last row of a table, and what is kept with it. Where nothing can go on, the footer has a page without text. The text of the
  section is laid out three times at most for this.
- One page can have more room for the text than another then. A table row that is not divided, a line, or text or [blocks](#start-a-new-page-and-keep-blocks-on-one-page) that are kept together, for which a page is too low, go on to one of
  the next two pages if they have room there, and the space before them stays empty. `AddPageBreak(unlessRoomFor: 200)` looks at the page it is on, and starts no other from the top of one. A picture in a table is made small enough for the page with the least room.
- A screen reader reads the header of the first page before the text and the footer of the last page after it. The other headers and
  footers are marked as decoration.

## Page numbers that start again

Several letters, invoices or delivery notes in one file, each with its own "Page 1 of 2":

```csharp sample=PageNumbersThatStartAgain
using NuxPdf;
using NuxPdf.Layout;

// Any data will do: here the number of a delivery note, and how many articles it has.
var notes = new[] { (Number: "D-1001", Articles: 40), (Number: "D-1002", Articles: 12) };

var doc = new Document { Title = "Delivery notes of 5 March 2027" };
foreach (var note in notes)
{
    var section = doc.AddSection();
    section.FirstPageNumber = 1;
    section.AddHeading($"Delivery note {note.Number}");

    var table = section.AddTable();
    table.AddHeaderRow("Article", "Quantity");
    for (int i = 1; i <= note.Articles; i++) table.AddRow($"Mooring rope, {i * 5} m", $"{1 + i % 4}");

    // "Page 1 of 2" and "Page 2 of 2" on the first note, "Page 1 of 1" on the second.
    section.Footer.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();
}

doc.Save("delivery-notes.pdf");
```

- `section.FirstPageNumber` is the number of the first page of the section. A section where you do not set it counts on
  from the one before it (it is `null`), so for a letter of several sections set it on the first of them only.
  Less than 1, or more than 1,000,000,000, throws `ArgumentOutOfRangeException`.
- `AddPageCount()` writes the last number before the numbers start again. With a first number of 1 that is the number of
  pages of this letter. Three pages that start at 5 are "Page 5 of 7" to "Page 7 of 7".
- A table of contents and `AddPageReference` write the number that is on the page they lead to. Two pages of a file can have the
  same number; links and bookmarks lead to the right one.
- A viewer shows these numbers in its page box, as in "1 (3 of 10)": the file has page labels where the number of a page is not its
  place in the file. `doc.Warnings`, `pdf.Pages` and `RemovePage` count through the file.
  They come along when the file is merged with others. Pages that you remove or insert in the rendered file afterwards do not change these labels, so
  they no longer match the numbers on the pages: see [Remove and move pages](existing-pdfs.md#remove-and-move-pages).
- Nothing is merged, so the file keeps its tags for screen readers, its bookmarks and its links.

## Roman numbers, letters and a prefix

```csharp sample=RomanNumbersAndAPrefix
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Water report" };
doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet

// i, ii, iii: give the first number as it is written.
var front = doc.AddSection();
front.PageNumberFormat = "i";
front.AddParagraph().AddBold("Contents");
front.AddTableOfContents();

// 1, 2, 3. A section that sets a format starts its numbers again.
var report = doc.AddSection();
report.PageNumberFormat = "1";
report.AddHeading("Results");
foreach (string part in new[] { "Clear water", "After rain", "Next year" }) report.AddHeading(part, level: 2);

// A-1, A-2, with the place in the whole document beside it.
var appendix = doc.AddSection();
appendix.PageNumberFormat = "A-1";
appendix.AddHeading("Appendix A: Measurements");
appendix.AddParagraph("This is page ").AddDocumentPageNumber().AddText(" of ").AddDocumentPageCount().AddText(" in the file.");

foreach (var section in doc.Sections) section.Footer.AddParagraph("Page ").AddPageNumber();

doc.Save("water-report.pdf");
```

- `section.PageNumberFormat` is the first number as it is written: `"1"`, `"i"` or `"I"` for roman numbers, `"a"` or `"A"` for letters. What
  stands in front of it stands in front of every number: `"A-1"` gives A-1, A-2, A-3, and `"B.i"` gives B.i, B.ii. A space, a letter
  right before a letter or a digit before the 1 is refused with an `ArgumentException` that says what to write: `"vii"` is no format.
- A section that sets it starts its numbers again at 1. For another start set `FirstPageNumber` too: with `"i"` and 5 the first page is v.
  A section that sets neither goes on as the one before it. One that sets `FirstPageNumber` alone has 1, 2, 3 again.
- `AddPageCount()` is the last number of that kind: "ii of iv", "A-1 of A-4". A table of contents, `AddPageReference`, a heading with a number in it and the
  page box of a viewer have the numbers as the pages show them.
- `AddDocumentPageNumber()` writes the place of the page in the whole document, and `AddDocumentPageCount()` the number of all its pages:
  always 1, 2, 3, whatever the sections set.
- After z comes aa, then bb, as viewers write it. Roman numbers over 3,999 and letters over 780 go on in digits.
- A number is not divided at the end of a line, also where its prefix has a hyphen, unless it is wider than the line, as twenty letters in a narrow
  column of a table are. The numbers in such a place are right too, but there can be too much or too little space beside them.

## Start a new page, and keep blocks on one page

```csharp sample=BlocksThatStayTogether
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Hire agreement" };
var section = doc.AddSection();
section.AddHeading("Hire agreement");
for (int i = 1; i <= 24; i++) section.AddParagraph($"{i}. Rule {i} of the house rules is part of this agreement.");

// A new page, unless this one has room for 200 points: the heading, the table and some text.
section.AddPageBreak(unlessRoomFor: 200);
section.AddHeading("What is hired", 2);
// A table with its title above and its note beneath, on one page.
var hired = section.AddKeepTogether();
hired.AddParagraph().AddBold("Table 1: The rooms");
var table = hired.AddTable();
table.AddHeaderRow("Room", "Seats");
table.AddRow("Hall", "120");
table.AddRow("Kitchen", "8");
hired.AddParagraph("Seats as the fire officer allows them.");
for (int i = 25; i <= 36; i++) section.AddParagraph($"{i}. Rule {i} of the house rules is part of this agreement.");

// The signatures are never on two pages.
var signatures = section.AddKeepTogether();
signatures.AddParagraph("Both sides have read this agreement.");
foreach (string who in new[] { "The owner", "The hirer" })
{
    signatures.AddSpacer(30);
    signatures.AddHorizontalLine();
    signatures.AddParagraph($"{who}: place, date and signature");
}

doc.Save("hire-agreement.pdf");
```

- `AddPageBreak()` always starts a new page. `AddPageBreak(unlessRoomFor: 200)` starts one only where less than 200 points are
  left for text, without the room that footnotes take. Put it above a heading, not between the heading and its text. More
  than a page has room for counts as a whole page. It does nothing in text in columns, a table cell, a text frame, a header or a footer.
- `AddKeepTogether()` returns a place to add blocks to, as a section is one: text, headings, tables, pictures, another
  `AddKeepTogether()`. They go to the next page together where they do not all fit on this one. A heading right above them goes along, and so
  do their footnotes. The space under the last of them needs no room.
- **Blocks that no page has room for** are laid out as if you had added them without it, and `doc.Warnings` has a warning of
  the kind `KeepTogetherDivided` with the page they start on. So are blocks with a page break in the middle of them. Keep a table with its title and
  its note together where the table is short; a table that can grow longer than a page has `KeepWithNext` on its rows for the same
  purpose: see [Keep rows together](tables.md#keep-rows-together).
- In a table cell, blocks stay together in a row that is divided between pages (`AllowRowsToSplit`), as far as the cell has
  room for them on one page. In a header, a footer and a text frame, which are never divided, it changes nothing.
- A table with rows for sums [carried forward](tables.md#carried-forward-brought-forward) cannot be in it: saving throws
  `InvalidOperationException`.

## Sections with a page setup of their own

```csharp sample=SectionsWithTheirOwnPageSetup
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Report with a wide appendix" };
doc.PageSetup = new PageSetup { Size = PageSize.A4 };

var report = doc.AddSection();
report.Footer.AddParagraph("Report");
report.AddHeading("Harbour report");
report.AddParagraph("This section is portrait.");
report.AddParagraph("The year was a good one. More boats called than in any year before, and the new pontoon was ready in May.");

// A section starts on a new page. Its page setup is the document's until you change it here.
var appendix = doc.AddSection();
appendix.PageSetup.Landscape = true;
appendix.Footer.AddParagraph("Appendix");
appendix.AddHeading("Appendix");
appendix.AddParagraph("This section is landscape and has a footer of its own.");
appendix.AddImage(PdfImage.FromFile("photo.jpg"), width: 480, altText: "The harbour at sunrise");

doc.Save("sections.pdf");
```

Every section starts on a new page, and one you leave empty is a page with its header and footer. A document
without any section is saved as one empty page, so a report with nothing to say still opens. A section has its own headers and footers, and uses the document's
`PageSetup` until it has one of its own.

- `section.PageSetup` is never `null`. Reading it for the first time gives the section a copy of the
  document's, so what you change on it is changed for this section alone. Do not test it for `null`:
  any reading makes that copy, also by a debugger or a serializer.
- Set the document's `PageSetup` first. A section that has its own copy does not follow a later change
  to the document's. A section whose `PageSetup` you never read or set follows it, and so does one
  whose `PageSetup` you set back to `null`.
- A new `PageSetup` does not start from the document's. It has no size of its own, so its paper goes by the
  language, and margins of one inch: `appendix.PageSetup = new PageSetup { Landscape = true }` would put the
  appendix of this A4 report, which is in American English, on Letter paper.

## Not supported

- For a report printed on both sides, nothing starts a section on a right-hand page by itself. Where one has to, add a section with an empty
  paragraph in front of it for the blank page, and look again when the text before it grows or shrinks by a page.
- The left and the right margin are the same on all pages of a section: there is no wider inner margin for binding.
- In a paragraph of the text itself, `AddPageNumber()` gives the page the paragraph starts on, also where
  the paragraph goes on to the next page.

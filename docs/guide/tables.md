---
title: Tables
description: Columns, header rows that repeat on every page, borders and colors, cells that span, rows of an exact height, tables over many pages, and rows kept together.
order: 30
---

# Tables

## A simple table

```csharp sample=TableBasics
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Enrollment" };
var section = doc.AddSection();

var table = section.AddTable();
// A width in points makes a column that wide.
table.AddColumn(40, TextAlignment.Right);
// Without a width, a column shares what the others leave.
table.AddColumn();
table.AddColumn(80, TextAlignment.Right);

// Bold, shaded, and repeated at the top of every page.
table.AddHeaderRow("#", "Program", "Students");
table.AddRow("1", "Computer Science", "412");
table.AddRow("2", "Mathematics", "187");

doc.Save("table.pdf");
```

- `AddColumn(width, alignment)` adds a column. With a width it is that many points wide. Without one it
  shares the width that the fixed columns leave, in proportion to its `Weight`, which is 1 unless you set
  it. A weight below 0, a width below 0 or above 2,147,483,647, or one that is not a number, throws
  `ArgumentOutOfRangeException`.
- When the columns are wider together than the room there is, each is made narrower in proportion, so
  the table is as wide as the room. `doc.Warnings` then has a warning of the kind `TableMadeNarrower`,
  which names the table, the width of its columns and the room.
- When the columns with a width leave none for a column without one, its content runs over the edge of the
  column, and off the page where it is the last. A warning of the kind `ColumnWithoutRoom` says so. When the
  columns with a width are too wide as well, there is the warning `TableMadeNarrower` alone, and its message
  ends with "nothing was left for a column without a width".
- `AddHeaderRow` adds a bold, shaded row that is repeated at the top of every page the table runs on to. Call
  it again for a second header row beneath the first: [Keep rows together](#keep-rows-together) has a title above the
  names of the columns.
- A title across the table needs a cell with a `columnSpan`: `AddHeaderRow("Title")` alone makes a cell in the first
  column. Each cell of a header row is tagged as the heading of the columns it covers, so a screen reader can read
  the title and the name of the column with each cell beneath them.
- `AddRow` takes the text of each cell and returns the row.
- A new table has thin grey lines around every cell and 4 points of padding inside each. In a cell that is
  too narrow for its padding, the padding at the left and the right is smaller, so that the content starts
  inside the cell. That leaves the text hardly any room: it then has a letter to a line.
- A word or a number that is wider than its column is cut and goes on in the next line of the cell: in a column of
  60 points, `1,234,567,890.00` is `1,234,567,` with `890.00` beneath it. `doc.Warnings` then has a warning of the kind
  `ColumnTooNarrow`, one for each such column of a table. Its message names the first word or number that was cut, the page, the
  column, and the width that has room for all that were cut there. Make the document with the longest values the
  columns will hold, and look at the warnings.
- Text that reads well in two lines gives no such warning: a part number that goes on after its hyphen
  (`AB-` and `1234`), an address, a path, a code of letters and digits mixed that has 32 characters or more, a text
  of more than 60 without a place to break, and Chinese, Japanese, Korean, Thai and other scripts that break between any two characters. Nor does
  text outside a table.
- An amount with separators, such as `1,597,655.41`, gives the warning also in a text that only looks like an address or a
  path, such as `N/A/1,597,655.41`. The separators are commas, points, apostrophes and no-break spaces between groups of three
  digits, and commas as in India (`15,97,655.41`). A number without them gives none there, with decimals or not:
  `KW51/2026/1597655039` can be a path. Nor does one with points alone, which can be a version.
- An amount with plain spaces, such as `1 597 655,41`, is several words for NuxPdf: in a narrow column it goes on in the next line
  at a space, without a warning. Write it with no-break spaces, `"1\u00A0597\u00A0655,41"`, or the narrow ones of `\u202F`: it then stays
  together where it fits, and gives the warning where it does not. .NET writes such a space itself for cultures that
  use one, such as French.

## Borders and colors

```csharp sample=TableBordersAndColors
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Invoice" };
var section = doc.AddSection();

var table = section.AddTable();
// No lines around the cells. A cell can still have lines of its own.
table.Border = null;
table.CellPadding = 6;
table.AddColumn();
table.AddColumn(90, TextAlignment.Right);

var header = table.AddHeaderRow("Item", "Amount");
header.Background = PdfColor.FromHex("#1F3A5F");
header.TextStyle = new TextStyle { Bold = true, Color = PdfColor.White };

table.AddRow("Consulting", "1,200.00");
table.AddRow("Travel", "310.00");

var total = table.AddRow("Total", "1,510.00");
total.TextStyle = new TextStyle { Bold = true };
total.Background = PdfColor.FromGray(0.95);
foreach (var cell in total.Cells)
{
    cell.Borders = new Borders { Top = new PdfPen(PdfColor.Black, 1) };
}

doc.Save("table-styled.pdf");
```

| Set on | Property | What it does |
|---|---|---|
| the table | `Border` | The pen for the lines around every cell, or `null` for none |
| the table | `CellPadding` | The space inside each cell, in points |
| the table, a row, a cell | `TextStyle` | A `TextStyle` for the text in it |
| a row, a cell | `Background` | A fill color |
| a row | `MinHeight` | The least height of the row, in points |
| a row | `KeepWithNext` | Keeps the row on the page of the next one; see "Keep rows together" |
| a row | `Height` | The exact height of the row, in points; see "Rows of an exact height" |
| a cell | `Borders` | Its own lines: `Left`, `Top`, `Right`, `Bottom`, or `Borders.All(pen)` |
| a cell | `Alignment`, `VerticalAlignment` | Where its content sits |

## Cells that span columns or rows

```csharp sample=TableSpans
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Timetable" };
var section = doc.AddSection();

var table = section.AddTable();
table.AddColumn(70);
table.AddColumn();
table.AddColumn();

// A row made cell by cell. This one has a single cell across all three columns.
var title = table.AddRow();
title.AddCell("Monday", columnSpan: 3).Alignment = TextAlignment.Center;

// "Morning" covers two rows, so the second of them has only two cells.
var first = table.AddRow();
first.AddCell("Morning", rowSpan: 2).VerticalAlignment = VerticalAlignment.Center;
first.AddCell("Algebra");
first.AddCell("Room 12");
table.AddRow("Biology", "Lab 3");

doc.Save("table-spans.pdf");
```

`AddCell(text, columnSpan, rowSpan)` adds one cell to a row. A row that is partly covered by a cell
from the row above has that many fewer cells of its own.

- A row never loses a cell that holds something. Where a row partly covered from above has more
  cells than columns left, and a cell without a column has any block but an empty paragraph (text, a
  picture, a table, a spacer, a paragraph with borders), or a background, borders or span of its own,
  `Render`, the `Save` methods and `ToRtf` throw `InvalidOperationException`. Its message names the table by how its text begins, the row and
  the cell (counted from 1, header rows included), the number of columns and up to three of the cells
  above that cover them: give that row fewer cells, or the table more columns. In the sample,
  `table.AddRow("", "Biology", "Lab 3")` is refused: the empty first value takes the first free
  column, and "Lab 3" has none. A cell without a column that holds nothing but empty paragraphs,
  such as the last value of `AddRow("Biology", "Lab 3", "")`, is left out.

- A table has at most 1,000 columns: those you add with `AddColumn`, or those the cells of its widest
  row cover together where that is more. A table with more makes `Render`, the `Save` methods and
  `ToRtf` throw `InvalidOperationException`, whose message says how many columns there are.
- A cell spans 1 to 1,000 columns, and 1 row or more. `AddCell`, and setting `ColumnSpan` or
  `RowSpan` of a cell, throw `ArgumentOutOfRangeException` for a number outside that. So does
  `row[index]` for an index below 0 or above 999, and setting `HeaderRowCount` below 0.
- A cell whose row span reaches past the last row of the table ends at the last row; in a header row
  it ends at the last header row. What a table costs to lay out does not grow with the numbers of its
  spans: a span of 2,147,483,647 rows costs what a span of the rows there are does.

## Pictures, several paragraphs and tables in a cell

```csharp sample=TableCellContent
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Letterhead" };
var section = doc.AddSection();

// A table without lines is the way to put things side by side.
var table = section.AddTable();
table.Border = null;
table.AddColumn(80);
table.AddColumn();

var row = table.AddRow();
var logo = PdfImage.FromFile("logo.png");
row[0].AddImage(logo, width: 60, altText: "Northwind Traders logo");
row[1].VerticalAlignment = VerticalAlignment.Center;
var name = row[1].AddParagraph("Northwind Traders");
name.TextStyle = new TextStyle { Bold = true, Size = 14 };
row[1].AddParagraph("12 Harbour Road, Springfield");

doc.Save("table-cells.pdf");
```

A cell can hold whatever a section can: paragraphs, images, lists and other tables. `row[index]` gives
the cell at that place and makes it if the row does not have it yet.

## Tables that run over many pages

```csharp sample=LongTable
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Order history" };
var section = doc.AddSection();

var table = section.AddTable();
table.AddColumn(60, TextAlignment.Right);
table.AddColumn();
// The header row is shown again at the top of each page.
table.AddHeaderRow("Order", "Customer");

for (int order = 1; order <= 200; order++)
{
    table.AddRow(order.ToString(), $"Customer {order}");
}

doc.Save("long-table.pdf");
```

A row is kept whole: when it does not fit at the bottom of a page, it moves to the next one. A row
taller than a page starts where it is, beneath the header rows, and continues on the next pages. Set
`table.AllowRowsToSplit = true` to let every row continue on the next page instead.

- A row is divided only where its content may be. Two lines of a paragraph stay together at each end
  (`WidowControl`), a paragraph with `KeepWithNext` stays with what follows it in the cell, and the
  header rows of a table inside the cell stay with its first row.
- A row that is not divided keeps its `MinHeight`. The parts of a divided row are as tall as what
  they hold.
- A row is divided for its content, never for its `MinHeight` alone. Where its content fits in the room
  that is left and its `MinHeight` does not, the row moves to the next page whole, with
  `AllowRowsToSplit = true` too, and with the header rows or the heading it is kept with. So rows with a
  large `MinHeight` can take more pages. Two kinds of rows fit on no page: one with a `MinHeight` of more than
  a page, and one that fits on a page only without its header rows. Such a row starts where it is when its
  content can be divided, and otherwise at the top of the next page. It is not divided either, and in both
  cases its box runs over the bottom margin. What the cells hold is still on the page:
  content in the middle or at the bottom (`VerticalAlignment`) is moved up as far as that takes.
- A table inside a cell is divided between its rows, and inside a row by the same rules: a row of it
  that is taller than a page starts where it is.
- What cannot be divided, such as a picture or a row with an exact height, is placed whole at the top
  of a page, and the rest of its cell continues on the next page.
- Space at the end of a part (a spacer, or the space after a table) is dropped there, and a part of
  a row never holds only space. An empty row is a row like any other: one taller than a page is
  placed whole, on a page of its own.
- Where the space at the top of a part of a cell leaves no room for what follows it, the space is
  dropped there, and what follows starts the part. Where it would still run so far past the bottom of
  the page that a line of it is wholly beneath the page, it is divided as it would be at the top of a
  page, if its first part then fits; otherwise it is placed whole. A row that fits on the
  next page moves there whole, with its space.
- Space alone on a page is dropped where what follows it needs more than a page to start, such as a
  row whose cell keeps all of its lines together: that starts the page instead of the next one. So does
  a row that could be divided beneath the space and moves only for its `MinHeight`. What else fits on a
  page still moves to the next and leaves the space behind. To leave a page empty on
  purpose, end it with a page break (`AddPageBreak`) after the spacer: that page is kept.
- A paragraph with borders, or one that is kept with the next, is divided in a cell too where the page has
  room for less than its first line: each page then has one of its lines. On paper less than 3 points high,
  which shows no line, it stays whole.
- Where the header and footer leave a page less room than a line, or less than a piece that cannot
  be divided, that piece goes on a page of its own and runs over the bottom margin. No warning is
  given: make the header, footer or margins smaller.
- Each part of a divided cell has its background and all four of its borders.
- The header rows are repeated above each part of a row, except where they would leave no room for
  its first lines: then the row starts the page without them. Above rows that a cell joins and that
  fit on no page, such as one with a `MinHeight` of more than the page, they stay where the text
  shown there fits beneath them.

### Carried forward, brought forward

A table does not add up by page. Decide yourself how many rows a page has, give each an exact height, and make a table
for each page:

```csharp sample=CarriedForward
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

foreach (int count in new[] { 0, 1, 500 })
{
    Statement($"statement-{count}.pdf", Enumerable.Range(1, count).Select(n => ($"Payment {n}", 10.25m)).ToList());
}

static void Statement(string file, List<(string Text, decimal Amount)> payments)
{
    var doc = new Document { Title = "Statement" };
    var section = doc.AddSection();
    section.Header.AddParagraph("Statement");

    // A table for each page. With no payments there is one, with a total of nothing.
    var pages = payments.Chunk(27).DefaultIfEmpty([]).ToList();
    decimal sum = 0;
    for (int page = 0; page < pages.Count; page++)
    {
        if (page > 0) section.AddPageBreak();
        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn(100, TextAlignment.Right);
        table.AddHeaderRow("Payment", "Amount");

        if (page > 0) Add("Brought forward", sum);
        foreach (var (text, amount) in pages[page])
        {
            Add(text, amount);
            sum += amount;
        }
        Add(page < pages.Count - 1 ? "Carried forward" : "Total", sum);
        // 30 rows of 21 points fit the 648 points between the margins of Letter paper.
        foreach (var row in table.Rows) row.Height = 21;

        void Add(string text, decimal amount) => table.AddRow(text, amount.ToString("N2", CultureInfo.GetCultureInfo("en-US")));
    }
    doc.Save(file);
    // Says so when a text needs more than its row.
    foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
}
```

## Keep rows together

A total alone at the top of a page says little. `row.KeepWithNext = true` keeps a row on the same page as the row
after it, as the property of that name does for a paragraph.

```csharp sample=TableGroups
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Orders by region" };
var section = doc.AddSection();

var table = section.AddTable();
table.AddColumn();
table.AddColumn(90, TextAlignment.Right);
// Two header rows: a title across both columns, and the names of the columns.
table.AddHeaderRow().AddCell("Orders by region", columnSpan: 2);
table.AddHeaderRow("Order", "Amount");

foreach (var (region, orders) in new[] { ("North", 26), ("East", 28), ("South", 10) })
{
    var name = table.AddRow(region);
    name.TextStyle = new TextStyle { Bold = true };
    // The name of a group is never the last row of a page.
    name.KeepWithNext = true;

    for (int order = 1; order <= orders; order++)
    {
        table.AddRow($"{region} {order}", "10.00");
    }

    // The last order stays with the total, so the total is never the first row of a page.
    table.Rows[^1].KeepWithNext = true;
    table.AddRow($"Total {region}", $"{orders * 10}.00").TextStyle = new TextStyle { Bold = true };
}

doc.Save("groups.pdf");
```

- Set it on every row of a group but its last to keep the whole group on one page. Where the group does not
  fit beneath what is on the page, it moves to the next page whole.
- **Set on every row, it makes the whole table one group.** Leave it off the last row of each group. On the last row of
  the table it does nothing: a table is not kept with the block after it.
- **Set it on the heading row of every group and of every part of a group**, as above. Set on all rows of a group that
  is taller than a page, it does not hold a sub-heading in the middle of the group to the row after it.
- A group with more rows than fit on a page beneath the header rows fills the pages. Then only its first
  two rows stay together, and its last two. So it is where the group would fit on a page alone, but not
  beneath a heading that is kept with the table.
- A header row is always kept with the row after it. Rows joined by a cell that spans them are kept as one.
- A kept row is not divided between pages with `AllowRowsToSplit = true` either, unless it is taller
  than one or in the middle of a group that is. The end of a taller row shares a page with the next row only if
  there is room for both.
- It works in a table inside a cell too, and does nothing in a header, a footer or a text frame, which
  are not divided. In RTF output the row is marked as kept with the next (`\trkeepfollow`), and the word
  processor decides what it does with that.

## Rows of an exact height

A form or a grid that is printed over a fixed design needs rows that are the same height whatever is
in them. `row.Height` sets that height.

```csharp sample=TableRowHeight
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Sign-in sheet" };
var section = doc.AddSection();

var table = section.AddTable();
table.AddColumn(30, TextAlignment.Right);
table.AddColumn();
table.AddColumn(150);

// Every row is exactly 24 points high, whatever is in it: the 21 rows take 504 points.
for (int line = 1; line <= 21; line++)
{
    var row = table.AddRow(line.ToString());
    row.Height = 24;
}

// Two lines need more than 24 points. The row keeps its height and the text is cut off.
table.Rows[2][1].AddParagraph("Ada Lovelace\nAnalytical Engines Ltd");

doc.Save("sign-in.pdf");

// The document says what did not fit.
foreach (var warning in doc.Warnings)
{
    Console.WriteLine(warning.Message);
}
```

The sample prints:

```text output=TableRowHeight
Row 3 (header rows counted) of a table in the text of a section on page 1, the row that begins "3 Ada Lovelace Analytical Engi...", has an exact height of 24 points and the content in column 2 is taller, so it was cut off at the bottom edge of its cell: a row height of 33.3 points shows all of it.
```

- `Height` is the height of the whole row in points, with the padding of its cells. The lines
  around the cells take no room: each is drawn with its middle on the edge between two rows. So 21
  rows of 24 points take 504 points, from the middle of the line above the first to the middle of
  the line beneath the last.
- When `Height` is set, `MinHeight` is not used. Set `Height` back to `null` for a row that is as
  tall as its content.
- Content never makes the row taller. Content that fits between the padding above and beneath is
  placed as in any other row. Content that is taller starts at the padding above, whatever the
  `VerticalAlignment` of the cell, and uses the padding beneath. What would pass the bottom edge of the
  cell is cut off: nothing is drawn outside the cell, and the rows beneath stay where they are.
- `doc.Warnings` lists what went wrong the last time the document was saved or rendered. It is
  empty when nothing did. Each `LayoutWarning` has a `Kind`, a `Message`, the `PageNumber`, and
  as `Source` the `TableRow` it is about (null for a `MissingCharacter` warning, which names a character
  a font cannot show, and for some others: see [Fonts](fonts.md#a-character-the-font-does-not-have)). Content that was cut off gives one warning of the kind
  `ContentClipped` for each row.
- The message is one sentence with what is needed to find the row and put it right: where the table
  is (the text of a section, the header, the footer, a text frame or a cell of another table), the
  number of the row, counted from the top of the table with its header rows, the page, how the text
  of the row begins, and the row height that shows everything.
- Only the drawing is cut. The text is still in the file: a screen reader reads all of it, and a
  search finds it.
- A link in text that is cut through is active on the part that is shown. A link whose text is not
  shown at all is no link in the file: it has no place to click, and in a tagged document its text
  is plain text of its paragraph.
- A row with an exact height is never divided between two pages, also when `AllowRowsToSplit` is
  `true`. When it does not fit at the bottom of a page, it moves to the next one whole. A header row
  with an exact height has that height on every page.
- A cell that spans rows is as tall as its rows together. When its content needs more, the last of
  its rows that has no exact height becomes taller. When all of them have one, the content is cut off.
- Rows that are joined by such a cell stay on one page when they fit on one. (When the cell holds a picture
  that makes them a few points taller than a page, each row can take a page of its own: make the picture a
  little smaller.) When they are taller
  together than a page has room for, they are divided where the page ends, between two rows or, in a
  row without an exact height, inside it, and the cell is divided there too: what fits of it is on
  the first page, and the rest goes on with its rows on the next. Rows with an exact height keep
  that height, so the cell is divided between them. When all the rows left for the next page have an
  exact height and are too low for the rest of the cell, an empty row is added above them, as tall as
  the rest needs, with the shading and borders of the row above it. Dividing never cuts off anything
  that the cell shows when it is not divided.
- A cell that spans rows and is divided between pages is drawn in each part with its background and
  borders; its content starts at the top of the first part and continues in the next, so middle or
  bottom alignment applies only to a cell that is not divided.
- Header rows that are joined by a cell are repeated whole at the top of each page, and are not
  divided. When they are taller than a page, the cell runs over the bottom margin, and
  `doc.Warnings` has a warning of the kind `SpanTallerThanPage`. Nothing is divided on a page whose
  margins leave no room, and there the same warning is given.
- In [RTF output](text-and-paragraphs.md#rtf-output-is-experimental) the row is written with an exact
  height too. The word processor then decides what it shows of content that is too tall.

## Change rows, cells and columns afterwards

`table.Rows`, `table.Columns` and `row.Cells` are lists you can change, and so are
`doc.Sections`, `section.Blocks` and `paragraph.TabStops`. Each is a `Collection<T>`, with an index, `Count`, `Add`,
`Insert`, `Remove`, `RemoveAt`, `Clear` and `foreach`.

- It has no `AddRange`, `RemoveAll` or `Sort`. Sort your data before you add the rows.
- `table.Rows.Reverse();` compiles and changes nothing: it is a method of LINQ and gives a new sequence.
- The header rows are the first in `table.Rows`, `HeaderRowCount` of them. Leave them in their place, and lower
  `HeaderRowCount` when you remove one.
- Each `foreach` over one of these lists costs a little memory and time. Where a loop goes through a large table over and over,
  go by the index instead: `for (int i = 0; i < table.Rows.Count; i++)`.

## Not supported

- Text is not made smaller to fit a row with an exact height, and such a row is not divided between
  two pages. A row that is taller than a page runs over the bottom margin, and `doc.Warnings` has a
  warning of the kind `RowTallerThanPage`. That warning and `SpanTallerThanPage` are given for a
  table in the text of a section and for the tables inside its cells, not for one in a header, a
  footer or a text frame.
- `doc.Warnings` reports rows with an exact height taller than a page, joined rows of which not even
  the start fits, tables that are too wide, columns without room, references to a bookmark that does not
  exist, characters a font cannot show, [text written from right to
  left](fonts.md#text-written-from-right-to-left), text frames that are [too low for their
  content](labels-and-fixed-positions.md#boxes-at-fixed-positions), and a [header or footer that is too
  tall](page-setup.md#headers-footers-and-page-numbers). Other content that does not fit, such as a picture
  too tall for the page in a text frame without a height, a header or a footer, is not reported. In the text and in a table
  cell such a picture is [made smaller](images.md).
- The header rows of a table inside a cell are not repeated where the cell continues on the next
  page.
- A table cannot be inside itself, in one of its own cells or further in, and tables and text frames can
  be in one another 100 deep. What breaks this makes `Render`, `Save` and `ToRtf` throw
  `InvalidOperationException`, which says where it is. The same table may be added in several places.
- There are no named table styles.

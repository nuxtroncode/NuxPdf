---
title: Tables
description: Columns, a table from a list of objects, repeated header rows, borders and colors, cells that span, row heights, long tables, boxes and round corners.
order: 30
---

# Tables

## A simple table

```csharp sample=TableBasics
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Enrollment" };
var section = doc.AddSection();
section.AddHeading("Enrollment, autumn 2027");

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
table.AddRow("3", "Mechanical Engineering", "356");
table.AddRow("4", "Biology", "274");
table.AddRow("5", "Economics", "318");
table.AddRow("6", "Music", "64");

doc.Save("table.pdf");
```

- `AddColumn(width, alignment)` adds a column. With a width it is that many points wide. Without one it
  shares the width that the fixed columns leave, in proportion to its `Weight`, which is 1 unless you set
  it. A weight below 0, a width below 0 or above 2,147,483,647, or one that is not a number, throws
  `ArgumentOutOfRangeException`, and so does an alignment that is not one of the values of `TextAlignment`.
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
- For a header row without the shading, take its color away: `table.AddHeaderRow("#", "Program").Background = null;`. Its text stays bold.
- A title across the table needs a cell with a `columnSpan`: `AddHeaderRow("Title")` alone makes a cell in the first
  column. Each cell of a header row is tagged as the heading of the columns it covers, so a screen reader can read
  the title and the name of the column with each cell beneath them.
- `AddRow` takes the text of each cell and returns the row.
- A row with a total is a row like any other here: add it last, with the sum you worked out, as [Borders and colors](#borders-and-colors)
  shows. `AddTotalRow` is only on [a table from a list of objects](#a-table-from-a-list-of-objects), whose sample has one.
- A new table has thin grey lines around every cell and 4 points of padding inside each. In a cell that is
  too narrow for its padding, the padding at the left and the right is smaller, so that the content starts
  inside the cell. That leaves the text hardly any room: it then has a letter to a line.
- A word or a number that is wider than its column is cut and goes on in the next line of the cell: in a column of
  60 points, `1,234,567,890.00` is `1,234,567,` with `890.00` beneath it. `doc.Warnings` then has a warning of the kind
  `ColumnTooNarrow`, one for each such column of a table. Its message names the first word or number that was cut, the page, the
  column, and the width that has room for all that were cut there. Make the document with the longest values the
  columns will hold, and look at the warnings.
- A table with too many columns for the page has one such warning for all of them: how many are too narrow, how many points they need together and how many
  there are. It comes also where nothing is cut, as 100 columns of single digits, which then run over the edges of their cells. Use fewer columns, a smaller
  font or `CellPadding`, landscape or larger paper, or divide the table into several.
  Where there is room, the warning names the columns to make wider.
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

## A table from a list of objects

When the rows come from a list of your own objects, such as the lines of an invoice, say each column once: its
header, the value it shows of an object, and how that value is written.

```csharp sample=TableFromObjects
using System.Data;
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

var lines = new List<OrderLine>
{
    new("BN-120", "Park bench, oak", 4, 389.50m, new DateOnly(2027, 3, 9)),
    new("PL-004", "Hedge plants, hornbeam", 250, 1.35m, null),
};

var doc = new Document { Title = "Order", Language = "en-GB" };
var section = doc.AddSection();
section.AddHeading("Order 2027-118");

// The culture that numbers and dates are written with is said once, here.
var table = section.AddTable<OrderLine>(CultureInfo.GetCultureInfo("en-GB"));
table.AddColumn("Item", line => line.Sku, width: 60);
table.AddColumn("Description", line => line.Description);
// A number stands at the right by itself. A value that is null leaves its cell empty.
table.AddColumn("Quantity", line => line.Quantity, "N0", width: 60);
table.AddColumn("Price", line => line.Price, "N2", width: 60);
table.AddColumn("Delivery", line => line.Delivery, "d MMM yyyy", width: 75);
table.AddColumn("Amount", line => line.Quantity * line.Price, "N2", width: 75);

// One row for each object. With no objects: one row that says so, across the table.
table.AddRows(lines, "Nothing was ordered.");
// The values go into the last columns: here Quantity, Price, Delivery and Amount. null leaves a cell empty, and "Total"
// covers the columns before them. The row above stays on the page of the total.
var total = table.AddTotalRow("Total", lines.Sum(line => line.Quantity), null, null, lines.Sum(line => line.Quantity * line.Price));
total.TextStyle = new TextStyle { Bold = true };

doc.Save("order-lines.pdf");

public record OrderLine(string Sku, string Description, int Quantity, decimal Price, DateOnly? Delivery);
```

- `section.AddTable<OrderLine>(culture)` makes a `Table<OrderLine>`. It is a `Table`: everything on this page works on
  it, and its rows and cells are ordinary ones. `table.AddRow("a", "b")` still adds a row from texts.
- `AddColumn(header, value, format, width, alignment)` adds a column. `value` is a function of one object. A text is
  shown as it is. A number or a date is written with `format` and the culture of the table, never that of the computer.
  Anything else is shown as its `ToString()` gives it. `null` leaves the cell empty: write `line => line.Phone ?? "none"` for
  a text in its place.
- `AddColumn` throws `ArgumentException` for a function that gives a list or a task (an `async` function), and for a `format`
  with a function that gives a text or another type without formats. Give one text: `line => string.Join(", ", line.Tags)`.
  A value of a class without a `ToString()` of its own is refused when its row is added: give a member, `line => line.Customer.Name`.
- No function of a column can be `async`, also not one that fills cells: the table does not wait for it. Get the values
  first, then make the table.
- A column whose function gives a number (`int`, `decimal`, `double` and the like) is aligned at the right, any other as
  a column of `AddColumn(width)` is, at the left as a rule, unless you give an `alignment`. A function that makes the text itself, such as `line => $"{line.Quantity} kg"`, gives a
  text, and writes its numbers as the computer does: use `line.Quantity.ToString("N0", culture)` inside it.
- The headers are in `table.HeaderRow`, a row like the one `AddHeaderRow` adds. Give it your look:
  `table.HeaderRow.Background = accent;`, or `null` for no shading. For a table without a header row, give each column the header `""` and then take the
  row out: `table.Rows.Remove(table.HeaderRow); table.HeaderRowCount = 0;`.
- `AddRows(objects, emptyText)` reads the sequence once, adds a row for each object and returns how many there were. With
  none, it adds one row with `emptyText` across the table, or no row when you leave `emptyText` out.
- `AddRow(object)` adds the row of one object and returns it, for what depends on the object, such as its `Background`.
- **Add every column before the first object.** One added later throws `InvalidOperationException`. The values are read when
  the row is added: a later change to the object does not change the table.
- When a function or a format fails, `AddRow` and `AddRows` throw `InvalidOperationException`. It names the object by its
  number and the column by its header, and has the first exception as its `InnerException`. An object that is `null` throws
  `ArgumentNullException`, and an `OperationCanceledException` comes through as it is. The table is then as it was before the call.

### Rows from a database

With objects of your own from the database, the table is made as above. For a `DataTable`, the object is a `DataRow`:

```csharp sample=TableFromADatabase
using System.Data;
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

// What a database gives, for example with DataTable.Load(command.ExecuteReader()). An empty value is DBNull.
var stock = new DataTable();
stock.Columns.Add("name", typeof(string));
stock.Columns.Add("pieces", typeof(int));
stock.Columns.Add("worth", typeof(decimal));
stock.Columns.Add("counted", typeof(DateTime));
stock.Rows.Add("Park bench, oak", 4, 1558.00m, new DateTime(2027, 3, 1));
stock.Rows.Add("Hedge plants, hornbeam", 250, 337.50m, DBNull.Value);

var doc = new Document { Title = "Stock", Language = "en-GB" };
doc.PageSetup.Size = new PageSize(595, 281);    // a third of an A4 sheet
var section = doc.AddSection();
section.AddHeading("Stock");
var table = section.AddTable<DataRow>(CultureInfo.GetCultureInfo("en-GB"));
// Name the type of each column. With row["pieces"], which is an object, the numbers would stand at the left.
table.AddColumn("Article", row => row.Field<string>("name"));
table.AddColumn("Pieces", row => row.Field<int>("pieces"), "N0", width: 60);
table.AddColumn("Worth", row => row.Field<decimal>("worth"), "N2", width: 75);
// The ? is for a column that can be empty in the database: it leaves the cell empty.
table.AddColumn("Counted", row => row.Field<DateTime?>("counted"), "d MMM yyyy", width: 75);
table.AddRows(stock.AsEnumerable(), "Nothing in stock.");
table.AddTotalRow("Total", stock.AsEnumerable().Sum(row => row.Field<decimal>("worth")), null);

doc.Save("stock-from-a-database.pdf");
```

- `row => row["worth"]` gives an `object`. Its numbers stand at the left unless you give an `alignment`, and `AddTotalRow` refuses a number under it.
- `Field<int>` throws for an empty value, and `AddRows` then names the row and the column. Write `Field<int?>` where the column can be empty.
- NuxPdf does not talk to a database. Read the rows first, sorted as they are to be shown.

### Groups, totals, and cells that depend on the object

```csharp sample=TableGroupsFromObjects
using System.Data;
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

var deals = new List<Deal>
{
    new("North", "Quillworth Boats", "office@quillworth.example", 18200m, 4100m, "Second year"),
    new("North", "Pebblecove Tours", null, 9400m, -350m, null),
    new("South", "Larkmoor Farm", "info@larkmoor.example", 12750m, 2980m, null),
};
var loss = new TextStyle { Color = PdfColor.FromHex("#B3261E") };
var small = new TextStyle { FontSize = 8, Color = PdfColor.Gray };

var doc = new Document { Title = "Deals by region", Language = "en-US" };
var section = doc.AddSection();
section.AddHeading("Deals by region");
var table = section.AddTable<Deal>(CultureInfo.GetCultureInfo("en-US"));
table.Border = null;
table.RowBorder = new PdfPen(PdfColor.LightGray, 0.5);

// cell: is called for each cell, after its text is in it. Here it adds a smaller line beneath the text.
table.AddColumn("Customer", deal => deal.Customer, cell: (cell, deal) =>
{
    if (deal.Note is { } note) cell.AddParagraph(note).TextStyle = small;
});
// Without a value the cell is empty, and yours to fill: a link, a picture, text in two styles.
table.AddColumn("E-mail", (cell, deal) =>
{
    if (deal.Email is { } email) cell.AddParagraph().AddLink(email, "mailto:" + email);
}, width: 150);
table.AddColumn("Revenue", deal => deal.Revenue, "N0", width: 70);
// A color that depends on the value.
table.AddColumn("Margin", deal => deal.Margin, "N0", width: 70, cell: (cell, deal) =>
{
    if (deal.Margin < 0) cell.TextStyle = loss;
});

// A group is a loop of your own: its name across the table, its rows, its total.
foreach (var region in deals.GroupBy(deal => deal.Region))
{
    var name = table.AddSpanningRow(region.Key);
    name.TextStyle = new TextStyle { Bold = true };
    name.KeepWithNext = true;                 // the name is never the last row of a page
    table.AddRows(region);
    // The values go into the last columns, here Revenue and Margin.
    table.AddTotalRow($"Total {region.Key}", region.Sum(deal => deal.Revenue), region.Sum(deal => deal.Margin));
}
// With groups, the row for no objects is yours.
if (deals.Count == 0) table.AddSpanningRow("No deals in this period.");

doc.Save("deals.pdf");

public record Deal(string Region, string Customer, string? Email, decimal Revenue, decimal Margin, string? Note);
```

- `table.AddSpanningRow(text)` adds a row with one cell across the table, with its text at the left. Every table has it.
  Add the columns first: the cell covers those there are.
- `table.AddTotalRow(label, values)`, only on a table from `AddTable<T>`, adds a row with the label at the left and the values in the **last** columns, from left
  to right. The label covers the columns before them. For a total under a column that is not the last, give `null` for each
  column after it that stays empty: `table.AddTotalRow("Total", pieces, null)`.
- In a column with a format, a total is a number under numbers and a date or a time under those, and is written in that
  format. Any other value there, such as a count under dates, throws `ArgumentException`: give it as text,
  `count.ToString("N0", culture)`. So does any value but a text under a function that gives `object`.
- Give a total of durations as text, `$"{(int)sum.TotalHours}:{sum:mm}"`: the format `@"h\:mm"` leaves out whole days, and
  writes 27.5 hours as 3:30.
- **`AddTotalRow` also sets `KeepWithNext` on the row above**, so that a total is never alone at the top of a page. The new row
  has no look of its own.
- Values in an array of numbers are given as objects: `table.AddTotalRow("Total", sums.Cast<object?>().ToArray())`.
- A table does not sort, group or add up: do that with your list, before you add the rows.

### What it does not do

- `T` has to be a type with a name. An anonymous type, from `Select(x => new { ... })`, cannot be written between the
  angle brackets: make it a `record`.
- No column is as wide as its content: give the narrow columns a width, and look at `doc.Warnings` for `ColumnTooNarrow`.
- It does not read properties by their names, and there are no attributes to put on a class: a column is always a function.

## Borders and colors

```csharp sample=TableBordersAndColors
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Invoice" };
var section = doc.AddSection();
section.AddHeading("Invoice 2027-031");

var table = section.AddTable();
// No lines around the cells, but a thin one beneath each row. A cell can still have lines of its own.
table.Border = null;
table.RowBorder = new PdfPen(PdfColor.LightGray, 0.5);
table.CellPadding = 6;
table.AddColumn();
table.AddColumn(90, TextAlignment.Right);

var header = table.AddHeaderRow("Item", "Amount");
header.Background = PdfColor.FromHex("#1F3A5F");
header.TextStyle = new TextStyle { Bold = true, Color = PdfColor.White };

table.AddRow("Consulting, two days", "1,200.00");
table.AddRow("Travel", "310.00");
table.AddRow("Printed handbooks, 12 copies", "174.00");
table.AddRow("Follow-up call", "90.00");

var total = table.AddRow("Total", "1,774.00");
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
| the table | `RowBorder` | The pen for a line beneath each row that is not a header row; `null`, as it is at first, for none |
| the table | `CellPadding` | The space inside each cell, in points |
| the table, a row, a cell | `TextStyle` | A `TextStyle` for the text in it |
| a row, a cell | `Background` | A fill color |
| a row | `MinHeight` | The least height of the row, in points |
| a row | `KeepWithNext` | Keeps the row on the page of the next one; see "Keep rows together" |
| a row | `Height` | The exact height of the row, in points; see "Rows of an exact height" |
| a column | `MaxLines` | The most lines of each paragraph in its cells; longer text ends with "…": see [Text with no more than so many lines](text-and-paragraphs.md#text-with-no-more-than-so-many-lines) |
| a cell | `Borders` | Its own lines: `Left`, `Top`, `Right`, `Bottom`, or `Borders.All(pen)` |
| a cell | `Alignment`, `VerticalAlignment` | Where its content sits |

- A new table has a thin gray `Border`. For lines beneath the rows and no others, set `Border = null` and a `RowBorder`, as
  above. With both, `RowBorder` is the line beneath each row and `Border` draws the rest, on every page the same.
- A cell with `Borders` of its own has only those, not the lines of the table. So the total above has a line over it and none
  beneath, and `cell.Borders = Borders.None` takes the line away from one cell, such as the name of a group.
- The last row has the line too, and so has each part of a row that is divided between pages. A table inside a cell has a
  `RowBorder` of its own. For a line beneath the header row, give the cells of that row `Borders`.

## Cells that span columns or rows

```csharp sample=TableSpans
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Timetable" };
var section = doc.AddSection();
section.AddHeading("Timetable, class 7B");

var table = section.AddTable();
table.CellPadding = 6;
table.AddColumn(70);
for (int day = 1; day <= 3; day++) table.AddColumn();

// A row made cell by cell. This one has a single cell across all four columns.
var title = table.AddHeaderRow();
title.AddCell("Week of 11 January 2027", columnSpan: 4).Alignment = TextAlignment.Center;
table.AddHeaderRow("", "Monday", "Tuesday", "Wednesday");

// "Morning" covers two rows, so the second of them has only three cells.
var first = table.AddRow();
first.AddCell("Morning", rowSpan: 2).VerticalAlignment = VerticalAlignment.Center;
first.AddCell("Algebra, room 12");
first.AddCell("English, room 4");
first.AddCell("History, room 7");
table.AddRow("Biology, lab 3", "Algebra, room 12", "Music, hall");

var afternoon = table.AddRow("Afternoon", "Sport, gym");
afternoon.AddCell("Project days in the workshop", columnSpan: 2).Background = PdfColor.FromHex("#E8F1E4");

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
  `table.AddRow("", "Biology, lab 3", "Algebra, room 12", "Music, hall")` is refused: the empty first value takes the first free
  column, and "Music, hall" has none. A cell without a column that holds nothing but empty paragraphs,
  such as the last value of `AddRow("Biology, lab 3", "Algebra, room 12", "Music, hall", "")`, is left out.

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

var doc = new Document { Title = "Trips" };
var section = doc.AddSection();
section.AddHeading("Trips from the harbour");

var table = section.AddTable();
table.CellPadding = 8;
table.AddColumn(150);
table.AddColumn();
table.AddColumn(140);
table.AddHeaderRow("Trip", "What you will see", "Prices");

var row = table.AddRow();
// A picture.
row[0].AddImage(PdfImage.FromFile("photo.jpg"), width: 134, altText: "The harbour at sunrise");
// Several paragraphs, and a list.
row[1].AddParagraph().AddBold("Sunrise on the water");
row[1].AddParagraph("We leave in the dark and are out in the bay when the sun comes up.");
foreach (string sight in new[] { "the old lighthouse", "seals on the sandbank" }) row[1].AddBullet(sight);
// A table in the cell.
var prices = row[2].AddTable();
prices.AddRow("Adults", "24.00");
prices.AddRow("Children", "12.00");

doc.Save("table-cells.pdf");
```

A cell can hold whatever a section can: paragraphs, images, lists and other tables. `row[index]` gives
the cell at that place and makes it if the row does not have it yet.

## Side by side, without a table

An address beside the data of an invoice, a picture beside text, cards: that is no data in rows and columns. `AddSideBySide` puts boxes beside
each other, and a screen reader reads one after the other without a word of rows and cells.

```csharp sample=SideBySide
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Invoice 42" };
var section = doc.AddSection();

// The address at the left, and the data in a shaded box of 190 points at the right.
var top = section.AddSideBySide();
top.AddBox().AddParagraph("Sample Bikes Ltd\n2 Example Street\nSpringfield");
var data = top.AddBox(width: 190);
data.Background = PdfColor.FromHex("#EEF3F6");
data.Padding = 10;
data.AddParagraph("Invoice: ").AddBold("42");
data.AddParagraph("Date: ").AddBold("13 January 2027");

// Cards. Boxes without a width share it, and all are as high as the highest.
var cards = section.AddSideBySide();
foreach (var (title, text) in new[] { ("Payment", "Within 30 days, without deductions."), ("Delivery", "By our own van, on a day that suits you. Please be there."), ("Questions", "Call us.") })
{
    var card = cards.AddBox();
    card.Border = new PdfPen(PdfColor.Gray, 0.75);
    card.Padding = 10;
    card.AddParagraph().AddBold(title);
    card.AddParagraph(text);
}

doc.Save("side-by-side.pdf");
```

- `AddBox(width)` adds a box at the right of the others. It holds whatever a section can: headings, paragraphs, pictures, tables, form fields, and boxes
  side by side again. The boxes without a width share what is left in equal parts.
- `Gap` is the space between two boxes, 12 points unless you set it, `SpaceBefore` (4) and `SpaceAfter` (10) are the space above and beneath them all.
- A box has no lines, no color and no padding until you set its `Border`, `Background` or `Padding`. These go down to the end of the highest box;
  `VerticalAlignment` says where the content of a lower one is.
- Boxes that fit on a page stay together on one. Taller ones are divided: each goes on in its place on the next page, with its padding at the cut, and a box
  that has ended has no frame there. A screen reader still reads the first box to its end before the second.
- Boxes that are too wide together, or too narrow for a word, give the same warnings as the columns of a table, `TableMadeNarrower`,
  `ColumnWithoutRoom` and `ColumnTooNarrow`. A box whose padding takes all of its width gives `ColumnWithoutRoom` too. The message says which
  box, and `Source` is the `SideBySide`.
- There are no rows of the same columns beneath each other, no header row, no cell over two columns, and at most 500 boxes. For these, and for data, use a table.
- In [RTF output](text-and-paragraphs.md#rtf-output-is-experimental) it is a table without lines, and a word processor announces it as one.

## Round corners and gradients

A box can have round corners (`CornerRadius`) and a color that changes from left to right (`Background` to `BackgroundEnd`). Title bands, cards, badges and tables
with round corners are all made from these two. A [text frame](labels-and-fixed-positions.md#boxes-at-fixed-positions) has them too.

```csharp sample=RoundCorners
using NuxPdf;
using NuxPdf.Layout;

var doc = new Document { Title = "Monthly report" };
var section = doc.AddSection();
var blue = PdfColor.FromHex("#12355B");

// A title band: one box over the whole width. Its color changes from the left edge to the right one.
var band = section.AddSideBySide().AddBox();
band.Background = blue;
band.BackgroundEnd = PdfColor.FromHex("#1F7A8C");
band.CornerRadius = 10;
band.Padding = 16;
band.AddHeading("Monthly report").TextStyle.Color = PdfColor.White;

// A table with round corners: it stands in a round box without padding, which cuts off its colors at the corners.
var round = section.AddSideBySide().AddBox();
round.CornerRadius = 10;
round.Border = new PdfPen(blue, 1);
var table = round.AddTable();
table.Border = null;
table.RowBorder = new PdfPen(PdfColor.LightGray, 0.5);
table.CellPadding = 7;
(table.SpaceBefore, table.SpaceAfter) = (0, 0);
table.AddColumn();
table.AddColumn(80);
table.AddHeaderRow("Invoice", "State");

foreach (var (number, state, color) in new[] { ("1001", "Paid", "#2F7D4F"), ("1002", "Late", "#A4243B"), ("1003", "Paid", "#2F7D4F"), ("1004", "Paid", "#2F7D4F"), ("1005", "Sent", "#1F5FA8") })
{
    var row = table.AddRow(number);
    // A badge: a small round box in a cell. A radius of more than half its height makes both ends half circles.
    var side = row[1].AddSideBySide();
    (side.SpaceBefore, side.SpaceAfter) = (0, 0);
    var badge = side.AddBox();
    badge.Background = PdfColor.FromHex(color);
    badge.CornerRadius = 20;
    badge.Padding = 3;
    var text = badge.AddParagraph(state);
    text.Alignment = TextAlignment.Center;
    text.SpaceAfter = 0;
    text.TextStyle.Color = PdfColor.White;
}

doc.Save("round-corners.pdf");
```

- `CornerRadius` is in points, 0 unless you set it, and the same for all four corners. More than half of the shorter side counts as half of it.
- `BackgroundEnd` is the color at the right edge, and `Background` the one at the left. A box with a `BackgroundEnd` and no `Background` makes `Render`
  throw `InvalidOperationException`.
- With a `Padding` of about a third of the radius, the content stays clear of the corners. With less, pictures, the colors and lines of a table and the lines around
  and between paragraphs are cut off at the curve. Text is never cut off: it stands over the corner, and so do charts, codes and form fields. A text frame that was added to
  the box has a place of its own on the page and is not cut off either.
- In a round box without padding, set `table.Border = null` and give the box the `Border`, as above. The lines of a table are cut off at the corners alone: along the
  straight sides the outer half of a thick line stays outside the box.
- A box that goes on over a page break is a whole box on each page, with four round corners. A table in a box, round or square, does not repeat its header rows on the
  next page: leave a long table outside a box.
- Table cells have no round corners of their own, because they touch each other. Put a box in the cell, or the table in a round box, as above.
- Look at text on a gradient at both ends: it has to stand out against both colors.
- Nothing in it is transparent, so it is allowed in PDF/A. A screen reader does not mention it.
- Not possible: a gradient from top to bottom or with more than two colors, another radius for each corner, and shadows. A thin `Border` does the work of a shadow.
- In RTF output the corners are square, and the box has the color of `Background` alone.

## Tables that run over many pages

```csharp sample=LongTable
using NuxPdf;
using NuxPdf.Layout;

string[] customers = ["Quillworth Boats", "Larkmoor Farm", "Pebblecove Tours", "Crumbleby Bakery", "Pennyquill Books"];

var doc = new Document { Title = "Order history" };
var section = doc.AddSection();
section.AddHeading("Order history");

var table = section.AddTable();
table.AddColumn(60, TextAlignment.Right);
table.AddColumn();
table.AddColumn(90, TextAlignment.Right);
// The header row is shown again at the top of each page.
table.AddHeaderRow("Order", "Customer", "Amount");

for (int order = 1; order <= 200; order++)
{
    table.AddRow(order.ToString(), customers[order * 7 % 5], $"{40 + order * 37 % 460}.00");
}

doc.Save("long-table.pdf");
```

A row is kept whole: when it does not fit at the bottom of a page, it moves to the next one. A row
taller than a page starts where it is, beneath the header rows, and continues on the next pages. Set
`table.AllowRowsToSplit = true` to let every row continue on the next page instead.

- The first row of a table beneath a heading, and boxes beside one another there, are divided too where they
  would fit on a page but not together with the heading and their footnotes: the heading is not left alone.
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
- A picture without a `width` that fills a page stands there beside the text of its row. Beneath header rows that
  would take more than a quarter of its height the row has a page without them.
- Space at the end of a part (a spacer, or the space after a table) is dropped there, and a part of
  a row never holds only space. An empty row is a row like any other: one taller than a page is
  placed whole, on a page of its own.
- Where the space at the top of a part of a cell leaves no room for what follows it, the space is
  dropped there, and what follows starts the part. Where it would still run so far past the bottom of
  the page that a line of it is wholly beneath the page, it is divided as it would be at the top of a
  page, if its first part then fits; otherwise it is placed whole. A row of a table inside the cell is
  divided there too where its first part does not fit, if it can be divided. A row that fits on the next page moves there
  whole, with its space.
- A row starts at the foot of a page only where the first lines of each cell have room, beneath the space that the cell
  starts with too. Space taller than a quarter of the page's room does not count.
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
- Where the `CellPadding` leaves a line of text no room on a very low page, such as a small label, the line can be
  beneath the paper. `doc.Warnings` then has a warning of the kind `RowTallerThanPage` for the row: make the padding
  smaller or the page higher.
- Each part of a divided cell has its background and all four of its borders.
- The header rows are repeated above each part of a row, except where they would leave no room for
  its first lines: then the row starts the page without them. Above rows that a cell joins and that
  fit on no page, such as one with a `MinHeight` of more than the page, they stay where the text
  shown there fits beneath them.
- Header rows that hold more than a page has room for, between its header and footer, are divided
  between pages as other rows are, so that none of their lines is lost, and are not repeated. There is
  no warning. Header rows that are taller than a page only by a `MinHeight` stay header rows, and one
  with an exact height is cut off at its height as on any page.

### Carried forward, brought forward

Statements and ledgers end each page with the sum so far and start the next page with it. Add the two rows to
the table once, with `AddCarriedForwardRow` and `AddBroughtForwardRow`, and tell each row what the table has come to with
it, in `CarriedValues`. `AddCarriedValue` in a cell of the two rows shows the value of the last row above:

```csharp sample=CarriedForward
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

foreach (int count in new[] { 0, 1, 500 })
{
    Statement($"statement-{count}.pdf", Enumerable.Range(1, count).Select(n => ($"Payment {n}, invoice 2027-{n + 200}", 10m + n % 7 * 12.25m)).ToList());
}

static void Statement(string file, List<(string Text, decimal Amount)> payments)
{
    var doc = new Document { Title = "Statement" };
    var section = doc.AddSection();
    section.Header.AddParagraph("Statement");

    var table = section.AddTable();
    table.AddColumn();
    table.AddColumn(100, TextAlignment.Right);
    table.AddHeaderRow("Payment", "Amount");

    // Each has a second cell, which shows the sum of the rows above it.
    var carried = table.AddCarriedForwardRow("Carried forward");
    carried.AddCell().AddParagraph().AddCarriedValue();
    carried.TextStyle.Italic = true;
    var brought = table.AddBroughtForwardRow("Brought forward");
    brought.AddCell().AddParagraph().AddCarriedValue();
    brought.TextStyle.Italic = true;

    decimal sum = 0;
    foreach (var (text, amount) in payments)
    {
        sum += amount;
        var row = table.AddRow(text, Shown(amount));
        row.CarriedValues.Add(Shown(sum));
    }
    // The last payment is on the page of the total.
    if (payments.Count > 0) table.Rows[^1].KeepWithNext = true;
    table.AddRow("Total", Shown(sum)).TextStyle.Bold = true;
    doc.Save(file);
}

static string Shown(decimal amount) => amount.ToString("N2", CultureInfo.GetCultureInfo("en-US"));
```

In a table with more columns, add the row without texts and let the cell of the label span the columns before the sum:

```csharp sample=CarriedForwardOverSeveralColumns
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

var culture = CultureInfo.GetCultureInfo("en-US");
var sales = new[] { ("Entrance, adults", 12.50m), ("Entrance, families", 30.00m), ("Guided tour", 45.00m), ("Museum shop", 18.75m) };

var doc = new Document { Title = "Journal" };
var section = doc.AddSection();
section.AddHeading("Museum journal, March 2027");
var table = section.AddTable();
table.AddColumn(70);
table.AddColumn(60);
table.AddColumn();
table.AddColumn(90, TextAlignment.Right);
table.AddHeaderRow("Date", "Number", "Text", "Amount");

// The label is over the first three columns, and the sum is beneath the amounts.
var carried = table.AddCarriedForwardRow();
carried.AddCell("Carried forward", columnSpan: 3);
carried.AddCell().AddParagraph().AddCarriedValue();
var brought = table.AddBroughtForwardRow();
brought.AddCell("Brought forward", columnSpan: 3);
brought.AddCell().AddParagraph().AddCarriedValue();

decimal sum = 0;
for (int number = 1; number <= 60; number++)
{
    var (text, amount) = sales[number % sales.Length];
    sum += amount;
    var row = table.AddRow($"{(number + 3) / 4} March", number.ToString(culture), text, amount.ToString("N2", culture));
    row.CarriedValues.Add(sum.ToString("N2", culture));
}

doc.Save("journal.pdf");
```

- The carried forward row ends every page the table goes on from, and the brought forward row starts every page
  it goes on to, beneath the header rows. A table that fits on one page shows neither. A table can have one of the two rows alone.
- NuxPdf neither adds up nor formats numbers: the values are texts, shown as your program wrote them.
- A row can have several values, such as the sums of a debit and a credit column: add them in order, and show the
  second with `AddCarriedValue(1)`.
- A row without values, such as the name of a group, changes nothing: the value of the row above it stays. Values of a
  header row are those the table starts with. Before the first value the place is empty.
- A row that is divided between two pages counts on the page it starts on.
- The two rows have cells, borders, a background and a height as other rows have. They look like the rows of the table until you
  say otherwise, and are not in `table.Rows`.
- Page numbers and links work in them. Footnotes and cells that span rows do not, and the table has to be in the text of a section, not in a cell,
  a header, a footer or a text frame: otherwise `Render`, `Save` and `ToRtf` throw `InvalidOperationException`.
- A heading or an anchor in them is no target: no link, page reference or table of contents leads to it.
- Where a page is too low for the two rows beside what has to be there, as with a row of an exact height that fills the page,
  both are left out between those two pages, and `doc.Warnings` has a warning of the kind `ContentClipped`, one for a table.
  Every page keeps the room that the longest value needs, so one very long value makes all pages end higher.
- [RTF output](text-and-paragraphs.md#rtf-output-is-experimental) does not have the two rows.

## Keep rows together

A total alone at the top of a page says little. `row.KeepWithNext = true` keeps a row on the same page as the row
after it, as the property of that name does for a paragraph.

```csharp sample=TableGroups
using NuxPdf;
using NuxPdf.Layout;

string[] customers = ["Quillworth Boats", "Larkmoor Farm", "Pebblecove Tours", "Crumbleby Bakery", "Pennyquill Books"];

var doc = new Document { Title = "Orders by region" };
var section = doc.AddSection();

var table = section.AddTable();
table.AddColumn();
table.AddColumn(90, TextAlignment.Right);
// Two header rows: a title across both columns, and the names of the columns.
table.AddHeaderRow().AddCell("Orders by region", columnSpan: 2);
table.AddHeaderRow("Customer", "Amount");

foreach (var (region, orders) in new[] { ("North", 26), ("East", 28), ("South", 10) })
{
    var name = table.AddRow(region);
    name.TextStyle = new TextStyle { Bold = true };
    // The name of a group is never the last row of a page.
    name.KeepWithNext = true;

    int sum = 0;
    for (int order = 1; order <= orders; order++)
    {
        int amount = 40 + order * 37 % 460;
        sum += amount;
        table.AddRow(customers[order * 7 % 5], $"{amount}.00");
    }

    // The last order stays with the total, so the total is never the first row of a page.
    table.Rows[^1].KeepWithNext = true;
    table.AddRow($"Total {region}", $"{sum}.00").TextStyle = new TextStyle { Bold = true };
}

doc.Save("groups.pdf");
```

- Set it on every row of a group but its last to keep the whole group on one page. Where the group does not
  fit beneath what is on the page, it moves to the next page whole.
- **Set on every row, it makes the whole table one group.** Leave it off the last row of each group. On the last row of
  the table it does nothing: a table is not kept with the block after it. To keep a short table on one page with
  the title above it and the note beneath it, add all three to `section.AddKeepTogether()`: see
  [Keep blocks on one page](page-setup.md#start-a-new-page-and-keep-blocks-on-one-page).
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
section.AddHeading("Visitors, 12 March 2027");

var table = section.AddTable();
table.AddColumn(30, TextAlignment.Right);
table.AddColumn();
table.AddColumn(150);
table.AddHeaderRow("", "Name", "Signature");

// Every row is exactly 24 points high, whatever is in it: the 21 rows take 504 points.
string[] expected = ["Rosa Winter", "Ben Okafor", "Eva Lindgren\nFriends of the Old Lighthouse", "Jules Fairhaven"];
for (int line = 1; line <= 21; line++)
{
    var row = table.AddRow(line.ToString(), line <= expected.Length ? expected[line - 1] : "");
    row.Height = 24;
}

// Eva Lindgren's two lines need more than 24 points. The row keeps its height and the text is cut off.
section.AddParagraph("The second line of row 3 is cut off, because every row keeps its height.");

doc.Save("sign-in.pdf");

// The document says what did not fit.
foreach (var warning in doc.Warnings)
{
    Console.WriteLine(warning.Message);
}
```

The sample prints:

```text output=TableRowHeight
Row 4 (header rows counted) of a table in the text of a section on page 1, the row that begins "3 Eva Lindgren Friends of the...", has an exact height of 24 points and the content in column 2 is taller, so it was cut off at the bottom edge of its cell: a row height of 33.3 points shows all of it.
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
  with an exact height has that height on every page. Where a row with an exact height
  has too little room beneath all of its header rows on any page, and these start a page, it is placed beneath them all
  the same and runs over the bottom margin, with a warning. Beneath other text the first header rows can stay at the foot
  of the page, and the last ones go on to the next with the row, where they fit there together. Header rows are alone on a
  page only where they are taller than such a row, or where the start of a row without an exact height has no room
  beneath them on any page.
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
  warning of the kind `RowTallerThanPage`, which is also given for text beneath the paper (see
  [Tables that run over many pages](#tables-that-run-over-many-pages)). That warning and `SpanTallerThanPage` are given for a
  table in the text of a section and for the tables inside its cells, not for one in a header, a
  footer or a text frame.
- `doc.Warnings` reports rows with an exact height taller than a page, joined rows of which not even
  the start fits, tables that are too wide, columns without room, references to an anchor that does not
  exist, [footnotes](text-and-paragraphs.md#footnotes) without room on the page of their number, characters a font cannot show, [scripts whose
  letters are not put together](fonts.md#languages), text frames that are [too low for their
  content](labels-and-fixed-positions.md#boxes-at-fixed-positions) or run off the paper, a [header or footer that is too
  tall](page-setup.md#headers-footers-and-page-numbers), text that was shortened, and blocks that were to stay together and
  did not. A picture that is too tall for the page is reported in a text frame only where it is lost for a reader, and not in a
  header or a footer. In the text and in a table cell such a picture is [made smaller](images.md).
- The header rows of a table inside a cell are not repeated where the cell continues on the next
  page.
- A table cannot be inside itself, in one of its own cells or further in, and tables, boxes side by side and text
  frames can be in one another 100 deep. What breaks this makes `Render`, `Save` and `ToRtf` throw
  `InvalidOperationException`, which says where it is. The same table may be added in several places.
- There are no named table styles.

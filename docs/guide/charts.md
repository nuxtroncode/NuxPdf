---
title: Charts
description: Bar charts, line charts, areas, pies and rings in a PDF with NuxPdf, made from a list of your own objects in one line, also in the rows of a table.
order: 57
---

# Charts

`section.AddBarChart("Sales by month, in dollars", sales, sale => sale.Month, sale => sale.Amount)` is a whole chart: the title, the
objects, what stands beneath each bar, and the value. The axis, the numbers, the names, the colors, the legend and a description for screen
readers come by themselves. A chart is drawn as shapes and text, so it is sharp at any size and its words can be searched.

| For | Use |
|---|---|
| Comparing: months, products, answers | `AddBarChart` |
| How something changes over time, or many values | `AddLineChart` |
| The parts of a whole, up to about six | `AddPieChart`, and `Ring = true` for a ring with the total |
| Against a plan or a goal | `AddLine` over bars, `AddTarget` |

The three calls work in a section, a table cell, a header and a footer, and in a text frame as `frame.Content.AddBarChart(...)`.
`page.Graphics.DrawChart` draws one at a fixed place.

## Bars from a list of objects

```csharp sample=MonthlySalesAsBars
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

decimal[] amounts = [41200, 38900, 45100, 47800, 52300, 49600, 44100, 39800, 51200, 56700, 61900, 74300];
var sales = amounts.Select((amount, i) => new Sale(new DateOnly(2027, i + 1, 1), amount)).ToList();

// The language of the document is that of the numbers and dates in a chart.
var doc = new Document { Title = "Sales in 2027", Language = "en-US" };
var section = doc.AddSection();
section.AddHeading("Sales in 2027");
// Say in the title what the values are. The rest comes by itself.
section.AddBarChart("Sales by month, in dollars", sales, sale => sale.Month, sale => sale.Amount);

doc.Save("sales-chart.pdf");
// Empty when every name had room.
foreach (var warning in doc.Warnings) Console.WriteLine(warning);

public record Sale(DateOnly Month, decimal Amount);
```

- A value is a number of any type, or `null` where there is none. Anything else is refused with the number of the object: convert text first.
- A label is a text, a date or a number. Bars keep the order of the list: sort it before.
- From about a hundred bars on they are too thin to tell apart. Use a line chart for so many values.
- **Bars always start at 0**, so that twice the height is twice the value. Where each bar has room for its value, it stands there, there is no axis, and the longest bar fills the room.
- Names stand beneath the bars, on up to three lines. Where one has no room, **the bars run from left to right**, with the names beside them.
  `chart.Horizontal = true` or `false` decides it. Dates and numbers never do that: every second or third one is shown instead.

## Several lines, and several bars

```csharp sample=LinesAndGroupedBars
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

// A null is a day without a value: a gap in the line.
var days = Enumerable.Range(0, 60).Select(i => new Day(new DateOnly(2027, 3, 1).AddDays(i), 300 + 4 * i + i % 7 * 20,
    i is > 20 and < 25 ? null : 150 + 6 * i)).ToList();
var quarters = new[] { new Quarter("Q1", 120, 80), new Quarter("Q2", 135, 92), new Quarter("Q3", 128, 110), new Quarter("Q4", 160, 121) };

var doc = new Document { Title = "Visitors and orders", Language = "en-US" };
var section = doc.AddSection();
// Several values of each object: leave the value out, and add each with its name for the legend.
section.AddLineChart("Visitors a day", days, day => day.Date)
    .AddSeries("Shop", day => day.Shop)
    .AddSeries("Website", day => day.Website);

section.AddBarChart("Orders by region", quarters, quarter => quarter.Name)
    .AddSeries("North", quarter => quarter.North)
    .AddSeries("South", quarter => quarter.South);

// The same on each other: each bar is the sum.
var together = section.AddBarChart("Orders of both regions", quarters, quarter => quarter.Name, height: 150);
together.AddSeries("North", quarter => quarter.North).AddSeries("South", quarter => quarter.South);
together.Stacked = true;

doc.Save("visitors-and-orders.pdf");
foreach (var warning in doc.Warnings) Console.WriteLine(warning);

public record Day(DateOnly Date, int Shop, int? Website);
public record Quarter(string Name, int North, int South);
```

- Of a line, dates and numbers stand as far apart as they are, sorted; texts stand side by side in the order given.
  **For a line over months give the dates**, not their names: then every second or third month is shown where there is less room. Of names, some are left out too, with a warning.
- `DateTimeOffset` values of one time zone are shown by their own clock. With several zones they stand where they were in time, on the clock of the first, unless all are at midnight:
  then they are days.
- **Charts write numbers as tables do**: one value with one format is the same text in both, so take `decimal` for money in both: 535.55 with `"N1"` is 535.6, but as a `double`, which is a hair less, 535.5.
- A series has its name in the legend also when it is the only one added with `AddSeries`. A value given to `AddLineChart` itself has none: say in the title what it is.
- **The axis of a line starts above 0** where all its values lie close together: where the highest and the lowest differ by less than a quarter of the one further from 0. From 0
  the line would look flat, and without it small changes look large. For an axis from 0 give `chart.ValueRange = (0, 500)`, with a number near your highest value, or set
  `Filled`. Charts with the same `ValueRange` can be compared by eye.
- A line with more points than the paper can show is thinned: its highest and lowest points stay.
- Up to six series have a color of their own. Up to 40 points, lines also have markers of different shape, and beyond that dashes.
- For `Stacked`, take three series or fewer where the page may be printed in black and white, and for more [small charts side by side](#in-black-and-white).

## A pie, and a chart at a fixed place

```csharp sample=APieInADocumentAndOnAPage
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

(string Name, decimal Amount)[] costs =
    [("Salaries", 412000), ("Materials", 158000), ("Rent", 96000), ("Marketing", 61000), ("Travel", 23500), ("Software", 18400), ("Insurance", 11200), ("Training", 5200)];

var doc = new Document { Title = "Costs of the year", Language = "en-US" };
var pie = doc.AddSection().AddPieChart("Costs of the year", costs, cost => cost.Name, cost => cost.Amount);
pie.Format = "C0";
doc.Save("costs.pdf");
foreach (var warning in doc.Warnings) Console.WriteLine(warning);

// At a fixed place: the left and the top edge, the width and the height, in points.
var pdf = new PdfDocument();
var page = pdf.AddPage(PageSize.Letter);
page.Graphics.DrawChart(Chart.Pie("Costs of the year", costs, cost => cost.Name, cost => cost.Amount), 72, 72, 300, 180);
pdf.Save("costs-at-a-fixed-place.pdf");
foreach (var warning in pdf.Warnings) Console.WriteLine(warning);
```

- Each slice has its name, its value and its share beside the pie. The shares have a decimal where whole percents would not add up to 100.
- Of more than six slices the five largest stay, and the others above 0 are one, "Other (3)". Values of 0 are then not listed. A value below 0 has a warning.
- A value below 0 has no slice. It is listed with a dash, and a warning says so: use a bar chart.
- `DrawChart` tags nothing by itself. In a file for a screen reader, draw it
  [between `BeginMarkedContent` and `EndMarkedContent`](accessibility.md#tag-what-you-draw-yourself).

## A line over bars, a target, areas and a ring

```csharp sample=PlanTargetAreasAndRing
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

var months = Enumerable.Range(1, 12).Select(i => new Month(new DateOnly(2027, i, 1), 40000 + i * 2500 + i % 3 * 4000, 45000 + i * 2000,
    300 + 20 * i, 120 + 35 * i)).ToList();

var doc = new Document { Title = "The year in charts", Language = "en-US" };
var section = doc.AddSection();
// A line over bars: the plan, or the year before. A target is one straight line.
section.AddBarChart("Sales and plan, in dollars", months, month => month.First)
    .AddSeries("Sales", month => month.Sales)
    .AddLine("Plan", month => month.Plan)
    .AddTarget("Break-even", 50000);

// Areas that are added up: the upper edge is the sum of both.
var visitors = section.AddLineChart("Visitors", months, month => month.First)
    .AddSeries("Shop", month => month.Shop)
    .AddSeries("Website", month => month.Website);
visitors.Filled = true;
visitors.Stacked = true;

// A ring has the total in its middle.
(string Name, int Count)[] answers = [("Yes", 61), ("No", 27), ("No opinion", 12)];
var ring = section.AddPieChart("Answers", answers, answer => answer.Name, answer => answer.Count);
ring.Ring = true;

doc.Save("year-in-charts.pdf");
foreach (var warning in doc.Warnings) Console.WriteLine(warning);

public record Month(DateOnly First, decimal Sales, decimal Plan, int Shop, int Website);
```

- **`AddLine` puts a line over bars**, on the same axis: the plan, the year before, an average. It works over one bar, over groups and with `Stacked`. The bars stay
  upright, so names that are too long are cut, and `Horizontal = true` is refused. A line chart takes another line with `AddSeries`.
- **`AddTarget("Goal", 50000)` draws a dashed line across** bars or lines, with the name and the value in the legend. The axis always reaches it. A `decimal` needs `(double)`.
  With a line or a target the values of bars are read from the axis: they do not stand above the bars. Those inside the parts of stacked bars stay, except where the line goes through one.
- **`Filled = true` makes areas of a line chart**, from 0 to each line. With several, all lines stay visible, but up to three are easy to read. With `Stacked = true` as well
  they are added up: a `null` then counts as 0. Series that go both above and below 0 cannot be added up, and are drawn each from 0, with a warning.
- **`Ring = true` makes a ring of a pie**, with the total in the middle, written as `Format` says. The total is left out, with a warning, where it has no room, or where a value is below 0.

## A chart in each row of a table

```csharp sample=AChartInEachRow
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

var products = new List<Product>
{
    new("Desk lamp", 18.50m, [42, 45, 40, 51, 58, 62]),
    new("Office chair", 149m, [90, 96, 88, 101, 120, 134]),
    new("Notebook, A5", 3.20m, [12, 9, 15, 11, 8, 10]),
};
// The same range for each chart, or a small bar in one row would be as high as a large one in the next.
int highest = products.Max(product => product.Sold.Max());

var doc = new Document { Title = "Products", Language = "en-US" };
var table = doc.AddSection().AddTable<Product>(CultureInfo.GetCultureInfo("en-US"));
table.AddColumn("Product", product => product.Name);
table.AddColumn("Price", product => product.Price, "C2", width: 70);
table.AddColumn("Sold, January to June", (cell, product) =>
{
    // So low a chart is its bars alone.
    var chart = cell.AddBarChart(null, product.Sold.Index(), month => month.Index + 1, month => month.Item, height: 30);
    chart.ValueRange = (0, highest);
    chart.AltText = $"{product.Name}: {product.Sold[0]} sold in January and {product.Sold[^1]} in June";
}, width: 160);
table.AddRows(products);

doc.Save("products-with-charts.pdf");
foreach (var warning in doc.Warnings) Console.WriteLine(warning);

public record Product(string Name, decimal Price, int[] Sold);
```

- **Give all the charts one `ValueRange`.** Each has a scale of its own otherwise, and the rows cannot be compared by eye. The values still stand on the
  bars where they have room, and the others have an axis. In charts of one size with the same names a value has the same length either way.
- Below 56 points of height or 100 of width a chart is its bars, line or pie alone, **without its title** or any other word. Say in `AltText` what it shows, and in a paragraph what the title would say.

## In black and white

The usual colors stay apart in gray for up to three series or slices. For more, do one of these:

```csharp sample=ChartsInBlackAndWhite
using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

var teams = new List<Team>
{
    new("Football", [18, 11, 16, 9]), new("Swimming", [12, 18, 6, 11]), new("Chess", [2, 12, 10, 5]), new("Tennis", [10, 6, 5, 6]), new("Gymnastics", [5, 3, 6, 4]),
};
var doc = new Document { Title = "New members", Language = "en-US" };
var section = doc.AddSection();

// The parts of a whole: a ring. The slices go round clockwise in the order of the legend, and the grays are far apart.
var ring = section.AddPieChart("New members by team", teams, team => team.Name, team => team.Joined.Sum(), height: 150);
ring.Ring = true;
ring.Colors = [PdfColor.FromGray(0), PdfColor.FromGray(0.32), PdfColor.FromGray(0.54), PdfColor.FromGray(0.73), PdfColor.FromGray(0.89)];

// Values over time: a small chart for each team, all of one height and on one scale. No color has to be told apart.
section.AddHeading("New members in each quarter", level: 2);
int highest = teams.Max(team => team.Joined.Max());
var table = section.AddTable();
table.Border = null;
table.AddColumn();
table.AddColumn();
foreach (var two in teams.Chunk(2))
{
    var row = table.AddRow();
    foreach (var team in two)
    {
        var chart = row.AddCell().AddBarChart(team.Name, team.Joined.Index(), quarter => $"Q{quarter.Index + 1}", quarter => quarter.Item, height: 100);
        chart.ValueRange = (0, highest);
        chart.Colors = [PdfColor.FromGray(0.3)];
    }
}

doc.Save("new-members.pdf");
foreach (var warning in doc.Warnings) Console.WriteLine(warning);

public record Team(string Name, int[] Joined);
```

- **Small charts side by side**, one for each series, with one height and one `ValueRange`. This is the best way for four series and more.
- **A ring or a pie** has a legend in the order of its slices, clockwise from the top, so it can be read without the colors.
- **Grays of your own** in `Colors`, for up to five parts, from 0 for black to about 0.9: 1 is white, like the paper.

## The settings

All of them are optional, and set on what the call returns: `var chart = section.AddBarChart(...); chart.Format = "C0";`.

| Setting | What it does |
|---|---|
| `Format` | How values are written: `"C0"`, `"P0"`, `"0.0"`. Without it, with the decimals that three digits need: 12.5, but 1,235 |
| `LabelFormat` | How dates and numbers beneath the chart are written: `"MMM yyyy"` |
| `Culture` | The culture of both. Without it, **that of `doc.Language`**, which is `en-US` until you set it, and never that of the computer |
| `ValueTitle` | A small line above the axis, such as `"EUR"` |
| `ValueRange` | What the axis, or the longest bar, reaches at least: `(0, 200)`. Values stay on the bars where they have room |
| `Stacked`, `Horizontal` | Bars, or filled areas, on each other; bars from left to right |
| `Filled`, `Ring` | A line chart with areas; a pie with a hole and the total |
| `Colors` | A list of `PdfColor`, one for each series or slice |
| `EmptyText`, `OtherText` | "No data" in a chart without values, and "Other" in a pie |
| `Width`, `Height`, `Alignment`, `SpaceBefore`, `SpaceAfter`, `AltText` | As for an image. Without a width a chart is as wide as the room |

**In a document that is not in English** set `doc.Language`, and also `EmptyText`, `OtherText` and `AltText`: the words "No data" and "Other", and
the first words of the description, "Bar chart", are English.

## What screen readers say

A chart is one figure. Its description has the kind, the title, the targets, the total of a ring and every value, up to 40 values in
all series together. **Of a chart with more than 40 values** it has only the first, the last, the lowest and the highest of each series. Then put a table with the numbers
beside the chart, or several smaller charts in place of one. In any case, say in `AltText` what the chart shows, in a sentence of your own:
"Sales rose from March on and were highest in December."

## When there is no room

A chart is always drawn. `doc.Warnings`, or `pdf.Warnings` for `DrawChart`, then has one warning of the kind `ChartIncomplete` for it, which says all
that is not shown and what to change: names that were cut or left out, a chart too low for its values, more series than colors, more than three targets,
areas that cannot be added up, a value below 0 in a pie, and a total that is not in its ring.

A chart that is higher than the page has room for is made lower. One without a `Height` is also made lower, by up to a quarter, so that it can be on one page with the
heading above it.

## Not supported

- Other kinds: points without a line, two axes of values, 3D.
- Settings for the font, the lines and the distances. The font is that of the text around the chart, a little smaller.
- A dark background: the colors are made for white paper.
- Slanted names, and names inside the lines or slices.
- An RTF file has the description in place of the chart.

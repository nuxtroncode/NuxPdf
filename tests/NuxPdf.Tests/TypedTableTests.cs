using System.Globalization;
using System.Numerics;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>Tables whose rows are made from objects (<see cref="Table{T}"/>), and rows across a table (NUXPDF-203).</summary>
public static class TypedTableTests
{
    private static readonly CultureInfo British = CultureInfo.GetCultureInfo("en-GB"), German = CultureInfo.GetCultureInfo("de-DE");

    public sealed record Line(string Name, int Count, decimal Price, DateOnly? Date = null);

    public interface INamed { string Name { get; } }

    private sealed class Person(string name) : INamed { public string Name => name; public override string ToString() => "person " + name; }

    private readonly record struct Point(double X, double Y);

    private static readonly Line[] Lines = [new("Bench", 4, 1389.5m, new DateOnly(2027, 3, 9)), new("Hedge", 250, 1.35m)];

    private static Table<T> New<T>(CultureInfo? culture = null) => new Document().AddSection().AddTable<T>(culture ?? British);

    private static Table<Line> Filled(CultureInfo? culture = null)
    {
        var table = New<Line>(culture);
        table.AddColumn("Name", line => line.Name);
        table.AddColumn("Count", line => line.Count, "N0");
        table.AddColumn("Price", line => line.Price, "N2", width: 80);
        table.AddColumn("Date", line => line.Date, "d MMM yyyy");
        return table;
    }

    private static string Text(TableCell cell) => string.Join("/", cell.Blocks.Cast<Paragraph>().Select(p => p.PlainText));
    private static string Text(TableRow row) => string.Join("|", row.Cells.Select(Text));
    private static string Text(Table table) => string.Join("; ", table.Rows.Select(Text));

    private static T Thrown<T>(Action action) where T : Exception
    {
        try { action(); } catch (T e) { return e; }
        throw new Exception($"expected {typeof(T).Name}");
    }

    // ---- one world ------------------------------------------------------------------------

    /// <summary>A program with every part of it gives the bytes, and the RTF, of the same table made by hand.</summary>
    [Fact]
    public static void ItGivesTheBytesOfTheSameTableMadeByHand()
    {
        static Document Make(bool byHand)
        {
            var doc = new Document { Title = "Order", PageSetup = new PageSetup { Size = new PageSize(400, 200), Margins = new Margins(20) } };
            var section = doc.AddSection();
            var many = Enumerable.Range(0, 30).SelectMany(_ => Lines).ToList();
            if (byHand)
            {
                var table = section.AddTable();
                table.AddColumn();
                table.AddColumn(null, TextAlignment.Right);
                table.AddColumn(80, TextAlignment.Right);
                table.AddColumn();
                table.AddHeaderRow("Name", "Count", "Price", "Date");
                table.AddRow().AddCell("Group", columnSpan: 4);
                foreach (var line in many)
                    table.AddRow(line.Name, line.Count.ToString("N0", British), line.Price.ToString("N2", British), line.Date?.ToString("d MMM yyyy", British) ?? "");
                table.Rows[^1].KeepWithNext = true;
                var total = table.AddRow();
                total.AddCell("Total", columnSpan: 2);
                total.AddCell(many.Sum(line => line.Price).ToString("N2", British));
                total.AddCell();
            }
            else
            {
                var table = section.AddTable<Line>(British);
                table.AddColumn("Name", line => line.Name);
                table.AddColumn("Count", line => line.Count, "N0");
                table.AddColumn("Price", line => line.Price, "N2", width: 80);
                table.AddColumn("Date", line => line.Date, "d MMM yyyy");
                table.AddSpanningRow("Group");
                table.AddRows(many);
                table.AddTotalRow("Total", many.Sum(line => line.Price), null);
                // The cells of a text that stands at the left whatever the column says, as the hand-made ones do in this table.
                table.Rows[1][0].Alignment = table.Rows[^1][0].Alignment = null;
            }
            return doc;
        }
        True(RowBorderTests.Bytes(Make(false)).AsSpan().SequenceEqual(RowBorderTests.Bytes(Make(true))), "the PDF");
        Equal(Make(true).ToRtf(), Make(false).ToRtf(), "the RTF");
    }

    [Fact]
    public static void RandomDocumentsWithTablesFromObjectsAreTheSameWithThoseMadeByHand()
    {
        var image = PdfImage.FromFile(Asset("logo.png"));
        int tables = 0;
        for (int i = 0; i < LongRun.Cases(40); i++)
        {
            Document Build(bool byHand)
            {
                // Documents without blocks of their own: those are in the other random tests.
                var doc = new Document { Tagged = i % 2 == 0, FontSize = 6 + i % 9, PageSetup = new PageSetup { Size = new PageSize(300 + 10 * (i % 30), 300 + 15 * (i % 20)), Margins = new Margins(20) } };
                doc.AddSection().AddImage(image, 20, "logo");
                doc.AddSection();
                tables += RandomDocuments.AddObjectTables(doc, new Random(i), byHand);
                return doc;
            }
            Document typed = Build(false), byHand = Build(true);
            True(RowBorderTests.Bytes(typed).AsSpan().SequenceEqual(RowBorderTests.Bytes(byHand)), $"the PDF of document {i}");
            Equal(byHand.ToRtf(), typed.ToRtf(), $"the RTF of document {i}");
        }
        True(tables > (LongRun.Quick ? 40 : 300), $"tables: {tables}");
    }

    [Fact]
    public static void TextRowsHeaderRowsAndPlainColumnsWorkOnItToo()
    {
        var table = New<Line>();
        table.AddHeaderRow("above");
        table.AddColumn(30, TextAlignment.Center);
        table.AddColumn("Name", line => line.Name);
        table.AddColumn();
        table.AddColumn("Count", line => line.Count);
        table.AddRow("a", "b", "c", "d");
        Equal(4, table.AddRow(Lines[0]).Cells.Count, "a cell for each column, for the program to fill");
        Equal("above; |Name||Count; a|b|c|d; |Bench||4", Text(table));
        Equal(2, table.HeaderRowCount, "header rows");
        True(ReferenceEquals(table.HeaderRow, table.Rows[1]), "the headers are beneath the row that was there");
    }

    [Fact]
    public static void ATextFrameAndACellCanHaveOne()
    {
        var section = new Document().AddSection();
        Table<Line> inFrame = section.AddTextFrame(0, 0).AddTable<Line>(German), inCell = section.AddTable().AddRow()[0].AddTable<Line>(British);
        True(inFrame.Culture == German && inCell.Culture == British, "with their culture");
        Equal("culture", Thrown<ArgumentNullException>(() => section.AddTable<Line>(null!)).ParamName);
        Equal(2, section.Blocks.Count, "nothing is added without a culture");
    }

    // ---- values ---------------------------------------------------------------------------

    [Fact]
    public static void NumbersAndDatesAreWrittenWithTheCultureOfTheTableAndNeverTheComputers()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            foreach (string computer in new[] { "en-US", "ar-EG", "de-CH" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(computer);
                var german = Filled(German);
                german.AddRows(Lines);
                german.AddTotalRow("Summe", 1234567, 1390.85m, new DateOnly(2027, 5, 1));
                Equal("Name|Count|Price|Date; Bench|4|1.389,50|9 März 2027; Hedge|250|1,35|; Summe|1.234.567|1.390,85|1 Mai 2027", Text(german), computer);
                // Without a format, too.
                var plain = New<decimal>(German);
                plain.AddColumn("", number => number);
                Equal("1,5", Text(plain.AddRow(1.5m)), computer);
            }
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public static void AChangeOfTheCultureHoldsForTheRowsAfterIt()
    {
        var table = Filled();
        table.AddRow(Lines[0]);
        table.Culture = German;
        table.AddRow(Lines[0]);
        Equal("Bench|4|1,389.50|9 Mar 2027; Bench|4|1.389,50|9 März 2027", string.Join("; ", table.Rows.Skip(1).Select(Text)));
        Throws<ArgumentNullException>(() => table.Culture = null!);
        True(table.Culture == German, "null changes nothing");
    }

    [Fact]
    public static void ATextIsShownAsItIsAnythingElseByToStringAndNullIsAnEmptyCell()
    {
        var table = New<object?[]>();
        table.AddColumn("", values => values[0], "N1");
        foreach (var (value, text) in new (object?, string)[] { ("N1", "N1"), (2, "2.0"), (new Person("Ada"), "person Ada"), (true, "True"), (null, "") })
        {
            var cell = table.AddRow([value])[0];
            Equal(text, Text(cell), $"{value}");
            Equal(text == "" ? 0 : 1, cell.Blocks.Count, "an empty cell has no paragraph");
        }
        var nullable = New<int?[]>();
        nullable.AddColumn("", values => values[0], "0.0");
        Equal("3.0", Text(nullable.AddRow([3])));
        Equal("", Text(nullable.AddRow([null])));
    }

    [Fact]
    public static void AColumnOfNumbersStandsAtTheRightUnlessItIsToldOtherwise()
    {
        static TextAlignment? Of<TValue>(TextAlignment? given = null) => New<Line>().AddColumn("", _ => default(TValue)!, alignment: given).Alignment;
        TextAlignment?[] numbers = [Of<int>(), Of<decimal>(), Of<double>(), Of<long>(), Of<float>(), Of<short>(), Of<byte>(), Of<uint>(), Of<ulong>(), Of<ushort>(), Of<sbyte>(),
            Of<nint>(), Of<nuint>(), Of<Half>(), Of<Int128>(), Of<UInt128>(), Of<BigInteger>(), Of<int?>(), Of<decimal?>(), Of<double?>()];
        for (int i = 0; i < numbers.Length; i++) Equal(TextAlignment.Right, numbers[i], $"number {i}");
        foreach (var other in new[] { Of<string>(), Of<DateOnly>(), Of<DateTime?>(), Of<object>(), Of<bool>(), Of<DayOfWeek>(), Of<TimeSpan>() })
            Equal(null, other, "not a number");
        Equal(TextAlignment.Left, Of<int>(TextAlignment.Left), "told so");
        Equal(TextAlignment.Center, Of<string>(TextAlignment.Center));
        Equal(80.0, New<Line>().AddColumn("", line => line.Count, width: 80).Width!.Value, "the width");
    }

    [Fact]
    public static void TheCellIsGivenWithTheObjectAfterItsTextIsInIt()
    {
        var table = New<Line>();
        table.AddColumn("Name", line => line.Name, cell: (cell, line) => { Equal(line.Name, Text(cell)); cell.AddParagraph($"{line.Count}"); });
        var own = table.AddColumn("Own", (cell, line) => { Equal(0, cell.Blocks.Count, "an empty cell"); cell.AddParagraph(line.Name + "!"); }, 50, TextAlignment.Right);
        table.AddRows(Lines);
        Equal("Name|Own; Bench/4|Bench!; Hedge/250|Hedge!", Text(table));
        True(own is { Width: 50, Alignment: TextAlignment.Right }, "width and alignment");
        Throws<ArgumentNullException>(() => New<Line>().AddColumn("", (Action<TableCell, Line>)null!));
        Throws<ArgumentNullException>(() => New<Line>().AddColumn("", (Func<Line, int>)null!));
        Throws<ArgumentNullException>(() => New<Line>().AddColumn(null!, line => line.Count));
    }

    [Fact]
    public static void TheObjectsCanBeOfAStructARecordAnInterfaceAndMore()
    {
        var points = New<Point>();
        points.AddColumn("X", p => p.X, "0.0");
        Equal(2, points.AddRows([new Point(1, 2), default]));
        Equal("X; 1.0; 0.0", Text(points));
        var named = New<INamed>();
        named.AddColumn("Name", p => p.Name);
        // A list of a class that implements it.
        named.AddRows(new List<Person> { new("Ada") });
        Equal("Name; Ada", Text(named));
        var texts = New<string>();
        texts.AddColumn("Length", text => text.Length);
        texts.AddRow("four");
        texts.AddRow("one", "two");
        Equal("Length; 4; one|two", Text(texts), "one text is the object, two are a row of texts");
        var tuples = New<(string Name, int? Age)>();
        tuples.AddColumn("Age", t => t.Age);
        tuples.AddRow(("Ada", null));
        Equal("Age; ", Text(tuples));
    }

    [Fact]
    public static void TheValuesAreReadWhenTheRowIsAdded()
    {
        var table = New<int[]>();
        table.AddColumn("", values => values[0]);
        int[] one = [1];
        table.AddRow(one);
        one[0] = 2;
        Equal("; 1", Text(table));
    }

    // ---- header ---------------------------------------------------------------------------

    [Fact]
    public static void TheHeaderRowIsTheOneAddHeaderRowMakesAndCanBeStyledFirst()
    {
        var table = Filled();
        var byHand = new Document().AddSection().AddTable().AddHeaderRow();
        True(table.HeaderRow.Background == byHand.Background && table.HeaderRow.TextStyle.Bold == true, "bold and shaded");
        Equal(1, table.HeaderRowCount, "repeated");
        Equal(1, table.Rows.Count, "one row for all columns");
        var first = New<Line>();
        first.HeaderRow.Background = PdfColor.Red;
        first.AddColumn("Name", line => line.Name);
        Equal(1, first.Rows.Count);
        True(first.Rows[0].Background == PdfColor.Red, "the row that was styled has the headers");
        Equal("Name", Text(first.Rows[0]));
        Equal(0, New<Line>().Rows.Count, "a table without columns has no row");
    }

    [Fact]
    public static void AColumnAfterTheFirstObjectIsRefused()
    {
        var table = Filled();
        table.AddRow("a text");
        table.AddColumn("Late", line => line.Count);
        table.AddRow(Lines[0]);
        string before = Text(table);
        foreach (var add in new Action[] { () => table.AddColumn("Later", line => line.Count), () => table.AddColumn("Later", (cell, line) => { }) })
        {
            string message = Thrown<InvalidOperationException>(add).Message;
            True(message.Contains("\"Later\"") && message.Contains("1 row") && message.Contains("before the first object"), message);
        }
        Equal(5, table.Columns.Count, "columns");
        Equal(before, Text(table));
    }

    [Fact]
    public static void AWidthThatIsRefusedLeavesTheTableAsItWas()
    {
        var table = New<Line>();
        Throws<ArgumentOutOfRangeException>(() => table.AddColumn("Name", line => line.Name, width: -1));
        True(table.Rows.Count == 0 && table.Columns.Count == 0, "no row and no column");
    }

    // ---- sequences ------------------------------------------------------------------------

    [Fact]
    public static void ASequenceIsReadOnceAndCounted()
    {
        int started = 0;
        IEnumerable<Line> Lazy(int count)
        {
            started++;
            for (int i = 0; i < count; i++) yield return Lines[i];
        }
        var table = Filled();
        Equal(2, table.AddRows(Lazy(2), "nothing"));
        Equal(1, started, "read");
        Equal(3, table.Rows.Count, "no row for an empty list");
        Equal(0, table.AddRows(Lazy(0), "nothing"));
        Equal(2, started, "read");
        True(table.Rows[^1].Cells is [{ ColumnSpan: 4, Alignment: TextAlignment.Left }] && Text(table.Rows[^1]) == "nothing", "a row that says so, across the table");
        Equal(0, table.AddRows(Lazy(0)));
        Equal(4, table.Rows.Count, "without a text, no row");
        Throws<ArgumentNullException>(() => table.AddRows(null!));
    }

    // ---- what fails -----------------------------------------------------------------------

    [Fact]
    public static void AFailureNamesItsPlaceAndLeavesTheTableAsItWas()
    {
        var table = New<Line>();
        table.AddColumn("Name", line => line.Name);
        table.AddColumn("Note", line => line.Name == "bad" ? throw new KeyNotFoundException("no note") : "note", cell: (cell, line) => { if (line.Count < 0) throw new ArgumentException("below 0"); });
        table.AddRow(Lines[0]);
        string before = Text(table);
        void Fails(Action add, string message, Type inner)
        {
            var e = Thrown<InvalidOperationException>(add);
            Equal(message, e.Message);
            True(e.InnerException?.GetType() == inner, $"inside: {e.InnerException?.GetType().Name}");
            Equal(before, Text(table), "the table");
        }
        Line bad = new("bad", 1, 1), below = new("x", -1, 1);
        Fails(() => table.AddRow(bad), "Object 2 of this table, column \"Note\": KeyNotFoundException: no note", typeof(KeyNotFoundException));
        Fails(() => table.AddRow(below), "Object 2 of this table, column \"Note\": ArgumentException: below 0", typeof(ArgumentException));
        // The rows of a sequence are added together, or none of them.
        Fails(() => table.AddRows([Lines[0], Lines[1], bad]), "Object 4 of this table, column \"Note\": KeyNotFoundException: no note", typeof(KeyNotFoundException));
        // It can be put right and tried again, and is counted as if nothing had happened.
        Fails(() => table.AddRow(bad), "Object 2 of this table, column \"Note\": KeyNotFoundException: no note", typeof(KeyNotFoundException));
        // A format the value does not know.
        var dates = Filled();
        dates.Columns.RemoveAt(3);
        dates.AddColumn("When", line => line.Date, "%");
        before = Text(table = dates);
        Fails(() => table.AddRow(Lines[0]), "Object 1 of this table, column \"When\": FormatException: " + Thrown<FormatException>(() => Lines[0].Date!.Value.ToString("%", British)).Message, typeof(FormatException));
        table.AddColumn("Still", line => line.Count);
    }

    [Fact]
    public static void AnObjectThatIsNullIsRefusedWithItsNumber()
    {
        var table = Filled();
        table.AddRow(Lines[0]);
        string before = Text(table);
        True(Thrown<ArgumentNullException>(() => table.AddRow((Line)null!)).Message.StartsWith("Object 2 of this table is null."), "one object");
        True(Thrown<ArgumentNullException>(() => table.AddRows([Lines[0], Lines[1], null!])).Message.StartsWith("Object 4 of this table is null."), "in a sequence");
        Equal(before, Text(table), "the table");
    }

    [Fact]
    public static void WhatASequenceThrowsComesThroughAndLeavesTheTableAsItWas()
    {
        static IEnumerable<Line> Broken() { yield return Lines[0]; throw new TimeoutException("the database"); }
        var table = Filled();
        Equal("the database", Thrown<TimeoutException>(() => table.AddRows(Broken(), "nothing")).Message);
        Equal(1, table.Rows.Count, "the header row alone");
        table.AddColumn("Still", line => line.Count);
    }

    // ---- totals and rows across -------------------------------------------------------------

    [Fact]
    public static void ATotalHasItsValuesInTheLastColumnsAndTheRowAboveIsKeptWithIt()
    {
        var table = Filled();
        table.AddRows(Lines);
        var total = table.AddTotalRow("Total", 1390.85m, null);
        Equal("Total|1,390.85|", Text(total), "in the format of the column, and null leaves a cell empty");
        True(total.Cells[0] is { ColumnSpan: 2, Alignment: TextAlignment.Left }, "the name covers the columns without a value");
        Equal("False, False, True, False", string.Join(", ", table.Rows.Select(row => row.KeepWithNext)), "kept: the row above and no other");
        True(total.Background is null && total.TextStyle.Bold is null && total.Cells.All(cell => cell.Borders is null), "no look of its own");
        // A second one keeps the first; a text is written as it is.
        table.AddTotalRow("Paid", "in part");
        True(total.KeepWithNext, "the first total");
        Equal("Paid|in part", Text(table.Rows[^1]));
        True(table.AddTotalRow("Nothing more").Cells is [{ ColumnSpan: 4 }], "a name alone is across the table");
        var empty = Filled();
        empty.AddTotalRow("Total", null, null);
        True(!empty.HeaderRow.KeepWithNext, "a header row is left as it is");
    }

    [Fact]
    public static void ATotalThatIsRefusedLeavesTheTableAsItWas()
    {
        var table = Filled();
        table.AddRow(Lines[0]);
        string before = Text(table);
        string message = Thrown<ArgumentException>(() => table.AddTotalRow("Total", 1, 2, 3, 4)).Message;
        True(message.Contains("4 values") && message.Contains("4 columns") && message.Contains("its name and 3"), message);
        // An array of numbers is one argument for C#, and would be written as "System.Decimal[]".
        True(Thrown<ArgumentException>(() => table.AddTotalRow("Total", new[] { 1m, 2m })).Message.Contains("is a list"), "an array");
        var e = Thrown<InvalidOperationException>(() => table.AddTotalRow("Total", null, new TimeOnly(9, 30)));
        True(e.Message.StartsWith("The row \"Total\", column \"Date\": a value of the type TimeOnly cannot be written with the format \"d MMM yyyy\". Give it as text. ") && e.InnerException is FormatException, e.Message);
        Throws<ArgumentNullException>(() => table.AddTotalRow(null!));
        Throws<ArgumentNullException>(() => table.AddTotalRow("Total", null!));
        Equal(before, Text(table), "the table");
        True(!table.Rows[^1].KeepWithNext, "the row above is not kept with a row that is not there");
        Equal("Total|1|2.00|", Text(table.AddTotalRow("Total", new object?[] { 1, 2m, null })), "all of them as an array of objects");
    }

    [Fact]
    public static void ATotalOfAnotherKindThanItsColumnIsRefusedWhereTheColumnHasAFormat()
    {
        var table = Filled();
        table.AddColumn("Any", line => (object)line.Count, "N1");
        table.AddColumn("Day", line => line.Name.Length > 4 ? DayOfWeek.Monday : DayOfWeek.Friday, "D");
        table.AddRow(Lines[0]);
        string before = Text(table);
        // Count, Price, Date, Any, Day: a count beneath dates would be "d MMM yyyy", and a date beneath "N2" would be "N2".
        foreach (var (at, column, value) in new (int, string, object)[] { (2, "Date", 5), (2, "Date", 1.5m), (1, "Price", new DateTime(2027, 1, 31)), (0, "Count", new DateOnly(2027, 1, 31)),
            (0, "Count", TimeSpan.FromHours(1)), (1, "Price", true), (0, "Count", DayOfWeek.Monday), (1, "Price", Guid.Empty), (3, "Any", 5), (3, "Any", DateTime.Now), (4, "Day", 3) })
        {
            var values = new object?[5];
            values[at] = value;
            var e = Thrown<ArgumentException>(() => table.AddTotalRow("All", values));
            True(e.ParamName == "values" && e.Message.Contains($"Value {at + 1} of the row \"All\"") && e.Message.Contains($"column \"{column}\"") && e.Message.Contains("Give it as text"), e.Message);
            Equal(before, Text(table), "the table");
            True(!table.Rows[^1].KeepWithNext, "the row above");
        }
        // Any number beneath numbers, any date beneath dates, a text everywhere.
        Equal("All|5.00|31 Jan 2027|x|Monday".Replace("|5.00", "|7|5.00"), Text(table.AddTotalRow("All", 7L, 5, new DateTimeOffset(2027, 1, 31, 0, 0, 0, TimeSpan.Zero), "x", "Monday")));
        Equal("All|5|6|7|8|1", Text(table.AddTotalRow("All", "5", "6", "7", "8", DayOfWeek.Monday)));
        // A column without a format, or without a value of its own, writes each as the culture does.
        var open = New<Line>();
        open.AddColumn("Name", line => line.Name);
        open.AddColumn("Date", line => line.Date);
        open.AddColumn("Own", (cell, line) => { });
        open.AddColumn("Empty format", line => line.Count, "");
        open.AddColumn();
        Equal("All|5|1.5|31/01/2027|True", Text(open.AddTotalRow("All", 5, 1.5m, new DateOnly(2027, 1, 31), true)));
    }

    [Fact]
    public static void WhatATotalRowHasRoomForIsSaidInWords()
    {
        var one = New<Line>();
        one.AddColumn("Name", line => line.Name);
        string message = Thrown<ArgumentException>(() => one.AddTotalRow("Total", 1)).Message;
        True(message.StartsWith("The row \"Total\" was given 1 value. In a table of 1 column it has room for its name and 0."), message);
    }

    [Fact]
    public static void ADurationIsAKindOfItsOwn()
    {
        var table = New<Line>();
        table.AddColumn("Name", line => line.Name);
        table.AddColumn("Took", line => TimeSpan.FromHours(line.Count), @"h\:mm");
        table.AddColumn("When", line => new DateTime(2027, 1, 31), "HH:mm");
        True(Thrown<ArgumentException>(() => table.AddTotalRow("Until", new DateTime(2027, 1, 31, 10, 0, 0), null)).Message.Contains("\"Took\""), "a date under durations");
        True(Thrown<ArgumentException>(() => table.AddTotalRow("Sum", null, TimeSpan.FromHours(5))).Message.Contains("\"When\""), "a duration under dates");
        Equal("Sum|5:30|", Text(table.AddTotalRow("Sum", TimeSpan.FromHours(5.5), null)));
        // As the guide says it.
        var sum = TimeSpan.FromHours(27.5);
        Equal("Sum|3:30|", Text(table.AddTotalRow("Sum", sum, null)), "the format leaves out the day");
        Equal("Sum|27:30|", Text(table.AddTotalRow("Sum", $"{(int)sum.TotalHours}:{sum:mm}", null)));
    }

    [Fact]
    public static void ARefusedTotalSaysHowItIsGivenAsText()
    {
        static string Hint<TValue>(string format, object value)
        {
            var table = New<Line>();
            table.AddColumn("Name", line => line.Name);
            table.AddColumn("Of", _ => default(TValue)!, format);
            string message = Thrown<ArgumentException>(() => table.AddTotalRow("All", value)).Message;
            return message[message.IndexOf("value.ToString", StringComparison.Ordinal)..].Split(" (Parameter")[0];
        }
        // Where the column takes any type its own format is the one; of another kind it would be the mistake that is refused.
        Equal("value.ToString(\"N2\", culture).", Hint<object>("N2", 5m));
        Equal("value.ToString(@\"h\\:mm\", culture).", Hint<object>(@"h\:mm", TimeSpan.Zero));
        Equal("value.ToString(\"N0\", culture).", Hint<DateOnly>("d MMM yyyy", 5));
        Equal("value.ToString(\"d\", culture).", Hint<decimal>("N2", new DateOnly(2027, 1, 31)));
        Equal("value.ToString(\"t\", culture).", Hint<decimal>("N2", new TimeOnly(9, 30)));
        Equal("value.ToString(\"g\", culture).", Hint<decimal>("N2", TimeSpan.Zero));
        Equal("value.ToString().", Hint<decimal>("N2", true));
        var table = New<Line>();
        table.AddColumn("Name", line => line.Name);
        table.AddColumn("When", _ => DateTime.Now, "g");
        string mixed = Thrown<InvalidOperationException>(() => table.AddTotalRow("Until", new DateOnly(2027, 1, 31))).Message;
        True(mixed.Contains("type DateOnly") && mixed.Contains("format \"g\""), mixed);
    }

    [Fact]
    public static void AnAsyncFunctionThatFillsCellsIsRefused()
    {
        var table = New<Line>();
        static async void Fill(TableCell cell, Line line) { await Task.Yield(); cell.AddParagraph(line.Name); }
        foreach (var add in new Action[] {
            () => table.AddColumn("Mail", async (cell, line) => { await Task.Yield(); cell.AddParagraph(line.Name); }),
            () => table.AddColumn("Mail", line => line.Name, cell: async (cell, line) => { await Task.Yield(); cell.AddParagraph(line.Name); }),
            () => table.AddColumn("Mail", Fill) })
        {
            var e = Thrown<ArgumentException>(add);
            True(e.ParamName == "cell" && e.Message.Contains("\"Mail\" is async"), e.Message);
            True(table.Columns.Count == 0 && table.Rows.Count == 0, "the table");
        }
    }

    private class NoWords;
    private readonly struct NoWordsEither;
    private sealed class SaysItsName { public override string ToString() => GetType().ToString(); }

    [Fact]
    public static void AValueThatWouldBeShownAsTheNameOfItsTypeIsRefused()
    {
        var table = New<object>();
        table.AddColumn("Name", _ => "x");
        table.AddColumn("Any", value => value);
        table.AddRow("text");
        string before = Text(table);
        foreach (var value in new[] { new NoWords(), new NoWordsEither(), (Func<int>)(() => 1), new object(), new Tuple<NoWords>[0].GetEnumerator() })
        {
            var e = Thrown<InvalidOperationException>(() => table.AddRow(value));
            True(e.InnerException is ArgumentException && e.Message.StartsWith("Object 2 of this table, column \"Any\": ") && e.Message.Contains("no ToString() of its own"), e.Message);
            var total = Thrown<ArgumentException>(() => table.AddTotalRow("All", value));
            True(total.ParamName == "values" && total.Message.StartsWith("Value 1 of the row \"All\" is of the type "), total.Message);
            Equal(before, Text(table), "the table");
        }
        True(!table.Rows[^1].KeepWithNext, "the row above");
        // A name that is given on purpose, the type itself as a value, and what says something else.
        foreach (object value in new object[] { new SaysItsName(), typeof(NoWords), typeof(object).GetType(), DayOfWeek.Monday, true, new Person("Ada"), (1, "a"), new { A = 1 } })
        {
            Equal("x|" + value, Text(table.AddRow(value)));
            Equal("All|" + value, Text(table.AddTotalRow("All", value)));
        }
    }

    private readonly struct Plain;
    private sealed class Several : List<int>, IFormattable { public string ToString(string? format, IFormatProvider? culture) => "several " + format; }

    [Fact]
    public static void AColumnOfListsOrTasksIsRefused()
    {
        static void Refused<TValue>(string what)
        {
            var table = New<Line>();
            var e = Thrown<ArgumentException>(() => table.AddColumn("Tags", _ => default(TValue)!));
            True(e.ParamName == "value" && e.Message.Contains("\"Tags\"") && e.Message.Contains(what), e.Message);
            True(table.Columns.Count == 0 && table.Rows.Count == 0, "the table");
        }
        Refused<List<string>>("a list");
        Refused<decimal[]>("a list");
        Refused<IEnumerable<int>>("a list");
        Refused<Dictionary<string, int>>("a list");
        Refused<Task<string>>("a task");
        Refused<Task>("a task");
        Refused<ValueTask>("a task");
        Refused<ValueTask<int>>("a task");
        Refused<ValueTask<int>?>("a task");
        // The function that a program would write by mistake.
        Throws<ArgumentException>(() => New<Line>().AddColumn("Name", async line => { await Task.Yield(); return line.Name; }));
        var own = New<Line>();
        own.AddColumn("", _ => new Several(), "x");
        Equal("several x", Text(own.AddRow(Lines[0])), "a list that writes itself");
        Equal("total|several x", Text(Two(own).AddTotalRow("total", new Several())));

        // A column of object is only found out when a value comes.
        var table = New<object>();
        table.AddColumn("Any", value => value);
        table.AddRow("text");
        string before = Text(table);
        foreach (var (value, what) in new (object, string)[] { (new[] { 1 }, "a list"), (Task.FromResult(1), "a task"), (default(ValueTask), "a task"), (new ValueTask<int>(1), "a task") })
        {
            var e = Thrown<InvalidOperationException>(() => table.AddRow(value));
            True(e.InnerException is ArgumentException && e.Message.StartsWith("Object 2 of this table, column \"Any\": ") && e.Message.Contains(what), e.Message);
            Equal(before, Text(table), "the table");
        }
        True(Thrown<ArgumentException>(() => Filled().AddTotalRow("Total", Task.FromResult(1m), null)).Message.Contains("is a task"), "in a total");

        static Table<Line> Two(Table<Line> of) { var table = New<Line>(); table.AddColumn("", _ => ""); table.AddColumn("", _ => new Several(), "x"); return table; }
    }

    [Fact]
    public static void AFormatForValuesThatHaveNoneIsRefused()
    {
        static void Refused<TValue>()
        {
            var table = New<Line>();
            var e = Thrown<ArgumentException>(() => table.AddColumn("Name", _ => default(TValue)!, "N2"));
            True(e.ParamName == "format" && e.Message.Contains("\"Name\"") && e.Message.Contains("\"N2\""), e.Message);
            Equal(0, table.Columns.Count);
            table.AddColumn("Name", _ => default(TValue)!, "");
        }
        Refused<string>();
        Refused<bool?>();
        Refused<Plain>();
        Refused<Person>();
        New<Line>().AddColumn("", _ => (IFormattable)1, "N2");
        New<Line>().AddColumn("", _ => (int?)1, "N2");
        New<Line>().AddColumn("", _ => (IComparable)1, "N2");
    }

    [Fact]
    public static void ACancellationComesThroughAsItIs()
    {
        var table = New<Line>();
        table.AddColumn("Name", line => line.Name);
        table.AddColumn("Slow", line => line.Count < 0 ? throw new TaskCanceledException("stopped") : line.Count);
        Equal("stopped", Thrown<OperationCanceledException>(() => table.AddRow(new Line("x", -1, 1))).Message);
        Equal("stopped", Thrown<OperationCanceledException>(() => table.AddRows([Lines[0], new Line("x", -1, 1)])).Message);
        Equal(1, table.Rows.Count, "the header row alone");
    }

    [Fact]
    public static void ADebuggerDoesNotAddTheHeaderRowAndTheRowCanBeTakenOut()
    {
        var shown = typeof(Table<>).GetProperty("HeaderRow")!.GetCustomAttributes(typeof(System.Diagnostics.DebuggerBrowsableAttribute), false);
        True(shown is [System.Diagnostics.DebuggerBrowsableAttribute { State: System.Diagnostics.DebuggerBrowsableState.Never }], "hidden from a debugger, which would add the row");
        // As the guide says it.
        var table = New<Line>();
        table.AddColumn("", line => line.Name);
        table.AddColumn("", line => line.Count);
        table.Rows.Remove(table.HeaderRow);
        table.HeaderRowCount = 0;
        table.AddRows(Lines);
        table.AddTotalRow("Total", 254);
        Equal("Bench|4; Hedge|250; Total|254", Text(table));
    }

    [Fact]
    public static void ARowAcrossTheTableWorksOnEveryTableAndStandsAtTheLeft()
    {
        var table = new Document().AddSection().AddTable();
        True(table.AddSpanningRow("alone").Cells is [{ ColumnSpan: 1 }], "in a table without columns or rows");
        table.Rows.Clear();
        table.AddRow("a", "b").AddCell("c", columnSpan: 2);
        True(table.AddSpanningRow("x").Cells is [{ ColumnSpan: 4 }], "without columns, as wide as the first row");
        table = new Document().AddSection().AddTable();
        table.AddColumn(null, TextAlignment.Right);
        table.AddColumn();
        var row = table.AddSpanningRow("Group");
        True(row.Cells is [{ ColumnSpan: 2, Alignment: TextAlignment.Left }] && ReferenceEquals(row, table.Rows[^1]), "across its columns, at the left");
        Throws<ArgumentNullException>(() => table.AddSpanningRow(null!));
        Equal(1, table.Rows.Count, "rows");
    }

    [Fact]
    public static void ATotalIsNeverAloneAtTheTopOfAPage()
    {
        for (int rows = 1; rows < 30; rows++)
        {
            var doc = new Document { PageSetup = new PageSetup { Size = new PageSize(300, 200), Margins = new Margins(20) } };
            var table = doc.AddSection().AddTable<int>(British);
            table.AddColumn("Number", i => i);
            table.AddColumn("Square", i => i * i);
            table.AddRows(Enumerable.Range(1, rows));
            table.AddTotalRow("Total", 1);
            var last = PageContent.OfAll(doc.ToArray())[^1].Texts.Select(text => text.Value).ToList();
            True(last.IndexOf("Total") >= 4, $"{rows} rows: the last page has {string.Join(" ", last)}");
        }
    }

    // ---- cost -----------------------------------------------------------------------------

    /// <summary>What a call allocates does not depend on the machine: rows from objects take little more than the loop.</summary>
    [Fact]
    public static void ManyRowsTakeLittleMoreMemoryThanTheLoop()
    {
        const int rows = 20_000;
        var items = Enumerable.Range(0, rows).Select(i => new Line("Item " + i, i, i / 100m, new DateOnly(2027, 1, 1))).ToList();
        long Allocated(Action<Section> make)
        {
            var section = new Document().AddSection();
            long before = GC.GetAllocatedBytesForCurrentThread();
            make(section);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        void Loop(Section section)
        {
            var table = section.AddTable();
            table.AddHeaderRow("Name", "Count", "Price", "Date");
            foreach (var line in items) table.AddRow(line.Name, line.Count.ToString("N0", British), line.Price.ToString("N2", British), line.Date?.ToString("d MMM yyyy", British) ?? "");
        }
        void Typed(Section section)
        {
            var table = section.AddTable<Line>(British);
            table.AddColumn("Name", line => line.Name);
            table.AddColumn("Count", line => line.Count, "N0");
            table.AddColumn("Price", line => line.Price, "N2");
            table.AddColumn("Date", line => line.Date, "d MMM yyyy");
            table.AddRows(items);
        }
        Allocated(Loop);
        Allocated(Typed);
        long loop = Allocated(Loop), typed = Allocated(Typed);
        True(typed < loop * 1.15, $"{typed:N0} bytes, and {loop:N0} for the loop");
    }
}

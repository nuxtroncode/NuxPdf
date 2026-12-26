using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;

namespace NuxPdf.Layout;

/// <summary>
/// A table whose rows are made from objects of one type, such as the lines of an invoice. Each column is said once, with
/// its header and the value it shows of an object. It is a <see cref="Table"/>: its rows and cells are ordinary ones, and
/// everything a table has works on it. <see cref="BlockContainer.AddTable{T}"/> makes one.
/// </summary>
/// <remarks>
/// The values are read when a row is added: what changes in an object later does not change the table. Where
/// <typeparamref name="T"/> is <see cref="string"/> or <see cref="object"/>, <c>AddRow("text")</c> with one text adds the
/// row of that object, and not a row with one cell.
/// </remarks>
/// <typeparam name="T">The type of the objects: a class, a record, a struct or an interface.</typeparam>
/// <example>
/// <code>
/// // using System.Globalization; using NuxPdf.Layout;
/// var works = new[] { (What: "Consulting", Hours: 12.5m, Amount: 1500m), (What: "Travel", Hours: 3m, Amount: 210m) };
/// var doc = new Document();
/// var table = doc.AddSection().AddTable&lt;(string What, decimal Hours, decimal Amount)&gt;(CultureInfo.GetCultureInfo("en-GB"));
/// table.AddColumn("Item", work => work.What);
/// table.AddColumn("Hours", work => work.Hours, "0.0", width: 60);
/// table.AddColumn("Amount", work => work.Amount, "N2", width: 80);
/// table.AddRows(works, "No work this month");
/// table.AddTotalRow("Total", works.Sum(work => work.Amount));
/// doc.Save("work.pdf");
/// </code>
/// </example>
public sealed class Table<T> : Table
{
    /// <summary>What a column shows of an object: a text and what is done with the cell after it. The type is that of
    /// its values, which are written with the format.</summary>
    private sealed record Shown(string Header, string? Format, Type? Type, Func<T, CultureInfo, string>? Text, Action<TableCell, T>? Cell);

    private TableRow? _headerRow;
    private CultureInfo _culture;
    private int _objects; // the rows made from objects

    internal Table(CultureInfo culture) : base(ofObjects: true) => _culture = culture ?? throw new ArgumentNullException(nameof(culture));

    /// <summary>
    /// The culture that numbers and dates are written with, never that of the computer. A change holds for the rows
    /// added after it.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public CultureInfo Culture { get => _culture; set => _culture = value ?? throw new ArgumentNullException(nameof(value)); }

    /// <summary>
    /// The row with the headers of the columns: bold, shaded and repeated on every page, as
    /// <see cref="Table.AddHeaderRow"/> makes it. The first column with a header adds it, beneath the header rows there
    /// are, and so does reading this before: its look can be set first.
    /// </summary>
    [DebuggerBrowsable(DebuggerBrowsableState.Never)] // looking at the table in a debugger adds no row
    public TableRow HeaderRow => _headerRow ??= AddHeaderRow();

    /// <summary>
    /// Adds a column at the right with its header and the value it shows of each object, and returns it. A text is shown
    /// as it is, a number or a date as <paramref name="format"/> and <see cref="Culture"/> write it, and anything else as
    /// its <see cref="object.ToString"/> gives it. Null leaves the cell empty. A list and a task have no text to show, and
    /// are refused.
    /// </summary>
    /// <param name="header">The text in <see cref="HeaderRow"/>.</param>
    /// <param name="value">Gives the value of an object in this column.</param>
    /// <param name="format">How a number or a date is written, such as "N2" or "d MMM yyyy"; null for the usual way of
    /// the culture. Only for values that have formats, which a text does not; in a column of <see cref="object"/> it is used
    /// for the values that have.</param>
    /// <param name="width">The width in points, or null to share what the other columns leave.</param>
    /// <param name="alignment">How text in the column is aligned. Null puts a column whose <paramref name="value"/> gives a
    /// number at the right, and any other at the left.</param>
    /// <param name="cell">Called for each cell with the object, after the text is in it: for a color that depends on the
    /// object, or a second paragraph.</param>
    /// <exception cref="ArgumentNullException"><paramref name="header"/> or <paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> gives a list or a task, or there is a
    /// <paramref name="format"/> and it gives a type that has none, such as a text.</exception>
    /// <exception cref="InvalidOperationException">The table has a row made from an object: add the columns first.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0, above 2,147,483,647 or not a number.</exception>
    public TableColumn AddColumn<TValue>(string header, Func<T, TValue> value, string? format = null, double? width = null, TextAlignment? alignment = null, Action<TableCell, T>? cell = null)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(value);
        var type = Nullable.GetUnderlyingType(typeof(TValue)) ?? typeof(TValue);
        if (NotShown(type) is { } reason) throw new ArgumentException($"The function of the column \"{header}\" gives {reason}", nameof(value));
        if (!string.IsNullOrEmpty(format) && !typeof(IFormattable).IsAssignableFrom(type) && type != typeof(object) && !type.IsInterface)
            throw new ArgumentException($"The column \"{header}\" has the format \"{format}\", but its function gives the type {type.Name}, which has no formats. Leave the format out, or make the text in the function.", nameof(format));
        return Add(new(header, format, type, (item, culture) => Write(value(item), format, culture), cell), width,
            alignment ?? (IsNumber(type) ? TextAlignment.Right : TextAlignment.Left));
    }

    /// <summary>
    /// Adds a column at the right whose cells the program fills, with a picture, a link or text in two styles, and
    /// returns it.
    /// </summary>
    /// <param name="header">The text in <see cref="HeaderRow"/>.</param>
    /// <param name="cell">Called for each cell, which is empty, with the object.</param>
    /// <param name="width">The width in points, or null to share what the other columns leave.</param>
    /// <param name="alignment">How text in the column is aligned.</param>
    /// <exception cref="ArgumentNullException"><paramref name="header"/> or <paramref name="cell"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The table has a row made from an object: add the columns first.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0, above 2,147,483,647 or not a number.</exception>
    public TableColumn AddColumn(string header, Action<TableCell, T> cell, double? width = null, TextAlignment alignment = TextAlignment.Left)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(cell);
        return Add(new(header, null, null, null, cell), width, alignment);
    }

    private TableColumn Add(Shown shown, double? width, TextAlignment alignment)
    {
        if (_objects > 0)
            throw new InvalidOperationException($"The column \"{shown.Header}\" is added after {Count(_objects, "row")} made from objects, which would have no value in it. Add every column before the first object.");
        var column = AddColumn(width, alignment);
        column.Shows = shown;
        // A column added without a header has an empty cell in the header row.
        var headers = HeaderRow;
        while (headers.CellList.Count < ColumnList.Count - 1) headers.AddCell();
        headers.AddCell(shown.Header);
        return column;
    }

    private static string Write(object? value, string? format, CultureInfo culture) => value switch
    {
        null => "",
        string text => text,
        IFormattable number => number.ToString(format, culture),
        _ when NotShown(value.GetType()) is { } reason => throw new ArgumentException("The value is " + reason),
        _ => value.ToString() ?? "",
    };

    /// <summary>What a type is whose values would be shown as the name of the type, with what to do; null for any other.</summary>
    private static string? NotShown(Type type)
    {
        if (typeof(Task).IsAssignableFrom(type) || type == typeof(ValueTask) || type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>))
            return "a task, not what comes of it. Wait for the values before the table is made, and give those.";
        // A text is a list of characters, and is shown as it is.
        if (typeof(IEnumerable).IsAssignableFrom(type) && type != typeof(string) && !typeof(IFormattable).IsAssignableFrom(type))
            return "a list. Give one text, such as string.Join(\", \", list).";
        return null;
    }

    /// <summary>The type that stands for all that are written with the same formats: numbers, and dates and times.</summary>
    private static Type Kind(Type type) =>
        IsNumber(type) ? typeof(decimal)
        : type == typeof(DateOnly) || type == typeof(DateTimeOffset) || type == typeof(TimeOnly) || type == typeof(TimeSpan) ? typeof(DateTime)
        : type;

    private static bool IsNumber(Type type) =>
        type == typeof(int) || type == typeof(decimal) || type == typeof(double) || type == typeof(long) || type == typeof(float)
            || type == typeof(short) || type == typeof(byte) || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort) || type == typeof(sbyte)
            || type == typeof(nint) || type == typeof(nuint) || type == typeof(Half) || type == typeof(Int128) || type == typeof(UInt128) || type == typeof(BigInteger);

    /// <summary>
    /// Adds the row of one object, with a cell for each column, and returns it. A column added without a value
    /// (<see cref="Table.AddColumn"/>) has an empty cell. When this throws, the table is as it was before.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The value or the cell of a column could not be made. The message names the
    /// object, by its number among those of this table, and the column; <see cref="Exception.InnerException"/> is what was thrown.</exception>
    /// <exception cref="OperationCanceledException">The function of a column threw it: it comes through as it is.</exception>
    public TableRow AddRow(T item)
    {
        int number = _objects + 1;
        if (item is null) throw new ArgumentNullException(nameof(item), $"Object {number} of this table is null.");
        // It is added when it is whole.
        var row = new TableRow { Table = this };
        foreach (var column in ColumnList)
        {
            var shown = column.Shows as Shown;
            try
            {
                var cell = row.AddCell(shown?.Text?.Invoke(item, _culture) ?? "");
                shown?.Cell?.Invoke(cell, item);
            }
            catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
            {
                throw Failed($"Object {number} of this table", shown?.Header, e);
            }
        }
        RowList.Add(row);
        _objects = number;
        return row;
    }

    private static string Count(int number, string what) => $"{number} {what}{(number == 1 ? "" : "s")}";

    private static InvalidOperationException Failed(string where, string? header, Exception e) =>
        new($"{where}, column \"{header}\": {e.GetType().Name}: {e.Message}", e);

    /// <summary>
    /// Adds the row of each object of a sequence, which is read once, and returns how many there were. When this throws,
    /// also because the sequence does, the table is as it was before.
    /// </summary>
    /// <param name="items">The objects, in the order of the rows.</param>
    /// <param name="emptyText">What one row across the table says when there are no objects; null for no row.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or one of the objects is null.</exception>
    /// <exception cref="InvalidOperationException">The value or the cell of a column could not be made, as for
    /// <see cref="AddRow(T)"/>.</exception>
    /// <exception cref="OperationCanceledException">The sequence or the function of a column threw it.</exception>
    public int AddRows(IEnumerable<T> items, string? emptyText = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        int rows = RowList.Count, objects = _objects, count = 0;
        try
        {
            foreach (var item in items) { AddRow(item); count++; }
        }
        catch
        {
            RowList.RemoveRange(rows, RowList.Count - rows);
            _objects = objects;
            throw;
        }
        if (count == 0 && emptyText is not null) AddSpanningRow(emptyText);
        return count;
    }

    /// <summary>
    /// Adds a row with a name at the left and values in the last columns, such as a total, and returns it.
    /// <para>
    /// It also changes the row above, unless that is a header row: it sets <see cref="TableRow.KeepWithNext"/> on it, so
    /// that the new row never stands alone at the top of a page. The new row has no look of its own.
    /// </para>
    /// </summary>
    /// <param name="label">The name, such as "Total". It covers the columns that get no value, and stands at the left
    /// whatever the alignment of the first column is.</param>
    /// <param name="values">The values of the last columns, from left to right. A text is written as it is, and null leaves
    /// the cell empty. A column with a format writes a value of its own kind with it, a number in a column of numbers or a
    /// date or time in a column of those, and takes any other value, such as a count beneath dates, only as a text. So does a
    /// column of <see cref="object"/> with a format, as its kind is not known. A column without a format, or one whose cells
    /// the program fills, writes a value the usual way of <see cref="Culture"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="label"/> or <paramref name="values"/> is null.</exception>
    /// <exception cref="ArgumentException">There are as many values as columns, or more; a value is itself a list or a task; or
    /// a value is of another kind than its column, which has a format.</exception>
    /// <exception cref="InvalidOperationException">A value could not be written in the format of its column.</exception>
    public TableRow AddTotalRow(string label, params object?[] values)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(values);
        int first = Math.Max(ColumnList.Count, 1) - values.Length;
        if (first < 1)
            throw new ArgumentException($"The row \"{label}\" was given {Count(values.Length, "value")}. In a table of {Count(ColumnList.Count, "column")} it has room for its name and {Math.Max(ColumnList.Count - 1, 0)}.", nameof(values));
        var row = new TableRow { Table = this };
        row.AddCell(label, columnSpan: first).Alignment = TextAlignment.Left;
        for (int i = 0; i < values.Length; i++)
        {
            var shown = ColumnList[first + i].Shows as Shown;
            if (values[i] is { } value and not string)
            {
                // An array of decimal, say, is one argument.
                if (NotShown(value.GetType()) is { } reason)
                    throw new ArgumentException($"Value {i + 1} of the row \"{label}\" is {reason} The values of several columns are given one by one, or as one object[]: sums.Cast<object?>().ToArray().", nameof(values));
                if (!string.IsNullOrEmpty(shown?.Format) && Kind(shown.Type!) != Kind(value.GetType()))
                    throw new ArgumentException($"Value {i + 1} of the row \"{label}\" is of the type {value.GetType().Name}, and the column \"{shown.Header}\" has the format \"{shown.Format}\" for values of the type {shown.Type!.Name}. Give it as text, such as value.ToString(\"N0\", culture).", nameof(values));
            }
            try
            {
                row.AddCell(Write(values[i], shown?.Format, _culture));
            }
            catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
            {
                throw Failed($"The row \"{label}\"", shown?.Header, e);
            }
        }
        if (RowList.Count > HeaderRowCount) RowList[^1].KeepWithNext = true;
        RowList.Add(row);
        return row;
    }
}

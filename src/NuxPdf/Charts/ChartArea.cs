using NuxPdf.Layout;

namespace NuxPdf.Charts;

internal enum ChartKind { Bar, Line, Pie, Waterfall, Progress, Gantt, HeatMap }

/// <summary>One value of each object of a chart. NaN: the object has none.</summary>
internal sealed record ChartSeries(string? Name, double[] Values)
{
    /// <summary>The numbers as the program gave them, for their text, where a double does not say all of one; null where none is such a number.</summary>
    public object?[]? Given { get; init; }
    public object At(int i) => Given?[i] ?? Values[i];
}

/// <summary>One row of a Gantt chart.</summary>
internal sealed record ChartTask(DateTime? Start, DateTime? End, bool Milestone);

/// <summary>The grid of a heat map: its columns and rows, dates and numbers sorted, and a value for each cell. NaN: there is none.</summary>
/// <param name="Columns">The columns.</param>
/// <param name="Rows">The rows.</param>
/// <param name="Values">The values, by row and column.</param>
/// <param name="Objects">Which object of the program each is of.</param>
/// <param name="Given">The columns and rows that are numbers as they were first given: the lists have them as doubles.</param>
internal sealed record ChartCells(List<object?> Columns, List<object?> Rows, double[,] Values, int[,] Objects, Dictionary<double, object> Given);

/// <summary>What is the same in each part of a Gantt chart or a heat map that goes over several pages. It is worked out once, or each page would take as long as all the rows.</summary>
internal sealed class ChartRows
{
    /// <summary>The names of the rows, how wide they can be, and how high each row is.</summary>
    public string[] Names = [];
    /// <summary>The culture for the dates of all rows.</summary>
    public System.Globalization.CultureInfo? DateCulture;
    /// <summary>The same rows with names in English, for a description that is marked as that. Made once for all parts.</summary>
    public ChartRows? InEnglish;
    public double NameRoom;
    public double[] Heights = [];
    /// <summary>The height of what stands above and beneath the rows of each part.</summary>
    public double Around;

    /// <summary>Of a Gantt chart: whether its days are whole, where its dates begin and end, and today, where it is between them.</summary>
    public bool WholeDays;
    public DateTime From, To;
    public DateTime? Today;

    /// <summary>Of a heat map: the names of its columns, whether they are dates or numbers, of which some can be left out, its scale, and whether a cell is wide enough for each number.</summary>
    public (string Text, string Above)[] Columns = [];
    public bool Ordered, RowsOrdered, NumbersFit;
    public ChartScale Scale = null!;
}

/// <summary>The room a chart has, and what the text around it looks like.</summary>
/// <remarks>The height is infinite while only that or the description is asked for. Numbers and dates are written in the language, that of the document.</remarks>
internal sealed record ChartArea(double Width, double Height, PdfFontFamily Font, double FontSize, PdfColor TextColor, string? Language)
{
    /// <summary>The rows that are drawn, where a chart goes over several pages: the first and the last.</summary>
    public int FirstRow { get; init; }
    public int LastRow { get; init; } = int.MaxValue;
    /// <summary>How many rows a part has at the least, where there are so many.</summary>
    public int LeastRows { get; init; } = 3;
    /// <summary>Whether the text around it runs from right to left: the title begins at the right then. What is drawn stays as it is.</summary>
    public bool FromRight { get; init; }
    public bool IsPart => FirstRow > 0 || LastRow < int.MaxValue;
    /// <summary>Null where it is not worked out yet.</summary>
    public ChartRows? Rows { get; init; }
}

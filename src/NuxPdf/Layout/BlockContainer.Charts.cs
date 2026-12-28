namespace NuxPdf.Layout;

// The kinds of chart that no series can be added to (NUXPDF-233).
public partial class BlockContainer
{
    /// <summary>
    /// Adds a waterfall and returns it: how a value gets from a start to an end, step by step. Each bar begins where the one before it ends. Steps up and steps down have a
    /// color each and their sign, and totals stand on 0.
    /// </summary>
    /// <remarks>
    /// The values stand at the bars, which run to the right where a name or a value has no room at an upright one. A total whose value is not the sum of the steps before it is drawn as it was given,
    /// and is in <see cref="Document.Warnings"/> (<see cref="LayoutWarningKind.ChartIncomplete"/>).
    /// </remarks>
    /// <param name="title">The line above the chart, or null for none.</param>
    /// <param name="items">The objects of the program, one for each bar, in their order. They are read once, here.</param>
    /// <param name="label">The name of a bar: a text, a date or a number.</param>
    /// <param name="value">What a step adds, or takes away where it is below 0. Null is a step without a value, and for a total the sum so far.</param>
    /// <param name="total">Which objects are totals and not steps: <c>total: line => line.IsTotal</c>. Where it is left out, the first object is the start, all others are steps, and the
    /// end is added by itself (<see cref="Chart.TotalText"/>).</param>
    /// <param name="width">How wide the chart is in points, or null for all the room there is.</param>
    /// <param name="height">How high it is in points, or null for a height that suits (<see cref="Chart.Height"/>).</param>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var moves = new[] { (Name: "Opening balance", Amount: 48200m), (Name: "Sales", Amount: 31500m), (Name: "Rent", Amount: -6200m) };
    /// var doc = new Document();
    /// var section = doc.AddSection();
    /// section.AddWaterfallChart("Cash in March, in dollars", moves, m => m.Name, m => m.Amount);
    /// doc.Save("cash.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentNullException"><paramref name="items"/>, <paramref name="label"/> or <paramref name="value"/> is null. Nothing is added.</exception>
    /// <exception cref="ArgumentException">A value is not a number, or not a finite one. The message has the number of the object. Nothing is added.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is below 0 or not a number. Nothing is added.</exception>
    public Chart AddWaterfallChart<T>(string? title, IEnumerable<T> items, Func<T, object?> label, Func<T, object?> value, Func<T, bool>? total = null, double? width = null, double? height = null) =>
        Sized(() => Chart.Waterfall(title, items, label, value, total), width, height);

    /// <summary>
    /// Adds a Gantt chart and returns it: tasks as bars over dates, one beneath the other in their order, with their names at the left and the dates above. The dates are days, weeks, months or years, as there is room.
    /// </summary>
    /// <remarks>
    /// <para>A day without a time is whole: from 3 to 5 March are three days. Without an end a bar goes on to the edge and ends in a point, and without a start it begins in one.
    /// Dates of several time zones are on the clock of the first, unless all are at midnight. An end before its start is drawn from the earlier date to the later one, with a warning
    /// (<see cref="LayoutWarningKind.ChartIncomplete"/>).</para>
    /// <para>In the text of a section a chart that is higher than a page goes on over the next ones, with its dates above each part. In a table cell, and with a height, it does not.</para>
    /// </remarks>
    /// <param name="title">The line above the chart, or null for none.</param>
    /// <param name="items">The objects of the program, one for each task, in their order. They are read once, here.</param>
    /// <param name="label">The name of a task.</param>
    /// <param name="start">Its first day, or the time it starts at: a DateOnly, a DateTime or a DateTimeOffset. Null where that is not known.</param>
    /// <param name="end">Its last day, or the time it ends at. Null where that is not known.</param>
    /// <param name="milestone">Which objects are milestones: a mark at their end, or where that is null at their start, with the date beside it, and no bar.</param>
    /// <param name="width">How wide the chart is in points, or null for all the room there is.</param>
    /// <param name="height">How high it is in points, or null for a height that suits (<see cref="Chart.Height"/>).</param>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var tasks = new[]
    /// {
    ///     (Name: "Design", From: new DateOnly(2027, 1, 11), To: new DateOnly(2027, 2, 5)),
    ///     (Name: "Build", From: new DateOnly(2027, 2, 1), To: new DateOnly(2027, 4, 16)),
    /// };
    /// var doc = new Document();
    /// var section = doc.AddSection();
    /// section.AddGanttChart("Plan", tasks, t => t.Name, t => t.From, t => t.To);
    /// doc.Save("plan.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentNullException"><paramref name="items"/>, <paramref name="label"/>, <paramref name="start"/> or <paramref name="end"/> is null. Nothing is added.</exception>
    /// <exception cref="ArgumentException">A start or an end is not a date. The message has the number of the object. Nothing is added.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is below 0 or not a number. Nothing is added.</exception>
    public Chart AddGanttChart<T>(string? title, IEnumerable<T> items, Func<T, object?> label, Func<T, object?> start, Func<T, object?> end, Func<T, bool>? milestone = null, double? width = null, double? height = null) =>
        Sized(() => Chart.Gantt(title, items, label, start, end, milestone), width, height);

    /// <summary>
    /// Adds a heat map and returns it: a grid whose cells are the darker the higher their value is, for a pattern in many values, such as visitors by weekday and hour.
    /// </summary>
    /// <remarks>
    /// <para>Each cell has its number where all have room for theirs, and otherwise there is a legend. Values on both sides of 0 have two colors. Dates and numbers are sorted, and names
    /// keep the order of the objects. A cell without an object is empty, which is not 0.</para>
    /// <para><see cref="Chart.ValueRange"/> is the range of the colors here: a value beyond it has the last color. In the text of a section a chart that is higher than a page goes on over the
    /// next ones, with the names of its columns above each part. In a table cell, and with a height, it does not.</para>
    /// </remarks>
    /// <param name="title">The line above the chart, or null for none.</param>
    /// <param name="items">The objects of the program, one for each cell, in any order. They are read once, here.</param>
    /// <param name="column">The column of an object: a text, a date or a number.</param>
    /// <param name="row">Its row: a text, a date or a number.</param>
    /// <param name="value">Its value, a number, or null for an empty cell.</param>
    /// <param name="width">How wide the chart is in points, or null for all the room there is.</param>
    /// <param name="height">How high it is in points, or null for a height that suits (<see cref="Chart.Height"/>).</param>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var visits = new[] { (Day: "Monday", Hour: 9, Count: 12), (Day: "Monday", Hour: 10, Count: 31), (Day: "Tuesday", Hour: 9, Count: 8) };
    /// var doc = new Document();
    /// var section = doc.AddSection();
    /// section.AddHeatMap("Visitors by hour", visits, v => v.Hour, v => v.Day, v => v.Count);
    /// doc.Save("visitors.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentNullException"><paramref name="items"/>, <paramref name="column"/>, <paramref name="row"/> or <paramref name="value"/> is null. Nothing is added.</exception>
    /// <exception cref="ArgumentException">A value is not a number, or not a finite one, or two objects are for one cell. The message has the numbers of the objects. Nothing is added.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is below 0 or not a number. Nothing is added.</exception>
    public Chart AddHeatMap<T>(string? title, IEnumerable<T> items, Func<T, object?> column, Func<T, object?> row, Func<T, object?> value, double? width = null, double? height = null) =>
        Sized(() => Chart.HeatMap(title, items, column, row, value), width, height);

    /// <summary>
    /// Adds a progress bar and returns it: how much of a goal is reached, as a bar with the percent beside it, as high as a line of text. It is made for a table:
    /// <c>table.AddColumn("Reached", (cell, goal) => cell.AddProgressBar(goal.Now, goal.Target))</c>.
    /// </summary>
    /// <remarks>
    /// Above the goal the bar is full and ends in a point, and the percent says how much it is. Below 0 it is empty. Without a value or a goal it is empty and has a dash. 100% is written when the goal
    /// is reached and not before: 99.6% is ">99%". A percent that has no room is in <see cref="Document.Warnings"/> (<see cref="LayoutWarningKind.ChartIncomplete"/>).
    /// </remarks>
    /// <param name="value">How much is done, a number, or null where that is not known.</param>
    /// <param name="goal">How much is to be done, in the same unit: 1 for a share such as 0.72, and 100 for a percent such as 72. Null, 0 or less where there is no goal.</param>
    /// <param name="width">How wide it is in points, with its percent, or null for all the room there is.</param>
    /// <param name="height">How high it is in points, or null for the height of a line of text.</param>
    /// <exception cref="ArgumentException"><paramref name="value"/> or <paramref name="goal"/> is not a number, or not a finite one. Nothing is added.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is below 0, infinite or not a number. Nothing is added.</exception>
    public Chart AddProgressBar(object? value, object? goal, double? width = null, double? height = null) =>
        Sized(() => Chart.ProgressBar(value, goal), GivenNumber.Size(width, "The width of a progress bar", nameof(width)), height);

    private Chart Sized(Func<Chart> make, double? width, double? height)
    {
        (width, height) = (Chart.CheckWidth(width, nameof(width)), Chart.CheckHeight(height, nameof(height)));
        var chart = make();
        (chart.Width, chart.Height) = (width, height);
        return Add(chart);
    }
}

using System.Globalization;
using NuxPdf.Charts;

namespace NuxPdf.Layout;

// The kinds that nothing can be added to: waterfalls, progress bars, Gantt charts and heat maps (NUXPDF-233).
public abstract partial class Chart
{
    /// <summary>
    /// The name of the bar that a waterfall adds at its end where it was made without totals: "Total". Null for no such bar.
    /// It is English in every document: set it in one that is not in English. The other kinds of chart pass over it.
    /// </summary>
    public string? TotalText { get => _totalText; set => (_totalText, HasOwnTotalText) = (value, true); }
    private string? _totalText = OwnWords.English.Total;
    internal bool HasOwnTotalText { get; private set; }

    /// <summary>
    /// The day or the time at which a Gantt chart has a dashed line, with its date beneath it: <c>chart.Today = DateTime.Today</c>. Null, as it is unless it is set, for none,
    /// so that the same program makes the same file on each day. Outside the dates of the chart no line is drawn. The other kinds of chart pass over it.
    /// </summary>
    public DateTime? Today { get; set; }

    /// <summary>Makes a waterfall that is in no document yet, for <see cref="PdfGraphics.DrawChart"/>.</summary>
    /// <param name="title">The line above the chart, or null for none.</param>
    /// <param name="items">The objects, one for each bar. They are read once, here.</param>
    /// <param name="label">The name of a bar: a text, a date or a number.</param>
    /// <param name="value">What a step adds, or takes away where it is below 0, or null for a step without a value.</param>
    /// <param name="total">Which objects are totals and not steps. Where it is left out, the first object is the start, and the end is added (<see cref="TotalText"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/>, <paramref name="label"/> or <paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">A value is not a number, or not a finite one. The message has the number of the object.</exception>
    public static Chart Waterfall<T>(string? title, IEnumerable<T> items, Func<T, object?> label, Func<T, object?> value, Func<T, bool>? total = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(value);
        T[] all = [.. items];
        return new OwnChart(new Chart<T>(ChartKind.Waterfall, title, all, label, value)) { Totals = total is null ? null : Array.ConvertAll(all, item => total(item)) };
    }

    /// <summary>Makes a progress bar that is in no document yet, for <see cref="PdfGraphics.DrawChart"/>.</summary>
    /// <param name="value">How much is done, a number, or null where that is not known.</param>
    /// <param name="goal">How much is to be done, in the same unit: 1 for a share such as 0.72, and 100 for a percent such as 72. Null, 0 or less where there is no goal.</param>
    /// <exception cref="ArgumentException"><paramref name="value"/> or <paramref name="goal"/> is not a number, or not a finite one.</exception>
    public static Chart ProgressBar(object? value, object? goal)
    {
        double[] numbers = [Read(value, "value", nameof(value)), Read(goal, "goal", nameof(goal))];
        return new OwnChart(ChartKind.Progress, null, new(null, numbers) { Given = [value, goal] });

        static double Read(object? given, string what, string parameter)
        {
            if (given is null) return double.NaN;
            double number = ChartLabels.Number(given) ?? throw new ArgumentException($"The {what} of a progress bar is of the type {given.GetType().Name}. Give a number, or null where there is none.", parameter);
            return double.IsFinite(number) ? number : throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"The {what} of a progress bar is {number}. Give a finite number, or null where there is none."), parameter);
        }
    }

    /// <summary>Makes a Gantt chart that is in no document yet, for <see cref="PdfGraphics.DrawChart"/>.</summary>
    /// <param name="title">The line above the chart, or null for none.</param>
    /// <param name="items">The objects, one for each task. They are read once, here.</param>
    /// <param name="label">The name of a task.</param>
    /// <param name="start">Its first day, or the time it starts at: a DateOnly, a DateTime or a DateTimeOffset. Null where that is not known.</param>
    /// <param name="end">Its last day, or the time it ends at. Null where that is not known.</param>
    /// <param name="milestone">Which objects are milestones: a mark at their date, and no bar.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/>, <paramref name="label"/>, <paramref name="start"/> or <paramref name="end"/> is null.</exception>
    /// <exception cref="ArgumentException">A start or an end is not a date. The message has the number of the object.</exception>
    public static Chart Gantt<T>(string? title, IEnumerable<T> items, Func<T, object?> label, Func<T, object?> start, Func<T, object?> end, Func<T, bool>? milestone = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(end);
        T[] all = [.. items];
        var chart = new Chart<T>(ChartKind.Gantt, title, all, label, null);
        // The starts and then the ends: all of them are on one clock.
        List<object?> dates = [.. all.Select((item, i) => Read(start(item), i, nameof(start))), .. all.Select((item, i) => Read(end(item), i, nameof(end)))];
        dates = ChartLabels.OnOneClock(dates);
        return new OwnChart(chart) { Clock = FirstDate(dates), Tasks = [.. all.Select((item, i) => new ChartTask(ChartLabels.Date(dates[i]), ChartLabels.Date(dates[all.Length + i]), milestone?.Invoke(item) == true))] };

        static object? Read(object? given, int i, string what) => given is null || ChartLabels.Date(given) != null ? given
            : throw new ArgumentException($"The {what} of object {i + 1} of this chart is of the type {given.GetType().Name}. Give a DateOnly, a DateTime or a DateTimeOffset, or null where it is not known.", what);
    }

    /// <summary>Makes a heat map that is in no document yet, for <see cref="PdfGraphics.DrawChart"/>.</summary>
    /// <param name="title">The line above the chart, or null for none.</param>
    /// <param name="items">The objects, one for each cell, in any order. They are read once, here.</param>
    /// <param name="column">The column of an object: a text, a date or a number.</param>
    /// <param name="row">Its row: a text, a date or a number.</param>
    /// <param name="value">Its value, a number, or null for an empty cell.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/>, <paramref name="column"/>, <paramref name="row"/> or <paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">A value is not a number, or not a finite one, or two objects are for one cell. The message has the numbers of the objects.</exception>
    public static Chart HeatMap<T>(string? title, IEnumerable<T> items, Func<T, object?> column, Func<T, object?> row, Func<T, object?> value)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(value);
        T[] all = [.. items];
        var chart = new Chart<T>(ChartKind.HeatMap, title, all, column, value);
        return OfCells(chart, [.. all.Select(row)]);
    }

    private static object? FirstDate(List<object?> labels) => labels.Find(l => ChartLabels.Date(l) != null);

    /// <summary>The grid of a chart that has the columns and the values of its objects, with the rows of these.</summary>
    private static OwnChart OfCells(Chart chart, List<object?> rowLabels)
    {
        var values = chart.Series[0].Values;
        var ((columns, ofColumn), (rows, ofRow)) = (Keys(chart.Labels), Keys(rowLabels));
        var (cells, objects, seen) = (new double[rows.Count, columns.Count], new int[rows.Count, columns.Count], new Dictionary<(int, int), int>());
        var numbers = new Dictionary<double, object>();
        foreach (object? key in chart.Labels.Concat(rowLabels)) if (ChartLabels.Number(key) is { } number && double.IsFinite(number)) numbers.TryAdd(number, key!);
        for (int r = 0; r < rows.Count; r++) for (int c = 0; c < columns.Count; c++) cells[r, c] = double.NaN;
        for (int i = 0; i < values.Length; i++)
        {
            if (!seen.TryAdd((ofRow[i], ofColumn[i]), i))
                throw new ArgumentException($"The objects {seen[(ofRow[i], ofColumn[i])] + 1} and {i + 1} are both for the cell in column \"{ChartLabels.Text(columns[ofColumn[i]], null, CultureInfo.InvariantCulture)}\" and row \"{ChartLabels.Text(rows[ofRow[i]], null, CultureInfo.InvariantCulture)}\". Give one object for each cell: add them up or take their average before.", "items");
            (cells[ofRow[i], ofColumn[i]], objects[ofRow[i], ofColumn[i]]) = (values[i], i);
        }
        return new OwnChart(chart) { Clock = FirstDate(chart.Labels) ?? FirstDate(rowLabels), Cells = new(columns, rows, cells, objects, numbers) };

        // The columns or rows there are, and which of them each object is in. Dates and numbers are sorted, names keep the order of the objects.
        static (List<object?> Keys, int[] Of) Keys(List<object?> given)
        {
            // The same day as a DateOnly and as a DateTime is one, and so are 1 and 1.0.
            given = ChartLabels.OnOneClock(given).ConvertAll(k => ChartLabels.Date(k) is { } date ? date : ChartLabels.Number(k) is { } number && Math.Abs(number) < 1e15 ? number : k);
            var keys = given.Distinct().ToList();
            if (keys.TrueForAll(k => k is DateTime)) keys = [.. keys.OrderBy(k => (DateTime)k!)];
            else if (keys.TrueForAll(k => ChartLabels.Number(k) != null)) keys = [.. keys.OrderBy(k => ChartLabels.Number(k))];
            int none = keys.IndexOf(null);
            var places = keys.Select((key, i) => (key, i)).Where(one => one.key != null).ToDictionary(one => one.key!, one => one.i);
            return (keys, [.. given.Select(k => k is null ? none : places[k])]);
        }
    }

    internal bool[]? Totals { get; init; }
    internal List<ChartTask>? Tasks { get; init; }
    internal ChartCells? Cells { get; init; }
    /// <summary>The first date as it was given, with its zone: the tasks and cells have none.</summary>
    internal object? Clock { get; init; }

    /// <summary>Whether the chart writes a number or a date that languages write differently: a date, a sum of money, a number of 1,000 or more or one that is not whole.</summary>
    internal bool HasNumbersOrDatesToWrite
    {
        get
        {
            static bool Differs(double value) => double.IsFinite(value) && (Math.Abs(value) >= 1000 || value != Math.Floor(value));
            return Tasks is { Count: > 0 } || Format?.TrimStart() is ['C' or 'c', ..] || Labels.Exists(label => ChartLabels.Date(label) is not null)
                || Cells is { } cells && (cells.Values.Cast<double>().Any(Differs) || cells.Columns.Concat(cells.Rows).Any(label => ChartLabels.Date(label) is not null))
                || Series.Concat(Lines).Any(series => series.Values.Any(Differs)) || Targets.Exists(target => Differs(target.Value));
        }
    }

    /// <summary>The same area with what each part of the chart needs to know of all its rows.</summary>
    internal ChartArea WithRows(ChartArea area) => Kind is ChartKind.Gantt or ChartKind.HeatMap ? new ChartPainter(this, area, null).WithRows() : area;
    /// <summary>The area of a chart that goes on over the next pages where each has so much room, or null for one that does not: that was given a height, or is no higher than that.</summary>
    internal ChartArea? GoesOver(ChartArea area, double room, double above) => Height is null && area.Rows != null ? new ChartPainter(this, area, null).GoesOver(room, above) : null;
    internal (int Rows, double Height)? PartIn(ChartArea area, double available) => new ChartPainter(this, area, null).PartIn(available);
    internal double LeastPart(ChartArea area) => new ChartPainter(this, area, null).LeastPart();

    /// <summary>A chart of a kind to which nothing can be added, so it is no <see cref="Chart{T}"/>.</summary>
    private sealed class OwnChart : Chart
    {
        public OwnChart(ChartKind kind, string? title, ChartSeries values) : base(kind, title) => Series.Add(values);
        // Of a Gantt chart the dates, and never its names. Of a heat map the dates, or where it has none the numbers, which can all be whole.
        internal override object? FormattedLabel => Tasks != null ? new DateTime(2027, 1, 1) : Cells is not { } cells ? base.FormattedLabel : _formatted ??= Formatted([.. cells.Columns, .. cells.Rows]);
        private object? _formatted;
        private static object? Formatted(List<object?> keys)
        {
            if (keys.Exists(k => ChartLabels.Date(k) != null)) return new DateTime(2027, 1, 1);
            var numbers = keys.Select(ChartLabels.Number).Where(n => n != null).ToList();
            return numbers.Count == 0 ? null : numbers.TrueForAll(n => n == Math.Floor(n!.Value)) ? 1 : (object)1.5;
        }
        public OwnChart(Chart read) : base(read.Kind, read.Title)
        {
            Labels.AddRange(read.Labels);
            Series.AddRange(read.Series);
        }
    }
}

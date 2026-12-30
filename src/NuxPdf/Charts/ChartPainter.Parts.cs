namespace NuxPdf.Charts;

// Gantt charts and heat maps have a row for each task or name. One that is higher than a page goes on over the next ones, row by row, with its dates or the names of its columns above each part (NUXPDF-233).
internal sealed partial class ChartPainter
{
    /// <summary>What a chart with rows has as its dates: the days of its tasks, or the names of its columns and rows.</summary>
    private List<object?> RowDates() => _chart.Tasks is { } tasks ? [.. tasks.SelectMany(t => new object?[] { t.Start, t.End }), _chart.Today] : [.. _chart.Cells!.Columns, .. _chart.Cells.Rows];

    /// <summary>A date in a format, with the zone that the dates were given in. The end of an axis can be beyond the calendar: it is then written as the last day there is.</summary>
    private string Written(DateTime d, string format) => ChartLabels.AsGiven(InCalendar(d), _chart.Clock).ToString(format, _dateCulture);
    private DateTime InCalendar(DateTime d)
    {
        var calendar = _dateCulture.DateTimeFormat.Calendar;
        return d < calendar.MinSupportedDateTime ? calendar.MinSupportedDateTime : d > calendar.MaxSupportedDateTime ? calendar.MaxSupportedDateTime : d;
    }

    private bool InRows => _chart.Kind is ChartKind.Gantt or ChartKind.HeatMap;
    private int First => _area.FirstRow;
    private int Last => Math.Min(_area.LastRow, Plan.Names.Length - 1);
    private ChartRows Plan => _rows ??= _inEnglish && _area.Rows is { } drawn ? drawn.InEnglish ??= MadeRows() : _area.Rows ?? MadeRows();
    private ChartRows MadeRows() => _chart.Kind == ChartKind.Gantt ? GanttRows() : HeatRows();
    private ChartRows? _rows;

    private double PartHeight { get { double height = Plan.Around; for (int i = First; i <= Last; i++) height += Plan.Heights[i]; return height; } }

    /// <summary>The area with what is the same in each part, or as it is for a chart that has no rows.</summary>
    public ChartArea WithRows() => !InRows || OwnEmpty || Bare(double.PositiveInfinity) ? _area : _area with { Rows = Plan };

    /// <summary>
    /// The area of a chart that goes over several pages, or null where a page has no room for the title and one row, or it is not higher than a page: than what is kept above it
    /// leaves of one, where it would have to be made lower by more than a tenth for that. Three rows are together at the least, or as many as have room: beneath what is kept above
    /// the chart, or else on a page of their own.
    /// </summary>
    public ChartArea? GoesOver(double room, double above)
    {
        if (_area.Rows is null || OwnHeight() <= (above > 0 ? Math.Min(room, (room - above) / 0.9) : room) + 0.01) return null;
        double around = Title(false) + Plan.Around, row = Plan.Heights.Max();
        foreach (double has in new[] { room - above, room })
            for (int rows = _area.LeastRows; rows > 0; rows--) if (around + rows * row <= has) return _area with { LeastRows = rows };
        return null;
    }

    /// <summary>How many rows fit in so much height, with what stands above and beneath them, and the height of that part. One row or more; null where no row is left for another part.</summary>
    public (int Rows, double Height)? PartIn(double available)
    {
        double height = (First == 0 ? Title(false) : 0) + Plan.Around;
        int all = Last - First + 1, rows = 0;
        while (rows < all && (rows == 0 || height + Plan.Heights[First + rows] <= available + 0.01)) height += Plan.Heights[First + rows++];
        // Not one or two rows alone on the last page either.
        if (all > rows && all - rows < 3 && rows >= 6)
            for (int end = all - 3; rows > end;) height -= Plan.Heights[First + --rows];
        return rows == all ? null : (rows, height);
    }

    /// <summary>The height of the least part that a page can begin with.</summary>
    public double LeastPart()
    {
        double height = (First == 0 ? Title(false) : 0) + Plan.Around;
        for (int i = First; i <= Math.Min(Last, First + _area.LeastRows - 1); i++) height += Plan.Heights[i];
        return height;
    }

    /// <summary>The names of the first and the last row of the part.</summary>
    public string PartNames => First == Last ? Plan.Names[First] : $"{Plan.Names[First]} \u2013 {Plan.Names[Last]}";

    /// <summary>The texts of rows or columns, and whether they are dates or numbers, which are sorted. The format is for the dates, or for the numbers of a chart that has no dates beside the values.</summary>
    private (string Text, string Above)[] KeyNames(List<object?> keys, string? format, out bool ordered)
    {
        bool dates = keys.Count > 0 && keys.TrueForAll(k => ChartLabels.Date(k) != null);
        ordered = dates || keys.TrueForAll(k => ChartLabels.Number(k) != null);
        if (dates && format is null)
        {
            var all = keys.ConvertAll(k => ChartLabels.Date(k)!.Value);
            char unit = ChartLabels.Unit(all);
            bool years = Years(all);
            return [.. all.Select(d => ChartLabels.Of(d, unit, years, _dateCulture))];
        }
        var given = _chart.FormattedLabel;
        return [.. keys.Select(k => (Text(k), ""))];

        string Text(object? key)
        {
            if (format != null && ChartLabels.Date(key) is { } date && given is DateTime) return Written(date, format);
            // Whole numbers can have a format that is for these alone, such as "D2".
            if (format != null && ChartLabels.Number(key) is { } n && given is int or double) return given is int ? ChartLabels.Whole(n).ToString(format, _culture) : ChartNumbers.Given(_chart.Cells?.Given.GetValueOrDefault(n) ?? key!, format, _culture);
            return ChartLabels.Text(key, null, _dateCulture);
        }
    }

    private const string MoreHeight = "Give it more height, or add it to a section without a height: there it goes on over the next pages";
}

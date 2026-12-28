using NuxPdf.Layout;

namespace NuxPdf.Charts;

// Lines, and the axes of dates and numbers beneath them.
internal sealed partial class ChartPainter
{
    private bool Marked => _marked ??= _count <= 40 && W / Math.Max(1, _count) >= 9;
    private bool? _marked;
    private static double[]? Dashes(int i) => (i % 6) switch { 0 => null, 1 => [5, 2], 2 => [1.5, 1.5], 3 => [8, 2, 1.5, 2], 4 => [3, 1], _ => [10, 3] };
    // With markers the lines need no dashes: the shape of the marker says which it is.
    private PdfPen LinePen(int i) => new(Color(i), 1.6) { DashPattern = Marked ? null : Dashes(i) };

    private void Marker(int i, double x, double y)
    {
        var (g, white, c, r) = (_g!, new PdfPen(PdfColor.White, 0.75), Color(i), 2.9);
        switch (i % 6)
        {
            case 0: g.DrawEllipse(white, c, x - r, y - r, 2 * r, 2 * r); break;
            case 1: g.DrawRectangle(white, c, x - r * 0.9, y - r * 0.9, r * 1.8, r * 1.8); break;
            case 2: g.DrawPolygon(white, c, (x, y - r * 1.25), (x + r * 1.2, y + r * 0.9), (x - r * 1.2, y + r * 0.9)); break;
            case 3: g.DrawPolygon(white, c, (x, y - r * 1.35), (x + r * 1.35, y), (x, y + r * 1.35), (x - r * 1.35, y)); break;
            case 4: g.DrawPolygon(white, c, (x, y + r * 1.25), (x + r * 1.2, y - r * 0.9), (x - r * 1.2, y - r * 0.9)); break;
            default: g.DrawEllipse(new PdfPen(c, 1.2), PdfColor.White, x - r * 0.85, y - r * 0.85, r * 1.7, r * 1.7); break;
        }
    }

    private void Lines(double left, double plot, double band, bool proportional, Func<double, double> Y, double bottom, bool bare, bool above)
    {
        var g = _g!;
        var at = new double[_count];
        // The half of a marker at each end, so that none is cut off or stands on the numbers.
        double inset = Math.Min(bare ? 2 : 5, plot / 2), from = left + inset, wide = plot - 2 * inset;
        if (!proportional) for (int i = 0; i < _count; i++) at[i] = Math.Clamp(left + band * (i + 0.5), from, from + wide);
        else if (AllDates)
        {
            var dates = _labels.ConvertAll(l => ChartLabels.Date(l)!.Value);
            DateTime first = dates.Min(), last = dates.Max();
            double range = (last - first).TotalDays;
            double X(DateTime d) => range == 0 ? from + wide / 2 : from + (d - first).TotalDays / range * wide;
            for (int i = 0; i < _count; i++) at[i] = X(dates[i]);
            if (!bare) DateAxis(dates, first, last, X, left, bottom);
        }
        else
        {
            var numbers = _labels.ConvertAll(l => ChartLabels.Number(l)!.Value);
            double first = numbers.Min(), last = numbers.Max();
            double X(double n) => first == last ? from + wide / 2 : from + (n / 2 - first / 2) / (last / 2 - first / 2) * wide;
            for (int i = 0; i < _count; i++) at[i] = X(numbers[i]);
            if (!bare) NumberAxis(numbers, first, last, X, left, bottom);
        }
        // Those of one date or number stay in the order given.
        int[] order = [.. Enumerable.Range(0, _count).OrderBy(i => at[i])];
        Areas(at, order, left, Y);
        TargetsAcross(left, Y, _chart.Filled);
        if (!Layered) Through(_series, 0, at, order, Y, bare);
    }

    /// <summary>Lines through the values, with the color and the marker of each from the given one on. Over bars they have a white edge.</summary>
    private void Through(List<ChartSeries> series, int first, double[] at, int[] order, Func<double, double> Y, bool bare)
    {
        var g = _g!;
        // A pointed corner would show a value that is higher than it is.
        g.Save();
        g.RoundCorners();
        for (int s = 0; s < series.Count; s++)
        {
            var values = series[s].Values;
            var points = Points(order, at, values);
            if (points.Count == 0) continue;
            var alone = new List<int>();
            if (first > 0) g.DrawPath(new PdfPen(PdfColor.White, 3), null, Line);
            g.DrawPath(LinePen(first + s), null, Line);
            void Line(PdfPathBuilder path)
            {
                for (int k = 0; k < points.Count; k++)
                {
                    int i = points[k];
                    if (i == Gap) continue;
                    bool begins = k == 0 || points[k - 1] == Gap, ends = k + 1 == points.Count || points[k + 1] == Gap;
                    if (begins) path.MoveTo(at[i], Y(values[i])); else path.LineTo(at[i], Y(values[i]));
                    // A path of no length: a value between two gaps has no line, and an empty path is none.
                    if (begins && ends) { alone.Add(i); path.LineTo(at[i], Y(values[i])); }
                }
            }
            if (Marked && !bare) for (int i = 0; i < _count; i++) { if (!double.IsNaN(values[i])) Marker(first + s, at[i], Y(values[i])); }
            else foreach (int i in alone) g.DrawEllipse(null, Color(first + s), at[i] - 1.6, Y(values[i]) - 1.6, 3.2, 3.2);
        }
        g.Restore();
    }

    private const int Gap = -1;

    /// <summary>
    /// The points of a line from left to right, with <see cref="Gap"/> between two that are not joined. Of a line with many more points than
    /// the paper can show, those of each half point of width are the first, the lowest, the highest and the last: it looks the same.
    /// </summary>
    private List<int> Points(int[] order, double[] at, double[] values)
    {
        var points = new List<int>();
        bool thin = order.Length > 8 * W, gap = false;
        double column = double.NaN, parted = double.NaN;
        int first = Gap, low = 0, high = 0, last = 0; // places in the order
        void Close()
        {
            if (first == Gap) return;
            Span<int> kept = [first, Math.Min(low, high), Math.Max(low, high), last];
            for (int k = 0; k < kept.Length; k++) if (k == 0 || kept[k] != kept[k - 1]) points.Add(order[kept[k]]);
        }
        for (int k = 0; k < order.Length; k++)
        {
            double value = values[order[k]];
            if (double.IsNaN(value)) { gap = true; continue; }
            double here = Math.Floor(at[order[k]] * 2);
            // A gap within a column is one too, but no more than one: it is as wide as the line at the most.
            bool parts = gap && first != Gap && column != parted;
            if (thin && first != Gap && here == column && !parts)
            {
                if (value < values[order[low]]) low = k;
                if (value > values[order[high]]) high = k;
                last = k;
            }
            else
            {
                Close();
                if (gap && first != Gap) points.Add(Gap);
                if (parts && here == column) parted = column;
                (first, low, high, last, column) = (k, k, k, k, here);
            }
            gap = false;
        }
        Close();
        return points;
    }

    /// <summary>Puts texts beneath an axis if none touches the next. A text at an end is moved in, so that it does not leave the chart.</summary>
    private bool TryPut(List<(double X, string Text, string Above)> ticks, double left, double bottom, bool draw)
    {
        double end = double.NegativeInfinity;
        string last = "";
        foreach (var (at, text, above) in ticks)
        {
            bool shown = above != last && above != "";
            double wide = Math.Max(Wide(text), shown ? Wide(above) : 0), x = Math.Clamp(at, Math.Min(left + wide / 2, W - wide / 2), W - wide / 2);
            if (x - wide / 2 < end + 8) return false;
            end = x + wide / 2;
            if (draw)
            {
                _g!.DrawLine(new PdfPen(Axis, 0.5), at, bottom, at, bottom + 3);
                Put(text, x, bottom + 4 + _line / 2, Muted, 0.5);
                if (shown) Put(above, x, bottom + 4 + _line * 1.5, Muted, 0.5);
            }
            last = above;
        }
        return true;
    }

    private void DateAxis(List<DateTime> dates, DateTime first, DateTime last, Func<DateTime, double> X, double left, double bottom)
    {
        char unit = ChartLabels.Unit(dates);
        bool years = Years(dates);
        (string, string) Texts(DateTime d, char by) => _chart.LabelFormat is { } format ? (ChartLabels.AsGiven(d, _labels[0]).ToString(format, _dateCulture), "") : ChartLabels.Of(d, by, years, _dateCulture);
        // The dates themselves where they are few, or else the smallest step whose texts have room.
        List<(double, string, string)> Ticks(IEnumerable<DateTime> all, char by) => [.. all.Select(d => (X(d), Texts(d, by).Item1, Texts(d, by).Item2))];
        var own = dates.Distinct().Order().ToList();
        if (own.Count <= 40 && Ticks(own, unit) is var few && TryPut(few, left, bottom, false)) { TryPut(few, left, bottom, true); return; }
        foreach (var step in ChartLabels.Steps)
        {
            if (step.Unit == 's' && unit != 's' || step.Unit == 't' && unit is not ('t' or 's')) continue;
            if (ChartLabels.Dates(first, last, step, 40) is not { Count: > 1 } all) continue;
            var ticks = Ticks(all, step.Unit);
            if (!TryPut(ticks, left, bottom, false)) continue;
            TryPut(ticks, left, bottom, true);
            return;
        }
        // Two ends that have no room beside each other: the first alone.
        var ends = Ticks([first, last], unit);
        if (!TryPut(ends, left, bottom, false)) ends.RemoveAt(1);
        TryPut(ends, left, bottom, true);
    }

    private void NumberAxis(List<double> numbers, double first, double last, Func<double, double> X, double left, double bottom)
    {
        bool whole = numbers.TrueForAll(n => n == Math.Floor(n));
        // Whole numbers below ten thousand are written without a separator: they are often years.
        string? format = _chart.LabelFormat ?? (whole && Math.Max(Math.Abs(first), Math.Abs(last)) < 10_000 ? "0" : null);
        // "D" and "X" are for whole numbers alone, and the axis is made of others.
        string? forWhole = format != null && !Chart.Fits(format, 1.5) ? format : null;
        if (forWhole != null) (format, whole) = (null, true);
        for (int most = 10; most > 0; most--)
        {
            var scale = ChartScale.For(first, last, null, most, whole, format, _culture);
            var ticks = new List<(double, string, string)>();
            for (int i = 0; i < scale.Ticks.Length; i++)
            {
                double n = scale.Ticks[i] * Math.Pow(10, scale.Power);
                if (n >= first && n <= last) ticks.Add((X(n), forWhole != null ? ChartLabels.Whole(n).ToString(forWhole, _culture) : scale.Texts[i] + (scale.Power == 0 ? "" : "E" + scale.Power), ""));
            }
            if (ticks.Count == 0 || !TryPut(ticks, left, bottom, false)) continue;
            TryPut(ticks, left, bottom, true);
            return;
        }
    }
}

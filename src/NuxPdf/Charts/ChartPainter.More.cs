namespace NuxPdf.Charts;

/// <summary>A value that a chart shows as a straight line, with its name.</summary>
internal sealed record ChartTarget(string Name, double Value);

// Lines over bars, targets and filled areas (NUXPDF-232).
internal sealed partial class ChartPainter
{
    private List<ChartSeries> Over => _chart.Lines;
    private List<ChartTarget> Targets => _chart.Targets;
    /// <summary>Whether something is drawn over the bars: their values, which stand at their ends, would be in its way, and the axis is shown.</summary>
    private bool Overdrawn => Over.Count > 0 || Targets.Count > 0;

    // ---- the legend ---------------------------------------------------------------------------------------------------

    /// <summary>What the legend names, in its order, each with the number of its color; a target has none.</summary>
    private List<(string Name, int Color, ChartTarget? Target)> Keys()
    {
        var keys = new List<(string, int, ChartTarget?)>();
        // The values given where the chart is made have no name: the title says what they are.
        for (int i = 0; i < _series.Count; i++) if (_series[i].Name is { } name) keys.Add((name, i, null));
        for (int i = 0; i < Over.Count; i++) keys.Add((Over[i].Name!, _series.Count + i, null));
        foreach (var target in Targets) keys.Add(($"{target.Name}: {Said(TargetNumber(target))}", Targets.IndexOf(target), target));
        return keys;
    }

    private void Key((string Name, int Color, ChartTarget? Target) key, double x, double middle)
    {
        if (key.Target != null) { TargetLine(x, middle, x + 16, middle, key.Color, false); return; }
        bool line = _chart.Kind == ChartKind.Line || key.Color >= _series.Count;
        if (!line || Layered) { _g!.DrawRectangle(null, Color(key.Color), x + 4, middle - 4, 8, 8); return; }
        if (_chart.Filled && _chart.Kind == ChartKind.Line) _g!.DrawRectangle(null, Light(Color(key.Color)), x, middle, 16, 4);
        _g!.DrawLine(LinePen(key.Color), x, middle, x + 16, middle);
        if (Marked) Marker(key.Color, x + 8, middle);
    }

    // ---- targets ------------------------------------------------------------------------------------------------------

    /// <summary>A dashed line in the color of the text, as no series has it. Over a bar or an area it has a white edge.</summary>
    private void TargetLine(double x1, double y1, double x2, double y2, int i, bool over)
    {
        if (over) _g!.DrawLine(new PdfPen(PdfColor.White, 2.6), x1, y1, x2, y2);
        _g!.DrawLine(new PdfPen(_area.TextColor, 1.2) { DashPattern = (i % 3) switch { 0 => [6, 3], 1 => [2, 2], _ => [9, 3, 2, 3] } }, x1, y1, x2, y2);
    }

    private void TargetsAcross(double left, Func<double, double> Y, bool over)
    {
        for (int i = 0; i < Targets.Count; i++) TargetLine(left, Y(Targets[i].Value), W, Y(Targets[i].Value), i, over);
    }

    // ---- lines over bars ----------------------------------------------------------------------------------------------

    /// <summary>The lines over the bars, through the middle of each bar or group of bars.</summary>
    private void LinesOver(Func<int, double> middle, Func<double, double> Y, bool bare)
    {
        if (Over.Count == 0) return;
        // Of very many bars the last one ends at the edge, and a dot on it would be cut off.
        double[] at = [.. Enumerable.Range(0, _count).Select(i => Math.Clamp(middle(i), 0, Math.Max(0, W - 1.6)))];
        Through(Over, _series.Count, at, [.. Enumerable.Range(0, _count)], Y, bare);
    }

    /// <summary>Whether a line or a target goes through the room of the value inside a bar, which is then left out.</summary>
    private bool Crossed(int i, double y, double half, Func<int, double> middle, Func<double, double> Y)
    {
        double x = middle(i), high = _line / 2 + 1.5;
        if (Targets.Exists(t => Math.Abs(Y(t.Value) - y) < high)) return true;
        foreach (var line in Over)
        {
            double here = Y(line.Values[i]);
            if (double.IsNaN(line.Values[i])) continue; // a line does not reach a gap
            if (Math.Abs(here - y) < high + 2) return true;
            foreach (int beside in new[] { i - 1, i + 1 })
            {
                if (beside < 0 || beside >= _count || double.IsNaN(line.Values[beside])) continue;
                double there = here + (Y(line.Values[beside]) - here) * Math.Min(1, half / Math.Abs(middle(beside) - x));
                if (Math.Min(here, there) < y + high && Math.Max(here, there) > y - high) return true;
            }
        }
        return false;
    }

    // ---- bars that nobody sees ----------------------------------------------------------------------------------------

    /// <summary>
    /// Says which series has bars that are all too small to be seen, because the axis has to reach the much larger values of another series, a line or a target.
    /// One small bar beside large ones is what a chart is there to show. Not asked where the values stand on the bars, and what a range of the values does is meant.
    /// </summary>
    /// <param name="room">The points that the bars have from the lowest value to the highest.</param>
    private void NoteHidden(double room)
    {
        // Less than this is hardly more than the line of 0. In a very low chart that is so of bars that are not small beside the others.
        const double seen = 2, leastRoom = 100;
        var (low, high, _) = _ends ??= Ends();
        // Halves, as the difference of very large values would be infinite.
        double extent = Math.Max(high, 0) / 2 - Math.Min(low, 0) / 2;
        bool Hidden(double size) => size / 2 / extent * Math.Max(room, leastRoom) < seen;
        var bars = _series.ConvertAll(s => (s.Name, Sizes: s.Values.Where(v => !double.IsNaN(v) && v != 0).Select(Math.Abs).ToList())).FindAll(s => s.Sizes.Count > 0);
        var hidden = bars.FindAll(s => Hidden(s.Sizes.Max()));
        if (hidden.Count < bars.Count) hidden.RemoveAll(s => s.Sizes.Count == 1);
        if (hidden.Count == 0) return;
        var largest = bars.Select(s => (s.Name, Size: s.Sizes.Max()))
            .Concat(Over.Select(line => (line.Name, Size: line.Values.Where(v => !double.IsNaN(v)).Select(Math.Abs).DefaultIfEmpty().Max())))
            .Concat(Targets.Select(target => (Name: (string?)target.Name, Size: Math.Abs(target.Value)))).MaxBy(one => one.Size);
        // Very many parts of a stack are each small, and none of them hides the others.
        if (Hidden(largest.Size)) return;
        string first = hidden[0].Name is { } name ? $"\"{Shown(name)}\"" : "that without a name";
        _said.Add($"{(hidden.Count > 1 ? $"the bars of {hidden.Count} series, the first {first}," : hidden[0].Name is null ? "its bars" : "the bars of " + first)} are too small to be seen beside " +
            $"the much larger values of {(largest.Name is { } other ? $"\"{Shown(other)}\"" : "the other bars")}. Make two charts of it, or give the values in units that bring them closer together");
    }

    // ---- areas --------------------------------------------------------------------------------------------------------

    private bool Adds => _chart is { Kind: ChartKind.Line, Filled: true, Stacked: true } && _series.Count > 1;
    /// <summary>A series that goes from above 0 to below it would have to jump from one side of the others to the other.</summary>
    private bool Mixed => _mixed ??= _series.Exists(s => s.Values.Any(v => v > 0) && s.Values.Any(v => v < 0));
    private bool? _mixed;
    /// <summary>Whether the areas are added up.</summary>
    private bool Layered => Adds && !Mixed;

    private static PdfColor Light(PdfColor c) => new(1 - (1 - c.R) * 0.3, 1 - (1 - c.G) * 0.3, 1 - (1 - c.B) * 0.3);

    /// <summary>
    /// The areas between the values and 0. Those that are not added up are light, the one that is largest on average at the back, and all lines are drawn
    /// over them, so none is hidden. Those that are added up are drawn from the whole down to the first, each over the one before.
    /// </summary>
    private void Areas(double[] at, int[] order, double left, Func<double, double> Y)
    {
        if (!_chart.Filled) return;
        double zero = Y(0);
        if (!Layered)
        {
            if (Adds) _said.Add("a series has values above and below 0, so the areas are not added up: each starts at 0. Stacked bars show such values");
            double Size(int s) => _series[s].Values.Where(v => !double.IsNaN(v)).Select(v => Math.Abs(Y(v) - zero)).DefaultIfEmpty().Average();
            foreach (int s in Enumerable.Range(0, _series.Count).OrderByDescending(Size)) Area(_series[s].Values, Light(Color(s)), at, order, Y, zero, false);
        }
        else
        {
            var tops = new List<(double[] Values, int Color, bool Outermost)>();
            foreach (bool below in new[] { false, true })
            {
                var sum = new double[_count];
                // Where no series has a value there is a gap; one that has none beside others that have adds nothing.
                for (int i = 0; i < _count; i++) if (_series.TrueForAll(s => double.IsNaN(s.Values[i]))) sum[i] = double.NaN;
                int first = tops.Count;
                for (int s = 0; s < _series.Count; s++)
                {
                    var values = _series[s].Values;
                    if (!values.Any(v => below ? v < 0 : v > 0)) continue;
                    // The sum of very large values would be infinite: the largest number stands for it.
                    sum = [.. sum.Select((v, i) => double.IsNaN(values[i]) ? v : Math.Clamp(v + values[i], -double.MaxValue, double.MaxValue))];
                    tops.Add((sum, s, false));
                }
                if (tops.Count > first) tops[^1] = tops[^1] with { Outermost = true };
            }
            for (int k = tops.Count - 1; k >= 0; k--) Area(tops[k].Values, Color(tops[k].Color), at, order, Y, zero, !tops[k].Outermost);
        }
        _g!.DrawLine(new PdfPen(Axis, 0.75), left, zero, W, zero);
    }

    private void Area(double[] values, PdfColor color, double[] at, int[] order, Func<double, double> Y, double zero, bool edged)
    {
        var points = Points(order, at, values);
        for (int from = 0, to; from < points.Count; from = to + 1)
        {
            to = points.IndexOf(Gap, from);
            if (to < 0) to = points.Count;
            var top = points[from..to].ConvertAll(i => (X: at[i], Y: Y(values[i])));
            // A value between two gaps has no width: it is a narrow bar.
            if (top.Count == 1) top = [(top[0].X - 0.8, top[0].Y), (top[0].X + 0.8, top[0].Y)];
            _g!.DrawPath(null, color, path =>
            {
                path.MoveTo(top[0].X, zero);
                foreach (var (x, y) in top) path.LineTo(x, y);
                path.LineTo(top[^1].X, zero).Close();
            });
            if (edged) _g.DrawPath(new PdfPen(PdfColor.White, 0.6), null, path =>
            {
                path.MoveTo(top[0].X, top[0].Y);
                foreach (var (x, y) in top.Skip(1)) path.LineTo(x, y);
            });
        }
    }
}

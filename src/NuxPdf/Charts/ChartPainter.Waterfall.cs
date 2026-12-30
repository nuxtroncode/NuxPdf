namespace NuxPdf.Charts;

// Waterfalls: each bar begins where the one before it ends (NUXPDF-233).
internal sealed partial class ChartPainter
{
    private bool[] _isTotal = [];
    private double[] _from = [], _to = [];

    /// <summary>Works out where each bar begins and ends, and gives the names of the bars and their values: those of totals that were given none are the sums.</summary>
    private ChartSeries Steps()
    {
        double[] given = _chart.Series[0].Values;
        List<double> values = [.. given];
        List<object?> numbers = [.. given.Select((v, i) => double.IsNaN(v) ? null : _chart.Series[0].At(i))];
        var steps = new ChartSum();
        List<bool> total = _chart.Totals is { } marked ? [.. marked] : [.. given.Select((_, i) => i == 0)];
        List<(string, string)> names = [.. Names()];
        double largest = given.Where(v => !double.IsNaN(v)).Select(Math.Abs).DefaultIfEmpty().Max(), near = 1e-9 * largest, sum = 0;
        if (_chart.Totals is null && given.Length > 0)
        {
            if (given.Length > 2 && given[^1] != 0 && Math.Abs(given.SkipLast(1).Where(v => !double.IsNaN(v)).Sum() - given[^1]) <= near)
                _said.Add($"its last value, \"{Shown(names[^1].Item1)}\", is the sum of all before it and is added once more. If it is a total, give {nameof(total)} a function that says so: the end is then not added by itself");
            if ((_chart.HasOwnTotalText ? _chart.TotalText : _words.Total) is { } end) { names.Add((end, "")); values.Add(double.NaN); numbers.Add(null); total.Add(true); }
        }
        (_isTotal, _from, _to, _names) = ([.. total], new double[values.Count], new double[values.Count], [.. names]);
        bool beyond = false;
        for (int i = 0; i < values.Count; i++)
        {
            // Sums of 0.1 and its like leave a rest that is no value.
            if (Math.Abs(sum) < 1e-12 * largest) (sum, steps) = (0, new());
            if (!_isTotal[i])
            {
                _from[i] = sum;
                // The sum of very large values would be infinite: the largest number stands for it.
                if (numbers[i] is { } step) sum = steps.Add(step).Value;
                if (double.IsInfinity(sum))
                {
                    if (!beyond) _said.Add($"with \"{Shown(names[i].Item1)}\" its sum is larger than any number, and the largest number is drawn");
                    (beyond, sum) = (true, Math.Clamp(sum, -double.MaxValue, double.MaxValue));
                    steps = new ChartSum().Add(sum);
                }
            }
            else if (numbers[i] is not { } own) (values[i], numbers[i]) = (sum, steps.Number);
            else
            {
                if (i > 0 && Math.Abs(values[i] - sum) > near) _said.Add($"\"{Shown(names[i].Item1)}\" is given as {Exactly(values[i])}, and the steps before it come to {Exactly(sum)}");
                (sum, steps) = (values[i], new ChartSum().Add(own));
            }
            _to[i] = sum;
        }
        // The scale is for the sums, and not for the steps.
        if (values.Count > 0) _ends = (_to.Min(), _to.Max(), values.TrueForAll(v => double.IsNaN(v) || v == Math.Floor(v)));
        return new(null, [.. values]) { Given = [.. numbers] };

        static string Exactly(double value) => value.ToString("G10", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The color of a bar: up, down and total. Those that were not given are the usual ones.</summary>
    private PdfColor StepColor(int i)
    {
        int which = _isTotal[i] ? 2 : _series[0].Values[i] < 0 ? 1 : 0;
        return _chart.Colors is { } own && which < own.Count ? own[which] : which == 2 ? Solid : Palette[which];
    }

    /// <summary>The value of a bar: that of a step has its sign.</summary>
    private string StepText(int i, ChartScale scale)
    {
        double value = _series[0].Values[i];
        return double.IsNaN(value) ? "\u2013" : (value > 0 && !_isTotal[i] ? _culture.NumberFormat.PositiveSign : "") + ValueText(_series[0].At(i), scale);
    }

    /// <summary>So many decimals, or up to two where the smallest step would be written as 0 without them, or the steps as they are written would not come to the totals.</summary>
    private int StepDecimals(int least, ChartScale scale)
    {
        double[] values = Array.ConvertAll(_series[0].Values, scale.Divided);
        double largest = values.Where(v => !double.IsNaN(v)).Select(Math.Abs).DefaultIfEmpty().Max();
        double Text(int i, int decimals) => double.IsNaN(values[i]) ? double.NaN : ChartNumbers.Rounded(ChartNumbers.Divided(_series[0].At(i), scale), decimals);
        bool Seen(int decimals) => !values.Where((v, i) => !_isTotal[i] && v != 0 && Text(i, decimals) == 0).Any();
        bool Agree(int decimals)
        {
            double sum = 0, written = 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (double.IsNaN(values[i])) continue;
                double text = Text(i, decimals);
                if (!_isTotal[i]) { sum += values[i]; written += text; continue; }
                // One that was given and is another has a warning.
                if (i > 0 && Math.Abs(values[i] - sum) <= 1e-9 * largest && Math.Abs(text - written) > 0.001) return false;
                (sum, written) = (values[i], text);
            }
            return true;
        }
        int First(int from, Func<int, bool> good) { for (int d = from; d <= 2; d++) if (good(d)) return d; return from; }
        return First(First(least, Seen), Agree);
    }

    private ChartScale StepScale(int most) => Ranged ? RangedScale(most) : ScaleFor(most);

    /// <summary>Whether the bars run to the right: as asked, or because a name or a value has no room at an upright one. With a range the values do not decide it: charts with the same one stand alike.</summary>
    private bool StepsRun => _stepsRun ??= _chart.Horizontal ?? !((Ranged || StepsFit(StepScale(5))) && _names!.All(n => Whole(n.Text, W / _count - Apart, 3) && Wide(n.Above) <= W / _count - Apart));
    private bool? _stepsRun;
    private bool StepsFit(ChartScale scale) => Enumerable.Range(0, _count).All(i => Wide(StepText(i, scale)) <= W / _count - 3);
    private double StepRow => Math.Max(1, _names!.Max(n => Wrap(FullName(n), _text, W * 0.4, 3, note: false).Count)) * _line + 5;

    private double WaterfallHeight() => (Noted(StepScale(5)) ? _line + 2 : 0) + (StepsRun ? _count * StepRow : Math.Clamp(W * 0.42, 100, 240) + 2 * _line);

    private void Waterfall(double top, double H, bool bare)
    {
        bool run = bare ? _chart.Horizontal == true : StepsRun;
        var scale = StepScale(run ? 5 : Math.Clamp((int)((H - top - 2 * _line) / 28), 2, 8));
        if (!bare && H - top - (Noted(scale) ? _line + 2 : 0) < 4 * _line && H < OwnHeight() - 0.01) { TooLow(H); bare = true; run = _chart.Horizontal == true; }
        if (run) StepsToTheRight(scale, top, H, bare); else StepsUpright(scale, top, H, bare);
    }

    /// <summary>The part of the way from the lowest value to the highest at which a value is.</summary>
    private static double Along(double divided, ChartScale scale) => (Math.Clamp(divided, scale.From, scale.To) - scale.From) / (scale.To - scale.From);

    private void StepsUpright(ChartScale scale, double top, double H, bool bare)
    {
        var g = _g!;
        // With a range the bars have the same room whether the values stand on them or beside an axis, as other bars do.
        bool room = Ranged && !bare && H - top - (Noted(scale) ? _line + 2 : 0) - 5 * _line - 4 >= 12, valued = !bare && (room || !Ranged) && StepsFit(scale);
        double axis = scale.Texts.Max(Wide) + 6, left = bare || valued ? 0 : axis, band = (W - left) / _count, thick = Math.Min(MostThick, band * 0.72);
        double Middle(int i) => left + band * (i + 0.5);
        var (every, beneath) = bare ? (_count, []) : StepNames(left, true);
        int lines = bare ? 0 : Math.Max(1, beneath.Max(names => names.Count));
        if (room) lines = Math.Max(lines, StepNames(valued ? axis : 0, false).Beneath.Max(names => names.Count));
        double bottom = bare ? H - 0.5 : H - lines * _line - 4;
        double noteAt = top;
        top += (!bare && Noted(scale) ? _line + 2 : 0) + (valued || room ? _line : bare ? 0 : _text.Size / 2);
        if (!bare && bottom - top < 12) { TooLow(H); StepsUpright(scale, noteAt, H, true); return; }
        if (!bare) Note(scale, noteAt);
        // Without an axis the bars need not end at one of its numbers.
        if (bare || valued) Filled(scale);
        double Y(double value) => At(scale.Divided(value));
        double At(double divided) => bottom - Along(divided, scale) * (bottom - top);
        double lastText = double.PositiveInfinity;
        for (int i = 0; i < scale.Ticks.Length && !bare && !valued; i++)
        {
            double y = At(scale.Ticks[i]);
            g.DrawLine(new PdfPen(Grid, 0.5), left, y, W, y);
            if (lastText - y < _line * 0.95) continue;
            Put(scale.Texts[i], left - 6, y, Muted, 1);
            lastText = y;
        }
        for (int i = 0; i < _count; i++)
        {
            double x = Middle(i), up = Math.Min(Y(_isTotal[i] ? 0 : _from[i]), Y(_to[i])), height = Math.Abs(Y(_isTotal[i] ? 0 : _from[i]) - Y(_to[i])), value = _series[0].Values[i];
            if (i + 1 < _count) g.DrawLine(new PdfPen(Axis, 0.6), double.IsNaN(value) ? x - thick / 2 : x + thick / 2, Y(_to[i]), x + band - thick / 2, Y(_to[i]));
            if (!double.IsNaN(value) && value != 0) g.DrawRectangle(null, StepColor(i), x - thick / 2, up, thick, Math.Max(0.4, height));
            // Always above: beneath a step down its value would stand on the line to the next bar.
            if (valued) Put(StepText(i, scale), x, up - _line / 2, _area.TextColor, 0.5);
            for (int k = 0; !bare && k < beneath[i].Count; k++) Put(beneath[i][k], x, bottom + 4 + _line * (k + 0.5), Muted, 0.5);
        }
        g.DrawLine(new PdfPen(Axis, 0.75), left, Y(0), W, Y(0));
        if (every > 1 && !bare) _said.Add($"{_count - ((_count - 1) / every + 1)} of its {_count} names are not shown. Make it wider, or leave Horizontal out");
    }

    /// <summary>The names beneath bars from there to the right edge: every how many has one, and the lines of each.</summary>
    private (int Every, List<string>[] Beneath) StepNames(double left, bool note)
    {
        double band = (W - left) / _count;
        // Bars that have to stand upright all the same: cut names, and not all of them where the bars are narrower than a few letters.
        int every = Math.Max(1, (int)Math.Ceiling((_text.Size * 2.5 + Apart) / band));
        if (every > 1 && _names!.All(n => Math.Max(Wide(n.Text), Wide(n.Above)) <= band - Apart)) every = 1;
        var beneath = new List<string>[_count];
        string last = "";
        for (int i = 0; i < _count; i++)
        {
            beneath[i] = [];
            if (i % every != 0) continue;
            double middle = left + band * (i + 0.5), room = Math.Min(band * every - Apart, 2 * Math.Min(middle, W - middle)) + 0.01;
            beneath[i] = Wrap(_names![i].Text, _text, room, 3, note);
            if (_names[i].Above != last && (last = _names[i].Above) != "") beneath[i].AddRange(Wrap(last, _text, room, 1, note));
        }
        return (every, beneath);
    }

    private void StepsToTheRight(ChartScale scale, double top, double H, bool bare)
    {
        var g = _g!;
        if (!bare && Noted(scale)) { Note(scale, top); top += _line + 2; }
        double row = (H - top) / _count, thick = Math.Min(22, row * 0.7);
        double nameRoom = bare ? 0 : Math.Min(_names!.Max(n => Wide(FullName(n))), W * 0.4) + 0.01, left = bare ? 0 : nameRoom + 6;
        bool valued = !bare && row >= _line;
        double beside = valued ? Enumerable.Range(0, _count).Max(i => Wide(StepText(i, scale))) + 5 : 0;
        // With a range the room is that of the numbers of the range and a sign, two digits and a point more, unless a value is wider still.
        if (Ranged && !bare) beside = Math.Max(beside, Math.Min((W - left) * 0.5, scale.Texts.Max(Wide) + Wide("+00.") + 5));
        if (beside > (W - left) * 0.5) { (valued, beside) = (false, Ranged ? (W - left) * 0.5 : 0); _said.Add("it is too narrow for its values. Make it wider"); }
        else if (!bare && !valued) _said.Add("it is too low for its values. Give it more height, or none");
        Filled(scale);
        double X(double value) => left + Along(scale.Divided(value), scale) * (W - beside - left);
        int hidden = 0;
        double end = double.NegativeInfinity;
        for (int i = 0; i < _count; i++)
        {
            double middle = top + row * (i + 0.5), a = X(_isTotal[i] ? 0 : _from[i]), b = X(_to[i]), value = _series[0].Values[i];
            if (!bare && !RowName(FullName(_names![i]), left - 6, nameRoom, middle, row, top, H, ref end, 1)) hidden++;
            if (i + 1 < _count) g.DrawLine(new PdfPen(Axis, 0.6), b, double.IsNaN(value) ? middle - thick / 2 : middle + thick / 2, b, middle + row - thick / 2);
            if (!double.IsNaN(value) && value != 0) g.DrawRectangle(null, StepColor(i), Math.Min(a, b), middle - thick / 2, Math.Max(0.4, Math.Abs(b - a)), thick);
            if (valued) Put(StepText(i, scale), Math.Max(a, b) + 3, middle, _area.TextColor);
        }
        g.DrawLine(new PdfPen(Axis, 0.75), X(0), top, X(0), H);
        if (hidden > 0) _said.Add($"{hidden} of its {_count} names are not shown. Give it more height, or none");
    }

    private string WaterfallWords()
    {
        var values = _series[0].Values;
        // The names of dates have the year only where it changes.
        string? form = AllDates && _chart.LabelFormat is null ? Spoken(ChartLabels.Unit(_labels.Select(l => ChartLabels.Date(l)!.Value))) : null;
        string One(int i) => $"{(form is null || i >= _labels.Count ? FullName(_names![i]) : ChartLabels.Date(_labels[i])!.Value.ToString(form, _dateCulture))}: "
            + (double.IsNaN(values[i]) ? "\u2013" : (values[i] > 0 && !_isTotal[i] ? _culture.NumberFormat.PositiveSign : "") + Said(_series[0].At(i)));
        if (_count <= MostSaid) return string.Join("; ", Enumerable.Range(0, _count).Select(One));
        var steps = Enumerable.Range(0, _count).Where(i => !_isTotal[i] && !double.IsNaN(values[i])).ToList();
        string words = OwnWords.With(_words.ValuesFromTo, _count, One(0), One(_count - 1));
        return steps.Count == 0 ? words : words + OwnWords.With(_words.LowestHighestStep, One(steps.MinBy(i => values[i])), One(steps.MaxBy(i => values[i])));
    }
}

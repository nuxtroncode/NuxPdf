namespace NuxPdf.Charts;

// The axis of the values, the names, and upright bars.
internal sealed partial class ChartPainter
{
    /// <summary>The bars or lines alone. Names that are not shown do not turn the bars to the right.</summary>
    private void WithoutText(double top, double H)
    {
        if (_chart.Kind == ChartKind.Bar && _chart.Horizontal == true) Rows(top, H, true); else Upright(top, H, true);
    }

    private (double Low, double High, bool Whole) Ends()
    {
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        bool whole = true;
        foreach (var s in _series) foreach (double v in s.Values) if (!double.IsNaN(v)) { low = Math.Min(low, v); high = Math.Max(high, v); whole &= v == Math.Floor(v); }
        foreach (var line in Over) foreach (double v in line.Values) if (!double.IsNaN(v)) { low = Math.Min(low, v); high = Math.Max(high, v); whole &= v == Math.Floor(v); }
        // The axis reaches a target. How it is divided is left to the values.
        foreach (var target in Targets) (low, high) = (Math.Min(low, target.Value), Math.Max(high, target.Value));
        if (Stacks || Layered)
            for (int i = 0; i < _count; i++)
            {
                // The sum of very large values would be infinite: the largest number stands for it.
                low = Math.Max(-double.MaxValue, Math.Min(low, _series.Sum(s => s.Values[i] < 0 ? s.Values[i] : 0)));
                high = Math.Min(double.MaxValue, Math.Max(high, _series.Sum(s => s.Values[i] > 0 ? s.Values[i] : 0)));
            }
        return (low, high, whole);
    }

    private bool Stacks => _chart.Stacked && _chart.Kind == ChartKind.Bar && _series.Count > 1;

    private (double Low, double High, bool Whole)? _ends;

    private ChartScale ScaleFor(int most)
    {
        var (low, high, whole) = _ends ??= Ends();
        bool? fromZero = _chart.Kind is ChartKind.Bar or ChartKind.Waterfall || _chart.Filled;
        if (_chart.ValueRange is { } range)
        {
            // What the axis looks like is left to the range alone, so that charts with the same one get the same axis.
            (low, high) = (Math.Min(low, range.From), Math.Max(high, range.To));
            whole = range.From == Math.Floor(range.From) && range.To == Math.Floor(range.To) && range.To / 2 - range.From / 2 >= 2.5;
            if (fromZero == false) fromZero = null;
        }
        return ChartScale.For(low, high, fromZero, most, whole, _chart.Format, _culture);
    }

    /// <summary>How the value beside a bar is written: all its decimals where they are few, and three digits or more in any case.</summary>
    private string ValueText(object value, ChartScale scale)
    {
        if (_chart.Format is { } given) return ChartNumbers.Given(ChartNumbers.Divided(value, scale), given, _culture);
        if (_decimals < 0)
        {
            var all = _series.SelectMany(s => s.Values).Where(v => !double.IsNaN(v)).Select(scale.Divided).ToList();
            double largest = all.Max(Math.Abs);
            int most = largest == 0 ? 0 : Math.Clamp(2 - (int)Math.Floor(Math.Log10(largest)), 0, 6);
            for (_decimals = 0; _decimals < most && all.Exists(v => Math.Abs(Math.Round(v, _decimals) - v) > 1e-9 * largest); _decimals++) { }
            if (_chart.Kind == ChartKind.Waterfall) _decimals = StepDecimals(_decimals, scale);
        }
        object divided = ChartNumbers.Divided(value, scale);
        // -0.2 is 0 and not "-0".
        return ChartNumbers.Given(Math.Abs(ChartLabels.Number(divided)!.Value) < 1 && ChartNumbers.Rounded(divided, _decimals) == 0 ? 0.0 : divided, "N" + _decimals, _culture);
    }
    private int _decimals = -1;

    /// <summary>What the values are and the power of ten they are divided by, in one line above the axis.</summary>
    private void Note(ChartScale scale, double y)
    {
        if (!Noted(scale)) return;
        bool words = Math.Abs(scale.Power) <= 9;
        string times = scale.Power == 0 ? "" : words ? "\u00D7 " + Math.Pow(10, scale.Power).ToString(scale.Power < 0 ? "N" + -scale.Power : "N0", _culture) : "\u00D7 10";
        string title = string.IsNullOrWhiteSpace(_chart.ValueTitle) ? "" : (Wrap(_chart.ValueTitle, _text, W - Wide(times) - 20, 1).FirstOrDefault() ?? "") + "  ";
        Put(title + times, 0, y + _line / 2, Muted);
        if (scale.Power != 0 && !words)
            _g!.DrawString(scale.Power.ToString(_culture), _text.At(_text.Size * 0.7), Muted, Wide(title + times) + 0.5, y + _line / 2 - _text.Size * 0.05);
    }
    private bool Noted(ChartScale scale) => scale.Power != 0 || !string.IsNullOrWhiteSpace(_chart.ValueTitle);

    // ---- names beneath ------------------------------------------------------------------------------------------------

    private bool AllDates => _allDates ??= _count > 0 && _labels.TrueForAll(l => ChartLabels.Date(l) != null);
    private bool? _allDates;
    private bool AllNumbers => _allNumbers ??= _count > 0 && _labels.TrueForAll(l => ChartLabels.Number(l) is { } n && double.IsFinite(n));
    private bool? _allNumbers;

    private (string Text, string Above)[] Names()
    {
        if (_names != null) return _names;
        if (AllDates && _chart.LabelFormat is null)
        {
            var dates = _labels.ConvertAll(l => ChartLabels.Date(l)!.Value);
            char unit = ChartLabels.Unit(dates);
            return _names = [.. dates.Select(d => ChartLabels.Of(d, unit, Years(dates), _dateCulture))];
        }
        return _names = [.. _labels.Select(l => (ChartLabels.Text(l, _chart.LabelFormat, _dateCulture), ""))];
    }
    private (string Text, string Above)[]? _names;

    private static bool Years(List<DateTime> dates) => dates.Exists(d => d.Year != dates[0].Year);

    /// <summary>Whether bars run to the right: as asked, or because a name has no room beneath upright bars. Dates and numbers never need it.</summary>
    private bool IsHorizontal => _horizontal ??= _chart.Kind == ChartKind.Bar && Over.Count == 0 && (_chart.Horizontal ?? (!AllDates && !AllNumbers && !FitBeneath()));
    private bool? _horizontal;
    private bool FitBeneath()
    {
        double plot = W - ScaleFor(5).Texts.Max(Wide) - 6;
        return Names().All(n => Whole(n.Text, plot / _count - Apart, 3));
    }

    private double RowHeight => Math.Max(Math.Max(1, Names().Max(n => Wrap(FullName(n), _text, W * 0.4, 3, note: false).Count)) * _line + 4, Stacks || _series.Count == 1 ? 0 : _series.Count * 8 + 7);

    // ---- upright bars and lines ----------------------------------------------------------------------------------------

    /// <summary>The names beneath bars or points from there to the right edge, side by side: every how many, from which on, and the lines of each.</summary>
    private (int Every, int Skip, List<string>[] Wrapped) Beside((string Text, string Above)[] names, double left, bool note = true)
    {
        double band = Math.Max(1, W - left) / _count;
        // Bars that have to stand upright all the same: cut names, and not all of them where the bars are narrower than a few letters.
        int every = Math.Max(1, (int)Math.Ceiling((_text.Size * 2.5 + Apart) / band)), skip = 0;
        if (every > 1 && names.All(n => Wide(n.Text) <= band - Apart)) every = 1;
        double Room(int i, int by) => left + band * (i + 0.5) is var middle ? Math.Min(band * by - Apart, 2 * Math.Min(middle, W - middle) + 0.01) : 0;
        // Beneath a line, fewer names that are whole say more than all of them cut. One that has no room at all is cut.
        if (_chart.Kind == ChartKind.Line) (every, skip) = Fewer(every, (i, by) => Whole(names[i].Text, Room(i, by), 3));
        return (every, skip, [.. names.Select((n, i) => i % every == skip ? Wrap(n.Text, _text, Room(i, every), 3, note) : [])]);
    }

    private void Upright(double top, double H, bool bare)
    {
        var g = _g!;
        var names = Names();
        bool proportional = _chart.Kind == ChartKind.Line && (AllDates || AllNumbers), ordered = AllDates || AllNumbers;
        bool above = !bare && AllDates && _chart.LabelFormat is null && names.Any(n => n.Above != "");
        int most = Math.Clamp((int)((H - top - 2 * _line) / 28), 2, 8);
        var scale = Ranged ? RangedScale(most) : ScaleFor(most);
        // Room for values above and beneath the bars, with a range also where they are not shown. Where that leaves too little for the bars there are none.
        bool valued = false, room = Ranged && !bare && H - top - (Noted(scale) ? _line + 2 : 0) - 5 * _line - 4 >= 12;
        // Where every bar has room for its value, the values take the place of the axis and its lines, which would run through them.
        int side = Stacks ? 1 : _series.Count;
        double left = bare || (valued = (room || !Ranged) && Valued(W / _count, scale)) ? 0 : scale.Texts.Max(Wide) + 6;
        // Without an axis the bars need not end at one of its numbers.
        if (_chart.Kind == ChartKind.Bar && (bare || valued)) Filled(scale);
        double noteAt = top;
        if (!bare) top += (Noted(scale) ? _line + 2 : 0) + (valued || room ? 0 : _text.Size / 2);
        double plot = Math.Max(1, W - left), band = plot / _count;

        double Middle(int i) => left + band * (i + 0.5);
        // The middle of a date or number: one that is wider than its bar is moved in at the ends.
        double Moved(int i) => Math.Max(Wide(names[i].Text), Wide(names[i].Above)) / 2 is var half && half * 2 > W ? W / 2 : Math.Clamp(Middle(i), half, W - half);
        bool Beneath(int by)
        {
            double end = double.NegativeInfinity;
            for (int i = 0; i < _count; i += by)
            {
                double half = Math.Max(Wide(names[i].Text), Wide(names[i].Above)) / 2;
                if (Moved(i) - half < end + Apart) return false;
                end = Moved(i) + half;
            }
            return true;
        }
        // The names, for as many lines as they take, and how many of them are left out.
        int every = 1, skip = 0, lines = 1;
        List<string>[]? wrapped = null;
        if (!bare && !proportional)
        {
            if (ordered) while (every < _count && !Beneath(every)) every++;
            else
            {
                (every, skip, wrapped) = Beside(names, left);
                lines = Math.Max(1, wrapped.Max(w => w.Count));
                // With a range the names have the same height with an axis and without it.
                if (Ranged) lines = Math.Max(lines, Beside(names, valued ? scale.Texts.Max(Wide) + 6 : 0, note: false).Wrapped.Max(w => w.Count));
                if (every > 1) _said.Add($"{_count - ((_count - 1 - skip) / every + 1)} of its {_count} names are not shown. Make it wider, or {(Over.Count > 0 || _chart.Kind == ChartKind.Line ? "the names shorter" : "leave Horizontal out")}");
            }
        }
        // Half a line, or a dot, is beyond the place of its value.
        double edge = bare && (_chart.Kind == ChartKind.Line || Overdrawn) ? Math.Min(1.7, (H - top) / 4) : 0;
        top += edge;
        double bottom = bare ? H - Math.Max(0.5, edge) : H - lines * _line - (above ? _line : 0) - 4;

        double thick = Thick(band);
        double over = (valued || room) && scale.To > 0 ? _line : 0, under = (valued || room) && scale.From < 0 ? _line : 0;
        if (!bare && bottom - under - top - over < 12) { TooLow(H); WithoutText(noteAt, H); return; }
        if (!bare) Note(scale, noteAt);
        double Place(double divided) => bottom - under - (divided - scale.From) / (scale.To - scale.From) * (bottom - under - top - over);
        double Y(double v) => Place(Math.Clamp(scale.Divided(v), scale.From, scale.To));
        double lastText = 0;
        for (int i = 0; i < scale.Ticks.Length && !bare && !valued; i++)
        {
            double y = Place(scale.Ticks[i]);
            g.DrawLine(new PdfPen(Grid, 0.5), left, y, W, y);
            if (i > 0 && lastText - y < _line * 0.95) continue;
            Put(scale.Texts[i], left - 6, y, Muted, 1);
            lastText = y;
        }
        double zero = Math.Clamp(0, scale.From, scale.To), zeroY = Place(zero);

        if (_chart.Kind == ChartKind.Bar)
        {
            if (!valued) NoteHidden(bottom - under - top - over);
            for (int i = 0; i < _count; i++)
            {
                double x = left + band * (i + 0.5) - thick * side / 2, up = zeroY, down = zeroY;
                for (int s = 0; s < _series.Count; s++)
                {
                    double v = _series[s].Values[i];
                    if (double.IsNaN(v)) continue;
                    double far = Y(v), height = Math.Abs(far - zeroY);
                    if (Stacks)
                    {
                        if (height < 0.01) continue;
                        double y = v < 0 ? down : up - height;
                        if (v < 0) down += height; else up -= height;
                        double gap = Math.Min(0.75, height / 3);
                        g.DrawRectangle(null, Color(s), x, y + (v < 0 ? gap : 0), thick, height - gap);
                        string text = ValueText(_series[s].At(i), scale);
                        if (!bare && height > _line + 1 && Wide(text) <= thick - 3 && !Crossed(i, y + height / 2, Wide(text) / 2 + 1, Middle, Y)) Put(text, x + thick / 2, y + height / 2, On(Color(s)), 0.5);
                        continue;
                    }
                    double gapped = side > 1 && thick > 3 ? 0.75 : 0;
                    if (v != 0) g.DrawRectangle(null, Color(s), x + s * thick + gapped / 2, Math.Min(far, zeroY), thick - gapped, Math.Max(0.4, height));
                    if (valued) Put(ValueText(_series[s].At(i), scale), x + (s + 0.5) * thick, far + (Below(v, scale) ? 1 : -1) * _line / 2, _area.TextColor, 0.5);
                }
            }
            g.DrawLine(new PdfPen(Axis, 0.75), left, zeroY, W, zeroY);
            TargetsAcross(left, Y, true);
            LinesOver(Middle, Y, bare);
        }
        else
        {
            if (scale.From <= 0 && scale.To >= 0) g.DrawLine(new PdfPen(Axis, 0.75), left, zeroY, W, zeroY);
            Lines(left, plot, band, proportional, Y, bottom, bare, above);
        }

        if (bare || proportional) return;
        string last = "";
        for (int i = skip; i < _count; i += every)
        {
            double x = ordered ? Moved(i) : Middle(i);
            if (wrapped != null) { for (int k = 0; k < wrapped[i].Count; k++) Put(wrapped[i][k], x, bottom + 4 + _line * (k + 0.5), Muted, 0.5); continue; }
            Put(names[i].Text, x, bottom + 4 + _line / 2, Muted, 0.5);
            if (above && names[i].Above != last) Put(last = names[i].Above, x, bottom + 4 + _line * 1.5, Muted, 0.5);
        }
    }

    /// <summary>
    /// The smallest step with which every name shown is whole, and the first name of it, which is not that of the first point where that has no room at the edge.
    /// The step given and the first name where no name is whole at any step.
    /// </summary>
    private (int Every, int Skip) Fewer(int every, Func<int, int, bool> whole)
    {
        // The step from which on a name is whole. Asked for when needed, and once: 0 is not asked yet.
        var from = new int[_count];
        bool Has(int i, int by)
        {
            if (from[i] == 0)
            {
                int no = 0, yes = _count;
                if (!whole(i, yes)) yes = int.MaxValue; else while (yes - no > 1) if ((no + yes) / 2 is var half && whole(i, half)) yes = half; else no = half;
                from[i] = yes;
            }
            return from[i] <= by;
        }
        for (int by = every; by <= _count; by++)
            for (int first = 0; first < by; first++)
            {
                int i = first;
                while (i < _count && Has(i, by)) i += by;
                if (i >= _count) return (by, first);
            }
        return (every, 0);
    }

    // The value of a bar stands beyond its end; that of 0 on the side where the other bars are.
    private static bool Below(double value, ChartScale scale) => value < 0 || value == 0 && scale.To <= 0;
    private double Thick(double band) => Math.Min(MostThick, band * 0.72 / (Stacks ? 1 : _series.Count));
    private bool Valued(double band, ChartScale scale) => _chart.Kind == ChartKind.Bar && !Stacks && !Overdrawn
        && _series.All(s => Enumerable.Range(0, _count).All(i => double.IsNaN(s.Values[i]) || Wide(ValueText(s.At(i), scale)) <= (_series.Count == 1 ? band - 4 : Thick(band) - 1)));
}

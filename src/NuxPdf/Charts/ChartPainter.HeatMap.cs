namespace NuxPdf.Charts;

// A grid that is colored by its values (NUXPDF-233).
internal sealed partial class ChartPainter
{
    private static readonly PdfColor[] OneWay = [.. new[] { "#E4EDF9", "#7FA6DC", "#2864BB", "#12305E" }.Select(PdfColor.FromHex)],
        Above0 = [PdfColor.FromHex("#F1F1F1"), .. OneWay[1..]], Below0 = [.. new[] { "#F1F1F1", "#EDB45C", "#B36200" }.Select(PdfColor.FromHex)];
    private const double UprightName = 120;

    private ChartRows HeatRows()
    {
        var grid = _chart.Cells!;
        var names = KeyNames(grid.Rows, _chart.LabelFormat, out bool rowsOrdered);
        // What follows is worked out from what is there already.
        var rows = _rows = new ChartRows { DateCulture = _dateCulture, Names = Array.ConvertAll(names, FullName), RowsOrdered = rowsOrdered, Columns = KeyNames(grid.Columns, _chart.LabelFormat, out bool ordered), Ordered = ordered, Scale = HeatScale() };
        rows.NameRoom = Math.Min(rows.Names.Max(Wide), W * 0.3) + 0.01;
        double cell = CellWide;
        rows.NumbersFit = Enumerable.Range(0, _series[0].Values.Length).All(i => double.IsNaN(_series[0].Values[i]) || Wide(ValueText(_series[0].At(i), rows.Scale)) <= cell - 3);
        double row = Math.Max(Math.Max(1, rows.Names.Max(n => Wrap(n, _text, rows.NameRoom, 2, note: false).Count)) * _line + 3, Math.Min(cell, 20));
        rows.Heights = new double[rows.Names.Length];
        Array.Fill(rows.Heights, row);
        rows.Around = (Noted(rows.Scale) ? _line + 2 : 0) + ColumnNames(0, false) + (Numbered(row) ? 0 : LegendHeight);
        return rows;
    }

    private double CellWide => (W - Plan.NameRoom - 6) / Plan.Columns.Length;
    private bool Numbered(double row) => Plan.NumbersFit && row >= _line + 1;
    private double LegendHeight => _line + 6;

    /// <summary>The numbers of the colors: those of the values, or of the range that was given.</summary>
    private ChartScale HeatScale()
    {
        if (_chart.ValueRange is { } range)
        {
            var scale = ChartScale.For(range.From, range.To, null, 5, range.From == Math.Floor(range.From) && range.To == Math.Floor(range.To), _chart.Format, _culture);
            // The colors end where the range does, also between two numbers of the scale: its ends then stand in the legend, and no number that is close to them.
            (scale.From, scale.To) = (scale.Divided(range.From), scale.Divided(range.To));
            int decimals = Math.Clamp(2 - (int)Math.Floor(Math.Log10(scale.Step)), 2, 15);
            string End(double v) => ChartNumbers.Given(AsValues(v), _chart.Format ?? "#,0." + new string('#', decimals), _culture);
            var between = Enumerable.Range(0, scale.Ticks.Length).Where(i => scale.Ticks[i] > scale.From + scale.Step / 2 && scale.Ticks[i] < scale.To - scale.Step / 2).ToList();
            (scale.Ticks, scale.Texts) = ([scale.From, .. between.Select(i => scale.Ticks[i]), scale.To], [End(scale.From), .. between.Select(i => scale.Texts[i]), End(scale.To)]);
            return scale;
        }
        var (low, high, whole) = Ends();
        return ChartScale.For(low, high, false, 5, whole, _chart.Format, _culture);
    }

    private PdfColor Heat(double divided)
    {
        var scale = Plan.Scale;
        if (_stops is null)
        {
            // Of colors that were given, the first is for below 0 and the last for above.
            PdfColor[] Of(PdfColor strong, PdfColor weak) => [weak, strong];
            PdfColor Weak(PdfColor c) => new(1 - (1 - c.R) * 0.12, 1 - (1 - c.G) * 0.12, 1 - (1 - c.B) * 0.12);
            bool both = scale.From < 0 && scale.To > 0;
            _stops = _chart.Colors is { } own ? Of(own[^1], both ? Above0[0] : Weak(own[^1])) : both ? Above0 : OneWay;
            _stopsBelow = _chart.Colors is { } given ? Of(given[0], both ? Below0[0] : Weak(given[0])) : Below0;
        }
        // What is beyond the range has the color of its end.
        divided = Math.Clamp(divided, scale.From, scale.To);
        // The same distance from 0 is as strong on both sides.
        if (scale.From < 0 && scale.To > 0) return Between(divided < 0 ? _stopsBelow : _stops, Math.Abs(divided) / Math.Max(-scale.From, scale.To));
        double part = (divided - scale.From) / (scale.To - scale.From);
        return scale.To <= 0 ? Between(_stopsBelow, 1 - part) : Between(_stops, part);
    }
    private PdfColor[]? _stops;
    private PdfColor[] _stopsBelow = [];

    private static PdfColor Between(PdfColor[] stops, double part)
    {
        double at = Math.Clamp(part, 0, 1) * (stops.Length - 1);
        int i = Math.Min((int)at, stops.Length - 2);
        double Mix(double a, double b) => a + (b - a) * (at - i);
        return new PdfColor(Mix(stops[i].R, stops[i + 1].R), Mix(stops[i].G, stops[i + 1].G), Mix(stops[i].B, stops[i + 1].B));
    }

    /// <summary>The names of the columns above them, and the height they take: level, on up to three lines, or upright where one has no room. Of dates and numbers some are left out instead.</summary>
    private double ColumnNames(double top, bool draw)
    {
        var names = Plan.Columns;
        double left = Plan.NameRoom + 6, cell = CellWide;
        double Middle(int i) => left + cell * (i + 0.5);
        if (Plan.Ordered)
        {
            bool above = Array.Exists(names, n => n.Above != "");
            double Half(int i) => Math.Max(Wide(names[i].Text), Wide(names[i].Above)) / 2;
            double At(int i) => Math.Max(Half(i), Math.Min(Middle(i), W - Half(i)));
            if (draw)
            {
                int every = 1;
                for (bool fits = false; !fits && every < names.Length; every += fits ? 0 : 1)
                {
                    double end = double.NegativeInfinity;
                    fits = true;
                    for (int i = 0; i < names.Length && fits; i += every) { fits = At(i) - Half(i) >= end + Apart; end = At(i) + Half(i); }
                }
                string last = "";
                for (int i = 0; i < names.Length; i += every)
                {
                    if (names[i].Above != last) Put(last = names[i].Above, At(i), top + _line / 2, Muted, 0.5);
                    Put(names[i].Text, At(i), top + _line * (above ? 1.5 : 0.5), Muted, 0.5);
                }
            }
            return (above ? 2 : 1) * _line + 2;
        }
        if (!Array.TrueForAll(names, n => Whole(n.Text, cell - 3, 3)))
        {
            int step = Math.Max(1, (int)Math.Ceiling(_line * 0.95 / cell));
            double high = 0;
            var turned = new List<(int Column, string Text)>();
            for (int i = 0; i < names.Length; i += step)
            {
                string text = Wrap(names[i].Text, _text, UprightName, 1, draw).FirstOrDefault() ?? "";
                turned.Add((i, text));
                high = Math.Max(high, Wide(text));
            }
            if (draw)
            {
                foreach (var (i, text) in turned)
                {
                    _g!.Save();
                    // Above a very narrow last column it is moved in.
                    _g.Translate(Math.Min(Middle(i) + _text.Size * 0.36, W - _text.Size * 0.2), top + high);
                    _g.Rotate(-90);
                    _g.DrawString(text, _text, Muted, 0, 0);
                    _g.Restore();
                }
                if (step > 1) _said.Add($"{names.Length - turned.Count} of the {names.Length} names of its columns are not shown. Make it wider, or give the columns and the rows the other way round");
            }
            return high + 4;
        }
        var wrapped = Array.ConvertAll(names, n => Wrap(n.Text, _text, cell - 3, 3, draw));
        int lines = Math.Max(1, wrapped.Max(w => w.Count));
        // All end right above their column.
        for (int i = 0; draw && i < names.Length; i++) for (int k = 0; k < wrapped[i].Count; k++) Put(wrapped[i][k], Middle(i), top + _line * (lines - wrapped[i].Count + k + 0.5), Muted, 0.5);
        return lines * _line + 2;
    }

    private void HeatMap(double top, double H, bool bare)
    {
        var g = _g!;
        var (values, scale) = (_chart.Cells!.Values, Plan.Scale);
        int rows = Last - First + 1, columns = Plan.Columns.Length;
        // A low one may need the room of a legend that it has not where it is as high as it wants.
        if (!bare && H < OwnHeight() - 0.01 && H - top - Plan.Around - (Numbered(Plan.Heights[0]) ? LegendHeight : 0) < Math.Max(_line, Math.Min(rows * 2, 3 * _line))) { TooLow(H); bare = true; }
        if (!bare && Noted(scale)) { Note(scale, top); top += _line + 2; }
        if (!bare) top += ColumnNames(top, true);
        double left = bare ? 0 : Plan.NameRoom + 6, wide = (W - left) / columns;
        bool numbers = !bare && Numbered((H - top) / rows);
        double bottom = bare || numbers ? H : H - LegendHeight, high = (bottom - top) / rows, least = Math.Min(wide, high), gap = least >= 7 ? 1 : least >= 4 ? 0.5 : 0;
        int hidden = 0;
        double shown = double.NegativeInfinity;
        for (int r = 0; r < rows; r++)
        {
            double y = top + r * high;
            if (!bare && !RowName(Plan.Names[First + r], left - 6, Plan.NameRoom, y + (high - gap) / 2, high, top, bottom, ref shown, 1)) hidden++;
            for (int c = 0; c < columns;)
            {
                double v = values[First + r, c], x = left + c * wide;
                int until = c + 1;
                if (double.IsNaN(v))
                {
                    // No value is not 0: an empty frame.
                    if (gap > 0) g.DrawRectangle(new PdfPen(Grid, 0.5), null, x + 0.25, y + 0.25, wide - gap - 0.5, high - gap - 0.5);
                    c = until;
                    continue;
                }
                var color = Heat(scale.Divided(v));
                // Cells without a gap that look the same are one shape.
                while (gap == 0 && until < columns && !double.IsNaN(values[First + r, until]) && Heat(scale.Divided(values[First + r, until])) == color) until++;
                g.DrawRectangle(null, color, x, y, wide * (until - c) - gap, high - gap);
                if (numbers) Put(ValueText(_series[0].At(_chart.Cells!.Objects[First + r, c]), scale), x + (wide - gap) / 2, y + (high - gap) / 2, On(color), 0.5);
                // Both dark ends look the same in grey: where no number has its sign, a value below 0 has one.
                else if (v < 0 && scale.To > 0 && gap > 0) Minus(x + (wide - gap) / 2, y + (high - gap) / 2, least * 0.22, color);
                c = until;
            }
        }
        // Of dates and numbers some can be left out: each is between those beside it.
        if (hidden > 0 && !Plan.RowsOrdered) _said.Add($"{hidden} of {(_area.IsPart ? "the" : "its")} {rows} names are not shown. {MoreHeight}");
        if (First == 0 && _area.IsPart) NotWhole(2);
        if (wide < 0.75) _said.Add($"it has {columns} columns, more than its width can show. Give it fewer, such as one for each week");
        if (!bare && !numbers) HeatLegend(left, H - _line / 2);
    }

    /// <summary>The colors of the numbers of the scale: of all of them, or where they have no room, of some with the first and the last.</summary>
    private void HeatLegend(double left, double middle)
    {
        var scale = Plan.Scale;
        int last = scale.Ticks.Length - 1;
        // With a range, values can be beyond its colors.
        string[] texts = [.. scale.Texts];
        if (Array.Exists(_series[0].Values, v => scale.Divided(v) < scale.From - 1e-9)) texts[0] = "\u2264 " + texts[0];
        if (Array.Exists(_series[0].Values, v => scale.Divided(v) > scale.To + 1e-9)) texts[last] = "\u2265 " + texts[last];
        double Room(int[] some) => some.Sum(i => 11 + Wide(texts[i]) + 12) - 12;
        int[] ticks = [];
        for (int by = 1; by <= last; by++)
        {
            ticks = [.. Enumerable.Range(0, last).Where(i => i % by == 0 && last - i >= by), last];
            if (Room(ticks) <= W - left) break;
        }
        double at = left;
        // It can begin beneath the names of the rows.
        if (Room(ticks) > W - left) at = 0;
        if (Room(ticks) > W) { _said.Add("the numbers of its colors have no room. Make it wider"); return; }
        foreach (int i in ticks)
        {
            var color = Heat(scale.Ticks[i]);
            _g!.DrawRectangle(null, color, at, middle - 4, 8, 8);
            if (scale.Ticks[i] < 0 && scale.To > 0) Minus(at + 4, middle, 1.9, color);
            Put(texts[i], at + 11, middle, _area.TextColor);
            at += 11 + Wide(texts[i]) + 12;
        }
    }

    private void Minus(double x, double y, double half, PdfColor on) => _g!.DrawLine(new PdfPen(On(on), Math.Max(0.4, half * 0.35)), x - half, y, x + half, y);

    private string HeatWords()
    {
        var (columns, rows, values, objects, _) = _chart.Cells!;
        var (column, row) = (Spoken(columns, Plan.Columns), Spoken(rows, null));
        string One((int Row, int Column) cell) => $"{row(cell.Row)}, {column(cell.Column)}: {Said(_series[0].At(objects[cell.Row, cell.Column]))}";
        var there = new List<(int Row, int Column)>();
        for (int r = First; r <= Last; r++) for (int c = 0; c < columns.Count; c++) if (!double.IsNaN(values[r, c])) there.Add((r, c));
        string words = _area.IsPart ? $"{OwnWords.With(_words.RowsOf, First + 1, Last + 1, rows.Count)}, {PartNames}. " : "";
        if (there.Count == 0) return words + EmptyText;
        if (there.Count <= MostSaid) return words + string.Join("; ", there.Select(One));
        return words + (_words == OwnWords.English ? $"{there.Count} values in {Last - First + 1} row{(First == Last ? "" : "s")} and {columns.Count} column{(columns.Count == 1 ? "" : "s")}" : OwnWords.With(_words.Grid, there.Count, Last - First + 1, columns.Count))
            + OwnWords.With(_words.LowestHighest, One(there.MinBy(cell => values[cell.Row, cell.Column])), One(there.MaxBy(cell => values[cell.Row, cell.Column])));

        Func<int, string> Spoken(List<object?> keys, (string, string)[]? names)
        {
            if (_chart.LabelFormat != null || !keys.TrueForAll(k => ChartLabels.Date(k) != null)) return i => names is null ? Plan.Names[i] : FullName(names[i]);
            string form = ChartPainter.Spoken(ChartLabels.Unit(keys.Select(k => ChartLabels.Date(k)!.Value)));
            return i => Written(ChartLabels.Date(keys[i])!.Value, form);
        }
    }
}

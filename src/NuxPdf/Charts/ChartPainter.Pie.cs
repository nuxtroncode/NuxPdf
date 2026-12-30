namespace NuxPdf.Charts;

// Pies.
internal sealed partial class ChartPainter
{
    private bool PieBeside => W >= 230;
    private sealed record Slice(string Name, double Value, object Given, double Share, PdfColor Color);

    /// <summary>The part of the whole that a value of the pie is; 0 for one that is not above 0.</summary>
    private double Share(double value)
    {
        if (_largest == 0)
        {
            var above = _series[0].Values.Where(v => v > 0).ToList();
            // Beside the largest, as the sum of very large values would be infinite.
            _largest = above.Count == 0 ? 1 : above.Max();
            _sum = above.Sum(v => v / _largest);
        }
        return value > 0 ? Math.Max(1e-12, Math.Round(value / _largest / _sum, 12)) : 0; // 0.625 is that and not a hair less, and nothing above 0 is nothing
    }
    private double _largest, _sum;

    /// <summary>The slices in the order given. Of more than six, the five largest stay and the others above 0 are one slice at the end; what is not above 0 has no part in it, and is not listed.</summary>
    private List<Slice> Slices()
    {
        if (_slices != null) return _slices;
        var names = Names();
        var values = _series[0].Values;
        var kept = Enumerable.Range(0, _count).Where(i => !double.IsNaN(values[i])).ToList();
        HashSet<int>? stay = kept.Count(i => values[i] > 0) <= Palette.Length ? null : [.. kept.OrderByDescending(i => values[i]).Take(Palette.Length - 1)];
        var slices = new List<Slice>();
        // A value without a slice uses up no color, unless there is one of the chart's own for each value.
        bool each = _chart.Colors?.Count >= (stay ?? [.. kept]).Count;
        int color = 0;
        foreach (int i in kept) if (stay?.Contains(i) != false) slices.Add(new(FullName(names[i]), values[i], _series[0].At(i), Share(values[i]), Color(each || values[i] > 0 ? color++ : 0)));
        if (stay != null)
        {
            var others = kept.Where(i => values[i] > 0 && !stay.Contains(i)).ToList();
            var sum = ChartSum.Of(others.Select(_series[0].At));
            slices.Add(new($"{_chart.OwnOtherText ?? _words.Other} ({others.Count})", Math.Min(double.MaxValue, sum.Value), double.IsFinite(sum.Value) ? sum.Number : double.MaxValue, others.Sum(i => Share(values[i])), Rest));
        }
        return _slices = slices;
    }
    private List<Slice>? _slices;

    /// <summary>Whole percents where they add up to 100, and one decimal where they would not.</summary>
    private string Percent(double share)
    {
        _percent ??= Slices().Sum(s => Math.Round(ChartNumbers.Plain(s.Share) * 100, MidpointRounding.AwayFromZero)) == 100 ? "P0" : "P1";
        double least = _percent == "P0" ? 0.01 : 0.001;
        return share <= 0 ? "\u2013" : share < least ? "<" + ChartNumbers.Made(least, _percent, _culture) : share < 1 && share > 1 - least ? ">" + ChartNumbers.Made(1 - least, _percent, _culture) : ChartNumbers.Made(share, _percent, _culture);
    }
    private string? _percent;

    private void Pie(double top, double H, bool bare)
    {
        var g = _g!;
        var slices = Slices();
        double row = _line * 1.25, room = H - top;
        bool beside = PieBeside || bare;
        if (!bare && (beside ? room : room - slices.Count * row - 8) < 40) { _said.Add($"it is {Number(H)} points high, and its title and names leave no room for them and the pie. Give it more height"); bare = true; }
        double across = Math.Max(1, bare ? Math.Min(room, W) - 1 : beside ? Math.Min(room, W * 0.42) : Math.Min(W, room - slices.Count * row - 8)), r = across / 2;
        double cx = bare ? W / 2 : beside ? r : W / 2, cy = beside ? top + room / 2 : top + r, angle = -Math.PI / 2;
        if (slices.Sum(s => s.Share) == 0) g.DrawEllipse(new PdfPen(Axis, 0.75), null, cx - r, cy - r, across, across);
        if (_chart.Ring && slices.Sum(s => s.Share) == 0) g.DrawEllipse(new PdfPen(Axis, 0.75), null, cx - r * Hole, cy - r * Hole, across * Hole, across * Hole);
        foreach (var slice in slices)
        {
            if (slice.Share <= 0) continue;
            double turn = slice.Share * 2 * Math.PI;
            if (_chart.Ring) RingSlice(cx, cy, r, angle, turn, slice.Share > 0.9999 ? null : new PdfPen(PdfColor.White, Math.Min(1, across / 60)), slice.Color);
            else if (slice.Share > 0.9999) g.DrawEllipse(null, slice.Color, cx - r, cy - r, across, across);
            else g.DrawPath(new PdfPen(PdfColor.White, Math.Min(1, across / 60)), slice.Color, p =>
            {
                p.MoveTo(cx, cy).LineTo(cx + r * Math.Cos(angle), cy + r * Math.Sin(angle));
                int parts = (int)Math.Ceiling(turn / (Math.PI / 2));
                double one = turn / parts, k = 4.0 / 3 * Math.Tan(one / 4) * r;
                for (int i = 0; i < parts; i++)
                {
                    double a = angle + i * one, b = a + one;
                    p.CurveTo(cx + r * Math.Cos(a) - k * Math.Sin(a), cy + r * Math.Sin(a) + k * Math.Cos(a), cx + r * Math.Cos(b) + k * Math.Sin(b), cy + r * Math.Sin(b) - k * Math.Cos(b), cx + r * Math.Cos(b), cy + r * Math.Sin(b));
                }
                p.Close();
            });
            // The share stands in the slice where a circle as wide as the text has room between its two sides.
            string text = Percent(slice.Share);
            double from = _chart.Ring ? r * (1 + Hole) / 2 : slice.Share > 0.9999 ? 0 : r * 0.66, half = Wide(text) / 2 + 2;
            if (!bare && (_chart.Ring ? FitsRing(text, r, turn) : (turn >= Math.PI || from * Math.Sin(turn / 2) >= half) && half < r * 0.32)) Put(text, cx + from * Math.Cos(angle + turn / 2), cy + from * Math.Sin(angle + turn / 2), On(slice.Color), 0.5);
            angle += turn;
        }
        int negative = _series[0].Values.Count(v => v < 0);
        if (negative > 0) _said.Add($"{(negative == 1 ? "a value is" : negative + " values are")} below 0 and cannot be a slice; the shares are of the others. A bar chart shows such values");
        if (bare) return;
        if (_chart.Ring) TotalInside(cx, cy, r);

        // The names, with their values and shares in two columns at the right.
        // Without an axis there is no line that could say "x 1,000,000": the values are written in full up to 10^15.
        double most = slices.Max(s => Math.Abs(s.Value));
        var plain = new ChartScale();
        var texts = slices.ConvertAll(s => _chart.Format is null && most is >= 1e15 or (< 0.001 and > 0) ? ChartNumbers.Given(s.Given, "G3", _culture) : ValueText(s.Given, plain));
        double left = beside ? across + 18 : 0, y = beside ? top + Math.Max(0, (room - slices.Count * row) / 2) : top + across + 8;
        double shares = slices.Max(s => Wide(Percent(s.Share))), values = texts.Max(Wide);
        if (W - left - 14 - shares - values - 20 < 60) (values, texts) = (0, texts.ConvertAll(_ => "")); // the share is what a pie is for
        double nameRoom = Math.Min(W - left - 14 - shares - (values > 0 ? values + 14 : 0) - 12, slices.Max(s => Wide(s.Name)));
        double valuesEnd = left + 14 + nameRoom + (values > 0 ? values + 14 : 0), sharesEnd = valuesEnd + 12 + shares;
        int shown = Math.Min(slices.Count, Math.Max(1, (int)((H - y) / _line)));
        row = Math.Min(row, (H - y) / shown);
        if (shown < slices.Count) _said.Add($"{slices.Count - shown} of its {slices.Count} names are not shown. Give it more height");
        for (int i = 0; i < shown; i++, y += row)
        {
            double middle = y + row / 2;
            if (slices[i].Share > 0) g.DrawRectangle(null, slices[i].Color, left, middle - 4, 8, 8);
            Put(Wrap(slices[i].Name, _text, nameRoom + 0.01, 1).FirstOrDefault() ?? "", left + 14, middle, _area.TextColor);
            Put(texts[i], valuesEnd, middle, _area.TextColor, 1);
            Put(Percent(slices[i].Share), sharesEnd, middle, _area.TextColor, 1);
        }
    }

    /// <summary>White or black, whichever is easier to read on a colour: 4.5 to 1 or more on any.</summary>
    private static PdfColor On(PdfColor c)
    {
        static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B) > 0.179 ? PdfColor.Black : PdfColor.White;
    }
}

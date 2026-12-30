namespace NuxPdf.Charts;

// Bars that run to the right.
internal sealed partial class ChartPainter
{
    private void Rows(double top, double H, bool bare)
    {
        var g = _g!;
        var names = Names();
        int most = Math.Clamp((int)(W / 90), 2, 8);
        var scale = Ranged ? RangedScale(most) : ScaleFor(most);
        double noteAt = top;
        if (!bare) top += Noted(scale) ? _line + 2 : 0;
        if (!bare && H - _line - 6 - top < 12) { TooLow(H); WithoutText(noteAt, H); return; }
        if (!bare) Note(scale, noteAt);
        bool valued = !bare && !Stacks && !Overdrawn && Math.Min(24, (H - top) / _count * 0.72 / _series.Count) >= _text.Size * 0.95;
        double bottom = bare || valued ? H : H - _line - 6, band = (bottom - top) / _count;
        int lines = Math.Max(1, (int)((band - 1) / _line)), every = 1;
        // The first name of very narrow bars is moved down into the chart, so the next one is further away.
        if (!bare && band < _line * 1.1) every = (int)Math.Ceiling((_line * 1.1 + Math.Max(0, (_line - band) / 2)) / band);
        double nameRoom = bare ? 0 : Math.Min(names.Max(n => Wide(FullName(n))), W * 0.4);
        double left = nameRoom + (bare ? 0 : 6);
        int side = Stacks ? 1 : _series.Count;
        // The widest value has its room at the end of its bar, on both sides where some are below 0.
        double beside = valued ? _series.Max(s => Enumerable.Range(0, _count).Max(i => double.IsNaN(s.Values[i]) ? 0 : Wide(ValueText(s.At(i), scale)))) + 5 : 0;
        // With a range the room is that of the numbers of the axis and two digits more, also where no value is shown.
        double kept = Ranged && !bare ? scale.Texts.Max(Wide) + Wide("00") + 5 : 0;
        if (kept > (W - left) * 0.35) kept = 0;
        if (Ranged ? beside > kept : beside > (W - left) * 0.35) (valued, beside, bottom, band) = (false, 0, H - _line - 6, (H - _line - 6 - top) / _count);
        if (kept > 0) beside = kept;
        if (bare || valued) Filled(scale);
        double thick = Math.Min(24, band * 0.72 / side);
        // Half of a number at each end of the axis, as far as that leaves room for the bars.
        double Half(string text) => bare || valued ? 0 : Math.Min(Wide(text) / 2, (W - left) * 0.35);
        double right = W - Math.Max(Half(scale.Texts[^1]), scale.To > 0 ? beside : 0), start = left + (scale.From < 0 ? Math.Max(beside, Half(scale.Texts[0])) : 0);
        double Place(double divided) => start + (divided - scale.From) / (scale.To - scale.From) * (right - start);
        double X(double v) => Place(Math.Clamp(scale.Divided(v), scale.From, scale.To));
        double zero = Place(Math.Clamp(0, scale.From, scale.To));
        if (!bare && !valued)
        {
            double end = double.NegativeInfinity;
            for (int i = 0; i < scale.Ticks.Length; i++)
            {
                double x = Place(scale.Ticks[i]), wide = Wide(scale.Texts[i]);
                g.DrawLine(new PdfPen(Grid, 0.5), x, top, x, bottom);
                if (x - wide / 2 < Math.Max(end + 6, -0.5) || x + wide / 2 > W + 0.5) continue; // the next one may have room
                Put(scale.Texts[i], x, bottom + 4 + _line / 2, Muted, 0.5);
                end = x + wide / 2;
            }
        }
        if (!valued) NoteHidden(right - start);
        for (int i = 0; i < _count; i++)
        {
            double middle = top + band * (i + 0.5), y = middle - thick * side / 2, more = zero, less = zero;
            if (!bare && i % every == 0)
            {
                var name = Wrap(FullName(names[i]), _text, nameRoom + 0.01, lines);
                for (int k = 0; k < name.Count; k++) Put(name[k], left - 6, Math.Max(middle, top + _line / 2) + (k - (name.Count - 1) / 2.0) * _line, _area.TextColor, 1);
            }
            for (int s = 0; s < _series.Count; s++)
            {
                double v = _series[s].Values[i];
                if (double.IsNaN(v)) continue;
                double far = X(v), wide = Math.Abs(far - zero);
                if (Stacks)
                {
                    if (wide < 0.01) continue;
                    double x = v < 0 ? less - wide : more, gap = Math.Min(0.75, wide / 3);
                    if (v < 0) less -= wide; else more += wide;
                    g.DrawRectangle(null, Color(s), x + (v < 0 ? 0 : gap), y, wide - gap, thick);
                    string text = ValueText(_series[s].At(i), scale);
                    if (!bare && thick > _text.Size && Wide(text) <= wide - 4 && !Targets.Exists(t => Math.Abs(X(t.Value) - x - wide / 2) < Wide(text) / 2 + 2)) Put(text, x + wide / 2, middle, On(Color(s)), 0.5);
                    continue;
                }
                double gapped = side > 1 && thick > 3 ? 0.75 : 0;
                if (v != 0) g.DrawRectangle(null, Color(s), Math.Min(far, zero), y + s * thick + gapped / 2, Math.Max(0.4, wide), thick - gapped);
                if (valued) Put(ValueText(_series[s].At(i), scale), far + (Below(v, scale) ? -3 : 3), y + (s + 0.5) * thick, _area.TextColor, Below(v, scale) ? 1 : 0);
            }
        }
        g.DrawLine(new PdfPen(Axis, 0.75), zero, top, zero, bottom);
        for (int i = 0; i < Targets.Count; i++) TargetLine(X(Targets[i].Value), top, X(Targets[i].Value), bottom, i, true);
        if (every > 1) _said.Add($"{_count - ((_count - 1) / every + 1)} of its {_count} names are not shown. It needs a height of {Number(Math.Ceiling(top + _count * RowHeight + _line + 8))} points, or fewer names");
    }

    private static string FullName((string Text, string Above) n) => n.Above == "" ? n.Text : n.Text + " " + n.Above;
}

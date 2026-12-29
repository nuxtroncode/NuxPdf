namespace NuxPdf.Charts;

// A pie with a hole, and the total in it (NUXPDF-232).
internal sealed partial class ChartPainter
{
    private const double Hole = 0.6; // of the radius

    /// <summary>The part of a ring from one angle on, or all of it.</summary>
    private void RingSlice(double cx, double cy, double r, double angle, double turn, PdfPen? pen, PdfColor color) => _g!.DrawPath(pen, color, p =>
    {
        double hole = r * Hole, end = angle + turn;
        p.MoveTo(cx + r * Math.Cos(angle), cy + r * Math.Sin(angle));
        Arc(r, angle, turn);
        p.LineTo(cx + hole * Math.Cos(end), cy + hole * Math.Sin(end));
        Arc(hole, end, -turn);
        p.Close();

        void Arc(double radius, double from, double by)
        {
            int parts = (int)Math.Ceiling(Math.Abs(by) / (Math.PI / 2));
            double one = by / parts, k = 4.0 / 3 * Math.Tan(one / 4) * radius;
            for (int i = 0; i < parts; i++)
            {
                double a = from + i * one, b = a + one;
                p.CurveTo(cx + radius * Math.Cos(a) - k * Math.Sin(a), cy + radius * Math.Sin(a) + k * Math.Cos(a), cx + radius * Math.Cos(b) + k * Math.Sin(b), cy + radius * Math.Sin(b) - k * Math.Cos(b), cx + radius * Math.Cos(b), cy + radius * Math.Sin(b));
            }
        }
    });

    /// <summary>Whether a share has room in its part of a ring: all four corners of the text, and what is nearest to the middle, are inside.</summary>
    private bool FitsRing(string text, double r, double turn)
    {
        double half = Wide(text) / 2 + 1, high = _text.Size * 0.38 + 1, mid = r * (1 + Hole) / 2;
        // At any angle: the box is within a circle around its middle.
        double around = Math.Sqrt(half * half + high * high);
        return around <= r * (1 - Hole) / 2 && (turn >= Math.PI || mid * Math.Sin(turn / 2) >= around);
    }

    /// <summary>The sum of the slices, or null where it would not be the total: a value below 0 is no slice.</summary>
    private object? Total() => _series[0].Values.Any(v => v < 0) || ChartSum.Of(Enumerable.Range(0, _count).Where(i => _series[0].Values[i] > 0).Select(_series[0].At)) is var sum && !double.IsFinite(sum.Value) ? null : sum.Number;

    private void TotalInside(double cx, double cy, double r)
    {
        if (Total() is not { } total) { _said.Add("the total is not in the middle of the ring, as it would not be that of all values"); return; }
        string text = _chart.Format is null && ChartLabels.Number(total) is >= 1e15 or (< 0.001 and > 0) ? ChartNumbers.Given(total, "G3", _culture) : ValueText(total, new ChartScale());
        for (double size = Math.Min(_bold.Size * 1.5, r * Hole * 0.6); ; size -= 0.5)
        {
            size = Math.Max(size, _text.Size);
            var font = _bold.At(size);
            double half = font.MeasureWidth(text) / 2 + 2, high = size * 0.4, hole = r * Hole;
            if (half * half + high * high <= hole * hole) { _g!.DrawString(text, font, _area.TextColor, cx - half + 2, cy + size * 0.36); return; }
            if (size <= _text.Size) break;
        }
        _said.Add($"its total, {text}, has no room in the middle of the ring. Make the chart larger, or give a shorter {nameof(_chart.Format)}");
    }
}

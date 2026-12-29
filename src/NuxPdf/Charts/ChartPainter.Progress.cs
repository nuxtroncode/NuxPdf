namespace NuxPdf.Charts;

// A share of a goal, as a bar in one line of text (NUXPDF-233).
internal sealed partial class ChartPainter
{
    private static readonly PdfColor Track = PdfColor.FromHex("#ECECEC");

    private double ProgressHeight() => _text.At(_area.FontSize).LineHeight;

    /// <summary>The share, or null where there is no value or no goal. A sum of 0.1 and its like that misses the goal by its rounding alone has reached it, and no more than that.</summary>
    private double? Done => _series[0].Values is not [var value, var goal] || double.IsNaN(value) || !(goal > 0) ? null : Math.Abs(value / goal - 1) < 1e-9 ? 1 : value == 0 ? 0 : value / goal;

    /// <summary>The share in percent. That of the goal is written when it is reached and not before, and that of nothing only for nothing.</summary>
    private string DoneText
    {
        get
        {
            if (Done is not { } share) return "\u2013";
            string format = _chart.Format ?? "P0";
            string Written(double part) => ChartNumbers.Made(part, format, _culture);
            // A share that was given as one is written as it is in a table.
            string text = share == _series[0].Values[0] && share != 0 ? ChartNumbers.Given(_series[0].At(0), format, _culture) : Written(share), whole = Written(1), none = Written(0);
            if (_chart.Format is null && share is > 0 and < 0.01) return "<" + Written(0.01);
            if (_chart.Format is null && share is > 0.99 and < 1) return ">" + Written(0.99);
            if (share < 1 && text == whole) return "<" + whole;
            if (share > 0 && text == none) return ">" + none;
            // "-0%" as well.
            return share < 0 && Written(-share) == none ? "<" + none : text;
        }
    }

    private void Progress(double H)
    {
        var g = _g!;
        var font = _text.At(Math.Min(_area.FontSize, H * 0.9));
        string text = DoneText;
        // As much room beside each as most need, so that the bars in the rows of a table are as long as each other.
        double wide = Math.Max(font.MeasureWidth(text), font.MeasureWidth(">" + ChartNumbers.Made(0.99, _chart.Format ?? "P0", _culture)));
        bool words = font.Size >= 5 && W >= wide + 30;
        double tip = Math.Min(6, W / 10), room = words ? W - wide - 5 - tip : W - tip, thick = Math.Min(9, H * 0.62), y = (H - thick) / 2;
        if (words) g.DrawString(text, font, _area.TextColor, W - font.MeasureWidth(text), H / 2 + (font.Ascent - font.Descent) / 2);
        else _said.Add($"the percent, {text}, has no room beside its bar. Make it wider{(font.Size < 5 ? " and higher" : "")}");
        double edge = Math.Min(0.5, Math.Min(room, thick) / 4);
        g.DrawRectangle(new PdfPen(Axis, edge), Track, edge / 2, y + edge / 2, room - edge, thick - edge);
        if (Done is not > 0) return;
        g.DrawRectangle(null, Color(0), 0, y, Math.Clamp(Done.Value * room, Math.Min(0.75, room), room), thick);
        // More than the goal: the bar has a point that goes beyond it.
        if (Done > 1) g.DrawPolygon(null, Color(0), (room + tip * 0.15, y), (room + tip, y + thick / 2), (room + tip * 0.15, y + thick));
    }

    private string ProgressWords()
    {
        var (value, goal) = (_series[0].Values[0], _series[0].Values[1]);
        // A share or a percent that was given as one says nothing more than the text does.
        if (Done != null && goal is 1 or 100) return DoneText;
        string Given(int i) => double.IsNaN(_series[0].Values[i]) ? "\u2013" : ChartNumbers.Given(_series[0].At(i), "#,0.####", _culture);
        return double.IsNaN(value) && double.IsNaN(goal) ? DoneText : $"{DoneText} ({Given(0)} / {Given(1)})";
    }
}

namespace NuxPdf.Charts;

// How far bars reach (NUXPDF-232).
internal sealed partial class ChartPainter
{
    /// <summary>
    /// Whether the scale is that of <see cref="Layout.Chart.ValueRange"/>. All charts of one size with the same range then have bars of the same length for the
    /// same value, whether they show an axis or the values: nothing that a bar's length follows from may depend on that.
    /// </summary>
    private bool Ranged => _chart.ValueRange is not null && _chart.Kind is ChartKind.Bar or ChartKind.Waterfall;

    /// <summary>Lets the scale end at the lowest and the highest value, or at 0, and not at a tick beyond them: the longest bar fills the room.</summary>
    private ChartScale Filled(ChartScale scale)
    {
        var (low, high, _) = _ends ??= Ends();
        if (_chart.ValueRange is { } range) (low, high) = (Math.Min(low, range.From), Math.Max(high, range.To));
        (scale.From, scale.To) = (scale.Divided(Math.Min(0, low)), scale.Divided(Math.Max(0, high)));
        if (scale.From == scale.To) scale.To = scale.From + 1;
        return scale;
    }

    /// <summary>The scale of bars with a range: it ends where the range or a value beyond it does, and has the ticks up to there.</summary>
    private ChartScale RangedScale(int most)
    {
        // Three numbers, or else two.
        for (int i = 0; i < 14; i++)
        {
            var scale = Filled(ScaleFor(most + i % 7));
            double little = (scale.To - scale.From) * 1e-9;
            int[] within = [.. Enumerable.Range(0, scale.Ticks.Length).Where(k => scale.Ticks[k] >= scale.From - little && scale.Ticks[k] <= scale.To + little)];
            if (within.Length < (i < 7 ? 3 : 2)) continue;
            (scale.Ticks, scale.Texts) = ([.. within.Select(k => scale.Ticks[k])], [.. within.Select(k => scale.Texts[k])]);
            return scale;
        }
        return ScaleFor(most); // a format with too few decimals for more than one number up to there
    }
}

using System.Globalization;

namespace NuxPdf.Charts;

/// <summary>An axis of values: from, to and the numbers between, all divided by a power of ten where they are very large or small.</summary>
internal sealed class ChartScale
{
    public double From, To, Step;
    public int Power; // the values on the axis are times 10^Power
    public string[] Texts = [];
    public double[] Ticks = [];

    public double Divided(double value) => Divide(value, Power);
    // Not by one power of ten: 10^-320 and 10^308 are both at the edge of what a double holds.
    private static double Divide(double value, int power) => value / Math.Pow(10, power / 2) / Math.Pow(10, power - power / 2);

    /// <summary>The axis with the smallest step, of 1, 2 or 5 times a power of ten, whose ticks have room and texts of their own.</summary>
    /// <param name="low">The lowest value that has to be on the axis.</param>
    /// <param name="high">The highest one.</param>
    /// <param name="fromZero">Whether 0 has to be on it, as for bars; null for an axis of what the values belong to, which starts anywhere.</param>
    /// <param name="most">How many ticks there is room for.</param>
    /// <param name="whole">Whether all values are whole numbers: then no tick is between two.</param>
    /// <param name="format">How the ticks are written, or null for as many decimals as the step needs.</param>
    /// <param name="culture">The culture they are written in.</param>
    public static ChartScale For(double low, double high, bool? fromZero, int most, bool whole, string? format, CultureInfo culture)
    {
        var scale = new ChartScale();
        double largest = Math.Max(Math.Abs(low), Math.Abs(high));
        int exponent = largest == 0 ? 0 : (int)Math.Floor(Math.Log10(largest));
        // From ten million on, and beneath a thousandth, the axis says "x 1,000,000" once.
        if (format == null ? exponent >= 7 || exponent < -3 : exponent is >= 15 or < -15) scale.Power = (int)Math.Floor(exponent / 3.0) * 3;
        (low, high) = (scale.Divided(low), scale.Divided(high));
        if (scale.Power != 0) whole = false;
        // A line may start above 0 only where 0 would press it flat: where it moves by less than a quarter of its height.
        if (fromZero == true || fromZero != null && (low == high || high - low >= 0.25 * Math.Max(Math.Abs(low), Math.Abs(high)))) (low, high) = (Math.Min(low, 0), Math.Max(high, 0));
        if (low == high) high = low + 1;
        double raw = (high - low) / Math.Max(1, most);
        // Numbers of more than fifteen digits are no longer exact: a finer step would write their rounding.
        int power = Math.Max((int)Math.Floor(Math.Log10(raw)), (int)Math.Floor(Math.Log10(Math.Max(Math.Abs(low), Math.Abs(high)))) - 14);
        for (int k = 0; ; k++)
        {
            int digit = (k % 3) switch { 0 => 1, 1 => 2, _ => 5 }, p = power + k / 3;
            double step = Math.Pow(10, p) * digit;
            if (step < raw * (1 - 1e-9) || whole && step < 1) continue;
            long first = (long)Math.Floor(low / step + 1e-9), last = (long)Math.Ceiling(high / step - 1e-9);
            if (last <= first) last = first + 1; // values that are nothing beside the step: an axis has two ends
            if (last - first > most + 1) continue;
            string form = format ?? "N" + Math.Max(0, -p).ToString(CultureInfo.InvariantCulture);
            var ticks = new double[last - first + 1];
            for (int i = 0; i < ticks.Length; i++) ticks[i] = p < 0 ? (first + i) * digit / Math.Pow(10, -p) : (first + i) * step;
            var texts = Array.ConvertAll(ticks, t => Text(t, form, culture));
            // A format with too few decimals would write 0, 0, 1, 1: the step grows until every tick has a text of its own.
            if (k < 60 && texts.Distinct().Count() < texts.Length) continue;
            (scale.Ticks, scale.Texts, scale.Step, scale.From, scale.To) = (ticks, texts, step, ticks[0], ticks[^1]);
            return scale;
        }
    }

    public static string Text(double value, string format, CultureInfo culture) => (value == 0 ? 0 : value).ToString(format, culture);
}

using System.Text;
using NuxPdf.Layout;

namespace NuxPdf.Charts;

// What screen readers read aloud.
internal sealed partial class ChartPainter
{
    // Seven years of five departments, or a year of months in three series. It is read aloud in one piece, for about a minute.
    private const int MostSaid = 40;

    /// <summary>The kind, the title and every value; of more than 40 values the ends and the lowest and highest of each series.</summary>
    public string Describe()
    {
        if (IsOwn) return DescribeOwn();
        var says = new StringBuilder(_chart.Kind switch { ChartKind.Bar => "Bar chart", ChartKind.Line => _chart.Filled ? "Area chart" : "Line chart", _ => _chart.Ring ? "Ring chart" : "Pie chart" });
        if (!string.IsNullOrWhiteSpace(_chart.Title)) says.Append(": ").Append(_chart.Title.Trim().TrimEnd('.'));
        says.Append('.');
        if (Empty) return says.Append(' ').Append(_chart.EmptyText).Append('.').ToString();
        // With its year for each: who listens to one value has not heard the year of the first.
        string? form = !AllDates || _chart.LabelFormat != null ? null : ChartLabels.Unit(_labels.Select(l => ChartLabels.Date(l)!.Value)) switch { 'y' => "yyyy", 'M' => "MMM yyyy", 'd' => "d MMM yyyy", 't' => "d MMM yyyy HH:mm", _ => "d MMM yyyy HH:mm:ss" };
        string Name(int i) => form is null ? FullName(Names()[i]) : ChartLabels.Date(_labels[i])!.Value.ToString(form, _dateCulture);
        string Value(ChartSeries of, int i) => double.IsNaN(of.Values[i]) ? "\u2013" : Said(of.At(i));
        foreach (var series in _series.Concat(Over))
        {
            says.Append(Over.Contains(series) ? " Line " : " ");
            if (series.Name != null) says.Append(series.Name).Append(": ");
            if (_count * (_series.Count + Over.Count) <= MostSaid)
                says.AppendJoin("; ", Enumerable.Range(0, _count).Select(i => $"{Name(i)}: {Value(series, i)}{(_chart.Kind == ChartKind.Pie && series.Values[i] > 0 ? $" ({Percent(Share(series.Values[i]))})" : "")}"));
            else
            {
                var there = Enumerable.Range(0, _count).Where(i => !double.IsNaN(series.Values[i])).ToList();
                if (there.Count == 0) { says.Append(_chart.EmptyText).Append('.'); continue; }
                int low = there.MinBy(i => series.Values[i]), high = there.MaxBy(i => series.Values[i]);
                says.Append($"{there.Count} values from {Name(there[0])}: {Value(series, there[0])} to {Name(there[^1])}: {Value(series, there[^1])}; lowest {Name(low)}: {Value(series, low)}; highest {Name(high)}: {Value(series, high)}");
            }
            says.Append('.');
        }
        foreach (var target in Targets) says.Append($" Target {target.Name}: {Said(TargetNumber(target))}.");
        if (_chart is { Kind: ChartKind.Pie, Ring: true } && Total() is { } total) says.Append($" Total: {Said(total)}.");
        return says.ToString();
    }

    private string Said(object number) =>
        ChartNumbers.Given(number, _chart.Format ?? (Math.Abs(ChartLabels.Number(number)!.Value) is >= 1e15 or (< 0.0001 and > 0) ? "G4" : "#,0.####"), _culture);

    private object TargetNumber(ChartTarget target) => AsValues(target.Value);
    /// <summary>A target or the end of a range, which a program can only give as a double: beside decimals as the decimal it was.</summary>
    private object AsValues(double number) => _series.Concat(Over).Any(s => s.Given?.Any(v => v is decimal) == true) ? ChartNumbers.AsDecimal(number) : number;
}

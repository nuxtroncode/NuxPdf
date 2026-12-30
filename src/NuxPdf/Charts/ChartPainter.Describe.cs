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
        var says = new StringBuilder(_chart.Kind switch { ChartKind.Bar => _words.Bar, ChartKind.Line => _chart.Filled ? _words.Area : _words.Line, _ => _chart.Ring ? _words.Ring : _words.Pie });
        if (!string.IsNullOrWhiteSpace(_chart.Title)) says.Append(": ").Append(_chart.Title.Trim().TrimEnd('.'));
        says.Append('.');
        if (Empty) return says.Append(' ').Append(EmptyText).Append('.').ToString();
        // With its year for each: who listens to one value has not heard the year of the first.
        string? form = !AllDates || _chart.LabelFormat != null ? null : ChartLabels.Unit(_labels.Select(l => ChartLabels.Date(l)!.Value)) switch { 'y' => "yyyy", 'M' => "MMM yyyy", 'd' => "d MMM yyyy", 't' => "d MMM yyyy HH:mm", _ => "d MMM yyyy HH:mm:ss" };
        string Name(int i) => form is null ? FullName(Names()[i]) : ChartLabels.Date(_labels[i])!.Value.ToString(form, _dateCulture);
        string Value(ChartSeries of, int i) => double.IsNaN(of.Values[i]) ? "\u2013" : Said(of.At(i));
        foreach (var series in _series.Concat(Over))
        {
            says.Append(Over.Contains(series) ? $" {_words.OverLine} " : " ");
            if (series.Name != null) says.Append(series.Name).Append(": ");
            if (_count * (_series.Count + Over.Count) <= MostSaid)
                says.AppendJoin("; ", Enumerable.Range(0, _count).Select(i => $"{Name(i)}: {Value(series, i)}{(_chart.Kind == ChartKind.Pie && series.Values[i] > 0 ? $" ({Percent(Share(series.Values[i]))})" : "")}"));
            else
            {
                var there = Enumerable.Range(0, _count).Where(i => !double.IsNaN(series.Values[i])).ToList();
                if (there.Count == 0) { says.Append(EmptyText).Append('.'); continue; }
                int low = there.MinBy(i => series.Values[i]), high = there.MaxBy(i => series.Values[i]);
                string One(int i) => $"{Name(i)}: {Value(series, i)}";
                says.Append(OwnWords.With(_words.ValuesFromTo, there.Count, One(there[0]), One(there[^1]))).Append(OwnWords.With(_words.LowestHighest, One(low), One(high)));
            }
            says.Append('.');
        }
        foreach (var target in Targets) says.Append($" {_words.Target} {target.Name}: {Said(TargetNumber(target))}.");
        if (_chart is { Kind: ChartKind.Pie, Ring: true } && Total() is { } total) says.Append($" {_words.Total}: {Said(total)}.");
        return says.ToString();
    }

    private string Said(object number) =>
        ChartNumbers.Given(number, _chart.Format ?? (Math.Abs(ChartLabels.Number(number)!.Value) is >= 1e15 or (< 0.0001 and > 0) ? "G4" : "#,0.####"), _culture);

    private object TargetNumber(ChartTarget target) => AsValues(target.Value);
    /// <summary>A target or the end of a range, which a program can only give as a double: beside decimals as the decimal it was.</summary>
    private object AsValues(double number) => _series.Concat(Over).Any(s => s.Given?.Any(v => v is decimal) == true) ? ChartNumbers.AsDecimal(number) : number;
}

using System.Text;

namespace NuxPdf.Charts;

// The kinds that have no axis of values with bars or lines on it, and what they share (NUXPDF-233).
internal sealed partial class ChartPainter
{
    private bool IsOwn => _chart.Kind > ChartKind.Pie;
    /// <summary>The color of what is no series: a total, a milestone.</summary>
    private static readonly PdfColor Solid = PdfColor.FromHex("#3F3F3F");

    private bool OwnEmpty => _empty ??= _chart.Tasks is { } tasks ? !tasks.Exists(t => t.Start != null || t.End != null) : !_chart.Series.Exists(s => s.Values.Any(v => !double.IsNaN(v)));
    private bool? _empty;

    private double OwnHeight()
    {
        if (_chart.Kind == ChartKind.Progress) return ProgressHeight();
        if (Bare(double.PositiveInfinity)) return W * 0.5;
        if (InRows && !OwnEmpty) return (First == 0 ? Title(false) : 0) + PartHeight;
        return Title(false) + (OwnEmpty ? 60 : WaterfallHeight());
    }

    private void DrawOwn(double H)
    {
        if (_chart.Kind == ChartKind.Progress) { Progress(H); return; }
        // A chart of one or two rows is so low by itself, and has its text.
        bool bare = Bare(H) && (W < 100 || H < OwnHeight() - 0.01);
        double y = bare || First > 0 ? 0 : Title(true);
        if (OwnEmpty) NoData(y, H, bare);
        else if (_chart.Kind == ChartKind.Gantt) Gantt(y, H, bare);
        else if (_chart.Kind == ChartKind.HeatMap) HeatMap(y, H, bare);
        else Waterfall(y, H, bare);
    }

    private string DescribeOwn()
    {
        if (_chart.Kind == ChartKind.Progress) return ProgressWords();
        var says = new StringBuilder(_chart.Kind switch { ChartKind.Gantt => "Gantt chart", ChartKind.HeatMap => "Heat map", _ => "Waterfall chart" });
        if (!string.IsNullOrWhiteSpace(_chart.Title)) says.Append(": ").Append(_chart.Title.Trim().TrimEnd('.'));
        says.Append(". ");
        return says.Append(OwnEmpty ? _chart.EmptyText : _chart.Kind switch { ChartKind.Gantt => GanttWords(), ChartKind.HeatMap => HeatWords(), _ => WaterfallWords() }).Append('.').ToString();
    }

    /// <summary>The form in which a date is read aloud: with its year, as who listens to one has not heard that of the first.</summary>
    private static string Spoken(char unit) => unit switch { 'y' => "yyyy", 'M' => "MMM yyyy", 'd' => "d MMM yyyy", 't' => "d MMM yyyy HH:mm", _ => "d MMM yyyy HH:mm:ss" };

    /// <summary>The name of a row, beside it, where it has room beneath the one before. That of the first and the last is moved in where the row is lower than a line.</summary>
    /// <param name="text">The name.</param>
    /// <param name="x">Where it ends, or with <paramref name="align"/> 0, where it begins.</param>
    /// <param name="room">How wide it can be.</param>
    /// <param name="middle">The middle of the row.</param>
    /// <param name="row">The height of the row.</param>
    /// <param name="top">Where the first row begins.</param>
    /// <param name="bottom">Where the last row ends.</param>
    /// <param name="end">Where the name before ends; then where this one does.</param>
    /// <param name="align">1 for names that end at one line, 0 for names that begin at one.</param>
    /// <returns>False where it has no room and is left out.</returns>
    private bool RowName(string text, double x, double room, double middle, double row, double top, double bottom, ref double end, double align)
    {
        var lines = Wrap(text, _text, room, Math.Max(1, (int)((row - 1) / _line)), note: false);
        double half = Math.Max(1, lines.Count) * _line / 2;
        middle = Math.Max(top + half, Math.Min(bottom - half, middle));
        if (middle - half < end - 0.01) return false;
        if (!Whole(text, room, Math.Max(1, (int)((row - 1) / _line)))) _cut.Add(text);
        for (int k = 0; k < lines.Count; k++) Put(lines[k], x, middle + (k - (lines.Count - 1) / 2.0) * _line, _area.TextColor, align);
        end = middle + half;
        return true;
    }
}

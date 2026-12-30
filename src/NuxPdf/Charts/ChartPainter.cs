using System.Globalization;
using System.Text;
using NuxPdf.Layout;

namespace NuxPdf.Charts;

/// <summary>
/// Works out the places of a chart and draws it. Without graphics it only says the height and the description. One is made for each of these and
/// used once: what it finds out is in it and not in the chart, which several threads may draw.
/// </summary>
internal sealed partial class ChartPainter
{
    // Checked by calculation: 3 to 1 or more on white, apart for people with each kind of color blindness, and apart in grey.
    private static readonly PdfColor[] Palette = [.. new[] { "#2864BB", "#D38000", "#5F237D", "#A56A8F", "#5F1500", "#385A37" }.Select(PdfColor.FromHex)];
    private static readonly PdfColor Muted = PdfColor.FromHex("#595959"), Grid = PdfColor.FromHex("#DEDEDE"), Axis = PdfColor.FromHex("#7F7F7F"), Rest = PdfColor.FromHex("#465656");
    private const double Apart = 4, MostThick = 44;

    private readonly Chart _chart;
    private readonly ChartArea _area;
    private readonly PdfGraphics? _g;
    private readonly CultureInfo _culture, _dateCulture;
    private readonly OwnWords _words;
    private readonly bool _inEnglish;
    private readonly PdfFont _text, _bold;
    private readonly double _line, W;
    private readonly List<ChartSeries> _series;
    private readonly int _count;
    private readonly List<object?> _labels;
    private readonly HashSet<string> _cut = [];
    private readonly List<string> _said = [];

    /// <param name="chart">The chart.</param>
    /// <param name="area">The room for it, and the language of the document.</param>
    /// <param name="g">What it is drawn on, if it is drawn.</param>
    /// <param name="inEnglish">For a description that is marked as English: its numbers and dates are written the English way too, or an English voice would read "59.256" as a little more than 59.</param>
    public ChartPainter(Chart chart, ChartArea area, PdfGraphics? g, bool inEnglish = false)
    {
        _words = OwnWords.For(area.Language);
        (_chart, _area, _g, W, _culture) = (chart, area, g, area.Width, Specific(chart.Culture ?? CultureOf(area.Language)));
        if (inEnglish && _culture.TwoLetterISOLanguageName is not ("en" or "iv")) (_culture, _inEnglish) = (English(_culture), true);
        // As the text of a paragraph, with the fonts of the family for the characters it lacks.
        PdfFont Font(double size, bool bold) => new ResolvedStyle(area.Font, size, area.TextColor, bold, false, false).ToFont();
        _text = Font(Math.Clamp(area.FontSize * 0.82, 6, 11), false);
        _bold = Font(Math.Clamp(area.FontSize, 6, 14), true);
        _line = _text.Size * 1.25;
        (_series, _count) = (chart.Series, chart.Labels.Count);
        _labels = ChartLabels.OnOneClock(chart.Labels);
        _dateCulture = (_inEnglish ? null : area.Rows?.DateCulture) ?? ChartLabels.CultureFor(InRows ? RowDates() : _labels, _culture);
        if (chart.Kind == ChartKind.Waterfall) (_series, _count) = ([Steps()], _names!.Length);
    }

    /// <summary>
    /// English where the document names no language, or none that .NET knows. A program that runs without the data of cultures (InvariantGlobalization)
    /// knows not even that one.
    /// </summary>
    private static CultureInfo CultureOf(string? language)
    {
        foreach (string? name in new[] { language, "en-US" })
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            try { return CultureInfo.GetCultureInfo(name); }
            catch (CultureNotFoundException) { }
        }
        return CultureInfo.InvariantCulture;
    }

    /// <summary>English, with the money of another culture: 1.200 € are €1,200 and not $1,200.</summary>
    private static CultureInfo English(CultureInfo other)
    {
        var its = (CultureInfo)CultureOf("en-US").Clone();
        (its.NumberFormat.CurrencySymbol, its.NumberFormat.CurrencyDecimalDigits) = (other.NumberFormat.CurrencySymbol, other.NumberFormat.CurrencyDecimalDigits);
        return its;
    }

    /// <summary>The usual country of a language that was given without one: "de" alone has no currency. Not as the computer is set up.</summary>
    private static CultureInfo Specific(CultureInfo culture)
    {
        if (!culture.IsNeutralCulture) return culture;
        try { return CultureInfo.GetCultureInfo(CultureInfo.CreateSpecificCulture(culture.Name).Name); }
        catch (CultureNotFoundException) { return culture; }
    }

    private string EmptyText => _chart.OwnEmptyText ?? _words.NoData;
    private bool Empty => !_series.Concat(Over).Any(s => s.Values.Any(v => !double.IsNaN(v)));
    private PdfColor Color(int i) => _chart.Colors is { } own ? own[i % own.Count] : Palette[i % Palette.Length];
    /// <summary>In less room than this no text can be read: only the bars, the line or the pie are drawn.</summary>
    private bool Bare(double height) => W < 100 || height < 56;

    // ---- text ------------------------------------------------------------------------------------------------------

    private double Wide(string text) => _text.MeasureWidth(text);
    private void Put(string text, double x, double middle, PdfColor color, double align = 0) => _g?.DrawString(text, _text, color, x - align * Wide(text), middle + _text.Size * 0.36);

    /// <summary>The text on so many lines at most, broken at spaces and between Chinese and Japanese characters, as a paragraph is; what has no room is cut, with three dots, and noted.</summary>
    private List<string> Wrap(string text, PdfFont font, double width, int most, bool note = true)
    {
        var lines = new List<string>();
        string line = "";
        var words = LineBreaks.Parts(text);
        bool cut = false;
        for (int n = 0; n < words.Count; n++)
        {
            string word = line.Length == 0 ? words[n].TrimStart(' ') : words[n], longer = line + word;
            if (font.MeasureWidth(longer) <= width) { line = longer; continue; }
            // Words that a space holds together are taken apart where they have no room on a line of their own.
            if (line.Length == 0 && word.IndexOf(' ') is > 0 and var space)
            {
                words[n] = word[..space];
                words.Insert(n-- + 1, word[space..]);
                continue;
            }
            if (lines.Count == most - 1) { line = longer; cut = true; break; }
            if (line.Length > 0) { lines.Add(line); line = ""; n--; continue; }
            line = word; cut = true; break; // one word is wider than the room
        }
        if (cut)
        {
            var parts = StringInfo.ParseCombiningCharacters(line);
            string Cut(int keep) => line[..(keep < parts.Length ? parts[keep] : line.Length)].TrimEnd() + "\u2026";
            bool Fits(int keep) => font.MeasureWidth(Cut(keep)) <= width;
            // As many letters as have room. No more of a very long text is measured than about twice that.
            int fit = 0, over = 1;
            while (over <= parts.Length && Fits(over)) (fit, over) = (over, over * 2);
            over = Math.Min(over, parts.Length + 1);
            while (over - fit > 1) if ((fit + over) / 2 is var half && Fits(half)) fit = half; else over = half;
            line = fit == 0 ? "" : Cut(fit);
            if (note) _cut.Add(text);
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }

    private bool Whole(string text, double width, int most)
    {
        var lines = Wrap(text, _text, width, most, note: false);
        return !(lines.Count > 0 && lines[^1].EndsWith('\u2026') && !text.EndsWith('\u2026')) && (lines.Count > 0 || string.IsNullOrWhiteSpace(text));
    }

    private double Title(bool draw)
    {
        double y = 0;
        if (!string.IsNullOrWhiteSpace(_chart.Title))
            foreach (string line in Wrap(_chart.Title, _bold, W, 3, draw))
            {
                if (draw) _g!.DrawString(line, _bold, _area.TextColor, _area.FromRight ? W - _bold.MeasureWidth(line) : 0, y + _bold.Size);
                y += _bold.Size * 1.3;
            }
        return y > 0 ? y + 3 : 0;
    }

    private double Legend(double y, bool draw)
    {
        var keys = Keys();
        if (keys.Count == 0) return y;
        double x = 0;
        foreach (var key in keys)
        {
            string name = Wrap(key.Name, _text, W - 20, 1, draw).FirstOrDefault() ?? "";
            double wide = 20 + Wide(name);
            if (x > 0 && x + wide > W) { x = 0; y += _line; }
            if (draw)
            {
                double middle = y + _line / 2;
                Key(key, x, middle);
                Put(name, x + 20, middle, _area.TextColor);
            }
            x += wide + 14;
        }
        return y + _line + 4;
    }

    // ---- the whole --------------------------------------------------------------------------------------------------

    public double NaturalHeight()
    {
        if (IsOwn) return OwnHeight();
        if (Bare(double.PositiveInfinity)) return W * 0.5;
        double top = Legend(Title(false), false), plot = Math.Clamp(W * 0.42, 100, 240);
        if (Empty) return Title(false) + 60;
        if (_chart.Kind == ChartKind.Pie)
        {
            int rows = Slices().Count;
            return PieBeside ? Title(false) + Math.Max(Math.Min(W * 0.32, 160), rows * _line * 1.25) : Title(false) + Math.Min(W * 0.7, 150) + 8 + rows * _line * 1.25;
        }
        if (IsHorizontal) return top + _count * RowHeight + _line + 8;
        return top + plot + 2 * _line;
    }

    /// <summary>Draws the chart, and says what is not shown in it, or null when all is.</summary>
    public string? Draw()
    {
        double H = _area.Height;
        if (_g is null || !(W > 0) || !(H > 0)) return null;
        if (IsOwn) { DrawOwn(H); return Message(); }
        bool bare = Bare(H);
        double y = bare ? 0 : Title(true);
        if (Empty) NoData(y, H, bare);
        else if (_chart.Kind == ChartKind.Pie) Pie(y, H, bare);
        else
        {
            if (!bare && H - Legend(y, false) < 2 * _line) { TooLow(H); bare = true; }
            if (!bare) y = Legend(y, true);
            // The names and the title leave no height: the shapes are drawn with what there is, and the warning says so.
            if (!bare && H - y < 3.5 * _line) { TooLow(H); bare = true; }
            if (bare) WithoutText(y, H); else if (IsHorizontal) Rows(y, H, false); else Upright(y, H, false);
        }
        int colours = _chart.Colors?.Count ?? Palette.Length, need = Empty ? 0 : _chart.Kind == ChartKind.Pie ? Slices().Count(s => s.Share > 0 && s.Color != Rest) : _series.Count + Over.Count;
        if (need > colours)
            _said.Add(_chart.Colors is null ? $"it has {need} series, and more than {colours} cannot be told apart by their colors. Make two charts of it"
                : $"it has {need} {(_chart.Kind == ChartKind.Pie ? "slices" : "series")} and {colours} color{(colours == 1 ? "" : "s")}, so some look the same. Give {nameof(Chart.Colors)} more of them");
        if (Targets.Count > 3 && !Empty) _said.Add($"it has {Targets.Count} targets, and more than 3 cannot be told apart by their dashes");
        return Message();
    }

    private void NoData(double y, double H, bool bare)
    {
        _g!.DrawRectangle(new PdfPen(Grid, 0.75), null, 0.5, y, W - 1, Math.Max(1, H - y - 1));
        if (!bare) Put(Wrap(EmptyText, _text, W - 8, 1).FirstOrDefault() ?? "", W / 2, y + (H - y) / 2, Muted, 0.5);
    }

    /// <summary>What is not shown in the chart, or null when all is.</summary>
    private string? Message()
    {
        if (_cut.Count > 0) _said.Add($"{(_cut.Count == 1 ? "a text was" : _cut.Count + " texts were")} cut for want of room, the first \"{Shown(_cut.First())}\". Make the chart wider or higher, or the names shorter");
        return _said.Count == 0 ? null : $"{(string.IsNullOrWhiteSpace(_chart.Title) ? "A chart without a title" : $"The chart \"{Shown(_chart.Title)}\"")}: {string.Join("; ", _said)}.";
    }

    private void TooLow(double H) { if (!_low) _said.Add($"it is {Number(H)} points high, and its title, legend and names leave no room for the values. Give it more height"); _low = true; }
    private bool _low;

    private static string Shown(string text) => text.Length <= 40 ? text : text[..(char.IsHighSurrogate(text[39]) ? 39 : 40)] + "...";
    private static string Number(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}

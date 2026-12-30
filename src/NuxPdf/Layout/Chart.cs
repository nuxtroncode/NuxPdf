using System.Globalization;
using NuxPdf.Charts;

namespace NuxPdf.Layout;

/// <summary>
/// A bar chart, a line chart, a pie, a waterfall, a Gantt chart, a heat map or a progress bar, made from the objects of a program. <see cref="BlockContainer.AddBarChart{T}"/>,
/// <see cref="BlockContainer.AddLineChart{T}"/>, <see cref="BlockContainer.AddPieChart{T}"/>, <see cref="BlockContainer.AddWaterfallChart{T}"/>,
/// <see cref="BlockContainer.AddGanttChart{T}"/>, <see cref="BlockContainer.AddHeatMap{T}"/> and <see cref="BlockContainer.AddProgressBar"/> make one and add it. The axis, the numbers, the names, the colors and the legend need no settings; the properties
/// change what is not wanted as it is. One that means nothing for a kind of chart makes no difference there.
/// </summary>
/// <remarks>
/// A chart is drawn as shapes and text, not as a picture, on the paper as it is: its colors are made for a white or very light one. What had no room
/// in it, such as a long name, is in <see cref="Document.Warnings"/> (<see cref="LayoutWarningKind.ChartIncomplete"/>). Lower than 56 points
/// or narrower than 100 it is the bars, the line, the pie or the cells alone, without a text. A progress bar is made for one line and has its percent there.
/// </remarks>
public abstract partial class Chart : Block
{
    private protected Chart(ChartKind kind, string? title) => (Kind, Title) = (kind, title);

    /// <summary>The line above the chart, or null for none. Say in it what the values are: "Sales in 2027, in euros".</summary>
    public string? Title { get; set; }
    /// <summary>What the values are, such as "EUR": a small line above their axis. Null, as it is unless it is set, for none. A pie does not show it.</summary>
    public string? ValueTitle { get; set; }
    /// <summary>
    /// How the values are written, as a format of .NET: "C0" for money, "P0" for shares, "0.0" for one decimal. Null, as it is unless it is
    /// set, for as many decimals as the values need to have three digits, so 12.5 stays and 1,234.5 is written 1,235. From ten million on, and
    /// below a thousandth, the axis is then written in millions or thousandths, for example, and says so. In a progress bar it is the format of the share, "P0" there.
    /// </summary>
    /// <exception cref="ArgumentException">The value is no format for a number, has more than the format in it, as "{0:N0}" has, or more than 99 decimals.</exception>
    public string? Format
    {
        get => _format;
        set => _format = value is null || IsAlone(value) && Fits(value, 1.5) && HasDigit(value) ? value
            : throw new ArgumentException($"\"{value}\" is not a format for the values of a chart, which are numbers with decimals. Give the format alone, such as \"N0\", \"C2\" or \"0.0\": for \"{{0:N0}}\" that is \"N0\".", nameof(value));
    }
    private string? _format;
    /// <summary>
    /// How the dates or numbers that the values belong to are written, such as "MMM yyyy". Null, as it is unless it is set, lets the chart
    /// choose: "Jan" with the year beneath it, for example. A label that is a text stays as it is. In a Gantt chart it is for the dates, and in a heat map for the dates of its
    /// columns and rows, or where it has none for their numbers.
    /// </summary>
    /// <exception cref="ArgumentException">The labels of the chart cannot be written in this format, or it has more than the format in it, as "{0:MMM yyyy}" has.</exception>
    public string? LabelFormat
    {
        get => _labelFormat;
        set
        {
            object? label = FormattedLabel;
            if (value != null && (!IsAlone(value) || label != null && !Fits(value, label) || ChartLabels.Number(label) != null && !HasDigit(value)))
                throw new ArgumentException($"\"{value}\" is not a format for the labels of this chart{(label is null ? "" : $", which are of the type {label.GetType().Name}")}. Give the format alone, such as \"MMM yyyy\" for dates or \"N0\" for numbers: for \"{{0:N0}}\" that is \"N0\".", nameof(value));
            _labelFormat = value;
        }
    }
    private string? _labelFormat;
    /// <summary>One of the labels that <see cref="LabelFormat"/> is for, or null where there is none.</summary>
    internal virtual object? FormattedLabel => Labels.Find(static one => one is IFormattable);
    /// <summary>
    /// How numbers and dates are written: <c>CultureInfo.GetCultureInfo("de-DE")</c>. Null, as it is unless it is set, for the language of the
    /// document (<see cref="Document.Language"/>). The culture of the computer makes no difference.
    /// A language without a country is taken with the one that .NET names for it: "de" as "de-DE", with euros.
    /// </summary>
    public CultureInfo? Culture { get; set; }
    /// <summary>
    /// The colors of the series, or of the slices of a pie, in their order. Null, as it is unless it is set, for six that people with color
    /// blindness can tell apart too. With fewer colors than series they begin again. Those of a waterfall are for up, down and totals, and that of a progress bar or
    /// a Gantt chart is the first; what the list leaves out stays as it is. Of a heat map the last is that of the highest value, and with values below 0 the first that of the lowest.
    /// </summary>
    /// <exception cref="ArgumentException">The list is empty.</exception>
    public IReadOnlyList<PdfColor>? Colors
    {
        get => _colors;
        set => _colors = value is null ? null : value.Count > 0 ? Array.AsReadOnly(value.ToArray()) : throw new ArgumentException("There is no color in the list. Give one or more, or null for the usual ones.", nameof(value));
    }
    private IReadOnlyList<PdfColor>? _colors;
    /// <summary>Whether the bars of several series stand on each other, and not side by side, and whether the areas of a line chart that is <see cref="Filled"/> do. It
    /// is false unless it is set. Lines without areas and a pie pass over it.</summary>
    public bool Stacked { get; set; }
    /// <summary>
    /// Whether the bars run from left to right, with their names beside them. Null, as it is unless it is set, does that where the names have no room beneath
    /// upright bars. A line chart and a pie pass over it, and bars with a line over them (<see cref="Chart{T}.AddLine"/>) are always upright.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value is true, and the chart has a line over its bars.</exception>
    public bool? Horizontal
    {
        get => _horizontal;
        set => _horizontal = value != true || Lines.Count == 0 ? value : throw new InvalidOperationException(LineNeedsUpright);
    }
    private bool? _horizontal;
    private protected const string LineNeedsUpright = "A line over bars needs upright bars. Leave Horizontal out, or add the values with AddSeries, as bars of their own.";
    /// <summary>
    /// Whether the room between the lines of a line chart and 0 is filled. It is false unless it is set. The axis then has 0 on it. Together with <see cref="Stacked"/> the
    /// areas are added up, and the upper edge is the sum: a value that is missing counts as 0 there. Bars and a pie pass over it.
    /// </summary>
    public bool Filled { get; set; }
    /// <summary>Whether a pie is a ring, with the total of its values in the middle. It is false unless it is set. Bars and lines pass over it.</summary>
    public bool Ring { get; set; }
    /// <summary>
    /// The values that the axis, or the longest bar, reaches at least, from the lower to the higher, so that several charts can be compared: give those in the rows of a table the
    /// same, <c>chart.ValueRange = (0, 200)</c>. Null, as it is unless it is set, for a scale that suits the values. Where a value is beyond the range, the scale goes on to
    /// it. Bars and areas always start at 0. Bars of one value have the same length in all charts of one size with the same names and the same range,
    /// whether the values stand on the bars or beside an axis. Waterfalls go by the same rules. Of a heat map it is the range of the colors: a value beyond it has the last one.
    /// A pie passes over it.
    /// </summary>
    /// <exception cref="ArgumentException">The first number is not below the second, or one of them is not a number that is finite.</exception>
    public (double From, double To)? ValueRange
    {
        get => _valueRange;
        set => _valueRange = value is not { } range || double.IsFinite(range.From) && double.IsFinite(range.To) && range.From < range.To ? value
            : throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"The range of the values goes from {range.From} to {range.To}. Give two finite numbers, the lower one first."), nameof(value));
    }
    private (double From, double To)? _valueRange;

    /// <summary>What stands in a chart without values: "No data". It is English in every document: set it in one that is not in English.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public string EmptyText { get => OwnEmptyText ?? OwnWords.English.NoData; set => OwnEmptyText = value ?? throw new ArgumentNullException(nameof(value)); }
    internal string? OwnEmptyText { get; private set; }
    /// <summary>
    /// The name of the last slice of a pie with more than six: the five largest stay, and this one holds the others that are above 0, "Other (3)".
    /// It is English in every document: set it in one that is not in English.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public string OtherText { get => OwnOtherText ?? OwnWords.English.Other; set => OwnOtherText = value ?? throw new ArgumentNullException(nameof(value)); }
    internal string? OwnOtherText { get; private set; }

    /// <summary>How wide the chart is in points. When null it is as wide as the room. It is made narrower where the cell, the frame or the page has less room.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0 or not a number.</exception>
    public double? Width { get => _width; set => _width = CheckWidth(value, nameof(value)); }
    private double? _width;
    internal static double? CheckWidth(double? width, string parameter) => width is { } given ? GivenNumber.SizeOrEndless(given, "The width of a chart", parameter) : null;
    /// <summary>
    /// How high the chart is in points, with its title, legend and names. When null, a height that suits its width, and for bars that run to the right one with room for every
    /// name. A progress bar is as high as a line of its text. A Gantt chart and a heat map have room for
    /// each row, and go on over the next pages in the text of a section. Any other is made lower where a page has less room, and when it is null also, by a quarter at most, where the chart could otherwise
    /// not be on a page with the heading that is kept with it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, above 2,147,483,647 or not a number.</exception>
    public double? Height { get => _height; set => _height = CheckHeight(value, nameof(value)); }
    private double? _height;
    internal static double? CheckHeight(double? height, string parameter) => GivenNumber.Size(height, "The height of a chart", parameter);
    internal override bool MakesRoom => Height is null;
    /// <summary>
    /// What screen readers read aloud, and what an RTF file has in place of the chart. When null or blank, that is the kind of chart, its title and
    /// its values, or of more than 40 values the first, the last, the lowest and the highest. Its first words, "Bar chart", are
    /// English. In a document that is not, the description is marked as English, so that a screen reader takes that voice, and has its numbers and dates in English form: better set it there, in the language of the document. A progress bar has no words: "86% (172 / 200)". Each part of a chart that goes over
    /// several pages says which rows it has, also after a text that was set.
    /// </summary>
    public string? AltText { get; set; }
    /// <summary>
    /// Whether the chart is at the left (the default), in the middle or at the right of the room it has, where it is narrower than that.
    /// <see cref="TextAlignment.Justify"/> counts as left.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="TextAlignment"/>.</exception>
    public TextAlignment Alignment { get => OwnAlignment ?? TextAlignment.Left; set => OwnAlignment = GivenNumber.OneOf(value, "The alignment of a chart", nameof(value)); }
    internal TextAlignment? OwnAlignment;
    /// <summary>
    /// Space above the chart in points, 0 unless it is set. It is left out at the top of a page, and where the chart is the first thing in a
    /// table cell or a text frame.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceBefore { get => _spaceBefore; set => _spaceBefore = GivenNumber.Space(value, "The space above a chart", nameof(value)); }
    private double _spaceBefore;
    /// <summary>Space beneath the chart in points, 12 unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceAfter { get => _spaceAfter; set => _spaceAfter = GivenNumber.Space(value, "The space beneath a chart", nameof(value)); }
    private double _spaceAfter = 12;

    /// <summary>Makes a bar chart that is in no document yet, for <see cref="PdfGraphics.DrawChart"/>.</summary>
    /// <param name="title">The line above the chart, or null for none.</param>
    /// <param name="items">The objects, one for each bar. They are read once, here.</param>
    /// <param name="label">What stands beneath the bar of an object: a text, a date or a number.</param>
    /// <param name="value">The value of an object, a number, or null where it has none. Leave it out where <see cref="Chart{T}.AddSeries"/> follows.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="label"/> is null.</exception>
    /// <exception cref="ArgumentException">A value is not a number, or not a finite one. The message has the number of the object.</exception>
    public static Chart<T> Bar<T>(string? title, IEnumerable<T> items, Func<T, object?> label, Func<T, object?>? value = null) => new(ChartKind.Bar, title, items, label, value);
    /// <summary>Makes a line chart that is in no document yet, for <see cref="PdfGraphics.DrawChart"/>.</summary>
    /// <param name="title">The line above the chart, or null for none.</param>
    /// <param name="items">The objects, one for each point. They are read once, here.</param>
    /// <param name="label">What stands beneath the point of an object: a date, a number or a text.</param>
    /// <param name="value">The value of an object, a number, or null for a gap. Leave it out where <see cref="Chart{T}.AddSeries"/> follows.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="label"/> is null.</exception>
    /// <exception cref="ArgumentException">A value is not a number, or not a finite one. The message has the number of the object.</exception>
    public static Chart<T> Line<T>(string? title, IEnumerable<T> items, Func<T, object?> label, Func<T, object?>? value = null) => new(ChartKind.Line, title, items, label, value);
    /// <summary>Makes a pie that is in no document yet, for <see cref="PdfGraphics.DrawChart"/>.</summary>
    /// <param name="title">The line above the chart, or null for none.</param>
    /// <param name="items">The objects, one for each slice. They are read once, here.</param>
    /// <param name="label">The name of the slice of an object.</param>
    /// <param name="value">The value of an object, a number, or null where it has none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/>, <paramref name="label"/> or <paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">A value is not a number, or not a finite one. The message has the number of the object.</exception>
    public static Chart<T> Pie<T>(string? title, IEnumerable<T> items, Func<T, object?> label, Func<T, object?> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new(ChartKind.Pie, title, items, label, value);
    }

    internal ChartKind Kind { get; }
    internal List<object?> Labels { get; } = [];
    internal List<ChartSeries> Series { get; } = [];
    internal List<ChartSeries> Lines { get; } = [];
    internal List<ChartTarget> Targets { get; } = [];

    // "{0:N0}" would be written with its braces, and "C999999999" has as many decimals as it says.
    private static bool IsAlone(string format) => !format.Contains('{') && !(format.Length > 3 && char.IsAsciiLetter(format[0]) && format.AsSpan(1).TrimStart('0') is { Length: > 2 } digits && !digits.ContainsAnyExceptInRange('0', '9'));
    /// <summary>Whether a number written like this is one: "yyyy" writes yyyy.</summary>
    private static bool HasDigit(string format) => (Fits(format, 1.5) ? 1.5.ToString(format, CultureInfo.InvariantCulture) : 1.ToString(format, CultureInfo.InvariantCulture)).Any(char.IsDigit);
    internal static bool Fits(string format, object example)
    {
        // "D", "X" and "B" are for whole numbers. From .NET 11 on "X" writes others too, as 0X1.8P+0, which nobody reads on a chart.
        if (example is double or float or Half or decimal && format.Length > 0 && "DdXxBb".Contains(format[0]) && !format.AsSpan(1).ContainsAnyExceptInRange('0', '9')) return false;
        try { _ = ((IFormattable)example).ToString(format, CultureInfo.InvariantCulture); return true; }
        catch (FormatException) { return false; }
    }

    /// <summary>The room the chart has where there is so much width, without a height.</summary>
    internal ChartArea AreaIn(double available, ResolvedStyle style, string? language) =>
        new(Math.Max(0, Math.Min(Width ?? available, available)), double.PositiveInfinity, style.Font, style.Size, style.Color, language);
    internal double HeightIn(ChartArea area) => Height ?? new ChartPainter(this, area, null).NaturalHeight();
    /// <summary>What screen readers are told of the chart, or of the part of it that the area is for.</summary>
    internal string DescriptionIn(ChartArea area) => string.IsNullOrWhiteSpace(AltText) ? new ChartPainter(this, area, null, inEnglish: MarkedIn(area.Language) != null).Describe()
        : area.IsPart ? $"{AltText} ({new ChartPainter(this, area, null).PartNames})" : AltText;
    /// <summary>The language of that description where it is not the one of the document. A progress bar has no words, and a description that was set is in the language of its document.</summary>
    internal string? MarkedIn(string? language) => Kind == ChartKind.Progress || !string.IsNullOrWhiteSpace(AltText) ? null : OwnWords.MarkIn(language);
    /// <summary>Draws the chart with its top-left corner at 0, 0, and says what is not shown in it, or null when all is.</summary>
    internal string? Draw(PdfGraphics g, ChartArea area) => new ChartPainter(this, area, g).Draw();
}

/// <summary>A <see cref="Chart"/> made from objects of one type, to which more series can be added.</summary>
/// <typeparam name="T">The type of the objects.</typeparam>
public sealed class Chart<T> : Chart
{
    private readonly T[] _items;

    internal Chart(ChartKind kind, string? title, IEnumerable<T> items, Func<T, object?> label, Func<T, object?>? value) : base(kind, title)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(label);
        _items = [.. items];
        foreach (var item in _items) Labels.Add(label(item));
        if (value != null) Series.Add(ValuesOf(null, value));
    }

    /// <summary>
    /// Adds the bars or the line of one more value of each object, with a name in the legend, and returns the chart, so that calls can follow each other:
    /// <c>section.AddLineChart("Visitors", days, d => d.Date).AddSeries("Shop", d => d.Shop).AddSeries("Website", d => d.Web)</c>.
    /// </summary>
    /// <param name="name">The name in the legend.</param>
    /// <param name="value">The value of an object, a number, or null where it has none.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">A value is not a number, or not a finite one. The message has the number of the object. Nothing is added.</exception>
    /// <exception cref="InvalidOperationException">The chart is a pie, or was made with a value, which has no name.</exception>
    public Chart<T> AddSeries(string name, Func<T, object?> value)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(value);
        if (Kind == ChartKind.Pie) throw new InvalidOperationException("A pie shows one value of each object. Use a bar chart for several.");
        if (Series is [{ Name: null }]) throw new InvalidOperationException("The chart was made with a value, which has no name for a legend. For several, leave the value out where the chart is made, and add each with AddSeries.");
        Series.Add(ValuesOf(name, value));
        return this;
    }

    /// <summary>
    /// Adds a line over the bars of a bar chart, on the same axis, with a name in the legend, and returns the chart: the plan or the year before, for example,
    /// <c>section.AddBarChart("Sales", months, m => m.Name, m => m.Sales).AddLine("Plan", m => m.Plan)</c>.
    /// </summary>
    /// <param name="name">The name in the legend.</param>
    /// <param name="value">The value of an object, a number, or null for a gap.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">A value is not a number, or not a finite one. The message has the number of the object. Nothing is added.</exception>
    /// <exception cref="InvalidOperationException">The chart is not a bar chart, or its bars are to run from left to right (<see cref="Chart.Horizontal"/>).</exception>
    public Chart<T> AddLine(string name, Func<T, object?> value)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(value);
        if (Kind != ChartKind.Bar) throw new InvalidOperationException(Kind == ChartKind.Line ? "AddLine adds a line over bars. In a line chart, add another line with AddSeries." : "A pie has no lines. Use a bar chart.");
        if (Horizontal == true) throw new InvalidOperationException(LineNeedsUpright);
        Lines.Add(ValuesOf(name, value));
        return this;
    }

    /// <summary>
    /// Adds a straight line across a bar or line chart at a value that is a goal or a limit, with its name and the value in the legend, and returns the chart:
    /// <c>AddTarget("Goal", 50000)</c>. The axis reaches it also where no value does.
    /// </summary>
    /// <param name="name">The name in the legend.</param>
    /// <param name="value">Where the line is, on the axis of the values.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is not a finite number.</exception>
    /// <exception cref="InvalidOperationException">The chart is a pie.</exception>
    public Chart<T> AddTarget(string name, double value)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value), value, string.Create(CultureInfo.InvariantCulture, $"The target of a chart is {value}. Give a finite number."));
        if (Kind == ChartKind.Pie) throw new InvalidOperationException("A pie has no axis for a target. Use a bar chart.");
        Targets.Add(new(name, value));
        return this;
    }

    private ChartSeries ValuesOf(string? name, Func<T, object?> value)
    {
        var values = new double[_items.Length];
        object?[]? own = null;
        for (int i = 0; i < values.Length; i++)
        {
            object? given = value(_items[i]);
            if (given is null) { values[i] = double.NaN; continue; }
            values[i] = ChartLabels.Number(given) ?? throw new ArgumentException($"The value of object {i + 1} of this chart is of the type {given.GetType().Name}. Give a number, or null where there is none.", nameof(value));
            if (!double.IsFinite(values[i]))
                throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"The value of object {i + 1} of this chart is {(given.ToString() is { Length: > 40 } digits ? digits[..40] + "..." : given)}. Give a finite number, or null where there is none."), nameof(value));
            if (ChartNumbers.IsMoreThan(values[i], given)) (own ??= new object?[values.Length])[i] = given;
        }
        return new(name, values) { Given = own };
    }
}

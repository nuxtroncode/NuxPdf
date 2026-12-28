using System.Globalization;
using System.Numerics;

namespace NuxPdf.Charts;

/// <summary>What stands beneath the bars and points: names, dates or numbers.</summary>
internal static class ChartLabels
{
    /// <summary>
    /// The labels, with dates of several time zones on one clock, that of the first, so that they are as far apart as they were. Where each is
    /// at midnight of its own they are days, and stay: those of a year with summer time have two zones.
    /// </summary>
    public static List<object?> OnOneClock(List<object?> labels)
    {
        var dates = labels.OfType<DateTimeOffset>().ToList();
        if (!dates.Exists(d => d.Offset != dates[0].Offset) || dates.TrueForAll(d => d.TimeOfDay == default)) return labels;
        return labels.ConvertAll(l => l is DateTimeOffset d ? At(new DateTime(Math.Clamp(d.UtcTicks + dates[0].Offset.Ticks, 0, DateTime.MaxValue.Ticks)), dates[0].Offset) : l);
    }

    // The first and the last hours there are do not exist in every zone.
    private static object At(DateTime clock, TimeSpan offset) =>
        new DateTimeOffset(Math.Clamp(clock.Ticks, Math.Max(0, offset.Ticks), DateTime.MaxValue.Ticks + Math.Min(0, offset.Ticks)), offset);

    /// <summary>A date of the axis as the first label is one: with its zone, so that a format with "zzz" does not write that of the computer.</summary>
    public static IFormattable AsGiven(DateTime date, object? first) =>
        first is DateTimeOffset zone ? (IFormattable)At(date, zone.Offset) : DateTime.SpecifyKind(date, first is DateTime { Kind: var kind } ? kind : DateTimeKind.Unspecified);

    /// <summary>The culture for the dates: where its calendar does not reach one of them, as that of Saudi Arabia ends in 2077, the same with the Gregorian one.</summary>
    public static CultureInfo CultureFor(List<object?> labels, CultureInfo culture)
    {
        var calendar = culture.DateTimeFormat.Calendar;
        if (labels.TrueForAll(l => Date(l) is not { } d || d >= calendar.MinSupportedDateTime && d <= calendar.MaxSupportedDateTime)) return culture;
        var other = (CultureInfo)culture.Clone();
        try { other.DateTimeFormat.Calendar = new GregorianCalendar(); }
        catch (ArgumentOutOfRangeException) { other.DateTimeFormat = CultureInfo.InvariantCulture.DateTimeFormat; }
        return other;
    }

    /// <summary>A whole number in a type that "D" and "X" can write, and no larger than it has to be: that of any size writes zeros before it.</summary>
    public static IFormattable Whole(double n) => Math.Abs(n) <= int.MaxValue ? (IFormattable)(int)n : Math.Abs(n) < long.MaxValue ? (IFormattable)(long)n : new BigInteger(n);

    /// <summary>A date as a point in time, or null for anything else. A time zone is left as it was given.</summary>
    public static DateTime? Date(object? label) => label switch { DateTime d => d, DateOnly d => d.ToDateTime(default), DateTimeOffset d => d.DateTime, _ => null };
    /// <summary>A number of any type of .NET, or null for anything else.</summary>
    public static double? Number(object? label) => label switch
    {
        double or float or decimal or int or long or short or byte or uint or ulong or ushort or sbyte when label is not Enum => ((IConvertible)label).ToDouble(CultureInfo.InvariantCulture),
        Half n => (double)n, nint n => n, nuint n => n, Int128 n => (double)n, UInt128 n => (double)n, BigInteger n => (double)n,
        _ => null,
    };

    public static string Text(object? label, string? format, CultureInfo culture) => label switch
    {
        null => "", string text => text,
        // "G5" writes 1.2346E+06.
        double or float or decimal when format is null => Number(label) is { } n && Math.Abs(n) is >= 99_999.5 and < 1e15 ? n.ToString("0", culture) : ((IFormattable)label).ToString("G5", culture),
        IFormattable any => any.ToString(format, culture), _ => label.ToString() ?? "",
    };

    /// <summary>The unit that tells the dates apart: 'y', 'M', 'd', 't' for the time of day, or 's' where that has seconds.</summary>
    public static char Unit(IEnumerable<DateTime> dates)
    {
        char unit = 'y';
        foreach (var d in dates)
        {
            if (d.TimeOfDay.Ticks % TimeSpan.TicksPerMinute != 0) return 's';
            if (d.TimeOfDay != default) unit = 't';
            if (unit == 't') continue;
            if (d.Day != 1) unit = 'd'; else if (d.Month != 1 && unit == 'y') unit = 'M';
        }
        return unit;
    }

    /// <summary>The text of a date in a unit, and the larger unit that stands beneath the first and wherever it changes: for a time of day the date, with its year where there are several.</summary>
    public static (string Text, string Above) Of(DateTime d, char unit, bool years, CultureInfo culture)
    {
        // "MMMM d" of the culture with the short month: "Jan 5", "5. Jan.", "5 janv."
        string day = culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM");
        return unit switch
        {
            'y' => (d.ToString("yyyy", culture), ""),
            'M' => (d.ToString("MMM", culture), d.ToString("yyyy", culture)),
            'd' => (d.ToString(day, culture), d.ToString("yyyy", culture)),
            _ => (d.ToString(unit == 's' ? "T" : "t", culture), d.ToString(day, culture) + (years ? d.ToString(" yyyy", culture) : "")),
        };
    }

    /// <summary>The steps of an axis of dates, from small to large, and the dates of one.</summary>
    public static readonly (char Unit, int Step)[] Steps =
        [('s', 1), ('s', 5), ('s', 15), ('s', 30), ('t', 1), ('t', 5), ('t', 15), ('t', 30), ('t', 60), ('t', 180), ('t', 360), ('t', 720), ('d', 1), ('d', 7), ('d', 14), ('M', 1), ('M', 3), ('M', 6), ('y', 1), ('y', 2), ('y', 5), ('y', 10), ('y', 20), ('y', 50), ('y', 100), ('y', 500), ('y', 1000)];

    public static List<DateTime>? Dates(DateTime from, DateTime to, (char Unit, int Step) by, int most)
    {
        double days = (to - from).TotalDays, one = by.Unit switch { 's' => by.Step / 86400.0, 't' => by.Step / 1440.0, 'd' => by.Step, 'M' => 30 * by.Step, _ => 365 * by.Step };
        if (days / one > most) return null;
        var at = by.Unit switch
        {
            's' => from.AddTicks(-(from.TimeOfDay.Ticks % (by.Step * TimeSpan.TicksPerSecond))), 't' => from.Date, 'd' => from.Date, 'M' => new DateTime(from.Year, (from.Month - 1) / by.Step * by.Step + 1, 1),
            _ => new DateTime(Math.Max(1, from.Year / by.Step * by.Step), 1, 1),
        };
        var all = new List<DateTime>();
        while (at <= to)
        {
            if (at >= from) all.Add(at);
            try { at = by.Unit switch { 's' => at.AddSeconds(by.Step), 't' => at.AddMinutes(by.Step), 'd' => at.AddDays(by.Step), 'M' => at.AddMonths(by.Step), _ => at.AddYears(at.Year == 1 && by.Step > 1 ? by.Step - 1 : by.Step) }; }
            catch (ArgumentOutOfRangeException) { break; }
        }
        return all;
    }
}

using System.Globalization;
using System.Numerics;

namespace NuxPdf.Charts;

/// <summary>
/// Every number of a chart that becomes text does so here, on the page and in the description (NUXPDF-232). A number of the program is written as a table writes it, by its own type:
/// 535.55 with "N1" is 535.6 as a decimal, and 535.5 as a double, which is a hair less than that. Lengths and positions are of doubles.
/// </summary>
internal static class ChartNumbers
{
    /// <summary>A number of the program in a format.</summary>
    public static string Given(object number, string format, CultureInfo culture)
    {
        // No "-0" for a double that is 0.
        if (number is double or float or Half && ChartLabels.Number(number) == 0) number = 0.0;
        return ((IFormattable)number).ToString(format, culture);
    }

    /// <summary>A number that is worked out here, a share or one of an axis: as the decimal it stands for, so that a half is rounded away from 0.</summary>
    public static string Made(double number, string format, CultureInfo culture) => Given(Math.Abs(number) is > 1e-12 and < 1e15 ? Plain(number) : number, format, culture);

    /// <summary>The decimal that a double stands for, with 15 digits: 0.145. A cast gives that in .NET 10, and in .NET 11 all digits of the double, 0.14499999999999999.</summary>
    public static decimal Plain(double number) => decimal.Parse(number.ToString("G15", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>A number with so many decimals, rounded as its text is.</summary>
    public static double Rounded(object number, int decimals) => double.Parse(Given(number, "F" + decimals, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>A number of the program as the scale divides it.</summary>
    public static object Divided(object number, ChartScale scale) =>
        scale.Power == 0 ? number : Math.Abs(scale.Power) <= 27 && Exact(number) is { } exact ? exact / Plain(Math.Pow(10, scale.Power)) : scale.Divided(ChartLabels.Number(number)!.Value);

    /// <summary>Whether a double does not say all of a number: what it was, and with which digits.</summary>
    public static bool IsMoreThan(double value, object number) => number is decimal or float or Half || number is not double && Math.Abs(value) >= 1e15;

    /// <summary>A decimal or a whole number as a decimal, or null for any other and one that is too large.</summary>
    public static decimal? Exact(object number)
    {
        switch (number)
        {
            case decimal exact: return exact;
            case double value: return value == Math.Floor(value) && Math.Abs(value) < 1e15 ? (decimal)value : null;
            case long or ulong or nint or nuint or Int128 or UInt128 or BigInteger:
                var whole = number switch { long n => n, ulong n => n, nint n => n, nuint n => n, Int128 n => (BigInteger)n, UInt128 n => (BigInteger)n, _ => (BigInteger)number };
                return BigInteger.Abs(whole) <= (BigInteger)decimal.MaxValue ? (decimal)whole : null;
            default: return null;
        }
    }

    /// <summary>A double of a chart whose values are decimals, such as a target: the program could give it as no decimal, and it is written as the one it was.</summary>
    public static object AsDecimal(double number) =>
        Math.Abs(number) is > 1e-9 and < 1e15 ? decimal.Parse(number.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture) : number;
}

/// <summary>A sum that is the one which Sum() gives a program for the same numbers: of decimals as a decimal, and of doubles as a double.</summary>
internal sealed class ChartSum
{
    private decimal? _exact = 0m;
    private double _sum;
    private bool _floats = true;

    public double Value => _exact is { } exact ? (double)exact : _sum;
    public object Number => _exact is { } exact ? exact : _floats ? (float)_sum : _sum;

    public ChartSum Add(object number)
    {
        _sum += ChartLabels.Number(number)!.Value;
        _floats &= number is float;
        if (_exact is not { } exact) return this;
        try { _exact = ChartNumbers.Exact(number) is { } more ? exact + more : null; }
        catch (OverflowException) { _exact = null; }
        return this;
    }

    public static ChartSum Of(IEnumerable<object> numbers) => numbers.Aggregate(new ChartSum(), (sum, number) => sum.Add(number));
}

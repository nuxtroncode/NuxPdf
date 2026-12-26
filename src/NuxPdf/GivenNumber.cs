using System.Globalization;

namespace NuxPdf;

/// <summary>
/// Refuses the numbers that a size or a place can never be meant to be, where a program gives them: what is
/// drawn with them is upside down, somewhere else, or not there at all. A number that is only too large to be
/// written into a page is refused when it is drawn: see <see cref="PdfGraphics.Refusal"/>.
/// </summary>
internal static class GivenNumber
{
    /// <summary>A size: 0 or more, and neither infinite nor NaN.</summary>
    /// <param name="value">The number given.</param>
    /// <param name="what">What it is, for the start of the message: "The size of text".</param>
    /// <param name="parameter">The name of the parameter that gave it.</param>
    public static double Size(double value, string what, string parameter) =>
        value >= 0 && double.IsFinite(value) ? value : throw Refuse(value, what, parameter, "a number from 0 up");

    /// <inheritdoc cref="Size(double, string, string)"/>
    public static double? Size(double? value, string what, string parameter) => value is { } given ? Size(given, what, parameter) : null;

    /// <summary>A size that may be infinite, which stands for as much as there is room for: 0 or more, and not NaN.</summary>
    public static double SizeOrEndless(double value, string what, string parameter) =>
        value >= 0 ? value : throw Refuse(value, what, parameter, "a number from 0 up");

    /// <summary>A place or a distance, which can be below 0: neither infinite nor NaN.</summary>
    public static double Finite(double value, string what, string parameter) =>
        double.IsFinite(value) ? value : throw Refuse(value, what, parameter, "a finite number");

    /// <summary>Any number, an infinite one included, but not NaN.</summary>
    public static double Number(double value, string what, string parameter) =>
        !double.IsNaN(value) ? value : throw Refuse(value, what, parameter, "a number");

    private static ArgumentOutOfRangeException Refuse(double value, string what, string parameter, string needed) =>
        new(parameter, value, string.Create(CultureInfo.InvariantCulture,
            $"{what} is {(double.IsNaN(value) ? "not a number (NaN)" : value.ToString(CultureInfo.InvariantCulture))}, and it has to be {needed}."));
}

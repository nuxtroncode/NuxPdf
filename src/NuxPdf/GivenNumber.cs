using System.Globalization;

namespace NuxPdf;

/// <summary>
/// Refuses the numbers that a size or a place can never be meant to be, where a program gives them: what is
/// drawn with them is upside down, somewhere else, or not there at all. A number that is only too large to be
/// written into a page is refused here too where nothing sensible can come of it, and otherwise when it is drawn: see <see cref="PdfGraphics.Refusal"/>.
/// </summary>
internal static class GivenNumber
{
    /// <summary>The largest number that page content can hold, which is also the longest side a page can have.</summary>
    private const double Most = PdfGraphics.MaxNumber;

    /// <summary>A size that is written into a page: from 0 to 2,147,483,647.</summary>
    /// <param name="value">The number given.</param>
    /// <param name="what">What it is, for the start of the message: "The size of text".</param>
    /// <param name="parameter">The name of the parameter that gave it.</param>
    public static double Size(double value, string what, string parameter) =>
        value >= 0 && value <= Most ? value : throw Refuse(value, what, parameter, $"a number from 0 to {Most}");

    /// <inheritdoc cref="Size(double, string, string)"/>
    public static double? Size(double? value, string what, string parameter) => value is { } given ? Size(given, what, parameter) : null;

    /// <summary>
    /// The most that text and its lines can measure, in points: 200 inches, the longest side of a page that every viewer shows (ISO 32000-1, annex C). One line
    /// of such text is as tall as that page.
    /// </summary>
    internal const double MostOfText = 14_400;

    /// <summary>The size of text or the height of a line that a program sets: above 0, as nothing is seen of any other, and at most <see cref="MostOfText"/>.</summary>
    /// <param name="value">The number given.</param>
    /// <param name="what">What it is, for the start of the message.</param>
    /// <param name="parameter">The name of the parameter that gave it.</param>
    /// <param name="orNone">What says that there is none, for the end of the message, or null.</param>
    public static double OfText(double value, string what, string parameter, string? orNone = null) =>
        value > 0 && value <= MostOfText ? value : throw Refuse(value, what, parameter, "a number above 0 and at most 14,400 points" + orNone);

    /// <summary>How deep an item of a list can be: as deep as the lists of a Markdown text are read.</summary>
    internal const int DeepestItem = 19;

    /// <summary>The level of an item of a list: 0 to <see cref="DeepestItem"/>.</summary>
    public static int LevelOfItem(int level, string parameter) => level is >= 0 and <= DeepestItem ? level
        : throw new ArgumentOutOfRangeException(parameter, level, "The level of an item of a list is 0, for the outer list, to 19.");

    /// <summary>A size or a share of which a very large number may be meant, as "all there is": 0 or more, and neither infinite nor NaN.</summary>
    public static double AnySize(double value, string what, string parameter) =>
        value >= 0 && double.IsFinite(value) ? value : throw Refuse(value, what, parameter, "a number from 0 up");

    /// <inheritdoc cref="AnySize(double, string, string)"/>
    public static double? AnySize(double? value, string what, string parameter) => value is { } given ? AnySize(given, what, parameter) : null;

    /// <summary>A size that may be infinite, which stands for as much as there is room for: 0 or more, and not NaN.</summary>
    public static double SizeOrEndless(double value, string what, string parameter) =>
        value >= 0 ? value : throw Refuse(value, what, parameter, "a number from 0 up");

    /// <summary>A place or a distance, which can be below 0: neither infinite nor NaN.</summary>
    public static double Finite(double value, string what, string parameter) =>
        double.IsFinite(value) ? value : throw Refuse(value, what, parameter, "a finite number");

    /// <summary>A place or a distance on a page, which can be below 0: at most 2,147,483,647 either way.</summary>
    public static double Place(double value, string what, string parameter) =>
        Math.Abs(value) <= Most ? value : throw Refuse(value, what, parameter, $"a number from -{Most} to {Most}");

    /// <summary>A height of which 0 and less stand for none: at most 2,147,483,647.</summary>
    public static double AtMost(double value, string what, string parameter) =>
        value <= Most ? value : throw Refuse(value, what, parameter, $"a number of at most {Most}");

    /// <summary>
    /// The space above or beneath something. As much as one likes, an infinite one included, ends the page; one below 0
    /// moves what follows up, by at most 2,147,483,647.
    /// </summary>
    public static double Space(double value, string what, string parameter) =>
        value >= -Most ? value : throw Refuse(value, what, parameter, $"a number from -{Most} up");

    /// <summary>
    /// The most that a size or a place read from a file comes to, rounded up: two numbers of a file apart from each other,
    /// each of which is at most <see cref="Objects.PdfNumber.LargestFloat"/> either way.
    /// </summary>
    internal const double MostFromFile = 6.81e38;

    /// <summary>
    /// A place that is written into the file and not into a page. Whatever was read from a file is taken, such as the
    /// height of a page: what is larger than a number of a PDF can be is written as the largest there is.
    /// </summary>
    public static double InFile(double value, string what, string parameter) =>
        Math.Abs(value) <= MostFromFile ? value
            : throw Refuse(value, what, parameter, string.Create(CultureInfo.InvariantCulture, $"a number of at most {MostFromFile} either way, the most that a place in a PDF comes to"));

    /// <summary>One of the values of an enum that has a name. Not for flags, which are added together.</summary>
    public static T OneOf<T>(T value, string what, string parameter) where T : struct, Enum =>
        Enum.IsDefined(value) ? value
            : throw new ArgumentOutOfRangeException(parameter, value, $"{what} is {value:D}, which is not one of the values of {typeof(T).Name}.");

    /// <inheritdoc cref="OneOf{T}(T, string, string)"/>
    public static T? OneOf<T>(T? value, string what, string parameter) where T : struct, Enum => value is { } given ? OneOf(given, what, parameter) : null;

    /// <summary>Any number, an infinite one included, but not NaN.</summary>
    public static double Number(double value, string what, string parameter) =>
        !double.IsNaN(value) ? value : throw Refuse(value, what, parameter, "a number");

    private static ArgumentOutOfRangeException Refuse(double value, string what, string parameter, string needed) =>
        new(parameter, value, string.Create(CultureInfo.InvariantCulture,
            $"{what} is {(double.IsNaN(value) ? "not a number (NaN)" : value.ToString(CultureInfo.InvariantCulture))}, and it has to be {needed}."));
}

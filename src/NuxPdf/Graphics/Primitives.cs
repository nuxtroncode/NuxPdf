using System.Globalization;

namespace NuxPdf;

/// <summary>
/// An RGB color with parts from 0 to 1. A part below 0, above 1 or not a number is refused with an
/// <see cref="ArgumentOutOfRangeException"/>; for parts from 0 to 255 use <see cref="FromRgb"/> or <see cref="FromHex"/>.
/// <c>default(PdfColor)</c> is black.
/// </summary>
public readonly record struct PdfColor
{
    private readonly double _r, _g, _b;

    /// <summary>Makes a color from three parts, each from 0 to 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A part is below 0, above 1 or not a number.</exception>
    public PdfColor(double R, double G, double B)
    {
        if (!InRange(R) || !InRange(G) || !InRange(B))
        {
            // The caller's own numbers go into the suggested call when they are all whole numbers from 0 to 255.
            string call = IsByte(R) && IsByte(G) && IsByte(B)
                ? string.Create(CultureInfo.InvariantCulture, $"{nameof(PdfColor)}.{nameof(PdfColor.FromRgb)}({R}, {G}, {B})") : $"{nameof(PdfColor)}.{nameof(PdfColor.FromRgb)}(r, g, b)";
            if (!InRange(R)) throw Refuse("red", nameof(R), R, call);
            if (!InRange(G)) throw Refuse("green", nameof(G), G, call);
            throw Refuse("blue", nameof(B), B, call);
        }
        _r = R; _g = G; _b = B;
    }

    /// <summary>The red part, from 0 to 1.</summary>
    public double R { get => _r; init => _r = Check(value, "red", nameof(R)); }
    /// <summary>The green part, from 0 to 1.</summary>
    public double G { get => _g; init => _g = Check(value, "green", nameof(G)); }
    /// <summary>The blue part, from 0 to 1.</summary>
    public double B { get => _b; init => _b = Check(value, "blue", nameof(B)); }

    /// <summary>
    /// Takes the color apart into its red, green and blue parts, each from 0 to 1: <c>var (r, g, b) = color;</c>.
    /// </summary>
    public void Deconstruct(out double R, out double G, out double B) { R = _r; G = _g; B = _b; }

    /// <summary>The color as text, with a decimal point in every language.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{nameof(PdfColor)} {{ {nameof(R)} = {R}, {nameof(G)} = {G}, {nameof(B)} = {B} }}");

    private static bool InRange(double part) => part >= 0 && part <= 1;   // false for NaN
    private static bool IsByte(double part) => part >= 0 && part <= 255 && part == Math.Floor(part);

    private static double Check(double part, string name, string parameter) =>
        InRange(part) ? part : throw Refuse(name, parameter, part, $"{nameof(PdfColor)}.{nameof(PdfColor.FromRgb)}(r, g, b)");

    private static ArgumentOutOfRangeException Refuse(string name, string parameter, double part, string call) =>
        new(parameter, part, string.Create(CultureInfo.InvariantCulture,
            $"The {name} part of a color is {part}, and the parts go from 0 to 1. For parts from 0 to 255, use {call}."));

    /// <summary>
    /// Makes a color from red, green and blue parts from 0 to 255, as web pages and design programs give them.
    /// </summary>
    public static PdfColor FromRgb(byte r, byte g, byte b) => new(r / 255.0, g / 255.0, b / 255.0);

    /// <summary>Parses "#RRGGBB" or "RRGGBB".</summary>
    /// <exception cref="ArgumentNullException"><paramref name="hex"/> is null.</exception>
    /// <exception cref="FormatException">The text is anything else: six hexadecimal digits, with one # before them or none, are a color.</exception>
    public static PdfColor FromHex(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        string digits = hex.StartsWith('#') ? hex[1..] : hex;
        // The parser of numbers takes spaces, and NUL characters at the end, as if they were not there.
        if (digits.Length == 6 && digits.All(char.IsAsciiHexDigit)) return FromRgb(Part(0), Part(2), Part(4));
        string shown = hex.Length <= 20 ? hex : hex[..(char.IsHighSurrogate(hex[19]) ? 19 : 20)] + "...";
        // As in the messages about a file: what would break the line or steer what shows the message is shown as '?'.
        shown = PdfForm.Cut(shown);
        throw new FormatException($"'{shown}' is not a color. Give six hexadecimal digits, with or without #, as #1A2B3C.");

        byte Part(int at) => byte.Parse(digits.AsSpan(at, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
    }

    /// <summary>A gray from 0 (black) to 1 (white).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The level is below 0, above 1 or not a number.</exception>
    public static PdfColor FromGray(double level) =>
        InRange(level) ? new(level, level, level)
        : throw new ArgumentOutOfRangeException(nameof(level), level, string.Create(CultureInfo.InvariantCulture, $"The gray level is {level}, and levels go from 0 to 1."));

    /// <summary>Black: 0, 0, 0.</summary>
    public static readonly PdfColor Black = new(0, 0, 0);
    /// <summary>White: 1, 1, 1.</summary>
    public static readonly PdfColor White = new(1, 1, 1);
    /// <summary>A middle gray: 0.5 of each part.</summary>
    public static readonly PdfColor Gray = new(0.5, 0.5, 0.5);
    /// <summary>A light gray, for shading behind text: 0.83 of each part.</summary>
    public static readonly PdfColor LightGray = new(0.83, 0.83, 0.83);
    /// <summary>A dark gray: 0.25 of each part.</summary>
    public static readonly PdfColor DarkGray = new(0.25, 0.25, 0.25);
    /// <summary>
    /// A red a little darker than the pure one, so that text in it reads well on white: 0.8, 0, 0. Pure red is <c>new
    /// PdfColor(1, 0, 0)</c>.
    /// </summary>
    public static readonly PdfColor Red = new(0.8, 0, 0);
    /// <summary>A dark green: 0, 0.5, 0. Pure green is <c>new PdfColor(0, 1, 0)</c>.</summary>
    public static readonly PdfColor Green = new(0, 0.5, 0);
    /// <summary>
    /// The blue that links in a <see cref="Layout.Document"/> have: 0, 0.2, 0.8. Pure blue is <c>new PdfColor(0, 0,
    /// 1)</c>.
    /// </summary>
    public static readonly PdfColor Blue = new(0, 0.2, 0.8);
}

/// <summary>Describes how outlines are stroked. A pen does not change after it is made, so documents and threads can share one.</summary>
/// <param name="Color">The color of the line.</param>
/// <param name="Width">The width of the line in points, 0 or more. Zero is the thinnest line a viewer or printer can
/// draw.</param>
/// <exception cref="ArgumentOutOfRangeException">The width is below 0, larger than 2,147,483,647 or not a number.</exception>
public sealed record PdfPen(PdfColor Color, double Width = 1)
{
    private readonly double _width = CheckWidth(Width, nameof(Width));
    private static double CheckWidth(double width, string parameter) => GivenNumber.Size(width, "The width of a pen", parameter);

    /// <summary>The width of the line in points, 0 or more. Zero is the thinnest line a viewer or printer can draw.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double Width { get => _width; init => _width = CheckWidth(value, nameof(Width)); }

    // Never written to and never handed out, so a pen made from this one with "with" can share the array.
    private readonly double[]? _dashes;

    /// <summary>
    /// Alternating dash and gap lengths in points; null or an empty array for a solid line. The pen keeps a copy of the array it is
    /// given and gives out a copy, so changing either array afterwards does not change the pen.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A length is below 0, larger than 2,147,483,647 or not a number.</exception>
    /// <exception cref="ArgumentException">Every length is 0, which would draw nothing.</exception>
    public double[]? DashPattern
    {
        get => (double[]?)_dashes?.Clone();
        init => _dashes = CheckDashes((double[]?)value?.Clone());
    }

    private static double[]? CheckDashes(double[]? lengths)
    {
        if (lengths is null or []) return lengths;
        foreach (double length in lengths) GivenNumber.Size(length, "A length in the dash pattern of a pen", nameof(DashPattern));
        return lengths.AsSpan().ContainsAnyExcept(0.0) ? lengths
            : throw new ArgumentException("Every length in the dash pattern of a pen is 0, which would draw nothing. Leave the pattern out for a solid line.", nameof(DashPattern));
    }

    /// <summary>The pen's own dash and gap lengths, for reading; empty for a solid line.</summary>
    internal ReadOnlySpan<double> Dashes => _dashes;

    /// <summary>Makes a solid black pen of a width in points, 1 when none is given.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The width is below 0, larger than 2,147,483,647 or not a number.</exception>
    public static PdfPen Black(double width = 1) => new(PdfColor.Black, CheckWidth(width, nameof(width)));

    /// <summary>
    /// Two pens are equal when they have the same color, the same width and the same dash and gap lengths,
    /// whichever arrays those lengths came from. A pen without a <see cref="DashPattern"/> and one with an empty
    /// array draw the same solid line, and are equal.
    /// </summary>
    public bool Equals(PdfPen? other) =>
        other is not null && Color.Equals(other.Color) && Width.Equals(other.Width) && Dashes.SequenceEqual(other.Dashes);

    /// <summary>
    /// A hash code made from the color, the width and the dash lengths: pens that are equal have the same one.
    /// </summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Color);
        hash.Add(Width);
        foreach (double length in Dashes) hash.Add(length);
        return hash.ToHashCode();
    }

    /// <summary>The pen as text, with a decimal point in every language.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{nameof(PdfPen)} {{ {nameof(Color)} = {Color}, {nameof(Width)} = {Width}, {nameof(DashPattern)} = [{string.Join(", ", (_dashes ?? []).Select(length => length.ToString(CultureInfo.InvariantCulture)))}] }}");
}

/// <summary>A rectangle in page coordinates: points, origin top-left, y pointing down.</summary>
/// <param name="X">The left edge, in points from the left edge of the page.</param>
/// <param name="Y">The top edge, in points from the top edge of the page.</param>
/// <param name="Width">The width in points.</param>
/// <param name="Height">The height in points, downwards from <paramref name="Y"/>.</param>
public readonly record struct PdfRect(double X, double Y, double Width, double Height)
{
    /// <summary>
    /// Where the right edge is, in points from the left edge of the page: <see cref="X"/> plus <see cref="Width"/>.
    /// </summary>
    public double Right => X + Width;
    /// <summary>
    /// Where the bottom edge is, in points from the top edge of the page: <see cref="Y"/> plus <see cref="Height"/>.
    /// </summary>
    public double Bottom => Y + Height;

    /// <summary>The rectangle as text, with a decimal point in every language.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{nameof(PdfRect)} {{ {nameof(X)} = {X}, {nameof(Y)} = {Y}, {nameof(Width)} = {Width}, {nameof(Height)} = {Height}, {nameof(Right)} = {Right}, {nameof(Bottom)} = {Bottom} }}");
}

/// <summary>
/// The width and the height of something in points, without a place: what <see cref="PdfGraphics.MeasureString"/>
/// gives for a text. The size of a page is a <see cref="PageSize"/>.
/// </summary>
/// <param name="Width">The width in points.</param>
/// <param name="Height">The height in points.</param>
public readonly record struct PdfSize(double Width, double Height)
{
    /// <summary>The size as text, with a decimal point in every language.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{nameof(PdfSize)} {{ {nameof(Width)} = {Width}, {nameof(Height)} = {Height} }}");
}

/// <summary>A page size in points (1/72 inch).</summary>
/// <param name="Width">The width in points; <see cref="PdfUnit.Mm"/> and <see cref="PdfUnit.Inch"/> give points.</param>
/// <param name="Height">The height in points.</param>
public readonly record struct PageSize(double Width, double Height)
{
    /// <summary>US Letter, portrait: 8.5 by 11 inches, which is 612 by 792 points.</summary>
    public static readonly PageSize Letter = new(612, 792);
    /// <summary>US Legal, portrait: 8.5 by 14 inches, which is 612 by 1008 points.</summary>
    public static readonly PageSize Legal = new(612, 1008);
    /// <summary>US Tabloid, portrait: 11 by 17 inches, which is 792 by 1224 points.</summary>
    public static readonly PageSize Tabloid = new(792, 1224);
    /// <summary>ISO A3, portrait: 297 by 420 mm, which is 841.89 by 1190.55 points.</summary>
    public static readonly PageSize A3 = new(841.89, 1190.55);
    /// <summary>ISO A4, portrait: 210 by 297 mm, which is 595.28 by 841.89 points.</summary>
    public static readonly PageSize A4 = new(595.28, 841.89);
    /// <summary>ISO A5, portrait: 148 by 210 mm, which is 419.53 by 595.28 points.</summary>
    public static readonly PageSize A5 = new(419.53, 595.28);
    /// <summary>
    /// This size with its longer side across: <c>PageSize.A4.Landscape()</c>. A size that is wider than high is
    /// returned as it is.
    /// </summary>
    public PageSize Landscape() => Width >= Height ? this : new(Height, Width);
    /// <summary>
    /// This size with its longer side upright. A size that is higher than wide is returned as it is.
    /// </summary>
    public PageSize Portrait() => Width <= Height ? this : new(Height, Width);

    /// <summary>The size as text, with a decimal point in every language.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{nameof(PageSize)} {{ {nameof(Width)} = {Width}, {nameof(Height)} = {Height} }}");
}

/// <summary>Converts common units to points.</summary>
public static class PdfUnit
{
    /// <summary>Turns inches into points: 1 inch is 72 points.</summary>
    public static double Inch(double value) => value * 72;
    /// <summary>Turns millimeters into points: 25.4 mm are 72 points.</summary>
    public static double Mm(double value) => value * 72 / 25.4;
    /// <summary>Turns centimeters into points: 2.54 cm are 72 points.</summary>
    public static double Cm(double value) => value * 72 / 2.54;
}

/// <summary>
/// How lines of text, or an image, are placed between the left and right edges of the room they have.
/// </summary>
public enum TextAlignment
{
    /// <summary>Against the left edge, with the right edge ragged.</summary>
    Left,
    /// <summary>In the middle.</summary>
    Center,
    /// <summary>Against the right edge, with the left edge ragged.</summary>
    Right,
    /// <summary>
    /// Against both edges, by making the spaces of a line wider. The last line of a paragraph, and a line ended by a
    /// line break, stay at the left. An image is placed as with <see cref="Left"/>.
    /// </summary>
    Justify,
}

/// <summary>
/// Where content is placed between the top and bottom of a table cell or of the rectangle of
/// <see cref="PdfGraphics.DrawText"/>.
/// </summary>
public enum VerticalAlignment
{
    /// <summary>At the top.</summary>
    Top,
    /// <summary>With as much space above as beneath.</summary>
    Center,
    /// <summary>At the bottom.</summary>
    Bottom,
}

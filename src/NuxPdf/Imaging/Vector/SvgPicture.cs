namespace NuxPdf.Imaging.Vector;

/// <summary>
/// An SVG picture as it is drawn: a list of shapes that needs nothing of its file any more. It is made when the file is loaded, so that everything that can be
/// wrong with the file is said then, and it does not change after that.
/// </summary>
/// <param name="Width">The width that the file asks for, in points.</param>
/// <param name="Height">The height.</param>
/// <param name="Side">The width of the coordinates of the shapes. The longer side is 1000, and y goes down.</param>
/// <param name="Down">Their height.</param>
/// <param name="Items">What is drawn, from the bottom to the top.</param>
/// <param name="LeftOut">What of the file is not drawn, as a part of a sentence, or null.</param>
/// <param name="Fonts">The fonts that are not there and what is used for each, as a part of a sentence, or null.</param>
internal sealed record SvgPicture(double Width, double Height, double Side, double Down, IReadOnlyList<SvgItem> Items, string? LeftOut, string? Fonts)
{
    // Inches of 96 pixels. A length in millimeters can come out a hair above the whole pixel that it is.
    public int PixelWidth => (int)Math.Ceiling(Width / 0.75 - 1e-6);
    public int PixelHeight => (int)Math.Ceiling(Height / 0.75 - 1e-6);
    /// <summary>What a warning says of it, after the page.</summary>
    public string? Warning { get; } = LeftOut is null && Fonts is null ? null : "The SVG picture is not shown as other programs show it"
        + (LeftOut is null ? ". " : $", because NuxPdf leaves out: {LeftOut}. ")
        + (Fonts is null ? "" : $"In its text, {Fonts}: give the font with {nameof(PdfImageOptions)}.{nameof(PdfImageOptions.Fonts)}, or turn the text into paths. ")
        + "Look at the page."
        + (LeftOut is null ? "" : " If something is missing, save the picture without it, or as PNG.");
}

internal abstract record SvgItem;

/// <summary>A shape. The path has the operators of PDF in it.</summary>
/// <param name="Path">The path in the coordinates of the picture.</param>
/// <param name="EvenOdd">The rule for what is inside.</param>
/// <param name="Fill">What it is filled with, or null.</param>
/// <param name="Stroke">Its outline, or null.</param>
internal sealed record SvgShape(string Path, bool EvenOdd, SvgPaint? Fill, SvgStroke? Stroke) : SvgItem;

/// <param name="Path">The path of the outline where that is drawn in coordinates of its own (<paramref name="Matrix"/>), as one that is stretched is; or null.</param>
/// <param name="Matrix">The transformation for it, or null.</param>
/// <param name="Paint">Its color.</param>
/// <param name="Settings">Width, ends, corners and dashes, as operators of PDF.</param>
internal sealed record SvgStroke(string? Path, SvgMatrix? Matrix, SvgPaint Paint, string Settings);

/// <summary>A color, or a gradient, with an opacity that holds for all of it.</summary>
internal sealed record SvgPaint(PdfColor Color, double Opacity, SvgGradient? Gradient = null);

/// <param name="Coordinates">The four numbers of a line, or the six of two circles, as a shading of PDF has them.</param>
/// <param name="Matrix">From those to the coordinates of the picture.</param>
/// <param name="Stops">The colors: at least two, from 0 to 1. The same list for every shape that has the gradient.</param>
internal sealed record SvgGradient(double[] Coordinates, SvgMatrix Matrix, IReadOnlyList<(double At, PdfColor Color, double Opacity)> Stops)
{
    /// <summary>The opacity that all of its colors have, or null where they differ.</summary>
    public double? Even => Stops.All(stop => stop.Opacity == Stops[0].Opacity) ? Stops[0].Opacity : null;
}

/// <summary>A line of text that starts at a place of its own, in parts of one look each.</summary>
/// <param name="Matrix">From its coordinates to those of the picture.</param>
/// <param name="X">Where it starts, or has its middle or its end; null where that is the end of the one before, which is known when that is drawn.</param>
/// <param name="Anchor">0 where it starts at X, 0.5 where it has its middle there and 1 where it ends there.</param>
/// <param name="Runs">The parts.</param>
/// <param name="FromRight">Whether it says that it runs from right to left.</param>
internal sealed record SvgText(SvgMatrix Matrix, double? X, double Anchor, IReadOnlyList<SvgRun> Runs, bool FromRight = false) : SvgItem;

/// <param name="Text">The text.</param>
/// <param name="Family">Its font.</param>
/// <param name="Bold">Whether it is bold.</param>
/// <param name="Italic">Whether it is italic.</param>
/// <param name="Size">The size of the letters.</param>
/// <param name="Spacing">The space added between letters.</param>
/// <param name="Before">The space in front of it, which can be negative.</param>
/// <param name="Y">The line it stands on.</param>
/// <param name="Fill">Its color.</param>
internal sealed record SvgRun(string Text, PdfFontFamily Family, bool Bold, bool Italic, double Size, double Spacing, double Before, double Y, SvgPaint Fill);

/// <summary>A picture of dots inside the picture.</summary>
/// <param name="Image">The picture.</param>
/// <param name="Matrix">From the unit square, y down, to the coordinates of the picture.</param>
internal sealed record SvgImage(PdfImage Image, SvgMatrix Matrix) : SvgItem;

/// <summary>Items that are cut off, faded or masked together.</summary>
/// <param name="Items">The items.</param>
/// <param name="Clips">Paths that all cut off what is outside of them, each with its rule.</param>
/// <param name="Opacity">From 0 to 1.</param>
/// <param name="Mask">What says how much of them is seen, or null.</param>
internal sealed record SvgGroup(IReadOnlyList<SvgItem> Items, IReadOnlyList<(string Path, bool EvenOdd)> Clips, double Opacity = 1, SvgMask? Mask = null) : SvgItem;

/// <param name="Items">Items whose brightness, or opacity, says how much is seen where they are. Nothing is seen beside them.</param>
/// <param name="ByOpacity">Which of the two.</param>
internal sealed record SvgMask(IReadOnlyList<SvgItem> Items, bool ByOpacity);

/// <summary>A transformation: (x, y) becomes (A x + C y + E, B x + D y + F).</summary>
internal readonly record struct SvgMatrix(double A, double B, double C, double D, double E, double F)
{
    public static readonly SvgMatrix Identity = new(1, 0, 0, 1, 0, 0);
    public static SvgMatrix Move(double x, double y) => new(1, 0, 0, 1, x, y);
    public static SvgMatrix Scale(double x, double y) => new(x, 0, 0, y, 0, 0);

    /// <summary>First <paramref name="inner"/>, then this.</summary>
    public SvgMatrix Of(SvgMatrix inner) => new(
        A * inner.A + C * inner.B, B * inner.A + D * inner.B, A * inner.C + C * inner.D, B * inner.C + D * inner.D,
        A * inner.E + C * inner.F + E, B * inner.E + D * inner.F + F);

    public (double X, double Y) At(double x, double y) => (A * x + C * y + E, B * x + D * y + F);
    /// <summary>From the unit square to a rectangle, as what is given in shares of the size of a shape is placed.</summary>
    public static SvgMatrix Onto(SvgBox box) => new(box.Width, 0, 0, box.Height, box.X, box.Y);
    /// <summary>How much larger things become, on average.</summary>
    public double Size => Math.Sqrt(Math.Abs(A * D - B * C));
    /// <summary>Whether circles stay circles.</summary>
    public bool KeepsShape
    {
        get
        {
            double least = 1e-6 * (Math.Abs(A) + Math.Abs(B) + Math.Abs(C) + Math.Abs(D));
            return Math.Abs(A - D) <= least && Math.Abs(B + C) <= least || Math.Abs(A + D) <= least && Math.Abs(B - C) <= least;
        }
    }
}

internal readonly record struct SvgBox(double X, double Y, double Width, double Height)
{
    /// <summary>The rectangle around two, of which one can be none.</summary>
    public static SvgBox? Around(SvgBox? one, SvgBox? other)
    {
        if (one is not { } a || other is not { } b) return one ?? other;
        double x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        return new(x, y, Math.Max(a.X + a.Width, b.X + b.Width) - x, Math.Max(a.Y + a.Height, b.Y + b.Height) - y);
    }
    public bool Overlaps(SvgBox other) => X < other.X + other.Width && other.X < X + Width && Y < other.Y + other.Height && other.Y < Y + Height;
}

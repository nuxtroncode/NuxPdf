using System.Globalization;

namespace NuxPdf.Barcodes;

/// <summary>How large codes are drawn, and when one is too small to be read.</summary>
internal static class CodeSize
{
    /// <summary>The width in points of a square of a QR code that was given no size: 0.68 mm, so that most addresses make a code of an inch.</summary>
    public const double QrModule = 1.92;

    /// <summary>The least width of a square: four dots of a printer with 300 to the inch, 0.34 mm, as the inventor of the QR code advises.</summary>
    public const double LeastQrModule = 0.96;

    /// <summary>
    /// The width in points of the narrowest bar of a barcode that was given no size: 0.375 mm, three dots of a label printer with 203 to the
    /// inch. Bars that do not end between two dots are printed uneven there, and read worst.
    /// </summary>
    public const double Module = 3 * 72 / 203.0;

    /// <summary>The least width of the narrowest bar, in millimeters: what GS1 allows for the number of a product, and what common scanners tell apart.</summary>
    private static double LeastModule(BarcodeType type) => type is BarcodeType.Code128 or BarcodeType.Gs1_128 ? 0.25 : 0.264;

    /// <summary>
    /// The width of the narrowest bar of a barcode that was given no size. For a GS1-128 it is 0.5 mm, four dots at 203 to the inch, as GS1 has it for what is
    /// scanned in a warehouse, or less where the barcode would be wider than the 165.1 mm that GS1 allows.
    /// </summary>
    public static double ModuleOf(Bars bars) => bars.Type == BarcodeType.Gs1_128 ? Math.Min(4 * 72 / 203.0, PdfUnit.Mm(165.1) / bars.Width) : Module;

    /// <summary>The width of a square of a Data Matrix that was given no size: 0.5 mm, four dots at 203 to the inch, as GS1 has it for shops and pharmacies.</summary>
    public const double MatrixModule = 4 * 72 / 203.0;

    /// <summary>What is wrong with a Data Matrix drawn at a width; null when it can be read.</summary>
    public static string? TooSmall(DataMatrix code, double width)
    {
        int across = code.Columns + 2 * DataMatrix.QuietZone;
        double least = PdfUnit.Mm(0.25);
        return width / across >= least * (1 - Tolerance) ? null : string.Create(CultureInfo.InvariantCulture,
            $"The Data Matrix \"{Shown(code.Text, 40)}\" is {Points(width)} wide, so each of its squares is {Math.Floor(width / across / PdfUnit.Mm(1) * 100) / 100:0.00} mm wide; below 0.25 mm many scanners cannot read it. It needs a width of {Up(least * across)} points, or less text.");
    }

    /// <summary>The least height of bars in millimeters, for a scanner that is held in the hand (ISO/IEC 15417).</summary>
    private const double LeastBarHeight = 5;

    // A width that was worked out from a rounded number is no reason for a warning.
    private const double Tolerance = 0.01;

    /// <summary>What is wrong with a QR code drawn at a width, with a light border of so many squares; null when it can be read.</summary>
    public static string? TooSmall(QrCode code, int border, double width)
    {
        int across = code.Size + 2 * border;
        if (width / across >= LeastQrModule * (1 - Tolerance)) return null;
        // Rounded down and up, so that what the message says is less than what is needed, and the width it names is enough.
        return string.Create(CultureInfo.InvariantCulture,
            $"The QR code \"{Shown(code.Text, 40)}\" is {Points(width)} wide, so each of its squares is {Math.Floor(width / across / PdfUnit.Mm(1) * 100) / 100:0.00} mm wide; below 0.34 mm many scanners and phones cannot read it. It needs a width of {Up(LeastQrModule * across)} points, or less text.");
    }

    /// <summary>What is said of a code on a page that has no height for it.</summary>
    public static string NoRoom(string kind, string held) =>
        $"The {kind} \"{Shown(held, 40)}\" has no room: the margins of the page, with its header, its footer and the padding of a table cell, leave no height for it. It is drawn all the same, and may run off the paper. Give the page more room: a taller page, or smaller margins, header, footer or padding.";

    /// <summary>A size that is too small, rounded down to a tenth of a point: rounded up, it could be one that is enough.</summary>
    private static string Points(double size)
    {
        string number = (Math.Floor(size * 10 + 1e-6) / 10).ToString("0.#", CultureInfo.InvariantCulture);
        return number == "1" ? "1 point" : number + " points";
    }

    /// <summary>What is wrong with a barcode drawn in a rectangle, with its value beneath it or without; null when it can be read.</summary>
    public static string? TooSmall(Bars bars, double width, double height, bool text)
    {
        double least = LeastModule(bars.Type), module = width / bars.Width;
        if (module < PdfUnit.Mm(least) * (1 - Tolerance))
            return string.Create(CultureInfo.InvariantCulture,
                $"The barcode \"{Shown(bars.Value, 40)}\" is {Points(width)} wide, so its narrowest bar is {Math.Floor(module / PdfUnit.Mm(1) * 100) / 100:0.00} mm wide; below {least} mm many scanners cannot read it. It needs a width of {Up(PdfUnit.Mm(least) * bars.Width)} points{(!bars.IsProduct ? ", or less text" : "")}.");
        double room = text ? bars.TextRoom(bars.TextSize(module, height)) : 0, bar = PdfUnit.Mm(LeastBarHeight);
        if (height - room >= bar * (1 - Tolerance)) return null;
        // The text takes half of the height at most, so twice the height of the bars is always enough.
        double needed = bar + (text ? Math.Min(bar, bars.TextRoom(bars.TextSize(module))) : 0);
        return string.Create(CultureInfo.InvariantCulture,
            $"The barcode \"{Shown(bars.Value, 40)}\" is {Points(height)} high, so its bars are {Math.Floor((height - room) / PdfUnit.Mm(1) * 10) / 10:0.0} mm high; below {LeastBarHeight} mm many scanners do not find them. It needs a height of {Up(needed)} points.");
    }

    /// <summary>A size rounded up to a tenth of a point, so that the one a message names is enough.</summary>
    private static string Up(double size) => (Math.Ceiling(size * 10 - 1e-6) / 10).ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>The start of what a code holds, on one line: for a message, or for a description.</summary>
    public static string Shown(string text, int length)
    {
        bool whole = text.Length <= length;
        var line = whole ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
        return string.Concat(line.Select(c => char.IsControl(c) ? ' ' : c)) + (whole ? "" : "...");
    }
}

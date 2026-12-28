using System.Globalization;

namespace NuxPdf.Barcodes;

/// <summary>How large codes are drawn, and when one is too small to be read.</summary>
internal static class CodeSize
{
    /// <summary>The width in points of a square of a QR code that was given no size: 0.68 mm, so that most addresses make a code of an inch.</summary>
    public const double QrModule = 1.92;

    /// <summary>The least width of a square: four dots of a printer with 300 to the inch, 0.34 mm, as the inventor of the QR code advises.</summary>
    public const double LeastQrModule = 0.96;

    // A width that was worked out from a rounded number is no reason for a warning.
    private const double Tolerance = 0.01;

    /// <summary>What is wrong with a QR code drawn at a width, with a light border of so many squares; null when it can be read.</summary>
    public static string? TooSmall(QrCode code, int border, double width)
    {
        int across = code.Size + 2 * border;
        if (width / across >= LeastQrModule * (1 - Tolerance)) return null;
        // Rounded down and up, so that what the message says is less than what is needed, and the width it names is enough.
        return string.Create(CultureInfo.InvariantCulture,
            $"The QR code \"{Shown(code.Text, 40)}\" is {Points(width)} wide, so each of its squares is {Math.Floor(width / across / PdfUnit.Mm(1) * 100) / 100:0.00} mm wide; below 0.34 mm many scanners and phones cannot read it. It needs a width of {Math.Ceiling(LeastQrModule * across * 10 - 1e-6) / 10:0.#} points, or less text.");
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

    /// <summary>The start of what a code holds, on one line: for a message, or for a description.</summary>
    public static string Shown(string text, int length)
    {
        bool whole = text.Length <= length;
        var line = whole ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
        return string.Concat(line.Select(c => char.IsControl(c) ? ' ' : c)) + (whole ? "" : "...");
    }
}

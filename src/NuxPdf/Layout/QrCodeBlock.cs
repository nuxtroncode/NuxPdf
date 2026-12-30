using System.ComponentModel;
using NuxPdf.Barcodes;

namespace NuxPdf.Layout;

/// <summary>
/// A QR code that takes its place between the paragraphs of a section, cell, text frame, header or footer. It is black on a white
/// square, which includes the light border that a scanner needs.
/// </summary>
public sealed class QrCodeBlock : Block
{
    /// <summary>
    /// What the code holds. A scanner gives back this text as it is. For GS1 content (<see cref="Gs1"/>) it has the brackets, and the code does not.
    /// </summary>
    public string Text { get; }
    /// <summary>
    /// How wide and high the code is in points, with its light border (<see cref="QuietZone"/>). When null, each of its squares is
    /// 1.92 points wide (0.68 mm), so a longer text makes a larger code: an address of 30 characters about 71 points. The code is
    /// made smaller where the cell, the frame or the page has less room. When null, it is also made smaller, by a quarter at
    /// most, where it could otherwise not be on a page with the heading that is kept with it. Where its squares are then narrower than
    /// 0.34 mm, <see cref="Document.Warnings"/> has a <see cref="LayoutWarningKind.BarcodeTooSmall"/> warning with the width it needs.
    /// That is the least for a good printer: for a label printer leave the width out.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0 or not a number.</exception>
    public double? Width { get => _width; set => _width = CheckWidth(value, nameof(value)); }
    private double? _width;
    internal static double? CheckWidth(double? width, string parameter) => width is { } given ? GivenNumber.SizeOrEndless(given, "The width of a QR code", parameter) : null;
    internal override bool MakesRoom => Width is null;
    /// <summary>How much of the code can be damaged and still be read, <see cref="QrErrorCorrection.Medium"/> unless it is set.</summary>
    /// <exception cref="ArgumentException">The text is too long for a code with this value, which stays as it was.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="QrErrorCorrection"/>.</exception>
    public QrErrorCorrection ErrorCorrection
    {
        get => _errorCorrection;
        set => (Code, _errorCorrection) = (new QrCode(Text, value, nameof(value), nameof(value), Gs1), value);
    }
    private QrErrorCorrection _errorCorrection;
    /// <summary>Whether the code was given GS1 content and is a GS1 QR Code, for scanners in shops and warehouses. False for any other text.</summary>
    public bool Gs1 { get; }
    /// <summary>
    /// Whether the light border that a scanner needs, four squares wide, is a part of the code and of its <see cref="Width"/>. It is
    /// true unless it is set. Set it to false where a rule gives the size of the code without its border, and keep that much
    /// room free around it.
    /// </summary>
    public bool QuietZone { get; set; } = true;
    /// <summary>
    /// What screen readers read aloud. When null or blank, that is "QR code: " and the first 100 characters of the text it holds. Say
    /// what the code is for, in the language of the document: "QR code for the bank transfer".
    /// </summary>
    public string? AltText { get; set; }
    /// <summary>
    /// Whether the code is at the left (the default), in the middle or at the right of the room it has.
    /// <see cref="TextAlignment.Justify"/> counts as left.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="TextAlignment"/>.</exception>
    public TextAlignment Alignment { get => OwnAlignment ?? TextAlignment.Left; set => OwnAlignment = GivenNumber.OneOf(value, "The alignment of a QR code", nameof(value)); }
    internal TextAlignment? OwnAlignment;
    /// <summary>
    /// Space above the code in points, 0 unless it is set. It is left out at the top of a page, and where the code is
    /// the first thing in a table cell or a text frame.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceBefore { get => _spaceBefore; set => _spaceBefore = GivenNumber.Space(value, "The space above a QR code", nameof(value)); }
    private double _spaceBefore;
    /// <summary>Space beneath the code in points, 6 unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceAfter { get => _spaceAfter; set => _spaceAfter = GivenNumber.Space(value, "The space beneath a QR code", nameof(value)); }
    private double _spaceAfter = 6;

    /// <summary>Makes a block that shows a QR code. <see cref="BlockContainer.AddQrCode(string, double?, string?, QrErrorCorrection, bool)"/> makes one and adds it.</summary>
    /// <param name="text">What the code holds: an address, a number or any other text.</param>
    /// <param name="errorCorrection">How much of the code can be damaged and still be read.</param>
    /// <param name="gs1">Whether the text is GS1 content, with each application identifier in brackets before its value, such as "(01)09521234000129(10)A1234". It is
    /// checked, the brackets are left out of the code, and the code is a GS1 QR Code.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty, too long for a QR code, or cut in the middle of a character such as an emoji, or, with <paramref name="gs1"/>, not GS1 content. The message says what is wrong with it.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="errorCorrection"/> is not one of <see cref="QrErrorCorrection"/>.</exception>
    public QrCodeBlock(string text, QrErrorCorrection errorCorrection = QrErrorCorrection.Medium, bool gs1 = false)
    {
        Code = new QrCode(text, errorCorrection, nameof(text), nameof(errorCorrection), gs1);
        (Text, _errorCorrection, Gs1) = (text, errorCorrection, gs1);
    }

    /// <summary>Makes a block that shows a QR code. This is the constructor without the choice of GS1 content, for programs that were built with Preview 5 or earlier.</summary>
    /// <param name="text">What the code holds.</param>
    /// <param name="errorCorrection">How much of the code can be damaged and still be read.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public QrCodeBlock(string text, QrErrorCorrection errorCorrection) : this(text, errorCorrection, gs1: false) { }

    internal QrCode Code { get; private set; }
    /// <summary>The light border, in squares of the code.</summary>
    internal int Border => QuietZone ? QrCode.QuietZone : 0;
    internal string DescriptionIn(string? language) => string.IsNullOrWhiteSpace(AltText) ? OwnWords.For(language).QrCode + ": " + CodeSize.Shown(Text, 100) : AltText;

    /// <summary>The width and the height the code is shown at where there is room for the given width.</summary>
    internal double SizeIn(double available) => Math.Min(Width ?? (Code.Size + 2 * Border) * CodeSize.QrModule, available);
}

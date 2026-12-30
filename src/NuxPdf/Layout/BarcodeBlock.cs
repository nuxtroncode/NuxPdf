using NuxPdf.Barcodes;

namespace NuxPdf.Layout;

/// <summary>
/// A barcode that takes its place between the paragraphs of a section, cell, text frame, header or footer. It is black on a white
/// rectangle, which includes the light space that a scanner needs at both sides, and its value stands beneath the bars.
/// </summary>
public sealed class BarcodeBlock : Block
{
    /// <summary>What the barcode holds. A scanner gives it back as it is, but for the brackets of a <see cref="BarcodeType.Gs1_128"/>, which stand beneath the bars and are not in the code.</summary>
    public string Value => Bars.Value;
    /// <summary>The kind of barcode.</summary>
    public BarcodeType Type => Bars.Type;
    /// <summary>
    /// How wide the barcode is in points, with the light space at both sides. When null, its narrowest bar is 0.375 mm wide, so a
    /// longer value makes a wider barcode, and the number of a product is about 120 points wide. For a <see cref="BarcodeType.Gs1_128"/> it is 0.5 mm, or less where the barcode would be
    /// wider than the 165.1 mm that GS1 allows. It is made narrower where the cell, the
    /// frame or the page has less room. Where its narrowest bar is then below 0.25 mm, or 0.264 mm for the number
    /// of a product, <see cref="Document.Warnings"/> has a <see cref="LayoutWarningKind.BarcodeTooSmall"/> warning with the width it
    /// needs. That is the least for a good printer: for a label printer leave the width out.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0 or not a number.</exception>
    public double? Width { get => _width; set => _width = CheckWidth(value, nameof(value)); }
    private double? _width;
    internal static double? CheckWidth(double? width, string parameter) => width is { } given ? GivenNumber.SizeOrEndless(given, "The width of a barcode", parameter) : null;
    /// <summary>
    /// How high the barcode is in points, with its value beneath. When null, the bars are half an inch high, or 15% of the width where
    /// that is more, and those of the number of a product about an inch, as shops want them; those of a <see cref="BarcodeType.Gs1_128"/> 31.75 mm, as GS1 wants them on a pallet. The bars are made lower, and keep
    /// their width, where a page has less room, and when it is null also, by a quarter at most, where the barcode could otherwise not
    /// be on a page with the heading that is kept with it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, above 2,147,483,647 or not a number.</exception>
    public double? Height { get => _height; set => _height = CheckHeight(value, nameof(value)); }
    private double? _height;
    internal static double? CheckHeight(double? height, string parameter) => GivenNumber.Size(height, "The height of a barcode", parameter);
    internal override bool MakesRoom => Height is null;
    /// <summary>
    /// Whether the value stands beneath the bars in the font of the document, for people to read. It is true unless it is set. A control
    /// character is shown as a space.
    /// </summary>
    public bool ShowText { get; set; } = true;
    /// <summary>
    /// What screen readers read aloud. When null or blank, that is "Barcode: " and the first 100 characters of the value. Say what
    /// it is for, in the language of the document: "Barcode of the order number 4711".
    /// </summary>
    public string? AltText { get; set; }
    /// <summary>
    /// Whether the barcode is at the left (the default), in the middle or at the right of the room it has.
    /// <see cref="TextAlignment.Justify"/> counts as left.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="TextAlignment"/>.</exception>
    public TextAlignment Alignment { get => OwnAlignment ?? TextAlignment.Left; set => OwnAlignment = GivenNumber.OneOf(value, "The alignment of a barcode", nameof(value)); }
    internal TextAlignment? OwnAlignment;
    /// <summary>
    /// Space above the barcode in points, 0 unless it is set. It is left out at the top of a page, and where the barcode is
    /// the first thing in a table cell or a text frame.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceBefore { get => _spaceBefore; set => _spaceBefore = GivenNumber.Space(value, "The space above a barcode", nameof(value)); }
    private double _spaceBefore;
    /// <summary>Space beneath the barcode in points, 6 unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceAfter { get => _spaceAfter; set => _spaceAfter = GivenNumber.Space(value, "The space beneath a barcode", nameof(value)); }
    private double _spaceAfter = 6;

    /// <summary>Makes a block that shows a barcode. <see cref="BlockContainer.AddBarcode"/> makes one and adds it.</summary>
    /// <param name="value">What the barcode holds.</param>
    /// <param name="type">The kind of barcode.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is something that the kind of barcode cannot hold. The message says what is wrong with it.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not one of <see cref="BarcodeType"/>.</exception>
    public BarcodeBlock(string value, BarcodeType type = BarcodeType.Code128) => Bars = new Bars(value, type, nameof(value), nameof(type));

    internal Bars Bars { get; }
    internal string DescriptionIn(string? language) => string.IsNullOrWhiteSpace(AltText) ? OwnWords.For(language).Barcode + ": " + CodeSize.Shown(Value, 100) : AltText;

    /// <summary>The size the barcode is shown at where there is room for the given width.</summary>
    internal (double Width, double Height) SizeIn(double available)
    {
        double width = Math.Min(Width ?? Bars.Width * CodeSize.ModuleOf(Bars), available);
        return (width, Height ?? Bars.HeightAt(width, ShowText));
    }
}

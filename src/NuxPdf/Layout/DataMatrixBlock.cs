using NuxPdf.Barcodes;

namespace NuxPdf.Layout;

/// <summary>
/// A Data Matrix, the small code of squares on parts and medicine, that takes its place between the paragraphs of a section, cell, text frame, header or footer. It is
/// black on a white rectangle, which includes the light border that a scanner needs, one square wide.
/// </summary>
public sealed class DataMatrixBlock : Block
{
    /// <summary>
    /// What the code holds. A scanner gives back this text as it is. For GS1 content (<see cref="Gs1"/>) it has the brackets, and the code does not.
    /// </summary>
    public string Text => Code.Text;
    /// <summary>Whether the code was given GS1 content and is a GS1 DataMatrix, as medicine has it. False for any other text.</summary>
    public bool Gs1 => Code.Gs1;
    /// <summary>Whether the code is low and wide, and not a square.</summary>
    public bool Rectangular { get; }
    /// <summary>
    /// How wide the code is in points, with its light border; its height follows. When null, each of its squares is 0.5 mm wide, so a longer text makes a larger code: 17 letters
    /// and digits about 10 mm. The code is made smaller where the cell, the frame or the page has less room. When null, it is also made smaller, by a quarter at most, where it
    /// could otherwise not be on a page with the heading that is kept with it. Where its squares are then narrower than 0.25 mm, <see cref="Document.Warnings"/> has a
    /// <see cref="LayoutWarningKind.BarcodeTooSmall"/> warning with the width it needs. That is the least for a good printer: for a label printer leave the width out.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0 or not a number.</exception>
    public double? Width { get => _width; set => _width = CheckWidth(value, nameof(value)); }
    private double? _width;
    internal static double? CheckWidth(double? width, string parameter) => width is { } given ? GivenNumber.SizeOrEndless(given, "The width of a Data Matrix", parameter) : null;
    internal override bool MakesRoom => Width is null;
    /// <summary>
    /// What screen readers read aloud. When null or blank, that is "Data Matrix: " and the first 100 characters of the text. Say what the code is for, in the language of the
    /// document: "Code of the spare part 6204".
    /// </summary>
    public string? AltText { get; set; }
    /// <summary>
    /// Whether the code is at the left (the default), in the middle or at the right of the room it has.
    /// <see cref="TextAlignment.Justify"/> counts as left.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="TextAlignment"/>.</exception>
    public TextAlignment Alignment { get => OwnAlignment ?? TextAlignment.Left; set => OwnAlignment = GivenNumber.OneOf(value, "The alignment of a Data Matrix", nameof(value)); }
    internal TextAlignment? OwnAlignment;
    /// <summary>
    /// Space above the code in points, 0 unless it is set. It is left out at the top of a page, and where the code is
    /// the first thing in a table cell or a text frame.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceBefore { get => _spaceBefore; set => _spaceBefore = GivenNumber.Space(value, "The space above a Data Matrix", nameof(value)); }
    private double _spaceBefore;
    /// <summary>Space beneath the code in points, 6 unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceAfter { get => _spaceAfter; set => _spaceAfter = GivenNumber.Space(value, "The space beneath a Data Matrix", nameof(value)); }
    private double _spaceAfter = 6;

    /// <summary>Makes a block that shows a Data Matrix. <see cref="BlockContainer.AddDataMatrix"/> makes one and adds it.</summary>
    /// <param name="text">What the code holds: a number, a name or any other text, up to 1,304 bytes, 1,954 letters and digits or 2,608 digits.</param>
    /// <param name="gs1">Whether the text is GS1 content, with each application identifier in brackets before its value, such as "(01)09521234000129(17)271231(10)A1234". It
    /// is checked, the brackets are left out of the code, and the code is a GS1 DataMatrix, as medicine has it.</param>
    /// <param name="rectangular">Whether the code is low and wide, for a narrow place, and not a square. It has room for much less: 98 digits or 72 letters.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty, too long, cut in the middle of a character such as an emoji, or, with <paramref name="gs1"/>, not GS1
    /// content. The message says what is wrong with it.</exception>
    public DataMatrixBlock(string text, bool gs1 = false, bool rectangular = false) => (Code, Rectangular) = (new DataMatrix(text, gs1, rectangular, nameof(text)), rectangular);

    internal DataMatrix Code { get; }
    internal string Description => string.IsNullOrWhiteSpace(AltText) ? "Data Matrix: " + CodeSize.Shown(Text, 100) : AltText;

    /// <summary>The size the code is shown at where there is room for the given width.</summary>
    internal (double Width, double Height) SizeIn(double available)
    {
        const int border = 2 * DataMatrix.QuietZone;
        double width = Math.Min(Width ?? (Code.Columns + border) * CodeSize.MatrixModule, available);
        return (width, width * (Code.Rows + border) / (Code.Columns + border));
    }
}

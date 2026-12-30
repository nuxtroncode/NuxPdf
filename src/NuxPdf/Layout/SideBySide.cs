using System.Collections.ObjectModel;

namespace NuxPdf.Layout;

/// <summary>
/// A row of boxes beside each other: an address beside the data of an invoice, a picture beside text, a row of cards. <see cref="BlockContainer.AddSideBySide"/> adds one.
/// </summary>
/// <remarks>
/// <para>It is no table. A screen reader reads the first box from its top to its end, then the next, and says nothing of rows and cells. For data in
/// rows and columns use a <see cref="Table"/>.</para>
/// <para>All boxes are as high as the highest. They stay together on a page where they fit on one. Where they do not, each goes on in its place on the next page, and
/// one that has ended has no frame there. The part on each page has a border and corners of its own.</para>
/// <para>In an RTF file it is a table without lines, as RTF has nothing else for it.</para>
/// </remarks>
/// <example>
/// <code>
/// // using NuxPdf.Layout;
/// var doc = new Document { Title = "Invoice 42" };
/// var top = doc.AddSection().AddSideBySide();
/// top.AddBox().AddParagraph("Ann Example\n1 Mill Lane\nSpringfield");
/// top.AddBox(width: 160).AddParagraph("Invoice 42\n13 January 2027");
/// doc.Save("side-by-side.pdf");
/// </code>
/// </example>
public sealed class SideBySide : Block
{
    /// <summary>The boxes from left to right. <see cref="AddBox"/> adds one.</summary>
    public Collection<Box> Boxes => _boxes ?? Interlocked.CompareExchange(ref _boxes, new(BoxList), null) ?? _boxes;
    private Collection<Box>? _boxes;
    internal readonly List<Box> BoxList = new();
    /// <summary>Whether it is the light background of a block of code (<see cref="BlockContainer.AddMarkdown"/>), so that no warning speaks of boxes the program never made.</summary>
    internal bool IsCode;

    /// <summary>The space between two boxes in points, 12 unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double Gap { get => _gap; set => _gap = GivenNumber.Size(value, "The gap between two boxes", nameof(value)); }
    private double _gap = 12;

    /// <summary>Space above the boxes in points, 4 unless it is set. It is left out at the top of a page.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceBefore { get => _spaceBefore; set => _spaceBefore = GivenNumber.Space(value, "The space above boxes", nameof(value)); }
    private double _spaceBefore = 4;
    /// <summary>Space beneath the boxes in points, 10 unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceAfter { get => _spaceAfter; set => _spaceAfter = GivenNumber.Space(value, "The space beneath boxes", nameof(value)); }
    private double _spaceAfter = 10;

    /// <summary>Adds a box at the right of the others and returns it, to be filled as a section is.</summary>
    /// <param name="width">Its width in points, with its padding, or null: the boxes without a width share what is left in equal parts.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0, larger than 2,147,483,647 or not a number.</exception>
    public Box AddBox(double? width = null)
    {
        var box = new Box { ContentOf = this };
        if (width is { } points) box.Width = GivenNumber.Size(points, "The width of a box", nameof(width));
        BoxList.Add(box);
        return box;
    }

    /// <summary>
    /// The boxes as the row of a table without lines, which is how they are laid out and how they are in an RTF file. Every second column is a gap.
    /// The cells hold the lists of the boxes themselves.
    /// </summary>
    internal Table AsTable()
    {
        var table = new Table { Boxes = this, Border = null, CellPadding = 0, SpaceBefore = SpaceBefore, SpaceAfter = SpaceAfter };
        if (BoxList.Count == 0) return table;
        if (BoxList.Count > MostBoxes) throw new InvalidOperationException(FormattableString.Invariant($"A row of boxes has {BoxList.Count:N0} boxes, and it can have {MostBoxes} at most."));
        var row = table.AddRow();
        foreach (var box in BoxList)
        {
            if (table.ColumnList.Count > 0) { table.AddColumn(Gap); row.AddCell(); }
            table.AddColumn(box.Width);
            row.CellList.Add(new TableCell(box.BlockList, box.Padding) { Row = row, OwnRadius = box.CornerRadius, OwnBackgroundEnd = box.BackgroundEnd, Background = box.Background, Borders = box.Border is null ? null : Borders.All(box.Border), VerticalAlignment = box.VerticalAlignment });
        }
        return table;
    }

    private const int MostBoxes = Table.MostColumns / 2;

    /// <summary>Which box a column of <see cref="AsTable"/> is; both are counted from 1.</summary>
    internal static int NumberOf(int column) => (column + 1) / 2;
}

/// <summary>One of the boxes of a <see cref="SideBySide"/>. It holds what a section can hold. <see cref="SideBySide.AddBox"/> makes one.</summary>
public sealed class Box : BlockContainer
{
    internal Box() { }

    /// <summary>The width in points, with the padding. Null, the default, for an equal share of what the boxes with a width leave.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double? Width { get => _width; set => _width = GivenNumber.Size(value, "The width of a box", nameof(value)); }
    private double? _width;
    /// <summary>The color behind the content, down to the end of the highest box. Null, the default, for none.</summary>
    public PdfColor? Background { get; set; }
    /// <summary>
    /// The color at the right edge, which <see cref="Background"/> changes into from the left edge on. Null, the default, for one color. A box that has it without a
    /// <see cref="Background"/> is refused with an <see cref="InvalidOperationException"/> when the document is laid out.
    /// </summary>
    public PdfColor? BackgroundEnd { get; set; }
    /// <summary>The line around the box. Null, the default, for none.</summary>
    public PdfPen? Border { get; set; }
    /// <summary>
    /// The radius of the four corners in points. The default is 0, for square corners. More than half of the shorter side counts as half of it. Where the padding is too
    /// small to keep the content out of the corners, pictures, the colors and lines of a table and the lines of paragraphs are cut off there. Text is not.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double CornerRadius { get => _cornerRadius; set => _cornerRadius = GivenNumber.Size(value, "The radius of the corners of a box", nameof(value)); }
    private double _cornerRadius;
    /// <summary>The space between the edge of the box and its content in points, on all four sides. The default is 0.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double Padding { get => _padding; set => _padding = GivenNumber.Size(value, "The padding of a box", nameof(value)); }
    private double _padding;
    /// <summary>Where the content is when another box is higher. The default is at the top.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="NuxPdf.VerticalAlignment"/>.</exception>
    public VerticalAlignment VerticalAlignment { get => _vertical; set => _vertical = GivenNumber.OneOf(value, "The vertical alignment of a box", nameof(value)); }
    private VerticalAlignment _vertical;
}

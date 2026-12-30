using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace NuxPdf.Layout;

/// <summary>
/// Text formatting. Unset properties are inherited from the enclosing element. For formatting that many
/// paragraphs share under a name, paragraph formatting included, see <see cref="ParagraphStyle"/>.
/// </summary>
public sealed class TextStyle
{
    /// <summary>The refusal of null for a property that holds the settings of text.</summary>
    internal static ArgumentNullException Missing(string property) =>
        new(property, $"{property} is null. Give a new {nameof(TextStyle)} for one that sets nothing.");

    /// <summary>The font family of the text; null inherits it.</summary>
    public PdfFontFamily? Font { get; set; }
    /// <summary>
    /// The font size in points; null inherits it. Superscript and subscript are drawn at 0.62 of it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double? Size { get => _size; set => _size = GivenNumber.Size(value, "The size of text", nameof(value)); }
    private double? _size;
    /// <summary>The color of the text and of its underline; null inherits it.</summary>
    public PdfColor? Color { get; set; }
    /// <summary>
    /// True for bold, false for text that is not bold where what is around it is; null inherits it.
    /// </summary>
    public bool? Bold { get; set; }
    /// <summary>
    /// True for italic, false for upright text where what is around it is italic; null inherits it.
    /// </summary>
    public bool? Italic { get; set; }
    /// <summary>
    /// True for a line beneath the text, false for none where what is around it has one; null inherits it.
    /// </summary>
    public bool? Underline { get; set; }
    /// <summary>
    /// True for a line through the text, as through an old price, false for none where what is around it has one; null inherits it.
    /// </summary>
    public bool? Strikethrough { get; set; }
    /// <summary>The color behind the words, as of a marker pen; null inherits it.</summary>
    public PdfColor? Highlight { get; set; }
    /// <summary>
    /// Space added after each letter, in points, as for a title in capitals; below 0 the letters are closer; null inherits it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double? LetterSpacing { get => _letterSpacing; set => _letterSpacing = CheckLetterSpacing(value); }
    private double? _letterSpacing;
    internal static double? CheckLetterSpacing(double? spacing) => spacing is { } given ? GivenNumber.Place(given, "The space between letters", "value") : null;
    /// <summary>Smaller text raised above the baseline, as in "1st" or "m2".</summary>
    public bool? Superscript { get; set; }
    /// <summary>Smaller text lowered below the baseline, as in "H2O".</summary>
    public bool? Subscript { get; set; }

    /// <summary>
    /// The language of the words, such as "de" or "fr-CA", where they are in another one than the text around them, as in "The contract calls this Treu und
    /// Glauben"; null is the language of what is around them. A screen reader then says them in it, and they are divided by the patterns of that language.
    /// It changes nothing of how they look. On the text style of a paragraph, a table, a row, a cell or a text frame it is the language of the paragraphs in it, unless
    /// one has a <see cref="Paragraph.Language"/> of its own.
    /// </summary>
    /// <exception cref="ArgumentException">The value is no name of a language.</exception>
    public string? Language { get => _language; set => _language = Paragraph.CheckLanguage(value); }
    private string? _language;

    internal ResolvedStyle ApplyTo(ResolvedStyle s)
    {
        // Most cells, rows and tables say nothing of their text, and share the style of what they are in.
        if (Font is null && Size is null && Color is null && Bold is null && Italic is null && Underline is null && Superscript is null && Subscript is null
            && Strikethrough is null && Highlight is null && LetterSpacing is null && _language is null) return s;
        // Setting either property decides the position; leaving both unset inherits it.
        sbyte shift = Superscript == true ? (sbyte)1 : Subscript == true ? (sbyte)-1 : Superscript.HasValue || Subscript.HasValue ? (sbyte)0 : s.Shift;
        return new(Font ?? s.Font, Size ?? s.Size, Color ?? s.Color, Bold ?? s.Bold, Italic ?? s.Italic, Underline ?? s.Underline, shift,
            TextExtras.Over(s.Extras, Strikethrough, Highlight, LetterSpacing, _language));
    }
}

/// <summary>What few texts have. One reference in the style of every piece of text, null for nearly all of them.</summary>
internal sealed record TextExtras(bool Strikethrough, PdfColor? Highlight, double LetterSpacing, string? Language = null)
{
    public static TextExtras? Over(TextExtras? inherited, bool? strikethrough, PdfColor? highlight, double? letterSpacing, string? language = null)
    {
        if (strikethrough is null && highlight is null && letterSpacing is null && language is null) return inherited;
        var made = new TextExtras(strikethrough ?? inherited?.Strikethrough ?? false, highlight ?? inherited?.Highlight, letterSpacing ?? inherited?.LetterSpacing ?? 0, language ?? inherited?.Language);
        return made.OrNone;
    }

    private TextExtras? OrNone => this is { Strikethrough: false, Highlight: null, LetterSpacing: 0, Language: null } ? null : this;

    /// <summary>The same without the language, for text that is in the language of its paragraph.</summary>
    public TextExtras? InTheLanguageAround => (this with { Language = null }).OrNone;
}

/// <summary>A text style with every property decided, after inherited values are filled in.</summary>
/// <param name="Font">Font family the text is set in.</param>
/// <param name="Size">Font size in points.</param>
/// <param name="Color">Text colour.</param>
/// <param name="Bold">Whether the bold face is used.</param>
/// <param name="Italic">Whether the italic face is used.</param>
/// <param name="Underline">Whether the text is underlined.</param>
/// <param name="Shift">1 for superscript, -1 for subscript, 0 for text on the baseline.</param>
/// <param name="Extras">Its line through the text, highlight, letter spacing and language, or null for none of them.</param>
internal sealed record ResolvedStyle(PdfFontFamily Font, double Size, PdfColor Color, bool Bold, bool Italic, bool Underline, sbyte Shift = 0, TextExtras? Extras = null)
{
    internal const double ShiftedScale = 0.62;
    /// <summary>For where no text is laid out that asks for one, so that it is never null.</summary>
    public static readonly ResolvedStyle None = new(PdfFontFamily.Helvetica, 0, PdfColor.Black, false, false, false);

    public PdfFont ToFont(bool divided = false)
    {
        var (face, fakeBold, fakeItalic) = Font.Resolve(Bold, Italic);
        var font = new PdfFont(face, Shift == 0 ? Size : Size * ShiftedScale) { SyntheticBold = fakeBold, SyntheticItalic = fakeItalic, LetterSpacing = Extras?.LetterSpacing ?? 0 };
        return !Font.IsDivided ? font : new PdfFont(font, (Font.Asked ?? Font).Get(Bold, Italic), Font.Fallback, Bold, Italic, divided);
    }

    /// <summary>Distance the text is moved up from the line's baseline (negative moves it down).</summary>
    public double Rise => Shift > 0 ? Size * 0.34 : Shift < 0 ? -Size * 0.14 : 0;
}

/// <summary>
/// The space between the edges of the paper and the text, in points: 72 is one inch, and <see cref="PdfUnit.Mm"/> turns
/// millimeters into points.
/// </summary>
/// <param name="Top">The top margin in points. A header that reaches further down moves the text down.</param>
/// <param name="Right">The right margin in points.</param>
/// <param name="Bottom">The bottom margin in points. A footer that reaches further up makes the page's text end
/// higher.</param>
/// <param name="Left">The left margin in points.</param>
/// <exception cref="ArgumentOutOfRangeException">A margin is beyond 2,147,483,647 either way, or not a number.</exception>
public readonly record struct Margins(double Top, double Right, double Bottom, double Left)
{
    private readonly double _top = Check(Top, nameof(Top));
    private readonly double _right = Check(Right, nameof(Right));
    private readonly double _bottom = Check(Bottom, nameof(Bottom));
    private readonly double _left = Check(Left, nameof(Left));

    private static double Check(double margin, string side) => GivenNumber.Place(margin, $"The {side} margin", side);

    /// <summary>The top margin in points. A header that reaches further down moves the text down.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double Top { get => _top; init => _top = Check(value, nameof(Top)); }
    /// <summary>The right margin in points.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double Right { get => _right; init => _right = Check(value, nameof(Right)); }
    /// <summary>The bottom margin in points. A footer that reaches further up makes the page's text end higher.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double Bottom { get => _bottom; init => _bottom = Check(value, nameof(Bottom)); }
    /// <summary>The left margin in points.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double Left { get => _left; init => _left = Check(value, nameof(Left)); }

    /// <summary>Makes four margins of the same width, in points.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The width is beyond 2,147,483,647 either way, or not a number.</exception>
    public Margins(double all) : this(GivenNumber.Place(all, "The margin", nameof(all)), all, all, all) { }

    /// <summary>The margins as text, with a decimal point in every language.</summary>
    public override string ToString() => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"{nameof(Margins)} {{ {nameof(Top)} = {Top}, {nameof(Right)} = {Right}, {nameof(Bottom)} = {Bottom}, {nameof(Left)} = {Left} }}");
}

/// <summary>
/// The paper of a section and what is left free on it. Give it to <see cref="Document.PageSetup"/> for all sections
/// or to <see cref="Section.PageSetup"/> for one.
/// </summary>
/// <example>
/// <code>
/// // using NuxPdf; using NuxPdf.Layout;
/// var doc = new Document();
/// doc.PageSetup = new PageSetup { Size = PageSize.A4, Landscape = true, Margins = new Margins(PdfUnit.Mm(20)) };
/// doc.AddSection().AddParagraph("A4, landscape, with margins of 20 mm.");
/// doc.Save("landscape.pdf");
/// </code>
/// </example>
public sealed class PageSetup
{
    /// <summary>
    /// The size of the paper. Unless it is set, it is the one that is usual in the country of <see cref="Document.Language"/>: <see cref="PageSize.Letter"/> for "en-US",
    /// as a document has it from the start, and for Canada, Mexico, the Philippines and some countries of Latin America, and <see cref="PageSize.A4"/> for all others. A language
    /// without a country is taken for its main one: "en" has Letter, "de" and "es" have A4. Set the language before you work out places from this size. Where several documents have
    /// one <see cref="PageSetup"/> without a size, each is laid out on its own paper, and this is that of the document whose <see cref="Document.PageSetup"/>, or whose section, was read last.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The width or the height set is not a number from 0.000000000001 to 2,147,483,647. The size stays as it was.
    /// </exception>
    public PageSize Size
    {
        get => _size ?? UsualPaper.For(Spoken is { } its ? its.Tag : "en-US");
        set
        {
            PdfPage.CheckNewSize(value, nameof(value), "PageSetup.Size");
            _size = value;
        }
    }
    private PageSize? _size;
    /// <summary>The language of the document it was last given to or read from. Null where it was given to none.</summary>
    internal SpokenLanguage? Spoken;
    /// <summary>These settings, as those of a document in this language: one object can be given to several, and says the size of the one it is read from.</summary>
    internal PageSetup Of(SpokenLanguage? spoken)
    {
        if (spoken != null && !ReferenceEquals(Spoken, spoken)) Spoken = spoken;
        return this;
    }
    /// <summary>The settings for a document in this language: these, or a copy with the size that goes by it. One object can be given to several documents.</summary>
    internal PageSetup In(string? language)
    {
        if (_size != null) return this;
        var sized = Clone();
        sized._size = UsualPaper.For(language);
        return sized;
    }
    /// <summary>
    /// Whether the longer side of the paper goes across. The default is false, which takes <see cref="Size"/> as it
    /// is: a size that is wider than high stays so.
    /// </summary>
    public bool Landscape { get; set; }
    /// <summary>The free space at the four edges of the paper. The default is 72 points, one inch, at each.</summary>
    public Margins Margins { get; set; } = new(72);
    /// <summary>
    /// Distance from the top edge of the page to the top of the header, in points; 36 unless it is set. The text of a
    /// section keeps some height whatever is set: see <see cref="Section.Header"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double HeaderDistance { get => _headerDistance; set => _headerDistance = GivenNumber.Place(value, "The distance of the header", nameof(value)); }
    private double _headerDistance = 36;
    /// <summary>
    /// Distance from the bottom edge of the page to the bottom of the footer, in points; 36 unless it is set. The text
    /// of a section keeps some height whatever is set: see <see cref="Section.Footer"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double FooterDistance { get => _footerDistance; set => _footerDistance = GivenNumber.Place(value, "The distance of the footer", nameof(value)); }
    private double _footerDistance = 36;

    /// <summary>
    /// A copy to change for one section without changing this one. A new <see cref="PageSetup"/> starts without a <see cref="Size"/> of its own
    /// instead.
    /// </summary>
    public PageSetup Clone() => (PageSetup)MemberwiseClone();
    internal PageSize Effective => Landscape ? Size.Landscape() : Size;
}

/// <summary>Anything that takes part in the top-to-bottom flow of a document.</summary>
/// <remarks>NuxPdf has all the kinds of block there are. A program does not derive one of its own: nothing would draw it.</remarks>
public abstract class Block
{
    private protected Block() { }

    /// <summary>
    /// What the block was last added to with <see cref="BlockContainer.Add{T}"/> or one of the methods that
    /// use it. Null for a block that was put into a list directly. It is there for reading a paragraph's
    /// values before the document is laid out; the layout does not use it.
    /// </summary>
    internal BlockContainer? Container;

    /// <summary>The item of a list or the quotation that a block of <see cref="BlockContainer.AddMarkdown"/> is in, for its tag. Null for every other block.</summary>
    internal BlockGroup? Group;

    /// <summary>
    /// Whether it is a picture without a width of its own, or a barcode without a height. One that could not be on a page with the heading that is kept with it
    /// is made smaller, by a quarter at most, so that it can.
    /// </summary>
    internal virtual bool MakesRoom => false;
}

/// <summary>An item of a list, or a quotation, that blocks are in.</summary>
internal sealed class BlockGroup(BlockGroup? outer, object? list)
{
    /// <summary>The item or the quotation that this one is in, or null for none.</summary>
    public readonly BlockGroup? Outer = outer;
    /// <summary>For an item, what stands for its list: the same object for all items of one. Null for a quotation.</summary>
    public readonly object? List = list;
}

/// <summary>Forces the content that follows onto a new page.</summary>
public sealed class PageBreak : Block
{
    /// <summary>
    /// Null (the default) starts a new page in any case. A height in points starts one only where less than that is left on
    /// the page for text. More than a page has room for counts as all of its room.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double? UnlessRoomFor { get => _unlessRoomFor; set => _unlessRoomFor = GivenNumber.Size(value, "The room that a page break looks for", nameof(value)); }
    private double? _unlessRoomFor;
}

/// <summary>Blocks that stay on one page together, where a page has room for all of them (<see cref="BlockContainer.AddKeepTogether"/>).</summary>
internal sealed class KeptBlocks : Block
{
    public BlockContainer Content { get; }
    public KeptBlocks() => Content = new BlockContainer { ContentOf = this };
}

/// <summary>Empty vertical space.</summary>
public sealed class Spacer : Block
{
    /// <summary>
    /// The height of the space in points. What does not fit at the bottom of a page is dropped and does not go on to
    /// the next page. It is 0 or more; to move what follows up, give that a negative space above it.
    /// <see cref="double.PositiveInfinity"/> is space to the end of the page; in a table cell it is as tall as the paper,
    /// and what follows it in the cell starts the next page.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0 or not a number.</exception>
    public double Height { get => _height; set => _height = Check(value, nameof(value)); }
    private double _height;
    private static double Check(double height, string parameter) => GivenNumber.SizeOrEndless(height, "The height of a spacer", parameter);
    /// <summary>
    /// Makes a space of a height in points. <see cref="BlockContainer.AddSpacer"/> makes one and adds it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The height is below 0 or not a number.</exception>
    public Spacer(double height) => _height = Check(height, nameof(height));
}

/// <summary>A horizontal line across the available width.</summary>
public sealed class HorizontalLine : Block
{
    /// <summary>
    /// The width in points, color and dashes of the line. The default is gray and 0.75 points wide.
    /// </summary>
    public PdfPen Pen
    {
        get => _pen;
        set => _pen = value ?? throw new ArgumentNullException(nameof(Pen), $"{nameof(Pen)} is null. A horizontal line needs one: give it a {nameof(PdfPen)}, or leave the line out.");
    }
    private PdfPen _pen = new(PdfColor.Gray, 0.75);
    /// <summary>
    /// Space above the line in points, 6 unless it is set. It is left out at the top of a page, and where the line is
    /// the first thing in a table cell or a text frame.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceBefore { get => _spaceBefore; set => _spaceBefore = GivenNumber.Space(value, "The space above a horizontal line", nameof(value)); }
    private double _spaceBefore = 6;
    /// <summary>Space beneath the line in points, 6 unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceAfter { get => _spaceAfter; set => _spaceAfter = GivenNumber.Space(value, "The space beneath a horizontal line", nameof(value)); }
    private double _spaceAfter = 6;
}

/// <summary>
/// An image that takes its place between the paragraphs of a section, cell, header or footer, as wide as
/// <see cref="Width"/> says and as high as its shape then asks for.
/// </summary>
public sealed class ImageBlock : Block
{
    /// <summary>The image that is shown.</summary>
    public PdfImage Image { get; }
    /// <summary>
    /// Display width in points. When null, the image has the size that the resolution its file states gives it, or
    /// that of 96 pixels to the inch where the file states none, limited to the available width. The height follows
    /// from the width. In the text and in a table cell, an image that is then taller than a page has room for is made
    /// smaller, in proportion. When null, the image is also made smaller, by a quarter of its height at most, where it
    /// could otherwise not be on a page with the heading that is kept with it or the header rows above its row.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0 or not a number.</exception>
    public double? Width { get => _width; set => _width = CheckWidth(value, nameof(value)); }
    private double? _width;
    internal static double? CheckWidth(double? width, string parameter) => width is { } given ? GivenNumber.SizeOrEndless(given, "The width of an image", parameter) : null;
    internal override bool MakesRoom => Width is null;
    /// <summary>
    /// Whether the image is at the left (the default), in the middle or at the right of the room it has.
    /// <see cref="TextAlignment.Justify"/> counts as left.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="TextAlignment"/>.</exception>
    public TextAlignment Alignment { get => OwnAlignment ?? TextAlignment.Left; set => OwnAlignment = GivenNumber.OneOf(value, "The alignment of an image", nameof(value)); }
    internal TextAlignment? OwnAlignment;
    /// <summary>
    /// Space above the image in points, 0 unless it is set. It is left out at the top of a page, and where the image is
    /// the first thing in a table cell or a text frame.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceBefore { get => _spaceBefore; set => _spaceBefore = GivenNumber.Space(value, "The space above an image", nameof(value)); }
    private double _spaceBefore;
    /// <summary>Space beneath the image in points, 6 unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceAfter { get => _spaceAfter; set => _spaceAfter = GivenNumber.Space(value, "The space beneath an image", nameof(value)); }
    private double _spaceAfter = 6;
    /// <summary>
    /// Description read aloud by screen readers. Leave null only for purely decorative images,
    /// which are then marked as artifacts in tagged output. A document saved with <see cref="Document.PdfUA"/> refuses null: an empty text says that the image is decoration.
    /// </summary>
    public string? AltText { get; set; }
    /// <summary>
    /// Makes a block that shows an image. <see cref="BlockContainer.AddImage"/> makes one and adds it.
    /// </summary>
    public ImageBlock(PdfImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        Image = image;
    }

    /// <summary>The size the image is shown at where there is room for the given width.</summary>
    internal (double Width, double Height) SizeIn(double available)
    {
        double width = Math.Min(Width ?? Image.NaturalWidth, available);
        return (width, Image.HeightAt(width));
    }
}

// NoteNumber: the number that a footnote starts with, in the paragraph it is laid out as (Paragraph.AsFootnote).
internal enum InlineKind { Text, PageNumber, PageCount, DocumentPageNumber, DocumentPageCount, LineBreak, Tab, PageReference, Field, Footnote, NoteNumber, CarriedValue }

/// <summary>
/// The target of a page number: itself, so that in a cell of a table each finds the page it stands on as a reference
/// finds its bookmark. (Two inlines that hold the same are equal, so the inline cannot be the key.)
/// </summary>
internal sealed class PageNumberPlace;

// Target: for internal links and page references, a bookmark name or the target paragraph; for the mark of a footnote, the footnote.
internal sealed record Inline(InlineKind Kind, string Text, TextStyle? Style, string? Link, object? Target = null)
{
    /// <summary>Whether the text is code (<see cref="BlockContainer.AddMarkdown"/>), such as the name of a file. No hyphen may be put into it.</summary>
    public bool IsCode { get; init; }
}

/// <summary>Which part of the text after a tab is put at the tab stop.</summary>
public enum TabAlignment
{
    /// <summary>The text starts at the stop.</summary>
    Left,
    /// <summary>The text has its middle at the stop, or ends at the right edge where it would pass it.</summary>
    Center,
    /// <summary>The text ends at the stop, as for a column of amounts.</summary>
    Right,
}

/// <summary>What fills the space that a tab leaves.</summary>
public enum TabLeader
{
    /// <summary>Nothing.</summary>
    None,
    /// <summary>A row of dots, as in a table of contents.</summary>
    Dots,
}

/// <summary>A position that a tab character advances to, measured from the left edge of the text area.</summary>
/// <param name="Position">The distance in points from the left edge of the text area. One beyond the right edge
/// counts as the right edge.</param>
/// <param name="Alignment">Which part of the text after the tab is put at the stop.</param>
/// <param name="Leader">What fills the space up to the text.</param>
/// <exception cref="ArgumentOutOfRangeException">The position is not a number, or the alignment or the leader is not one of
/// the values there are.</exception>
public sealed record TabStop(double Position, TabAlignment Alignment = TabAlignment.Left, TabLeader Leader = TabLeader.None)
{
    private readonly double _position = Check(Position);
    private static double Check(double position) => GivenNumber.Number(position, "The position of a tab stop", nameof(Position));

    /// <summary>The distance in points from the left edge of the text area. One beyond the right edge counts as the right edge.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a number.</exception>
    public double Position { get => _position; init => _position = Check(value); }

    private readonly TabAlignment _alignment = Check(Alignment);
    private static TabAlignment Check(TabAlignment alignment) => GivenNumber.OneOf(alignment, "The alignment of a tab stop", nameof(Alignment));

    /// <summary>Which part of the text after the tab is put at the stop.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="TabAlignment"/>.</exception>
    public TabAlignment Alignment { get => _alignment; init => _alignment = Check(value); }

    private readonly TabLeader _leader = Check(Leader, nameof(Leader));
    private static TabLeader Check(TabLeader leader, string parameter) => GivenNumber.OneOf(leader, "The leader of a tab stop", parameter);

    /// <summary>What fills the space up to the text.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="TabLeader"/>.</exception>
    public TabLeader Leader { get => _leader; init => _leader = Check(value, nameof(Leader)); }

    /// <summary>A right-aligned stop at the right edge of the text area, whatever its width.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="leader"/> is not one of <see cref="TabLeader"/>.</exception>
    public static TabStop RightEdge(TabLeader leader = TabLeader.None) => new(double.PositiveInfinity, TabAlignment.Right, Check(leader, nameof(leader)));

    /// <summary>The stop as text, with a decimal point in every language.</summary>
    public override string ToString() => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"{nameof(TabStop)} {{ {nameof(Position)} = {Position}, {nameof(Alignment)} = {Alignment}, {nameof(Leader)} = {Leader} }}");
}

/// <summary>
/// A generated list of the document's headings with their page numbers: those in the text of its sections, and
/// those in table cells and text frames there, in the order they were added. Headings in headers and footers are
/// not in it. Where the list is in a column so narrow that an entry has less than 36 points beside its indent, those
/// in cells and frames are left out.
/// </summary>
public sealed class TableOfContents : Block
{
    /// <summary>Deepest heading level to include.</summary>
    public int MaxLevel { get; set; } = 3;
}

/// <summary>A paragraph of text.</summary>
/// <remarks>
/// <para>
/// A paragraph can use one of the named styles of its document (<see cref="Document.Styles"/>), given as an
/// object (<see cref="Paragraph.ParagraphStyle"/>) or by its name (<see cref="Style"/>). A value that is set on the
/// paragraph itself wins over the style: <see cref="Alignment"/>, <see cref="SpaceBefore"/>,
/// <see cref="SpaceAfter"/>, <see cref="LineSpacing"/>, <see cref="LineHeight"/>, the indents,
/// <see cref="KeepWithNext"/>, <see cref="PageBreakBefore"/>, <see cref="WidowControl"/>,
/// <see cref="Borders"/>, <see cref="Padding"/>, <see cref="TabStops"/>, <see cref="OutlineLevel"/> and each
/// value of <see cref="TextStyle"/>. A value that was never set on the paragraph is the style's.
/// </para>
/// <para>
/// Reading one of these properties, <see cref="TextStyle"/> and <see cref="TabStops"/> apart, gives the value the
/// paragraph is laid out with, for a paragraph that was added with the methods that build a document
/// (<c>AddSection</c>, <c>AddParagraph</c>, <c>AddHeading</c>, <c>AddTable</c>, <c>AddRow</c>,
/// <c>AddCell</c>, <c>AddTextFrame</c>, <c>Add</c>): what was set on the paragraph; or else what its named
/// style sets, or the styles that one is based on; or else what the base style of the document sets,
/// <c>Styles.Normal</c>; or else the default. So <c>heading.SpaceBefore += 10</c> adds to the space the
/// heading style gives. Setting a property always sets it for this paragraph alone.
/// </para>
/// <para>
/// A paragraph that is not in a document yet, or that was put into one through a list (<c>Blocks.Add</c>,
/// <c>Sections.Add</c>), does not know its document. Reading a property of it gives the paragraph's own
/// value, or else the default that is built in, and not what the styles of the document say: where
/// <c>Styles.Normal.SpaceAfter</c> is 30, such a paragraph reads 6 and is laid out with 30. A style that it
/// was given as an object is read all the same. A style given by name counts as the style of that name that
/// every document starts with ("Heading1" to "Heading6"), and a name of your own as no style; so does a
/// name that the document does not have when the property is read.
/// </para>
/// <para>
/// A paragraph belongs to one document. One that is added to a second document reads the styles of the
/// document it was added to last, while each of the two lays it out with its own styles. Styles can change
/// until the document is laid out, and a value read before a change is the value of that moment.
/// </para>
/// <para>
/// A line breaks after spaces, after a hyphen or a slash with two letters on each side, after a dash before a
/// letter, at a soft hyphen (U+00AD), where a hyphen is drawn, and at a zero-width space (U+200B); never beside
/// U+00A0, U+202F, U+2011 or U+2060. A word wider than its line is cut, preferably after a character such as
/// <c>/</c> or <c>.</c>. The guide's page on text and paragraphs lists the rules under "Where a line breaks".
/// </para>
/// </remarks>
public sealed class Paragraph : Block
{
    // What a paragraph has when neither it nor a style says otherwise.
    internal const TextAlignment DefaultAlignment = TextAlignment.Left;
    internal const double DefaultSpaceBefore = 0, DefaultSpaceAfter = 6, DefaultLineSpacing = 1;
    internal const bool DefaultWidowControl = true;

    // What was set on the paragraph itself. Null where nothing was, so that its style decides.
    internal TextAlignment? OwnAlignment;
    internal double? OwnSpaceBefore, OwnSpaceAfter, OwnLineSpacing, OwnLeftIndent, OwnRightIndent, OwnFirstLineIndent, OwnPadding;
    internal bool? OwnKeepWithNext, OwnPageBreakBefore, OwnWidowControl, OwnHyphenate;
    internal string? OwnLanguage;
    internal int? OwnOutlineLevel, OwnMaxLines;
    // Null is a value that these three can be set to, so whether they were set is kept apart.
    internal bool LineHeightSet, BordersSet, StructureTypeSet;
    internal double? OwnLineHeight;
    internal Borders? OwnBorders;
    internal string? OwnStructureType;
    /// <summary>Set by <see cref="ClearTabStops"/>: the tab stops of the paragraph's style are not taken.</summary>
    internal bool TabStopsCleared;
    /// <summary>The style the paragraph was given as an object, and the name it was given a style by. One of them at most is set.</summary>
    internal ParagraphStyle? OwnStyle;
    internal string? OwnStyleName;

    /// <summary>
    /// Set on a paragraph the library makes itself, such as an entry of a contents list: its formatting is
    /// what was set on it, and no style adds to it.
    /// </summary>
    internal bool OwnFormatOnly;

    internal List<Inline> Inlines { get; private set; } = new();
    /// <summary>Whether one of them is the mark of a footnote.</summary>
    internal bool HasFootnote;
    /// <summary>What a Markdown text had at this place that is not in the document. Null for nearly every paragraph.</summary>
    internal List<MarkdownLeftOut>? LeftOut;
    /// <summary>Whether <see cref="AddCarriedValue"/> was called on it.</summary>
    internal bool HasCarriedValue;

    /// <summary>
    /// Makes a paragraph without text, to be filled with <see cref="AddText"/> and the other Add methods.
    /// <see cref="BlockContainer.AddParagraph(string)"/> makes one and adds it.
    /// </summary>
    public Paragraph() { }
    /// <summary>
    /// Makes a paragraph of a text, in which "\n" starts a new line and "\t" goes to the next tab stop.
    /// <see cref="BlockContainer.AddParagraph(string)"/> makes one and adds it.
    /// </summary>
    public Paragraph(string text) => AddText(text);

    /// <summary>
    /// The style whose values are read where the paragraph sets none, as far as it is known now: the style it
    /// was given, or the base style. The layout does not use this; it has the document.
    /// </summary>
    private ParagraphStyle? StyleToRead()
    {
        if (OwnFormatOnly) return null;
        if (OwnStyle != null) return OwnStyle;
        var styles = Container?.DocumentStyles() ?? ParagraphStyleCollection.Default;
        return OwnStyleName is { } name && styles.Find(name) is { } named ? named : styles.Normal;
    }

    /// <summary>The value that the first style sets which sets one: the paragraph's style, the styles that one is based on, the base style.</summary>
    private T? FromStyle<T>(Func<ParagraphStyle, T?> value) where T : struct
    {
        for (var style = StyleToRead(); style != null; style = style.Parent)
            if (value(style) is { } set) return set;
        return null;
    }

    /// <summary>
    /// Text formatting set on this paragraph alone. Each value that is set wins over the paragraph's named
    /// style (<see cref="ParagraphStyle"/>). A value that is not set reads null here, as everywhere a
    /// <see cref="Layout.TextStyle"/> is used, and null means "not decided here": the text then has the value of the
    /// paragraph's named style, or else of the table, row, cell or text frame the paragraph is in, or else of
    /// the document.
    /// </summary>
    /// <remarks>
    /// <para>
    /// So the look of a heading is not in this property. <c>section.AddHeading("Scope").TextStyle.Size</c> reads
    /// null: the size of a heading is that of its style, <c>document.Styles.Heading1.Size</c>, where it is
    /// changed for every heading of the level. <c>heading.TextStyle.Size = 24</c> makes one heading larger than
    /// the rest and leaves it bold.
    /// </para>
    /// <para>
    /// To give another paragraph the look of a heading, give it the heading's style and not a copy of this
    /// property: <c>paragraph.ParagraphStyle = heading.ParagraphStyle</c>, or
    /// <c>paragraph.Style = heading.Style</c>. That makes the paragraph a heading as well; set
    /// <c>paragraph.OutlineLevel = 0</c> and <c>paragraph.StructureType = "P"</c> for one that only looks
    /// like a heading, or use a style of your own that is based on the heading style and has
    /// <c>OutlineLevel = 0</c>.
    /// </para>
    /// </remarks>
    public TextStyle TextStyle { get => _style; set => _style = value ?? throw TextStyle.Missing(nameof(TextStyle)); }
    private TextStyle _style = new();

    /// <summary>
    /// The named style of the paragraph, as an object: one of <see cref="Document.Styles"/> of the document
    /// the paragraph is in, such as <c>document.Styles["Label"]</c> or what <c>document.Styles.Add("Label")</c>
    /// returned. Null (the default) when the paragraph has no style.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A paragraph has one named style. Setting this property takes the place of a name set through
    /// <see cref="Style"/>, and setting that takes the place of this. The style of another document is
    /// refused when the document is laid out: <see cref="Document.Render"/>, the Save methods and
    /// <see cref="Document.ToRtf"/> throw <see cref="InvalidOperationException"/>.
    /// </para>
    /// <para>
    /// For a paragraph that was given its style by name, as a heading is by <c>AddHeading</c>, this reads the
    /// style of that name of the document the paragraph is in. It reads null while the paragraph is not in a
    /// document, or the document has no style of that name; <see cref="Style"/> reads the name then too.
    /// </para>
    /// </remarks>
    public ParagraphStyle? ParagraphStyle
    {
        get => OwnStyle ?? (OwnStyleName is { } name ? Container?.DocumentStyles()?.Find(name) : null);
        set { OwnStyle = value; OwnStyleName = null; }
    }

    /// <summary>
    /// The named style of the paragraph, by its name: "Heading1", or a name a style was added under with
    /// <c>document.Styles.Add("Label")</c>. Null (the default) when the paragraph has no style. When the style
    /// was given as an object, through <see cref="ParagraphStyle"/>, this reads the name of that object.
    /// </summary>
    /// <remarks>
    /// The name is looked up when the document is laid out, so the style can be added to the document after
    /// the paragraph. If the document has no style of that name then, <see cref="Document.Render"/>, the Save
    /// methods and <see cref="Document.ToRtf"/> throw <see cref="KeyNotFoundException"/>. The message names
    /// the style, says how the paragraph begins, lists the names the document has and, when one of them is
    /// close to the name, says which. Names are compared without regard to upper and lower case.
    /// </remarks>
    /// <exception cref="ArgumentException">The name is empty. Set null for a paragraph without a style.</exception>
    public string? Style
    {
        get => OwnStyleName ?? OwnStyle?.Name;
        set
        {
            if (value != null && string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("The name of a style cannot be empty. Set null for a paragraph without a style.", nameof(value));
            OwnStyleName = value;
            OwnStyle = null;
        }
    }

    /// <summary>
    /// How the lines are aligned. In a table cell, a paragraph that is left-aligned by this property has the
    /// alignment of its cell or column, as it always had.
    /// </summary>
    /// <remarks>
    /// Reading gives what the paragraph, its named style or the base style says, and
    /// <see cref="TextAlignment.Left"/> when none of them does. The alignment that a table cell or column gives
    /// its paragraphs is not read here: it is in <c>cell.Alignment</c> and <c>column.Alignment</c>, and comes
    /// after the paragraph's named style and before the base style when the document is laid out.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="TextAlignment"/>.</exception>
    public TextAlignment Alignment { get => OwnAlignment ?? FromStyle(static style => style.Alignment) ?? DefaultAlignment; set => OwnAlignment = CheckAlignment(value); }
    internal static TextAlignment? CheckAlignment(TextAlignment? alignment) => GivenNumber.OneOf(alignment, "The alignment of a paragraph", "value");
    /// <summary>
    /// Space above the paragraph, in points. It is left out at the top of a page, and where the paragraph is the first
    /// thing in a table cell or a text frame.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceBefore { get => OwnSpaceBefore ?? FromStyle(static style => style.SpaceBefore) ?? DefaultSpaceBefore; set => OwnSpaceBefore = CheckSpaceBefore(value); }
    internal static double CheckSpaceBefore(double space) => GivenNumber.Space(space, "The space above a paragraph", "value");
    /// <summary>Space beneath the paragraph, in points. A paragraph without a style has 6.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceAfter { get => OwnSpaceAfter ?? FromStyle(static style => style.SpaceAfter) ?? DefaultSpaceAfter; set => OwnSpaceAfter = CheckSpaceAfter(value); }
    internal static double CheckSpaceAfter(double space) => GivenNumber.Space(space, "The space beneath a paragraph", "value");
    /// <summary>Multiplier applied to the font's natural line height, 0 or more.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double LineSpacing { get => OwnLineSpacing ?? FromStyle(static style => style.LineSpacing) ?? DefaultLineSpacing; set => OwnLineSpacing = CheckLineSpacing(value); }
    internal static double CheckLineSpacing(double spacing) => GivenNumber.Size(spacing, "The line spacing of a paragraph", "value");
    /// <summary>
    /// Fixed distance in points from one line to the next, whatever the font sizes on the line. When set it
    /// replaces <see cref="LineSpacing"/>. Use it where text must land on a fixed grid, such as label sheets.
    /// Setting null says that the paragraph has no fixed distance, also when its named style has one. A
    /// paragraph that did not set it reads the distance of its named style, and null when that has none.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is larger than 2,147,483,647 or not a number.</exception>
    public double? LineHeight
    {
        // A style says "no fixed distance" with 0, which is null here, as it is for the layout.
        get => LineHeightSet ? OwnLineHeight : FromStyle(static style => style.LineHeight) is { } ofStyle && ofStyle > 0 ? ofStyle : null;
        set { OwnLineHeight = CheckLineHeight(value); LineHeightSet = true; }
    }
    internal static double? CheckLineHeight(double? height) => height is { } given ? GivenNumber.AtMost(given, "The line height of a paragraph", "value") : null;
    /// <summary>How far the lines start from the left edge of the text area, in points, or from the right one where the text runs from right to left. The default is 0.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double LeftIndent { get => OwnLeftIndent ?? FromStyle(static style => style.LeftIndent) ?? 0; set => OwnLeftIndent = CheckLeftIndent(value); }
    internal static double CheckLeftIndent(double indent) => GivenNumber.Place(indent, "The left indent of a paragraph", "value");
    /// <summary>How far the lines end from the right edge of the text area, in points. The default is 0.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is infinite or not a number.</exception>
    public double RightIndent { get => OwnRightIndent ?? FromStyle(static style => style.RightIndent) ?? 0; set => OwnRightIndent = CheckRightIndent(value); }
    internal static double CheckRightIndent(double indent) => GivenNumber.Finite(indent, "The right indent of a paragraph", "value");
    /// <summary>
    /// How much further right than <see cref="LeftIndent"/> the first line starts, in points. A negative number makes
    /// it hang out to the left. The default is 0.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double FirstLineIndent { get => OwnFirstLineIndent ?? FromStyle(static style => style.FirstLineIndent) ?? 0; set => OwnFirstLineIndent = CheckFirstLineIndent(value); }
    internal static double CheckFirstLineIndent(double indent) => GivenNumber.Place(indent, "The indent of the first line of a paragraph", "value");
    /// <summary>
    /// Keeps this paragraph on the same page as the block that follows. The heading styles have it on. Blank space, a
    /// rule, a text frame and a paragraph without text that follow it are passed over: it is kept with the block after them.
    /// Not space or a rule taller than a quarter of the room a page has for text.
    /// </summary>
    public bool KeepWithNext { get => OwnKeepWithNext ?? FromStyle(static style => style.KeepWithNext) ?? false; set => OwnKeepWithNext = value; }
    /// <summary>
    /// Starts the paragraph on a new page, unless it is at the top of one that is empty. The default is false. It does
    /// nothing in a table cell, a text frame, a header or a footer.
    /// </summary>
    public bool PageBreakBefore { get => OwnPageBreakBefore ?? FromStyle(static style => style.PageBreakBefore) ?? false; set => OwnPageBreakBefore = value; }
    /// <summary>
    /// Text such as a bullet or "1." drawn in the left indent of the first line. The default is null: no marker.
    /// </summary>
    /// <remarks>
    /// The marker ends 0.4 of the text size left of <see cref="LeftIndent"/>, and starts at the edge of the text area at
    /// the earliest. Where it would touch the text, the first line starts further right, after the marker and a gap of
    /// 0.4 of the text size; the other lines start at the left indent. Where a word has no room after the marker,
    /// the text starts on the next line. The marker itself is one line, however long it is. For a list whose text is all
    /// in one column, give every item a <see cref="LeftIndent"/> that is wide enough for the widest marker.
    /// </remarks>
    public string? ListMarker { get; set; }
    /// <summary>The markers of a point of <see cref="BlockContainer.AddMarkdown"/> with a checkbox, and whether the paragraph is one: then they are drawn, whatever the font has.</summary>
    internal const string Unchecked = "\u2610", Checked = "\u2611";
    internal bool IsCheckbox;
    /// <summary>
    /// The paragraph's own tab stops for tab characters in the text; beyond them, stops fall every half inch.
    /// While the list is empty, the stops of the paragraph's named style are used. Stops added here take the
    /// place of those, all of them. <see cref="ClearTabStops"/> says that the paragraph has no tab stops at
    /// all.
    /// </summary>
    /// <remarks>
    /// This is always the list of the paragraph itself, for stops to be added to. It does not hold the stops
    /// of the style, which are in the <c>TabStops</c> of the style.
    /// </remarks>
    public Collection<TabStop> TabStops => _tabStops ?? Interlocked.CompareExchange(ref _tabStops, new(TabStopList), null) ?? _tabStops;
    private Collection<TabStop>? _tabStops;
    internal List<TabStop> TabStopList { get; private set; } = new();

    /// <summary>
    /// Says that the paragraph has no tab stops: empties <see cref="TabStops"/> and stops the paragraph taking
    /// those of its named style. Stops added to <see cref="TabStops"/> afterwards are used, and they alone.
    /// </summary>
    /// <remarks>
    /// This is not what <c>TabStops.Clear()</c> does. That only empties the list, and a paragraph with an
    /// empty list that was not cleared with this method has the stops of its style.
    /// </remarks>
    public void ClearTabStops()
    {
        TabStopList.Clear();
        TabStopsCleared = true;
    }

    /// <summary>Avoids leaving a single line of the paragraph alone at the top or bottom of a page.</summary>
    public bool WidowControl { get => OwnWidowControl ?? FromStyle(static style => style.WidowControl) ?? DefaultWidowControl; set => OwnWidowControl = value; }
    /// <summary>
    /// 1 to 6 lists the paragraph in the PDF's bookmarks and in a table of contents; 0 leaves it out. A
    /// paragraph that does not set it has the level of its named style: the heading styles have 1 to 6, so a
    /// paragraph in one of them is a heading, and other paragraphs have 0.
    /// </summary>
    /// <remarks>
    /// Setting the level here changes the bookmark and the contents list for this paragraph. It does not
    /// change what a screen reader is told: that is <see cref="StructureType"/>, which follows the style.
    /// A paragraph in a header or a footer is neither a bookmark nor in a contents list, whatever its level is.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The level is not one of 0 to 6.</exception>
    public int OutlineLevel
    {
        get => OwnOutlineLevel ?? FromStyle(static style => style.OutlineLevel) ?? 0;
        set => OwnOutlineLevel = value is >= 0 and <= ParagraphStyleCollection.HeadingLevels ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "The outline level of a paragraph can be 1 to 6 for a heading of that level, or 0 for a paragraph that is not a heading.");
    }
    /// <summary>
    /// A name that internal links and page references can point to. Each needs a name of its own: where two paragraphs
    /// have the same, links lead to the last one in the text, and <see cref="Document.Warnings"/> says so
    /// (<see cref="LayoutWarningKind.DuplicateBookmark"/>).
    /// </summary>
    public string? Bookmark { get; set; }
    /// <summary>
    /// Structure type for tagged output. A paragraph that does not set it is "H1" to "H6" when its named
    /// style has an outline level of 1 to 6, as the heading styles have, and otherwise "P"; it reads null for
    /// "P". Setting null makes the paragraph a "P" whatever its style says. A paragraph with a <see cref="ListMarker"/> is
    /// an item of a list, and a type other than "P", such as "BlockQuote", is within that item; a heading stays a heading,
    /// with its marker in it.
    /// </summary>
    public string? StructureType
    {
        get => StructureTypeSet ? OwnStructureType : ParagraphStyleCollection.HeadingTag(FromStyle(static style => style.OutlineLevel) ?? 0);
        set { OwnStructureType = value; StructureTypeSet = true; }
    }
    /// <summary>
    /// The border lines of the paragraph: a pen for each side, which gives its line a width in points and a
    /// colour. A side whose pen is null has no line. The default is null: no lines at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The lines form a box that runs from the left indent, or from the start of a first line that hangs left
    /// of it, to the right indent. A hang larger than the left indent takes the box outside the text area,
    /// with the text. The lines are drawn inside the box. A side with a line moves the text in by the width of
    /// its pen plus <see cref="Padding"/>, so the text area gets narrower and the paragraph taller.
    /// <see cref="SpaceBefore"/> and <see cref="SpaceAfter"/> stay outside the box, and so does a list marker.
    /// </para>
    /// <para>
    /// A paragraph that continues on the next page has its left and right lines beside every part. The top
    /// line is drawn only above its first line of text and the bottom line only beneath its last, so the box
    /// is open where a page ends. <see cref="WidowControl"/> works as it does without borders.
    /// </para>
    /// <para>
    /// With <see cref="KeepWithNext"/>, a paragraph that fits on one page with the start of the next block
    /// stays whole and on the page of that block, as it does without borders. One that has no room for that on
    /// a page together with the heading above it starts beneath the heading. A longer one starts where it is and
    /// fills each page. If the next block cannot start beneath its end, its last two lines (its last
    /// line without <see cref="WidowControl"/>) go to the next page with that block, where they fit there
    /// together. A paragraph without borders ends on the page of the next block too, but takes there as
    /// many of its lines as fit on that page.
    /// </para>
    /// <para>
    /// In tagged output the lines are decoration: they are marked as artifacts and are not content of the
    /// paragraph. RTF output writes each line solid, whatever the dash pattern of its pen.
    /// </para>
    /// <para>
    /// Setting null says that the paragraph has no lines, also when its named style has them. A paragraph
    /// that was given no borders of its own reads those of its named style here: the object the style holds.
    /// Changing that object changes the style. Set a <see cref="Layout.Borders"/> of the paragraph's own instead.
    /// </para>
    /// </remarks>
    public Borders? Borders
    {
        get
        {
            if (BordersSet) return OwnBorders;
            for (var style = StyleToRead(); style != null; style = style.Parent)
                if (style.Borders != null) return style.Borders;
            return null;
        }
        set { OwnBorders = value; BordersSet = true; }
    }
    /// <summary>
    /// Space in points between each line of <see cref="Borders"/> and the text. A side without a line gets no
    /// padding, so a paragraph without borders is not changed by it. The default is 0, and a negative value
    /// counts as 0. Where the lines and the padding at the left and the right leave the text no room, the padding there
    /// is smaller: as much as leaves the text one point, so that the box is no wider than the room of the paragraph.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is larger than 2,147,483,647, infinite or not a number.</exception>
    public double Padding { get => OwnPadding ?? FromStyle(static style => style.Padding) ?? 0; set => OwnPadding = CheckPadding(value); }
    internal static double CheckPadding(double padding) => GivenNumber.AtMost(GivenNumber.Finite(padding, "The padding of a paragraph", "value"), "The padding of a paragraph", "value");
    /// <summary>
    /// The most lines the paragraph has, 1 or more. A longer text ends with "…" in the last of them, and <see cref="Document.Warnings"/> says so.
    /// The whole text stays in the file, where a screen reader reads it and others can too: this hides no secret. Null (the default) shows every line.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int? MaxLines { get => OwnMaxLines ?? FromStyle(static style => style.MaxLines); set => OwnMaxLines = CheckMaxLines(value); }
    internal static int? CheckMaxLines(int? lines) => lines is null or >= 1 ? lines
        : throw new ArgumentOutOfRangeException("value", lines, "The most lines of a paragraph are 1 or more, or null for as many as its text needs.");

    /// <summary>
    /// The language of the text where it is not that of the document (<see cref="Document.Language"/>), such as "de" or "en-GB". A screen reader
    /// says the text in it, and its words are divided by the patterns of that language. Null (the default) is the language of the document.
    /// </summary>
    /// <exception cref="ArgumentException">The value is no name of a language.</exception>
    public string? Language
    {
        get
        {
            if (OwnLanguage != null) return OwnLanguage;
            for (var style = StyleToRead(); style != null; style = style.Parent)
                if (style.Language != null) return style.Language;
            return null;
        }
        set => OwnLanguage = CheckLanguage(value);
    }
    internal static string? CheckLanguage(string? language, string parameter = "value") => language is null || PdfDocument.IsLanguage(language) ? language
        : throw new ArgumentException($"\"{PdfForm.Cut(language)}\" is no name of a language. Write it like \"de\" or \"en-GB\": letters, and further parts after a hyphen, without spaces.", parameter);
    /// <summary>
    /// Whether words of the paragraph are divided at the end of a line. It does something only where <see cref="Document.Hyphenation"/> has patterns for the language
    /// of the text. True unless it is set, but false in a heading: a paragraph with an <see cref="OutlineLevel"/>. Set to true, it
    /// divides text in a font whose letters are all equally wide too, which is taken for code otherwise; code of a text in <see cref="BlockContainer.AddMarkdown"/> is never divided. A soft hyphen (U+00AD) is a place to divide a
    /// word either way, and so are the patterns where a word is wider than its line and would be cut. To keep one word whole, put a word joiner (U+2060) in it.
    /// </summary>
    public bool Hyphenate { get => OwnHyphenate ?? FromStyle(static style => style.Hyphenate) ?? OutlineLevel == 0; set => OwnHyphenate = value; }

    /// <summary>The room the line of a pen takes: its width.</summary>
    internal static double BorderWidth(PdfPen pen) => pen.Width;

    /// <summary>
    /// The text on one line, for a bookmark, an entry of a contents list or a message. Line breaks and tabs that follow
    /// one another, with the spaces beside them, are one space, and nothing at the start or the end.
    /// </summary>
    internal string PlainText => TextOnOneLine(null);

    // The numbers are what the page numbers, page counts and page references in it show. Without them they are left out.
    private string TextOnOneLine(Func<Inline, string>? numbers)
    {
        string text = string.Concat(Inlines.Select(i => i.Kind switch { InlineKind.Text => i.Text, InlineKind.LineBreak => "\n", InlineKind.Tab => "\t", InlineKind.Field or InlineKind.Footnote or InlineKind.CarriedValue => "", _ => numbers?.Invoke(i) ?? "" }));
        int at = text.AsSpan().IndexOfAny(Breaks);
        if (at < 0) return text;
        var line = new System.Text.StringBuilder(text.Length);
        for (int from = 0; ;)
        {
            line.Append(text.AsSpan(from, at - from).TrimEnd(' '));
            for (from = at; from < text.Length && (text[from] == ' ' || Breaks.Contains(text[from]));) from++;
            if (from == text.Length) return line.ToString();
            if (line.Length > 0) line.Append(' ');
            int next = text.AsSpan(from).IndexOfAny(Breaks);
            if (next < 0) return line.Append(text, from, text.Length - from).ToString();
            at = from + next;
        }
    }
    /// <summary>
    /// The text of a heading in the bookmarks and in a contents list: with its <see cref="ListMarker"/>, where that is a
    /// number or a word, such as "2.1". A bullet says nothing there.
    /// </summary>
    /// <param name="page">The number of the page the heading is on.</param>
    /// <param name="pageCount">The number of the last page, as the heading shows it.</param>
    /// <param name="fileCount">The number of pages in the file.</param>
    /// <param name="pages">The pages the bookmarks are on, for the page references in it.</param>
    internal string TitleText(PageNo page, string pageCount, int fileCount, IReadOnlyDictionary<object, PageNo> pages)
    {
        string marker = ListMarker?.Trim() ?? "", text = TextOnOneLine(inline => inline.Kind switch
        {
            InlineKind.PageNumber => page.ToString(),
            InlineKind.DocumentPageNumber => page.InFile.ToString(),
            InlineKind.DocumentPageCount => fileCount.ToString(),
            InlineKind.PageCount => pageCount,
            _ => pages.GetValueOrDefault(inline.Target!).ToString(),
        });
        if (!marker.EnumerateRunes().Any(rune => System.Text.Rune.IsLetter(rune) || System.Text.Rune.IsNumber(rune))) return text;
        return string.IsNullOrWhiteSpace(text) ? marker : marker + " " + text;
    }

    private static readonly System.Buffers.SearchValues<char> Breaks = System.Buffers.SearchValues.Create("\t\n\v\f\r\u2028\u2029");

    /// <summary>
    /// Adds text to the end of the paragraph and returns the paragraph, so that calls can be chained. In the text
    /// "\n", "\r\n" or "\r" starts a new line and "\t" goes to the next tab stop.
    /// </summary>
    /// <param name="text">The text. Spaces between it and the text before are not added.</param>
    /// <param name="textStyle">How this text differs from the paragraph's: what is null in it is inherited. Null for text
    /// that looks like the rest.</param>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var doc = new Document();
    /// doc.AddSection().AddParagraph()
    ///     .AddText("Total: ")
    ///     .AddBold("1,200.00")
    ///     .AddText(" (overdue)", new TextStyle { Color = PdfColor.Red });
    /// doc.Save("total.pdf");
    /// </code>
    /// </example>
    public Paragraph AddText(string text, TextStyle? textStyle = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        Inlines.Add(new Inline(InlineKind.Text, text, textStyle, null));
        return this;
    }
    /// <summary>
    /// Adds bold text to the end of the paragraph and returns the paragraph, so that calls can be chained.
    /// </summary>
    public Paragraph AddBold(string text) => AddText(text, new TextStyle { Bold = true });
    /// <summary>
    /// Adds italic text to the end of the paragraph and returns the paragraph, so that calls can be chained.
    /// </summary>
    public Paragraph AddItalic(string text) => AddText(text, new TextStyle { Italic = true });

    /// <summary>Adds text that is code, and a link where "url" is not null.</summary>
    internal void AddCode(string text, TextStyle? textStyle, string? url = null) => Inlines.Add(new Inline(InlineKind.Text, text, textStyle, url) { IsCode = true });

    /// <summary>Adds text that is a link to a web address, blue and underlined unless a style is given.</summary>
    /// <param name="text">The text that is shown.</param>
    /// <param name="url">
    /// The address, absolute or relative. A character a URI may not hold, such as ü, a space or a double quote, is
    /// written as percent-encoded UTF-8 (ü as %C3%BC), and percent codes already in it are not encoded a second time.
    /// In the PDF an absolute address is written in its standard form, as <see cref="PdfPage.AddLink(PdfRect, string)"/>
    /// says; RTF keeps the text of the address as given, with only those characters encoded.
    /// </param>
    /// <param name="textStyle">The style of the text; null for blue and underlined.</param>
    public Paragraph AddLink(string text, string url, TextStyle? textStyle = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        Inlines.Add(new Inline(InlineKind.Text, text, textStyle ?? new TextStyle { Color = PdfColor.Blue, Underline = true }, url));
        return this;
    }

    /// <summary>
    /// Puts a form field at the end of the paragraph, in the line of the text, and returns the paragraph, so that calls can be chained. For a field with a label
    /// above it that has a place of its own, see <see cref="BlockContainer.AddTextField"/>.
    /// </summary>
    /// <param name="field">The field. Its <see cref="FormField.Label"/> is not shown here, as the text around it says what it is for.</param>
    /// <exception cref="ArgumentNullException"><paramref name="field"/> is null.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf.Layout;
    /// var doc = new Document();
    /// doc.AddSection().AddParagraph("Born on ")
    ///     .AddField(new TextField("born") { Width = 80, MaxLength = 10, Description = "Date of birth" })
    ///     .AddText(" in ")
    ///     .AddTextField("birthplace");
    /// doc.Save("born.pdf");
    /// </code>
    /// </example>
    public Paragraph AddField(FormField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        Inlines.Add(new Inline(InlineKind.Field, "", null, null, field));
        return this;
    }

    /// <summary>Puts a <see cref="TextField"/> in the line of the text and returns the paragraph, so that calls can be chained.</summary>
    /// <param name="name">The name of the field, as <see cref="FormField.Name"/> says.</param>
    /// <param name="width">The width in points. Null for what is left of the line: see <see cref="FormField.Width"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or blank, or has a dot with nothing before or after it.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0, larger than 2,147,483,647 or not a number.</exception>
    public Paragraph AddTextField(string name, double? width = null) => AddField(new TextField(name) { Width = GivenNumber.Size(width, "The width of a form field", nameof(width)) });

    /// <summary>Puts a <see cref="CheckBox"/> in the line of the text and returns the paragraph, so that calls can be chained. The text after it says what it is for.</summary>
    /// <param name="name">The name of the field, as <see cref="FormField.Name"/> says.</param>
    /// <param name="isChecked">Whether it is ticked at the start.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or blank, or has a dot with nothing before or after it.</exception>
    public Paragraph AddCheckBox(string name, bool isChecked = false) => AddField(new CheckBox(name) { IsChecked = isChecked });

    /// <summary>
    /// Puts a <see cref="RadioButton"/> in the line of the text and returns the paragraph, so that calls can be chained. Those of one name are a
    /// group, of which one can be chosen. The text after a button says what it stands for, and the text before the first one what is asked.
    /// </summary>
    /// <param name="name">The name of the group, as <see cref="FormField.Name"/> says.</param>
    /// <param name="value">What the group has as its value while this button is chosen: see <see cref="RadioButton.Value"/>.</param>
    /// <param name="isChecked">Whether it is chosen at the start.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> or <paramref name="value"/> is not one a button can have: see <see cref="RadioButton(string, string)"/>.</exception>
    public Paragraph AddRadioButton(string name, string value, bool isChecked = false) => AddField(new RadioButton(name, value) { IsChecked = isChecked });

    /// <summary>Puts a <see cref="DropDown"/> in the line of the text and returns the paragraph, so that calls can be chained. It takes what is left of the line: see <see cref="FormField.Width"/>.</summary>
    /// <param name="name">The name of the field, as <see cref="FormField.Name"/> says.</param>
    /// <param name="options">The texts to choose from, in their order. They are copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or blank, or has a dot with nothing before or after it. Or one of <paramref name="options"/> is null.</exception>
    public Paragraph AddDropDown(string name, IEnumerable<string> options) => AddField(new DropDown(name, options));

    /// <summary>
    /// Inserts the number of the page. In a header or a footer, and in a table in the text, that is the page the number
    /// stands on: a header row that is repeated shows the number of each page. In a paragraph of the text itself it is the
    /// page the paragraph starts on. The pages are counted from 1 through the document, and anew from each section that sets
    /// <see cref="Section.FirstPageNumber"/> or <see cref="Section.PageNumberFormat"/>, which says how the number is written.
    /// </summary>
    public Paragraph AddPageNumber(TextStyle? textStyle = null) { Inlines.Add(new Inline(InlineKind.PageNumber, "", textStyle, null, new PageNumberPlace())); return this; }
    /// <summary>
    /// Inserts the number of the last page: the number of pages in the document. Where sections set
    /// <see cref="Section.FirstPageNumber"/> or <see cref="Section.PageNumberFormat"/>, it is the last page before the numbers start
    /// again: "Page 1 of 2" for each letter of several in one file. It is written in the format of the page numbers: "Page i of iv".
    /// </summary>
    public Paragraph AddPageCount(TextStyle? textStyle = null) { Inlines.Add(new Inline(InlineKind.PageCount, "", textStyle, null)); return this; }
    /// <summary>
    /// Inserts the place of the page in the whole document, counted 1, 2, 3 from its first page whatever the sections set. Where no section sets
    /// <see cref="Section.FirstPageNumber"/> or <see cref="Section.PageNumberFormat"/>, <see cref="AddPageNumber"/> is the same.
    /// </summary>
    public Paragraph AddDocumentPageNumber(TextStyle? textStyle = null) { Inlines.Add(new Inline(InlineKind.DocumentPageNumber, "", textStyle, null, new PageNumberPlace())); return this; }
    /// <summary>Inserts the number of all pages of the document, whatever the sections set.</summary>
    public Paragraph AddDocumentPageCount(TextStyle? textStyle = null) { Inlines.Add(new Inline(InlineKind.DocumentPageCount, "", textStyle, null)); return this; }
    /// <summary>
    /// Inserts, in a <see cref="Table.AddCarriedForwardRow"/> or a <see cref="Table.AddBroughtForwardRow"/>, the value the table has come to where
    /// the page ends: that of the last row above with <see cref="TableRow.CarriedValues"/>, as the program wrote it there. Before the
    /// first such row, and where that row has no value with this index, it shows nothing. Returns the paragraph, so that calls can be chained.
    /// </summary>
    /// <param name="index">Which of the values of a row, from 0.</param>
    /// <param name="textStyle">How it differs from the paragraph's text; null for text that looks like the rest.</param>
    /// <remarks>
    /// Anywhere else it is refused when the document is laid out: <see cref="Document.Render"/>, the Save methods and <see cref="Document.ToRtf"/>
    /// throw <see cref="InvalidOperationException"/>.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is below 0.</exception>
    public Paragraph AddCarriedValue(int index = 0, TextStyle? textStyle = null)
    {
        if (index < 0) throw new ArgumentOutOfRangeException(nameof(index), index, "The values of a row are counted from 0.");
        Inlines.Add(new Inline(InlineKind.CarriedValue, "", textStyle, null, index));
        HasCarriedValue = true;
        return this;
    }
    /// <summary>
    /// Goes on with the text on a new line of the same paragraph, without the space between paragraphs. Returns the
    /// paragraph, so that calls can be chained.
    /// </summary>
    public Paragraph AddLineBreak() { Inlines.Add(new Inline(InlineKind.LineBreak, "", null, null)); return this; }
    /// <summary>Advances to the next tab stop.</summary>
    public Paragraph AddTab() { Inlines.Add(new Inline(InlineKind.Tab, "", null, null)); return this; }

    /// <summary>
    /// Text that jumps to the paragraph carrying the given <see cref="Bookmark"/> name. Where there is none it leads
    /// nowhere, and <see cref="Document.Warnings"/> says so (<see cref="LayoutWarningKind.MissingBookmark"/>).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="bookmark"/> is null.</exception>
    public Paragraph AddInternalLink(string text, string bookmark, TextStyle? textStyle = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(bookmark);
        Inlines.Add(new Inline(InlineKind.Text, text, textStyle ?? new TextStyle { Color = PdfColor.Blue, Underline = true }, null, bookmark));
        return this;
    }

    /// <summary>
    /// Inserts the page number of the paragraph carrying the given <see cref="Bookmark"/> name, as
    /// <see cref="AddPageNumber"/> writes it on that page. Where there is none it
    /// is 0, and <see cref="Document.Warnings"/> says so (<see cref="LayoutWarningKind.MissingBookmark"/>).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="bookmark"/> is null.</exception>
    public Paragraph AddPageReference(string bookmark, TextStyle? textStyle = null)
    {
        ArgumentNullException.ThrowIfNull(bookmark);
        Inlines.Add(new Inline(InlineKind.PageReference, "", textStyle, null, bookmark));
        return this;
    }

    /// <summary>
    /// Adds a footnote: a small raised number here, and the text at the foot of the same page, beneath a short line and above the footer.
    /// Returns this paragraph, so that calls can be chained and the text can go on after the number.
    /// </summary>
    /// <param name="text">The text of the note, without a number. It is set in 0.8 of <see cref="Document.FontSize"/>.</param>
    /// <remarks>
    /// <para>
    /// The notes are numbered 1, 2, 3 through the document, in the order of the text. The number in the text is a link to the note.
    /// It is no part of the text of a heading in the bookmarks and in a contents list.
    /// </para>
    /// <para>
    /// A line that has no room with its note starts the next page, and so does a table row, or the part of a row that may be divided. A note
    /// that is longer than a page has room for goes on at the foot of the next. Where the page of the number has no room at all for the
    /// note, it is on a later one, and <see cref="Document.Warnings"/> says so (<see cref="LayoutWarningKind.FootnoteOnLaterPage"/>).
    /// </para>
    /// <para>
    /// A footnote can be in the text of a section and in the cells of its tables. One in a header, a footer, a text frame or another footnote is refused
    /// when the document is laid out: <see cref="Document.Render"/>, the Save methods and <see cref="Document.ToRtf"/> throw
    /// <see cref="InvalidOperationException"/>.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf.Layout;
    /// var doc = new Document();
    /// doc.AddSection().AddParagraph("Net revenue rose to 59.8 million")
    ///     .AddFootnote("Without the boats taken back under the guarantee.")
    ///     .AddText(", and repairs grew for the third year.");
    /// doc.Save("revenue.pdf");
    /// </code>
    /// </example>
    public Paragraph AddFootnote(string text) => AddFootnote(new Paragraph(text));

    /// <summary>
    /// Adds a footnote with formatting, links or a <see cref="Bookmark"/> of its own: see <see cref="AddFootnote(string)"/>. Returns this paragraph, not the note.
    /// </summary>
    /// <param name="note">
    /// The note, a paragraph that is not in the document otherwise. It keeps its text style, its named style, its alignment, indents and spacing; where it sets no
    /// size, it has 0.8 of <see cref="Document.FontSize"/>. From <c>Styles.Normal</c> it takes the font, the color, bold, italic and underline, and, only with a
    /// named style, the alignment, indents and spacing. Its <see cref="Borders"/>,
    /// <see cref="KeepWithNext"/>, <see cref="PageBreakBefore"/> and <see cref="OutlineLevel"/> have no effect.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="note"/> is null.</exception>
    public Paragraph AddFootnote(Paragraph note)
    {
        ArgumentNullException.ThrowIfNull(note);
        Inlines.Add(new Inline(InlineKind.Footnote, "", null, null, new Footnote(note)));
        HasFootnote = true;
        return this;
    }

    /// <summary>
    /// The formatting of the mark of a footnote: raised, and otherwise that of the text right before it, or of the paragraph where there is none on the
    /// line. It is not underlined with that text, and beside a link it has the paragraph's color, so that it does not look like a part of the link.
    /// </summary>
    internal ResolvedStyle StyleOfMark(int at, ResolvedStyle style)
    {
        while (--at >= 0 && (Inlines[at].Kind == InlineKind.Footnote || Inlines[at] is { Kind: InlineKind.Text, Text: "" })) { }
        // A line break and a tab have no style: after them it is the paragraph's.
        var before = at < 0 ? style : (Inlines[at].Target is FormField field ? field.TextStyle : Inlines[at].Style)?.ApplyTo(style) ?? style;
        bool link = at >= 0 && (Inlines[at].Link ?? Inlines[at].Target) is string;
        return before with { Shift = 1, Underline = style.Underline, Extras = style.Extras, Color = link ? style.Color : before.Color };
    }

    /// <summary>
    /// The paragraph that this one is laid out as where it is a footnote: a copy that starts with the number of the note. Nothing is written to
    /// this one, as other threads may lay it out too.
    /// </summary>
    /// <param name="number">The number.</param>
    /// <param name="size">The size of its text where it sets none.</param>
    /// <param name="digits">How many digits there has to be room for beside the text, in a note that sets no indents.</param>
    /// <param name="language">Its language, and whether its words may be divided (<see cref="ParagraphStyleCollection.LanguageOf"/>).</param>
    internal Paragraph AsFootnote(string number, double size, int digits, (string? Language, bool? Hyphenate) language)
    {
        double indent = (TextStyle.Size ?? size) * (0.6 + 0.4 * digits);
        var shown = (Paragraph)MemberwiseClone();
        (shown.OwnKeepWithNext, shown.OwnPageBreakBefore, shown.OwnOutlineLevel, shown.BordersSet, shown.OwnBorders, shown.ListMarker) = (false, false, 0, true, null, null);
        bool plain = OwnStyle is null && OwnStyleName is null, hangs = plain && OwnLeftIndent is null && OwnFirstLineIndent is null && OwnAlignment is null or TextAlignment.Left or TextAlignment.Justify;
        (shown.OwnLanguage, shown.OwnHyphenate) = language;
        if (plain)
        {
            shown.OwnFormatOnly = true;
            shown.OwnSpaceAfter ??= 2;
        }
        if (hangs)
        {
            (shown.OwnLeftIndent, shown.OwnFirstLineIndent) = (indent, -indent);
            shown.TabStopList = [new TabStop(indent), .. TabStopList];
        }
        shown.Inlines = [new Inline(InlineKind.NoteNumber, number, new TextStyle { Superscript = true }, null), hangs ? new Inline(InlineKind.Tab, "", null, null) : new Inline(InlineKind.Text, " ", null, null)];
        if (ListMarker is { Length: > 0 }) shown.Inlines.Add(new Inline(InlineKind.Text, ListMarker + " ", null, null));
        shown.Inlines.AddRange(Inlines);
        return shown;
    }
}

/// <summary>Holds a sequence of blocks: a section body, a header, a footer or a table cell.</summary>
/// <remarks>
/// A container comes with what it belongs to: <see cref="Section"/>, <see cref="TableCell"/>, <see cref="Section.Header"/>,
/// <see cref="Section.Footer"/> and <see cref="TextFrame.Content"/>. A program does not make one or derive from it.
/// </remarks>
public partial class BlockContainer
{
    internal BlockContainer(List<Block>? blocks = null) => BlockList = blocks ?? new();

    // This collection, and those of sections, rows, cells, columns and tab stops, do no more than the list behind
    // them. A program has a Collection and not the List, so that a later version can hand out one that checks what
    // goes into it, or tells a block its container, without a change to the program (NUXPDF-44). Until then a block
    // that is put into it directly is not told which container it is in: a paragraph added that way reads its own
    // values and the built-in defaults where one added with Add reads the styles of its document, and nothing
    // notices a block that is put into two documents.
    // The library goes through the list itself where it reads all of it: foreach over a Collection makes an object
    // each time, and over a List none. The Collection is made when a program first asks for it, over the same list,
    // and threads that first ask for it together get the same one.
    /// <summary>
    /// The blocks in the order they are laid out, to be read, moved or removed. Add one with <see cref="Add{T}"/> or
    /// a method such as <see cref="AddParagraph(string)"/>: a paragraph put into this list directly is laid out the
    /// same, but its properties read as if the document had no styles of its own.
    /// </summary>
    public Collection<Block> Blocks => _blocks ?? Interlocked.CompareExchange(ref _blocks, new(BlockList), null) ?? _blocks;
    private Collection<Block>? _blocks;
    internal readonly List<Block> BlockList;

    // What the container is part of, where one of the methods that build a document made it: the section
    // whose header or footer it is, or the text frame whose content it is. A table cell has its row instead.
    internal BlockContainer? PartOf;
    internal Block? ContentOf;

    /// <summary>Whether blocks that stay together are in it, or in a table or a box in it.</summary>
    internal bool HoldsKeptBlocks => BlockList.Exists(static block => block is KeptBlocks || block is Table table && table.RowList.Exists(static row => row.HoldsKeptBlocks)
        || block is SideBySide side && side.BoxList.Exists(static box => box.HoldsKeptBlocks));

    /// <summary>How the text of the blocks begins, for a message: about 30 characters of the first paragraph with text, or of the first table's.</summary>
    internal string FirstText()
    {
        const int length = 30;
        foreach (var block in BlockList)
        {
            string text = block switch
            {
                Paragraph p => string.Join(' ', p.PlainText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
                Table t => t.FirstText(),
                SideBySide side => side.AsTable().FirstText(),
                KeptBlocks kept => kept.Content.FirstText(),
                ColumnsBlock columns => columns.Content.FirstText(),
                _ => "",
            };
            if (text.Length == 0) continue;
            if (text.Length <= length || block is not Paragraph) return text;
            int cut = char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;
            return text[..cut].TrimEnd() + "...";
        }
        return "";
    }

    /// <summary>
    /// Adds a block that was made with its constructor and returns it, so that it can still be changed: <c>var line =
    /// section.Add(new HorizontalLine { SpaceAfter = 12 });</c>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="block"/> is null.</exception>
    public T Add<T>(T block) where T : Block
    {
        ArgumentNullException.ThrowIfNull(block);
        BlockList.Add(block);
        block.Container = this;
        return block;
    }

    /// <summary>
    /// The named styles of the document that the container is in, or null where that is not known: the
    /// container, or one that it is in, was not made by the methods that build a document. It is there for
    /// reading a paragraph's values before the document is laid out; the layout does not use it.
    /// </summary>
    internal ParagraphStyleCollection? DocumentStyles()
    {
        // A cell is in a table, which is in a section, a cell or a frame, and so on: a few steps. The limit
        // ends the walk where containers were put into one another in a ring.
        var container = this;
        for (int step = 0; container != null && step < 64; step++)
        {
            if (container is Section section) return section.Document?.Styles;
            container = container is TableCell cell ? cell.Row?.Table?.Container : container.PartOf ?? container.ContentOf?.Container;
        }
        return null;
    }

    /// <summary>
    /// Adds a form field that text is typed into, as wide as the room, and returns it: <c>section.AddTextField("name", "Name").Required = true;</c>.
    /// </summary>
    /// <param name="name">The name <see cref="PdfForm"/> finds it by, as <see cref="FormField.Name"/> says.</param>
    /// <param name="label">The text above the field, or null for none: see <see cref="FormField.Label"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or blank, or has a dot with nothing before or after it.</exception>
    public TextField AddTextField(string name, string? label = null) => Add(new TextField(name) { Label = label });

    /// <summary>Adds a form field that is a box to tick, and returns it.</summary>
    /// <param name="name">The name <see cref="PdfForm"/> finds it by, as <see cref="FormField.Name"/> says.</param>
    /// <param name="label">The text beside the box, or null for none: see <see cref="FormField.Label"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or blank, or has a dot with nothing before or after it.</exception>
    public CheckBox AddCheckBox(string name, string? label = null) => Add(new CheckBox(name) { Label = label });

    /// <summary>
    /// Adds one button of a group of which one can be chosen, and returns it. Add the others with the same name and a value of their own.
    /// </summary>
    /// <param name="name">The name of the group, as <see cref="FormField.Name"/> says.</param>
    /// <param name="value">What the group has as its value while this button is chosen: see <see cref="RadioButton.Value"/>.</param>
    /// <param name="label">The text beside the button, or null for none: see <see cref="FormField.Label"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> or <paramref name="value"/> is not one a button can have: see <see cref="RadioButton(string, string)"/>.</exception>
    public RadioButton AddRadioButton(string name, string value, string? label = null) => Add(new RadioButton(name, value) { Label = label });

    /// <summary>
    /// Adds a form field in which one text of a list is chosen, as wide as the room, and returns it. Unless it is made
    /// <see cref="FormField.Required"/>, people can also choose an empty entry: see <see cref="DropDown"/>.
    /// </summary>
    /// <param name="name">The name <see cref="PdfForm"/> finds it by, as <see cref="FormField.Name"/> says.</param>
    /// <param name="options">The texts to choose from, in their order. They are copied.</param>
    /// <param name="label">The text above the field, or null for none: see <see cref="FormField.Label"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or blank, or has a dot with nothing before or after it. Or one of <paramref name="options"/> is null.</exception>
    public DropDown AddDropDown(string name, IEnumerable<string> options, string? label = null) => Add(new DropDown(name, options) { Label = label });

    /// <summary>Adds an empty field for a signature with a certificate, which somebody signs later, and returns it: see <see cref="SignatureField"/>.</summary>
    /// <param name="name">The name that it is signed by, as <see cref="FormField.Name"/> says.</param>
    /// <param name="label">The text above the field, or null for none: see <see cref="FormField.Label"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or blank, or has a dot with nothing before or after it.</exception>
    public SignatureField AddSignatureField(string name, string? label = null) => Add(new SignatureField(name) { Label = label });

    /// <summary>Adds a paragraph and returns it, to be formatted or given more text.</summary>
    /// <param name="text">The text, in which "\n" starts a new line and "\t" goes to the next tab stop; "" for a
    /// paragraph that gets its text afterwards.</param>
    public Paragraph AddParagraph(string text = "")
    {
        ArgumentNullException.ThrowIfNull(text);
        return Add(text.Length == 0 ? new Paragraph() : new Paragraph(text));
    }

    /// <summary>
    /// Adds a paragraph in a named style of the document, given as an object: what
    /// <c>document.Styles.Add("Label")</c> returned, or <c>document.Styles["Label"]</c>.
    /// </summary>
    /// <param name="text">The text of the paragraph; "" for a paragraph that gets its text afterwards.</param>
    /// <param name="style">A style of the document this paragraph is in. See <see cref="Paragraph.ParagraphStyle"/>.</param>
    public Paragraph AddParagraph(string text, ParagraphStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        var paragraph = AddParagraph(text);
        paragraph.ParagraphStyle = style;
        return paragraph;
    }

    /// <summary>
    /// Adds a paragraph in a named style of the document, given by its name: "Heading1", or a name a style was
    /// added under with <c>document.Styles.Add("Label")</c>.
    /// </summary>
    /// <param name="text">The text of the paragraph; "" for a paragraph that gets its text afterwards.</param>
    /// <param name="style">
    /// The name of a style. It is looked up when the document is laid out; see <see cref="Paragraph.Style"/>.
    /// A paragraph in a heading style is a heading: <c>AddParagraph("Scope", "Heading2")</c> makes the paragraph
    /// that <c>AddHeading("Scope", 2)</c> makes.
    /// </param>
    public Paragraph AddParagraph(string text, string style)
    {
        ArgumentNullException.ThrowIfNull(style);
        if (string.IsNullOrWhiteSpace(style)) throw new ArgumentException("The name of a style cannot be empty. Leave it out for a paragraph without a style.", nameof(style));
        var paragraph = AddParagraph(text);
        paragraph.Style = style;
        return paragraph;
    }

    /// <summary>
    /// Adds a heading: a bookmark in the viewer, an entry of a contents list and a heading for a screen reader.
    /// Level 1 is the highest and 6 the lowest; other numbers count as the nearest of them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The heading is a paragraph in the heading style of its level, "Heading1" to "Heading6", which
    /// <see cref="Document.Styles"/> holds: bold, larger for the higher levels, and kept on the same page as
    /// the block after it. Change that style to change every heading of the level:
    /// <c>document.Styles.Heading1.Size = 18</c>. Change the heading itself to change one:
    /// <c>heading.TextStyle.Size = 24</c>, <c>heading.SpaceBefore += 10</c>.
    /// </para>
    /// <para>
    /// It is the style that makes the paragraph a heading, through its
    /// <see cref="ParagraphStyle.OutlineLevel"/>: <c>AddParagraph("Scope", "Heading2")</c> makes the same
    /// paragraph as <c>AddHeading("Scope", 2)</c>. A heading that is given another style afterwards is what
    /// that style says. For headings with a look of their own, base a style on a heading style:
    /// <c>document.Styles.Add("Chapter", document.Styles.Heading1)</c>.
    /// </para>
    /// <para>
    /// In a header or a footer, which is on every page, it has the look of a heading only: it is no bookmark and
    /// no entry of a contents list, and a screen reader skips it with the rest of the header or footer.
    /// </para>
    /// </remarks>
    public Paragraph AddHeading(string text, int level = 1)
    {
        level = Math.Clamp(level, 1, ParagraphStyleCollection.HeadingLevels);
        return Add(new Paragraph(text) { Style = ParagraphStyleCollection.HeadingName(level) });
    }

    /// <summary>
    /// Adds a paragraph with a bullet in front of it and returns it. Each point of a list is one call.
    /// </summary>
    /// <param name="text">The text of the point.</param>
    /// <param name="level">How deep the point is nested, from 0: the text is indented by 18 points, and by 18 more
    /// for each level. Set <see cref="Paragraph.LeftIndent"/> of what is returned for another indent.</param>
    public Paragraph AddBullet(string text, int level = 0) =>
        Add(new Paragraph(text) { ListMarker = "•", LeftIndent = 18 * (level + 1), SpaceAfter = 3 });

    /// <summary>
    /// Adds a paragraph with a number and a dot in front of it and returns it. NuxPdf does not count: each point of a
    /// list is one call and is given its number.
    /// </summary>
    /// <param name="number">The number that is shown.</param>
    /// <param name="text">The text of the point.</param>
    /// <param name="level">How deep the point is nested, from 0: the text is indented by 18 points, and by 18 more
    /// for each level.</param>
    /// <remarks>
    /// Where the number is wider than the indent, the first line of the text starts after it, further right than the
    /// other lines: from 100 on in an indent of 18 points at the usual size of 11, from 10 on in text above 12 points.
    /// For a long list, set <see cref="Paragraph.LeftIndent"/> of every point to a width that all the numbers fit in,
    /// such as 32 for numbers up to 9999 at 11 points.
    /// </remarks>
    /// <example>
    /// <code>
    /// // using NuxPdf.Layout;
    /// var doc = new Document();
    /// var section = doc.AddSection();
    /// string[] steps = ["Open the file.", "Fill in the form.", "Save it."];
    /// for (int i = 0; i &lt; steps.Length; i++) section.AddNumbered(i + 1, steps[i]);
    /// doc.Save("steps.pdf");
    /// </code>
    /// </example>
    public Paragraph AddNumbered(int number, string text, int level = 0) =>
        Add(new Paragraph(text) { ListMarker = number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".", LeftIndent = 18 * (level + 1), SpaceAfter = 3 });

    /// <summary>
    /// Adds an empty table and returns it, to be given columns and rows. It has thin gray lines and 4 points of
    /// padding in its cells until <see cref="Table.Border"/> and <see cref="Table.CellPadding"/> are set. The example has a
    /// quieter look to start from.
    /// </summary>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var doc = new Document();
    /// var table = doc.AddSection().AddTable();
    /// // One column takes the width that is left, the other is 80 points wide.
    /// table.AddColumn();
    /// table.AddColumn(80, TextAlignment.Right);
    /// // No boxes, a colored head, and a thin line beneath each row.
    /// table.Border = null;
    /// table.RowBorder = new PdfPen(PdfColor.LightGray, 0.5);
    /// table.CellPadding = 6;
    /// var head = table.AddHeaderRow("Item", "Amount");
    /// head.Background = PdfColor.FromHex("#5B3A8C");
    /// head.TextStyle = new TextStyle { Bold = true, Color = PdfColor.White };
    /// table.AddRow("Consulting", "1,200.00");
    /// doc.Save("table.pdf");
    /// </code>
    /// </example>
    public Table AddTable() => Add(new Table());

    /// <summary>
    /// Adds a row of boxes and returns it, to be given its boxes with <see cref="SideBySide.AddBox"/>: an address beside the data of an invoice, or cards. Unlike
    /// a table without lines it is no table to a screen reader.
    /// </summary>
    public SideBySide AddSideBySide() => Add(new SideBySide());
    /// <summary>
    /// Adds an empty table whose rows are made from objects of one type and returns it, to be given columns and objects:
    /// see <see cref="Table{T}"/>.
    /// </summary>
    /// <param name="culture">The culture that numbers and dates are written with, such as
    /// <c>CultureInfo.GetCultureInfo("en-GB")</c>.</param>
    /// <typeparam name="T">The type of the objects.</typeparam>
    /// <exception cref="ArgumentNullException"><paramref name="culture"/> is null.</exception>
    public Table<T> AddTable<T>(System.Globalization.CultureInfo culture) => Add(new Table<T>(culture));
    /// <summary>Adds a box placed at a fixed position on the page; see <see cref="TextFrame"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="left"/> or <paramref name="top"/> is beyond 2,147,483,647 either way or not a number, or
    /// <paramref name="width"/> is below 0, infinite or not a number.</exception>
    public TextFrame AddTextFrame(double left, double top, double? width = null) => Add(new TextFrame
    {
        Left = TextFrame.CheckLeft(left, nameof(left)),
        Top = TextFrame.CheckTop(top, nameof(top)),
        Width = TextFrame.CheckWidth(width, nameof(width)),
    });
    /// <summary>
    /// Adds an image beneath what was added before and returns its block. An image wider than the room there is made
    /// smaller to fit, and its shape is always kept.
    /// </summary>
    /// <param name="image">The image. Load a file once, with <see cref="PdfImage.FromFile(string)"/>, and use it
    /// wherever it is shown.</param>
    /// <param name="width">The width in points, or null for the size its file asks for (<see cref="ImageBlock.Width"/>).</param>
    /// <param name="altText">What the image shows, for screen readers; null only for decoration, which they then
    /// skip.</param>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var doc = new Document();
    /// var logo = PdfImage.FromFile("logo.png");
    /// doc.AddSection().AddImage(logo, width: 120, altText: "Tillerby Traders");
    /// doc.Save("logo.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0 or not a number.</exception>
    public ImageBlock AddImage(PdfImage image, double? width = null, string? altText = null) => Add(new ImageBlock(image) { Width = ImageBlock.CheckWidth(width, nameof(width)), AltText = altText });
    /// <summary>
    /// Adds a QR code beneath what was added before and returns its block. A phone or a scanner gives back the text as it is, and
    /// offers to open one that is an address with https:// at its start.
    /// </summary>
    /// <param name="text">What the code holds: an address, a number or any other text.</param>
    /// <param name="width">How wide and high it is in points, with its light border, or null for a size that is easy to scan
    /// (<see cref="QrCodeBlock.Width"/>). It is made smaller where there is less room, and <see cref="Document.Warnings"/> says when
    /// its squares are then narrower than 0.34 mm (<see cref="LayoutWarningKind.BarcodeTooSmall"/>).</param>
    /// <param name="altText">What screen readers say, in the language of the document, or null for "QR code: " and the text.</param>
    /// <param name="errorCorrection">How much of the code can be damaged and still be read.</param>
    /// <param name="gs1">Whether the text is GS1 content, with each application identifier in brackets before its value, such as "(01)09521234000129(10)A1234". It is
    /// checked, the brackets are left out of the code, and the code is a GS1 QR Code.</param>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var doc = new Document();
    /// var section = doc.AddSection();
    /// section.AddParagraph("Track your parcel:");
    /// section.AddQrCode("https://example.com/track/4711");
    /// doc.Save("parcel.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null. Nothing is added.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty, too long for a QR code, or cut in the middle of a
    /// character such as an emoji, or, with <paramref name="gs1"/>, not GS1 content. The message says what is wrong with it. Nothing is added.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0 or not a number, or
    /// <paramref name="errorCorrection"/> is not one of <see cref="QrErrorCorrection"/>. Nothing is added.</exception>
    public QrCodeBlock AddQrCode(string text, double? width = null, string? altText = null, QrErrorCorrection errorCorrection = QrErrorCorrection.Medium, bool gs1 = false) =>
        Add(new QrCodeBlock(text, errorCorrection, gs1) { Width = QrCodeBlock.CheckWidth(width, nameof(width)), AltText = altText });
    /// <summary>Adds a QR code. This is the call without the choice of GS1 content, for programs that were built with Preview 5 or earlier.</summary>
    /// <param name="text">What the code holds.</param>
    /// <param name="width">How wide and high it is in points, or null.</param>
    /// <param name="altText">What screen readers say, or null.</param>
    /// <param name="errorCorrection">How much of the code can be damaged and still be read.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public QrCodeBlock AddQrCode(string text, double? width, string? altText, QrErrorCorrection errorCorrection) => AddQrCode(text, width, altText, errorCorrection, gs1: false);
    /// <summary>
    /// Adds a Data Matrix beneath what was added before and returns its block: the small code of squares on parts, medicine and labels, which takes less room than a QR code.
    /// </summary>
    /// <param name="text">What the code holds: a number, a name or any other text, up to 1,304 bytes, 1,954 letters and digits or 2,608 digits.</param>
    /// <param name="width">How wide it is in points, with its light border, or null for a size that is easy to scan (<see cref="DataMatrixBlock.Width"/>). It is made smaller where there
    /// is less room, and <see cref="Document.Warnings"/> says when its squares are then narrower than 0.25 mm (<see cref="LayoutWarningKind.BarcodeTooSmall"/>).</param>
    /// <param name="altText">What screen readers say, in the language of the document, or null for "Data Matrix: " and the text.</param>
    /// <param name="gs1">Whether the text is GS1 content, with each application identifier in brackets before its value, such as "(01)09521234000129(17)271231(10)A1234". It
    /// is checked, the brackets are left out of the code, and the code is a GS1 DataMatrix, as medicine has it.</param>
    /// <param name="rectangular">Whether the code is low and wide, for a narrow place, and not a square. It has room for much less: 98 digits or 72 letters.</param>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var doc = new Document();
    /// var section = doc.AddSection();
    /// section.AddParagraph("Bearing 6204");
    /// section.AddDataMatrix("BRG-6204-2RS/0815", altText: "Code of the part");
    /// doc.Save("part.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null. Nothing is added.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty, too long, cut in the middle of a character such as an emoji, or, with <paramref name="gs1"/>, not GS1
    /// content. The message says what is wrong with it. Nothing is added.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0 or not a number. Nothing is added.</exception>
    public DataMatrixBlock AddDataMatrix(string text, double? width = null, string? altText = null, bool gs1 = false, bool rectangular = false) =>
        Add(new DataMatrixBlock(text, gs1, rectangular) { Width = DataMatrixBlock.CheckWidth(width, nameof(width)), AltText = altText });
    /// <summary>
    /// Adds a barcode beneath what was added before, with its value beneath the bars, and returns its block.
    /// </summary>
    /// <param name="value">What the barcode holds: a number or a code of your own, or the number of a product with its check digit.</param>
    /// <param name="type">The kind: <see cref="BarcodeType.Code128"/>, for numbers and codes of your own, unless another is given.</param>
    /// <param name="width">How wide it is in points, with the light space at both sides, or null for a width that is easy to scan
    /// (<see cref="BarcodeBlock.Width"/>). It is made narrower where there is less room, and <see cref="Document.Warnings"/> says when
    /// its bars are then too narrow for many scanners (<see cref="LayoutWarningKind.BarcodeTooSmall"/>).</param>
    /// <param name="height">How high it is in points, with the text, or null for the usual height (<see cref="BarcodeBlock.Height"/>).</param>
    /// <param name="altText">What screen readers say, in the language of the document, or null for "Barcode: " and the value.</param>
    /// <param name="showText">Whether the value stands beneath the bars, for people to read.</param>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var doc = new Document();
    /// var section = doc.AddSection();
    /// section.AddHeading("Delivery note DN-2027-00410");
    /// section.AddBarcode("DN-2027-00410");
    /// section.AddBarcode("9521234000013", BarcodeType.Ean13);
    /// doc.Save("delivery-note.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null. Nothing is added.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is something that the kind of barcode cannot hold, such as a letter in
    /// the number of a product or a wrong check digit. The message says what is wrong with it. Nothing is added.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not one of <see cref="BarcodeType"/>, or
    /// <paramref name="width"/> or <paramref name="height"/> is below 0 or not a number. Nothing is added.</exception>
    public BarcodeBlock AddBarcode(string value, BarcodeType type = BarcodeType.Code128, double? width = null, double? height = null, string? altText = null, bool showText = true) =>
        Add(new BarcodeBlock(value, type)
        {
            Width = BarcodeBlock.CheckWidth(width, nameof(width)), Height = BarcodeBlock.CheckHeight(height, nameof(height)), AltText = altText, ShowText = showText,
        });
    /// <summary>
    /// Adds a bar chart of the objects of a program and returns it: a bar for each object, or one for each of several values (<see cref="Chart{T}.AddSeries"/>). The bars
    /// stand upright, and run to the right where their names have no room beneath them.
    /// </summary>
    /// <param name="title">The line above the chart, or null for none.</param>
    /// <param name="items">The objects of the program, one for each bar. They are read once, here.</param>
    /// <param name="label">What stands beneath the bar of an object: a text, a date or a number.</param>
    /// <param name="value">The value of an object, a number, or null where it has none. Leave it out for several, and add each with <see cref="Chart{T}.AddSeries"/>.</param>
    /// <param name="width">How wide the chart is in points, or null for all the room there is.</param>
    /// <param name="height">How high it is in points, or null for a height that suits (<see cref="Chart.Height"/>).</param>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var sales = new[] { (Month: "January", Amount: 41200m), (Month: "February", Amount: 38900m), (Month: "March", Amount: 45100m) };
    /// var doc = new Document();
    /// var section = doc.AddSection();
    /// section.AddBarChart("Sales in 2027, in euros", sales, s => s.Month, s => s.Amount);
    /// doc.Save("sales.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="label"/> is null. Nothing is added.</exception>
    /// <exception cref="ArgumentException">A value is not a number, or not a finite one. The message has the number of the object. Nothing is added.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is below 0 or not a number. Nothing is added.</exception>
    public Chart<T> AddBarChart<T>(string? title, IEnumerable<T> items, Func<T, object?> label, Func<T, object?>? value = null, double? width = null, double? height = null)
    {
        (width, height) = (Chart.CheckWidth(width, nameof(width)), Chart.CheckHeight(height, nameof(height)));
        var chart = Chart.Bar(title, items, label, value);
        (chart.Width, chart.Height) = (width, height);
        return Add(chart);
    }
    /// <summary>
    /// Adds a line chart of the objects of a program and returns it, with one line or several (<see cref="Chart{T}.AddSeries"/>). Dates and numbers
    /// stand as far apart as they are, from the earliest on; texts stand side by side in the order given.
    /// </summary>
    /// <param name="title">The line above the chart, or null for none.</param>
    /// <param name="items">The objects of the program, one for each point. They are read once, here.</param>
    /// <param name="label">What stands beneath the point of an object: a date, a number or a text.</param>
    /// <param name="value">The value of an object, a number, or null for a gap in the line. Leave it out for several, and add each with <see cref="Chart{T}.AddSeries"/>.</param>
    /// <param name="width">How wide the chart is in points, or null for all the room there is.</param>
    /// <param name="height">How high it is in points, or null for a height that suits (<see cref="Chart.Height"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="label"/> is null. Nothing is added.</exception>
    /// <exception cref="ArgumentException">A value is not a number, or not a finite one. The message has the number of the object. Nothing is added.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is below 0 or not a number. Nothing is added.</exception>
    public Chart<T> AddLineChart<T>(string? title, IEnumerable<T> items, Func<T, object?> label, Func<T, object?>? value = null, double? width = null, double? height = null)
    {
        (width, height) = (Chart.CheckWidth(width, nameof(width)), Chart.CheckHeight(height, nameof(height)));
        var chart = Chart.Line(title, items, label, value);
        (chart.Width, chart.Height) = (width, height);
        return Add(chart);
    }
    /// <summary>
    /// Adds a pie of the objects of a program and returns it: a slice for each object, with its name, its value and its share beside the pie. Of more than six slices the five largest
    /// stay, and the rest is one (<see cref="Chart.OtherText"/>).
    /// </summary>
    /// <param name="title">The line above the chart, or null for none.</param>
    /// <param name="items">The objects of the program, one for each slice. They are read once, here.</param>
    /// <param name="label">The name of the slice of an object.</param>
    /// <param name="value">The value of an object, a number, or null where it has none. One below 0 has no slice.</param>
    /// <param name="width">How wide the chart is in points, or null for all the room there is.</param>
    /// <param name="height">How high it is in points, or null for a height that suits (<see cref="Chart.Height"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/>, <paramref name="label"/> or <paramref name="value"/> is null. Nothing is added.</exception>
    /// <exception cref="ArgumentException">A value is not a number, or not a finite one. The message has the number of the object. Nothing is added.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is below 0 or not a number. Nothing is added.</exception>
    public Chart<T> AddPieChart<T>(string? title, IEnumerable<T> items, Func<T, object?> label, Func<T, object?> value, double? width = null, double? height = null)
    {
        (width, height) = (Chart.CheckWidth(width, nameof(width)), Chart.CheckHeight(height, nameof(height)));
        var chart = Chart.Pie(title, items, label, value);
        (chart.Width, chart.Height) = (width, height);
        return Add(chart);
    }
    /// <summary>Adds a list of all headings in the document with dot leaders and page numbers.</summary>
    public TableOfContents AddTableOfContents() => Add(new TableOfContents());
    /// <summary>
    /// Starts a new page for what is added next. While the text is still at the top of a page it does nothing, so two
    /// in a row leave no blank page; with a spacer between them (<see cref="AddSpacer"/>) they do. A page that holds a
    /// text frame alone is not empty where the frame has content, a background or a border: the text goes on after it
    /// on a new page. In a table cell, a text frame, a header or a footer it has no effect.
    /// </summary>
    /// <returns>The page break.</returns>
    public PageBreak AddPageBreak() => Add(new PageBreak());
    /// <summary>
    /// Starts a new page only where less than a height is left on this one, so that what follows has at least that much room. Put it
    /// above a heading, not between the heading and its text. It does nothing in text in columns, a table cell, a text frame, a header or a footer.
    /// </summary>
    /// <param name="unlessRoomFor">The height in points. More than a page has room for counts as all of its room.</param>
    /// <exception cref="ArgumentOutOfRangeException">The height is below 0, larger than 2,147,483,647 or not a number. Nothing is added.</exception>
    public PageBreak AddPageBreak(double unlessRoomFor) => Add(new PageBreak { UnlessRoomFor = GivenNumber.Size(unlessRoomFor, "The room that a page break looks for", nameof(unlessRoomFor)) });
    /// <summary>
    /// Returns a place for blocks that stay on one page: what is added to it goes to the next page as a whole where it does not fit
    /// on this one, with its footnotes and with a heading right above it. Where no page has room for all of it, it is laid out as if it
    /// had been added without this, and <see cref="Document.Warnings"/> says so (<see cref="LayoutWarningKind.KeepTogetherDivided"/>).
    /// In a table cell the same holds for the room of the cell. A text frame, a header and a footer are on one page in any case.
    /// </summary>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// var doc = new Document();
    /// var section = doc.AddSection();
    /// var signature = section.AddKeepTogether();
    /// signature.AddParagraph("Both sides have read this agreement.");
    /// signature.AddSpacer(40);
    /// signature.AddParagraph("Place, date and signature");
    /// doc.Save("agreement.pdf");
    /// </code>
    /// </example>
    public BlockContainer AddKeepTogether() => Add(new KeptBlocks()).Content;
    /// <summary>
    /// Adds empty space of a height in points and returns it, to change its height. What does not fit at the bottom
    /// of a page is dropped.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The height is below 0 or not a number.</exception>
    public Spacer AddSpacer(double height) => Add(new Spacer(height));
    /// <summary>
    /// Adds a horizontal line across the available width and returns it, to change its pen or the space around it. It
    /// is gray and 0.75 points wide, with 6 points of space above and beneath.
    /// </summary>
    public HorizontalLine AddHorizontalLine() => Add(new HorizontalLine());
}

/// <summary>What a <see cref="TextFrame"/> position is measured from.</summary>
public enum FrameReference
{
    /// <summary>The left or top page margin.</summary>
    Margin,
    /// <summary>The left or top edge of the page.</summary>
    Page,
}

/// <summary>
/// A box of content at a fixed position on the page. It takes no room in the text flow: the blocks before
/// and after it are laid out as if it were not there, and it is drawn on the page where the flow has got to.
/// Content that is taller than the frame is not carried to another page. What is off the paper cannot be seen, and
/// <see cref="Document.Warnings"/> has a <see cref="LayoutWarningKind.ContentClipped"/> warning.
/// </summary>
public sealed class TextFrame : Block
{
    /// <summary>Distance in points from the left reference to the frame's left edge.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double Left { get => _left; set => _left = CheckLeft(value, nameof(value)); }
    private double _left;
    internal static double CheckLeft(double left, string parameter) => GivenNumber.Place(left, "The place of a text frame from the left", parameter);
    /// <summary>Distance in points from the top reference to the frame's top edge.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double Top { get => _top; set => _top = CheckTop(value, nameof(value)); }
    private double _top;
    internal static double CheckTop(double top, string parameter) => GivenNumber.Place(top, "The place of a text frame from the top", parameter);
    /// <summary>Width in points; null extends the frame to the right margin.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, infinite or not a number.</exception>
    public double? Width { get => _width; set => _width = CheckWidth(value, nameof(value)); }
    private double? _width;
    internal static double? CheckWidth(double? width, string parameter) => GivenNumber.AnySize(width, "The width of a text frame", parameter);
    /// <summary>
    /// Height of the background and border in points; null, the default, fits the content. Content is never cut off:
    /// where it is taller it runs past the bottom edge, and <see cref="Document.Warnings"/> has a
    /// <see cref="LayoutWarningKind.TextFrameTooSmall"/> warning.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, infinite or not a number.</exception>
    public double? Height { get => _height; set => _height = GivenNumber.AnySize(value, "The height of a text frame", nameof(value)); }
    private double? _height;
    /// <summary>
    /// Whether <see cref="Left"/> is measured from the left margin (the default) or from the left edge of the page.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="FrameReference"/>.</exception>
    public FrameReference HorizontalReference { get => _horizontal; set => _horizontal = Check(value, nameof(value)); }
    private FrameReference _horizontal = FrameReference.Margin;
    private static FrameReference Check(FrameReference reference, string parameter) => GivenNumber.OneOf(reference, "What the place of a text frame is measured from", parameter);
    /// <summary>
    /// Whether <see cref="Top"/> is measured from the top margin (the default) or from the top edge of the page.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="FrameReference"/>.</exception>
    public FrameReference VerticalReference { get => _vertical; set => _vertical = Check(value, nameof(value)); }
    private FrameReference _vertical = FrameReference.Margin;
    /// <summary>The color the frame is filled with, behind its content; null, the default, leaves it open.</summary>
    public PdfColor? Background { get; set; }
    /// <summary>
    /// The color at the right edge, which <see cref="Background"/> changes into from the left edge on. Null, the default, for one color. A frame that has it without a
    /// <see cref="Background"/> is refused with an <see cref="InvalidOperationException"/> when the document is laid out.
    /// </summary>
    public PdfColor? BackgroundEnd { get; set; }
    /// <summary>
    /// The pen for a line around the frame, drawn with its middle on the edge; null, the default, for none.
    /// </summary>
    public PdfPen? Border { get; set; }
    /// <summary>
    /// The radius of the four corners in points. The default is 0, for square corners. More than half of the shorter side counts as half of it. Where the padding is too
    /// small to keep the content out of the corners, pictures, the colors and lines of a table and the lines of paragraphs are cut off there. Text is not.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double CornerRadius { get => _cornerRadius; set => _cornerRadius = GivenNumber.Size(value, "The radius of the corners of a text frame", nameof(value)); }
    private double _cornerRadius;
    /// <summary>
    /// Space between the frame's edges and its content, on all four sides, in points. At the left and the right it is
    /// smaller in a frame that is too narrow for it, so that the content starts inside the frame.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double Padding { get => _padding; set => _padding = GivenNumber.Size(value, "The padding of a text frame", nameof(value)); }
    private double _padding;
    /// <summary>
    /// Formatting for all text in the frame. What is not set in it is inherited from the document, and a paragraph's
    /// own formatting wins over it.
    /// </summary>
    public TextStyle TextStyle { get => _style; set => _style = value ?? throw TextStyle.Missing(nameof(TextStyle)); }
    private TextStyle _style = new();
    /// <summary>
    /// What the frame holds. Use it to add what the frame has no method for, such as a list or a heading.
    /// </summary>
    public BlockContainer Content { get; }

    /// <summary>
    /// Makes an empty frame at the top left of the margins. <see cref="BlockContainer.AddTextFrame"/> makes one at a
    /// position and adds it.
    /// </summary>
    public TextFrame() => Content = new BlockContainer { ContentOf = this };

    /// <summary>How the text of the frame begins, for a message: about 30 characters of its first paragraph with text, or of its first table's.</summary>
    internal string FirstText() => Content.FirstText();

    /// <summary>
    /// Adds a paragraph to the frame and returns it. In the text "\n" starts a new line; "" makes a paragraph that
    /// gets its text afterwards.
    /// </summary>
    public Paragraph AddParagraph(string text = "") => Content.AddParagraph(text);
    /// <summary>Adds a paragraph in a named style of the document, given as an object.</summary>
    public Paragraph AddParagraph(string text, ParagraphStyle style) => Content.AddParagraph(text, style);
    /// <summary>Adds a paragraph in a named style of the document, given by its name.</summary>
    public Paragraph AddParagraph(string text, string style) => Content.AddParagraph(text, style);
    /// <summary>Adds an empty table to the frame and returns it, to be given columns and rows.</summary>
    public Table AddTable() => Content.AddTable();
    /// <summary>Adds an empty table whose rows are made from objects of one type, as <see cref="BlockContainer.AddTable{T}"/> does.</summary>
    /// <param name="culture">The culture that numbers and dates are written with.</param>
    /// <typeparam name="T">The type of the objects.</typeparam>
    /// <exception cref="ArgumentNullException"><paramref name="culture"/> is null.</exception>
    public Table<T> AddTable<T>(System.Globalization.CultureInfo culture) => Content.AddTable<T>(culture);
    /// <summary>
    /// Adds an image to the frame and returns its block, as <see cref="BlockContainer.AddImage"/> does.
    /// </summary>
    /// <param name="image">The image.</param>
    /// <param name="width">The width in points, or null for the size its file asks for (<see cref="ImageBlock.Width"/>). It is never wider
    /// than the frame.</param>
    /// <param name="altText">What the image shows, for screen readers; null only for decoration.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0 or not a number.</exception>
    public ImageBlock AddImage(PdfImage image, double? width = null, string? altText = null) => Content.AddImage(image, width, altText);
    /// <summary>
    /// Adds a QR code to the frame and returns its block, as <see cref="BlockContainer.AddQrCode(string, double?, string?, QrErrorCorrection, bool)"/> does.
    /// </summary>
    /// <param name="text">What the code holds.</param>
    /// <param name="width">How wide and high it is in points, with its light border, or null for a size that is easy to scan.
    /// It is never wider than the frame.</param>
    /// <param name="altText">What screen readers say, or null for "QR code: " and the text.</param>
    /// <param name="errorCorrection">How much of the code can be damaged and still be read.</param>
    /// <param name="gs1">Whether the text is GS1 content, with each application identifier in brackets before its value, such as "(01)09521234000129(10)A1234". It is
    /// checked, the brackets are left out of the code, and the code is a GS1 QR Code.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty, too long for a QR code, or cut in the middle of a character, or, with <paramref name="gs1"/>, not GS1 content.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0 or not a number, or
    /// <paramref name="errorCorrection"/> is not one of <see cref="QrErrorCorrection"/>.</exception>
    public QrCodeBlock AddQrCode(string text, double? width = null, string? altText = null, QrErrorCorrection errorCorrection = QrErrorCorrection.Medium, bool gs1 = false) =>
        Content.AddQrCode(text, width, altText, errorCorrection, gs1);
    /// <summary>Adds a QR code. This is the call without the choice of GS1 content, for programs that were built with Preview 5 or earlier.</summary>
    /// <param name="text">What the code holds.</param>
    /// <param name="width">How wide and high it is in points, or null.</param>
    /// <param name="altText">What screen readers say, or null.</param>
    /// <param name="errorCorrection">How much of the code can be damaged and still be read.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public QrCodeBlock AddQrCode(string text, double? width, string? altText, QrErrorCorrection errorCorrection) => AddQrCode(text, width, altText, errorCorrection, gs1: false);
    /// <summary>
    /// Adds a Data Matrix to the frame and returns its block, as <see cref="BlockContainer.AddDataMatrix"/> does.
    /// </summary>
    /// <param name="text">What the code holds: a number, a name or any other text, up to 1,304 bytes, 1,954 letters and digits or 2,608 digits.</param>
    /// <param name="width">How wide it is in points, with its light border, or null for a size that is easy to scan. It is never wider than the frame.</param>
    /// <param name="altText">What screen readers say, or null for "Data Matrix: " and the text.</param>
    /// <param name="gs1">Whether the text is GS1 content, with each application identifier in brackets before its value, such as "(01)09521234000129(17)271231(10)A1234". It
    /// is checked, the brackets are left out of the code, and the code is a GS1 DataMatrix, as medicine has it.</param>
    /// <param name="rectangular">Whether the code is low and wide, for a narrow place, and not a square. It has room for much less: 98 digits or 72 letters.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty, too long, cut in the middle of a character such as an emoji, or, with <paramref name="gs1"/>, not GS1
    /// content. The message says what is wrong with it.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0 or not a number.</exception>
    public DataMatrixBlock AddDataMatrix(string text, double? width = null, string? altText = null, bool gs1 = false, bool rectangular = false) =>
        Content.AddDataMatrix(text, width, altText, gs1, rectangular);
    /// <summary>
    /// Adds a barcode to the frame and returns its block, as <see cref="BlockContainer.AddBarcode"/> does.
    /// </summary>
    /// <param name="value">What the barcode holds.</param>
    /// <param name="type">The kind: <see cref="BarcodeType.Code128"/> unless another is given.</param>
    /// <param name="width">How wide it is in points, with the light space at both sides, or null for a width that is easy to scan.
    /// It is never wider than the frame.</param>
    /// <param name="height">How high it is in points, with the text, or null for the usual height.</param>
    /// <param name="altText">What screen readers say, or null for "Barcode: " and the value.</param>
    /// <param name="showText">Whether the value stands beneath the bars.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is something that the kind of barcode cannot hold. The message says why.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not one of <see cref="BarcodeType"/>, or
    /// <paramref name="width"/> or <paramref name="height"/> is below 0 or not a number.</exception>
    public BarcodeBlock AddBarcode(string value, BarcodeType type = BarcodeType.Code128, double? width = null, double? height = null, string? altText = null, bool showText = true) =>
        Content.AddBarcode(value, type, width, height, altText, showText);
}

/// <summary>A column of a <see cref="Table"/>: how wide it is and how the text in it is aligned.</summary>
public sealed class TableColumn
{
    /// <summary>
    /// Fixed width in points, or null to share the remaining width according to <see cref="Weight"/>. Where the
    /// columns are wider together than the room there is, each is made narrower in proportion, and
    /// <see cref="Document.Warnings"/> holds a <see cref="LayoutWarningKind.TableMadeNarrower"/> warning.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, above 2,147,483,647 or not a number.</exception>
    public double? Width
    {
        get => _width;
        set => _width = CheckWidth(value, nameof(value));
    }
    internal static double? CheckWidth(double? width, string parameter) => width is null or >= 0 and <= PdfGraphics.MaxNumber ? width
        : throw new ArgumentOutOfRangeException(parameter, width, "The Width of a table column is 0 to 2147483647 points, or null for a share of the width that is left.");
    private double? _width;
    /// <summary>
    /// This column's share of the width that the columns with a <see cref="Width"/> leave: a column of weight 2 gets
    /// twice as much as one of weight 1, the default. A column of weight 0 gets next to nothing
    /// beside one of a greater weight. It is not used when <see cref="Width"/> is set.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, infinite or not a number.</exception>
    public double Weight { get => _weight; set => _weight = GivenNumber.AnySize(value, "The weight of a table column", nameof(value)); }
    private double _weight = 1;
    /// <summary>
    /// How text in the column's cells is aligned; <see cref="TextAlignment.Left"/> unless it is set. The alignment of a
    /// cell, and one other than left on a paragraph, win over it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="TextAlignment"/>.</exception>
    public TextAlignment Alignment { get => _alignment; set => (_alignment, AlignmentGiven) = (CheckAlignment(value, nameof(value)), true); }
    internal bool AlignmentGiven { get; private set; }
    private TextAlignment _alignment = TextAlignment.Left;
    internal static TextAlignment CheckAlignment(TextAlignment alignment, string parameter) => GivenNumber.OneOf(alignment, "The alignment of a table column", parameter);

    /// <summary>
    /// The most lines that each paragraph in the cells of this column has, where the paragraph and its style do not say: see
    /// <see cref="Paragraph.MaxLines"/>. Null (the default) shows every line.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int? MaxLines { get => _maxLines; set => _maxLines = Paragraph.CheckMaxLines(value); }
    private int? _maxLines;

    /// <summary>What the column shows of an object, where a <see cref="Table{T}"/> made it with a header.</summary>
    internal object? Shows;
}

/// <summary>
/// The four edges of a table cell (<see cref="TableCell.Borders"/>) or of a paragraph
/// (<see cref="Paragraph.Borders"/>). A null pen draws no line on that edge. Four edges with equal pens are drawn as one
/// rectangle, so that the corners are joined; otherwise each edge is a line of its own.
/// </summary>
public sealed class Borders
{
    /// <summary>The pen for the line on the left edge; null for no line.</summary>
    public PdfPen? Left { get; set; }
    /// <summary>The pen for the line on the top edge; null for no line.</summary>
    public PdfPen? Top { get; set; }
    /// <summary>The pen for the line on the right edge; null for no line.</summary>
    public PdfPen? Right { get; set; }
    /// <summary>The pen for the line on the bottom edge; null for no line.</summary>
    public PdfPen? Bottom { get; set; }

    /// <summary>
    /// Borders without a line, a new object each time. On a table cell it takes away the lines the table draws around
    /// it, though a neighbor still draws its own line on the edge they share.
    /// </summary>
    public static Borders None => new();
    /// <summary>Borders with the same line on all four edges, or with none when the pen is null.</summary>
    public static Borders All(PdfPen? pen) => new() { Left = pen, Top = pen, Right = pen, Bottom = pen };
    /// <summary>Borders with a line on the top and bottom edges and none at the sides.</summary>
    public static Borders Horizontal(PdfPen? pen) => new() { Top = pen, Bottom = pen };

    /// <summary>
    /// Whether four sides are drawn as one rectangle, whose corners are joined: all of them have a line, with the same
    /// pen or with pens that are equal. The one rule for a paragraph and a table cell.
    /// </summary>
    internal static bool OnePen(PdfPen? left, PdfPen? top, PdfPen? right, PdfPen? bottom) =>
        left != null && left == top && left == right && left == bottom;
}

/// <summary>
/// A cell of a table. It holds what a section can hold: paragraphs, images, lists and other tables.
/// <see cref="TableRow.AddCell"/> adds one, and <c>row[0]</c> gives the one at an index, after adding empty cells up
/// to it where the row has fewer.
/// </summary>
public sealed class TableCell : BlockContainer
{
    /// <summary>Makes an empty cell, to be put into the cells of a row.</summary>
    public TableCell() { }
    /// <summary>A cell that stands for a <see cref="Box"/>: it holds the list of its blocks, and has its padding.</summary>
    internal TableCell(List<Block> blocks, double padding) : base(blocks) => OwnPadding = padding;
    internal readonly double OwnPadding;
    /// <summary>The radius of the corners and the second color of a <see cref="Box"/>.</summary>
    internal double OwnRadius;
    internal PdfColor? OwnBackgroundEnd;

    /// <summary>Number of columns the cell covers: 1 to 1,000, the most columns a table has.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The number is below 1 or above 1,000.</exception>
    public int ColumnSpan { get => _columnSpan; set => _columnSpan = Table.CheckColumnSpan(value, nameof(value)); }
    private int _columnSpan = 1;

    /// <summary>
    /// Number of rows the cell covers, 1 or more. A span that reaches past the last row of the table, or for a cell
    /// of a header row past the last header row, ends there. Rows joined by a span stay on one page where they fit on
    /// one. Where they are taller together than a page has room for, they are divided where the page ends, and the
    /// cell goes on with them on the next page. Header rows are not divided.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The number is below 1.</exception>
    public int RowSpan { get => _rowSpan; set => _rowSpan = Table.CheckRowSpan(value, nameof(value)); }
    private int _rowSpan = 1;
    /// <summary>Borders for this cell; null uses the table's <see cref="Table.Border"/> on all four edges.</summary>
    public Borders? Borders { get; set; }
    /// <summary>
    /// The color the cell is filled with; null, the default, shows the <see cref="TableRow.Background"/> of its row.
    /// </summary>
    public PdfColor? Background { get; set; }
    /// <summary>Where the content is placed when the cell is higher than it: at the top unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="NuxPdf.VerticalAlignment"/>.</exception>
    public VerticalAlignment VerticalAlignment { get => _vertical; set => _vertical = GivenNumber.OneOf(value, "The vertical alignment of a table cell", nameof(value)); }
    private VerticalAlignment _vertical = VerticalAlignment.Top;
    /// <summary>Overrides the column's alignment for paragraphs in this cell.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="TextAlignment"/>.</exception>
    public TextAlignment? Alignment { get => _alignment; set => (_alignment, AtStart) = (GivenNumber.OneOf(value, "The alignment of a table cell", nameof(value)), false); }
    private TextAlignment? _alignment;
    /// <summary>
    /// Formatting for all text in the cell. It wins over the style of the row and of the table, and a paragraph's own
    /// formatting wins over it.
    /// </summary>
    public TextStyle TextStyle { get => _style; set => _style = value ?? throw TextStyle.Missing(nameof(TextStyle)); }
    private TextStyle _style = new();

    /// <summary>The row the cell was made by, or null for a cell that was put into a list of cells directly.</summary>
    internal TableRow? Row;

    /// <summary>
    /// The alignment that the cell sets for its paragraphs in a column: its own, or that of a column that is
    /// centred or right-aligned. Null in a left-aligned column, which is what a column is from the start and
    /// so says nothing: there the base style of the document decides.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <param name="fromRight">Whether the table runs from right to left: what says nothing begins at the right there, and a left alignment that was set says something.</param>
    internal TextAlignment? AlignmentIn(TableColumn column, bool fromRight) =>
        AtStart && fromRight ? TextAlignment.Right : Alignment ?? (column.Alignment == TextAlignment.Left && !(fromRight && column.AlignmentGiven) ? null : column.Alignment);

    /// <summary>Whether the text begins where a line does, whatever the column says: at the left, and at the right in a table that runs from right to left.</summary>
    internal bool AtStart { get; private set; }
    internal void StartsLine() => (_alignment, AtStart) = (TextAlignment.Left, true);
}

/// <summary>
/// A row of a table. <see cref="Table.AddRow"/> adds one with a text for each cell; <see cref="AddCell"/> adds cells
/// one by one.
/// </summary>
public sealed class TableRow
{
    /// <summary>The table the row was made by, or null for a row that was put into a list of rows directly.</summary>
    internal Table? Table;

    /// <summary>
    /// The cells from left to right. A cell that spans columns is one entry, and a column covered by a cell from a
    /// row above has none. Where the row has fewer cells than the table has columns, empty ones are drawn. Use
    /// <see cref="AddCell"/> to add one.
    /// </summary>
    public Collection<TableCell> Cells => _cells ?? Interlocked.CompareExchange(ref _cells, new(CellList), null) ?? _cells;
    private Collection<TableCell>? _cells;
    internal readonly List<TableCell> CellList = new();
    /// <summary>Whether blocks that stay together are in a cell of it, or in a table or a box there.</summary>
    internal bool HoldsKeptBlocks => CellList.Exists(static cell => cell.HoldsKeptBlocks);
    /// <summary>
    /// The color the cells of the row are filled with, apart from those with a <see cref="TableCell.Background"/> of
    /// their own; null, the default, for none.
    /// </summary>
    public PdfColor? Background { get; set; }
    /// <summary>
    /// Formatting for all text in the row. It wins over the style of the table, and that of a cell wins over it.
    /// </summary>
    public TextStyle TextStyle { get => _style; set => _style = value ?? throw TextStyle.Missing(nameof(TextStyle)); }
    private TextStyle _style = new();
    /// <summary>
    /// The least height of the row in points, cell padding included. Content that is taller makes the row
    /// taller. Not used when <see cref="Height"/> is set.
    /// <para>
    /// A row whose content fits on the page and whose least height does not moves to the next page whole. Where the
    /// least height is more than a page, or more than a page has left beneath the header rows of the table, the row
    /// starts where it is when its content can be divided, and otherwise at the top of the next page. In both cases it
    /// keeps that height and runs over the bottom margin, and what its cells put in the middle or at the bottom is
    /// moved up as far as it takes to be above that margin. A row whose content does not fit is divided between
    /// pages, and its parts are as tall as what they hold.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is larger than 2,147,483,647, infinite or not a number.</exception>
    public double MinHeight { get => _minHeight; set => _minHeight = GivenNumber.AtMost(GivenNumber.Finite(value, "The least height of a table row", nameof(value)), "The least height of a table row", nameof(value)); }
    private double _minHeight;
    /// <summary>
    /// The exact height of the row in points, or null (the default) for a row that is as tall as its content.
    /// Zero, a negative number and infinity count as null. When this is set,
    /// <see cref="MinHeight"/> is not used.
    /// <para>
    /// The height is that of the whole row, cell padding included, measured from the top edge of the row to its
    /// bottom edge. Border lines take no room of their own: a line is drawn with its middle on the edge, so the
    /// line between two rows lies half in each of them. N rows of height h therefore take exactly N × h, from the
    /// middle of the line above the first to the middle of the line beneath the last, whatever the lines are.
    /// Those two outer lines reach half their width beyond that, as they do on every table.
    /// </para>
    /// <para>
    /// Content never makes the row taller. Content that fits between the padding above and beneath is placed as in
    /// any other row of that height. Content that is taller starts at the padding above, whatever
    /// <see cref="TableCell.VerticalAlignment"/> says, and runs on into the padding beneath. What would pass the
    /// bottom edge of the cell is cut off: nothing of it is drawn outside the cell and the rows beneath stay where
    /// they are. <see cref="Document.Warnings"/> then holds a <see cref="LayoutWarningKind.ContentClipped"/>
    /// warning that names the row and the page. Only the drawing is cut. In a tagged document the text is still
    /// content of the cell, so a screen reader reads all of it, and so does anything that takes the text out of
    /// the file.
    /// </para>
    /// <para>
    /// A link in text that is cut through is active only where the text is shown. A link whose text is not shown
    /// at all is no link in the file: it has no place where it could be active, so it gets no annotation, and in
    /// a tagged document no Link element either. Its text is then plain text of its paragraph, where the same
    /// cell in a taller row has a Link element.
    /// </para>
    /// <para>
    /// A cell that spans rows is as tall as its rows together. If its content needs more, the last of its rows
    /// that has no exact height takes the difference. If every one of them has an exact height, the content is
    /// cut off at the bottom edge of the last. Rows joined by a cell stay on one page where they fit on one.
    /// Where they are taller together than a page has room for, they are divided where the page ends, and so is
    /// the cell: a part of it with its background and borders is on each page, its content going on from one
    /// part to the next. A row with an exact height keeps it, and the cell is divided between such rows. Where the
    /// rows left for the next page all have an exact height and are too low for what is left of the cell, an
    /// empty row above them there makes up for it, so that a division cuts off nothing the cell would show without it. Header
    /// rows joined by a cell are not divided; where they are taller than a page,
    /// <see cref="Document.Warnings"/> holds a <see cref="LayoutWarningKind.SpanTallerThanPage"/> warning.
    /// </para>
    /// <para>
    /// A row with an exact height is never divided between two pages, also when
    /// <see cref="Table.AllowRowsToSplit"/> is true: it moves to the next page whole. A row that is taller than
    /// an empty page has room for (beneath the header rows, where the table has them) starts at the top of a page
    /// and runs over the bottom margin and off the page; <see cref="Document.Warnings"/> then holds a
    /// <see cref="LayoutWarningKind.RowTallerThanPage"/> warning. That warning and the one for a cell that spans
    /// rows are given for a table in the text of a section, not for one in a header, a footer or a text frame.
    /// A header row with an exact height has that height on every page it is repeated on.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a number, or a finite one larger than 2,147,483,647.</exception>
    public double? Height { get => _height; set => _height = value is { } height && !double.IsPositiveInfinity(height) ? GivenNumber.AtMost(height, "The height of a table row", nameof(value)) : value; }
    private double? _height;

    /// <summary>
    /// Keeps this row on the same page as the row that follows. The default is false. Set it on every row of a group but
    /// its last, and the group stays together: the row with a total is then never alone at the top of a page.
    /// <para>
    /// Rows that fit on one page together, beneath the header rows, move to the next page whole where they do not fit on
    /// this one. More rows than that are divided between pages, and then only the first two and the last two of them stay
    /// together. So they are where a paragraph kept with the table, such as a heading, has no room above all of them.
    /// </para>
    /// <para>
    /// Set on every row, it makes the whole table one group. On the last row of a table it does nothing: the table is not
    /// kept with the block after it. A header row is always kept with the row after it. The property does nothing in a
    /// text frame, a header or a footer.
    /// </para>
    /// </summary>
    /// <example>
    /// <code>
    /// // using NuxPdf.Layout;
    /// var doc = new Document();
    /// var table = doc.AddSection().AddTable();
    /// table.AddHeaderRow("Item", "Amount");
    /// for (int i = 1; i &lt;= 30; i++) table.AddRow("Item " + i, "10.00");
    /// // The last item is on the same page as the total.
    /// table.Rows[^1].KeepWithNext = true;
    /// table.AddRow("Total", "300.00");
    /// doc.Save("item-total.pdf");
    /// </code>
    /// </example>
    public bool KeepWithNext { get; set; }

    /// <summary>
    /// What the table has come to with this row, such as the balance after a payment, for the <see cref="Table.AddCarriedForwardRow"/> of
    /// a page that ends beneath it and the <see cref="Table.AddBroughtForwardRow"/> of the next. Empty from the start.
    /// <para>
    /// The program adds up and writes the numbers; they are shown as they are. <see cref="Paragraph.AddCarriedValue"/> shows one by its index: a table with
    /// a debit and a credit column has two. A row without values, such as the name of a group, leaves what the rows above came to. In a table without those two rows the values do nothing.
    /// </para>
    /// </summary>
    public Collection<string> CarriedValues => CarriedList ?? Interlocked.CompareExchange(ref CarriedList, new(), null) ?? CarriedList;
    /// <summary>The same, or null where nobody has asked for them.</summary>
    internal Collection<string>? CarriedList;

    /// <summary>The exact height when one is set that can be used.</summary>
    internal double? ExactHeight => Height is { } height && height > 0 && double.IsFinite(height) ? height : null;

    /// <summary>The cell at an index, counted from 0. Empty cells are added up to it where the row has fewer.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The index is below 0, or 1,000 or more: a table has at most 1,000 columns, so a row has at most 1,000 cells.
    /// </exception>
    public TableCell this[int index]
    {
        get
        {
            if (index < 0 || index >= Table.MostColumns)
                throw new ArgumentOutOfRangeException(nameof(index), index, "A row has its cells at the indexes 0 to 999: a table has at most 1,000 columns.");
            while (CellList.Count <= index) CellList.Add(new TableCell { Row = this });
            return CellList[index];
        }
    }

    /// <summary>Adds a cell with a paragraph of text, or an empty one, that covers a number of columns and of rows.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="columnSpan"/> is below 1 or above 1,000, the most columns a table has; or
    /// <paramref name="rowSpan"/> is below 1.
    /// </exception>
    public TableCell AddCell(string text = "", int columnSpan = 1, int rowSpan = 1)
    {
        Table.CheckColumnSpan(columnSpan, nameof(columnSpan));
        Table.CheckRowSpan(rowSpan, nameof(rowSpan));
        ArgumentNullException.ThrowIfNull(text);
        var c = new TableCell { ColumnSpan = columnSpan, RowSpan = rowSpan, Row = this };
        if (text.Length > 0) c.AddParagraph(text).SpaceAfter = 0;
        CellList.Add(c);
        return c;
    }
}

/// <summary>
/// A table. It has at most 1,000 columns: as many as <see cref="Columns"/> holds, or as the cells of its widest row
/// cover together where that is more.
/// </summary>
/// <remarks>
/// A table with more columns makes <see cref="Document.Render"/>, the Save methods and <see cref="Document.ToRtf"/>
/// throw <see cref="InvalidOperationException"/>. A cell that covers more than 1,000 columns is refused where it is made.
/// </remarks>
public class Table : Block
{
    /// <summary>Makes an empty table, as <see cref="BlockContainer.AddTable"/> does.</summary>
    /// <exception cref="NotSupportedException">It is called by a class of a program that derives from this one.</exception>
    public Table()
    {
        // It can be allowed later, and could not be taken back.
        if (GetType() != typeof(Table))
            throw new NotSupportedException($"The class {GetType().Name} derives from Table, which is not supported. Make a table with AddTable(), or AddTable<T>(culture) for rows from objects, and put what you add in a method that is given the table.");
    }

    /// <summary>For <see cref="Table{T}"/>.</summary>
    private protected Table(bool ofObjects) { }

    /// <summary>
    /// Whether the table runs from right to left: the first column is at the right, and text starts at the right of its cell where nothing sets an alignment. Null, the default: as the
    /// document runs, by its <see cref="Document.Language"/> or <see cref="Document.RightToLeft"/>. False keeps the columns of such a document in the order from the left.
    /// </summary>
    public bool? RightToLeft { get; set; }

    /// <summary>The most columns a table has.</summary>
    internal const int MostColumns = 1000;

    /// <summary>The boxes that the table stands for (<see cref="SideBySide.AsTable"/>), and what a warning about it names as its source.</summary>
    internal SideBySide? Boxes;
    internal object Reported => (object?)Boxes ?? this;

    internal static int CheckColumnSpan(int span, string name) => span is >= 1 and <= MostColumns ? span
        : throw new ArgumentOutOfRangeException(name, span, "A cell covers 1 to 1,000 columns: a table has at most 1,000.");

    internal static int CheckRowSpan(int span, string name) => span >= 1 ? span
        : throw new ArgumentOutOfRangeException(name, span, "A cell covers 1 row or more.");

    /// <summary>
    /// The columns the table is laid out with: those of <see cref="Columns"/>, or those the cells of its widest row
    /// cover where that is more. Counting takes a step for each cell, whatever the number of its span.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// They are more than <see cref="MostColumns"/>; or a row has a cell that is not empty and for which no column
    /// is left.
    /// </exception>
    internal int ColumnCount()
    {
        if (ColumnList.Count > MostColumns)
            throw new InvalidOperationException(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"A table has {ColumnList.Count:N0} columns, and a table has at most 1,000."));
        int most = ColumnList.Count;
        for (int r = 0; r < RowList.Count; r++) Cover(RowList[r], r);
        if (CarriedForwardRow != null) Cover(CarriedForwardRow, -1);
        if (BroughtForwardRow != null) Cover(BroughtForwardRow, -2);
        CheckEveryCellHasAColumn(most);
        return most;

        void Cover(TableRow row, int r)
        {
            long covered = 0;
            foreach (var cell in row.CellList) covered += cell.ColumnSpan;
            if (covered > MostColumns)
                throw new InvalidOperationException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"The cells of {(r == -1 ? "the carried forward row" : r == -2 ? "the brought forward row" : $"row {r + 1}")} of a table cover {covered:N0} columns together, and a table has at most 1,000. Give the cells smaller spans, or split the table."));
            most = Math.Max(most, (int)covered);
        }
    }

    /// <summary>
    /// Places the cells on the grid as the layout does, and refuses a row that has a cell where no column is left
    /// for it: a cell from a row above covers some of its columns, and the row has more cells than the columns left.
    /// Such a cell would be dropped. A cell that shows nothing, with no shading, borders or span of its own and
    /// no block but paragraphs without text or borders, is left out as before.
    /// </summary>
    /// <exception cref="InvalidOperationException">A cell that is not empty has no column.</exception>
    private void CheckEveryCellHasAColumn(int columnCount)
    {
        if (columnCount == 0) return;
        int headerRows = Math.Clamp(HeaderRowCount, 0, RowList.Count);
        // For each column: the rows a span from above still covers beneath this one, and the cell it began at.
        var covered = new int[columnCount];
        var coveredBy = new (int Row, int Cell, int Span)[columnCount];
        var coveredNow = new int[columnCount];
        for (int r = 0; r < RowList.Count; r++)
        {
            Array.Copy(covered, coveredNow, columnCount);
            for (int k = 0; k < columnCount; k++) if (covered[k] > 0) covered[k]--;
            var cells = RowList[r].CellList;
            int col = 0;
            for (int c = 0; c < cells.Count; c++)
            {
                while (col < columnCount && coveredNow[col] > 0) col++;
                if (col >= columnCount)
                {
                    int first = c;
                    while (c < cells.Count && IsEmpty(cells[c])) c++;
                    if (c == cells.Count) break;
                    throw new InvalidOperationException(NoColumnMessage(r, first, c, columnCount, coveredNow, coveredBy));
                }
                var cell = cells[c];
                int span = 1;
                while (col + span < columnCount && span < cell.ColumnSpan && coveredNow[col + span] == 0) span++;
                int rowSpan = Math.Clamp(cell.RowSpan, 1, (r < headerRows ? headerRows : RowList.Count) - r);
                if (rowSpan > 1)
                    for (int k = col; k < col + span; k++) { covered[k] = rowSpan - 1; coveredBy[k] = (r, c, cell.RowSpan); }
                col += span;
            }
        }
    }

    /// <summary>
    /// A cell that shows nothing: no shading, border or span of its own, and no block but paragraphs without text
    /// and without borders.
    /// </summary>
    private static bool IsEmpty(TableCell cell) =>
        cell.Background is null && cell.Borders is null && cell.ColumnSpan == 1 && cell.RowSpan == 1
        && cell.BlockList.All(b => b is Paragraph { Borders: null } p && p.Inlines.All(i => i.Kind == InlineKind.Text && i.Text.Length == 0));

    private string NoColumnMessage(int row, int fitting, int cell, int columnCount, int[] coveredNow, (int Row, int Cell, int Span)[] coveredBy)
    {
        // Each cell above that covers columns of this row, with the first and last of the columns it covers. The
        // first three are named, so that the message stays short however wide the table is.
        const int named = 3;
        var spans = new List<((int Row, int Cell, int Span) By, int First, int Last)>();
        for (int k = 0; k < columnCount; k++)
        {
            if (coveredNow[k] == 0) continue;
            if (spans.Count > 0 && spans[^1].By == coveredBy[k] && spans[^1].Last == k) spans[^1] = (coveredBy[k], spans[^1].First, k + 1);
            else spans.Add((coveredBy[k], k + 1, k + 1));
        }
        string covering = string.Join("; ", spans.Take(named).Select(s =>
            $"{(s.First == s.Last ? $"column {s.First}" : s.Last == s.First + 1 ? $"columns {s.First}, {s.Last}" : $"columns {s.First} to {s.Last}")} by cell {s.By.Cell + 1} of row {s.By.Row + 1}, which spans {s.By.Span} rows"));
        if (spans.Count > named) covering += $"; and {spans.Count - named} more {(spans.Count - named == 1 ? "cell" : "cells")} cover other columns";
        string text = FirstText();
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"Cell {cell + 1} of row {row + 1} (header rows counted) of the table {(text.Length == 0 ? "without text" : $"that begins \"{text}\"")} has no column left: " +
            $"the table has {columnCount} {(columnCount == 1 ? "column" : "columns")}, and a cell from above covers {covering}. " +
            $"Give that row {(fitting == 0 ? "no cells" : fitting == 1 ? "1 cell" : $"{fitting} cells")}, or the table more columns.");
    }

    /// <summary>How the text of the table begins, for a message: about 30 characters of its first paragraph with text.</summary>
    internal string FirstText()
    {
        const int length = 30;
        foreach (var row in RowList)
            foreach (var cell in row.CellList)
                foreach (var block in cell.BlockList)
                {
                    if (block is not Paragraph p) continue;
                    string text = string.Join(' ', p.PlainText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    if (text.Length == 0) continue;
                    if (text.Length <= length) return text;
                    int cut = char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;
                    return text[..cut].TrimEnd() + "...";
                }
        return "";
    }

    /// <summary>
    /// The columns from left to right. A table needs none: where a row has more cells than there are columns, the
    /// table is laid out with further columns, which share the width that is left. They are not added to this list.
    /// </summary>
    public Collection<TableColumn> Columns => _columns ?? Interlocked.CompareExchange(ref _columns, new(ColumnList), null) ?? _columns;
    private Collection<TableColumn>? _columns;
    internal readonly List<TableColumn> ColumnList = new();
    /// <summary>
    /// The rows from top to bottom, header rows first. Add one with <see cref="AddRow"/> or
    /// <see cref="AddHeaderRow"/>; in a row put into this list directly, a paragraph is laid out the same but reads
    /// as if the document had no styles of its own.
    /// </summary>
    public Collection<TableRow> Rows => _rows ?? Interlocked.CompareExchange(ref _rows, new(RowList), null) ?? _rows;
    private Collection<TableRow>? _rows;
    internal readonly List<TableRow> RowList = new();
    /// <summary>Number of leading rows repeated at the top of every page the table continues on. More than the table has makes all its rows header rows.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The number is below 0.</exception>
    public int HeaderRowCount
    {
        get => _headerRowCount;
        set => _headerRowCount = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "A table has 0 header rows or more.");
    }
    private int _headerRowCount;
    /// <summary>
    /// Space between the edges of each cell and its content, on all four sides, in points. The default is 4. At the
    /// left and the right it is smaller in a cell that is too narrow for it, so that the content starts inside the cell.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double CellPadding { get => _cellPadding; set => _cellPadding = GivenNumber.Size(value, "The padding of the cells of a table", nameof(value)); }
    private double _cellPadding = 4;
    /// <summary>Grid line pen, or null for no borders.</summary>
    public PdfPen? Border { get; set; } = new(PdfColor.Gray, 0.5);
    /// <summary>
    /// The pen for a line beneath each row that is not a header row, the last one too, or null, the default, for none.
    /// It takes the place of <see cref="Border"/> there and leaves its other lines: for lines beneath the rows alone,
    /// set <see cref="Border"/> to null as well. A cell with <see cref="TableCell.Borders"/> of its own has only those:
    /// with <see cref="Borders.None"/> it has no line beneath it. A row that is divided between pages has the line
    /// beneath each of its parts. With both pens, a page that the table goes on to starts as the first one does: the edge
    /// beneath the repeated header rows, or at the top where there are none, is <see cref="Border"/>.
    /// </summary>
    public PdfPen? RowBorder { get; set; }

    /// <summary>
    /// The borders of the cells without borders of their own: in a header row, in the first row beneath those, and in the
    /// rows after it. The top of the last is the line beneath the row above, which would otherwise be drawn over.
    /// </summary>
    internal Borders?[] DefaultBorders()
    {
        var grid = Border is null ? null : Borders.All(Border);
        if (RowBorder is null) return [grid, grid, grid];
        Borders Beneath(PdfPen? top) => new() { Left = Border, Top = top, Right = Border, Bottom = RowBorder };
        return [grid, Beneath(Border), Beneath(Border is null ? null : RowBorder)];
    }

    /// <summary>Which of <see cref="DefaultBorders"/> a row has.</summary>
    internal static int BordersOf(int row, int headerRows) => Math.Clamp(row - headerRows + 1, 0, 2);
    /// <summary>Formatting for all text in the table. The style of a row or a cell wins over it.</summary>
    public TextStyle TextStyle { get => _style; set => _style = value ?? throw TextStyle.Missing(nameof(TextStyle)); }
    private TextStyle _style = new();
    /// <summary>
    /// Space above the table in points, 4 unless it is set. It is left out at the top of a page, and where the table is
    /// the first thing in a table cell or a text frame.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceBefore { get => _spaceBefore; set => _spaceBefore = GivenNumber.Space(value, "The space above a table", nameof(value)); }
    private double _spaceBefore = 4;
    /// <summary>Space beneath the table in points, 10 unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double SpaceAfter { get => _spaceAfter; set => _spaceAfter = GivenNumber.Space(value, "The space beneath a table", nameof(value)); }
    private double _spaceAfter = 10;
    /// <summary>
    /// When false (the default) a row moves to the next page as a whole; a row taller than a page starts where it
    /// is and continues on the next pages. When true a row may continue on the next page wherever it runs out of
    /// room. Either way a row is divided only where its content may be: two lines of a paragraph stay together at
    /// each end. A row with an exact height (<see cref="TableRow.Height"/>) is never divided, whatever this is.
    /// </summary>
    public bool AllowRowsToSplit { get; set; }

    /// <summary>
    /// Adds a column at the right, or at the left in a table from right to left, and returns it. Columns that are too wide for the page together are all made
    /// narrower in proportion.
    /// </summary>
    /// <param name="width">The width in points, or null to share what the other columns leave, by
    /// <see cref="TableColumn.Weight"/>.</param>
    /// <param name="alignment">How text in the column is aligned. Left is where lines begin, so in a table from right to left it is the right; to have the column at the left there, set <see cref="TableColumn.Alignment"/> of what is returned.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0, above 2,147,483,647 or not a number, or
    /// <paramref name="alignment"/> is not one of <see cref="TextAlignment"/>.</exception>
    public TableColumn AddColumn(double? width = null, TextAlignment alignment = TextAlignment.Left)
    {
        var c = new TableColumn { Width = TableColumn.CheckWidth(width, nameof(width)) };
        // Left is what a column has where nothing is given, so it says nothing here.
        if (TableColumn.CheckAlignment(alignment, nameof(alignment)) != TextAlignment.Left) c.Alignment = alignment;
        ColumnList.Add(c);
        return c;
    }

    /// <summary>
    /// Adds a row at the bottom with one cell for each text and returns it. Without texts the row is empty, to be
    /// filled with <see cref="TableRow.AddCell"/>.
    /// </summary>
    public TableRow AddRow(params string[] cells)
    {
        CheckTexts(cells);
        var r = new TableRow { Table = this };
        foreach (var text in cells) r.AddCell(text);
        RowList.Add(r);
        return r;
    }

    private static void CheckTexts(string[] cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        for (int i = 0; i < cells.Length; i++)
            if (cells[i] is null)
                throw new ArgumentNullException(nameof(cells), string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{nameof(cells)}[{i}] is null. Give an empty string for an empty cell."));
    }

    /// <summary>
    /// Adds a row at the bottom with one cell across the table, such as the name of a group or "No entries", and returns
    /// it. The cell covers the columns that were added before; in a table without any, as many as the cells of its first
    /// row. The text stands at the left, whatever the alignment of the first column is.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public TableRow AddSpanningRow(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int columns = ColumnList.Count > 0 || RowList.Count == 0 ? ColumnList.Count : RowList[0].CellList.Sum(cell => cell.ColumnSpan);
        var r = new TableRow { Table = this };
        r.AddCell(text, columnSpan: Math.Clamp(columns, 1, MostColumns)).StartsLine();
        RowList.Add(r);
        return r;
    }

    /// <summary>
    /// Adds a bold, shaded row that repeats on every page. Set its <see cref="TableRow.Background"/> to null for no shading.
    /// </summary>
    public TableRow AddHeaderRow(params string[] cells)
    {
        CheckTexts(cells);
        var r = new TableRow { Background = PdfColor.FromGray(0.92), Table = this };
        r.TextStyle.Bold = true;
        foreach (var text in cells) r.AddCell(text);
        RowList.Insert(HeaderRowCount++, r);
        return r;
    }

    /// <summary>The rows of <see cref="AddCarriedForwardRow"/> and <see cref="AddBroughtForwardRow"/>, or null.</summary>
    internal TableRow? CarriedForwardRow, BroughtForwardRow;

    /// <summary>
    /// Adds the row that ends each page the table goes on from, such as "Carried forward" with the balance so far, and returns it. It is not
    /// on the page the table ends on. <see cref="Paragraph.AddCarriedValue"/> in one of its cells shows the value of the last row
    /// above it, which the program puts into <see cref="TableRow.CarriedValues"/> of each row.
    /// </summary>
    /// <param name="cells">A text for each cell; without texts the row is empty, to be filled with <see cref="TableRow.AddCell"/>.</param>
    /// <remarks>
    /// <para>
    /// It is a row like any other, with a look and a height of its own, but it is not in <see cref="Rows"/>, and its <see cref="TableRow.KeepWithNext"/>
    /// and <see cref="TableRow.CarriedValues"/> do nothing. A row of the table that is divided between two pages counts on the page it starts on.
    /// Where a page is so low, or a row so tall and in one piece, that there is no room for this row or the brought
    /// forward row, both are left out between those two pages, and <see cref="Document.Warnings"/> has a <see cref="LayoutWarningKind.ContentClipped"/> warning.
    /// </para>
    /// <para>
    /// In a tagged document it is no part of the table for a screen reader, as a repeated header row is not. RTF output does not have it. A
    /// table with this row has to be in the text of a section, and the row can have no footnote and no cell that spans rows: <see cref="Document.Render"/>, the
    /// Save methods and <see cref="Document.ToRtf"/> throw <see cref="InvalidOperationException"/> otherwise.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="cells"/> or one of the texts is null.</exception>
    /// <exception cref="InvalidOperationException">The table has such a row already.</exception>
    /// <example>
    /// <code>
    /// // using System.Globalization; using NuxPdf.Layout;
    /// var doc = new Document();
    /// var table = doc.AddSection().AddTable();
    /// table.AddHeaderRow("Payment", "Amount", "Balance");
    /// table.AddCarriedForwardRow("Carried forward", "").AddCell().AddParagraph().AddCarriedValue();
    /// table.AddBroughtForwardRow("Brought forward", "").AddCell().AddParagraph().AddCarriedValue();
    /// decimal balance = 0;
    /// for (int i = 1; i &lt;= 50; i++)
    /// {
    ///     balance += 12.5m;
    ///     string shown = balance.ToString("N2", CultureInfo.InvariantCulture);
    ///     table.AddRow("Payment " + i, "12.50", shown).CarriedValues.Add(shown);
    /// }
    /// doc.Save("payments.pdf");
    /// </code>
    /// </example>
    public TableRow AddCarriedForwardRow(params string[] cells) => AddOnce(ref CarriedForwardRow, "carried", cells);

    /// <summary>
    /// Adds the row that starts each page the table goes on to, beneath the header rows, such as "Brought forward" with the balance so far, and returns it. It
    /// is not on the page the table starts on. It shows the same values as the row of <see cref="AddCarriedForwardRow"/> on the page before, and all that is said there holds for it.
    /// </summary>
    /// <param name="cells">A text for each cell; without texts the row is empty, to be filled with <see cref="TableRow.AddCell"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="cells"/> or one of the texts is null.</exception>
    /// <exception cref="InvalidOperationException">The table has such a row already.</exception>
    public TableRow AddBroughtForwardRow(params string[] cells) => AddOnce(ref BroughtForwardRow, "brought", cells);

    private TableRow AddOnce(ref TableRow? place, string what, string[] cells)
    {
        CheckTexts(cells);
        if (place != null) throw new InvalidOperationException($"The table has a {what} forward row already, and it can have one. Change the row that the first call returned.");
        var r = new TableRow { Table = this };
        foreach (var text in cells) r.AddCell(text);
        return place = r;
    }
}

/// <summary>
/// A part of a document that starts on a new page and has its own header, footer and, if it needs one, page setup.
/// <see cref="Document.AddSection"/> makes one; its Add methods fill it.
/// </summary>
/// <example>
/// <code>
/// // using NuxPdf.Layout;
/// var doc = new Document();
/// var section = doc.AddSection();
/// section.Header.AddParagraph("Annual report");
/// section.Footer.AddParagraph("Page ").AddPageNumber().AddText(" of ").AddPageCount();
/// section.AddParagraph("The text of the report.");
/// doc.Save("numbered.pdf");
/// </code>
/// </example>
public sealed class Section : BlockContainer
{
    /// <summary>
    /// Returns text that runs through columns beside each other, as in a newspaper, to be filled as a section is. What is added to the section after it has
    /// the full width again.
    /// </summary>
    /// <param name="count">How many columns, from 1 to 20. Two suit a letter, three only small print.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is less than 1 or more than 20.</exception>
    public TextColumns AddColumns(int count) => count is >= 1 and <= TextColumns.Most ? Add(new ColumnsBlock(count)).Content
        : throw new ArgumentOutOfRangeException(nameof(count), count, $"The text of a section can have from 1 to {TextColumns.Most} columns.");

    /// <summary>
    /// Page settings for this section. A section that never reads or sets them follows the document's
    /// (<see cref="Document.PageSetup"/>), also when those are changed later. The first read gives the section a
    /// copy of the document's settings of that moment, which is its own from then on: so
    /// <c>section.PageSetup.Landscape = true</c> turns the pages of this section alone. It is never null when it is
    /// read. Setting null makes the section follow the document again.
    /// </summary>
    /// <remarks>
    /// A section that was put into the list <see cref="Document.Sections"/> directly, and not made with
    /// <see cref="Document.AddSection"/>, does not know its document: its first read gives it a new
    /// <see cref="Layout.PageSetup"/>, with margins of 72 points and the paper that goes by the language of the document. Until then it follows the document as well.
    /// </remarks>
    [AllowNull]
    public PageSetup PageSetup
    {
        get
        {
            if (Volatile.Read(ref _pageSetup) is { } own) return own.Of(Spoken);
            // Threads that read it at the same time get one copy, so that none changes a copy the section does not have.
            var copy = (Document?.PageSetup?.Clone() ?? new PageSetup()).Of(Spoken);
            return Interlocked.CompareExchange(ref _pageSetup, copy, null) ?? copy;
        }
        set
        {
            Volatile.Write(ref _pageSetup, value?.Of(Spoken));
        }
    }
    private PageSetup? _pageSetup;
    /// <summary>The language of the document whose list of sections it was last put into, also directly. Null before.</summary>
    internal SpokenLanguage? Spoken;

    /// <summary>
    /// The number of the first page of the section, 1 or more, or null, as it is unless it is set: then the section counts
    /// on from the one before it. With 1 in the first section of each letter, every letter in a file has its own
    /// "Page 1 of 2": <see cref="Paragraph.AddPageCount"/> gives the last number before the next section that sets
    /// this or <see cref="PageNumberFormat"/>, which starts the numbers again too. A table of contents and <see cref="Paragraph.AddPageReference"/> give the number that is on the page they
    /// lead to, and a viewer shows these numbers too (page labels).
    /// <see cref="LayoutWarning.PageNumber"/> goes on counting through the whole file.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1 or more than 1,000,000,000.</exception>
    public int? FirstPageNumber
    {
        get => _firstPageNumber;
        set
        {
            if (value is < 1 or > 1_000_000_000) throw new ArgumentOutOfRangeException(nameof(value), value, "The first page number of a section is from 1 to 1,000,000,000, or null to count on from the section before it.");
            _firstPageNumber = value;
        }
    }
    private int? _firstPageNumber;

    /// <summary>
    /// How the page numbers of the section are written, given as the number 1 of that kind: <c>"i"</c> for i, ii, iii, <c>"I"</c> for I, II, III,
    /// <c>"a"</c> or <c>"A"</c> for letters, and <c>"1"</c>. What stands before it stands before every number: <c>"A-1"</c> gives A-1, A-2, A-3.
    /// The numbers start again at 1 in a section that sets this, or at its <see cref="FirstPageNumber"/>. Null, as it is unless it is
    /// set, goes on as the section before it, and with a <see cref="FirstPageNumber"/> it is 1, 2, 3.
    /// </summary>
    /// <exception cref="ArgumentException">The value does not end with 1, i, I, a or A, or has a space, a character that shows nothing, a letter right before a letter, or a digit before the 1.</exception>
    public string? PageNumberFormat
    {
        get => _pageNumberFormat;
        set
        {
            NumberFormat = value is null ? null : Layout.PageNumberFormat.Read(value)
                ?? throw new ArgumentException($"\"{value}\" is no format of page numbers. Give the first number as it is written: \"1\", \"i\", \"I\", \"a\" or \"A\", with what stands before every number in front of it, as in \"A-1\", and no spaces.", nameof(value));
            _pageNumberFormat = value;
        }
    }
    private string? _pageNumberFormat;
    internal PageNumberFormat? NumberFormat;

    /// <summary>The number the section starts with, where its numbers start again; else null.</summary>
    internal int? StartsAt => _firstPageNumber ?? (NumberFormat is null ? null : 1);

    /// <summary>The section's own page settings, or null while it follows those of the document. The layout reads this, which copies nothing.</summary>
    internal PageSetup? OwnPageSetup => Volatile.Read(ref _pageSetup);

    /// <summary>
    /// What is shown at the top of every page of the section that has no header of its own (<see cref="FirstPageHeader"/>, <see cref="EvenPageHeader"/>, <see cref="LastPageHeader"/>), starting <see cref="PageSetup.HeaderDistance"/> from
    /// the edge of the paper. The text begins lower on the page when the header reaches past the top margin.
    /// Where that would leave it less than a line, it gets a third of the height between the margins and is drawn
    /// over what is too tall: <see cref="Document.Warnings"/> says so.
    /// </summary>
    public BlockContainer Header { get; }
    /// <summary>
    /// What is shown at the bottom of every page of the section that has no footer of its own (<see cref="FirstPageFooter"/>, <see cref="EvenPageFooter"/>, <see cref="LastPageFooter"/>), ending <see cref="PageSetup.FooterDistance"/> from
    /// the edge of the paper. The text ends higher on the page when the footer reaches past the bottom margin.
    /// Where that would leave it less than a line, it gets a third of the height between the margins and is drawn
    /// over what is too tall: <see cref="Document.Warnings"/> says so.
    /// </summary>
    public BlockContainer Footer { get; }

    /// <summary>
    /// The header of the first page of the section, in place of <see cref="Header"/>: a letterhead. While nothing is added to it that page has the
    /// same header as the others. For a first page without a header add an empty paragraph. In a tagged document it is read before the text.
    /// </summary>
    public BlockContainer FirstPageHeader { get; }
    /// <summary>The footer of the first page of the section, in place of <see cref="Footer"/>. While nothing is added to it that page has the same as the others.</summary>
    public BlockContainer FirstPageFooter { get; }
    /// <summary>The header of the pages with an even number, in place of <see cref="Header"/>, for paper that is printed on both sides. While nothing is added to it they have the same as the others.</summary>
    public BlockContainer EvenPageHeader { get; }
    /// <summary>The footer of the pages with an even number, in place of <see cref="Footer"/>. While nothing is added to it they have the same as the others.</summary>
    public BlockContainer EvenPageFooter { get; }
    /// <summary>The header of the last page of the section, in place of <see cref="Header"/>. While nothing is added to it that page has the same as the others.</summary>
    public BlockContainer LastPageHeader { get; }
    /// <summary>
    /// The footer of the last page of the section, in place of <see cref="Footer"/>: terms, or a signature. While nothing is added to it that page has the
    /// same as the others. The last page is the one the text ends on. Where the text there leaves no room for this footer, the end of the text goes
    /// on to one more page, which is the last then. In a tagged document it is read after the text.
    /// </summary>
    public BlockContainer LastPageFooter { get; }

    /// <summary>Whether any page has a header or a footer of its own, and whether the last one has.</summary>
    internal bool HasOwnPages => HasOwnLast || FirstPageHeader.BlockList.Count + FirstPageFooter.BlockList.Count + EvenPageHeader.BlockList.Count + EvenPageFooter.BlockList.Count > 0;
    internal bool HasOwnLast => LastPageHeader.BlockList.Count + LastPageFooter.BlockList.Count > 0;

    /// <summary>The header of a page. On one that is first and last at once that of the first page counts, and of the footers that of the last.</summary>
    internal BlockContainer HeaderOn(bool first, bool last, bool even) =>
        first && FirstPageHeader.BlockList.Count > 0 ? FirstPageHeader : last && LastPageHeader.BlockList.Count > 0 ? LastPageHeader : even && EvenPageHeader.BlockList.Count > 0 ? EvenPageHeader : Header;
    internal BlockContainer FooterOn(bool first, bool last, bool even) =>
        last && LastPageFooter.BlockList.Count > 0 ? LastPageFooter : first && FirstPageFooter.BlockList.Count > 0 ? FirstPageFooter : even && EvenPageFooter.BlockList.Count > 0 ? EvenPageFooter : Footer;
    /// <summary>Which pages a header or a footer is for, in a warning; nothing for the ordinary ones.</summary>
    internal string PagesOf(BlockContainer part) =>
        part == FirstPageHeader || part == FirstPageFooter ? "the first page of " : part == EvenPageHeader || part == EvenPageFooter ? "the even pages of " : part == LastPageHeader || part == LastPageFooter ? "the last page of " : "";
    /// <summary>The headers and the footers that are not the ordinary ones.</summary>
    internal IEnumerable<BlockContainer> OwnHeaders => [FirstPageHeader, EvenPageHeader, LastPageHeader];
    internal IEnumerable<BlockContainer> OwnFooters => [FirstPageFooter, EvenPageFooter, LastPageFooter];

    /// <summary>The document the section was made by, or null for a section that was put into a list of sections directly.</summary>
    internal Document? Document;

    /// <summary>
    /// Makes a section that belongs to no document yet. Use <see cref="Document.AddSection"/>, which also makes the
    /// properties of its paragraphs read what the styles of the document say.
    /// </summary>
    public Section()
    {
        Header = new BlockContainer { PartOf = this };
        Footer = new BlockContainer { PartOf = this };
        FirstPageHeader = new BlockContainer { PartOf = this };
        FirstPageFooter = new BlockContainer { PartOf = this };
        EvenPageHeader = new BlockContainer { PartOf = this };
        EvenPageFooter = new BlockContainer { PartOf = this };
        LastPageHeader = new BlockContainer { PartOf = this };
        LastPageFooter = new BlockContainer { PartOf = this };
    }
}

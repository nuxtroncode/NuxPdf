using System.Collections;
using System.Collections.ObjectModel;

namespace NuxPdf.Layout;

/// <summary>
/// Formatting that paragraphs of one document share under a name: how their text looks (font, size, colour,
/// bold, italic, underline), how the paragraph is set (alignment, spacing, indents, borders, tab stops, and
/// what it does at the end of a page), and whether its paragraphs are headings.
/// </summary>
/// <remarks>
/// <para>
/// A style is made by its document and belongs to it: <c>var label = document.Styles.Add("Label");</c>. A
/// paragraph uses it as an object or by its name: <c>section.AddParagraph("Name", label)</c>,
/// <c>section.AddParagraph("Name", "Label")</c>, <see cref="Paragraph.ParagraphStyle"/> or
/// <see cref="Paragraph.Style"/>. Every document has the styles <see cref="ParagraphStyleCollection.Normal"/>
/// and <see cref="ParagraphStyleCollection.Heading1"/> to <see cref="ParagraphStyleCollection.Heading6"/> from
/// the start.
/// </para>
/// <para>
/// Every value is optional. One that is not set is taken from the style this one is <see cref="BasedOn"/>,
/// then from the style that one is based on, and in the end from the document's base style,
/// <see cref="ParagraphStyleCollection.Normal"/>. What no style sets is what a paragraph has without a style:
/// left-aligned, 6 points of space after it, widow control on, and the document's font, size and colour.
/// </para>
/// <para>
/// What is set on a paragraph itself wins over its style, value by value, and the <see cref="TextStyle"/> of a
/// run of text inside the paragraph wins over both. What a table, a row, a cell or a text frame sets for its
/// paragraphs (their <c>TextStyle</c>, and the alignment of a cell or a column) comes after the style a paragraph
/// was given and before the base style: paragraph, its style and the styles that one is based on, the table
/// cell or frame, <see cref="ParagraphStyleCollection.Normal"/>, the default.
/// </para>
/// <para>
/// Styles are read when the document is laid out, by <see cref="Document.Render"/>, the Save methods and
/// <see cref="Document.ToRtf"/>. A style that is changed after paragraphs that use it were added therefore
/// applies to all of them.
/// </para>
/// </remarks>
public sealed class ParagraphStyle
{
    private ParagraphStyle? _basedOn;
    private int? _outlineLevel;
    // How many styles name this one as the style they are based on.
    private int _derived;
    private PdfFontFamily? _font;
    private double? _size, _spaceBefore, _spaceAfter, _lineSpacing, _lineHeight, _leftIndent, _rightIndent, _firstLineIndent, _padding;
    private PdfColor? _color;
    private double? _letterSpacing;
    private int? _maxLines;
    private PdfColor? _highlight;
    private string? _language;
    private bool? _hyphenate, _strikethrough, _bold, _italic, _underline, _keepWithNext, _pageBreakBefore, _widowControl;
    private TextAlignment? _alignment;
    private Borders? _borders;
    private readonly List<TabStop> _tabStops = new();
    private Collection<TabStop>? _tabStopsShown;

    internal ParagraphStyle(ParagraphStyleCollection owner, string name, bool isBase, int index)
    {
        Owner = owner;
        Name = name;
        IsBase = isBase;
        Index = index;
    }

    /// <summary>The collection, and with it the document, that the style belongs to.</summary>
    internal ParagraphStyleCollection Owner { get; }

    /// <summary>Whether this is the base style of its document, where every chain of styles ends.</summary>
    internal bool IsBase { get; }

    /// <summary>The place of the style in its collection: 0 for the base style, 1 to 6 for the heading styles, then the document's own.</summary>
    internal int Index { get; }

    /// <summary>The style that this one takes its unset values from, or null for the base style, which has none.</summary>
    internal ParagraphStyle? Parent => _basedOn ?? (IsBase ? null : Owner.Normal);

    /// <summary>Set by <see cref="ClearTabStops"/>: the tab stops of the style it is based on are not taken.</summary>
    internal bool TabStopsCleared { get; private set; }

    /// <summary>
    /// The name the style was added under. Names are compared without regard to upper and lower case.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The style that this one takes every value from that it does not set itself. A style that was given none
    /// is based on the document's base style, <see cref="ParagraphStyleCollection.Normal"/>, and so is one that
    /// is set to null. The base style itself is based on nothing and reads null.
    /// </summary>
    /// <remarks>
    /// A chain of styles, each based on the next, can be 100 styles long, the base style not counted.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// The style given belongs to another document; or it is based on this style itself, directly or through
    /// other styles; or the chain would be longer than 100 styles. The message names the styles.
    /// </exception>
    /// <exception cref="InvalidOperationException">This is the base style of the document, which cannot be based on another.</exception>
    public ParagraphStyle? BasedOn
    {
        get => Parent;
        set
        {
            Owner.RefuseChangeIfFixed();
            if (value is null) { Rebase(null); return; }
            if (IsBase)
                throw new InvalidOperationException(
                    $"\"{Name}\" is the base style of its document: every other style is based on it in the end, so it cannot be based on \"{value.Name}\". " +
                    "Set the values on the base style itself.");
            if (!ReferenceEquals(value.Owner, Owner))
                throw new ArgumentException(
                    $"The style \"{Name}\" cannot be based on \"{value.Name}\", because that style belongs to another document. " +
                    $"A style can be based only on a style of its own document: add one there with document.{nameof(Document.Styles)}.{nameof(ParagraphStyleCollection.Add)}(\"{value.Name}\") and base \"{Name}\" on that.", nameof(value));
            if (ReferenceEquals(value, this))
                throw new ArgumentException($"The style \"{Name}\" cannot be based on itself. Base it on another style, or on null for the document's base style.", nameof(value));
            // The styles from the one given towards the base style. No chain is longer than the limit, so the
            // walk is short however many styles the document has.
            var chain = new List<ParagraphStyle>();
            for (var style = value; style is { IsBase: false } && chain.Count <= ParagraphStyleCollection.MaxChainLength; style = style.Parent)
            {
                chain.Add(style);
                if (!ReferenceEquals(style, this)) continue;
                throw new ArgumentException(
                    $"The style \"{Name}\" cannot be based on \"{value.Name}\", because {Links(chain)}: each would take its values from the other, without end. " +
                    "Base one of them on another style, or on null for the document's base style.", nameof(value));
            }
            // This style and those that are based on it get as far from the base style as the one given is, and one more.
            int length = chain.Count + 1 + (_derived == 0 ? 0 : Owner.LongestChainTo(this));
            if (length > ParagraphStyleCollection.MaxChainLength) throw new ArgumentException(TooLong(Name, value, length), nameof(value));
            Rebase(value);
        }
    }

    private void Rebase(ParagraphStyle? basedOn)
    {
        if (_basedOn != null) _basedOn._derived--;
        _basedOn = basedOn;
        if (basedOn != null) basedOn._derived++;
    }

    /// <summary>How many styles the chain from this one to the base style has, this one counted and the base style not.</summary>
    internal int ChainLength
    {
        get
        {
            int length = 0;
            for (var style = this; style is { IsBase: false }; style = style.Parent) length++;
            return length;
        }
    }

    /// <summary>What to say about a chain that would be too long.</summary>
    internal static string TooLong(string name, ParagraphStyle basedOn, int length) =>
        $"The style \"{name}\" cannot be based on \"{basedOn.Name}\": that makes a chain of {length} styles, each based on the next, and a chain can be {ParagraphStyleCollection.MaxChainLength} styles long at most. " +
        "Base the style on one that is nearer to the document's base style.";

    /// <summary>
    /// Says which style of a chain is based on which, for a message. A long chain is told by its start and its
    /// end, so that the message stays short.
    /// </summary>
    private static string Links(List<ParagraphStyle> chain)
    {
        const int atStart = 3, atEnd = 2;
        string Link(int i) => $"\"{chain[i].Name}\" is based on \"{chain[i + 1].Name}\"";
        int links = chain.Count - 1;
        if (links <= atStart + atEnd + 1) return string.Join(" and ", Enumerable.Range(0, links).Select(Link));
        return string.Join(", ", Enumerable.Range(0, atStart).Select(Link)) + $", and so on through {links - atStart - atEnd} more styles until " +
            string.Join(" and ", Enumerable.Range(links - atEnd, atEnd).Select(Link));
    }

    /// <summary>The value given, once the style's collection has been found to allow a change.</summary>
    private T Changed<T>(T value)
    {
        Owner.RefuseChangeIfFixed();
        return value;
    }

    // ---- text ----

    /// <summary>The font family of the text. Null (the default) takes it from the style this one is based on.</summary>
    public PdfFontFamily? Font { get => _font; set => _font = Changed(value); }
    /// <summary>The font size in points. Null (the default) takes it from the style this one is based on.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double? FontSize { get => _size; set => _size = GivenNumber.Size(Changed(value), "The size of text", nameof(value)); }

    /// <summary>The old name of <see cref="FontSize"/>, with the same value. Version 1.0.0 no longer has it.</summary>
    [Obsolete("Size is now called FontSize, as on Document. Write FontSize: version 1.0.0 no longer has Size.")]
    public double? Size { get => FontSize; set => FontSize = value; }
    /// <summary>The colour of the text. Null (the default) takes it from the style this one is based on.</summary>
    public PdfColor? Color { get => _color; set => _color = Changed(value); }
    /// <summary>Bold text. False takes away the bold of the style this one is based on; null (the default) keeps it.</summary>
    public bool? Bold { get => _bold; set => _bold = Changed(value); }
    /// <summary>Italic text. False takes away the italic of the style this one is based on; null (the default) keeps it.</summary>
    public bool? Italic { get => _italic; set => _italic = Changed(value); }
    /// <summary>Underlined text. False takes away the underline of the style this one is based on; null (the default) keeps it.</summary>
    public bool? Underline { get => _underline; set => _underline = Changed(value); }

    /// <summary>A line through the text. False takes away that of the style this one is based on; null (the default) keeps it.</summary>
    public bool? Strikethrough { get => _strikethrough; set => _strikethrough = Changed(value); }
    /// <summary>The color behind the words, as of a marker pen. Null (the default) takes it from the style this one is based on.</summary>
    public PdfColor? Highlight { get => _highlight; set => _highlight = Changed(value); }
    /// <summary>Space added after each letter, in points; below 0 the letters are closer. Null (the default) takes it from the style this one is based on.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double? LetterSpacing { get => _letterSpacing; set => _letterSpacing = TextStyle.CheckLetterSpacing(Changed(value)); }

    // ---- paragraph ----

    /// <summary>The most lines a paragraph of this style has, 1 or more: see <see cref="Paragraph.MaxLines"/>. Null (the default) takes it from the style this one is based on.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int? MaxLines { get => _maxLines; set => _maxLines = Paragraph.CheckMaxLines(Changed(value)); }

    /// <summary>
    /// How the lines are aligned. A style that a paragraph in a table cell was given decides the alignment
    /// there too, left alignment included; the alignment of the cell or the column is for paragraphs whose
    /// style does not say. On the base style, <see cref="ParagraphStyleCollection.Normal"/>, the alignment is
    /// for paragraphs that nothing else aligns: a cell with an alignment, or a column that is centred or
    /// right-aligned, comes first.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="TextAlignment"/>.</exception>
    public TextAlignment? Alignment { get => _alignment; set => _alignment = Paragraph.CheckAlignment(Changed(value)); }
    /// <summary>Space above the paragraph, in points.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double? SpaceBefore { get => _spaceBefore; set => _spaceBefore = Changed(value) is { } given ? Paragraph.CheckSpaceBefore(given) : null; }
    /// <summary>Space beneath the paragraph, in points. A paragraph without a style has 6.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double? SpaceAfter { get => _spaceAfter; set => _spaceAfter = Changed(value) is { } given ? Paragraph.CheckSpaceAfter(given) : null; }
    /// <summary>Multiplier applied to the font's natural line height, 0 or more.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double? LineSpacing { get => _lineSpacing; set => _lineSpacing = Changed(value) is { } spacing ? Paragraph.CheckLineSpacing(spacing) : null; }
    /// <summary>
    /// Fixed distance in points from one line to the next, which replaces <see cref="LineSpacing"/>. Null takes
    /// it from the style this one is based on; 0 says that there is no fixed distance, whatever that style says.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is larger than 2,147,483,647 or not a number.</exception>
    public double? LineHeight { get => _lineHeight; set => _lineHeight = Paragraph.CheckLineHeight(Changed(value)); }
    /// <summary>Distance in points from the left edge of the text area to the paragraph.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double? LeftIndent { get => _leftIndent; set => _leftIndent = Changed(value) is { } given ? Paragraph.CheckLeftIndent(given) : null; }
    /// <summary>Distance in points from the paragraph to the right edge of the text area.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is infinite or not a number.</exception>
    public double? RightIndent { get => _rightIndent; set => _rightIndent = Changed(value) is { } indent ? Paragraph.CheckRightIndent(indent) : null; }
    /// <summary>How far in points the first line starts right of the left indent; a negative value lets it hang to the left.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is beyond 2,147,483,647 either way, or not a number.</exception>
    public double? FirstLineIndent { get => _firstLineIndent; set => _firstLineIndent = Changed(value) is { } given ? Paragraph.CheckFirstLineIndent(given) : null; }
    /// <summary>Keeps the paragraph on the same page as the block that follows. The heading styles have it on.</summary>
    public bool? KeepWithNext { get => _keepWithNext; set => _keepWithNext = Changed(value); }
    /// <summary>Starts every paragraph of this style on a new page.</summary>
    public bool? PageBreakBefore { get => _pageBreakBefore; set => _pageBreakBefore = Changed(value); }
    /// <summary>Avoids leaving a single line of the paragraph alone at the top or bottom of a page. A paragraph without a style has it on.</summary>
    public bool? WidowControl { get => _widowControl; set => _widowControl = Changed(value); }
    /// <summary>
    /// The border lines, as <see cref="Paragraph.Borders"/> has them. Null takes them from the style this one
    /// is based on; <see cref="Borders.None"/> says that there are no lines, whatever that style says.
    /// </summary>
    public Borders? Borders { get => _borders; set => _borders = Changed(value); }
    /// <summary>Space in points between each border line and the text.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is larger than 2,147,483,647, infinite or not a number.</exception>
    public double? Padding { get => _padding; set => _padding = Changed(value) is { } padding ? Paragraph.CheckPadding(padding) : null; }
    /// <summary>
    /// Tab stops for tab characters in the text. While the list is empty, the stops of the style this one is
    /// based on are used. A list with stops takes the place of those, all of them: the two lists are not
    /// joined. <see cref="ClearTabStops"/> says that the style has no tab stops at all.
    /// </summary>
    public Collection<TabStop> TabStops
    {
        // The list itself can be written, so it is not handed out where nothing may change.
        get
        {
            Owner.RefuseChangeIfFixed();
            return _tabStopsShown ?? Interlocked.CompareExchange(ref _tabStopsShown, new(_tabStops), null) ?? _tabStopsShown;
        }
    }

    /// <summary>The tab stops, for the layout to read.</summary>
    internal IReadOnlyList<TabStop> TabStopsToRead => _tabStops;

    /// <summary>
    /// Says that the style has no tab stops: empties <see cref="TabStops"/> and stops the style taking those
    /// of the style it is based on. Stops added to <see cref="TabStops"/> afterwards are used, and they alone.
    /// </summary>
    /// <remarks>
    /// This is not what <c>TabStops.Clear()</c> does. That only empties the list, and a style with an empty
    /// list that was not cleared with this method has the stops of the style it is based on.
    /// </remarks>
    public void ClearTabStops()
    {
        Owner.RefuseChangeIfFixed();
        _tabStops.Clear();
        TabStopsCleared = true;
    }

    // ---- language ----

    /// <summary>The language of the text, such as "de" or "en-GB": see <see cref="Paragraph.Language"/>. Null (the default) takes it from the style this one is based on.</summary>
    /// <exception cref="ArgumentException">The value is no name of a language.</exception>
    public string? Language { get => _language; set => _language = Paragraph.CheckLanguage(Changed(value)); }
    /// <summary>Whether words are divided at the end of a line: see <see cref="Paragraph.Hyphenate"/>. The heading styles have false; null (the default) takes it from the style this one is based on.</summary>
    public bool? Hyphenate { get => _hyphenate; set => _hyphenate = Changed(value); }

    // ---- structure ----

    /// <summary>
    /// The level of heading that paragraphs in this style are: 1 (the highest) to 6, or 0 for paragraphs that
    /// are not headings. Null (the default) takes it from the style this one is based on. The styles
    /// <see cref="ParagraphStyleCollection.Heading1"/> to <see cref="ParagraphStyleCollection.Heading6"/> have
    /// 1 to 6.
    /// </summary>
    /// <remarks>
    /// A paragraph in a style with a level from 1 to 6 is a heading, however it got the style:
    /// <c>section.AddHeading("Scope", 2)</c> and <c>section.AddParagraph("Scope", "Heading2")</c> make the same
    /// paragraph. It is a bookmark in the viewer, an entry of a contents list and, in a tagged document, a
    /// heading of that level for a screen reader (H1 to H6). So a style based on a heading style makes
    /// headings as well; set 0 on it for a style that has the look of a heading and is none.
    /// <see cref="Paragraph.OutlineLevel"/> and <see cref="Paragraph.StructureType"/> change one paragraph.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The level is not null and not one of 0 to 6.</exception>
    public int? OutlineLevel
    {
        get => _outlineLevel;
        set => _outlineLevel = Changed(value) is null or (>= 0 and <= ParagraphStyleCollection.HeadingLevels) ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value,
                $"The outline level of the style \"{Name}\" can be 1 to 6 for headings of that level, 0 for paragraphs that are not headings, or null to take the level of the style it is based on.");
    }

    /// <summary>The <see cref="Name"/> of the style.</summary>
    public override string ToString() => Name;
}

/// <summary>
/// The named styles of a document, reached through <see cref="Document.Styles"/>: the base style
/// <see cref="Normal"/>, a style for each level of heading, and the styles the document was given with
/// <see cref="Add(string, ParagraphStyle?)"/>.
/// </summary>
/// <remarks>
/// <code>
/// document.Styles.Normal.FontSize = 10;               // all text of the document
/// document.Styles.Heading1.Color = PdfColor.Blue;     // every heading of level 1
/// var label = document.Styles.Add("Label");           // a style of the document's own
/// label.Bold = true;
/// section.AddParagraph("Name", label);                // or: section.AddParagraph("Name", "Label")
/// </code>
/// Names are compared without regard to upper and lower case. Styles cannot be removed or renamed.
/// </remarks>
public sealed class ParagraphStyleCollection : IReadOnlyCollection<ParagraphStyle>
{
    /// <summary>The number of heading levels, each of which has a style.</summary>
    internal const int HeadingLevels = 6;

    /// <summary>
    /// The most styles a chain can have in which each is based on the next, the base style not counted. A
    /// document can have any number of styles; this is only how far one of them can be from
    /// <see cref="Normal"/>. The descriptions of <see cref="ParagraphStyle.BasedOn"/> and
    /// <see cref="Add(string, ParagraphStyle?)"/> name the number.
    /// </summary>
    internal const int MaxChainLength = 100;

    /// <summary>The most names of a document's own styles that a message lists.</summary>
    private const int MostNamesListed = 10;

    // In the order they were added: the base style, the six heading styles, then the document's own.
    private readonly List<ParagraphStyle> _styles = new();
    // By name, without regard to upper and lower case. The key is the name in one Unicode normal form: see Key.
    private readonly Dictionary<string, ParagraphStyle> _byName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What a name is looked up by: the name in Unicode normal form C. An accented letter can be stored as one
    /// character or as a letter and a combining mark; the two look the same, so they are the same name here,
    /// when a style is added and when one is asked for. A name of ASCII letters is in that form already. A
    /// text that is not valid Unicode has no normal form and is looked up as it is.
    /// </summary>
    private static string Key(string name)
    {
        if (System.Text.Ascii.IsValid(name)) return name;
        try { return name.Normalize(System.Text.NormalizationForm.FormC); }
        catch (ArgumentException) { return name; }
    }

    /// <summary>
    /// The styles of a paragraph that is laid out outside a document, as text drawn on a page is, and the
    /// styles every document starts with. One object for the whole process, so it is fixed: every attempt to
    /// change one of its styles, or to add one, throws <see cref="InvalidOperationException"/>.
    /// </summary>
    internal static readonly ParagraphStyleCollection Default = new() { _fixed = true };

    // Set on Default alone. A document's own collection can always be changed.
    private bool _fixed;

    /// <summary>Throws when this is the fixed collection of <see cref="Default"/>, which nothing may change.</summary>
    internal void RefuseChangeIfFixed()
    {
        if (_fixed)
            throw new InvalidOperationException(
                "These are the built-in styles that every paragraph outside a document uses, shared by the whole process, so they cannot be changed. " +
                $"Change the styles of a document instead, through document.{nameof(Document.Styles)}.");
    }

    internal ParagraphStyleCollection()
    {
        Normal = AddNew("Normal", isBase: true);
        // The look that headings have always had, and the level that makes their paragraphs headings.
        for (int level = 1; level <= HeadingLevels; level++)
        {
            var heading = AddNew(HeadingName(level), isBase: false);
            heading.OutlineLevel = level;
            heading.Bold = true;
            heading.KeepWithNext = true;
            heading.Hyphenate = false;
            (heading.FontSize, heading.SpaceBefore, heading.SpaceAfter) = level switch { 1 => (20, 14, 8), 2 => (15, 12, 6), 3 => (12, 10, 4), _ => (11, 8, 4) };
        }
    }

    /// <summary>The name of the style that headings of a level are in: "Heading1" to "Heading6".</summary>
    internal static string HeadingName(int level) => "Heading" + level.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static readonly string[] HeadingTags = ["H1", "H2", "H3", "H4", "H5", "H6"];

    /// <summary>The structure type of a heading of a level, "H1" to "H6", or null for a level that is not one of 1 to 6.</summary>
    internal static string? HeadingTag(int level) => level is >= 1 and <= HeadingLevels ? HeadingTags[level - 1] : null;

    /// <summary>Whether a structure type is that of a heading: "H1" to "H6", or "H" of a document that gives no levels.</summary>
    internal static bool IsHeadingTag(string? type) => type == "H" || Array.IndexOf(HeadingTags, type) >= 0;

    private ParagraphStyle AddNew(string name, bool isBase)
    {
        var style = new ParagraphStyle(this, name, isBase, _styles.Count);
        _styles.Add(style);
        _byName.Add(Key(name), style);
        return style;
    }

    /// <summary>
    /// The base style of the document, named "Normal". Every other style is based on it in the end, and a
    /// paragraph without a style is formatted by it, so what is set here holds for the whole document: text in
    /// table cells, headers, footers and text frames too.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Its <see cref="ParagraphStyle.Font"/>, <see cref="ParagraphStyle.FontSize"/> and
    /// <see cref="ParagraphStyle.Color"/> are the document's <see cref="Document.Font"/>,
    /// <see cref="Document.FontSize"/> and <see cref="Document.TextColor"/>: the same three values under two
    /// names. Setting either sets both. While none is set they read null here, and the document's properties
    /// read the defaults: Arimo, 11 points, black. A value of the base style that is null stands for what a
    /// paragraph has without any style.
    /// </para>
    /// <para>
    /// What a table, a row, a cell or a text frame sets for its paragraphs comes before the base style: the
    /// <c>TextStyle</c> of each of them, the alignment of a cell, and the alignment of a column that is centred or
    /// right-aligned. A left-aligned column, which is what a column is from the start, leaves the alignment
    /// to the base style.
    /// </para>
    /// </remarks>
    public ParagraphStyle Normal { get; }

    /// <summary>The style of headings of level 1, named "Heading1": bold, 20 points, 14 points of space above and 8 beneath, kept with the next block.</summary>
    public ParagraphStyle Heading1 => _styles[1];
    /// <summary>The style of headings of level 2, named "Heading2": bold, 15 points, 12 points of space above and 6 beneath, kept with the next block.</summary>
    public ParagraphStyle Heading2 => _styles[2];
    /// <summary>The style of headings of level 3, named "Heading3": bold, 12 points, 10 points of space above and 4 beneath, kept with the next block.</summary>
    public ParagraphStyle Heading3 => _styles[3];
    /// <summary>The style of headings of level 4, named "Heading4": bold, 11 points, 8 points of space above and 4 beneath, kept with the next block.</summary>
    public ParagraphStyle Heading4 => _styles[4];
    /// <summary>The style of headings of level 5, named "Heading5": bold, 11 points, 8 points of space above and 4 beneath, kept with the next block.</summary>
    public ParagraphStyle Heading5 => _styles[5];
    /// <summary>The style of headings of level 6, named "Heading6": bold, 11 points, 8 points of space above and 4 beneath, kept with the next block.</summary>
    public ParagraphStyle Heading6 => _styles[6];

    /// <summary>The style of headings of a level from 1 to 6: <see cref="Heading1"/> for 1, and so on.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The level is not one of 1 to 6.</exception>
    public ParagraphStyle Heading(int level) =>
        level is >= 1 and <= HeadingLevels ? _styles[level] : throw new ArgumentOutOfRangeException(nameof(level), level, "Headings have the levels 1 to 6.");

    /// <summary>The number of styles: the seven every document has and those that were added.</summary>
    public int Count => _styles.Count;

    /// <summary>The style of a name: "Normal", "Heading1" to "Heading6", or a name a style was added under.</summary>
    /// <exception cref="KeyNotFoundException">
    /// The document has no style of that name. The message lists the names it has and, when one of them is
    /// close to the name asked for, says which.
    /// </exception>
    public ParagraphStyle this[string name]
    {
        get
        {
            ArgumentNullException.ThrowIfNull(name);
            return _byName.TryGetValue(Key(name), out var style) ? style : throw new KeyNotFoundException(Unknown(name, $"This document has no style named \"{name}\"."));
        }
    }

    /// <summary>Whether the document has a style of that name.</summary>
    public bool Contains(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return _byName.ContainsKey(Key(name));
    }

    /// <summary>The style of a name, or null when the document has none of that name.</summary>
    internal ParagraphStyle? Find(string name) => _byName.TryGetValue(Key(name), out var style) ? style : null;

    /// <summary>
    /// Adds a style to the document and returns it, for its values to be set. It is based on the style given,
    /// or on the document's base style, <see cref="Normal"/>, when none is given.
    /// </summary>
    /// <param name="name">
    /// The name of the new style. It cannot be empty or a name the document already has, cannot start or end
    /// with a space, and cannot hold a semicolon, a line break or another control character. Two names are
    /// one name when they differ only in upper and lower case, or in how an accented letter is stored: as one
    /// character, or as a letter and a combining mark (they are compared in Unicode normal form C). "heading 1" to
    /// "heading 6", with the space, are not names of your own either. The last two rules are there for RTF,
    /// where a semicolon ends the name of a style and the built-in heading styles have those names, so that no
    /// two styles of a document ever have one name in an RTF file.
    /// </param>
    /// <param name="basedOn">A style of this document that the new one takes its unset values from.</param>
    /// <exception cref="ArgumentException">
    /// The name is not one a style can have, the document already has a style of that name,
    /// <paramref name="basedOn"/> belongs to another document, or the new style would be the last of a chain
    /// of more than 100 styles.
    /// </exception>
    public ParagraphStyle Add(string name, ParagraphStyle? basedOn = null)
    {
        RefuseChangeIfFixed();
        ArgumentNullException.ThrowIfNull(name);
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A style needs a name, such as \"Label\". The name given is empty.", nameof(name));
        if (name != name.Trim()) throw new ArgumentException($"The name of a style cannot start or end with a space: \"{name}\".", nameof(name));
        if (name.Contains(';'))
            throw new ArgumentException($"The name of a style cannot hold a semicolon: \"{name}\". A semicolon ends the name of a style in an RTF file. Use a comma or a dash.", nameof(name));
        if (name.Any(char.IsControl))
            throw new ArgumentException("The name of a style cannot hold a line break, a tab or another control character. Use a name of one line.", nameof(name));
        if (_byName.TryGetValue(Key(name), out var existing))
            throw new ArgumentException(
                $"This document already has a style named \"{existing.Name}\". Change that one through document.{nameof(Document.Styles)}[\"{existing.Name}\"], or add the new style under another name.", nameof(name));
        for (int level = 1; level <= HeadingLevels; level++)
            if (string.Equals(name, RtfHeadingName(level), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(
                    $"A style of your own cannot be named \"{name}\": that is the name an RTF file has for the document's style \"{HeadingName(level)}\". " +
                    $"Change that style through document.{nameof(Document.Styles)}.{HeadingName(level)}, or add yours under another name.", nameof(name));
        if (basedOn != null && !ReferenceEquals(basedOn.Owner, this))
            throw new ArgumentException(
                $"The style \"{name}\" cannot be based on \"{basedOn.Name}\", because that style belongs to another document. " +
                $"A style can be based only on a style of its own document: add one here with document.{nameof(Document.Styles)}.{nameof(ParagraphStyleCollection.Add)}(\"{basedOn.Name}\") and base \"{name}\" on that.", nameof(basedOn));
        // Before the style is added: a style that cannot be made leaves the document as it was.
        if (basedOn != null && basedOn.ChainLength + 1 > MaxChainLength) throw new ArgumentException(ParagraphStyle.TooLong(name, basedOn, basedOn.ChainLength + 1), nameof(basedOn));
        var style = AddNew(name, isBase: false);
        style.BasedOn = basedOn;
        return style;
    }

    /// <summary>Adds a style that is based on the style of the name given, and returns it for its values to be set.</summary>
    /// <param name="name">The name of the new style; see <see cref="Add(string, ParagraphStyle?)"/> for what a name can be.</param>
    /// <param name="basedOn">The name of a style the document already has, which the new one takes its unset values from.</param>
    /// <exception cref="KeyNotFoundException">The document has no style named <paramref name="basedOn"/>. The message lists the names it has.</exception>
    /// <exception cref="ArgumentException">The name is not one a style can have, the document already has a style of that name, or the chain of styles would be too long.</exception>
    public ParagraphStyle Add(string name, string basedOn)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(basedOn);
        if (!_byName.TryGetValue(Key(basedOn), out var parent))
            throw new KeyNotFoundException(Unknown(basedOn, $"The style \"{name}\" cannot be based on \"{basedOn}\": this document has no style of that name. A style has to be added before another can be based on it."));
        return Add(name, parent);
    }

    /// <summary>The styles in the order they were added: "Normal", the six heading styles, then the document's own.</summary>
    public IEnumerator<ParagraphStyle> GetEnumerator() => _styles.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// The length of the longest chain of styles that leads to a style from one that is based on it, directly
    /// or through others: how many styles are beneath it. Zero when no style is based on it.
    /// </summary>
    internal int LongestChainTo(ParagraphStyle target)
    {
        int longest = 0;
        foreach (var style in _styles)
        {
            int steps = 0;
            for (var above = style; above is { IsBase: false } && steps <= MaxChainLength; above = above.Parent, steps++)
            {
                if (!ReferenceEquals(above, target)) continue;
                longest = Math.Max(longest, steps);
                break;
            }
        }
        return longest;
    }

    // ---- names -------------------------------------------------------------------------------

    /// <summary>The name an RTF file has for the heading style of a level: "heading 1" to "heading 6".</summary>
    internal static string RtfHeadingName(int level) => "heading " + level.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The number an RTF file knows a style by: 0 for the base style and 1 to 6 for the heading styles, as they
    /// have always been numbered. The document's own styles start at 10, because the numbers up to 9 are those
    /// that paragraphs with an outline level are written with.
    /// </summary>
    internal static int RtfNumber(ParagraphStyle style) => style.Index <= HeadingLevels ? style.Index : style.Index + 3;

    /// <summary>The styles the document was given, without the seven it had from the start.</summary>
    internal IEnumerable<ParagraphStyle> Added => _styles.Skip(HeadingLevels + 1);

    /// <summary>The start of a message about a paragraph, enough to find it: how its text begins.</summary>
    private static string Named(Paragraph paragraph)
    {
        const int length = 30;
        string text = string.Join(' ', paragraph.PlainText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0) return "A paragraph without text";
        if (text.Length > length) text = text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)].TrimEnd() + "...";
        return $"The paragraph that begins \"{text}\"";
    }

    /// <summary>
    /// What to say about a name that no style has: the name that was meant, when one is close; the names there
    /// are, the first few of a document that has many; and how to add a style.
    /// </summary>
    private string Unknown(string name, string problem)
    {
        var message = new System.Text.StringBuilder(problem);
        if (Closest(name) is { } closest) message.Append($" Did you mean \"{closest}\"?");
        message.Append(" The document has the styles \"Normal\" and \"Heading1\" to \"Heading6\"");
        int added = _styles.Count - (HeadingLevels + 1);
        if (added > 0) message.Append(added == 1 ? ", and one of its own: " : $", and {added} of its own: ").AppendJoin(", ", Added.Take(MostNamesListed).Select(style => $"\"{style.Name}\""));
        if (added > MostNamesListed) message.Append($", and {added - MostNamesListed} more (document.{nameof(Document.Styles)} has them all)");
        message.Append($". A style of the document's own is added with document.{nameof(Document.Styles)}.{nameof(ParagraphStyleCollection.Add)}(\"{name}\") before the document is laid out.");
        return message.ToString();
    }

    /// <summary>
    /// The name of a style that the name given is close to, or null when it is close to none. This is the rule
    /// that a font collection has for the name of a family: a name that differs in spaces, hyphens,
    /// underscores and case only, or in one letter for a name of up to four letters, two for one of up to
    /// eight and three for a longer one; of two that are equally close, the first in the alphabet. Failing
    /// that, for a name of three letters or more: the shortest name that starts with it, or else the longest
    /// name that it starts with. One thing is counted otherwise than a font collection counts it: two letters
    /// next to each other that changed places are one difference here ("Bdoy" for "Body"), and two there.
    /// </summary>
    private string? Closest(string name)
    {
        string wanted = Simplified(name);
        if (wanted.Length == 0) return null;
        int limit = wanted.Length <= 4 ? 1 : wanted.Length <= 8 ? 2 : 3;
        string? best = null;
        int bestDistance = limit;
        foreach (var style in _styles)
        {
            int distance = Distance(wanted, Simplified(style.Name), bestDistance + 1);
            if (distance > bestDistance || (best is not null && distance == bestDistance && string.CompareOrdinal(style.Name, best) >= 0)) continue;
            (best, bestDistance) = (style.Name, distance);
        }
        if (best is not null || wanted.Length < 3) return best;

        string? bestSimplified = null;
        bool Better(string known, string simplified, bool shorter) =>
            best is null || (simplified.Length != bestSimplified!.Length ? simplified.Length < bestSimplified.Length == shorter : string.CompareOrdinal(known, best) < 0);
        foreach (var style in _styles)
        {
            string known = Simplified(style.Name);
            if (known.StartsWith(wanted, StringComparison.Ordinal) && Better(style.Name, known, shorter: true)) (best, bestSimplified) = (style.Name, known);
        }
        if (best is not null) return best;
        foreach (var style in _styles)
        {
            string known = Simplified(style.Name);
            if (known.Length >= 3 && wanted.StartsWith(known, StringComparison.Ordinal) && Better(style.Name, known, shorter: false)) (best, bestSimplified) = (style.Name, known);
        }
        return best;
    }

    /// <summary>A name without its spaces, hyphens and underscores, in upper case: what is left when the ways of writing a name are taken away.</summary>
    private static string Simplified(string name) =>
        string.Concat(name.Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '_')).Select(char.ToUpperInvariant));

    /// <summary>Names longer than this are compared by their first letters only.</summary>
    private const int MostLettersCompared = 96;

    /// <summary>
    /// How many changes make one text of the other. A change puts a letter in, takes one out, exchanges one
    /// for another, or makes two letters that stand next to each other change places: the slips of typing a
    /// name. A result of <paramref name="enough"/> or more only says that the two are at least that far apart.
    /// </summary>
    private static int Distance(ReadOnlySpan<char> a, ReadOnlySpan<char> b, int enough)
    {
        if (Math.Abs(a.Length - b.Length) >= enough) return enough;
        if (a.Length > MostLettersCompared) a = a[..MostLettersCompared];
        if (b.Length > MostLettersCompared) b = b[..MostLettersCompared];
        // Three rows: the one that is filled, the one before it, and the one before that, which two letters
        // that changed places reach back to.
        Span<int> before = stackalloc int[b.Length + 1], previous = stackalloc int[b.Length + 1], current = stackalloc int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) previous[j] = j;
        int leastPrevious = 0;
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            int least = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int changes = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) changes = Math.Min(changes, before[j - 2] + 1);
                current[j] = changes;
                least = Math.Min(least, changes);
            }
            // It cannot get nearer from here: a later row is made of this one, or of the one before it with one change more.
            if (least >= enough && leastPrevious + 1 >= enough) return enough;
            leastPrevious = least;
            var free = before;
            before = previous;
            previous = current;
            current = free;
        }
        return Math.Min(previous[b.Length], enough);
    }

    // ---- used by the layout and by the RTF export --------------------------------------------

    /// <summary>
    /// The style a paragraph was given, or null when it was given none. Fails when the paragraph names a style
    /// the document does not have, or uses the style of another document.
    /// </summary>
    private ParagraphStyle? StyleOf(Paragraph paragraph)
    {
        if (paragraph.OwnStyle is { } style)
        {
            if (ReferenceEquals(style.Owner, this)) return style;
            throw new InvalidOperationException(
                $"{Named(paragraph)} uses the style \"{style.Name}\" of another document. A style belongs to the document whose {nameof(Document.Styles)} it was added to. " +
                $"Add a style of that name to this document as well, with document.{nameof(Document.Styles)}.{nameof(ParagraphStyleCollection.Add)}(\"{style.Name}\"), and give the paragraph that one, " +
                $"or give the paragraph the name alone (paragraph.{nameof(Paragraph.Style)} = \"{style.Name}\"), which is looked up in the document the paragraph is in.");
        }
        if (paragraph.OwnStyleName is not { } name) return null;
        return _byName.TryGetValue(Key(name), out var named) ? named
            : throw new KeyNotFoundException(Unknown(name, $"{Named(paragraph)} names the style \"{name}\", and this document has no style of that name."));
    }

    private static readonly IReadOnlyList<TabStop> NoTabStops = Array.Empty<TabStop>();
    // Stands for "no lines" where null stands for "not set". Nothing changes it.
    private static readonly Borders NoBorders = new();

    /// <summary>The values that a paragraph and the styles of a chain give, each of them null until one sets it.</summary>
    private struct Values
    {
        public TextAlignment? Alignment;
        public double? SpaceBefore, SpaceAfter, LineSpacing, LineHeight, LeftIndent, RightIndent, FirstLineIndent, Padding;
        public bool? KeepWithNext, PageBreakBefore, WidowControl, Hyphenate;
        public string? Language;
        public Borders? Borders;
        public IReadOnlyList<TabStop>? TabStops;
        public int? OutlineLevel, MaxLines;
        public PdfFontFamily? Font;
        public double? Size;
        public PdfColor? Color;
        public bool? Bold, Italic, Underline, Strikethrough;
        public PdfColor? Highlight;
        public double? LetterSpacing;

        /// <summary>Takes from a style every value that nothing nearer to the paragraph has set.</summary>
        /// <param name="style">The style.</param>
        /// <param name="text">Whether its text formatting is taken too. That of the base style is not: it is in what the paragraph inherits.</param>
        public void Take(ParagraphStyle style, bool text)
        {
            Alignment ??= style.Alignment;
            SpaceBefore ??= style.SpaceBefore;
            SpaceAfter ??= style.SpaceAfter;
            LineSpacing ??= style.LineSpacing;
            LineHeight ??= style.LineHeight;
            LeftIndent ??= style.LeftIndent;
            RightIndent ??= style.RightIndent;
            FirstLineIndent ??= style.FirstLineIndent;
            Padding ??= style.Padding;
            KeepWithNext ??= style.KeepWithNext;
            PageBreakBefore ??= style.PageBreakBefore;
            WidowControl ??= style.WidowControl;
            Borders ??= style.Borders;
            TabStops ??= style.TabStopsToRead.Count > 0 ? style.TabStopsToRead : style.TabStopsCleared ? NoTabStops : null;
            OutlineLevel ??= style.OutlineLevel;
            MaxLines ??= style.MaxLines;
            Hyphenate ??= style.Hyphenate;
            Language ??= style.Language;
            if (!text) return;
            Font ??= style.Font;
            Size ??= style.FontSize;
            Color ??= style.Color;
            Bold ??= style.Bold;
            Italic ??= style.Italic;
            Underline ??= style.Underline;
            Strikethrough ??= style.Strikethrough;
            Highlight ??= style.Highlight;
            LetterSpacing ??= style.LetterSpacing;
        }

        public readonly ResolvedStyle TextOver(ResolvedStyle inherited) =>
            // Most paragraphs have the text of what they are in, and share its style.
            Font is null && Size is null && Color is null && Bold is null && Italic is null && Underline is null && Strikethrough is null && Highlight is null && LetterSpacing is null ? inherited :
            new(Font ?? inherited.Font, Size ?? inherited.Size, Color ?? inherited.Color, Bold ?? inherited.Bold, Italic ?? inherited.Italic, Underline ?? inherited.Underline, inherited.Shift,
                TextExtras.Over(inherited.Extras, Strikethrough, Highlight, LetterSpacing));

        public readonly ParagraphFormat ToFormat(ParagraphStyle? style, ResolvedStyle text, TextAlignment alignment, int outlineLevel, string? structureType, bool alignmentGiven) => new()
        {
            Style = style,
            Text = text,
            Alignment = alignment,
            AlignmentGiven = alignmentGiven,
            SpaceBefore = SpaceBefore ?? Paragraph.DefaultSpaceBefore,
            SpaceAfter = SpaceAfter ?? Paragraph.DefaultSpaceAfter,
            LineSpacing = LineSpacing ?? Paragraph.DefaultLineSpacing,
            // Zero, like null, is no fixed distance.
            LineHeight = LineHeight is > 0 ? LineHeight : null,
            LeftIndent = LeftIndent ?? 0,
            RightIndent = RightIndent ?? 0,
            FirstLineIndent = FirstLineIndent ?? 0,
            KeepWithNext = KeepWithNext ?? false,
            PageBreakBefore = PageBreakBefore ?? false,
            WidowControl = WidowControl ?? Paragraph.DefaultWidowControl,
            Borders = ReferenceEquals(Borders, NoBorders) ? null : Borders,
            Padding = Padding ?? 0,
            TabStops = TabStops ?? NoTabStops,
            MaxLines = MaxLines,
            Hyphenate = Hyphenate ?? outlineLevel == 0,
            HyphenateAsked = Hyphenate == true,
            Language = Language,
            OutlineLevel = outlineLevel,
            StyleOutlineLevel = OutlineLevel ?? 0,
            StructureType = structureType,
        };
    }

    /// <summary>
    /// Decides every value of a paragraph's formatting. For each value, the first of these that sets it: the
    /// paragraph itself; the style the paragraph was given and the styles that one is based on, as far as the
    /// base style but without it; what the paragraph is in (a table cell or column for the alignment, and the
    /// table, row, cell or text frame for the text); the base style; what a paragraph has without a style.
    /// Nothing is written to the paragraph or to a style, so several threads can do this at once.
    /// </summary>
    /// <param name="paragraph">The paragraph.</param>
    /// <param name="inherited">
    /// The text formatting of what the paragraph is in. It holds the text formatting of the base style already,
    /// so that a table, a row, a cell or a text frame can change it for its paragraphs.
    /// </param>
    /// <param name="container">The alignment that the table cell the paragraph is in sets for its paragraphs, or null where nothing does.</param>
    internal ParagraphFormat FormatOf(Paragraph paragraph, ResolvedStyle inherited, TextAlignment? container = null)
    {
        // What is set on the paragraph. Null is a value that a line height and borders can be set to, so
        // "set to null" is kept apart from "not set"; so is a list of tab stops that was cleared.
        var values = new Values
        {
            SpaceBefore = paragraph.OwnSpaceBefore,
            SpaceAfter = paragraph.OwnSpaceAfter,
            LineSpacing = paragraph.OwnLineSpacing,
            LineHeight = paragraph.LineHeightSet ? paragraph.OwnLineHeight ?? 0 : null,
            LeftIndent = paragraph.OwnLeftIndent,
            RightIndent = paragraph.OwnRightIndent,
            FirstLineIndent = paragraph.OwnFirstLineIndent,
            Padding = paragraph.OwnPadding,
            KeepWithNext = paragraph.OwnKeepWithNext,
            PageBreakBefore = paragraph.OwnPageBreakBefore,
            WidowControl = paragraph.OwnWidowControl,
            MaxLines = paragraph.OwnMaxLines,
            Hyphenate = paragraph.OwnHyphenate,
            Language = paragraph.OwnLanguage,
            Borders = paragraph.BordersSet ? paragraph.OwnBorders ?? NoBorders : null,
            TabStops = paragraph.TabStopList.Count > 0 ? paragraph.TabStopList : paragraph.TabStopsCleared ? NoTabStops : null,
        };

        // A paragraph the library makes itself has what was set on it and nothing else.
        var own = paragraph.OwnFormatOnly ? null : StyleOf(paragraph);
        // From the paragraph's style towards the base style: the first style that sets a value decides it.
        for (var style = own; style is { IsBase: false }; style = style.Parent) values.Take(style, text: true);
        var text = paragraph.TextStyle.ApplyTo(values.TextOver(inherited));
        // A language that is given with the formatting of the text is that of the paragraph. Only words in it have one of their own.
        values.Language = paragraph.TextStyle.Language ?? values.Language ?? inherited.Extras?.Language;
        if (text.Extras is { Language: not null } extras) text = text with { Extras = extras.InTheLanguageAround };

        // The alignment is the one value that a paragraph, a style, a table cell and the base style can all
        // set. A paragraph that is left-aligned itself has the alignment of its cell, as it always had.
        var alignment = paragraph.OwnAlignment is { } set ? (set == TextAlignment.Left && container is { } cell ? cell : set) : values.Alignment ?? container;
        values.Alignment = null;
        if (!paragraph.OwnFormatOnly) values.Take(Normal, text: false);

        // The level of the styles makes the paragraph a heading for a screen reader. A level set on the
        // paragraph itself is for the bookmarks and the contents list, as it always was.
        int ofStyles = values.OutlineLevel ?? 0;
        return values.ToFormat(own, text, alignment ?? values.Alignment ?? Paragraph.DefaultAlignment, paragraph.OwnOutlineLevel ?? ofStyles,
            paragraph.StructureTypeSet ? paragraph.OwnStructureType : HeadingTag(ofStyles), (alignment ?? values.Alignment) != null);
    }

    /// <summary>
    /// The formatting of a paragraph that is in a style and sets nothing itself, in the text of a section: what
    /// the style looks like. An RTF file tells it of each style.
    /// </summary>
    /// <param name="style">A style of this collection.</param>
    /// <param name="baseText">The text formatting of the document, which holds that of the base style.</param>
    internal ParagraphFormat FormatOf(ParagraphStyle style, ResolvedStyle baseText)
    {
        var values = new Values();
        for (var above = style; above is { IsBase: false }; above = above.Parent) values.Take(above, text: true);
        values.Take(Normal, text: false);
        int level = values.OutlineLevel ?? 0;
        return values.ToFormat(style, values.TextOver(baseText), values.Alignment ?? Paragraph.DefaultAlignment, level, HeadingTag(level), values.Alignment != null);
    }

    /// <summary>The language of a paragraph, null for that of the document, and whether its words may be divided, null where nothing says so and they may: as <see cref="FormatOf(Paragraph, ResolvedStyle, TextAlignment?)"/> gives them, found without the rest.</summary>
    /// <param name="paragraph">The paragraph.</param>
    /// <param name="marked">For the text of a footnote, the paragraph with its mark, which stands in place of the base style.</param>
    internal (string? Language, bool? Hyphenate) LanguageOf(Paragraph paragraph, Paragraph? marked = null)
    {
        var (language, hyphenate) = (paragraph.TextStyle.Language ?? paragraph.OwnLanguage, paragraph.OwnHyphenate);
        for (var style = StyleOf(paragraph); style is { IsBase: false }; style = style.Parent) (language, hyphenate) = (language ?? style.Language, hyphenate ?? style.Hyphenate);
        (string? Language, bool? Hyphenate) around = marked != null ? LanguageOf(marked) : (Normal.Language, Normal.Hyphenate ?? (HeadingOf(paragraph).OutlineLevel == 0 ? null : false));
        return (language ?? around.Language, hyphenate ?? around.Hyphenate);
    }

    /// <summary>
    /// What makes a paragraph a heading: its outline level, 0 for none, and the structure type it is tagged
    /// with, null for an ordinary paragraph. They are the values <see cref="FormatOf(Paragraph, ResolvedStyle, TextAlignment?)"/>
    /// gives, found without the rest.
    /// </summary>
    internal (int OutlineLevel, string? StructureType) HeadingOf(Paragraph paragraph)
    {
        int? ofStyles = null;
        if (!paragraph.OwnFormatOnly)
            for (var style = StyleOf(paragraph) ?? Normal; style != null && ofStyles is null; style = style.Parent) ofStyles = style.OutlineLevel;
        int level = ofStyles ?? 0;
        return (paragraph.OwnOutlineLevel ?? level, paragraph.StructureTypeSet ? paragraph.OwnStructureType : HeadingTag(level));
    }
}

/// <summary>
/// The formatting of one paragraph with every value decided, after its style, the styles that one is based on,
/// what the paragraph is in and the base style of the document are filled in.
/// </summary>
internal sealed class ParagraphFormat
{
    /// <summary>The style the paragraph was given, or null when it was given none.</summary>
    public ParagraphStyle? Style;
    /// <summary>The text formatting of the paragraph, which a run of text inside it can change for itself.</summary>
    public required ResolvedStyle Text;
    public TextAlignment Alignment;
    /// <summary>Whether anything set it. Where nothing did, a text from right to left starts at the right.</summary>
    public bool AlignmentGiven;
    public double SpaceBefore, SpaceAfter, LineSpacing, LeftIndent, RightIndent, FirstLineIndent, Padding;
    public double? LineHeight;
    public bool KeepWithNext, PageBreakBefore, WidowControl;
    public Borders? Borders;
    public IReadOnlyList<TabStop> TabStops = Array.Empty<TabStop>();
    public int? MaxLines;
    /// <summary>Whether its words may be divided where the document has patterns for its language.</summary>
    public bool Hyphenate;
    /// <summary>Whether that was set, on the paragraph or a style: text whose letters are all equally wide is divided then too.</summary>
    public bool HyphenateAsked;
    /// <summary>Its language, or null for that of the document.</summary>
    public string? Language;
    /// <summary>The level the paragraph has among the bookmarks and in a contents list; 0 when it is in neither.</summary>
    public int OutlineLevel;
    /// <summary>The outline level that the styles give, whatever the paragraph sets itself.</summary>
    public int StyleOutlineLevel;
    /// <summary>The structure type the paragraph is tagged with, or null for an ordinary paragraph, which is tagged "P".</summary>
    public string? StructureType;

    /// <summary>
    /// The room each border line takes with its padding, in points, or null when no side has a line. Where the
    /// lines and the padding at the left and the right are wider than the paragraph, less one point for its text,
    /// the padding there is as much smaller.
    /// </summary>
    /// <param name="width">The width of what the paragraph is in: its indents are taken from it.</param>
    public (double Left, double Top, double Right, double Bottom)? BorderInsets(double width)
    {
        if (Borders is not { } b || (b.Left ?? b.Top ?? b.Right ?? b.Bottom) is null) return null;
        double padding = double.IsFinite(Padding) ? Math.Max(0, Padding) : 0, aside = padding;
        double Inset(PdfPen? pen, double padding) => pen is null ? 0 : Paragraph.BorderWidth(pen) + padding;
        double room = width - LeftIndent - RightIndent - 1;
        if (Inset(b.Left, padding) + Inset(b.Right, padding) > room)
            aside = Math.Clamp((room - Inset(b.Left, 0) - Inset(b.Right, 0)) / (b.Left != null && b.Right != null ? 2 : 1), 0, padding);
        return (Inset(b.Left, aside), Inset(b.Top, padding), Inset(b.Right, aside), Inset(b.Bottom, padding));
    }
}

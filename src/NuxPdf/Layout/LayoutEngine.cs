using System.Text;
using NuxPdf.Barcodes;
using NuxPdf.Charts;
using NuxPdf.Objects;

namespace NuxPdf.Layout;

/// <summary>State of one layout pass.</summary>
internal sealed class LayoutContext
{
    /// <summary>The number the page shows, and that of the last page of its run: the sections whose pages are numbered on from one to the next.</summary>
    public PageNo PageNumber = new(1, null, 1);
    public int PageCount = 1;
    /// <summary>The number of pages in the file, as this pass guesses it.</summary>
    public int FileCount = 1;
    /// <summary>How the numbers of this run are written.</summary>
    public PageNumberFormat? Format;
    /// <summary>The page count of the run being laid out, as its last page shows it.</summary>
    public string PageCountText => new PageNo(PageCount, Format, 0).ToString();
    /// <summary>Which run of the document this is; the first is 0.</summary>
    public int Run;
    public bool UsedPageCount, UsedPageReferences;
    /// <summary>Set while headers and footers are laid out; their use of the page count is tracked apart.</summary>
    public bool InFurniture, FurnitureUsesPageCount;
    /// <summary>
    /// The height an image in the flow may have: the room an empty page has between header and footer, less the
    /// padding above it of the table cells around it. No limit in a header, a footer and a text frame, whose place
    /// the program chooses.
    /// </summary>
    public double ImageRoom = double.PositiveInfinity;
    /// <summary>The height that a form field can have where <see cref="ImageRoom"/> says nothing, as in a text frame: down to the end of the paper.</summary>
    public double FieldRoom = double.PositiveInfinity;
    /// <summary>
    /// What an image that was given no width leaves room for above it on its page: the header rows that the table
    /// around it repeats, and what is kept with the image, such as a heading. Where there is any, the image leaves
    /// room for <see cref="PaddingBeneath"/> too, the padding beneath it of the table cells around it, so that its row
    /// fits on the page.
    /// </summary>
    public double ImageAbove, PaddingBeneath;
    /// <summary>Set when what is laid out shows the number of its page.</summary>
    public bool UsedPageNumber;
    /// <summary>
    /// Set while the cells of a table are laid out. Outside headers and footers a page number there is that of the page
    /// its line stands on, which the passes find as they find that of a bookmark.
    /// </summary>
    public bool InCell;
    /// <summary>Set while text in columns is laid out, which is as in a cell (<see cref="InCell"/>), and not in the cells of its tables.</summary>
    public bool InColumns;
    /// <summary>The most lines of a paragraph in the cell that is laid out, from its column (<see cref="TableColumn.MaxLines"/>).</summary>
    public int? MaxLinesInCell;
    /// <summary>For a document with hyphenation patterns: set when a paragraph of this pass is in a language that these are for, and when one is not.</summary>
    public bool FoundPatterns, MissedPatterns;
    /// <summary>Set when a cell of this pass shows the number of its page.</summary>
    public bool NumbersInCells;
    /// <summary>The fonts of these numbers, by which it is seen which page has the widest.</summary>
    public readonly Dictionary<object, PdfFont> FontsInCells = new();
    /// <summary>The page whose number the page numbers in cells show, where a paragraph is laid out again for a page (<see cref="NumberedParagraph"/>).</summary>
    public PageNo? NumberInCells;
    /// <summary>The paragraphs of this pass outside tables that show the number of their page; null while there is none.</summary>
    public OwnPageNumbers? OwnNumbers;
    /// <summary>What the carried values show, while a row that has them is laid out (<see cref="CarriedRows"/>).</summary>
    public IReadOnlyList<string>? Carried;
    private LayoutContext? _again;
    /// <summary>What a paragraph with a page number needs to be laid out again when it is drawn. It does not hold what else this pass found.</summary>
    public LayoutContext Again => _again is { } again && again.PageCount == PageCount && again.FileCount == FileCount && again.Run == Run && ReferenceEquals(again.Carried, Carried) ? again
        : _again = new LayoutContext { PageCount = PageCount, FileCount = FileCount, Run = Run, Format = Format, PassesBefore = PassesBefore, Carried = Carried, KnownPages = KnownPages, Document = Document, InCell = true };
    /// <summary>The sections whose header and footer leave no room for the text.</summary>
    public readonly HashSet<Section> WithoutRoom = new();
    /// <summary>The blocks of headers and footers that are the same on every page, laid out for a run and its page count; in a section of <see cref="WithoutRoom"/> as one piece, for all runs alike (0).</summary>
    public readonly Dictionary<(BlockContainer, int Index, int Run, int PageCount, int FileCount, bool Stacked), List<Fragment>> SameOnEveryPage = new();
    public Document? Document;
    /// <summary>Where a table says the direction of what is in it.</summary>
    public bool? Direction;
    public bool RightToLeft => Direction ?? Document?.TurnsRight == true;
    /// <summary>The named styles that paragraphs are formatted by: the document's, or the defaults where there is no document.</summary>
    public ParagraphStyleCollection Styles => Document?.Styles ?? ParagraphStyleCollection.Default;
    /// <summary>Page settings of the section being laid out; positioned frames are placed against them.</summary>
    public PageSetup? Setup;
    /// <summary>The numbers of the pages on which bookmarks and headings landed in the previous pass, as these pages show them.</summary>
    public Dictionary<object, PageNo> KnownPages = new();
    public bool Tagged;
    /// <summary>
    /// The list element each list paragraph was put in when it was laid out last beneath that parent, so that the item after it
    /// shares it. A table that is laid out again has new elements, and a program can add one paragraph in several places.
    /// </summary>
    public Dictionary<(PdfStructureElement Parent, Block Item), PdfStructureElement> Lists = new();
    /// <summary>The tags of the items and quotations that a block was in when it was laid out last beneath that parent, for the block after it: see <see cref="LayoutEngine.TagsOf"/>.</summary>
    public readonly Dictionary<(PdfStructureElement Parent, Block Block), GroupTags> Groups = new();
    /// <summary>
    /// The words of this pass that are the page count of a run (CountOf) or a page reference to Target. Where the passes
    /// do not settle, the last one writes into them the numbers it came to: of a number that was cut, the characters from From to To, or to its end.
    /// </summary>
    public List<Number> Numbers = new();
    public sealed record Number(Piece Piece, int? CountOf, object? Target, int From = 0, int? To = null);

    /// <summary>
    /// Of such a word, and of the number of its page in a paragraph (<see cref="OwnNumbers"/>), behind a tab whose stop the text ends at or has in its
    /// middle: how much of what makes it wider goes to the left, 1 or 0.5, and the pieces of the line. Null while there is none.
    /// </summary>
    public Dictionary<Piece, (double Left, List<Piece> Line)>? AtStops;

    /// <summary>
    /// Writes the number that the last pass came to into a word of <see cref="Numbers"/>, where that pass put the one it guessed. Behind a tab that
    /// puts text against its stop the word still ends there, or has it in its middle: a contents list has its numbers at the right edge, and a longer
    /// one would run off the paper.
    /// </summary>
    public void Write(Piece piece, string text)
    {
        piece.Text = text;
        if (AtStops != null && AtStops.TryGetValue(piece, out var at)) Widen(at.Line, piece, piece.Font.MeasureWidth(piece.Font.Face.Joined(text)) - piece.Width, at.Left);
    }

    /// <summary>
    /// Makes a word of a line wider, or narrower by less than nothing. A part of that goes to the left, of which the tab before the word gives the room, as far
    /// as it has any. What follows the word moves by the rest, up to a tab that has the room for it: the text behind that one stays at its stop.
    /// </summary>
    public static void Widen(List<Piece> line, Piece piece, double wider, double left)
    {
        int own = line.IndexOf(piece);
        // Shortened text has left it out (Paragraph.MaxLines).
        if (own < 0) return;
        int tab = line.FindLastIndex(own, static pc => pc.IsTab);
        double by = wider * left;
        if (tab >= 0) line[tab].Width -= by = Math.Min(by, line[tab].Width);
        for (int k = tab + 1; k <= own; k++) line[k].X -= by;
        piece.Width += wider;
        double on = wider - by;
        for (int k = own + 1; k < line.Count; k++)
        {
            line[k].X += on;
            if (!line[k].IsTab) continue;
            double given = Math.Min(on, line[k].Width);
            line[k].Width -= given;
            on -= given;
        }
    }

    /// <summary>
    /// The words that were cut in two since a cell of a table took those of its content, each with the line it starts on and
    /// the width its content needs to hold it whole. Null while there is none.
    /// </summary>
    public List<CutWord>? CutWords;

    /// <summary>
    /// The words of <see cref="CutWords"/> that a warning is due for where they are drawn, by the line they start on. Null while
    /// there is none. Here and not in the cell or the line: one more field in either makes every table slower, by a twentieth.
    /// </summary>
    public Dictionary<LineFragment, CutWord>? CutLines;

    /// <summary>What a Markdown text had that is not in the document, by the first line of the paragraph that says so. Null while there is none.</summary>
    public Dictionary<LineFragment, List<MarkdownLeftOut>>? LeftOut;

    /// <summary>
    /// The pieces of blocks that are to stay on one page (<see cref="LayoutEngine.NoteKept"/>), with the group these are: where they are drawn on
    /// more than one, a warning is due. Null while there is none.
    /// </summary>
    public Dictionary<object, KeptGroup>? KeptPieces;
    /// <summary>The group that each block of one is in.</summary>
    public readonly Dictionary<Block, KeptGroup> KeptIn = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The block that each piece is of, where the layout is told or shown (<see cref="LayoutReport"/>); else null. Not in the piece, for the same reason.
    /// Beside the piece itself what stays the same of it when it is divided is noted (<see cref="LayoutEngine.PiecesOf"/>). What is in the cells of a table is left out.
    /// </summary>
    public Dictionary<object, PlacedBlock>? Placed;

    private List<(Paragraph Heading, int Level, bool Inside, int Run)>? _headings;
    /// <summary>The number of the last page of each run of sections that are numbered on, as this pass guesses it.</summary>
    public IReadOnlyList<int> PageCounts = [];
    /// <summary>How each run writes its numbers. The last of the page counts, and of these, is that of the file.</summary>
    public IReadOnlyList<PageNumberFormat?> Formats = [];
    /// <summary>
    /// The numbers that the passes before took, of a document that did not settle at once. Its lines are broken as if each number were as wide as the
    /// widest it was, and then the number takes the room it needs: so a number that changes moves nothing to another line. Null
    /// in a document whose numbers are all 1, 2, 3.
    /// </summary>
    public IReadOnlyList<(Dictionary<object, PageNo> Pages, List<int> Counts)>? PassesBefore;
    public string PageCountOf(int run) => new PageNo(PageCounts[run], Formats[run], 0).ToString();

    /// <summary>
    /// The headings of the document in the order they were added, with their levels: those in the text of its
    /// sections, and those inside the cells of tables and text frames there. A contents list names them. Found once for each pass.
    /// </summary>
    public List<(Paragraph Heading, int Level, bool Inside, int Run)> Headings
    {
        get
        {
            if (_headings != null) return _headings;
            _headings = new List<(Paragraph, int, bool, int)>();
            int run = -1;
            foreach (var section in Document?.SectionList ?? new List<Section>())
            {
                if (run < 0 || section.StartsAt != null) run++;
                FindIn(section, inside: false);
            }
            return _headings;

            void FindIn(BlockContainer container, bool inside)
            {
                foreach (var block in container.BlockList)
                    switch (block)
                    {
                        // A paragraph is listed by the level it has, from itself or from its style.
                        case Paragraph p: if (Styles.HeadingOf(p).OutlineLevel is > 0 and var level) _headings.Add((p, level, inside, run)); break;
                        case TextFrame frame: FindIn(frame.Content, inside: true); break;
                        case SideBySide side: foreach (var box in side.BoxList) FindIn(box, inside: true); break;
                        case KeptBlocks kept: FindIn(kept.Content, inside); break;
                        case ColumnsBlock columns: FindIn(columns.Content, inside); break;
                        case Table table: foreach (var row in table.RowList) foreach (var cell in row.CellList) FindIn(cell, inside: true); break;
                    }
            }
        }
    }

    /// <summary>Whether the text of the document has footnotes.</summary>
    public bool HasNotes;
    /// <summary>The width that footnotes have in the section being laid out, and the formatting of their text.</summary>
    public double NoteWidth;
    public ResolvedStyle NoteStyle = ResolvedStyle.None;
    /// <summary>The notes whose marks are on each line that has any. Here and not in the line, as <see cref="CutLines"/>.</summary>
    public readonly Dictionary<LineFragment, List<LaidOutNote>> NotesOf = new(ReferenceEqualityComparer.Instance);
    private Dictionary<Footnote, (string Number, Paragraph Shown)>? _footnotes;
    /// <summary>The footnotes of the document, each with its number and the paragraph it is laid out as.</summary>
    public Dictionary<Footnote, (string Number, Paragraph Shown)> Footnotes
    {
        get
        {
            if (_footnotes != null) return _footnotes;
            var all = new List<(Footnote Note, Paragraph Marked)>();
            foreach (var section in Document!.SectionList) FindIn(section);
            var numbers = System.Globalization.CultureInfo.InvariantCulture;
            int digits = all.Count.ToString(numbers).Length;
            _footnotes = new(all.Count);
            // A paragraph that is in the document twice has the number of its first place.
            foreach (var (note, marked) in all)
                if (!_footnotes.ContainsKey(note)) _footnotes[note] = ((_footnotes.Count + 1).ToString(numbers), note.Text.AsFootnote((_footnotes.Count + 1).ToString(numbers), NoteStyle.Size, digits, Styles.LanguageOf(note.Text, marked)));
            return _footnotes;

            void FindIn(BlockContainer container)
            {
                foreach (var block in container.BlockList)
                    if (block is Paragraph { HasFootnote: true } p) all.AddRange(p.Inlines.Select(inline => inline.Target).OfType<Footnote>().Select(note => (note, p)));
                    else if (block is KeptBlocks kept) FindIn(kept.Content);
                    else if (block is ColumnsBlock columns) FindIn(columns.Content);
                    else if (block is Table table) foreach (var row in table.RowList) foreach (var cell in row.CellList) FindIn(cell);
                    else if (block is SideBySide side) foreach (var box in side.BoxList) FindIn(box);
            }
        }
    }

    private (PdfFontFace? Face, int Left, int Right, double Value)[]? _kerning;

    /// <summary>
    /// The kerning of a font between two characters, as a fraction of the font size. A paragraph asks for it at
    /// every word, mostly for a letter and the space beside it, and a font looks a pair up in several tables. So
    /// the layout of a document keeps the answers that were asked for last, for as long as it takes. A paragraph
    /// that is laid out on its own, as text drawn into a rectangle is, asks the font each time.
    /// </summary>
    public double Kerning(PdfFontFace face, int left, int right)
    {
        if (face is Fonts.StandardFontFace) return 0;
        if (Document is null) return face.GetKerning(left, right);
        ref var kept = ref (_kerning ??= new (PdfFontFace?, int, int, double)[256])[(left * 31 + right) & 255];
        if (!ReferenceEquals(kept.Face, face) || kept.Left != left || kept.Right != right) kept = (face, left, right, face.GetKerning(left, right));
        return kept.Value;
    }
}

/// <summary>A word or a number that did not fit on a line and goes on in the next one: all of it, and what is on its first lines.</summary>
internal sealed record CutWord(string Text, string Start, LineFragment Line, double ContentWidth)
{
    /// <summary>The column that it is in.</summary>
    public CutColumn Column = null!;
}

/// <summary>
/// What is wrong with the widths of a table where it was laid out. Its columns, that wide together, were made narrower to
/// fit the room; or a column without a width, the first that has content, has no room for it and is that wide: Column is
/// its number then, and else 0. The same table can be in several places, with another room in each.
/// </summary>
internal sealed record WidthFault(Table Table, int Column, double Width, double Room);

/// <summary>
/// A column of a table, or the columns that a cell spans, or text in columns, in which words were cut, and the width that has room for all of them.
/// Or a whole table of which many columns are too narrow (<see cref="Narrow"/>): then Width is the room it has, and Needed what its columns need together.
/// </summary>
internal sealed class CutColumn
{
    /// <summary>The table, or the <see cref="TextColumns"/>.</summary>
    public required object Of;
    public int Column, Span;
    public double Width, Needed;
    /// <summary>For a whole table: how many of its columns are too narrow, and how many it has; whether words were cut in them, and whether letters run over their edges. Else 0.</summary>
    public int Narrow, Columns;
    public bool Cuts, RunsOver;
    /// <summary>For a table that has room for all it needs: the numbers of the columns whose letters run over their edges. Needed is then what the widest of them needs.</summary>
    public List<int>? RunOver;
    /// <summary>For a column: the whole table, where that has the warning.</summary>
    public CutColumn? Whole;

    /// <summary>From so many columns on that are too narrow, and have no room to be wider, one warning is for the table and not one for each.</summary>
    public const int Many = 3;
    /// <summary>What a column needs for ordinary words and amounts, in points. Where the narrow ones need more on average, their words are long, and the columns not too many.</summary>
    public const double ForOrdinaryWords = 100;
}

/// <summary>State shared by fragments while they are drawn onto pages.</summary>
internal sealed class RenderContext
{
    public required PdfDocument Pdf;
    public bool Tagged;
    public readonly Dictionary<object, (PdfPage Page, double Top)> Targets = new();
    /// <summary>The links and page references to what is in the document. Of a reference that a shortened text leaves out there is no link.</summary>
    public readonly List<(PdfPage.PendingLink? Link, object Target, int PageNumber)> PendingLinks = new();
    /// <summary>
    /// The links in the headers and footers of a tagged document, page by page, with the words each begins with as the program
    /// gave them: the same on every line and every page of the link.
    /// </summary>
    public readonly List<((string? Link, object? Target, string Words) Same, PdfPage Page, PdfRef Annot)> FurnitureLinks = new();
    private Dictionary<(PdfStructureElement Paragraph, Inline Link), PdfStructureElement>? _linkTags;

    /// <summary>
    /// A paragraph and a link in it, each as the object it is. Two texts that hold the same are equal, and are two links all
    /// the same; and one paragraph that a program adds in two places has a link in each.
    /// </summary>
    private sealed class SameLink : IEqualityComparer<(PdfStructureElement Paragraph, Inline Link)>
    {
        public bool Equals((PdfStructureElement Paragraph, Inline Link) a, (PdfStructureElement Paragraph, Inline Link) b) => ReferenceEquals(a.Paragraph, b.Paragraph) && ReferenceEquals(a.Link, b.Link);
        public int GetHashCode((PdfStructureElement Paragraph, Inline Link) key) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key.Link);
    }

    private readonly List<(int Level, PdfOutlineItem Item)> _outlineStack = new();
    /// <summary>
    /// The element of a link in the paragraph with the tag <paramref name="paragraph"/>: one for all the lines, pages and
    /// formattings of the link (<see cref="Piece.LinkOf"/>). Null where <paramref name="make"/> is false and the link has none yet.
    /// </summary>
    public PdfStructureElement? LinkTag(PdfStructureElement paragraph, Inline link, bool make)
    {
        _linkTags ??= new(new SameLink());
        if (_linkTags.TryGetValue((paragraph, link), out var tag)) return tag;
        return make ? _linkTags[(paragraph, link)] = paragraph.AddChild("Link") : null;
    }

    /// <summary>Of each name the first form field that was drawn, and the page it is on.</summary>
    public readonly Dictionary<string, (FormField Field, int Page)> Fields = new(StringComparer.Ordinal);
    /// <summary>The places of form fields in the headers, the footers and the repeated header rows of a tagged document.</summary>
    public readonly List<(PdfPage Page, PdfRef Widget)> FurnitureFields = new();

    /// <summary>Puts a form field on the page that is being drawn, with a tag of its own in that of its paragraph.</summary>
    public void PlaceField(PdfGraphics g, PdfRect area, FieldPiece piece, PdfStructureElement? tag)
    {
        var field = piece.Field;
        // Where the content of a cell is cut off, the field is only as large as what is shown of it.
        if (Clip is { } clip) area = RowFragment.Common(area, clip);
        if (area.Width <= 0.01 || area.Height <= 0.01)
        {
            Warn(LayoutWarningKind.ContentClipped, field, page => $"The form field \"{PdfForm.Cut(field.Name)}\" has no room at its place on page {page}, so it was left out there: its width is 0, or it is in a part of a table row that is cut off. Give it a width, or make the row higher or its content less.");
            return;
        }
        if (area.Bottom > g.Page.Height + 0.5)
            Warn(LayoutWarningKind.ContentClipped, field, page => $"The form field \"{PdfForm.Cut(field.Name)}\" on page {page} runs over the bottom edge of the paper, so that not all of it can be seen or filled in. Give it a smaller text or fewer lines, or put it, or the text frame it is in, higher on the page.");
        var widget = Pdf.NewFields.Place(g.Page, area, field, piece.Style, piece.Alignment, piece.Says, piece.OfButton, refuseAnother: false, out bool another);
        if (NewFields.OnThePage(field)) Pdf.NewFields.Draw(g, area, field);
        Fields.TryAdd(field.Name, (field, PageNumber));
        if (another) Warn(LayoutWarningKind.DuplicateFieldName, field, page => field is RadioButton { Value: var value }
            ? $"A radio button on page {page} has the value \"{PdfForm.Cut(value)}\", as another of the group \"{PdfForm.Cut(field.Name)}\" has, so the two are chosen together. Give each button of a group a value of its own; for one that shows in several places, add the same object again."
            : $"A form field on page {page} has the name \"{PdfForm.Cut(field.Name)}\", as another on page {Fields[field.Name].Page} has. A form has one field for a name, so what is typed into one shows in both. Give each a name of its own; for one field that shows in several places, add the same object again.");
        if (!Tagged) return;
        if (tag is not null && Artifact is null) tag.AddChild("Form").AddAnnotation(g.Page, widget);
        else FurnitureFields.Add((g.Page, widget));
    }

    /// <summary>The number of the page that is being drawn, counted through the file; the first page is 1.</summary>
    public int PageNumber;
    /// <summary>The number that page shows, which starts again with a section that says so (<see cref="Section.FirstPageNumber"/>).</summary>
    public PageNo ShownNumber;
    /// <summary>What a page count in the text of that page shows.</summary>
    public string PageCount = "";
    /// <summary>The number of pages in the file.</summary>
    public int FileCount;
    /// <summary>The numbers of the pages that bookmarks and headings are on, as a page reference shows them.</summary>
    public required Dictionary<object, PageNo> KnownPages;
    /// <summary>
    /// Set while a fragment is drawn as an artifact as a whole: "Header" or "Footer" for what is at the top and
    /// the bottom of every page, "" for a header row that is repeated on a later page. Null for content.
    /// </summary>
    public string? Artifact;
    /// <summary>"Header" or "Footer" while what is at the top or the bottom of every page is drawn, tagged or not; else null.</summary>
    public string? Furniture;
    /// <summary>
    /// Set while a header row of a table is drawn again on a later page, tagged or not. What is in it leads a link
    /// or a bookmark to the page it was drawn on first.
    /// </summary>
    public bool Repeated;
    /// <summary>
    /// What the content that is being drawn is inside of, in the words a warning uses: "a text frame" or
    /// "a cell of another table". Null for what is in the text of a section, a header or a footer itself.
    /// </summary>
    public string? Container;
    /// <summary>Where the room for the text of the section ends on the page that is being drawn.</summary>
    public double PageBottom = double.PositiveInfinity;
    /// <summary>How many footnotes were drawn.</summary>
    public int Notes;
    /// <summary>
    /// Where what is in a table row that passes the bottom of the page has to end, for a cell that puts it in the
    /// middle or at the bottom: at <see cref="PageBottom"/> in the text of a section. Infinite where nothing is moved
    /// up: in a header, a footer and a text frame, and on a page whose margins leave no room. Joined rows go by
    /// <see cref="PageBottom"/> in all of these.
    /// </summary>
    public double ContentEnd = double.PositiveInfinity;
    /// <summary>
    /// Whether a line of text that was drawn stands beneath the bottom edge of the paper, and no warning says so yet: the
    /// table row it is in gives one (<see cref="LayoutWarningKind.RowTallerThanPage"/>).
    /// </summary>
    public bool TextOffPaper;
    /// <summary>The cell that content is being cut off at, in the coordinates of the page; null where nothing is cut off.</summary>
    public PdfRect? Clip;
    /// <summary>Frames that were met while content was being cut off. They are drawn once that has ended.</summary>
    public List<FrameFragment> Deferred = new();

    // The boxes with round corners that content being drawn reaches into, from the outside in. Sides: whether it is cut off along the straight sides too.
    private (PdfRect Box, double Radius, bool Sides)[] _corners = [];

    /// <summary>Draws content that reaches into the round corners of its box. Pictures, the colors and lines of tables and the lines around paragraphs are cut off there. Text is not: none may be lost.</summary>
    public void WithCorners(PdfRect box, double radius, Action draw, bool sides = false) => DrawWithin([.. _corners, (box, radius, sides)], draw);

    /// <summary>Draws a frame, which has a place of its own on the page: the corners of what it was added to are not around it.</summary>
    public void WithoutCorners(Action draw) => DrawWithin([], draw);

    private void DrawWithin((PdfRect, double, bool)[] corners, Action draw)
    {
        var around = _corners;
        _corners = corners;
        draw();
        _corners = around;
    }

    /// <summary>Draws something that is cut off at the round corners around it.</summary>
    public static void CutAtCorners(PdfGraphics g, RenderContext? rc, Action draw)
    {
        if (rc is null or { _corners.Length: 0 }) { draw(); return; }
        g.Save();
        foreach (var (box, radius, sides) in rc._corners) g.ClipCorners(box.X, box.Y, box.Width, box.Height, radius, sides);
        draw();
        g.Restore();
    }

    /// <summary>The warnings of this run, in the order of the pages.</summary>
    public readonly List<LayoutWarning> Warnings = new();
    /// <summary>The block that each picture was drawn for first, for a warning about the picture.</summary>
    public readonly Dictionary<PdfImage, ImageBlock> Images = new();
    private readonly Dictionary<LayoutWarningKind, HashSet<object>> _warned = new();

    /// <summary>
    /// Records a warning about a part of the document, once for each kind: what is drawn again on later pages,
    /// as a header row is, is reported for the first of them. The message is given the number of the page.
    /// </summary>
    /// <param name="kind">What went wrong.</param>
    /// <param name="source">The part of the document.</param>
    /// <param name="message">Gives the message for a page.</param>
    /// <param name="once">What the warning is given once for, where that is not the part: a picture that several blocks show.</param>
    public void Warn(LayoutWarningKind kind, object source, Func<int, string> message, object? once = null)
    {
        if (!_warned.TryGetValue(kind, out var sources)) _warned[kind] = sources = new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (sources.Add(once ?? source)) Warnings.Add(new LayoutWarning(kind, message(PageNumber), PageNumber, source));
    }

    /// <summary>Whether a warning of the kind was recorded about the part of the document.</summary>
    public bool Warned(LayoutWarningKind kind, object source) => _warned.TryGetValue(kind, out var sources) && sources.Contains(source);

    /// <summary>See <see cref="LayoutContext.KeptPieces"/>.</summary>
    public Dictionary<object, KeptGroup>? KeptPieces;
    /// <summary>The number of the column of <see cref="TextColumns"/> that is drawn, or 0.</summary>
    public int Column;
    private readonly Dictionary<BlockContainer, (int Page, int Column)> _keptOn = new(ReferenceEqualityComparer.Instance);

    /// <summary>Records a warning where a piece is drawn on another page, or in another column, than the first one of the blocks that it was to stay together with.</summary>
    public void SeeKept(Fragment piece)
    {
        // Repeated header rows and what is in a header or a footer are on many pages.
        if (KeptPieces is null || Repeated || Furniture != null) return;
        foreach (object part in LayoutEngine.PiecesOf(piece))
        {
            for (var group = KeptPieces.GetValueOrDefault(part); group != null; group = group.Around)
            {
                var kept = group.Content;
                if (_keptOn.TryAdd(kept, (PageNumber, Column)) || _keptOn[kept] == (PageNumber, Column) || Warned(LayoutWarningKind.KeepTogetherDivided, kept)) continue;
                int page = _keptOn[kept].Page;
                var (parted, room) = Column > 0 ? ("columns", "column") : ("pages", "page");
                // The warnings are in the order of the pages, and this one is about where the blocks start.
                _warned.TryAdd(LayoutWarningKind.KeepTogetherDivided, new(ReferenceEqualityComparer.Instance));
                _warned[LayoutWarningKind.KeepTogetherDivided].Add(kept);
                Warnings.Insert(Warnings.FindLastIndex(before => before.PageNumber <= page) + 1, new LayoutWarning(LayoutWarningKind.KeepTogetherDivided, PdfWarningLog.Say(
                    $"The blocks that were to stay together{(kept.FirstText() is { Length: > 0 } text ? $", which begin \"{text}\"," : "")} and start on page {page} were divided between {parted}: no {room} has room for all of them with their footnotes and the heading above them, one of them starts a page, or they are in rows of a table that are divided there. Keep fewer blocks together, or give the {room} more room."), page, kept));
            }
        }
    }

    /// <summary>See <see cref="LayoutContext.LeftOut"/>.</summary>
    public Dictionary<LineFragment, List<MarkdownLeftOut>>? LeftOut;
    private HashSet<MarkdownLeftOut>? _toldOf;
    /// <summary>Gives the warnings of a line that is drawn, each once, also where the line is on every page.</summary>
    public void WarnOfLeftOut(LineFragment line)
    {
        if (!LeftOut!.TryGetValue(line, out var left)) return;
        foreach (var one in left)
            if ((_toldOf ??= new(ReferenceEqualityComparer.Instance)).Add(one)) Warnings.Add(new LayoutWarning(LayoutWarningKind.MarkdownLeftOut, one.Message, PageNumber, one.Source));
    }

    /// <summary>See <see cref="LayoutContext.CutLines"/>.</summary>
    public Dictionary<LineFragment, CutWord>? CutLines;
    private HashSet<(object, int Column, int Span)>? _cut;
    /// <summary>Whether this is the first word cut in its column that is drawn: one warning is given for a column.</summary>
    public bool IsFirstCutIn(CutColumn column) => (_cut ??= new()).Add((column.Of, column.Column, column.Span));

    /// <summary>Where a bookmark is: the paragraph links to it lead to, and another that has it too, if one has.</summary>
    public sealed class BookmarkPlace
    {
        public required object Paragraph;
        public int Page, OtherPage;
        public object? Other;
        /// <summary>The page on which a second paragraph with the bookmark was met; 0 while there is none.</summary>
        public int SecondPage;
    }
    private readonly Dictionary<string, BookmarkPlace> _bookmarks = new();
    /// <summary>The bookmarks that more than one paragraph has, in the order of the pages this was found on.</summary>
    public readonly List<(string Name, BookmarkPlace Place)> DuplicateBookmarks = new();

    /// <summary>
    /// Notes that a paragraph with a bookmark is drawn, by the rule of <see cref="Targets"/>: in the text the last one
    /// counts, and one in a header or a footer only where there is none yet. The same paragraph drawn again is no second one.
    /// </summary>
    public void NoteBookmark(string name, object paragraph)
    {
        if (!_bookmarks.TryGetValue(name, out var place))
        {
            _bookmarks[name] = new BookmarkPlace { Paragraph = paragraph, Page = PageNumber };
            return;
        }
        bool same = ReferenceEquals(place.Paragraph, paragraph);
        if (!same && place.SecondPage == 0)
        {
            place.SecondPage = PageNumber;
            DuplicateBookmarks.Add((name, place));
        }
        if (Furniture is null)
        {
            if (!same && (place.Other is null || ReferenceEquals(place.Other, paragraph))) (place.Other, place.OtherPage) = (place.Paragraph, place.Page);
            (place.Paragraph, place.Page) = (paragraph, PageNumber);
        }
        else if (!same && place.Other is null) (place.Other, place.OtherPage) = (paragraph, PageNumber);
    }

    public void AddOutline(int level, string title, PdfPage page, double top)
    {
        while (_outlineStack.Count > 0 && _outlineStack[^1].Level >= level) _outlineStack.RemoveAt(_outlineStack.Count - 1);
        var item = _outlineStack.Count > 0 ? _outlineStack[^1].Item.Add(title, page, top) : Pdf.Outline.Add(title, page, top);
        _outlineStack.Add((level, item));
    }
}

/// <summary>The tags of an item of a list or of a quotation: the L of the list, the Lbl for the marker of the innermost item, and what the blocks go into.</summary>
internal sealed record GroupTags(BlockGroup Group, PdfStructureElement? List, PdfStructureElement? Label, PdfStructureElement Content, GroupTags? Outer);

/// <summary>An indivisible piece of laid-out content: a line of text, a table row, an image.</summary>
internal abstract class Fragment
{
    /// <summary>Space above the fragment that is dropped when it lands at the top of a page.</summary>
    public double TopSpace;
    public double Height;
    /// <summary>The part of Height that is blank space below the content; it may hang off the page bottom.</summary>
    public double TrailingSpace;
    public bool IsPageBreak;
    /// <summary>The fragment wants to stay on the same page as whatever follows it.</summary>
    public bool KeepWithNext;
    /// <summary>
    /// The fragment shows no text or picture of its own (blank space, a rule, a text frame, a paragraph without text) and
    /// follows one that is kept with the next. It is kept with the next too, so that the two beside it stay together,
    /// but it never moves for that itself: it stays beneath what it follows.
    /// </summary>
    public bool Carried;
    /// <summary>Split this fragment as soon as it does not fit, instead of moving it to the next page whole.</summary>
    public bool SplitEagerly;
    /// <summary>Fragments to repeat first when this one starts a new page (table header rows).</summary>
    public List<Fragment>? RepeatOnNewPage;
    public PdfStructureElement? Tag;

    /// <summary>
    /// Whether it is, or holds in a table cell, an image that was made smaller because it was taller than a page's
    /// room. Where the fragment is as tall as that room or taller, it counts as taller than a page, which it was
    /// before the image was made smaller.
    /// </summary>
    public virtual bool MadeSmaller => false;

    /// <summary>The least height that must fit on a page for this fragment to start there.</summary>
    public virtual double MinimumHeight => Height;

    /// <summary>Whether it is a heading, or the first part of one: a paragraph with an outline level.</summary>
    public virtual bool StartsHeading => false;

    /// <summary>
    /// Height needed to start a block of text that is kept with the next, without the space above it: the whole of what the
    /// block holds, and of its last fragment the start.
    /// </summary>
    public static double StartOfKept(IReadOnlyList<Fragment> fragments, int from, int to)
    {
        double needed = 0;
        for (int i = from; i <= to; i++) needed += (i == from ? 0 : fragments[i].TopSpace) + (i < to ? fragments[i].Height : 0);
        double least = fragments[to].MinimumHeight;
        return needed + least - (least == fragments[to].Height ? fragments[to].TrailingSpace : 0);
    }

    /// <summary>
    /// Height needed to start a run of fragments on a page: everything chained by KeepWithNext plus the
    /// start of the fragment that follows the chain. That fragment, or the page break there, is the last value; it is
    /// null where the fragments end first.
    /// </summary>
    public static double LeadingKeepHeight(IReadOnlyList<Fragment> fragments, int from, out Fragment? end)
    {
        // Many headings in a cell are one run. It is not gone through again for each page.
        var (known, needed) = from == 0 && fragments is Remainder<Fragment> rest ? rest.LongRun() : default;
        for (int j = from + known; j < fragments.Count; j++)
        {
            var f = fragments[j];
            if (f.IsPageBreak) { end = f; return needed; }
            bool last = !f.KeepWithNext;
            // Asked for once: a table in a cell of a table asks for that of what it holds, and so on down.
            double least = last ? f.MinimumHeight : f.Height;
            if (last && f.RepeatOnNewPage is CarriedRows rows) least = rows.Start(f, least);
            needed += (j == from ? 0 : f.TopSpace) + (last ? least - (least == f.Height ? f.TrailingSpace : 0) : least);
            if (last) { end = f; return needed; }
        }
        end = null;
        return needed;
    }

    /// <summary>Finds the footnotes whose marks are in it, or, with start, in the part of it that <see cref="MinimumHeight"/> is the height of.</summary>
    public virtual void FindNotes(NoteFinder found, bool start) { }

    /// <summary>The same for the run of fragments that <see cref="LeadingKeepHeight"/> gives the height of.</summary>
    public static void FindNotesOfKept(IReadOnlyList<Fragment> fragments, int from, NoteFinder found)
    {
        for (int j = from; j < fragments.Count && !fragments[j].IsPageBreak; j++)
        {
            bool last = !fragments[j].KeepWithNext;
            if (last && CarriedRows.Of(fragments[j]) is { } rows && rows.NeedsRest(fragments[j]))
            {
                for (; j < fragments.Count && fragments[j] is TableRowsFragment; j++) fragments[j].FindNotes(found, start: false);
                return;
            }
            fragments[j].FindNotes(found, start: last);
            if (last) return;
        }
    }

    /// <summary>Bookmark keys this fragment carries, for page references.</summary>
    public virtual IEnumerable<object> Anchors => Array.Empty<object>();

    /// <summary>
    /// Divides the fragment so the first part is at most the given height, or returns null if it cannot. The rest is
    /// null where nothing is left once the space that ends the first part is dropped.
    /// </summary>
    public virtual (Fragment Head, Fragment? Tail)? Split(double available) => null;

    /// <summary>
    /// A height with the space above this fragment and its own height added to it. Rows joined by a cell add
    /// their heights one by one, as they did when each was a fragment of its own, so that the sum is the same
    /// to the last bit.
    /// </summary>
    public virtual double AddTo(double sum, double lead = 0) => sum + (lead + Height);

    public abstract void Draw(PdfGraphics g, double x, double y, RenderContext? rc);
}

/// <summary>Blocks that are to stay on one page, and the group that they are a part of; null where there is none.</summary>
internal sealed record KeptGroup(BlockContainer Content, KeptGroup? Around);

/// <summary>
/// A page break that is there only where less than a height is left (<see cref="PageBreak.UnlessRoomFor"/>). It needs that much to start, so
/// that a heading above it goes along, and is never placed itself.
/// </summary>
internal sealed class RoomFragment(double needed) : Fragment
{
    public override double MinimumHeight => needed;
    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc) { }
}

internal sealed class GapFragment : Fragment
{
    /// <summary>
    /// The space was asked for as endless space in a cell. Where its row is divided, the part ends with it, though
    /// it then holds nothing but space: what follows the space in the cell starts the next page.
    /// </summary>
    public bool Endless;

    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc) { }
}

/// <summary>Pieces of a header or footer beneath one another, as one that is drawn on many pages.</summary>
internal sealed class StackFragment : Fragment
{
    private readonly List<Fragment> _pieces;
    private bool _drawn;

    public StackFragment(List<Fragment> pieces)
    {
        _pieces = pieces;
        TopSpace = pieces[0].TopSpace;
        Height = pieces.Sum(piece => piece.TopSpace + piece.Height) - TopSpace;
    }

    public override IEnumerable<object> Anchors => _pieces.SelectMany(piece => piece.Anchors);

    /// <summary>The pieces, each with its place.</summary>
    public IEnumerable<(Fragment Piece, double X, double Y)> Placed(double x, double y) => TableRowsFragment.From(_pieces, 0, x, y);

    // The first time all of it is drawn, so that every warning about it is given. After that a line of text that is
    // wholly off the paper is left out: a header can be many times longer than its page. Only a line is: a table
    // row can hold a cell that reaches over the rows beneath it, or a frame, which has a place of its own on the page.
    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        double paper = g.Page.Box.Height;
        y -= TopSpace;
        for (int i = 0; i < _pieces.Count; i++)
        {
            var piece = _pieces[i];
            y += piece.TopSpace;
            if (piece is TableRowsFragment { Seen: false }) TableRowsFragment.DrawBackgrounds(TableRowsFragment.From(_pieces, i, x, y), g, rc);
            if (!_drawn || !OffThePaper(piece, y, paper)) piece.Draw(g, x, y, rc);
            y += piece.Height;
        }
        _drawn = true;
    }

    // Letters can be taller than the line they are in, where the line has an exact height: twice the size of the
    // largest font, above and beneath the line the letters stand on, is more than any of them reaches.
    private static bool OffThePaper(Fragment piece, double y, double paper)
    {
        if (piece is not LineFragment line) return false;
        double reach = 0;
        foreach (var part in line.Pieces) reach = Math.Max(reach, 2 * part.Font.Size + Math.Abs(part.Style.Rise));
        if (line.Marker is { } marker) reach = Math.Max(reach, 2 * marker.Font.Size);
        double from = Math.Min(y, y + line.Baseline - reach), to = Math.Max(y + line.Height, y + line.Baseline + reach);
        return from > paper || to < 0;
    }
}

internal sealed class RuleFragment : Fragment
{
    public required PdfPen Pen; public double Width, Offset;
    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        if (rc?.Tagged == true) g.BeginArtifact();
        RenderContext.CutAtCorners(g, rc, () => g.DrawLine(Pen, x, y + Offset, x + Width, y + Offset));
        if (rc?.Tagged == true) g.EndMarkedContent();
    }
}

/// <summary>Something that is shown as one picture: a figure for screen readers where it has a tag, and decoration where it has none.</summary>
internal abstract class PictureFragment : Fragment
{
    public double X, W, H;
    public bool Shrunk;
    /// <summary>The description is null: nobody said what the picture shows, nor, with an empty one, that it is decoration.</summary>
    public bool Unexplained;
    public override bool MadeSmaller => Shrunk;
    protected abstract void Show(PdfGraphics g, double x, double y, RenderContext? rc);
    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        // In a header row that is repeated, everything is decoration already: nothing is begun there, and nothing ended.
        bool tagged = rc?.Tagged == true && (Tag is null || rc.Artifact is null);
        if (tagged && Tag != null)
        {
            // Assistive technology uses the bounding box to locate the figure on the page.
            var box = g.Page.Box;
            double top = box.Y + box.Height;
            var layout = new PdfDictionary();
            layout.Set("O", "Layout");
            layout["BBox"] = new PdfArray(box.X + x + X, top - (y + H), box.X + x + X + W, top - y);
            Tag.OwnAttributes = layout;
            g.BeginMarkedContent(Tag);
        }
        else if (tagged) g.BeginArtifact();
        if (Unexplained && rc is { Artifact: null }) g.Page.PictureWithoutWords = true;
        Show(g, x + X, y, rc);
        if (tagged) g.EndMarkedContent();
    }
}

internal sealed class ImageFragment : PictureFragment
{
    public required PdfImage Image;
    /// <summary>It has a description, so it is no decoration.</summary>
    public bool Described;
    public required ImageBlock Block;
    protected override void Show(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        RenderContext.CutAtCorners(g, rc, () => g.Show(Image, x, y, W, H));
        rc?.Images.TryAdd(Image, Block);
        if (Image.Vector?.Warning is { } message) rc?.Warn(LayoutWarningKind.ImageIncomplete, Block, page => $"Page {page}: {message}", once: Image);
    }
}

internal sealed class ChartFragment : PictureFragment
{
    public required Chart Block;
    public required ChartArea Area;
    /// <summary>It is higher than a page and goes over several, row by row. Each part is a figure of its own.</summary>
    public bool Divided;
    public override double MinimumHeight => Divided ? _least ??= Math.Min(Height, Block.LeastPart(Area)) : Height;
    private double? _least;

    public override (Fragment Head, Fragment? Tail)? Split(double available)
    {
        if (!Divided || Block.PartIn(Area, available) is not { } part) return null;
        int next = Area.FirstRow + part.Rows;
        var rest = Area with { FirstRow = next };
        return (Of(Area with { LastRow = next - 1 }, Tag, part.Height, TopSpace, 0), Of(rest, Tag?.Parent?.AddChild("Figure"), Block.HeightIn(rest), 0, TrailingSpace));

        ChartFragment Of(ChartArea area, PdfStructureElement? tag, double height, double above, double under) =>
            new() { Block = Block, Area = area, Divided = true, SplitEagerly = true, Tag = tag, X = X, W = W, H = height, Height = height + under, TopSpace = above, TrailingSpace = under };
    }

    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        // What a part shows is known when no more is taken from it.
        if (Divided && Tag != null) (Tag.AltText, Tag.Language) = (Block.DescriptionIn(Area), Block.MarkedIn(Area.Language));
        base.Draw(g, x, y, rc);
    }

    protected override void Show(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        // The language of the tag is that of its description. The names and numbers in the drawing are in that of the document.
        string? spoken = g.IsTagged && Tag?.Language != null && !string.IsNullOrWhiteSpace(Area.Language) ? Area.Language : null;
        if (spoken != null) g.BeginLanguage(spoken);
        g.Save();
        g.Translate(x, y);
        string? message = Block.Draw(g, Area with { Height = H });
        g.Restore();
        if (spoken != null) g.EndLanguage();
        if (message != null) rc?.Warn(LayoutWarningKind.ChartIncomplete, Block, page => $"Page {page}: {message}");
        // One chart stands for all of the document.
        if (rc != null && LanguageFit.NoCultures && LanguageFit.Problem(Block, Area.Language, noCultures: true) is { } unlike)
            rc.Warn(LayoutWarningKind.LanguageMismatch, Block, page => $"Page {page}: {unlike}", once: rc);
    }
}

internal sealed class QrCodeFragment : PictureFragment
{
    public required QrCodeBlock Block;
    /// <summary>The page has no height at all for it, so it may run off the paper.</summary>
    public required bool NoRoom;
    protected override void Show(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        g.DrawCode(Block.Code, x, y, W, Block.Border);
        if ((NoRoom ? CodeSize.NoRoom("QR code", Block.Text) : CodeSize.TooSmall(Block.Code, Block.Border, W)) is { } message) rc?.Warn(LayoutWarningKind.BarcodeTooSmall, Block, page => $"Page {page}: {message}");
        if (!Block.Gs1 && rc != null && Gs1Text.Forgotten("QR code", "GS1 QR Code", Block.Text) is { } forgotten) rc.Warn(LayoutWarningKind.Gs1ContentAsText, Block, page => $"Page {page}: {forgotten}");
    }
}

internal sealed class DataMatrixFragment : PictureFragment
{
    public required DataMatrixBlock Block;
    /// <summary>The page has no height at all for it, so it may run off the paper.</summary>
    public required bool NoRoom;
    protected override void Show(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        g.DrawCode(Block.Code, x, y, W);
        if ((NoRoom ? CodeSize.NoRoom("Data Matrix", Block.Text) : CodeSize.TooSmall(Block.Code, W)) is { } message) rc?.Warn(LayoutWarningKind.BarcodeTooSmall, Block, page => $"Page {page}: {message}");
        if (!Block.Gs1 && rc != null && Gs1Text.Forgotten("Data Matrix", "GS1 DataMatrix", Block.Text) is { } forgotten) rc.Warn(LayoutWarningKind.Gs1ContentAsText, Block, page => $"Page {page}: {forgotten}");
    }
}

internal sealed class BarcodeFragment : PictureFragment
{
    public required BarcodeBlock Block;
    /// <summary>The page has no height at all for it, so it may run off the paper.</summary>
    public required bool NoRoom;
    /// <summary>The font of the value beneath the bars, or null without it.</summary>
    public required PdfFont? Font;
    protected override void Show(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        g.DrawBars(Block.Bars, x, y, W, H, Font);
        if ((NoRoom ? CodeSize.NoRoom("barcode", Block.Value) : CodeSize.TooSmall(Block.Bars, W, H, Font != null)) is { } message) rc?.Warn(LayoutWarningKind.BarcodeTooSmall, Block, page => $"Page {page}: {message}");
        if (rc != null && Gs1Text.Forgotten(Block.Bars) is { } forgotten) rc.Warn(LayoutWarningKind.Gs1ContentAsText, Block, page => $"Page {page}: {forgotten}");
    }
}

/// <summary>A positioned box. It occupies no height in the flow and draws at page coordinates fixed at layout.</summary>
internal sealed class FrameFragment : Fragment
{
    public double X, Y, W, H, Padding, Radius;
    public PdfColor? Background, BackgroundEnd;
    public PdfPen? Border;
    public List<Fragment> Children = new();
    /// <summary>The frame in the document.</summary>
    public required TextFrame Source;
    // What it is in, kept where it is drawn later than the cell it was added to.
    private string? _within;

    public override IEnumerable<object> Anchors => Children.SelectMany(c => c.Anchors);

    /// <summary>Where what it shows ends, which is beneath its bottom edge where that is more than its height has room for.</summary>
    public double ContentBottom
    {
        get
        {
            double cy = Y + Padding, bottom = cy;
            for (int i = 0; i < Children.Count; i++)
            {
                var c = Children[i];
                if (c.IsPageBreak) continue;
                if (i > 0) cy += c.TopSpace;
                cy += c.Height;
                // Blank space shows nothing that could be past the edge, and neither does a line without text.
                if (c.Height - c.TrailingSpace > 0.01 && !(c is LineFragment { Marker: null } line && line.Pieces.TrueForAll(piece => piece.IsBlank && !piece.IsTab)))
                    bottom = Math.Max(bottom, cy - c.TrailingSpace);
            }
            return bottom;
        }
    }

    /// <summary>What is in it, each with its place on the page.</summary>
    public IEnumerable<(Fragment Piece, double X, double Y)> Placed()
    {
        double y = Y + Padding;
        for (int i = 0; i < Children.Count; i++)
        {
            if (Children[i].IsPageBreak) continue;
            if (i > 0) y += Children[i].TopSpace;
            yield return (Children[i], X + LayoutEngine.SidePadding(Padding, W), y);
            y += Children[i].Height;
        }
    }

    public override void FindNotes(NoteFinder found, bool start)
    {
        found.Frames.Add(this);
        foreach (var c in Children) c.FindNotes(found, start: false);
    }

    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        // A frame is placed against the page, not in the cell it was added to. Where the content of that cell
        // is being cut off, the frame is drawn afterwards, so that it is whole.
        _within ??= rc?.Container;
        if (rc is { Clip: not null }) { rc.Deferred.Add(this); return; }
        if (Background != null || Border != null)
        {
            bool tagged = rc?.Tagged == true;
            if (tagged) g.BeginArtifact();
            g.DrawBox(Border, Background, BackgroundEnd, X, Y, W, H, Radius);
            if (tagged) g.EndMarkedContent();
        }
        string? around = rc?.Container;
        bool off = rc?.TextOffPaper == true;    // a frame has a warning of its own, and is not in the room of the row
        double end = rc?.ContentEnd ?? 0;
        if (rc != null) (rc.Container, rc.ContentEnd) = ("a text frame", double.PositiveInfinity);
        if (rc is null) DrawContent();
        else rc.WithoutCorners(() =>
        {
            if (!LayoutEngine.ReachesCorners(Padding, Radius, W, H)) { DrawContent(); return; }
            // Content that runs past the bottom edge is shown there too: what cuts it off then ends the height of the frame beneath that content,
            // so that its lower corners are clear of it.
            double past = ContentBottom - (Y + H), height = past > 0.01 ? H + past + H : H;
            // Text is drawn over the line around the frame. Pictures and the colors of tables end at its inner edge, or they would cover half of it.
            double line = Border is null ? 0 : Border.Width / 2;
            var inside = new PdfRect(X + line, Y + line, Math.Max(0, W - 2 * line), Math.Max(0, height - 2 * line));
            rc.WithCorners(inside, Math.Max(0, Math.Min(Radius, Math.Min(W, H) / 2) - line), DrawContent, sides: Border != null);
        });
        if (rc != null) (rc.Container, rc.ContentEnd, rc.TextOffPaper) = (around, end, off);
        if (rc is null) return;
        if (Source.Height != null && ContentBottom is var bottom && bottom > Y + H + 0.01) Warn(rc, Source, bottom, g.Page.Height);
        if (OffPaper.Of(this, g.Page.Width, g.Page.Height, rc.PageBottom) is { Any: true } lost) Warn(rc, lost);

        void DrawContent()
        {
            double cy = Y + Padding;
            for (int i = 0; i < Children.Count; i++)
            {
                var c = Children[i];
                if (c.IsPageBreak) continue;
                if (i > 0) cy += c.TopSpace;
                double cx = X + LayoutEngine.SidePadding(Padding, W);
                if (c is TableRowsFragment { Seen: false }) TableRowsFragment.DrawBackgrounds(TableRowsFragment.From(Children, i, cx, cy), g, rc);
                c.Draw(g, cx, cy, rc);
                cy += c.Height;
            }
        }
    }

    /// <summary>Records that the content ends at <paramref name="bottom"/>, beneath the bottom edge of the frame.</summary>
    private void Warn(RenderContext rc, TextFrame frame, double bottom, double paper)
    {
        // Rounded up, so that the height named is enough.
        double enough = Math.Ceiling((bottom - Y + Padding) * 100 - 0.0001) / 100;
        bool off = bottom > paper + 0.01;
        rc.Warn(LayoutWarningKind.TextFrameTooSmall, frame, page =>
            $"{Named(rc, page)} has a height of {RowFragment.Points(H)} points and its content needs {RowFragment.Points(enough)}, " +
            $"so the content runs past the bottom edge of the frame{(off ? " and off the page" : "")}: it is not cut off and not carried on to another page. " +
            (off ? "Shorten the content or place the frame higher; what is in the text of a section, and not in a frame, goes on to the next page."
                : $"Set {nameof(TextFrame)}.{nameof(TextFrame.Height)} to {RowFragment.Points(enough)} or more, or to null for a frame as tall as its content."));
    }

    /// <summary>Records that something in the frame is off the paper, and at which edges.</summary>
    private void Warn(RenderContext rc, OffPaper.Edges off)
    {
        // The warning about a frame that is too low says that its content runs off the page.
        if (rc.Warned(LayoutWarningKind.TextFrameTooSmall, Source)) off.Bottom = 0;
        if (!off.Any) return;
        rc.Warn(LayoutWarningKind.ContentClipped, Source, page =>
            $"{Named(rc, page)} runs {string.Join(" and ", off.Named().Select(at => $"{LayoutReport.Whole(at.Points)} {(at.Points < 1.5 ? "point" : "points")} off the {at.Edge} edge"))} of the paper, so not all of its content can be seen. Give it {string.Join(" and ", Remedies())}.");

        IEnumerable<string> Remedies()
        {
            if (off.Left > 0 && off.Right > 0) yield return $"a smaller {nameof(TextFrame.Width)}";
            else if (off.Right > 0) yield return $"a smaller {nameof(TextFrame.Left)} or {nameof(TextFrame.Width)}";
            else if (off.Left > 0) yield return $"a larger {nameof(TextFrame.Left)}";
            if (off.Top > 0 && off.Bottom > 0) yield return "less content";
            else if (off.Bottom > 0) yield return $"a smaller {nameof(TextFrame.Top)} or less content";
            else if (off.Top > 0) yield return $"a larger {nameof(TextFrame.Top)}";
        }
    }

    /// <summary>The start of a warning about this frame, enough to find it: what it is in, the page and how its text begins.</summary>
    private string Named(RenderContext rc, int page)
    {
        string where = _within switch
        {
            null => rc.Furniture switch { "Header" => "the header", "Footer" => "the footer", _ => "the text of a section" },
            "a text frame" => "another text frame",
            LayoutEngine.InBox or LayoutEngine.InColumns => _within,
            _ => "a table cell",
        };
        string text = Source.FirstText();
        return $"A text frame in {where} on page {page}" + (text.Length == 0 ? "" : $", the frame that begins \"{text}\",");
    }
}

internal class Piece
{
    public string Text = "";
    public required ResolvedStyle Style;
    public PdfFont Font = null!;
    /// <summary>
    /// For a piece of a link: what all the pieces of that link have in common, so that the tags have one element for the
    /// link wherever its lines and its formatting divide it. It is the first of the texts that follow each other with the same
    /// target and nothing shown between them, so it has the target of every piece of the link. Null for other text. Two
    /// pieces that follow each other have the same target when they have the same link, and only then.
    /// </summary>
    public Inline? LinkOf;
    /// <summary>The address that the piece is a link to; null for other text, and for a link to a place in the document.</summary>
    public string? Link => LinkOf?.Link;
    /// <summary>What the piece is a link to in the document: the name of a bookmark, or a paragraph. Null for other text.</summary>
    public object? Target => LinkOf?.Target;
    /// <summary>For the hyphen that is drawn inside a link, which is no part of the link's area: the link.</summary>
    public Inline? HyphenOf;
    public double Width, X;
    /// <summary>In a line that has text from right to left: even where the piece is shown from left to right, odd where it is not.</summary>
    public byte Level;
    public Piece At(double x)
    {
        var copy = (Piece)MemberwiseClone();
        copy.X = x;
        return copy;
    }
    /// <summary>For the marker of a list: whether it is drawn as a box, with a tick or without, as few fonts have these characters.</summary>
    public bool IsCheckbox;
    /// <summary>The kerning between this piece and the one before it in its run, in points. It is not part of <see cref="Width"/>.</summary>
    public double Kern;
    /// <summary>The letter spacing behind its last letter, which <see cref="Width"/> has in it. It is not seen where the piece ends a line, a line under text, or a band.</summary>
    public double SpaceAfterLast => IsTab ? 0 : Font.LetterSpacing;
    public bool IsSpace, IsTab;
    /// <summary>
    /// The hyphen that is drawn where a line is broken at a soft hyphen. It is a run of its own, and a reader of
    /// the file is told that it stands for the soft hyphen.
    /// </summary>
    public bool IsHyphen;
    /// <summary>
    /// For a page number in a cell of a table in the text: the number, what its page is known by in the next pass, and how
    /// many of its digits are in the pieces before this one. A number wider than its line is cut.
    /// </summary>
    public OwnPage? Number;
    public sealed record OwnPage(string Text, object Place, bool InFile, int DigitsBefore = 0);
    /// <summary>A part of a page number with a prefix, or in roman numbers or letters: shortened it would be another number.</summary>
    public bool OfNumber;
    /// <summary>A line may break after this piece, at a place inside a word (rules 2 to 5 of the guide).</summary>
    public bool BreakAfter;
    /// <summary>The place after it was found by hyphenation patterns: it counts as one after a soft hyphen that is not in the text.</summary>
    public bool Hyphenated;
    public TabLeader Leader;

    /// <summary>Whether the line breaks after this piece at a soft hyphen, if it breaks there: a hyphen is drawn then.</summary>
    public bool EndsWithSoftHyphen => BreakAfter && (Hyphenated || Text.Length > 0 && Text[^1] == LineBreaks.SoftHyphen);

    /// <summary>
    /// Whether this piece is in one run with the piece before it on its line: the two have the same formatting,
    /// link and target, and neither is a tab or a hyphen drawn at a soft hyphen. A run is drawn as one string, so
    /// it is as wide as that string is with its kerning. Fitting, placing and drawing all go by this one rule. (A
    /// paragraph makes one font object for each run of pieces in one style, so two pieces that share theirs need
    /// no comparing.)
    /// </summary>
    public bool Joins(Piece before) =>
        !IsTab && !before.IsTab && !IsHyphen && Level == before.Level && (ReferenceEquals(Font, before.Font) || Style == before.Style) && ReferenceEquals(LinkOf, before.LinkOf);

    /// <summary>
    /// Whether a tab or text is underlined in one stroke with this piece: the two lines are in the same place and look
    /// the same. On a line that is raised or lowered as a whole they are where the letters are.
    /// </summary>
    public bool UnderlinedWith(Piece other, bool allMoved) =>
        Level == other.Level && Style.Underline && other.Style.Underline && Style.Size == other.Style.Size && Style.Color == other.Style.Color && (!allMoved || Style.Shift == other.Style.Shift);

    /// <summary>Whether it shows nothing by itself: a space or a tab, whatever leader that has, and no form field.</summary>
    public bool IsBlank => string.IsNullOrWhiteSpace(Text) && this is not FieldPiece;

    public Piece Copy() => (Piece)MemberwiseClone();

    /// <summary>A copy of a page number that shows another one.</summary>
    public Piece WithPageNumber(PageNo page)
    {
        var copy = Copy();
        copy.Text = Font.Face.Joined(page.Text(Number!.InFile));
        copy.Width = Font.MeasureWidth(copy.Text);
        return copy;
    }

    /// <summary>The first character of a text that a face draws, or the last one; -1 where none of it is. A font kerns between these.</summary>
    public static int Drawn(PdfFontFace face, ReadOnlySpan<char> text, bool last)
    {
        // Most text starts and ends with a letter, a digit or a mark of ASCII.
        if (text.Length > 0 && (last ? text[^1] : text[0]) is >= ' ' and < '\u007F' and var plain) return plain;
        var rest = text;
        while (rest.Length > 0)
        {
            Rune rune;
            int length;
            if (last) { Rune.DecodeLastFromUtf16(rest, out rune, out length); rest = rest[..^length]; }
            else { Rune.DecodeFromUtf16(rest, out rune, out length); rest = rest[length..]; }
            int codePoint = face.Printable(rune.Value);
            if (codePoint >= 0) return codePoint;
        }
        return -1;
    }
}

/// <summary>The "…" at the end of a text that has more than its most lines. A reader of the file is given what was left out in its place.</summary>
internal sealed class ShortenedPiece : Piece
{
    /// <summary>What was left out. It is asked for its text when it is drawn: a page count in it is known only then.</summary>
    public required List<Piece> LeftOut;
    public required Paragraph Of;
    public string Actual => string.Concat(LeftOut.Where(static pc => !pc.IsHyphen).Select(static pc => pc.IsTab ? " " : pc.Text)).TrimEnd();
}

/// <summary>
/// A form field in a line. It is a class of its own, as most pieces are text and there are very many. It is in no run with what is beside it:
/// <see cref="Piece.LinkOf"/> is its own inline, which no other piece has.
/// </summary>
internal sealed class FieldPiece : Piece
{
    /// <summary>The least space above and beneath a field in its line, so that the borders of two that are beneath one another stay apart.</summary>
    public const double Apart = 1.5;

    public required FormField Field;
    /// <summary>Its height, how much of that is beneath the line the text stands on, and the room to the text after it, which is part of its width.</summary>
    public double Height, Below, Gap;
    /// <summary>Where the text stands in the field.</summary>
    public TextAlignment Alignment;
    /// <summary>What a screen reader says of the field, and of a radio button beside that of its group. Null where nothing says it.</summary>
    public string? Says, OfButton;
    /// <summary>Whether it takes what is left of the line, with the others that do.</summary>
    public bool Stretches => Field is { IsButton: false, Width: null };
}

/// <summary>
/// The lines of a paragraph in a cell of a table that shows the number of its page. A row is laid out once and may be
/// drawn on many pages, as a header row is, so each line is asked for as it is on the page it is drawn on.
/// </summary>
internal sealed class NumberedParagraph
{
    private readonly List<(List<Piece> Pieces, double SpaceExtra)> _lines;
    private readonly Func<PageNo, List<LineFragment>> _layOut;
    private readonly TextAlignment _align;
    private List<LineFragment> _again = new();
    private PageNo _page;
    // How many lines may still be laid out again. All lines of the paragraph are, for each page it is drawn on, so a
    // long one that has many pages would take a time that grows with the square of its length.
    private long _left;

    public NumberedParagraph(List<LineFragment> lines, Func<PageNo, List<LineFragment>> layOut, TextAlignment align = TextAlignment.Left)
    {
        _align = align;
        _lines = lines.ConvertAll(line => (line.Pieces, line.SpaceExtra));
        _layOut = layOut;
        _left = 10L * lines.Count + 10_000;
    }

    /// <summary>
    /// A line with the number of the given page. Where that is not the one it was laid out with, the line is as it is
    /// in the paragraph laid out for that page, so that what is beside the number is in its place. Where the lines
    /// would be broken elsewhere, the line keeps its text and its places and has the number in them: the lines beside
    /// it may be on another page, and no word may be in two of them or in none. What is beside a number that is wider than the one
    /// before makes room for it. So it does where the paragraph was laid
    /// out again for so many pages that its lines come to ten times their number and 10,000 more.
    /// </summary>
    public (List<Piece> Pieces, double SpaceExtra) LineOn(PageNo page, int index)
    {
        var line = On(page, index);
        // A number that is wider than its line is cut, and its rest is on the next line. Where a page ends between the two, the rest shows the
        // number that its start shows, as the line above was drawn: it is one number, that of the page it starts on.
        if (index > 0 && _drawnFor != null && _drawnFor[index - 1] is { } above && above != page && (StartsWithRest(line.Pieces) || StartsWithRest(_lines[index].Pieces)))
        {
            line = On(above, index);
            // Another number that starts in this line is that of its own page. Not where it is cut too: its rest in the next line follows it.
            if (line.Pieces.Exists(static piece => piece.Number is { DigitsBefore: 0 }) && line.Pieces.TrueForAll(static piece => piece.Number is not { DigitsBefore: 0 } || piece.Text == piece.Font.Face.Joined(piece.Number.Text)))
                line = (line.Pieces.ConvertAll(piece => piece.Number is { DigitsBefore: 0 } ? piece.WithPageNumber(page) : piece), line.SpaceExtra);
            else page = above;
        }
        if (_drawnFor != null || line.Pieces.Exists(static piece => piece.Number != null) && index + 1 < _lines.Count) (_drawnFor ??= new PageNo?[_lines.Count])[index] = page;
        return line;
    }

    // The page that each line was drawn for last; null while no line that another follows has been drawn.
    private PageNo?[]? _drawnFor;
    // Whether what the lines were laid out to again has the same text beside the numbers in every line.
    private bool _sameLines;

    private static bool StartsWithRest(List<Piece> pieces) => pieces.Find(static piece => piece.Number != null) is { Number.DigitsBefore: > 0 };
    private static bool HasRest(List<Piece> pieces) => pieces.Exists(static piece => piece.Number is { DigitsBefore: > 0 });

    private (List<Piece> Pieces, double SpaceExtra) On(PageNo page, int index)
    {
        var line = _lines[index];
        if (line.Pieces.TrueForAll(piece => piece.Number is null || piece.Number.Text == page.Text(piece.Number.InFile))) return line;
        if (_page != page && _left >= _lines.Count)
        {
            (_again, _page) = (_layOut(page), page);
            _left -= Math.Max(_again.Count, _lines.Count);
            // The parts of a number that is cut are in two lines: both are taken from the same layout, or neither.
            _sameLines = _again.Count == _lines.Count && (!_again.Exists(static again => HasRest(again.Pieces)) && !_lines.Exists(static before => HasRest(before.Pieces))
                || Enumerable.Range(0, _lines.Count).All(k => TextBeside(_again[k].Pieces) == TextBeside(_lines[k].Pieces)));
        }
        if (_page == page && _sameLines && TextBeside(_again[index].Pieces) == TextBeside(line.Pieces)) return (_again[index].Pieces, _again[index].SpaceExtra);
        // The first piece of a number that was cut has all of it.
        var pieces = line.Pieces.FindAll(static piece => piece.Number is null or { DigitsBefore: 0 });
        // Most often the line was laid out for the widest number. Not in a document whose page numbers never settle.
        if (!pieces.Exists(piece => piece.Number != null && piece.WithPageNumber(page).Width > piece.Width)) return (WithNumber(pieces, page), line.SpaceExtra);
        pieces = pieces.ConvertAll(static piece => piece.Copy());
        return (pieces, OwnPageNumbers.Write(pieces, line.SpaceExtra, page, _align, atStops: null));
    }

    /// <summary>The pieces of a line with the number of a page in them, each where it was.</summary>
    private static List<Piece> WithNumber(List<Piece> pieces, PageNo page) =>
        pieces.ConvertAll(piece => piece.Number is null ? piece : piece.WithPageNumber(page));

    // The text of a line with one mark for each page number that starts on it.
    internal static string TextBeside(List<Piece> pieces) =>
        string.Concat(pieces.Select(piece => piece.Number is null ? piece.Text : piece.Number.DigitsBefore == 0 ? "\0" : ""));
}

internal sealed partial class LineFragment : Fragment
{
    public List<Piece> Pieces = new();
    public double Baseline;
    /// <summary>
    /// In a justified line, what each of its spaces is wider by, in points; 0 in every other line. The spaces
    /// the line starts with are not made wider.
    /// </summary>
    public double SpaceExtra;
    public bool Justified => SpaceExtra != 0;
    /// <summary>Whether the line ends with a hyphen that is drawn where a word is divided, and whether hyphenation patterns divided it there.</summary>
    public bool EndsWithHyphen => Pieces is [.., { IsHyphen: true }] and not [.., ShortenedPiece];
    public bool EndsHyphenated => Pieces is [.., { Hyphenated: true }, { IsHyphen: true }] and not [.., ShortenedPiece];
    /// <summary>
    /// Whether the text goes on in the next line with another word: the line is broken at spaces, at a tab or by the
    /// program. It is not where it is broken inside a word, nor is the last line. The tags say so with a space.
    /// </summary>
    public bool EndsWord;
    /// <summary>For a line in a cell that shows the number of its page: what is on it on a given page (<see cref="NumberedParagraph"/>).</summary>
    public Func<PageNo, (List<Piece> Pieces, double SpaceExtra)>? OnPage;
    public Piece? Marker;
    public PdfStructureElement? MarkerTag;
    /// <summary>The line holds the marker of a list and nothing else: the text had no room beside it, and starts on the next line.</summary>
    public bool MarkerAlone;
    public List<object>? AnchorKeys;
    public (int Level, Paragraph Heading)? Outline;
    public override bool StartsHeading => Outline != null;
    /// <summary>
    /// How far above the line a link or a bookmark to it leads: to the top of the box, for the first line of a
    /// paragraph with a border line above it.
    /// </summary>
    public double TargetAbove;

    /// <summary>Whether all of the line is raised or lowered: the line has no other place then than that of its letters.</summary>
    public bool MovedAsAWhole => Pieces.Count > 0 && Pieces.TrueForAll(piece => piece.Style.Shift != 0);

    public override IEnumerable<object> Anchors => AnchorKeys ?? (IEnumerable<object>)Array.Empty<object>();
    public override void FindNotes(NoteFinder found, bool start) => found.Look(this);

    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        if (rc != null && OnPage != null) (Pieces, SpaceExtra) = OnPage(rc.ShownNumber);
        if (!Turned) { DrawPieces(g, x, y, rc); return; }
        var read = Pieces;
        Pieces = AsSeen();
        DrawPieces(g, x, y, rc);
        Pieces = read;
    }

    private void DrawPieces(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        if (rc != null)
        {
            if (rc.LeftOut != null) rc.WarnOfLeftOut(this);
            if (!rc.TextOffPaper && rc.Clip is null && y + Baseline > g.Page.Height + 0.01)
                rc.TextOffPaper = Marker != null || Pieces.Exists(piece => !piece.IsBlank);
            if (AnchorKeys != null && !rc.Repeated) foreach (var key in AnchorKeys)
            {
                // A header or a footer is drawn on every page: its bookmark is on the first, unless the text has it too.
                if (rc.Furniture is null) rc.Targets[key] = (g.Page, y - TargetAbove);
                else rc.Targets.TryAdd(key, (g.Page, y - TargetAbove));
            }
            // The paragraph itself is the first key, and its bookmark the second.
            if (AnchorKeys is [var paragraph, string name] && !rc.Repeated) rc.NoteBookmark(name, paragraph);
            // What is on every page is not a place in the document: a heading there is no bookmark.
            if (Outline is { } o && rc.Furniture is null && !rc.Repeated) rc.AddOutline(o.Level, PdfFontFace.WithoutSteering(o.Heading.TitleText(rc.ShownNumber, rc.PageCount, rc.FileCount, rc.KnownPages)), g.Page, Math.Max(0, y - TargetAbove - 4));
        }
        // What goes with the letters is where they are: the strokes under them, the dots of a tab and the marker of a list.
        bool allMoved = MovedAsAWhole;
        if (Marker != null)
        {
            double markerX = x + PlacedMarker!.X, markerY = y + Baseline - (allMoved ? Pieces[0].Style.Rise : 0);
            if (Marker.IsCheckbox) g.DrawCheckbox(Marker.Text, Marker.Text == Paragraph.Checked, Marker.Font, Marker.Style.Color, markerX, markerY, Marker.Width, MarkerTag ?? Tag);
            else
            {
                g.Tag(MarkerTag ?? Tag);
                if (FromRight) g.DrawInOrder(Marker.Text, Marker.Font, Marker.Style.Color, markerX, markerY, 1);
                else g.DrawString(Marker.Text, Marker.Font, Marker.Style.Color, markerX, markerY);
            }
        }
        bool tagged = rc?.Tagged == true;
        bool struck = false;
        int highlighted = 0;        // the pieces before this one have their highlight
        // The underline that is being drawn: one stroke under all that is underlined alike with no gap between,
        // text and tabs. It waits for the first text it is under and is drawn in the content of that text.
        (PdfPen Pen, double From, double To, double At, bool HasText)? under = null;
        int underlined = 0;         // the pieces before this one have their underline, or it waits
        bool leading = Justified;   // still among the spaces the line starts with, which justifying leaves as they are
        int i = 0;
        // What takes the text out of a page goes by the order it is drawn in, and expects it from the left; what reads it aloud goes by the tags. So the
        // parts of such a line are tagged in the order they are read in, and put on the page from the left.
        List<(int At, double Left)>? parts = Turned && Pieces.Exists(piece => piece.Level != Pieces[0].Level) ? [] : null;
        if (parts != null)
            for (int k = 0; k < Pieces.Count;) if (Pieces[k].Style.Extras is { Highlight: not null }) highlighted = k = DrawHighlight(g, k, x, y, tagged); else k++;
        if (parts != null) highlighted = Pieces.Count;
        (int Text, int Tab, bool Space) nextText = (-1, -1, false);
        while (i < Pieces.Count)
        {
            parts?.Add((g.StartPart(), Pieces[i].X));
            var first = Pieces[i];
            struck |= !first.IsTab && first.Style.Extras is { Strikethrough: true };
            if (first.Style.Extras is { Highlight: not null } && i >= highlighted) highlighted = DrawHighlight(g, i, x, y, tagged);
            if (first.Style.Underline && i >= underlined)
            {
                double length = 0, t = Math.Max(0.5, first.Style.Size / 18);
                bool hasText = false;
                for (underlined = i; underlined < Pieces.Count && Pieces[underlined].UnderlinedWith(first, allMoved); underlined++)
                {
                    length += Pieces[underlined].Kern + Pieces[underlined].Width;
                    hasText |= !Pieces[underlined].IsTab;
                }
                length -= Pieces[underlined - 1].SpaceAfterLast;
                double at = y + Baseline - (allMoved ? first.Style.Rise : 0) + t * 1.5;
                double starts = x + LeftOf(i, underlined);
                under = (new PdfPen(first.Style.Color, t), starts, starts + length, at, hasText);
            }
            if (first.IsTab)
            {
                // Leader dots are decoration, and so is a line under tabs alone: both stay out of the text that
                // screen readers speak.
                bool line = under is { HasText: false };
                if (first.Leader != TabLeader.None || line)
                {
                    if (tagged) g.BeginArtifact();
                    DrawLeader(g, first, x, y - (allMoved ? first.Style.Rise : 0));
                    if (line) g.DrawLine(under!.Value.Pen, under.Value.From, under.Value.At, under.Value.To, under.Value.At);
                    if (line) under = null;
                    if (tagged) g.EndMarkedContent();
                }
                i++;
                continue;
            }
            if (first is FieldPiece field)
            {
                // The text after the field is read after it, so it is not in the marked content of the text before.
                g.CloseTag();
                rc?.PlaceField(g, new PdfRect(x + field.X + (FromRight ? field.Gap : 0), y + Baseline + field.Below - field.Height, field.Width - field.Gap, field.Height), field, Tag);
                i++;
                continue;
            }
            if (first is ShortenedPiece end)
            {
                g.Tag(Tag);
                if (rc != null) foreach (var pc in end.LeftOut) if (pc.Target != null) rc.PendingLinks.Add((null, pc.Target, rc.PageNumber));
                g.DrawReplacedString(end.Text, end.Actual, end.Font, end.Style.Color, x + end.X, y + Baseline);
                rc?.Warn(LayoutWarningKind.TextShortened, end.Of, page =>
                    $"The text on page {page} that begins \"{PdfForm.Cut(end.Of.PlainText)}\" has more lines than it may have, so it was shortened and ends with \"{end.Text}\", though all of it is still in the file. Give it more {nameof(Paragraph.MaxLines)}, more width or a smaller size to show all of it.");
                i++;
                continue;
            }
            if (first.IsHyphen)
            {
                // The hyphen at a soft hyphen where the line breaks: in the content of its paragraph, read as the
                // soft hyphen. Inside a link it is content of the link's element, where it is in the text, and not part of the link's area.
                var ofLink = tagged && Tag != null && first.HyphenOf != null ? rc!.LinkTag(Tag, first.HyphenOf, make: false) : null;
                // So it is where the word is in another language than its paragraph.
                if (tagged && first.Style.Extras?.Language is { } divided) ofLink = (ofLink ?? Tag)?.ForWordsIn(divided);
                g.Tag(ofLink is null ? Tag : null);
                if (ofLink is null) g.DrawReplacedString(first.Text, LineBreaks.SoftHyphen.ToString(), first.Font, first.Style.Color, x + first.X, y + Baseline - first.Style.Rise);
                else g.DrawReplacedString(first.Text, LineBreaks.SoftHyphen.ToString(), first.Font, first.Style.Color, x + first.X, y + Baseline - first.Style.Rise, ofLink);
                i++;
                continue;
            }
            var sb = new StringBuilder(first.Text);
            double width = first.Width;
            int j = i + 1;
            // The pieces of a run are drawn as one string, so a line is usually a single text operation.
            for (; j < Pieces.Count && Pieces[j].Joins(Pieces[j - 1]); j++)
            {
                sb.Append(Pieces[j].Text);
                width += Pieces[j].Kern + Pieces[j].Width;
            }
            // How many characters of the run are spaces that the line starts with.
            int kept = 0;
            for (int k = i; leading && k < j; k++)
            {
                if (Pieces[k].IsSpace) kept += Pieces[k].Text.Length;
                else leading = false;
            }
            string text = sb.ToString();
            double runs = width;
            bool isLink = first.Link != null || first.Target != null;
            // A link has one area for all that is next to one another in it and differs only in the font that has the characters.
            int linkEnd = isLink && first.Style.Font.IsDivided ? EndAcrossFonts(i, j) : j;
            if (linkEnd < j) isLink = false;
            else if (linkEnd > j) width += WidthOf(j, linkEnd);
            double left = LeftOf(i, j);
            var area = new PdfRect(x + LeftOf(i, linkEnd > j ? linkEnd : j), y, width, Height - TrailingSpace);
            // An exact line height that is less than the size of the text, or so much less than that of larger text beside it
            // that this text stands beneath the line: the area is that of the letters, which reach over the line.
            double stands = y + Baseline - first.Style.Rise;
            if (isLink && (area.Height < first.Font.Size || stands > area.Bottom))
            {
                double above = Math.Min(y, stands - first.Font.Ascent);
                area = new PdfRect(area.X, above, width, Math.Max(y + area.Height, stands + first.Font.Descent) - above);
            }
            // Where the content of a cell is cut off, a link is active only on the part of its text that is shown.
            if (isLink && rc?.Clip is { } clip)
            {
                area = RowFragment.Common(area, clip);
                if (area.Width <= 0.01 || area.Height <= 0.01) isLink = false; // or as little as sums differ by
            }
            // Nothing of a link that is blank here is shown: a space where the line was broken, for example. An area for
            // it would have no words to describe it.
            string label = isLink ? PdfFontFace.WithoutSteering(linkEnd == j ? text : text + TextOf(j, linkEnd)).Trim() : "";
            isLink = label.Length > 0;
            // A link gets its own structure element so the annotation can be tied to its text: one for the whole link, with the
            // text and the area of each line and each formatting it has (ISO 14289-1, 7.18.5). What is blank of a link that
            // has begun is content of that element too, so that it is read where it is.
            PdfStructureElement? linkTag = Tag != null && tagged && first.LinkOf != null ? rc!.LinkTag(Tag, first.LinkOf, isLink) : null;
            var into = linkTag ?? Tag;
            g.Tag(tagged && first.Style.Extras?.Language is { } spoken ? into?.ForWordsIn(spoken) : into);
            // The space that the line is broken at, or that a tab stands for, behind the last letter: a reader that goes by the
            // tags sees neither the end of a line nor the gap of a tab (ISO 32000-1, 14.8.2.5). It has no part in the layout and shows nothing.
            bool addSpace = g.IsTagged && WordEndsBefore(j, ref nextText) && Piece.Drawn(first.Font.Face, text, last: true) is not (' ' or -1) && first.Font.Face.Has(' ');
            if (addSpace && first.Level % 2 == 0) text += " ";
            // Measured as it is drawn: each piece was joined when it was made.
            if (first.Level % 2 == 1) g.DrawRightToLeft(text, first.Font, first.Style.Color, x + left, y + Baseline - first.Style.Rise, runs, SpaceExtra, kept, addSpace);
            else g.DrawSpacedString(text, first.Font, first.Style.Color, x + left, y + Baseline - first.Style.Rise, SpaceExtra, kept, i > 0 && Pieces[i - 1] is { IsTab: false, IsSpace: false }, addSpace);
            if (under is { } stroke)
            {
                g.DrawLine(stroke.Pen, stroke.From, stroke.At, stroke.To, stroke.At);
                under = null;
            }
            if (isLink)
            {
                PdfRef? annot = null;
                if (first.Link != null) annot = g.Page.AddUriLink(area, first.Link, label);
                else if (rc != null)
                {
                    var pending = g.Page.AddPageLink(area, label);
                    rc.PendingLinks.Add((pending, first.Target!, rc.PageNumber));
                    annot = pending.Annot;
                }
                if (annot != null && linkTag != null) linkTag.AddAnnotation(g.Page, annot);
                else if (annot != null && tagged && (rc!.Furniture != null || rc.Repeated)) rc.FurnitureLinks.Add(((first.Link, first.Target, first.LinkOf!.Text), g.Page, annot));
            }
            i = j;
        }
        if (parts != null) g.PutInOrder(parts);
        if (struck) DrawStrikes(g, x, y, tagged);
    }

    // The color behind the pieces from this one on that have the same, as one band: as high as the lines of its fonts, and within this line, so
    // that it hides nothing of the line above. It is decoration. Returns the piece after the last of them.
    private int DrawHighlight(PdfGraphics g, int from, double x, double y, bool tagged)
    {
        var color = Pieces[from].Style.Extras!.Highlight;
        double top = double.PositiveInfinity, bottom = double.NegativeInfinity;
        int to = from;
        for (; to < Pieces.Count && Pieces[to].Style.Extras is { } extras && extras.Highlight == color && Pieces[to].Level == Pieces[from].Level; to++)
        {
            var font = Pieces[to].Font;
            double at = y + Baseline - Pieces[to].Style.Rise, gap = Math.Max(0, font.LineHeight - font.Ascent - font.Descent) / 2;
            (top, bottom) = (Math.Min(top, at - font.Ascent - gap), Math.Max(bottom, at + font.Descent + gap));
        }
        (top, bottom) = (Math.Max(top, y), Math.Min(bottom, y + Height - TrailingSpace));
        double left = LeftOf(from, to), width = (Pieces[from].Level % 2 == 0 ? Pieces[to - 1].X + Pieces[to - 1].Width - Pieces[to - 1].SpaceAfterLast : Pieces[from].X + Pieces[from].Width) - left;
        if (width <= 0 || bottom <= top) return to;
        if (tagged) g.BeginArtifact();
        g.DrawRectangle(null, color, x + left, top, width, bottom - top);
        if (tagged) g.EndMarkedContent();
        return to;
    }

    // The lines through the text, each through the middle of its own letters: where the size, the color or the place of the letters changes, another starts.
    private void DrawStrikes(PdfGraphics g, double x, double y, bool tagged)
    {
        if (tagged) g.BeginArtifact();
        for (int i = 0; i < Pieces.Count;)
        {
            int from = i++;
            var style = Pieces[from].Style;
            if (style.Extras is not { Strikethrough: true }) continue;
            while (i < Pieces.Count && Pieces[i].Style is var next && next.Extras is { Strikethrough: true } && next.Size == style.Size && next.Color == style.Color && next.Shift == style.Shift && Pieces[i].Level == Pieces[from].Level) i++;
            // Not through tabs alone, and not past the text.
            int last = i - 1;
            while (from <= last && Pieces[from].IsTab) from++;
            while (last >= from && Pieces[last].IsTab) last--;
            if (last < from) continue;
            double size = Pieces[from].Font.Size, at = y + Baseline - style.Rise - size * 0.3;
            var (leftmost, rightmost) = Pieces[from].Level % 2 == 0 ? (Pieces[from], Pieces[last]) : (Pieces[last], Pieces[from]);
            g.DrawLine(new PdfPen(style.Color, Math.Max(0.5, size / 18)), x + leftmost.X, at, x + rightmost.X + rightmost.Width - rightmost.SpaceAfterLast, at);
        }
        if (tagged) g.EndMarkedContent();
    }

    /// <summary>
    /// For the run from <paramref name="from"/> up to <paramref name="to"/>, which is in a link and may be next to a run that differs from it
    /// only in that another font has its characters: where the last of these ends, or -1 when it is not the first of them.
    /// </summary>
    private int EndAcrossFonts(int from, int to)
    {
        if (from > 0 && Follows(from)) return -1;
        while (to < Pieces.Count && Follows(to)) to++;
        return to;

        bool Follows(int k)
        {
            Piece piece = Pieces[k], before = Pieces[k - 1];
            PdfFontFamily asked = Asked(piece), askedBefore = Asked(before);
            return !piece.IsTab && !piece.IsHyphen && ReferenceEquals(piece.LinkOf, before.LinkOf) && ReferenceEquals(asked, askedBefore)
                && piece.Style with { Font = asked } == before.Style with { Font = asked };
        }
        static PdfFontFamily Asked(Piece piece) => piece.Style.Font.Asked ?? piece.Style.Font;
    }

    private double WidthOf(int from, int to) => Pieces.Skip(from).Take(to - from).Sum(piece => piece.Kern + piece.Width);
    private string TextOf(int from, int to) => string.Concat(Pieces.Skip(from).Take(to - from).Select(piece => piece.Text));

    /// <summary>
    /// Whether nothing drawn says that a word ends before the piece at <paramref name="next"/>: there the line ends between two
    /// words, or there are tabs, and the text after them does not start with a space of its own.
    /// </summary>
    /// <param name="next">The piece.</param>
    /// <param name="found">What was found for a piece before it, so that pieces which draw nothing are walked over once: where the next text is, and the last tab before it.</param>
    private bool WordEndsBefore(int next, ref (int Text, int Tab, bool Space) found)
    {
        if (found.Text < next)
        {
            found = (next, -1, false);
            for (; found.Text < Pieces.Count; found.Text++)
            {
                var piece = Pieces[found.Text];
                if (piece.IsTab) found.Tab = found.Text;
                else if (Piece.Drawn(piece.Font.Face, piece.Text, last: false) is var drawn and not -1) { found.Space = drawn == ' '; break; }
            }
        }
        return found.Text == Pieces.Count ? EndsWord : found.Tab >= next && !found.Space;
    }

    /// <summary>
    /// The narrowest dot a leader is drawn with, in points. The dots of text this small cannot be seen, and there would
    /// be more of them than memory holds: a leader of 400 points in text of a thousandth of a point is 900,000 dots.
    /// </summary>
    internal const double NarrowestLeaderDot = 0.05;

    /// <summary>
    /// The most dots of one leader. Only a page far wider than any real one comes to more: the dots nearest the text
    /// after the tab are drawn, and the start of the leader is left empty. A leader is one text operation, but it
    /// holds the code of the dot once for each dot, one character of page content in a standard font and four in
    /// another: this is what bounds it. On a page a million points wide a leader at 11 points would otherwise have
    /// 200,000 dots, and a contents list of 200 entries took 213 MB to lay out instead of 10.
    /// </summary>
    internal const int MostLeaderDots = 2000;

    private void DrawLeader(PdfGraphics g, Piece tab, double x, double y)
    {
        if (tab.Leader != TabLeader.Dots) return;
        var font = tab.Font.Fallback is null ? tab.Font : tab.Font.Parts(".").First().Font;
        double width = font.MeasureWidth(".");
        if (!(width >= NarrowestLeaderDot)) return;
        double dot = width * 1.6;
        // Snap dots to a fixed grid so leaders on consecutive lines line up.
        double start = Math.Ceiling((tab.X + 2) / dot) * dot, end = tab.X + tab.Width - 2;
        // The dots that fit, each ending at most 0.01 points after the end.
        double fit = Math.Floor((end + 0.01 - start) / dot);
        if (!(fit >= 1)) return;
        if (fit > MostLeaderDots) start += (fit - MostLeaderDots) * dot;
        g.DrawRow('.', (int)Math.Min(fit, MostLeaderDots), dot, font, tab.Style.Color, x + start, y + Baseline);
    }
}

/// <summary>
/// The lines of a paragraph that has borders, with the border lines around them, or the part of such a
/// paragraph that is on one page. A paragraph of more lines than one that is kept with the next block is one of
/// these too, without border lines. The top line is drawn only on the part that starts the paragraph and the
/// bottom line only on the part that ends it; the left and right lines are drawn beside every part.
/// </summary>
internal sealed class BorderedParagraphFragment : Fragment
{
    /// <summary>The lines: a list, or a <see cref="Remainder{T}"/> of one after a page break.</summary>
    public required IReadOnlyList<LineFragment> Lines;
    /// <summary>The pen of each side of the paragraph; null where it has no line.</summary>
    public PdfPen? Left, Top, Right, Bottom;
    /// <summary>The left edge of the box, measured from where the fragment is drawn, and its width.</summary>
    public double BoxX, BoxWidth;
    /// <summary>The room the top line and the bottom line take, each with its padding.</summary>
    public double TopInset, BottomInset;
    /// <summary>Space under the paragraph, outside its bottom line.</summary>
    public double SpaceAfter;
    /// <summary>Whether this part holds the first line of the paragraph, and whether it holds the last.</summary>
    public bool StartsParagraph = true, EndsParagraph = true;
    /// <summary>Keeps two lines together at either end of a paragraph that is divided between pages.</summary>
    public bool WidowControl;
    /// <summary>Whether no page is to end inside a word that hyphenation patterns divided. In a cell it can.</summary>
    public bool KeepsWordsWhole;
    /// <summary>Whether it is in <see cref="TextColumns"/>, where the lines that must stay together do so as on a page. In a cell a line can be alone.</summary>
    public bool InColumns;
    /// <summary>How many lines in a row are kept with the next one for that.</summary>
    public const int MostKeptWhole = 3;

    public BorderedParagraphFragment() => SplitEagerly = true;

    public override bool StartsHeading => Lines.Count > 0 && Lines[0].StartsHeading;

    private PdfPen? TopPen => StartsParagraph ? Top : null;
    private PdfPen? BottomPen => EndsParagraph ? Bottom : null;
    /// <summary>Whether this part has a border line.</summary>
    public bool HasBorder => (Left ?? Right ?? TopPen ?? BottomPen) != null;
    /// <summary>The border lines this part has.</summary>
    public Borders Shown => new() { Left = Left, Top = TopPen, Right = Right, Bottom = BottomPen };
    private double TopRoom => StartsParagraph ? TopInset : 0;
    private double BottomRoom => EndsParagraph ? BottomInset : 0;

    /// <summary>The fewest lines that may be left on the page where this part starts, and on the one after it.</summary>
    // A marker whose text starts on the next line is kept with that line, which its line says.
    private int LeastBefore
    {
        get
        {
            int least = StartsParagraph && (WidowControl || Lines.Count > 1 && Lines[0].KeepWithNext) ? 2 : 1;
            if (KeepsWordsWhole) for (int n = 0; n < MostKeptWhole && least < Lines.Count && Lines[least - 1].EndsHyphenated; n++) least++;
            return least;
        }
    }
    private int LeastAfter => WidowControl && EndsParagraph ? 2 : 1;

    public override IEnumerable<object> Anchors => Lines.SelectMany(line => line.Anchors);

    /// <summary>How far beneath the top of the part its last line starts.</summary>
    public double LastLineTop => Lines.Count == 0 ? 0 : TopRoom + HeightOfLines(0) - Lines[^1].Height;

    /// <summary>The lines, each with its top.</summary>
    public IEnumerable<(LineFragment Line, double Top)> Placed(double y)
    {
        y += TopRoom;
        foreach (var line in Lines)
        {
            yield return (line, y);
            y += line.Height;
        }
    }

    private double HeightOfLines(double sum)
    {
        if (Lines is Remainder<LineFragment> { IsLong: true } rest) return sum + rest.HeightOfLong;
        for (int i = 0; i < Lines.Count; i++) sum += Lines[i].Height;
        return sum;
    }

    /// <summary>Sets the height from the lines, the borders this part has and the space under the paragraph.</summary>
    public BorderedParagraphFragment Measure()
    {
        double height = HeightOfLines(TopRoom + BottomRoom);
        TrailingSpace = EndsParagraph ? SpaceAfter : 0;
        Height = height + TrailingSpace;
        return this;
    }

    // To start on a page the paragraph needs room for its top line and for the lines that must stay together.
    public override double MinimumHeight
    {
        get
        {
            if (Lines.Count < LeastBefore + LeastAfter) return Height;
            double height = TopRoom;
            for (int i = 0; i < LeastBefore; i++) height += Lines[i].Height;
            return height;
        }
    }

    public override void FindNotes(NoteFinder found, bool start)
    {
        int count = start && Lines.Count >= LeastBefore + LeastAfter ? LeastBefore : Lines.Count;
        for (int i = 0; i < count; i++) found.Look(Lines[i]);
    }

    // The second part always gets the lines that must stay together at the end, also when every line would fit
    // in the room given. The page breaker relies on that to send the end of a paragraph on to the next block.
    public override (Fragment Head, Fragment? Tail)? Split(double available)
    {
        // The first part has no bottom line, so only its top line and its lines of text have to fit.
        double used = TopRoom;
        int fit = 0;
        while (fit < Lines.Count && used + Lines[fit].Height <= available + 0.01) used += Lines[fit++].Height;
        int count = Math.Min(fit, Lines.Count - LeastAfter);
        // Where two lines cannot stay together, a line alone is better than text below the end of the page.
        if (count < LeastBefore) count = Math.Min(fit, Lines.Count - 1);
        else if (KeepsWordsWhole)
        {
            int whole = count;
            while (whole > LeastBefore && count - whole < MostKeptWhole && Lines[whole - 1].EndsHyphenated) whole--;
            if (!Lines[whole - 1].EndsHyphenated) count = whole;
        }
        return count < 1 ? null : Divide(count);
    }

    /// <summary>
    /// Set for paper so low that no line would be seen on it. In a cell a line to a page would only make many pages
    /// there, each with a part of every row of the table.
    /// </summary>
    public bool OnNoPaper;
    /// <summary>The height, in points, of the lowest page that a reader has to show.</summary>
    public const double LowestPaper = 3;

    /// <summary>The first line, and the lines after it: at the top of a page that has room for less than one line.</summary>
    public (Fragment Head, Fragment? Tail)? FirstLine() => Lines.Count < 2 ? null : Divide(1);

    private (Fragment Head, Fragment? Tail) Divide(int count)
    {
        var head = Part(Lines.Take(count).ToList(), StartsParagraph, false);
        var tail = Part(Remainder<LineFragment>.After(Lines, count), false, EndsParagraph);
        head.TopSpace = TopSpace;
        tail.KeepWithNext = KeepWithNext;
        return (head, tail);
    }

    private BorderedParagraphFragment Part(IReadOnlyList<LineFragment> lines, bool starts, bool ends) => new BorderedParagraphFragment
    {
        Lines = lines, Left = Left, Top = Top, Right = Right, Bottom = Bottom, BoxX = BoxX, BoxWidth = BoxWidth,
        TopInset = TopInset, BottomInset = BottomInset, SpaceAfter = SpaceAfter, StartsParagraph = starts, EndsParagraph = ends, WidowControl = WidowControl, OnNoPaper = OnNoPaper, KeepsWordsWhole = KeepsWordsWhole, InColumns = InColumns,
    }.Measure();

    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        double left = x + BoxX, right = left + BoxWidth, top = y, bottom = y + Height - TrailingSpace;
        PdfPen? topPen = TopPen, bottomPen = BottomPen;
        if (Left != null || Right != null || topPen != null || bottomPen != null)
        {
            // The lines are decoration; a screen reader must not meet them as content of the paragraph.
            bool tagged = rc?.Tagged == true;
            if (tagged) g.BeginArtifact();
            RenderContext.CutAtCorners(g, rc, DrawLines);
            if (tagged) g.EndMarkedContent();
        }
        double lineTop = y + TopRoom;
        foreach (var line in Lines)
        {
            line.Draw(g, x, lineTop, rc);
            lineTop += line.Height;
        }

        void DrawLines()
        {
            // Each line lies inside the box, its outer edge on the edge of the box.
            if (Borders.OnePen(Left, topPen, Right, bottomPen))
            {
                // One pen all round: a single rectangle, so that the corners are joined.
                double width = Paragraph.BorderWidth(Left!);
                g.DrawRectangle(Left, null, left + width / 2, top + width / 2, BoxWidth - width, bottom - top - width);
            }
            else
            {
                if (topPen != null) { double at = top + Paragraph.BorderWidth(topPen) / 2; g.DrawLine(topPen, left, at, right, at); }
                if (bottomPen != null) { double at = bottom - Paragraph.BorderWidth(bottomPen) / 2; g.DrawLine(bottomPen, left, at, right, at); }
                if (Left != null) { double at = left + Paragraph.BorderWidth(Left) / 2; g.DrawLine(Left, at, top, at, bottom); }
                if (Right != null) { double at = right - Paragraph.BorderWidth(Right) / 2; g.DrawLine(Right, at, top, at, bottom); }
            }
        }
    }
}

/// <summary>How much a row gives up of what it keeps together when it is divided: nothing, or all of it, or its first piece alone where nothing fits.</summary>
internal enum Keeping { Kept, AsFits, Forced }

/// <summary>
/// The parts of joined rows made while one piece of a page is divided, for each room that was asked for. A cut above a
/// row and a cut inside the row before it divide the same cells with different rooms, so tables inside cells would
/// double the work with each depth. The rooms repeat from one depth to the next, so each part is made once. Only one
/// of the parts made of a piece is ever placed. They are kept for one division only: the rows would otherwise hold
/// all the parts of a table until its last page.
/// </summary>
internal sealed class PartsMade
{
    private Dictionary<(SpanGroupFragment, double, Keeping, bool, bool), (Fragment Head, Fragment? Tail)?>? _parts;

    public bool TryGet(SpanGroupFragment of, double available, Keeping keeping, bool dropSpace, bool starts, out (Fragment Head, Fragment? Tail)? parts)
    {
        parts = null;
        return _parts != null && _parts.TryGetValue((of, available, keeping, dropSpace, starts), out parts);
    }

    public void Add(SpanGroupFragment of, double available, Keeping keeping, bool dropSpace, bool starts, (Fragment Head, Fragment? Tail)? parts) =>
        (_parts ??= new()).Add((of, available, keeping, dropSpace, starts), parts);
}

/// <summary>A row of a table, or the rows that cells spanning them join: what is divided between pages by the rules of a row.</summary>
internal abstract class TableRowsFragment : Fragment
{
    public bool CanSplit = true;
    /// <summary>
    /// The row, or the last of the joined rows, was given <see cref="TableRow.KeepWithNext"/>. Whether it is kept, which
    /// <see cref="Fragment.KeepWithNext"/> says, is decided when the room of the page is known.
    /// </summary>
    public bool AskedToKeep;

    // First where each cell keeps together what it keeps together. At the top of a page that may leave nothing to
    // place, and then a cell gives as much as fits. Where not even that is anything, the first piece of a cell is
    // placed alone, though it runs over the bottom of the page, and what follows it goes on to the next part.
    public override (Fragment Head, Fragment? Tail)? Split(double available) => Split(available, dropSpace: false);

    /// <summary>
    /// Divides the row as <see cref="Split(double)"/> does, but where the first piece of a cell that is not space
    /// has no room beneath the space above it and would have a line wholly beneath the part, the space is dropped
    /// and the piece is divided as at the top of a page, if its first part then fits. The page breaker asks for that
    /// only where the row would otherwise be placed running over the bottom of the page.
    /// </summary>
    public (Fragment Head, Fragment? Tail)? SplitDroppingSpace(double available)
    {
        // The page breaker asks beforehand whether the header rows leave room, and then for the same parts to place.
        // They are kept until then and no longer: each rest would hold the parts of the next.
        var made = _divided;
        _divided = null;
        if (made != null && Math.Abs(made.Available - available) < 1e-6) return made.Parts;
        _divided = new Divided(available, Split(available, dropSpace: true));
        return _divided.Parts;
    }

    private sealed record Divided(double Available, (Fragment Head, Fragment? Tail)? Parts);
    private Divided? _divided;

    // made: the parts made so far of the piece that this one is in; null for a piece of a page.
    // starts: nothing is above it in the part of the page, or it was given a page that has room for its start.
    internal (Fragment Head, Fragment? Tail)? Split(double available, bool dropSpace, PartsMade? made = null, bool starts = true)
    {
        made ??= new PartsMade();
        return Divide(available, Keeping.Kept, dropSpace, made, starts) ?? Divide(available, Keeping.AsFits, dropSpace, made, starts) ?? Divide(available, Keeping.Forced, dropSpace, made, starts);
    }

    internal abstract (Fragment Head, Fragment? Tail)? Divide(double available, Keeping keeping, bool dropSpace, PartsMade made, bool starts);

    /// <summary>
    /// Notes, before it is drawn, that no row of its table is right above it, but the top of a page or of a cell, or
    /// repeated header rows. Its cells then have the top edge that those of the first row have.
    /// </summary>
    internal abstract void StartsPart();

    // ---- backgrounds ----------------------------------------------------------------------
    // A line stands on the edge that two rows share, half in each. So the backgrounds of rows that follow each other are
    // drawn before the first of them, or that of a row would cover half of the line above it.

    /// <summary>Whether the backgrounds are on the page: they were drawn with those of the row, or of a row above, or of the row this one is in.</summary>
    internal abstract bool Seen { get; }

    /// <summary>Adds the rows, each with its place, and those of a table that a cell of theirs begins with.</summary>
    internal abstract void AddRows(List<(RowFragment Row, double X, double Y)> rows, double x, double y, RenderContext? rc);

    /// <summary>The pieces from one on, each with its place, which is given for the first.</summary>
    internal static IEnumerable<(Fragment Piece, double X, double Y)> From(IReadOnlyList<Fragment> pieces, int first, double x, double y)
    {
        for (int i = first; i < pieces.Count; i++)
        {
            if (i > first) y += pieces[i].TopSpace;
            yield return (pieces[i], x, y);
            y = pieces[i].AddTo(y);
        }
    }

    /// <summary>Draws the backgrounds of the rows that the pieces start with. What draws a row that is not <see cref="Seen"/> calls this first.</summary>
    internal static void DrawBackgrounds(IEnumerable<(Fragment Piece, double X, double Y)> pieces, PdfGraphics g, RenderContext? rc)
    {
        var rows = new List<(RowFragment Row, double X, double Y)>();
        AddRows(pieces, rows, rc);
        if (!rows.Exists(static at => at.Row.HasBackground)) return;
        bool tagged = rc?.Tagged == true;
        if (tagged) g.BeginArtifact();
        RenderContext.CutAtCorners(g, rc, () => { foreach (var (row, x, y) in rows) row.DrawBackground(g, x, y); });
        if (tagged) g.EndMarkedContent();
    }

    // Tables that follow each other are one here: the space between them may be none. A table that is moved up over the
    // one before it, by a space below 0, covers that as it always did.
    protected static void AddRows(IEnumerable<(Fragment Piece, double X, double Y)> pieces, List<(RowFragment Row, double X, double Y)> rows, RenderContext? rc)
    {
        double end = double.NegativeInfinity;
        foreach (var (piece, x, y) in pieces)
        {
            if (piece is GapFragment) continue;
            if (piece is not TableRowsFragment part || y < end - 0.01) return;
            part.AddRows(rows, x, y, rc);
            end = y + piece.Height;
        }
    }
}

internal sealed class RowFragment : TableRowsFragment
{
    public sealed class CellBox
    {
        public double X, Width, Height, ContentHeight;
        /// <summary>What of the height is beneath the room for text of the page, and holds nothing: the padding beneath a picture that fills the page (<see cref="EndAt"/>).</summary>
        public double Cut;
        /// <summary>The height that is drawn.</summary>
        public double Shown => Height - Cut;
        /// <summary>The padding of a <see cref="Box"/>, beside that of the row, on every side and in each of its parts.</summary>
        public double Padding;
        public PdfColor? Background;
        /// <summary>The color at the right edge of a <see cref="Box"/>, and the radius of its corners.</summary>
        public PdfColor? BackgroundEnd;
        public double Radius;
        public bool ReachesCorners => LayoutEngine.ReachesCorners(Padding, Radius, Width, Height);
        public VerticalAlignment VAlign;
        public Borders? Borders;
        /// <summary>The borders in place of those where the row starts a part of the table (<see cref="StartsPart"/>); null for the same.</summary>
        public Borders? BordersAtStart;
        /// <summary>What is in the cell: a list, or a <see cref="Remainder{T}"/> of one after a page break.</summary>
        public IReadOnlyList<Fragment> Content = new List<Fragment>();
        public PdfStructureElement? Tag;
        public int RowSpan = 1;
        /// <summary>The number of the first column the cell is in; the first column is 1.</summary>
        public int Column;
        /// <summary>The content is taller than the room between the padding of a row with an exact height.</summary>
        public bool TooTall;
        /// <summary>The content is so tall that it would pass the bottom edge of the cell, and is cut off there.</summary>
        public bool Clipped;

        /// <summary>How far beneath the padding the content starts, for its place at the top, in the middle or at the bottom.</summary>
        public double Aligned(double padding)
        {
            double free = Shown - 2 * (padding + Padding) - ContentHeight;
            if (Cut > 0) free = Math.Max(0, free);
            return VAlign switch { VerticalAlignment.Center => free / 2, VerticalAlignment.Bottom => free, _ => 0 };
        }

        // Where the last piece made smaller is, counted from the end of the content: 1 is the last piece, 0 is none,
        // and -1 is not looked for. What is left of a divided cell ends as the cell does, so it is the same there, but
        // for the first piece: that may be what is left of a piece that was itself divided.
        private int _lastSmaller = -1;

        /// <summary>Whether the content holds an image that was made smaller, as <see cref="Fragment.MadeSmaller"/> says.</summary>
        public bool HoldsImageMadeSmaller
        {
            get
            {
                // The pieces after the first are pieces of the cell, and were looked at for it. The first may be what is
                // left of a piece that was divided, and answers for itself: what is left of joined rows that all have an
                // exact height starts with a row that has none, and then counts where the rows did not.
                if (_lastSmaller >= 0) return Content.Count > 0 && (_lastSmaller > 0 && _lastSmaller < Content.Count || Content[0].MadeSmaller);
                for (int i = 0; i < Content.Count; i++) if (Content[i].MadeSmaller) return true;
                return false;
            }
        }

        /// <summary>
        /// Notes that this is what is left of a cell that was divided. The content of the cell is looked through for
        /// the first of its parts, and not again for each: a cell may be divided over hundreds of pages. Joined rows
        /// in the cell must be one piece already, as they are when anything is divided.
        /// </summary>
        public void GoesOnFrom(CellBox cell)
        {
            if (cell._lastSmaller < 0)
            {
                int i = cell.Content.Count;
                while (i > 0 && !cell.Content[i - 1].MadeSmaller) i--;
                cell._lastSmaller = i == 0 ? 0 : cell.Content.Count - i + 1;
            }
            _lastSmaller = cell._lastSmaller;
        }
    }

    public List<CellBox> Cells = new();
    public double Padding;
    private bool? _madeSmaller;
    // Looked at once, when the cells have their content: a table in a cell of a table asks what it holds, and so
    // on down. A row with an exact height is as tall as it says, whatever it holds.
    public override bool MadeSmaller => _madeSmaller ??= ExactHeight is null && HoldsImageMadeSmaller;
    internal bool HoldsImageMadeSmaller
    {
        get
        {
            foreach (var c in Cells) if (c.HoldsImageMadeSmaller) return true;
            return false;
        }
    }
    public PdfStructureElement? RowTag;
    /// <summary>A cell that spans rows joins this row to the next one, and neither is a header row.</summary>
    public bool JoinedToNext;
    /// <summary>The height the row was given, where it has an exact one (<see cref="TableRow.Height"/>).</summary>
    public double? ExactHeight;
    /// <summary>The exact height that the warning about content cut off names, in what is left of a row that had one.</summary>
    public double? CutOffHeight;
    /// <summary>The least height the row was given (<see cref="TableRow.MinHeight"/>).</summary>
    public double LeastHeight;
    /// <summary>The row of the document and its number in its table, header rows counted, which warnings name.</summary>
    public TableRow? Source;
    /// <summary>The boxes that the row stands for, or null for the row of a table.</summary>
    public SideBySide? Boxes;
    /// <summary>For the first row of a table: what is wrong with the widths of the table here; null where nothing is.</summary>
    public WidthFault? WidthFault;
    public int RowNumber;
    /// <summary>The room the page had for the row. The page breaker sets it when the row did not fit on an empty page.</summary>
    public double? RoomOnPage;
    /// <summary>The room the page had for a row of a divided group, where not even the start of what is in the row fits there.</summary>
    public double? RoomForStart;
    /// <summary>
    /// The row is one of rows joined by a cell that are one piece (<see cref="SpanGroupFragment"/>). What is in it
    /// stays on the page (<see cref="StartOf"/>) where it has an exact height too.
    /// </summary>
    public bool InGroup;

    public override IEnumerable<object> Anchors => Cells.SelectMany(c => c.Content).SelectMany(f => f.Anchors);

    // A row that may be divided needs room for the start of each cell: its first piece of content with what that
    // is kept with (two lines of a paragraph, the header rows of a table and its first row). A row that has no
    // place to be divided at needs all of its height.
    public override double MinimumHeight
    {
        get
        {
            if (!SplitEagerly || !CanSplit) return Height;
            double first = 0;
            bool divisible = false;
            foreach (var c in Cells)
            {
                if (c.Content.Count == 0) continue;
                double start = LeadingKeepHeight(c.Content, 0, out _);
                first = Math.Max(first, start + 2 * c.Padding);
                divisible |= start < c.ContentHeight - 0.01;
            }
            return divisible ? Math.Min(Height, first + 2 * Padding) : Height;
        }
    }

    public override void FindNotes(NoteFinder found, bool start)
    {
        start = start && MinimumHeight < Height;
        foreach (var c in Cells)
            if (start) FindNotesOfKept(c.Content, 0, found);
            else foreach (var f in c.Content) f.FindNotes(found, start: false);
    }

    /// <summary>
    /// How much more room the row needs to start than <see cref="MinimumHeight"/> says, where the page has the given
    /// room for it. A row whose content all fits in the room is not divided there: it needs room for its least height.
    /// </summary>
    public double MoreToStart(double room)
    {
        double least = MinimumHeight;
        if (least >= Height || Height <= room + 0.01) return 0;
        foreach (var c in Cells)
        {
            // Space at the end does not count: where only that does not fit, it is dropped and the row is not divided.
            int count = c.Content.Count;
            while (count > 0 && c.Content[count - 1] is GapFragment) count--;
            if (count > 0 && ContentHeightOf(count == c.Content.Count ? c.Content : c.Content.Take(count).ToList()) + 2 * (Padding + c.Padding) > room + 0.01) return 0;
        }
        return Height - least;
    }

    /// <summary>
    /// How much more room the row needs to start than <see cref="MinimumHeight"/> says, where a cell starts with blank
    /// space: that height does not count it, and beneath it the first of its text has to fit too. Space taller than the
    /// limit counts for nothing: what follows it may start the next page.
    /// </summary>
    public double SpaceToStart(double limit)
    {
        if (!SplitEagerly || !CanSplit) return 0;
        double first = 0;
        foreach (var c in Cells)
        {
            double space = 0;
            int k = 0;
            for (; k < c.Content.Count && c.Content[k] is GapFragment; k++) space += c.Content[k].Height;
            if (k == 0 || k == c.Content.Count || space > limit) continue;
            first = Math.Max(first, space + c.Content[k].TopSpace + LeadingKeepHeight(c.Content, k, out _) + 2 * c.Padding);
        }
        return first == 0 ? 0 : Math.Max(0, Math.Min(Height, first + 2 * Padding) - MinimumHeight);
    }

    internal override (Fragment Head, Fragment? Tail)? Divide(double available, Keeping keeping, bool dropSpace, PartsMade made, bool starts)
    {
        if (!CanSplit) return null;
        double room = available - 2 * Padding;
        var head = Clone();
        var tail = Clone();
        bool moved = false, left = false, endless = false;
        foreach (var c in Cells)
        {
            var hc = CloneBox(c);
            var tc = CloneBox(c);
            // A picture that was made smaller to fill a page has the padding beneath it past the bottom of the page: it is there with what is beside it.
            bool fills = starts && c.Content is [{ MadeSmaller: true } picture, ..] && picture.Height - picture.TrailingSpace is var high && high > room - 2 * c.Padding + 0.01 && high <= room + Padding - 2 * c.Padding + 0.01;
            (hc.Content, tc.Content) = DivideCell(c.Content, room - 2 * c.Padding + (fills ? Padding : 0), keeping, dropSpace, Padding + c.Padding, made, starts);
            // Blank space is no part of its own: a part holds more than space, and space left at the foot of a
            // part ends there. Where only space is left, nothing goes on to a next part.
            if (tc.Content.All(f => f is GapFragment)) tc.Content = [];
            tc.GoesOnFrom(c);
            // A box that ends here has no frame on the next page. One that never held anything goes on as a bar of its color.
            if (Boxes != null && tc.Content.Count == 0 && c.Content.Count > 0) (tc.Background, tc.Borders) = (null, null);
            bool ends = tc.Content.Count > 0 && hc.Content.Count > 0 && hc.Content[^1] is GapFragment { Endless: true };
            endless |= ends;
            // Such a picture alone does not settle how the row is divided: where nothing beside it fits, the first piece of each cell is placed.
            moved |= ends || !(fills && keeping != Keeping.Forced) && hc.Content.Any(f => f is not GapFragment);
            left |= tc.Content.Count > 0;
            head.Cells.Add(hc);
            tail.Cells.Add(tc);
        }
        if (!moved) return null;
        // Where all of the row fits, it is not divided: it keeps the height it was given. Only space dropped at
        // its foot is taken from it, never its least height.
        if (!left && head.Cells.Select((c, n) => c.Content.Count == Cells[n].Content.Count).All(same => same)) return null;
        // A part that ends with endless space is as tall as the room it was given.
        head.Finish(left ? endless && !double.IsInfinity(available) ? Math.Max(0, available) : 0 : LeastHeight);
        head.TopSpace = TopSpace;
        if (!left) return (head, null);
        tail.Finish(0);
        tail.RepeatOnNewPage = RepeatOnNewPage;
        tail.SplitEagerly = SplitEagerly;
        return (head, tail);
    }

    /// <summary>
    /// The content of a cell divided into what is on this page and what goes on to the next. Starts says that the cell has the room
    /// of a whole page, or room for all that its start is kept with.
    /// </summary>
    internal static (IReadOnlyList<Fragment> Head, IReadOnlyList<Fragment> Tail) DivideCell(IReadOnlyList<Fragment> content, double room, Keeping keeping, bool dropSpace, double padding, PartsMade made, bool starts)
    {
        double used = 0;
        int k = 0;
        for (; k < content.Count; k++)
        {
            var f = content[k];
            double h = (k == 0 ? 0 : f.TopSpace) + f.Height - f.TrailingSpace;
            if (used + h > room + 0.01) break;
            used += (k == 0 ? 0 : f.TopSpace) + f.Height;
        }
        if (k == content.Count) return (content, []);
        // The piece that does not fit is divided where it can be: a paragraph between its lines, a table between
        // its rows or inside one. Kept together are a piece that is kept with the next, and a row of a table that
        // keeps its rows together unless it starts the part, as it does at the top of a page.
        var next = content[k];
        bool kept = keeping == Keeping.Kept;
        // Whether something is above a piece in this part. The marker of a list whose text starts on the next line then goes
        // on to the next part with it, also where nothing else is kept together.
        bool Shows(int before) => content.Take(before).Any(f => f is not GapFragment);
        // Where the headings right above a piece start that are kept with it: all of them, or the last where the part shows nothing above
        // them. A rule or a text frame does not count: a part with nothing else would be a page without text.
        bool ShowsMore(int before) => content.Take(before).Any(f => f is not (GapFragment or RuleFragment or FrameFragment));
        int AboveHeadings(int piece)
        {
            int all = piece, last = piece;
            for (int i = piece - 1; i >= 0 && content[i] is { KeepWithNext: true } f && (f.StartsHeading || f.Carried); i--)
                if (!f.Carried) (all, last) = (i, last == piece ? i : last);
            return ShowsMore(all) ? all : last;
        }
        (Fragment Head, Fragment? Tail)? part = null, first = null;
        if (!kept || !next.KeepWithNext && (k == 0 || next.SplitEagerly || next is not TableRowsFragment))
        {
            double rest = room - used - (k == 0 ? 0 : next.TopSpace);
            part = next is TableRowsFragment row ? (keeping == Keeping.Forced && k == 0 ? row.Split(rest, dropSpace, made, starts) : row.Divide(rest, keeping == Keeping.Kept ? Keeping.Kept : Keeping.AsFits, false, made, starts && k == 0)) : next.Split(rest);
            // Beneath a heading that can go on with it a paragraph has the lines that must stay together, or none.
            if (next is BorderedParagraphFragment { StartsHeading: false } && next.MinimumHeight > rest + 0.01 && AboveHeadings(k) is var above && above < k && (kept || ShowsMore(above))) part = null;
            if (next is BorderedParagraphFragment { InColumns: true } && next.MinimumHeight > rest + 0.01 && (kept || Shows(k))) part = null;
            if (part is { } begins && EndsWithMarker(begins.Head) && (kept || Shows(k))) part = null;
            first = part;
            // A first part kept as tall as its row's least height that does not fit here goes on whole to the
            // next part, as such a row does on a page.
            if (part is { } over && next is TableRowsFragment && !(keeping == Keeping.Forced && k == 0) && over.Head.Height - over.Head.TrailingSpace > rest + 0.01) part = null;
        }
        if (part is { } divided)
        {
            var head = new List<Fragment>(k + 1);
            for (int i = 0; i < k; i++) head.Add(content[i]);
            head.Add(divided.Head);
            return (head, Remainder<Fragment>.After(content, k + 1, divided.Tail));
        }
        // Not after a piece that is kept with the next: two lines of a paragraph stay together at either end.
        if (kept) while (k > 0 && content[k - 1].KeepWithNext) k--;
        else if (k > 0 && EndsWithMarker(content[k - 1]) && Shows(k - 1)) k--;
        // Nor does a heading stay without the start of its text, where the part shows something above it.
        else if (content.Skip(k).FirstOrDefault(static f => !f.Carried && f is not GapFragment) is { StartsHeading: false } && AboveHeadings(k) is var heading && ShowsMore(heading)) k = heading;
        // What does not fit in the room of a whole page is kept together on no page: the cell would stay empty for as long as
        // others of the row go on. It gives as much as fits.
        if (kept && starts && k == 0) return DivideCell(content, room, Keeping.AsFits, dropSpace, padding, made, starts);
        var placed = content.Take(k).ToList();
        // Space that does not fit where the part ends is dropped there: it starts no part.
        int resume = k;
        while (resume < content.Count && content[resume] is GapFragment) resume++;
        // Nothing fits, and nothing else of the row is placed: the first piece that is not space, alone.
        if (keeping == Keeping.Forced && placed.All(f => f is GapFragment) && resume < content.Count)
        {
            // Where the space above it leaves it no room, the space is dropped and the piece starts the part. Where
            // the row would otherwise run over the bottom of the page with a line of the piece wholly beneath it,
            // the piece is divided as at the top of a page, where its first part then fits on the page. Otherwise
            // it is placed whole.
            var piece = content[resume];
            // A piece that starts the cell was divided for this room above. Doing it again at every depth of tables
            // inside cells would double the work with each.
            bool again = k == 0 && resume == 0;
            bool shorten = dropSpace && LastShown(piece, room + padding + 0.01) > room + padding + 0.01;
            if (!again && (shorten || piece is SpanGroupFragment)) first = piece is TableRowsFragment row ? row.Split(room, dropSpace, made, starts && resume == 0) : piece.Split(room);
            // Of rows no more than their first piece is placed, also where that alone is taller than the room: placed
            // whole, they would have every line after the first beneath the page.
            if (shorten && first is { } started
                && (piece is TableRowsFragment || started.Head.Height - started.Head.TrailingSpace <= room + 0.01))
                return (new List<Fragment> { started.Head }, Remainder<Fragment>.After(content, resume + 1, started.Tail));
            // Where the page has room for less than its first line, a paragraph goes on a line to a page, as it does
            // outside a table: it never runs whole over the bottom, but on paper that would show no line.
            if (piece is BorderedParagraphFragment { OnNoPaper: false } lines && (again || shorten ? first : lines.Split(room)) is null && lines.FirstLine() is { } line)
                return (new List<Fragment> { line.Head }, Remainder<Fragment>.After(content, resume + 1, line.Tail));
            // Of rows joined by a cell no more than the first is placed so, as of rows that nothing joins.
            if (piece is SpanGroupFragment && first is { } begun)
                return (new List<Fragment> { begun.Head }, Remainder<Fragment>.After(content, resume + 1, begun.Tail));
            placed = [content[resume++]];
        }
        return (placed, Remainder<Fragment>.After(content, resume));
    }

    /// <summary>Whether the marker of a list is the last thing in a piece, or in a cell of it, so that its text is not there.</summary>
    private static bool EndsWithMarker(Fragment f) => f switch
    {
        LineFragment line => line.MarkerAlone,
        BorderedParagraphFragment p => p.Lines is [.., { MarkerAlone: true }],
        RowFragment row => row.Cells.Exists(c => c.Content.Count > 0 && EndsWithMarker(c.Content[^1])),
        SpanGroupFragment group => group.Rows.Any(EndsWithMarker),
        _ => false,
    };

    /// <summary>
    /// How far beneath the top of a piece the last of what it shows starts: the top of its last line of text, and
    /// the bottom of anything else. Where that is beneath the bottom of the page, something of the piece is wholly
    /// off the page. Blank space and padding show nothing. What is asked is whether that is farther down than the
    /// limit, so the search ends at the first thing that is, and does not go through all that is left of a long cell.
    /// </summary>
    internal static double LastShown(Fragment f, double limit)
    {
        switch (f)
        {
            case SpanGroupFragment group: return group.LastShown(limit);
            case GapFragment: return 0;
            case LineFragment: return 0;
            case BorderedParagraphFragment p when p.Lines.Count > 0: return p.LastLineTop;
            // Inside it the limit is a point farther down, so that the last bits of the sums do not count.
            case RowFragment row:
                double most = 0;
                foreach (var c in row.Cells)
                {
                    double y = c.Padding;
                    for (int i = 0; i < c.Content.Count && row.Padding + most <= limit; i++)
                    {
                        var piece = c.Content[i];
                        if (i > 0) y += piece.TopSpace;
                        if (piece is not GapFragment) most = Math.Max(most, y + LastShown(piece, limit - row.Padding - y + 1));
                        y += piece.Height;
                    }
                }
                return row.Padding + most;
            default: return f.Height - f.TrailingSpace;
        }
    }

    /// <summary>
    /// How far beneath the padding of its cell the content starts, where the page ends as far beneath the top of the
    /// row as the room says. A row that is not divided keeps its least height, though it passes the bottom of the page
    /// with it: what a cell puts in the middle or at the bottom is then moved up as far as it takes to be on the page,
    /// and never above the place of content at the top. So it is in rows joined by a cell. Another row shows its content
    /// where its height puts it; where that is an exact height, a warning says that it passes the page.
    /// </summary>
    internal double StartOf(CellBox c, double room)
    {
        // Content that is too tall for a row with an exact height starts at the top, wherever the cell puts its content.
        double start = c.TooTall ? 0 : c.Aligned(Padding);
        bool moves = InGroup || ExactHeight is null && LeastHeight > 0;
        if (!moves || c.Height <= room + 0.01) return start;
        return Math.Max(0, Math.Min(start, room - 2 * Padding - c.ContentHeight));
    }

    /// <summary>
    /// How far beneath the top of a piece its text and its pictures reach, where the page ends as far beneath that top
    /// as the room says. Blank space and empty rows show neither.
    /// </summary>
    internal static double Reach(Fragment f, double room) => f switch
    {
        GapFragment or FrameFragment => 0,
        SpanGroupFragment group => group.Reach(room),
        RowFragment row => row.Cells.Select(c => Reach(c, row.Padding, row.StartOf(c, room), room)).DefaultIfEmpty(0).Max(),
        _ => f.Height - f.TrailingSpace,
    };

    /// <summary>The same for a cell whose content starts as far beneath its padding as the third argument says.</summary>
    internal static double Reach(CellBox c, double padding, double start, double room)
    {
        double most = 0, y = padding + c.Padding + start;
        for (int i = 0; i < c.Content.Count; i++)
        {
            if (i > 0) y += c.Content[i].TopSpace;
            double reach = Reach(c.Content[i], room - y);
            if (reach > 0) most = Math.Max(most, y + reach);
            y += c.Content[i].Height;
        }
        // What is cut off is not shown.
        return c.Clipped ? Math.Min(most, c.Height) : most;
    }

    /// <summary>
    /// Lets the borders and the backgrounds of rows whose picture fills the page end with the room for text, as far beneath the top of the piece as the
    /// room says: only the padding beneath the picture is past it. Not above the end of what is in the row.
    /// </summary>
    internal static void EndAt(Fragment f, double room)
    {
        if (f is SpanGroupFragment group) group.EndRowsAt(room);
        if (f is ColumnsFragment columns) foreach (var column in columns.Placed(0, 0)) foreach (var (piece, _, y, _) in column) EndAt(piece, room - y);
        if (f is not RowFragment { MadeSmaller: true } row) return;
        double end = Math.Max(room, row.Cells.Max(c => Reach(c, row.Padding, 0, room)));
        foreach (var c in row.Cells)
        {
            c.Cut = Math.Max(0, c.Height - end - 0.01) > 0 ? c.Height - end : 0;
            double y = row.Padding + c.Padding + row.StartOf(c, room);
            for (int i = 0; i < c.Content.Count; i++)
            {
                if (i > 0) y += c.Content[i].TopSpace;
                EndAt(c.Content[i], room - y);
                y += c.Content[i].Height;
            }
        }
    }

    // The parts of a row are the row the warnings name.
    internal RowFragment Clone() => new() { Padding = Padding, Boxes = Boxes, RowTag = RowTag, CanSplit = CanSplit, Tag = Tag, Source = Source, WidthFault = WidthFault, RowNumber = RowNumber, CutOffHeight = CutOffHeight, InGroup = InGroup };

    /// <summary>The row once more, with a list of cells of its own that holds the same cells.</summary>
    internal RowFragment Copy() => new()
    {
        Padding = Padding, Boxes = Boxes, RowTag = RowTag, CanSplit = CanSplit, Tag = Tag, Source = Source, WidthFault = WidthFault, RowNumber = RowNumber, ExactHeight = ExactHeight, LeastHeight = LeastHeight, CutOffHeight = CutOffHeight,
        SplitEagerly = SplitEagerly, Height = Height, InGroup = InGroup, Cells = new List<CellBox>(Cells),
    };

    internal static CellBox CloneBox(CellBox c) => new() { X = c.X, Width = c.Width, Padding = c.Padding, Radius = c.Radius, Background = c.Background, BackgroundEnd = c.BackgroundEnd, VAlign = VerticalAlignment.Top, Borders = c.Borders, BordersAtStart = c.BordersAtStart, Tag = c.Tag };

    internal override void StartsPart()
    {
        foreach (var c in Cells) c.Borders = c.BordersAtStart ?? c.Borders;
    }

    /// <summary>Computes the row height from its cells (used for rows without row spans).</summary>
    public void Finish(double minHeight)
    {
        double max = 0;
        foreach (var c in Cells)
        {
            c.ContentHeight = ContentHeightOf(c.Content);
            max = Math.Max(max, c.ContentHeight + 2 * c.Padding);
        }
        Height = Math.Max(minHeight, max + 2 * Padding);
        foreach (var c in Cells) c.Height = Height;
    }

    public static double ContentHeightOf(IReadOnlyList<Fragment> content)
    {
        double h = 0;
        if (content is Remainder<Fragment> { IsLong: true } rest) h = rest.HeightOfLong;
        else for (int i = 0; i < content.Count; i++) h = content[i].AddTo(h, i == 0 ? 0 : content[i].TopSpace);
        // Blank space under the last block is not needed inside a cell.
        if (content.Count > 0) h -= content[^1].TrailingSpace;
        return h;
    }

    /// <summary>The part that two rectangles have in common. It has no width or no height where they do not meet.</summary>
    public static PdfRect Common(PdfRect a, PdfRect b)
    {
        double left = Math.Max(a.X, b.X), top = Math.Max(a.Y, b.Y);
        return new PdfRect(left, top, Math.Max(0, Math.Min(a.Right, b.Right) - left), Math.Max(0, Math.Min(a.Bottom, b.Bottom) - top));
    }

    internal static string Points(double value) => Math.Round(value, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>How the text of the row begins, for a warning: about 30 characters of it. Empty for a row without text.</summary>
    private string TextStart()
    {
        const int length = 30;
        var sb = new StringBuilder();
        foreach (var c in Cells)
        {
            foreach (var f in c.Content)
            {
                if (f is not LineFragment line) continue;
                sb.Append(' ');
                foreach (var piece in line.Pieces) sb.Append(piece.IsTab ? " " : piece.Text);
            }
            if (sb.Length > 4 * length) break;
        }
        string text = string.Join(' ', sb.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= length) return text;
        int cut = char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;
        return text[..cut].TrimEnd() + "...";
    }

    /// <summary>
    /// The start of a warning about this row, enough to find the row: its number, where its table is, the page
    /// and how its text begins. What happened follows it in the same sentence.
    /// </summary>
    private string Named(RenderContext rc, int page, bool first = false)
    {
        string text = TextStart();
        if (Boxes != null) return $"{(first ? "The" : "the")} {(Boxes.IsCode ? "block of code" : "row of boxes")} in {Where(rc)} on page {page}" + (text.Length == 0 ? "" : $", the one that begins \"{text}\",");
        string row = RowNumber > 0 ? $"{(first ? "Row" : "row")} {RowNumber} (header rows counted)" : $"{(first ? "The" : "the")} {(RowNumber == CarriedRows.Forward ? "carried" : "brought")} forward row";
        return $"{row} of a table in {Where(rc)} on page {page}" + (text.Length == 0 ? "" : $", the row that begins \"{text}\",");
    }

    /// <summary>What the table is in, in the words a warning uses.</summary>
    private static string Where(RenderContext rc) =>
        rc.Container ?? rc.Furniture switch { "Header" => "the header", "Footer" => "the footer", _ => "the text of a section" };

    /// <summary>Records that the columns of the table this row is the first of were made narrower than they were given.</summary>
    private static void WarnOfWidth(RenderContext rc, Table table, double columns, double room)
    {
        rc.Warn(LayoutWarningKind.TableMadeNarrower, table.Reported, page => table.Boxes != null
            ? $"The boxes of a row in {Where(rc)} on page {page}{TableStart(table)} are {Points(columns)} points wide together, with the gaps between them, and there is room for {Points(room)}, " +
            $"so each was made narrower, to {Points(room / columns * 100)} % of its width{(table.Boxes.BoxList.Exists(box => box.Width is null) ? ", and nothing was left for a box without a width" : "")}."
            : $"The columns of a table in {Where(rc)} on page {page}{TableStart(table)} are {Points(columns)} points wide together and there is room for {Points(room)}, " +
            $"so each was made narrower, to {Points(room / columns * 100)} % of its width{(table.ColumnList.Any(c => c.Width is null) || table.ColumnCount() > table.ColumnList.Count ? ", and nothing was left for a column without a width" : "")}.");
    }

    /// <summary>Records the words and numbers that were cut in two on the lines of this part of a cell or of a column.</summary>
    internal static void WarnOfCuts(RenderContext rc, IEnumerable<Fragment> content)
    {
        foreach (var f in content)
        {
            if (f is LineFragment one) WarnOfCut(rc, one);
            else if (f is BorderedParagraphFragment p) foreach (var line in p.Lines) WarnOfCut(rc, line);
        }
    }

    private static void WarnOfCut(RenderContext rc, LineFragment line)
    {
        if (!rc.CutLines!.TryGetValue(line, out var cut)) return;
        var of = cut.Column.Whole ?? cut.Column;
        if (!rc.IsFirstCutIn(of)) return;
        // Rounded up, so that the width named is enough.
        string enough = Points(Math.Ceiling(of.Needed * 100 - 0.0001) / 100);
        if (of.Of is TextColumns columns)
        {
            rc.Warnings.Add(new LayoutWarning(LayoutWarningKind.ColumnTooNarrow, $"\"{cut.Text}\" in {Where(rc)} on page {rc.PageNumber}, the text that begins \"{columns.FirstText()}\", is wider than its column, " +
                $"so it was cut in two after \"{cut.Start}\" and goes on in the next line. The columns are {Points(of.Width)} points wide; {enough} points have room for each word and number that was cut there. " +
                $"Use fewer columns, a smaller {nameof(TextColumns.Gap)} or smaller text.", rc.PageNumber, columns));
            return;
        }
        var (table, column, span) = ((Table)of.Of, of.Column, of.Span);
        if (of.Narrow > 0)
        {
            rc.Warnings.Add(new LayoutWarning(LayoutWarningKind.ColumnTooNarrow, ManyTooNarrow(rc, table, cut, of, enough), rc.PageNumber, table.Reported));
            return;
        }
        rc.Warnings.Add(new LayoutWarning(LayoutWarningKind.ColumnTooNarrow, table.Boxes is { IsCode: true }
            ? $"\"{cut.Text}\" in a block of code in {Where(rc)} on page {rc.PageNumber}{TableStart(table)} is wider than there is room for, " +
            $"so it was cut in two after \"{cut.Start}\" and goes on in the next line. The block is {Points(of.Width)} points wide; {enough} points have room for each word and number that was cut there."
            : table.Boxes != null
            ? $"\"{cut.Text}\" in box {SideBySide.NumberOf(column)} of a row in {Where(rc)} on page {rc.PageNumber}{TableStart(table)} is wider than the box has room for, " +
            $"so it was cut in two after \"{cut.Start}\" and goes on in the next line. The box is {Points(of.Width)} points wide; {enough} points have room for each word and number that was cut there."
            : $"\"{cut.Text}\" in {(span == 1 ? $"column {column}" : $"a cell across columns {column} to {column + span - 1}")} of a table in {Where(rc)} on page {rc.PageNumber}{TableStart(table)} is wider than its cell, " +
            $"so it was cut in two after \"{cut.Start}\" and goes on in the next line. {(span == 1 ? "The column is" : "These columns are")} {Points(of.Width)} points wide; {enough} points have room for each word and number that was cut there.",
            rc.PageNumber, table.Reported));
    }

    /// <summary>The message for a table, or a row of boxes, of which many columns are too narrow: that of each would name a width that the others need too.</summary>
    private static string ManyTooNarrow(RenderContext rc, Table table, CutWord cut, CutColumn all, string needed)
    {
        bool boxes = table.Boxes != null;
        string columns = boxes ? "boxes" : "columns", whole = boxes ? "row" : "table", place = $"of a {whole} in {Where(rc)} on page {rc.PageNumber}{TableStart(table)} are too narrow for what is in them: ";
        string over = $"letters run over the edges of their {(boxes ? "boxes" : "cells")}";
        if (all.RunOver is { } numbers)
        {
            const int named = 5;
            string names = numbers.Count > named ? $"{string.Join(", ", numbers.Take(named))} and {numbers.Count - named} more" : $"{string.Join(", ", numbers.Take(numbers.Count - 1))} and {numbers[^1]}";
            return $"{(boxes ? "Boxes" : "Columns")} {names} {place}{over}. Give them more width: {needed} points have room for the widest letter there.";
        }
        string happens = (all.Cuts ? "words or numbers are cut in two" + (cut.Start.Length > 0 ? $", as \"{cut.Text}\" after \"{cut.Start}\"" : "") : "") + (all.Cuts && all.RunsOver ? ", and " : "") + (all.RunsOver ? over : "");
        bool every = all.Narrow == all.Columns;
        return $"{(every ? $"All {all.Columns}" : $"{all.Narrow} of the {all.Columns}")} {columns} {place}{happens}. {(every ? "They" : $"With the other {columns} they")} need {needed} points together, and the {whole} has room for {Points(all.Width)}: "
            + $"it has too many {columns} for {(rc.Container is null ? "the page" : "the room it has")}. Use fewer {columns}, a smaller font or {(boxes ? nameof(Box.Padding) : nameof(Table.CellPadding))}, landscape or larger paper, or divide the {whole} into several.";
    }

    private static string TableStart(Table table)
    {
        string text = table.FirstText();
        return text.Length == 0 ? "" : table.Boxes != null ? $", the one that begins \"{text}\"," : $", the table that begins \"{text}\",";
    }

    /// <summary>
    /// Records what went wrong with a row that has an exact height, or with a cell that spans rows. A row that
    /// is drawn again is reported once.
    /// </summary>
    private void Warn(RenderContext rc, double y)
    {
        if (Source is null) return;
        if (WidthFault is { Column: 0 } narrowed) WarnOfWidth(rc, narrowed.Table, narrowed.Width, narrowed.Room);
        else if (WidthFault is { } without)
            rc.Warn(LayoutWarningKind.ColumnWithoutRoom, without.Table.Reported, page => Boxes is { IsCode: true }
                ? $"A block of code in {Where(rc)} on page {page}{TableStart(without.Table)} has {Points(without.Width)} points, which is too little for its content: the content runs over the edge."
                : Boxes?.BoxList[SideBySide.NumberOf(without.Column) - 1].Padding is > 0 and var padding && without.Width >= 1
                ? $"Box {SideBySide.NumberOf(without.Column)} of a row in {Where(rc)} on page {page}{TableStart(without.Table)} is {Points(without.Width)} points wide, and its padding of {Points(padding)} points on each side " +
                $"leaves its content no room: the content runs over the edge of the padding. Give the box a smaller {nameof(Box.Padding)}, or more width."
                : Boxes != null
                ? $"Box {SideBySide.NumberOf(without.Column)} of a row in {Where(rc)} on page {page}{TableStart(without.Table)} has no width, and the boxes that have one, with the gaps, leave it {Points(without.Width)} of the {Points(without.Room)} points " +
                "there are, which is too little for its content: the content runs over the edge of the box."
                : $"Column {without.Column} of a table in {Where(rc)} on page {page}{TableStart(without.Table)} has no width, and the columns that have one leave it {Points(without.Width)} of the {Points(without.Room)} points " +
                "there are, which is too little for its content: the content runs over the edge of the column.");
        // The room beneath the header rows is known for the text of a section only, so only there is it reported.
        bool inText = rc is { Container: null or LayoutEngine.InColumns, Furniture: null };
        if (inText && RoomOnPage is null)
        {
            foreach (var c in Cells)
            {
                if (c.RowSpan < 2 || !(y + c.Height > rc.PageBottom + 0.01)) continue;
                double room = Math.Max(0, rc.PageBottom - y);
                rc.Warn(LayoutWarningKind.SpanTallerThanPage, Source, page =>
                    $"The cell in column {c.Column} of {Named(rc, page)} spans {c.RowSpan} rows that are {Points(c.Height)} points high together and the page has room for {Points(room)}, " +
                    "so the cell runs over the bottom margin: rows joined by a cell are divided between pages, but not rows that are repeated at the top of each page, and nothing is divided on a page whose margins leave no room.");
                break;
            }
        }
        if (RoomForStart is { } start)
            rc.Warn(LayoutWarningKind.SpanTallerThanPage, Source, page =>
                $"{Named(rc, page, first: true)} is joined to other rows by a cell that spans them. Such rows are divided between pages, but the page has room for {Points(start)} points of this one, " +
                "which is too little for the start of what is in it, so it runs over the bottom margin. Give the page more room, or put less into the row.");
        if ((ExactHeight ?? CutOffHeight) is not { } height) return;
        if (ExactHeight != null && RoomOnPage is { } left)
            rc.Warn(LayoutWarningKind.RowTallerThanPage, Source, page =>
                $"{Named(rc, page, first: true)} has an exact height of {Points(height)} points and the page has room for {Points(left)}, " +
                $"so the row runs over the bottom margin: a row with an exact height is not divided between pages. Give the row a smaller {nameof(TableRow.Height)}, or a {nameof(TableRow.MinHeight)} instead.");
        var columns = new List<int>();
        double missing = 0;
        foreach (var c in Cells)
        {
            if (!c.Clipped) continue;
            columns.Add(c.Column);
            missing = Math.Max(missing, c.ContentHeight + 2 * Padding - c.Height);
        }
        if (columns.Count == 0) return;
        string cells = columns.Count == 1 ? "column " + columns[0] : "columns " + string.Join(", ", columns.Take(columns.Count - 1)) + " and " + columns[^1];
        // Rounded up, so that the height named is enough.
        double enough = Math.Ceiling((height + missing) * 100 - 0.0001) / 100;
        rc.Warn(LayoutWarningKind.ContentClipped, Source, page =>
            $"{Named(rc, page, first: true)} has an exact height of {Points(height)} points and the content in {cells} is taller, " +
            $"so it was cut off at the bottom edge of its cell: a row height of {Points(enough)} points shows all of it.");
    }

    /// <summary>
    /// Records that text of the row stands beneath the paper: the padding of its cells, and of the tables in them, leaves
    /// a line no room on so low a page. A row that goes on a line to a page is reported once.
    /// </summary>
    private void WarnOfTextOffPaper(RenderContext rc, double room) =>
        rc.Warn(LayoutWarningKind.RowTallerThanPage, (object?)Boxes ?? Source!, page => Boxes != null
            ? $"{Named(rc, page, first: true)} has text beneath the bottom edge of the paper: the page has room for {Points(room)} points of the row, " +
            $"which is too little for a line of text with the padding and the space above it. {(Boxes.IsCode ? "Give" : $"Give the boxes a smaller {nameof(Box.Padding)}, or give")} the page more room: a taller page, or smaller margins, header or footer."
            : $"{Named(rc, page, first: true)} has text beneath the bottom edge of the paper: the page has room for {Points(room)} points of the row, " +
            $"which is too little for a line of text with the padding and the space above it. The cells of the table have a padding of {Points(Padding)} points. " +
            $"Give the table, or a table inside its cells, a smaller {nameof(Table.CellPadding)}, or give the page more room: a taller page, or smaller margins, header or footer.");

    /// <summary>
    /// Draws the content of a cell that is taller than the cell, cut off at the edges of the cell. The text is
    /// all written, so it stays content of the cell for a screen reader; only what is shown of it is less.
    /// </summary>
    private void DrawClipped(CellBox c, PdfGraphics g, double x, double y, double cy, RenderContext? rc)
    {
        var cell = new PdfRect(x + c.X, y, c.Width, c.Height);
        // A saved graphics state holds whole pieces of marked content, never a part of one: what is open ends
        // before the state is saved, and again before it is restored. Where the row as a whole is an artifact,
        // as a header row repeated on a later page is, that artifact ends too, and another is started inside
        // the state and after it.
        bool tagged = rc?.Tagged == true;
        string? artifact = tagged ? rc!.Artifact : null;
        if (tagged) g.EndMarkedContent();
        g.Save();
        g.ClipRectangle(cell.X, cell.Y, cell.Width, cell.Height);
        if (artifact != null) g.BeginArtifact(artifact.Length == 0 ? null : artifact);
        var outer = rc?.Clip;
        if (rc != null) rc.Clip = outer is { } around ? Common(around, cell) : cell;
        DrawContent(c, g, x, cy, rc);
        if (tagged) g.EndMarkedContent();
        g.Restore();
        if (artifact != null) g.BeginArtifact(artifact.Length == 0 ? null : artifact);
        if (rc is null) return;
        rc.Clip = outer;
        if (outer != null || rc.Deferred.Count == 0) return;
        var frames = rc.Deferred;
        rc.Deferred = new List<FrameFragment>();
        foreach (var frame in frames) frame.Draw(g, 0, 0, rc);
    }

    private void DrawContent(CellBox c, PdfGraphics g, double x, double cy, RenderContext? rc)
    {
        // A table among the content is in a cell, whatever this table is in.
        if (rc?.CutLines != null) WarnOfCuts(rc, c.Content);
        string? around = rc?.Container;
        if (rc != null) rc.Container = Boxes != null ? LayoutEngine.InBox : "a cell of another table";
        for (int i = 0; i < c.Content.Count; i++)
        {
            var f = c.Content[i];
            if (i > 0) cy += f.TopSpace;
            // What is left of a table that was divided in the cell.
            else if (f is TableRowsFragment rows) rows.StartsPart();
            double left = x + c.X + LayoutEngine.SidePadding(Padding + c.Padding, c.Width);
            if (f is TableRowsFragment { Seen: false }) DrawBackgrounds(From(c.Content, i, left, cy), g, rc);
            rc?.SeeKept(f);
            f.Draw(g, left, cy, rc);
            cy = f.AddTo(cy);
        }
        if (rc != null) rc.Container = around;
    }

    private bool _seen;
    internal override bool Seen => _seen;
    internal bool HasBackground => Cells.Exists(static c => c.Background != null);

    internal override void AddRows(List<(RowFragment Row, double X, double Y)> rows, double x, double y, RenderContext? rc)
    {
        rows.Add((this, x, y));
        _seen = true;
        // What is cut off at the edge or the corners of its cell is drawn with its cell, backgrounds too.
        foreach (var c in Cells)
            if (!c.Clipped && !c.ReachesCorners && c.Content.Count > 0 && c.Content[0] is TableRowsFragment)
                AddRows(From(c.Content, 0, x + c.X + LayoutEngine.SidePadding(Padding + c.Padding, c.Width), ContentTop(c, y, rc)), rows, rc);
    }

    internal void DrawBackground(PdfGraphics g, double x, double y)
    {
        foreach (var c in Cells)
            if (c.Background is { } bg) g.DrawBox(null, bg, c.BackgroundEnd, x + c.X, y, c.Width, c.Shown, c.Radius);
    }

    // Joined rows are kept above the bottom of the page wherever they are drawn.
    private double ContentTop(CellBox c, double y, RenderContext? rc) =>
        y + Padding + c.Padding + StartOf(c, ((InGroup ? rc?.PageBottom : rc?.ContentEnd) ?? double.PositiveInfinity) - y);

    /// <summary>What is in the cells, each with its place, where the room for joined rows ends at <paramref name="end"/>.</summary>
    internal IEnumerable<(CellBox Cell, Fragment Piece, double X, double Y)> Contents(double x, double y, double end)
    {
        foreach (var c in Cells)
            foreach (var (piece, px, py) in From(c.Content, 0, x + c.X + LayoutEngine.SidePadding(Padding + c.Padding, c.Width), y + Padding + c.Padding + StartOf(c, end - y)))
                yield return (c, piece, px, py);
    }

    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        bool tagged = rc?.Tagged == true;
        if (rc != null) Warn(rc, y);
        bool outer = rc is { Container: null or LayoutEngine.InColumns, Furniture: null }, off = !outer && rc?.TextOffPaper == true;
        if (outer) rc!.TextOffPaper = false;
        // Attach the row and every cell in column order so empty cells still appear in the structure.
        // Of boxes all that hold something, so that they are read from the left also where the first begins on the next page.
        if (tagged && (RowTag != null || Boxes != null))
        {
            RowTag?.Attach();
            foreach (var c in Cells) c.Tag?.Attach();
        }
        // A header row is drawn again on the next page.
        _seen = false;
        foreach (var c in Cells)
        {
            double cy = ContentTop(c, y, rc);
            if (c.Clipped) DrawClipped(c, g, x, y, cy, rc);
            else if (rc != null && c.ReachesCorners) rc.WithCorners(new PdfRect(x + c.X, y, c.Width, c.Shown), c.Radius, () => DrawContent(c, g, x, cy, rc));
            else DrawContent(c, g, x, cy, rc);
        }
        if (rc?.TextOffPaper == true && Source != null)
        {
            // One warning is enough: where another says that the row runs over the page, its text does so with it.
            if (RoomOnPage != null || RoomForStart != null || rc.Warned(LayoutWarningKind.SpanTallerThanPage, Source)) rc.TextOffPaper = off;
            else if (outer) WarnOfTextOffPaper(rc, Math.Max(0, rc.PageBottom - y));
        }
        if (Cells.Any(c => c.Borders != null))
        {
            if (tagged) g.BeginArtifact();
            RenderContext.CutAtCorners(g, rc, DrawBorders);
            if (tagged) g.EndMarkedContent();
        }

        void DrawBorders()
        {
            foreach (var c in Cells)
            {
                if (c.Borders is not { } b) continue;
                double l = x + c.X, r = l + c.Width, t = y, bt = y + c.Shown;
                if (Borders.OnePen(b.Left, b.Top, b.Right, b.Bottom))
                {
                    g.DrawBox(b.Left, null, null, l, t, c.Width, c.Shown, c.Radius);
                    continue;
                }
                if (b.Top != null) g.DrawLine(b.Top, l, t, r, t);
                if (b.Bottom != null) g.DrawLine(b.Bottom, l, bt, r, bt);
                if (b.Left != null) g.DrawLine(b.Left, l, t, l, bt);
                if (b.Right != null) g.DrawLine(b.Right, r, t, r, bt);
            }
        }
    }
}

internal static partial class LayoutEngine
{
    public static List<Fragment> LayoutBlocks(IReadOnlyList<Block> blocks, double width, LayoutContext ctx, ResolvedStyle style, PdfStructureElement? parent, TextAlignment? alignOverride = null, bool mergeSingleParagraph = false, Block? previous = null)
    {
        // A table cell holding one plain paragraph carries its text directly; an extra P element per
        // cell would double the size of the structure tree of large tables for no benefit.
        if (mergeSingleParagraph && blocks.Count == 1 && blocks[0] is Paragraph only && string.IsNullOrEmpty(only.ListMarker) && only.Group is null && ctx.Styles.HeadingOf(only) is (0, null))
            return LayoutParagraph(only, width, ctx, style, ctx.Tagged ? parent : null, null, alignOverride, tagIsParent: true);
        var result = new List<Fragment>();
        List<int>? ends = null;
        int groupEnd = -2; // the last piece of blocks that stay together
        for (int i = 0; i < blocks.Count; i++)
        {
            // An image or a code without a width leaves room for what is kept with it above it, in a cell as in the text of a section.
            double above = 0;
            if (blocks[i].MakesRoom && result.Count > 0 && result[^1].KeepWithNext && !double.IsPositiveInfinity(ctx.ImageRoom))
            {
                above = blocks[i] switch { ImageBlock image => image.SpaceBefore, QrCodeBlock code => code.SpaceBefore, DataMatrixBlock code => code.SpaceBefore, BarcodeBlock code => code.SpaceBefore, Chart chart => chart.SpaceBefore, _ => 0 };
                above += KeptAbove();
            }
            ctx.ImageAbove += above;
            var made = LayoutBlock(blocks[i], width, ctx, style, parent, i > 0 ? blocks[i - 1] : previous, alignOverride);
            ctx.ImageAbove -= above;
            // Of the text of a section the page breaker keeps the blocks together.
            bool together = false;
            if (blocks[i] is KeptBlocks && ctx.InCell && !ctx.InFurniture)
            {
                double room = ctx.ImageRoom - ctx.ImageAbove - ctx.PaddingBeneath;
                together = KeepTogether(made, room - KeptAbove() - NotesOf([.. result.Skip(result.FindLastIndex(static f => !f.KeepWithNext || f.IsPageBreak) + 1), .. made]));
                // Beneath others that end with a heading they part from these where the cell has no room for both.
                if (!together && groupEnd == result.Count - 1 && KeepTogether(made, room - NotesOf(made))) (together, result[^1].KeepWithNext) = (true, false);
            }
            NoteKept(blocks[i], made, ctx);
            if (result.Count > 0 && result[^1].KeepWithNext) Carry(made, ctx.ImageRoom);
            result.AddRange(made);
            if (made.Count == 0) continue;
            if (together) groupEnd = result.Count - 1;
            if (result[^1].KeepWithNext) (ends ??= new(blocks.Count - i)).Add(result.Count - 1);
            else if (ends is { Count: > 0 }) EndChain(result, ends, ctx.ImageRoom);
        }
        if (ends is { Count: > 0 }) EndChain(result, ends, ctx.ImageRoom);
        return result;

        // The height of what the next block is kept with.
        double KeptAbove()
        {
            double height = 0;
            for (int k = result.Count - 1; k >= 0 && result[k].KeepWithNext && !result[k].IsPageBreak; k--) height += (k > 0 ? result[k].TopSpace : 0) + result[k].Height;
            return height;
        }

        // The height of its notes. A row is divided above the place where they would have to go on on the next page.
        double NotesOf(List<Fragment> made)
        {
            if (!ctx.HasNotes) return 0;
            var foot = new PageFoot(ctx, 0, 0);
            return foot.Alone(foot.NotesOf(made, 0, made.Count - 1));
        }
    }

    /// <summary>
    /// Keeps the pieces of blocks on one page (<see cref="BlockContainer.AddKeepTogether"/>): each stays with the next, as a heading does. False, and
    /// nothing is changed, where they are taller together than the room or one of them starts a page. A page break above all of them is none of theirs.
    /// </summary>
    internal static bool KeepTogether(List<Fragment> made, double room)
    {
        int first = made is [{ IsPageBreak: true }, ..] ? 1 : 0;
        double height = 0;
        for (int i = first; i < made.Count; i++)
        {
            if (made[i].IsPageBreak) return false;
            height += (i == first ? 0 : made[i].TopSpace) + made[i].Height;
        }
        if (made.Count == first) return true;
        if (height - made[^1].TrailingSpace > room + 0.01) return false;
        made.RemoveAll(static f => f is RoomFragment);
        // Space alone ends at the foot of a page, as other space does.
        if (made.TrueForAll(static f => f is GapFragment)) return true;
        for (int i = first; i < made.Count - 1; i++) made[i].KeepWithNext = true;
        // A last piece that could be divided stays whole when something is beneath it that it is kept with: the space under the text, or nothing.
        // A heading at the end, and what was given KeepWithNext, stays with what comes after the blocks.
        var last = made[^1];
        if (last is TableRowsFragment or BorderedParagraphFragment && !last.StartsHeading)
        {
            bool goesOn = last.KeepWithNext;
            double beneath = last.TrailingSpace;
            if (last is BorderedParagraphFragment text)
            {
                text.SpaceAfter = 0;
                text.Measure();
            }
            else beneath = 0;
            last.KeepWithNext = true;
            made.Add(new GapFragment { Height = beneath, TrailingSpace = beneath, KeepWithNext = goesOn });
        }
        return true;
    }

    /// <summary>Notes the pieces of a block that is one of those that are to stay on one page.</summary>
    internal static void NoteKept(Block block, List<Fragment> made, LayoutContext ctx)
    {
        if (block is KeptBlocks || !ctx.KeptIn.TryGetValue(block, out var kept)) return;
        foreach (var f in made) foreach (object part in PiecesOf(f)) (ctx.KeptPieces ??= new(ReferenceEqualityComparer.Instance))[part] = kept;
    }

    /// <summary>What stays the same of a piece when it is divided between pages: its lines, its rows, its chart, or else itself. Space shows nothing.</summary>
    internal static IEnumerable<object> PiecesOf(Fragment f) => f switch
    {
        GapFragment => [],
        BorderedParagraphFragment text => text.Lines,
        RowFragment { Source: { } row } => [row],
        SpanGroupFragment group => group.Rows.SelectMany(PiecesOf),
        ChartFragment chart => [chart.Block],
        _ => [f],
    };

    /// <summary>
    /// Ends a chain of blocks that are each kept with the next, when the block that ends it has been added, or
    /// nothing more follows. The list holds the place of the last fragment of each block of the chain, and is emptied.
    /// In a chain that is longer than the room of an empty page, though each of its blocks fits there,
    /// nothing is kept with the next block but the last of its text, with what follows the chain: it fills its pages,
    /// as it does in the text of a section. That last one is not kept either where no page holds it with the start of what
    /// follows. A block that is taller than that room alone is divided by its own rule.
    /// A heading is kept with the start of its text all the same (<see cref="KeepHeadings"/>).
    /// </summary>
    private static void EndChain(List<Fragment> result, List<int> ends, double room)
    {
        int last = ends.FindLastIndex(end => result[end] is { Carried: false, KeepWithNext: true });
        bool[]? carried = null; // which blocks were carried, where the chain is too long and has a heading
        if (last > 0 && !double.IsPositiveInfinity(room))
        {
            int first = ends[0];
            while (first > 0 && result[first - 1].KeepWithNext && !result[first - 1].IsPageBreak) first--;
            bool each = true;
            for (int k = 0, from = first; k < ends.Count && each; from = ends[k++] + 1)
            {
                double height = 0;
                for (int i = from; i <= ends[k]; i++) height += result[i].Height + (i > from ? result[i].TopSpace : 0);
                each = height <= room + 0.01;
            }
            if (each && Fragment.LeadingKeepHeight(result, first, out _) > room + 0.01)
            {
                if (ends.Exists(end => result[end].StartsHeading)) carried = ends.Select(end => result[end].Carried).ToArray();
                for (int k = 0; k < last; k++) result[ends[k]].KeepWithNext = result[ends[k]].Carried = false;
            }
        }
        // Nor is the last of its text, where that fits on a page but not with the start of what follows.
        if (last >= 0 && !double.IsPositiveInfinity(room))
        {
            int from = last > 0 ? ends[last - 1] + 1 : ends[0];
            while (last == 0 && from > 0 && result[from - 1].KeepWithNext && !result[from - 1].IsPageBreak) from--;
            double height = 0;
            for (int i = from; i <= ends[last]; i++) height += result[i].Height + (i > from ? result[i].TopSpace : 0);
            if (height <= room + 0.01 && Fragment.LeadingKeepHeight(result, from, out _) > room + 0.01)
                for (int k = last; k < ends.Count; k++) result[ends[k]].KeepWithNext = result[ends[k]].Carried = false;
        }
        if (carried != null) KeepHeadings(result, ends, carried, last, room);
        ends.Clear();
    }

    /// <summary>
    /// Keeps each heading of a chain that is too long for a page with the start of the text beneath it, where a page has room for
    /// both. Text that is itself kept with the next becomes two pieces, so that it is divided beneath the heading and only its
    /// last lines are kept with what follows it. Text too short for that stays with the heading, and with what follows it only
    /// where all of that fits. Headings beneath one another stay together where a page has room for all of them with that start;
    /// otherwise only the last of them stays with it.
    /// </summary>
    private static void KeepHeadings(List<Fragment> result, List<int> ends, bool[] carried, int last, double room)
    {
        // From the last text on, so that a piece that is added moves nothing that is still to be looked at.
        for (int k = last; k > 0; k--)
        {
            var text = result[ends[k]];
            if (carried[k] || text.StartsHeading && (k < last || !text.KeepWithNext)) continue;
            int first = k, nearest = k;
            for (int n = k - 1; n >= 0 && (carried[n] || result[ends[n]].StartsHeading); n--)
                if (!carried[n]) (first, nearest) = (n, nearest == k ? n : nearest);
            if (first == k) continue;
            if (!Keep(first) && nearest > first && !text.StartsHeading) Keep(nearest);
            k = first;

            bool Keep(int heading)
            {
                int from = StartOf(heading), at = StartOf(k);
                // What starts the cell is what a heading above its table is kept with: half a page leaves that heading room.
                double most = (from == 0 ? room / 2 : room) + 0.01, start = Fragment.StartOfKept(result, from, ends[k]);
                bool whole = start - Fragment.StartOfKept(result, at, ends[k]) + Fragment.LeadingKeepHeight(result, at, out _) <= most;
                if (!whole && (start > most || text.StartsHeading)) return false;
                for (int n = heading; n < k; n++) (result[ends[n]].KeepWithNext, result[ends[n]].Carried) = (true, carried[n]);
                if (!text.KeepWithNext || text.StartsHeading) return true;
                if (text is BorderedParagraphFragment && text.MinimumHeight < text.Height && text.Split(text.Height) is { Tail: { } end } parts)
                {
                    result[ends[k]] = parts.Head;
                    result.Insert(ends[k] + 1, end);
                }
                else if (!whole)
                {
                    text.KeepWithNext = false;
                    for (int n = k + 1; n < ends.Count && carried[n]; n++) result[ends[n]].KeepWithNext = result[ends[n]].Carried = false;
                }
                return true;
            }
        }

        int StartOf(int k)
        {
            if (k > 0) return ends[k - 1] + 1;
            int from = ends[0];
            while (from > 0 && result[from - 1].KeepWithNext && !result[from - 1].IsPageBreak) from--;
            return from;
        }
    }

    /// <summary>
    /// Keeps what a block was laid out to with the block after it, where it shows no text or picture of its own
    /// (<see cref="Fragment.Carried"/>). Called for a block that follows one that is kept with the next: a heading
    /// then stays with its text though blank space, a rule or a text frame stands between them. Not where the block
    /// is taller than a quarter of the room an empty page has: so much space parts the two on purpose, and keeping
    /// them would leave much of a page empty.
    /// </summary>
    internal static void Carry(List<Fragment> made, double room)
    {
        if (made.Count != 1 || made[0] is not (GapFragment { IsPageBreak: false } or RuleFragment or FrameFragment or LineFragment { Pieces.Count: 0, Marker: null })) return;
        if (made[0].TopSpace + made[0].Height > room / 4) return;
        made[0].KeepWithNext = made[0].Carried = true;
    }

    public static List<Fragment> LayoutBlock(Block block, double width, LayoutContext ctx, ResolvedStyle style, PdfStructureElement? parent, Block? previous, TextAlignment? alignOverride = null)
    {
        var made = LayoutAny(block, width, ctx, style, parent, previous, alignOverride);
        if (ctx.Placed is { } placed && block is not KeptBlocks && new PlacedBlock(block) is var of)
            foreach (var piece in made) foreach (object part in PiecesOf(piece).Prepend(piece)) placed[part] = of;
        return made;
    }

    /// <summary>
    /// The tags that a block is put into which is in items of lists and in quotations. Those that the block before it is in too are the same ones, so that all blocks
    /// of an item are in its LBody, and all items of a list, also of one in an item, in its L. Where something else was put between them, new ones begin.
    /// </summary>
    private static GroupTags TagsOf(BlockGroup group, GroupTags? before, PdfStructureElement parent)
    {
        PdfStructureElement? list = null;
        for (var tags = before; tags != null; tags = tags.Outer)
            if (tags.Group == group) return tags;
            else if (group.List != null && tags.Group.List == group.List) list = tags.List;
        var outer = group.Outer is null ? null : TagsOf(group.Outer, before, parent);
        parent = outer?.Content ?? parent;
        if (group.List is null) return new(group, null, outer?.Label, parent.AddChild("BlockQuote"), outer);
        list ??= parent.AddChild("L");
        var item = list.AddChild("LI");
        return new(group, list, item.AddChild("Lbl"), item.AddChild("LBody"), outer);
    }

    /// <summary>How far from the left a block in an item or a quotation starts at most: a text from outside may have any number of them in one another, in a narrow cell too.</summary>
    private static double MostIndent(double width) => Math.Max(width / 2, width - 72);

    private static List<Fragment> LayoutAny(Block block, double width, LayoutContext ctx, ResolvedStyle style, PdfStructureElement? parent, Block? previous, TextAlignment? alignOverride)
    {
        if (!ctx.Tagged) parent = null;
        PdfStructureElement? markerTag = null;
        if (parent != null && block.Group is { } group)
        {
            while (previous is KeptBlocks { Content.BlockList: [.., var inner] }) previous = inner;
            var tags = TagsOf(group, previous is null ? null : ctx.Groups.GetValueOrDefault((parent, previous)), parent);
            ctx.Groups[(parent, block)] = tags;
            (parent, markerTag) = (tags.Content, tags.Label);
        }
        switch (block)
        {
            case Paragraph p: return LayoutParagraph(p, width, ctx, style, parent, previous, alignOverride, label: markerTag);
            case FormField field:
            {
                double size = field.TextStyle.ApplyTo(style).Size, before = ctx.FieldRoom;
                var (label, line) = field.AsParagraphs(size, ctx.InCell && !ctx.InColumns);
                if (label is null) return LayoutParagraph(line, width, ctx, style, parent, previous, alignOverride);
                var made = LayoutParagraph(label, width, ctx, style, parent, previous, alignOverride);
                // A field that is taller than a page is made low enough to be on one with its label. Where the label is so large that not even a line
                // of the field has room beneath it, the field has the room of the next page: what is kept together and has no room on a page is divided.
                var (image, room) = (ctx.ImageRoom, FieldRoomIn(ctx));
                // In a cell the padding beneath counts too: a row that is higher than the page by it alone would be divided between the two.
                double taken = ctx.PaddingBeneath;
                foreach (var part in made) taken += part.TopSpace + part.Height;
                if (double.IsPositiveInfinity(image) || room - taken >= Math.Min(room, field.LeastHeight(size) + 2 * FieldPiece.Apart)) (ctx.ImageRoom, ctx.FieldRoom) = (image - taken, room - taken);
                made.AddRange(LayoutParagraph(line, width, ctx, style, parent, label, alignOverride));
                (ctx.ImageRoom, ctx.FieldRoom) = (image, before);
                return made;
            }
            case Table t: return LayoutTable(t, width, ctx, style, parent);
            case SideBySide side:
                var boxes = side.AsTable();
                // The first box of indented code is its indent.
                if (side.Group != null && boxes.ColumnList is [{ Width: { } indent } empty, ..]) empty.Width = Math.Min(indent, MostIndent(width));
                return LayoutTable(boxes, width, ctx, style, parent);
            case TextFrame tf: return new List<Fragment> { LayoutFrame(tf, width, ctx, style, parent) };
            case TableOfContents toc: return LayoutToc(toc, width, ctx, style, parent);
            // Only the text of a section has pages to look for room on.
            case PageBreak { UnlessRoomFor: { } needed }: return ctx.InCell || ctx.InFurniture || double.IsPositiveInfinity(ctx.ImageRoom) ? [] : [new RoomFragment(needed)];
            case PageBreak: return new List<Fragment> { new GapFragment { IsPageBreak = true } };
            case ColumnsBlock columns: return LayoutColumns(columns.Content, width, ctx, style, parent);
            case ColumnBreak: return [new ColumnBreakFragment()];
            case KeptBlocks kept:
                var together = new KeptGroup(kept.Content, ctx.KeptIn.GetValueOrDefault(kept));
                foreach (var one in kept.Content.BlockList) ctx.KeptIn[one] = together;
                return LayoutBlocks(kept.Content.BlockList, width, ctx, style, parent, alignOverride, previous: previous);
            case Spacer s:
            {
                // In a cell endless space is as tall as the paper: the row has a height that can be divided and drawn.
                double space = ctx.InCell && double.IsPositiveInfinity(s.Height) ? (ctx.Setup ?? ctx.Document?.PageSetup ?? new PageSetup()).Effective.Height : s.Height;
                return new List<Fragment> { new GapFragment { Height = space, TrailingSpace = space, Endless = space != s.Height } };
            }
            case HorizontalLine r:
                return new List<Fragment> { new RuleFragment { Pen = r.Pen, Width = width, TopSpace = r.SpaceBefore, Offset = r.Pen.Width / 2, Height = r.Pen.Width + r.SpaceAfter, TrailingSpace = r.SpaceAfter } };
            case ImageBlock im:
            {
                var (w, h) = im.SizeIn(width);
                double fitting = FittingHeight(h, im.MakesRoom, out bool shrunk);
                if (fitting != h) (w, h) = (im.Image.WidthAt(fitting), fitting);
                return Picture(new ImageFragment { Block = im, Image = im.Image, Unexplained = im.AltText is null, Described = !string.IsNullOrWhiteSpace(im.AltText), Shrunk = shrunk, W = w, H = h }, im.OwnAlignment, im.SpaceBefore, im.SpaceAfter, string.IsNullOrWhiteSpace(im.AltText) ? null : im.AltText);
            }
            case QrCodeBlock qr:
            {
                double size = FittingCode(qr.SizeIn(width), qr.MakesRoom, out bool shrunk, out bool noRoom);
                return Picture(new QrCodeFragment { Block = qr, NoRoom = noRoom, Shrunk = shrunk, W = size, H = size }, qr.OwnAlignment, qr.SpaceBefore, qr.SpaceAfter, qr.DescriptionIn(ctx.Document?.Language), CodeWords(qr.AltText));
            }
            case DataMatrixBlock dm:
            {
                var (w, h) = dm.SizeIn(width);
                double fitting = FittingCode(h, dm.MakesRoom, out bool shrunk, out bool noRoom);
                return Picture(new DataMatrixFragment { Block = dm, NoRoom = noRoom, Shrunk = shrunk, W = w * fitting / h, H = fitting }, dm.OwnAlignment, dm.SpaceBefore, dm.SpaceAfter, dm.Description);
            }
            case BarcodeBlock bar:
            {
                // Lower bars are read as well as high ones, and narrower ones are not: only its height gives way.
                var (w, h) = bar.SizeIn(width);
                h = FittingCode(h, bar.MakesRoom, out bool shrunk, out bool noRoom);
                return Picture(new BarcodeFragment { Block = bar, NoRoom = noRoom, Font = bar.ShowText ? (style with { Bold = false, Italic = false, Shift = 0, Extras = null }).ToFont() : null, Shrunk = shrunk, W = w, H = h }, bar.OwnAlignment, bar.SpaceBefore, bar.SpaceAfter, bar.DescriptionIn(ctx.Document?.Language), CodeWords(bar.AltText));
            }
            case Chart chart:
            {
                var area = chart.WithRows(chart.AreaIn(width, style, ctx.Document?.Language) with { FromRight = ctx.RightToLeft });
                if (!ctx.InFurniture && !ctx.InCell && chart.GoesOver(area, ctx.ImageRoom, ctx.ImageAbove) is { } over)
                    return Picture(new ChartFragment { Block = chart, Area = over, Divided = true, SplitEagerly = true, W = area.Width, H = chart.HeightIn(area) }, chart.OwnAlignment, chart.SpaceBefore, chart.SpaceAfter, parent is null ? null : "");
                double h = FittingHeight(chart.HeightIn(area), chart.MakesRoom, out bool shrunk);
                return Picture(new ChartFragment { Block = chart, Area = area, Shrunk = shrunk, W = area.Width, H = h }, chart.OwnAlignment, chart.SpaceBefore, chart.SpaceAfter, parent is null ? null : chart.DescriptionIn(area), chart.MarkedIn(area.Language));
            }
            default: throw new NotSupportedException($"Unknown block type {block.GetType().Name}.");
        }

        // The language of the word "Barcode" or "QR code" in a description that was not set, where it is not that of the document.
        string? CodeWords(string? altText) => string.IsNullOrWhiteSpace(altText) ? OwnWords.MarkIn(ctx.Document?.Language) : null;

        // The height that a picture of this height has where it is.
        double FittingHeight(double height, bool makesRoom, out bool shrunk)
        {
            // One that is taller than a page's room would run off it: it is made smaller, in proportion. Not to
            // a speck: where the room is less than half an inch, the image keeps its size.
            shrunk = !ctx.InFurniture && height > ctx.ImageRoom + 0.01 && ctx.ImageRoom >= LeastImageRoom;
            if (shrunk) height = ctx.ImageRoom;
            // One that was given no width also leaves room for what has to be on its page with it, so that a
            // heading is not alone on the page before. Not by more than a quarter: otherwise it keeps its size.
            double under = ctx.ImageRoom - ctx.ImageAbove - ctx.PaddingBeneath;
            return makesRoom && ctx.ImageAbove > 0 && !ctx.InFurniture && height > under + 0.01 && under >= Math.Max(LeastImageRoom, height * LeastImageShare) ? under : height;
        }

        // The same for a code. One that is not whole cannot be read, so it is made smaller on a very low page too, such as
        // a label, and has a warning where it is then too small. Where there is no room at all, it keeps its size.
        double FittingCode(double height, bool makesRoom, out bool shrunk, out bool noRoom)
        {
            noRoom = !ctx.InFurniture && ctx.ImageRoom <= 0.01;
            if (noRoom || ctx.InFurniture || ctx.ImageRoom >= LeastImageRoom || height <= ctx.ImageRoom + 0.01) return FittingHeight(height, makesRoom, out shrunk);
            shrunk = true;
            return ctx.ImageRoom;
        }

        List<Fragment> Picture(PictureFragment picture, TextAlignment? alignment, double before, double after, string? altText, string? spokenIn = null)
        {
            picture.X = alignment switch { TextAlignment.Center => (width - picture.W) / 2, TextAlignment.Right => width - picture.W, null when ctx.RightToLeft => width - picture.W, _ => 0 };
            (picture.TopSpace, picture.Height, picture.TrailingSpace) = (before, picture.H + after, after);
            if (parent != null && altText != null)
            {
                picture.Tag = parent.AddChild("Figure");
                picture.Tag.AltText = altText;
                if (spokenIn != null) picture.Tag.Language = spokenIn;
            }
            return [picture];
        }
    }

    /// <summary>What a table in a <see cref="Box"/> is in, for a warning.</summary>
    internal const string InBox = "a box";
    /// <summary>The same for a table in <see cref="TextColumns"/>.</summary>
    internal const string InColumns = "text in columns";

    /// <summary>
    /// Text in columns is laid out as the content of a cell is, and becomes one piece, or one for each part between two page breaks in it. What is not divided
    /// keeps the rules it has in a cell: pictures and charts are made to fit, and a page number is that of the page its line comes to stand on.
    /// </summary>
    private static List<Fragment> LayoutColumns(TextColumns columns, double width, LayoutContext ctx, ResolvedStyle style, PdfStructureElement? parent)
    {
        double column = columns.ColumnWidth(width);
        var (inCell, inColumns, cuts) = (ctx.InCell, ctx.InColumns, ctx.CutWords?.Count ?? 0);
        (ctx.InCell, ctx.InColumns) = (true, true);
        var all = LayoutBlocks(columns.BlockList, column, ctx, style, parent);
        (ctx.InCell, ctx.InColumns) = (inCell, inColumns);
        if (ctx.CutWords is { } words && words.Count > cuts)
        {
            // One column is as wide as the text of a section, in which a word is cut without a warning.
            if (columns.Count > 1)
            {
                var cut = new CutColumn { Of = columns, Width = column, Needed = words.Skip(cuts).Max(static word => word.ContentWidth) };
                foreach (var word in words.Skip(cuts))
                {
                    word.Column = cut;
                    (ctx.CutLines ??= new(ReferenceEqualityComparer.Instance)).TryAdd(word.Line, word);
                }
            }
            words.RemoveRange(cuts, words.Count - cuts);
        }
        var result = new List<Fragment>();
        var parts = new List<List<Fragment>> { new() };
        foreach (var f in all)
        {
            if (f is ColumnBreakFragment) parts.Add([]);
            else if (f.IsPageBreak)
            {
                End();
                result.Add(f);
            }
            else parts[^1].Add(f);
        }
        End();
        return result;

        void End()
        {
            // A break that nothing follows does nothing.
            while (parts.Count > 0 && parts[^1].Count == 0) parts.RemoveAt(parts.Count - 1);
            if (parts.Count > 0) result.Add(new ColumnsFragment(columns, column, parts) { FromRight = ctx.RightToLeft });
            parts = [[]];
        }
    }

    /// <summary>
    /// The padding at the left and the right of a cell or a frame of this width: what it was given, or, where that
    /// leaves less than the one point that content is laid out for at the least, half of what is beside that point.
    /// </summary>
    internal static double SidePadding(double padding, double width) =>
        width - 2 * padding < 1 ? Math.Min(padding, Math.Max(0, (width - 1) / 2)) : padding;

    /// <summary>The height that a line with a field can have: that of the page, or where that is not known, of the paper.</summary>
    private static double FieldRoomIn(LayoutContext ctx) => Math.Min(ctx.ImageRoom, Math.Min(ctx.FieldRoom, (ctx.Setup ?? ctx.Document?.PageSetup ?? new PageSetup()).Effective.Height));

    /// <summary>The least height, in points, that an image too tall for its page is made smaller to.</summary>
    private const double LeastImageRoom = 36;

    /// <summary>The least part of its height that an image keeps where it is made smaller for what is kept above it.</summary>
    private const double LeastImageShare = 0.75;

    /// <summary>Whether content that starts at the padding is not clear of round corners: its own corner is farther from the middle of the curve than the radius.</summary>
    internal static bool ReachesCorners(double padding, double radius, double width, double height)
    {
        double r = Math.Min(radius, Math.Min(width, height) / 2), across = r - SidePadding(padding, width), down = r - padding;
        return across > 0 && down > 0 && across * across + down * down > r * r;
    }

    private static FrameFragment LayoutFrame(TextFrame tf, double flowWidth, LayoutContext ctx, ResolvedStyle style, PdfStructureElement? parent)
    {
        var setup = ctx.Setup ?? ctx.Document?.PageSetup ?? new PageSetup();
        var size = setup.Effective;
        double x = tf.Left + (tf.HorizontalReference == FrameReference.Margin ? setup.Margins.Left : 0);
        double y = tf.Top + (tf.VerticalReference == FrameReference.Margin ? setup.Margins.Top : 0);
        double pad = Math.Max(0, tf.Padding);
        double w = tf.Width ?? Math.Max(1, size.Width - setup.Margins.Right - x);
        var (room, fieldRoom) = (ctx.ImageRoom, ctx.FieldRoom);
        (ctx.ImageRoom, ctx.FieldRoom) = (double.PositiveInfinity, size.Height - y - pad);
        int cuts = ctx.CutWords?.Count ?? 0;
        var children = LayoutBlocks(tf.Content.BlockList, Math.Max(1, w - 2 * pad), ctx, tf.TextStyle.ApplyTo(style), parent);
        (ctx.ImageRoom, ctx.FieldRoom) = (room, fieldRoom);
        // A frame in a cell has a width of its own: what is cut in it has nothing to do with the column.
        ctx.CutWords?.RemoveRange(cuts, ctx.CutWords.Count - cuts);
        double content = 0;
        for (int i = 0; i < children.Count; i++) content += (i > 0 ? children[i].TopSpace : 0) + children[i].Height;
        if (children.Count > 0) content -= children[^1].TrailingSpace;
        return new FrameFragment { X = x, Y = y, W = w, H = tf.Height ?? content + 2 * pad, Padding = pad, Radius = tf.CornerRadius, Background = tf.Background, BackgroundEnd = tf.BackgroundEnd, Border = tf.Border, Children = children, Source = tf };
    }

    // ---- table of contents ----------------------------------------------------------------

    /// <summary>
    /// The room in points an entry of a contents list needs beside its indent for a heading inside a cell or a frame to
    /// be listed. A table can hold thousands of headings. With hardly any room each of them would be set letter by
    /// letter, on a page for each letter where the page is as small, and a short document would become one of tens of
    /// thousands of pages.
    /// </summary>
    private const double RoomForInsideEntries = 36;

    private static List<Fragment> LayoutToc(TableOfContents toc, double width, LayoutContext ctx, ResolvedStyle style, PdfStructureElement? parent)
    {
        var result = new List<Fragment>();
        var tocTag = parent?.AddChild("TOC");
        foreach (var (heading, level, inside, run) in ctx.Headings)
        {
            if (level > toc.MaxLevel || inside && width - EntryIndent(level) < RoomForInsideEntries) continue;
            // An entry has the look of the contents list, whatever the base style says of paragraphs.
            var entry = new Paragraph { LeftIndent = EntryIndent(level), SpaceAfter = 3, WidowControl = false, OwnFormatOnly = true, OwnLanguage = ctx.Styles.LanguageOf(heading).Language };
            entry.TabStopList.Add(TabStop.RightEdge(TabLeader.Dots));
            entry.Inlines.Add(new Inline(InlineKind.Text, heading.TitleText(ctx.KnownPages.GetValueOrDefault(heading), ctx.PageCountOf(run), ctx.FileCount, ctx.KnownPages), null, null, heading));
            entry.Inlines.Add(new Inline(InlineKind.Tab, "", null, null));
            entry.Inlines.Add(new Inline(InlineKind.PageReference, "", null, null, heading));
            result.AddRange(LayoutParagraph(entry, width, ctx, style, tocTag?.AddChild("TOCI"), null));
        }
        if (result.Count > 0) { result[^1].Height += 8; result[^1].TrailingSpace += 8; }
        return result;

        static double EntryIndent(int level) => 16 * (level - 1);
    }

    // ---- paragraphs -----------------------------------------------------------------------

    // The next three are apart from the layout of a paragraph, which all text goes through: a cut in a cell is rare.

    /// <summary>
    /// The text from piece <paramref name="s"/> up to the next place where a line may break, where that is a word or a
    /// number: it is not too long for one, and no part of what is an address for certain. <paramref name="address"/> is what
    /// <see cref="LineBreaks.IsAddress"/> says of the group, once it has been asked.
    /// </summary>
    private static string? WordFrom(List<Piece> group, int s, ref (bool Known, bool? Is) address)
    {
        if (!address.Known) address = (true, LineBreaks.IsAddress(group.Count == 1 ? group[0].Text : string.Concat(group.Select(piece => piece.Text))));
        if (address.Is == true) return null;
        int length = 0, end = s;
        do length += group[end].Text.Length; while (length <= LineBreaks.LongestWord && !group[end++].BreakAfter && end < group.Count);
        return length > LineBreaks.LongestWord ? null : end == s + 1 ? group[s].Text : string.Concat(group.Skip(s).Take(end - s).Select(piece => piece.Text));
    }

    /// <summary>The width of a text that starts with piece <paramref name="s"/>, on a line of its own, with the hyphen where it ends with a soft hyphen.</summary>
    private static double WidthOf(List<Piece> group, int s, int length)
    {
        double w = 0;
        for (int k = s; length > 0; k++)
        {
            w += (k == s ? 0 : group[k].Kern) + group[k].Width + (group[k].EndsWithSoftHyphen ? HyphenWidth(group[k]) : 0);
            length -= group[k].Text.Length;
        }
        return w;
    }

    /// <summary>
    /// Records that a word was cut after character <paramref name="cutAt"/> of piece <paramref name="cutPiece"/>, where that
    /// does harm: in what looks like an address, only inside an amount. The word is null afterwards when no later cut of it matters.
    /// </summary>
    private static void NoteCut(LayoutContext ctx, List<Piece> group, int s, int cutPiece, int cutAt, ref string? word, bool likeAnAddress, LineFragment line, double beside)
    {
        int at = cutAt;
        for (int n = s; n < cutPiece; n++) at += group[n].Text.Length;
        if (at < word!.Length)
        {
            if (!LineBreaks.IsHarmfulCut(word, at) || likeAnAddress && !LineBreaks.IsInAmount(word, at)) return;
            (ctx.CutWords ??= new()).Add(new CutWord(word, word[..at], line, beside + WidthOf(group, s, word.Length)));
        }
        word = null;
    }

    private static double HyphenWidth(Piece pc) => pc.Font.Face.Has('-') ? pc.Font.MeasureWidth("-") : 0;

    private enum TokenKind { Word, Space, Break, Tab, Field }
    /// <summary>A word of the text, or what stands between words. <paramref name="Field"/> says whether it is the page count or a page reference, which the last pass may write again.</summary>
    private readonly record struct Token(TokenKind Kind, string Text, ResolvedStyle Style, Inline? LinkOf, object? Target, InlineKind Field = InlineKind.Text, bool IsCode = false);

    /// <summary>
    /// What a screen reader says of a form field, and of a radio button beside that of its group: the description or the label it was given, or the text beside it
    /// in its paragraph. Null where there is none.
    /// </summary>
    private static (string? Says, string? OfButton) WordsFor(Paragraph p, int at, FormField field)
    {
        string? given = Clean(field.Description) ?? Clean(field.Label);
        if (!field.IsButton) return (given ?? Beside(at - 1, -1), null);
        string? after = given ?? Beside(at + 1, 1);
        // The group has the text that stands before the first of its buttons: "Membership: " and then the buttons.
        return field is RadioButton ? (Beside(p.Inlines.FindIndex(one => one.Target is RadioButton first && first.Name == field.Name) - 1, -1), after) : (after, null);

        string? Beside(int from, int step)
        {
            int to = from;
            while (to >= 0 && to < p.Inlines.Count && p.Inlines[to].Kind is InlineKind.Text or InlineKind.Tab or InlineKind.Footnote) to += step;
            var texts = step > 0 ? p.Inlines.GetRange(from, to - from) : p.Inlines.GetRange(to + 1, from - to);
            string text = string.Concat(texts.Select(one => one.Kind == InlineKind.Tab ? "\t" : one.Text));
            // Between a button and a field of another name stand two texts, as in "( ) no   Driver: ( ) yes": what is after the button, and
            // what is before the other field. A tab or a wide gap divides them. Without one it is all of the button, and of the other field where it can be.
            var (left, right) = step > 0 ? (from - 1, to) : (to, from + 1);
            if (At(left) is { IsButton: true } button && At(right) is { } next && !(next is CheckBox || button is RadioButton && next is RadioButton && next.Name == button.Name))
            {
                int start = text.Length - text.TrimStart().Length, end = text.TrimEnd().Length, gap = -1;
                for (int i = end - 1; i > start; i--)
                    if (text[i] == '\t' || char.IsWhiteSpace(text[i]) && char.IsWhiteSpace(text[i - 1])) { gap = i; break; }
                if (gap > 0) text = step > 0 ? text[..gap] : text[gap..];
                else if (step < 0 && next is RadioButton && !text.TrimEnd().EndsWith(':')) return null;
            }
            return Clean(text);
        }
        FormField? At(int inline) => inline >= 0 && inline < p.Inlines.Count ? p.Inlines[inline].Target as FormField : null;
        // On one line, without the colon or the star that a label ends with.
        static string? Clean(string? text) => text is not null
            && string.Join(' ', PdfFontFace.WithoutSteering(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimEnd(':', '*', ' ') is { Length: > 0 } clean ? clean : null;
    }

    // Not a choice within LayoutParagraph, and not one within the iterator: the loops of both were measurably slower then, for every
    // paragraph.
    private static IEnumerable<Token> Tokenize(Paragraph p, LayoutContext ctx, ResolvedStyle baseStyle, bool turns)
        => NeedsFallback(p, baseStyle) ? InFontsThatHaveIt(p, ctx, baseStyle, turns) : Words(p, ctx, baseStyle, divided: false, turns);

    /// <summary>The words of a paragraph. <paramref name="divided"/>: they are divided into fonts after this, so what shows nothing is still in them.</summary>
    private static IEnumerable<Token> Words(Paragraph p, LayoutContext ctx, ResolvedStyle baseStyle, bool divided, bool turns)
    {
        // A carriage return breaks the line, and is one break with what it may be the start of: a line feed, also at the
        // start of the next text, or a line break that was added after it. So it waits for what follows.
        bool returned = false;
        int taken = 0; // the marks an inline starts with that went to the word before it
        // The link that the text shown last is part of; null when it is none. A text with the same target that is shown next goes
        // on with it. A text that shows nothing, an empty one for one, stands between nothing.
        Inline? linkOf = null;
        Inline? LinkOf(Inline inline)
        {
            if (inline.Link is null && inline.Target is null || inline.Kind is InlineKind.PageNumber or InlineKind.DocumentPageNumber or InlineKind.CarriedValue) return linkOf = null;
            return linkOf is null || linkOf.Link != inline.Link || !Equals(linkOf.Target, inline.Target) ? linkOf = inline : linkOf;
        }
        for (int n = 0; n < p.Inlines.Count; n++)
        {
            var inline = p.Inlines[n];
            var style = inline.Kind == InlineKind.Footnote ? p.StyleOfMark(n, baseStyle) : inline.Style?.ApplyTo(baseStyle) ?? baseStyle;
            string text = inline.Text;
            object? target = inline.Target;
            switch (inline.Kind)
            {
                case InlineKind.Field:
                    linkOf = null;
                    if (returned) { returned = false; yield return new Token(TokenKind.Break, "", style, null, null); }
                    yield return new Token(TokenKind.Field, "", ((FormField)target!).TextStyle.ApplyTo(baseStyle), inline, n);
                    continue;
                case InlineKind.LineBreak: returned = false; linkOf = null; yield return new Token(TokenKind.Break, "", style, null, null); continue;
                case InlineKind.Tab:
                    linkOf = null;
                    if (returned) { returned = false; yield return new Token(TokenKind.Break, "", style, null, null); }
                    yield return new Token(TokenKind.Tab, "", style, null, null); continue;
                case InlineKind.PageNumber or InlineKind.DocumentPageNumber:
                    ctx.UsedPageNumber = true;
                    var number = ctx.PageNumber;
                    if (ctx.InCell && !ctx.InFurniture)
                    {
                        ctx.UsedPageReferences = ctx.NumbersInCells = true;
                        number = ctx.NumberInCells ?? (ctx.KnownPages.TryGetValue(target!, out var own) ? own : number);
                    }
                    text = number.Text(inline.Kind == InlineKind.DocumentPageNumber);
                    break;
                case InlineKind.PageCount:
                    if (ctx.InFurniture) ctx.FurnitureUsesPageCount = true; else ctx.UsedPageCount = true;
                    text = ctx.PageCountText;
                    break;
                case InlineKind.DocumentPageCount:
                    if (ctx.InFurniture) ctx.FurnitureUsesPageCount = true; else ctx.UsedPageCount = true;
                    text = ctx.FileCount.ToString();
                    break;
                case InlineKind.PageReference:
                    ctx.UsedPageReferences = true;
                    text = target != null && ctx.KnownPages.TryGetValue(target, out var page) ? page.ToString() : "0";
                    break;
                case InlineKind.CarriedValue:
                    text = ctx.Carried is { } values && (int)target! < values.Count ? values[(int)target] ?? "" : "";
                    break;
                case InlineKind.Footnote:
                    // Two marks beside one another are no number of two digits.
                    if (n > 0 && p.Inlines[n - 1].Kind == InlineKind.Footnote) yield return new Token(TokenKind.Word, ",", style, null, null);
                    text = ctx.Footnotes[(Footnote)target!].Number;
                    break;
            }
            int i = taken;
            taken = 0;
            // Code beside text from right to left keeps an order of its own: "code()" is not to be shown as "()code".
            if (turns && inline.IsCode && i == 0) text = "\u2068" + text + "\u2069";
            while (i < text.Length)
            {
                char c = text[i];
                if (returned)
                {
                    returned = false;
                    yield return new Token(TokenKind.Break, "", style, null, null);
                    if (c == '\n') { i++; continue; }
                }
                if (c == '\r') { returned = true; i++; continue; }
                // The line and paragraph separators (U+2028, U+2029) break the line as a line end does.
                if (c is '\n' or LineBreaks.LineSeparator or LineBreaks.ParagraphSeparator) { yield return new Token(TokenKind.Break, "", style, null, null); i++; continue; }
                if (c == '\t') { yield return new Token(TokenKind.Tab, "", style, null, null); i++; continue; }
                int start = i;
                if (c == ' ')
                {
                    while (i < text.Length && text[i] == ' ') i++;
                    yield return new Token(TokenKind.Space, text[start..i], style, LinkOf(inline), target);
                }
                else
                {
                    while (i < text.Length && text[i] is not (' ' or '\t' or '\n' or '\r' or LineBreaks.LineSeparator or LineBreaks.ParagraphSeparator)) i++;
                    string word = text[start..i];
                    string? marks = i == text.Length && inline.Kind == InlineKind.Text ? MarksAfter(p, ref n, ref taken, style, inline, baseStyle) : null;
                    // Only now, with its marks: how many of them were taken is counted in the text as it is.
                    word = divided ? word + marks : LineBreaks.WithoutHidden(word + marks, keepSteering: turns);
                    if (word.Length > 0) yield return new Token(TokenKind.Word, word, style, LinkOf(inline), target, inline.Kind, IsCode: inline.IsCode);
                    if (marks is not null) break;
                }
            }
        }
        if (returned) yield return new Token(TokenKind.Break, "", baseStyle, null, null);
    }

    /// <summary>
    /// The marks that the text after an inline starts with, where it has the same formatting: they belong to the last letter
    /// of the inline and are measured with it, as they are drawn. Null where there are none. <paramref name="n"/> becomes
    /// the last inline that was used up, and <paramref name="taken"/> how much of the one after it was.
    /// </summary>
    private static string? MarksAfter(Paragraph p, ref int n, ref int taken, ResolvedStyle style, Inline inline, ResolvedStyle baseStyle)
    {
        StringBuilder? marks = null;
        while (n + 1 < p.Inlines.Count && p.Inlines[n + 1] is { Kind: InlineKind.Text } next)
        {
            int count = 0;
            while (count < next.Text.Length && Fonts.JoinedCharacters.IsMark(next.Text[count])) count++;
            if (count == 0 && next.Text.Length > 0) break;
            if (next.Link != inline.Link || !Equals(next.Target, inline.Target) || (next.Style?.ApplyTo(baseStyle) ?? baseStyle) != style) break;
            if (count > 0) (marks ??= new StringBuilder()).Append(next.Text, 0, count);
            if (count < next.Text.Length) { taken = count; break; }
            n++;
        }
        return marks?.ToString();
    }

    private const double DefaultTabInterval = 36;

    /// <summary>
    /// Where a tab ends that starts at <paramref name="x"/> and has text of the given width after it: where that
    /// text starts. That is the tab stop for a left stop, and for the others the place from which the text ends
    /// at the stop or has it in its middle, or, where that would pass the right edge, from which it ends there. A tab
    /// ends at the right edge at the latest, and never before it starts.
    /// </summary>
    private static double TabEnd(IReadOnlyList<TabStop> tabStops, double x, double following, double rightEdge, out TabLeader leader) =>
        TabEnd(tabStops, x, following, rightEdge, out leader, out _);

    private static double TabEnd(IReadOnlyList<TabStop> tabStops, double x, double following, double rightEdge, out TabLeader leader, out TabAlignment alignment)
    {
        TabStop? stop = null;
        for (int k = 0; k < tabStops.Count; k++)
        {
            var s = tabStops[k];
            double pos = Math.Min(s.Position, rightEdge);
            if (pos > x + 0.01 && (stop is null || pos < Math.Min(stop.Position, rightEdge))) stop = s;
        }
        // After the last stop a tab goes to the next half inch.
        double position = Math.Min(stop?.Position ?? (Math.Floor((x + 0.01) / DefaultTabInterval) + 1) * DefaultTabInterval, rightEdge);
        leader = stop?.Leader ?? TabLeader.None;
        alignment = stop?.Alignment ?? TabAlignment.Left;
        double target = alignment switch
        {
            TabAlignment.Right => position - following,
            // Text in the middle of a stop near the right edge ends there at the latest, as long as the line has room for it.
            TabAlignment.Center => Math.Min(position - following / 2, rightEdge - following),
            _ => position,
        };
        return Math.Max(x, target);
    }

    /// <summary>The gap between a list marker and the text after it, as a part of the size of the text.</summary>
    private const double MarkerGap = 0.4;
    /// <summary>
    /// The least gap at which a marker still stands clear of its text, which then stays where its indents put it. It is
    /// narrow, and can be seen: a dot has space around it too. "10." has 0.11 of the size in Helvetica at 12 points in
    /// an indent of 18, and such lists are common.
    /// </summary>
    private const double LeastMarkerGap = 0.1;

    // "besideMarker" is set by the method itself, where the marker of a list turned out to reach into the text of the
    // first line: that text starts after it.
    public static List<Fragment> LayoutParagraph(Paragraph p, double width, LayoutContext ctx, ResolvedStyle inherited, PdfStructureElement? parent = null, Block? previous = null, TextAlignment? alignOverride = null, bool tagIsParent = false, bool besideMarker = false, PdfStructureElement? label = null)
    {
        var format = ctx.Styles.FormatOf(p, inherited, alignOverride);
        if (p.Group != null) format.LeftIndent = Math.Min(format.LeftIndent, MostIndent(width));
        var style = format.Text;
        var align = format.Alignment;
        // The places of the lines are counted from the side they begin at. An alignment that was given is a side of the paper.
        bool fromRight = format.Language is { } its ? IsRightToLeft(its) : ctx.RightToLeft, turns = fromRight || MayTurn(p);
        if (fromRight) align = !format.AlignmentGiven || align == TextAlignment.Right ? TextAlignment.Left : align == TextAlignment.Left ? TextAlignment.Right : align;
        // Border lines and their padding lie inside the indents and take their room from the text.
        var insets = format.BorderInsets(width);
        double insetLeft = insets?.Left ?? 0, insetRight = insets?.Right ?? 0;
        double left = format.LeftIndent + insetLeft, lineWidth = Math.Max(1, width - format.LeftIndent - format.RightIndent - insetLeft - insetRight);
        double rightEdge = left + lineWidth;
        int cutsBefore = ctx.CutWords?.Count ?? 0;

        // The patterns that its words are divided by, and those that divide a word which would be cut after any letter otherwise, in a heading too. Null leaves everything as it is without them.
        HyphenationPatterns? hyphenation = null, unlessCut = null;
        if (ctx.Document is { Hyphenates: true } document)
        {
            hyphenation = unlessCut = document.PatternsFor(format.Language);
            if (hyphenation is null) ctx.MissedPatterns = true; else ctx.FoundPatterns = true;
            if (!format.Hyphenate) hyphenation = null;
        }
        bool otherLanguages = false;            // whether some words are in another language than the paragraph
        bool wholeWords = unlessCut != null;    // whether words are divided by patterns, of any language
        var lines = new List<LineFragment>();
        var current = new List<Piece>();
        // Spaces are kept wherever they are. Those that follow the last word wait here: where the line is broken
        // before the next word they are on neither line, and at the end of a line they are not drawn or counted.
        var pendingSpaces = new List<Piece>();
        // The text between two runs of spaces, tabs or line ends: a piece for each run it was given in. Where a line
        // may break inside it depends on the text on both sides of a place, in other runs too, so the pieces are
        // divided at those places when all of it is known. Most words have no character that makes one.
        var group = new List<Piece>();
        Piece? space = null;                // the space after the group, until it is known what follows it
        List<Piece>? moreSpaces = null;     // those after that one, where the formatting changes between two spaces
        int spacesHeld = 0;                 // how many runs of spaces in the group hold its words together
        bool oneLetterWords = ctx.Document is { KeepOneLetterWordsWithNext: true } owner && LineBreaks.IsForOneLetterWords(format.Language ?? owner.Language);
        bool groupMayBreak = false, groupIsCode = false; // a token that is marked as code keeps its word whole, in any font
        List<int>? places = null;
        (bool Known, bool? Is) address = default;    // not looked at
        bool numbered = false;  // a page number of a paragraph in a cell
        bool ownNumber = false; // a page number of a paragraph in the text, which shows the page that the paragraph starts on
        HashSet<Piece>? counted = null; // the page counts and page references, which the last pass may write again
        bool marked = false;    // the mark of a footnote
        // Where a word that is cut may be cut on the line that is being filled: after which piece and character, and the width up to there.
        List<(int Piece, int At, double Width)>? cutPlaces = null;

        // Where the first line starts. It is further right where the marker of a list would reach into its text.
        double firstStart = left + format.FirstLineIndent;
        double Indent() => lines.Count == 0 ? firstStart : left;
        // Beside a marker the first line can have no room at all: its text is on the next line then.
        bool NextHasMore() => besideMarker && lines.Count == 0 && firstStart > left + 0.01;
        double Available() => NextHasMore() ? rightEdge - firstStart : Math.Max(1, rightEdge - Indent());

        // Most pieces of a paragraph share one style; reuse its font object.
        ResolvedStyle? cachedStyle = null;
        PdfFont? cachedFont = null;
        // The width of the pieces in "current" after its last tab, the kerning between them included; of all of
        // them where it has no tab. A piece adds its width and one kerning value, and no line is measured twice.
        double usedWidth = 0;
        Piece? lastTab = null;  // the last tab in "current", and where it starts
        double tabStart = 0;
        // The numbers in "group" and "current", each with how much narrower it is than the room it is given where the line is broken; null where
        // numbers are given none (LayoutContext.PassesBefore). Of the text after the last tab, and of where that starts, that is the spare room.
        Dictionary<Piece, double>? numbers = null;
        double spare = 0, spareBefore = 0;
        double SpareOf(Piece pc) => numbers is null ? 0 : numbers.GetValueOrDefault(pc);
        Piece? before = null;   // the piece made last, which the next one follows
        int drawnBefore = -1;   // the last character drawn of the run that "before" is in; -1 where the run has none yet
        bool hasField = false;  // whether "current" has a form field

        PdfFont FontOf(ResolvedStyle s)
        {
            if (cachedFont is null || s != cachedStyle) { cachedFont = s.ToFont(divided: true); cachedStyle = s; }
            return cachedFont;
        }

        Piece? marker = null;
        double clearOfMarker = double.NegativeInfinity; // text that starts left of this would touch the marker
        if (p.ListMarker is { Length: > 0 } shown)
        {
            var font = style.Font.Fallback is null ? FontOf(style) : style.ToFont();
            bool box = p.IsCheckbox && (shown == Paragraph.Checked || shown == Paragraph.Unchecked);
            marker = new Piece { Text = shown, Style = style, Font = font, IsCheckbox = box, Width = box ? style.Size * 0.66 : font.MeasureWidth(shown) };
            // The marker stays in the indent, left of a border line on that side.
            marker.X = Math.Max(0, format.LeftIndent - marker.Width - style.Size * MarkerGap);
            // The spaces a marker ends with are not seen, and one that shows nothing is in nobody's way.
            string seen = shown.TrimEnd();
            double seenWidth = seen.Length == shown.Length ? marker.Width : font.MeasureWidth(seen);
            if (seenWidth > 0) clearOfMarker = marker.X + seenWidth + style.Size * LeastMarkerGap;
            // Text that starts with a word at the left starts where the line does, so it need not be laid out to see
            // whether it is clear of the marker. Other text is looked at below, when its first line is known. What shows
            // nothing is not what a text starts with.
            if (!besideMarker && firstStart < clearOfMarker && align is TextAlignment.Left or TextAlignment.Justify
                && p.Inlines.Count > 0 && p.Inlines[0] is { Kind: InlineKind.Text, Text: [> ' ' and var starts, ..] text }
                && (starts < '\u034F' || LineBreaks.WithoutHidden(text) is [> ' ', ..])) besideMarker = true;
            // The lines beneath start at the left indent, and so does the first one where the marker leaves it free: with
            // a first line that hangs out to the left, over the marker.
            if (besideMarker) firstStart = Math.Max(firstStart, left >= clearOfMarker ? left : marker.X + seenWidth + style.Size * MarkerGap);
        }

        // A piece of text that follows the piece made before it. Where the two are in one run, the font's
        // kerning between them is measured, as it is drawn.
        Piece MakePiece(string text, ResolvedStyle s, bool space, Inline? linkOf)
        {
            // Words that are said to be in the language that the paragraph has anyway are like all others.
            if (s.Extras?.Language is { } its && string.Equals(its, format.Language ?? ctx.Document?.Language, StringComparison.OrdinalIgnoreCase)) s = s with { Extras = s.Extras.InTheLanguageAround };
            var font = FontOf(s);
            text = font.Face.Joined(text);
            var pc = new Piece { Text = text, Style = s, Font = font, LinkOf = linkOf, Width = font.MeasureWidth(text), IsSpace = space };
            if (before is null || !pc.Joins(before)) drawnBefore = -1;
            int first = Piece.Drawn(font.Face, text, last: false);
            if (first >= 0)
            {
                if (drawnBefore >= 0) pc.Kern = ctx.Kerning(font.Face, drawnBefore, first) * font.Size;
                drawnBefore = Piece.Drawn(font.Face, text, last: true);
            }
            before = pc;
            return pc;
        }

        // Where the line ends when text of the given width is added to it, from the left edge of the paragraph's
        // room. The text after a tab decides where the tab ends.
        double EndWith(double more) =>
            lastTab is null ? Indent() + usedWidth + more : TabEnd(format.TabStops, tabStart, usedWidth + more, rightEdge, out _) + usedWidth + more;

        // The last tab of the line has all the text that follows it: its width and its leader are known. Unseen: how much of that width shows nothing.
        void SettleTab(double unseen = 0)
        {
            if (lastTab is null) return;
            double start = tabStart - spareBefore;
            lastTab.Width = TabEnd(format.TabStops, start, usedWidth - spare - unseen, rightEdge, out var leader, out var alignment) - start;
            lastTab.Leader = leader;
            // For numbers that are written again in their places (LayoutContext.Write, OwnPageNumbers).
            if ((counted != null || ownNumber) && alignment != TabAlignment.Left)
                for (int k = current.Count - 1; k >= 0 && !ReferenceEquals(current[k], lastTab); k--)
                    if (ownNumber && current[k].Number != null || counted?.Contains(current[k]) == true) (ctx.AtStops ??= new(ReferenceEqualityComparer.Instance))[current[k]] = (alignment == TabAlignment.Right ? 1 : 0.5, current);
        }

        // Ends the line. Where it is broken at a soft hyphen, the hyphen is drawn at its end, in the style of the
        // text the soft hyphen is in.
        void FinishLine(bool hardBreak, Piece? softHyphen = null)
        {
            // A font without "-" draws no hyphen there: the soft hyphen is a place to break, not a character of the text.
            if (softHyphen != null && softHyphen.Font.Face.Has('-'))
            {
                var hyphen = new Piece { Text = "-", Style = softHyphen.Style, Font = softHyphen.Font, HyphenOf = softHyphen.LinkOf, Width = HyphenWidth(softHyphen), IsHyphen = true };
                current.Add(hyphen);
                usedWidth += hyphen.Width;
            }
            // The room between a box and its text is none of the line where the text is on the next one.
            if (hasField && current is [.., FieldPiece { Gap: > 0 } box])
            {
                usedWidth -= box.Gap;
                (box.Width, box.Gap) = (box.Width - box.Gap, 0);
            }
            double unseen = current.Count > 0 ? current[^1].SpaceAfterLast : 0;
            SettleTab(unseen);
            var line = new LineFragment();
            double avail = Available(), indent = Indent();
            // The spaces that justifying makes wider: all but those the line starts with.
            int stretched = 0;
            bool started = false;
            double used = 0;
            foreach (var pc in current)
            {
                if (!pc.IsSpace) started = true;
                else if (started) stretched += pc.Text.Length;
                used += pc.Kern + pc.Width;
            }
            double extra = avail - (used - unseen);
            if (hasField && extra > 0) extra = Stretch(extra);
            // Tabs position text explicitly, so alignment and justification do not apply to such lines.
            var lineAlign = lastTab != null ? TextAlignment.Left : align;
            if (lineAlign == TextAlignment.Justify && !hardBreak && stretched > 0 && extra > 0) line.SpaceExtra = extra / stretched;
            double x = indent + lineAlign switch { TextAlignment.Center => extra / 2, TextAlignment.Right => extra, _ => 0 };
            started = false;
            foreach (var pc in current)
            {
                if (!pc.IsSpace) started = true;
                else if (started) pc.Width += line.SpaceExtra * pc.Text.Length;
                pc.X = x + pc.Kern;
                x = pc.X + pc.Width;
            }
            // Line metrics come from the tallest font on the line (or the paragraph font when empty).
            double natural = 0, ascent = 0, descent = 0;
            PdfFont? lastFont = null;
            foreach (var pc in current)
            {
                if (ReferenceEquals(pc.Font, lastFont)) continue;
                lastFont = pc.Font;
                natural = Math.Max(natural, lastFont.LineHeight);
                ascent = Math.Max(ascent, lastFont.Ascent);
                descent = Math.Max(descent, lastFont.Descent);
            }
            // Where all of the line is raised or lowered, its place is that of its letters: beside no other text it would
            // only run into the line above or beneath it. The line is as high as before, unless it has both.
            if (current.Count > 0 && current.TrueForAll(pc => pc.Style.Shift != 0))
            {
                double up = current.Max(pc => pc.Font.Ascent + pc.Style.Rise), down = current.Max(pc => pc.Font.Descent - pc.Style.Rise);
                natural += Math.Max(0, up + down - ascent - descent);
                (ascent, descent) = (up, down);
            }
            if (lastFont is null)
            {
                var own = style.ToFont();
                natural = own.LineHeight; ascent = own.Ascent; descent = own.Descent;
            }
            line.Height = format.LineHeight is > 0 ? format.LineHeight.Value : natural * format.LineSpacing;
            line.Baseline = (line.Height - (ascent + descent)) / 2 + ascent;
            // A form field is not cut off by the line it is in, whatever height that was given.
            if (hasField)
            {
                double above = line.Baseline, beneath = line.Height - line.Baseline;
                foreach (var pc in current)
                    if (pc is FieldPiece field) (above, beneath) = (Math.Max(above, field.Height - field.Below + FieldPiece.Apart), Math.Max(beneath, field.Below + FieldPiece.Apart));
                // On a page that a field fills, the space that the line has beside it gives way first. Then the fields go up or down to
                // where the line has room for them, and are made lower: one can reach far above the line of the text, and another far beneath it.
                double room = FieldRoomIn(ctx);
                if (above + beneath > room + 0.01 && room >= LeastImageRoom)
                {
                    var fields = current.OfType<FieldPiece>().ToList();
                    // Nothing is seen of a space or a tab, however large its text is.
                    if (current.Exists(static pc => pc.IsTab || pc.IsSpace))
                    {
                        var seen = current.FindAll(static pc => !pc.IsTab && !pc.IsSpace);
                        (ascent, descent) = (seen.Max(pc => pc.Font.Ascent), seen.Max(pc => pc.Font.Descent));
                    }
                    above = Math.Max(ascent, fields.Max(field => field.Height - field.Below) + FieldPiece.Apart);
                    beneath = Math.Max(descent, fields.Max(field => field.Below) + FieldPiece.Apart);
                    if (above + beneath > room)
                    {
                        beneath = Math.Max(descent, room - above);
                        above = Math.Max(ascent, room - beneath);
                        double up = above - FieldPiece.Apart, down = beneath - FieldPiece.Apart;
                        foreach (var field in fields)
                        {
                            field.Below = Math.Min(down, Math.Max(field.Below, field.Height - up));
                            field.Height = Math.Min(field.Height, field.Below + up);
                        }
                    }
                }
                (line.Height, line.Baseline) = (above + beneath, above);
                hasField = false;
            }
            line.Pieces = current;
            lines.Add(line);
            current = new List<Piece>();
            usedWidth = spare = 0;
            lastTab = null;
            pendingSpaces.Clear();
        }

        // Form fields without a width share what the line has left, but for those before a tab. Gives what is left then.
        double Stretch(double extra)
        {
            int from = current.FindLastIndex(static pc => pc.IsTab) + 1, sharing = 0;
            for (int k = from; k < current.Count; k++) if (current[k] is FieldPiece { Stretches: true }) sharing++;
            if (sharing == 0) return extra;
            for (int k = from; k < current.Count; k++) if (current[k] is FieldPiece { Stretches: true } field) field.Width += extra / sharing;
            return 0;
        }

        // The width of the hyphen that is drawn where the line breaks at the soft hyphen that ends a piece.

        double Spaces()
        {
            double w = 0;
            foreach (var sp in pendingSpaces) w += sp.Kern + sp.Width;
            return w;
        }

        // How far the line reaches from its indent with text of the given width added to what it holds.
        double Reach(double more) => lastTab != null ? EndWith(more) - Indent() : usedWidth + more;

        // Puts the spaces that wait and the pieces of the group from "from" up to "to" on the line.
        void Place(int from, int to)
        {
            foreach (var sp in pendingSpaces) { current.Add(sp); usedWidth += sp.Kern + sp.Width; }
            pendingSpaces.Clear();
            for (int k = from; k < to; k++)
            {
                current.Add(group[k]);
                usedWidth += group[k].Kern + group[k].Width + SpareOf(group[k]);
                spare += SpareOf(group[k]);
            }
        }

        // Nothing is kerned across the end of a line: not the first character a line starts with.
        void StartsLine(int from)
        {
            for (int k = from; k < group.Count; k++)
            {
                group[k].Kern = 0;
                if (Piece.Drawn(group[k].Font.Face, group[k].Text, last: false) >= 0) break;
            }
        }

        // Divides the pieces of the group at the places where a line may break, so that each place is the end of a
        // piece. A part of a piece is kerned with the part before it as the run is drawn: as one string.
        // Without patterns only where a character makes a place.
        // Returns the piece that starts where piece "s" did.
        int DivideGroup(HyphenationPatterns? patterns = null, int s = 0)
        {
            if (!groupMayBreak && patterns is null) return s;
            groupMayBreak = false;
            // The mark of a footnote is no part of the word before it. A number of any kind stays whole, and what is beside it breaks as beside digits: "A-ii" is no word with a hyphen.
            string text = patterns != null ? string.Concat(group.Select(static piece => piece.Target is Footnote ? new string(' ', piece.Text.Length) : piece.Text))
                // Beside Chinese and Japanese the mark of a footnote stays with the character before it, as an accent does.
                : marked && group.Exists(static piece => LineBreaks.MayHaveIdeographs(piece.Text)) ? string.Concat(group.Select(piece =>
                    piece.Target is Footnote ? new string('\u0301', piece.Text.Length) : numbers?.ContainsKey(piece) == true ? new string('0', piece.Text.Length) : piece.Text))
                : numbers != null ? string.Concat(group.Select(piece => numbers.ContainsKey(piece) ? new string('0', piece.Text.Length) : piece.Text))
                : group.Count == 1 ? group[0].Text : string.Concat(group.Select(piece => piece.Text));
            (places ??= new List<int>()).Clear();
            if (patterns != null) patterns.Find(text, places); else LineBreaks.Find(text, places);
            if (places.Count == 0) return s;
            var divided = new List<Piece>(group.Count + places.Count);
            int at = 0, next = 0, drawnBefore = -1, start = s;
            Piece? previousPiece = null;
            foreach (var pc in group)
            {
                if (s-- == 0) start = divided.Count;
                int end = at + pc.Text.Length, from = 0;
                var face = pc.Font.Face;
                // The last character drawn before the piece in its run, as MakePiece found it.
                if (previousPiece is null || !pc.Joins(previousPiece)) drawnBefore = -1;
                previousPiece = pc;
                while (true)
                {
                    bool place = next < places.Count && places[next] <= end;
                    int to = place ? places[next++] - at : pc.Text.Length;
                    var part = pc;
                    if (from > 0 || to < pc.Text.Length)
                    {
                        string sub = pc.Text[from..to];
                        part = new Piece { Text = sub, Style = pc.Style, Font = pc.Font, LinkOf = pc.LinkOf, IsSpace = pc.IsSpace, Width = pc.Font.MeasureWidth(sub), Kern = pc.Kern };
                        int first = Piece.Drawn(face, sub, last: false);
                        if (first < 0) part.Kern = 0;
                        else if (from > 0) part.Kern = drawnBefore >= 0 ? ctx.Kerning(face, drawnBefore, first) * pc.Font.Size : 0;
                        if (first >= 0) drawnBefore = Piece.Drawn(face, sub, last: true);
                    }
                    else if (Piece.Drawn(face, pc.Text, last: true) is int last && last >= 0) drawnBefore = last;
                    // What the group was divided at before stays a place.
                    if (patterns is null) part.BreakAfter = place;
                    else if (to >= pc.Text.Length && pc.BreakAfter) (part.BreakAfter, part.Hyphenated) = (true, pc.Hyphenated);
                    else (part.BreakAfter, part.Hyphenated) = (place, place);
                    divided.Add(part);
                    from = to;
                    if (to >= pc.Text.Length) break;
                }
                at = end;
            }
            group.Clear();
            group.AddRange(divided);
            return start;
        }

        // Whether the patterns may divide the word: not a link, unless it would be cut otherwise, nor a number of a page or code. A font without "-" could not show it.
        bool IsWord(bool orCut)
        {
            if (groupIsCode) return false;
            foreach (var pc in group)
                if (!orCut && pc.LinkOf != null && pc.Target is not Footnote || pc.Number != null || pc.OfNumber || !pc.Font.Face.Has('-') || IsCode(pc)) return false;
            return true;
        }

        // A text whose letters are all equally wide counts as code, unless the program asked for its words to be divided.
        bool IsCode(Piece pc) => !format.HyphenateAsked && pc.Font.Face is var face && face.Has('i') && face.Has('W') && face.GetAdvance('i') == face.GetAdvance('W');

        // Whether a word may be divided by patterns after what its line holds, though it could go to the next line whole. Not where that leaves little room
        // empty. Not at the end of a third line in a row either, nor the last word of a paragraph, which would leave a part of a word alone on a line,
        // unless the line would be torn apart or left empty by a third.
        bool MayDivide(int s, double room, bool last)
        {
            double empty = room - Reach(0), word = 0;
            int spaces = 0;
            foreach (var pc in current) if (pc.IsSpace) spaces += pc.Text.Length;
            // Wider spaces are seen sooner than a ragged edge.
            bool justified = align == TextAlignment.Justify && lastTab is null;
            if (justified ? empty <= spaces * style.Size * 0.08 : empty <= Math.Min(style.Size * 2, lineWidth / 8)) return false;
            if (justified ? empty > spaces * style.Size * 0.4 : empty > lineWidth / 3) return true;
            if (lines.Count > 1 && lines[^1].EndsWithHyphen && lines[^2].EndsWithHyphen) return false;
            for (int k = s; k < group.Count; k++) word += group[k].Kern + group[k].Width;
            return !last || word > lineWidth;
        }

        // The spaces that a paragraph's text goes on after: the line may break at them, unless they hold the word that follows to the one before.
        void PlaceSpaces(in Token next)
        {
            if (next.Kind == TokenKind.Word && group.Count > 0 && Hold(next))
            {
                group.Add(space!);
                if (moreSpaces != null) group.AddRange(moreSpaces);
                spacesHeld++;
            }
            else
            {
                PlaceGroup();
                pendingSpaces.Add(space!);
                if (moreSpaces != null) pendingSpaces.AddRange(moreSpaces);
            }
            space = null;
            moreSpaces?.Clear();
        }

        // Whether the spaces after the group hold its last word and the next one together.
        bool Hold(in Token next)
        {
            var end = group[^1];
            bool stays = LineBreaks.StaysWithBefore(next.Text);
            if (!stays && !LineBreaks.KeepsNext(end.Text) && !(KeepsOneLetter(end) && LineBreaks.IsOneLetter(end.Text))) return false;
            return (stays || StartsWord()) && !next.IsCode && !groupIsCode && !end.IsSpace && end.Target is not Footnote && spacesHeld < LineBreaks.MostHeld;
        }

        bool KeepsOneLetter(Piece pc) => pc.Style.Extras?.Language is { } its ? ctx.Document is { KeepOneLetterWordsWithNext: true } && LineBreaks.IsForOneLetterWords(its) : oneLetterWords;

        // The patterns for a group in a paragraph with words in several languages: those for the language that most of its letters are in.
        void FindPatterns()
        {
            if (ctx.Document is not { Hyphenates: true } document) return;
            string? language = null;
            int most = 0;
            for (int k = 0; k < group.Count;)
            {
                string? its = group[k].Style.Extras?.Language;
                int letters = 0;
                for (; k < group.Count && group[k].Style.Extras?.Language == its; k++) if (group[k].Target is not Footnote) letters += group[k].Text.Count(char.IsLetter);
                if (letters > most) (language, most) = (its, letters);
            }
            if (most == 0) return;
            unlessCut = document.PatternsFor(language ?? format.Language);
            hyphenation = format.Hyphenate ? unlessCut : null;
            if (unlessCut is null) ctx.MissedPatterns = true; else ctx.FoundPatterns = wholeWords = true;
        }

        // Whether nothing but a space, or the start of the group, is before its last piece.
        bool StartsWord() => group.Count == 1 || group[^2].IsSpace;

        // Whether a line has room for the group from piece "s" to its next place to break.
        bool FitsALine(int s)
        {
            double wide = 0;
            for (int k = s; k < group.Count && wide <= lineWidth + 0.01; k++)
            {
                wide += group[k].Kern + group[k].Width + SpareOf(group[k]);
                if (group[k].BreakAfter) return wide - group[k].SpaceAfterLast + (group[k].EndsWithSoftHyphen ? HyphenWidth(group[k]) : 0) <= lineWidth + 0.01;
            }
            return wide - group[^1].SpaceAfterLast <= lineWidth + 0.01;
        }

        // Where words that spaces hold together from piece "s" on are parted: at the last of these spaces that the line has room up to, else at the
        // first, if the word before that is wider than a line, or "orFirst" is true. 0 where the words are not parted here.
        int WherePart(int s, bool orFirst)
        {
            int first = 0, fits = 0;
            double room = Available() + 0.01, w = Spaces(), word = 0;
            for (int k = s; k < group.Count; k++)
            {
                if (group[k].IsSpace && k > s && !group[k - 1].IsSpace)
                {
                    if (first == 0) (first, word) = (k, w - Spaces() - group[k - 1].SpaceAfterLast);
                    if (Reach(w) - group[k - 1].SpaceAfterLast > room) break;
                    fits = k;
                }
                w += group[k].Kern + group[k].Width + SpareOf(group[k]);
            }
            return fits > 0 ? fits : orFirst || word > lineWidth + 0.01 ? first : 0;
        }

        // Words that spaces hold together have no room on a line of their own from piece "s" on: the line may break at one
        // of these spaces after all, before a word is divided or cut.
        void PartAtSpace(int s, int from, bool last)
        {
            int to = from;
            while (to < group.Count && group[to].IsSpace) to++;
            var (between, rest) = (group.GetRange(from, to - from), group.GetRange(to, group.Count - to));
            group.RemoveRange(from, group.Count - from);
            group.RemoveRange(0, s);
            int left = 0;
            for (int k = 1; k < rest.Count; k++) if (rest[k].IsSpace && !rest[k - 1].IsSpace) left++;
            spacesHeld = 0;
            PlaceGroup();
            pendingSpaces.AddRange(between);
            group.AddRange(rest);
            spacesHeld = left;
            PlaceGroup(last);
        }

        void PlaceGroup(bool last = false)
        {
            if (group.Count == 0) return;
            if (otherLanguages) FindPatterns();
            DivideGroup();
            bool looked = false;
            if (hyphenation != null)
            {
                // Only a word that has no room is looked up: one or none in a line.
                double all = Spaces();
                foreach (var pc in group) all += pc.Kern + pc.Width + SpareOf(pc);
                looked = Reach(all) - group[^1].SpaceAfterLast > Available() + 0.01 && IsWord(orCut: false);
                if (looked) DivideGroup(hyphenation);
            }
            int s = 0;
            while (s < group.Count)
            {
                // What the line holds, and the spaces that wait, come before the group on this line.
                bool behind = current.Count > 0 || pendingSpaces.Count > 0;
                if (!behind) StartsLine(s);
                double room = Available() + 0.01, w = Spaces();
                bool divide = !looked || !behind || MayDivide(s, room - 0.01, last);
                // The furthest place to break at which the line fits, with the hyphen where it is a soft hyphen; or the end of the group.
                int fit = s;
                for (int k = s; k < group.Count; k++)
                {
                    w += group[k].Kern + group[k].Width + SpareOf(group[k]);
                    if (Reach(w) - group[k].SpaceAfterLast > room) break;
                    if (k == group.Count - 1) fit = group.Count;
                    else if (group[k].BreakAfter && (divide || !group[k].Hyphenated) && (!group[k].EndsWithSoftHyphen || Reach(w + HyphenWidth(group[k])) <= room)) fit = k + 1;
                }
                if (fit == group.Count) { Place(s, fit); break; }
                if (fit > s)
                {
                    Place(s, fit);
                    FinishLine(false, group[fit - 1].EndsWithSoftHyphen ? group[fit - 1] : null);
                    s = fit;
                }
                else if (behind)
                {
                    // Nothing of the group fits after what the line holds: the line is broken at the spaces before
                    // it. That holds for the spaces a paragraph starts with too, though no line ends there: the
                    // word starts the line instead. Words that spaces hold together and that the next line has no room for either are
                    // taken apart here, so that they are where they would be without that.
                    if (spacesHeld > 0 && !FitsALine(s) && WherePart(s, orFirst: false) is > 0 and var here) { PartAtSpace(s, here, last); return; }
                    if (current.Count > 0) { FinishLine(false); lines[^1].EndsWord = true; }
                    pendingSpaces.Clear();
                }
                // Nor does it fit after the marker of a list, which then has the first line to itself.
                else if (NextHasMore()) FinishLine(false);
                else if (spacesHeld > 0 && WherePart(s, orFirst: true) is > 0 and var held) { PartAtSpace(s, held, last); return; }
                // Before a word is cut after any letter, the patterns say where else it can be divided.
                else if (!looked && unlessCut != null && IsWord(orCut: true)) (s, looked) = (DivideGroup(unlessCut, s), true);
                else s = Cut(s);
            }
            pendingSpaces.Clear();
            group.Clear();
            groupIsCode = false;
            spacesHeld = 0;
            address = default;
        }

        // A piece made of a part of another, which keeps its kerning where it starts with the other's start.
        Piece Part(Piece pc, int from, int to)
        {
            var part = new Piece
            {
                Text = pc.Text[from..to], Style = pc.Style, Font = pc.Font, LinkOf = pc.LinkOf, IsSpace = pc.IsSpace,
                Number = pc.Number is { } own ? own with { DigitsBefore = own.DigitsBefore + from } : null,
                Width = pc.Font.MeasureWidth(pc.Text[from..to]), Kern = from == 0 ? pc.Kern : 0, BreakAfter = to == pc.Text.Length && pc.BreakAfter, Hyphenated = to == pc.Text.Length && pc.Hyphenated, OfNumber = pc.OfNumber,
            };
            // The last pass may write the number again: each part its own share of it.
            if (numbers?.ContainsKey(pc) == true && ctx.Numbers.FindLastIndex(number => ReferenceEquals(number.Piece, pc)) is >= 0 and var at)
            {
                var whole = ctx.Numbers[at];
                ctx.Numbers.Add(whole with { Piece = part, From = whole.From + from, To = to == pc.Text.Length ? whole.To : whole.From + to });
                numbers[part] = 0;
            }
            return part;
        }

        // Rule 8. The group from piece "s" on starts a line and has no place to break at which the line fits. It is
        // cut, a line at a time, after the last of the characters that end the pieces of an address or a number in
        // the second half of what fits, else after the last character that fits: at least one to a line, never
        // inside a surrogate pair and never before a combining mark. That goes on until what is left has a place
        // to break on its line, or ends there. Returns the piece that what is left starts with.
        int Cut(int s)
        {
            int k = s, c = 0;   // where the line starts: in piece k, at character c
            bool cutOnce = false;
            string? whole = ctx.InCell ? WordFrom(group, s, ref address) : null;    // null once a warning of the cut is certain, or none can come
            double start = Indent();
            while (true)
            {
                double room = Available() + 0.01, w = 0, fitWidth = 0;
                int fitPiece = k, fitAt = c, fitted = 0, previousBase = -1, j = k;
                bool drawn = false, rest = false, over = false;
                var cuts = cutPlaces ??= new();
                cuts.Clear();
                for (; j < group.Count && !over; j++)
                {
                    var pc = group[j];
                    var face = pc.Font.Face;
                    string text = pc.Text;
                    int i = j == k ? c : 0, previous = -1;
                    if (i == 0 && drawn) w += pc.Kern;
                    while (i < text.Length)
                    {
                        // A character with the combining marks after it, which stay with it.
                        Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out int length);
                        int end = i + length, first = rune.Value;
                        double width = 0;
                        while (true)
                        {
                            int cp = face.Printable(rune.Value);
                            if (cp >= 0)
                            {
                                width += ((previous >= 0 ? face.GetKerning(previous, cp) : 0) + face.GetAdvance(cp)) * pc.Font.Size + pc.Font.LetterSpacing;
                                previous = cp;
                            }
                            if (end >= text.Length || Rune.DecodeFromUtf16(text.AsSpan(end), out rune, out length) != System.Buffers.OperationStatus.Done || !LineBreaks.StaysWithLetter(rune)) break;
                            end += length;
                        }
                        // Two slashes stay together.
                        if (first is '/' or '\\' && first == previousBase) cuts.RemoveAt(cuts.Count - 1);
                        if (w + width > room && fitted > 0) { over = true; break; }
                        w += width;
                        drawn |= previous >= 0;
                        (fitPiece, fitAt, fitWidth) = (j, end, w);
                        fitted++;
                        if (LineBreaks.IsCutAfter(first)) cuts.Add((j, end, w));
                        previousBase = first;
                        i = end;
                    }
                    if (over) break;
                    // What is left ends on this line, or has a place to break on it. The first line is cut whatever
                    // the measuring of the group said, so that every call makes a line.
                    if (j == group.Count - 1) rest = true;
                    else if (cutOnce && pc.BreakAfter && (!pc.EndsWithSoftHyphen || w + HyphenWidth(pc) <= room)) rest = true;
                    if (rest) break;
                }
                if (rest && cutOnce)
                {
                    if (c > 0) group[k] = Part(group[k], c, group[k].Text.Length);
                    return k;
                }
                // The place to cut: where the last such character ends, if it is in the second half, else where what fits ends.
                var (cutPiece, cutAt) = !rest && cuts.Count > 0 && cuts[^1].Width >= fitWidth / 2 ? (cuts[^1].Piece, cuts[^1].At) : (fitPiece, fitAt);
                bool started = false;
                for (int n = k; n <= cutPiece; n++)
                {
                    int from = n == k ? c : 0, to = n == cutPiece ? cutAt : group[n].Text.Length;
                    if (to <= from) continue;
                    var part = from == 0 && to == group[n].Text.Length ? group[n] : Part(group[n], from, to);
                    if (!started) part.Kern = 0;
                    started |= Piece.Drawn(part.Font.Face, part.Text, last: false) >= 0;
                    current.Add(part);
                    usedWidth += part.Kern + part.Width;
                }
                if (rest) return group.Count;
                FinishLine(false);
                if (whole != null) NoteCut(ctx, group, s, cutPiece, cutAt, ref whole, address.Is != null, lines[^1], start + format.RightIndent + insetRight);
                cutOnce = true;
                (k, c) = cutAt >= group[cutPiece].Text.Length ? (cutPiece + 1, 0) : (cutPiece, cutAt);
                if (k >= group.Count) return k;
            }
        }

        void PlaceField(Inline inline, int at, ResolvedStyle s)
        {
            var field = (FormField)inline.Target!;
            var (high, below) = field.HeightAt(s.Size);
            // One that is taller than the room is made as low as that is. The line then goes by a size of text that the field has at that height.
            double most = FieldRoomIn(ctx) - 2 * FieldPiece.Apart, inLine = s.Size;
            if (high > most && FieldRoomIn(ctx) >= LeastImageRoom)
            {
                inLine *= most / high;
                (high, below) = field.IsButton ? (most, most * 0.14) : (most, Math.Max(0, below - high + most));
            }
            double wide = field.IsButton ? high : field.Width ?? FormField.LeastWidth;
            // It goes to the next line as a word does, and there it is no wider than the line.
            if ((current.Count > 0 || pendingSpaces.Count > 0) && Reach(Spaces() + Math.Min(wide, lineWidth)) > Available() + 0.01)
            {
                if (current.Count > 0) { FinishLine(false); lines[^1].EndsWord = true; }
                pendingSpaces.Clear();
            }
            if (current.Count == 0 && NextHasMore() && wide > Available() + 0.01) FinishLine(false);
            foreach (var sp in pendingSpaces) { current.Add(sp); usedWidth += sp.Kern + sp.Width; }
            pendingSpaces.Clear();
            // The first line can be wider than the others: a box with a label stands beside their indent. That can be wider than all of the room.
            double across = current.Count == 0 ? Math.Max(1, Math.Min(Available(), width - format.RightIndent - insetRight - Indent())) : lineWidth;
            wide = Math.Min(wide, across);
            // A box that is wider than the line stays square.
            if (field.IsButton && high > wide)
            {
                inLine *= wide / high;
                (high, below) = (wide, wide * 0.14);
            }
            // What follows a box stands a little apart from it, where the text does not start with a space.
            double gap = field.IsButton && at + 1 < p.Inlines.Count && p.Inlines[at + 1] is { Kind: InlineKind.Text, Text: [not (' ' or '\t' or '\n' or '\r'), ..] } ? Math.Min(inLine * 0.4, across - wide) : 0;
            var (says, ofButton) = WordsFor(p, at, field);
            current.Add(new FieldPiece
            {
                // A line under the text around it has nothing to do in a field, and neither has a place above or beneath that text.
                Field = field, LinkOf = inline, Style = s with { Underline = false, Shift = 0, Extras = null }, Font = FontOf(s with { Underline = false, Shift = 0, Size = inLine, Extras = null }),
                Width = wide + gap, Gap = gap, Height = high, Below = below, Says = says, OfButton = ofButton,
                Alignment = field is TextField text ? text.Alignment ?? (fromRight && align != TextAlignment.Center ? align == TextAlignment.Right ? TextAlignment.Left : TextAlignment.Right : align) : fromRight ? TextAlignment.Right : TextAlignment.Left,
            });
            usedWidth += wide + gap;
            before = null;
            hasField = true;
        }

        // Leaves the first lines of the paragraph and ends the last of them with "…": after the last whole word that has room with it or, where
        // the line has one word alone, inside that, but never inside a number. The marks of footnotes that are left out follow it, so that no note is lost.
        void Shorten(int most)
        {
            // A marker alone on the first line is no line of text.
            if (besideMarker && lines[0].Pieces.Count == 0 && ++most >= lines.Count) return;
            var rest = lines.GetRange(most, lines.Count - most);
            lines.RemoveRange(most, rest.Count);
            if (rest.TrueForAll(static line => line.Pieces.TrueForAll(static pc => pc.IsBlank))) return;
            var last = lines[^1];
            lines.RemoveAt(lines.Count - 1);
            var kept = last.Pieces;
            var leftOut = new List<Piece>();
            var marks = new List<Piece>();
            void TakeOff(int from)
            {
                var off = kept.GetRange(from, kept.Count - from);
                kept.RemoveRange(from, off.Count);
                leftOut.InsertRange(0, off.Where(static pc => !IsMark(pc)));
                marks.InsertRange(0, off.Where(IsMark));
            }
            // The line has none of its last piece but the first characters.
            void CutLast(int to)
            {
                var pc = kept[^1];
                TakeOff(kept.Count - 1);
                if (to == 0) return;
                leftOut[0] = Part(pc, to, pc.Text.Length);
                kept.Add(Part(pc, 0, to));
            }
            static bool IsMark(Piece pc) => pc.Target is Footnote;

            // The line as it was before it was finished: justifying did not make its spaces wider, nor did a field take what was left of it.
            bool started = false;
            foreach (var pc in kept)
            {
                if (!pc.IsSpace) started = true;
                else if (started) pc.Width -= last.SpaceExtra * pc.Text.Length;
                if (pc is FieldPiece { Stretches: true }) pc.Width = Math.Min(pc.Width, FormField.LeastWidth);
            }
            int size = kept.Count;
            foreach (var line in rest.Prepend(last))
            {
                if (line != last) kept.AddRange(line.Pieces);
                if (line.EndsWord) kept.Add(new Piece { Text = " ", Style = style, Font = FontOf(style), IsSpace = true });
            }
            TakeOff(size);
            // The part of a word that the patterns divided is left out with the rest of it, where the line has another word.
            if (last.EndsHyphenated)
            {
                int word = kept.Count - 2;
                while (word > 0 && kept[word - 1] is { IsSpace: false, IsTab: false }) word--;
                if (word > 0) TakeOff(word);
            }

            Piece end;
            double after; // the width of the "…" and of what follows it
            while (true)
            {
                // Nothing stands before the "…" that joins the text to what is left out: a space, a comma, a dash.
                while (kept.Count > 0 && kept[^1] is not FieldPiece && !IsMark(kept[^1]))
                {
                    int to = kept[^1].IsHyphen ? 0 : kept[^1].Text.AsSpan().TrimEnd(" ,;:-\u2013\u2014/(\u00AD").Length;
                    if (to > 0 && to == kept[^1].Text.Length) break;
                    CutLast(to);
                }
                // It looks as the words before it do.
                var look = (kept.FindLast(static pc => !IsMark(pc) && pc is not FieldPiece && !pc.IsTab)?.Style ?? style) with { Shift = 0 };
                var font = FontOf(look);
                string dots = font.Face.Has('\u2026') ? "\u2026" : "...";
                end = new ShortenedPiece { Text = dots, Style = look, Font = font, Width = font.MeasureWidth(dots), IsHyphen = true, LeftOut = leftOut, Of = p };
                after = end.Width + marks.Sum(static pc => pc.Width) + Math.Max(0, marks.Count - 1) * (marks.Count > 0 ? CommaOf(marks[0]).Width : 0);
                (current, usedWidth, spare, spareBefore, lastTab) = (kept, 0, 0, 0, null);
                foreach (var pc in kept)
                {
                    usedWidth += pc.Kern + pc.Width + SpareOf(pc);
                    spare += SpareOf(pc);
                    if (pc.IsTab) (lastTab, tabStart, usedWidth, spare) = (pc, pc.X, 0, 0);
                }
                if (kept.Count == 0 || Reach(after) <= Available() + 0.01 && !InsideNumber()) break;
                // The last word goes, with all that it is made of; or, where the line has no other, its last character.
                int word = kept.Count - 1;
                while (word > 0 && kept[word - 1] is { IsSpace: false, IsTab: false }) word--;
                if (word > 0 || IsMark(kept[^1]) || kept[^1] is FieldPiece) TakeOff(word > 0 ? word : kept.Count - 1);
                else
                {
                    string text = kept[^1].Text;
                    int to = text.Length;
                    do to -= to > 1 && char.IsLowSurrogate(text[to - 1]) ? 2 : 1;
                    while (to > 0 && Rune.DecodeFromUtf16(text.AsSpan(to), out var next, out _) == System.Buffers.OperationStatus.Done && LineBreaks.StaysWithLetter(next));
                    CutLast(to);
                }
            }
            current.Add(end);
            for (int n = 0; n < marks.Count; n++)
            {
                if (n > 0) current.Add(CommaOf(marks[n]));
                marks[n].Kern = 0;
                current.Add(marks[n]);
            }
            usedWidth += after;
            hasField = current.Exists(static pc => pc is FieldPiece);
            FinishLine(true);

            Piece CommaOf(Piece mark) => new() { Text = ",", Style = mark.Style, Font = mark.Font, Width = mark.Font.MeasureWidth(",") };
            // "1,250…" for 1,250,000 would be another number, "2027…" for 2027-06-30 another date, and "xv…" for xviii another page.
            bool InsideNumber()
            {
                if (kept[^1].OfNumber && leftOut is [{ OfNumber: true }, ..]) return true;
                const string joins = " .,:/'-\u2019\u00A0\u202F\u2010\u2011\u2012\u2013\u2212";
                string text = string.Concat(kept.TakeLast(3).Select(static pc => pc.Text)), next = string.Concat(leftOut.Take(3).Select(static pc => pc.Text));
                ReadOnlySpan<char> before = text.AsSpan().TrimEnd(joins), after = next.AsSpan().TrimStart(joins);
                return text.Length - before.Length + next.Length - after.Length <= 1 && before is [.., >= '0' and <= '9'] && after is [>= '0' and <= '9', ..];
            }
        }

        // Asked once for all of the text, which costs less than for each word. A carried value is not in it.
        bool ideographs = false, holds = oneLetterWords;    // holds: whether a space may hold two words together
        foreach (var inline in p.Inlines)
        {
            ideographs |= inline.Kind == InlineKind.CarriedValue || LineBreaks.MayHaveIdeographs(inline.Text);
            holds |= ideographs || LineBreaks.MayHoldWords(inline.Text);
            if (inline.Style?.Language is null) continue;
            otherLanguages = true;
            holds |= ctx.Document is { KeepOneLetterWordsWithNext: true } && LineBreaks.IsForOneLetterWords(inline.Style.Language);
        }
        foreach (var t in Tokenize(p, ctx, style, turns))
        {
            if (space != null && t.Kind != TokenKind.Space) PlaceSpaces(t);
            switch (t.Kind)
            {
                case TokenKind.Space when !holds: PlaceGroup(); pendingSpaces.Add(MakePiece(t.Text, t.Style, true, t.LinkOf)); break;
                case TokenKind.Space:
                    var made = MakePiece(t.Text, t.Style, true, t.LinkOf);
                    if (space is null) space = made; else (moreSpaces ??= new()).Add(made);
                    break;
                case TokenKind.Word:
                    bool ownPage = t.Field is InlineKind.PageNumber or InlineKind.DocumentPageNumber;
                    group.Add(MakePiece(t.Text, t.Style, false, t.LinkOf));
                    if (ownPage && !ctx.InFurniture)
                    {
                        group[^1].Number = new(t.Text, t.Target!, t.Field == InlineKind.DocumentPageNumber);
                        if (ctx.InCell) (numbered, ctx.FontsInCells[t.Target!]) = (true, group[^1].Font);
                        else ownNumber = true;
                    }
                    if (t.Field is InlineKind.PageCount or InlineKind.PageReference or InlineKind.DocumentPageCount)
                    {
                        (counted ??= new(ReferenceEqualityComparer.Instance)).Add(group[^1]);
                        ctx.Numbers.Add(new(group[^1], t.Field switch { InlineKind.PageCount => ctx.Run, InlineKind.DocumentPageCount => ctx.PageCounts.Count - 1, _ => null }, t.Target));
                    }
                    if (ctx.PassesBefore != null && t.Field is not (InlineKind.Text or InlineKind.Footnote or InlineKind.NoteNumber or InlineKind.CarriedValue))
                        (numbers ??= new(ReferenceEqualityComparer.Instance))[group[^1]] = Math.Max(0, WidestOf(t, group[^1].Font, ctx) - group[^1].Width);
                    group[^1].OfNumber = t.Field is InlineKind.PageNumber or InlineKind.PageCount or InlineKind.PageReference && !t.Text.All(char.IsAsciiDigit);
                    marked |= t.Field == InlineKind.Footnote;
                    groupMayBreak |= ideographs || LineBreaks.MayBreak(t.Text);
                    groupIsCode |= t.IsCode;
                    break;
                case TokenKind.Field: PlaceGroup(); PlaceField(t.LinkOf!, (int)t.Target!, t.Style); break;
                case TokenKind.Break: PlaceGroup(last: true); FinishLine(true); lines[^1].EndsWord = true; before = null; break;
                case TokenKind.Tab:
                    PlaceGroup();
                    // The spaces before a tab stay on its line.
                    foreach (var sp in pendingSpaces) { current.Add(sp); usedWidth += sp.Kern + sp.Width; }
                    pendingSpaces.Clear();
                    double start = EndWith(0);
                    SettleTab();
                    spareBefore = start - (lastTab is null ? Indent() + usedWidth - spare : tabStart - spareBefore + lastTab.Width + usedWidth - spare);
                    current.Add(before = lastTab = new Piece { Style = t.Style, Font = FontOf(t.Style), IsTab = true });
                    tabStart = start;
                    usedWidth = spare = 0;
                    break;
            }
        }
        if (space != null) PlaceSpaces(new Token(TokenKind.Break, "", style, null, null));
        PlaceGroup(last: true);
        if (current.Count > 0 || lines.Count == 0) FinishLine(true);
        if ((format.MaxLines ?? ctx.MaxLinesInCell) is { } most && lines.Count > most) Shorten(most);
        // No word ends unseen at the end of the last line, nor where the text of the next line starts with a space of its own.
        // Where a line draws nothing, the word that ends with it has its last letter in the line above.
        bool spaced = true;
        for (int n = lines.Count - 1; n >= 0; n--)
        {
            if (spaced) lines[n].EndsWord = false;
            int drawn = -1;
            foreach (var piece in lines[n].Pieces)
                if (!piece.IsTab && (drawn = Piece.Drawn(piece.Font.Face, piece.Text, last: false)) >= 0) break;
            if (drawn >= 0) spaced = drawn == ' ';
            else if (n > 0) lines[n - 1].EndsWord |= lines[n].EndsWord;
        }

        // The first thing the first line shows, wherever the alignment, spaces or a tab put it, has to be clear of the marker.
        if (!besideMarker && marker != null && lines[0].Pieces.Find(static pc => pc.Style.Underline || (pc.IsTab ? pc.Leader != TabLeader.None : !pc.IsSpace)) is { } first && first.X < clearOfMarker)
        {
            ctx.CutWords?.RemoveRange(cutsBefore, ctx.CutWords.Count - cutsBefore);
            return LayoutParagraph(p, width, ctx, inherited, parent, previous, alignOverride, tagIsParent, besideMarker: true, label);
        }

        if (turns) FindLevels(lines, DirectionOf(p, fromRight, said: format.Language != null || (ctx.Direction ?? ctx.Document?.RightToLeft) != null), fromRight, width, atStart: align == TextAlignment.Left);

        // Structure: list items become L > LI > (Lbl, LBody); everything else is a P or heading. A heading with a number is
        // no list item: the number is its Lbl, in the heading and in front of its text.
        PdfStructureElement? tag = null, markerTag = null;
        if (parent != null)
        {
            if (label != null) (tag, markerTag) = (parent.AddChild(format.StructureType ?? "P"), label);
            else if (p.ListMarker is { Length: > 0 } && ParagraphStyleCollection.IsHeadingTag(format.StructureType))
            {
                tag = parent.AddChild(format.StructureType!);
                markerTag = tag.AddChild("Lbl");
            }
            else if (p.ListMarker is { Length: > 0 })
            {
                while (previous is KeptBlocks { Content.BlockList: [.., var inner] }) previous = inner;
                // The list of the item before it, or a new one: never the one this item had where it was laid out before.
                if (previous is not Paragraph { ListMarker.Length: > 0 } || !ctx.Lists.TryGetValue((parent, previous), out var list)) list = parent.AddChild("L");
                ctx.Lists[(parent, p)] = list;
                var item = list.AddChild("LI");
                markerTag = item.AddChild("Lbl");
                tag = item.AddChild("LBody");
                // A type of its own is in the body of the item, as the tags of a list have their fixed places.
                if (format.StructureType is not (null or "" or "P" or "L" or "LI" or "Lbl" or "LBody")) tag = tag.AddChild(format.StructureType);
            }
            else tag = tagIsParent ? parent : parent.AddChild(format.StructureType ?? "P");
        }

        if (tag != null && format.Language != null) tag.Language = format.Language;
        if (p.LeftOut != null) (ctx.LeftOut ??= new(ReferenceEqualityComparer.Instance))[lines[0]] = p.LeftOut;
        lines[0].Marker = marker;
        lines[0].MarkerTag = markerTag;
        foreach (var l in lines) l.Tag = tag;
        if (p.Anchor != null) lines[0].AnchorKeys = new List<object> { p, p.Anchor };
        else if (format.OutlineLevel > 0) lines[0].AnchorKeys = new List<object> { p };
        if (format.OutlineLevel > 0) lines[0].Outline = (format.OutlineLevel, p);

        // A marker whose text starts on the next line is not left alone at the end of a page.
        if (besideMarker && lines.Count > 1 && lines[0].Pieces.Count == 0) lines[0].KeepWithNext = lines[0].MarkerAlone = true;
        if (marked && ctx.NumberInCells is null) LayoutNotes(lines, p, ctx, tag);
        if (numbered && ctx.NumberInCells is null) NumberLines(lines, align, p, width, ctx.Again, inherited, alignOverride, ctx.MaxLinesInCell);
        if (ownNumber && ctx.NumberInCells is null) NoteOwnNumber(lines, align, p, width, ctx, inherited, previous, alignOverride);

        var result = new List<Fragment>();
        if (format.PageBreakBefore) result.Add(new GapFragment { IsPageBreak = true });
        // One fragment holds the lines of a paragraph with borders, so that each part of it draws its border lines
        // whole. So it does for a paragraph of more lines than one that is kept with the next block: it is divided
        // between pages by the same rule, which the guide gives under KeepWithNext.
        if (insets is { } || format.KeepWithNext && lines.Count > 1)
        {
            var inset = insets ?? default;
            var pens = insets is null ? null : format.Borders;
            lines[0].TargetAbove = inset.Top;
            double boxLeft = format.LeftIndent + Math.Min(0, format.FirstLineIndent);
            result.Add(new BorderedParagraphFragment
            {
                Lines = lines, Left = fromRight ? pens?.Right : pens?.Left, Top = pens?.Top, Right = fromRight ? pens?.Left : pens?.Right, Bottom = pens?.Bottom,
                BoxX = fromRight ? width - rightEdge - insetRight : boxLeft, BoxWidth = rightEdge + insetRight - boxLeft, TopInset = inset.Top, BottomInset = inset.Bottom,
                SpaceAfter = format.SpaceAfter, WidowControl = format.WidowControl, TopSpace = format.SpaceBefore, KeepWithNext = format.KeepWithNext,
                OnNoPaper = ctx.Setup?.Effective.Height < BorderedParagraphFragment.LowestPaper, KeepsWordsWhole = wholeWords && (!ctx.InCell || ctx.InColumns), InColumns = ctx.InColumns,
            }.Measure());
            return result;
        }
        lines[0].TopSpace = format.SpaceBefore;
        lines[^1].Height += format.SpaceAfter;
        lines[^1].TrailingSpace = format.SpaceAfter;
        if (format.KeepWithNext) foreach (var l in lines) l.KeepWithNext = true;
        if (format.WidowControl && lines.Count >= 2)
        {
            // Keep at least two lines together at either end of a paragraph that crosses a page.
            lines[0].KeepWithNext = true;
            if (lines.Count >= 3) lines[^2].KeepWithNext = true;
        }
        // No page and no column of text ends in the middle of a word that the patterns divided: the line goes to the next one with the rest of the word. More such lines in a
        // row than that are there only in a column that is very narrow, and are divided anywhere.
        if (wholeWords && (!ctx.InCell || ctx.InColumns))
            for (int n = 0, row = 0; n < lines.Count - 1; n++)
            {
                row = lines[n].EndsHyphenated ? row + 1 : 0;
                if (row is > 0 and <= BorderedParagraphFragment.MostKeptWhole) lines[n].KeepWithNext = true;
            }
        result.AddRange(lines);
        return result;
    }

    // The width of a number that is looked up in the pass before, where it was the widest, or, in a cell, on the page where it is the widest.
    private static double WidestOf(Token t, PdfFont font, LayoutContext ctx)
    {
        double widest = 0;
        bool inFile = t.Field is InlineKind.DocumentPageNumber or InlineKind.DocumentPageCount;
        if (t.Target is not null) Take(ctx.KnownPages);
        foreach (var (pages, counts) in ctx.PassesBefore!)
            if (t.Target is not null) Take(pages);
            else Measure(new PageNo(counts[inFile ? ^1 : ctx.Run], inFile ? null : ctx.Format, counts[^1]));
        return widest;

        void Take(Dictionary<object, PageNo> pages)
        {
            if (pages.TryGetValue(t.Target!, out var page)) Measure(page);
        }
        void Measure(PageNo number) => widest = Math.Max(widest, font.MeasureWidth(font.Face.Joined(number.Text(inFile))));
    }

    // Lays out the footnotes whose marks are on the lines. Each has a tag in that of the paragraph, so that it is read with it.
    private static void LayoutNotes(List<LineFragment> lines, Paragraph p, LayoutContext ctx, PdfStructureElement? tag)
    {
        Footnote? before = null; // a mark that was cut is on two lines
        foreach (var line in lines)
            foreach (var pc in line.Pieces)
            {
                if (pc.Target is not Footnote of || ReferenceEquals(of, before)) continue;
                before = of;
                var (number, shown) = ctx.Footnotes[of];
                var note = new LaidOutNote(of, number, p);
                // A note can come to a page after that of its paragraph, so a page number in it is found as one in a cell is.
                var (inCell, inColumns, most) = (ctx.InCell, ctx.InColumns, ctx.MaxLinesInCell);
                int cuts = ctx.CutWords?.Count ?? 0;
                (ctx.InCell, ctx.InColumns, ctx.MaxLinesInCell) = (true, false, null);
                foreach (var one in LayoutParagraph(shown, ctx.NoteWidth, ctx, ctx.NoteStyle, tag?.AddChild("Note"), tagIsParent: true)) note.Add((LineFragment)one);
                (ctx.InCell, ctx.InColumns, ctx.MaxLinesInCell) = (inCell, inColumns, most);
                ctx.CutWords?.RemoveRange(cuts, ctx.CutWords.Count - cuts);
                if (!ctx.NotesOf.TryGetValue(line, out var notes)) ctx.NotesOf[line] = notes = new();
                notes.Add(note);
            }
    }

    // Lets each line of a paragraph in a cell that shows the number of its page be drawn with that of the page it is
    // drawn on, and be found by the next pass. A method of its own: what it keeps costs other paragraphs nothing.
    private static void NumberLines(List<LineFragment> lines, TextAlignment align, Paragraph p, double width, LayoutContext again, ResolvedStyle inherited, TextAlignment? alignOverride, int? mostLines)
    {
        var paragraph = new NumberedParagraph(lines, page =>
        {
            (again.NumberInCells, again.MaxLinesInCell) = (page, mostLines);
            return LinesOf(LayoutParagraph(p, width, again, inherited, alignOverride: alignOverride));
        }, align);
        for (int k = 0; k < lines.Count; k++)
            foreach (var pc in lines[k].Pieces)
            {
                if (pc.Number is null) continue;
                int index = k;
                lines[k].OnPage ??= page => paragraph.LineOn(page, index);
                if (pc.Number.DigitsBefore == 0) (lines[k].AnchorKeys ??= new()).Add(pc.Number.Place);
            }
    }

    // Notes a paragraph in the text that shows the number of its page, so that it shows that of the page it starts on (OwnPageNumbers).
    // A method of its own, as NumberLines is.
    private static void NoteOwnNumber(List<LineFragment> lines, TextAlignment align, Paragraph p, double width, LayoutContext ctx, ResolvedStyle inherited, Block? previous, TextAlignment? alignOverride) =>
        (ctx.OwnNumbers ??= new()).Note(lines, ctx.PageNumber, align, () => LinesOf(LayoutParagraph(p, width, ctx, inherited, null, previous, alignOverride)));

    // The lines that a paragraph was laid out to, without the page break above it.
    private static List<LineFragment> LinesOf(List<Fragment> made) =>
        made.SelectMany(f => f is BorderedParagraphFragment box ? box.Lines : f is LineFragment line ? [line] : new List<LineFragment>()).ToList();

    // ---- tables ---------------------------------------------------------------------------

    private static PdfDictionary? TableAttributes(bool header, int colSpan, int rowSpan)
    {
        if (!header && colSpan == 1 && rowSpan == 1) return null;
        var a = new PdfDictionary();
        a.Set("O", "Table");
        if (header) a.Set("Scope", "Column");
        if (colSpan > 1) a.Set("ColSpan", (long)colSpan);
        if (rowSpan > 1) a.Set("RowSpan", (long)rowSpan);
        return a;
    }

    /// <summary>Room in a cell, in points, from which on no letter of a usual size is wider, so that a table with room is not looked through.</summary>
    private const double NarrowRoom = 50;

    // only: lays out that row alone, in a table of so many columns: the one that is carried forward or brought forward.
    private static List<Fragment> LayoutTable(Table t, double width, LayoutContext ctx, ResolvedStyle inherited, PdfStructureElement? parent, (TableRow Row, int Number, int Columns)? only = null)
    {
        var result = new List<Fragment>();
        int columnCount = only?.Columns ?? t.ColumnCount();
        var tableRows = only is { } single ? [single.Row] : t.RowList;
        if (columnCount == 0 || tableRows.Count == 0) return result;
        var columns = new List<TableColumn>(t.ColumnList);
        while (columns.Count < columnCount) columns.Add(new TableColumn());

        // Fixed columns first, the rest share what is left; shrink everything if the table is too wide.
        var widths = new double[columnCount];
        double fixedTotal = columns.Sum(c => c.Width ?? 0), weightTotal = columns.Where(c => c.Width is null).Sum(c => Math.Max(0.0001, c.Weight));
        double remaining = Math.Max(0, width - fixedTotal);
        for (int i = 0; i < columnCount; i++)
            widths[i] = columns[i].Width ?? remaining * Math.Max(0.0001, columns[i].Weight) / weightTotal;
        double total = widths.Sum();
        WidthFault? fault = null;
        if (total > width && total > 0)
        {
            for (int i = 0; i < columnCount; i++) widths[i] *= width / total;
            // Not for a difference that adding the widths up can make, nor for one that the message, which has two
            // decimals, would give as "to 100 % of its width".
            if (total > width + 0.01 && width < total * 0.9999) fault = new WidthFault(t, 0, total, width);
        }
        var offsets = new double[columnCount + 1];
        for (int i = 0; i < columnCount; i++) offsets[i + 1] = offsets[i] + widths[i];

        // A header count larger than the table would send spans past the last row.
        int headerRows = only is null ? Math.Clamp(t.HeaderRowCount, 0, tableRows.Count) : 0;
        var tableTag = t.Boxes is null ? parent?.AddChild("Table") : null;
        var tableStyle = t.TextStyle.ApplyTo(inherited);
        var defaultBorders = t.DefaultBorders();
        // Where the columns run from the right, the first one is at the right end of what a document from right to left has room for, and of the table elsewhere.
        bool aroundFromRight = ctx.RightToLeft;
        var (directionAround, direction) = (ctx.Direction, t.RightToLeft ?? ctx.Direction);
        ctx.Direction = direction;
        bool fromRight = ctx.RightToLeft;
        double rightEnd = aroundFromRight ? width : offsets[^1];
        var rows = new List<RowFragment>();
        var minHeights = new double[tableRows.Count];
        var exact = new double?[tableRows.Count]; // the height of each row that has an exact one
        var covered = new int[columnCount]; // rows still covered by a span from above, per column
        var spanning = new List<(int Row, RowFragment.CellBox Box)>();
        // In a tagged document: the cells that are joined with cells of rows further down, each with the first row it does not reach.
        List<(int End, RowFragment.CellBox Box)>? joinedDown = null;
        List<CutColumn>? cutColumns = null;
        // What each column needs whose letters run over the edge of a cell, 0 for the others, and the first such line of each. Looked for only where there are many columns.
        double[]? overrun = null;
        List<(int Column, LineFragment Line)>? overLines = null;

        // The rows that are carried forward and brought forward are laid out when a page ends, with its values.
        CarriedRows? carried = null;
        if (only is null && (t.CarriedForwardRow ?? t.BroughtForwardRow) != null)
            carried = new CarriedRows(t, tableStyle.ToFont(), ctx.ImageRoom, (row, number, values) =>
            {
                double above = ctx.ImageAbove;
                (ctx.Carried, ctx.ImageAbove) = (values, 0);
                var made = (RowFragment)LayoutTable(t, width, ctx, inherited, null, (row, number, columnCount))[0];
                (ctx.Carried, ctx.ImageAbove) = (null, above);
                (made.TopSpace, made.CanSplit) = (0, false);
                return made;
            });

        // What an image without a width in a row beneath the header rows leaves room for: the header rows that are
        // repeated above the row.
        double underHeaders = 0;
        for (int r = 0; r < tableRows.Count; r++)
        {
            var row = tableRows[r];
            bool isHeader = r < headerRows;
            if (r == headerRows && !ctx.InCell && !ctx.InFurniture)
            {
                for (int k = 0; k < r; k++)
                {
                    double content = 0;
                    foreach (var c in rows[k].Cells) if (c.RowSpan == 1) content = Math.Max(content, c.ContentHeight);
                    underHeaders += exact[k] ?? Math.Max(minHeights[k], content + 2 * t.CellPadding);
                }
                if (carried != null) underHeaders += carried.ForwardHeight + carried.BroughtHeight;
            }
            var rowStyle = row.TextStyle.ApplyTo(tableStyle);
            var frag = new RowFragment { Padding = t.CellPadding, RowTag = tableTag?.AddChild("TR"), SplitEagerly = t.AllowRowsToSplit };
            minHeights[r] = row.MinHeight;
            frag.LeastHeight = row.MinHeight;
            frag.Source = row;
            frag.Boxes = t.Boxes;
            frag.RowNumber = only?.Number ?? r + 1;
            if ((exact[r] = row.ExactHeight) != null)
            {
                frag.ExactHeight = exact[r];
                // A row of a set height is placed whole: divided, its parts would not have that height.
                frag.CanSplit = false;
            }
            var coveredNow = (int[])covered.Clone();
            for (int k = 0; k < columnCount; k++) if (covered[k] > 0) covered[k]--;
            int col = 0;

            static bool Shows(Fragment f) => f switch { LineFragment line => line.Pieces.Count > 0, GapFragment or FrameFragment => false, _ => true };

            void AddBox(TableCell? cell)
            {
                int span = cell is null ? 1 : Math.Max(1, cell.ColumnSpan);
                // A cell cannot run into a column that a row span from above already occupies.
                int maxSpan = 1;
                while (col + maxSpan < columnCount && maxSpan < span && coveredNow[col + maxSpan] == 0) maxSpan++;
                span = maxSpan;
                int limit = isHeader ? headerRows : tableRows.Count;
                int rowSpan = cell is null ? 1 : Math.Clamp(cell.RowSpan, 1, limit - r);
                var box = new RowFragment.CellBox
                {
                    X = fromRight ? rightEnd - offsets[col + span] : offsets[col], Width = offsets[col + span] - offsets[col],
                    Background = cell?.Background ?? row.Background,
                    VAlign = cell?.VerticalAlignment ?? VerticalAlignment.Top,
                    Borders = cell?.Borders ?? defaultBorders[only is { Number: CarriedRows.Forward } ? 2 : Table.BordersOf(r, headerRows)],
                    BordersAtStart = cell?.Borders is null && r > headerRows && t.RowBorder != null ? defaultBorders[1] : null,
                    RowSpan = rowSpan,
                    Column = col + 1,
                    // A box is a group, which a screen reader does not announce. One without content, as a gap is, has no tag.
                    Tag = t.Boxes is null ? frag.RowTag?.AddChild(isHeader ? "TH" : "TD") : cell?.BlockList.Count > 0 ? parent?.AddChild("Div") : null,
                    Padding = cell?.OwnPadding ?? 0,
                    Radius = cell?.OwnRadius ?? 0,
                    BackgroundEnd = cell?.OwnBackgroundEnd,
                };
                double padding = t.CellPadding + box.Padding;
                if (box.Tag != null && t.Boxes is null) box.Tag.OwnAttributes = TableAttributes(isHeader, span, rowSpan);
                if (cell != null)
                {
                    var align = cell.AlignmentIn(columns[col], fromRight);
                    // Code runs from left to right in any document.
                    if (t.Boxes is { IsCode: true }) ctx.Direction = false;
                    double room = ctx.ImageRoom;
                    var (inCell, inColumns, most, placed) = (ctx.InCell, ctx.InColumns, ctx.MaxLinesInCell, ctx.Placed);
                    if (t.Boxes is null) ctx.Placed = null;
                    int cuts = ctx.CutWords?.Count ?? 0;
                    (ctx.InCell, ctx.InColumns, ctx.MaxLinesInCell) = (true, false, columns[col].MaxLines);
                    // What runs over beneath the image is blank: only the padding above it takes from its room. A box shows its end.
                    ctx.ImageRoom = room - padding - box.Padding;
                    ctx.ImageAbove += underHeaders;
                    ctx.PaddingBeneath += t.CellPadding;
                    box.Content = LayoutBlocks(cell.BlockList, Math.Max(1, box.Width - 2 * padding), ctx, cell.TextStyle.ApplyTo(rowStyle), box.Tag, align, mergeSingleParagraph: t.Boxes is null);
                    ctx.Direction = direction;
                    ctx.ImageAbove -= underHeaders;
                    ctx.PaddingBeneath -= t.CellPadding;
                    ctx.ImageRoom = room;
                    (ctx.InCell, ctx.InColumns, ctx.MaxLinesInCell, ctx.Placed) = (inCell, inColumns, most, placed);
                    if (ctx.CutWords is { } words && words.Count > cuts) TakeCuts(box, span, words, cuts);
                }
                box.ContentHeight = RowFragment.ContentHeightOf(box.Content);
                // Content is laid out for a width of one point at least. Where a column that was given no width has less,
                // what it shows runs over its edge. A table made narrower has a warning that says so.
                // The padding of a box can take its room also where it was given a width.
                if (cell != null && LacksRoom(box) && fault is null && box.Content.Any(Shows))
                    fault = new WidthFault(t, col + 1, box.Width, width);
                if (cell != null && columnCount >= CutColumn.Many && span == 1 && box.Width - 2 * padding < NarrowRoom && !HasOtherWarning(box)) NoteOverrun(box);
                if (rowSpan > 1)
                {
                    spanning.Add((r, box));
                    // No more of these at a time than the table has columns.
                    if (box.Tag != null) (joinedDown ??= new()).Add((r + rowSpan, box));
                    for (int k = 0; k < span; k++) covered[col + k] = rowSpan - 1;
                }
                frag.Cells.Add(box);
                col += span;
            }

            // Whether the cell has less than the one point its content is laid out for, where a warning of its own says so (ColumnWithoutRoom).
            // Where no column has a width, none of them takes the room of another: then the words that are cut have their warning.
            bool LacksRoom(RowFragment.CellBox box) =>
                (fixedTotal > 0 && columns[col].Width is null || box.Padding > 0 && box.Width >= 1) && box.Width - 2 * (t.CellPadding + box.Padding) < 1;

            // Of a cell without room for any text, the table has a warning.
            bool HasOtherWarning(RowFragment.CellBox box) => LacksRoom(box) || fault is { Column: 0 } && box.Width - 2 * (t.CellPadding + box.Padding) < 1;

            // A single letter that is wider than its cell is no word that is cut, and runs over the edge.
            void NoteOverrun(RowFragment.CellBox box)
            {
                double side = SidePadding(t.CellPadding + box.Padding, box.Width);
                foreach (var f in box.Content)
                {
                    if (f is LineFragment one) Note(one);
                    else if (f is BorderedParagraphFragment p) foreach (var line in p.Lines) Note(line);
                }

                void Note(LineFragment line)
                {
                    double from = 0, to = 0;
                    foreach (var piece in line.Pieces)
                        if (!piece.IsBlank) (from, to) = (Math.Min(from, piece.X), Math.Max(to, piece.X + piece.Width));
                    // Half a point is the space that a font leaves beside a letter.
                    if (side + from > -0.5 && side + to < box.Width + 0.5) return;
                    overrun ??= new double[columnCount];
                    if (overrun[col] == 0) (overLines ??= new()).Add((col, line));
                    overrun[col] = Math.Max(overrun[col], to - from + 2 * (t.CellPadding + box.Padding));
                }
            }

            // The words cut in the cell that was laid out last.
            void TakeCuts(RowFragment.CellBox box, int span, List<CutWord> words, int from)
            {
                double padding = t.CellPadding + box.Padding;
                if (!HasOtherWarning(box))
                {
                    CutColumn? column = null;
                    if (cutColumns != null) foreach (var known in cutColumns) if (known.Column == col + 1 && known.Span == span) column = known;
                    if (column is null) (cutColumns ??= new()).Add(column = new CutColumn { Of = t, Column = col + 1, Span = span, Width = box.Width });
                    for (int k = from; k < words.Count; k++)
                    {
                        words[k].Column = column;
                        column.Needed = Math.Max(column.Needed, words[k].ContentWidth + 2 * padding);
                        (ctx.CutLines ??= new(ReferenceEqualityComparer.Instance)).TryAdd(words[k].Line, words[k]);
                    }
                }
                words.RemoveRange(from, words.Count - from);
            }

            foreach (var cell in row.CellList)
            {
                while (col < columnCount && coveredNow[col] > 0) col++;
                if (col >= columnCount) break;
                AddBox(cell);
            }
            // Pad short rows so the grid stays complete.
            while (true)
            {
                while (col < columnCount && coveredNow[col] > 0) col++;
                if (col >= columnCount) break;
                AddBox(null);
            }
            // A row that cells joined from above cover wholly has no cell of its own. To the tags it is no row: an element for
            // it would be a row of no columns, and the cells that cover it are joined over one row fewer (ISO 14289-1, 7.2).
            joinedDown?.RemoveAll(joined => joined.End <= r);
            if (frag.Cells.Count == 0 && frag.RowTag != null)
            {
                frag.RowTag = null;
                foreach (var (_, box) in joinedDown ?? [])
                {
                    if (box.Tag?.OwnAttributes is not { } attributes) continue;
                    long joined = attributes.GetInt("RowSpan", 1) - 1;
                    if (joined > 1) attributes.Set("RowSpan", joined);
                    else attributes.Remove("RowSpan");
                    if (!attributes.ContainsKey("RowSpan") && !attributes.ContainsKey("ColSpan") && !attributes.ContainsKey("Scope")) box.Tag.OwnAttributes = null;
                }
            }
            rows.Add(frag);
        }

        if (columnCount >= CutColumn.Many && (cutColumns != null || overrun != null)) TakeTogether();

        // Where many columns are too narrow and there is no room to make them wider, one warning says so for the table. Else each column with words that
        // were cut has its own, with its width, and one names the columns whose letters run over.
        void TakeTogether()
        {
            var needed = overrun is null ? new double[columnCount] : (double[])overrun.Clone();
            foreach (var cut in cutColumns ?? [])
                for (int k = cut.Column - 1; k < cut.Column - 1 + cut.Span; k++) needed[k] = Math.Max(needed[k], cut.Needed / cut.Span);
            int narrow = needed.Count(static need => need > 0);
            if (narrow < CutColumn.Many) return;
            double together = needed.Sum();
            bool longWords = together / narrow > CutColumn.ForOrdinaryWords;
            // The others need the width that they were given, or at the least their padding.
            for (int k = 0; k < columnCount; k++) if (needed[k] == 0) together += columns[k].Width != null ? widths[k] : Math.Min(widths[k], 2 * t.CellPadding);
            CutColumn all;
            if (together > width && !longWords)
            {
                // Of boxes, the gaps between them are columns too.
                all = new CutColumn
                {
                    Of = t, Width = width, Needed = together, Narrow = narrow, Columns = t.Boxes is null ? columnCount : SideBySide.NumberOf(columnCount), Cuts = cutColumns != null, RunsOver = overrun != null,
                };
                foreach (var cut in cutColumns ?? []) cut.Whole = all;
            }
            else
            {
                overLines?.RemoveAll(over => cutColumns?.Exists(cut => over.Column >= cut.Column - 1 && over.Column < cut.Column - 1 + cut.Span) == true);
                if (overLines is null || overLines.Count < CutColumn.Many) return;
                all = new CutColumn
                {
                    Of = t, Needed = overLines.Max(over => overrun![over.Column]), Narrow = overLines.Count,
                    RunOver = overLines.Select(over => t.Boxes is null ? over.Column + 1 : SideBySide.NumberOf(over.Column + 1)).Order().ToList(),
                };
            }
            if (overLines is [var (_, first), ..]) (ctx.CutLines ??= new(ReferenceEqualityComparer.Instance)).TryAdd(first, new CutWord("", "", first, 0) { Column = all });
        }

        if (fromRight)
            foreach (var row in rows) foreach (var c in row.Cells) (c.Borders, c.BordersAtStart) = (Turned(c.Borders), Turned(c.BordersAtStart));
        ctx.Direction = directionAround;

        // Row heights: single-row cells first, then stretch the last row of each span if its cell needs more.
        var heights = new double[rows.Count];
        for (int r = 0; r < rows.Count; r++)
        {
            double max = 0;
            foreach (var c in rows[r].Cells) if (c.RowSpan == 1) max = Math.Max(max, c.ContentHeight + 2 * c.Padding);
            // An exact height is the height, whatever the content and the least height are.
            heights[r] = exact[r] ?? Math.Max(minHeights[r], max + 2 * t.CellPadding);
        }
        foreach (var (r, box) in spanning)
        {
            double have = 0;
            for (int k = r; k < r + box.RowSpan; k++) have += heights[k];
            double need = box.ContentHeight + 2 * t.CellPadding;
            if (!(need > have)) continue;
            // A row with an exact height is not stretched: the last row of the span that has none takes the
            // difference. Where every row has one, the cell keeps their height and its content is cut off.
            int stretched = r + box.RowSpan - 1;
            while (stretched >= r && exact[stretched] != null) stretched--;
            if (stretched >= r) heights[stretched] += need - have;
        }
        rows[0].WidthFault = fault;
        var headers = carried ?? new List<Fragment>();
        // Header rows that hold more than an empty page has room for can stand on no page with all of their lines, and
        // nothing could follow a copy of them. They are divided between pages as other rows are, so that no line of
        // them is beneath the page, and are not repeated. Only what they hold counts: a row that is taller than the
        // page by its least height alone shows its content on the page, and a row with an exact height has its own rule.
        bool tooTall = false;
        if (ctx.ImageRoom > 0.01 && !double.IsPositiveInfinity(ctx.ImageRoom))
        {
            double above = 0;
            for (int r = 0; r < headerRows && !tooTall; above += heights[r++])
            {
                if (exact[r] != null) continue;
                foreach (var c in rows[r].Cells) tooTall |= c.Content.Count > 0 && above + t.CellPadding + c.ContentHeight > ctx.ImageRoom + 0.01;
            }
        }
        int keptRows = tooTall ? headerRows : 0; // they stay with the row beneath them as rows that were given KeepWithNext do
        if (tooTall) headerRows = 0;
        for (int r = 0; r < rows.Count; r++)
        {
            var frag = rows[r];
            frag.Height = heights[r];
            foreach (var c in frag.Cells)
            {
                c.Height = 0;
                for (int k = r; k < r + c.RowSpan; k++) c.Height += heights[k];
                // Only a cell whose rows all have an exact height can hold more than it has room for.
                if (exact[r] is null || c.Content.Count == 0) continue;
                c.TooTall = c.ContentHeight > c.Height - 2 * t.CellPadding + 0.01;
                c.Clipped = c.TooTall && c.ContentHeight > c.Height - t.CellPadding + 0.01;
            }
            if (r < headerRows) { headers.Add(frag); frag.KeepWithNext = true; frag.CanSplit = false; }
            else if (headers.Count > 0 || carried != null && r >= keptRows) frag.RepeatOnNewPage = headers;
        }
        carried?.Take(rows, Math.Max(headerRows, keptRows));
        foreach (var (r, box) in spanning)
        {
            // Rows joined by a span stay on one page where they fit on one. The page breaker makes one piece of
            // those that do not, and divides that (SpanGroupFragment).
            for (int k = r; k < r + box.RowSpan; k++)
            {
                rows[k].CanSplit = false;
                if (k < r + box.RowSpan - 1) { rows[k].KeepWithNext = true; rows[k].JoinedToNext = r >= headerRows; }
            }
        }
        // The last row has no row after it, and a header row is kept in any case.
        for (int r = headerRows; r < rows.Count - 1; r++)
            if (r < keptRows || tableRows[r].KeepWithNext) rows[r].KeepWithNext = rows[r].AskedToKeep = true;
        result.AddRange(rows);
        result[0].TopSpace = t.SpaceBefore;
        result.Add(new GapFragment { Height = t.SpaceAfter, TrailingSpace = t.SpaceAfter });
        return result;
    }
}

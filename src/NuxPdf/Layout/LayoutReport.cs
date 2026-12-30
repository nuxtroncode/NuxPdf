using System.Globalization;
using System.Text;

namespace NuxPdf.Layout;

/// <summary>A block of a document, or the part of it that is on one page, and where it stands there: see <see cref="Document.GetLayout"/>.</summary>
public sealed class LayoutBox
{
    private readonly PlacedBlock _of;
    /// <summary>The frame or the row of boxes it is in, or null.</summary>
    internal readonly LayoutBox? Within;

    internal LayoutBox(int page, string kind, PlacedBlock of, LayoutBox? within, PdfRect bounds)
    {
        (PageNumber, Kind, _of, Within, Bounds) = (page, kind, of, within, bounds);
        if (of.First == 0) of.First = page;
        of.Last = page;
    }

    /// <summary>The page, counted through the document; the first page is 1, also where the numbers on the pages start elsewhere.</summary>
    public int PageNumber { get; }
    /// <summary>
    /// What it is, in English: "Paragraph", "Heading 1", "List item", "Footnote", or the name of the class of the block, such as "Table", "SideBySide",
    /// "TextFrame" or "ImageBlock". In a header or a footer it starts with "Header: " or "Footer: ". Later versions may have more kinds.
    /// </summary>
    public string Kind { get; }
    /// <summary>
    /// More about it, as text: for a table the rows that are on the page and the widths of the columns in points; for boxes side by side their widths; for text in columns how many there are and their width; for text its size, where that is not
    /// <see cref="Document.FontSize"/>, and whether its first line is bold. Empty where there is nothing to say.
    /// </summary>
    public string Details { get; internal set; } = "";
    /// <summary>The block of the document, or null for a footnote.</summary>
    public Block? Source => _of.Block;
    /// <summary>
    /// Where it stands, in points from the top left corner of the page, without the space above and beneath it. Text without borders is as wide as its longest
    /// line and as high as its lines; a table is as wide as its columns.
    /// </summary>
    public PdfRect Bounds { get; internal set; }
    /// <summary>
    /// The first words of it on this page, about 40 characters; for a table those of the first row beneath its header rows, about 80. For a chart its title.
    /// Empty where there are none.
    /// </summary>
    public string Text { get; internal set; } = "";
    /// <summary>The page on which the block starts. In a header or a footer it is always <see cref="PageNumber"/>.</summary>
    public int FirstPage => _of.First;
    /// <summary>The last page that has a part of the block. In a header or a footer it is always <see cref="PageNumber"/>.</summary>
    public int LastPage => _of.Last;

    // Of a table: the first and the last row on the page that is no header row, and where its columns start.
    internal int FirstRow, LastRow;
    /// <summary>Whether the text so far ends in the middle of a word that hyphenation patterns divided.</summary>
    internal bool EndsInsideWord;
    internal SortedSet<double>? Columns;
    /// <summary>What is probably wrong with it, for the text of the report.</summary>
    internal List<string>? Faults;
    /// <summary>Of a text frame, how far it is off the paper, where no warning on this page says it.</summary>
    internal List<string>? OffPaper;
}

/// <summary>
/// A block at one of its places in the document, with the pages it is on there. A program can add one block in several places; the pieces
/// that are of the same place have the same object.
/// </summary>
internal sealed class PlacedBlock(Block? block)
{
    public readonly Block? Block = block;
    public int First, Last;
}

/// <summary>
/// What stands on which page of a document, and where: see <see cref="Document.GetLayout"/>. <see cref="ToString"/> gives it as short text.
/// </summary>
public sealed class LayoutReport
{
    /// <summary>
    /// A page, and which of the boxes are on it. The room for its text ends at Bottom, or at Floor above its footnotes, and what is in it at End, which is null
    /// where nothing is. It does not hold the pieces of the page, which take much memory.
    /// </summary>
    internal sealed record Page(int Number, PageSize Size, Margins Margins, double Top, double Bottom, double Floor, double? End, int From, int To);

    private readonly List<Page> _pages = [];
    private readonly List<LayoutBox> _boxes = [];
    private readonly Dictionary<LaidOutNote, PlacedBlock> _notes = new(ReferenceEqualityComparer.Instance);

    internal LayoutReport() => Boxes = _boxes.AsReadOnly();

    /// <summary>
    /// The blocks, page by page: the header, the footer, then the text in its order, and the footnotes. What is in a text frame follows the frame, and
    /// what is in boxes side by side or in columns follows these, box by box or column by column. Blocks that stay together are listed one by one. A block that is on several pages has a box on each. Page breaks and blank space have none, nor has what is in the cells of a table.
    /// </summary>
    public IReadOnlyList<LayoutBox> Boxes { get; }
    /// <summary>The warnings of this layout, the same that <see cref="Document.Warnings"/> has after it.</summary>
    public IReadOnlyList<LayoutWarning> Warnings { get; private set; } = [];

    // ---- the text -------------------------------------------------------------------------

    /// <summary>
    /// The report as text, for a person or an AI assistant to read: a line for each page, each block and each warning, with an empty line above each
    /// page. The first line says how to read it. The form of the text may change in any version; a program goes by <see cref="Boxes"/>.
    /// </summary>
    public override string ToString()
    {
        var text = new StringBuilder("Layout in points from the top left corner of each page: left top width height, what it is, \"its first words\". A line with ! names something that is probably wrong: "
            + "content off the paper, a text frame and other content drawn over each other, and the warnings of the layout. "
            + "Judge the rest by the numbers. What is in the cells of a table is not listed.\n");
        var warnings = Warnings.ToLookup(warning => warning.PageNumber);
        foreach (var page in _pages)
        {
            text.Append(CultureInfo.InvariantCulture, $"\nPage {page.Number} of {_pages.Count}, {Whole(page.Size.Width)} x {Whole(page.Size.Height)}. ")
                .Append(CultureInfo.InvariantCulture, $"Room for text: {Whole(page.Margins.Left)} to {Whole(page.Size.Width - page.Margins.Right)} across, {Whole(page.Top)} to {Whole(page.Bottom)} down{Empty(page)}.\n");
            for (int i = page.From; i < page.To; i++)
            {
                var box = _boxes[i];
                for (var around = box.Within; around != null; around = around.Within) text.Append("  ");
                text.Append(CultureInfo.InvariantCulture, $"{Whole(box.Bounds.X)} {Whole(box.Bounds.Y)} {Whole(box.Bounds.Width)} {Whole(box.Bounds.Height)} {box.Kind}");
                if (box.Details.Length > 0) text.Append(", ").Append(box.Details);
                if (box.FirstPage < box.PageNumber) text.Append(CultureInfo.InvariantCulture, $", from page {box.FirstPage}");
                if (box.LastPage > box.PageNumber) text.Append(CultureInfo.InvariantCulture, $", goes on to page {box.LastPage}");
                if (box.Text.Length > 0) text.Append(" \"").Append(box.Text).Append('"');
                text.Append('\n');
                foreach (string fault in (box.OffPaper ?? []).Concat(box.Faults ?? [])) text.Append("! ").Append(fault).Append('\n');
            }
            foreach (var warning in warnings[page.Number]) text.Append("! ").Append(warning.Message.ReplaceLineEndings(" ")).Append('\n');
        }
        return text.ToString();
    }

    private string Empty(Page page)
    {
        if (page.End is not { } end) return page.From == page.To || _boxes.GetRange(page.From, page.To - page.From).TrueForAll(IsFurniture) ? ", all empty" : ", empty but for what is listed";
        double left = page.Floor - end;
        return left < 1 ? "" : page.Floor < page.Bottom ? $", {Whole(left)} empty above the footnotes" : $", the last {Whole(left)} empty";
    }

    // Never "-0".
    internal static string Whole(double value) => (Math.Round(value) is not 0 and var whole ? whole : 0).ToString(CultureInfo.InvariantCulture);
    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    private static bool IsFurniture(LayoutBox box) => box.Kind.StartsWith("Header: ", StringComparison.Ordinal) || box.Kind.StartsWith("Footer: ", StringComparison.Ordinal);

    // ---- a page ---------------------------------------------------------------------------

    /// <summary>Adds a page that has been drawn: a line with the number of its page has the one of the page it was drawn on last.</summary>
    /// <param name="record">The page.</param>
    /// <param name="placed">The block that each piece is of (<see cref="LayoutContext.Placed"/>).</param>
    /// <param name="document">The document.</param>
    internal Page Add(Document.PageRecord record, Dictionary<object, PlacedBlock> placed, Document document)
    {
        int from = _boxes.Count;
        double? end = null;
        LayoutBox? open = null;         // the box that the next piece is in too, where it is of the same block
        PlacedBlock? openFor = null;
        Dictionary<LaidOutNote, PlacedBlock>? repeated = null;
        var pieces = new List<(LayoutBox Box, Fragment Piece, double X, double Y, PdfRect Bounds)>();
        foreach (var (f, x, y, mark) in record.Drawn())
        {
            // A header that is read aloud is a header all the same.
            string? artifact = mark is Document.ReadHeader or Document.ReadFooter ? mark[1..] : mark;
            if (f is StackFragment stack) foreach (var (piece, px, py) in stack.Placed(x, y)) Put(piece, px, py, artifact, null);
            else Put(f, x, y, artifact, null);
        }
        for (int i = from; i < _boxes.Count; i++) Finish(_boxes[i], record.Size);
        FindOverlaps(pieces);
        _pages.Add(new Page(record.PageNumber, record.Size, record.Setup.Margins, record.Top, record.Bottom, record.Floor, end, from, _boxes.Count));
        return _pages[^1];

        void Put(Fragment f, double x, double y, string? artifact, LayoutBox? within)
        {
            if (f is GapFragment) return;
            // The rows with carried sums are laid out when their page ends, and stand beneath and above rows of their table. The line above the footnotes is of no block.
            if (!placed.TryGetValue(f, out var of) && !LayoutEngine.PiecesOf(f).Any(part => placed.TryGetValue(part, out of)))
                of = f is TableRowsFragment ? openFor : f is NoteLine line ? Note(line.Note, artifact) : null;
            if (of is null) return;
            var bounds = BoundsOf(f, x, y);
            if (open is null || !ReferenceEquals(of, openFor))
            {
                bool furniture = !string.IsNullOrEmpty(artifact);
                // What is on every page has no first and last one.
                open = new LayoutBox(record.PageNumber, (furniture ? artifact + ": " : "") + KindOf(of.Block, document), furniture ? new PlacedBlock(of.Block) : of, within, bounds) { Details = LookOf(f, document) };
                openFor = of;
                _boxes.Add(open);
            }
            else open.Bounds = Around(open.Bounds, bounds);
            if (within is null) pieces.Add((open, f, x, y, bounds));
            if (within is null && string.IsNullOrEmpty(artifact) && f is not (FrameFragment or NoteLine) && bounds.Width > 0) end = Math.Max(end ?? 0, bounds.Bottom);
            if (of.Block is SideBySide && f is RowFragment boxes)
            {
                // Every second cell is a gap.
                open.Details = "boxes " + string.Join('+', boxes.Cells.Where((_, i) => i % 2 == 0).Select(cell => Whole(cell.Width)));
                PutWithin(boxes.Contents(x, y, double.PositiveInfinity).Select(at => (at.Piece, at.X, at.Y)));
            }
            else if (f is ColumnsFragment columns)
            {
                // A block that goes on in the next column has a box in each.
                var own = open;
                own.Details = Say($"{columns.Count} {(columns.Count == 1 ? "column" : "columns")} of {Whole(columns.ColumnWidth)}");
                foreach (var column in columns.Placed(x, y))
                {
                    open = own;
                    PutWithin(column.Where(static at => !at.Repeated).Select(static at => (at.Piece, at.X, at.Y)));
                }
            }
            else if (of.Block is Table table && f is TableRowsFragment rows) AddRows(open, rows, table);
            else if (f is ChartFragment chart) open.Text = Shortened(OnOneLine(chart.Block.Title ?? ""), 40);
            else if (open.Text.Length < 40) 
            {
                // A paragraph is in lines or in parts here, and a word that the patterns divided goes on in the next.
                open.Text = Shortened(OnOneLine(open.Text + (open.EndsInsideWord ? "" : " ") + WordsOf(f, 41)), 40);
                open.EndsInsideWord = LinesOf(f).LastOrDefault()?.EndsHyphenated == true;
            }
            if (f is FrameFragment frame)
            {
                foreach (var (points, edge) in OffPaper.Of(frame, record.Size.Width, record.Size.Height, record.Floor).Named()) (open.OffPaper ??= []).Add(IsOff(points, edge));
                PutWithin(frame.Placed());
            }

            void PutWithin(IEnumerable<(Fragment Piece, double X, double Y)> pieces)
            {
                var around = open;
                (open, openFor) = (null, null);
                foreach (var (piece, px, py) in pieces) Put(piece, px, py, artifact, around);
                (open, openFor) = (null, null);
            }
        }

        PlacedBlock Note(LaidOutNote note, string? artifact)
        {
            // A note that is repeated with the header rows of a table does not go on from page to page.
            var notes = artifact is null ? _notes : repeated ??= new(ReferenceEqualityComparer.Instance);
            if (!notes.TryGetValue(note, out var of)) notes[note] = of = new PlacedBlock(null);
            return of;
        }
    }

    private static string KindOf(Block? block, Document document) => block switch
    {
        null => "Footnote",
        Paragraph p => document.Styles.HeadingOf(p).OutlineLevel is > 0 and var level ? Say($"Heading {level}") : p.ListMarker is { Length: > 0 } ? "List item" : "Paragraph",
        Table => nameof(Table),
        Chart => nameof(Chart),
        ColumnsBlock => nameof(TextColumns),
        _ => block.GetType().Name,
    };

    /// <summary>The size of the text of the first line, where it is not that of the document, and whether all of that line is bold.</summary>
    private static string LookOf(Fragment f, Document document)
    {
        if (LinesOf(f).FirstOrDefault() is not { } line || line.Pieces.Find(piece => !piece.IsBlank) is not { } first) return "";
        string size = first.Style.Size != document.FontSize ? Say($"{first.Style.Size:0.#} point") : "";
        bool bold = line.Pieces.TrueForAll(piece => piece.IsBlank || piece.Style.Bold);
        return size + (size.Length > 0 && bold ? " " : "") + (bold ? "bold" : "");
    }

    private static void AddRows(LayoutBox box, TableRowsFragment f, Table table)
    {
        foreach (var row in f is SpanGroupFragment group ? group.Rows : [(RowFragment)f])
        {
            foreach (var cell in row.Cells) (box.Columns ??= []).Add(cell.X);
            // The rows with carried sums have numbers beneath those of all rows.
            bool first = row.RowNumber > HeaderRows(table) && box.FirstRow == 0;
            if (first) box.FirstRow = row.RowNumber;
            box.LastRow = Math.Max(box.LastRow, row.RowNumber);
            if (first || box.Text.Length == 0) box.Text = Shortened(OnOneLine(WordsOf(row, 81)), 80);
        }
    }

    private static int HeaderRows(Table table) => Math.Clamp(table.HeaderRowCount, 0, table.RowList.Count);

    /// <summary>Says what is known when all of the box is.</summary>
    private static void Finish(LayoutBox box, PageSize paper)
    {
        if (box is { Source: Table table, Columns: { } columns })
        {
            int headers = HeaderRows(table);
            string rows = box.FirstRow == 0 ? "header rows alone" : box.FirstRow == box.LastRow ? Say($"row {box.FirstRow - headers} of {table.RowList.Count - headers}")
                : Say($"rows {box.FirstRow - headers} to {box.LastRow - headers} of {table.RowList.Count - headers}");
            var edges = columns.Append(columns.Min + box.Bounds.Width).ToList();
            box.Details = rows + ", columns " + string.Join('+', edges.Skip(1).Zip(edges, (to, start) => Whole(to - start)));
        }
        // Of a frame with what is in it that is known already (OffPaper). Boxes and columns show nothing themselves: what is in them may be off it.
        if (InFrame(box) || box.Source is SideBySide or ColumnsBlock || box.Bounds.Width <= 0) return;
        var b = box.Bounds;
        Off(-b.X, "left");
        Off(b.Right - paper.Width, "right");
        Off(-b.Y, "top");
        Off(b.Bottom - paper.Height, "bottom");

        void Off(double points, string edge)
        {
            if (points >= 1) (box.Faults ??= []).Add(IsOff(points, edge));
        }
    }

    private static bool InFrame(LayoutBox? box) => box != null && (box.Source is TextFrame || InFrame(box.Within));

    private static string IsOff(double points, string edge) => $"{Whole(points)} points of this are off the {edge} edge of the paper.";

    /// <summary>Ends the report. What only the layout needed is let go of.</summary>
    internal void End(IReadOnlyList<LayoutWarning> warnings)
    {
        Warnings = warnings;
        _notes.Clear();
        // A warning about a frame says how far it is off the paper, and what helps. It is about the first place of the frame, and does not stand on later pages.
        foreach (var warning in warnings)
        {
            if (warning is not { Source: TextFrame frame, Kind: LayoutWarningKind.ContentClipped or LayoutWarningKind.TextFrameTooSmall }) continue;
            var page = _pages[warning.PageNumber - 1];
            if (_boxes.FindIndex(page.From, page.To - page.From, box => box.Source == frame) is >= 0 and var first) _boxes[first].OffPaper = null;
        }
    }

    // ---- frames over other content --------------------------------------------------------

    /// <summary>
    /// Notes the text frames of the page that are drawn over something else, or beneath it: letter on letter, the border of the frame across it, or its
    /// background on what was drawn before. A frame around something, or behind it, is meant so, and one on the white beside a text is in nobody's way.
    /// A picture is behind what is drawn later and lies on it whole.
    /// </summary>
    private static void FindOverlaps(List<(LayoutBox Box, Fragment Piece, double X, double Y, PdfRect Bounds)> pieces)
    {
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Piece is not FrameFragment frame) continue;
            var shown = frame.Placed().SelectMany(at => ShownBy(at.Piece, at.X, at.Y)).ToList();
            var area = shown.Aggregate(pieces[i].Bounds, (all, one) => Around(all, one.At));
            LayoutBox? noted = null;
            for (int k = 0; k < pieces.Count; k++)
            {
                var (box, piece, x, y, bounds) = pieces[k];
                // Two frames are looked at once, by the later one.
                if (k == i || k > i && piece is FrameFragment || ReferenceEquals(box, noted) || piece is not FrameFragment && !Overlap(area, bounds)) continue;
                bool before = k < i;
                var place = pieces[i].Bounds;
                if (!ShownBy(piece, x, y).Any(one => Overlap(one.At, area) && (shown.Exists(own => before ? Disturb(one, own) : Disturb(own, one))
                    || Overlap(one.At, place) && !(before && one.IsBehind(place)) && (frame.Background != null && before || frame.Border != null && !Inside(one.At, place))))) continue;
                noted = box;
                (pieces[i].Box.Faults ??= []).Add($"This text frame and the {box.Kind} at {Whole(box.Bounds.X)} {Whole(box.Bounds.Y)} are drawn over each other.");
            }
        }
    }

    // More than a point in both directions: less is not seen, or is meant.
    private static bool Overlap(PdfRect a, PdfRect b) => Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) > 1 && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y) > 1;
    private static bool Inside(PdfRect a, PdfRect b) => a.X >= b.X - 1 && a.Y >= b.Y - 1 && a.Right <= b.Right + 1 && a.Bottom <= b.Bottom + 1;

    private enum Look { Words, Line, Picture, Background }

    private readonly record struct Shown(PdfRect At, Look Look = Look.Words)
    {
        /// <summary>Whether this is a background for what is drawn there later.</summary>
        public bool IsBehind(PdfRect later) => Look == Look.Background || Look == Look.Picture && Inside(later, At);
    }

    // The lines of two tables may cross: that alone makes nothing hard to read.
    private static bool Disturb(Shown first, Shown later) => Overlap(first.At, later.At) && !first.IsBehind(later.At) && (first.Look, later.Look) != (Look.Line, Look.Line);

    /// <summary>The lines of a border, each as a strip that something overlaps when it goes past the middle of the line.</summary>
    private static IEnumerable<Shown> LinesOf(Borders borders, PdfRect r)
    {
        const double half = 0.9;
        if (borders.Left != null) yield return new(new PdfRect(r.X - half, r.Y, 2 * half, r.Height), Look.Line);
        if (borders.Right != null) yield return new(new PdfRect(r.Right - half, r.Y, 2 * half, r.Height), Look.Line);
        if (borders.Top != null) yield return new(new PdfRect(r.X, r.Y - half, r.Width, 2 * half), Look.Line);
        if (borders.Bottom != null) yield return new(new PdfRect(r.X, r.Bottom - half, r.Width, 2 * half), Look.Line);
    }

    /// <summary>Where a piece shows something: its words, pictures and lines, and the backgrounds of cells. Of a frame what is in it.</summary>
    private static IEnumerable<Shown> ShownBy(Fragment f, double x, double y)
    {
        switch (f)
        {
            case FrameFragment frame:
                foreach (var (piece, px, py) in frame.Placed()) foreach (var one in ShownBy(piece, px, py)) yield return one;
                break;
            case ColumnsFragment columns:
                foreach (var column in columns.Placed(x, y)) foreach (var (piece, px, py, _) in column) foreach (var one in ShownBy(piece, px, py)) yield return one;
                break;
            case SpanGroupFragment group:
                foreach (var row in group.Rows)
                {
                    foreach (var one in ShownBy(row, x, y)) yield return one;
                    y += row.Height;
                }
                break;
            case RowFragment row:
                PdfRect RoomOf(RowFragment.CellBox cell) => new(x + cell.X, y, cell.Width, cell.Height);
                foreach (var cell in row.Cells)
                {
                    var room = RoomOf(cell);
                    if (cell.Background != null) yield return new(room, Look.Background);
                    if (cell.Borders is { } borders) foreach (var line in LinesOf(borders, room)) yield return line;
                }
                foreach (var (cell, piece, px, py) in row.Contents(x, y, double.PositiveInfinity))
                    foreach (var one in ShownBy(piece, px, py)) yield return cell.Clipped ? one with { At = RowFragment.Common(one.At, RoomOf(cell)) } : one;
                break;
            case PictureFragment or RuleFragment:
                yield return new(BoundsOf(f, x, y), f is ImageFragment ? Look.Picture : Look.Words);
                break;
            default:
                if (f is BorderedParagraphFragment { HasBorder: true } box)
                    foreach (var line in LinesOf(box.Shown, new PdfRect(x + box.BoxX, y, box.BoxWidth, f.Height - f.TrailingSpace))) yield return line;
                foreach (var (line, top) in PlacedLinesOf(f, y))
                {
                    // What is between two words is no white, but the gap of a tab is.
                    PdfRect? run = null;
                    foreach (var piece in line.PlacedMarker is { } marker ? line.Placed.Prepend(marker) : line.Placed)
                    {
                        if (run is { } before && piece.IsTab)
                        {
                            yield return new(before);
                            run = null;
                        }
                        if (!Shows(piece)) continue;
                        // From the line the text stands on up to about the height of its capitals.
                        double high = 0.7 * piece.Style.Size;
                        var own = new PdfRect(x + piece.X, top + line.Baseline - piece.Style.Rise - high, piece.Width, high);
                        run = run is { } words ? Around(words, own) : own;
                    }
                    if (run is { } last) yield return new(last);
                }
                break;
        }
    }

    // ---- where a piece is, and what it says -----------------------------------------------

    /// <summary>Where a piece stands. A new kind of piece that is no line of text needs a case here, or it has no width.</summary>
    internal static PdfRect BoundsOf(Fragment f, double x, double y)
    {
        double height = f.Height - f.TrailingSpace, left = double.PositiveInfinity, right = double.NegativeInfinity;
        void Reach(double from, double width) => (left, right) = (Math.Min(left, from), Math.Max(right, from + width));
        switch (f)
        {
            case FrameFragment frame: return new PdfRect(frame.X, frame.Y, frame.W, frame.H);
            case PictureFragment picture: Reach(picture.X, picture.W); break;
            case RuleFragment rule: Reach(0, rule.Width); break;
            case ColumnsFragment columns: Reach(0, columns.Width); break;
            case TableRowsFragment:
                foreach (var row in f is SpanGroupFragment group ? group.Rows : [(RowFragment)f]) foreach (var cell in row.Cells) Reach(cell.X, cell.Width);
                break;
            default:
                if (f is BorderedParagraphFragment { HasBorder: true } box) Reach(box.BoxX, box.BoxWidth);
                foreach (var line in LinesOf(f))
                {
                    if (line.PlacedMarker is { } marker) Reach(marker.X, marker.Width);
                    foreach (var piece in line.Placed) if (Shows(piece)) Reach(piece.X, piece.Width - piece.SpaceAfterLast);
                }
                break;
        }
        return left > right ? new PdfRect(x, y, 0, height) : new PdfRect(x + left, y, right - left, height);
    }

    private static bool Shows(Piece piece) => !piece.IsBlank || piece.Style is { Underline: true } or { Extras: { Strikethrough: true } or { Highlight: not null } } || piece.Leader != TabLeader.None;

    private static PdfRect Around(PdfRect a, PdfRect b)
    {
        // One without a width shows nothing.
        if (a.Width <= 0 || b.Width <= 0) (a, b) = a.Width <= 0 ? (a with { X = b.X }, b) : (a, b with { X = a.X });
        double left = Math.Min(a.X, b.X), top = Math.Min(a.Y, b.Y);
        return new PdfRect(left, top, Math.Max(a.Right, b.Right) - left, Math.Max(a.Bottom, b.Bottom) - top);
    }

    private static IEnumerable<LineFragment> LinesOf(Fragment f) => PlacedLinesOf(f, 0).Select(at => at.Line);

    private static IEnumerable<(LineFragment Line, double Top)> PlacedLinesOf(Fragment f, double y) => f switch
    {
        LineFragment line => [(line, y)],
        BorderedParagraphFragment p => p.Placed(y),
        NoteLine note => [(note.Line, y + note.Line.TopSpace)],
        _ => [],
    };

    /// <summary>The words that a piece starts with, up to about that many characters.</summary>
    private static string WordsOf(Fragment f, int most)
    {
        var text = new StringBuilder();
        if (f is RowFragment row)
        {
            foreach (var cell in row.Cells)
            {
                if (text.Length >= most) break;
                var words = new StringBuilder();
                for (int i = 0; i < cell.Content.Count && words.Length < 25; i++) words.Append(WordsOf(cell.Content[i], 25)).Append(LinesOf(cell.Content[i]).LastOrDefault()?.EndsHyphenated == true ? "" : " ");
                text.Append(text.Length > 0 ? " | " : "").Append(Shortened(OnOneLine(words.ToString()), 24));
            }
            return text.ToString();
        }
        if (f is SpanGroupFragment group) return WordsOf(group.Row(0), most);
        foreach (var line in LinesOf(f))
        {
            if (line.Marker is { } marker) text.Append(marker.Text).Append(' ');
            bool divided = line.EndsHyphenated;
            foreach (var piece in line.Pieces)
            {
                if (text.Length >= most) return text.ToString();
                if (divided && piece.IsHyphen) continue;
                text.Append(piece.IsTab || piece.Target is Footnote ? " " : "").Append(piece.IsTab ? "" : piece.Text);
            }
            if (!divided) text.Append(' ');
        }
        return text.ToString();
    }

    private static string OnOneLine(string text) => string.Join(' ', PdfFontFace.WithoutSteering(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Shortened(string text, int length) => text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)].TrimEnd() + "...";

    // ---- the frames of ShowLayout ---------------------------------------------------------

    /// <summary>Draws a frame around each block of a page, with its name, and one around the room for the text. Screen readers skip all of it.</summary>
    internal void Draw(PdfGraphics g, Page page, bool tagged)
    {
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 6);
        if (tagged) g.BeginArtifact();
        g.DrawRectangle(new PdfPen(PdfColor.FromHex("#9AA5AB"), 0.4), null, page.Margins.Left, page.Top, page.Size.Width - page.Margins.Left - page.Margins.Right, page.Bottom - page.Top);
        for (int i = page.From; i < page.To; i++)
        {
            var box = _boxes[i];
            var color = PdfColor.FromHex(box.Source switch { Table => "#1B6E3C", TextFrame => "#8A4B00", Paragraph when box.Kind.Contains("Heading ", StringComparison.Ordinal) => "#B3261E", _ => "#1F4FA3" });
            g.DrawRectangle(new PdfPen(color, 0.5), null, box.Bounds);
            string name = box.Kind + (box.Source is Table ? ", " + box.Details[..box.Details.IndexOf(',')] : "");
            // Beside the upper right corner, where there is seldom text.
            double width = font.MeasureWidth(name) + 3, x = Math.Clamp(box.Bounds.Right, 0, Math.Max(0, page.Size.Width - width)), y = Math.Clamp(box.Bounds.Y, 0, Math.Max(0, page.Size.Height - 7.5));
            g.DrawRectangle(null, color, x, y, width, 7.5);
            g.DrawString(name, font, PdfColor.White, x + 1.5, y + 5.8);
        }
        if (tagged) g.EndMarkedContent();
    }
}

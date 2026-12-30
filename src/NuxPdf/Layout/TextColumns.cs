namespace NuxPdf.Layout;

/// <summary>
/// Text that runs through columns beside each other, as in a newspaper: down the first, then on at the top of the second. <see cref="Section.AddColumns"/> makes
/// one. It holds what a section holds, and what is added to the section after it has the full width again.
/// </summary>
/// <remarks>
/// <para>The columns are filled to the foot of the page and go on on the next. Where they end they are made about equally high: a heading stays with its text,
/// and a picture, a chart and what is kept together are not divided for it. Footnotes stand at the foot of the page, over its full width.</para>
/// <para>It can be in the text of a section only. For things that stand beside each other, as an address beside a date, use <see cref="BlockContainer.AddSideBySide"/>.
/// In RTF the text is in one column.</para>
/// </remarks>
/// <example>
/// <code>
/// // using NuxPdf.Layout;
/// var doc = new Document { Title = "News" };
/// var section = doc.AddSection();
/// section.AddHeading("News from the workshop");
/// var columns = section.AddColumns(2);
/// columns.AddParagraph("The new hall opens in May.");
/// columns.AddColumnBreak();
/// columns.AddParagraph("The old one is for rent.");
/// doc.Save("news.pdf");
/// </code>
/// </example>
public sealed class TextColumns : BlockContainer
{
    internal TextColumns(int count) => Count = count;
    internal readonly int Count;
    internal const int Most = 20;

    /// <summary>The space between two columns in points, 18 unless it is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double Gap { get => _gap; set => _gap = GivenNumber.Size(value, "The gap between two columns", nameof(value)); }
    private double _gap = 18;

    /// <summary>The line in the middle of each gap, as high as the highest column. Null, the default, for none.</summary>
    public PdfPen? Line { get; set; }

    /// <summary>What is added after this starts the next column, or in the last column the next page.</summary>
    public void AddColumnBreak() => Add(new ColumnBreak());

    /// <summary>The width of each column where all of them, with their gaps, have that width.</summary>
    internal double ColumnWidth(double width)
    {
        double column = (width - (Count - 1) * Gap) / Count;
        return column >= 1 || Count == 1 ? Math.Max(1, column) : throw new InvalidOperationException(FormattableString.Invariant(
            $"{Count} columns with a gap of {Gap:0.##} points have no room beside each other: the text of the section is {width:0.##} points wide. Use fewer columns or a smaller {nameof(Gap)}."));
    }
}

/// <summary>The place of <see cref="TextColumns"/> in the text of a section.</summary>
internal sealed class ColumnsBlock : Block
{
    public TextColumns Content { get; }
    public ColumnsBlock(int count) => Content = new TextColumns(count) { ContentOf = this };
}

internal sealed class ColumnBreak : Block;

/// <summary>The mark of a <see cref="ColumnBreak"/>, at which <see cref="ColumnsFragment"/> divides its content. It is never drawn.</summary>
internal sealed class ColumnBreakFragment : Fragment
{
    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc) { }
}

/// <summary>
/// Text in columns, or the part of it that is on one page. For the page breaker it is one piece that can be divided, as a table row is; the columns are filled here.
/// </summary>
internal sealed class ColumnsFragment : Fragment
{
    /// <summary>What is in a column: header rows that are repeated above the rows of a table that goes on in it, and the content.</summary>
    private sealed record Column(IReadOnlyList<Fragment> Titles, IReadOnlyList<Fragment> Content)
    {
        public double Height => HeightOf(Titles) + RowFragment.ContentHeightOf(Content);
    }

    /// <summary>Where the text goes on: what is left of one of the <see cref="Parts"/>, and the number of the part after it.</summary>
    private readonly record struct Place(IReadOnlyList<Fragment> Content, int Next);

    public int Count { get; }
    public double ColumnWidth { get; }
    private readonly double _gap;
    /// <summary>The first column is at the right.</summary>
    public bool FromRight;
    private readonly PdfPen? _line;
    /// <summary>The most room that a page has for it.</summary>
    private double _pageRoom;
    /// <summary>All of the text, divided at its column breaks. The parts of the columns on several pages share it.</summary>
    public IReadOnlyList<List<Fragment>> Parts { get; }
    private readonly Place _start;
    private List<Column>? _columns;     // null where no page has room for all of it
    /// <summary>The height of what fits on no page. It is divided in any case.</summary>
    private const double OnNoPage = 1_000_000;

    public ColumnsFragment(TextColumns of, double columnWidth, IReadOnlyList<List<Fragment>> parts)
    {
        (Count, ColumnWidth, _gap, _line, Parts, _start) = (of.Count, columnWidth, of.Gap, of.Line, parts, new Place(parts[0], 1));
        (SplitEagerly, _most) = (true, Count);
        TopSpace = parts[0].Count > 0 ? parts[0][0].TopSpace : 0;
    }

    private ColumnsFragment(ColumnsFragment whole, Place start, List<Column>? columns)
    {
        FromRight = whole.FromRight;
        (Count, ColumnWidth, _gap, _line, _pageRoom, Parts, _start, _columns) = (whole.Count, whole.ColumnWidth, whole._gap, whole._line, whole._pageRoom, whole.Parts, start, columns);
        (SplitEagerly, _most) = (true, Count);
    }

    public double Width => Count * ColumnWidth + (Count - 1) * _gap;

    /// <summary>Finds how high the columns are where they are equally high: called when the rows of its tables that belong together are known.</summary>
    /// <param name="pageRoom">The most room that a page has: this one, or one of the next where pages have headers and footers of their own.</param>
    public ColumnsFragment Measure(double pageRoom)
    {
        // Rows joined by a cell are one piece. Where no page has room for it beneath the header rows, it is divided and these stay, as at full width.
        foreach (var part in Parts)
            foreach (var f in part)
                if (f is SpanGroupFragment { RepeatOnNewPage: { } titles } group && HeightOf(titles) + group.Height > pageRoom + 0.01) group.SplitEagerly = true;
        return Filled(pageRoom);
    }

    private ColumnsFragment Filled(double pageRoom)
    {
        _pageRoom = pageRoom;
        TrailingSpace = Parts[^1].Count > 0 ? Parts[^1][^1].TrailingSpace : 0;
        _columns = Balanced(_pageRoom);
        Height = (_columns is { } known ? HeightOf(known) : OnNoPage) + TrailingSpace;
        return this;
    }

    private static double HeightOf(IReadOnlyList<Fragment> titles)
    {
        double height = 0;
        for (int i = 0; i < titles.Count; i++) height += titles[i].Height;
        return height;
    }

    private static double HeightOf(List<Column> columns) => columns.Max(static column => column.Height);

    public override double MinimumHeight => Math.Min(Height, HeightOf(TitlesOf(_start.Content)) + LeadingKeepHeight(_start.Content, 0, out _));

    private static IReadOnlyList<Fragment> TitlesOf(IReadOnlyList<Fragment> content) => content.Count > 0 && content[0].RepeatOnNewPage is { } rows ? rows : [];

    // ---- filling --------------------------------------------------------------------------

    private Place? After(int part) => part < Parts.Count ? new Place(Parts[part], part + 1) : null;

    /// <summary>
    /// Fills columns of that height one after the other. Rest: where what has no room in them starts, or null. Where a column is lower than those of a whole
    /// page and the next piece has no room in it, the page ends there.
    /// </summary>
    private List<Column> Fill(double height, out Place? rest, int count, bool balancing = false)
    {
        var columns = new List<Column>(count);
        rest = _start;
        while (columns.Count < count && rest is var (content, next))
        {
            // Two breaks after one another leave a column empty.
            if (content.Count == 0)
            {
                columns.Add(new([], []));
                rest = After(next);
                continue;
            }
            var titles = TitlesOf(content);
            double above = HeightOf(titles);
            // They are left out where no page has room for them with the start of a row, as at full width. In a lower column the row goes on to the next one.
            if (above + content[0].MinimumHeight > _pageRoom + 0.01) (titles, above) = ([], 0);
            var (head, tail) = Divide(content, height - above, Keeping.Kept, starts: false);
            if (!Shows(head) && tail.Count > 0)
            {
                // Something is taken into the first column in any case, so that the text goes on: the page breaker asked whether there is room
                // for its start. Columns that are made equally high are never so low that a heading parts from its text for it.
                if (balancing || height < _pageRoom - 0.01 && (_apart ? columns.Exists(static column => Shows(column.Content)) : columns.Count > 0)) break;
                // Space at the start that leaves the text beneath it no room has the column for itself.
                int spaces = 0;
                while (content[spaces] is GapFragment) spaces++;
                if (spaces > 0)
                {
                    columns.Add(new([], []));
                    rest = new Place(Remainder<Fragment>.After(content, spaces), next);
                    continue;
                }
                (head, tail) = Divide(content, height - above, Keeping.AsFits, starts: true);
                if (!Shows(head)) (head, tail) = Divide(content, height - above, Keeping.Forced, starts: true);
            }
            columns.Add(new(titles, head));
            rest = tail.All(static f => f is GapFragment) ? After(next) : new Place(tail, next);
        }
        return columns;

        static bool Shows(IReadOnlyList<Fragment> pieces) => pieces.Any(static f => f is not GapFragment);
        static (IReadOnlyList<Fragment> Head, IReadOnlyList<Fragment> Tail) Divide(IReadOnlyList<Fragment> content, double room, Keeping keeping, bool starts) =>
            RowFragment.DivideCell(content, room, keeping, dropSpace: true, 0, new PartsMade(), starts);
    }

    /// <summary>The lowest columns that hold all of it, no higher than the room; null where none do.</summary>
    private List<Column>? Balanced(double room)
    {
        // Between two column breaks the columns can be much lower than what they hold together would have them.
        double low = Parts.Count > 1 ? 0 : 0.8 * RowFragment.ContentHeightOf(_start.Content) / Count, high = room;
        if (low > high || All(high) is not { } best) return null;
        for (int i = 0; i < 16 && high - low > 0.1; i++)
        {
            double middle = (low + high) / 2;
            if (All(middle) is { } lower) (best, high) = (lower, Math.Min(middle, HeightOf(lower)));
            else low = middle;
        }
        return best;

        List<Column>? All(double height) => Fill(height, out var rest, Count, balancing: true) is var columns && rest is null && HeightOf(columns) <= height + 0.01 ? columns : null;
    }

    // The page breaker first asks for the part that has all the room of the page, and then, where the footnotes of that part have no room beneath it, for lower
    // ones. Lower than its start is nothing but the start, alone in the first column: a heading would part from its text otherwise.
    private double _hadRoom;
    // Where not even the start has room above its notes: how many columns may be filled, and whether blocks that are kept with the next are parted.
    private int _most;
    private bool _apart;

    /// <summary>Lets the next parts have all columns.</summary>
    public void FillAll() => (_most, _apart) = (Count, false);

    /// <summary>
    /// Lets the next parts have less, for a page on which none has room above its notes: a column fewer each time, so that the notes of the last one
    /// go with it, and then, where that is asked for, the start of what is kept together and is higher with its notes than a page. False where nothing is left to try.
    /// </summary>
    public bool FillLess(bool part)
    {
        if (_apart || _most == 1 && !part) return false;
        if (_most > 1) _most--;
        else (_most, _apart) = (Count, true);
        return true;
    }

    public override (Fragment Head, Fragment? Tail)? Split(double available)
    {
        double least = MinimumHeight;
        bool start = !_apart && available < least - 0.01 && _hadRoom >= least;
        var columns = start ? Fill(least, out var rest, 1) : Fill(available, out rest, _most);
        // A heading stays with its text all the same: a part that ends with one is too low to show anything.
        if (_apart && rest != null && columns.Exists(static column => column.Content.LastOrDefault(static f => f is not GapFragment) is { StartsHeading: true })) (columns, rest) = ([new([], [])], _start);
        if (!start && HeightOf(columns) <= available + 0.01) _hadRoom = Math.Max(_hadRoom, available);
        // The page ends with this part: the space beneath the text is dropped there.
        var head = new ColumnsFragment(this, _start, columns) { TopSpace = TopSpace, Height = HeightOf(columns) };
        return (head, rest is { } left ? new ColumnsFragment(this, left, null).Filled(_pageRoom) : null);
    }

    // The page breaker divides what fits on no page before it is placed. Were it not to, the last column would hold what is left: no text is lost.
    private List<Column> Columns
    {
        get
        {
            if (_columns != null) return _columns;
            _columns = Fill(Math.Max(1, RowFragment.ContentHeightOf(_start.Content) / Count), out var rest, Count);
            for (; rest is var (content, next); rest = After(next)) _columns[^1] = new(_columns[^1].Titles, [.. _columns[^1].Content, .. content]);
            return _columns;
        }
    }

    // ---- what the page breaker asks -------------------------------------------------------

    // A page number in a repeated header row has room for the widest of all its pages, as in one that is repeated at the top of a page.
    public override IEnumerable<object> Anchors => Columns.SelectMany(static column =>
        column.Titles.SelectMany(static f => f.Anchors).Where(static key => key is PageNumberPlace).Concat(column.Content.SelectMany(static f => f.Anchors)));

    public override void FindNotes(NoteFinder found, bool start)
    {
        if (start) FindNotesOfKept(_start.Content, 0, found);
        else if (_columns != null) foreach (var column in _columns) foreach (var f in column.Content) f.FindNotes(found, start: false);
        else for (Place? at = _start; at is var (content, next); at = After(next)) foreach (var f in content) f.FindNotes(found, start: false);
    }

    /// <summary>What is in each column, with its place. Repeated: a header row that stands there once more.</summary>
    public IEnumerable<List<(Fragment Piece, double X, double Y, bool Repeated)>> Placed(double x, double y)
    {
        for (int i = 0; i < Columns.Count; i++)
        {
            double left = x + (FromRight ? Count - 1 - i : i) * (ColumnWidth + _gap), top = y;
            var pieces = new List<(Fragment, double, double, bool)>();
            foreach (var title in Columns[i].Titles)
            {
                pieces.Add((title, left, top, true));
                top += title.Height;
            }
            pieces.AddRange(TableRowsFragment.From(Columns[i].Content, 0, left, top).Select(static at => (at.Piece, at.X, at.Y, false)));
            yield return pieces;
        }
    }

    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        bool tagged = rc?.Tagged == true;
        if (_line != null && Columns.FindLastIndex(static column => column.Content.Count > 0) is > 0 and var last)
        {
            if (tagged) g.BeginArtifact();
            for (int i = 1; i <= last; i++)
            {
                double at = x + (FromRight ? Count - i : i) * (ColumnWidth + _gap) - _gap / 2;
                g.DrawLine(_line, at, y, at, y + HeightOf(Columns));
            }
            if (tagged) g.EndMarkedContent();
        }
        // What the document does with the pieces of a page is done here with those of a column.
        var (container, artifact, repeats) = (rc?.Container, rc?.Artifact, rc?.Repeated ?? false);
        if (rc != null) rc.Container = LayoutEngine.InColumns;
        foreach (var pieces in Placed(x, y))
        {
            if (rc != null) rc.Column++;
            if (rc?.CutLines != null) RowFragment.WarnOfCuts(rc, pieces.Select(static at => at.Piece));
            for (int i = 0; i < pieces.Count; i++)
            {
                var (f, left, top, repeated) = pieces[i];
                bool wrap = tagged && repeated;
                if (wrap) g.BeginArtifact();
                if (rc != null) (rc.Artifact, rc.Repeated) = wrap ? ("", true) : (artifact, repeats || repeated);
                if (f is TableRowsFragment rows)
                {
                    if (!repeated && (i == 0 || pieces[i - 1].Repeated || pieces[i - 1].Piece is not TableRowsFragment)) rows.StartsPart();
                    if (!rows.Seen) TableRowsFragment.DrawBackgrounds(pieces.Skip(i).TakeWhile(next => next.Repeated == repeated).Select(static at => (at.Piece, at.X, at.Y)), g, rc);
                    if (rc != null && top + f.Height - f.TrailingSpace > rc.PageBottom + 0.01) NoteRoom(rows, Math.Max(0, rc.PageBottom - top));
                }
                rc?.SeeKept(f);
                f.Draw(g, left, top, rc);
                if (wrap) g.EndMarkedContent();
            }
        }
        if (rc != null) (rc.Container, rc.Artifact, rc.Repeated, rc.Column) = (container, artifact, repeats, 0);
    }

    // For the warnings about rows that run over the bottom of the page.
    private static void NoteRoom(TableRowsFragment rows, double room)
    {
        if (rows is SpanGroupFragment group) group.NoteRoom(room);
        else if (rows is RowFragment { ExactHeight: not null } tall) tall.RoomOnPage = room;
        else SpanGroupFragment.NoteRoomInside((RowFragment)rows, room);
    }
}

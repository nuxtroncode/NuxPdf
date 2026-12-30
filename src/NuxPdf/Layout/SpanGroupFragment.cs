namespace NuxPdf.Layout;

/// <summary>
/// Rows of a table that cells spanning rows join, as one piece that is divided between pages. It is cut between two
/// of its rows, or inside a row that may be divided, and every cell that spans the cut is divided there as a cell of
/// a divided row is: what fits of its content stays, in a box with the background and the borders of the cell, and
/// the rest goes on in a box of its own on the first row after the cut. A part that is not divided draws its rows
/// one after the other, each as it would draw itself.
/// <para>
/// The rows after a cut are not copied: a part is a range of the rows of the whole, with the row it starts with
/// where that is new (what is left of a divided row, or the next row with the cells that go on in it), and the
/// heights by which rows after it grew for such cells. So dividing costs what is placed on the page, whatever
/// follows it.
/// </para>
/// </summary>
internal sealed class SpanGroupFragment : TableRowsFragment
{
    private readonly List<RowFragment> _rows;       // shared by all the parts after the same rows; never changed
    private readonly double[] _tops;                // _tops[i] is the height of the rows before _rows[i]
    private readonly int[] _free;                   // _free[i] is the last row up to _rows[i] without an exact height; -1 where there is none
    private readonly int[] _smaller;                // the last row that holds an image made smaller; -1 where there is none, -2 until it is asked for
    private readonly int _from, _to;                // the rows of _rows in this part
    private readonly RowFragment? _lead;            // the row before them, which only this part has
    private readonly bool _leadIsRest;              // the lead row is what is left of a row above the cut, and not the next row
    private readonly List<(int Row, double Extra)>? _grown;  // rows of _rows that are taller here than their own height says

    /// <summary>The rows as they were laid out, the first to the last that a cell joins to the one before it.</summary>
    public SpanGroupFragment(List<RowFragment> rows)
    {
        _rows = rows;
        _to = rows.Count;
        _tops = new double[rows.Count + 1];
        _free = new int[rows.Count];
        _smaller = [-2];
        for (int i = 0; i < rows.Count; i++)
        {
            _tops[i + 1] = _tops[i] + rows[i].Height;
            _free[i] = rows[i].ExactHeight is null ? i : i == 0 ? -1 : _free[i - 1];
            rows[i].InGroup = true;
        }
        Height = _tops[^1];
    }

    // A part after a cut: the lead row, then the rows of the whole from index from on.
    private SpanGroupFragment(SpanGroupFragment whole, RowFragment lead, bool leadIsRest, int from, List<(int Row, double Extra)>? grown)
    {
        _rows = whole._rows;
        _tops = whole._tops;
        _free = whole._free;
        _smaller = whole._smaller;
        _to = whole._to;
        _from = from;
        _lead = lead;
        _leadIsRest = leadIsRest;
        _grown = grown;
        double height = lead.Height + (_tops[_to] - _tops[from]);
        if (grown != null) foreach (var (_, extra) in grown) height += extra;
        Height = height;
    }

    private int Lead => _lead is null ? 0 : 1;
    public int Count => Lead + _to - _from;
    private int Index(int i) => _from + i - Lead;
    public RowFragment Row(int i) => i < Lead ? _lead! : _rows[Index(i)];

    private double Extra(int index)
    {
        double extra = 0;
        if (_grown != null) foreach (var (row, more) in _grown) if (row == index) extra += more;
        return extra;
    }

    private double HeightOf(int i) => i < Lead ? _lead!.Height : _rows[Index(i)].Height + Extra(Index(i));

    /// <summary>The row with the height it has in this part.</summary>
    private RowFragment Whole(int i)
    {
        if (i < Lead) return _lead!;
        var row = _rows[Index(i)];
        double extra = Extra(Index(i));
        if (extra == 0) return row;
        var taller = row.Copy();
        taller.Height += extra;
        return taller;
    }

    public IEnumerable<RowFragment> Rows
    {
        get { for (int i = 0; i < Count; i++) yield return Row(i); }
    }

    public override IEnumerable<object> Anchors => Rows.SelectMany(row => row.Anchors);

    /// <summary>
    /// Whether one of the rows holds an image made smaller, and one, that or another, has no exact height. The rows of
    /// the whole are looked through once for all its parts, not again on each page: a part has the last of them.
    /// </summary>
    public override bool MadeSmaller
    {
        get
        {
            bool free = _lead is { ExactHeight: null } || _to > _from && _free[_to - 1] >= _from;
            if (!free) return false;
            if (_lead?.HoldsImageMadeSmaller == true) return true;
            if (_smaller[0] == -2) _smaller[0] = _rows.FindLastIndex(row => row.HoldsImageMadeSmaller);
            return _smaller[0] >= _from;
        }
    }

    // The heights of the rows one by one, as when each row was a fragment of its own.
    public override double AddTo(double sum, double lead = 0)
    {
        int n = Count;
        for (int i = 0; i < n; i++) sum += (i == 0 ? lead : 0) + HeightOf(i);
        return sum;
    }

    // Rows that fit on a page stay together. Rows that are divided in any case need room for their start: the
    // first row, or its start where it may be divided, and the start of each cell that spans rows from it.
    public override double MinimumHeight
    {
        get
        {
            if (!SplitEagerly) return Height;
            var first = Row(0);
            double own = 0, spans = 0, padding = first.Padding;
            bool divisible = false;
            foreach (var c in first.Cells)
            {
                if (c.Content.Count == 0) continue;
                double start = LeadingKeepHeight(c.Content, 0, out _);
                if (c.RowSpan > 1) spans = Math.Max(spans, start + 2 * padding);
                else
                {
                    own = Math.Max(own, start);
                    divisible |= start < c.ContentHeight - 0.01;
                }
            }
            double height = HeightOf(0);
            double row = first is { CanSplit: true, SplitEagerly: true } && divisible ? Math.Min(height, own + 2 * padding) : height;
            return Math.Min(Height, Math.Max(row, spans));
        }
    }

    public override void FindNotes(NoteFinder found, bool start)
    {
        if (!start || MinimumHeight >= Height)
        {
            foreach (var row in Rows) row.FindNotes(found, start: false);
            return;
        }
        var first = Row(0);
        foreach (var c in first.Cells)
            if (c.RowSpan > 1 || first is { CanSplit: true, SplitEagerly: true }) FindNotesOfKept(c.Content, 0, found);
            else foreach (var f in c.Content) f.FindNotes(found, start: false);
    }

    /// <summary>
    /// Whether a first part that shows something of the rows, a line of one cell at the least, fits in the room. That
    /// may be much lower than <see cref="MinimumHeight"/>, which has room for the start of each cell of the first row.
    /// </summary>
    internal bool StartsIn(double room)
    {
        if (room <= 0.01) return false;
        // That height counts no space at the start of a cell, which may leave no room for what follows it.
        if (MinimumHeight <= room + 0.01) return Height <= room + 0.01 || PlacedIn(room).Reach(room) <= room + 0.01;
        return SplitDroppingSpace(room) is { } part && part.Head.Height - part.Head.TrailingSpace <= room + 0.01 && Shows(part.Head);
    }

    /// <summary>What is placed at the top of a page with this room: the first part, or all of the rows where they are not divided.</summary>
    internal SpanGroupFragment PlacedIn(double room) => room > 0.01 && SplitDroppingSpace(room) is { } part ? (SpanGroupFragment)part.Head : this;

    /// <summary>
    /// Whether the part starts with a row whose exact height is more than the room, and which holds only its own
    /// cells: nothing is left in it of a cell that spans rows from above, whose lines would be pushed down with it.
    /// </summary>
    internal bool StartsWithExactRowTallerThan(double room) =>
        Row(0).ExactHeight is { } height && height > room + 0.01
        && (_lead is null || _lead.Cells.All(c => c.Content.Count == 0 || _rows[_from - 1].Cells.Contains(c)));

    /// <summary>How far beneath the top of the part the last of what it shows starts, as for a row, or something beneath the limit.</summary>
    internal double LastShown(double limit)
    {
        double most = 0, y = 0;
        for (int i = 0; i < Count && most <= limit; i++)
        {
            most = Math.Max(most, y + RowFragment.LastShown(Row(i), limit - y + 1));
            y += HeightOf(i);
        }
        return most;
    }

    /// <summary>How far beneath the top of the part its text and its pictures reach in the room of a page, as for a row.</summary>
    internal double Reach(double room)
    {
        double most = 0, y = 0;
        for (int i = 0; i < Count; i++)
        {
            most = Math.Max(most, y + ReachOf(i, room - y));
            y += HeightOf(i);
        }
        return most;
    }

    // Where a row passes the page, what its cells show in the middle or at the bottom moves up (StartOf), so it is
    // measured from the top.
    private double ReachOf(int i, double room)
    {
        double most = 0;
        foreach (var c in Row(i).Cells) most = Math.Max(most, RowFragment.Reach(c, Row(i).Padding, 0, room));
        return most;
    }

    /// <summary>
    /// Tells each row that passes the room the page has how much room there was, so that the warning about it is
    /// given: a row with an exact height, as the page breaker tells a row of its own, and another where something in
    /// it passes the room, as nothing smaller of it could be placed.
    /// </summary>
    public void NoteRoom(double room)
    {
        double top = 0;
        for (int i = 0; i < Count; i++)
        {
            var row = Row(i);
            double height = HeightOf(i);
            if (row.ExactHeight != null)
            {
                if (top + height > room + 0.01) row.RoomOnPage = Math.Max(0, room - top);
            }
            else if (top + ReachOf(i, room - top) > room + 0.01) row.RoomForStart = Math.Max(0, room - top);
            top += height;
        }
    }

    /// <summary>
    /// The same for rows inside the cells of a row that nothing joins: joined rows where what they show passes the
    /// room, and rows with an exact height that pass it.
    /// </summary>
    public static void NoteRoomInside(RowFragment row, double room)
    {
        foreach (var c in row.Cells)
        {
            double y = row.Padding + row.StartOf(c, room);
            for (int i = 0; i < c.Content.Count; i++)
            {
                var piece = c.Content[i];
                if (i > 0) y += piece.TopSpace;
                // A row with an exact height is not divided here either, and is reported as one in the text of a section.
                if (piece is RowFragment { ExactHeight: not null } tall && y + tall.Height > room + 0.01) tall.RoomOnPage = Math.Max(0, room - y);
                if (y + piece.Height > room + 0.01)
                {
                    if (piece is SpanGroupFragment group) group.NoteRoom(room - y);
                    else if (piece is RowFragment inner) NoteRoomInside(inner, room - y);
                }
                y += piece.Height;
            }
        }
    }

    // ---- dividing -------------------------------------------------------------------------

    internal override (Fragment Head, Fragment? Tail)? Divide(double available, Keeping keeping, bool dropSpace, PartsMade made, bool starts)
    {
        if (!made.TryGet(this, available, keeping, dropSpace, starts, out var parts))
        {
            parts = MakeParts(available, keeping, dropSpace, made, starts);
            made.Add(this, available, keeping, dropSpace, starts, parts);
        }
        return parts;
    }

    private (Fragment Head, Fragment? Tail)? MakeParts(double available, Keeping keeping, bool dropSpace, PartsMade made, bool starts)
    {
        int n = Count, k = 0;
        double top = 0;
        while (k < n && top + HeightOf(k) <= available + 0.01) top += HeightOf(k++);
        if (k == n) return null;
        // The row the room ends in is divided where a row of its own would be: a row that keeps together moves
        // whole unless it starts the part. Otherwise the cut is above it.
        var row = Row(k);
        if (row.CanSplit && (k == 0 || keeping != Keeping.Kept || row.SplitEagerly) && Within(k, top, available, keeping, dropSpace, made, starts) is { } within) return within;
        // A first part that shows nothing, rows without content above the cut, is made only where nothing else
        // can be: a less careful division may show something of the row the room ends in.
        if (k > 0 && Between(k, top, available, keeping, dropSpace, made, starts) is { } between && (keeping == Keeping.Forced || Shows(between.Head))) return between;
        // Nothing of the first row can be placed in the room, and it cannot be divided: it is placed whole, as a
        // row of its own is, and the rows after it go on.
        return keeping == Keeping.Forced && k == 0 && n > 1 ? Between(1, HeightOf(0), available, keeping, dropSpace, made, starts) : null;
    }

    private static bool Shows(Fragment part)
    {
        foreach (var row in ((SpanGroupFragment)part).Rows)
            foreach (var c in row.Cells)
                foreach (var f in c.Content)
                    if (f is not GapFragment) return true;
        return false;
    }

    /// <summary>The cells that span rows from a row above row k down to it or past it, each with its row and the top of that row.</summary>
    private List<(RowFragment.CellBox Box, int Row, double Top)> Above(int k)
    {
        var above = new List<(RowFragment.CellBox, int, double)>();
        double top = 0;
        for (int i = 0; i < k; i++)
        {
            foreach (var c in Row(i).Cells)
                if (c.RowSpan > 1 && i + c.RowSpan > k) above.Add((c, i, top));
            top += HeightOf(i);
        }
        return above;
    }

    /// <summary>What is left of a cell after a cut.</summary>
    private static RowFragment.CellBox Left(RowFragment.CellBox of, IReadOnlyList<Fragment> content, int rowSpan)
    {
        var left = Part(of, content, rowSpan);
        left.GoesOnFrom(of);
        return left;
    }

    private static RowFragment.CellBox Part(RowFragment.CellBox of, IReadOnlyList<Fragment> content, int rowSpan)
    {
        var part = RowFragment.CloneBox(of);
        part.Content = content;
        part.ContentHeight = RowFragment.ContentHeightOf(content);
        part.Column = of.Column;
        part.RowSpan = rowSpan;
        return part;
    }

    private static (IReadOnlyList<Fragment> Head, IReadOnlyList<Fragment> Tail) Cut(RowFragment.CellBox box, double room, Keeping keeping, bool dropSpace, double padding, PartsMade made, bool starts)
    {
        var cut = RowFragment.DivideCell(box.Content, room, keeping, dropSpace, padding, made, starts);
        // Blank space is no part of its own, as in a row.
        if (cut.Tail.All(f => f is GapFragment)) cut.Tail = [];
        return cut;
    }

    /// <summary>The rows before row k as the first part has them. A row is copied before a cell of it is replaced.</summary>
    private List<RowFragment> HeadRows(int k)
    {
        var head = new List<RowFragment>(k + 1);
        for (int i = 0; i < k; i++) head.Add(Whole(i));
        return head;
    }

    private void Replace(List<RowFragment> head, int row, RowFragment.CellBox box, RowFragment.CellBox with)
    {
        if (ReferenceEquals(head[row], Row(row))) head[row] = head[row].Copy();
        head[row].Cells[head[row].Cells.IndexOf(box)] = with;
    }

    private static void Insert(RowFragment row, RowFragment.CellBox box)
    {
        int at = 0;
        while (at < row.Cells.Count && row.Cells[at].X <= box.X) at++;
        row.Cells.Insert(at, box);
    }

    /// <summary>How much at the end of the content of a cell is cut off, as its rows all have an exact height and are too low for it.</summary>
    private static double CutOff(RowFragment.CellBox box, double padding) => box.Clipped ? Math.Max(0, box.ContentHeight + padding - box.Height) : 0;

    /// <summary>
    /// Whether what is left of a cell needs a row more than the given rows, which it goes on in: they all have an
    /// exact height, so that none becomes taller for it, and something that the cell shows where it is not divided
    /// would pass the bottom edge of the last.
    /// </summary>
    private bool NeedsRow(IReadOnlyList<Fragment> left, double cutOff, double padding, int first, int count)
    {
        if (left.Count == 0) return false;
        if (count == 0) return true;
        if (_free[Index(first + count - 1)] >= Index(first)) return false;
        double have = _tops[Index(first + count)] - _tops[Index(first)];
        return RowFragment.ContentHeightOf(left) - cutOff > have - padding + 0.01;
    }

    /// <summary>What is left of row k, a row of its own at the top of the next part, without its cells.</summary>
    private RowFragment RestOf(int k)
    {
        var row = Row(k);
        var rest = row.Clone();
        rest.CanSplit = true;
        rest.SplitEagerly = row.SplitEagerly;
        rest.Height = 2 * row.Padding;
        rest.CutOffHeight = row.ExactHeight ?? row.CutOffHeight;
        return rest;
    }

    /// <summary>
    /// The cut inside row k: of each of its cells, and of each cell that spans rows from above into it, what fits
    /// in the room is placed. Null where nothing of the row can be placed, or where all of it could but the row is
    /// taller by its least height: such a row is not divided.
    /// </summary>
    private (Fragment Head, Fragment? Tail)? Within(int k, double top, double available, Keeping keeping, bool dropSpace, PartsMade made, bool starts)
    {
        var row = Row(k);
        double padding = row.Padding;
        var above = Above(k);
        int own = row.Cells.Count;
        var cuts = new (IReadOnlyList<Fragment> Head, IReadOnlyList<Fragment> Tail)[own + above.Count];
        bool moved = false, left = false;
        double height = 2 * padding;
        for (int c = 0; c < cuts.Length; c++)
        {
            var box = c < own ? row.Cells[c] : above[c - own].Box;
            double from = c < own ? top : above[c - own].Top;
            // Of a cell that is cut off no more is placed than it shows where it is not divided.
            double shown = box.ContentHeight - CutOff(box, padding);
            cuts[c] = Cut(box, Math.Min(available - from - 2 * padding, shown), keeping, dropSpace, padding, made, starts && from == 0);
            left |= cuts[c].Tail.Count > 0;
            // How tall the part of row k must be for what the cell places.
            double reach = from + Math.Min(RowFragment.ContentHeightOf(cuts[c].Head), shown) + 2 * padding - top;
            height = Math.Max(height, reach);
            moved |= (c < own || reach > 2 * padding + 0.01) && cuts[c].Head.Any(f => f is not GapFragment);
        }
        if (!left) height = Math.Max(height, row.LeastHeight);
        bool over = top + height > available + 0.01;
        // What is left of a row has no least height. Where nothing of it fits, it is placed though it runs over the
        // bottom, and the rows after it go on.
        bool alone = keeping == Keeping.Forced && k == 0 && _leadIsRest && Count > 1;
        if (left ? !moved || k > 0 && over : over && !alone) return null;

        var head = HeadRows(k);
        var first = row.Clone();
        first.Height = height;
        var carried = new List<(RowFragment.CellBox Box, int After, double CutOff)>();
        bool needsRow = false;
        for (int c = 0; c < cuts.Length; c++)
        {
            var box = c < own ? row.Cells[c] : above[c - own].Box;
            // The rows after row k that the cell covers.
            int after = (c < own ? 0 : above[c - own].Row - k) + box.RowSpan - 1;
            double cutOff = CutOff(box, padding);
            var placed = Part(box, cuts[c].Head, c < own ? 1 : k - above[c - own].Row + 1);
            double end = box.ContentHeight - cutOff + padding;
            if (cutOff > 0 && placed.ContentHeight > end + 0.01) (placed.TooTall, placed.Clipped, placed.Height) = (true, true, end);
            if (c < own) first.Cells.Add(placed);
            else Replace(head, above[c - own].Row, box, placed);
            carried.Add((Left(box, cuts[c].Tail, after), after, cutOff));
            // What is left of a cell needs rows with room for it: those after row k that it covers, or what is left of row k.
            needsRow |= NeedsRow(cuts[c].Tail, cutOff, padding, k + 1, after);
        }
        head.Add(first);
        var start = new SpanGroupFragment(head) { TopSpace = TopSpace };

        RowFragment lead;
        var goOn = new List<(RowFragment.CellBox Box, double CutOff)>();
        if (needsRow)
        {
            lead = RestOf(k);
            foreach (var (box, after, cutOff) in carried)
            {
                box.RowSpan = after + 1;
                lead.Cells.Add(box);
                if (after == 0) lead.Height = Math.Max(lead.Height, box.ContentHeight + 2 * padding);
                else goOn.Add((box, cutOff));
            }
            lead.Cells.Sort((a, b) => a.X.CompareTo(b.X));
            return (start, Rest(lead, k + 1, goOn, leadIsRest: true));
        }
        if (k + 1 == Count) return (start, null);
        lead = Whole(k + 1).Copy();
        foreach (var (box, after, cutOff) in carried)
        {
            if (after == 0) continue;
            Insert(lead, box);
            goOn.Add((box, cutOff));
        }
        return (start, Rest(lead, k + 2, goOn, leadIsRest: false));
    }

    /// <summary>
    /// The cut above row <paramref name="count"/>: the rows before it are placed, and of each cell that spans rows
    /// from one of them into the rows after, what fits above the cut and in the room. Where the rows after the cut
    /// have an exact height, and too little room for what is left of a cell, the row above the cut becomes taller by
    /// what the page has room for, if it has no exact height, and what is left then has a row of its own before them.
    /// </summary>
    private (Fragment Head, Fragment? Tail)? Between(int count, double height, double available, Keeping keeping, bool dropSpace, PartsMade made, bool starts)
    {
        var above = Above(count);
        var cuts = new List<(IReadOnlyList<Fragment> Head, IReadOnlyList<Fragment> Tail)>(above.Count);
        bool needsRow = false;
        foreach (var (box, row, top) in above)
        {
            double padding = Row(row).Padding;
            var cut = Cut(box, Math.Min(height, available) - top - 2 * padding, keeping == Keeping.Forced ? Keeping.AsFits : keeping, false, padding, made, starts: false);
            cuts.Add(cut);
            needsRow |= NeedsRow(cut.Tail, CutOff(box, padding), padding, count, row + box.RowSpan - count);
        }
        var last = Row(count - 1);
        if (needsRow && last.ExactHeight is null)
        {
            // Where the room ends in the first row, that was divided within it before, if it can be.
            bool tried = keeping == Keeping.Forced && count == 1 && last.CanSplit && height > available + 0.01;
            if (!tried && Within(count - 1, height - HeightOf(count - 1), available, keeping, dropSpace, made, starts) is { } within) return within;
            // Nothing of the cells has room beside what is left of a row, and nothing else is in it: a part of that
            // alone would be followed by the same rows again.
            if (count == 1 && _leadIsRest) return null;
        }
        var head = HeadRows(count);
        var lead = needsRow ? RestOf(count - 1) : Whole(count).Copy();
        var goOn = new List<(RowFragment.CellBox Box, double CutOff)>();
        for (int i = 0; i < above.Count; i++)
        {
            var (box, row, _) = above[i];
            Replace(head, row, box, Part(box, cuts[i].Head, count - row));
            var rest = Left(box, cuts[i].Tail, row + box.RowSpan - count + (needsRow ? 1 : 0));
            Insert(lead, rest);
            goOn.Add((rest, CutOff(box, Row(row).Padding)));
        }
        var start = new SpanGroupFragment(head) { TopSpace = TopSpace };
        if (!needsRow) return (start, Rest(lead, count + 1, goOn, leadIsRest: false));
        // Beside what is left of the cells the row is empty.
        foreach (var box in last.Cells) if (box.RowSpan == 1) Insert(lead, Part(box, [], 1));
        foreach (var (box, row, _) in Above(count - 1)) if (row + box.RowSpan == count) Insert(lead, Part(box, [], 1));
        return (start, Rest(lead, count, goOn, leadIsRest: true));
    }

    /// <summary>
    /// The part after a cut: the row it starts with, and the rows from <paramref name="next"/> on. The rows keep
    /// their heights. Where what is left of a cell needs more than its rows have, the last of them without an exact
    /// height becomes taller, as in a table that is not divided. Where all have one, what was cut off stays cut off.
    /// </summary>
    private SpanGroupFragment Rest(RowFragment lead, int next, List<(RowFragment.CellBox Box, double CutOff)> goOn, bool leadIsRest)
    {
        int from = Index(next);
        List<(int Row, double Extra)>? grown = null;
        if (_grown != null) foreach (var entry in _grown) if (entry.Row >= from) (grown ??= new()).Add(entry);
        double padding = lead.Padding;
        double Have(int last)
        {
            double have = lead.Height + (_tops[last + 1] - _tops[from]);
            if (grown != null) foreach (var (row, extra) in grown) if (row <= last) have += extra;
            return have;
        }
        foreach (var (box, cutOff) in goOn)
        {
            if (box.Content.Count == 0) continue;
            int last = from + box.RowSpan - 2;
            double have = Have(last), need = box.ContentHeight + (cutOff > 0 ? padding - cutOff : 2 * padding);
            if (!(need > have)) continue;
            int stretched = last >= from ? _free[last] : -1;
            if (stretched >= from)
            {
                // One entry for a row, so that the list is never longer than the cells that span a cut.
                grown ??= new();
                int at = grown.FindIndex(entry => entry.Row == stretched);
                if (at < 0) grown.Add((stretched, need - have));
                else grown[at] = (stretched, grown[at].Extra + (need - have));
            }
            else if (lead.ExactHeight is null) lead.Height += need - have;
        }
        foreach (var (box, _) in goOn)
        {
            if (box.Content.Count == 0) continue;
            box.Height = Have(from + box.RowSpan - 2);
            box.TooTall = box.ContentHeight > box.Height - 2 * padding + 0.01;
            box.Clipped = box.TooTall && box.ContentHeight > box.Height - padding + 0.01;
        }
        return new SpanGroupFragment(this, lead, leadIsRest, from, grown) { SplitEagerly = SplitEagerly, RepeatOnNewPage = RepeatOnNewPage };
    }

    // ---- drawing --------------------------------------------------------------------------

    internal override void StartsPart() => Row(0).StartsPart();

    /// <summary>Gives each cell the height of its rows in this part, summed as the table summed them.</summary>
    private void Arrange()
    {
        int n = Count;
        for (int i = 0; i < n; i++)
        {
            foreach (var c in Row(i).Cells)
            {
                double height = 0;
                for (int k = i; k < Math.Min(n, i + Math.Max(1, c.RowSpan)); k++) height += HeightOf(k);
                c.Height = height;
            }
        }
    }

    /// <summary>See <see cref="RowFragment.EndAt"/>.</summary>
    internal void EndRowsAt(double room)
    {
        if (!MadeSmaller) return;
        Arrange();
        for (int i = 0; i < Count; i++)
        {
            RowFragment.EndAt(Row(i), room);
            room -= HeightOf(i);
        }
    }

    internal override bool Seen => Row(0).Seen;

    internal override void AddRows(List<(RowFragment Row, double X, double Y)> rows, double x, double y, RenderContext? rc)
    {
        Arrange();
        for (int i = 0; i < Count; i++)
        {
            Row(i).AddRows(rows, x, y, rc);
            y += HeightOf(i);
        }
    }

    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        Arrange();
        for (int i = 0; i < Count; i++)
        {
            Row(i).Draw(g, x, y, rc);
            y += HeightOf(i);
        }
    }
}

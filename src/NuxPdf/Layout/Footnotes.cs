namespace NuxPdf.Layout;

/// <summary>A footnote of a paragraph: the target of its mark, which is a link to it. Each is one of its own, also where two have the same text.</summary>
internal sealed class Footnote(Paragraph text)
{
    public readonly Paragraph Text = text;
    /// <summary>The size of its text, as a part of the size the document has.</summary>
    public const double Scale = 0.8;
}

/// <summary>A footnote as it was laid out with the line its mark is on.</summary>
/// <param name="Of">The footnote.</param>
/// <param name="Number">What its mark shows.</param>
/// <param name="Marked">The paragraph with the mark.</param>
internal sealed record LaidOutNote(Footnote Of, string Number, Paragraph Marked)
{
    public readonly List<NoteLine> Lines = [];
    public double Height { get; private set; }
    /// <summary>The page its mark is on, counted through the file.</summary>
    public int MarkedOn;

    public void Add(LineFragment line)
    {
        Lines.Add(new NoteLine(this, line));
        Height += Lines[^1].Height;
    }
}

/// <summary>A line of a footnote. The page breaker has them one by one, as a long note goes on at the foot of the next page.</summary>
internal sealed class NoteLine : Fragment
{
    private readonly LaidOutNote _note;
    private readonly LineFragment _line;

    public NoteLine(LaidOutNote note, LineFragment line)
    {
        (_note, _line) = (note, line);
        Height = line.TopSpace + line.Height;
    }

    public LaidOutNote Note => _note;
    public LineFragment Line => _line;
    public bool IsFirst => ReferenceEquals(_note.Lines[0], this);
    public override IEnumerable<object> Anchors => _line.Anchors;

    public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc)
    {
        if (IsFirst && rc is { Repeated: false })
        {
            rc.Targets[_note.Of] = (g.Page, y);
            // Each has an identifier in the tags (ISO 14289-1, 7.9).
            if (_line.Tag is { } tag) tag.Id = "footnote-" + (++rc.Notes).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (rc.PageNumber != _note.MarkedOn)
                rc.Warnings.Add(new LayoutWarning(LayoutWarningKind.FootnoteOnLaterPage, PdfWarningLog.Say(
                    $"Footnote {_note.Number}{(_note.Of.Text.PlainText is { Length: > 0 } text ? $", which begins \"{PdfForm.Cut(text)}\"," : "")} starts on page {rc.PageNumber}, and its mark is on page {_note.MarkedOn}, which has no room for it beneath what has to be there. Shorten that or the notes of the page."), rc.PageNumber, _note.Marked));
        }
        _line.Draw(g, x, y + _line.TopSpace, rc);
    }
}

/// <summary>Collects the footnotes whose marks are in fragments, and the text frames in these.</summary>
internal sealed class NoteFinder(Dictionary<LineFragment, List<LaidOutNote>> notes)
{
    public readonly List<LaidOutNote> Notes = [];
    public readonly List<FrameFragment> Frames = [];
    public void Look(LineFragment line)
    {
        if (notes.TryGetValue(line, out var found)) Notes.AddRange(found);
    }
}

/// <summary>
/// The foot of the page that is being filled: the footnotes on it, and those that wait for the next page. The room for the
/// text ends above them, at <see cref="Floor"/>, and each note that is added moves that up.
/// </summary>
internal sealed class PageFoot(LayoutContext ctx, double left, double width)
{
    /// <summary>The room above the first note of a page, with the short line in its middle, and the length of that line.</summary>
    private const double Gap = 8, RuleWidth = 72;

    private readonly List<(NoteLine Line, bool Repeated)> _lines = [];
    private readonly LinkedList<NoteLine> _waiting = new();
    private readonly HashSet<Footnote> _here = [], _counted = [];
    private List<(double Top, double Bottom)> _frames = [];    // from the lowest to the highest
    private double _top, _bottom, _height;
    private bool _waited;   // lines on the page waited for it

    /// <summary>Whether the document has footnotes. Where it has none, nothing here is asked and the floor is the end of the room.</summary>
    public readonly bool InUse = ctx.HasNotes;
    public double Floor { get; private set; }
    public bool Waits => _waiting.Count > 0;

    /// <summary>A new page, with the room for its text.</summary>
    public void Open(double top, double bottom)
    {
        (_top, _bottom, _height, Floor, _waited) = (top, bottom, 0, bottom, Waits);
        _lines.Clear();
        _frames = [];
        _here.Clear();
        foreach (var line in _waiting) _here.Add(line.Note.Of);
    }

    /// <summary>
    /// Puts the lines that wait at the foot of a new page. False where some have no room: the page is theirs alone then.
    /// </summary>
    public bool TakeWaiting()
    {
        while (_waiting.First is { Value: var line })
        {
            if (_lines.Count > 0 && FloorFor(_height + line.Height) < _top - 0.01) return false;
            _waiting.RemoveFirst();
            Put(line, repeated: false);
        }
        return true;
    }

    /// <summary>Gives the page another top and bottom: the notes stand at that foot from now on.</summary>
    public void Move(double top, double bottom)
    {
        (_top, _bottom) = (top, bottom);
        Floor = FloorFor(_height);
    }

    /// <summary>Whether the text of the page has room above its notes with another top and bottom, where it ends there.</summary>
    public bool HasRoom(double top, double bottom, double end)
    {
        var (top0, bottom0) = (_top, _bottom);
        Move(top, bottom);
        bool has = !(end > Floor + 0.01);
        Move(top0, bottom0);
        return has;
    }

    /// <summary>
    /// Where the notes of the page, lines of a long note that fill it, have no room with the top and the bottom of a last page, the last of them wait for
    /// the next page, as many as have room on it, and it says so. The others stay, and one does at least: the page is not the last one then. Where not even
    /// one has room there, all stay, and the last page has its footer alone, as beneath text for which it has no room.
    /// </summary>
    /// <param name="top">Where the room of this page starts as the last one.</param>
    /// <param name="bottom">Where it ends.</param>
    /// <param name="roomOnNext">The room of the next page as the last one, which can have another header.</param>
    public bool GoOnPast(double top, double bottom, Func<double> roomOnNext)
    {
        if (_lines.Count == 0 || HasRoom(top, bottom, top)) return false;
        int kept = _lines.Count;
        double room = roomOnNext();
        for (double height = Gap; kept > 1 && (height += _lines[kept - 1].Line.Height) <= room + 0.01;) kept--;
        for (int i = _lines.Count - 1; i >= kept; i--) _waiting.AddFirst(_lines[i].Line);
        Keep(kept);
        return true;
    }

    private void Put(NoteLine line, bool repeated)
    {
        _height += (_lines.Count == 0 ? Gap : 0) + line.Height;
        _lines.Add((line, repeated));
        Floor = FloorFor(_height);
    }

    /// <summary>
    /// Where the text ends above notes of this height. They stand at the foot of the page, or above a text frame that is in
    /// their way: it has its place, which the text is not kept from, but the notes would be on it wherever the text ends.
    /// </summary>
    private double FloorFor(double height)
    {
        double end = _bottom;
        if (height > 0) foreach (var frame in _frames) if (frame.Top < end && end - height < frame.Bottom) end = frame.Top;
        return end - height;
    }

    /// <summary>The notes whose marks are in the fragments from one to another; of the last, where start is set, in the part that it needs to start.</summary>
    public List<LaidOutNote> NotesOf(IReadOnlyList<Fragment> fragments, int from, int to, bool start = false)
    {
        if (!InUse) return None;
        var found = new NoteFinder(ctx.NotesOf);
        for (int i = from; i <= to; i++) fragments[i].FindNotes(found, start && i == to);
        return found.Notes;
    }
    public List<LaidOutNote> NotesOf(Fragment fragment, bool start = false) => InUse ? NotesOf([fragment], 0, 0, start) : None;
    /// <summary>No notes. Nothing is added to it.</summary>
    public readonly List<LaidOutNote> None = [];

    /// <summary>The notes of what <see cref="Fragment.LeadingKeepHeight"/> gives the height of.</summary>
    public List<LaidOutNote> NotesOfKept(IReadOnlyList<Fragment> fragments, int from)
    {
        if (!InUse) return None;
        var found = new NoteFinder(ctx.NotesOf);
        Fragment.FindNotesOfKept(fragments, from, found);
        return found.Notes;
    }

    // Goes on: of the last note its first line is enough.
    private double HeightOf(List<LaidOutNote> notes, bool goesOn, bool all)
    {
        double height = 0, rest = 0;
        _counted.Clear();
        foreach (var note in notes)
        {
            if (!all && _here.Contains(note.Of) || !_counted.Add(note.Of)) continue;
            height += note.Height;
            rest = note.Height - note.Lines[0].Height;
        }
        if (height > 0 && (all || _lines.Count == 0)) height += Gap;
        return goesOn ? height - rest : height;
    }

    /// <summary>The height these notes have on a page without others.</summary>
    public double Alone(List<LaidOutNote> notes, bool goesOn = false) => HeightOf(notes, goesOn, all: true);

    /// <summary>Whether content that ends there has room on the page with its notes; or, where the last may go on on the next page, with its first line.</summary>
    public bool Fits(double end, List<LaidOutNote> notes, bool goesOn = false)
    {
        double height = notes.Count == 0 ? 0 : HeightOf(notes, goesOn, all: false);
        // The end of a spacer without end is not a number, and counts as one that has room.
        return height > 0 ? !Waits && !(end > FloorFor(_height + height) + 0.01) : !(end > Floor + 0.01);
    }

    /// <summary>
    /// Makes room for content that is placed whether it fits or not and ends there: the last lines at the foot go to the next page, as
    /// many as it takes. A note that is there only because a header row is repeated is left out.
    /// </summary>
    public void MakeRoom(double end)
    {
        while (_lines.Count > 0 && end > Floor + 0.01)
        {
            var (line, repeated) = _lines[^1];
            if (!repeated) _waiting.AddFirst(line);
            int kept = repeated ? _lines.FindIndex(one => one.Line.Note == line.Note) : _lines.Count - 1;
            Keep(kept);
        }
    }

    // Takes all lines but the first ones from the page.
    private void Keep(int count)
    {
        for (int i = _lines.Count - 1; i >= count; i--) _height -= _lines[i].Line.Height;
        _lines.RemoveRange(count, _lines.Count - count);
        if (count == 0) _height = 0;
        Floor = FloorFor(_height);
    }

    /// <summary>Notes that a fragment is placed: its text frames are kept clear of notes, where they are not behind all of the page's text, as a frame around it is.</summary>
    public void Clear(Fragment fragment)
    {
        var found = new NoteFinder(ctx.NotesOf);
        fragment.FindNotes(found, start: false);
        if (found.Frames.Count == 0) return;
        _frames = [.. _frames.Concat(found.Frames
            .Where(frame => frame.Y > _top + 0.01 && frame.X < left + width && frame.X + frame.W > left && (frame.Children.Count > 0 || frame.Background != null || frame.Border != null))
            .Select(frame => (frame.Y, Math.Max(frame.Y + frame.H, frame.ContentBottom)))).OrderByDescending(frame => frame.Item1)];
        Floor = FloorFor(_height);
    }

    /// <summary>
    /// Whether a fragment, with content that ends there, would send lines on to the next page that have waited for this one: they
    /// would wait again there, and could do so on every page. It starts another page instead.
    /// </summary>
    public bool PutsOff(Fragment fragment, double end)
    {
        if (!_waited) return false;
        var (frames, floor) = (_frames, Floor);
        Clear(fragment);
        bool putsOff = end > Floor + 0.01;
        (_frames, Floor) = (frames, floor);
        return putsOff;
    }

    /// <summary>
    /// Adds the notes of content that was placed on the page: the lines that have room beneath it, and the rest for the next page. A note
    /// that is on the page already, as that of a paragraph that is there twice, is not added again.
    /// </summary>
    public void Add(List<LaidOutNote> notes, double end, int page, bool repeated = false)
    {
        foreach (var note in notes)
        {
            if (!_here.Add(note.Of)) continue;
            if (!repeated) note.MarkedOn = page;
            foreach (var line in note.Lines)
                if (!Waits && end <= FloorFor(_height + (_lines.Count == 0 ? Gap : 0) + line.Height) + 0.01) Put(line, repeated);
                else _waiting.AddLast(line);
        }
    }

    /// <summary>Puts the notes on their page, which is full, in the order of their numbers: that of a cell that spans rows may come after theirs.</summary>
    public void Finish(Document.PageRecord page, Action<object> land)
    {
        page.Floor = Floor;
        if (_lines.Count == 0) return;
        double y = Math.Max(Floor, _top) + Gap;
        page.Items.Add((new RuleFragment { Pen = new PdfPen(PdfColor.Black, 0.5), Width = Math.Min(RuleWidth, width), Offset = -Gap / 2 }, ctx.RightToLeft ? left + Math.Max(0, width - RuleWidth) : left, y, null));
        foreach (var (line, repeated) in _lines.OrderBy(one => one.Line.Note.Number.Length).ThenBy(one => one.Line.Note.Number, StringComparer.Ordinal))
        {
            page.Items.Add((line, left, y, repeated ? "" : null));
            // As the page numbers of a repeated header row.
            foreach (var key in line.Anchors) if (!repeated || key is PageNumberPlace) land(key);
            y += line.Height;
        }
    }
}

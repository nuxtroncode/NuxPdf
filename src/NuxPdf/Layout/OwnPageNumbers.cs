namespace NuxPdf.Layout;

/// <summary>
/// The paragraphs in the text of a section that show the number of their page (<see cref="Paragraph.AddPageNumber"/>), each with the page it
/// was laid out for: that number is in its lines. A paragraph shows the page it starts on, and the page breaker brings a block to another
/// page than it was laid out for in many ways: for its footnotes, for what it is kept with, as one of blocks that stay together and are
/// divided, behind notes that fill a page. So the one place where a piece is put on a page asks here (<see cref="StartsOn"/>), and nothing that
/// moves a piece has to think of its number.
/// </summary>
internal sealed class OwnPageNumbers
{
    private sealed class Shown(PageNo page, List<LineFragment> lines, TextAlignment align, Func<List<LineFragment>> again)
    {
        public PageNo Page = page;
        public readonly List<LineFragment> Lines = lines;
        public readonly TextAlignment Align = align;
        public readonly Func<List<LineFragment>> Again = again;
    }

    private readonly Dictionary<LineFragment, Shown> _paragraphs = new(ReferenceEqualityComparer.Instance);

    /// <summary>Notes the lines of a paragraph that was laid out with the number of a page, and how it is laid out again with the one the context then has.</summary>
    public void Note(List<LineFragment> lines, PageNo page, TextAlignment align, Func<List<LineFragment>> again) => _paragraphs[lines[0]] = new Shown(page, lines, align, again);

    /// <summary>
    /// Called for each piece of the text when it is put on its page. Where a paragraph starts with it, or in a text frame that it is, and was laid out
    /// for another page, the paragraph is laid out again and its lines show the number of this one. Where the lines would then be broken
    /// elsewhere, they keep their text and have the number in them, and what follows it makes room (<see cref="Write"/>): the page breaker has given
    /// each of them its place already, for the height it has and the footnotes whose marks are on it.
    /// </summary>
    public void StartsOn(Fragment piece, PageNo page, LayoutContext ctx)
    {
        switch (piece)
        {
            case LineFragment line: Start(line); break;
            case BorderedParagraphFragment { Lines: [var first, ..] }: Start(first); break;
            case FrameFragment frame: foreach (var child in frame.Children) StartsOn(child, page, ctx); break;
        }

        void Start(LineFragment line)
        {
            if (!_paragraphs.TryGetValue(line, out var shown) || shown.Page == page) return;
            shown.Page = page;
            // As in a cell: the number is the one that is given, and the notes of the paragraph are not laid out a second time.
            var (number, given) = (ctx.PageNumber, ctx.NumberInCells);
            (ctx.PageNumber, ctx.NumberInCells) = (page, page);
            var again = shown.Again();
            (ctx.PageNumber, ctx.NumberInCells) = (number, given);
            var lines = shown.Lines;
            bool same = again.Count == lines.Count;
            for (int k = 0; same && k < lines.Count; k++) same = NumberedParagraph.TextBeside(again[k].Pieces) == NumberedParagraph.TextBeside(lines[k].Pieces);
            for (int k = 0; k < lines.Count; k++)
                if (same) (lines[k].Pieces, lines[k].SpaceExtra) = (again[k].Pieces, again[k].SpaceExtra);
                else lines[k].SpaceExtra = Write(lines[k].Pieces, lines[k].SpaceExtra, page, shown.Align, ctx.AtStops);
        }
    }

    /// <summary>
    /// Writes the number of a page into a line that was laid out with another one. The line stays where its alignment and its tab stops have it, and
    /// is longer or shorter by what the number is: a justified one has that from its spaces, as far as they were made wider. Returns what each of
    /// these is wider by then.
    /// </summary>
    internal static double Write(List<Piece> pieces, double spaceExtra, PageNo page, TextAlignment align, Dictionary<Piece, (double Left, List<Piece> Line)>? atStops)
    {
        double left = pieces.Exists(static piece => piece.IsTab) ? 0 : align switch { TextAlignment.Right => 1, TextAlignment.Center => 0.5, _ => 0 }, wider = 0;
        foreach (var piece in pieces.FindAll(static piece => piece.Number != null))
        {
            // The first piece of a number that was cut has all of it.
            bool rest = piece.Number!.DigitsBefore > 0;
            if (!rest) piece.Text = piece.Font.Face.Joined(page.Text(piece.Number.InFile));
            double more = (rest ? 0 : piece.Font.MeasureWidth(piece.Text)) - piece.Width;
            LayoutContext.Widen(pieces, piece, more, atStops != null && atStops.TryGetValue(piece, out var at) ? at.Left : left);
            if (rest) pieces.Remove(piece);
            wider += more;
        }
        if (spaceExtra == 0 || wider == 0) return spaceExtra;
        int spaces = 0;
        for (int k = pieces.FindIndex(static piece => !piece.IsSpace); k >= 0 && k < pieces.Count; k++) if (pieces[k].IsSpace) spaces += pieces[k].Text.Length;
        if (spaces == 0) return spaceExtra;
        double each = Math.Max(-spaceExtra, -wider / spaces), moved = 0;
        bool started = false;
        foreach (var piece in pieces)
        {
            started |= !piece.IsSpace;
            piece.X += moved;
            if (!started || !piece.IsSpace) continue;
            piece.Width += each * piece.Text.Length;
            moved += each * piece.Text.Length;
        }
        return spaceExtra + each;
    }
}

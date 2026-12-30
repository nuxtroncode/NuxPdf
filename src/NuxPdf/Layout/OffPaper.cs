using NuxPdf.Barcodes;

namespace NuxPdf.Layout;

/// <summary>
/// How far a text frame runs off each edge of its paper, in points, where a reader loses something there; 0 at an edge where nothing is lost. The warning
/// (<see cref="LayoutWarningKind.ContentClipped"/>) and the report (<see cref="LayoutReport"/>) both go by it.
/// </summary>
/// <remarks>
/// <para>Lost are words, charts, codes and form fields. A background, a border and a rule tell a reader nothing, and are often set over the edge, so that no white is left where the
/// paper is cut. So are pictures: one counts where nothing of it is on the paper, or where it has a description, is over an edge by more than such a
/// strip, and does not go across the whole paper as a band or a cover does.</para>
/// <para>A frame in a frame has a place of its own, and is looked at by itself.</para>
/// </remarks>
internal sealed class OffPaper
{
    /// <summary>What is set over the edge for the cut is a strip of 3 to 5 mm; this is a quarter of an inch.</summary>
    private const double Strip = 18;

    /// <summary>Less than a point is not seen. Of large letters it is a tenth of their size: they have that much white at their sides.</summary>
    private const double Least = 1;

    private readonly double _width, _height, _floor;
    private Edges _lost;

    /// <summary>How far something is over each edge.</summary>
    internal record struct Edges(double Left, double Right, double Top, double Bottom)
    {
        public readonly bool Any => Left > 0 || Right > 0 || Top > 0 || Bottom > 0;

        /// <summary>The larger of the two at each edge where this has something.</summary>
        public readonly Edges Grown(Edges by) => new(Grow(Left, by.Left), Grow(Right, by.Right), Grow(Top, by.Top), Grow(Bottom, by.Bottom));
        private static double Grow(double own, double by) => own > 0 ? Math.Max(own, by) : 0;

        public readonly Edges Most(Edges other) => new(Math.Max(Left, other.Left), Math.Max(Right, other.Right), Math.Max(Top, other.Top), Math.Max(Bottom, other.Bottom));

        public readonly IEnumerable<(double Points, string Edge)> Named()
        {
            if (Left > 0) yield return (Left, "left");
            if (Right > 0) yield return (Right, "right");
            if (Top > 0) yield return (Top, "top");
            if (Bottom > 0) yield return (Bottom, "bottom");
        }
    }

    private OffPaper(double width, double height, double floor) => (_width, _height, _floor) = (width, height, floor);

    /// <param name="frame">The frame, after it was drawn: a line that shows the number of its page has it then.</param>
    /// <param name="width">The width of the paper.</param>
    /// <param name="height">The height of the paper.</param>
    /// <param name="floor">Where the room for the text ends on the page (<see cref="RenderContext.PageBottom"/>).</param>
    public static Edges Of(FrameFragment frame, double width, double height, double floor)
    {
        var look = new OffPaper(width, height, floor);
        var all = default(Edges);
        int without = 0;
        foreach (var (piece, x, y) in frame.Placed())
        {
            look._lost = default;
            look.Look(piece, x, y, null, ref without);
            // A table is as far off as its columns are, and not only the words in them.
            if (look._lost.Any) all = all.Most(look._lost.Grown(look.Over(LayoutReport.BoundsOf(piece, x, y))));
        }
        return all.Any && (frame.Border != null || frame.Background != null) ? all.Grown(look.Over(new PdfRect(frame.X, frame.Y, frame.W, frame.H))) : all;
    }

    private Edges Over(PdfRect r) => new(-r.X, r.Right - _width, -r.Y, r.Bottom - _height);

    // without: the column of the table the pieces are of that has a warning of its own, as its content has no room (ColumnWithoutRoom); 0 for none.
    private void Look(Fragment f, double x, double y, PdfRect? clip, ref int without)
    {
        switch (f)
        {
            case SpanGroupFragment group:
                foreach (var row in group.Rows)
                {
                    Look(row, x, y, clip, ref without);
                    y += row.Height;
                }
                break;
            case RowFragment row:
                if (row.RowNumber == 1) without = row.WidthFault?.Column ?? 0;
                foreach (var cell in row.Cells)
                {
                    if (cell.Content.Count == 0 || cell.Column == without) continue;
                    var shown = clip;
                    if (cell.Clipped)
                    {
                        var own = new PdfRect(x + cell.X, y, cell.Width, cell.Height);
                        shown = clip is { } outer ? RowFragment.Common(outer, own) : own;
                    }
                    int inner = 0;
                    double left = x + cell.X + LayoutEngine.SidePadding(row.Padding + cell.Padding, cell.Width), top = y + row.Padding + cell.Padding + row.StartOf(cell, (row.InGroup ? _floor : double.PositiveInfinity) - y);
                    // As TableRowsFragment.From places them, without an object for each cell.
                    for (int i = 0; i < cell.Content.Count; i++)
                    {
                        if (i > 0) top += cell.Content[i].TopSpace;
                        Look(cell.Content[i], left, top, shown, ref inner);
                        top = cell.Content[i].AddTo(top);
                    }
                }
                break;
            case PictureFragment picture:
                Look(picture, new PdfRect(x + picture.X, y, picture.W, picture.H), clip);
                break;
            case BorderedParagraphFragment paragraph:
                foreach (var (line, top) in paragraph.Placed(y)) Look(line, x, top, clip);
                break;
            case LineFragment line:
                Look(line, x, y, clip);
                break;
        }
    }

    private void Look(PictureFragment picture, PdfRect at, PdfRect? clip)
    {
        switch (picture)
        {
            case ImageFragment image:
                bool gone = at.Right <= Least || at.X >= _width - Least || at.Bottom <= Least || at.Y >= _height - Least;
                bool across = at.X <= Least && at.Right >= _width - Least || at.Y <= Least && at.Bottom >= _height - Least;
                if (gone || image.Described && !across) Lose(at, clip, gone ? Least : Strip);
                break;
            // A code without any room has a warning that says it may run off the paper. The light space around the others may.
            case QrCodeFragment { NoRoom: false, Block: var qr }:
                double white = at.Width * qr.Border / (qr.Code.Size + 2 * qr.Border);
                Lose(new PdfRect(at.X + white, at.Y + white, at.Width - 2 * white, at.Height - 2 * white), clip, Least);
                break;
            case DataMatrixFragment { NoRoom: false, Block.Code: var matrix }:
                double edge = at.Width / (matrix.Columns + 2 * DataMatrix.QuietZone);
                Lose(new PdfRect(at.X + edge, at.Y + edge, at.Width - 2 * edge, at.Height - 2 * edge), clip, Least);
                break;
            case BarcodeFragment { NoRoom: false, Block.Bars: var bars }:
                double module = at.Width / bars.Width, first = bars.All[0].At * module;
                Lose(at with { X = at.X + first, Width = (bars.All[^1].At + bars.All[^1].Width) * module - first }, clip, Least);
                break;
            case ChartFragment:
                Lose(at, clip, Least);
                break;
        }
    }

    private void Look(LineFragment line, double x, double y, PdfRect? clip)
    {
        double at = y + line.Baseline;
        if (line.PlacedMarker is { } marker) Look(marker, x, at, clip);
        foreach (var piece in line.Placed)
            // A field beneath the paper has a warning of its own.
            if (piece is FieldPiece field) Lose(new PdfRect(x + field.X + (line.FromRight ? field.Gap : 0), at + field.Below - field.Height, field.Width - field.Gap, field.Height), clip, Least, ownBottom: true);
            else if (!piece.IsBlank) Look(piece, x, at, clip);
    }

    private void Look(Piece piece, double x, double baseline, PdfRect? clip)
    {
        // From the line the text stands on up to about the height of its capitals. A superscript is drawn in a smaller size than its style has.
        double size = piece.Font.Size, high = 0.7 * size;
        Lose(new PdfRect(x + piece.X, baseline - piece.Style.Rise - high, piece.Width - piece.SpaceAfterLast, high), clip, Math.Max(Least, 0.1 * size));
    }

    private void Lose(PdfRect at, PdfRect? clip, double least, bool ownBottom = false)
    {
        if (clip is { } shown) at = RowFragment.Common(at, shown);
        if (at.Width <= 0 || at.Height <= 0) return;
        var over = Over(at);
        _lost = _lost.Most(new Edges(Counts(over.Left), Counts(over.Right), Counts(over.Top), ownBottom ? 0 : Counts(over.Bottom)));

        double Counts(double points) => points >= least ? points : 0;
    }
}

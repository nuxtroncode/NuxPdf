namespace NuxPdf.Layout;

// How tall a row of a table may become in a word processor, and tall blank space in a cell (NUXPDF-315). LibreOffice cuts off at the end of a page what
// cannot be divided there: a row that is marked to stay whole, and one line that is as tall as the space it stands for.
internal sealed partial class RtfWriter
{
    /// <summary>The columns of a table, those included that only its cells ask for, and their widths.</summary>
    private static (List<TableColumn> Columns, double[] Widths) Widths(Table t, int columnCount, double width)
    {
        var columns = new List<TableColumn>(t.ColumnList);
        while (columns.Count < columnCount) columns.Add(new TableColumn());
        var widths = new double[columnCount];
        double fixedTotal = columns.Sum(c => c.Width ?? 0), weightTotal = columns.Where(c => c.Width is null).Sum(c => Math.Max(0.0001, c.Weight));
        double remaining = Math.Max(0, width - fixedTotal);
        for (int i = 0; i < columnCount; i++)
        {
            widths[i] = columns[i].Width ?? remaining * Math.Max(0.0001, columns[i].Weight) / weightTotal;
            // Where the columns with a width leave nothing for one without, the PDF shows its text all the same, a letter to a
            // line, and warns of it. A word processor does not show a cell without a width, so there it gets the room for a letter.
            if (columns[i].Width is null && fixedTotal > 0 && width > 0 && widths[i] - 2 * t.CellPadding < 1) widths[i] = 2 * t.CellPadding + RoomForALetter;
        }
        double total = widths.Sum();
        if (total > width && total > 0) for (int i = 0; i < columnCount; i++) widths[i] *= width / total;
        return (columns, widths);
    }

    /// <summary>The height that a row may have and still be marked to stay whole: a page has less room where it has a header, a footer or footnotes.</summary>
    private double MostOfAWholeRow => _textHeight * 0.75;

    /// <summary>
    /// About how tall blocks become over a width, rather more than less, as the word processor breaks the lines with its own fonts. It counts no further than
    /// <paramref name="most"/>.
    /// </summary>
    private double HeightOf(IReadOnlyList<Block> blocks, ResolvedStyle style, double width, double most)
    {
        double height = 0;
        width = Math.Max(1, width);
        for (int i = 0; i < blocks.Count && height <= most; i++)
            height += blocks[i] switch
            {
                Paragraph p => HeightOf(p, style, width),
                Spacer s => s.Height > _textHeight ? 1 : s.Height,
                HorizontalLine r => r.SpaceBefore + r.Pen.Width + r.SpaceAfter,
                ImageBlock im => im.SizeIn(width).Height + im.SpaceBefore + im.SpaceAfter,
                QrCodeBlock qr => qr.SizeIn(width) + qr.SpaceBefore + qr.SpaceAfter,
                DataMatrixBlock dm => dm.SizeIn(width).Height + dm.SpaceBefore + dm.SpaceAfter,
                BarcodeBlock bar => bar.SizeIn(width).Height + bar.SpaceBefore + bar.SpaceAfter,
                Chart chart => HeightOf(new Paragraph(chart.DescriptionIn(chart.AreaIn(width, style, _doc.Language))), style, width),
                KeptBlocks kept => HeightOf(kept.Content.BlockList, style, width, most - height),
                TextFrame frame => HeightOf(frame.Content.BlockList, frame.TextStyle.ApplyTo(style), frame.Width ?? width, most - height),
                SideBySide side => HeightOf(side.AsTable(), style, width, most - height),
                Table table => HeightOf(table, style, width, most - height),
                _ => 40, // a form field
            };
        return height;
    }

    private double HeightOf(Table t, ResolvedStyle style, double width, double most)
    {
        int columnCount = t.ColumnCount();
        if (columnCount == 0) return 0;
        var (_, widths) = Widths(t, columnCount, width);
        style = t.TextStyle.ApplyTo(style);
        double height = t.SpaceBefore + t.SpaceAfter;
        for (int r = 0; r < t.RowList.Count && height <= most; r++)
        {
            var row = t.RowList[r];
            double tallest = 0;
            int col = 0;
            foreach (var cell in row.CellList)
            {
                double across = 0;
                for (int k = 0; k < cell.ColumnSpan && col < columnCount; k++) across += widths[col++];
                tallest = Math.Max(tallest, HeightOf(cell, t, row.TextStyle.ApplyTo(style), across, most - height));
            }
            height += row.ExactHeight ?? Math.Max(row.MinHeight, tallest);
        }
        return height;
    }

    private double HeightOf(TableCell cell, Table t, ResolvedStyle style, double width, double most)
    {
        double padding = t.CellPadding + cell.OwnPadding;
        return 2 * padding + HeightOf(cell.BlockList, cell.TextStyle.ApplyTo(style), width - 2 * LayoutEngine.SidePadding(padding, width), most);
    }

    private double HeightOf(Paragraph p, ResolvedStyle inherited, double width)
    {
        var format = _doc.Styles.FormatOf(p, inherited, null);
        double size = format.Text.Size, across = 0, notes = 0;
        int lines = 1;
        foreach (var inline in p.Inlines)
        {
            double its = inline.Style?.FontSize ?? format.Text.Size;
            size = Math.Max(size, its);
            if (inline.Kind == InlineKind.LineBreak) lines++;
            else if (inline.Target is Footnote note && _notes.TryGetValue(note, out var text)) notes += HeightOf(text, inherited, _rightEdge);
            // A letter is about half as wide as it is tall, one of Chinese or Japanese as wide as that.
            else foreach (char c in inline.Text) if (c is '\n' or '\r') lines++; else across += c < '\u1100' ? 0.55 * its : its;
        }
        double room = Math.Max(size, width - format.LeftIndent - format.RightIndent);
        return format.SpaceBefore + format.SpaceAfter + notes + (lines + Math.Floor(across / room)) * (format.LineHeight is > 0 and var given ? given : 1.2 * size * format.LineSpacing);
    }

    /// <summary>The tallest line that blank space in a cell is written as. A page ends between two such lines.</summary>
    private const double TallestGapInACell = 72;

    /// <summary>
    /// Writes blank space in a cell as several lines where it is tall, but for the last of them, and gives the height that is left for that: a word processor
    /// that ends the page in one line cuts off what follows it in the cell.
    /// </summary>
    private double DivideGap(RtfText sb, double height, int depth, bool kept = false)
    {
        if (depth == 0 || height <= TallestGapInACell || GapLine(height) == 20) return height;
        int lines = (int)Math.Ceiling(height / (TallestGapInACell / 2));
        for (int i = 1; i < lines; i++) sb.Append("\\pard").Append(Place(depth)).Append(kept ? "\\keepn" : "").Append("\\sb0\\sa0\\sl-").Append(ExactLine(height / lines)).Append("\\slmult0\\fs2 \\par\n");
        return height / lines;
    }
}

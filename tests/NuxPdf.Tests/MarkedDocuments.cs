using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// Random documents whose every line of text is a marker such as "m12_003" (paragraph 12, line 3), so that a test
/// can tell from the text of the pages whether each line is there exactly once. Pages of every size from a sliver to
/// A4; tables nested two deep, with header rows, exact and least heights, and cells that span rows and columns.
/// Made from a review of NUXPDF-70 and NUXPDF-95, whose missing text they find.
/// </summary>
internal sealed class MarkedDocument
{
    private readonly Random _r;
    private readonly PdfImage _image;
    private readonly bool _overfull;
    private int _nextId;

    /// <summary>For each paragraph: its number of lines.</summary>
    public Dictionary<int, int> Lines { get; } = new();
    /// <summary>For each paragraph: where it is, such as "table 1 row 3 (exact 40) cell 2 (rows 2)", for a message.</summary>
    public Dictionary<int, string> Where { get; } = new();
    private string _where = "";
    private int _tables;
    /// <summary>The paragraphs in a row of an exact height: they may be cut off at its edge.</summary>
    public HashSet<int> MayBeClipped { get; } = new();
    /// <summary>The cells that the document has, header rows included, in tables of every depth.</summary>
    public int Cells { get; private set; }
    /// <summary>Whether a row has a cell with content for which no column is left, which the layout refuses.</summary>
    public bool HasCellWithoutAColumn { get; private set; }
    public double Margin { get; private set; }
    /// <summary>The height of a line of text of the document's size, about.</summary>
    public double LineHeight => _fontSize * 1.2;
    public Document Document { get; }
    public string Description { get; private set; } = "";

    public static string Marker(int id, int line) => $"m{id}_{line:000}";

    /// <param name="overfull">Now and then a row is given a cell with content too many under a span from above.</param>
    public MarkedDocument(int seed, PdfImage image, bool overfull = false)
    {
        _r = new Random(seed);
        _image = image;
        _overfull = overfull;
        Document = Create(wide: seed % 2 == 1);
    }

    private double _pageHeight, _fontSize;
    private bool _spans;

    private int PageLines => Math.Max(1, (int)((_pageHeight - 2 * Margin) / (_fontSize * 1.2)));

    private int LineCount(bool inCell)
    {
        int k = _r.Next(100);
        if (inCell) return k < 55 ? 1 + _r.Next(3) : k < 80 ? 4 + _r.Next(12) : k < 93 ? 10 + _r.Next(PageLines) : Math.Min(200, PageLines + _r.Next(2 * PageLines + 1));
        return k < 45 ? 1 + _r.Next(3) : k < 75 ? 4 + _r.Next(17) : k < 93 ? 21 + _r.Next(60) : 81 + _r.Next(120);
    }

    private void Paragraph(BlockContainer c, bool inCell, bool clipped, int? lines = null, bool? kept = null)
    {
        int id = _nextId++;
        int n = clipped ? 1 : lines ?? LineCount(inCell);
        Lines[id] = n;
        Where[id] = _where.Length == 0 ? "the text" : _where.Trim();
        if (clipped) MayBeClipped.Add(id);
        var p = c.AddParagraph(string.Join("\n", Enumerable.Range(1, n).Select(i => Marker(id, i))));
        p.KeepWithNext = kept ?? _r.Next(3) == 0;
        p.WidowControl = _r.Next(3) != 0;
        if (_r.Next(5) == 0) p.Borders = Borders.All(new PdfPen(PdfColor.Black, 0.5 + _r.Next(3)));
        if (_r.Next(3) == 0) p.SpaceBefore = _r.Next(30);
        if (_r.Next(3) == 0) p.SpaceAfter = _r.Next(30);
        if (!inCell && _r.Next(15) == 0) p.PageBreakBefore = true;
    }

    // A column is at least this wide, so that a marker is never broken between lines and is found whole.
    private const double LeastColumn = 75;

    private void Table(BlockContainer c, int depth, bool wide, double width)
    {
        var t = c.AddTable();
        int table = ++_tables;
        t.AllowRowsToSplit = _r.Next(2) != 0;
        int columns = Math.Clamp(Math.Min(depth == 0 ? 1 + _r.Next(3) : depth == 1 ? 1 + _r.Next(2) : 1, (int)(width / LeastColumn)), 1, 3);
        double cellWidth = width / columns - 2 * t.CellPadding - 8;
        for (int k = 0; k < columns; k++) t.AddColumn();
        int headers = _r.Next(wide ? 6 : 3) == 0 ? 0 : 1 + _r.Next(3);
        for (int h = 0; h < headers; h++) t.AddHeaderRow(Enumerable.Range(0, columns).Select(k => "HROW").ToArray());
        Cells += headers * columns;
        int rows = depth == 0 ? 1 + _r.Next(_r.Next(4) == 0 ? 40 : 8) : 1 + _r.Next(4);
        // For each column: the rows beneath this one that a cell spanning rows still covers.
        var covered = new int[columns];
        bool spans = _spans && depth < 2;
        for (int i = 0; i < rows; i++)
        {
            var row = t.AddRow();
            bool exact = _r.Next(12) == 0;
            if (exact) row.Height = 15 + _r.Next(_r.Next(5) == 0 ? (int)(_pageHeight * 1.3) : 60);
            else if (_r.Next(wide ? 4 : 8) == 0) row.MinHeight = _r.Next(_r.Next(wide ? 2 : 4) == 0 ? (int)(_pageHeight * 1.5) : 80);
            var coveredNow = (int[])covered.Clone();
            for (int k = 0; k < columns; k++) if (covered[k] > 0) covered[k]--;
            int col = 0;
            bool anyCovered = coveredNow.Any(n => n > 0);
            while (true)
            {
                while (col < columns && coveredNow[col] > 0) col++;
                if (col >= columns) break;
                int free = 1;
                while (col + free < columns && coveredNow[col + free] == 0) free++;
                int columnSpan = spans && free > 1 && _r.Next(4) == 0 ? 2 + _r.Next(free - 1) : 1;
                int rowSpan = spans && i + 1 < rows && _r.Next(5) == 0 ? 2 + _r.Next(Math.Min(3, rows - i - 1)) : 1;
                var cell = row.AddCell("", columnSpan, rowSpan);
                Cells++;
                if (rowSpan > 1) for (int k = col; k < col + columnSpan; k++) covered[k] = rowSpan - 1;
                col += columnSpan;
                string outer = _where;
                _where += $" table {table} row {i + 1}{(exact ? $" (exact {row.Height:0})" : row.MinHeight > 0 ? $" (least {row.MinHeight:0})" : "")}" +
                    $" cell {row.Cells.Count}{(rowSpan > 1 ? $" (rows {rowSpan})" : "")}{(!t.AllowRowsToSplit ? "" : " divisible")} /";
                Content(cell, depth, exact, wide, cellWidth);
                _where = outer;
            }
            // A cell too many where a span from above covers a column: the mistake that dropped text before.
            if (_overfull && anyCovered && _r.Next(3) == 0)
            {
                HasCellWithoutAColumn = true;
                Paragraph(row.AddCell(), inCell: true, clipped: false, lines: 1);
            }
        }
    }

    private void Content(TableCell cell, int depth, bool exact, bool wide, double width)
    {
        int blocks = _r.Next(10) == 0 ? 0 : 1 + (_r.Next(3) == 0 ? _r.Next(3) : 0);
        for (int b = 0; b < blocks; b++)
        {
            int kind = _r.Next(wide ? 16 : 12);
            if (!exact && kind is 12 or 13) { cell.AddSpacer(_r.Next(2) == 0 ? _r.Next(30) : _r.Next((int)_pageHeight)); continue; }
            if (kind >= 14) kind = 10;
            if (exact || kind < 8) Paragraph(cell, true, exact);
            else if (kind == 8) Paragraph(cell, true, false, 1 + _r.Next(2), true);
            else if (kind == 9) cell.AddImage(_image, _r.Next(6) == 0 ? 100 + _r.Next(400) : 10 + _r.Next(40));
            else if (depth < 2) Table(cell, depth + 1, wide, width);
            else Paragraph(cell, true, false);
        }
    }

    private Document Create(bool wide)
    {
        int kind = wide ? (_r.Next(10) < 6 ? 6 : _r.Next(6)) : _r.Next(10);
        bool tiny = kind >= 6;
        double pageWidth;
        if (kind < 3) (pageWidth, _pageHeight) = (612, 792);
        else if (kind < 6) (pageWidth, _pageHeight) = (595.28, 841.89);
        else (pageWidth, _pageHeight) = (300 + _r.Next(200), 20 + _r.Next(181));
        Margin = tiny ? 2 + _r.Next(15) : 36 + _r.Next(40);
        _fontSize = tiny ? 6 + _r.Next(4) : 8 + _r.Next(4);
        _spans = _overfull || _r.Next(4) == 0;
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = _fontSize, Tagged = _r.Next(2) == 0 };
        Description = $"{pageWidth:0}x{_pageHeight:0}, margins {Margin}, font {_fontSize}{(doc.Tagged ? ", tagged" : "")}{(_spans ? ", spans" : "")}";
        for (int s = 1 + (_r.Next(4) == 0 ? 1 : 0); s > 0; s--)
        {
            var section = doc.AddSection();
            section.PageSetup = new PageSetup
            {
                Size = new PageSize(pageWidth, _pageHeight), Margins = new Margins(Margin),
                HeaderDistance = tiny ? _r.Next(6) : 20 + _r.Next(30), FooterDistance = tiny ? _r.Next(6) : 20 + _r.Next(30),
            };
            int headerLines = _r.Next(2) == 0 ? 0 : 1 + _r.Next(tiny ? 2 : 6);
            if (headerLines > 0) section.Header.AddParagraph(string.Join("\n", Enumerable.Repeat("HDR", headerLines)));
            if (_r.Next(3) != 0) section.Footer.AddParagraph().AddText("PG").AddPageNumber().AddText("OF").AddPageCount().AddText("END");
            int footerLines = _r.Next(3) == 0 ? 1 + _r.Next(tiny ? 2 : 6) : 0;
            if (footerLines > 0) section.Footer.AddParagraph(string.Join("\n", Enumerable.Repeat("FTR", footerLines)));
            for (int b = 2 + _r.Next(14); b > 0; b--)
            {
                int k = _r.Next(20);
                if (k < 10) Paragraph(section, false, false);
                else if (k < 12) { int id = _nextId++; Lines[id] = 1; Where[id] = "a heading"; section.AddHeading(Marker(id, 1), 1 + _r.Next(3)); }
                else if (k < 13) Paragraph(section, false, false, 1 + _r.Next(2), true);
                else if (k < 14) section.AddSpacer(wide && _r.Next(2) == 0 ? _r.Next((int)_pageHeight) : _r.Next(40));
                else if (k < 15) section.AddImage(_image, 20 + _r.Next(100));
                else Table(section, 0, wide, pageWidth - 2 * Margin);
            }
        }
        return doc;
    }
}

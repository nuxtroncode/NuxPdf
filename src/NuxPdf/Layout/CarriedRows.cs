namespace NuxPdf.Layout;

/// <summary>
/// What a table with a carried forward or a brought forward row repeats on each page it goes on to: its header rows, which are the
/// list, and those two. They are laid out for each page, with its values. How much room they take is known before the
/// first page is filled, as it is of header rows. It belongs to one layout of the table, and holds how far that has come.
/// </summary>
internal sealed class CarriedRows : List<Fragment>
{
    /// <summary>What stands in <see cref="RowFragment.RowNumber"/> for the two rows, which are none of the rows of the table.</summary>
    public const int Forward = 0, Brought = -1;

    public readonly Table Table;
    /// <summary>The heights of the two rows with the widest values; 0 for one the table does not have.</summary>
    public readonly double ForwardHeight, BroughtHeight;
    private readonly Func<TableRow, int, IReadOnlyList<string>?, RowFragment> _layOut;
    private readonly double _room;          // that of an empty page
    private double _headers;                // the height of the header rows
    private double[] _after = [];           // the height of the rows after each row, by the number of the row
    private List<RowFragment> _rows = [];

    /// <summary>The values of the last row with values that has started.</summary>
    private IReadOnlyList<string>? _values;
    /// <summary>The page that the last piece of the table was placed on, and where that piece ends there.</summary>
    public Document.PageRecord? Page;
    public double End;

    public CarriedRows(Table table, PdfFont font, double room, Func<TableRow, int, IReadOnlyList<string>?, RowFragment> layOut)
    {
        (Table, _room, _layOut) = (table, room, layOut);
        foreach (var values in Widest(table, font))
        {
            ForwardHeight = Math.Max(ForwardHeight, LayOut(table.CarriedForwardRow, Forward, values)?.Height ?? 0);
            BroughtHeight = Math.Max(BroughtHeight, LayOut(table.BroughtForwardRow, Brought, values)?.Height ?? 0);
        }
    }

    private RowFragment? LayOut(TableRow? row, int number, IReadOnlyList<string>? values) => row is null ? null : _layOut(row, number, values);

    /// <summary>The two rows with the values the table has come to.</summary>
    public (RowFragment? Forward, RowFragment? Brought) Now() => (LayOut(Table.CarriedForwardRow, Forward, _values), LayOut(Table.BroughtForwardRow, Brought, _values));

    /// <summary>
    /// The values that the two rows can be tallest with: none, and the widest of those that differ in their digits alone, as amounts
    /// do. Where a line is broken depends on the other characters, so every way these are arranged is one to look at.
    /// </summary>
    private static IEnumerable<IReadOnlyList<string>?> Widest(Table table, PdfFont font)
    {
        var alike = new Dictionary<string, (string[] Values, double[] Widths)>();
        foreach (var row in table.RowList)
        {
            if (row.CarriedList is not { Count: > 0 } values) continue;
            string shape = string.Join('\0', values.Select(value => string.Create(value?.Length ?? 0, value, static (to, from) =>
            {
                for (int i = 0; i < to.Length; i++) to[i] = char.IsDigit(from![i]) ? '0' : from[i];
            })));
            if (!alike.TryGetValue(shape, out var widest)) alike[shape] = widest = (new string[values.Count], Enumerable.Repeat(-1.0, values.Count).ToArray());
            for (int i = 0; i < values.Count; i++)
                if (font.MeasureWidth(values[i] ?? "") is var width && width > widest.Widths[i]) (widest.Values[i], widest.Widths[i]) = (values[i] ?? "", width);
        }
        return alike.Values.Select(one => (IReadOnlyList<string>?)one.Values).Prepend(null);
    }

    /// <summary>Takes the rows of the table when their heights are known. The first of them are header rows, repeated or not.</summary>
    public void Take(List<RowFragment> rows, int headerRows)
    {
        _rows = rows;
        _after = new double[rows.Count + 1];
        for (int r = rows.Count - 1; r > 0; r--) _after[r] = _after[r + 1] + rows[r].Height;
        _headers = this.Sum(row => row.Height);
        for (int r = headerRows - 1; r >= 0 && _values is null; r--) _values = ValuesOf(rows[r]);
    }

    private static System.Collections.ObjectModel.Collection<string>? ValuesOf(RowFragment row) => row.Source!.CarriedList is { Count: > 0 } values ? values : null;

    // ---- the room -------------------------------------------------------------------------

    public static CarriedRows? Of(Fragment? f) => f?.RepeatOnNewPage as CarriedRows;

    private double After(Fragment f) => _after[f is SpanGroupFragment group ? group.Row(group.Count - 1).RowNumber : ((RowFragment)f).RowNumber];

    /// <summary>The height of all that is left of the table, from this row or this part of one on.</summary>
    public double Rest(Fragment f) => f.Height + After(f);

    /// <summary>
    /// The room that has to be left beneath a row that ends on its page: that of the carried forward row, or of the rows after it,
    /// where the table ends with less. 0 for a row of another table.
    /// </summary>
    public static double Beneath(Fragment f) => Of(f) is { } rows ? Math.Min(rows.After(f), rows.ForwardHeight) : 0;

    /// <summary>
    /// The room a row needs to start on a page, where it needs that height for itself: with the carried forward row beneath it, or with all that is
    /// left of the table. A row that fits on no page with the two rows starts without them.
    /// </summary>
    public double Start(Fragment f, double height)
    {
        double with = Math.Min(Rest(f), height + ForwardHeight);
        return _headers + BroughtHeight + with <= _room + 0.01 ? with : height;
    }

    /// <summary>Whether that room is the one for all that is left of the table.</summary>
    public bool NeedsRest(Fragment f) => f.MinimumHeight is var height && Rest(f) <= height + ForwardHeight && _headers + BroughtHeight + Rest(f) <= _room + 0.01;

    // ---- the values -----------------------------------------------------------------------

    /// <summary>Notes that a piece of the table was placed on a page and ends there.</summary>
    public void Placed(Fragment piece, Document.PageRecord page, double end)
    {
        (Page, End) = (page, end);
        if (piece is RowFragment one) Look(one);
        else for (int i = ((SpanGroupFragment)piece).Count - 1; i >= 0 && !Look(((SpanGroupFragment)piece).Row(i)); i--) { }

        // A part of joined rows can end with a row that shows nothing yet but what is left of a cell from above: that row has not started.
        bool Look(RowFragment row)
        {
            if (ValuesOf(row) is not { } values) return false;
            var whole = _rows[row.RowNumber - 1];
            if (!row.Cells.Exists(cell => Shows(cell) && whole.Cells.Exists(own => own.X == cell.X)) && whole.Cells.Exists(Shows)) return false;
            _values = values;
            return true;
        }

        static bool Shows(RowFragment.CellBox cell)
        {
            for (int i = 0; i < cell.Content.Count; i++) if (cell.Content[i] is not GapFragment) return true;
            return false;
        }
    }
}

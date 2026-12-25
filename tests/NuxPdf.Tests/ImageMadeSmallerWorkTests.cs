using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// How often the pieces of a divided table are asked whether they are an image made smaller to fit its page. Each page
/// asks what is placed on it and what is left. It is counted and not timed, so a busy machine changes nothing.
/// </summary>
public static class ImageMadeSmallerWorkTests
{
    private sealed class Asked { public int Times; }

    private sealed class Piece(Asked asked, bool smaller) : Fragment
    {
        public readonly bool Smaller = smaller;
        public override bool MadeSmaller { get { asked.Times++; return Smaller; } }
        public override void Draw(PdfGraphics g, double x, double y, RenderContext? rc) { }
    }

    private const int Count = 3000, OnAPage = 20;

    private static RowFragment.CellBox Cell(IEnumerable<Fragment> content, int rowSpan = 1)
    {
        var cell = new RowFragment.CellBox { Content = content.ToList(), RowSpan = rowSpan };
        cell.ContentHeight = RowFragment.ContentHeightOf(cell.Content);
        return cell;
    }

    private static RowFragment Row(params RowFragment.CellBox[] cells)
    {
        var row = new RowFragment { Cells = cells.ToList() };
        row.Finish(0);
        return row;
    }

    /// <summary>What is made smaller among the pieces of a fragment, looked for without asking.</summary>
    private static bool Holds(Fragment f) => f switch
    {
        Piece piece => piece.Smaller,
        SpanGroupFragment group => group.Rows.Any(Holds),
        RowFragment row => row.Cells.Any(c => c.Content.Any(Holds)),
        _ => false,
    };

    // Divides as the page breaker does, asking each part and what is left, and checks every answer.
    private static void DividedOverPages(Fragment whole, Asked asked, string what)
    {
        int pages = 0;
        for (Fragment? left = whole; left != null; pages++)
        {
            Equal(Holds(left), left.MadeSmaller, $"{what}: what is left before page {pages + 1}");
            var parts = left.Split(OnAPage * 10);
            if (parts is { } made) Equal(Holds(made.Head), made.Head.MadeSmaller, $"{what}: the part on page {pages + 1}");
            left = parts?.Tail;
        }
        True(pages >= Count / OnAPage, $"{what}: divided over {pages} pages");
        True(asked.Times <= 12 * Count, $"{what}: {Count} pieces over {pages} pages were asked {asked.Times} times");
    }

    // No image, one at the start, in the middle or at the end, and several.
    public static TheoryData<int[]> Images => new() { new int[0], new[] { 0 }, new[] { Count / 2 }, new[] { Count - 1 }, new[] { 3, 1000, 1001, 2500 } };

    private static IEnumerable<Piece> Pieces(Asked asked, int[] images) =>
        Enumerable.Range(0, Count).Select(i => new Piece(asked, images.Contains(i)) { Height = 10 });

    [Theory, MemberData(nameof(Images))]
    public static void JoinedRowsAreLookedThroughOnceAndNotForEachPage(int[] images)
    {
        var asked = new Asked();
        var rows = Pieces(asked, images).Select((piece, i) =>
            i == 0 ? Row(Cell([new Piece(asked, false) { Height = 10 }], Count), Cell([piece])) : Row(Cell([piece]))).ToList();
        DividedOverPages(new SpanGroupFragment(rows), asked, "joined rows");
    }

    [Theory, MemberData(nameof(Images))]
    public static void ALongCellThatSpansRowsIsLookedThroughOnce(int[] images)
    {
        var asked = new Asked();
        var first = Row(Cell(Pieces(asked, images), 2), Cell([new Piece(asked, false) { Height = 10 }]));
        var second = Row(Cell([new Piece(asked, false) { Height = 10 }]));
        first.Height = 10;
        second.Height = 10 * Count - 10;
        DividedOverPages(new SpanGroupFragment([first, second]), asked, "a cell that spans two rows");
    }

    [Theory, MemberData(nameof(Images))]
    public static void ALongCellBesideManyRowsIsLookedThroughOnce(int[] images)
    {
        // Every cut falls between two rows, never inside one: a page holds twenty rows exactly.
        var asked = new Asked();
        var rows = Enumerable.Range(0, Count).Select(i => Row(Cell([new Piece(asked, false) { Height = 10 }]))).ToList();
        rows[0].Cells.Insert(0, Cell(Pieces(asked, images), Count));
        DividedOverPages(new SpanGroupFragment(rows), asked, "a long cell beside many rows");
    }

    [Theory, MemberData(nameof(Images))]
    public static void ALongCellOfOneRowIsLookedThroughOnce(int[] images)
    {
        var asked = new Asked();
        DividedOverPages(Row(Cell(Pieces(asked, images)), Cell([new Piece(asked, false) { Height = 10 }])), asked, "one row");
    }

    [Theory, MemberData(nameof(Images))]
    public static void ATableInACellOfATableIsLookedThroughOnce(int[] images)
    {
        var asked = new Asked();
        var pieces = Pieces(asked, images).ToList();
        // A long row in the middle of the rows of the inner table, two tables deep.
        Fragment Inner(int from, int count) => Row(Cell(pieces.GetRange(from, count)));
        var rows = Enumerable.Range(0, 500).Select(i => Inner(i, 1)).Append(Inner(500, 2000)).Concat(Enumerable.Range(2500, 500).Select(i => Inner(i, 1)));
        DividedOverPages(Row(Cell([Row(Cell(rows))])), asked, "a table in a cell");
    }

    [Fact]
    public static void OfJoinedRowsOneWithoutAnExactHeightCountsWhereverItIs()
    {
        // The image is in a row with an exact height. The rows count as made smaller as long as one is left that has none.
        var asked = new Asked();
        var rows = Pieces(asked, [90]).Take(100).Select(piece => Row(Cell([piece]))).ToList();
        rows[0].Cells.Insert(0, Cell([new Piece(asked, false) { Height = 10 }], 100));
        for (int i = 0; i < rows.Count; i++) if (i != 50) rows[i].ExactHeight = 10;
        Fragment left = new SpanGroupFragment(rows);
        var answers = new List<bool>();
        while (true)
        {
            answers.Add(left.MadeSmaller);
            if (left.Split(200)?.Tail is not { } tail) break;
            left = tail;
        }
        // From rows 0, 20 and 40 on there is a row without an exact height, from 60 and 80 on there is none.
        Assert.Equal([true, true, true, false, false], answers);
    }

    [Fact]
    public static void WhatIsLeftOfJoinedRowsInACellAnswersForItself()
    {
        // Both joined rows in the cell have an exact height, so the image in them does not count. What is left of them
        // starts with a row that has none, and there it counts: it fills page 2, and the frame comes on page 3.
        var doc = new Document();
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(300, 260), Margins = new Margins(0), HeaderDistance = 0, FooterDistance = 0 };
        Table Plain(BlockContainer place, int columns)
        {
            var table = place.AddTable();
            table.CellPadding = 0;
            table.SpaceAfter = 0;
            for (int i = 0; i < columns; i++) table.AddColumn();
            return table;
        }
        Plain(section, 1).AddRow("").Height = 150;
        var outer = Plain(section, 1);
        outer.AllowRowsToSplit = true;
        var inner = Plain(outer.AddRow()[0], 2);
        var first = inner.AddRow();
        first.Height = 100;
        var joined = first.AddCell("", 1, 2);
        joined.AddParagraph("above the picture");
        joined.AddImage(PdfImage.FromBytes(HostileFiles.PngOfZeros(10, 400, colorType: 0, bitDepth: 8)));
        first.AddCell("b");
        var second = inner.AddRow();
        second.Height = 200;
        second.AddCell("c");
        section.AddTextFrame(150, 10, 120).AddParagraph("in a frame");

        Equal(3, RoundTrip(doc.Render()).Pages.Count, "pages");
    }
}

using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// A count that a developer passes is never a loop bound or the size of an array as it is (NUXPDF-92): a span below 1,
/// or of more columns than a table has, is refused where it is given, and what a table costs does not grow with the
/// number of a span.
/// </summary>
public static class TableSpanTests
{
    [Fact]
    public static void ASpanBelowOneOrOfMoreColumnsThanATableHasIsRefusedWhereItIsGiven()
    {
        var row = new Table().AddRow();
        foreach (int span in new[] { 0, -1, int.MinValue, 1001, 1_000_000, int.MaxValue })
            Equal("columnSpan", Assert.Throws<ArgumentOutOfRangeException>(() => row.AddCell("a", span)).ParamName, $"a column span of {span}:");
        foreach (int span in new[] { 0, -1, int.MinValue })
            Equal("rowSpan", Assert.Throws<ArgumentOutOfRangeException>(() => row.AddCell("a", 1, span)).ParamName, $"a row span of {span}:");
        Equal(0, row.Cells.Count, "cells of a row whose cells were refused:");

        var cell = row.AddCell("a", 1000, int.MaxValue);
        Equal((1000, int.MaxValue), (cell.ColumnSpan, cell.RowSpan));
        Assert.Throws<ArgumentOutOfRangeException>(() => cell.ColumnSpan = 1001);
        Assert.Throws<ArgumentOutOfRangeException>(() => cell.ColumnSpan = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => cell.RowSpan = 0);
        Equal((1000, int.MaxValue), (cell.ColumnSpan, cell.RowSpan), "the spans after the refusals:");

        // The indexer of a row adds cells up to the index: up to the 1,000 a table can have.
        var other = new Table().AddRow();
        Assert.Throws<ArgumentOutOfRangeException>(() => other[1000]);
        Assert.Throws<ArgumentOutOfRangeException>(() => other[int.MaxValue]);
        Assert.Throws<ArgumentOutOfRangeException>(() => other[-1]);
        Equal(0, other.Cells.Count, "cells of a row asked for a cell beyond the last it can have:");
        Assert.NotNull(other[999]);
        Equal(1000, other.Cells.Count);

        Assert.Throws<ArgumentOutOfRangeException>(() => new Table().HeaderRowCount = -1);
    }

    private static Document WithTable(out Table table)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        table = doc.AddSection().AddTable();
        for (int i = 0; i < 3; i++) table.AddColumn();
        return doc;
    }

    [Fact]
    public static void ATableOfMoreThanAThousandColumnsIsRefusedWhenItIsLaidOut()
    {
        // Cells that cover more columns together than a table has: two of int.MaxValue columns overflowed the sum.
        var doc = WithTable(out var table);
        table.AddRow("x");
        var row = table.AddRow();
        row.AddCell("a", 1000);
        row.AddCell("b", 1);
        var e = Assert.Throws<InvalidOperationException>(() => doc.Render());
        True(e.Message.Contains("row 2") && e.Message.Contains("1,001") && e.Message.Contains("1,000"), "the message says which row and how many: " + e.Message);
        Assert.Throws<InvalidOperationException>(() => doc.ToRtf());

        doc = WithTable(out table);
        for (int i = 0; i < 998; i++) table.AddColumn();
        table.AddRow("a");
        Assert.Throws<InvalidOperationException>(() => doc.Render());
    }

    [Fact]
    public static void WhatATableCostsDoesNotGrowWithTheNumberOfASpan()
    {
        // A column span of 1,000,000 allocated 1.7 GB, and one of int.MaxValue ran out of memory. A row span is
        // counted to the last row there is.
        foreach (var (columns, rows) in new[] { (1000, 1), (1, int.MaxValue), (2, 1_000_000) })
        {
            var doc = WithTable(out var table);
            table.AddRow().AddCell("a", columns, rows);
            // Beside the cell, or beneath it where it covers one row.
            table.AddRow("b");
            long before = GC.GetAllocatedBytesForCurrentThread();
            var page = PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()))[0];
            string rtf = doc.ToRtf();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            True(allocated < 16L << 20, $"a cell of {columns} columns and {rows} rows was laid out with {allocated:N0} bytes");
            Equal("a b", page.AllText);
            True(rtf.Contains(@"\clvmgf") == rows > 1, "in RTF a cell that spans rows starts a merge: " + rtf);
        }
    }
}

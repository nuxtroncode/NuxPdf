using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>Rows that fill a page: with a picture that was made smaller to do so, and rows joined by a cell with a footnote (NUXPDF-234).</summary>
public static partial class PageBreakTests
{
    /// <summary>
    /// A picture that is as tall as the page has room, beside text. Beneath one or two header rows it is made smaller for them; beneath three it would
    /// lose more than a quarter, and the row stands on a page without them. The text stands beside the picture in each case.
    /// </summary>
    [Theory]
    [InlineData(0, 1, "T1+ | N1")]
    [InlineData(1, 1, "H1 T1+ | H1 N1")]
    [InlineData(2, 1, "H2 T1+ | H2 N1")]
    [InlineData(3, 1, "H3 | T1+ | H3 N1")]
    [InlineData(6, 1, "H6 | T1+ | H6 N1")]
    // Text longer than the picture goes on beneath the header rows on the next page.
    [InlineData(0, 20, "T15+ | T5 N1")]
    [InlineData(3, 20, "H3 | T15+ | H3 T5 N1")]
    public static void ThePictureOfARowThatFillsAPageStandsBesideItsText(int headers, int lines, string expected)
    {
        var doc = Doc(out var s, height: 240);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        for (int i = 1; i <= headers; i++) t.AddHeaderRow($"H{i:000}", "");
        var row = t.AddRow(Lines("T", lines));
        row.AddCell().AddImage(PdfImage.FromBytes(HostileFiles.PngOfZeros(60, 400, colorType: 0, bitDepth: 8)));
        t.AddRow("N001", "");
        var pages = Pages(doc);
        Equal(expected, string.Join(" | ", pages.Select(page => Where([page], "H", "T", "N") + (page.Pictures.Count > 0 ? "+" : ""))));
        var picture = pages.SelectMany(page => page.Pictures).Single();
        True(picture.Area.Bottom <= 220.01, $"the picture ends at {picture.Area.Bottom}, beneath the margin at 220");
        Assert.Empty(doc.Warnings);
    }

    /// <summary>
    /// Beside such a picture stands a table whose header row is higher than the page has room for, or a line that is. It starts on the page of the picture,
    /// and no page has a part of the row with nothing in it.
    /// </summary>
    [Theory]
    [InlineData(true, "H1+ | D1 | N1")]
    [InlineData(false, "D1+ | N1")]
    public static void WhatDoesNotFitOnAPageStartsBesideThePictureOfItsRow(bool table, string expected)
    {
        var doc = Doc(out var s, height: 80);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        var row = t.AddRow();
        row.AddCell().AddImage(PdfImage.FromBytes(HostileFiles.PngOfZeros(60, 400, colorType: 0, bitDepth: 8)));
        var cell = row.AddCell();
        if (table)
        {
            var inner = cell.AddTable();
            inner.AddColumn();
            inner.AddHeaderRow("H001").Cells[0].TextStyle.FontSize = 26;
            inner.AddRow("D001");
        }
        else cell.AddParagraph("D001").TextStyle.FontSize = 26;
        t.AddRow("N001", "");
        Equal(expected, string.Join(" | ", Pages(doc).Select(page => Where([page], "H", "D", "N") + (page.Pictures.Count > 0 ? "+" : ""))));
    }

    /// <summary>A footnote in such a row has no room beside the picture. It stays on the page of its mark, and the picture goes to the next, as before.</summary>
    [Fact]
    public static void TheFootnoteOfARowWhosePictureFillsAPageIsOnThePageOfItsMark()
    {
        var doc = Doc(out var s, height: 240);
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        var row = t.AddRow();
        row.AddCell("T001").AddParagraph("M001").AddFootnote("n001");
        row.AddCell().AddImage(PdfImage.FromBytes(HostileFiles.PngOfZeros(60, 400, colorType: 0, bitDepth: 8)));
        var pages = Pages(doc);
        Equal("T1 M1 n1 | ", Where(pages, "T", "M", "n"));
        Equal(1, pages[1].Pictures.Count);
        Assert.Empty(doc.Warnings);
    }

    /// <summary>
    /// Rows joined by a cell fit on a page, and not with their footnote. They are divided, as a single row is, and the note is on the page of its mark.
    /// Where they fit with it they stay whole.
    /// </summary>
    [Theory]
    [InlineData(7, 0, "A1 S1 R7 n1 | N1")]
    [InlineData(9, 0, "A1 S1 R8 | R1 n1 N1")]
    [InlineData(8, 1, "A1 H1 S1 R7 | H1 R1 n1 N1")]
    [InlineData(7, 1, "A1 | H1 S1 R7 n1 | N1")]
    public static void JoinedRowsThatDoNotFitWithTheirFootnoteAreDivided(int rows, int headers, string expected)
    {
        var doc = Doc(out var s, height: 240);
        s.AddParagraph("A001");
        var t = s.AddTable();
        t.AddColumn();
        t.AddColumn();
        for (int i = 1; i <= headers; i++) t.AddHeaderRow($"H{i:000}", "");
        for (int i = 1; i <= rows; i++)
        {
            var row = t.AddRow();
            if (i == 1) row.AddCell("S001").RowSpan = rows;
            var text = row.AddCell().AddParagraph($"R{i:000}");
            if (i == rows) text.AddFootnote("n001");
        }
        s.AddParagraph("N001");
        Equal(expected, Where(Pages(doc), "A", "H", "S", "R", "n", "N"));
        Assert.Empty(doc.Warnings);
    }
}

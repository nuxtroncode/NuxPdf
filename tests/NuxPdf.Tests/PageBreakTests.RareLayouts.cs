using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>A heading at places where little is missing for what it stands above to fit with it on a page (NUXPDF-299).</summary>
public static partial class PageBreakTests
{
    /// <summary>
    /// A box, or a table cell, that fits on a page and not beneath its heading, or without the room for its footnote. It is divided beneath the heading,
    /// so that the heading is not alone on its page and the note stands on the page of its mark.
    /// </summary>
    [Theory]
    [InlineData(true, 46, true, "H1 T46 | L1 n1")]
    [InlineData(false, 46, true, "H1 T46 | L1 n1")]
    [InlineData(true, 47, true, "H1 T47 | L1 n1")]
    [InlineData(true, 48, true, "H1 T48 | L1 n1")]
    [InlineData(false, 48, true, "H1 T46 | T2 L1 n1")]
    [InlineData(true, 49, false, "H1 T47 | T2 L1")]
    [InlineData(false, 49, false, "H1 T47 | T2 L1")]
    // Where all of it fits beneath the heading nothing is divided.
    [InlineData(true, 40, true, "H1 T40 L1 n1")]
    public static void ABoxThatDoesNotFitBeneathItsHeadingIsDividedThere(bool box, int lines, bool note, string expected)
    {
        var doc = Doc(out var s);
        s.AddHeading("H1");
        BlockContainer cell;
        if (box) cell = s.AddSideBySide().AddBox();
        else
        {
            var t = s.AddTable();
            t.AddColumn();
            cell = t.AddRow().AddCell();
        }
        cell.AddParagraph(Lines("T", lines));
        var last = cell.AddParagraph("L001");
        if (note) last.AddFootnote("n001");
        Equal(expected, Where(Pages(doc), "H", "T", "L", "n"));
        Assert.Empty(doc.Warnings);
    }

    /// <summary>
    /// The note of the heading counts too: where the page has no room for the heading, the start of the box and that note, the box is not divided.
    /// It would only send the note to the next page.
    /// </summary>
    [Theory]
    [InlineData(120, 4, "H1 n1 | T4")]
    [InlineData(120, 6, "H1 n1 | T6")]
    public static void ABoxIsNotDividedBeneathItsHeadingWhereTheNoteOfTheHeadingLeavesNoRoom(double height, int lines, string expected)
    {
        var doc = Doc(out var s, height: height);
        s.AddHeading("H001").AddFootnote("n001");
        s.AddSideBySide().AddBox().AddParagraph(Lines("T", lines));
        Equal(expected, Where(Pages(doc), "H", "T", "n"));
        Assert.Empty(doc.Warnings);
    }

    /// <summary>
    /// Space and a heading that stay together beneath text, and more headings beneath them: where what follows has no room there, the first heading goes with the
    /// others to the next page, and the space stays with the text.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public static void AHeadingBeneathSpaceInAKeptGroupIsNotLeftAlone(int more)
    {
        int parted = 0;
        for (double space = 400; space <= 550; space += 5)
        {
            var doc = Doc(out var s);
            s.AddParagraph(Lines("A", 5));
            var group = s.AddKeepTogether();
            group.AddSpacer(space);
            group.AddHeading("H001");
            for (int i = 0; i < more; i++) s.AddHeading($"H{i + 2:000}");
            s.AddParagraph(Lines("B", 45));
            string where = Where(Pages(doc), "A", "H", "B");
            if (where.StartsWith($"A5 | H{more + 1} B")) parted++;
            else True(where.StartsWith($"A5 H{more + 1} B"), $"{space} points: {where}");
        }
        True(parted > 0, "headings that went to the page after the space");
    }

    /// <summary>
    /// Such a group whose heading fits on no page with what follows it, or that starts a page: it is not taken apart, as that would leave a page with nothing but the
    /// space, part two headings, or send a footnote to the page after its mark.
    /// </summary>
    [Theory]
    [InlineData(false, 1, 40, 46, "H1 | T46")]
    [InlineData(true, 2, 20, 45, "A3 | H2 T45")] // here it is
    [InlineData(true, 2, 20, 46, "A3 H2 | T46")]
    public static void AGroupOfSpaceAndHeadingsIsNotTakenApartForNothing(bool above, int headings, double space, int lines, string expected)
    {
        var doc = Doc(out var s);
        if (above) s.AddParagraph(Lines("A", 3));
        var group = s.AddKeepTogether();
        group.AddSpacer(space);
        for (int i = 1; i <= headings; i++) group.AddHeading($"H{i:000}", i);
        var t = s.AddTable();
        t.AddColumn();
        t.AddRow(Lines("T", lines));
        Equal(expected, Where(Pages(doc), "A", "H", "T"));
    }

    /// <summary>With a heading right above such a group its own heading stays too: otherwise the one above would be alone.</summary>
    [Fact]
    public static void AGroupOfSpaceAndAHeadingBeneathAHeadingIsNotTakenApart()
    {
        var doc = Doc(out var s);
        s.AddParagraph(Lines("A", 3));
        s.AddHeading("H001");
        var group = s.AddKeepTogether();
        group.AddSpacer(200);
        group.AddHeading("H002");
        var box = s.AddSideBySide().AddBox();
        box.AddImage(PdfImage.FromBytes(HostileFiles.PngOfZeros(40, 60, colorType: 0, bitDepth: 8)), 400);
        Equal("A3 H2", Where(Pages(doc), "A", "H").Split(" | ")[0]);
    }

    /// <summary>
    /// The first row of a table is kept with the next, nearly fills a page and holds a footnote. Beneath a heading it is divided, as a row that is not
    /// kept is. The heading is on the page where the row starts, wherever it stands on the page.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AKeptRowThatDoesNotFitBeneathItsHeadingIsDividedThere(bool keep)
    {
        int divided = 0;
        foreach (int above in new[] { 0, 20, 28, 34 })
            for (int lines = 28; lines <= 36; lines++)
            {
                var doc = Doc(out var s, height: 552, width: 595);
                if (above > 0) s.AddParagraph(Lines("A", above));
                s.AddHeading("H001");
                var t = s.AddTable();
                t.AddColumn();
                t.AddColumn();
                t.AddHeaderRow("R001", "R002");
                var row = t.AddRow(Lines("B", lines));
                row.KeepWithNext = keep;
                row.AddCell("C001").Blocks.OfType<Paragraph>().Single().AddFootnote("n001");
                t.AddRow("D001", Lines("D", 4));
                var pages = Pages(doc);
                string where = Where(pages, "A", "H", "R", "B", "C", "n", "D");
                string with = where.Split(" | ").Single(page => page.Contains('H'));
                True(with.Contains('B') && with.Contains('C') && (keep || with.Contains("n1")), $"{above} lines above, {lines} in the row: {where}");
                Equal(lines, pages.Sum(page => page.Texts.Count(text => text.Shown.StartsWith('B'))));
                if (where.Split(" | ").Count(page => page.Contains('B')) > 1) divided++;
            }
        True(divided > 0, "rows that were divided");
    }

    /// <summary>Two or three headings above boxes, a row or a group that fit on a page, and not with all of the headings: what is beneath is divided, and no heading is left alone.</summary>
    [Theory]
    [InlineData("boxes")]
    [InlineData("row")]
    [InlineData("group")]
    public static void TheFirstOfTwoHeadingsIsNotLeftAlone(string kind)
    {
        int divided = 0;
        for (int headings = 2; headings <= 3; headings++)
            for (int lines = 40; lines <= 50; lines++)
            {
                var doc = Doc(out var s);
                for (int i = 1; i <= headings; i++) s.AddHeading($"H{i:000}", i);
                if (kind == "boxes") { var boxes = s.AddSideBySide(); boxes.AddBox().AddParagraph(Lines("T", lines)); boxes.AddBox().AddParagraph("short"); }
                else if (kind == "row") s.AddTable().AddRow().AddCell().AddParagraph(Lines("T", lines));
                else { var group = s.AddKeepTogether(); group.AddParagraph(Lines("T", 20)); group.AddParagraph(Lines("T", lines - 20)); }
                var pages = Pages(doc);
                True(Where(pages, "H", "T").Split('|')[0].Contains('T'), $"{headings} headings above {lines} lines: {Where(pages, "H", "T")}");
                if (pages.Count > 1) divided++;
            }
        True(divided > 3, "some are divided");
    }
}

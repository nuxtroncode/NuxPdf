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

    /// <summary>Space and a heading that stay together, and more headings beneath them: the first heading goes with the others to the next page.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public static void AHeadingBeneathSpaceInAKeptGroupIsNotLeftAlone(int more)
    {
        int beneath = 0;
        for (double space = 520; space <= 640; space += 5)
        {
            var doc = Doc(out var s);
            var group = s.AddKeepTogether();
            group.AddSpacer(space);
            group.AddHeading("H001");
            for (int i = 0; i < more; i++) s.AddHeading($"H{i + 2:000}");
            s.AddParagraph(Lines("B", 4));
            var pages = Pages(doc);
            string where = Where(pages, "H", "B");
            True(where.Split(" | ").All(page => !page.Contains('H') || page.Contains($"H{more + 1} B")), $"{space} points: {where}");
            Equal(1, Regex.Count(where, "H"), $"pages with headings, {space} points:");
            if (pages.Count == 2 && pages[0].Texts.Count == 0) beneath++;
        }
        True(beneath > 0, "headings that went to the page after the space");
    }
}

using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Boxes side by side (NUXPDF-242) and PDF/UA (NUXPDF-252) together with marked, kept and shortened text (NUXPDF-238, 239, 240). A page of these documents
/// has room for 20 lines of 12 points. Every line is a label such as "K007", and a test says how many of each label are on each page.
/// </summary>
public static class BoxesWithKeptAndMarkedTextTests
{
    private const double LineHeight = 12;

    private static Document Doc(out Section section)
    {
        var doc = new Document { Title = "Title", Language = "en-GB", PageSetup = new PageSetup { Size = new PageSize(300, 20 * LineHeight + 40), Margins = new Margins(20) } };
        (doc.Styles.Normal.LineHeight, doc.Styles.Normal.SpaceAfter) = (LineHeight, 0);
        var heading = doc.Styles.Heading(1);
        (heading.SpaceBefore, heading.SpaceAfter, heading.FontSize) = (0, 0, 11);
        section = doc.AddSection();
        return doc;
    }

    private static Paragraph Text(BlockContainer to, string label, int lines) => to.AddParagraph(string.Join("\n", Enumerable.Range(1, lines).Select(i => $"{label}{i:000}")));

    private static SideBySide Side(BlockContainer to)
    {
        var side = to.AddSideBySide();
        (side.SpaceBefore, side.SpaceAfter) = (0, 0);
        return side;
    }

    /// <summary>How many lines of each label are on each page, as "A5 K45 | K5 N1", by the alphabet.</summary>
    private static string Where(Document doc) => string.Join(" | ", PageContent.OfAll(TestOutput.Record(doc.ToArray())).Select(page =>
        string.Join(" ", page.Texts.Where(t => t.Shown.Length == 4 && char.IsDigit(t.Shown[1])).GroupBy(t => t.Shown[0]).OrderBy(g => g.Key).Select(g => $"{g.Key}{g.Count()}"))));

    private static string Said(Document doc) => string.Join("; ", doc.Warnings.Select(warning => $"{warning.Kind} {warning.PageNumber}"));

    [Theory]
    [InlineData(10, "A14 | B10 C2 H1 N1 Z1", "")]          // moves with its heading and its note
    [InlineData(25, "A14 B3 C2 H1 N1 | B20 | B2 Z1", "KeepTogetherDivided 1")] // no page holds it: as if nothing had been asked
    public static void BoxesStayOnAPageWithTheBlocksTheyAreKeptWith(int lines, string expected, string said)
    {
        foreach (bool asked in new[] { true, false })
        {
            var doc = Doc(out var s);
            Text(s, "A", 14);
            var kept = asked ? s.AddKeepTogether() : s;
            kept.AddHeading("H001");
            var side = Side(kept);
            Text(side.AddBox(), "B", lines);
            Text(side.AddBox(), "C", 2).AddFootnote("N001");
            Text(s, "Z", 1);
            string where = Where(doc);
            if (asked) (expected, said) = (Checked(expected, where, "where"), Checked(said, Said(doc), "said"));
            else if (lines > 20) Equal(expected, where, "without asking");
        }
        static string Checked(string expected, string actual, string what)
        {
            Equal(expected, actual, what);
            return expected;
        }
    }

    [Fact]
    public static void BlocksKeptTogetherInABoxMoveOnWhereItsRowIsDivided()
    {
        foreach (double padding in new[] { 0, 6.0 })
        {
            var doc = Doc(out var s);
            var side = Side(s);
            var box = side.AddBox();
            box.Padding = padding;
            Text(box, "A", 14);
            var kept = box.AddKeepTogether();
            Text(kept, "K", 4);
            Text(kept, "L", 4);
            Text(side.AddBox(), "B", 30);
            Equal("A14 B20 | B10 K4 L4", Where(doc), $"padding {padding}");
            Equal("", Said(doc));
        }
    }

    // A page has room for 19 lines with the padding above and beneath them.
    [Theory]
    [InlineData(19, 6, "K9 L10", "")]
    [InlineData(20, 6, "K9 L9 | L2", "KeepTogetherDivided 1")]
    [InlineData(20, 0, "K9 L11", "")]
    public static void ThePaddingOfABoxTakesFromTheRoomForBlocksKeptTogether(int lines, double padding, string expected, string said)
    {
        var doc = Doc(out var s);
        var box = Side(s).AddBox();
        box.Padding = padding;
        var kept = box.AddKeepTogether();
        Text(kept, "K", 9);
        Text(kept, "L", lines - 9);
        Equal(expected, Where(doc));
        Equal(said, Said(doc));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void SpaceIsNotLeftAloneAboveABoxWithBlocksKeptTogether(bool inTable)
    {
        var doc = Doc(out var s);
        s.AddSpacer(5 * LineHeight);
        BlockContainer to = s;
        if (inTable)
        {
            var table = s.AddTable();
            (table.CellPadding, table.Border, table.SpaceBefore, table.SpaceAfter) = (0, null, 0, 0);
            table.AddColumn();
            to = table.AddRow().AddCell();
        }
        Text(Side(to).AddBox().AddKeepTogether(), "K", 17).WidowControl = false;
        Equal("K17", Where(doc));
        Equal("", Said(doc));
    }

    [Fact]
    public static void APageBreakThatLooksForRoomDoesNothingInABoxAsInACell()
    {
        var doc = Doc(out var s);
        Text(s, "A", 10);
        var box = Side(s).AddBox();
        Text(box, "B", 2);
        box.AddPageBreak(unlessRoomFor: 5000);
        Text(box.AddKeepTogether(), "C", 2);
        // Above boxes it works as above any other block.
        s.AddPageBreak(unlessRoomFor: 7 * LineHeight);
        Text(Side(s).AddBox(), "D", 1);
        Equal("A10 B2 C2 | D1", Where(doc));
    }

    [Fact]
    public static void WhatIsRefusedIsNamedAlsoAcrossBoxesAndBlocksKeptTogether()
    {
        var doc = Doc(out var s);
        var table = Side(s).AddBox().AddKeepTogether().AddKeepTogether().AddTable();
        table.AddColumn();
        table.AddRow("a");
        table.AddCarriedForwardRow().AddCell();
        Assert.Contains("blocks that are kept together", Assert.Throws<InvalidOperationException>(() => doc.Render()).Message);

        doc = Doc(out s);
        var side = Side(s.AddKeepTogether());
        var kept = side.AddBox().AddKeepTogether();
        kept.AddParagraph("a");
        kept.Blocks.Add(side);
        string message = Assert.Throws<InvalidOperationException>(() => doc.Render()).Message;
        Assert.StartsWith("A group of blocks that are kept together in the text of section 1 holds itself: ", message.Replace("A row of boxes", "A group of blocks that are kept together"));
        Assert.Contains("box 1", message);
    }

    [Fact]
    public static void AMessageNamesTheTextOfBoxesInBlocksKeptTogether()
    {
        var doc = Doc(out var s);
        Text(Side(s.AddKeepTogether()).AddBox(), "K", 30);
        Equal("K30", Where(doc).Replace("K20 | K10", "K30"));
        Assert.Contains("which begin \"K001 K002 K003", Assert.Single(doc.Warnings).Message);
    }

    /// <summary>A document with everything in boxes, which PDF/UA has nothing against.</summary>
    private static Document Everything(out Paragraph shortened)
    {
        var doc = Doc(out var s);
        (doc.PdfUA, doc.PdfA) = (PdfUALevel.UA1, PdfALevel.A2u);
        doc.Font = PdfFontFamily.Arimo;
        s.AddHeading("H001");
        var side = Side(s.AddKeepTogether());
        var (left, right) = (side.AddBox(), side.AddBox(width: 90));
        (left.Padding, left.Border, right.Background) = (4, PdfPen.Black(0.5), PdfColor.FromGray(0.9));
        left.AddParagraph().AddText("Now ").AddText("old price", new TextStyle { Strikethrough = true }).AddText(" new price", new TextStyle { Highlight = PdfColor.FromRgb(255, 240, 160) });
        left.AddParagraph().AddText("SPACED", new TextStyle { LetterSpacing = 3 });
        var kept = right.AddKeepTogether();
        shortened = kept.AddParagraph("One two three four five six seven eight nine ten eleven twelve thirteen fourteen");
        shortened.MaxLines = 2;
        var numbered = kept.AddParagraph("Page ").AddPageNumber();
        numbered.AddFootnote("A note");
        return doc;
    }

    [Fact]
    public static void EverythingInBoxesCanBeSavedAsPdfUA()
    {
        var doc = Everything(out var shortened);
        byte[] file = TestOutput.Record(doc.ToArray());
        var page = Assert.Single(PageContent.OfAll(file));
        Assert.Contains(page.Texts, text => text.Shown.EndsWith('…'));
        Assert.DoesNotContain(page.Texts, text => text.Shown.Contains("fourteen"));
        var warning = Assert.Single(doc.Warnings);
        Equal((LayoutWarningKind.TextShortened, (object?)shortened), (warning.Kind, warning.Source));
    }

    [Fact]
    public static void AnRtfFileHasTheMarksAndTheWholeTextOfABox()
    {
        string rtf = Everything(out _).ToRtf();
        foreach (string word in new[] { "\\strike", "\\expndtw60", "\\trkeep", "\\keep", "thirteen fourteen" }) Assert.Contains(word, rtf);
        Assert.True(rtf.Contains("\\highlight") || rtf.Contains("\\chcbpat") || rtf.Contains("\\cb"), "the color behind the words");
    }

    [Fact]
    public static void RandomBlocksKeptTogetherCanBeLaidOut()
    {
        var image = PdfImage.FromFile(Asset("logo.png"));
        for (int i = 0; i < 16; i++)
        {
            var doc = new Document { Tagged = i % 2 == 0 };
            for (int k = 0; k < 4; k++) doc.AddSection();
            RandomDocuments.AddKeptBlocks(doc, new Random(i), image);
            byte[] file = doc.ToArray();
            if (i % 5 == 0) TestOutput.Record(file);
            Assert.NotEmpty(doc.ToRtf());
        }
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public static void TheMostLinesOfAColumnAreNotThoseOfABoxInIt(bool boxes, int lines)
    {
        var doc = Doc(out var s);
        var table = s.AddTable();
        table.AddColumn(100).MaxLines = 1;
        BlockContainer cell = table.AddRow().AddCell();
        if (boxes) cell = Side(cell).AddBox();
        cell.AddParagraph("One two three four five six");
        Equal(lines, Assert.Single(PageContent.OfAll(doc.ToArray())).Texts.Select(text => Math.Round(text.Y)).Distinct().Count());
        Equal(boxes ? "" : "TextShortened 1", Said(doc));
    }
}

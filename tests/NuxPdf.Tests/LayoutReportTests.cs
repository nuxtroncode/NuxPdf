using System.Diagnostics;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>What <see cref="Document.GetLayout"/> says, and what <see cref="Document.ShowLayout"/> draws (NUXPDF-258).</summary>
public static class LayoutReportTests
{
    private const string Sentence = "The work is done in the weeks agreed with you, between eight and five, and the rooms are left clean each evening. ";
    private static readonly PdfImage Logo = PdfImage.FromFile(Asset("logo.png"));

    /// <summary>A document of A4 with text of 10 points, and its section.</summary>
    private static (Document Doc, Section Section) New()
    {
        var doc = new Document { FontSize = 10, PageSetup = new PageSetup { Size = PageSize.A4 } };
        return (doc, doc.AddSection());
    }

    private static Table Prices(BlockContainer into, int rows)
    {
        var table = into.AddTable();
        table.AddColumn();
        table.AddColumn(60, TextAlignment.Right);
        table.AddHeaderRow("Item", "Price");
        for (int i = 1; i <= rows; i++) table.AddRow($"Shelf no. {i}", $"{120 + i}.00");
        return table;
    }

    private static string[] LinesOf(LayoutReport report) => report.ToString().Split('\n');
    private static string[] Faults(Document doc) => LinesOf(doc.GetLayout()).Where(line => line.StartsWith("! ", StringComparison.Ordinal)).ToArray();

    [Fact]
    public static void TheTextSaysWhatIsOnEachPageAndWhere()
    {
        var (doc, section) = New();
        section.Header.AddParagraph("Example Joiners");
        section.Footer.AddParagraph("Page ").AddPageNumber();
        section.AddHeading("Offer 46");
        section.AddParagraph(Sentence).AddFootnote("Not on public holidays.");
        section.AddBullet("A visit first");
        section.AddSpacer(20);
        var frame = section.AddTextFrame(300, 0, 150);
        frame.Border = PdfPen.Black();
        frame.Padding = 6;
        frame.AddParagraph("Date").AddBold(" 13 January 2027");
        Prices(section, 35);
        section.AddQrCode("https://example.org/46", 60);

        // Each number is what the lines of Arimo and the paddings add up to; RandomPages holds them to the pages.
        string[] lines = LinesOf(doc.GetLayout());
        Equal("Page 1 of 2, 595 x 842. Room for text: 72 to 523 across, 72 to 770 down, 15 empty above the footnotes.", lines[2], "page 1:");
        string[] kinds = lines.Skip(3).Where(line => line.Length > 0).Select(line => line.StartsWith("Page ", StringComparison.Ordinal) ? "-" : string.Join(' ', line.TrimStart().Split(' ').Skip(4))).ToArray();
        Assert.Equal([
            "Header: Paragraph \"Example Joiners\"", "Footer: Paragraph \"Page 1\"", "Heading 1, 20 point bold \"Offer 46\"", "Paragraph \"The work is done in the weeks agreed wit...\"",
            "List item \"• A visit first\"", "TextFrame", "Paragraph \"Date 13 January 2027\"", "Table, rows 1 to 28 of 35, columns 391+60, goes on to page 2 \"Shelf no. 1 | 121.00\"", "Footnote, 8 point \"1 Not on public holidays.\"",
            "-",
            "Header: Paragraph \"Example Joiners\"", "Footer: Paragraph \"Page 2\"", "Table, rows 29 to 35 of 35, columns 391+60, from page 1 \"Shelf no. 29 | 149.00\"", "QrCodeBlock"], kinds);
        Assert.Contains(lines, line => line.StartsWith("372 72 150 ", StringComparison.Ordinal) && line.EndsWith(" TextFrame", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("  378 78 ", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("72 72 451 ", StringComparison.Ordinal) && line.Contains("Table"));
    }

    [Fact]
    public static void TheBoxesHaveTheBlocksOfTheDocument()
    {
        var (doc, section) = New();
        var heading = section.AddHeading("Offer");
        var table = Prices(section, 60);
        var picture = section.AddImage(Logo, 100);
        var name = section.AddTextField("name", "Name");
        section.AddHorizontalLine();
        section.AddTableOfContents();
        var report = doc.GetLayout();
        Assert.Same(heading, report.Boxes[0].Source);
        var parts = report.Boxes.Where(box => box.Source == table).ToList();
        Assert.Equal([1, 2], parts.Select(box => box.PageNumber));
        Assert.All(parts, box => Assert.Equal((1, 2), (box.FirstPage, box.LastPage)));
        var image = report.Boxes.Single(box => box.Source == picture);
        Equal("ImageBlock", image.Kind);
        Near(72, image.Bounds.X);
        Near(100, image.Bounds.Width);
        Near(parts[1].Bounds.Bottom + table.SpaceAfter, image.Bounds.Y, "The picture is beneath the table:");
        Equal("Name", report.Boxes.Single(box => box.Source == name).Text);
        Assert.Equal(["HorizontalLine", "TableOfContents"], report.Boxes.TakeLast(2).Select(box => box.Kind));
    }

    [Fact]
    public static void OneBlockInTwoPlacesIsTwoBlocks()
    {
        var (doc, section) = New();
        var paragraph = section.AddParagraph("Cut here");
        section.Blocks.Add(paragraph);
        section.AddPageBreak();
        section.Blocks.Add(paragraph);
        var boxes = doc.GetLayout().Boxes;
        Assert.Equal([1, 1, 2], boxes.Select(box => box.PageNumber));
        Assert.All(boxes, box => Assert.Equal((box.PageNumber, box.PageNumber), (box.FirstPage, box.LastPage)));
    }

    [Fact]
    public static void AParagraphAndAFootnoteThatAreDividedSayWhereTheyGoOn()
    {
        var (doc, section) = New();
        var longOne = section.AddParagraph(string.Concat(Enumerable.Repeat(Sentence, 60)));
        longOne.Borders = new Borders { Left = PdfPen.Black() };
        section.AddParagraph("Short").AddFootnote(string.Concat(Enumerable.Repeat(Sentence, 90)));
        var boxes = doc.GetLayout().Boxes;
        var parts = boxes.Where(box => box.Source == longOne).ToList();
        True(parts.Count == 2 && parts.All(box => (box.FirstPage, box.LastPage) == (1, 2)), $"{parts.Count} parts");
        // With the border the box is as wide as the room for the text.
        Near(451.28, parts[0].Bounds.Width);
        True(parts[1].Text != parts[0].Text, "the second part begins with its own words");
        var note = boxes.Where(box => box.Kind == "Footnote").ToList();
        True(note.Count == 2 && note[0].Source is null && note.All(box => box.FirstPage == note[0].PageNumber && box.LastPage == note[1].PageNumber), "the footnote");
    }

    [Fact]
    public static void RowsWithCarriedSumsAndRepeatedHeaderRowsCountForNothing()
    {
        var (doc, section) = New();
        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn(80, TextAlignment.Right);
        table.AddHeaderRow("Item", "Amount").Cells[0].Blocks.OfType<Paragraph>().First().AddFootnote("Without tax.");
        table.AddCarriedForwardRow().AddCell("Carried forward");
        table.AddBroughtForwardRow().AddCell("Brought forward");
        for (int i = 1; i <= 50; i++) table.AddRow($"Shelf {i}", $"{i}.00").CarriedValues.Add($"{i}.00");
        var parts = doc.GetLayout().Boxes.Where(box => box.Source == table).ToList();
        Equal(2, parts.Count);
        int last = int.Parse(parts[0].Details.Split(' ')[3]);
        Equal($"rows 1 to {last} of 50, columns 371+80", parts[0].Details);
        Equal($"rows {last + 1} to 50 of 50, columns 371+80", parts[1].Details);
        Equal($"Shelf {last + 1} | {last + 1}.00", parts[1].Text);
        // The boxes hold the two rows too.
        var pages = PageContent.OfAll(doc.ToArray());
        True(pages[0].Texts.Single(text => text.Value.StartsWith("Carried")).Y < parts[0].Bounds.Bottom, "carried forward");
        True(pages[1].Texts.Single(text => text.Value.StartsWith("Brought")).Y > parts[1].Bounds.Y, "brought forward");
        // The note is there again with the header row, and is one note on each page that has it.
        Assert.Equal([(1, 1, 1), (2, 2, 2)], doc.GetLayout().Boxes.Where(box => box.Kind == "Footnote").Select(box => (box.PageNumber, box.FirstPage, box.LastPage)));
    }

    [Fact]
    public static void AHeaderWithoutRoomIsListedBlockByBlock()
    {
        var (doc, section) = New();
        section.Header.AddParagraph("First");
        // Line by line, which are drawn as one piece from the second page on.
        section.Header.AddParagraph(string.Concat(Enumerable.Repeat(Sentence, 100))).WidowControl = false;
        section.AddParagraph("Text");
        section.AddPageBreak();
        section.AddParagraph("More");
        var report = doc.GetLayout();
        string[] page = ["Header: Paragraph", "Header: Paragraph", "Paragraph"];
        Assert.Equal([.. page, .. page], report.Boxes.Select(box => box.Kind));
        True(report.Boxes[1].Bounds.Height > 1000, "all of the header is counted");
        Equal(report.Boxes[1].Bounds, report.Boxes[4].Bounds, "the second page:");
        Assert.Same(doc.Warnings, report.Warnings);
        Assert.Contains(LinesOf(report), line => line == "! " + doc.Warnings.Single().Message);
    }

    [Fact]
    public static void AnEmptyLineStandsAboveEachPageAndNowhereElse()
    {
        var (doc, section) = New();
        section.AddParagraph("One\n\nline").AddInternalLink("link", "no\n\nbookmark");
        section.AddPageBreak();
        section.AddParagraph("Two");
        string[] pages = doc.GetLayout().ToString().Split("\n\n");
        Equal(3, pages.Length);
        Assert.Contains("\n! Text on page 1 refers to the bookmark \"no  bookmark\"", pages[1]);
        Assert.StartsWith("Page 2 of 2, ", pages[2]);
    }

    [Fact]
    public static void WhatIsEmptyIsSaid()
    {
        var doc = new Document { PageSetup = new PageSetup { Size = PageSize.A4 } };
        Assert.EndsWith(" down, all empty.\n", doc.GetLayout().ToString());
        doc.AddSection().AddTextFrame(0, 0, 100).AddParagraph("Alone");
        Assert.Contains(" down, empty but for what is listed.\n", doc.GetLayout().ToString());
        doc.Sections[0].AddParagraph("Text");
        doc.Sections[0].AddParagraph("");
        doc.Sections[0].AddSpacer(100);
        // From 72 to 770: a line of 11 points takes 12.65, and what is blank beneath it is empty.
        Assert.Contains(" down, the last 685 empty.\n", doc.GetLayout().ToString());
    }

    // ---- what is probably wrong -----------------------------------------------------------

    [Fact]
    public static void WhatIsOffThePaperIsNamedOnceOnAPage()
    {
        var (doc, section) = New();
        var frame = section.AddTextFrame(230, 130, 330);
        Prices(frame.Content, 3);
        // 72 + 230 + 330 - 595.28: the table, as nothing of the frame itself is seen.
        Off("37 points", "right");
        frame.Border = PdfPen.Black();
        Off("37 points", "right");
        frame.Left = -100;
        Off("28 points", "left");
        // Less than a point is not named, and is no "-0".
        frame.Left = -72.2;
        Empty(Faults(doc));
        Assert.Contains(LinesOf(doc.GetLayout()), line => line.StartsWith("0 202 330 ", StringComparison.Ordinal));
        // A picture without a description may be meant so.
        section.Blocks.Clear();
        var picture = section.AddTextFrame(400, 0, 300).AddImage(Logo, 300);
        Empty(Faults(doc));
        picture.AltText = "The logo";
        Off("177 points", "right");

        void Off(string points, string edge)
        {
            Assert.Contains($" runs {points} off the {edge} edge of the paper, ", Assert.Single(Faults(doc)));
        }
    }

    [Fact]
    public static void AFrameHasAMarkWhereNoWarningSaysThatItIsOffThePaper()
    {
        var (doc, section) = New();
        var frame = section.Header.AddTextFrame(400, 0, 200);
        frame.AddParagraph("On every page").Alignment = TextAlignment.Right;
        section.AddParagraph("One");
        section.AddPageBreak();
        section.AddParagraph("Two");
        const string mark = "! 77 points of this are off the right edge of the paper.";
        string[] pages = doc.GetLayout().ToString().Split("\n\n");
        Assert.DoesNotContain(mark, pages[1]);
        Assert.Contains("! " + doc.Warnings.Single().Message, pages[1]);
        Assert.Contains("TextFrame\n" + mark + "\n", pages[2]);
        Equal(2, Faults(doc).Length);
        // The warning is about the first place of a frame. Added twice to a page it is drawn over itself, and the second place has the mark.
        section.Header.Blocks.Clear();
        section.Blocks.RemoveAt(2);
        section.Blocks.RemoveAt(1);
        section.Blocks.Insert(0, frame);
        section.Blocks.Add(frame);
        string[] faults = Faults(doc);
        Equal(3, faults.Length);
        Equal(mark, faults[0]);
        Assert.Contains("TextFrame\n" + mark, doc.GetLayout().ToString().Split("\"One\"")[1]);
        // The warning about a frame that is too low says that its content is off the page.
        section.Blocks.Clear();
        section.Blocks.Add(frame);
        (frame.Left, frame.Top, frame.Height) = (0, 760, 5);
        Assert.Contains(" and off the page", Assert.Single(Faults(doc)));
    }

    private static void Empty(string[] faults) => True(faults.Length == 0, string.Join("\n", faults));

    [Fact]
    public static void AFrameOverTextIsNamedAndOneOnTheWhiteBesideItIsNot()
    {
        var (doc, section) = New();
        // The first line is long and the last one short.
        section.AddParagraph(Sentence);
        var frame = section.AddTextFrame(300, 12, 100);
        frame.AddParagraph("Date");
        Empty(Faults(doc));
        frame.Top = 0;
        Assert.Equal(["! This text frame and the Paragraph at 72 72 are drawn over each other."], Faults(doc));
        // The other end of a line with a tab in it is not white.
        section.Blocks.Clear();
        section.AddParagraph("Left").AddTab().AddText("right").TabStops.Add(TabStop.RightEdge());
        section.Blocks.Add(frame);
        Empty(Faults(doc));
        frame.Left = 430;
        Assert.Single(Faults(doc));
    }

    [Fact]
    public static void AFrameAroundOrBehindATextIsMeantSo()
    {
        var (doc, section) = New();
        var panel = section.AddTextFrame(-10, -10, 480);
        panel.Height = 60;
        panel.Background = PdfColor.LightGray;
        panel.Border = PdfPen.Black();
        section.AddParagraph(Sentence);
        var upon = section.AddTextFrame(300, 30, 100);
        upon.AddParagraph("On the panel");
        Empty(Faults(doc));
        // The border goes through the text.
        panel.Width = 200;
        Assert.Equal(["! This text frame and the Paragraph at 72 72 are drawn over each other."], Faults(doc));
        // Without the border it is behind the text, and after it in the document it hides it.
        panel.Border = null;
        Empty(Faults(doc));
        section.Blocks.RemoveAt(0);
        section.Blocks.Add(panel);
        Assert.Single(Faults(doc));
    }

    [Fact]
    public static void APictureIsBehindWhatLiesOnItWhole()
    {
        var (doc, section) = New();
        var paper = section.AddTextFrame(0, 0, 451.28);
        paper.Content.AddImage(Logo, 451.28);
        for (int i = 0; i < 4; i++) section.AddParagraph(Sentence);
        Prices(section, 2);
        var note = section.AddTextFrame(300, 190, 100);
        note.Background = PdfColor.White;
        note.AddParagraph("Upon it");
        Empty(Faults(doc));
        // A logo over a part of the lines, before the text and after it.
        paper.Content.Blocks.Clear();
        paper.Content.AddImage(Logo, 60);
        string fault = "! This text frame and the Paragraph at 72 72 are drawn over each other.";
        Equal(fault, Faults(doc)[0]);
        section.Blocks.Remove(paper);
        section.Blocks.Add(paper);
        Equal(fault, Faults(doc)[0]);
        // One that is drawn after the text hides it, however large it is.
        paper.Content.Blocks.Clear();
        paper.Content.AddImage(Logo, 451.28);
        Equal(fault, Faults(doc)[0]);
        // A picture of the text with a caption on it, and a code, which must stay clear.
        section.Blocks.Clear();
        section.AddImage(Logo, 200);
        section.AddTextFrame(20, 40, 100).AddParagraph("Caption");
        Empty(Faults(doc));
        section.Blocks.RemoveAt(0);
        section.Blocks.Insert(0, new QrCodeBlock("https://example.org") { Width = 200 });
        Assert.Single(Faults(doc));
    }

    [Fact]
    public static void AFrameInAnEmptyCellIsNamedOnlyAcrossItsLines()
    {
        var (doc, section) = New();
        var table = section.AddTable();
        table.AddColumn(200);
        table.AddColumn(200);
        table.AddRow("Left", "").Cells[1].Background = PdfColor.LightGray;
        var frame = section.AddTextFrame(210, 3, 100);
        frame.AddParagraph("In the cell");
        Empty(Faults(doc));
        frame.Left = 180;
        Assert.Equal(["! This text frame and the Table at 72 72 are drawn over each other."], Faults(doc));
        table.Border = null;
        Empty(Faults(doc));
        // The background is drawn over what came before it.
        frame.Left = 210;
        section.Blocks.Remove(frame);
        section.Blocks.Insert(0, frame);
        Assert.Single(Faults(doc));
        // What the row cuts off is not there.
        section.Blocks.Clear();
        table = section.AddTable();
        table.AddRow("One\nTwo\nThree\nFour\nFive\nSix").Height = 30;
        frame = section.AddTextFrame(4, 20, 100);
        frame.Content.AddSpacer(25);
        frame.AddParagraph("Beneath");
        Assert.DoesNotContain(Faults(doc), fault => fault.Contains("over each other"));
        // Lines that cross lines alone make nothing hard to read.
        section.Blocks.Clear();
        section.AddTable().AddRow("");
        section.AddTextFrame(50, 5, 100).AddTable().AddRow("");
        Empty(Faults(doc));
        // The line around a paragraph is a line too.
        section.Blocks.Clear();
        var paragraph = section.AddParagraph("Text");
        (paragraph.Borders, paragraph.Padding) = (Borders.All(PdfPen.Black()), 20);
        frame = section.AddTextFrame(100, 4, 60);
        frame.AddParagraph("crosses");
        Empty(Faults(doc));
        frame.Left = -10;
        Assert.Single(Faults(doc));
        paragraph.Borders = Borders.Horizontal(PdfPen.Black());
        Empty(Faults(doc));
    }

    [Fact]
    public static void TheFirstWordsAreReadAsTheyLook()
    {
        var (doc, section) = New();
        section.AddParagraph("The rooms").AddFootnote("All of them.").AddText(" are clean");
        var table = section.AddTable();
        table.AllowRowsToSplit = true;
        table.AddRow("Short", string.Concat(Enumerable.Repeat(Sentence, 70)));
        var boxes = doc.GetLayout().Boxes;
        Equal("The rooms 1 are clean", boxes[0].Text);
        string rest = boxes.Last(box => box.Source == table).Text;
        True(rest.Length > 0 && rest[0] != '|', rest);
    }

    [Fact]
    public static void AFrameOverATableAnotherFrameOrTheHeaderIsNamed()
    {
        var (doc, section) = New();
        section.Header.AddParagraph("Example Joiners");
        var table = Prices(section, 3);
        section.AddTextFrame(0, 8, 100).AddParagraph("One");
        section.AddTextFrame(0, 12, 100).AddParagraph("Two");
        section.AddTextFrame(0, -36, 100).AddParagraph("Three");
        Assert.Equal(["! This text frame and the Table at 72 72 are drawn over each other.", "! This text frame and the Table at 72 72 are drawn over each other.",
            "! This text frame and the TextFrame at 72 80 are drawn over each other.", "! This text frame and the Header: Paragraph at 72 36 are drawn over each other."], Faults(doc));
        // Of a table without lines only what is in its cells is seen, and the background of its header row.
        table.Border = null;
        section.Blocks.RemoveAt(1);
        section.Blocks.RemoveAt(2);
        (((TextFrame)section.Blocks[1]).Left, ((TextFrame)section.Blocks[1]).Top) = (200, 24);
        Empty(Faults(doc));
        ((TextFrame)section.Blocks[1]).Left = 0;
        Assert.Single(Faults(doc));
        // Nor is the white above a text at the bottom of its cell.
        table.AddRow("One\nTwo\nThree\nFour", "4.00").Cells[1].VerticalAlignment = VerticalAlignment.Bottom;
        var last = doc.GetLayout().Boxes.Single(box => box.Source == table).Bounds;
        (((TextFrame)section.Blocks[1]).Left, ((TextFrame)section.Blocks[1]).Top) = (430, last.Bottom - 72 - 50);
        Empty(Faults(doc));
        ((TextFrame)section.Blocks[1]).Top = last.Bottom - 72 - 16;
        Assert.Single(Faults(doc));
    }

    // ---- with the other blocks and texts --------------------------------------------------

    [Fact]
    public static void BoxesSideBySideAreListedWithWhatIsInThem()
    {
        var (doc, section) = New();
        var side = section.AddSideBySide();
        side.Gap = 10;
        var left = side.AddBox();
        (left.Padding, left.Border) = (5, PdfPen.Black());
        var text = left.AddParagraph(string.Concat(Enumerable.Repeat(Sentence, 40)));
        text.Borders = Borders.All(PdfPen.Black());
        var right = side.AddBox(200);
        right.AddHeading("Prices", 2);
        var table = Prices(right, 45);
        table.AllowRowsToSplit = true;
        table.AddRow(string.Concat(Enumerable.Repeat(Sentence, 8)), "1.00")[0].AddParagraph("In a cell");
        right.AddTextFrame(0, 690, 50).AddParagraph("In a frame");
        section.AddTable().AddRow("").Cells[0].AddSideBySide().AddBox().AddParagraph("In a box in a cell");
        var report = doc.GetLayout();
        string[] kinds = LinesOf(report).Where(line => line.Contains("SideBySide") || line.StartsWith("  ")).Select(line => line[..^line.TrimStart().Length] + string.Join(' ', line.TrimStart().Split(' ').Skip(4))).ToArray();
        Assert.Equal(["SideBySide, boxes 241+200, goes on to page 2", "SideBySide, boxes 241+200, from page 1"], kinds.Where(line => line[0] != ' '));
        foreach (Block block in new Block[] { side, text, table })
        {
            var parts = report.Boxes.Where(box => box.Source == block).ToList();
            Assert.Equal([1, 2], parts.Select(box => box.PageNumber));
            Assert.All(parts, box => Assert.Equal((1, 2), (box.FirstPage, box.LastPage)));
        }
        Assert.Contains("  Heading 2, 15 point bold \"Prices\"", kinds);
        Assert.Contains("    Paragraph \"In a frame\"", kinds);
        Assert.Contains(kinds, line => line.StartsWith("  Table, rows 1 to ", StringComparison.Ordinal) && line.Contains(" of 46, columns 140+60, goes on to page 2 "));
        Assert.DoesNotContain(report.Boxes, box => box.Kind == "Paragraph" && box.Text is "In a box in a cell" or "In a cell");
        var first = report.Boxes.First(box => box.Source == text).Bounds;
        Near(77, first.X);
        Near(241.28 - 10, first.Width);
        // What runs out of its box and off the paper is named, and the boxes are not.
        section.Blocks.Clear();
        var wide = section.AddSideBySide().AddBox().AddParagraph("To the right");
        (wide.Alignment, wide.RightIndent) = (TextAlignment.Right, -100);
        Assert.Equal(["! 28 points of this are off the right edge of the paper."], Faults(doc));
        // The words in a box are in the way of a frame, and the white in it is not.
        section.Blocks.Clear();
        section.AddSideBySide().AddBox().AddParagraph("Words");
        var frame = section.AddTextFrame(100, 0, 60);
        frame.AddParagraph("Frame");
        Empty(Faults(doc));
        frame.Left = 5;
        Assert.Equal(["! This text frame and the SideBySide at 72 72 are drawn over each other."], Faults(doc));
    }

    [Fact]
    public static void KeptBlocksAndShortenedTextAreListedAndTheirWarningsStandOnce()
    {
        var (doc, section) = New();
        section.AddParagraph("Above");
        section.AddSpacer(600);
        var kept = section.AddKeepTogether();
        kept.AddParagraph(Sentence).MaxLines = 1;
        kept.AddTable().AddRow("Signature");
        kept.AddSideBySide().AddBox().AddParagraph("Date");
        kept.AddSpacer(60);
        kept.AddParagraph("Last");
        var report = doc.GetLayout();
        Assert.Equal(["Paragraph", "Paragraph", "Table", "SideBySide", "Paragraph", "Paragraph"], report.Boxes.Select(box => box.Kind));
        Assert.All(report.Boxes.Skip(1), box => Assert.Equal((2, 2, 2), (box.PageNumber, box.FirstPage, box.LastPage)));
        Equal("! " + Assert.Single(doc.Warnings).Message, Assert.Single(Faults(doc)));
        Equal(LayoutWarningKind.TextShortened, report.Warnings[0].Kind);
        // Too high for a page: the blocks are divided, and each says where it goes on.
        var longOne = kept.AddParagraph(string.Concat(Enumerable.Repeat(Sentence, 60)));
        report = doc.GetLayout();
        Assert.Equal([LayoutWarningKind.TextShortened, LayoutWarningKind.KeepTogetherDivided], report.Warnings.Select(warning => warning.Kind).Order());
        Equal(2, Faults(doc).Length);
        Assert.All(report.Boxes.Where(box => box.Source == longOne), box => True(box.FirstPage < box.LastPage, "the long text is on two pages"));
        Assert.DoesNotContain("Kept", report.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void EachPageHasTheHeaderItReallyHasAndNoneTwice(bool letterhead)
    {
        var (doc, section) = New();
        section.PageNumberFormat = "A-i";
        section.Header.AddParagraph("Any");
        section.FirstPageHeader.AddParagraph("First");
        section.EvenPageHeader.AddParagraph("Even");
        // So high that the text of the last page has no room, and the section is laid out again.
        for (int i = 0; i < 40; i++) section.LastPageFooter.AddParagraph(i == 0 ? "Terms" : "More");
        section.LastPageFooter.AddParagraph().AddPageNumber().AddText(" of ").AddPageCount();
        (doc.Title, doc.Language) = ("Letter", "en-GB");
        if (letterhead) doc.PdfUA = PdfUALevel.UA1;
        var text = section.AddParagraph(string.Concat(Enumerable.Repeat(Sentence, 95)));
        section.AddParagraph("End");
        var report = doc.GetLayout();
        int count = doc.Render().Pages.Count;
        Equal(count, report.Boxes[^1].PageNumber);
        var headers = report.Boxes.Where(box => box.Kind == "Header: Paragraph").Select(box => (box.PageNumber, box.Text)).ToList();
        Assert.Equal(Enumerable.Range(1, count - 1).Select(page => (page, page == 1 ? "First" : page % 2 == 0 ? "Even" : "Any")), headers.Where(one => one.PageNumber < count));
        Equal(41, report.Boxes.Count(box => box.Kind == "Footer: Paragraph" && box.PageNumber == count));
        Assert.Contains(report.Boxes, box => box.Text == $"A-{"iiiiiiii"[..count]} of A-{"iiiiiiii"[..count]}");
        Equal(1, report.Boxes.Count(box => box.Text == "End"));
        // Its parts are in the order of the pages, and each page is there once.
        var pages = report.Boxes.Where(box => box.Source == text).Select(box => box.PageNumber).ToList();
        Assert.Equal(Enumerable.Range(1, pages.Count), pages);
        Equal(count + 1, report.ToString().Split("\n\n").Length);
        PageContent.OfAll(doc.ToArray()).Zip(report.Boxes.GroupBy(box => box.PageNumber)).ToList().ForEach(pair => Assert.Contains(pair.First.Texts, run => pair.Second.Any(box => run.Y > box.Bounds.Y && run.Y < box.Bounds.Bottom)));
    }

    // ---- the pages and the report ---------------------------------------------------------

    /// <summary>Beside the other tests of random documents, of which a quick run does a part.</summary>
    public static class RandomPages
    {
        [Fact]
        public static void ReportsAgreeWithTheText()
        {
            int runs = 0;
            for (int seed = 0; seed < LongRun.Cases(80); seed++)
            {
                var doc = FootnoteRandomTests.Ordinary(new Random(seed));
                FootnoteRandomTests.AddNotes(doc, new Random(seed), 10, 40);
                foreach (var section in doc.Sections)
                    section.AddTextFrame(600, -60, 90).AddParagraph("In a frame");
                runs += Compare(doc, $"document {seed}", exact: true);
            }
            for (int seed = 0; seed < LongRun.Cases(40); seed++)
            {
                var doc = RandomDocuments.Create(new Random(seed), Logo);
                if (!FrameInACell(doc)) runs += Compare(doc, $"random document {seed}", exact: false);
            }
            for (int seed = 0; seed < LongRun.Cases(120); seed++) runs += Compare(Mixed(new Random(seed)), $"mixed document {seed}", exact: true);
            True(runs > 1000, $"only {runs} texts");
        }

        /// <summary>A document with boxes side by side, blocks that stay together, marked, spaced and shortened text, and headers and numbers of its own for some pages.</summary>
        internal static Document Mixed(Random r)
        {
            var doc = FootnoteRandomTests.Ordinary(r);
            foreach (var section in doc.Sections)
            {
                section.PageNumberFormat = new[] { null, "i", "A", "B-1" }[r.Next(4)];
                foreach (var part in new[] { section.FirstPageHeader, section.EvenPageHeader, section.LastPageHeader, section.LastPageFooter })
                    if (r.Next(2) == 0) for (int k = r.Next(5); k >= 0; k--) part.AddParagraph(Words(4)).AddText(" ").AddPageNumber().AddText(" of ").AddPageCount();
                for (int n = r.Next(6); n >= 0; n--) Block(r.Next(2) == 0 ? section.AddKeepTogether() : section, 0);
            }
            FootnoteRandomTests.AddNotes(doc, r, 10, 40);
            return doc;

            string Words(int most) => string.Join(' ', Enumerable.Range(0, 1 + r.Next(most)).Select(_ => "word" + r.Next(1000)));

            void Block(BlockContainer to, int depth)
            {
                for (int n = r.Next(4); n >= 0; n--)
                    switch (r.Next(depth > 1 ? 3 : 5))
                    {
                        case 0:
                            var table = to.AddTable();
                            table.AllowRowsToSplit = r.Next(2) == 0;
                            for (int k = 1 + r.Next(20); k > 0; k--) table.AddRow(Words(3), Words(20));
                            break;
                        case 3:
                            var side = to.AddSideBySide();
                            for (int k = 1 + r.Next(2); k >= 0; k--)
                            {
                                var box = side.AddBox();
                                box.Padding = r.Next(10);
                                box.VerticalAlignment = (VerticalAlignment)r.Next(3);
                                Block(r.Next(3) == 0 ? box.AddKeepTogether() : box, depth + 1);
                            }
                            break;
                        default:
                            var text = to.AddParagraph(Words(60)).AddText(" " + Words(20), new TextStyle
                            {
                                Strikethrough = r.Next(2) == 0, Highlight = r.Next(2) == 0 ? PdfColor.LightGray : null, LetterSpacing = r.Next(2) == 0 ? r.Next(4) - 0.5 : null,
                            });
                            if (r.Next(3) == 0) text.MaxLines = 1 + r.Next(3);
                            if (r.Next(4) == 0) text.AddText(" more").Alignment = TextAlignment.Right;
                            break;
                    }
            }
        }

        /// <summary>
        /// Checks that every text of the pages is in a box of its page, and, where exact, that a box of text ends where its text ends on all sides.
        /// Lines of random documents may be lower than their letters: there the box is as high as the lines. And text may be indented past the edge of its cell.
        /// </summary>
        private static int Compare(Document doc, string what, bool exact)
        {
            int count = 0;
            string text = doc.GetLayout().ToString();
            var report = doc.GetLayout();
            Equal(text, report.ToString(), what);
            var pages = PageContent.OfAll(doc.ToArray());
            var boxes = report.Boxes.ToLookup(box => box.PageNumber);
            for (int i = 0; i < pages.Count; i++)
            {
                var on = boxes[i + 1].ToList();
                var texts = pages[i].Texts.Where(run => run.Shown.Trim().Length > 0).ToList();
                foreach (var run in texts)
                {
                    count++;
                    double more = exact ? 0.01 : 2 * run.Size + 1, left = run.X + (run.Shown.StartsWith(' ') ? run.Width : 0);
                    True(on.Exists(box => (!exact && box.Source is Table || left >= box.Bounds.X - 0.1 && (RightOf(run) <= box.Bounds.Right + 0.1 || run.Shown.EndsWith(' '))) && run.Y >= box.Bounds.Y - more && run.Y <= box.Bounds.Bottom + more),
                        $"{what}, page {i + 1}: \"{run.Value}\" at {run.X:0.0} {run.Y:0.0} to {run.ShownRight:0.0} is in no box: {string.Join(", ", on.Where(box => run.Y >= box.Bounds.Y && run.Y <= box.Bounds.Bottom).Select(box => box.Kind + box.Bounds))}");
                }
                if (!exact) continue;
                foreach (var box in on.Where(box => box.Source is Paragraph || box.Kind == "Footnote"))
                {
                    var its = texts.Where(run => run.Y > box.Bounds.Y && run.Y < box.Bounds.Bottom && run.X >= box.Bounds.X - 0.1 && RightOf(run) <= box.Bounds.Right + 0.1).ToList();
                    True(its.Count > 0 || box.Text.Length == 0, $"{what}, page {i + 1}: nothing is in the box \"{box.Text}\"");
                    if (its.Count == 0) continue;
                    Near(box.Bounds.X, its.Min(run => run.X), $"{what}, page {i + 1}, left of \"{box.Text}\":");
                    Near(box.Bounds.Right, its.Max(RightOf), $"{what}, page {i + 1}, right of \"{box.Text}\":");
                    string said = string.Concat(its.Select(run => run.Read)).Replace(" ", ""), starts = box.Text.Replace("...", "").Replace("…", "").Replace(" ", "");
                    True(said.StartsWith(starts, StringComparison.Ordinal), $"{what}, page {i + 1}: \"{starts}\" is \"{said}\"");
                }
            }
            return count;

            // Without the space at its end, which a word that is cut has in the tags too.
            static double RightOf(PageContent.Text run) => (run.Value is [.., not ' ', ' '] && run.Starts.Count == run.Value.Length ? run.Starts[^1] : run.ShownRight) - run.Spacing;
        }

        private static bool FrameInACell(Document doc)
        {
            return doc.Sections.Any(section => In(section) || In(section.Header) || In(section.Footer));
            static bool In(BlockContainer container) => container.Blocks.Any(block => block is TextFrame frame ? In(frame.Content)
                : block is Table table && table.Rows.Any(row => row.Cells.Any(cell => cell.Blocks.Any(inner => inner is TextFrame) || In(cell))));
        }
    }

    [Fact]
    public static void TheTextOfALongDocumentTakesTimeForItsLengthAlone()
    {
        static LayoutReport Pages(int count)
        {
            var doc = new Document();
            var section = doc.AddSection();
            for (int i = 0; i < count; i++)
            {
                section.AddParagraph("Page " + i);
                section.AddPageBreak();
            }
            return doc.GetLayout();
        }
        static double Time(LayoutReport report) => Enumerable.Range(0, 5).Min(turn =>
        {
            var clock = Stopwatch.StartNew();
            _ = report.ToString();
            return clock.Elapsed.TotalMilliseconds;
        });
        var (small, large) = (Pages(1000), Pages(16000));
        double one = Time(small), sixteen = Time(large);
        // Page times blocks would be 256 times as long.
        InTime(sixteen < 80 * one + 20, $"{sixteen:0.0} ms for 16,000 pages and {one:0.0} ms for 1,000");
    }

    // ---- ShowLayout -----------------------------------------------------------------------

    private static Document Everything(PdfALevel level, bool tagged, PdfUALevel ua = PdfUALevel.None)
    {
        var (doc, section) = New();
        (doc.Title, doc.Language, doc.Tagged, doc.PdfA, doc.PdfUA) = ("All of it", "en-GB", tagged, level, ua);
        section.Header.AddParagraph("Example Joiners");
        section.Footer.AddParagraph("Page ").AddPageNumber();
        section.AddHeading("Offer");
        section.AddParagraph(Sentence).AddFootnote("Not on public holidays.");
        section.AddBarChart("Wood", new[] { 3, 5 }, value => "Beam " + value, value => value);
        var frame = section.AddTextFrame(300, -40, 150);
        frame.Border = PdfPen.Black();
        frame.AddParagraph("In a frame");
        var side = section.AddKeepTogether().AddSideBySide();
        side.AddBox().AddParagraph().AddText("In a box", new TextStyle { Highlight = PdfColor.LightGray, LetterSpacing = 1 });
        side.AddBox().AddParagraph(string.Concat(Enumerable.Repeat(Sentence, 2))).MaxLines = 2;
        section.FirstPageHeader.AddParagraph("Letterhead");
        section.LastPageFooter.AddParagraph("Terms");
        var table = Prices(section, 0);
        table.AddCarriedForwardRow().AddCell("Carried forward");
        table.AddBroughtForwardRow().AddCell("Brought forward");
        for (int i = 1; i <= 70; i++) table.AddRow($"Shelf {i}", $"{i}.00").CarriedValues.Add($"{i}.00");
        return doc;
    }

    [Theory]
    [InlineData(PdfALevel.None, true)]
    [InlineData(PdfALevel.None, false)]
    [InlineData(PdfALevel.A2u, true)]
    [InlineData(PdfALevel.A3u, false)]
    [InlineData(PdfALevel.A2u, true, PdfUALevel.UA1)]
    public static void TheFramesAreDrawnOverThePagesAndChangeNothingElse(PdfALevel level, bool tagged, PdfUALevel ua = PdfUALevel.None)
    {
        var doc = Everything(level, tagged, ua);
        var plain = PageContent.OfAll(doc.ToArray());
        var report = doc.GetLayout();
        Equal("Wood", report.Boxes.Single(box => box.Source is Chart).Text);
        doc.ShowLayout = true;
        Equal(report.ToString(), doc.GetLayout().ToString());
        byte[] saved = doc.ToArray(); // this refuses what PDF/A does not allow
        TestOutput.Record(saved);
        var shown = PageContent.OfAll(saved);
        Equal(plain.Count, shown.Count);
        for (int i = 0; i < plain.Count; i++)
        {
            // What was there is there as it was, and first.
            Assert.Equal(plain[i].Texts.Select(Of), shown[i].Texts.Take(plain[i].Texts.Count).Select(Of));
            var names = shown[i].Texts.Skip(plain[i].Texts.Count).ToList();
            var boxes = report.Boxes.Where(box => box.PageNumber == i + 1).ToList();
            Assert.Equal(boxes.Select(box => box.Kind), names.Select(name => name.Value.Split(',')[0]));
            Assert.All(names, name => True(!tagged || name.Tag == "Artifact", $"\"{name.Value}\" is read aloud"));
            foreach (var box in boxes)
                True(shown[i].Lines.Count(line => On(line, box.Bounds)) >= 4, $"no frame around {box.Kind} on page {i + 1}");
        }
        doc.ShowLayout = false;
        Assert.Equal(plain.SelectMany(page => page.Texts).Select(Of), PageContent.OfAll(doc.ToArray()).SelectMany(page => page.Texts).Select(Of));

        static (string, double, double, string, string?) Of(PageContent.Text text) => (text.Value, Math.Round(text.X, 2), Math.Round(text.Y, 2), text.Tag, text.Artifact);
        static bool On(PageContent.Line line, PdfRect box) => (line.IsHorizontal ? Same(line.X1, line.X2, box.X, box.Right) && (Is(line.Y1, box.Y) || Is(line.Y1, box.Bottom)) : line.IsVertical && Same(line.Y1, line.Y2, box.Y, box.Bottom) && (Is(line.X1, box.X) || Is(line.X1, box.Right)));
        static bool Same(double a, double b, double from, double to) => Is(Math.Min(a, b), from) && Is(Math.Max(a, b), to);
        static bool Is(double a, double b) => Math.Abs(a - b) < 0.02;
    }

    [Fact]
    public static void AnErrorOfTheDocumentIsThrownAsBySaving()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph("x").Style = "None";
        Throws<KeyNotFoundException>(() => doc.GetLayout());
        Throws<KeyNotFoundException>(() => doc.Render());
    }
}

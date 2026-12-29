using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-242. Boxes beside each other that are no table to a screen reader. They are laid out by the code for the rows of a table, so what is the same is held
/// by comparing with one, and the tests here are about what differs: the tags, the padding of a box, the frame of one that has ended, and what warnings say.
/// </summary>
public static class SideBySideTests
{
    /// <summary>A page with 200 points of width and of height inside margins of 20.</summary>
    private static Section Page(Document doc, double height = 200)
    {
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(240, height + 40), Margins = new Margins(20) };
        return section;
    }

    /// <summary>Lines of exactly 10 points without space around them: a1, a2 and so on.</summary>
    private static void Lines(BlockContainer into, string name, int count)
    {
        for (int i = 1; i <= count; i++)
        {
            var line = into.AddParagraph(name + i);
            (line.LineHeight, line.SpaceAfter) = (10, 0);
        }
    }

    private static PdfDocument Read(Document doc) => PdfDocument.Open(TestOutput.Record(doc.Render().ToArray()));

    private static List<PageContent> Pages(Document doc) => Read(doc).Pages.Select(PageContent.Of).ToList();

    private static string Rounded(PdfRect area) => FormattableString.Invariant($"{area.X:0.##} {area.Y:0.##} {area.Width:0.##} {area.Height:0.##}");

    [Fact]
    public static void BoxesShareTheWidthAndAreAsHighAsTheHighest()
    {
        var doc = new Document();
        var side = Page(doc).AddSideBySide();
        side.Gap = 10;
        var (first, second, third) = (side.AddBox(), side.AddBox(width: 60), side.AddBox());
        Lines(first, "a", 3);
        Lines(second, "b", 1);
        Lines(third, "c", 1);
        first.Background = second.Background = third.Background = PdfColor.FromGray(0.9);
        (second.Padding, third.VerticalAlignment) = (5, VerticalAlignment.Bottom);
        var page = Assert.Single(Pages(doc));
        Equal("20 20 60 30, 90 20 60 30, 160 20 60 30", string.Join(", ", page.Fills.Select(fill => Rounded(fill.Area))), "the boxes");
        Equal("a1 20 20, a2 20 30, a3 20 40, b1 95 25, c1 160 40", string.Join(", ", page.Texts.Select(text => FormattableString.Invariant($"{text.Shown} {text.X:0.##} {text.TopOfLine(10):0.##}"))), "the texts");
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void TheSpacesAreAsForATable()
    {
        var doc = new Document();
        var section = Page(doc);
        Lines(section, "above", 1);
        var side = section.AddSideBySide();
        Lines(side.AddBox(), "in", 1);
        Lines(section, "beneath", 1);
        Equal("20 34 54", string.Join(' ', Pages(doc)[0].Texts.Select(text => Math.Round(text.TopOfLine(10), 2))), "tops");
        (side.SpaceBefore, side.SpaceAfter) = (0, 1);
        Equal("20 30 41", string.Join(' ', Pages(doc)[0].Texts.Select(text => Math.Round(text.TopOfLine(10), 2))), "tops");
    }

    /// <summary>Each box is a group, read to its end over all pages before the next one, whichever of them comes first on a page.</summary>
    [Fact]
    public static void ABoxIsReadToItsEndBeforeTheNext()
    {
        var doc = new Document();
        var section = Page(doc, height: 30);
        var side = section.AddSideBySide();
        Lines(side.AddBox(), "a", 4);
        Lines(side.AddBox(), "b", 5);
        side.AddBox();
        side.AddBox().AddHeading("H", 2);
        Lines(section, "end", 1);
        var pdf = Read(doc);
        Equal(3, pdf.Pages.Count, "pages");
        Equal("Document[Div[P[\"a1\"] P[\"a2\"] P[\"a3\"] P[\"a4\"]] Div[P[\"b1\"] P[\"b2\"] P[\"b3\"] P[\"b4\"] P[\"b5\"]] Div[H2[\"H\"]] P[\"end1\"]]", TagTree.Of(pdf), "tags");
    }

    [Fact]
    public static void TheFirstBoxIsReadFirstAlsoWhereItsContentStartsOnTheNextPage()
    {
        var doc = new Document();
        var side = Page(doc, height: 40).AddSideBySide();
        var first = side.AddBox();
        first.AddSpacer(35);
        Lines(first, "a", 1);
        Lines(side.AddBox(), "b", 6);
        var pdf = Read(doc);
        Equal("b1", PageContent.Of(pdf.Pages[0]).Texts[0].Shown, "the first text of the file");
        Assert.StartsWith("Document[Div[P[\"a1\"]] Div[P[\"b1\"]", TagTree.Of(pdf));
    }

    [Fact]
    public static void WhatFitsOnAPageMovesThereWhole()
    {
        var doc = new Document();
        var section = Page(doc, height: 100);
        Lines(section, "above", 5);
        var side = section.AddSideBySide();
        Lines(side.AddBox(), "a", 6);
        Lines(side.AddBox(), "b", 1);
        Equal("above1 above2 above3 above4 above5 / a1 a2 a3 a4 a5 a6 b1", string.Join(" / ", Pages(doc).Select(page => page.AllText)), "the pages");
    }

    /// <summary>Every part of a divided box has its padding above and beneath, and one that has ended has no frame on the next page.</summary>
    [Fact]
    public static void ADividedBoxHasItsPaddingInEachPart()
    {
        var doc = new Document();
        var side = Page(doc, height: 60).AddSideBySide();
        var (first, second) = (side.AddBox(), side.AddBox());
        foreach (var box in new[] { first, second }) (box.Padding, box.Background, box.Border) = (12, PdfColor.FromGray(0.9), PdfPen.Black());
        Lines(first, "a", 7);
        Lines(second, "b", 5);
        var pages = Pages(doc);
        Equal("a1 a2 a3 b1 b2 b3 / a4 a5 a6 b4 b5 / a7", string.Join(" / ", pages.Select(page => page.AllText)), "the pages");
        Equal("2 2 1", string.Join(' ', pages.Select(page => page.Fills.Count)), "backgrounds");
        Equal("8 8 4", string.Join(' ', pages.Select(page => page.Lines.Count)), "lines");
        foreach (var page in pages)
        {
            Near(32, page.Texts[0].TopOfLine(10), "the first line");
            Near(page.Texts.Where(text => text.Shown[0] == 'a').Max(text => text.TopOfLine(10)) + 10 + 12, page.Fills[0].Area.Bottom, "the bottom of the box");
        }
    }

    /// <summary>A bar of color without content is as long as what is beside it.</summary>
    [Fact]
    public static void ABoxThatHoldsNothingGoesOnBesideTheOthers()
    {
        var doc = new Document();
        var side = Page(doc, height: 60).AddSideBySide();
        side.AddBox(width: 4).Background = PdfColor.Black;
        Lines(side.AddBox(), "a", 8);
        Equal("20 20 4 60, 20 20 4 20", string.Join(", ", Pages(doc).Select(page => Rounded(Assert.Single(page.Fills).Area))), "the bars");
        Equal(1, Regex.Count(TagTree.Of(Read(doc)), "Div"), "tags of boxes");
    }

    [Fact]
    public static void BoxesCanStandWhereverContentCan()
    {
        var doc = new Document();
        var section = Page(doc);
        void Fill(BlockContainer into, string name)
        {
            var side = into.AddSideBySide();
            side.AddBox().AddParagraph(name + "1");
            side.AddBox().AddParagraph(name + "2");
        }
        Fill(section.Header, "h");
        Fill(section.Footer, "f");
        Fill(section.AddTable().AddRow().AddCell(), "c");
        Fill(section.AddTextFrame(0, 100, 150).Content, "t");
        Fill(section.AddSideBySide().AddBox(), "b");
        var pdf = Read(doc);
        // What a header and a footer hold is not read.
        Equal("Document[Table[TR[TD[Div[P[\"c1\"]] Div[P[\"c2\"]]]]] Div[P[\"t1\"]] Div[P[\"t2\"]] Div[Div[P[\"b1\"]] Div[P[\"b2\"]]]]", TagTree.Of(pdf), "tags");
        Equal("b1 b2 c1 c2 f1 f2 h1 h2 t1 t2", string.Join(' ', PageContent.Of(pdf.Pages[0]).Texts.Select(text => text.Shown).Order()), "texts");
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void HeadingsNotesLinksFieldsAndPageNumbersInABoxWork()
    {
        var doc = new Document { Title = "T", Language = "en-US", PdfUA = PdfUALevel.UA1 };
        var section = Page(doc, height: 300);
        section.AddTableOfContents();
        section.AddPageBreak();
        section.AddHeading("One", 1);
        var side = section.AddSideBySide();
        var (left, right) = (side.AddBox(), side.AddBox());
        left.AddHeading("Two", 2);
        left.AddParagraph("noted").AddFootnote("The note");
        right.AddParagraph().AddLink("link", "https://example.com");
        right.AddParagraph("on ").AddPageNumber();
        right.AddParagraph("Name: ").AddTextField("name", width: 40);
        var pdf = Read(doc);
        var pages = pdf.Pages.Select(PageContent.Of).ToList();
        Assert.Contains("Two", pages[0].AllText);
        Assert.Contains("The note", pages[1].AllText);
        Assert.Contains("on 2", string.Concat(pages[1].Texts.Select(text => text.Value)));
        Equal(1, pdf.Form!.Fields.Count, "fields");
        Assert.Contains("Link[\"link\" @2]", TagTree.Of(pdf));
        Assert.Empty(doc.Warnings);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(60.0)]
    public static void AWarningNamesThePaddingThatTakesTheRoom(double? width)
    {
        var doc = new Document();
        var side = Page(doc, height: 200).AddSideBySide();
        side.AddBox().AddParagraph("Words");
        var second = side.AddBox();
        (second.Width, second.Padding) = (width, 50);
        second.AddParagraph("more");
        TestOutput.Record(doc.Render().ToArray());
        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.ColumnWithoutRoom, warning.Kind);
        Assert.Same(side, warning.Source);
        Assert.StartsWith($"Box 2 of a row in the text of a section on page 1, the one that begins \"Words\", is {width ?? 94:0} points wide, and its padding of 50 points on each side leaves its content no room", warning.Message);
        Assert.EndsWith("Give the box a smaller Padding, or more width.", warning.Message);
    }

    [Fact]
    public static void RandomBoxesCanBeLaidOut()
    {
        var image = PdfImage.FromFile(Asset("logo.png"));
        for (int i = 0; i < 16; i++)
        {
            var doc = new Document { Tagged = i % 2 == 0 };
            for (int k = 0; k < 4; k++) doc.AddSection();
            RandomDocuments.AddBoxes(doc, new Random(i), image);
            byte[] file = doc.Render().ToArray();
            if (i % 5 == 0) TestOutput.Record(file);
            Assert.NotEmpty(doc.ToRtf());
        }
    }

    /// <summary>A warning says "box", and names what the program has made: the table that lays the boxes out is not known to it.</summary>
    [Theory]
    [InlineData(LayoutWarningKind.TableMadeNarrower, "The boxes of a row in the text of a section on page 1, the one that begins \"Words\", are 412 points wide together, with the gaps between them, and there is room for 200, so each was made narrower, to 48.54 % of its width.")]
    [InlineData(LayoutWarningKind.ColumnWithoutRoom, "Box 2 of a row in the text of a section on page 1, the one that begins \"Words\", has no width, and the boxes that have one, with the gaps, leave it 0 of the 200 points there are, which is too little for its content: the content runs over the edge of the box.")]
    [InlineData(LayoutWarningKind.ColumnTooNarrow, "\"1234567890\" in box 2 of a row in the text of a section on page 1, the one that begins \"Words\", is wider than the box has room for, so it was cut in two after \"")]
    [InlineData(LayoutWarningKind.RowTallerThanPage, "The row of boxes in the text of a section on page 1, the one that begins \"Words more\", has text beneath the bottom edge of the paper: the page has room for ")]
    public static void AWarningNamesTheBoxes(LayoutWarningKind kind, string starts)
    {
        var doc = new Document();
        var section = Page(doc, height: kind == LayoutWarningKind.RowTallerThanPage ? 5 : 200);
        if (kind == LayoutWarningKind.RowTallerThanPage) section.PageSetup.Margins = new Margins(20, 20, 0, 20);
        var side = section.AddSideBySide();
        var first = side.AddBox();
        var second = side.AddBox();
        first.AddParagraph("Words");
        second.AddParagraph(kind == LayoutWarningKind.ColumnTooNarrow ? "1234567890" : "more");
        if (kind == LayoutWarningKind.TableMadeNarrower) first.Width = second.Width = 200;
        if (kind == LayoutWarningKind.ColumnWithoutRoom) first.Width = 188;
        if (kind == LayoutWarningKind.ColumnTooNarrow) (second.Width, second.Padding) = (40, 5);
        if (kind == LayoutWarningKind.RowTallerThanPage) first.Padding = second.Padding = 28;
        TestOutput.Record(doc.Render().ToArray());
        var warning = doc.Warnings.First(warning => warning.Kind == kind);
        True(warning.Message.StartsWith(starts, StringComparison.Ordinal), warning.Message);
        Assert.Same(side, warning.Source);
        Assert.All(doc.Warnings, warning => Assert.DoesNotMatch("table|column|cell", warning.Message));
        if (kind != LayoutWarningKind.ColumnTooNarrow) return;
        // The width it names is enough.
        second.Width = double.Parse(Regex.Match(warning.Message, @"([\d.]+) points have room").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        TestOutput.Record(doc.Render().ToArray());
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void WhatIsInABoxIsNamedAsInABox()
    {
        var doc = new Document();
        var box = Page(doc).AddSideBySide().AddBox();
        var frame = box.AddTextFrame(0, 0, 50);
        frame.Height = 1;
        frame.AddParagraph("low");
        var inner = box.AddTable();
        inner.AddColumn(900);
        inner.AddRow("a");
        TestOutput.Record(doc.Render().ToArray());
        Assert.Contains(doc.Warnings, warning => warning.Message.StartsWith("A text frame in a box on page 1", StringComparison.Ordinal));
        Assert.Contains(doc.Warnings, warning => warning.Message.StartsWith("The columns of a table in a box on page 1", StringComparison.Ordinal));
        box.AddTable().AddCarriedForwardRow("sum");
        Assert.Contains("a brought forward row and is in a box. ", Assert.Throws<InvalidOperationException>(doc.Render).Message);
    }

    [Fact]
    public static void BoxesThatHoldThemselvesAreRefused()
    {
        var doc = new Document();
        var side = Page(doc).AddSideBySide();
        side.AddBox().Blocks.Add(side);
        string message = Assert.Throws<InvalidOperationException>(doc.Render).Message;
        Equal(message, Assert.Throws<InvalidOperationException>(() => doc.ToRtf()).Message, "RTF");
        Assert.Contains("row of boxes", message);
        side.Boxes[0].Blocks.Clear();
        side.Boxes.Add(null!);
        Assert.Contains("Box 2 of a row of boxes", Assert.Throws<InvalidOperationException>(doc.Render).Message);
    }

    [Fact]
    public static void NoBoxesAreNothingAndTooManyAreRefused()
    {
        var doc = new Document();
        var side = Page(doc).AddSideBySide();
        Assert.Empty(Pages(doc)[0].Texts);
        Assert.DoesNotContain("\\trowd", doc.ToRtf());
        side.Gap = 0;
        for (int i = 0; i < 501; i++) side.AddBox();
        Equal("A row of boxes has 501 boxes, and it can have 500 at most.", Assert.Throws<InvalidOperationException>(doc.Render).Message, "message");
        side.Boxes.RemoveAt(500);
        doc.Render();
    }

    [Fact]
    public static void AnRtfFileHasThemAsARowWithoutLines()
    {
        var doc = new Document();
        var side = Page(doc).AddSideBySide();
        side.Gap = 10;
        side.AddBox().AddParagraph("left");
        var right = side.AddBox(width: 90);
        (right.Padding, right.Background) = (6, PdfColor.FromRgb(1, 2, 3));
        right.AddHeading("right", 1).Bookmark = "here";
        var ends = right.AddParagraph("a").AddTab().AddText("b").AddInternalLink("to", "here");
        ends.TabStops.Add(TabStop.RightEdge());
        string rtf = doc.ToRtf();
        Equal("2000 2200 4000", string.Join(' ', Regex.Matches(rtf, @"\\cellx(\d+)").Select(match => match.Groups[1].Value)), "the edges");
        Equal(4, Regex.Count(rtf, @"\\clpad[ltrb]120\\clpadf[ltrb]3"), "the padding of the box");
        Equal(1, Regex.Count(rtf, @"\\clcbpat"), "backgrounds");
        Assert.DoesNotContain("\\clbrdr", rtf);
        Assert.Contains("\\tqr\\tx1560", rtf);   // 90 points less the padding on both sides
        Assert.Contains("{\\*\\bkmkstart " + Regex.Match(rtf, @"HYPERLINK \\\\l ""([^""]+)""").Groups[1].Value + "}", rtf);
        Assert.Matches(@"(?s) left\}.*\\cell.*\\cell.* right\}.*\\cell.*\\row", rtf);
    }

    /// <summary>
    /// Boxes of one padding are drawn as a table without lines with the same content and that padding in its cells is, on every page. All of the content is there
    /// once, and what is in a box with a color is inside its padding.
    /// </summary>
    [Fact]
    public static void RandomBoxesAreLaidOutAsATableIs()
    {
        var logo = PdfImage.FromFile(Asset("logo.png"));
        int divided = 0;
        for (int number = 0, cases = LongRun.Cases(2000); number < cases; number++)
        {
            var r = new Random(number);
            double height = r.Next(2) == 0 ? 8 + r.Next(80) : 60 + r.Next(300), gap = r.Next(3) * 6, padding = r.Next(4) == 0 ? 0 : 1 + r.Next(8);
            int above = r.Next(8), count = 1 + r.Next(4);
            var given = Enumerable.Range(0, count).Select(box => (Lines: r.Next(4) == 0 ? r.Next(60) : r.Next(8), Width: box == 0 && r.Next(2) == 0 ? 25 + r.Next(r.Next(4) == 0 ? 220 : 50) : (double?)null, Place: (VerticalAlignment)r.Next(3), Seed: r.Next())).ToList();

            // A box ends above the margin also beneath a picture, or paragraphs that are kept together, as high as the page. A cell of a table runs over by its
            // padding there, so with a padding these are not compared.
            bool asATable = true;
            void Fill(BlockContainer into, int box)
            {
                var of = new Random(given[box].Seed);
                if (of.Next(6) == 0) into.AddSpacer(of.Next(200));
                if (of.Next(6) == 0) into.AddImage(logo, 5 + of.Next(20), "Logo");
                if (of.Next(8) == 0)
                {
                    into.AddImage(logo, 400, "Logo");
                    asATable &= padding == 0;
                }
                Lines(into, "abcd"[box].ToString(), given[box].Lines);
                if (of.Next(4) == 0)
                {
                    foreach (var line in into.Blocks.OfType<Paragraph>()) line.KeepWithNext = of.Next(4) == 0;
                    asATable &= padding == 0;
                }
                if (of.Next(4) == 0)
                {
                    var inner = into.AddTable();
                    inner.CellPadding = 1;
                    for (int row = of.Next(12); row > 0; row--)
                    {
                        var added = inner.AddRow("i");
                        (added.Background, added.KeepWithNext) = (PdfColor.Black, of.Next(3) == 0);
                        if (of.Next(6) == 0) Lines(added[0], "i", of.Next(30));
                    }
                }
                Lines(into, "z", 1);
                if (of.Next(4) == 0) into.AddSpacer(of.Next(60));
            }
            (List<PageContent> Pages, string Warnings) With(Action<Section> add)
            {
                var doc = new Document { Tagged = false, FontSize = 4 };
                var section = Page(doc, height);
                Lines(section, "above", above);
                add(section);
                Lines(section, "beneath", 1);
                var pages = Pages(doc);
                return (pages, string.Join(' ', doc.Warnings.Select(warning => (warning.Kind, warning.PageNumber))));
            }
            string Shown(List<PageContent> pages) => string.Join('|', pages.Select(page => string.Join(' ', page.Texts.Select(text => $"{text.Shown} {text.X:0.##} {text.Y:0.##}")) + ";"
                + string.Join(' ', page.Pictures.Select(picture => Rounded(picture.Area))) + ";" + string.Join(' ', page.Fills.Where(fill => fill.Color == PdfColor.Black).Select(fill => Rounded(fill.Area)))));

            var table = With(section =>
            {
                var t = section.AddTable();
                (t.Border, t.CellPadding) = (null, padding);
                var row = t.AddRow();
                for (int i = 0; i < count; i++)
                {
                    if (i > 0) { t.AddColumn(gap); row.AddCell(); }
                    t.AddColumn(given[i].Width);
                    var cell = row.AddCell();
                    cell.VerticalAlignment = given[i].Place;
                    Fill(cell, i);
                }
            });
            var (pages, warnings) = With(section =>
            {
                var side = section.AddSideBySide();
                side.Gap = gap;
                for (int i = 0; i < count; i++)
                {
                    var box = side.AddBox(given[i].Width);
                    (box.Padding, box.VerticalAlignment, box.Background) = (padding, given[i].Place, PdfColor.FromGray(0.9));
                    Fill(box, i);
                }
            });
            if (asATable) Equal(Shown(table.Pages), Shown(pages), $"document {number}, as a table;");
            if (asATable) Equal(table.Warnings, warnings, $"document {number}, warnings as for a table;");

            divided += pages.Count > 1 ? 1 : 0;
            if (warnings.Length > 0) continue;   // words are cut in two
            var texts = pages.SelectMany(page => page.Texts.Select(text => text.Shown)).ToList();
            for (int i = 0; i < count; i++)
                Equal(string.Join(' ', Enumerable.Range(1, given[i].Lines).Select(line => "abcd"[i].ToString() + line)), string.Join(' ', texts.Where(text => Regex.IsMatch(text, $"^{"abcd"[i]}[0-9]"))), $"document {number}, box {i + 1};");
            Equal(count, texts.Count(text => text == "z1"), $"document {number}, last lines");
            foreach (var page in pages)
                foreach (var fill in page.Fills.Where(fill => fill.Color != PdfColor.Black))
                {
                    var within = page.Texts.Where(text => text.X >= fill.Area.X && text.X < fill.Area.Right && Regex.IsMatch(text.Shown, "^[abcdz][0-9]")).ToList();
                    True(within.TrueForAll(text => text.TopOfLine(10) >= fill.Area.Y + padding - 0.01 && text.TopOfLine(10) + 10 <= fill.Area.Bottom - padding + 0.01), $"document {number}: a text in the padding of its box");
                    True(height < 100 || fill.Area.Bottom <= height + 20.01, $"document {number}: a box beneath the page");
                }
        }
        True(divided > LongRun.Cases(2000) / 5, $"{divided} documents of several pages");
    }
}

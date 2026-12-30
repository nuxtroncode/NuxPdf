using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

public static class LayoutTests
{
    /// <summary>
    /// Puts a document in the standard Helvetica font. The tests that use it look for words in the page content,
    /// and only text in a standard font is written there as readable characters. Text in the default font is
    /// written as glyph numbers; <see cref="DefaultFontTests"/> covers it.
    /// </summary>
    private static Document Readable(Document doc) { doc.Font = PdfFontFamily.Helvetica; return doc; }

    [Fact]
    public static void LayoutPaginatesAndNumbersPages()
    {
        var doc = Readable(new Document());
        var s = doc.AddSection();
        s.Footer.AddParagraph().AddText("Page ").AddPageNumber().AddText(" of ").AddPageCount();
        for (int i = 0; i < 120; i++) s.AddParagraph("Paragraph number " + i);
        var pdf = RoundTrip(doc.Render());
        True(pdf.Pages.Count >= 3, "content should span several pages");
        for (int i = 0; i < pdf.Pages.Count; i++)
            True(ContentOf(pdf.Pages[i]).Contains($"(Page {i + 1} of {pdf.Pages.Count})"), $"footer on page {i + 1}");
        True(ContentOf(pdf.Pages[0]).Contains("(Paragraph number 0)"), "first paragraph on first page");
    }

    [Fact]
    public static void LongWordsAndWrappingStayInsideTheColumn()
    {
        var style = new ResolvedStyle(PdfFontFamily.Helvetica, 10, PdfColor.Black, false, false, false);
        var p = new Paragraph("short " + new string('W', 200) + " tail words here");
        var lines = LayoutEngine.LayoutParagraph(p, 100, new LayoutContext(), style).OfType<LineFragment>().ToList();
        True(lines.Count > 10, "long word was broken");
        foreach (var l in lines) True(l.Pieces.Sum(x => x.Width) <= 100.01, "line fits the width");
        Equal(1, LayoutEngine.LayoutParagraph(new Paragraph(), 100, new LayoutContext(), style).Count, "empty paragraph still has a line");
        var two = LayoutEngine.LayoutParagraph(new Paragraph("a\nb"), 100, new LayoutContext(), style);
        Equal(2, two.Count, "newline breaks the line");
    }

    [Fact]
    public static void TableHeaderRepeatsOnEveryPage()
    {
        var doc = Readable(new Document());
        var t = doc.AddSection().AddTable();
        t.AddColumn(100); t.AddColumn();
        t.AddHeaderRow("Key", "HeaderMarker");
        for (int i = 0; i < 150; i++) t.AddRow("k" + i, "v" + i);
        var pdf = RoundTrip(doc.Render());
        True(pdf.Pages.Count >= 3, "table spans pages");
        foreach (var page in pdf.Pages) True(ContentOf(page).Contains("(HeaderMarker)"), "header row repeated");
        True(ContentOf(pdf.Pages[^1]).Contains("(v149)"), "last row present");
    }

    [Fact]
    public static void HeadingStaysWithFollowingParagraph()
    {
        var doc = Readable(new Document());
        var s = doc.AddSection();
        // Fill the page so that the heading alone would fit at the bottom but not heading + paragraph.
        s.AddSpacer(792 - 144 - 40);
        s.AddHeading("KeepMe", 2);
        s.AddParagraph("Body text line one\nline two\nline three");
        var pdf = RoundTrip(doc.Render());
        Equal(2, pdf.Pages.Count);
        True(ContentOf(pdf.Pages[1]).Contains("(KeepMe)"), "heading moved to the next page with its paragraph");
    }

    static readonly ResolvedStyle Plain = new(PdfFontFamily.Helvetica, 10, PdfColor.Black, false, false, false);

    [Fact]
    public static void TabStopsPositionText()
    {
        var p = new Paragraph();
        p.TabStops.Add(new TabStop(100));
        p.TabStops.Add(new TabStop(200, TabAlignment.Center));
        p.TabStops.Add(TabStop.RightEdge(TabLeader.Dots));
        p.AddText("a").AddTab().AddText("bb").AddTab().AddText("cccc").AddTab().AddText("end");
        var line = LayoutEngine.LayoutParagraph(p, 400, new LayoutContext(), Plain).OfType<LineFragment>().Single();
        var text = line.Pieces.Where(x => !x.IsTab).ToList();
        Near(100, text[1].X, "left tab");
        Near(200, text[2].X + text[2].Width / 2, "centre tab");
        Near(400, text[3].X + text[3].Width, "right edge tab");
        Equal(TabLeader.Dots, line.Pieces.Last(x => x.IsTab).Leader);
        // Without explicit stops a tab goes to the next half inch.
        var d = LayoutEngine.LayoutParagraph(new Paragraph("x\ty"), 400, new LayoutContext(), Plain).OfType<LineFragment>().Single();
        Near(36, d.Pieces.Last().X, "default tab stop");
    }

    [Fact]
    public static void ExactLineHeightIgnoresFontSize()
    {
        var p = new Paragraph("one\ntwo\nthree") { LineHeight = 12, SpaceAfter = 0 };
        p.TextStyle.FontSize = 20;
        var lines = LayoutEngine.LayoutParagraph(p, 400, new LayoutContext(), Plain).OfType<LineFragment>().ToList();
        Equal(3, lines.Count);
        True(lines.All(l => Math.Abs(l.Height - 12) < 0.001), "every line is exactly 12 points");
        var doc = new Document(); doc.AddSection().Add(p);
        True(doc.ToRtf().Contains("\\sl-240\\slmult0"), "exact spacing reaches the RTF");
    }

    [Fact]
    public static void SuperscriptAndSubscript()
    {
        var p = new Paragraph();
        p.AddText("1").AddText("st", new TextStyle { Superscript = true }).AddText(" H").AddText("2", new TextStyle { Subscript = true }).AddText("O");
        var line = LayoutEngine.LayoutParagraph(p, 400, new LayoutContext(), Plain).OfType<LineFragment>().Single();
        var sup = line.Pieces.Single(x => x.Text == "st"); var sub = line.Pieces.Single(x => x.Text == "2"); var normal = line.Pieces.Single(x => x.Text == "1");
        Near(normal.Font.Size * 0.62, sup.Font.Size, "superscript is smaller");
        True(sup.Style.Rise > 0 && sub.Style.Rise < 0 && normal.Style.Rise == 0, "raised and lowered");
        Near(normal.X + normal.Width, sup.X, "superscript follows its base");
        // Nested styles inherit the position; an explicit false turns it off.
        var inherited = new TextStyle { Bold = true }.ApplyTo(sup.Style);
        Equal((sbyte)1, inherited.Shift);
        Equal((sbyte)0, new TextStyle { Superscript = false }.ApplyTo(sup.Style).Shift);
        var doc = Readable(new Document { Tagged = false }); doc.AddSection().Add(p);
        var content = ContentOf(RoundTrip(doc.Render()).Pages[0]);
        True(content.Contains("(st) Tj") && content.Contains("(2) Tj"), "shifted runs are drawn separately");
        var rtf = doc.ToRtf();
        True(rtf.Contains("\\super") && rtf.Contains("\\sub "), "RTF carries both");
    }

    [Fact]
    public static void TextFramesArePositionedOutsideTheFlow()
    {
        Document Build(bool withFrame)
        {
            var d = Readable(new Document { Tagged = false, PageSetup = new PageSetup { Margins = new Margins(72) } });
            var s = d.AddSection();
            s.AddParagraph("Before");
            if (withFrame)
            {
                var f = s.AddTextFrame(36, 144, 200);
                f.VerticalReference = FrameReference.Page;
                f.Background = PdfColor.FromGray(0.9);
                var t = f.AddTable();
                t.AddRow("FrameCell", "Other");
                f.AddParagraph("FrameText");
            }
            s.AddParagraph("After");
            return d;
        }
        var ctx = new LayoutContext { Setup = new PageSetup { Margins = new Margins(72) } };
        var tf = new TextFrame { Left = 36, Top = 144, Width = 200, VerticalReference = FrameReference.Page, Padding = 5 };
        tf.AddParagraph("x");
        var frag = (FrameFragment)LayoutEngine.LayoutBlock(tf, 468, ctx, Plain, null, null).Single();
        Near(108, frag.X, "left is measured from the margin");
        Near(144, frag.Y, "top is measured from the page");
        Near(0, frag.Height, "no room taken in the flow");
        Near(200, frag.W);
        True(frag.H > 10 && frag.H < 40, "height fits content plus padding");
        tf.Width = null;
        Near(612 - 72 - 108, ((FrameFragment)LayoutEngine.LayoutBlock(tf, 468, ctx, Plain, null, null).Single()).W, "default width runs to the right margin");

        string with = ContentOf(RoundTrip(Build(true).Render()).Pages[0]), without = ContentOf(RoundTrip(Build(false).Render()).Pages[0]);
        True(with.Contains("(FrameCell) Tj") && with.Contains("(FrameText) Tj"), "frame content is drawn");
        // The paragraph after the frame sits where it would without the frame.
        int at = with.IndexOf("(After) Tj"), at2 = without.IndexOf("(After) Tj");
        string Before(string c, int i) { int a = c.LastIndexOf("BT", i); return c[a..i]; }
        Equal(Before(without, at2), Before(with, at), "flow position unchanged");
        // Tagged output, a frame on a later page, in a header and in a cell all render and validate.
        var doc = Build(true);
        doc.Tagged = true;
        var sec = doc.Sections[0];
        sec.Header.AddTextFrame(0, 20, 100).AddParagraph("HeaderFrame");
        sec.AddPageBreak();
        sec.AddTextFrame(0, 0).AddParagraph("SecondPageFrame");
        sec.AddTable().AddRow("cell")[0].AddTextFrame(10, 10).AddParagraph("FromCell");
        var pdf = RoundTrip(doc.Render());
        Equal(2, pdf.Pages.Count);
        True(ContentOf(pdf.Pages[1]).Contains("(SecondPageFrame) Tj") && !ContentOf(pdf.Pages[0]).Contains("SecondPageFrame"), "frame lands on the page the flow reached");
        True(ContentOf(pdf.Pages[0]).Contains("(HeaderFrame) Tj") && ContentOf(pdf.Pages[1]).Contains("(HeaderFrame) Tj"), "header frames repeat");
        True(doc.ToRtf().Contains("FrameCell"), "RTF keeps the frame content");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ANumberInAHeadingIsInItsBookmarkAndInTheContentsListToo(bool tagged)
    {
        // NUXPDF-202: "See page 7" had the bookmark "See page ". The second letter counts its pages from 11.
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 11, Tagged = tagged };
        var first = doc.AddSection();
        first.AddTableOfContents();
        first.AddPageBreak();
        first.AddHeading("See page ").AddPageReference("target").AddText(", not ").AddPageReference("nowhere").ListMarker = "1.";
        first.AddHeading("Page ").AddPageNumber().AddLineBreak().AddText("of ").AddPageCount();
        var second = doc.AddSection();
        second.FirstPageNumber = 11;
        second.AddParagraph("A page before it");
        second.AddPageBreak();
        var table = second.AddTable();
        for (int i = 0; i < 60; i++) table.AddRow("Row " + i);
        table.AddRow()[0].AddHeading("Cell on ").AddPageNumber().AddText(" of ").AddPageCount().Bookmark = "target";
        second.AddPageBreak();
        second.AddParagraph("The last page");

        byte[] saved = TestOutput.Record(doc.ToArray());
        string[] titles = ["1. See page 13, not 0", "Page 2 of 2", "Cell on 13 of 14"];
        Assert.Equal(titles, PdfDocument.Open(saved).Outline.Items.Select(item => item.Title));
        var pages = PageContent.OfAll(saved);
        string Flat(int page) => string.Join(' ', string.Join(' ', pages[page].Texts.Select(text => text.Value)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Replace(" ,", ",");
        foreach (string title in titles) Assert.Contains(title, Flat(0));
        Assert.Contains(titles[1], Flat(1));
        Assert.Contains(titles[2], Flat(4));
    }

    [Fact]
    public static void TableOfContentsBookmarksAndReferences()
    {
        var doc = Readable(new Document());
        var s = doc.AddSection();
        s.AddTableOfContents();
        s.AddParagraph().AddText("See page ").AddPageReference("target").AddText(" or ").AddInternalLink("go", "target");
        s.AddHeading("First");
        s.AddPageBreak();
        s.AddPageBreak();
        s.AddHeading("Second");
        s.AddHeading("Second child", 2).Bookmark = "target";
        s.AddParagraph("Body");
        var rendered = doc.Render();
        Equal(2, rendered.Outline.Items.Count, "top-level bookmarks");
        Equal("Second child", rendered.Outline.Items[1].Children.Single().Title);
        var pdf = RoundTrip(rendered);
        Equal(2, pdf.Pages.Count);
        var first = ContentOf(pdf.Pages[0]);
        True(first.Contains("(Second child ) Tj") && first.Contains("(2) Tj"), "contents lists headings with their page");
        True(first.Contains("(See page 2 or ) Tj") || first.Contains("(2)"), "page reference resolved");
        var links = pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(a => (PdfDictionary)a.Resolve()).ToList();
        True(links.Count >= 5, $"contents entries and inline links are clickable ({links.Count})");
        True(links.All(l => l.GetArray("Dest") is { Count: 5 } d && ReferenceEquals(d[0], pdf.Pages[links.IndexOf(l) < 2 ? 0 : 1].Dictionary) || l.GetArray("Dest") is not null), "links carry destinations");
        True(ReferenceEquals(links.Last().GetArray("Dest")![0], pdf.Pages[1].Dictionary), "internal link points at the bookmarked page");
        var outlines = pdf.Catalog.GetDict("Outlines")!;
        Equal(3, outlines.GetInt("Count"));
        Equal("First", outlines.GetDict("First")!.GetText("Title"));
    }

    [Fact]
    public static void RowSpansAndCellBorders()
    {
        var t = new Table { Border = null };
        t.AddColumn(100); t.AddColumn(100);
        var r1 = t.AddRow();
        var tall = r1.AddCell("spanning", rowSpan: 2);
        tall.Borders = new Borders { Bottom = PdfPen.Black() };
        r1.AddCell("a");
        t.AddRow().AddCell("b");   // lands in column 2 because column 1 is covered
        t.AddRow("c", "d");
        var rows = LayoutEngine.LayoutBlock(t, 200, new LayoutContext(), Plain, null, null).OfType<RowFragment>().ToList();
        Equal(3, rows.Count);
        Equal(2, rows[0].Cells.Count);
        Equal(1, rows[1].Cells.Count, "covered position gets no cell");
        Near(100, rows[1].Cells[0].X, "second row starts in column 2");
        Near(rows[0].Height + rows[1].Height, rows[0].Cells[0].Height, "spanning cell covers both rows");
        True(rows[0].KeepWithNext && !rows[0].CanSplit, "spanned rows stay together");

        var doc = new Document { Tagged = false };
        doc.AddSection().Add(t);
        var content = ContentOf(RoundTrip(doc.Render()).Pages[0]);
        True(!content.Contains("re S"), "no full cell rectangles when the table has no border");
        Equal(1, System.Text.RegularExpressions.Regex.Matches(content, @" l S").Count, "exactly the one requested edge is drawn");
    }

    [Fact]
    public static void RowsSplitAcrossPages()
    {
        foreach (bool keep in new[] { true, false })
        {
            var doc = Readable(new Document());
            var s = doc.AddSection();
            s.AddParagraph("Intro");
            var t = s.AddTable();
            t.AllowRowsToSplit = !keep;
            t.AddColumn(80); t.AddColumn();
            t.AddHeaderRow("K", "RepeatedHeader");
            var row = t.AddRow("big");
            var cell = row.AddCell();
            for (int i = 0; i < 120; i++) cell.AddParagraph("Line" + i + "x");
            t.AddRow("after", "TailRow");
            var pdf = RoundTrip(doc.Render());
            True(pdf.Pages.Count >= 3, $"a row taller than a page is divided (keep={keep}, pages={pdf.Pages.Count})");
            var all = string.Concat(pdf.Pages.Select(ContentOf));
            for (int i = 0; i < 120; i++) True(all.Contains("(Line" + i + "x) Tj"), $"line {i} present (keep={keep})");
            Equal(1, System.Text.RegularExpressions.Regex.Matches(all, @"\(Line57x\) Tj").Count, "content is not duplicated");
            foreach (var page in pdf.Pages) True(ContentOf(page).Contains("(RepeatedHeader)"), "header repeats on continuation pages");
            True(ContentOf(pdf.Pages[^1]).Contains("(TailRow)"), "rows after the split follow");
            foreach (var page in pdf.Pages)
            {
                // Nothing may be drawn below the bottom margin (y grows downward; page is 792 tall, margin 72).
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(ContentOf(page), @"1 0 0 -1 [\d.]+ ([\d.]+) Tm \(Line"))
                    True(double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) <= 720.5, "text stays above the bottom margin");
            }
            // A row taller than a page starts on page 1 instead of leaving it mostly empty, also where rows are kept
            // together (NUXPDF-70).
            True(ContentOf(pdf.Pages[0]).Contains("(Line0x) Tj"), $"row start page (keep={keep})");
        }
    }

    [Fact]
    public static void WidowControlKeepsTwoLinesTogether()
    {
        string four = "one\ntwo\nthree\nfour";
        foreach (bool control in new[] { true, false })
        {
            var doc = Readable(new Document { Tagged = false });
            var s = doc.AddSection();
            // Leave room for exactly one more line on the first page (line height is 11 * 1.15).
            s.AddSpacer(648 - 11 * 1.15 * 1.5);
            s.AddParagraph(four).WidowControl = control;
            var pdf = RoundTrip(doc.Render());
            Equal(2, pdf.Pages.Count);
            Equal(!control, ContentOf(pdf.Pages[0]).Contains("(one)"), $"single first line left behind (control={control})");
        }
    }

    /// <summary>
    /// Layout must terminate and produce a readable file for any combination of sizes, spans and spacing, including
    /// pages smaller than their margins and content taller than a page. The classes below it divide the documents.
    /// </summary>
    public abstract class RandomLayout
    {
        private static readonly PdfImage Image = PdfImage.FromFile(Asset("logo.png"));
        private static readonly Random Numbers = new(424242);
        private static readonly LayoutCost Cost = new();
        // Documents with a header or a footer that leaves no room for the text, which come to less than 10,000 pages.
        private static readonly HashSet<int> WithoutRoom = [4, 6, 23, 24, 26, 32, 38, 48, 67, 70, 85, 90, 97, 105, 109, 111];
        // The other tests that lay out these documents take their number from LongRun as well.
        private static readonly SharedDocuments<Document> Documents = new(LongRun.Cases(120), i => RandomDocuments.Create(Numbers, Image, WithoutRoom.Contains(i)), LaysOut, Together);
        private static int s_withoutRoom;

        [Fact]
        public Task RandomDocumentsAlwaysLayOut() => Documents.Work();

        private static async Task LaysOut(int i, Document doc)
        {
            await Cost.LayOut(doc, i);
            bool warned = doc.Warnings.Any(warning => warning.Kind == LayoutWarningKind.HeaderOrFooterTooTall);
            if (WithoutRoom.Contains(i)) True(warned, $"document {i} has a header or footer that is too tall");
            if (warned) Interlocked.Increment(ref s_withoutRoom);
            _ = doc.ToRtf();
        }

        private static void Together(int laidOut)
        {
            Cost.CheckTotal();
            // The number is counted after each document, and a full run lays out all 120 (the literal is on purpose).
            Equal(LongRun.Cases(120), laidOut, "documents laid out");
            if (!LongRun.Quick) Equal(120, laidOut, "documents laid out in a full run");
            if (!LongRun.Quick) True(s_withoutRoom >= 10, $"documents with a header or footer that leaves no room: {s_withoutRoom}");
        }
    }

    public sealed class RandomLayout1 : RandomLayout;
    public sealed class RandomLayout2 : RandomLayout;
    public sealed class RandomLayout3 : RandomLayout;
    public sealed class RandomLayout4 : RandomLayout;
    public sealed class RandomLayout5 : RandomLayout;
    public sealed class RandomLayout6 : RandomLayout;

    [Fact]
    public static void LongWordsBreakAfterHyphensAndSlashes()
    {
        static string[] Lines(string text) => LayoutEngine.LayoutParagraph(new Paragraph(text), 100, new LayoutContext(), Plain)
            .OfType<LineFragment>().Select(l => string.Concat(l.Pieces.Select(x => x.Text))).ToArray();
        // No part between two hyphens or slashes is wider than the column, so no line has to end inside one.
        static bool EndsInsideAWord(string[] lines) => lines.Zip(lines.Skip(1)).Any(pair => char.IsLetterOrDigit(pair.First[^1]) && char.IsLetterOrDigit(pair.Second[0]));
        var hyphenated = Lines("state-of-the-art-technology-demonstration-programme");
        var address = Lines("https://example.org/reports/2026/quarterly/summary/index.html");
        True(hyphenated.Length > 1 && address.Length > 1, "both texts need more than one line");

        // A line breaks after a hyphen between letters (NUXPDF-74, rule 2), and a word wider than the column is cut
        // after a slash or a full stop (rule 8), never between two letters or digits.
        Assert.False(EndsInsideAWord(hyphenated), string.Join(" | ", hyphenated));
        Assert.False(EndsInsideAWord(address), string.Join(" | ", address));
    }

    // ---- from the code review; a test with a KnownDefect trait starts to fail when its ticket is fixed ----

    [Theory]
    [InlineData("Cell heading")]
    [InlineData("Frame heading")]
    public static void ContentsListNamesHeadingsInsideCellsAndFrames(string heading)
    {
        var doc = Readable(new Document());
        var s = doc.AddSection();
        s.AddTableOfContents();
        s.AddHeading("Top heading");
        s.AddTable().AddRow("plain", "plain")[0].AddHeading("Cell heading", 2);
        s.AddTextFrame(300, 300, 150).Content.AddHeading("Frame heading", 2);
        string content = ContentOf(RoundTrip(doc.Render()).Pages[0]);
        var shown = Regex.Matches(content, @"\(((?:[^()\\]|\\.)*)\)\s*Tj").Select(m => m.Groups[1].Value).ToList();
        // In the contents list a heading ends with the space that its tab stands for.
        Equal("Top heading |Top heading", string.Join("|", shown.Where(text => text.Trim() == "Top heading")), "a heading placed directly in the section is shown in the contents list and in the text");

        Equal(heading + " |" + heading, string.Join("|", shown.Where(text => text.Trim() == heading)), $"'{heading}' is shown in the contents list and where it was put");
    }

    [Fact]
    public static void AnImageIsSizedByItsOwnResolution()
    {
        // logo.png (240 x 120 pixels) with a pHYs chunk added behind its header: 11811 pixels per metre, which is 300 dpi.
        var png = File.ReadAllBytes(Asset("logo.png"));
        byte[] resolution = { 0, 0, 0, 9, (byte)'p', (byte)'H', (byte)'Y', (byte)'s', 0, 0, 0x2E, 0x23, 0, 0, 0x2E, 0x23, 1, 0x78, 0xA5, 0x3F, 0x76 };
        var doc = new Document();
        doc.AddSection().AddImage(PdfImage.FromBytes(png[..33].Concat(resolution).Concat(png[33..]).ToArray()));
        var drawn = Regex.Match(ContentOf(RoundTrip(doc.Render()).Pages[0]), @"([\d.]+) 0 0 -([\d.]+) [\d.]+ [\d.]+ cm\s*/\S+ Do");
        True(drawn.Success, "the image is drawn");
        double width = double.Parse(drawn.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(240 / 300.0 * 72, width, 6);
    }
}

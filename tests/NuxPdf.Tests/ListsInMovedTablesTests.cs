using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-216. Content is laid out a second time where it moves to the next page, and once more for each pass that page
/// numbers take. The tags are those of the layout that is drawn: the same elements with the same text in the same order as
/// where one page holds everything, wherever the pages end. A list that a page break cuts stays one list.
/// </summary>
public static class ListsInMovedTablesTests
{
    private static Document Paper(double height, int before, Action<Document, Section> content)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 10 };
        doc.PageSetup = new PageSetup { Size = new PageSize(340, height), Margins = new Margins(20) };
        var s = doc.AddSection();
        for (int i = 0; i < before; i++) s.AddParagraph("before " + i);
        content(doc, s);
        s.AddParagraph("after");
        return doc;
    }

    /// <summary>The tags without what depends on the pages: where text is divided between them, and the areas of links.</summary>
    private static (string Tags, int Pages) Read(Document doc)
    {
        var pdf = PdfDocument.Open(TestOutput.Record(doc.Render().ToArray()));
        return (Regex.Replace(TagTree.Of(pdf), @" @\d+", "").Replace("\" \"", ""), pdf.Pages.Count);
    }

    private static Table Rows(BlockContainer place, int rows, Action<TableRow, int> cells, bool header = false)
    {
        var t = place.AddTable();
        t.AddColumn(50);
        t.AddColumn();
        t.AddColumn(50);
        if (header) t.AddHeaderRow("H1", "H2", "H3");
        for (int i = 1; i <= rows; i++) cells(t.AddRow(), i);
        return t;
    }

    private static void Bullets(TableRow row, int i)
    {
        row.AddCell("a" + i);
        var c = row.AddCell();
        c.AddBullet("x" + i);
        c.AddBullet("y" + i, 1);
        row.AddCell("z" + i);
    }

    private static void Numbers(TableRow row, int i)
    {
        row.AddCell("a" + i);
        var c = row.AddCell();
        c.AddParagraph("first");
        c.AddNumbered(1, "x" + i);
        c.AddNumbered(2, "y" + i);
        c.AddParagraph("between");
        c.AddNumbered(3, "v" + i);
        row.AddCell("z" + i);
    }

    private static readonly Dictionary<string, Action<Document, Section>> Contents = new()
    {
        ["bullets"] = (_, s) => Rows(s, 4, Bullets),
        ["numbers"] = (_, s) => Rows(s, 3, Numbers),
        ["rows that stay whole"] = (_, s) => Rows(s, 4, Numbers).AllowRowsToSplit = false,
        ["space before"] = (_, s) => Rows(s, 4, Bullets).SpaceBefore = 17,
        ["a header row"] = (_, s) => Rows(s, 6, Bullets, header: true),
        ["a header row with a list"] = (_, s) => { var t = Rows(s, 6, Bullets); t.HeaderRowCount = 1; },
        ["beneath a heading"] = (_, s) => { s.AddHeading("Head"); Rows(s, 4, Bullets, header: true); },
        ["beneath two headings and a rule"] = (_, s) => { s.AddHeading("Head"); s.AddHeading("Second", 2); s.AddHorizontalLine(); Rows(s, 4, Numbers); },
        ["beneath a list that is kept with it"] = (_, s) => { s.AddBullet("one").KeepWithNext = true; s.AddBullet("two").KeepWithNext = true; Rows(s, 4, Bullets); },
        ["rows kept with the next"] = (_, s) => { foreach (var row in Rows(s, 6, Bullets, header: true).Rows.Skip(1)) row.KeepWithNext = true; },
        ["a joined cell with a list"] = (_, s) => Rows(s, 6, (row, i) =>
        {
            if (i % 3 == 1) { var c = row.AddCell("", 1, 3); c.AddBullet("j" + i); c.AddBullet("k" + i); }
            var d = row.AddCell();
            d.AddBullet("x" + i);
            row.AddCell("z" + i);
        }),
        ["a table in a cell"] = (_, s) => Rows(s, 2, (row, i) =>
        {
            row.AddCell("a" + i);
            var c = row.AddCell();
            c.AddBullet("over" + i);
            Rows(c, 2, Bullets, header: true);
            c.AddBullet("under" + i);
            row.AddCell().AddNumbered(i, "z");
        }, header: true),
        ["a text frame in a cell"] = (_, s) => Rows(s, 3, (row, i) =>
        {
            Bullets(row, i);
            var frame = row.Cells[2].AddTextFrame(280, 5, 50);
            frame.Content.AddBullet("f" + i);
            frame.Content.AddBullet("g" + i);
        }),
        ["a text frame with a list and a table"] = (_, s) =>
        {
            s.AddHeading("Head");
            var frame = s.AddTextFrame(100, 5, 200);
            frame.Content.AddBullet("f");
            frame.Content.AddBullet("g");
            Rows(frame.Content, 2, Bullets);
            s.AddBullet("one");
            s.AddBullet("two");
        },
        ["headings, links and pictures in cells"] = (_, s) => Rows(s, 3, (row, i) =>
        {
            row.AddCell().AddImage(PdfImage.FromFile(Asset("logo.png")), 20, "picture " + i);
            var c = row.AddCell();
            c.AddHeading("In " + i, 2);
            c.AddBullet("see ").AddLink("a link that is long enough to go on in the line beneath it", "https://example.org/" + i).AddText(" here");
            c.AddNumbered(1, "numbered").KeepWithNext = true;
            c.AddParagraph("end");
            row.AddCell("z" + i);
        }),
        ["a contents list and references"] = (_, s) =>
        {
            s.AddTableOfContents();
            Rows(s, 3, (row, i) =>
            {
                row.AddCell().AddHeading("In" + i);
                row.AddCell().AddBullet("page ").AddPageReference("end").AddText(" of ").AddPageCount().AddText(", here ").AddPageNumber();
                row.AddCell("z" + i);
            });
            s.AddParagraph("the end").Bookmark = "end";
        },
        ["a list longer than a page"] = (_, s) =>
        {
            s.AddHeading("Head");
            for (int i = 1; i <= 14; i++) s.AddNumbered(i, "point " + i + (i % 3 == 0 ? " with more text than a line has room for, so that a page can end in the middle of the point as well" : ""));
        },
        ["a list longer than a page in a cell"] = (_, s) => Rows(s, 2, (row, i) =>
        {
            row.AddCell("a" + i);
            var c = row.AddCell();
            for (int k = 1; k <= 14; k++) c.AddNumbered(k, "point " + k);
            row.AddCell().AddBullet("z" + i);
        }, header: true),
        ["a list of kept points"] = (_, s) => { for (int i = 1; i <= 5; i++) s.AddBullet("point " + i).KeepWithNext = true; },
        ["points that start a page"] = (_, s) => { s.AddBullet("one"); s.AddBullet("two").PageBreakBefore = true; s.AddBullet("three"); },
        ["one table in two places"] = (_, s) => { var t = Rows(s, 3, Bullets); s.AddParagraph("again"); s.Add(t); },
        ["one point in two places"] = (_, s) => { var p = s.AddBullet("point"); s.AddBullet("next"); s.AddParagraph("again"); s.Add(p); s.AddBullet("last"); },
        ["a point that the table beneath it has too"] = (_, s) =>
        {
            for (int i = 0; i < 10; i++) s.AddBullet("point " + i).KeepWithNext = true;
            var points = s.Blocks.OfType<Paragraph>().Where(p => p.ListMarker != null).ToList();
            Rows(s, 3, (row, i) => { row.AddCell("a" + i); var c = row.AddCell(); foreach (var p in points.Skip(3 * i).Take(3)) c.Add(p); });
        },
    };

    public static TheoryData<string> Names() => new(Contents.Keys);

    [Theory]
    [MemberData(nameof(Names))]
    public static void TheTagsAreTheSameWhereverThePagesEnd(string name)
    {
        var wrong = new List<string>();
        int most = 0;
        // Pages of about eleven lines: over the first two of them the content starts at every line.
        for (int before = 0; before < 24; before++)
        {
            var (whole, one) = Read(Paper(5000, before, Contents[name]));
            if (name != "points that start a page") Equal(1, one, "pages of the paper that holds everything:");
            var (tags, pages) = Read(Paper(180, before, Contents[name]));
            most = Math.Max(most, pages);
            // The numbers of pages are what they are.
            if (name == "a contents list and references") (whole, tags) = (Regex.Replace(whole, @"\d+", "0"), Regex.Replace(tags, @"\d+", "0"));
            if (whole != tags) wrong.Add($"{before} before:\n  {tags}\ninstead of\n  {whole}");
        }
        True(most > 1, "the content goes over a page break");
        True(wrong.Count == 0, $"{name}: {wrong.Count} of 24 places wrong. {wrong.FirstOrDefault()}");
    }

    [Fact]
    public static void TheTagsOfSeveralOfThemInOneDocumentAreTheSameWhereverThePagesEnd()
    {
        var all = Contents.Values.ToList();
        var wrong = new List<string>();
        for (int seed = 0; seed < 300; seed++)
        {
            Document Of(double height)
            {
                var r = new Random(seed);
                return Paper(height, r.Next(12), (doc, s) => { for (int k = 2 + r.Next(4); k > 0; k--) all[r.Next(all.Count)](doc, s); });
            }
            double low = 90 + new Random(seed).Next(200);
            string whole = Regex.Replace(Read(Of(14000)).Tags, @"\d+", "0"), tags = Regex.Replace(Read(Of(low)).Tags, @"\d+", "0");
            if (whole != tags) wrong.Add($"seed {seed}, pages {low} high:\n  {tags}\ninstead of\n  {whole}");
        }
        True(wrong.Count == 0, $"{wrong.Count} of 300 documents wrong. {wrong.FirstOrDefault()}");
    }

    [Fact]
    public static void ATableThatMovesHasItsPointsInItsCells()
    {
        // The table is laid out beneath the text, where it has no room, and again on the next page.
        var (tags, pages) = Read(Paper(180, 7, (_, s) => Rows(s, 1, Bullets, header: true)));
        Equal(2, pages, "pages:");
        string before = string.Concat(Enumerable.Range(0, 7).Select(i => $"P[\"before {i}\"] "));
        Equal("Document[" + before + "Table[TR[TH[\"H1\"] TH[\"H2\"] TH[\"H3\"]] TR[TD[\"a1\"] TD[L[LI[Lbl[\"•\"] LBody[\"x1\"]] LI[Lbl[\"•\"] LBody[\"y1\"]]]] TD[\"z1\"]]] P[\"after\"]]", tags);
    }

    [Theory]
    [InlineData("a list longer than a page", 1, 14)]
    [InlineData("a list of kept points", 1, 5)]
    [InlineData("points that start a page", 1, 3)]
    [InlineData("a list longer than a page in a cell", 4, 30)]
    public static void AListThatAPageBreakCutsIsOneList(string name, int lists, int points)
    {
        for (int before = 0; before < 12; before++)
        {
            string tags = Read(Paper(180, before, Contents[name])).Tags;
            Equal((lists, points), (Regex.Matches(tags, @"\bL\[").Count, Regex.Matches(tags, @"\bLI\[Lbl\[").Count), $"lists and points after {before} paragraphs:");
        }
    }

    [Fact]
    public static void OnePointInTwoPlacesIsInTheListOfEach()
    {
        var (tags, _) = Read(Paper(400, 0, Contents["one point in two places"]));
        static string Point(string text) => $"LI[Lbl[\"•\"] LBody[\"{text}\"]]";
        Equal($"Document[L[{Point("point")} {Point("next")}] P[\"again\"] L[{Point("point")} {Point("last")}] P[\"after\"]]", tags);
    }
}

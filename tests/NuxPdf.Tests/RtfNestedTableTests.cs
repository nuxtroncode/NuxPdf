using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Tables inside table cells in RTF (NUXPDF-104). They are read back here by the rules of the RTF specification, as a
/// program reads them that knows such tables, and as one that does not.
/// </summary>
public static class RtfNestedTableTests
{
    /// <summary>
    /// The paragraphs of the text. A row is [cell|cell], and the paragraphs of a cell are separated by a slash. A picture
    /// is &lt;pic&gt;, a bookmark is #, and a character beyond ASCII is a question mark. Paragraphs that show nothing are left out.
    /// </summary>
    private static string Read(string rtf, bool knowsNested = true)
    {
        // At each depth: the finished paragraphs of the cell that is open, and the finished cells of the row that is open.
        var paragraphs = new List<List<string>>();
        var cells = new List<List<string>>();
        void Room(int depth) { while (paragraphs.Count <= depth) { paragraphs.Add(new()); cells.Add(new()); } }
        var text = new StringBuilder();
        var groups = new Stack<(int Itap, int CellX, bool Skipped)>();
        var state = (Itap: 0, CellX: 0, Skipped: false);
        int defined = 0;   // cells that the definition read last has

        void EndParagraph()
        {
            Room(state.Itap);
            True(cells.Skip(state.Itap + 1).All(open => open.Count == 0) && paragraphs.Skip(state.Itap + 1).All(open => open.Count == 0), "an inner row is closed before the text around it goes on");
            if (text.Length > 0) paragraphs[state.Itap].Add(text.ToString());
            text.Clear();
        }
        void EndCell(int depth)
        {
            Equal(depth, state.Itap, "the depth of the paragraph that ends a cell");
            EndParagraph();
            cells[depth].Add(string.Join("/", paragraphs[depth]));
            paragraphs[depth].Clear();
        }
        void EndRow(int depth)
        {
            Room(depth);
            Equal(0, text.Length, "text behind the last cell of a row");
            Equal(defined, cells[depth].Count, "cells of a row, beside the ones its definition has");
            paragraphs[depth - 1].Add("[" + string.Join("|", cells[depth]) + "]");
            cells[depth].Clear();
        }

        rtf = Regex.Replace(rtf, "[0-9A-F]{128}\n", "");   // the pictures, which are most of a file
        foreach (Match token in Regex.Matches(rtf, @"\\([a-z]+)(-?\d+)? ?|\\[^a-z]|[{}]|\n|[^\\{}\n]+"))
        {
            string word = token.Groups[1].Value;
            int number = token.Groups[2].Success ? int.Parse(token.Groups[2].Value) : 1;
            if (token.Value == "{") { groups.Push(state); continue; }
            if (token.Value == "}") { state = groups.Pop(); continue; }
            if (word is "pict" or "bkmkstart" && !state.Skipped) text.Append(word == "pict" ? "<pic>" : "#");
            if (word is "fonttbl" or "colortbl" or "stylesheet" or "info" or "header" or "footer" or "fldinst" or "pict" or "bkmkstart" or "bkmkend"
                || word == (knowsNested ? "nonesttables" : "nesttableprops")) state.Skipped = true;
            if (state.Skipped || token.Value is "\n" or "\\*") continue;
            switch (word)
            {
                case "": text.Append(token.Value); break;
                case "tab": text.Append('\t'); break;
                case "pard": state.Itap = 0; break;
                case "intbl": state.Itap = 1; break;
                case "itap": if (knowsNested) state.Itap = number; break;
                case "par": EndParagraph(); break;
                case "cell": EndCell(1); break;
                case "nestcell": if (knowsNested) EndCell(state.Itap); break;
                case "trowd": state.CellX = 0; break;
                case "cellx": defined = ++state.CellX; break;
                case "row": EndRow(1); break;
                case "nestrow": True(state.Itap > 1, "an inner row ends at the depth of its cells"); EndRow(state.Itap); break;
            }
        }
        Equal(0, groups.Count, "open groups");
        True(text.Length == 0 && cells.All(open => open.Count == 0) && paragraphs.Skip(1).All(open => open.Count == 0), "everything is closed");
        return string.Join("/", paragraphs[0]);
    }

    /// <summary>The table of the ticket: two paragraphs and a bullet, beside a picture and a bookmark.</summary>
    private static Document Example()
    {
        var doc = new Document();
        var section = doc.AddSection();
        var row = section.AddTable().AddRow();
        var outer = row.AddCell();
        outer.AddParagraph("above");
        var inner = outer.AddTable().AddRow();
        var left = inner.AddCell();
        left.AddParagraph("first");
        left.AddParagraph("second");
        left.AddBullet("bulleted");
        var right = inner.AddCell();
        right.AddImage(PdfImage.FromFile(Asset("logo.png")), 20);
        right.AddParagraph("target").Bookmark = "target";
        row.AddCell("beside");
        section.AddParagraph().AddInternalLink("go", "target");
        return doc;
    }

    [Fact]
    public static void AnInnerTableKeepsItsParagraphsListMarkersPicturesAndBookmarks()
    {
        string rtf = Example().ToRtf();
        Equal("[above/[first/second/?\tbulleted|<pic>/##target]|beside]/go", Read(rtf), "as it is read");
        // The link leads to the name that the paragraph defines.
        string name = Regex.Match(rtf, @"HYPERLINK \\\\l ""([^""]+)""").Groups[1].Value;
        Assert.Contains("{\\*\\bkmkstart " + name + "}", rtf);
    }

    [Fact]
    public static void AProgramThatDoesNotKnowInnerTablesShowsTheirCellsBelowOneAnother() =>
        Equal("[above/first/second/?\tbulleted/<pic>/##target|beside]/go", Read(Example().ToRtf(), knowsNested: false), "as it is read");

    [Fact]
    public static void AnInnerTableHasItsStylesBordersBackgroundsAndWidths()
    {
        var doc = new Document();
        var outer = doc.AddSection().AddTable();
        outer.AddColumn(200);
        outer.CellPadding = 10;
        var inner = outer.AddRow().AddCell().AddTable();
        inner.AddColumn(60);
        inner.AddColumn();
        inner.CellPadding = 5;
        inner.TextStyle.Bold = true;
        inner.Border = new PdfPen(PdfColor.Black, 1);
        var row = inner.AddRow("a", "b");
        row.Background = PdfColor.FromRgb(1, 2, 3);
        row[1].AddParagraph("c").Alignment = TextAlignment.Right;
        string rtf = doc.ToRtf();
        string definition = Regex.Match(rtf, @"\{\\\*\\nesttableprops([^{}]*)\\nestrow\}").Groups[1].Value;
        Equal("1200 3600", string.Join(" ", Regex.Matches(definition, @"\\cellx(\d+)").Select(match => match.Groups[1].Value)), "the edges of the cells");
        Equal(8, Regex.Matches(definition, @"\\clbrdr[tlbr]\\brdrs\\brdrw20").Count, "border lines");
        Equal(2, Regex.Matches(definition, @"\\clcbpat").Count, "backgrounds");
        Equal(3, Regex.Matches(rtf, @"\\itap2[^\n]*\\b [abc]\}").Count, "bold paragraphs");
        Assert.Matches(@"\\intbl\\itap2\\qr[^\n]* c\}", rtf);
    }

    /// <summary>What a cell can hold beside an inner table, and an inner table that holds nothing.</summary>
    [Fact]
    public static void EveryCellIsClosedWhateverItsInnerTableHolds()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph("before");   // a page break would be left out on an empty page
        var table = section.AddTable();
        table.AddRow().AddCell().AddTable();
        table.AddRow().AddCell().AddTable().AddColumn(20);
        table.AddRow().AddCell().AddTable().AddRow().AddCell();
        var cell = table.AddRow().AddCell();
        cell.AddTable().AddRow("a");
        cell.AddTable().AddRow("b", "c");
        cell = table.AddRow().AddCell().AddTable().AddRow().AddCell();
        cell.AddTextFrame(0, 0, 100).Content.AddTable().AddRow("d").AddCell().AddPageBreak();
        cell = table.AddRow().AddCell().AddTable().AddRow().AddCell();
        cell.AddParagraph("e").PageBreakBefore = true;
        cell.AddTextFrame(0, 0, 100);
        var spans = table.AddRow().AddCell().AddTable();
        spans.AddRow().AddCell("tall", rowSpan: 2);
        spans.Rows[0].AddCell("f");
        spans.AddRow("g");
        cell = table.AddRow().AddCell();
        cell.AddParagraph("h");
        cell.AddPageBreak();
        cell.AddParagraph("i").PageBreakBefore = true;
        string rtf = doc.ToRtf();
        Equal("before/[]/[]/[[]]/[[a]/[b|c]]/[[[d|]]]/[[e]]/[[tall|f]/[|g]]/[h/i]", Read(rtf), "as it is read");
        True(!rtf.Contains("\\page"), "a page break in a cell is left out");
    }

    [Fact]
    public static void TheRowAroundAnInnerTableIsDefinedAgainAfterIt()
    {
        var doc = Example();
        doc.Sections[0].AddTable().AddRow("plain");
        var parts = Regex.Split(doc.ToRtf(), @"\\row\n");
        var definitions = Regex.Matches(parts[0], @"\\trowd[^{}]*?\\cellx\d+\n\\[^{}]*?\\cellx\d+\n").Select(match => match.Value).ToList();
        Equal(3, definitions.Count, "the row, the inner one and the row again");
        Equal(definitions[0], definitions[2], "the definition");
        Equal(1, Regex.Matches(parts[1], @"\\trowd").Count, "a row without an inner table is defined once");
    }

    [Fact]
    public static void RandomDocumentsHaveEveryRowAndCellClosedInItsPlace()
    {
        var image = PdfImage.FromFile(Asset("logo.png"));
        int nested = 0;
        for (int seed = 0; seed < 30; seed++)
        {
            string rtf = RandomDocuments.Create(new Random(seed), image).ToRtf();
            try { Read(rtf); Read(rtf, knowsNested: false); }
            catch (Exception wrong) { throw new Exception($"seed {seed}: {wrong.Message}", wrong); }
            if (rtf.Contains("\\nestrow")) nested++;
        }
        True(nested > 15, $"{nested} documents with inner tables");
    }

    [Fact]
    public static void TablesInOneAnotherAsDeepAsTheyMayBeNeedNoMoreThanASmallStack()
    {
        var doc = new Document();
        BlockContainer around = doc.AddSection();
        for (int depth = 0; depth < 100; depth++) around = around.AddTable().AddRow().AddCell();
        around.AddParagraph("innermost");
        string rtf = "";
        var thread = new Thread(() => rtf = doc.ToRtf(), 512 * 1024);
        thread.Start();
        thread.Join();
        Equal(new string('[', 100) + "innermost" + new string(']', 100), Read(rtf), "as it is read");
    }

    /// <summary>The specification allows a line of 75 twips at most, which is 3.75 points.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 20)]
    [InlineData(3.75, 75)]
    [InlineData(4, 75)]
    [InlineData(200, 75)]
    public static void NoLineIsWiderThanRtfAllows(double points, int twips)
    {
        var doc = new Document();
        var section = doc.AddSection();
        var pen = new PdfPen(PdfColor.Black, points);
        section.AddHorizontalLine().Pen = pen;
        section.AddTable().Border = pen;
        ((Table)section.Blocks[1]).AddRow("a").AddCell().Borders = Borders.All(pen);
        section.AddParagraph("b").Borders = Borders.All(pen);
        var widths = Regex.Matches(doc.ToRtf(), @"\\brdrw(\d+)").Select(match => int.Parse(match.Groups[1].Value)).ToList();
        Equal(1 + 4 + 4 + 4, widths.Count, "lines");
        True(widths.All(width => width == twips), "widths: " + string.Join(" ", widths));
    }
}

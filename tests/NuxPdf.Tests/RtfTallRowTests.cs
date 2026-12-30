using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// What LibreOffice cuts off at the end of a page in RTF (NUXPDF-315): what a row that is marked to stay whole holds beyond it, and what follows blank
/// space in a cell that is one line as tall as the space.
/// </summary>
public static class RtfTallRowTests
{
    private static Document Letter(Action<Section> fill)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, PageSetup = new PageSetup { Size = PageSize.Letter } };
        fill(doc.AddSection());
        return doc;
    }

    /// <summary>For each row of the tables in the text, whether it is marked to stay whole.</summary>
    private static string Whole(Document doc) => string.Join(", ", Regex.Matches(doc.ToRtf(), @"\\trowd.*").Select(row => Regex.IsMatch(row.Value, @"\\trkeep(?![a-z])") ? "whole" : "divided"));

    private static string Words(int count) => string.Join(" ", Enumerable.Repeat("word", count));

    [Fact]
    public static void OnlyARowThatFitsOnAPageIsMarkedToStayWhole()
    {
        Equal("whole, whole, divided, whole", Whole(Letter(s =>
        {
            var table = s.AddTable();
            table.AddRow("a", "b");
            table.AddRow(Words(100), "b");
            table.AddRow(Words(3000), "b");
            table.AddRow("c", "d");
        })));
    }

    [Theory]
    [InlineData("a table", "divided")]
    [InlineData("a short table", "whole")]
    [InlineData("a spacer", "divided")]
    [InlineData("a height", "divided")]
    [InlineData("kept blocks", "divided")]
    [InlineData("a cell over two rows", "divided")]
    [InlineData("a footnote", "divided")]
    [InlineData("large text", "divided")]
    [InlineData("a header row", "divided")]
    public static void AllThatMakesARowTallCounts(string what, string expected)
    {
        var doc = Letter(s =>
        {
            var table = s.AddTable();
            if (what == "a header row") { table.AddHeaderRow("")[0].AddSpacer(300); table.AddRow("")[0].AddSpacer(300); return; }
            var row = table.AddRow("", "b");
            switch (what)
            {
                case "a table" or "a short table":
                    var inner = row[0].AddTable();
                    inner.AllowRowsToSplit = true;
                    for (int i = 0; i < (what == "a table" ? 60 : 5); i++) inner.AddRow("inner");
                    break;
                case "a spacer": row[0].AddSpacer(500); break;
                case "a height": row.MinHeight = 600; break;
                case "kept blocks": var kept = row[0].AddKeepTogether(); for (int i = 0; i < 60; i++) kept.AddParagraph("line"); break;
                case "a footnote": row[0].AddParagraph("a").AddFootnote(Words(5000)); break;
                case "large text": row[0].AddParagraph(Words(5)).TextStyle = new TextStyle { FontSize = 200 }; break;
                case "a cell over two rows": row[0].RowSpan = 2; row[0].AddParagraph(Words(3000)); table.AddRow("c"); break;
            }
        });
        // The last definition is that of the row in the text: those of rows in its cells come before it.
        Equal(expected, Whole(doc).Split(", ")[^1]);
    }

    /// <summary>It was one line of up to a page, which is not divided.</summary>
    [Fact]
    public static void TallBlankSpaceInACellIsSeveralLines()
    {
        static List<int> Lines(Action<BlockContainer> fill, bool inCell)
        {
            string rtf = Letter(s => { if (inCell) fill(s.AddTable().AddRow("")[0]); else fill(s); }).ToRtf();
            return Regex.Matches(rtf, inCell ? @"\\intbl[^{\n]*\\sl-(\d+)" : @"\\pard[^{\n]*\\sl-(\d+)").Select(line => int.Parse(line.Groups[1].Value)).ToList();
        }
        Action<BlockContainer> tall = c => { c.AddParagraph("a").SpaceAfter = 0; c.AddSpacer(600); c.AddParagraph("b"); };
        var lines = Lines(tall, inCell: true);
        True(lines.Count > 8 && lines.Max() <= 72 * 20 && Math.Abs(lines.Sum() - 12000) <= lines.Count, "short lines that add up to the space: " + string.Join(" ", lines));
        Equal("1440", string.Join(" ", Lines(c => { c.AddParagraph("a"); c.AddSpacer(72); c.AddParagraph("b"); }, inCell: true)));
        True(Lines(tall, inCell: false).Contains(12000), "in the text it is one line, as before");

        // The space around a paragraph too.
        lines = Lines(c => { c.AddParagraph("a").SpaceAfter = 200; c.AddParagraph("b").SpaceBefore = 100; c.AddParagraph("c"); }, inCell: true);
        True(Math.Abs(lines.Sum() - 6000) <= lines.Count || lines.Max() <= 1440, "the space around paragraphs: " + string.Join(" ", lines));
        string rtf = Letter(s => { var cell = s.AddTable().AddRow("")[0]; cell.AddParagraph("a").SpaceAfter = 200; cell.AddParagraph("b").SpaceBefore = 100; cell.AddParagraph("c"); }).ToRtf();
        True(Regex.Matches(rtf, @"\\s[ab](\d+)").All(space => int.Parse(space.Groups[1].Value) <= 1440), "no paragraph in the cell has it itself");
    }
}

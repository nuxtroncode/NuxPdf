using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// French marks after a space and Polish words of one letter (NUXPDF-277) wherever text goes over lines: in columns, narrow cells, boxes beside each other, Markdown and
/// notes, beside words divided by patterns, with MaxLines, and beside the money signs of Cousine (NUXPDF-298).
/// </summary>
public static class LineEndsEverywhereTests
{
    // What is held together has room in the narrowest cell: where it has none, a line may end inside it.
    private static readonly string[] Words = ["sa", "ne", "tami", "kerulo", "talomikerusa", "kerutalomine", "w tami", "z kerulo", "« nesa »", "sa ?", "ne :", "tami !", "12 ₽ ;", "₺ 7 ?", "i ne"];

    private static string Some(Random r, int count) => string.Join(' ', Enumerable.Range(0, count).Select(_ => Words[r.Next(Words.Length)])) + " ne";

    private static Document Made(int n, bool patterns)
    {
        var r = new Random(n);
        var doc = new Document { Title = "Line ends", Language = "pl-PL", KeepOneLetterWordsWithNext = true };
        if (patterns) doc.Hyphenation.Add(new HyphenationPatterns("pl", "1ta 1lo 1mi 1ke 1ru 1sa 1ne") { LettersBefore = 2, LettersAfter = 2 });
        doc.Font = n % 3 == 0 ? PdfFontFamily.Cousine : PdfFontFamily.Arimo;
        var section = doc.AddSection();
        section.AddParagraph(Some(r, 40)).AddFootnote(Some(r, 30));
        var columns = section.AddColumns(2 + n % 2);
        for (int i = 0; i < 4; i++) columns.AddParagraph(Some(r, 40));
        columns.AddMarkdown($"## {Some(r, 12)}\n\n- {Some(r, 20)}\n- {Some(r, 20)}\n\n> {Some(r, 30)}");
        var table = section.AddTable();
        for (int i = 0; i < 4; i++) table.AddColumn(115 + r.Next(10));
        for (int i = 0; i < 3; i++) table.AddRow(Some(r, 9), Some(r, 12), Some(r, 7), Some(r, 15));
        var side = section.AddSideBySide();
        side.AddBox().AddParagraph(Some(r, 30));
        side.AddBox().AddParagraph(Some(r, 30));
        section.AddParagraph(Some(r, 90)).MaxLines = 3;
        return doc;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void NoLineBeginsWithAMarkOrEndsWithAWordOfOneLetter(bool patterns)
    {
        int lines = 0, divided = 0;
        for (int n = 0; n < 24; n++)
        {
            var doc = Made(n, patterns);
            foreach (var page in PageContent.OfAll(TestOutput.Record(doc.ToArray())))
            {
                // Runs that stand on one height with less than 9 points between them are one line; the columns, cells and boxes are further apart.
                foreach (var row in page.Texts.Where(text => text.Value.Trim().Length > 0).GroupBy(text => Math.Round(text.Y, 1)))
                {
                    var line = new System.Text.StringBuilder();
                    double end = double.NaN;
                    foreach (var run in row.OrderBy(text => text.X))
                    {
                        if (run.X - end > 9) Look();
                        line.Append(run.Value);
                        end = run.ShownRight;
                    }
                    Look();
                    void Look()
                    {
                        string text = line.ToString().Trim();
                        line.Clear();
                        if (text.Length == 0) return;
                        lines++;
                        if (text.EndsWith('-')) divided++;
                        True(!Regex.IsMatch(text, "^[?!:;»]"), $"document {n}: a line begins with a mark: {text}");
                        True(!Regex.IsMatch(text, "(^| )(«|w|z|i)$") || text.Length < 3, $"document {n}: a line ends with a word of one letter: {text}");
                    }
                }
            }
        }
        True(lines > 1000 && divided > 50 == patterns, $"{lines} lines, {divided} divided words");
    }
}

using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// Carried forward and brought forward rows of random tables (NUXPDF-195): with header rows, footnotes, joined and divided rows, rows kept
/// together and exact heights, on pages of every height.
/// </summary>
public static class CarriedRowsRandomTests
{
    private static readonly LayoutCost Cost = new();

    /// <summary>The cells of row i show r{i}w0, r{i}w1 and so on, and its value is ={i};. The two rows show c: and d: before the value.</summary>
    private static (Document Doc, Table Table) Make(Random r, bool low)
    {
        var doc = new Document { Tagged = r.Next(2) == 0 };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(420, low ? 60 + r.Next(140) : 250 + r.Next(450)), Margins = new Margins(20) };
        for (int i = r.Next(12); i > 0; i--) section.AddParagraph("before");
        if (r.Next(3) == 0) section.AddHeading("Heading");
        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn(150);
        table.CellPadding = r.Next(8);
        table.AllowRowsToSplit = r.Next(2) == 0;
        for (int i = r.Next(3); i > 0; i--) table.AddHeaderRow("head", "head");
        var (forward, brought) = (table.AddCarriedForwardRow("sum"), table.AddBroughtForwardRow("sum"));
        forward.AddCell().AddParagraph("c:").AddCarriedValue();
        brought.AddCell().AddParagraph("d:").AddCarriedValue();
        foreach (var row in new[] { forward, brought }) if (r.Next(3) == 0) row.MinHeight = r.Next(50);
        int style = r.Next(5), covered = 0;
        for (int i = 0, count = 1 + r.Next(50); i < count; i++)
        {
            var row = table.AddRow();
            if (covered > 0) covered--;
            else
            {
                int span = style == 1 && r.Next(4) == 0 ? 1 + r.Next(5) : 1, words = r.Next(8) == 0 ? r.Next(low ? 300 : 80) : r.Next(6);
                var cell = row.AddCell(string.Join(" ", Enumerable.Range(0, words + 1).Select(w => $"r{i}w{w}")), rowSpan: span);
                covered = span - 1;
                if (r.Next(12) == 0) cell.AddParagraph($"r{i}w noted").AddFootnote(string.Join(" ", Enumerable.Repeat("note", 1 + r.Next(30))));
            }
            row.AddCell($"r{i}w");
            if (r.Next(10) == 0) row.MinHeight = r.Next(100);
            if (style == 2 && r.Next(4) == 0) row.Height = 25 + r.Next(low ? 200 : 60);
            if (style == 3) row.KeepWithNext = r.Next(3) > 0;
            if (r.Next(4) > 0) row.CarriedValues.Add($"={i};");
        }
        return (doc, table);
    }

    /// <summary>
    /// Checks where the two rows stand on each page: beneath and above all rows of the page, above its notes and inside its margins. The rows show
    /// r and a number, the header rows "head", the notes "note" and the two rows "c:" and "d:".
    /// </summary>
    internal static void CheckPlaces(Document doc, List<PageContent> pages, string what)
    {
        for (int i = 0; i < pages.Count; i++)
        {
            // What is cut off, as in a row with an exact height, is not seen.
            var seen = pages[i].Texts.Where(run => run.Shown.Trim().Length > 0).Select(run => (run.Shown, run.Box.Y, Bottom: Math.Min(run.Box.Bottom, run.Clip is { } clip ? clip.Bottom : double.PositiveInfinity))).ToList();
            var rows = seen.Where(run => Regex.IsMatch(run.Shown, @"^r\d+")).ToList();
            foreach (var row in seen.Where(run => run.Shown.StartsWith("c:", StringComparison.Ordinal)))
            {
                True(rows.TrueForAll(run => run.Bottom <= row.Y + 0.01), $"{what}: the carried row of page {i + 1} is beneath its rows");
                True(row.Bottom <= doc.Sections[0].PageSetup.Size.Height - 20 + 0.01, $"{what}: the carried row of page {i + 1} is inside the page");
                True(seen.TrueForAll(run => !run.Shown.StartsWith("note", StringComparison.Ordinal) || run.Y >= row.Bottom - 0.01), $"{what}: the carried row of page {i + 1} is above the notes");
            }
            foreach (var row in seen.Where(run => run.Shown.StartsWith("d:", StringComparison.Ordinal)))
            {
                True(rows.TrueForAll(run => run.Y >= row.Bottom - 0.01), $"{what}: the brought row of page {i + 1} is above its rows");
                True(seen.TrueForAll(run => run.Shown != "head" || run.Bottom <= row.Y + 0.01), $"{what}: the brought row of page {i + 1} is beneath the header rows");
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static async Task ThePageAndTheNextShowTheValueOfTheLastRowThatHasStarted(bool low)
    {
        int shown = 0, left = 0;
        for (int number = 0, cases = LongRun.Cases(low ? 400 : 1200); number < cases; number++)
        {
            string what = $"table {number}, low {low}";
            var (doc, table) = Make(new Random(number), low);
            // This fails where the layout does not end, or takes much longer than the size of the file explains.
            var pages = (await Cost.LayOut(doc, number)).Pages.Select(PageContent.Of).ToList();
            var on = pages.Select(page => page.Texts.SelectMany(run => Regex.Matches(run.Value, @"r(\d+)w")).Select(match => int.Parse(match.Groups[1].Value)).ToHashSet()).ToList();
            var values = pages.Select(page => Regex.Matches(string.Concat(page.Texts.Select(run => run.Shown)), @"([cd]):(?:(=\d+);)?").ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value)).ToList();
            // The end of a divided row can show none of the texts looked for, and a page of footnotes alone is none of the table.
            var held = Enumerable.Range(0, pages.Count).Where(page => on[page].Count > 0 || values[page].Count > 0).ToList();
            True(!values[held[0]].ContainsKey("d"), $"{what}: brought on the first page");
            True(!values[held[^1]].ContainsKey("c"), $"{what}: carried on the last page");
            CheckPlaces(doc, pages, what);
            // On a page of usual height every note starts on the page of its mark.
            if (doc.Sections[0].PageSetup.Size.Height >= 300) True(doc.Warnings.All(warning => warning.Kind != LayoutWarningKind.FootnoteOnLaterPage), $"{what}: a note starts on the page of its mark");
            var started = new HashSet<int>();
            foreach (var (i, next) in held.Zip(held.Skip(1)))
            {
                started.UnionWith(on[i]);
                bool carried = values[i].TryGetValue("c", out string? from), brought = values[next].TryGetValue("d", out string? to);
                Equal(carried, brought, $"{what}: both or neither after page {i + 1};");
                if (!carried)
                {
                    left++;
                    // On a page of usual height there is always room for them, unless a row of an exact height takes it.
                    True(doc.Sections[0].PageSetup.Size.Height < 300 || table.Rows.Any(row => row.Height is not null), $"{what}: they are left out after page {i + 1}, where they have room");
                    True(doc.Warnings.Any(warning => warning.Source == table && warning.Message.Contains("without its carried forward")), $"{what}: a warning that they are left out");
                    continue;
                }
                shown++;
                string expected = started.Where(row => table.Rows[table.HeaderRowCount + row].CarriedValues.Count > 0).Select(row => "=" + row).DefaultIfEmpty("").MaxBy(value => value.Length == 0 ? -1 : int.Parse(value[1..]))!;
                Equal((expected, expected), (from!, to!), $"{what}: after page {i + 1}");
            }
        }
        True(shown > 100 && (low ? left > 0 : left * 20 < shown), $"{shown} times shown, {left} times left out");
    }
}

using System.Globalization;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Gantt charts and heat maps that go on over the next pages (NUXPDF-233): random documents that have them among text, headings, tables, notes, frames, headers and pages of
/// several sizes, read back from the file. No row is lost, twice there or out of order, each part has its dates or column names and a figure of its own, and nothing is in the margins.
/// </summary>
public static partial class ChartPartsRandomTests
{
    private sealed record Made(int Number, bool Heat, int Rows, bool Titled, int Heading, bool Kept);
    /// <summary>What a figure in the tags has: its description, its page and its box, from the top-left corner.</summary>
    private sealed record Figure(string Says, int Page, PdfRect Box);

    private const double Margin = 40;

    [GeneratedRegex(@"^Row(\d+)\.(\d+)\.$")] private static partial Regex RowName();

    private static string Words(Random r, int most) => string.Join(' ', Enumerable.Range(0, r.Next(1, most)).Select(_ => "word"));

    private static Chart Chart(Random r, int number, bool heat, int rows, string? title)
    {
        var ids = Enumerable.Range(0, rows);
        string Name(int i) => $"Row{number}.{i}.";
        NuxPdf.Layout.Chart chart;
        if (heat)
        {
            int columns = r.Next(1, 7);
            bool small = r.Next(3) == 0;
            chart = NuxPdf.Layout.Chart.HeatMap(title, ids.SelectMany(i => Enumerable.Range(0, columns).Select(c => (i, c))), one => $"C{number}.{one.c}", one => Name(one.i), one => small ? one.i : one.i * 1e6 + 0.5);
        }
        else
        {
            var first = new DateOnly(2027, 1, 1);
            chart = NuxPdf.Layout.Chart.Gantt(title, ids, Name, i => first.AddDays(i), i => first.AddDays(i + r.Next(40)), i => r.Next(8) == 0);
            chart.LabelFormat = $"'C{number}'";
            if (r.Next(2) == 0) chart.Today = new DateTime(2027, 1, 1).AddDays(r.Next(rows));
        }
        chart.SpaceBefore = r.Next(3) == 0 ? r.Next(60) : 0;
        if (r.Next(3) == 0) chart.SpaceAfter = r.Next(60);
        return chart;
    }

    private static (Document Doc, List<Made> Charts, bool Notes) Make(Random r)
    {
        var doc = new Document { Title = "Random", Tagged = true };
        var charts = new List<Made>();
        bool notes = r.Next(3) == 0;
        int number = 0, heading = 0;
        for (int s = r.Next(1, 4); s > 0; s--)
        {
            var section = doc.AddSection();
            section.PageSetup = new PageSetup { Size = new PageSize(r.Next(380, 700), r.Next(4) == 0 ? r.Next(230, 330) : r.Next(330, 900)), Landscape = false, Margins = new Margins(Margin) };
            if (r.Next(4) == 0) section.PageSetup = new PageSetup { Size = PageSize.A4, Landscape = true, Margins = new Margins(Margin) };
            for (int k = r.Next(3); k > 0; k--) section.Header.AddParagraph("header");
            for (int k = r.Next(3); k > 0; k--) section.Footer.AddParagraph("footer");
            int last = -1;
            bool kept = false;
            for (int b = r.Next(1, 9); b > 0; b--)
            {
                switch (r.Next(9))
                {
                    case 0: last = heading++; section.AddHeading($"Heading{last}.", r.Next(1, 4)); continue;
                    case 1:
                    {
                        var p = section.AddParagraph(Words(r, 90));
                        p.KeepWithNext = kept = r.Next(3) == 0;
                        if (notes) for (int k = r.Next(3); k > 0; k--) p.AddFootnote("Note " + Words(r, 60));
                        last = -1;
                        continue;
                    }
                    case 2:
                    {
                        var table = section.AddTable();
                        table.AddColumn(); table.AddColumn();
                        for (int k = r.Next(1, 12); k > 0; k--) table.AddRow("cell", Words(r, 12)).KeepWithNext = r.Next(5) == 0;
                        break;
                    }
                    case 3: section.AddPageBreak(); break;
                    case 4: section.AddHorizontalLine(); break;
                    default:
                        int rows = r.Next(3) switch { 0 => r.Next(1, 9), 1 => r.Next(1, 40), _ => r.Next(20, 160) };
                        bool heat = r.Next(2) == 0, titled = r.Next(3) > 0;
                        section.Add(Chart(r, number, heat, rows, titled ? $"Title{number}." : null));
                        charts.Add(new(number++, heat, rows, titled, last, last >= 0 || kept));
                        break;
                }
                (last, kept) = (-1, false);
            }
        }
        return (doc, charts, notes);
    }

    /// <summary>The figures of a file in the order of its tags.</summary>
    private static List<Figure> Figures(PdfDocument pdf)
    {
        var pages = pdf.Pages.Select((page, i) => (page.Dictionary, i)).ToList();
        return ChartStepsTests.Figures(pdf).ConvertAll(element =>
        {
            int page = pages.FindIndex(one => ReferenceEquals(one.Dictionary, element.GetDict("Pg")));
            if (page < 0) page = pages.FindIndex(one => ReferenceEquals(one.Dictionary, (element.Get("K")?.Resolve() as PdfDictionary)?.GetDict("Pg") ?? ((element.Get("K")?.Resolve() as PdfArray)?.Items[0].Resolve() as PdfDictionary)?.GetDict("Pg")));
            var attributes = element.Get("A")!.Resolve();
            var box = ((attributes as PdfDictionary) ?? (PdfDictionary)((PdfArray)attributes).Items[0].Resolve()).GetArray("BBox")!;
            double high = page < 0 ? 0 : pages[page].Dictionary.GetArray("MediaBox")!.Number(3);
            return new Figure(((PdfString)element.Get("Alt")!.Resolve()).ToText(), page, new PdfRect(box.Number(0), high - box.Number(3), box.Number(2) - box.Number(0), box.Number(3) - box.Number(1)));
        });
    }

    private static string? Fault(PdfDocument pdf, List<Made> charts)
    {
        var pages = pdf.Pages.Select(PageContent.Of).ToList();
        var figures = Figures(pdf);
        int next = 0;
        var names = pages.SelectMany((page, i) => page.Texts.Select(text => (Text: text, Page: i, Row: RowName().Match(text.Value)))).Where(one => one.Row.Success)
            .Select(one => (one.Text, one.Page, Chart: int.Parse(one.Row.Groups[1].Value, CultureInfo.InvariantCulture), Row: int.Parse(one.Row.Groups[2].Value, CultureInfo.InvariantCulture))).ToList();
        // The charts are in the order of their numbers, and so are their rows, on each page and over all of them.
        if (!names.Select(one => (one.Chart, one.Row)).SequenceEqual(charts.SelectMany(chart => Enumerable.Range(0, chart.Rows).Select(i => (chart.Number, i))))) return "rows are missing, twice there or out of order";
        foreach (var chart in charts)
        {
            var parts = names.Where(one => one.Chart == chart.Number).GroupBy(one => one.Page).ToList();
            string who = $"chart {chart.Number} of {chart.Rows} rows, heat {chart.Heat}";
            foreach (var part in parts)
            {
                var (page, first, last) = (pages[part.Key], part.First(), part.Last());
                string where = $"{who}, page {part.Key + 1}, rows {first.Row} to {last.Row}";
                if (next >= figures.Count) return $"{where}: no figure";
                var figure = figures[next++];
                if (figure.Page != part.Key) return $"{where}: its figure is on page {figure.Page + 1}";
                if (parts.Count > 1 && !figure.Says.Contains($"{first.Row + 1} to {last.Row + 1} of {chart.Rows}", StringComparison.Ordinal)) return $"{where}: the figure says {figure.Says}";
                if (parts.Count == 1 && figure.Says.Contains(" of ", StringComparison.Ordinal)) return $"{where}: the figure says {figure.Says}";
                foreach (var one in part) if (one.Text.X < figure.Box.X - 1 || one.Text.Y < figure.Box.Y || one.Text.Y > figure.Box.Bottom + 1) return $"{where}: {one.Text.Value} is outside the figure";
                // The dates or the names of the columns are above the first row.
                var above = page.Texts.Where(text => text.Value.StartsWith("C" + chart.Number, StringComparison.Ordinal) && (chart.Heat ? text.Value[1..].StartsWith(chart.Number + ".", StringComparison.Ordinal) : text.Value == "C" + chart.Number)).ToList();
                if (!above.Exists(text => text.Y < first.Text.Y - 3) || above.Exists(text => text.Y < figure.Box.Y)) return $"{where}: no dates or column names above it";
                int titles = page.Texts.Count(text => text.Value == $"Title{chart.Number}.");
                if (titles != (chart.Titled && first.Row == 0 ? 1 : 0)) return $"{where}: the title is there {titles} times";
                // On a page that is very low, a part has the rows that have room, and a heading that has no room with one is apart.
                bool low = page.Height < 330;
                if (!low && !(chart.Kept && first.Row == 0) && part.Count() < 3 && part.Count() < chart.Rows && part.Key != parts[^1].Key) return $"{where}: a part of {part.Count()} rows";
                if (part.Key == parts[^1].Key && parts.Count > 1 && part.Count() < 3 && parts[^2].Count() >= 6) return $"{where}: {part.Count()} rows alone at the end";
                if (!low && chart.Heading >= 0 && first.Row == 0 && !page.Texts.Exists(text => text.Value.Trim() == $"Heading{chart.Heading}.")) return $"{where}: its heading is on another page";
            }
            // A page between two parts is full: the next row would have had no room.
            for (int i = 1; i < parts.Count; i++) if (parts[i].Key != parts[i - 1].Key + 1) return $"{who}: a page between its parts";
        }
        if (next != figures.Count) return $"{figures.Count} figures, and {next} parts";
        for (int i = 0; i < pages.Count; i++)
        {
            var texts = pages[i].Texts.Where(text => text.Value.Trim().Length > 0).Select(text => (text.Value, Room: new PdfRect(text.X, text.Y - 0.76 * text.Size, text.Width, 0.92 * text.Size), text.Artifact)).OrderBy(one => one.Room.X).ToList();
            for (int a = 0; a < texts.Count; a++)
            {
                var room = texts[a].Room;
                if (texts[a].Artifact is null && (room.Y < Margin - 1 || room.Bottom > pages[i].Height - Margin + 1)) return $"page {i + 1}: \"{texts[a].Value}\" is in the margin";
                for (int b = a + 1; b < texts.Count && texts[b].Room.X < room.Right; b++)
                    if (Math.Min(room.Right, texts[b].Room.Right) - texts[b].Room.X > 0.3 && Math.Min(room.Bottom, texts[b].Room.Bottom) - Math.Max(room.Y, texts[b].Room.Y) > 0.3) return $"page {i + 1}: \"{texts[a].Value}\" and \"{texts[b].Value}\" touch";
            }
            foreach (var fill in pages[i].Fills) if (fill.Artifact is null && fill.Area.Bottom > pages[i].Height - Margin + 0.6) return $"page {i + 1}: a bar is in the margin";
        }
        return null;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public static void NoRowIsLostWhereAChartGoesOnOverThePages(int seed)
    {
        var faults = new List<string>();
        int cases = LongRun.Cases(int.TryParse(Environment.GetEnvironmentVariable("NUXPDF_PARTS"), out int asked) ? asked : 300), divided = 0;
        for (int i = 0; i < cases; i++)
        {
            var r = new Random(seed * 1_000_000 + i);
            var (doc, charts, notes) = Make(r);
            byte[] bytes = doc.ToArray();
            string? fault = Fault(PdfDocument.Open(bytes), charts);
            if (fault is null && doc.Warnings.FirstOrDefault(warning => warning.Kind == LayoutWarningKind.ChartIncomplete && !warning.Message.Contains("of a milestone") && !warning.Message.Contains("milestones")) is { } warned) fault = warned.Message;
            if (fault != null) faults.Add($"document {seed * 1_000_000 + i}, notes {notes}: {fault}");
            divided += charts.Exists(chart => chart.Rows > 60) ? 1 : 0;
        }
        True(faults.Count == 0, $"{faults.Count} of {cases}:\n{string.Join("\n", faults.Take(8))}");
        True(divided > cases / 5, $"{divided} have a chart of many rows");
    }
}

using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// Reference document 4: a listing in a monospaced font over a ruled grid.
/// Every line of text is 24 points high and stands in a row of the grid,
/// which is a table of 21 rows of exactly 24 points at a fixed place on the
/// page. The program counts the lines itself and starts each new page. The
/// scores by round are on landscape pages, the standings on portrait pages.
/// </summary>
public static class ScoreListing
{
    /// <summary>The rows of the grid: the lines of text on a page.</summary>
    public const int LinesOnAPage = 21;

    /// <summary>The height of a row of the grid and of a line.</summary>
    public const double LineHeight = 24;

    /// <summary>
    /// The width of a character. Cousine has the widths of Courier New:
    /// every character is 0.6 of the font size wide, 6 points at size 10.
    /// </summary>
    public const double CharacterWidth = 6;

    /// <summary>
    /// The columns of the two grids, in characters. Each has one character
    /// of room at either side of its text.
    /// </summary>
    public static readonly int[] RoundColumns =
    {
        5, 29, 26, 7, 7, 7, 7, 7, 7, 9, 9,
    };
    public static readonly int[] StandingColumns = { 6, 29, 26, 9, 9, 11 };

    public const string RoundTitle =
        "Example Valley Spring Open 2027: scores by round";
    public const string StandingTitle =
        "Example Valley Spring Open 2027: standings";

    /// <summary>The 50 invented competitors: name, club, six scores.</summary>
    public static List<(string Name, string Club, int[] Scores)> Competitors()
    {
        string[] first =
        {
            "Alex", "Bailey", "Casey", "Dana", "Ellis",
            "Frankie", "Gray", "Harley", "Indigo", "Jules",
        };
        string[] last =
        {
            "Ashgrove", "Brookvale", "Coldwater", "Dunmore", "Eastlake",
        };
        string[] clubs =
        {
            "Example Valley Archers", "Springfield Bowmen",
            "Old Mill Field Club", "Riverside Company",
        };

        var competitors = new List<(string, string, int[])>();
        for (int i = 0; i < 50; i++)
        {
            var scores = new int[6];
            for (int round = 0; round < 6; round++)
            {
                scores[round] = 40 + (i * 37 + round * 53 + i * round) % 61;
            }
            string name = $"{last[i % 5]}, {first[i / 5]}";
            competitors.Add((name, clubs[i % 4], scores));
        }
        return competitors;
    }

    /// <summary>
    /// The scores by round: the column headings, then a line for each
    /// competitor. Numbers stand at the right of their columns.
    /// </summary>
    public static List<string> RoundLines()
    {
        var lines = new List<string>
        {
            $"{"No.",3}  {"Name",-27}  {"Club",-24} " +
            $" {"R1",5}  {"R2",5}  {"R3",5}  {"R4",5}  {"R5",5}  {"R6",5} " +
            $" {"Total",7}  {"Average",7}",
        };
        var competitors = Competitors();
        for (int i = 0; i < competitors.Count; i++)
        {
            var (name, club, scores) = competitors[i];
            string line = $"{i + 1,3}  {name,-27}  {club,-24} ";
            foreach (int score in scores) line += $" {score,5} ";
            line += $" {scores.Sum(),7}  {Average(scores),7}";
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>
    /// The standings: the column headings, then a line for each of the
    /// thirty best competitors.
    /// </summary>
    public static List<string> StandingLines()
    {
        var lines = new List<string>
        {
            $"{"Rank",4}  {"Name",-27}  {"Club",-24} " +
            $" {"Total",7}  {"Average",7}  {"Medal",-9}",
        };
        string[] medals = { "Gold", "Silver", "Bronze" };
        var best = Competitors().OrderByDescending(c => c.Scores.Sum())
            .ThenBy(c => c.Name).Take(30).ToList();
        for (int i = 0; i < best.Count; i++)
        {
            var (name, club, scores) = best[i];
            string medal = i < 3 ? medals[i] : "";
            lines.Add($"{i + 1,4}  {name,-27}  {club,-24} " +
                $" {scores.Sum(),7}  {Average(scores),7}  {medal,-9}");
        }
        return lines;
    }

    // Two decimals with a point, whatever the culture of the thread is.
    private static string Average(int[] scores) => scores.Average()
        .ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    public static Document Build()
    {
        var doc = new Document
        {
            Title = "Example Valley Spring Open 2027: scores",
            Language = "en-US",
        };
        // The built-in monospaced font. It is embedded in the PDF.
        doc.Font = PdfFontFamily.Cousine;
        doc.FontSize = 10;

        // Landscape: 120 characters across. The 21 rows of the grid take
        // 504 points, which is what the margins leave of the 612.
        var rounds = doc.AddSection();
        rounds.PageSetup = new PageSetup
        {
            Size = PageSize.Letter,
            Landscape = true,
            // Top, right, bottom, left.
            Margins = new Margins(54, 36, 54, 36),
        };
        AddGrid(rounds, RoundColumns);
        AddLines(rounds, RoundTitle, RoundLines());

        // Portrait: 90 characters across, and the same 21 rows.
        var standings = doc.AddSection();
        standings.PageSetup = new PageSetup
        {
            Size = PageSize.Letter,
            Margins = new Margins(108, 36, 180, 36),
        };
        AddGrid(standings, StandingColumns);
        AddLines(standings, StandingTitle, StandingLines());

        return doc;
    }

    // The grid: a table of 21 rows, each exactly 24 points high, in a box
    // at a fixed place. It is in the header of the section, so it is drawn
    // on every page of the section, behind the text, and a screen reader
    // skips it.
    private static void AddGrid(Section section, int[] columns)
    {
        var margins = section.PageSetup.Margins;
        // Measured from the top-left corner of the paper.
        var frame = section.Header.AddTextFrame(
            left: margins.Left, top: margins.Top,
            width: columns.Sum() * CharacterWidth);
        frame.HorizontalReference = FrameReference.Page;
        frame.VerticalReference = FrameReference.Page;

        var grid = frame.AddTable();
        grid.Border = new PdfPen(PdfColor.FromGray(0.6), 0.5);
        // The table is nothing but its rows: no space above or beneath.
        grid.SpaceBefore = 0;
        grid.SpaceAfter = 0;
        foreach (int characters in columns)
        {
            grid.AddColumn(characters * CharacterWidth);
        }
        // The first row is for the title: one cell across all the columns.
        var title = grid.AddRow();
        title.AddCell("", columnSpan: columns.Length);
        title.Height = LineHeight;
        for (int row = 1; row < LinesOnAPage; row++)
        {
            grid.AddRow().Height = LineHeight;
        }
    }

    // The text: the title and the column headings at the top of every
    // page, and a new page whenever the 21 rows of the grid are full.
    private static void AddLines(Section section, string title,
        List<string> lines)
    {
        var bold = new TextStyle { Bold = true };
        int linesOnPage = 0;
        bool firstPage = true;
        foreach (string line in lines.Skip(1))
        {
            if (linesOnPage == LinesOnAPage)
            {
                section.AddPageBreak();
                linesOnPage = 0;
            }
            if (linesOnPage == 0)
            {
                // The title is a heading where the listing starts, and an
                // ordinary line on the pages that continue it. A heading is
                // larger than the text, so the title says its size itself:
                // 10 points, like every line of the listing, and bold.
                var top = firstPage
                    ? section.AddHeading(title, level: 1)
                    : section.AddParagraph(title + " (continued)");
                top.TextStyle = new TextStyle { Bold = true, FontSize = 10 };
                InARow(top);
                var headings = section.AddParagraph(lines[0]);
                headings.TextStyle = bold;
                InARow(headings);
                linesOnPage = 2;
                firstPage = false;
            }
            InARow(section.AddParagraph(line));
            linesOnPage++;
        }
    }

    // A line of text that is as high as a row of the grid, and starts one
    // character to the right of the first rule.
    private static void InARow(Paragraph paragraph)
    {
        paragraph.LineHeight = LineHeight;
        paragraph.SpaceBefore = 0;
        paragraph.SpaceAfter = 0;
        paragraph.LeftIndent = CharacterWidth;
    }
}

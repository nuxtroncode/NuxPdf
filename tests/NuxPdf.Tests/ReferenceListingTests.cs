using System.Text.RegularExpressions;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// Reference document 4, the fixed-width listing of samples/Reference/ScoreListing.cs: lines in a monospaced
/// font, each in a row of a ruled grid of 21 rows of exactly 24 points, on landscape pages and then on portrait
/// pages. The tests measure the rules and the lines of text in the saved file, and have another reader read
/// the text back.
/// </summary>
public static class ReferenceListingTests
{
    private const int Rows = ScoreListing.LinesOnAPage;
    private const double RowHeight = ScoreListing.LineHeight;
    /// <summary>The left edge of both grids: half an inch from the edge of the paper.</summary>
    private const double GridLeft = 36;
    private static readonly PdfColor RuleColor = PdfColor.FromGray(0.6);

    /// <summary>One of the two listings of the document.</summary>
    /// <param name="GridTop">Where the grid starts beneath the top edge of the paper.</param>
    /// <param name="FirstPage">The index of its first page in the document.</param>
    private sealed record Part(string Name, string Title, int[] Columns, List<string> Lines, double PaperWidth, double PaperHeight, double GridTop, int FirstPage, int PageCount)
    {
        public double GridWidth => Columns.Sum() * ScoreListing.CharacterWidth;
        public double GridRight => GridLeft + GridWidth;
        public IEnumerable<int> PageIndexes => Enumerable.Range(FirstPage, PageCount);

        /// <summary>Where the upright rules are: the two edges of the grid and the boundaries between its columns.</summary>
        public List<double> RuleXs()
        {
            var xs = new List<double> { GridLeft };
            foreach (int characters in Columns) xs.Add(xs[^1] + characters * ScoreListing.CharacterWidth);
            return xs;
        }

        /// <summary>The lines of text of each page: the title, the column headings, and nineteen lines of the listing.</summary>
        public List<List<string>> ExpectedPages()
        {
            const int onAPage = Rows - 2;
            var pages = new List<List<string>>();
            for (int from = 1; from < Lines.Count; from += onAPage)
            {
                var page = new List<string> { pages.Count == 0 ? Title : Title + " (continued)", Lines[0] };
                page.AddRange(Lines.Skip(from).Take(onAPage));
                pages.Add(page);
            }
            return pages;
        }
    }

    // Landscape: the paper is 792 wide and 612 high, and the grid starts 54 points beneath its top edge.
    private static Part Rounds => new("scores by round", ScoreListing.RoundTitle, ScoreListing.RoundColumns, ScoreListing.RoundLines(),
        ReferenceDocuments.LetterHeight, ReferenceDocuments.LetterWidth, GridTop: 54, FirstPage: 0, PageCount: 3);

    // Portrait: the grid starts 108 points beneath the top edge.
    private static Part Standings => new("standings", ScoreListing.StandingTitle, ScoreListing.StandingColumns, ScoreListing.StandingLines(),
        ReferenceDocuments.LetterWidth, ReferenceDocuments.LetterHeight, GridTop: 108, FirstPage: 3, PageCount: 2);

    private static IEnumerable<Part> Parts => new[] { Rounds, Standings };

    private static ReferenceDocuments.Built Listing => ReferenceDocuments.Get(ReferenceDocuments.Listing);
    private static List<PageContent> Pages => Listing.Pages;

    /// <summary>The lines of text of a page, top to bottom: everything that is not the grid.</summary>
    private static List<PageContent.Text> TextLines(PageContent page) => page.Texts.Where(text => text.Artifact is null).ToList();

    /// <summary>How much of a line its pieces cover between them: pieces that overlap or repeat count once.</summary>
    private static double Covered(IEnumerable<(double From, double To)> pieces)
    {
        double covered = 0, reached = double.NegativeInfinity;
        foreach (var (from, to) in pieces.OrderBy(piece => piece.From))
        {
            if (to <= reached) continue;
            covered += to - Math.Max(from, reached);
            reached = to;
        }
        return covered;
    }

    [Fact]
    public static void TheScoresAreOnLandscapePagesAndTheStandingsOnPortraitPages()
    {
        Equal(Rounds.PageCount + Standings.PageCount, Pages.Count, "Pages:");
        Equal(0, Listing.Warnings.Count, "Warnings:");
        foreach (var part in Parts)
            foreach (int index in part.PageIndexes)
                Equal((part.PaperWidth, part.PaperHeight), (Pages[index].Width, Pages[index].Height), $"Page {index + 1}, {part.Name}:");
        // Both are US Letter: the landscape pages are the paper turned on its side.
        Equal((792.0, 612.0), (Pages[0].Width, Pages[0].Height));
        Equal((612.0, 792.0), (Pages[^1].Width, Pages[^1].Height));
    }

    [Fact]
    public static void TheGridIsTwentyOneRowsOfExactlyTwentyFourPoints()
    {
        foreach (var part in Parts)
            foreach (int index in part.PageIndexes)
            {
                string where = $"Page {index + 1}, {part.Name}:";
                var level = Pages[index].Lines.Where(line => line.IsHorizontal).ToList();

                // Twenty-two rules for twenty-one rows, each 24 points beneath the one before: 504 points in all.
                var ys = level.Select(line => Math.Round(line.Y1, 4)).Distinct().Order().ToList();
                Assert.Equal(Enumerable.Range(0, Rows + 1).Select(row => part.GridTop + row * RowHeight), ys);
                Equal(504.0, ys[^1] - ys[0], where);

                // Every rule runs from the left edge of the grid to its right edge, in pieces of one cell each.
                foreach (var rule in level.GroupBy(line => Math.Round(line.Y1, 4)))
                {
                    var pieces = rule.Select(line => (line.X1, line.X2)).Distinct().ToList();
                    Near(GridLeft, pieces.Min(piece => piece.X1), where);
                    Near(part.GridRight, pieces.Max(piece => piece.X2), where);
                    Near(part.GridWidth, Covered(pieces), $"{where} the pieces of the rule at {rule.Key} together are");
                }
            }
    }

    [Fact]
    public static void TheUprightRulesAreAtTheColumnsOfTheGrid()
    {
        foreach (var part in Parts)
            foreach (int index in part.PageIndexes)
            {
                string where = $"Page {index + 1}, {part.Name}:";
                var upright = Pages[index].Lines.Where(line => line.IsVertical).ToList();
                var expected = part.RuleXs();

                Assert.Equal(expected, upright.Select(line => Math.Round(line.X1, 4)).Distinct().Order().ToList());
                Near(part.GridRight, expected[^1], where);
                foreach (var rule in upright.GroupBy(line => Math.Round(line.X1, 4)))
                {
                    var pieces = rule.Select(line => (line.Y1, line.Y2)).Distinct().ToList();
                    // The two edges run down all 21 rows. The rules between the columns start beneath the first row,
                    // which is one cell across the grid for the title.
                    bool edge = rule.Key == expected[0] || rule.Key == expected[^1];
                    double top = part.GridTop + (edge ? 0 : RowHeight);
                    Near(top, pieces.Min(piece => piece.Y1), $"{where} the rule at {rule.Key} starts at");
                    Near(part.GridTop + Rows * RowHeight, pieces.Max(piece => piece.Y2), $"{where} the rule at {rule.Key} ends at");
                    Near(part.GridTop + Rows * RowHeight - top, Covered(pieces), $"{where} the pieces of the rule at {rule.Key} together are");
                }
            }
    }

    [Fact]
    public static void TheGridIsInTheSamePlaceOnEveryPageOfTheSameOrientation()
    {
        static List<(double, double, double, double)> Rules(PageContent page) =>
            page.Lines.Select(line => (Math.Round(line.X1, 4), Math.Round(line.Y1, 4), Math.Round(line.X2, 4), Math.Round(line.Y2, 4))).Order().ToList();

        foreach (var part in Parts)
        {
            var first = Rules(Pages[part.FirstPage]);
            Assert.True(first.Count > 0);
            foreach (int index in part.PageIndexes.Skip(1))
                Assert.Equal(first, Rules(Pages[index]));
        }
        // The two grids are different: a page of one orientation does not have the grid of the other.
        Assert.NotEqual(Rules(Pages[Rounds.FirstPage]), Rules(Pages[Standings.FirstPage]));
    }

    [Fact]
    public static void TheGridIsDrawnWithAThinGreyPenAndIsDecoration()
    {
        Assert.All(Pages, page =>
        {
            Assert.All(page.Lines, line =>
            {
                Equal((0.5, RuleColor, false), (line.Width, line.Color, line.Dashed));
                // It is in the header of its section: on every page, and skipped by a screen reader.
                Equal("Header", line.Artifact);
            });
            Equal((0, 0), (page.Fills.Count, page.Pictures.Count));
        });
    }

    [Fact]
    public static void EveryLineOfTextStandsInItsRowOfTheGrid()
    {
        foreach (var part in Parts)
        {
            var expected = part.ExpectedPages();
            Equal(part.PageCount, expected.Count, $"Pages of the {part.Name}:");
            for (int page = 0; page < part.PageCount; page++)
            {
                var lines = TextLines(Pages[part.FirstPage + page]);
                // Character for character, with the spaces a line starts with: they are ordinary spaces in the file.
                Assert.Equal(expected[page].Select(line => line.TrimEnd()), lines.Select(line => line.Value.TrimEnd()));
                // The builder counts the lines: a page that is not the last one of its listing is full.
                if (page < part.PageCount - 1) Equal(Rows, lines.Count, $"Lines on page {part.FirstPage + page + 1}:");

                for (int row = 0; row < lines.Count; row++)
                {
                    var line = lines[row];
                    string where = $"Page {part.FirstPage + page + 1}, line {row + 1}:";
                    // The line is 24 points high and its top is the rule above its row.
                    Near(part.GridTop + row * RowHeight, line.TopOfLine(RowHeight), $"{where} the top of the line is at");
                    // It starts one character to the right of the first rule and ends before the last.
                    Near(GridLeft + ScoreListing.CharacterWidth, line.X, $"{where} it starts at");
                    Assert.True(line.Right < part.GridRight, $"{where} it ends at {line.Right:0.###}, past the grid.");
                    // The title and the column headings are bold.
                    Equal((row < 2 ? "Cousine-Bold" : "Cousine-Regular", 10.0, PdfColor.Black), (line.Font, line.Size, line.Color), where);
                }
                // Where the listing starts its title is a heading; everywhere else a line is a paragraph.
                Assert.Equal(lines.Select((_, row) => page == 0 && row == 0 ? "H1" : "P"), lines.Select(line => line.Tag));
            }
        }
    }

    [Fact]
    public static void NoCharacterTouchesARuleOfTheGrid()
    {
        foreach (var part in Parts)
            foreach (int index in part.PageIndexes)
            {
                var lines = TextLines(Pages[index]);
                // Monospaced: every character of every line is as wide as every other, and that is 6 points.
                var widths = lines.Select(line => line.Width / line.Value.Length).ToList();
                Assert.All(widths, width => Assert.True(Math.Abs(width - ScoreListing.CharacterWidth) < 0.01, $"A character is {width} points wide."));

                // The first row has no rules between the columns; the title runs across them.
                var inner = part.RuleXs().Skip(1).SkipLast(1).ToList();
                foreach (var line in lines.Skip(1))
                {
                    string text = line.Value;
                    double width = line.Width / text.Length;
                    for (int i = 0; i < text.Length; i++)
                    {
                        if (text[i] == ' ') continue;
                        double left = line.X + i * width, right = left + width;
                        // At least 4 of the 6 points of the space beside a rule are clear on either side of it.
                        Assert.All(inner, rule => Assert.True(rule <= left - 4 || rule >= right + 4,
                            $"Page {index + 1}: '{text[i]}' in \"{text.Trim()}\" is from {left:0.##} to {right:0.##}, at the rule at {rule}."));
                    }
                }
            }
    }

    /// <summary>What a reader gave for a page, as lines without the empty ones.</summary>
    private static List<string> ReadLines(int pageNumber) =>
        IndependentReader.RawTextOf(Listing.Pdf, page: pageNumber).Split('\n').Select(line => line.TrimEnd('\r', '\f')).Where(line => line.Trim().Length > 0).ToList();

    [Fact]
    public static void AnotherReaderFindsEveryLineOfEveryPage()
    {
        // Any reader: the lines in order, with each run of spaces made one, because a reader may do that itself.
        static string Flat(string line) => Regex.Replace(line, @"\s+", " ").Trim();
        foreach (var part in Parts)
        {
            var expected = part.ExpectedPages();
            for (int page = 0; page < part.PageCount; page++)
                Assert.Equal(expected[page].Select(Flat), ReadLines(part.FirstPage + page + 1).Select(Flat));
        }
    }

    [Fact]
    public static void AnotherReaderKeepsTheColumnsLinedUp()
    {
        // Read once first: with no reader at all, this is what skips the test, or fails it in CI, and says why.
        ReadLines(1);
        // pdftotext makes one space of several and drops the spaces a line starts with, so it cannot show where
        // the columns are. PDFBox, which CI runs, gives the characters as they are in the file.
        Assert.SkipUnless(IndependentReader.Name == IndependentReader.PdfBox,
            $"{IndependentReader.Name} does not keep runs of spaces; the columns are checked with Apache PDFBox.");

        foreach (var part in Parts)
        {
            var expected = part.ExpectedPages();
            for (int page = 0; page < part.PageCount; page++)
            {
                // Character for character: every column starts at the same offset on every line.
                var read = ReadLines(part.FirstPage + page + 1).Select(line => line.TrimEnd()).ToList();
                Assert.Equal(expected[page].Select(line => line.TrimEnd()), read);
            }
        }
    }

    [Fact]
    public static void TheExpectedLinesHaveTheirColumnsAtTheSameOffsets()
    {
        // What the two tests above compare with is itself lined up: in every line of a listing, the two characters
        // on either side of each column boundary are spaces.
        foreach (var part in Parts)
        {
            int boundary = -1;      // the text starts one character inside the grid
            foreach (int characters in part.Columns.SkipLast(1))
            {
                boundary += characters;
                Assert.All(part.Lines, line => Assert.True(
                    (boundary - 1 >= line.Length || line[boundary - 1] == ' ') && (boundary >= line.Length || line[boundary] == ' '),
                    $"\"{line}\" has text at the column boundary after character {boundary}."));
            }
            Assert.All(part.Lines, line => Assert.True(line.Length <= part.Columns.Sum() - 2, $"\"{line}\" is longer than the grid is wide."));
        }
    }
}

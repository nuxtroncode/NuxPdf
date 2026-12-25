using System.Text.RegularExpressions;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// Reference document 2, the directory report of samples/Reference/DirectoryReport.cs: a logo beside the title,
/// a table of 120 people over several pages with its header row on each, lines in two colours, a second part on
/// a page of its own, and "Page N of M" in the footer of every page.
/// </summary>
public static class ReferenceReportTests
{
    /// <summary>The margins of the page, which are the default: an inch on every side.</summary>
    private const double Left = 72, Right = 540, Top = 72, Bottom = 720;

    private static readonly PdfColor Navy = PdfColor.FromHex("#1F3A5F"), Shade = PdfColor.FromHex("#DCE6F2"), LightGrey = PdfColor.FromGray(0.75);
    private static readonly string[] Headings = { "No.", "Name", "Department", "Ext.", "Status" };

    private static ReferenceDocuments.Built Report => ReferenceDocuments.Get(ReferenceDocuments.Report);
    private static List<PageContent> Pages => Report.Pages;

    private static bool Same(PdfColor a, PdfColor b) => Math.Abs(a.R - b.R) < 0.001 && Math.Abs(a.G - b.G) < 0.001 && Math.Abs(a.B - b.B) < 0.001;

    /// <summary>The pages that have rows of the table of people: all but the last, which has the departments.</summary>
    private static IEnumerable<PageContent> PeoplePages => Pages.Take(Pages.Count - 1);

    /// <summary>The numbers in the first column of the people table on a page, in the order they are drawn.</summary>
    private static List<PageContent.Text> RowNumbers(PageContent page) =>
        page.Texts.Where(text => text.Tag == "TD" && Regex.IsMatch(text.Value, @"^\d+$") && Math.Abs(text.Right - (Left + 36 - 4)) < 0.01).ToList();

    [Fact]
    public static void ItIsSeveralPagesOfLetterPaper()
    {
        Assert.True(Pages.Count >= 4, $"A table of 120 people takes several pages; the report has {Pages.Count}.");
        Assert.All(Pages, page => Equal((ReferenceDocuments.LetterWidth, ReferenceDocuments.LetterHeight), (page.Width, page.Height)));
        Equal(0, Report.Warnings.Count, "Warnings:");
    }

    [Fact]
    public static void TheFooterIsAtTheSameHeightOnEveryPageAndCountsThePages()
    {
        double? baseline = null;
        for (int number = 1; number <= Pages.Count; number++)
        {
            var footer = Pages[number - 1].Texts.Where(text => text.Artifact == "Footer").ToList();
            Equal(2, footer.Count, $"Runs of text in the footer of page {number}:");
            var (name, count) = (footer[0], footer[1]);

            Equal("Staff directory", name.Value);
            Equal($"Page {number} of {Pages.Count}", count.Value);
            // The name at the left margin, the page count ending at the right margin: a right tab stop.
            Near(Left, name.X);
            Near(Right, count.Right, $"\"{count.Value}\" ends at");
            Equal((9.0, PdfColor.DarkGray), (count.Size, count.Color));

            // One baseline for both, beneath the text area and on the paper.
            Equal(name.Y, count.Y);
            Assert.InRange(count.Y, Bottom, ReferenceDocuments.LetterHeight - 18);
            baseline ??= count.Y;
            Assert.True(Math.Abs(count.Y - baseline.Value) < 0.0001, $"The footer of page {number} has its baseline at {count.Y}; on page 1 it is at {baseline}.");
        }
        // Nothing but the footer is drawn beneath the text area.
        Assert.All(Pages, page => Assert.All(page.Texts.Where(text => text.Artifact != "Footer"), text => Assert.True(text.Box.Bottom <= Bottom + 0.01, $"\"{text.Value}\" runs into the bottom margin.")));
    }

    [Fact]
    public static void TheLogoIsBesideTheTitle()
    {
        var logo = Assert.Single(Pages[0].Pictures);
        Assert.All(Pages.Skip(1), page => Assert.Empty(page.Pictures));

        // At the top-left corner of the text area, 72 points wide; logo.png is twice as wide as it is high.
        Equal(new PdfRect(Left, Top, 72, 36), logo.Area);
        Equal("Figure", logo.Tag);
        var title = Assert.Single(Pages[0].Texts, text => text.Tag == "H1");
        Equal("Staff directory", title.Value);
        // Beside it: to the right of the picture, and on a line that the picture reaches.
        Assert.True(title.X >= logo.Area.Right, "The title starts under or over the logo, not beside it.");
        Assert.InRange(title.Y, logo.Area.Y, logo.Area.Bottom);
    }

    [Fact]
    public static void TheHeaderRowIsShadedAndIsAtTheTopOfTheTableOnEveryPage()
    {
        int page = 0;
        foreach (var content in PeoplePages)
        {
            page++;
            var headings = content.Texts.Where(text => Headings.Contains(text.Value) && Same(text.Color, Navy)).ToList();
            Assert.Equal(Headings, headings.Select(text => text.Value).ToArray());
            Assert.All(headings, heading => Equal(("Arimo-Bold", headings[0].Y), (heading.Font, heading.Y)));
            // Header cells for a screen reader where the table starts; where the row is repeated it is decoration.
            Assert.All(headings, heading => Equal(page == 1 ? "TH" : "Artifact", heading.Tag, $"Page {page}, \"{heading.Value}\":"));

            // The shading is behind the headings, from margin to margin.
            var shading = content.Fills.Where(fill => Same(fill.Color, Shade)).ToList();
            Equal(Headings.Length, shading.Count, $"Shaded cells on page {page}:");
            Near(Left, shading.Min(fill => fill.Area.X));
            Near(Right, shading.Max(fill => fill.Area.Right));
            Assert.All(shading, fill => Assert.InRange(headings[0].Y, fill.Area.Y, fill.Area.Bottom));

            // It is above every row of people on the page, and on the later pages it is the first thing in the text area.
            var numbers = RowNumbers(content);
            Assert.True(numbers.Count > 0, $"Page {page} has no rows of people.");
            Assert.True(headings[0].Y < numbers.Min(number => number.Y), $"On page {page} the header row is not above the rows.");
            if (page > 1) Near(Top, shading[0].Area.Y, $"The header row on page {page} starts at");
        }
        // The last page has the other table, whose header row has the default shade.
        Assert.DoesNotContain(Pages[^1].Fills, fill => Same(fill.Color, Shade));
    }

    [Fact]
    public static void TheHundredAndTwentyPeopleAreInOrderAcrossThePages()
    {
        var people = DirectoryReport.People();
        Equal(120, people.Count);

        // The numbers, right-aligned in the first column, run from 1 to 120 through the pages.
        var numbers = PeoplePages.SelectMany(RowNumbers).Select(text => int.Parse(text.Value)).ToList();
        Assert.Equal(Enumerable.Range(1, 120), numbers);

        // And every name is there once, in bold, in the order of the list.
        var names = PeoplePages.SelectMany(page => page.Texts).Where(text => text.Tag == "TD" && text.Font == "Arimo-Bold" && text.Value.Contains(", ")).Select(text => text.Value).ToList();
        Assert.Equal(people.Select(person => person.Name), names);
    }

    [Fact]
    public static void TheLinesOfThePeopleTableAreSetForEachSideInTwoColours()
    {
        int light = 0, strong = 0;
        foreach (var page in PeoplePages)
        {
            // Lines above and beneath only: the table has no upright lines at all.
            var lines = page.Lines.Where(line => line.Artifact == "").ToList();
            Assert.All(lines, line => Assert.True(line.IsHorizontal, "The people table has an upright line."));
            Assert.All(lines, line => Assert.True(
                (Same(line.Color, Navy) && line.Width == 1.25) || (Same(line.Color, LightGrey) && line.Width == 0.5),
                $"A line of the table is {line.Width} wide in {line.Color}."));

            // Each line runs across the whole table: its pieces, one for a cell, join from margin to margin.
            foreach (var level in lines.GroupBy(line => (Math.Round(line.Y1, 3), line.Color)))
            {
                Near(Left, level.Min(line => line.X1));
                Near(Right, level.Max(line => line.X2));
                Near(Right - Left, level.Select(line => (line.X1, line.X2)).Distinct().Sum(piece => piece.X2 - piece.X1), "The pieces of a line together are as long as");
                if (Same(level.Key.Color, Navy)) strong++; else light++;
            }
        }
        // A thin grey line under each person but the last. A strong navy line above and beneath the header row on
        // each of the pages, and one more under the last person.
        Equal(119, light, "Thin grey lines:");
        Equal(2 * PeoplePages.Count() + 1, strong, "Strong navy lines:");
    }

    [Fact]
    public static void PeopleOnLeaveAreBoldRedAndUnderlined()
    {
        int expected = DirectoryReport.People().Count(person => person.OnLeave);
        Assert.True(expected > 0);
        int found = 0;
        foreach (var page in PeoplePages)
            foreach (var status in page.Texts.Where(text => text.Value == "On leave" && text.Tag == "TD"))
            {
                found++;
                Equal(("Arimo-Bold", PdfColor.Red), (status.Font, status.Color));
                // The underline: a line in the colour of the text, as long as the text, just beneath its baseline.
                var underline = Assert.Single(page.Lines, line => line.IsHorizontal && line.Color == PdfColor.Red && line.Y1 > status.Y && line.Y1 - status.Y < 3);
                Near(status.X, underline.X1);
                Near(status.Right, underline.X2);
            }
        Equal(expected, found, "People on leave:");
    }

    [Fact]
    public static void TheFootnoteMarkIsSmallAndRaised()
    {
        var first = Pages[0];
        var leads = DirectoryReport.People().Where(person => person.TeamLead).ToList();
        Equal(5, leads.Count);
        foreach (var lead in leads)
        {
            var name = Assert.Single(first.Texts, text => text.Value == lead.Name);
            // Directly after the name: smaller than the 11 points of the text, and standing above its baseline.
            var mark = Assert.Single(first.Texts, text => text.Value == "1" && Math.Abs(text.X - name.Right) < 1 && Math.Abs(text.Y - name.Y) < 6 && text.Size < 11);
            Assert.InRange(mark.Size, 6, 8);
            Assert.True(mark.Y < name.Y - 2, $"The mark after {lead.Name} is not raised: its baseline is {mark.Y} and the name's {name.Y}.");
        }
        // The note that the mark points to is beneath the table, with the same mark in front.
        var note = Assert.Single(Pages.SelectMany(page => page.Texts), text => text.Value.Contains("Leads the team"));
        Equal(9.0, note.Size);
    }

    [Fact]
    public static void TheSecondPartStartsOnAPageOfItsOwn()
    {
        var last = Pages[^1];
        var before = Pages[^2];

        // "Departments" is the first thing in the text area of the last page.
        var content = last.Texts.Where(text => text.Artifact is null).ToList();
        Equal(("Departments", "H2"), (content[0].Value, content[0].Tag));
        Assert.InRange(content[0].Box.Y, Top, Top + 12);
        Assert.DoesNotContain(Pages.Take(Pages.Count - 1).SelectMany(page => page.Texts), text => text.Value == "Departments");

        // The page before it was not full, so the new page is the builder's page break and not the end of a page.
        double used = before.Texts.Where(text => text.Artifact is null).Max(text => text.Box.Bottom);
        Assert.True(used < Bottom - 100, $"The page before the second part is full down to {used:0.#}, so nothing shows that the break was asked for.");

        // The table of departments: its header cells, and a line around every cell.
        Assert.Equal(new[] { "Department", "People", "On leave" }, last.Texts.Where(text => text.Tag == "TH").Select(text => text.Value).ToArray());
        Assert.Contains(last.Lines, line => line.IsVertical);
        Assert.All(DirectoryReport.Departments, department => Assert.Single(last.Texts, text => text.Value == department && text.Tag == "TD"));
    }

    [Fact]
    public static void AnotherReaderFindsPageNOfMOnEveryPage()
    {
        var pageOf = new Regex(@"Page (\d+) of (\d+)");
        for (int number = 1; number <= Pages.Count; number++)
        {
            string text = IndependentReader.TextOf(Report.Pdf, page: number);

            var found = Assert.Single(pageOf.Matches(text));
            Equal($"Page {number} of {Pages.Count}", found.Value);
            Assert.Contains("Staff directory", text);
        }
        // And the people are where the pages say: the first on the first page, the last on the last page of the table.
        var people = DirectoryReport.People();
        Assert.Contains(people[0].Name, IndependentReader.TextOf(Report.Pdf, page: 1));
        string lastOfTable = IndependentReader.TextOf(Report.Pdf, page: Pages.Count - 1);
        Assert.Contains("120 " + people[^1].Name, lastOfTable);
        Assert.Contains("Leads the team of the department.", lastOfTable);
        Assert.Contains("Departments Department People On leave", IndependentReader.TextOf(Report.Pdf, page: Pages.Count));
    }
}

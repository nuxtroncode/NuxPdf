using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// Reference document 5, the filled-in form of samples/Reference/FilledForm.cs: one page with a rule across it,
/// labels with underlined values, indented paragraphs, a shaded table with rows of an exact height and lines set
/// for each side, and a line each for a signature and a date.
/// </summary>
public static class ReferenceFormTests
{
    /// <summary>The margins of the page, which are the default: an inch on every side.</summary>
    private const double Left = 72, Right = 540;
    /// <summary>Where the values start: the tab stop of the builder, from the left margin.</summary>
    private const double ValueTab = 110;
    /// <summary>The indents of the declaration: half an inch on both sides, and a quarter more for a first line.</summary>
    private const double Indent = 36, FirstLine = 18;
    /// <summary>The exact height of a row of the table for the office.</summary>
    private const double RowHeight = 22;

    private static ReferenceDocuments.Built Form => ReferenceDocuments.Get(ReferenceDocuments.Form);
    private static PageContent Page => Form.Pages[0];

    private static List<PageContent.Line> Level(Func<PageContent.Line, bool> which) =>
        Page.Lines.Where(line => line.IsHorizontal && which(line)).OrderBy(line => line.Y1).ThenBy(line => line.X1).ToList();

    [Fact]
    public static void ItIsOnePageOfLetterPaper()
    {
        Equal(1, Form.Pages.Count, "Pages:");
        Equal((ReferenceDocuments.LetterWidth, ReferenceDocuments.LetterHeight), (Page.Width, Page.Height));
        Equal(0, Form.Warnings.Count, "Warnings:");
        Equal("Membership renewal", Assert.Single(Page.Texts, text => text.Tag == "H1").Value);
        Assert.Equal(new[] { "Declaration", "For the office" }, Page.Texts.Where(text => text.Tag == "H2").Select(text => text.Value).ToArray());
    }

    [Fact]
    public static void ARuleRunsAcrossThePageBeneathTheLineOfTheOrganisation()
    {
        // The bottom line of a paragraph: from margin to margin, one point wide.
        var rule = Assert.Single(Level(line => line.Width == 1 && Math.Abs(line.X1 - Left) < 0.01 && Math.Abs(line.X2 - Right) < 0.01));
        var organisation = Assert.Single(Page.Texts, text => text.Value.StartsWith("Example Valley Residents' Association"));

        // Beneath that paragraph's text, and above the first field.
        Assert.InRange(rule.Y1, organisation.Box.Bottom, organisation.Box.Bottom + 8);
        Assert.True(rule.Y1 < Page.Texts.Single(text => text.Shown == FilledForm.Fields[0].Label).Box.Y, "The rule is not above the first field.");
        Equal((PdfColor.Black, false), (rule.Color, rule.Dashed));
        Assert.NotNull(rule.Artifact);
    }

    [Fact]
    public static void EveryValueIsFilledInAtTheTabStopAndUnderlined()
    {
        double previous = 0;
        foreach (var (label, value) in FilledForm.Fields)
        {
            var labelText = Assert.Single(Page.Texts, text => text.Shown == label);
            var valueText = Assert.Single(Page.Texts, text => text.Shown == value);

            // The label in bold at the margin, the value on its line at the tab stop, each field beneath the one before.
            Equal(("Arimo-Bold", "Arimo-Regular"), (labelText.Font, valueText.Font));
            Near(Left, labelText.X);
            Near(Left + ValueTab, valueText.X, $"\"{value}\" starts at");
            Equal(labelText.Y, valueText.Y);
            Assert.True(labelText.Y > previous, $"\"{label}\" is not beneath the field before it.");
            previous = labelText.Y;

            // The underline: a line as long as the value, just beneath its baseline. The label has none.
            var underline = Assert.Single(Level(line => line.Y1 > valueText.Y && line.Y1 - valueText.Y < 3));
            Near(valueText.X, underline.X1, $"The underline of \"{value}\" starts at");
            // It ends where the value ends. The address has "PA 16000": the kerning between "A" and the space is in
            // what is measured as it is in what is drawn (ReferenceDefectTests.ALineIsAsWideAsItIsDrawn).
            Near(valueText.ShownRight, underline.X2, $"The underline of \"{value}\" ends at");
            Assert.InRange(underline.Width, 0.4, 1);
        }
    }

    [Fact]
    public static void TheDeclarationIsIndentedOnBothSides()
    {
        var heading = Page.Texts.Single(text => text.Value == "Declaration");
        var after = Page.Texts.Single(text => text.Value == "For the office");
        var words = Page.Texts.Where(text => text.Y > heading.Y && text.Y < after.Y - 20).ToList();
        var lines = words.GroupBy(text => Math.Round(text.Y, 2)).OrderBy(line => line.Key).ToList();

        // Two paragraphs of two lines each.
        Equal(4, lines.Count, "Lines of the declaration:");
        for (int i = 0; i < lines.Count; i++)
        {
            bool firstOfParagraph = i % 2 == 0;
            // A first line starts a quarter of an inch further in than the lines after it.
            Near(Left + Indent + (firstOfParagraph ? FirstLine : 0), lines[i].Min(text => text.X), $"Line {i + 1} of the declaration starts at");
            // A full line is justified: it ends at the right indent exactly. A last line ends before it.
            double end = lines[i].Max(text => text.ShownRight);
            if (firstOfParagraph) Near(Right - Indent, end, $"Line {i + 1} of the declaration ends at");
            else Assert.True(end < Right - Indent, $"Line {i + 1} of the declaration ends at {end:0.###}, past the right indent.");
        }
        Assert.StartsWith("I", lines[0].OrderBy(text => text.X).First().Value);
    }

    [Fact]
    public static void TheTableForTheOfficeHasRowsOfExactlyTwentyTwoPoints()
    {
        var shading = Page.Fills.OrderBy(fill => fill.Area.Y).ThenBy(fill => fill.Area.X).ToList();
        // Four rows of three cells.
        Equal(12, shading.Count, "Shaded cells:");
        var tops = shading.Select(fill => Math.Round(fill.Area.Y, 3)).Distinct().ToList();
        Equal(4, tops.Count, "Rows:");

        Assert.All(shading, fill => Near(RowHeight, fill.Area.Height, "A row is high"));
        for (int row = 1; row < tops.Count; row++) Near(RowHeight, tops[row] - tops[row - 1], $"From row {row} to row {row + 1}:");
        // The columns: 150 points, what is left, and 120 points, from margin to margin.
        Assert.Equal(new[] { Left, Left + 150, Right - 120 }, shading.Take(3).Select(fill => Math.Round(fill.Area.X, 3)).ToArray());
        Near(Right, shading[2].Area.Right);
        // The header row is darker than the rows beneath it.
        Assert.All(shading.Take(3), fill => Equal(PdfColor.FromGray(0.8), fill.Color));
        Assert.All(shading.Skip(3), fill => Equal(PdfColor.FromGray(0.93), fill.Color));

        // The text of each row is inside its row, although the row is lower than the text would make it.
        string[][] rows = { new[] { "Step", "Note", "Initials" }, new[] { "Received", "By post, 2 April 2027" }, new[] { "Fee paid" }, new[] { "Entered in the register" } };
        for (int row = 0; row < rows.Length; row++)
            foreach (string cell in rows[row])
            {
                var text = Assert.Single(Page.Texts, text => text.Shown == cell);
                Assert.True(text.Box.Y >= tops[row] && text.Box.Bottom <= tops[row] + RowHeight, $"\"{cell}\" is not inside row {row + 1}: {text.Box}.");
                Equal(row == 0 ? "TH" : "TD", text.Tag, cell);
            }
    }

    [Fact]
    public static void TheLinesOfTheTableAreSetForEachSide()
    {
        double top = Page.Fills.Min(fill => fill.Area.Y), bottom = Page.Fills.Max(fill => fill.Area.Bottom);
        var lines = Page.Lines.Where(line => line.Artifact == "" && line.Y1 >= top - 0.01 && line.Y2 <= bottom + 0.01).ToList();
        var level = lines.Where(line => line.IsHorizontal).ToList();
        var upright = lines.Where(line => line.IsVertical).ToList();
        Equal(lines.Count, level.Count + upright.Count);

        bool Strong(PageContent.Line line) => line.Color == PdfColor.Black && line.Width == 1;
        bool Thin(PageContent.Line line) => line.Color == PdfColor.Gray && line.Width == 0.5;
        List<PageContent.Line> At(double y) => level.Where(line => Math.Abs(line.Y1 - y) < 0.01).ToList();

        // Strong above the header row, beneath it, and beneath the last row; thin between the other rows.
        Assert.All(At(top), line => Assert.True(Strong(line)));
        Assert.Contains(At(top + RowHeight), Strong);
        Assert.All(At(top + 2 * RowHeight), line => Assert.True(Thin(line)));
        Assert.All(At(top + 3 * RowHeight), line => Assert.True(Thin(line)));
        Assert.Contains(At(bottom), Strong);
        foreach (double y in new[] { top, top + RowHeight, top + 2 * RowHeight, top + 3 * RowHeight, bottom })
        {
            Near(Left, At(y).Min(line => line.X1), $"The line at {y:0.###} starts at");
            Near(Right, At(y).Max(line => line.X2), $"The line at {y:0.###} ends at");
        }

        // Thin lines between the columns, and none at the two sides of the table.
        Assert.All(upright, line => Assert.True(Thin(line)));
        Assert.Equal(new[] { Left + 150, Right - 120 }, upright.Select(line => Math.Round(line.X1, 3)).Distinct().Order().ToArray());
        Near(4 * RowHeight, upright.Where(line => Math.Abs(line.X1 - (Left + 150)) < 0.01).Sum(line => line.Length), "The line after the first column is, in all,");
    }

    [Fact]
    public static void ThereIsALineToSignOnAndALineForTheDate()
    {
        double tableBottom = Page.Fills.Max(fill => fill.Area.Bottom);
        var lines = Level(line => line.Y1 > tableBottom + 1);
        Equal(2, lines.Count, "Lines beneath the table:");
        var (sign, date) = (lines[0], lines[1]);

        // Side by side on one level: 260 points to sign on, a gap, and 150 points for the date.
        Equal(sign.Y1, date.Y1);
        Near(Left, sign.X1);
        Near(260, sign.Length);
        Near(Left + 260 + 40, date.X1);
        Near(150, date.Length);
        // Each is the underline of a tab, and is decoration. An underline is an eighteenth of the size of its text
        // wide: 0.61 points for the 11 points of this text, where the cell borders that drew the lines before
        // NUXPDF-30 were 1 point.
        Assert.All(lines, line => Equal((PdfColor.Black, Math.Round(11 / 18.0, 4), ""), (line.Color, line.Width, line.Artifact)));

        // Room to sign: nothing is drawn in the 50 points above the lines.
        Assert.DoesNotContain(Page.Texts, text => text.Box.Bottom > sign.Y1 - 50 && text.Box.Y < sign.Y1);
        Assert.True(tableBottom < sign.Y1 - 50, "The table reaches into the room to sign.");
        // What each line is for is written beneath it.
        var signLabel = Assert.Single(Page.Texts, text => text.Shown == "Signature of the member");
        var dateLabel = Assert.Single(Page.Texts, text => text.Shown == "Date");
        Assert.True(signLabel.Box.Y > sign.Y1 && signLabel.X >= sign.X1 && signLabel.ShownRight <= sign.X2, "\"Signature of the member\" is not beneath its line.");
        Assert.True(dateLabel.Box.Y > date.Y1 && dateLabel.X >= date.X1 && dateLabel.ShownRight <= date.X2, "\"Date\" is not beneath its line.");
        // And it all fits on the page, above the bottom margin.
        Assert.True(signLabel.Box.Bottom < ReferenceDocuments.LetterHeight - 72);
    }

    [Fact]
    public static void AnotherReaderFindsEveryLabelWithItsValue()
    {
        string text = IndependentReader.TextOf(Form.Pdf);

        int from = 0;
        foreach (var (label, value) in FilledForm.Fields)
        {
            int at = text.IndexOf($"{label} {value}", from, StringComparison.Ordinal);
            Assert.True(at >= 0, $"\"{label} {value}\" is not in the text after position {from}. The text is: {text}");
            from = at;
        }
        Assert.StartsWith("Membership renewal Example Valley Residents' Association, form M-1", text);
        Assert.Contains("I confirm that the details above are correct", text);
        Assert.Contains("Signature of the member Date", text);
    }
}

using NuxPdf;
using NuxPdf.Layout;
using Xunit;

/// <summary>
/// What building the reference documents of samples/Reference showed that NuxPdf did wrongly. Each test is
/// the smallest document that showed one defect and asserts the right behaviour. All of them are fixed.
/// </summary>
public static class ReferenceDefectTests
{
    private static PageContent FirstPage(Document doc) => PageContent.OfAll(doc.Render().ToArray())[0];

    // samples/Reference/ScoreListing.cs wrote the first space of a line as a no-break space because of this, until
    // NUXPDF-30 fixed it: the spaces that wait before a word were put on the line only when it had something on it.
    [Fact]
    public static void AParagraphKeepsTheSpacesItStartsWith()
    {
        // Two lines of a listing in a monospaced font. The numbers stand at the right of a column of three
        // characters, as string.Format("{0,3}", 7) writes them.
        var doc = new Document();
        doc.Font = PdfFontFamily.Cousine;
        var section = doc.AddSection();
        section.AddParagraph("100 points");
        section.AddParagraph("  7 points");
        var lines = FirstPage(doc).Texts;
        Assert.Equal(2, lines.Count);
        Assert.Equal("100 points", lines[0].Value);

        Assert.Equal("  7 points", lines[1].Value);
        // So the 7 is under the last 0, and both lines end at the same place.
        Assert.Equal(lines[0].Right, lines[1].Right, tolerance: 0.01);
    }

    // The spaces between the words of a line are kept too, which is what a fixed-width listing relies on.
    [Fact]
    public static void AParagraphKeepsTheSpacesBetweenItsWords()
    {
        var doc = new Document();
        doc.Font = PdfFontFamily.Cousine;
        doc.FontSize = 10;
        doc.AddSection().AddParagraph("a    b  c");

        var line = Assert.Single(FirstPage(doc).Texts);

        Assert.Equal("a    b  c", line.Value);
        // Nine characters, each 6 points wide at size 10.
        Assert.Equal(9 * 6.0, line.Width, tolerance: 0.1);
    }

    // A fixed-width listing whose lines start with a no-break space gave a reader no ordinary space at all: in Cousine the two
    // are one glyph, which was read as the one it was first used for (NUXPDF-41). Now each is read as itself (NUXPDF-311).
    [Theory]
    [InlineData("12\u00A0km to go")]
    [InlineData("to go 12\u00A0km")]
    public static void ASpaceAndANoBreakSpaceAreReadAsThemselvesInTheSameFont(string text)
    {
        var doc = new Document();
        doc.Font = PdfFontFamily.Cousine;
        doc.AddSection().AddParagraph(text);

        // What the saved file says its glyphs stand for: the text of the run, through the font's /ToUnicode map.
        Assert.Equal(text, Assert.Single(FirstPage(doc).Texts).Value);
    }

    // The value "1200 Example Street, Springfield, PA 16000" of samples/Reference/FilledForm.cs had an underline
    // that was 0.6 points longer than its text, until NUXPDF-30 fixed it. A line was measured word by word and
    // space by space, and drawn as one string, so the kerning between a word and the space beside it ("A" before
    // a space is such a pair in Arimo) moved the letters and was not in the width. What is placed by the width was
    // off by that much: an underline, the area of a link, and text at the right or in the centre.
    [Fact]
    public static void ALineIsAsWideAsItIsDrawn()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph().AddText("PA 16000", new TextStyle { Underline = true });
        section.AddParagraph("PA 16000").Alignment = TextAlignment.Right;
        var page = FirstPage(doc);
        Assert.Equal(new[] { "PA 16000", "PA 16000" }, page.Texts.Select(text => text.Value).ToArray());
        var underline = Assert.Single(page.Lines);
        // Where the text starts is right: the underline starts with it.
        Assert.Equal(page.Texts[0].X, underline.X1, tolerance: 0.01);

        // The underline ends where the text ends, and text at the right ends at the right margin: 612 - 72.
        Assert.Equal(page.Texts[0].Right, underline.X2, tolerance: 0.01);
        Assert.Equal(540, page.Texts[1].Right, tolerance: 0.01);
    }

    // samples/Reference/FilledForm.cs made its lines for a signature and a date from the borders of table cells
    // because of this, until NUXPDF-30 fixed it. An underlined tab is how a form gets a line to write on that
    // ends at a tab stop: a tab stop has dots for a leader (TabLeader.Dots) but no line. A tab was skipped after
    // its leader, if it had one, was drawn, and its underline never was.
    [Fact]
    public static void AnUnderlinedTabDrawsALineAsFarAsItsTabStop()
    {
        var doc = new Document();
        var line = doc.AddSection().AddParagraph();
        line.TabStops.Add(new TabStop(200));
        line.AddText("Name:").AddText("\t", new TextStyle { Underline = true }).AddText("Date:");
        var page = FirstPage(doc);
        // The tab itself works: "Date:" starts at the tab stop, 200 points from the left margin of 72.
        var name = Assert.Single(page.Texts, text => text.Shown == "Name:");
        var date = Assert.Single(page.Texts, text => text.Value == "Date:");
        Assert.Equal(72.0 + 200, date.X, tolerance: 0.01);

        var underline = Assert.Single(page.Lines);
        Assert.True(underline.IsHorizontal, "The underline is level.");
        // From the end of "Name:" to where "Date:" starts, just beneath the baseline.
        Assert.Equal(name.ShownRight, underline.X1, tolerance: 0.01);
        Assert.Equal(date.X, underline.X2, tolerance: 0.01);
        Assert.InRange(underline.Y1 - name.Y, 0, 3);
    }

    // Underlined text is underlined, as it was while a tab was not.
    [Fact]
    public static void UnderlinedTextHasALineBeneathIt()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph().AddText("Name:").AddText(" value", new TextStyle { Underline = true });
        var page = FirstPage(doc);

        var underline = Assert.Single(page.Lines);
        var value = page.Texts.Last();
        Assert.Equal(value.Right, underline.X2, tolerance: 0.01);
        Assert.InRange(underline.Y1 - value.Y, 0, 3);
    }

    // The columns of samples/Reference/MailingLabels.cs fill the sheet from side margin to side margin. When
    // they are a point too wide, by a slip in the arithmetic, every column is made a little narrower and the
    // right-hand labels are printed half a point from where they belong, which a warning says, as it does
    // of a row that is too low for its content.
    [Fact]
    public static void ATableWhoseColumnsAreMadeNarrowerThanTheyWereGivenSaysSo()
    {
        // A text area of 468 points, and two columns of 235 points each: two points too many.
        var doc = new Document();
        var table = doc.AddSection().AddTable();
        table.AddColumn(235);
        table.AddColumn(235);
        table.AddRow("left", "right");
        var page = FirstPage(doc);
        // Both columns are narrower, so the second starts left of where it was put.
        double secondColumn = page.Lines.Where(line => line.IsVertical).Select(line => Math.Round(line.X1, 3)).Distinct().Order().ElementAt(1);
        Assert.InRange(secondColumn, 72 + 233, 72 + 235);

        var warning = Assert.Single(doc.Warnings);
        Assert.Equal((LayoutWarningKind.TableMadeNarrower, 1), (warning.Kind, warning.PageNumber));
        Assert.Same(table, warning.Source);
        Assert.Equal("The columns of a table in the text of a section on page 1, the table that begins \"left\", are 470 points wide together and there is room for 468, " +
            "so each was made narrower, to 99.57 % of its width.", warning.Message);
    }
}

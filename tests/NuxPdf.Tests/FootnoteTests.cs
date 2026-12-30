using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>Footnotes (<see cref="Paragraph.AddFootnote(string)"/>, NUXPDF-193). Those in random documents are in <see cref="FootnoteRandomTests"/>.</summary>
public static class FootnoteTests
{
    /// <summary>A document with a page of 300 by 200 points and margins of 20, which sixteen lines of text fill.</summary>
    private static (Document Doc, Section Section) Small(bool tagged = false, double height = 200)
    {
        var doc = new Document { Tagged = tagged, FontSize = 10 };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(300, height), Margins = new Margins(20) };
        doc.Styles.Normal.SpaceAfter = 0;
        doc.Styles.Normal.LineHeight = 10;
        return (doc, section);
    }

    private static void Lines(this BlockContainer container, int count) { for (int i = 1; i <= count; i++) container.AddParagraph($"line{i}"); }

    private static List<PageContent> PagesOf(Document doc) => PageContent.OfAll(TestOutput.Record(doc.Render().ToArray()));
    /// <summary>The text of each page, without spaces.</summary>
    private static List<string> TextsOf(Document doc) => PagesOf(doc).ConvertAll(page => string.Concat(page.Texts.Select(t => t.Value)).Replace(" ", ""));
    private static PageContent.Text Find(this PageContent page, string text) => Assert.Single(page.Texts, run => run.Shown.Contains(text, StringComparison.Ordinal));
    /// <summary>The pages with the text, from 1.</summary>
    private static string PagesWith(this List<PageContent> pages, string text) => string.Join(" ", Enumerable.Range(1, pages.Count).Where(i => string.Concat(pages[i - 1].Texts.Select(t => t.Value)).Contains(text, StringComparison.Ordinal)));
    private static string Late(Document doc) => string.Join(" ", doc.Warnings.Where(w => w.Kind == LayoutWarningKind.FootnoteOnLaterPage).Select(w => w.PageNumber));

    [Fact]
    public static void ANoteIsAtTheFootOfThePageBeneathAShortLine()
    {
        var (doc, section) = Small(tagged: true);
        section.PageSetup.FooterDistance = 5;
        section.Footer.AddParagraph("footer");
        var p = section.AddParagraph("Revenue");
        Assert.Same(p, p.AddFootnote("Without boats."));
        Assert.Same(p, p.AddText(" rose").AddFootnote(new Paragraph().AddText("Since ").AddText("May", new TextStyle { Bold = true }).AddText(".")));
        var page = Assert.Single(PagesOf(doc));
        var (one, two) = (page.Find("Without"), page.Find("Since"));
        Assert.Equal(["1", "2"], page.Texts.Where(run => run.Shown is "1" or "2").OrderBy(run => run.Y).Take(2).Select(run => run.Shown));
        Near(8, one.Size);
        Near(20 + 8 * 1, one.X, "the text beside the number:");
        // The last note ends at the end of the room for the text, with its space of 2 points.
        True(Math.Abs(180 - 2 - two.Box.Bottom) < 0.2, $"the last note ends at {two.Box.Bottom}");
        True(page.Find("footer").Box.Y > two.Box.Y + two.Box.Height, "the footer is beneath the notes");
        var line = Assert.Single(page.Lines);
        Near(72, line.Length);
        Near(20, line.X1);
        Equal("", line.Artifact);
        True(one.Box.Y - line.Y1 is > 3.9 and < 4.3, "the line is in the middle of the room above the notes");
        Assert.Contains("Bold", page.Find("May").Font);
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void TheMarkIsRaisedStaysWithItsWordAndLeadsToTheNote()
    {
        var (doc, section) = Small(tagged: true);
        section.AddParagraph("one").AddFootnote("first");
        section.AddParagraph(string.Join(" ", Enumerable.Repeat("wwww", 60))).AddFootnote("second").AddFootnote("third");
        var pdf = RoundTrip(doc.Render());
        var page = PageContent.Of(pdf.Pages[0]);
        var word = page.Find("one");
        var mark = page.Texts.First(run => run.Shown == "1");
        True(mark.Y < word.Y - 1 && mark.Size < 8, "the mark is raised");
        // No line starts with a mark, whatever the width: it is with the word before it. Two are divided by a comma.
        for (int width = 60; width < 140; width++)
        {
            var (narrow, text) = Small();
            text.PageSetup.Size = new PageSize(40 + width, 400);
            text.AddParagraph("aa bb cc dd ee ff gg hh ii–").AddFootnote("x").AddFootnote("y").AddText(".");
            var seen = PagesOf(narrow)[0];
            var last = seen.Texts.Last(run => run.Shown.EndsWith("ii–", StringComparison.Ordinal));
            Assert.Equal("1,2", string.Concat(seen.Texts.Where(run => run.Y < last.Y && run.Y > last.Y - 6).Select(run => run.Shown)));
        }
        // The link leads to the top of the note.
        var link = (PdfDictionary)pdf.Pages[0].Dictionary.GetArray("Annots")!.Items[0].Resolve();
        var to = (link.GetArray("Dest") ?? link.GetDict("A")!.GetArray("D"))!;
        Assert.Same(pdf.Pages[0].Dictionary, to.Items[0].Resolve());
        double above = page.Find("first").Box.Y - (200 - ((PdfNumber)to.Items[3].Resolve()).Value);
        True(above is >= 0 and < 5, $"the link leads {above} above the note");
    }

    [Fact]
    public static void TheMarkHasTheLookOfTheTextBeforeIt()
    {
        var (doc, section) = Small(tagged: true, height: 400);
        section.AddParagraph().AddFootnote("a").AddText("Large", new TextStyle { FontSize = 40, Bold = true, Color = PdfColor.Red, Underline = true }).AddFootnote("b").AddFootnote("c");
        section.AddParagraph().AddText("small", new TextStyle { FontSize = 5, Italic = true }).AddFootnote("d").AddLineBreak().AddFootnote("e");
        section.AddParagraph("See ").AddLink("site", "https://example.com/").AddFootnote("f");
        var page = PagesOf(doc)[0];
        var marks = page.Texts.Where(run => run.Tag == "Link" && run.Shown is [>= '1' and <= '6']).ToDictionary(run => run.Shown);
        double plain = marks["1"].Size;
        foreach (var (mark, size) in new[] { ("2", 40), ("3", 40), ("4", 5), ("5", 10), ("6", 10) }) Near(plain * size / 10, marks[mark].Size, $"the size of mark {mark}:");
        Equal((PdfColor.Black, PdfColor.Red, PdfColor.Red, PdfColor.Black), (marks["1"].Color, marks["2"].Color, marks["3"].Color, marks["6"].Color));
        Assert.EndsWith("Bold", marks["2"].Font);
        Assert.EndsWith("Italic", marks["4"].Font);
        double raised = page.Find("Large").Y - marks["2"].Y, usual = page.Find("See").Y - marks["6"].Y;
        Near(4 * usual, raised, "the mark of the large text is raised:");
        // Neither the text nor the link goes on beneath the mark with its underline.
        foreach (string mark in new[] { "2", "6" }) Assert.DoesNotContain(page.Lines, line => line.X2 > marks[mark].X + 0.1 && line.X1 < marks[mark].Right && line.Y1 > marks[mark].Y && line.Y1 < marks[mark].Y + 15);
    }

    [Fact]
    public static void ANoteKeepsTheFormattingThatIsForIt()
    {
        var (doc, section) = Small(height: 400);
        doc.Styles.Normal.Italic = true;
        var note = new Paragraph("text").AddTab().AddText("tab");
        (note.ListMarker, note.Borders, note.KeepWithNext, note.PageBreakBefore, note.OutlineLevel) = ("•", new Borders { Bottom = PdfPen.Black() }, true, true, 1);
        note.TabStops.Add(new TabStop(150));
        section.AddParagraph("marked").AddFootnote(note);
        section.AddParagraph("after");
        var pdf = doc.Render();
        Assert.Empty(pdf.Outline.Items);
        var page = Assert.Single(PageContent.OfAll(pdf.ToArray()));
        Assert.Single(page.Lines);
        Near(170, page.Find("tab").X, "the text at the tab stop of the note:");
        Assert.Contains("• text", page.AllText);
        Assert.EndsWith("Italic", page.Find("tab").Font);
        note.TabStops.Add(null!);
        Assert.Contains("Tab stop", Assert.Throws<InvalidOperationException>(() => doc.Render()).Message);
    }

    [Fact]
    public static void TheNumberOfANoteHasRoomBesideItsText()
    {
        var (doc, section) = Small(height: 400);
        for (int i = 1; i <= 100; i++) section.AddParagraph("text").AddFootnote("note");
        section.AddParagraph("last").AddFootnote(new Paragraph("first\nsecond") { TextStyle = { FontSize = 24 } });
        var page = PagesOf(doc)[^1];
        Near(page.Find("second").X, page.Find("first").X, "where the lines start:");
        True(page.Find("first").X > page.Texts.Single(run => run.Shown == "101" && run.Y > page.Find("last").Y).Right, "the number is before the text");
    }

    [Fact]
    public static void PageNumbersAndFieldsBesideMarksAreAsWithoutThem()
    {
        var (doc, section) = Small(tagged: true);
        section.AddTable().AddRow("cell on ")[0].Blocks.OfType<Paragraph>().First().AddPageNumber().AddFootnote("in the cell");
        // The second note is on the page after that of its mark.
        section.AddParagraph("marked").AddFootnote(string.Join("\n", Enumerable.Range(1, 18).Select(i => $"w{i}"))).AddFootnote(new Paragraph("note on ").AddPageNumber());
        section.AddParagraph().AddCheckBox("agree").AddText(" I agree").AddFootnote("Or not.").AddText(" to this");
        var pdf = doc.Render();
        var pages = PageContent.OfAll(pdf.ToArray());
        Assert.Contains("cell on 1", string.Concat(pages[0].Texts.Select(run => run.Value)));
        Assert.Contains(pages[1].Texts, run => run.Shown == "marked");
        Assert.Contains("note on 3", string.Concat(pages[2].Texts.Select(run => run.Value)));
        var box = pdf.Pages[2].Dictionary.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).Single(annot => annot.GetName("Subtype") == "Widget");
        Equal("I agree to this", ((PdfString)box.Get("TU")!).ToText());
    }

    [Fact]
    public static void ALineGoesToTheNextPageWithItsNote()
    {
        // Sixteen lines fill the page. A note of one line takes 8 + 9.2 + 2, which is two lines.
        for (int before = 10; before < 18; before++)
        {
            var (doc, section) = Small();
            section.Lines(before);
            section.AddParagraph("marked").AddFootnote("the note");
            section.Lines(3);
            var pages = PagesOf(doc);
            string on = pages.PagesWith("marked");
            Equal(before <= 13 ? "1" : "2", on, $"after {before} lines:");
            Equal(on, pages.PagesWith("the note"));
        }
    }

    [Fact]
    public static void AParagraphIsDividedSoThatItsNotesHaveRoom()
    {
        var (doc, section) = Small();
        section.Lines(8);
        var p = section.AddParagraph();
        for (int i = 1; i <= 8; i++) p.AddText($"text{i}").AddFootnote($"note{i}").AddLineBreak();
        var pages = PagesOf(doc);
        for (int i = 1; i <= 8; i++) Equal(pages.PagesWith($"text{i}"), pages.PagesWith($"note{i}"), $"line {i}:");
        True(pages.PagesWith("text2") == "1" && pages.PagesWith("text8") != "1", "the paragraph is divided");
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void ALongNoteGoesOnOnTheNextPages()
    {
        var (doc, section) = Small(tagged: true);
        var note = new Paragraph("w1");
        for (int i = 2; i <= 50; i++) note.AddLineBreak().AddText($"w{i}");
        section.Lines(3);
        section.AddParagraph("marked").AddFootnote(note);
        section.Lines(3);
        section.AddParagraph("next").AddFootnote("the second");
        var pages = PagesOf(doc);
        string all = string.Concat(pages.SelectMany(page => page.Texts).Select(run => run.Shown + " "));
        Equal(string.Join(" ", Enumerable.Range(1, 50).Select(i => $"w{i}")), string.Join(" ", Regex.Matches(all, @"\bw\d+").Select(m => m.Value)));
        Equal("1", pages.PagesWith("marked"));
        Assert.Contains(pages[0].Texts, run => run.Shown == "w1");
        True(pages.Count is 4 or 5, $"{pages.Count} pages");
        Equal(pages.PagesWith("next"), pages.PagesWith("the second"));
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void NotesThatWaitAreShownBeforeTheNextSection()
    {
        var (doc, section) = Small();
        var note = new Paragraph("w1");
        for (int i = 2; i <= 40; i++) note.AddLineBreak().AddText($"w{i}");
        section.AddParagraph("marked").AddFootnote(note);
        section.Footer.AddParagraph("first ").AddPageNumber();
        var wide = doc.AddSection();
        wide.PageSetup = new PageSetup { Size = new PageSize(300, 200), Landscape = true, Margins = new Margins(20) };
        wide.FirstPageNumber = 1;
        wide.Footer.AddParagraph("second ").AddPageNumber();
        wide.AddParagraph("after").AddFootnote("of the second");
        var pages = PagesOf(doc);
        int first = pages.FindIndex(page => page.Texts.Any(run => run.Shown.Contains("after")));
        True(first >= 2, $"the second section starts on page {first + 1}");
        Equal($"{first}", pages.PagesWith("w40"), "the end of the note:");
        for (int i = 0; i < first; i++) Assert.Contains(pages[i].Texts, run => run.Shown.Contains("first"));
        Equal($"{first + 1}", pages.PagesWith("of the second"));
        Equal($"{first + 1}", pages.PagesWith("second 1"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public static void AHeadingGoesWithTheNotesOfWhatIsBeneathIt(int noteLines)
    {
        for (int before = 6; before < 17; before++)
            foreach (bool heading in new[] { true, false })
            {
                var (doc, section) = Small();
                section.Lines(before);
                if (heading) section.AddHeading("Title", 2).AddFootnote("of the title");
                else section.AddParagraph("Title").AddFootnote("of the title").KeepWithNext = true;
                section.AddParagraph("beneath").AddFootnote(string.Join("\n", Enumerable.Repeat("noted", noteLines)));
                var pages = PagesOf(doc);
                string on = pages.PagesWith("Title");
                foreach (string text in new[] { "beneath", "of the title", "noted" }) Equal(on, pages.PagesWith(text), $"\"{text}\" after {before} lines, heading {heading}:");
                Assert.Empty(doc.Warnings);
            }
    }

    [Fact]
    public static void TheMarkOfAHeadingIsNotInTheContentsAndTheBookmarks()
    {
        var (doc, section) = Small(height: 400);
        section.AddTableOfContents();
        section.AddHeading("Results").AddFootnote("As audited.").AddText(" of the year");
        var pdf = doc.Render();
        Equal("Results of the year", Assert.Single(pdf.Outline.Items).Title);
        var page = PageContent.OfAll(pdf.ToArray())[0];
        Assert.Contains(page.Texts, run => run.Shown.StartsWith("Results of the year", StringComparison.Ordinal));
        Assert.Single(page.Texts, run => run.Shown.Contains("As audited."));
    }

    [Fact]
    public static void ARepeatedHeaderRowHasItsNoteOnEachPage()
    {
        var (doc, section) = Small(tagged: true);
        var table = section.AddTable();
        table.AddColumn();
        section.Header.AddParagraph("see ").AddPageReference("euros");
        table.AddHeaderRow("Amount")[0].Blocks.OfType<Paragraph>().First().AddFootnote(new Paragraph("In euros.") { Bookmark = "euros" });
        for (int i = 1; i <= 30; i++) table.AddRow($"row{i}");
        table.Rows[20][0].Blocks.OfType<Paragraph>().First().AddFootnote("Estimated.");
        var pages = PagesOf(doc);
        True(pages.Count > 2, "more pages");
        for (int i = 0; i < pages.Count; i++)
        {
            var note = pages[i].Find("In euros.");
            Equal(i == 0, note.Artifact is null, $"the note is read, page {i + 1}:");
            Assert.Equal("see 1", string.Concat(pages[i].Texts.Where(run => run.Artifact == "Header").Select(run => run.Value)));
            True(pages[i].Texts.Where(run => run.Shown.StartsWith("row", StringComparison.Ordinal)).All(run => run.Box.Y + run.Box.Height < note.Box.Y), "the rows are above it");
        }
        Equal(pages.PagesWith("row20"), pages.PagesWith("Estimated."));
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void EachPartOfADividedRowHasItsNotes()
    {
        var (doc, section) = Small();
        section.Lines(4);
        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn();
        var row = table.AddRow("", "side");
        for (int i = 1; i <= 25; i++)
        {
            var p = row[0].AddParagraph($"part{i}.");
            if (i % 3 == 0) p.AddFootnote($"note{i}.\nmore{i}.");
        }
        var inner = row[1].AddTable();
        inner.AddColumn();
        for (int i = 1; i <= 12; i++) inner.AddRow($"deep{i}.")[0].Blocks.OfType<Paragraph>().First().AddFootnote($"below{i}.");
        var pages = PagesOf(doc);
        for (int i = 3; i <= 25; i += 3) Equal(pages.PagesWith($"part{i}."), pages.PagesWith($"more{i}."), $"line {i}:");
        Equal("1", pages.PagesWith("part1."), "the row starts beneath the lines:");
        for (int i = 1; i <= 12; i++) Equal(pages.PagesWith($"deep{i}."), pages.PagesWith($"below{i}."), $"row {i} of the table in the cell:");
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void ARowIsDividedBeforeItsLastNoteIs()
    {
        for (int before = 0; before < 14; before++)
        {
            var (doc, section) = Small();
            section.Lines(before);
            var table = section.AddTable();
            table.AddColumn();
            var row = table.AddRow("");
            for (int i = 1; i <= 12; i++) row[0].AddParagraph($"part{i}.").AddFootnote($"note{i}.\nof\nlines{i}.");
            var pages = PagesOf(doc);
            for (int i = 1; i <= 12; i++) Equal(pages.PagesWith($"part{i}."), pages.PagesWith($"lines{i}."), $"after {before} lines, note {i}:");
        }
    }

    [Fact]
    public static void AHeadingAtTheTopKeepsItsTextWhereNotesWait()
    {
        for (int lines = 12; lines < 34; lines++)
        {
            var (doc, section) = Small();
            section.AddParagraph("marked").AddFootnote(string.Join("\n", Enumerable.Range(1, lines).Select(i => $"w{i}.")));
            section.AddHeading("Title", 2);
            section.AddParagraph("beneath");
            var pages = PagesOf(doc);
            Equal(pages.PagesWith("Title"), pages.PagesWith("beneath"), $"a note of {lines} lines:");
        }
    }

    [Fact]
    public static void JoinedRowsThatAreDividedHaveTheirNotesWithEachPart()
    {
        var (doc, section) = Small();
        section.Lines(4);
        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn();
        var cell = table.AddRow().AddCell("", rowSpan: 2);
        for (int i = 1; i <= 25; i++) cell.AddParagraph($"part{i}.").AddFootnote($"note{i}.");
        table.Rows[0].AddCell("one");
        table.AddRow("two");
        var pages = PagesOf(doc);
        for (int i = 1; i <= 25; i++) Equal(pages.PagesWith($"part{i}."), pages.PagesWith($"note{i}."), $"line {i}:");
        Equal("1", pages.PagesWith("part1."), "the rows start beneath the lines:");
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void RowsKeptTogetherThatHaveNoRoomWithTheirNotesFillThePages()
    {
        var (doc, section) = Small();
        section.Lines(2);
        var table = section.AddTable();
        table.AddColumn();
        for (int i = 1; i <= 6; i++)
        {
            var row = table.AddRow($"cell{i}.");
            row.KeepWithNext = i < 6;
            row[0].Blocks.OfType<Paragraph>().First().AddFootnote($"note{i}.\nof\nmany\nlines{i}.");
        }
        var pages = PagesOf(doc);
        for (int i = 1; i <= 6; i++) Equal(pages.PagesWith($"cell{i}."), pages.PagesWith($"note{i}."), $"row {i}:");
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void TheEndOfAKeptParagraphGoesWithTheTextBeneathItAndItsNote()
    {
        for (int lines = 14; lines < 34; lines++)
        {
            var (doc, section) = Small();
            section.AddParagraph(string.Join("\n", Enumerable.Range(1, lines).Select(i => $"text{i}."))).KeepWithNext = true;
            section.AddParagraph("beneath").AddFootnote("starts\nthere\nat least");
            var pages = PagesOf(doc);
            foreach (string text in new[] { $"text{lines}.", "starts" }) Equal(pages.PagesWith("beneath"), pages.PagesWith(text), $"\"{text}\" of {lines} lines:");
            Assert.Empty(doc.Warnings);
        }
    }

    [Fact]
    public static void AHeadingStaysWithARowThatLeavesNoRoomForNotes()
    {
        var (doc, section) = Small();
        section.Lines(3);
        section.AddHeading("Title", 2);
        var table = section.AddTable();
        table.AddColumn();
        var row = table.AddRow("high");
        row.Height = 125;
        row[0].Blocks.OfType<Paragraph>().First().AddFootnote("the note");
        var pages = PagesOf(doc);
        Equal("2", pages.PagesWith("Title"));
        Equal("2", pages.PagesWith("high"));
        Equal("3", pages.PagesWith("the note"));
        Equal("3", Late(doc));
    }

    [Fact]
    public static void TheNoteOfAHeaderRowGivesWayToThoseOfTheRows()
    {
        var (doc, section) = Small();
        var table = section.AddTable();
        table.AddColumn();
        table.AddHeaderRow("Amount")[0].Blocks.OfType<Paragraph>().First().AddFootnote(string.Join("\n", Enumerable.Range(1, 10).Select(i => $"head{i}.")));
        for (int i = 1; i <= 8; i++) table.AddRow($"cell{i}.")[0].Blocks.OfType<Paragraph>().First().AddFootnote($"note{i}.\nof\nthree");
        var pages = PagesOf(doc);
        for (int i = 2; i <= 8; i++) Equal(pages.PagesWith($"cell{i}."), pages.PagesWith($"note{i}."), $"row {i}:");
        Equal("1", pages.PagesWith("head1."));
        True(pages.Count > 1 && pages.All(page => page.Texts.Any(run => run.Shown == "Amount")), "the header row is on each page");
    }

    [Fact]
    public static void NotesThatWaitAndTheRowBeneathTheTextAreAllShown()
    {
        // The rest of the note leaves from none to all of the second page. The row beneath is divided, or placed whole where it has an exact height.
        for (int lines = 12; lines < 32; lines++)
            foreach (double? height in new double?[] { null, 150, 250 })
            {
                var (doc, section) = Small();
                section.AddParagraph("marked").AddFootnote(string.Join("\n", Enumerable.Range(1, lines).Select(i => $"w{i}.")));
                var table = section.AddTable();
                table.AddColumn();
                var row = table.AddRow("");
                row.Height = height;
                row.Background = PdfColor.LightGray;
                for (int i = 1; i <= (height is null ? 40 : 3); i++) row[0].AddParagraph($"part{i}.");
                section.AddParagraph("end");
                var pages = PagesOf(doc);
                string what = $"a note of {lines} lines, a row of {height}";
                for (int i = 1; i <= lines; i++) True(pages.PagesWith($"w{i}.").Length > 0, $"line {i}, {what}");
                if (height is null) for (int i = 1; i <= 40; i++) Assert.Single(pages.SelectMany(page => page.Texts), run => run.Shown == $"part{i}." && run.Y < 180);
                foreach (var page in pages)
                    foreach (var note in page.Texts.Where(run => run.Shown.StartsWith('w')))
                        foreach (var fill in page.Fills) True(fill.Area.Y + fill.Area.Height <= note.Box.Y || note.Box.Y + note.Box.Height <= fill.Area.Y, $"the row is over \"{note.Shown}\", {what}");
            }
    }

    [Fact]
    public static void NotesThatWaitHaveTheNextPageBeforeWhatNeedsAllOfIt()
    {
        // Rows, or paragraphs with a text frame over the foot of the page, that would each leave the notes no room.
        // The first note goes on; the second starts on the page after its mark, as the first fills what that has left.
        for (int kind = 0; kind < 4; kind++)
            foreach (int lines in new[] { 1, 3, 20, 28 })
            {
                var (doc, section) = Small();
                section.Lines(10);
                section.AddParagraph("marked").AddFootnote(string.Join("\n", Enumerable.Range(1, lines).Select(i => $"w{i}."))).AddFootnote("second");
                var table = kind < 3 ? section.AddTable() : null;
                table?.AddColumn();
                if (kind == 2) table!.AddHeaderRow("head");
                for (int i = 0; i < 6; i++)
                {
                    if (kind < 2) table!.AddRow("row").MinHeight = kind == 0 ? 155 : 170;
                    else if (kind == 2) table!.AddRow("row").Height = 155;
                    else
                    {
                        section.AddParagraph("row").PageBreakBefore = true;
                        section.AddTextFrame(0, 0, 100).AddParagraph("framed");
                        section.AddTextFrame(0, 15, 100).Height = 145;
                        section.Blocks.OfType<TextFrame>().Last().Background = PdfColor.LightGray;
                    }
                }
                var pages = PagesOf(doc);
                string what = $"kind {kind}, a note of {lines} lines";
                int last = int.Parse(pages.PagesWith($"w{lines}.")), second = int.Parse(pages.PagesWith("second"));
                True(last <= (lines < 20 ? 1 : 3) && second <= last + 1, $"{what}: it ends on page {last}, and the second is on page {second}");
                Equal(6, pages.Sum(page => page.Texts.Count(run => run.Shown == "row")), what);
                True(pages.Count <= 11, $"{what}: {pages.Count} pages");
            }
    }

    [Fact]
    public static void AFrameInARowThatGoesToTheNextPageMovesNoNotesOnThisOne()
    {
        var (doc, section) = Small();
        section.AddParagraph("marked").AddFootnote(string.Join("\n", Enumerable.Range(1, 20).Select(i => $"w{i}.")));
        section.Lines(3);
        var table = section.AddTable();
        table.AddColumn();
        var row = table.AddRow("row");
        row.Height = 60;
        // The row has room above the notes, and none where they are above the frame.
        var frame = row[0].AddTextFrame(0, 100, 100);
        frame.Height = 45;
        frame.AddParagraph("framed");
        var pages = PagesOf(doc);
        Equal("2", pages.PagesWith("w20."));
        Equal("3", pages.PagesWith("framed"));
        True(Math.Abs(180 - 2 - pages[1].Find("w20.").Box.Bottom) < 0.2, $"the note ends at {pages[1].Find("w20.").Box.Bottom}");
    }

    [Fact]
    public static void ARowThatIsHigherThanItsStartLeavesTheNotesThatWaitTogether()
    {
        // Each row could start above the end of the note, and is a little higher than the page.
        foreach (bool split in new[] { false, true })
            for (int lines = 14; lines < 40; lines++)
            {
                var (doc, section) = Small();
                section.AddParagraph("marked").AddFootnote(string.Join("\n", Enumerable.Range(1, lines).Select(i => $"w{i}.")));
                var table = section.AddTable();
                table.AddColumn();
                table.AddColumn();
                table.AllowRowsToSplit = split;
                for (int i = 0; i < 4; i++)
                {
                    var row = table.AddRow("row", "");
                    row.MinHeight = 165;
                    row[1].Lines(6);
                }
                var pages = PagesOf(doc);
                int last = int.Parse(pages.PagesWith($"w{lines}."));
                for (int page = 1; page <= last; page++) True(pages[page - 1].Texts.Any(run => run.Shown.StartsWith('w')), $"a note of {lines} lines has none on page {page}, divided {split}");
            }
    }

    [Fact]
    public static void NoPageHasOnlyTheSpaceAboveTheTextOfARow()
    {
        for (int room = 20; room < 60; room++)
        {
            var (doc, section) = Small(height: 40 + room);
            var table = section.AddTable();
            table.AddColumn();
            table.AddColumn();
            table.AllowRowsToSplit = false;
            table.AddRow("before");
            table.AddRow().AddCell("", rowSpan: 2).AddParagraph("one").AddFootnote("the note").AddText("\ntwo\nthree\nfour");
            table.AddRow();
            foreach (var page in PagesOf(doc)) True(page.Texts.Count > 0, $"a page with room for {room} points is empty");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AKeptParagraphWithoutRoomForItsNoteIsDivided(bool bordered)
    {
        // Heading, paragraph and the start of the next fit on a page, but not with the note.
        for (int lines = 9; lines < 16; lines++)
        {
            var (doc, section) = Small();
            section.AddHeading("Title", 6);
            var kept = section.AddParagraph(string.Join("\n", Enumerable.Range(1, lines).Select(i => $"part{i}."))).AddFootnote("the note");
            kept.KeepWithNext = true;
            if (bordered) kept.Borders = Borders.All(new PdfPen(PdfColor.Black, 0.5));
            section.AddParagraph("beneath");
            var pages = PagesOf(doc);
            Equal(pages.PagesWith($"part{lines}."), pages.PagesWith("the note"), $"{lines} lines:");
            Equal("1", pages.PagesWith("Title"));
            Equal("1", pages.PagesWith($"part{lines - 4}."), $"the first page is filled, {lines} lines:");
            Equal(pages.PagesWith($"part{lines}."), pages.PagesWith("beneath"), $"{lines} lines, the next paragraph:");
            Assert.Empty(doc.Warnings);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public static void WhatIsKeptWithAParagraphThatIsDividedForItsNoteStaysAboveIt(bool heading, bool bordered)
    {
        // Title, a second heading or a short kept paragraph, a long kept paragraph and the start of the next have room on a
        // page, but not with the note, and what is beneath the title has room with it.
        for (int above = 0; above < 3; above += 2)
            for (int lines = 4; lines < 18; lines++)
            {
                var (doc, section) = Small();
                section.Lines(above);
                section.AddHeading("Title", 6);
                if (heading) section.AddHeading("Second", 6);
                else section.AddParagraph("Second\nof\nthree").KeepWithNext = true;
                var kept = section.AddParagraph(string.Join("\n", Enumerable.Range(1, lines).Select(i => $"part{i}."))).AddFootnote("the note");
                kept.KeepWithNext = true;
                if (bordered) kept.Borders = Borders.All(new PdfPen(PdfColor.Black, 0.5));
                section.AddParagraph("beneath");
                var pages = PagesOf(doc);
                string what = $"{lines} lines beneath {above}";
                Equal(pages.PagesWith("Title"), pages.PagesWith("part1."), $"{what}, the start:");
                Equal(pages.PagesWith("Title"), pages.PagesWith("Second"), $"{what}, the second:");
                Equal(pages.PagesWith($"part{lines}."), pages.PagesWith("the note"), $"{what}, the note:");
                Equal(pages.PagesWith($"part{lines}."), pages.PagesWith("beneath"), $"{what}, the next paragraph:");
                Assert.Empty(doc.Warnings);
            }
    }

    [Fact]
    public static void NotesAreInTheOrderOfTheirNumbersBesideACellThatSpansRows()
    {
        var (doc, section) = Small();
        section.Lines(5);
        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn();
        table.AddRow("left").AddCell("", rowSpan: 2).AddParagraph(string.Join("\n", Enumerable.Range(1, 14).Select(i => $"span{i}."))).AddFootnote("first note");
        table.AddRow()[0].AddParagraph(string.Join("\n", Enumerable.Range(1, 18).Select(i => $"left{i}."))).AddFootnote("second note");
        var pages = PagesOf(doc);
        Equal("2", pages.PagesWith("first note"));
        Equal("2", pages.PagesWith("second note"));
        True(pages[1].Find("first note").Y < pages[1].Find("second note").Y, "the first note is above the second");
    }

    [Fact]
    public static void NotesAreClearOfTheTextOfAFrameThatIsTallerThanItsHeight()
    {
        var (doc, section) = Small();
        section.AddParagraph("marked").AddFootnote("the note");
        var frame = section.AddTextFrame(0, 100, 100);
        frame.Height = 5;
        for (int i = 1; i <= 5; i++) frame.AddParagraph($"frame{i}.");
        var page = Assert.Single(PagesOf(doc));
        True(page.Find("the note").Box.Bottom <= page.Find("frame1.").Box.Y + 0.01, "the note is above the frame");
    }

    [Fact]
    public static void ASpacerWithoutEndStartsANewPageAfterTheNotes()
    {
        var (doc, section) = Small();
        section.AddParagraph("one").AddFootnote("first");
        section.AddSpacer(double.PositiveInfinity);
        section.AddParagraph("two").AddFootnote("second");
        var pages = PagesOf(doc);
        Equal("1 1 2 2", string.Join(" ", new[] { "one", "first", "two", "second" }.Select(pages.PagesWith)));
    }

    [Fact]
    public static void AParagraphThatIsThereTwiceHasOneNoteOnAPage()
    {
        var (doc, section) = Small(tagged: true);
        var p = new Paragraph("twice").AddFootnote("the note");
        section.Add(p);
        section.Add(p);
        section.AddPageBreak();
        section.Add(p);
        var pages = PagesOf(doc);
        foreach (var page in pages) page.Find("the note");
        Equal("1 2", pages.PagesWith("the note"));
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void JoinedKeptAndExactRowsHaveTheirNotesOnTheirPage()
    {
        for (int before = 0; before < 16; before++)
            for (int kind = 0; kind < 3; kind++)
            {
                var (doc, section) = Small();
                section.Lines(before);
                var table = section.AddTable();
                table.AddColumn();
                table.AddColumn();
                table.AllowRowsToSplit = before % 2 == 0;
                for (int i = 1; i <= 4; i++)
                {
                    var row = table.AddRow();
                    if (kind == 0 && i == 1) row.AddCell("joined", rowSpan: 4).Blocks.OfType<Paragraph>().First().AddFootnote("of joined");
                    else if (kind > 0) row.AddCell("first");
                    row.AddCell($"cell{i}.").Blocks.OfType<Paragraph>().First().AddFootnote($"note{i}.");
                    if (kind == 1) row.KeepWithNext = i < 4;
                    if (kind == 2) row.Height = 22;
                }
                var pages = PagesOf(doc);
                for (int i = 1; i <= 4; i++) Equal(pages.PagesWith($"cell{i}."), pages.PagesWith($"note{i}."), $"kind {kind}, after {before} lines, row {i}:");
                if (kind == 1) Equal(pages.PagesWith("cell1."), pages.PagesWith("cell4."), $"kept rows after {before} lines:");
                Assert.Empty(doc.Warnings);
            }
    }

    [Fact]
    public static void NothingIsDrawnOverNotes()
    {
        var logo = PdfImage.FromFile(Asset("logo.png"));
        for (int before = 0; before < 16; before++)
            for (int kind = 0; kind < 5; kind++)
            {
                var (doc, section) = Small();
                if (kind == 4)
                {
                    // Its place is of the page: the note goes above it.
                    var frame = section.AddTextFrame(10, 110, 100);
                    frame.Height = 45;
                    frame.AddParagraph("framed");
                    frame.Background = PdfColor.LightGray;
                }
                section.AddParagraph("marked").AddFootnote("the note");
                section.Lines(before);
                if (kind == 0) section.AddImage(logo, 60);
                if (kind == 1) section.AddQrCode("text", 50);
                if (kind == 2) section.AddTextField("name", "Name").Lines = 3;
                if (kind == 3) section.AddBarcode("12345", height: 40);
                var pdf = doc.Render();
                var page = PageContent.Of(RoundTrip(pdf).Pages[0]);
                var note = page.Find("the note").Box;
                string what = $"kind {kind} after {before} lines";
                foreach (var picture in page.Pictures) True(!Meet(picture.Area, note), $"a picture, {what}");
                foreach (var fill in page.Fills) True(!Meet(fill.Area, note), $"an area, {what}");
                foreach (var run in page.Texts.Where(run => run.Shown is not ("the note" or "1"))) True(!Meet(run.Box, note), $"\"{run.Shown}\", {what}");
                foreach (var field in pdf.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).Where(annot => annot.GetName("Subtype") == "Widget"))
                {
                    var at = field.GetArray("Rect")!.Items.Select(item => ((PdfNumber)item.Resolve()).Value).ToList();
                    True(!Meet(new PdfRect(at[0], 200 - at[3], at[2] - at[0], at[3] - at[1]), note), $"a field, {what}");
                }
                Assert.Empty(doc.Warnings);
            }

        static bool Meet(PdfRect a, PdfRect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
    }

    [Fact]
    public static void ANoteWithoutRoomOnThePageOfItsMarkIsOnTheNextAndSaysSo()
    {
        var (doc, section) = Small();
        var table = section.AddTable();
        table.AddColumn();
        var row = table.AddRow();
        row.Height = 155;
        var marked = row.AddCell("high").Blocks.OfType<Paragraph>().First().AddFootnote("the note");
        section.AddParagraph("after").AddFootnote("another");
        var pages = PagesOf(doc);
        Equal("2", pages.PagesWith("the note"));
        Equal("2", pages.PagesWith("another"));
        var warning = Assert.Single(doc.Warnings);
        Equal(LayoutWarningKind.FootnoteOnLaterPage, warning.Kind);
        Equal(2, warning.PageNumber);
        Assert.Same(marked, warning.Source);
        Assert.Equal("Footnote 1, which begins \"the note\", starts on page 2, and its mark is on page 1, which has no room for it beneath what has to be there. Shorten that or the notes of the page.", warning.Message);
        Equal("2", Late(doc));
    }

    [Fact]
    public static void ANoteCanHaveLinksBookmarksPageNumbersAndTextFromTheRight()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph("See ").AddPageReference("note").AddText(".");
        section.AddPageBreak();
        var note = new Paragraph("Page ") { Bookmark = "note" }.AddPageNumber().AddText(" of ").AddPageCount().AddText(", ").AddPageReference("end").AddText(" ").AddLink("site", "https://example.com/");
        section.AddParagraph("marked").AddFootnote(note).AddFootnote(new Paragraph("שלום עולם") { Alignment = TextAlignment.Right });
        section.AddPageBreak();
        section.AddParagraph("end").Bookmark = "end";
        var pdf = RoundTrip(doc.Render());
        var pages = pdf.Pages.Select(PageContent.Of).ToList();
        Assert.Equal("See 2.", string.Concat(pages[0].Texts.Select(run => run.Value)));
        Assert.Contains("Page 2 of 3, 3 site", string.Concat(pages[1].Texts.Select(run => run.Value)));
        True(pages[1].Texts[^1].Right <= pages[1].Width && pages[1].Texts.Any(run => run.X > pages[1].Width / 2), "the text from the right is at the right");
        Assert.Contains(pdf.Pages[1].Dictionary.GetArray("Annots")!.Items, item => ((PdfDictionary)item.Resolve()).GetDict("A")?.Get("URI") is not null);
        // The paragraph that was given is as it was.
        Equal("note", note.Bookmark);
        Assert.StartsWith("Page ", note.PlainText);
    }

    [Fact]
    public static void EachNoteIsATagWithAnIdentifierBesideItsMark()
    {
        var (doc, section) = Small(tagged: true);
        section.AddParagraph("One").AddFootnote("first").AddText(" goes on.");
        section.AddParagraph("Two").AddFootnote("second");
        byte[] bytes = doc.Render().ToArray();
        string tags = TagTree.Of(bytes);
        Assert.Contains("P[\"One\" Link[\"1\" @1] \" goes on.\" Note[\"1 first\"]]", tags);
        Assert.Contains("P[\"Two\" Link[\"2\" @1] Note[\"2 second\"]]", tags);
        var root = PdfDocument.Open(bytes).Catalog.GetDict("StructTreeRoot")!;
        var names = root.GetDict("IDTree")!.GetArray("Names")!.Items;
        Equal(4, names.Count);
        for (int i = 0; i < 2; i++)
        {
            Equal($"footnote-{i + 1}", ((PdfString)names[2 * i].Resolve()).ToText());
            var element = (PdfDictionary)names[2 * i + 1].Resolve();
            Equal("Note", element.GetName("S"));
            Equal($"footnote-{i + 1}", ((PdfString)element.Get("ID")!).ToText());
        }
        // Without notes there is no such tree.
        Assert.Null(PdfDocument.Open(new Document { Tagged = true }.WithText().Render().ToArray()).Catalog.GetDict("StructTreeRoot")!.Get("IDTree"));
    }

    private static Document WithText(this Document doc) { doc.AddSection().AddParagraph("text"); return doc; }

    [Fact]
    public static void ANoteWhereNoneCanBeIsRefused()
    {
        foreach (var (place, add) in new (string, Action<Section, Paragraph>)[]
        {
            ("a header", (section, p) => section.Header.Add(p)),
            ("a footer", (section, p) => section.Footer.Add(p)),
            ("a text frame", (section, p) => section.AddTextFrame(10, 10).Content.Add(p)),
            ("a text frame", (section, p) => section.AddTextFrame(10, 10).AddTable().With(p)),
            ("another footnote", (section, p) => section.AddParagraph("text").AddFootnote(p)),
        })
        {
            var doc = new Document().WithText();
            add(doc.Sections[0], new Paragraph("wrong").AddFootnote("note"));
            foreach (Action lay in new Action[] { () => doc.Render(), () => doc.ToRtf() })
            {
                var refused = Assert.Throws<InvalidOperationException>(lay);
                Assert.StartsWith($"The paragraph that begins \"wrong\" has a footnote and is in {place}.", refused.Message);
            }
        }
        Assert.Throws<ArgumentNullException>(() => new Paragraph().AddFootnote((string)null!));
        Assert.Throws<ArgumentNullException>(() => new Paragraph().AddFootnote((Paragraph)null!));
    }

    private static void With(this Table table, Paragraph p) { table.AddColumn(); table.AddRow("")[0].Add(p); }

    [Fact]
    public static void AnRtfFileHasTheNotesAsFootnotes()
    {
        var (doc, section) = Small();
        Assert.DoesNotContain("\\ftnbj", doc.ToRtf());
        section.AddParagraph("One").AddFootnote(new Paragraph("first ") { Bookmark = "there" }.AddText("bold", new TextStyle { Bold = true })).AddText(" goes on.").AddPageReference("there");
        string rtf = doc.ToRtf();
        Assert.Contains("\\ftnbj", rtf);
        Assert.Matches(@"One.*\\super \\chftn\{\\footnote \\pard\\plain.*\\fs16.*\\super \\chftn  \}.*first .*bold.*\}\}.* goes on\.", rtf.Replace("\n", ""));
        Assert.Contains("{\\*\\bkmkstart ", rtf);
        Equal(rtf.Count(c => c == '{'), rtf.Count(c => c == '}'));
        // LibreOffice loses the formatting of a note that names its style. Two marks beside one another have a comma between them, and the look of the text before.
        doc.Styles.Add("Foot").FontSize = 6;
        section.AddParagraph().AddText("Large", new TextStyle { FontSize = 40 }).AddFootnote(new Paragraph("styled") { Style = "Foot" }).AddFootnote("last");
        rtf = doc.ToRtf();
        string note = rtf[rtf.LastIndexOf("{\\footnote", rtf.IndexOf("styled", StringComparison.Ordinal), StringComparison.Ordinal)..rtf.IndexOf("styled", StringComparison.Ordinal)];
        Assert.DoesNotMatch(@"\\s\d", note);
        Assert.Contains("\\fs12", note);
        Assert.Matches(@"\\fs80[^ ]*\\super ,\}\{[^ ]*\\fs80[^ ]*\\super \\chftn", rtf);
    }

    [Fact]
    public static async Task OneDocumentCanBeLaidOutByManyThreadsAndTwice()
    {
        var doc = new Document { Tagged = true };
        var section = doc.AddSection();
        for (int i = 0; i < 60; i++) section.AddParagraph(string.Join(" ", Enumerable.Repeat("word", 30))).AddFootnote(new Paragraph($"Note {i}, page ").AddPageNumber());
        byte[] first = Bytes();
        var all = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(Bytes)));
        foreach (byte[] other in all) Assert.Equal(first, other);

        byte[] Bytes()
        {
            var pdf = doc.Render();
            pdf.Reproducible = true;
            return pdf.ToArray();
        }
    }

    [Fact]
    public static void AnyNumberOfNotesTakesTheTimeOfItsText()
    {
        // One paragraph with all the notes, and one row that is divided over all the pages.
        foreach (bool cell in new[] { false, true })
        {
            Seconds(200, cell);
            double few = Seconds(1000, cell), many = Seconds(4000, cell);
            InTime(many < 12 * few + 1, $"4,000 notes took {many:F2} s and 1,000 {few:F2} s, in a cell: {cell}");
        }

        static double Seconds(int notes, bool cell)
        {
            var doc = new Document();
            var section = doc.AddSection();
            BlockContainer at = section;
            if (cell)
            {
                var table = section.AddTable();
                table.AddColumn();
                at = table.AddRow("")[0];
            }
            var p = at.AddParagraph();
            for (int i = 0; i < notes; i++) p.AddText("some words of the text").AddFootnote("a note").AddText(" ");
            double started = ThreadCpu.Seconds();
            doc.Render();
            return ThreadCpu.Seconds() - started;
        }
    }
}

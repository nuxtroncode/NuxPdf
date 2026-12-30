using System.Security.Cryptography;
using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>
/// A header or footer that is too tall is drawn over by the text of the section, which keeps its place on the page
/// (NUXPDF-117). Before, the text was pushed off the page and nothing said so.
/// </summary>
public static class HeaderRoomTests
{
    /// <summary>A block of an exact height, so that the numbers of a test are round.</summary>
    private static void Block(BlockContainer into, double height) => into.Add(new Spacer(height));

    private static (Document Document, PdfDocument Pdf, double[] BodyTops) Laid(Action<Section> fill, Action<PageSetup>? setup = null, int lines = 1)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 10 };
        setup?.Invoke(doc.PageSetup);
        var section = doc.AddSection();
        fill(section);
        for (int i = 0; i < lines; i++) section.AddParagraph("BODY").SpaceAfter = 0;
        var pdf = doc.Render();
        var back = TestSupport.RoundTrip(pdf);
        return (doc, pdf, back.Pages.SelectMany(page => PageContent.Of(page).Texts.Where(text => text.Value == "BODY").Select(text => text.Y)).ToArray());
    }

    [Theory]
    [InlineData(1e9)]
    [InlineData(700)]
    public static void AHeaderOrFooterFarFromItsEdgeLeavesTheTextOnThePage(double distance)
    {
        foreach (bool header in new[] { true, false })
        {
            var (doc, _, tops) = Laid(s => (header ? s.Header : s.Footer).AddParagraph("h"), setup =>
            {
                if (header) setup.HeaderDistance = distance; else setup.FooterDistance = distance;
            });
            // A page of 792 points: the room for the text is at 504 to 720 under a header, at 72 to 288 over a footer.
            double top = Assert.Single(tops);
            Assert.InRange(top, header ? 504 : 72, header ? 516 : 84);
            var warning = Assert.Single(doc.Warnings);
            Assert.Equal(LayoutWarningKind.HeaderOrFooterTooTall, warning.Kind);
            Assert.Same(doc.Sections[0], warning.Source);
            Assert.StartsWith($"The {(header ? "header" : "footer")} of section 1 is too tall", warning.Message);
        }
    }

    [Fact]
    public static void ATallHeaderLeavesAThirdOfTheRoomForTheTextAndIsNamedWithItsHeightAndTheRoom()
    {
        // The header may end 504 points down, less 4 between it and the text, and starts at 36: 464 points.
        var (doc, pdf, tops) = Laid(s => Block(s.Header, 1000), lines: 40);
        // 216 points hold 18 lines of 11.5.
        Assert.Equal(3, pdf.Pages.Count);
        Assert.All(tops, top => Assert.InRange(top, 504, 720));
        Assert.Equal("The header of section 1 is too tall: it is 1000 points tall and starts 36 points from the edge of the page, where there is room for 464 points. " +
            "The text of the section keeps its place and is drawn over what has no room. Make it shorter, or set a smaller distance or a larger page.", Assert.Single(doc.Warnings).Message);
    }

    [Fact]
    public static void AHeaderThatLeavesOneLineOfTheBaseTextIsAsBefore()
    {
        // A line of 10 points is 11.5 high. With the header at 36 and 4 points beneath it, 668.5 leaves just that.
        var (doc, _, tops) = Laid(s => Block(s.Header, 668.4));
        Assert.Empty(doc.Warnings);
        Assert.InRange(Assert.Single(tops), 708.4, 720);
        (doc, _, tops) = Laid(s => Block(s.Header, 668.6));
        Assert.Single(doc.Warnings);
        Assert.InRange(Assert.Single(tops), 504, 516);
    }

    /// <summary>What such labels drew before NUXPDF-117, byte for byte: the hashes are of commit a25bb0e.</summary>
    [Theory]
    [InlineData(60, 3, true, 1, "75E9280A7A879A5C68AA50CB49D9ACDF2589FA74916709B8366DF30FD8A34036")]
    [InlineData(72, 9, true, 1, "6537D8F9F73B49002AE21357FE29FFF5AAB64E539710BA383BD92DEE3530512C")]
    [InlineData(40, 5, false, 2, "65D130722879A2702FBECD3212C10A3BE15078752879A8AC72F5A5E4C157CA30")]
    public static void ALabelWithAHeaderAndRoomForALineIsDrawnAsBefore(double height, double margin, bool footer, int pages, string sha256)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = 9 };
        doc.PageSetup = new PageSetup { Size = new PageSize(180, height), Margins = new Margins(margin), HeaderDistance = margin, FooterDistance = margin };
        var section = doc.AddSection();
        section.Header.AddParagraph("HEAD").SpaceAfter = 0;
        if (footer) section.Footer.AddParagraph("FOOT").SpaceAfter = 0;
        section.AddParagraph("ONE").SpaceAfter = 0;
        section.AddParagraph("TWO").SpaceAfter = 0;
        var pdf = doc.Render();
        pdf.ToArray();
        Assert.Empty(doc.Warnings);
        Assert.Equal(pages, pdf.Pages.Count);
        Assert.Equal(sha256, Convert.ToHexString(SHA256.HashData(Encoding.Latin1.GetBytes(string.Concat(pdf.Pages.Select(TestSupport.ContentOf))))));
    }

    [Fact]
    public static void ATallHeaderDoesNotCostAnOrdinaryFooterItsPlace()
    {
        // The footer reaches 28 points past its margin (36 + 60 + 4 - 72), which the text can spare.
        var (doc, _, tops) = Laid(s => { Block(s.Header, 1000); Block(s.Footer, 60); }, lines: 3);
        Assert.All(tops, top => Assert.InRange(top, 476, 692));
        string message = Assert.Single(doc.Warnings).Message;
        Assert.Contains("room for 436 points", message);
        Assert.DoesNotContain("footer", message);

        // The same the other way round.
        (doc, _, tops) = Laid(s => { Block(s.Header, 60); Block(s.Footer, 1000); }, lines: 3);
        Assert.All(tops, top => Assert.InRange(top, 100, 316));
        message = Assert.Single(doc.Warnings).Message;
        Assert.Contains("room for 436 points", message);
        Assert.DoesNotContain("header of", message);

        // Where both are too tall each has half, and one warning names both.
        (doc, _, tops) = Laid(s => { Block(s.Header, 1000); Block(s.Footer, 900); });
        Assert.InRange(Assert.Single(tops), 288, 300);
        message = Assert.Single(doc.Warnings).Message;
        Assert.Contains("1000 points tall", message);
        Assert.Contains("the footer, which is 900 points tall", message);
    }

    [Fact]
    public static void ASmallPageKeepsAThirdOfItsRoomForTheText()
    {
        var (doc, _, tops) = Laid(s => s.Header.AddParagraph("h"), setup =>
        {
            setup.Size = new PageSize(200, 40);
            setup.Margins = new Margins(10);
            setup.HeaderDistance = 30;
        });
        // 20 points between the margins: the text has the last third of them, from 23.3 on.
        Assert.InRange(Assert.Single(tops), 30, 36);
        Assert.Single(doc.Warnings);
    }

    /// <summary>
    /// The first line of a page, a picture or a row that is higher than the room beneath a tall header starts higher,
    /// so that it is on the paper. The header leaves 14 points of 100, enough for a line of the base text.
    /// </summary>
    [Fact]
    public static void WhatStartsAPageIsOnThePaperWhereThePaperIsHighEnough()
    {
        const string twenty = "The header of section 1 is too tall: it is 82 points tall and starts 0 points from the edge of the page, where there is room for ";
        static (Document, PageContent[]) On100(Action<Section> body, bool footerLow = false, double margin = 0)
        {
            var (doc, pdf, _) = Laid(s => { Block(s.Header, 82); body(s); }, setup =>
            {
                (setup.Size, setup.Margins, setup.HeaderDistance, setup.FooterDistance) = (new PageSize(300, 100), new Margins(margin), 0, footerLow ? -40 : 0);
            }, lines: 0);
            return (doc, RoundTrip(pdf).Pages.Select(page => PageContent.Of(page)).ToArray());
        }
        static void Heading(Section s, double size) => s.AddParagraph().AddText("BIG").TextStyle.FontSize = size;

        var (doc, pages) = On100(s => { Heading(s, 20); s.AddParagraph("small"); });
        var big = Assert.Single(pages[0].Texts);
        double descent = new PdfFont(PdfFontFace.Helvetica, 20).Descent;
        Assert.Equal(100 - descent, big.Y, 0.02);
        Assert.StartsWith(twenty, Assert.Single(doc.Warnings).Message);
        Assert.Same(doc.Sections[0], doc.Warnings[0].Source);
        // The line of the base text has the room it had before.
        Assert.Equal("small", Assert.Single(pages[1].Texts).Value);
        Assert.InRange(pages[1].Texts[0].Y, 86, 98);

        // A line whose letters are on the paper stays, though the space beneath them passes the edge.
        (doc, pages) = On100(s => s.AddParagraph("small").LineHeight = 16);
        Assert.Empty(doc.Warnings);
        // A picture, and a row.
        (doc, pages) = On100(s => s.AddImage(PdfImage.FromFile(Asset("logo.png")), width: 60));
        var picture = Assert.Single(pages[0].Pictures);
        Assert.Equal(100, picture.Area.Y + picture.Area.Height, 0.02);
        Assert.Single(doc.Warnings);
        (doc, pages) = On100(s => s.AddTable().AddRow("a\nb\nc").Height = 50);
        Assert.All(pages[0].Texts, text => Assert.InRange(text.Y, 0, 100));
        Assert.Contains(doc.Warnings, warning => warning.Kind == LayoutWarningKind.HeaderOrFooterTooTall);
        // Not a row that passes the edge only for its least height: what is at its bottom moves up in it.
        (doc, pages) = On100(s =>
        {
            var table = s.AddTable();
            table.CellPadding = 0;
            var row = table.AddRow("low");
            row.MinHeight = 50;
            row[0].VerticalAlignment = VerticalAlignment.Bottom;
        });
        Assert.InRange(Assert.Single(pages[0].Texts).Y, 86, 98);
        Assert.Empty(doc.Warnings);
        // The warning is there too when the headers are laid out again for the count of pages.
        (doc, pages) = On100(s => { s.Footer.AddParagraph().AddPageCount(); Heading(s, 20); s.AddPageBreak(); s.AddParagraph("small"); }, footerLow: true);
        Assert.Contains(doc.Warnings, warning => warning.Kind == LayoutWarningKind.HeaderOrFooterTooTall);
        // Without a header that reaches past its margin (the letters pass the edge by 3.5 points), and higher than the paper, all is as before.
        (doc, pages) = On100(s => { s.Header.Blocks.Clear(); Heading(s, 95); }, margin: 5);
        Assert.InRange(pages[0].Texts[0].Y, 83, 85);
        Assert.Empty(doc.Warnings);
        (doc, pages) = On100(s => Heading(s, 120));
        Assert.True(pages[0].Texts[0].Y > 180);
        Assert.Empty(doc.Warnings);
    }

    [Fact]
    public static void ARowWithALeastHeightAndATallPictureBeneathATallHeaderAreOnThePage()
    {
        // The text has the room from 504 to 720. The row is 600 high, so what is at its bottom moves up to the margin.
        var (doc, pdf, _) = Laid(s =>
        {
            Block(s.Header, 1000);
            var row = s.AddTable().AddRow("LOW");
            row.MinHeight = 600;
            row[0].VerticalAlignment = VerticalAlignment.Bottom;
            s.AddImage(PdfImage.FromFile(Asset("logo.png")), width: 460);
        }, setup => setup.Margins = new Margins(72, 72, 72, 72), lines: 0);
        var pages = RoundTrip(pdf).Pages.Select(page => PageContent.Of(page)).ToArray();
        Assert.Equal(2, pages.Length);
        Assert.InRange(Assert.Single(pages[0].Texts).Y, 700, 720);
        // The picture would be 230 high, and is made smaller to fit.
        var picture = Assert.Single(pages[1].Pictures).Area;
        Assert.Equal(504, picture.Y, 0.02);
        Assert.Equal(720, picture.Y + picture.Height, 0.02);
        Assert.Single(doc.Warnings);
    }

    /// <summary>
    /// In a section without room a header is laid out once for all pages, but not the block that has the number of
    /// the page.
    /// </summary>
    [Fact]
    public static void EveryPageHasTheWholeHeaderWithItsOwnNumber()
    {
        var (doc, pdf, _) = Laid(s =>
        {
            for (int i = 0; i < 80; i++) s.Header.AddParagraph("line " + i);
            s.Header.AddParagraph("page ").AddPageNumber().AddText(" of ").AddPageCount();
            s.Header.AddTable().AddRow("cell").Cells[0].AddParagraph("n ").AddPageNumber();
        }, lines: 200);
        Assert.Single(doc.Warnings);
        var pages = RoundTrip(pdf).Pages.Select(page => PageContent.Of(page).Texts.Select(text => text.Value).ToList()).ToList();
        Assert.True(pages.Count > 9);
        for (int i = 0; i < pages.Count; i++)
        {
            string all = string.Join("|", pages[i]);
            Assert.Equal(80, pages[i].Count(text => text.StartsWith("line ")));
            Assert.Contains($"page {i + 1} of {pages.Count}", all.Replace("|", ""));
            Assert.Contains($"n {i + 1}", all.Replace("|", ""));
        }
    }

    /// <summary>
    /// Of a paragraph or a table many times longer than the paper, later pages have what is on the paper, in its
    /// place, and not the thousands of lines beneath it. The first two have all of it: the first is
    /// laid out before it is known that there is no room. So the warnings are complete.
    /// </summary>
    [Fact]
    public static void LaterPagesLeaveOutTheLinesOfAHeaderThatAreOffThePaper()
    {
        var (doc, pdf, _) = Laid(s =>
        {
            s.Header.AddParagraph(string.Join("\n", Enumerable.Range(0, 1000).Select(i => "line " + i))).SpaceBefore = 10;
            var table = s.Header.AddTable();
            for (int i = 0; i < 3; i++) table.AddRow("a\nb\nc").Height = 15;
        }, lines: 60);
        var pages = RoundTrip(pdf).Pages.Select(page => PageContent.Of(page).Texts.Where(text => text.Value.StartsWith("line ")).ToList()).ToList();
        Assert.True(pages.Count > 3);
        Assert.All(pages.Take(2), page => Assert.Equal(1000, page.Count));
        var shown = pages[0].Where(text => text.Y < 792).Select(text => (text.Value, Math.Round(text.Y, 2))).ToList();
        foreach (var page in pages.Skip(2))
        {
            Assert.InRange(page.Count, shown.Count, shown.Count + 2);
            Assert.Equal(shown, page.Take(shown.Count).Select(text => (text.Value, Math.Round(text.Y, 2))));
        }
        Assert.Equal(3, doc.Warnings.Count(warning => warning.Kind == LayoutWarningKind.ContentClipped));
        Assert.Equal(1, doc.Warnings.Count(warning => warning.Kind == LayoutWarningKind.HeaderOrFooterTooTall));
    }

    /// <summary>The runs of the first page of which something can be on the paper, and that every later page has them too.</summary>
    private static List<string> SameOnEveryPage(Action<Section> fill)
    {
        var (_, pdf, _) = Laid(fill, lines: 60);
        var pages = RoundTrip(pdf).Pages.Select(page => PageContent.Of(page).Texts.Where(text => text.Value != "BODY").ToList()).ToList();
        Assert.True(pages.Count > 3);
        static List<string> OnThePaper(List<PageContent.Text> texts) =>
            texts.Where(text => text.Y - 0.72 * text.Size < 792 && text.Y + 0.21 * text.Size > 0).Select(text => FormattableString.Invariant($"{text.Value}@{text.X:0.0},{text.Y:0.0}")).ToList();
        var first = OnThePaper(pages[0]);
        Assert.NotEmpty(first);
        Assert.All(pages.Skip(2), page => Assert.Equal(first, OnThePaper(page)));
        // Something of the header or footer is off the paper on the first page.
        Assert.True(first.Count < pages[0].Count);
        return first;
    }

    /// <summary>A cell can reach over the rows beneath its own, and a frame has its own place: neither is left out with a row that is off the paper.</summary>
    [Fact]
    public static void WhatARowOffThePaperDrawsOnItIsOnEveryPage()
    {
        Assert.Contains(SameOnEveryPage(s =>
        {
            var table = s.Header.AddTable();
            for (int i = 0; i < 90; i++) table.AddRow("row " + i);
            table.Rows[85].Cells[0].AddTextFrame(20, 20, 100).AddParagraph("FRAMED");
        }), text => text.StartsWith("FRAMED@"));
        Assert.Contains(SameOnEveryPage(s =>
        {
            var table = s.Footer.AddTable();
            table.AddColumn();
            table.AddColumn();
            for (int i = 0; i < 90; i++)
            {
                var row = table.AddRow();
                if (i == 0) row.AddCell("SPAN", rowSpan: 90).VerticalAlignment = VerticalAlignment.Bottom;
                row.AddCell("row " + i);
            }
        }), text => text.StartsWith("SPAN@"));
    }

    /// <summary>Of a footer taller than the paper the lines above the paper are left out, and one partly on it is not. Letters can be taller than their line.</summary>
    [Fact]
    public static void LinesPartlyOnThePaperAreOnEveryPage()
    {
        static string Lines(int count) => string.Join("\n", Enumerable.Range(0, count).Select(i => "line " + i));
        SameOnEveryPage(s => s.Footer.AddParagraph(Lines(300)));
        foreach (bool footer in new[] { false, true })
            SameOnEveryPage(s =>
            {
                var lines = (footer ? s.Footer : s.Header).AddParagraph(Lines(600));
                lines.LineHeight = 2;
                lines.TextStyle.FontSize = 60;
            });
    }

    [Fact]
    public static void ABookmarkInAHeaderThatIsOnePieceIsFound()
    {
        object key = new();
        Assert.Equal([key], new StackFragment([new LineFragment(), new LineFragment { AnchorKeys = [key] }]).Anchors);
    }

    [Fact]
    public static void MarginsThatLeaveNoRoomAreNamedAndNotTheHeader()
    {
        var (doc, _, _) = Laid(s => s.Header.AddParagraph("h"), setup =>
        {
            (setup.Size, setup.Margins, setup.HeaderDistance) = (new PageSize(200, 100), new Margins(47), 45);
        });
        Assert.Equal("The margins of section 1 leave its text 6 points of height, less than the 11.5 of a line, and the header reaches into that. " +
            "The text is drawn over what has no room. Set smaller margins or a larger page.", Assert.Single(doc.Warnings).Message);
    }

    [Fact]
    public static void TheWarningGivesTheHeightTheHeaderHasWithTheTrueCountOfPages()
    {
        // Thirteen letters of Courier 10 fit on a line of 78 points: with "12" the header takes a line more than
        // with the "1" it is laid out with first. Only the headers are laid out again then.
        static string Warned(Action<Paragraph> end)
        {
            var doc = new Document { Font = PdfFontFamily.Courier, FontSize = 10 };
            doc.PageSetup = new PageSetup { Size = new PageSize(98.5, 400), Margins = new Margins(10) };
            var section = doc.AddSection();
            Block(section.Header, 1000);
            end(section.Header.AddParagraph());
            for (int i = 0; i < 12; i++) section.AddParagraph("text").PageBreakBefore = i > 0;
            Assert.Equal(12, doc.Render().Pages.Count);
            return Assert.Single(doc.Warnings).Message;
        }
        Assert.Equal(Warned(header => header.AddText("ABCDEFGHIJK\n12")), Warned(header => header.AddText("ABCDEFGHIJK ").AddPageCount()));
        Assert.NotEqual(Warned(header => header.AddText("ABCDEFGHIJK 1")), Warned(header => header.AddText("ABCDEFGHIJK ").AddPageCount()));
    }

    [Fact]
    public static void EachSectionIsWarnedOfOnceWithItsNumber()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph("fine");
        for (int i = 0; i < 2; i++)
        {
            var section = doc.AddSection();
            Block(section.Footer, 1000);
            // The page count makes the footers be laid out again on their own.
            section.Footer.AddParagraph().AddPageCount();
            for (int k = 0; k < 3; k++) { section.AddParagraph("text"); section.AddPageBreak(); }
        }
        doc.Render();
        Assert.Equal(["The footer of section 2", "The footer of section 3"], doc.Warnings.Select(warning => warning.Message[..23]));
        Assert.Equal([2, 6], doc.Warnings.Select(warning => warning.PageNumber));
    }
}

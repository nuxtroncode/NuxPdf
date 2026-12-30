using System.Globalization;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>Wrong arguments are refused before anything changes (NUXPDF-112).</summary>
public static class WrongArgumentTests
{
    private static PdfDocument ThreePages()
    {
        var doc = new PdfDocument();
        for (int i = 0; i < 3; i++) doc.AddPage(new PageSize(100 + i, 200));
        return doc;
    }

    private static double[] Widths(PdfDocument doc) => doc.Pages.Select(p => p.Width).ToArray();

    [Theory]
    [InlineData(-1, 0, "from")]
    [InlineData(3, 0, "from")]
    [InlineData(0, -1, "to")]
    [InlineData(0, 3, "to")]
    [InlineData(2, int.MaxValue, "to")]
    public static void MovingAPageToOrFromNowhereIsRefusedAndTheDocumentStays(int from, int to, string named)
    {
        var doc = ThreePages();
        var refused = Assert.Throws<ArgumentOutOfRangeException>(() => doc.MovePage(from, to));
        Equal(named, refused.ParamName);
        Assert.Equal(new double[] { 100, 101, 102 }, Widths(doc));
        Assert.Equal(new double[] { 100, 101, 102 }, Widths(RoundTrip(doc)));
    }

    [Fact]
    public static void APageCanBeMovedToEitherEnd()
    {
        var doc = ThreePages();
        doc.MovePage(0, 2);
        Assert.Equal(new double[] { 101, 102, 100 }, Widths(doc));
        doc.MovePage(2, 0);
        Assert.Equal(new double[] { 100, 101, 102 }, Widths(doc));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public static void TheSizeThatIsSetIsTheSizeThatIsReadOnATurnedPage(int turn)
    {
        var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Rotation = turn;
        page.Size = new PageSize(500, 100);
        Equal(new PageSize(500, 100), page.Size);
        Equal(new PageSize(500, 100), new PageSize(page.Width, page.Height));
        var saved = RoundTrip(doc).Pages[0];
        Equal(new PageSize(500, 100), saved.Size);
        Equal(turn, saved.Rotation);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public static void TheSizeThatIsSetIsReadOnAPageOfAFileWithBoxesAwayFromTheOrigin(int turn)
    {
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [100 200 700 900] /CropBox [150 250 450 650] /Rotate {turn}>>"));
        doc.Pages[0].Size = new PageSize(500, 100);
        Equal(new PageSize(500, 100), RoundTrip(doc).Pages[0].Size);
    }

    [Fact]
    public static void ARotationThatIsChangedAfterTheSizeTurnsTheSheet()
    {
        var page = new PdfDocument().AddPage();
        page.Rotation = 90;
        page.Size = new PageSize(500, 100);
        page.Rotation = 180;
        Equal(new PageSize(100, 500), page.Size);
        page.Rotation = 270;
        Equal(new PageSize(500, 100), page.Size);
    }

    [Theory]
    [InlineData(double.NaN, 100)]
    [InlineData(100, double.NaN)]
    [InlineData(double.PositiveInfinity, 100)]
    [InlineData(100, double.NegativeInfinity)]
    [InlineData(0, 100)]
    [InlineData(100, 0)]
    [InlineData(1e-13, 100)]
    [InlineData(-612, 792)]
    [InlineData(612, -792)]
    [InlineData(2147483648d, 100)]
    [InlineData(100, 1e20)]
    public static void ASizeThatIsNoSizeIsRefusedEverywhereOneIsGiven(double width, double height)
    {
        var size = new PageSize(width, height);
        var doc = ThreePages();
        Equal("size", Assert.Throws<ArgumentOutOfRangeException>(() => doc.AddPage(size)).ParamName);
        Equal("size", Assert.Throws<ArgumentOutOfRangeException>(() => doc.InsertPage(1, size)).ParamName);
        Equal("value", Assert.Throws<ArgumentOutOfRangeException>(() => doc.Pages[1].Size = size).ParamName);
        Assert.Equal(new double[] { 100, 101, 102 }, Widths(doc));
        Equal(new PageSize(101, 200), RoundTrip(doc).Pages[1].Size);
    }

    [Fact]
    public static void TheLargestAndASmallSizeAreTaken()
    {
        var doc = new PdfDocument();
        doc.AddPage(new PageSize(int.MaxValue, 0.001));
        doc.InsertPage(0, new PageSize(0.001, int.MaxValue)).Size = new PageSize(int.MaxValue, int.MaxValue);
        Equal(2, doc.Pages.Count);
        // The least side is not written as 0: the file reads with it, not as a page without a size.
        doc.Pages[1].Size = new PageSize(1e-12, 100);
        Equal(new PageSize(1e-12, 100), RoundTrip(doc).Pages[1].Size);
    }

    /// <summary>A surface on which something was drawn, so that a pen is in force.</summary>
    private static PdfGraphics DrawnOn()
    {
        var g = new PdfDocument().AddPage().Graphics;
        g.DrawLine(new PdfPen(PdfColor.Red, 3), 0, 0, 10, 10);
        return g;
    }

    private static readonly PdfFont Helvetica = new(PdfFontFace.Helvetica, 12);

    private static void RefusedAndNothingWritten<T>(string named, Action<PdfGraphics> draw) where T : ArgumentException
    {
        var g = DrawnOn();
        string before = g.ContentSoFar;
        Equal(named, Assert.Throws<T>(() => draw(g)).ParamName);
        Equal(before, g.ContentSoFar);
    }

    [Fact]
    public static void WhatADrawingCallNeedsMayNotBeNull()
    {
        var image = PdfImage.FromFile(Asset("logo.png"));
        var area = new PdfRect(0, 0, 100, 100);
        RefusedAndNothingWritten<ArgumentNullException>("pen", g => g.DrawLine(null!, 0, 0, 10, 10));
        RefusedAndNothingWritten<ArgumentNullException>("text", g => g.DrawString(null!, Helvetica, PdfColor.Black, 0, 0));
        RefusedAndNothingWritten<ArgumentNullException>("font", g => g.DrawString("a", null!, PdfColor.Black, 0, 0));
        RefusedAndNothingWritten<ArgumentNullException>("text", g => g.DrawText(null!, Helvetica, PdfColor.Black, area));
        RefusedAndNothingWritten<ArgumentNullException>("font", g => g.DrawText("a", null!, PdfColor.Black, area));
        RefusedAndNothingWritten<ArgumentNullException>("image", g => g.DrawImage(null!, 0, 0, 10, 10));
        RefusedAndNothingWritten<ArgumentNullException>("image", g => g.DrawImage(null!, 0, 0, 10));
        RefusedAndNothingWritten<ArgumentNullException>("points", g => g.DrawPolygon(PdfPen.Black(), null, null!));
        RefusedAndNothingWritten<ArgumentNullException>("build", g => g.DrawPath(PdfPen.Black(), PdfColor.Red, null!));
        var tagged = DrawnOn();
        var element = tagged.Page.Document.Structure.Root.AddChild("P");
        tagged.BeginMarkedContent(element);
        string before = tagged.ContentSoFar;
        Equal("element", Assert.Throws<ArgumentNullException>(() => tagged.BeginMarkedContent(null!)).ParamName);
        Equal(before, tagged.ContentSoFar);
        // Where no outline and no fill have a meaning, null stays.
        var free = DrawnOn();
        free.DrawRectangle(null, PdfColor.Red, area);
        free.DrawEllipse(PdfPen.Black(), null, 0, 0, 10, 10);
        free.DrawRoundedRectangle(null, PdfColor.Red, 0, 0, 10, 10, 2);
        free.DrawPolygon(null, null, (0, 0), (10, 10));
        free.DrawPath(null, null, p => p.MoveTo(0, 0).LineTo(1, 1));
        True(free.DrawImage(image, 0, 0, 24) == 12, "the image is drawn");
    }

    [Theory]
    [InlineData(-10)]
    [InlineData(-0.001)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public static void AnImageOfASizeBelowNothingIsRefused(double size)
    {
        foreach (var image in new[] { PdfImage.FromFile(Asset("logo.png")), PdfImage.FromBytes("<svg xmlns='http://www.w3.org/2000/svg' width='9' height='9'><rect width='9' height='9'/></svg>"u8.ToArray()) })
        {
            RefusedAndNothingWritten<ArgumentOutOfRangeException>("width", g => g.DrawImage(image, 50, 50, size, 10));
            RefusedAndNothingWritten<ArgumentOutOfRangeException>("height", g => g.DrawImage(image, 50, 50, 10, size));
            RefusedAndNothingWritten<ArgumentOutOfRangeException>("width", g => g.DrawImage(image, 50, 50, size));
            var free = DrawnOn();
            free.DrawImage(image, 50, 50, 0, 10);
            free.Scale(-1, 1);
            free.DrawImage(image, -60, 50, 10, 10);
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-0.001)]
    [InlineData(double.NegativeInfinity)]
    public static void ARadiusBelowNothingIsRefused(double radius) =>
        RefusedAndNothingWritten<ArgumentOutOfRangeException>("radius", g => g.DrawRoundedRectangle(PdfPen.Black(), PdfColor.Red, 10, 10, 100, 50, radius));

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    [InlineData(double.PositiveInfinity)]
    public static void ARadiusOfNothingOrMoreThanHalfASideIsDrawn(double radius)
    {
        var g = DrawnOn();
        string before = g.ContentSoFar;
        g.DrawRoundedRectangle(PdfPen.Black(), null, 10, 10, 100, 50, radius);
        True(g.ContentSoFar.Length > before.Length, "something is drawn");
    }

    public static readonly TheoryData<string> PathsWithoutAStart = new() { "line", "curve", "close, line", "caught", "line, then move" };

    [Theory]
    [MemberData(nameof(PathsWithoutAStart))]
    public static void APathThatStartsWithALineOrACurveIsRefused(string path)
    {
        Action<PdfPathBuilder> build = path switch
        {
            "line" => p => p.LineTo(10, 10),
            "curve" => p => p.CurveTo(1, 1, 2, 2, 3, 3).Close(),
            "close, line" => p => p.Close().LineTo(10, 10),
            "caught" => p => { try { p.LineTo(10, 10); } catch (InvalidOperationException) { } p.MoveTo(0, 0).LineTo(5, 5); },
            _ => p => p.LineTo(10, 10).MoveTo(0, 0),
        };
        var g = DrawnOn();
        string before = g.ContentSoFar;
        var refused = Assert.Throws<InvalidOperationException>(() => g.DrawPath(PdfPen.Black(), PdfColor.Red, build));
        Assert.Contains("MoveTo", refused.Message);
        Equal(before, g.ContentSoFar);
    }

    [Fact]
    public static void ALineMayGoOnFromARectangleAndFromAClosedPath()
    {
        var g = DrawnOn();
        g.DrawPath(PdfPen.Black(), null, p => p.Rectangle(0, 0, 5, 5).LineTo(9, 9));
        g.DrawPath(PdfPen.Black(), null, p => p.MoveTo(0, 0).LineTo(5, 5).Close().CurveTo(1, 1, 2, 2, 3, 3));
        Assert.Contains("0 0 5 5 re 9 9 l S", g.ContentSoFar);
        Assert.Contains("h 1 1 2 2 3 3 c S", g.ContentSoFar);
    }

    // ---- images taller than the page --------------------------------------------------------

    /// <summary>A page 400 by 100 with margins of 20, so with room for 60; logo.png is 240 by 120 pixels.</summary>
    private static (PdfDocument Pdf, List<(double Width, double Height, double X, double Bottom)> Images) Laid(Action<Section, PdfImage> fill)
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(400, 100), Margins = new Margins(20), HeaderDistance = 5, FooterDistance = 5 };
        fill(section, PdfImage.FromFile(Asset("logo.png")));
        var pdf = RoundTrip(doc.Render());
        return (pdf, Images(pdf));
    }

    /// <summary>Where the images of a document are drawn: size, left edge and bottom edge, from the top of the page.</summary>
    private static List<(double Width, double Height, double X, double Bottom)> Images(PdfDocument pdf)
    {
        static double Number(Group g) => double.Parse(g.Value, CultureInfo.InvariantCulture);
        return pdf.Pages.SelectMany(p => Regex.Matches(ContentOf(p), @"([-\d.]+) 0 0 -([\d.]+) ([-\d.]+) ([-\d.]+) cm /\S+ Do"))
            .Select(m => (Number(m.Groups[1]), Number(m.Groups[2]), Number(m.Groups[3]), Number(m.Groups[4]))).ToList();
    }

    [Fact]
    public static void AnImageTallerThanThePageIsMadeToFitInProportion()
    {
        var (_, images) = Laid((s, image) => { s.AddImage(image, width: 250).Alignment = TextAlignment.Center; });
        // 120 wide by 60, in the middle of the 360 of the text, from the top margin to the bottom one.
        Assert.Equal((120, 60, 140, 80), Assert.Single(images));
    }

    [Fact]
    public static void AnImageWithoutAWidthFitsToo()
    {
        var (_, images) = Laid((s, image) => s.AddImage(image));
        Assert.Equal((120, 60, 20, 80), Assert.Single(images));
    }

    [Fact]
    public static void AnImageTallerThanThePageFitsInACellAndInATableInACell()
    {
        var (_, images) = Laid((s, image) =>
        {
            var table = s.AddTable();
            table.CellPadding = 5;
            table.AddColumn(300);
            table.AddRow()[0].AddImage(image, width: 250);
            var inner = table.AddRow()[0].AddTable();
            inner.CellPadding = 5;
            inner.AddRow()[0].AddImage(image, width: 250);
            s.AddImage(image, width: 250);
        });
        Assert.Equal(new[] { (110.0, 55.0), (100.0, 50.0), (120.0, 60.0) }, images.Select(i => (i.Width, i.Height)).ToArray());
        foreach (var image in images) True(image.Bottom <= 80, $"above the bottom margin: {image.Bottom}");
    }

    [Fact]
    public static void TheRoomIsWhatTheHeaderAndTheFooterLeave()
    {
        var (_, images) = Laid((s, image) =>
        {
            s.Header.AddImage(image, width: 40); // 20 high at 5: the text starts at 5 + 20 + 6 + 4 = 35
            s.AddImage(image, width: 250);
        });
        Equal(2, images.Count);
        Equal((90.0, 45.0), (images[1].Width, images[1].Height));
        Equal(80.0, images[1].Bottom);
    }

    [Fact]
    public static void TheRoomIsThatOfTheSectionTheImageIsIn()
    {
        var doc = new Document();
        var image = PdfImage.FromFile(Asset("logo.png"));
        foreach (double height in new[] { 100.0, 300, 140 })
        {
            var section = doc.AddSection();
            section.PageSetup = new PageSetup { Size = new PageSize(400, height), Margins = new Margins(20) };
            section.AddImage(image, width: 360);
        }
        var sizes = Images(RoundTrip(doc.Render())).Select(i => (i.Width, i.Height)).ToArray();
        Assert.Equal(new[] { (120.0, 60.0), (360.0, 180.0), (200.0, 100.0) }, sizes);
    }

    [Theory]
    [InlineData(false, 120, 60)]
    [InlineData(true, 120, 60)]
    // A hundredth of a point over is within the tolerance that pages are filled with.
    [InlineData(false, 120.016, 60.008)]
    [InlineData(true, 120.016, 60.008)]
    public static void AnImageThatJustFitsKeepsItsSizeExactly(bool inCell, double width, double height)
    {
        var (_, images) = Laid((s, image) =>
        {
            if (!inCell) { s.AddImage(image, width); return; }
            var table = s.AddTable();
            table.CellPadding = 0;
            table.AddRow()[0].AddImage(image, width);
        });
        Equal((width, height), (images[0].Width, images[0].Height));
    }

    /// <summary>A page 400 by 300 with margins of 20, so with room for 260; the image is 100 by 200 pixels.</summary>
    private static (int Pages, List<(double Width, double Height, double X, double Bottom)> Images) OnAPageOf300(Action<Section, PdfImage> fill)
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(400, 300), Margins = new Margins(20) };
        fill(section, TallImage);
        var pdf = RoundTrip(doc.Render());
        return (pdf.Pages.Count, Images(pdf));
    }

    private static readonly PdfImage TallImage = PdfImage.FromBytes(HostileFiles.PngOfZeros(100, 200, colorType: 0, bitDepth: 8));

    [Theory]
    [InlineData("image", 1, 1)]
    [InlineData("three", 3, 3)]
    [InlineData("heading", 2, 1)]
    [InlineData("cell", 1, 1)]
    [InlineData("cell without padding", 1, 1)]
    [InlineData("three cells without padding", 3, 3)]
    [InlineData("table in a cell without padding", 1, 1)]
    [InlineData("joined rows without padding", 1, 1)]
    public static void SpaceBeforeATooTallImageLeavesNoBlankPage(string what, int pages, int count)
    {
        var laid = OnAPageOf300((s, image) =>
        {
            void Table(Action<TableCell> fill, double padding)
            {
                var table = s.AddTable();
                table.CellPadding = padding;
                table.SpaceBefore = 0; // or the space above the table alone makes it more than a page
                fill(table.AddRow()[0]);
            }
            for (int i = 0; i < (what.StartsWith("three") ? 3 : 1); i++)
            {
                s.AddSpacer(100);
                switch (what)
                {
                    case "heading": s.AddHeading("A heading", 1); s.AddImage(image, width: 150); break;
                    case "cell": Table(c => c.AddImage(image, width: 150), 4); break;
                    case "cell without padding" or "three cells without padding": Table(c => c.AddImage(image, width: 150), 0); break;
                    case "table in a cell without padding":
                        Table(c => { var inner = c.AddTable(); inner.CellPadding = 0; inner.AddRow()[0].AddImage(image, width: 150); }, 0);
                        break;
                    case "joined rows without padding":
                        var joined = s.AddTable();
                        joined.CellPadding = 0;
                        joined.SpaceBefore = 0;
                        var first = joined.AddRow()[0];
                        first.RowSpan = 2;
                        first.AddImage(image, width: 150);
                        joined.AddRow();
                        break;
                    default: s.AddImage(image, width: 150); break;
                }
            }
        });
        Equal(pages, laid.Pages);
        Equal(count, laid.Images.Count);
        foreach (var i in laid.Images) True(i.Bottom <= 280.001 && i.Height > 200, $"an image on the page: {i}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFrameAfterATooTallImageComesOnTheNextPage(bool inCell)
    {
        // The image fills its page. What follows it goes on as it did when the image ran over the bottom: a frame,
        // which takes no room of its own, is on the next page and not on the image's.
        var laid = OnAPageOf300((s, image) =>
        {
            if (inCell)
            {
                var table = s.AddTable();
                table.CellPadding = 0;
                table.SpaceAfter = 0;
                table.AddRow()[0].AddImage(image, width: 150);
            }
            else s.AddImage(image, width: 150).SpaceAfter = 0;
            s.AddTextFrame(0, 0, 100).Content.AddParagraph("After");
        });
        Equal(2, laid.Pages);
    }

    [Fact]
    public static void AJoinedRowWithAnImageThatFillsThePageStartsWhereItIs()
    {
        // As a joined row taller than a page does: the text beside the image begins beneath the rows before, and the
        // image follows on the next page. Without padding the row is exactly as tall as the room.
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(400, 300), Margins = new Margins(20) };
        var table = section.AddTable();
        table.CellPadding = 0;
        table.SpaceBefore = 0;
        var first = table.AddRow();
        first[0].RowSpan = 2;
        first[0].AddParagraph("Side");
        first[1].AddParagraph("First");
        first[2].AddParagraph("Row");
        var second = table.AddRow();
        second[0].AddImage(PdfImage.FromBytes(HostileFiles.PngOfZeros(100, 400, colorType: 0, bitDepth: 8)), width: 100);
        second[1].AddParagraph("Beside");
        var pdf = RoundTrip(doc.Render());
        Equal(2, pdf.Pages.Count);
        Assert.Contains("(Beside)", ContentOf(pdf.Pages[0]));
        Equal(260.0, Assert.Single(Images(pdf)).Height);
    }

    [Fact]
    public static void ARowWithAnExactHeightIsAsTallAsItSaysWhateverIsInIt()
    {
        // The row is as tall as the room, and it fits a page: space before it stays behind, as before such a row
        // with text. The image in it, made smaller, does not make it count as taller than a page.
        var laid = OnAPageOf300((s, image) =>
        {
            s.AddSpacer(100);
            var table = s.AddTable();
            table.CellPadding = 0;
            table.SpaceBefore = 0;
            var row = table.AddRow();
            row.Height = 260;
            row[0].AddImage(image, width: 150);
        });
        Equal(2, laid.Pages);
    }

    [Fact]
    [Trait("KnownDefect", "NUXPDF-119")]
    public static void JoinedRowsAFewPointsTallerThanAPageDoNotGoOneRowToAPage()
    {
        // The image is 256 points high and the room is 260: with its padding the cell that spans the two rows is 4
        // points more than a page holds. Each row goes to a page of its own, and the image to a third.
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        section.PageSetup = new PageSetup { Size = new PageSize(400, 300), Margins = new Margins(20) };
        var table = section.AddTable();
        var first = table.AddRow();
        first[0].RowSpan = 2;
        first[0].AddImage(TallImage, width: 128);
        first[1].AddParagraph("bbb");
        table.AddRow()[0].AddParagraph("ccc");
        var pdf = RoundTrip(doc.Render());
        var pages = pdf.Pages.Select(ContentOf).ToList();
        Equal(256.0, Assert.Single(Images(pdf)).Height);
        KnownDefect.Expect("NUXPDF-119", "joined rows a few points taller than a page do not go one row to a page", () =>
            Assert.Contains(pages, page => page.Contains("(bbb)") && page.Contains("(ccc)")));
    }

    [Theory]
    [InlineData(140, 50, 100)]
    // The padding beneath runs over the bottom margin, the image does not: 60 + 200 is the room.
    [InlineData(60, 100, 200)]
    // Past the margin, it is made smaller to what is left beneath the padding above it.
    [InlineData(100, 80, 160)]
    public static void CellPaddingMakesATooTallImageSmallerOnlyAsFarAsTheMarginAsks(double padding, double width, double height)
    {
        var laid = OnAPageOf300((s, image) =>
        {
            var table = s.AddTable();
            table.CellPadding = padding;
            table.AddRow()[0].AddImage(image, width: padding is 60 or 100 ? 100 : 50);
        });
        Equal((width, height), (laid.Images[0].Width, laid.Images[0].Height));
    }

    [Fact]
    public static void ThePaddingsOfTablesInTablesAddUp()
    {
        var laid = OnAPageOf300((s, image) =>
        {
            var outer = s.AddTable();
            outer.CellPadding = 50;
            var inner = outer.AddRow()[0].AddTable();
            inner.CellPadding = 50;
            inner.AddRow()[0].AddImage(image, width: 100);
        });
        Equal((80.0, 160.0), (laid.Images[0].Width, laid.Images[0].Height));
    }

    [Theory]
    [InlineData(35.5, 100)]
    [InlineData(36, 36)]
    public static void WhereAPageHasLittleRoomAnImageKeepsItsSize(double room, double height)
    {
        var (_, images) = Laid((s, image) =>
        {
            s.PageSetup!.Margins = new Margins((100 - room) / 2, 20, (100 - room) / 2, 20);
            s.AddImage(image, width: 200);
        });
        Equal(height, images[0].Height);
    }

    [Fact]
    public static void AnImageThatFitsInAHeaderAFooterOrAFrameKeepsItsSize()
    {
        // Two pages: the header and the footer of the second are laid out once a page's room, here 15, is known.
        static void TwoPages(Section s) { s.AddParagraph("Text"); s.Add(new PageBreak()); s.AddParagraph("Text"); }
        var (_, header) = Laid((s, image) => { s.Header.AddImage(image, width: 100); TwoPages(s); });
        var (_, footer) = Laid((s, image) => { s.Footer.AddImage(image, width: 100); TwoPages(s); });
        True(header.Count > 1 && footer.Count > 1, "a header and a footer image on more than one page");
        foreach (var i in header.Concat(footer)) Equal((100.0, 50.0), (i.Width, i.Height));
        var (_, frame) = Laid((s, image) =>
        {
            s.AddTextFrame(0, 0, 300).Content.AddImage(image, width: 250);
            s.AddTextFrame(0, 0, 300).Content.AddTable().AddRow()[0].AddImage(image, width: 250);
        });
        Assert.Equal(new[] { (250.0, 125.0), (250.0, 125.0) }, frame.Select(i => (i.Width, i.Height)).ToArray());
    }

    [Fact]
    public static void AnImageInTheTextAfterAFrameStillFits()
    {
        var (_, images) = Laid((s, image) =>
        {
            s.AddTextFrame(0, 0, 100).Content.AddParagraph("In a frame");
            s.AddImage(image, width: 250);
        });
        Equal((120.0, 60.0), (images[0].Width, images[0].Height));
    }

    [Fact]
    public static void WhereAPageHasNoRoomAtAllAnImageKeepsItsSize()
    {
        var (_, images) = Laid((s, image) =>
        {
            s.PageSetup!.Margins = new Margins(60, 20, 60, 20);
            s.AddImage(image, width: 250);
        });
        Equal((250.0, 125.0), (images[0].Width, images[0].Height));
    }
}

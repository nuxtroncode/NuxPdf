using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-105. A page of a damaged file whose box has a number beyond what page content may hold threw
/// <see cref="ArgumentOutOfRangeException"/> when it was drawn on, which is the exception for a wrong argument
/// of the caller. Such a page is given a box that can be drawn on before its first drawing surface is made, with a
/// warning, and strict mode refuses the drawing. Until then, and when it is only saved or copied, the page keeps the
/// boxes of the file: the format allows them, and the page is shown as it was.
/// </summary>
public static partial class DamagedFileTests
{
    private const string BeyondDrawing = "has a corner beyond 2,147,483,647 either way, or is wider or higher than that, and what is drawn on a page cannot hold such a number";

    private static byte[] PageOfSize(string boxes) => RawPdf.Build("/Root 1 0 R", Catalog, Pages, $"<</Type /Page /Parent 2 0 R {boxes} /Contents 4 0 R>>", Content);

    /// <summary>Draws from corner to corner of every page and on its edges, over and under what is there, and saves.</summary>
    private static byte[] DrawnAcross(PdfDocument doc)
    {
        foreach (var page in doc.Pages)
            foreach (var layer in new[] { PdfContentLayer.Over, PdfContentLayer.Under })
            {
                using var g = page.CreateGraphics(layer);
                g.DrawLine(PdfPen.Black(), 0, 0, page.Width, page.Height);
                g.DrawRectangle(PdfPen.Black(), null, 0, 0, page.Width, page.Height);
                g.DrawString("Seen", new PdfFont(PdfFontFace.Helvetica, 9), PdfColor.Black, page.Width / 2, page.Height / 2);
                page.AddLink(new PdfRect(0, 0, page.Width, page.Height), "https://example.com/");
            }
        return doc.ToArray();
    }

    private const string CutToReach = "The part of it that lies within 1,073,741,823 of the origin either way, {0}, is its /MediaBox from now on.";
    private const string CutToTheLimit = "The part of it that lies within 2,147,483,647 either way, {0}, is its /MediaBox from now on.";
    private const string OutOfReach = "No part of it that can be drawn on lies within 2,147,483,647 either way";
    private const string LetterNow = OutOfReach + ", so the page has the size of US Letter, 612 by 792 points, from now on, and what it showed where it was is not on it.";

    private static string SheetBeyond(string box, string done, int page = 1, int number = 3) =>
        $"Page {page} (object {number}) cannot be drawn on as it is: its /MediaBox, {box}, {BeyondDrawing}. {done}";

    private static string ShownPartBeyond(string box, string done) =>
        $"Page 1 (object 3) cannot be drawn on as it is: the part of it that is shown, its /CropBox of {box}, {BeyondDrawing}. {done}";

    /// <summary>
    /// A file whose first page has a box that cannot be drawn on. Opened, saved and copied into another document,
    /// the page keeps its boxes and nothing is said, in strict mode too. Strict mode refuses the drawing, each time,
    /// and changes nothing. Otherwise the page is drawn on across its whole size, with these warnings, and what is
    /// saved is in order. Returns that document after it was drawn on.
    /// </summary>
    private static PdfDocument DrawnOnAfterItsBoxWasSeenTo(byte[] file, string kept, params string[] messages)
    {
        foreach (var mode in new[] { new PdfOpenOptions(), Strict })
        {
            var asItIs = PdfDocument.Open(file, mode);
            asItIs.CompressObjects = false;
            Assert.Contains(kept, Text(asItIs.ToArray()));
            var merged = PdfDocument.Merge(PdfDocument.Open(file, mode));
            merged.CompressObjects = false;
            Assert.Contains(kept, Text(merged.ToArray()));
            Equal(0, asItIs.Warnings.Count, "Warnings of a file that is only saved: " + string.Join(" | ", asItIs.Warnings));
        }

        var strict = PdfDocument.Open(file, Strict);
        for (int time = 0; time < 2; time++)
            Assert.Equal(messages[0] + StrictAdvice, Assert.Throws<PdfFormatException>(() => strict.Pages[0].CreateGraphics()).Message);
        True(strict.AsOpened, "a refused drawing surface changes nothing");
        strict.CompressObjects = false;
        Assert.Contains(kept, Text(strict.ToArray()));

        // Before: ArgumentOutOfRangeException from CreateGraphics.
        var doc = PdfDocument.Open(file);
        byte[] saved = TestOutput.Record(DrawnAcross(doc));
        Assert.Equal(messages, doc.Warnings.Select(w => w.Message).ToArray());
        True(doc.Warnings.All(w => w.Kind == PdfWarningKind.PageSizeAssumed && w.ObjectNumber == 3), "each is about the size of the page, object 3");
        var back = PdfDocument.Open(saved, Strict);
        Equal(doc.Pages[0].Size, back.Pages[0].Size, "the size it is saved with:");
        Assert.Contains("(Seen) Tj", ContentOf(back.Pages[0]));
        Assert.Contains(Drawn, ContentOf(back.Pages[0]));
        // What was saved can be drawn on as it is.
        DrawnAcross(back);
        Equal(0, back.Warnings.Count);
        return doc;
    }

    [Theory]
    [InlineData("[-2147483648 0 200 200]", "[-1073741823 0 200 200]", 1073742023.0, 200.0)]                      // the file the fuzzer found
    [InlineData("[0 0 2147483648 100]", "[0 0 1073741823 100]", 1073741823.0, 100.0)]
    [InlineData("[0 0 100 -2147483648.5]", "[0 -1073741823 100 0]", 100.0, 1073741823.0)]
    [InlineData("[0 0 9000000000000000000 9000000000000000000]", "[0 0 1073741823 1073741823]", 1073741823.0, 1073741823.0)]
    [InlineData("[-340282346638528859811704183484516925440.0 -340282346638528859811704183484516925440.0 340282346638528859811704183484516925440.0 340282346638528859811704183484516925440.0]",
        "[-1073741823 -1073741823 1073741823 1073741823]", 2147483646.0, 2147483646.0)]
    // Each number can be written, and the page is wider or higher than one can be.
    [InlineData("[-2147483647 0 2147483647 100]", "[-1073741823 0 1073741823 100]", 2147483646.0, 100.0)]
    [InlineData("[0 2000000000 100 -2000000000]", "[0 -1073741823 100 1073741823]", 100.0, 2147483646.0)]
    // The near corner and the width can be written, and the far corner cannot.
    [InlineData("[1000000000 0 3000000000 100]", "[1000000000 0 1073741823 100]", 73741823.0, 100.0)]
    [InlineData("[0 -3000000000 100 -1000000000]", "[0 -1073741823 100 -1000000000]", 100.0, 73741823.0)]
    public static void APageLargerThanCanBeDrawnOnIsCutToWhatLiesWithinReachWhenItIsDrawnOn(string box, string cut, double width, double height)
    {
        foreach (int turn in new[] { 0, 90, 180, 270 })
        {
            string shown = box.Replace("340282346638528859811704183484516925440.0", "340282346638529000000000000000000000000");
            var doc = DrawnOnAfterItsBoxWasSeenTo(PageOfSize($"/MediaBox {box} /Rotate {turn}"), $"/MediaBox {box}", SheetBeyond(shown, string.Format(CutToReach, cut)));
            Equal(turn is 90 or 270 ? new PageSize(height, width) : new PageSize(width, height), doc.Pages[0].Size);
        }
    }

    [Theory]
    // A page that could be drawn on before, turned one way or another: its far edge is beyond the limit.
    [InlineData("[2147483600 0 2147483700 100]", "[2147483600 0 2147483647 100]", 47.0, 100.0)]
    [InlineData("[0 -2147483648 100 -2147483000]", "[0 -2147483647 100 -2147483000]", 100.0, 647.0)]
    [InlineData("[-2147483648 0 -2147483000 100]", "[-2147483647 0 -2147483000 100]", 647.0, 100.0)]
    [InlineData("[2000000000 2000000000 2200000000 2200000000]", "[2000000000 2000000000 2147483647 2147483647]", 147483647.0, 147483647.0)]
    [InlineData("[-2200000000 -2200000000 -2000000000 -2000000000]", "[-2147483647 -2147483647 -2000000000 -2000000000]", 147483647.0, 147483647.0)]
    public static void APageFarOutKeepsWhatOfItLiesWithinTheLargestNumberWhenItIsDrawnOn(string box, string cut, double width, double height)
    {
        foreach (int turn in new[] { 0, 90, 180, 270 })
        {
            var doc = DrawnOnAfterItsBoxWasSeenTo(PageOfSize($"/MediaBox {box} /Rotate {turn}"), $"/MediaBox {box}", SheetBeyond(box, string.Format(CutToTheLimit, cut)));
            Equal(turn is 90 or 270 ? new PageSize(height, width) : new PageSize(width, height), doc.Pages[0].Size);
        }
    }

    [Fact]
    public static void TheSizeOfAPageIsTheFilesUntilItIsDrawnOnAndTheCorrectedOneAfter()
    {
        var doc = PdfDocument.Open(PageOfSize("/MediaBox [2147483600 0 2147483700 100]"));
        var page = doc.Pages[0];
        Equal(new PageSize(100, 100), page.Size);
        using (page.CreateGraphics()) Equal(new PageSize(47, 100), new PageSize(page.Width, page.Height));
        Equal(new PageSize(47, 100), page.Size);
    }

    [Theory]
    // A page of an ordinary size that lies where no number of page content reaches.
    [InlineData("[3000000000 0 3000000200 300]")]
    [InlineData("[100 -3000000200 400 -3000000000]")]
    // Nothing of it lies within the limit: its near edge is on it.
    [InlineData("[2147483647 0 4294967294 100]")]
    [InlineData("[0 2147483647 100 4294967294]")]
    // What lies within the limit one way is too high to be drawn on.
    [InlineData("[2000000000 -2000000000 2000000100 2000000000]")]
    public static void APageThatLiesOutOfReachGetsTheSizeOfLetterWhenItIsDrawnOn(string box)
    {
        foreach (int turn in new[] { 0, 90, 180, 270 })
        {
            var doc = DrawnOnAfterItsBoxWasSeenTo(PageOfSize($"/MediaBox {box} /Rotate {turn}"), $"/MediaBox {box}", SheetBeyond(box, LetterNow));
            Equal(turn is 90 or 270 ? new PageSize(792, 612) : new PageSize(612, 792), doc.Pages[0].Size);
        }
    }

    [Theory]
    [InlineData("[-2147483647 -2147483647 -2147483000 -2147483000]", 647.0, 647.0)]
    [InlineData("[2147483000 0 2147483647 100]", 647.0, 100.0)]
    [InlineData("[0 2147483547 2147483647 2147483647]", 2147483647.0, 100.0)]
    public static void APageInAFarCornerOfWhatCanBeDrawnOnIsKeptAndCanBeDrawnOnHoweverItIsTurned(string box, double width, double height)
    {
        foreach (int turn in new[] { 0, 90, 180, 270 })
        {
            byte[] file = PageOfSize($"/MediaBox {box} /Rotate {turn}");
            var doc = PdfDocument.Open(file, Strict);
            Equal(turn is 90 or 270 ? new PageSize(height, width) : new PageSize(width, height), doc.Pages[0].Size);
            doc.CompressObjects = false;
            byte[] saved = TestOutput.Record(DrawnAcross(doc));
            Assert.Contains($"/MediaBox {box}", Text(saved));
            Equal(0, doc.Warnings.Count);
        }
    }

    [Theory]
    [InlineData("[0 0 2147483647 2147483647]", 2147483647.0, 2147483647.0)]
    [InlineData("[-2147483647 -2147483647 0 0]", 2147483647.0, 2147483647.0)]
    [InlineData("[-1000000000 -1000000000 1000000000 1000000000]", 2000000000.0, 2000000000.0)]
    [InlineData("[0.5 0.25 2147483646.5 100.25]", 2147483646.0, 100.0)]
    [InlineData("[0 0 14400 14400]", 14400.0, 14400.0)]
    // The far corner is worked out again from the near one and the width, and rounding does not carry it past.
    [InlineData("[0.1 0.3 2147483647 2147483647]", 2147483646.9, 2147483646.7)]
    [InlineData("[-2147483647 -2147483647 -0.7 -0.1]", 2147483646.3, 2147483646.9)]
    public static void APageSizeUpToTheLargestNumberOfPageContentIsKeptAndCanBeDrawnOn(string box, double width, double height)
    {
        byte[] file = PageOfSize($"/MediaBox {box}");
        var doc = PdfDocument.Open(file, Strict);
        Equal(new PageSize(width, height), doc.Pages[0].Size);
        doc.CompressObjects = false;
        byte[] saved = TestOutput.Record(DrawnAcross(doc));
        Assert.Contains($"/MediaBox {box}", Text(saved));
        Equal(0, doc.Warnings.Count);
        Assert.Contains("(Seen) Tj", ContentOf(PdfDocument.Open(saved, Strict).Pages[0]));
    }

    [Fact]
    public static void ASheetThatLiesOutOfReachIsReplacedByThePartThatIsShown()
    {
        var doc = DrawnOnAfterItsBoxWasSeenTo(PageOfSize("/MediaBox [3000000000 0 4000000000 4000000000] /CropBox [10 20 110 220]"), "/MediaBox [3000000000 0 4000000000 4000000000] /CropBox [10 20 110 220]",
            SheetBeyond("[3000000000 0 4000000000 4000000000]", OutOfReach + ". The part of it that is shown, its /CropBox of [10 20 110 220], is its /MediaBox as well from now on, so the page is shown as before."));
        Equal(new PageSize(100, 200), doc.Pages[0].Size);
        Assert.Equal(new[] { 10.0, 20, 110, 220 }, Enumerable.Range(0, 4).Select(doc.Pages[0].Dictionary.GetArray("MediaBox")!.Number).ToArray());
    }

    [Fact]
    public static void ASheetLargerThanCanBeDrawnOnIsCutAndThePartThatIsShownStays()
    {
        var doc = DrawnOnAfterItsBoxWasSeenTo(PageOfSize("/MediaBox [0 0 4000000000 4000000000] /CropBox [10 20 110 220]"), "/MediaBox [0 0 4000000000 4000000000] /CropBox [10 20 110 220]",
            SheetBeyond("[0 0 4000000000 4000000000]", string.Format(CutToReach, "[0 0 1073741823 1073741823]")));
        Equal(new PageSize(100, 200), doc.Pages[0].Size);
        Assert.Equal(new[] { 10.0, 20, 110, 220 }, Enumerable.Range(0, 4).Select(doc.Pages[0].Dictionary.GetArray("CropBox")!.Number).ToArray());
        Assert.Equal(new[] { 0.0, 0, 1073741823, 1073741823 }, Enumerable.Range(0, 4).Select(doc.Pages[0].Dictionary.GetArray("MediaBox")!.Number).ToArray());
    }

    private const string OffTheSheet = "No part of that box lies on the sheet of the page, so the box is taken off the page, which is shown whole from now on.";

    [Theory]
    // What lies on the sheet is shown, as a viewer shows it.
    [InlineData("[-9000000000 50 9000000000 250]", "The part of that box that lies on the sheet of the page, [0 50 200 250], is its /CropBox from now on.", 200.0, 200.0)]
    [InlineData("[0 0 10000000000 10000000000]", "The part of that box that lies on the sheet of the page, [0 0 200 300], is its /CropBox from now on.", 200.0, 300.0)]
    [InlineData("[150 9000000000 -2147483648 100]", "The part of that box that lies on the sheet of the page, [0 100 150 300], is its /CropBox from now on.", 150.0, 200.0)]
    // Nothing of it does: the page is shown whole.
    [InlineData("[5000000000 5000000000 6000000000 6000000000]", OffTheSheet, 200.0, 300.0)]
    // The near corner and the width can be written, and the far corner cannot.
    [InlineData("[100 2147483647 150 4294967294]", OffTheSheet, 200.0, 300.0)]
    [InlineData("[100 2000000000 4000000000 2000000100]", OffTheSheet, 200.0, 300.0)]
    [InlineData("[100 100 2247483647 2247483647]", "The part of that box that lies on the sheet of the page, [100 100 200 300], is its /CropBox from now on.", 100.0, 200.0)]
    public static void AShownPartThatCannotBeDrawnOnIsCutToTheSheetWhenThePageIsDrawnOn(string crop, string done, double width, double height)
    {
        foreach (int turn in new[] { 0, 90, 180, 270 })
        {
            var doc = DrawnOnAfterItsBoxWasSeenTo(PageOfSize($"/MediaBox [0 0 200 300] /CropBox {crop} /Rotate {turn}"), $"/MediaBox [0 0 200 300] /CropBox {crop}", ShownPartBeyond(crop, done));
            Equal(turn is 90 or 270 ? new PageSize(height, width) : new PageSize(width, height), doc.Pages[0].Size);
        }
    }

    [Fact]
    public static void AShownPartThatCannotBeDrawnOnIsNotTakenForASheetThatLiesOutOfReach()
    {
        // The sheet gets the part that is shown where that can be drawn on. This one cannot: the page gets the size
        // of Letter, and of the part that is shown what lies on that.
        var doc = DrawnOnAfterItsBoxWasSeenTo(PageOfSize("/MediaBox [5000000000 0 5000000200 300] /CropBox [100 100 3000000000 400]"), "/MediaBox [5000000000 0 5000000200 300] /CropBox [100 100 3000000000 400]",
            SheetBeyond("[5000000000 0 5000000200 300]", LetterNow),
            ShownPartBeyond("[100 100 3000000000 400]", "The part of that box that lies on the sheet of the page, [100 100 612 400], is its /CropBox from now on."));
        Equal(new PageSize(512, 300), doc.Pages[0].Size);
    }

    [Fact]
    public static void ASheetThatAGroupOfPagesGivesIsCutForThePageThatIsDrawnOnAndForNoOther()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 5 0 R 6 0 R] /Count 3 /MediaBox [0 0 2147483648 2147483648]>>",
            "<</Type /Page /Parent 2 0 R /Contents 4 0 R>>", Content, "<</Type /Page /Parent 2 0 R /Contents 4 0 R /MediaBox [0 0 50 60]>>", "<</Type /Page /Parent 2 0 R /Contents 4 0 R>>");
        var doc = PdfDocument.Open(file);
        using (var g = doc.Pages[2].CreateGraphics()) g.DrawLine(PdfPen.Black(), 0, 0, doc.Pages[2].Width, doc.Pages[2].Height);
        using (var g = doc.Pages[1].CreateGraphics()) g.DrawLine(PdfPen.Black(), 0, 0, 50, 60);
        Assert.Equal(SheetBeyond("[0 0 2147483648 2147483648]", string.Format(CutToReach, "[0 0 1073741823 1073741823]"), page: 3, number: 6), Assert.Single(doc.Warnings).Message);
        var saved = PdfDocument.Open(TestOutput.Record(doc.ToArray()), Strict);
        Assert.Equal(new[] { new PageSize(2147483648, 2147483648), new PageSize(50, 60), new PageSize(1073741823, 1073741823) }, saved.Pages.Select(page => page.Size).ToArray());
    }

    [Fact]
    public static void APageSizeWithANumberBeyondEveryLimitIsCutToWhatCanBeDrawnOn()
    {
        // The number keeps its value as far as a PDF holds one, which is said when the file is opened, and the
        // sheet is then larger than can be drawn on.
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, Pages, "<</Type /Page /Parent 2 0 R /MediaBox [0 0 1e300 300] /Contents 4 0 R>>", Content);
        int at = At(file, "1e300");
        var doc = Repaired(file, _ => { }, W(PdfWarningKind.ObjectRepaired, NotANumberOfAPdf("1e300", at, NoExponent, StandsForMore), obj: 3, offset: at));
        byte[] saved = TestOutput.Record(DrawnAcross(doc));
        Equal(SheetBeyond("[0 0 340282346638529000000000000000000000000 300]", string.Format(CutToReach, "[0 0 1073741823 300]")), doc.Warnings[1].Message);
        Equal(new PageSize(1073741823, 300), PdfDocument.Open(saved, Strict).Pages[0].Size);
    }

    [Fact]
    public static void APageOfAFileThatCannotBeDrawnOnIsSeenToInTheDocumentItWasCopiedInto()
    {
        var source = PdfDocument.Open(PageOfSize("/MediaBox [0 0 4000000000 4000000000]"));
        var target = PdfDocument.Merge(source);
        byte[] saved = TestOutput.Record(DrawnAcross(target));
        Equal(0, source.Warnings.Count, "Warnings of the source:");
        Equal(PdfWarningKind.PageSizeAssumed, Assert.Single(target.Warnings).Kind);
        Assert.StartsWith("Page 1 (", target.Warnings[0].Message);
        Equal(new PageSize(1073741823, 1073741823), PdfDocument.Open(saved, Strict).Pages[0].Size);
    }

    [Fact]
    public static void ACopyOfAPageOfAFileInStrictModeIsRefusedWhereItIsDrawnOn()
    {
        // The file was opened to have nothing repaired without a word: that holds for its pages in another document.
        var target = PdfDocument.Merge(PdfDocument.Open(PageOfSize("/MediaBox [0 0 4000000000 4000000000]"), Strict));
        for (int time = 0; time < 2; time++)
            Assert.Equal(SheetBeyond("[0 0 4000000000 4000000000]", string.Format(CutToReach, "[0 0 1073741823 1073741823]")).Replace("(object 3)", "(which has no object number)") + StrictAdvice,
                Assert.Throws<PdfFormatException>(() => target.Pages[0].CreateGraphics()).Message);
        // And for a copy of the copy.
        var second = PdfDocument.Merge(target);
        Assert.Throws<PdfFormatException>(() => second.Pages[0].CreateGraphics());
        Equal(new PageSize(4000000000, 4000000000), PdfDocument.Open(second.ToArray(), Strict).Pages[0].Size);
        Equal(0, target.Warnings.Count + second.Warnings.Count);
    }

    [Fact]
    public static void ACopyOfAPageWhoseSizeAProgramSetIsItsOwnAsBefore()
    {
        var source = new PdfDocument();
        source.AddPage().Dictionary["MediaBox"] = new PdfArray(0, 0, 3000000000, 100);
        var target = PdfDocument.Merge(source);
        Assert.Throws<ArgumentOutOfRangeException>(() => DrawnAcross(target));
        Equal(0, target.Warnings.Count);
        Equal(new PageSize(3000000000, 100), target.Pages[0].Size);
    }

    [Fact]
    public static void ASizeThatAProgramSetsItselfIsItsOwn()
    {
        // What a file says is seen to. What the caller sets is the caller's argument, and refused as one.
        var doc = PdfDocument.Open(PageOfSize("/MediaBox [0 0 200 300]"));
        Assert.Throws<ArgumentOutOfRangeException>(() => doc.Pages[0].Size = new PageSize(3000000000, 100));
        Equal(new PageSize(200, 300), doc.Pages[0].Size);
        // A box that the program writes itself is not corrected as that of a file is once a size was set.
        doc.Pages[0].Size = new PageSize(100, 100);
        doc.Pages[0].Dictionary["MediaBox"] = new PdfArray(0, 0, 3000000000, 100);
        Assert.Throws<ArgumentOutOfRangeException>(() => DrawnAcross(doc));
        Equal(0, doc.Warnings.Count);
        Equal(new PageSize(3000000000, 100), doc.Pages[0].Size);
    }

    [Theory]
    [InlineData("case-2029-15302-enc-rc4.pdf", "owner")]
    [InlineData("f01033.pdf", "")]
    public static void TheFilesThatWereFoundCanBeDrawnOn(string name, string password)
    {
        // As the fuzzer wrote them: tests/assets/damaged. Both threw ArgumentOutOfRangeException from CreateGraphics.
        byte[] file = File.ReadAllBytes(Asset(Path.Combine("damaged", name)));
        var doc = PdfDocument.Open(file, password);
        True(!doc.Warnings.Any(w => w.Kind == PdfWarningKind.PageSizeAssumed), "Warnings when it is opened: " + string.Join(" | ", doc.Warnings));
        if (doc.Security.WasEncrypted) doc.Security.RemoveEncryption();
        var saved = PdfDocument.Open(DrawnAcross(doc), Strict);
        True(doc.Warnings.Any(w => w.Kind == PdfWarningKind.PageSizeAssumed), "Warnings: " + string.Join(" | ", doc.Warnings));
        Equal(doc.Pages.Count, saved.Pages.Count);
        foreach (var page in saved.Pages) Assert.Contains("(Seen) Tj", Encoding.Latin1.GetString(((PdfStream)page.Dictionary.GetArray("Contents")!.Items[^1].Resolve()).Decode()));

        // Both have other damage as well, which strict mode refuses when they are opened.
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, new PdfOpenOptions { Password = password, Strict = true }));
    }

    // ---- other places where a number of a file becomes a place or a size ---------------------------------

    [Fact]
    public static void ABookmarkThatLeadsToAPlaceFarOffThePageIsReadAndSaved()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /Outlines 5 0 R>>", Pages, Page, Content,
            "<</Type /Outlines /First 6 0 R /Last 6 0 R /Count 1>>",
            "<</Title (Far) /Parent 5 0 R /Dest [3 0 R /XYZ -9000000000000000000 9000000000000000000 0]>>");
        var doc = PdfDocument.Open(file, Strict);
        var item = Assert.Single(doc.Outline.Items);
        Equal(300 - 9000000000000000000.0, item.Top);
        // Moved, it is written anew.
        item.Top = 20;
        doc.Outline.Add("Near", doc.Pages[0], 10);
        var saved = PdfDocument.Open(TestOutput.Record(DrawnAcross(doc)), Strict);
        Assert.Equal(new[] { 20.0, 10.0 }, saved.Outline.Items.Select(bookmark => bookmark.Top).ToArray());
        Equal(0, doc.Warnings.Count);
    }

    [Theory]
    [InlineData("[0 0 4000000000 20]")]
    [InlineData("[-9000000000000000000 0 9000000000000000000 20]")]
    [InlineData("[100 100 100 100]")]
    public static void AFieldWhoseWidgetIsFarOffOrVeryLargeIsFilledOrLeftToTheViewer(string rect)
    {
        // The appearance of a field is drawn into its rectangle. One that cannot be drawn is left to the viewer,
        // and flattening such a form is refused with the documented exception.
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R] /DA (/Helv 4000000000 Tf 0 g) /DR <</Font <</Helv 6 0 R>>>>>>>>", Pages,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Annots [5 0 R]>>", Content,
            $"<</Type /Annot /Subtype /Widget /FT /Tx /T (name) /Rect {rect} /P 3 0 R>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>");
        foreach (bool flatten in new[] { false, true })
        {
            var doc = PdfDocument.Open(file);
            var field = Assert.Single(doc.Form!.Fields);
            Exception? thrown = Record.Exception(() =>
            {
                field.SetValue("Filled");
                if (flatten) doc.Form.Flatten();
                DrawnAcross(doc);
            });
            True(thrown is null or PdfNotSupportedException, "only the documented exception: " + thrown);
        }
    }
}

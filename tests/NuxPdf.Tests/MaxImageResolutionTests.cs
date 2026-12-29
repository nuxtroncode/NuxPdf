using System.IO.Compression;
using NuxPdf;
using NuxPdf.Imaging;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestJpeg;
using static TestSupport;

/// <summary><see cref="PdfDocument.MaxImageResolution"/> and <see cref="Document.MaxImageResolution"/>: pictures made smaller when a document is saved (NUXPDF-246).</summary>
public static class MaxImageResolutionTests
{
    // ---- pictures -------------------------------------------------------------------------

    private const int Wide = 720, High = 540;   // 10 by 7.5 inches at 72 to the inch

    /// <summary>A picture that is different in each corner, so that one that is turned the wrong way is noticed, with some noise as a camera has.</summary>
    private static double Photo(int component, double x, double y)
    {
        double value = component switch { 0 => 60 + x / 8 + y / 10, 1 => 90 + y / 6, _ => 170 - x / 9 };
        if (component == 0 && x < 200 && y < 120) value = 230;
        return value + Noise(component, (int)x, (int)y);
    }

    /// <summary>From -16 to 15, the same each time and without a pattern that could be packed.</summary>
    internal static int Noise(int component, int x, int y)
    {
        uint mixed = unchecked((uint)(x * 374_761_393 + y * 668_265_263 + component * 362_437));
        mixed = (mixed ^ mixed >> 13) * 1_274_126_177;
        return (int)((mixed ^ mixed >> 16) & 31) - 16;
    }

    private static TestJpeg Camera(Way way = Way.OneScan) => new() { Width = Wide, Height = High, Of = Photo, Step = 1, How = way };

    private static readonly Lazy<byte[]> TheFile = new(() => Camera().ToFile());
    private static byte[] Turned(int orientation) => [.. TheFile.Value[..2], .. TestJpeg.Turned(orientation), .. TheFile.Value[2..]];
    private static PdfImage APhoto() => PdfImage.FromBytes(TheFile.Value);

    private static byte[] Png(int colorType, int bitDepth, bool interlaced = false)
    {
        int channels = colorType switch { 0 or 3 => 1, 2 => 3, 4 => 2, _ => 4 };
        var samples = new int[Wide * High * channels];
        for (int i = 0; i < samples.Length; i++)
        {
            double value = Photo(i % channels, i / channels % Wide, i / channels / Wide);
            samples[i] = colorType == 3 ? (int)value : bitDepth == 16 ? (int)value * 257 : bitDepth == 8 ? (int)value : Noise(0, i, 0) & (1 << bitDepth) - 1;
        }
        return HostileFiles.Png(new HostileFiles.Picture(Wide, High, colorType, bitDepth, interlaced, samples, colorType == 3 ? Enumerable.Range(0, 768).Select(i => (byte)(i / 3)).ToArray() : null), new Random(1));
    }

    // ---- what is in the file --------------------------------------------------------------

    private static List<PdfStream> PicturesOf(byte[] pdf, bool sound = true)
    {
        var found = new List<PdfStream>();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var waiting = new Stack<PdfObject>();
        waiting.Push(PdfDocument.Open(sound ? TestOutput.Record(pdf) : pdf, new PdfOpenOptions { Strict = true }).Trailer);
        while (waiting.TryPop(out var next))
        {
            if (!seen.Add(next)) continue;
            if (next is PdfRef reference) waiting.Push(reference.Value);
            else if (next is PdfArray array) foreach (var item in array.Items) waiting.Push(item);
            else if ((next as PdfStream)?.Dictionary is { } its) { if (its.GetName("Subtype") == "Image") found.Add((PdfStream)next); waiting.Push(its); }
            else if (next is PdfDictionary dictionary) foreach (var value in dictionary.Entries.Values) waiting.Push(value);
        }
        return found;
    }

    private static (int, int) SizeOf(PdfStream picture) => ((int)picture.Dictionary.GetNumber("Width")!, (int)picture.Dictionary.GetNumber("Height")!);
    private static (int, int) OnlySize(PdfDocument pdf) => SizeOf(PicturesOf(pdf.ToArray()).Single());

    private static PdfDocument Drawn(PdfImage image, double width, double? most, Action<PdfGraphics>? before = null)
    {
        var pdf = new PdfDocument { MaxImageResolution = most, Reproducible = true };
        var g = pdf.AddPage(new PageSize(800, 800)).Graphics;
        before?.Invoke(g);
        g.DrawImage(image, 20, 20, width);
        return pdf;
    }

    // ---- which pictures -------------------------------------------------------------------

    [Fact]
    public static void WithoutTheSettingEveryPictureStaysAsItWasGiven()
    {
        Equal(null, new PdfDocument().MaxImageResolution);
        Equal(null, new Document().MaxImageResolution);
        var stored = PicturesOf(Drawn(APhoto(), 100, null).ToArray()).Single();
        True(stored.RawData.Span.SequenceEqual(TheFile.Value), "the file, byte for byte");
    }

    [Theory]
    [InlineData(Way.OneScan)]
    [InlineData(Way.RestartMarkers)]
    [InlineData(Way.ScanForEachComponent)]
    [InlineData(Way.Progressive)]
    public static void APhotoIsMadeAsFineAsAskedFor(Way way)
    {
        var image = PdfImage.FromBytes(Camera(way).ToFile());
        var pdf = Drawn(image, 180, 100);   // 2.5 inches
        var stored = PicturesOf(pdf.ToArray()).Single();
        Equal((250, 188), SizeOf(stored));
        Equal("DCTDecode", stored.Dictionary.GetName("Filter"));
        Equal((byte)0xC0, stored.RawData.Span[stored.RawData.Span.IndexOf([(byte)0xFF, (byte)0xDB, (byte)0, (byte)67, (byte)1]) + 70], "baseline");
        True(stored.RawData.Length < TheFile.Value.Length / 5, $"{stored.RawData.Length} bytes");
        Equal(0, pdf.Warnings.Count, "warnings");
        Equal((Wide, High), (image.PixelWidth, image.PixelHeight), "the image itself");
    }

    [Fact]
    public static void WhatHasLittleToGainStaysAsItIs()
    {
        (int, int) all = (Wide, High);
        // 720 pixels in 7.2 inches are 100 to the inch.
        Equal(all, OnlySize(Drawn(APhoto(), 518.4, 100)), "as fine as asked for");
        Equal(all, OnlySize(Drawn(APhoto(), 518.4, 81)), "1.23 times as fine");
        Equal((569, 427), OnlySize(Drawn(APhoto(), 518.4, 79)), "1.27 times as fine");
        var few = PdfImage.FromBytes(new TestJpeg { Width = 400, Height = 300, Of = (_, x, _) => x / 2, Step = 1 }.ToFile());
        Equal((400, 300), OnlySize(Drawn(few, 50, 72)), "a small file");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void WhatWouldNotGetSmallerStaysAsItIs(bool jpeg)
    {
        // Black and white at random takes few bytes, for each square of a JPEG block or for each pixel. Averaged, it has greys in between that take more.
        const int wide = 3200, high = 2400;
        int square = jpeg ? 8 : 1;
        double Squares(int component, double x, double y) => Noise(component, (int)x / square, (int)y / square) < 0 ? 40 : 215;
        byte[] rows = new byte[(wide + 1) * high];
        for (int y = 0; y < high; y++) for (int x = 0; x < wide; x++) rows[y * (wide + 1) + 1 + x] = (byte)Squares(0, x, y);
        byte[] file = jpeg ? new TestJpeg { Width = wide, Height = high, Of = Squares, Step = 8 }.ToFile()
            : HostileFiles.Png(wide, high, colorType: 0, bitDepth: 8, interlaced: false, HostileFiles.Zlib(rows));
        var image = PdfImage.FromBytes(file);
        var (off, on) = (Drawn(image, 720, null), Drawn(image, 720, 240));   // 1.33 times as fine as asked for
        True(PicturesOf(off.ToArray()).Single().RawData.Length >= 100_000, "sanity: it is not left alone because it is small");
        True(image.SizeFor(720, 540, 240) is (2400, 1800), "sanity: nor because it is hardly too fine");
        True(off.ToArray().AsSpan().SequenceEqual(on.ToArray()), "the same file");
        Equal(0, on.Warnings.Count, "warnings");
    }

    [Fact]
    public static void KindsThatAreLeftAlone()
    {
        var cmyk = new TestJpeg { Width = Wide, Height = High, Of = Photo, Step = 1, Sampling = [(1, 1), (1, 1), (1, 1), (1, 1)] };
        byte[] inks = cmyk.ToFile();
        cmyk.Segments = [Adobe(2)];
        foreach (var (what, file) in new[]
        {
            ("CMYK", inks), ("CMYK of Adobe", cmyk.ToFile()), ("PNG with transparency", Png(6, 8)), ("grey PNG with transparency", Png(4, 8)),
            ("PNG with a palette", Png(3, 8)), ("interlaced PNG with a palette", Png(3, 8, interlaced: true)), ("PNG with 16 bits", Png(2, 16)), ("grey PNG with 16 bits", Png(0, 16)), ("grey PNG with 4 bits", Png(0, 4)),
        })
        {
            var image = PdfImage.FromBytes(file);
            var (off, on) = (Drawn(image, 100, null), Drawn(image, 100, 72));
            True(PicturesOf(off.ToArray())[0].RawData.Length >= 100_000, $"sanity: {what} is not left alone because it is small");
            True(off.ToArray().AsSpan().SequenceEqual(on.ToArray()), what + ": the same file");
            Equal(0, on.Warnings.Count, what);
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public static void APngPictureIsMadeSmallerWithoutLoss(int colorType, bool interlaced)
    {
        byte[] file = Png(colorType, 8, interlaced);
        // Half as many each way: every new pixel is the average of four.
        var stored = PicturesOf(Drawn(PdfImage.FromBytes(file), 360, 72).ToArray()).Single();
        Equal((360, 270), SizeOf(stored));
        Equal("FlateDecode", stored.Dictionary.GetName("Filter"));
        byte[] samples = stored.Decode();
        int channels = colorType == 0 ? 1 : 3;
        Equal(360 * 270 * channels, samples.Length);
        for (int i = 0; i < samples.Length; i++)
        {
            int x = i / channels % 360 * 2, y = i / channels / 360 * 2, c = i % channels;
            int sum = (int)Photo(c, x, y) + (int)Photo(c, x + 1, y) + (int)Photo(c, x, y + 1) + (int)Photo(c, x + 1, y + 1);
            Equal((sum + 2) / 4, samples[i], $"sample {i}");
        }
    }

    [Fact]
    public static void AColourProfileStays()
    {
        byte[] profile = Profile(SrgbProfile.Make());
        var picture = Camera();
        picture.Segments = [Jfif, profile];
        var stored = PicturesOf(Drawn(PdfImage.FromBytes(picture.ToFile()), 180, 100).ToArray()).Single();
        Equal((250, 188), SizeOf(stored));
        True(stored.RawData.Span.IndexOf(profile) > 0, "the profile is in the smaller picture");
    }

    // ---- as another program shows it ------------------------------------------------------

    /// <summary>How far two pages are from each other in the mean, 0 to 255, as PDFBox paints them.</summary>
    private static void LookAlike(IReadOnlyList<(string What, PdfDocument Off, PdfDocument On)> pairs, double most)
    {
        var all = new PdfDocument();
        foreach (var (what, off, on) in pairs)
        {
            True(PicturesOf(on.ToArray()).Sum(p => p.RawData.Length) < PicturesOf(off.ToArray()).Sum(p => p.RawData.Length) / 2, $"sanity: {what} was made smaller");
            all.ImportPages(PdfDocument.Open(off.ToArray()));
            all.ImportPages(PdfDocument.Open(on.ToArray()));
        }
        var pages = IndependentReader.RenderEveryPage(all.ToArray());
        for (int i = 0; i < pairs.Count; i++)
        {
            byte[] a = pages[2 * i].Rgb, b = pages[2 * i + 1].Rgb;
            // Averages of 4 by 4 pixels, as the noise of the original is not in the smaller one.
            int width = pages[2 * i].Width, height = pages[2 * i].Height, cells = 0;
            double sum = 0;
            for (int y = 0; y + 4 <= height; y += 4)
                for (int x = 0; x + 4 <= width; x += 4)
                    for (int c = 0; c < 3; c++)
                    {
                        int difference = 0;
                        for (int n = 0; n < 16; n++) { int at = ((y + n / 4) * width + x + n % 4) * 3 + c; difference += a[at] - b[at]; }
                        sum += Math.Abs(difference / 16.0);
                        cells++;
                    }
            True(b.Distinct().Count() > 50, $"sanity: {pairs[i].What} shows something");
            True(sum / cells <= most, $"{pairs[i].What}: {sum / cells:F2} apart in the mean");
        }
    }

    [Fact]
    public static void APhotoIsShownUprightInAllEightDirections()
    {
        var pairs = new List<(string, PdfDocument, PdfDocument)>();
        for (int orientation = 1; orientation <= 8; orientation++)
        {
            var image = PdfImage.FromBytes(Turned(orientation));
            var on = Drawn(image, 180, 100);
            // As it is stored: a picture on its side is 180 points high there.
            Equal(orientation >= 5 ? (333, 250) : (250, 188), OnlySize(on), $"direction {orientation}");
            pairs.Add(($"direction {orientation}", Drawn(image, 180, null), on));
        }
        LookAlike(pairs, 1.0);
    }

    [Fact]
    public static void ColoursStayHoweverTheyAreStored()
    {
        var pairs = new List<(string, PdfDocument, PdfDocument)>();
        void Add(string what, TestJpeg picture) => AddFile(what, picture.ToFile(), 100);
        void AddFile(string what, byte[] file, double most)
        {
            var image = PdfImage.FromBytes(file);
            pairs.Add((what, Drawn(image, 300, null), Drawn(image, 300, most)));
        }
        (int, int)[] full = [(1, 1), (1, 1), (1, 1)];
        Add("as cameras store them", Camera());
        Add("with a finer red and blue", new TestJpeg { Width = Wide, Height = High, Of = Photo, Step = 1, Sampling = full });
        Add("as red, green and blue, which Adobe's segment says", new TestJpeg { Width = Wide, Height = High, Of = Photo, Step = 1, Sampling = full, Segments = [Adobe(0)] });
        Add("as red, green and blue, which the names say", new TestJpeg { Width = Wide, Height = High, Of = Photo, Step = 1, Sampling = full, Ids = "RGB"u8.ToArray(), Segments = [] });
        Add("grey", new TestJpeg { Width = Wide, Height = High, Of = Photo, Step = 1, Sampling = [(1, 1)] });
        Add("in several scans", Camera(Way.Progressive));
        AddFile("a grey PNG picture", Png(0, 8), 72);
        AddFile("a PNG picture", Png(2, 8), 72);
        LookAlike(pairs, 1.0);
    }

    [Fact]
    public static void RedGreenAndBlueAreAllDividedByTheSmallNumbers()
    {
        // The table of a component is the last of its three bytes in the frame header.
        static byte[] Tables(TestJpeg picture)
        {
            var data = PicturesOf(Drawn(PdfImage.FromBytes(picture.ToFile()), 180, 100).ToArray()).Single().RawData.Span;
            int frame = data.IndexOf([(byte)0xFF, (byte)0xC0]);
            return [data[frame + 12], data[frame + 15], data[frame + 18]];
        }
        (int, int)[] full = [(1, 1), (1, 1), (1, 1)];
        Equal("0 1 1", string.Join(" ", Tables(Camera())));
        Equal("0 0 0", string.Join(" ", Tables(new TestJpeg { Width = Wide, Height = High, Of = Photo, Step = 1, Sampling = full, Segments = [Adobe(0)] })));
        Equal("0 0 0", string.Join(" ", Tables(new TestJpeg { Width = Wide, Height = High, Of = Photo, Step = 1, Sampling = full, Ids = "RGB"u8.ToArray(), Segments = [] })));
        Equal("0 1 1", string.Join(" ", Tables(new TestJpeg { Width = Wide, Height = High, Of = Photo, Step = 1, Sampling = full, Ids = "RGB"u8.ToArray(), Segments = [Adobe(1)] })));
    }

    // ---- how large it is shown ------------------------------------------------------------

    [Fact]
    public static void TheLargestPlaceCounts()
    {
        var image = APhoto();
        var pdf = Drawn(image, 90, 100);
        pdf.AddPage().Graphics.DrawImage(image, 0, 0, 180);
        pdf.AddPage().Graphics.DrawImage(image, 0, 0, 30);
        Equal((250, 188), OnlySize(pdf), "once in the file, for the largest");

        // Stretched: fine enough for the side that needs more.
        var stretched = new PdfDocument { MaxImageResolution = 100 };
        stretched.AddPage().Graphics.DrawImage(image, 0, 0, 90, 216);
        Equal((400, 300), OnlySize(stretched), "3 inches high");
    }

    [Fact]
    public static void TurningAndScalingTheDrawingCounts()
    {
        Equal((250, 188), OnlySize(Drawn(APhoto(), 180, 100, g => g.Rotate(30, 100, 100))), "turned");
        Equal((250, 188), OnlySize(Drawn(APhoto(), 90, 100, g => g.Transform(2, 0, 0, 2, 0, 0))), "twice as large");
        Equal((250, 188), OnlySize(Drawn(APhoto(), 90, 100, g => g.Transform(0, 2, -2, 0, 800, 0))), "on its side and twice as large");
        Equal((250, 188), OnlySize(Drawn(APhoto(), 180, 100, g => { g.Save(); g.Transform(3, 0, 0, 3, 0, 0); g.Restore(); })), "as large as before again");
    }

    [Fact]
    public static void AUnitOfThePageCounts()
    {
        var pdf = Drawn(APhoto(), 90, 100);
        pdf.Pages[0].Dictionary["UserUnit"] = new PdfNumber(2);
        Equal((250, 188), OnlySize(pdf));
    }

    [Theory]
    [InlineData(180, 9)]
    [InlineData(9, 135)]
    public static void EachSideCountsWithTheScaleAndTheUnit(double width, double height)
    {
        // One side is so short that the other alone says how fine the picture has to be: 5 inches wide, or 3.75 high.
        foreach (string what in new[] { "scaled", "with a unit" })
        {
            var pdf = new PdfDocument { MaxImageResolution = 100 };
            var page = pdf.AddPage();
            if (what == "scaled") page.Graphics.Scale(2, 2);
            else page.Dictionary["UserUnit"] = new PdfNumber(2);
            page.Graphics.DrawImage(APhoto(), 0, 0, width, height);
            Equal((500, 375), OnlySize(pdf), what);
        }
    }

    [Fact]
    public static void APageThatIsDrawnOrImportedBringsTheSizesOfItsPictures()
    {
        var source = Drawn(APhoto(), 180, null);   // on a page of 800 points
        var on = new PdfDocument { MaxImageResolution = 100 };
        on.AddPage(new PageSize(1600, 1600)).Graphics.DrawPage(source.Pages[0], 0, 0, 400);
        Equal((125, 94), OnlySize(on), "a page at half its size");
        var again = new PdfDocument { MaxImageResolution = 100 };
        again.AddPage(new PageSize(1600, 1600)).Graphics.DrawPage(on.Pages[0], 0, 0, 1600);
        Equal((125, 94), OnlySize(again), "a page on a page");

        var imported = new PdfDocument { MaxImageResolution = 100 };
        imported.ImportPages(source);
        Equal((250, 188), OnlySize(imported), "imported");
        var twice = new PdfDocument { MaxImageResolution = 100 };
        twice.ImportPages(imported);
        Equal((250, 188), OnlySize(twice), "imported again");
    }

    [Fact]
    public static void MergedDocumentsKeepTheSettingWhereAllHaveIt()
    {
        var image = APhoto();
        var merged = PdfDocument.Merge(Drawn(image, 90, 100), Drawn(image, 180, 100));
        Equal(100.0, merged.MaxImageResolution);
        Equal((250, 188), OnlySize(merged), "one picture for both");
        Equal(null, PdfDocument.Merge(Drawn(image, 90, 100), Drawn(image, 180, 200)).MaxImageResolution);
        Equal(null, PdfDocument.Merge(Drawn(image, 90, 100), Drawn(image, 180, null)).MaxImageResolution);
        Equal(null, PdfDocument.Merge().MaxImageResolution);
    }

    [Fact]
    public static void PicturesOfAnOpenedFileStayAndNewOnesAreMadeSmaller()
    {
        var pdf = PdfDocument.Open(Drawn(APhoto(), 180, null).ToArray());
        pdf.MaxImageResolution = 100;
        Equal((Wide, High), OnlySize(pdf), "opened");
        pdf.AddPage().Graphics.DrawImage(APhoto(), 0, 0, 180);
        Equal("(250, 188) (720, 540)", string.Join(" ", PicturesOf(pdf.ToArray()).Select(SizeOf).Order()));
    }

    [Fact]
    public static void APictureTheProgramChangedIsWrittenAsItIsNow()
    {
        var pdf = Drawn(APhoto(), 180, 100);
        var picture = (PdfStream)pdf.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
        picture.Dictionary["Interpolate"] = PdfBool.True;
        Equal((Wide, High), OnlySize(pdf));
    }

    // ---- saving ---------------------------------------------------------------------------

    [Fact]
    public static void SavingAgainGivesTheSameAndAnotherValueCounts()
    {
        var pdf = Drawn(APhoto(), 180, 100);
        byte[] first = pdf.ToArray();
        long before = GC.GetAllocatedBytesForCurrentThread();
        var made = pdf.MakeImagesSmaller().Made.Values.Single();
        True(GC.GetAllocatedBytesForCurrentThread() - before < 10_000, "the picture is not made a second time");
        True(ReferenceEquals(made, pdf.MakeImagesSmaller().Made.Values.Single()), "it is the same");
        True(first.AsSpan().SequenceEqual(pdf.ToArray()), "the same file again");
        True(first.AsSpan().SequenceEqual(Drawn(APhoto(), 180, 100).ToArray()), "and from another document");
        pdf.MaxImageResolution = 50;
        Equal((125, 94), OnlySize(pdf), "another value");
        pdf.MaxImageResolution = null;
        Equal((Wide, High), OnlySize(pdf), "none");
    }

    [Fact]
    public static void ManyThreadsCanUseOnePicture()
    {
        var image = APhoto();
        byte[] expected = Drawn(APhoto(), 180, 100).ToArray();
        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => True(expected.AsSpan().SequenceEqual(Drawn(image, 180, 100).ToArray()), $"document {i}"));
    }

    [Theory]
    [InlineData(35.0)]
    [InlineData(0.0)]
    [InlineData(-200.0)]
    [InlineData(100_001.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public static void AResolutionThatCannotBeMeantIsRefused(double value)
    {
        foreach (var set in new Action[] { () => _ = new PdfDocument { MaxImageResolution = value }, () => _ = new Document { MaxImageResolution = value } })
        {
            var e = Assert.Throws<ArgumentOutOfRangeException>("value", set);
            Assert.StartsWith("The most dots per inch of a picture is ", e.Message);
            Assert.Contains("it has to be from 36 to 100,000: 150 to 200 is usual for a screen and an office printer", e.Message);
        }
        Equal(36.0, new Document { MaxImageResolution = 36 }.MaxImageResolution);
    }

    [Fact]
    public static void PdfAAndPdfUAAreWhatTheyWere()
    {
        var doc = new Document { Title = "Site visit", Language = "en-GB", PdfA = PdfALevel.A2u, PdfUA = PdfUALevel.UA1, MaxImageResolution = 100 };
        doc.AddSection().AddImage(APhoto(), 180, "The north wall");
        Equal((250, 188), SizeOf(PicturesOf(doc.ToArray()).Single()));
        Equal(0, doc.Warnings.Count, "warnings");
    }

    [Fact]
    public static void AnRtfFileGetsThePictureAsItWasGiven()
    {
        string Rtf(double? most)
        {
            var doc = new Document { MaxImageResolution = most };
            doc.AddSection().AddImage(APhoto(), 180);
            return doc.ToRtf();
        }
        Equal(Rtf(null), Rtf(100));
    }

    // ---- damaged photos -------------------------------------------------------------------

    private const string CutShort = "Page 2: A JPEG picture of 720 by 540 pixels was not made smaller, because it is cut short. It is in the file as it was given, and a viewer may show only a part of it. " +
        "Look at the picture, and save it anew with another program if it is not whole.";

    private static byte[] Half() => TheFile.Value[..(TheFile.Value.Length / 2)];

    [Fact]
    public static void ADamagedPhotoStaysAsItIsAndTheDocumentSaysSo()
    {
        var pdf = new PdfDocument { MaxImageResolution = 100 };
        pdf.AddPage();
        for (int i = 0; i < 2; i++) pdf.AddPage().Graphics.DrawImage(PdfImage.FromBytes(Half()), 0, 0, 180);
        Equal(0, pdf.Warnings.Count, "before it is saved");
        var stored = PicturesOf(pdf.ToArray(), sound: false);   // a damaged picture: not for the checker of what the tests save
        True(stored.Count == 2 && stored.All(p => SizeOf(p) == (Wide, High) && p.RawData.Span.StartsWith(Half().AsSpan(0, 100_000))), "as it was given");
        _ = pdf.ToArray();
        Equal(2, pdf.Warnings.Count, "warnings, also after a second save");
        Equal((PdfWarningKind.ImageIncomplete, CutShort), (pdf.Warnings[0].Kind, pdf.Warnings[0].Message));
        Assert.StartsWith("Page 3: ", pdf.Warnings[1].Message);
        True(!pdf.Warnings[0].IsRepair, "it is no repair of a file");
    }

    public enum How { File, Stream, Bytes, FileAsync, StreamAsync }

    [Theory]
    [InlineData(How.File)]
    [InlineData(How.Stream)]
    [InlineData(How.Bytes)]
    [InlineData(How.FileAsync)]
    [InlineData(How.StreamAsync)]
    public static async Task WhoeverSavesALaidOutDocumentIsToldOfADamagedPhoto(How how)
    {
        var doc = new Document { MaxImageResolution = 100 };
        var section = doc.AddSection();
        section.AddParagraph("\u4E2D");   // a warning on page 1
        section.AddPageBreak();
        var table = section.AddTable();
        var block = table.AddRow("").Cells[0].AddImage(PdfImage.FromBytes(Half()), 180);
        section.AddPageBreak();
        section.AddParagraph("\u4E2D\u6587");   // and one on page 3
        section.AddImage(block.Image, 100);
        string path = Path.Combine(Path.GetTempPath(), $"nuxpdf-{Guid.NewGuid():N}.pdf");
        try
        {
            switch (how)
            {
                case How.File: doc.Save(path); break;
                case How.Stream: doc.Save(new MemoryStream()); break;
                case How.Bytes: _ = doc.ToArray(); break;
                case How.FileAsync: await doc.SaveAsync(path, TestContext.Current.CancellationToken); break;
                default: await doc.SaveAsync(new MemoryStream(), TestContext.Current.CancellationToken); break;
            }
        }
        finally { File.Delete(path); }
        var warning = doc.Warnings.Single(w => w.Kind == LayoutWarningKind.ImageIncomplete);
        Equal(CutShort, warning.Message);
        Equal(2, warning.PageNumber);
        True(ReferenceEquals(block, warning.Source), "the first block that shows it");
        Equal("1 2 3", string.Join(" ", doc.Warnings.Select(w => w.PageNumber).Distinct()), "in the order of the pages:");

        // Of a document that is rendered, nothing is known before that is saved.
        var pdf = doc.Render();
        True(!doc.Warnings.Any(w => w.Kind == LayoutWarningKind.ImageIncomplete), "not after Render");
        _ = pdf.ToArray();
        Equal(CutShort, pdf.Warnings.Single(w => w.Kind == PdfWarningKind.ImageIncomplete).Message);
    }

    [Fact]
    public static void APhotoThatTakesTooMuchMemoryIsNotCalledDamaged()
    {
        byte[] file = Camera(Way.Progressive).ToFile();
        int frame = file.AsSpan().IndexOf([(byte)0xFF, (byte)0xC2]);
        (file[frame + 5], file[frame + 6], file[frame + 7], file[frame + 8]) = (0x27, 0x10, 0x27, 0x10);   // 10,000 by 10,000
        var pdf = Drawn(PdfImage.FromBytes(file), 180, 100);
        _ = pdf.ToArray();
        Equal("Page 1: A JPEG picture of 10,000 by 10,000 pixels was not made smaller, because it is stored in several scans, and reading it would take 300 MB of memory. It is in the file as it was given. " +
            "Save it as an ordinary (baseline) JPEG picture with another program, or smaller.", pdf.Warnings.Single().Message);
    }
}

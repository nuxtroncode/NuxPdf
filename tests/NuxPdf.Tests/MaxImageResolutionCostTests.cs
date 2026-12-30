using System.Diagnostics;
using NuxPdf;
using NuxPdf.Imaging;
using NuxPdf.Imaging.Shrinking;
using Xunit;
using static TestJpeg;
using static TestSupport;

/// <summary>
/// What it costs to make a large photo smaller when a document is saved (NUXPDF-246): the memory that the guide says, and the time. The memory is what the
/// saving thread asked for in all, which is more than it held at any moment. The times are bounds for a slow machine under load, about ten times what was measured.
/// </summary>
/// <remarks>Set NUXPDF_COST_REPORT to a file name to have each measurement written there.</remarks>
public static class MaxImageResolutionCostTests
{
    /// <summary>A photo of a phone of 48 megapixels, 8064 by 6048, or in a quick run of 12.</summary>
    private static readonly int Wide = LongRun.Quick ? 4032 : 8064, High = LongRun.Quick ? 3024 : 6048;

    private static double Photo(int component, double x, double y) =>
        120 + 60 * Math.Sin(x / 37 + component) * Math.Cos(y / 51) + MaxImageResolutionTests.Noise(component, (int)x, (int)y) / 3.0;

    private static byte[] File(Way way) => new TestJpeg { Width = Wide, Height = High, Of = Photo, Step = 5, How = way, Repeat = true }.ToFile();

    private static void Costs(string what, Func<PdfImage> image, long mostBytes, double mostSeconds, bool made = true)
    {
        // The code is made ready before it is timed.
        foreach (Way way in new[] { Way.OneScan, Way.Progressive }) _ = ImageShrinker.Jpeg(new TestJpeg { Width = 320, Height = 320, Of = Photo, How = way }.ToFile(), 100, 100, new JpegMemory());
        var pdf = new PdfDocument { MaxImageResolution = 200 };
        // 8 inches wide: a fifth of the pixels each way for 48 megapixels.
        pdf.AddPage().Graphics.DrawImage(image(), 0, 0, 576);
        // What is not the picture is looked for when it is first asked for, with this setting or without.
        _ = pdf.ToArray().Length;
        pdf.MaxImageResolution = 199;
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        var result = pdf.MakeImagesSmaller();
        double seconds = watch.Elapsed.TotalSeconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report)
            System.IO.File.AppendAllText(report, $"{what}, made smaller\t{seconds:F2} s\tallocated {allocated:N0}\t{string.Join(" ", result.NotRead.Select(n => n.Message))}\n");
        Equal(made, result.Made.Count == 1, $"{what}: made smaller");
        True(allocated <= mostBytes, $"{what}: {allocated:N0} bytes were asked for, and {mostBytes:N0} may be");
        InTime(seconds <= mostSeconds, $"{what}: took {seconds:F2} s and may take {mostSeconds}");
    }

    [Fact]
    public static void APhotoInOneScanIsNeverHeldWhole() => Costs("a photo in one scan", () => PdfImage.FromBytes(File(Way.OneScan)), 4_000_000, 8);

    [Fact]
    public static void APhotoInSeveralScansTakesThreeBytesForEachPixel() =>
        Costs("a photo in several scans", () => PdfImage.FromBytes(File(Way.Progressive)), 3L * Wide * High + 6_000_000, 15);

    [Fact]
    public static void TenPhotosInSeveralScansTakeNoMoreThanOne()
    {
        byte[] file = File(Way.Progressive);
        var pdf = new PdfDocument { MaxImageResolution = 200 };
        for (int i = 0; i < 10; i++) pdf.AddPage().Graphics.DrawImage(PdfImage.FromBytes(file), 0, 0, 576);
        // Without the setting, so that what is not the picture was looked for before.
        pdf.MaxImageResolution = null;
        _ = pdf.ToArray().Length;
        pdf.MaxImageResolution = 200;
        long before = GC.GetAllocatedBytesForCurrentThread();
        Equal(10, pdf.MakeImagesSmaller().Made.Count, "made smaller");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report) System.IO.File.AppendAllText(report, $"ten photos in several scans\tallocated {allocated:N0}\n");
        True(allocated <= 3L * Wide * High + 40_000_000, $"{allocated:N0} bytes were asked for: the coefficients of one photo, and ten new pictures");
    }

    [Fact]
    public static void APngPictureIsNeverHeldWhole()
    {
        // 44 million pixels in colour are as many as the default limits let through. In a quick run too: with one row repeated, a picture of
        // 11 million takes fewer than 100,000 bytes, and such a picture is left as it is.
        byte[] file = HostileFiles.PngOfOneRowRepeated(8064, 5443, 2, false, 256, new Random(246));
        True(file.Length > 100_000, $"the picture takes {file.Length:N0} bytes");
        var image = PdfImage.FromBytes(file);
        Costs("a PNG picture", () => image, 8_000_000, 20);
    }

    /// <summary>The slowest that was found for a file made for that: as many scans as are read, each of which looks at every coefficient, of a picture that is as large as may be held.</summary>
    [Fact]
    public static void AFileMadeToBeSlowIsGivenUp()
    {
        const int side = 7168;
        byte[] file = new TestJpeg { Width = side, Height = side, Of = (_, _, _) => 128, How = Way.Progressive, Repeat = true }.ToFile();
        // The first scan that refines a band: with nothing there, a few bytes stand for all blocks.
        var starts = Enumerable.Range(0, file.Length - 1).Where(i => file[i] == 0xFF && file[i + 1] == 0xDA).ToList();
        Equal(14, starts.Count, "scans");
        byte[] scan = file[starts[7]..starts[8]];
        byte[] slow = [.. file[..starts[8]], .. Enumerable.Repeat(scan, 200).SelectMany(s => s), .. file[starts[8]..]];
        Costs("200 scans", () => PdfImage.FromBytes(slow), 3L * side * side + 6_000_000, 20, made: false);
    }

    /// <summary>
    /// Rows that a thorough compressor is slow on, twice as large each way, so that averaging gives them back. A row is longer than what the compressor
    /// looks back over, and between two of them is one of zeros, so that none is written as its difference from the one above.
    /// </summary>
    [Fact]
    public static void RowsThatACompressorIsSlowOnAreGivenToTheQuickOne()
    {
        const int width = 66_000;
        int height = LongRun.Quick ? 240 : 1500;
        byte[] few = HostileFiles.RowOfFewPlaces(width / 2, 300, new Random(28)), row = new byte[width];
        for (int i = 0; i < width; i++) row[i] = few[i / 2];
        var image = PdfImage.FromBytes(HostileFiles.PngOfRows(width, height, 0, row, y => y / 2 % 2 == 0));
        var watch = Stopwatch.StartNew();
        _ = image.CreateSmaller(width / 2, height / 2, new JpegMemory());
        double seconds = watch.Elapsed.TotalSeconds;
        if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report) System.IO.File.AppendAllText(report, $"slow rows, made smaller\t{seconds:F2} s\n");
        InTime(seconds <= 10, $"took {seconds:F2} s");
        Equal(PngReader.ClosestLevel, ImageShrinker.LevelFor(4 << 20));
        Equal(PngReader.QuickLevel, ImageShrinker.LevelFor((4 << 20) + 1));
    }
}

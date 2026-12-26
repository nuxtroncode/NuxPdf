using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using NuxPdf;
using NuxPdf.Imaging;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// What the compressor is given for a PNG image, counted (NUXPDF-85). Every sample is compressed once at a quick
/// level, and a second time, more thoroughly, only when the first pass has shown that it compresses well. A
/// picture made of rows the thorough level is slow on cannot pass that test, so it is never given to that
/// level, and so a small file can no longer hold a processor for a minute.
/// </summary>
/// <remarks>
/// The bound is counted, not timed: which level the samples ended at and how many bytes went into a compressor,
/// which <see cref="PngReader.Compression"/> reports as they were given. Two tests also time the ticket's
/// picture and the slowest picture found so far, at the default limits (an eighth of them in a quick run), with a bound
/// that holds on a busy machine; and one holds the slow picture against noise of the same size. What a level
/// costs is the runtime's, and is measured in the pull request, not here.
/// </remarks>
public static class ImageWorkTests
{
    /// <summary>The bytes of a picture as a PDF holds them: its compressed data, and its samples decoded by the runtime's own inflater.</summary>
    private static (byte[] Data, byte[]? Mask) Stored(PngReader.Picture picture) => (picture.Pixels.ToArray(), picture.Alpha?.ToArray());

    internal static byte[] Inflated(byte[] data)
    {
        using var z = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        using var all = new MemoryStream();
        z.CopyTo(all);
        return all.ToArray();
    }

    private static readonly PdfImageOptions Large = new() { MaxPixels = 1_000_000_000, MaxDecodedSize = 2_000_000_000 };

    /// <summary>A PNG file of these 8-bit samples, every row with a filter chosen at random.</summary>
    /// <param name="interlaced">An interlaced picture is still decoded and compressed again, whatever its kind (NUXPDF-68).</param>
    private static byte[] PngOf(int width, int height, int colorType, byte[] samples, int seed = 1, bool interlaced = false)
    {
        var picture = new HostileFiles.Picture(width, height, colorType, 8, interlaced, samples.Select(b => (int)b).ToArray());
        return HostileFiles.Png(picture, new Random(seed));
    }

    private static byte[] Noise(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    /// <summary>Bytes that take four values: they compress to between a sixteenth and three eighths.</summary>
    private static byte[] FourValues(int length, int seed)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, length).Select(_ => (byte)(random.Next(4) * 85)).ToArray();
    }

    /// <summary>A white page with flat rectangles of a few colours: it compresses to far less than a sixteenth.</summary>
    private static byte[] Flat(int width, int height, int channels, int seed)
    {
        var random = new Random(seed);
        var samples = Enumerable.Repeat((byte)255, width * height * channels).ToArray();
        for (int r = 0; r < 12; r++)
        {
            int x0 = random.Next(width), y0 = random.Next(height), w = random.Next(1, width / 3 + 2), h = random.Next(1, height / 3 + 2);
            byte[] colour = Noise(channels, seed * 100 + r);
            for (int y = y0; y < Math.Min(height, y0 + h); y++)
                for (int x = x0; x < Math.Min(width, x0 + w); x++)
                    colour.CopyTo(samples, (y * width + x) * channels);
        }
        return samples;
    }

    // ---- the pictures the thorough level is slow on ----

    /// <summary>12,909 pixels of RGB are 38,727 bytes a row, more than the 32,768 the compressor looks back over.</summary>
    private const int SlowWidth = 12_909;

    private static readonly Lazy<byte[]> SlowRow = new(() => HostileFiles.RowOfFewPlaces(SlowWidth * 3, 300, new Random(28)));

    /// <summary>
    /// The pictures of the default limits are loaded at an eighth of their height in a quick run (<see cref="LongRun"/>),
    /// where what is counted holds the same; the full size and the clock run on a developer's machine and on Linux for every merge.
    /// </summary>
    private static int Rows(int atTheDefault) => LongRun.Quick ? atTheDefault / 8 : atTheDefault;

    /// <summary>The ticket's picture: every row slow, as tall as the default limits allow (3,465 rows, 134,192,520 bytes decoded).</summary>
    private static readonly Lazy<byte[]> TicketsPicture = new(() => HostileFiles.PngOfRows(SlowWidth, Rows(3_465), 2, SlowRow.Value, _ => true));

    /// <summary>
    /// The slowest picture found so far (by the review of NUXPDF-85): grey with opacity, 36,000 pixels wide, each
    /// of the two kinds of samples a row of 700 places, in as much of the picture as still passes the gate at
    /// three eighths (37.4 % of the rows), and zeros below. As tall as the default limits allow.
    /// </summary>
    private static readonly Lazy<byte[]> AttackPicture = new(() =>
    {
        int rows = Rows(1_864);
        return HostileFiles.PngOfRows(36_000, rows, 4, HostileFiles.RowOfFewPlacesWithOpacity(36_000, 1, 700, new Random(28)), y => y < rows * 374 / 1000);
    });

    /// <summary>Slow pictures of 16 MB of samples, an eighth of the default limit: RGB, grey and RGBA.</summary>
    private static readonly Lazy<(string Kind, byte[] File)[]> SlowPictures = new(() =>
    [
        ("RGB", HostileFiles.PngOfRows(SlowWidth, 433, 2, SlowRow.Value, _ => true)),
        ("grey", HostileFiles.PngOfRows(SlowWidth * 3, 433, 0, SlowRow.Value, _ => true)),
        ("RGBA", HostileFiles.PngOfRows(33_000, 127, 6, HostileFiles.RgbaRowOfFewPlaces(33_000, 400, new Random(28)), _ => true)),
    ]);

    /// <summary>Slow rows in the first part of the rows, zeros below, 16 MB of samples.</summary>
    private static byte[] SlowInPart(double part) => HostileFiles.PngOfRows(SlowWidth, 433, 2, SlowRow.Value, y => y < (int)(433 * part));

    /// <summary>Holds what the counts of one kind of samples say against the design.</summary>
    /// <param name="own">True for a picture that has the file's own data: nothing need have been given to a compressor.</param>
    /// <param name="rows">
    /// For colours that may be compressed with the file's filters as well (NUXPDF-123): how many rows the picture has. Filtered, each
    /// row is a byte longer; and the pass may be given up on the way.
    /// </param>
    private static void HoldsTheBound(PngReader.Compression how, string what, bool own = false, int rows = 0)
    {
        Equal(0L, how.LeftHeld, $"{what}: the result of the first pass was let go of before the second started: {how}");
        if (own && how.Given == 0)
        {
            Equal((0L, 0), (how.First, how.Level), $"{what}: the file's own data, and no work: {how}");
            return;
        }
        if (how.Samples <= 65_536)
        {
            True(how.Level == 6 && how.Given == how.Samples, $"{what}: {how.Samples:N0} samples are few, and are compressed once at level 6: {how}");
            return;
        }
        True(how.Given == how.Samples * (how.Level == 3 ? 1 : 2) || (rows > 0 && how.Level == 3 && how.Given > how.Samples && how.Given <= 2 * how.Samples + rows),
            $"{what}: given to a compressor once, or twice when compressed again or with the file's filters: {how}");
        True(how.Level is 3 or 5 or 6, $"{what}: a level of the design: {how}");
        if (how.Level == 6) True(how.First * 16 <= how.Samples, $"{what}: level 6 only for what the first pass brought to a sixteenth: {how}");
        if (how.Level == 5) True(how.First * 16 > how.Samples && how.First * 8 <= how.Samples * 3, $"{what}: level 5 only for what it brought to between a sixteenth and three eighths: {how}");
        if (how.Level == 3) True(how.First * 8 > how.Samples * 3, $"{what}: level 3 kept only for what it did not bring to three eighths: {how}");
        // The work, in units of what a byte of the slowest row costs at level 3. It costs about 3 at level 5 and
        // 16 at level 6; a byte that compresses costs a unit at most; and the first pass says how many bytes do
        // not compress. At most 3.125 units a sample.
        long work = how.Level == 3 ? how.Given : 2 * how.Samples + how.First * (how.Level == 6 ? 16 : 3);
        True(work * 8 <= how.Samples * 25, $"{what}: {work:N0} units of work for {how.Samples:N0} samples");
    }

    /// <summary>Writes a measurement to the file in NUXPDF_COST_REPORT, as <see cref="ImageCostTests"/> does.</summary>
    private static void Report(string what, byte[] png, PngReader.Picture picture, double seconds)
    {
        if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report)
            File.AppendAllText(report, $"{what}\t{picture.Width} x {picture.Height}\tfile {png.Length:N0}\tin the PDF {picture.Pixels.Length:N0}\t{seconds:F2} s\t{picture.PixelsHow}\n");
    }

    // ---- the tests ----

    [Fact]
    public static void TheLevelsOfTheTwoPasses()
    {
        // A change of one of these changes files NuxPdf writes, and should be made knowingly.
        Equal((3, 5, 6, 65_536, 16, 3), (PngReader.QuickLevel, PngReader.CloserLevel, PngReader.ClosestLevel, PngReader.SmallUpTo, PngReader.ClosestUpTo, PngReader.CloserUpToEighths));

        Equal(6, PngReader.LevelOfFirstPass(1), "one byte");
        Equal(6, PngReader.LevelOfFirstPass(65_536), "one piece");
        Equal(3, PngReader.LevelOfFirstPass(65_537), "one byte more than a piece");
        Equal(3, PngReader.LevelOfFirstPass(2_000_000_000), "the most a picture can have");

        Equal(0, PngReader.LevelOfSecondPass(65_536, 1), "few samples are never compressed again");
        Equal(6, PngReader.LevelOfSecondPass(65_537, 1), "one byte more, and compressed to nothing");
        Equal(6, PngReader.LevelOfSecondPass(1_600_000, 100_000), "a sixteenth exactly");
        Equal(5, PngReader.LevelOfSecondPass(1_599_999, 100_000), "a little more than a sixteenth");
        Equal(5, PngReader.LevelOfSecondPass(800_000, 300_000), "three eighths exactly");
        Equal(0, PngReader.LevelOfSecondPass(799_999, 300_000), "a little more than three eighths");
        Equal(0, PngReader.LevelOfSecondPass(800_000, 800_300), "more than the samples, as noise is");
        Equal(5, PngReader.LevelOfSecondPass(2_000_000_000, 750_000_000), "three eighths of the most, without overflow");
        Equal(6, PngReader.LevelOfSecondPass(2_000_000_000, 125_000_000), "a sixteenth of the most");
        Equal(0, PngReader.LevelOfSecondPass(2_000_000_000, 2_000_976_627), "noise of the most");
    }

    [Fact]
    public static void TheTicketsPictureLoadsInSecondsAtTheDefaultLimits()
    {
        // A file of under 200 KB that held a processor for 45 to 54 seconds before NUXPDF-85, on the PC the
        // design was measured on, and about 4 after it. Since NUXPDF-68 its own data goes into the PDF, and
        // nothing of it is given to a compressor: ImageCostTests bounds what that costs. At an eighth of the limits
        // it is small enough to be compressed once as well, to see which is shorter, and its own data is. The
        // counts below are what fails if a compressor ever gets the whole picture again, however fast the machine.
        byte[] png = TicketsPicture.Value;
        True(png.Length < 200_000, $"the file is small: {png.Length:N0} bytes");
        double started = ThreadCpu.Seconds();
        var picture = PngReader.Read(png, PdfImageOptions.Default);
        double seconds = ThreadCpu.Seconds() - started;
        Report("the ticket's picture, default limits", png, picture, seconds);
        var how = picture.PixelsHow;
        Equal(Rows(3_465) * 38_727L, how.Samples, "the samples of the picture: 134,189,055 bytes at the default limits");
        True(picture.Own && picture.Pixels.Span.SequenceEqual(HostileFiles.DataOf(png)), "the PDF holds the file's own data");
        if (LongRun.Quick) True(how.Level == 3 && how.Given == how.Samples && how.First * 10 > how.Samples * 9, $"compressed once, at the quick level, and it does not compress: {how}");
        else Equal((0L, 0), (how.Given, how.Level), $"nothing was given to a compressor: {how}");
        InTime(seconds < 30.0 / 8, $"loaded in {seconds:F1} s of processor time");
    }

    [Fact]
    public static void TheSlowestPictureFoundLoadsInSecondsAtTheDefaultLimits()
    {
        // Slow rows in as much of the picture as still lets it pass for one that compresses to three eighths:
        // each kind of samples is compressed twice, the second time at level 5, whose search is a quarter of
        // level 6's. About 7 to 8.5 seconds on one laptop; 13 before NUXPDF-85. It is not shown to be the
        // slowest there can be: it is the slowest found.
        byte[] png = AttackPicture.Value;
        True(png.Length < 250_000, $"the file is small: {png.Length:N0} bytes");
        double started = ThreadCpu.Seconds();
        var picture = PngReader.Read(png, PdfImageOptions.Default);
        double seconds = ThreadCpu.Seconds() - started;
        Report("the slowest picture found, default limits", png, picture, seconds);
        InTime(seconds < (LongRun.Quick ? 30.0 / 8 : 30), $"loaded in {seconds:F1} s of processor time");
        // The picture was made to compress to just under three eighths, which is a matter of the compressor.
        PinnedCompression.Require();
        foreach (var how in new[] { picture.PixelsHow, picture.AlphaHow!.Value })
        {
            True(how.Level == 5 && how.Given == 2 * how.Samples, $"compressed twice, the second time at level 5: {how}");
            True(how.First * 8 <= how.Samples * 3 && how.First * 3 > how.Samples, $"because the first pass brought it to just under three eighths: {how}");
            HoldsTheBound(how, "the slowest picture found");
        }
    }

    [Fact]
    public static void ASlowPictureIsGivenToTheCompressorOnceAtTheQuickLevelAndItsColoursOnceMoreWithTheFilesFilters()
    {
        PinnedCompression.Require(); // Whether rows compress to nine tenths, and what is then done with them, is a matter of the compressor.
        foreach (var (kind, png) in SlowPictures.Value)
        {
            var picture = PngReader.Read(png, PdfImageOptions.Default);
            foreach (var how in new[] { picture.PixelsHow, picture.AlphaHow ?? picture.PixelsHow })
            {
                // The colours of a picture with a transparency channel are compressed once more with the file's filters (NUXPDF-123).
                // In this file every row is "the same as the row above", so that takes no time to speak of and leaves next to nothing.
                bool filteredToo = kind == "RGBA" && how == picture.PixelsHow;
                True(how.Samples > 4_000_000, $"{kind}: a picture of millions of samples: {how}");
                True(how.Level == 3 && how.Given == how.Samples * (filteredToo ? 2 : 1) + (filteredToo ? picture.Height : 0), $"{kind}: compressed once, at the quick level: {how}");
                True(how.First * 10 > how.Samples * 9, $"{kind}: it does not compress: {how}");
            }
            True((kind == "RGBA") == (picture.AlphaHow is not null), $"{kind}: opacity is counted where there is some");
            // (16 MB of rows are few enough to be compressed once for the comparison, which the file's own data wins.)
            True(picture.Own, $"{kind}: the file's own data is kept where a PDF can hold it, and its filters where it cannot");
            if (kind == "RGBA") True(picture.Pixels.Length * 100L < picture.PixelsHow.Samples, $"{kind}: {picture.Pixels.Length:N0} bytes of colours with the file's filters");
        }
    }

    [Fact]
    public static void NoPictureIsGivenToTheCompressorMoreThanTwiceAndTheCloserLevelsGetOnlyWhatCompresses()
    {
        var pictures = new List<(string What, byte[] File)>();
        foreach (var (picture, file) in HostileImageTests.PicturesOfEveryKind(seed: 15, count: 300, mostSide: 500, large: 6))
            pictures.Add(($"{picture.Width} by {picture.Height}, colour type {picture.ColorType}, {picture.BitDepth} bits", file));
        for (int i = 0; i < 10; i++) pictures.Add(($"flat {i}", PngOf(300, 300, i % 2 == 0 ? 2 : 6, Flat(300, 300, i % 2 == 0 ? 3 : 4, i))));
        pictures.Add(("noise", PngOf(400, 400, 2, Noise(480_000, 3))));
        pictures.Add(("four values", PngOf(400, 400, 2, FourValues(480_000, 4))));
        pictures.Add(("zeros", HostileFiles.PngOfZeros(1000, 1000, 6, 8)));
        foreach (var (kind, file) in SlowPictures.Value) pictures.Add(("slow, " + kind, file));
        pictures.Add(("slow in 36 % of the rows", SlowInPart(0.36)));
        pictures.Add(("slow in 5.5 % of the rows", SlowInPart(0.055)));
        pictures.Add(("slow in 40 % of the rows", SlowInPart(0.40)));

        var kept = new Dictionary<int, int> { [3] = 0, [5] = 0, [6] = 0 };
        var levelOf = new Dictionary<string, int>();
        foreach (var (what, file) in pictures)
        {
            var picture = PngReader.Read(file, Large);
            foreach (var how in new[] { picture.PixelsHow, picture.AlphaHow }.OfType<PngReader.Compression>())
            {
                HoldsTheBound(how, what, picture.Own, how == picture.PixelsHow ? picture.Height : 0);
                if (how.Samples > 65_536 && how.Level != 0) kept[how.Level]++;
            }
            levelOf[what] = picture.PixelsHow.Level;
        }
        True(kept.Values.All(n => n >= 5), $"sanity: each level was kept at least five times among the long samples: {string.Join(", ", kept)}");
        // Which band each of these falls in is a matter of how small the compressor makes its rows.
        PinnedCompression.Require();
        Equal((5, 6, 3), (levelOf["slow in 36 % of the rows"], levelOf["slow in 5.5 % of the rows"], levelOf["slow in 40 % of the rows"]), "slow rows in 36 %, 5.5 % and 40 % of a picture");
    }

    [Fact]
    public static void EachBandIsCompressedAtItsLevelAndDecodesToItsSamples()
    {
        // Three pictures of 480,000 samples, one in each band, and the edge at 65,536 samples on both sides.
        // Each is stored as compressing its samples in one go at its level gives, and decodes to its samples,
        // by the runtime's inflater, by NuxPdf's, and in a saved and opened document. They are interlaced, which
        // is a kind that is still compressed here. Not interlaced, each has the file's own data, or what is
        // shorter, and that is held by its pixels: the saved and opened document decodes to the same samples.
        foreach (bool interlaced in new[] { true, false })
        foreach (var (what, width, height, colorType, samples, level, given) in new (string, int, int, int, byte[], int, int)[]
        {
            ("noise", 400, 400, 2, Noise(480_000, 5), 3, 1),
            ("four values", 400, 400, 2, FourValues(480_000, 6), 5, 2),
            ("flat", 400, 400, 2, Flat(400, 400, 3, 7), 6, 2),
            ("noise of 65,536 samples", 256, 256, 0, Noise(65_536, 8), 6, 1),
            ("noise of 65,537 samples", 65_537, 1, 0, Noise(65_537, 9), 3, 1),
            ("zeros of 65,537 samples", 65_537, 1, 0, new byte[65_537], 6, 2),
            ("four values of 65,536 samples", 256, 256, 0, FourValues(65_536, 10), 6, 1),
            ("four values of 65,537 samples", 65_537, 1, 0, FourValues(65_537, 11), 5, 2),
        })
        {
            byte[] png = PngOf(width, height, colorType, samples, interlaced: interlaced);
            var picture = PngReader.Read(png, PdfImageOptions.Default);
            var how = picture.PixelsHow;
            HoldsTheBound(how, what, picture.Own);
            byte[] data = Stored(picture).Data;
            if (interlaced)
            {
                Equal((level, (long)samples.Length * given), (how.Level, how.Given), $"{what}: the level kept and the bytes given to a compressor: {how}");
                True(data.AsSpan().SequenceEqual(HostileFiles.Zlib(samples, level)), $"{what}: stored as its samples compressed in one go at level {level}");
                True(Inflated(data).AsSpan().SequenceEqual(samples), $"{what}: the runtime's inflater gives the samples");
            }
            else True(picture.Own ? data.AsSpan().SequenceEqual(HostileFiles.DataOf(png)) : data.Length < HostileFiles.DataOf(png).Length, $"{what}: the file's own data, or what is shorter");

            // Through NuxPdf: drawn, saved, opened again, and the image's data decoded by NuxPdf's own filter.
            var doc = new PdfDocument();
            doc.AddPage().Graphics.DrawImage(PdfImage.FromBytes(png), 0, 0, 100, 100);
            var opened = RoundTrip(doc);
            var stream = (PdfStream)opened.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
            True(stream.Decode().AsSpan().SequenceEqual(samples), $"{what}: the saved and opened document decodes to the samples");
        }
    }

    [Fact]
    public static void ColourAndOpacityAreJudgedApart()
    {
        foreach (bool interlaced in new[] { false, true })
        {
            // Each kind of samples is judged by its own first pass, and compressed again at its own level: noise
            // (n) stays at the quick level, four values (4) go to the closer, one value (1) to the closest. A
            // picture of 100 by 100 is few samples of each kind.
            foreach (var (what, width, colourKind, alphaKind, colourLevel, alphaLevel) in new[]
            {
                ("colour of noise, opaque", 400, 'n', '1', 3, 6),
                ("one colour, opacity of noise", 400, '1', 'n', 6, 3),
                ("colour of four values, opaque", 400, '4', '1', 5, 6),
                ("one colour, opacity of four values", 400, '1', '4', 6, 5),
                ("small", 100, 'n', 'n', 6, 6),
            })
            {
                int pixels = width * width;
                var random = new Random(width + colourKind);
                int Sample(char kind, int fixedValue) => kind switch { 'n' => random.Next(256), '4' => random.Next(4) * 85, _ => fixedValue };
                var rgba = new int[pixels * 4];
                for (int i = 0; i < pixels; i++)
                {
                    for (int c = 0; c < 3; c++) rgba[i * 4 + c] = Sample(colourKind, 90 + c);
                    rgba[i * 4 + 3] = Sample(alphaKind, 255);
                }
                var source = new HostileFiles.Picture(width, width, 6, 8, interlaced, rgba);
                var picture = PngReader.Read(HostileFiles.Png(source, new Random(2)), PdfImageOptions.Default);
                string kind = $"{what}{(interlaced ? ", interlaced" : "")}";
                Equal((colourLevel, alphaLevel), (picture.PixelsHow.Level, picture.AlphaHow!.Value.Level), kind + ": the levels of colour and opacity");
                HoldsTheBound(picture.PixelsHow, kind + ", colour");
                HoldsTheBound(picture.AlphaHow.Value, kind + ", opacity");
                var (pixelsOf, alphaOf) = HostileFiles.Decoded(source);
                True(picture.Pixels.Span.SequenceEqual(HostileFiles.Zlib(pixelsOf, colourLevel)), kind + ": the colour is stored as one go at its level");
                True(picture.Alpha!.Value.Span.SequenceEqual(HostileFiles.Zlib(alphaOf!, alphaLevel)), kind + ": the opacity is stored as one go at its level");
                True(Inflated(picture.Pixels.ToArray()).AsSpan().SequenceEqual(pixelsOf), kind + ": the colour decodes to its samples");
                True(Inflated(picture.Alpha.Value.ToArray()).AsSpan().SequenceEqual(alphaOf), kind + ": the opacity decodes to its samples");
            }
        }

        // An interlaced picture that is no longer than one piece as stored, and longer as samples: one bit a
        // pixel, read out of one expanded copy, in both passes.
        var bits = new HostileFiles.Picture(700, 700, 0, 1, true, Enumerable.Range(0, 490_000).Select(i => (i / 700 / 50 + i % 700 / 50) % 2).ToArray());
        byte[] png = HostileFiles.Png(bits, new Random(3));
        True(HostileFiles.StoredLength(700, 700, 0, 1, true) <= 65_536, "stored in one piece");
        var read = PngReader.Read(png, PdfImageOptions.Default);
        True(read.PixelsHow.Level == 6 && read.PixelsHow.Given == 2 * 490_000L, $"one bit a pixel, interlaced: compressed twice: {read.PixelsHow}");
        True(Inflated(read.Pixels.ToArray()).AsSpan().SequenceEqual(HostileFiles.Decoded(bits).Pixels), "and it decodes to its samples");
    }

    [Fact]
    public static void PicturesThatCompressWellAreStoredAsBefore()
    {
        // A blank page, flat rectangles and black marks on white, each of more than 65,536 samples, are stored as
        // compressing their samples in one go at CompressionLevel.Optimal gives, which is what NuxPdf wrote before
        // NUXPDF-85; and that is level 6, which is what ties ClosestLevel to it. Since NUXPDF-68 that holds for
        // such a picture unless the file's own data is shorter by more than 64 bytes, which then is what the PDF has; and either
        // way NuxPdf's reader gives the samples.
        var marks = Enumerable.Repeat((byte)255, 900 * 700).ToArray();
        var random = new Random(12);
        for (int i = 0; i < 4000; i++) marks[random.Next(marks.Length)] = 0;
        foreach (var (what, width, height, colorType, samples) in new (string, int, int, int, byte[])[]
        {
            ("blank page", 1200, 900, 2, Enumerable.Repeat((byte)255, 1200 * 900 * 3).ToArray()),
            ("flat rectangles", 800, 600, 2, Flat(800, 600, 3, 13)),
            ("black marks on white", 900, 700, 0, marks),
        })
        {
            byte[] png = PngOf(width, height, colorType, samples), own = HostileFiles.DataOf(png);
            var picture = PngReader.Read(png, PdfImageOptions.Default);
            byte[] before = HostileFiles.Zlib(samples);
            True(before.AsSpan().SequenceEqual(HostileFiles.Zlib(samples, 6)), $"{what}: Optimal is level 6");
            Equal(own.Length + 64 < before.Length, picture.Own, $"{what}: the file's own {own.Length:N0} bytes are kept when they are clearly fewer than the {before.Length:N0} of before");
            True(Stored(picture).Data.AsSpan().SequenceEqual(picture.Own ? own : before), $"{what}: stored as before, or as the file has it: {picture.PixelsHow}");
            True(HostileImageTests.Stored(PdfImage.FromBytes(png)).Samples.AsSpan().SequenceEqual(samples), $"{what}: NuxPdf's reader gives the samples");
        }

        // The PNG images of the tests: the compressed data of each, colour and opacity, as NuxPdf stored it before
        // NUXPDF-85 (SHA-256, the first 16 digits, taken with the library of main at 7db01f2). (The first had the file's
        // own data for its colour between NUXPDF-68 and NUXPDF-99, which took more room with what says how its rows are filtered.)
        foreach (var (name, colour, opacity) in new[]
        {
            ("graykey-13x9.png", "2E7608DA91EC02A7", "F592936D5B52DC7A"),
            ("i-pal4-13x9.png", "C2F2B75BF65B93F1", ""),
            ("i-rgba8-33x17.png", "2037E1B0213883C5", "9F7D97CED6D12156"),
            ("logo-gray.png", "9827811CA3F27ED1", ""),
            ("logo-palette.png", "11D84BC374942748", "797F6276F7F2B2F8"),
            ("logo.png", "11D84BC374942748", "797F6276F7F2B2F8"),
            ("pal4-13x9.png", "C2F2B75BF65B93F1", ""),
            ("rgb16-13x9.png", "7AA9EE86D23EFB0B", ""),
            ("rgba8-33x17.png", "2037E1B0213883C5", "9F7D97CED6D12156"),
        })
        {
            byte[] file = File.ReadAllBytes(Asset(name));
            var picture = PngReader.Read(file, PdfImageOptions.Default);
            var (data, mask) = Stored(picture);
            static string Hash(byte[]? data) => data is null ? "" : Convert.ToHexString(SHA256.HashData(data))[..16];
            if (PinnedCompression.Matches) Equal((colour, opacity), (picture.Own ? "the file's own" : Hash(data), Hash(mask)), name);
            True(data.AsSpan().SequenceEqual(picture.Own ? HostileFiles.DataOf(file) : HostileFiles.Zlib(Inflated(data))), name + ": its colour as compressing in one go at Optimal gives, or as the file has it");
        }
        Equal(9, Directory.GetFiles(Path.GetDirectoryName(Asset("logo.png"))!, "*.png").Length, "every PNG of the test assets is above");
        PinnedCompression.Require(); // for the hashes above, which were passed over with another compressor
    }

    [Fact]
    public static void PicturesThatCompressLessWellAreStoredAtMostAFewPercentLarger()
    {
        // What the guide says of the size of the PDF, for a picture that is compressed here (these are interlaced):
        // up to 6 % larger than at level 6 for pictures in between, and within a tenth of a percent for noise. Grey
        // pages with paper noise and dark marks, one channel and as RGB, are the pictures in between that the
        // design measured as losing the most. And for the same pictures not interlaced, which a PDF holds as
        // the file has them (NUXPDF-68): never more bytes than the file's own data.
        static byte[] GreyPage(int width, int height, int noisy, int seed)
        {
            var random = new Random(seed);
            var page = new byte[width * height];
            for (int i = 0; i < page.Length; i++) page[i] = (byte)(244 + (random.Next(noisy) == 0 ? random.Next(-2, 3) : 0));
            for (int m = 0; m < 3000; m++)
            {
                int x0 = random.Next(width - 8), y0 = random.Next(height - 10);
                byte ink = (byte)random.Next(20, 70);
                for (int y = y0; y < y0 + 1 + random.Next(9); y++)
                    for (int x = x0; x < x0 + 1 + random.Next(7); x++) page[y * width + x] = ink;
            }
            return page;
        }
        var levels = new HashSet<int>();
        foreach (var (what, width, colorType, samples, most) in new (string, int, int, byte[], double)[]
        {
            ("grey page, little paper noise", 1200, 0, GreyPage(1200, 800, 6, 17), 1.06),
            ("grey page, some paper noise", 1200, 0, GreyPage(1200, 800, 2, 18), 1.06),
            ("grey page, much paper noise", 1200, 0, GreyPage(1200, 800, 1, 19), 1.06),
            ("grey page as RGB", 1200, 2, GreyPage(1200, 800, 2, 20).SelectMany(v => new[] { v, v, v }).ToArray(), 1.06),
            ("four values", 800, 2, FourValues(1_920_000, 21), 1.06),
            ("noise", 800, 2, Noise(1_920_000, 22), 1.001),
        })
        {
            int height = samples.Length / width / (colorType == 2 ? 3 : 1);
            var picture = PngReader.Read(PngOf(width, height, colorType, samples, interlaced: true), PdfImageOptions.Default);
            long before = HostileFiles.Zlib(samples, 6).Length, now = picture.Pixels.Length;
            levels.Add(picture.PixelsHow.Level);
            if (PinnedCompression.Matches) True(now <= before * most, $"{what}: {now:N0} bytes at level {picture.PixelsHow.Level}, against {before:N0} at level 6: {(double)now / before - 1:P1}");
            byte[] png = PngOf(width, height, colorType, samples);
            long own = HostileFiles.DataOf(png).Length, direct = PngReader.Read(png, PdfImageOptions.Default).Pixels.Length;
            True(direct <= own, $"{what}, not interlaced: {direct:N0} bytes in the PDF, and the file has {own:N0} of data");
        }
        True(levels.SetEquals([3, 5]), $"sanity: the pictures are kept at the levels of the pictures in between: {string.Join(", ", levels)}");
        PinnedCompression.Require(); // for the sizes against level 6, which were passed over with another compressor
    }

    [Fact]
    public static void ThePictureIsTheSameWhateverTheLimitsTheThreadsAndTheTimes()
    {
        // No clock, no floating point and nothing of the machine takes part in the choice of a level, so the
        // bytes of an image are a function of its file: with any limits that let it through, every time, and
        // on eight threads at once.
        var files = new[]
        {
            PngOf(400, 400, 6, Noise(640_000, 14)),
            PngOf(400, 400, 6, FourValues(640_000, 15)),
            PngOf(400, 400, 2, Flat(400, 400, 3, 16)),
            PngOf(400, 400, 2, Noise(480_000, 14)),
        };
        var alone = files.Select(file => Stored(PngReader.Read(file, PdfImageOptions.Default))).ToArray();
        var levels = files.Select(file => PngReader.Read(file, PdfImageOptions.Default).PixelsHow.Level).ToArray();
        Equal("3 5 6 0", string.Join(" ", levels), "one picture of each level, and one whose own data is taken unseen");
        var justEnough = new PdfImageOptions { MaxPixels = 160_000, MaxDecodedSize = 160_000 * 4 + 400 };
        for (int i = 0; i < files.Length; i++)
            foreach (var limits in new[] { PdfImageOptions.Default, justEnough, Large })
            {
                var again = Stored(PngReader.Read(files[i], limits));
                True(again.Data.AsSpan().SequenceEqual(alone[i].Data) && (again.Mask ?? []).AsSpan().SequenceEqual(alone[i].Mask ?? []), $"picture {i}: the same bytes again");
            }

        var different = 0;
        using var start = new Barrier(8);
        var threads = Enumerable.Range(0, 8).Select(t => new Thread(() =>
        {
            start.SignalAndWait();
            for (int round = 0; round < 3; round++)
                for (int i = 0; i < files.Length; i++)
                {
                    var (data, mask) = Stored(PngReader.Read(files[(i + t) % files.Length], PdfImageOptions.Default));
                    var expected = alone[(i + t) % files.Length];
                    if (!data.AsSpan().SequenceEqual(expected.Data) || !(mask ?? []).AsSpan().SequenceEqual(expected.Mask ?? [])) Interlocked.Increment(ref different);
                }
        })).ToList();
        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());
        Equal(0, different, "pictures that came out otherwise on eight threads at once");
    }

    [Fact]
    public static void ASlowPictureTakesNoLongerThanAFewTimesNoise()
    {
        // A ratio of two loads in one process does not move with the speed of the machine, and both are
        // measured in the processor time of this thread, which a busy machine does not lengthen, so a load that
        // is busy for one and idle for the other cannot move it much; the best of three on each side is taken
        // too. The factor stays 4, and the bound does not rest on this test. Measured on the design's PC:
        // 1.2 times; 15 times before NUXPDF-85. It is here for the day a runtime changes what a level costs.
        byte[] slow = SlowPictures.Value[0].File;
        byte[] noise = HostileFiles.PngOfOneRowRepeated(SlowWidth, 433, 2, false, 256, new Random(28));
        double Best(byte[] png)
        {
            double best = double.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                double started = ThreadCpu.Seconds();
                PngReader.Read(png, PdfImageOptions.Default);
                best = Math.Min(best, ThreadCpu.Seconds() - started);
            }
            return best;
        }
        double noiseSeconds = Best(noise), slowSeconds = Best(slow);
        InTime(slowSeconds <= 4 * noiseSeconds, $"the slow picture took {slowSeconds:F2} s and noise of the same size {noiseSeconds:F2} s of processor time");
    }
}

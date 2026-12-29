using System.Diagnostics;
using System.Security.Cryptography;
using NuxPdf.Imaging.Shrinking;
using Xunit;
using static TestJpeg;
using static TestSupport;

/// <summary>
/// The reader and the writer of JPEG files that make a photo smaller (NUXPDF-246), against files whose samples are known, as <see cref="TestJpeg"/> made them.
/// <see cref="MaxImageResolutionTests"/> has another program read what is written.
/// </summary>
public static class JpegMadeSmallerTests
{
    /// <summary>A picture with a slope, waves and edges, different in each component.</summary>
    internal static double Scene(int component, double x, double y)
    {
        double wave = 40 * Math.Sin(x / (9 + 4 * component)) * Math.Cos(y / (13 - 3 * component));
        double edge = ((int)Math.Floor(x / 40) + (int)Math.Floor(y / 32)) % 2 == 0 ? 25 : -25;
        return 128 + wave + (component == 0 ? edge : 0) + (x - y) / 20;
    }

    private static readonly (int H, int V)[][] Samplings =
    [
        [(1, 1)], [(2, 2)],                             // grey, which is stored block by block whatever it says
        [(1, 1), (1, 1), (1, 1)], [(2, 1), (1, 1), (1, 1)], [(1, 2), (1, 1), (1, 1)], [(2, 2), (1, 1), (1, 1)], [(4, 1), (1, 1), (1, 1)],
        [(4, 2), (2, 1), (1, 2)], [(3, 1), (1, 1), (2, 1)],
    ];
    private static readonly (int Width, int Height)[] Sizes = [(1, 1), (8, 8), (17, 5), (16, 33), (100, 75), (131, 64)];

    /// <summary>Every component of a file, row by row.</summary>
    private static List<byte[]> Read(ReadOnlyMemory<byte> file, out JpegReader reader)
    {
        reader = new JpegReader(file);
        var planes = reader.Components.Select(_ => new List<byte>()).ToArray();
        var components = reader.Components;
        reader.Read((c, rows) =>
        {
            for (int y = 0; y < rows; y++) planes[Array.IndexOf(components, c)].AddRange(c.Strip.AsSpan(y * c.Stride, c.Width));
        }, long.MaxValue, new JpegMemory());
        for (int i = 0; i < planes.Length; i++) Equal(components[i].Width * components[i].Height, planes[i].Count, $"samples of component {i}");
        return [.. planes.Select(p => p.ToArray())];
    }

    [Theory]
    [InlineData(Way.OneScan)]
    [InlineData(Way.RestartMarkers)]
    [InlineData(Way.ScanForEachComponent)]
    [InlineData(Way.Progressive)]
    [InlineData(Way.ProgressiveWithRestartMarkers)]
    public static void EveryKindOfFileGivesTheSamplesItWasMadeOf(Way way)
    {
        foreach (var sampling in Samplings)
            foreach (var (width, height) in Sizes)
            {
                var picture = new TestJpeg { Width = width, Height = height, Of = Scene, Sampling = sampling, How = way, Step = 1 };
                var planes = Read(picture.ToFile(), out var reader);
                // A single component is as large as the picture whatever its numbers say, so it is asked for as that.
                if (sampling.Length == 1) picture.Sampling = [(1, 1)];
                string what = $"{way}, {width} by {height}, {string.Join(" ", sampling)}";
                Equal((width, height), (reader.Width, reader.Height), what);
                for (int i = 0; i < planes.Count; i++)
                {
                    int wide = reader.Components[i].Width;
                    for (int at = 0; at < planes[i].Length; at++)
                    {
                        double exact = Math.Clamp(picture.Exact(i, at % wide, at / wide), 0, 255);
                        True(Math.Abs(exact - planes[i][at]) <= 3, $"{what}: component {i} at {at % wide}, {at / wide} is {planes[i][at]} and was {exact:F1}");
                    }
                }
            }
    }

    /// <summary>How near samples are to those that were asked for, in decibels: 40 is hard to tell apart.</summary>
    private static double Nearness(byte[] samples, Func<int, double> exact)
    {
        double sum = 0;
        for (int i = 0; i < samples.Length; i++) sum += Math.Pow(samples[i] - exact(i), 2);
        return 10 * Math.Log10(255 * 255 / Math.Max(sum / samples.Length, 1e-3));
    }

    [Theory]
    [InlineData(Way.OneScan)]
    [InlineData(Way.Progressive)]
    public static void ASmallerPictureIsTheAverageOfWhatItTakesThePlaceOf(Way way)
    {
        foreach (var sampling in Samplings)
            foreach (var (toWidth, toHeight) in new[] { (100, 75), (133, 100), (77, 58), (33, 25), (3, 2), (1, 1) })
            {
                // Not divided by much and with noise, so that the new file is the shorter one.
                var picture = new TestJpeg { Width = 400, Height = 300, Of = Noisy, Sampling = sampling, How = way, Step = 1 };
                byte[] file = picture.ToFile();
                if (sampling.Length == 1) picture.Sampling = [(1, 1)];
                var made = ImageShrinker.Jpeg(file, toWidth, toHeight, new JpegMemory());
                string what = $"{way}, {string.Join(" ", sampling)}, to {toWidth} by {toHeight}";
                True(made is not null, what + ": made");
                var planes = Read(made!.Value, out var reader);
                Equal((toWidth, toHeight), (reader.Width, reader.Height), what);
                for (int i = 0; i < planes.Count; i++)
                {
                    var (h, v) = picture.Sampling[i];
                    int mostH = picture.Sampling.Max(s => s.H), mostV = picture.Sampling.Max(s => s.V), wide = reader.Components[i].Width, component = i;
                    int fromWide = (400 * h + mostH - 1) / mostH, fromHigh = (300 * v + mostV - 1) / mostV;
                    double near = Nearness(planes[i], at => Average(picture, component, at % wide * 400.0 / toWidth, at / wide * 300.0 / toHeight, 400.0 / toWidth, 300.0 / toHeight, fromWide, fromHigh));
                    True(near >= 33, $"{what}: component {i} is {near:F1} dB near");
                }
            }
    }

    private static double Noisy(int component, double x, double y) => Scene(component, x, y) + ((int)(x * 7919 + y * 104729) & 15) - 7.5;

    // The average of a rectangle of samples, those that lie in it in part by that part.
    private static double Average(TestJpeg picture, int component, double x, double y, double width, double height, int mostX, int mostY)
    {
        double sum = 0, all = 0;
        for (int row = (int)y; row < Math.Min(y + height, mostY); row++)
            for (int column = (int)x; column < Math.Min(x + width, mostX); column++)
            {
                double part = (Math.Min(column + 1, x + width) - Math.Max(column, x)) * (Math.Min(row + 1, y + height) - Math.Max(row, y));
                sum += part * Math.Clamp(picture.Exact(component, column, row), 0, 255);
                all += part;
            }
        return all > 0 ? sum / all : picture.Exact(component, Math.Min((int)x, mostX - 1), Math.Min((int)y, mostY - 1));
    }

    [Fact]
    public static void ThePhotoOfTheTestsComesOutTheSameOnEveryMachine()
    {
        var made = ImageShrinker.Jpeg(System.IO.File.ReadAllBytes(Asset("photo.jpg")), 40, 30, new JpegMemory())!.Value;
        Equal("A7E2261444C4335E31EF2D97614C26EBBA4085F2B6EC8C8B60B9E0A9A254DE09", Convert.ToHexString(SHA256.HashData(made.Span)));
    }

    // ---- damage ---------------------------------------------------------------------------

    private static string? WhyNot(byte[] file, out bool damaged)
    {
        try { ImageShrinker.Jpeg(file, 10, 10, new JpegMemory()); damaged = false; return null; }
        catch (JpegNotReadException e) { damaged = e.IsDamaged; return e.Message; }
    }

    [Theory]
    [InlineData(Way.OneScan)]
    [InlineData(Way.RestartMarkers)]
    [InlineData(Way.ScanForEachComponent)]
    [InlineData(Way.Progressive)]
    [InlineData(Way.ProgressiveWithRestartMarkers)]
    public static void AFileThatIsCutShortIsNotRead(Way way)
    {
        byte[] file = new TestJpeg { Width = 50, Height = 40, Of = Scene, How = way }.ToFile();
        Equal(null, WhyNot(file, out _), "sanity: the whole file");
        // Without the marker of its end, a file in one scan has lost nothing.
        int most = way is Way.OneScan or Way.RestartMarkers ? file.Length - 3 : file.Length - 1;
        for (int length = 2; length < most; length++)
            True(WhyNot(file[..length], out bool damaged) is not null && damaged, $"{way}: the first {length} of {file.Length} bytes were taken for the whole");
    }

    [Fact]
    public static void NoDamageGivesAnythingButTheOneException()
    {
        var random = new Random(246);
        var files = new List<byte[]> { System.IO.File.ReadAllBytes(Asset("photo.jpg")) };
        foreach (Way way in Enum.GetValues<Way>())
            foreach (var sampling in new[] { Samplings[0], Samplings[5], Samplings[7] })
                files.Add(new TestJpeg { Width = 60, Height = 45, Of = Scene, How = way, Sampling = sampling }.ToFile());
        int read = 0, refused = 0, cases = LongRun.Cases(60_000);
        var memory = new JpegMemory();
        double slowest = 0;
        for (int i = 0; i < cases; i++)
        {
            byte[] file = (byte[])files[random.Next(files.Count)].Clone();
            // Half of the damage goes to the start, where the tables and the sizes are.
            for (int n = random.Next(1, 6); n > 0; n--) file[random.Next(2, random.Next(2) == 0 ? Math.Min(700, file.Length) : file.Length)] = random.Next(3) == 0 ? (byte)0xFF : (byte)random.Next(256);
            if (random.Next(5) == 0) file = file[..random.Next(2, file.Length)];
            var watch = Stopwatch.StartNew();
            // Loading refuses a file whose header asks for more pixels than its bytes can hold, so such a one never gets here.
            try { if (new JpegReader(file) is var header && (long)header.Width * header.Height <= 1024L * file.Length) { ImageShrinker.Jpeg(file, random.Next(1, header.Width + 1), random.Next(1, header.Height + 1), memory); read++; } }
            catch (JpegNotReadException) { refused++; }
            catch (Exception e) { throw new Exception($"case {i}: {e}"); }
            slowest = Math.Max(slowest, watch.Elapsed.TotalSeconds);
        }
        True(read > cases / 20 && refused > cases / 10, $"{read} were read and {refused} refused");
        InTime(slowest < 3, $"the slowest took {slowest:F2} s");
    }

    [Fact]
    public static void WhatWouldTakeTooMuchIsLeftAloneAndNotCalledDamaged()
    {
        byte[] file = new TestJpeg { Width = 16, Height = 16, Of = Scene, How = Way.Progressive }.ToFile();
        // The scan with the last bit of the levels, which says nothing new when it comes again, many times.
        var starts = Enumerable.Range(0, file.Length - 1).Where(i => file[i] == 0xFF && file[i + 1] == 0xDA).ToList();
        int scans = starts.Count, levels = starts[^4];
        Equal(14, scans, "scans");
        byte[] Scans(int more) => [.. file[..levels], .. Enumerable.Repeat(file[levels..starts[^3]], more).SelectMany(scan => scan), .. file[levels..]];
        Equal(null, WhyNot(Scans(JpegReader.MostScans - scans), out _), "as many scans as are read");
        Equal("it is stored in more than 50 scans", WhyNot(Scans(JpegReader.MostScans - scans + 1), out bool damaged));
        True(!damaged, "it is not called damaged");

        // 10,000 by 10,000 pixels in several scans, of which the header is enough.
        byte[] large = (byte[])file.Clone();
        int frame = large.AsSpan().IndexOf([(byte)0xFF, (byte)0xC2]);
        (large[frame + 5], large[frame + 6], large[frame + 7], large[frame + 8]) = (0x27, 0x10, 0x27, 0x10);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Equal("it is stored in several scans, and reading it would take 300 MB of memory", WhyNot(large, out damaged));
        True(!damaged, "it is not called damaged");
        True(GC.GetAllocatedBytesForCurrentThread() - before < 5_000_000, "nothing is asked for before that");
    }

    [Fact]
    public static void ATableGivenAnewBetweenTheScansHoldsForTheComponentsThatFollow()
    {
        var picture = new TestJpeg { Width = 40, Height = 40, Of = Scene, How = Way.ScanForEachComponent, Step = 4 };
        byte[] file = picture.ToFile();
        int first = file.AsSpan().IndexOf([(byte)0xFF, (byte)0xDA]), second = first + 2 + file.AsSpan(first + 2).IndexOf([(byte)0xFF, (byte)0xDA]);
        byte[] changed = [.. file[..second], .. Segment(0xDB, [0, .. Enumerable.Repeat((byte)8, 64)]), .. file[second..]];
        var (before, after) = (Read(file, out _), Read(changed, out _));
        True(before[0].AsSpan().SequenceEqual(after[0]), "the component that was read before keeps its table");
        True(!before[1].AsSpan().SequenceEqual(after[1]), "the next one gets the new one");
    }

    [Fact]
    public static void AComponentKeepsTheTableOfItsFirstScan()
    {
        // Its scans all give parts of the same numbers, so a table that comes between them is not for it.
        byte[] file = new TestJpeg { Width = 40, Height = 40, Of = Scene, How = Way.Progressive, Step = 4 }.ToFile();
        int last = file.AsSpan().LastIndexOf([(byte)0xFF, (byte)0xDA]);
        byte[] changed = [.. file[..last], .. Segment(0xDB, [0, .. Enumerable.Repeat((byte)8, 64)]), .. Segment(0xDB, [1, .. Enumerable.Repeat((byte)8, 64)]), .. file[last..]];
        var (before, after) = (Read(file, out _), Read(changed, out _));
        for (int i = 0; i < before.Count; i++) True(before[i].AsSpan().SequenceEqual(after[i]), $"component {i}");
    }

    [Theory]
    [InlineData(Way.OneScan)]
    [InlineData(Way.Progressive)]
    public static void ATableCanHaveNumbersOfTwoBytes(Way way)
    {
        byte[] file = new TestJpeg { Width = 40, Height = 40, Of = Scene, How = way, Step = 4 }.ToFile();
        byte[] narrow = Segment(0xDB, [0, .. Enumerable.Repeat((byte)4, 64)]);
        int at = file.AsSpan().IndexOf(narrow);
        byte[] wide = [.. file[..at], .. Segment(0xDB, [0x10, .. Enumerable.Repeat(new byte[] { 0, 4 }, 64).SelectMany(n => n)]), .. file[(at + narrow.Length)..]];
        var (expected, read) = (Read(file, out _), Read(wide, out _));
        for (int i = 0; i < expected.Count; i++) True(expected[i].AsSpan().SequenceEqual(read[i]), $"component {i}");
        // And one that needs both bytes: each number is 256 larger than what stands in the second.
        byte[] large = [.. file[..at], .. Segment(0xDB, [0x10, .. Enumerable.Repeat(new byte[] { 1, 4 }, 64).SelectMany(n => n)]), .. file[(at + narrow.Length)..]];
        True(!Read(large, out _)[0].AsSpan().SequenceEqual(expected[0]), "260 is not 4");
    }

    [Fact]
    public static void ABlockOfOneShadeIsRounded()
    {
        // A block of one shade has eight times its distance from 128, here divided by 3 and so not always whole shades when it is multiplied again.
        // In one scan such a block is filled without the transform, in several it goes through it.
        for (int shade = 100; shade < 116; shade++)
        {
            double stored = 3 * Math.Round(8 * (shade - 128) / 3.0);
            int expected = 128 + (int)Math.Floor(stored / 8 + 0.5);
            foreach (Way way in new[] { Way.OneScan, Way.Progressive })
            {
                var picture = new TestJpeg { Width = 8, Height = 8, Of = (_, _, _) => shade, Sampling = [(1, 1)], How = way, Step = 3 };
                True(Read(picture.ToFile(), out _)[0].All(b => b == expected), $"{way}: {shade}, stored as {stored / 8} from the middle, is {expected}");
            }
        }
    }

    [Fact]
    public static void MemoryThatWasUsedBeforeHoldsNothingOfThePhotoBefore()
    {
        var memory = new JpegMemory();
        byte[] first = new TestJpeg { Width = 400, Height = 300, Of = Noisy, How = Way.Progressive, Step = 1 }.ToFile();
        byte[] second = new TestJpeg { Width = 300, Height = 200, Of = Scene, How = Way.Progressive, Step = 1 }.ToFile();
        var alone = ImageShrinker.Jpeg(second, 50, 40, new JpegMemory())!.Value;
        ImageShrinker.Jpeg(first, 60, 40, memory);
        // A photo that is given up half way gives its memory back too.
        Assert.Throws<JpegNotReadException>(() => ImageShrinker.Jpeg(first.AsMemory(0, first.Length / 2), 60, 40, memory));
        True(ImageShrinker.Jpeg(second, 50, 40, memory)!.Value.Span.SequenceEqual(alone.Span), "the same as with memory of its own");
    }
}

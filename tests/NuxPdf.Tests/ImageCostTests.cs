using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using NuxPdf;
using NuxPdf.Imaging;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// What some costly pictures cost that the limits let through. The memory figures of the images guide
/// are checked here, so a change that makes one of them untrue fails. The limits bound memory, and with
/// it time: a picture is compressed at most twice, and thoroughly only when it compresses well, which
/// <see cref="ImageWorkTests"/> counts. The times here are measurements; slow pictures made for
/// the purpose are among them.
/// </summary>
/// <remarks>
/// <para>
/// Each picture is a small file made to cost much for its size: one row of noise, or of bytes the compressor
/// is slow on, and every other row "the same as the one above" (<see cref="HostileFiles.PngOfOneRowRepeated"/>,
/// <see cref="HostileFiles.PngOfRows"/>). The library compresses the samples of a PNG image again for the PDF, unless it is of a kind whose own data
/// a PDF can hold (NUXPDF-68: grey or RGB, not interlaced; the tests of those are below, and bound the cost by the file),
/// and it is that which costs: the time goes with the bytes that are compressed, and the memory with what they
/// compress to.
/// </para>
/// <para>
/// The memory is measured as the bytes the loading thread allocated, which is more than it held at any one
/// moment: a picture that is compressed twice lets go of what the first pass made before the second starts,
/// and both are counted here. The times are bounds for a slow machine under load, about ten times what a
/// desktop takes; the figures of the guide are the ones measured, and are in the pull request.
/// Set NUXPDF_COST_REPORT to a file name to have each measurement written there. A quick run
/// (<see cref="LongRun"/>) loads the pictures of the default limits at an eighth of them, which notices the same
/// breaks; the full sizes run on a developer's machine and on Linux for every merge.
/// </para>
/// </remarks>
public static class ImageCostTests
{
    private const long Megabyte = 1024 * 1024;

    /// <summary>The limits the guide shows for an application that takes pictures from people it does not know.</summary>
    private static readonly PdfImageOptions ForStrangers = new() { MaxPixels = 8_000_000, MaxDecodedSize = 32 * Megabyte };

    /// <summary>The default limits; in a quick run an eighth of them.</summary>
    private static readonly PdfImageOptions AtTheDefault = LongRun.Quick
        ? new() { MaxPixels = PdfImageOptions.Default.MaxPixels / 8, MaxDecodedSize = PdfImageOptions.Default.MaxDecodedSize / 8 }
        : PdfImageOptions.Default;

    /// <summary>A bound in seconds for a picture at <see cref="AtTheDefault"/>: an eighth of it in a quick run.</summary>
    private static double Seconds(double atTheDefault) => LongRun.Quick ? atTheDefault / 8 : atTheDefault;

    /// <summary>A file of rows of bytes the compressor is slow on, at the RGBA width of these tests, in the first part of the rows and zeros below.</summary>
    private static Func<int, int, byte[]> FewPlaces(double part) => (width, height) =>
        HostileFiles.PngOfRows(width, height, 6, HostileFiles.RgbaRowOfFewPlaces(width, 300, new Random(28)), y => y < (int)(height * part));

    /// <summary>How many bytes a pixel of a PNG image of this kind is in the PDF: its colour or grey, and its opacity.</summary>
    private static int Made(int colorType) => colorType switch { 0 => 1, 4 => 2, 6 => 4, _ => 3 };

    /// <summary>The tallest picture of this width and kind that is within the limits.</summary>
    private static int Tallest(PdfImageOptions limits, int width, int colorType, bool interlaced)
    {
        int height = (int)Math.Min(limits.MaxPixels / width, limits.MaxDecodedSize / ((long)width * Made(colorType)));
        while (HostileFiles.StoredLength(width, height, colorType, 8, interlaced) > limits.MaxDecodedSize) height--;
        return height;
    }

    /// <summary>Loads a costly picture of a kind that the limits let through, and holds its cost against what is documented.</summary>
    /// <param name="values">256 for a picture that does not compress, 4 for one that compresses to under three eighths.</param>
    /// <param name="mostSeconds">A bound for this picture on a slow machine under load. It is not a bound for every picture.</param>
    /// <param name="mostOfTheLimit">The most the loading may allocate, as a part of the limit on decoded bytes.</param>
    /// <param name="leastOfTheSamples">The least the picture compresses to, as a part of its samples: what makes it the costly one.</param>
    /// <param name="file">Makes the file from its width and height; when null, one row of <paramref name="values"/> values repeated.</param>
    private static void Costs(string kind, int width, int colorType, bool interlaced, int values, PdfImageOptions limits, double mostSeconds, double mostOfTheLimit = 1.25, double leastOfTheSamples = 0.99,
        Func<int, int, byte[]>? file = null)
    {
        int height = Tallest(limits, width, colorType, interlaced);
        long made = (long)width * height * Made(colorType);
        long decoded = Math.Max(made, HostileFiles.StoredLength(width, height, colorType, 8, interlaced));
        True((long)width * height <= limits.MaxPixels && decoded <= limits.MaxDecodedSize, $"{kind}: the picture is within the limits");
        True((long)width * (height + 1) > limits.MaxPixels || decoded + 5L * width + 8 > limits.MaxDecodedSize, $"{kind}: and one more row would not be: {width:N0} by {height:N0}, {decoded:N0} bytes");

        byte[] png = file?.Invoke(width, height) ?? HostileFiles.PngOfOneRowRepeated(width, height, colorType, interlaced, values, new Random(28));
        // (At an eighth of the limits an interlaced picture has seven first rows in fewer rows.)
        True(png.Length < decoded / (LongRun.Quick ? 40 : 100), $"{kind}: the file is small for what it holds: {png.Length:N0} bytes");
        // The code is made ready before it is timed.
        _ = PdfImage.FromBytes(HostileFiles.PngOfOneRowRepeated(64, 64, colorType, interlaced, values, new Random(1)));

        using var process = Process.GetCurrentProcess();
        long setBefore = process.WorkingSet64;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        var image = PdfImage.FromBytes(png, limits);
        double seconds = watch.Elapsed.TotalSeconds;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        process.Refresh();
        long peak = process.PeakWorkingSet64;

        // What the image holds: the data of its PDF objects. No copy is made to look at it.
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawImage(image, 0, 0, 100, 100);
        var stored = (PdfStream)doc.Pages[^1].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
        long data = stored.RawData.Length + ((stored.Dictionary.Get("SMask") as PdfStream)?.RawData.Length ?? 0);
        long kept = Kept(stored.RawData) + (stored.Dictionary.Get("SMask") is PdfStream mask ? Kept(mask.RawData) : 0);

        if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report)
            File.AppendAllText(report,
                $"{kind}\t{width} x {height}\tfile {png.Length:N0}\tdecoded {decoded:N0}\tin the PDF {data:N0}\tkept {kept:N0}\t{seconds:F2} s\tallocated {allocated:N0}\t" +
                $"working set {setBefore:N0} before, {peak:N0} at its peak\n");

        Equal((width, height), (image.PixelWidth, image.PixelHeight), $"{kind}: the size of the picture");
        True(data >= made * leastOfTheSamples, $"{kind}: the picture is one that compresses to {leastOfTheSamples:P0} of its samples or more: {data:N0} bytes for {made:N0}");
        // The file is counted because FromBytes makes a copy of it; and for a picture whose colours may be compressed with its
        // file's filters, the rows that the first pass takes for the trial of that (NUXPDF-123), which are a part of what a
        // picture that does not compress may hold, and come on top for one that is held to less than that.
        long mayAllocate = (long)(limits.MaxDecodedSize * mostOfTheLimit) + png.Length + (mostOfTheLimit < 1.25 && colorType is 4 or 6 && !interlaced ? PngReader.SampleLength : 0);
        True(allocated <= mayAllocate, $"{kind}: loading allocated {allocated:N0} bytes, and may allocate {mayAllocate:N0}: {mostOfTheLimit} times the limit on decoded bytes, the file, and the rows of a trial");
        True(kept <= CompressedBytes.Most(made) + 2 * CompressedBytes.HeldBack + 64, $"{kind}: the image keeps {kept:N0} bytes for {made:N0} samples");
        InTime(seconds <= mostSeconds, $"{kind}: loaded in {seconds:F1} s, and may take {mostSeconds} s");
    }

    /// <summary>How long the array is that holds this data.</summary>
    private static long Kept(ReadOnlyMemory<byte> data) => MemoryMarshal.TryGetArray(data, out var array) ? array.Array!.Length : data.Length;

    // ---- the pictures that take the most memory, at the limits of the library ----

    [Fact]
    public static void AnInterlacedPaletteImageOfNoiseAtTheLimits() =>
        // The 256 colours of a palette come again and again, so such a picture compresses a little. Interlaced:
        // one that is not has gone into the PDF with its own data since NUXPDF-68, and is among the pictures below.
        // Microsoft's zlib leaves it at more than 0.7 of its samples, the zlib 1.3 of Ubuntu at a little more than half.
        Costs("palette interlaced, noise", 12_909, 3, true, 256, AtTheDefault, mostSeconds: Seconds(90), leastOfTheSamples: PinnedCompression.Matches ? 0.7 : 0.5);

    // ---- pictures whose own data goes into the PDF (NUXPDF-68), always at the default limits: nothing in them is slow any more ----

    /// <summary>
    /// What compressing a quarter of the default limit as noise, at the quick level, costs this thread: a measure that
    /// moves with the machine. Before NUXPDF-68 each of these pictures cost four times that at the least, and 159 MB.
    /// </summary>
    private static double AQuarterAsNoise()
    {
        byte[] noise = new byte[PdfImageOptions.Default.MaxDecodedSize / 4];
        new Random(68).NextBytes(noise);
        return ThreadCpu.Cost(() => HostileFiles.Zlib(noise, PngReader.QuickLevel)).Seconds;
    }

    /// <summary>The PDF object of an image. Its data is not copied or decoded.</summary>
    private static PdfStream StreamOf(PdfImage image)
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawImage(image, 0, 0, 100, 100);
        return (PdfStream)doc.Pages[^1].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
    }

    /// <summary>Loads a file at the default limits and holds the cost against its length: twice the file and 256 KB, and less time than <see cref="AQuarterAsNoise"/>.</summary>
    private static (PdfImage? Image, Exception? Thrown) AtTheCostOfTheFile(string what, byte[] png, double quarter)
    {
        PdfImage? image = null;
        Exception? thrown = null;
        var (seconds, allocated) = ThreadCpu.Cost(() => thrown = Record.Exception(() => image = PdfImage.FromBytes(png)));
        if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report)
            File.AppendAllText(report, $"{what}\tfile {png.Length:N0}\t{seconds:F3} s\tallocated {allocated:N0}\ta quarter as noise {quarter:F3} s\t{thrown?.Message}\n");
        True(thrown is null or PdfNotSupportedException, $"{what}: loaded, or refused as documented: {thrown}");
        True(allocated <= 2L * png.Length + 256 * 1024, $"{what}: {allocated:N0} bytes allocated for a file of {png.Length:N0}");
        True(seconds < quarter, $"{what}: {seconds:F2} s of processor time, and compressing a quarter of the limit as noise takes {quarter:F2} s");
        return (image, thrown);
    }

    [Fact]
    public static void TheWorstPicturesOfNuxpdf28And85CostWhatTheirFilesAreLong()
    {
        // The pictures that took the most memory and the most time before: noise, noise of four values (which was
        // compressed twice), and the rows of NUXPDF-85 the compressor is slow on, in colour and in grey. Their own
        // data goes into the PDF. If rows are ever compressed again here, both bounds fail.
        var limits = PdfImageOptions.Default;
        byte[] slow = HostileFiles.RowOfFewPlaces(38_727, 300, new Random(28));
        double quarter = AQuarterAsNoise();
        foreach (var (what, png) in new (string, byte[])[]
        {
            ("RGB, noise", HostileFiles.PngOfOneRowRepeated(12_909, Tallest(limits, 12_909, 2, false), 2, false, 256, new Random(28))),
            ("RGB, four values", HostileFiles.PngOfOneRowRepeated(12_909, Tallest(limits, 12_909, 2, false), 2, false, 4, new Random(28))),
            ("grey, noise", HostileFiles.PngOfOneRowRepeated(38_727, Tallest(limits, 38_727, 0, false), 0, false, 256, new Random(28))),
            // With a palette: counted as three bytes a pixel, as it was, so as many pixels as RGB has.
            ("palette, noise", HostileFiles.PngOfOneRowRepeated(12_909, Tallest(limits, 12_909, 3, false), 3, false, 256, new Random(28))),
            ("the picture of NUXPDF-85", HostileFiles.PngOfRows(12_909, 3_465, 2, slow, _ => true)),
            ("the picture of NUXPDF-85 in grey", HostileFiles.PngOfRows(38_727, 2_582, 0, slow, _ => true)),
        })
        {
            var (image, thrown) = AtTheCostOfTheFile(what, png, quarter);
            True(thrown is null && png.Length < 200_000, $"{what}: a file of {png.Length:N0} bytes is loaded: {thrown?.Message}");
            True((long)image!.PixelWidth * image.PixelHeight * (what.Contains("grey") ? 1 : 3) > 99_000_000, $"{what}: {image.PixelWidth:N0} by {image.PixelHeight:N0} pixels are as many as the limits allow");
            var stored = StreamOf(image);
            True(stored.Dictionary.GetDict("DecodeParms")?.GetInt("Predictor") == 15 && stored.RawData.Span.SequenceEqual(HostileFiles.DataOf(png)), $"{what}: the PDF holds the file's own data");
        }
    }

    /// <summary>
    /// An RGB picture as a small file: <paramref name="noisy"/> rows of noise, every other row "the same as the one
    /// above", in data chunks of 300,000 bytes, with one thing not in order; "nothing" for a file that is.
    /// </summary>
    internal static byte[] Faulty(int width, int height, int noisy, string fault)
    {
        var random = new Random(68);
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            byte[] row = new byte[width * 3 + 1];
            for (int y = 0; y < height - (fault == "a row too few" ? 1 : 0); y++)
            {
                if (y < noisy) random.NextBytes(row.AsSpan(1));
                else Array.Clear(row);
                row[0] = (byte)(fault == "a filter there is not" && y == height - 2 ? 5 : y < noisy ? 0 : 2);
                z.Write(row);
            }
            if (fault == "a byte too many") z.WriteByte(0);
        }
        byte[] data = compressed.ToArray();
        if (fault == "bytes after the end") data = [.. data, 1, 2, 3];
        if (fault == "a wrong sum of the rows") data[^1] ^= 1;
        if (fault == "a sum cut off") data = data[..^1];
        byte[] png = HostileFiles.Png(width, height, 2, 8, false, data, dataChunk: 300_000);
        // The file ends with the checksum of its last data chunk and the twelve bytes of the chunk that ends it.
        if (fault == "a wrong checksum of a chunk") png[^13] ^= 1;
        return fault == "a dictionary asked for" ? HostileFiles.AskingForADictionary(png) : png;
    }

    [Fact]
    public static void APictureThatIsNotInOrderIsReadAsItWasBeforeAndOneThatIsCostsItsFile()
    {
        // 23 rows of noise and 3,442 that repeat the last of them: a megabyte, 128 MB when decoded. In order, it is
        // loaded with its own data, at the cost of the file.
        double quarter = AQuarterAsNoise();
        var (sound, none) = AtTheCostOfTheFile("in order", Faulty(12_909, 3_465, 23, "nothing"), quarter);
        True(none is null && StreamOf(sound!).Dictionary.GetDict("DecodeParms") is not null, $"a file that is in order is loaded with its own data: {none?.Message}");

        // With anything out of order a picture is read as it was before NUXPDF-68, whatever its size: no picture
        // that was loaded is refused, and only data that is cut short was refused. Its own data does not go into
        // the PDF. A picture of 36 KB, and one of 21 MB, which is more than is ever compressed here by choice.
        foreach (var (width, height, noisy) in new[] { (300, 40, 3), (5_000, 1_400, 10) })
        {
            byte[] samples = HostileImageTests.Stored(PdfImage.FromBytes(Faulty(width, height, noisy, "nothing"))).Samples;
            foreach (string fault in new[] { "a row too few", "a byte too many", "a filter there is not", "bytes after the end", "a wrong sum of the rows", "a sum cut off", "a wrong checksum of a chunk", "a dictionary asked for" })
            {
                var read = Record.Exception(() =>
                {
                    var stored = HostileImageTests.Stored(PdfImage.FromBytes(Faulty(width, height, noisy, fault)));
                    True(stored.Dictionary.Get("DecodeParms") is null, $"{fault}, {width}: the file's own data does not go into the PDF");
                    True(fault == "a filter there is not" || stored.Samples.SequenceEqual(samples), $"{fault}, {width}: the pixels are those of the file that is in order");
                });
                // (Rows with a wrong sum after them were read when they came out of the inflater in one piece, and
                // refused as cut short when the sum was met in a later piece: so they are still.)
                bool refused = fault == "a row too few" || (fault == "a wrong sum of the rows" && width == 5_000);
                True(refused ? read is PdfNotSupportedException && read.Message.StartsWith("PNG image data is truncated") : read is null, $"{fault}, {width}: {read}");
            }
        }
    }

    [Fact]
    public static void APictureThatIsNotInOrderCostsWhatItCostBefore()
    {
        // The picture of NUXPDF-85 at 16 MB, which the compressor is slow on, with one byte after the end of its
        // data: the checking pass comes to its end before it finds that. It is then compressed once, as it was
        // before NUXPDF-68, and not once in the checking pass and again after it: the compressor is given every
        // row once, and the time and the memory are those of compressing the rows once, and a little.
        byte[] row = HostileFiles.RowOfFewPlaces(38_727, 300, new Random(28));
        var chunks = HostileFiles.Chunks(HostileFiles.PngOfRows(12_909, 433, 2, row, _ => true));
        int at = chunks.FindIndex(chunk => chunk.Type == "IDAT");
        chunks[at] = ("IDAT", [.. chunks[at].Data, 0]);
        byte[] png = HostileFiles.Png(chunks);
        PngReader.Picture? picture = null;
        var (seconds, allocated) = ThreadCpu.Cost(() => picture = PngReader.Read(png, PdfImageOptions.Default));
        byte[] rows = ImageWorkTests.Inflated(picture!.Pixels.ToArray());
        double once = ThreadCpu.Cost(() => HostileFiles.Zlib(rows, PngReader.QuickLevel)).Seconds;
        if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report)
            File.AppendAllText(report, $"16 MB not in order\tfile {png.Length:N0}\t{seconds:F3} s\tallocated {allocated:N0}\tcompressing its rows once {once:F3} s\n");
        True(!picture!.Own && picture.PixelsHow.Given == picture.PixelsHow.Samples, $"every row is given to the compressor once: {picture.PixelsHow}");
        True(allocated <= rows.Length * 5L / 4 + (1 << 20), $"{allocated:N0} bytes allocated for rows of {rows.Length:N0}: what holds them compressed, and no more");
        InTime(seconds <= once * 1.5 + 0.1, $"{seconds:F2} s of processor time, and compressing the rows once takes {once:F2} s");
    }

    /// <summary>A picture like a screenshot: flat areas, and lines of "text" of a few colours, as rows of RGB without filter bytes.</summary>
    private static byte[] LikeAScreenshot(int width, int height)
    {
        var random = new Random(68);
        byte[] rows = new byte[width * 3 * height];
        Array.Fill(rows, (byte)250);
        for (int line = 0; line < height / 12; line++)
            for (int x = 20; x < width - 20; x++)
            {
                if (random.Next(3) == 0) continue;
                byte ink = (byte)(random.Next(4) * 40);
                for (int y = line * 12 + 2; y < line * 12 + 9; y++)
                    if (random.Next(2) == 0) rows.AsSpan((y * width + x) * 3, 3).Fill(ink);
            }
        return rows;
    }

    /// <summary>A PNG of RGB rows, or of rows of bytes that name the colours of a palette, each with the filter byte "none", compressed at a level of the platform.</summary>
    private static byte[] RgbPng(int width, int height, byte[] rows, CompressionLevel level, byte[]? palette = null, int dataChunk = int.MaxValue)
    {
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, level, leaveOpen: true))
            for (int y = 0, row = rows.Length / height; y < height; y++)
            {
                z.WriteByte(0);
                z.Write(rows, y * row, row);
            }
        return HostileFiles.Png(width, height, palette is null ? 2 : 3, 8, false, compressed.ToArray(), palette, dataChunk: dataChunk);
    }

    /// <summary>
    /// Rows of bytes that name the colours of a palette, without filter bytes: a picture like a screenshot (flat, with
    /// lines of "text" in four colours), a dithered one (a slope of 16 colours, each pixel the one below or the one
    /// above by chance), or noise of 256 colours.
    /// </summary>
    internal static byte[] Indices(string kind, int width, int height)
    {
        var random = new Random(68);
        byte[] rows = new byte[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                rows[y * width + x] = kind switch
                {
                    "noise" => (byte)random.Next(256),
                    "dithered" => (byte)Math.Min(15, (x + y) * 15.0 / (width + height) + random.NextDouble()),
                    _ => y % 12 is >= 2 and < 9 && x > 20 && x < width - 20 && random.Next(3) == 0 ? (byte)(1 + random.Next(4)) : (byte)0,
                };
        return rows;
    }

    [Fact]
    public static void APalettePictureIsKeptOrReadAsItWasBeforeAndNeverCompressedHereAsItsRows()
    {
        // Pictures with a palette, each as files that are not compressed, or compressed at the quickest, the usual
        // and the closest level, in one data chunk or in several. Each is read as it was before NUXPDF-68, at
        // what that cost in memory, and keeps its own data where that, with the colours it names, takes less
        // room than what was made of it here: so none takes more room than it did. What is compressed here is
        // the picture as before, byte for byte, never its rows.
        Equal((1_032, 160, 16_384), (PngReader.MostExpansion, PngReader.IndexedTakes, PngReader.IndexedFrom));
        byte[] palette = new byte[768], grey = Enumerable.Repeat((byte)77, 768).ToArray();
        new Random(68).NextBytes(palette);
        var pictures = new List<(string What, byte[] Png, byte[] Palette, int Top)>();
        // Runs of four colours, which a file compresses to less than an eighth; noise, of just over a megabyte of
        // rows, under a palette of one colour, which as colours is next to nothing.
        byte[] runs = new byte[1_500 * 1_000];
        for (int i = 0; i < runs.Length; i++) runs[i] = (byte)((i % 1_500 / 7 + i / 1_500 / 5) % 4);
        pictures.Add(("runs", RgbPng(1_500, 1_000, runs, CompressionLevel.Optimal, palette), palette, 3));
        pictures.Add(("noise under one colour", RgbPng(1_100, 1_000, Indices("noise", 1_100, 1_000), CompressionLevel.Optimal, grey), grey, 255));
        foreach (var (width, height) in new[] { (640, 360), (1_920, 1_080) })
            foreach (string kind in new[] { "screenshot", "dithered", "noise" })
                foreach (var level in new[] { CompressionLevel.NoCompression, CompressionLevel.Fastest, CompressionLevel.Optimal, CompressionLevel.SmallestSize }.Take(width == 640 ? 4 : 3))
                {
                    byte[] rows = Indices(kind, width, height);
                    pictures.Add(($"{kind}, {width}, {level}", RgbPng(width, height, rows, level, palette), palette, rows.Max()));
                    if (width == 640 && level == CompressionLevel.Optimal) pictures.Add(($"{kind}, {width}, in chunks", RgbPng(width, height, rows, level, palette, 8_192), palette, rows.Max()));
                }
        int kept = 0;
        foreach (var (name, png, colours, top) in pictures)
        {
            byte[] data = HostileFiles.DataOf(png);
            PngReader.Picture? picture = null, before = null;
            long was = ThreadCpu.Cost(() => before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true)).Bytes;
            long now = ThreadCpu.Cost(() => picture = PngReader.Read(png, PdfImageOptions.Default)).Bytes;
            string what = $"{name}: {picture!.Pixels.Length:N0} bytes in the PDF, {before!.Pixels.Length:N0} before, {data.Length:N0} in the file";
            if (picture.Own)
            {
                kept++;
                True(picture.Bits == 8 && picture.Pixels.Span.SequenceEqual(data) && picture.Palette.AsSpan().SequenceEqual(colours.AsSpan(0, (top + 1) * 3)), what + ": the file's own data, and a palette that ends with the last colour named");
                True(data.Length + 6 * (top + 1) + 160 < before.Pixels.Length && picture.PixelsHow == before.PixelsHow, what + ": kept because it takes less, after it was read as before");
            }
            else True(picture.Palette is null && picture.Bits == 8 && picture.Pixels.Span.SequenceEqual(before.Pixels.Span), what + ": as before, byte for byte");
            True(picture.Own == (data.Length + 6 * (top + 1) + 160 < before.Pixels.Length), what + ": the form that takes less room");
            True(now <= was * 11 / 10, $"{what}: {now:N0} bytes allocated, and {was:N0} before");
            if (png.Length < 1_000_000) True(HostileImageTests.Stored(PdfImage.FromBytes(png)).Samples.SequenceEqual(ImageWorkTests.Inflated(before.Pixels.ToArray())), what + ": and the picture shows its pixels");
        }
        True(!PinnedCompression.Matches || kept >= 12 && kept <= pictures.Count - 8, $"sanity: {kept} of the {pictures.Count} pictures keep their own data");

        // A row with a filter there is not: the data is not in order, and the picture is as before, whatever its own data would save.
        using var odd = new MemoryStream();
        using (var z = new ZLibStream(odd, CompressionLevel.Optimal, leaveOpen: true))
            for (int y = 0; y < 300; y++) z.Write([(byte)(y == 7 ? 5 : 0), .. Indices("noise", 300, 1)]);
        byte[] faulty = HostileFiles.Png(300, 300, 3, 8, false, odd.ToArray(), palette);
        var (read, asBefore) = (PngReader.Read(faulty, PdfImageOptions.Default), PngReader.Read(faulty, PdfImageOptions.Default, asBefore: true));
        True(!read.Own && odd.Length + 1_696 < asBefore.Pixels.Length && read.Pixels.Span.SequenceEqual(asBefore.Pixels.Span), $"a filter there is not: {odd.Length:N0} bytes in the file, {read.Pixels.Length:N0} in the PDF");
    }

    [Fact]
    public static void APalettePictureThatCanOnlyBeShorterAsItIsIsNotTurnedIntoColours()
    {
        // Compressed data cannot expand to more than 1,032 times its length, so three bytes a pixel cannot be
        // compressed to less than a 1,032nd of them. A picture whose own data, with a colour for every value a
        // sample can have and the 160 bytes of saying so, is no longer than that, can only be the shorter as it
        // is: it is checked and taken, and nothing of it is compressed. Longer, or not in order, and it is read
        // as it was before.
        byte[] palette = new byte[768], flat;
        new Random(68).NextBytes(palette);
        // The data is made longer with blocks of nothing, five bytes each, before its first block: so a height
        // is looked for at which it can be made exactly as long as the most that is taken so.
        int side = 2_000, height = side, most;
        do
        {
            height++;
            flat = HostileFiles.Zlib(new byte[height * (side + 1)], 9);
            most = 3 * side * height / 1_032 - 1_536 - 160;
        }
        while ((most - flat.Length) % 5 != 0);
        True(flat.Length + 5 < most, $"the picture of one colour takes {flat.Length:N0} bytes, and {most:N0} is the most");
        foreach (int length in new[] { most, most + 5 })
            foreach (bool inOrder in new[] { true, false })
            {
                byte[] data = [.. flat[..2], .. Enumerable.Repeat(new byte[] { 0, 0, 0, 255, 255 }, (length - flat.Length) / 5).SelectMany(block => block), .. flat[2..]];
                byte[] png = HostileFiles.Png(side, height, 3, 8, false, inOrder ? data : [.. data, 0], palette);
                PngReader.Picture? picture = null, before = null;
                var was = ThreadCpu.Cost(() => before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true));
                var now = ThreadCpu.Cost(() => picture = PngReader.Read(png, PdfImageOptions.Default));
                // Once in many runs of the whole suite, two buffers of 98,352 bytes together were counted for a reading that
                // takes them in no other run. What a picture allocates too much it allocates every time: the least of three counts.
                for (int again = 0; again < 2 && now.Bytes > was.Bytes * 11 / 10; again++)
                    now.Bytes = Math.Min(now.Bytes, ThreadCpu.Cost(() => PngReader.Read(png, PdfImageOptions.Default)).Bytes);
                string what = $"{length:N0} bytes{(inOrder ? "" : ", and one after them")}: {picture!.Pixels.Length:N0} in the PDF, {before!.Pixels.Length:N0} before, {picture.PixelsHow}";
                if (!inOrder) True(!picture.Own && picture.Pixels.Span.SequenceEqual(before.Pixels.Span), what + ": as before");
                else True(picture.Own && picture.Pixels.Span.SequenceEqual(data) && (length == most
                    ? picture.Palette.AsSpan().SequenceEqual(palette) && picture.PixelsHow.Given == 0
                    : picture.Palette.AsSpan().SequenceEqual(palette.AsSpan(0, 3)) && picture.PixelsHow == before.PixelsHow), what + ": its own data, unseen with every colour, or after it was read as before with the one it names");
                True(picture.Pixels.Length + (picture.Own ? 1_696 : 0) <= before.Pixels.Length && now.Bytes <= was.Bytes * 11 / 10, $"{what}: never more room, and {now.Bytes:N0} bytes allocated for {was.Bytes:N0}");
            }
    }

    [Fact]
    public static void APalettePictureCostsNoMoreThanATenthMoreThanItDidBefore()
    {
        // What reading a picture with a palette adds to what it cost before NUXPDF-68, in processor and in memory: a tenth
        // at most, for the pictures where it is most beside the rest. Pictures of up to 147 pixels a side are compressed
        // once, which makes reading them cheap: they are read as before, and those just larger may keep their own data. A picture of a few colours close to each other takes the longest to
        // expand for what is then compressed: to expand it twice, as it was at first, cost an eighth more. Rows of one colour are the
        // cheapest of all, so whatever is done for every byte or pixel shows there. And files made to cost: much data
        // that expands to nothing, and rows that are slow to undo under a palette of one colour. And the smallest rows and
        // chunks that are looked at, in data that is not compressed, where the looking is the most beside the reading.
        // The pictures come to 1.00 to 1.05 as a rule; on a busy machine a measurement can come to 1.09. So one that is over
        // the bound is made again, up to four times: what a picture costs too much it costs every time. But not after two
        // minutes in all, so that the test ends in time on any machine.
        byte[] colours = new byte[768], grey = Enumerable.Repeat((byte)77, 768).ToArray(), noise = new byte[1_200], empty = new byte[1_201];
        var random = new Random(68);
        random.NextBytes(colours);
        byte[] Near(int side) => Enumerable.Range(0, side * side).Select(i => (byte)Math.Clamp((i % side + i / side) * 255 / (2 * side) + random.Next(-2, 3), 0, 255)).ToArray();
        empty[0] = 4;
        using var slow = new MemoryStream();
        for (int y = 0; y < 1_000; y++)
        {
            if (y is < 100 or >= 240) { slow.Write(empty); continue; }
            random.NextBytes(noise);
            slow.Write([0, .. noise]);
        }
        byte[] noisy = HostileFiles.Zlib([.. Enumerable.Range(0, 150).SelectMany(_ => { byte[] row = new byte[151]; random.NextBytes(row); row[0] = 0; return row; })]);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var (name, png, own) in new[]
        {
            ("near colours, 128", RgbPng(128, 128, Near(128), CompressionLevel.Optimal, colours), false),
            ("near colours, 148", RgbPng(148, 148, Near(148), CompressionLevel.Optimal, colours), true),
            ("near colours, 260", RgbPng(260, 260, Near(260), CompressionLevel.Optimal, colours), true),
            ("noise, 150", RgbPng(150, 150, Indices("noise", 150, 150), CompressionLevel.Optimal, colours), true),
            ("noise, 500", RgbPng(500, 500, Indices("noise", 500, 500), CompressionLevel.Optimal, colours), true),
            ("one colour, 148", RgbPng(148, 148, new byte[148 * 148], CompressionLevel.Optimal, colours), true),
            ("one colour, 4 bits, 182", HostileFiles.PngOfZeros(182, 182, 3, 4, palette: colours[..48]), true),
            ("rows of 64 bytes", RgbPng(64, 342, new byte[64 * 342], CompressionLevel.Optimal, colours), true),
            ("rows of 64 bytes, not compressed, in chunks of 512", RgbPng(64, 342, new byte[64 * 342], CompressionLevel.NoCompression, colours, 512), false),
            ("rows of 33 bytes, not compressed, in chunks of 40", RgbPng(33, 486, new byte[33 * 486], CompressionLevel.NoCompression, colours, 40), false),
            ("noise after 4,000 empty blocks", HostileFiles.Png(150, 150, 3, 8, false, [.. noisy[..2], .. Enumerable.Repeat(new byte[] { 0, 0, 0, 255, 255 }, 4_000).SelectMany(block => block), .. noisy[2..]], colours), true),
            ("slow to undo, one colour", HostileFiles.Png(1_200, 1_000, 3, 8, false, HostileFiles.Zlib(slow.ToArray()), grey), false),
        })
        {
            PngReader.Picture? picture = null;
            double ratio = double.MaxValue;
            int measured = 0;
            for (; ratio > 1.10 && measured < 5 && (measured == 0 || clock.Elapsed.TotalSeconds < 120); measured++)
                ratio = Math.Min(ratio, ThreadCpu.Ratio(() => picture = PngReader.Read(png, PdfImageOptions.Default), () => PngReader.Read(png, PdfImageOptions.Default, asBefore: true)));
            long was = ThreadCpu.Cost(() => PngReader.Read(png, PdfImageOptions.Default, asBefore: true)).Bytes, now = ThreadCpu.Cost(() => PngReader.Read(png, PdfImageOptions.Default)).Bytes;
            string what = $"{name}, a file of {png.Length:N0} bytes: {ratio:F3} times the processor of before (measured {measured} times), {now:N0} bytes allocated and {was:N0} before";
            if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report) File.AppendAllText(report, what + "\n");
            True(picture!.Own == own || !PinnedCompression.Matches, what + ": the form that takes less room");
            True(now <= was * 11 / 10, what + ": the memory");
            InTime(ratio <= 1.10, what + ": the processor");
        }
    }

    [Fact]
    public static void HowOftenWorkIsRepeatedToMeasureItDoesNotDependOnHowFineTheClockIs()
    {
        // The clock of a thread on Windows goes in steps of a sixty-fourth of a second. Work of a few milliseconds took no
        // time by it, and was repeated a thousand times: three quarters of an hour for the pictures above. Here the clocks
        // are made up, so that this is seen on any system: they go on as the work is done, finely or in such steps.
        foreach (double once in new[] { 0.000_002, 0.000_1, 0.002, 0.004, 0.5 })
            foreach (double from in new[] { 0, 0.005, 0.0156 })
            {
                double time = from;
                int fine = ThreadCpu.Times(() => time += once, 0.003, () => time);
                Equal((int)Math.Clamp(0.003 / once + 0.001, 1, 1_000), fine, $"{once} seconds, a fine clock");
                time = from;
                int coarse = ThreadCpu.Times(() => time += once, 0.003, () => Math.Floor(time * 64) / 64);
                True(coarse >= 1 && coarse * once <= Math.Max(once, 2 / 64.0), $"{once} seconds, a clock in steps: {coarse} times");
                True(time - from < 0.4 + 4 * once, $"{once} seconds, a clock in steps: {time - from} seconds to find out");
            }
        Equal(1_000, ThreadCpu.Times(() => { }, 0.003, () => 0), "a clock that stands still");

        // And the whole of a measurement ends: of work so slow that 41 pairs would take 8 seconds, eleven.
        int runs = 0;
        void Slow()
        {
            runs++;
            long end = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency / 10;
            while (System.Diagnostics.Stopwatch.GetTimestamp() < end) { }
        }
        double ratio = ThreadCpu.Ratio(Slow, Slow, most: 0.5);
        // (24 runs to have the code compiled, 3 to see how long one takes, 22 in pairs.)
        True(runs == 49 && ratio is > 0.2 and < 5, $"{runs} runs of slow work, a ratio of {ratio:F3}");
    }

    [Fact]
    public static void NoSmallPalettePictureTakesMoreRoomInThePdfThanItDidBefore()
    {
        // Sides of 1 to 512 pixels, every depth, palettes of 2 to 256 colours in the file, samples that name 2
        // colours or every colour the depth has (more than the palette has, or fewer), flat, in runs or noise. Each
        // is put into a PDF, and into the same PDF with the picture as it was before NUXPDF-68. The first is never
        // the larger, and both show the same pixels. (The guide says so. How it is in a protected file, and at the edge: PalettePictureTests.)
        var random = new Random(68);
        byte[] every = new byte[768];
        random.NextBytes(every);
        long worst = long.MinValue, kept = 0, pictures = 0;
        foreach (int side in new[] { 1, 2, 3, 5, 8, 13, 16, 24, 32, 48, 64, 100, 128, 200, 256, 512 })
            foreach (int depth in new[] { 1, 2, 4, 8 })
                foreach (int colours in new[] { 2, 3, 16, 17, 256 })
                    foreach (int named in new[] { 2, 1 << depth }.Distinct())
                        foreach (string kind in new[] { "flat", "runs", "noise" })
                        {
                            int row = (side * depth + 7) / 8;
                            byte[] rows = new byte[side * (row + 1)];
                            for (int y = 0; y < side; y++)
                                for (int x = 0; x < side; x++)
                                {
                                    int sample = kind == "flat" ? named - 1 : kind == "runs" ? (x / 7 + y / 5) % named : random.Next(named);
                                    rows[y * (row + 1) + 1 + x * depth / 8] |= (byte)(sample << (8 - depth - x * depth % 8));
                                }
                            byte[] png = HostileFiles.Png(side, side, 3, depth, false, HostileFiles.Zlib(rows, 9), every[..(colours * 3)]);
                            var before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
                            var image = PdfImage.FromBytes(png);
                            var doc = new PdfDocument();
                            doc.AddPage(new PageSize(Math.Max(3, side), Math.Max(3, side))).Graphics.DrawImage(image, 0, 0, side, side);
                            long now = doc.ToArray().Length;
                            var stream = (PdfStream)doc.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
                            if (stream.Dictionary.Get("ColorSpace") is PdfArray) kept++;
                            stream.RawData = before.Pixels;
                            stream.Dictionary.Set("ColorSpace", "DeviceRGB");
                            stream.Dictionary.Set("BitsPerComponent", 8L);
                            stream.Dictionary.Remove("DecodeParms");
                            long was = doc.ToArray().Length;
                            string what = $"{side} by {side}, {depth} bits, {colours} colours in the file, {named} named, {kind}";
                            True(now <= was, $"{what}: {now:N0} bytes of PDF, and {was:N0} before");
                            True(HostileImageTests.Stored(image).Samples.SequenceEqual(ImageWorkTests.Inflated(before.Pixels.ToArray())), what + ": the pixels of before");
                            worst = Math.Max(worst, now - was);
                            pictures++;
                        }
        True(kept * 10 >= pictures && worst == 0, $"sanity: {kept} of {pictures} pictures are held with their palette, and the rest are as they were ({worst})");
    }

    [Fact]
    public static void SlowRowsUnderAPaletteOfOneColourCostWhatTheyCostBefore()
    {
        // Rows the compressor is slow on, 16 MB of them in a file of 33 KB, as the samples of a picture whose
        // palette has one colour 256 times: as colours they are flat, and were quick to compress before NUXPDF-68.
        // They are never compressed as rows, which took two and a half times the time, and 33 MB where it took
        // 0.6. Here the file is so short that the picture can only be shorter as it is: it is checked and taken.
        const int width = 12_909, height = (16 << 20) / (width + 1);
        byte[] palette = Enumerable.Repeat((byte)77, 768).ToArray(), same = new byte[width + 1];
        same[0] = 2;
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write([0, .. HostileFiles.RowOfFewPlaces(width, 300, new Random(28))]);
            for (int y = 1; y < height; y++) z.Write(same);
        }
        byte[] png = HostileFiles.Png(width, height, 3, 8, false, compressed.ToArray(), palette);
        _ = PngReader.Read(HostileFiles.PngOfZeros(64, 64, 3, 8, palette: palette), PdfImageOptions.Default);
        PngReader.Picture? picture = null, before = null;
        var was = ThreadCpu.Cost(() => before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true));
        var now = ThreadCpu.Cost(() => picture = PngReader.Read(png, PdfImageOptions.Default));
        if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report)
            File.AppendAllText(report, $"slow rows, palette of one colour\tfile {png.Length:N0}\t{now.Seconds:F3} s, {was.Seconds:F3} s before\tallocated {now.Bytes:N0}, {was.Bytes:N0} before\n");
        True(png.Length < 40_000 && picture!.Pixels.Length <= before!.Pixels.Length, $"a file of {png.Length:N0} bytes, {picture!.Pixels.Length:N0} in the PDF");
        True(now.Bytes <= was.Bytes * 11 / 10, $"{now.Bytes:N0} bytes allocated, and {was.Bytes:N0} before");
        InTime(now.Seconds <= was.Seconds * 1.25 + 0.05, $"{now.Seconds:F2} s of processor time, and {was.Seconds:F2} s before");
    }

    [Fact]
    public static void APictureItsFileCompressedPoorlyIsCompressedHereAndAPhotoIsNot()
    {
        Equal((256 * 1024, 9), (PngReader.SampleLength, PngReader.SampleWinsAtTenths));
        // A screenshot of 640 by 360 that its file does not compress at all, or compresses at the quickest level:
        // more than an eighth of its rows, so only its first rows say that compressing it here pays. It comes out
        // as it did before NUXPDF-68, which is what its rows compress to here, and not at the length of its file.
        byte[] screen = LikeAScreenshot(640, 360);
        long first = HostileFiles.Zlib(screen, PngReader.LevelOfFirstPass(screen.Length)).Length;
        int again = PngReader.LevelOfSecondPass(screen.Length, first);
        long before = again == 0 ? first : HostileFiles.Zlib(screen, again).Length;
        foreach (var level in new[] { CompressionLevel.NoCompression, CompressionLevel.Fastest })
        {
            byte[] png = RgbPng(640, 360, screen, level);
            var picture = PngReader.Read(png, PdfImageOptions.Default);
            if (PinnedCompression.Matches) True(HostileFiles.DataOf(png).Length * 8L > screen.Length, $"{level}: the file is more than an eighth of its rows");
            True(picture.Pixels.Length <= before && picture.PixelsHow.Given >= screen.Length, $"{level}: {picture.Pixels.Length:N0} bytes in the PDF, {before:N0} before, for a file of {png.Length:N0}");
            True(ImageWorkTests.Inflated(picture.Pixels.ToArray()).SequenceEqual(screen) == !picture.Own, $"{level}: the rows, compressed here");
        }

        // Noise that is smooth from left to right, as a photo is: filtered by "the pixel to the left" it compresses
        // and without its filters it does not, so its first rows say to leave it, and nothing more is compressed.
        var random = new Random(68);
        byte[] photo = new byte[640 * 3 * 360];
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            byte[] filtered = new byte[1 + 640 * 3];
            filtered[0] = 1;
            for (int y = 0; y < 360; y++)
            {
                for (int i = 0; i < 640 * 3; i++)
                {
                    filtered[1 + i] = (byte)(random.Next(5) - 2);
                    photo[y * 640 * 3 + i] = (byte)(filtered[1 + i] + (i >= 3 ? photo[y * 640 * 3 + i - 3] : 0));
                }
                z.Write(filtered);
            }
        }
        byte[] photoPng = HostileFiles.Png(640, 360, 2, 8, false, compressed.ToArray());
        var kept = PngReader.Read(photoPng, PdfImageOptions.Default);
        True(kept.Own && kept.PixelsHow.Given == 0 && kept.Pixels.Span.SequenceEqual(HostileFiles.DataOf(photoPng)), $"a photo keeps its own data, and none of it is compressed again: {kept.PixelsHow}");
        True(HostileImageTests.Stored(PdfImage.FromBytes(photoPng)).Samples.SequenceEqual(photo), "and shows its pixels");
        PinnedCompression.Require(); // for the size of the screenshot's file, passed over with another compressor
    }

    [Fact]
    public static void AnotherReaderPaintsPalettePicturesAsTheirPixels()
    {
        // The three pictures at 320 by 180, a point for a pixel: the first from a file that is not compressed, so
        // that its rows are compressed here, the others with their files' own data. PDFBox paints each pixel in
        // the colour the file's palette has for it. (Skipped without PDFBox.)
        byte[] palette = new byte[768];
        new Random(68).NextBytes(palette);
        foreach (var (kind, level) in new[] { ("screenshot", CompressionLevel.NoCompression), ("dithered", CompressionLevel.Optimal), ("noise", CompressionLevel.Optimal) })
        {
            byte[] rows = Indices(kind, 320, 180);
            var doc = new PdfDocument();
            doc.AddPage(new PageSize(320, 180)).Graphics.DrawImage(PdfImage.FromBytes(RgbPng(320, 180, rows, level, palette)), 0, 0, 320, 180);
            True(kind == "screenshot" || doc.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve() is PdfStream { Dictionary: var d } && d.Get("ColorSpace") is PdfArray, kind + ": held with its palette");
            var painted = IndependentReader.Render(TestOutput.Record(doc.ToArray()));
            Equal((320, 180), (painted.Width, painted.Height), kind + ": a pixel for a point");
            for (int i = 0; i < rows.Length; i++)
                if ((palette[rows[i] * 3], palette[rows[i] * 3 + 1], palette[rows[i] * 3 + 2]) != painted.Pixel(i % 320, i / 320))
                    Assert.Fail($"{kind}: pixel {i} is colour {rows[i]} of the palette, and PDFBox paints {painted.Pixel(i % 320, i / 320)}");
        }
    }

    /// <summary>
    /// An RGB picture whose compressed data is padded: rows as <paramref name="row"/> gives them, filter byte first,
    /// compressed thoroughly, with <paramref name="atStart"/> empty blocks of five bytes each spread over the first
    /// rows (260,000 bytes of them) and <paramref name="later"/> spread over the rest. An empty block holds no
    /// byte of the picture, so the data stays in order and is as long as its sender likes.
    /// </summary>
    private static byte[] Padded(int width, int height, Func<int, byte[]> row, int atStart, int later)
    {
        int rowLength = width * 3 + 1, first = Math.Min(height - 1, 260_000 / rowLength + 1);
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            for (int y = 0; y < height; y++)
            {
                byte[] bytes = row(y);
                int pieces = y < first ? atStart / first + (y < atStart % first ? 1 : 0) : later / (height - first) + (y - first < later % (height - first) ? 1 : 0);
                for (int piece = 0; piece < pieces; piece++)
                {
                    z.Write(bytes, (int)((long)rowLength * piece / pieces), (int)((long)rowLength * (piece + 1) / pieces) - (int)((long)rowLength * piece / pieces));
                    z.Flush();
                }
                if (pieces == 0) z.Write(bytes);
            }
        return HostileFiles.Png(width, height, 2, 8, false, compressed.ToArray());
    }

    /// <summary>
    /// Two files of one picture with padding that differs by one empty block: the first with compressed data of a
    /// 32nd of the rows or a little more, the second of a little less; or with another part of the rows than a 32nd.
    /// </summary>
    private static (byte[] Paid, byte[] NotPaid) AtTheEdgeOf32Times(Func<int, byte[]> padded, long stored, int times = 32)
    {
        long Data(byte[] png) => HostileFiles.DataOf(png).Length;
        long none = Data(padded(0)), some = Data(padded(10_000));
        double each = (some - none) / 10_000.0;
        int blocks = (int)((stored / (double)times - none) / each);
        var made = new Dictionary<int, byte[]>();
        for (int tried = 0; tried < 60; tried++)
        {
            if (!made.TryGetValue(blocks, out byte[]? png)) made[blocks] = png = padded(blocks);
            long short_ = (stored + times - 1) / times - Data(png);
            // Far off: a step of what is missing. Close: a block at a time, until the two sides of the edge are both made.
            if (Math.Abs(short_) > 4 * each) { blocks += (int)(short_ / each); continue; }
            bool paid = short_ <= 0;
            if (made.TryGetValue(paid ? blocks - 1 : blocks + 1, out byte[]? other) && Data(other) * times >= stored != paid)
                return paid ? (png, other) : (other, png);
            blocks += paid ? -1 : 1;
        }
        throw new InvalidOperationException("no two files at the edge were made");
    }

    /// <summary>What rows come to compressed as the library compresses samples: once, and again when that says so.</summary>
    private static long AsBefore(byte[] rows)
    {
        long first = HostileFiles.Zlib(rows, PngReader.LevelOfFirstPass(rows.Length)).Length;
        int again = PngReader.LevelOfSecondPass(rows.Length, first);
        return again == 0 ? first : HostileFiles.Zlib(rows, again).Length;
    }

    [Fact]
    public static void ALargePictureIsCompressedHereOnlyWhenItsFileIsLongEnoughToHavePaidForIt()
    {
        Equal(32, PngReader.RowsForAByteOfFile);
        // A screenshot of 3840 by 2160 that its file compresses at the quickest level: 24.9 MB of rows, more than
        // is compressed here unasked, and the file is more than a 32nd of them. Its first rows say that compressing
        // it here pays, and it comes out as it did before NUXPDF-68, not at the length of its file.
        byte[] screen = LikeAScreenshot(3_840, 2_160);
        byte[] quick = RgbPng(3_840, 2_160, screen, CompressionLevel.Fastest);
        long file = HostileFiles.DataOf(quick).Length, before = AsBefore(screen);
        var picture = PngReader.Read(quick, PdfImageOptions.Default);
        True(file * 32 >= screen.Length && file * 8 < screen.Length * 3L, $"the file, {file:N0} bytes, is more than a 32nd of its rows");
        True(!picture.Own && picture.Pixels.Length <= before * 102 / 100 && (picture.Pixels.Length * 2 < file || !PinnedCompression.Matches), $"{picture.Pixels.Length:N0} bytes in the PDF, {before:N0} before, for a file of {file:N0}");

        // 2,400 rows of 7,201 bytes, 17.3 MB, each flat but for 40 bytes: thoroughly compressed, and padded to a
        // 32nd of the rows, or one empty block less. The padding makes the first rows long in the file, so they
        // say "compress it here" both times; only the first file is long enough for that to be done.
        var random = new Random(68);
        byte[][] rows = new byte[2_400][];
        for (int y = 0; y < rows.Length; y++)
        {
            rows[y] = new byte[7_201];
            Array.Fill(rows[y], (byte)250, 1, 7_200);
            random.NextBytes(rows[y].AsSpan(1 + random.Next(7_000), 40));
        }
        long stored = 2_400 * 7_201L, unpadded = HostileFiles.DataOf(Padded(2_400, 2_400, y => rows[y], 0, 0)).Length;
        var (inside, outside) = AtTheEdgeOf32Times(blocks => Padded(2_400, 2_400, y => rows[y], Math.Min(blocks, 20_000), Math.Max(0, blocks - 20_000)), stored);
        long paid = HostileFiles.DataOf(inside).Length, notPaid = HostileFiles.DataOf(outside).Length;
        True(paid * 32 >= stored && notPaid * 32 < stored && paid - notPaid < 40, $"files of {paid:N0} and {notPaid:N0} bytes for rows of {stored:N0}");
        var (repacked, kept) = (PngReader.Read(inside, PdfImageOptions.Default), PngReader.Read(outside, PdfImageOptions.Default));
        True(!repacked.Own && repacked.PixelsHow.Given >= 2_400 * 7_200L && repacked.Pixels.Length < unpadded * 2, $"rows of 32 times the file: compressed here: {repacked.PixelsHow}");
        True(kept.Own && kept.PixelsHow.Given == 0 && kept.Pixels.Span.SequenceEqual(HostileFiles.DataOf(outside)), $"rows of a little more than 32 times the file: its own data, unseen: {kept.PixelsHow}");
        PinnedCompression.Require(); // for the size of the screenshot's file, passed over with another compressor
    }

    [Fact]
    public static void TheMostAMegabyteCanHaveCompressedHereIs32MegabytesAtWhatThatCostBefore()
    {
        // The rows of NUXPDF-85, which the compressor is slow on and which do not compress: 826 of them, 32 MB, the
        // first as it is and every other "the same as the row above", so that they are a few kilobytes compressed.
        // Padded to a megabyte, a 32nd of the rows, and with flat rows in the three places the trial looks at, two
        // rows each, so that it says "compress it here": the most compressing a file of a megabyte can ask for. It is then
        // read as it was before NUXPDF-68: every row is given to the compressor once, and the time and the memory
        // are those of that.
        byte[] slow = HostileFiles.RowOfFewPlaces(38_727, 300, new Random(28));
        byte[] firstRow = [0, .. slow], same = new byte[38_728];
        same[0] = 2;
        const int height = 826;
        long stored = height * 38_728L;
        byte[] flat = new byte[38_728];
        byte[] Row(int y) => y is < 2 or 412 or 413 or >= height - 2 ? flat : y is 2 or 414 ? firstRow : same;
        var (png, less) = AtTheEdgeOf32Times(blocks => Padded(12_909, height, Row, Math.Min(blocks, 40_000), Math.Max(0, blocks - 40_000)), stored);
        long file = HostileFiles.DataOf(png).Length;
        True(file * 32 >= stored && file < 1_050_000 && stored > 30_000_000, $"a file of {file:N0} bytes for rows of {stored:N0}");
        PngReader.Picture? picture = null;
        var (seconds, allocated) = ThreadCpu.Cost(() => picture = PngReader.Read(png, PdfImageOptions.Default));
        // (The rows do not compress, so the file's own data is the shorter, and is what is kept.)
        byte[] rows = HostileImageTests.Stored(PdfImage.FromBytes(png)).Samples;
        double once = ThreadCpu.Cost(() => HostileFiles.Zlib(rows, PngReader.QuickLevel)).Seconds;
        if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report)
        {
            File.AppendAllText(report, $"a megabyte that asks for 32 MB\tfile {png.Length:N0}\t{seconds:F3} s\tallocated {allocated:N0}\tcompressing its rows once {once:F3} s\n");
            File.WriteAllBytes(report + ".a-megabyte-for-32.png", png);
        }
        True(picture!.Own && picture.PixelsHow.Given == picture.PixelsHow.Samples && rows.Length == height * 38_727L, $"every row is given to the compressor once: {picture.PixelsHow}");
        True(allocated <= rows.Length * 5L / 4 + (2 << 20), $"{allocated:N0} bytes allocated for rows of {rows.Length:N0}: what holds them compressed, and no more");
        // One block of padding less, and the file has not paid: its own data, at the cost of the file.
        True(HostileFiles.DataOf(less).Length * 32 < stored, "a file of less than a 32nd of its rows");
        var (image, thrown) = AtTheCostOfTheFile("a megabyte that asks for more than it paid for", less, AQuarterAsNoise());
        True(thrown is null && StreamOf(image!).Dictionary.GetDict("DecodeParms") is not null, $"is loaded with its own data: {thrown?.Message}");
        InTime(seconds <= once * 1.5 + 0.1, $"{seconds:F2} s of processor time, and compressing the rows once takes {once:F2} s");
    }

    /// <summary>The same picture with compressed data that says of itself that it was compressed at the quickest setting (78 01).</summary>
    private static byte[] SayingQuick(byte[] png, int width, int height)
    {
        byte[] data = HostileFiles.DataOf(png);
        data[1] = 0x01;
        return HostileFiles.Png(width, height, 2, 8, false, data);
    }

    [Fact]
    public static void AFileThatSaysItWasCompressedQuicklyBuysAtMost128BytesOfCompressingForEachOfItsOwn()
    {
        Equal((128, 4), (PngReader.RowsForAByteOfQuickFile, PngReader.Places));
        // The rows of NUXPDF-85 again, 32 MB of them, in a file padded to a 128th of the rows, 250 KB, or one empty block
        // less. The padding lies in the first rows, which are flat, and the places of the second trial lie where the file's
        // bytes are: so it says "compress it here", which is done only for the file that is long enough, and only when it
        // says that it was compressed quickly. Then every row is given to the compressor once, at the time and the memory of that:
        // what a picture of this size with a transparency channel costs whatever its file says or is long.
        byte[] slow = HostileFiles.RowOfFewPlaces(38_727, 300, new Random(28));
        byte[] firstRow = [0, .. slow], same = new byte[38_728], flat = new byte[38_728];
        same[0] = 2;
        const int width = 12_909, height = 826;
        long stored = height * 38_728L;
        byte[] Row(int y) => y < 8 ? flat : y == 8 ? firstRow : same;
        var (usual, usualLess) = AtTheEdgeOf32Times(blocks => Padded(width, height, Row, blocks, 0), stored, 128);
        byte[] png = SayingQuick(usual, width, height), less = SayingQuick(usualLess, width, height);
        long file = HostileFiles.DataOf(png).Length;
        True(file * 128 >= stored && file * 127 < stored && HostileFiles.DataOf(less).Length * 128 < stored, $"a file of {file:N0} bytes for rows of {stored:N0}, and one of {HostileFiles.DataOf(less).Length:N0}");
        PngReader.Picture? picture = null;
        var (seconds, allocated) = ThreadCpu.Cost(() => picture = PngReader.Read(png, PdfImageOptions.Default));
        byte[] rows = HostileImageTests.Stored(PdfImage.FromBytes(png)).Samples;
        double once = ThreadCpu.Cost(() => HostileFiles.Zlib(rows, PngReader.QuickLevel)).Seconds;
        if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report)
            File.AppendAllText(report, $"a quarter of a megabyte that says quick and asks for 32 MB\tfile {png.Length:N0}\t{seconds:F3} s\tallocated {allocated:N0}\tcompressing its rows once {once:F3} s\n");
        // (The rows do not compress, so the file's own data is the shorter, and is what is kept.)
        True(picture!.Own && picture.PixelsHow.Given == picture.PixelsHow.Samples && rows.Length == height * 38_727L, $"every row is given to the compressor once: {picture.PixelsHow}");
        True(allocated <= rows.Length * 5L / 4 + (2 << 20), $"{allocated:N0} bytes allocated for rows of {rows.Length:N0}: what holds them compressed, and no more");
        // One block of padding less, or the same file saying "usual": its own data, at the cost of the file.
        double quarter = AQuarterAsNoise();
        foreach (var (what, kept) in new[] { ("a file that says quick and is less than a 128th of its rows", less), ("a file of a 128th of its rows that says usual", usual) })
        {
            var read = PngReader.Read(kept, PdfImageOptions.Default);
            True(read.Own && read.PixelsHow.Given == 0 && read.Pixels.Span.SequenceEqual(HostileFiles.DataOf(kept)), $"{what}: its own data, and nothing compressed here: {read.PixelsHow}");
            var (image, thrown) = AtTheCostOfTheFile(what, kept, quarter);
            True(thrown is null && StreamOf(image!).Dictionary.GetDict("DecodeParms") is not null, $"{what} is loaded with its own data: {thrown?.Message}");
        }
        InTime(seconds <= once * 1.5 + 0.1, $"{seconds:F2} s of processor time, and compressing the rows once takes {once:F2} s");
    }

    [Fact]
    public static void AFileCannotShowTheTrialGoodRowsFirstAndBeKeptForThem()
    {
        // A screenshot of 1920 by 1080 whose file leaves it uncompressed, with something first that a look at the
        // first rows alone would keep the file for: rows of noise, or rows the file compressed as well as can be.
        // The trial looks in three places, and each comes out within a tenth of what it was before NUXPDF-68.
        byte[] screen = LikeAScreenshot(1_920, 1_080), noisy = [.. screen];
        new Random(68).NextBytes(noisy.AsSpan(0, 300 * 5_760));
        foreach (var (what, rows, good) in new[] { ("noise first", noisy, 0), ("the first rows compressed well", screen, 300 * 5_761) })
        {
            byte[] filtered = new byte[1_080 * 5_761];
            for (int y = 0; y < 1_080; y++) rows.AsSpan(y * 5_760, 5_760).CopyTo(filtered.AsSpan(y * 5_761 + 1));
            using var data = new MemoryStream();
            data.Write([0x78, 0x9C]);
            using (var z = new DeflateStream(data, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                z.Write(filtered, 0, good);
                z.Flush();
                long kept = data.Length;
                z.Dispose();
                data.SetLength(kept);
            }
            uint a = 1, b = 0;
            foreach (byte value in filtered) { a = (a + value) % 65_521; b = (b + a) % 65_521; }
            for (int at = good; at < filtered.Length; at += 65_535)
            {
                int length = Math.Min(65_535, filtered.Length - at);
                data.Write([(byte)(at + length == filtered.Length ? 1 : 0), (byte)length, (byte)(length >> 8), (byte)~length, (byte)(~length >> 8)]);
                data.Write(filtered, at, length);
            }
            data.Write([(byte)(b >> 8), (byte)b, (byte)(a >> 8), (byte)a]);
            var picture = PngReader.Read(HostileFiles.Png(1_920, 1_080, 2, 8, false, data.ToArray()), PdfImageOptions.Default);
            long before = AsBefore(rows);
            True(ImageWorkTests.Inflated(picture.Pixels.ToArray()).SequenceEqual(rows) && picture.Pixels.Length <= before * 11 / 10 && data.Length > before * 2,
                $"{what}: {picture.Pixels.Length:N0} bytes in the PDF, {before:N0} before, for a file of {data.Length:N0}");
        }
    }

    [Fact]
    public static void CompressedDataThatSaysLessOfItsWindowThanItUsesIsGivenATrueStart()
    {
        // The first byte of compressed data says how far back it may point: 0x78 for 32 KB, 0x08 for 256 bytes.
        // Rows of noise, 400 KB (up to 256 KB would be compressed here), the last four the same, so that the data points 4,999 bytes back, behind a start that says
        // 256: the inflater here takes it, and a strict one may not. The PDF gets the same data with the start of
        // data that may point 32 KB back.
        byte[] all = new byte[80 * 4_999];
        new Random(68).NextBytes(all);
        for (int y = 0; y < 80; y++) all[y * 4_999] = 0;
        for (int y = 77; y < 80; y++) all.AsSpan(76 * 4_999, 4_999).CopyTo(all.AsSpan(y * 4_999));
        byte[] data = HostileFiles.Zlib(all);
        Equal(0x78, (int)data[0]);
        foreach (int level in new[] { 0x00, 0x40, 0x80, 0xC0 })
        {
            byte[] lying = [.. data];
            lying[0] = 0x08;
            lying[1] = (byte)(level + (31 - (0x0800 + level) % 31) % 31);
            var picture = PngReader.Read(HostileFiles.Png(1_666, 80, 2, 8, false, lying, dataChunk: 3_000), PdfImageOptions.Default);
            byte[] written = picture.Pixels.ToArray();
            True(picture.Own && written[0] == 0x78 && (written[1] & 0xC0) == level && (written[1] & 0x20) == 0 && (written[0] << 8 | written[1]) % 31 == 0,
                $"the start is that of data with a window of 32 KB: {written[0]:X2} {written[1]:X2}");
            True(written.AsSpan(2).SequenceEqual(data.AsSpan(2)) && written.Length == data.Length, "and the rest is the file's data");
            using var inflater = new ZLibStream(new MemoryStream(written), CompressionMode.Decompress);
            using var rows = new MemoryStream();
            inflater.CopyTo(rows);
            True(rows.ToArray().SequenceEqual(all), "which a reader expands to the rows");
        }
        // A start that is not one of compressed data at all: read as before, which is without those two bytes.
        byte[] wrong = [.. data];
        wrong[1] ^= 1;
        var asBefore = PngReader.Read(HostileFiles.Png(1_666, 80, 2, 8, false, wrong), PdfImageOptions.Default);
        True(!asBefore.Own && asBefore.PixelsHow.Given >= 80 * 4_998, $"a start with a wrong check is read as it was: {asBefore.PixelsHow}");
    }

    [Fact]
    public static void ATransparentColourCostsItsOpacityAndNoMore()
    {
        // Grey noise of two values, one of them transparent, as large as the limits allow: its rows and a byte of
        // opacity for each pixel. The rows are the file's own data. The opacity is made and compressed here, as it
        // was, and is what such a picture still costs: noise of two values, an eighth of its length compressed.
        var limits = AtTheDefault;
        int height = (int)(limits.MaxDecodedSize / (2 * 38_727));
        var chunks = HostileFiles.Chunks(HostileFiles.PngOfOneRowRepeated(38_727, height, 0, false, 2, new Random(28)));
        chunks.Insert(1, ("tRNS", [0, 0]));
        byte[] png = HostileFiles.Png(chunks);
        True(Record.Exception(() => PdfImage.FromBytes(png, new PdfImageOptions { MaxDecodedSize = 2L * 38_727 * height - 1 })) is PdfNotSupportedException, "counted as its rows and its opacity");
        PdfImage? image = null;
        var (seconds, allocated) = ThreadCpu.Cost(() => image = PdfImage.FromBytes(png, limits));
        var stored = StreamOf(image!);
        long opacity = ((PdfStream)stored.Dictionary.Get("SMask")!).RawData.Length;
        if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report)
            File.AppendAllText(report, $"grey with a transparent colour\t38727 x {height}\tfile {png.Length:N0}\topacity {opacity:N0}\t{seconds:F2} s\tallocated {allocated:N0}\n");
        True(stored.RawData.Span.SequenceEqual(HostileFiles.DataOf(png)), "the rows are the file's own data");
        True(opacity > 38_727L * height / 9, $"the opacity is one that compresses to an eighth: {opacity:N0} bytes");
        True(allocated <= limits.MaxDecodedSize + png.Length, $"loading allocated {allocated:N0} bytes: no more than the limit on decoded bytes, and the file");
        InTime(seconds <= Seconds(90), $"loaded in {seconds:F1} s of processor time");
    }

    [Fact]
    public static void OnlyASmallPictureWhoseFileIsASmallPartOfItIsAlsoCompressedHere()
    {
        // A change of one of these changes files NuxPdf writes, and what a hostile picture can cost.
        Equal((16L * 1024 * 1024, 8), (PngReader.BoundedUpTo, PngReader.OwnPart));
        static long Given(byte[] png) => PngReader.Read(png, PdfImageOptions.Default).PixelsHow.Given;
        // Rows of 16 MB exactly, and one row more.
        Equal(2 * 4096L * 4095, Given(HostileFiles.PngOfZeros(4095, 4096, 0, 8)), "16,777,216 bytes of rows of zeros: compressed here too, twice");
        Equal(0L, Given(HostileFiles.PngOfZeros(4095, 4097, 0, 8)), "16,781,312 bytes of rows: the file's own data, unseen");
        // 800 rows of 1,000 bytes with 97 or 103 rows of noise: a file of a little less, or more, than an eighth of them.
        Equal(2 * 800 * 999L, Given(Faulty(333, 800, 97, "nothing")), "a file of under an eighth of its rows: compressed here too, twice");
        Equal(0L, Given(Faulty(333, 800, 103, "nothing")), "a file of over an eighth of its rows: its own data, unseen");
    }

    [Fact]
    public static void AnImageWithTransparencyOfNoiseAtTheLimits()
    {
        // Its file holds one row of noise and says of every other "the same as the row above". The colours go into the PDF with
        // those filters since NUXPDF-123, which leaves next to nothing of them; the opacity, a quarter of the samples, is noise as before.
        PinnedCompression.Require(); // Whether the filters are taken, and so what the picture comes to, is a matter of the compressor.
        Costs("RGBA, noise", 33_000, 6, false, 256, AtTheDefault, mostSeconds: Seconds(90), leastOfTheSamples: 0.25);
    }

    [Fact]
    public static void AnInterlacedImageOfNoiseAtTheLimits() => Costs("RGBA interlaced, noise", 33_000, 6, true, 256, AtTheDefault, mostSeconds: Seconds(90));

    // ---- a picture that is compressed twice ----

    [Fact]
    public static void AnImageThatIsCompressedTwiceAtTheLimits() =>
        // It compresses to under three eighths, so it is compressed twice (NUXPDF-85): what is allocated is
        // three times what it compresses to, the pieces of each pass and the array of the second.
        // (With transparency: such a picture in colour alone has gone into the PDF with its own data since NUXPDF-68.)
        Costs("RGBA, four values", 33_000, 6, false, 4, AtTheDefault, mostSeconds: Seconds(90), mostOfTheLimit: 1.0, leastOfTheSamples: 0.25);

    // ---- and under the limits the guide shows for pictures from strangers ----

    [Fact]
    public static void CostlyImagesUnderLimitsForStrangers()
    {
        // (The colours of the first and the third go into the PDF with the file's filters, as "the same as the row above": what is left is the opacity.)
        Costs("for strangers: RGBA, noise", 33_000, 6, false, 256, ForStrangers, mostSeconds: 30, leastOfTheSamples: 0.25);
        Costs("for strangers: RGBA, four values", 33_000, 6, false, 4, ForStrangers, mostSeconds: 30, mostOfTheLimit: 1.0, leastOfTheSamples: 0.25);
        // The slowest pictures: rows the thorough level is slow on in every row (the ticket's), and in as much of
        // the picture as still lets it be compressed again (the design's). The second lets go of a first result
        // that was gathered into an array as long as noise would have needed, and allocates that twice.
        Costs("for strangers: RGBA, few places", 33_000, 6, false, 0, ForStrangers, mostSeconds: 30, leastOfTheSamples: 0.2, file: FewPlaces(1));
        Costs("for strangers: RGBA, few places in 36 % of the rows", 33_000, 6, false, 0, ForStrangers, mostSeconds: 30, mostOfTheLimit: 2.4, leastOfTheSamples: 0.3, file: FewPlaces(0.36));
    }

    [Fact]
    public static void ASmallerImageOfNoiseTakesMemoryInProportion()
    {
        // The bound of one and a quarter times the decoded size holds for a picture of any size, with two
        // megabytes more: the pieces that are worked in do not shrink with the picture below a megabyte.
        foreach (long size in new[] { 40_000, 300_000, Megabyte, 2 * Megabyte + 5, 3 * Megabyte, 5 * Megabyte, 16 * Megabyte }.Take(LongRun.Cases(7)))
            foreach (int colorType in new[] { 2, 6 })
            {
                var limits = new PdfImageOptions { MaxDecodedSize = size };
                int width = (int)Math.Min(33_000, size / 5);
                int height = Tallest(limits, width, colorType, false);
                byte[] png = HostileFiles.PngOfOneRowRepeated(width, height, colorType, false, 256, new Random(28));
                long before = GC.GetAllocatedBytesForCurrentThread();
                var image = PdfImage.FromBytes(png, limits);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                long decoded = HostileFiles.StoredLength(width, height, colorType, 8, false);
                if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report)
                    File.AppendAllText(report, $"noise of {size:N0} bytes, colour type {colorType}\t{width} x {height}\tfile {png.Length:N0}\tdecoded {decoded:N0}\tallocated {allocated:N0}\t{(double)(allocated - png.Length) / decoded:F3} times\n");
                True(allocated <= decoded + decoded / 4 + 2 * Megabyte + png.Length, $"{width} by {image.PixelHeight}, {decoded:N0} bytes decoded: loading allocated {allocated:N0}");
            }
    }

    // ---- how the compressed data is held ----

    /// <summary>
    /// Gives the holder what a compressor would write for a picture of this many samples, a piece at a time.
    /// </summary>
    /// <param name="ratio">What part of its length a piece compresses to, by how far into the picture it is (0 to 1).</param>
    /// <param name="mayHold">What the holder is told it may hold; when null, one and a quarter times the samples.</param>
    private static (CompressedBytes Sink, byte[] Written, ReadOnlyMemory<byte> Result) Fill(long samples, Func<double, double> ratio, int seed = 28, long? mayHold = null)
    {
        var random = new Random(seed);
        var sink = new CompressedBytes(samples, mayHold ?? samples + samples / 4);
        using var written = new MemoryStream();
        byte[] piece = new byte[1 << 17];
        for (long left = samples; left > 0;)
        {
            int given = (int)Math.Min(1 << 16, left);
            int made = (int)Math.Ceiling(given * ratio(1 - (double)left / samples));
            left -= given;
            random.NextBytes(piece.AsSpan(0, made));
            written.Write(piece, 0, made);
            // A compressor writes what it has in pieces of a few thousand bytes.
            for (int at = 0; at < made; at += 8192) sink.Write(piece, at, Math.Min(8192, made - at));
            sink.StillToCome(left);
            // The bound can be passed by what was written since it was last looked at, in pieces that are full or not.
            True(sink.MostHeld <= sink.MayHold + 2 * made + CompressedBytes.FirstPiece || ratio(0) > 1.01,
                $"with {left:N0} samples to come, {sink.MostHeld:N0} bytes have been held, and {sink.MayHold:N0} may be");
        }
        var result = sink.Finish();
        True(result.Span.SequenceEqual(written.GetBuffer().AsSpan(0, (int)written.Length)), "the data is what was written");
        return (sink, written.ToArray(), result);
    }

    [Fact]
    public static void CompressedDataIsHeldInNoMoreThanItIsAllowed()
    {
        const long samples = 8_000_000;
        Equal(8_000_000L + 3_906 + 64, CompressedBytes.Most(samples), "the most that eight million bytes can compress to");
        long most = CompressedBytes.Most(samples) + CompressedBytes.HeldBack;
        long slack = 3 << 16;

        // Data that does not compress: gathered into one array after a fifth, and written into it from then on.
        var (sink, written, result) = Fill(samples, _ => 1.0003);
        Equal(10_000_000L, sink.MayHold, "what may be held: what was asked for");
        True(sink.InOnePiece, "noise ends in one array");
        True(sink.MostHeld <= sink.MayHold + slack && sink.MostHeld > most, $"noise: {sink.MostHeld:N0} bytes held at the most, {sink.MayHold:N0} may be");
        True(Kept(result) <= most && Kept(result) < written.Length + 2 * CompressedBytes.HeldBack, $"noise: an array of {Kept(result):N0} bytes for {written.Length:N0}");

        // Data that compresses to a little more than half or less stays in pieces and is copied once: twice
        // its length at the most, into an array of its length.
        foreach (double ratio in new[] { 0.001, 0.05, 0.285, 0.55 })
        {
            (sink, written, result) = Fill(samples, _ => ratio);
            True(!sink.InOnePiece, $"data that compresses to {ratio:P1} stays in pieces");
            Equal((long)written.Length, Kept(result), $"{ratio:P1}: the array is as long as the data");
            True(sink.MostHeld <= 2L * written.Length + Math.Min(written.Length, CompressedBytes.LongestPiece) + CompressedBytes.FirstPiece,
                $"{ratio:P1}: {sink.MostHeld:N0} bytes held at the most for {written.Length:N0}");
            True(sink.MostHeld <= sink.MayHold + slack, $"{ratio:P1}: within what may be held");
        }

        // Between the two, the array is longer than the data: by a quarter at the most for a picture of this
        // size, where the pieces that are counted before they are needed weigh something.
        foreach (double ratio in new[] { 0.65, 0.7, 0.75, 0.8, 0.9 })
        {
            (sink, written, result) = Fill(samples, _ => ratio);
            True(sink.InOnePiece, $"data that compresses to {ratio:P0} ends in one array");
            True(sink.MostHeld <= sink.MayHold + slack, $"{ratio:P0}: {sink.MostHeld:N0} bytes held at the most, {sink.MayHold:N0} may be");
            True(Kept(result) <= written.Length * 1.25, $"{ratio:P0}: an array of {Kept(result):N0} bytes for {written.Length:N0}");
        }
        // By a sixth at the worst for a large picture, which is at 73 %.
        (sink, written, result) = Fill(64_000_000, _ => 0.73);
        True(sink.MostHeld <= sink.MayHold + slack, $"73 % of 64 million: {sink.MostHeld:N0} bytes held at the most, {sink.MayHold:N0} may be");
        True(Kept(result) > written.Length * 1.15 && Kept(result) < written.Length * 1.18, $"73 % of 64 million: an array of {Kept(result):N0} bytes for {written.Length:N0}");

        // The worst for what is kept: noise for the first quarter and nothing after it. The array is as long
        // as the data could have become, which is what a picture of noise keeps.
        (sink, written, result) = Fill(samples, at => at < 0.27 ? 1.0003 : 0.001);
        True(sink.InOnePiece && sink.MostHeld <= sink.MayHold + slack, $"noise, then nothing: {sink.MostHeld:N0} bytes held at the most");
        True(Kept(result) <= most && Kept(result) > 3L * written.Length, $"noise, then nothing: an array of {Kept(result):N0} bytes for {written.Length:N0}");
        // And the other way round: nothing, then noise. It never comes to more than can be copied at the end.
        (sink, written, result) = Fill(samples, at => at < 0.5 ? 0.001 : 1.0003);
        True(!sink.InOnePiece && sink.MostHeld <= sink.MayHold + slack, $"nothing, then noise: {sink.MostHeld:N0} bytes held at the most");
        Equal((long)written.Length, Kept(result), "nothing, then noise: the array is as long as the data");

        // When less may be held than the data can come to, the bound is what such data needs whatever is
        // done: an array of the most it can be, and a quarter of a megabyte in pieces before that.
        (sink, written, result) = Fill(samples, _ => 1.0003, mayHold: 1000);
        Equal(most + CompressedBytes.Spare, sink.MayHold, "the least that may be held");
        True(sink.InOnePiece && sink.MostHeld <= sink.MayHold + slack, $"noise with nothing to spare: {sink.MostHeld:N0} bytes held at the most");
        (sink, written, result) = Fill(samples, _ => 0.01, mayHold: -5_000_000);
        True(!sink.InOnePiece && Kept(result) == written.Length, "and data that stays small is not put into an array of eight million for that");
    }

    [Fact]
    public static void CompressedDataOfAnyLengthComesOutAsItWentIn()
    {
        // Small pictures of noise: an array of the length of the data, or one that is no more than an eighth longer.
        foreach (long samples in new long[] { 1, 2, 100, 4000, 4096, 5000, 70_000, 300_000, 600_000, 900_000, 1_500_000, 3_000_000 })
        {
            var (sink, written, result) = Fill(samples, _ => 1.0003, seed: (int)samples);
            long most = CompressedBytes.Most(samples) + CompressedBytes.HeldBack;
            True(sink.MostHeld <= Math.Max(sink.MayHold, CompressedBytes.SmallArray + written.Length) + (3 << 16), $"{samples} samples: {sink.MostHeld:N0} bytes held at the most");
            True(Kept(result) <= written.Length + (written.Length >> 3), $"{samples} samples: an array of {Kept(result):N0} bytes for {written.Length:N0}");
            if (samples < 200_000) Equal((long)written.Length, Kept(result), $"{samples} samples: the array is as long as the data");
        }
        Equal(65L, CompressedBytes.Most(1), "the most that one byte can compress to");

        // Ratios that change from piece to piece, drawn at random, with bounds drawn at random.
        var random = new Random(2028);
        for (int i = 0; i < 300; i++)
        {
            long samples = 1 + (long)(Math.Pow(random.NextDouble(), 3) * 3_000_000);
            double[] ratios = Enumerable.Range(0, 8).Select(_ => random.Next(3) == 0 ? 1.0003 : Math.Pow(random.NextDouble(), 2)).ToArray();
            long mayHold = (long)(samples * (0.5 + random.NextDouble()));
            var (sink, written, result) = Fill(samples, at => ratios[Math.Min(7, (int)(at * 8))], seed: i, mayHold: mayHold);
            Equal(written.Length, result.Length, $"picture {i}: the length of the data");
            True(Kept(result) <= CompressedBytes.Most(samples) + CompressedBytes.HeldBack, $"picture {i}: an array of {Kept(result):N0} bytes for {samples:N0} samples");
        }

        // A compressor that writes more than any does: the result is right all the same.
        var (_, more, all) = Fill(3_000_000, _ => 1.3);
        Equal(more.Length, all.Length, "more than what went in");
    }
}

using System.IO.Compression;
using NuxPdf;
using NuxPdf.Imaging;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Grey and colour PNG pictures without a palette (NUXPDF-99): one that is compressed here is not expanded a second
/// time to check data that is then not used, so it costs what it cost before NUXPDF-68; and a small one takes no more room than before.
/// </summary>
public static class PlainPngCostTests
{
    /// <summary>RGB samples, or grey ones, as a scan has them (dark marks on a ground that is not quite even), a photo (a slope with a little noise), a screenshot (flat) or noise.</summary>
    private static byte[] Samples(string kind, int width, int height, int channels, int seed = 99)
    {
        var random = new Random(seed);
        byte[] samples = new byte[width * height * channels];
        for (int i = 0; i < samples.Length; i++)
        {
            int x = i / channels % width, y = i / channels / width;
            bool ink = x % 9 < 5 && y % 14 < 9 && (x / 9 * 7_919 + y / 14 * 104_729) % 5 == 0;
            samples[i] = (byte)(kind switch
            {
                "scan" => ink ? 30 + random.Next(12) : 247 + random.Next(9),
                "photo" => Math.Clamp(128 + 100 * Math.Sin(x / 97.0 + i % channels) * Math.Cos(y / 71.0) + random.Next(-3, 4), 0, 255),
                "screenshot" => ink ? 20 : 245,
                _ => random.Next(256),
            });
        }
        return samples;
    }

    /// <summary>The rows as a PNG file stores them, all with one filter: 0 for none, or 1 for the pixel to the left.</summary>
    private static byte[] Rows(byte[] samples, int height, int filter, int bytesPerPixel)
    {
        int length = samples.Length / height;
        byte[] rows = new byte[samples.Length + height];
        for (int y = 0; y < height; y++)
        {
            rows[y * (length + 1)] = (byte)filter;
            for (int i = 0; i < length; i++)
                rows[y * (length + 1) + 1 + i] = (byte)(samples[y * length + i] - (filter == 1 && i >= bytesPerPixel ? samples[y * length + i - bytesPerPixel] : 0));
        }
        return rows;
    }

    private static byte[] Png(int width, int height, int channels, byte[] data) => HostileFiles.Png(width, height, channels == 3 ? 2 : 0, 8, false, data, dataChunk: 8_192);

    private static byte[] Unfiltered(PngReader.Picture picture, int channels)
    {
        byte[] rows = ImageWorkTests.Inflated(picture.Pixels.ToArray());
        if (!picture.Own) return rows;
        int length = picture.Width * channels;
        byte[] samples = new byte[length * picture.Height], row = new byte[length], above = new byte[length];
        for (int y = 0; y < picture.Height; y++)
        {
            rows.AsSpan(y * (length + 1) + 1, length).CopyTo(row);
            Undo(row, above, rows[y * (length + 1)], channels);
            row.CopyTo(samples, y * length);
            row.CopyTo(above, 0);
        }
        return samples;
    }

    /// <summary>The filters of the PNG specification, written out a byte at a time.</summary>
    private static void Undo(byte[] row, byte[] above, int filter, int bytesPerPixel)
    {
        for (int i = 0; i < row.Length; i++)
        {
            int a = i < bytesPerPixel ? 0 : row[i - bytesPerPixel], b = above[i], c = i < bytesPerPixel ? 0 : above[i - bytesPerPixel], p = a + b - c;
            int nearest = Math.Abs(p - a) <= Math.Abs(p - b) && Math.Abs(p - a) <= Math.Abs(p - c) ? a : Math.Abs(p - b) <= Math.Abs(p - c) ? b : c;
            row[i] += (byte)(filter switch { 1 => a, 2 => b, 3 => (a + b) / 2, 4 => nearest, _ => 0 });
        }
    }

    [Fact]
    public static void APictureThatIsCompressedHereCostsNoMoreThanItDidBefore()
    {
        // Files with no compression, and small ones and logos with any. Before NUXPDF-99 each was expanded and checked first, a part or all
        // of it was compressed to see whether that pays, and then it was read once more: up to 2.5 times the processor and
        // 2.4 times the memory. Now it is read once. Small rises are the look at the data on the way, and in the
        // first of the three places. What is over the bound is measured again: see APalettePictureCostsNoMoreThanATenthMoreThanItDidBefore.
        // (What this does not see: it compares with asBefore of the same build, which compresses every picture. So a picture that was kept
        // as it is and is compressed now passes, though it costs many times as much: AWidePicture... holds that by counting. And
        // both sides run until their code is compiled, so what the first picture of a program costs more is not seen either.)
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var (kind, side, channels, level) in new[]
        {
            ("scan", 185, 3, 0), ("scan", 185, 3, 1), ("photo", 185, 3, 1), ("noise", 185, 3, 6), ("screenshot", 185, 3, 6), ("scan", 480, 1, 0),
            ("scan", 700, 3, 0), ("screenshot", 700, 3, 0), ("screenshot", 700, 3, 6), ("scan", 1_800, 1, 0),
        })
        {
            byte[] png = Png(side, side, channels, HostileFiles.Zlib(Rows(Samples(kind, side, side, channels), side, 0, channels), level));
            PngReader.Picture? picture = null, before = null;
            // (A picture of up to 256 KB is held whole and compressed in one go, so a little more; it was 2.1 times the processor and 2.9 times the
            // memory. Of a flat one without compression the checksums, which are looked at first, are up to half.)
            bool whole = side * side * channels <= 256 << 10, flat = kind == "screenshot" && level == 0;
            double bound = flat ? 1.75 : whole ? 1.25 : 1.10;
            double ratio = double.MaxValue;
            for (int measured = 0; ratio > bound && measured < 5 && (measured == 0 || clock.Elapsed.TotalSeconds < 120); measured++)
                ratio = Math.Min(ratio, ThreadCpu.Ratio(() => picture = PngReader.Read(png, PdfImageOptions.Default), () => before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true)));
            long now = ThreadCpu.Cost(() => PngReader.Read(png, PdfImageOptions.Default)).Bytes, was = ThreadCpu.Cost(() => PngReader.Read(png, PdfImageOptions.Default, asBefore: true)).Bytes;
            string what = $"{kind}, {side} by {side}, {channels} channels, level {level}, a file of {png.Length:N0} bytes: {ratio:F3} times the processor of before, {now:N0} bytes allocated and {was:N0} before";
            if (Environment.GetEnvironmentVariable("NUXPDF_COST_REPORT") is { Length: > 0 } report) File.AppendAllText(report, what + "\n");
            True(!before!.Own && picture!.Pixels.Length <= before.Pixels.Length, what + ": no more room");
            // (The rows the first place takes and the piece they are read in are up to 170 KB, which the smaller of these pictures shows.)
            True(now <= was * 11 / 10 + (whole ? side * side * channels + (16 << 10) : 170 << 10), what + ": the memory");
            InTime(ratio <= bound, what + ": the processor");
        }
    }

    [Fact]
    public static void APictureOfUpTo256KilobytesTakesAtMost14BytesMoreThanBeforeAndNoMoreThanItsFile()
    {
        // The whole of such a picture was always compressed here, to see whether that pays; now the shorter data is also kept when
        // it is shorter by less than a tenth. The file's own data has to be shorter by about what it takes to say how it is filtered.
        // (A picture of a few hundred bytes was up to 80 bytes larger in the PDF than before NUXPDF-68.)
        int own = 0, here = 0, byLessThanATenth = 0;
        foreach (string kind in new[] { "scan", "photo", "screenshot", "noise" })
            foreach (int side in new[] { 1, 2, 5, 9, 16, 30, 64, 128, 200, 290 })
                foreach (int channels in new[] { 1, 3 })
                    foreach (int filter in new[] { 0, 1 })
                        foreach (int level in new[] { 0, 1, 6 })
                        {
                            byte[] samples = Samples(kind, side, side, channels), data = HostileFiles.Zlib(Rows(samples, side, filter, channels), level), png = Png(side, side, channels, data);
                            var picture = PngReader.Read(png, PdfImageOptions.Default);
                            int before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true).Pixels.Length;
                            string what = $"{kind}, {side} by {side}, {channels} channels, filter {filter}, level {level}: {picture.Pixels.Length} bytes, {data.Length} in the file, {before} before";
                            True(picture.Pixels.Length + (picture.Own ? 64 : 0) <= before && picture.Pixels.Length <= data.Length + 64, what);
                            Equal(data.Length + 64 < before, picture.Own, what);
                            True(Unfiltered(picture, channels).SequenceEqual(samples), what + ": the pixels");
                            // The image holds the array for as long as it lives, so there is little room in it for nothing.
                            if (!picture.Own && System.Runtime.InteropServices.MemoryMarshal.TryGetArray(picture.Pixels, out var held))
                                True(held.Array!.Length <= held.Count + held.Count / 6, $"{what}: held in {held.Array.Length}");
                            if (picture.Own) own++; else here++;
                            if (!picture.Own && before < data.Length && before > data.Length * 0.9) byLessThanATenth++;

                            // In a PDF, protected with AES (which fills data up to 16 bytes) or not, against the same with the data of before.
                            if (side > 64) continue;
                            foreach (bool aes in new[] { false, true })
                            {
                                long Length(byte[] file)
                                {
                                    var doc = new PdfDocument();
                                    if (aes) doc.Security.Encrypt("u", "o");
                                    doc.AddPage(new PageSize(300, 300)).Graphics.DrawImage(PdfImage.FromBytes(file), 0, 0, side, side);
                                    return ProtectionKeptTests.PictureObject(doc.ToArray());
                                }
                                // A byte after the data: read as before, and never kept.
                                long now = Length(png), was = Length(Png(side, side, channels, [.. data, 0]));
                                True(now <= was + 14, $"{what}: {now} bytes in a PDF, {was} before, protected {aes}");
                            }
                        }
        True(own >= 10 && here >= 40 && (byLessThanATenth >= 5 || !PinnedCompression.Matches), $"sanity: {own} with their own data, {here} compressed here, {byLessThanATenth} of them by less than a tenth");
    }

    [Fact]
    public static void DataThatWasNotCheckedToItsEndIsCheckedBeforeItIsKept()
    {
        // Flat where the trial looks, so that the first two places settle that the picture is compressed here, and
        // between them a photo that the file's filters serve and compressing here does not: the file's own data is
        // the shorter after all. It is kept when it is in order, and only then.
        const int width = 1_000, height = 1_000;
        byte[] samples = Samples("photo", width, height, 3), rows;
        foreach (int from in new[] { 0, 485, 970 }) samples.AsSpan(from * 3_000, 30 * 3_000).Fill(200);
        var random = new Random(99);
        // Noise of 100 values from left to right: in the file about five sixths of its length, and here all of it.
        for (int y = 0; y < height; y++)
            for (int x = 3; x < 3_000 && y is not ((< 30) or (>= 485 and < 515) or >= 970); x++) samples[y * 3_000 + x] = (byte)(samples[y * 3_000 + x - 3] + random.Next(100));
        rows = Rows(samples, height, 1, 3);
        byte[] data = HostileFiles.Zlib(rows, 6);
        var before = PngReader.Read(Png(width, height, 3, data), PdfImageOptions.Default, asBefore: true);
        True(data.Length + 10_000 < before.Pixels.Length && data.Length > samples.Length * 3 / 4, $"sanity: {data.Length:N0} bytes in the file, {before.Pixels.Length:N0} compressed here");
        var kept = PngReader.Read(Png(width, height, 3, data), PdfImageOptions.Default);
        True(kept.Own && kept.PixelsHow.Given == samples.Length && kept.Pixels.Span.SequenceEqual(data), $"compressed here once, and its own data kept: {kept.PixelsHow}");
        True(Unfiltered(kept, 3).SequenceEqual(samples), "the pixels");

        byte[] sum = [.. data], filter = [.. rows];
        sum[^1] ^= 1;
        filter[600 * 3_001] = 7;
        var crc = HostileFiles.Png(width, height, 2, 8, false, data);
        crc[^13] ^= 1; // The last byte of the checksum of the one data chunk, before the twelve bytes of the end.
        foreach (var (what, file) in new[]
        {
            ("a byte after the data", Png(width, height, 3, [.. data, 0])), ("a wrong sum", Png(width, height, 3, sum)), ("a filter there is not", Png(width, height, 3, HostileFiles.Zlib(filter, 6))),
            ("a wrong checksum", crc), ("data cut short", Png(width, height, 3, data[..^40_000])), ("a row too many", Png(width, height, 3, HostileFiles.Zlib([.. rows, .. rows[..3_001]], 6))),
        })
        {
            PngReader.Picture? was = null, now = null;
            var refused = Record.Exception(() => was = PngReader.Read(file, PdfImageOptions.Default, asBefore: true));
            var thrown = Record.Exception(() => now = PngReader.Read(file, PdfImageOptions.Default));
            Equal((refused?.GetType(), refused?.Message), (thrown?.GetType(), thrown?.Message), what + ": loaded or refused as before");
            True(refused is PdfNotSupportedException == what is "data cut short" or "a wrong sum", what + ": " + refused?.Message);
            True(refused is not null || (!now!.Own && now.Pixels.Span.SequenceEqual(was!.Pixels.Span)), what + ": the pixels of before, compressed here");
        }
    }

    [Fact]
    public static void APictureThatIsFlatInTheFirstPlaceAndAPhotoInTheOthersIsNotCompressedHere()
    {
        // The first of the three places alone may not settle it: what is still to come can take all its length.
        byte[] samples = Samples("photo", 700, 700, 3);
        samples.AsSpan(0, 80 * 2_100).Fill(200);
        var picture = PngReader.Read(Png(700, 700, 3, HostileFiles.Zlib(Rows(samples, 700, 1, 3), 6)), PdfImageOptions.Default);
        True(picture.Own && picture.PixelsHow.Given == 0 && Unfiltered(picture, 3).SequenceEqual(samples), $"its own data, and nothing compressed here: {picture.PixelsHow}");
    }

    [Fact]
    public static void AnotherReaderPaintsTheOwnDataOfEveryKindAsItsPixels()
    {
        // Grey of 1 to 8 bits and RGB, with a transparent colour and without: rows that the file's filter serves and
        // compressing here does not, so that the file's own data is what the PDF gets.
        var random = new Random(99);
        var doc = new PdfDocument();
        var pictures = new List<(string What, byte[] Pixels, int Channels, byte[]? Key)>();
        foreach (var (colorType, bits) in new[] { (0, 1), (0, 2), (0, 4), (0, 8), (2, 8) })
            foreach (bool transparent in new[] { false, true })
            {
                const int width = 200, height = 40;
                int channels = colorType == 2 ? 3 : 1, length = (width * channels * bits + 7) / 8;
                byte[] rows = new byte[height * length];
                for (int i = 0; i < rows.Length; i++) rows[i] = (byte)((i % length < channels ? 0 : rows[i - channels]) + random.Next(3));
                byte[] pixels = bits < 8 ? HostileFiles.EightBits(rows, width, bits) : rows;
                var chunks = HostileFiles.Chunks(HostileFiles.Png(width, height, colorType, bits, false, HostileFiles.Zlib(Rows(rows, height, 1, channels), 6), dataChunk: 300));
                byte[]? key = transparent ? pixels[..channels] : null;
                // (A sample of fewer bits is a number of its own in the chunk, and 85 or 17 times or 255 times that as one of 8.)
                if (transparent) chunks.Insert(1, ("tRNS", key!.SelectMany(v => new byte[] { 0, (byte)(v / (255 / ((1 << bits) - 1))) }).ToArray()));
                string what = $"colour type {colorType}, {bits} bits, transparent {transparent}";
                byte[] png = HostileFiles.Png(chunks);
                True(PngReader.Read(png, PdfImageOptions.Default).Own, what + ": the file's own data");
                doc.AddPage(new PageSize(width, height)).Graphics.DrawImage(PdfImage.FromBytes(png), 0, 0, width, height);
                pictures.Add((what, pixels, channels, key));
            }
        var painted = IndependentReader.RenderEveryPage(TestOutput.Record(doc.ToArray()));
        Equal(pictures.Count, painted.Count, "pages");
        for (int i = 0; i < pictures.Count; i++)
        {
            var (what, pixels, channels, key) = pictures[i];
            for (int p = 0; p < 200 * 40; p++)
            {
                bool white = key is not null && pixels.AsSpan(p * channels, channels).SequenceEqual(key);
                for (int c = 0; c < 3; c++) Equal(white ? 255 : pixels[p * channels + c % channels], (int)painted[i].Rgb[p * 3 + c], $"{what}: pixel {p}, colour {c}, as PDFBox paints it");
            }
        }
    }

    [Fact]
    public static void ASmallPictureKeepsItsOwnDataOnlyWhenItIsInOrder()
    {
        // The file's own data is much the shorter. A small part of the rows it is not, so it is checked and compressed in one go.
        const int side = 120;
        var random = new Random(99);
        byte[] samples = new byte[side * side * 3];
        for (int i = 0; i < samples.Length; i++) samples[i] = (byte)((i % (side * 3) < 3 ? 0 : samples[i - 3]) + random.Next(3));
        byte[] rows = Rows(samples, side, 1, 3), data = HostileFiles.Zlib(rows), filter = [.. rows], sum = [.. data];
        filter[^361] = 5;
        sum[^2] ^= 1;
        var wrongChecksum = HostileFiles.Png(side, side, 2, 8, false, data);
        wrongChecksum[^13] ^= 1;
        // Many empty blocks before the end.
        byte[] padded = [.. data[..2], .. Enumerable.Repeat(new byte[] { 0, 0, 0, 255, 255 }, 30).SelectMany(block => block), .. data[2..]];
        foreach (var (what, file, own) in new[]
        {
            ("in order", Png(side, side, 3, data), true), ("empty blocks", Png(side, side, 3, padded), true), ("a byte after the data", Png(side, side, 3, [.. data, 0]), false),
            ("a filter there is not", Png(side, side, 3, HostileFiles.Zlib(filter)), false), ("a wrong checksum", wrongChecksum, false),
            ("a row too many", Png(side, side, 3, HostileFiles.Zlib([.. rows, .. rows[..361]])), false),
        })
        {
            var picture = PngReader.Read(file, PdfImageOptions.Default);
            Equal(own, picture.Own, what + ": the file's own data");
            True(picture.Own || picture.Pixels.Span.SequenceEqual(PngReader.Read(file, PdfImageOptions.Default, asBefore: true).Pixels.Span), what + ": or what was made before");
        }
    }

    [Fact]
    public static void TheEstimateOfWhatSamplesTakeIsAboveWhatUsualOnesTake()
    {
        // It decides early that a picture is compressed here, so it had better say too much than too little. It is no bound:
        // samples can be made that take more than it says, and then the own data is looked at afterwards.
        foreach (string kind in new[] { "scan", "photo", "screenshot", "noise" })
            foreach (int length in new[] { 1, 100, 5_000, 87_381 })
            {
                byte[] samples = Samples(kind, length, 1, 1);
                long most = PngReader.MostPacked(samples), packed = HostileFiles.Zlib(samples, PngReader.LevelOfFirstPass(256 << 10)).Length;
                True(packed <= most && most <= length + length / 2_000 + 64, $"{kind}, {length} bytes: {packed} compressed, estimated at {most} at most");
            }
        // Sixteen values as often as each other take four bits each, 256 all eight, and one takes none. An eighth and 512 bytes more are allowed.
        byte[] Of(int values) => Enumerable.Range(0, 1 << 16).Select(i => (byte)(i % values)).ToArray();
        Equal((512L, 32_768L + 4_096 + 512, 65_536L + 32 + 64), (PngReader.MostPacked(Of(1)), PngReader.MostPacked(Of(16)), PngReader.MostPacked(Of(256))));
        // Three values take 1.585 bits each, to a 128th.
        True(PngReader.MostPacked(Of(3)) is > 15_100 and < 15_350, $"three values: {PngReader.MostPacked(Of(3))}");
    }

    [Fact]
    public static void DataInTinyChunksIsPutTogetherOnceBeforeItIsExpanded()
    {
        // Without it, pictures in chunks of one to three bytes took up to a tenth longer than before. A picture that is then compressed here has
        // no other use for the data put together, so that shows in what is allocated, beside the same data in usual chunks: once.
        const int side = 700;
        byte[] data = HostileFiles.Zlib(Rows(Samples("scan", side, side, 1), side, 0, 1), 0);
        long Cost(int chunk)
        {
            byte[] png = HostileFiles.Png(side, side, 0, 8, false, data, dataChunk: chunk);
            return ThreadCpu.Cost(() => True(!PngReader.Read(png, PdfImageOptions.Default).Own, "compressed here")).Bytes;
        }
        long list = 0;
        for (long room = 4; room < 2L * (data.Length / 16 + 1); room *= 2) list += 8 * room; // Eight bytes for a chunk, and twice the room each time.
        long more = Cost(16) - Cost(8192) - list;
        True(more >= data.Length - (16 << 10) && more <= data.Length + (64 << 10), $"{more:N0} bytes more for {data.Length:N0} of data in chunks of 16 bytes");
    }

    [Fact]
    public static void DataInTinyChunksIsReadAsInOthers()
    {
        // 60 KB in chunks of a byte, which are put together first: to expand them one at a time took 2.5 times as long.
        const int side = 200;
        byte[] samples = Samples("photo", side, side, 3), data = HostileFiles.Zlib(Rows(samples, side, 1, 3), 6);
        foreach (int chunk in new[] { 1, 40, 400 })
        {
            var picture = PngReader.Read(HostileFiles.Png(side, side, 2, 8, false, data, dataChunk: chunk), PdfImageOptions.Default);
            True(picture.Own && picture.PixelsHow.Given == 0 && picture.Pixels.Span.SequenceEqual(data), $"chunks of {chunk}: its own data, and nothing compressed here but the trial: {picture.PixelsHow}");
            byte[] wrongSum = HostileFiles.Png(side, side, 2, 8, false, data, dataChunk: chunk);
            wrongSum[^13] ^= 1;
            True(!PngReader.Read(wrongSum, PdfImageOptions.Default).Own, $"chunks of {chunk}: one with a wrong checksum");
            // One whose file is a small part of it is compressed here all the same, as in other chunks.
            byte[] flat = HostileFiles.Zlib(Rows(Samples("screenshot", side, side, 3), side, 0, 3), 6);
            var (small, usual) = (PngReader.Read(HostileFiles.Png(side, side, 2, 8, false, flat, dataChunk: chunk), PdfImageOptions.Default), PngReader.Read(Png(side, side, 3, flat), PdfImageOptions.Default));
            True(!small.Own && small.Pixels.Span.SequenceEqual(usual.Pixels.Span), $"chunks of {chunk}: a screenshot of {flat.Length} bytes, {small.Pixels.Length} compressed here");
            foreach (byte[] wrong in new byte[][] { [.. data, 0], data[..^1] })
                True(!PngReader.Read(HostileFiles.Png(side, side, 2, 8, false, wrong, dataChunk: chunk), PdfImageOptions.Default).Own, $"chunks of {chunk}: data of {wrong.Length} bytes, not {data.Length}");
        }
    }

    [Fact]
    public static void ASmallPartOfItsRowsIsLookedAtOnTheWayAndKeptOnlyInOrder()
    {
        // Slopes that filter 1 turns into rows of one value: the file is under an eighth of the rows, so the picture is compressed here
        // without a pass before it, and the file's own data is the shorter. Within 256 KB, and beyond.
        foreach (int side in new[] { 200, 700 })
        {
            byte[] samples = new byte[side * side * 3];
            for (int i = 0; i < samples.Length; i++) samples[i] = (byte)(i % (side * 3) / 3 * 3 + i / (side * 3) * 7 % 11);
            byte[] rows = Rows(samples, side, 1, 3), data = HostileFiles.Zlib(rows), filter = [.. rows];
            filter[(side - 2) * (side * 3 + 1)] = 5;
            byte[] good = Png(side, side, 3, data), checksum = HostileFiles.Png(side, side, 2, 8, false, data);
            checksum[^13] ^= 1;
            // Many empty blocks before the end: the look on the way does not follow them, and the pass afterwards does.
            byte[] padded = [.. data[..2], .. Enumerable.Repeat(new byte[] { 0, 0, 0, 255, 255 }, 30).SelectMany(block => block), .. data[2..]];
            foreach (var (what, file, own) in new[]
            {
                ("in order", good, true), ("empty blocks", Png(side, side, 3, padded), true), ("a wrong checksum", checksum, false), ("a filter there is not", Png(side, side, 3, HostileFiles.Zlib(filter)), false),
                ("a byte after the data", Png(side, side, 3, [.. data, 0]), false), ("a row too many", Png(side, side, 3, HostileFiles.Zlib([.. rows, .. rows[..(side * 3 + 1)]])), false),
                // Read a second way, without its first two bytes: its rows and its sum are right, and no PDF reader could expand it.
                ("a dictionary asked for", HostileFiles.AskingForADictionary(good), false),
            })
            {
                var (picture, before) = (PngReader.Read(file, PdfImageOptions.Default), PngReader.Read(file, PdfImageOptions.Default, asBefore: true));
                True(data.Length * 8 <= rows.Length && data.Length + 300 < before.Pixels.Length, $"sanity: {data.Length} bytes in the file, {before.Pixels.Length} compressed here");
                True(picture.Own == own && picture.PixelsHow.Given >= samples.Length, $"{side}, {what}: the file's own data {picture.Own}, {picture.PixelsHow}");
                True(own || picture.Pixels.Span.SequenceEqual(before.Pixels.Span), $"{side}, {what}: or what was made before");
            }
        }
    }

    /// <summary>The same compressed data, saying of itself that it was compressed at the usual setting (78 9C), whatever it was compressed at.</summary>
    private static byte[] SayingUsual(byte[] data) => [0x78, 0x9C, .. data[2..]];

    [Fact]
    public static void AWidePictureOfAFewRowsIsKeptWithoutCompressingItHereUnlessItsFileSaysItWasCompressedQuickly()
    {
        PinnedCompression.Require(); // The sizes that decide here are a matter of the compressor.
        // Rows longer than a third of 256 KB have no trial in a file that says it was compressed at the usual setting: its data is
        // checked and taken, whatever its rows come to in all. The compressor is given nothing, and what is allocated is the data
        // put together, a row or a piece, and a little. (Levels 0 and 1 say "quickly" of themselves; here they are made to say otherwise.)
        foreach (var (width, height, channels) in new[] { (87_382, 2, 1), (131_071, 2, 1), (262_143, 1, 1), (262_144, 1, 1), (262_145, 2, 1), (100_000, 9, 1), (29_128, 2, 3), (30_000, 2, 3), (30_000, 9, 3) })
            foreach (string kind in new[] { "scan", "photo", "noise" })
                foreach (int level in new[] { 0, 1, 6 })
                {
                    byte[] samples = Samples(kind, width, height, channels), quick = HostileFiles.Zlib(Rows(samples, height, 0, channels), level), data = SayingUsual(quick);
                    if (data.Length * 8 <= width * height * channels) continue;
                    string what = $"{kind}, {width} by {height}, {channels} channels, level {level}";
                    byte[] png = Png(width, height, channels, data);
                    PngReader.Picture? picture = null;
                    long bytes = ThreadCpu.Cost(() => picture = PngReader.Read(png, PdfImageOptions.Default)).Bytes;
                    True(picture!.Own && picture.PixelsHow.Given == 0 && picture.Pixels.Span.SequenceEqual(data), $"{what}, says usual: {picture.PixelsHow}");
                    True(bytes <= data.Length + (200 << 10), $"{what}: {bytes:N0} bytes allocated for {data.Length:N0}");
                    if (level == 6) continue;
                    // The same file saying "quickly", as it did (NUXPDF-115): a row or more of it is compressed here to see, where a row is
                    // 256 KB at most. A scan gains more than a tenth, and is compressed here whole; noise gains nothing, and is kept.
                    picture = PngReader.Read(Png(width, height, channels, quick), PdfImageOptions.Default);
                    True(Unfiltered(picture, channels).SequenceEqual(samples) && picture.Pixels.Length <= quick.Length, $"{what}, says quick: the pixels, in {picture.Pixels.Length:N0} bytes for {quick.Length:N0}");
                    bool tried = width * channels <= PngReader.SampleLength;
                    if (kind == "scan" && tried) True(!picture.Own && picture.Pixels.Length * 10L < quick.Length * 8L, $"{what}, says quick: compressed here, {picture.Pixels.Length:N0} bytes for {quick.Length:N0}");
                    if (kind == "noise" || !tried) True(picture.Own && picture.PixelsHow.Given == 0 && picture.Pixels.Span.SequenceEqual(quick), $"{what}, says quick: kept, {picture.PixelsHow}");
                }
        // Rows of just a third: two of them are compressed here, whole, and the shorter is taken.
        var most = PngReader.Read(Png(87_381, 2, 1, HostileFiles.Zlib(Rows(Samples("scan", 87_381, 2, 1), 2, 0, 1), 0)), PdfImageOptions.Default);
        True(!most.Own && most.PixelsHow.Given >= 2 * 87_381, $"rows of 87,381 bytes: {most.PixelsHow}");
    }

    [Fact]
    public static void APageThatSaysItWasCompressedQuicklyIsCompressedHereThoughItsRowsAreOver32TimesItsData()
    {
        // 17.3 MB of rows, more than is compressed here unasked, flat but for marks, as a page drawn as a picture is: its file,
        // compressed at the quickest level, is between a 128th and a 32nd of them. Before NUXPDF-115 such a file was kept as it
        // is, at 1.8 times what its rows come to here. It still is when it says that it was compressed at the usual setting:
        // then nothing is looked at but that the data is in order.
        const int side = 2_400;
        byte[] samples = Samples("screenshot", side, side, 3), quick = HostileFiles.Zlib(Rows(samples, side, 1, 3), 1);
        long stored = side * (side * 3 + 1L);
        if (PinnedCompression.Matches) True(quick.Length * 32L < stored && quick.Length * 128L >= stored, $"a file of {quick.Length:N0} bytes for rows of {stored:N0}");
        var picture = PngReader.Read(Png(side, side, 3, quick), PdfImageOptions.Default);
        True(!picture.Own && picture.PixelsHow.Given >= samples.Length && ImageWorkTests.Inflated(picture.Pixels.ToArray()).SequenceEqual(samples), $"says quick: compressed here: {picture.PixelsHow}");
        True(picture.Pixels.Length * 10L < quick.Length * 7L, $"says quick: {picture.Pixels.Length:N0} bytes in the PDF for a file of {quick.Length:N0}");
        byte[] usual = SayingUsual(quick);
        picture = PngReader.Read(Png(side, side, 3, usual), PdfImageOptions.Default);
        True(picture.Own && picture.PixelsHow.Given == 0 && picture.Pixels.Span.SequenceEqual(usual), $"says usual: its own data, unseen: {picture.PixelsHow}");
        PinnedCompression.Require(); // for the length of the file, passed over with another compressor
    }

    [Fact]
    public static void APageWithEmptyStretchesThatSaysItWasCompressedQuicklyIsJudgedByTheRowsItsFileIsLongFor()
    {
        PinnedCompression.Require(); // The sizes that decide here are a matter of the compressor.
        // 3 MB of grey: a scan's grain in the first, the middle and the last 400 rows of 3,000, where the first trial looks, and
        // nothing between. The first trial holds what those rows come to here, 49 % of their length, against what the file
        // takes for an average row, 31 %, and keeps the file. The second holds it against what the file took for those very
        // rows, 77 %, and so the picture is compressed here, to under two thirds of its file.
        const int width = 1_000, height = 3_000;
        byte[] samples = Samples("scan", width, height, 1);
        samples.AsSpan(400 * width, 900 * width).Clear();
        samples.AsSpan(1_700 * width, 900 * width).Clear();
        byte[] quick = HostileFiles.Zlib(Rows(samples, height, 0, 1), 1);
        True(quick.Length * 8L > samples.Length, $"a file of {quick.Length:N0} bytes: more than an eighth of its rows, so nothing but a trial has it compressed here");
        var picture = PngReader.Read(Png(width, height, 1, quick), PdfImageOptions.Default);
        True(!picture.Own && ImageWorkTests.Inflated(picture.Pixels.ToArray()).SequenceEqual(samples), $"says quick: compressed here: {picture.PixelsHow}");
        True(picture.Pixels.Length * 3L < quick.Length * 2L || !PinnedCompression.Matches, $"says quick: {picture.Pixels.Length:N0} bytes in the PDF for a file of {quick.Length:N0}");
        // Saying "usual", it is read as before NUXPDF-115, step for step: the first trial alone, which keeps it.
        byte[] usual = SayingUsual(quick);
        picture = PngReader.Read(Png(width, height, 1, usual), PdfImageOptions.Default);
        True(picture.Own && picture.PixelsHow.Given == 0 && picture.Pixels.Span.SequenceEqual(usual) && Unfiltered(picture, 1).SequenceEqual(samples), $"says usual: its own data: {picture.PixelsHow}");
        // And noise in those rows, which no compressor shortens, is kept though it says "quickly": the second trial compresses its rows, and no more.
        new Random(99).NextBytes(samples.AsSpan(0, 400 * width));
        new Random(98).NextBytes(samples.AsSpan(1_300 * width, 400 * width));
        new Random(97).NextBytes(samples.AsSpan(2_600 * width, 400 * width));
        quick = HostileFiles.Zlib(Rows(samples, height, 0, 1), 1);
        picture = PngReader.Read(Png(width, height, 1, quick), PdfImageOptions.Default);
        True(picture.Own && picture.PixelsHow.Given == 0 && picture.Pixels.Span.SequenceEqual(quick), $"noise that says quick: its own data: {picture.PixelsHow}");
        // Noise in the first 400 rows and where else the first trial looks, and grain in all the others: the places of the second are
        // a quarter of the file's data apart, so two of them at least lie in the grain, and the picture is compressed here. Four places
        // one after another from the start would see noise alone.
        samples = Samples("scan", width, height, 1);
        new Random(99).NextBytes(samples.AsSpan(0, 400 * width));
        new Random(98).NextBytes(samples.AsSpan(1_456 * width, 88 * width));
        new Random(97).NextBytes(samples.AsSpan(2_913 * width, 87 * width));
        quick = HostileFiles.Zlib(Rows(samples, height, 0, 1), 1);
        picture = PngReader.Read(Png(width, height, 1, quick), PdfImageOptions.Default);
        True(!picture.Own && ImageWorkTests.Inflated(picture.Pixels.ToArray()).SequenceEqual(samples), $"noise first, says quick: compressed here: {picture.PixelsHow}");
        usual = SayingUsual(quick);
        picture = PngReader.Read(Png(width, height, 1, usual), PdfImageOptions.Default);
        True(picture.Own && picture.PixelsHow.Given == 0 && picture.Pixels.Span.SequenceEqual(usual), $"noise first, says usual: its own data: {picture.PixelsHow}");
    }

    [Fact]
    public static void TheBytesAFileTookForTheRowsOfAPlaceAreCountedInSmallPortions()
    {
        // Pages of more than 16 MB that were compressed quickly and are not alike all over, so that only the second trial
        // finds them: compressed here, the rows of its four places take a third less than the file took for them. The file's
        // bytes for those rows are counted as they are handed to whoever expands them, and those ask for 8 KB at a time,
        // where the rows of a place take 6 or 7 KB of such a file. So the data is handed over in portions of a 32nd of what
        // a place takes. With portions of 8 KB a place counts none of the file, or 8 KB of it, or 16: the second of these
        // pages then counted 8 KB in all for rows that take 17 KB here, and was kept as it was.
        PinnedCompression.Require();
        foreach (var (width, height) in new[] { (5_000, 4_000), (6_000, 3_400) })
        {
            // Noise in every 24th byte of the first, the middle and the last 600 rows, where the first trial looks, and nothing between.
            byte[] samples = Samples("noise", width, height, 1);
            for (int i = 0; i < samples.Length; i++)
                if (i % 24 != 0) samples[i] = 245;
            samples.AsSpan(600 * width, (height / 2 - 900) * width).Clear();
            samples.AsSpan((height / 2 + 300) * width, (height / 2 - 900) * width).Clear();
            byte[] data = HostileFiles.Zlib(Rows(samples, height, 0, 1), 1);
            True(data[1] >> 6 <= 1 && data.Length * 128L > samples.Length, $"{width} x {height}: the data says that it was compressed quickly, and is more than a 128th of its rows: {data.Length:N0} bytes");
            var picture = PngReader.Read(Png(width, height, 1, data), PdfImageOptions.Default);
            True(!picture.Own && picture.Pixels.Length * 10L < data.Length * 9L, $"{width} x {height}: compressed here to {picture.Pixels.Length:N0} bytes, where the file has {data.Length:N0}: {picture.PixelsHow}");
            True(Unfiltered(picture, 1).AsSpan().SequenceEqual(samples), $"{width} x {height}: the same samples");
        }
    }

    [Fact]
    public static void DataIsHandedOverInPortionsOfNoMoreThanIsSetAndCounted()
    {
        // What the second trial counts with: with portions of at most 100 bytes, whoever reads has used all but the last 100 of what it was given.
        byte[] bytes = new byte[3_000];
        new Random(99).NextBytes(bytes);
        foreach (bool lastByteAlone in new[] { false, true })
        {
            var chunks = new PngReader.Chunks(bytes, [(10, 700), (800, 1), (900, 2_000)], 0, lastByteAlone);
            byte[] read = new byte[5_000];
            int got = chunks.Read(read, 0, 250);
            True(got is > 0 and <= 250 && chunks.Given == got, $"last byte alone {lastByteAlone}: {got} bytes of 250 asked for, {chunks.Given} counted");
            chunks.Most = 100;
            for (int n; (n = chunks.Read(read, got, read.Length - got)) > 0; got += n)
                True(n <= 100 && chunks.Given == got + n, $"last byte alone {lastByteAlone}: {n} bytes at once, {chunks.Given} counted after {got}");
            True(got == 2_701 && read.AsSpan(0, 700).SequenceEqual(bytes.AsSpan(10, 700)) && read[700] == bytes[800] && read.AsSpan(701, 2_000).SequenceEqual(bytes.AsSpan(900, 2_000)), $"last byte alone {lastByteAlone}: all {got} bytes, in order");
        }
    }

    [Fact]
    public static void ThePassStopsEarlyOnlyWhenNineTenthsCannotBeReached()
    {
        // The start and the middle of 25 values, the end of all: together 73 % of their length, and by the estimate of the first two at most 77 %. The
        // file is padded with empty blocks to 80 %, so that nine tenths of it are 72 %. It is kept, and so nothing is compressed here.
        const int width = 1_000, height = 2_000;
        var random = new Random(99);
        byte[] samples = new byte[width * height];
        for (int y = 0; y < height; y++)
            if (y < 100 || y is >= 900 and < 1_100 || y >= 1_900)
                for (int x = 0; x < width; x++) samples[y * width + x] = (byte)random.Next(y >= 1_900 ? 256 : 25);
        byte[] rows = Rows(samples, height, 0, 1), data = HostileFiles.Zlib(rows, 6);
        int blocks = (int)(rows.Length * 0.8 - data.Length) / 5;
        byte[] block = [0, 0, 0, 255, 255], padded = [.. data[..2], .. Enumerable.Repeat(block, blocks).SelectMany(b => b), .. data[2..]];
        var picture = PngReader.Read(Png(width, height, 1, padded), PdfImageOptions.Default);
        True(picture.Own && picture.PixelsHow.Given == 0, $"{padded.Length:N0} bytes for {rows.Length:N0}: {picture.PixelsHow}");
        // And with a file of 90 %, of which nine tenths are 81 %, it is.
        padded = [.. data[..2], .. Enumerable.Repeat(block, blocks + rows.Length / 50).SelectMany(b => b), .. data[2..]];
        picture = PngReader.Read(Png(width, height, 1, padded), PdfImageOptions.Default);
        True(!picture.Own && picture.PixelsHow.Given >= samples.Length, $"{padded.Length:N0} bytes for {rows.Length:N0}: {picture.PixelsHow}");
    }

    [Fact]
    public static void APictureOfVeryShortRowsIsReadThoughItsThreePlacesOverlap()
    {
        // Rows of a byte or a few, more than 256 KB with their filters: a third of the 256 KB is then more than a third of the rows.
        foreach (string kind in new[] { "scan", "photo", "screenshot", "noise" })
            foreach (var (width, height) in new[] { (1, 131_073), (1, 170_000), (1, 262_143), (2, 100_000), (2, 131_071), (3, 70_000), (3, 90_000) })
                foreach (int level in new[] { 0, 1, 6 })
                {
                    byte[] samples = Samples(kind, width, height, 1);
                    var picture = PngReader.Read(Png(width, height, 1, HostileFiles.Zlib(Rows(samples, height, 0, 1), level)), PdfImageOptions.Default);
                    True(Unfiltered(picture, 1).SequenceEqual(samples), $"{kind}, {width} by {height}, level {level}: the pixels");
                }
    }

    [Fact]
    public static void ATallNarrowPictureIsHeldInTheArrayItWasCompressedTo()
    {
        // Two samples and a filter a row: compressed here it is two thirds of the file's data, so an array with room for as much as
        // that would be copied, which was a sixth more than all that is allocated.
        const int height = 87_381;
        byte[] png = Png(2, height, 1, HostileFiles.Zlib(Rows(Samples("noise", 2, height, 1), height, 0, 1), 0));
        PngReader.Picture? picture = null;
        long bytes = ThreadCpu.Cost(() => picture = PngReader.Read(png, PdfImageOptions.Default)).Bytes;
        // The samples, the array twice as long each time (twice the last in all, and the last), and what was expanded.
        True(!picture!.Own && bytes <= 4L * 2 * height + (200 << 10), $"{bytes:N0} bytes allocated for {2 * height:N0} samples");
    }

    [Fact]
    public static void WhatIsLongerThanItMayBeIsCountedAndNotKept()
    {
        byte[] bytes = new byte[1000];
        new Random(99).NextBytes(bytes);
        foreach (int most in new[] { 0, 1, 99, 100, 101, 640, 999, 1000, 1001, 5000 })
            foreach (int piece in new[] { 1, 7, 100, 1000 })
            {
                var to = new PngReader.UpTo(most);
                for (int at = 0; at < bytes.Length; at += piece)
                {
                    to.Write(bytes.AsSpan(at, Math.Min(piece, bytes.Length - at)));
                    int length = Math.Min(at + piece, bytes.Length);
                    Equal((long)length, to.Length);
                    True(length <= most ? to.Kept.AsSpan(0, length).SequenceEqual(bytes.AsSpan(0, length)) : to.Kept.Length == 0, $"{length} of at most {most}, {piece} at a time: what is kept");
                    True(to.Kept.Length <= most, $"{length} of at most {most}, {piece} at a time: room for {to.Kept.Length}");
                }
            }
    }

    [Fact]
    public static void AFilterIsUndoneAsTheSpecificationSays()
    {
        // Filter 2 is undone sixteen bytes at a step: every length of a row and of a pixel, and values at the ends of their range.
        var random = new Random(99);
        foreach (int bytesPerPixel in new[] { 1, 2, 3, 4, 6, 8 })
            for (int pixels = 1; pixels <= 40; pixels++)
                for (int filter = 0; filter <= 5; filter++)
                    for (int i = 0; i < 12; i++)
                    {
                        byte[] row = new byte[pixels * bytesPerPixel], above = new byte[row.Length];
                        random.NextBytes(row);
                        random.NextBytes(above);
                        if (i % 3 == 1) for (int k = 0; k < row.Length; k++) (row[k], above[k]) = ((byte)-random.Next(2), (byte)-random.Next(2));
                        if (i % 3 == 2) for (int k = 0; k < row.Length; k++) (row[k], above[k]) = ((byte)random.Next(-1, 2), (byte)random.Next(4));
                        byte[] expected = [.. row];
                        Undo(expected, above, filter, bytesPerPixel);
                        PngReader.Unfilter(row, above, filter, bytesPerPixel);
                        if (!row.SequenceEqual(expected)) Assert.Fail($"filter {filter}, {pixels} pixels of {bytesPerPixel} bytes, case {i}: {Convert.ToHexString(row)}, not {Convert.ToHexString(expected)}");
                    }
    }
}

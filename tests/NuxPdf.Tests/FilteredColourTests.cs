using NuxPdf;
using NuxPdf.Imaging;
using Xunit;
using static TestSupport;

/// <summary>
/// PNG pictures with a transparency channel or 16 bits a sample (NUXPDF-123): the colours of a photo go into the PDF
/// with the filters its file gave its rows, at about half the room; every other such picture is stored as before, to the
/// byte; and no picture is compressed more than twice or holds more than it did.
/// </summary>
public static class FilteredColourTests
{
    /// <summary>The kinds whose colours are made here and can be filtered: colour type, bits, and whether one colour is transparent.</summary>
    private static readonly (string Name, int ColorType, int Bits, bool Key)[] Kinds =
    [
        ("RGB with transparency, 8 bits", 6, 8, false), ("grey with transparency, 8 bits", 4, 8, false),
        ("RGB with transparency, 16 bits", 6, 16, false), ("grey with transparency, 16 bits", 4, 16, false),
        ("RGB, 16 bits", 2, 16, false), ("grey, 16 bits", 0, 16, false), ("RGB, 16 bits, one colour transparent", 2, 16, true),
    ];

    private static int Colours(int colorType) => colorType is 0 or 4 ? 1 : 3;

    /// <summary>Colours of 8 bits as a photo has them (light that changes slowly, and a little grain), as a page of text has them (flat, with marks), or noise.</summary>
    private static byte[] Samples(string kind, int width, int height, int colours, int seed = 99)
    {
        var random = new Random(seed);
        byte[] samples = new byte[width * height * colours];
        for (int i = 0; i < samples.Length; i++)
        {
            int x = i / colours % width, y = i / colours / width;
            bool ink = x % 9 < 5 && y % 14 < 9 && (x / 9 * 7_919 + y / 14 * 104_729) % 5 == 0;
            samples[i] = (byte)(kind switch
            {
                "photo" => Math.Clamp(128 + 100 * Math.Sin(x / 97.0 + i % colours) * Math.Cos(y / 71.0) + random.Next(-3, 4), 0, 255),
                "page" => ink ? 20 : 245,
                _ => random.Next(256),
            });
        }
        return samples;
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    /// <summary>One row as a PNG file stores it with this filter, the filter in front.</summary>
    private static byte[] Filtered(byte[] row, byte[] above, int filter, int bytesPerPixel)
    {
        byte[] made = new byte[row.Length + 1];
        made[0] = (byte)filter;
        for (int i = 0; i < row.Length; i++)
        {
            int a = i >= bytesPerPixel ? row[i - bytesPerPixel] : 0, b = above[i], c = i >= bytesPerPixel ? above[i - bytesPerPixel] : 0;
            made[i + 1] = (byte)(row[i] - (filter switch { 1 => a, 2 => b, 3 => (a + b) >> 1, 4 => Paeth(a, b, c), _ => 0 }));
        }
        return made;
    }

    /// <summary>A PNG file of these colours and this opacity, of 8 bits each.</summary>
    /// <param name="filter">
    /// The filter of every row, 0 to 4; -1 for the one that leaves the least, row by row, as programs choose it; or a function
    /// of the row. A sample of 16 bits is the sample of 8 bits twice, so that it is the same when it is made 8 bits again.
    /// </param>
    private static byte[] File(int width, int height, int colorType, int bits, byte[] colours, byte[]? opacity, Func<int, int> filter, bool key = false)
    {
        int ofColour = Colours(colorType), channels = ofColour + (colorType is 4 or 6 ? 1 : 0), bytes = bits / 8, bytesPerPixel = channels * bytes;
        using var rows = new MemoryStream();
        byte[] row = new byte[width * bytesPerPixel], above = new byte[row.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
                for (int c = 0; c < channels; c++)
                    for (int b = 0; b < bytes; b++)
                        row[(x * channels + c) * bytes + b] = c < ofColour ? colours[(y * width + x) * ofColour + c] : opacity![y * width + x];
            int chosen = filter(y);
            byte[] made = Filtered(row, above, Math.Max(0, chosen), bytesPerPixel);
            if (chosen < 0)
            {
                long least = long.MaxValue;
                for (int f = 0; f < 5; f++)
                {
                    byte[] tried = Filtered(row, above, f, bytesPerPixel);
                    long sum = 0;
                    for (int i = 1; i < tried.Length; i++) sum += Math.Abs((int)(sbyte)tried[i]);
                    if (sum < least) (least, made) = (sum, tried);
                }
            }
            rows.Write(made);
            (row, above) = (above, row);
        }
        // (The transparent colour is one that no pixel of these pictures has in all its channels, so every pixel is opaque.)
        return HostileFiles.Png(width, height, colorType, bits, false, HostileFiles.Zlib(rows.ToArray(), 6), null, key ? new byte[colorType == 2 ? 6 : 2] : null, dataChunk: 8_192);
    }

    /// <summary>An opacity that is 255 but at the edges, where it falls to nothing: a photo that was cut out.</summary>
    private static byte[] SoftEdge(int width, int height) =>
        Enumerable.Range(0, width * height).Select(i => (byte)Math.Min(255, Math.Min(Math.Min(i % width, width - 1 - i % width), Math.Min(i / width, height - 1 - i / width)) * 8)).ToArray();

    /// <summary>The colours of a picture as a reader of the PDF gets them: its rows unfiltered where they are filtered.</summary>
    private static byte[] ColoursOf(PngReader.Picture picture)
    {
        byte[] rows = ImageWorkTests.Inflated(picture.Pixels.ToArray());
        if (!picture.Own) return rows;
        int length = picture.Width * (picture.Gray ? 1 : 3), bytesPerPixel = picture.Gray ? 1 : 3;
        Equal(picture.Height * (length + 1), rows.Length, "the rows, each with its filter");
        byte[] samples = new byte[length * picture.Height];
        for (int y = 0; y < picture.Height; y++)
        {
            int filter = rows[y * (length + 1)];
            True(filter <= 4, $"row {y} has filter {filter}");
            for (int i = 0; i < length; i++)
            {
                int a = i >= bytesPerPixel ? samples[y * length + i - bytesPerPixel] : 0, b = y > 0 ? samples[(y - 1) * length + i] : 0, c = y > 0 && i >= bytesPerPixel ? samples[(y - 1) * length + i - bytesPerPixel] : 0;
                samples[y * length + i] = (byte)(rows[y * (length + 1) + 1 + i] + (filter switch { 1 => a, 2 => b, 3 => (a + b) >> 1, 4 => Paeth(a, b, c), _ => 0 }));
            }
        }
        return samples;
    }

    [Fact]
    public static void APhotoWithATransparencyChannelOr16BitsTakesAboutHalfTheRoomWithItsFilesFilters()
    {
        PinnedCompression.Require(); // What a photo compresses to, and with it whether its filtered rows are taken, is a matter of the compressor.
        const int width = 500, height = 300;
        byte[] opacity = SoftEdge(width, height);
        foreach (var (name, colorType, bits, key) in Kinds)
            foreach (int filter in new[] { -1, 1, 4 })
            {
                string what = $"{name}, filter {filter}";
                byte[] colours = Samples("photo", width, height, Colours(colorType));
                byte[] png = File(width, height, colorType, bits, colours, colorType is 4 or 6 ? opacity : null, _ => filter, key);
                var before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
                var picture = PngReader.Read(png, PdfImageOptions.Default);
                True(!before.Own && ImageWorkTests.Inflated(before.Pixels.ToArray()).AsSpan().SequenceEqual(colours), $"{what}: the colours as they were stored before");
                True(picture.Own && picture.Bits == 8, $"{what}: rows with the file's filters, of 8 bits");
                True(ColoursOf(picture).AsSpan().SequenceEqual(colours), $"{what}: the same colours");
                Equal(before.Alpha is null, picture.Alpha is null, $"{what}: opacity where there was some");
                if (before.Alpha is { } mask) True(picture.Alpha!.Value.Span.SequenceEqual(mask.Span), $"{what}: the opacity is stored as before, to the byte");
                Equal(before.AlphaHow, picture.AlphaHow, $"{what}: and was compressed as before");
                True(picture.Pixels.Length * 10L < before.Pixels.Length * 7L, $"{what}: {picture.Pixels.Length:N0} bytes of colours for {before.Pixels.Length:N0} before");
                // Twice: as they are, and with a filter byte in front of each row. The first result was not let go of, and did not have to be.
                var how = picture.PixelsHow;
                Equal((before.PixelsHow.Samples, before.PixelsHow.First, 3, 2 * how.Samples + height), (how.Samples, how.First, how.Level, how.Given), $"{what}: {how}");

                // And as the PDF says it, which is what a reader goes by: predictor 15 with the colours of the PDF, not the channels of the file.
                var stored = HostileImageTests.Stored(PdfImage.FromBytes(png));
                var parms = stored.Dictionary.GetDict("DecodeParms");
                Equal((15, Colours(colorType), 8, width), (parms!.GetInt("Predictor"), parms.GetInt("Colors"), parms.GetInt("BitsPerComponent"), parms.GetInt("Columns")), $"{what}: how the rows are filtered");
                True(stored.Samples.AsSpan().SequenceEqual(colours), $"{what}: the colours as the PDF's stream decodes");
            }
    }

    [Fact]
    public static void AnIndependentReaderPaintsAFilteredPhotoAsItWasPaintedBefore()
    {
        // A page a point a pixel, white, with each picture on it at its own size: what an independent reader draws is the picture
        // over white, which is known from the file's samples. (Opaque pictures: an edge that is half there is a matter of rounding.)
        const int width = 300, height = 240;
        foreach (var (name, colorType, bits, key) in Kinds)
        {
            int ofColour = Colours(colorType);
            byte[] colours = Samples("photo", width, height, ofColour);
            byte[] png = File(width, height, colorType, bits, colours, colorType is 4 or 6 ? Enumerable.Repeat((byte)255, width * height).ToArray() : null, _ => -1, key);
            True(PngReader.Read(png, PdfImageOptions.Default).Own, $"{name}: rows with the file's filters");
            var doc = new PdfDocument();
            doc.AddPage(new PageSize(width, height)).Graphics.DrawImage(PdfImage.FromBytes(png), 0, 0, width, height);
            var drawn = IndependentReader.Render(TestOutput.Record(doc.ToArray()));
            Equal((width, height), (drawn.Width, drawn.Height), $"{name}: the page as it was drawn");
            int far = 0;
            for (int i = 0; i < width * height; i++)
            {
                var (r, g, b) = drawn.Pixel(i % width, i / width);
                int at = i * ofColour;
                far = Math.Max(far, Math.Max(Math.Abs(r - colours[at]), Math.Max(Math.Abs(g - colours[at + (ofColour == 1 ? 0 : 1)]), Math.Abs(b - colours[at + (ofColour == 1 ? 0 : 2)]))));
            }
            True(far <= 1, $"{name}: a pixel is {far} away from the file's");
        }
    }

    [Fact]
    public static void APageOfTextALogoAndNoiseAreStoredAsBeforeToTheByte()
    {
        const int width = 500, height = 300;
        byte[] opacity = SoftEdge(width, height);
        foreach (var (name, colorType, bits, key) in Kinds)
            foreach (var (kind, filter) in new[] { ("page", -1), ("page", 0), ("noise", -1), ("noise", 1), ("photo", 0) })
            {
                // A page compresses to under three eighths as it is, and is compressed again more thoroughly, as before; noise gains
                // nothing by any filter; and a photo whose file gave its rows no filter has none to use.
                string what = $"{name}, {kind}, filter {filter}";
                byte[] png = File(width, height, colorType, bits, Samples(kind, width, height, Colours(colorType)), colorType is 4 or 6 ? opacity : null, _ => filter, key);
                var before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
                var picture = PngReader.Read(png, PdfImageOptions.Default);
                True(!picture.Own && picture.Pixels.Span.SequenceEqual(before.Pixels.Span), $"{what}: the colours, to the byte");
                Equal((before.PixelsHow, before.AlphaHow), (picture.PixelsHow, picture.AlphaHow), $"{what}: and nothing more was given to a compressor");
                if (kind == "page") True(picture.PixelsHow.Level > 3, $"{what}: compressed again as it is: {picture.PixelsHow}");
            }
        // Small colours, of 64 KB at most, are compressed once at the closest level, as before; and an interlaced picture has no rows to filter.
        foreach (var (name, colorType, bits, key) in Kinds)
        {
            int small = colorType is 0 or 4 ? 256 : 147;
            foreach (byte[] png in new[]
            {
                File(small, 148, colorType, bits, Samples("photo", small, 148, Colours(colorType)), colorType is 4 or 6 ? SoftEdge(small, 148) : null, _ => -1, key),
                HostileFiles.Png(new HostileFiles.Picture(width, height, colorType, 8, true, Samples("photo", width, height, colorType switch { 0 => 1, 2 => 3, 4 => 2, _ => 4 }).Select(b => (int)b).ToArray()), new Random(5)),
            })
            {
                var before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
                var picture = PngReader.Read(png, PdfImageOptions.Default);
                True(!picture.Own && picture.Pixels.Span.SequenceEqual(before.Pixels.Span), $"{name}, small or interlaced: the colours, to the byte");
                Equal(before.PixelsHow, picture.PixelsHow, $"{name}, small or interlaced: compressed as before");
            }
        }
    }

    /// <summary>
    /// A grey picture with a transparency channel, made so that the trial says the file's filters gain where they do not.
    /// Outside the places where the trial looks, a row of noise as it is and a row of nothing, stored as its difference from
    /// the noise above, take turns: as they are that is half noise, and filtered it is all noise. Where the trial looks, each
    /// row is the row above and one more, stored as that difference, which is nothing when it is filtered and noise as it is;
    /// its opacity is noise, so that the file is as long for it as for any other row, and a quarter of the file's data is
    /// reached where a quarter of the rows is.
    /// </summary>
    /// <param name="gain">True for a picture whose filtered rows are the shorter after all: noise in place of the rows of nothing.</param>
    private static byte[] Misleading(int width, int height, bool gain = false)
    {
        var random = new Random(7);
        // A place starts up to a piece of decoded rows, and one of the file's data, before its quarter of the rows.
        int perPlace = Math.Max(1, (int)Math.Min(PngReader.SampleLength, (long)width * height / PngReader.RefilterTrialPart) / PngReader.Places / width) + 1;
        int early = (65_536 + 8_192) / (2 * width + 1) + 10;
        using var rows = new MemoryStream();
        byte[] row = new byte[width * 2], above = new byte[row.Length];
        for (int y = 0; y < height; y++)
        {
            int quarter = (y + early) / (height / 4), from = quarter * (height / 4) - early;
            bool looked = quarter is 1 or 2 or 3 && y >= from && y < from + early + perPlace + 10;
            bool nothing = !looked && !gain && y % 2 == 1;
            for (int x = 0; x < width; x++)
            {
                row[x * 2] = looked ? (byte)(above[x * 2] + 1) : nothing ? (byte)0 : (byte)random.Next(256);
                row[x * 2 + 1] = looked ? (byte)random.Next(256) : (byte)255;
            }
            rows.Write(Filtered(row, above, looked || nothing ? 2 : 0, 2));
            (row, above) = (above, row);
        }
        return HostileFiles.Png(width, height, 4, 8, false, HostileFiles.Zlib(rows.ToArray(), 6), dataChunk: 8_192);
    }

    [Fact]
    public static void WhenTheTrialIsWrongThePassIsGivenUpAndThePictureIsStoredAsBefore()
    {
        const int width = 600, height = 2_000;
        byte[] png = Misleading(width, height);
        var before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
        var picture = PngReader.Read(png, PdfImageOptions.Default);
        var how = picture.PixelsHow;
        True(how.First * 8 > how.Samples * 3, $"the colours do not compress to three eighths as they are: {how}");
        True(!picture.Own && picture.Pixels.Span.SequenceEqual(before.Pixels.Span) && picture.Alpha!.Value.Span.SequenceEqual(before.Alpha!.Value.Span), "stored as before, to the byte");
        // The filtered rows were begun, so the trial said that they gain; and they were given up when they had come to what the
        // colours take as they are, which is before the last row: nothing is compressed a third time to have that again.
        // (No row is filtered after that one, though the pass goes on to the last row for the opacity, which is compressed again in it.)
        True(how.Given > how.Samples + how.Samples / 2 && how.Given < how.Samples + how.Samples * 17 / 20, $"given up on the way: {how}");
        True(picture.AlphaHow!.Value.Level > 3, $"the opacity is compressed again: {picture.AlphaHow}");
        Equal((before.PixelsHow.First, 3, 0L), (how.First, how.Level, how.LeftHeld), $"what was kept is what the first pass made: {how}");
        Equal(before.AlphaHow, picture.AlphaHow, "the opacity was compressed as before");

        // The same picture without the rows that the filters make longer: the trial is right, and the filtered rows are kept.
        png = Misleading(width, height, gain: true);
        before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
        picture = PngReader.Read(png, PdfImageOptions.Default);
        True(picture.Own && picture.Pixels.Length < before.Pixels.Length && ColoursOf(picture).AsSpan().SequenceEqual(ImageWorkTests.Inflated(before.Pixels.ToArray())), $"kept where they are the shorter: {picture.PixelsHow}");
    }

    /// <summary>
    /// A grey picture with an opacity of noise whose trial says that the filtered rows come to next to nothing, and they come
    /// to as much as the grey as it is. Where the trial looks, a row is the row above and one more, stored as that
    /// difference; every other row is noise as it is. The file is half as long for a row of the first kind, so the places
    /// are found by what the rows before them take in the file, as the reader finds them.
    /// </summary>
    private static byte[] LongerThanItsTrialSays(int width, int height)
    {
        var random = new Random(9);
        int perPlace = Math.Max(1, (int)Math.Min(PngReader.SampleLength, (long)width * height / PngReader.RefilterTrialPart) / PngReader.Places / width) + 1;
        // A place may start up to a piece of rows and a chunk of the file before its part of the file's data: 100,000 bytes are more.
        // (A place has a row more than its part of the trial's rows, so rows of 4,000 bytes leave three places of the four.)
        int lead = 100_000 / width + 1, band = lead + perPlace + 10, places = Math.Min(PngReader.Places, PngReader.SampleLength / (perPlace * width));
        long total = (long)places * band * width + (height - (long)places * band) * 2 * width, taken = 0;
        using var rows = new MemoryStream();
        byte[] row = new byte[width * 2], above = new byte[row.Length];
        for (int y = 0, next = 1, until = band; y < height; y++)
        {
            if (y > until && next < places && taken >= total * next / places - 100_000) (until, next) = (y + band, next + 1);
            bool looked = y > 0 && y <= until;
            for (int x = 0; x < width; x++)
            {
                row[x * 2] = looked ? (byte)(above[x * 2] + 1) : (byte)random.Next(256);
                row[x * 2 + 1] = (byte)random.Next(256);
            }
            rows.Write(Filtered(row, above, looked ? 2 : 0, 2));
            taken += looked ? width : 2 * width;
            (row, above) = (above, row);
        }
        return HostileFiles.Png(width, height, 4, 8, false, HostileFiles.Zlib(rows.ToArray(), 1), dataChunk: 8_192);
    }

    /// <summary>
    /// A grey picture with a transparency channel whose grey is noise as it is, and half of that with its file's filter: the
    /// left half of every row is noise, and the right half is the row above and one more, stored as that difference.
    /// </summary>
    /// <param name="noisyOpacity">True for an opacity of noise, which takes half of what the picture may hold.</param>
    private static byte[] HalfWithFilters(int width, int height, bool noisyOpacity)
    {
        var random = new Random(8);
        using var rows = new MemoryStream();
        byte[] row = new byte[width * 2], above = new byte[row.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                row[x * 2] = x < width / 2 || y == 0 ? (byte)random.Next(256) : (byte)(above[x * 2] + 1);
                row[x * 2 + 1] = noisyOpacity ? (byte)random.Next(256) : (byte)255;
            }
            rows.Write(Filtered(row, above, 2, 2));
            (row, above) = (above, row);
        }
        return HostileFiles.Png(width, height, 4, 8, false, HostileFiles.Zlib(rows.ToArray(), 1), dataChunk: 8_192);
    }

    /// <summary>Loads a picture, and says how it was stored, what that allocated and what the picture is when decoded.</summary>
    private static (PngReader.Picture Picture, PngReader.Picture Before, long Allocated, long Decoded) Loaded(byte[] png, int width, int height)
    {
        PngReader.Picture? picture = null;
        var (_, bytes) = ThreadCpu.Cost(() => picture = PngReader.Read(png, PdfImageOptions.Default));
        return (picture!, PngReader.Read(png, PdfImageOptions.Default, asBefore: true), bytes, height * (width * 2 + 1L));
    }

    [Fact]
    public static void TheFilteredRowsTakeNoMoreRoomThanIsLeftOfWhatAPictureMayHoldOr8MB()
    {
        // 20 MB of grey that does not compress as it is, and an opacity of noise: of the one and a quarter times the decoded
        // picture that may be held, the opacity and what the first pass made of the grey leave under 5 MB, so there are the
        // 8 MB that any picture has. The trial says that the filtered rows fit; they come to 20 MB. The pass is given up when
        // it has made 8 MB, which is two fifths of the way down, and the picture is stored as before.
        const int width = 4_000, height = 5_000;
        var (picture, before, allocated, decoded) = Loaded(LongerThanItsTrialSays(width, height), width, height);
        var how = picture.PixelsHow;
        True(!picture.Own && picture.Pixels.Span.SequenceEqual(before.Pixels.Span), $"stored as before, to the byte: {how}");
        True(how.Given > how.Samples + how.Samples / 4 && how.Given < how.Samples + how.Samples / 2, $"given up on the way: {how}");
        long mayAllocate = decoded + decoded / 4 + PngReader.FilteredMayTake + (2 << 20);
        True(allocated <= mayAllocate, $"loading allocated {allocated:N0} bytes, and may allocate {mayAllocate:N0}: one and a quarter times the picture of {decoded:N0}, 8 MB and 2 MB");
    }

    [Fact]
    public static void APassThatTheTrialSeesFailIsNotBegun()
    {
        // The same sizes, and filtered rows that come to half of the grey everywhere, which is 10 MB: the trial says so, there
        // is room for 8 MB, and the pass is not begun. Nothing is given to a compressor for it, and nothing allocated.
        const int width = 4_000, height = 5_000;
        var (picture, before, allocated, decoded) = Loaded(HalfWithFilters(width, height, noisyOpacity: true), width, height);
        True(!picture.Own && picture.Pixels.Span.SequenceEqual(before.Pixels.Span), $"stored as before, to the byte: {picture.PixelsHow}");
        Equal(before.PixelsHow, picture.PixelsHow, "the grey was given to a compressor once, as before");
        True(allocated <= decoded + decoded / 4 + (2 << 20), $"loading allocated {allocated:N0} bytes for a picture of {decoded:N0}: one and a quarter times that, and 2 MB");

        // With an opacity that takes next to nothing there is room for the 10 MB, and they are kept.
        (picture, before, _, _) = Loaded(HalfWithFilters(width, height, noisyOpacity: false), width, height);
        True(picture.Own && picture.Pixels.Length * 10L < before.Pixels.Length * 6L, $"kept: {picture.Pixels.Length:N0} bytes for {before.Pixels.Length:N0}");
        True(ColoursOf(picture).AsSpan().SequenceEqual(ImageWorkTests.Inflated(before.Pixels.ToArray())), "the same grey");
    }

    [Fact]
    public static void ASmallPictureHasRoomForItsFilteredRowsWhateverItsOpacity()
    {
        // One and a quarter times a small picture leave little beside the pieces it is worked in, and nothing when its opacity
        // does not compress: the 8 MB that any picture has are what its filtered rows are held in.
        var random = new Random(4);
        foreach (var (width, height) in new[] { (400, 300), (640, 480), (1_000, 700) })
            foreach (bool noisy in new[] { false, true })
                foreach (int colorType in new[] { 6, 4 })
                {
                    string what = $"{width} x {height}, colour type {colorType}, opacity {(noisy ? "of noise" : "with a soft edge")}";
                    byte[] opacity = SoftEdge(width, height);
                    if (noisy) random.NextBytes(opacity);
                    byte[] colours = Samples("photo", width, height, Colours(colorType));
                    byte[] png = File(width, height, colorType, 8, colours, opacity, _ => -1);
                    long decoded = height * (width * (Colours(colorType) + 1) + 1L);
                    PngReader.Picture? picture = null;
                    var (_, allocated) = ThreadCpu.Cost(() => picture = PngReader.Read(png, PdfImageOptions.Default));
                    var before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
                    True(picture!.Own && ColoursOf(picture).AsSpan().SequenceEqual(colours), $"{what}: the colours with the file's filters: {picture.PixelsHow}");
                    True(picture.Pixels.Length * 10L < before.Pixels.Length * 8L, $"{what}: {picture.Pixels.Length:N0} bytes of colours for {before.Pixels.Length:N0} before");
                    True(picture.Alpha!.Value.Span.SequenceEqual(before.Alpha!.Value.Span), $"{what}: the opacity as before");
                    long mayAllocate = decoded + decoded / 4 + PngReader.FilteredMayTake + (2 << 20);
                    True(allocated <= mayAllocate, $"{what}: loading allocated {allocated:N0} bytes, and may allocate {mayAllocate:N0}");
                }
    }

    [Fact]
    public static void TheGuidesPhotoTakesWhatTheGuideSays()
    {
        // docs/guide/images.md, "A photo in a PNG file with a transparency channel": the numbers there are these.
        PinnedCompression.Require();
        const int width = 1_000, height = 700;
        byte[] png = File(width, height, 6, 8, Samples("photo", width, height, 3), SoftEdge(width, height), _ => -1);
        var before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
        var picture = PngReader.Read(png, PdfImageOptions.Default);
        Equal((1_230_773, 1_013_852, 1_764_439), (png.Length, picture.Pixels.Length, before.Pixels.Length), "the file, its colours in the PDF, and what they took before");
    }

    [Fact]
    public static void ARowWithAFilterThatIsNoneIsWrittenWithNoFilter()
    {
        // A number above 4 in front of a row is no filter, and such a row has always been read as it is. It is written as
        // "none" in the PDF, where a reader would refuse a filter it does not know.
        const int width = 500, height = 300;
        byte[] colours = Samples("photo", width, height, 3), opacity = SoftEdge(width, height);
        byte[] rows = ImageWorkTests.Inflated(HostileFiles.DataOf(File(width, height, 6, 8, colours, opacity, _ => 1)));
        // Rows 100 to 104 say 9: their bytes are then their samples, differences as they were written.
        for (int y = 100; y < 105; y++) rows[y * (width * 4 + 1)] = 9;
        byte[] png = HostileFiles.Png(width, height, 6, 8, false, HostileFiles.Zlib(rows, 6));
        var before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
        var picture = PngReader.Read(png, PdfImageOptions.Default);
        True(picture.Own, "rows with the file's filters");
        True(ColoursOf(picture).AsSpan().SequenceEqual(ImageWorkTests.Inflated(before.Pixels.ToArray())), "the same colours as before");
        byte[] made = ImageWorkTests.Inflated(picture.Pixels.ToArray());
        Equal("1 0 0 1", string.Join(" ", new[] { 99, 100, 104, 105 }.Select(y => made[y * (width * 3 + 1)])), "the filters of rows 99, 100, 104 and 105");
    }

    [Fact]
    public static void ARowIsFilteredAsAFileFiltersIt()
    {
        var random = new Random(3);
        foreach (int bytesPerPixel in new[] { 1, 3 })
            foreach (int length in new[] { 1, 2, 3, 4, 7, 300 })
                for (int filter = 0; filter <= 6; filter++)
                {
                    string what = $"filter {filter}, {length} bytes, {bytesPerPixel} to a pixel";
                    byte[] row = new byte[length], above = new byte[length], made = new byte[length];
                    random.NextBytes(row);
                    random.NextBytes(above);
                    byte[] expected = Filtered(row, above, filter > 4 ? 0 : filter, bytesPerPixel)[1..];
                    PngReader.Filter(row, above, filter, bytesPerPixel, made);
                    True(made.AsSpan().SequenceEqual(expected), what);
                    byte[] back = (byte[])made.Clone();
                    PngReader.Unfilter(back, above, filter, bytesPerPixel);
                    True(back.AsSpan().SequenceEqual(row), $"{what}: and back");
                    // Written over the row above, as the rows of a picture are, and over the row itself, as the rows of the trial are.
                    byte[] over = (byte[])above.Clone();
                    PngReader.Filter(row, over, filter, bytesPerPixel, over);
                    True(over.AsSpan().SequenceEqual(expected), $"{what}: over the row above");
                    over = (byte[])row.Clone();
                    PngReader.Filter(over, above, filter, bytesPerPixel, over);
                    True(over.AsSpan().SequenceEqual(expected), $"{what}: over the row itself");
                }
    }
}

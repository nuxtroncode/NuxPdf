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
        True(how.Given > how.Samples + how.Samples / 2 && how.Given < 2 * how.Samples, $"given up on the way: {how}");
        Equal((before.PixelsHow.First, 3, 0L), (how.First, how.Level, how.LeftHeld), $"what was kept is what the first pass made: {how}");
        Equal(before.AlphaHow, picture.AlphaHow, "the opacity was compressed as before");

        // The same picture without the rows that the filters make longer: the trial is right, and the filtered rows are kept.
        png = Misleading(width, height, gain: true);
        before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
        picture = PngReader.Read(png, PdfImageOptions.Default);
        True(picture.Own && picture.Pixels.Length < before.Pixels.Length && ColoursOf(picture).AsSpan().SequenceEqual(ImageWorkTests.Inflated(before.Pixels.ToArray())), $"kept where they are the shorter: {picture.PixelsHow}");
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
        return HostileFiles.Png(width, height, 4, 8, false, HostileFiles.Zlib(rows.ToArray(), 6), dataChunk: 8_192);
    }

    [Fact]
    public static void TheFilteredRowsTakeNoMoreRoomThanIsLeftOfWhatAPictureMayHold()
    {
        // 6 MB of grey that does not compress as it is, and an opacity of noise: of the one and a quarter times the decoded
        // picture that may be held, the opacity and what the first pass made of the grey leave a quarter of its length.
        // less what is worked with. The filtered rows come to half: the pass is given up when it has made what there is room
        // for, which is before it is half way down.
        const int width = 1_500, height = 4_000;
        byte[] png = HalfWithFilters(width, height, noisyOpacity: true);
        long decoded = height * (width * 2 + 1L);
        PngReader.Picture? picture = null;
        var (_, bytes) = ThreadCpu.Cost(() => picture = PngReader.Read(png, PdfImageOptions.Default));
        var before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
        var how = picture!.PixelsHow;
        True(!picture.Own && picture.Pixels.Span.SequenceEqual(before.Pixels.Span), $"stored as before, to the byte: {how}");
        True(how.Given > how.Samples + how.Samples / 4 && how.Given < how.Samples + how.Samples / 2, $"given up on the way: {how}");
        True(bytes <= decoded + decoded / 4 + (2 << 20), $"loading allocated {bytes:N0} bytes for a picture of {decoded:N0}: one and a quarter times that, and 2 MB");

        // With an opacity that takes next to nothing there is room, and the same grey is kept filtered, at half.
        png = HalfWithFilters(width, height, noisyOpacity: false);
        (_, bytes) = ThreadCpu.Cost(() => picture = PngReader.Read(png, PdfImageOptions.Default));
        before = PngReader.Read(png, PdfImageOptions.Default, asBefore: true);
        True(picture.Own && picture.Pixels.Length * 10L < before.Pixels.Length * 6L, $"kept: {picture.Pixels.Length:N0} bytes for {before.Pixels.Length:N0}");
        True(ColoursOf(picture).AsSpan().SequenceEqual(ImageWorkTests.Inflated(before.Pixels.ToArray())), "the same grey");
        True(bytes <= decoded + decoded / 4 + (2 << 20), $"loading allocated {bytes:N0} bytes for a picture of {decoded:N0}: one and a quarter times that, and 2 MB");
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

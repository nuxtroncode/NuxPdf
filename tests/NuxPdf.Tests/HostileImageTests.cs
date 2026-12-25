using System.Diagnostics;
using System.Security.Cryptography;
using NuxPdf;
using NuxPdf.Imaging;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Image files that are damaged, or that claim more than they hold: each is refused when it is loaded, with
/// <see cref="PdfNotSupportedException"/>, or it works; neither takes long, or memory out of proportion to the
/// file. And the limits on the size of an image: where they are, what they say, how they are raised.
/// </summary>
public static class HostileImageTests
{
    /// <summary>What an action threw, how long it took, and how much its thread allocated for it.</summary>
    private static (Exception? Thrown, double Seconds, long Allocated) Cost(Action action)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        var thrown = Record.Exception(action);
        return (thrown, watch.Elapsed.TotalSeconds, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>The message of the <see cref="PdfNotSupportedException"/> that loading the file throws.</summary>
    private static string Refused(byte[] file, PdfImageOptions? limits = null)
    {
        var thrown = Record.Exception(() => limits is null ? PdfImage.FromBytes(file) : PdfImage.FromBytes(file, limits));
        True(thrown is PdfNotSupportedException, $"the file is refused with PdfNotSupportedException: {thrown?.GetType().Name ?? "it was loaded"}: {thrown?.Message}");
        return thrown!.Message;
    }

    /// <summary>
    /// The image as a document stores it: its data as it is in the file, and its samples and its opacity as NuxPdf's
    /// own reader decodes them, row filters undone, a sample of fewer than 8 bits as the byte a reader shows for it.
    /// </summary>
    internal static (PdfDictionary Dictionary, byte[] Data, byte[]? Mask, byte[] Samples, byte[]? Opacity) Stored(PdfImage image)
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawImage(image, 0, 0, 10, 10);
        var stored = (PdfStream)doc.Pages[^1].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
        var mask = stored.Dictionary.Get("SMask") as PdfStream;
        bool jpeg = stored.Dictionary.GetName("Filter") == "DCTDecode";
        byte[] samples = jpeg ? stored.RawData.ToArray() : stored.Decode();
        int bits = stored.Dictionary.GetInt("BitsPerComponent");
        if (stored.Dictionary.Get("ColorSpace") is PdfArray space) samples = Coloured(samples, stored.Dictionary.GetInt("Width"), bits, space);
        else if (bits < 8) samples = HostileFiles.EightBits(samples, stored.Dictionary.GetInt("Width"), bits);
        return (stored.Dictionary, stored.RawData.ToArray(), mask?.RawData.ToArray(), samples, mask?.Decode());
    }

    /// <summary>
    /// Rows of samples that name colours, as a reader of the PDF shows them: three bytes a pixel, looked up in the
    /// colours of the indexed colour space. It has whole colours, no more than a sample has values, says which its
    /// last is, and has one for every sample of the rows: a reader is not left to choose a colour for any.
    /// </summary>
    internal static byte[] Coloured(byte[] rows, int width, int bits, PdfArray space)
    {
        byte[] colours = space.Count == 4 && space[3] is PdfString lookup ? lookup.Bytes : [];
        Equal(("Indexed", "DeviceRGB", colours.Length / 3 - 1.0, 0), ((space[0] as PdfName)?.Value, (space[1] as PdfName)?.Value, space.Number(2), colours.Length % 3), "the indexed colour space");
        True(colours.Length is > 0 && colours.Length <= 3 << bits, $"{colours.Length / 3} colours for samples of {bits} bits");
        int row = (width * bits + 7) / 8;
        var rgb = new byte[rows.Length / row * width * 3];
        for (int i = 0; i < rgb.Length / 3; i++)
        {
            int at = i % width * bits, index = (rows[i / width * row + at / 8] >> (8 - bits - at % 8)) & ((1 << bits) - 1);
            True(index * 3 < colours.Length, $"sample {i} names colour {index}, and the PDF has {colours.Length / 3}");
            colours.AsSpan(index * 3, 3).CopyTo(rgb.AsSpan(i * 3));
        }
        return rgb;
    }

    /// <summary>A PNG file whose header claims a picture of this size, and that has ten bytes of data for it.</summary>
    private static byte[] Claim(long width, long height, int colorType, int bitDepth, bool interlaced = false) =>
        HostileFiles.Png(width, height, colorType, bitDepth, interlaced, HostileFiles.Zlib(new byte[10]));

    private static readonly PdfImageOptions NoLimits = new() { MaxPixels = long.MaxValue, MaxDecodedSize = long.MaxValue };

    // ---- the finding of the code review ----

    [Fact]
    public static void AQuarterMegabyteOfPngNoLongerTakesAGigabyte()
    {
        // The review's file: 8,000 by 8,000 pixels with transparency, every sample zero, 249 KB. Before
        // NUXPDF-28 loading it allocated 1.3 GB: all its rows in one array, then its samples in another.
        byte[] png = HostileFiles.PngOfZeros(8000, 8000, colorType: 6, bitDepth: 8);
        True(png.Length < 300_000, $"the file is small: {png.Length:N0} bytes");

        // Its rows are 256,008,000 bytes when they are decoded. That is more than is loaded unless the limit
        // is raised, so the file is refused at once.
        var refused = Cost(() => PdfImage.FromBytes(png));
        True(refused.Thrown is PdfNotSupportedException, $"refused: {refused.Thrown}");
        Equal("The image claims to be 8,000 by 8,000 pixels, 244 MB when decoded. Images of more than 128 MB when decoded are not loaded. " +
            "Raise PdfImageOptions.MaxDecodedSize if this image is one you trust.", refused.Thrown!.Message);
        True(refused.Allocated < 2_000_000 && refused.Seconds < 10, $"refused at once: {refused.Allocated:N0} bytes, {refused.Seconds:F1} s");

        // With the limit raised it is loaded: a row is read, converted and compressed again before the next
        // one, and what is held is two rows and the compressed result.
        PdfImage? image = null;
        var cost = Cost(() => image = PdfImage.FromBytes(png, new PdfImageOptions { MaxDecodedSize = 256_008_000 }));
        True(cost.Thrown is null, $"with the limit raised to what the picture is, the file is loaded: {cost.Thrown}");
        Equal((8000, 8000), (image!.PixelWidth, image.PixelHeight), "the size of the picture");
        True(cost.Allocated < 16_000_000, $"loaded without much memory: {cost.Allocated:N0} bytes allocated");
        True(cost.Seconds < 60, $"loaded in {cost.Seconds:F1} s");
        True(Record.Exception(() => PdfImage.FromBytes(png, new PdfImageOptions { MaxDecodedSize = 256_007_999 })) is PdfNotSupportedException, "and with one byte less it is not");

        // An application that takes pictures from strangers asks for less, and the file is refused for its pixels.
        refused = Cost(() => PdfImage.FromBytes(png, new PdfImageOptions { MaxPixels = 25_000_000 }));
        True(refused.Thrown is PdfNotSupportedException, $"refused under a lower limit: {refused.Thrown}");
        Equal("The image claims to be 8,000 by 8,000 pixels, 64,000,000 in all. Images of more than 25,000,000 pixels are not loaded. " +
            "Raise PdfImageOptions.MaxPixels if this image is one you trust.", refused.Thrown!.Message);
        True(refused.Allocated < 2_000_000 && refused.Seconds < 10, $"refused at once: {refused.Allocated:N0} bytes, {refused.Seconds:F1} s");
    }

    // ---- the limits a developer can raise ----

    [Fact]
    public static void TheLimitOnPixelsIsExactAndCanBeRaised()
    {
        var limits = new PdfImageOptions { MaxPixels = 10_000 };
        byte[] atTheLimit = HostileFiles.PngOfZeros(100, 100, 2, 8), over = HostileFiles.PngOfZeros(101, 100, 2, 8);

        Equal(100, PdfImage.FromBytes(atTheLimit, limits).PixelWidth, "an image of exactly the limit is loaded");
        Equal("The image claims to be 101 by 100 pixels, 10,100 in all. Images of more than 10,000 pixels are not loaded. " +
            "Raise PdfImageOptions.MaxPixels if this image is one you trust.", Refused(over, limits));
        Equal(101, PdfImage.FromBytes(over, new PdfImageOptions { MaxPixels = 10_100 }).PixelWidth, "the limit raised");
        Equal(101, PdfImage.FromBytes(over).PixelWidth, "the limits of the library");

        // The same from a stream and from a file.
        Throws<PdfNotSupportedException>(() => PdfImage.FromStream(new MemoryStream(over), limits));
        Equal(100, PdfImage.FromStream(new MemoryStream(atTheLimit), limits).PixelWidth);
        string path = Path.Combine(Path.GetTempPath(), $"nuxpdf-limit-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, over);
        try
        {
            Throws<PdfNotSupportedException>(() => PdfImage.FromFile(path, limits));
            Equal(101, PdfImage.FromFile(path, new PdfImageOptions { MaxPixels = 10_100 }).PixelWidth);
        }
        finally { File.Delete(path); }

        // JPEG: the header gives the size, and the same limit is applied to it.
        byte[] photo = File.ReadAllBytes(Asset("photo.jpg"));
        Equal(200, PdfImage.FromBytes(photo, new PdfImageOptions { MaxPixels = 200 * 100 }).PixelWidth, "a photo of exactly the limit");
        Equal("The image claims to be 200 by 100 pixels, 20,000 in all. Images of more than 19,999 pixels are not loaded. " +
            "Raise PdfImageOptions.MaxPixels if this image is one you trust.", Refused(photo, new PdfImageOptions { MaxPixels = 200 * 100 - 1 }));
    }

    [Fact]
    public static void TheLimitOnDecodedBytesIsExactAndCanBeRaised()
    {
        // What is counted is the larger of two: the rows as the file stores them, with a byte before each that
        // says how the row is filtered, and the samples as they are put into the PDF.
        // With transparency, 8 bits: 100 rows of 400 bytes and one, 40,100; in the PDF 100 x 100 x 4 = 40,000.
        byte[] rgba = HostileFiles.PngOfZeros(100, 100, 6, 8);
        Equal(100, PdfImage.FromBytes(rgba, new PdfImageOptions { MaxDecodedSize = 40_100 }).PixelWidth, "an image of exactly the limit is loaded");
        Equal("The image claims to be 100 by 100 pixels, 40,100 bytes when decoded. Images of more than 40,099 bytes when decoded are not loaded. " +
            "Raise PdfImageOptions.MaxDecodedSize if this image is one you trust.", Refused(rgba, new PdfImageOptions { MaxDecodedSize = 40_099 }));
        Equal(100, PdfImage.FromBytes(rgba, new PdfImageOptions { MaxDecodedSize = 80_000 }).PixelWidth, "the limit raised");

        // Two colours, one bit a pixel: 100 rows of 100 bytes and one, 10,100; in the PDF three bytes a pixel, 240,000.
        byte[] twoColours = HostileFiles.PngOfZeros(800, 100, 3, 1, palette: new byte[6]);
        Equal(800, PdfImage.FromBytes(twoColours, new PdfImageOptions { MaxDecodedSize = 240_000 }).PixelWidth, "counted as it is put into the PDF");
        True(Refused(twoColours, new PdfImageOptions { MaxDecodedSize = 239_999 }).Contains("240,000 bytes when decoded"), "one byte less than the PDF takes");

        // A grey picture of fewer than 8 bits is in the PDF as the file has it (NUXPDF-68), and still counts as it
        // did, a byte for each pixel and another for its opacity when it has a transparent colour: a picture that
        // was refused is refused, before anything is done with it.
        byte[] bits = HostileFiles.PngOfZeros(800, 100, 0, 1), keyed = HostileFiles.PngOfZeros(800, 100, 0, 1, transparency: [0, 1]);
        Equal(800, PdfImage.FromBytes(bits, new PdfImageOptions { MaxDecodedSize = 80_000 }).PixelWidth, "one bit a pixel, counted as a byte a pixel");
        True(Refused(bits, new PdfImageOptions { MaxDecodedSize = 79_999 }).Contains("80,000 bytes when decoded"), "one byte less than it counts for");
        Equal(800, PdfImage.FromBytes(keyed, new PdfImageOptions { MaxDecodedSize = 160_000 }).PixelWidth, "one bit a pixel and its opacity");
        True(Refused(keyed, new PdfImageOptions { MaxDecodedSize = 159_999 }).Contains("160,000 bytes when decoded"), "one byte less than it counts for");
        // The picture of the review: 100 megapixels of one bit with a transparent colour in a file of 33 KB, which
        // counts for 191 MB and is refused at the default limits before a byte of it is expanded.
        byte[] large = HostileFiles.PngOfZeros(10_000, 10_000, 0, 1, transparency: [0, 1]);
        string? said = null;
        var (seconds, allocated) = ThreadCpu.Cost(() => said = Refused(large));
        True(said!.Contains("191 MB when decoded") && allocated < 200_000, $"refused at once: {allocated:N0} bytes: {said}");

        // From a megabyte on, the message counts in megabytes, of 1,048,576 bytes: 5,000 rows of 30,001 bytes.
        Equal("The image claims to be 10,000 by 5,000 pixels, 143 MB when decoded. Images of more than 128 MB when decoded are not loaded. " +
            "Raise PdfImageOptions.MaxDecodedSize if this image is one you trust.", Refused(Claim(10_000, 5_000, 2, 8)));
        // Unless that would give the same number twice: then it counts in bytes.
        Equal("The image claims to be 1,000 by 1,000 pixels, 3,001,000 bytes when decoded. Images of more than 3,000,000 bytes when decoded are not loaded. " +
            "Raise PdfImageOptions.MaxDecodedSize if this image is one you trust.", Refused(Claim(1000, 1000, 2, 8), new PdfImageOptions { MaxDecodedSize = 3_000_000 }));
        Equal("The image claims to be 1,000 by 1,000 pixels, 3 MB when decoded. Images of more than 100,000 bytes when decoded are not loaded. " +
            "Raise PdfImageOptions.MaxDecodedSize if this image is one you trust.", Refused(Claim(1000, 1000, 2, 8), new PdfImageOptions { MaxDecodedSize = 100_000 }));
        // The line is at 1,048,576 bytes, not at a million (NUXPDF-85, point 4a).
        Equal("1,048,575 bytes", PngReader.Size(1_048_575));
        Equal("1 MB", PngReader.Size(1_048_576));
        Equal("1,000,000 bytes", PngReader.Size(1_000_000));
        Equal("The image claims to be 1,000 by 1,000 pixels, 3 MB when decoded. Images of more than 1,040,000 bytes when decoded are not loaded. " +
            "Raise PdfImageOptions.MaxDecodedSize if this image is one you trust.", Refused(Claim(1000, 1000, 2, 8), new PdfImageOptions { MaxDecodedSize = 1_040_000 }));
        InTime(seconds < 0.5, $"the picture of 100 megapixels was refused at once: {seconds:F2} s");
    }

    [Fact]
    public static void TheLimitsOfTheLibraryAreTheOnesTheDocumentationGives()
    {
        Equal(100_000_000L, PdfImageOptions.Default.MaxPixels, "pixels");
        Equal(128L * 1024 * 1024, PdfImageOptions.Default.MaxDecodedSize, "decoded bytes: 128 MB");
        Equal(100_000_000L, new PdfImageOptions().MaxPixels, "pixels of limits that say nothing");
        Equal(134_217_728L, new PdfImageOptions { MaxPixels = 5 }.MaxDecodedSize, "decoded bytes of limits that give the pixels only");
        Equal(0, WritableMembers(typeof(PdfImageOptions)).Count, "limits cannot be changed once they are made, so one object can be shared");

        // They are what a load without limits uses. A file that claims a picture within them is read, and is
        // found to be cut short; one that claims more is refused for its size.
        const string cutShort = "PNG image data is truncated";
        True(Refused(Claim(10_000, 10_000, 0, 1)).StartsWith(cutShort), "100,000,000 pixels are within the limit");
        True(Refused(Claim(10_000, 10_001, 0, 1)).Contains("Images of more than 100,000,000 pixels are not loaded"), "100,010,000 pixels are beyond it");
        True(Refused(Claim(4096, 10_921, 2, 8)).StartsWith(cutShort), "10,921 rows of 12,289 bytes, 134,208,169 in all, are within the limit");
        Equal("The image claims to be 4,096 by 10,922 pixels, 134,220,458 bytes when decoded. Images of more than 134,217,728 bytes when decoded are not loaded. " +
            "Raise PdfImageOptions.MaxDecodedSize if this image is one you trust.", Refused(Claim(4096, 10_922, 2, 8)));
        True(Refused(HostileFiles.Jpeg(10_000, 10_000, 3, 90_000)).Contains("cut short or its header is damaged"), "a JPEG of 100,000,000 pixels is within the limit");
        True(Refused(HostileFiles.Jpeg(10_000, 10_001, 3, 90_000)).Contains("Images of more than 100,000,000 pixels are not loaded"), "a JPEG of 100,010,000 pixels is beyond it");

        // A limit is a number of pixels or bytes: one at least. The exception names the property that was set.
        foreach (long tooFew in new[] { 0L, -1L, long.MinValue })
        {
            var pixels = Record.Exception(() => new PdfImageOptions { MaxPixels = tooFew }) as ArgumentOutOfRangeException;
            Equal("MaxPixels", pixels?.ParamName, $"MaxPixels = {tooFew}");
            Equal(tooFew, (long?)pixels!.ActualValue, "and gives the value");
            var size = Record.Exception(() => new PdfImageOptions { MaxDecodedSize = tooFew }) as ArgumentOutOfRangeException;
            Equal("MaxDecodedSize", size?.ParamName, $"MaxDecodedSize = {tooFew}");
        }
        Equal(1L, new PdfImageOptions { MaxPixels = 1, MaxDecodedSize = 1 }.MaxPixels);
        // And limits are given or left out, not null.
        byte[] logo = File.ReadAllBytes(Asset("logo.png"));
        Throws<ArgumentNullException>(() => PdfImage.FromBytes(logo, null!));
        Throws<ArgumentNullException>(() => PdfImage.FromStream(new MemoryStream(logo), null!));
        Throws<ArgumentNullException>(() => PdfImage.FromFile(Asset("logo.png"), null!));
        Throws<ArgumentNullException>(() => PdfImage.FromBytes(null!, PdfImageOptions.Default));
    }

    // ---- the limits that are fixed ----

    [Fact]
    public static void NoSideOfAnImageIsLongerThanAMillionPixels()
    {
        Equal(1_000_000, PngReader.MostPixelsOnASide, "the limit");
        Equal(1_000_000, PdfImage.FromBytes(HostileFiles.PngOfZeros(1_000_000, 1, 0, 8)).PixelWidth, "a row of a million pixels is loaded");
        Equal(1_000_000, PdfImage.FromBytes(HostileFiles.PngOfZeros(1, 1_000_000, 0, 8)).PixelHeight, "and a column of a million");
        // Whatever the limits of the caller: two rows are held while an image is read, and this is what bounds them.
        Equal("The image claims to be 1,000,001 by 1 pixels. An image with a side of more than 1,000,000 pixels is not loaded.",
            Refused(HostileFiles.PngOfZeros(1_000_001, 1, 0, 8), NoLimits));
        Equal("The image claims to be 1 by 4,294,967,295 pixels. An image with a side of more than 1,000,000 pixels is not loaded.",
            Refused(Claim(1, 4_294_967_295, 0, 8), NoLimits));
        Equal("Could not read the PNG header.", Refused(Claim(0, 5, 0, 8)));
    }

    [Fact]
    public static void AnImageOfMoreThanTwoThousandMegabytesCannotBePutIntoAPdf()
    {
        // With every limit of the caller out of the way, one remains: the image is one object of the PDF.
        Equal(2_000_000_000L, PngReader.MostBytesOfPixels, "the limit");
        True(Refused(Claim(1_000_000, 666, 2, 8), NoLimits).StartsWith("PNG image data is truncated"), "1,998,000,666 bytes are within the limit");
        Equal("The image claims to be 1,000,000 by 667 pixels, 2,001,000,667 bytes when decoded. An image of more than 2,000,000,000 bytes cannot be put into a PDF.",
            Refused(Claim(1_000_000, 667, 2, 8), NoLimits));
    }

    [Fact]
    public static void AFileCannotClaimMorePixelsThanItsDataCanHold()
    {
        // Compressed data expands to 1,032 times its length at most. A hundred bytes of it cannot hold more
        // than 103,200: that is 100 rows of 1,031 bytes and one. Nothing is made for a picture that claims
        // more; one that claims exactly that is read, and its data is found to be no picture.
        Equal(1032, PngReader.MostExpansion, "the limit");
        byte[] hundredBytes = new byte[100];
        Equal("PNG image data is truncated: the image has 103,200 bytes when decoded, and its compressed data ends or is damaged after 0.",
            Refused(HostileFiles.Png(1031, 100, 0, 8, false, hundredBytes)));
        Equal("PNG image data is truncated: the image claims to be 1,032 by 100 pixels, 103,300 bytes when decoded, and the file has 100 bytes of compressed data for them. " +
            "Compressed data cannot hold more than 1,032 times its length.", Refused(HostileFiles.Png(1032, 100, 0, 8, false, hundredBytes)));

        // The review's kind of file with a header that claims four times what its data holds: refused before
        // anything is read, at the cost of looking at the file.
        byte[] data = HostileFiles.ZlibOfZeros(4000L * 4001);
        var cost = Cost(() => PdfImage.FromBytes(HostileFiles.Png(16_000, 4000, 0, 8, false, data)));
        True(cost.Thrown is PdfNotSupportedException && cost.Thrown.Message.Contains("Compressed data cannot hold more than 1,032 times its length"), $"refused: {cost.Thrown}");
        True(cost.Allocated < 1_000_000 && cost.Seconds < 10, $"refused at once: {cost.Allocated:N0} bytes, {cost.Seconds:F1} s");
        // The same for an interlaced picture, which is read through rows of its seven passes: a file of
        // a thousand bytes that claims a million pixels a row took 44 MB for those rows before it was refused.
        cost = Cost(() => PdfImage.FromBytes(HostileFiles.Png(1_000_000, 8, 6, 16, true, HostileFiles.Zlib(new byte[1000]))));
        True(cost.Thrown is PdfNotSupportedException && cost.Thrown.Message.Contains("Compressed data cannot hold more than 1,032 times its length"), $"interlaced, refused: {cost.Thrown}");
        True(cost.Allocated < 1_000_000 && cost.Seconds < 10, $"interlaced, refused at once: {cost.Allocated:N0} bytes, {cost.Seconds:F1} s");
        // The file that expands the most there is, a picture of nothing but zeros, is not refused by this.
        Equal(4000, PdfImage.FromBytes(HostileFiles.Png(4000, 4000, 0, 8, false, data)).PixelWidth, "a picture of zeros");

        // JPEG: a picture is stored in blocks of 64 pixels, and a block takes a bit at least.
        Equal(1024, PdfImage.MostPixelsInAByteOfJpeg, "the limit for JPEG");
        Equal(1024, PdfImage.FromBytes(HostileFiles.Jpeg(1024, 1000, 3, 1000)).PixelWidth, "a JPEG of 1,024 pixels for each of its bytes");
        Equal("The JPEG image claims to be 1,025 by 1,000 pixels, and the file is 1,000 bytes long. " +
            "A JPEG file cannot hold more than 1,024 pixels for each of its bytes, so the file is cut short or its header is damaged.",
            Refused(HostileFiles.Jpeg(1025, 1000, 3, 1000)));
    }

    // ---- time and memory ----

    [Fact]
    public static void CompressedDataThatExpandsWithoutEndIsNotExpanded()
    {
        // A picture of ten by ten pixels whose compressed data expands to 400 MB. The reader asks for the 110
        // bytes the picture has and for no more, so the rest is never expanded.
        byte[] bomb = HostileFiles.Png(10, 10, 0, 8, false, HostileFiles.ZlibOfZeros(400_000_000));
        True(bomb.Length < 500_000, $"the file is small: {bomb.Length:N0} bytes");
        PdfImage? image = null;
        var cost = Cost(() => image = PdfImage.FromBytes(bomb));
        True(cost.Thrown is null, $"the picture is loaded: {cost.Thrown}");
        True(cost.Allocated < 3_000_000 && cost.Seconds < 10, $"at the cost of a small picture: {cost.Allocated:N0} bytes, {cost.Seconds:F1} s");
        True(Stored(image!).Samples.SequenceEqual(new byte[100]), "and its pixels are the first hundred bytes");

        // The same interlaced: seven readers, each of which passes over the rows before its own.
        byte[] interlaced = HostileFiles.Png(10, 10, 6, 16, true, HostileFiles.ZlibOfZeros(400_000_000));
        cost = Cost(() => image = PdfImage.FromBytes(interlaced));
        True(cost.Thrown is null && cost.Allocated < 6_000_000 && cost.Seconds < 10, $"interlaced: {cost.Thrown}, {cost.Allocated:N0} bytes, {cost.Seconds:F1} s");
    }

    [Fact]
    public static void CompressedDataThatAsksForADictionaryIsReadWithoutItsFirstTwoBytes()
    {
        // The two bytes that compressed data starts with can say that a dictionary is needed to expand it. PNG
        // has no dictionaries, and the inflater of .NET answers such data with a ZLibException, which is not
        // an error that loading an image is documented to give: 4 of the 400,000 damaged files of the first
        // long run for NUXPDF-28 ended that way. Such data is read without its first two bytes, which is how
        // data with any other fault in those two bytes is read, and how it was read before NUXPDF-28.
        var random = new Random(28);
        int interlaced = 0;
        for (int i = 0; i < 60; i++)
        {
            var picture = HostileFiles.RandomPicture(random);
            if (picture.Interlaced) interlaced++;
            byte[] good = HostileFiles.Png(picture, random);
            var expected = Stored(PdfImage.FromBytes(good));

            foreach (int? split in new int?[] { null, 1, 2 })
            {
                PdfImage? image = null;
                var thrown = Record.Exception(() => image = PdfImage.FromBytes(HostileFiles.AskingForADictionary(good, split)));
                True(thrown is null, $"picture {i}, data cut after {split?.ToString() ?? "no"} bytes: {thrown}");
                var stored = Stored(image!);
                True(stored.Samples.SequenceEqual(expected.Samples) && (stored.Opacity ?? []).SequenceEqual(expected.Opacity ?? []),
                    $"picture {i}, data cut after {split?.ToString() ?? "no"} bytes: the picture is the one of the file");
            }

            // With the four bytes that name a dictionary, what follows the first two bytes is not compressed
            // data. The file is refused as any file with damaged data is, or the damage is not noticed.
            var named = Record.Exception(() => PdfImage.FromBytes(HostileFiles.AskingForADictionary(good, dictionary: [1, 2, 3, 4])));
            True(named is null or PdfNotSupportedException, $"picture {i} with the name of a dictionary: {named}");
        }
        True(interlaced is > 5 and < 55, $"{interlaced} of the 60 pictures are interlaced");

        // Nothing but the two bytes.
        byte[] twoBytes = HostileFiles.AskingForADictionary(HostileFiles.Png(4, 4, 0, 8, false, [0x78, 0x9C]));
        Equal("PNG image data is truncated: the image has 20 bytes when decoded, and its compressed data ends or is damaged after 0.", Refused(twoBytes));
    }

    [Fact]
    public static void AnInterlacedPictureCostsWhatItsSizeAllows()
    {
        // An interlaced picture is read by seven readers that each start at the beginning of the data. That
        // makes about three times the work of a picture that is not interlaced, whatever its size.
        byte[] plain = HostileFiles.PngOfZeros(3000, 3000, 6, 8), woven = HostileFiles.PngOfZeros(3000, 3000, 6, 8, interlaced: true);
        _ = PdfImage.FromBytes(HostileFiles.PngOfZeros(50, 50, 6, 8, interlaced: true));   // the code is made ready before it is timed
        var plainCost = Cost(() => PdfImage.FromBytes(plain));
        var wovenCost = Cost(() => PdfImage.FromBytes(woven));
        True(plainCost.Thrown is null && wovenCost.Thrown is null, $"both are loaded: {plainCost.Thrown} {wovenCost.Thrown}");
        True(wovenCost.Allocated < 8_000_000, $"nine million pixels, interlaced: {wovenCost.Allocated:N0} bytes allocated");
        InTime(wovenCost.Seconds < 30 && wovenCost.Seconds < 1 + 20 * plainCost.Seconds, $"interlaced {wovenCost.Seconds:F2} s, not interlaced {plainCost.Seconds:F2} s");
    }

    [Fact]
    public static void ManyTinyChunksAndChunksThatLieAboutTheirLengthAreReadInProportionToTheFile()
    {
        var random = new Random(7);
        var picture = HostileFiles.RandomPicture(random, 60) with { };
        byte[] whole = HostileFiles.Png(picture, new Random(8));
        var (pixels, alpha) = HostileFiles.Decoded(picture);

        // The data in pieces of one byte, with empty pieces between them: the same picture.
        var chunks = new List<(string Type, byte[] Data)>();
        foreach (var (type, data) in HostileFiles.Chunks(whole))
        {
            if (type != "IDAT") { chunks.Add((type, data)); continue; }
            foreach (byte b in data) { chunks.Add(("IDAT", new[] { b })); chunks.Add(("IDAT", Array.Empty<byte>())); }
        }
        var stored = Stored(PdfImage.FromBytes(HostileFiles.Png(chunks)));
        True(stored.Samples.SequenceEqual(pixels), "the samples of a picture whose data comes a byte at a time");
        True(alpha is null ? stored.Opacity is null : stored.Opacity!.SequenceEqual(alpha), "and its opacity");

        // Half a million chunks of no use before the picture: 6 MB that are passed over once.
        var many = new List<(string Type, byte[] Data)> { HostileFiles.Chunks(whole)[0] };
        for (int i = 0; i < 500_000; i++) many.Add((i % 2 == 0 ? "tEXt" : "IDAT", Array.Empty<byte>()));
        many.AddRange(HostileFiles.Chunks(whole).Skip(1));
        byte[] long1 = HostileFiles.Png(many);
        var cost = Cost(() => PdfImage.FromBytes(long1));
        True(cost.Thrown is null && cost.Seconds < 10 && cost.Allocated < 4L * long1.Length, $"half a million empty chunks: {cost.Thrown}, {cost.Seconds:F1} s, {cost.Allocated:N0} bytes for a file of {long1.Length:N0}");

        // A chunk that says it is longer than the rest of the file ends the file: here the data never comes.
        byte[] lying = (byte[])whole.Clone();
        int firstData = 8 + 25;                             // after the signature and the header chunk
        while (System.Text.Encoding.ASCII.GetString(lying, firstData + 4, 4) != "IDAT")
            firstData += 12 + (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(lying.AsSpan(firstData));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(lying.AsSpan(firstData), 0xFFFFFFF0);
        True(Refused(lying).StartsWith("PNG image data is truncated"), "a data chunk of four thousand million bytes in a small file");
    }

    [Fact]
    public static void APaletteOrATransparencyChunkOfTheWrongLengthDoesNotBreakAnImage()
    {
        // Sixteen colours are named by the pixels, and the palette has two: the others are black.
        var samples = Enumerable.Range(0, 16).ToArray();
        byte[] palette = { 10, 20, 30, 40, 50, 60 };
        var picture = new HostileFiles.Picture(16, 1, 3, 4, false, samples, palette);
        var stored = Stored(PdfImage.FromBytes(HostileFiles.Png(picture, new Random(1))));
        True(stored.Samples.SequenceEqual(palette.Concat(new byte[14 * 3])), "colours the palette does not have are black");

        // A palette of five bytes has one colour, and two bytes that are not one.
        stored = Stored(PdfImage.FromBytes(HostileFiles.Png(picture with { Palette = new byte[] { 1, 2, 3, 4, 5 } }, new Random(1))));
        True(stored.Samples.SequenceEqual(new byte[] { 1, 2, 3 }.Concat(new byte[15 * 3])), "a palette that ends in the middle of a colour");

        // No palette at all, and a transparency chunk that is longer than the palette, or shorter.
        stored = Stored(PdfImage.FromBytes(HostileFiles.Png(picture with { Palette = null, Transparency = Enumerable.Repeat((byte)7, 300).ToArray() }, new Random(1))));
        True(stored.Samples.SequenceEqual(new byte[48]) && stored.Opacity!.SequenceEqual(Enumerable.Repeat((byte)7, 16)), "transparency for colours that are not there");
        stored = Stored(PdfImage.FromBytes(HostileFiles.Png(picture with { Transparency = new byte[] { 0 } }, new Random(1))));
        True(stored.Opacity!.SequenceEqual(new byte[] { 0 }.Concat(Enumerable.Repeat((byte)255, 15))), "colours without a transparency are opaque");

        // A colour that is to be transparent takes two bytes for a grey picture and six for a coloured one; a
        // chunk that is shorter names none, and the picture has no transparency.
        var grey = new HostileFiles.Picture(4, 1, 0, 8, false, new[] { 0, 1, 2, 3 }, Transparency: new byte[] { 0 });
        True(Stored(PdfImage.FromBytes(HostileFiles.Png(grey, new Random(1)))).Opacity is null, "a transparency chunk of one byte in a grey picture");
        var colour = new HostileFiles.Picture(1, 1, 2, 8, false, new[] { 1, 2, 3 }, Transparency: new byte[] { 0, 1, 0, 2, 0 });
        True(Stored(PdfImage.FromBytes(HostileFiles.Png(colour, new Random(1)))).Opacity is null, "a transparency chunk of five bytes in a coloured picture");
    }

    [Fact]
    public static void APaletteOfAnyLengthGoesIntoThePdfAndThePictureShowsThePixelsItShowedBefore()
    {
        // NUXPDF-68, part two: a picture with a palette that has no opacities is held as the file has it, rows of
        // samples that name colours, beside a palette, where that takes less room than before. The palette of
        // the file is a stranger's: missing, empty, short, cut off in the middle of a colour, too long, there twice,
        // or after the data. Each picture is read three ways, and each has to give the pixels the rules of PNG
        // give (HostileFiles.Decoded): as it is; with a byte after its data, which is not in order and is read as
        // before NUXPDF-68; and with an empty transparency chunk, which gives no pixel an opacity and sends the
        // picture the way every palette picture went before, to three bytes a pixel.
        var random = new Random(68);
        int own = 0, compressedHere = 0;
        byte[] colours = new byte[900];
        random.NextBytes(colours);
        foreach (int depth in new[] { 1, 2, 4, 8 })
            foreach (var (what, palette) in new (string, byte[]?)[]
            {
                ("no palette", null), ("an empty palette", []), ("one colour", colours[..3]), ("a last colour cut short", colours[..((3 << depth) - 1)]),
                ("a colour for every value", colours[..(3 << depth)]), ("a colour too many", colours[..((3 << depth) + 3)]), ("300 colours", colours),
            })
                for (int i = 0; i < 9; i++)
                {
                    // (Three in nine are of a size that can keep its own data, at any depth: 16 KB of rows at least, and over 64 KB of colours.)
                    int width = i % 4 == 0 ? random.Next(600, 900) : random.Next(1, 90), height = i % 4 == 0 ? random.Next(250, 350) : random.Next(1, 60), values = 1 << depth;
                    // Noise over every value a sample can have, or runs of a few values, which compress.
                    var samples = new int[width * height];
                    for (int s = 0; s < samples.Length; s++) samples[s] = i % 3 == 0 ? random.Next(values) : s / (i + 3) % 5 * (values - 1) / 4;
                    var picture = new HostileFiles.Picture(width, height, 3, depth, false, samples, palette);
                    byte[] pixels = HostileFiles.Decoded(picture).Pixels;
                    var chunks = HostileFiles.Chunks(HostileFiles.Png(picture, random, dataChunk: i % 2 == 0 ? int.MaxValue : 600));
                    // The last palette of a file is the one that counts, wherever it is: an earlier one before it, or it after the data.
                    int at = chunks.FindIndex(chunk => chunk.Type == "PLTE");
                    if (i / 3 == 1 && at > 0) chunks.Insert(1, ("PLTE", colours[^9..]));
                    if (i / 3 == 2 && at > 0)
                    {
                        chunks.Insert(chunks.Count - 1, chunks[at]);
                        chunks.RemoveAt(at);
                    }
                    byte[] png = HostileFiles.Png(chunks), data = HostileFiles.DataOf(png);
                    string kind = $"{depth} bits, {what}, picture {i}, {width} by {height}";

                    // Counted against the limit as it was: its rows as stored, or three bytes a pixel.
                    long counted = Math.Max(HostileFiles.StoredLength(width, height, 3, depth, false), pixels.Length);
                    True(Record.Exception(() => PdfImage.FromBytes(png, new PdfImageOptions { MaxDecodedSize = counted - 1 })) is PdfNotSupportedException, kind + ": refused a byte under what it counted for before");
                    var image = PdfImage.FromBytes(png, new PdfImageOptions { MaxDecodedSize = counted });
                    var opaque = HostileFiles.Chunks(png);
                    opaque.Insert(1, ("tRNS", []));
                    var before = Stored(PdfImage.FromBytes(HostileFiles.Png(opaque)));
                    Equal(("DeviceRGB", 8), (before.Dictionary.GetName("ColorSpace"), before.Dictionary.GetInt("BitsPerComponent")), kind + ": read the way of before");
                    True(before.Samples.SequenceEqual(pixels) && before.Opacity!.All(o => o == 255), kind + ": which gives the same pixels");

                    // As it is, the picture is held one of two ways, whichever takes less room: with the file's own
                    // data and a palette that ends with the last colour a sample names, black where the file has
                    // none; or, byte for byte, as it was before.
                    var asItIs = Stored(image);
                    True(asItIs.Samples.SequenceEqual(pixels) && asItIs.Opacity is null, kind + ": the pixels");
                    if (asItIs.Dictionary.Get("ColorSpace") is PdfArray space)
                    {
                        own++;
                        var parms = asItIs.Dictionary.GetDict("DecodeParms")!;
                        Equal((15, 1, depth, width, 4, depth), (parms.GetInt("Predictor"), parms.GetInt("Colors"), parms.GetInt("BitsPerComponent"), parms.Get("Columns") is PdfNumber n ? (int)n.Value : 0, parms.Entries.Count, asItIs.Dictionary.GetInt("BitsPerComponent")), kind + ": how the rows are filtered");
                        True(asItIs.Data.SequenceEqual(data) && HostileFiles.StoredLength(width, height, 3, depth, false) >= PngReader.IndexedFrom, kind + ": the file's own data, of a picture that is not small");
                        byte[] named = new byte[(samples.Max() + 1) * 3];
                        (palette ?? []).AsSpan(0, Math.Min((palette?.Length ?? 0) / 3 * 3, named.Length)).CopyTo(named);
                        var written = (PdfString)space[3];
                        True(written.Hex && written.Bytes.SequenceEqual(named), $"{kind}: the palette ends with the last colour named: {written.Bytes.Length / 3} colours");
                        True(data.Length + 2 * named.Length < before.Data.Length, $"{kind}: kept because it takes less: {data.Length} bytes and {named.Length} of colours for {before.Data.Length}");
                        // The colours one document has are its own: changing them changes no other document's.
                        written.Bytes.AsSpan().Fill(9);
                        True(Stored(image).Samples.SequenceEqual(pixels), kind + ": the image keeps its colours");
                    }
                    else
                    {
                        compressedHere++;
                        True(asItIs.Dictionary.GetName("ColorSpace") == "DeviceRGB" && asItIs.Dictionary.Get("DecodeParms") is null && asItIs.Data.SequenceEqual(before.Data), kind + ": as it was before, byte for byte");
                        True(HostileFiles.StoredLength(width, height, 3, depth, false) < PngReader.IndexedFrom || before.Data.Length <= data.Length + 6 * (samples.Max() + 1) + PngReader.IndexedTakes, $"{kind}: because it is small, or that takes no more: {before.Data.Length} bytes for {data.Length}");
                    }

                    var after = HostileFiles.Chunks(png);
                    int last = after.FindLastIndex(chunk => chunk.Type == "IDAT");
                    after[last] = ("IDAT", [.. after[last].Data, 0]);
                    var notInOrder = Stored(PdfImage.FromBytes(HostileFiles.Png(after)));
                    True(notInOrder.Dictionary.GetName("ColorSpace") == "DeviceRGB" && notInOrder.Data.SequenceEqual(before.Data), kind + ": with a byte after its data, as it was before, byte for byte");
                }
        True(own >= 20 && compressedHere >= 60, $"sanity: {own} pictures with the file's own data, {compressedHere} as before");

        // Sixteen bits with a palette is no kind PNG has. It was read, and is, the way of before.
        var deep = new HostileFiles.Picture(5, 3, 3, 16, false, Enumerable.Range(0, 15).ToArray(), colours[..30]);
        var sixteen = Stored(PdfImage.FromBytes(HostileFiles.Png(deep, random)));
        True(sixteen.Dictionary.GetName("ColorSpace") == "DeviceRGB" && sixteen.Samples.SequenceEqual(HostileFiles.Decoded(deep).Pixels), "a palette picture of 16 bits");
    }

    [Fact]
    public static void AFileThatIsCutOffAnywhereIsRefusedOrLoaded()
    {
        foreach (var file in new[] { File.ReadAllBytes(Asset("i-rgba8-33x17.png")), File.ReadAllBytes(Asset("pal4-13x9.png")), File.ReadAllBytes(Asset("jpg-orient6.jpg")) })
            for (int length = 0; length < file.Length; length++)
            {
                var thrown = Record.Exception(() => PdfImage.FromBytes(file[..length]));
                True(thrown is null or PdfNotSupportedException, $"cut off after {length} bytes of {file.Length}: {thrown}");
            }

        // What the message says when the data of a picture ends early.
        var picture = HostileFiles.RandomPicture(new Random(3), 50) with { Interlaced = false };
        var chunks = HostileFiles.Chunks(HostileFiles.Png(picture, new Random(4)));
        int data = chunks.FindIndex(chunk => chunk.Type == "IDAT");
        chunks[data] = ("IDAT", chunks[data].Data[..(chunks[data].Data.Length / 2)]);
        string message = Refused(HostileFiles.Png(chunks));
        True(message.StartsWith("PNG image data is truncated: the image has ") && message.Contains("its compressed data ends or is damaged after"), message);
    }

    [Fact]
    public static void AJpegHeaderThatLiesIsRefused()
    {
        // The part that gives the size says how long it is itself. Shorter than its content, or longer than
        // the file: before NUXPDF-28 the size was read from it all the same.
        Equal(64, PdfImage.FromBytes(HostileFiles.Jpeg(64, 48, 3, 4000)).PixelWidth, "a header that is in order");
        Equal("Could not read the JPEG header: the part that gives the size of the picture says it is 11 bytes long, and is cut short or damaged.",
            Refused(HostileFiles.Jpeg(64, 48, 3, 4000, saidLength: 11)));
        Equal("Could not read the JPEG header: the part that gives the size of the picture says it is 65535 bytes long, and is cut short or damaged.",
            Refused(HostileFiles.Jpeg(64, 48, 3, 4000, saidLength: 65535)));
        Equal("Could not read the JPEG header: the part that gives the size of the picture says it is 17 bytes long, and is cut short or damaged.",
            Refused(HostileFiles.Jpeg(64, 48, 3, 12)));                                          // the file ends inside it
        Equal("Could not read the JPEG header.", Refused(HostileFiles.Jpeg(64, 48, 3, 11)));   // and before its number of components
        Equal("Could not read the JPEG header.", Refused(HostileFiles.Jpeg(0, 48, 3, 4000)));
        Equal("Could not read the JPEG header.", Refused(HostileFiles.Jpeg(64, 48, 0, 4000)));

        // One, three or four colour components; a file that claims another number is not a picture a PDF can show.
        Equal("The JPEG image has 2 colour components. JPEG images of 1 (grey), 3 (colour) or 4 (CMYK) are supported.", Refused(HostileFiles.Jpeg(64, 48, 2, 4000)));
        Equal("The JPEG image has 255 colour components. JPEG images of 1 (grey), 3 (colour) or 4 (CMYK) are supported.", Refused(HostileFiles.Jpeg(64, 48, 255, 4000)));
        foreach (int components in new[] { 1, 3, 4 }) Equal(48, PdfImage.FromBytes(HostileFiles.Jpeg(64, 48, components, 4000)).PixelHeight, $"{components} components");

        // The largest picture a header can claim, in a file of a few bytes: refused for what the file can hold.
        True(Refused(HostileFiles.Jpeg(65535, 65535, 3, 4000)).Contains("Images of more than 100,000,000 pixels are not loaded"), "65,535 by 65,535 pixels");
        True(Refused(HostileFiles.Jpeg(65535, 65535, 3, 4000), NoLimits).Contains("cannot hold more than 1,024 pixels for each of its bytes"), "and with the limits out of the way");

        // Parts before the size whose lengths run past the end of the file, or are too short to be lengths.
        foreach (int said in new[] { 0, 1, 2, 3, 0xFFFF })
        {
            byte[] file = new byte[600];
            file[0] = 0xFF; file[1] = 0xD8; file[2] = 0xFF; file[3] = 0xE1; file[4] = (byte)(said >> 8); file[5] = (byte)said;
            "Exif"u8.CopyTo(file.AsSpan(6));
            HostileFiles.Jpeg(64, 48, 3, 100).AsSpan(2, 21).CopyTo(file.AsSpan(300));
            var thrown = Record.Exception(() => PdfImage.FromBytes(file));
            True(thrown is null or PdfNotSupportedException, $"a part that says it is {said} bytes long: {thrown}");
        }
    }

    [Fact]
    public static void AJpegOfAKindAPdfCannotHoldIsRefused()
    {
        // A JPEG picture goes into the PDF as it is coded, and a PDF takes three of the ways a JPEG picture can be
        // coded: baseline, extended and progressive. The marker of the part that gives the size says which
        // it is. Before NUXPDF-28 a file of another kind went into the PDF and showed as nothing in a reader.
        foreach (int marker in new[] { 0xC0, 0xC1, 0xC2 })
            Equal(64, PdfImage.FromBytes(HostileFiles.Jpeg(64, 48, 3, 4000, marker: marker)).PixelWidth, $"marker {marker:X2}");
        foreach (var (marker, kind) in new[]
        {
            (0xC3, "a lossless one"), (0xC5, "a hierarchical one"), (0xC6, "a hierarchical one"), (0xC7, "a lossless one"),
            (0xC9, "coded arithmetically"), (0xCA, "coded arithmetically"), (0xCB, "a lossless one"),
            (0xCD, "coded arithmetically"), (0xCE, "coded arithmetically"), (0xCF, "a lossless one"),
        })
            Equal($"The JPEG image is {kind} (its marker is {marker:X2}), which a PDF cannot hold. Baseline, extended and progressive JPEG images are supported.",
                Refused(HostileFiles.Jpeg(64, 48, 3, 4000, marker: marker)));
        // The three markers between them are not pictures: tables, a reserved one, and conditioning for arithmetic coding.
        foreach (int marker in new[] { 0xC4, 0xC8, 0xCC })
            Equal("Could not read the JPEG header.", Refused(HostileFiles.Jpeg(64, 48, 3, 4000, marker: marker)));

        // And a PDF is told that a sample has 8 bits. An extended JPEG may have 12.
        Equal("The JPEG image has 12 bits for each sample. JPEG images of 8 bits are supported.", Refused(HostileFiles.Jpeg(64, 48, 3, 4000, marker: 0xC1, bits: 12)));
        Equal("The JPEG image has 0 bits for each sample. JPEG images of 8 bits are supported.", Refused(HostileFiles.Jpeg(64, 48, 3, 4000, bits: 0)));

        // The photos of the test assets are baseline ones of 8 bits, and are stored as they were (TheTestImagesAreStoredAsTheyWere).
        foreach (string name in new[] { "photo.jpg", "jpg-orient1.jpg", "jpg-orient6.jpg" })
            True(PdfImage.FromFile(Asset(name)).PixelWidth > 0, name);
    }

    [Fact]
    public static void WhatFollowsThePictureInItsCompressedDataIsNotRead()
    {
        // A picture of 299 by 300 grey pixels is 90,000 bytes when decoded. Its data here holds them as they
        // are, then seven bytes more in the same block, and then something that is not compressed data. The
        // reader asks for the 90,000 bytes and for no more, so it never comes to what follows. (A reader that
        // asked for a full piece at the end would be given the damage, and would have to refuse the picture.)
        var random = new Random(28);
        byte[] rows = new byte[300 * 300];
        random.NextBytes(rows);
        for (int y = 0; y < 300; y++) rows[y * 300] = 0;   // no row is filtered
        byte[] samples = new byte[299 * 300];
        for (int y = 0; y < 300; y++) rows.AsSpan(y * 300 + 1, 299).CopyTo(samples.AsSpan(y * 299));

        foreach (var (what, then) in new (string, byte[])[]
        {
            ("a block of a kind there is not", [0x07]),
            ("the end of the file", []),
            ("a block whose length is not its length", [0x00, 0x05, 0x00, 0x05, 0x00, 1, 2, 3, 4, 5]),
        })
        {
            byte[] png = HostileFiles.Png(299, 300, 0, 8, false, HostileFiles.ZlibOfStoredBlocks(rows, more: [1, 2, 3, 4, 5, 6, 7], then));
            PdfImage? image = null;
            var thrown = Record.Exception(() => image = PdfImage.FromBytes(png));
            True(thrown is null, $"followed by {what}: {thrown?.Message}");
            True(Stored(image!).Samples.SequenceEqual(samples), $"followed by {what}: the picture is the one of the file");
        }

        // The same picture with a byte too few is cut short, and is refused for that.
        byte[] short1 = HostileFiles.Png(299, 300, 0, 8, false, HostileFiles.ZlibOfStoredBlocks(rows[..^1], more: [], then: []));
        Equal("PNG image data is truncated: the image has 90,000 bytes when decoded, and its compressed data ends or is damaged after 89,999.", Refused(short1));
    }

    // ---- nothing changes for files that are in order ----

    [Fact]
    public static void TheTestImagesAreStoredAsTheyWere()
    {
        // The size, the colour space and the samples of every test image as a document holds them. The hashes
        // (SHA-256, the first 24 digits) are those of the library before NUXPDF-28, which read a PNG into one
        // array; for a JPEG the hash is that of the file without its Exif data, which stays out of a PDF (NUXPDF-165).
        foreach (var (name, width, height, colourSpace, samples, opacity) in new[]
        {
            ("graykey-13x9.png", 13, 9, "DeviceGray", "8F6D83A72E56C9C2948566AA", "EC86836F531F3B594F5BE19C"),
            ("i-pal4-13x9.png", 13, 9, "DeviceRGB", "A8027BB81A5C501582822CC3", ""),
            ("i-rgba8-33x17.png", 33, 17, "DeviceRGB", "7E43DCA0BB21925C71A9EF6C", "E14CAB36A71ECE7A8E9D500F"),
            ("jpg-orient1.jpg", 96, 64, "DeviceRGB", "FCAD9A5531E7F665BDA80FE5", ""),
            ("jpg-orient6.jpg", 96, 64, "DeviceRGB", "FCAD9A5531E7F665BDA80FE5", ""),
            ("logo-gray.png", 240, 120, "DeviceGray", "F0331F2A5513F40944A1944A", ""),
            ("logo-palette.png", 240, 120, "DeviceRGB", "436A4CEEB8C5A32835169907", "70E894543E3F8DE3A8B8BBAB"),
            ("logo.png", 240, 120, "DeviceRGB", "436A4CEEB8C5A32835169907", "70E894543E3F8DE3A8B8BBAB"),
            ("pal4-13x9.png", 13, 9, "DeviceRGB", "A8027BB81A5C501582822CC3", ""),
            ("photo.jpg", 200, 100, "DeviceRGB", "8420638BF5282A9519873E7C", ""),
            ("rgb16-13x9.png", 13, 9, "DeviceRGB", "913AC4A29F17949D438398F9", ""),
            ("rgba8-33x17.png", 33, 17, "DeviceRGB", "7E43DCA0BB21925C71A9EF6C", "E14CAB36A71ECE7A8E9D500F"),
        })
        {
            var stored = Stored(PdfImage.FromFile(Asset(name)));
            static string Hash(byte[]? data) => data is null ? "" : Convert.ToHexString(SHA256.HashData(data))[..24];
            Equal((width, height, colourSpace), (stored.Dictionary.GetInt("Width"), stored.Dictionary.GetInt("Height"), stored.Dictionary.Get("ColorSpace") is PdfArray ? "Indexed" : stored.Dictionary.GetName("ColorSpace")), name);
            Equal(samples, Hash(stored.Samples), name + ": samples");
            Equal(opacity, Hash(stored.Opacity), name + ": opacity");
        }
    }

    /// <summary>Pictures of every kind PNG has: each colour type with each of its bit depths, interlaced and not, in data chunks of several sizes.</summary>
    /// <param name="large">One picture in this many may have sides of up to <paramref name="mostSide"/> pixels; the others have 40 at most.</param>
    internal static IEnumerable<(HostileFiles.Picture Picture, byte[] File)> PicturesOfEveryKind(int seed, int count, int mostSide, int large)
    {
        var random = new Random(seed);
        for (int i = 0; i < count; i++)
        {
            var picture = HostileFiles.RandomPicture(random, i % large == 0 ? mostSide : 40);
            yield return (picture, HostileFiles.Png(picture, random, random.Next(3) == 0 ? random.Next(1, 200) : int.MaxValue));
        }
    }

    [Fact]
    public static void PngsOfEveryKindDecodeToTheirSamples()
    {
        // The samples a document holds for a picture are worked out here from the picture, not from the file.
        var kinds = new HashSet<(int, int, bool)>();
        // An interlaced picture is read in one of two ways: expanded once when it is small, through seven
        // readers when it is not. Both have to be among the pictures; the line between them is at 65,536 bytes.
        int interlacedSmall = 0, interlacedLarge = 0;
        var pictures = PicturesOfEveryKind(seed: 11, count: 600, mostSide: 300, large: 25).Concat(PicturesOfEveryKind(seed: 13, count: 80, mostSide: 500, large: 1));
        foreach (var (picture, file) in pictures)
        {
            int samplesOfAPixel = picture.ColorType switch { 2 => 3, 4 => 2, 6 => 4, _ => 1 };
            long bytes = ((long)picture.Width * samplesOfAPixel * picture.BitDepth + 7) / 8 * picture.Height;
            if (picture.Interlaced && bytes < 50_000) interlacedSmall++;
            if (picture.Interlaced && bytes > 80_000) interlacedLarge++;
            string what = $"{picture.Width} by {picture.Height}, colour type {picture.ColorType}, {picture.BitDepth} bits{(picture.Interlaced ? ", interlaced" : "")}";
            var (pixels, alpha) = HostileFiles.Decoded(picture);
            // No kind counts for more against the limit than it did before NUXPDF-68: its rows as they are stored, or a byte for each sample of 8 bits.
            long counted = Math.Max(HostileFiles.StoredLength(picture.Width, picture.Height, picture.ColorType, picture.BitDepth, picture.Interlaced), pixels.Length + (alpha?.Length ?? 0));
            var stored = Stored(PdfImage.FromBytes(file, new PdfImageOptions { MaxDecodedSize = counted }));
            True(stored.Samples.SequenceEqual(pixels), "samples of a picture of " + what);
            True(alpha is null ? stored.Opacity is null : stored.Opacity is not null && stored.Opacity.SequenceEqual(alpha), "opacity of a picture of " + what);
            kinds.Add((picture.ColorType, picture.BitDepth, picture.Interlaced));
        }
        Equal(30, kinds.Count, "kinds of picture that were tried: 15 pairs of colour type and bit depth, interlaced and not");
        True(interlacedSmall >= 100 && interlacedLarge >= 10, $"sanity: {interlacedSmall} small and {interlacedLarge} large interlaced pictures");
    }

    [Fact]
    public static void PngsAreCompressedAsOneGoAtTheirLevelCompressesThem()
    {
        // Before NUXPDF-28 the samples of a picture were compressed in one go; now they are compressed as the
        // rows are read. The bytes are what one go at the same level gives, so a PDF made from the same pictures
        // is the same file whichever way the rows come. If this fails and PngsOfEveryKindDecodeToTheirSamples
        // does not, images are still right, and only their compressed bytes have changed: see the remarks on
        // Deflated in PngReader. Since NUXPDF-85 the level is the one the two passes choose, which is worked out
        // here from the samples as the library works it out (ImageWorkTests holds the choice itself). Since
        // NUXPDF-68 a grey picture of up to 8 bits or an RGB picture of 8 that is not interlaced has the file's own
        // data instead, and says so with the predictor; where it was compressed again, because that came out
        // shorter, it is one go over its rows, which PngsOfEveryKindDecodeToTheirSamples holds to be the picture.
        static byte[] AsOneGo(byte[] samples)
        {
            byte[] first = HostileFiles.Zlib(samples, PngReader.LevelOfFirstPass(samples.Length));
            int again = PngReader.LevelOfSecondPass(samples.Length, first.Length);
            return again == 0 ? first : HostileFiles.Zlib(samples, again);
        }
        int ofSeveralPieces = 0, twice = 0, own = 0;
        // Flat pictures as well as the random ones, which are mostly noise, so that some are compressed twice.
        var flat = Enumerable.Range(0, 10).Select(i => new HostileFiles.Picture(300, 300, 2, 8, i % 2 == 0,
            Enumerable.Range(0, 270_000).Select(s => (s / 3 % 300 / (40 + i) + s / 900 / (30 + i)) % 3 * 100 + s % 3 * 20).ToArray()));
        // And noise of more than 256 KB, which is kept as its file has it: a smaller picture is compressed here, and noise is no shorter in the file.
        var noise = new Random(99);
        var kept = Enumerable.Range(0, 8).Select(i => new HostileFiles.Picture(400, 250 + i, 2, 8, false, Enumerable.Range(0, 1_200 * (250 + i)).Select(_ => noise.Next(256)).ToArray()));
        var pictures = PicturesOfEveryKind(seed: 12, count: 200, mostSide: 700, large: 8).Concat(flat.Concat(kept).Select(p => (p, HostileFiles.Png(p, new Random(p.Interlaced ? 1 : 2)))));
        foreach (var (picture, file) in pictures)
        {
            var (pixels, alpha) = HostileFiles.Decoded(picture);
            var stored = Stored(PdfImage.FromBytes(file));
            // (And, since part two, a picture with a palette that has no opacities, where that takes less room than
            // its colours compressed here as before: one sample a pixel, as in grey, and always the file's own data.)
            bool direct = !picture.Interlaced && (picture.ColorType == 0 ? picture.BitDepth <= 8 : picture.ColorType == 2 ? picture.BitDepth == 8
                : picture.ColorType == 3 && picture.Transparency is null && stored.Dictionary.Get("DecodeParms") is not null);
            string kind = $"a picture of {picture.Width} by {picture.Height}, colour type {picture.ColorType}, {picture.BitDepth} bits";
            Equal(direct ? picture.BitDepth : 8, stored.Dictionary.GetInt("BitsPerComponent"), "the bits of a sample of " + kind);
            if (stored.Dictionary.GetDict("DecodeParms") is { } parms)
            {
                own++;
                True(direct && stored.Data.SequenceEqual(HostileFiles.DataOf(file)), $"only a kind that a PDF holds as it is has the file's own data, and it has all of it: {kind}");
                Equal((15, picture.ColorType == 2 ? 3 : 1, picture.BitDepth, picture.Width), (parms.GetInt("Predictor"), parms.GetInt("Colors"), parms.GetInt("BitsPerComponent"), parms.GetInt("Columns")), "what says how the rows are filtered: " + kind);
                Equal(4, parms.Entries.Count, "and nothing else");
            }
            else True(stored.Data.SequenceEqual(AsOneGo(direct ? ImageWorkTests.Inflated(stored.Data) : pixels)), $"the compressed samples of {kind}, {pixels.Length:N0} bytes");
            if (alpha is not null) True(stored.Mask!.SequenceEqual(AsOneGo(alpha)), $"the compressed opacity of a picture of {picture.Width} by {picture.Height}");
            if (pixels.Length > 200_000) ofSeveralPieces++;
            if (pixels.Length > PngReader.SmallUpTo && PngReader.LevelOfSecondPass(pixels.Length, HostileFiles.Zlib(pixels, PngReader.QuickLevel).Length) != 0) twice++;
        }
        True(ofSeveralPieces >= 5, $"sanity: {ofSeveralPieces} of the pictures have samples of more than 200,000 bytes, several pieces for the compressor");
        True(twice >= 5, $"sanity: {twice} of the pictures were compressed twice");
        True(own >= 10, $"sanity: {own} of the pictures have the file's own data");
    }
}

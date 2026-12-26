using System.IO.Compression;
using NuxPdf;
using NuxPdf.Imaging;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

public static class ImageTests
{
    [Fact]
    public static void ImagesAreEmbeddedOnce()
    {
        var doc = new PdfDocument();
        var png = PdfImage.FromFile(Asset("logo.png"));
        Equal(240, png.PixelWidth);
        for (int i = 0; i < 3; i++) doc.AddPage().Graphics.DrawImage(png, 10, 10, 100);
        doc.Pages[0].Graphics.DrawImage(PdfImage.FromFile(Asset("photo.jpg")), 10, 200, 100);
        doc.Pages[0].Graphics.DrawImage(PdfImage.FromFile(Asset("logo-palette.png")), 10, 300, 100);
        var back = RoundTrip(doc);
        var x0 = back.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!;
        var x2 = back.Pages[2].Dictionary.GetDict("Resources")!.GetDict("XObject")!;
        Equal(3, x0.Entries.Count);
        True(ReferenceEquals(x0["UbI1"], x2["UbI1"]), "the same image object is shared between pages");
        var img = (PdfStream)x0.Get("UbI1")!;
        True(img.Dictionary.Get("SMask") is PdfStream, "alpha channel became a soft mask");
        Equal(240 * 120 * 3, img.Decode().Length);
        Throws<PdfNotSupportedException>(() => PdfImage.FromBytes(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }));
    }

    static byte[] ImageData(PdfImage image, out byte[]? alpha)
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawImage(image, 0, 0, 10, 10);
        var x = (PdfStream)RoundTrip(doc).Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
        alpha = (x.Dictionary.Get("SMask") as PdfStream)?.Decode();
        // Samples that name the colours of a palette are given as those colours.
        return x.Dictionary.Get("ColorSpace") is PdfArray space ? HostileImageTests.Coloured(x.Decode(), x.Dictionary.GetInt("Width"), x.Dictionary.GetInt("BitsPerComponent"), space) : x.Decode();
    }

    [Fact]
    public static void PngVariantsDecodeToTheSamePixels()
    {
        // Interlaced files must give exactly the pixels of their non-interlaced twins.
        foreach (var name in new[] { "rgba8-33x17.png", "pal4-13x9.png" })
        {
            var plain = ImageData(PdfImage.FromFile(Asset(name)), out var plainAlpha);
            var woven = ImageData(PdfImage.FromFile(Asset("i-" + name)), out var wovenAlpha);
            True(plain.SequenceEqual(woven), name + ": interlaced pixels match");
            True((plainAlpha is null && wovenAlpha is null) || plainAlpha!.SequenceEqual(wovenAlpha!), name + ": interlaced alpha matches");
        }
        // 4-bit palette, odd width: rows are padded to whole bytes, a classic source of skewed output.
        Equal(13 * 9 * 3, ImageData(PdfImage.FromFile(Asset("pal4-13x9.png")), out _).Length);

        // A single "transparent colour" (no alpha channel) must still become a mask.
        var gray = ImageData(PdfImage.FromFile(Asset("graykey-13x9.png")), out var mask);
        True(mask != null, "colour-key transparency produces a mask");
        for (int i = 0; i < gray.Length; i++) Equal(gray[i] == 0 ? 0 : 255, (int)mask![i], "pixel " + i + " transparency");

        // 16 bits per sample are reduced to 8 by keeping the high byte.
        var deep = ImageData(PdfImage.FromFile(Asset("rgb16-13x9.png")), out _);
        Equal(13 * 9 * 3, deep.Length);
        Equal(0, (int)deep[0]); Equal(255, (int)deep[12 * 3], "last pixel of the first row is full red");
    }

    [Fact]
    public static void PhotoOrientationIsApplied()
    {
        var upright = PdfImage.FromFile(Asset("jpg-orient1.jpg"));
        var turned = PdfImage.FromFile(Asset("jpg-orient6.jpg"));     // stored sideways, flagged "rotate a quarter turn"
        Equal(96, upright.PixelWidth); Equal(64, upright.PixelHeight);
        Equal(64, turned.PixelWidth); Equal(96, turned.PixelHeight);
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawImage(turned, 10, 10, 64, 96);
        var back = RoundTrip(doc);
        True(ContentOf(back.Pages[0]).Contains("0 -1 1 0 0 1 cm"), "the image is turned upright when drawn");
        var x = (PdfStream)back.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
        Equal(96, x.Dictionary.GetInt("Width"), "the stored pixels are untouched");
    }

    /// <summary>The image as one document stores it: the dictionary of its PDF object and the bytes of its data.</summary>
    private static (PdfDictionary Dictionary, byte[] Data) Stored(PdfImage image, PdfDocument doc)
    {
        doc.AddPage().Graphics.DrawImage(image, 0, 0, 10, 10);
        var stored = (PdfStream)doc.Pages[^1].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
        return (stored.Dictionary, stored.RawData.ToArray());
    }

    [Fact]
    public static void AnImageKeepsACopyOfTheBytesItWasLoadedFrom()
    {
        // An image is shared between documents and threads, so nothing a caller still holds may be part of it.
        foreach (var name in new[] { "photo.jpg", "logo.png" })
        {
            byte[] file = File.ReadAllBytes(Asset(name));
            var fromBytes = PdfImage.FromBytes(file);
            Array.Clear(file);   // the caller uses its buffer for something else
            var fromFile = PdfImage.FromFile(Asset(name));

            True(Stored(fromFile, new PdfDocument()).Data.SequenceEqual(Stored(fromBytes, new PdfDocument()).Data), name + ": the image data in a PDF is that of the file");
            var one = new NuxPdf.Layout.Document();
            one.AddSection().AddImage(fromFile);
            var two = new NuxPdf.Layout.Document();
            two.AddSection().AddImage(fromBytes);
            Equal(one.ToRtf(), two.ToRtf(), name + ": the image file in an RTF export is the file that was loaded");
        }
        Throws<ArgumentNullException>(() => PdfImage.FromBytes(null!));
    }

    [Fact]
    public static void EveryDocumentGetsObjectsOfItsOwnForASharedImage()
    {
        // The low-level objects of a document can be changed by its owner. That must never reach another document.
        var image = PdfImage.FromBytes(CmykJpeg(adobeMarker: true));
        var one = Stored(image, new PdfDocument()).Dictionary;
        var two = Stored(image, new PdfDocument()).Dictionary;
        True(!ReferenceEquals(one, two), "each document has a dictionary of its own for the image");
        True(!ReferenceEquals(one.GetArray("Decode"), two.GetArray("Decode")), "and an array of its own inside it");

        one.GetArray("Decode")!.Items.Clear();
        one.Set("ColorSpace", "DeviceGray");
        Equal(8, two.GetArray("Decode")!.Count, "changing one document's objects leaves the other document's alone");
        var later = Stored(image, new PdfDocument()).Dictionary;
        Equal(8, later.GetArray("Decode")!.Count, "and the image itself");
        Equal("DeviceCMYK", later.GetName("ColorSpace"));
    }

    // ---- NUXPDF-68: a PNG file's own data in the PDF ----

    private static PdfStream ImageOf(PdfPage page) => (PdfStream)page.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();

    [Fact]
    public static void EveryKindOfPngShowsThePixelsItShowedBefore()
    {
        // 52 kinds: each colour type at each of its depths, interlaced and not, with and without a transparent colour
        // or a palette's opacities where the kind can have them. The fourteen of them whose own data can go into the PDF
        // come once more with a byte after their data, which is read as it was before. One document has a page for
        // each, a point for a pixel. A second has the same pages with each picture as NuxPdf wrote it before
        // NUXPDF-68: samples of 8 bits, worked out here from the picture by the rules of PNG, compressed, without a
        // predictor. NuxPdf's reader has to give those samples for the first, and PDFBox has to paint both alike.
        var random = new Random(68);
        PdfDocument now = new(), before = new();
        var pictures = new List<(string Kind, byte[] Pixels, byte[]? Alpha, bool Own)>();
        foreach (var (colorType, depths) in new[] { (0, new[] { 1, 2, 4, 8, 16 }), (2, new[] { 8, 16 }), (3, new[] { 1, 2, 4, 8 }), (4, new[] { 8, 16 }), (6, new[] { 8, 16 }) })
        foreach (int depth in depths)
        foreach (bool interlaced in new[] { false, true })
        foreach (bool transparent in colorType < 4 ? new[] { false, true } : new[] { false })
        {
            int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 }, max = (1 << depth) - 1;
            var samples = new int[23 * 11 * channels];
            for (int i = 0; i < samples.Length; i++) samples[i] = random.Next(max + 1);
            // Every seventh pixel is the same as the first, which is the one that is transparent where a colour is.
            for (int i = channels * 7; i < samples.Length; i++)
                if (i / channels % 7 == 0) samples[i] = samples[i % channels];
            // The palette has one colour fewer than the pixels can name, and opacities for half of them.
            byte[]? palette = colorType == 3 ? new byte[Math.Max(1, max) * 3] : null, transparency = !transparent ? null : new byte[colorType == 3 ? max / 2 + 1 : channels * 2];
            random.NextBytes(palette ?? []);
            random.NextBytes(transparency ?? []);
            if (transparent && colorType != 3)
                for (int c = 0; c < channels; c++) (transparency![c * 2], transparency[c * 2 + 1]) = ((byte)(samples[c] >> 8), (byte)samples[c]);
            var picture = new HostileFiles.Picture(23, 11, colorType, depth, interlaced, samples, palette, transparency);
            var (pixels, alpha) = HostileFiles.Decoded(picture);
            bool direct = !interlaced && (colorType == 0 ? depth <= 8 : colorType == 2 ? depth == 8 : colorType == 3 && !transparent);
            foreach (bool inOrder in direct ? new[] { true, false } : new[] { true })
            {
                var chunks = HostileFiles.Chunks(HostileFiles.Png(picture, random, dataChunk: 40));
                if (!inOrder) chunks[^2] = ("IDAT", [.. chunks[^2].Data, 0]);
                var image = PdfImage.FromBytes(HostileFiles.Png(chunks));
                foreach (var doc in new[] { now, before }) doc.AddPage(new PageSize(23, 11)).Graphics.DrawImage(image, 0, 0, 23, 11);
                var was = ImageOf(before.Pages[^1]);
                was.RawData = HostileFiles.Zlib(pixels);
                was.Dictionary.Set("BitsPerComponent", 8L);
                was.Dictionary.Remove("DecodeParms");
                if (colorType == 3) was.Dictionary.Set("ColorSpace", "DeviceRGB");
                if (was.Dictionary.Get("SMask") is PdfStream opacity) opacity.RawData = HostileFiles.Zlib(alpha!);
                pictures.Add(($"colour type {colorType}, {depth} bits{(interlaced ? ", interlaced" : "")}{(transparent ? ", transparent" : "")}{(inOrder ? "" : ", a byte after its data")}", pixels, alpha,
                    // (A picture has its own data only where that takes less room than before, and these are too small for that. The kinds without a palette are
                    // painted from it in PlainPngCostTests.AnotherReaderPaintsTheOwnDataOfEveryKindAsItsPixels.)
                    direct && inOrder && ImageOf(now.Pages[^1]).Dictionary.Get("DecodeParms") is not null));
            }
        }
        Equal((66, 0), (pictures.Count, pictures.Count(p => p.Own && !p.Kind.StartsWith("colour type 3"))), "pictures, and those without a palette whose own data a PDF can hold");

        byte[] saved = TestOutput.Record(now.ToArray()), savedBefore = TestOutput.Record(before.ToArray());
        var opened = PdfDocument.Open(saved, new PdfOpenOptions { Strict = true });
        for (int i = 0; i < pictures.Count; i++)
        {
            var (kind, pixels, alpha, own) = pictures[i];
            var stored = ImageOf(opened.Pages[i]);
            int bits = stored.Dictionary.GetInt("BitsPerComponent");
            Equal(own, stored.Dictionary.GetDict("DecodeParms")?.GetInt("Predictor") == 15, kind + ": the file's own data, with its rows filtered, or not");
            // A picture with a palette that is held with it has samples that name its colours, and says so; one that is not, does not.
            bool indexed = stored.Dictionary.Get("ColorSpace") is PdfArray;
            Equal(own && kind.StartsWith("colour type 3"), indexed, kind + ": an indexed colour space");
            byte[] rows = stored.Decode();
            True((indexed ? HostileImageTests.Coloured(rows, 23, bits, (PdfArray)stored.Dictionary.Get("ColorSpace")!) : bits < 8 ? HostileFiles.EightBits(rows, 23, bits) : rows).SequenceEqual(pixels), kind + ": NuxPdf's reader gives the samples");
            True(alpha is null ? stored.Dictionary.Get("SMask") is null : ((PdfStream)stored.Dictionary.Get("SMask")!).Decode().SequenceEqual(alpha), kind + ": and the opacity");
        }

        var painted = IndependentReader.RenderEveryPage(saved);
        var paintedBefore = IndependentReader.RenderEveryPage(savedBefore);
        Equal((pictures.Count, pictures.Count), (painted.Count, paintedBefore.Count), "pages painted");
        for (int i = 0; i < pictures.Count; i++)
        {
            var (kind, pixels, alpha, _) = pictures[i];
            Equal((23, 11), (painted[i].Width, painted[i].Height), kind + ": a pixel for a point");
            True(painted[i].Rgb.SequenceEqual(paintedBefore[i].Rgb), kind + ": PDFBox paints the pixels it painted before");
            // And they are the picture, so far as that is known without mixing colours: on white, an opaque pixel is itself and a transparent one white.
            for (int p = 0, colours = pixels.Length / 253; p < 253; p++)
                for (int c = 0; c < 3 && (alpha is null || alpha[p] is 0 or 255); c++)
                    Equal(alpha is null || alpha[p] == 255 ? pixels[p * colours + c % colours] : 255, (int)painted[i].Rgb[p * 3 + c], $"{kind}: pixel {p}, colour {c}, as PDFBox paints it");
        }
    }

    [Fact]
    public static void TheInflaterAsksForTheLastByteOfItsDataWhenItNeedsItAndForNothingAfter()
    {
        // The checking pass rests on this of the runtime: compressed data that is in order is asked for to its last
        // byte once every byte it holds has been read and one more was asked for, and not beyond; data with a byte
        // after its end never asks for that byte; and data that lacks its last byte asks for more than there is.
        var random = new Random(68);
        foreach (int length in new[] { 1, 10, 1000, 65_536, 300_000, 3_000_000 })
            foreach (int level in new[] { 0, 1, 6 })
            {
                byte[] bytes = new byte[length];
                random.NextBytes(bytes.AsSpan(0, length / 2));
                byte[] data = HostileFiles.Zlib(bytes, level);
                foreach (var (what, given, inOrder) in new[] { ("as it is", data, true), ("with a byte after it", [.. data, 0], false), ("without its last byte", data[..^1], false) })
                {
                    // In one chunk, or in several, some of a single byte, with their eight bytes of kind and length and four of checksum between them.
                    using var file = new MemoryStream();
                    var chunks = new List<(int At, int Length)>();
                    for (int at = 0, cut; at < given.Length; at += cut)
                    {
                        cut = level == 0 ? given.Length : Math.Min(given.Length - at, random.Next(3) == 0 ? 1 : random.Next(1, Math.Max(2, given.Length / 20)));
                        file.Write(new byte[12]);
                        chunks.Add(((int)file.Length, cut));
                        file.Write(given, at, cut);
                    }
                    var source = new PngReader.Chunks(file.ToArray(), chunks, 0, lastByteAlone: true);
                    using var inflater = new ZLibStream(source, CompressionMode.Decompress);
                    inflater.ReadExactly(new byte[length]);
                    try { Equal(0, inflater.Read(new byte[1], 0, 1), $"{length:N0} bytes at level {level}, {what}: bytes after the last"); }
                    catch (InvalidDataException) when (!inOrder) { }
                    Equal(inOrder, source.AllWasNeededAndNoMore, $"{length:N0} bytes at level {level}, {what}: asked for every byte and for no more");
                }
            }
    }

    [Fact]
    public static void WhatADamagedPngPutsIntoThePdfAsItsOwnDataIsInOrder()
    {
        // Damaged files of the kinds whose own data can go into the PDF. Whatever is loaded with that data has, by the
        // runtime's inflater and not by NuxPdf's reader, exactly its rows, each with a filter of 0 to 4 in front, and
        // ends with the sum (Adler-32) of those rows: nothing a reader of the PDF could stumble over.
        var random = new Random(68);
        int own = 0, readAsBefore = 0, refused = 0;
        // (All of them in a short run too: they take under a second, and few of such small pictures keep their own data.)
        for (int i = 0; i < 16_000; i++)
        {
            var picture = HostileFiles.RandomPicture(random);
            if (picture.Interlaced || (picture.ColorType == 0 ? picture.BitDepth > 8 : picture.ColorType != 2 || picture.BitDepth != 8)) continue;
            byte[] file = HostileFiles.Damage(HostileFiles.Png(picture, random, random.Next(2) == 0 ? 30 : int.MaxValue), HostileFiles.Kind.Png, random, out string what);
            PdfImage image;
            try { image = PdfImage.FromBytes(file); }
            catch (PdfNotSupportedException) { refused++; continue; }
            var stored = HostileImageTests.Stored(image);
            if (stored.Dictionary.GetDict("DecodeParms") is not { } parms) { readAsBefore++; continue; }
            own++;
            int row = (parms.GetInt("Columns") * parms.GetInt("Colors") * parms.GetInt("BitsPerComponent") + 7) / 8 + 1;
            byte[] rows = ImageWorkTests.Inflated(stored.Data);
            Equal((image.PixelWidth, image.PixelHeight * row), (parms.GetInt("Columns"), rows.Length), $"case {i}, {what}: the rows of the picture, and no more");
            uint a = 1, b = 0;
            for (int at = 0; at < rows.Length; at++)
            {
                True(at % row != 0 || rows[at] <= 4, $"case {i}, {what}: row {at / row} has the filter {rows[at]}");
                a = (a + rows[at]) % 65521;
                b = (b + a) % 65521;
            }
            Equal(b << 16 | a, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(stored.Data.AsSpan(stored.Data.Length - 4)), $"case {i}, {what}: the data ends with the sum of its rows");
        }
        True(own >= 20 && readAsBefore >= 20 && refused >= 20, $"sanity: {own} with their own data, {readAsBefore} read as before, {refused} refused");
    }

    // ---- from the code review; a test with a KnownDefect trait starts to fail when its ticket is fixed ----

    /// <summary>
    /// A 16 x 16 JPEG with four colour components, every pixel of it the same. The library reads only the headers,
    /// but the file is whole, so that a checker that decodes the pictures of a saved file can decode this one.
    /// </summary>
    private static byte[] CmykJpeg(bool adobeMarker)
    {
        var jpeg = new List<byte> { 0xFF, 0xD8 };
        // Adobe's APP14 segment: "Adobe", version 100, two flag words, colour transform 0 (plain CMYK).
        if (adobeMarker) jpeg.AddRange(new byte[] { 0xFF, 0xEE, 0, 14, (byte)'A', (byte)'d', (byte)'o', (byte)'b', (byte)'e', 0, 100, 0, 0, 0, 0, 0 });
        // A quantization table, 0, of ones.
        jpeg.AddRange(new byte[] { 0xFF, 0xDB, 0, 67, 0 });
        jpeg.AddRange(Enumerable.Repeat((byte)1, 64));
        // Start of frame: 8 bits, 16 rows, 16 columns, four components, each one sample a pixel and quantized by table 0.
        jpeg.AddRange(new byte[] { 0xFF, 0xC0, 0, 20, 8, 0, 16, 0, 16, 4, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0, 4, 0x11, 0 });
        // Two Huffman tables, 0 for the DC and 0 for the AC coefficients, each with one code, the single bit 0: for a DC
        // difference of 0, and for the end of a block.
        byte[] oneCode = new byte[16];
        oneCode[0] = 1;
        jpeg.AddRange(new byte[] { 0xFF, 0xC4, 0, 38, 0x00 });
        jpeg.AddRange(oneCode);
        jpeg.Add(0);
        jpeg.Add(0x10);
        jpeg.AddRange(oneCode);
        jpeg.Add(0);
        // The scan of all four components, with the two tables. Its 16 blocks, four for each eight by eight square, are two
        // zero bits each: a DC of 0 and the end of the block at once.
        jpeg.AddRange(new byte[] { 0xFF, 0xDA, 0, 14, 4, 1, 0, 2, 0, 3, 0, 4, 0, 0, 63, 0 });
        jpeg.AddRange(new byte[4]);
        jpeg.AddRange(new byte[] { 0xFF, 0xD9 });
        return jpeg.ToArray();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void TheTestCmykJpegIsWhole(bool adobeMarker)
    {
        // The segments of a baseline JPEG (ITU T.81, annex B): the start of the image, the tables and the frame, then a
        // scan, its coded data and the end of the image. Each segment's length covers it exactly.
        byte[] jpeg = CmykJpeg(adobeMarker);
        var markers = new List<string>();
        Equal(0xFFD8, jpeg[0] << 8 | jpeg[1], "the start of the image:");
        int at = 2;
        while (true)
        {
            Equal(0xFF, (int)jpeg[at], $"a marker at {at}:");
            int marker = jpeg[at + 1], length = jpeg[at + 2] << 8 | jpeg[at + 3];
            markers.Add(marker.ToString("X2"));
            at += 2 + length;
            if (marker == 0xDA) break;
        }
        Equal(adobeMarker ? "EE, DB, C0, C4, DA" : "DB, C0, C4, DA", string.Join(", ", markers));
        Equal(4, jpeg.Length - 2 - at, "the coded data of 16 blocks, two bits each:");
        Assert.DoesNotContain((byte)0xFF, jpeg[at..^2]);
        Equal(0xFFD9, jpeg[^2] << 8 | jpeg[^1], "the end of the image:");
    }

    /// <param name="image">The file of a picture.</param>
    /// <param name="sound">False for a picture that is faulty on purpose: its PDF is not kept for the checker (<see cref="TestOutput"/>).</param>
    private static PdfDictionary Embedded(byte[] image, bool sound = true)
    {
        var doc = new PdfDocument();
        doc.AddPage().Graphics.DrawImage(PdfImage.FromBytes(image), 0, 0, 10);
        var saved = sound ? RoundTrip(doc) : PdfDocument.Open(doc.ToArray());
        return ((PdfStream)saved.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve()).Dictionary;
    }

    /// <summary>
    /// An 8 x 8 JPEG with four colour components, each of them 0 or 255 all over: one block for each component, with
    /// nothing in it but the level of the whole block (ITU T.81, annex F.1.2). With every value of a quantization
    /// table 1, a level of -1024 comes out as the sample 0 and one of 1016 as 255.
    /// </summary>
    /// <param name="segment">Adobe's APP14 segment, or another one in its place, or none.</param>
    /// <param name="segmentAfterFrame">The segment stands behind the frame header, not before it.</param>
    /// <param name="full">Which of the four components are 255.</param>
    private static byte[] CmykJpeg(byte[]? segment, bool segmentAfterFrame, params bool[] full)
    {
        var jpeg = new List<byte> { 0xFF, 0xD8 };
        if (segment != null && !segmentAfterFrame) jpeg.AddRange(segment);
        jpeg.AddRange(new byte[] { 0xFF, 0xDB, 0, 67, 0 });
        jpeg.AddRange(Enumerable.Repeat((byte)1, 64));
        jpeg.AddRange(new byte[] { 0xFF, 0xC0, 0, 20, 8, 0, 8, 0, 8, 4, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0, 4, 0x11, 0 });
        if (segment != null && segmentAfterFrame) jpeg.AddRange(segment);
        // The table for the levels has two codes: the bit 0 for a level of ten bits, the bits 10 for one of eleven.
        // The table for the rest of a block has one, the bit 0, for the end of the block.
        jpeg.AddRange(new byte[] { 0xFF, 0xC4, 0, 21, 0x00, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 10, 11 });
        jpeg.AddRange(new byte[] { 0xFF, 0xC4, 0, 20, 0x10, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
        jpeg.AddRange(new byte[] { 0xFF, 0xDA, 0, 14, 4, 1, 0, 2, 0, 3, 0, 4, 0, 0, 63, 0 });
        var bits = new LzwData.Bits();
        foreach (bool high in full)
        {
            // 1016 as it is, in ten bits. A negative level is written as one less, in as many bits: -1024 as 1023 in eleven.
            if (high) { bits.Write(0, 1); bits.Write(1016, 10); }
            else { bits.Write(0b10, 2); bits.Write(1023, 11); }
            bits.Write(0, 1);
        }
        // The last byte is filled up with ones, and a byte of 255 is followed by one of zero, so that it is not read as a marker.
        bits.Write(0xFF, (8 - (full.Sum(high => high ? 12 : 14) % 8)) % 8);
        foreach (byte b in bits.ToArray()) { jpeg.Add(b); if (b == 0xFF) jpeg.Add(0); }
        jpeg.AddRange(new byte[] { 0xFF, 0xD9 });
        return jpeg.ToArray();
    }

    private static byte[] App14(string name, int length = 14)
    {
        var segment = new byte[2 + length];
        (segment[0], segment[1], segment[3]) = (0xFF, 0xEE, (byte)length);
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(segment, 4);
        if (length >= 9) segment[10] = 100;   // the version
        return segment;
    }

    [Fact]
    public static void OnlyAdobeCmykJpegsAreMarkedAsInverted()
    {
        // Adobe's software stores CMYK inverted and says so with its marker; the image then needs a Decode array.
        // Until NUXPDF-29 every JPEG of four components got one, so a picture from other software came out as its negative.
        var adobe = Embedded(CmykJpeg(adobeMarker: true));
        Equal("DeviceCMYK", adobe.GetName("ColorSpace"));
        Equal("1 0 1 0 1 0 1 0", string.Join(" ", adobe.GetArray("Decode")!.Items.Select(n => ((PdfNumber)n).Value)), "an Adobe CMYK JPEG is marked as inverted:");
        var other = Embedded(CmykJpeg(adobeMarker: false));
        Equal("DeviceCMYK", other.GetName("ColorSpace"));
        Assert.Null(other.Get("Decode"));
    }

    [Theory]
    [InlineData("Adobe", 14, false, true)]
    // The segment may stand anywhere before the picture's data (ITU T.81, B.2.1): behind the frame header too.
    [InlineData("Adobe", 14, true, true)]
    // A longer segment of that name is Adobe's as well.
    [InlineData("Adobe", 20, false, true)]
    // Another program's segment under the same marker, and one too short to be Adobe's, which has twelve bytes.
    [InlineData("Other", 14, false, false)]
    [InlineData("Adobe", 9, false, false)]
    [InlineData("Adobe", 9, true, false)]
    public static void ACmykJpegIsToldByAdobesSegmentWhereverItStands(string name, int length, bool afterFrame, bool inverted)
    {
        var image = Embedded(CmykJpeg(App14(name, length), afterFrame, true, false, false, true));
        Equal("DeviceCMYK", image.GetName("ColorSpace"));
        Equal(inverted, image.Get("Decode") != null, "marked as inverted:");
    }

    [Theory]
    // A marker may have any number of bytes of 255 before it (ITU T.81, B.1.1.2).
    [InlineData("FF", "", true)]
    [InlineData("FFFFFF", "FFFF", true)]
    [InlineData("", "FF", true)]
    // Bytes that belong to nothing, and a marker that stands alone, are stepped over as they are before the frame header.
    [InlineData("00", "", true)]
    [InlineData("1234", "00", true)]
    [InlineData("FF01", "", true)]
    [InlineData("FF", "", false)]
    [InlineData("00", "FF", false)]
    public static void AdobesSegmentIsFoundBehindBytesThatFillUpTheSpaceBeforeAMarker(string before, string after, bool afterFrame)
    {
        // Until this was fixed in NUXPDF-29, looking behind the frame header stopped at the first such byte, and
        // the picture, marked as Adobe's and stored the other way round, came out as its negative.
        byte[] segment = [.. Convert.FromHexString(before), .. App14("Adobe"), .. Convert.FromHexString(after)];
        // Bytes other than 255 between segments are a fault in a JPEG, which a checker warns about.
        bool sound = !(before + after).Contains("00") && before != "1234";
        var image = Embedded(CmykJpeg(segment, afterFrame, true, false, false, true), sound);
        Equal("DeviceCMYK", image.GetName("ColorSpace"));
        True(image.Get("Decode") != null, "the picture is marked as inverted");
        // The same bytes without the segment: nothing in them is taken for it.
        byte[] other = [.. Convert.FromHexString(before), .. App14("Other"), .. Convert.FromHexString(after)];
        Assert.Null(Embedded(CmykJpeg(other, afterFrame, true, false, false, true), sound).Get("Decode"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ACmykJpegComesOutInItsColoursWithAdobesSegmentAndWithoutIt(bool adobeMarker)
    {
        // Magenta and yellow ink, which is red. A file without Adobe's segment has 255 for an ink that is there,
        // as a PDF reads it. One with the segment has 0 there: the same picture, stored the other way round.
        byte[] jpeg = adobeMarker ? CmykJpeg(App14("Adobe"), false, true, false, false, true) : CmykJpeg(null, false, false, true, true, false);
        var doc = new PdfDocument();
        doc.AddPage(new PageSize(100, 100)).Graphics.DrawImage(PdfImage.FromBytes(jpeg), 0, 0, 100);
        var (r, g, b) = IndependentReader.Render(TestOutput.Record(doc.ToArray())).Pixel(50, 50);
        True(r > 200 && g < 80 && b < 80, $"the picture is red: it was drawn as ({r}, {g}, {b})");
    }

    /// <summary>A stream that never ends: a file, and zeros after it.</summary>
    private sealed class Endless(byte[] start) : Stream
    {
        public long Given;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i++) buffer[offset + i] = Given + i < start.Length ? start[Given + i] : (byte)0;
            Given += count;
            return count;
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public static void AStreamWithoutAnEndIsRefusedAsTooLarge()
    {
        // NUXPDF-173: an IOException came, which no description names.
        byte[] file = File.ReadAllBytes(Asset("logo.png"));
        var endless = new Endless(file);
        var e = Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromStream(endless, PdfImageOptions.Default, 1_000_000));
        Assert.Contains("larger than 2 GB", e.Message);
        True(endless.Given < 1_200_000, "read no further than the limit");
        Equal(PdfImage.FromBytes(file).PixelWidth, PdfImage.FromStream(new MemoryStream(file), PdfImageOptions.Default, file.Length).PixelWidth);
        Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromStream(new MemoryStream(file), PdfImageOptions.Default, file.Length - 1));
    }

    // A JPEG file up to the end of its frame header, with a segment of a program in front of that.
    private static byte[] StartOfJpeg(int width, int height, int before, byte marker = 0xC0) =>
        [0xFF, 0xD8, 0xFF, 0xE1, (byte)((before + 2) >> 8), (byte)(before + 2), .. new byte[before], 0xFF, marker, 0, 11, 8,
            (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 1, 1, 0x11, 0];

    public static TheoryData<string, byte[]> WhatTheStartOfAFileRefuses()
    {
        byte[] png = HostileFiles.PngOfZeros(8000, 8000, 2, 8);
        return new()
        {
            { "no image", new byte[12] },
            { "a GIF image", [.. "GIF89a"u8, .. new byte[20]] },
            { "a PNG image of too many pixels", HostileFiles.PngOfZeros(8000, 8001, 0, 8)[..33] },
            { "a PNG image of too many bytes", png[..33] },
            { "a PNG image with a palette", HostileFiles.PngOfZeros(8000, 8000, 3, 1)[..33] },
            { "a JPEG image of too many pixels", StartOfJpeg(8000, 8001, 10) },
            { "a JPEG image with much in front", StartOfJpeg(8000, 8001, 65000) },
            { "a lossless JPEG image", StartOfJpeg(8000, 8001, 10, 0xC3) },
        };
    }

    [Theory]
    [MemberData(nameof(WhatTheStartOfAFileRefuses))]
    public static void AStreamIsNotReadFurtherWhenItsStartIsEnoughToRefuseIt(string what, byte[] start)
    {
        // NUXPDF-202: up to 2 GB were read before the header was looked at.
        var limits = new PdfImageOptions { MaxPixels = 64_000_000, MaxDecodedSize = 128_000_000 };
        var endless = new Endless(start);
        string message = Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromStream(endless, limits, 1_000_000)).Message;
        True(endless.Given <= start.Length + 81920, $"{what}: {endless.Given} bytes read");
        // It is told what is told of the whole file.
        Assert.Equal(Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromBytes([.. start, .. new byte[200]], limits)).Message, message);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(2, true)]
    public static void AStreamIsToldTheSizeThatItsFileIsTold(int colorType, bool headerAgain)
    {
        // The transparency, which counts, is in a chunk behind the header. And of two headers the last one holds.
        byte[] png = HostileFiles.PngOfZeros(101, 57, colorType, 8), small = HostileFiles.PngOfZeros(1, 1, colorType, 8);
        byte[] file = headerAgain ? [.. png[..33], .. small[8..]] : [.. png[..33], 0, 0, 0, 6, .. "tRNS"u8, 0, 1, 0, 2, 0, 3, 0, 0, 0, 0, .. png[33..]];
        var limits = new PdfImageOptions { MaxDecodedSize = 15 };
        string? told = Record.Exception(() => PdfImage.FromBytes(file, limits))?.Message;
        Equal(headerAgain, told is null, "loaded");
        Equal(told, Record.Exception(() => PdfImage.FromStream(new MemoryStream(file), limits))?.Message, "at once");
        Equal(told, Record.Exception(() => PdfImage.FromStream(new Drops(file), limits))?.Message, "in drops");
    }

    /// <summary>A stream that gives one byte at a time, as a slow connection can.</summary>
    private sealed class Drops(byte[] data) : MemoryStream(data)
    {
        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(1, buffer.Length)]);
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(1, count));
    }

    [Theory]
    [InlineData("logo.png")]
    [InlineData("logo-gray.png")]
    [InlineData("photo.jpg")]
    public static void AnImageThatComesInDropsIsTheSameImage(string name)
    {
        byte[] file = File.ReadAllBytes(Asset(name));
        var (whole, drops) = (PdfImage.FromBytes(file), PdfImage.FromStream(new Drops(file)));
        Equal((whole.PixelWidth, whole.PixelHeight), (drops.PixelWidth, drops.PixelHeight));
        True(whole.ToFile().Span.SequenceEqual(drops.ToFile().Span), "the picture is the same");
        // At the limit it is loaded, and at one pixel less it is not.
        long pixels = (long)whole.PixelWidth * whole.PixelHeight;
        PdfImage.FromStream(new Drops(file), new PdfImageOptions { MaxPixels = pixels });
        var slow = new Drops(file);
        Assert.Contains("MaxPixels", Assert.Throws<PdfNotSupportedException>(() => PdfImage.FromStream(slow, new PdfImageOptions { MaxPixels = pixels - 1 })).Message);
        True(slow.Position < file.Length, $"refused after {slow.Position} of {file.Length} bytes");
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 16)]
    [InlineData(2, 8)]
    [InlineData(2, 16)]
    [InlineData(3, 1)]
    [InlineData(3, 8)]
    [InlineData(4, 8)]
    [InlineData(6, 16)]
    public static void TheStartOfAPngFileIsNotRefusedWhereTheFileIsLoaded(int colorType, int bits)
    {
        // The least limit with which the whole file is loaded is enough for its start, and one byte less refuses that.
        byte[] png = HostileFiles.PngOfZeros(101, 57, colorType, bits);
        long least = Enumerable.Range(1, 100_000).First(size => Record.Exception(() => PdfImage.FromBytes(png, new PdfImageOptions { MaxDecodedSize = size })) is null);
        True(!PngReader.IsBeyond(png.AsSpan(0, PngReader.HeaderEnd), new PdfImageOptions { MaxDecodedSize = least }), "within the limit");
        True(PngReader.IsBeyond(png.AsSpan(0, PngReader.HeaderEnd), new PdfImageOptions { MaxDecodedSize = least - 1 }), "beyond it");
    }
}

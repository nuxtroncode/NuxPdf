using System.Buffers.Binary;
using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>What is in a picture's file beside the picture, such as the place where a photo was taken, goes into no document (NUXPDF-165).</summary>
public static class HiddenImageDataTests
{
    private const string Secret = "ZQSECRET";

    // ---- pictures -------------------------------------------------------------------------------------------

    /// <summary>The ways of coding a JPEG picture that differ in where markers stand.</summary>
    public enum Way { OneScan, ScanForEachComponent, RestartMarkers, Progressive, Grey, Cmyk }

    private static byte[] Segment(int marker, params byte[] content) =>
        [0xFF, (byte)marker, (byte)((content.Length + 2) >> 8), (byte)(content.Length + 2), .. content];

    private static byte[] Text(string text) => Encoding.Latin1.GetBytes(text);

    private static readonly byte[] Jfif = Segment(0xE0, [.. Text("JFIF\0"), 1, 2, 0, 0, 1, 0, 1, 0, 0]);
    private static readonly byte[] Adobe = Segment(0xEE, [.. Text("Adobe"), 0, 100, 0, 0, 0, 0, 0]);

    /// <summary>
    /// The parts of a whole JPEG file of 16 by 8 pixels, red on the left and blue on the right: a marker or a segment
    /// each, a scan with its coded data as one part. Of each block of 64 samples only the level is coded (ITU T.81,
    /// annex F and G), with a table that has a code of four bits for each length a level can have.
    /// </summary>
    private static List<byte[]> Parts(Way way)
    {
        int count = way switch { Way.Grey => 1, Way.Cmyk => 4, _ => 3 };
        // The samples of each component, left and right: red and blue as JFIF codes colours, or as ink.
        (int, int)[] samples = way switch
        {
            Way.Grey => [(40, 200)],
            Way.Cmyk => [(255, 0), (0, 0), (0, 255), (255, 255)],   // as Adobe stores ink: 255 for none
            _ => [(76, 29), (85, 255), (255, 107)],
        };
        byte[] codes = new byte[16], one = new byte[16];
        codes[3] = 12;
        one[0] = 1;
        var parts = new List<byte[]> { new byte[] { 0xFF, 0xD8 }, way == Way.Cmyk ? Adobe : Jfif };
        parts.Add(Segment(0xDB, [0, .. Enumerable.Repeat((byte)1, 64)]));
        parts.Add(Segment(way == Way.Progressive ? 0xC2 : 0xC0, [8, 0, 8, 0, 16, (byte)count, .. Enumerable.Range(1, count).SelectMany(c => new byte[] { (byte)c, 0x11, 0 })]));
        parts.Add(Segment(0xC4, [0x00, .. codes, .. Enumerable.Range(0, 12).Select(n => (byte)n)]));
        if (way != Way.Progressive) parts.Add(Segment(0xC4, [0x10, .. one, 0]));
        if (way == Way.RestartMarkers) parts.Add(Segment(0xDD, 0, 1));
        if (way == Way.ScanForEachComponent) for (int c = 0; c < count; c++) parts.Add(Scan([c], 0, 63));
        else parts.Add(Scan([.. Enumerable.Range(0, count)], 0, way == Way.Progressive ? 0 : 63));
        if (way == Way.Progressive)
        {
            // The rest of the blocks, of which there is nothing: a table and a scan for each component.
            for (int c = 0; c < count; c++)
            {
                parts.Add(Segment(0xC4, [0x10, .. one, 0]));
                parts.Add([.. Segment(0xDA, 1, (byte)(c + 1), 0, 1, 63, 0), 0x3F]);
            }
        }
        parts.Add([0xFF, 0xD9]);
        return parts;

        byte[] Scan(int[] components, int first, int last)
        {
            var scan = new List<byte>(Segment(0xDA, [(byte)components.Length, .. components.SelectMany(c => new byte[] { (byte)(c + 1), 0 }), (byte)first, (byte)last, 0]));
            var bits = new LzwData.Bits();
            int written = 0;
            var before = new int[count];
            void Write(int value, int length) { bits.Write(value, length); written += length; }
            void Flush()
            {
                if (written % 8 != 0) Write((1 << 8 - written % 8) - 1, 8 - written % 8);
                foreach (byte b in bits.ToArray()) { scan.Add(b); if (b == 0xFF) scan.Add(0); }
                (bits, written) = (new LzwData.Bits(), 0);
            }
            for (int side = 0; side < 2; side++)
            {
                if (side == 1 && way == Way.RestartMarkers)
                {
                    Flush();
                    scan.AddRange(new byte[] { 0xFF, 0xD0 });
                    Array.Clear(before);
                }
                foreach (int c in components)
                {
                    int level = 8 * ((side == 0 ? samples[c].Item1 : samples[c].Item2) - 128), step = level - before[c];
                    before[c] = level;
                    int length = step == 0 ? 0 : 1 + System.Numerics.BitOperations.Log2((uint)Math.Abs(step));
                    Write(length, 4);
                    if (length > 0) Write(step > 0 ? step : step + (1 << length) - 1, length);
                    if (last > 0) Write(0, 1);
                }
            }
            Flush();
            return [.. scan];
        }
    }

    private static byte[] File(IEnumerable<byte[]> parts) => [.. parts.SelectMany(part => part)];

    private static byte[] Picture(Way way) => File(Parts(way));

    /// <summary>Exif data with the direction of the picture, the description of it and the place it was taken at.</summary>
    private static byte[] Exif(int orientation, byte[]? preview = null) => Segment(0xE1,
    [
        .. Text("Exif\0\0MM\0*"), 0, 0, 0, 8, 0, 2,
        0x01, 0x0E, 0, 2, 0, 0, 0, 8, 0, 0, 0, 38, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0,
        .. Text(Secret + " GPS 52.5200N 13.4050E"), .. preview ?? [],
    ]);

    /// <summary>What programs and cameras put into a JPEG file beside the picture, each with the text that is looked for.</summary>
    private static IEnumerable<(string Name, byte[] Bytes)> Hidden()
    {
        byte[] preview = Picture(Way.Grey);
        yield return ("Exif", Exif(1));
        yield return ("Exif with a preview", Exif(1, preview));
        yield return ("XMP", Segment(0xE1, Text("http://ns.adobe.com/xap/1.0/\0<x:xmpmeta>" + Secret)));
        yield return ("extended XMP", Segment(0xE1, Text("http://ns.adobe.com/xmp/extension/\0" + Secret)));
        yield return ("a comment", Segment(0xFE, Text(Secret)));
        yield return ("Photoshop and IPTC", Segment(0xED, Text("Photoshop 3.0\08BIM\x04\x04" + Secret)));
        yield return ("a preview beside JFIF", Segment(0xE0, [.. Text("JFXX\0\x10" + Secret), .. preview]));
        yield return ("a list of further pictures", Segment(0xE2, Text("MPF\0" + Secret)));
        yield return ("the same marker as Adobe's", Segment(0xEE, Text("Other" + Secret)));
        foreach (int marker in Enumerable.Range(0xE3, 13).Except([0xED, 0xEE])) yield return ($"APP{marker - 0xE0}", Segment(marker, Text(Secret)));
        yield return ("several", [.. Exif(1, preview), .. Segment(0xFE, Text(Secret)), .. Segment(0xE2, Text("MPF\0" + Secret))]);
    }

    private static PdfStream Stored(PdfImage image) => (PdfStream)image.CreateXObject().Resolve();

    private static byte[] InPdf(byte[] file) => Stored(PdfImage.FromBytes(file)).RawData.ToArray();

    private static byte[] InRtf(byte[] file)
    {
        var doc = new Document();
        doc.AddSection().AddImage(PdfImage.FromBytes(file), width: 100);
        string rtf = doc.ToRtf();
        int from = rtf.IndexOf('\n', rtf.IndexOf("{\\pict", StringComparison.Ordinal));
        return Convert.FromHexString(rtf[from..rtf.IndexOf('}', from)].Replace("\n", ""));
    }

    private static bool Holds(byte[] data, string text = Secret) => data.AsSpan().IndexOf(Text(text)) >= 0;

    private static void Same(byte[] expected, byte[] actual, string what) =>
        True(expected.AsSpan().SequenceEqual(actual), $"{what}: {expected.Length} bytes were expected and {actual.Length} came out, the first {expected.AsSpan().CommonPrefixLength(actual)} the same");

    // ---- JPEG -----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(Way.OneScan)]
    [InlineData(Way.ScanForEachComponent)]
    [InlineData(Way.RestartMarkers)]
    [InlineData(Way.Progressive)]
    [InlineData(Way.Grey)]
    [InlineData(Way.Cmyk)]
    public static void WhatIsNotThePictureIsLeftOutWhereverItStands(Way way)
    {
        var parts = Parts(way);
        byte[] clean = File(parts);
        Same(clean, InPdf(clean), "a file with nothing beside the picture, in a PDF");
        Same(clean, InRtf(clean), "a file with nothing beside the picture, in an RTF file");
        foreach (var (name, hidden) in Hidden())
            for (int at = 1; at <= parts.Count; at++)
            {
                byte[] file = File([.. parts[..at], hidden, .. parts[at..]]);
                string where = $"{name}, behind part {at} of {parts.Count}";
                True(Holds(file), "sanity: the text is in the file");
                Same(clean, InPdf(file), where + ", in a PDF");
                Same(clean, InRtf(file), where + ", in an RTF file");
            }
        // In every place at once, and a second picture behind the end.
        byte[] everywhere = [.. File([parts[0], .. parts[1..].SelectMany(part => Hidden().Select(h => h.Bytes).Append(part))]), .. Hidden().Last().Bytes, .. clean, .. Text(Secret)];
        Same(clean, InPdf(everywhere), "in every place");
        var doc = new Document();
        doc.AddSection().AddImage(PdfImage.FromBytes(everywhere), width: 100);
        True(!Holds(doc.Render().ToArray()), "the text is nowhere in the PDF");
    }

    [Theory]
    [InlineData(Way.OneScan)]
    [InlineData(Way.ScanForEachComponent)]
    [InlineData(Way.RestartMarkers)]
    [InlineData(Way.Progressive)]
    [InlineData(Way.Cmyk)]
    public static void ThePictureShowsTheSamePixels(Way way)
    {
        var parts = Parts(way);
        byte[] marked = [.. File([.. parts[..1], Exif(1, Picture(Way.Grey)), .. parts[1..^1], Segment(0xFE, Text(Secret)), parts[^1]]), .. Picture(Way.Grey)];
        var doc = new PdfDocument();
        doc.AddPage(new PageSize(160, 80)).Graphics.DrawImage(PdfImage.FromBytes(marked), 0, 0, 160, 80);
        // The file as it is, with the dictionary that belongs to it: what NuxPdf wrote until this was changed.
        var before = PdfImage.FromBytes(marked);
        var whole = new PdfDocument();
        whole.AddPage(new PageSize(160, 80)).Graphics.DrawImage(before, 0, 0, 160, 80);
        var drawn = whole.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!;
        string name = drawn.Entries.Keys.Single();
        drawn[name] = new PdfRef(new PdfStream(Stored(before).Dictionary, marked));
        var now = IndependentReader.Render(TestOutput.Record(doc.ToArray()));
        var then = IndependentReader.Render(whole.ToArray());
        True(Holds(whole.ToArray()) && !Holds(doc.ToArray()), "sanity: one PDF holds the file as it is, the other does not");
        for (int y = 0; y < 80; y++)
            for (int x = 0; x < 160; x++) Equal(then.Pixel(x, y), now.Pixel(x, y), $"{x}, {y}:");
        var (left, right) = (now.Pixel(40, 40), now.Pixel(120, 40));
        True(left.R > 180 && left.B < 80 && right.B > 130 && right.R < 100, $"red on the left and blue on the right: {left}, {right}");
    }

    [Fact]
    public static void WhatSaysHowThePictureLooksStays()
    {
        var parts = Parts(Way.OneScan);
        byte[] profile = Segment(0xE2, [.. Text("ICC_PROFILE\0"), 1, 1, .. Text("a colour profile")]);
        byte[] file = File([parts[0], parts[1], profile, Adobe, .. parts[2..]]);
        Same(file, InPdf(file), "a colour profile and Adobe's segment");
        Same(file, InRtf(file), "a colour profile and Adobe's segment, in an RTF file");

        // A preview in the JFIF segment, of one by two pixels, and more behind it and behind Adobe's twelve bytes.
        byte[] jfif = Segment(0xE0, [.. Jfif[4..16], 1, 2, .. Text("ABCDEF" + Secret)]);
        byte[] adobe = Segment(0xEE, [.. Adobe[4..], .. Text(Secret)]);
        Same(file, InPdf(File([parts[0], jfif, profile, adobe, .. parts[2..]])), "with a preview in the JFIF segment");
        // Shorter ones are not what they say they are, and stay as they are.
        foreach (byte[] other in new[] { Segment(0xE0, Text("JFIF\0\x01")), Segment(0xEE, Text("Adobe\0")) })
        {
            file = File([parts[0], other, .. parts[2..]]);
            Same(file, InPdf(file), "a short segment");
        }
        // The number of lines behind the scan (DNL).
        file = File([.. parts[..^1], Segment(0xDC, 0, 8), parts[^1]]);
        Same(file, InPdf(File([.. parts[..^1], Segment(0xFE, Text(Secret)), Segment(0xDC, 0, 8), Segment(0xFE, Text(Secret)), parts[^1]])), "the number of lines behind the scan");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public static void APhotoIsStillTurnedUpright(int orientation)
    {
        var parts = Parts(Way.OneScan);
        foreach (int at in new[] { 1, 2, 3 })
        {
            byte[] file = File([.. parts[..at], Exif(orientation), .. parts[at..], Text(Secret)]);
            var image = PdfImage.FromBytes(file);
            Equal(orientation >= 5 ? (8, 16) : (16, 8), (image.PixelWidth, image.PixelHeight));
            Same(File(parts), Stored(image).RawData.ToArray(), "in a PDF");

            var doc = new PdfDocument();
            doc.AddPage(new PageSize(100, 100)).Graphics.DrawImage(image, 0, 0, 100, 100);
            var page = IndependentReader.Render(TestOutput.Record(doc.ToArray()));
            // The red half of the stored picture is at its left. (Exif, tag 274: where the first row and column are seen.)
            var red = orientation switch { 1 or 4 => (20, 50), 2 or 3 => (80, 50), 5 or 6 => (50, 20), _ => (50, 80) };
            var seen = page.Pixel(red.Item1, red.Item2);
            var opposite = page.Pixel(100 - red.Item1, 100 - red.Item2);
            True(seen.R > 180 && seen.B < 80 && opposite.B > 130 && opposite.R < 100, $"direction {orientation}: {seen} and {opposite}");

            // An RTF file holds the picture as a file, which says itself how it is turned, and nothing else.
            byte[] rtf = InRtf(file);
            byte[] direction = orientation == 1 ? [] : Segment(0xE1, [.. Text("Exif\0\0MM\0*"), 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0]);
            Same(File([.. parts[..at], direction, .. parts[at..]]), rtf, "in an RTF file");
            Equal(orientation, PdfImage.FromBytes(rtf).Orientation);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ADirectionOfFourBytesTurnsThePhotoToo(bool little)
    {
        byte[] Number(int value, int size) => [.. Enumerable.Range(0, size).Select(i => (byte)(value >> 8 * (little ? i : size - 1 - i)))];
        var parts = Parts(Way.OneScan);
        PdfImage Photo(int type, int direction) => PdfImage.FromBytes(File([parts[0], Segment(0xE1, [.. Text("Exif\0\0" + (little ? "II" : "MM")), .. Number(42, 2), .. Number(8, 4), .. Number(1, 2),
            .. Number(0x0112, 2), .. Number(type, 2), .. Number(1, 4), .. type == 4 ? Number(direction, 4) : [.. Number(direction, 2), 0, 0], .. Number(0, 4)]), .. parts[1..]]));
        for (int direction = 1; direction <= 8; direction++) foreach (int type in new[] { 3, 4 }) Equal(direction, Photo(type, direction).Orientation);
        foreach (int none in new[] { 0, 9, 0x10006, 0x60000, -1 }) Equal(1, Photo(4, none).Orientation);
    }

    [Fact]
    public static void TheResolutionInExifDataIsStillUsed()
    {
        // 300 to the inch, across and down.
        byte[] exif = Segment(0xE1,
        [
            .. Text("Exif\0\0MM\0*"), 0, 0, 0, 8, 0, 2,
            0x01, 0x1A, 0, 5, 0, 0, 0, 1, 0, 0, 0, 38, 0x01, 0x1B, 0, 5, 0, 0, 0, 1, 0, 0, 0, 38, 0, 0, 0, 0,
            0, 0, 0x01, 0x2C, 0, 0, 0, 1,
        ]);
        var parts = Parts(Way.OneScan);
        var image = PdfImage.FromBytes(File([parts[0], exif, .. parts[1..]]));
        Near(16 * 72 / 300.0, image.NaturalWidth);
        Same(File(parts), Stored(image).RawData.ToArray(), "in a PDF");
        Near(16 * 72 / 300.0, image.NaturalWidth);
    }

    // ---- JPEG files that are not in order -------------------------------------------------------------------

    [Fact]
    public static void BytesBetweenThePartsOfAFileDoNotKeepWhatIsHidden()
    {
        var parts = Parts(Way.Progressive);
        byte[] clean = File(parts), comment = Segment(0xFE, Text(Secret)), exif = Exif(1, Picture(Way.Grey)), fill = [0xFF, 0xFF, 0xFF];
        // Any number of bytes of 255 may stand before a marker.
        Same(clean, InPdf(File([parts[0], exif, fill, .. parts[1..]])), "bytes of 255 behind Exif data");
        Same(clean, InPdf(File([.. parts[..^1], comment, fill, parts[^1], fill])), "bytes of 255 behind a comment behind a scan");
        Same(File([parts[0], fill, .. parts[1..]]), InPdf(File([parts[0], fill, .. parts[1..], comment])), "bytes of 255 behind nothing that is left out");
        // Bytes that belong to nothing, behind a segment that is left out: a segment that gives too small a length too.
        foreach (byte[] stray in new[] { new byte[9], Text(Secret), [0xFF, 0, 0, 2, 0xFF, 0, 0, 2] })
            Same(clean, InPdf(File([parts[0], exif, stray, comment, stray, .. parts[1..]])), "bytes that belong to nothing");
        // Many programs fill up with 0. Exif data can hold bytes that look like a marker, a preview, or one without its end.
        // Its length can also be given two bytes too short, by a program that does not count the length itself.
        foreach (var (what, more) in new (string, byte[])[] { ("nothing", []), ("FF C4", [1, 0xFF, 0xC4, 1, 0xFF, 0xDA, 2]), ("a preview", Picture(Way.Grey)), ("a preview without its end", Picture(Way.Grey)[..^2]) })
        {
            byte[] camera = Exif(1, more), notCounted = [.. camera];
            notCounted[3] -= 2;
            foreach (byte[] stray in new byte[][] { [0], [0, 0, 0], new byte[600], [0, 0xFF], [7, 8] })
                foreach (int at in new[] { 1, 2, 4 }.Where(at => at < 4 || more.Length == 0 || more[^1] == 0xD9 || stray[0] == 0))
                    Same(clean, InPdf(File([.. parts[..at], camera, stray, .. parts[at..]])), $"Exif data with {what}, then {Convert.ToHexString(stray)}, behind part {at}");
            if (more.Length > 0 && more[^1] != 0xD9) Same(clean, InPdf(File([parts[0], notCounted, .. parts[1..]])), $"Exif data with {what}, its length two too short");
        }
        for (int at = 4; at < parts.Count; at++)
            Same(clean, InPdf(File([.. parts[..at], comment, new byte[3], .. parts[at..]])), $"a comment and bytes of 0 behind part {at}");
        // Behind a segment that stays, bytes that fill up stay too, and others do not.
        Same(File([.. parts[..2], new byte[2], .. parts[2..]]), InPdf(File([.. parts[..2], new byte[2], .. parts[2..], comment])), "bytes of 0 behind the JFIF segment");
        Same(clean, InPdf(File([.. parts[..2], Text(Secret), .. parts[2..]])), "a text behind the JFIF segment");
        // The start of the image twice, and another picture behind one that has no end.
        Same(File([parts[0], .. parts]), InPdf(File([parts[0], parts[0], exif, .. parts[1..]])), "the start of the image twice");
        Same(clean, InPdf([.. File(parts[..^1]), .. parts[0], .. exif, .. File(parts[1..])]), "another picture behind one without its end");
        Same(clean, InPdf([.. File(parts[..^1]), .. comment, .. parts[0], .. exif, .. File(parts[1..])]), "a comment between the two");
        // A marker without content, which says nothing, behind a segment that is left out, and at the start.
        Same(clean, InPdf(File([parts[0], comment, [0xFF, 0x01], comment, .. parts[1..]])), "a marker without content");
        Same(File([parts[0], [0xFF, 0x01], .. parts[1..]]), InPdf(File([parts[0], [0xFF, 0x01], comment, .. parts[1..]])), "a marker without content at the start");
    }

    [Fact]
    public static void WhereAFileCannotBeFollowedItsBytesStay()
    {
        var parts = Parts(Way.Progressive);
        byte[] comment = Segment(0xFE, Text(Secret)), clean = File(parts);
        byte[] rest = File([.. parts[2..], comment]);
        byte[] start = File(parts[..2]);

        // A comment that says it is longer than it is, and so covers a table: programs differ in where they go on.
        byte[] tooLong = Segment(0xFE, Text(Secret));
        tooLong[3] += 20;
        // Exif data that ends, by its length, within its preview, behind the first segment of that.
        byte[] tooShort = Exif(1, Picture(Way.Grey));
        tooShort[3] = (byte)(Exif(1)[3] + 25);
        foreach (var (what, odd) in new[]
        {
            ("a length that is too great", tooLong), ("a length that is too small", tooShort), ("a length of 0", [0xFF, 0xFE, 0, 0]),
            ("the start of another image", [0xFF, 0xD8]), ("the end before the picture", [0xFF, 0xD9, 0, 2]), ("a marker of an extension", Segment(0xF7, 1, 2)),
        })
        {
            // What stands in front of it is left out, as ever.
            Same([.. start, .. odd, .. rest], InPdf([.. parts[0], .. comment, .. parts[1], .. odd, .. rest]), what);
        }

        // A marker that is not in use, behind a table.
        byte[] unknown = File([.. parts[..3], [0xFF, 0x30, 0, 4, 1, 2], .. parts[3..], comment]);
        Same(unknown, InPdf(unknown), "a marker that is not in use");

        // The same bytes within the coded data are none of these: the end is found, and what stands behind it left out.
        int scan = parts.FindIndex(part => part[1] == 0xDA);
        foreach (byte[] odd in new byte[][] { [0xFF, 0x30], [0xFF, 0xD8], [0xFF, 0xE1, 0xF0, 0x00], [0xFF, 0xFE, 0, 1], [0xFF, 0xDA, 0, 3], [0xFF, 0xF7], [0xFF, 0xFE, 0, 4, 1, 2, 0xFF, 0xD0] })
        {
            byte[] file = File([.. parts[..scan], [.. parts[scan], .. odd], .. parts[(scan + 1)..]]);
            Same(file, InPdf([.. file, .. comment]), "within the coded data: " + Convert.ToHexString(odd));
        }
        // A program that takes such a marker for a segment steps over what its length covers. So an end that is covered is not
        // taken for the end of the picture, and nothing that is covered is left out: it would go on at another byte.
        byte[] covers = [0xFF, 0xE1, 0, 36, .. new byte[4], 0xFF, 0xD9, .. comment, .. Enumerable.Repeat((byte)9, 20)];
        byte[] covered = File([.. parts[..scan], [.. parts[scan], .. covers], .. parts[(scan + 1)..]]);
        Same(covered, InPdf([.. covered, .. comment]), "an end within a segment that is none");

        // Bytes in which NuxPdf steps over the start of a segment that covers the size of the picture, and other programs may not.
        byte[] hides = File([parts[0], parts[1], [0xFF, 0, 0, 6, 0xFF, 0xE1, 0, (byte)(2 + parts[2].Length + parts[3].Length)], .. parts[2..], comment]);
        Same(hides, InPdf(hides), "the size of the picture within a segment that would be left out");

        // Behind the frame header, a comment whose length covers the scan of the picture and ends within its data.
        byte[] coversScan = File([.. parts[..scan], [0xFF, 0xFE, 0, (byte)(parts[scan].Length - 2)], .. parts[scan..], comment]);
        Same(coversScan, InPdf(coversScan), "the scan within a comment");

        // The same where the length ends among the bytes of 0 at the end of a table, which are not there to fill up.
        var one = Parts(Way.OneScan);
        byte[] coversTable = File([.. one[..5], [0xFF, 0xFE, 0, (byte)(2 + one[5].Length - 6)], .. one[5..], comment]);
        True(one[5].AsSpan(one[5].Length - 6).IndexOfAnyExcept((byte)0) < 0, "sanity: the table ends with bytes of 0");
        Same(coversTable, InPdf(coversTable), "a table within a comment, but for bytes of 0");
        // Within the coded data, bytes of 0 and then one that would be a marker behind one of 255.
        byte[] noMarker = File([.. parts[..scan], [.. parts[scan], 0xFF, 0xFE, 0, 4, 1, 2, 0, 0, 0xC4], .. parts[(scan + 1)..]]);
        Same(noMarker, InPdf([.. noMarker, .. comment]), "bytes of 0 with no marker behind them");

        // A file that is cut off, anywhere behind the header.
        int header = parts[..scan].Sum(part => part.Length);
        for (int length = header; length < clean.Length; length++) Same(clean[..length], InPdf(clean[..length]), $"cut off after {length} bytes");
    }

    [Theory]
    [InlineData(Way.OneScan)]
    [InlineData(Way.Progressive)]
    public static void APictureWithoutItsEndGetsOneWhereSomethingBehindItIsLeftOut(Way way)
    {
        // A decoder can lose the end of the coded data where no marker follows it. Here one did: the segment.
        byte[] clean = Picture(way), noEnd = clean[..^2], comment = Segment(0xFE, Text(Secret));
        Same(noEnd, InPdf(noEnd), "with nothing behind it");
        Same(clean, InPdf([.. noEnd, .. comment]), "with a comment behind it");
        Same(clean, InPdf([.. noEnd, .. comment, .. Exif(1), 0, 0]), "with two segments behind it, and bytes of 0");
        Same(clean, InRtf([.. noEnd, .. comment]), "in an RTF file");
        Same([.. noEnd, .. Jfif], InPdf([.. noEnd, .. Jfif]), "a segment that stays is a marker itself");
    }

    [Fact]
    public static void DamagedFilesKeepWhatTheyAreDescribedBy()
    {
        var random = new Random(165);
        int loaded = 0, shorter = 0;
        var hidden = Hidden().Select(h => h.Bytes).ToList();
        for (int i = 0; i < 6000; i++)
        {
            var parts = Parts((Way)random.Next(6));
            for (int n = random.Next(4); n > 0; n--) parts.Insert(random.Next(1, parts.Count + 1), hidden[random.Next(hidden.Count)]);
            byte[] file = File(parts);
            string what = "";
            for (int n = random.Next(1, 4); n > 0 && file.Length > 100; n--) file = Damaged(file, random, ref what);
            PdfImage image;
            try { image = PdfImage.FromBytes(file); }
            catch (PdfNotSupportedException) { continue; }
            loaded++;
            byte[] data = Stored(image).RawData.ToArray();
            True(data.Length <= file.Length && data[0] == 0xFF && data[1] == 0xD8, $"case {i}, {what}: {file.Length} bytes gave {data.Length}");
            if (data.Length < file.Length) shorter++;
            // The frame header that the size was read from is still there.
            ReadOnlySpan<byte> frame = [8, (byte)(image.StoredHeight >> 8), (byte)image.StoredHeight, (byte)(image.StoredWidth >> 8), (byte)image.StoredWidth];
            True(data.AsSpan().IndexOf(frame) >= 0, $"case {i}, {what}: the size of the picture is in its data");
            _ = InRtf(file);
        }
        True(loaded > 2500 && shorter > 1000, $"sanity: {loaded} loaded, {shorter} with something left out");
    }

    /// <summary>The file with one more fault, of the kinds that matter to where its parts start and end.</summary>
    private static byte[] Damaged(byte[] file, Random random, ref string what)
    {
        file = [.. file];
        var markers = Enumerable.Range(2, file.Length - 6).Where(i => file[i] == 0xFF && file[i + 1] >= 0xC0).ToList();
        int marker = markers.Count == 0 ? 2 : markers[random.Next(markers.Count)], any = random.Next(2, file.Length);
        int kind = random.Next(6);
        what += $"{kind} at {marker} or {any}; ";
        switch (kind)
        {
            case 0: file[any] ^= (byte)(1 << random.Next(8)); return file;
            case 1: return file[..any];
            case 2: BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(marker + 2), (ushort)(random.Next(3) == 0 ? random.Next(65536) : file[marker + 3] + random.Next(-20, 20))); return file;
            case 3: file[marker + 1] = (byte)random.Next(256); return file;
            case 4: return [.. file[..any], .. file[Math.Min(file.Length, any + random.Next(1, 100))..]];
            default: return [.. file[..any], 0xFF, (byte)random.Next(256), .. file[any..]];
        }
    }

    // ---- cost and threads -----------------------------------------------------------------------------------

    [Fact]
    public static void NoSecondArrayIsMadeAndOddFilesTakeTimeInProportion()
    {
        var parts = Parts(Way.OneScan);
        const int size = 16_000_000;
        byte[] Filled(byte[] pattern)
        {
            var data = new byte[size];
            for (int at = 0; at + pattern.Length <= size; at += pattern.Length) pattern.CopyTo(data, at);
            return data;
        }
        // Many segments that all end in one long run of bytes of 255, which must not be looked at anew for each.
        byte[] run = [.. Enumerable.Repeat(new byte[] { 0xFF, 0xE1, 0xFF, 0xFE }, 16_000).SelectMany(b => b), .. Enumerable.Repeat((byte)0xFF, size), 0];
        // Many segments that end in one long run, each a little before the last.
        const int falling = 13_000;
        byte[] down = [.. Enumerable.Range(0, falling).SelectMany(i => new byte[] { 0xFF, 0xE1, (byte)(5 * (falling - i) - 3 >> 8), (byte)(5 * (falling - i) - 3) }), .. Enumerable.Repeat((byte)0xFF, size), 1];
        // Segments that end in stretches of such bytes, with something else between the stretches, again and again: from the
        // last place to the first, and in no order.
        byte[] Stretches(int length, bool inOrder)
        {
            const int segments = 6_000, window = 60_000;
            var random = new Random(length);
            var one = new byte[window];
            for (int i = 4 * segments; i < window; i++) one[i] = (byte)(i % length == 0 ? 1 : i % 2 == 0 ? 0 : 0xFF);
            for (int i = 0; i < segments; i++)
            {
                int to = inOrder ? window - 1 - 6 * i : random.Next(4 * segments, window), says = Math.Max(2, to - 4 * i - 2);
                (one[4 * i], one[4 * i + 1], one[4 * i + 2], one[4 * i + 3]) = (0xFF, 0xE1, (byte)(says >> 8), (byte)says);
            }
            one[^1] = 1;
            return Filled(one);
        }
        foreach (var (what, coded, followed) in new[]
        {
            ("a photo", Filled([1, 0xFF, 0, 77, 200, 0xFF, 0, 5, 9, 254]), true),
            ("markers and nothing else", Filled([0xFF, 0xD0]), true),
            ("comments", Filled([0xFF, 0xFE, 0, 2]), true),
            // By their lengths these cover the end of the picture, so what is behind it stays.
            ("segments that are none", Filled([0xFF, 0xE1, 0xFF, 0xF0]), false),
            ("a long run", run, true),
            ("a long run that is met from its end to its start", down, true),
            ("one stretch in each part, from its end", Stretches(int.MaxValue, inOrder: true), true),
            ("one stretch in each part, in no order", Stretches(int.MaxValue, inOrder: false), true),
            ("stretches of 5,000 bytes, from the last", Stretches(5_000, inOrder: true), true),
            ("stretches of 900 bytes, in no order", Stretches(900, inOrder: false), true),
        })
        {
            byte[] file = [.. File([parts[0], Exif(6), .. parts[1..^1]]), .. coded, 0xFF, 0xD9, .. Text(Secret)];
            // The best of three, in time of the processor: other tests run at the same time.
            double seconds = double.MaxValue;
            long allocated = 0;
            PdfStream stored = null!;
            for (int i = 0; i < 3; i++)
            {
                var image = PdfImage.FromBytes(file);
                long before = GC.GetAllocatedBytesForCurrentThread();
                double started = ThreadCpu.Seconds();
                stored = Stored(image);
                seconds = Math.Min(seconds, ThreadCpu.Seconds() - started);
                allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            True(allocated < 300_000, $"{what}: {allocated:N0} bytes allocated");
            InTime(seconds < 0.5, $"{what}: {seconds:F2} seconds");
            Equal(!followed, Holds(stored.RawData.ToArray()), what + ": something hidden is left:");
        }
    }

    [Fact]
    public static void ThreadsThatDrawAnImageForTheFirstTimeAtOnceGetTheSameData()
    {
        var parts = Parts(Way.Progressive);
        byte[] clean = File(parts), file = File([.. parts.SelectMany(part => new[] { part, Segment(0xFE, Text(Secret)) })]);
        const int threads = 10;
        using var together = new Barrier(threads);
        for (int i = 0; i < 300; i++)
        {
            var image = PdfImage.FromBytes(file);
            var stored = new byte[threads][];
            var all = Enumerable.Range(0, threads).Select(n => new Thread(() =>
            {
                together.SignalAndWait();
                stored[n] = Stored(image).RawData.ToArray();
            })).ToList();
            all.ForEach(thread => thread.Start());
            all.ForEach(thread => thread.Join());
            foreach (byte[] data in stored) Same(clean, data, $"image {i}, drawn by several threads");
        }
    }

    // ---- PNG ------------------------------------------------------------------------------------------------

    private static byte[] Chunk(string kind, params byte[] content)
    {
        byte[] body = [.. Text(kind), .. content];
        uint crc = 0xFFFFFFFF;
        foreach (byte b in body)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
        }
        var chunk = new byte[body.Length + 8];
        BinaryPrimitives.WriteInt32BigEndian(chunk, content.Length);
        body.CopyTo(chunk, 4);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(body.Length + 4), ~crc);
        return chunk;
    }

    private static List<byte[]> Chunks(byte[] png)
    {
        var chunks = new List<byte[]> { png[..8] };
        for (int at = 8, next; at < png.Length; at = next)
        {
            next = at + 12 + BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            chunks.Add(png[at..next]);
        }
        return chunks;
    }

    [Theory]
    [InlineData("logo.png")]
    [InlineData("logo-gray.png")]
    [InlineData("logo-palette.png")]
    [InlineData("pal4-13x9.png")]
    [InlineData("rgb16-13x9.png")]
    [InlineData("i-rgba8-33x17.png")]
    public static void OfAPngOnlyThePictureGoesIntoADocument(string name)
    {
        byte[] file = System.IO.File.ReadAllBytes(Asset(name));
        Same(file, InRtf(file), "a file with nothing beside the picture");
        var chunks = Chunks(file);
        var hidden = new[]
        {
            Chunk("tEXt", Text("Author\0" + Secret)), Chunk("zTXt", Text("Comment\0\0" + Secret)), Chunk("iTXt", Text("XML:com.adobe.xmp\0\0\0\0\0" + Secret)),
            Chunk("tIME", 7, 230, 12, 24, 1, 2, 3), Chunk("eXIf", Text("MM\0*" + Secret)), Chunk("prVt", Text(Secret)), Chunk("fdAT", Text(Secret)),
            // Of the name of a chunk that stays, and not what such a chunk holds.
            Chunk("gAMA", Text(Secret)), Chunk("pHYs", Text(Secret)), Chunk("sRGB", Text(Secret)), Chunk("cHRM", Text(Secret)), Chunk("bKGD", Text(Secret)), Chunk("sBIT", Text(Secret)), Chunk("cICP", Text(Secret)),
        };
        var clean = Stored(PdfImage.FromBytes(file));
        foreach (byte[] one in hidden.Append(File(hidden)))
            for (int at = 2; at < chunks.Count; at++)
            {
                byte[] marked = [.. File([.. chunks[..at], one, .. chunks[at..]]), .. Text(Secret)];
                Same(file, InRtf(marked), $"{Encoding.ASCII.GetString(one, 4, 4)} before chunk {at}, in an RTF file");
                // Into a PDF go the samples, whatever stands beside them.
                var stored = Stored(PdfImage.FromBytes(marked));
                Same(clean.RawData.ToArray(), stored.RawData.ToArray(), "in a PDF");
                foreach (var stream in new[] { stored, stored.Dictionary.Get("SMask")?.Resolve() as PdfStream }.OfType<PdfStream>())
                    True(!Holds(stream.RawData.ToArray()) && !Holds(stream.Decode()), "the text is not in the PDF's picture");
            }
        var doc = new Document();
        doc.AddSection().AddImage(PdfImage.FromBytes([.. File([.. chunks[..2], .. hidden, .. chunks[2..]]), .. Text(Secret)]), width: 100);
        True(!Holds(TestOutput.Record(doc.Render().ToArray())), "the text is nowhere in the PDF");

        // What says how the picture looks stays, and an end that holds something is written without it.
        byte[][] look = [Chunk("gAMA", 0, 0, 0xB1, 0x8F), Chunk("cHRM", new byte[32]), Chunk("sRGB", 0), Chunk("cICP", 1, 13, 0, 1), Chunk("sBIT", 5, 6, 5), Chunk("bKGD", 0, 1), Chunk("iCCP", Text("profile\0\0x")), Chunk("pHYs", 0, 0, 11, 19, 0, 0, 11, 19, 1)];
        byte[] kept = File([.. chunks[..2], .. look, .. chunks[2..]]);
        Same(kept, InRtf(kept), "with the chunks that say how the picture looks");
        Same(file, InRtf(File([.. chunks[..^1], Chunk("IEND", Text(Secret))])), "an end that holds something");
        // A list of opacities that is longer than there can be colours.
        if (name == "logo-gray.png") Same(file, InRtf(File([.. chunks[..2], Chunk("tRNS", [.. new byte[300], .. Text(Secret)]), .. chunks[2..]])), "too many opacities");
        // Cut off behind the picture, and a chunk that says it is longer than the file.
        Same(File(chunks[..^1]), InRtf([.. File(chunks[..^1]), 0, 0, 1]), "cut off behind the picture");
        Same(File(chunks[..^1]), InRtf([.. File(chunks[..^1]), 0, 1, 0, 0, .. Text("tEXt" + Secret)]), "a text that is longer than the file");
    }

    /// <summary>
    /// Two markers in the coded data that are none say that they end in bytes that fill up, the first one further on than the second.
    /// Where such bytes end is remembered for each 256 bytes that were looked at from their start, and not for those that
    /// the first one ends in: the second would be told the place that is behind the next marker, and the end of the image in
    /// a comment would be taken for that of the picture.
    /// </summary>
    [Fact]
    public static void WhereBytesThatFillUpEndIsNotToldOfAPlaceThatWasNotLookedAt()
    {
        var file = new byte[1502];
        Array.Fill(file, (byte)0x11);
        void Put(int at, params byte[] bytes) => bytes.CopyTo(file, at);
        void Segment(int at, byte marker, int end) => Put(at, 0xFF, marker, (byte)((end - at - 2) >> 8), (byte)(end - at - 2));
        Put(0, 0xFF, 0xD8);
        Segment(2, 0xDA, 14);
        Segment(600, 0xFE, 1124);          // ends among zeros that no marker follows
        Segment(620, 0xFE, 1000);          // ends right before the comment, with 255 in between
        Segment(640, 0xFE, 1400);          // is stepped over with the one around it
        file.AsSpan(1000, 24).Fill(0xFF);
        Segment(1024, 0xFE, 1500);         // the comment
        file.AsSpan(1124, 227).Clear();
        Put(1400, 0xFF, 0xD9);             // in the comment
        Put(1500, 0xFF, 0xD9);
        Equal(1502, NuxPdf.Imaging.JpegParts.OnlyThePicture(file, [], -1).Data.Length, "bytes of the picture:");
    }
}

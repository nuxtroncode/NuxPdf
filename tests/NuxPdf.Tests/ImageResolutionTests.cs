using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;
using static TestSupport;

/// <summary>The size an image has when no width is given: that of the resolution its file states.</summary>
public static class ImageResolutionTests
{
    // ---- files that state a resolution ----------------------------------------------------------------------

    /// <summary>logo.png, 240 by 120 pixels, with a chunk behind its header.</summary>
    private static byte[] Png(uint x, uint y, byte unit, string kind = "pHYs", bool behindThePicture = false)
    {
        var chunk = new byte[21];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, 9);
        Encoding.ASCII.GetBytes(kind).CopyTo(chunk, 4);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8), x);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(12), y);
        chunk[16] = unit;
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(17), Crc(chunk.AsSpan(4, 13)));
        var png = File.ReadAllBytes(Asset("logo.png"));
        int at = behindThePicture ? png.Length - 12 : 33;
        return [.. png[..at], .. chunk, .. png[at..]];
    }

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }

    private static byte[] Segment(byte marker, byte[] content) => [0xFF, marker, (byte)((content.Length + 2) >> 8), (byte)(content.Length + 2), .. content];

    private static byte[] Jfif(ushort x, ushort y, byte unit) =>
        Segment(0xE0, [.. "JFIF\0"u8, 1, 2, unit, (byte)(x >> 8), (byte)x, (byte)(y >> 8), (byte)y, 0, 0]);

    private static byte[] Exif(uint x, uint y, uint divisor, ushort? unit, bool little = false, int orientation = 1)
    {
        var tiff = new List<byte>();
        void U16(int v) => tiff.AddRange(little ? [(byte)v, (byte)(v >> 8)] : new[] { (byte)(v >> 8), (byte)v });
        void U32(uint v) { if (little) { U16((int)(v & 0xFFFF)); U16((int)(v >> 16)); } else { U16((int)(v >> 16)); U16((int)(v & 0xFFFF)); } }
        void Short(int tag, int value) { U16(tag); U16(3); U32(1); U16(value); U16(0); }
        int entries = unit is null ? 3 : 4;
        uint values = (uint)(8 + 2 + entries * 12 + 4);
        tiff.AddRange(little ? "II"u8 : "MM"u8);
        U16(42); U32(8); U16(entries);
        Short(0x0112, orientation);
        U16(0x011A); U16(5); U32(1); U32(values);
        U16(0x011B); U16(5); U32(1); U32(values + 8);
        if (unit is { } given) Short(0x0128, given);
        U32(0);
        U32(x); U32(divisor); U32(y); U32(divisor);
        return Segment(0xE1, [.. "Exif\0\0"u8, .. tiff]);
    }

    /// <summary>photo.jpg without its own application segments, and with others in their place.</summary>
    private static byte[] Jpeg(params byte[][] segments)
    {
        var jpeg = File.ReadAllBytes(Asset("photo.jpg"));
        int at = 2;
        while (jpeg[at + 1] is >= 0xE0 and <= 0xEF) at += 2 + (jpeg[at + 2] << 8 | jpeg[at + 3]);
        return [0xFF, 0xD8, .. segments.SelectMany(segment => segment), .. jpeg[at..]];
    }

    private static (double Width, double Height) Drawn(byte[] file, double? width = null, double margin = 0)
    {
        var doc = new Document { PageSetup = { Size = new PageSize(5000, 5000), Margins = new Margins(margin) } };
        doc.AddSection().AddImage(PdfImage.FromBytes(file), width);
        // The first such line turns the page upright; the next places the image.
        var drawn = Regex.Matches(ContentOf(RoundTrip(doc.Render()).Pages[0]), @"([\d.]+) 0 0 -([\d.]+) [\d.]+ [\d.]+ cm")[1];
        return (double.Parse(drawn.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(drawn.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>The pixels to the inch at which a file is shown, across and down.</summary>
    private static void ShownAt(double x, double y, byte[] file, string what)
    {
        var image = PdfImage.FromBytes(file);
        var (width, height) = Drawn(file);
        Near(image.PixelWidth / x * 72, width, what + ": width");
        Near(image.PixelHeight / y * 72, height, what + ": height");
    }

    // ---- PNG ------------------------------------------------------------------------------------------------

    [Fact]
    public static void APngIsShownAtTheResolutionOfItsPhysChunk()
    {
        ShownAt(300, 300, Png(11811, 11811, 1), "300 to the inch");
        ShownAt(72, 72, Png(2835, 2835, 1), "72 to the inch");
        ShownAt(204, 98, Png(8031, 3858, 1), "a fax");
        ShownAt(5000 * 0.0254, 5000 * 0.0254, Png(5000, 5000, 1), "127 to the inch");
        ShownAt(4003 * 0.0254, 4003 * 0.0254, Png(4003, 4003, 1), "a number that is no whole one to the inch");
    }

    [Fact]
    public static void AFileThatStates96ToTheInchIsShownExactlyAsOneThatStatesNothing()
    {
        // 96 to the inch is 3779.53 to the metre, and the file can only say 3780.
        Assert.Equal(240 * 0.75, PdfImage.FromBytes(Png(3780, 3780, 1)).NaturalWidth);
        Assert.Equal(240 * 0.75, PdfImage.FromFile(Asset("logo.png")).NaturalWidth);
    }

    [Fact]
    public static void APngWithoutAResolutionThatCanBeMeantIsShownAt96ToTheInch()
    {
        ShownAt(96, 96, File.ReadAllBytes(Asset("logo.png")), "no chunk");
        ShownAt(96, 96, Png(11811, 11811, 0), "the shape of a pixel only");
        ShownAt(96, 96, Png(2, 1, 0), "the shape of a pixel only, twice as wide");
        ShownAt(96, 96, Png(0, 0, 1), "nothing to the metre");
        ShownAt(96, 96, Png(1, 1, 1), "one pixel to the metre");
        ShownAt(96, 96, Png(uint.MaxValue, uint.MaxValue, 1), "more than any picture has");
        ShownAt(96, 96, Png(11811, 1000, 1), "pixels twelve times as high as wide");
        ShownAt(96, 96, Png(11811, 11811, 1, "pHYx"), "a chunk of another kind");
        ShownAt(96, 96, Png(11811, 11811, 1, behindThePicture: true), "a chunk behind the picture, where it does not belong");
    }

    // ---- JPEG -----------------------------------------------------------------------------------------------

    [Fact]
    public static void AJpegIsShownAtTheResolutionOfItsJfifOrExifData()
    {
        ShownAt(300, 300, Jpeg(Jfif(300, 300, 1)), "JFIF, to the inch");
        ShownAt(72, 72, Jpeg(Jfif(72, 72, 1)), "JFIF, 72 to the inch");
        ShownAt(254, 254, Jpeg(Jfif(100, 100, 2)), "JFIF, to the centimetre");
        ShownAt(200, 100, Jpeg(Jfif(200, 100, 1)), "JFIF, another resolution down");
        foreach (bool little in new[] { false, true })
        {
            ShownAt(240, 240, Jpeg(Exif(240, 240, 1, 2, little)), "Exif, to the inch");
            ShownAt(150, 150, Jpeg(Exif(1500, 1500, 10, null, little)), "Exif without a unit, which is the inch");
            ShownAt(254, 254, Jpeg(Exif(100, 100, 1, 3, little)), "Exif, to the centimetre");
        }
        ShownAt(300, 300, Jpeg(Jfif(300, 300, 1), Exif(150, 150, 1, 2)), "both: JFIF comes first");
        ShownAt(150, 150, Jpeg(Jfif(1, 1, 0), Exif(150, 150, 1, 2)), "JFIF gives no resolution, Exif does");
    }

    [Fact]
    public static void AJpegWithoutAResolutionThatCanBeMeantIsShownAt96ToTheInch()
    {
        ShownAt(96, 96, File.ReadAllBytes(Asset("photo.jpg")), "photo.jpg");
        ShownAt(96, 96, Jpeg(), "neither JFIF nor Exif");
        ShownAt(96, 96, Jpeg(Jfif(300, 300, 0)), "JFIF, the shape of a pixel only");
        ShownAt(96, 96, Jpeg(Jfif(1, 1, 1)), "JFIF, one to the inch");
        ShownAt(96, 96, Jpeg(Exif(72, 72, 1, 2)), "Exif with 72, which stands for not known");
        ShownAt(96, 96, Jpeg(Exif(300, 300, 0, 2)), "Exif, divided by nothing");
        ShownAt(96, 96, Jpeg(Exif(300, 300, 1, 7)), "Exif in a unit there is not");
        ShownAt(96, 96, Jpeg(Segment(0xE0, [.. "JFIF\0"u8, 1])), "JFIF data that is cut off");
    }

    [Fact]
    public static void AResolutionIsUsedUpToItsLimitsAndNotBeyondThem()
    {
        ShownAt(10, 10, Jpeg(Jfif(10, 10, 1)), "the least");
        ShownAt(96, 96, Jpeg(Jfif(9, 9, 1)), "less than the least");
        ShownAt(96, 96, Jpeg(Jfif(9, 10, 1)), "less than the least, across only");
        ShownAt(96, 96, Jpeg(Jfif(10, 9, 1)), "less than the least, down only");
        ShownAt(10_000, 10_000, Jpeg(Jfif(10_000, 10_000, 1)), "the most");
        ShownAt(96, 96, Jpeg(Jfif(10_001, 10_001, 1)), "more than the most");
        ShownAt(96, 96, Jpeg(Jfif(10_001, 10_000, 1)), "more than the most, across only");
        ShownAt(96, 96, Jpeg(Jfif(10_000, 10_001, 1)), "more than the most, down only");
        ShownAt(400, 100, Jpeg(Jfif(400, 100, 1)), "four times as many across");
        ShownAt(96, 96, Jpeg(Jfif(401, 100, 1)), "more than four times as many across");
        ShownAt(100, 400, Jpeg(Jfif(100, 400, 1)), "four times as many down");
        ShownAt(96, 96, Jpeg(Jfif(100, 401, 1)), "more than four times as many down");
    }

    [Fact]
    public static void OnlyExifWith72ToTheInchBothWaysStandsForNotKnown()
    {
        ShownAt(72, 144, Jpeg(Exif(72, 144, 1, 2)), "72 across only");
        ShownAt(144, 72, Jpeg(Exif(144, 72, 1, 2)), "72 down only");
        ShownAt(72 * 2.54, 72 * 2.54, Jpeg(Exif(72, 72, 1, 3)), "72 to the centimetre");
    }

    [Fact]
    public static void OfTwoJfifSegmentsTheFirstCounts()
    {
        ShownAt(300, 300, Jpeg(Jfif(300, 300, 1), Jfif(150, 150, 1)), "two that state a resolution");
    }

    [Fact]
    public static void ExifDataThatIsCutOffAnywhereIsNoReasonToRefuseTheFile()
    {
        var whole = Exif(300, 300, 1, 2)[4..];
        for (int length = 0; length < whole.Length; length++)
            ShownAt(96, 96, Jpeg(Segment(0xE1, whole[..length])), $"the first {length} bytes");
    }

    [Fact]
    public static void APictureHeldSidewaysIsTurnedWithItsResolution()
    {
        // 200 across and 100 down as it is stored; seen upright, the other way round.
        ShownAt(100, 200, Jpeg(Exif(200, 100, 1, 2, orientation: 6)), "a picture on its side");
        ShownAt(200, 100, Jpeg(Exif(200, 100, 1, 2, orientation: 3)), "a picture upside down");
    }

    // ---- where the resolution counts -------------------------------------------------------------------------

    [Fact]
    public static void AWidthThatIsGivenAndTheRoomThereIsComeBeforeTheResolution()
    {
        Assert.Equal((100.0, 50.0), Drawn(Png(11811, 11811, 1), width: 100));
        // Ten pixels to the inch would be 1728 points.
        Assert.Equal((1000.0, 500.0), Drawn(Png(394, 394, 1), margin: 2000));
        // Pixels that are half as wide as high: the picture is as high as it is wide.
        var (width, height) = Drawn(Png(11811, 5906, 1), width: 100);
        Near(100, width); Near(100, height, "height");
        Near(100, new PdfDocument().AddPage().Graphics.DrawImage(PdfImage.FromBytes(Png(11811, 5906, 1)), 0, 0, 100), "the height DrawImage returns");
        Equal(50, new PdfDocument().AddPage().Graphics.DrawImage(PdfImage.FromBytes(Png(11811, 11811, 1)), 0, 0, 100), "the same for a square pixel");
    }

    // ---- and the height of the page --------------------------------------------------------------------------

    // The picture is 240 by 120 pixels. The page has room for 60 points in height, and in a cell with a padding of
    // 10 for 50.
    [Theory]
    // 72 to the inch: 240 by 120 points, which is too tall.
    [InlineData(2835, 2835, false, 120, 60)]
    [InlineData(2835, 2835, true, 100, 50)]
    // 300 to the inch: 57.6 by 28.8 points, which fits. At 96 to the inch it would not.
    [InlineData(11811, 11811, false, 57.6, 28.8)]
    [InlineData(11811, 11811, true, 57.6, 28.8)]
    // 300 across and 100 down: 57.6 by 86.4 points. By its pixels alone it would be 28.8 high and fit.
    [InlineData(11811, 3937, false, 40, 60)]
    [InlineData(11811, 3937, true, 33.333, 50)]
    // 100 across and 300 down: 172.8 by 28.8 points. By its pixels alone it would be 86.4 high and too tall.
    [InlineData(3937, 11811, false, 172.8, 28.8)]
    [InlineData(3937, 11811, true, 172.8, 28.8)]
    // The same with a width of 150 points: 75 high by its pixels, 225 and 25 as the picture is meant.
    [InlineData(11811, 3937, false, 40, 60, 150.0)]
    [InlineData(11811, 3937, true, 33.333, 50, 150.0)]
    [InlineData(3937, 11811, false, 150, 25, 150.0)]
    [InlineData(3937, 11811, true, 150, 25, 150.0)]
    public static void AnImageTooTallForThePageIsMadeSmallerInTheShapeTheFileAsksFor(int x, int y, bool inCell, double width, double height, double? given = null)
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.PageSetup.Size = new PageSize(400, 100);
        section.PageSetup.Margins = new Margins(20);
        BlockContainer place = section;
        if (inCell)
        {
            var table = section.AddTable();
            table.CellPadding = 10;
            table.AddColumn();
            place = table.AddRow()[0];
        }
        place.AddImage(PdfImage.FromBytes(Png((uint)x, (uint)y, 1)), given).Alignment = TextAlignment.Right;

        var pdf = RoundTrip(doc.Render());
        var drawn = Assert.Single(pdf.Pages.SelectMany(p => Regex.Matches(ContentOf(p), @"([-\d.]+) 0 0 -([\d.]+) ([-\d.]+) ([-\d.]+) cm /\S+ Do")));
        double Number(int group) => double.Parse(drawn.Groups[group].Value, CultureInfo.InvariantCulture);
        double padding = inCell ? 10 : 0;
        Near(width, Number(1), "width");
        Near(height, Number(2), "height");
        Near(380 - padding - width, Number(3), "left edge");
        Near(20 + padding + height, Number(4), "bottom edge");
    }

    [Theory]
    [InlineData(false, 60)]
    [InlineData(true, 50)]
    public static void APhotoHeldSidewaysThatIsTooTallIsMadeSmallerInItsTurnedShape(bool inCell, double height)
    {
        // 200 by 100 pixels at 200 and 100 to the inch, turned upright: 100 by 200 pixels at 100 and 200, an inch each way.
        var doc = new Document();
        var section = doc.AddSection();
        section.PageSetup.Size = new PageSize(400, 100);
        section.PageSetup.Margins = new Margins(20);
        BlockContainer place = section;
        if (inCell)
        {
            var table = section.AddTable();
            table.CellPadding = 10;
            table.AddColumn();
            place = table.AddRow()[0];
        }
        place.AddImage(PdfImage.FromBytes(Jpeg(Jfif(200, 100, 1), Exif(0, 1, 1, null, orientation: 6))), 300);

        // On the image's page the first such line turns the page upright; the next places the image, which a third then turns.
        var page = Assert.Single(RoundTrip(doc.Render()).Pages.Select(ContentOf), content => content.Contains(" Do"));
        var placed = Regex.Matches(page, @"([\d.]+) 0 0 -([\d.]+) [\d.]+ [\d.]+ cm")[1];
        Near(height, double.Parse(placed.Groups[1].Value, CultureInfo.InvariantCulture), "width");
        Near(height, double.Parse(placed.Groups[2].Value, CultureInfo.InvariantCulture), "height");
    }

    [Fact]
    public static void RtfGivesTheImageTheSameSize()
    {
        var doc = new Document();
        doc.AddSection().AddImage(PdfImage.FromBytes(Png(11811, 5906, 1)));
        // 240 by 120 pixels at 300 and 150 to the inch: 57.6 points each way, in twentieths of a point.
        Assert.Contains(@"\picwgoal1152\pichgoal1152", doc.ToRtf());
    }
}

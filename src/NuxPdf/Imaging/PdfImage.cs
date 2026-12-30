using System.Buffers.Binary;
using NuxPdf.Imaging;
using NuxPdf.Imaging.Vector;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>A JPEG, PNG or SVG image that can be drawn on pages. Reuse one instance to embed the data only once.</summary>
/// <remarks>
/// <para>
/// An SVG image goes wherever a JPEG or PNG image goes. It is drawn as shapes, so it is sharp at every size, and its text can be searched. Its size, where none is given, is that
/// of its file, 96 pixels to the inch. What NuxPdf cannot draw, such as a shadow or a pattern, is left out and named in a warning
/// (<see cref="PdfWarningKind.ImageIncomplete"/>, <see cref="Layout.LayoutWarningKind.ImageIncomplete"/>). Nothing outside the file is opened. An RTF file has the alternative text in its place.
/// </para>
/// <para>
/// An image does not change after it is made, so any number of documents and threads can draw one image at the
/// same time. Each document gets PDF objects of its own for it; only the pixel data, which is never written, is
/// shared.
/// </para>
/// <para>
/// Only the picture goes into a PDF or an RTF file. What else its file holds is left out: the place and the time
/// a photo was taken and the camera (Exif), descriptions, names and copyright notes (XMP, IPTC, comments),
/// previews, and data after the end of the picture. The visible picture is unchanged, and a photo is still turned
/// upright. The bytes of a colour profile stay, but a PDF does not use them: colours are taken as sRGB. In a damaged JPEG file, the part with the damage and what stands behind it can
/// stay too.
/// </para>
/// <para>
/// A file is checked as it is loaded, and one that is damaged, or larger than the limits allow, is refused then
/// with <see cref="PdfNotSupportedException"/>; the message says what was found. An image that loads can be drawn
/// and saved without the file being the reason for an exception later. The limits are those of
/// <see cref="PdfImageOptions"/>: the ones that apply by default, or the ones that are given with the file.
/// </para>
/// </remarks>
public sealed class PdfImage
{
    /// <summary>Width in pixels as the image is meant to be seen (after applying a photo's orientation flag). For an SVG image the width its file asks for, 96 pixels to the inch, rounded up.</summary>
    public int PixelWidth => Vector?.PixelWidth ?? (Orientation >= 5 ? StoredHeight : StoredWidth);
    /// <summary>
    /// Height in pixels as the image is meant to be seen (after applying a photo's orientation flag). For an SVG image as <see cref="PixelWidth"/> has it.
    /// </summary>
    public int PixelHeight => Vector?.PixelHeight ?? (Orientation >= 5 ? StoredWidth : StoredHeight);

    /// <summary>The shapes of an SVG picture, or null for a picture of dots, which the members below are about.</summary>
    internal SvgPicture? Vector { get; private init; }

    /// <summary>Stored pixel dimensions, before orientation.</summary>
    internal int StoredWidth { get; private set; }
    internal int StoredHeight { get; private set; }
    /// <summary>EXIF orientation, 1 to 8; 1 means the pixels are stored upright.</summary>
    internal int Orientation { get; private set; } = 1;
    /// <summary>The pixels to the inch the file states for the picture as it is stored, across and down; null where it states none.</summary>
    private (double X, double Y)? _resolution;
    /// <summary>The same for the picture as it is meant to be seen.</summary>
    private (double X, double Y)? Resolution => Orientation >= 5 && _resolution is { } stored ? (stored.Y, stored.X) : _resolution;

    /// <summary>The width in points at which the image has the resolution its file states, or 96 pixels to the inch where it states none.</summary>
    internal double NaturalWidth => Vector?.Width ?? PixelWidth * (72 / (Resolution?.X ?? 96));

    /// <summary>The height that goes with a width: that of the pixels, or, where the file states another resolution down than across, that of the picture.</summary>
    internal double HeightAt(double width)
    {
        if (Vector is { } shapes) return width * shapes.Height / shapes.Width;
        double height = width * PixelHeight / PixelWidth;
        return Resolution is { } r && r.X != r.Y ? height * (r.X / r.Y) : height;
    }

    /// <summary>The width that goes with a height, as <see cref="HeightAt"/> gives the height that goes with a width.</summary>
    internal double WidthAt(double height)
    {
        if (Vector is { } shapes) return height * shapes.Width / shapes.Height;
        double width = height * PixelWidth / PixelHeight;
        return Resolution is { } r && r.X != r.Y ? width * (r.Y / r.X) : width;
    }

    /// <summary>
    /// The transformation, in the unit square the image is painted into, that turns the stored pixels upright.
    /// </summary>
    internal double[]? OrientationMatrix => Orientation switch
    {
        2 => new double[] { -1, 0, 0, 1, 1, 0 },   // mirrored left to right
        3 => new double[] { -1, 0, 0, -1, 1, 1 },  // upside down
        4 => new double[] { 1, 0, 0, -1, 0, 1 },   // mirrored top to bottom
        5 => new double[] { 0, -1, -1, 0, 1, 1 },  // transposed
        6 => new double[] { 0, -1, 1, 0, 0, 1 },   // needs a quarter turn clockwise
        7 => new double[] { 0, 1, 1, 0, 0, 0 },    // transverse
        8 => new double[] { 0, 1, -1, 0, 1, 0 },   // needs a quarter turn counter-clockwise
        _ => null,
    };

    // What the image's PDF object says about the data. Kept as plain values, not as PDF objects: every document
    // that draws the image gets a dictionary of its own, so none of them can reach into another's.
    private string _colorSpace = "DeviceRGB", _filter = "FlateDecode";
    private bool _invertedCmyk;
    // The bits of a sample, and whether every row of the data has a PNG filter byte in front (a PNG file's own data).
    private int _bits = 8;
    private bool _pngRows;
    // The colours the samples name, three bytes each, for a PNG image that is held with its palette; null otherwise.
    private byte[]? _palette;
    // The data below, of a PNG image, is written while the image is loaded and only read after that. It may be the
    // first part of an array that is longer (see CompressedBytes).
    private ReadOnlyMemory<byte> _data;
    private ReadOnlyMemory<byte>? _alpha;
    /// <summary>The bytes of a PNG file as they were loaded. A JPEG image has none: its data is its file.</summary>
    private byte[] _png = [];
    /// <summary>
    /// The data of a JPEG image: its file without what is not the picture, and where in it the segment was left out
    /// that said how to turn the picture, or -1. Made when the image is first drawn or exported, once for all threads:
    /// the end of the picture is found by looking at every byte, which loading does not have to wait for.
    /// </summary>
    private Lazy<(ReadOnlyMemory<byte> Data, int TurnedAt)>? _jpeg;
    internal bool IsJpeg { get; private init; }

    private PdfImage() { }

    /// <summary>Loads a JPEG, PNG or SVG file, with the limits that apply by default (<see cref="PdfImageOptions.Default"/>).</summary>
    /// <param name="path">The file.</param>
    /// <exception cref="PdfNotSupportedException">The file is not a JPEG, PNG or SVG image, is damaged, or is larger than the limits allow. The message says which.</exception>
    /// <remarks>The picture is unchanged in the document. Hidden data in the file, such as the place where a photo was taken or a copyright note, is left out: see <see cref="PdfImage"/>.</remarks>
    public static PdfImage FromFile(string path) => FromFile(path, PdfImageOptions.Default);

    /// <summary>Loads a JPEG, PNG or SVG file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">How large the image may be, and the fonts for the text of an SVG image.</param>
    /// <exception cref="PdfNotSupportedException">The file is not a JPEG, PNG or SVG image, is damaged, or is larger than <paramref name="options"/> allow. The message says which.</exception>
    /// <remarks>The picture is unchanged in the document. Hidden data in the file, such as the place where a photo was taken or a copyright note, is left out: see <see cref="PdfImage"/>.</remarks>
    public static PdfImage FromFile(string path, PdfImageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Load(File.ReadAllBytes(path), options);
    }

    /// <summary>
    /// Loads a JPEG, PNG or SVG image from a stream, with the limits that apply by default (<see cref="PdfImageOptions.Default"/>).
    /// The stream is read to its end, or until its first bytes show that it is no such image or is larger than the limits allow.
    /// </summary>
    /// <param name="stream">The content of the image file.</param>
    /// <exception cref="PdfNotSupportedException">The content is not a JPEG, PNG or SVG image, is damaged, or is larger than the limits allow. The message says which.</exception>
    /// <remarks>The picture is unchanged in the document. Hidden data in the file, such as the place where a photo was taken or a copyright note, is left out: see <see cref="PdfImage"/>.</remarks>
    public static PdfImage FromStream(Stream stream) => FromStream(stream, PdfImageOptions.Default);

    /// <summary>
    /// Loads a JPEG, PNG or SVG image from a stream. The stream is read to its end, or until its first bytes show that it is no
    /// such image or is larger than the limits allow.
    /// </summary>
    /// <param name="stream">The content of the image file.</param>
    /// <param name="options">How large the image may be, and the fonts for the text of an SVG image.</param>
    /// <exception cref="PdfNotSupportedException">The content is not a JPEG, PNG or SVG image, is damaged, or is larger than <paramref name="options"/> allow. The message says which.</exception>
    /// <remarks>The picture is unchanged in the document. Hidden data in the file, such as the place where a photo was taken or a copyright note, is left out: see <see cref="PdfImage"/>.</remarks>
    public static PdfImage FromStream(Stream stream, PdfImageOptions options)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(options);
        return FromStream(stream, options, Array.MaxLength);
    }

    /// <summary>Loads an image from a stream of no more than <paramref name="most"/> bytes. Only a test gives another number than an array can hold.</summary>
    internal static PdfImage FromStream(Stream stream, PdfImageOptions options, int most)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        long next = 0;
        bool looksRight = false;
        for (int read; (read = stream.Read(buffer)) > 0;)
        {
            // A stream need not have an end.
            if (read > most - ms.Length) throw new PdfNotSupportedException("The image is larger than 2 GB, which is more than NuxPdf can hold.");
            ms.Write(buffer, 0, read);
            // What its first bytes are enough to refuse is not read further. Loading them says why, as for the whole file.
            if (!looksRight && IsRefusedByItsStart(ms.GetBuffer().AsSpan(0, (int)ms.Length), options, ref next, out looksRight)) break;
        }
        if (ms.Length == 0 && stream.CanSeek && stream.Position > 0)
            throw new PdfNotSupportedException($"{NothingToLoad} The stream holds nothing from where it stands, so set {nameof(Stream.Position)} to 0 before the call.");
        return Load(ms.ToArray(), options);
    }

    /// <summary>Whether the start of a file is enough to refuse it: it is no image, or its header says that it is larger than the limits allow.</summary>
    /// <param name="start">The first bytes of the file: all that were read so far.</param>
    /// <param name="limits">How large the image may be.</param>
    /// <param name="next">Where the next segment of a JPEG file or the next chunk of a PNG file starts, which is kept from call to call: 0 at first.</param>
    /// <param name="passed">Whether the header was found and is within the limits, so that more bytes change nothing.</param>
    private static bool IsRefusedByItsStart(ReadOnlySpan<byte> start, PdfImageOptions limits, ref long next, out bool passed)
    {
        passed = false;
        // The fewest bytes with which the message says what else the file is.
        if (start.Length < 12) return false;
        if (start.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']))
        {
            if (start.Length < PngReader.HeaderEnd) return false;
            if (next == 0) passed = !PngReader.IsBeyond(start, limits);
            return !passed && PngReader.HasAllBeforeData(start, ref next, out passed);
        }
        if (start[0] != 0xFF || start[1] != 0xD8)
            // What begins as XML says only a little later whether it is an SVG picture. A picture that is longer than one may be is refused for that.
        {
            if (start.Length > SvgFile.MostBytes || !limits.AllowSvg) return true;
            // Looked at anew when there is twice as much, as a comment in front of it can be long and a stream can give few bytes at a time.
            if (start.Length < next) return false;
            bool isSvg = SvgFile.IsSvg(start);
            next = isSvg ? long.MaxValue : 2L * start.Length;
            return !isSvg && !SvgFile.MayBeSvg(start);
        }
        // The segments up to the one that has the size, as LoadJpeg steps over them.
        next = Math.Max(next, 2);
        while (next + 9 < start.Length)
        {
            var at = start[(int)next..];
            int marker = at[1];
            if (at[0] != 0xFF || marker == 0xFF) { next++; continue; }
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) { next += 2; continue; }
            int length = BinaryPrimitives.ReadUInt16BigEndian(at[2..]);
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                if (at.Length < 2 + length) return false;
                passed = (long)BinaryPrimitives.ReadUInt16BigEndian(at[5..]) * BinaryPrimitives.ReadUInt16BigEndian(at[7..]) <= limits.MaxPixels;
                return !passed;
            }
            next += 2 + length;
        }
        return false;
    }

    /// <summary>
    /// Loads an image from the bytes of its file, with the limits that apply by default
    /// (<see cref="PdfImageOptions.Default"/>). The bytes are copied, so changing the array afterwards does not
    /// change the image.
    /// </summary>
    /// <param name="data">The content of a JPEG, PNG or SVG file.</param>
    /// <exception cref="PdfNotSupportedException">The bytes are not a JPEG, PNG or SVG image, the image is damaged, or it is larger than the limits allow. The message says which.</exception>
    /// <remarks>The picture is unchanged in the document. Hidden data in the file, such as the place where a photo was taken or a copyright note, is left out: see <see cref="PdfImage"/>.</remarks>
    public static PdfImage FromBytes(byte[] data) => FromBytes(data, PdfImageOptions.Default);

    /// <summary>
    /// Loads an image from the bytes of its file. The bytes are copied, so changing the array afterwards does
    /// not change the image.
    /// </summary>
    /// <param name="data">The content of a JPEG, PNG or SVG file.</param>
    /// <param name="options">How large the image may be, and the fonts for the text of an SVG image.</param>
    /// <exception cref="PdfNotSupportedException">The bytes are not a JPEG, PNG or SVG image, the image is damaged, or it is larger than <paramref name="options"/> allow. The message says which.</exception>
    /// <remarks>The picture is unchanged in the document. Hidden data in the file, such as the place where a photo was taken or a copyright note, is left out: see <see cref="PdfImage"/>.</remarks>
    public static PdfImage FromBytes(byte[] data, PdfImageOptions options)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(options);
        return Load((byte[])data.Clone(), options);
    }

    private const string NothingToLoad = "There is no image to load: the data is empty.";

    /// <summary>Says what was given instead of an image, as far as its first bytes tell.</summary>
    private static PdfNotSupportedException NotAnImage(byte[] data, bool allowsSvg)
    {
        if (data.Length == 0) return new PdfNotSupportedException(NothingToLoad);
        var start = data.AsSpan();
        // Data that is the beginning of a signature, and no more, is an image that was cut off.
        ReadOnlySpan<byte> png = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10], jpeg = [0xFF, 0xD8, 0xFF];
        if (png.StartsWith(start) || jpeg.StartsWith(start))
            return new PdfNotSupportedException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"This is not a whole JPEG or PNG image: the data ends after its first {(data.Length == 1 ? "byte" : $"{data.Length} bytes")}."));
        string? kind =
            start.StartsWith("GIF8"u8) ? "a GIF image"
            : start.StartsWith("BM"u8) ? "a BMP image"
            : start.StartsWith("II*\0"u8) || start.StartsWith("MM\0*"u8) ? "a TIFF image"
            : data.Length >= 12 && start.StartsWith("RIFF"u8) && start[8..].StartsWith("WEBP"u8) ? "a WebP image"
            : start.StartsWith("%PDF-"u8) ? "a PDF file"
            : start.StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B]) ? "a file packed with gzip"
            : null;
        return new PdfNotSupportedException((allowsSvg ? "This is not a JPEG, PNG or SVG image, the only kinds NuxPdf loads" : "This is not a JPEG or PNG image, the only kinds that this program takes")
            + (kind is null ? ". If it is an image, convert it to PNG or JPEG." : $": it begins as {kind} does. {(start[0] == 0x1F && allowsSvg ? "A packed SVG picture (.svgz) has to be unpacked first" : "Convert it to PNG or JPEG")}."));
    }

    /// <summary>Makes an image from bytes that nothing else holds: the image keeps the array.</summary>
    /// <remarks>
    /// No exception is caught here and passed off as a damaged image. The readers check what they read against
    /// the length of the file and say what they found; an exception of another kind that got out of them would
    /// be a fault in this library, and should be seen as one.
    /// </remarks>
    private static PdfImage Load(byte[] data, PdfImageOptions limits)
    {
        if (SvgFile.IsSvg(data) && !limits.AllowSvg)
            throw new PdfNotSupportedException($"This is an SVG image, and this program takes only JPEG and PNG images. Convert it to PNG. To take SVG images too, the program sets {nameof(PdfImageOptions)}.{nameof(PdfImageOptions.AllowSvg)} to true.");
        if (SvgFile.IsSvg(data)) return new PdfImage { Vector = SvgReader.Read(data, limits) };
        var img = new PdfImage { IsJpeg = data.Length > 1 && data[0] == 0xFF };
        if (data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8) img.LoadJpeg(data, limits);
        else if (data.Length > 8 && data[0] == 0x89 && data[1] == 'P' && data[2] == 'N' && data[3] == 'G') img.LoadPng(data, limits);
        else throw NotAnImage(data, limits.AllowSvg);
        return img;
    }

    /// <summary>
    /// A JPEG file cannot hold more pixels than this for each of its bytes: the picture is stored in blocks of
    /// 64 pixels, and a block takes one bit at least. Twice that is allowed for.
    /// </summary>
    internal const int MostPixelsInAByteOfJpeg = 1024;

    /// <summary>
    /// Reads the header of a JPEG file. The picture itself is not decoded: its file goes into the PDF, without what
    /// is not the picture (<see cref="JpegParts"/>).
    /// </summary>
    private void LoadJpeg(byte[] d, PdfImageOptions limits)
    {
        int p = 2, components = 0;
        (double, double)? jfif = null, exif = null;
        bool adobe = false;
        int frameAt = 0, adobeAt = 0, turnedAt = -1;
        while (p + 9 < d.Length)
        {
            if (d[p] != 0xFF) { p++; continue; }
            int marker = d[p + 1];
            if (marker == 0xFF) { p++; continue; }
            if (marker is 0xD8 or 0x01 || (marker >= 0xD0 && marker <= 0xD7)) { p += 2; continue; }
            int len = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p + 2));
            if (marker == 0xE1 && Orientation == 1 && (Orientation = ReadExifOrientation(d, p + 4, len - 2)) != 1) turnedAt = p;
            if (marker is 0xE0 or 0xE1 && len >= 2 && p + 2 + len <= d.Length)
            {
                var content = d.AsSpan(p + 4, len - 2);
                if (marker == 0xE0) jfif ??= ImageResolution.InJfif(content);
                else exif ??= ImageResolution.InExif(content);
            }
            if (!adobe && IsAdobeSegment(d, p, marker, len)) (adobe, adobeAt) = (true, p);
            bool sof = marker >= 0xC0 && marker <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC);
            if (sof)
            {
                // The marker says how the picture is coded. A PDF takes the three ways that nearly every JPEG file
                // is made in; a file of another kind would go into the PDF and show as nothing in a reader.
                if (marker > 0xC2)
                    throw new PdfNotSupportedException(
                        $"The JPEG image is {(marker is 0xC3 or 0xC7 or 0xCB or 0xCF ? "a lossless one" : marker >= 0xC9 ? "coded arithmetically" : "a hierarchical one")} (its marker is {marker:X2}), which a PDF cannot hold. " +
                        "Baseline, extended and progressive JPEG images are supported.");
                // The segment holds the size of the picture and three bytes for each of its colour components.
                if (len < 8 + 3 * d[p + 9] || p + 2 + len > d.Length)
                    throw new PdfNotSupportedException($"Could not read the JPEG header: the part that gives the size of the picture says it is {len} bytes long, and is cut short or damaged.");
                // A PDF says how many bits a sample has, and the library says 8, which is what all but a few
                // JPEG files have. (An extended one may have 12.)
                if (d[p + 4] != 8)
                    throw new PdfNotSupportedException($"The JPEG image has {d[p + 4]} bits for each sample. JPEG images of 8 bits are supported.");
                StoredHeight = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p + 5));
                StoredWidth = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p + 7));
                components = d[p + 9];
                frameAt = p;
                // The segment may also stand between this one and the picture's data. Only a picture of four
                // components is told by it, so only there is it looked for: nothing else is read differently.
                // Bytes that fill up the space before a marker, and bytes that belong to nothing, are stepped
                // over as they are before the frame header.
                for (p += 2 + len; components == 4 && !adobe && p + 4 <= d.Length;)
                {
                    if (d[p] != 0xFF || d[p + 1] == 0xFF) { p++; continue; }
                    marker = d[p + 1];
                    // The picture's data starts, or the file ends.
                    if (marker is 0xDA or 0xD9) break;
                    if (marker is 0xD8 or 0x01 || (marker >= 0xD0 && marker <= 0xD7)) { p += 2; continue; }
                    len = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p + 2));
                    if (IsAdobeSegment(d, p, marker, len)) (adobe, adobeAt) = (true, p);
                    p += 2 + len;
                }
                break;
            }
            p += 2 + len;
        }
        if (components == 0 || StoredWidth == 0 || StoredHeight == 0) throw new PdfNotSupportedException("Could not read the JPEG header.");
        if (components is not (1 or 3 or 4))
            throw new PdfNotSupportedException($"The JPEG image has {components} colour components. JPEG images of 1 (grey), 3 (colour) or 4 (CMYK) are supported.");
        PngReader.CheckPixels(StoredWidth, StoredHeight, limits);
        if ((long)StoredWidth * StoredHeight > (long)MostPixelsInAByteOfJpeg * d.Length)
            throw new PdfNotSupportedException(
                $"The JPEG image claims to be {PngReader.Number(StoredWidth)} by {PngReader.Number(StoredHeight)} pixels, and the file is {PngReader.Number(d.Length)} bytes long. " +
                $"A JPEG file cannot hold more than {PngReader.Number(MostPixelsInAByteOfJpeg)} pixels for each of its bytes, so the file is cut short or its header is damaged.");
        _colorSpace = components switch { 1 => "DeviceGray", 4 => "DeviceCMYK", _ => "DeviceRGB" };
        // A PDF reads the four components as cyan, magenta, yellow and black, 0 for no ink (ISO 32000-1, 7.4.8
        // and 8.6.4.4), and so they are in a file that says no more. Adobe's programs store them the other way
        // round, 255 for no ink, and put their segment in the file; a PDF then has to say that the values are
        // turned round (/Decode). Whether the components are YCCK is in that segment as well, and the program that
        // shows the PDF reads it there: without the segment a PDF takes four components as they are.
        _invertedCmyk = components == 4 && adobe;
        _filter = "DCTDecode";
        _resolution = jfif ?? exif;
        int[] needed = _invertedCmyk ? [frameAt, adobeAt] : [frameAt];
        _jpeg = new(() => JpegParts.OnlyThePicture(d, needed, turnedAt));
    }

    /// <summary>
    /// Whether a segment of a JPEG file is the one Adobe's programs write (APP14, as their technical note 5116
    /// has it): the word "Adobe", a version, two words of flags and the colour transform, twelve bytes.
    /// </summary>
    /// <param name="d">The file.</param>
    /// <param name="at">Where the segment's marker starts.</param>
    /// <param name="marker">The second byte of the marker, which says what kind of segment it is.</param>
    /// <param name="length">The length the segment gives, which counts its own two bytes.</param>
    private static bool IsAdobeSegment(byte[] d, int at, int marker, int length) =>
        marker == 0xEE && length >= 14 && at + 2 + length <= d.Length && d.AsSpan(at + 4, 5).SequenceEqual("Adobe"u8);

    // Cameras and phones store photos sideways and record how to turn them; without this they come out rotated.
    private static int ReadExifOrientation(byte[] d, int start, int length)
    {
        if (length < 14 || start + length > d.Length) return 1;
        if (d[start] != 'E' || d[start + 1] != 'x' || d[start + 2] != 'i' || d[start + 3] != 'f') return 1;
        int tiff = start + 6, end = start + length;
        bool little = d[tiff] == 'I';
        ushort U16(int o) => little ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o)) : BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(o));
        uint U32(int o) => little ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o)) : BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(o));
        long ifd = tiff + U32(tiff + 4);
        if (ifd + 2 > end) return 1;
        int entries = U16((int)ifd);
        for (int i = 0; i < entries; i++)
        {
            long entry = ifd + 2 + i * 12L;
            if (entry + 12 > end) break;
            if (U16((int)entry) != 0x0112) continue;
            // Two bytes (type 3) as the specification has it. Some programs write four (type 4), which begin with the high ones where the file has those first.
            uint value = U16((int)entry + 2) == 4 ? U32((int)entry + 8) : U16((int)entry + 8);
            return value is >= 1 and <= 8 ? (int)value : 1;
        }
        return 1;
    }

    private void LoadPng(byte[] d, PdfImageOptions limits)
    {
        var picture = PngReader.Read(d, limits);
        StoredWidth = picture.Width;
        StoredHeight = picture.Height;
        _colorSpace = picture.Gray ? "DeviceGray" : "DeviceRGB";
        _filter = "FlateDecode";
        _png = d;
        _data = picture.Pixels;
        _alpha = picture.Alpha;
        (_bits, _pngRows, _palette) = (picture.Bits, picture.Own, picture.Palette);
        _resolution = ImageResolution.OfPng(d);
    }

    /// <summary>
    /// The image as a file, for an export that holds pictures as files: what was loaded, without what is not the
    /// picture. A program that opens the file has to turn a photo itself, so there the file says how.
    /// </summary>
    internal ReadOnlyMemory<byte> ToFile()
    {
        if (!IsJpeg) return PngParts.OnlyThePicture(_png);
        var (data, turnedAt) = _jpeg!.Value;
        if (turnedAt < 0) return data;
        return (byte[])[.. data.Span[..turnedAt], .. JpegParts.Turned(Orientation), .. data.Span[turnedAt..]];
    }

    /// <summary>
    /// The size in stored pixels that is enough for the image where it is shown this large, or null where it is to stay as it is: it is no finer than
    /// that by much, or small, or of a kind that <see cref="PdfDocument.MaxImageResolution"/> leaves alone.
    /// </summary>
    /// <param name="width">The width in points, of the picture as it is seen.</param>
    /// <param name="height">The height in points.</param>
    /// <param name="resolution">How many pixels to the inch are enough.</param>
    internal (int Width, int Height)? SizeFor(double width, double height, double resolution)
    {
        // Each time a photo is compressed costs it a little, so there has to be something to gain.
        const double leastRatio = 1.25;
        if (!HasSamplesToAverage) return null;
        if (Orientation >= 5) (width, height) = (height, width);
        double ratio = Math.Min(StoredWidth / Math.Max(width / 72 * resolution, 1), StoredHeight / Math.Max(height / 72 * resolution, 1));
        if (ratio < leastRatio || Data.Length < SmallestMadeSmaller) return null;
        return (Math.Max(1, (int)Math.Round(StoredWidth / ratio)), Math.Max(1, (int)Math.Round(StoredHeight / ratio)));
    }

    /// <summary>
    /// Whether the image is a photo, but not one in the inks of a press, or a PNG picture of 8 bits a sample in grey (0) or colour (2), which its header says (PNG
    /// specification, 11.2.2), without an opacity, which can come from elsewhere in the file.
    /// </summary>
    internal bool HasSamplesToAverage => IsJpeg ? _colorSpace != "DeviceCMYK" : _png[24] == 8 && _png[25] is 0 or 2 && _alpha is null;

    /// <summary>Pictures of fewer bytes than this are never made smaller.</summary>
    internal const int SmallestMadeSmaller = 100_000;

    /// <summary>The data of the image as a PDF holds it.</summary>
    private ReadOnlyMemory<byte> Data => _jpeg?.Value.Data ?? _data;

    /// <summary>The image as a PDF object with fewer pixels, or null where that would not take fewer bytes.</summary>
    /// <exception cref="Imaging.Shrinking.JpegNotReadException">The file cannot be read to its end.</exception>
    internal PdfRef? CreateSmaller(int width, int height, Imaging.Shrinking.JpegMemory memory)
    {
        int channels = _colorSpace == "DeviceGray" ? 1 : 3;
        var made = IsJpeg ? Imaging.Shrinking.ImageShrinker.Jpeg(Data, width, height, memory)
            : Imaging.Shrinking.ImageShrinker.Samples(Data, channels, _pngRows, (StoredWidth, StoredHeight), width, height);
        if (made is not { } data) return null;
        var dict = ((PdfStream)CreateXObject().Value).Dictionary;
        dict.Set("Width", (long)width);
        dict.Set("Height", (long)height);
        if (!IsJpeg) dict["DecodeParms"] = PngRows(channels, width);
        return new PdfRef(new PdfStream(dict, data));
    }

    /// <summary>What says that rows of samples are filtered as a PNG file filters them, which is predictor 15.</summary>
    private PdfDictionary PngRows(int channels, int width)
    {
        var parms = new PdfDictionary();
        parms.Set("Predictor", 15L);
        parms.Set("Colors", (long)channels);
        parms.Set("BitsPerComponent", (long)_bits);
        parms.Set("Columns", (long)width);
        return parms;
    }

    /// <summary>The image as a PDF object for one document. Every call makes new objects; they share only the pixel data.</summary>
    internal PdfRef CreateXObject()
    {
        var dict = new PdfDictionary();
        // A palette is written as an indexed colour space: the last value a sample can have, and the colours as a
        // string. Each document gets a copy of them, as it gets a dictionary of its own.
        if (_palette is null) dict.Set("ColorSpace", _colorSpace);
        else dict["ColorSpace"] = new PdfArray([new PdfName("Indexed"), new PdfName("DeviceRGB"), new PdfNumber(_palette.Length / 3 - 1), new PdfString((byte[])_palette.Clone(), hex: true)]);
        if (_invertedCmyk) dict["Decode"] = new PdfArray(1, 0, 1, 0, 1, 0, 1, 0);
        dict.Set("BitsPerComponent", (long)_bits);
        if (_pngRows) dict["DecodeParms"] = PngRows(_colorSpace == "DeviceGray" || _palette is not null ? 1 : 3, StoredWidth);
        dict.Set("Filter", _filter);
        dict.Set("Type", "XObject");
        dict.Set("Subtype", "Image");
        dict.Set("Width", (long)StoredWidth);
        dict.Set("Height", (long)StoredHeight);
        if (_alpha != null)
        {
            var mask = new PdfDictionary();
            mask.Set("Type", "XObject");
            mask.Set("Subtype", "Image");
            mask.Set("Width", (long)StoredWidth);
            mask.Set("Height", (long)StoredHeight);
            mask.Set("ColorSpace", "DeviceGray");
            mask.Set("BitsPerComponent", 8L);
            mask.Set("Filter", "FlateDecode");
            dict["SMask"] = new PdfRef(new PdfStream(mask, _alpha.Value));
        }
        return new PdfRef(new PdfStream(dict, Data));
    }
}

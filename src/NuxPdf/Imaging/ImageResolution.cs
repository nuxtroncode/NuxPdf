using System.Buffers.Binary;

namespace NuxPdf.Imaging;

/// <summary>
/// The resolution an image file states: how many of its pixels, as they are stored, go in an inch, across and down.
/// Null where the file states none, or one that cannot be meant.
/// </summary>
/// <remarks>
/// Written from the PNG specification (11.3.5.3, pHYs), the JPEG File Interchange Format (version 1.02) and the
/// Exif specification (4.6.4, tags 282, 283 and 296). What is read here is never a reason to refuse a file.
/// </remarks>
internal static class ImageResolution
{
    private const double InchesInAMetre = 1 / 0.0254;

    /// <summary>The resolution in the pHYs chunk of a PNG file, which stands before the picture's data.</summary>
    public static (double X, double Y)? OfPng(ReadOnlySpan<byte> file)
    {
        const int signature = 8, around = 12;   // a chunk has its length, its kind and its checksum around its content
        for (long at = signature; at + around <= file.Length;)
        {
            var chunk = file[(int)at..];
            uint length = BinaryPrimitives.ReadUInt32BigEndian(chunk);
            var kind = chunk.Slice(4, 4);
            if (kind.SequenceEqual("IDAT"u8)) return null;
            if (kind.SequenceEqual("pHYs"u8))
            {
                // Unit 1 is the metre. With unit 0 the numbers only say what shape a pixel has.
                if (length != 9 || chunk.Length < around + 9 || chunk[16] != 1) return null;
                return Meant(FromMetres(BinaryPrimitives.ReadUInt32BigEndian(chunk[8..])), FromMetres(BinaryPrimitives.ReadUInt32BigEndian(chunk[12..])));
            }
            at += around + (long)length;
        }
        return null;

        // The file holds whole numbers of pixels in a metre, so 96 to the inch is stated as 3780. Where that is
        // what a whole number to the inch comes to, that number is meant.
        static double FromMetres(uint pixels)
        {
            double inch = pixels / InchesInAMetre, whole = Math.Round(inch);
            return Math.Round(whole * InchesInAMetre) == pixels ? whole : inch;
        }
    }

    /// <summary>The resolution in the content of an APP0 segment of a JPEG file.</summary>
    public static (double X, double Y)? InJfif(ReadOnlySpan<byte> segment)
    {
        if (segment.Length < 12 || !segment.StartsWith("JFIF\0"u8)) return null;
        double x = BinaryPrimitives.ReadUInt16BigEndian(segment[8..]), y = BinaryPrimitives.ReadUInt16BigEndian(segment[10..]);
        // Dots per inch, or per centimetre. With unit 0 the numbers only say what shape a pixel has.
        return segment[7] switch { 1 => Meant(x, y), 2 => Meant(x * 2.54, y * 2.54), _ => null };
    }

    /// <summary>The resolution in the content of an APP1 segment of a JPEG file, where cameras and phones write it.</summary>
    public static (double X, double Y)? InExif(ReadOnlySpan<byte> segment)
    {
        if (segment.Length < 14 || !segment.StartsWith("Exif\0\0"u8)) return null;
        var tiff = segment[6..];
        bool little = tiff[0] == 'I';
        uint directory = U32(tiff, 4, little);
        if (directory + 2L > tiff.Length) return null;
        double x = 0, y = 0;
        int unit = 2, entries = U16(tiff, (int)directory, little);   // inches, unless the file says otherwise
        for (int i = 0; i < entries; i++)
        {
            long at = directory + 2L + i * 12L;
            if (at + 12 > tiff.Length) break;
            var entry = tiff.Slice((int)at, 12);
            switch (U16(entry, 0, little))
            {
                case 0x011A: x = Fraction(tiff, entry, little); break;
                case 0x011B: y = Fraction(tiff, entry, little); break;
                case 0x0128: unit = U16(entry, 8, little); break;
            }
        }
        // 72 to the inch is what Exif has a program write that does not know the resolution.
        if (unit == 2 && x == 72 && y == 72) return null;
        return unit switch { 2 => Meant(x, y), 3 => Meant(x * 2.54, y * 2.54), _ => null };

        static ushort U16(ReadOnlySpan<byte> d, int at, bool little) => little ? BinaryPrimitives.ReadUInt16LittleEndian(d[at..]) : BinaryPrimitives.ReadUInt16BigEndian(d[at..]);
        static uint U32(ReadOnlySpan<byte> d, int at, bool little) => little ? BinaryPrimitives.ReadUInt32LittleEndian(d[at..]) : BinaryPrimitives.ReadUInt32BigEndian(d[at..]);

        // A value of eight bytes, two whole numbers of which the second divides the first. The entry says where it is.
        static double Fraction(ReadOnlySpan<byte> tiff, ReadOnlySpan<byte> entry, bool little)
        {
            uint at = U32(entry, 8, little);
            if (at + 8L > tiff.Length) return 0;
            uint divisor = U32(tiff, (int)at + 4, little);
            return divisor == 0 ? 0 : (double)U32(tiff, (int)at, little) / divisor;
        }
    }

    /// <summary>
    /// The resolution, or null where it cannot be meant: below 10 or above 10,000 to the inch, as in files that give 1
    /// for "not known", or with pixels more than four times as long as they are wide, or the other way round.
    /// </summary>
    private static (double X, double Y)? Meant(double x, double y) =>
        x is >= 10 and <= 10_000 && y is >= 10 and <= 10_000 && x <= 4 * y && y <= 4 * x ? (x, y) : null;
}

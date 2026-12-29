using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using NuxPdf;
using NuxPdf.Layout;

/// <summary>
/// Makes damaged and hostile font and image files out of good ones, and uses each the way an application
/// would: fonts are registered, loaded, measured with, drawn with and saved; images are loaded, drawn and saved.
/// </summary>
/// <remarks>
/// <para>
/// What comes out of one call depends on its arguments alone, so a case that fails can be made again from its
/// number. Nothing here reads the clock or the process's own random numbers.
/// </para>
/// <para>
/// Only the public members of the library are used, so that the same code can be run against an older build
/// of it, to see what that build did with the same files.
/// </para>
/// </remarks>
internal static class HostileFiles
{
    // ---------------------------------------------------------------- small readers and writers

    private static int U16(byte[] d, int at) => at >= 0 && at + 2 <= d.Length ? BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at)) : 0;
    private static uint U32(byte[] d, int at) => at >= 0 && at + 4 <= d.Length ? BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(at)) : 0;
    private static void W16(byte[] d, int at, int value) { if (at >= 0 && at + 2 <= d.Length) BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(at), (ushort)value); }
    private static void W32(byte[] d, int at, uint value) { if (at >= 0 && at + 4 <= d.Length) BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(at), value); }

    /// <summary>The numbers that length fields and counts are set to: the ends of each range, and just past them.</summary>
    private static readonly uint[] Extremes =
    {
        0, 1, 2, 3, 0x7F, 0x80, 0xFF, 0x100, 0x7FFF, 0x8000, 0xFFFE, 0xFFFF, 0x10000, 0x10FFFF, 0x110000,
        0x7FFFFFFF, 0x80000000, 0xFFFFFFFE, 0xFFFFFFFF,
    };

    private static uint Extreme(Random random, int fileLength) => random.Next(6) switch
    {
        0 => (uint)Math.Max(0, fileLength + random.Next(-8, 9)),
        1 => (uint)random.Next(0, 70000),
        _ => Extremes[random.Next(Extremes.Length)],
    };

    // ---------------------------------------------------------------- PNG files made from samples

    /// <summary>A picture as a PNG file stores it.</summary>
    /// <param name="ColorType">0 grey, 2 RGB, 3 palette, 4 grey with alpha, 6 RGB with alpha.</param>
    /// <param name="BitDepth">Bits in a sample: 1, 2, 4, 8 or 16.</param>
    /// <param name="Interlaced">Whether the rows are stored in seven passes.</param>
    /// <param name="Samples">The samples at full precision, row after row, a pixel's samples together.</param>
    /// <param name="Palette">Three bytes for each colour of a palette image.</param>
    /// <param name="Transparency">The content of the tRNS chunk: an opacity for each palette entry, or the one colour that is transparent.</param>
    public sealed record Picture(int Width, int Height, int ColorType, int BitDepth, bool Interlaced, int[] Samples, byte[]? Palette = null, byte[]? Transparency = null)
    {
        public int Channels => ColorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
    }

    private static readonly (int X, int Y, int Dx, int Dy)[] Adam7 =
    {
        (0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2),
    };

    /// <summary>The picture as a PNG file. Every row gets one of the five filters, chosen by <paramref name="random"/>.</summary>
    /// <param name="dataChunk">The most bytes of compressed data in one IDAT chunk.</param>
    public static byte[] Png(Picture picture, Random random, int dataChunk = int.MaxValue)
    {
        using var stored = new MemoryStream();
        if (!picture.Interlaced) WriteRows(stored, picture, 0, 0, 1, 1, random);
        else
            foreach (var (x, y, dx, dy) in Adam7) WriteRows(stored, picture, x, y, dx, dy, random);
        return Png(picture.Width, picture.Height, picture.ColorType, picture.BitDepth, picture.Interlaced, Zlib(stored.ToArray()), picture.Palette, picture.Transparency, dataChunk);
    }

    /// <summary>A PNG file with the given header and the given compressed data, whatever the two have to do with each other.</summary>
    public static byte[] Png(long width, long height, int colorType, int bitDepth, bool interlaced, byte[] compressed,
        byte[]? palette = null, byte[]? transparency = null, int dataChunk = int.MaxValue)
    {
        var header = new byte[13];
        W32(header, 0, (uint)width);
        W32(header, 4, (uint)height);
        header[8] = (byte)bitDepth; header[9] = (byte)colorType; header[12] = (byte)(interlaced ? 1 : 0);
        var chunks = new List<(string Type, byte[] Data)> { ("IHDR", header) };
        if (palette is not null) chunks.Add(("PLTE", palette));
        if (transparency is not null) chunks.Add(("tRNS", transparency));
        for (int at = 0; at < compressed.Length; at += Math.Min(dataChunk, compressed.Length - at))
            chunks.Add(("IDAT", compressed.AsSpan(at, Math.Min(dataChunk, compressed.Length - at)).ToArray()));
        chunks.Add(("IEND", Array.Empty<byte>()));
        return Png(chunks);
    }

    /// <summary>
    /// A PNG file whose every sample is zero: its compressed data is a thousandth of its pixels. This is the
    /// file that expands the most for its size.
    /// </summary>
    public static byte[] PngOfZeros(int width, int height, int colorType, int bitDepth, bool interlaced = false, byte[]? palette = null, byte[]? transparency = null)
    {
        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        long stored = 0;
        if (!interlaced) stored = (long)height * (((long)width * channels * bitDepth + 7) / 8 + 1);
        else
            foreach (var (x, y, dx, dy) in Adam7)
            {
                long passWidth = (width - x + dx - 1) / dx, passHeight = (height - y + dy - 1) / dy;
                if (passWidth > 0 && passHeight > 0) stored += passHeight * ((passWidth * channels * bitDepth + 7) / 8 + 1);
            }
        return Png(width, height, colorType, bitDepth, interlaced, ZlibOfZeros(stored), palette, transparency);
    }

    /// <summary>How many bytes the rows of a PNG image are as its file stores them, each with the byte in front that says how it is filtered.</summary>
    public static long StoredLength(int width, int height, int colorType, int bitDepth, bool interlaced)
    {
        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        if (!interlaced) return (long)height * (((long)width * channels * bitDepth + 7) / 8 + 1);
        long stored = 0;
        foreach (var (x, y, dx, dy) in Adam7)
        {
            long passWidth = (width - x + dx - 1) / dx, passHeight = (height - y + dy - 1) / dy;
            if (passWidth > 0 && passHeight > 0) stored += passHeight * ((passWidth * channels * bitDepth + 7) / 8 + 1);
        }
        return stored;
    }

    /// <summary>
    /// A PNG file, 8 bits a sample, that is small and costs as much to load as a picture of its size can. Its
    /// first row is drawn at random, and every other row is stored as "the same as the row above", which
    /// compresses to nearly nothing. (Interlaced, the same for each of the seven passes.) The library has to
    /// compress every row again for the PDF, and in rows that are longer than the 32,768 bytes a compressor
    /// looks back over it finds nothing that repeats.
    /// </summary>
    /// <param name="values">
    /// How many values a byte of the picture takes. With 256 the picture does not compress at all, which is
    /// what takes the most memory. With 4 it compresses to under three eighths, so it is compressed a second
    /// time. The picture the compressor is slowest on is made of <see cref="RowOfFewPlaces"/>.
    /// </param>
    public static byte[] PngOfOneRowRepeated(int width, int height, int colorType, bool interlaced, int values, Random random)
    {
        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        byte Value() => (byte)(random.Next(values) * 255 / (values - 1));
        byte[]? palette = null;
        if (colorType == 3)
        {
            // 256 colours whose bytes take those values; the pixels then name any of them.
            palette = new byte[768];
            for (int i = 0; i < palette.Length; i++) palette[i] = Value();
        }
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            void Rows(int rowWidth, int rows)
            {
                if (rowWidth <= 0 || rows <= 0) return;
                var row = new byte[rowWidth * channels + 1];
                for (int i = 1; i < row.Length; i++) row[i] = colorType == 3 ? (byte)random.Next(256) : Value();
                z.Write(row);
                Array.Clear(row);
                row[0] = 2;
                for (int y = 1; y < rows; y++) z.Write(row);
            }
            if (!interlaced) Rows(width, height);
            else
                foreach (var (x, y, dx, dy) in Adam7) Rows((width - x + dx - 1) / dx, (height - y + dy - 1) / dy);
        }
        return Png(width, height, colorType, 8, interlaced, compressed.ToArray(), palette);
    }

    /// <summary>
    /// Compressed data that holds the bytes as they are, in blocks of the kind that is not compressed, and
    /// <paramref name="more"/> bytes after them in the same block as the last of them; and then
    /// <paramref name="then"/>, where the next block or the end of the data would be.
    /// </summary>
    public static byte[] ZlibOfStoredBlocks(byte[] data, byte[] more, byte[] then)
    {
        byte[] all = [.. data, .. more];
        using var z = new MemoryStream();
        z.Write([0x78, 0x01]);
        for (int at = 0; at < all.Length; at += 65535)
        {
            int length = Math.Min(65535, all.Length - at);
            z.Write([0, (byte)length, (byte)(length >> 8), (byte)~length, (byte)(~length >> 8)]);
            z.Write(all, at, length);
        }
        z.Write(then);
        return z.ToArray();
    }

    public static byte[] Zlib(byte[] data)
    {
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data, 0, data.Length);
        return compressed.ToArray();
    }

    /// <summary>Compressed at a level of 0 to 9, in one go.</summary>
    public static byte[] Zlib(byte[] data, int level)
    {
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, new ZLibCompressionOptions { CompressionLevel = level }, leaveOpen: true)) z.Write(data, 0, data.Length);
        return compressed.ToArray();
    }

    /// <summary>
    /// A row of bytes that is the slowest input found for the compressor of .NET 10 at level 6: no four bytes in
    /// a row come twice, so it finds nothing, and the places of its table that those fours fall into are only
    /// <paramref name="places"/> of the 65,536, so it looks through as many earlier positions as its level lets
    /// it, at every byte. The place of four bytes is taken to be bits 16 to 31 of (the four bytes as a number,
    /// first byte lowest) times 2,654,435,761. That was assumed and then measured (NUXPDF-85): rows made this way
    /// compress at 2 to 3 MB a second at level 6, where noise does 35 to 48. If a later runtime places bytes
    /// differently, such a row is noise and nothing more.
    /// </summary>
    /// <param name="places">300 or more: with fewer there is often no such row (a byte has 256 * places / 65,536 continuations on average).</param>
    public static byte[] RowOfFewPlaces(int length, int places, Random random)
    {
        var wanted = new bool[65536];
        for (int n = 0; n < places;)
        {
            int place = random.Next(65536);
            if (!wanted[place]) { wanted[place] = true; n++; }
        }
        var row = new byte[length];
        var tried = new int[length];    // how many values have been tried at each position
        var first = new byte[length];   // the value that is tried first there
        random.NextBytes(first);
        long steps = 0;
        // A search, depth first, for a next byte whose four bytes fall into one of the places; back one byte when
        // there is none, and from other first three bytes when the search comes back to them.
        for (int at = 0; at < length;)
        {
            if (at < 3)
            {
                for (int i = 0; i < Math.Min(3, length); i++) row[i] = (byte)random.Next(256);
                at = 3;
                if (at < length) tried[at] = 0;
                continue;
            }
            bool found = false;
            while (tried[at] < 256 && !found)
            {
                byte b = (byte)(first[at] + tried[at]++);
                uint four = (uint)(row[at - 3] | row[at - 2] << 8 | row[at - 1] << 16 | b << 24);
                if (wanted[(four * 2654435761u) >> 16 & 0xFFFF]) { row[at] = b; found = true; }
            }
            if (found) { if (++at < length) tried[at] = 0; }
            else
            {
                at--;
                if (++steps > 50_000_000) throw new InvalidOperationException($"No row of {length} bytes in {places} places for this seed.");
            }
        }
        return row;
    }

    /// <summary>
    /// A PNG file of 8 bits a sample whose rows are either <paramref name="row"/> or all zero. It is small: a row
    /// that is the same as the one above is stored as "the same as the one above".
    /// </summary>
    /// <param name="colorType">0, 2, 4 or 6.</param>
    /// <param name="row">The samples of a row as the file stores them.</param>
    /// <param name="isRow">Whether row y is <paramref name="row"/>; otherwise it is zeros.</param>
    public static byte[] PngOfRows(int width, int height, int colorType, byte[] row, Func<int, bool> isRow)
    {
        int length = width * (colorType switch { 0 => 1, 2 => 3, 4 => 2, _ => 4 }) + 1;
        byte[] itself = new byte[length], same = new byte[length], zeros = new byte[length];
        row.AsSpan(0, length - 1).CopyTo(itself.AsSpan(1));
        same[0] = 2;
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            bool above = false;
            for (int y = 0; y < height; y++)
            {
                bool now = isRow(y);
                z.Write(now ? above ? same : itself : zeros);
                above = now;
            }
        }
        return Png(width, height, colorType, 8, false, compressed.ToArray());
    }

    /// <summary>
    /// A row of an RGBA picture whose colour, and whose opacity, are each a <see cref="RowOfFewPlaces"/>: the
    /// row has to be slow in what the compressor is given, which is the three colour bytes of each pixel in one
    /// stream and the opacity in another. (A row of four such bytes a pixel stops being slow when every fourth
    /// byte is taken out.)
    /// </summary>
    public static byte[] RgbaRowOfFewPlaces(int width, int places, Random random) => RowOfFewPlacesWithOpacity(width, 3, places, random);

    /// <summary>The same for a picture of <paramref name="colours"/> colour samples a pixel and one of opacity: 1 for grey with opacity, 3 for RGBA.</summary>
    public static byte[] RowOfFewPlacesWithOpacity(int width, int colours, int places, Random random)
    {
        byte[] colour = RowOfFewPlaces(width * colours, places, random), opacity = RowOfFewPlaces(width, places, random), row = new byte[width * (colours + 1)];
        for (int x = 0; x < width; x++)
        {
            colour.AsSpan(x * colours, colours).CopyTo(row.AsSpan(x * (colours + 1)));
            row[x * (colours + 1) + colours] = opacity[x];
        }
        return row;
    }

    /// <summary>
    /// The start of a JPEG file that claims a picture of this size, and bytes after it up to
    /// <paramref name="fileLength"/>: enough of a file for a library that reads the header and puts the rest
    /// into the PDF as it is.
    /// </summary>
    /// <param name="saidLength">What the part that gives the size says its own length is; when null, what it is.</param>
    /// <param name="marker">The second byte of the marker of that part, which says how the picture is coded: 0xC0 for a baseline JPEG.</param>
    /// <param name="bits">The bits of a sample.</param>
    public static byte[] Jpeg(int width, int height, int components, int fileLength, int? saidLength = null, int marker = 0xC0, int bits = 8)
    {
        var file = new byte[Math.Max(fileLength, 2)];
        file[0] = 0xFF; file[1] = 0xD8;
        // The part that gives the size: its marker, its length, 8 bits a sample, height, width, components.
        byte[] size = new byte[10 + 3 * components];
        size[0] = 0xFF; size[1] = (byte)marker;
        W16(size, 2, saidLength ?? 8 + 3 * components);
        size[4] = (byte)bits;
        W16(size, 5, height);
        W16(size, 7, width);
        size[9] = (byte)components;
        for (int i = 0; i < components; i++) { size[10 + 3 * i] = (byte)(i + 1); size[11 + 3 * i] = 0x11; }
        size.AsSpan(0, Math.Min(size.Length, file.Length - 2)).CopyTo(file.AsSpan(2));
        return file;
    }

    /// <summary>Compressed data that expands to this many zero bytes.</summary>
    public static byte[] ZlibOfZeros(long length)
    {
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            var zeros = new byte[1 << 16];
            for (long left = length; left > 0; left -= zeros.Length) z.Write(zeros, 0, (int)Math.Min(zeros.Length, left));
        }
        return compressed.ToArray();
    }

    private static void WriteRows(Stream to, Picture p, int x0, int y0, int dx, int dy, Random random)
    {
        int width = (p.Width - x0 + dx - 1) / dx, height = (p.Height - y0 + dy - 1) / dy;
        if (width <= 0 || height <= 0) return;
        int channels = p.Channels, bits = channels * p.BitDepth, rowLength = (width * bits + 7) / 8, bytesPerPixel = Math.Max(1, bits / 8);
        byte[] row = new byte[rowLength], above = new byte[rowLength], filtered = new byte[rowLength];
        for (int py = 0; py < height; py++)
        {
            Array.Clear(row);
            for (int px = 0; px < width; px++)
                for (int c = 0; c < channels; c++)
                {
                    int value = p.Samples[((y0 + py * dy) * p.Width + x0 + px * dx) * channels + c], index = px * channels + c;
                    if (p.BitDepth == 8) row[index] = (byte)value;
                    else if (p.BitDepth == 16) { row[index * 2] = (byte)(value >> 8); row[index * 2 + 1] = (byte)value; }
                    else
                    {
                        int bit = index * p.BitDepth;
                        row[bit / 8] |= (byte)(value << (8 - p.BitDepth - bit % 8));
                    }
                }
            int filter = random.Next(5);
            for (int i = 0; i < rowLength; i++)
            {
                int a = i >= bytesPerPixel ? row[i - bytesPerPixel] : 0, b = above[i], c = i >= bytesPerPixel ? above[i - bytesPerPixel] : 0;
                int predicted = filter switch { 1 => a, 2 => b, 3 => (a + b) >> 1, 4 => Paeth(a, b, c), _ => 0 };
                filtered[i] = (byte)(row[i] - predicted);
            }
            to.WriteByte((byte)filter);
            to.Write(filtered);
            (row, above) = (above, row);
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    /// <summary>
    /// What the picture is in a PDF, by the rules of the PNG format: 8-bit grey or RGB samples, and the opacity
    /// of each pixel for a picture with transparency. Samples of 16 bits keep their high byte, samples of fewer
    /// than 8 are spread over 0 to 255, and a palette index beyond the palette is black.
    /// </summary>
    public static (byte[] Pixels, byte[]? Alpha) Decoded(Picture p)
    {
        int max = (1 << p.BitDepth) - 1, count = p.Width * p.Height;
        byte To8(int v) => p.BitDepth == 16 ? (byte)(v >> 8) : (byte)(v * 255 / max);
        bool gray = p.ColorType is 0 or 4;
        var t = p.Transparency;
        bool grayKey = p.ColorType == 0 && t is { Length: >= 2 }, colourKey = p.ColorType == 2 && t is { Length: >= 6 };
        bool hasAlpha = p.ColorType is 4 or 6 || (p.ColorType == 3 && t is not null) || grayKey || colourKey;
        var pixels = new byte[count * (gray ? 1 : 3)];
        var alpha = hasAlpha ? new byte[count] : null;
        var s = p.Samples;
        for (int i = 0; i < count; i++)
            switch (p.ColorType)
            {
                case 0:
                    pixels[i] = To8(s[i]);
                    if (grayKey) alpha![i] = s[i] == (t![0] << 8 | t[1]) ? (byte)0 : (byte)255;
                    break;
                case 2:
                    for (int c = 0; c < 3; c++) pixels[i * 3 + c] = To8(s[i * 3 + c]);
                    if (colourKey) alpha![i] = s[i * 3] == (t![0] << 8 | t[1]) && s[i * 3 + 1] == (t[2] << 8 | t[3]) && s[i * 3 + 2] == (t[4] << 8 | t[5]) ? (byte)0 : (byte)255;
                    break;
                case 3:
                    if (p.Palette is not null && s[i] * 3 + 2 < p.Palette.Length)
                        for (int c = 0; c < 3; c++) pixels[i * 3 + c] = p.Palette[s[i] * 3 + c];
                    if (alpha is not null) alpha[i] = s[i] < t!.Length ? t[s[i]] : (byte)255;
                    break;
                case 4:
                    pixels[i] = To8(s[i * 2]);
                    alpha![i] = To8(s[i * 2 + 1]);
                    break;
                default:
                    for (int c = 0; c < 3; c++) pixels[i * 3 + c] = To8(s[i * 4 + c]);
                    alpha![i] = To8(s[i * 4 + 3]);
                    break;
            }
        return (pixels, alpha);
    }

    /// <summary>
    /// Rows of samples of 1, 2 or 4 bits, each row filled up to a byte, as a reader of the PDF shows them: a byte for
    /// each sample, the same part of 255 as the sample is of its largest value.
    /// </summary>
    public static byte[] EightBits(byte[] rows, int width, int bits)
    {
        int row = (width * bits + 7) / 8, max = (1 << bits) - 1;
        var samples = new byte[rows.Length / row * width];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (byte)(((rows[i / width * row + i % width * bits / 8] >> (8 - bits - i % width * bits % 8)) & max) * 255 / max);
        return samples;
    }

    /// <summary>The content of the data chunks of a PNG file, one after another: its compressed data.</summary>
    public static byte[] DataOf(byte[] png) => Chunks(png).Where(chunk => chunk.Type == "IDAT").SelectMany(chunk => chunk.Data).ToArray();

    /// <summary>A picture of a kind, size and content that <paramref name="random"/> chooses, of every kind the format has.</summary>
    public static Picture RandomPicture(Random random, int mostSide = 40)
    {
        var kinds = new (int ColorType, int[] Depths)[]
        {
            (0, new[] { 1, 2, 4, 8, 16 }), (2, new[] { 8, 16 }), (3, new[] { 1, 2, 4, 8 }), (4, new[] { 8, 16 }), (6, new[] { 8, 16 }),
        };
        var (colorType, depths) = kinds[random.Next(kinds.Length)];
        int bitDepth = depths[random.Next(depths.Length)];
        int width = random.Next(4) == 0 ? random.Next(1, 10) : random.Next(1, mostSide + 1), height = random.Next(4) == 0 ? random.Next(1, 10) : random.Next(1, mostSide + 1);
        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 }, max = (1 << bitDepth) - 1;
        var samples = new int[width * height * channels];
        int content = random.Next(3);
        for (int i = 0; i < samples.Length; i++)
            samples[i] = content switch
            {
                0 => random.Next(max + 1),                                        // noise
                1 => (i / channels % width * 7 + i / channels / width * 3 + i % channels * 50) * (bitDepth == 16 ? 257 : 1) & max,   // a gradient
                _ => random.Next(4) * (max / 3),                                  // a few values, so that colour keys are hit
            };
        byte[]? palette = null, transparency = null;
        if (colorType == 3)
        {
            // Sometimes fewer colours than the pixels name.
            int colours = random.Next(3) == 0 ? random.Next(1, max + 2) : max + 1;
            palette = new byte[colours * 3];
            random.NextBytes(palette);
            if (random.Next(2) == 0)
            {
                transparency = new byte[random.Next(0, colours + 1)];
                random.NextBytes(transparency);
            }
        }
        else if (colorType == 0 && random.Next(2) == 0)
        {
            int key = samples[random.Next(samples.Length)];
            transparency = new[] { (byte)(key >> 8), (byte)key };
        }
        else if (colorType == 2 && random.Next(2) == 0)
        {
            int pixel = random.Next(width * height);
            transparency = new byte[6];
            for (int c = 0; c < 3; c++) { transparency[c * 2] = (byte)(samples[pixel * 3 + c] >> 8); transparency[c * 2 + 1] = (byte)samples[pixel * 3 + c]; }
        }
        return new Picture(width, height, colorType, bitDepth, random.Next(2) == 0, samples, palette, transparency);
    }

    // ---------------------------------------------------------------- the chunks of a PNG file

    private static readonly byte[] PngSignature = { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 };
    private static readonly uint[] CrcTable = MakeCrcTable();

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in type) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (byte b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFF;
    }

    /// <summary>A PNG file of these chunks, each with its true length and checksum.</summary>
    public static byte[] Png(IEnumerable<(string Type, byte[] Data)> chunks)
    {
        using var file = new MemoryStream();
        file.Write(PngSignature);
        Span<byte> four = stackalloc byte[4];
        foreach (var (type, data) in chunks)
        {
            byte[] tag = Encoding.Latin1.GetBytes(type.PadRight(4)[..4]);
            BinaryPrimitives.WriteUInt32BigEndian(four, (uint)data.Length);
            file.Write(four);
            file.Write(tag);
            file.Write(data);
            BinaryPrimitives.WriteUInt32BigEndian(four, Crc(tag, data));
            file.Write(four);
        }
        return file.ToArray();
    }

    /// <summary>
    /// The PNG file with one bit set in the two bytes that its compressed data starts with: the bit that says a
    /// dictionary is needed to expand the data. The check that the two bytes hold is put right for it.
    /// </summary>
    /// <param name="splitAfter">Cuts the data into two chunks after this many bytes.</param>
    /// <param name="dictionary">Four bytes to put in after the two, where the name of the dictionary would be.</param>
    public static byte[] AskingForADictionary(byte[] png, int? splitAfter = null, byte[]? dictionary = null)
    {
        var chunks = Chunks(png);
        int at = chunks.FindIndex(chunk => chunk.Type == "IDAT");
        byte[] data = (byte[])chunks[at].Data.Clone();
        int flags = (data[1] & 0xC0) | 0x20;
        flags += (31 - ((data[0] << 8 | flags) % 31)) % 31;
        data[1] = (byte)flags;
        if (dictionary is not null) data = [.. data[..2], .. dictionary, .. data[2..]];
        chunks[at] = ("IDAT", data);
        if (splitAfter is int split)
        {
            chunks[at] = ("IDAT", data[..split]);
            chunks.Insert(at + 1, ("IDAT", data[split..]));
        }
        return Png(chunks);
    }

    /// <summary>The chunks of a PNG file, as far as they can be told apart.</summary>
    public static List<(string Type, byte[] Data)> Chunks(byte[] png)
    {
        var chunks = new List<(string, byte[])>();
        int p = 8;
        while (p + 8 <= png.Length)
        {
            long length = U32(png, p);
            if (p + 8 + length > png.Length) break;
            chunks.Add((Encoding.Latin1.GetString(png, p + 4, 4), png.AsSpan(p + 8, (int)length).ToArray()));
            p += 8 + (int)length + 4;
        }
        return chunks;
    }

    // ---------------------------------------------------------------- the tables of a font file

    /// <summary>One entry of a font's list of tables.</summary>
    /// <param name="Record">Where the entry is in the file: tag, checksum, offset, length, four bytes each.</param>
    public sealed record Table(string Tag, int Record, int Offset, int Length);

    /// <summary>The tables of a font file, or of one font of a collection, as far as they lie inside the file.</summary>
    public static List<Table> Tables(byte[] font, int fontOfCollection = 0)
    {
        var tables = new List<Table>();
        long directory = 0;
        if (U32(font, 0) == 0x74746366) directory = U32(font, 12 + 4 * fontOfCollection);
        if (directory + 12 > font.Length) return tables;
        int count = Math.Min(U16(font, (int)directory + 4), 64);
        for (int i = 0; i < count; i++)
        {
            int record = (int)directory + 12 + 16 * i;
            if (record + 16 > font.Length) break;
            long offset = U32(font, record + 8), length = U32(font, record + 12);
            if (offset + length > font.Length) continue;
            tables.Add(new Table(Encoding.Latin1.GetString(font, record, 4), record, (int)offset, (int)length));
        }
        return tables;
    }

    public static Table TableOf(byte[] font, string tag) =>
        Tables(font).FirstOrDefault(table => table.Tag == tag) ?? throw new InvalidOperationException($"The font has no '{tag}' table.");

    /// <summary>
    /// The font with other content for one of its tables. The new table is put at the end of the file, and the
    /// font's list of tables is pointed at it; the old one stays where it was, unused.
    /// </summary>
    public static byte[] WithTable(byte[] font, string tag, byte[] content)
    {
        var table = TableOf(font, tag);
        int at = (font.Length + 3) & ~3;
        var changed = new byte[at + content.Length];
        font.CopyTo(changed, 0);
        content.CopyTo(changed, at);
        W32(changed, table.Record + 8, (uint)at);
        W32(changed, table.Record + 12, (uint)content.Length);
        return changed;
    }

    /// <summary>
    /// The font with a table of another kind where one of its tables was: the entry of <paramref name="oldTag"/>
    /// in the list of tables is given the tag <paramref name="newTag"/> and pointed at the content, which is
    /// put at the end of the file.
    /// </summary>
    public static byte[] WithTableInPlaceOf(byte[] font, string oldTag, string newTag, byte[] content)
    {
        int record = TableOf(font, oldTag).Record;
        byte[] changed = WithTable(font, oldTag, content);
        Encoding.Latin1.GetBytes(newTag.PadRight(4)[..4]).CopyTo(changed, record);
        return changed;
    }

    /// <summary>
    /// The font with glyphs that are made of each other in a circle: every glyph that has room for it (20
    /// bytes) is turned into a glyph of two parts, the next such glyph and itself. The last one names the
    /// first, which is glyph 0 in a font whose glyph for a missing character has an outline.
    /// </summary>
    /// <param name="inTheCircle">How many glyphs are in the circle.</param>
    public static byte[] WithGlyphsMadeOfEachOther(byte[] font, out int inTheCircle)
    {
        font = (byte[])font.Clone();
        Table loca = TableOf(font, "loca"), glyf = TableOf(font, "glyf");
        bool longFormat = U16(font, TableOf(font, "head").Offset + 50) != 0;
        int glyphs = U16(font, TableOf(font, "maxp").Offset + 4);
        long PlaceOf(int glyph) => longFormat ? U32(font, loca.Offset + glyph * 4) : U16(font, loca.Offset + glyph * 2) * 2L;
        var roomy = Enumerable.Range(0, glyphs).Where(glyph => PlaceOf(glyph + 1) - PlaceOf(glyph) >= 20).ToList();
        for (int i = 0; i < roomy.Count; i++)
        {
            int at = glyf.Offset + (int)PlaceOf(roomy[i]);
            W16(font, at, 0xFFFF);                        // fewer than no contours: the glyph is made of parts
            W16(font, at + 10, 0x0020);                   // a part, and more follow:
            W16(font, at + 12, roomy[(i + 1) % roomy.Count]);
            W16(font, at + 14, 0);
            W16(font, at + 16, 0);                        // the last part:
            W16(font, at + 18, roomy[i]);                 // the glyph itself
        }
        inTheCircle = roomy.Count;
        return font;
    }

    /// <summary>A character map of format 4 in which every one of <paramref name="ranges"/> ranges covers the characters 0 to 0xFFFF.</summary>
    public static byte[] CharacterMapOfWholeRanges(int ranges)
    {
        var table = new byte[12 + 16 + 8 * ranges];
        W16(table, 2, 1);                                  // one map:
        W16(table, 4, 3); W16(table, 6, 1); W32(table, 8, 12);   // for Windows, Unicode, at byte 12
        W16(table, 12, 4);                                 // format 4
        W16(table, 14, 16 + 8 * ranges);
        W16(table, 18, ranges * 2);
        for (int i = 0; i < ranges; i++) W16(table, 12 + 14 + 2 * i, 0xFFFF);   // where each range ends; they all start at 0
        return table;
    }

    /// <summary>
    /// The font with 65,535 glyphs, of which those it did not have are empty, and with a character map of 17
    /// groups that between them name every character there is but two in each 65,536: the largest map a
    /// small file can claim.
    /// </summary>
    public static byte[] WithEveryCharacterMapped(byte[] font)
    {
        byte[] maxp = ContentOf(font, "maxp");
        int had = U16(maxp, 4), entry = U16(ContentOf(font, "head"), 50) != 0 ? 4 : 2;
        W16(maxp, 4, 65535);
        // Every new glyph starts and ends where the last of the old ones ends.
        byte[] old = ContentOf(font, "loca"), loca = new byte[65536 * entry];
        old.AsSpan(0, (had + 1) * entry).CopyTo(loca);
        for (int glyph = had + 1; glyph <= 65535; glyph++) old.AsSpan(had * entry, entry).CopyTo(loca.AsSpan(glyph * entry));
        font = WithTable(WithTable(font, "maxp", maxp), "loca", loca);
        var groups = Enumerable.Range(0, 17).Select(g => ((uint)(g * 65536), (uint)(g * 65536 + 65533), 1u)).ToArray();
        return WithTable(font, "cmap", CharacterMapOfGroups(groups));
    }

    /// <summary>A character map of format 12 with these groups of characters; the header may claim another number of groups.</summary>
    public static byte[] CharacterMapOfGroups((uint First, uint Last, uint Glyph)[] groups, uint? claimed = null)
    {
        var table = new byte[12 + 16 + 12 * groups.Length];
        W16(table, 2, 1);
        W16(table, 4, 3); W16(table, 6, 10); W32(table, 8, 12);  // for Windows, all of Unicode, at byte 12
        W16(table, 12, 12);                                // format 12
        W32(table, 16, (uint)(16 + 12 * groups.Length));
        W32(table, 24, claimed ?? (uint)groups.Length);
        for (int i = 0; i < groups.Length; i++)
        {
            W32(table, 28 + 12 * i, groups[i].First);
            W32(table, 32 + 12 * i, groups[i].Last);
            W32(table, 36 + 12 * i, groups[i].Glyph);
        }
        return table;
    }

    /// <summary>
    /// The font with this legacy kerning table, and without kerning of the newer kind: the table takes the
    /// place of <paramref name="inPlaceOf"/> in the list of tables, a table the library does not read, and
    /// the entry of the GPOS table is given a name that no table has.
    /// </summary>
    public static byte[] WithLegacyKerning(byte[] font, byte[] kern, string inPlaceOf)
    {
        font = WithTableInPlaceOf(font, inPlaceOf, "kern", kern);
        return WithTableInPlaceOf(font, "GPOS", "none", Array.Empty<byte>());
    }

    /// <summary>A legacy kerning table of subtables that each say they are <paramref name="saidLength"/> bytes long and hold <paramref name="pairs"/> pairs.</summary>
    public static byte[] LegacyKerning(int subtables, int saidLength, int pairs, int tableLength)
    {
        var table = new byte[tableLength];
        W16(table, 2, subtables);
        for (int at = 4, i = 0; i < subtables && at + 14 <= tableLength; i++, at += saidLength)
        {
            W16(table, at + 2, saidLength);
            W16(table, at + 4, 1);          // horizontal kerning
            W16(table, at + 6, pairs);
        }
        return table;
    }

    /// <summary>
    /// A GPOS table with <paramref name="features"/> kerning features that all point at one list of
    /// <paramref name="lookups"/> lookups: the table is as long as its lists, and reading every list that is
    /// named would take features times lookups steps.
    /// </summary>
    public static byte[] KerningFeaturesThatShareTheirLookups(int features, int lookups)
    {
        int featureList = 10, feature = featureList + 2 + 6 * features, lookupList = feature + 4 + 2 * lookups;
        var table = new byte[lookupList + 2];
        W32(table, 0, 0x00010000);
        W16(table, 6, featureList);
        W16(table, 8, lookupList);
        W16(table, featureList, features);
        for (int i = 0; i < features; i++)
        {
            "kern"u8.CopyTo(table.AsSpan(featureList + 2 + 6 * i));
            W16(table, featureList + 6 + 6 * i, feature - featureList);
        }
        W16(table, feature + 2, lookups);
        return table;
    }

    /// <summary>The bytes of one table of a font.</summary>
    public static byte[] ContentOf(byte[] font, string tag)
    {
        var table = TableOf(font, tag);
        return font.AsSpan(table.Offset, table.Length).ToArray();
    }

    /// <summary>
    /// Where in a font file the class counts of its class-based kerning subtables are: two numbers of two bytes
    /// each, the classes of first glyphs and of second ones. Empty for a font without such kerning.
    /// </summary>
    public static List<int> KerningClassCounts(byte[] font)
    {
        var found = new List<int>();
        if (Tables(font).FirstOrDefault(table => table.Tag == "GPOS") is not { } gpos) return found;
        int lookupList = gpos.Offset + U16(font, gpos.Offset + 8), lookups = Math.Min(U16(font, lookupList), 200);
        for (int i = 0; i < lookups; i++)
        {
            int lookup = lookupList + U16(font, lookupList + 2 + i * 2), type = U16(font, lookup), subtables = Math.Min(U16(font, lookup + 4), 200);
            for (int s = 0; s < subtables; s++)
            {
                long sub = lookup + U16(font, lookup + 6 + s * 2);
                int subType = type;
                if (type == 9)
                {
                    subType = U16(font, (int)sub + 2);
                    sub += U32(font, (int)sub + 4);
                }
                if (subType == 2 && sub + 16 <= font.Length && U16(font, (int)sub) == 2) found.Add((int)sub + 12);
            }
        }
        return found;
    }

    // ---------------------------------------------------------------- damage

    /// <summary>What kind of file is damaged; it decides which parts of it are aimed at.</summary>
    public enum Kind { Font, Png, Jpeg }

    /// <summary>
    /// The file with one to three kinds of damage, chosen by <paramref name="random"/>: some that know the
    /// structure of the file (a count, a length, the order or the place of its parts), some that do not (bytes
    /// changed, cut out, exchanged, the end cut off).
    /// </summary>
    /// <param name="what">The damage, in words.</param>
    public static byte[] Damage(byte[] original, Kind kind, Random random, out string what)
    {
        byte[] file = (byte[])original.Clone();
        var done = new List<string>();
        int times = random.Next(10) switch { < 6 => 1, < 9 => 2, _ => 3 };
        for (int i = 0; i < times; i++)
        {
            bool structured = random.Next(10) < 6;
            file = (structured, kind) switch
            {
                (true, Kind.Font) => DamageFont(file, random, done),
                (true, Kind.Png) => DamagePng(file, random, done),
                (true, Kind.Jpeg) => DamageJpeg(file, random, done),
                _ => DamageBytes(file, random, done),
            };
        }
        what = string.Join("; ", done);
        return file;
    }

    /// <summary>Damage that knows nothing of the file's format.</summary>
    private static byte[] DamageBytes(byte[] file, Random random, List<string> done)
    {
        if (file.Length == 0) return file;
        // The start of a file is where its structure is, so half of the damage goes there.
        int Anywhere() => random.Next(2) == 0 ? random.Next(Math.Min(file.Length, 1024)) : random.Next(file.Length);
        switch (random.Next(9))
        {
            case 0:
            {
                int count = random.Next(1, 9);
                for (int i = 0; i < count; i++) file[Anywhere()] ^= (byte)(1 << random.Next(8));
                done.Add($"{count} bits flipped");
                break;
            }
            case 1:
            {
                int count = random.Next(1, 5);
                for (int i = 0; i < count; i++) file[Anywhere()] = random.Next(4) switch { 0 => 0, 1 => 0xFF, 2 => 0x80, _ => (byte)random.Next(256) };
                done.Add($"{count} bytes set");
                break;
            }
            case 2:
            {
                int length = random.Next(3) == 0 ? random.Next(Math.Min(file.Length, 1200)) : random.Next(file.Length);
                done.Add($"cut off after {length} bytes");
                return file[..length];
            }
            case 3:
            {
                int at = Anywhere(), length = Math.Min(random.Next(1, 65), file.Length - at);
                byte value = random.Next(3) switch { 0 => 0, 1 => 0xFF, _ => (byte)random.Next(256) };
                Array.Fill(file, value, at, length);
                done.Add($"{length} bytes at {at} filled with {value}");
                break;
            }
            case 4:
            {
                int at = Anywhere() & ~1;
                uint value = Extreme(random, file.Length);
                if (random.Next(2) == 0) W16(file, at, (int)value); else W32(file, at, value);
                done.Add($"the number at {at} set to {value}");
                break;
            }
            case 5:
            {
                // Two runs of bytes change places.
                int length = Math.Min(random.Next(1, 200), file.Length / 2), a = random.Next(file.Length - length + 1), b = random.Next(file.Length - length + 1);
                if (Math.Abs(a - b) >= length)
                    for (int i = 0; i < length; i++) (file[a + i], file[b + i]) = (file[b + i], file[a + i]);
                done.Add($"{length} bytes at {a} and at {b} exchanged");
                break;
            }
            case 6:
            {
                int at = Anywhere(), length = Math.Min(random.Next(1, 300), file.Length - at);
                done.Add($"{length} bytes at {at} cut out");
                return file[..at].Concat(file[(at + length)..]).ToArray();
            }
            case 7:
            {
                int at = Anywhere(), length = random.Next(1, 300);
                var inserted = new byte[length];
                if (random.Next(2) == 0) random.NextBytes(inserted);
                done.Add($"{length} bytes put in at {at}");
                return file[..at].Concat(inserted).Concat(file[at..]).ToArray();
            }
            default:
            {
                // A run of bytes is copied over another place.
                int length = Math.Min(random.Next(1, 200), file.Length), from = random.Next(file.Length - length + 1), to = random.Next(file.Length - length + 1);
                Array.Copy(file, from, file, to, length);
                done.Add($"{length} bytes copied from {from} to {to}");
                break;
            }
        }
        return file;
    }

    private static readonly string[] TablesThatAreRead = { "cmap", "loca", "glyf", "GPOS", "kern", "head", "hhea", "maxp", "hmtx", "OS/2", "name", "post" };

    /// <summary>Damage to the structure of a font: its list of tables, and the counts and offsets inside the tables that are read.</summary>
    private static byte[] DamageFont(byte[] file, Random random, List<string> done)
    {
        bool collection = U32(file, 0) == 0x74746366;
        int fonts = collection ? (int)Math.Clamp(U32(file, 8), 1, 8) : 1;
        var tables = Tables(file, random.Next(fonts));
        if (tables.Count == 0) return DamageBytes(file, random, done);
        Table Any() => tables[random.Next(tables.Count)];
        Table Read()
        {
            var read = tables.Where(table => TablesThatAreRead.Contains(table.Tag)).ToList();
            return read.Count == 0 ? Any() : read[random.Next(read.Count)];
        }

        switch (random.Next(collection ? 14 : 13))
        {
            case 0:
            {
                // A number in a table, where its header is, set to an extreme: most of these are counts and offsets.
                var table = Read();
                if (table.Length < 2) break;
                int at = table.Offset + (random.Next(Math.Min(table.Length, random.Next(3) == 0 ? table.Length : 64)) & ~1);
                uint value = Extreme(random, table.Length);
                if (random.Next(3) == 0) W32(file, at, value); else W16(file, at, (int)value);
                done.Add($"'{table.Tag}' +{at - table.Offset} set to {value}");
                break;
            }
            case 1:
            {
                var table = Read();
                if (table.Length == 0) break;
                int count = random.Next(1, 5);
                for (int i = 0; i < count; i++) file[table.Offset + random.Next(table.Length)] = (byte)random.Next(256);
                done.Add($"{count} bytes of '{table.Tag}' changed");
                break;
            }
            case 2:
            {
                // Where a table is, or how long: an extreme, the end of the file, or inside another table.
                var table = Any();
                var other = Any();
                bool offset = random.Next(2) == 0;
                uint value = random.Next(4) switch
                {
                    0 => (uint)(other.Offset + random.Next(Math.Max(1, other.Length))),
                    1 => (uint)Math.Max(0, file.Length - random.Next(0, 40)),
                    _ => Extreme(random, file.Length),
                };
                W32(file, table.Record + (offset ? 8 : 12), value);
                done.Add($"the {(offset ? "offset" : "length")} of '{table.Tag}' set to {value}");
                break;
            }
            case 3:
            {
                // Two tables change places: each gets the bytes of the other.
                Table a = Any(), b = Any();
                W32(file, a.Record + 8, (uint)b.Offset); W32(file, a.Record + 12, (uint)b.Length);
                W32(file, b.Record + 8, (uint)a.Offset); W32(file, b.Record + 12, (uint)a.Length);
                done.Add($"'{a.Tag}' and '{b.Tag}' swapped");
                break;
            }
            case 4:
            {
                // A table is there twice: another entry gets its tag, or its tag and its bytes.
                Table a = Any(), b = Any();
                Array.Copy(file, a.Record, file, b.Record, random.Next(2) == 0 ? 4 : 16);
                done.Add($"'{b.Tag}' made a second '{a.Tag}'");
                break;
            }
            case 5:
            {
                // Tables on top of one another: one is made to span everything from another one on.
                Table a = Read(), b = Any();
                W32(file, a.Record + 8, (uint)b.Offset);
                W32(file, a.Record + 12, (uint)(file.Length - b.Offset));
                done.Add($"'{a.Tag}' laid over the file from '{b.Tag}' on");
                break;
            }
            case 6:
            {
                int directory = tables[0].Record - 12;
                int value = (int)Extreme(random, file.Length);
                W16(file, directory + 4, value);
                done.Add($"the number of tables set to {value & 0xFFFF}");
                break;
            }
            case 7:
                DamageGlyphs(file, tables, random, done);
                break;
            case 8:
                DamageCharacterMap(file, tables, random, done);
                break;
            case 9:
            {
                // The class counts of class-based kerning: the review's four changed bytes.
                var counts = KerningClassCounts(file);
                if (counts.Count == 0) goto case 0;
                int at = counts[random.Next(counts.Count)];
                int first = (int)Extreme(random, 70000) & 0xFFFF, second = random.Next(2) == 0 ? first : (int)Extreme(random, 70000) & 0xFFFF;
                W16(file, at, first); W16(file, at + 2, second);
                done.Add($"kerning classes at {at} set to {first} by {second}");
                break;
            }
            case 10:
            {
                // The legacy kerning table: the number of subtables, the length of one, its number of pairs.
                if (tables.FirstOrDefault(table => table.Tag == "kern") is not { } kern) goto case 0;
                int field = new[] { 2, 6, 10 }[random.Next(3)];
                int value = (int)Extreme(random, kern.Length) & 0xFFFF;
                W16(file, kern.Offset + field, value);
                done.Add($"'kern' +{field} set to {value}");
                break;
            }
            case 11:
            {
                // Lists inside GPOS: every offset of two bytes in a stretch of it is pointed at one place.
                if (tables.FirstOrDefault(table => table.Tag == "GPOS") is not { } gpos || gpos.Length < 64) goto case 0;
                int at = gpos.Offset + (random.Next(gpos.Length - 32) & ~1), count = random.Next(2, 16), value = (int)Extreme(random, gpos.Length) & 0xFFFF;
                for (int i = 0; i < count; i++) W16(file, at + i * 2, value);
                done.Add($"{count} numbers of 'GPOS' at +{at - gpos.Offset} set to {value}");
                break;
            }
            case 12:
            {
                // The names: how many, where their text starts, and the length and place of one.
                if (tables.FirstOrDefault(table => table.Tag == "name") is not { } name) goto case 0;
                int records = U16(file, name.Offset + 2);
                int at = random.Next(3) == 0 ? name.Offset + 2 * random.Next(1, 3) : name.Offset + 6 + 12 * random.Next(Math.Max(1, Math.Min(records, 40))) + 2 * random.Next(6);
                int value = (int)Extreme(random, name.Length) & 0xFFFF;
                W16(file, at, value);
                done.Add($"'name' +{at - name.Offset} set to {value}");
                break;
            }
            default:
            {
                // A collection: how many fonts it says it has, and where each one is.
                int field = random.Next(3);
                if (field == 0)
                {
                    uint value = Extreme(random, file.Length);
                    W32(file, 8, value);
                    done.Add($"the number of fonts set to {value}");
                }
                else
                {
                    int count = (int)Math.Min(U32(file, 8), 64);
                    uint value = field == 1 ? U32(file, 12) : Extreme(random, file.Length);
                    for (int i = 0; i < count; i++)
                        if (field == 1 || random.Next(2) == 0) W32(file, 12 + 4 * i, value);
                    done.Add($"the places of the fonts set to {value}");
                }
                break;
            }
        }
        return file;
    }

    /// <summary>
    /// Damage to the glyph index and to glyphs that are made of other glyphs: glyphs that name each other in a
    /// circle, that all lie in the same bytes, or that start after they end.
    /// </summary>
    private static void DamageGlyphs(byte[] file, List<Table> tables, Random random, List<string> done)
    {
        if (tables.FirstOrDefault(t => t.Tag == "loca") is not { } loca || tables.FirstOrDefault(t => t.Tag == "glyf") is not { } glyf
            || tables.FirstOrDefault(t => t.Tag == "head") is not { } head || tables.FirstOrDefault(t => t.Tag == "maxp") is not { } maxp)
            return;
        bool longFormat = U16(file, head.Offset + 50) != 0;
        int entry = longFormat ? 4 : 2, glyphs = Math.Min(U16(file, maxp.Offset + 4), loca.Length / entry - 1);
        if (glyphs < 2) return;
        void Place(int glyph, long at)
        {
            if (longFormat) W32(file, loca.Offset + glyph * 4, (uint)at); else W16(file, loca.Offset + glyph * 2, (int)(at / 2));
        }
        long PlaceOf(int glyph) => longFormat ? U32(file, loca.Offset + glyph * 4) : U16(file, loca.Offset + glyph * 2) * 2L;

        switch (random.Next(6))
        {
            case 0:
            {
                // Glyphs are made of each other in a circle. Each is turned into a glyph of parts where it lies.
                int count = random.Next(1, 5), first = random.Next(glyphs);
                for (int i = 0; i < count; i++)
                {
                    int glyph = (first + i) % glyphs, next = (first + (i + 1) % count) % glyphs;
                    long at = glyf.Offset + PlaceOf(glyph);
                    if (PlaceOf(glyph + 1) - PlaceOf(glyph) < 16 || at + 16 > file.Length) continue;
                    W16(file, (int)at, 0xFFFF);            // fewer than no contours: made of parts
                    W16(file, (int)at + 10, 0x0020);       // more parts follow
                    W16(file, (int)at + 12, next);
                    W16(file, (int)at + 16, 0);
                    W16(file, (int)at + 18, glyph);        // and itself
                }
                done.Add($"{count} glyphs from {first} on made of each other in a circle");
                break;
            }
            case 1:
            {
                // Every glyph, or every other one, lies in the same bytes: all of the outlines.
                bool alternate = random.Next(2) == 0;
                for (int glyph = 0; glyph <= glyphs; glyph++) Place(glyph, alternate && glyph % 2 == 0 ? 0 : glyf.Length & ~1);
                if (glyf.Length >= 16)
                {
                    W16(file, glyf.Offset, 0xFFFF);
                    for (int at = glyf.Offset + 10; at + 4 <= glyf.Offset + glyf.Length && at < glyf.Offset + 4000; at += 4) { W16(file, at, 0x0020); W16(file, at + 2, random.Next(glyphs)); }
                }
                done.Add(alternate ? "every other glyph laid over all the outlines" : "the glyph index set to the end of the outlines");
                break;
            }
            case 2:
            {
                int glyph = random.Next(glyphs + 1);
                uint value = Extreme(random, glyf.Length);
                Place(glyph, value);
                done.Add($"the place of glyph {glyph} set to {value}");
                break;
            }
            case 3:
            {
                // The index runs backwards.
                for (int glyph = 0; glyph <= glyphs; glyph++) Place(glyph, Math.Max(0, (glyf.Length & ~1) - glyph * 2L));
                done.Add("the glyph index made to run backwards");
                break;
            }
            case 4:
            {
                int value = random.Next(3) switch { 0 => 0, 1 => 1, _ => (int)Extreme(random, 70000) & 0xFFFF };
                W16(file, head.Offset + 50, value);
                done.Add($"the format of the glyph index set to {value}");
                break;
            }
            default:
            {
                int value = (int)Extreme(random, 70000) & 0xFFFF;
                W16(file, maxp.Offset + 4, value);
                done.Add($"the number of glyphs set to {value}");
                break;
            }
        }
    }

    /// <summary>Damage to the character map: ranges that cover everything, many times over, and counts beyond the table.</summary>
    private static void DamageCharacterMap(byte[] file, List<Table> tables, Random random, List<string> done)
    {
        if (tables.FirstOrDefault(t => t.Tag == "cmap") is not { } cmap) return;
        int maps = Math.Min(U16(file, cmap.Offset + 2), 16);
        if (maps == 0) return;
        int record = cmap.Offset + 4 + 8 * random.Next(maps);
        long sub = cmap.Offset + U32(file, record + 4);
        if (sub + 16 > file.Length) return;
        int format = U16(file, (int)sub);
        switch (random.Next(5))
        {
            case 0:
            {
                uint value = Extreme(random, cmap.Length);
                W32(file, record + 4, value);
                done.Add($"the place of a character map set to {value}");
                break;
            }
            case 1 when format == 4:
            {
                int value = (int)Extreme(random, cmap.Length) & 0xFFFF;
                W16(file, (int)sub + 6, value);
                done.Add($"the number of character ranges set to {value}");
                break;
            }
            case 2 when format == 4:
            {
                // Every range covers every character: the end codes are all 0xFFFF and the start codes all 0.
                int twice = U16(file, (int)sub + 6);
                for (int i = 0; i < twice; i += 2)
                {
                    W16(file, (int)sub + 14 + i, 0xFFFF);
                    W16(file, (int)sub + 16 + twice + i, 0);
                }
                done.Add("every character range made to cover every character");
                break;
            }
            case 1 when format == 12:
            {
                uint value = Extreme(random, cmap.Length);
                W32(file, (int)sub + 12, value);
                done.Add($"the number of character groups set to {value}");
                break;
            }
            case 2 when format == 12:
            {
                long groups = Math.Min(U32(file, (int)sub + 12), 100000);
                for (long g = 0; g < groups; g++)
                {
                    W32(file, (int)(sub + 16 + g * 12), 0);
                    W32(file, (int)(sub + 20 + g * 12), random.Next(2) == 0 ? 0x10FFFF : 0xFFFFFFFF);
                }
                done.Add("every character group made to cover every character");
                break;
            }
            case 3:
            {
                // The map is said to be of the other format.
                W16(file, (int)sub, format == 4 ? 12 : 4);
                done.Add($"a character map of format {format} said to be of the other format");
                break;
            }
            default:
            {
                int at = (int)sub + (random.Next(64) & ~1);
                int value = (int)Extreme(random, cmap.Length) & 0xFFFF;
                W16(file, at, value);
                done.Add($"a number in the header of a character map set to {value}");
                break;
            }
        }
    }

    /// <summary>Damage to the chunks of a PNG file: their order, their number, their lengths, and what the header and the data say.</summary>
    private static byte[] DamagePng(byte[] file, Random random, List<string> done)
    {
        var chunks = Chunks(file);
        if (chunks.Count < 2) return DamageBytes(file, random, done);
        int Index(string type)
        {
            for (int i = 0; i < chunks.Count; i++)
                if (chunks[i].Type == type) return i;
            return -1;
        }

        switch (random.Next(13))
        {
            case 0:
            {
                // The chunks in another order.
                if (random.Next(2) == 0)
                {
                    for (int i = chunks.Count - 1; i > 0; i--)
                    {
                        int j = random.Next(i + 1);
                        (chunks[i], chunks[j]) = (chunks[j], chunks[i]);
                    }
                    done.Add("the chunks shuffled");
                }
                else
                {
                    int a = random.Next(chunks.Count), b = random.Next(chunks.Count);
                    (chunks[a], chunks[b]) = (chunks[b], chunks[a]);
                    done.Add($"chunks {a} ({chunks[b].Type}) and {b} ({chunks[a].Type}) exchanged");
                }
                break;
            }
            case 1:
            {
                int at = random.Next(chunks.Count);
                chunks.Insert(random.Next(chunks.Count + 1), chunks[at]);
                done.Add($"the {chunks[at].Type} chunk there twice");
                break;
            }
            case 2:
            {
                int at = random.Next(chunks.Count);
                done.Add($"the {chunks[at].Type} chunk taken out");
                chunks.RemoveAt(at);
                break;
            }
            case 3:
            {
                // A chunk that lies about its length. The file is put together first, then the length is changed.
                int at = random.Next(chunks.Count), position = 8;
                for (int i = 0; i < at; i++) position += 12 + chunks[i].Data.Length;
                byte[] whole = Png(chunks);
                uint value = random.Next(3) == 0 ? (uint)Math.Max(0, chunks[at].Data.Length + random.Next(-3, 4)) : Extreme(random, whole.Length);
                W32(whole, position, value);
                done.Add($"the length of the {chunks[at].Type} chunk said to be {value}");
                return whole;
            }
            case 4:
            {
                // The compressed data in many tiny chunks, or among many empty ones.
                int at = Index("IDAT");
                if (at < 0) break;
                byte[] data = chunks[at].Data;
                chunks.RemoveAt(at);
                int size = random.Next(1, 4), count = 0;
                for (int from = 0; from < data.Length && count < 4000; from += size, count++)
                {
                    bool last = count == 3999;
                    chunks.Insert(at + count, ("IDAT", data.AsSpan(from, last ? data.Length - from : Math.Min(size, data.Length - from)).ToArray()));
                }
                if (random.Next(2) == 0)
                    for (int i = 0; i < 2000; i++) chunks.Insert(1 + random.Next(chunks.Count - 1), (random.Next(2) == 0 ? "IDAT" : "zzZz", Array.Empty<byte>()));
                done.Add($"the compressed data in {count} chunks");
                break;
            }
            case 5:
            {
                // What the header says: the size of the picture, or one of its other bytes.
                int at = Index("IHDR");
                if (at < 0 || chunks[at].Data.Length < 13) break;
                byte[] header = (byte[])chunks[at].Data.Clone();
                if (random.Next(2) == 0)
                {
                    uint value = random.Next(3) switch { 0 => (uint)random.Next(1, 3000), 1 => new uint[] { 60000, 999_999, 1_000_000, 1_000_001, 15812, 22361 }[random.Next(6)], _ => Extreme(random, file.Length) };
                    int field = random.Next(3);
                    if (field != 1) W32(header, 0, value);
                    if (field != 0) W32(header, 4, value);
                    done.Add($"the header's {(field == 0 ? "width" : field == 1 ? "height" : "width and height")} set to {value}");
                }
                else
                {
                    int field = 8 + random.Next(5);
                    byte value = random.Next(2) == 0 ? (byte)random.Next(256) : new byte[] { 0, 1, 2, 3, 4, 6, 8, 16 }[random.Next(8)];
                    header[field] = value;
                    done.Add($"byte {field} of the header set to {value}");
                }
                chunks[at] = ("IHDR", header);
                break;
            }
            case 6:
            {
                // The palette or the transparency: cut short, made longer, or made anew.
                int at = Index(random.Next(2) == 0 ? "PLTE" : "tRNS");
                if (at < 0)
                {
                    var made = new byte[random.Next(0, 800)];
                    random.NextBytes(made);
                    chunks.Insert(1, (random.Next(2) == 0 ? "PLTE" : "tRNS", made));
                    done.Add($"a {chunks[1].Type} chunk of {made.Length} bytes put in");
                    break;
                }
                var data = new byte[random.Next(0, chunks[at].Data.Length + 20)];
                random.NextBytes(data);
                chunks[at].Data.AsSpan(0, Math.Min(data.Length, chunks[at].Data.Length)).CopyTo(data);
                done.Add($"the {chunks[at].Type} chunk made {data.Length} bytes long");
                chunks[at] = (chunks[at].Type, data);
                break;
            }
            case 7:
            {
                // The compressed data replaced by data that expands to nothing but zeros: a little, or far more
                // than the picture has, and with it sometimes a header that claims a larger picture.
                int at = Index("IDAT"), header = Index("IHDR");
                if (at < 0) break;
                long zeros = random.Next(3) switch { 0 => random.Next(0, 5000), 1 => random.Next(5000, 400_000), _ => random.Next(400_000, 6_000_000) };
                chunks[at] = ("IDAT", ZlibOfZeros(zeros));
                if (header >= 0 && chunks[header].Data.Length >= 13 && random.Next(2) == 0)
                {
                    byte[] claims = (byte[])chunks[header].Data.Clone();
                    W32(claims, 0, (uint)random.Next(1, 1500));
                    W32(claims, 4, (uint)random.Next(1, 1500));
                    chunks[header] = ("IHDR", claims);
                }
                done.Add($"the compressed data replaced by {zeros} zeros");
                break;
            }
            case 8:
            {
                // Bytes inside the compressed data changed, or its end cut off.
                int at = Index("IDAT");
                if (at < 0 || chunks[at].Data.Length == 0) break;
                byte[] data = (byte[])chunks[at].Data.Clone();
                if (random.Next(3) == 0)
                {
                    data = data[..random.Next(data.Length)];
                    done.Add($"the compressed data cut off after {data.Length} bytes");
                }
                else
                {
                    int count = random.Next(1, 4);
                    for (int i = 0; i < count; i++) data[random.Next(random.Next(2) == 0 ? Math.Min(4, data.Length) : data.Length)] ^= (byte)(1 << random.Next(8));
                    done.Add($"{count} bits of the compressed data flipped");
                }
                chunks[at] = ("IDAT", data);
                break;
            }
            case 9:
            {
                int at = random.Next(chunks.Count);
                string type = new[] { "IHDR", "PLTE", "tRNS", "IDAT", "IEND", "zzZz" }[random.Next(6)];
                done.Add($"the {chunks[at].Type} chunk called {type}");
                chunks[at] = (type, chunks[at].Data);
                break;
            }
            case 10:
            {
                // The header cut short.
                int at = Index("IHDR");
                if (at < 0) break;
                chunks[at] = ("IHDR", chunks[at].Data[..random.Next(Math.Min(13, chunks[at].Data.Length + 1))]);
                done.Add($"the header made {chunks[at].Data.Length} bytes long");
                break;
            }
            case 11:
            {
                // The two bytes that the compressed data starts with say something else, with the check they
                // hold right or wrong: another method, another window, or that a dictionary is needed.
                int at = Index("IDAT");
                if (at < 0 || chunks[at].Data.Length < 2) break;
                byte[] data = (byte[])chunks[at].Data.Clone();
                int method = random.Next(4) == 0 ? random.Next(256) : 0x08 | random.Next(8) << 4;
                int flags = random.Next(8) << 5;
                if (random.Next(4) == 0) flags |= random.Next(32);
                else flags += (31 - ((method << 8 | flags) % 31)) % 31;
                (data[0], data[1]) = ((byte)method, (byte)flags);
                chunks[at] = ("IDAT", data);
                done.Add($"the compressed data made to start with the bytes {method:X2} {flags:X2}");
                break;
            }
            default:
            {
                // The file ends in the middle of a chunk.
                byte[] whole = Png(chunks);
                int length = random.Next(8, whole.Length);
                done.Add($"cut off after {length} bytes");
                return whole[..length];
            }
        }
        return Png(chunks);
    }

    /// <summary>Damage to the parts of a JPEG file that are read: the lengths of its segments, and the size and the orientation it gives.</summary>
    private static byte[] DamageJpeg(byte[] file, Random random, List<string> done)
    {
        // The segments up to the picture data: where each starts, and its marker.
        var segments = new List<(int At, int Marker)>();
        int p = 2;
        while (p + 4 <= file.Length && file[p] == 0xFF && segments.Count < 64)
        {
            int marker = file[p + 1];
            segments.Add((p, marker));
            if (marker == 0xDA) break;
            p += 2 + U16(file, p + 2);
        }
        if (segments.Count == 0) return DamageBytes(file, random, done);
        var frame = segments.FirstOrDefault(s => s.Marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC));
        var exif = segments.FirstOrDefault(s => s.Marker == 0xE1);

        switch (random.Next(7))
        {
            case 5 when frame.At > 0 && frame.At + 4 < file.Length:   // not where the file was cut off there
            {
                // The kind of the picture, of which a PDF holds three of thirteen, and the bits of a sample.
                if (random.Next(2) == 0)
                {
                    int kind = new[] { 0xC0, 0xC1, 0xC2, 0xC3, 0xC5, 0xC6, 0xC7, 0xC9, 0xCA, 0xCB, 0xCD, 0xCE, 0xCF }[random.Next(13)];
                    file[frame.At + 1] = (byte)kind;
                    done.Add($"the picture said to be of the kind {kind:X2}");
                }
                else
                {
                    int bits = random.Next(3) == 0 ? 12 : random.Next(256);
                    file[frame.At + 4] = (byte)bits;
                    done.Add($"the samples said to be of {bits} bits");
                }
                break;
            }
            case 0:
            {
                var (at, marker) = segments[random.Next(segments.Count)];
                int value = random.Next(3) == 0 ? random.Next(0, 20) : (int)Extreme(random, file.Length) & 0xFFFF;
                W16(file, at + 2, value);
                done.Add($"the length of segment {marker:X2} set to {value}");
                break;
            }
            case 1 when frame.At > 0:
            {
                int value = random.Next(2) == 0 ? (int)Extreme(random, file.Length) & 0xFFFF : random.Next(1, 70000) & 0xFFFF;
                int field = random.Next(3);
                if (field != 1) W16(file, frame.At + 5, value);
                if (field != 0) W16(file, frame.At + 7, value);
                done.Add($"the picture's {(field == 0 ? "height" : field == 1 ? "width" : "width and height")} set to {value}");
                break;
            }
            case 2 when frame.At > 0:
            {
                byte value = random.Next(2) == 0 ? (byte)random.Next(256) : (byte)random.Next(0, 6);
                file[Math.Min(file.Length - 1, frame.At + 9)] = value;
                done.Add($"the number of colour components set to {value}");
                break;
            }
            case 3 when exif.At > 0:
            {
                int length = U16(file, exif.At + 2), at = exif.At + 4 + (random.Next(Math.Max(2, Math.Min(length, 80))) & ~1);
                uint value = Extreme(random, length);
                if (random.Next(2) == 0) W16(file, at, (int)value); else W32(file, at, value);
                done.Add($"a number of the orientation data at {at} set to {value}");
                break;
            }
            case 4:
            {
                int length = random.Next(2, Math.Min(file.Length, segments[^1].At + 20));
                done.Add($"cut off after {length} bytes");
                return file[..length];
            }
            default:
            {
                var (at, marker) = segments[random.Next(segments.Count)];
                byte value = random.Next(2) == 0 ? (byte)random.Next(0xC0, 0x100) : (byte)random.Next(256);
                file[at + 1] = value;
                done.Add($"segment {marker:X2} called {value:X2}");
                break;
            }
        }
        return file;
    }

    // ---------------------------------------------------------------- use

    /// <summary>Text with pairs that fonts kern, letters with accents (glyphs made of other glyphs), and characters most fonts lack.</summary>
    private const string Text = "AVATAR Wave To Yo LT \u00E9\u0416\u4E2D fi \u00C5\u00F1\u00FC\u01FA";

    private static Exception? Thrown(Action action)
    {
        try { action(); return null; }
        catch (Exception e) { return e; }
    }

    private static string Said(Exception e) => $"{e.GetType().Name}: {e.Message}";

    /// <summary>
    /// Uses a font file the way an application does: registers it, loads it, measures and draws text with it,
    /// lays a document out with it and saves. Returns what was wrong with how the library took it, or null.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Refusing the file with <see cref="PdfNotSupportedException"/>, when it is registered or loaded, is as
    /// documented, and so is <see cref="InvalidOperationException"/> for a collection whose fonts share a name.
    /// </para>
    /// <para>
    /// Wrong is: any other exception; any exception at all once the font is loaded; and a font that is
    /// registered and then cannot be loaded.
    /// </para>
    /// </remarks>
    /// <param name="accepted">True when the font was loaded or registered.</param>
    public static string? UseFont(byte[] file, out bool accepted)
    {
        accepted = false;
        var fonts = new PdfFontCollection();
        var registering = Thrown(() => fonts.AddBytes(file, "damaged"));
        if (registering is not (null or PdfNotSupportedException or InvalidOperationException)) return $"registering threw {Said(registering)}";

        PdfFontFace? face = null;
        var loading = Thrown(() => face = PdfFontFace.FromBytes(file));
        if (loading is not (null or PdfNotSupportedException)) return $"loading threw {Said(loading)}";
        if (registering is null && loading is not null) return $"the font was registered, and loading it threw {Said(loading)}";

        if (face is not null)
        {
            accepted = true;
            if (Thrown(() => Use(face, new PdfFontFamily(face))) is { } e) return $"the font loaded, and using it threw {Said(e)}";
        }
        if (registering is null)
        {
            accepted = true;
            var using_ = Thrown(() =>
            {
                foreach (string name in fonts.FamilyNames.Take(3))
                {
                    var family = fonts.GetFamily(name);
                    Use(family.Regular, family);
                    _ = family.BoldItalic.Name;
                }
            });
            if (using_ is not null) return $"the font was registered, and using it threw {Said(using_)}";
        }
        return null;
    }

    private static void Use(PdfFontFace face, PdfFontFamily family)
    {
        _ = face.Name; _ = face.FamilyName; _ = face.Ascent + face.Descent + face.LineHeightFactor;
        var font = new PdfFont(face, 11);
        _ = font.MeasureWidth(Text);
        _ = new PdfFont(face.WithKerning(false), 11).MeasureWidth(Text);
        var drawn = new PdfDocument();
        drawn.AddPage().Graphics.DrawString(Text, font, PdfColor.Black, 20, 40);
        _ = drawn.ToArray();
        var laidOut = new Document { Font = family };
        laidOut.AddSection().AddParagraph("Kerned Text: AV To Wa Yo LT ").AddBold("bold").AddItalic(" italic \u00E9\u00C5");
        _ = laidOut.Render().ToArray();
    }

    /// <summary>
    /// Uses an image file the way an application does: loads it, draws it, puts it into a laid-out document, and
    /// saves both. Returns what was wrong with how the library took it, or null. Refusing the file with
    /// <see cref="PdfNotSupportedException"/> is as documented; any other exception is wrong, and so is any
    /// exception once the image is loaded.
    /// </summary>
    public static string? UseImage(byte[] file, out bool accepted)
    {
        accepted = false;
        PdfImage? image = null;
        var loading = Thrown(() => image = PdfImage.FromBytes(file));
        if (loading is not (null or PdfNotSupportedException)) return $"loading threw {Said(loading)}";
        if (image is null) return null;
        accepted = true;
        var using_ = Thrown(() =>
        {
            _ = image.PixelWidth + image.PixelHeight;
            var drawn = new PdfDocument();
            drawn.AddPage().Graphics.DrawImage(image, 10, 10, 100);
            drawn.MaxImageResolution = 72;
            _ = drawn.ToArray();
            var laidOut = new Document();
            laidOut.AddSection().AddImage(image, 100);
            _ = laidOut.Render().ToArray();
            _ = laidOut.ToRtf();
            // Made smaller as well, also where it is too small a file for PdfDocument.MaxImageResolution. A photo that cannot be read stays as it is.
            if (image.HasSamplesToAverage)
                try { _ = image.CreateSmaller(Math.Max(1, image.StoredWidth * 2 / 3), Math.Max(1, image.StoredHeight * 2 / 3), new NuxPdf.Imaging.Shrinking.JpegMemory()); }
                catch (NuxPdf.Imaging.Shrinking.JpegNotReadException) { }
        });
        return using_ is null ? null : $"the image loaded, and using it threw {Said(using_)}";
    }

    // ---------------------------------------------------------------- many cases

    /// <summary>A good file that damaged ones are made from.</summary>
    public sealed record Source(string Name, Kind Kind, byte[] File);

    /// <summary>What a run of many damaged files found.</summary>
    public sealed class Report
    {
        public int Cases, FontCases, ImageCases, Accepted, Refused;
        /// <summary>Every case the library took wrongly: its number, the damage, and what happened.</summary>
        public List<string> Wrong = new();
        /// <summary>The time of the slowest case, run again on its own after the others: see <see cref="Run"/>.</summary>
        public double SlowestMilliseconds;
        public string Slowest = "";
        /// <summary>The longest time any case took while the others ran beside it.</summary>
        public double SlowestWhileBusyMilliseconds;
        public long LargestAllocation;
        public string Largest = "";

        public override string ToString() =>
            $"{Cases} cases ({FontCases} fonts, {ImageCases} images): {Accepted} accepted, {Refused} refused as documented, {Wrong.Count} wrong.\n" +
            $"Slowest: {SlowestMilliseconds:F0} ms run again on its own ({SlowestWhileBusyMilliseconds:F0} ms was the longest while the others ran), {Slowest}\n" +
            $"Largest allocation: {LargestAllocation:N0} bytes, {Largest}" +
            (Wrong.Count == 0 ? "" : "\n" + string.Join("\n", Wrong.Take(40)));
    }

    /// <summary>
    /// The files damaged ones are made from: the test fonts (a collection, a small font, one with PostScript
    /// outlines, two large ones with both kinds of kerning), the test images, and pictures of every kind PNG has.
    /// Small files come up more often than large ones, because a case with a small file takes less time.
    /// </summary>
    public static List<Source> Sources(Func<string, byte[]> asset)
    {
        var sources = new List<Source>();
        void Add(string name, Kind kind, byte[] file, int times = 1)
        {
            for (int i = 0; i < times; i++) sources.Add(new Source(name, kind, file));
        }
        byte[] collection = asset("DejaVuSubset.ttc");
        Add("DejaVuSubset.ttc", Kind.Font, collection, 6);
        Add("small font", Kind.Font, FontOfCollection(collection, 0), 6);
        Add("lmroman10-regular.otf", Kind.Font, asset("lmroman10-regular.otf"), 4);
        Add("DejaVuSans-Bold.ttf", Kind.Font, asset("DejaVuSans-Bold.ttf"), 3);
        Add("DejaVuSans.ttf", Kind.Font, asset("DejaVuSans.ttf"), 1);
        foreach (string png in new[] { "logo.png", "logo-gray.png", "logo-palette.png", "graykey-13x9.png", "pal4-13x9.png", "i-pal4-13x9.png", "rgba8-33x17.png", "i-rgba8-33x17.png", "rgb16-13x9.png" })
            Add(png, Kind.Png, asset(png));
        var random = new Random(28);
        for (int i = 0; i < 7; i++)
        {
            var picture = RandomPicture(random);
            Add($"made picture {i} ({picture.Width}x{picture.Height}, colour type {picture.ColorType}, {picture.BitDepth} bits{(picture.Interlaced ? ", interlaced" : "")})", Kind.Png, Png(picture, random));
        }
        foreach (string jpeg in new[] { "photo.jpg", "jpg-orient1.jpg", "jpg-orient6.jpg" }) Add(jpeg, Kind.Jpeg, asset(jpeg));
        return sources;
    }

    /// <summary>One font of a collection file as a file of its own.</summary>
    private static byte[] FontOfCollection(byte[] collection, int index)
    {
        var tables = Tables(collection, index);
        int directory = tables[0].Record - 12;
        using var file = new MemoryStream();
        file.Write(collection, directory, 12 + 16 * tables.Count);
        var places = new List<int>();
        foreach (var table in tables)
        {
            places.Add((int)file.Length);
            file.Write(collection, table.Offset, table.Length);
            while (file.Length % 4 != 0) file.WriteByte(0);
        }
        byte[] font = file.ToArray();
        for (int i = 0; i < tables.Count; i++) W32(font, 12 + 16 * i + 8, (uint)places[i]);
        return font;
    }

    /// <summary>
    /// Makes <paramref name="cases"/> damaged files and uses each. Case <c>i</c> of seed <c>s</c> is the same
    /// file every time, on every machine, and whatever the number of threads.
    /// </summary>
    /// <param name="threads">
    /// How many cases are run at the same time. A time that is measured while other cases run says little: a
    /// pause for the garbage of another thread is in it. So the cases that took longest are run once more when
    /// the others are done, one after another, and the slowest of those is the slowest case of the report.
    /// </param>
    public static Report Run(List<Source> sources, int cases, int seed, int threads = 1, int first = 0)
    {
        const int runAgain = 25;
        var report = new Report();
        var gate = new object();
        var longest = new PriorityQueue<int, double>();   // the cases that took longest; the quickest of them comes out first
        Parallel.For(first, first + cases, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
        {
            var (name, wrong, accepted, kind, milliseconds, allocated) = RunCase(sources, seed, i);
            lock (gate)
            {
                report.Cases++;
                if (kind == Kind.Font) report.FontCases++; else report.ImageCases++;
                if (wrong is not null) report.Wrong.Add($"case {i} of seed {seed}, {name}: {wrong}");
                else if (accepted) report.Accepted++;
                else report.Refused++;
                report.SlowestWhileBusyMilliseconds = Math.Max(report.SlowestWhileBusyMilliseconds, milliseconds);
                longest.Enqueue(i, milliseconds);
                if (longest.Count > runAgain) longest.Dequeue();
                if (allocated > report.LargestAllocation) (report.LargestAllocation, report.Largest) = (allocated, $"case {i}, {name}");
            }
        });
        while (longest.TryDequeue(out int i, out _))
        {
            var (name, _, _, _, milliseconds, _) = RunCase(sources, seed, i);
            if (milliseconds > report.SlowestMilliseconds) (report.SlowestMilliseconds, report.Slowest) = (milliseconds, $"case {i}, {name}");
        }
        report.Wrong.Sort(StringComparer.Ordinal);
        return report;
    }

    /// <summary>One case: the file it is made from and its damage, what was wrong (or null), and what it cost.</summary>
    public static (string Name, string? Wrong, bool Accepted, Kind Kind, double Milliseconds, long Allocated) RunCase(List<Source> sources, int seed, int i)
    {
        var random = new Random(unchecked(seed * 1_000_003 + i));
        var source = sources[random.Next(sources.Count)];
        byte[] file = Damage(source.File, source.Kind, random, out string what);
        long before = GC.GetAllocatedBytesForCurrentThread();
        double started = ThreadCpu.Seconds();
        bool accepted;
        string? wrong = source.Kind == Kind.Font ? UseFont(file, out accepted) : UseImage(file, out accepted);
        return ($"{source.Name}: {what}", wrong, accepted, source.Kind, (ThreadCpu.Seconds() - started) * 1000, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>The damaged file of one case, to look at.</summary>
    public static byte[] FileOfCase(List<Source> sources, int seed, int i, out string what)
    {
        var random = new Random(unchecked(seed * 1_000_003 + i));
        var source = sources[random.Next(sources.Count)];
        return Damage(source.File, source.Kind, random, out what);
    }
}

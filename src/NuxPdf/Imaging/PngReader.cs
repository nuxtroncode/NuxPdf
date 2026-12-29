using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace NuxPdf.Imaging;

/// <summary>
/// Reads a PNG image and turns it into what a PDF holds: its pixels as grey or RGB samples, compressed,
/// and its transparency as a second, grey image.
/// </summary>
/// <remarks>
/// <para>
/// A grey picture of 1 to 8 bits or an RGB picture of 8 bits that is not interlaced goes into the PDF with its
/// own compressed data, which a PDF can hold as it is (the PNG predictor of its Flate filter), after one pass
/// that checks it (NUXPDF-68): the checksum of every data chunk, a filter of 0 to 4 before every row, exactly
/// the bytes the picture has, and nothing after the end of the compressed data. That pass holds one piece of
/// the picture, so such a picture costs what its file is long, not what it expands to. A small picture, one whose
/// file is a small part of it, or one whose first rows compress here to clearly less than they take in the file, is
/// compressed here without its filters, and the shorter data is kept (<see cref="BoundedUpTo"/>). A file that says it was
/// compressed quickly gets a second trial, against what the file took for the same rows (<see cref="Places"/>,
/// NUXPDF-115). Where that is
/// known before the pass, or a part of the way through it, the picture is read as it was before NUXPDF-68, and its
/// data looked at on the way, or afterwards if it is the shorter: it is not expanded twice to begin with (NUXPDF-99). Data
/// that is not in order is read as it was before, at what that costs, and so is every other kind of picture,
/// as the next paragraphs say. A picture with a palette that has no opacities is read so too, its data checked
/// in the same pass, and keeps its own data afterwards where that is in order and takes less room
/// (<see cref="IndexedFrom"/>).
/// </para>
/// <para>
/// The image is read a row at a time. A row is taken out of the compressed data, turned into samples, and
/// handed to the compressor of the result; then the next row is read into the same memory. So reading takes
/// the memory of a few rows and of the compressed result, whatever the size of the picture; and the result
/// is held so that it never takes more than one and a quarter times what it can come to, which is the
/// samples themselves for a picture that does not compress (<see cref="CompressedBytes"/>). An interlaced
/// image, whose rows are stored in seven passes one after another, is read by seven readers of the same
/// compressed data, one for each pass, so that the rows can still be put together one at a time.
/// </para>
/// <para>
/// Every sample is compressed once at a quick level (<see cref="QuickLevel"/>), and a second time, more
/// thoroughly, only when the first pass has shown that the samples compress well (<see cref="LevelOfSecondPass"/>);
/// the picture is then decoded twice. That is because a compressor at its thorough level can be made to take
/// fifteen times as long as on noise, on rows in which nothing repeats; and such rows do not compress, so a
/// picture can hold only a part of them and still be compressed again. Samples of one piece or fewer are
/// compressed once, thoroughly (<see cref="SmallUpTo"/>). Colours that are not compressed again so, of a picture with a
/// transparency channel or 16 bits a sample, are compressed once more with the filters the file gave its rows where a
/// trial says that gains, and the shorter data is kept (<see cref="RefilterTrialPart"/>, NUXPDF-123). Nothing but the
/// file and the compressor of .NET decides any of this, so the same file gives the same bytes with the same .NET build.
/// </para>
/// <para>
/// What the header claims is checked before anything is read or made: against the limits of the caller,
/// against the fixed limits below, and against the length of the compressed data, which cannot expand to more
/// than <see cref="MostExpansion"/> times its own length. The compressed data is never asked for more bytes
/// than the header says the picture has, so data that would expand without end is not expanded.
/// </para>
/// </remarks>
internal static class PngReader
{
    /// <summary>
    /// No side of an image may be longer than this many pixels. Two rows of an image are held while it is
    /// read, and this is what bounds them: at most 8 bytes a pixel, so 8 MB a row. No program shows a picture
    /// with a longer side; the library most programs read PNG with has the same limit unless it is raised.
    /// </summary>
    internal const int MostPixelsOnASide = 1_000_000;

    /// <summary>
    /// The pixels of one image, decoded, may not be more bytes than this, whatever the limits of the caller:
    /// the image is one object of a PDF, and NuxPdf holds an object in one array.
    /// </summary>
    internal const long MostBytesOfPixels = 2_000_000_000;

    /// <summary>
    /// How many times its own length compressed data can expand to at most. The format (deflate) cannot say
    /// "258 bytes" in less than two bits.
    /// </summary>
    internal const int MostExpansion = 1032;

    /// <summary>How much is read from the compressed data, and written to the compressors, in one piece.</summary>
    private const int PieceLength = 1 << 16;

    /// <summary>
    /// A picture that can go into the PDF with its own data, and whose rows as they are stored are no more bytes
    /// than this, may still be decoded and compressed here, which is what costs, to see whether that is shorter:
    /// when its rows are no more than <see cref="SampleLength"/>, when its file is at most one part in
    /// <see cref="OwnPart"/> of them, or when its first rows say so. Beyond it the file's own data is taken, unless the first rows say otherwise
    /// and the file is long enough to have paid for it (<see cref="RowsForAByteOfFile"/>). Only the bytes of the
    /// file and what the compressor of .NET makes of them decide, never a clock, so the same file gives the same
    /// PDF with the same .NET build.
    /// </summary>
    internal const long BoundedUpTo = 16 << 20;

    /// <summary>See <see cref="BoundedUpTo"/>.</summary>
    internal const int OwnPart = 8;

    /// <summary>
    /// A picture of more than <see cref="BoundedUpTo"/> is compressed here only when its first rows say that its
    /// file compressed it poorly and its rows are at most this many times its compressed data: who sends a file
    /// buys at most this many bytes of compressing for each byte sent (<see cref="RowsForAByteOfQuickFile"/> with a file that
    /// says it was compressed quickly). The shorter data is kept, as for a smaller picture.
    /// </summary>
    internal const int RowsForAByteOfFile = 32;

    /// <summary>
    /// Whole rows of a picture, up to this many bytes, a third each from its start, its middle and its end, are
    /// compressed here without their filters in the checking pass: of a picture within <see cref="BoundedUpTo"/> whose file is more than one part in
    /// <see cref="OwnPart"/> of it and whose rows are more than this (a smaller one is compressed here whole at once), and of a larger one within <see cref="RowsForAByteOfFile"/>. When that comes
    /// to less than <see cref="SampleWinsAtTenths"/> tenths of what the file takes for as many rows, the file
    /// was compressed poorly (not at all, or at a quick level), and the whole picture is compressed here. A photo,
    /// which its filters serve well, stays as it is.
    /// </summary>
    internal const int SampleLength = 256 << 10;

    /// <summary>See <see cref="SampleLength"/>.</summary>
    internal const int SampleWinsAtTenths = 9;

    /// <summary>
    /// Compressed data says in its second byte how hard its compressor tried, and a file that says "quickly" (the two
    /// settings below the usual one, which is also what a file says that is not compressed at all) gets a second trial in the
    /// checking pass (NUXPDF-115). Rows are taken at this many places, <see cref="SampleLength"/> bytes in all and one row a
    /// place at least: the first rows after the first place of the first trial, and the rows that are reached when the file's
    /// data is used up to a quarter, a half and three quarters, so that the places lie where the file's bytes are and not in the margins of a page. How many bytes of the
    /// file those rows took is counted, and they are compressed here: when that comes to less than
    /// <see cref="SampleWinsAtTenths"/> tenths of what the file took for the same rows, the whole picture is compressed
    /// here. A row longer than a quarter of <see cref="SampleLength"/> leaves fewer places, and one longer than all of it none.
    /// </summary>
    /// <remarks>
    /// A file that says "usual" or "best" is read step for step as it was before, at the cost of before. The first trial
    /// compares its rows with the file's average, which misleads where a picture is not alike all over, such as a page with
    /// margins; it is kept as it is, so that no picture that it finds is missed.
    /// </remarks>
    internal const int Places = 4;

    /// <summary>
    /// What <see cref="RowsForAByteOfFile"/> is for a file that says it was compressed quickly, in the second trial. A page of
    /// text is some 30 to 60 times its data when it is compressed at a quick setting. It is no more than a picture of any
    /// other kind gets, with a transparency channel for one: that is compressed here whatever its file is long.
    /// </summary>
    internal const int RowsForAByteOfQuickFile = 128;

    /// <summary>
    /// A picture with a transparency channel or 16 bits a sample, whose colours are made here, has them compressed a
    /// second way where that can gain (NUXPDF-123): each row of colours filtered as the file filtered that row, which a PDF
    /// holds as it holds a file's own rows. That is done when the picture is not interlaced, its colours are more than
    /// <see cref="SmallUpTo"/>, the first pass did not bring them to <see cref="CloserUpToEighths"/> eighths, so that they
    /// are not compressed again as they are, and a trial says so. The trial is on rows from <see cref="Places"/> places,
    /// taken in the first pass where the file's data is: one part in this many of the colours, and
    /// <see cref="SampleLength"/> bytes at most, compressed both ways. The colours are filtered when that comes to less
    /// than <see cref="SampleWinsAtTenths"/> tenths, and the filtered rows are kept when they are the shorter.
    /// </summary>
    /// <remarks>
    /// What the first pass made is held meanwhile, so that it is there when the trial was wrong. The filtered rows may
    /// take the room that this leaves of what a picture may hold, and no more than would make them the shorter: the pass
    /// is given up when they pass that. So no picture is compressed more than twice, and none holds more than before.
    /// </remarks>
    internal const int RefilterTrialPart = 16;

    /// <summary>
    /// The filtered rows of any picture may take this many bytes while what the first pass made is still held
    /// (<see cref="RefilterTrialPart"/>), also where one and a quarter times the decoded picture does not leave them: 8 MB.
    /// Without it a picture of up to a megapixel or two has no room for them beside the pieces it works in, and a larger
    /// one with an opacity that does not compress has none either. So loading a picture with a transparency channel or
    /// 16 bits a sample may hold up to this much more than one and a quarter times its decoded size. At the default limits
    /// that changes nothing: a picture as large as they allow has at least this much room in any case.
    /// </summary>
    internal const int FilteredMayTake = 8 << 20;

    /// <summary>
    /// A picture whose rows are compressed here keeps its file's own data when that is shorter by more than this. To say
    /// how the rows of that data are filtered takes 72 to 78 characters in the PDF. So with what is chosen the PDF is never
    /// larger than with the file's own data, and at most 14 bytes larger than with what is compressed here. (It is a multiple
    /// of 16, to which a file protected with AES fills up both, so that this holds there too.)
    /// </summary>
    internal const int PredictorTakes = 64;

    /// <summary>
    /// The most bytes a picture held with its palette takes in its PDF object beyond its data and six characters for
    /// each colour, compared with one that is held as RGB samples. In a file that is not protected 96: "[/Indexed ",
    /// " 255 ", "&lt;&gt;" and "]" around the same /DeviceRGB are 18, and " /DecodeParms &lt;&lt;/Predictor 15 /Colors 1
    /// /BitsPerComponent 8 /Columns 1000000&gt;&gt;" is 78, with the widest picture there is. In a file protected with
    /// AES 64 more: the string of the colours gets 16 bytes in front and 1 to 16 behind, two characters each. (RC4
    /// changes no length.)
    /// </summary>
    /// <remarks>
    /// AES also fills the data up to a multiple of 16 bytes, so data that is shorter by some bytes saves only the
    /// multiple of 16 below that. That needs no more: 6 characters a colour and 32 for the 16 bytes in front come, with the
    /// 2 to 32 characters the string is filled up with, to a multiple of 32, and 96 is one of 16. So the
    /// sum is a multiple of 16 itself, and data that is shorter by more than it saves that much at least.
    /// </remarks>
    internal const int IndexedTakes = 18 + 78 + 64;

    /// <summary>
    /// A picture with a palette that is read as it was before NUXPDF-68 keeps its own data afterwards only when its
    /// rows as they are stored are this many bytes at least. What that adds is a palette and a look at every byte of
    /// the rows and of the file; for a smaller picture there is little to gain. Its samples as colours have to be more
    /// than <see cref="SmallUpTo"/> besides, which leaves out pictures of 8 bits of up to 147 pixels a side: those
    /// are compressed once and not twice, so reading them costs half as much and what is added weighs twice.
    /// </summary>
    internal const int IndexedFrom = 16 << 10;

    /// <summary>
    /// A picture with a palette is held with it only when a row of it is this many bytes at least, and
    /// <see cref="IndexedWidthFrom"/> pixels: what is looked at once for every row was a quarter of what reading a flat
    /// picture of one pixel a row cost before.
    /// </summary>
    internal const int IndexedRowFrom = 32;

    /// <summary>See <see cref="IndexedRowFrom"/>.</summary>
    internal const int IndexedWidthFrom = 64;

    /// <summary>
    /// And only when its data chunks, but for one, are this many bytes at least on average. Programs write chunks of
    /// thousands of bytes. What each chunk adds, its checksum and a step of the search for the sum, showed most in data
    /// that is not compressed: there chunks of 33 to 40 bytes cost 7 to 12 % of what reading the picture did. The data of a
    /// grey or colour picture in smaller chunks is put together before it is checked.
    /// </summary>
    internal const int IndexedChunkFrom = 512;

    /// <summary>
    /// When the last row of a picture with a palette has been read, no more of its compressed data than this many
    /// bytes may be left for the picture to keep that data. What a compressor writes after the last byte is the end
    /// of a block, perhaps an empty one, and the sum: about ten bytes. A stranger's file can have megabytes there that
    /// expand to nothing and take long to do so, which nobody read before NUXPDF-68.
    /// </summary>
    internal const int MostAfterTheRows = 64;

    /// <summary>
    /// Samples of this many bytes or fewer are compressed once, at <see cref="ClosestLevel"/>, as all samples were
    /// before NUXPDF-85. One piece is the unit the compressor is fed in, and the slowest such input takes it a few
    /// hundredths of a second. Below this, what a picture compresses to is mostly the fixed cost of compressed
    /// data, and says little about the picture.
    /// </summary>
    internal const int SmallUpTo = PieceLength;

    /// <summary>
    /// The level longer samples are compressed at first. At this level the compressor looks through so few earlier
    /// positions that no input that was found costs it much more than noise, and a photo comes out the size it has
    /// at <see cref="ClosestLevel"/>.
    /// </summary>
    internal const int QuickLevel = 3;

    /// <summary>The level of the second pass for samples the first brought to <see cref="CloserUpToEighths"/> eighths of their length or less.</summary>
    internal const int CloserLevel = 5;

    /// <summary>
    /// The level of the second pass for samples the first brought to a <see cref="ClosestUpTo"/>th of their length
    /// or less, and of small samples. It is what <see cref="CompressionLevel.Optimal"/> is, so these samples come out
    /// as they did before NUXPDF-85.
    /// </summary>
    internal const int ClosestLevel = 6;

    /// <summary>Samples the first pass brought to one part in this many of their length, or less, are compressed again at <see cref="ClosestLevel"/>.</summary>
    internal const int ClosestUpTo = 16;

    /// <summary>Samples the first pass brought to this many eighths of their length, or less, are compressed again at <see cref="CloserLevel"/> at least.</summary>
    internal const int CloserUpToEighths = 3;

    /// <summary>The level samples of this many bytes are compressed at first.</summary>
    internal static int LevelOfFirstPass(long samples) => samples <= SmallUpTo ? ClosestLevel : QuickLevel;

    /// <summary>
    /// The level to compress samples at a second time, from what the first pass made of them; 0 for no second time.
    /// Whole numbers only, so that the same lengths give the same choice on every machine. (The products are of numbers under
    /// 2,100,000,000 and numbers under 17, so they are within 63 bits.)
    /// </summary>
    /// <param name="samples">How many bytes of samples there are.</param>
    /// <param name="first">How many bytes the first pass made of them.</param>
    internal static int LevelOfSecondPass(long samples, long first) =>
        samples <= SmallUpTo ? 0
        : first * ClosestUpTo <= samples ? ClosestLevel
        : first * 8 <= samples * CloserUpToEighths ? CloserLevel
        : 0;

    private const uint IHDR = 0x49484452, PLTE = 0x504C5445, IDAT = 0x49444154, IEND = 0x49454E44, TRNS = 0x74524E53;

    // Start column, start row, column step and row step of the seven passes of an interlaced PNG.
    private static readonly (int X, int Y, int Dx, int Dy)[] Adam7 =
    {
        (0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2),
    };

    /// <summary>A PNG image as a PDF holds it.</summary>
    /// <param name="Width">Pixels in a row.</param>
    /// <param name="Height">Rows.</param>
    /// <param name="Gray">True for one sample a pixel (DeviceGray); false for three (DeviceRGB).</param>
    /// <param name="Pixels">The samples, row after row, compressed (zlib); a row ends with a byte.</param>
    /// <param name="Alpha">The opacity of each pixel, 8 bits, compressed; null for an image without transparency.</param>
    /// <param name="PixelsHow">How the samples were compressed here; nothing was given to a compressor when the file's own data was taken unseen.</param>
    /// <param name="AlphaHow">How <paramref name="Alpha"/> was compressed; null when there is none.</param>
    /// <param name="Bits">The bits of a sample in <paramref name="Pixels"/>: 1, 2, 4 or 8.</param>
    /// <param name="Own">
    /// True when every row of <paramref name="Pixels"/> has its filter byte in front (PNG predictor): they are the file's own
    /// data, or colours made here and filtered as the file filtered their rows (<see cref="RefilterTrialPart"/>).
    /// </param>
    /// <param name="Palette">
    /// When the samples in <paramref name="Pixels"/> name colours: three bytes, red, green and blue, for every value
    /// a sample of <paramref name="Bits"/> bits can have, or for every value up to the highest that a sample has.
    /// Null when the samples are the colours.
    /// </param>
    internal sealed record Picture(int Width, int Height, bool Gray, ReadOnlyMemory<byte> Pixels, ReadOnlyMemory<byte>? Alpha,
        Compression PixelsHow, Compression? AlphaHow, int Bits = 8, bool Own = false, byte[]? Palette = null);

    /// <summary>How one kind of samples of a picture (its colour, or its opacity) was compressed. The tests count with it.</summary>
    /// <param name="Samples">How many bytes of samples there are.</param>
    /// <param name="First">How many bytes the first pass made of them.</param>
    /// <param name="Level">The level of the data that was kept.</param>
    /// <param name="Given">
    /// How many bytes were given to a compressor in all, counted as they were given: once or twice <paramref name="Samples"/>.
    /// Colours that were compressed with the file's filters as well (<see cref="RefilterTrialPart"/>) count a byte more for
    /// each row of that pass, and only the rows it came to when it was given up.
    /// </param>
    /// <param name="LeftHeld">
    /// How many bytes the result of the first pass still held when a second pass at another level started: 0, because it is
    /// let go of first, whatever the code that runs keeps of the objects that made it.
    /// </param>
    internal readonly record struct Compression(long Samples, long First, int Level, long Given, long LeftHeld = 0);

    /// <summary>A number as it is written in a message: with commas between the thousands, whatever the culture of the thread.</summary>
    internal static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>
    /// A number of bytes as it is written in a message: in megabytes from one megabyte on. A megabyte is
    /// 1,048,576 bytes, so that a limit that was set as 128 * 1024 * 1024 reads as 128 MB.
    /// </summary>
    internal static string Size(long bytes) => bytes < 1 << 20 ? $"{Number(bytes)} bytes" : $"{Number((bytes + (1 << 19)) >> 20)} MB";

    /// <summary>
    /// What was found and the limit it is beyond, as they are written side by side in a message: in megabytes,
    /// or in bytes when the two are the same number of megabytes.
    /// </summary>
    internal static (string Found, string Limit) Sizes(long found, long limit) =>
        Size(found) == Size(limit) ? ($"{Number(found)} bytes", $"{Number(limit)} bytes") : (Size(found), Size(limit));

    /// <summary>Refuses a picture of more pixels than the limits allow.</summary>
    /// <exception cref="PdfNotSupportedException">The picture has more pixels than <see cref="PdfImageOptions.MaxPixels"/>.</exception>
    internal static void CheckPixels(long width, long height, PdfImageOptions limits)
    {
        if (width * height > limits.MaxPixels)
            throw new PdfNotSupportedException(
                $"The image claims to be {Number(width)} by {Number(height)} pixels, {Number(width * height)} in all. " +
                $"Images of more than {Number(limits.MaxPixels)} pixels are not loaded. Raise {nameof(PdfImageOptions)}.{nameof(PdfImageOptions.MaxPixels)} if this image is one you trust.");
    }

    /// <summary>How many bytes of a PNG file it takes to have its header: the signature and the first chunk, which is the header.</summary>
    internal const int HeaderEnd = 33;

    /// <summary>
    /// Whether <see cref="Read"/> refuses a file for the size its header claims, going by the first <see cref="HeaderEnd"/>
    /// bytes alone. False where they are not enough to tell: Read then says what it finds.
    /// </summary>
    internal static bool IsBeyond(ReadOnlySpan<byte> start, PdfImageOptions limits)
    {
        if (BinaryPrimitives.ReadUInt32BigEndian(start[8..]) != 13 || BinaryPrimitives.ReadUInt32BigEndian(start[12..]) != IHDR) return false;
        long width = BinaryPrimitives.ReadUInt32BigEndian(start[16..]), height = BinaryPrimitives.ReadUInt32BigEndian(start[20..]);
        if (width > MostPixelsOnASide || height > MostPixelsOnASide || width * height > limits.MaxPixels) return true;
        return DecodedSize(start) > Math.Min(limits.MaxDecodedSize, MostBytesOfPixels);
    }

    /// <summary>The least that a picture is when it is decoded, as the header at the start of its file has it: each row as it is stored, or the samples, those of a palette's colours being three.</summary>
    internal static long DecodedSize(ReadOnlySpan<byte> start)
    {
        long width = BinaryPrimitives.ReadUInt32BigEndian(start[16..]), height = BinaryPrimitives.ReadUInt32BigEndian(start[20..]);
        int bits = start[24], channels = start[25] switch { 0 or 3 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 };
        long stored = height * ((width * channels * bits + 7) / 8 + 1), samples = width * height * (start[25] == 3 ? 3 : channels);
        return Math.Max(stored, samples);
    }

    /// <summary>
    /// Whether the start of a file that <see cref="IsBeyond"/> refuses has all that <see cref="Read"/> says of its size:
    /// the chunks in front of the picture's data, one of which may give it transparency. More than 64 KB is not waited for.
    /// </summary>
    /// <param name="start">The first bytes of the file: all that were read so far.</param>
    /// <param name="next">Where the next chunk starts, which is kept from call to call: 0 at first.</param>
    /// <param name="again">Whether the file has another header. Read goes by the last one, so the first is not enough to refuse it.</param>
    internal static bool HasAllBeforeData(ReadOnlySpan<byte> start, ref long next, out bool again)
    {
        again = false;
        for (next = Math.Max(next, HeaderEnd); next + 8 <= start.Length;)
        {
            var chunk = start[(int)next..];
            uint type = BinaryPrimitives.ReadUInt32BigEndian(chunk[4..]);
            if (type is IDAT or IEND) return true;
            if (again = type == IHDR) return false;
            next += 12L + BinaryPrimitives.ReadUInt32BigEndian(chunk);
        }
        return start.Length > 65_536;
    }

    /// <summary>Reads a PNG file.</summary>
    /// <param name="file">The bytes of the file. They are only read.</param>
    /// <param name="limits">How large the image may be.</param>
    /// <exception cref="PdfNotSupportedException">The file is damaged, is of a kind that is not read, or is beyond a limit. The message says which.</exception>
    /// <param name="asBefore">True to read any picture as every one was read before NUXPDF-68, compressed here and its own data not looked at. The tests compare with it.</param>
    public static Picture Read(byte[] file, PdfImageOptions limits, bool asBefore = false)
    {
        // The chunks of the file. Each gives its length, its kind, its content and a checksum, which is looked at in the checking pass only.
        uint headerWidth = 0, headerHeight = 0;
        int bitDepth = 0, colorType = 0, interlace = 0;
        bool header = false, hasTransparencyChunk = false;
        (int At, int Length) palette = default, transparency = default;
        var data = new List<(int At, int Length)>();
        long compressed = 0;
        int p = 8;
        while (p + 8 <= file.Length)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(p)), type = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(p + 4));
            int body = p + 8;
            // A chunk that says it is longer than the rest of the file: where the next one starts cannot be
            // known, so the chunks end here. What the picture then lacks is found below.
            if (length > (uint)(file.Length - body)) break;
            if (type == IEND) break;
            int len = (int)length;
            switch (type)
            {
                case IHDR:
                    if (len < 13) throw new PdfNotSupportedException($"Could not read the PNG header: it is {len} bytes long, and a header has 13.");
                    headerWidth = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(body));
                    headerHeight = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(body + 4));
                    bitDepth = file[body + 8]; colorType = file[body + 9]; interlace = file[body + 12];
                    header = true;
                    break;
                case PLTE: palette = (body, len); break;
                case TRNS: transparency = (body, len); hasTransparencyChunk = true; break;
                case IDAT:
                    if (len > 0)
                    {
                        data.Add((body, len));
                        compressed += len;
                    }
                    break;
            }
            p = body + len + 4;
        }

        if (!header || headerWidth == 0 || headerHeight == 0) throw new PdfNotSupportedException("Could not read the PNG header.");
        if (bitDepth is not (1 or 2 or 4 or 8 or 16)) throw new PdfNotSupportedException("Unsupported PNG bit depth.");
        if (interlace > 1) throw new PdfNotSupportedException("Unknown PNG interlace method.");
        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new PdfNotSupportedException("Unknown PNG color type.") };
        if (bitDepth < 8 && channels > 1) throw new PdfNotSupportedException("Invalid PNG: this color type needs at least 8 bits per sample.");

        // What the header claims, before anything is read or made for it: a tiny file may claim enormous dimensions.
        if (headerWidth > MostPixelsOnASide || headerHeight > MostPixelsOnASide)
            throw new PdfNotSupportedException(
                $"The image claims to be {Number(headerWidth)} by {Number(headerHeight)} pixels. An image with a side of more than {Number(MostPixelsOnASide)} pixels is not loaded.");
        int width = (int)headerWidth, height = (int)headerHeight;
        CheckPixels(width, height, limits);

        int pixelBits = channels * bitDepth;
        int rowLength = (int)(((long)width * pixelBits + 7) / 8);
        int bytesPerPixel = Math.Max(1, pixelBits / 8);
        // The rows as they are stored: one byte that says how the row is filtered, then its samples.
        long stored = 0;
        var passes = new List<Pass>();
        if (interlace == 0) stored = (long)height * (rowLength + 1);
        else
            foreach (var (x0, y0, dx, dy) in Adam7)
            {
                int passWidth = (width - x0 + dx - 1) / dx, passHeight = (height - y0 + dy - 1) / dy;
                if (passWidth <= 0 || passHeight <= 0) continue;
                int passRow = (int)(((long)passWidth * pixelBits + 7) / 8);
                passes.Add(new Pass(x0, y0, dx, dy, passWidth, passRow, stored));
                stored += (long)passHeight * (passRow + 1);
            }

        bool gray = colorType is 0 or 4;
        // Transparency comes from an alpha channel, per palette entry, or as one fully transparent colour.
        int keyGray = -1, keyR = -1, keyG = -1, keyB = -1;
        var trns = file.AsSpan(transparency.At, transparency.Length);
        if (hasTransparencyChunk && colorType == 0 && trns.Length >= 2) keyGray = trns[0] << 8 | trns[1];
        if (hasTransparencyChunk && colorType == 2 && trns.Length >= 6) { keyR = trns[0] << 8 | trns[1]; keyG = trns[2] << 8 | trns[3]; keyB = trns[4] << 8 | trns[5]; }
        bool hasAlpha = colorType is 4 or 6 || (colorType == 3 && hasTransparencyChunk) || keyGray >= 0 || keyR >= 0;
        int outChannels = gray ? 1 : 3;
        // The kinds a PDF holds as the file has them: its rows are theirs, at the depth of the file.
        bool direct = interlace == 0 && (colorType == 0 ? bitDepth <= 8 : colorType == 2 && bitDepth == 8);
        // A picture with a palette that has no opacities can be held so too, the palette beside its rows. It is
        // read as it was before NUXPDF-68 all the same, and its own data taken after that, when it is in order
        // and takes less room; or it is not read at all, when its own data cannot but take less (see below).
        bool indexed = interlace == 0 && colorType == 3 && bitDepth <= 8 && !hasTransparencyChunk && !asBefore && rowLength >= IndexedRowFrom && width >= IndexedWidthFrom;
        // The palette as the PDF gets it: a colour for every value a sample can have, or for every value up to the
        // highest a sample has, so that no sample names one that is not there. The file may have fewer, more, a
        // last one that is cut short, or none; a colour it does not have whole is black, as it is for a picture
        // that is read the other way (Samples.Convert).
        byte[] Colours(int count)
        {
            byte[] colours = new byte[3 * count];
            file.AsSpan(palette.At, Math.Min(palette.Length / 3 * 3, colours.Length)).CopyTo(colours);
            return colours;
        }

        // The image decoded: its rows as they are stored, or its samples of 8 bits, whichever is more. That is
        // what a picture counted for before NUXPDF-68, and it still does, also when its rows go into the PDF at
        // fewer bits: what was refused is refused, before anything is done.
        // (The product is of two numbers of bytes that are each under 2,500 million, so it is within 63 bits.)
        long colourSamples = direct ? (long)height * rowLength : (long)width * height * outChannels, maskSamples = (long)width * height;
        long made = colourSamples + (hasAlpha ? maskSamples : 0);
        long decoded = Math.Max(stored, (long)width * height * outChannels + (hasAlpha ? maskSamples : 0));
        if (decoded > limits.MaxDecodedSize)
        {
            var (found, limit) = Sizes(decoded, limits.MaxDecodedSize);
            throw new PdfNotSupportedException(
                $"The image claims to be {Number(width)} by {Number(height)} pixels, {found} when decoded. " +
                $"Images of more than {limit} when decoded are not loaded. Raise {nameof(PdfImageOptions)}.{nameof(PdfImageOptions.MaxDecodedSize)} if this image is one you trust.");
        }
        if (decoded > MostBytesOfPixels)
            throw new PdfNotSupportedException(
                $"The image claims to be {Number(width)} by {Number(height)} pixels, {Number(decoded)} bytes when decoded. An image of more than {Number(MostBytesOfPixels)} bytes cannot be put into a PDF.");
        if (stored > MostExpansion * compressed)
            throw new PdfNotSupportedException(
                $"PNG image data is truncated: the image claims to be {Number(width)} by {Number(height)} pixels, {Number(stored)} bytes when decoded, " +
                $"and the file has {Number(compressed)} bytes of compressed data for them. Compressed data cannot hold more than {Number(MostExpansion)} times its length.");

        var samples = new Samples(file, bitDepth, colorType, palette, transparency, keyGray, keyR, keyG, keyB, hasAlpha);
        // A picture whose colours may be compressed with its file's filters (RefilterTrialPart), and what the first pass takes for
        // the trial: the rows of each place, as colours, and how the file filtered each. The first row of a place is taken for the
        // row below it and not compressed itself, so a place is two rows at least, and there is none for rows of over 128 KB.
        bool mayRefilter = interlace == 0 && !direct && colorType != 3 && !asBefore && colourSamples > SmallUpTo;
        // (A part of the colours, so that the trial of a small picture costs a part of compressing it, as that of a large one does.)
        int trialLength = (int)Math.Min(SampleLength, colourSamples / RefilterTrialPart);
        int trialRows = mayRefilter ? Math.Max(1, trialLength / Places / (width * outChannels)) + 1 : 0;
        int trialPlaces = mayRefilter ? (int)Math.Min(Places, SampleLength / ((long)trialRows * width * outChannels)) : 0;
        // What is held while the picture is read, apart from its compressed samples: two rows as they are
        // stored (and two of each pass of an interlaced picture), a row of samples, and the pieces that the
        // readers and the compressors work in. The compressed samples may take what that leaves of one and
        // a quarter times the decoded picture, each kind its share; a megabyte is kept back for what is
        // written between one look at the sum and the next.
        long working = 2L * rowLength + (long)width * (outChannels + (hasAlpha ? 1 : 0)) + (Math.Max(1, passes.Count) + 2) * 2L * PieceLength;
        foreach (var pass in passes) working += 2L * pass.RowLength;
        // (And the rows that are taken for the trial of the file's filters.)
        working += (long)trialPlaces * trialRows * width * outChannels;
        long forCompressed = decoded + decoded / 4 - working - (1 << 20);
        long colourMayHold = forCompressed * colourSamples / made, maskMayHold = forCompressed * maskSamples / made;
        Deflated? colour = null, mask = null;
        // The file's own compressed data, once the checking pass has found it in order.
        ReadOnlyMemory<byte> own = default;
        // The sum that the data of a picture that may keep its own ends with, once the first time it was decoded has shown
        // that its rows are in order and nothing but that sum is left of its data (Decode); null when they are not,
        // or nobody asked. Where in the file the data ended, and the checksums of the chunks, are still to be looked at.
        uint? endsWith = null;
        // Whether the data of a picture whose rows a PDF can hold is in order; null while that is not known.
        bool? inOrder = asBefore ? false : null;
        // The rows of a picture that the checking pass holds whole, compressed here, when those are the shorter.
        Packed? here = null;
        // A picture of a bounded size whose file is a small part of it is compressed here in any case, to see which is shorter.
        bool smallPart = direct && !asBefore && stored <= BoundedUpTo && compressed * OwnPart <= stored;
        int highestSample = 0;
        int tookRows = 0;
        byte[] took = [], tookFilters = [];
        Deflated? filtered = null;
        try
        {
            // A picture with a palette whose own data, palette and all, is no longer than the least its colours can
            // be compressed to (one part in MostExpansion) is not turned into colours: its data is checked, which
            // costs less than reading it did before, and taken. Data that is not in order is read as it was before.
            if (indexed && compressed + (6L << bitDepth) + IndexedTakes <= 3L * width * height / MostExpansion && AllInOrder())
            {
                own = OwnData(file, data, (int)compressed, null);
                if (!own.IsEmpty) return new Picture(width, height, false, own, null, new Compression((long)height * rowLength, 0, 0, 0), null, bitDepth, true, Colours(1 << bitDepth));
            }
            if (direct && !asBefore)
            {
                // A picture that is compressed here whatever the checking pass would find is not checked first: it is
                // read as it was before NUXPDF-68, and looked at on the way.
                var seen = smallPart ? Seen.Poor : Check(whole: height <= 3 * (SampleLength / 3 / rowLength));
                inOrder = seen == Seen.Poor ? null : seen != Seen.Faulty;
                if (seen != Seen.InOrder) own = default;
                else if (own.IsEmpty) own = OwnData(file, data, (int)compressed, null);
            }
            if (own.IsEmpty && here is null)
            {
                // Every sample is compressed once: at the quick level, or at the closest when there are few.
                colour = new Deflated(colourSamples, colourMayHold, LevelOfFirstPass(colourSamples));
                if (hasAlpha) mask = new Deflated(maskSamples, maskMayHold, LevelOfFirstPass(maskSamples));
                Decode(colour, mask, firstTime: true);
            }
            else if (hasAlpha)
            {
                // The opacity of a picture with a transparent colour is always made and compressed here.
                mask = new Deflated(maskSamples, maskMayHold, LevelOfFirstPass(maskSamples));
                Decode(null, mask);
            }
            long colourFirst = colour?.End() ?? 0, maskFirst = mask?.End() ?? 0;
            long colourGiven = colour?.Given ?? 0, maskGiven = mask?.Given ?? 0;
            int colourLevel = colour is null ? 0 : LevelOfFirstPass(colourSamples);
            int colourAgain = colour is null ? 0 : LevelOfSecondPass(colourSamples, colourFirst);
            int maskAgain = mask is null ? 0 : LevelOfSecondPass(maskSamples, maskFirst);
            // What the filtered rows may come to (RefilterTrialPart). They are held in pieces beside what the first pass made of the
            // colours, and at the end for a moment beside their own copy in one array, with the opacity each time (a quarter is
            // allowed for the room its array may have). Any picture may hold FilteredMayTake of them, which is what lets a small
            // picture have them at all. And they are of use only when they are shorter than the colours as they are.
            long may = decoded + decoded / 4 - working, opacity = mask is null ? 0 : maskFirst + maskFirst / 4;
            long room = colour is null ? 0 : Math.Min(Math.Max(FilteredMayTake, Math.Min(may - colour.Held - opacity, (may - opacity) / 2)), colourFirst - PredictorTakes - 1);
            bool refilter = tookRows > 0 && colourAgain == 0 && FiltersWin(colourFirst, room), filteredKept = false, maskFinished = false;
            // (A plain null here would be taken for an empty array, which is a picture with an empty mask.)
            ReadOnlyMemory<byte>? pixelData = here is not null ? here.Bytes() : colour is null ? own : colourAgain == 0 && !refilter ? colour.Finish() : default(ReadOnlyMemory<byte>?);
            ReadOnlyMemory<byte>? alphaData = mask is not null && maskAgain == 0 ? mask.Finish() : default(ReadOnlyMemory<byte>?);
            long colourLeft = 0, maskLeft = 0;
            if (refilter)
            {
                // The colours with the file's filters (RefilterTrialPart). Opacity that is compressed again is compressed in the
                // same pass, after what the first pass made of it has been let go of, as before any second pass.
                if (maskAgain != 0)
                {
                    mask!.Dispose();
                    maskLeft = mask.Held;
                    mask = new Deflated(maskSamples, maskMayHold, maskAgain);
                }
                filtered = new Deflated(colourSamples + height, long.MaxValue, colourLevel);
                Decode(null, maskAgain != 0 ? mask : null, filtered: filtered, room: room);
                // (No row is filtered after the one that takes them past their room, so they are whole when they are not past it.)
                filteredKept = filtered.Length <= room && filtered.End() <= room;
                colourGiven += filtered.Given;
                // (Opacity is compressed to its end also when the filtered rows were given up: there is no third pass for it.)
                if (maskAgain != 0)
                {
                    mask!.End();
                    maskGiven += mask.Given;
                    alphaData = mask.Finish();
                    maskFinished = true;
                }
                if (filteredKept)
                {
                    colour!.Dispose();
                    pixelData = filtered.Finish();
                }
                else
                {
                    filtered.Dispose();
                    pixelData = colour!.Finish();
                }
            }
            if (colourAgain != 0 || (maskAgain != 0 && !maskFinished))
            {
                // What the first pass made of the samples that are compressed again is let go of before the
                // second pass starts, so that the two are never held together; the picture is decoded once more
                // for it, which costs a few nanoseconds a byte and holds nothing. Disposing a compressor drops its
                // arrays, not only the compressor: code that is not yet optimised keeps the objects of a method
                // alive to its end, and with them whatever they still point to.
                colour?.Dispose();
                mask?.Dispose();
                colourLeft = colourAgain != 0 ? colour!.Held : 0;
                maskLeft = maskAgain != 0 ? mask!.Held : 0;
                colour = colourAgain != 0 ? new Deflated(colourSamples, colourMayHold, colourAgain) : null;
                mask = maskAgain != 0 ? new Deflated(maskSamples, maskMayHold, maskAgain) : null;
                Decode(colour, mask);
                if (colour is not null)
                {
                    colour.End();
                    colourGiven += colour.Given;
                    pixelData = colour.Finish();
                }
                if (mask is not null)
                {
                    mask.End();
                    maskGiven += mask.Given;
                    alphaData = mask.Finish();
                }
            }
            var pixelsHow = here is not null ? new Compression(colourSamples, here.First, here.Level, here.Given) : new Compression(colourSamples, colourFirst, colourAgain == 0 ? colourLevel : colourAgain, colourGiven, colourLeft);
            // A picture with a palette has been read as it was before NUXPDF-68, at what that cost, and that has
            // shown whether its data is in order. Its own data is taken when that, with the colours its samples
            // name, is shorter than what was made here, and every chunk has its checksum: so it never takes more
            // room than it did, and is not expanded a second time to be checked. Data in
            // several chunks, or that claims less than it may, is put together in the array that was made here,
            // which is long enough and no longer needed, so that none is made for it.
            int named = highestSample + 1;
            if (indexed && endsWith is { } sum && compressed + 6 * named + IndexedTakes < pixelData!.Value.Length && OnlyAtTheEnd(sum, file, data) && !ChunkFault(file, data))
            {
                own = OwnData(file, data, (int)compressed, System.Runtime.InteropServices.MemoryMarshal.TryGetArray(pixelData.Value, out var spare) ? spare.Array : null);
                if (!own.IsEmpty) return new Picture(width, height, false, own, null, pixelsHow, null, bitDepth, true, Colours(named));
            }
            // The file's own data is kept as well when it is shorter than what was made here by more than it takes to
            // say how its rows are filtered. Then it has to be in order. Whether it is may be known by now; or the sum
            // shows it; or it is checked now, as all such data was before it was compressed here (NUXPDF-99).
            bool ownKept = !own.IsEmpty;
            if (direct && !ownKept && inOrder != false && compressed + PredictorTakes < pixelData!.Value.Length
                && (inOrder == true || (endsWith is { } end && OnlyAtTheEnd(end, file, data) && !ChunkFault(file, data)) || AllInOrder()))
            {
                own = OwnData(file, data, (int)compressed, null);
                ownKept = !own.IsEmpty;
            }
            return new Picture(width, height, gray, ownKept ? own : pixelData!.Value, alphaData, pixelsHow,
                hasAlpha ? new Compression(maskSamples, maskFirst, maskAgain == 0 ? LevelOfFirstPass(maskSamples) : maskAgain, maskGiven, maskLeft) : null,
                direct ? bitDepth : 8, ownKept || filteredKept);
        }
        finally
        {
            colour?.Dispose();
            mask?.Dispose();
            filtered?.Dispose();
        }

        // The trial of RefilterTrialPart: the rows the first pass took, compressed as they are and then with the file's filters.
        // They are filtered where they lie, from the last row to the first, so that each still has the row above it as it was.
        // The filters win when they gain a tenth on those rows, and when what they then make of the whole picture, going by
        // those rows and by what the first pass made of all of them, fits in the room there is: a pass that the trial can
        // see fail is not begun.
        bool FiltersWin(long first, long room)
        {
            int rowOf = width * outChannels;
            long plain = Measured(false);
            for (int y = tookRows - 1; y >= 0; y--)
                if (y % trialRows != 0) Filter(took.AsSpan(y * rowOf, rowOf), took.AsSpan((y - 1) * rowOf, rowOf), tookFilters[y], outChannels, took.AsSpan(y * rowOf, rowOf));
            long with = Measured(true);
            return with * 10 < plain * SampleWinsAtTenths && (Int128)first * with <= (Int128)room * plain;

            // How long the rows are when they are compressed as the colours are, each with its filter in front or without.
            long Measured(bool withFilters)
            {
                var counted = new UpTo(0);
                using (var deflater = new ZLibStream(counted, new ZLibCompressionOptions { CompressionLevel = LevelOfFirstPass(colourSamples) }, leaveOpen: true))
                    for (int y = 0; y < tookRows; y++)
                    {
                        if (y % trialRows == 0) continue;
                        if (withFilters) deflater.WriteByte(Math.Min(tookFilters[y], (byte)5) == 5 ? (byte)0 : tookFilters[y]);
                        deflater.Write(took, y * rowOf, rowOf);
                    }
                return counted.Length;
            }
        }

        // The checking pass over the data that is to go into the PDF as it is, chunk by chunk as it lies in the file:
        // it is in order when every chunk has its checksum, every row has a filter there is, the data holds exactly
        // the rows of the picture, and it ends, checksum and all, with its last byte. Rows are passed over, not
        // kept, but for rows at the start, in the middle and at the end, a third of SampleLength each, which are
        // compressed here together to see whether the file compressed the picture poorly: three places, so that a
        // file cannot show good rows first and be judged by them. Getting at rows further down means undoing the
        // filters of all rows on the way, which this pass then does. It stops at the first or the second place
        // when what is still to come can no longer change the answer.
        // "whole" is for a picture that the three places cover: all of its rows are compressed, and the shorter
        // of the two is taken, so that nothing is read again (NUXPDF-99). When that is what was made here, it is left in "here";
        // data that was put together on the way is left in "own".
        Seen Check(bool whole)
        {
            if (!StartsAsItShould(file, data, compressed) || ChunkFault(file, data) || Inflated.AsksForADictionary(file, data)) return Seen.Faulty;
            // Data in tiny chunks is put together before it is expanded, as all data once was: a file can have millions of them.
            if (data.Count > 1 + compressed / IndexedChunkFrom) own = OwnData(file, data, (int)compressed, null);
            var chunks = System.Runtime.InteropServices.MemoryMarshal.TryGetArray(own, out var joined) && joined.Count > 0
                ? new Chunks(joined.Array!, [(joined.Offset, joined.Count)], 0, lastByteAlone: true) : new Chunks(file, data, 0, lastByteAlone: true);
            using var source = new Inflated(chunks, stored, new byte[(int)Math.Min(PieceLength, stored)]);
            bool asked = whole || stored <= BoundedUpTo || stored <= RowsForAByteOfFile * compressed;
            // How many rows a place has: none when a row is longer than a third of SampleLength, and there is no trial then.
            int each = whole ? height : asked ? SampleLength / 3 / rowLength : 0, middle = (height - each) / 2, at = 0;
            // The second trial, of a file that says it was compressed quickly (Places): how many rows a place has, and how many places there are.
            bool quick = !whole && (data[0].Length > 1 ? file[data[0].At + 1] : file[data[1].At]) >> 6 <= 1 && (stored <= BoundedUpTo || stored <= RowsForAByteOfQuickFile * compressed);
            int counted = quick ? Math.Max(1, SampleLength / Places / rowLength) : 0, places = quick ? Math.Min(Places, SampleLength / counted / rowLength) : 0;
            byte[] taken = [];
            int place = 0, left = 0, takenTo = 0;
            long from = 0, ofTheFile = 0;
            byte[] row = new byte[each > 0 || places > 0 ? rowLength : 0], previous = new byte[row.Length];
            // (Most files that were not compressed need the first place only, so there is no room for more until it is needed.)
            int sampled = whole ? height * rowLength : 3 * each * rowLength;
            byte[] first = new byte[each * rowLength], rest = [];
            // What the rows of the sample may take here at most to be shorter: the products are of a number under
            // 2^19 and one under 2^31, so they are within 63 bits.
            long most = compressed * sampled * SampleWinsAtTenths / 10 / stored, atMost = 0;
            try
            {
                for (int y = 0; y < height; y++)
                {
                    // A place of the second trial starts with the row before which the next part of the file's data has been handed
                    // over; the first after the first place of the first trial, which settles most files that are not compressed, so
                    // that those cost what they did.
                    if (left == 0 && place < places && y >= each && chunks.Given >= compressed * place / places)
                    {
                        // From here on the file's data is handed to the inflater in portions of a thirty-second of what a place takes in
                        // a file that is alike all over, so that how much has been handed over says how much the rows so far took, to a portion.
                        if (place++ == 0)
                        {
                            chunks.Most = (int)Math.Max(16, compressed * counted * (rowLength + 1L) / stored / 32);
                            taken = new byte[places * counted * rowLength];
                        }
                        left = Math.Min(counted, height - y);
                        from = chunks.Given;
                    }
                    int filter = source.ReadByte();
                    if (filter > 4) return Seen.Faulty;
                    if (row.Length == 0)
                    {
                        source.Skip(rowLength);
                        continue;
                    }
                    source.Read(row);
                    Unfilter(row, previous, filter, bytesPerPixel);
                    if (left > 0)
                    {
                        row.CopyTo(taken, takenTo);
                        takenTo += rowLength;
                        // What these rows took, to a portion: the inflater has used all that it was handed but for a part of the last portion.
                        if (--left == 0) ofTheFile += chunks.Given - from;
                    }
                    if (y < each || (y >= middle && y < middle + each) || y >= height - each)
                    {
                        if (at == first.Length) rest = new byte[sampled - at];
                        row.CopyTo(at < first.Length ? first.AsSpan(at) : rest.AsSpan(at - first.Length));
                        at += rowLength;
                        if (!whole && (y == each - 1 || y == middle + each - 1))
                        {
                            atMost += MostPacked(y < each ? first : rest.AsSpan(0, at - first.Length));
                            // The rest of the sample cannot take more than its length and a little.
                            if (atMost + CompressedBytes.Most(sampled - at) < most) return Seen.Poor;
                        }
                    }
                    (row, previous) = (previous, row);
                }
                if (!source.Ends(chunks)) return Seen.Faulty;
            }
            catch (PdfNotSupportedException) { return Seen.Faulty; }
            if (sampled > 0)
            {
                // What is made of all rows is of use when it is no longer than the file's data, with what that takes besides. It is
                // never longer than the samples and a little either, which is far less where every row is a few bytes and its filter.
                int room = whole ? (int)Math.Min(compressed + PredictorTakes, CompressedBytes.Most(sampled)) : 0;
                var packed = new Packed(first, rest, room);
                if (whole ? packed.Data.Length <= room : packed.Data.Length * stored * 10 < compressed * sampled * SampleWinsAtTenths)
                {
                    if (whole) here = packed;
                    return Seen.InOrderAndPoor;
                }
            }
            // The second trial: the rows of its places as they are compressed here, against what the file took for the same rows.
            // (Both are under 2^31, so the products are within 63 bits.)
            if (takenTo == 0) return Seen.InOrder;
            // (Where the picture ended within a place, the rest of the room is empty and comes to next to nothing.)
            return new Packed(taken, [], 0).Data.Length * 10 < ofTheFile * SampleWinsAtTenths ? Seen.InOrderAndPoor : Seen.InOrder;
        }

        // The checking pass that does nothing else, over the chunks of the picture as they lie in the file: true when each
        // has its checksum, every row has a filter there is, the data holds exactly the rows of the picture, and
        // it ends, checksum and all, with its last byte. Rows are passed over; nothing is kept or compressed.
        bool AllInOrder()
        {
            if (ChunkFault(file, data) || Inflated.AsksForADictionary(file, data)) return false;
            var whole = new Chunks(file, data, 0, lastByteAlone: true);
            // (It works in an array of a sixteenth of the rows, so that what it allocates is little beside the reading of before.)
            using var source = new Inflated(whole, stored, new byte[(int)Math.Clamp(stored / 16, 256, 1 << 14)]);
            try
            {
                for (int y = 0; y < height; y++)
                {
                    if (source.ReadByte() > 4) return false;
                    source.Skip(rowLength);
                }
                return source.Ends(whole);
            }
            catch (PdfNotSupportedException) { return false; }
        }

        // Decodes the picture from the start, a row at a time, and gives each row's samples to the compressors
        // that are there: both in the first pass, those that are compressed again in the second; the colours with the
        // file's filters to "filtered", until what that has written is more than "room". The first time, a
        // picture that may keep its own data and was not checked before is checked on the way: the filters of its rows, that
        // the data ends after them, and that it ends with its last byte.
        void Decode(Deflated? colour, Deflated? mask, bool firstTime = false, Deflated? filtered = null, long room = long.MaxValue)
        {
            bool keepsPalette = firstTime && indexed && stored >= IndexedFrom && colourSamples > SmallUpTo && data.Count <= 1 + compressed / IndexedChunkFrom;
            bool check = keepsPalette || (firstTime && smallPart && inOrder is null);
            var readers = new List<Inflated>();
            try
            {
                byte[] row = new byte[rowLength], pixels = new byte[direct ? 0 : width * outChannels], alpha = new byte[hasAlpha ? width : 0];
                if (interlace == 0)
                {
                    var source = new Inflated(file, data, skip: 0, stored, summed: check);
                    readers.Add(source);
                    int highestFilter = 0;
                    byte[] previous = new byte[row.Length];
                    // For the file's filters on the colours (RefilterTrialPart): the colours of the row above, which the filtered
                    // row is written over; and for the trial, which the first pass takes rows for, the place it is at and how many
                    // rows of it are left.
                    bool trial = firstTime && mayRefilter;
                    byte[] pixelsAbove = new byte[filtered is not null ? pixels.Length : 0];
                    int place = 0, left = 0;
                    for (int y = 0; y < height; y++)
                    {
                        // A place starts with the row before which the next part of the file's data has been handed over, and is
                        // taken whole or not at all.
                        if (trial && left == 0 && place < trialPlaces && source.Given >= compressed * place / trialPlaces && height - y >= trialRows)
                        {
                            if (place++ == 0)
                            {
                                took = GC.AllocateUninitializedArray<byte>(trialPlaces * trialRows * pixels.Length);
                                tookFilters = new byte[trialPlaces * trialRows];
                            }
                            left = trialRows;
                        }
                        int filter = source.ReadByte();
                        if (filter > highestFilter) highestFilter = filter;
                        source.Read(row);
                        Unfilter(row, previous, filter, bytesPerPixel);
                        if (direct)
                        {
                            colour?.Write(row);
                            if (mask is not null) samples.Opacity(row, width, alpha);
                        }
                        else
                        {
                            if (keepsPalette) highestSample = samples.Highest(row, width, highestSample);
                            samples.Convert(row, width, pixels, alpha);
                            colour?.Write(pixels);
                            if (filtered is not null)
                            {
                                filtered.Write([filter > 4 ? (byte)0 : (byte)filter]);
                                Filter(pixels, pixelsAbove, filter, outChannels, pixelsAbove);
                                filtered.Write(pixelsAbove);
                                // Given up: the pass ends here, or goes on for the opacity alone.
                                if (filtered.Length > room)
                                {
                                    if (mask is null) return;
                                    filtered = null;
                                }
                                (pixels, pixelsAbove) = (pixelsAbove, pixels);
                            }
                            if (left > 0)
                            {
                                pixels.CopyTo(took, tookRows * pixels.Length);
                                tookFilters[tookRows++] = (byte)filter;
                                left--;
                            }
                        }
                        mask?.Write(alpha);
                        (row, previous) = (previous, row);
                    }
                    if (check && highestFilter <= 4) endsWith = source.SumAtTheEnd();
                }
                else
                {
                    // Interlaced: seven reduced images, each filtered on its own, are woven back into one. Each
                    // pass has a reader of its own that stands where the rows of the pass start. A picture that
                    // is no longer than one piece when decoded is expanded once, and its passes read out of that.
                    byte[]? whole = null;
                    if (stored <= PieceLength)
                    {
                        whole = new byte[stored];
                        using var all = new Inflated(file, data, skip: 0, stored);
                        all.Read(whole);
                    }
                    foreach (var pass in passes) readers.Add(pass.Open(file, data, stored, whole));
                    for (int y = 0; y < height; y++)
                    {
                        // Samples of less than a byte are put in with "or", so the row has to be empty first.
                        if (pixelBits < 8) Array.Clear(row);
                        foreach (var pass in passes)
                        {
                            if (y < pass.Y || (y - pass.Y) % pass.Dy != 0) continue;
                            int filter = pass.Source!.ReadByte();
                            pass.Source.Read(pass.Row);
                            Unfilter(pass.Row, pass.Previous, filter, bytesPerPixel);
                            byte[] passRow = pass.Row;
                            int passWidth = pass.Width, first = pass.X, step = pass.Dx;
                            if (pixelBits >= 8)
                                for (int px = 0; px < passWidth; px++)
                                    passRow.AsSpan(px * bytesPerPixel, bytesPerPixel).CopyTo(row.AsSpan((first + px * step) * bytesPerPixel));
                            else
                                for (int px = 0, bits = (1 << pixelBits) - 1; px < passWidth; px++)
                                {
                                    int from = px * pixelBits, to = (first + px * step) * pixelBits;
                                    int v = (passRow[from >> 3] >> (8 - pixelBits - (from & 7))) & bits;
                                    row[to >> 3] |= (byte)(v << (8 - pixelBits - (to & 7)));
                                }
                            (pass.Row, pass.Previous) = (pass.Previous, pass.Row);
                        }
                        samples.Convert(row, width, pixels, alpha);
                        colour?.Write(pixels);
                        mask?.Write(alpha);
                    }
                }
            }
            finally
            {
                foreach (var reader in readers) reader.Dispose();
            }
        }
    }

    // The checksum of a byte, in the first 256 places; then what that byte comes to when one to seven
    // bytes of nothing follow it, so that eight bytes can be taken at a step.
    private static readonly uint[] CrcTable = MakeCrcTable();

    private static uint[] MakeCrcTable()
    {
        var table = new uint[2048];
        for (int n = 0; n < 256; n++)
        {
            uint c = (uint)n;
            for (int bit = 0; bit < 8; bit++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        for (int n = 256; n < 2048; n++) table[n] = table[table[n - 256] & 0xFF] ^ (table[n - 256] >> 8);
        return table;
    }

    /// <summary>True when a data chunk is without its checksum (CRC-32 over its kind and its content), or has another.</summary>
    private static bool ChunkFault(byte[] file, List<(int At, int Length)> chunks)
    {
        foreach (var (at, length) in chunks)
            if (at + (long)length + 4 > file.Length || Crc(CrcTable, file, at - 4, at + length) != BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at + length))) return true;
        return false;
    }

    /// <summary>The checksum of a part of a file, as the chunks of a PNG file have it.</summary>
    internal static uint Crc(byte[] file, int from, int to) => Crc(CrcTable, file, from, to);

    // Compiled for good at once, as all that looks at every byte here: a program that loads a few pictures would run
    // it unoptimised for most of them. It is a method of its own, and short, so that compiling it takes little.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static uint Crc(uint[] table, byte[] file, int from, int to)
    {
        uint crc = uint.MaxValue;
        for (; from <= to - 8; from += 8)
        {
            ulong eight = BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(from)) ^ crc;
            crc = 0;
            for (int place = 1792; place >= 0; place -= 256, eight >>= 8) crc ^= table[place + (int)(eight & 0xFF)];
        }
        for (; from < to; from++) crc = table[(crc ^ file[from]) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    /// <summary>
    /// The sum that compressed data ends with (Adler-32) of more bytes, from the sum of those before them. The sum
    /// of no bytes is 1.
    /// </summary>
    /// <remarks>
    /// It is worked out for every byte of a picture's rows beside reading them, so it is taken sixteen bytes at a step:
    /// a byte at a time it was up to a tenth of what reading a flat picture costs.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static uint Adler(uint sum, ReadOnlySpan<byte> bytes)
    {
        // Two sums, each the remainder of a division by 65,521: of the bytes, and of what the first sum is after each byte.
        uint a = sum & 0xFFFF, b = sum >> 16;
        while (bytes.Length >= 16)
        {
            // At most 256 steps: a sum of so many bytes is within 16 bits, and nothing below passes 32 bits:
            // b comes to at most 65,520 + 4,096 * 65,520 + 255 * (4,096 * 4,097 / 2), under 2,500 million.
            int steps = Math.Min(bytes.Length / 16, 256);
            Vector128<uint> total = default, before = default; // The bytes so far, and that added up before every step.
            Vector128<ushort> low = default, high = default;   // The bytes of each of the sixteen places.
            for (int i = 0; i < steps; i++)
            {
                var some = Vector128.Create(bytes.Slice(i * 16, 16));
                var (first, second) = Vector128.Widen(some);
                before += total;
                low += first;
                high += second;
                var (left, right) = Vector128.Widen(first + second);
                total += left + right;
            }
            b += (uint)(steps * 16) * a + 16 * Vector128.Sum(before);
            for (int i = 0; i < 8; i++) b += (uint)(16 - i) * low[i] + (uint)(8 - i) * high[i];
            a = (a + Vector128.Sum(total)) % 65_521;
            b %= 65_521;
            bytes = bytes[(steps * 16)..];
        }
        foreach (byte value in bytes)
        {
            a += value;
            b += a;
        }
        return b % 65_521 << 16 | a % 65_521;
    }

    /// <summary>
    /// True when the chunks end with these four bytes and have them nowhere else. Compressed data that is known to
    /// have ended somewhere in the chunks with this sum then ended with their last byte.
    /// </summary>
    internal static bool OnlyAtTheEnd(uint sum, byte[] file, List<(int At, int Length)> chunks)
    {
        // The window is the last four bytes seen, also across chunks. (It starts as something the sum is not; a match
        // before four bytes were seen only says "no".)
        uint window = ~sum;
        int found = 0;
        foreach (var (at, length) in chunks) window = Look(file, at, at + length, window, sum, ref found);
        return found == 1 && window == sum;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static uint Look(byte[] file, int from, int to, uint window, uint sum, ref int found)
    {
        for (; from < to; from++)
        {
            window = window << 8 | file[from];
            if (window == sum) found++;
        }
        return window;
    }

    /// <summary>
    /// The compressed data to check and to put into the PDF: the one data chunk where it lies in the file, or the
    /// chunks in one array. Empty when its first two bytes are not those of compressed data.
    /// </summary>
    /// <remarks>
    /// The first byte says how far back the data may point, and a file can say less than its data then does. The
    /// inflater here does not mind, and another may. So data that claims less than the 32 KB the format has is
    /// copied and given the two bytes of data that may point that far, which is true of any; the copy is what
    /// is checked.
    /// </remarks>
    /// <param name="file">The PNG file.</param>
    /// <param name="chunks">Where its compressed data is: chunks that each have a byte at least.</param>
    /// <param name="length">How many bytes the chunks have together.</param>
    /// <param name="into">An array to put a copy into when one is made and it is long enough, or null. Nothing is written to it when the result is empty.</param>
    private static ReadOnlyMemory<byte> OwnData(byte[] file, List<(int At, int Length)> chunks, int length, byte[]? into)
    {
        if (!StartsAsItShould(file, chunks, length)) return default;
        int method = file[chunks[0].At], flags = chunks[0].Length > 1 ? file[chunks[0].At + 1] : file[chunks[1].At];
        if (chunks.Count == 1 && method == 0x78) return file.AsMemory(chunks[0].At, length);
        byte[] joined = into is not null && into.Length >= length ? into : new byte[length];
        int to = 0;
        foreach (var (at, n) in chunks)
        {
            file.AsSpan(at, n).CopyTo(joined.AsSpan(to));
            to += n;
        }
        // The two bits that say how hard the compressor tried are kept; the five low bits make the pair a multiple of 31.
        flags &= 0xC0;
        joined[0] = 0x78;
        joined[1] = method == 0x78 ? joined[1] : (byte)(flags + (31 - (0x7800 + flags) % 31) % 31);
        return joined.AsMemory(0, length);
    }

    /// <summary>True when the first two bytes of the data are those of compressed data: a method, a window and a check of the two.</summary>
    private static bool StartsAsItShould(byte[] file, List<(int At, int Length)> chunks, long length)
    {
        if (length < 2) return false;
        int method = file[chunks[0].At], flags = chunks[0].Length > 1 ? file[chunks[0].At + 1] : file[chunks[1].At];
        return (method & 0x0F) == 8 && method >> 4 <= 7 && (method << 8 | flags) % 31 == 0;
    }

    /// <summary>
    /// About the most that these samples come to compressed, as near as counting them can tell, which takes a hundredth of the
    /// time of compressing them. It is an estimate and not a bound: samples can be made that take more. It is what their bytes take when each is written in as many bits as it is rare, and an
    /// eighth more for a compressor that does not choose as well as that. (Short repeats that it takes in place of common
    /// bytes cost it a tenth on the grain of a scan.) Longer repeats make it less.
    /// </summary>
    /// <remarks>
    /// Nothing depends on it but which way a picture is read: one it says too little of is compressed here, and its
    /// own data is checked and taken afterwards when that is shorter.
    /// </remarks>
    internal static long MostPacked(ReadOnlySpan<byte> samples)
    {
        // Counted in four tables in turn: in one, equal samples in a row, which flat pictures are, wait for each other.
        Span<int> counts = stackalloc int[4 * 256];
        counts.Clear();
        int i = 0;
        for (; i <= samples.Length - 4; i += 4)
        {
            counts[samples[i]]++;
            counts[256 + samples[i + 1]]++;
            counts[512 + samples[i + 2]]++;
            counts[768 + samples[i + 3]]++;
        }
        for (; i < samples.Length; i++) counts[samples[i]]++;
        for (int value = 0; value < 256; value++) counts[value] += counts[256 + value] + counts[512 + value] + counts[768 + value];
        // Whole numbers only, 256ths of a bit: samples.Length is under 2^19 here, so nothing comes near 63 bits.
        long bits = 0;
        foreach (int count in counts[..256])
            if (count > 0) bits += count * (long)(Log2(samples.Length) - Log2(count));
        long bytes = bits / (8 * 256);
        return Math.Min(bytes + bytes / 8 + 512, CompressedBytes.Most(samples.Length));

        // The logarithm to base 2 in 256ths, rounded down: the whole part is the highest bit, and each squaring gives one bit more.
        static int Log2(int n)
        {
            int log = System.Numerics.BitOperations.Log2((uint)n);
            ulong m = (ulong)n << (31 - log);
            for (int bit = 0; bit < 8; bit++)
            {
                m = m * m >> 31;
                log <<= 1;
                if (m >> 32 == 0) continue;
                m >>= 1;
                log |= 1;
            }
            return log;
        }
    }

    /// <summary>What the checking pass found. A file that is <see cref="Poor"/> was not looked at to its end.</summary>
    private enum Seen { Faulty, InOrder, InOrderAndPoor, Poor }

    /// <summary>Samples compressed as a picture's are: once, and again when that says so.</summary>
    private sealed class Packed
    {
        /// <param name="samples">The samples.</param>
        /// <param name="more">More of them, which come after those.</param>
        /// <param name="room">How long the result may be to be of use: a longer one is measured and not kept. 0 for one that is only measured.</param>
        public Packed(byte[] samples, byte[] more, int room)
        {
            int length = samples.Length + more.Length;
            Level = LevelOfFirstPass(length);
            Data = Once(samples, more, Level, room);
            First = Data.Length;
            Given = length;
            int again = LevelOfSecondPass(length, First);
            if (again == 0) return;
            Level = again;
            Data = Once(samples, more, again, room);
            Given += length;
        }

        /// <summary>The compressed samples, when they are no longer than they may be; how long they are in any case.</summary>
        public UpTo Data { get; }

        /// <summary>What they took the first time, the level of the last time, and how many samples were compressed in all: see <see cref="Compression"/>.</summary>
        public long First { get; }

        /// <inheritdoc cref="First"/>
        public int Level { get; }

        /// <inheritdoc cref="First"/>
        public long Given { get; }

        /// <summary>The compressed samples in an array that is at most a sixth longer than they are: the one they were written to, which fits a small picture, or a copy.</summary>
        public ReadOnlyMemory<byte> Bytes()
        {
            var bytes = Data.Kept.AsMemory(0, (int)Data.Length);
            return Data.Kept.Length - bytes.Length <= bytes.Length / 6 ? bytes : bytes.ToArray();
        }

        private static UpTo Once(byte[] samples, byte[] more, int level, int room)
        {
            var to = new UpTo(room);
            using var deflater = new ZLibStream(to, new ZLibCompressionOptions { CompressionLevel = level }, leaveOpen: true);
            deflater.Write(samples);
            if (more.Length > 0) deflater.Write(more);
            return to;
        }
    }

    /// <summary>
    /// Keeps what is written to it up to a length, and lets go of all of it when more is written: it then only counts. So what
    /// turns out to be longer than the data that is there already does not take more memory than that.
    /// </summary>
    internal sealed class UpTo(int most) : Stream
    {
        private long _length;

        /// <summary>What was written, and perhaps room after it; empty when that is more than was to be kept.</summary>
        public byte[] Kept { get; private set; } = [];

        public override void Write(ReadOnlySpan<byte> bytes)
        {
            long length = _length + bytes.Length;
            if (length > most) Kept = [];
            else
            {
                if (length > Kept.Length)
                {
                    // A small one is written in one go, and fits. Others take twice the room each time, and never more than can be of use.
                    byte[] larger = new byte[_length == 0 ? bytes.Length : Math.Min(Math.Max(length, 2L * Kept.Length), most)];
                    Kept.AsSpan(0, (int)_length).CopyTo(larger);
                    Kept = larger;
                }
                bytes.CopyTo(Kept.AsSpan((int)_length));
            }
            _length = length;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override long Length => _length;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Position { get => _length; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    /// <summary>One of the seven passes of an interlaced image: which pixels it holds, and where its rows are in the decoded data.</summary>
    /// <param name="x">The column of the first pixel of the pass.</param>
    /// <param name="y">The row of the first pixel of the pass.</param>
    /// <param name="dx">The columns from one pixel of the pass to the next.</param>
    /// <param name="dy">The rows from one row of the pass to the next.</param>
    /// <param name="width">Pixels in a row of the pass.</param>
    /// <param name="rowLength">Bytes in a row of the pass, without its filter byte.</param>
    /// <param name="startsAt">Where the rows of the pass start in the decoded data.</param>
    private sealed class Pass(int x, int y, int dx, int dy, int width, int rowLength, long startsAt)
    {
        public int X => x;
        public int Y => y;
        public int Dx => dx;
        public int Dy => dy;
        /// <summary>Pixels in a row of the pass.</summary>
        public int Width => width;
        /// <summary>Bytes in a row of the pass, without its filter byte.</summary>
        public int RowLength => rowLength;
        public Inflated? Source;
        /// <summary>The row of the pass that is being read and the one before it. Empty until <see cref="Open"/>.</summary>
        public byte[] Row = [], Previous = [];

        /// <summary>
        /// Makes the two rows and the reader of the pass. This is done after the size that the header claims has
        /// been checked, so that nothing is made for a picture that is refused.
        /// </summary>
        /// <param name="file">The PNG file.</param>
        /// <param name="data">Where its compressed data is.</param>
        /// <param name="stored">How many bytes the picture has when decoded.</param>
        /// <param name="whole">The whole picture decoded, when it is small enough to be held so.</param>
        public Inflated Open(byte[] file, List<(int At, int Length)> data, long stored, byte[]? whole)
        {
            Row = new byte[rowLength];
            Previous = new byte[rowLength];
            return Source = whole is null ? new Inflated(file, data, startsAt, stored) : new Inflated(whole, (int)startsAt);
        }
    }

    /// <summary>
    /// Filters a row as a PNG file does: the opposite of <see cref="Unfilter"/>. It goes from the last byte to the first, so
    /// the filtered row may be written over the row itself or over the row above.
    /// </summary>
    /// <param name="row">The samples of the row.</param>
    /// <param name="above">The samples of the row above; all zeros for the first row.</param>
    /// <param name="filter">The filter, 0 to 4. A number that is no filter is taken to mean "none", as <see cref="Unfilter"/> takes it.</param>
    /// <param name="bytesPerPixel">How many bytes back the pixel to the left is.</param>
    /// <param name="into">Takes the filtered row, without the byte that says the filter.</param>
    internal static void Filter(ReadOnlySpan<byte> row, ReadOnlySpan<byte> above, int filter, int bytesPerPixel, Span<byte> into)
    {
        for (int i = row.Length - 1; i >= 0; i--)
        {
            // (The first pixel has nothing to its left.)
            int left = i >= bytesPerPixel ? row[i - bytesPerPixel] : 0, aboveLeft = i >= bytesPerPixel ? above[i - bytesPerPixel] : 0;
            into[i] = (byte)(row[i] - filter switch { 1 => left, 2 => above[i], 3 => (left + above[i]) >> 1, 4 => Paeth(left, above[i], aboveLeft), _ => 0 });
        }
    }

    /// <summary>
    /// Undoes the filter of one row, in place. A filter stores each byte as its difference from bytes before
    /// it: the one a pixel to the left, the one above, or both.
    /// </summary>
    /// <param name="row">The row as it is stored; afterwards the samples.</param>
    /// <param name="above">The row above, unfiltered; all zeros for the first row.</param>
    /// <param name="filter">The filter byte of the row. A number that is no filter is taken to mean "none".</param>
    /// <param name="bytesPerPixel">How many bytes back the pixel to the left is.</param>
    internal static void Unfilter(byte[] row, byte[] above, int filter, int bytesPerPixel)
    {
        switch (filter)
        {
            case 1:
                for (int i = bytesPerPixel; i < row.Length; i++) row[i] = (byte)(row[i] + row[i - bytesPerPixel]);
                break;
            case 2:
                int from = 0;
                for (; from <= row.Length - 16; from += 16) (Vector128.Create(row, from) + Vector128.Create(above, from)).CopyTo(row, from);
                for (int i = from; i < row.Length; i++) row[i] = (byte)(row[i] + above[i]);
                break;
            case 3:
                for (int i = 0; i < row.Length; i++)
                {
                    int left = i >= bytesPerPixel ? row[i - bytesPerPixel] : 0;
                    row[i] = (byte)(row[i] + ((left + above[i]) >> 1));
                }
                break;
            case 4:
                for (int i = 0; i < row.Length; i++)
                {
                    int left = i >= bytesPerPixel ? row[i - bytesPerPixel] : 0, aboveLeft = i >= bytesPerPixel ? above[i - bytesPerPixel] : 0;
                    row[i] = (byte)(row[i] + Paeth(left, above[i], aboveLeft));
                }
                break;
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    /// <summary>Turns a row of samples as PNG stores them into 8-bit grey or RGB samples and 8-bit opacity.</summary>
    private sealed class Samples(
        byte[] file, int bitDepth, int colorType, (int At, int Length) palette, (int At, int Length) transparency,
        int keyGray, int keyR, int keyG, int keyB, bool hasAlpha)
    {
        private readonly int _max = (1 << bitDepth) - 1;

        // Sample value at full precision (used for palette indices and colour keys).
        private int Sample(byte[] row, int index)
        {
            if (bitDepth == 8) return row[index];
            if (bitDepth == 16) return row[index * 2] << 8 | row[index * 2 + 1];
            int bit = index * bitDepth;
            return (row[bit / 8] >> (8 - bitDepth - bit % 8)) & _max;
        }

        /// <summary>The highest sample of an unfiltered row of samples of 8 bits or fewer, one a pixel, or <paramref name="top"/> if that is higher.</summary>
        /// <remarks>
        /// Looked for apart from <see cref="Convert"/>: one more comparison for each pixel there cost up to a sixth of
        /// the reading of a flat picture. For samples of 8 bits the runtime's own search is used, which is compiled
        /// already when the first picture of a program is read.
        /// </remarks>
        public int Highest(byte[] row, int width, int top)
        {
            if (bitDepth < 8) return top == _max ? top : HighestOfPacked(row, width, top);
            // (Each step finds a higher one, so there are at most 255 in a picture.)
            var left = row.AsSpan(0, width);
            for (int at; (at = left.IndexOfAnyExceptInRange((byte)0, (byte)top)) >= 0; left = left[(at + 1)..]) top = left[at];
            return top;
        }

        // The same for samples of 1, 2 or 4 bits, sixteen bytes at a step. The bits after the last pixel are no sample.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private int HighestOfPacked(byte[] row, int width, int top)
        {
            int whole = (int)((long)width * bitDepth / 8), x = 0;
            if (whole >= 16)
            {
                var highest = Vector128<byte>.Zero;
                var one = Vector128.Create((byte)_max);
                for (int i = 0; i < whole; i += 16)
                {
                    // (The last step takes the last sixteen whole bytes, some of them a second time. Two bytes are
                    // shifted together, which is one instruction; what one gets of the other is masked out.)
                    var some = Vector128.Create(row, Math.Min(i, whole - 16)).AsUInt16();
                    for (int shift = 0; shift < 8; shift += bitDepth) highest = Vector128.Max(highest, Vector128.ShiftRightLogical(some, shift).AsByte() & one);
                }
                if (Vector128.GreaterThanAny(highest, Vector128.Create((byte)top)))
                    for (int k = 0; k < 16; k++) top = Math.Max(top, highest[k]);
                x = whole * 8 / bitDepth;
            }
            for (; x < width; x++) top = Math.Max(top, Sample(row, x));
            return top;
        }

        // What a sample of less than 8 bits is as one of 8: the same part of 255 as it is of its own largest value.
        private readonly byte[] _eightBits = bitDepth < 8 ? Enumerable.Range(0, 1 << bitDepth).Select(v => (byte)(v * 255 / ((1 << bitDepth) - 1))).ToArray() : [];

        private byte To8(int v) => bitDepth == 8 ? (byte)v : bitDepth == 16 ? (byte)(v >> 8) : _eightBits[v];

        /// <summary>The opacity of each pixel of an unfiltered row of a grey or RGB picture of 8 bits or fewer with a transparent colour.</summary>
        public void Opacity(byte[] row, int width, byte[] alpha)
        {
            for (int x = 0; x < width; x++)
                alpha[x] = (colorType == 0 ? Sample(row, x) == keyGray : row[x * 3] == keyR && row[x * 3 + 1] == keyG && row[x * 3 + 2] == keyB) ? (byte)0 : (byte)255;
        }

        /// <param name="row">One row of the image, unfiltered.</param>
        /// <param name="width">Pixels in the row.</param>
        /// <param name="pixels">Takes one or three bytes for each pixel.</param>
        /// <param name="alpha">Takes one byte for each pixel of an image with transparency.</param>
        public void Convert(byte[] row, int width, byte[] pixels, byte[] alpha)
        {
            switch (colorType)
            {
                case 0:
                    if (bitDepth == 8 && !hasAlpha)
                    {
                        row.AsSpan(0, width).CopyTo(pixels);
                        break;
                    }
                    for (int x = 0; x < width; x++)
                    {
                        int gray = Sample(row, x);
                        pixels[x] = To8(gray);
                        if (hasAlpha) alpha[x] = gray == keyGray ? (byte)0 : (byte)255;
                    }
                    break;
                case 2:
                    if (bitDepth == 8 && !hasAlpha)
                    {
                        row.AsSpan(0, width * 3).CopyTo(pixels);
                        break;
                    }
                    for (int x = 0; x < width; x++)
                    {
                        int r = Sample(row, x * 3), g = Sample(row, x * 3 + 1), b = Sample(row, x * 3 + 2);
                        pixels[x * 3] = To8(r); pixels[x * 3 + 1] = To8(g); pixels[x * 3 + 2] = To8(b);
                        if (hasAlpha) alpha[x] = r == keyR && g == keyG && b == keyB ? (byte)0 : (byte)255;
                    }
                    break;
                case 3:
                    for (int x = 0; x < width; x++)
                    {
                        int index = Sample(row, x);
                        // A pixel that names a colour the palette does not have is black.
                        bool known = index * 3 + 2 < palette.Length;
                        pixels[x * 3] = known ? file[palette.At + index * 3] : (byte)0;
                        pixels[x * 3 + 1] = known ? file[palette.At + index * 3 + 1] : (byte)0;
                        pixels[x * 3 + 2] = known ? file[palette.At + index * 3 + 2] : (byte)0;
                        if (hasAlpha) alpha[x] = index < transparency.Length ? file[transparency.At + index] : (byte)255;
                    }
                    break;
                case 4:
                    for (int x = 0; x < width; x++)
                    {
                        pixels[x] = To8(Sample(row, x * 2));
                        alpha[x] = To8(Sample(row, x * 2 + 1));
                    }
                    break;
                case 6:
                    if (bitDepth == 8)
                    {
                        for (int x = 0; x < width; x++)
                        {
                            pixels[x * 3] = row[x * 4]; pixels[x * 3 + 1] = row[x * 4 + 1]; pixels[x * 3 + 2] = row[x * 4 + 2];
                            alpha[x] = row[x * 4 + 3];
                        }
                        break;
                    }
                    for (int x = 0; x < width; x++)
                    {
                        for (int c = 0; c < 3; c++) pixels[x * 3 + c] = To8(Sample(row, x * 4 + c));
                        alpha[x] = To8(Sample(row, x * 4 + 3));
                    }
                    break;
            }
        }
    }

    /// <summary>The content of the IDAT chunks of a PNG file, one after another, as one stream to read from.</summary>
    /// <param name="file">The PNG file.</param>
    /// <param name="chunks">Where its compressed data is.</param>
    /// <param name="skip">How many bytes to pass over first.</param>
    /// <param name="lastByteAlone">
    /// True for the checking pass: the last byte of the last chunk is given by itself, and only when it is asked
    /// for. Data that ends before its last byte never asks for it, and data that does not end there asks for more.
    /// As much is given at once as is asked for, so that small chunks cost no more than putting them together. A picture is never read for its pixels so: it would be read
    /// to its end where it was refused before, when its rows are followed by a wrong sum.
    /// </param>
    internal sealed class Chunks(byte[] file, List<(int At, int Length)> chunks, int skip, bool lastByteAlone = false) : Stream
    {
        private int _chunk, _at, _toSkip = skip;
        private bool _askedForMore;

        /// <summary>How many bytes have been given so far.</summary>
        public long Given { get; private set; }

        /// <summary>No more bytes than this are given at once. Whoever reads then asks again when it has used them, so <see cref="Given"/> says how far it is, to this many bytes.</summary>
        public int Most { get; set; } = int.MaxValue;

        /// <summary>True when every byte was asked for and nothing after the last.</summary>
        public bool AllWasNeededAndNoMore => _chunk == chunks.Count && !_askedForMore;

        /// <summary>True when at most this many bytes have not been given yet.</summary>
        public bool HasNoMoreThan(int bytes)
        {
            long left = -_at;
            for (int i = _chunk; i < chunks.Count && left <= bytes; i++) left += chunks[i].Length;
            return left <= bytes;
        }

        public override int Read(Span<byte> buffer)
        {
            int given = 0;
            if (buffer.Length > Most) buffer = buffer[..Most];
            while (_chunk < chunks.Count)
            {
                var (at, length) = chunks[_chunk];
                int left = length - _at;
                if (left == 0)
                {
                    _chunk++;
                    _at = 0;
                    continue;
                }
                if (_toSkip > 0)
                {
                    int skipped = Math.Min(_toSkip, left);
                    _at += skipped;
                    _toSkip -= skipped;
                    continue;
                }
                if (buffer.Length == 0) return 0;
                int n = Math.Min(left, buffer.Length);
                bool last = _chunk == chunks.Count - 1;
                if (lastByteAlone && last && n == left && (n > 1 || given > 0)) n--;
                file.AsSpan(at + _at, n).CopyTo(buffer);
                _at += n;
                given += n;
                Given += n;
                if (_at == length && last) _chunk++;
                if (!lastByteAlone || last || n == buffer.Length) return given;
                buffer = buffer[n..];
            }
            if (given > 0) return given;
            if (buffer.Length > 0) _askedForMore = true;
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// The decoded data of a PNG image, read a piece at a time from a given place on. It is asked for the
    /// bytes the picture has and for no more, so what a file expands to is bounded by what its header claims,
    /// which has been checked against the limits.
    /// </summary>
    private sealed class Inflated : IDisposable
    {
        private readonly byte[] _file;
        private readonly List<(int At, int Length)> _chunks;
        private readonly long _needed;
        private readonly byte[] _piece;
        private readonly bool _summed;
        private readonly Chunks? _source;
        private uint _sum = 1;
        private Stream _inflater;
        private bool _secondTry;
        private long _got;
        private int _at, _end;

        /// <summary>How many bytes of the file's data have been handed to the inflater; 0 for data that is read the second way.</summary>
        public long Given => _source?.Given ?? 0;

        /// <param name="file">The PNG file.</param>
        /// <param name="chunks">Where its compressed data is.</param>
        /// <param name="skip">How many decoded bytes to pass over first.</param>
        /// <param name="needed">How many decoded bytes the picture has. No more are ever asked for.</param>
        /// <param name="summed">True to add up the decoded bytes on the way, for <see cref="SumAtTheEnd"/>.</param>
        public Inflated(byte[] file, List<(int At, int Length)> chunks, long skip, long needed, bool summed = false)
        {
            (_file, _chunks, _needed, _summed) = (file, chunks, needed, summed);
            // A small picture is read in one piece of its own length, so that it costs what a small picture should.
            _piece = new byte[(int)Math.Min(PieceLength, Math.Max(1, needed))];
            // Compressed data starts with two bytes that say how it was made, and one bit of the second says
            // that a dictionary is needed to expand it. PNG has no dictionaries. The inflater answers such data
            // with a ZLibException, which it also throws for faults that are not in the data, so it is not
            // caught: the bit is looked at here, and data that has it is read the second way from the start.
            if (AsksForADictionary(file, chunks))
            {
                _secondTry = true;
                _inflater = new DeflateStream(new Chunks(file, chunks, 2), CompressionMode.Decompress);
            }
            else _inflater = new ZLibStream(_source = new Chunks(file, chunks, 0), CompressionMode.Decompress);
            try
            {
                while (skip > 0)
                {
                    if (_at == _end) Fill();
                    int n = (int)Math.Min(skip, _end - _at);
                    _at += n;
                    skip -= n;
                }
            }
            catch
            {
                // The data ended or was damaged before the place to start at. Whoever asked for this reader
                // never gets it, so the inflater is given back here; the error goes on as it is.
                _inflater.Dispose();
                throw;
            }
        }

        /// <summary>
        /// A reader for the checking pass over the chunks as they lie in the file, which works in a given array and makes none:
        /// the data has to be in order as it stands, and nothing is tried a second way.
        /// </summary>
        public Inflated(Chunks alone, long needed, byte[] piece)
        {
            (_file, _chunks, _needed, _secondTry, _piece) = ([], [], needed, true, piece);
            _inflater = new ZLibStream(alone, CompressionMode.Decompress);
        }

        /// <summary>After the last byte of the picture: true when the compressed data ends there, checksum and all, with its last byte.</summary>
        public bool Ends(Chunks compressed)
        {
            int more;
            try { more = _inflater.Read(_piece, 0, 1); }
            catch (InvalidDataException) { return false; }
            return more == 0 && compressed.AllWasNeededAndNoMore;
        }

        /// <summary>
        /// After the last byte of a picture that was read for its pixels: the sum its compressed data ends with, when
        /// that data was read as it stands, ends there, sum and all, and all of it was needed; or null. There may
        /// still be bytes after the sum that the inflater was given and did not need: see <see cref="OnlyAtTheEnd"/>.
        /// </summary>
        /// <remarks>
        /// The reader of the pixels is given its data as it always was, so that a damaged file is loaded or refused as
        /// it always was; its last byte cannot be held back, as the checking pass does it. The inflater says that the
        /// data ended and that its sum is right, and not where. But the sum is known here too: when it is the last
        /// four bytes of the data and is nowhere else in it, that is where the data ended. (That other bytes of a
        /// file in order are its sum by chance happens once in four thousand files of a megabyte. Such a picture is
        /// held as it was before.) Nothing is expanded for this but what is left of the data, which has to be short.
        /// </remarks>
        public uint? SumAtTheEnd()
        {
            if (_secondTry || !_source!.HasNoMoreThan(MostAfterTheRows)) return null;
            int more;
            try { more = _inflater.Read(_piece, 0, 1); }
            catch (InvalidDataException) { return null; }
            return more == 0 && _source.AllWasNeededAndNoMore ? _sum : null;
        }

        /// <summary>Passes over the next decoded bytes.</summary>
        public void Skip(long count)
        {
            while (count > 0)
            {
                if (_at == _end) Fill();
                int n = (int)Math.Min(count, _end - _at);
                _at += n;
                count -= n;
            }
        }

        /// <summary>A reader of data that is decoded already, from a given place on.</summary>
        public Inflated(byte[] decoded, int from)
        {
            (_file, _chunks, _needed, _got) = ([], [], decoded.Length, decoded.Length);
            _piece = decoded;
            (_at, _end) = (from, decoded.Length);
            _inflater = Stream.Null;
        }

        /// <summary>True when the second byte of the compressed data has the bit that asks for a dictionary.</summary>
        internal static bool AsksForADictionary(byte[] file, List<(int At, int Length)> chunks)
        {
            Span<byte> start = stackalloc byte[2];
            using var data = new Chunks(file, chunks, 0);
            int got = data.Read(start);
            if (got == 1) got += data.Read(start[1..]);
            return got == 2 && (start[1] & 0x20) != 0;
        }

        public int ReadByte()
        {
            if (_at == _end) Fill();
            return _piece[_at++];
        }

        /// <summary>Fills the buffer with the next decoded bytes.</summary>
        /// <exception cref="PdfNotSupportedException">The data ends, or stops being compressed data, before the buffer is full.</exception>
        public void Read(Span<byte> buffer)
        {
            while (buffer.Length > 0)
            {
                if (_at == _end) Fill();
                int n = Math.Min(buffer.Length, _end - _at);
                _piece.AsSpan(_at, n).CopyTo(buffer);
                _at += n;
                buffer = buffer[n..];
            }
        }

        private void Fill()
        {
            int want = (int)Math.Min(_piece.Length, _needed - _got);
            int n = 0;
            while (want > 0)
            {
                // InvalidDataException is how the inflater says that what it reads is not compressed data, or
                // stops being it part of the way. That is damage in the file, and the only exception that is
                // taken for it; nothing else is caught. (The one other answer the inflater has for data, to
                // data that asks for a dictionary, is seen to where the inflater is made.)
                try { n = _inflater.Read(_piece, 0, want); }
                catch (InvalidDataException) { n = 0; }
                if (n > 0 || _got > 0 || _secondTry) break;
                // Nothing could be read at all. Some programs leave out the two bytes that compressed data
                // starts with, so it is tried once more without them.
                _secondTry = true;
                _inflater.Dispose();
                _inflater = new DeflateStream(new Chunks(_file, _chunks, 2), CompressionMode.Decompress);
            }
            if (n == 0)
                throw new PdfNotSupportedException($"PNG image data is truncated: the image has {Number(_needed)} bytes when decoded, and its compressed data ends or is damaged after {Number(_got)}.");
            if (_summed) _sum = Adler(_sum, _piece.AsSpan(0, n));
            _got += n;
            _at = 0;
            _end = n;
        }

        public void Dispose() => _inflater.Dispose();
    }

    /// <summary>
    /// Compresses the samples of an image as they are made, row by row.
    /// </summary>
    /// <remarks>
    /// The compressor is given whole pieces of <see cref="PieceLength"/> bytes, whatever the length of a row,
    /// and what is left at the end. That is what makes the result the bytes that compressing all the samples
    /// in one go gives, which is what the library did before it read images row by row: the compressor takes
    /// its input in steps of half that length, and chooses differently, now and then, when a step gets less
    /// than it asked for. The test PngsAreCompressedAsOneGoAtTheirLevelCompressesThem holds this. Which level the
    /// compressor has is decided in <see cref="Read"/>.
    /// </remarks>
    private sealed class Deflated : IDisposable
    {
        private readonly CompressedBytes _compressed;
        private readonly ZLibStream _deflater;
        private readonly byte[] _piece;
        private int _used;
        private long _left;

        /// <param name="length">How many bytes it will be given in all.</param>
        /// <param name="mayHold">How many bytes the compressed data may take at one moment, if it can be held in that.</param>
        /// <param name="level">The level of the compressor, 0 to 9.</param>
        public Deflated(long length, long mayHold, int level)
        {
            _left = length;
            _piece = new byte[(int)Math.Min(PieceLength, Math.Max(1, length))];
            _compressed = new CompressedBytes(length, mayHold);
            _deflater = new ZLibStream(_compressed, new ZLibCompressionOptions { CompressionLevel = level }, leaveOpen: true);
        }

        /// <summary>How many bytes have been given to the compressor.</summary>
        public long Given { get; private set; }

        /// <summary>How many bytes the compressor has written so far.</summary>
        public long Length => _compressed.Length;

        public void Write(ReadOnlySpan<byte> row)
        {
            while (row.Length > 0)
            {
                int taken = Math.Min(row.Length, _piece.Length - _used);
                row[..taken].CopyTo(_piece.AsSpan(_used));
                _used += taken;
                row = row[taken..];
                if (_used == _piece.Length) Flush();
            }
        }

        private void Flush()
        {
            if (_used == 0) return;
            _deflater.Write(_piece, 0, _used);
            Given += _used;
            _left -= _used;
            _used = 0;
            // What is still to come says how long the result can become, and so how it is best held.
            _compressed.StillToCome(_left);
        }

        /// <summary>Ends the compressed data and says how long it is. <see cref="Finish"/> may follow, or nothing.</summary>
        public long End()
        {
            Flush();
            _deflater.Dispose();
            return _compressed.Length;
        }

        /// <summary>Ends the compressed data and gives it.</summary>
        public ReadOnlyMemory<byte> Finish()
        {
            Flush();
            _deflater.Dispose();
            return _compressed.Finish();
        }

        /// <summary>How many bytes the compressed data holds: nothing once this is disposed.</summary>
        public long Held => _compressed.Held;

        /// <summary>Ends the compressor and lets go of the compressed data; what <see cref="Finish"/> gave stays as it is.</summary>
        public void Dispose()
        {
            _deflater.Dispose();
            _compressed.Release();
        }
    }
}

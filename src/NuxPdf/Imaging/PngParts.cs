using System.Buffers.Binary;

namespace NuxPdf.Imaging;

/// <summary>
/// Leaves out of a PNG file what is not the picture: texts, the time, Exif data, chunks of other programs, the further
/// pictures of an animation, and everything after the end of the image. For an export that holds pictures as files; into
/// a PDF go the samples only.
/// </summary>
/// <remarks>Written from the PNG specification (third edition, 5.3 and 11).</remarks>
internal static class PngParts
{
    /// <summary>The file, itself where there is nothing to leave out, with the chunks that say how the picture looks.</summary>
    /// <param name="file">A PNG file that <see cref="PngReader"/> has read. It is not changed.</param>
    public static ReadOnlyMemory<byte> OnlyThePicture(byte[] file)
    {
        const int signature = 8;
        var kept = new List<(int At, int Length)>();
        int from = 0, p = signature;
        bool ownEnd = false;
        while (p + 8 <= file.Length)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(p));
            var kind = file.AsSpan(p + 4, 4);
            if (kind.SequenceEqual("IEND"u8))
            {
                // The end has no content. One that claims some is written as it should be.
                ownEnd = length > 0;
                Keep(ownEnd ? p : Math.Min(p + 12, file.Length));
                return Put();
            }
            // Longer than the rest of the file: the chunks end here, as they do for PngReader, which had the whole picture.
            if (length > (uint)(file.Length - p - 8)) break;
            // The checksum can be cut off.
            int next = (int)Math.Min(p + 12L + length, file.Length);
            if (!Stays(kind, length))
            {
                Keep(p);
                from = next;
            }
            p = next;
        }
        Keep(p);
        return Put();

        void Keep(int to)
        {
            if (to > from) kept.Add((from, to - from));
            from = to;
        }

        ReadOnlyMemory<byte> Put()
        {
            if (!ownEnd && kept is [var all] && all.Length == file.Length) return file;
            ReadOnlySpan<byte> end = ownEnd ? [0, 0, 0, 0, (byte)'I', (byte)'E', (byte)'N', (byte)'D', 0xAE, 0x42, 0x60, 0x82] : [];
            int size = end.Length;
            foreach (var (_, length) in kept) size += length;
            var result = new byte[size];
            int to = 0;
            foreach (var (at, length) in kept)
            {
                Buffer.BlockCopy(file, at, result, to, length);
                to += length;
            }
            end.CopyTo(result.AsSpan(to));
            return result;
        }
    }

    /// <summary>
    /// Whether a chunk says how the picture looks. The small ones among them have a length of their own; one of another
    /// length is damaged or holds something else, and programs pass over it.
    /// </summary>
    private static bool Stays(ReadOnlySpan<byte> kind, uint length) =>
        kind.SequenceEqual("IDAT"u8) || kind.SequenceEqual("IHDR"u8) || kind.SequenceEqual("PLTE"u8)
        || (kind.SequenceEqual("tRNS"u8) && length <= 256)
        || kind.SequenceEqual("iCCP"u8)
        || (kind.SequenceEqual("gAMA"u8) && length == 4)
        || (kind.SequenceEqual("cHRM"u8) && length == 32)
        || (kind.SequenceEqual("sRGB"u8) && length == 1)
        || (kind.SequenceEqual("cICP"u8) && length == 4)
        || (kind.SequenceEqual("sBIT"u8) && length <= 4)
        || (kind.SequenceEqual("bKGD"u8) && length <= 6)
        || (kind.SequenceEqual("pHYs"u8) && length == 9);
}

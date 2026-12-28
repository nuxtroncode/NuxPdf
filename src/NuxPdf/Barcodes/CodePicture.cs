using System.Buffers.Binary;
using System.IO.Compression;
using NuxPdf.Imaging;

namespace NuxPdf.Barcodes;

/// <summary>Makes a picture of a code, for the export to RTF.</summary>
internal static class CodePicture
{
    /// <summary>How many pixels a square of the code has each way: a byte of the picture, which has a bit for each pixel.</summary>
    private const int Pixels = 8;

    /// <summary>A PNG file in black and white, and how many pixels it has across and down.</summary>
    public static (byte[] File, int Width, int Height) Png(int across, int down, Func<int, int, bool> dark)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            // Each line begins with a byte that says how it is written: 0, as it is.
            var line = new byte[1 + across];
            for (int y = 0; y < down; y++)
            {
                for (int x = 0; x < across; x++) line[1 + x] = dark(x, y) ? (byte)0 : (byte)0xFF;
                for (int i = 0; i < Pixels; i++) zlib.Write(line);
            }
        }
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, across * Pixels);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), down * Pixels);
        head[8] = 1;   // a bit for each pixel; the zeros after it say shades of gray and nothing special
        return ([137, .. "PNG\r\n"u8, 26, 10, .. Chunk("IHDR"u8, head), .. Chunk("IDAT"u8, packed.ToArray()), .. Chunk("IEND"u8, [])], across * Pixels, down * Pixels);
    }

    private static byte[] Chunk(ReadOnlySpan<byte> kind, byte[] content)
    {
        byte[] chunk = [0, 0, 0, 0, .. kind, .. content, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(chunk, content.Length);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(content.Length + 8), PngReader.Crc(chunk, 4, content.Length + 8));
        return chunk;
    }
}

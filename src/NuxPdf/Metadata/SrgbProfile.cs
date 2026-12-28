using System.Buffers.Binary;
using System.Text;

namespace NuxPdf;

/// <summary>
/// The colour space sRGB as an ICC profile (ICC.1:2001-04), made from the published numbers: the primaries and the white
/// point of IEC 61966-2-1, brought to the white point of ICC profiles with the Bradford matrix, and its transfer curve.
/// </summary>
internal static class SrgbProfile
{
    // X, Y and Z of red, green and blue in 65536ths. Together they are the white point of ICC profiles to the last digit.
    private static readonly int[] White = [63190, 65536, 54061], Red = [28576, 14581, 912], Green = [25239, 46983, 6361], Blue = [9375, 3972, 46788];

    public static byte[] Make()
    {
        var tags = new (string Name, byte[] Data)[]
        {
            ("desc", Description("sRGB (made by NuxPdf)")), ("cprt", [.. "text\0\0\0\0No rights reserved.\0"u8]),
            ("wtpt", Xyz(White)), ("rXYZ", Xyz(Red)), ("gXYZ", Xyz(Green)), ("bXYZ", Xyz(Blue)), ("rTRC", Curve()),
        };
        // The three colours have one curve: the tags for green and blue lead to that for red.
        int count = tags.Length + 2, at = 128 + 4 + 12 * count;
        var directory = new List<(string Name, int At, int Length)>();
        var data = new MemoryStream();
        foreach (var (name, bytes) in tags)
        {
            directory.Add((name, at + (int)data.Length, bytes.Length));
            data.Write(bytes);
            while (data.Length % 4 != 0) data.WriteByte(0);
        }
        directory.Add(directory[^1] with { Name = "gTRC" });
        directory.Add(directory[^1] with { Name = "bTRC" });

        var file = new byte[at + data.Length];
        void Number(int place, int value) => BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(place), value);
        void Text(int place, string value) => Encoding.ASCII.GetBytes(value, file.AsSpan(place));
        Number(0, file.Length);
        Number(8, 0x02400000); // version 2.4
        Text(12, "mntrRGB XYZ ");
        new byte[] { 0x07, 0xEA, 0, 12, 0, 28 }.CopyTo(file, 24); // 28 December 2026: the same on every save
        Text(36, "acsp");
        for (int i = 0; i < 3; i++) Number(68 + 4 * i, White[i]);
        Number(128, count);
        for (int i = 0; i < count; i++)
        {
            Text(132 + 12 * i, directory[i].Name);
            Number(136 + 12 * i, directory[i].At);
            Number(140 + 12 * i, directory[i].Length);
        }
        data.ToArray().CopyTo(file, at);
        return file;
    }

    private static byte[] Xyz(int[] of)
    {
        var tag = new byte[20];
        "XYZ "u8.CopyTo(tag);
        for (int i = 0; i < 3; i++) BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(8 + 4 * i), of[i]);
        return tag;
    }

    // One number for each value of a byte: those are met exactly, and between them the curve is as good as straight.
    private static byte[] Curve()
    {
        var tag = new byte[12 + 2 * 256];
        "curv"u8.CopyTo(tag);
        BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(8), 256);
        for (int i = 0; i < 256; i++)
        {
            double v = i / 255.0, linear = v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            BinaryPrimitives.WriteUInt16BigEndian(tag.AsSpan(12 + 2 * i), (ushort)Math.Round(linear * 65535));
        }
        return tag;
    }

    // In ASCII; the parts for Unicode and for Macintosh are there and empty.
    private static byte[] Description(string text)
    {
        var tag = new byte[12 + text.Length + 1 + 8 + 3 + 67];
        "desc"u8.CopyTo(tag);
        BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(8), text.Length + 1);
        Encoding.ASCII.GetBytes(text, tag.AsSpan(12));
        return tag;
    }
}

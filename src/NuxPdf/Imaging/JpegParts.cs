using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace NuxPdf.Imaging;

/// <summary>
/// Leaves out of a JPEG file what is not the picture: Exif and XMP data with the place and the time of a photo,
/// comments, the segments of other programs, previews, and everything after the end of the image. The coded
/// picture is not touched.
/// </summary>
/// <remarks>
/// <para>
/// Written from ITU T.81 (annex B), the JPEG File Interchange Format (version 1.02), Adobe's technical note 5116
/// (APP14) and the ICC specification (annex B.4, APP2). Of the segments for programs (APPn), three say how the
/// picture looks and stay: JFIF and Adobe, which tell a decoder how the colours are coded, and the colour profile.
/// </para>
/// <para>
/// A part is left out only where nothing that is needed to show the picture can stand in it. Where that is not
/// certain, in a damaged file, the bytes stay, so that no picture is lost.
/// </para>
/// </remarks>
internal static class JpegParts
{
    /// <summary>The bytes of a JFIF segment, and of Adobe's, with the marker and without a preview or anything else that follows.</summary>
    private const int JfifSize = 18, AdobeSize = 16;

    /// <summary>Leaves out of the file what is not the picture, in the array itself.</summary>
    /// <param name="file">A JPEG file, in an array that is used for nothing else. What the result does not cover is no longer of use.</param>
    /// <param name="needed">Where segments start that the picture was described by. If one of them would be left out, nothing is.</param>
    /// <param name="turned">Where the Exif segment starts that says how to turn the picture, or -1.</param>
    /// <returns>The picture, and where in it the segment of <paramref name="turned"/> stood, or -1 if it is still there or there was none.</returns>
    public static (ReadOnlyMemory<byte> Data, int TurnedAt) OnlyThePicture(byte[] file, ReadOnlySpan<int> needed, int turned)
    {
        var (kept, cut, endAt) = Find(file);
        foreach (int at in needed)
            if (!IsIn(kept, at)) return (file, -1);
        if (kept is [var all] && all.Length == file.Length) return (file, -1);

        foreach (var (at, size) in cut)
        {
            BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(at + 2), (ushort)(size - 2));
            if (size == JfifSize) file.AsSpan(at + 16, 2).Clear();   // the width and the height of the preview
        }
        if (endAt >= 0) file[endAt + 1] = 0xD9;   // what starts there does so with a byte of 255 too
        int turnedAt = -1;
        if (turned >= 0 && !IsIn(kept, turned))
        {
            turnedAt = 0;
            foreach (var (at, length) in kept)
                if (at < turned) turnedAt += length;
        }

        // The largest part, which is the coded picture in all but odd files, stays where it is, and the others are
        // moved up to it: so a photo of any size costs no second array and hardly any time.
        int largest = 0;
        for (int i = 1; i < kept.Count; i++)
            if (kept[i].Length > kept[largest].Length) largest = i;
        int start = kept[largest].At, end = start + kept[largest].Length;
        for (int i = largest - 1; i >= 0; i--)
        {
            start -= kept[i].Length;
            Buffer.BlockCopy(file, kept[i].At, file, start, kept[i].Length);
        }
        for (int i = largest + 1; i < kept.Count; i++)
        {
            Buffer.BlockCopy(file, kept[i].At, file, end, kept[i].Length);
            end += kept[i].Length;
        }
        return (file.AsMemory(start, end - start), turnedAt);

        static bool IsIn(List<(int At, int Length)> parts, int at)
        {
            foreach (var part in parts)
                if (at >= part.At && at < part.At + part.Length) return true;
            return false;
        }
    }

    /// <summary>The parts of the file that stay, in order, the segments of which only the first bytes do, and where the end of the image is to be written, or -1.</summary>
    private static (List<(int At, int Length)> Kept, List<(int At, int Size)> Cut, int EndAt) Find(byte[] d)
    {
        var kept = new List<(int At, int Length)>();
        var cut = new List<(int At, int Size)>();
        // What stands from here on stays, up to the next thing that is left out.
        int from = 0;
        // Behind the header of the first scan there is coded data, in which any byte can stand. A damaged file can
        // have a marker there that is none, so a segment has to end where another begins to be taken for one.
        bool coded = false;
        // Where such a marker would have a program go on that takes it for one. In front of that nothing is left out,
        // so that the program still comes to the same bytes, and an end of the image is not taken for that of the
        // picture: it can be the end of a preview that the program steps over.
        int doubt = 0;
        // Whether the frame header was passed, behind which the first scan can come at any time.
        bool framed = false;
        // For each 256 bytes that were looked at from their start for bytes that fill up: where these end. A file can be made
        // of such bytes, and of segments that all end among them.
        const int block = 256;
        int[]? fillEnds = null;

        int p = 2;
        while (p + 1 < d.Length && d[p] == 0xFF && d[p + 1] == 0xD8) p += 2;   // the start of the image, written twice
        while (true)
        {
            int at = NextMarker(d, p);
            if (at + 2 > d.Length) break;
            int marker = d[at + 1];
            if (marker is 0x01 or (>= 0xD0 and <= 0xD7)) { p = at + 2; continue; }   // these have no content
            if (marker == 0xD9 && coded && at >= doubt)
            {
                Keep(at + 2);
                return (kept, cut, -1);
            }
            if (coded && at >= doubt && AnotherPicture(at))
            {
                // Another picture starts, and this one has no end of its own.
                Keep(at + 2);
                return (kept, cut, at);
            }
            int length = at + 4 <= d.Length ? BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at + 2)) : 0;
            long end = at + 2L + length;
            bool segment = marker >= 0xC0 && marker is not (0xD8 or 0xD9 or (>= 0xF0 and <= 0xFD)) && length >= 2 && end <= d.Length;
            if (!segment)
            {
                // In coded data this is not a marker. In front of it, it cannot be told where the next part starts.
                if (!coded) break;
                p = at + 2;
                continue;
            }
            if (marker == 0xDA)
            {
                coded = true;
                p = (int)end;
                continue;
            }

            int stays = Stays(marker, d.AsSpan(at, 2 + length));
            int next = AfterFill((int)end);
            if (next < 0 && coded)
            {
                doubt = Math.Max(doubt, (int)end);
                p = at + 2;
                continue;
            }
            framed |= marker is >= 0xC0 and <= 0xC2;
            if (stays < 2 + length || (next < 0 && marker >= 0xE0))
            {
                if (!coded && (next < 0 || d.AsSpan((int)end, next - (int)end).Contains((byte)0)))
                {
                    // Bytes that belong to nothing follow, as many programs fill up with 0, or the length is wrong. Most
                    // programs go on at the next marker behind the length, some at the first within the segment. They
                    // differ in what counts only where the length covers a part of the picture.
                    bool filled = next >= 0;
                    next = NextTrueMarker((int)end);
                    if (LeadsOn(at + 4, (int)end, next, scanCounts: framed && !filled)) break;
                }
                if (at >= doubt)
                {
                    Keep(at + stays);
                    if (stays is > 0 && stays < 2 + length) cut.Add((at, stays));
                    from = next;
                    if (next == d.Length && coded && stays == 0)
                    {
                        // Nothing follows the coded data now. A program can lose the end of the data where no marker
                        // follows it, so the end of the image is written where the segment was.
                        from = at;
                        Keep(at + 2);
                        return (kept, cut, at);
                    }
                }
            }
            else next = (int)end;
            p = next;
        }
        Keep(d.Length);
        return (kept, cut, -1);

        void Keep(int to)
        {
            if (to > from) kept.Add((from, to - from));
            from = to;
        }

        // Where the next marker is of a segment that may stand between the scans of a picture, or before them, when nothing
        // but bytes that fill up stands in front of it: 255, of which there may be any number (ITU T.81, B.1.1.2), and
        // 0, which programs write as well. The length of the file where that ends, and -1 where something else stands.
        int AfterFill(int at)
        {
            int stop = FillEnd(at);
            if (stop == d.Length) return stop;
            if (stop == at || d[stop - 1] != 0xFF) return -1;
            return AnotherPicture(stop - 1) || d[stop] is >= 0xC0 and <= 0xFE and not (0xD8 or (>= 0xD0 and <= 0xD7) or (>= 0xF0 and <= 0xFD)) ? stop - 1 : -1;
        }

        // The first byte from a place on that is neither 0 nor 255, or the length of the file. What lies behind the 256 bytes the
        // place is in is looked at once, however many places are asked for and in whatever order.
        int FillEnd(int at)
        {
            int edge = Math.Min((at / block + 1) * block, d.Length);
            int stop = d.AsSpan(at, edge - at).IndexOfAnyExcept((byte)0, (byte)0xFF);
            if (stop >= 0) return at + stop;
            if (edge == d.Length) return edge;
            fillEnds ??= new int[d.Length / block + 1];
            int first = edge / block, next = first;
            for (stop = -1; stop < 0; next++)
            {
                int start = next * block;
                if (start >= d.Length) stop = d.Length;
                else if (fillEnds[next] > 0) stop = fillEnds[next];
                else
                {
                    int found = d.AsSpan(start, Math.Min(block, d.Length - start)).IndexOfAnyExcept((byte)0, (byte)0xFF);
                    if (found >= 0) stop = start + found;
                }
            }
            for (int i = first; i < next && i < fillEnds.Length; i++) fillEnds[i] = stop;
            return stop;
        }

        bool AnotherPicture(int at) => at + 4 <= d.Length && d[at + 1] == 0xD8 && d[at + 2] == 0xFF && d[at + 3] is (0xDB or (>= 0xE0 and <= 0xEF));

        // Whether a part of the picture can stand within a segment that says it ends at a place: whether a segment that starts
        // in front of that place goes exactly to the next marker behind it. None of a preview does, since its scan stands
        // in between, and hardly ever do two bytes in the notes of a camera that look like a marker. Behind the frame
        // header a scan can be that of the picture itself, if it does not end there and the length ends within it.
        bool LeadsOn(int start, int end, int next, bool scanCounts)
        {
            for (int m = end - 1; m >= start; m--)
            {
                if (d[m] != 0xFF || m + 4 > d.Length) continue;
                int marker = d[m + 1];
                if (marker == 0xD9) scanCounts = false;
                if (marker == 0xDA && scanCounts) return true;
                if (marker is >= 0xC0 and <= 0xFE and not ((>= 0xD0 and <= 0xDA) or (>= 0xF0 and <= 0xFD))
                    && m + 2 + BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(m + 2)) == next) return true;
            }
            return false;
        }

        // The next marker of a kind that is in use, or the end of the file.
        int NextTrueMarker(int at)
        {
            while ((at = NextMarker(d, at)) < d.Length && d[at + 1] < 0xC0) at += 2;
            return at;
        }
    }

    /// <summary>How many of the first bytes of a segment stay: all, those that say how the colours are coded, or none.</summary>
    private static int Stays(int marker, ReadOnlySpan<byte> segment)
    {
        var content = segment[4..];
        return marker switch
        {
            // Behind the numbers of a JFIF segment there can be a preview.
            0xE0 when content.StartsWith("JFIF\0"u8) => Math.Min(segment.Length, JfifSize),
            0xE2 when content.StartsWith("ICC_PROFILE\0"u8) => segment.Length,
            0xEE when content.StartsWith("Adobe"u8) => Math.Min(segment.Length, AdobeSize),
            (>= 0xE0 and <= 0xEF) or 0xFE => 0,
            _ => segment.Length,
        };
    }

    /// <summary>Where the next marker starts: a byte of 255 with one behind it that is neither 255 nor 0, which stands for a 255 in coded data. The length of the file if there is none.</summary>
    // Compiled for good at once: this looks at every byte of the coded picture, mostly in one call.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int NextMarker(byte[] d, int from)
    {
        int at = from;
        if (Vector256.IsHardwareAccelerated)
        {
            // 32 bytes at a time, each beside the one that follows it. One byte in some 250 of a photo is 255, and
            // nearly all of those have a 0 behind them, so looking for 255 alone would stop far too often.
            ref byte data = ref MemoryMarshal.GetArrayDataReference(d);
            var all = Vector256<byte>.AllBitsSet;
            for (; at < d.Length - Vector256<byte>.Count; at += Vector256<byte>.Count)
            {
                var here = Vector256.LoadUnsafe(ref data, (nuint)at);
                var behind = Vector256.LoadUnsafe(ref data, (nuint)at + 1);
                var none = Vector256.Equals(behind, Vector256<byte>.Zero) | Vector256.Equals(behind, all);
                uint found = Vector256.AndNot(Vector256.Equals(here, all), none).ExtractMostSignificantBits();
                if (found != 0) return at + BitOperations.TrailingZeroCount(found);
            }
        }
        for (; at + 1 < d.Length; at++)
            if (d[at] == 0xFF && d[at + 1] is not (0 or 0xFF)) return at;
        return d.Length;
    }

    /// <summary>An Exif segment that says how to turn the picture, and nothing else.</summary>
    /// <param name="orientation">1 to 8, as Exif counts them (tag 274).</param>
    public static byte[] Turned(int orientation) =>
    [
        0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8,
        .. "MM"u8, 0, 42, 0, 0, 0, 8,
        0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0,
        0, 0, 0, 0,
    ];
}

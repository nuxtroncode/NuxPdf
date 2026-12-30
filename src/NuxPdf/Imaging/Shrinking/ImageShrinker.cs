using System.IO.Compression;
using System.Runtime.InteropServices;

namespace NuxPdf.Imaging.Shrinking;

/// <summary>Makes the data of a picture anew with fewer pixels, for <see cref="PdfDocument.MaxImageResolution"/> (NUXPDF-246).</summary>
/// <remarks>
/// What is written is never longer than what was there: both methods give null in place of data that is, and hold no more of it than that on
/// the way. Only whole numbers are used, so that every machine gives the same bytes, which <see cref="PdfDocument.Reproducible"/> asks for.
/// </remarks>
internal static class ImageShrinker
{
    /// <summary>The quality of a photo that is written: there is little to see of it at the size it is made for.</summary>
    internal const int Quality = 85;

    /// <summary>What the coefficients of a JPEG file in several scans may take: those of a photo of 48 megapixels as cameras code colours take 144 MB.</summary>
    internal const long MostForScans = 160_000_000;

    /// <summary>Makes a JPEG picture smaller. Its colours stay coded as they are, so the bytes of a colour profile, which no viewer uses, fit as before.</summary>
    /// <param name="file">The file, without what is not the picture.</param>
    /// <param name="toWidth">The new width.</param>
    /// <param name="toHeight">The new height.</param>
    /// <param name="memory">The memory that the photos of a save share.</param>
    /// <returns>The new file, or null where it would not be shorter.</returns>
    /// <exception cref="JpegNotReadException">The file cannot be read to its end.</exception>
    public static ReadOnlyMemory<byte>? Jpeg(ReadOnlyMemory<byte> file, int toWidth, int toHeight, JpegMemory memory)
    {
        var from = new JpegReader(file);
        var whole = (from.Width, from.Height, toWidth, toHeight);
        int mostH = from.Components.Max(c => c.H), mostV = from.Components.Max(c => c.V);
        // The eye sees less of the two that say which colour it is, so these are divided by larger numbers. Red, green and blue count alike.
        bool alike = from.IsRgb;
        var parts = from.Components.Select((c, i) => new JpegWriter.Component
        {
            Id = c.Id, H = c.H, V = c.V, Table = i > 0 && !alike ? 1 : 0,
            Width = (toWidth * c.H + mostH - 1) / mostH, Height = (toHeight * c.V + mostV - 1) / mostV,
        }).ToArray();
        var result = new PngReader.UpTo(file.Length - 1);
        var to = new JpegWriter(result, toWidth, toHeight, parts, Quality, from.ColorSegments);

        // The rows of one component come before those of the next. A strip is written once all have theirs.
        var waiting = parts.Select(_ => new Queue<byte[]>()).ToArray();
        var free = parts.Select(_ => new Stack<byte[]>()).ToArray();
        var left = parts.Select(c => c.Height).ToArray();
        var rows = new int[parts.Length];
        var scalers = parts.Select((c, i) => new SampleScaler(from.Components[i].Width, from.Components[i].Height, c.Width, c.Height, whole, sums =>
        {
            var row = free[i].TryPop(out var used) ? used : new byte[c.Width];
            for (int x = 0; x < row.Length; x++) row[x] = SampleScaler.Sample(sums[x]);
            waiting[i].Enqueue(row);
        })).ToArray();

        from.Read((component, count) =>
        {
            int which = Array.IndexOf(from.Components, component);
            for (int y = 0; y < count; y++) scalers[which].Add(component.Strip.AsSpan(y * component.Stride, component.Width));
            while (AllHaveAStrip())
            {
                for (int i = 0; i < parts.Length; i++)
                {
                    for (int y = 0; y < rows[i]; y++)
                    {
                        var row = waiting[i].Dequeue();
                        row.CopyTo(parts[i].Strip.AsSpan(y * parts[i].Stride));
                        free[i].Push(row);
                    }
                    left[i] -= rows[i];
                }
                to.WriteStrip(rows);
            }
        }, MostForScans, memory);
        to.End();
        return Made(result);

        bool AllHaveAStrip()
        {
            for (int i = 0; i < parts.Length; i++)
            {
                rows[i] = Math.Min(parts[i].V * 8, left[i]);
                if (rows[i] == 0 || waiting[i].Count < rows[i]) return false;
            }
            return true;
        }
    }

    /// <summary>Makes a picture of 8-bit samples smaller and packs it without loss, each row with the filter byte of a PNG file in front.</summary>
    /// <param name="packed">The compressed samples as the PDF would have them.</param>
    /// <param name="channels">1 for grey, 3 for colour.</param>
    /// <param name="filtered">Whether each row has a filter byte in front.</param>
    /// <param name="size">The size.</param>
    /// <param name="toWidth">The new width.</param>
    /// <param name="toHeight">The new height.</param>
    /// <returns>The compressed samples, or null where they would not be shorter.</returns>
    public static ReadOnlyMemory<byte>? Samples(ReadOnlyMemory<byte> packed, int channels, bool filtered, (int Width, int Height) size, int toWidth, int toHeight)
    {
        MemoryMarshal.TryGetArray(packed, out var array);
        using var from = new ZLibStream(new MemoryStream(array.Array!, array.Offset, array.Count, writable: false), CompressionMode.Decompress);
        var result = new PngReader.UpTo(packed.Length - 1);
        long samples = (long)toWidth * channels * toHeight;
        using (var to = new ZLibStream(result, new ZLibCompressionOptions { CompressionLevel = LevelFor(samples) }, leaveOpen: true))
        {
            byte[] row = new byte[size.Width * channels], above = new byte[row.Length], plane = channels == 1 ? [] : new byte[size.Width];
            byte[] made = new byte[toWidth * channels], madeAbove = new byte[made.Length], line = new byte[made.Length + 1], best = new byte[line.Length];
            int ready = 0;
            var scalers = Enumerable.Range(0, channels).Select(channel => new SampleScaler(size.Width, size.Height, toWidth, toHeight, (size.Width, size.Height, toWidth, toHeight), sums =>
            {
                for (int x = 0; x < sums.Length; x++) made[x * channels + channel] = SampleScaler.Sample(sums[x]);
                if (++ready < channels) return;
                ready = 0;
                Filter();
                to.Write(best);
                (made, madeAbove) = (madeAbove, made);
            })).ToArray();
            // One buffer more, as a filter byte is read by itself.
            using var rows = new BufferedStream(from, 1 << 16);
            for (int y = 0; y < size.Height; y++)
            {
                int filter = filtered ? rows.ReadByte() : 0;
                rows.ReadExactly(row);
                PngReader.Unfilter(row, above, filter, channels);
                if (channels == 1) scalers[0].Add(row);
                else
                    for (int c = 0; c < channels; c++)
                    {
                        for (int x = 0, at = c; x < plane.Length; x++, at += channels) plane[x] = row[at];
                        scalers[c].Add(plane);
                    }
                (row, above) = (above, row);
            }

            // The filter whose differences come to the least, as the PNG specification advises (12.8).
            void Filter()
            {
                long least = long.MaxValue;
                for (int filter = 0; filter <= 4; filter++)
                {
                    line[0] = (byte)filter;
                    PngReader.Filter(made, madeAbove, filter, channels, line.AsSpan(1));
                    long sum = 0;
                    foreach (byte b in line.AsSpan(1)) sum += Math.Min((int)b, 256 - b);
                    if (sum >= least) continue;
                    least = sum;
                    (line, best) = (best, line);
                }
            }
        }
        return Made(result);
    }

    /// <summary>
    /// The level the samples are compressed at. The closer one is slow on some rows that can be made for that, 2 to 3 MB a second (NUXPDF-85), so it is only for as many
    /// samples as take it a second or two at the worst.
    /// </summary>
    internal static int LevelFor(long samples) => samples <= 4 << 20 ? PngReader.ClosestLevel : PngReader.QuickLevel;

    private static ReadOnlyMemory<byte>? Made(PngReader.UpTo result)
    {
        if (result.Kept.Length == 0) return null;
        var bytes = result.Kept.AsMemory(0, (int)result.Length);
        return result.Kept.Length - bytes.Length <= bytes.Length / 6 ? bytes : bytes.ToArray();
    }
}

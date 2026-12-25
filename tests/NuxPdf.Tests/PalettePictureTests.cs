using System.Buffers.Binary;
using System.IO.Compression;
using NuxPdf;
using NuxPdf.Imaging;
using Xunit;
using static TestSupport;

/// <summary>
/// When a PNG picture with a palette goes into the PDF with its own compressed data (NUXPDF-68), and when it must
/// not: its data is a stranger's, and what is not in order in any way is read, or refused, as it was before. And what
/// finding that out costs. The forms of the pictures that are in order are held by <see cref="HostileImageTests"/> and
/// <see cref="ImageCostTests"/>.
/// </summary>
public static class PalettePictureTests
{
    /// <summary>A block of compressed data that holds nothing and is not the last.</summary>
    private static readonly byte[] EmptyBlock = [0, 0, 0, 255, 255];

    private static readonly byte[] Palette = Noise(768);

    private static byte[] Noise(int length)
    {
        byte[] noise = new byte[length];
        new Random(68).NextBytes(noise);
        return noise;
    }

    /// <summary>A picture that keeps its own data while that is in order: how large it is, its rows as they are stored, and those compressed.</summary>
    /// <param name="Early">True for one that is taken without being turned into colours, false for one that is read as before first.</param>
    private sealed record Good(bool Early, int Width, int Height, byte[] Rows, byte[] Data);

    private static Good[] GoodPictures()
    {
        // Noise, which takes a third of what its colours take; and one colour, in so little data that its colours cannot take less.
        byte[] noise = Noise(150 * 151), flat = new byte[1_500 * 1_501];
        for (int y = 0; y < 150; y++) noise[y * 151] = (byte)(y % 5);
        return [new(false, 150, 150, noise, HostileFiles.Zlib(noise, 6)), new(true, 1_500, 1_500, flat, HostileFiles.Zlib(flat, 9))];
    }

    private static byte[] Png(Good picture, byte[] data, int dataChunk = int.MaxValue, bool interlaced = false) =>
        HostileFiles.Png(picture.Width, picture.Height, 3, 8, interlaced, data, Palette, dataChunk: dataChunk);

    /// <summary>What reading a file gives: its picture, or why it is refused.</summary>
    private static (PngReader.Picture? Picture, string? Refused) Read(byte[] png, bool asBefore)
    {
        try { return (PngReader.Read(png, PdfImageOptions.Default, asBefore: asBefore), null); }
        catch (PdfNotSupportedException e) { return (null, e.Message); }
    }

    private static void Kept(byte[] png, byte[] data, string what)
    {
        var (picture, refused) = Read(png, asBefore: false);
        True(picture is { Own: true, Palette: not null } && picture.Pixels.Span.SequenceEqual(data), $"{what}: the file's own data is kept ({refused})");
    }

    private static void AsBefore(byte[] png, string what)
    {
        var (picture, refused) = Read(png, asBefore: false);
        var (before, refusedBefore) = Read(png, asBefore: true);
        Equal(refusedBefore, refused, what + ": refused as before, or loaded");
        True(picture is null || (!picture.Own && picture.Palette is null && picture.Pixels.Span.SequenceEqual(before!.Pixels.Span)), what + ": as before, byte for byte");
    }

    [Fact]
    public static void DataThatIsNotInOrderIsNeverTaken()
    {
        foreach (var good in GoodPictures())
        {
            var (rows, data) = (good.Rows, good.Data);
            string kind = good.Early ? "one colour, not turned into colours" : "noise, read first";
            byte[] sum = data[^4..];
            Kept(Png(good, data), data, kind);
            Equal(good.Early, Read(Png(good, data), false).Picture!.PixelsHow.Given == 0, kind + ": which of the two ways it goes");

            // A row with a filter there is not: the first, the last, one between. (To the reader of before that is "none".)
            foreach (int row in new[] { 0, 77, good.Height - 1 })
            {
                byte[] odd = (byte[])rows.Clone();
                odd[row * (good.Width + 1)] = 5;
                AsBefore(Png(good, HostileFiles.Zlib(odd, 9)), $"{kind}, a filter 5 before row {row}");
            }

            // Bytes after the end: any; the sum once more, so that the file ends with it all the same; a whole second stream.
            AsBefore(Png(good, [.. data, 0]), kind + ", a byte after the data");
            AsBefore(Png(good, [.. data, .. sum]), kind + ", the sum twice");
            AsBefore(Png(good, [.. data, .. sum], dataChunk: data.Length - 2), kind + ", the sum twice, the first across two chunks");
            AsBefore(Png(good, [.. data, 1, 2, 3, .. sum]), kind + ", the sum again after three bytes");
            AsBefore(Png(good, [.. data, .. HostileFiles.Zlib([1], 9)]), kind + ", more compressed data after the data");
            AsBefore(Png(good, HostileFiles.Zlib([.. rows, 0], 9)), kind + ", a byte more than the rows");
            AsBefore(Png(good, HostileFiles.Zlib([.. rows, .. rows.AsSpan(0, good.Width + 1)], 9)), kind + ", a row more");
            AsBefore(Png(good, HostileFiles.Zlib(rows[..^1], 9)), kind + ", a byte fewer than the rows");

            // Two bytes more than the rows, and at the end the sum of the rows without them: the inflater, asked for one
            // byte after the rows, gives it and has not come to the sum. That there is a byte is the only thing that shows it.
            AsBefore(Png(good, [.. HostileFiles.Zlib([.. rows, 0, 0], 9)[..^4], .. sum]), kind + ", two bytes more, under the sum of the rows");

            // Data that is cut off, in chunks that are whole: without part of the sum, or all of it.
            foreach (int less in new[] { 1, 3, 4 }) AsBefore(Png(good, data[..^less]), $"{kind}, without the last {less} bytes");

            // A wrong sum.
            foreach (int at in new[] { 1, 4 })
            {
                byte[] wrong = (byte[])data.Clone();
                wrong[^at] ^= 1;
                AsBefore(Png(good, wrong), $"{kind}, a bit of the sum wrong, {at} from the end");
                AsBefore(Png(good, wrong, dataChunk: wrong.Length - 2), $"{kind}, a bit of the sum wrong, {at} from the end, in two chunks");
            }

            // A dictionary asked for; data without the two bytes it starts with; and with two others there, which the reader of before passes over.
            AsBefore(HostileFiles.AskingForADictionary(Png(good, data)), kind + ", a dictionary asked for");
            AsBefore(Png(good, data[2..]), kind + ", without its first two bytes");
            AsBefore(Png(good, [0, 0, .. data[2..]]), kind + ", two others for its first two bytes");
        }
    }

    [Fact]
    public static void DataInAChunkWithAWrongChecksumIsNeverTaken()
    {
        // Each data chunk has a checksum, which the reader of before never looked at: with a wrong one, a picture is
        // read as before. Three chunks, each wrong in turn; one chunk; and a file that ends in the middle of the last checksum.
        foreach (var good in GoodPictures())
            foreach (int chunks in new[] { 1, 3 })
            {
                byte[] png = Png(good, good.Data, dataChunk: (good.Data.Length + chunks - 1) / chunks);
                string kind = $"{(good.Early ? "one colour" : "noise")}, {chunks} data chunks";
                Kept(png, good.Data, kind);
                int seen = 0;
                for (int at = 8; at < png.Length;)
                {
                    int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at)), end = at + 8 + length;
                    if (png.AsSpan(at + 4, 4).SequenceEqual("IDAT"u8))
                    {
                        seen++;
                        foreach (int of in new[] { 0, 3 })
                        {
                            byte[] wrong = (byte[])png.Clone();
                            wrong[end + of] ^= 0x10;
                            AsBefore(wrong, $"{kind}, byte {of} of the checksum of chunk {seen} wrong");
                        }
                        if (seen == chunks) AsBefore(png[..(end + 2)], kind + ", the file ends in the last checksum");
                    }
                    at = end + 4;
                }
                Equal(chunks, seen);
            }
    }

    [Fact]
    public static void DataThatNeverEndsIsNotTakenWhenItsLastBytesAreItsSum()
    {
        // The rows in blocks that are not compressed, none of them the last, and then the sum: every byte is asked for, the
        // rows are all there and the last four bytes are the sum, and the data has not ended: the inflater takes the sum
        // for the start of a block, and asks for more. That it asked is the only thing that shows it.
        foreach (var good in GoodPictures())
        {
            // The sum has to look like the start of such a block, bits 1 and 2 of it clear: rows are looked for that have one.
            byte[] rows = (byte[])good.Rows.Clone();
            // (For the one that may take little room the rows are compressed, up to a byte boundary, and no block is the last.)
            byte[]? data = null;
            for (int value = 0; value < 256 && data is null; value++)
            {
                rows[1] = (byte)value;
                uint sum = PngReader.Adler(1, rows);
                if ((sum >> 24 & 6) != 0) continue;
                using var open = new MemoryStream();
                using (var z = new ZLibStream(open, new ZLibCompressionOptions { CompressionLevel = 9 }, leaveOpen: true))
                {
                    z.Write(rows);
                    z.Flush(); // Ends with an empty block that is not the last.
                    data = open.ToArray();
                }
                byte[] four = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(four, sum);
                True(data.AsSpan(data.Length - 4).SequenceEqual(new byte[] { 0, 0, 255, 255 }), "sanity: the rows end with an empty block");
                Kept(Png(good, [.. data, 1, 0, 0, 255, 255, .. four]), [.. data, 1, 0, 0, 255, 255, .. four], "the same data with a last block");
                data = [.. data, .. four];
            }
            AsBefore(Png(good, data!), good.Early ? "one colour" : "noise");
        }
    }

    [Fact]
    public static void AnInterlacedPictureIsNeverTakenForOneThatIsNot()
    {
        // The rows of an interlaced picture are of seven smaller ones, which a PDF cannot show. One that is in order is
        // read as before. And one whose data holds the rows of a picture that is not interlaced has too few bytes, for
        // seven pictures have more filters, and is refused as before, though its data would be in order without that word.
        foreach (var good in GoodPictures())
        {
            string kind = good.Early ? "one colour" : "noise";
            byte[] png = Png(good, good.Data, interlaced: true);
            AsBefore(png, kind + ", the rows of a picture that is not");
            True(Read(png, false).Refused is not null, kind + ": is refused");
            var random = new Random(68);
            int[] samples = Enumerable.Range(0, good.Width * good.Height).Select(_ => good.Early ? 0 : random.Next(256)).ToArray();
            png = HostileFiles.Png(new HostileFiles.Picture(good.Width, good.Height, 3, 8, true, samples, Palette), random);
            AsBefore(png, kind + ", in order");
            True(Read(png, false).Picture is not null, kind + ": is loaded");
        }
    }

    [Fact]
    public static void TheFirstTwoBytesOfTheDataMayLieInTwoChunks()
    {
        // The second byte of the data belongs to the first and is in the next chunk when the first chunk has one byte,
        // where another nine bytes lie between them. As the file has it; and in data that says it points back less far
        // than the format allows, which is given the two bytes of data that may point that far, with the same two bits
        // for how hard the compressor tried.
        foreach (var good in GoodPictures())
            foreach (int first in new[] { 0x78, 0x58 })
                foreach (int tried in new[] { 0, 1, 2, 3 })
                {
                    byte[] data = (byte[])good.Data.Clone(), kept = (byte[])good.Data.Clone();
                    static byte Second(int first, int tried) => (byte)(tried << 6 | (31 - (first << 8 | tried << 6) % 31) % 31);
                    (data[0], data[1]) = ((byte)first, Second(first, tried));
                    kept[1] = Second(0x78, tried);
                    var chunks = HostileFiles.Chunks(Png(good, data));
                    int at = chunks.FindIndex(chunk => chunk.Type == "IDAT");
                    chunks[at] = ("IDAT", data[..1]);
                    chunks.Insert(at + 1, ("IDAT", data[1..]));
                    Kept(HostileFiles.Png(chunks), kept, $"{(good.Early ? "one colour" : "noise")}, {first:X2} {data[1]:X2} in two chunks");
                    Kept(Png(good, data), kept, $"{(good.Early ? "one colour" : "noise")}, {first:X2} {data[1]:X2} in one chunk");
                }
    }

    [Fact]
    public static void WhatIsLeftOfTheDataAfterTheRowsIsReadOnlyWhenItIsShort()
    {
        // Between the rows and the last block a stranger can put blocks that hold nothing, as many as he likes. The reader
        // of before never read them. So the picture is as before when there are more than 64 bytes of them, whatever they hold.
        // (The inflater is given 8 KB at a time, and what it was given already is not "left": the rows end where a piece does.)
        var good = GoodPictures()[0];
        byte[] start = [0x78, 0x01], last = [1, 0, 0, 255, 255, .. good.Data[^4..]];
        var blocks = new List<byte>(start);
        // One block with rows as they are, after so many empty ones that it ends with a piece of 8,192 bytes.
        int row = good.Rows.Length;
        True(row < 65_536, "sanity: the rows fit one block");
        while ((blocks.Count + 5 + row) % 8_192 != 0) blocks.AddRange(EmptyBlock);
        blocks.AddRange([0, (byte)row, (byte)(row >> 8), (byte)~row, (byte)(~row >> 8), .. good.Rows]);
        foreach (int empty in new[] { 0, 11, 12, 13, 200 })
        {
            byte[] data = [.. blocks, .. Enumerable.Repeat(EmptyBlock, empty).SelectMany(block => block), .. last];
            if (5 * empty + last.Length <= PngReader.MostAfterTheRows) Kept(Png(good, data), data, $"{empty} empty blocks after the rows");
            else AsBefore(Png(good, data), $"{empty} empty blocks after the rows");
        }
    }

    [Fact]
    public static void ThePaletteEndsWithTheLastColourAPixelNamesWhateverFollowsTheRow()
    {
        // One pixel, anywhere, names a higher colour than all others, at widths that end in every place of a byte and of the sixteen
        // bytes that are looked at together. The bits after the last pixel of a row are all set, and name nothing.
        var random = new Random(75);
        int pictures = 0;
        foreach (int depth in new[] { 1, 2, 4, 8 })
            for (int i = 0; i < 40; i++)
            {
                int bytes = 64 + random.Next(40), width = bytes * 8 / depth - (i % 4 == 0 ? 0 : random.Next(8 / depth)), height = 24_000 / bytes + 2, row = (width * depth + 7) / 8;
                int top = random.Next(1, 1 << depth), x = i % 3 == 0 ? width - 1 : i % 3 == 1 ? random.Next(width) : random.Next(16), y = i % 2 == 0 ? height - 1 : random.Next(height);
                byte[] rows = new byte[height * (row + 1)];
                for (int r = 0; r < height; r++)
                {
                    for (int p = 0; p < width; p++)
                    {
                        int sample = p == x && r == y ? top : random.Next(top);
                        rows[r * (row + 1) + 1 + p * depth / 8] |= (byte)(sample << (8 - depth - p * depth % 8));
                    }
                    if (width * depth % 8 is > 0 and var used) rows[r * (row + 1) + row] |= (byte)(0xFF >> used);
                }
                var picture = Read(HostileFiles.Png(width, height, 3, depth, false, HostileFiles.Zlib(rows, 9), Palette[..(3 << depth)]), false).Picture!;
                if (!picture.Own || picture.PixelsHow.Given == 0) continue; // (One that was never turned into colours has them all.)
                pictures++;
                True(picture.Palette.AsSpan().SequenceEqual(Palette.AsSpan(0, 3 * top + 3)), $"{depth} bits, {width} by {height}, colour {top} at {x}, {y}: {picture.Palette!.Length / 3} colours");
            }
        True(pictures > 100, $"sanity: {pictures} pictures keep their own data");
    }

    [Fact]
    public static void PicturesOfNarrowRowsOrInTinyChunksAreReadAsBefore()
    {
        // For these, what is looked at for every row or every chunk was more than a tenth of what reading them cost.
        Equal((32, 64, 512, 64), (PngReader.IndexedRowFrom, PngReader.IndexedWidthFrom, PngReader.IndexedChunkFrom, PngReader.MostAfterTheRows));
        foreach (var (width, depth, kept) in new[] { (63, 8, false), (64, 8, true), (63, 4, false), (64, 4, true), (124, 2, false), (125, 2, true), (248, 1, false), (249, 1, true) })
        {
            int row = (width * depth + 7) / 8, height = 40_000 / row;
            byte[] rows = Noise(height * (row + 1));
            for (int y = 0; y < height; y++) rows[y * (row + 1)] = 0;
            byte[] data = HostileFiles.Zlib(rows, 9), png = HostileFiles.Png(width, height, 3, depth, false, data, Palette[..(3 << depth)]);
            string what = $"{width} pixels of {depth} bits a row, {row} bytes";
            if (kept) Kept(png, data, what);
            else AsBefore(png, what);
        }
        var good = GoodPictures()[0];
        Kept(Png(good, good.Data, dataChunk: 512), good.Data, "chunks of 512 bytes");
        AsBefore(Png(good, good.Data, dataChunk: 480), "chunks of 480 bytes");
        // And one whose samples as colours are 64 KB or fewer, which is compressed once and so costs half as much to read.
        foreach (int height in new[] { 128, 129 })
        {
            byte[] rows = Noise(height * 171);
            for (int y = 0; y < height; y++) rows[y * 171] = 0;
            byte[] data = HostileFiles.Zlib(rows, 9), png = HostileFiles.Png(170, height, 3, 8, false, data, Palette);
            if (3 * 170 * height > PngReader.SmallUpTo) Kept(png, data, "samples of just over 64 KB");
            else AsBefore(png, "samples of just under 64 KB");
        }
    }

    [Fact]
    public static void ShortDataWithOtherBytesInFrontIsNeverTaken()
    {
        // Data whose first two bytes are not those compressed data starts with is read a second time, from after them. When
        // it is short, the first try was given all of it, and it does end with the sum of the rows. Two things show that it
        // is not in order: that it was the second try, and the two bytes, which are looked at when the data is taken. (Either
        // would do; without both, a PDF would get data that shows no picture.)
        byte[] rows = new byte[100 * 513];
        for (int i = 0; i < rows.Length; i++) rows[i] = (byte)(i % 513 == 0 ? 0 : (i % 513 / 7 * 5 + i / 513 / 5 * 3) % 23 % 6);
        byte[] data = HostileFiles.Zlib(rows, 9);
        True(data.Length < 8_000, $"sanity: {data.Length} bytes");
        Kept(HostileFiles.Png(512, 100, 3, 8, false, data, Palette), data, "with its own");
        byte[] others = HostileFiles.Png(512, 100, 3, 8, false, [0, 0, .. data[2..]], Palette);
        AsBefore(others, "with others");
        True(Read(others, false).Picture is not null, "it is loaded, as before");
    }

    /// <summary>
    /// The same compressed data made longer by this many bytes, 20 or more, with blocks that hold nothing: of five
    /// bytes, and of six, which are an empty block of the fixed code and one of five that ends at a byte.
    /// </summary>
    private static byte[] Longer(byte[] data, int by)
    {
        int six = by % 5;
        return [.. data[..2], .. Enumerable.Repeat(EmptyBlock, (by - 6 * six) / 5).SelectMany(block => block),
            .. Enumerable.Repeat(new byte[] { 2, 0, 0, 0, 255, 255 }, six).SelectMany(block => block), .. data[2..]];
    }

    /// <summary>
    /// Pictures that can only just keep their own data, and the same with one byte more, which cannot: the widest a PNG
    /// may be, which takes the most to describe, and naming all 256 colours; and smaller ones with every number of colours.
    /// The lengths of the data have every remainder of 16, the length AES fills data up to.
    /// </summary>
    internal static IEnumerable<(string What, byte[] Png, bool Own)> AtTheEdge()
    {
        var remainders = new HashSet<int>();
        var random = new Random(75);
        for (int i = 0; i < 400 && (i < 60 || remainders.Count < 16); i++)
        {
            bool wide = i % 2 == 0;
            int width = wide ? 1_000_000 : 300, height = wide ? 1 : 200, named = wide ? 256 : random.Next(1, 257);
            byte[] rows = new byte[height * (width + 1)];
            for (int k = 0; k < (wide ? 20 : 2_000); k++) rows[random.Next(height) * (width + 1) + 1 + random.Next(width)] = (byte)random.Next(named);
            rows[1 + random.Next(width)] = (byte)(named - 1);
            byte[] data = HostileFiles.Zlib(rows, 9);
            int before = Read(HostileFiles.Png(width, height, 3, 8, false, data, Palette), asBefore: true).Picture!.Pixels.Length;
            int most = before - 6 * named - PngReader.IndexedTakes - 1;
            if (most < data.Length + 20) continue;
            if (wide && !remainders.Add(most % 16)) continue;
            foreach (int length in new[] { most, most + 1 })
                yield return ($"{width:N0} wide, {named} colours, {length} bytes of data where it was {before}", HostileFiles.Png(width, height, 3, 8, false, Longer(data, length - data.Length), Palette), length == most);
        }
        True(remainders.Count == 16, $"sanity: {remainders.Count} remainders of the widest pictures");
    }

    [Fact]
    public static void APictureKeepsItsOwnDataOnlyWhenThatTakesLessRoomWithAllItNeeds()
    {
        int seen = 0;
        foreach (var (what, png, own) in AtTheEdge())
        {
            seen++;
            if (own) Kept(png, HostileFiles.DataOf(png), what);
            else AsBefore(png, what);
        }
        True(seen > 60, $"sanity: {seen} pictures");
    }

    [Fact]
    public static void TheSumOfCompressedDataIsTheOneACompressorWrites()
    {
        byte[] most = Enumerable.Repeat((byte)255, 100_000).ToArray(), noise = Noise(100_000);
        Equal(1u, PngReader.Adler(1, []));
        foreach (byte[] bytes in new[] { most, noise })
            foreach (int length in Enumerable.Range(1, 70).Concat([4_079, 4_080, 4_095, 4_096, 4_097, 4_111, 4_112, 5_552, 8_192, 65_536, 100_000]))
            {
                uint sum = BinaryPrimitives.ReadUInt32BigEndian(HostileFiles.Zlib(bytes[..length], 1).AsSpan(^4..));
                Equal(sum, PngReader.Adler(1, bytes.AsSpan(0, length)), $"{length} bytes");
                foreach (int cut in new[] { 1, 17, length / 2 }.Where(cut => cut < length))
                    Equal(sum, PngReader.Adler(PngReader.Adler(1, bytes.AsSpan(0, cut)), bytes.AsSpan(cut, length - cut)), $"{length} bytes, cut after {cut}");
            }
    }

    [Fact]
    public static void TheSumIsFoundWhereverItLiesInTheChunks()
    {
        // Twelve bytes in every way they can lie in chunks: the sum is at the end only, or earlier too, also across chunks.
        const uint sum = 0x01020102;
        var cases = new (byte[] Bytes, bool Only)[]
        {
            ([9, 9, 9, 9, 9, 9, 9, 9, 1, 2, 1, 2], true), ([1, 2, 1, 2, 9, 9, 9, 9, 1, 2, 1, 2], false), ([9, 1, 2, 1, 2, 9, 9, 9, 1, 2, 1, 2], false),
            ([9, 9, 9, 9, 1, 2, 1, 2, 1, 2, 1, 2], false), ([9, 9, 9, 9, 9, 9, 1, 2, 1, 2, 1, 2], false), ([9, 9, 9, 9, 9, 9, 9, 1, 2, 1, 2, 9], false),
            ([9, 9, 9, 9, 9, 9, 9, 9, 9, 2, 1, 2], false), ([1, 2, 1, 9, 2, 9, 9, 9, 1, 2, 1, 2], true),
        };
        foreach (var (bytes, only) in cases)
            for (int cuts = 0; cuts < 1 << 11; cuts++)
            {
                // (Two bytes between the chunks, which would make a sum if they were read.)
                var file = new List<byte>();
                var chunks = new List<(int At, int Length)>();
                for (int i = 0, from = 0; i < 12; i++)
                    if (i == 11 || (cuts >> i & 1) != 0)
                    {
                        chunks.Add((file.Count, i + 1 - from));
                        file.AddRange([.. bytes[from..(i + 1)], 1, 2]);
                        from = i + 1;
                    }
                if (only != PngReader.OnlyAtTheEnd(sum, file.ToArray(), chunks)) Assert.Fail($"{Convert.ToHexString(bytes)}, cut as {cuts:B11}: {!only}");
            }
    }
}

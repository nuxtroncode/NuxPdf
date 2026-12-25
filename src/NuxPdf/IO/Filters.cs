using System.Text;
using System.Globalization;
using System.IO.Compression;
using NuxPdf.Objects;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf.IO;

/// <summary>
/// How many bytes the data of a stream may unpack to, and what is thrown when it would be more. Unpacking stops
/// there: the bytes beyond the limit are never made.
/// </summary>
internal sealed class DecodeLimit
{
    public long Bytes { get; }
    private readonly Func<PdfFormatException> _over;

    public DecodeLimit(long bytes, Func<PdfFormatException> over) { Bytes = bytes; _over = over; }

    public PdfFormatException Over() => _over();

    /// <summary>
    /// What the filters of the stream made that is not its result: for a stream that is packed several times, what
    /// each filter gave to the next.
    /// </summary>
    public long Between { get; private set; }

    /// <summary>All that the filters of the stream made, also when the stream could not be unpacked in the end.</summary>
    public long Made { get; private set; }

    /// <summary>A filter has made this many bytes.</summary>
    public void Note(long bytes) { Between = Made; Made += bytes; }

    private static string Number(long bytes) => bytes.ToString("N0", CultureInfo.InvariantCulture);

    private const string Why = " NuxPdf stops there, because a file can be made to use up memory this way.";

    /// <summary>
    /// The limit of the file the stream was read from (<see cref="PdfOpenOptions.MaxDecodedSize"/>). Going over
    /// it is refused, in strict mode or not. A stream that was not read from a file was made by the program
    /// that uses the library, from data of its own, and no file's limit is its limit (NUXPDF-77): it is held
    /// only to what one array has room for, 2,147,483,591 bytes, which nothing can raise.
    /// </summary>
    public static DecodeLimit Of(PdfStream s)
    {
        // What is unpacked is held in one array in the end, and an array has room for 2 GB and no more.
        if (s.Origin is null)
            return new DecodeLimit(Array.MaxLength, () => PdfFormatException.Refusal(
                Say($"{Filters.Capital(Filters.Describe(s))} unpacks to more than {Number(Array.MaxLength)} bytes. That is the most one array holds, and the data of a stream is unpacked into one array. This limit cannot be raised: unpack data of that size in parts, with System.IO.Compression."), null));
        long bytes = Math.Min(s.Origin.MaxDecodedSize, Array.MaxLength);
        return new DecodeLimit(bytes, () => PdfFormatException.Refusal(
            Say($"{Filters.Capital(Filters.Describe(s))} unpacks to more than {Number(bytes)} bytes.") + Why + (s.Home is null
                    ? $" That is the most one stream of this file unpacks to ({nameof(PdfOpenOptions)}.{nameof(PdfOpenOptions.MaxDecodedSize)}). To read a file you trust that holds this much, open it with a larger {nameof(PdfOpenOptions.MaxDecodedSize)}."
                    : $" That is the most one stream of that file unpacks to ({nameof(PdfOpenOptions)}.{nameof(PdfOpenOptions.MaxDecodedSize)}). To read a file you trust that holds this much, open that file with a larger {nameof(PdfOpenOptions.MaxDecodedSize)}."), null));
    }

    /// <summary>
    /// A bound of the code that reads the stream, where that is less than the limit of the file. Going over it
    /// is not a refusal: the caller goes on without the data and says so.
    /// </summary>
    public static DecodeLimit Here(PdfStream s, long bytes)
    {
        var ofFile = Of(s);
        if (ofFile.Bytes <= bytes) return ofFile;
        return new DecodeLimit(bytes, () => new PdfFormatException(
            Say($"{Filters.Capital(Filters.Describe(s))} unpacks to more than {Number(bytes)} bytes, which is more than NuxPdf reads here. This limit cannot be raised.")));
    }

    /// <summary>For compressed data that is not the stream of a PDF file, such as the pixels of a PNG image.</summary>
    public static DecodeLimit Plain(long bytes) => new(bytes, () => new PdfFormatException(
        Say($"Compressed data unpacks to more than {Number(bytes)} bytes, which is more than NuxPdf reads here: it may have been made to use up memory.")));

    /// <summary>What is left for one object stream of what all the object streams of a file may unpack to together.</summary>
    public static DecodeLimit ForObjectStreams(PdfStream s, int number, long room, long all)
    {
        // The stream that is over the limit by itself is told about like any other stream.
        if (room >= all) return Of(s);
        return new DecodeLimit(room, () => PdfFormatException.Refusal(
            Say($"The object streams of the file, which hold its objects in packed form, unpack to more than {Number(all)} bytes taken together: object stream {number} went past that.") + Why
            + $" That is the most they unpack to together ({nameof(PdfOpenOptions)}.{nameof(PdfOpenOptions.MaxDecodedSize)}). To read a file you trust that holds this much, open it with a larger {nameof(PdfOpenOptions.MaxDecodedSize)}.", null));
    }
}

internal static class Filters
{
    public static byte[] Deflate(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data, 0, data.Length);
        return ms.ToArray();
    }

    /// <summary>
    /// A part of zlib data, packed by itself: parts that are put one after the other between a start and an end make data
    /// that unpacks to all of them (<see cref="Joined"/>).
    /// </summary>
    /// <param name="Data">The part, which ends at a whole byte and is not the last.</param>
    /// <param name="Length">How many bytes it unpacks to.</param>
    /// <param name="Sum">Their Adler-32 checksum.</param>
    public sealed record Packed(byte[] Data, int Length, uint Sum);

    private const uint AdlerBase = 65521;

    public static Packed DeflatePart(ReadOnlySpan<byte> data)
    {
        byte[] packed;
        using (var ms = new MemoryStream())
        using (var z = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(data);
            // Ends the block at a whole byte. What closing adds after it, the end of all data, is not taken.
            z.Flush();
            packed = ms.ToArray();
        }
        uint a = 1, b = 0;
        for (int at = 0; at < data.Length;)
        {
            // As many as the sums can take before they must be cut down.
            int end = Math.Min(data.Length, at + 5552);
            for (; at < end; at++) { a += data[at]; b += a; }
            a %= AdlerBase;
            b %= AdlerBase;
        }
        return new(packed, data.Length, b << 16 | a);
    }

    /// <summary>Zlib data (RFC 1950) that unpacks to the parts, one after the other.</summary>
    public static byte[] Joined(IReadOnlyList<Packed> parts)
    {
        var all = new byte[checked(parts.Sum(part => part.Data.Length) + 8)];
        int at = 0;
        foreach (var piece in Pieces(parts))
        {
            piece.CopyTo(all, at);
            at += piece.Length;
        }
        return all;
    }

    /// <summary>The same data in pieces, so that it can be written without a copy of the parts. It has 8 bytes more than they have.</summary>
    public static IEnumerable<byte[]> Pieces(IReadOnlyList<Packed> parts)
    {
        yield return [0x78, 0x9C];
        ulong a = 1, b = 0;
        foreach (var part in parts)
        {
            yield return part.Data;
            // The checksum of the whole, made from those of the parts: each byte so far counts once more for every byte that comes.
            b = (b + (a + AdlerBase - 1) % AdlerBase * ((ulong)part.Length % AdlerBase) + (part.Sum >> 16)) % AdlerBase;
            a = (a + (part.Sum & 0xFFFF) + AdlerBase - 1) % AdlerBase;
        }
        // The last block, which is empty.
        var last = new byte[] { 3, 0, 0, 0, 0, 0 };
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(last.AsSpan(2), (uint)(b << 16 | a));
        yield return last;
    }

    /// <summary>Unpacks zlib data that is not the stream of a PDF file. Data that is damaged or cut short is unpacked as far as it goes.</summary>
    /// <exception cref="PdfFormatException">The data unpacks to more than the limit.</exception>
    public static byte[] Inflate(ReadOnlySpan<byte> data, long limit = long.MaxValue) => Inflate(data.ToArray(), DecodeLimit.Plain(limit), out _).ToArray();

    /// <summary>Unpacks zlib data. Data that is damaged or cut short is unpacked as far as it goes.</summary>
    /// <param name="input">The compressed bytes.</param>
    /// <param name="limit">How many bytes the data may unpack to.</param>
    /// <param name="damage">What is wrong with the data when it could not be unpacked whole, as part of a sentence; null when nothing is.</param>
    /// <returns>What it unpacks to, in the blocks it was collected in: whoever needs it as one array, or changes it on the way, copies it once.</returns>
    /// <exception cref="PdfFormatException">The data unpacks to more than the limit.</exception>
    public static Unpacked Inflate(ReadOnlyMemory<byte> input, DecodeLimit limit, out string? damage)
    {
        damage = null;
        // No bytes at all, where compressed data should be: an empty stream that names a compression all the
        // same, which writers do produce. There was nothing to compress, so nothing is lost and nothing is said.
        if (input.Length == 0) return new Unpacked(0, limit);
        var result = TryInflate(input, zlib: true, limit, out bool failed, out bool ranOut);
        if (failed) damage = "its compressed data is damaged or cut short";
        // Data that stops early does not make the decompressor complain: it gives what it has and asks for
        // more. Whether it asked in vain is settled by the checksum, so that data which is whole is never
        // reported, whatever the decompressor does at the end of it.
        else if (ranOut && !HoldsItsChecksum(input.Span, result)) damage = "its compressed data is cut short";
        if (result.Length == 0 && input.Length > 2)
        {
            // Nothing came out. Some writers leave the two bytes of the zlib header out or get them wrong, so
            // the rest is tried as the bare compressed data.
            var bare = TryInflate(input[2..], zlib: false, limit, out bool failedAgain, out _);
            if (bare.Length > 0)
            {
                result = bare;
                damage = failedAgain ? "its compressed data has no proper start, and is damaged or cut short as well" : "its compressed data has no proper start";
            }
        }
        return result;
    }

    /// <summary>
    /// Whether bytes unpack as compressed data that lacks the two bytes of the zlib header: something comes out,
    /// and nothing is wrong up to where the bytes end. Nothing of it is kept.
    /// </summary>
    /// <param name="input">The start of the data, a few hundred bytes: so much unpacks to half a megabyte at the most.</param>
    /// <returns>1 when they do, -1 when something in them is wrong, 0 when nothing is wrong and nothing comes out.</returns>
    /// <param name="endsAtItsEnd">
    /// Whether the bytes are the start of data that is all in the file. Packed data says where it ends, and that
    /// is at the end of the data, where no more than a checksum of four bytes and a line end follow it: seven
    /// bytes are allowed for. One short
    /// piece of noise in a hundred has nothing wrong in it either, because it has such an end after a few bytes,
    /// with the rest of the noise behind it. So data that still has an end without its last bytes is wrong.
    /// </param>
    internal static int UnpacksWithoutItsStart(ReadOnlyMemory<byte> input, bool endsAtItsEnd = false)
    {
        if (input.Length == 0) return 0;
        long length = TryInflate(input, zlib: false, DecodeLimit.Plain(1 << 20), out bool failed, out bool ranOut).Length;
        if (failed) return -1;
        if (endsAtItsEnd && !ranOut && input.Length > AfterTheEnd)
        {
            TryInflate(input[..^AfterTheEnd], zlib: false, DecodeLimit.Plain(1 << 20), out _, out bool shortOfIt);
            if (!shortOfIt) return -1;
        }
        return length > 0 ? 1 : 0;
    }

    // Data that still ends without its last eight bytes has more than seven after its end. Seven is the most that
    // follows the end of packed data: the checksum, a line end of two bytes, and one byte more.
    private const int AfterTheEnd = 8;

    /// <summary>
    /// The same for the start of data that has the two bytes of the zlib header. The checksum at its end is not
    /// looked at: a wrong one is damage, and the data before it is as sound as it was.
    /// </summary>
    internal static int UnpacksOnTrial(ReadOnlyMemory<byte> input)
    {
        if (input.Length <= 2) return 0;
        long length = TryInflate(input[2..], zlib: false, DecodeLimit.Plain(1 << 20), out bool failed, out _).Length;
        return failed ? -1 : length > 0 ? 1 : 0;
    }

    // Tolerates truncated or checksum-damaged data by returning whatever could be read. The caller is told.
    private static Unpacked TryInflate(ReadOnlyMemory<byte> input, bool zlib, DecodeLimit limit, out bool failed, out bool ranOut)
    {
        failed = false;
        // Text and the objects of a file pack to a third or a fifth of their size, so this is room for most
        // of what comes.
        var output = new Unpacked(input.Length * 4L, limit);
        var src = new CompressedBytes(input);
        try
        {
            using Stream z = zlib ? new ZLibStream(src, CompressionMode.Decompress) : new DeflateStream(src, CompressionMode.Decompress);
            int n;
            while ((n = z.Read(output.Room())) > 0) output.Wrote(n);
        }
        // Thrown by z.Read, and by nothing else here, when the bytes are not what the compression format allows:
        // InvalidDataException for most damage, and an IOException where the decompressor itself gives up on
        // what it is fed ("the underlying compression routine returned an unexpected error code"; its own type,
        // ZLibException, is not public). The bytes come from the file and the stream they are read from is in
        // memory, where reading cannot fail, so only the file's data can cause either.
        catch (Exception e) when (e is InvalidDataException or IOException) { failed = true; }
        ranOut = src.RanOut;
        // One byte more than the limit is held, to tell data that is as long as the limit from data that is
        // longer. Nothing beyond that byte was unpacked.
        if (output.Length > limit.Bytes) throw limit.Over();
        return output;
    }

    /// <summary>
    /// What a decoder has unpacked so far. It is kept in blocks, each an eighth of what there is already, so
    /// the memory in use stays near the size of the data, and making the result copies it once: about twice
    /// the size of the data at the most. A buffer that doubles as it grows, and is then copied, takes three
    /// times. No block reaches beyond the limit by more than the one byte that shows the limit was passed.
    /// </summary>
    internal sealed class Unpacked
    {
        private const int Step = 64 * 1024;

        private readonly DecodeLimit _limit;
        private List<byte[]>? _full;
        private long _inFull;
        private byte[] _block;
        private int _used;

        /// <param name="expected">A guess at how much is coming, for the size of the first block.</param>
        /// <param name="limit">How much may come.</param>
        public Unpacked(long expected, DecodeLimit limit)
        {
            _limit = limit;
            _block = new byte[(int)Math.Min(Math.Max(expected, 256), Math.Min(Step, AtMost(0)))];
        }

        public long Length => _inFull + _used;

        // One byte more than the limit can be held, so that data which is exactly as long as the limit is told
        // from data that is longer.
        private long AtMost(long have) => _limit.Bytes == long.MaxValue ? long.MaxValue : _limit.Bytes + 1 - have;

        private void Grow()
        {
            long have = Length;
            if (have > _limit.Bytes) throw _limit.Over();
            (_full ??= new List<byte[]>()).Add(_block);
            _inFull = have;
            long next = Math.Max(Math.Min(have, Step), have / 8);
            _block = new byte[(int)Math.Min(Math.Min(next, AtMost(have)), Array.MaxLength)];
            _used = 0;
        }

        /// <summary>Room to write to, of one byte at least. Say how much was written with <see cref="Wrote"/>.</summary>
        public Span<byte> Room()
        {
            if (_used == _block.Length) Grow();
            return _block.AsSpan(_used);
        }

        public void Wrote(int count) => _used += count;

        public void Add(byte value)
        {
            if (_used == _block.Length) Grow();
            _block[_used++] = value;
        }

        public void Add(ReadOnlySpan<byte> bytes)
        {
            while (bytes.Length > 0)
            {
                var room = Room();
                int n = Math.Min(room.Length, bytes.Length);
                bytes[..n].CopyTo(room);
                _used += n;
                bytes = bytes[n..];
            }
        }

        public void Add(byte value, int times)
        {
            while (times > 0)
            {
                var room = Room();
                int n = Math.Min(room.Length, times);
                room[..n].Fill(value);
                _used += n;
                times -= n;
            }
        }

        /// <summary>What was unpacked, in order: each block with how much of it is used.</summary>
        public IEnumerable<ReadOnlyMemory<byte>> Blocks()
        {
            if (_full != null)
                foreach (var block in _full) yield return block;
            if (_used > 0) yield return _block.AsMemory(0, _used);
        }

        /// <summary>Reads what was unpacked from its start, piece by piece, without making one array of it.</summary>
        public sealed class Reader
        {
            private readonly Unpacked _from;
            private int _blockIndex;
            private int _at;

            public Reader(Unpacked from) => _from = from;

            /// <summary>Fills the span with the bytes that come next. The caller asks for no more than there are.</summary>
            public void Read(Span<byte> into)
            {
                while (into.Length > 0)
                {
                    int full = _from._full?.Count ?? 0;
                    ReadOnlySpan<byte> block = _blockIndex < full ? _from._full![_blockIndex] : _from._block.AsSpan(0, _from._used);
                    if (_at == block.Length) { _blockIndex++; _at = 0; continue; }
                    int n = Math.Min(into.Length, block.Length - _at);
                    block.Slice(_at, n).CopyTo(into);
                    _at += n;
                    into = into[n..];
                }
            }
        }

        /// <exception cref="PdfFormatException">More was unpacked than the limit allows.</exception>
        public byte[] ToArray()
        {
            long length = Length;
            if (length > _limit.Bytes) throw _limit.Over();
            if (_full is null && _used == _block.Length) return _block;
            if (length > Array.MaxLength) throw _limit.Over();
            var all = new byte[length];
            int at = 0;
            if (_full != null)
                foreach (var block in _full) { block.CopyTo(all, at); at += block.Length; }
            _block.AsSpan(0, _used).CopyTo(all.AsSpan(at));
            return all;
        }
    }

    /// <summary>Compressed bytes for the decompressor to read, which notes when it is asked for more than there are.</summary>
    private sealed class CompressedBytes : Stream
    {
        private readonly ReadOnlyMemory<byte> _data;
        private int _pos;

        /// <summary>Whether the reader asked for bytes when none were left.</summary>
        public bool RanOut;

        public CompressedBytes(ReadOnlyMemory<byte> data) => _data = data;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            int n = Math.Min(buffer.Length, _data.Length - _pos);
            if (n == 0 && buffer.Length > 0) RanOut = true;
            _data.Span.Slice(_pos, n).CopyTo(buffer);
            _pos += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// Whether zlib data holds the checksum of what it was unpacked to. The format ends with that checksum
    /// (Adler-32, RFC 1950), so data that is whole holds it, and data that was cut short holds the checksum of
    /// something longer, or none.
    /// </summary>
    private static bool HoldsItsChecksum(ReadOnlySpan<byte> input, Unpacked unpacked)
    {
        // Two sums, each kept below 65521. In 64 bits they have room for a million bytes before they need
        // to be brought back below it.
        ulong a = 1, b = 0;
        foreach (var block in unpacked.Blocks())
        {
            var bytes = block.Span;
            for (int at = 0; at < bytes.Length;)
            {
                int end = (int)Math.Min(bytes.Length, at + (1L << 20));
                for (; at < end; at++) { a += bytes[at]; b += a; }
                a %= 65521;
                b %= 65521;
            }
        }
        Span<byte> sum = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(sum, (uint)(b << 16 | a));
        return input.LastIndexOf(sum) >= 2;
    }

    /// <summary>
    /// The stream as a message names it: with its object number when it was read from a file. A stream that was
    /// copied into another document with the pages it belongs to is named by the number it has in the file it
    /// came from, which is the only number anybody can look up.
    /// </summary>
    /// <param name="s">The stream.</param>
    /// <param name="on">Where the stream is used, for a copy, when the caller knows: "the content of page 3".</param>
    internal static string Describe(PdfStream s, string? on = null)
    {
        if (s.Home is null) return s.OriginNumber > 0 ? Say($"the stream of object {s.OriginNumber}") : "a stream";
        string where = on is null ? "a stream" : Say($"a stream of {on}");
        return s.OriginNumber > 0
            ? Say($"{where}, which was imported from another file, where it is object {s.OriginNumber},")
            : Say($"{where}, which was imported from another document,");
    }

    internal static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>
    /// Reports damage that was found in a stream, to whoever is to know of it.
    /// </summary>
    /// <remarks>
    /// A stream of a file that was opened reports to that file's document, which lists it or, when the file was
    /// opened strict, throws. A stream that was copied into another document, with the pages it belongs to,
    /// keeps the mode of the file it came from: for a strict file this throws, wherever the stream is now, and
    /// otherwise the document it was copied into lists it. A stream that was made here reports to
    /// <paramref name="fallback"/>, the document of whoever unpacks it, when there is one.
    /// </remarks>
    internal static void Report(PdfStream s, PdfWarningLog? fallback, PdfWarningKind kind, string message, int? number = null, Exception? cause = null)
    {
        if (s.Home != null)
        {
            // The number of an object in another file is not one of this document: it stands in the message only.
            if (s.Origin is { Log.Strict: true } strict) strict.Log.Add(kind, message, cause: cause);
            else s.Home.Add(kind, message, cause: cause);
        }
        else if (s.Origin != null) s.Origin.Warn(kind, message, number ?? (s.OriginNumber > 0 ? s.OriginNumber : null), cause: cause);
        else fallback?.Add(kind, message, number, cause: cause);
    }

    /// <summary>The data of a stream with all its filters removed.</summary>
    /// <param name="s">The stream.</param>
    /// <param name="limit">
    /// How many bytes the data may unpack to, at each of its filters. Without one it is the limit of the file
    /// the stream was read from, see <see cref="DecodeLimit.Of"/>.
    /// </param>
    /// <param name="fallback">
    /// Where to report damage in a stream that was made here: the document of whoever unpacks it. See
    /// <see cref="Report"/> for where the damage of other streams is reported.
    /// </param>
    /// <param name="on">Where the stream is used, for the message about a stream that was imported: "the content of page 3".</param>
    /// <exception cref="PdfFormatException">What the stream says about how it is packed cannot be right, or it unpacks to more than the limit.</exception>
    /// <exception cref="PdfNotSupportedException">The stream is packed in a way NuxPdf cannot unpack.</exception>
    public static byte[] Decode(PdfStream s, DecodeLimit? limit = null, PdfWarningLog? fallback = null, string? on = null) =>
        Decode(s, limit ?? DecodeLimit.Of(s), fallback, on is null ? null : () => on, out _);

    /// <summary>The same, and whether damage was reported, so that the data may not be all that the file meant.</summary>
    internal static byte[] Decode(PdfStream s, DecodeLimit limit, PdfWarningLog? fallback, Func<string>? on, out bool damaged)
    {
        var data = Decode(s, limit, out string? damage, out string? passedOver);
        damaged = damage != null || passedOver != null;
        if (passedOver != null)
            Report(s, fallback, PdfWarningKind.StreamNotDecoded,
                Say($"{Capital(Describe(s, on?.Invoke()))} says how its data was prepared for compression in a way that is not by the rules: {passedOver}. Its data may not be what the file meant."));
        if (damage != null)
            Report(s, fallback, PdfWarningKind.StreamNotDecoded,
                Say($"The data of {Describe(s, on?.Invoke())} is damaged: {damage}. What could be unpacked of it is used, which is {data.Length} bytes."));
        return data;
    }

    /// <summary>The most of the stored data of a stream that is looked at to tell whether it reads as metadata.</summary>
    internal const int MetadataTrialInput = 64 * 1024;
    // What one filter may give to the next in that trial, and what is looked at in the end.
    private const int MetadataTrialStep = 4096, MetadataTrialText = 1024;
    // LZW data of fewer bytes than this tells nothing by unpacking without a fault: bytes of chance do that too
    // often. Of 24 bytes fewer than one case in a million does.
    private const int MetadataTrialLeast = 24;

    /// <summary>
    /// Whether the data of a stream reads as metadata: its start unpacks without a fault, and what it unpacks to
    /// begins as XML does. Only the start is unpacked, a few thousand bytes at the most whatever the stream would
    /// unpack to, so that asking costs next to nothing. Nothing is reported: this only asks.
    /// </summary>
    /// <param name="dictionary">The dictionary of the stream, which says how the data is packed.</param>
    /// <param name="start">The first bytes of the data as it is tried, <see cref="MetadataTrialInput"/> at the most.</param>
    /// <param name="whole">Those bytes are all of the data.</param>
    /// <param name="unpacks">
    /// The data is compressed (Flate or LZW) and its start unpacks without a fault, whatever it unpacks to. Bytes that
    /// are not the compressed data they are said to be, encrypted bytes for one, hardly ever do. So this tells
    /// something also about data that is no XML, or whose rows were prepared for compression (/Predictor).
    /// </param>
    internal static bool ReadsAsMetadata(PdfDictionary dictionary, ReadOnlySpan<byte> start, bool whole, out bool unpacks)
    {
        unpacks = false;
        bool inflated = false, rows = false, few = false;
        var names = new List<string>();
        switch (dictionary.Get("Filter"))
        {
            case null: break;
            case PdfName one: names.Add(one.Value); break;
            case PdfArray list:
                foreach (var each in list.Items)
                {
                    if (each.Resolve() is not PdfName name) return false;
                    names.Add(name.Value);
                }
                break;
            default: return false;
        }
        var parms = dictionary.Get("DecodeParms") ?? dictionary.Get("DP");
        byte[] data = start.ToArray();
        bool cut = !whole;
        for (int i = 0; i < names.Count; i++)
        {
            string? damage = null;
            switch (names[i])
            {
                case "FlateDecode" or "Fl":
                    // Rows that were prepared for compression (/Predictor) are what pictures and tables have, not
                    // text: they are not looked at as text. Whether the data unpacks is still found out.
                    rows |= ((parms is PdfArray all ? (i < all.Count ? all[i] : null) : parms)?.Resolve() as PdfDictionary)?.Get("Predictor") is PdfNumber { AsInt: > 1 };
                    inflated |= data.Length > 0;
                    if (InflateStart(data, MetadataTrialStep, cut) is not { } unpacked) return false;
                    data = unpacked;
                    break;
                case "LZWDecode" or "LZW":
                {
                    // As with Flate: rows are not looked at as text, and whether the data unpacks is found out.
                    var stated = (parms is PdfArray each ? (i < each.Count ? each[i] : null) : parms)?.Resolve() as PdfDictionary;
                    rows |= stated?.Get("Predictor") is PdfNumber { AsInt: > 1 };
                    inflated |= data.Length > 0;
                    var codes = Lzw(data, stated?.Get("EarlyChange") is not PdfNumber { AsInt: 0 }, DecodeLimit.Plain(long.MaxValue), MetadataTrialStep, out bool wrongCode, out bool ended, out int read);
                    // A code that cannot be is a fault wherever the data was cut.
                    if (wrongCode) return false;
                    // The code that ends the data is the last thing in it, but for an end of line that a writer
                    // may count in. One code in 512 of encrypted bytes is that code, and what follows it there
                    // is the rest of the stream: such bytes neither read nor count as unpacking.
                    if (ended && data.Length - read > 1) return false;
                    // Nothing came out of data that is there: as with Flate, that does not read. Encrypted bytes
                    // that happen to begin with the code that ends the data are like that, and must not pass for
                    // an empty packet that was left in the clear. What a writer makes of no data does read: the
                    // code that empties the table and the code that ends the data, 18 bits that chance does not hit.
                    if (codes.Length == 0 && data.Length > 0 && !(ended && read == 3 && data[0] == 0x80 && data[1] == 0x40 && (data[2] & 0xC0) == 0x40)) return false;
                    // A missing end is a fault only in data that is whole. Such data does not read as metadata,
                    // but all of it unpacked, which encrypted bytes do not: that still tells which of the two it
                    // is. A few bytes do unpack by chance, half of all pairs for one, so they tell nothing.
                    few |= data.Length < MetadataTrialLeast;
                    if (!ended && !cut && codes.Length < MetadataTrialStep) { unpacks = !few; return false; }
                    data = codes.ToArray();
                    break;
                }
                case "ASCIIHexDecode" or "AHx": data = AsciiHex(data, DecodeLimit.Plain(long.MaxValue), ref damage); break;
                case "ASCII85Decode" or "A85": data = Ascii85(data, DecodeLimit.Plain(long.MaxValue), ref damage); break;
                case "RunLengthDecode" or "RL":
                    // A run of one byte unpacks to 128, so the input is bounded here as well.
                    cut |= data.Length > MetadataTrialStep;
                    data = RunLength(data.AsSpan(0, Math.Min(data.Length, MetadataTrialStep)), DecodeLimit.Plain(long.MaxValue), ref damage);
                    break;
                default: return false;
            }
            // Data that was cut for the trial ends in the middle of something: that is no fault of the file.
            if (damage != null && !cut) return false;
            if (data.Length > MetadataTrialStep) { data = data[..MetadataTrialStep]; cut = true; }
        }
        unpacks = inflated && !few;
        return !rows && BeginsAsXml(data.AsSpan(0, Math.Min(data.Length, MetadataTrialText)));
    }

    /// <summary>The first bytes that compressed data unpacks to, or null when it does not unpack.</summary>
    private static byte[]? InflateStart(byte[] input, int most, bool cut)
    {
        if (input.Length == 0) return [];
        byte[] output = new byte[most];
        int length = 0;
        try
        {
            using var z = new ZLibStream(new MemoryStream(input, writable: false), CompressionMode.Decompress);
            int n;
            while (length < most && (n = z.Read(output, length, most - length)) > 0) length += n;
        }
        // Thrown by z.Read when the bytes are not what the compression format allows, as in TryInflate: only the
        // file's data can cause it. Where the data was cut for the trial, what came out before its end is used.
        catch (Exception e) when (e is InvalidDataException or IOException) { if (!cut || length == 0) return null; }
        // Nothing came out of data that is there: not compressed data.
        if (length == 0 && !cut) return null;
        return output[..length];
    }

    /// <summary>
    /// Whether text begins as XML does: after a byte-order mark and white space, the character '&lt;', in UTF-8,
    /// UTF-16 or UTF-32 as the byte-order mark or the zero bytes of the first character tell. No text, or white
    /// space alone, is an empty packet and counts. Text has no control characters but tab, line feed, form feed
    /// and carriage return, and in UTF-16 and UTF-32 nothing that is no character; encrypted data has both, and
    /// so is not taken for text by a first byte that happens to be '&lt;'.
    /// </summary>
    internal static bool BeginsAsXml(ReadOnlySpan<byte> bytes)
    {
        Encoding encoding;
        int unit = 1;
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) { encoding = Encoding.Latin1; bytes = bytes[3..]; }
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0, 0, 0xFE, 0xFF])) { encoding = new UTF32Encoding(true, false); unit = 4; bytes = bytes[4..]; }
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE, 0, 0])) { encoding = Encoding.UTF32; unit = 4; bytes = bytes[4..]; }
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) { encoding = Encoding.BigEndianUnicode; unit = 2; bytes = bytes[2..]; }
        else if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) { encoding = Encoding.Unicode; unit = 2; bytes = bytes[2..]; }
        else if (bytes.Length >= 4 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 0 && bytes[3] != 0) { encoding = new UTF32Encoding(true, false); unit = 4; }
        else if (bytes.Length >= 4 && bytes[0] != 0 && bytes[1] == 0 && bytes[2] == 0 && bytes[3] == 0) { encoding = Encoding.UTF32; unit = 4; }
        else if (bytes.Length >= 2 && bytes[0] == 0 && bytes[1] != 0) { encoding = Encoding.BigEndianUnicode; unit = 2; }
        else if (bytes.Length >= 2 && bytes[0] != 0 && bytes[1] == 0) { encoding = Encoding.Unicode; unit = 2; }
        // The bytes of UTF-8 above 127 are no control characters, so each byte is looked at as it is.
        else encoding = Encoding.Latin1;
        string text = encoding.GetString(bytes[..(bytes.Length / unit * unit)]);
        bool begun = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '\t' or '\n' or '\f' or '\r' or ' ') continue;
            if (c < ' ' || c == '\u007F') return false;
            // What is no character in UTF-16 or UTF-32, half a pair or a number beyond the last character, comes
            // out as this one. Encrypted bytes are full of them. At the very end it may be a pair that was cut.
            if (unit > 1 && c == '�' && i < text.Length - 1) return false;
            if (!begun && c != '<') return false;
            begun = true;
        }
        return true;
    }

    /// <summary>The same for a caller that reports by itself: nothing is reported here.</summary>
    internal static byte[] Decode(PdfStream s, DecodeLimit limit, out string? damage, out string? passedOver)
    {
        damage = null;
        passedOver = null;
        var filter = s.Dictionary.Get("Filter");
        // Data that is not packed is as long as it is in the file. No limit is needed for it.
        if (filter is null) return s.RawData.ToArray();
        var parms = s.Dictionary.Get("DecodeParms") ?? s.Dictionary.Get("DP");
        var names = new List<string>();
        var parmList = new List<PdfObject?>();
        if (filter is PdfName n) { names.Add(n.Value); parmList.Add(parms); }
        else if (filter is PdfArray a)
        {
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] is not PdfName each)
                    throw new PdfFormatException(Say($"{Capital(Describe(s))} lists, as number {i + 1} of the filters its data is packed with (/Filter), something that is not the name of a filter."));
                names.Add(each.Value);
                // One dictionary beside a list of filters, where a list of dictionaries should stand, is taken
                // for each of them. Only one kind of filter reads it, so nothing is lost by that.
                parmList.Add(parms is PdfArray pa ? (i < pa.Count ? pa[i] : null) : parms);
            }
        }
        else throw new PdfFormatException($"{Capital(Describe(s))} does not say how its data is packed in a way that can be read: its /Filter is neither a name nor a list of names.");
        // The data as the file has it is read where it is. Each filter makes a new array from the one before.
        ReadOnlyMemory<byte> data = s.RawData;
        byte[]? unpacked = null;
        for (int i = 0; i < names.Count; i++)
        {
            string? found = null;
            switch (names[i])
            {
                case "FlateDecode" or "Fl":
                    var blocks = Inflate(data, limit, out found);
                    limit.Note(blocks.Length);
                    damage ??= found;
                    unpacked = Unpredict(blocks, parmList[i], s, ref damage, ref passedOver);
                    break;
                case "LZWDecode" or "LZW":
                    var codes = Lzw(data.Span, EarlyChange(parmList[i], ref passedOver), limit, long.MaxValue, out bool wrongCode, out bool ended);
                    limit.Note(codes.Length);
                    // The two things that can be wrong with the codes themselves. Data that is whole ends with
                    // its end code, and nothing else tells data that was cut between two codes from whole data.
                    if (wrongCode) damage ??= "its compressed data is damaged or cut short";
                    else if (!ended) damage ??= "its compressed data ends without the code that ends it, so it may be cut short";
                    unpacked = Unpredict(codes, parmList[i], s, ref damage, ref passedOver);
                    break;
                case "ASCIIHexDecode" or "AHx": unpacked = AsciiHex(data.Span, limit, ref damage); limit.Note(unpacked.Length); break;
                case "ASCII85Decode" or "A85": unpacked = Ascii85(data.Span, limit, ref damage); limit.Note(unpacked.Length); break;
                case "RunLengthDecode" or "RL": unpacked = RunLength(data.Span, limit, ref damage); limit.Note(unpacked.Length); break;
                default:
                    throw new PdfNotSupportedException($"{Capital(Describe(s))} is packed with the filter '{PdfParser.Shown(names[i])}', which NuxPdf cannot unpack.");
            }
            data = unpacked;
        }
        // A list of no filters: the data is not packed.
        return unpacked ?? s.RawData.ToArray();
    }

    /// <summary>
    /// Whether LZW data widens its codes one code early (/EarlyChange): it does unless the parameters say 0.
    /// Parameters that are no dictionary are told about where the predictor is read, see <see cref="Unpredict"/>.
    /// </summary>
    private static bool EarlyChange(PdfObject? stated, ref string? passedOver)
    {
        if (stated is not PdfDictionary parms) return true;
        int early = Parameter(parms, "EarlyChange", 1, ref passedOver);
        if (early is not (0 or 1))
            passedOver ??= Say($"the /EarlyChange in its /DecodeParms is {early}, where the format has 0 and 1, and was read as 1");
        return early != 0;
    }

    /// <summary>
    /// Unpacks LZW data as a PDF has it (ISO 32000-1, 7.4.4): codes of 9 to 12 bits, the first bit of each in
    /// the highest free bit of a byte. Codes 0 to 255 stand for a byte each, 256 empties the table, 257 ends
    /// the data, and each code from 258 on stands for what the code before it stood for with one more byte.
    /// </summary>
    /// <remarks>
    /// <para>The data comes from a file, so nothing in it is trusted. A code stands for 3,839 bytes at the
    /// most, since the table has room for 4,096 codes, and every byte that comes out goes through
    /// <paramref name="limit"/>: time and memory go with what is unpacked, and that stops at the limit.</para>
    /// <para>Two things that writers get wrong lose nothing and are read without a word: data that does not
    /// begin by emptying the table, which is empty at the start anyway, and data that goes on after the table
    /// is full without emptying it, where the codes stay 12 bits wide and no new ones are made.</para>
    /// </remarks>
    /// <param name="d">The compressed bytes.</param>
    /// <param name="early">
    /// Codes get a bit wider one code before the table needs it (/EarlyChange 1, which is what a file means
    /// that does not say), or only when it does (0).
    /// </param>
    /// <param name="limit">How many bytes the data may unpack to.</param>
    /// <param name="most">Unpacking stops, with nothing said, once this much has come out: for a trial of the start.</param>
    /// <param name="wrongCode">
    /// A code was read that the table does not have yet. What stood before it is given; what follows it cannot
    /// be read, because every later code builds on it.
    /// </param>
    /// <param name="ended">The code that ends the data was read. Data that is whole has it.</param>
    /// <param name="read">How many of the bytes were taken in before unpacking stopped.</param>
    /// <exception cref="PdfFormatException">The data unpacks to more than the limit.</exception>
    internal static Unpacked Lzw(ReadOnlySpan<byte> d, bool early, DecodeLimit limit, long most, out bool wrongCode, out bool ended, out int read)
    {
        const int Clear = 256, End = 257, First = 258, Size = 4096;
        wrongCode = false;
        ended = false;
        read = 0;
        // Text packs to a third or so. More room is found as it is needed.
        var o = new Unpacked(d.Length * 3L, limit);
        // No bytes at all: an empty stream that names a compression all the same. Nothing is lost, as with Flate.
        if (d.Length == 0) { ended = true; return o; }
        // What a code from 258 on stands for: what another code stands for (before), and one more byte (last).
        // Its first byte and its length are kept so that it can be written from its end without being measured.
        // The tables are 28 KB together, which is not put on a stack that the nesting of a file's objects may have used up.
        Span<ushort> before = new ushort[Size], length = new ushort[Size];
        Span<byte> last = new byte[Size], first = new byte[Size], text = new byte[Size];
        for (int i = 0; i < 256; i++) { last[i] = first[i] = (byte)i; length[i] = 1; }
        int next = First, width = 9, previous = -1, at = 0, have = 0;
        uint bits = 0;
        while (o.Length < most)
        {
            while (have < width && at < d.Length) { bits = bits << 8 | d[at++]; have += 8; }
            // The bits that are left are fewer than a code has: the padding of the last byte, or data that was cut.
            if (have < width) break;
            int code = (int)(bits >> (have - width)) & ((1 << width) - 1);
            have -= width;
            if (code == Clear) { next = First; width = 9; previous = -1; continue; }
            if (code == End) { ended = true; break; }
            if (code < next)
            {
                // A code the table has. The one that comes next in the table is what the code before stood
                // for, with the first byte of this one.
                if (previous >= 0 && next < Size) Add(before, last, first, length, next++, previous, first[code]);
            }
            // The one code that is used before it is in the table: what the code before stood for, with its own
            // first byte again.
            else if (code == next && previous >= 0 && next < Size) Add(before, last, first, length, next++, previous, first[previous]);
            else { wrongCode = true; break; }
            int count = length[code];
            for (int c = code, i = count - 1; i >= 0; i--, c = before[c]) text[i] = last[c];
            o.Add(text[..count]);
            previous = code;
            // The writer is one code ahead of the reader in filling the table. So the codes are a bit wider
            // from here on when the table has all the codes of this width but one (early) or all of them.
            if (width < 12 && next + (early ? 1 : 0) >= 1 << width) width++;
        }
        read = at;
        // One byte more than the limit is held, as in TryInflate. Nothing beyond that byte was unpacked.
        if (o.Length > limit.Bytes) throw limit.Over();
        return o;

        static void Add(Span<ushort> before, Span<byte> last, Span<byte> first, Span<ushort> length, int code, int previous, byte ending)
        {
            before[code] = (ushort)previous;
            last[code] = ending;
            first[code] = first[previous];
            length[code] = (ushort)(length[previous] + 1);
        }
    }

    // The same, for a caller that does not ask how many bytes were taken in.
    internal static Unpacked Lzw(ReadOnlySpan<byte> d, bool early, DecodeLimit limit, long most, out bool wrongCode, out bool ended) =>
        Lzw(d, early, limit, most, out wrongCode, out ended, out _);

    /// <summary>
    /// A number of the parameters of a filter. One that is there and is not a number is passed over, as if it
    /// were not there, and that is told.
    /// </summary>
    private static int Parameter(PdfDictionary parms, string key, int otherwise, ref string? passedOver)
    {
        var value = parms.Get(key);
        if (value is PdfNumber number) return number.AsInt;
        if (value != null) passedOver ??= Say($"the /{key} in its /DecodeParms is not a number, and was passed over");
        return otherwise;
    }

    /// <summary>
    /// What was unpacked as one array, with what was done to it before it was compressed undone: each byte
    /// had what stands before or above it taken from it (/Predictor), which makes pictures and tables pack
    /// better. The array is made here, from the blocks, so the data is copied once whether there is
    /// something to undo or not.
    /// </summary>
    private static byte[] Unpredict(Unpacked unpacked, PdfObject? stated, PdfStream s, ref string? damage, ref string? passedOver)
    {
        if (stated is null or PdfNull) return unpacked.ToArray();
        if (stated is not PdfDictionary parms)
        {
            passedOver ??= "its /DecodeParms is not a dictionary, and was passed over";
            return unpacked.ToArray();
        }
        int predictor = Parameter(parms, "Predictor", 1, ref passedOver);
        if (predictor < 1)
        {
            // The format has no predictor below 1, and 1 stands for none. Files that say 0 mean none.
            passedOver ??= Say($"the /Predictor in its /DecodeParms is {predictor}, which the format does not have, and was read as none");
            return unpacked.ToArray();
        }
        if (predictor == 1) return unpacked.ToArray();
        int colors = Parameter(parms, "Colors", 1, ref passedOver), bpc = Parameter(parms, "BitsPerComponent", 8, ref passedOver), columns = Parameter(parms, "Columns", 1, ref passedOver);
        if (predictor is not (2 or (>= 10 and <= 15)) || colors is < 1 or > 32 || bpc is < 1 or > 16 || columns < 1)
            throw new PdfFormatException(Say($"{Capital(Describe(s))} says its data was prepared for compression in a way that cannot be right: /DecodeParms has Predictor {predictor}, Colors {colors}, BitsPerComponent {bpc} and Columns {columns}."));
        int bpp = Math.Max(1, colors * bpc / 8);
        // Counted in 64 bits: the three numbers come from the file, and their product does not fit in 32.
        long rowLength = ((long)colors * bpc * columns + 7) / 8;
        if (predictor == 2)
        {
            if (bpc != 8)
                throw new PdfNotSupportedException(Say($"{Capital(Describe(s))} was prepared for compression with the TIFF predictor at {bpc} bits for each component. NuxPdf undoes that predictor at 8 bits only."));
            var data = unpacked.ToArray();
            if (rowLength <= data.Length)
            {
                int rowLen = (int)rowLength;
                for (int r = 0; r <= data.Length - rowLen; r += rowLen)
                    for (int i = bpp; i < rowLen; i++) data[r + i] += data[r + i - bpp];
            }
            if (data.Length % rowLength != 0) damage ??= "its data ends in the middle of a row";
            return data;
        }
        // A row of PNG data has one more byte, in front, that says how the row was filtered.
        long length = unpacked.Length;
        int rows = (int)(length / (rowLength + 1));
        if (rows == 0)
        {
            if (length > 0) damage ??= "its data ends in the middle of a row";
            return Array.Empty<byte>();
        }
        int rowBytes = (int)rowLength;
        // Each row is read from the blocks into its place in the result, and undone there: what a byte needs
        // for that, the bytes before it and the row above, is in the result already.
        var output = new byte[rows * rowBytes];
        var reader = new Unpacked.Reader(unpacked);
        Span<byte> filter = stackalloc byte[1];
        bool strange = false;
        for (int r = 0; r < rows; r++)
        {
            reader.Read(filter);
            var row = output.AsSpan(r * rowBytes, rowBytes);
            reader.Read(row);
            // A row that says it was filtered in a way the format does not have is left as it is.
            if (filter[0] > 4) strange = true;
            else UnfilterPngRow(filter[0], row, r > 0 ? output.AsSpan((r - 1) * rowBytes, rowBytes) : default, bpp);
        }
        if (strange) damage ??= "a row of its data says it was filtered in a way the format does not have, and was left as it is";
        if (length != rows * ((long)rowBytes + 1)) damage ??= "its data ends in the middle of a row";
        return output;
    }

    /// <summary>Undoes the PNG filter of one row, in place.</summary>
    /// <param name="type">How the row was filtered: 0 to 4.</param>
    /// <param name="row">The row as it was stored. It is changed into what it stands for.</param>
    /// <param name="above">The row above it, undone already, or nothing for the first row.</param>
    /// <param name="bpp">How many bytes one pixel takes, 1 at the least.</param>
    private static void UnfilterPngRow(int type, Span<byte> row, ReadOnlySpan<byte> above, int bpp)
    {
        if (type == 0) return;
        bool first = above.IsEmpty;
        for (int i = 0; i < row.Length; i++)
        {
            int a = i >= bpp ? row[i - bpp] : 0;
            int b = first ? 0 : above[i];
            int c = !first && i >= bpp ? above[i - bpp] : 0;
            int x = row[i];
            row[i] = (byte)(type switch
            {
                1 => x + a,
                2 => x + b,
                3 => x + ((a + b) >> 1),
                _ => x + Paeth(a, b, c),
            });
        }
    }

    /// <summary>Reverses PNG row filters. Input rows carry a leading filter-type byte.</summary>
    internal static void UnfilterPng(byte[] input, byte[] output, int rows, int rowLen, int bpp)
    {
        for (int r = 0; r < rows; r++)
        {
            int src = r * (rowLen + 1), dst = r * rowLen, prev = dst - rowLen;
            int type = input[src++];
            for (int i = 0; i < rowLen; i++)
            {
                int a = i >= bpp ? output[dst + i - bpp] : 0;
                int b = r > 0 ? output[prev + i] : 0;
                int c = r > 0 && i >= bpp ? output[prev + i - bpp] : 0;
                int x = input[src + i];
                int v = type switch
                {
                    1 => x + a,
                    2 => x + b,
                    3 => x + ((a + b) >> 1),
                    4 => x + Paeth(a, b, c),
                    _ => x,
                };
                output[dst + i] = (byte)v;
            }
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static bool IsSpace(byte b) => b is 0 or 9 or 10 or 12 or 13 or 32;

    // The three decoders below read to the end mark of their encoding ('>', '~>', the byte 128) or, when the
    // mark is missing, to the end of the data. Data without its end mark is whole all the same, so nothing is
    // lost and nothing is reported. Each stops at the limit like the decompressor does: two bytes of run-length
    // data stand for up to 128, and one character of ASCII85 for four.
    private static byte[] AsciiHex(ReadOnlySpan<byte> d, DecodeLimit limit, ref string? damage)
    {
        var o = new Unpacked(d.Length / 2 + 1L, limit);
        int hi = -1;
        bool strange = false;
        foreach (byte b in d)
        {
            if (b == '>') break;
            int v = b >= '0' && b <= '9' ? b - '0' : b >= 'a' && b <= 'f' ? b - 'a' + 10 : b >= 'A' && b <= 'F' ? b - 'A' + 10 : -1;
            if (v < 0) { strange |= !IsSpace(b); continue; }
            if (hi < 0) hi = v; else { o.Add((byte)(hi << 4 | v)); hi = -1; }
        }
        if (hi >= 0) o.Add((byte)(hi << 4));
        if (strange) damage ??= "its hexadecimal data holds characters that are not hexadecimal digits, which were left out";
        return o.ToArray();
    }

    private static byte[] Ascii85(ReadOnlySpan<byte> d, DecodeLimit limit, ref string? damage)
    {
        var o = new Unpacked(d.Length / 5 * 4 + 4L, limit);
        ulong tuple = 0; int count = 0;
        bool strange = false;
        foreach (byte b in d)
        {
            if (b == '~') break;
            if (b <= 32) continue;
            if (b == 'z' && count == 0) { o.Add(0, 4); continue; }
            if (b < '!' || b > 'u') { strange = true; continue; }
            tuple = tuple * 85 + (uint)(b - '!');
            if (++count == 5)
            {
                // Five characters can say more than four bytes hold. The four low bytes are kept.
                strange |= tuple > uint.MaxValue;
                o.Add((byte)(tuple >> 24)); o.Add((byte)(tuple >> 16)); o.Add((byte)(tuple >> 8)); o.Add((byte)tuple);
                tuple = 0; count = 0;
            }
        }
        if (count > 1)
        {
            for (int i = count; i < 5; i++) tuple = tuple * 85 + 84;
            for (int i = 0; i < count - 1; i++) o.Add((byte)(tuple >> (24 - 8 * i)));
        }
        // One character alone at the end stands for no byte.
        else if (count == 1) strange = true;
        if (strange) damage ??= "its ASCII85 data holds characters or groups that the encoding does not have, which were left out or cut";
        return o.ToArray();
    }

    private static byte[] RunLength(ReadOnlySpan<byte> d, DecodeLimit limit, ref string? damage)
    {
        var o = new Unpacked(d.Length * 2L, limit);
        int i = 0;
        bool cut = false;
        while (i < d.Length)
        {
            int n = d[i++];
            if (n == 128) break;
            if (n < 128)
            {
                int have = Math.Min(n + 1, d.Length - i);
                o.Add(d.Slice(i, have));
                i += have;
                cut |= have < n + 1;
            }
            else if (i < d.Length) o.Add(d[i++], 257 - n);
            else cut = true;
        }
        if (cut) damage ??= "its run-length data ends in the middle of a run";
        return o.ToArray();
    }
}

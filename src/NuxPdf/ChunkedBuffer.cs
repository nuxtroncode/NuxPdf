namespace NuxPdf;

/// <summary>
/// Bytes held in memory as a list of chunks of <see cref="Size"/> bytes, or fewer at the start, which is what the asynchronous methods
/// write and read one at a time. Growing it never copies what it holds, unlike a <see cref="MemoryStream"/>, which
/// doubles its array: so a file made here is held once, in chunks that each stay below the large object heap.
/// As a stream it can only be written to; the saving code writes the file into it.
/// </summary>
/// <param name="first">The size of the first chunk. Each one after it has twice the size, up to <see cref="Size"/>: a small file then takes little more than its own length.</param>
internal sealed class ChunkedBuffer(int first = ChunkedBuffer.Size) : Stream
{
    /// <summary>The size of a chunk: 80 KiB, the buffer size of <see cref="Stream.CopyToAsync(Stream)"/>.</summary>
    public const int Size = 81920;

    private readonly List<byte[]> _chunks = new();
    private int _usedInLast;
    private int _next = first;
    private long _length;

    /// <summary>The chunks in order; the last one is cut to what it holds.</summary>
    public IEnumerable<ReadOnlyMemory<byte>> Chunks
    {
        get
        {
            for (int i = 0; i < _chunks.Count; i++)
                yield return i < _chunks.Count - 1 ? _chunks[i] : _chunks[i].AsMemory(0, _usedInLast);
        }
    }

    /// <summary>Room at the end to read into. Call <see cref="Advance"/> with what was put there.</summary>
    public Memory<byte> Free()
    {
        if (_chunks.Count == 0 || _usedInLast == _chunks[^1].Length)
        {
            _chunks.Add(new byte[_next]);
            _usedInLast = 0;
            _next = Math.Min(2 * _next, Size);
        }
        return _chunks[^1].AsMemory(_usedInLast);
    }

    public void Advance(int count)
    {
        _usedInLast += count;
        _length += count;
    }

    /// <summary>All the bytes in one array of exactly their length.</summary>
    /// <exception cref="IOException">There are more than an array can hold.</exception>
    public byte[] ToArray()
    {
        if (_length > Array.MaxLength) throw new IOException("The data is larger than 2 GB, which is more than NuxPdf can hold.");
        var all = new byte[_length];
        int at = 0;
        foreach (var chunk in Chunks) { chunk.Span.CopyTo(all.AsSpan(at)); at += chunk.Length; }
        return all;
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            var free = Free().Span;
            int n = Math.Min(free.Length, buffer.Length);
            buffer[..n].CopyTo(free);
            Advance(n);
            buffer = buffer[n..];
        }
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override void WriteByte(byte value) => Write(new ReadOnlySpan<byte>(in value));

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _length;
    public override long Position { get => _length; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

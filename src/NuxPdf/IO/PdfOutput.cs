using System.Buffers.Binary;
using System.Text;
using NuxPdf.Objects;

namespace NuxPdf.IO;

/// <summary>Serializes an object graph, numbering indirect objects as they are first referenced.</summary>
internal sealed partial class PdfOutput
{
    private const int ObjectsPerStream = 200;

    private Stream _s;
    private long _pos;
    private readonly Dictionary<PdfRef, int> _numbers = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<PdfRef> _pending = new();
    // Per object number: where it lives. For packed objects Offset is the number of the object stream.
    private readonly List<(long Offset, int Index, bool Packed)> _entries = new() { (0, 0, false) };

    // The file that the document was opened from; null for one that was made here.
    private readonly PdfReader? _file;

    public PdfOutput(Stream s, PdfReader? file) => (_s, _file) = (s, file);

    /// <summary>When set, strings and stream data of indirect objects are encrypted as they are written.</summary>
    public Encryptor? Encryptor;
    private bool _insideObject;

    /// <summary>The fonts and pictures of imported documents that the file has once. Null where each object is written.</summary>
    public PdfDocument.SharedInFile? Shared;
    private readonly Queue<PdfRef> _last = new();

    // The number of the indirect object being written, from which RC4 and AES-128 make the key of its strings and streams.
    private int _number;

    /// <summary>Set while the value of a signature (/Contents) is written: the one string that is never encrypted.</summary>
    public bool InTheClear;

    public bool Encrypting => Encryptor != null && _insideObject && !InTheClear;
    /// <summary>A string of the object being written, encrypted; null when strings are written as they are.</summary>
    public byte[]? EncryptString(ReadOnlySpan<byte> data) => Encryptor!.EncryptString(data, _number);
    /// <summary>The data of a stream, the object being written, encrypted; null when it is written as it is.</summary>
    public byte[]? EncryptStream(PdfStream stream) => Encryptor!.EncryptStream(stream, _number);

    /// <summary>Whether a signature was written that somebody has made: it is over the bytes of another file.</summary>
    public bool WroteASignature { get; private set; }

    /// <summary>Looks at a dictionary with a /ByteRange, which is a signature. One whose value is still to come, nothing or zeros, is none yet.</summary>
    public void MetByteRange(PdfDictionary d) =>
        WroteASignature |= d.Get("ByteRange") is PdfArray { Count: > 0 } && d.Get("Contents") is PdfString value && value.Bytes.AsSpan().ContainsAnyExcept((byte)0);

    // The arrays and dictionaries that are being written, each in the one before, and the outermost of them.
    private int _depth;
    private PdfObject? _outermost;

    /// <summary>Called before an array or a dictionary is written, and <see cref="Leave"/> after it. What the reader would not read back is refused.</summary>
    /// <exception cref="InvalidOperationException">The object holds itself, or is nested too deep.</exception>
    public void Enter(PdfObject container, int entries)
    {
        if (_depth++ == 0) _outermost = container;
        // One with something in it is refused at this depth, so none is ever deeper.
        if (_depth == PdfObject.MaxNesting && entries > 0) throw HoldsItself.Refusal(_outermost!, "so it is not saved", streamsApart: true);
    }

    public void Leave() => _depth--;

    /// <summary>Whether what is written now is inside an array or a dictionary, that of a stream included.</summary>
    public bool Inside => _depth > 0;

    // The trailer, which no object holds.
    private PdfDictionary? _trailer;
    private string Where => _depth == 0 || ReferenceEquals(_outermost, _trailer) ? "the trailer" : HoldsItself.Named(_outermost!);

    /// <summary>The refusal of a null that a program put into <see cref="PdfArray.Items"/> or <see cref="PdfDictionary.Entries"/>, which take one without a word.</summary>
    /// <param name="what">What is null: "Object 3 of an array".</param>
    public InvalidOperationException NullAt(string what) => new(PdfWarningLog.Say($"{what} in {Where} is null, so the document is not saved. Take it out. {PdfArray.UsePdfNull}"));

    public void Ascii(string text)
    {
        Span<byte> buf = text.Length <= 512 ? stackalloc byte[text.Length] : new byte[text.Length];
        for (int i = 0; i < text.Length; i++) buf[i] = (byte)text[i];
        Bytes(buf);
    }

    public void Bytes(ReadOnlySpan<byte> b) { _s.Write(b); _pos += b.Length; }

    // The number of each stream that is an object already. Null until an array or a dictionary is met that holds a
    // stream itself, which few documents have: the others pay nothing for this.
    private Dictionary<PdfStream, int>? _streams;

    /// <exception cref="InvalidOperationException">
    /// The object is one of another opened file. What it leads to, up to all pages of that file, would be written too.
    /// </exception>
    public int NumberOf(PdfRef r)
    {
        if (_numbers.TryGetValue(r, out int n)) return n;
        // Added to a file: an object of the file keeps its number, and is not written for being named.
        if (_appending && r.Number > 0 && ReferenceEquals(r.File, _file)) return r.Number;
        if (_appending && r.File is { } drawn && ReferenceEquals(drawn, Drawing)) return Enqueue(r, _pending);
        if (r.File is { } other && !ReferenceEquals(other, _file)) throw OfAnotherFile(r.Number);
        // A reference that a program made to another reference is the object at the end, not an object that is only a
        // reference. Not where the references go round in a ring, which lead to no object, and not the copy of an object
        // that is only a reference in the file it was imported from: that stays as the file has it.
        if (r.File is null && !r.OnlyAReferenceInItsFile && r.AsRead is PdfRef)
        {
            var last = r;
            for (int steps = 0; steps < PdfObject.LongestChain && last is { File: null, OnlyAReferenceInItsFile: false, AsRead: PdfRef further }; steps++) last = further;
            if (last.File is not null || last.AsRead is not PdfRef) return _numbers[r] = NumberOf(last);
        }
        if (Shared?.For(r) is { } one && !ReferenceEquals(one, r)) return _numbers[r] = _numbers.TryGetValue(one, out n) ? n : Enqueue(one, Shared.IsLast(one) ? _last : _pending);
        // Written already, or about to be, for a dictionary or an array that holds the stream itself. A stream that
        // something holds has been read, so nothing needs to be read to know this.
        var stream = _streams is null ? null : r.AsRead as PdfStream;
        if (stream is not null && _streams!.TryGetValue(stream, out n)) return _numbers[r] = n;
        n = Enqueue(r, _pending);
        if (stream is not null) _streams![stream] = n;
        return n;
    }

    private int Enqueue(PdfRef r, Queue<PdfRef> to)
    {
        int n = _appending ? _next++ : _entries.Count;
        _numbers[r] = n;
        if (!_appending) _entries.Add(default);
        to.Enqueue(r);
        return n;
    }

    /// <summary>The number of a stream that an array or a dictionary holds itself: that of the object it is, or else a new one.</summary>
    /// <exception cref="InvalidOperationException">The stream is one of another opened file.</exception>
    public int NumberOf(PdfStream stream)
    {
        // A copy that ImportPages made has a home, and is no longer one of the file it came from.
        if (stream is { Origin: { } other, Home: null } && !ReferenceEquals(other, _file) && !ReferenceEquals(other, Drawing)) throw OfAnotherFile(stream.OriginNumber);
        if (_streams is null)
        {
            _streams = new(ReferenceEqualityComparer.Instance);
            foreach (var (r, number) in _numbers) if (r.AsRead is PdfStream known) _streams.TryAdd(known, number);
        }
        return _streams.TryGetValue(stream, out int n) ? n : NumberOf(new PdfRef(stream));
    }

    private InvalidOperationException OfAnotherFile(int number) =>
        new(PdfWarningLog.Say($"This document holds object {number} of another opened file, in {Where}. All that object leads to would be saved in this file, which can be every page of the other, so it is not saved. Take it out, and copy pages with {nameof(PdfDocument.ImportPages)}."));

    /// <param name="trailer">Holds /Root, /Info and /ID.</param>
    /// <param name="compress">
    /// Packs everything except streams into compressed object streams with a cross-reference stream
    /// (PDF 1.5). This matters most for tagged documents, whose structure is tens of thousands of small objects.
    /// </param>
    public void WriteDocument(PdfDictionary trailer, bool compress)
    {
        Ascii("%PDF-1.7\n");
        Bytes(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' });

        // Objects that are only references on the way to the catalog of a protected file would be in an encrypted object stream: see below.
        if (Encryptor != null && trailer["Root"] is PdfRef { Value: PdfRef } root && root.Resolve() is PdfDictionary)
        {
            while (root.Value is PdfRef next) root = next;
            trailer = new PdfDictionary(trailer) { ["Root"] = root };
        }

        var main = _s;
        var packed = new MemoryStream();
        var packedIndex = new List<(int Number, int Offset)>();
        var catalog = trailer.Get("Root")?.Resolve();

        void FlushPacked()
        {
            if (packedIndex.Count == 0) return;
            var header = new StringBuilder();
            foreach (var (number, offset) in packedIndex) header.Append(number).Append(' ').Append(offset).Append(' ');
            var head = Encoding.ASCII.GetBytes(header.ToString());
            var body = new byte[head.Length + packed.Length];
            head.CopyTo(body, 0);
            packed.GetBuffer().AsSpan(0, (int)packed.Length).CopyTo(body.AsSpan(head.Length));
            var dict = new PdfDictionary();
            dict.Set("Type", "ObjStm");
            dict.Set("N", (long)packedIndex.Count);
            dict.Set("First", (long)head.Length);
            int streamNumber = _entries.Count;
            _entries.Add((_pos, 0, false));
            for (int i = 0; i < packedIndex.Count; i++) _entries[packedIndex[i].Number] = (streamNumber, i, true);
            WriteIndirect(streamNumber, PdfStream.Create(body, compress: true, dict));
            packed.SetLength(0);
            packedIndex.Clear();
        }

        // Reserve numbers for everything the trailer points at, then drain the queue.
        foreach (var v in trailer.Entries.Values) if (v is PdfRef r) NumberOf(r);
        // The trailer is written last, when no object can follow any more. Writing it to nowhere now gives a number to
        // what is deeper in it, and to a stream that it holds itself.
        _trailer = trailer;
        long start = _pos;
        _s = Stream.Null;
        trailer.Write(this);
        _s = main;
        _pos = start;
        while (_pending.Count + _last.Count > 0)
        {
            var r = (_pending.Count > 0 ? _pending : _last).Dequeue();
            int n = _numbers[r];
            var value = r.Value;
            // An object that is only a reference to another: where that leads to no object, the file it came
            // from says so now, and the object is written as null.
            if (value is PdfRef) { r.Resolve(); value = r.Value; }
            // Adobe Reader reads the catalog before it asks for the password. In an encrypted object stream it cannot, and calls the file damaged.
            if (compress && value is not PdfStream && !(Encryptor != null && ReferenceEquals(value, catalog)))
            {
                // Inside an object stream objects are not encrypted one by one; the stream as a whole is.
                packedIndex.Add((n, (int)packed.Length));
                long savedPos = _pos;
                _s = packed;
                value.Write(this);
                Bytes(" "u8);
                _s = main;
                _pos = savedPos;
                if (packedIndex.Count >= ObjectsPerStream) FlushPacked();
                continue;
            }
            _entries[n] = (_pos, 0, false);
            WriteIndirect(n, value);
        }
        FlushPacked();

        var t = new PdfDictionary(trailer);
        if (Encryptor != null) t["Encrypt"] = Encryptor.Dictionary; // direct, so it is written in the clear
        long xref = _pos;
        if (!compress)
        {
            int size = _entries.Count;
            var sb = new StringBuilder();
            sb.Append("xref\n0 ").Append(size).Append('\n');
            sb.Append("0000000000 65535 f \n");
            for (int i = 1; i < size; i++) sb.Append(_entries[i].Offset.ToString("D10")).Append(" 00000 n \n");
            Ascii(sb.ToString());
            t.Set("Size", (long)size);
            Ascii("trailer\n");
            t.Write(this);
        }
        else
        {
            // The cross-reference stream describes itself too, so it gets the last object number.
            int number = _entries.Count;
            _entries.Add((xref, 0, false));
            int size = _entries.Count;
            int width = xref > uint.MaxValue ? 8 : 4;
            var rows = new byte[size * (1 + width + 2)];
            var span = rows.AsSpan();
            for (int i = 0; i < size; i++)
            {
                var row = span.Slice(i * (3 + width), 3 + width);
                var e = _entries[i];
                row[0] = (byte)(i == 0 ? 0 : e.Packed ? 2 : 1);
                if (width == 8) BinaryPrimitives.WriteUInt64BigEndian(row[1..], (ulong)e.Offset);
                else BinaryPrimitives.WriteUInt32BigEndian(row[1..], (uint)e.Offset);
                BinaryPrimitives.WriteUInt16BigEndian(row[(1 + width)..], (ushort)(i == 0 ? 65535 : e.Index));
            }
            t.Set("Type", "XRef");
            t.Set("Size", (long)size);
            t["W"] = new PdfArray(new PdfObject[] { new PdfNumber(1L), new PdfNumber((long)width), new PdfNumber(2L) });
            Ascii(number + " 0 obj\n");
            PdfStream.Create(rows, compress: true, t).Write(this); // never encrypted
            Ascii("\nendobj\n");
        }
        Ascii("\nstartxref\n" + xref + "\n%%EOF\n");
    }

    private void WriteIndirect(int number, PdfObject value, int generation = 0)
    {
        Ascii(number + " " + generation + " obj\n");
        _insideObject = true;
        _number = number;
        value.Write(this);
        _insideObject = false;
        Ascii("\nendobj\n");
        Wrote?.Invoke(value);
    }

    /// <summary>Called after each object was written, in the order of their numbers from 1, where two documents are compared as they are written.</summary>
    public Action<PdfObject>? Wrote;

    /// <summary>
    /// A value as it was written, or would be, with the numbers that references were given: for comparing what two
    /// documents wrote, after <see cref="WriteDocument"/>. Nothing goes to the stream.
    /// </summary>
    public byte[] AsWritten(PdfObject value)
    {
        var (main, pos) = (_s, _pos);
        var bytes = new MemoryStream();
        _s = bytes;
        try { value.Write(this); }
        finally { (_s, _pos) = (main, pos); }
        return bytes.ToArray();
    }
}

/// <summary>A stream that only hashes what is written to it: a file is written here to make its identifier from its content.</summary>
internal sealed class HashingStream(System.Security.Cryptography.IncrementalHash hash) : Stream
{
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => hash.AppendData(buffer, offset, count);
    public override void Write(ReadOnlySpan<byte> buffer) => hash.AppendData(buffer);
}

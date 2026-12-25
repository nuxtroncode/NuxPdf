namespace NuxPdf.Imaging;

/// <summary>
/// Takes the compressed samples of an image as the compressor makes them and gives them in one piece of
/// memory at the end, without holding much more on the way than they can come to.
/// </summary>
/// <remarks>
/// <para>
/// How long compressed data will be is not known until it is all there: anything between a thousandth of what
/// goes in and a little more than all of it. A buffer that doubles when it is full, and is copied into an
/// array of the right length at the end, holds up to three times the data at its worst. For a picture of
/// noise at the limit of what is loaded that is three times the limit.
/// </para>
/// <para>
/// So the data is kept in pieces to begin with. After every piece of samples that the compressor has been
/// given, <see cref="StillToCome"/> is told how many samples are left, and from that it is known how long the
/// result can still become. The pieces are put together into one array of that length at the moment when the
/// pieces and that array together would otherwise come to more than <see cref="MayHold"/>, and the rest is
/// written straight into the array. Data that never gets that far is copied into an array of its own length
/// at the end, which the same sum has shown to be within the same bound.
/// </para>
/// <para>
/// What this costs: an image whose first part compresses badly and whose rest compresses well keeps an
/// array that is longer than its data. For a picture that compresses evenly that is a sixth longer at the
/// worst, which is at about 70 %; and it is never longer than the most its data could have been, which is
/// what a picture of noise keeps.
/// </para>
/// </remarks>
internal sealed class CompressedBytes : Stream
{
    /// <summary>The length of the first piece. Each further piece is as long as all before it together, up to <see cref="LongestPiece"/>.</summary>
    internal const int FirstPiece = 4096;

    /// <summary>The longest a piece gets.</summary>
    internal const int LongestPiece = 1 << 18;

    /// <summary>
    /// What the compressor may hold back of the samples it has been given. It writes them out a block at a
    /// time, and a block is 16,383 literal bytes or references to earlier bytes at the most, which take up to
    /// 31 bits each: 64 KB.
    /// </summary>
    internal const int HeldBack = 1 << 16;

    /// <summary>
    /// An array of no more than this is always exchanged for one of the length of its data at the end, when
    /// it is much longer than that: for a moment both are held, whatever the bound.
    /// </summary>
    internal const int SmallArray = 1 << 20;

    /// <summary>
    /// What may always be held in pieces, whatever the bound that was asked for: without it the data of a
    /// small picture would go into an array of the most it could be before anything is known about it.
    /// </summary>
    internal const int Spare = 1 << 18;

    private readonly List<byte[]> _pieces = new();
    private readonly int _firstPiece;
    private int _usedOfLast;
    private long _inPieces;
    private byte[]? _whole;
    private long _length;

    /// <summary>
    /// The most bytes that compressing this many can give. Data that does not compress is stored as it is,
    /// in blocks of 16 KB with five bytes in front of each: three hundredths of a percent more. A twentieth
    /// of a percent is allowed, and 64 bytes for the start and the end.
    /// </summary>
    internal static long Most(long samples) => samples + (samples >> 11) + 64;

    /// <summary>
    /// The most bytes this object holds at any moment, in its pieces and its array together. It can be passed
    /// by what is written between one call of <see cref="StillToCome"/> and the next.
    /// </summary>
    internal long MayHold { get; }

    /// <summary>
    /// The most bytes that were held at one moment: the pieces and the arrays as they were made, full or not,
    /// with the moments counted at which pieces were copied into an array and both were there.
    /// </summary>
    internal long MostHeld { get; private set; }

    /// <summary>True from the moment the data is in one array.</summary>
    internal bool InOnePiece => _whole is not null;

    /// <param name="samples">How many bytes the compressor will be given in all.</param>
    /// <param name="mayHold">
    /// How many bytes may be held at one moment. It is never taken to be less than the most the result can
    /// be and <see cref="Spare"/>, which is what data that does not compress needs whatever is done.
    /// </param>
    public CompressedBytes(long samples, long mayHold)
    {
        MayHold = Math.Max(mayHold, Most(samples) + HeldBack + Spare);
        // A picture of a few bytes gets a piece of a few bytes.
        _firstPiece = (int)Math.Min(FirstPiece, Most(samples));
    }

    /// <summary>How long the next piece would be.</summary>
    private int NextPiece => (int)Math.Clamp(_inPieces, _firstPiece, LongestPiece);

    /// <summary>
    /// Says how many bytes the compressor has still to be given. To be called whenever it has been given some.
    /// </summary>
    public void StillToCome(long samples)
    {
        if (_whole is not null) return;
        long canBecome = _length + Most(samples) + HeldBack;
        // The piece that may be needed before the next call is counted now: afterwards would be too late.
        if (_inPieces + NextPiece + canBecome <= MayHold) return;
        _whole = new byte[canBecome];
        MostHeld = Math.Max(MostHeld, _inPieces + _whole.Length);
        CopyPiecesTo(_whole);
        _pieces.Clear();
        _inPieces = 0;
    }

    public override void Write(ReadOnlySpan<byte> bytes)
    {
        if (_whole is not null)
        {
            // The array is as long as the data can become, so this is for a compressor that does what none
            // does: the result stays right, and only the bound on what is held is passed.
            if (_length + bytes.Length > _whole.Length)
            {
                int was = _whole.Length;
                Array.Resize(ref _whole, checked((int)Math.Max(_length + bytes.Length, was + (was >> 3) + FirstPiece)));
                MostHeld = Math.Max(MostHeld, (long)was + _whole.Length);
            }
            bytes.CopyTo(_whole.AsSpan((int)_length));
            _length += bytes.Length;
            return;
        }
        while (bytes.Length > 0)
        {
            if (_pieces.Count == 0 || _usedOfLast == _pieces[^1].Length)
            {
                var piece = new byte[NextPiece];
                _pieces.Add(piece);
                _inPieces += piece.Length;
                _usedOfLast = 0;
                MostHeld = Math.Max(MostHeld, _inPieces);
            }
            byte[] last = _pieces[^1];
            int taken = Math.Min(bytes.Length, last.Length - _usedOfLast);
            bytes[..taken].CopyTo(last.AsSpan(_usedOfLast));
            _usedOfLast += taken;
            _length += taken;
            bytes = bytes[taken..];
        }
    }

    /// <summary>The data, when the compressor has ended it. Nothing may be written after this.</summary>
    public ReadOnlyMemory<byte> Finish()
    {
        if (_whole is not null)
        {
            // An array that is more than an eighth longer than its data is given up for one of the right
            // length where both can be held for a moment: within the bound, or when the array is a small one.
            bool muchLonger = _whole.Length - _length > _length >> 3;
            bool bothCanBeHeld = _whole.Length + _length <= MayHold || _whole.Length <= SmallArray;
            if (!muchLonger || !bothCanBeHeld) return _whole.AsMemory(0, (int)_length);
            MostHeld = Math.Max(MostHeld, _whole.Length + _length);
            return _whole.AsSpan(0, (int)_length).ToArray();
        }
        var all = new byte[_length];
        MostHeld = Math.Max(MostHeld, _inPieces + all.Length);
        CopyPiecesTo(all);
        _pieces.Clear();
        _inPieces = 0;
        return all;
    }

    /// <summary>How many bytes this object holds now, in its pieces and its array.</summary>
    internal long Held => _inPieces + (_whole?.Length ?? 0);

    /// <summary>
    /// Lets go of the pieces and the array, so that they can be collected while this object is still reachable.
    /// What <see cref="Finish"/> gave stays as it is. Nothing may be written or finished after this.
    /// </summary>
    internal void Release()
    {
        _pieces.Clear();
        _inPieces = 0;
        _whole = null;
    }

    private void CopyPiecesTo(byte[] to)
    {
        long at = 0;
        for (int i = 0; i < _pieces.Count; i++)
        {
            int length = i == _pieces.Count - 1 ? _usedOfLast : _pieces[i].Length;
            _pieces[i].AsSpan(0, length).CopyTo(to.AsSpan((int)at));
            at += length;
        }
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override void Flush() { }
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _length;
    public override long Position { get => _length; set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

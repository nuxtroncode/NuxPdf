namespace NuxPdf.Imaging.Shrinking;

/// <summary>
/// Makes a plane of samples smaller, row by row: a new sample is the average of the area it takes the place of, parts of samples
/// included. In whole numbers, so that it is the same everywhere.
/// </summary>
internal sealed class SampleScaler
{
    // The weights of a new sample come to 2^12 across and 2^11 down: 255 times both stays below 2^32.
    private const int Across = 12, Down = 11;
    private readonly int[] _first, _start;
    private readonly ushort[] _weights;
    private readonly uint[] _sums;
    private readonly uint[] _row;
    private readonly int _width, _height, _fromHeight;
    private readonly long _num, _den;
    private int _y, _out;
    private readonly Action<uint[]> _done;

    /// <param name="width">The samples of a row that come in.</param>
    /// <param name="height">The rows that come in.</param>
    /// <param name="toWidth">The samples of a row that go out.</param>
    /// <param name="toHeight">The rows that go out.</param>
    /// <param name="whole">The width and height of the whole picture before and after. A component of colour has fewer samples, which may cover a little more than the picture: it is scaled by the same number.</param>
    /// <param name="done">Gets each new row, its samples times 2^23.</param>
    public SampleScaler(int width, int height, int toWidth, int toHeight, (int Width, int Height, int ToWidth, int ToHeight) whole, Action<uint[]> done)
    {
        (_width, _height, _fromHeight, _done) = (toWidth, toHeight, height, done);
        (_num, _den) = (whole.Height, whole.ToHeight);
        _sums = new uint[toWidth];
        _row = new uint[toWidth];
        _first = new int[toWidth];
        _start = new int[toWidth + 1];
        var weights = new List<ushort>();
        for (int x = 0; x < toWidth; x++)
        {
            _start[x] = weights.Count;
            Span(x, whole.Width, whole.ToWidth, width, out _first[x], out int last);
            AddWeights(weights, x, _first[x], last, whole.Width, whole.ToWidth, 1 << Across);
        }
        _start[toWidth] = weights.Count;
        _weights = [.. weights];
    }

    // The samples that lie under a new one: from x * num / den to (x + 1) * num / den.
    private static void Span(int x, long num, long den, int count, out int first, out int last)
    {
        first = (int)Math.Min(x * num / den, count - 1);
        last = (int)Math.Min(((x + 1) * num - 1) / den, count - 1);
    }

    private static void AddWeights(List<ushort> to, int x, int first, int last, long num, long den, int whole)
    {
        // Rounded so that what was given so far is always right: the sum is exact.
        long from = Math.Max(x * num, first * den), end = Math.Min((x + 1) * num, (last + 1) * den), all = Math.Max(end - from, 1), before = 0;
        for (int i = first; i <= last; i++)
        {
            long upTo = i == last ? whole : (Math.Min((i + 1) * den, end) - from) * whole / all;
            to.Add((ushort)(upTo - before));
            before = upTo;
        }
    }

    private readonly List<ushort> _down = [];
    private int _downFirst = -1, _downLast;

    /// <summary>Takes the next row.</summary>
    public void Add(ReadOnlySpan<byte> row)
    {
        for (int x = 0; x < _first.Length; x++)
        {
            uint sum = 0;
            int at = _first[x], to = _start[x + 1];
            for (int w = _start[x]; w < to; w++) sum += (uint)row[at++] * _weights[w];
            _row[x] = sum;
        }
        // A row can lie under two new ones, and at the end of a component under none.
        while (_out < _height)
        {
            if (_downFirst < 0)
            {
                Span(_out, _num, _den, _fromHeight, out _downFirst, out _downLast);
                _down.Clear();
                AddWeights(_down, _out, _downFirst, _downLast, _num, _den, 1 << Down);
                Array.Clear(_sums);
            }
            if (_y < _downFirst) break;
            uint weight = _down[_y - _downFirst];
            var sums = _sums;
            var from = _row;
            for (int x = 0; x < sums.Length; x++) sums[x] += from[x] * weight;
            if (_y < _downLast) break;
            _done(sums);
            _out++;
            _downFirst = -1;
        }
        _y++;
    }

    /// <summary>A sample of a finished row.</summary>
    public static byte Sample(uint sum) => (byte)Math.Min((sum + (1u << (Across + Down - 1))) >> (Across + Down), 255u);
}

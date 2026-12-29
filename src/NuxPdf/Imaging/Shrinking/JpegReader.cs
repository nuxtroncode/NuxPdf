using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace NuxPdf.Imaging.Shrinking;

/// <summary>A JPEG file that is not read to its end. Its message says why, as a part of a sentence. It never leaves the library.</summary>
/// <param name="message">What is wrong, such as "it is cut short".</param>
/// <param name="isDamaged">False for a file that is in order as far as is known, and would take too much memory or time.</param>
internal sealed class JpegNotReadException(string message, bool isDamaged = true) : Exception(message)
{
    public bool IsDamaged => isDamaged;
}

/// <summary>
/// Reads the samples of a JPEG file: baseline, extended and progressive with Huffman coding and 8 bits, written from ITU T.81.
/// The components are given as they are stored, without a change of their colours and each in its own resolution.
/// </summary>
/// <remarks>
/// A picture in one scan, as phones and cameras write it, is read in strips and never held as a whole. Of one in several scans all
/// coefficients are held, two bytes for each sample. Anything that is not as the standard has it ends the reading: a picture that is
/// guessed at must not take the place of the file.
/// </remarks>
internal sealed class JpegReader
{
    internal sealed class Component
    {
        public int Id, H, V, Table;
        /// <summary>The samples that count, and the blocks with those that fill up the last unit.</summary>
        public int Width, Height, BlocksWide, BlocksHigh;
        /// <summary>All coefficients, block by block, in the pieces of <see cref="JpegMemory"/>. Empty where the picture is read in strips.</summary>
        public short[][] Coefficients = [];
        public Span<short> Block(int index) => Coefficients[index >> JpegMemory.BlockBits].AsSpan(64 * (index & ((1 << JpegMemory.BlockBits) - 1)), 64);
        /// <summary>What the coefficients are multiplied by: the table that holds when the first scan of the component starts, as a file may give another one later.</summary>
        public int[]? Quantisation;
        /// <summary>One strip of samples: <see cref="V"/> rows of blocks.</summary>
        public byte[] Strip = [];
        public int Before;   // the DC coefficient of the block before
        public Huffman? Dc, Ac;
        public int Stride => BlocksWide * 8;
    }

    internal sealed class Huffman
    {
        // For the next 9 bits: the length of the code and its value, or 0 for a longer code.
        public readonly ushort[] Quick = new ushort[512];
        public readonly int[] Beyond = new int[18], Shift = new int[17];
        public readonly byte[] Values;

        public Huffman(ReadOnlySpan<byte> counts, byte[] values)
        {
            Values = values;
            int code = 0, at = 0;
            for (int length = 1; length <= 16; length++)
            {
                Shift[length] = at - code;
                for (int i = 0; i < counts[length - 1]; i++, code++, at++)
                {
                    if (code >= 1 << length) throw new JpegNotReadException("a table of its codes is wrong");
                    if (length > 9) continue;
                    int first = code << (9 - length);
                    Quick.AsSpan(first, 1 << (9 - length)).Fill((ushort)(length << 8 | values[at]));
                }
                // The first code that is too large for this length, moved up to 16 bits.
                Beyond[length] = code << (16 - length);
                code <<= 1;
            }
            Beyond[17] = int.MaxValue;
        }
    }

    private readonly ReadOnlyMemory<byte> _file;
    private readonly int[][] _quantisation = new int[4][];
    private readonly Huffman?[] _dc = new Huffman?[4], _ac = new Huffman?[4];
    private int _at, _restart, _mostH = 1, _mostV = 1, _unitsWide, _unitsHigh;
    private bool _progressive;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public Component[] Components { get; private set; } = [];
    /// <summary>Whether the three components are red, green and blue: a segment of Adobe's says so, or, where there is none, their names do, which is how some programs mark it.</summary>
    public bool IsRgb => Components.Length == 3 && (_transform is { } said ? said == 0 : Components is [{ Id: 'R' }, { Id: 'G' }, { Id: 'B' }]);
    private int? _transform;
    /// <summary>The segments that say how the colours are coded and the colour profile, as they are in the file.</summary>
    public List<ReadOnlyMemory<byte>> ColorSegments { get; } = [];
    /// <summary>The bytes that the coefficients of a picture in several scans take.</summary>
    public long HoldsForScans => Components.Sum(c => 128L * c.BlocksWide * c.BlocksHigh);

    /// <summary>Reads up to the first scan.</summary>
    public JpegReader(ReadOnlyMemory<byte> file)
    {
        _file = file;
        _at = 2;
        ReadToScan(first: true);
    }

    /// <summary>A scan costs at the most as much as looking at every block once, and a file can have any number of them. Programs write ten or so.</summary>
    internal const int MostScans = 50;

    /// <summary>Reads the picture. Each strip of samples of each component is handed over, from the top down.</summary>
    /// <param name="strip">Gets the component and the number of rows in its <see cref="Component.Strip"/> that count.</param>
    /// <param name="mayHold">The most bytes that the coefficients may take.</param>
    /// <param name="memory">Where the memory for the coefficients comes from, and goes back to.</param>
    public void Read(Action<Component, int> strip, long mayHold, JpegMemory memory)
    {
        var d = _file.Span;
        // How many components the first scan has; its header is checked when it is read.
        int count = _at + 4 < d.Length ? d[_at + 4] : 0;
        foreach (var c in Components) c.Strip = new byte[c.Stride * c.V * 8];
        if (!_progressive && count == Components.Length)
        {
            ReadScanHeader();
            ReadStrips(strip);
            if (NextMarker() is not (0xD9 or -1)) throw new JpegNotReadException("something else than its end follows the picture");
            return;
        }
        if (HoldsForScans > mayHold) throw new JpegNotReadException(PdfWarningLog.Say($"it is stored in several scans, and reading it would take {HoldsForScans / 1_000_000} MB of memory"), isDamaged: false);
        try
        {
            foreach (var c in Components) c.Coefficients = memory.Take(c.BlocksWide * c.BlocksHigh);
            ReadScans(strip);
        }
        finally
        {
            foreach (var c in Components) { memory.Return(c.Coefficients); c.Coefficients = []; }
        }
    }

    private void ReadScans(Action<Component, int> strip)
    {
        int scans = 0;
        do
        {
            if (++scans > MostScans) throw new JpegNotReadException(PdfWarningLog.Say($"it is stored in more than {MostScans} scans"), isDamaged: false);
            ReadCoefficients();
        } while (ReadToScan(first: false));
        // Cut off between two scans, it would be read to its end and have lost its finer parts.
        if (NextMarker() < 0) throw new JpegNotReadException("it is cut short");
        // All rows of the picture, from what was gathered.
        var block = new int[64];
        for (int unit = 0; unit < _unitsHigh; unit++)
            foreach (var c in Components)
            {
                var q = c.Quantisation ?? throw new JpegNotReadException("a table for its values is missing");
                for (int v = 0; v < c.V; v++)
                    for (int x = 0; x < c.BlocksWide; x++)
                    {
                        var from = c.Block((unit * c.V + v) * c.BlocksWide + x);
                        for (int i = 0; i < 64; i++) block[i] = Bounded(from[i] * q[i]);
                        JpegBlock.Inverse(block, c.Strip.AsSpan((v * c.Stride + x) * 8), c.Stride);
                    }
                HandOver(strip, c, unit);
            }
    }

    // What an 8-bit picture can come to, with room to spare: larger numbers, of a damaged file, would run over.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Bounded(int v) => Math.Clamp(v, -16384, 16383);

    private static void HandOver(Action<Component, int> strip, Component c, int unit)
    {
        int rows = Math.Min(c.V * 8, c.Height - unit * c.V * 8);
        if (rows > 0) strip(c, rows);
    }

    // ---- segments ---------------------------------------------------------------------------

    /// <summary>The next marker, and -1 at the end of the file. The place is set to it.</summary>
    private int NextMarker()
    {
        var d = _file.Span;
        for (; _at + 1 < d.Length; _at++)
            if (d[_at] == 0xFF && d[_at + 1] is not (0 or 0xFF or (>= 0xD0 and <= 0xD7))) return d[_at + 1];
        return -1;
    }

    private bool ReadToScan(bool first)
    {
        var d = _file.Span;
        while (true)
        {
            int marker = NextMarker();
            if (marker is -1 or 0xD9) return first ? throw new JpegNotReadException("it has no picture data") : false;
            if (marker is 0xD8 or 0x01) { _at += 2; continue; }
            if (_at + 4 > d.Length || BinaryPrimitives.ReadUInt16BigEndian(d[(_at + 2)..]) is var length && (length < 2 || _at + 2 + length > d.Length))
                throw new JpegNotReadException("it is cut short");
            if (marker == 0xDA)
            {
                if (Components.Length == 0) throw new JpegNotReadException("its size is missing");
                return true;
            }
            var content = d.Slice(_at + 4, length - 2);
            switch (marker)
            {
                case 0xDB: ReadQuantisation(content); break;
                case 0xC4: ReadHuffman(content); break;
                case 0xDD: _restart = content.Length >= 2 ? BinaryPrimitives.ReadUInt16BigEndian(content) : 0; break;
                case 0xC0 or 0xC1 or 0xC2:
                    if (Components.Length > 0) throw new JpegNotReadException("it has two pictures in one");
                    ReadFrame(content, marker == 0xC2);
                    break;
                case 0xE0 or 0xE2 or 0xEE when first:
                    ColorSegments.Add(_file.Slice(_at, 2 + length));
                    if (marker == 0xEE && content.StartsWith("Adobe"u8) && content.Length >= 12) _transform = content[11];
                    break;
            }
            _at += 2 + length;
        }
    }

    private void ReadQuantisation(ReadOnlySpan<byte> d)
    {
        while (d.Length > 0)
        {
            int size = d[0] >> 4 == 0 ? 64 : 128, table = d[0] & 15;
            if (table > 3 || d[0] >> 4 > 1 || d.Length < 1 + size) throw new JpegNotReadException("a table for its values is wrong");
            var values = _quantisation[table] = new int[64];
            for (int i = 0; i < 64; i++) values[JpegBlock.ZigZag[i]] = size == 64 ? d[1 + i] : BinaryPrimitives.ReadUInt16BigEndian(d[(1 + 2 * i)..]);
            d = d[(1 + size)..];
        }
    }

    private void ReadHuffman(ReadOnlySpan<byte> d)
    {
        while (d.Length > 0)
        {
            int total = 0;
            for (int i = 1; i <= 16 && i < d.Length; i++) total += d[i];
            if (d.Length < 17 + total || (d[0] & 15) > 3 || d[0] >> 4 > 1 || total > 256) throw new JpegNotReadException("a table of its codes is wrong");
            (d[0] >> 4 == 0 ? _dc : _ac)[d[0] & 15] = new Huffman(d.Slice(1, 16), d.Slice(17, total).ToArray());
            d = d[(17 + total)..];
        }
    }

    private void ReadFrame(ReadOnlySpan<byte> d, bool progressive)
    {
        if (d.Length < 6 || d.Length < 6 + 3 * d[5] || d[0] != 8) throw new JpegNotReadException("the part that gives its size is wrong");
        _progressive = progressive;
        Height = BinaryPrimitives.ReadUInt16BigEndian(d[1..]);
        Width = BinaryPrimitives.ReadUInt16BigEndian(d[3..]);
        if (Width == 0 || Height == 0 || d[5] is 0 or > 4) throw new JpegNotReadException("the part that gives its size is wrong");
        var all = new Component[d[5]];
        for (int i = 0; i < all.Length; i++)
        {
            var c = all[i] = new Component { Id = d[6 + 3 * i], H = d[7 + 3 * i] >> 4, V = d[7 + 3 * i] & 15, Table = d[8 + 3 * i] };
            if (c.H is 0 or > 4 || c.V is 0 or > 4 || c.Table > 3) throw new JpegNotReadException("the part that gives its size is wrong");
            // Alone, a component is stored block by block, whatever it says (T.81, A.2.2).
            if (all.Length == 1) (c.H, c.V) = (1, 1);
            _mostH = Math.Max(_mostH, c.H);
            _mostV = Math.Max(_mostV, c.V);
        }
        _unitsWide = (Width + 8 * _mostH - 1) / (8 * _mostH);
        _unitsHigh = (Height + 8 * _mostV - 1) / (8 * _mostV);
        foreach (var c in all)
        {
            (c.Width, c.Height) = ((Width * c.H + _mostH - 1) / _mostH, (Height * c.V + _mostV - 1) / _mostV);
            (c.BlocksWide, c.BlocksHigh) = (_unitsWide * c.H, _unitsHigh * c.V);
        }
        Components = all;
    }

    // ---- scans ------------------------------------------------------------------------------

    private Component[] _inScan = [];

    private (int From, int To, int High, int Low) ReadScanHeader()
    {
        var d = _file.Span;
        int length = BinaryPrimitives.ReadUInt16BigEndian(d[(_at + 2)..]);
        var s = d.Slice(_at + 4, length - 2);
        if (s.Length < 1 || s[0] is 0 or > 4 || s.Length < 4 + 2 * s[0]) throw new JpegNotReadException("the start of its data is wrong");
        int count = s[0];
        _inScan = new Component[count];
        for (int i = 0; i < count; i++)
        {
            int id = s[1 + 2 * i], tables = s[2 + 2 * i];
            var c = Array.Find(Components, c => c.Id == id);
            if (c is null || Array.IndexOf(_inScan, c) >= 0 || tables >> 4 > 3 || (tables & 15) > 3) throw new JpegNotReadException("the start of its data is wrong");
            (c.Dc, c.Ac) = (_dc[tables >> 4], _ac[tables & 15]);
            _inScan[i] = c;
        }
        s = s[(1 + 2 * count)..];
        _at += 2 + length;
        _bits = 0;
        _have = 0;
        _past = 0;
        _ended = false;
        return (s[0], s[1], s[2] >> 4, s[2] & 15);
    }

    private void ReadStrips(Action<Component, int> strip)
    {
        foreach (var c in _inScan)
            if (c.Dc is null || c.Ac is null || _quantisation[c.Table] is null) throw new JpegNotReadException("a table is missing");
        var block = new int[64];
        int left = _restart, next = 0;
        for (int row = 0; row < _unitsHigh; row++)
        {
            for (int unit = 0; unit < _unitsWide; unit++)
            {
                if (_restart > 0 && left-- == 0) { Restart(ref next); left = _restart - 1; }
                foreach (var c in _inScan)
                {
                    var q = _quantisation[c.Table];
                    for (int v = 0; v < c.V; v++)
                        for (int h = 0; h < c.H; h++)
                        {
                            int last = ReadBlock(c, block, q);
                            var to = c.Strip.AsSpan((v * c.Stride + unit * c.H + h) * 8);
                            if (last > 0)
                            {
                                JpegBlock.Inverse(block, to, c.Stride);
                                Array.Clear(block);
                                continue;
                            }
                            // Of one shade, as much of a sky or a wall is.
                            byte shade = (byte)Math.Clamp((block[0] + 4 + 1024) >> 3, 0, 255);
                            block[0] = 0;
                            for (int y = 0; y < 8; y++) to.Slice(y * c.Stride, 8).Fill(shade);
                        }
                }
            }
            foreach (var c in _inScan) HandOver(strip, c, row);
        }
    }

    /// <summary>Reads a block of a sequential picture. Returns the last place that has a coefficient.</summary>
    private int ReadBlock(Component c, int[] block, int[]? q)
    {
        int size = Code(c.Dc!);
        if (size > 11) throw new JpegNotReadException("its data is damaged");
        if (size > 0) c.Before += Extended(size);
        if ((uint)(c.Before + 32768) > 65535) throw new JpegNotReadException("its data is damaged");
        block[0] = q is null ? c.Before : Bounded(c.Before * q[0]);
        int last = 0;
        for (int k = 1; k < 64;)
        {
            int code = Code(c.Ac!), run = code >> 4;
            size = code & 15;
            if (size == 0)
            {
                if (run < 15) break;
                k += 16;
                continue;
            }
            k += run;
            if (k > 63 || size > 10) throw new JpegNotReadException("its data is damaged");
            int at = JpegBlock.ZigZag[k++], value = Extended(size);
            block[at] = q is null ? value : Bounded(value * q[at]);
            last = at;
        }
        return last;
    }

    private void ReadCoefficients()
    {
        var (from, to, high, low) = ReadScanHeader();
        if (!_progressive) (from, to, high, low) = (0, 63, 0, 0);
        if (from > to || to > 63 || low > 13 || _progressive && (from == 0 != (to == 0) || from > 0 && _inScan.Length > 1))
            throw new JpegNotReadException("the start of its data is wrong");
        foreach (var c in _inScan)
        {
            c.Before = 0;
            c.Quantisation ??= _quantisation[c.Table];
            if (from == 0 && high == 0 && c.Dc is null || to > 0 && c.Ac is null) throw new JpegNotReadException("a table is missing");
        }
        _endOfBand = 0;
        int next = 0, left = _restart;
        if (_inScan is [var only])
        {
            // Alone, a component has only the blocks that its own samples need (T.81, A.2.2).
            int wide = (only.Width + 7) / 8, tall = (only.Height + 7) / 8;
            for (int y = 0; y < tall; y++)
                for (int x = 0; x < wide; x++)
                {
                    if (_restart > 0 && left-- == 0) { Restart(ref next); left = _restart - 1; }
                    One(only, y * only.BlocksWide + x);
                }
        }
        else
            for (int row = 0; row < _unitsHigh; row++)
                for (int unit = 0; unit < _unitsWide; unit++)
                {
                    if (_restart > 0 && left-- == 0) { Restart(ref next); left = _restart - 1; }
                    foreach (var c in _inScan)
                        for (int v = 0; v < c.V; v++)
                            for (int h = 0; h < c.H; h++) One(c, (row * c.V + v) * c.BlocksWide + unit * c.H + h);
                }

        void One(Component c, int index)
        {
            var b = c.Block(index);
            if (!_progressive)
            {
                ReadBlock(c, _whole, null);
                for (int i = 0; i < 64; i++) b[i] = (short)_whole[i];
                Array.Clear(_whole);
            }
            else if (from == 0)
            {
                if (high > 0) { if (Bit()) b[0] |= (short)(1 << low); return; }
                int size = Code(c.Dc!);
                if (size > 11) throw new JpegNotReadException("its data is damaged");
                if (size > 0) c.Before += Extended(size);
                if ((uint)(c.Before + 32768) > 65535) throw new JpegNotReadException("its data is damaged");
                b[0] = (short)(c.Before << low);
            }
            else if (high == 0) FirstOfBand(c, b, from, to, low);
            else MoreOfBand(c, b, from, to, low);
        }
    }

    private readonly int[] _whole = new int[64];
    private int _endOfBand;

    // T.81, G.1.2.2.
    private void FirstOfBand(Component c, Span<short> b, int from, int to, int low)
    {
        if (_endOfBand > 0) { _endOfBand--; return; }
        for (int k = from; k <= to;)
        {
            int code = Code(c.Ac!), run = code >> 4, size = code & 15;
            if (size == 0)
            {
                if (run < 15) { _endOfBand = (1 << run) - 1 + (run > 0 ? Bits(run) : 0); return; }
                k += 16;
                continue;
            }
            k += run;
            if (k > to || size > 10) throw new JpegNotReadException("its data is damaged");
            b[JpegBlock.ZigZag[k++]] = (short)(Extended(size) << low);
        }
    }

    // T.81, G.1.2.3: one more bit for each coefficient that is there, and new ones between them.
    private void MoreOfBand(Component c, Span<short> b, int from, int to, int low)
    {
        short more = (short)(1 << low);
        int k = from;
        if (_endOfBand == 0)
            while (k <= to)
            {
                int code = Code(c.Ac!), run = code >> 4, size = code & 15;
                short value = 0;
                if (size == 0)
                {
                    if (run < 15) { _endOfBand = (1 << run) + (run > 0 ? Bits(run) : 0); break; }
                }
                else if (size == 1) value = Bit() ? more : (short)-more;
                else throw new JpegNotReadException("its data is damaged");
                for (; k <= to; k++)
                {
                    ref short at = ref b[JpegBlock.ZigZag[k]];
                    if (at != 0) Refine(ref at);
                    else if (run-- == 0)
                    {
                        if (value != 0) at = value;
                        k++;
                        break;
                    }
                }
            }
        if (_endOfBand == 0) return;
        for (; k <= to; k++)
        {
            ref short at = ref b[JpegBlock.ZigZag[k]];
            if (at != 0) Refine(ref at);
        }
        _endOfBand--;

        void Refine(ref short at)
        {
            if (Bit() && (at & more) == 0) at += at > 0 ? more : (short)-more;
        }
    }

    // ---- bits -------------------------------------------------------------------------------

    private ulong _bits;   // the next ones, from the top
    private int _have, _past;   // how many, and how many of them were made up behind the end of the data
    private bool _ended;

    private void Fill()
    {
        var d = _file.Span;
        while (_have <= 56)
        {
            int b = 0;
            if (!_ended)
            {
                if (_at >= d.Length) _ended = true;
                else if ((b = d[_at]) != 0xFF) _at++;
                else if (_at + 1 < d.Length && d[_at + 1] == 0) _at += 2;
                else { _ended = true; b = 0; }
            }
            if (_ended) _past += 8;
            _bits |= (ulong)b << (56 - _have);
            _have += 8;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Take(int count)
    {
        _bits <<= count;
        _have -= count;
        // The bits that were made up are the last ones: using one means that the data is too short.
        if (_have < _past) throw new JpegNotReadException("it is cut short");
    }

    private int Code(Huffman table)
    {
        if (_have < 32) Fill();
        int quick = table.Quick[(int)(_bits >> 55)];
        if (quick != 0)
        {
            Take(quick >> 8);
            return quick & 255;
        }
        int next = (int)(_bits >> 48), length = 10;
        while (next >= table.Beyond[length]) length++;
        if (length > 16) throw new JpegNotReadException("its data is damaged");
        int at = (next >> (16 - length)) + table.Shift[length];
        if ((uint)at >= (uint)table.Values.Length) throw new JpegNotReadException("its data is damaged");
        Take(length);
        return table.Values[at];
    }

    private int Bits(int count)
    {
        if (_have < 32) Fill();
        int value = (int)(_bits >> (64 - count));
        Take(count);
        return value;
    }

    private bool Bit() => Bits(1) != 0;

    /// <summary>A number of so many bits with its sign (T.81, F.2.2.1).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Extended(int size)
    {
        int value = Bits(size);
        return value < 1 << (size - 1) ? value - (1 << size) + 1 : value;
    }

    private void Restart(ref int next)
    {
        var d = _file.Span;
        // What is left of a byte is filled up with ones, and then the marker has to stand.
        if (_have - _past >= 8) throw new JpegNotReadException("its data is damaged");
        while (_at + 1 < d.Length && d[_at] == 0xFF && d[_at + 1] == 0xFF) _at++;
        if (_at + 1 >= d.Length || d[_at] != 0xFF || d[_at + 1] != 0xD0 + next) throw new JpegNotReadException("its data is damaged");
        _at += 2;
        next = (next + 1) & 7;
        (_bits, _have, _past, _ended, _endOfBand) = (0, 0, 0, false, 0);
        foreach (var c in _inScan) c.Before = 0;
    }
}

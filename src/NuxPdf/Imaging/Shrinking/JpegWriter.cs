using System.Buffers.Binary;

namespace NuxPdf.Imaging.Shrinking;

/// <summary>Writes a baseline JPEG file (ITU T.81), strip by strip, with the tables that the standard gives as examples (annex K).</summary>
internal sealed class JpegWriter
{
    // T.81, tables K.1 and K.2.
    private static ReadOnlySpan<byte> Luminance =>
    [
        16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55, 14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92, 49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99,
    ];
    private static ReadOnlySpan<byte> Chrominance =>
    [
        17, 18, 24, 47, 99, 99, 99, 99, 18, 21, 26, 66, 99, 99, 99, 99, 24, 26, 56, 99, 99, 99, 99, 99, 47, 66, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99,
    ];

    // T.81, tables K.3 to K.6: how many codes there are of each length, and what they stand for.
    private static ReadOnlySpan<byte> DcCounts0 => [0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0];
    private static ReadOnlySpan<byte> DcCounts1 => [0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0];
    private static ReadOnlySpan<byte> DcValues => [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
    private static ReadOnlySpan<byte> AcCounts0 => [0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7D];
    private static ReadOnlySpan<byte> AcCounts1 => [0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 0x77];
    private static ReadOnlySpan<byte> AcValues0 =>
    [
        0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07, 0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xA1, 0x08,
        0x23, 0x42, 0xB1, 0xC1, 0x15, 0x52, 0xD1, 0xF0, 0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0A, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x25, 0x26, 0x27, 0x28,
        0x29, 0x2A, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4A, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59,
        0x5A, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6A, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89,
        0x8A, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6,
        0xB7, 0xB8, 0xB9, 0xBA, 0xC2, 0xC3, 0xC4, 0xC5, 0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA, 0xE1, 0xE2,
        0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF1, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF8, 0xF9, 0xFA,
    ];
    private static ReadOnlySpan<byte> AcValues1 =>
    [
        0x00, 0x01, 0x02, 0x03, 0x11, 0x04, 0x05, 0x21, 0x31, 0x06, 0x12, 0x41, 0x51, 0x07, 0x61, 0x71, 0x13, 0x22, 0x32, 0x81, 0x08, 0x14, 0x42, 0x91,
        0xA1, 0xB1, 0xC1, 0x09, 0x23, 0x33, 0x52, 0xF0, 0x15, 0x62, 0x72, 0xD1, 0x0A, 0x16, 0x24, 0x34, 0xE1, 0x25, 0xF1, 0x17, 0x18, 0x19, 0x1A, 0x26,
        0x27, 0x28, 0x29, 0x2A, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4A, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58,
        0x59, 0x5A, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6A, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87,
        0x88, 0x89, 0x8A, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xB2, 0xB3, 0xB4,
        0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xC2, 0xC3, 0xC4, 0xC5, 0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA,
        0xE2, 0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF8, 0xF9, 0xFA,
    ];

    internal sealed class Component
    {
        public required int Id, H, V, Width, Height, Table;
        public byte[] Strip = [];
        public int Stride, Before;
    }

    private readonly Stream _to;
    private readonly int[][] _divisors = new int[2][];
    private readonly uint[][] _dc = new uint[2][], _ac = new uint[2][];
    private readonly int _unitsWide;
    private readonly int[] _block = new int[64];
    private ulong _bits;
    private int _have;
    private byte[] _out = new byte[1 << 16];
    private int _used;

    public Component[] Components { get; }

    /// <param name="to">Takes the file.</param>
    /// <param name="width">The width of the picture.</param>
    /// <param name="height">The height.</param>
    /// <param name="components">What it is made of. Their sizes follow from that of the picture.</param>
    /// <param name="quality">1 to 100, as most programs count it: 50 stands for the tables of the standard, and 100 for no loss but that of rounding.</param>
    /// <param name="colorSegments">Segments that say how the colours are coded.</param>
    public JpegWriter(Stream to, int width, int height, Component[] components, int quality, IEnumerable<ReadOnlyMemory<byte>> colorSegments)
    {
        _to = to;
        Components = components;
        int mostH = components.Max(c => c.H), mostV = components.Max(c => c.V), tables = components.Max(c => c.Table) + 1;
        _unitsWide = (width + 8 * mostH - 1) / (8 * mostH);
        foreach (var c in components)
        {
            c.Stride = _unitsWide * c.H * 8;
            c.Strip = new byte[c.Stride * c.V * 8];
        }

        _to.Write([0xFF, 0xD8]);
        foreach (var segment in colorSegments) _to.Write(segment.Span);
        Span<byte> table = stackalloc byte[65];
        int percent = quality < 50 ? 5000 / quality : 200 - 2 * quality;
        for (int t = 0; t < tables; t++)
        {
            var from = t == 0 ? Luminance : Chrominance;
            _divisors[t] = new int[64];
            table[0] = (byte)t;
            for (int i = 0; i < 64; i++)
            {
                int at = JpegBlock.ZigZag[i], value = Math.Clamp((from[at] * percent + 50) / 100, 1, 255);
                table[1 + i] = (byte)value;
                _divisors[t][i] = value * 8;   // the coefficients come eight times as large
            }
            Segment(0xDB, table);
        }
        Span<byte> frame = stackalloc byte[6 + 3 * components.Length];
        frame[0] = 8;
        BinaryPrimitives.WriteUInt16BigEndian(frame[1..], (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(frame[3..], (ushort)width);
        frame[5] = (byte)components.Length;
        for (int i = 0; i < components.Length; i++)
            (frame[6 + 3 * i], frame[7 + 3 * i], frame[8 + 3 * i]) = ((byte)components[i].Id, (byte)(components[i].H << 4 | components[i].V), (byte)components[i].Table);
        Segment(0xC0, frame);
        for (int t = 0; t < tables; t++)
        {
            _dc[t] = Codes(t, t == 0 ? DcCounts0 : DcCounts1, DcValues);
            _ac[t] = Codes(0x10 | t, t == 0 ? AcCounts0 : AcCounts1, t == 0 ? AcValues0 : AcValues1);
        }
        Span<byte> scan = stackalloc byte[4 + 2 * components.Length];
        scan[0] = (byte)components.Length;
        for (int i = 0; i < components.Length; i++) (scan[1 + 2 * i], scan[2 + 2 * i]) = ((byte)components[i].Id, (byte)(components[i].Table * 0x11));
        (scan[^3], scan[^2], scan[^1]) = (0, 63, 0);
        Segment(0xDA, scan);
    }

    private void Segment(byte marker, ReadOnlySpan<byte> content)
    {
        _to.Write([0xFF, marker, (byte)((content.Length + 2) >> 8), (byte)(content.Length + 2)]);
        _to.Write(content);
    }

    /// <summary>Writes a table of codes and gives the code of each value: its length in the lowest 5 bits, the code above.</summary>
    private uint[] Codes(int table, ReadOnlySpan<byte> counts, ReadOnlySpan<byte> values)
    {
        Segment(0xC4, [(byte)table, .. counts, .. values]);
        var codes = new uint[256];
        uint code = 0;
        for (int length = 1, at = 0; length <= 16; length++, code <<= 1)
            for (int i = 0; i < counts[length - 1]; i++) codes[values[at++]] = code++ << 5 | (uint)length;
        return codes;
    }

    /// <summary>Writes the units that the strips of all components hold. The samples at the right and beneath that belong to no picture are filled up first.</summary>
    /// <param name="rows">How many rows of each component's strip there are.</param>
    public void WriteStrip(ReadOnlySpan<int> rows)
    {
        for (int i = 0; i < Components.Length; i++)
        {
            var c = Components[i];
            for (int y = 0; y < rows[i]; y++) c.Strip.AsSpan(y * c.Stride + c.Width, c.Stride - c.Width).Fill(c.Strip[y * c.Stride + c.Width - 1]);
            for (int y = rows[i]; y < c.V * 8; y++) c.Strip.AsSpan((rows[i] - 1) * c.Stride, c.Stride).CopyTo(c.Strip.AsSpan(y * c.Stride));
        }
        for (int unit = 0; unit < _unitsWide; unit++)
            foreach (var c in Components)
                for (int v = 0; v < c.V; v++)
                    for (int h = 0; h < c.H; h++) WriteBlock(c, (v * c.Stride + unit * c.H + h) * 8);
    }

    private void WriteBlock(Component c, int at)
    {
        for (int y = 0; y < 8; y++)
        {
            var row = c.Strip.AsSpan(at + y * c.Stride, 8);
            for (int x = 0; x < 8; x++) _block[y * 8 + x] = row[x] - 128;
        }
        JpegBlock.Forward(_block);
        var divisors = _divisors[c.Table];
        if (_out.Length - _used < 1024) Flush();   // a block takes 64 times 27 bits at the most, and each byte may take two

        int value = Divided(_block[0], divisors[0]), difference = value - c.Before;
        c.Before = value;
        int size = SizeOf(difference);
        Put(_dc[c.Table][size]);
        Put(difference, size);
        int run = 0;
        var codes = _ac[c.Table];
        for (int i = 1; i < 64; i++)
        {
            value = Divided(_block[JpegBlock.ZigZag[i]], divisors[i]);
            if (value == 0) { run++; continue; }
            for (; run > 15; run -= 16) Put(codes[0xF0]);
            size = SizeOf(value);
            Put(codes[run << 4 | size]);
            Put(value, size);
            run = 0;
        }
        if (run > 0) Put(codes[0]);

        static int Divided(int value, int by) => value >= 0 ? (value + (by >> 1)) / by : -((-value + (by >> 1)) / by);
        static int SizeOf(int value) => 32 - int.LeadingZeroCount(Math.Abs(value));
    }

    private void Put(uint code) => Bits(code >> 5, (int)(code & 31));

    // T.81, F.1.2.1: a negative number is written less one.
    private void Put(int value, int size) => Bits((uint)(value < 0 ? value - 1 : value) & ((1u << size) - 1), size);

    private void Bits(uint value, int count)
    {
        _bits = _bits << count | value;
        _have += count;
        while (_have >= 8)
        {
            _have -= 8;
            byte b = (byte)(_bits >> _have);
            _out[_used++] = b;
            if (b == 0xFF) _out[_used++] = 0;
        }
    }

    private void Flush()
    {
        _to.Write(_out, 0, _used);
        _used = 0;
    }

    /// <summary>Ends the file.</summary>
    public void End()
    {
        if (_have > 0) Bits((1u << (8 - _have)) - 1, 8 - _have);
        Flush();
        _to.Write([0xFF, 0xD9]);
    }
}

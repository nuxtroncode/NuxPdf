using System.Text;

/// <summary>
/// Writes JPEG files of every kind that <see cref="NuxPdf.PdfDocument.MaxImageResolution"/> reads, for the tests: straight from ITU T.81 and without speed in
/// mind, and with no code of the library, so that a fault there cannot hide behind the same fault here.
/// </summary>
public sealed class TestJpeg
{
    public enum Way { OneScan, RestartMarkers, ScanForEachComponent, Progressive, ProgressiveWithRestartMarkers }

    /// <summary>Gives a sample, 0 to 255, of a component at a place of the whole picture.</summary>
    public delegate double Sample(int component, double x, double y);

    public required int Width, Height;
    public required Sample Of;
    /// <summary>How many samples each component has across and down for each unit (H and V of T.81).</summary>
    public (int H, int V)[] Sampling = [(2, 2), (1, 1), (1, 1)];
    public Way How;
    /// <summary>For a large picture: the first 32 by 32 blocks of each component come again and again, so that it is made quickly.</summary>
    public bool Repeat;
    /// <summary>What every coefficient is divided by.</summary>
    public int Step = 2;
    public byte[]? Ids;
    /// <summary>Segments behind the start of the file.</summary>
    public byte[][] Segments = [Jfif];

    public static byte[] Segment(int marker, params byte[] content) => [0xFF, (byte)marker, (byte)((content.Length + 2) >> 8), (byte)(content.Length + 2), .. content];
    public static readonly byte[] Jfif = Segment(0xE0, [.. "JFIF\0"u8, 1, 2, 0, 0, 1, 0, 1, 0, 0]);
    public static byte[] Adobe(int transform) => Segment(0xEE, [.. "Adobe"u8, 0, 100, 0, 0, 0, 0, (byte)transform]);
    public static byte[] Turned(int orientation) => Segment(0xE1, [.. "Exif\0\0MM\0*"u8, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0]);
    public static byte[] Profile(byte[] icc) => Segment(0xE2, [.. "ICC_PROFILE\0"u8, 1, 1, .. icc]);

    private static readonly int[] Order = MakeOrder();

    // The way through a block from corner to corner (T.81, figure A.6).
    private static int[] MakeOrder()
    {
        var order = new List<int>();
        for (int sum = 0; sum < 15; sum++)
            for (int i = 0; i <= sum; i++)
            {
                int down = sum % 2 == 1 ? i : sum - i, across = sum - down;
                if (down < 8 && across < 8) order.Add(down * 8 + across);
            }
        return [.. order];
    }

    private static readonly double[,] Cosines = MakeCosines();
    private static double[,] MakeCosines()
    {
        var c = new double[8, 8];
        for (int f = 0; f < 8; f++)
            for (int x = 0; x < 8; x++) c[f, x] = Math.Cos((2 * x + 1) * f * Math.PI / 16) * (f == 0 ? Math.Sqrt(0.125) : 0.5);
        return c;
    }

    private sealed class Plane
    {
        public int Index, H, V, Wide, High, BlocksWide;   // the samples that count, and the blocks across with those that fill up
        public int[][] Blocks = [];
        public int Before;
    }

    /// <summary>The samples a component has, before anything is lost.</summary>
    public double Exact(int component, int x, int y)
    {
        int mostH = Sampling.Max(s => s.H), mostV = Sampling.Max(s => s.V);
        var (h, v) = Sampling[component];
        return Of(component, (x + 0.5) * mostH / h - 0.5, (y + 0.5) * mostV / v - 0.5);
    }

    public byte[] ToFile()
    {
        int count = Sampling.Length, mostH = Sampling.Max(s => s.H), mostV = Sampling.Max(s => s.V);
        int unitsWide = (Width + 8 * mostH - 1) / (8 * mostH), unitsHigh = (Height + 8 * mostV - 1) / (8 * mostV);
        var planes = Sampling.Select((s, i) => new Plane
        {
            Index = i, H = s.H, V = s.V, Wide = (Width * s.H + mostH - 1) / mostH, High = (Height * s.V + mostV - 1) / mostV, BlocksWide = unitsWide * s.H,
            Blocks = new int[unitsWide * s.H * unitsHigh * s.V][],
        }).ToArray();
        foreach (var plane in planes)
        {
            Parallel.For(0, plane.Blocks.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, b =>
            {
                if (!Repeat || (b % plane.BlocksWide < 32 && b / plane.BlocksWide < 32)) plane.Blocks[b] = Block(plane, b % plane.BlocksWide, b / plane.BlocksWide);
            });
            if (Repeat) for (int b = 0; b < plane.Blocks.Length; b++) plane.Blocks[b] = plane.Blocks[b / plane.BlocksWide % 32 * plane.BlocksWide + b % plane.BlocksWide % 32];
        }

        bool progressive = How is Way.Progressive or Way.ProgressiveWithRestartMarkers;
        _restart = How is Way.RestartMarkers or Way.ProgressiveWithRestartMarkers ? 3 : 0;
        var ids = Ids ?? [.. Enumerable.Range(1, count).Select(i => (byte)i)];
        _file = new MemoryStream();
        _file.Write([0xFF, 0xD8]);
        foreach (byte[] segment in Segments) _file.Write(segment);
        _file.Write(Segment(0xDB, [0, .. Enumerable.Repeat((byte)Step, 64)]));
        _file.Write(Segment(progressive ? 0xC2 : 0xC0, [8, (byte)(Height >> 8), (byte)Height, (byte)(Width >> 8), (byte)Width, (byte)count,
            .. planes.SelectMany(p => new byte[] { ids[p.Index], (byte)(p.H << 4 | p.V), 0 })]));
        // Every length of a level has a code of 4 bits, and every run and length one of 8.
        _file.Write(Segment(0xC4, [0, 0, 0, 0, 12, .. new byte[12], .. Enumerable.Range(0, 12).Select(n => (byte)n)]));
        _file.Write(Segment(0xC4, [0x10, 0, 0, 0, 0, 0, 0, 0, 176, .. new byte[8], .. Enumerable.Range(0, 176).Select(n => (byte)(n / 11 << 4 | n % 11))]));
        if (_restart > 0) _file.Write(Segment(0xDD, 0, (byte)_restart));

        if (progressive)
        {
            Scan(planes, 0, 0, 0, 1);
            foreach (var p in planes) { Scan([p], 1, 5, 0, 2); Scan([p], 6, 63, 0, 2); }
            foreach (var p in planes) Scan([p], 1, 63, 2, 1);
            Scan(planes, 0, 0, 1, 0);
            foreach (var p in planes) Scan([p], 1, 63, 1, 0);
        }
        else if (How == Way.ScanForEachComponent) foreach (var p in planes) Scan([p], 0, 63, 0, 0);
        else Scan(planes, 0, 63, 0, 0);
        _file.Write([0xFF, 0xD9]);
        return _file.ToArray();

        void Scan(Plane[] of, int from, int to, int high, int low)
        {
            _file.Write(Segment(0xDA, [(byte)of.Length, .. of.SelectMany(p => new byte[] { ids[p.Index], 0 }), (byte)from, (byte)to, (byte)(high << 4 | low)]));
            foreach (var p in of) p.Before = 0;
            int done = 0, marker = 0;
            void Unit()
            {
                if (_restart == 0 || done++ == 0 || (done - 1) % _restart != 0) return;
                EndOfBands();
                Fill();
                _file.Write([0xFF, (byte)(0xD0 + marker++ % 8)]);
                foreach (var p in of) p.Before = 0;
            }
            void One(Plane p, int block)
            {
                int[] c = p.Blocks[block];
                if (!progressive) Sequential(p, c);
                else if (from == 0) Level(p, c, high, low);
                else if (high == 0) First(c, from, to, low);
                else More(c, from, to, low);
            }
            if (of is [var only])
            {
                for (int y = 0; y < (only.High + 7) / 8; y++)
                    for (int x = 0; x < (only.Wide + 7) / 8; x++) { Unit(); One(only, y * only.BlocksWide + x); }
            }
            else
                for (int row = 0; row < unitsHigh; row++)
                    for (int unit = 0; unit < unitsWide; unit++)
                    {
                        Unit();
                        foreach (var p in of)
                            for (int v = 0; v < p.V; v++)
                                for (int h = 0; h < p.H; h++) One(p, (row * p.V + v) * p.BlocksWide + unit * p.H + h);
                    }
            EndOfBands();
            Fill();
        }
    }

    private int[] Block(Plane plane, int across, int down)
    {
        var samples = new double[8, 8];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++) samples[y, x] = Math.Clamp(Math.Round(Exact(plane.Index, Math.Min(across * 8 + x, plane.Wide - 1), Math.Min(down * 8 + y, plane.High - 1))), 0, 255) - 128;
        var half = new double[8, 8];
        for (int y = 0; y < 8; y++)
            for (int f = 0; f < 8; f++)
                for (int x = 0; x < 8; x++) half[y, f] += samples[y, x] * Cosines[f, x];
        var block = new int[64];
        for (int i = 0; i < 64; i++)
        {
            double sum = 0;
            for (int y = 0; y < 8; y++) sum += half[y, Order[i] % 8] * Cosines[Order[i] / 8, y];
            block[i] = (int)Math.Round(sum / Step);
        }
        return block;
    }

    // ---- coding (T.81, annexes F and G) ----------------------------------------------------

    private MemoryStream _file = new();
    private int _restart, _bits, _have, _bands;
    private readonly List<bool> _behind = [];   // the bits that refine coefficients of blocks in the run of ended bands

    private void Bits(int value, int count)
    {
        for (int i = count - 1; i >= 0; i--)
        {
            _bits = _bits << 1 | value >> i & 1;
            if (++_have < 8) continue;
            _file.WriteByte((byte)_bits);
            if ((byte)_bits == 0xFF) _file.WriteByte(0);
            (_bits, _have) = (0, 0);
        }
    }

    private void Fill() { while (_have > 0) Bits(1, 1); }
    private void Code(int run, int size) => Bits(run * 11 + size, 8);
    private static int SizeOf(int value) { int size = 0; for (value = Math.Abs(value); value > 0; value >>= 1) size++; return size; }
    private void Number(int value, int size) => Bits(value < 0 ? value + (1 << size) - 1 : value, size);

    private void Difference(Plane p, int level)
    {
        int step = level - p.Before, size = SizeOf(step);
        p.Before = level;
        Bits(size, 4);
        Number(step, size);
    }

    private void Sequential(Plane p, int[] c)
    {
        Difference(p, c[0]);
        int run = 0;
        for (int k = 1; k < 64; k++)
        {
            if (c[k] == 0) { run++; continue; }
            for (; run > 15; run -= 16) Code(15, 0);
            Code(run, SizeOf(c[k]));
            Number(c[k], SizeOf(c[k]));
            run = 0;
        }
        if (run > 0) Code(0, 0);
    }

    private void Level(Plane p, int[] c, int high, int low)
    {
        if (high == 0) Difference(p, c[0] >> low);
        else Bits(c[0] >> low & 1, 1);
    }

    private void EndOfBands()
    {
        if (_bands > 0)
        {
            int size = SizeOf(_bands) - 1;
            Code(size, 0);
            Bits(_bands - (1 << size), size);
            _bands = 0;
        }
        foreach (bool bit in _behind) Bits(bit ? 1 : 0, 1);
        _behind.Clear();
    }

    private void First(int[] c, int from, int to, int low)
    {
        int run = 0;
        for (int k = from; k <= to; k++)
        {
            int value = c[k] / (1 << low);   // towards 0
            if (value == 0) { run++; continue; }
            EndOfBands();
            for (; run > 15; run -= 16) Code(15, 0);
            Code(run, SizeOf(value));
            Number(value, SizeOf(value));
            run = 0;
        }
        if (run > 0 && ++_bands == 0x7FFF) EndOfBands();
    }

    private void More(int[] c, int from, int to, int low)
    {
        int last = -1;   // the last coefficient that is new in this scan
        for (int k = from; k <= to; k++) if (Math.Abs(c[k]) >> low == 1) last = k;
        int run = 0;
        var refined = new List<bool>();
        for (int k = from; k <= to; k++)
        {
            int size = Math.Abs(c[k]) >> low;
            if (size == 0) { run++; continue; }
            while (run > 15 && k <= last)
            {
                EndOfBands();
                Code(15, 0);
                foreach (bool bit in refined) Bits(bit ? 1 : 0, 1);
                refined.Clear();
                run -= 16;
            }
            if (size > 1) { refined.Add((size & 1) == 1); continue; }
            EndOfBands();
            Code(run, 1);
            Bits(c[k] > 0 ? 1 : 0, 1);
            foreach (bool bit in refined) Bits(bit ? 1 : 0, 1);
            refined.Clear();
            run = 0;
        }
        if (run == 0 && refined.Count == 0) return;
        _bands++;
        _behind.AddRange(refined);
        if (_bands == 0x7FFF || _behind.Count > 900) EndOfBands();
    }
}

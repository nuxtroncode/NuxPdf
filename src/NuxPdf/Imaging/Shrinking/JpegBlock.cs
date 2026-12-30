using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace NuxPdf.Imaging.Shrinking;

/// <summary>
/// The cosine transform of a block of 8 by 8 samples and its inverse (ITU T.81, A.3.3), in whole numbers, so that every
/// processor gives the same bytes. The sums are taken apart into those of even and of odd frequencies, which halves the work.
/// </summary>
internal static class JpegBlock
{
    /// <summary>For each place in the order the coefficients are stored in, its place in the block (T.81, figure 5). The 16 at the end catch a run that goes too far.</summary>
    public static ReadOnlySpan<byte> ZigZag =>
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
        63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63,
    ];

    // cos(k * pi / 16) / 2, times 2^13. That of k = 4 is C(0) / 2 as well.
    private const int Bits = 13;
    private const int C1 = 4017, C2 = 3784, C3 = 3406, C4 = 2896, C5 = 2276, C6 = 1567, C7 = 799;

    /// <summary>Makes the 64 samples of a block, 0 to 255, out of its coefficients, which were multiplied by the quantisation.</summary>
    /// <param name="c">The coefficients, row by row. Overwritten.</param>
    /// <param name="to">Where the first sample goes.</param>
    /// <param name="stride">From one row of samples to the next.</param>
    public static void Inverse(Span<int> c, Span<byte> to, int stride)
    {
        ref int r = ref MemoryMarshal.GetReference(c);
        Inverse1(ref r, 1 << (Bits - 4), Bits - 3);
        Turn(ref r);
        // Half for rounding, and 128, as samples are stored without a sign.
        Inverse1(ref r, (1 << (Bits + 2)) + (128 << (Bits + 3)), Bits + 3);
        // The rows are columns now: they are turned back as they are written.
        Turn(ref r);
        for (int y = 0; y < 8; y++)
        {
            var row = to.Slice(y * stride, 8);
            for (int x = 0; x < 8; x++)
            {
                int v = Unsafe.Add(ref r, y * 8 + x);
                row[x] = (byte)((uint)v <= 255 ? v : v < 0 ? 0 : 255);
            }
        }
    }

    // One pass over all eight columns at once.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Inverse1(ref int r, int round, int shift)
    {
        Vector256<int> V(ref int from, int row) => Vector256.LoadUnsafe(ref from, (nuint)(row * 8));
        Vector256<int> s0 = V(ref r, 0), s1 = V(ref r, 1), s2 = V(ref r, 2), s3 = V(ref r, 3), s4 = V(ref r, 4), s5 = V(ref r, 5), s6 = V(ref r, 6), s7 = V(ref r, 7);
        var half = Vector256.Create(round);
        var p = (s0 + s4) * C4 + half;
        var m = (s0 - s4) * C4 + half;
        var q = s2 * C2 + s6 * C6;
        var n = s2 * C6 - s6 * C2;
        Vector256<int> e0 = p + q, e3 = p - q, e1 = m + n, e2 = m - n;
        var o0 = s1 * C1 + s3 * C3 + s5 * C5 + s7 * C7;
        var o1 = s1 * C3 - s3 * C7 - s5 * C1 - s7 * C5;
        var o2 = s1 * C5 - s3 * C1 + s5 * C7 + s7 * C3;
        var o3 = s1 * C7 - s3 * C5 + s5 * C3 - s7 * C1;
        ((e0 + o0) >> shift).StoreUnsafe(ref r, 0);
        ((e1 + o1) >> shift).StoreUnsafe(ref r, 8);
        ((e2 + o2) >> shift).StoreUnsafe(ref r, 16);
        ((e3 + o3) >> shift).StoreUnsafe(ref r, 24);
        ((e3 - o3) >> shift).StoreUnsafe(ref r, 32);
        ((e2 - o2) >> shift).StoreUnsafe(ref r, 40);
        ((e1 - o1) >> shift).StoreUnsafe(ref r, 48);
        ((e0 - o0) >> shift).StoreUnsafe(ref r, 56);
    }

    /// <summary>Makes the coefficients of a block out of its samples, less 128 each. They come eight times as large as T.81 has them.</summary>
    public static void Forward(Span<int> s)
    {
        ref int r = ref MemoryMarshal.GetReference(s);
        Forward1(ref r, 1 << (Bits - 4), Bits - 3);
        Turn(ref r);
        Forward1(ref r, 1 << (Bits - 1), Bits);
        Turn(ref r);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Forward1(ref int r, int round, int shift)
    {
        Vector256<int> V(ref int from, int row) => Vector256.LoadUnsafe(ref from, (nuint)(row * 8));
        Vector256<int> x0 = V(ref r, 0), x1 = V(ref r, 1), x2 = V(ref r, 2), x3 = V(ref r, 3), x4 = V(ref r, 4), x5 = V(ref r, 5), x6 = V(ref r, 6), x7 = V(ref r, 7);
        var half = Vector256.Create(round);
        Vector256<int> a0 = x0 + x7, a1 = x1 + x6, a2 = x2 + x5, a3 = x3 + x4, d0 = x0 - x7, d1 = x1 - x6, d2 = x2 - x5, d3 = x3 - x4;
        Vector256<int> b0 = a0 + a3, b1 = a1 + a2, b2 = a0 - a3, b3 = a1 - a2;
        (((b0 + b1) * C4 + half) >> shift).StoreUnsafe(ref r, 0);
        ((d0 * C1 + d1 * C3 + d2 * C5 + d3 * C7 + half) >> shift).StoreUnsafe(ref r, 8);
        ((b2 * C2 + b3 * C6 + half) >> shift).StoreUnsafe(ref r, 16);
        ((d0 * C3 - d1 * C7 - d2 * C1 - d3 * C5 + half) >> shift).StoreUnsafe(ref r, 24);
        (((b0 - b1) * C4 + half) >> shift).StoreUnsafe(ref r, 32);
        ((d0 * C5 - d1 * C1 + d2 * C7 + d3 * C3 + half) >> shift).StoreUnsafe(ref r, 40);
        ((b2 * C6 - b3 * C2 + half) >> shift).StoreUnsafe(ref r, 48);
        ((d0 * C7 - d1 * C5 + d2 * C3 - d3 * C1 + half) >> shift).StoreUnsafe(ref r, 56);
    }

    /// <summary>Rows become columns.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Turn(ref int r)
    {
        for (int y = 0; y < 7; y++)
            for (int x = y + 1; x < 8; x++)
            {
                ref int a = ref Unsafe.Add(ref r, y * 8 + x), b = ref Unsafe.Add(ref r, x * 8 + y);
                (a, b) = (b, a);
            }
    }
}

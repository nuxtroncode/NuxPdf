namespace NuxPdf.Imaging.Shrinking;

/// <summary>
/// The memory for the coefficients of JPEG files in several scans, 144 MB for a photo of 48 megapixels. One photo after the other uses the same: arrays as
/// large as that are not collected soon, and ten photos in a document would take ten times as much.
/// </summary>
/// <remarks>
/// Each save has its own, which is gone with it. It is made of pieces, so that a larger photo than the one before adds only what is missing.
/// </remarks>
internal sealed class JpegMemory
{
    /// <summary>How many blocks of 64 coefficients a piece has, as a power of two: a piece takes 1 MB.</summary>
    internal const int BlockBits = 13;

    private readonly Stack<short[]> _free = new();

    /// <summary>Pieces for a number of blocks, with zeros in them.</summary>
    public short[][] Take(int blocks)
    {
        var taken = new short[(blocks + (1 << BlockBits) - 1) >> BlockBits][];
        for (int i = 0; i < taken.Length; i++)
        {
            if (_free.TryPop(out var used)) Array.Clear(used);
            taken[i] = used ?? new short[64 << BlockBits];
        }
        return taken;
    }

    /// <summary>Takes pieces back, which nobody may use from then on.</summary>
    public void Return(short[][] pieces)
    {
        foreach (short[] piece in pieces) _free.Push(piece);
    }
}

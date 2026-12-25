namespace NuxPdf;

/// <summary>
/// How the tables that are kept by a number out of a file, the number of an object for one, spread their entries. A number is its
/// own hash code in .NET, so a file can choose numbers that all fall together, and every look-up then goes through all of
/// them. Here they are multiplied by a number that is drawn anew for each process, which no file can know.
/// </summary>
/// <remarks>
/// Such a table is gone through in the order in which its entries were added, whatever their hash codes are, so nothing that is
/// written depends on the number that was drawn.
/// </remarks>
internal sealed class ByNumber : IEqualityComparer<int>
{
    public static readonly ByNumber Instance = new();

    /// <summary>The number that was drawn. It is odd, so that no two keys of 64 bits become the same by it.</summary>
    public static readonly long Factor = Draw();

    // A new Guid is 122 random bits of the system. The library for cryptography would take six megabytes, only to open a file.
    private static long Draw()
    {
        var drawn = Guid.NewGuid().ToByteArray();
        return BitConverter.ToInt64(drawn, 0) ^ BitConverter.ToInt64(drawn, 8) | 1;
    }

    private ByNumber() { }

    public bool Equals(int x, int y) => x == y;

    // Numbers that follow each other stay together, 1,024 at a time: they are mostly asked for one after the other, and a large table is
    // slow where each is somewhere else in memory. Where each group lies cannot be known, and in a group no two fall together.
    private const int Together = 10;

    public int GetHashCode(int number) => (int)((number >> Together) * Factor >> 32) + (number & (1 << Together) - 1);
}

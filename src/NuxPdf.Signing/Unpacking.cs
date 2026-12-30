using NuxPdf.IO;
using NuxPdf.Objects;

namespace NuxPdf.Signing;

/// <summary>
/// NUXPDF-255. Unpacks what a file that is checked holds, and no more of it than there can be a reason for. A thousand bytes can unpack to 250 MB, and anybody can send a file:
/// so everything that the check unpacks goes through here.
/// </summary>
/// <param name="most">How many bytes may be made in all.</param>
internal sealed class Unpacking(long most)
{
    // More than any real stream has. Each filter gives the next one as much as the limit allows.
    private const int MostFilters = 4;
    private long _left = most;

    /// <summary>The data of a stream. Counts what every filter of it makes.</summary>
    /// <exception cref="PdfException">It is more than is left, or cannot be unpacked.</exception>
    public byte[] Unpack(PdfStream stream)
    {
        var limit = Limit(_left);
        try { return Unpack(stream, limit); }
        finally { _left = Math.Max(0, _left - limit.Made); }
    }

    /// <summary>The data of a stream that has a limit of its own.</summary>
    /// <exception cref="PdfException">It is more, or cannot be unpacked.</exception>
    public static byte[] Unpack(PdfStream stream, long most) => Unpack(stream, Limit(most));

    private static byte[] Unpack(PdfStream stream, DecodeLimit limit)
    {
        // The data of such a stream is in another file, and what stands here is not it.
        if (stream.Dictionary.ContainsKey("F")) throw new PdfFormatException("A part of the file says that its data is in another file.");
        if (stream.Dictionary.GetArray("Filter") is { Count: > MostFilters }) throw new PdfFormatException("A part of the file is packed more often than NuxPdf looks through.");
        byte[] data = Filters.Decode(stream, limit, out string? damage, out string? passedOver);
        return damage is null && passedOver is null ? data : throw new PdfFormatException("The data of a part of the file is damaged.");
    }

    private static DecodeLimit Limit(long most) => new(most, () => new PdfFormatException("A part of the file unpacks to more than NuxPdf looks through."));
}

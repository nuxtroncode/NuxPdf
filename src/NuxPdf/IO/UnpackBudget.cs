using NuxPdf.Objects;

namespace NuxPdf.IO;

/// <summary>
/// How much is unpacked for something that a save can do without. Streams that a file has once and names a thousand times, or
/// that unpack to a thousand times their size, do not make a save slow or use up memory.
/// </summary>
internal sealed class UnpackBudget
{
    // What is free, and what each byte adds that the streams have in the file.
    private const long Free = 32L << 20, PerByte = 100;

    private long _left = Free;
    private readonly HashSet<PdfStream> _counted = new(ReferenceEqualityComparer.Instance);

    /// <summary>The data of a stream, or null when it is damaged, in another file, packed in a way that is not known, or more than is unpacked here.</summary>
    /// <remarks>Nothing is reported: whoever writes the stream copies it as it is, and need not know that it cannot be read.</remarks>
    public byte[]? Unpack(PdfStream stream, long most = int.MaxValue)
    {
        if (stream.Dictionary.Get("F") is PdfString or PdfDictionary) return null;
        if (_counted.Add(stream)) _left += PerByte * stream.RawData.Length;
        if (_left <= 0) return null;
        var limit = DecodeLimit.Here(stream, Math.Min(most, _left));
        try
        {
            byte[] data = Filters.Decode(stream, limit, out string? damage, out string? passedOver);
            _left -= Math.Max(limit.Made, data.Length);
            return (damage ?? passedOver) is null ? data : null;
        }
        catch (PdfFormatException) { _left -= Math.Max(limit.Made, limit.Bytes); return null; }
        catch (PdfNotSupportedException) { _left -= limit.Made; return null; }
    }
}

using System.Text;
using NuxPdf.Barcodes;

namespace NuxPdf;

/// <summary>
/// Makes GS1 content from identifiers and values that are given apart, so that a value from outside, such as a lot number that somebody typed, stays one value. What it gives goes to
/// <see cref="Layout.BlockContainer.AddDataMatrix"/> or an AddQrCode with <c>gs1: true</c>, and to <see cref="Layout.BlockContainer.AddBarcode"/> with <see cref="BarcodeType.Gs1_128"/>.
/// </summary>
public static class Gs1Content
{
    /// <summary>
    /// GS1 content of these values, in this order: <c>Gs1Content.Of(("01", "09521234000129"), ("10", lot))</c> gives "(01)09521234000129(10)A1234" for the lot A1234. Each value is checked. One with a
    /// bracket in it is refused, though GS1 allows brackets, as it could not be told from the next identifier.
    /// </summary>
    /// <param name="values">Each application identifier, without brackets, and its value.</param>
    /// <exception cref="ArgumentException">There is no value, an identifier is unknown or there twice, or a value is not right for its identifier. The message says what is wrong.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="values"/>, an identifier or a value is null.</exception>
    public static string Of(params (string Identifier, string Value)[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var content = new StringBuilder();
        foreach (var (identifier, value) in values)
        {
            if (identifier is null || value is null) throw new ArgumentNullException(nameof(values), "An application identifier or its value is null.");
            if (Gs1Text.RefusalOf(identifier, value) is { } refusal) throw new ArgumentException(refusal, nameof(values));
            content.Append('(').Append(identifier).Append(')').Append(value);
        }
        string text = content.ToString();
        Gs1Text.Read(text, nameof(values));
        return text;
    }
}

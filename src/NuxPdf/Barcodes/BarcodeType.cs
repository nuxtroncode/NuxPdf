namespace NuxPdf;

/// <summary>
/// The kinds of barcode. A QR code and a Data Matrix have calls of their own, such as <see cref="Layout.BlockContainer.AddQrCode(string, double?, string?, QrErrorCorrection, bool)"/>
/// and <see cref="Layout.BlockContainer.AddDataMatrix"/>. Later versions may have more: give a <c>switch</c> a default.
/// </summary>
public enum BarcodeType
{
    /// <summary>For numbers and codes of your own, such as orders, parcels and stock: any text of ASCII characters. The default.</summary>
    Code128,
    /// <summary>The number of a product in shops: 13 digits, the check digit at the end among them (EAN, also called GTIN-13 or JAN).</summary>
    Ean13,
    /// <summary>The number of a product in shops of the USA and Canada: 12 digits, the check digit at the end among them (UPC, also called GTIN-12).</summary>
    UpcA,
    /// <summary>
    /// GS1-128, for cartons, pallets and other goods in trade. What it holds is GS1 content, with each application identifier in brackets before its value:
    /// "(02)09521234000129(15)271231(37)40". It is checked, and has 48 characters at most, brackets not counted. The number of a pallet, "(00)395212340000004173", has a barcode of its own.
    /// </summary>
    Gs1_128,
}

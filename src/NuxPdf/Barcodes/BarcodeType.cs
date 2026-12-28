namespace NuxPdf;

/// <summary>The kinds of barcode. A QR code has calls of its own, such as <see cref="Layout.BlockContainer.AddQrCode"/>.</summary>
public enum BarcodeType
{
    /// <summary>For numbers and codes of your own, such as orders, parcels and stock: any text of ASCII characters. The default.</summary>
    Code128,
    /// <summary>The number of a product in shops: 13 digits, the check digit at the end among them (EAN, also called GTIN-13 or JAN).</summary>
    Ean13,
    /// <summary>The number of a product in shops of the USA and Canada: 12 digits, the check digit at the end among them (UPC, also called GTIN-12).</summary>
    UpcA,
}

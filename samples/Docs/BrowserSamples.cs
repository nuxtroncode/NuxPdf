using NuxPdf;
using NuxPdf.Layout;

public static class BrowserSamples
{
    public static void PriceListFromBytes()
    {
        #region Sample: PriceListFromBytes
        File.WriteAllBytes("juice-prices.pdf", PriceList(File.ReadAllBytes("fonts/DejaVuSans.ttf"), File.ReadAllBytes("logo.png")));

        static byte[] PriceList(byte[] font, byte[] logo)
        {
            var fonts = new PdfFontCollection().AddBytes(font);
            var doc = new Document { Title = "Price list", Language = "en-GB", Font = fonts.GetFamily("DejaVu Sans") };

            var section = doc.AddSection();
            section.AddImage(PdfImage.FromBytes(logo), width: 120, altText: "Our logo");
            section.AddHeading("Price list");

            var table = section.AddTable();
            table.AddColumn();
            table.AddColumn(80, TextAlignment.Right);
            table.AddHeaderRow("Item", "Price");
            table.AddRow("Apple juice, 1 l", "£2.40");
            table.AddRow("Pear juice, 1 l", "£2.60");

            return doc.ToArray();
        }
        #endregion
    }
}

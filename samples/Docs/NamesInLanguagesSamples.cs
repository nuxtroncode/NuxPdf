using NuxPdf;
using NuxPdf.Layout;

public static class NamesInLanguagesSamples
{
    public static void NamesFromManyCountries()
    {
        #region Sample: NamesFromManyCountries
        // Make the family once, when the program starts, and keep it. The fonts are asked in this order.
        // PdfFontFamily.Georgian is from the package NuxPdf.Fonts.Georgian, and the file from the list above.
        var japanese = PdfFontFamily.FromFiles("noto/NotoSansJP[wght].ttf");
        var font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Georgian, japanese);

        var doc = new Document { Title = "Guests", Language = "en-GB", Font = font };
        var table = doc.AddSection().AddTable();
        table.AddHeaderRow("Name", "Country");
        table.AddRow("Zoë Müller", "Austria");
        table.AddRow("გიორგი ბერიძე", "Georgia");
        table.AddRow("田中 太郎", "Japan");
        doc.Save("guests-from-everywhere.pdf");

        foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
        #endregion
    }
}

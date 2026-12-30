using System.Globalization;
using NuxPdf;
using NuxPdf.Layout;

public static class LanguageSamples
{
    public static void ALetterInPolish()
    {
        #region Sample: ALetterInPolish
        // Dates, numbers and money are written as this country does. NuxPdf does not translate or change a text.
        var culture = CultureInfo.GetCultureInfo("pl-PL");
        decimal amount = 1250m;
        var due = new DateTime(2027, 3, 31);

        // Language tells a screen reader how to say the text. The built-in fonts have the letters.
        var doc = new Document { Title = "Faktura 42", Language = culture.Name };
        doc.PageSetup.Size = new PageSize(595, 281);    // a third of an A4 sheet
        var section = doc.AddSection();
        section.AddHeading(doc.Title);
        section.AddParagraph("Dziękujemy za zamówienie!");
        section.AddParagraph("Prosimy o zapłatę kwoty ").AddBold(amount.ToString("C2", culture))
            .AddText(" do " + due.ToString("d MMMM yyyy", culture) + ".");
        doc.Save("faktura.pdf");
        #endregion
    }

    public static void AnInvoiceInGeorgian()
    {
        #region Sample: AnInvoiceInGeorgian
        var culture = CultureInfo.GetCultureInfo("ka-GE");

        var doc = new Document { Title = "ანგარიშ-ფაქტურა 42", Language = culture.Name };
        // From the package NuxPdf.Fonts.MoreLanguages: Georgian, Armenian and Amharic, behind the built-in font.
        doc.Font = PdfFontFamily.Arimo.WithFallback(LanguageFonts.All);
        doc.PageSetup.Size = new PageSize(595, 281);    // a third of an A4 sheet
        var section = doc.AddSection();
        section.AddHeading(doc.Title);
        section.AddParagraph("გმადლობთ შეკვეთისთვის!");
        section.AddParagraph("სულ: ").AddBold(1250m.ToString("C2", culture));
        doc.Save("georgian.pdf");

        // Nothing is printed when the font has every character and the script comes out right.
        foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
        #endregion
    }
}

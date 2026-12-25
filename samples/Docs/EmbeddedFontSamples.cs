using System.Reflection;
using NuxPdf;
using NuxPdf.Layout;

public static class EmbeddedFontSamples
{
    public static void FontsInsideTheApplication()
    {
        #region Sample: FontsInsideTheApplication
        // When the application starts: one collection, with the font files that are built into the application.
        var fonts = new PdfFontCollection();
        fonts.AddResources(Assembly.GetExecutingAssembly());

        // For any document, at any time: ask for a family by its name.
        var doc = new Document { Title = "Fonts inside the application" };
        doc.Font = fonts.GetFamily("DejaVu Sans");
        doc.AddSection().AddParagraph()
            .AddText("Regular and ")
            .AddBold("bold")
            .AddText(" come from two resources.");

        doc.Save("embedded-font.pdf");
        #endregion
    }
}

namespace NuxPdf;

/// <summary>
/// Adds <c>PdfFontFamily.Georgian</c> to <see cref="PdfFontFamily"/>. Write that, and not the name of this class:
/// <c>doc.Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Georgian);</c>
/// </summary>
/// <remarks>It takes <c>using NuxPdf;</c> and C# 14, the default with .NET 10. VB, F# and older versions of C# write <c>GeorgianFontFamily.get_Georgian()</c> in its place.</remarks>
public static class GeorgianFontFamily
{
    private static readonly Lazy<PdfFontFamily> Files = FontPackage.Family("NotoSansGeorgian");

    extension(PdfFontFamily)
    {
        /// <summary>
        /// For Georgian, its capitals (Mtavruli) included: Noto Sans Georgian in regular and bold, from the package NuxPdf.Fonts.Georgian. Italic is slanted.
        /// It has no Latin letters, digits, full stops or commas, so use it behind another font: <c>doc.Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Georgian);</c>
        /// </summary>
        public static PdfFontFamily Georgian => Files.Value;
    }
}

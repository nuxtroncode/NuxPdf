using System.ComponentModel;

namespace NuxPdf;

/// <summary>
/// Adds <c>PdfFontFamily.Georgian</c> to <see cref="PdfFontFamily"/>. Write that, and not the name of this class:
/// <c>doc.Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Georgian);</c>
/// </summary>
/// <remarks>It takes C# 14, the default with .NET 10. A project that sets an older version of C# writes <c>GeorgianFontFamily.get_Georgian()</c> in its place.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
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

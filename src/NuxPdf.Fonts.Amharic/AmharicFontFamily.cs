using System.ComponentModel;

namespace NuxPdf;

/// <summary>
/// Adds <c>PdfFontFamily.Amharic</c> to <see cref="PdfFontFamily"/>. Write that, and not the name of this class:
/// <c>doc.Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Amharic);</c>
/// </summary>
/// <remarks>It takes C# 14, the default with .NET 10. A project that sets an older version of C# writes <c>AmharicFontFamily.get_Amharic()</c> in its place.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class AmharicFontFamily
{
    private static readonly Lazy<PdfFontFamily> Files = FontPackage.Family("NotoSansEthiopic");

    extension(PdfFontFamily)
    {
        /// <summary>
        /// For Amharic, and for Tigrinya and other languages in Ethiopic letters: Noto Sans Ethiopic in regular and bold, from the package NuxPdf.Fonts.Amharic. Italic is slanted.
        /// It has no Latin letters, digits, full stops or commas, so use it behind another font: <c>doc.Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Amharic);</c>
        /// </summary>
        public static PdfFontFamily Amharic => Files.Value;
    }
}

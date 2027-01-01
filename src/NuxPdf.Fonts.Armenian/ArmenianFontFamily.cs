using System.ComponentModel;

namespace NuxPdf;

/// <summary>
/// Adds <c>PdfFontFamily.Armenian</c> to <see cref="PdfFontFamily"/>. Write that, and not the name of this class:
/// <c>doc.Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Armenian);</c>
/// </summary>
/// <remarks>It takes C# 14, the default with .NET 10. A project that sets an older version of C# writes <c>ArmenianFontFamily.get_Armenian()</c> in its place.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ArmenianFontFamily
{
    private static readonly Lazy<PdfFontFamily> Files = FontPackage.Family("NotoSansArmenian");

    extension(PdfFontFamily)
    {
        /// <summary>
        /// For Armenian: Noto Sans Armenian in regular and bold, from the package NuxPdf.Fonts.Armenian. Italic is slanted.
        /// It has no Latin letters, digits, full stops or commas, so use it behind another font: <c>doc.Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Armenian);</c>
        /// </summary>
        public static PdfFontFamily Armenian => Files.Value;
    }
}

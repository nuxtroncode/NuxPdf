namespace NuxPdf;

/// <summary>
/// The fonts that the package NuxPdf.Fonts.MoreLanguages brings along, for languages whose letters the built-in fonts do not have:
/// <c>doc.Font = PdfFontFamily.Arimo.WithFallback(LanguageFonts.All);</c>
/// They hold the letters of their script and no Latin letters or digits, so use them behind another font, as here.
/// </summary>
public static class LanguageFonts
{
    private static readonly Lazy<PdfFontFamily> LazyGeorgian = Family("NotoSansGeorgian"), LazyArmenian = Family("NotoSansArmenian"), LazyEthiopic = Family("NotoSansEthiopic");

    /// <summary>For Georgian, its capitals (Mtavruli) included: Noto Sans Georgian in regular and bold. Italic is slanted.</summary>
    public static PdfFontFamily Georgian => LazyGeorgian.Value;

    /// <summary>For Armenian: Noto Sans Armenian in regular and bold. Italic is slanted.</summary>
    public static PdfFontFamily Armenian => LazyArmenian.Value;

    /// <summary>For Amharic and other languages in Ethiopic letters: Noto Sans Ethiopic in regular and bold. Italic is slanted.</summary>
    public static PdfFontFamily Ethiopic => LazyEthiopic.Value;

    /// <summary>All families of the package, for <see cref="PdfFontFamily.WithFallback"/>. The array is a new one each time.</summary>
    public static PdfFontFamily[] All => [Georgian, Armenian, Ethiopic];

    private static Lazy<PdfFontFamily> Family(string name) => new(() => new PdfFontFamily(Face(name + "-Regular.ttf"), Face(name + "-Bold.ttf")));

    private static PdfFontFace Face(string resource)
    {
        using var stream = typeof(LanguageFonts).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The NuxPdf.Fonts.MoreLanguages assembly is missing '{resource}'. The package is damaged; reinstall it.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return PdfFontFace.FromBytes(bytes);
    }
}

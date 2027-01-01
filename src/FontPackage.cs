namespace NuxPdf;

/// <summary>Reads the font files of the package it is compiled into: FontPackage.targets puts it into each.</summary>
internal static class FontPackage
{
    /// <summary>A family of a regular and a bold file, which are read when it is first asked for.</summary>
    /// <param name="name">What the names of both files begin with: NotoSansGeorgian.</param>
    public static Lazy<PdfFontFamily> Family(string name) => new(() => new PdfFontFamily(Face(name + "-Regular.ttf"), Face(name + "-Bold.ttf")));

    private static PdfFontFace Face(string resource)
    {
        var package = typeof(FontPackage).Assembly;
        using var stream = package.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The {package.GetName().Name} assembly is missing '{resource}'. The package is damaged; reinstall it.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return PdfFontFace.FromBytes(bytes);
    }
}

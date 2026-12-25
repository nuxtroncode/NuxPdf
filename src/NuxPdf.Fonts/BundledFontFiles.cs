namespace NuxPdf.Fonts;

/// <summary>
/// The font files built into NuxPdf: Arimo, Tinos and Cousine, each in regular, bold, italic and
/// bold italic. They are under the SIL Open Font License 1.1; <see cref="LicenseText"/> returns the
/// notice and licence for a family.
/// </summary>
internal static class BundledFontFiles
{
    public static IReadOnlyList<string> Families { get; } = ["Arimo", "Tinos", "Cousine"];

    public static IReadOnlyList<string> Styles { get; } = ["Regular", "Bold", "Italic", "BoldItalic"];

    /// <summary>Every file as family, hyphen, style: <c>Arimo-Regular</c> to <c>Cousine-BoldItalic</c>.</summary>
    public static IReadOnlyList<string> Names { get; } =
        Families.SelectMany(family => Styles.Select(style => $"{family}-{style}")).ToArray();

    /// <summary>The bytes of one font file. Every call returns a new array, so callers may keep or change it.</summary>
    /// <param name="name">One of <see cref="Names"/>.</param>
    public static byte[] Read(string name)
    {
        if (!Names.Contains(name, StringComparer.Ordinal))
            throw new ArgumentException($"'{name}' is not a built-in font. The built-in fonts are: {string.Join(", ", Names)}.", nameof(name));
        return ReadResource($"{name}.ttf");
    }

    /// <summary>The copyright notice and licence text that cover one family's files.</summary>
    /// <param name="family">One of <see cref="Families"/>.</param>
    public static string LicenseText(string family)
    {
        if (!Families.Contains(family, StringComparer.Ordinal))
            throw new ArgumentException($"'{family}' is not a built-in font family. The families are: {string.Join(", ", Families)}.", nameof(family));
        return System.Text.Encoding.UTF8.GetString(ReadResource($"OFL-{family}.txt"));
    }

    private static byte[] ReadResource(string resource)
    {
        using var stream = typeof(BundledFontFiles).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The NuxPdf.Fonts assembly is missing '{resource}'. The package is damaged; reinstall it.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}

using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace NuxPdf.Layout;

/// <summary>
/// The hyphenation patterns that the package NuxPdf.Hyphenation brings along, for <see cref="Document.Hyphenation"/>:
/// <c>doc.Hyphenation.Add(LanguagePatterns.For("de"));</c>
/// </summary>
public static class LanguagePatterns
{
    /// <summary>The patterns of a language: its name, the least letters on each side of a hyphen as its file gives them, and the file, with a second one where a language has exceptions of its own.</summary>
    internal sealed record Entry(string Language, int LettersBefore, int LettersAfter, params string[] Files)
    {
        // Read when they are first asked for, once for the whole program.
        private readonly Lazy<HyphenationPatterns> _patterns = new(() => new HyphenationPatterns(Language, string.Join('\n', Files.Select(Read))));

        /// <summary>An object of the caller's own, so that letters set on it change nothing elsewhere in the program. What was read is shared.</summary>
        public HyphenationPatterns Patterns() => new(_patterns.Value) { LettersBefore = LettersBefore, LettersAfter = LettersAfter };
    }

    /// <summary>All that the package has. A test compares it with the files and their notices.</summary>
    internal static IReadOnlyList<Entry> All { get; } =
    [
        new("da", 2, 2, "hyph-da"),
        new("de", 2, 2, "hyph-de-1996"),
        new("en-GB", 2, 3, "hyph-en-gb"),
        new("en-US", 2, 3, "hyph-en-us"),
        new("es", 2, 2, "hyph-es"),
        new("fr", 2, 2, "hyph-fr"),
        new("it", 2, 2, "hyph-it"),
        // The two written forms of Norwegian share their patterns, and each has a few words of its own.
        new("nb", 2, 2, "hyph-no", "hyph-nb"),
        new("nn", 2, 2, "hyph-no", "hyph-nn"),
        new("no", 2, 2, "hyph-no"),
        new("pl", 2, 2, "hyph-pl"),
        new("pt", 2, 3, "hyph-pt"),
    ];

    /// <summary>
    /// The patterns of a language: "da", "de", "en-GB", "en-US", "es", "fr", "it", "nb", "nn", "no", "pl" or "pt". The name of a region may follow, as in "de-AT", and
    /// changes nothing: the patterns are those for "de". For English the region is needed. The patterns are read once and kept, so this can be called for each document, on several threads too.
    /// </summary>
    /// <param name="language">The language, such as "de" or "en-GB". The text has to be in the same one: set <see cref="Document.Language"/>.</param>
    /// <returns>The patterns, with <see cref="HyphenationPatterns.LettersBefore"/> and <see cref="HyphenationPatterns.LettersAfter"/> as their makers give them.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="language"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="language"/> is no name of a language, the package has no patterns for it, or it is English and neither "en-GB" nor "en-US".</exception>
    /// <exception cref="InvalidOperationException">The program has NuxPdf in another version than NuxPdf.Hyphenation.</exception>
    public static HyphenationPatterns For(string language)
    {
        ArgumentNullException.ThrowIfNull(language);
        SameVersion.Require();
        return Find(language);
    }

    // Apart from For, as what it uses can be missing in another version of NuxPdf, and For could then not even say so.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static HyphenationPatterns Find(string language)
    {
        Paragraph.CheckLanguage(language, nameof(language));
        foreach (var entry in All)
            if (HyphenationPatterns.Fits(entry.Language, language)) return entry.Patterns();
        // Patterns for "en-GB" are not used for text in "en-AU", and a document in Australian English is not to be called British for the sake of its hyphens.
        if (HyphenationPatterns.Fits("en", language) && language.Length > 2)
            throw new ArgumentException($"English words are divided in one way in Britain and in another in the United States. NuxPdf.Hyphenation has the patterns for \"en-GB\" and \"en-US\", which are not used for text in another English, and none for \"{PdfForm.Cut(language)}\". Read a pattern file that suits it, such as hyph-en-gb.tex, and give its text to new {nameof(HyphenationPatterns)}(\"{PdfForm.Cut(language)}\", text). The document keeps its language.", nameof(language));
        if (HyphenationPatterns.Fits("en", language))
            throw new ArgumentException($"English words are divided in one way in Britain and in another in the United States, and \"{PdfForm.Cut(language)}\" does not say which is meant. Take \"en-GB\" or \"en-US\", and set the Language of the document to the same.", nameof(language));
        throw new ArgumentException($"NuxPdf.Hyphenation has no patterns for \"{PdfForm.Cut(language)}\". It has them for {string.Join(", ", All.Select(entry => $"\"{entry.Language}\""))}. For another language, read a pattern file and give its text to new {nameof(HyphenationPatterns)}(language, text).", nameof(language));
    }

    /// <summary>The text of a pattern file, whole, as its makers published it.</summary>
    internal static string Read(string file)
    {
        using var stream = typeof(LanguagePatterns).Assembly.GetManifestResourceStream(file + ".tex.gz")
            ?? throw new InvalidOperationException($"The NuxPdf.Hyphenation assembly is missing '{file}'. The package is damaged; reinstall it.");
        using var text = new StreamReader(new GZipStream(stream, CompressionMode.Decompress));
        return text.ReadToEnd();
    }

    /// <summary>
    /// This package uses what NuxPdf keeps internal, so it works only with the NuxPdf of its own version. NuGet gives a warning
    /// and no more where a project names another version. As in NuxPdf.Signing.
    /// </summary>
    internal static class SameVersion
    {
        private static readonly string? Wrong = WhatIsWrong(Of(typeof(HyphenationPatterns).Assembly), Of(typeof(SameVersion).Assembly));

        /// <exception cref="InvalidOperationException">NuxPdf has another version than this package.</exception>
        public static void Require()
        {
            if (Wrong is not null) throw new InvalidOperationException(Wrong);
        }

        public static string? WhatIsWrong(string? core, string? hyphenation) => core is null || hyphenation is null || core == hyphenation ? null
            : $"The program has NuxPdf {core} and NuxPdf.Hyphenation {hyphenation}. They work only in the same version: give both packages the same one in the project.";

        /// <summary>The version of the package, without the commit that follows it.</summary>
        public static string? Of(Assembly assembly) => assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
    }
}

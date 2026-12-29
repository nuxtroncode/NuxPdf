using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// The words of every text file a package of NuxPdf carries: the guide, AGENTS.md, the README and whatever else a
/// project in src/ packs. Whoever reads them has the package, and the words stay in it for good. Two rules:
/// they compare NuxPdf with nothing else, and they say nothing untrue about whether the package is published.
/// </summary>
public static class PackedWordingTests
{
    /// <summary>
    /// NuxPdf's material names no other PDF library and does not hold NuxPdf against one, however it is worded.
    /// A sentence about another document, page, thread, font or viewer is not a comparison, and passes.
    /// </summary>
    // It is matched within one sentence: up to three words may stand between "other" and "libraries". Two
    // sentences that are no comparison pass: the README's clean-room statement, that NuxPdf holds "no code from any
    // other PDF library" (CONTRIBUTING.md), and one about another product's own thing, such as "another product's
    // security handler", which a file NuxPdf opens can be protected with.
    private static readonly Regex Comparison = new(
        @"\b(?<!no code from any )(?:an)?other\b(?:\W+[\w'.-]+){0,3}?\W+(?:librar(?:y|ies)|products?|tools?|packages?|vendors?|solutions?)\b(?!['’]s\b)" +
        @"|\b(?:most|many|some|competing|commercial|alternative)\b(?:\W+[\w'.-]+){0,3}?\W+(?:librar(?:y|ies)|products?|tools?|packages?|vendors?|solutions?)\b(?!['’]s\b)" +
        @"|\bunlike\b|\bcompar(?:ed|ing|ison)\s+(?:to|with)\b|\b(?:better|faster|cheaper|simpler)\s+than\b|\bwhere\s+others\b",
        RegexOptions.IgnoreCase);

    /// <summary>Words that say the package is not published, or is only planned. Untrue in a package, whatever its version.</summary>
    private static readonly Regex NotPublished = new(
        @"not( yet)? on NuGet|not( yet)?( been)? (published|released)|no package manager|cannot( yet)? be installed|not( yet)? available (on|from) NuGet" +
        @"|will be (published|released|on NuGet)|coming soon|\b(NuxPdf|the package|this package|the (first )?release)\s+(is|are)\s+(only |still )?(planned|upcoming|coming)\b",
        RegexOptions.IgnoreCase);

    private static readonly Regex IsAPreview = new(@"\bis (still |only )?a preview\b", RegexOptions.IgnoreCase);
    private static readonly Regex FirstPreview = new(@"\bfirst preview\b", RegexOptions.IgnoreCase);

    /// <summary>
    /// The words of <paramref name="text"/> that are untrue about whether a package of <paramref name="version"/> is
    /// published, or null when there are none. The rule:
    ///   - every version: nothing may say the package is not published, cannot be installed or is only planned;
    ///   - 0.0.0-dev, what every build but a release is (src/Directory.Build.props): no preview is published, so
    ///     "is a preview" and "first preview" are refused as well, as they were before there was a rule for versions;
    ///   - a pre-release such as 1.2.3-preview.4: the package is a published preview, so both are true and pass;
    ///   - a release such as 1.2.3: the package is no preview, so "is a preview" is refused, and "first preview",
    ///     which can only speak of an earlier version, passes.
    /// </summary>
    public static string? UntrueAboutPublishing(string text, string version)
    {
        text = Regex.Replace(text, @"\s+", " ");
        var said = NotPublished.Match(text);
        if (said.Success) return said.Value;
        bool dev = version == "0.0.0-dev", preRelease = !dev && version.Contains('-');
        if (!preRelease && IsAPreview.Match(text) is { Success: true } preview) return preview.Value;
        if (dev && FirstPreview.Match(text) is { Success: true } first) return first.Value;
        return null;
    }

    /// <summary>The sentences of <paramref name="text"/> that compare NuxPdf with something else.</summary>
    public static List<string> Comparisons(string text) =>
        Regex.Split(text.Replace("\r\n", "\n"), @"\n\s*\n|(?<=[.!?])\s+")
            .Select(sentence => Regex.Replace(sentence, @"\s+", " ").Trim())
            .Where(sentence => Comparison.IsMatch(sentence)).ToList();

    /// <summary>
    /// The version the build gave NuxPdf. CI packs with --no-build and the same -p:Version as the build, so this is
    /// the version of the package that carries these files: 0.0.0-dev unless a release asked for another.
    /// </summary>
    private static string BuiltVersion() =>
        typeof(PdfDocument).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <summary>
    /// Every text file a project in src/ packs, as the path in the repository and the path in the package. It is read
    /// from the projects' items with Pack="true", so a file added to a package is read here without naming it.
    /// </summary>
    public static List<(string File, string InPackage)> PackedTextFiles()
    {
        var found = new List<(string, string)>();
        foreach (string project in Directory.GetFiles(Path.Combine(GuideSamples.RepositoryRoot, "src"), "*.csproj", SearchOption.AllDirectories))
        {
            string folder = Path.GetDirectoryName(project)!;
            foreach (var item in XDocument.Load(project).Descendants().Where(item => (string?)item.Attribute("Pack") == "true"))
            {
                string include = (string)item.Attribute("Include")!, to = ((string?)item.Attribute("PackagePath") ?? "").Trim('/');
                string at = Path.GetFullPath(Path.Combine(folder, Path.GetDirectoryName(include) ?? ""));
                var files = Directory.GetFiles(at, Path.GetFileName(include));
                True(files.Length > 0, $"{Path.GetFileName(project)} packs {include}, which names no file");
                foreach (string file in files.Where(file => Path.GetExtension(file) is ".md" or ".txt"))
                    found.Add((Path.GetRelativePath(GuideSamples.RepositoryRoot, file).Replace('\\', '/'), (to.Length == 0 ? "" : to + "/") + Path.GetFileName(file)));
            }
        }
        return found;
    }

    [Fact]
    public static void TheListOfPackedFilesIsTheOneThePackUses()
    {
        var packed = PackedTextFiles().Select(file => file.InPackage).ToList();
        foreach (string file in new[] { "README.md", "AGENTS.md", "skills/nuxpdf/SKILL.md", "THIRD-PARTY-NOTICES.md", "docs/guide/index.md", "docs/guide/ai-assistants.md", "licenses/OFL-Arimo.txt" })
            True(packed.Contains(file), $"the files the projects in src/ pack hold {file}. They hold: {string.Join(", ", packed)}");
        Equal(Directory.GetFiles(GuideSamples.PagesFolder).Length, packed.Count(file => file.StartsWith("docs/guide/", StringComparison.Ordinal)),
            "every page of docs/guide is packed;");
    }

    /// <summary>
    /// A program is shipped with NuxPdf.dll and not with the package. So the licence and the notices that others ask for
    /// are inside the assembly, word for word.
    /// </summary>
    [Fact]
    public static void TheAssemblyHoldsTheLicenceAndTheNoticesOfOthers()
    {
        foreach (var (name, says) in new[]
        {
            ("LICENSE", new[] { "MIT License", "Copyright (c) 2026 Nuxtron" }),
            ("THIRD-PARTY-NOTICES.md", ["Adobe Systems Incorporated", "UNICODE LICENSE V3", "SIL Open Font License"]),
        })
        {
            using var stream = typeof(PdfDocument).Assembly.GetManifestResourceStream(name);
            True(stream != null, $"NuxPdf.dll holds {name}");
            using var reader = new StreamReader(stream!);
            string text = reader.ReadToEnd();
            Equal(File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, name)), text, $"{name} in NuxPdf.dll;");
            foreach (string words in says) True(text.Contains(words, StringComparison.Ordinal), $"{name} holds '{words}'");
        }
    }

    [Fact]
    public static void NoPackedFileComparesNuxPdfWithSomethingElse()
    {
        var found = PackedTextFiles().SelectMany(file => Comparisons(File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, file.File)))
            .Select(sentence => $"{file.File}: {sentence}")).ToList();
        True(found.Count == 0, "these packed sentences hold NuxPdf against something else. Say what NuxPdf does:\n" + string.Join('\n', found));
    }

    /// <summary>
    /// The number of a ticket means nothing to a reader of a package, and nuget.org shows a comment of the README as text.
    /// </summary>
    [Fact]
    public static void NoPackedPageHoldsATicketNumberAndNoReadmeAComment()
    {
        var pages = PackedTextFiles().Where(file => file.InPackage.EndsWith(".md", StringComparison.Ordinal)).ToList();
        foreach (var (file, inPackage) in pages)
        {
            string text = File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, file));
            var ticket = Regex.Match(text, @"NUXPDF-\d+");
            True(!ticket.Success, $"{file} is packed and names the ticket {ticket.Value}. Say what the ticket says.");
            if (inPackage == "README.md") True(!text.Contains("<!--", StringComparison.Ordinal), $"{file} holds an HTML comment, which nuget.org shows as text.");
        }
    }

    [Fact]
    public static void NoPackedPageSaysSomethingUntrueAboutWhetherThePackageIsPublished()
    {
        string version = BuiltVersion();
        foreach (var (file, _) in PackedTextFiles().Where(file => file.InPackage.EndsWith(".md", StringComparison.Ordinal)))
        {
            string? said = UntrueAboutPublishing(File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, file)), version);
            True(said is null, $"{file} is packed into the package of version {version} and says \"{said}\". Its reader has the package, and the words stay in it for good.");
        }
    }

    [Theory]
    [InlineData("Where other tools need a licence key, NuxPdf needs none.")]
    [InlineData("Unlike most libraries, NuxPdf has no dependencies.")]
    [InlineData("Many PDF libraries make you dispose of the document.")]
    [InlineData("Compared to other packages, there is little to learn.")]
    [InlineData("NuxPdf is faster than the usual choice.")]
    [InlineData("It is cheaper than a commercial product.")]
    [InlineData("Some commercial vendors charge per server.")]
    [InlineData("A competing solution would need three calls for this.")]
    [InlineData("Where others ask for a licence, NuxPdf asks for nothing.")]
    [InlineData("Another library would draw the text upside down.")]
    [InlineData("The layout is simpler than in alternative tools.")]
    [InlineData("If you come from another PDF library, forget its page model.")]
    [InlineData("In comparison with other products, tables take less code here.")]
    [InlineData("This is better than what most packages offer.")]
    [InlineData("Alternative libraries for .NET often depend on native code.")]
    [InlineData("Commercial products charge for encryption, and NuxPdf does not.")]
    [InlineData("Other\nlibraries split the text over two lines here.")]
    [InlineData("Most well-known .NET PDF tools need a font file.")]
    [InlineData("Comparing NuxPdf with other packages, you find fewer classes.")]
    [InlineData("Any other library needs a licence key for this.")]
    [InlineData("Unlike the usual way, NuxPdf needs no licence key.")]
    [InlineData("Compared with the usual way, there is little to learn.")]
    public static void TheComparisonCheckRefuses(string sentence) =>
        Equal(1, Comparisons(sentence).Count, $"sentences of \"{sentence}\" the check refuses;");

    [Theory]
    [InlineData("The built-in fonts cover Latin, Greek and Cyrillic.")]
    [InlineData("Open the file in another viewer to see the difference.")]
    [InlineData("Merge the pages into another document.")]
    [InlineData("Other pages of the guide show tables and forms.")]
    [InlineData("Each document can be built on another thread.")]
    [InlineData("Every file is checked by independent checkers in CI.")]
    [InlineData("Some viewers show the outline on the left.")]
    [InlineData("Most screen readers announce the title first.")]
    [InlineData("The other columns share the width that is left.")]
    [InlineData("Another section starts on a new page.")]
    [InlineData("Many fonts have no glyph for this letter.")]
    [InlineData("The text is wider than the column.")]
    [InlineData("A row taller than the page is split.")]
    [InlineData("Use another password for the owner.")]
    [InlineData("Other programs can open the file while it is written.")]
    [InlineData("The package holds other files beside the assembly.")]
    [InlineData("Most of the work is done by the layout engine.")]
    [InlineData("This takes more than a second on a slow machine.")]
    [InlineData("NuxPdf.Fonts is installed with the package.")]
    [InlineData("Some of the text is in another language. Libraries of fonts are not needed.")]
    [InlineData("NuxPdf contains no code from any other PDF library.")]
    [InlineData("A file protected by another product's security handler is refused.")]
    public static void TheComparisonCheckAccepts(string sentence) =>
        Equal("", string.Join(" | ", Comparisons(sentence)), $"sentences of \"{sentence}\" the check refuses;");

    [Theory]
    // Untrue in a package of any version.
    [InlineData("NuxPdf is not on NuGet yet.", "0.0.0-dev", false)]
    [InlineData("NuxPdf is not on NuGet yet.", "1.2.3-preview.4", false)]
    [InlineData("NuxPdf is not on NuGet yet.", "1.2.3", false)]
    [InlineData("The package has not been published.", "1.2.3-preview.4", false)]
    [InlineData("It cannot be installed with a package manager yet.", "1.2.3", false)]
    [InlineData("The first release is planned for the spring.", "1.2.3-preview.4", false)]
    [InlineData("The package will be published soon.", "0.0.0-dev", false)]
    [InlineData("Coming soon to NuGet.", "1.2.3", false)]
    // A build that is no release: no preview is published, so nothing may say there is one.
    [InlineData("This version is a preview.", "0.0.0-dev", false)]
    [InlineData("This is the first preview of NuxPdf.", "0.0.0-dev", false)]
    // A published preview: both are true.
    [InlineData("This version is a preview.", "1.2.3-preview.4", true)]
    [InlineData("This is the first preview of NuxPdf.", "0.1.0-preview.1", true)]
    // A release: it is no preview, and an earlier version can have been the first.
    [InlineData("This version is a preview.", "1.2.3", false)]
    [InlineData("Version 0.1.0-preview.1 was the first preview.", "1.2.3", true)]
    // True at every version.
    [InlineData("Install the package with dotnet add package NuxPdf.", "0.0.0-dev", true)]
    [InlineData("A page can be shown in a preview before it is printed.", "0.0.0-dev", true)]
    public static void ThePublishingCheckGoesByTheVersionOfThePackage(string sentence, string version, bool accepted) =>
        Equal(accepted, UntrueAboutPublishing(sentence, version) is null, $"\"{sentence}\" in a package of version {version} is accepted:");
}

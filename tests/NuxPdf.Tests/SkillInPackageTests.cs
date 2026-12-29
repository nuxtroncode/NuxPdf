using System.Reflection;
using System.Text.RegularExpressions;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// The skill in the NuxPdf package, skills/nuxpdf/SKILL.md. A developer copies it into a project, where an AI
/// assistant finds it, and it leads the assistant to the guide in the package. A copy is not renewed when the package
/// is, so it holds only what stays true: where the guide is, and nothing of what is in it.
/// </summary>
public static class SkillInPackageTests
{
    private const string InPackage = "skills/nuxpdf/SKILL.md";

    private static string Read(params string[] path) =>
        File.ReadAllText(Path.Combine([GuideSamples.RepositoryRoot, .. path])).Replace("\r\n", "\n");

    private static string Skill() => Read(["docs", "package", .. InPackage.Split('/')]);

    /// <summary>The names in backticks that are files of the package. The other one that is a file, project.assets.json, is the project's.</summary>
    private static List<string> FilesNamed(string text) =>
        Regex.Matches(text, @"`([^`\s]+\.md)`").Select(name => name.Groups[1].Value).ToList();

    [Fact]
    public static void EveryFileTheSkillNamesIsInThePackage()
    {
        var packed = PackedWordingTests.PackedTextFiles().Where(file => !file.File.StartsWith("src/", StringComparison.Ordinal)).Select(file => file.InPackage).ToList();
        True(packed.Contains(InPackage), $"the package holds {InPackage}");
        string text = Skill();
        var named = FilesNamed(text);
        foreach (string file in new[] { "AGENTS.md", "docs/guide/ai-assistants.md", "docs/guide/good-documents.md", "docs/guide/index.md" })
            True(named.Contains(file), $"the skill names {file}");
        foreach (string file in named) True(packed.Contains(file), $"the skill names {file}, which is not in the package");
        Equal(Regex.Matches(text, @"\.md\b").Count, named.Count, "every file the skill names stands in backticks, where this test finds it;");
    }

    /// <summary>The rules of the format, https://agentskills.io/specification. An assistant passes over a skill that breaks one.</summary>
    [Fact]
    public static void TheHeaderOfTheSkillIsValid()
    {
        var lines = Skill().Split('\n').ToList();
        Equal("---", lines[0], "the skill starts with its header;");
        int end = lines.IndexOf("---", 1);
        True(end > 0, "the header of the skill ends");
        var header = lines[1..end].Select(line => line.Split(": ", 2)).ToDictionary(pair => pair[0], pair => pair[1]);
        Equal("description, license, name", string.Join(", ", header.Keys.Order(StringComparer.Ordinal)), "what the header holds;");

        string name = header["name"], description = header["description"];
        Equal(InPackage.Split('/')[^2], name, "the name of the skill is the name of its folder;");
        True(name.Length <= 64 && Regex.IsMatch(name, @"^[a-z0-9]+(-[a-z0-9]+)*\z"), $"the name \"{name}\" has at most 64 characters: small letters, digits and single hyphens");
        True(description.Length is > 0 and <= 1024, $"the description has {description.Length} characters. At most 1024.");
        Equal("MIT", header["license"], "the licence of the skill;");
        // Without quotes around it, a value that holds one of these is read as something else in YAML.
        foreach (string value in header.Values)
            True(!Regex.IsMatch(value, @": |:\z| #|^[^A-Za-z]|<|>"), $"\"{value}\" is plain text in YAML");
    }

    [Fact]
    public static void TheSkillNamesNoVersionAndHoldsNoCode()
    {
        string text = Skill();
        var number = Regex.Match(Regex.Replace(text, @"^\d\. ", "", RegexOptions.Multiline), @"\S*\d\S*");
        True(!number.Success, $"the skill says \"{number.Value}\". A copy stays when the package is renewed: it names no version, of NuxPdf or of .NET.");
        True(!Regex.IsMatch(text, @"```|~~~|;\s*$|^( {4}|\t)|\busing [A-Z]", RegexOptions.Multiline), "the skill holds no code: programs are in the guide of the installed version");
        // A name such as PdfDocument, which is no ordinary word.
        var names = typeof(PdfDocument).Assembly.GetExportedTypes()
            .SelectMany(type => type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(member => member.Name).Append(type.Name))
            .Where(name => Regex.IsMatch(name, "[a-z][A-Z]")).ToHashSet(StringComparer.Ordinal);
        foreach (Match word in Regex.Matches(text, @"\w+"))
            True(!names.Contains(word.Value), $"the skill names {word.Value}. Names of classes and methods are in the guide of the installed version.");
    }

    /// <summary>The README and the two pages that show the line for a project say the same of the skill: where it is, where it goes, and that somebody copies it.</summary>
    [Fact]
    public static void ThePagesSayHowTheSkillIsCopied()
    {
        const string said = "the folder `skills/nuxpdf` of the package folder, to `.claude/skills/nuxpdf` in your project for Claude Code, or to " +
            "`.agents/skills/nuxpdf` for Codex. You copy it yourself: having the package does not load the skill.";
        foreach (string page in new[] { "README.md", "docs/guide/getting-started.md", "docs/guide/describe-your-pdf.md" })
            True(Regex.Replace(Read(page.Split('/')), @"\s+", " ").Contains(said, StringComparison.Ordinal), $"{page} says \"{said}\"");
    }
}

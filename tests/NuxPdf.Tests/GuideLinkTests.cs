using System.Text.RegularExpressions;
using Xunit;
using static TestSupport;

/// <summary>
/// Links between the pages of the guide. A page links to another by the name of its file, such as
/// <c>[Tables](tables.md)</c> or <c>[Spans](tables.md#spans)</c>, which is also what the website reads; the website
/// takes <c>/docs/tables</c> as well. Each link has to name a page that exists and, after a <c>#</c>, a heading of
/// that page. The website's build makes the same check, but only once the pages have been copied there.
/// </summary>
/// <remarks>
/// A heading becomes an anchor by the website's rule (nuxpdf-site, tools/markdown.mjs, <c>slugify</c> and
/// <c>uniqueId</c>; tools/generators.mjs drops the first heading, which repeats the title): its text without
/// Markdown, in lower case, with every run of characters that are not letters or digits made one hyphen and the
/// hyphens at either end taken off. A heading that leaves nothing is "section". The second heading with the same
/// anchor gets "-2" after it, the third "-3"; "main" is taken by the page itself, so a heading "Main" is "main-2".
/// </remarks>
public static partial class GuideLinkTests
{
    // Three backticks open a block only when no backtick follows them on the line: ```this``` is code within a line.
    [GeneratedRegex(@"^ {0,3}(`{3,}(?!.*`)|~{3,})")]
    private static partial Regex Fence();

    [GeneratedRegex(@"^ {0,3}(#{1,6})\s+(.*)$")]
    private static partial Regex Heading();

    // The target of an inline link as the website reads it: no spaces and no parentheses, except balanced ones,
    // perhaps in angle brackets, perhaps with a title in quotes.
    [GeneratedRegex(@"\]\(\s*<?([^\s<>()]*(?:\([^\s<>()]*\)[^\s<>()]*)*)>?(?:\s+""[^""]*"")?\s*\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"(`+)(.*?)(?<!`)\1(?!`)")]
    private static partial Regex CodeSpan();

    [GeneratedRegex(@"^([a-z0-9]+(?:-[a-z0-9]+)*)\.md(?:#(.*))?$")]
    private static partial Regex PageByFile();

    // A page on the site, perhaps with a slash after its name, which the host takes off, or a query.
    [GeneratedRegex(@"^/docs/([^#?/]+?)(?:\.md)?/?(?:\?[^#]*)?(?:#(.*))?$")]
    private static partial Regex PageOnTheSite();

    /// <summary>The anchor the website gives a heading's text, before it is made unique on its page.</summary>
    public static string Slug(string headingText)
    {
        string text = CodeSpan().Replace(headingText, match => match.Groups[2].Value);
        text = Regex.Replace(text, @"\[([^\]]*)\]\([^)]*\)", "$1");   // a link shows its text
        text = Regex.Replace(text, @"\\(.)", "$1");
        return Regex.Replace(text.ToLowerInvariant(), @"[^\p{L}\p{N}]+", "-").Trim('-');
    }

    /// <summary>
    /// The lines of a page with what is not Markdown text blanked out: the front matter and code blocks. The lines
    /// keep their numbers.
    /// </summary>
    private static string[] TextLines(string source)
    {
        string[] lines = source.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int at = 0;
        if (lines.Length > 0 && lines[0].Trim() == "---")
        {
            int end = Array.FindIndex(lines, 1, line => line.Trim() == "---");
            for (int i = 0; i <= end; i++) lines[i] = "";
            at = end + 1;
        }
        string? fence = null;
        for (int i = at; i < lines.Length; i++)
        {
            var open = Fence().Match(lines[i]);
            if (fence is null && open.Success) fence = open.Groups[1].Value;
            else if (fence is not null && open.Success && open.Groups[1].Value[0] == fence[0] && open.Groups[1].Value.Length >= fence.Length
                     && lines[i].Trim().Trim(fence[0]).Length == 0) { lines[i] = ""; fence = null; continue; }
            if (fence is not null) lines[i] = "";
        }
        return lines;
    }

    /// <summary>The anchors of a page's headings, as the website makes them.</summary>
    public static HashSet<string> Anchors(string source)
    {
        var anchors = new HashSet<string>(StringComparer.Ordinal);
        var used = new Dictionary<string, int>(StringComparer.Ordinal) { ["main"] = 1 };
        bool first = true;
        foreach (string line in TextLines(source))
        {
            if (line.Trim().Length == 0) continue;
            var heading = Heading().Match(line);
            // The first line of the page, when it is the title's heading, is shown without an anchor.
            bool title = first && Regex.IsMatch(line, @"^#[ \t]+");
            first = false;
            if (!heading.Success || title) continue;
            string text = Regex.Replace(heading.Groups[2].Value, @"\s+#+\s*$", "").Trim();
            string slug = Slug(text) is { Length: > 0 } s ? s : "section";
            int seen = used.GetValueOrDefault(slug);
            used[slug] = seen + 1;
            anchors.Add(seen == 0 ? slug : $"{slug}-{seen + 1}");
        }
        return anchors;
    }

    /// <summary>
    /// What is wrong with the links of some pages, given by file name and text: one line for each link that leads
    /// nowhere, with the page, the line and the target.
    /// </summary>
    public static List<string> Problems(IReadOnlyDictionary<string, string> pages)
    {
        var anchors = pages.ToDictionary(page => page.Key, page => Anchors(page.Value));
        var problems = new List<string>();
        foreach (var (file, source) in pages.OrderBy(page => page.Key, StringComparer.Ordinal))
        {
            string[] lines = TextLines(source);
            for (int i = 0; i < lines.Length; i++) lines[i] = CodeSpan().Replace(lines[i], match => new string(' ', match.Length));
            string text = string.Join('\n', lines);
            foreach (Match link in Link().Matches(text))
            {
                string target = link.Groups[1].Value;
                int line = text.AsSpan(0, link.Index).Count('\n') + 1;
                void Fail(string why) => problems.Add($"{file}, line {line}: \"{target}\" {why}");

                string? page = null, anchor = null;
                if (PageByFile().Match(target) is { Success: true } byFile) (page, anchor) = (byFile.Groups[1].Value + ".md", byFile.Groups[2].Success ? byFile.Groups[2].Value : null);
                else if (PageOnTheSite().Match(target) is { Success: true } onSite) (page, anchor) = (onSite.Groups[1].Value + ".md", onSite.Groups[2].Success ? onSite.Groups[2].Value : null);
                else if (target.StartsWith('#')) (page, anchor) = (file, target[1..]);
                else if (Regex.IsMatch(target, @"^(https?:|mailto:|/(?!/|docs/[^#?]))", RegexOptions.IgnoreCase)) continue;   // another site, or another part of this one
                else
                {
                    Fail("is not a link the website can follow. Link to a page by the name of its file, such as \"tables.md\".");
                    continue;
                }
                if (!anchors.TryGetValue(page, out var headings)) Fail($"names the page {page}, which docs/guide does not have.");
                else if (anchor is not null && !headings.Contains(Uri.UnescapeDataString(anchor)))
                    Fail($"names a heading that {page} does not have. Its headings are: {string.Join(", ", headings.Order(StringComparer.Ordinal))}.");
            }
            // A link whose target stands on a line of its own, under a name. The website shows such a link as plain text.
            for (int i = 0; i < lines.Length; i++)
                if (Regex.Match(lines[i], @"^ {0,3}\[[^\]]+\]:\s*(\S+)") is { Success: true } named)
                    problems.Add($"{file}, line {i + 1}: \"{named.Groups[1].Value}\" is the target of a link by name, which the website does not follow. Put the target in round brackets after the link's text.");
        }
        return problems;
    }

    [Fact]
    public static void EveryLinkBetweenGuidePagesLeadsToAPageAndAHeadingThatExist()
    {
        var pages = Directory.GetFiles(GuideSamples.PagesFolder, "*.md").ToDictionary(path => Path.GetFileName(path), File.ReadAllText);
        True(pages.Count > 0, "docs/guide holds no pages");
        var problems = Problems(pages);
        True(problems.Count == 0, "Links that lead nowhere:\n" + string.Join("\n", problems));
    }

    /// <summary>
    /// The README is read in the repository, in the package and on nuget.org, and only a whole address leads somewhere
    /// from all three. An address of the website's guide has to name a page and a heading of docs/guide.
    /// </summary>
    [Fact]
    public static void EveryLinkOfTheReadmeIsAWholeAddressAndThePagesItNamesExist()
    {
        string readme = File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, "README.md"));
        True(!Regex.IsMatch(readme, @"\]\((?!https://|#)"), "a link of the README starts with https:// or #");
        var pages = Directory.GetFiles(GuideSamples.PagesFolder, "*.md").ToDictionary(path => Path.GetFileName(path), File.ReadAllText);
        pages["README.md"] = readme.Replace("https://www.nuxpdf.com/docs/", "/docs/");
        var problems = Problems(pages).Where(problem => problem.StartsWith("README.md", StringComparison.Ordinal)).ToList();
        True(problems.Count == 0, "Links of the README that lead nowhere:\n" + string.Join("\n", problems));
    }

    [Fact]
    public static void ALinkToAPageOrAHeadingThatDoesNotExistIsFound()
    {
        var pages = new Dictionary<string, string>
        {
            ["tables.md"] = "---\ntitle: Tables\n---\n\n# Tables\n\n## Spans\n\n## Spans\n\n## Main\n\n```text\n## Not a heading\n```\n",
            ["page.md"] =
                "---\ntitle: Page\n---\n\n# Page\n\n## Here\n\n" +
                "See [Tables](tables.md), [spans](tables.md#spans), [more spans](tables.md#spans-2) and [main](tables.md#main-2).\n" +
                "A [link that is split\nover two lines](tables.md#spans) and [one in angle brackets](<tables.md>).\n" +
                "On the site: [Tables](/docs/tables#spans), [here](#here), [the web](https://example.com/x.md).\n" +
                "Wrong: [gone](missing.md), [no heading](tables.md#widths), [the title](tables.md#tables).\n" +
                "Wrong: [code heading](tables.md#not-a-heading), [here](#there), [site](/docs/missing).\n" +
                "Wrong: [readme](../README.md), [capital](Tables.md).\n" +
                "```Code``` at the start of a line opens no block: [gone](missing.md) is still a link.\n" +
                "On the site: [slash](/docs/tables/), [query](/docs/tables?x=1#spans), [the guide](/docs/), [elsewhere](/pricing).\n" +
                "Wrong: [slash](/docs/missing/), [query](/docs/missing?x=1#y), [deeper](/docs/tables/nope), [capital](/Docs/tables).\n" +
                "Not links: `[code](missing.md)`.\n\n```markdown\n[in a block](missing.md)\n```\n\nSee [this page][named].\n\n[named]: missing.md\n",
        };
        var problems = Problems(pages);
        Assert.Equal(
        [
            "page.md, line 13: \"missing.md\" names the page missing.md, which docs/guide does not have.",
            "page.md, line 13: \"tables.md#widths\" names a heading that tables.md does not have. Its headings are: main-2, spans, spans-2.",
            "page.md, line 13: \"tables.md#tables\" names a heading that tables.md does not have. Its headings are: main-2, spans, spans-2.",
            "page.md, line 14: \"tables.md#not-a-heading\" names a heading that tables.md does not have. Its headings are: main-2, spans, spans-2.",
            "page.md, line 14: \"#there\" names a heading that page.md does not have. Its headings are: here.",
            "page.md, line 14: \"/docs/missing\" names the page missing.md, which docs/guide does not have.",
            "page.md, line 15: \"../README.md\" is not a link the website can follow. Link to a page by the name of its file, such as \"tables.md\".",
            "page.md, line 15: \"Tables.md\" is not a link the website can follow. Link to a page by the name of its file, such as \"tables.md\".",
            "page.md, line 16: \"missing.md\" names the page missing.md, which docs/guide does not have.",
            "page.md, line 18: \"/docs/missing/\" names the page missing.md, which docs/guide does not have.",
            "page.md, line 18: \"/docs/missing?x=1#y\" names the page missing.md, which docs/guide does not have.",
            "page.md, line 18: \"/docs/tables/nope\" is not a link the website can follow. Link to a page by the name of its file, such as \"tables.md\".",
            "page.md, line 18: \"/Docs/tables\" is not a link the website can follow. Link to a page by the name of its file, such as \"tables.md\".",
            "page.md, line 27: \"missing.md\" is the target of a link by name, which the website does not follow. Put the target in round brackets after the link's text.",
        ], problems);
    }

    /// <summary>The website's rule, tried on these headings with nuxpdf-site's tools/markdown.mjs when it was written.</summary>
    [Theory]
    [InlineData("Fill in a form", "fill-in-a-form")]
    [InlineData("`Flatten()` and **bold** text", "flatten-and-bold-text")]
    [InlineData("C# and .NET 10", "c-and-net-10")]
    [InlineData("What you did / What you get", "what-you-did-what-you-get")]
    [InlineData("A [link](tables.md) in a heading", "a-link-in-a-heading")]
    [InlineData("Größe und Übersicht", "größe-und-übersicht")]
    [InlineData("snake_case and \\*stars\\*", "snake-case-and-stars")]
    [InlineData("!!!", "")]
    public static void AHeadingBecomesTheAnchorTheWebsiteGivesIt(string heading, string anchor) => Assert.Equal(anchor, Slug(heading));

    [Fact]
    public static void AHeadingThatRepeatsAnotherIsNumberedAndTheTitleHasNoAnchor()
    {
        string page = "---\ntitle: T\n---\n\n# T\n\n## Steps\n\n### Steps\n\n## Steps ##\n\n## Main\n\n## !!!\n\n## Section\n";
        Assert.Equal(["main-2", "section", "section-2", "steps", "steps-2", "steps-3"], Anchors(page).Order(StringComparer.Ordinal));
    }
}

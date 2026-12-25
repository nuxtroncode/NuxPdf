using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// The code samples of the guide. A sample is the code between <c>#region Sample: Name</c> and <c>#endregion</c>
/// in a file of samples/Docs. What a page shows is that code with its indentation taken off, under the
/// <c>using</c> lines of its file, so that it can be pasted into a program as it is. A program that needs types of
/// its own has them in a region <c>#region Types: Name</c> after the method: C# has them after the statements.
/// </summary>
internal static partial class GuideSamples
{
    [GeneratedRegex(@"^\s*#region\b\s*(.*?)\s*$")]
    private static partial Regex Region();

    [GeneratedRegex(@"^Sample: ([A-Za-z][A-Za-z0-9]*)$")]
    private static partial Regex SampleRegion();

    [GeneratedRegex(@"^Types: ([A-Za-z][A-Za-z0-9]*)$")]
    private static partial Regex TypesRegion();

    [GeneratedRegex(@"^\s*#endregion\b")]
    private static partial Regex EndRegion();

    [GeneratedRegex(@"^using [A-Za-z_][A-Za-z0-9_.]*;$")]
    private static partial Regex Using();

    /// <summary>The folder that holds the solution file.</summary>
    public static string RepositoryRoot { get; } = FindRoot();

    public static string SamplesFolder => Path.Combine(RepositoryRoot, "samples", "Docs");
    public static string PagesFolder => Path.Combine(RepositoryRoot, "docs", "guide");

    private static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "NuxPdf.slnx"))) return folder.FullName;
        throw new InvalidOperationException("NuxPdf.slnx was not found above " + AppContext.BaseDirectory + ".");
    }

    /// <summary>The samples in one C# file, in the order they appear.</summary>
    /// <exception cref="FormatException">A region is not closed, a sample is empty, and so on.</exception>
    public static List<(string Name, string Code)> Extract(string fileName, string source)
    {
        string[] lines = source.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var usings = lines.Where(line => Using().IsMatch(line)).ToList();
        var samples = new List<(string, string)>();
        string? name = null;
        bool types = false;
        var body = new List<string>();
        int otherRegions = 0;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            var region = Region().Match(line);
            if (region.Success)
            {
                string title = region.Groups[1].Value;
                var sample = SampleRegion().Match(title);
                var typesOf = TypesRegion().Match(title);
                if (name is not null) throw Fail($"line {i + 1}: a region starts inside the sample \"{name}\".");
                if (sample.Success) (name, body, types) = (sample.Groups[1].Value, new List<string>(), false);
                else if (typesOf.Success)
                {
                    (name, body, types) = (typesOf.Groups[1].Value, new List<string>(), true);
                    if (samples.Count == 0 || samples[^1].Item1 != name) throw Fail($"line {i + 1}: the types of \"{name}\" come right after that sample.");
                }
                else if (title.StartsWith("Sample", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Types", StringComparison.OrdinalIgnoreCase))
                    throw Fail($"line {i + 1}: write the region as \"#region Sample: Name\" or \"#region Types: Name\", letters and digits.");
                else otherRegions++;
                continue;
            }
            if (EndRegion().IsMatch(line))
            {
                if (name is not null)
                {
                    if (types) samples[^1] = (name, samples[^1].Item2 + "\n\n" + Finish(name, body, []));
                    else samples.Add((name, Finish(name, body, usings)));
                    name = null;
                }
                else if (otherRegions > 0) otherRegions--;
                else throw Fail($"line {i + 1}: #endregion without a region.");
                continue;
            }
            if (name is not null) body.Add(line.TrimEnd());
        }
        if (name is not null) throw Fail($"the sample \"{name}\" is never closed with #endregion.");
        return samples;

        FormatException Fail(string message) => new(fileName + ": " + message);

        string Finish(string sample, List<string> code, List<string> usingLines)
        {
            while (code.Count > 0 && code[0].Length == 0) code.RemoveAt(0);
            while (code.Count > 0 && code[^1].Length == 0) code.RemoveAt(code.Count - 1);
            if (code.Count == 0) throw Fail($"the sample \"{sample}\" is empty.");
            if (code.Any(line => line.Contains('\t'))) throw Fail($"the sample \"{sample}\" is indented with tabs. Use spaces.");
            int indent = code.Where(line => line.Length > 0).Min(line => line.Length - line.TrimStart(' ').Length);
            var text = new StringBuilder();
            foreach (string line in usingLines) text.Append(line).Append('\n');
            if (usingLines.Count > 0) text.Append('\n');
            text.AppendJoin('\n', code.Select(line => line.Length > 0 ? line[indent..] : line));
            return text.ToString();
        }
    }

    /// <summary>Every sample of samples/Docs by name, with the file it is in.</summary>
    public static SortedDictionary<string, (string File, string Code)> All()
    {
        var all = new SortedDictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (string path in Directory.GetFiles(SamplesFolder, "*.cs").Order(StringComparer.Ordinal))
        {
            string file = Path.GetFileName(path);
            foreach (var (name, code) in Extract(file, File.ReadAllText(path)))
            {
                if (all.TryGetValue(name, out var other)) throw new FormatException($"{file}: the sample \"{name}\" is also in {other.Item1}.");
                all[name] = (file, code);
            }
        }
        return all;
    }
}

/// <summary>One page of the guide: a Markdown file in docs/guide.</summary>
internal sealed partial class GuidePage
{
    [GeneratedRegex(@"^ {0,3}(`{3,})\s*([^\s`]*)\s*([^`]*?)\s*$")]
    private static partial Regex Fence();

    [GeneratedRegex(@"^(sample|output)=([A-Za-z][A-Za-z0-9]*)$")]
    private static partial Regex Mark();

    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*\.md$")]
    private static partial Regex FileName();

    private static readonly string[] CSharpNames = ["csharp", "cs", "c#"];

    public string File { get; }
    public Dictionary<string, string> FrontMatter { get; } = new();
    /// <summary>The code blocks that show a sample: the name, and the code the page has for it.</summary>
    public List<(string Sample, string Code)> Shown => Blocks(SampleKind);
    /// <summary>The blocks that show what a sample prints: the name of the sample, and the text the page has.</summary>
    public List<(string Sample, string Text)> Printed => Blocks(OutputKind);
    /// <summary>What is wrong with the page, other than a sample that differs.</summary>
    public List<string> Problems { get; } = new();
    /// <summary>The headings of the page, with their levels.</summary>
    public List<(int Level, string Text)> Headings { get; } = new();

    public const string SampleKind = "sample", OutputKind = "output";

    private readonly List<string> _lines;
    // Each block that shows a sample or what one prints: which, the name, and its lines as first line and count.
    private readonly List<(string Kind, string Name, int Start, int Count)> _blocks = new();

    private List<(string, string)> Blocks(string kind) => _blocks.Where(block => block.Kind == kind)
        .Select(block => (block.Name, string.Join('\n', _lines.Skip(block.Start).Take(block.Count)))).ToList();

    public GuidePage(string file, string source)
    {
        File = file;
        _lines = source.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
        if (!FileName().IsMatch(file)) Problems.Add("the file name must be lower-case letters, digits and hyphens, ending in .md.");

        int at = 0;
        if (_lines.Count > 0 && _lines[0].Trim() == "---")
        {
            int end = _lines.FindIndex(1, line => line.Trim() == "---");
            if (end < 0) Problems.Add("the front matter is never closed with a line of ---.");
            else
            {
                foreach (string line in _lines.Skip(1).Take(end - 1).Where(line => line.Trim().Length > 0))
                {
                    int colon = line.IndexOf(':');
                    if (colon <= 0) Problems.Add($"the front matter line is not \"key: value\": {line}");
                    else FrontMatter[line[..colon].Trim()] = line[(colon + 1)..].Trim().Trim('"');
                }
                at = end + 1;
            }
        }
        else Problems.Add("the page must start with front matter: title, description and order between two lines of ---.");

        while (at < _lines.Count)
        {
            var fence = Fence().Match(_lines[at]);
            if (!fence.Success)
            {
                // Markdown shows both of these as code, and neither would be checked as a sample.
                if (Regex.IsMatch(_lines[at], @"^\s*~~~"))
                    Problems.Add($"line {at + 1}: write a code block with three backticks, not with ~~~.");
                else if (Regex.IsMatch(_lines[at], @"^( {4}|\t)"))
                    Problems.Add($"line {at + 1}: outside a code block, a line may not start with four spaces or a tab.");
                var heading = Regex.Match(_lines[at], @"^(#{1,6})[ \t]+(.*?)\s*$");
                if (heading.Success) Headings.Add((heading.Groups[1].Length, heading.Groups[2].Value));
                at++;
                continue;
            }
            string marker = fence.Groups[1].Value, language = fence.Groups[2].Value.ToLowerInvariant(), rest = fence.Groups[3].Value;
            int close = _lines.FindIndex(at + 1, line => line.Trim() == marker);
            if (close < 0)
            {
                Problems.Add($"line {at + 1}: the code block is never closed.");
                break;
            }
            var mark = Mark().Match(rest);
            if (mark.Success)
            {
                string kind = mark.Groups[1].Value;
                if (kind == SampleKind && !CSharpNames.Contains(language)) Problems.Add($"line {at + 1}: a block that shows a sample must be marked csharp.");
                if (kind == OutputKind && language != "text") Problems.Add($"line {at + 1}: a block that shows what a sample prints must be marked text.");
                _blocks.Add((kind, mark.Groups[2].Value, at + 1, close - at - 1));
            }
            else if (rest.Length > 0) Problems.Add($"line {at + 1}: after the language, a code block may only say sample=Name or output=Name.");
            else if (CSharpNames.Contains(language))
                Problems.Add($"line {at + 1}: C# code on a page must be a tested sample. Write the block as ```csharp sample=Name.");
            at = close + 1;
        }
    }

    /// <summary>
    /// The text of the page with each block holding the code given for its sample, or the text given for what
    /// its sample prints. A block whose name is not given stays as it is.
    /// </summary>
    public string With(IReadOnlyDictionary<string, string> code, IReadOnlyDictionary<string, string> printed, string lineEnd)
    {
        var lines = new List<string>(_lines);
        for (int i = _blocks.Count - 1; i >= 0; i--)
        {
            var block = _blocks[i];
            if (!(block.Kind == SampleKind ? code : printed).TryGetValue(block.Name, out string? text)) continue;
            lines.RemoveRange(block.Start, block.Count);
            lines.InsertRange(block.Start, text.Split('\n'));
        }
        return string.Join(lineEnd, lines);
    }
}

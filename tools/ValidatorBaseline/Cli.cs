using System.Text;

namespace NuxPdf.Tools.ValidatorBaseline;

/// <summary>The command line of the tool, kept apart from <c>Program.cs</c> so tests can run it.</summary>
public static class Cli
{
    public const string Usage =
        "Usage: ValidatorBaseline --baseline <file.json> [--samples <folder>] [--proposed <file.json>] [--summary <file.md>] <report.xml>...";

    /// <returns>0: nothing got worse. 1: something got worse. 2: bad arguments or unreadable input.</returns>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        string? baselinePath = null, samplesPath = null, proposedPath = null, summaryPath = null;
        var reports = new List<string>();

        var badArguments = false;
        for (var i = 0; i < args.Length; i++)
        {
            var hasValue = i + 1 < args.Length;
            switch (args[i])
            {
                case "--baseline" when hasValue: baselinePath = args[++i]; break;
                case "--samples" when hasValue: samplesPath = args[++i]; break;
                case "--proposed" when hasValue: proposedPath = args[++i]; break;
                case "--summary" when hasValue: summaryPath = args[++i]; break;
                case var option when option.StartsWith("--", StringComparison.Ordinal): badArguments = true; break;
                default: reports.Add(args[i]); break;
            }
        }

        if (badArguments || baselinePath is null || reports.Count == 0)
        {
            error.WriteLine(Usage);
            return 2;
        }

        Baseline baseline;
        List<string>? generated = null;
        var current = new Dictionary<string, FileResult>(StringComparer.Ordinal);
        try
        {
            baseline = Baseline.Parse(File.ReadAllText(baselinePath));
            foreach (var path in reports)
                foreach (var (file, result) in VeraPdfReport.Parse(File.ReadAllText(path)))
                    if (!current.TryAdd(file, result))
                        throw new FormatException($"'{file}' appears in more than one report.");

            if (samplesPath is not null)
            {
                generated = Directory.EnumerateFiles(samplesPath, "*.pdf").Select(p => Path.GetFileName(p)).ToList();
                if (generated.Count == 0) throw new FormatException($"'{samplesPath}' contains no PDF files.");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException
                                      or System.Xml.XmlException or System.Text.Json.JsonException)
        {
            error.WriteLine($"Could not read the input: {e.Message}");
            return 2;
        }

        var comparison = BaselineComparer.Compare(baseline, current, generated);

        var text = new StringBuilder();
        text.AppendLine($"## {baseline.Validator}, {baseline.Profile}");
        text.AppendLine();
        text.AppendLine("| File | Result | Failed rules |");
        text.AppendLine("|---|---|---|");
        foreach (var (file, result) in current.OrderBy(p => p.Key, StringComparer.Ordinal))
            text.AppendLine($"| {Cell(file)} | {result.Status} | {(result.FailedRules.Count == 0 ? "" : Cell(string.Join(", ", result.FailedRules.Keys)))} |");
        text.AppendLine();
        Section(text, "Worse than the baseline (fails the build)", comparison.Regressions);
        Section(text, "Better than the baseline (update the baseline to keep the gain)", comparison.Improvements);
        Section(text, "Notes", comparison.Notes);
        if (!comparison.IsWorse) text.AppendLine("No file is worse than the baseline.");

        output.Write(text);
        if (summaryPath is not null) File.AppendAllText(summaryPath, text.ToString());
        if (proposedPath is not null) File.WriteAllText(proposedPath, BaselineComparer.Propose(baseline, current).ToJson());

        return comparison.IsWorse ? 1 : 0;
    }

    private static string Cell(string value) => value.Replace("|", "\\|");

    private static void Section(StringBuilder text, string title, List<string> lines)
    {
        if (lines.Count == 0) return;
        text.AppendLine($"**{title}**");
        text.AppendLine();
        foreach (var line in lines) text.AppendLine($"- {line}");
        text.AppendLine();
    }
}

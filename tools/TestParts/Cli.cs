using System.Diagnostics;
using System.Text.Json;

namespace NuxPdf.Tools.TestParts;

/// <summary>Lists, checks and runs the parts. See Program.cs.</summary>
public static class Cli
{
    private static readonly string TestsAsBuilt = Path.Combine("tests", "NuxPdf.Tests", "bin", "Release", "net10.0", "NuxPdf.Tests.dll");

    public static int Run(string[] args, TextWriter output)
    {
        if (args is ["check"]) return Told(Parts.Faults(Parts.All, filter => List(TestsAsBuilt, filter)), output) ? 0 : 1;
        if (args is not ["run", var name] || Parts.All.FirstOrDefault(part => part.Name == name) is not { } wanted)
        {
            output.WriteLine("Usage: TestParts check | TestParts run <" + string.Join("|", Parts.All.Select(part => part.Name)) + ">");
            return 2;
        }

        // First of all: is every test in one of the parts? Each job asks, so no part can run while another misses a test.
        if (!Told(Parts.Faults(Parts.All, filter => List(TestsAsBuilt, filter)), output)) return 1;

        string[] chosen = [.. Parts.Filter(wanted, Parts.All)];
        var expected = List(TestsAsBuilt, chosen);
        string report = Path.Combine(Path.GetTempPath(), $"nuxpdf-test-part-{Guid.NewGuid():N}.xml");
        try
        {
            output.WriteLine($"Running the part '{name}': {expected.Count} test methods.");
            output.Flush();
            using var run = Start(TestsAsBuilt, [.. chosen, "-noLogo", "-longRunning", "300", "-result-xml", report], redirect: false);
            run.WaitForExit();
            var verdict = Verdict.Of(run.ExitCode, File.Exists(report) ? File.ReadAllText(report) : null, expected);
            // On a developer's machine a test that is too slow fails, as it does without this tool.
            return Tell(name, verdict, onGitHub: Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true", output, Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY"));
        }
        finally { File.Delete(report); }
    }

    /// <summary>Says what came of the run, as annotations of GitHub, and gives the exit code.</summary>
    public static int Tell(string part, Verdict verdict, bool onGitHub, TextWriter output, string? summary)
    {
        foreach (var failure in verdict.Errors) output.WriteLine(Annotation("error", failure.Test, failure.Message));
        foreach (var failure in verdict.TooSlow) output.WriteLine(Annotation(onGitHub ? "warning" : "error", "Too slow: " + failure.Test, failure.Message));
        bool passed = verdict.Errors.Count == 0 && (onGitHub || verdict.TooSlow.Count == 0);
        output.WriteLine($"The part '{part}' {(passed ? "passed" : "FAILED")}: {verdict.Tests} tests, {verdict.Errors.Count} errors, {verdict.TooSlow.Count} too slow.");
        if (verdict.TooSlow.Count > 0 && !string.IsNullOrEmpty(summary))
            File.AppendAllText(summary, $"### Too slow on this machine ({part})\n\nLook at these before the next group of merges.\n\n"
                + string.Concat(verdict.TooSlow.Select(failure => $"- `{failure.Test}`: {failure.Message.ReplaceLineEndings(" ")}\n")) + "\n");
        return passed ? 0 : 1;
    }

    /// <summary>A line that GitHub shows on the page of the run and at the pull request.</summary>
    public static string Annotation(string kind, string title, string message)
    {
        static string Escaped(string text) => text.Replace("%", "%25").Replace("\r", "%0D").Replace("\n", "%0A");
        return $"::{kind} title={Escaped(title).Replace(":", "%3A").Replace(",", "%2C")}::{Escaped(title + ": " + message)}";
    }

    private static bool Told(List<string> faults, TextWriter output)
    {
        foreach (string fault in faults.Take(10)) output.WriteLine(Annotation("error", "The parts of the tests", fault + " See tools/TestParts/Parts.cs."));
        if (faults.Count > 10) output.WriteLine($"And {faults.Count - 10} more.");
        if (faults.Count == 0) output.WriteLine($"Every test is in exactly one of the parts {string.Join(", ", Parts.All.Select(part => part.Name))}.");
        return faults.Count == 0;
    }

    /// <summary>The tests xUnit lists with a filter, each as class and method.</summary>
    public static IReadOnlyCollection<string> List(string tests, IEnumerable<string> filter)
    {
        using var list = Start(tests, [.. filter, "-noColor", "-list", "methods/json"], redirect: true);
        string text = list.StandardOutput.ReadToEnd();
        list.WaitForExit();
        if (list.ExitCode != 0) throw new InvalidOperationException($"xUnit could not list the tests (exit code {list.ExitCode}): {text}");
        return JsonSerializer.Deserialize<string[]>(text)!.ToHashSet();
    }

    private static Process Start(string tests, IEnumerable<string> arguments, bool redirect)
    {
        if (!File.Exists(tests)) throw new FileNotFoundException($"There is no {tests}. Build first: dotnet build -c Release. Run this from the root of the repository.");
        return Process.Start(new ProcessStartInfo("dotnet", [tests, .. arguments]) { RedirectStandardOutput = redirect, UseShellExecute = false })!;
    }
}

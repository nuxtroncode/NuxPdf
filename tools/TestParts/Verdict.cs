using System.Xml.Linq;

namespace NuxPdf.Tools.TestParts;

/// <summary>A test that failed, with the message it failed with.</summary>
public sealed record Failure(string Test, string Message);

/// <summary>What came of running a part.</summary>
/// <param name="Tests">How many tests ran, each row of a theory counted.</param>
/// <param name="Errors">What fails the part.</param>
/// <param name="TooSlow">The tests that failed because something took too long, and for no other reason.</param>
public sealed record Verdict(int Tests, IReadOnlyList<Failure> Errors, IReadOnlyList<Failure> TooSlow)
{
    /// <summary>The exception of <c>TestSupport.InTime</c> in the tests.</summary>
    public const string TooSlowException = "TooSlowException";

    // The exit codes of xUnit's runner.
    private const int Passed = 0, SomeFailed = 1;

    /// <summary>
    /// Judges a run by its exit code and its report. Only a run that came to its end can have tests that were merely too
    /// slow: xUnit writes the report at the end, so a crash leaves none, or half of one.
    /// </summary>
    /// <param name="exitCode">The exit code of xUnit's runner.</param>
    /// <param name="report">The report in xUnit's own XML format; null when there is none.</param>
    /// <param name="expected">The tests of the part, as class and method. Each has to be in the report.</param>
    public static Verdict Of(int exitCode, string? report, IReadOnlyCollection<string> expected)
    {
        var errors = new List<Failure>();
        var slow = new List<Failure>();
        void Error(string message) => errors.Add(new("The run of the tests", message));

        if (string.IsNullOrWhiteSpace(report))
        {
            Error($"There is no report: the tests did not come to their end (exit code {exitCode}).");
            return new(0, errors, slow);
        }
        XElement root;
        try { root = XDocument.Parse(report).Root!; }
        catch (System.Xml.XmlException e)
        {
            Error($"The report cannot be read, so the tests did not come to their end (exit code {exitCode}): {e.Message}");
            return new(0, errors, slow);
        }

        var tests = root.Descendants("test").ToList();
        var ran = tests.Where(test => (string?)test.Attribute("result") != "NotRun").ToList();
        foreach (var test in tests.Where(test => (string?)test.Attribute("result") == "Fail"))
        {
            var failure = test.Element("failure");
            var told = new Failure((string?)test.Attribute("name") ?? "a test without a name", (failure?.Element("message")?.Value ?? "no message").Trim());
            ((string?)failure?.Attribute("exception-type") == TooSlowException ? slow : errors).Add(told);
        }
        // What fails outside of a test: a fixture, the cleaning up of a class.
        foreach (var error in root.Descendants("error"))
            errors.Add(new((string?)error.Attribute("name") ?? (string?)error.Attribute("type") ?? "xUnit", (error.Descendants("message").FirstOrDefault()?.Value ?? "no message").Trim()));

        // The report has to agree with itself and with the exit code, or nothing in it is believed.
        int counted = root.Elements("assembly").Sum(assembly => (int?)assembly.Attribute("failed") ?? 0);
        int failed = tests.Count(test => (string?)test.Attribute("result") == "Fail");
        if (counted != failed) Error($"The report counts {counted} failed tests and names {failed}.");
        bool anyFailed = failed > 0 || errors.Count > 0;
        if (exitCode != (anyFailed ? SomeFailed : Passed)) Error($"The exit code is {exitCode}, which is not that of a run in which {(anyFailed ? "a test failed" : "no test failed")}.");
        if (ran.Count == 0) Error("No test ran.");
        var seen = ran.Select(test => $"{(string?)test.Attribute("type")}.{(string?)test.Attribute("method")}").ToHashSet();
        var missing = expected.Where(test => !seen.Contains(test)).ToList();
        if (missing.Count > 0) Error($"{missing.Count} tests of this part did not run: {string.Join(", ", missing.Take(10))}{(missing.Count > 10 ? ", ..." : "")}");
        return new(ran.Count, errors, slow);
    }
}

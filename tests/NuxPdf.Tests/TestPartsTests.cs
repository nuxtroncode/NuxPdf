using NuxPdf.Tools.TestParts;
using Xunit;
using Xunit.Sdk;

/// <summary>
/// The parts the tests are divided into for CI (tools/TestParts): each test is in exactly one, and only a test that was
/// too slow, in a run that came to its end, is a warning and not a failure.
/// </summary>
public static class TestPartsTests
{
    [Fact]
    public static void TheTestsRunWithTheBuildThatIsForTheirOwnFramework()
    {
        static string BuiltFor(System.Reflection.Assembly assembly) =>
            assembly.GetCustomAttributes(false).OfType<System.Runtime.Versioning.TargetFrameworkAttribute>().Single().FrameworkName;
        string framework = BuiltFor(typeof(TestPartsTests).Assembly);
        Assert.Contains(framework, Cli.Frameworks.Select(name => ".NETCoreApp,Version=v" + name["net".Length..]));
        Assert.Equal(framework, BuiltFor(typeof(NuxPdf.PdfDocument).Assembly));
        // On a developer's machine without .NET 10, the tests of its build run on .NET 11 (Directory.Build.props). CI has both.
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") Assert.EndsWith($"=v{Environment.Version.Major}.0", framework);
    }

    [Fact]
    public static void EveryTestIsInExactlyOnePart() =>
        Assert.Equal("", string.Join("\n", Parts.Faults(Parts.All, filter => Cli.List(typeof(TestPartsTests).Assembly.Location, filter))));

    // ---- a division that is wrong --------------------------------------------------------------------------------

    /// <summary>Three classes, and a filter that does what xUnit's does with -class and -class-.</summary>
    private static IReadOnlyCollection<string> List(IEnumerable<string> filter)
    {
        string[] tests = ["ATests.One", "ATests.Two", "BTests.One", "CTests.One"], arguments = [.. filter];
        static bool Matches(string test, string pattern) => pattern.EndsWith('*') ? test.StartsWith(pattern[..^1], StringComparison.Ordinal) : test.StartsWith(pattern + ".", StringComparison.Ordinal);
        var pairs = arguments.Chunk(2).ToList();
        var only = pairs.Where(pair => pair[0] == "-class").ToList();
        return [.. tests.Where(test => (only.Count == 0 || only.Any(pair => Matches(test, pair[1]))) && !pairs.Any(pair => pair[0] == "-class-" && Matches(test, pair[1])))];
    }

    private static string Faults(params Part[] parts) => string.Join(" ", Parts.Faults(parts, List));

    [Fact]
    public static void ANewClassIsInTheRestWithoutAnyChange() => Assert.Equal("", Faults(new("a", "ATests"), new("rest")));

    [Fact]
    public static void AClassInNoPartIsFound() =>
        Assert.Equal("Exactly one part has to be the rest: the classes that no other part names. CTests.One is in no part.", Faults(new("a", "ATests"), new Part("b", "BTests")));

    [Fact]
    public static void AClassInTwoPartsIsFound() =>
        Assert.Equal("BTests.One is in two parts, 'a' and 'b'.", Faults(new("a", "ATests", "BTests"), new("b", "BTests"), new("rest")));

    [Fact]
    public static void APartWithoutTestsAndAClassThatWasRenamedAreFound()
    {
        Assert.Equal("The part 'old' has no tests. No test class matches 'OldTests' of the part 'old'. Was it renamed? Its tests now run in the rest.", Faults(new("old", "OldTests"), new("rest")));
        Assert.Equal("No test class matches 'OldTests' of the part 'a'. Was it renamed? Its tests now run in the rest.", Faults(new("a", "ATests", "OldTests"), new("rest")));
        Assert.Equal("The part 'rest' has no tests.", Faults(new("a", "ATests", "BTests", "C*"), new("rest")));
    }

    // ---- what came of a run -------------------------------------------------------------------------------------

    private static string Report(string tests, int failed, string errors = "") =>
        $"<assemblies><assembly failed=\"{failed}\">{(errors == "" ? "" : $"<errors>{errors}</errors>")}<collection>{tests}</collection></assembly></assemblies>";

    private static string Test(string method, string? exception = null, string message = "m") =>
        $"<test name=\"A.{method}\" type=\"A\" method=\"{method}\" result=\"{(exception is null ? "Pass" : "Fail")}\">{(exception is null ? "" : $"<failure exception-type=\"{exception}\"><message>{message}</message></failure>")}</test>";

    private static string Told(Verdict verdict) =>
        $"{verdict.Tests} tests; " + string.Join(", ", verdict.Errors.Select(failure => $"error {failure.Test}: {failure.Message}").Concat(verdict.TooSlow.Select(failure => $"slow {failure.Test}: {failure.Message}")));

    private static int ExitCode(Verdict verdict, bool onGitHub) => Cli.Tell("p", verdict, onGitHub, TextWriter.Null, null);

    [Fact]
    public static void ATestThatIsTooSlowIsAWarningOnGitHubAndAFailureElsewhere()
    {
        var verdict = Verdict.Of(1, Report(Test("One") + Test("Two", nameof(TooSlowException), "2 s"), 1), ["A.One", "A.Two"]);
        Assert.Equal("2 tests; slow A.Two: 2 s", Told(verdict));
        var output = new StringWriter();
        Assert.Equal(0, Cli.Tell("p", verdict, onGitHub: true, output, null));
        Assert.StartsWith("::warning title=Too slow%3A A.Two::Too slow: A.Two: 2 s", output.ToString());
        Assert.Equal(1, ExitCode(verdict, onGitHub: false));
        // The exception that InTime throws is the one that is looked for, and True throws another.
        Assert.Equal(Verdict.TooSlowException, Assert.ThrowsAny<Exception>(() => TestSupport.InTime(false, "slow")).GetType().FullName);
        Assert.NotEqual(Verdict.TooSlowException, Assert.ThrowsAny<Exception>(() => TestSupport.True(false, "wrong")).GetType().FullName);
    }

    [Fact]
    public static void AnyOtherFailureFailsThePartAlsoBesideOneThatIsTooSlow()
    {
        var verdict = Verdict.Of(1, Report(Test("One", "System.Exception", "wrong") + Test("Two", nameof(TooSlowException)), 2), ["A.One", "A.Two"]);
        Assert.Equal("2 tests; error A.One: wrong, slow A.Two: m", Told(verdict));
        Assert.Equal(1, ExitCode(verdict, onGitHub: true));
        // A test that was too slow and then failed to clean up has two exceptions, and xUnit names both.
        Assert.Equal("1 tests; error A.One: m", Told(Verdict.Of(1, Report(Test("One", "System.AggregateException"), 1), ["A.One"])));
        Assert.Equal("1 tests; error F: gone", Told(Verdict.Of(1, Report(Test("One"), 0, "<error type=\"test-class-cleanup\" name=\"F\"><failure><message>gone</message></failure></error>"), ["A.One"])));
    }

    [Theory]
    [InlineData(139, null)]          // it crashed before there was a report
    [InlineData(134, "<assemblies><assembly failed=\"1\"><collection>")]   // or in the middle of it
    [InlineData(134, "whole")]       // or after it
    [InlineData(0, "whole")]         // a run with a failed test that says it is fine
    public static void ARunThatCrashedIsNeverMerelySlow(int exitCode, string? report)
    {
        var verdict = Verdict.Of(exitCode, report == "whole" ? Report(Test("One", nameof(TooSlowException)), 1) : report, ["A.One"]);
        Assert.NotEmpty(verdict.Errors);
        Assert.Equal(1, ExitCode(verdict, onGitHub: true));
    }

    [Fact]
    public static void APartThatDoesNotRunAllItsTestsFails()
    {
        Assert.Equal("0 tests; error The run of the tests: No test ran.", Told(Verdict.Of(0, Report("", 0), [])));
        Assert.Equal("1 tests; error The run of the tests: 1 tests of this part did not run: A.Two", Told(Verdict.Of(0, Report(Test("One"), 0), ["A.One", "A.Two"])));
        Assert.Equal("1 tests; error The run of the tests: The report counts 2 failed tests and names 1.", Told(Verdict.Of(1, Report(Test("One", nameof(TooSlowException)), 2), ["A.One"])).Replace(", slow A.One: m", ""));
    }

    [Fact]
    public static void AnAnnotationIsOneLineWhateverTheMessageHolds() =>
        Assert.Equal("::error title=A.B(x%3A 1%2C y%3A 2)::A.B(x: 1, y: 2): 100%25%0D%0Aof it", Cli.Annotation("error", "A.B(x: 1, y: 2)", "100%\r\nof it"));
}

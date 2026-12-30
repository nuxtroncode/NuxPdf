using NuxPdf.Tools.TestParts;
using Xunit;

/// <summary>
/// How much of a long test a run does. The tests that lay out random documents take about four fifths of the
/// suite's time, and what they check does not depend on the system. A run that sets
/// <c>NUXPDF_QUICK_RUN</c> to 1 lays out an eighth of the documents: the run of a pull request, which is
/// there for clean machines and the independent checkers. They run in full everywhere else: on a developer's
/// machine, and on both systems after a merge. A release rests on that run (tools/ci-passed.sh).
/// The workflow sets the variable; docs/working-agreement.md, "CI", says why. The longest of these tests are
/// divided over the cores, in a full run and in a quick one: see <see cref="SharedDocuments{T}"/>.
/// </summary>
internal static class LongRun
{
    public const string QuickVariable = "NUXPDF_QUICK_RUN";

    /// <summary>True for a run that does a part of each long test.</summary>
    public static bool Quick { get; } = IsQuick(Environment.GetEnvironmentVariable(QuickVariable));

    /// <summary>The number of cases this run does: all of them, or the first eighth and never fewer than two.</summary>
    public static int Cases(int full) => Cases(full, Quick);

    internal static bool IsQuick(string? value) => value?.Trim() is "1" or "true";

    internal static int Cases(int full, bool quick) => quick ? Math.Min(full, Math.Max(2, full / 8)) : full;
}

public static class LongRunTests
{
    [Fact]
    public static void AQuickRunDoesTheFirstEighthAndNeverFewerThanTwo()
    {
        Assert.Equal(15, LongRun.Cases(120, quick: true));
        Assert.Equal(3, LongRun.Cases(24, quick: true));
        Assert.Equal(2, LongRun.Cases(12, quick: true));
        Assert.Equal(2, LongRun.Cases(2, quick: true));
        Assert.Equal(1, LongRun.Cases(1, quick: true));
        Assert.Equal(0, LongRun.Cases(0, quick: true));
    }

    [Fact]
    public static void AFullRunDoesEveryCase()
    {
        foreach (int full in new[] { 0, 1, 2, 12, 24, 120 }) Assert.Equal(full, LongRun.Cases(full, quick: false));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("no", false)]
    [InlineData("1", true)]
    [InlineData(" 1 ", true)]
    [InlineData("true", true)]
    public static void OnlyOneOrTrueAsksForAQuickRun(string? value, bool quick) => Assert.Equal(quick, LongRun.IsQuick(value));

    [Fact]
    public static void ARunWithoutTheVariableIsAFullRun()
    {
        Assert.Equal(LongRun.IsQuick(Environment.GetEnvironmentVariable(LongRun.QuickVariable)), LongRun.Quick);
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(LongRun.QuickVariable))) Assert.Equal(120, LongRun.Cases(120));
    }

    [Fact]
    public static void AReleaseIsBuiltOnlyAfterTheFullRunOfMainSucceededOnItsCommit()
    {
        // A release runs no tests of its own. It asks for the run of main, which TheRunOfAMergeIsNeverQuick sees to, and
        // builds nothing before the answer. tools/test-ci-passed.sh tests what the script takes for an answer.
        string release = Workflow("release.yml");
        string tested = release[release.IndexOf("\n  tested:\n", StringComparison.Ordinal)..release.IndexOf("\n  build:\n", StringComparison.Ordinal)];
        string build = release[release.IndexOf("\n  build:\n", StringComparison.Ordinal)..release.IndexOf("\n  attest:\n", StringComparison.Ordinal)];
        Assert.Contains("  RELEASE_BRANCH: main\n", release);
        Assert.Contains("    permissions:\n      contents: read # for the checkout\n      actions: read # to ask what became of the run\n    steps:\n", tested);
        Assert.Contains("          if ! tools/ci-passed.sh \"$GITHUB_SHA\" \"$RELEASE_BRANCH\" \"$GITHUB_REPOSITORY\" 2> \"$RUNNER_TEMP/refused\"; then\n", tested);
        Assert.Contains("            exit 1\n          fi\n", tested);
        Assert.DoesNotContain(" if:", tested);
        Assert.Contains("    needs: [version, tested]\n", build);
        Assert.Contains("    uses: ./.github/workflows/ci.yml\n    with:\n      version: ${{ needs.version.outputs.version }}\n", build);
        Assert.DoesNotContain(" if:", build);
        Assert.DoesNotContain("continue-on-error", release);
    }

    [Fact]
    public static void TheRunOfAMergeIsNeverQuick()
    {
        // The run of the pull request was a quick one, so this is the full run on clean machines.
        Assert.SkipUnless(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true", "This is not GitHub Actions.");
        bool merge = Environment.GetEnvironmentVariable("GITHUB_EVENT_NAME") == "push"
            && Environment.GetEnvironmentVariable("GITHUB_REF") == "refs/heads/main";
        Assert.SkipUnless(merge, "This run is not the run of a merge.");
        Assert.False(LongRun.Quick, $"{LongRun.QuickVariable} is set in the run of a merge, which must be a full one.");
    }

    [Fact]
    public static void TheWorkflowSetsTheVariableOnlyForAPullRequestAndARunByHand()
    {
        // The two tests above see only the run they are in. This one reads the line of the workflow that sets the
        // variable, so that a change which makes the run of a merge or a run by hand that asks
        // for every document quick fails in the pull request that makes it.
        Assert.Equal(LongRun.QuickVariable + ": ${{ (github.event_name == 'pull_request' || (github.event_name == 'workflow_dispatch' && !inputs.full)) && '1' || '' }}", LineOfTheWorkflow(LongRun.QuickVariable + ":"));
    }

    [Fact]
    public static void TheWorkflowRunsOnBothSystemsUnlessItIsStartedByHand()
    {
        // A run started by hand: Windows. Anything else, which is a pull request and a push to main: both. The one
        // job of a release is on Linux. No run sees more than its own systems, so a change to these two lines shows here first.
        const string expected = "os: ${{ fromJSON(github.event_name == 'workflow_dispatch' && '[\"windows-latest\"]' || '[\"ubuntu-latest\", \"windows-latest\"]') }}";
        Assert.Equal(expected, LineOfTheWorkflow("os:"));
        string workflow = Workflow();
        Assert.Contains("    runs-on: ${{ matrix.os }}\n", workflow);
    }

    [Fact]
    public static void TheWorkflowRunsEachPartOfTheTestsOnceOnEachSystemAndAllOfThemHaveToPass()
    {
        // tools/TestParts sees to it that each test is in one part, and this that each part is run: the parts of
        // the workflow are those of Parts.cs, and the job of the packages, which Windows is without. Only a release, which
        // alone has a version, runs that job and no other.
        string parts = string.Join(", ", Parts.All.Select(part => $"\"{part.Name}\""));
        Assert.Equal("part: ${{ fromJSON(inputs.version && '[\"packages\"]' || '[" + parts + ", \"packages\"]') }}", LineOfTheWorkflow("part: ${{"));
        string workflow = Workflow();
        Assert.Contains("        exclude:\n          # The packages are made and checked once, where the independent checkers are.\n          - os: windows-latest\n            part: packages\n", workflow);
        Assert.Contains("      - name: Tests\n        if: matrix.part != 'packages'\n", workflow);
        Assert.EndsWith(" -- run ${{ matrix.part }} ${{ matrix.framework }}", LineOfTheWorkflow("run: dotnet run --project tools/TestParts"));
        // One job says whether all of them passed. It runs whatever became of them, and a part that was skipped or
        // cancelled has not passed. No step and no part is allowed to fail unseen.
        Assert.Equal("name: All checks${{ github.event_name == 'workflow_dispatch' && ' on Windows' || '' }}", LineOfTheWorkflow("name: All checks"));
        Assert.Contains("    if: always()\n    needs: [build, aot]\n", workflow);
        Assert.Equal("RESULT: ${{ needs.build.result }}", LineOfTheWorkflow("RESULT:"));
        Assert.Equal("AOT: ${{ (github.event_name == 'workflow_dispatch' || inputs.version) && 'success' || needs.aot.result }}", LineOfTheWorkflow("AOT:"));
        Assert.Equal("if [ \"$RESULT\" != \"success\" ] || [ \"$AOT\" != \"success\" ]; then", LineOfTheWorkflow("if [ \"$RESULT\""));
        Assert.DoesNotContain("continue-on-error", workflow);
        // One job makes the package that a release publishes.
        Assert.Equal("name: nuget-package", LineOfTheWorkflow("name: nuget-package"));
        Assert.Contains("      - name: Upload package\n        if: matrix.part == 'packages'\n", workflow);
    }

    [Fact]
    public static void TheWorkflowTestsBothBuildsAndLeavesPartsOutOnlyInAPullRequest()
    {
        // The build for .NET 10 is left out nowhere. That for .NET 11 is made and packed in the job of the packages, so
        // its tests leave that one out; a pull request runs only guide and rest, on Linux, and every other run all parts.
        const string inAPullRequest = "framework: ${{ github.event_name == 'pull_request' && 'net11.0' || 'none' }}\n";
        string workflow = Workflow();
        // The second such line, and the second variable, are of the job that compiles with Native AOT: both builds too, in every run but one by hand and a release.
        string both = $"framework: [{string.Join(", ", Cli.Frameworks)}]", aot = workflow[workflow.IndexOf("\n  aot:\n", StringComparison.Ordinal)..workflow.IndexOf("\n  all:\n", StringComparison.Ordinal)];
        Assert.Equal([both, both], LinesOfTheWorkflow("framework: ["));
        Assert.Contains("    if: github.event_name != 'workflow_dispatch' && !inputs.version\n", aot);
        Assert.Contains("        " + both + "\n", aot);
        Assert.Contains("      TestFramework: ${{ matrix.framework }}\n", aot);
        int from = workflow.IndexOf("        exclude:\n", StringComparison.Ordinal), to = workflow.IndexOf("    runs-on: ${{ matrix.os }}\n", StringComparison.Ordinal);
        string excluded = string.Concat(workflow[from..to].Split('\n').Where(line => !line.TrimStart().StartsWith('#')).Select(line => line.Trim() + "\n"));
        Assert.Equal("exclude:\n- os: windows-latest\npart: packages\n- part: packages\nframework: net11.0\n"
            + "- os: windows-latest\n" + inAPullRequest + "- part: random\n" + inAPullRequest + "- part: files\n" + inAPullRequest + "\n", excluded);
        Assert.Equal(["TestFramework: ${{ matrix.framework }}", "TestFramework: ${{ matrix.framework }}"], LinesOfTheWorkflow("TestFramework:"));
    }

    [Fact]
    public static void TheseTestsRunInTheJobOfTheRandomDocuments()
    {
        // The tests above that look at the run they are in belong where a quick run and a full one differ.
        Assert.Contains(nameof(LongRunTests), Parts.All.Single(part => part.Name == "random").Classes);
    }

    /// <summary>The one line of ci.yml that starts with this, without the space around it.</summary>
    private static string LineOfTheWorkflow(string start) => Assert.Single(LinesOfTheWorkflow(start));

    private static List<string> LinesOfTheWorkflow(string start) =>
        [.. Workflow().Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith(start, StringComparison.Ordinal))];

    private static string Workflow(string file = "ci.yml") => File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, ".github", "workflows", file)).ReplaceLineEndings("\n");
}

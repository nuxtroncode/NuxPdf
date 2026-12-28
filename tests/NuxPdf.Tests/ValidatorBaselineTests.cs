using NuxPdf.Tools.ValidatorBaseline;
using Xunit;

/// <summary>Tests for the tool that compares validator reports with the checked-in baseline.</summary>
public static class ValidatorBaselineTests
{
    private static FileResult Failing(params (string Rule, int Checks)[] rules)
    {
        var result = new FileResult { Status = FileStatus.NotCompliant };
        foreach (var (rule, checks) in rules) result.FailedRules[rule] = checks;
        return result;
    }

    private static Baseline BaselineOf(params (string File, FileResult Result)[] files)
    {
        var baseline = new Baseline { Validator = "veraPDF 1.30.4", Profile = "PDF/UA-1" };
        foreach (var (file, result) in files) baseline.Files[file] = result;
        return baseline;
    }

    private static Dictionary<string, FileResult> Current(params (string File, FileResult Result)[] files) =>
        files.ToDictionary(f => f.File, f => f.Result);

    [Fact]
    public static void IdenticalResultsAreNotWorse()
    {
        var baseline = BaselineOf(("a.pdf", Failing(("7.1-3", 2))), ("b.pdf", new FileResult()));
        var comparison = BaselineComparer.Compare(baseline, Current(("a.pdf", Failing(("7.1-3", 2))), ("b.pdf", new FileResult())));

        Assert.False(comparison.IsWorse);
        Assert.Empty(comparison.Improvements);
        Assert.Empty(comparison.Notes);
    }

    [Fact]
    public static void ANewlyFailingRuleIsWorse()
    {
        var baseline = BaselineOf(("a.pdf", Failing(("7.1-3", 2))));
        var comparison = BaselineComparer.Compare(baseline, Current(("a.pdf", Failing(("7.1-3", 2), ("7.21.4.1-1", 1)))));

        Assert.True(comparison.IsWorse);
        Assert.Contains("7.21.4.1-1", Assert.Single(comparison.Regressions));
    }

    [Fact]
    public static void ACompliantFileThatStartsFailingIsWorse()
    {
        var baseline = BaselineOf(("a.pdf", new FileResult()));
        var comparison = BaselineComparer.Compare(baseline, Current(("a.pdf", Failing(("7.1-3", 1)))));

        Assert.True(comparison.IsWorse);
        Assert.Contains(comparison.Regressions, r => r.Contains("was compliant, now not-compliant"));
    }

    [Fact]
    public static void AFileTheValidatorCanNoLongerReadIsWorse()
    {
        var baseline = BaselineOf(("a.pdf", Failing(("7.1-3", 1))));
        var broken = new FileResult { Status = FileStatus.Error, Error = "could not parse" };
        var comparison = BaselineComparer.Compare(baseline, Current(("a.pdf", broken)));

        Assert.True(comparison.IsWorse);
        Assert.Contains(comparison.Regressions, r => r.Contains("could not parse"));
    }

    [Fact]
    public static void MoreFailedChecksUnderAnExistingRuleIsOnlyANote()
    {
        var baseline = BaselineOf(("a.pdf", Failing(("7.1-3", 2))));
        var comparison = BaselineComparer.Compare(baseline, Current(("a.pdf", Failing(("7.1-3", 9)))));

        Assert.False(comparison.IsWorse);
        Assert.Contains("2 -> 9", Assert.Single(comparison.Notes));
    }

    [Fact]
    public static void AFixedRuleAndAFixedFileAreImprovements()
    {
        var baseline = BaselineOf(("a.pdf", Failing(("7.1-3", 2), ("7.2-1", 1))), ("b.pdf", Failing(("7.1-3", 1))));
        var comparison = BaselineComparer.Compare(baseline, Current(("a.pdf", Failing(("7.1-3", 2))), ("b.pdf", new FileResult())));

        Assert.False(comparison.IsWorse);
        Assert.Contains(comparison.Improvements, i => i.StartsWith("a.pdf: rule 7.2-1 no longer fails"));
        Assert.Contains(comparison.Improvements, i => i.StartsWith("b.pdf: was not-compliant, now compliant"));
    }

    [Fact]
    public static void AMissingFileIsWorse()
    {
        var baseline = BaselineOf(("a.pdf", new FileResult()), ("b.pdf", new FileResult()));
        var comparison = BaselineComparer.Compare(baseline, Current(("a.pdf", new FileResult())));

        Assert.True(comparison.IsWorse);
        Assert.StartsWith("b.pdf: in the baseline but not produced", Assert.Single(comparison.Regressions));
    }

    [Fact]
    public static void ANewFileMustBeCompliantOrAddedDeliberately()
    {
        var baseline = BaselineOf(("a.pdf", new FileResult()));
        var comparison = BaselineComparer.Compare(baseline,
            Current(("a.pdf", new FileResult()), ("good.pdf", new FileResult()), ("bad.pdf", Failing(("7.1-3", 1)))));

        Assert.StartsWith("bad.pdf: new file", Assert.Single(comparison.Regressions));
        Assert.StartsWith("good.pdf: new file, compliant", Assert.Single(comparison.Notes));
    }

    [Fact]
    public static void TheProposedBaselineMatchesTheCurrentResultsAndRoundTrips()
    {
        var baseline = BaselineOf(("a.pdf", Failing(("7.1-3", 2))));
        var current = Current(("a.pdf", new FileResult()), ("b.pdf", Failing(("7.2-1", 4))));

        var proposed = Baseline.Parse(BaselineComparer.Propose(baseline, current).ToJson());

        Assert.Equal("veraPDF 1.30.4", proposed.Validator);
        Assert.Equal("PDF/UA-1", proposed.Profile);
        Assert.False(BaselineComparer.Compare(proposed, current).IsWorse);
        Assert.Empty(BaselineComparer.Compare(proposed, current).Improvements);
        Assert.Equal(4, proposed.Files["b.pdf"].FailedRules["7.2-1"]);
    }

    /// <summary>With flavour 0 a file is checked against what it says it is. One that says another level passes the rules of that.</summary>
    [Fact]
    public static void AFileCheckedAgainstAnotherProfileIsWorseWhereTheBaselineNamesThem()
    {
        FileResult By(string? profile) => new() { Profile = profile };
        var baseline = BaselineOf(("a.pdf", By("PDF/A-3u")), ("b.pdf", By("PDF/A-2u")));
        Assert.False(BaselineComparer.Compare(baseline, Current(("a.pdf", By("PDF/A-3u")), ("b.pdf", By("PDF/A-2u")))).IsWorse);
        var worse = BaselineComparer.Compare(baseline, Current(("a.pdf", By("PDF/A-2u")), ("b.pdf", By(null))));
        Assert.Equal(["a.pdf: was checked against 'PDF/A-2u', and the baseline has 'PDF/A-3u'.", "b.pdf: was checked against '(not named)', and the baseline has 'PDF/A-2u'."], worse.Regressions);
        // A file added to the baseline without its profile.
        Assert.Contains("the baseline has '(none)'", Assert.Single(BaselineComparer.Compare(BaselineOf(("a.pdf", By("x")), ("b.pdf", By(null))), Current(("a.pdf", By("x")), ("b.pdf", By("y")))).Regressions));
        Assert.Equal("PDF/A-2u", BaselineComparer.Propose(baseline, Current(("a.pdf", By("PDF/A-2u")))).Files["a.pdf"].Profile);

        // One profile for all files, named once at the top: nothing is compared, and nothing proposed.
        var one = BaselineOf(("a.pdf", By(null)));
        Assert.False(BaselineComparer.Compare(one, Current(("a.pdf", By("PDF/UA-1")))).IsWorse);
        Assert.DoesNotContain("PDF/UA-1 validation", BaselineComparer.Propose(one, Current(("a.pdf", By("PDF/UA-1 validation")))).ToJson());
    }

    // Cut down from a real veraPDF 1.30.4 report (--format mrr) on the demo samples.
    private const string Report = """
        <?xml version="1.0" encoding="utf-8"?>
        <report>
          <buildInformation>
            <releaseDetails id="core" version="1.30.4" buildDate="2026-11-09T13:08:00Z"></releaseDetails>
          </buildInformation>
          <jobs>
            <job>
              <item size="25056">
                <name>/data/1-drawing.pdf</name>
              </item>
              <validationReport jobEndStatus="normal" profileName="PDF/UA-1 validation profile" statement="PDF file is not compliant with Validation Profile requirements." isCompliant="false">
                <details passedRules="104" failedRules="2" passedChecks="478" failedChecks="3">
                  <rule specification="ISO 14289-1:2014" clause="7.21.4.1" testNumber="1" status="failed" failedChecks="2" tags="font">
                    <description>The font programs for all fonts used for rendering within a conforming file shall be embedded</description>
                    <object>PDFont</object>
                    <test>containsFontFile == true</test>
                    <check status="failed">
                      <context>root/document[0]/pages[0](5 0 obj PDPage)/contentStream[0]/operators[6]/font[0](Helvetica-Bold)</context>
                      <errorMessage>The font program is not embedded</errorMessage>
                    </check>
                    <check status="failed">
                      <context>root/document[0]/pages[0](5 0 obj PDPage)/contentStream[0]/operators[55]/font[0](Times-Roman)</context>
                      <errorMessage>The font program is not embedded</errorMessage>
                    </check>
                  </rule>
                  <rule specification="ISO 14289-1:2014" clause="5" testNumber="1" status="failed" failedChecks="1" tags="metadata">
                    <description>The PDF/UA version and conformance level of a file shall be specified</description>
                    <object>MainXMPPackage</object>
                    <test>containsPDFUAIdentification == true</test>
                    <check status="failed">
                      <context>root/document[0]/metadata[0](4 0 obj PDMetadata)/XMPPackage[0]</context>
                      <errorMessage>The document metadata stream doesn't contain PDF/UA Identification Schema</errorMessage>
                    </check>
                  </rule>
                  <rule specification="ISO 14289-1:2014" clause="7.1" testNumber="3" status="passed" passedChecks="12" failedChecks="0"></rule>
                </details>
              </validationReport>
              <duration start="1797116869327" finish="1797116870431">00:00:01.104</duration>
            </job>
            <job>
              <item size="900">
                <name>C:\out\clean.pdf</name>
              </item>
              <validationReport jobEndStatus="normal" profileName="PDF/UA-1 validation profile" statement="PDF file is compliant with Validation Profile requirements." isCompliant="true">
                <details passedRules="106" failedRules="0" passedChecks="50" failedChecks="0"></details>
              </validationReport>
            </job>
            <job>
              <item size="12">
                <name>/data/broken.pdf</name>
              </item>
              <taskException type="VALIDATE" isExecuted="true" isSuccess="false">
                <exceptionMessage>Exception: Couldn't parse stream caused by exception: can't locate xref</exceptionMessage>
              </taskException>
            </job>
          </jobs>
          <batchSummary totalJobs="3" failedToParse="1" encrypted="0" outOfMemory="0" veraExceptions="0"></batchSummary>
        </report>
        """;

    [Fact]
    public static void AReportIsReadPerFileWithFailedRulesAndChecks()
    {
        var results = VeraPdfReport.Parse(Report);

        Assert.Equal(["1-drawing.pdf", "broken.pdf", "clean.pdf"], results.Keys.Order(StringComparer.Ordinal));

        var drawing = results["1-drawing.pdf"];
        Assert.Equal(FileStatus.NotCompliant, drawing.Status);
        Assert.Equal(["5-1", "7.21.4.1-1"], drawing.FailedRules.Keys);   // passed rules are not listed
        Assert.Equal(2, drawing.FailedRules["7.21.4.1-1"]);
        Assert.Equal(1, drawing.FailedRules["5-1"]);

        var clean = results["clean.pdf"];                                 // Windows path separators are handled too
        Assert.Equal(FileStatus.Compliant, clean.Status);
        Assert.Empty(clean.FailedRules);
        Assert.Equal("PDF/UA-1 validation profile", clean.Profile);
    }

    [Fact]
    public static void AFileTheValidatorCouldNotReadIsAnErrorWithItsMessage()
    {
        var broken = VeraPdfReport.Parse(Report)["broken.pdf"];

        Assert.Equal(FileStatus.Error, broken.Status);
        Assert.Contains("can't locate xref", broken.Error);
    }

    [Fact]
    public static void AReportThatListsAFileTwiceIsRejected()
    {
        var twice = Report.Replace(@"C:\out\clean.pdf", "/elsewhere/1-drawing.pdf");
        Assert.Throws<FormatException>(() => VeraPdfReport.Parse(twice));
    }

    // ---- reports that must never be read as a pass ----

    private static string OneJob(string reportAttributes, string rules = "", string beforeReport = "") => $"""
        <report>
          <jobs>
            <job>
              <item size="1"><name>/data/a.pdf</name></item>
              {beforeReport}
              <validationReport {reportAttributes}>
                <details>{rules}</details>
              </validationReport>
            </job>
          </jobs>
          <batchSummary totalJobs="1"></batchSummary>
        </report>
        """;

    private const string FailedRule = "<rule clause=\"7.1\" testNumber=\"3\" status=\"failed\" failedChecks=\"2\"></rule>";

    [Fact]
    public static void AJobThatDidNotEndNormallyIsAnErrorEvenWhenMarkedCompliant()
    {
        var result = VeraPdfReport.Parse(OneJob("jobEndStatus=\"timeout\" isCompliant=\"true\""))["a.pdf"];

        Assert.Equal(FileStatus.Error, result.Status);
        Assert.Contains("timeout", result.Error);
    }

    [Fact]
    public static void AFailedTaskNextToAValidationReportIsAnError()
    {
        const string failedTask = "<taskException type=\"VALIDATE\" isExecuted=\"true\" isSuccess=\"false\"><exceptionMessage>out of memory</exceptionMessage></taskException>";
        var result = VeraPdfReport.Parse(OneJob("jobEndStatus=\"normal\" isCompliant=\"true\"", beforeReport: failedTask))["a.pdf"];

        Assert.Equal(FileStatus.Error, result.Status);
        Assert.Equal("out of memory", result.Error);
    }

    [Fact]
    public static void NotCompliantWithNoFailedRuleIsRejectedNotReadAsAnImprovement()
    {
        var e = Assert.Throws<FormatException>(() => VeraPdfReport.Parse(OneJob("jobEndStatus=\"normal\" isCompliant=\"false\"")));
        Assert.Contains("lists no failed rule", e.Message);
    }

    [Fact]
    public static void CompliantWithAFailedRuleIsRejected() =>
        Assert.Throws<FormatException>(() => VeraPdfReport.Parse(OneJob("jobEndStatus=\"normal\" isCompliant=\"true\"", FailedRule)));

    [Fact]
    public static void AReportThatDoesNotSayWhetherAFileIsCompliantIsRejected() =>
        Assert.Throws<FormatException>(() => VeraPdfReport.Parse(OneJob("jobEndStatus=\"normal\"", FailedRule)));

    [Fact]
    public static void AReportWithFewerJobsThanItsSummaryClaimsIsRejected()
    {
        var truncated = OneJob("jobEndStatus=\"normal\" isCompliant=\"true\"").Replace("totalJobs=\"1\"", "totalJobs=\"2\"");
        var e = Assert.Throws<FormatException>(() => VeraPdfReport.Parse(truncated));
        Assert.Contains("2 jobs and contains 1", e.Message);
    }

    [Fact]
    public static void AGeneratedFileTheValidatorDidNotReportOnIsWorse()
    {
        var baseline = BaselineOf(("a.pdf", new FileResult()));
        var comparison = BaselineComparer.Compare(baseline, Current(("a.pdf", new FileResult())), ["a.pdf", "skipped.pdf"]);

        Assert.True(comparison.IsWorse);
        Assert.StartsWith("skipped.pdf: generated by this build but missing", Assert.Single(comparison.Regressions));
    }

    [Fact]
    public static void ASkippedFileThatIsInTheBaselineIsReportedOnce()
    {
        var baseline = BaselineOf(("a.pdf", new FileResult()), ("b.pdf", Failing(("7.1-3", 1))));
        var comparison = BaselineComparer.Compare(baseline, Current(("a.pdf", new FileResult())), ["a.pdf", "b.pdf"]);

        Assert.StartsWith("b.pdf: generated by this build but missing", Assert.Single(comparison.Regressions));
    }

    // ---- the baseline file ----

    [Theory]
    [InlineData("verapdf-ua1-baseline.json", "PDF/UA-1", false)]
    [InlineData("verapdf-pdfa-baseline.json", "PDF/A", true)]
    public static void TheCheckedInBaselineIsUsable(string file, string profile, bool allCompliant)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "validation", file);
        var baseline = Baseline.Parse(File.ReadAllText(path));

        Assert.StartsWith("veraPDF ", baseline.Validator);
        Assert.Equal(profile, baseline.Profile);
        // NuxPdf refuses to save as PDF/A what would not be. A file that fails a rule is never to be recorded as the way it is.
        if (allCompliant) Assert.All(baseline.Files.Values, f => Assert.Equal(FileStatus.Compliant, f.Status));
        // The name of such a sample ends with its level.
        if (allCompliant) Assert.All(baseline.Files, f => Assert.Equal($"PDF/A-{f.Key[^6..^4]} validation profile", f.Value.Profile));
        Assert.NotEmpty(baseline.Files);
        Assert.All(baseline.Files, f => Assert.EndsWith(".pdf", f.Key));
        // A file that is not compliant must say which rules fail, or every rule would count as new.
        Assert.All(baseline.Files.Values, f => Assert.Equal(f.Status == FileStatus.NotCompliant, f.FailedRules.Count > 0));
    }

    [Theory]
    [InlineData("{\"validator\":\"v\",\"profile\":\"p\",\"files\":{\"a.pdf\":{\"status\":\"fine\",\"failedRules\":{}}}}", "unknown status")]
    [InlineData("{\"validator\":\"v\",\"profile\":\"p\",\"files\":null}", "no \"files\" object")]
    [InlineData("{\"validator\":\"v\",\"profile\":\"p\",\"files\":{\"a.pdf\":null}}", "is empty")]
    [InlineData("{\"validator\":\"v\",\"profile\":\"p\",\"files\":{\"a.pdf\":{\"status\":\"compliant\",\"failedRules\":null}}}", "no \"failedRules\" object")]
    public static void ABaselineThatCannotBeComparedSafelyIsRejected(string json, string expectedMessage)
    {
        var e = Assert.Throws<FormatException>(() => Baseline.Parse(json));
        Assert.Contains(expectedMessage, e.Message);
    }

    // ---- the command line: its exit code is what CI acts on ----

    private sealed class Workspace : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("nuxpdf-validator-").FullName;

        public string Write(string name, string content)
        {
            var path = Path.Combine(Root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    private static (int ExitCode, string Output, string Error) RunCli(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exitCode = Cli.Run(args, output, error);
        return (exitCode, output.ToString(), error.ToString());
    }

    private static string BaselineJsonFor(string xml) =>
        BaselineComparer.Propose(new Baseline { Validator = "veraPDF 1.30.4", Profile = "PDF/UA-1" }, VeraPdfReport.Parse(xml)).ToJson();

    [Fact]
    public static void TheToolExitsZeroWhenNothingIsWorseAndWritesItsOutputs()
    {
        using var work = new Workspace();
        var report = work.Write("report.xml", Report);
        var baseline = work.Write("baseline.json", BaselineJsonFor(Report));
        var proposed = Path.Combine(work.Root, "proposed.json");
        var summary = Path.Combine(work.Root, "summary.md");

        var run = RunCli("--baseline", baseline, "--proposed", proposed, "--summary", summary, report);

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("No file is worse than the baseline.", run.Output);
        Assert.Contains("| 1-drawing.pdf | not-compliant | 5-1, 7.21.4.1-1 |", run.Output);
        Assert.Equal(run.Output, File.ReadAllText(summary));
        Assert.Equal(File.ReadAllText(baseline), File.ReadAllText(proposed));
    }

    [Fact]
    public static void TheToolExitsOneWhenAFileIsWorse()
    {
        using var work = new Workspace();
        var report = work.Write("report.xml", Report);
        var tighter = Baseline.Parse(BaselineJsonFor(Report));
        tighter.Files["1-drawing.pdf"].FailedRules.Remove("5-1");
        var baseline = work.Write("baseline.json", tighter.ToJson());

        var run = RunCli("--baseline", baseline, report);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("1-drawing.pdf: rule 5-1 fails now", run.Output);
        Assert.DoesNotContain("No file is worse", run.Output);
    }

    [Fact]
    public static void TheToolExitsOneWhenASampleOnDiskIsNotInTheReports()
    {
        using var work = new Workspace();
        var report = work.Write("report.xml", Report);
        var baseline = work.Write("baseline.json", BaselineJsonFor(Report));
        foreach (var name in new[] { "1-drawing.pdf", "clean.pdf", "broken.pdf", "never-validated.pdf" })
            work.Write(Path.Combine("out", name), "%PDF");
        work.Write(Path.Combine("out", "notes.rtf"), "not a pdf");

        var run = RunCli("--baseline", baseline, "--samples", Path.Combine(work.Root, "out"), report);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("never-validated.pdf: generated by this build but missing", run.Output);
        Assert.DoesNotContain("notes.rtf", run.Output);
    }

    [Fact]
    public static void TheToolExitsTwoOnInputItCannotTrust()
    {
        using var work = new Workspace();
        var report = work.Write("report.xml", Report);
        var baseline = work.Write("baseline.json", BaselineJsonFor(Report));
        var empty = work.Write("empty.xml", "");
        var copy = work.Write("copy.xml", Report);
        var badBaseline = work.Write("bad.json", "{\"validator\":\"v\",\"profile\":\"p\",\"files\":null}");
        var emptyFolder = Directory.CreateDirectory(Path.Combine(work.Root, "empty-out")).FullName;

        Assert.Equal(2, RunCli("--baseline", baseline, empty).ExitCode);                                // veraPDF wrote nothing
        Assert.Equal(2, RunCli("--baseline", baseline, Path.Combine(work.Root, "missing.xml")).ExitCode);
        Assert.Equal(2, RunCli("--baseline", badBaseline, report).ExitCode);
        Assert.Equal(2, RunCli("--baseline", baseline, "--samples", emptyFolder, report).ExitCode);     // nothing was generated
        Assert.Equal(2, RunCli("--baseline", baseline, "--samples", Path.Combine(work.Root, "no-such-folder"), report).ExitCode);

        var twice = RunCli("--baseline", baseline, report, copy);                                        // one file in two reports
        Assert.Equal(2, twice.ExitCode);
        Assert.Contains("appears in more than one report", twice.Error);
    }

    [Fact]
    public static void TheToolExitsTwoAndPrintsItsUsageOnBadArguments()
    {
        string[][] cases =
        [
            [],
            ["report.xml"],
            ["--baseline", "baseline.json"],
            ["--baseline"],
            ["--baseline", "baseline.json", "--unknown", "report.xml"],
        ];

        foreach (var args in cases)
        {
            var run = RunCli(args);
            Assert.Equal(2, run.ExitCode);
            Assert.Contains("Usage: ValidatorBaseline", run.Error);
        }
    }
}

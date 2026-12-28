using System.Xml.Linq;

namespace NuxPdf.Tools.ValidatorBaseline;

/// <summary>
/// Reads veraPDF's machine-readable report (<c>--format mrr</c>). Anything it does not recognise
/// is treated as a failure, never as a pass: a job that did not end normally is an error for that
/// file, and a report that contradicts itself is rejected.
/// </summary>
public static class VeraPdfReport
{
    /// <summary>Results per file name (without directory), from one report.</summary>
    public static Dictionary<string, FileResult> Parse(string xml)
    {
        var document = XDocument.Parse(xml);
        var results = new Dictionary<string, FileResult>(StringComparer.Ordinal);
        var jobs = document.Descendants().Where(e => e.Name.LocalName == "job").ToList();

        var summary = document.Descendants().FirstOrDefault(e => e.Name.LocalName == "batchSummary");
        if ((int?)summary?.Attribute("totalJobs") is { } total && total != jobs.Count)
            throw new FormatException($"The veraPDF report says it ran {total} jobs and contains {jobs.Count}.");

        foreach (var job in jobs)
        {
            var name = Child(job, "item")?.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value;
            if (string.IsNullOrWhiteSpace(name))
                throw new FormatException("A job in the veraPDF report has no file name.");

            var file = name.Replace('\\', '/');
            file = file[(file.LastIndexOf('/') + 1)..];
            if (!results.TryAdd(file, ReadJob(file, job)))
                throw new FormatException($"The veraPDF report lists '{file}' more than once.");
        }

        return results;
    }

    private static XElement? Child(XElement parent, string name) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static FileResult Error(string message) => new() { Status = FileStatus.Error, Error = message };

    private static FileResult ReadJob(string file, XElement job)
    {
        // A task that failed makes the whole job unreliable, even when a validation report is present.
        var failedTask = job.Elements().FirstOrDefault(e =>
            e.Name.LocalName == "taskException" && (string?)e.Attribute("isSuccess") != "true");
        if (failedTask is not null)
        {
            var message = failedTask.Descendants().FirstOrDefault(e => e.Name.LocalName == "exceptionMessage")?.Value.Trim();
            return Error(string.IsNullOrEmpty(message) ? "veraPDF reported a failed task for this file" : message);
        }

        var report = Child(job, "validationReport");
        if (report is null) return Error("veraPDF produced no validation report for this file");

        var endStatus = (string?)report.Attribute("jobEndStatus");
        if (endStatus != "normal")
            return Error($"veraPDF ended this job with status '{endStatus ?? "(none)"}'");

        var result = new FileResult { Profile = (string?)report.Attribute("profileName") };
        foreach (var rule in report.Descendants().Where(e => e.Name.LocalName == "rule"))
        {
            if ((string?)rule.Attribute("status") != "failed") continue;
            var clause = (string?)rule.Attribute("clause") ?? "?";
            var test = (string?)rule.Attribute("testNumber") ?? "?";
            var checks = (int?)rule.Attribute("failedChecks") ?? 1;
            var key = $"{clause}-{test}";
            result.FailedRules[key] = result.FailedRules.GetValueOrDefault(key) + checks;
        }

        var compliant = (string?)report.Attribute("isCompliant") switch
        {
            "true" => true,
            "false" => false,
            _ => throw new FormatException($"The veraPDF report does not say whether '{file}' is compliant."),
        };
        if (compliant && result.FailedRules.Count > 0)
            throw new FormatException($"The veraPDF report marks '{file}' compliant and also lists failed rules.");
        if (!compliant && result.FailedRules.Count == 0)
            throw new FormatException($"The veraPDF report marks '{file}' not compliant and lists no failed rule.");

        result.Status = compliant ? FileStatus.Compliant : FileStatus.NotCompliant;
        return result;
    }
}

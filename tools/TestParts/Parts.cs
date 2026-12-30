namespace NuxPdf.Tools.TestParts;

/// <summary>A part of the tests: the classes that match its patterns, or, without patterns, every class of no other part.</summary>
/// <param name="Name">The name the workflow gives it.</param>
/// <param name="Classes">Names of test classes. A <c>*</c> at the start or the end stands for anything, as in xUnit's <c>-class</c>.</param>
public sealed record Part(string Name, params string[] Classes)
{
    public bool IsTheRest => Classes.Length == 0;
}

/// <summary>
/// How the tests are divided over the jobs of CI. Only one part is "the rest", so a new class is in it without
/// anybody doing anything. When one part has become much longer than the others, move classes from it to another one
/// here; nothing else has to change.
/// </summary>
public static class Parts
{
    public static readonly IReadOnlyList<Part> All =
    [
        // The tests that lay out random documents, those that say whether this run may be a quick one, and some
        // that take long, to make the parts about equal in a quick run.
        new("random", "*+Random*", "FootnoteRandomTests", "CarriedRowsRandomTests", "ChartRandomTests", "ChartKindsRandomTests", "ChartPartsRandomTests", "LongRunTests", "DamagedFileTests", "FlattenPinnedTests", "LayerImportTests", "IndependentReaderTests", "Reference*"),
        // Protected files, and some that take long. The classes named ProtectionKept* hold most of it: xUnit runs the
        // tests of one class one after another, so they are several classes, which it runs beside each other.
        new("files", "ProtectionKept*", "TurnedCombAndSpacedTests", "CombAndSpacedTests", "CryptFilterTests", "ConcurrencyTests",
            "FlattenSupportTests"),
        // What the guide shows and what reads codes back, and enough others to take half of what was one part: what measures costs,
        // and page breaks, which save many PDFs for qpdf. The first five run alone, one after another, which takes minutes. Every class
        // that uses CodeReader has to be here: only this job has the programs that read codes.
        new("guide", "GuideTests", "DescriptionExampleTests", "UploadSampleTests", "AsyncCurrentDirectoryTests", "LineBreakTimeTests",
            "*ReadBackTests", "PaymentCodeTests", "*CostTests", "PageBreakTests", "MaxLinesTests", "SideBySideTests", "KeptRowTests"),
        new("rest"),
    ];

    /// <summary>The arguments that make xUnit's runner take the tests of a part and no others.</summary>
    public static IEnumerable<string> Filter(Part part, IReadOnlyList<Part> all) => part.IsTheRest
        ? all.SelectMany(other => other.Classes).SelectMany(name => new[] { "-class-", name })
        : part.Classes.SelectMany(name => new[] { "-class", name });

    /// <summary>
    /// What is wrong with a division, given the tests xUnit lists without a filter and with the filter of each part: a test in no part or in two, a part without tests, a pattern that no longer matches a class.
    /// </summary>
    public static List<string> Faults(IReadOnlyList<Part> parts, Func<IEnumerable<string>, IReadOnlyCollection<string>> list)
    {
        var faults = new List<string>();
        if (parts.Count(part => part.IsTheRest) != 1) faults.Add("Exactly one part has to be the rest: the classes that no other part names.");
        foreach (var twice in parts.GroupBy(part => part.Name).Where(group => group.Count() > 1)) faults.Add($"Two parts have the name '{twice.Key}'.");
        var all = list([]).ToHashSet();
        if (all.Count == 0) faults.Add("xUnit lists no tests at all.");
        var partOf = new Dictionary<string, string>();
        foreach (var part in parts)
        {
            var tests = list(Filter(part, parts)).ToHashSet();
            if (tests.Count == 0) faults.Add($"The part '{part.Name}' has no tests.");
            foreach (string test in tests)
            {
                if (!all.Contains(test)) faults.Add($"{test} is in the part '{part.Name}' and is not a test that xUnit lists.");
                if (!partOf.TryAdd(test, part.Name)) faults.Add($"{test} is in two parts, '{partOf[test]}' and '{part.Name}'.");
            }
            foreach (string name in part.Classes)
                if (!all.Any(test => Matches(test[..test.LastIndexOf('.')], name))) faults.Add($"No test class matches '{name}' of the part '{part.Name}'. Was it renamed? Its tests now run in the rest.");
        }
        faults.AddRange(all.Where(test => !partOf.ContainsKey(test)).Select(test => $"{test} is in no part."));
        return faults;
    }

    private static bool Matches(string type, string pattern)
    {
        string part = pattern.Trim('*');
        return (pattern.StartsWith('*'), pattern.EndsWith('*')) switch
        {
            (true, true) => type.Contains(part, StringComparison.Ordinal),
            (true, false) => type.EndsWith(part, StringComparison.Ordinal),
            (false, true) => type.StartsWith(part, StringComparison.Ordinal),
            _ => type == part,
        };
    }
}

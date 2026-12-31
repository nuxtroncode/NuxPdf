using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using Xunit;

/// <summary>A program can have stored the number of a kind of warning. So a number is never given to another kind.</summary>
public static class WarningNumberTests
{
    // In the order of their numbers, as Preview 7 had them. A new kind gets the next number, and needs no place here.
    private const string OfPreview7 =
        "HeaderMisplaced CrossReferenceRebuilt TrailerRepaired LastSaveNotRead ObjectUnreadable ObjectRepaired StreamLengthRepaired StreamNotDecoded " +
        "PageTreeNodeSkipped PageSizeAssumed PageRotationAssumed MetadataNotUpdated OutlineRepaired OutlineItemSkipped WarningsOmitted MissingCharacter " +
        "AttachmentsNotImported XfaFormNotRead XfaFormRemoved UsageRightsRemoved FieldValueCut ScriptNotSupported FieldNotDrawn FieldValueNotAllowed " +
        "AnnotationsNotDrawn EntryLost BarcodeTooSmall ChartIncomplete ConformanceMarkRemoved SignatureBroken ImageIncomplete Gs1ContentAsText " +
        "FontWeightNotDrawn TagsIncomplete";

    [Fact]
    public static void TheKindsKeepTheNumbersTheyHad() =>
        Assert.Equal(OfPreview7.Split(' '), Enumerable.Range(0, OfPreview7.Split(' ').Length).Select(number => ((PdfWarningKind)number).ToString()));

    /// <summary>Without a number of its own, a kind gets one by its place, and another that is put before it moves it.</summary>
    [Theory, InlineData("PdfWarning.cs", typeof(PdfWarningKind)), InlineData("Layout/LayoutWarning.cs", typeof(LayoutWarningKind))]
    public static void EveryKindHasItsNumberWrittenOut(string file, Type kinds)
    {
        string source = File.ReadAllText(Path.Combine(GuideSamples.RepositoryRoot, "src", "NuxPdf", file)), list = source[source.IndexOf($"enum {kinds.Name}", StringComparison.Ordinal)..];
        var written = Regex.Matches(list[..list.IndexOf("\n}", StringComparison.Ordinal)], @"^    (\w+) = (\d+),?\s*$", RegexOptions.Multiline).ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value));
        Assert.Equal(Enum.GetNames(kinds).Order(), written.Keys.Order());
        // The old name of a kind has the number of the new one.
        var kept = written.Where(one => !kinds.GetField(one.Key)!.IsDefined(typeof(ObsoleteAttribute), false)).Select(one => one.Value).ToList();
        Assert.Equal(kept.Count, kept.Distinct().Count());
        Assert.All(written.Values, number => Assert.Contains(number, kept));
    }
}

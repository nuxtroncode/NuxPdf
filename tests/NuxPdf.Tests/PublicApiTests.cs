using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// docs/public-api.txt lists everything that a program can use of the packages. From 1.0.0 on none of it goes away
/// or changes before 2.0.0, so a change must not happen unnoticed (NUXPDF-183).
/// </summary>
public static class PublicApiTests
{
    private const string UpdateVariable = "NUXPDF_UPDATE_API", ListFile = "docs/public-api.txt";

    private static readonly string[] Heading =
    [
        "# Everything that a program can use of the packages NuxPdf, NuxPdf.Signing, NuxPdf.Hyphenation, NuxPdf.Fonts.Georgian, NuxPdf.Fonts.Armenian, NuxPdf.Fonts.Amharic and NuxPdf.Fonts: one type, member or value a line, sorted.",
        "# NuxPdf.Fonts holds the built-in fonts for NuxPdf, and has nothing a program can use.",
        "# [Experimental] at the end of a line: the name can change in any version. [Obsolete]: it will go.",
        $"# A test fails when this list and the code differ. To write the list anew: run the tests once with {UpdateVariable}=1.",
    ];

    /// <summary>The assemblies that are published.</summary>
    private static readonly Assembly[] Published =
    [
        typeof(PdfDocument).Assembly, typeof(NuxPdf.Signing.PdfSigner).Assembly, typeof(NuxPdf.Layout.LanguagePatterns).Assembly,
        typeof(GeorgianFontFamily).Assembly, typeof(ArmenianFontFamily).Assembly, typeof(AmharicFontFamily).Assembly, typeof(NuxPdf.Fonts.BundledFontFiles).Assembly,
    ];

    /// <summary>
    /// The lines are compared without regard to their order, so that a merge that put two new lines the wrong way round,
    /// or took one twice, is no failure. The next update puts them right.
    /// </summary>
    private static string? Difference(IEnumerable<string> listed, IReadOnlyCollection<string> actual)
    {
        var before = listed.Where(line => line.Length > 0 && line[0] != '#').ToHashSet(StringComparer.Ordinal);
        var gone = before.Except(actual).Order(StringComparer.Ordinal).ToList();
        var added = actual.Except(before).Order(StringComparer.Ordinal).ToList();
        if (gone.Count + added.Count == 0) return null;
        var message = new StringBuilder($"What a program can use is not what {ListFile} says.");
        if (gone.Count > 0) message.Append("\nGone or changed, which breaks programs that use it (from 1.0.0 on, only in the next major version):\n- ").AppendJoin("\n- ", gone);
        if (added.Count > 0) message.Append("\nNew, or changed to:\n+ ").AppendJoin("\n+ ", added);
        return message.Append($"\nIf this is meant, run this test once with the environment variable {UpdateVariable}=1, which writes {ListFile} anew, and commit it with the change. " +
            "If it is not, take the change back or make the member internal.").ToString();
    }

    [Fact]
    public static void WhatAProgramCanUseChangesOnlyOnPurpose()
    {
        string path = Path.Combine(GuideSamples.RepositoryRoot, ListFile);
        var actual = Published.SelectMany(PublicApi.Of).Order(StringComparer.Ordinal).ToList();
        Equal(actual.Count, actual.Distinct(StringComparer.Ordinal).Count(), "each line is there once:");
        if (Environment.GetEnvironmentVariable(UpdateVariable)?.Trim() is "1" or "true")
        {
            string text = string.Join("\n", Heading.Concat(actual)) + "\n";
            if (!File.Exists(path) || File.ReadAllText(path).ReplaceLineEndings("\n") != text) File.WriteAllText(path, text);
        }
        True(File.Exists(path), $"{ListFile} is there. To write it, run the tests once with {UpdateVariable}=1.");
        string? difference = Difference(File.ReadAllLines(path), actual);
        Assert.True(difference is null, difference);
        Assert.Equal(Heading, File.ReadLines(path).TakeWhile(line => line.StartsWith('#')));
    }

    [Fact]
    public static void NuxPdfFontsHasNothingToUse() => Assert.Empty(PublicApi.Of(typeof(NuxPdf.Fonts.BundledFontFiles).Assembly));

    [Fact]
    public static void TheMessageSaysWhatIsGoneWhatIsNewAndHowToUpdate()
    {
        Equal<string?>(null, Difference(["# a heading", "b", "a", "a", ""], ["a", "b"]));
        string message = Difference(["# a heading", "gone", "same"], ["same", "new"])!;
        Assert.Contains("breaks programs that use it (from 1.0.0 on, only in the next major version):\n- gone\nNew, or changed to:\n+ new\n", message);
        Assert.Contains($"{UpdateVariable}=1", message);
        Assert.DoesNotContain("same", message);
    }

    // ---- what a line says --------------------------------------------------------------------------------------

    public enum Few : byte { One = 1, Three = 3 }

    public abstract class Shown<T> : IDisposable where T : class, new()
    {
        public const string Text = "a\"b";
        public static readonly int Number = 1;
        protected Shown(int size = 5, Few few = Few.Three) { }
        internal Shown(string hidden) { }
        public string? Maybe { get; protected set; }
        public string Once { get; init; } = "";
        internal int Hidden { get; set; }
        public int this[int at] => at;
        public event EventHandler? Happened { add { } remove { } }
        public virtual List<string?> Many(params T[] all) => [];
        public abstract bool Try(string? name, out string? found, ref int count, CancellationToken stop = default);
        public TOther As<TOther>(double? width = null, double height = 1.5) where TOther : struct => default;
        protected internal static void Below() { }
        private protected void HiddenToo() { }
        public override string ToString() => "";
        public void Dispose() => GC.SuppressFinalize(this);
    }

    public readonly record struct Pair(int A);

    [Experimental("TEST001")]
    public class Tried { public int Size { get; set; } [Obsolete("Use Size.")] public void Old() { } }

    public enum Marked { Kept, [Obsolete("Gone soon.", error: true)] Gone }

    /// <summary>What a package adds to a class of another is listed under that class, as a program writes it, and the method that older versions of C# call as what it is.</summary>
    [Fact]
    public static void AnAddedPropertyIsListedUnderTheClassThatHasIt() => Assert.Equal(
        ["NuxPdf.GeorgianFontFamily.get_Georgian(): static PdfFontFamily", "NuxPdf.GeorgianFontFamily: static class, in NuxPdf.Fonts.Georgian",
            "NuxPdf.PdfFontFamily.Georgian: static PdfFontFamily { get; }, added by NuxPdf.Fonts.Georgian"], PublicApi.Of(typeof(GeorgianFontFamily).Assembly));

    [Fact]
    public static void ALineSaysWhatCanChangeOrWillGo()
    {
        const string tried = "PublicApiTests.Tried", marked = "PublicApiTests.Marked";
#pragma warning disable TEST001 // The type is there to be described.
        Assert.Equal([$"{tried}.Old(): void [Obsolete] [Experimental TEST001]", $"{tried}.Size: int {{ get; set; }} [Experimental TEST001]",
            $"{tried}.new() [Experimental TEST001]", $"{tried}: class, in NuxPdf.Tests [Experimental TEST001]"], PublicApi.Of([typeof(Tried)]));
#pragma warning restore TEST001
        Assert.Equal([$"{marked}.Gone = 1 [Obsolete, an error]", $"{marked}.Kept = 0", $"{marked}: enum of int, in NuxPdf.Tests"], PublicApi.Of([typeof(Marked)]));
    }

    [Fact]
    public static void ALineSaysAllThatAProgramCanDependOn()
    {
        const string few = "PublicApiTests.Few", shown = "PublicApiTests.Shown<T>", inHere = ", in NuxPdf.Tests";
        Assert.Equal([$"{few}.One = 1", $"{few}.Three = 3", $"{few}: enum of byte{inHere}"], PublicApi.Of([typeof(Few)]));
        Assert.Equal(new[]
        {
            $"{shown}: abstract class : IDisposable where T : class, new(){inHere}",
            $"{shown}.Text: const string = \"a\\\"b\"",
            $"{shown}.Number: static readonly int",
            $"{shown}.new(int size = 5, {few} few = {few}.Three) (protected)",
            $"{shown}.Maybe: string? {{ get; set (protected); }}",
            $"{shown}.Once: string {{ get; init; }}",
            $"{shown}.Item[int at]: int {{ get; }}",
            $"{shown}.Happened: event EventHandler?",
            $"{shown}.Many(params T[] all): virtual List<string?>",
            $"{shown}.Try(string? name, out string? found, ref int count, CancellationToken stop = default): abstract bool",
            $"{shown}.As<TOther>(double? width = null, double height = 1.5): TOther where TOther : struct",
            $"{shown}.Below(): static void (protected)",
            $"{shown}.ToString(): override string",
            $"{shown}.Dispose(): void",
        }.Order(StringComparer.Ordinal), PublicApi.Of([typeof(Shown<>)]));
        Assert.Contains($"PublicApiTests.Pair: readonly struct : IEquatable<PublicApiTests.Pair>{inHere}", PublicApi.Of([typeof(Pair)]));
        Assert.Contains("PublicApiTests.Pair.Deconstruct(out int A): void", PublicApi.Of([typeof(Pair)]));
    }
}

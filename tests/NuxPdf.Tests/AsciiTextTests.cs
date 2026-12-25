using System.Diagnostics;
using NuxPdf;
using NuxPdf.Fonts;
using NuxPdf.Layout;
using Xunit;

/// <summary>
/// The three questions that every word is asked (NUXPDF-157): their answers at the borders of what they look for, and
/// that in a program that has just started they allocate nothing.
/// </summary>
public static class AsciiTextTests
{
    [Theory]
    // The text, what is left without what shows nothing, whether it has a mark, and how it is joined.
    [InlineData("", "", false, "")]
    [InlineData("Lorem, ipsum-1!", "Lorem, ipsum-1!", false, "Lorem, ipsum-1!")]
    [InlineData("\u007F", "\u007F", false, "\u007F")]
    [InlineData("\u0080", "\u0080", false, "\u0080")]
    [InlineData("\u02FF", "\u02FF", false, "\u02FF")]
    [InlineData("\u0300", "\u0300", true, "\u0300")]
    [InlineData("\u034E", "\u034E", true, "\u034E")]
    [InlineData("\u034F", "", true, "\u034F")]
    [InlineData("a\u007F\u0080\u02FFz", "a\u007F\u0080\u02FFz", false, "a\u007F\u0080\u02FFz")]
    [InlineData("cafe\u0301 and a\u0300", "cafe\u0301 and a\u0300", true, "caf\u00E9 and \u00E0")]
    [InlineData("plain text, then\u034F more", "plain text, then more", true, "plain text, then\u034F more")]
    public static void AsciiAndOtherTextAreAnsweredAsBefore(string text, string shown, bool marks, string joined)
    {
        Assert.Equal(shown, LineBreaks.WithoutHidden(text));
        Assert.Equal(marks, JoinedCharacters.HasMarks(text));
        Assert.Equal(joined, JoinedCharacters.In(text, PdfFontFace.Helvetica));
    }

    [Fact]
    public static void EveryAsciiTextIsGivenBackAsItIs()
    {
        for (char c = '\0'; c <= '\u007F'; c++)
        {
            string text = $"a{c}b";
            Assert.Same(text, LineBreaks.WithoutHidden(text));
            Assert.False(JoinedCharacters.HasMarks(text));
            Assert.Same(text, JoinedCharacters.In(text, PdfFontFace.Helvetica));
        }
    }

    // The runtime compiles a method fully only after a program has called it for a while, and the tests before this one
    // have. So the calls are made in a process of their own, before anything else: see StartupHook below.
    [Fact]
    public static async Task AsciiTextCostsNoMemoryInAProgramThatHasJustStarted()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true };
        // The tests are run by their own program or by "dotnet", which is told which program.
        if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet") start.ArgumentList.Add(typeof(AsciiTextTests).Assembly.Location);
        // The test runner refuses this, so the new process runs no tests should the hook not run.
        start.ArgumentList.Add("-measure-only");
        start.Environment["DOTNET_STARTUP_HOOKS"] = typeof(AsciiTextTests).Assembly.Location;
        start.Environment[StartupHook.Asked] = "1";
        using var process = Process.Start(start)!;
        using var ended = TestContext.Current.CancellationToken.Register(() => process.Kill());
        var errors = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        string output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.True(process.ExitCode == 0, await errors);
        // 120,000 calls, each of which allocated 96 bytes with IndexOfAnyExceptInRange.
        Assert.InRange(long.Parse(output), 0, 100_000);
    }
}

/// <summary>
/// What the runtime runs before the program in a process that was started with this assembly in DOTNET_STARTUP_HOOKS.
/// It has to be a class of this name outside every namespace.
/// </summary>
internal static class StartupHook
{
    internal const string Asked = "NUXPDF_MEASURE_ASCII";

    public static void Initialize()
    {
        if (Environment.GetEnvironmentVariable(Asked) is null) return;
        Console.Write(Measure());
        Environment.Exit(0);
    }

    // A method of its own, so that NuxPdf is loaded only when the measuring is asked for.
    private static long Measure()
    {
        var face = PdfFontFace.Helvetica;
        // ASCII, accented Latin, Greek and Cyrillic.
        string[] words = ["word", "R\u00E9sum\u00E9", "\u03BB\u03CC\u03B3\u03BF\u03C2", "\u0441\u043B\u043E\u0432\u043E"];
        void Ask()
        {
            foreach (string word in words)
            {
                LineBreaks.WithoutHidden(word);
                JoinedCharacters.HasMarks(word);
                JoinedCharacters.In(word, face);
            }
        }
        Ask();   // what is made once is made here
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++) Ask();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}

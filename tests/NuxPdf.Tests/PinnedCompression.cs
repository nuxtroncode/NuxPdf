using System.IO.Compression;
using System.Security.Cryptography;
using Xunit;
using Xunit.Sdk;

/// <summary>
/// Some tests hold NuxPdf to exact compressed bytes: the hash of a saved file, or the size a picture compresses to.
/// The bytes come from the zlib of the .NET that runs the tests, and they were taken with the one Microsoft's build of
/// .NET brings. A build that uses another zlib, such as a package of a Linux distribution that uses the system's,
/// compresses the same data into other bytes. Such a test calls <see cref="Require"/> before what depends on them,
/// and there is skipped with the reason; on GitHub Actions it fails, so that CI never stops checking them unnoticed.
/// </summary>
internal static class PinnedCompression
{
    /// <summary>The SHA-256 of <see cref="Fingerprint"/> with the zlib of Microsoft's build of .NET 10.</summary>
    private const string Known = "b6608421953b033cde2d6b0e6c1eacb89ca524272eade661461d9603e4667218";

    private const string Reason =
        "This .NET build compresses differently from Microsoft's build, with which the compressed bytes and sizes this test expects "
        + "were taken (see CONTRIBUTING.md, \"Building and testing\").";

    /// <summary>True when the compressor of this .NET is the one the expected bytes were taken with.</summary>
    public static bool Matches { get; } = Fingerprint() == Known;

    /// <summary>Returns when <see cref="Matches"/>. Otherwise skips the calling test, or fails it on GitHub Actions.</summary>
    public static void Require() => Require(Matches, Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true");

    internal static void Require(bool matches, bool onGitHubActions)
    {
        if (matches) return;
        if (onGitHubActions) Assert.Fail(Reason + " CI must run them: it has to use Microsoft's build.");
        Assert.Skip(Reason);
    }

    /// <summary>What a fixed input compresses to at each level the expected bytes depend on, as one hash.</summary>
    private static string Fingerprint()
    {
        // Words from a short list in an order that does not repeat soon: there are many matches to choose between,
        // which is where one compressor differs from another. Made here, so that it is the same everywhere.
        string[] words = ["page ", "font ", "table ", "row ", "cell ", "image ", "text ", "line "];
        var text = new System.Text.StringBuilder();
        for (uint state = 101; text.Length < 1 << 16; state = state * 1_664_525 + 1_013_904_223)
            text.Append(words[state >> 29]).Append(state >> 20 & 15);
        byte[] input = System.Text.Encoding.ASCII.GetBytes(text.ToString());

        using var all = new MemoryStream();
        // 1 is Fastest and 6 is Optimal; pictures are compressed at 3, 5 and 6.
        foreach (int level in new[] { 1, 3, 5, 6 })
            using (var z = new ZLibStream(all, new ZLibCompressionOptions { CompressionLevel = level }, leaveOpen: true)) z.Write(input);
        return Convert.ToHexStringLower(SHA256.HashData(all.ToArray()));
    }
}

public static class PinnedCompressionTests
{
    [Fact]
    public static void AnotherCompressorSkipsATestAndFailsItOnGitHubActions()
    {
        PinnedCompression.Require(matches: true, onGitHubActions: false);
        PinnedCompression.Require(matches: true, onGitHubActions: true);
        // Caught by hand: Record.Exception lets a skip through, and this test would be skipped with it.
        var skipped = Thrown(onGitHubActions: false);
        Assert.StartsWith("$XunitDynamicSkip$This .NET build compresses differently", skipped.Message);
        var failed = Thrown(onGitHubActions: true);
        Assert.IsType<FailException>(failed);
        Assert.Contains("CI must run them", failed.Message);

        static Exception Thrown(bool onGitHubActions)
        {
            try { PinnedCompression.Require(matches: false, onGitHubActions); }
            catch (Exception e) { return e; }
            throw new InvalidOperationException("nothing was thrown");
        }
    }
}

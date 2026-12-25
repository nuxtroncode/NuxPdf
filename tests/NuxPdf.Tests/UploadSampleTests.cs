using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// The guide's sample MergeUploads with other files than the ones GuideTests runs it with, where two uploads of
/// three are refused. Here the uploads are all sound, or one has a fault that only one line of the sample finds.
/// </summary>
[Collection(GuideCollection.Name)]
public static class UploadSampleTests
{
    /// <summary>Runs the sample with this file as a.pdf and a sound one under its other two names.</summary>
    /// <returns>What it printed, and the file it made, or null.</returns>
    private static (string Printed, byte[]? Package) Run(byte[] upload)
    {
        string folder = Directory.CreateTempSubdirectory("nuxpdf-upload-sample-").FullName, before = Directory.GetCurrentDirectory();
        var console = Console.Out;
        using var printed = new StringWriter();
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "a.pdf"), upload);
            foreach (string name in new[] { "cut-off.pdf", "protected.pdf" }) File.Copy(Asset("form.pdf"), Path.Combine(folder, name));
            Directory.SetCurrentDirectory(folder);
            Console.SetOut(printed);
            UploadSamples.MergeUploads();
            return (printed.ToString().ReplaceLineEndings("\n"), File.Exists("package.pdf") ? File.ReadAllBytes("package.pdf") : null);
        }
        finally
        {
            Console.SetOut(console);
            Directory.SetCurrentDirectory(before);
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void IsRefused(byte[] upload, string message)
    {
        var (printed, package) = Run(upload);
        Equal(message + "\n", printed);
        Assert.Null(package);
    }

    private static PdfDocument IsTaken(byte[] upload)
    {
        var (printed, package) = Run(upload);
        Equal("", printed);
        Assert.NotNull(package);
        return PdfDocument.Open(package, new PdfOpenOptions { Strict = true });
    }

    [Fact]
    public static void SoundUploadsAreMergedWithAllTheirPages()
    {
        var package = IsTaken(File.ReadAllBytes(Asset("form-objstm.pdf")));

        // Three files of two pages each.
        Equal(6, package.Pages.Count);
        for (int i = 0; i < 6; i++) Assert.Contains(i % 2 == 0 ? "Name:" : "Second page", ContentOf(package.Pages[i]));
    }

    [Fact]
    public static void ALongScanIsTakenBecauseTheFileIsLarge() => Equal(5, IsTaken(ReferenceMergedFileTests.LongScan()).Pages.Count);

    [Theory]
    [InlineData("/LZWDecode")]
    [InlineData("/LZW")]
    public static void LzwDataIsUnpackedSoDamageInItIsFound(string filter)
    {
        IsTaken(ReferenceMergedFileTests.WithLzw(filter, end: true));
        IsRefused(ReferenceMergedFileTests.WithLzw(filter, end: false), "a.pdf is damaged, is not a PDF, or unpacks to too much data.");
    }

    [Fact]
    public static void AProtectedFileThatGivesAllRightsWithoutAPasswordIsMerged()
    {
        var package = IsTaken(ReferenceMergedFileTests.ProtectedWithoutPasswords());

        Equal(5, package.Pages.Count);
        True(!package.Security.WasEncrypted, "The merged file is not protected.");
        Assert.Contains("0 0 m", ContentOf(package.Pages[0]));
    }

    [Fact]
    public static void AProtectedFileThatOpensWithoutTheOwnersRightsIsRefused()
    {
        var pdf = new PdfDocument();
        pdf.AddPage();
        pdf.Security.Encrypt("", "owner");

        IsRefused(pdf.ToArray(), "a.pdf is protected against changes.");
    }

    [Fact]
    public static void DamageInsideCompressedDataIsFound() =>
        IsRefused(ReferenceMergedFileTests.DamagedInside(), "a.pdf is damaged, is not a PDF, or unpacks to too much data.");

    [Theory]
    [InlineData(1, 129, ReferenceMergedFileTests.Once)]
    [InlineData(40, 100, ReferenceMergedFileTests.Once)]
    [InlineData(40, 100, ReferenceMergedFileTests.Twice)]
    [InlineData(40, 100, ReferenceMergedFileTests.Hex)]
    [InlineData(40, 100, ReferenceMergedFileTests.HexInLzw)]
    public static void AFileThatUnpacksToTooMuchIsRefusedBeforeAllOfItIsUnpacked(int streams, int megabytes, string filters)
    {
        byte[] bomb = ReferenceMergedFileTests.Bomb(streams, megabytes, filters);

        long before = GC.GetAllocatedBytesForCurrentThread();
        IsRefused(bomb, "a.pdf is damaged, is not a PDF, or unpacks to too much data.");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        long most = 256 + 100L * bomb.Length / (1 << 20) + 128;
        Assert.True(allocated >> 20 < 3 * most, $"{allocated >> 20} MB were allocated, for a limit of {most} MB.");
    }

    [Theory]
    [MemberData(nameof(ReferenceMergedFileTests.PassedOn), MemberType = typeof(ReferenceMergedFileTests))]
    public static void DataThatNuxPdfDoesNotUnpackIsPassedOn(string filter)
    {
        var package = IsTaken(ReferenceMergedFileTests.WithStreams(RawPdf.Stream($"/Filter {filter}", [1, 2, 3])));

        Equal(5, package.Pages.Count);
        Assert.Equal(new byte[] { 1, 2, 3 }, ((PdfStream)package.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Get("X")!).RawData.ToArray());
    }
}

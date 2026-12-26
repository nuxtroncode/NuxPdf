using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// Damaged and hostile font and image files: each is refused with the documented exception or works, in time
/// and memory that go with its size.
/// </summary>
public static class HostileFileTests
{
    private static List<HostileFiles.Source> Sources() => HostileFiles.Sources(name => File.ReadAllBytes(Asset(name)));

    [Fact]
    public static void DamagedFontsAndImagesAreRefusedAsDocumentedOrWork()
    {
        // Three thousand damaged files, the same ones every time: each is registered or loaded, and when the
        // library takes it, text is measured and drawn with it or it is drawn, and the document is saved.
        // NUXPDF_FUZZ_CASES asks for more (the runs for NUXPDF-28 were 400,000 with the seed 2028 and 150,000 with 2029),
        // NUXPDF_FUZZ_SEED for other ones, and NUXPDF_FUZZ_REPORT names a file to write the result to.
        bool asked = int.TryParse(Environment.GetEnvironmentVariable("NUXPDF_FUZZ_CASES"), out int cases);
        if (!asked) cases = 3000;
        if (!int.TryParse(Environment.GetEnvironmentVariable("NUXPDF_FUZZ_SEED"), out int seed)) seed = 28;

        var report = HostileFiles.Run(Sources(), cases, seed, threads: asked ? Environment.ProcessorCount : Math.Min(4, Environment.ProcessorCount));
        if (Environment.GetEnvironmentVariable("NUXPDF_FUZZ_REPORT") is { Length: > 0 } path) File.WriteAllText(path, report.ToString());

        True(report.Wrong.Count == 0, report.ToString());
        True(report.Accepted > cases / 10 && report.Refused > cases / 10, $"sanity: both outcomes are seen often. {report}");
        True(report.FontCases > cases / 4 && report.ImageCases > cases / 4, $"sanity: fonts and images are both tried. {report}");
        // Generous: the slowest case takes a few hundredths of a second on a quiet machine, the largest
        // allocation is that of using an undamaged font of 760 KB.
        True(report.SlowestMilliseconds < 20_000, $"no case takes long. {report}");
        True(report.LargestAllocation < 200_000_000, $"no case allocates much. {report}");
    }

    [Fact]
    public static void AJpegFileThatIsCutOffInItsFrameCanBeDamagedFurther()
    {
        // The start of the file and the first four bytes of its frame: the fifth was set all the same.
        byte[] cut = [0xFF, 0xD8, 0xFF, 0xC0, 0, 17];
        for (int seed = 0; seed < 2000; seed++) HostileFiles.Damage(cut, HostileFiles.Kind.Jpeg, new Random(seed), out _);
    }
}

using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-150. Usage rights are a signature of the publisher over the whole file (/Perms /UR3 in the catalog, or /UR,
/// the older form) that lets one viewer offer more than it does otherwise. Every save writes the file anew, so they
/// would no longer fit: they are taken out when the document is saved, with one warning. A certification (/DocMDP)
/// beside them is not touched, and a file without usage rights is saved as it always was.
/// </summary>
public static class UsageRightsTests
{
    private const string Pages = "<</Type /Pages /Kids [3 0 R] /Count 1>>", Page = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R>>";
    private static readonly string Content = RawPdf.Stream("", Encoding.ASCII.GetBytes("0 0 50 50 re f"));
    private const string Mark = "/TransformMethod /UR3";

    /// <summary>The signature of usage rights, as the format has it: over the bytes of the file, with what it allows.</summary>
    private static string Rights(string method = "UR3") =>
        $"<</Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached /ByteRange [0 10 20 30] /Contents <3082010A> /Reference [<</Type /SigRef /TransformMethod /{method} /TransformParams <</Type /TransformParams /V /2.2 /Form [/FillIn /Import /Export]>>>>]>>";

    private const string Certification = "<</Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached /ByteRange [0 10 20 30] /Contents <3082010B> /Reference [<</Type /SigRef /TransformMethod /DocMDP /TransformParams <</Type /TransformParams /P 2>>>>]>>";

    private static byte[] File(string catalogEntries, params string[] more) =>
        RawPdf.Build("/Root 1 0 R", [$"<</Type /Catalog /Pages 2 0 R{catalogEntries}>>", Pages, Page, Content, .. more]);

    private static void False(bool condition, string what) => True(!condition, what);

    private static bool Holds(byte[] pdf, string text) => Encoding.Latin1.GetString(pdf).Contains(text, StringComparison.Ordinal);

    public static TheoryData<string, string, string[]> Files => new()
    {
        { "UR3", " /Perms <</UR3 5 0 R>>", [Rights()] },
        { "UR, the older form", " /Perms <</UR 5 0 R>>", [Rights("UR")] },
        { "both", " /Perms <</UR 5 0 R /UR3 6 0 R>>", [Rights("UR"), Rights()] },
        { "/Perms as an object of its own", " /Perms 6 0 R", [Rights(), "<</UR3 5 0 R>>"] },
        { "the signature in /Perms itself", $" /Perms <</UR3 {Rights()}>>", [] },
    };

    [Theory]
    [MemberData(nameof(Files))]
    public static void UsageRightsAreTakenOutWhenTheDocumentIsSavedWithOneWarning(string what, string catalog, string[] more)
    {
        foreach (bool strict in new[] { false, true })
        {
            byte[] original = File(catalog, more);
            True(Holds(original, "/TransformMethod /UR"), what + ": the test file has usage rights");
            var doc = PdfDocument.Open(original, new PdfOpenOptions { Strict = strict });
            // Nothing happens before a save: the document can be read as it is.
            Assert.Empty(doc.Warnings);
            True(doc.Catalog.ContainsKey("Perms"), what + ": /Perms of a document that was only read");
            // Written so that every object can be read in the bytes.
            doc.CompressObjects = false;
            byte[] saved = TestOutput.Record(doc.ToArray());
            var warning = Assert.Single(doc.Warnings);
            Equal(PdfWarningKind.UsageRightsRemoved, warning.Kind, what + ": the kind of the warning");
            True(warning.Message.Contains("usage rights") && warning.Message.Contains("were taken out"), warning.Message);
            // Neither the entry nor the signature is in the saved file.
            True(Holds(saved, "/Type /Pages"), what + ": the saved file can be read in its bytes");
            False(Holds(saved, "/Perms") || Holds(saved, "/UR") || Holds(saved, "/TransformMethod") || Holds(saved, "/Sig"), what + ": something of the usage rights is in the saved file");
            var back = PdfDocument.Open(saved, new PdfOpenOptions { Strict = true });
            False(back.Catalog.ContainsKey("Perms"), what + ": /Perms in the saved file");
            Equal(1, back.Pages.Count, what + ": the pages of the saved file");
            // Told once: a second save has nothing to take out, and the saved file has no warning of its own.
            doc.ToArray();
            Assert.Single(doc.Warnings);
            back.ToArray();
            Assert.Empty(back.Warnings);
        }
    }

    [Fact]
    public static void ACertificationBesideThemIsNotTakenOut()
    {
        byte[] both = File(" /Perms <</DocMDP 5 0 R /UR3 6 0 R>>", Certification, Rights());
        var doc = PdfDocument.Open(both);
        doc.CompressObjects = false;
        byte[] saved = TestOutput.Record(doc.ToArray());
        // The certification stays, and is a signature that the save breaks (NUXPDF-229).
        Equal("UsageRightsRemoved, SignatureBroken", string.Join(", ", doc.Warnings.Select(warning => warning.Kind)), "the warnings:");
        var perms = PdfDocument.Open(saved).Catalog.GetDict("Perms")!;
        Equal("DocMDP", string.Join(" ", perms.Entries.Keys), "what /Perms holds in the saved file:");
        True(Holds(saved, "/TransformMethod /DocMDP") && !Holds(saved, Mark), "the certification is in the saved file, and the usage rights are not");

        // With a certification alone, and with no /Perms at all, nothing is taken out and nothing is said of usage rights.
        foreach (byte[] file in new[] { File(" /Perms <</DocMDP 5 0 R>>", Certification), File(""), File(" /Perms <</Other 5 0 R>>", "<</Kept true>>") })
        {
            var plain = PdfDocument.Open(file);
            bool had = plain.Catalog.ContainsKey("Perms");
            byte[] written = plain.ToArray();
            Assert.DoesNotContain(plain.Warnings, warning => warning.Kind != PdfWarningKind.SignatureBroken);
            Equal(had, PdfDocument.Open(written).Catalog.ContainsKey("Perms"), "/Perms of a file without usage rights:");
        }
    }

    [Fact]
    public static void PagesThatAreImportedOrMergedBringNoUsageRights()
    {
        byte[] original = File(" /Perms <</UR3 5 0 R>>", Rights());
        var target = new PdfDocument();
        target.ImportPages(PdfDocument.Open(original));
        target.CompressObjects = false;
        byte[] imported = TestOutput.Record(target.ToArray());
        var merged = PdfDocument.Merge(PdfDocument.Open(original), PdfDocument.Open(File("")));
        merged.CompressObjects = false;
        byte[] joined = TestOutput.Record(merged.ToArray());
        foreach (var (doc, saved) in new[] { (target, imported), (merged, joined) })
        {
            True(Holds(saved, "/Type /Pages"), "the saved file can be read in its bytes");
            False(Holds(saved, "/Perms") || Holds(saved, "/TransformMethod"), "usage rights came over with the pages");
            // Nothing was taken out of this document, so nothing is said about it.
            Assert.DoesNotContain(doc.Warnings, warning => warning.Kind == PdfWarningKind.UsageRightsRemoved);
        }
    }

    [Fact]
    public static async Task EveryWayOfSavingTellsItOnceAndASaveThatWritesNothingDoesNot()
    {
        byte[] original = File(" /Perms <</UR3 5 0 R>>", Rights());
        string folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(folder);
        try
        {
            var ways = new (string Name, Func<PdfDocument, Task> Save)[]
            {
                ("ToArray", doc => { doc.ToArray(); return Task.CompletedTask; }),
                ("Save to a stream", doc => { doc.Save(new MemoryStream()); return Task.CompletedTask; }),
                ("Save to a path", doc => { doc.Save(Path.Combine(folder, "a.pdf")); return Task.CompletedTask; }),
                ("SaveAsync to a stream", doc => doc.SaveAsync(new MemoryStream(), TestContext.Current.CancellationToken)),
                ("SaveAsync to a path", doc => doc.SaveAsync(Path.Combine(folder, "b.pdf"), TestContext.Current.CancellationToken)),
            };
            foreach (var (name, save) in ways)
            {
                var doc = PdfDocument.Open(original);
                await save(doc);
                Equal(PdfWarningKind.UsageRightsRemoved, Assert.Single(doc.Warnings).Kind, name + ": the warning");
                // Every other way after it, and the list still has the one.
                foreach (var (_, again) in ways) await again(doc);
                Assert.Single(doc.Warnings);
            }

            // A save that is refused before it writes: Reproducible with protection.
            var refused = PdfDocument.Open(original);
            refused.Security.Encrypt("", "owner");
            refused.Reproducible = true;
            Assert.Throws<InvalidOperationException>(() => refused.ToArray());
            Assert.Empty(refused.Warnings);
            // A save that fails while it writes: the stream takes nothing.
            var failing = PdfDocument.Open(original);
            Assert.Throws<IOException>(() => failing.Save(new Refusing()));
            Assert.Empty(failing.Warnings);
            await Assert.ThrowsAsync<IOException>(() => failing.SaveAsync(new Refusing(), TestContext.Current.CancellationToken));
            Assert.Empty(failing.Warnings);
            // To a file in a folder that is not there, either way.
            string missing = Path.Combine(folder, "missing", "c.pdf");
            Assert.Throws<DirectoryNotFoundException>(() => failing.Save(missing));
            await Assert.ThrowsAsync<DirectoryNotFoundException>(() => failing.SaveAsync(missing, TestContext.Current.CancellationToken));
            Assert.Empty(failing.Warnings);
            // A protected document is written to memory first and then to the stream, which fails.
            var locked = PdfDocument.Open(original);
            locked.Security.Encrypt("", "owner");
            byte[] protectedFile = locked.ToArray();
            var kept = PdfDocument.Open(protectedFile, "owner");
            Assert.Throws<IOException>(() => kept.Save(new Refusing()));
            Assert.Empty(kept.Warnings);
            // The rights went out of the document all the same, and the next save that writes a file tells it.
            byte[] saved = failing.ToArray();
            False(PdfDocument.Open(saved).Catalog.ContainsKey("Perms"), "/Perms in a file saved after a save that failed");
            Assert.Single(failing.Warnings);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>A stream that can be written to and fails at the first byte.</summary>
    private sealed class Refusing : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("The disk is full.");
        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("The disk is full.");
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => throw new IOException("The disk is full.");
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => throw new IOException("The disk is full.");
    }

    [Fact]
    public static void ADocumentMadeHereIsNotLookedAtDifferently()
    {
        // Whoever puts the entry into a document gets the same: a save cannot write a signature that fits.
        var doc = new PdfDocument();
        doc.AddPage();
        doc.Catalog["Perms"] = new PdfDictionary { ["UR3"] = new PdfDictionary(), ["Mine"] = PdfBool.True };
        byte[] saved = doc.ToArray();
        Equal("Mine", string.Join(" ", PdfDocument.Open(saved).Catalog.GetDict("Perms")!.Entries.Keys), "what /Perms holds in the saved file:");
        Equal(PdfWarningKind.UsageRightsRemoved, Assert.Single(doc.Warnings).Kind, "the warning:");
    }
}

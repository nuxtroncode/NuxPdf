using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-229. A digital signature is over the bytes of the file it was made for, and every save writes a file anew. So
/// a save of a signed file breaks the signature, and a warning says so: once, and not where nobody has signed.
/// </summary>
public static class BrokenSignatureTests
{
    private const string Pages = "<</Type /Pages /Kids [3 0 R] /Count 1>>", Page = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Annots [5 0 R]>>";
    private static readonly string Content = RawPdf.Stream("", Encoding.ASCII.GetBytes("0 0 50 50 re f"));
    private const string Made = "<</Type /Sig /Filter /Adobe.PPKLite /SubFilter /ETSI.CAdES.detached /ByteRange [0 10 20 30] /Contents <3082010A0000>>>";

    /// <summary>A page with a signature field, whose value is what is given.</summary>
    private static byte[] File(string value, string catalog = "", string? signature = null) => RawPdf.Build("/Root 1 0 R",
        [$"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R] /SigFlags 3>>{catalog}>>", Pages, Page, Content,
        $"<</Type /Annot /Subtype /Widget /FT /Sig /T (approval) /Rect [10 10 90 40] /P 3 0 R{value}>>", .. signature is null ? Array.Empty<string>() : [signature]]);

    private static int Told(PdfDocument doc) => doc.Warnings.Count(warning => warning.Kind == PdfWarningKind.SignatureBroken);

    public static TheoryData<string, byte[]> Signed => new()
    {
        { "a signed field", File(" /V 6 0 R", signature: Made) },
        { "the signature in the field itself", File($" /V {Made}") },
        { "a signature that does not say what it is", File(" /V 6 0 R", signature: Made.Replace("/Type /Sig ", "")) },
        { "a time stamp of the document", File(" /V 6 0 R", signature: Made.Replace("/Type /Sig ", "/Type /DocTimeStamp ")) },
        { "a certification that no field has", File("", " /Perms <</DocMDP 6 0 R>>", Made) },
    };

    [Theory]
    [MemberData(nameof(Signed))]
    public static void ASaveOfASignedFileSaysThatTheSignatureIsBroken(string what, byte[] original)
    {
        foreach (bool strict in new[] { false, true })
            foreach (bool packed in new[] { false, true })
            {
                var doc = PdfDocument.Open(original, new PdfOpenOptions { Strict = strict });
                doc.CompressObjects = packed;
                Assert.Empty(doc.Warnings);
                byte[] saved = TestOutput.Record(doc.ToArray());
                var warning = Assert.Single(doc.Warnings);
                Equal(PdfWarningKind.SignatureBroken, warning.Kind, what + ": the kind of the warning");
                True(!warning.IsRepair && warning.Message.Contains("signature") && warning.Message.Contains("breaks it"), warning.Message);
                // Told once for a document. The signature is still there, so the saved file says it at its next save.
                doc.ToArray();
                Assert.Single(doc.Warnings);
                var back = PdfDocument.Open(saved);
                Assert.Empty(back.Warnings);
                back.ToArray();
                Equal(1, Told(back), what + ": the saved file, saved again");
            }
    }

    public static TheoryData<string, byte[]> NotSigned => new()
    {
        { "a field nobody has signed", File("") },
        { "a field with an empty value", File(" /V null") },
        { "room for a signature that is still to come", File(" /V 6 0 R", signature: Made.Replace("3082010A0000", "000000000000")) },
        { "a signature with no value", File(" /V 6 0 R", signature: Made.Replace(" /Contents <3082010A0000>", "")) },
        { "a signature over nothing", File(" /V 6 0 R", signature: Made.Replace("[0 10 20 30]", "[]")) },
        { "a signature that nothing in the document leads to", File("", signature: Made) },
        { "a file without a form", RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", Pages, Page.Replace(" /Annots [5 0 R]", ""), Content) },
    };

    [Theory]
    [MemberData(nameof(NotSigned))]
    public static void AFileThatNobodyHasSignedGivesNoWarning(string what, byte[] original)
    {
        var doc = PdfDocument.Open(original);
        doc.ToArray();
        True(doc.Warnings.Count == 0, what + ": " + string.Join("\n", doc.Warnings));
    }

    [Fact]
    public static void UsageRightsAloneAreToldAsBefore()
    {
        var doc = PdfDocument.Open(File("", " /Perms <</UR3 6 0 R>>", Made));
        doc.ToArray();
        Equal(PdfWarningKind.UsageRightsRemoved, Assert.Single(doc.Warnings).Kind, "the warning:");
    }

    [Fact]
    public static void ASignatureThatWasTakenOutIsNotToldOf()
    {
        var flat = PdfDocument.Open(File(" /V 6 0 R", signature: Made));
        flat.Form!.Flatten();
        flat.ToArray();
        Equal(0, Told(flat), "warnings after Flatten");
    }

    [Fact]
    public static void AProtectedCopyOfASignedFileIsToldOf()
    {
        var protectedOne = PdfDocument.Open(File(" /V 6 0 R", signature: Made));
        protectedOne.Security.Encrypt("", "owner");
        protectedOne.ToArray();
        Equal(1, Told(protectedOne), "warnings of a file that is protected by the save");
    }

    [Fact]
    public static void ASignatureThatComesWithImportedPagesIsToldOf()
    {
        byte[] original = File(" /V 6 0 R", signature: Made);
        var target = new PdfDocument();
        target.ImportPages(PdfDocument.Open(original));
        bool came = Encoding.Latin1.GetString(Plain(target)).Contains("/ByteRange");
        Equal(came ? 1 : 0, Told(target), "warnings after an import");
        True(came, "the import brings the signature along");
    }

    private static byte[] Plain(PdfDocument doc) { doc.CompressObjects = false; return doc.ToArray(); }

    [Fact]
    public static async Task EveryWayOfSavingTellsItAndASaveThatGivesNothingDoesNot()
    {
        byte[] original = File(" /V 6 0 R", signature: Made);
        string folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(folder);
        try
        {
            var ways = new (string Name, Func<PdfDocument, Task> Save)[]
            {
                ("ToArray", doc => { doc.ToArray(); return Task.CompletedTask; }),
                ("reproducible", doc => { doc.Reproducible = true; doc.ToArray(); return Task.CompletedTask; }),
                ("Save to a stream", doc => { doc.Save(new MemoryStream()); return Task.CompletedTask; }),
                ("Save to a path", doc => { doc.Save(Path.Combine(folder, "a.pdf")); return Task.CompletedTask; }),
                ("SaveAsync to a stream", doc => doc.SaveAsync(new MemoryStream(), TestContext.Current.CancellationToken)),
                ("SaveAsync to a path", doc => doc.SaveAsync(Path.Combine(folder, "b.pdf"), TestContext.Current.CancellationToken)),
            };
            foreach (var (name, save) in ways)
            {
                var doc = PdfDocument.Open(original);
                await save(doc);
                Equal(1, Told(doc), name + ": the warnings");
            }
        }
        finally { Directory.Delete(folder, recursive: true); }

        var refused = PdfDocument.Open(original);
        refused.RemovePage(0);
        Assert.Throws<InvalidOperationException>(() => refused.ToArray());
        var failing = PdfDocument.Open(original);
        Assert.Throws<IOException>(() => failing.Save(new TakesNothing()));
        Equal(0, Told(refused) + Told(failing), "warnings of saves that gave no file");
    }

    private sealed class TakesNothing : MemoryStream
    {
        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("Full.");
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("Full.");
    }
}

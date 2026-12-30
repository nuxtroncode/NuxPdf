using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Signing;
using Xunit;
using static TestSupport;

/// <summary>What the check of signatures (NUXPDF-255) says of files with comments (NUXPDF-262), and what is read in them (NUXPDF-260).</summary>
public static class CommentedThenCheckedTests
{
    private const string Words = "The notice period is three months. After that the notice period is a year, unless both agree on something else.";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void CommentsBeforeSigningAreSignedAndCommentsAfterItAreFound(bool tagged)
    {
        var doc = new Document { Title = "Lease", Language = "en-GB", Tagged = tagged };
        doc.AddSection().AddParagraph(Words);
        var pdf = doc.Render();
        pdf.Pages[0].AddComment(new PdfRect(300, 300, 160, 40), new PdfComment(PdfCommentKind.Stamp, "Approved")).Reply("Thank you");
        pdf.Pages[0].AddComment(new PdfRect(300, 500, 160, 40), new PdfComment(PdfCommentKind.TextBox, "Seen & agreed"));
        byte[] signed = new PdfSigner(SignedFiles.Anna).Sign(TestOutput.Record(pdf.ToArray()));
        var checker = new PdfSignatureChecker([SignedFiles.Root]) { AcceptUnknownRevocation = true };
        var report = checker.Check(TestOutput.Record(signed));
        Equal("", string.Join(" | ", report.Problems));
        Equal(PdfSignatureChanges.None, report.Signatures.Single().Changes);

        // Reading changes nothing. A comment that this program adds is a new file, and the signature is not for that.
        var opened = PdfDocument.Open(signed);
        Equal("Approved", opened.Pages[0].ReadText().Find("Approved").Single().Text);
        opened.Pages[0].AddComment(new PdfRect(300, 400, 160, 40), new PdfComment(PdfCommentKind.Stamp, "Paid"));
        checker.AcceptedChanges = PdfSignatureChanges.Comments;
        byte[] changed = opened.ToArray();
        True(opened.Warnings.Any(warning => warning.Kind == PdfWarningKind.SignatureBroken), "the program is told");
        Equal(PdfFinding.No, checker.Check(changed).Signatures.Single().FitsTheBytes);
        Assert.NotEmpty(checker.Check(changed).Problems);
    }

    [Fact]
    public static void ACommentThatAnotherProgramAddedAfterSigningIsNamedAndRead()
    {
        byte[] file = SignedFiles.Saved(SignedFiles.ByAnna(), [(SignedFiles.Page, SignedFiles.PageBody.Replace("10 0 R]", "10 0 R 40 0 R]")),
            (40, "<</Type /Annot /Subtype /FreeText /Contents (Paid) /Rect [20 250 200 280] /DA (/F1 12 Tf 0 g) /AP <</N 41 0 R>>>>"), (41, SignedFiles.Look("Not paid"))]);
        var checker = new PdfSignatureChecker([SignedFiles.Root]) { AcceptUnknownRevocation = true };
        Equal(PdfSignatureChanges.Comments, checker.Check(file).Signatures.Single().Changes);
        Assert.NotEmpty(checker.Check(file).Problems);
        var page = PdfDocument.Open(file).Pages[0];
        Equal("Paid", page.Comments.Last().Text);
        // What the page shows is another matter, and the way to see it is to read the page.
        Equal(1, page.ReadText().Find("Not paid").Count);
    }

    // A viewer that draws a text box anew takes its words from here.
    [Theory]
    [InlineData("/RC (<body><p>Paid</p></body>) /DS (font: 10pt Arimo)", "/RC (<body><p>Not paid</p></body>) /DS (font: 10pt Arimo)")]
    [InlineData("/RC (<body><p>Paid</p></body>) /DS (font: 10pt Arimo)", "/RC (<body><p>Paid</p></body>) /DS (font: 1pt Arimo)")]
    [InlineData("", "/RC (<body><p>Paid</p></body>)")]
    [InlineData("/RC 42 0 R", "/RC 43 0 R")]
    public static void FormattedTextThatIsChangedAfterSigningIsAChangeOfTheComment(string before, string after)
    {
        string Box(string entries) => $"<</Type /Annot /Subtype /FreeText /Contents (Paid) /Rect [20 250 200 280] /DA (/F1 12 Tf 0 g) {entries} /AP <</N 41 0 R>>>>";
        string page = SignedFiles.PageBody.Replace("10 0 R]", "10 0 R 40 0 R]");
        (int, string)[] formatted = [(41, SignedFiles.Look("Paid")), (42, RawPdf.Stream("", "<body><p>Paid</p></body>"u8.ToArray())), (43, RawPdf.Stream("", "<body><p>Not paid</p></body>"u8.ToArray()))];
        byte[] signed = new PdfSigner(SignedFiles.Anna) { FieldName = "anna" }.Sign(SignedFiles.Saved(SignedFiles.Unsigned(), [(SignedFiles.Page, page), (40, Box(before)), .. formatted]));
        var checker = new PdfSignatureChecker([SignedFiles.Root]) { AcceptUnknownRevocation = true };
        Equal(PdfSignatureChanges.None, checker.Check(signed).Signatures.Single().Changes);
        byte[] file = SignedFiles.Saved(signed, [(40, Box(after))], size: 80);
        Equal(PdfSignatureChanges.Comments, checker.Check(file).Signatures.Single().Changes, string.Join(" | ", checker.Check(file).Problems));
        Assert.NotEmpty(checker.Check(file).Problems);
    }

    [Fact]
    public static void TheBoxesOfThoseWhoSignedAreRead()
    {
        var doc = new Document { Title = "Lease", Language = "en-GB" };
        var section = doc.AddSection();
        section.AddParagraph(Words);
        section.AddSignatureField("tenant", "Signature of the tenant");
        section.AddSignatureField("landlord", "Signature of the landlord");
        var pdf = doc.Render();
        pdf.Pages[0].AddComment(new PdfRect(300, 500, 160, 30), new PdfComment(PdfCommentKind.Stamp, "Checked"));
        byte[] file = new PdfSigner(SignedFiles.Anna) { FieldName = "tenant" }.Sign(pdf.ToArray());
        file = TestOutput.Record(new PdfSigner(SignedFiles.Ben) { FieldName = "landlord" }.Sign(file));
        var report = new PdfSignatureChecker([SignedFiles.Root]) { AcceptUnknownRevocation = true, AcceptedChanges = PdfSignatureChanges.Signatures }.Check(file);
        Equal("", string.Join(" | ", report.Problems));
        var text = PdfDocument.Open(file).Pages[0].ReadText();
        foreach (string word in new[] { "Anna Example", "Ben Example", "Checked", "Signature of the tenant" }) True(text.Find(word).Count > 0, word + " in " + text.Text);
    }
}

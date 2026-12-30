using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Signing;

public static class SigningSamples
{
    public static void SignADocument()
    {
        #region Sample: SignADocument
        // A certificate made up here, to try it with: no viewer trusts it. A real
        // one comes from an issuer, mostly as a file with its key and a password:
        // X509CertificateLoader.LoadPkcs12FromFile("anna.pfx", password)
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Anna Example", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1));

        var doc = new Document { Title = "Agreement", Language = "en" };
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();
        section.AddHeading("Agreement");
        section.AddParagraph("Anna lets the garden shed to Ben for 20 euros a month.");
        section.AddParagraph("Ben may use it from 1 April 2027. Each of them can end this with a notice of a month.");

        var signer = new PdfSigner(certificate)
        {
            Reason = "I agree",
            Location = "Dublin",
            // In points from the top left corner of the first page. Without a box
            // the signature shows on no page and is as good.
            Box = new PdfSignatureBox(pageIndex: 0, new PdfRect(72, 200, 210, 60)),
        };
        // Signing is the last step: what is saved with NuxPdf afterwards is no longer signed.
        File.WriteAllBytes("agreement.pdf", signer.Sign(doc.Render().ToArray()));
        #endregion
    }

    public static void SignAboveALine()
    {
        #region Sample: SignAboveALine
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Anna Example", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1));

        var doc = new Document { Title = "Contract", Language = "en" };
        var section = doc.AddSection();
        section.AddHeading("Contract");
        section.AddParagraph("Anna paints the fence of Ben by 1 June, for 300 euros.");
        section.AddParagraph("The fence is 24 metres long. It is painted green, on both sides. Ben buys the paint, and Anna brings brushes and ladders.");

        // The signature line, at a fixed place measured from the edges of the page.
        var line = section.AddTextFrame(left: 72, top: 640, width: 220);
        line.HorizontalReference = FrameReference.Page;
        line.VerticalReference = FrameReference.Page;
        line.AddParagraph("Anna Example, painter").Borders = new Borders { Top = new PdfPen(PdfColor.Black, 0.75) };

        // The box ends 4 points above the line and is as wide as it.
        const double height = 56;
        var above = new PdfRect(line.Left, line.Top - 4 - height, 220, height);
        // The frame is on the last page, because it was added last.
        using var pdf = doc.Render();
        var signer = new PdfSigner(certificate) { Box = new PdfSignatureBox(pdf.Pages.Count - 1, above) };
        File.WriteAllBytes("contract-with-a-line.pdf", signer.Sign(pdf.ToArray()));
        #endregion
    }

    public static async Task SignWithAKeyElsewhere()
    {
        #region Sample: SignWithAKeyElsewhere
        // The key stands for one in a key service, which never gives it out.
        using var service = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Ben Example", service, HashAlgorithmName.SHA256);
        using var made = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1));

        // The program has the certificate without its key.
        using var certificate = X509CertificateLoader.LoadCertificate(made.RawData);
        var signer = new PdfSigner(certificate, async (hash, cancel) =>
        {
            await Task.Delay(10, cancel);           // here the program asks the service
            return service.SignHash(hash.Span);
        })
        {
            Box = new PdfSignatureBox(0, new PdfRect(310, 200, 210, 60))
            {
                Draw = (graphics, size) => graphics.DrawText("Ben Example\nTenant",
                    new PdfFont(PdfFontFamily.Tinos.Italic, 18), PdfColor.Black, new PdfRect(8, 6, size.Width - 16, size.Height - 12)),
            },
        };
        // The file is signed already. Nothing in it changes, so Anna's signature stays valid.
        byte[] signed = await signer.SignAsync(File.ReadAllBytes("agreement.pdf"));
        File.WriteAllBytes("agreement-signed-by-both.pdf", signed);
        #endregion
    }

    public static void SignAFileThatCameIn()
    {
        #region Sample: SignAFileThatCameIn
        using var key = RSA.Create(3072);
        var request = new CertificateRequest("CN=Carla Example", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1));

        try
        {
            // Written whole or not at all. The first file is not changed.
            new PdfSigner(certificate).Sign("contract.pdf", "contract-signed.pdf");
            Console.WriteLine("Signed.");
        }
        catch (PdfException refused)
        {
            // Damaged, locked by a signature it has, protected, or a form that viewers draw anew.
            Console.WriteLine("Not signed: " + refused.Message);
        }
        #endregion
    }

    public static async Task SignInFieldsWithATimestamp()
    {
        #region Sample: SignInFieldsWithATimestamp
        // Certificates made up here, to try it with. Real ones come from an issuer.
        using var anna = MadeUp("Anna Example");
        using var ben = MadeUp("Ben Example");

        // 1. The document, with a place for each signature. All fields are made before anybody signs.
        var doc = new Document { Title = "Lease", Language = "en" };
        var section = doc.AddSection();
        section.AddHeading("Lease");
        section.AddParagraph("Anna lets the garden shed to Ben for 20 euros a month.");
        section.AddParagraph("The rent is paid on the first day of the month. Ben keeps the shed dry and locked.");
        section.AddParagraph("Each of them can end the lease with a notice of three months.");
        section.AddTextField("start", "Start of the lease");
        section.AddSignatureField("landlord", "Signature of the landlord").Width = 240;
        var last = section.AddSignatureField("tenant", "Signature of the tenant");
        last.Width = 240;
        last.LocksForm = true;      // once Ben has signed, the start cannot be changed
        doc.Save("lease.pdf");

        // 2. Each signs in a field, found by its name, in any order.
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 100_000 };
        var signer = new PdfSigner(anna) { FieldName = "landlord", Timestamp = GetTimestamp };
        File.WriteAllBytes("lease-1.pdf", await signer.SignAsync(File.ReadAllBytes("lease.pdf")));

        signer = new PdfSigner(ben) { FieldName = "tenant", Timestamp = GetTimestamp };
        File.WriteAllBytes("lease-2.pdf", await signer.SignAsync(File.ReadAllBytes("lease-1.pdf")));

        // Sends the question to the time stamp server and returns the answer. NuxPdf checks it.
        async Task<byte[]> GetTimestamp(ReadOnlyMemory<byte> question, CancellationToken cancel)
        {
            using var body = new ReadOnlyMemoryContent(question);
            body.Headers.ContentType = new("application/timestamp-query");
            // Put the address of the service you have chosen here.
            using var answer = await http.PostAsync("https://timestamp.example.com", body, cancel);
            answer.EnsureSuccessStatusCode();
            return await answer.Content.ReadAsByteArrayAsync(cancel);
        }

        static X509Certificate2 MadeUp(string name)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            return new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1));
        }
        #endregion
    }

    public static void CheckASignedFile()
    {
        #region Sample: CheckASignedFile
        // The issuer whose word you take for who signed. It comes from the issuer
        // itself or from your own company, never from the file that is checked.
        using var root = X509CertificateLoader.LoadCertificateFromFile("company-root.cer");
        var checker = new PdfSignatureChecker([root])
        {
            // NuxPdf never goes online, so it cannot tell whether a certificate was
            // withdrawn. Without this line that is a problem of every signature.
            AcceptUnknownRevocation = true,
        };

        byte[] file = File.ReadAllBytes("received-signed.pdf");
        var report = checker.Check(file);
        var signers = report.Signatures.Where(one => !one.IsTimestamp)
            .Select(one => one.Certificate?.GetNameInfo(X509NameType.SimpleName, false)).ToList();

        if (report.Problems.Count > 0)
        {
            Console.WriteLine("Not accepted:");
            foreach (string problem in report.Problems) Console.WriteLine("- " + problem);
        }
        // Who signed is half of the check: anybody with a certificate of this issuer can sign,
        // and the box of a further signature can cover the text. So it has to be all of them, and nobody else.
        else if (!signers.ToHashSet().SetEquals(["Anna Example"]))
            Console.WriteLine("Not signed by Anna alone, but by " + string.Join(", ", signers));
        else
            Console.WriteLine("Signed by " + string.Join(", ", signers));

        // Worth knowing, and no reason to refuse the file: that it was saved again after signing, for one.
        foreach (string note in report.Notes) Console.WriteLine("Note: " + note);
        #endregion
    }
}

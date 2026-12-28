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
        doc.AddSection().AddParagraph("Anna lets the garden shed to Ben for 20 euros a month.");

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
}

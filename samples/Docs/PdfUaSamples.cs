using NuxPdf;

public static class PdfUaSamples
{
    public static void SayThatItIsPdfUa()
    {
        #region Sample: SayThatItIsPdfUa
        // A file that you have checked.
        var pdf = PdfDocument.Open("certificate.pdf");

        pdf.AddMetadata("http://www.aiim.org/pdfua/ns/id/", "pdfuaid", new Dictionary<string, string> { ["part"] = "1" });

        pdf.Save("certificate-ua.pdf");
        #endregion
    }
}

using NuxPdf;

public static class UntrustedFileSamples
{
    public static void OpenAFileYouDoNotTrust()
    {
        #region Sample: OpenAFileYouDoNotTrust
        try
        {
            var pdf = PdfDocument.Open("upload.pdf");
            Console.WriteLine($"The file has {pdf.Pages.Count} pages.");
        }
        catch (PdfPasswordException)
        {
            Console.WriteLine("The file needs a password.");
        }
        catch (PdfFormatException)
        {
            Console.WriteLine("The file is damaged, or it is not a PDF.");
        }
        catch (PdfNotSupportedException)
        {
            Console.WriteLine("The file uses protection or a feature NuxPdf cannot read.");
        }
        #endregion
    }

    public static async Task OpenAsynchronously()
    {
        #region Sample: OpenAsynchronously
        // A stream that must be read asynchronously, such as an uploaded file in ASP.NET Core.
        await using var upload = File.OpenRead("a.pdf");
        try
        {
            var pdf = await PdfDocument.OpenAsync(upload);
            Console.WriteLine($"The file has {pdf.Pages.Count} pages.");
        }
        catch (PdfFormatException)
        {
            Console.WriteLine("The file is damaged, or it is not a PDF.");
        }
        #endregion
    }

    public static void DamagedFiles()
    {
        #region Sample: DamagedFiles
        // A file that lost its end on the way here.
        byte[] upload = File.ReadAllBytes("cut-off.pdf");

        // Strict: a file that needs repair is refused.
        try
        {
            var accepted = PdfDocument.Open(upload, new PdfOpenOptions { Strict = true });
            accepted.Save("accepted.pdf");
            Console.WriteLine("The file is in order.");
        }
        catch (PdfFormatException e)
        {
            Console.WriteLine("Refused: " + e.Message);
        }

        // The default: NuxPdf repairs what it can, and says what it did.
        var pdf = PdfDocument.Open(upload);
        pdf.Save("repaired.pdf");

        // Saving has read every object, so the list is complete now.
        // A repair is damage of the file. A sound file can have notes too.
        Console.WriteLine($"{pdf.Pages.Count} pages, {pdf.Warnings.Count(warning => warning.IsRepair)} repairs.");
        foreach (PdfWarning warning in pdf.Warnings)
            Console.WriteLine($"{(warning.IsRepair ? "Repair" : "Note")}, {warning.Kind}: {warning.Message}");
        #endregion
    }
}

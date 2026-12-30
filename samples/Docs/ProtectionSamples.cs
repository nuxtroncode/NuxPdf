using NuxPdf;
using NuxPdf.Layout;

public static class ProtectionSamples
{
    public static void ProtectWithAPassword()
    {
        #region Sample: ProtectWithAPassword
        var doc = new Document { Title = "Confidential" };
        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();
        section.AddHeading("The old mill");
        section.AddParagraph("For your eyes only.");
        section.AddParagraph("The board has agreed to buy it. We offer 240,000, and go up to 265,000.");

        var pdf = doc.Render();
        // The user password opens the file. "" lets anyone open it.
        // The owner password is needed to change the file or to lift the limits.
        // Print alone may give a print of low quality.
        pdf.Security.Encrypt(
            userPassword: "open-me",
            ownerPassword: "change-me",
            PdfPermissions.Print | PdfPermissions.PrintHighQuality | PdfPermissions.ExtractForAccessibility);
        pdf.Save("protected.pdf");
        #endregion
    }

    public static void OpenAProtectedFile()
    {
        #region Sample: OpenAProtectedFile
        // Open with the owner password to be able to save the file or copy its pages.
        var pdf = PdfDocument.Open("protected.pdf", password: "change-me");
        Console.WriteLine($"{pdf.Pages.Count} page(s), {pdf.Security.Algorithm}, {pdf.Security.KeyLength} bit.");

        // Saved as it is, the copy keeps the passwords, the permissions
        // and the encryption of the file.
        pdf.Save("still-protected.pdf");

        // Encrypt replaces the protection; RemoveEncryption takes it off.
        pdf.Security.Encrypt(
            userPassword: "",
            ownerPassword: "a-new-owner-password",
            PdfPermissions.Print);
        pdf.Save("protected-again.pdf");
        #endregion
    }

    public static void MergeAProtectedFile()
    {
        #region Sample: MergeAProtectedFile
        var merged = PdfDocument.Merge(
            PdfDocument.Open("protected.pdf", password: "change-me"),
            PdfDocument.Open("a.pdf"));

        // The pages of protected.pdf do not take its protection with them,
        // and the merged file is not saved until you say how to protect it.
        try
        {
            merged.Save("joined.pdf");
        }
        catch (InvalidOperationException)
        {
            Console.WriteLine("Nothing was saved: call Encrypt or RemoveEncryption first.");
        }

        merged.Security.Encrypt(
            userPassword: "open-joined",
            ownerPassword: "change-joined",
            PdfPermissions.Print);
        merged.Save("joined-protected.pdf");
        #endregion
    }

    public static void AWrongPassword()
    {
        #region Sample: AWrongPassword
        try
        {
            PdfDocument.Open("protected.pdf", password: "a guess");
        }
        catch (PdfPasswordException)
        {
            Console.WriteLine("That is not the password.");
        }
        #endregion
    }
}

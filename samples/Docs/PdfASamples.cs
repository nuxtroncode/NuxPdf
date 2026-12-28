using NuxPdf;
using NuxPdf.Layout;

public static class PdfASamples
{
    public static void SaveAsPdfA()
    {
        #region Sample: SaveAsPdfA
        var doc = new Document { Title = "Annual report", Language = "en-GB", PdfA = PdfALevel.A2u };
        var section = doc.AddSection();
        section.AddHeading("Annual report");
        section.AddParagraph("To be kept for ten years.");

        doc.Save("annual-report-kept.pdf");
        #endregion
    }

    public static void AttachInvoiceDataFromAFile()
    {
        #region Sample: AttachInvoiceDataFromAFile
        // The invoice as XML, which another program made. Its bytes go into the PDF as they are.
        const string file = "invoice-data.xml";
        byte[] data = File.ReadAllBytes(file);
        DateTimeOffset changed = File.GetLastWriteTime(file);

        var doc = new Document { Title = "Invoice 2027-0042", Language = "en-GB", PdfA = PdfALevel.A3u };
        doc.AddSection().AddHeading("Invoice 2027-0042");   // and the rest of the page, with what the XML says

        PdfDocument pdf = doc.Render();
        // The name in the PDF is the one that the standard gives, whatever the file is called on your disk.
        pdf.AttachFile("factur-x.xml", data, "text/xml", PdfAttachmentRelationship.Alternative, "The invoice as data", modified: changed);
        pdf.AddMetadata("urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#", "fx", new Dictionary<string, string>
        {
            ["DocumentType"] = "INVOICE",
            ["DocumentFileName"] = "factur-x.xml",
            ["Version"] = "1.0",
            ["ConformanceLevel"] = "EN 16931",   // the profile that the XML names
        });
        pdf.Save("invoice-with-data.pdf");
        #endregion
    }

    public static void WhatIsInTheWay()
    {
        #region Sample: WhatIsInTheWay
        var pdf = new PdfDocument { PdfA = PdfALevel.A2u };
        var page = pdf.AddPage(PageSize.A4);
        // Helvetica is one of the standard fonts, which a viewer brings and the file does not hold.
        page.Graphics.DrawString("Minutes of the meeting", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 72, 72);
        pdf.Security.Encrypt("open-me", "change-me");

        try
        {
            pdf.Save("minutes.pdf");
        }
        catch (InvalidOperationException e)
        {
            Console.WriteLine(e.Message);
        }
        #endregion
    }
}

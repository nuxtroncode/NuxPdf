using NuxPdf;
using NuxPdf.Layout;

public static class AccessibilitySamples
{
    public static void AnAccessibleDocument()
    {
        #region Sample: AnAccessibleDocument
        var doc = new Document
        {
            // What a screen reader announces first.
            Title = "Enrollment report",
            // So the text is read in the right language.
            Language = "en-US",
            // Saving then names what is missing, and the file says that it is PDF/UA.
            PdfUA = PdfUALevel.UA1,
        };
        var section = doc.AddSection();

        // Real headings, not paragraphs in bold.
        section.AddHeading("Enrollment report");
        section.AddHeading("By college", level: 2);

        // Say what the picture tells, not what it is.
        section.AddImage(PdfImage.FromFile("chart.png"), width: 200,
            altText: "Bar chart: Engineering has 412 students and Science has 187.");

        var table = section.AddTable();
        table.AddColumn();
        table.AddColumn(80, TextAlignment.Right);
        // A header row is marked as header cells for a screen reader.
        table.AddHeaderRow("College", "Students");
        table.AddRow("Engineering", "412");
        table.AddRow("Science", "187");

        doc.Save("accessible.pdf");
        #endregion
    }

    public static void WithoutTags()
    {
        #region Sample: WithoutTags
        // Smaller and faster to make, but a screen reader gets no structure from it.
        var doc = new Document { Title = "Scratch", Tagged = false };
        doc.AddSection().AddParagraph("A file that only a program will read.");
        doc.Save("untagged.pdf");
        #endregion
    }

    public static void TagWhatYouDraw()
    {
        #region Sample: TagWhatYouDraw
        var pdf = new PdfDocument { Language = "en-US" };
        pdf.Info.Title = "Certificate";
        var g = pdf.AddPage(PageSize.Letter).Graphics;

        // An element of the structure, and what is drawn between Begin and End belongs to it.
        var heading = pdf.Structure.Root.AddChild("H1");
        g.BeginMarkedContent(heading);
        g.DrawString("Certificate", new PdfFont(PdfFontFamily.Arimo.Bold, 24), PdfColor.Black, 72, 90);
        g.EndMarkedContent();

        // Decoration, which a screen reader skips.
        g.BeginArtifact();
        g.DrawLine(PdfPen.Black(), 72, 100, 540, 100);
        g.EndMarkedContent();

        // A picture needs a description.
        var figure = pdf.Structure.Root.AddChild("Figure");
        figure.AltText = "Seal of the association";
        g.BeginMarkedContent(figure);
        g.DrawImage(PdfImage.FromFile("logo.png"), 72, 120, width: 120);
        g.EndMarkedContent();

        pdf.Save("certificate.pdf");
        #endregion
    }
}

using NuxPdf;

public static class PageOnPageSamples
{
    public static void APageOnAPage()
    {
        #region Sample: APageOnAPage
        // A letterhead under every page of a letter.
        var letter = PdfDocument.Open("our-letter.pdf");
        var paper = PdfDocument.Open("letterhead.pdf").Pages[0];
        foreach (var page in letter.Pages)
        {
            using var g = page.CreateGraphics(PdfContentLayer.Under);
            // As large as fits, in its own shape: a letterhead of another size is not stretched, and nothing of it is cut off.
            double width = Math.Min(page.Width, paper.Width * page.Height / paper.Height);
            g.DrawPage(paper, (page.Width - width) / 2, 0, width);
        }
        letter.Save("on-letterhead.pdf");

        // Two pages to a sheet, one above the other, each as large as fits.
        var slides = PdfDocument.Open("slides.pdf");
        var handout = new PdfDocument();
        for (int i = 0; i < slides.Pages.Count; i++)
        {
            if (i % 2 == 0) handout.AddPage(PageSize.A4);
            var (sheet, slide) = (handout.Pages[^1], slides.Pages[i]);
            double half = sheet.Height / 2, edge = PdfUnit.Mm(10);
            // A wide slide is as wide as the sheet allows, and a high one as high as its half.
            double scale = Math.Min((sheet.Width - 2 * edge) / slide.Width, (half - 2 * edge) / slide.Height);
            double width = slide.Width * scale, height = slide.Height * scale;
            sheet.Graphics.DrawPage(slide, (sheet.Width - width) / 2, i % 2 * half + (half - height) / 2, width, height);
        }
        handout.Save("two-to-a-sheet.pdf");
        #endregion
    }
}

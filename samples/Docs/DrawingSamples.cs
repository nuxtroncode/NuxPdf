using NuxPdf;

public static class DrawingSamples
{
    public static void FitTextIntoABox()
    {
        #region Sample: FitTextIntoABox
        var pdf = new PdfDocument();
        var g = pdf.AddPage(new PageSize(294, 288)).Graphics;
        // Text is measured by drawing it on a page that is never saved.
        var trial = new PdfDocument().AddPage(PageSize.Letter).Graphics;

        string name = "The Honourable Society of Example Valley Residents";
        string[] texts = ["Ada Winter", name, string.Join(" and ", Enumerable.Repeat(name, 9))];
        for (int i = 0; i < texts.Length; i++)
        {
            var box = new PdfRect(72, 72 + i * 60, 150, 40);
            g.DrawRectangle(PdfPen.Black(0.5), null, box.X, box.Y, box.Width, box.Height);
            DrawFitted(texts[i], PdfFontFamily.Arimo.Regular, largest: 14, smallest: 7, box);
        }
        pdf.Save("fitted.pdf");

        void DrawFitted(string text, PdfFontFace face, double largest, double smallest, PdfRect box)
        {
            // Wrapped at the largest size, and smaller while a word is too wide or the lines are too many.
            var font = new PdfFont(face, largest);
            while (font.Size > smallest && (!Fits(text) || text.Split(' ', '\n').Any(word => font.MeasureWidth(word) > box.Width)))
            {
                font = new PdfFont(face, Math.Max(smallest, font.Size - 0.5));
            }

            // Still too much at the smallest size: as much as fits, with three dots.
            if (!Fits(text))
            {
                int fits = 0, tooMany = text.Length;
                while (tooMany - fits > 1)
                {
                    int half = (fits + tooMany) / 2;
                    if (Fits(text[..half] + "...")) fits = half; else tooMany = half;
                }
                text = text[..fits].TrimEnd() + "...";
            }
            g.DrawText(text, font, PdfColor.Black, box);

            bool Fits(string some) => trial.DrawText(some, font, PdfColor.Black, box) <= box.Height;
        }
        #endregion
    }

    public static void DrawOnAPage()
    {
        #region Sample: DrawOnAPage
        var pdf = new PdfDocument();
        pdf.Info.Title = "Drawing";
        var page = pdf.AddPage(PageSize.Letter);

        // Positions are in points from the top-left corner. y grows downwards.
        var g = page.Graphics;

        // The outline, the fill, then x, y, width and height.
        var yellow = PdfColor.FromHex("#FFE08A");
        g.DrawRectangle(PdfPen.Black(), yellow, 72, 72, 200, 80);

        var heading = new PdfFont(PdfFontFamily.Arimo.Bold, 18);
        g.DrawString("Hello", heading, PdfColor.Black, 84, 120);

        g.DrawLine(new PdfPen(PdfColor.Blue, 2), 72, 170, 272, 170);

        // No outline, only a fill.
        g.DrawEllipse(null, PdfColor.Green, 300, 72, 80, 80);

        // Text in a box is wrapped to the width of the box.
        var body = new PdfFont(PdfFontFamily.Arimo.Regular, 11);
        g.DrawText(
            "Text in a box is wrapped to its width, and can be aligned or justified.",
            body, PdfColor.Black, new PdfRect(72, 190, 200, 100), TextAlignment.Justify);

        g.DrawImage(PdfImage.FromFile("logo.png"), 72, 300, width: 150);

        // A bookmark in the viewer's side panel.
        pdf.Outline.Add("First page", page);

        pdf.Save("drawing.pdf");
        #endregion
    }

    public static void ANameInAnyScript()
    {
        #region Sample: ANameInAnyScript
        var fonts = new PdfFontCollection().AddFolder("fonts");
        // A bold face, and the bold face of another family for the characters it lacks.
        var font = new PdfFont(PdfFontFamily.Arimo.Bold, 28).WithFallback(fonts.GetFace("DejaVu Sans", bold: true));

        var pdf = new PdfDocument();
        var badge = new PageSize(PdfUnit.Mm(90), PdfUnit.Mm(55));
        foreach (string name in new[] { "Ada Winter", "Գրիգոր ✓" })
        {
            var g = pdf.AddPage(badge).Graphics;
            // Measured in the fonts that it is drawn in, so it is in the middle.
            g.DrawString(name, font, PdfColor.Black, (badge.Width - g.MeasureString(name, font).Width) / 2, 85);
        }
        pdf.Save("badges.pdf");
        #endregion
    }

    public static void MeasureAndPlaceText()
    {
        #region Sample: MeasureAndPlaceText
        var pdf = new PdfDocument();
        var page = pdf.AddPage(PageSize.A4);
        var g = page.Graphics;
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 12);

        // Measure a line first, to end it 20 mm from the right edge of the page.
        string text = "Invoice 2027-0042";
        double x = page.Width - PdfUnit.Mm(20) - g.MeasureString(text, font).Width;
        g.DrawString(text, font, PdfColor.Black, x, PdfUnit.Mm(25));

        // A link over an area of the page.
        g.DrawString("www.nuxpdf.com", font, PdfColor.Blue, PdfUnit.Mm(20), PdfUnit.Mm(40));
        var area = new PdfRect(PdfUnit.Mm(20), PdfUnit.Mm(36), 100, 16);
        page.AddLink(area, "https://www.nuxpdf.com");

        pdf.Save("measured.pdf");
        #endregion
    }
}

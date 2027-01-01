using NuxPdf;
using NuxPdf.Layout;

public static class FontSamples
{
    public static void AFontThatHasTheCharacters()
    {
        #region Sample: AFontThatHasTheCharacters
        var fonts = new PdfFontCollection().AddFolder("fonts");
        // Text in Arimo, and what Arimo lacks from DejaVu Sans. Make the family once and keep it.
        var text = PdfFontFamily.Arimo.WithFallback(fonts.GetFamily("DejaVu Sans"));

        var doc = new Document { Title = "Guests", Font = text };
        var table = doc.AddSection().AddTable();
        table.AddHeaderRow("Name", "Paid");
        table.AddRow("Ada Winter", "✓");
        table.AddRow("Գրիգոր (Grigor)", "✓");
        table.AddRow("山田", "–");
        doc.Save("guests.pdf");

        // Neither font has the Japanese name: there it needs one more.
        foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
        #endregion
    }

    public static void FontsOfThreeLanguages()
    {
        #region Sample: FontsOfThreeLanguages
        var doc = new Document { Title = "Invoices", Language = "en-GB" };
        // Each is from the package of its name, NuxPdf.Fonts.Georgian and so on, and they stand behind the font of the document.
        doc.Font = PdfFontFamily.Arimo.WithFallback(PdfFontFamily.Georgian, PdfFontFamily.Armenian, PdfFontFamily.Amharic);

        doc.PageSetup.Size = new PageSize(595, 421);    // half an A4 sheet
        var section = doc.AddSection();
        section.AddHeading("The word invoice in three languages");
        var table = section.AddTable();
        table.CellPadding = 8;
        table.AddHeaderRow("Language", "Word");
        table.AddRow("Georgian", "ინვოისი");
        table.AddRow("Armenian", "Հաշիվ");
        table.AddRow("Amharic", "ደረሰኝ");
        doc.Save("invoices-in-three-languages.pdf");
        #endregion
    }

    public static void ASignThatTheBoldFaceLacks()
    {
        #region Sample: ASignThatTheBoldFaceLacks
        var fonts = new PdfFontCollection().AddFolder("fonts");
        // First the family with both its faces, and last its regular face alone, for what the bold one lacks.
        var signs = fonts.GetFamily("DejaVu Sans");
        var signsOfTheRegularFace = new PdfFontFamily(fonts.GetFace("DejaVu Sans"));

        var doc = new Document { Title = "Equations" };
        doc.Font = PdfFontFamily.Arimo.WithFallback(signs, signsOfTheRegularFace);
        var section = doc.AddSection();
        // A heading is bold. DejaVu Sans Bold has the check mark, and lacks the letter 𝖠.
        section.AddHeading("The matrix 𝖠 ✓");
        section.AddParagraph("Here 𝖠 is a matrix with as many rows as columns.");

        doc.Save("equations.pdf");
        #endregion
    }

    public static void BuiltInFonts()
    {
        #region Sample: BuiltInFonts
        var doc = new Document { Title = "Fonts" };
        // A serif font for the whole document.
        doc.Font = PdfFontFamily.Tinos;
        doc.FontSize = 12;

        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();
        section.AddParagraph("Body text in Tinos.");
        section.AddParagraph()
            .AddText("A word in ")
            .AddText("Arimo", new TextStyle { Font = PdfFontFamily.Arimo })
            .AddText(" and some code in ")
            .AddText("Cousine", new TextStyle { Font = PdfFontFamily.Cousine })
            .AddText(".");

        foreach (var family in new[] { PdfFontFamily.Arimo, PdfFontFamily.Tinos, PdfFontFamily.Cousine })
            section.AddParagraph("Boats, buoys and 1,204 berths").TextStyle = new TextStyle { Font = family, FontSize = 24 };
        
        doc.Save("fonts.pdf");
        #endregion
    }

    public static void AFontOfYourOwn()
    {
        #region Sample: AFontOfYourOwn
        // When the application starts: one collection, with the folder that holds its font files.
        var fonts = new PdfFontCollection();
        fonts.AddFolder("fonts");

        // For any document, at any time: ask for a family by its name.
        var doc = new Document { Title = "A font of your own" };
        doc.Font = fonts.GetFamily("DejaVu Sans");

        doc.PageSetup.Size = new PageSize(612, 396);    // half a Letter sheet
        var section = doc.AddSection();
        section.AddParagraph()
            .AddText("Regular and ")
            .AddBold("bold")
            .AddText(" come from the two files.");
        // The folder has no italic file, so italic is the regular face, slanted.
        section.AddParagraph().AddItalic("Italic is made from the regular file.");

        foreach (double size in new double[] { 14, 20, 28, 36 })
            section.AddParagraph("Boats, buoys and berths").TextStyle = new TextStyle { FontSize = size };
        
        doc.Save("own-font.pdf");
        #endregion
    }

    public static void AFontNameThatIsNotThere()
    {
        #region Sample: AFontNameThatIsNotThere
        var fonts = new PdfFontCollection().AddFolder("fonts");
        try
        {
            var doc = new Document { Font = fonts.GetFamily("Deja Vu Sans") };
        }
        catch (PdfFontNotFoundException e)
        {
            Console.WriteLine(e.Message);
        }
        #endregion
    }

    public static void AFontFileYouDoNotTrust()
    {
        #region Sample: AFontFileYouDoNotTrust
        var fonts = new PdfFontCollection();
        try
        {
            // The name is for the message. For a file there is AddFile, which names the file.
            fonts.AddBytes(File.ReadAllBytes("upload.ttf"), "the font of customer 12");
            Console.WriteLine("The font is registered.");
        }
        catch (PdfNotSupportedException e)
        {
            // Not a font, damaged, or of a kind NuxPdf does not read. The message says which.
            Console.WriteLine(e.Message);
        }
        #endregion
    }

    public static void DrawWithAFontOfYourOwn()
    {
        #region Sample: DrawWithAFontOfYourOwn
        var fonts = new PdfFontCollection().AddFolder("fonts");

        var pdf = new PdfDocument();
        var g = pdf.AddPage().Graphics;
        // A family name, a size in points and a style give the font to draw with.
        g.DrawString("Drawn in bold", fonts.GetFont("DejaVu Sans", 14, bold: true), PdfColor.Black, 72, 72);
        // The folder has no italic file, so this is drawn with the regular face, slanted.
        g.DrawString("Drawn in italic", fonts.GetFont("DejaVu Sans", 14, italic: true), PdfColor.Black, 72, 96);

        pdf.Save("own-font-drawn.pdf");
        #endregion
    }

    public static void AFontFromItsFiles()
    {
        #region Sample: AFontFromItsFiles
        // Load a family once and keep it. Every document can share it.
        var dejaVu = PdfFontFamily.FromFiles("fonts/DejaVuSans.ttf", bold: "fonts/DejaVuSans-Bold.ttf");

        var doc = new Document { Title = "A font from its files", Font = dejaVu };
        doc.AddSection().AddParagraph().AddText("Regular and ").AddBold("bold");

        doc.Save("font-files.pdf");
        #endregion
    }
}

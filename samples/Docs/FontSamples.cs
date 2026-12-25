using NuxPdf;
using NuxPdf.Layout;

public static class FontSamples
{
    public static void AFontThatHasTheCharacters()
    {
        #region Sample: AFontThatHasTheCharacters
        var fonts = new PdfFontCollection().AddFolder("fonts");
        // The first that has every character of a name is taken.
        PdfFontFamily[] families = [PdfFontFamily.Arimo, fonts.GetFamily("DejaVu Sans")];

        var doc = new Document { Title = "Guests", Font = families[0] };
        var section = doc.AddSection();
        foreach (string name in new[] { "Ada Winter", "Գրիգոր", "山田" })
        {
            // Ask the face that is used: Regular here, Bold for bold text.
            var family = families.FirstOrDefault(family => family.Regular.CanDisplay(name));
            if (family is null) Console.WriteLine($"No font has every character of {name}.");
            section.AddParagraph().AddText(name, new TextStyle { Font = family });
        }
        doc.Save("guests.pdf");
        #endregion
    }

    public static void BuiltInFonts()
    {
        #region Sample: BuiltInFonts
        var doc = new Document { Title = "Fonts" };
        // A serif font for the whole document.
        doc.Font = PdfFontFamily.Tinos;
        doc.FontSize = 12;

        var section = doc.AddSection();
        section.AddParagraph("Body text in Tinos.");
        section.AddParagraph()
            .AddText("A word in ")
            .AddText("Arimo", new TextStyle { Font = PdfFontFamily.Arimo })
            .AddText(" and some code in ")
            .AddText("Cousine", new TextStyle { Font = PdfFontFamily.Cousine })
            .AddText(".");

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

        var section = doc.AddSection();
        section.AddParagraph()
            .AddText("Regular and ")
            .AddBold("bold")
            .AddText(" come from the two files.");
        // The folder has no italic file, so italic is the regular face, slanted.
        section.AddParagraph().AddItalic("Italic is made from the regular file.");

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

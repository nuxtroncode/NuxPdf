using System.Text;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>What happens to an array after it was given: all are copied but the one of a file that is opened, and the guide says so.</summary>
public static class GivenBytesTests
{
    [Fact]
    public static void PicturesFontsAndAttachedFilesAreCopiedWhenTheyAreGiven()
    {
        Assert.Equal(Made(clear: false), Made(clear: true));

        static byte[] Made(bool clear)
        {
            byte[] picture = File.ReadAllBytes(Asset("logo.png")), photo = File.ReadAllBytes(Asset("jpg-orient1.jpg"));
            byte[] font = File.ReadAllBytes(Asset("DejaVuSans.ttf")), attached = Encoding.UTF8.GetBytes("month;total\n1;120\n");
            var pdf = new PdfDocument { Reproducible = true };
            var (image, jpeg, face) = (PdfImage.FromBytes(picture), PdfImage.FromBytes(photo), PdfFontFace.FromBytes(font));
            pdf.AttachFile("sales.csv", attached);
            if (clear) foreach (byte[] given in new[] { picture, photo, font, attached }) Array.Clear(given);
            var page = pdf.AddPage();
            page.Graphics.DrawImage(image, 10, 10, 50, 50);
            page.Graphics.DrawImage(jpeg, 100, 10, 50, 50);
            page.Graphics.DrawString("Text", new PdfFont(face, 12), PdfColor.Black, 10, 100);
            return pdf.ToArray();
        }
    }

    [Fact]
    public static void TheGuideSaysWhereItTellsOfBytesThatTheArrayOfAnOpenedFileIsNotCopied()
    {
        // It is so: the pages are read from the array when they are asked for.
        byte[] file = File.ReadAllBytes(Asset("form.pdf"));
        var pdf = PdfDocument.Open(file);
        var ofACopy = PdfDocument.Open(file.ToArray());
        string text = PdfDocument.Open(file.ToArray()).Pages[0].ReadText().ToString()!;
        Array.Clear(file);
        Assert.Equal(text, ofACopy.Pages[0].ReadText().ToString());
        Assert.NotEqual(ofACopy.ToArray().Length, pdf.ToArray().Length);

        string guide = File.ReadAllText(Path.Combine(GuideSamples.PagesFolder, "existing-pdfs.md"));
        int bytes = guide.IndexOf("`PdfDocument.Open` takes a path, a stream or bytes.", StringComparison.Ordinal);
        int said = guide.IndexOf("**An array that you give to `Open` is not copied**", StringComparison.Ordinal);
        Assert.InRange(said - bytes, 1, 200);
    }
}

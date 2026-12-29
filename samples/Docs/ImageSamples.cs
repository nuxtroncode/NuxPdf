using NuxPdf;
using NuxPdf.Layout;

public static class ImageSamples
{
    public static void ImagesInADocument()
    {
        #region Sample: ImagesInADocument
        var doc = new Document { Title = "Images" };
        var section = doc.AddSection();

        // PNG or JPEG. The height follows from the width.
        var logo = PdfImage.FromFile("logo.png");
        section.AddImage(logo, width: 150, altText: "Northwind Traders logo");

        var harbour = PdfImage.FromFile("photo.jpg");
        var photo = section.AddImage(harbour, width: 300, altText: "The harbour at sunrise");
        photo.Alignment = TextAlignment.Center;
        photo.SpaceBefore = 12;

        doc.Save("images.pdf");
        #endregion
    }

    public static void ImagesFromBytes()
    {
        #region Sample: ImagesFromBytes
        // From a database, an upload or a web request.
        // For a stream there is PdfImage.FromStream.
        byte[] data = File.ReadAllBytes("logo.png");
        var image = PdfImage.FromBytes(data);

        var doc = new Document { Title = "Letter" };
        var section = doc.AddSection();
        section.Header.AddImage(image, width: 90, altText: "Northwind Traders logo");
        section.AddParagraph("One image can be used many times. It is stored once.");
        section.AddImage(image, width: 40, altText: "Northwind Traders logo");

        doc.Save("letter.pdf");
        #endregion
    }

    public static void SmallerPhotos()
    {
        #region Sample: SmallerPhotos
        // Photos of a phone are far finer than paper or a screen can show.
        var doc = new Document { Title = "Site visit", MaxImageResolution = 200 };
        var section = doc.AddSection();
        section.AddHeading("Site visit");
        section.AddImage(PdfImage.FromFile("site.jpg"), width: 220, altText: "The north wall");

        doc.Save("site-visit.pdf");

        // A damaged photo is in the file as it was given, and a warning says so.
        foreach (var warning in doc.Warnings) Console.WriteLine(warning.Message);
        #endregion
    }

    public static void AnImageYouDoNotTrust()
    {
        #region Sample: AnImageYouDoNotTrust
        // What this application takes from people it does not know: pictures of up to 8 million
        // pixels, and 32 MB when decoded, which is that many pixels in colour with transparency.
        // Without limits of your own, NuxPdf allows 100 million pixels and 128 MB.
        var limits = new PdfImageOptions { MaxPixels = 8_000_000, MaxDecodedSize = 32 * 1024 * 1024 };
        try
        {
            var image = PdfImage.FromFile("upload.png", limits);
            Console.WriteLine($"The image is {image.PixelWidth} by {image.PixelHeight} pixels.");
        }
        catch (PdfNotSupportedException e)
        {
            // Not a PNG or JPEG image, damaged, or beyond a limit. The message says which.
            Console.WriteLine(e.Message);
        }
        #endregion
    }
}

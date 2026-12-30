using NuxPdf.Imaging.Shrinking;
using NuxPdf.Objects;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

// Pictures that are made smaller when the document is saved (NUXPDF-246).
public sealed partial class PdfDocument
{
    /// <summary>
    /// The most dots per inch that a picture needs in the saved file, at the size it is shown in, such as 200 for a report that is read on a screen and printed in an
    /// office. Pictures that are finer are made smaller when the document is saved. Null, the default, leaves every picture as it is.
    /// </summary>
    /// <remarks>
    /// <para>A photo of a phone has 12 million pixels or more and is often shown a few inches wide. With 200 it takes a tenth of its bytes or less, and looks the same on a screen
    /// and on office paper. A picture that is shown several times is in the file once, fine enough for the largest.</para>
    /// <para>Photos (JPEG) are written anew with a quality of 85 of 100, and PNG pictures without loss. Colours stay as they are: like those of every picture they are taken as sRGB.
    /// The bytes of a colour profile stay in the JPEG data, but no viewer uses them, so a photo in a wider colour space, such as Display P3 of a phone, can look a little less strong.
    /// Left as they are: pictures that have less than a quarter too many dots each way, that take fewer than 100,000 bytes, or that would not get smaller; CMYK; PNG pictures with
    /// transparency, a palette, 16 bits, or fewer than 8; SVG pictures with the photos inside them; and pictures of files that were opened. A damaged photo is left as it is too, and <see cref="Warnings"/> says so
    /// (<see cref="PdfWarningKind.ImageIncomplete"/>).</para>
    /// <para>Do not set it where the reader has to zoom in, as into the photos of an inspection or a claim, drawings and screenshots: what is taken out is gone from the file.</para>
    /// <para>The <see cref="PdfImage"/> itself does not change, so the document can be saved again with another value. <see cref="Merge(PdfDocument[])"/> keeps the value where all documents have the same.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var pdf = new PdfDocument { MaxImageResolution = 200 };
    /// pdf.AddPage().Graphics.DrawImage(PdfImage.FromFile("photo.jpg"), 50, 50, 300);
    /// pdf.Save("report.pdf");
    /// </code>
    /// </example>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 36, above 100,000 or not a number.</exception>
    public double? MaxImageResolution { get => _maxImageResolution; set => _maxImageResolution = CheckResolution(value, nameof(value)); }
    private double? _maxImageResolution;

    internal static double? CheckResolution(double? value, string parameter) =>
        value is null or (>= 36 and <= 100_000) ? value : throw new ArgumentOutOfRangeException(parameter, value, Say(
            $"The most dots per inch of a picture is {value}, and it has to be from 36 to 100,000: 150 to 200 is usual for a screen and an office printer, and 300 for a printing press. Null leaves the pictures as they are."));

    /// <summary>What became of a picture the last time: the size in pixels it was made for, and its object, or why it was not read to its end. Neither where it would not get smaller.</summary>
    private sealed record SmallerImage(int Width, int Height, PdfRef? Made, JpegNotReadException? NotRead);

    private readonly Dictionary<PdfImage, SmallerImage> _smallerImages = new();

    /// <summary>
    /// Makes the pictures smaller that have more dots than are asked for, those that a call before this one has not made. What came out is written by the save.
    /// </summary>
    /// <returns>What is written in place of each picture, and what there is to tell of those that could not be read, in the order of the pages.</returns>
    internal (Dictionary<PdfImage, PdfRef> Made, List<(PdfImage Image, int Page, string Message)> NotRead) MakeImagesSmaller()
    {
        var made = new Dictionary<PdfImage, PdfRef>();
        var notRead = new List<(PdfImage, int, string)>();
        if (MaxImageResolution is not { } most) return (made, notRead);

        // The largest size of each picture on any page, and the first page it is on.
        var shown = new Dictionary<PdfImage, (double Width, double Height, int Page)>();
        var inOrder = new List<PdfImage>();
        for (int i = 0; i < _pages.Count; i++)
        {
            if (_pages[i].DrawnImages is not { } drawn) continue;
            double unit = _pages[i].Dict.GetNumber("UserUnit") is { } given and > 0 ? given : 1;
            foreach (var (image, size) in drawn)
            {
                if (!shown.TryGetValue(image, out var other)) { other = (0, 0, i + 1); inOrder.Add(image); }
                shown[image] = (Math.Max(other.Width, size.Width * unit), Math.Max(other.Height, size.Height * unit), other.Page);
            }
        }
        var memory = new JpegMemory();
        foreach (var image in inOrder)
        {
            var (across, down, page) = shown[image];
            if (image.SizeFor(across, down, most) is not var (width, height)) continue;
            if (!_smallerImages.TryGetValue(image, out var last) || (last.Width, last.Height) != (width, height))
            {
                PdfRef? smaller = null;
                JpegNotReadException? why = null;
                try { smaller = image.CreateSmaller(width, height, memory); }
                // Thrown by JpegReader alone, where the data of the photo is wrong or would take too much. The photo is then written as it was given.
                catch (JpegNotReadException e) { why = e; }
                _smallerImages[image] = last = new(width, height, smaller, why);
            }
            if (last.Made is not null) made[image] = last.Made;
            if (last.NotRead is { } because)
                notRead.Add((image, page, Say($"Page {page}: A JPEG picture of {image.PixelWidth:N0} by {image.PixelHeight:N0} pixels was not made smaller, because {because.Message}. It is in the file as it was given")
                    + (because.IsDamaged ? ", and a viewer may show only a part of it. Look at the picture, and save it anew with another program if it is not whole." : ". Save it as an ordinary (baseline) JPEG picture with another program, or smaller.")));
        }
        return (made, notRead);
    }
}

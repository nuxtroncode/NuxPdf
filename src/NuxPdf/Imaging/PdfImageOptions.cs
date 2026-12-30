namespace NuxPdf;

/// <summary>
/// How large an image may be for <see cref="PdfImage"/> to load it, and the fonts for the text of an SVG image. An image beyond a limit is refused with
/// <see cref="PdfNotSupportedException"/> before any of its pixels are read; the message gives the size that was
/// found, the limit, and the property to raise.
/// </summary>
/// <remarks>
/// <para>
/// The header of an image says how large the picture is, and nothing stops a file of a few hundred bytes from
/// claiming thousands of millions of pixels. A PNG file can also be a few hundred kilobytes of compressed data
/// that expand to gigabytes. The limits are what such a file runs into.
/// </para>
/// <para>
/// The defaults let through what documents are made of: scans of sheets up to A3, and photos as cameras take
/// them. They do not make an image cheap. A PNG image that is grey with 1 to 8 bits or RGB with 8 bits a
/// channel, has no transparency channel and is not interlaced, goes into the PDF with the compressed data of its
/// file when one pass finds that data in order, at a cost that goes with the file. Every other PNG image, and one
/// whose data is not in order, is decoded and compressed again for the PDF, a few
/// rows at a time, and a small file can hold a picture that is as large as the limits allow. The limits
/// bound how many pixels and how much memory one picture may take, and with them the time: every sample is
/// compressed once at a quick setting, and once more, thoroughly, only when the first pass has shown that the
/// picture compresses to three eighths of its size or less. The colours of a picture with a transparency channel or
/// 16 bits a channel that did not compress so far may instead be compressed once more with the filters its file gave
/// its rows, which is what makes a photo small; no sample is compressed more than twice, and while that is done the
/// picture may hold up to 8 MB more than one and a quarter times its decoded size.
/// </para>
/// <para>
/// Measured on one laptop PC, a picture of random noise that is compressed again loads at the default limits in about 2.5 to 3.5
/// seconds. The slowest picture found so far, one made for the purpose, took about 7 to 8.5 seconds; it is not
/// known to be the slowest there can be. These are measurements, not a promise. Loading cannot be cancelled once it has started. The memory goes
/// with what the picture compresses to, which the image then holds for the PDF: noise does not compress, so
/// loading it takes up to one and a quarter times its decoded size (160 MB at the default limits) and the
/// image holds all of its decoded size afterwards.
/// </para>
/// <para>
/// A service that takes images from strangers should lower the limits to what it expects to be given, and
/// bound how many images it loads at once, where a slow one does not hold up other requests. With
/// <c>new PdfImageOptions { MaxPixels = 8_000_000, MaxDecodedSize = 32 * 1024 * 1024 }</c>
/// a picture of noise loaded in about 0.5 to 1 second and 40 MB on the same PC, and the slowest picture found
/// so far in about 1.5 seconds.
/// </para>
/// <para>
/// An SVG image has limits of its own, which are fixed: 16 MB, 200,000 elements, 100 of them inside one another, and 200,000 shapes and 500,000 lines and curves that are drawn, those that are
/// used again included. The limits here are for the JPEG and PNG images inside it, all of them together. The slowest SVG file found so far, made for the purpose, took about 2 seconds of processor time to load, draw and save on a server.
/// The memory goes with what the file holds: files of 15 MB, made for the purpose, took a program up to 800 MB while they were loaded.
/// </para>
/// <para>
/// An object of this class does not change after it is made, so one can be kept and used by any number of
/// threads.
/// </para>
/// </remarks>
public sealed class PdfImageOptions
{
    private readonly long _maxPixels = 100_000_000;
    private readonly long _maxDecodedSize = 134_217_728;

    /// <summary>The limits that apply when none are given: the default value of every property.</summary>
    public static PdfImageOptions Default { get; } = new();

    /// <summary>
    /// The most pixels an image may have: its width times its height. The default is 100,000,000: a sheet of
    /// A3 paper scanned at 600 dots per inch is 70 million pixels, and the photos of today's cameras are 12
    /// to 100 million.
    /// </summary>
    /// <remarks>
    /// This is the limit that applies to a JPEG image. A JPEG image is not decoded when it is loaded, so its
    /// pixels cost nothing here; they cost the program that shows the PDF. A PNG image of this many pixels
    /// is within <see cref="MaxDecodedSize"/> only when a pixel of it is one byte, which is a grey one.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public long MaxPixels
    {
        get => _maxPixels;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1, nameof(MaxPixels));
            _maxPixels = value;
        }
    }

    /// <summary>
    /// The most bytes a PNG image may be when it is decoded. The default is 134,217,728, which is 128 MB (a
    /// megabyte is 1,048,576 bytes here and in the messages). The colour scan of an A4 sheet at 600 dots per
    /// inch is 100 MB, the grey scan of an A3 sheet 66 MB, and a colour picture of 44 million pixels 128 MB.
    /// The colour scan of an A3 sheet at 600 dots per inch is 199 MB and needs this limit raised.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For a PNG image two sizes are worked out from its header, and the larger one counts. One is what its
    /// compressed data expands to: its rows as they are stored, each one byte and the samples of its pixels,
    /// which are 1 to 16 bits each and 1 to 4 to a pixel. The other is what goes into the PDF: one byte for
    /// each sample, three samples for a pixel of a coloured image or of one with a palette, one for a grey
    /// pixel, and one more where the image has transparency.
    /// </para>
    /// <para>
    /// The size is checked before anything is decoded, and the compressed data is never asked for more bytes
    /// than the header says the image has, so data that would expand without end is not expanded. The
    /// decoded image is not held in memory in one piece: it is read a few rows at a time and compressed
    /// again for the PDF, and it is the compressed data that is held. For a picture that does not compress
    /// that is as much as the decoded picture. So this limit is also what bounds the memory an image takes:
    /// loading takes one and a quarter times the decoded size of the picture at the most, and two megabytes;
    /// and up to 8 MB more for a PNG image with a transparency channel or 16 bits a channel whose colours are
    /// compressed a second way, with the filters of its file, beside what the first pass made of them.
    /// (A picture that is compressed a second time lets go of what the first pass made before the second
    /// starts, so it holds no more at one moment; over the whole load it allocates up to twice as much.)
    /// Afterwards the image holds the picture as it goes into the PDF, in an array that is as long as that
    /// data for most pictures, up to a sixth longer for a large one that compresses a little, and never
    /// longer than the decoded picture, a twentieth of a percent and 64 KB. A JPEG image is not decoded, so
    /// this limit does not apply to it; it takes the memory of its file.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public long MaxDecodedSize
    {
        get => _maxDecodedSize;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1, nameof(MaxDecodedSize));
            _maxDecodedSize = value;
        }
    }

    /// <summary>
    /// Whether an SVG image is taken. The default is true. A program that takes photos or scans from strangers can set it to false: what a file is shows in its first bytes and not in its name, so
    /// an SVG image, which is drawn and can hold text, is otherwise loaded whatever the upload is called. It is then refused with <see cref="PdfNotSupportedException"/> before it is read, and only JPEG and PNG images are loaded.
    /// </summary>
    public bool AllowSvg { get; init; } = true;

    /// <summary>
    /// The fonts for the text of an SVG image, found by the names that the image gives. Null, the default, or a name that is not among them, takes Arimo, Tinos or Cousine, which
    /// come with NuxPdf and are as wide as Arial, Times New Roman and Courier New; where the image names another font, a warning says so. An image whose text was turned into
    /// paths, as that of most logos is, needs none. They are read while the image is loaded.
    /// </summary>
    public PdfFontCollection? Fonts { get; init; }
}

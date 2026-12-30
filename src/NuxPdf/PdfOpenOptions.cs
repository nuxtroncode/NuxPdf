using System.Diagnostics.CodeAnalysis;

namespace NuxPdf;

/// <summary>
/// How a file is opened by <see cref="PdfDocument.Open(byte[], PdfOpenOptions)"/> and the overloads for a
/// stream and a path, and by <see cref="PdfDocument.OpenAsync(Stream, PdfOpenOptions, CancellationToken)"/> and
/// its overload for a path: the password, whether a file that needs repair is refused, and how much the compressed
/// data in the file may unpack to.
/// </summary>
/// <remarks>
/// The options are set when the object is made, <c>new PdfOpenOptions { Strict = true }</c>, and do not change
/// after that. So one object can be kept and used for any number of files, on any number of threads at the same
/// time. Nothing here is a setting of the process: each call to Open is given its options.
/// </remarks>
public sealed class PdfOpenOptions
{
    /// <summary>What <see cref="MaxDecodedSize"/> is when it is not set: 256 MB.</summary>
    internal const long DefaultMaxDecodedSize = 256L * 1024 * 1024;

    private readonly string _password = "";
    private readonly long _maxDecodedSize = DefaultMaxDecodedSize;

    /// <summary>The user or owner password of a protected file. Empty, the default, for a file that needs none. Set to null, it is empty.</summary>
    [AllowNull]
    public string Password
    {
        get => _password;
        init => _password = value ?? "";
    }

    /// <summary>
    /// When true, a file that is damaged is refused: whatever would be a <see cref="PdfWarning"/> is thrown as
    /// a <see cref="PdfFormatException"/> instead, with the message of the warning and one more sentence
    /// that says the file opens without this option. False by default: NuxPdf then repairs what it can and
    /// lists what it did in <see cref="PdfDocument.Warnings"/>.
    /// </summary>
    /// <remarks>
    /// The exception is thrown at the moment the damage is found. A file is read as it is needed, so that can
    /// be when it is opened, or later: when a page or another object is first reached, when its pages are
    /// imported into another document, or when it is saved. The bookmarks of the file are read when it is opened
    /// with this option, where they are otherwise read when they are first used: a file whose bookmarks need
    /// repair is refused by <c>Open</c>. What a page names as its content is looked at when the page is drawn
    /// on (<see cref="PdfPage.CreateGraphics"/>, <see cref="PdfPage.Graphics"/>), imported, flattened as part of a
    /// form (<see cref="PdfForm.Flatten"/>) or saved, and not by <c>Open</c>: a page whose content is not a stream or an array of streams
    /// is refused then. What the content of a page says, its operators and numbers, is read by <see cref="PdfPage.ReadText"/> only: otherwise it is
    /// copied as it is. A document that has thrown this way should not be
    /// used further. Pages that were imported from a file that was opened this way stay under it: damage that
    /// is found in them later, when one is drawn on in the other document for one, is thrown there too.
    /// </remarks>
    public bool Strict { get; init; }

    /// <summary>For the tests: a protected file is refused as it is in a browser, where .NET has no AES and no MD5.</summary>
    internal bool AsInABrowser { get; init; }

    /// <summary>
    /// The most that compressed data of the file may unpack to, in bytes: 256 MB (268,435,456) unless set. A
    /// file of a few kilobytes can hold data that unpacks to gigabytes, made to use up the memory of whoever
    /// reads it. Two things are held to this number: the data of any one stream of the file, and the object
    /// streams of the file taken together, which hold its objects in packed form.
    /// </summary>
    /// <remarks>
    /// <para>Going over the limit is not repaired: <see cref="PdfFormatException"/> is thrown, with
    /// <see cref="Strict"/> or without, and its message gives the limit and what was being unpacked. Unpacking
    /// stops at the limit, and a stream takes about twice what it unpacks to while it is unpacked: no more
    /// than about twice this number, that is. A stream that is packed in several ways, one inside the other,
    /// is held to the limit at each step and takes that much for each step.</para>
    /// <para>Like other damage, going over is found when the data is unpacked: for the object streams and the
    /// cross-reference stream that is when the file is opened or an object in them is first reached, which
    /// can be while the file is saved or its pages are imported; for the content of a page, when the page is
    /// drawn on or <see cref="Objects.PdfStream.Decode"/> is called.</para>
    /// <para>The values of form fields that are stored as streams may unpack to this number taken together, when they are read by
    /// <see cref="PdfFormField.Value"/> or <see cref="PdfForm.Flatten"/>.</para>
    /// <para>What object streams take besides the bytes they unpack to is bounded as well: data that many of them
    /// share, one object that is listed many times, and broken objects, of which each counts as 1,024 bytes and
    /// more when it is nested deep. All that together may come to this number, or to the default where that is
    /// more, and four times the size of the file. A real file does not come near it, and one that goes over it is refused in the same way. So is a
    /// file without a cross-reference table whose objects run into each other, because of strings that have no end
    /// for one, so that finding them means reading 32 times the size of the file and the default besides.</para>
    /// <para>Real files stay far below the default: the content of a page is some kilobytes, a scanned page
    /// some megabytes. Set a smaller number for files from people you do not know when your files are small,
    /// and a larger one only for files you trust. The limit holds for the streams of the file wherever they
    /// are read, also after their pages were imported into another document. A stream that belongs to no
    /// file that was opened, one your program made with <see cref="Objects.PdfStream.Create"/> for example,
    /// has no limit of this kind: its data is your own. Whatever is set, one stream cannot unpack to more than an array holds, which is about 2 GB.
    /// The limit is not one on memory as a whole: a file of many streams can still hold much, and what an
    /// object stream unpacks to is then read into objects, which take more room than the bytes.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">It is set to zero or less.</exception>
    public long MaxDecodedSize
    {
        get => _maxDecodedSize;
        init => _maxDecodedSize = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(MaxDecodedSize), value, $"{nameof(MaxDecodedSize)} is a number of bytes and must be greater than zero.");
    }
}

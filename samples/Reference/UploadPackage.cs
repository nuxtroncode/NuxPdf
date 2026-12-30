using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;

// ReadEverything looks at the low-level objects of a file, which can change in any version of NuxPdf.
#pragma warning disable NUXPDF001

/// <summary>
/// Reference document 7: PDFs that people uploaded, merged into one file with a
/// cover sheet before each. The files come from any program, so each is checked
/// before it goes in. One that is protected, damaged or no PDF stops the package
/// with an error that says which upload it was, and then nothing is written.
/// </summary>
public static class UploadPackage
{
    /// <summary>A file as an application receives it.</summary>
    /// <param name="FileName">The name the person gave it. NuxPdf never sees it.</param>
    /// <param name="Password">The owner password, for a protected file.</param>
    public sealed record Upload(string FileName, byte[] Content, string Password = "");

    /// <summary>
    /// An upload that cannot go into the package. The message is for the person
    /// who uploaded it; the inner exception, where there is one, is for the log.
    /// </summary>
    public sealed class UploadException(string fileName, string problem, Exception? inner = null)
        : Exception($"\"{fileName}\" {problem}", inner)
    {
        public string FileName { get; } = fileName;
    }

    /// <summary>Makes the package and writes it to a file.</summary>
    /// <exception cref="UploadException">An upload cannot be used. The file is not written.</exception>
    public static void Save(IReadOnlyList<Upload> uploads, string path)
    {
        // Every upload has been read and checked before the file is touched.
        var package = Build(uploads);
        package.Save(path);
    }

    /// <summary>Makes the package: for each upload a cover sheet, then all its pages.</summary>
    /// <exception cref="UploadException">An upload cannot be used.</exception>
    public static PdfDocument Build(IReadOnlyList<Upload> uploads)
    {
        var package = new PdfDocument();
        bool anyProtected = false;
        for (int i = 0; i < uploads.Count; i++)
        {
            var upload = uploads[i];
            var file = Checked(upload, () => Open(upload));
            anyProtected |= file.Security.WasEncrypted;

            // One bookmark for each upload leads the reader to its cover sheet.
            // Those that the sheet and the file have of their own stay behind.
            package.ImportPages(CoverSheet(upload, i + 1, uploads.Count, file.Pages.Count),
                new PdfImportOptions { BookmarkTitle = upload.FileName, Bookmarks = false });
            // Copying a page reads what the page names as its content, so
            // this can refuse an upload too. Files that are attached to an
            // upload stay behind, as AttachedFiles is false: no page shows them.
            Checked(upload, () => package.ImportPages(file, new PdfImportOptions { Bookmarks = false }));
        }

        // The protection of an upload does not come along with its pages, and
        // NuxPdf saves such pages only when it is told what to do. This package
        // is not protected. Security.Encrypt would protect all of it.
        if (anyProtected) package.Security.RemoveEncryption();

        package.Info.Title = "Uploaded documents";
        package.Language = "en-US";
        return package;
    }

    /// <summary>Opens an upload and reads all of it.</summary>
    private static PdfDocument Open(Upload upload)
    {
        // Strict: a damaged file is refused. Without it NuxPdf repairs what
        // it can, and pages may come out empty or be missing.
        var options = new PdfOpenOptions
        {
            Strict = true,
            Password = upload.Password,
            MaxDecodedSize = MaxStream,
        };
        var file = PdfDocument.Open(upload.Content, options);
        // The user password opens a file for reading only.
        if (!file.Security.HasOwnerAccess)
            throw new UploadException(upload.FileName, "is protected against changes. Give its owner password, or upload a copy without protection.");
        ReadEverything(file, MaxInAll + MaxRatio * upload.Content.Length);
        return file;
    }

    /// <summary>
    /// Reads from an upload, or says what is wrong with it. A file is read as it
    /// is needed, so each step that reads from it goes through here.
    /// </summary>
    private static T Checked<T>(Upload upload, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (PdfPasswordException e)
        {
            throw new UploadException(upload.FileName, upload.Password == ""
                ? "is protected with a password. Give the password, or upload a copy without one."
                : "does not open with the password that was given.", e);
        }
        catch (PdfFormatException e)
        {
            throw new UploadException(upload.FileName, "is damaged, is not a PDF, or unpacks to more data than is accepted. Save it again from the program it was made with, or in smaller parts, and upload that.", e);
        }
        catch (PdfNotSupportedException e)
        {
            throw new UploadException(upload.FileName, "is protected or packed in a way that cannot be read.", e);
        }
    }

    // A small file can be made to unpack to very much, to keep a server busy.
    // One stream may unpack to 128 MB: a page scanned in color at 600 dots per
    // inch is 104 MB. All streams of an upload together may unpack to 256 MB and
    // a hundred times the size of the file: large scans are large files too.
    private const long MaxStream = 128L * 1024 * 1024;
    private const long MaxInAll = 256L * 1024 * 1024;
    private const long MaxRatio = 100;

    /// <summary>
    /// The filters of PDF that NuxPdf does not unpack, with their short names:
    /// JPEG, JPEG 2000, fax and JBIG2 pictures. Such data goes into the
    /// package as it is, and damage inside it is not found.
    /// </summary>
    private static readonly string[] NotUnpacked =
    {
        "DCTDecode", "DCT", "JPXDecode", "CCITTFaxDecode", "CCF", "JBIG2Decode",
    };

    /// <summary>
    /// Reads every object of a file and unpacks its data. NuxPdf reads a file as
    /// it is needed and copies packed data as it is, so damage in there would go
    /// into the package unseen. In a strict file it is thrown here. This finds
    /// data that does not unpack. It does not check what the data says.
    /// </summary>
    /// <param name="room">How many bytes the data may unpack to, all together.</param>
    private static void ReadEverything(PdfDocument file, long room)
    {
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var waiting = new Stack<PdfObject>();
        waiting.Push(file.Trailer);
        while (waiting.TryPop(out var next))
        {
            var value = next.Resolve();
            if (!seen.Add(value)) continue;
            if (value is PdfStream stream)
            {
                // One filter, or several that are applied from first to last.
                var filter = stream.Dictionary.Get("Filter");
                var filters = (filter is PdfArray list ? list.Items.Select(item => item.Resolve()) : [filter!])
                    .OfType<PdfName>().Select(name => name.Value).ToList();
                if (filters.Count == 0 || !NotUnpacked.Contains(filters[^1]))
                {
                    // Compressed twice, a little data can unpack to very much on
                    // the way to a small result, which would not be counted.
                    if (filters.SkipLast(1).Any(name => name is "FlateDecode" or "Fl" or "LZWDecode" or "LZW" or "RunLengthDecode" or "RL"))
                        throw new PdfFormatException("The data of a stream is compressed more than once.");
                    // Decode stops at MaxStream. It refuses a filter that it does
                    // not know, such as a damaged name.
                    room -= stream.Decode().Length;
                    if (room < 0) throw new PdfFormatException("The file unpacks to too much data.");
                }
                waiting.Push(stream.Dictionary);
            }
            else if (value is PdfArray array)
                foreach (var item in array.Items) waiting.Push(item);
            else if (value is PdfDictionary dictionary)
                foreach (var entry in dictionary.Entries) waiting.Push(entry.Value);
        }
    }

    private static PdfDocument CoverSheet(Upload upload, int number, int count, int pages)
    {
        var doc = new Document { Title = "Cover sheet" };
        doc.PageSetup = new PageSetup { Size = PageSize.Letter };
        var section = doc.AddSection();
        section.AddSpacer(180);
        section.AddHeading($"Document {number} of {count}");

        // A character that the font does not have would be left out.
        doc.Font = PdfFontFamily.Arimo;
        var font = PdfFontFamily.Arimo.Regular;
        string shown = string.Concat(upload.FileName.EnumerateRunes()
            .Select(rune => font.CanDisplay(rune.ToString()) ? rune.ToString() : "?"));

        var table = section.AddTable();
        table.AddColumn(120);
        table.AddColumn();
        table.AddRow("File", shown);
        table.AddRow("Pages", pages.ToString());
        if (shown != upload.FileName)
            section.AddParagraph(
                "A question mark stands for a character of the name that cannot " +
                "be shown here. The bookmark of this page has the whole name.");
        return doc.Render();
    }
}

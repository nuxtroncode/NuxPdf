using NuxPdf;
using NuxPdf.Objects;

public static class UploadSamples
{
    public static void MergeUploads()
    {
        #region Sample: MergeUploads
        // The names and the bytes of the uploads, as your application received them.
        string[] names = { "a.pdf", "cut-off.pdf", "protected.pdf" };
        var uploads = names.Select(name => (Name: name, Content: File.ReadAllBytes(name)));

        var package = new PdfDocument();
        var problems = new List<string>();
        foreach (var (name, content) in uploads)
        {
            try
            {
                // Strict: a file that needs repair is refused. No stream may unpack to more than 128 MB.
                var file = PdfDocument.Open(content, new PdfOpenOptions { Strict = true, MaxDecodedSize = 128 << 20 });
                if (!file.Security.HasOwnerAccess)
                {
                    problems.Add($"{name} is protected against changes.");
                    continue;
                }
                // In all, 256 MB and a hundred times the size of the file.
                UnpackEverything(file, room: (256 << 20) + 100L * content.Length);
                package.ImportPages(file);
            }
            catch (PdfPasswordException)
            {
                problems.Add($"{name} needs a password.");
            }
            catch (PdfFormatException)
            {
                problems.Add($"{name} is damaged, is not a PDF, or unpacks to too much data.");
            }
            catch (PdfNotSupportedException)
            {
                problems.Add($"{name} uses protection or a feature NuxPdf cannot read.");
            }
        }

        // All or nothing: no file is written when an upload cannot be used.
        if (problems.Count == 0)
        {
            // Pages of a protected file are saved only after this, or after Security.Encrypt(...).
            package.Security.RemoveEncryption();
            package.Save("package.pdf");
        }
        foreach (string problem in problems) Console.WriteLine(problem);

        // Importing copies compressed data as it is. Unpacking it first finds damage inside it.
        // This looks at the low-level objects of the file, which can change in any version of NuxPdf.
        #pragma warning disable NUXPDF001
        static void UnpackEverything(PdfDocument file, long room)
        {
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var waiting = new Stack<PdfObject>();
            waiting.Push(file.Trailer);
            while (waiting.TryPop(out var next))
            {
                var value = next.Resolve();
                if (!seen.Add(value)) continue;
                if (value is PdfStream stream)
                {
                    waiting.Push(stream.Dictionary);
                    // One filter, or several that are applied from first to last.
                    var filter = stream.Dictionary.Get("Filter");
                    var filters = (filter is PdfArray list ? list.Items.Select(item => item.Resolve()) : [filter!])
                        .OfType<PdfName>().Select(name => name.Value).ToList();
                    // NuxPdf does not unpack these: pictures, such as JPEG.
                    if (filters.LastOrDefault() is "DCTDecode" or "DCT" or "JPXDecode" or "CCITTFaxDecode" or "CCF" or "JBIG2Decode") continue;
                    // Compressed twice: it could unpack to much more than is counted here.
                    if (filters.SkipLast(1).Any(name => name is "FlateDecode" or "Fl" or "LZWDecode" or "LZW" or "RunLengthDecode" or "RL"))
                        throw new PdfFormatException("Data is compressed more than once.");
                    room -= stream.Decode().Length;
                    if (room < 0) throw new PdfFormatException("The file unpacks to too much data.");
                }
                if (value is PdfArray array)
                    foreach (var item in array.Items) waiting.Push(item);
                if (value is PdfDictionary dictionary)
                    foreach (var entry in dictionary.Entries) waiting.Push(entry.Value);
            }
        }
        #endregion
    }
}

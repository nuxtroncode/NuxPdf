using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Reference documents 6 and 7, the merged files of samples/Reference: BulkForms.cs, forms that the application
/// built in parallel, and UploadPackage.cs, files that people uploaded. Every page has to be there, in order, the
/// fields of one person must not reach another's form, and an upload that cannot be used has to be named and must
/// leave no file behind.
/// </summary>
public static class ReferenceMergedFileTests
{
    private static readonly PdfOpenOptions Strict = new() { Strict = true };

    private static byte[] AssetBytes(string name) => File.ReadAllBytes(Asset(name));

    /// <summary>Fails unless the texts stand in what the reader found in this order, each after the one before.</summary>
    private static void InOrder(string read, IEnumerable<string> texts)
    {
        int at = 0;
        foreach (string text in texts)
        {
            int found = read.IndexOf(text, at, StringComparison.Ordinal);
            Assert.True(found >= 0, $"\"{text}\" is not in the file after the text before it. The reader found: {read}");
            at = found + text.Length;
        }
    }

    // ---- 6: forms built in parallel ------------------------------------------------------------------------

    private static BulkForms.Person[] People => BulkForms.People;

    private static readonly Lazy<byte[]> Forms = new(() => TestOutput.Record(BulkForms.Build(AssetBytes("form.pdf")).ToArray()));

    [Fact]
    public static void EveryPersonHasTwoPagesInTheOrderOfTheList()
    {
        // Strict: the merged file needs no repair.
        var saved = PdfDocument.Open(Forms.Value, Strict);

        Equal(2 * People.Length, saved.Pages.Count, "Pages:");
        Assert.All(saved.Pages, page => Assert.Equal((612, 792), (page.Width, page.Height)));
        Equal("Gate key requests", saved.Info.Title);
        Equal("en-US", saved.Language);
    }

    [Fact]
    public static void AnIndependentReaderFindsEveryPageOfTheFormsInOrder()
    {
        string read = IndependentReader.TextOf(Forms.Value);

        InOrder(read, People.SelectMany((person, i) => new[] { $"Request {i + 1}, page 1 of 2", person.Name, person.Plot + ".", $"Request {i + 1}, page 2 of 2" }));
        // Each once: no page is there twice.
        Equal(2 * People.Length, read.Split("Request ").Length - 1, "Pages the reader found:");
    }

    [Fact]
    public static void TheOrderIsThatOfTheListWhenTheFirstDocumentIsReadyLast()
    {
        const int count = 12;
        var ended = new List<int>();
        using var others = new CountdownEvent(count - 1);

        var merged = BulkForms.Merge(Enumerable.Range(1, count).ToArray(), (item, number) =>
        {
            Equal(item, number);
            // The first waits for all the others, so the work ends in another order than it is listed in.
            if (item == 1) True(others.Wait(TimeSpan.FromMinutes(2)), "The other documents were not built while the first one waited: the work is not done in parallel.");
            var doc = new PdfDocument();
            // The size of its page says which document this is.
            doc.AddPage(new PageSize(100 + item, 200));
            lock (ended) ended.Add(item);
            if (item != 1) others.Signal();
            return doc;
        });

        Equal(1, ended[^1], "The document that was ready last:");
        Assert.Equal(Enumerable.Range(1, count).Select(item => 100.0 + item), RoundTrip(merged).Pages.Select(page => page.Width));
    }

    /// <summary>The form fields a page shows: the name of each, and its widget. A radio button goes by the name of its group.</summary>
    private static List<(string Name, PdfDictionary Widget)> Widgets(PdfPage page) =>
        (page.Dictionary.GetArray("Annots")?.Items ?? Enumerable.Empty<PdfObject>()).Select(item => (PdfDictionary)item.Resolve())
            .Where(annotation => annotation.GetName("Subtype") == "Widget")
            .Select(widget => (widget.GetText("T") ?? widget.GetDict("Parent")!.GetText("T")!, widget)).ToList();

    [Fact]
    public static void EveryPersonsFieldsHoldAndShowThatPersonsValues()
    {
        var saved = PdfDocument.Open(Forms.Value, Strict);
        var form = saved.Form!;
        Equal(3 * People.Length, form.Fields.Count, "Fields:");

        for (int i = 0; i < People.Length; i++)
        {
            string suffix = i == 0 ? "" : $"_{i + 1}";
            Equal(People[i].Name, form["name" + suffix].Value);
            Equal(People[i].Agrees, form["agree" + suffix].IsChecked, $"{People[i].Name} agrees:");
            Equal(People[i].Tag, form["color" + suffix].Value);

            // They are on that person's second page, and none is on the first.
            Assert.Empty(Widgets(saved.Pages[2 * i]));
            var widgets = Widgets(saved.Pages[2 * i + 1]);
            Assert.Equal(new[] { "agree" + suffix, "color" + suffix, "color" + suffix, "name" + suffix }, widgets.Select(widget => widget.Name).Order(StringComparer.Ordinal));
            // What a viewer shows is that person's too: the drawing of the name, and the state of each button.
            var name = widgets.Single(widget => widget.Name == "name" + suffix).Widget;
            Assert.Contains($"({People[i].Name})", Encoding.Latin1.GetString(((PdfStream)name.GetDict("AP")!.Get("N")!).Decode()));
            Equal(People[i].Agrees ? "Yes" : "Off", widgets.Single(widget => widget.Name == "agree" + suffix).Widget.GetName("AS"));
            Equal(People[i].Tag, Assert.Single(widgets, widget => widget.Name == "color" + suffix && widget.Widget.GetName("AS") != "Off").Widget.GetName("AS"));
        }
    }

    [Fact]
    public static void ChangingOnePersonsFieldsLeavesTheOthersAsTheyAre()
    {
        var pdf = PdfDocument.Open(Forms.Value);
        pdf.Form!["name_3"].SetValue("Somebody Else");
        pdf.Form["agree_3"].SetChecked(!People[2].Agrees);
        pdf.Form["color_3"].SetValue("red");

        var form = RoundTrip(pdf).Form!;

        for (int i = 0; i < People.Length; i++)
        {
            string suffix = i == 0 ? "" : $"_{i + 1}";
            var expected = i == 2 ? new("Somebody Else", "", !People[2].Agrees, "red") : People[i];
            Equal((expected.Name, expected.Agrees, expected.Tag), (form["name" + suffix].Value, form["agree" + suffix].IsChecked, form["color" + suffix].Value), $"Form {i + 1}:");
        }
    }

    [Fact]
    public static void TwoParallelBuildsAreTheSameBytes()
    {
        static byte[] Built()
        {
            var pdf = BulkForms.Build(AssetBytes("form.pdf"));
            pdf.Reproducible = true;
            return pdf.ToArray();
        }
        byte[] first = Built(), second = Built();

        Assert.True(first.AsSpan().SequenceEqual(second), ReferenceDocuments.FirstDifference(first, second));
    }

    // ---- 7: files that people uploaded ---------------------------------------------------------------------

    /// <summary>A file of PDF 2.0, written by hand: two pages, a title in UTF-8, which 2.0 brought, and a file identifier, which it requires.</summary>
    private static byte[] Version2()
    {
        static string Page(int contents) => $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents {contents} 0 R /Resources <</Font <</F1 7 0 R>>>>>>";
        static string Text(string text) => RawPdf.Stream("", Encoding.ASCII.GetBytes($"BT /F1 12 Tf 72 700 Td ({text}) Tj ET"));
        string id = RawPdf.Hex(Enumerable.Range(1, 16).Select(i => (byte)i).ToArray());
        byte[] file = RawPdf.Build($"/Root 1 0 R /Info 8 0 R /ID [{id} {id}]",
            "<</Type /Catalog /Pages 2 0 R>>",
            "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            Page(5), Page(6), Text("Version two, first page"), Text("Version two, last page"),
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
            $"<</Title {RawPdf.Hex([0xEF, 0xBB, 0xBF, .. "Größe"u8])}>>");
        "2.0"u8.CopyTo(file.AsSpan("%PDF-".Length));
        return file;
    }

    /// <summary>Uploads of every kind that can be used, from PDF 1.3 to 2.0, none of them made by NuxPdf.</summary>
    private static UploadPackage.Upload[] GoodUploads() =>
    [
        new("report.pdf", AssetBytes("form.pdf")),
        new("minutes (final).pdf", AssetBytes("form-objstm.pdf")),
        new("version-2.pdf", Version2()),
        new("sealed-aes256.pdf", AssetBytes("enc-aes256.pdf"), "owner"),
        new("sealed-aes128.pdf", AssetBytes("enc-aes128.pdf"), "owner"),
        new("sealed-rc4.pdf", AssetBytes("enc-rc4.pdf"), "owner"),
    ];

    private static readonly Lazy<byte[]> Package = new(() => TestOutput.Record(UploadPackage.Build(GoodUploads()).ToArray()));

    [Fact]
    public static void TheUploadsAreOfTheVersionsTheTestsSay()
    {
        var headers = GoodUploads().Select(upload => Encoding.ASCII.GetString(upload.Content, 0, 8));
        Assert.Equal(new[] { "%PDF-1.3", "%PDF-1.5", "%PDF-2.0", "%PDF-1.7", "%PDF-1.6", "%PDF-1.4" }, headers);
        // What 1.5 brought: objects packed in streams, and a cross-reference table that is a stream.
        string packed = Encoding.Latin1.GetString(AssetBytes("form-objstm.pdf"));
        Assert.Contains("/ObjStm", packed);
        Assert.Contains("/XRef", packed);
        Equal("Größe", PdfDocument.Open(Version2(), Strict).Info.Title);
    }

    [Fact]
    public static void ThePackageHasACoverSheetAndAllPagesOfEveryUpload()
    {
        var uploads = GoodUploads();
        var saved = PdfDocument.Open(Package.Value, Strict);

        // Every upload has two pages.
        Equal(3 * uploads.Length, saved.Pages.Count, "Pages:");
        Assert.Equal((595.0, 842.0), (saved.Pages[7].Width, saved.Pages[7].Height));
        True(!saved.Security.WasEncrypted, "The package opens without a password.");
        // The bookmarks lead to the cover sheets.
        Assert.Equal(uploads.Select(upload => upload.FileName), saved.Outline.Items.Select(item => item.Title));
        for (int i = 0; i < uploads.Length; i++) Assert.Same(saved.Pages[3 * i], saved.Outline.Items[i].Page);
        // Five of the six bring the same form, and each keeps fields of its own.
        Equal(5 * 3, saved.Form!.Fields.Select(field => field.Name).Distinct().Count(), "Fields:");
    }

    [Fact]
    public static void AnIndependentReaderFindsEveryPageOfThePackageInOrder()
    {
        var uploads = GoodUploads();

        InOrder(IndependentReader.TextOf(Package.Value), uploads.SelectMany((upload, i) => new[] { $"Document {i + 1} of {uploads.Length}", upload.FileName }
            .Concat(upload.FileName == "version-2.pdf" ? ["Version two, first page", "Version two, last page"] : ["Name:", "Second page"])));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public static void TheCoverSheetSaysHowManyPagesTheUploadHas(int pages)
    {
        var upload = new PdfDocument();
        for (int i = 0; i < pages; i++) upload.AddPage();

        byte[] package = TestOutput.Record(UploadPackage.Build([new("report.pdf", upload.ToArray())]).ToArray());

        Equal(1 + pages, PdfDocument.Open(package, Strict).Pages.Count, "Pages:");
        Equal($"Document 1 of 1 File report.pdf Pages {pages}", IndependentReader.TextOf(package, page: 1).Trim());
    }

    [Theory]
    [InlineData("見積書.pdf", "???.pdf")]
    [InlineData("😀 Ω é.pdf", "? Ω é.pdf")]
    public static void ANameTheCoverSheetCannotShowIsMarkedAndSaidSo(string name, string shown)
    {
        byte[] package = TestOutput.Record(UploadPackage.Build([new(name, AssetBytes("form.pdf"))]).ToArray());

        string cover = IndependentReader.TextOf(package, page: 1);
        Assert.Contains($"File {shown} Pages 2 A question mark stands for a character of the name that cannot be shown here.", cover);
        // Where the sheet says the whole name is.
        Equal(name, Assert.Single(PdfDocument.Open(package, Strict).Outline.Items).Title);
        // A name that can be shown has no such note.
        Assert.DoesNotContain("question mark", IndependentReader.TextOf(Package.Value, page: 1));
    }

    /// <summary>A sound file whose first page has forty bytes in the middle of its compressed content overwritten.</summary>
    internal static byte[] DamagedInside()
    {
        var pdf = new PdfDocument();
        var graphics = pdf.AddPage().Graphics;
        for (int i = 0; i < 50; i++) graphics.DrawString($"Line {i * 7919}", new PdfFont(PdfFontFace.Helvetica, 10), PdfColor.Black, 72, 72 + 12 * i);
        byte[] file = pdf.ToArray();
        var contents = PdfDocument.Open(file).Pages[0].Dictionary.Get("Contents")!;
        var data = ((PdfStream)(contents is PdfArray parts ? parts.Items[^1].Resolve() : contents)).RawData.Span;
        int at = file.AsSpan().IndexOf(data);
        file.AsSpan(at + data.Length / 2, 40).Fill(0xFF);
        return file;
    }

    /// <summary>A file of one page, whose resources name the first of these objects as a form (/X). They are numbered from 6.</summary>
    internal static byte[] WithStreams(params string[] objects) => RawPdf.Build("/Root 1 0 R",
    [
        "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources <</Font <</F1 5 0 R>> /XObject <</X 6 0 R>>>>>>",
        RawPdf.Stream("", "BT /F1 12 Tf 72 700 Td (Hello) Tj ET"u8.ToArray()), "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", .. objects,
    ]);

    /// <summary>A file of one page with that many copies of a stream, all of which the page leads to: /X is a list of them.</summary>
    private static byte[] WithCopies(string stream, int copies) =>
        WithStreams([$"[{string.Join(' ', Enumerable.Range(7, copies).Select(i => $"{i} 0 R"))}]", .. Enumerable.Repeat(stream, copies)]);

    private static byte[] Zlib(byte[] data)
    {
        var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(data);
        return packed.ToArray();
    }

    private static readonly ConcurrentDictionary<(int Megabytes, bool Lzw), byte[]> Zeros = new();

    /// <summary>The filters of a bomb: compressed once, twice, and hexadecimal digits that were compressed.</summary>
    internal const string Once = "/FlateDecode", Twice = "[/FlateDecode /FlateDecode]", Hex = "[/FlateDecode /ASCIIHexDecode]", HexInLzw = "[/LZW /ASCIIHexDecode]";

    /// <summary>
    /// A small file with that many streams, each of which unpacks to that many megabytes of zeros. With
    /// <see cref="Hex"/> and <see cref="HexInLzw"/> the zeros are a step on the way: they are white space between hexadecimal digits, of which
    /// there are none, so the result is empty and its length tells nothing of the work.
    /// </summary>
    internal static byte[] Bomb(int streams, int megabytes, string filters = Once)
    {
        byte[] data = Zeros.GetOrAdd((megabytes, filters == HexInLzw), key =>
        {
            byte[] zeros = new byte[key.Megabytes << 20];
            zeros[^1] = (byte)'>';      // the end of hexadecimal digits
            return key.Lzw ? LzwData.Pack(zeros) : Zlib(zeros);
        });
        string stream = RawPdf.Stream($"/Filter {filters}", filters == Twice ? Zlib(data) : data);
        return WithCopies(stream, streams);
    }

    [Theory]
    [InlineData(Once)]
    [InlineData(Twice)]
    [InlineData(Hex)]
    [InlineData(HexInLzw)]
    public static void TheLimitOnWhatAnUploadUnpacksToBoundsTheWork(string filters)
    {
        byte[] bomb = Bomb(40, 100, filters);

        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<UploadPackage.UploadException>(() => UploadPackage.Build([new("bomb.pdf", bomb)]));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // All of it is 4,000 MB. What is accepted, one stream more, and the room Decode takes while it unpacks.
        long most = 256 + 100L * bomb.Length / (1 << 20) + 128;
        Assert.True(allocated >> 20 < 3 * most, $"{allocated >> 20} MB were allocated, for a limit of {most} MB.");
    }

    [Fact]
    public static void AnOrdinaryScanStaysUnderTheLimits()
    {
        // Ten sheets of A4 in color at 300 dots per inch, compressed without loss: 26 MB each, 249 MB in all.
        byte[] sheet = Zlib(new byte[2480 * 3508 * 3]);
        string picture = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 2480 /Height 3508 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode", sheet);
        // And one at 600 dots per inch: 100 MB by itself.
        string large = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 4960 /Height 7016 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode", Zlib(new byte[4960 * 7016 * 3]));

        Equal(2, UploadPackage.Build([new("scan.pdf", WithCopies(picture, 10))]).Pages.Count);
        Equal(2, UploadPackage.Build([new("scan.pdf", WithStreams(large))]).Pages.Count);
        Equal(2, UploadPackage.Build([new("scan.pdf", LongScan())]).Pages.Count);
    }

    /// <summary>
    /// Fifteen sheets of A4 at 300 dots per inch: 373 MB, which is accepted only because of the size of the file. A
    /// part of each sheet is noise, as in a scan, so that the file is about 3 MB.
    /// </summary>
    internal static byte[] LongScan()
    {
        byte[] sheet = new byte[2480 * 3508 * 3];
        new Random(42).NextBytes(sheet.AsSpan(0, 200_000));
        string picture = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 2480 /Height 3508 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode", Zlib(sheet));
        return WithCopies(picture, 15);
    }

    [Theory]
    [InlineData("/LZWDecode")]
    [InlineData("/LZW")]
    public static void LzwDataIsUnpackedSoDamageInItIsFound(string filter)
    {
        byte[] sound = WithLzw(filter, end: true), damaged = WithLzw(filter, end: false);

        Equal(2, PdfDocument.Open(UploadPackage.Build([new("old.pdf", sound)]).ToArray(), Strict).Pages.Count);
        var refused = Assert.Throws<UploadPackage.UploadException>(() => UploadPackage.Build([new("old.pdf", damaged)]));
        Assert.Contains("is damaged", refused.Message);
    }

    /// <summary>A file with a stream in LZW, whole or without the code at its end.</summary>
    internal static byte[] WithLzw(string filter, bool end) =>
        WithStreams(RawPdf.Stream($"/Filter {filter}", LzwData.Pack("0 0 m 9 9 l S"u8, end: end)));

    /// <summary>Filters of data that is not unpacked. The last filter of a list decides.</summary>
    public static readonly TheoryData<string> PassedOn = new()
    {
        "/DCTDecode", "/DCT", "/JPXDecode", "/CCITTFaxDecode", "/CCF", "/JBIG2Decode",
        "[/FlateDecode /DCTDecode]", "[/ASCII85Decode /DCT]",
    };

    [Theory]
    [MemberData(nameof(PassedOn))]
    public static void DataThatNuxPdfDoesNotUnpackIsNoReasonToRefuseAnUpload(string filter)
    {
        // Three bytes that are nothing of the kind: looking into them would fail.
        byte[] upload = WithStreams(RawPdf.Stream($"/Filter {filter}", [1, 2, 3]));

        var package = PdfDocument.Open(UploadPackage.Build([new("scan.pdf", upload)]).ToArray(), Strict);

        Equal(2, package.Pages.Count);
        Assert.Equal(new byte[] { 1, 2, 3 }, ((PdfStream)package.Pages[1].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Get("X")!).RawData.ToArray());
    }

    [Fact]
    public static void AFileThatOpensWithoutAPasswordAndGivesAllRightsIsTaken()
    {
        var package = RoundTrip(UploadPackage.Build([new("open.pdf", ProtectedWithoutPasswords())]));

        Equal(2, package.Pages.Count);
        True(!package.Security.WasEncrypted, "The package is not protected.");
    }

    /// <summary>
    /// A file of one page protected by RC4 whose user password and owner password are both empty. NuxPdf does not
    /// write such a file, and other programs do.
    /// </summary>
    internal static byte[] ProtectedWithoutPasswords()
    {
        var protection = new RawPdf.Rc4Protection("", "", encryptMetadata: true);
        return RawPdf.Build("/Root 1 0 R " + protection.TrailerEntries,
            "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources <<>>>>",
            RawPdf.Stream("", protection.Encrypt(4, "0 0 m"u8.ToArray())));
    }

    /// <summary>A file without its last tenth. Opened without Strict it is repaired, so only strict mode refuses it.</summary>
    private static byte[] CutShort()
    {
        byte[] file = AssetBytes("form.pdf")[..^(AssetBytes("form.pdf").Length / 10)];
        Assert.NotEmpty(PdfDocument.Open(file).Warnings);
        return file;
    }

    /// <summary>The uploads that cannot be used, by a name for each, with what the library says inside and what the person is told.</summary>
    private static (UploadPackage.Upload Upload, Type? Inner, string Told) Bad(string kind)
    {
        const string name = "from Kit.pdf";
        byte[] form = AssetBytes("form.pdf"), sealedFile = AssetBytes("enc-aes256.pdf");
        return kind switch
        {
            "no password" => (new(name, sealedFile), typeof(PdfPasswordException), "is protected with a password"),
            "wrong password" => (new(name, sealedFile, "a guess"), typeof(PdfPasswordException), "does not open with the password"),
            "user password" => (new(name, sealedFile, "user"), null, "is protected against changes"),
            "other protection" => (new(name, Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(AssetBytes("enc-rc4.pdf")).Replace("/Filter /Standard", "/Filter /Standarx")), "owner"), typeof(PdfNotSupportedException), "in a way that cannot be read"),
            "cut short" => (new(name, CutShort()), typeof(PdfFormatException), "is damaged"),
            "damaged inside" => (new(name, DamagedInside()), typeof(PdfFormatException), "is damaged"),
            "unknown filter" => (new(name, Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(form).Replace("/FlateDecode", "/FlatXDecode"))), typeof(PdfNotSupportedException), "in a way that cannot be read"),
            "damaged in a form of a page" => (new(name, WithStreams([RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9] /Resources <</XObject <</X 7 0 R>>>>", []), RawPdf.Stream("/Filter /FlateDecode", [9, 9, 9])])), typeof(PdfFormatException), "is damaged"),
            "a large stream" => (new(name, Bomb(1, 129)), typeof(PdfFormatException), "unpacks to more data than is accepted"),
            "many streams" => (new(name, Bomb(40, 100)), typeof(PdfFormatException), "unpacks to more data than is accepted"),
            "compressed twice" => (new(name, Bomb(40, 100, Twice)), typeof(PdfFormatException), "unpacks to more data than is accepted"),
            "compressed digits" => (new(name, Bomb(40, 100, Hex)), typeof(PdfFormatException), "unpacks to more data than is accepted"),
            "a text file" => (new(name, "Dear all, please find attached"u8.ToArray()), typeof(PdfFormatException), "is not a PDF"),
            "empty" => (new(name, []), typeof(PdfFormatException), "is not a PDF"),
            _ => throw new ArgumentException(kind),
        };
    }

    [Theory]
    [InlineData("no password")]
    [InlineData("wrong password")]
    [InlineData("user password")]
    [InlineData("other protection")]
    [InlineData("cut short")]
    [InlineData("damaged inside")]
    [InlineData("damaged in a form of a page")]
    [InlineData("a large stream")]
    [InlineData("many streams")]
    [InlineData("compressed twice")]
    [InlineData("compressed digits")]
    [InlineData("unknown filter")]
    [InlineData("a text file")]
    [InlineData("empty")]
    public static void AnUploadThatCannotBeUsedIsNamedAndNothingIsWritten(string kind)
    {
        var (bad, inner, told) = Bad(kind);
        var good = GoodUploads();
        string folder = Directory.CreateTempSubdirectory("nuxpdf-uploads-").FullName;
        try
        {
            string path = Path.Combine(folder, "package.pdf");
            // The last of several, when everything else is ready to be saved, and the first.
            foreach (var uploads in new[] { good.Append(bad).ToArray(), good.Prepend(bad).ToArray() })
            {
                var refused = Assert.Throws<UploadPackage.UploadException>(() => UploadPackage.Save(uploads, path));
                Equal("from Kit.pdf", refused.FileName);
                Assert.StartsWith("\"from Kit.pdf\" ", refused.Message);
                Assert.Contains(told, refused.Message);
                Equal(inner, refused.InnerException?.GetType());
                Assert.Empty(Directory.GetFileSystemEntries(folder));
            }

            // A package from before is left as it was.
            UploadPackage.Save(good, path);
            byte[] before = File.ReadAllBytes(path);
            Assert.Throws<UploadPackage.UploadException>(() => UploadPackage.Save([.. good, bad], path));
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFileSystemEntries(folder));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public static void APictureThatNuxPdfDoesNotUnpackIsNoReasonToRefuseAnUpload()
    {
        var scan = new PdfDocument();
        scan.AddPage().Graphics.DrawImage(PdfImage.FromFile(Asset("photo.jpg")), 72, 72, 200, 100);
        byte[] upload = scan.ToArray();
        Assert.Contains("/DCTDecode", Encoding.Latin1.GetString(upload));

        var package = RoundTrip(UploadPackage.Build([new("scan.pdf", upload)]));

        Equal(2, package.Pages.Count, "Pages:");
        Equal(1, package.Pages[1].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Count, "Pictures:");
    }

    [Fact]
    public static void WhateverIsDamagedInAnUploadThePackageOpensOrTheUploadIsNamed()
    {
        // Files damaged at random in the ways of DamagedPdfs. Any exception but the documented one fails the test.
        // What is let through is not all sound: a changed number or word can be a mistake that no reading finds,
        // and what the content of a page says is not read at all. So these files are not kept for qpdf.
        var rng = new Random(42);
        int refused = 0, merged = 0;
        foreach (string asset in new[] { "form.pdf", "form-objstm.pdf", "enc-aes256.pdf" })
        {
            byte[] original = AssetBytes(asset);
            for (int i = 0; i < 150; i++)
            {
                byte[] damaged = DamagedPdfs.Damage(original, rng);
                byte[] package;
                try { package = UploadPackage.Build([new("damaged.pdf", damaged, asset.StartsWith("enc-") ? "owner" : "")]).ToArray(); }
                catch (UploadPackage.UploadException e) { Equal("damaged.pdf", e.FileName); refused++; continue; }
                merged++;
                // What was let through opens without repair, and the content of its pages unpacks.
                foreach (var page in PdfDocument.Open(package, Strict).Pages) ContentOf(page);
            }
        }
        // Both happen, or the test says nothing.
        Assert.True(refused > 100 && merged > 10, $"{refused} refused, {merged} merged");
    }

    /// <summary>A file of one page with this as its /Contents and as the width of its /MediaBox.</summary>
    private static byte[] OnePage(string contents, string width) => RawPdf.Build("/Root 1 0 R",
        "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 {width} 842] /Contents {contents} /Resources <<>>>>",
        RawPdf.Stream("", "0 0 m"u8.ToArray()), "<</A 1>>");

    [Theory]
    [InlineData("7")]                    // a number
    [InlineData("5 0 R")]                // a dictionary
    [InlineData("[4 0 R 5 0 R]")]        // a list with something else than a stream
    public static void StrictModeRefusesAPageWhoseContentIsNoStream(string contents)
    {
        byte[] file = OnePage(contents, "595");
        // With a stream there the file is in order.
        PdfDocument.Merge(PdfDocument.Open(OnePage("4 0 R", "595"), Strict)).ToArray();

        var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Merge(PdfDocument.Open(file, Strict)).ToArray());
        Assert.Contains("page 1 (object 3) names as its content (/Contents)", refused.Message);
        // And the package names the upload.
        Equal("from Kit.pdf", Assert.Throws<UploadPackage.UploadException>(() => UploadPackage.Build([new("from Kit.pdf", file)])).FileName);
    }

    [Fact]
    public static void StrictModeRefusesANumberThatNoReaderCanHold()
    {
        // It is also not written as PDF writes numbers, which have no exponent. The merged file had it as 301 digits.
        byte[] file = OnePage("4 0 R", "1e300");

        var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Merge(PdfDocument.Open(file, Strict)).ToArray());
        Assert.Contains("The number '1e300' at byte", refused.Message);
        Assert.Contains("is written with an exponent, which PDF does not have", refused.Message);
        Equal("from Kit.pdf", Assert.Throws<UploadPackage.UploadException>(() => UploadPackage.Build([new("from Kit.pdf", file)])).FileName);
    }

    // ---- what the guide says about the library's own errors ------------------------------------------------

    [Fact]
    public static void TheLibrarysOwnErrorsDoNotNameTheFile()
    {
        // So an application has to name it: docs/guide/existing-pdfs.md, "Merge files that people upload".
        string folder = Directory.CreateTempSubdirectory("nuxpdf-names-").FullName;
        try
        {
            foreach (string kind in new[] { "no password", "wrong password", "other protection", "cut short", "a text file" })
            {
                var upload = Bad(kind).Upload;
                string path = Path.Combine(folder, "from-kit.pdf");
                File.WriteAllBytes(path, upload.Content);
                var error = Assert.ThrowsAny<Exception>(() => PdfDocument.Open(path, new PdfOpenOptions { Strict = true, Password = upload.Password }));
                True(DamagedPdfs.IsDocumented(error), error.ToString());
                Assert.DoesNotContain("from-kit", error.Message);
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public static void DamageInsideCompressedDataPassesAMergeThatDoesNotUnpackIt()
    {
        // Why the package unpacks every stream first. Strict refuses the damage only when something looks at it.
        var merged = PdfDocument.Merge(PdfDocument.Open(DamagedInside(), Strict));
        var saved = PdfDocument.Open(merged.ToArray());
        Equal(1, saved.Pages.Count);
        Equal(0, saved.Warnings.Count, "Warnings before anything is unpacked:");

        ContentOf(saved.Pages[0]);

        Equal(PdfWarningKind.StreamNotDecoded, Assert.Single(saved.Warnings).Kind);
    }
}

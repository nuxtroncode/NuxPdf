using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-133. Files attached to a document stay behind when its pages are imported, and the receiving document says so.</summary>
public static class AttachmentImportTests
{
    private static PdfRef File(string name) => new(new PdfDictionary
    {
        ["Type"] = new PdfName("Filespec"),
        ["F"] = new PdfString(Encoding.ASCII.GetBytes(name)),
        ["EF"] = new PdfDictionary { ["F"] = new PdfRef(new PdfStream(new PdfDictionary { ["Type"] = new PdfName("EmbeddedFile") }, Encoding.ASCII.GetBytes("DATA OF " + name))) },
    });

    private static PdfArray Pairs(params PdfRef[] files) => new(files.SelectMany((file, i) => new PdfObject[] { new PdfString(Encoding.ASCII.GetBytes($"n{i:D4}")), file }));

    private static PdfDocument With(PdfObject? tree, int pages = 1)
    {
        var doc = new PdfDocument();
        for (int i = 0; i < pages; i++) doc.AddPage();
        if (tree is not null) doc.Catalog["Names"] = new PdfDictionary { ["EmbeddedFiles"] = tree };
        return doc;
    }

    private static PdfDocument Opened(PdfDocument doc, bool strict = false) => PdfDocument.Open(doc.ToArray(), new PdfOpenOptions { Strict = strict });

    private static string[] Said(PdfDocument doc) => doc.Warnings.Where(warning => warning.Kind == PdfWarningKind.AttachmentsNotImported).Select(warning => warning.Message).ToArray();

    private static bool Holds(PdfDocument doc, string file)
    {
        doc.Reproducible = true;
        return RoundTrip(doc).Pages.Count > 0 && Encoding.Latin1.GetString(doc.ToArray()).Contains("DATA OF " + file);
    }

    [Theory, InlineData(false), InlineData(true)]
    public static void MergingSaysOnceForEachDocumentThatItsAttachedFilesStayBehind(bool opened)
    {
        PdfDocument Source(params PdfRef[] files) { var doc = With(new PdfDictionary { ["Names"] = Pairs(files) }, 2); return opened ? Opened(doc, strict: true) : doc; }
        var merged = PdfDocument.Merge(Source(File("a.xml")), With(null), Source(File("b.xml"), File("c.xml")), Source(File("d.xml")));
        var said = Said(merged);
        Equal(3, said.Length);
        Equal("The document that page 1 of this one was imported from has 1 attached file that was left behind: importing copies pages, and what is attached to a document as a whole belongs to none of them. To keep it, import all pages of the document in one call with PdfImportOptions.AttachedFiles set to true, and look first at what it brings if the file is from somebody you do not know.", said[0]);
        Equal("The document that page 4 of this one was imported from has 2 attached files that were left behind: importing copies pages, and what is attached to a document as a whole belongs to none of them. To keep them, import all pages of the document in one call with PdfImportOptions.AttachedFiles set to true, and look first at what it brings if the file is from somebody you do not know.", said[1]);
        Assert.StartsWith("The document that page 6 of this one", said[2]);
        Equal(3, merged.Warnings.Count);
        True(!Holds(merged, "a.xml"), "the file stays behind");
    }

    [Fact]
    public static void PagesInManyCallsAreWarnedOfOnceInEachDocument()
    {
        var source = Opened(With(new PdfDictionary { ["Names"] = Pairs(File("a.xml")) }, 3));
        var one = new PdfDocument();
        for (int i = 0; i < 6; i++) one.ImportPages(source, i % 3, 1);
        Equal(1, Said(one).Length);
        var other = new PdfDocument();
        other.ImportPages(source, 0, 0);
        Equal(0, Said(other).Length);
        other.ImportPages(source);
        Equal(1, Said(other).Length);
        Equal(0, source.Warnings.Count);
    }

    /// <summary>The files of the document that is opened stay, also in strict mode, and it is told of the other's.</summary>
    [Fact]
    public static void TheFilesOfTheDocumentThatReceivesThePagesStay()
    {
        var doc = Opened(With(new PdfDictionary { ["Names"] = Pairs(File("kept.xml")) }), strict: true);
        doc.ImportPages(With(null));
        Equal(0, doc.Warnings.Count);
        doc.ImportPages(With(new PdfDictionary { ["Names"] = Pairs(File("left.xml")) }));
        Equal(1, Said(doc).Length);
        True(Holds(doc, "kept.xml"), "the file of the document that was opened is there");
        True(!Holds(doc, "left.xml"), "the other is not");
    }

    /// <summary>A file in the tree and among the associated files is one file, and the tree can have levels.</summary>
    [Fact]
    public static void EachFileIsCountedOnce()
    {
        var files = Enumerable.Range(0, 5).Select(i => File(i + ".xml")).ToArray();
        PdfRef Leaf(params PdfRef[] of) => new(new PdfDictionary { ["Names"] = Pairs(of) });
        var source = With(new PdfRef(new PdfDictionary { ["Kids"] = new PdfArray(new PdfObject[] { Leaf(files[0], files[1]), new PdfRef(new PdfDictionary { ["Kids"] = new PdfArray(new PdfObject[] { Leaf(files[2]) }) }) }) }));
        source.Catalog["AF"] = new PdfArray(new PdfObject[] { files[0], files[3], files[4] });
        Assert.Contains("has 5 attached files that were", Assert.Single(Said(PdfDocument.Merge(source))));
        Assert.Contains("has 5 attached files that were", Assert.Single(Said(PdfDocument.Merge(Opened(source)))));

        var associated = With(null);
        associated.Catalog["AF"] = new PdfArray(new PdfObject[] { files[0] });
        Assert.Contains("has 1 attached file that was", Assert.Single(Said(PdfDocument.Merge(associated))));
    }

    /// <summary>A file of a page comes with the page. Where the document lists it as well, it has not stayed behind.</summary>
    [Theory, InlineData("AF", false), InlineData("AF", true), InlineData("annotation", false), InlineData("annotation", true)]
    public static void AFileOfAPageComesWithIt(string where, bool listed)
    {
        var file = File("page.xml");
        var source = With(listed ? new PdfDictionary { ["Names"] = Pairs(file) } : null);
        if (where == "AF") source.Pages[0].Dictionary["AF"] = new PdfArray(new PdfObject[] { file });
        else source.Pages[0].Dictionary["Annots"] = new PdfArray(new PdfObject[] { new PdfRef(new PdfDictionary { ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("FileAttachment"), ["Rect"] = new PdfArray(10, 10, 30, 30), ["FS"] = file }) });
        var merged = PdfDocument.Merge(Opened(source));
        Equal(0, merged.Warnings.Count);
        True(Holds(merged, "page.xml"), "the file is there");
        var page = RoundTrip(merged).Pages[0].Dictionary;
        var spec = where == "AF" ? page.GetArray("AF")![0].Resolve() : ((PdfDictionary)page.GetArray("Annots")![0].Resolve()).Get("FS");
        Equal("DATA OF page.xml", Encoding.ASCII.GetString(((PdfStream)((PdfDictionary)spec!).GetDict("EF")!.Get("F")!).Decode()));
    }

    /// <summary>A tree that leads back to itself, that is too long to read, or that is something else does not stop an import.</summary>
    [Fact]
    public static void AHostileTreeEndsAndStopsNothing()
    {
        var round = new PdfDictionary { ["Names"] = Pairs(File("a.xml")) };
        var self = new PdfRef(round);
        round["Kids"] = new PdfArray(new PdfObject[] { self, self, round });
        Assert.Contains("has 1 attached file that", Assert.Single(Said(PdfDocument.Merge(With(self)))));

        PdfDictionary deep = new() { ["Names"] = Pairs(File("a.xml")) };
        for (int i = 0; i < 100_000; i++) deep = new PdfDictionary { ["Kids"] = new PdfArray(new PdfObject[] { deep }) };
        Assert.Contains("has 1 attached file that", Assert.Single(Said(PdfDocument.Merge(With(deep)))));

        var wide = new PdfArray(Enumerable.Range(0, 2_400_000).Select(i => (PdfObject)(i % 2 == 0 ? PdfNull.Instance : new PdfDictionary())));
        Assert.Matches("has at least 999,[0-9]{3} attached files that were", Assert.Single(Said(PdfDocument.Merge(With(new PdfDictionary { ["Names"] = wide })))));

        foreach (PdfObject wrong in new PdfObject[] { new PdfNumber(1), new PdfArray(1), new PdfRef(PdfNull.Instance), new PdfDictionary { ["Names"] = new PdfArray(1, 2, 3), ["Kids"] = new PdfNumber(1) } })
            Equal(0, PdfDocument.Merge(With(wrong)).Warnings.Count);
    }

    /// <summary>What was read of a source as it was opened does not hold once a file is added to it.</summary>
    [Fact]
    public static void AFileThatIsAddedBetweenTwoImportsIsCounted()
    {
        var source = Opened(With(new PdfDictionary { ["Names"] = Pairs(File("a.xml")) }));
        Assert.Contains("has 1 attached file that was", Assert.Single(Said(PdfDocument.Merge(source))));
        Assert.Contains("has 1 attached file that was", Assert.Single(Said(PdfDocument.Merge(source))));
        source.Catalog["AF"] = new PdfArray(new PdfObject[] { File("b.xml") });
        Assert.Contains("has 2 attached files that were", Assert.Single(Said(PdfDocument.Merge(source))));
    }

    /// <summary>An entry that leads to nothing, or to what is no dictionary, is no file; the ones beside it are counted.</summary>
    [Theory, InlineData("(a) 99 0 R", 0), InlineData("(a) 5 0 R", 0), InlineData("(a) 7", 0), InlineData("(a) null (b)", 0), InlineData("(a) 6 0 R", 0),
     InlineData("(a) 99 0 R (b) 4 0 R (c) 5 0 R (d) 4 0 R", 1)]
    public static void AnEntryThatLeadsToNoFileIsNotCounted(string names, int files)
    {
        foreach (string list in new[] { $"/Names <</EmbeddedFiles <</Names [{names}]>>>>", $"/AF [{names}]" })
            foreach (bool strict in new[] { false, true })
            {
                byte[] file = RawPdf.Build("/Root 1 0 R", $"<</Type /Catalog /Pages 2 0 R {list}>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
                    "<</Type /Page /Parent 2 0 R /MediaBox [0 0 100 100]>>", "<</Type /Filespec /F (a)>>", "42", "6 0 R");
                var merged = PdfDocument.Merge(PdfDocument.Open(file, new PdfOpenOptions { Strict = strict }));
                Equal(1, merged.Pages.Count);
                if (files > 0) Assert.Contains("has 1 attached file that was", Assert.Single(Said(merged)));
                // Strict refuses to follow what leads round in a circle, so what is there is not known.
                else if (strict && names == "(a) 6 0 R") Assert.Contains("may have attached files", Assert.Single(Said(merged)));
                else Assert.Empty(Said(merged));
            }
    }

    /// <summary>Where a source in strict mode refuses to go on, the message says what is known: how many there are at least, or that there may be some.</summary>
    [Theory, InlineData("(a) 4 0 R (b) 5 0 R", "has at least 1 attached file that was left behind"), InlineData("(b) 5 0 R (a) 4 0 R", "imported from may have attached files that were left behind")]
    public static void WhereReadingStopsTheMessageSaysWhatIsKnown(string names, string said)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", $"<</Type /Catalog /Pages 2 0 R /Names <</EmbeddedFiles <</Names [{names}]>>>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 100 100]>>", "<</Type /Filespec /F (a)>>", "<</Type /Filespec /F (b");
        var merged = PdfDocument.Merge(PdfDocument.Open(file, new PdfOpenOptions { Strict = true }));
        Equal(1, merged.Pages.Count);
        Assert.Contains(said, Assert.Single(Said(merged)));
    }

    /// <summary>A damaged tree in a strict source: the pages came before, and come still.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void ADamagedTreeStopsNothing(bool strict)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /Names <</EmbeddedFiles <</Kids [4 0 R 5 0 R]>>>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 100 100]>>", "<</Names [(a) 6 0 R]>>", "<</Names [(b)", "<</Type /Filespec /F (a)>>");
        var merged = new PdfDocument();
        merged.ImportPages(PdfDocument.Open(file, new PdfOpenOptions { Strict = strict }));
        Equal(1, merged.Pages.Count);
        Equal(1, Said(merged).Length);
        RoundTrip(merged);
    }

    // ---- brought along, NUXPDF-253 ------------------------------------------------------------------------

    private static readonly PdfImportOptions Bring = new() { AttachedFiles = true };

    /// <summary>The attached files of a saved document, by the list of names and by the list of associated files, which have to be the same: name, relationship, kind and data.</summary>
    private static string Attached(PdfDocument doc)
    {
        var saved = RoundTrip(doc);
        var pairs = saved.Catalog.GetDict("Names")?.GetDict("EmbeddedFiles")?.GetArray("Names") ?? new PdfArray();
        var files = pairs.Items.Where((_, i) => i % 2 == 1).Select(file => (PdfDictionary)file.Resolve()).ToList();
        Equal(string.Join("|", files.Select(file => file.GetText("UF")).Order(StringComparer.Ordinal)), string.Join("|", (saved.Catalog.GetArray("AF") ?? new()).Items.Select(file => (PdfDictionary)file.Resolve()).Select(file => file.GetText("UF")).Order(StringComparer.Ordinal)), "associated:");
        for (int i = 2; i < pairs.Count; i += 2) True(((PdfString)pairs[i - 2]).Bytes.AsSpan().SequenceCompareTo(((PdfString)pairs[i]).Bytes) < 0, "in the order in which a reader looks for a name");
        return string.Join(", ", files.Select(file => { var held = (PdfStream)file.GetDict("EF")!.Get("F")!; return $"{file.GetText("UF")} {file.GetName("AFRelationship")} {held.Dictionary.GetName("Subtype")} \"{Encoding.UTF8.GetString(held.Decode())}\""; }));
    }

    private static PdfDocument Made(string name, string data, PdfAttachmentRelationship what = PdfAttachmentRelationship.Data, int pages = 1)
    {
        var doc = With(null, pages);
        doc.AttachFile(name, Encoding.UTF8.GetBytes(data), "text/csv", what, "About " + data, new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero));
        return doc;
    }

    [Theory, InlineData(false), InlineData(true)]
    public static void AFileThatIsAskedForComesUnderANameOfItsOwn(bool opened)
    {
        PdfDocument Source(string name, string data, PdfAttachmentRelationship what = PdfAttachmentRelationship.Data) { var doc = Made(name, data, what); return opened ? Opened(doc, strict: true) : doc; }
        var merged = PdfDocument.Merge(Bring, Source("list.csv", "one"), Source("list.csv", "two"), Source("list_2.csv", "three"), Source("list.csv", "four"), Source("plain", "five"), Source("plain", "six", PdfAttachmentRelationship.Alternative));
        Equal(0, merged.Warnings.Count);
        Equal("list.csv Data text/csv \"one\", list_2.csv Data text/csv \"two\", list_2_2.csv Data text/csv \"three\", list_3.csv Data text/csv \"four\", plain Data text/csv \"five\", plain_2 Unspecified text/csv \"six\"", Attached(merged));
        var file = (PdfDictionary)RoundTrip(merged).Catalog.GetDict("Names")!.GetDict("EmbeddedFiles")!.GetArray("Names")![1].Resolve();
        Equal("About one", file.GetText("Desc"));
        Equal("D:20270102030405Z", ((PdfStream)file.GetDict("EF")!.Get("F")!).Dictionary.GetDict("Params")!.GetText("ModDate")?.Replace("+00'00'", "Z").Replace("+00'00", "Z"));
        // One that is attached afterwards finds its name taken.
        Throws<ArgumentException>(() => merged.AttachFile("list_3.csv", []));
        merged.AttachFile("a.csv", "z"u8.ToArray());
        Assert.StartsWith("a.csv Unspecified application/octet-stream \"z\", list.csv", Attached(merged));
    }

    /// <summary>One page of a file does not take along what is attached to all of it, and a page a call does not bring it a hundred times.</summary>
    [Fact]
    public static void AFileComesOnlyWithAllPagesInOneCall()
    {
        var source = Opened(Made("a.csv", "SECRET", pages: 3));
        var part = new PdfDocument();
        for (int i = 0; i < 3; i++) part.ImportPages(source, Bring, i, 1);
        Equal("", Attached(part));
        Equal(1, Said(part).Length);
        part.ImportPages(source, Bring, 0, 3);
        Equal("a.csv Data text/csv \"SECRET\"", Attached(part));
        part.ImportPages(source);
        Equal("a.csv Data text/csv \"SECRET\"", Attached(part));
        var none = new PdfDocument();
        none.ImportPages(source, new PdfImportOptions { Bookmarks = false });
        Equal(1, Said(none).Length);
        var nothing = PdfDocument.Merge(Bring, With(null));
        True(!nothing.Catalog.ContainsKey("AF") && !nothing.Catalog.ContainsKey("Names"), "a source without files leaves no trace");
    }

    /// <summary>The files another program attached: in lists of their own, as associated files alone, without a kind, packed, and one that is a file elsewhere.</summary>
    [Fact]
    public static void WhatAnotherProgramAttachedComes()
    {
        byte[] packed;
        using (var into = new MemoryStream()) { using (var z = new System.IO.Compression.ZLibStream(into, System.IO.Compression.CompressionLevel.Optimal)) z.Write("PACKED"u8); packed = into.ToArray(); }
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /Names <</EmbeddedFiles <</Kids [4 0 R 5 0 R]>>>> /AF [6 0 R 9 0 R]>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 100 100]>>", "<</Limits [(a) (a)] /Names [(a) 6 0 R]>>", "<</Limits [(b) (c)] /Names [(b) 7 0 R (c) 8 0 R]>>",
            "<</F (old.txt) /UF (new.txt) /EF <</F 10 0 R>> /AFRelationship /Source>>", "<</F (elsewhere.txt)>>", "<</F (outside.txt) /EF <</F 11 0 R>>>>", "<</F (alone.txt) /EF <</F 10 0 R>> /JS (app.alert)>>",
            RawPdf.Stream("/Filter /FlateDecode /Params <</Size 6>>", packed), RawPdf.Stream("/F (c.txt)", []));
        var merged = PdfDocument.Merge(Bring, PdfDocument.Open(file, new PdfOpenOptions { Strict = true }));
        Equal("alone.txt Unspecified application/octet-stream \"PACKED\", new.txt Source application/octet-stream \"PACKED\"", Attached(merged));
        // Two of the four hold nothing. One stream is there once.
        Assert.EndsWith("has 2 attached files that were left behind: NuxPdf found no data in them that it can copy.", Assert.Single(Said(merged)));
        merged.CompressObjects = false;
        string text = Encoding.Latin1.GetString(merged.ToArray());
        Equal(1, text.Split("/EmbeddedFile ").Length - 1 + text.Split("/EmbeddedFile/").Length - 1 + text.Split("/EmbeddedFile\n").Length - 1, "streams");
        Assert.DoesNotContain("app.alert", text);
    }

    [Fact]
    public static void AFileThatAPageHasTooIsThereOnce()
    {
        var file = File("page.xml");
        var source = With(new PdfDictionary { ["Names"] = Pairs(file) });
        source.Pages[0].Dictionary["AF"] = new PdfArray(new PdfObject[] { file });
        var merged = PdfDocument.Merge(Bring, Opened(source));
        Equal(0, merged.Warnings.Count);
        Equal("page.xml Unspecified application/octet-stream \"DATA OF page.xml\"", Attached(merged));
        var saved = RoundTrip(merged);
        var ofPage = ((PdfDictionary)saved.Pages[0].Dictionary.GetArray("AF")![0].Resolve()).GetDict("EF")!.Get("F");
        True(ReferenceEquals(ofPage, ((PdfDictionary)saved.Catalog.GetArray("AF")![0].Resolve()).GetDict("EF")!.Get("F")), "both lead to one stream");
    }

    /// <summary>The files that a target has are kept, whichever way it lists them.</summary>
    [Fact]
    public static void TheFilesOfTheTargetStayBesideThoseThatCome()
    {
        var target = Opened(With(new PdfDictionary { ["Names"] = Pairs(File("a.xml"), File("b.xml")) }), strict: true);
        target.ImportPages(Made("a.xml", "other"), Bring);
        var names = RoundTrip(target).Catalog.GetDict("Names")!.GetDict("EmbeddedFiles")!.GetArray("Names")!;
        Equal("a.xml a_2.xml b.xml", string.Join(" ", names.Items.Select(one => one.Resolve()).OfType<PdfDictionary>().Select(one => one.GetText("UF") ?? one.GetText("F")).Order(StringComparer.Ordinal)));
    }

    [Fact]
    public static void AMergedInvoiceIsNoInvoiceAndOnlyPdfA3TakesTheFiles()
    {
        PdfDocument Invoice(string number)
        {
            var doc = new NuxPdf.Layout.Document { Title = number };
            doc.AddSection().AddHeading(number);
            var pdf = doc.Render();
            pdf.AttachInvoice(InvoiceTests.Xml("urn:cen.eu:en16931:2017"));
            return pdf;
        }
        var merged = PdfDocument.Merge(Bring, Invoice("1"), Invoice("2"));
        merged.Info.Title = "Two invoices";
        Equal(PdfALevel.A3u, merged.PdfA);
        string xml = "\"" + Encoding.UTF8.GetString(InvoiceTests.Xml("urn:cen.eu:en16931:2017")) + "\"";
        Equal($"factur-x.xml Unspecified text/xml {xml}, factur-x_2.xml Unspecified text/xml {xml}", Attached(merged));
        string metadata = Encoding.UTF8.GetString(((PdfStream)RoundTrip(merged).Catalog.Get("Metadata")!).Decode());
        True(metadata.Contains("pdfaid") && !metadata.Contains("factur-x"), "it is PDF/A and does not say that it is an invoice");
        merged.PdfA = PdfALevel.A2u;
        Assert.Contains("or import without PdfImportOptions.AttachedFiles", Assert.Throws<InvalidOperationException>(() => merged.ToArray()).Message);
    }

    [Fact]
    public static void AStrictSourceRefusesADamagedListOnlyWhereItsFilesAreAskedFor()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /Names <</EmbeddedFiles <</Kids [4 0 R 5 0 R]>>>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 100 100]>>", "<</Names [(a) 6 0 R]>>", "<</Names [(b)", "<</Type /Filespec /F (a) /EF <</F 7 0 R>>>>", RawPdf.Stream("", "A"u8.ToArray()));
        var target = new PdfDocument();
        var strict = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        Throws<PdfFormatException>(() => target.ImportPages(strict, Bring));
        Equal(0, target.Pages.Count);
        target.ImportPages(strict);
        target.ImportPages(PdfDocument.Open(file), Bring);
        Equal("a Unspecified application/octet-stream \"A\"", Attached(target));
    }

    /// <summary>One value that many attached files name is not copied for each of them.</summary>
    [Theory]
    [InlineData("/Params 5 0 R")]
    [InlineData("/Params <</Size 5 0 R /CheckSum 13 0 R>>")]
    [InlineData("/Filter 5 0 R")]
    [InlineData("/DecodeParms <</Columns 5 0 R>>")]
    [InlineData("/DecodeParms 13 0 R")]
    [InlineData("one stream")]
    public static void AValueThatAllFilesNameIsNotCopiedForEach(string stream)
    {
        const int many = 5_000;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R /Names <</EmbeddedFiles 4 0 R>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 100 100]>>",
            "<</Names [" + string.Concat(Enumerable.Range(0, many).Select(i => $"(n{i:D6}) {2 * i + 14} 0 R ")) + "]>>", .. ImportBookmarksTests.Nested(5), stream == "/DecodeParms 13 0 R" ? "[" + string.Concat(Enumerable.Repeat("null ", 400)) + "]" : "(" + new string('c', 1900) + ")",
            .. Enumerable.Range(0, many).SelectMany(i => new[] { $"<</F (a{i}) /Desc 13 0 R /AFRelationship /Data /EF <</F {(stream == "one stream" ? 15 : 2 * i + 15)} 0 R>>>>",
                stream == "one stream" ? i > 0 ? "null" : RawPdf.Stream($"/DecodeParms <<{string.Concat(Enumerable.Range(0, 48).Select(k => $"/{new string('k', 200)}{k} 1 "))}>>", "DATA"u8.ToArray()) : RawPdf.Stream(stream, "DATA"u8.ToArray()) })]);
        long cost = ImportBookmarksTests.CostOf(file, Bring);
        True(cost < (stream == "one stream" ? 45 : 150), $"{cost} bytes for each of the file");
    }

    /// <summary>The files of an encrypted document can be read in the merged one, encrypted or not, beside others of their names.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void TheFilesOfAnEncryptedDocumentCome(bool encryptTarget)
    {
        PdfDocument Locked(string data)
        {
            var doc = Made("list.csv", data);
            doc.Security.Encrypt("", "owner");
            return PdfDocument.Open(doc.ToArray(), new PdfOpenOptions { Password = "owner" });
        }
        var merged = PdfDocument.Merge(Bring, Locked("one"), Made("list.csv", "two"), Locked("three"));
        Equal(0, merged.Warnings.Count);
        if (encryptTarget)
        {
            merged.Security.Encrypt("", "other");
            Equal("list.csv Data text/csv \"one\", list_2.csv Data text/csv \"two\", list_3.csv Data text/csv \"three\"", Attached(PdfDocument.Open(merged.ToArray(), new PdfOpenOptions { Password = "other" })));
            return;
        }
        merged.Security.RemoveEncryption();
        Equal("list.csv Data text/csv \"one\", list_2.csv Data text/csv \"two\", list_3.csv Data text/csv \"three\"", Attached(merged));
    }

    /// <summary>Many files of one name, a list that leads back to itself, and one long description for all.</summary>
    [Fact]
    public static void ManyFilesOfOneNameCostLittle()
    {
        const int many = 20_000;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R /Names <</EmbeddedFiles 4 0 R>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 100 100]>>",
            "<</Kids [4 0 R] /Names [" + string.Concat(Enumerable.Range(0, many).Select(i => $"(n{i:D6}) {i + 7} 0 R ")) + "]>>", RawPdf.Stream("", "DATA"u8.ToArray()), "(" + new string('d', 200_000) + ")",
            .. Enumerable.Range(0, many).Select(_ => "<</F (same.txt) /Desc 6 0 R /EF <</F 5 0 R>>>>")]);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var merged = PdfDocument.Merge(Bring, PdfDocument.Open(file), PdfDocument.Open(file));
        byte[] saved = merged.ToArray();
        InTime(clock.ElapsedMilliseconds < 5000, $"{clock.ElapsedMilliseconds} ms");
        True(saved.Length < 3 * file.Length, $"{saved.Length} bytes from {file.Length}");
        Equal(2 * 2 * many, PdfDocument.Open(saved).Catalog.GetDict("Names")!.GetDict("EmbeddedFiles")!.GetArray("Names")!.Count);
    }
}

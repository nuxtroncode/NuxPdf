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
        Equal("The document that page 1 of this one was imported from has 1 attached file that was left behind: importing copies pages, and what is attached to a document as a whole belongs to none of them. To keep it, open the file that has it and import the pages of the others into it.", said[0]);
        Equal("The document that page 4 of this one was imported from has 2 attached files that were left behind: importing copies pages, and what is attached to a document as a whole belongs to none of them. To keep them, open the file that has them and import the pages of the others into it.", said[1]);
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

    /// <summary>What the message advises: the files of the document that is opened stay, also in strict mode, and it is told of the other's.</summary>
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
}

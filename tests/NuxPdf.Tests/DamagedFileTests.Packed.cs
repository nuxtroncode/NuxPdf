using System.Diagnostics;
using System.Text;
using NuxPdf;
using NuxPdf.IO;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-106. A file whose objects are in object streams and which lost its table, which is a cross-reference
/// stream then: the objects are found by reading through the object streams, the catalog among them, and the
/// newest of several is used. What that takes stays within the limits for unpacking.
/// </summary>
public static partial class DamagedFileTests
{
    // ---- files without a table ---------------------------------------------------------------------------

    private const string TableLost = "The cross-reference table of the file, which says where each object is, could not be used: The file has no 'startxref' line, which says where the table is: the end of the file is missing or damaged. The objects were found by reading through the whole file instead.";
    private static string TrailerLost(int catalog) => $"The file has no trailer that could be read, which is where a PDF names its document catalog. Object {catalog}, which says it is a catalog, is used. What only the trailer names is not available: the document information (title, author and so on) and the file identifier.";
    private const string NoCatalog = "The file has no document catalog, which is what leads to its pages: none is named by its trailer, and none was found among its objects. The file is damaged beyond repair, or most of it is missing.";
    private const string MayBeProtected = " It has object streams, which hold its objects in packed form, and they could not be read. The file may be protected with a password: the trailer that would say so is missing, and without it a protected file cannot be opened.";
    private const string TooMuchWork = "The object streams of the file, which hold its objects in packed form, share their data, or hold so many broken objects that reading them takes far more than the size of the file accounts for: object stream ";

    /// <summary>Objects one after the other, with no table and no trailer after them.</summary>
    private static byte[] WithoutTable(params (int Number, string Body)[] objects) =>
        Encoding.Latin1.GetBytes("%PDF-1.7\n%âãÏÓ\n" + string.Concat(objects.Select(o => $"{o.Number} 0 obj\n{o.Body}\nendobj\n")));

    private static byte[] Then(this byte[] file, string more) => file.Concat(Encoding.Latin1.GetBytes(more)).ToArray();

    private static string PageOf(int width, string more = "") => $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 {width} 300]{more}>>";

    /// <summary>A catalog, a page tree and a page that is this wide, all in one object stream.</summary>
    private static string PackedDocument(int width, bool pack = true) => ObjectStream(pack, (1, Catalog), (2, Pages), (3, PageOf(width)));

    private static string Widths(PdfDocument doc) => string.Join(" ", doc.Pages.Select(page => page.Width));

    private static string WidthsOf(byte[] file)
    {
        var doc = PdfDocument.Open(file);
        True(doc.Warnings.Any(w => w.Kind == PdfWarningKind.CrossReferenceRebuilt), "the table was rebuilt, and that is told");
        // What is saved needs no repair.
        string widths = Widths(doc);
        Equal(widths, Widths(PdfDocument.Open(doc.ToArray(), Strict)), "the file that is saved:");
        return widths;
    }

    // ---- found, and told ---------------------------------------------------------------------------------

    [Fact]
    public static void AFileOfCompressedObjectsThatLostItsCrossReferenceStreamIsRead()
    {
        // What this library writes by default: the objects are in object streams, the catalog among them, and
        // the table is a cross-reference stream at the end. The file is cut where that stream starts, as a
        // download that stopped early is. Every object is still there.
        var made = new PdfDocument();
        for (int i = 0; i < 300; i++) made.AddPage().Graphics.DrawString("Still here " + i, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 20, 20);
        True(made.CompressObjects, "objects are compressed unless that is turned off");
        byte[] whole = made.ToArray();
        byte[] cut = CutBeforeItsTable(whole);
        True(!Text(cut).Contains("/Type /Catalog") && !Text(cut).Contains("/Type/Catalog"), "the catalog is inside an object stream");
        True(Text(cut).Split("/ObjStm").Length > 2, "there are several object streams");

        var doc = PdfDocument.Open(cut);
        Equal(300, doc.Pages.Count);
        var expected = PdfDocument.Open(whole, Strict);
        for (int i = 0; i < 300; i++) Equal(ContentOf(expected.Pages[i]), ContentOf(doc.Pages[i]), $"the content of page {i + 1}:");
        doc.ToArray();
        Assert.Equal(
            new[] { (PdfWarningKind.CrossReferenceRebuilt, TableLost), (PdfWarningKind.TrailerRepaired, TrailerLost(1)) },
            doc.Warnings.Select(w => (w.Kind, w.Message)));
        Equal(1, doc.Warnings[1].ObjectNumber);

        Assert.Equal(TableLost + StrictAdvice, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(cut, Strict)).Message);
    }

    private static byte[] CutBeforeItsTable(byte[] whole)
    {
        string text = Text(whole);
        int table = text.LastIndexOf(" obj", text.LastIndexOf("startxref", StringComparison.Ordinal), StringComparison.Ordinal);
        return whole[..(text.LastIndexOf('\n', table) + 1)];
    }

    [Theory]
    [InlineData("<</Type /Catalog /Pages 2 0 R>>", true, false)]
    [InlineData("<</Type /Catalog /Pages 2 0 R>>", false, false)]
    [InlineData("<</Type /Catalog /Pages 2 0 R>>", true, true)]
    [InlineData("<</Pages 2 0 R /Type/Cat#61log>>", true, false)]
    public static void TheCatalogIsFoundHoweverItsObjectStreamIsPackedAndItsNameIsWritten(string catalog, bool pack, bool lzw) =>
        Equal("200", WidthsOf(WithoutTable((9, ObjectStream(pack, lzw, (7, "null"), (1, catalog), (2, Pages), (3, PageOf(200)))))));

    [Fact]
    public static void WhatOnlyNamesTheTypeOfACatalogIsNone() =>
        Assert.Equal(NoCatalog, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(WithoutTable(
            (9, ObjectStream(true, (1, "<</Kind /Catalog /Pages 2 0 R>>"), (4, "/Catalog"), (5, "[/Type /Catalog]"), (2, Pages), (3, PageOf(200))))))).Message);

    [Fact]
    public static void ATrailerThatIsLeftAndNamesNoCatalogIsRepaired()
    {
        var doc = PdfDocument.Open(WithoutTable((9, PackedDocument(200)), (5, "<</Title (Kept)>>")).Then("trailer\n<</Size 10 /Root 77 0 R /Info 5 0 R>>\n"));
        Equal("200", Widths(doc));
        Equal("Kept", doc.Info.Title);
        Assert.Equal("The trailer of the file does not lead to a document catalog (its /Root is missing or damaged). Object 1, which says it is a catalog, is used.",
            Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.TrailerRepaired).Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TheCatalogTheTrailerNamesIsUsedAlsoWhenReadingItIsWhatFoundTheTableWrong(bool anotherCatalog)
    {
        // The table has the catalog in the wrong object stream. The reader finds that out while it reads the
        // catalog. The trailer is in order, and nothing is said about it, also when a newer catalog is there.
        byte[] file = ModernFile(
            new[] { (4, Content), (5, PackedDocument(200)), (6, ObjectStream(true, (8, "null"))), (7, ObjectStream(true, anotherCatalog ? (10, "<</Type /Catalog /Pages 20 0 R>>") : (10, "null"))) },
            new[] { (1, 6, 5), (2, 5, 1), (3, 5, 2) });
        var doc = PdfDocument.Open(file);
        Equal("200", Widths(doc));
        Equal(PdfWarningKind.CrossReferenceRebuilt, Assert.Single(doc.Warnings).Kind);
    }

    // ---- the newest --------------------------------------------------------------------------------------

    [Theory]
    [InlineData("ss")]
    [InlineData("so")]
    [InlineData("os")]
    [InlineData("oo")]
    public static void OfTwoVersionsOfAnObjectTheNewerIsUsed(string how)
    {
        // The page as it was saved first and last, each time in an object stream (s) or by itself (o).
        const string width = "300";
        var objects = new List<(int, string)> { (9, ObjectStream(true, (1, Catalog), (2, Pages))) };
        for (int i = 0; i < 2; i++)
        {
            string page = PageOf(200 + 100 * i);
            objects.Add(how[i] == 's' ? (20 + i, ObjectStream(true, (3, page))) : (3, page));
        }
        Equal(width, WidthsOf(WithoutTable(objects.ToArray())));
        // The numbers of the streams do not tell which is newer, and neither does the order their numbers are first met in.
        if (how == "ss") Equal(width, WidthsOf(WithoutTable((21, "null"), (20, "null"), objects[0], objects[1], objects[2])));
        if (how == "ss") Equal(width, WidthsOf(WithoutTable(objects[0], (21, ObjectStream(true, (3, PageOf(200)))), (20, ObjectStream(true, (3, PageOf(300)))))));
    }

    [Theory]
    [InlineData("ss")]
    [InlineData("so")]
    [InlineData("os")]
    [InlineData("oo")]
    public static void OfTwoCatalogsTheNewerIsUsed(string how)
    {
        // Two catalogs with numbers of their own, each with its own pages. The newer has the lower number.
        var objects = new List<(int, string)>();
        for (int i = 0; i < 2; i++)
        {
            int n = i == 0 ? 11 : 1;
            string catalog = $"<</Type /Catalog /Pages {n + 1} 0 R>>";
            objects.Add((n + 1, $"<</Type /Pages /Kids [{n + 2} 0 R] /Count 1>>"));
            objects.Add((n + 2, $"<</Type /Page /Parent {n + 1} 0 R /MediaBox [0 0 {200 + 100 * i} 300]>>"));
            objects.Add(how[i] == 's' ? (30 + i, ObjectStream(true, (n, catalog))) : (n, catalog));
        }
        Equal("300", WidthsOf(WithoutTable(objects.ToArray())));
        // The number of the newer one was met before, as that of something else.
        Equal("300", WidthsOf(WithoutTable(objects.Prepend((how[1] == 's' ? 31 : 1, "null")).ToArray())));
    }

    [Fact]
    public static void ACatalogWhoseNumberIsNowThatOfSomethingElseIsNoCatalogAnyMore()
    {
        // Object 10 was the catalog, and is a number since the last save. The other catalog is older and still one.
        byte[] file = WithoutTable((9, PackedDocument(200)), (8, ObjectStream(true, (10, "<</Type /Catalog /Pages 99 0 R>>"))), (7, ObjectStream(true, (10, "12"))));
        Equal("200", WidthsOf(file));
        file = WithoutTable((9, PackedDocument(200)), (10, "<</Type /Catalog /Pages 99 0 R>>"), (7, ObjectStream(true, (10, "12"))));
        Equal("200", WidthsOf(file));
    }

    [Theory]
    [InlineData("<</Type /Page /MediaBox [0 0 300")]
    [InlineData("")]
    public static void ANewerVersionThatCannotBeReadDoesNotTakeThePlaceOfAnOlderOne(string broken) =>
        Equal("200", WidthsOf(WithoutTable((9, PackedDocument(200)), (3, PageOf(200)), (8, ObjectStream(true, (3, broken))))));

    [Fact]
    public static void TheNumberOfAnObjectStreamStaysThatOfTheStream()
    {
        // The last stream says it holds an object 9, which is the stream that holds everything, and an object 8,
        // which is itself.
        Equal("200", WidthsOf(WithoutTable((9, PackedDocument(200)), (8, ObjectStream(true, (9, "null"), (8, "null"))))));
    }

    [Fact]
    public static void TheFirstOfTwoObjectsWithOneNumberInOneStreamIsUsed() =>
        Equal("200", WidthsOf(WithoutTable((9, ObjectStream(true, (1, Catalog), (2, Pages), (3, PageOf(200)), (3, PageOf(300)))))));

    [Fact]
    public static void AnOlderSaveIsReadWhenTheNewerOneLostItsObjectStreamAndTheLossIsTold()
    {
        // The file ends in the middle of the object stream of the last save.
        byte[] file = WithoutTable((9, PackedDocument(200)), (8, PackedDocument(300, pack: false)));
        int at = Text(file).LastIndexOf("/Kids", StringComparison.Ordinal);
        var doc = PdfDocument.Open(file[..at]);
        Equal("200", Widths(doc));
        var told = Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable);
        Equal(8, told.ObjectNumber);
        Assert.StartsWith("Object stream 8, which holds other objects in packed form, could not be read, so the objects in it are missing from the document, or an earlier version of them is used: The stream of object 8, whose data starts at ", told.Message);
        Assert.EndsWith(", has no 'endstream' after it: the file is cut off or the stream is damaged.", told.Message);
    }

    // ---- the table is set aside after the file was opened ------------------------------------------------

    /// <summary>
    /// A file whose table has the font of the page (5) in a wrong place, so that asking for the font sets the
    /// table aside, and which has more objects than its table: those are only found then.
    /// </summary>
    /// <param name="page">More entries of the page.</param>
    /// <param name="objects">The other objects, in the order of the file, and whether the table has them there.</param>
    /// <param name="packed">Where the table has the objects in object streams.</param>
    /// <param name="wrong">False for the same file with a table that is right about the font.</param>
    private static byte[] SetAsideLater(string page, (int Number, string Body, bool Listed)[] objects, (int Number, int Stream, int Index)[] packed, bool wrong = true)
    {
        var all = new (int Number, string Body, bool Listed)[]
        {
            (1, Catalog, true), (2, Pages, true), (4, Content, true), (5, Font, true),
            (3, $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 4 0 R /Resources <</Font <</F1 5 0 R>>>>{page}>>", true),
        }.Concat(objects).ToArray();
        string text = "%PDF-1.7\n%âãÏÓ\n";
        var places = new Dictionary<int, int>();
        foreach (var (number, body, listed) in all)
        {
            if (listed) places[number] = text.Length;
            text += $"{number} 0 obj\n{body}\nendobj\n";
        }
        const int size = 60;
        var rows = new byte[size * 7];
        void Row(int number, byte type, int a, int b) { rows[number * 7] = type; BitConverter.GetBytes(a).Reverse().ToArray().CopyTo(rows, number * 7 + 1); rows[number * 7 + 6] = (byte)b; }
        foreach (var (number, place) in places) Row(number, 1, wrong && number == 5 ? place + 3 : place, 0);
        foreach (var (number, stream, index) in packed) Row(number, 2, stream, index);
        Row(size - 1, 1, text.Length, 0);
        return Encoding.Latin1.GetBytes(text + $"{size - 1} 0 obj\n{RawPdf.Stream($"/Type /XRef /Size {size} /W [1 4 2] /Root 1 0 R", rows)}\nendobj\nstartxref\n{text.Length}\n%%EOF\n");
    }

    private static string? NumberOf(PdfDocument doc, string key) => (doc.Pages[0].Dictionary.Get(key) as PdfNumber)?.AsLong.ToString();

    [Fact]
    public static void AnObjectInAnObjectStreamThatTheFileGaveUpDoesNotComeBack()
    {
        // The table has 20 and 21 of object stream 10 as given up, and the program sees that for 20.
        (int, string, bool)[] objects = [(10, ObjectStream(true, (20, "20"), (22, "22")), true), (11, ObjectStream(true, (20, "201")), true)];
        byte[] Make(bool wrong) => SetAsideLater(" /A 20 0 R /B 22 0 R", objects, [(22, 10, 1)], wrong);
        var doc = PdfDocument.Open(Make(true));
        Equal(null, NumberOf(doc, "A"));
        Equal("Helvetica", FontOfPage(doc));
        Equal(PdfWarningKind.CrossReferenceRebuilt, Assert.Single(doc.Warnings).Kind);
        Equal(null, NumberOf(doc, "A"));
        Equal("22", NumberOf(doc, "B"));
        var sound = PdfDocument.Open(Make(false), Strict);
        Equal(null, NumberOf(sound, "A"));
        True(SavedTheSameEveryTime(doc).AsSpan().SequenceEqual(SavedTheSameEveryTime(sound)), "the file is saved as the one with the sound table is");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AnObjectTheProgramHasSeenStaysWhenANewerOneIsFound(bool packedBefore)
    {
        // The table does not know of the last object stream. Object 20 was seen before it is found, and changed.
        (int, string, bool) older = packedBefore ? (10, ObjectStream(true, (20, "[1]"), (21, "1")), true) : (20, "[1]", true);
        var doc = PdfDocument.Open(SetAsideLater(" /A 20 0 R /B 21 0 R",
            packedBefore ? [older, (11, ObjectStream(true, (20, "[2]"), (21, "2")), false)] : [older, (21, "1", true), (11, ObjectStream(true, (20, "[2]"), (21, "2")), false)],
            packedBefore ? [(20, 10, 0), (21, 10, 1)] : []));
        var seen = Assert.IsType<PdfArray>(doc.Pages[0].Dictionary.Get("A"));
        seen.Add(new PdfNumber(7L));
        Equal("Helvetica", FontOfPage(doc));
        Assert.Same(seen, doc.Pages[0].Dictionary.Get("A"));
        // Nobody has seen object 21: it is the newest that reading through the file finds.
        Equal("2", NumberOf(doc, "B"));
        doc.ToArray();
        Equal(PdfWarningKind.CrossReferenceRebuilt, Assert.Single(doc.Warnings).Kind);
    }

    [Theory]
    [InlineData("not asked for")]
    [InlineData("seen as null")]
    [InlineData("seen as null, and named by the table")]
    [InlineData("asked for by the reader alone")]
    [InlineData("given a value")]
    [InlineData("seen as an older one")]
    public static void AnObjectStreamThatOnlyTheRebuildFindsIsReadWhateverItsNumberWasBefore(string before)
    {
        // The table does not have the last object stream, 11. The page names it, so the program can have seen its
        // number as nothing, or as the object stream of an earlier save that has other objects.
        (int, string, bool)[] objects = [(21, "1", true), (11, ObjectStream(true, (30, "30"), (31, "31")), before == "seen as an older one"), (11, ObjectStream(true, (21, "2"), (22, "22")), false)];
        if (before != "seen as an older one") objects = [objects[0], objects[2]];
        var doc = PdfDocument.Open(SetAsideLater(" /A 11 0 R /B 21 0 R /C 22 0 R", objects, before.EndsWith("table", StringComparison.Ordinal) || before.EndsWith("alone", StringComparison.Ordinal) ? [(22, 11, 1)] : []));
        var page = doc.Pages[0].Dictionary;
        var stream = Assert.IsType<PdfRef>(page["A"]);
        var mine = new PdfString("mine"u8.ToArray());
        object? seen = null;
        // The table has object 22 in stream 11 and does not have the stream: this is what sets it aside.
        bool alone = before == "asked for by the reader alone";
        if (alone) Equal("22", NumberOf(doc, "C"));
        else if (before != "not asked for") seen = page.Get("A");
        if (!alone) True(before == "seen as an older one" ? seen is PdfStream : seen is null, "what the program sees first");
        if (before == "given a value") stream.Value = mine;
        Equal("Helvetica", FontOfPage(doc));
        Equal("2", NumberOf(doc, "B"));
        Equal("22", NumberOf(doc, "C"));
        // What the program has seen under the number of the stream is what it stays.
        if (before == "given a value") Assert.Same(mine, page.Get("A"));
        else if (alone) True(page.Get("A") is PdfStream, "the program never saw the number of the stream as null");
        else if (before != "not asked for") Assert.Same(seen, page.Get("A"));
        Equal(PdfWarningKind.CrossReferenceRebuilt, Assert.Single(doc.Warnings).Kind);
    }

    // ---- damage in what was saved last ------------------------------------------------------------------

    [Theory]
    [InlineData("<</Type /Catalxg /Pages 2 0 R>>", true, "none", 8)]
    [InlineData("(no catalog)", true, "none", 8)]
    [InlineData("(no catalog)", true, "trailer", 8)]
    [InlineData("<</Type /Catalxg>>", true, "trailer", 8)]
    [InlineData("<</Type /Catalxg /Pages 2 0 R>>", false, "none", 0)]
    [InlineData("(no catalog)", false, "none", 0)]
    [InlineData("<</Type /Catalxg>>", false, "trailer", 0)]
    public static void ACatalogWhoseNewerVersionIsNoneIsUsed(string newer, bool packed, string left, int stream)
    {
        byte[] file = WithoutTable((1, "<</Type /Catalog /Pages 2 0 R /Save (first)>>"), (2, Pages), (3, PageOf(200)), (1, "<</Type /Catalog /Pages 2 0 R /Save (second)>>"),
            packed ? (8, ObjectStream(true, (1, newer))) : (1, newer));
        if (left == "trailer") file = file.Then("trailer\n<</Size 9 /Root 1 0 R>>\n");
        Equal("200", WidthsOf(file));
        var doc = PdfDocument.Open(file);
        Equal("second", Assert.IsType<PdfString>(doc.Catalog.Get("Save")).ToText());
        Assert.Equal($"Object 1 is the document catalog, and the version of it that was saved last{(stream > 0 ? $", in object stream {stream}," : "")} is not a catalog, so it is damaged. An earlier version of it is used, and what was changed in the document since then may be missing.",
            Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable).Message);
        Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void AnEarlierVersionThatIsUsedForOneThatCannotBeReadIsTold(bool catalogPacked)
    {
        // The last save took page 4 out, and its page tree is broken: the page is back, and that is told.
        const string both = "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>";
        string newer = ObjectStream(false, (2, "<</Type /Pages /Kids [3 0 R"));
        byte[] file = catalogPacked
            ? WithoutTable((9, ObjectStream(true, (1, Catalog), (2, both), (3, PageOf(200)), (4, PageOf(400)))), (8, newer))
            : WithoutTable((1, Catalog), (2, both), (3, PageOf(200)), (4, PageOf(400)), (8, newer));
        var doc = PdfDocument.Open(file);
        Equal("200 400", Widths(doc));
        var told = Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable);
        Equal(2, told.ObjectNumber);
        Assert.StartsWith("Object 2 was saved again in object stream 8, and that version of it could not be read. The earlier version is used, and what was changed in it since then is missing from the document: The array", told.Message);
    }

    [Fact]
    public static void AnObjectStreamWithoutAnEndIsToldAlsoWhenTheCatalogStandsByItself()
    {
        byte[] whole = WithoutTable((1, Catalog), (2, Pages), (3, PageOf(200)), (8, ObjectStream(true, (2, "<</Type /Pages /Kids [] /Count 0>>"))));
        var doc = PdfDocument.Open(whole[..Text(whole).LastIndexOf("endstream", StringComparison.Ordinal)]);
        Equal("200", Widths(doc));
        var told = Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable);
        Equal(8, told.ObjectNumber);
        Assert.StartsWith("Object stream 8, which holds other objects in packed form, could not be read, so the objects in it are missing from the document, or an earlier version of them is used: The stream of object 8,", told.Message);
    }

    // ---- another file inside -----------------------------------------------------------------------------

    [Theory]
    [InlineData(40, false, false)]
    [InlineData(40, true, false)]
    [InlineData(40, false, true)]
    [InlineData(40, true, true)]
    [InlineData(8, true, false)]
    [InlineData(3, true, false)]
    public static void ObjectsOfAnAttachedPdfThatIsNotPackedDoNotTakeThePlaceOfTheObjectsOfTheFile(int attachment, bool attachedLast, bool attachedByItself)
    {
        // The attached file has the same numbers as the file around it, and its objects are in object stream 8
        // or stand by themselves. In one case that is the number of the attachment too, in one that of the page.
        string inner = Text(attachedByItself ? WithoutTable((1, Catalog), (2, Pages), (3, PageOf(700))) : WithoutTable((8, PackedDocument(700)), (3, "null")));
        var attached = (attachment, RawPdf.Stream("/Type /EmbeddedFile", Encoding.Latin1.GetBytes(inner)));
        var own = (9, attachment == 3 ? ObjectStream(true, (1, Catalog), (2, "<</Type /Pages /Kids [4 0 R] /Count 1>>"), (4, PageOf(200))) : PackedDocument(200));
        Equal("200", WidthsOf(attachedLast ? WithoutTable(own, attached) : WithoutTable(attached, own)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public static void ObjectsThatStandByThemselvesKeepTheirNumbersWhenAnAttachedPdfHasThemToo(bool attachmentReplaced, bool lengthLater)
    {
        // Nothing is in object streams here. The attached file comes last, has a trailer of its own, and names its
        // own protection. In one case a later save took the attachment out again. In one the length of the
        // attachment is an object after it, with a number the attached file uses for something else.
        string inner = Text(WithoutTable((1, Catalog), (2, Pages), (3, PageOf(700)), (4, "(attached)"), (5, "<</Filter /Standard /V 1 /R 2 /O (o) /U (u) /P -4>>")))
            + "trailer\n<</Size 6 /Root 1 0 R /Encrypt 5 0 R /Info 3 0 R>>\n";
        string attached = RawPdf.Stream("/Type /EmbeddedFile", Encoding.Latin1.GetBytes(inner));
        if (lengthLater) attached = attached.Replace($"/Length {inner.Length}", "/Length 41 0 R");
        var objects = new List<(int, string)> { (1, Catalog), (2, Pages), (3, PageOf(200, " /Note 4 0 R")), (4, "(own)"), (40, attached), (41, inner.Length.ToString()) };
        if (attachmentReplaced) objects.Add((40, "null"));
        byte[] file = WithoutTable(objects.ToArray());
        Equal("200", WidthsOf(file));
        var doc = PdfDocument.Open(file);
        Equal("own", Assert.IsType<PdfString>(doc.Pages[0].Dictionary.Get("Note")).ToText());
        doc.ToArray();
        Assert.Equal(new[] { PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.TrailerRepaired }, doc.Warnings.Select(w => w.Kind));
    }

    [Fact]
    public static void WhatTheTrailerOfAnAttachedPdfNamesIsUsedWhenNothingElseSaysWhereTheCatalogIs()
    {
        // The word that says object 1 is the catalog is damaged, and the trailer of the file is lost.
        string inner = Text(WithoutTable((1, Catalog), (2, Pages), (3, PageOf(700)))) + "trailer\n<</Size 4 /Root 1 0 R>>\n";
        byte[] file = WithoutTable((1, "<</Type /Catalxg /Pages 2 0 R /Lang (own)>>"), (2, Pages), (3, PageOf(200)), (40, RawPdf.Stream("", Encoding.Latin1.GetBytes(inner))));
        // The catalog of the attached file is one that is found, but its number is that of an object of the file.
        Equal("200", WidthsOf(file));
        byte[] broken = Encoding.Latin1.GetBytes(Text(file).Replace("/Type /Catalog", "/Type /Catalxg"));
        var doc = PdfDocument.Open(broken);
        Equal("200", Widths(doc));
        Equal("own", Assert.IsType<PdfString>(doc.Catalog.Get("Lang")).ToText());
        Assert.StartsWith("The file has no trailer that could be read, which is where a PDF names its document catalog. Object 1, which the trailer of an attached file names as one, is used.",
            Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.TrailerRepaired).Message);
    }

    [Fact]
    public static void AnAttachedPdfIsReadWhenTheFileHasNoCatalogThatCanBeRead()
    {
        // The object stream of the file has the number of the one in the attached file, and is broken.
        string inner = Text(WithoutTable((8, PackedDocument(700))));
        byte[] file = WithoutTable((8, ObjectStreamOf(3, 40, [1, 2, 3])), (40, RawPdf.Stream("", Encoding.Latin1.GetBytes(inner))));
        Equal("700", WidthsOf(file));
        Assert.Contains(PdfDocument.Open(file).Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable && w.ObjectNumber == 8);
    }

    [Fact]
    public static void ACatalogThatOnlyTheTrailerOutsideOfAnAttachedPdfNamesIsUsed()
    {
        // The object does not say that it is a catalog, and the attached file has no trailer.
        string inner = Text(WithoutTable((1, "<</Pages 2 0 R>>"), (2, Pages), (3, PageOf(700))));
        var doc = PdfDocument.Open(WithoutTable((40, RawPdf.Stream("", Encoding.Latin1.GetBytes(inner)))).Then("trailer\n<</Size 41 /Root 1 0 R>>\n"));
        Equal("700", Widths(doc));
        Assert.Contains(doc.Warnings, w => w.Message.Contains("Object 1, which a trailer outside of it names as one, is used.", StringComparison.Ordinal));
    }

    [Fact]
    public static void AnObjectStreamWithTheNumber0IsNotUsedAndThatIsTold()
    {
        var doc = PdfDocument.Open(WithoutTable((1, Catalog), (2, Pages), (3, PageOf(200)), (0, ObjectStream(true, (1, "<</Type /Catalog>>")))));
        Equal("200", Widths(doc));
        Assert.EndsWith("It has the number 0, which no object can have.", Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable).Message);
    }

    [Fact]
    public static void TheLengthOfAStreamCanBeInAnObjectStream()
    {
        // The data holds the word that ends a stream, so without its length it is cut short.
        const string data = "BT (endstream) Tj ET";
        byte[] file = WithoutTable((4, $"<</Length 7 0 R>>\nstream\n{data}\nendstream"), (9, ObjectStream(true, (1, Catalog), (2, Pages), (3, PageOf(200, " /Contents 4 0 R")), (7, data.Length.ToString()))));
        var doc = PdfDocument.Open(file);
        Equal(data, ContentOf(doc.Pages[0]).TrimEnd());
        Assert.Equal(new[] { PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.TrailerRepaired }, doc.Warnings.Select(w => w.Kind));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AnObjectOfTheFileTakesItsNumberFromAnObjectStreamOfAnAttachedPdf(bool attachedFirst)
    {
        // The page has the number of the attached file's object stream. Nothing else of that stream is used then:
        // object 50, which only it has, is an object this file does not have, which is null and no damage.
        var attached = (40, RawPdf.Stream("", Encoding.Latin1.GetBytes(Text(WithoutTable((3, ObjectStream(true, (1, Catalog), (50, "null"))))))));
        var own = (9, ObjectStream(true, (1, Catalog), (2, Pages), (3, PageOf(200, " /Extra 50 0 R"))));
        byte[] file = attachedFirst ? WithoutTable(attached, own) : WithoutTable(own, attached);
        Equal("200", WidthsOf(file));
        var doc = PdfDocument.Open(file);
        doc.ToArray();
        Assert.Equal(new[] { PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.TrailerRepaired }, doc.Warnings.Select(w => w.Kind));
    }

    [Fact]
    public static void AnObjectThatOnlyAnAttachedPdfHasIsStillFound()
    {
        // As before: a file that is damaged so that all of it is inside a stream is read.
        string inner = Text(WithoutTable((9, PackedDocument(200))));
        Equal("200", WidthsOf(WithoutTable((40, RawPdf.Stream("", Encoding.Latin1.GetBytes(inner))))));
    }

    [Fact]
    public static void AnObjectOfTheFileIsFoundWhenTheLengthOfAStreamBeforeItReachesPastIt()
    {
        // The length of object 5 ends at the 'endstream' of object 7, over a newer version of the page.
        string between = $"\nendstream\nendobj\n3 0 obj\n{PageOf(300)}\nendobj\n7 0 obj\n<</Length 4>>\nstream\nabcd";
        Equal("300", WidthsOf(WithoutTable((1, Catalog), (2, Pages), (3, PageOf(200)), (5, $"<</Length {2 + between.Length}>>\nstream\nxy{between}\nendstream"))));
    }

    [Fact]
    public static void AnAttachedPdfWhoseLengthIsLostIsNotToldFromTheFile() =>
        // Its data ends at the first 'endstream' then, which is that of a stream in the attached file. What comes
        // after that cannot be told from a later save.
        Equal("700", WidthsOf(WithoutTable((1, Catalog), (2, Pages), (3, PageOf(200)),
            (40, "<<>>\nstream\n" + Text(WithoutTable((4, RawPdf.Stream("", [65])), (3, PageOf(700)))) + "\nendstream"))));

    // ---- protected files ---------------------------------------------------------------------------------

    /// <summary>A protected file as this library saves it, with the encryption dictionary, which it writes into the trailer, also as an object, as other programs write it.</summary>
    private static byte[] ProtectedWithoutTable(bool dictionaryAsObject, string password = "")
    {
        var made = new PdfDocument();
        made.AddPage().Graphics.DrawString("Secret", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 20, 20);
        made.Security.Encrypt(password, "owner");
        byte[] whole = made.ToArray(), cut = CutBeforeItsTable(whole);
        True(Text(cut).Contains("/ObjStm"), "its objects are in object streams");
        if (!dictionaryAsObject) return cut;
        int start = Text(whole).LastIndexOf("/Encrypt", StringComparison.Ordinal) + 8;
        var parser = new PdfParser(whole, null, start);
        parser.ParseObject();
        return cut.Then("900 0 obj\n" + Text(whole)[start..parser.Pos] + "\nendobj\n");
    }

    [Fact]
    public static void AProtectedFileIsReadWhenItsEncryptionDictionaryIsLeft()
    {
        // AES-256: the key does not depend on what only the trailer has.
        byte[] cut = ProtectedWithoutTable(dictionaryAsObject: true, "user");
        var doc = PdfDocument.Open(cut, "user");
        Assert.Contains("Tj", ContentOf(doc.Pages[0]));
        True(doc.Security.WasEncrypted, "it is known to be protected");
        Assert.Equal(new[] { PdfWarningKind.CrossReferenceRebuilt, PdfWarningKind.TrailerRepaired }, doc.Warnings.Select(w => w.Kind));
        Throws<PdfPasswordException>(() => PdfDocument.Open(cut));
        Throws<PdfPasswordException>(() => PdfDocument.Open(cut, "wrong"));
        Assert.Equal(TableLost + StrictAdvice, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(cut, new PdfOpenOptions { Password = "user", Strict = true })).Message);
    }

    [Fact]
    public static void AProtectedFileThatLostItsEncryptionDictionaryIsRefusedAndTheMessageSaysWhy()
    {
        // What this library writes has the dictionary in the trailer, so it goes with the table.
        byte[] file = ProtectedWithoutTable(false);
        Assert.StartsWith(TrailerLostOfAProtectedFile, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, "owner")).Message);
        Assert.Equal(NoCatalog + MayBeProtected, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(WithoutCatalog(file), "owner")).Message);
    }

    /// <summary>The same file without its catalog, as if that were packed with the other objects, as the previews of this library wrote it.</summary>
    private static byte[] WithoutCatalog(byte[] file)
    {
        Assert.Single(Text(file).Split("/Type /Catalog").Skip(1));
        return Encoding.Latin1.GetBytes(Text(file).Replace("/Type /Catalog", "/Type /Catalox"));
    }

    [Fact]
    public static void AFileThatIsCutOffInItsObjectStreamMayBeProtectedToo()
    {
        byte[] cut = ProtectedWithoutTable(false);
        cut = cut[..Text(cut).LastIndexOf("endstream", StringComparison.Ordinal)];
        Assert.StartsWith(TrailerLostOfAProtectedFile, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(cut, "owner")).Message);
        Assert.Equal(NoCatalog + MayBeProtected, Assert.Throws<PdfFormatException>(() => PdfDocument.Open(WithoutCatalog(cut), "owner")).Message);
    }

    [Theory]
    [InlineData("table lost")]
    [InlineData("trailer left")]
    [InlineData("cross-reference stream left")]
    public static void AFileProtectedWithAnOlderMethodIsReadWhenItsIdentifierIsLeftAndRefusedOtherwise(string how)
    {
        // The key of these methods is made with the file identifier, which only the trailer has.
        var protection = new RawPdf.Rc4Protection("", "owner", encryptMetadata: true);
        string packed = PackedDocument(200, pack: false);
        int data = packed.IndexOf("\nstream\n", StringComparison.Ordinal) + 8, end = packed.LastIndexOf("\nendstream", StringComparison.Ordinal);
        string stream = packed[..data] + Encoding.Latin1.GetString(protection.Encrypt(9, Encoding.Latin1.GetBytes(packed[data..end]))) + packed[end..];
        string encryption = protection.TrailerEntries[(protection.TrailerEntries.IndexOf("/Encrypt ", StringComparison.Ordinal) + 9)..];
        string id = protection.TrailerEntries[..protection.TrailerEntries.IndexOf("/Encrypt ", StringComparison.Ordinal)];
        byte[] file = WithoutTable((9, stream), (20, encryption));
        if (how == "table lost")
        {
            Assert.Equal("The file is encrypted, and its end, which holds what is needed to decrypt it, is missing. The file cannot be opened.",
                Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file)).Message);
            return;
        }
        // What is left names no catalog that is there.
        string entries = $"/Size 21 {id} /Encrypt 20 0 R";
        Equal("200", Widths(PdfDocument.Open(how == "trailer left" ? file.Then($"trailer\n<<{entries}>>\n")
            : file.Then($"21 0 obj\n{RawPdf.Stream("/Type /XRef /W [1 4 2] " + entries, new byte[3])}\nendobj\n"))));
    }

    [Fact]
    public static void AProtectedFileWithoutObjectStreamsThatLostItsEndIsNotTakenForAPlainOne()
    {
        // This library writes the encryption dictionary into the trailer. Where the objects stand by themselves
        // the catalog is found without it, and nothing says any more that the file is protected. Its strings and
        // its streams show it: see DamagedFileTests.ProtectedWithoutEnd.cs.
        byte[] Whole()
        {
            var made = new PdfDocument { CompressObjects = false };
            made.AddPage();
            made.Security.Encrypt("user", "owner");
            return made.ToArray();
        }
        Throws<PdfPasswordException>(() => PdfDocument.Open(Whole()));

        // The file is encrypted anew each time: see IsRefusedWith for what chance can do in one run of many thousand.
        foreach (string password in new[] { "", "user", "owner" })
            IsRefusedWith(TrailerLostOfAProtectedFile + "the dates and document information of the one object that has them are noise, not text, and the one stream whose first bytes can be judged does not begin as its data must" + CannotBeOpened, () =>
            {
                byte[] whole = Whole();
                return whole[..(Text(whole).LastIndexOf("\nxref", StringComparison.Ordinal) + 1)];
            }, password);
    }

    [Theory]
    [InlineData("by itself")]
    [InlineData("in an object stream")]
    [InlineData("trailer lost")]
    [InlineData("named by the trailer of the file")]
    [InlineData("named through another object")]
    [InlineData("its number is used by the file")]
    [InlineData("in an object stream, whose number is used by the file")]
    [InlineData("beside another attached file")]
    [InlineData("in an object stream, before another attached file")]
    [InlineData("in a file attached to an attached file")]
    public static void ACatalogInTheDataOfAStreamIsUsedOnlyWithTheProtectionThatIsThereWithIt(string how)
    {
        // A whole protected file in the data of a stream, in a file that has no catalog of its own.
        bool packed = how.StartsWith("in an object stream", StringComparison.Ordinal);
        var made = new PdfDocument { CompressObjects = packed };
        made.AddPage().Graphics.DrawString("Secret", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 20, 20);
        string content = ContentOf(PdfDocument.Open(made.ToArray()).Pages[0]);
        made.Security.Encrypt("user", "owner");
        string inner = how == "trailer lost" ? Text(ProtectedWithoutTable(true, "user")) : Text(made.ToArray());
        int catalog = int.Parse(System.Text.RegularExpressions.Regex.Match(inner + "/Root 1 0 R", @"/Root (\d+) 0 R").Groups[1].Value);
        string Attached(string data) => RawPdf.Stream("/Type /EmbeddedFile", Encoding.Latin1.GetBytes(data));
        if (how == "in a file attached to an attached file") inner = Text(WithoutTable((70, Attached(inner)))) + "trailer\n<</Size 71>>\n";
        var objects = new List<(int, string)> { (900, Attached(inner)) };
        if (how == "its number is used by the file") objects.Add((catalog, "<</Of /TheFile>>"));
        if (how == "named through another object") objects.Add((901, $"{catalog} 0 R"));
        if (how == "in an object stream, whose number is used by the file")
            objects.AddRange(System.Text.RegularExpressions.Regex.Matches(inner, @"(?m)^(\d+) 0 obj").Select(m => (int.Parse(m.Groups[1].Value), "null")));
        // A plain file without a catalog, whose trailer names the number of that of the other.
        if (how == "beside another attached file") objects.Add((902, Attached(Text(WithoutTable((50, "null"))) + $"trailer\n<</Size 51 /Root {catalog} 0 R>>\n")));
        // Its catalog cannot be read without the password, and only its trailer tells which of the two has one.
        if (how == "in an object stream, before another attached file") objects.Add((902, Attached(Text(WithoutTable((50, "null"))))));
        byte[] file = WithoutTable(objects.ToArray());
        if (how == "named by the trailer of the file") file = file.Then($"trailer\n<</Size 903 /Root {catalog} 0 R>>\n");
        if (how == "named through another object") file = file.Then("trailer\n<</Size 903 /Root 901 0 R>>\n");

        Throws<PdfPasswordException>(() => PdfDocument.Open(file));
        Throws<PdfPasswordException>(() => PdfDocument.Open(file, "wrong"));
        var doc = PdfDocument.Open(file, "user");
        Equal(content, ContentOf(doc.Pages[0]));
        True(doc.Security.WasEncrypted, "it is known to be protected");
        PdfDocument.Open(file, "owner").ToArray();
        Assert.Contains(doc.Warnings, w => w.Kind == PdfWarningKind.TrailerRepaired && w.Message.StartsWith("The file has no document catalog of its own that could be read. The data of the stream at byte ", StringComparison.Ordinal));
        Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable);
    }

    [Fact]
    public static void APlainPdfThatIsAttachedToAProtectedOneIsReadAsItIs()
    {
        // The file lost its catalog, and what says how it is encrypted is left. The attached file is not encrypted.
        byte[] file = ProtectedWithoutTable(dictionaryAsObject: true, "user");
        file = Encoding.Latin1.GetBytes(Text(WithoutCatalog(file)).Replace("/ObjStm", "/ObjStx"))
            .Then($"950 0 obj\n{RawPdf.Stream("", WithoutTable((1, Catalog), (2, Pages), (3, PageOf(700, " /Note (plain)"))))}\nendobj\n");
        Throws<PdfPasswordException>(() => PdfDocument.Open(file));
        var doc = PdfDocument.Open(file, "user");
        Equal("700", Widths(doc));
        Equal("plain", Assert.IsType<PdfString>(doc.Pages[0].Dictionary.Get("Note")).ToText());
    }

    /// <summary>A protected file with one page that says "Secret", as the data of a stream.</summary>
    private static string AttachedAndProtected(bool packed, out string content, out string pages, Func<string, string>? change = null)
    {
        var made = new PdfDocument { CompressObjects = packed };
        made.AddPage().Graphics.DrawString("Secret", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 20, 20);
        content = ContentOf(PdfDocument.Open(made.ToArray()).Pages[0]);
        made.Security.Encrypt("user", "owner");
        byte[] file = made.ToArray();
        var root = Assert.IsType<PdfDictionary>(new PdfReader(file, "user").Trailer.Get("Root"));
        pages = $"{Assert.IsType<PdfRef>(root["Pages"]).Number} 0 R";
        return RawPdf.Stream("/Type /EmbeddedFile", change is null ? file : Encoding.Latin1.GetBytes(change(Text(file))));
    }

    [Theory]
    [InlineData(false, "missing")]
    [InlineData(false, "missing, and the attached file comes first")]
    [InlineData(false, "broken")]
    [InlineData(false, "without a page")]
    [InlineData(true, "missing")]
    [InlineData(true, "broken")]
    public static void AFileThatHasNoPageOfItsOwnIsReadAsTheProtectedFileAttachedToIt(bool packed, string pageTree)
    {
        string attached = AttachedAndProtected(packed, out string content, out string pages);
        int number = int.Parse(pages.Split(' ')[0]);
        var objects = new List<(int, string)> { (900, $"<</Type /Catalog /Pages {pages}>>"), (901, attached) };
        if (pageTree.EndsWith("first")) objects.Reverse();
        if (pageTree == "broken") objects.Insert(0, (number, "<</Type /Pages /Kids [3 0 R"));
        if (pageTree == "without a page") objects.Insert(0, (number, "<</Type /Pages /Kids [999 0 R 998 0 R]>>"));
        byte[] file = WithoutTable(objects.ToArray());

        Throws<PdfPasswordException>(() => PdfDocument.Open(file));
        Throws<PdfPasswordException>(() => PdfDocument.Open(file, "wrong"));
        var doc = PdfDocument.Open(file, "user");
        Equal(content, ContentOf(Assert.Single(doc.Pages)));
        Assert.Contains(doc.Warnings, w => w.Kind == PdfWarningKind.TrailerRepaired && w.Message.StartsWith("The file has no page of its own that could be read. The data of the stream at byte ", StringComparison.Ordinal));
        Assert.DoesNotContain(doc.Warnings, w => w.Message.Contains("belongs to another PDF"));
    }

    [Theory]
    [InlineData("a page of its own", "")]
    [InlineData("its own trailer", "trailer\n<</Root 900 0 R /Size 1000>>\n")]
    public static void WhatOnlyAProtectedFileHasStaysMissing(string has, string trailer)
    {
        string attached = AttachedAndProtected(false, out _, out _);
        // An object of each kind that the attached file has: they would be noise.
        var held = System.Text.RegularExpressions.Regex.Matches(attached, @"(?m)^(\d+) 0 obj").Select(m => int.Parse(m.Groups[1].Value)).ToList();
        string page = $"<</Type /Page /MediaBox [0 0 200 300] /All [{string.Join(" ", held.Select(n => n + " 0 R"))}]>>";
        bool pageLeft = has == "a page of its own";
        byte[] file = WithoutTable((900, "<</Type /Catalog /Pages 902 0 R>>"), (902, "<</Type /Pages /Kids [903 0 R 904 0 R] /Count 2>>"),
            (pageLeft ? 903 : 905, page), (904, $"{held[0]} 0 R"), (901, attached)).Then(trailer);
        var doc = PdfDocument.Open(file);
        Equal(pageLeft ? "200" : "", Widths(doc));
        if (pageLeft)
            foreach (var item in Assert.IsType<PdfArray>(doc.Pages[0].Dictionary.Get("All")).Items) Assert.IsType<PdfNull>(item.Resolve());
        Equal(pageLeft ? held.Count : 1, doc.Warnings.Count(w => w.Kind == PdfWarningKind.ObjectUnreadable && w.Message.Contains(" but it belongs to another PDF, which is attached to this one or has it attached, and which is protected in its own way")));
        if (!pageLeft) doc.AddPage();
        False(Text(doc.ToArray()).Contains("/Standard"), "nothing of the protected file is saved with it");
    }

    [Fact]
    public static void AnAttachedFileIsKnownBehindManyBrokenObjects()
    {
        // The stream with the attached file was replaced, and so were the broken objects before it.
        string broken = string.Concat(Enumerable.Range(20, 60).Select(n => $"{n} 0 obj [ (stream) x "));
        string attached = RawPdf.Stream("/Type /EmbeddedFile", WithoutTable((3, PageOf(700))));
        Equal("200", WidthsOf(WithoutTable((1, Catalog), (2, Pages), (3, PageOf(200))).Then(broken + $"90 0 obj\n{attached}\nendobj\n90 0 obj null endobj\n"
            + string.Concat(Enumerable.Range(20, 60).Select(n => $"{n} 0 obj null endobj\n")))));
    }

    /// <summary>A document with a page of its own, 200 wide, whose /Lost names objects that the file may only have in what is attached to it.</summary>
    private static byte[] WithAPageAnd(string lost, params (int, string)[] attached) => WithoutTable([
        (800, "<</Type /Catalog /Pages 802 0 R>>"), (802, "<</Type /Pages /Kids [803 0 R] /Count 1>>"),
        (803, $"<</Type /Page /MediaBox [0 0 200 300] /Lost [{lost}]>>"), .. attached]);

    private static IReadOnlyList<PdfObject> Lost(PdfDocument doc) => Assert.IsType<PdfArray>(doc.Pages[0].Dictionary.Get("Lost")).Items.Select(o => o.Resolve()).ToList();

    [Theory]
    [InlineData("as numbers in its names")]
    [InlineData("behind a comment that looks like an object")]
    [InlineData("behind a string with the word trailer")]
    public static void AnAttachedFileIsKnownAsProtectedHoweverItIsWritten(string how)
    {
        string attached = AttachedAndProtected(false, out string content, out string pages, file =>
        {
            int trailer = file.LastIndexOf("trailer", StringComparison.Ordinal), start = file.IndexOf("<<", trailer, StringComparison.Ordinal) + 2;
            True(file.IndexOf("/Encrypt", start, StringComparison.Ordinal) > 0, "its trailer says that it is protected");
            return how.StartsWith("behind a comment") ? file.Insert(start, "% 78 0 obj\n")
                : how.StartsWith("behind a string") ? file.Insert(start, "/Note (trailer) ")
                : file.Replace("/Encrypt", "/Encr#79pt").Replace("/Standard", "/St#61ndard");
        });

        // The file has a page, and is read as it is.
        foreach (string? password in new[] { null, "wrong", "user" })
        {
            byte[] own = WithAPageAnd(pages, (901, attached));
            var plain = password is null ? PdfDocument.Open(own) : PdfDocument.Open(own, password);
            Equal("200", Widths(plain));
            Assert.IsType<PdfNull>(Assert.Single(Lost(plain)));
            Assert.Contains(plain.Warnings, w => w.Message.Contains(" but it belongs to another PDF"));
        }

        // It has none, and the attached file is read.
        byte[] none = WithoutTable((900, $"<</Type /Catalog /Pages {pages}>>"), (901, attached));
        Throws<PdfPasswordException>(() => PdfDocument.Open(none));
        Throws<PdfPasswordException>(() => PdfDocument.Open(none, "wrong"));
        Equal(content, ContentOf(Assert.Single(PdfDocument.Open(none, "user").Pages)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public static void AnEncryptionDictionaryAloneTellsThatAnAttachedFileIsProtected(bool replaced, bool numbers)
    {
        // The attached file lost its trailer. Its stream with the content of the page stands by itself.
        byte[] inner = ProtectedWithoutTable(dictionaryAsObject: true, "user");
        int stream = System.Text.RegularExpressions.Regex.Matches(Text(inner), @"(?m)^(\d+) 0 obj\s*<<[^>]*>>\s*stream").Select(m => m.Value.Contains("/ObjStm") ? 0 : int.Parse(m.Groups[1].Value)).First(n => n > 0);
        if (numbers) inner = Encoding.Latin1.GetBytes(Text(inner).Replace("/Standard", "/St#61ndard"));
        // The file can have the number of the dictionary, which is 900, itself.
        var doc = PdfDocument.Open(WithAPageAnd($"{stream} 0 R", (901, RawPdf.Stream("/Type /EmbeddedFile", inner)), (replaced ? 900 : 902, "null")));
        Assert.IsType<PdfNull>(Assert.Single(Lost(doc)));
        Assert.Contains(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable && w.ObjectNumber == stream);
    }

    [Fact]
    public static void EveryAttachedFileThatIsProtectedIsKnown()
    {
        string Protected(int number) => RawPdf.Stream("/Type /EmbeddedFile", WithoutTable((number, "(noise)")).Then("trailer\n<</Size 1 /Encrypt 5 0 R>>\n"));
        var doc = PdfDocument.Open(WithAPageAnd("50 0 R 60 0 R 70 0 R", (901, Protected(50)), (902, Protected(60)), (903, Protected(70))));
        Assert.All(Lost(doc), o => Assert.IsType<PdfNull>(o));
        Equal(3, doc.Warnings.Count(w => w.Message.Contains(" but it belongs to another PDF")));
    }

    [Fact]
    public static void AnAttachedFileWhoseTrailerSaysNullForItsProtectionIsAPlainOne()
    {
        var doc = PdfDocument.Open(WithAPageAnd("50 0 R", (901, RawPdf.Stream("/Type /EmbeddedFile", WithoutTable((50, "(plain)")).Then("trailer\n<</Size 1 /Encrypt null>>\n")))));
        Equal("plain", Assert.IsType<PdfString>(Assert.Single(Lost(doc))).ToText());
        Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable);
    }

    [Fact]
    public static void NothingIsTakenFromAProtectedFileAroundTheOneThatIsRead()
    {
        // The file is cut off in its cross-reference stream, which is all that says that it is protected.
        byte[] file = WithoutTable((50, "(noise)"), (901, RawPdf.Stream("/Type /EmbeddedFile", WithAPageAnd("50 0 R"))))
            .Then("60 0 obj\n<</Type /XRef /W [1 4 2] /Size 61 /Encrypt 5 0 R /Length 100>>\nstream\nxyz");
        var doc = PdfDocument.Open(file);
        Equal("200", Widths(doc));
        Assert.IsType<PdfNull>(Assert.Single(Lost(doc)));
        Assert.Contains(doc.Warnings, w => w.ObjectNumber == 50 && w.Message.Contains(" but it belongs to another PDF"));
    }

    [Fact]
    public static void ACatalogOfAProtectedAttachedFileThatIsNamedThroughAnotherObjectIsUsedBeforeThatOfAPlainOne()
    {
        // The plain one comes last, with a trailer, so nothing else leads to the protected one.
        string attached = AttachedAndProtected(false, out string content, out _), root = System.Text.RegularExpressions.Regex.Match(attached, @"/Root (\d+ 0 R)").Groups[1].Value;
        byte[] file = WithoutTable((901, attached), (902, RawPdf.Stream("/Type /EmbeddedFile", WithoutTable((71, "<</Type /Catalog /Pages 72 0 R>>"), (72, "<</Type /Pages /Kids [73 0 R] /Count 1>>"), (73, "<</Type /Page /MediaBox [0 0 700 300]>>")).Then("trailer\n<</Size 74 /Root 71 0 R>>\n"))),
            (903, root)).Then("trailer\n<</Size 904 /Root 903 0 R>>\n");
        Throws<PdfPasswordException>(() => PdfDocument.Open(file));
        Equal(content, ContentOf(Assert.Single(PdfDocument.Open(file, "user").Pages)));
    }

    [Theory]
    [InlineData("/Root 1 0 R")]
    [InlineData("/Info 1 0 R")]
    public static void TheLastTrailerIsUsedAndOnlyWithoutOneTheLastCrossReferenceStream(string entry)
    {
        string Table(int number, int size) => $"{number} 0 obj\n{RawPdf.Stream($"/Type /XRef /W [1 4 2] /Size {size} {entry}", new byte[3])}\nendobj\n";
        string Trailer(int size) => $"trailer\n<</Size {size} {entry}>>\n";
        long SizeOf(string more) => new PdfReader(WithoutTable((1, Catalog), (2, Pages), (3, PageOf(200))).Then(more), "").Trailer.GetInt("Size");
        Equal(31L, SizeOf(Table(20, 30) + Table(21, 31)));
        Equal(33L, SizeOf(Trailer(32) + Trailer(33) + Table(20, 30) + Table(21, 31)));
    }

    [Fact]
    public static void TheTrailerOfAnAttachedFileGoesBeforeItsCrossReferenceStream()
    {
        // No object says that it is a catalog, and what the attached file names as one leads to the objects of the file.
        string inner = Text(WithoutTable((40, RawPdf.Stream("/Type /XRef /W [1 4 2] /Size 41 /Root 11 0 R", new byte[3]))));
        byte[] File(string attached) => WithoutTable((1, "<</Pages 2 0 R>>"), (2, Pages), (3, PageOf(200)),
            (11, "<</Pages 12 0 R>>"), (12, "<</Type /Pages /Kids [13 0 R] /Count 1>>"), (13, "<</Type /Page /MediaBox [0 0 700 300]>>"),
            (901, RawPdf.Stream("/Type /EmbeddedFile", Encoding.Latin1.GetBytes(attached))));
        Equal("700", WidthsOf(File(inner)));
        Equal("200", WidthsOf(File(inner + "trailer\n<</Size 41 /Root 1 0 R>>\n")));
    }

    [Fact]
    public static void AnObjectStreamWithoutAnEndIsToldOfWhenAnAttachedFileIsReadToo()
    {
        // The file has no catalog, so the objects are looked at again for the attached file.
        byte[] file = WithoutTable((901, RawPdf.Stream("/Type /EmbeddedFile", WithoutTable((1, Catalog), (2, Pages), (3, PageOf(700))))))
            .Then("902 0 obj\n<</Type /ObjStm /N 1 /First 4 /Length 100>>\nstream\n50 0 (cut");
        var doc = PdfDocument.Open(file);
        Equal("700", Widths(doc));
        Assert.Contains(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable && w.Message.StartsWith("Object stream 902, which holds other objects in packed form, could not be read"));
    }

    [Fact]
    public static void AFileIsNotRefusedForWhatIsLookedAtInAttachedFiles()
    {
        // Each of these runs to the end of the attached file, and none is in use but the last. The number 50 is
        // used where nothing says any more whether the file it is from is protected, and that is told.
        string junk = string.Concat(Enumerable.Repeat("7 0 obj (/Standard \n", 8000));
        // The object 60 is looked at after them, because the attached file has the number too.
        byte[] file = WithAPageAnd("50 0 R", (60, "null"), (901, RawPdf.Stream("", Encoding.Latin1.GetBytes("50 0 obj (what?) endobj\n60 0 obj null endobj\n" + junk))));
        Assert.Null(Bounded(file, 400, doc => Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable && w.Message.EndsWith("What was taken from it can be noise."))));
        // The same when all of it was looked at.
        file = WithAPageAnd("50 0 R", (901, RawPdf.Stream("", Encoding.Latin1.GetBytes("50 0 obj (what?) endobj\n" + junk[..200]))));
        Assert.Null(Bounded(file, 100, doc => Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable)));
    }

    [Fact]
    public static void AProtectedAttachedFileThatComesAfterAPlainOneIsAskedForItsPassword()
    {
        byte[] file = WithoutTable((901, RawPdf.Stream("/Type /EmbeddedFile", WithoutTable((1, Catalog), (2, Pages), (3, PageOf(700))))), (902, AttachedAndProtected(false, out string content, out _)));
        Throws<PdfPasswordException>(() => PdfDocument.Open(file));
        Equal(content, ContentOf(PdfDocument.Open(file, "user").Pages[0]));
    }

    [Fact]
    public static void AnObjectOfAPlainAttachedFileIsFoundWhereAProtectedOneHasItsNumberToo()
    {
        string attached = AttachedAndProtected(false, out _, out string pages);
        string number = pages.Split(' ')[0];
        byte[] file = WithoutTable((900, "<</Type /Catalog /Pages 902 0 R>>"), (902, "<</Type /Pages /Kids [903 0 R] /Count 1>>"), (903, $"<</Type /Page /MediaBox [0 0 200 300] /Lost {pages}>>"),
            (904, RawPdf.Stream("/Type /EmbeddedFile", WithoutTable((int.Parse(number), "(plain)"), (800, "<</Type /ObjStm /N 1 /First 4 /Length 3>>\nstream\nxyz\nendstream")))), (901, attached));
        var doc = PdfDocument.Open(file);
        Equal("plain", Assert.IsType<PdfString>(doc.Pages[0].Dictionary.Get("Lost")).ToText());
        Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable);
    }

    [Fact]
    public static void PagesOfTheFileAreKeptWhenOnlyAPlainAttachedFileHasACatalog()
    {
        string attached = RawPdf.Stream("/Type /EmbeddedFile", WithoutTable((1, Catalog), (2, Pages), (3, PageOf(700))));
        string own = "<</Type /Pages /Kids [3 0 R 5 0 R] /Count 2>>";
        // The page tree was saved after the file was attached.
        Equal("700 200", WidthsOf(WithoutTable((901, attached), (5, PageOf(200)), (2, own))));
        // It was saved before: then the attached file is whole, and is read.
        Equal("700", WidthsOf(WithoutTable((5, PageOf(200)), (2, own), (901, attached))));
    }

    [Fact]
    public static void AnAttachedFileWhoseCatalogOnlyATrailerLeadsToIsReadWhole()
    {
        string attached = RawPdf.Stream("/Type /EmbeddedFile", WithoutTable((1, Catalog), (2, Pages), (3, PageOf(700))));
        byte[] file = WithoutTable((3, PageOf(200)), (901, "1 0 R"), (900, attached)).Then("trailer\n<</Root 901 0 R /Size 902>>\n");
        Equal("700", WidthsOf(file));

        // Its trailer tells which of two attached files has a catalog, where the file has the number of the object
        // stream that holds it.
        attached = RawPdf.Stream("/Type /EmbeddedFile", WithoutTable((9, PackedDocument(600))).Then("trailer\n<</Root 1 0 R /Size 10>>\n"));
        Equal("600", WidthsOf(WithoutTable((900, attached), (901, RawPdf.Stream("/Type /EmbeddedFile", WithoutTable((50, "null")))), (9, "null"))));
    }

    // ---- files made to cost much -------------------------------------------------------------------------

    /// <summary>Opens a file that would take minutes or gigabytes if nothing stopped it. The bounds are for a slow machine under load.</summary>
    private static string? Bounded(byte[] file, int megabytes, Action<PdfDocument>? then = null, PdfOpenOptions? options = null)
    {
        string? refusal = null;
        var clock = Stopwatch.StartNew();
        long allocated = Allocated(() =>
        {
            try
            {
                var doc = PdfDocument.Open(file, options ?? new PdfOpenOptions());
                Equal("200", Widths(doc));
                then?.Invoke(doc);
            }
            catch (PdfFormatException e) { refusal = e.Message; }
        });
        True(allocated < megabytes * 1024L * 1024, $"it allocated {allocated >> 20} MB, and should stay below {megabytes}");
        True(clock.Elapsed < TimeSpan.FromSeconds(90), $"it took {clock.Elapsed.TotalSeconds:0} seconds");
        return refusal;
    }

    private static string ObjectStreamOf(int count, int first, byte[] data) => RawPdf.Stream($"/Type /ObjStm /N {count} /First {first} /Filter /FlateDecode", Packed(data));

    [Fact]
    public static void ManyEntriesThatNameOneLargeObjectAreNotEachRead()
    {
        // 100,000 entries for one array of half a megabyte: 50 GB to read.
        string header = string.Concat(Enumerable.Range(20, 100_000).Select(i => i + " 0 "));
        byte[] data = Encoding.ASCII.GetBytes(header + "[/Catalog " + new string('7', 500_000) + "]");
        string? refusal = Bounded(WithoutTable((8, ObjectStreamOf(100_000, header.Length, data)), (9, PackedDocument(200))), 2_000);
        Assert.StartsWith(TooMuchWork + "8 went past what NuxPdf allows.", refusal);
    }

    [Fact]
    public static void ManyBrokenObjectsAreNotEachToldAbout()
    {
        // Two million objects that cannot be read, in the stream that holds the catalog.
        const int broken = 2_000_000;
        string objects = Catalog + " " + Pages + " " + PageOf(200) + " ";
        string header = $"1 0 2 {Catalog.Length + 1} 3 {Catalog.Length + Pages.Length + 2} " + string.Concat(Enumerable.Range(20, broken).Select(i => $"{i} 3 "));
        string? refusal = Bounded(WithoutTable((8, ObjectStreamOf(broken + 3, header.Length, Encoding.ASCII.GetBytes(header + objects)))), 2_000);
        Assert.StartsWith(TooMuchWork + "8 went past what NuxPdf allows.", refusal);
    }

    [Fact]
    public static void ObjectStreamsThatAllReachToTheEndOfTheFileAreNotEachCopied()
    {
        // 30,000 streams of 70 bytes. The data of each is all that follows, as its /Length rightly says: 30 GB.
        const int count = 30_000, size = 70;
        var text = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            string start = $"{i + 20:D6} 0 obj<</Type/ObjStm/N 0/First 0/Length ";
            int data = start.Length + 9 + ">>stream\n".Length;
            text.Append(start).Append(((count - i) * size - data).ToString("D9")).Append(">>stream\n").Append(' ', size - data);
        }
        string? refusal = Bounded(WithoutTable((9, PackedDocument(200))).Then(text + "endstream\n"), 1_000);
        Assert.StartsWith(TooMuchWork, refusal);
    }

    [Theory]
    [InlineData("[/FlateDecode /NoSuchDecode]")]
    [InlineData("[/FlateDecode /FlateDecode]")]
    [InlineData("/FlateDecode /DecodeParms <</Predictor 99>>")]
    public static void WhatObjectStreamsUnpackToCountsAlsoWhenNothingComesOfIt(string filter)
    {
        // Each unpacks to a megabyte before it turns out that the rest cannot be read, or that nothing is left.
        byte[] zeros = PackedZeros(1_000_000);
        var streams = Enumerable.Range(20, 30).Select(i => (i, RawPdf.Stream($"/Type /ObjStm /N 0 /First 0 /Filter {filter}", zeros)));
        byte[] file = WithoutTable(streams.Append((9, PackedDocument(200))).ToArray());
        Equal(null, Bounded(file, 200), "with room for them, the file is read:");
        string? refusal = Bounded(file, 40, options: Limit(10_000_000));
        Assert.StartsWith("The object streams of the file, which hold its objects in packed form, unpack to more than 10,000,000 bytes taken together: object stream 30 went past that.", refusal);
    }

    [Fact]
    public static void AnObjectStreamAfterMoreUnpackedDataThanTheLimitIsRefused()
    {
        // Data that is not packed is as long as it is in the file, and is not held to the limit.
        byte[] file = WithoutTable((8, ObjectStream(false, (5, "(" + new string('a', 5_000) + ")"))), (9, PackedDocument(200)));
        Equal("200", Widths(PdfDocument.Open(file)));
        Assert.StartsWith("The object streams of the file, which hold its objects in packed form, unpack to more than 2,000 bytes taken together: object stream 9 went past that.",
            Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Limit(2_000))).Message);
    }

    [Theory]
    [InlineData(50_000_000)]
    [InlineData(int.MaxValue)]
    public static void NoRoomIsMadeForObjectsAStreamCannotHold(int count)
    {
        // The count is as high as the size of the data allows, and the data is white space.
        var data = new byte[50_000_000];
        data.AsSpan().Fill((byte)' ');
        Equal(null, Bounded(WithoutTable((8, ObjectStreamOf(count, 10, data)), (9, PackedDocument(200))), 400, doc =>
            Equal(8, Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable).ObjectNumber)));
    }

    [Fact]
    public static void ObjectStreamsThatContinueEachOtherWithoutEndAreEachReadOnce()
    {
        var ring = Enumerable.Range(0, 500).Select(i => (100 + i, ObjectStream(false, (5_000 + i, "null")).Replace("<</Type", $"<</Extends {100 + (i + 1) % 500} 0 R /Type")));
        Equal(null, Bounded(WithoutTable(ring.Append((9, PackedDocument(200))).ToArray()), 50));
    }

    [Fact]
    public static void ManySmallObjectStreamsAreRead()
    {
        var text = new StringBuilder(Text(WithoutTable((9, PackedDocument(200)))));
        for (int i = 0; i < 100_000; i++) text.Append(i + 20).Append(" 0 obj<</Type/ObjStm/N 1/First 4/Length 8>>stream\n5 0 null\nendstream\n");
        Equal(null, Bounded(Encoding.Latin1.GetBytes(text.ToString()), 1_500));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void TheEndsOfStreamsThatHaveNoneAreNotEachLookedForThroughTheWholeFile(bool numbered)
    {
        // 100,000 streams without an end, with a number each or all with one, and 40 MB after them: 4 TB to look through.
        var text = new StringBuilder(Text(WithoutTable((9, PackedDocument(200)))));
        for (int i = 0; i < 100_000; i++) text.Append(numbered ? i + 20 : 7).Append(" 0 obj<</Type/ObjStm/Length 3>>stream\n");
        byte[] file = new byte[text.Length + 40_000_000];
        file.AsSpan().Fill((byte)' ');
        Encoding.Latin1.GetBytes(text.ToString()).CopyTo(file, 0);
        Equal(null, Bounded(file, 1_000));
    }

    [Fact]
    public static void TheEndsOfStreamsAreLookedForOnceAlsoWhenTheStreamsAreReadFromTheLastToTheFirst()
    {
        // The numbers are met in rising order first, and then given again in falling order. 2 TB to look through.
        const int count = 50_000;
        var text = new StringBuilder(Text(WithoutTable((9, PackedDocument(200)))));
        for (int i = 0; i < count; i++) text.Append(i + 20).Append(" 0 obj null endobj\n");
        for (int i = count - 1; i >= 0; i--) text.Append(i + 20).Append(" 0 obj<</Type/ObjStm/Length 3>>stream\n");
        byte[] file = new byte[text.Length + 40_000_000];
        file.AsSpan().Fill((byte)' ');
        Encoding.Latin1.GetBytes(text.ToString()).CopyTo(file, 0);
        Equal(null, Bounded(file, 1_000));
    }

    [Theory]
    [InlineData(100_000, 199)]
    [InlineData(100_000, 0)]
    public static void ABrokenObjectCountsForAsMuchAsItIsNestedDeep(int count, int depth)
    {
        // One object that cannot be read, listed again and again. Leaving 199 arrays takes far longer than leaving none.
        string objects = Catalog + " " + Pages + " " + PageOf(200) + " " + new string('[', depth) + "x ";
        int broken = objects.Length - depth - 2;
        string header = $"1 0 2 {Catalog.Length + 1} 3 {Catalog.Length + Pages.Length + 2} " + string.Concat(Enumerable.Repeat($"7 {broken} ", count));
        string? refusal = Bounded(WithoutTable((8, ObjectStreamOf(count + 3, header.Length, Encoding.ASCII.GetBytes(header + objects)))), 1_000);
        if (depth > 0) Assert.StartsWith(TooMuchWork + "8 went past what NuxPdf allows.", refusal);
        else Equal(null, refusal);
    }

    [Fact]
    public static void ObjectsThatAreMuchAlikeAreAllReadHoweverTightlyTheyArePacked()
    {
        // 4,000 form fields with the same script of 8 KB, which programs do write: 32 MB that pack to less than a
        // hundredth of that. Each is read once, so none of it counts as read again.
        const int count = 4_000;
        string script = string.Concat(Enumerable.Repeat("total += Number[this.getField['a'].value]; ", 200))[..8_000];
        string field = $"<</FT /Tx /AA <</K <</S /JavaScript /JS ({script})>>>>>> ";
        var header = new StringBuilder();
        for (int i = 0; i < count; i++) header.Append(i + 20).Append(' ').Append(i * field.Length).Append(' ');
        byte[] data = Encoding.ASCII.GetBytes(header + string.Concat(Enumerable.Repeat(field, count)));
        string stream = ObjectStreamOf(count, header.Length, data);
        True(stream.Length * 100L < data.Length, "it is packed to less than a hundredth");
        string fields = string.Concat(Enumerable.Range(20, count).Select(i => i + " 0 R "));
        Equal(null, Bounded(WithoutTable((8, stream), (9, ObjectStream(true, (1, Catalog), (2, Pages), (3, PageOf(200, $" /Fields [{fields}]"))))), 3_000, doc =>
        {
            Assert.All(Assert.IsType<PdfArray>(doc.Pages[0].Dictionary.Get("Fields")), one => Assert.IsType<PdfDictionary>(one.Resolve()));
            Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectUnreadable);
        }));
    }

    [Theory]
    [InlineData("/a ")]
    [InlineData("()")]
    public static void AShortNameOrStringTakesLittleBesidesWhatIsKept(string one)
    {
        // A kilobyte can unpack to 200 MB of them, and what was made on the way for each took most of the time.
        byte[] data = Encoding.ASCII.GetBytes("[" + string.Concat(Enumerable.Repeat(one, 1_000_000)) + "]");
        long allocated = Allocated(() => Equal(1_000_000, Assert.IsType<PdfArray>(new PdfParser(data, null).ParseObject()).Count));
        True(allocated < 75_000_000, $"it allocated {allocated / 1_000_000} bytes for each");
    }

    [Fact]
    public static void ManyCatalogsThatAreNoneAnyMoreAreNotEachLookedForAmongAllOfThem()
    {
        // Each number is given to a catalog and then to something else. Comparing each object with each catalog that
        // was found before it, which allocates nothing that could be counted, took over 100 seconds.
        const int count = 300_000;
        var text = new StringBuilder(Text(WithoutTable((1, Catalog), (2, Pages), (3, PageOf(200)))));
        for (int i = 0; i < count; i++) text.Append(i + 20).Append(" 0 obj").Append(Catalog).Append("endobj\n");
        for (int i = 0; i < count; i++) text.Append(i + 20).Append(" 0 obj null endobj\n");
        text.Append("1 0 obj null endobj\n");
        var clock = Stopwatch.StartNew();
        Equal(null, Bounded(Encoding.Latin1.GetBytes(text.ToString()), 1_500));
        True(clock.Elapsed < TimeSpan.FromSeconds(30), $"it took {clock.Elapsed.TotalSeconds:0} seconds");
    }

    [Theory]
    [InlineData("{0} 0 obj (\n", 20_000, false)]
    [InlineData("trailer<</A(\n", 20_000, false)]
    [InlineData("{0} 0 obj (\n", 30, true)]
    public static void StringsWithoutAnEndAreNotEachReadToTheEndOfTheFile(string start, int count, bool read)
    {
        var text = new StringBuilder(Text(WithoutTable((9, PackedDocument(200)))));
        for (int i = 0; i < count; i++) text.AppendFormat(start, i + 20);
        string? refusal = Bounded(Encoding.Latin1.GetBytes(text.Append(' ', 1_000_000).ToString()), 2_500);
        if (read) Equal(null, refusal);
        else Assert.StartsWith("The objects of the file, which has lost its cross-reference table, run into each other, for one because strings in them have no end:", refusal);
    }

    [Fact]
    public static void AnEndThatWasFoundForOneStreamIsNotTakenForAnother()
    {
        // Three streams without a /Length, read in an order that is not the order of the file. Each ends at its own end.
        static string Open(string data) => $"<<>>\nstream\n{data}\nendstream";
        byte[] file = WithoutTable((4, Open("BT (One) Tj ET")), (5, Open("BT (Two) Tj ET")), (6, Open("BT (Three) Tj ET")),
            (9, ObjectStream(true, (1, Catalog), (2, Pages), (3, PageOf(200, " /Contents 6 0 R /A 4 0 R /B 5 0 R")))));
        var page = PdfDocument.Open(file).Pages[0].Dictionary;
        foreach (var (key, text) in new[] { ("Contents", "Three"), ("A", "One"), ("B", "Two") })
            Equal($"BT ({text}) Tj ET", Encoding.ASCII.GetString(((PdfStream)page.Get(key)!).Decode()));
    }

    private const string TooMuchReading = "The objects of the file, which has lost its cross-reference table, run into each other";

    [Fact]
    public static void AttachedFilesAreNotFollowedWithoutEnd()
    {
        // 400 files, each in the data of a stream of the one before, and no catalog in any: reading the megabyte
        // of objects again for each is more than may be read.
        string inner = "5 0 obj\nnull\nendobj\n";
        for (int i = 0; i < 400; i++) inner = $"{i + 10} 0 obj\n{RawPdf.Stream("/Type /EmbeddedFile", Encoding.Latin1.GetBytes(inner))}\nendobj\n";
        byte[] file = WithoutTable((6, "[" + new string(' ', 1 << 20) + "]")).Then(inner);
        Assert.StartsWith("The file has no document catalog", Bounded(file, 200));
    }

    [Theory]
    [InlineData("given back to the attached file", "x", "]")]
    [InlineData("replaced, and perhaps catalogs", "/Catalog x", "null")]
    public static void BrokenObjectsAreCountedWhereMoreThanThoseInUseAreLookedAt(string what, string deep, string shallow)
    {
        // Every one of them takes a tenth of a millisecond, and every number is there twice.
        const int count = 16_000;
        string brackets = new string('[', 199);
        string broken = string.Concat(Enumerable.Range(20, count).Select(n => $"{n} 0 obj {brackets}{deep} "));
        string again = string.Concat(Enumerable.Range(20, count).Select(n => $"{n} 0 obj {shallow} "));
        bool attached = what.StartsWith("given back");
        string document = Text(WithoutTable((1, Catalog), (2, Pages), (3, PageOf(200))));
        byte[] file = attached ? WithoutTable((900, RawPdf.Stream("", Encoding.Latin1.GetBytes(document + broken)))).Then(again) : WithoutTable((900, "null")).Then(broken + again);
        Assert.StartsWith(TooMuchReading, Bounded(file, 2000));
    }

    [Fact]
    public static void WhatCannotBeReadIsLookedAtOnce()
    {
        // Broken objects, replaced ones that could be streams or catalogs, and trailers: the file is read through for
        // itself and again for the file attached to it.
        string Broken(string what) => string.Concat(Enumerable.Range(20, 500).Select(n => $"{n} 0 obj [ {what} "));
        byte[] file = WithoutTable((900, RawPdf.Stream("", WithoutTable((1, Catalog), (2, Pages), (3, PageOf(200))))))
            .Then(Broken("/Catalog ( ) stream") + Broken("x") + string.Concat(Enumerable.Repeat("trailer [ x ", 500)));
        int thrown = 0, thread = Environment.CurrentManagedThreadId;
        void Count(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e) { if (Environment.CurrentManagedThreadId == thread && e.Exception is PdfFormatException) thrown++; }
        AppDomain.CurrentDomain.FirstChanceException += Count;
        try { Equal("200", Widths(PdfDocument.Open(file))); }
        finally { AppDomain.CurrentDomain.FirstChanceException -= Count; }
        Assert.InRange(thrown, 1500, 1510);
    }

    [Fact]
    public static void WhatMayBeReadIsOneSumForTheFileAndTheFileAttachedToIt()
    {
        // 220 objects that all end with the file, for the rest of it is a comment in each: 220 MB to read, once for
        // the file and once more for the one that is attached to it.
        byte[] file = WithoutTable((900, RawPdf.Stream("", WithoutTable((1, Catalog), (2, Pages), (3, PageOf(200))))))
            .Then(string.Concat(Enumerable.Range(1000, 220).Select(n => $"{n} 0 obj % ")) + new string(' ', 1_000_000) + "\nnull");
        Assert.StartsWith(TooMuchReading, Bounded(file, 200));
        // Once is not too much.
        byte[] own = WithoutTable((1, Catalog), (2, Pages), (3, PageOf(200))).Concat(file.Skip(9)).ToArray();
        Assert.Null(Bounded(own, 200));
    }
}

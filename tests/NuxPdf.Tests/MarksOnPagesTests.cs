using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-209. A page of a file can hold marked content already, whose tags did not come or are gone. What is drawn on it for a tag gets
/// a number (/MCID) that nothing on the page has, or a screen reader takes the old content for that of the new tag.
/// </summary>
public static class MarksOnPagesTests
{
    private static readonly PdfFont Plain = new(PdfFontFace.Helvetica, 12);

    private static PdfDocument Letter(int pages = 1)
    {
        var doc = new Document { Title = "Letter", Language = "en" };
        for (int i = 0; i < pages; i++)
        {
            var section = doc.AddSection();
            section.AddParagraph("Dear reader");
            section.AddParagraph("See ").AddLink("our terms", "https://www.example.org/terms");
        }
        return PdfDocument.Open(doc.Render().ToArray());
    }

    /// <summary>A page with some content, and with what the resources and the file have beside it. Objects 5 and more are given.</summary>
    private static byte[] Page(string content, string resources = "", params string[] more) => Pages([content], resources, more);

    private static byte[] Pages(string[] streams, string resources = "", params string[] more) => RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents [{string.Join(" ", streams.Select((_, i) => $"{5 + more.Length + i} 0 R"))}] /Resources <<{resources}>>>>", "null", .. more,
        .. streams.Select(one => RawPdf.Stream("", Encoding.Latin1.GetBytes(one)))]);

    private static void Stamp(PdfPage page, string text = "STAMP", PdfContentLayer layer = PdfContentLayer.Over)
    {
        using var g = page.CreateGraphics(layer);
        g.BeginMarkedContent(page.Document.Structure.Root.AddChild("P"));
        g.DrawString(text, Plain, PdfColor.Black, 50, 50);
        g.EndMarkedContent();
    }

    /// <summary>The numbers of the places in the list of the page in the tag tree that lead to a tag, after how many places it has.</summary>
    private static string Places(PdfDocument doc, int page = 0)
    {
        doc = RoundTrip(doc);
        var nums = doc.Catalog.GetDict("StructTreeRoot")!.GetDict("ParentTree")!.GetArray("Nums")!;
        int key = doc.Pages[page].Dictionary.GetInt("StructParents", -1);
        var list = (PdfArray)Enumerable.Range(0, nums.Count / 2).Where(i => (int)nums.Number(2 * i) == key).Select(i => nums[2 * i + 1].Resolve()).Single();
        return $"{list.Count}: {string.Join(" ", Enumerable.Range(0, list.Count).Where(i => list[i].Resolve() is PdfDictionary))}";
    }

    private static string Stamped(byte[] file)
    {
        var doc = PdfDocument.Open(file);
        Stamp(doc.Pages[0]);
        return Places(doc);
    }

    [Theory, InlineData(PdfContentLayer.Over), InlineData(PdfContentLayer.Under)]
    public static void AStampOnAnImportedPageHasANumberOfItsOwn(PdfContentLayer layer)
    {
        var merged = PdfDocument.Merge(Letter(2), Letter());
        foreach (var page in merged.Pages) { Stamp(page, layer: layer); Stamp(page, "Second", layer); }
        for (int i = 0; i < 3; i++)
        {
            var numbers = System.Text.RegularExpressions.Regex.Matches(ContentOf(merged.Pages[i]), @"/MCID (\d+)").Select(match => match.Groups[1].Value).ToList();
            Equal(5, numbers.Count, "marks");
            Equal(5, numbers.Distinct().Count(), "different numbers");
            // Those of the letter lead to the tags that came with it.
            Equal("5: 0 1 2 3 4", Places(merged, i));
        }
    }

    /// <summary>A file without tags can get some when it is opened. The marks of a letter whose tags were taken out are still there.</summary>
    [Fact]
    public static void SoItHasOnAPageThatWasSavedAndOpened()
    {
        var letter = Letter();
        letter.Catalog.Remove("StructTreeRoot");
        var opened = RoundTrip(PdfDocument.Merge(letter));
        Stamp(opened.Pages[0]);
        Equal("4: 3", Places(opened));
        // The document goes on where it was after a save.
        Stamp(opened.Pages[0]);
        Equal("5: 3 4", Places(opened));
    }

    /// <summary>A file with tags of its own takes no others: what is drawn there is decoration, without a number.</summary>
    [Fact]
    public static void AFileWithTagsTakesNoOthers()
    {
        var opened = Letter();
        Throws<PdfNotSupportedException>(() => _ = opened.Structure);
        opened.Pages[0].Graphics.DrawString("STAMP", Plain, PdfColor.Black, 50, 50);
        Equal("3: 0 1 2", Places(opened));
    }

    /// <summary>Wherever a number stands. The lowest that are free are given, so that a gap or a very large number costs nothing.</summary>
    [Theory]
    [InlineData("BT ET", "1: 0"), InlineData("/P <</MCID 0>> BDC EMC", "2: 1"), InlineData("/P<</Lang(en)/MCID 0>>BDC EMC /P<</MCID\n1>>BDC EMC", "3: 2"),
     InlineData("/P <</MCID 1>> BDC EMC /P <</MCID 7>> BDC EMC", "1: 0"), InlineData("/P <</MCID % why\r +0.0>> BDC EMC", "2: 1"), InlineData("/P <</#4dCID 0>> BDC EMC", "2: 1"),
     InlineData("/P <</MCID 0>> BDC EMC /P <</MCID 0000000000000000000000001>> BDC EMC", "3: 2"), InlineData("/P <</MCID %/a %/b\n%/c\n%\n0>> BDC EMC %/d", "2: 1"),
     InlineData("/P <</MCID 2147483647>> BDC EMC /P <</MCID 2147483646>> BDC EMC /P <</MCID -1>> BDC EMC /P <</MCID x>> BDC EMC /P <</MCID", "1: 0")]
    [InlineData("/P /Pr BDC EMC", "2: 1"), InlineData("/P /Other BDC EMC", "1: 0"), InlineData("/P /Huge BDC EMC", "1: 0"), InlineData("/P /None BDC EMC", "1: 0")]
    [InlineData("/Fm Do", "2: 1"), InlineData("/Own Do", "2: 1"), InlineData("/Outer Do", "2: 1"), InlineData("/Ring Do", "1: 0"), InlineData("/Named Do", "2: 1"), InlineData("/Im Do", "1: 0")]
    public static void NumbersAreFoundWhereverTheyStand(string content, string places)
    {
        const string form = "/Type /XObject /Subtype /Form /BBox [0 0 9 9] ";
        string mark = "/P <</MCID 0>> BDC EMC";
        static string S(string entries, string data) => RawPdf.Stream(entries, Encoding.Latin1.GetBytes(data));
        Equal(places, Stamped(Page(content, "/XObject <</Fm 5 0 R /Own 6 0 R /Outer 7 0 R /Ring 8 0 R /Named 9 0 R /Im 10 0 R>> /Properties <</Pr 11 0 R /Other <</MCID 3>> /Huge <</MCID 99999999999>> /None <<>>>>",
            S(form, mark), S(form + "/StructParents 4", mark), S(form + "/Resources <</XObject <</In 5 0 R>>>>", "/In Do"), S(form + "/Resources <</XObject <</In 8 0 R>>>>", "/In Do"),
            S(form, "/P /Pr BDC EMC"), S("/Type /XObject /Subtype /Image /Width 22 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceGray", mark), "<</MCID 0>>")));
    }

    /// <summary>A number that no whole number holds is none. The file is not kept for qpdf, which warns of such a number.</summary>
    [Fact]
    public static void ANumberBeyondAllOthersIsNone()
    {
        var doc = PdfDocument.Open(Page("/P <</MCID 99999999999999999999999>> BDC EMC"));
        Stamp(doc.Pages[0]);
        var saved = PdfDocument.Open(doc.ToArray());
        True(ContentOf(saved.Pages[0]).Contains("/P <</MCID 0>> BDC"), "the stamp has the first number");
    }

    /// <summary>The content of a page may be divided between any two words.</summary>
    [Theory, InlineData("/P <</MCID", "0000000000000000000000000>> BDC EMC"), InlineData("/P <</MCID", "0>> BDC EMC"), InlineData("/P <</MCID ", "\n", "0>> BDC EMC"), InlineData("/P <<", "/MCID 0>> BDC EMC"), InlineData("/P /Pr", "BDC EMC"), InlineData("/Fm % name", "Do")]
    public static void ANumberIsFoundAcrossTheStreamsOfAPage(params string[] streams) =>
        Equal("2: 1", Stamped(Pages(streams, "/XObject <</Fm 5 0 R>> /Properties <</Pr <</MCID 0>>>>", RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", "/P <</MCID 0>> BDC EMC"u8.ToArray()))));

    /// <summary>Content that cannot be read is told of; it stays, and the stamp comes. In strict mode it is refused, and nothing has changed.</summary>
    [Fact]
    public static void ContentThatCannotBeReadIsToldOf()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 4 0 R /Resources <</XObject <</Fm 5 0 R>>>>>>", RawPdf.Stream("", "/P <</MCID 0>> BDC /Fm Do EMC"u8.ToArray()),
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9] /Filter /Unknown", "x"u8.ToArray()));
        var doc = PdfDocument.Open(file);
        Stamp(doc.Pages[0]);
        Equal("StreamNotDecoded", string.Join(" ", doc.Warnings.Select(warning => warning.Kind)));
        True(doc.Warnings[0].Message.Contains("marked content"), doc.Warnings[0].Message);
        Equal("2: 1", Places(PdfDocument.Open(doc.ToArray())), "what could be read counts:");

        var strict = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        var g = strict.Pages[0].Graphics;
        for (int i = 0; i < 2; i++) Throws<PdfFormatException>(() => g.BeginMarkedContent(strict.Structure.Root.AddChild("P")));
        // Without a tag nothing is read.
        g.DrawString("STAMP", Plain, PdfColor.Black, 50, 50);
        True(strict.ToArray().Length > 0, "it is saved");
    }

    /// <summary>
    /// Pages can share content with any number of marks, and each page has a place for each in the tag tree. That has an end; the content
    /// is read once for all of them.
    /// </summary>
    [Fact]
    public static void PagesThatShareAMillionNumbersAreRefusedInTime()
    {
        var content = new StringBuilder();
        for (int i = 0; i < 300_000; i++) content.Append("/P <</MCID ").Append(i).Append(">> BDC EMC\n");
        const int pages = 200;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Kids [{string.Join(" ", Enumerable.Range(4, pages).Select(i => i + " 0 R"))}] /Count {pages}>>",
            RawPdf.Stream("", Encoding.Latin1.GetBytes(content.ToString())), .. Enumerable.Repeat("<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 3 0 R>>", pages)]);
        var doc = PdfDocument.Open(file);
        int done = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Throws<PdfFormatException>(() => { foreach (var page in doc.Pages) { page.Graphics.BeginMarkedContent(doc.Structure.Root.AddChild("P")); done++; } });
        InTime(clock.Elapsed.TotalSeconds < 5, $"it took {clock.Elapsed}");
        Equal(4, done, "pages that were given a number:");
    }

    /// <summary>The same for forms: each page can draw many that hold many numbers, and what they hold together is put together for it. The first page is served.</summary>
    [Fact]
    public static void AMillionNumbersInFormsThatPagesShareAreRefused()
    {
        const int forms = 24;
        var doc = PdfDocument.Open(TwoPages(string.Concat(Enumerable.Range(0, forms).Select(i => $"/F{i} Do ")), $"/XObject <<{string.Concat(Enumerable.Range(0, forms).Select(i => $"/F{i} {7 + i} 0 R "))}>>",
            [.. Enumerable.Repeat(RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", Marks(50_000)), forms)]));
        Stamp(doc.Pages[0]);
        Throws<PdfFormatException>(() => Stamp(doc.Pages[1]));
    }

    private static byte[] Marks(int count, int from = 0) => Encoding.Latin1.GetBytes(string.Concat(Enumerable.Range(from, count).Select(i => $"/P <</MCID {i}>> BDC EMC\n")));

    /// <summary>Two pages with the content of object 5, of which the second has object 6 as well. Objects 7 and more are given.</summary>
    private static byte[] TwoPages(string content, string resources = "", params string[] more) => RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents [5 0 R 6 0 R] /Resources <<{resources}>>>>", $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 5 0 R /Resources <<{resources}>>>>",
        RawPdf.Stream("", Encoding.Latin1.GetBytes(content)), RawPdf.Stream("", "/P <</MCID 1>> BDC EMC"u8.ToArray()), .. more]);

    /// <summary>So are they where no number has to be left out, and each page puts them together with a few of its own.</summary>
    [Fact]
    public static void ManyNumbersThatPagesShareBesideTheirOwnAreRefused()
    {
        const int pages = 200;
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Kids [{string.Join(" ", Enumerable.Range(4, pages).Select(i => i + " 0 R"))}] /Count {pages}>>", RawPdf.Stream("", Marks(100_000, from: 5)),
            .. Enumerable.Range(0, pages).Select(i => $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents [3 0 R {4 + pages + i} 0 R]>>"), .. Enumerable.Repeat(RawPdf.Stream("", Marks(1, from: 2)), pages)]));
        int done = 0;
        Throws<PdfFormatException>(() => { foreach (var page in doc.Pages) { page.Graphics.BeginMarkedContent(doc.Structure.Root.AddChild("P")); done++; } });
        Equal(12, done, "pages that were given a number:");
    }

    /// <summary>A stream that is packed twice can hold many more numbers than it has bytes in the file, and those count though they are read once.</summary>
    [Fact]
    public static void NumbersPackedIntoNextToNothingAreRefused()
    {
        static byte[] Packed(byte[] data)
        {
            using var to = new MemoryStream();
            using (var z = new System.IO.Compression.ZLibStream(to, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
            return to.ToArray();
        }
        byte[] twice = Packed(Packed(Marks(1_500_000)));
        True(twice.Length < 400_000, $"{twice.Length:N0} bytes");
        Throws<PdfFormatException>(() => Stamped(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 4 0 R>>",
            RawPdf.Stream("/Filter [/FlateDecode /FlateDecode]", twice))));
    }

    /// <summary>What a stream holds is kept for the next page that has it, and what the first page has beside it is not of that page.</summary>
    [Fact]
    public static void APageHasNothingOfWhatAnotherHasBesideTheSameContent()
    {
        var doc = PdfDocument.Open(TwoPages("/P <</MCID 0>> BDC EMC"));
        foreach (var page in doc.Pages) Stamp(page);
        Equal("3: 2, 2: 1", $"{Places(doc)}, {Places(doc, 1)}");
    }

    /// <summary>Content that is one page's alone is read once, so any number of pages can have much of it.</summary>
    [Fact]
    public static void ManyPagesWithManyMarksOfTheirOwnAreNotRefused()
    {
        const int pages = 1_000;
        string content = RawPdf.Stream("", Marks(2_100));
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Kids [{string.Join(" ", Enumerable.Range(3, pages).Select(i => i + " 0 R"))}] /Count {pages}>>",
            .. Enumerable.Range(0, pages).Select(i => $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents {3 + pages + i} 0 R>>"), .. Enumerable.Repeat(content, pages)]));
        var element = doc.Structure.Root.AddChild("P");
        foreach (var page in doc.Pages) page.Graphics.BeginMarkedContent(element);
        True(doc.Pages.All(page => page.NextMcid == 2_101), "each page has the number after its own");
    }

    /// <summary>What pages share is unpacked once to look for numbers in it.</summary>
    [Fact]
    public static void SharedContentIsReadOnce()
    {
        const int pages = 100;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Kids [{string.Join(" ", Enumerable.Range(4, pages).Select(i => i + " 0 R"))}] /Count {pages}>>",
            RawPdf.Stream("", Encoding.Latin1.GetBytes(string.Concat(Enumerable.Repeat("0 0 9 9 re f\n", 300_000)))), .. Enumerable.Repeat("<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 3 0 R>>", pages)]);
        var doc = PdfDocument.Open(file);
        var element = doc.Structure.Root.AddChild("P");
        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var page in doc.Pages) page.Graphics.BeginMarkedContent(element);
        long took = GC.GetAllocatedBytesForCurrentThread() - before;
        True(took < 40_000_000, $"{took:N0} bytes for 100 pages that share 4 MB of content");
    }

    /// <summary>Pages that hold no marks, and pages made here, are what they were: the numbers start at 0.</summary>
    [Fact]
    public static void NumbersStartAtZeroWhereThereAreNone()
    {
        var made = new PdfDocument();
        made.AddPage();
        Stamp(made.Pages[0]);
        Equal("1: 0", Places(made));
        Equal("1: 0", Stamped(Page("0 0 9 9 re f")));
        Equal("1: 0", Stamped(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]>>")));
    }
}

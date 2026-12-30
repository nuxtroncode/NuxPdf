using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-253: the tags for screen readers come along when pages are imported.</summary>
public static class ImportTagsTests
{
    // Two pages with a paragraph each; objects 1 to 6, and the tree is object 7. More objects follow it.
    private static byte[] Tagged(string root, string catalog, params string[] more) => RawPdf.Build("/Root 1 0 R",
    [
        $"<</Type /Catalog /Pages 2 0 R /StructTreeRoot 7 0 R /MarkInfo <</Marked true>> {catalog}>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 500 500] /Contents 5 0 R /StructParents 0>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 500 500] /Contents 6 0 R /StructParents 1>>",
        RawPdf.Stream("", "/P <</MCID 0>> BDC EMC"u8.ToArray()), RawPdf.Stream("", "/P <</MCID 0>> BDC EMC"u8.ToArray()),
        $"<</Type /StructTreeRoot {root}>>", .. more,
    ]);

    // A document with a heading on each page, as "8 0 R" and "9 0 R" in one element.
    private static byte[] Headings(string type, string root = "", string first = "", string second = "", string catalog = "") => Tagged($"/K 8 0 R {root}", catalog,
        "<</S /Document /P 7 0 R /K [9 0 R 10 0 R]>>", $"<</S /{type} /P 8 0 R /Pg 3 0 R /K 0 {first}>>", $"<</S /{type} /P 8 0 R /Pg 4 0 R /K [0] {second}>>");

    private static string Tree(PdfDocument saved)
    {
        var text = new StringBuilder();
        void Show(PdfObject? kids)
        {
            foreach (var kid in kids?.Resolve() is PdfArray list ? list.Items : kids is null ? [] : [kid(kids)])
                if (kid.Resolve() is PdfNumber n) text.Append(n.AsInt).Append(' ');
                else if (kid.Resolve() is PdfDictionary d && d.GetName("S") is { } type) { text.Append(type).Append('('); Show(d["K"]); text.Append(") "); }
                else if (kid.Resolve() is PdfDictionary other) text.Append(other.GetName("Type")).Append(other.ContainsKey("MCID") ? ":" + other.GetInt("MCID") + " " : " ");
        }
        static PdfObject kid(PdfObject one) => one;
        Show(saved.Catalog.GetDict("StructTreeRoot")?["K"]);
        return text.ToString().Replace(" )", ")").TrimEnd();
    }

    private static byte[] Marked(params string[] catalogAndMore) => RawPdf.Build("/Root 1 0 R",
    [
        $"<</Type /Catalog /Pages 2 0 R {catalogAndMore[0]}>>", "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 500 500] /Annots [6 0 R]>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 500 500]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 500 500]>>",
        "<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /Dest (two)>>", .. catalogAndMore[1..],
    ]);

    private static byte[] Uncompressed(PdfDocument doc) { doc.CompressObjects = false; return doc.ToArray(); }

    [Fact]
    public static void TypesClassesAndIdentifiersOfTwoPartsAreKeptApart()
    {
        byte[] a = Headings("Big", "/RoleMap <</Big /H1>> /ClassMap <</c <</O /Layout /SpaceAfter 1>>>>", "/C /c /ID (x)");
        byte[] b = Headings("Big", "/RoleMap <</Big /Lead /Lead /P>> /ClassMap <</c <</O /Layout /SpaceAfter 2>>>>", "/C /c /ID (x)", "/A <</O /Table /Headers [(x)]>>");
        var doc = RoundTrip(PdfDocument.Merge(PdfDocument.Open(a), PdfDocument.Open(b), PdfDocument.Open(a)));
        Equal("Document(Document(Big(0) Big(0)) Document(Big_2(0) Big_2(0)) Document(Big(0) Big(0)))", Tree(doc));
        var root = doc.Catalog.GetDict("StructTreeRoot")!;
        var roles = root.GetDict("RoleMap")!;
        Equal("H1 Lead P", $"{roles.GetName("Big")} {roles.GetName("Big_2")} {roles.GetName("Lead")}");
        Equal("c,c_2", string.Join(",", root.GetDict("ClassMap")!.Entries.Keys));
        var ids = root.GetDict("IDTree")!.GetArray("Names")!;
        Equal("x,x_2,x_3", string.Join(",", ids.Where((_, i) => i % 2 == 0).Select(id => ((PdfString)id).ToText())));
        var second = (PdfDictionary)((PdfDictionary)((PdfDictionary)root.GetArray("K")![0]).GetArray("K")![1]).GetArray("K")![1];
        Equal("x_2", ((PdfString)second.GetDict("A")!.GetArray("Headers")![0]).ToText());
        // Each page finds its tag again.
        var numbers = root.GetDict("ParentTree")!.GetArray("Nums")!;
        for (int i = 0; i < 6; i++)
        {
            int key = doc.Pages[i].Dictionary.GetInt("StructParents", -1);
            int at = numbers.Items.FindIndex(n => n is PdfNumber number && number.AsInt == key);
            True(((PdfArray)numbers[at + 1])[0] is PdfDictionary tag && ReferenceEquals(tag.GetDict("Pg"), doc.Pages[i].Dictionary), $"page {i + 1}");
        }
    }

    [Fact]
    public static void OnlyTheTagsOfThePagesThatComeAreInTheFile()
    {
        var part = new PdfDocument();
        part.ImportPages(PdfDocument.Open(Headings("H1", "", "/ActualText (SECRET)", "/ActualText (Public)", "/Lang (fr)")), 1, 1);
        byte[] file = Uncompressed(part);
        Equal("Document(Document(H1(0)))", Tree(PdfDocument.Open(file)));
        string text = Encoding.Latin1.GetString(file);
        True(text.Contains("Public") && !text.Contains("SECRET") && text.Contains("/Lang (fr)"), "the words of the page that came, and the language");

        // One tag that goes over both pages.
        byte[] over = Tagged("/K 8 0 R", "", "<</S /P /P 7 0 R /Pg 3 0 R /K [0 <</Type /MCR /Pg 4 0 R /MCID 0>>]>>");
        var paged = new PdfDocument();
        for (int i = 0; i < 2; i++) paged.ImportPages(PdfDocument.Open(over), i, 1);
        Equal("Document(P(0) P(0))", Tree(RoundTrip(paged)));
        paged = new PdfDocument();
        var source = PdfDocument.Open(over);
        for (int i = 0; i < 2; i++) paged.ImportPages(source, i, 1);
        Equal("Document(P(0 MCR:0))", Tree(RoundTrip(paged)));
        paged.RemovePage(0);
        Equal("Document(P(0))", Tree(RoundTrip(paged)));
    }

    [Fact]
    public static void ATaggedFileTakesTheTagsOfAnotherBesideItsOwn()
    {
        byte[] numbers = Headings("H1", "/ParentTree <</Nums [0 [9 0 R] 1 [10 0 R]]>> /ParentTreeNextKey 2");
        var doc = PdfDocument.Open(numbers);
        doc.ImportPages(PdfDocument.Open(Headings("P")));
        for (int save = 0; save < 3; save++)
        {
            var saved = RoundTrip(doc);
            Equal("Document(H1(0) H1(0) Document(P(0) P(0)))", Tree(saved));
            Equal("0 1 2 3", string.Join(" ", saved.Pages.Select(page => page.Dictionary.GetInt("StructParents", -1))));
            Equal(2, saved.Catalog.GetDict("StructTreeRoot")!.GetDict("ParentTree")!.GetArray("Kids")!.Count);
        }
    }

    [Fact]
    public static void AFileSaysThatItIsTaggedOnlyWhereAllPartsAre()
    {
        bool Marks(params byte[][] parts) => ((PdfBool)RoundTrip(PdfDocument.Merge([.. parts.Select(part => PdfDocument.Open(part))])).Catalog.GetDict("MarkInfo")!.Get("Marked")!).Value;
        True(Marks(Headings("P"), Headings("P")), "both");
        True(!Marks(Headings("P"), Marked("")) && !Marks(Marked(""), Headings("P")), "one of two");
    }

    [Theory]
    [InlineData("circle")]
    [InlineData("deep")]
    [InlineData("shared")]
    [InlineData("numbers")]
    [InlineData("roles")]
    [InlineData("text")]
    [InlineData("nothing")]
    public static void ADamagedOrHostileTreeCostsLittleAndStopsNoImport(string how)
    {
        const int many = 50_000;
        byte[] file = how switch
        {
            "circle" => Tagged("/K 8 0 R", "", "<</S /Div /Pg 3 0 R /K [9 0 R 8 0 R 7 0 R 0]>>", "<</S /Div /K [8 0 R 9 0 R]>>"),
            "deep" => Tagged("/K 8 0 R", "", [.. Enumerable.Range(0, many).Select(i => $"<</S /Div /K {i + 9} 0 R>>"), "<</S /P /Pg 3 0 R /K 0>>"]),
            // Every tag has the same list of kids.
            "shared" => Tagged("/K 8 0 R", "", ["[" + string.Concat(Enumerable.Range(9, many).Select(i => i + " 0 R ")) + "]", .. Enumerable.Range(0, many).Select(_ => "<</S /Div /Pg 3 0 R /K 8 0 R>>")]),
            "numbers" => Tagged("/K 8 0 R", "", "<</S /P /Pg 3 0 R /K [0 2147483646 -1 99999999 <</Type /MCR /MCID 2147483000>>]>>"),
            "roles" => Headings("T0", "/RoleMap <<" + string.Concat(Enumerable.Range(0, many).Select(i => $"/T{i} /T{(i + 1) % many} ")) + ">>"),
            "text" => Tagged("/K 8 0 R", "", ["[" + string.Concat(Enumerable.Range(10, 5000).Select(i => i + " 0 R ")) + "]", "(" + new string('x', 500_000) + ")", .. Enumerable.Range(0, 5000).Select(i => $"<</S /P /Pg 3 0 R /K {i} /ActualText 9 0 R /Alt 9 0 R>>")]),
            _ => Tagged("/K [null 12 (x) 3 0 R 1 0 R <</S 5>>] /RoleMap 5 0 R /ClassMap [1]", ""),
        };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long before = GC.GetAllocatedBytesForCurrentThread();
        PdfDocument doc = null!;
        // A stack as small as that of a thread of a server.
        Exception? thrown = null;
        var thread = new Thread(() => { try { doc = PdfDocument.Merge(PdfDocument.Open(file), PdfDocument.Open(Headings("P"))); doc.ToArray(); } catch (Exception e) { thrown = e; } }, 256 * 1024);
        thread.Start();
        thread.Join();
        True(thrown is null, thrown?.ToString() ?? "");
        byte[] saved = doc.ToArray();
        Equal(4, PdfDocument.Open(saved).Pages.Count);
        True(saved.Length < 3 * file.Length + 100_000, $"{saved.Length} bytes from {file.Length}");
        InTime(clock.ElapsedMilliseconds < 5000, $"{how}: {clock.ElapsedMilliseconds} ms");
        if (how == "deep") Assert.Contains(doc.Warnings, warning => warning.Message.Contains("499 levels deep"));
        if (how == "circle") Equal("Document(Div(Div() 0) Document(P(0) P(0)))", Tree(PdfDocument.Open(saved)));
    }

    /// <summary>One value of a file that all of its tags name is not copied for each of them.</summary>
    [Theory]
    [InlineData("/A [9 0 R]")]
    [InlineData("/A 9 0 R")]
    [InlineData("/A <</O /Table /Widths 9 0 R /Headers 9 0 R>>")]
    [InlineData("/A [<</O /Layout /Kind 18 0 R /Text 17 0 R>>]")]
    [InlineData("/ActualText 9 0 R /E 9 0 R /T 9 0 R /Phoneme 9 0 R /R 9 0 R /PhoneticAlphabet 9 0 R /Alt 9 0 R /ID 9 0 R /Lang 9 0 R")]
    [InlineData("/ActualText 17 0 R /E 17 0 R /T 17 0 R /Alt 17 0 R /ID 17 0 R")]
    [InlineData("/PhoneticAlphabet 18 0 R /C 18 0 R")]
    [InlineData("/C 19 0 R")]
    [InlineData("/NS <</NS (n) /RoleMapNS 20 0 R>>")]
    [InlineData("/NS <</NS 17 0 R>>")]
    [InlineData("type")]
    public static void AValueThatAllTagsNameIsNotCopiedForEach(string says)
    {
        const int many = 10_000;
        byte[] file = Tagged("/K 8 0 R /ClassMap <<" + string.Concat(Enumerable.Range(0, 100).Select(i => $"/c{i} 9 0 R ")) + ">>", "",
            ["[" + string.Concat(Enumerable.Range(21, many).Select(i => i + " 0 R ")) + "]", .. ImportBookmarksTests.Nested(9), "(" + new string('x', 1900) + ")", "/" + new string('n', 60_000),
                "[" + string.Concat(Enumerable.Range(0, 100).Select(i => $"/c{i} ")) + "]", "<<" + string.Concat(Enumerable.Range(0, 5000).Select(i => $"/T{i} /P ")) + ">>",
                .. Enumerable.Range(0, many).Select(i => $"<</S {(says == "type" ? "18 0 R" : "/P")} /Pg 3 0 R /K {i} {(says == "type" ? "" : says)}>>")]);
        long cost = ImportBookmarksTests.CostOf(file);
        True(cost < 200, $"{cost} bytes for each of the file");
    }

    /// <summary>The list that a page has in the tree is as long as its highest number. Many pages with a high one each make no gigabytes.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void HighNumbersOnManyPagesHaveABoundTogether(bool drawings)
    {
        const int many = 20_000;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R /StructTreeRoot 3 0 R /MarkInfo <</Marked true>>>>",
            "<</Type /Pages /Count " + many + " /Kids [" + string.Concat(Enumerable.Range(0, many).Select(i => $"{3 * i + 4} 0 R ")) + "]>>",
            "<</Type /StructTreeRoot /K [" + string.Concat(Enumerable.Range(0, many).Select(i => $"{3 * i + 5} 0 R ")) + "]>>",
            .. Enumerable.Range(0, many).SelectMany(i => new[]
            {
                $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] {(drawings ? $"/Resources <</XObject <</F {3 * i + 6} 0 R>>>>" : "")}>>",
                $"<</S /P /Pg {3 * i + 4} 0 R /K {(drawings ? $"<</Type /MCR /MCID 999 /Stm {3 * i + 6} 0 R>>" : "999")}>>",
                drawings ? RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", []) : "null",
            })]);
        var doc = PdfDocument.Merge(PdfDocument.Open(file));
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] saved = doc.ToArray();
        long cost = GC.GetAllocatedBytesForCurrentThread() - before;
        True(cost < 250_000_000, $"{cost:N0} bytes");
        True(saved.Length < 40_000_000, $"{saved.Length:N0} bytes");
        // Those beyond the bound have lost their tags, and that is said.
        if (!drawings) Assert.Contains("numbers that are far higher than the page has marks", Assert.Single(doc.Warnings, warning => warning.Kind == PdfWarningKind.TagsIncomplete).Message);
    }

    /// <summary>Some programs number the marks through the whole document, so the list of each page is longer than that of the one before.</summary>
    [Fact]
    public static void NumbersThatGoThroughTheWholeDocumentAreKept()
    {
        // Together the lists have ten million empty places, more than the bound: they come as the file has them itself.
        const int pages = 1000, each = 20;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R /StructTreeRoot 3 0 R /MarkInfo <</Marked true>>>>",
            "<</Type /Pages /Count " + pages + " /Kids [" + string.Concat(Enumerable.Range(0, pages).Select(i => $"{2 * i + 4} 0 R ")) + "]>>",
            "<</Type /StructTreeRoot /K [" + string.Concat(Enumerable.Range(0, pages).Select(i => $"{2 * i + 5} 0 R "))
                + "] /ParentTree <</Nums [" + string.Concat(Enumerable.Range(0, pages).Select(i => $"{i} [{string.Concat(Enumerable.Repeat("null ", i * each))}{string.Concat(Enumerable.Repeat($"{2 * i + 5} 0 R ", each))}]\n")) + "]>>>>",
            .. Enumerable.Range(0, pages).SelectMany(i => new[] { $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /StructParents {i}>>", $"<</S /P /Pg {2 * i + 4} 0 R /K [{string.Join(' ', Enumerable.Range(i * each, each))}]>>" })]);
        var merged = PdfDocument.Merge(PdfDocument.Open(file));
        Equal("", string.Join(" ", merged.Warnings));
        Equal("Document(" + string.Join(' ', Enumerable.Range(0, pages).Select(i => $"P({string.Join(' ', Enumerable.Range(i * each, each))})")) + ")", Tree(RoundTrip(merged)));
    }

    /// <summary>A long list that all pages of a hostile file name is the list of one of them.</summary>
    [Fact]
    public static void AListOfNumbersCountsForOnePageOnly()
    {
        const int many = 10_000;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R /StructTreeRoot 3 0 R /MarkInfo <</Marked true>>>>",
            "<</Type /Pages /Count " + many + " /Kids [" + string.Concat(Enumerable.Range(0, many).Select(i => $"{2 * i + 5} 0 R ")) + "]>>",
            "<</Type /StructTreeRoot /ParentTree <</Nums [" + string.Concat(Enumerable.Range(0, many).Select(i => $"{i} 4 0 R ")) + "]>> /K [" + string.Concat(Enumerable.Range(0, many).Select(i => $"{2 * i + 6} 0 R ")) + "]>>",
            "[" + string.Concat(Enumerable.Repeat("null ", 5000)) + "]",
            .. Enumerable.Range(0, many).SelectMany(i => new[] { $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /StructParents {i % (many / 2)}>>", $"<</S /P /Pg {2 * i + 5} 0 R /K 4999>>" })]);
        long cost = ImportBookmarksTests.CostOf(file);
        True(cost < 200, $"{cost} bytes for each of the file");
    }

    /// <summary>An identifier is there once, also where pages are added to a file that has no list of its identifiers.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void AnIdentifierIsThereOnce(bool intoTheFile)
    {
        byte[] file = Tagged("/K 8 0 R", "", "<</S /P /P 7 0 R /ID (one) /Pg 3 0 R /K [0 <</Type /MCR /Pg 4 0 R /MCID 0>>]>>");
        var target = intoTheFile ? PdfDocument.Open(file) : new PdfDocument();
        for (int i = 0; i < 2; i++) target.ImportPages(PdfDocument.Open(file), i, 1);
        string text = Encoding.Latin1.GetString(Uncompressed(target));
        Equal(intoTheFile ? "one one_2 one_3" : "one one_2", string.Join(' ', System.Text.RegularExpressions.Regex.Matches(text, @"/ID \((.*?)\)").Select(id => id.Groups[1].Value).Where(id => id.StartsWith("one", StringComparison.Ordinal)).Order(StringComparer.Ordinal)));
    }

    /// <summary>What a tag says of itself can tell of all that it holds. It stays behind when some of that does.</summary>
    [Fact]
    public static void TheWordsOfATagStayBehindWithAPageThatItAlsoHolds()
    {
        byte[] file = Tagged("/K 8 0 R /ClassMap <</c [<</O /Table /Summary (PAGEONE)>> <</O /Layout /SpaceBefore 3>>]>>", "", "<</S /Sect /P 7 0 R /T (PAGEONE) /K [9 0 R 10 0 R 11 0 R 12 0 R 13 0 R]>>",
            "<</S /P /P 8 0 R /ActualText (PAGEONE and two) /Alt (PAGEONE) /E (PAGEONE) /T (PAGEONE) /Phoneme (PAGEONE) /C /c /A [<</O /Table /Summary (PAGEONE)>> <</O /UserProperties /P [<</N (PAGEONE) /V (PAGEONE)>>]>> <</O /Layout /SpaceAfter 5>>] "
                + "/K [<</Type /MCR /Pg 3 0 R /MCID 0>> <</Type /MCR /Pg 4 0 R /MCID 0>>]>>",
            "<</S /TH /P 8 0 R /Pg 3 0 R /ID (PAGEONE) /K 1>>", "<</S /TD /P 8 0 R /Pg 4 0 R /K 1 /ID (cell) /ActualText (Kept) /A <</O /Table /Headers [(PAGEONE) (cell)]>>>>",
            "<</S /TD /P 8 0 R /A <</O /Table /Summary (PAGEONE)>>>>", "<</S /TD /P 8 0 R /ActualText (PAGEONE)>>");
        string Of(PdfDocument doc) => Encoding.Latin1.GetString(Uncompressed(doc));
        var second = new PdfDocument();
        second.ImportPages(PdfDocument.Open(file), 1, 1);
        string text = Of(second);
        Assert.DoesNotContain("PAGEONE", text);
        foreach (string kept in new[] { "(Kept)", "/SpaceAfter 5", "/SpaceBefore 3", "/Headers [(cell)]" }) Assert.Contains(kept, text);
        // A page that was taken out of the source is one that does not come either.
        var without = PdfDocument.Open(file);
        without.RemovePage(0);
        Assert.DoesNotContain("PAGEONE", Of(PdfDocument.Merge(without)));
        // So it is when no tag holds anything on that page.
        without = PdfDocument.Open(Tagged("/K 8 0 R", "", "<</S /Sect /P 7 0 R /K [9 0 R 10 0 R]>>", "<</S /P /P 8 0 R /ActualText (PAGEONE)>>", "<</S /P /P 8 0 R /Pg 4 0 R /K 0>>"));
        without.RemovePage(0);
        Assert.DoesNotContain("PAGEONE", Of(PdfDocument.Merge(without)));
        // When all of it comes, all is there.
        Equal(15, Of(PdfDocument.Merge(PdfDocument.Open(file))).Split("PAGEONE").Length - 1);
    }

    /// <summary>Ranges of one file that overlap: a tag of two pages is one tag for the pages of the second range too, with its words, as when the file is opened anew.</summary>
    [Fact]
    public static void ATagOfTwoPagesIsOneWhereRangesOverlap()
    {
        byte[] over = Tagged("/K 8 0 R", "", "<</S /P /P 7 0 R /Pg 3 0 R /ActualText (both) /K [0 <</Type /MCR /Pg 4 0 R /MCID 0>>]>>");
        var source = PdfDocument.Open(over);
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        target.ImportPages(source, 0, 2);
        Equal("Document(P(0) P(0 MCR:0))", Tree(RoundTrip(target)));
        Equal(1, Encoding.Latin1.GetString(Uncompressed(target)).Split("(both)").Length - 1);
    }

    /// <summary>So it is with a document that was made here. A picture that lost its description that way is none that PDF/UA takes.</summary>
    [Fact]
    public static void ThePictureOfTwoPagesLosesItsDescriptionWithOneOfThem()
    {
        var doc = new PdfDocument { PdfUA = PdfUALevel.UA1, Language = "en" };
        doc.Info.Title = "Two";
        var figure = doc.Structure.Root.AddChild("Figure");
        figure.AltText = "PAGEONE";
        for (int i = 0; i < 2; i++)
        {
            var g = doc.AddPage().Graphics;
            g.BeginMarkedContent(figure);
            g.DrawRectangle(null, PdfColor.Red, 0, 0, 9, 9);
            g.EndMarkedContent();
        }
        var part = new PdfDocument { Language = "en" };
        part.Info.Title = "One";
        part.ImportPages(doc, 1, 1);
        Assert.DoesNotContain("PAGEONE", Encoding.Latin1.GetString(Uncompressed(part)));
        part.PdfUA = PdfUALevel.UA1;
        Assert.Contains("Page 1 has a picture without a description", Assert.Throws<InvalidOperationException>(() => part.ToArray()).Message);
    }

    /// <summary>A damaged file can say on its pages which numbers they have, and have lost the list of them. New pages get others.</summary>
    [Theory, InlineData(""), InlineData("/ParentTree 5 0 R"), InlineData("/ParentTree <</Kids 8 0 R /Nums (x)>>"), InlineData("/ParentTree <</Nums [0 [9 0 R]]>> /ParentTreeNextKey -7")]
    public static void PagesAddedToAFileWithoutItsListOfNumbersShareNone(string numbers)
    {
        var doc = PdfDocument.Open(Headings("H1", numbers));
        doc.ImportPages(PdfDocument.Open(Headings("P")));
        for (int save = 0; save < 2; save++)
            Equal("0 1 2 3", string.Join(" ", RoundTrip(doc).Pages.Select(page => page.Dictionary.GetInt("StructParents", -1))));
    }

    /// <summary>An editor can leave a field behind that a tag still names and no page lists. It is not brought into the file by its tag.</summary>
    [Theory, InlineData(true), InlineData(false)]
    public static void ATagOfAnAnnotationComesOnlyWhereThePageListsIt(bool listed)
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /StructTreeRoot 5 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 500 500] /Annots [{(listed ? "4 0 R" : "")}]>>", "<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /Contents (left) /StructParent 0>>",
            "<</Type /StructTreeRoot /K 6 0 R>>", "<</S /Document /P 5 0 R /K <</S /Link /P 6 0 R /Pg 3 0 R /K <</Type /OBJR /Obj 4 0 R>>>>>>");
        byte[] saved = PdfDocument.Merge(PdfDocument.Open(file)).ToArray();
        Equal(listed, Tree(PdfDocument.Open(saved)).Contains("Link(OBJR"), Tree(PdfDocument.Open(saved)));
    }

    [Fact]
    public static void WhatATagSaysOfItsLanguageComes()
    {
        var doc = new PdfDocument();
        var page = doc.AddPage();
        var tag = doc.Structure.Root.AddChild("P");
        tag.Language = "fr";
        page.Graphics.BeginMarkedContent(tag);
        page.Graphics.DrawRectangle(null, PdfColor.Red, 0, 0, 9, 9);
        page.Graphics.EndMarkedContent();
        var part = RoundTrip(PdfDocument.Merge(doc)).Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0].Resolve() as PdfDictionary;
        while (part is not null && part.GetName("S") != "P") part = (part["K"]?.Resolve() is PdfArray kids ? kids[0].Resolve() : part["K"]?.Resolve()) as PdfDictionary;
        Equal("fr", part?.GetText("Lang"));
    }

    /// <summary>A strict source refuses before a page comes; another gives its pages, with what can be read of the tags.</summary>
    [Theory, InlineData("kids"), InlineData("attributes"), InlineData("class"), InlineData("levels")]
    public static void AStrictSourceWithDamagedTagsRefusesBeforeAPageComes(string where)
    {
        byte[] file = where switch
        {
            "kids" => Tagged("/K 8 0 R", "", "<</S /P /Pg 3 0 R /K " + new string('[', 600) + new string(']', 600) + ">>"),
            "attributes" => Tagged("/K 8 0 R", "", "<</S /P /Pg 3 0 R /K 0 /A 9 0 R>>", "<</O /Layout /SpaceAfter (1"),
            "class" => Tagged("/K 8 0 R /ClassMap <</c 9 0 R>>", "", "<</S /P /Pg 3 0 R /K 0 /C /c>>", "<</O /Layout /SpaceAfter (1"),
            _ => Tagged("/K 8 0 R", "", [.. Enumerable.Range(0, 600).Select(i => $"<</S /Div /K {i + 9} 0 R>>"), "<</S /P /Pg 3 0 R /K 0>>"]),
        };
        var target = new PdfDocument();
        var strict = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        Throws<PdfFormatException>(() => target.ImportPages(strict));
        Equal("0 0", $"{target.Pages.Count} {target.Warnings.Count}");
        var merged = PdfDocument.Merge(PdfDocument.Open(file));
        Equal(2, RoundTrip(merged).Pages.Count);
        Equal(where == "levels" ? 1 : 0, merged.Warnings.Count(warning => warning.Kind == PdfWarningKind.TagsIncomplete && !warning.IsRepair && warning.Message.Contains("page 1 ")));
    }

    /// <summary>The program is told, once, when somebody who has the file read aloud would miss a page.</summary>
    [Fact]
    public static void OnlySomePagesWithTagsGiveOneWarning()
    {
        static string Told(PdfDocument doc) => string.Join("|", doc.Warnings.Where(warning => warning.Kind == PdfWarningKind.TagsIncomplete).Select(warning => warning.Message[..warning.Message.IndexOf(" has")]));
        PdfDocument Plain() => PdfDocument.Open(Marked(""));
        PdfDocument Tags() => PdfDocument.Open(Headings("P"));
        Equal("Page 3", Told(PdfDocument.Merge(Tags(), Plain(), Plain())));
        Equal("Page 1", Told(PdfDocument.Merge(Plain(), Tags())));
        foreach (var quiet in new[] { PdfDocument.Merge(Tags(), Tags()), PdfDocument.Merge(Plain(), Plain()), Tags(), Plain() }) { quiet.ToArray(); Equal("", Told(quiet)); }
        // Into a file, with tags and without.
        var file = Tags();
        file.ImportPages(Plain());
        Equal("Page 3", Told(file));
        file = Plain();
        file.ImportPages(Tags());
        Equal("Page 1", Told(file));
        // The program draws on a page of its own without a tag: seen by the save. On a page that came with its tags that is decoration.
        var own = PdfDocument.Merge(Tags());
        own.Pages[0].Graphics.DrawRectangle(null, PdfColor.Red, 0, 0, 9, 9);
        own.AddPage();
        own.ToArray();
        Equal("", Told(own));
        own.AddPage().Graphics.DrawRectangle(null, PdfColor.Red, 0, 0, 9, 9);
        own.ToArray();
        own.ToArray();
        Equal("Page 4", Told(own));
        True(!((PdfBool)RoundTrip(own).Catalog.GetDict("MarkInfo")!.Get("Marked")!).Value, "it does not say that all is tagged");
    }

    /// <summary>A tag can name an attached file, such as the formula in a form that a program reads aloud. It comes where the attached files are asked for.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void AFileThatATagNamesComesWhereFilesAreAskedFor(bool listed)
    {
        byte[] file = Tagged("/K 8 0 R", listed ? "/Names <</EmbeddedFiles <</Names [(m.xml) 11 0 R]>>>>" : "",
            "<</S /Document /P 7 0 R /K [9 0 R 10 0 R]>>", "<</S /Formula /P 8 0 R /Pg 3 0 R /K 0 /AF [11 0 R]>>", "<</S /P /P 8 0 R /Pg 4 0 R /K 0>>", "<</F (m.xml) /AFRelationship /Supplement /EF <</F 12 0 R>>>>", RawPdf.Stream("/Subtype /text#2Fxml", "<math/>"u8.ToArray()));
        var left = PdfDocument.Merge(PdfDocument.Open(file));
        Assert.Contains("has 1 attached file that was left behind", Assert.Single(left.Warnings).Message);
        Assert.DoesNotContain("m.xml", Encoding.Latin1.GetString(Uncompressed(left)));

        var once = PdfDocument.Merge(new PdfImportOptions { AttachedFiles = true }, PdfDocument.Open(file));
        // And from there into a third.
        foreach (var brought in new[] { once, PdfDocument.Merge(new PdfImportOptions { AttachedFiles = true }, once), PdfDocument.Merge(new PdfImportOptions { AttachedFiles = true }, RoundTrip(once)) })
        {
            Equal(0, brought.Warnings.Count);
            var saved = RoundTrip(brought);
            var tag = Leaves(saved).First();
            Equal("Formula", tag.GetName("S"));
            var spec = (PdfDictionary)tag.GetArray("AF")![0].Resolve();
            Equal("<math/> Supplement", Encoding.ASCII.GetString(((PdfStream)spec.GetDict("EF")!.Get("F")!).Decode()) + " " + spec.GetName("AFRelationship"));
            Equal(listed ? 2 : 0, saved.Catalog.GetDict("Names")?.GetDict("EmbeddedFiles")?.GetArray("Names")?.Count ?? 0);
            if (listed) True(ReferenceEquals(spec, saved.Catalog.GetArray("AF")![0].Resolve()), "one file");
        }
    }

    /// <summary>The tags that hold no other tags, in their order.</summary>
    private static IEnumerable<PdfDictionary> Leaves(PdfDocument saved)
    {
        var open = new Stack<PdfObject>();
        if (saved.Catalog.GetDict("StructTreeRoot")?["K"] is { } top) open.Push(top);
        while (open.TryPop(out var next))
            if (next.Resolve() is PdfArray list) foreach (var item in list.Items.AsEnumerable().Reverse()) open.Push(item);
            else if (next.Resolve() is PdfDictionary tag && tag.ContainsKey("S"))
            {
                var kids = tag["K"]?.Resolve() is PdfArray several ? several.Items : tag["K"] is { } one ? [one] : [];
                if (kids.Exists(kid => kid.Resolve() is PdfDictionary beneath && beneath.ContainsKey("S"))) open.Push(tag["K"]!); else yield return tag;
            }
    }

    /// <summary>A type that leads back to itself stands for nothing, and does not come as one that a reader has to look up for ever.</summary>
    [Fact]
    public static void ATypeThatStandsForItselfBecomesNone()
    {
        var root = RoundTrip(PdfDocument.Merge(PdfDocument.Open(Headings("A", "/RoleMap <</A /B /B /C /C /A>>")))).Catalog.GetDict("StructTreeRoot")!;
        string at = "A";
        for (int i = 0; i < 5 && root.GetDict("RoleMap")!.GetName(at) is { } next; i++) at = next;
        Equal("NonStruct", at);
    }

    /// <summary>The fields of a form that was merged become content of their tags, also in a file that has tags of its own and was saved before.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void AMergedFormCanBeFlattened(bool intoAFile)
    {
        PdfDocument Form(string name)
        {
            var doc = new Document { Title = name };
            doc.AddSection().AddParagraph("Name ").AddField(new TextField(name) { Value = "Value of " + name, Label = "Your " + name });
            return RoundTrip(doc.Render());
        }
        var merged = intoAFile ? Form("a") : PdfDocument.Merge(Form("a"));
        merged.ImportPages(Form("b"));
        string before = Tree(RoundTrip(merged));
        Equal(2, before.Split("Form(OBJR").Length - 1, before);
        merged.Form!.Flatten();
        for (int save = 0; save < 2; save++)
        {
            string after = Tree(RoundTrip(merged));
            Equal(System.Text.RegularExpressions.Regex.Replace(before, @"Form\(OBJR *\)", "Form(1)"), System.Text.RegularExpressions.Regex.Replace(after, @"Form\((MCR:)?[0-9]+\)", "Form(1)"));
        }
    }

    /// <summary>A merged form that was made into plain pages, or added to a file whose list of numbers is damaged, can be signed, and the signature is good.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void WhatWasMergedAndFlattenedCanBeSigned(bool intoADamagedFile)
    {
        PdfDocument Form(string title)
        {
            var doc = new Document { Title = title };
            doc.AddSection().AddHeading(title);
            doc.Sections[0].AddParagraph("Name ").AddField(new TextField("name") { Label = "Your name", Value = "Ada" });
            return RoundTrip(doc.Render());
        }
        var target = intoADamagedFile ? PdfDocument.Open(Headings("H1", "/ParentTree 5 0 R")) : new PdfDocument();
        target.ImportPages(Form("One"));
        target.ImportPages(Form("Two"));
        target.Form!.Flatten();
        byte[] signed = target.ToArray();
        string before = Tree(PdfDocument.Open(signed));
        for (int i = 0; i < 2; i++) signed = new NuxPdf.Signing.PdfSigner(TestCertificates.Of("Anna Example")).Sign(signed);
        Assert.All(SignatureReader.Read((signed, ""))[0].Split(", "), one => Assert.StartsWith("valid", one));
        var opened = PdfDocument.Open(signed, new PdfOpenOptions { Strict = true });
        True(before.Contains("H1(0)") && !before.Contains("Form(OBJR"), before);
        Assert.StartsWith(before[..^1], Tree(opened));
        int[] numbers = [.. opened.Pages.Select(page => page.Dictionary.GetInt("StructParents", -1))];
        Equal(numbers.Length, numbers.Distinct().Count(), "each page has a number of its own;");
    }

    /// <summary>What was read of the tags of a source holds until the source gets another: a document that was made here can grow between two imports.</summary>
    [Fact]
    public static void ATagThatTheSourceGotSinceTheLastImportComes()
    {
        var source = new PdfDocument();
        void Page(string type)
        {
            var g = source.AddPage().Graphics;
            g.BeginMarkedContent(source.Structure.Root.AddChild(type));
            g.DrawRectangle(null, PdfColor.Red, 0, 0, 9, 9);
            g.EndMarkedContent();
        }
        Page("H1");
        var target = PdfDocument.Merge(source);
        Page("P");
        target.ImportPages(source, 1, 1);
        Equal("Document(Document(H1(0) P(0)))", Tree(RoundTrip(target)));
    }

    /// <summary>An empty cell comes with its row. One with words of its own does only when the whole document comes: they can be about a page that does not.</summary>
    [Fact]
    public static void ATagThatHoldsNothingComesWithTheOneItIsIn()
    {
        byte[] file = Tagged("/K 8 0 R", "", "<</S /TR /P 7 0 R /K [9 0 R 10 0 R 11 0 R]>>", "<</S /TD /P 8 0 R /Pg 3 0 R /K 0>>", "<</S /TD /P 8 0 R>>", "<</S /TD /P 8 0 R /ActualText (SECRET)>>");
        var part = new PdfDocument();
        part.ImportPages(PdfDocument.Open(file), 0, 1);
        Equal("Document(TR(TD(0) TD()))", Tree(RoundTrip(part)));
        Equal("Document(TR(TD(0) TD() TD()))", Tree(RoundTrip(PdfDocument.Merge(PdfDocument.Open(file)))));
    }

    /// <summary>Random merges of tagged documents, opened and just made, in ranges, with pages taken out and moved: each mark of each page leads to the tag it had.</summary>
    [Fact]
    public static void RandomMergesKeepEachTagWithItsContent()
    {
        for (int seed = 0; seed < 150; seed++)
        {
            var random = new Random(seed);
            PdfDocument Source(int which)
            {
                var doc = new PdfDocument();
                var open = new List<PdfStructureElement> { doc.Structure.Root };
                for (int page = 0; page < 1 + random.Next(4); page++)
                {
                    var g = doc.AddPage(new PageSize(200 + 10 * which + page, 300)).Graphics;
                    for (int mark = 0; mark < random.Next(4); mark++)
                    {
                        var tag = open[random.Next(open.Count)].AddChild(random.Next(3) == 0 ? "Div" : "P");
                        tag.AltText = tag.Language = $"{which}-{page}-{mark}";
                        g.BeginMarkedContent(tag);
                        g.DrawRectangle(null, PdfColor.Red, 0, 0, 9, 9);
                        g.EndMarkedContent();
                        if (random.Next(2) == 0) open.Add(tag);
                    }
                }
                return random.Next(2) == 0 ? doc : RoundTrip(doc);
            }
            var sources = Enumerable.Range(0, 3).Select(Source).ToList();
            var counts = sources.ConvertAll(source => source.Pages.Select(page => Marks(source, page)).ToList());
            var target = random.Next(3) == 0 ? RoundTrip(sources[0]) : new PdfDocument();
            for (int step = 0; step < 5; step++)
            {
                if (random.Next(4) == 0 && target.Pages.Count > 1) { target.RemovePage(random.Next(target.Pages.Count)); continue; }
                if (random.Next(4) == 0 && target.Pages.Count > 1) { target.MovePage(0, target.Pages.Count - 1); continue; }
                if (random.Next(5) == 0 && target.Pages.Count > 0) target.ToArray();
                var from = sources[random.Next(3)];
                int first = random.Next(from.Pages.Count);
                target.ImportPages(from, first, random.Next(from.Pages.Count - first) + 1);
            }
            if (target.Pages.Count == 0) continue;
            var saved = RoundTrip(target);
            foreach (var page in saved.Pages)
            {
                int which = ((int)page.Width - 200) / 10, at = ((int)page.Width - 200) % 10;
                Equal(counts[which][at], Marks(saved, page), $"seed {seed}, source {which}, page {at + 1}:");
            }
            // And from the tags to the pages: no tag is there twice, or for a page that is not.
            Equal(saved.Pages.Sum(page => page.Dictionary.ContainsKey("StructParents") ? Marks(saved, page).Split(',').Length : 0), Contents(saved), $"seed {seed}, marks that tags name:");
        }

        // What the tags that the marks of a page lead to say as their language, which always comes, by the tree of numbers. A description comes as well, or is
        // left out: that of a tag which also holds something on a page that did not come.
        static string Marks(PdfDocument doc, PdfPage page)
        {
            doc.ToArray();
            if (page.Dictionary.Get("StructParents") is not PdfNumber key) return "";
            var open = new Stack<PdfDictionary>([doc.Catalog.GetDict("StructTreeRoot")!.GetDict("ParentTree")!]);
            while (open.TryPop(out var node))
            {
                foreach (var kid in node.GetArray("Kids")?.Items ?? []) open.Push((PdfDictionary)kid.Resolve());
                if (node.GetArray("Nums") is not { } nums) continue;
                for (int i = 0; i < nums.Count; i += 2)
                    if (((PdfNumber)nums[i]).AsInt == key.AsInt) return string.Join(",", ((PdfArray)nums[i + 1].Resolve()).Items.Select(tag => Named(tag.Resolve() as PdfDictionary)));
            }
            return "no entry";
        }
        static string? Named(PdfDictionary? tag)
        {
            string? name = tag?.GetText("Lang");
            Equal(name, tag?.GetText("Alt") ?? name, "the description belongs to the tag;");
            return name;
        }
        static int Contents(PdfDocument doc)
        {
            int found = 0;
            var open = new Stack<PdfObject>();
            if (doc.Catalog.GetDict("StructTreeRoot") is { } root) open.Push(root["K"]!);
            while (open.TryPop(out var next))
                switch (next.Resolve())
                {
                    case PdfNumber: found++; break;
                    case PdfArray list: foreach (var item in list.Items) open.Push(item); break;
                    case PdfDictionary tag when tag.ContainsKey("MCID"): found++; break;
                    case PdfDictionary tag when tag["K"] is { } kids: open.Push(kids); break;
                }
            return found;
        }
    }

    [Fact]
    public static void DocumentsThatAreEachPdfUaAreSoTogether()
    {
        PdfDocument Part(string title) { var doc = new Document { Title = title, Language = "en-GB", PdfUA = PdfUALevel.UA1 }; doc.AddSection().AddHeading(title); return doc.Render(); }
        var both = PdfDocument.Merge(Part("One"), Part("Two"));
        Assert.Contains("The document has no title", Assert.Throws<InvalidOperationException>(() => both.ToArray()).Message);
        both.Info.Title = "Both";
        Equal("Document(Document(H1(0)) Document(H1(0)))", Tree(RoundTrip(both)));
        // NuxPdf does not vouch for the tags of a file that was opened, also where they come by way of another document.
        var opened = PdfDocument.Merge(PdfDocument.Merge(Part("One"), RoundTrip(Part("Two"))));
        (opened.Info.Title, opened.PdfUA) = ("Opened", PdfUALevel.UA1);
        Assert.Contains("Page 1 was imported from a document that was opened from a file", Assert.Throws<InvalidOperationException>(() => opened.ToArray()).Message);
        var mixed = PdfDocument.Merge(Part("One"));
        var plain = new Document { Title = "x", Tagged = false };
        plain.AddSection().AddParagraph("x");
        mixed.ImportPages(plain.Render());
        mixed.Info.Title = "Mixed";
        Assert.Contains("Page 2 was imported", Assert.Throws<InvalidOperationException>(() => mixed.ToArray()).Message);
    }
}

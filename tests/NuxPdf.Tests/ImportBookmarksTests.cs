using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>NUXPDF-253: the bookmarks and the page labels of a document come along when its pages are imported.</summary>
public static class ImportBookmarksTests
{
    private static string Titles(IEnumerable<PdfOutlineItem> items, PdfDocument of) =>
        string.Join(", ", items.Select(item => item.Title + (item.Page is { } page ? "@" + (of.Pages.ToList().IndexOf(page) + 1) : "") + (item.Children.Count > 0 ? "(" + Titles(item.Children, of) + ")" : "")));

    private static byte[] Marked(params string[] catalogAndMore) => RawPdf.Build("/Root 1 0 R",
    [
        $"<</Type /Catalog /Pages 2 0 R {catalogAndMore[0]}>>", "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 500 500] /Annots [6 0 R]>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 500 500]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 500 500]>>",
        "<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /Dest (two)>>", .. catalogAndMore[1..],
    ]);

    // One (page 1) > One.One by name (page 2), a script; Heading without a page > Three (page 3).
    private static byte[] Chapters() => Marked("/Outlines 7 0 R /Names <</Dests <</Names [(two) 12 0 R]>>>>",
        "<</First 8 0 R /Last 10 0 R /Count 4>>",
        "<</Title (One) /Parent 7 0 R /Next 10 0 R /First 9 0 R /Last 9 0 R /Count 1 /Dest [3 0 R /XYZ 0 400 null] /C [1 0 0] /F 2>>",
        "<</Title (OneOne) /Parent 8 0 R /A <</S /GoTo /D (two) /Next <</S /JavaScript /JS (app.alert\\(1\\))>>>>>>",
        "<</Title (Heading) /Parent 7 0 R /Prev 8 0 R /First 11 0 R /Last 11 0 R /Count -1 /A <</S /JavaScript /JS (app.alert\\(1\\))>>>>",
        "<</Title (Three) /Parent 10 0 R /Dest [5 0 R /Fit]>>", "<</D [4 0 R /FitH 300]>>");

    [Fact]
    public static void BookmarksComeWithTheirPages()
    {
        var one = PdfDocument.Open(Chapters());
        var both = RoundTrip(PdfDocument.Merge(one, PdfDocument.Open(Chapters())));
        Equal("One@1(OneOne@2), Heading(Three@3), One@4(OneOne@5), Heading(Three@6)", Titles(both.Outline.Items, both));
        True(both.Outline.Items[0].Dictionary.GetInt("F") == 2 && !both.Outline.Items[1].Expanded && both.Outline.Items[0].Expanded, "the look, and which are closed");
        True(one.AsOpened, "the source was only read");
        string text = Encoding.Latin1.GetString(Uncompressed(both));
        Assert.DoesNotContain("app.alert", text);

        var part = new PdfDocument();
        part.ImportPages(one, 1, 2);
        // The title of a page that does not come stays behind, and what is beneath it moves up.
        part = RoundTrip(part);
        Equal("OneOne@1, Heading(Three@2)", Titles(part.Outline.Items, part));
        Assert.DoesNotContain("(One)", Encoding.Latin1.GetString(Uncompressed(part)));

        var headed = new PdfDocument();
        headed.ImportPages(one, new PdfImportOptions { BookmarkTitle = "Annex A" });
        headed.ImportPages(one, new PdfImportOptions { Bookmarks = false });
        Equal("Annex A@1(One@1(OneOne@2), Heading(Three@3))", Titles(headed.Outline.Items, headed));

        // A page a call gives the same as all at once.
        var paged = new PdfDocument();
        for (int i = 0; i < 3; i++) paged.ImportPages(one, i, 1);
        Equal("One@1(OneOne@2), Heading(Three@3)", Titles(paged.Outline.Items, paged));
    }

    private static byte[] Uncompressed(PdfDocument doc) { doc.CompressObjects = false; return doc.ToArray(); }

    [Fact]
    public static void ALinkToAPlaceByNameLeadsThereAlsoWhereTwoPartsHaveTheName()
    {
        var both = RoundTrip(PdfDocument.Merge(PdfDocument.Open(Chapters()), PdfDocument.Open(Chapters())));
        foreach (int first in new[] { 0, 3 })
            True(ReferenceEquals(both.Pages[first].Dictionary.GetArray("Annots")![0] is PdfDictionary link ? link.GetArray("Dest")![0] : null, both.Pages[first + 1].Dictionary), "the link leads to its own part");
    }

    [Fact]
    public static void PagesKeepTheLabelsTheyHad()
    {
        byte[] roman = Marked("/PageLabels <</Nums [0 <</S /r>> 2 <</S /D /P (A-)>>]>>");
        var doc = PdfDocument.Merge(PdfDocument.Open(roman), PdfDocument.Open(Marked("")));
        static string Labels(PdfDocument saved) => string.Join(" ", saved.Catalog.GetDict("PageLabels")!.GetArray("Nums")!.Select(one => one is PdfDictionary d ? $"{d.GetName("S")}{d.GetText("P")}{d.GetInt("St", 1)}" : ((PdfNumber)one).AsInt + ":"));
        Equal("0: r1 2: DA-1 3: D1", Labels(RoundTrip(doc)));
        doc.RemovePage(0);
        doc.MovePage(1, 0);
        Equal("0: DA-1 1: r2 2: D1", Labels(RoundTrip(doc)));
        True(RoundTrip(PdfDocument.Merge(PdfDocument.Open(Marked("")), PdfDocument.Open(Marked("")))).Catalog.Get("PageLabels") is null, "no part has labels: none are made");

        // A range: each page is shown the place it had, in the file with labels and in the one without.
        var ranges = new PdfDocument();
        ranges.ImportPages(PdfDocument.Open(roman), 1, 2);
        ranges.ImportPages(PdfDocument.Open(Marked("")), 1, 2);
        Equal("0: r2 1: DA-1 2: D2", Labels(RoundTrip(ranges)));

        // Labels that the program puts there itself, after the import, are the program's.
        ranges.Catalog["PageLabels"] = new PdfDictionary { ["Nums"] = new PdfArray { new PdfNumber(0L), new PdfDictionary { ["S"] = new PdfName("a") } } };
        Equal("0: a1", Labels(RoundTrip(ranges)));
    }


    [Fact]
    public static void WhatLeadsToNoPageOfTheSourceComesWithTheWholeDocument()
    {
        byte[] file = Marked("/Outlines 7 0 R", "<</First 8 0 R /Last 9 0 R /Count 2>>",
            "<</Title (Web) /Parent 7 0 R /Next 9 0 R /A <</S /URI /URI (https://www.example.org/)>>>>", "<</Title (File) /Parent 7 0 R /Prev 8 0 R /A <</S /GoToR /F (other.pdf) /D [3 /Fit]>>>>");
        var all = RoundTrip(PdfDocument.Merge(PdfDocument.Open(file)));
        Equal("Web, File", Titles(all.Outline.Items, all));
        Equal("https://www.example.org/", all.Outline.Items[0].Dictionary.GetDict("A")!.GetText("URI"));
        Equal("other.pdf", all.Outline.Items[1].Dictionary.GetDict("A")!.GetText("F"));
        var some = new PdfDocument();
        some.ImportPages(PdfDocument.Open(file), 0, 2);
        Equal(0, RoundTrip(some).Outline.Items.Count);
    }

    [Fact]
    public static void WhatAProgramDoesWithACopyLeavesTheSourceAndOtherCopiesAlone()
    {
        var one = PdfDocument.Open(Chapters());
        var (a, b) = (PdfDocument.Merge(one), PdfDocument.Merge(one));
        a.Outline.Items[0].Title = "Changed";
        a.Outline.Items[0].Dictionary.GetArray("C")!.Items.Clear();
        a.Outline.Items.RemoveAt(1);
        Equal("One@1(OneOne@2), Heading(Three@3)", Titles(b.Outline.Items, b));
        Equal(3, b.Outline.Items[0].Dictionary.GetArray("C")!.Count);
        // In its own file it is a place by name still.
        Equal("One@1(OneOne), Heading(Three@3)", Titles(one.Outline.Items, one));
    }

    [Fact]
    public static void TheOptionsAreAskedFor()
    {
        var one = PdfDocument.Open(Chapters());
        Equal("options", Assert.Throws<ArgumentNullException>(() => new PdfDocument().ImportPages(one, null!)).ParamName);
        Equal("options", Assert.Throws<ArgumentNullException>(() => PdfDocument.Merge((PdfImportOptions)null!, one)).ParamName);
        var both = RoundTrip(PdfDocument.Merge(new PdfImportOptions { BookmarkTitle = "Part", Bookmarks = false }, one, one));
        Equal("Part@1, Part@4", Titles(both.Outline.Items, both));
        var range = new PdfDocument();
        range.ImportPages(one, new PdfImportOptions { BookmarkTitle = "Last" }, start: 2);
        Equal("Last@1(Heading(Three@1))", Titles(range.Outline.Items, range));
    }

    /// <summary>What describes the pages is read before one of them comes, so a refusal leaves the target as it was.</summary>
    [Theory]
    [InlineData("/PageLabels <</Nums [0 7 0 R]>>")]
    [InlineData("/Names <</Dests <</Names [(two) 7 0 R]>>>>")]
    public static void AStrictSourceRefusesBeforeAPageComes(string damaged)
    {
        byte[] file = Marked(damaged, "<</S /r /X " + new string('[', 600) + new string(']', 600) + ">>");
        var target = PdfDocument.Open(Chapters());
        string before = Titles(target.Outline.Items, target);
        var strict = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        for (int i = 0; i < 2; i++) Assert.Throws<PdfFormatException>(() => target.ImportPages(strict));
        Equal(3, target.Pages.Count);
        Equal(before, Titles(target.Outline.Items, target));
        target.ImportPages(PdfDocument.Open(file));
        Equal(6, RoundTrip(target).Pages.Count);
    }

    /// <summary>Lists that lead back to themselves, a long text that many bookmarks name, bookmarks as deep as they go, and a million ranges.</summary>
    [Theory]
    [InlineData("circle")]
    [InlineData("long title")]
    [InlineData("deep")]
    [InlineData("ranges")]
    [InlineData("action")]
    [InlineData("file")]
    [InlineData("place")]
    [InlineData("view")]
    public static void AHostileFileCostsLittle(string how)
    {
        const int many = 5_000;
        string Long = "(" + new string('x', 1990) + ")";
        string List(Func<int, string> entry) => string.Concat(Enumerable.Range(0, many).Select(entry));
        byte[] file = how switch
        {
            "circle" => Marked("/Names <</Dests 7 0 R>> /PageLabels 8 0 R", "<</Kids [7 0 R 7 0 R] /Names [(two) [4 0 R /Fit]]>>", "<</Kids [8 0 R 8 0 R] /Nums [0 <</S /r>>]>>"),
            "long title" => Marked(["/Outlines 7 0 R", $"<</First 9 0 R /Last {8 + many} 0 R /Count {many}>>", "(" + new string('x', 300_000) + ")",
                .. Enumerable.Range(9, many).Select(i => $"<</Title 8 0 R /Parent 7 0 R /Dest [3 0 R /Fit] {(i > 9 ? $"/Prev {i - 1} 0 R" : "")} {(i < 8 + many ? $"/Next {i + 1} 0 R" : "")}>>")]),
            "deep" => Marked(["/Outlines 7 0 R", "<</First 8 0 R /Last 8 0 R /Count 1>>",
                .. Enumerable.Range(8, 100).Select(i => $"<</Title (t{i - 7}) /Parent {i - 1} 0 R /Dest [3 0 R /Fit] {(i < 107 ? $"/First {i + 1} 0 R /Last {i + 1} 0 R /Count {107 - i}" : "")}>>")]),
            // An action, the file in it or a place that is an object of its own, with much in it, and all bookmarks name it.
            "action" or "file" or "place" or "view" => Marked(["/Outlines 7 0 R", $"<</First 9 0 R /Last {8 + many} 0 R /Count {many}>>", how switch
                {
                    "action" => $"<</S /GoToR /F <</Type {Long} /FS {Long} /F {Long} /UF {Long} /Desc {Long}>> /D {Long} /URI {Long} /NewWindow {Long}>>",
                    "file" => $"<</F {Long} /UF {Long} /Desc {Long}>>",
                    "place" => "[" + string.Concat(Enumerable.Repeat("/" + new string('n', 250) + " ", 8)) + "]",
                    _ => "[3 0 R " + string.Concat(Enumerable.Repeat("/" + new string('n', 60_000) + " ", 5)) + "]",
                },
                .. Enumerable.Range(9, many).Select(i => $"<</Title (t) /Parent 7 0 R {how switch { "action" => "/A 8 0 R", "file" => "/A <</S /GoToR /F 8 0 R>>", "place" => "/A <</S /GoToR /D 8 0 R>>", _ => "/Dest 8 0 R" }} {(i > 9 ? $"/Prev {i - 1} 0 R" : "")} {(i < 8 + many ? $"/Next {i + 1} 0 R" : "")}>>")]),
            _ => Marked("/PageLabels 7 0 R", "<</Nums [" + List(i => $"{i} 8 0 R ") + "]>>", "<</S /D /P (" + new string('x', 100_000) + ")>>"),
        };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long before = GC.GetAllocatedBytesForCurrentThread();
        var merged = new PdfDocument();
        var source = PdfDocument.Open(file);
        for (int i = 0; i < 2; i++) merged.ImportPages(source, new PdfImportOptions { BookmarkTitle = "Part" });
        byte[] saved = merged.ToArray();
        True(saved.Length < 3 * file.Length + 100_000, $"{saved.Length} bytes from {file.Length}");
        long cost = GC.GetAllocatedBytesForCurrentThread() - before;
        True(cost < 200L * file.Length + 10_000_000, $"{cost} bytes asked for, for {file.Length}");
        var opened = PdfDocument.Open(saved, new PdfOpenOptions { Strict = true });
        Equal(6, opened.Pages.Count);
        if (how == "action") Equal(1990, opened.Outline.Items[1].Children[^1].Dict.GetDict("A")!.GetDict("F")!.GetText("UF")!.Length);
        if (how == "long title") Equal(many, opened.Outline.Items[1].Children.Count);
        if (how == "deep") { int deep = 0; for (var at = opened.Outline.Items[1]; at is not null; at = at.Children.FirstOrDefault()) deep++; Equal(100, deep, "the levels a document can have:"); }
        InTime(clock.ElapsedMilliseconds < 5000, $"{how}: {clock.ElapsedMilliseconds} ms");
    }

    /// <summary>Lists that name one another: eight objects that stand for thousands of numbers. The first has the number given.</summary>
    internal static IEnumerable<string> Nested(int first) => Enumerable.Range(first + 1, 6).Select(i => $"[{i} 0 R {i} 0 R {i} 0 R]").Append("[1 2 3]").Append("null");

    /// <summary>What it costs to merge a file and save the result, in bytes that were asked for, for each byte of the file.</summary>
    internal static long CostOf(byte[] file, PdfImportOptions? options = null)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] saved = PdfDocument.Merge(options ?? new(), PdfDocument.Open(file)).ToArray();
        long cost = (GC.GetAllocatedBytesForCurrentThread() - before) / file.Length;
        True(saved.Length < 3 * file.Length + 1_000_000, $"{saved.Length} bytes from {file.Length}");
        return cost;
    }

    /// <summary>Ranges of one file that overlap: the bookmarks are in the order of the pages, as when the file is opened anew for each.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void OverlappingRangesOfOneFileKeepTheOrderOfThePages(bool titled)
    {
        var made = new NuxPdf.Layout.Document();
        var section = made.AddSection();
        foreach (string name in new[] { "A", "B", "C", "D" }) { section.AddHeading(name); if (name != "D") section.AddPageBreak(); }
        byte[] file = made.Render().ToArray();
        string Shown(bool anew)
        {
            var (target, source) = (new PdfDocument(), PdfDocument.Open(file));
            target.ImportPages(source, new PdfImportOptions { BookmarkTitle = titled ? "Part" : null }, 0, 3);
            target.ImportPages(anew ? PdfDocument.Open(file) : source, 1, 3);
            target.ImportPages(source, 3, 1);
            var saved = RoundTrip(target);
            return Titles(saved.Outline.Items, saved);
        }
        Equal(titled ? "Part@1(A@1, B@2, C@3, B@4, C@5, D@6, D@7)" : "A@1, B@2, C@3, B@4, C@5, D@6, D@7", Shown(false));
        if (!titled) Equal(Shown(true), Shown(false));
    }

    /// <summary>One value of a file that all of its bookmarks name is not copied for each of them.</summary>
    [Theory]
    [InlineData("/Title (t) /C 8 0 R")]
    [InlineData("/Title (t) /C [8 0 R]")]
    [InlineData("/Title (t) /F 8 0 R")]
    [InlineData("/Title 8 0 R")]
    [InlineData("/Title 16 0 R")]
    [InlineData("/Title (t) /A <</S /URI /URI 8 0 R>>")]
    [InlineData("/Title (t) /A <</S /GoToR /F <</F 16 0 R /UF 8 0 R>> /D 8 0 R>>")]
    [InlineData("/Title (t) /A <</S /GoToR /F (a.pdf) /D [17 0 R]>>")]
    public static void AValueThatAllBookmarksNameIsNotCopiedForEach(string says)
    {
        const int many = 10_000, first = 18;
        byte[] file = Marked(["/Outlines 7 0 R", $"<</First {first} 0 R /Last {first + many - 1} 0 R /Count {many}>>", .. Nested(8), "(" + new string('x', 1900) + ")", "/" + new string('n', 60_000),
            .. Enumerable.Range(first, many).Select(i => $"<<{says} /Parent 7 0 R {(i > first ? $"/Prev {i - 1} 0 R" : "")} {(i < first + many - 1 ? $"/Next {i + 1} 0 R" : "")}>>")]);
        long cost = CostOf(file);
        True(cost < 150, $"{cost} bytes for each of the file");
    }

    /// <summary>
    /// Documents of random size with random bookmarks and labels, imported in random ranges in random order, with pages taken out in between. Each page has a
    /// width of its own, by which a bookmark and a label are held to the page they belong to.
    /// </summary>
    [Fact]
    public static void RandomMergesKeepEachBookmarkAndLabelWithItsPage()
    {
        for (int seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var sources = Enumerable.Range(0, 3).Select(which => RandomSource(random, which)).ToList();
            var target = random.Next(3) == 0 ? PdfDocument.Open(RandomSource(random, 3).ToArray()) : new PdfDocument();
            var label = new Dictionary<int, string>();
            foreach (var (source, at) in sources.Append(target).SelectMany(one => one.Pages.Select((page, at) => (one, at)))) label[(int)source.Pages[at].Width] = LabelOf(source, at);
            var titles = Leading(target).ToHashSet();
            for (int step = 0; step < 6; step++)
            {
                // Not one of the target's own: as long as no labels came, a page of a document without labels is shown its place.
                if (random.Next(4) == 0 && target.Pages.Count > 0 && target.Pages[^1].Imported) { target.RemovePage(target.Pages.Count - 1); continue; }
                var from = sources[random.Next(3)];
                int start = random.Next(from.Pages.Count), count = random.Next(1, from.Pages.Count - start + 1);
                target.ImportPages(from, start, count);
                titles.UnionWith(Leading(from));
            }
            if (target.Pages.Count == 0) continue;
            var saved = RoundTrip(target);
            foreach (string one in Leading(saved)) True(titles.Contains(one), $"seed {seed}: {one} leads to another page than in its file");
            // Every bookmark of a page that is there is there: for each of its copies one, or more where a page came again.
            var there = Leading(saved).ToHashSet();
            var widths = saved.Pages.Select(page => (int)page.Width).ToHashSet();
            foreach (string one in titles) if (widths.Contains(int.Parse(one.Split('@')[1]))) True(there.Contains(one), $"seed {seed}: {one} is missing");
            if (!saved.Catalog.ContainsKey("PageLabels")) continue;
            for (int i = 0; i < saved.Pages.Count; i++) Equal(label[(int)saved.Pages[i].Width], LabelOf(saved, i), $"seed {seed}, page {i + 1}:");
        }
    }

    // The bookmarks that lead to a page, as title@width.
    private static IEnumerable<string> Leading(PdfDocument doc)
    {
        var open = new Stack<PdfOutlineItem>(doc.Outline.Items);
        while (open.TryPop(out var item))
        {
            if (item.Page is { } page) yield return $"{item.Title}@{(int)page.Width}";
            foreach (var child in item.Children) open.Push(child);
        }
    }

    private static PdfDocument RandomSource(Random random, int which)
    {
        var doc = new PdfDocument();
        int pages = random.Next(1, 7);
        for (int i = 0; i < pages; i++) doc.AddPage(new PageSize(200 + 10 * which + i, 300));
        var items = new List<PdfOutlineItem>();
        for (int i = random.Next(8); i > 0; i--)
        {
            var page = doc.Pages[random.Next(pages)];
            var item = new PdfOutlineItem($"{which}-{i}", page, random.Next(300));
            (items.Count > 0 && random.Next(2) == 0 ? items[random.Next(items.Count)].Children : doc.Outline.Items).Add(item);
            items.Add(item);
        }
        if (random.Next(2) == 0)
        {
            var ranges = new PdfArray();
            for (int i = 0; i < pages; i += random.Next(1, 4))
            {
                ranges.Add(new PdfNumber((long)i));
                var range = new PdfDictionary { ["St"] = new PdfNumber((long)random.Next(1, 9)) };
                if (random.Next(4) > 0) range["S"] = new PdfName("rRaAD"[random.Next(5)].ToString());
                if (random.Next(2) == 0) range["P"] = PdfString.FromText($"{which}.");
                ranges.Add(range);
            }
            doc.Catalog["PageLabels"] = new PdfDictionary { ["Nums"] = ranges };
        }
        return random.Next(2) == 0 ? PdfDocument.Open(doc.ToArray()) : doc;
    }

    // What a viewer shows as the number of a page, worked out here and not by NuxPdf: "S:prefix:number".
    private static string LabelOf(PdfDocument doc, int page)
    {
        string label = $"D::{page + 1}";
        if (doc.Catalog.GetDict("PageLabels")?.GetArray("Nums") is not { } nums) return label;
        for (int i = 0; i < nums.Count && ((PdfNumber)nums[i]).AsInt <= page; i += 2)
        {
            var range = (PdfDictionary)nums[i + 1];
            label = $"{range.GetName("S")}:{range.GetText("P")}:{range.GetInt("St", 1) + page - ((PdfNumber)nums[i]).AsInt}";
        }
        return label;
    }
}

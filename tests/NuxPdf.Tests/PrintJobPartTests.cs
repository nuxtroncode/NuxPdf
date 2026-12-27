using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-166. The pages of a print job can be divided into parts that say whom they are for (/DPartRoot, ISO 32000-2, 14.12). A
/// page names its part, which leads to all the others: a page that was imported, and a file after a page was removed, held the records of all recipients.
/// </summary>
public static class PrintJobPartTests
{
    /// <summary>
    /// Six pages for three recipients, FOR1 to FOR3, with 3, 2 and 1 pages. The first two are in one part of the job and the
    /// third in another, FORA and FORB.
    /// </summary>
    private static byte[] Job(Func<string, string>? change = null, params string[] more)
    {
        string Page(int part, string entries = "") => $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /DPart {part} 0 R {entries}>>";
        string[] objects =
        [
            "<</Type /Catalog /Pages 2 0 R /DPartRoot 3 0 R>>", "<</Type /Pages /Count 6 /Kids [10 0 R 11 0 R 12 0 R 13 0 R 14 0 R 15 0 R]>>",
            "<</Type /DPartRoot /DPartRootNode 4 0 R /RecordLevel 2 /NodeNameList [/Job /Region /Recipient]>>",
            "<</Type /DPart /Parent 3 0 R /DParts [[5 0 R 6 0 R]]>>",
            "<</Type /DPart /Parent 4 0 R /DParts [[7 0 R] [8 0 R]] /DPM <</To (FORA)>>>>", "<</Type /DPart /Parent 4 0 R /DParts [[9 0 R]] /DPM <</To (FORB)>>>>",
            "<</Type /DPart /Parent 5 0 R /Start 10 0 R /End 12 0 R /DPM <</To (FOR1)>>>>", "<</Type /DPart /Parent 5 0 R /Start 13 0 R /End 14 0 R /DPM <</To (FOR2)>>>>",
            "<</Type /DPart /Parent 6 0 R /Start 15 0 R /DPM <</To (FOR3)>>>>",
            Page(7), Page(7), Page(7), Page(8), Page(8), Page(9, "/Annots [<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /A <</S /GoToDp /Dp 7 0 R>>>>]"), .. more,
        ];
        return RawPdf.Build("/Root 1 0 R", change is null ? objects : [.. objects.Select(change)]);
    }

    private static string Recipients(byte[] pdf) => string.Join(' ', Regex.Matches(PageTests.Reachable(pdf).Text, "FOR[0-9AB]").Select(match => match.Value).Distinct().Order());

    /// <summary>The parts of a file with the pages that each says it has, and how the pages name them.</summary>
    private static string Tree(byte[] pdf)
    {
        var doc = PdfDocument.Open(pdf, new PdfOpenOptions { Strict = true });
        int Place(PdfObject? page) => doc.Pages.ToList().FindIndex(one => ReferenceEquals(one.Dictionary, page));
        string Of(PdfDictionary part) => part.GetArray("DParts") is { } groups
            ? "(" + string.Join(" ", groups.Items.SelectMany(group => ((PdfArray)group.Resolve()).Items).Select(one => Of((PdfDictionary)one.Resolve()))) + ")"
            : $"{part.GetDict("DPM")?.GetText("To")}:{Place(part.Get("Start"))}-{(part.ContainsKey("End") ? Place(part.Get("End")) : "")}";
        return (doc.Catalog.GetDict("DPartRoot")?.GetDict("DPartRootNode") is { } root ? Of(root) : "none")
            + " " + string.Join(" ", doc.Pages.Select(page => page.Dictionary.GetDict("DPart")?.GetDict("DPM")?.GetText("To") ?? "-"));
    }

    [Fact]
    public static void AnImportedPageComesWithoutTheRecordsOfTheJob()
    {
        var source = PdfDocument.Open(Job());
        Equal("FOR1 FOR2 FOR3 FORA FORB", Recipients(Job()), "control:");
        for (int page = 0; page < 6; page++)
        {
            // The last one has a link that leads to a part.
            var target = new PdfDocument();
            target.ImportPages(source, page, 1);
            Equal("", Recipients(TestOutput.Record(target.ToArray())), $"page {page}:");
            True(!target.Pages[0].Dictionary.ContainsKey("DPart"), "it names no part");
        }
        Equal("", Recipients(PdfDocument.Merge(source).ToArray()), "all pages:");
    }

    [Theory]
    [InlineData("0", "((FOR1:0-1 FOR2:2-3) (FOR3:4-)) FOR1 FOR1 FOR2 FOR2 FOR3", "FOR1 FOR2 FOR3 FORA FORB")]
    [InlineData("2", "((FOR1:0-1 FOR2:2-3) (FOR3:4-)) FOR1 FOR1 FOR2 FOR2 FOR3", "FOR1 FOR2 FOR3 FORA FORB")]
    [InlineData("1", "((FOR1:0-1 FOR2:2-3) (FOR3:4-)) FOR1 FOR1 FOR2 FOR2 FOR3", "FOR1 FOR2 FOR3 FORA FORB")]
    [InlineData("0 0", "((FOR1:0-0 FOR2:1-2) (FOR3:3-)) FOR1 FOR2 FOR2 FOR3", "FOR1 FOR2 FOR3 FORA FORB")]
    [InlineData("0 0 0", "((FOR2:0-1) (FOR3:2-)) FOR2 FOR2 FOR3", "FOR2 FOR3 FORA FORB")]
    [InlineData("5", "((FOR1:0-2 FOR2:3-4)) FOR1 FOR1 FOR1 FOR2 FOR2", "FOR1 FOR2 FORA")]
    [InlineData("0 0 0 0 0", "((FOR3:0-)) FOR3", "FOR3 FORB")]
    public static void APartGoesWithTheLastOfItsPages(string removed, string tree, string recipients)
    {
        var pdf = PdfDocument.Open(Job());
        foreach (string page in removed.Split(' ')) pdf.RemovePage(int.Parse(page));
        byte[] saved = TestOutput.Record(pdf.ToArray());
        Equal(tree, Tree(saved));
        Equal(recipients, Recipients(saved));
        Equal(tree, Tree(pdf.ToArray()), "saved again:");
        Equal(0, pdf.Warnings.Count, "warnings:");
    }

    [Fact]
    public static void NothingIsLeftOfAJobWhosePagesAllWent()
    {
        var pdf = PdfDocument.Open(Job());
        for (int i = 0; i < 6; i++) pdf.RemovePage(0);
        Equal("", Recipients(SavedWithoutItsPages(pdf)));
        True(!pdf.Catalog.ContainsKey("DPartRoot"), "the root went");
    }

    /// <summary>Files whose parts are not by the rules: no record of a removed page stays, and none of a page that stays goes while something tells whose it is.</summary>
    [Theory]
    [InlineData("pages name no part", "FOR1 FOR2 FOR3 FORA FORB", "FOR1 FOR3 FORA FORB")]
    [InlineData("no root", "", "")]
    [InlineData("a part in itself", "FOR1 FOR2 FOR3 FORA FORB", "FOR1 FOR3 FORA FORB")]
    [InlineData("a part that is empty", "FOR0 FOR1 FOR2 FOR3 FORA FORB", "FOR0 FOR1 FOR3 FORA FORB")]
    [InlineData("a part outside", "FOR1 FOR2 FOR3 FORA FORB", "FOR1 FOR3 FORA FORB")]
    public static void DamagedPartsAreNoWayAround(string how, string withoutTheFirst, string withoutTheSecondPart)
    {
        byte[] file = Job(body => how switch
        {
            "pages name no part" => Regex.Replace(body, @"/DPart \d+ 0 R", ""),
            "no root" => body.Replace("/DPartRoot 3 0 R", ""),
            "a part in itself" => body.Replace("[[9 0 R]]", "[[9 0 R 6 0 R 4 0 R]]"),
            "a part that is empty" => body.Replace("[[9 0 R]]", "[[9 0 R 16 0 R]]"),
            // The page of the third recipient names a part that no other leads to.
            _ => body.Replace("/DPart 9 0 R", "/DPart 16 0 R").Replace("/Start 15 0 R", ""),
        }, how is "a part that is empty" or "a part outside" ? "<</Type /DPart /Parent 6 0 R /DPM <</To (FOR0)>>>>" : "null");
        var pdf = PdfDocument.Open(file);
        pdf.RemovePage(0);
        Equal(withoutTheFirst, Recipients(pdf.ToArray()), "without the first page:");
        pdf = PdfDocument.Open(file);
        pdf.RemovePage(3);
        pdf.RemovePage(3);
        Equal(withoutTheSecondPart, Recipients(pdf.ToArray()), "without the pages of the second:");
    }

    /// <summary>A part that leads to itself, or back to one above it, does not stay for that.</summary>
    [Fact]
    public static void APartInItselfGoesWithItsPages()
    {
        var pdf = PdfDocument.Open(Job(body => body.Replace("[[9 0 R]]", "[[9 0 R 6 0 R 4 0 R]]")));
        pdf.RemovePage(5);
        Equal("FOR1 FOR2 FORA", Recipients(pdf.ToArray()));
    }

    /// <summary>Parts that do not say what they are, behind a link: known by the link, and by what they hold.</summary>
    [Theory, InlineData("/A <</S /GoToDp /Dp 7 0 R>>"), InlineData("/A <</S /GoToDp /Dp 7 0 R>>", "/Start 10 0 R /End 12 0 R"), InlineData("/Held [7 0 R]"), InlineData("/Held 4 0 R")]
    public static void PartsWithoutATypeStayBehindALink(string entry, string without = "(nothing)")
    {
        byte[] file = Job(body => body.Replace("<</Type /DPart ", "<<").Replace("/A <</S /GoToDp /Dp 7 0 R>>", entry).Replace(without, ""));
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        target.ImportPages(source, 5, 1);
        Equal("", Recipients(target.ToArray()), "imported:");
        for (int i = 0; i < 3; i++) source.RemovePage(0);
        Equal("FOR2 FOR3 FORA FORB", Recipients(source.ToArray()), "removed:");
    }

    /// <summary>A part that does not say what it is, in no tree and named by no page: only the link to it tells, and it is of another page.</summary>
    [Fact]
    public static void APartThatOnlyALinkNamesStaysBehind()
    {
        byte[] file = Job(body => Regex.Replace(body.Replace("/DPartRoot 3 0 R", "").Replace("<</Type /DPart ", "<<"), @"/DPart \d+ 0 R|/Parent 5 0 R", ""));
        Equal("FOR1", Recipients(file), "control:");
        var target = new PdfDocument();
        target.ImportPages(PdfDocument.Open(file), 5, 1);
        Equal("", Recipients(target.ToArray()));
        True(target.Pages[0].Dictionary.GetArray("Annots") is null, "a link that leads nowhere does not come");
        var less = PdfDocument.Open(file);
        less.RemovePage(0);
        Equal("FOR1", Recipients(less.ToArray()), "one of its three pages removed:");
        less.RemovePage(0);
        less.RemovePage(0);
        Equal("", Recipients(less.ToArray()), "all of them removed:");
        True(less.Pages[2].Dictionary.GetArray("Annots") is null, "the link went with it");
        // In a file with a print job the same.
        var job = PdfDocument.Open(Job());
        job.RemovePage(0);
        True(PdfDocument.Open(job.ToArray()).Pages[4].Dictionary.GetArray("Annots") is { Count: 1 }, "the link to a part that stays");
        job.RemovePage(0);
        job.RemovePage(0);
        True(PdfDocument.Open(job.ToArray()).Pages[2].Dictionary.GetArray("Annots") is null, "the link to a part that went");
    }

    /// <summary>Data of a program that has a /Start or /DParts of its own is no part, with a print job in the file or without.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void DataThatOnlyLooksLikeAPartStays(bool job)
    {
        const string Own = "/PieceInfo <</App <</Private 17 0 R>>>>";
        string own = "<</Start 10 0 R /DParts (no list) /Parent 18 0 R /Note (MINE)>>";
        string Change(string body)
        {
            if (!job) body = Regex.Replace(body.Replace("/DPartRoot 3 0 R", ""), @"/DPart \d+ 0 R|/Annots .*]", "");
            return body.Replace("/Type /Catalog", "/Type /Catalog " + Own).Replace("/Type /Page ", "/Type /Page " + Own);
        }
        byte[] file = Job(Change, more: ["null", own, "<</Of (MINE)>>"]);
        var part = new PdfDocument();
        part.ImportPages(PdfDocument.Open(file), 0, 1);
        Assert.Contains("MINE", PageTests.Reachable(part.ToArray()).Text);
        True(PdfDocument.Open(part.ToArray()).Pages[0].Dictionary.GetDict("PieceInfo")!.GetDict("App")!.GetDict("Private")!.GetDict("Start") is not null, "with its page");
        var pdf = PdfDocument.Open(file);
        pdf.RemovePage(1);
        var saved = PdfDocument.Open(pdf.ToArray());
        Equal("MINE", saved.Catalog.GetDict("PieceInfo")!.GetDict("App")!.GetDict("Private")!.GetText("Note"));
        Equal("MINE", saved.Pages[0].Dictionary.GetDict("PieceInfo")!.GetDict("App")!.GetDict("Private")!.GetText("Note"));
    }

    /// <summary>In a file without a print job nothing is a part of one: what a link names stays, and what says that it is a part.</summary>
    [Fact]
    public static void WithoutAJobNothingIsCutAsAPart()
    {
        var pdf = PdfDocument.Open(Job(body => Regex.Replace(body.Replace("/DPartRoot 3 0 R", ""), @"/DPart \d+ 0 R", "").Replace("[[7 0 R] [8 0 R]]", "[]").Replace("/Parent 5 0 R", "")));
        pdf.RemovePage(0);
        Equal("FOR1", Recipients(pdf.ToArray()));
    }

    /// <summary>What a rich media action runs (/CMD) is no bookmark, also with a title: it stays when a page is removed.</summary>
    [Fact]
    public static void TheCommandOfAnActionIsNoBookmark()
    {
        var pdf = PdfDocument.Open(Job(body => body.Replace("/A <</S /GoToDp /Dp 7 0 R>>", "/A <</S /RichMediaExecute /CMD <</C (play) /Title (Play) /A <</S /GoTo /D [10 0 R /Fit]>>>>>>")));
        pdf.RemovePage(0);
        var action = PdfDocument.Open(pdf.ToArray()).Pages[4].Dictionary.GetArray("Annots")!.Items[0].Resolve() as PdfDictionary;
        Equal("play", action!.GetDict("A")!.GetDict("CMD")?.GetText("C"));
    }

    /// <summary>What a page names as its part is one, also where it does not say so.</summary>
    [Fact]
    public static void APartWithoutATypeThatIsInNoTreeGoes()
    {
        var pdf = PdfDocument.Open(Job(body => Regex.Replace(body.Replace("/DPartRoot 3 0 R", "").Replace("<</Type /DPart ", "<<"), "/A <<.*?>>", "/Held 7 0 R")));
        pdf.RemovePage(0);
        Equal("", Recipients(pdf.ToArray()));
    }

    /// <summary>A tree of any depth ends the walk, and nothing beneath 100 levels stays.</summary>
    [Fact]
    public static void PartsNestedTooDeepGo()
    {
        var objects = new List<string> { "<</Type /Catalog /Pages 2 0 R /DPartRoot <</Type /DPartRoot /DPartRootNode 5 0 R>>>>", "<</Type /Pages /Count 2 /Kids [3 0 R 4 0 R]>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 9 9]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 9 9] /DPart 20005 0 R>>" };
        for (int i = 5; i < 20_005; i++) objects.Add($"<</Type /DPart /Parent {Math.Max(5, i - 1)} 0 R /DParts [[{i + 1} 0 R]]>>");
        objects.Add("<</Type /DPart /Parent 20004 0 R /Start 4 0 R /DPM <</To (FOR1)>>>>");
        var pdf = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
        pdf.RemovePage(0);
        Equal("", Recipients(pdf.ToArray()));
    }
}

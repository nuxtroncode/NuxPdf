using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-87. Nothing that belonged only to a removed page is in the saved file, whatever in the file leads to
/// it, and the smaller points of that ticket.
/// </summary>
public static partial class OutlineTests
{
    private const int GeneratedPages = 4;
    private const string OwnerPassword = "owner-87", UserPassword = "user-87";

    /// <summary>How a bookmark of a generated file leads to a page: by the page, by a name, by a string, or by an action that holds one of those.</summary>
    private static string Way(int way, int page) => (way % 5) switch
    {
        0 => $"/Dest [{3 + page} 0 R /Fit]",
        1 => $"/Dest /n{page}",
        2 => $"/Dest (s{page})",
        3 => $"/A <</S /GoTo /D [{3 + page} 0 R /XYZ 0 700 0]>>",
        _ => $"/A <</S /GoTo /D (s{page})>>",
    };

    /// <summary>
    /// A file of four pages in which everything that belongs to page i has text that ends in "p{i}.": its
    /// content, an entry of its own, a note on it, the titles of the bookmarks that lead to it. The bookmarks
    /// are nested three deep, and lead to their pages in each way of <see cref="Way"/>. For each page there are
    /// eight more bookmarks that are in no list a viewer shows, each held by something else in the file. The
    /// second value says which page holds a text, for those that go when their holder goes.
    /// </summary>
    private static (byte[] File, List<(string Text, int Page, int? Holder)> Texts) Generated()
    {
        const int n = GeneratedPages;
        var objects = new List<string?> { null, null };
        var texts = new List<(string, int, int?)>();
        int Reserve() { objects.Add(null); return objects.Count; }
        int Put(string body) { objects.Add(body); return objects.Count; }
        string Text(string what, int page, int? holder = null) { texts.Add(($"{what}-p{page}.", page, holder)); return $"{what}-p{page}."; }
        for (int i = 0; i < n; i++) Reserve();

        var catalog = new StringBuilder("<</Type /Catalog /Pages 2 0 R");
        var info = new StringBuilder("<</XMine (by hand)");
        var ofPage = Enumerable.Range(0, n).Select(_ => new StringBuilder()).ToArray();
        var notes = Enumerable.Range(0, n).Select(_ => new StringBuilder()).ToArray();
        var ofFirstLevel = Enumerable.Range(0, n).Select(_ => "").ToArray();

        // The eight that no list shows.
        for (int i = 0; i < n; i++)
        {
            string Bookmark(int k, int? holder, string more = "") => $"<</Title ({Text("X" + k, i, holder)}) {Way(i + k, i)} {more}>>";
            catalog.Append($" /XKeep{i} {Put(Bookmark(0, null))} 0 R");
            int list = Reserve(), beneath = Put(Bookmark(1, (i + 1) % n, $"/Parent {list} 0 R"));
            objects[list - 1] = $"<</First {beneath} 0 R /Last {beneath} 0 R /Count 1>>";
            ofFirstLevel[(i + 1) % n] = $" /XTree {list} 0 R";
            int held = Put(Bookmark(2, (i + 2) % n));
            notes[(i + 2) % n].Append($" /A <</S /URI /URI (http://example.com/) /Next <</S /Named /N /NextPage /First {held} 0 R /Last {held} 0 R>>>>");
            ofPage[(i + 1) % n].Append($" /XList [{Put(Bookmark(3, (i + 1) % n))} 0 R]");
            catalog.Append($" /XUp{i} {Put($"<</XNote (a note) /Parent {Put(Bookmark(4, null))} 0 R>>")} 0 R");
            info.Append($" /XInfo{i} {Put(Bookmark(5, null))} 0 R");
            // A stream is content, whatever its dictionary has, and stays whole: its title is not looked for with the others.
            catalog.Append($" /XStream{i} {Put(RawPdf.Stream($"/Title (STREAM-{i}.) {Way(i + 6, i)}", Encoding.ASCII.GetBytes("data")))} 0 R");
            catalog.Append($" /XSix{i} [{Put(Bookmark(6, null, "/Type /OutlineItem /C [1 0 0] /F 2"))} 0 R]");
            int heading = Reserve(), only = Put($"<</Title ({Text("X7c", i)}) /Parent {heading} 0 R {Way(i + 7, i)}>>");
            objects[heading - 1] = $"<</Title ({Text("X7", i)}) /First {only} 0 R /Last {only} 0 R /Count 1>>";
            catalog.Append($" /XHead{i} {heading} 0 R");
        }

        // The bookmarks a viewer shows: for each page one at the top, one beneath it and one beneath that.
        int root = Reserve();
        int[] first = new int[n], second = new int[n], third = new int[n];
        for (int i = 0; i < n; i++) (first[i], second[i], third[i]) = (Reserve(), Reserve(), Reserve());
        for (int i = 0; i < n; i++)
        {
            string Title(int level) => $"/Title ({Text("T" + level + "-" + i, (i + level - 1) % n)}) {Way(i + level, (i + level - 1) % n)}";
            objects[first[i] - 1] = $"<<{Title(1)} /Parent {root} 0 R{(i > 0 ? $" /Prev {first[i - 1]} 0 R" : "")}{(i + 1 < n ? $" /Next {first[i + 1]} 0 R" : "")} /First {second[i]} 0 R /Last {second[i]} 0 R /Count 2{ofFirstLevel[i]}>>";
            objects[second[i] - 1] = $"<<{Title(2)} /Parent {first[i]} 0 R /First {third[i]} 0 R /Last {third[i]} 0 R /Count 1>>";
            objects[third[i] - 1] = $"<<{Title(3)} /Parent {second[i]} 0 R>>";
        }
        objects[root - 1] = $"<</Type /Outlines /First {first[0]} 0 R /Last {first[n - 1]} 0 R /Count {3 * n}>>";

        for (int i = 0; i < n; i++)
        {
            int content = Put(RawPdf.Stream("", Encoding.ASCII.GetBytes($"BT ({Text("CONTENT", i)}) Tj ET")));
            int note = Put($"<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents ({Text("NOTE", i)}){notes[i]}>>");
            objects[2 + i] = $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources <<>> /Mine ({Text("MINE", i)}) /Contents {content} 0 R /Annots [{note} 0 R]{ofPage[i]}>>";
        }
        string Each(Func<int, string> of) => string.Join(" ", Enumerable.Range(0, n).Select(of));
        objects[0] = catalog.Append($" /Outlines {root} 0 R /Dests <<{Each(i => $"/n{i} [{3 + i} 0 R /Fit]")}>> /Names <</Dests <</Names [{Each(i => $"(s{i}) [{3 + i} 0 R /Fit]")}]>>>>>>").ToString();
        objects[1] = $"<</Type /Pages /Kids [{Each(i => $"{3 + i} 0 R")}] /Count {n}>>";
        return (RawPdf.Build($"/Root 1 0 R /Info {Put(info.Append(">>").ToString())} 0 R", objects.ToArray()!), texts);
    }

    /// <summary>The bookmarks a viewer shows of the generated file once pages are removed, as <see cref="Shown"/> writes them: those beneath a bookmark that went are in its place.</summary>
    private static string GeneratedTree(HashSet<int> removed)
    {
        const int n = GeneratedPages;
        string Node(int level, int i)
        {
            int page = (i + level - 1) % n;
            string below = level < 3 ? Node(level + 1, i) : "";
            if (removed.Contains(page)) return below;
            bool named = ((i + level) % 5) is 1 or 2 or 4;
            return $"T{level}-{i}-p{page}." + (named ? "" : "@" + (1 + Enumerable.Range(0, page).Count(before => !removed.Contains(before)))) + (below == "" ? "" : "[" + below + "]");
        }
        return string.Join(", ", Enumerable.Range(0, n).Select(i => Node(1, i)).Where(text => text != ""));
    }

    public static TheoryData<string, int> PagesToRemoveAndWaysToSave()
    {
        var data = new TheoryData<string, int>();
        // Every set of pages but none and all: each page alone, the first, the last, pages next to each other and apart.
        foreach (string how in new[] { "in the clear", "with its objects in streams", "protected", "protected, with its objects in streams", "with the protection its file had" })
            for (int set = 1; set < (1 << GeneratedPages) - 1; set++) data.Add(how, set);
        return data;
    }

    [Theory]
    [MemberData(nameof(PagesToRemoveAndWaysToSave))]
    public static void NothingThatBelongedOnlyToARemovedPageIsSavedAndNothingOfAPageThatStaysIsLost(string how, int set)
    {
        var (file, texts) = Generated();
        var removed = Enumerable.Range(0, GeneratedPages).Where(page => (set & (1 << page)) != 0).ToHashSet();
        bool isProtected = how != "in the clear" && how != "with its objects in streams";
        var withOwner = new PdfOpenOptions { Password = OwnerPassword };

        byte[] Save(bool clear)
        {
            PdfDocument doc;
            if (how == "with the protection its file had")
            {
                var made = PdfDocument.Open(file);
                made.Security.Encrypt(UserPassword, OwnerPassword);
                doc = PdfDocument.Open(made.ToArray(), withOwner);
            }
            else doc = PdfDocument.Open(file);
            // Every other set has its bookmarks read before the pages go.
            if (set % 2 == 0) _ = doc.Outline.Items.Count;
            foreach (int page in removed.OrderByDescending(page => page)) doc.RemovePage(page);
            if (clear) doc.Security.RemoveEncryption();
            else if (how.StartsWith("protected")) doc.Security.Encrypt(UserPassword, OwnerPassword);
            doc.CompressObjects = !clear && how.Contains("streams");
            return clear ? doc.ToArray() : TestOutput.Record(doc.ToArray(), isProtected ? OwnerPassword : null);
        }

        byte[] saved = Save(clear: false);
        // What a protected file holds is no packed data until it is read with the password: its bytes are looked at as they are.
        string all = isProtected ? Encoding.Latin1.GetString(saved) : WithItsStreamsUnpacked(saved);
        if (isProtected)
        {
            Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(saved));
            True(texts.All(text => !all.Contains(text.Text)), "a protected file shows none of its text");
            // The file is read with its password and written in the clear, which gives all that can be reached in
            // it. That it has no object besides is told by their number: that of the same document saved in the
            // clear. What says how the file is protected is written into the trailer, and is no object.
            var opened = PdfDocument.Open(saved, withOwner);
            opened.Security.RemoveEncryption();
            all = PageTests.SavedInTheClear(opened);
            // A string of a protected file may be written in hexadecimal: each is added as the text it says.
            all += string.Concat(Regex.Matches(all, @"<((?:[0-9A-Fa-f]{2})+)>").Select(hex => "\n" + Encoding.Latin1.GetString(Convert.FromHexString(hex.Groups[1].Value))));
            if (!how.Contains("streams")) Equal(Objects(Save(clear: true)), Objects(saved), "the objects of the protected file:");
        }
        static int Objects(byte[] pdf) => int.Parse(Regex.Matches(Encoding.Latin1.GetString(pdf), @"/Size (\d+)")[^1].Groups[1].Value);

        string when = $" (pages removed: {string.Join(", ", removed.Select(page => page + 1))}; saved {how})";
        foreach (var (text, page, holder) in texts)
        {
            if (removed.Contains(page)) True(!all.Contains(text), $"'{text}' belonged to a removed page and is saved" + when);
            else if (holder is null || !removed.Contains(holder.Value)) True(all.Contains(text), $"'{text}' belongs to a page that stays and is lost" + when);
        }
        foreach (int page in removed) True(!all.Contains($"-p{page}."), $"something of page {page + 1} is saved" + when);
        for (int i = 0; i < GeneratedPages; i++) True(all.Contains($"STREAM-{i}."), $"stream {i}, which has a title and a target, is lost" + when);

        var back = PdfDocument.Open(saved, new PdfOpenOptions { Strict = true, Password = isProtected ? OwnerPassword : "" });
        Equal(GeneratedPages - removed.Count, back.Pages.Count, "pages:");
        Equal(GeneratedTree(removed), Shown(back.Outline.Items), "the bookmarks that are shown" + when + ":");
        // In the clear, the reader that is written here follows every link of the bookmarks by the rules.
        if (how == "in the clear") Equal(GeneratedTree(removed), new Saved(saved).Tree, "the bookmarks as another reader finds them" + when + ":");
    }

    [Fact]
    public static void TheGeneratedFileHasEveryTextItIsSearchedForAndKeepsThemAllWhenNoPageIsRemoved()
    {
        var (file, texts) = Generated();
        Equal(GeneratedPages * 15, texts.Select(text => text.Text).Distinct().Count(), "texts to look for:");
        string before = WithItsStreamsUnpacked(file), after = WithItsStreamsUnpacked(TestOutput.Record(PdfDocument.Open(file).ToArray()));
        foreach (var (text, _, _) in texts) True(before.Contains(text) && after.Contains(text), $"'{text}' is in the file, and in what is saved of it");
        Equal(GeneratedTree(new HashSet<int>()), Shown(PdfDocument.Open(file, Strict).Outline.Items));
    }

    // ---- the smaller points ---------------------------------------------------------------------------------

    [Fact]
    public static void ADocumentTakesAsManyBookmarksAsAreReadFromAFileAndRefusesOneMore()
    {
        const string message = "A document can have 5 bookmarks, and this would make more. No more than that are read from a file: the rest would be left out when the saved file is opened.";
        var doc = new PdfDocument();
        var page = doc.AddPage();
        doc.OutlineLimit = 5;
        var a = doc.Outline.Add("A", page);
        var b = a.Add("B", page);
        b.Add("C", page);
        doc.Outline.Add("D", page);
        var e = doc.Outline.Add("E", page);

        void Refused(Action add) => Assert.Equal(message, Assert.Throws<InvalidOperationException>(add).Message);
        var more = new PdfOutlineItem("F", page);
        Refused(() => doc.Outline.Add("F", page));
        Refused(() => b.Add("F", page));
        Refused(() => doc.Outline.Items.Insert(0, more));
        Refused(() => e.Children.Add(more));
        Equal("A@1[B@1[C@1]], D@1, E@1", Shown(doc.Outline.Items), "a refused call changes nothing:");
        // A bookmark that was refused is in no list, and can still be put where there is room.
        doc.Outline.Items[2] = more;
        Equal("A@1[B@1[C@1]], D@1, F@1", Shown(doc.Outline.Items), "one bookmark in place of another is no more than before:");

        // The bookmarks beneath one count with it, when it is added and when it is taken out. Outside a document they are not counted.
        var three = new PdfOutlineItem("G", page);
        three.Add("H", page).Add("I", page);
        Refused(() => doc.Outline.Items[2] = three);
        doc.Outline.Items.Remove(a);
        doc.Outline.Items.Add(three);
        Refused(() => doc.Outline.Add("J", page));
        doc.Outline.Items.Clear();
        doc.Outline.Items.Add(a);
        a.Add("K", page);
        a.Add("L", page);
        Refused(() => a.Add("M", page));
        Equal("A@1[B@1[C@1], K@1, L@1]", Shown(RoundTrip(doc).Outline.Items));

        // A file that has as many as are read takes no more, and takes one when a page with its bookmark went.
        var full = PdfDocument.Open(Flat(5));
        full.OutlineLimit = 5;
        Refused(() => full.Outline.Add("One more", full.Pages[0]));
        full.Outline.Items.RemoveAt(4);
        full.Outline.Add("In its place", full.Pages[0]);
        Refused(() => full.Outline.Add("One more", full.Pages[0]));
        full.RemovePage(1);
        full.ToArray();
        Equal(3, full.Outline.Items.Count, "bookmarks once the second page went with its two:");
        full.Outline.Add("One", full.Pages[0]);
        full.Outline.Add("Two", full.Pages[0]);
        Refused(() => full.Outline.Add("Three", full.Pages[0]));

        // With the number a document has, the message names it.
        var real = new PdfDocument();
        real.Outline.Total = 1_000_000;
        Assert.StartsWith("A document can have 1,000,000 bookmarks, and this would make more.", Assert.Throws<InvalidOperationException>(() => real.Outline.Add("One more", real.AddPage())).Message);
    }

    [Fact]
    public static void ABookmarkThatSaysItIsABookmarkIsReadAsItIsInStrictModeToo()
    {
        // Until NUXPDF-87 any /Type made a bookmark a copy with a warning, which strict mode refuses. A /Type that
        // names a bookmark, or a list of them, says nothing else than what the bookmark is.
        var doc = Read(File(Top(new B("One", "/Type /OutlineItem " + To(1)), new B("Two", "/Type /Outlines " + To(2)))), "One@1, Two@2");
        var saved = new Saved(doc);
        Equal("<</Title(One)/Parent R/Next R/Type/OutlineItem/Dest[R/Fit]>>", saved.Written[1], "the bookmark is saved as it was:");
        Equal("<</Title(Two)/Parent R/Prev R/Type/Outlines/Dest[R/Fit]>>", saved.Written[2]);
        // Another /Type says it is another kind of object, as before, and what is no name says nothing that can be gone by.
        Read(File(Top(new B("One", "/Type /Font " + To(1)), new B("Two", "/Type (OutlineItem) " + To(2)))), "One@1, Two@2", SomethingElse(2, 7));
        // A bookmark that is read into a copy for another reason, here that it says it is beneath the catalog, keeps such a /Type.
        saved = new Saved(Read(File(Top(new B("One", "/Type /OutlineItem " + To(1)).With("Parent", "1 0 R"))), "One@1", Links(1, 7)));
        Equal("<</Title(One)/Parent R/Type/OutlineItem/Dest[R/Fit]>>", saved.Written[1]);
    }

    [Theory]
    [InlineData("the catalog itself")]
    [InlineData("a page")]
    [InlineData("the document information")]
    public static void WhatADamagedFileNamesAsItsBookmarksAndIsNoneKeepsItsEntriesWhenTheFileIsSaved(string what)
    {
        // Until NUXPDF-87 saving took /First and /Last out of what the catalog named: out of a page, out of the
        // document information, out of the catalog. Only /Outlines of the catalog is wrong, and only it goes.
        string catalog = what == "the catalog itself" ? "/Outlines 1 0 R /First 6 0 R /Last 6 0 R" : what == "a page" ? "/Outlines 5 0 R" : "/Outlines 7 0 R";
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 7 0 R", $"<</Type /Catalog /Pages 2 0 R {catalog}>>", "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Mine (PAGE-TWO)>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Mine (third) /First 6 0 R /Last 6 0 R>>", $"<</Title (SECRET) {To(2)}>>", "<</XMine (by hand) /First 6 0 R /Last 6 0 R>>");
        string holder = what == "the catalog itself" ? "/Type /Catalog" : what == "a page" ? "(third)" : "(by hand)";

        var doc = PdfDocument.Open(file);
        var saved = new Saved(doc);
        Equal(1, doc.Warnings.Count(w => w.Kind == PdfWarningKind.OutlineItemSkipped && w.Message.EndsWith("The document was opened without bookmarks, and /Outlines is left out when it is saved.")), "the warning, which says what is done:");
        True(!saved.Text.Contains("/Outlines"), "/Outlines is left out");
        True(Regex.IsMatch(saved.Of(saved.Number(holder)), @"/First \d+ 0 R\s*/Last \d+ 0 R"), $"{what} has its /First and /Last as the file had them");
        True(saved.Text.Contains("(SECRET)"), "and what they lead to is saved, as the rest of the file is");
        Equal(3, PdfDocument.Open(Encoding.Latin1.GetBytes(saved.Text), Strict).Pages.Count);

        // With its page removed, the title that those entries lead to goes, and the entries with it.
        foreach (bool readFirst in new[] { false, true })
        {
            doc = PdfDocument.Open(file);
            if (readFirst) _ = doc.Outline.Items.Count;
            doc.RemovePage(1);
            saved = new Saved(doc);
            True(!saved.Text.Contains("SECRET") && !saved.Text.Contains("PAGE-TWO"), $"the title of the removed page is saved (bookmarks read first: {readFirst})");
            True(!saved.Of(saved.Number(holder)).Contains("/First") && saved.Text.Contains("(third)") && saved.Text.Contains("(by hand)"), "the holder is saved without what led to the title");
        }
    }

    [Fact]
    public static void ABookmarkThatIsNotShownAndIsBehindOneThatWentIsLinkedInItsPlace()
    {
        // The third page is listed as a bookmark and names a heading as the one after it, so the heading and its
        // list are not shown. The list has five bookmarks: the second and the third lead to the page that is
        // removed, the others to pages that stay. Each end of the list, and each neighbour, is linked past those
        // that went, so the list can be gone through from either end as before.
        string Item(int number, string title, int page) =>
            $"<</Title ({title}) /Parent 8 0 R {To(page)}{(number > 9 ? $" /Prev {number - 1} 0 R" : "")}{(number < 13 ? $" /Next {number + 1} 0 R" : "")}>>";
        foreach (string ends in new[] { "/First 9 0 R /Last 13 0 R", "/First 10 0 R /Last 11 0 R" })
        {
            var doc = PdfDocument.Open(WithASecondPageToLookFor("/Outlines 6 0 R", "/Next 8 0 R",
                "<</Type /Outlines /First 7 0 R /Count 3>>", $"<</Title (A) /Parent 6 0 R {To(1)} /Next 5 0 R>>", $"<</Title (Heading) /Parent 6 0 R /Prev 5 0 R {ends} /Count 5>>",
                Item(9, "Stays one", 1), Item(10, "SECRET one", 2), Item(11, "SECRET two", 2), Item(12, "Stays two", 3), Item(13, "Stays three", 1)));
            doc.RemovePage(1);
            var saved = new Saved(doc);
            True(!saved.Text.Contains("SECRET") && !saved.Text.Contains("PAGE-TWO"), "nothing of the removed page is saved");
            int heading = saved.Number("(Heading)"), one = saved.Number("(Stays one)"), two = saved.Number("(Stays two)"), three = saved.Number("(Stays three)");
            bool whole = ends.StartsWith("/First 9");
            // Where the heading named the bookmarks that went as its ends, it names the ones that stay next to them.
            Equal((whole ? one : two, whole ? three : one), (saved.Ref(heading, "First"), saved.Ref(heading, "Last")), $"the ends of the list ({ends}):");
            Equal((0, two, one, three, two, 0), (saved.Ref(one, "Prev"), saved.Ref(one, "Next"), saved.Ref(two, "Prev"), saved.Ref(two, "Next"), saved.Ref(three, "Prev"), saved.Ref(three, "Next")), "the links of the three that stay:");
            Equal(2, PdfDocument.Open(Encoding.Latin1.GetBytes(saved.Text), Strict).Pages.Count);
        }

        // Behind the one that stays the list goes round in a circle of two that went: there is none to link, and the save ends.
        var circle = PdfDocument.Open(WithASecondPageToLookFor("/Outlines 6 0 R", "/Next 8 0 R",
            "<</Type /Outlines /First 7 0 R /Count 3>>", $"<</Title (A) /Parent 6 0 R {To(1)} /Next 5 0 R>>", $"<</Title (Stays) /Parent 6 0 R {To(1)} /Next 9 0 R>>",
            $"<</Title (SECRET one) {To(2)} /Next 10 0 R>>", $"<</Title (SECRET two) {To(2)} /Next 9 0 R>>"));
        circle.RemovePage(1);
        Ends(() => Equal("<</Title(Stays)/Parent R/Dest[R/Fit]>>", new Saved(circle).Object("(Stays)"), "the one before the circle, without what led into it:"));
    }

    [Theory]
    [InlineData("/Count 3", "/Count 1")]
    [InlineData("/Count -3", "/Count -1")]
    [InlineData("", "")]
    public static void AListThatSomethingWithoutATitleHoldsKeepsTheBookmarkBetweenTwoThatWent(string count, string counted)
    {
        // The catalog names, under a key of its own, a list that has no title: its first and last bookmark lead
        // to the page that is removed, and the one between them to a page that stays.
        // Beside it is something that has a target there and no title: there is no title to take out, and it stays.
        // So does what has a title and an entry that a bookmark does not have: it may be more than a bookmark.
        var doc = PdfDocument.Open(WithASecondPageToLookFor($"/Outlines 6 0 R /XKeep [8 0 R <<{To(2)} /C [0 0 1]>> <</Title (Whole) {To(2)} /XPay (paid)>>]", "",
            "<</Type /Outlines /First 7 0 R /Last 7 0 R /Count 1>>", $"<</Title (A) /Parent 6 0 R {To(1)}>>", $"<</First 9 0 R /Last 11 0 R {count}>>",
            $"<</Title (SECRET one) /Parent 8 0 R {To(2)} /Next 10 0 R>>", $"<</Title (Between) /Parent 8 0 R {To(3)} /Prev 9 0 R /Next 11 0 R>>", $"<</Title (SECRET two) /Parent 8 0 R {To(2)} /Prev 10 0 R>>"));
        doc.RemovePage(1);
        var saved = new Saved(doc);
        True(!saved.Text.Contains("SECRET") && !saved.Text.Contains("PAGE-TWO"), "nothing of the removed page is saved");
        True(saved.Text.Contains("<</Dest [null /Fit] /C [0 0 1]>> <</Title (Whole) /Dest [null /Fit] /XPay (paid)>>"), "what has no title, and what has more than a bookmark has, stay without their targets");
        int between = saved.Number("(Between)");
        Equal("<</Title(Between)/Parent R/Dest[R/Fit]>>", saved.Object("(Between)"), "the one that stays, without its neighbours:");
        Equal($"<</First {between} 0 R /Last {between} 0 R{(counted == "" ? "" : " " + counted)}>>", saved.Of(saved.Ref(between, "Parent")), "what holds the list, with its ends and its number:");
    }

    /// <summary>
    /// A file of three pages with one of each kind of thing a document has besides bookmarks, 36 of them, each
    /// with the entries of a bookmark added: a title, and a target on the second page. One of them has its title
    /// under the key a bookmark has it under, the others under a key that says nothing.
    /// </summary>
    private static byte[] WithContentThatHasTheEntriesOfABookmark(string titled)
    {
        var o = new List<string>();
        int Reserve() { o.Add(""); return o.Count; }
        int Put(string body) { o.Add(body); return o.Count; }
        string T(string kind) => $"{(kind == titled ? "/Title" : "/Titel")} (V-{kind})";
        string Data(string entries, string data) => RawPdf.Stream(entries, Encoding.ASCII.GetBytes(data));
        const string D = "/Dest [4 0 R /Fit]", A = "/A <</S /GoTo /D [4 0 R /Fit]>>";
        for (int i = 0; i < 5; i++) Reserve();
        int field = Reserve();
        int widget = Put($"<</Type /Annot /Subtype /Widget /Parent {field} 0 R /Rect [0 0 9 9] /P 3 0 R>>");
        o[field - 1] = $"<</FT /Tx /T (parent) {T("field")} {A} /V (PAY-field) /Kids [{widget} 0 R]>>";
        int hidden = Put($"<</FT /Tx /T (hid) {T("hidfield")} {D} /V (PAY-hidfield)>>");
        int form = Put($"<</Fields [{field} 0 R {hidden} 0 R] {T("acroform")} {D} /DA (PAY-acroform)>>");
        int tags = Reserve();
        int tag = Put($"<</Type /StructElem /S /P /P {tags} 0 R /Pg 3 0 R /K 0 /T (x) {T("struct")} {D} /Alt (PAY-struct)>>");
        o[tags - 1] = $"<</Type /StructTreeRoot /K {tag} 0 R /ParentTree <</Nums [0 [{tag} 0 R]]>> {T("structroot")} {A} /XPay (PAY-structroot)>>";
        int layer = Put($"<</Type /OCG /Name (PAY-ocg) {T("ocg")} {D}>>");
        int thread = Reserve(), bead = Reserve();
        o[thread - 1] = $"<</Type /Thread /I <<{T("threadinfo")} /Author (PAY-threadinfo)>> /F {bead} 0 R {T("thread")} {D} /XPay (PAY-thread)>>";
        o[bead - 1] = $"<</Type /Bead /T {thread} 0 R /N {bead} 0 R /V {bead} 0 R /P 3 0 R /R [0 0 9 9] {T("bead")} {A} /XPay (PAY-bead)>>";
        int embedded = Put(Data($"/Type /EmbeddedFile {T("efstream")} {D}", "PAY-efstream"));
        int file = Put($"<</Type /Filespec /F (a.txt) /EF <</F {embedded} 0 R>> {T("filespec")} {D} /Desc (PAY-filespec) /CI <<{T("ci")} {A} /X (PAY-ci)>>>>");
        int font = Put($"<</Type /Font /Subtype /Type1 /BaseFont /Helvetica {T("font")} {D} /XPay (PAY-font)>>");
        int content = Put(Data($"{T("content")} {A}", "/P <</MCID 0>> BDC BT /F1 9 Tf (PAY-content) Tj ET EMC"));
        int image = Put(Data($"/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8 {T("image")} {D} /XPay (PAY-image)", "I"));
        int drawn = Put(Data($"/Type /XObject /Subtype /Form /BBox [0 0 9 9] {T("formx")} {A}", "BT (PAY-formx) Tj ET"));
        int xmp = Put(Data($"/Type /Metadata /Subtype /XML {T("xmp")} {D}", "<x:xmpmeta xmlns:x='adobe:ns:meta/'>PAY-xmp</x:xmpmeta>"));
        int look = Put(Data($"/Type /XObject /Subtype /Form /BBox [0 0 9 9] {T("ap")} {A}", "BT (PAY-ap) Tj ET"));
        int note = Reserve();
        int popup = Put($"<</Type /Annot /Subtype /Popup /Parent {note} 0 R /Rect [0 0 9 9] {T("popup")} {D} /Contents (PAY-popup)>>");
        o[note - 1] = $"<</Type /Annot /Subtype /Text /Rect [0 0 9 9] {T("annot")} {D} /Contents (PAY-annot) /Popup {popup} 0 R /AP <</N {look} 0 R>>>>";
        int link = Put($"<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /Contents (PAY-link) /A <</S /GoTo /D [5 0 R /Fit] {T("linkact")}>>>>");
        int beneath = Put($"<<{D} /Data (PAY-headkid)>>");
        int heading = Put($"<<{T("headlike")} /Data (PAY-headlike) /First {beneath} 0 R /Last {beneath} 0 R>>");
        int after = Put($"<<{A} /Data (PAY-nextkid)>>");
        int before = Put($"<<{T("nextlike")} /Data (PAY-nextlike) /Next {after} 0 R>>");
        int script = Put($"<</S /JavaScript /JS (PAY-js) {T("js")} {D}>>");
        int state = Put($"<</Type /ExtGState /LW 2 {T("gstate")} {D} /XPay (PAY-gstate)>>");
        int info = Put($"<<{T("info")} {D} /Author (PAY-info)>>");
        int resources = Put($"<</Font <</F1 {font} 0 R>> /XObject <</Im {image} 0 R /Fx {drawn} 0 R>> /Properties <</oc1 {layer} 0 R>> /ExtGState <</G {state} 0 R>> {T("resources")} {D} /XPay (PAY-resources)>>");
        o[0] = $"<</Type /Catalog /Pages 2 0 R /AcroForm {form} 0 R /StructTreeRoot {tags} 0 R /OCProperties <</OCGs [{layer} 0 R] /D <</Order [{layer} 0 R]>> {T("ocprops")} {D} /XPay (PAY-ocprops)>> /Threads [{thread} 0 R]" +
            $" /Names <</EmbeddedFiles <</Names [(a.txt) {file} 0 R]>> /JavaScript <</Names [(j) {script} 0 R]>> {T("names")} {D} /XPay (PAY-names)>>" +
            $" /PageLabels <</Nums [0 <</S /D /P (PAY-pagelabel) {T("pagelabel")} {D}>>]>>" +
            $" /PieceInfo <</App <</LastModified (D:20200101000000) /Private <<{T("private")} {D}>> /Data (PAY-private)>>>>" +
            $" /Metadata {xmp} 0 R /XHead {heading} 0 R /XNext {before} 0 R /Dests <</nd <</D [4 0 R /Fit] {T("nameddest")}>>>>" +
            $" /ViewerPreferences <<{T("viewerprefs")} {D} /DisplayDocTitle true /XPay (PAY-viewerprefs)>> /MarkInfo <</Marked true {T("markinfo")} {A} /XPay (PAY-markinfo)>>>>";
        o[1] = $"<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3 {T("pages")} {D} /XPay (PAY-pages)>>";
        o[2] = $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /StructParents 0 /Resources {resources} 0 R /Contents {content} 0 R /Annots [{widget} 0 R {note} 0 R {link} 0 R] /B [{bead} 0 R]>>";
        o[3] = $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {Put(Data("", "BT (PAGE-TWO) Tj ET"))} 0 R>>";
        o[4] = $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {Put(Data("", "BT (PAGE-THREE) Tj ET"))} 0 R>>";
        return RawPdf.Build($"/Root 1 0 R /Info {info} 0 R {T("trailer")} {D} /XPay (PAY-trailer)", o.ToArray());
    }

    [Fact]
    public static void WhatCouldBeContentStaysWholeWhenItHasATitleAndATargetOnARemovedPage()
    {
        string every = Encoding.Latin1.GetString(WithContentThatHasTheEntriesOfABookmark(""));
        var kinds = Regex.Matches(every, @"/Titel \(V-([a-z]+)\)").Select(match => match.Groups[1].Value).ToList();
        var marks = Regex.Matches(every, "(V|PAY)-[a-z]+").Select(match => match.Value).Distinct().OrderBy(mark => mark, StringComparer.Ordinal).ToList();
        Equal((36, 73), (kinds.Distinct().Count(), marks.Count), "kinds, and texts to look for:");
        // What is not saved of this file whichever kind has the title, as it was not before bookmarks were looked
        // for outside their lists: the named destination to the removed page, and what a list of pages and the
        // trailer have that is not theirs. Everything else stays, the title among it.
        const string never = "PAY-pages PAY-trailer V-nameddest V-pages V-trailer";
        var wrong = new List<string>();
        foreach (string kind in kinds)
        {
            var doc = PdfDocument.Open(WithContentThatHasTheEntriesOfABookmark(kind));
            doc.RemovePage(1);
            byte[] saved = doc.ToArray();
            string all = WithItsStreamsUnpacked(saved), missing = string.Join(" ", marks.Where(mark => !all.Contains(mark)));
            if (missing != never) wrong.Add($"{kind}: not saved: {missing}");
            if (all.Contains("PAGE-TWO") || !all.Contains("PAGE-THREE") || PdfDocument.Open(saved).Pages.Count != 2) wrong.Add($"{kind}: the pages");
            if (PdfDocument.Open(saved).Warnings.Count != PdfDocument.Open(WithContentThatHasTheEntriesOfABookmark(kind)).Warnings.Count) wrong.Add($"{kind}: the warnings");
        }
        Equal("", string.Join("; ", wrong));
    }

    [Fact]
    public static void ABookmarkThatIsShownAndStaysIsNotCutAsAHeadingOfWhatWentInTheFile()
    {
        // The heading is shown, and so is the one bookmark the file has beneath it, which leads to the page that
        // is removed and has beneath it a bookmark of a page that stays. That one moves up into the heading. The
        // third page, listed as a bookmark, names the heading too. Until NUXPDF-87 the heading was then judged
        // once more by what the file has of it, a list of only what went, and was cut with the bookmark that
        // had just moved into it.
        var doc = PdfDocument.Open(WithASecondPageToLookFor("/Outlines 6 0 R", "/Next 7 0 R",
            "<</Type /Outlines /First 7 0 R /Last 5 0 R /Count 3>>", "<</Title (Heading) /Parent 6 0 R /First 8 0 R /Last 8 0 R /Count 2 /Next 5 0 R>>",
            $"<</Title (SECRET) /Parent 7 0 R {To(2)} /First 9 0 R /Last 9 0 R /Count 1>>", $"<</Title (Kept) /Parent 8 0 R {To(1)}>>"));
        doc.RemovePage(1);
        var saved = new Saved(doc);
        Equal("Heading[Kept@1]", saved.Tree);
        Assert.DoesNotContain("SECRET", saved.Text);

        // The same for the list at the top: the third page names the root of the bookmarks as the one after it.
        doc = PdfDocument.Open(WithASecondPageToLookFor("/Outlines 6 0 R", "/Next 6 0 R",
            "<</Type /Outlines /First 7 0 R /Last 5 0 R /Count 2>>", $"<</Title (SECRET) /Parent 6 0 R {To(2)} /First 8 0 R /Last 8 0 R /Count 1 /Next 5 0 R>>", $"<</Title (Kept) /Parent 7 0 R {To(1)}>>"));
        doc.RemovePage(1);
        saved = new Saved(doc);
        Equal("Kept@1", saved.Tree);
        Assert.DoesNotContain("SECRET", saved.Text);
    }

    /// <summary>
    /// NUXPDF-119, point 2. A damaged file can list a bookmark among the annotations of a page. When that page is removed, the
    /// bookmark is no annotation that goes with it: it stays where it leads to a page that stays, and the list says how many it has.
    /// </summary>
    [Theory]
    [InlineData("/Dest [3 0 R /Fit]")]
    [InlineData("/A <</Type /Action /S /GoTo /D [3 0 R /FitH 77]>>")]
    public static void ABookmarkThatARemovedPageListsAsAnAnnotationStaysWithItsCount(string target)
    {
        var doc = PdfDocument.Open(WithASecondPageToLookFor("/Outlines 6 0 R", "/Annots [7 0 R 8 0 R]",
            "<</Type /Outlines /First 7 0 R /Last 7 0 R /Count 2>>", $"<</Title (Stays) /Parent 6 0 R {target} /First 8 0 R /Last 8 0 R /Count 1>>",
            $"<</Title (SECRET) /Parent 7 0 R {To(3)}>>"));
        doc.RemovePage(2);
        var saved = new Saved(doc);
        Equal("Stays@1", saved.Tree);
        Assert.DoesNotContain("SECRET", saved.Text);
        var again = PdfDocument.Open(Encoding.Latin1.GetBytes(saved.Text));
        Equal("", string.Join(' ', again.Warnings.Select(warning => warning.Kind)), "warnings when it is opened again:");
        Equal(1, again.Outline.Items.Count, "bookmarks:");
    }

    /// <summary>
    /// NUXPDF-119, point 2, as the file of the fault hunt had it: the tags of a damaged file name a bookmark as a tag of the
    /// page that is removed. A bookmark that stays is not cut as a tag: the list of bookmarks keeps it, with its count.
    /// </summary>
    [Fact]
    public static void ABookmarkThatTheTagsOfARemovedPageNameStaysWithItsCount()
    {
        var doc = PdfDocument.Open(WithASecondPageToLookFor("/Outlines 6 0 R /StructTreeRoot 9 0 R /MarkInfo <</Marked true>>", "/StructParents 0",
            "<</Type /Outlines /First 7 0 R /Last 7 0 R /Count 2>>", $"<</Title (Stays) /Parent 6 0 R {To(1)} /First 8 0 R /Last 8 0 R /Count 1>>",
            $"<</Title (SECRET) /Parent 7 0 R {To(3)}>>", "<</Type /StructTreeRoot /K 10 0 R /ParentTree <</Nums [0 [10 0 R]]>>>>",
            "<</Type /StructElem /S /Sect /P 9 0 R /Pg 5 0 R /K [7 0 R 0]>>"));
        doc.RemovePage(2);
        var saved = new Saved(doc);
        Equal("Stays@1", saved.Tree);
        Assert.DoesNotContain("SECRET", saved.Text);
        var again = PdfDocument.Open(Encoding.Latin1.GetBytes(saved.Text));
        Equal("", string.Join(' ', again.Warnings.Select(warning => warning.Kind)), "warnings when it is opened again:");
    }

    [Fact]
    public static void WhatAPageThatStaysShowsOrIsStaysWhateverTitleAndTargetItHas()
    {
        // A note on the third page has a title of its own and a target on the page that is removed, and so have
        // the third page, the catalog and the document information. None of them is a bookmark of that page:
        // each stays, and only what led to the page is cut.
        const string titled = "/Title (STAYS) /Dest [4 0 R /Fit]";
        byte[] file = RawPdf.Build("/Root 1 0 R /Info 7 0 R", $"<</Type /Catalog /Pages 2 0 R /XMine (catalog) {titled}>>", "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Mine (PAGE-TWO)>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Annots [6 0 R] /XMine (page) {titled}>>", $"<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents (a note) {titled}>>",
            $"<</XMine (information) {titled}>>");
        var doc = PdfDocument.Open(file);
        doc.RemovePage(1);
        var saved = new Saved(doc);
        Assert.DoesNotContain("PAGE-TWO", saved.Text);
        Equal(2, saved.Pages.Count, "pages:");
        Equal("<</Type/Annot/Subtype/Text/Rect[0 0 9 9]/Contents(a note)/Title(STAYS)/Dest[null/Fit]>>", saved.Object("(a note)"), "the note:");
        Equal(saved.Number("(a note)"), int.Parse(Regex.Match(saved.Of(saved.Number("(page)")), @"/Annots\s*\[\s*(\d+) 0 R").Groups[1].Value), "the page shows the note:");
        foreach (string holder in new[] { "(catalog)", "(page)", "(information)" })
            True(Regex.IsMatch(saved.Of(saved.Number(holder)), @"/Title \(STAYS\)\s*/Dest \[null /Fit\]"), $"{holder} has its title, and its target without the page");
    }

    [Fact]
    public static void AHundredThousandBookmarksAreSavedWithoutARemovedPageInTimeThatGrowsWithTheirNumber()
    {
        static double Seconds(int count)
        {
            byte[] file = Flat(count);
            double started = ThreadCpu.Seconds();
            var doc = PdfDocument.Open(file);
            doc.RemovePage(1);
            var back = PdfDocument.Open(doc.ToArray(), Strict);
            double seconds = ThreadCpu.Seconds() - started;
            // Bookmark i leads to page 1 + i % 3, so a third of them went.
            Equal(count - (count + 2) / 3, back.Outline.Items.Count);            return seconds;
        }
        double few = Seconds(12_500), many = Seconds(100_000);
        True(many < 60, $"100,000 bookmarks took {many:F1} s");
        InTime(many < 30 * few + 5, $"8 times the bookmarks took {many:F1} s against {few:F1} s: more than 8 times as long, by far");
    }
}

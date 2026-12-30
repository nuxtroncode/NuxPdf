using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

public static class PageTests
{
    [Fact]
    public static void MergeImportsPagesWithoutDraggingTheSourceTree()
    {
        var a = new PdfDocument();
        for (int i = 0; i < 5; i++) a.AddPage().Graphics.DrawString("A" + i, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        var srcBytes = a.ToArray();
        var src = PdfDocument.Open(srcBytes);
        var target = new PdfDocument();
        target.ImportPages(src, 3, 1);
        target.ImportPages(src, 0, 1);
        var outBytes = target.ToArray();
        var back = PdfDocument.Open(outBytes);
        Equal(2, back.Pages.Count);
        True(ContentOf(back.Pages[0]).Contains("(A3)") && ContentOf(back.Pages[1]).Contains("(A0)"), "page order");
        True(outBytes.Length < srcBytes.Length, "only imported pages are written");
        True(ReferenceEquals(back.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values.First().Resolve(),
                             back.Pages[1].Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Values.First().Resolve()), "shared font copied once");
        Throws<ArgumentException>(() => target.ImportPages(target));
    }

    [Fact]
    public static void PageOperations()
    {
        var doc = new PdfDocument();
        for (int i = 0; i < 4; i++) doc.AddPage(new PageSize(100 + i, 200));
        doc.MovePage(3, 0);
        doc.RemovePage(1);
        doc.Pages[0].Rotation = 90;
        doc.Pages[1].AddLink(new PdfRect(10, 10, 50, 20), "https://example.org/a b");
        var back = RoundTrip(doc);
        Equal(3, back.Pages.Count);
        Near(200, back.Pages[0].Width, "a page rotated a quarter turn reports its displayed width"); Near(103, back.Pages[0].Height);
        Near(101, back.Pages[1].Width);
        Equal(90, back.Pages[0].Rotation);
        var link = (PdfDictionary)back.Pages[1].Dictionary.GetArray("Annots")![0];
        Equal("https://example.org/a%20b", link.GetDict("A")!.GetText("URI"));
        Near(170, link.GetArray("Rect")!.Number(1), "link rect is converted to PDF coordinates");
    }

    [Fact]
    public static void ImportedLinksFollowTheirPagesOrAreDropped()
    {
        var source = new PdfDocument();
        for (int i = 0; i < 3; i++) source.AddPage();
        source.Pages[0].AddLink(new PdfRect(10, 10, 50, 20), source.Pages[2]);      // internal link to page 3
        source.Pages[0].AddLink(new PdfRect(10, 40, 50, 20), "https://example.org/");
        var bytes = source.ToArray();

        var all = new PdfDocument();
        all.ImportPages(PdfDocument.Open(bytes));
        var whole = RoundTrip(all);
        var links = whole.Pages[0].Dictionary.GetArray("Annots")!;
        Equal(2, links.Count);
        True(ReferenceEquals(((PdfDictionary)links[0]).GetArray("Dest")![0], whole.Pages[2].Dictionary), "the internal link points at the copied page");

        var one = new PdfDocument();
        one.ImportPages(PdfDocument.Open(bytes), 0, 1);
        var single = RoundTrip(one);
        Equal(1, single.Pages.Count, "the link must not drag the other pages along");
        var kept = single.Pages[0].Dictionary.GetArray("Annots")!;
        Equal(1, kept.Count, "the link to a page that was not copied is removed");
        Equal("URI", ((PdfDictionary)kept[0]).GetDict("A")!.GetName("S"));

        // Two different images drawn in a row must stay different (keyed by image, not by a name or size).
        var imgs = new PdfDocument();
        var g = imgs.AddPage().Graphics;
        g.DrawImage(PdfImage.FromStream(File.OpenRead(Asset("logo.png"))), 0, 0, 50);
        g.DrawImage(PdfImage.FromStream(File.OpenRead(Asset("logo-gray.png"))), 60, 0, 50);
        Equal(2, RoundTrip(imgs).Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Count);
    }

    // ---- from the code review; a test with a KnownDefect trait starts to fail when its ticket is fixed ----

    /// <summary>Two pages. The second holds a text and a link that must not leak; the first links to the second.</summary>
    private static PdfDocument PublicAndConfidentialPages()
    {
        var font = new PdfFont(PdfFontFace.Helvetica, 12);
        var d = new PdfDocument();
        var p1 = d.AddPage(); var p2 = d.AddPage();
        p1.Graphics.DrawString("Public page", font, PdfColor.Black, 50, 50);
        p2.Graphics.DrawString("CONFIDENTIAL-SALARY-TABLE", font, PdfColor.Black, 50, 50);
        p2.AddLink(new PdfRect(10, 10, 50, 20), "https://secret.example/payroll");
        p1.AddLink(new PdfRect(10, 10, 50, 20), p2);
        return d;
    }

    /// <summary>What a reader can reach from the trailer of a saved file: the number of page objects, and every string and decoded stream.</summary>
    internal static (int PageObjects, string Text) Reachable(byte[] pdf)
    {
        int pages = 0;
        var text = new StringBuilder();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        void Walk(PdfObject? o)
        {
            o = o?.Resolve();
            if (o is null || !seen.Add(o)) return;
            switch (o)
            {
                // Both ways a string can hold text, so that one written as UTF-16 cannot hide what is looked for.
                case PdfString s: text.Append(Encoding.Latin1.GetString(s.Bytes)).Append('\n').Append(s.ToText()).Append('\n'); break;
                case PdfArray a: foreach (var item in a.Items) Walk(item); break;
                case PdfStream stream: Walk(stream.Dictionary); text.Append(Encoding.Latin1.GetString(stream.Decode())).Append('\n'); break;
                case PdfDictionary d:
                    if (d.GetName("Type") == "Page") pages++;
                    foreach (var value in d.Entries.Values) Walk(value);
                    break;
            }
        }
        Walk(PdfDocument.Open(pdf).Trailer);
        return (pages, text.ToString());
    }

    [Fact]
    public static void ARemovedPageIsNotInTheSavedFileOfANewDocument()
    {
        var doc = PublicAndConfidentialPages();
        doc.RemovePage(1);
        var (pageObjects, text) = Reachable(doc.ToArray());
        True(text.Contains("(Public page)"), "the page that was kept is intact");

        // Until NUXPDF-23 the link on the first page kept the removed page object, and with it the page's own
        // link, in the file.
        Equal(1, pageObjects);
        Assert.DoesNotContain("secret.example", text);
        Assert.DoesNotContain("CONFIDENTIAL-SALARY-TABLE", text);
    }

    [Fact]
    public static void ARemovedPageIsNotInTheSavedFileOfAnOpenedDocument()
    {
        byte[] original = PublicAndConfidentialPages().ToArray();
        True(Reachable(original).Text.Contains("CONFIDENTIAL-SALARY-TABLE"), "control: the helper finds the text while the page is there");
        var doc = PdfDocument.Open(original);
        doc.RemovePage(1);
        var (pageObjects, text) = Reachable(doc.ToArray());
        True(text.Contains("(Public page)"), "the page that was kept is intact");

        // Until NUXPDF-23 the removed page came along complete: page object, link address and readable text.
        Equal(1, pageObjects);
        Assert.DoesNotContain("secret.example", text);
        Assert.DoesNotContain("CONFIDENTIAL-SALARY-TABLE", text);
    }

    /// <summary>A document as it is, or saved and opened again: what a page was removed from can be either.</summary>
    internal static PdfDocument NewOrOpened(PdfDocument doc, bool opened) => opened ? PdfDocument.Open(doc.ToArray()) : doc;

    /// <summary>The file with nothing compressed, so that every name and string in it can be searched for.</summary>
    internal static string SavedInTheClear(PdfDocument doc)
    {
        doc.CompressObjects = false;
        return Encoding.Latin1.GetString(doc.ToArray());
    }

    /// <summary>How many dictionaries that a reader can reach from the trailer of a saved file fit a description.</summary>
    private static int ReachableWhere(byte[] pdf, Func<PdfDictionary, bool> fits)
    {
        int found = 0;
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<PdfObject>();
        todo.Push(PdfDocument.Open(pdf).Trailer);
        while (todo.Count > 0)
        {
            var next = todo.Pop().Resolve();
            if (!seen.Add(next)) continue;
            if (next is PdfStream stream) todo.Push(stream.Dictionary);
            else if (next is PdfArray array) foreach (var item in array.Items) todo.Push(item);
            else if (next is PdfDictionary dictionary)
            {
                if (fits(dictionary)) found++;
                foreach (var value in dictionary.Entries.Values) todo.Push(value);
            }
        }
        return found;
    }

    private static int LinkAnnotations(byte[] pdf) => ReachableWhere(pdf, d => d.GetName("Subtype") == "Link");

    /// <summary>
    /// The tag tree's lookup from pages and annotations to their tags, after checking that it is complete: every
    /// page with marked content and every tagged annotation has its entry, and there is no other entry.
    /// </summary>
    private static Dictionary<int, PdfObject> TagLookup(PdfDocument doc)
    {
        var nums = doc.Catalog.GetDict("StructTreeRoot")!.GetDict("ParentTree")!.GetArray("Nums")!;
        var parents = new Dictionary<int, PdfObject>();
        for (int i = 0; i < nums.Count; i += 2) parents[(int)nums.Number(i)] = nums[i + 1];
        int used = 0;
        foreach (var page in doc.Pages)
        {
            int marked = System.Text.RegularExpressions.Regex.Matches(ContentOf(page), @"/MCID \d+").Count;
            if (marked > 0)
            {
                True(parents.TryGetValue(page.Dictionary.GetInt("StructParents", -1), out var slots), "a page with marked content has its entry");
                Equal(marked, ((PdfArray)slots!).Count, "every marked-content id has a parent entry");
                True(((PdfArray)slots).Items.All(slot => slot.Resolve() is PdfDictionary), "no parent entry is left dangling");
                used++;
            }
            if (page.Dictionary.GetArray("Annots") is not { } annotations) continue;
            foreach (var item in annotations.Items)
            {
                if (item.Resolve() is not PdfDictionary annotation || !annotation.ContainsKey("StructParent")) continue;
                True(parents.TryGetValue(annotation.GetInt("StructParent", -1), out var tag) && tag is PdfDictionary, "a tagged annotation has its entry");
                used++;
            }
        }
        Equal(used, parents.Count, "the lookup holds nothing of a page that went");
        return parents;
    }

    /// <summary>The types of the tags in the tag tree, in order, after checking that none is left with a hole in it.</summary>
    private static List<string> TagTypes(PdfDocument doc)
    {
        var types = new List<string>();
        void Walk(PdfDictionary element)
        {
            types.Add(element.GetName("S")!);
            foreach (var kid in ((PdfArray)element.Get("K")!).Items)
            {
                True(kid.Resolve() is not PdfNull, "no hole is left where a tag was");
                if (kid.Resolve() is PdfDictionary child && child.GetName("Type") is not ("MCR" or "OBJR")) Walk(child);
            }
        }
        Walk((PdfDictionary)doc.Catalog.GetDict("StructTreeRoot")!.GetArray("K")![0]);
        return types;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void OnlyTheLinksToARemovedPageGo(bool opened)
    {
        var made = new PdfDocument();
        var first = made.AddPage();
        var second = made.AddPage();
        var third = made.AddPage();
        first.AddLink(new PdfRect(10, 10, 50, 20), third);
        first.AddLink(new PdfRect(10, 40, 50, 20), second);
        first.AddLink(new PdfRect(10, 70, 50, 20), "https://example.org/kept");
        second.AddLink(new PdfRect(10, 10, 50, 20), third);
        var doc = NewOrOpened(made, opened);
        doc.RemovePage(2);

        var back = RoundTrip(doc);
        Equal(2, back.Pages.Count);
        var links = back.Pages[0].Dictionary.GetArray("Annots")!;
        Equal(2, links.Count, "the link to the second page and the web link stay");
        var target = links.Select(link => ((PdfDictionary)link.Resolve()).GetArray("Dest")).Single(dest => dest != null)!;
        True(ReferenceEquals(target[0], back.Pages[1].Dictionary), "the link that stays leads to the page that stays");
        True(back.Pages[1].Dictionary.Get("Annots") is null, "a page whose only link went has no empty list left");
        Equal(2, Reachable(back.ToArray()).PageObjects);
    }

    /// <summary>The titles of the bookmarks beneath an entry, in order, with those beneath each in brackets.</summary>
    private static string Bookmarks(PdfDictionary parent)
    {
        var titles = new List<string>();
        PdfDictionary? previous = null;
        for (var item = parent.GetDict("First"); item != null; previous = item, item = item.GetDict("Next"))
        {
            True(ReferenceEquals(item.GetDict("Parent"), parent), "each bookmark knows what it is beneath");
            True(ReferenceEquals(item.GetDict("Prev"), previous), "each bookmark knows the one before it");
            string below = Bookmarks(item);
            titles.Add(item.GetText("Title") + (below.Length > 0 ? "[" + below + "]" : ""));
        }
        True(ReferenceEquals(parent.GetDict("Last"), previous), "the last bookmark is the last one reached");
        return string.Join(", ", titles);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void BookmarksToARemovedPageGoAndThoseBeneathThemMoveUp(bool opened)
    {
        var made = new PdfDocument();
        var first = made.AddPage();
        var second = made.AddPage();
        var third = made.AddPage();
        made.Outline.Add("Public one", first).Add("Public one-a", third);
        made.Outline.Add("SECRET-TITLE", second).Add("SECRET-CHILD", second);
        var heading = made.Outline.Add("SECRET-HEADING", second);
        heading.Add("Public child", third).Add("Public grandchild", first);
        heading.Add("SECRET-SIBLING", second);
        made.Outline.Add("Public three", third).Expanded = false;
        made.Outline.Items[^1].Add("Public three-a", third);
        var doc = NewOrOpened(made, opened);
        if (opened) Equal("Public one[Public one-a], SECRET-TITLE[SECRET-CHILD], SECRET-HEADING[Public child[Public grandchild], SECRET-SIBLING], Public three[Public three-a]",
            Bookmarks(doc.Catalog.GetDict("Outlines")!));
        doc.RemovePage(1);

        string file = SavedInTheClear(doc);
        Assert.DoesNotContain("SECRET", file);
        var outlines = PdfDocument.Open(Encoding.Latin1.GetBytes(file)).Catalog.GetDict("Outlines")!;
        Equal("Public one[Public one-a], Public child[Public grandchild], Public three[Public three-a]", Bookmarks(outlines));
        // One, one-a, child, grandchild and three show; three is closed, so three-a does not.
        Equal(5, outlines.GetInt("Count"));
        Equal(-1, outlines.GetDict("Last")!.GetInt("Count"), "a closed bookmark stays closed");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AHeadingBookmarkGoesWhenAllBeneathItWent(bool opened)
    {
        // A bookmark need not lead anywhere: it can be a heading for the ones beneath it.
        var made = new PdfDocument();
        var kept = made.AddPage();
        var removed = made.AddPage();
        var outlines = new PdfRef(new PdfDictionary { ["Type"] = new PdfName("Outlines") });
        PdfRef Item(string title, PdfPage? page)
        {
            var item = new PdfDictionary { ["Title"] = PdfString.FromText(title) };
            if (page != null) item["Dest"] = page.Destination(0);
            return new PdfRef(item);
        }
        void Beneath(PdfRef parent, params PdfRef[] items)
        {
            for (int i = 0; i < items.Length; i++)
            {
                var item = (PdfDictionary)items[i].Value;
                item["Parent"] = parent;
                if (i > 0) item["Prev"] = items[i - 1];
                if (i + 1 < items.Length) item["Next"] = items[i + 1];
            }
            ((PdfDictionary)parent.Value)["First"] = items[0];
            ((PdfDictionary)parent.Value)["Last"] = items[^1];
        }
        var secretGroup = Item("SECRET-GROUP", null);
        var publicGroup = Item("Public group", null);
        var nested = Item("SECRET-NESTED-GROUP", null);
        Beneath(nested, Item("SECRET-DEEP", removed));
        Beneath(secretGroup, Item("SECRET-CHILD", removed), nested);
        Beneath(publicGroup, Item("Public child", kept), Item("SECRET-OTHER", removed));
        Beneath(outlines, secretGroup, publicGroup, Item("Heading with nothing beneath it", null));
        made.Catalog["Outlines"] = outlines;

        var doc = NewOrOpened(made, opened);
        doc.RemovePage(1);
        string file = SavedInTheClear(doc);
        Assert.DoesNotContain("SECRET", file);
        // A heading that never had anything beneath it says nothing about the removed page, and stays.
        Equal("Public group[Public child], Heading with nothing beneath it",
            Bookmarks(PdfDocument.Open(Encoding.Latin1.GetBytes(file)).Catalog.GetDict("Outlines")!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void EveryBookmarkCanGo(bool opened)
    {
        var made = new PdfDocument();
        made.AddPage();
        made.Outline.Add("SECRET-ONLY", made.AddPage());
        var doc = NewOrOpened(made, opened);
        doc.RemovePage(1);
        string file = SavedInTheClear(doc);
        Assert.DoesNotContain("SECRET", file);
        True(PdfDocument.Open(Encoding.Latin1.GetBytes(file)).Catalog.Get("Outlines") is null, "no empty bookmark list is left");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void NamedDestinationsAndTheOpenActionOfARemovedPageGo(bool opened)
    {
        static PdfString Key(string text) => PdfString.FromText(text);
        var made = new PdfDocument();
        var kept = made.AddPage();
        var removed = made.AddPage();
        // The two places a file keeps destinations by name: a plain dictionary (older files) and a name tree.
        made.Catalog["Dests"] = new PdfDictionary
        {
            ["public-old"] = kept.Destination(0),
            ["SECRET-OLD"] = new PdfDictionary { ["D"] = removed.Destination(0) },
        };
        var mixed = new PdfDictionary
        {
            ["Limits"] = new PdfArray(new PdfObject[] { Key("a-public"), Key("c-SECRET") }),
            ["Names"] = new PdfArray(new PdfObject[] { Key("a-public"), kept.Destination(0), Key("b-public"), kept.Destination(10), Key("c-SECRET"), removed.Destination(0) }),
        };
        var allGone = new PdfDictionary
        {
            ["Limits"] = new PdfArray(new PdfObject[] { Key("d-SECRET"), Key("e-SECRET") }),
            ["Names"] = new PdfArray(new PdfObject[] { Key("d-SECRET"), removed.Destination(0), Key("e-SECRET"), new PdfDictionary { ["D"] = removed.Destination(5) } }),
        };
        made.Catalog["Names"] = new PdfDictionary
        {
            ["Dests"] = new PdfRef(new PdfDictionary { ["Kids"] = new PdfArray(new PdfObject[] { new PdfRef(mixed), new PdfRef(allGone) }) }),
        };
        made.Catalog["OpenAction"] = new PdfDictionary { ["S"] = new PdfName("GoTo"), ["D"] = removed.Destination(0) };
        var doc = NewOrOpened(made, opened);
        doc.RemovePage(1);

        string file = SavedInTheClear(doc);
        Assert.DoesNotContain("SECRET", file);
        var back = PdfDocument.Open(Encoding.Latin1.GetBytes(file));
        Equal(1, Reachable(Encoding.Latin1.GetBytes(file)).PageObjects);
        True(back.Catalog.Get("OpenAction") is null, "the file no longer opens at the removed page");
        Equal("public-old", string.Join(",", back.Catalog.GetDict("Dests")!.Entries.Keys));
        var leaves = back.Catalog.GetDict("Names")!.GetDict("Dests")!.GetArray("Kids")!;
        Equal(1, leaves.Count, "a part of the tree that is left with nothing goes");
        var leaf = (PdfDictionary)leaves[0];
        Equal("a-public,b-public", string.Join(",", leaf.GetArray("Names")!.Items.Where((_, i) => i % 2 == 0).Select(key => ((PdfString)key.Resolve()).ToText())));
        Equal("a-public,b-public", string.Join(",", leaf.GetArray("Limits")!.Items.Select(key => ((PdfString)key.Resolve()).ToText())),
            "the part that is left says which names it holds");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AnOpenActionThatLeadsToAPageThatStaysIsKept(bool opened)
    {
        var made = new PdfDocument();
        var kept = made.AddPage();
        made.AddPage();
        made.Catalog["OpenAction"] = kept.Destination(0);
        var doc = NewOrOpened(made, opened);
        doc.RemovePage(1);
        var back = RoundTrip(doc);
        True(ReferenceEquals(back.Catalog.GetArray("OpenAction")![0], back.Pages[0].Dictionary), "what leads to a page that stays is not touched");
    }

    [Fact]
    public static void FormFieldsOfARemovedPageGoWithTheirValues()
    {
        var cover = new PdfDocument();
        cover.AddPage().Graphics.DrawString("Cover", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        var form = PdfDocument.Open(Asset("form.pdf"));
        form.Form["name"].SetValue("SECRET-FIELD-VALUE");
        byte[] original = PdfDocument.Merge(cover, form).ToArray();
        True(Reachable(original).Text.Contains("SECRET-FIELD-VALUE"), "control: the value is in the file while the page is there");

        var doc = PdfDocument.Open(original);
        True(doc.Pages.Count > 1 && doc.Form.Fields.Count > 0, "control: the form came along with its pages");
        while (doc.Pages.Count > 1) doc.RemovePage(1);
        byte[] saved = doc.ToArray();
        var (pageObjects, text) = Reachable(saved);
        Equal(1, pageObjects);
        True(text.Contains("(Cover)"), "the page that was kept is intact");
        Assert.DoesNotContain("SECRET-FIELD-VALUE", text);
        True(PdfDocument.Open(saved).Form.Fields.Count == 0, "a form whose every field went is no longer there");
        True(doc.Form.Fields.Count == 0, "nor is it there in the document that was saved");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFieldShownOnAPageThatStaysIsKept(bool opened)
    {
        // Form fields cannot be made through the library yet, so this form is put together by hand: one field
        // shown on both pages, one only on the second, and a calculation order that names both.
        var made = new PdfDocument();
        var first = made.AddPage();
        var second = made.AddPage();
        PdfDictionary Widget(PdfPage page) => new() { ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["P"] = page.Ref, ["Rect"] = new PdfArray(10, 10, 110, 30) };
        var onFirst = new PdfRef(Widget(first));
        var onSecond = new PdfRef(Widget(second));
        var shared = new PdfDictionary { ["FT"] = new PdfName("Tx"), ["T"] = PdfString.FromText("shared"), ["V"] = PdfString.FromText("shown on both"), ["Kids"] = new PdfArray(new PdfObject[] { onFirst, onSecond }) };
        var sharedRef = new PdfRef(shared);
        ((PdfDictionary)onFirst.Value)["Parent"] = sharedRef;
        ((PdfDictionary)onSecond.Value)["Parent"] = sharedRef;
        var onlySecond = Widget(second);
        onlySecond["FT"] = new PdfName("Tx");
        onlySecond["T"] = PdfString.FromText("SECRET-FIELD");
        onlySecond["V"] = PdfString.FromText("SECRET-VALUE");
        var onlySecondRef = new PdfRef(onlySecond);
        // A third, whose widget is beneath it and not one with it. That it goes is known only once its widget has.
        var beneath = new PdfRef(Widget(second));
        var grouped = new PdfRef(new PdfDictionary { ["FT"] = new PdfName("Tx"), ["T"] = PdfString.FromText("SECRET-GROUP"), ["V"] = PdfString.FromText("SECRET-GROUP-VALUE"), ["Kids"] = new PdfArray(new PdfObject[] { beneath }) });
        ((PdfDictionary)beneath.Value)["Parent"] = grouped;
        first.Dictionary["Annots"] = new PdfArray(new PdfObject[] { onFirst });
        second.Dictionary["Annots"] = new PdfArray(new PdfObject[] { onSecond, onlySecondRef, beneath });
        made.Catalog["AcroForm"] = new PdfDictionary
        {
            ["Fields"] = new PdfArray(new PdfObject[] { sharedRef, onlySecondRef, grouped }),
            ["CO"] = new PdfArray(new PdfObject[] { grouped, onlySecondRef, sharedRef }),
        };
        var doc = NewOrOpened(made, opened);
        doc.RemovePage(1);

        string file = SavedInTheClear(doc);
        Assert.DoesNotContain("SECRET", file);
        var bytes = Encoding.Latin1.GetBytes(file);
        Equal(1, Reachable(bytes).PageObjects);
        var form = PdfDocument.Open(bytes).Catalog.GetDict("AcroForm")!;
        var field = (PdfDictionary)form.GetArray("Fields")!.Items.Single().Resolve();
        Equal("shown on both", field.GetText("V"));
        Equal(1, field.GetArray("Kids")!.Count, "the field keeps the widget on the page that stays");
        True(form.GetArray("CO")!.Items.Single().Resolve() == field, "the calculation order no longer names the field that went");
    }

    /// <summary>A tagged two-page document. Everything that must not leak is on the second page.</summary>
    private static PdfDocument TaggedPublicAndSecret()
    {
        var flow = new Document { Title = "Tagged", Language = "en" };
        var s = flow.AddSection();
        s.AddHeading("Public heading");
        s.AddParagraph().AddText("Public text with a ").AddLink("link", "https://example.org/public").AddText(".");
        s.AddImage(PdfImage.FromFile(Asset("logo.png")), 50, altText: "Public picture");
        s.AddPageBreak();
        s.AddHeading("SECRET-HEADING");
        s.AddParagraph().AddText("Text with a ").AddLink("link", "https://secret.example/payroll").AddText(".");
        s.AddImage(PdfImage.FromFile(Asset("logo.png")), 50, altText: "SECRET-PICTURE-DESCRIPTION");
        return flow.Render();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TagsOfARemovedPageGo(bool opened)
    {
        string before = SavedInTheClear(TaggedPublicAndSecret());
        True(before.Contains("SECRET-PICTURE-DESCRIPTION") && before.Contains("SECRET-HEADING") && before.Contains("secret.example"),
            "control: the description, the bookmark and the link are in the file while the page is there");

        var doc = NewOrOpened(TaggedPublicAndSecret(), opened);
        Equal(2, doc.Pages.Count);
        doc.RemovePage(1);
        string file = SavedInTheClear(doc);
        Assert.DoesNotContain("SECRET", file);
        Assert.DoesNotContain("secret.example", file);
        True(file.Contains("Public picture") && file.Contains("example.org/public"), "what belongs to the page that stays is still there");

        // What is left is still a consistent tag tree: every marked piece of content on the page has its tag, and
        // every tag has something on the page.
        var back = PdfDocument.Open(Encoding.Latin1.GetBytes(file));
        Equal(1, Reachable(Encoding.Latin1.GetBytes(file)).PageObjects);
        var parents = TagLookup(back);
        var annotations = back.Pages[0].Dictionary.GetArray("Annots")!;
        Equal(1, annotations.Count);
        True(parents[((PdfDictionary)annotations[0]).GetInt("StructParent", -1)] is PdfDictionary { } linkTag && linkTag.GetName("S") == "Link", "the link that stays still has its tag");
        Equal(2, parents.Count, "the lookup holds the page that stays and its link");

        var types = TagTypes(back);
        Equal(1, types.Count(type => type == "Figure"));
        Equal(1, types.Count(type => type == "Link"));
        Equal(1, types.Count(type => type == "H1"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void NoEmptyTagsAreLeftOfATableOnARemovedPage(bool opened)
    {
        // An empty cell has a tag that holds nothing, so nothing says which page it was on. It goes with its row.
        var flow = new Document { Title = "Table", Language = "en" };
        var s = flow.AddSection();
        s.AddParagraph("Public text");
        s.AddPageBreak();
        var table = s.AddTable();
        table.AddColumn();
        table.AddColumn();
        table.AddHeaderRow("SECRET-HEADER", "");
        table.AddRow("SECRET-CELL", "");
        var before = TagTypes(RoundTrip(flow.Render()));
        True(before.Contains("Table") && before.Count(type => type == "TD") == 2, "control: the table and its cells are tagged while the page is there");

        var doc = NewOrOpened(flow.Render(), opened);
        Equal(2, doc.Pages.Count);
        doc.RemovePage(1);
        string file = SavedInTheClear(doc);
        Assert.DoesNotContain("SECRET", file);
        var back = PdfDocument.Open(Encoding.Latin1.GetBytes(file));
        var types = TagTypes(back);
        True(!types.Any(type => type is "Table" or "TR" or "TH" or "TD"), "nothing is left of the table: " + string.Join(" ", types));
        True(types.Contains("P"), "the paragraph on the page that stays keeps its tag");
        TagLookup(back);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AnEmptyCellOnAPageThatStaysKeepsItsTag(bool opened)
    {
        var flow = new Document { Title = "Table", Language = "en" };
        var s = flow.AddSection();
        var table = s.AddTable();
        table.AddColumn();
        table.AddColumn();
        table.AddRow("Public cell", "");
        s.AddPageBreak();
        s.AddParagraph("SECRET text");
        var doc = NewOrOpened(flow.Render(), opened);
        doc.RemovePage(1);
        var types = TagTypes(RoundTrip(doc));
        Equal(2, types.Count(type => type == "TD"));
        True(!types.Contains("P"), "the paragraph of the removed page is gone: " + string.Join(" ", types));
    }

    [Fact]
    public static void SavingBeforeAndAfterRemovingAPageKeepsTheTagsOfThePagesThatStay()
    {
        // The library numbers the pages in the tag tree's lookup anew on each save. A removed page keeps the
        // number it was given before, which a page that stays may have now.
        var flow = new Document { Title = "Three pages", Language = "en" };
        var s = flow.AddSection();
        s.AddParagraph("First page");
        s.AddPageBreak();
        s.AddParagraph("SECRET second page");
        s.AddPageBreak();
        s.AddParagraph("Third page");
        var doc = flow.Render();
        Equal(3, doc.Pages.Count);
        doc.ToArray();
        doc.RemovePage(1);

        var back = RoundTrip(doc);
        Equal(2, back.Pages.Count);
        Equal(2, TagLookup(back).Count);
        Equal(2, TagTypes(back).Count(type => type == "P"));
        back = RoundTrip(doc);
        Equal(2, TagLookup(back).Count, "and on the save after that");
    }

    [Fact]
    public static void ALinkToARemovedPageStaysGoneOnTheNextSave()
    {
        var flow = new Document { Title = "Linked", Language = "en" };
        var s = flow.AddSection();
        s.AddParagraph().AddText("See ").AddInternalLink("the next page", "target").AddText(".");
        s.AddPageBreak();
        s.AddParagraph("Target").Bookmark = "target";
        var doc = flow.Render();
        Equal(1, LinkAnnotations(doc.ToArray()), "control: the link is there while its target is");
        doc.RemovePage(1);

        Equal(0, LinkAnnotations(doc.ToArray()));
        // The tag of the link is still in the library's own tag tree, and must not bring the link back.
        byte[] again = doc.ToArray();
        Equal(0, LinkAnnotations(again), "on the next save");
        var back = PdfDocument.Open(again);
        Equal(1, TagLookup(back).Count);
        True(TagTypes(back).Contains("Link"), "the words of the link are still on the page, and still tagged");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void LinksAndBookmarksThatNameTheirDestinationGoToo(bool opened)
    {
        static PdfString Text(string text) => PdfString.FromText(text);
        static PdfDictionary GoTo(PdfObject destination) => new() { ["S"] = new PdfName("GoTo"), ["D"] = destination };
        var made = new PdfDocument();
        var kept = made.AddPage();
        var removed = made.AddPage();
        // The two places a file keeps destinations by name: one keyed by names, one by strings. A link or a
        // bookmark then gives the name and not the page, so nothing in it refers to the page itself.
        made.Catalog["Dests"] = new PdfDictionary { ["old-kept"] = kept.Destination(0), ["old-removed"] = removed.Destination(0) };
        made.Catalog["Names"] = new PdfDictionary
        {
            ["Dests"] = new PdfRef(new PdfDictionary { ["Names"] = new PdfArray(new PdfObject[] { Text("new-kept"), kept.Destination(0), Text("new-removed"), removed.Destination(0) }) }),
        };
        PdfRef Link(string contents, string key, PdfObject value) => new(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Link"), ["Rect"] = new PdfArray(10, 10, 60, 30),
            ["Contents"] = Text(contents), [key] = value,
        });
        kept.Dictionary["Annots"] = new PdfArray(new PdfObject[]
        {
            Link("SECRET-LINK-1", "Dest", Text("new-removed")),
            Link("SECRET-LINK-2", "Dest", new PdfName("old-removed")),
            Link("SECRET-LINK-3", "A", GoTo(Text("new-removed"))),
            Link("SECRET-LINK-4", "A", GoTo(new PdfName("old-removed"))),
            Link("public link 1", "Dest", Text("new-kept")),
            Link("public link 2", "A", GoTo(new PdfName("old-kept"))),
            // The same name in another file is another place.
            Link("public link 3", "A", new PdfDictionary { ["S"] = new PdfName("GoToR"), ["F"] = Text("other.pdf"), ["D"] = Text("new-removed") }),
        });
        var outlines = new PdfDictionary { ["Type"] = new PdfName("Outlines") };
        var outlinesRef = new PdfRef(outlines);
        PdfRef Bookmark(string title, string key, PdfObject value) => new(new PdfDictionary { ["Title"] = Text(title), ["Parent"] = outlinesRef, [key] = value });
        var items = new[]
        {
            Bookmark("SECRET-BOOKMARK-1", "Dest", Text("new-removed")),
            Bookmark("Public bookmark", "Dest", Text("new-kept")),
            Bookmark("SECRET-BOOKMARK-2", "A", GoTo(new PdfName("old-removed"))),
        };
        for (int i = 0; i < items.Length; i++)
        {
            var item = (PdfDictionary)items[i].Value;
            if (i > 0) item["Prev"] = items[i - 1];
            if (i + 1 < items.Length) item["Next"] = items[i + 1];
        }
        outlines["First"] = items[0];
        outlines["Last"] = items[^1];
        outlines.Set("Count", (long)items.Length);
        made.Catalog["Outlines"] = outlinesRef;
        made.Catalog["OpenAction"] = GoTo(Text("new-removed"));

        var doc = NewOrOpened(made, opened);
        doc.RemovePage(1);
        string file = SavedInTheClear(doc);
        Assert.DoesNotContain("SECRET", file);
        Assert.DoesNotContain("old-removed", file);
        var bytes = Encoding.Latin1.GetBytes(file);
        Equal(1, Reachable(bytes).PageObjects);
        var back = PdfDocument.Open(bytes);
        Equal("public link 1, public link 2, public link 3",
            string.Join(", ", back.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(link => ((PdfDictionary)link.Resolve()).GetText("Contents"))));
        Equal("Public bookmark", Bookmarks(back.Catalog.GetDict("Outlines")!));
        True(back.Catalog.Get("OpenAction") is null, "the file no longer opens at the removed page");
    }

    [Fact]
    public static async Task StructuresThatLoopDoNotStopTheSave()
    {
        // A damaged or hostile file can make a bookmark, a tag, a field or a tree node its own descendant.
        // Without a guard each level doubles the work, and the save does not end. The bookmarks that loop are put
        // right by the save that makes the file here: OutlineTests has them in files that are written by hand.
        var made = new PdfDocument();
        var kept = made.AddPage();
        var removed = made.AddPage();

        var outlines = new PdfDictionary { ["Type"] = new PdfName("Outlines") };
        var outlinesRef = new PdfRef(outlines);
        var one = new PdfRef(new PdfDictionary { ["Title"] = PdfString.FromText("One"), ["Parent"] = outlinesRef, ["Dest"] = kept.Destination(0) });
        var two = new PdfRef(new PdfDictionary { ["Title"] = PdfString.FromText("SECRET-TWO"), ["Parent"] = outlinesRef, ["Dest"] = removed.Destination(0) });
        foreach (var item in new[] { one, two })
        {
            ((PdfDictionary)item.Value)["First"] = one;
            ((PdfDictionary)item.Value)["Last"] = two;
        }
        ((PdfDictionary)one.Value)["Next"] = two;
        ((PdfDictionary)two.Value)["Prev"] = one;
        outlines["First"] = one;
        outlines["Last"] = two;
        made.Catalog["Outlines"] = outlinesRef;

        var root = new PdfDictionary { ["Type"] = new PdfName("StructTreeRoot") };
        var rootRef = new PdfRef(root);
        var tag = new PdfRef(new PdfDictionary { ["S"] = new PdfName("P"), ["P"] = rootRef, ["Pg"] = removed.Ref });
        ((PdfDictionary)tag.Value)["K"] = new PdfArray(new PdfObject[] { tag, tag, new PdfNumber(0L) });
        root["K"] = new PdfArray(new PdfObject[] { tag });
        var lookup = new PdfRef(new PdfDictionary());
        ((PdfDictionary)lookup.Value)["Kids"] = new PdfArray(new PdfObject[] { lookup, lookup });
        root["ParentTree"] = lookup;
        made.Catalog["StructTreeRoot"] = rootRef;

        var field = new PdfRef(new PdfDictionary { ["FT"] = new PdfName("Tx"), ["T"] = PdfString.FromText("loop") });
        ((PdfDictionary)field.Value)["Kids"] = new PdfArray(new PdfObject[] { field, field });
        made.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = new PdfArray(new PdfObject[] { field }) };

        var names = new PdfRef(new PdfDictionary());
        ((PdfDictionary)names.Value)["Kids"] = new PdfArray(new PdfObject[] { names, names });
        made.Catalog["Names"] = new PdfDictionary { ["Dests"] = names };

        var doc = PdfDocument.Open(made.ToArray());
        doc.RemovePage(1);
        var cancel = TestContext.Current.CancellationToken;
        var saving = Task.Run(() => doc.ToArray(), cancel);
        True(await Task.WhenAny(saving, Task.Delay(TimeSpan.FromSeconds(120), cancel)) == saving, "the save ends");
        var (pageObjects, text) = Reachable(await saving);
        Equal(1, pageObjects);
        Assert.DoesNotContain("SECRET", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void APageKeptAsATemplateIsNotTakenForARemovedPage(bool opened)
    {
        // A file may keep page objects outside its page list, as templates to make new pages from.
        var made = new PdfDocument();
        made.AddPage();
        made.AddPage();
        var template = new PdfDictionary { ["Type"] = new PdfName("Page"), ["MediaBox"] = new PdfArray(0, 0, 100, 100) };
        made.Catalog["Names"] = new PdfDictionary
        {
            ["Templates"] = new PdfDictionary { ["Names"] = new PdfArray(new PdfObject[] { PdfString.FromText("form"), new PdfRef(template) }) },
        };
        var doc = NewOrOpened(made, opened);
        doc.RemovePage(1);
        var templates = RoundTrip(doc).Catalog.GetDict("Names")!.GetDict("Templates")!.GetArray("Names")!;
        True(templates[1] is PdfDictionary page && page.GetName("Type") == "Page", "the template is still there");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AWidgetOnAPageThatStaysIsKeptWhateverPageItNames(bool opened)
    {
        // The page's own list of what is on it decides, not what the widget says about itself.
        var made = new PdfDocument();
        var first = made.AddPage();
        var second = made.AddPage();
        var widget = new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["Rect"] = new PdfArray(10, 10, 110, 30),
            ["FT"] = new PdfName("Tx"), ["T"] = PdfString.FromText("kept"), ["V"] = PdfString.FromText("still here"), ["P"] = second.Ref,
        });
        first.Dictionary["Annots"] = new PdfArray(new PdfObject[] { widget });
        made.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = new PdfArray(new PdfObject[] { widget }) };
        var doc = NewOrOpened(made, opened);
        doc.RemovePage(1);

        byte[] saved = doc.ToArray();
        Equal(1, Reachable(saved).PageObjects);
        var field = (PdfDictionary)PdfDocument.Open(saved).Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items.Single().Resolve();
        Equal("still here", field.GetText("V"));
        True(field.Get("P") is null, "what it said about the removed page is cut");
    }

    [Fact]
    public static void DamagedAnnotationsOnARemovedPageDoNotStopTheSave()
    {
        // What is on a removed page is read when the document is saved, perhaps for the first time. Here the
        // second page of a file has two annotations, and the object of the first cannot be read: more of its
        // entries are damaged than are left out of a dictionary to read the rest.
        byte[] file = RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R>>",
            "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 5 0 R>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 6 0 R /Annots [7 0 R 8 0 R]>>",
            RawPdf.Stream("", Encoding.ASCII.GetBytes("BT (Public page) Tj ET")),
            RawPdf.Stream("", Encoding.ASCII.GetBytes("BT (CONFIDENTIAL-SALARY-TABLE) Tj ET")),
            "<</Type /Annot /Subtype /Link /Rect ] /Border ] /C ]>>",
            "<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /A <</S /URI /URI (https://secret.example/payroll)>>>>");
        var doc = PdfDocument.Open(file);
        doc.RemovePage(1);
        var (pageObjects, text) = Reachable(doc.ToArray());
        Equal(1, pageObjects);
        Assert.Contains("Public page", text);
        Assert.DoesNotContain("CONFIDENTIAL-SALARY-TABLE", text);
        Assert.DoesNotContain("secret.example", text);
        // The save went on, and the document says what it could not read.
        True(doc.Warnings.Any(w => w.Kind == PdfWarningKind.ObjectUnreadable && w.ObjectNumber == 7), "the annotation that could not be read is reported: " + string.Join(" | ", doc.Warnings));

        // A document that was opened strict refuses the save for the same reason. Nothing is half done.
        var strict = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        strict.RemovePage(1);
        Assert.Contains("Object 7 could not be read", Assert.Throws<PdfFormatException>(() => strict.ToArray()).Message);
    }

    [Theory]
    [InlineData("/Annots [1 0 R 3 0 R 8 0 R]", "")]                                  // among the annotations of the page that goes
    [InlineData("/Annots [8 0 R]", " /StructTreeRoot 9 0 R")]                         // beneath a tag of the page that goes
    public static void TheCatalogAndThePagesThatStayAreNotCutWhateverNamesThem(string annotations, string tags)
    {
        // A damaged or hostile file: what goes with the second page, its annotations or its tags, names the
        // document catalog and the first page. Taking the second page out took those along, and the file that
        // was saved had no catalog, or a page tree of nulls: nothing could open it. tools/PdfFuzzer found both.
        byte[] file = RawPdf.Build("/Root 1 0 R",
            $"<</Type /Catalog /Pages 2 0 R{tags}>>",
            "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 5 0 R>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 6 0 R {annotations}>>",
            RawPdf.Stream("", Encoding.ASCII.GetBytes("BT (Public page) Tj ET")),
            RawPdf.Stream("", Encoding.ASCII.GetBytes("BT (CONFIDENTIAL-SALARY-TABLE) Tj ET")),
            "<</Title (Kept)>>",
            "<</Subtype /Link /Rect [0 0 9 9] /A <</S /URI /URI (https://secret.example/payroll)>>>>",
            "<</Type /StructTreeRoot /K [10 0 R]>>",
            "<</Type /StructElem /S /P /P 9 0 R /Pg 4 0 R /K [1 0 R 3 0 R]>>");
        var doc = PdfDocument.Open(file);
        doc.RemovePage(1);
        byte[] saved = doc.ToArray();
        var again = PdfDocument.Open(saved, new PdfOpenOptions { Strict = true });
        Equal(1, again.Pages.Count, "the page that stays is in the saved file:");
        Assert.Contains("Public page", ContentOf(again.Pages[0]));
        var (pageObjects, text) = Reachable(saved);
        Equal(1, pageObjects);
        Assert.DoesNotContain("CONFIDENTIAL-SALARY-TABLE", text);
        // What is an annotation of the page that went, went with it.
        Assert.DoesNotContain("secret.example", text);
    }

    [Fact]
    public static void AnExceptionThatIsNotAboutTheFileIsNotSwallowedWhenARemovedPageIsRead()
    {
        // Until NUXPDF-27 anything thrown while the annotations of a removed page were read was passed over as
        // damage in the file, a defect in the library included.
        var doc = PublicAndConfidentialPages();
        doc.Pages[1].Dictionary["Annots"] = new PdfArray(new PdfObject[] { new PdfRef(() => throw new InvalidOperationException("a defect")) });
        doc.RemovePage(1);
        Equal("a defect", Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AReferenceToARemovedPageInAPlaceTheLibraryDoesNotKnowIsCut(bool opened)
    {
        // The rule the fix rests on: whatever still refers to a removed page when the file is saved, the page is
        // not saved. Here it is an entry that means nothing to the library, in a dictionary and in a list.
        var made = PublicAndConfidentialPages();
        var removed = made.Pages[1];
        made.Catalog["PieceInfo"] = new PdfDictionary
        {
            ["Vendor"] = new PdfDictionary { ["LastPage"] = removed.Ref, ["Pages"] = new PdfArray(new PdfObject[] { made.Pages[0].Ref, removed.Ref }) },
        };
        var doc = NewOrOpened(made, opened);
        doc.RemovePage(1);

        byte[] saved = doc.ToArray();
        var (pageObjects, text) = Reachable(saved);
        Equal(1, pageObjects);
        Assert.DoesNotContain("secret.example", text);
        Assert.DoesNotContain("CONFIDENTIAL-SALARY-TABLE", text);
        var vendor = PdfDocument.Open(saved).Catalog.GetDict("PieceInfo")!.GetDict("Vendor")!;
        True(vendor.Get("LastPage") is null, "the entry that held the page is gone");
        var pages = vendor.GetArray("Pages")!;
        True(pages.Count == 2 && pages[0] is PdfDictionary && pages[1] is PdfNull, "in a list the place is kept, and holds nothing");
    }

    [Fact]
    public static void AnIndependentReaderFindsNothingOfARemovedPage()
    {
        // This would pass before the fix as well: a reader shows the pages in the page list, and the removed page
        // was never in it. It is here for the other half, that the file is still one another reader can read.
        var doc = PdfDocument.Open(PublicAndConfidentialPages().ToArray());
        doc.RemovePage(1);
        string text = IndependentReader.TextOf(doc.ToArray());
        True(text.Contains("Public page"), $"{IndependentReader.Name} reads the page that stays. It gave: {text}");
        Assert.DoesNotContain("CONFIDENTIAL", text);
    }

    [Fact]
    public static void SavingTwiceAfterRemovingAPageGivesTheSameDocument()
    {
        var doc = PdfDocument.Open(TaggedPublicAndSecret().ToArray());
        doc.RemovePage(1);
        doc.CompressObjects = false;
        byte[] once = doc.ToArray(), twice = doc.ToArray();
        var first = Reachable(once);
        var second = Reachable(twice);
        Equal(first.PageObjects, second.PageObjects);
        Equal(first.Text.Length, second.Text.Length);
        Equal(string.Join(" ", TagTypes(PdfDocument.Open(once))), string.Join(" ", TagTypes(PdfDocument.Open(twice))));
        Equal(TagLookup(PdfDocument.Open(once)).Count, TagLookup(PdfDocument.Open(twice)).Count);
        Equal(LinkAnnotations(once), LinkAnnotations(twice));
    }

    [Fact]
    public static void ImportingOnePageLeavesTheOtherPageBehind()
    {
        // The review's control for the two tests above: importing only the first page already gives a clean file.
        var only = new PdfDocument();
        only.ImportPages(PdfDocument.Open(PublicAndConfidentialPages().ToArray()), 0, 1);
        var (pageObjects, text) = Reachable(only.ToArray());
        Equal(1, pageObjects);
        True(text.Contains("(Public page)"), "the imported page is intact");
        True(!text.Contains("secret.example") && !text.Contains("CONFIDENTIAL-SALARY-TABLE"), "nothing of the other page is in the file");
    }

    [Theory]
    [InlineData(45)]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(89)]
    [InlineData(91)]
    [InlineData(359)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public static void RotationAcceptsOnlyQuarterTurns(int degrees)
    {
        var page = new PdfDocument().AddPage();
        page.Rotation = 90;
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => page.Rotation = degrees);
        Equal("value", e.ParamName, "parameter name;");
        True(e.Message.StartsWith(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"The rotation is {degrees} degrees, and a page turns only by a multiple of 90: 0, 90, 180 or 270.")), e.Message);
        Equal(90, page.Rotation, "a refused value leaves the page as it was;");
        Equal(90L, ((PdfNumber)page.Dictionary.Get("Rotate")!).AsLong, "and the file as it was;");
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(90, 90)]
    [InlineData(180, 180)]
    [InlineData(270, 270)]
    [InlineData(360, 0)]
    [InlineData(-90, 270)]
    [InlineData(450, 90)]
    [InlineData(-360, 0)]
    [InlineData(-630, 90)]
    [InlineData(2147483610, 90)]      // the largest multiple of 90 an int holds
    [InlineData(-2147483610, 270)]
    public static void AQuarterTurnIsKeptAsTheTurnItMakes(int degrees, int kept)
    {
        var doc = new PdfDocument();
        var page = doc.AddPage(PageSize.A4);
        page.Rotation = degrees;
        Equal(kept, page.Rotation, "read back;");
        var saved = RoundTrip(doc).Pages[0];
        Equal((long)kept, ((PdfNumber)saved.Dictionary.Get("Rotate")!).AsLong, "written as 0, 90, 180 or 270;");
        Equal(kept % 180 == 0 ? PageSize.A4.Width : PageSize.A4.Height, saved.Width, "width as shown;");
    }

    private static string? LinkAddressOf(PdfDocument doc) =>
        ((PdfDictionary)RoundTrip(doc).Pages[0].Dictionary.GetArray("Annots")![0]).GetDict("A")!.GetText("URI");

    private static string? LinkAddressOf(string uri)
    {
        var doc = new PdfDocument();
        doc.AddPage().AddLink(new PdfRect(10, 10, 50, 20), uri);
        return LinkAddressOf(doc);
    }

    [Fact]
    public static void RelativeLinksKeepNonAsciiCharacters()
    {
        // Before NUXPDF-29 the address was written as "docs/?bersicht.pdf".
        Equal("docs/%C3%BCbersicht.pdf", LinkAddressOf("docs/\u00FCbersicht.pdf"));
    }

    [Theory]
    // Relative: kept as given, with what a URI may not hold encoded as UTF-8.
    [InlineData("docs/%C3%BCbersicht.pdf", "docs/%C3%BCbersicht.pdf")]                // already encoded: not twice
    [InlineData("docs/%c3%bcbersicht.pdf", "docs/%c3%bcbersicht.pdf")]
    [InlineData("Docs/Read Me.pdf#page=2", "Docs/Read%20Me.pdf#page=2")]
    [InlineData("a\"b\\c{d}e<f>g|h^i`j", "a%22b%5Cc%7Bd%7De%3Cf%3Eg%7Ch%5Ei%60j")]
    [InlineData("100%.pdf", "100%25.pdf")]                                              // a percent sign that encodes nothing
    [InlineData("%4", "%254")]
    [InlineData("a%4Gb%C3%BC.pdf", "a%254Gb%C3%BC.pdf")]                          // % and a letter that is no hex digit
    [InlineData("\u65E5\u672C.pdf", "%E6%97%A5%E6%9C%AC.pdf")]
    [InlineData("\U0001F600.pdf", "%F0%9F%98%80.pdf")]                                 // a pair of surrogates is one character
    [InlineData("?q=a&b=c;d=[1]@x!$'()*+,~-._", "?q=a&b=c;d=[1]@x!$'()*+,~-._")]       // every character a URI may hold
    // Relative too, though .NET reads the first on Linux, and the others on every system, as the address of a file.
    [InlineData("/account/orders?id=7", "/account/orders?id=7")]
    [InlineData("//cdn.example/x", "//cdn.example/x")]
    [InlineData("\\\\files.example\\share\\x.docx", "%5C%5Cfiles.example%5Cshare%5Cx.docx")]
    [InlineData("C:\\Reports\\x.pdf", "C:%5CReports%5Cx.pdf")]
    [InlineData("c:/Reports/x.pdf", "c:/Reports/x.pdf")]
    [InlineData("#chapter-2", "#chapter-2")]
    // With a scheme of its own: as it was.
    [InlineData("file:///srv/x.pdf", "file:///srv/x.pdf")]
    [InlineData("http://example.org/a?b=c#d", "http://example.org/a?b=c#d")]
    [InlineData(" HTTPS://example.org/a ", "https://example.org/a")]
    [InlineData("mailto:info@example.org?subject=x", "mailto:info@example.org?subject=x")]
    [InlineData("tel:+31201234567", "tel:+31201234567")]
    // Absolute: path, query and fragment the same way; the host is kept, with what is outside ASCII encoded too.
    [InlineData("https://example.org/\u00FCber?q=\u00E4#\u00DF", "https://example.org/%C3%BCber?q=%C3%A4#%C3%9F")]
    [InlineData("https://example.org/%C3%BCber", "https://example.org/%C3%BCber")]
    [InlineData("https://b\u00FCcher.example/x", "https://b%C3%BCcher.example/x")]
    [InlineData("mailto:j\u00F6rg@example.org", "mailto:j%C3%B6rg@example.org")]
    [InlineData("https://example.org/?q=\"x\"", "https://example.org/?q=%22x%22")]
    public static void ALinkAddressIsWrittenWithTheCharactersAUriMayHold(string given, string written)
    {
        string? address = LinkAddressOf(given);
        Equal(written, address);
        True(address!.All(c => c > ' ' && c < 127), "printable ASCII: " + address);
    }

    [Theory]
    // What the guide and AddLink say of an absolute address: scheme and host in lower case, a default port and
    // . and .. parts removed, a backslash as a slash, a / after a bare host, percent codes not encoded again.
    [InlineData("HTTP://Example.ORG:80/%41/../b\\c", "http://example.org/b/c")]
    [InlineData("http://example.org/a\\b", "http://example.org/a/b")]
    [InlineData("http://example.org\\a\\b?q=c\\d", "http://example.org/a/b?q=c%5Cd")]    // .NET reads none of these three
    [InlineData(" HTTPS:\\\\Example.org\\a", "https://example.org/a")]
    [InlineData("https://example.org:8443\\", "https://example.org:8443/")]
    [InlineData("https://www.nuxpdf.com", "https://www.nuxpdf.com/")]
    [InlineData("HTTPS://Example.ORG:8443/./x/%C3%BC", "https://example.org:8443/x/%C3%BC")]
    public static void AnAbsoluteLinkAddressIsWrittenInItsStandardForm(string given, string written) =>
        Equal(written, LinkAddressOf(given));

    [Fact]
    public static void ASurrogateOnItsOwnInALinkAddressIsWrittenAsTheReplacementCharacter()
    {
        // Not in the theory above: an attribute cannot carry a surrogate on its own.
        Equal("a%EF%BF%BDb.pdf", LinkAddressOf("a\uD800b.pdf"));
        Equal("a%EF%BF%BDb.pdf", LinkAddressOf("a\uDC00b.pdf"));
        Equal("a%EF%BF%BD", LinkAddressOf("a\uD800"));
    }

    [Fact]
    public static void ALinkInADocumentIsEncodedLikeALinkOnAPage()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph().AddLink("\u00DCbersicht", "docs/\u00FCbersicht.pdf");
        Equal("docs/%C3%BCbersicht.pdf", LinkAddressOf(doc.Render()));
    }

    [Theory]
    [InlineData(12, 40, false)]
    [InlineData(5, 11, false)]
    [InlineData(5, 40, true)]
    public static void TheAreaOfALinkCoversItsTextWhereTheLineIsLowerThanTheText(double lineHeight, double size, bool raised)
    {
        // NUXPDF-119: the area was that of the line, of which the text showed only its top.
        var doc = new Document { Font = PdfFontFamily.Helvetica, FontSize = size, PageSetup = new PageSetup { Size = new PageSize(400, 300), Margins = new Margins(100) } };
        var p = doc.AddSection().AddParagraph();
        p.AddLink("Link", "https://example.org/", raised ? new TextStyle { Superscript = true } : null);
        if (raised) (p.Inlines.Count == 1 ? p.AddText(" normal text") : p).Alignment = TextAlignment.Left;
        p.LineHeight = lineHeight;
        var pdf = doc.Render();
        var text = PageContent.OfAll(pdf.ToArray())[0].Texts[0];
        Equal("Link", text.Value);
        size = text.Size;
        var rect = ((PdfDictionary)pdf.Pages[0].Dictionary.GetArray("Annots")![0].Resolve()).GetArray("Rect")!;
        double low = Math.Min(((PdfNumber)rect[1]).Value, ((PdfNumber)rect[3]).Value), high = Math.Max(((PdfNumber)rect[1]).Value, ((PdfNumber)rect[3]).Value);
        double baseline = 300 - text.Y;
        True(low <= baseline - 0.2 * size && high >= baseline + 0.7 * size, $"the area from {low} to {high} covers the text on the line {baseline}");
        True(high - low < Math.Max(1.5 * size, 2 * lineHeight), "and not much more");
    }
}

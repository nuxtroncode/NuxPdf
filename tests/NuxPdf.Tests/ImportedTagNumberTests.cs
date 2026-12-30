using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-208. The tag tree of a file finds the tag of an annotation, a picture or a drawing by a number that this holds
/// (/StructParent, /StructParents). Tags are not imported, so neither is the number: in the target it would be that of something else.
/// </summary>
public static class ImportedTagNumberTests
{
    /// <summary>Two pages with such a number in every place that can have one, 20 to 34, each once.</summary>
    /// <param name="number">What the link on the first page has as its number.</param>
    /// <param name="indirect">The object that is the number of the picture.</param>
    /// <param name="group">The field that has others beneath it is shown on the page itself too, with the number 29, which no sound file has.</param>
    private static byte[] Tagged(string number = "/StructParent 21", string indirect = "25", bool group = false) => RawPdf.Build("/Root 1 0 R",
        "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [12 0 R 15 0 R] /DA (/Helv 0 Tf 0 g)>> /MarkInfo <</Marked true>> /StructTreeRoot 19 0 R>>",
        "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /StructParents 20 /Contents 5 0 R /Resources <</XObject <</Fm 6 0 R>>>> /Annots [8 0 R 9 0 R {(group ? "12 0 R " : "")}13 0 R 15 0 R] /PieceInfo <</Own <</Private <</StructParent 99>>>>>>>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /StructParents 22 /Contents 5 0 R /Resources <</XObject <</Fm 6 0 R>>>> /Annots [<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /Dest [3 0 R /Fit] /StructParent 23>> 14 0 R]>>",
        RawPdf.Stream("", "/P <</MCID 0>> BDC /Fm Do EMC"u8.ToArray()),
        RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 99 99] /StructParents 24 /Resources <</XObject <</Im 7 0 R>>>>", "/P <</MCID 0>> BDC /Im Do EMC"u8.ToArray()),
        RawPdf.Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceGray /StructParent 18 0 R", "A"u8.ToArray()),
        $"<</Type /Annot /Subtype /Link /Rect [0 20 50 40] /Dest [4 0 R /Fit] {number}>>",
        // Damaged, without its place, and a pop-up that no page lists.
        "<</Subtype /Text /Contents (Note) /Popup 10 0 R /StructParent 26 /AP <</N 11 0 R>>>>",
        "<</Type /Annot /Subtype /Popup /Rect [90 20 99 40] /Parent 9 0 R /StructParent 27>>",
        RawPdf.Stream("/Subtype /Form /BBox [0 0 20 20] /StructParents 28 /Resources <</XObject <</Fm 16 0 R>>>>", "/Fm Do"u8.ToArray()),
        $"<</FT /Tx /T (group) /Kids [13 0 R 14 0 R]{(group ? " /Type /Annot /Subtype /Widget /Rect [0 60 50 80] /StructParent 29" : "")}>>",
        "<</Type /Annot /Subtype /Widget /Parent 12 0 R /Rect [0 90 50 99] /StructParent 30>>",
        "<</Type /Annot /Subtype /Widget /Parent 12 0 R /Rect [0 90 50 99] /StructParent 31>>",
        "<</Subtype /Widget /FT /Btn /T (box) /AS /On /Rect [0 120 20 140] /StructParent 32 /AP <</N <</On 17 0 R>>>>>>",
        RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9] /StructParent 33", "0 0 9 9 re f"u8.ToArray()),
        RawPdf.Stream("/Subtype /Form /BBox [0 0 20 20] /StructParent 34", "0 0 9 9 re f"u8.ToArray()),
        indirect, "<</Type /StructTreeRoot /ParentTree <</Nums []>>>>");

    /// <summary>A tagged letter with a link in its header and one in its text, saved and opened, so that its tags are those of a file.</summary>
    private static PdfDocument Letter(int pages = 1)
    {
        var doc = new Document { Title = "Letter", Language = "en" };
        var section = doc.AddSection();
        section.Header.AddParagraph("Example Ltd ").AddLink("www.example.org", "https://www.example.org/");
        section.AddParagraph("See ").AddLink("our terms", "https://www.example.org/terms");
        for (int i = 1; i < pages; i++) { section.AddPageBreak(); section.AddParagraph("Page"); }
        return PdfDocument.Open(doc.Render().ToArray());
    }

    /// <summary>
    /// Everything in a saved document that has such a number, as "Link 3". Where the document has tags, each number has to be that
    /// of a tag which leads back to what has it, and the tree has to know no other.
    /// </summary>
    private static List<string> Numbers(PdfDocument saved)
    {
        var parents = new Dictionary<int, PdfObject>();
        // The numbers of the pages that were imported into a file are in a part of the tree of their own.
        var tree = saved.Catalog.GetDict("StructTreeRoot")?.GetDict("ParentTree");
        foreach (var node in new[] { tree }.Concat(tree?.GetArray("Kids")?.Items.Select(kid => kid.Resolve() as PdfDictionary) ?? []))
            if (node?.GetArray("Nums") is { } nums)
                for (int i = 0; i < nums.Count; i += 2) parents.Add((int)nums.Number(i), nums[i + 1].Resolve());
        bool tagged = saved.Catalog.ContainsKey("StructTreeRoot");
        var found = new List<string>();
        var used = new HashSet<int>();
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<PdfObject>([saved.Trailer]);
        while (todo.TryPop(out var next))
        {
            next = next.Resolve();
            if (next is PdfArray list && seen.Add(list)) foreach (var item in list.Items) todo.Push(item);
            if ((next as PdfDictionary ?? (next as PdfStream)?.Dictionary) is not { } dict || !seen.Add(dict)) continue;
            foreach (var (key, value) in dict.Entries)
            {
                todo.Push(value);
                if (key is not ("StructParent" or "StructParents") || value.Resolve() is not PdfNumber { AsInt: var number }) continue;
                string what = dict.GetName("Subtype") ?? dict.GetName("Type") ?? "private";
                found.Add($"{what} {number}");
                if (what == "private" || !tagged) continue;
                True(parents.TryGetValue(number, out var tag), $"{what} has the number {number}, which leads to nothing");
                True(used.Add(number), $"{what} has the number {number}, as something else has");
                if (key == "StructParents") True(tag is PdfArray, $"{what} leads to a list of tags");
                else True(((PdfDictionary)tag!).GetArray("K")!.Items.Any(kid => kid.Resolve() is PdfDictionary of && ReferenceEquals(of.GetDict("Obj"), dict)), $"the tag that {what} leads to is of something else");
            }
        }
        Equal(tagged ? parents.Count : 0, used.Count, "numbers of the tree that something has:");
        return found;
    }

    private const string Private = "private 99";
    private static string Of(PdfDocument doc) => string.Join(", ", Numbers(RoundTrip(doc)).Order(StringComparer.Ordinal));

    [Fact]
    public static void TheFileOfTheseTestsHasANumberInEveryPlace()
    {
        var file = PdfDocument.Open(Tagged());
        file.Catalog.Remove("StructTreeRoot");
        Equal("Form 24, Form 28, Form 33, Form 34, Image 25, Link 21, Link 23, Page 20, Page 22, Popup 27, Text 26, Widget 30, Widget 31, Widget 32, private 99", Of(file));
    }

    /// <summary>Whatever way the pages take, no number comes along. A dictionary that a program keeps for itself (/PieceInfo) and that has nothing of an annotation keeps an entry of that name.</summary>
    [Theory]
    [InlineData("merged"), InlineData("one by one"), InlineData("twice"), InlineData("twice in one"), InlineData("source changed"), InlineData("second generation")]
    public static void NoNumberComesAlong(string way)
    {
        var (source, target) = (PdfDocument.Open(Tagged()), new PdfDocument());
        switch (way)
        {
            case "merged": target = PdfDocument.Merge(source, PdfDocument.Open(Tagged())); break;
            case "one by one": target.ImportPages(source, 1, 1); target.ImportPages(source, 0, 1); break;
            case "twice": target.ImportPages(source); target.ImportPages(source); break;
            case "twice in one": target = PdfDocument.Merge(source, source, source); break;
            case "source changed":
                source.Pages[0].Graphics.DrawRectangle(null, PdfColor.Red, 0, 0, 9, 9);
                target.ImportPages(source, 0, 1);
                source.Pages[1].Graphics.DrawRectangle(null, PdfColor.Red, 0, 0, 9, 9);
                target.ImportPages(source);
                break;
            default: target.ImportPages(PdfDocument.Open(PdfDocument.Merge(source).ToArray())); break;
        }
        int copies = target.Pages.Count(page => page.Dictionary.ContainsKey("PieceInfo"));
        Equal(string.Join(", ", Enumerable.Repeat(Private, copies)), Of(target));
        // The links, the fields and the note are there as before.
        Equal(4, target.Pages.First(page => page.Dictionary.ContainsKey("PieceInfo")).Dictionary.GetArray("Annots")!.Count, "annotations");
        True(target.Form!.Fields.Count >= 2, "the fields came along");
    }

    /// <summary>A field that is shown on a page and has others beneath it is copied in a way of its own.</summary>
    [Fact]
    public static void NorOneOfAFieldWithOthersBeneathIt()
    {
        // Not kept for qpdf, which warns of such a field, in the source as well.
        static string Found(byte[] file) => string.Join(", ", Numbers(PdfDocument.Open(file)).Where(one => one.StartsWith("Widget")).Order(StringComparer.Ordinal));
        var source = PdfDocument.Open(Tagged(group: true));
        source.Catalog.Remove("StructTreeRoot");
        Equal("Widget 29, Widget 30, Widget 31, Widget 32", Found(source.ToArray()), "in the source:");
        var target = PdfDocument.Merge(source);
        Equal(5, target.Pages[0].Dictionary.GetArray("Annots")!.Count, "annotations");
        Equal("", Found(target.ToArray()));
    }

    /// <summary>
    /// A field has no tag, only its widgets have, but a careless file can give it a number, of either name. And an annotation can be damaged and in no
    /// list, where only another annotation names it.
    /// </summary>
    [Theory]
    [InlineData("6 0 R", "<</FT /Tx /T (above) /Kids [6 0 R] /StructParent 40 /StructParents 41>>", "<</Type /Annot /Subtype /Widget /Parent 5 0 R /Rect [0 0 9 9] /StructParent 42 /StructParents 43>>")]
    [InlineData("5 0 R 6 0 R", "<</FT /Tx /T (shown) /Kids [6 0 R] /Type /Annot /Subtype /Widget /Rect [0 0 5 5] /StructParent 40 /StructParents 41>>", "<</Type /Annot /Subtype /Widget /Parent 5 0 R /Rect [0 0 9 9]>>")]
    [InlineData("", "<</FT /Tx /T (hidden) /V (x) /StructParent 40 /StructParents 41>>", "null")]
    [InlineData("7 0 R", "<</FT /Tx /T (other) /V (x)>>", "<</Type /Annot /Subtype /Popup /Parent 7 0 R /StructParent 42>>")]
    public static void NorOneOfAFieldOrOfAnAnnotationInNoList(string listed, string field, string other)
    {
        var target = PdfDocument.Merge(PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R]>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Annots [{listed}]>>", "null", field, other, "<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Popup 6 0 R /StructParent 44>>")));
        Equal(1, target.Form!.Fields.Count, "fields");
        // Not kept for qpdf, which warns of one of these fields.
        Equal("", string.Join(", ", Numbers(PdfDocument.Open(target.ToArray()))));
    }

    /// <summary>The tags of a file that pages are imported into, before and after, lead to its own links. Those of the imported pages have numbers after them.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void TheTagsOfAFileStayItsOwn(bool raw)
    {
        var target = Letter(3);
        string before = Of(target);
        target.ImportPages(raw ? PdfDocument.Open(Tagged()) : Letter(3));
        string both = Of(target);
        if (raw) Equal(before + ", " + Private, both); else foreach (string own in before.Split(", ")) Assert.Contains(own, both.Split(", "));
        Equal(raw ? before.Split(", ").Length + 1 : 2 * before.Split(", ").Length, both.Split(", ").Length, both);
        // Saved again it is the same.
        Equal(both, Of(RoundTrip(target)));
        // And with the pages gone.
        while (target.Pages.Count > 3) target.RemovePage(3);
        Equal(before, Of(target));
    }

    /// <summary>A document whose tags are made when it is saved: before the import, after it, or both.</summary>
    [Theory, InlineData(true, false), InlineData(false, true), InlineData(true, true)]
    public static void ADocumentThatIsTaggedBeforeOrAfterTheImport(bool before, bool after)
    {
        var target = new PdfDocument();
        void Draw(string text)
        {
            var g = target.AddPage().Graphics;
            g.BeginMarkedContent(target.Structure.Root.AddChild("P"));
            g.DrawString(text, new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
            g.EndMarkedContent();
        }
        if (before) Draw("Before");
        target.ImportPages(PdfDocument.Open(Tagged()));
        if (after) Draw("After");
        Equal(before && after ? "Page 0, Page 1, private 99" : "Page 0, private 99", Of(target));
        Equal(before && after ? "Page 0, Page 1, private 99" : "Page 0, private 99", Of(target), "saved again:");
    }

    /// <summary>
    /// A drawing of the target has a number too, which nothing on the list of a page tells. When an imported page was removed, or
    /// its fields flattened, the tag under the number of its annotation went: that of the drawing.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public static void WhatHappensToImportedPagesTakesNoTagOfTheTarget(bool removed)
    {
        // The number of its drawing is that of the check box.
        var target = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /MarkInfo <</Marked true>> /StructTreeRoot 6 0 R>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 4 0 R /Resources <</XObject <</Fm 5 0 R>>>>>>", RawPdf.Stream("", "/Fm Do"u8.ToArray()),
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 99 99] /StructParents 32", "/P <</MCID 0>> BDC 0 0 9 9 re f EMC"u8.ToArray()),
            "<</Type /StructTreeRoot /K [7 0 R] /ParentTree <</Nums [32 [7 0 R]]>> /ParentTreeNextKey 33>>",
            "<</Type /StructElem /S /P /P 6 0 R /Pg 3 0 R /K <</Type /MCR /Pg 3 0 R /Stm 5 0 R /MCID 0>>>>"));
        target.ImportPages(PdfDocument.Open(Tagged()));
        if (removed) { target.RemovePage(2); target.RemovePage(1); }
        else target.Form!.Flatten();
        Equal(removed ? "Form 32" : "Form 32, private 99", Of(target));
    }

    [Fact]
    public static void TheSourceKeepsItsNumbers()
    {
        var (source, alone) = (PdfDocument.Open(Tagged()), PdfDocument.Open(Tagged()));
        source.Reproducible = alone.Reproducible = true;
        byte[] first = MergedAndSaved(source), second = MergedAndSaved(source);
        True(first.AsSpan().SequenceEqual(second), "the same import gives the same file");
        True(alone.ToArray().AsSpan().SequenceEqual(source.ToArray()), "the source is saved as one that nothing was imported from");

        static byte[] MergedAndSaved(PdfDocument source)
        {
            var target = PdfDocument.Merge(source);
            target.Reproducible = true;
            return target.ToArray();
        }
    }

    /// <summary>A drawn page is a form of its own, and so is what is drawn with it: neither is among the tags.</summary>
    [Fact]
    public static void NorDoesOneComeWithAPageThatIsDrawnOnAnother()
    {
        var target = Letter();
        string before = Of(target);
        target.Pages[0].Graphics.DrawPage(PdfDocument.Open(Tagged()).Pages[0], 0, 0, 200);
        Equal(before, Of(target));
    }

    /// <summary>An entry that is no number, or one that leads nowhere, is no tag number and is copied as it was.</summary>
    [Theory, InlineData("/StructParent /Name"), InlineData("/StructParent 77 0 R"), InlineData("")]
    public static void AnEntryThatIsNoNumberDoesNoHarm(string entry)
    {
        var target = PdfDocument.Merge(PdfDocument.Open(Tagged(entry)));
        Equal(Private, Of(target));
        Equal(entry.EndsWith("/Name"), target.Pages[0].Dictionary.GetArray("Annots")![0].Resolve() is PdfDictionary link && link.GetName("StructParent") == "Name", "the name is there:");
    }

    /// <summary>A number that a source in strict mode refuses to give refuses the import each time, as any damage in what a page needs does.</summary>
    [Fact]
    public static void ADamagedNumberOfAStrictSourceRefusesTheImport()
    {
        var source = PdfDocument.Open(Tagged(indirect: "<</Broken"), new PdfOpenOptions { Strict = true });
        var target = new PdfDocument();
        // The second time the picture has a place in the target, which is empty: no page comes without it.
        foreach (int page in (int[])[0, 1]) Throws<PdfFormatException>(() => target.ImportPages(source, page, 1));
        Equal(0, target.Pages.Count);
        Equal(Private, Of(PdfDocument.Merge(PdfDocument.Open(Tagged(indirect: "<</Broken")))), "not strict:");
        // A page that is drawn on another does not need it.
        source = PdfDocument.Open(Tagged(indirect: "<</Broken"));
        target.AddPage().Graphics.DrawPage(source.Pages[1], 0, 0, 200);
        Equal("", Of(target));
        Equal(0, source.Warnings.Count, "warnings");
    }
}

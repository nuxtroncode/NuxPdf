using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-172. What should be there once for each tag, field or node of a tree can be one list that several of them name, some
/// of a page that is removed and some of one that stays. What belonged to the removed page goes, and the others lose nothing.
/// Text of a removed page or field is GONE in these files, and what stays is KEPT.
/// </summary>
public static class ListsSharedWithRemovedPartsTests
{
    private static string Refs(int first, int count) => string.Join(' ', Enumerable.Range(first, count).Select(i => $"{i} 0 R"));

    /// <summary>Two pages, 3 and 4. The objects given are numbered from 5.</summary>
    private static byte[] TwoPages(string catalog, string first, string second, params string[] more) => RawPdf.Build("/Root 1 0 R",
    [
        $"<</Type /Catalog /Pages 2 0 R {catalog}>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> {first}>>", $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> {second}>>", .. more,
    ]);

    private static PdfDocument WithoutTheSecond(byte[] file)
    {
        var doc = PdfDocument.Open(file);
        doc.RemovePage(1);
        byte[] saved = doc.ToArray();
        // Not for qpdf, which warns of what the file came with. A second save finds nothing more to do.
        Equal(Encoding.Latin1.GetString(Same(saved)), Encoding.Latin1.GetString(Same(doc.ToArray())), "saved again:");
        Assert.DoesNotContain("GONE", PageTests.Reachable(saved).Text);
        return PdfDocument.Open(saved);
    }

    private static byte[] Same(byte[] file) => Encoding.Latin1.GetBytes(Regex.Replace(Encoding.Latin1.GetString(file), @"/ID \[.*?\]|\(D:[^)]*\)", "", RegexOptions.Singleline));

    // ---- tags ---------------------------------------------------------------------------------------------

    /// <summary>Each tag with its content: a number alone is on the page of the tag, and one of a reference to content has an m before it.</summary>
    private static string Tags(PdfDocument doc)
    {
        string Of(PdfObject kid) => kid.Resolve() switch
        {
            PdfNumber number => $"{number.Value}",
            PdfDictionary d when d.GetName("Type") == "MCR" => $"m{d.GetInt("MCID")}",
            PdfDictionary d => $"{d.GetText("T")}{(d.ContainsKey("Pg") ? "" : "-")}({Kids(d)})",
            var other => other.GetType().Name,
        };
        string Kids(PdfDictionary d) => d["K"] is not { } k ? "" : string.Join(' ', (k.Resolve() is PdfArray list ? list.Items : [k]).Select(Of));
        return Kids(doc.Catalog.GetDict("StructTreeRoot")!);
    }

    private const string Root = "/StructTreeRoot 5 0 R /MarkInfo <</Marked true>>";

    /// <summary>Two tags, or four, of the page that stays and of the one that goes, have one list of content, in either order.</summary>
    [Theory]
    [InlineData("3 4", "KEPT0(0 m1) BOTH1-(m1)")]
    [InlineData("4 3", "BOTH0-(m1) KEPT1(0 m1)")]
    [InlineData("4 3 4 3", "BOTH0-(m1) KEPT1(0 m1) BOTH2-(m1) KEPT3(0 m1)")]
    public static void ATagKeepsItsContentWhenOneOfARemovedPageHasTheSameList(string pages, string left)
    {
        // The tag of the removed page stays for the content on the other page that it names: BOTH.
        string[] of = pages.Split(' ');
        byte[] file = TwoPages(Root, "", "",
            [$"<</Type /StructTreeRoot /K [{Refs(7, of.Length)}]>>", "[0 <</Type /MCR /Pg 3 0 R /MCID 1>> <</Type /MCR /Pg 4 0 R /MCID 2>>]",
            .. of.Select((page, i) => $"<</Type /StructElem /S /P /P 5 0 R /T ({(page == "3" ? "KEPT" : "BOTH")}{i}) /Pg {page} 0 R /K 6 0 R>>")]);
        Equal(left, Tags(WithoutTheSecond(file)));
    }

    [Theory, InlineData("3 4"), InlineData("4 3")]
    public static void AnEmptyTagThatTagsOfBothPagesHaveStays(string pages)
    {
        byte[] file = TwoPages(Root, "", "",
            [$"<</Type /StructTreeRoot /K [{Refs(8, 2)}]>>", "[7 0 R]", "<</Type /StructElem /S /TD /T (KEPT cell)>>",
            .. pages.Split(' ').Select(page => $"<</Type /StructElem /S /TR /T ({(page == "3" ? "KEPT" : "GONE")}) /Pg {page} 0 R /K 6 0 R>>")]);
        Equal("KEPT(KEPT cell-())", Tags(WithoutTheSecond(file)));
    }

    /// <summary>The list of the root is that of a tag in it as well, and a tag of the removed page is in the list that it has itself.</summary>
    [Fact]
    public static void AListThatATagInItHasIsGoneThroughAsItWas()
    {
        byte[] file = TwoPages(Root, "", "", "<</Type /StructTreeRoot /K 6 0 R>>", $"[{Refs(7, 3)}]",
            "<</Type /StructElem /S /P /T (GONE) /Pg 4 0 R /K 0>>", "<</Type /StructElem /S /P /T (KEPT) /Pg 3 0 R /K 6 0 R>>", "<</Type /StructElem /S /P /T (KEPT2) /Pg 3 0 R /K 0>>");
        var doc = WithoutTheSecond(file);
        var kids = doc.Catalog.GetDict("StructTreeRoot")!.GetArray("K")!;
        Equal("KEPT KEPT2", string.Join(' ', kids.Items.Select(kid => ((PdfDictionary)kid.Resolve()).GetText("T"))));
    }

    // ---- names --------------------------------------------------------------------------------------------

    /// <summary>Nodes that share a list of names, or a list of nodes, and one node in two lists. The limits of each name what is left.</summary>
    [Theory]
    [InlineData("[7 0 R 8 0 R]", "<</Limits [(GONE) (KEPT)] /Names 9 0 R>>", "<</Limits [(GONE) (KEPT)] /Names 9 0 R>>")]
    [InlineData("[7 0 R 8 0 R]", "<</Limits [(GONE) (KEPT)] /Kids 10 0 R>>", "<</Limits [(GONE) (KEPT)] /Kids 10 0 R>>")]
    [InlineData("[7 0 R 8 0 R]", "<</Limits [(GONE) (KEPT)] /Kids [11 0 R]>>", "<</Limits [(GONE) (KEPT)] /Kids [11 0 R]>>")]
    [InlineData("[7 0 R 8 0 R 11 0 R]", "<</Limits [(GONE) (GONE)] /Names 12 0 R>>", "<</Limits [(GONE) (GONE)] /Names 12 0 R>>")]
    public static void NoNodeKeepsTheNameOfARemovedPage(string nodes, string one, string other)
    {
        byte[] file = TwoPages("/Names <</Dests 5 0 R>>", "/Annots [<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /Dest (KEPT)>>]", "",
            $"<</Kids {nodes}>>", "null", one, other, "[(GONE) [4 0 R /Fit] (KEPT) [3 0 R /Fit]]", "[11 0 R]", "<</Limits [(GONE) (KEPT)] /Names 9 0 R>>", "[(GONE) [4 0 R /Fit]]");
        var tree = WithoutTheSecond(file).Catalog.GetDict("Names")!.GetDict("Dests")!;
        var left = tree.GetArray("Kids")!;
        Equal(nodes.Length > 13 ? 1 : 2, left.Count, "nodes:");
        foreach (var node in left.Items) Equal("KEPT KEPT", string.Join(' ', ((PdfDictionary)node.Resolve()).GetArray("Limits")!.Items.Select(name => ((PdfString)name.Resolve()).ToText())));
    }

    /// <summary>Nodes that say which names they hold while those beneath them do not, or say it wrongly: the removed name is in none, and what a node says is what it holds, or nothing.</summary>
    [Theory]
    [InlineData("<</Limits [(GONE) (KEPT)] /Kids [7 0 R]>>", "<</Names [(GONE) [4 0 R /Fit] (KEPT) [3 0 R /Fit]]>>", "KEPT KEPT")]
    [InlineData("<</Limits [(GONE) (KEPT)] /Kids [8 0 R 7 0 R]>>", "<</Limits [(KEPT) (KEPT)] /Names [(KEPT) [3 0 R /Fit]]>>", "KEPT KEPT")]
    [InlineData("<</Limits [(GONE) (KEPT)] /Kids [7 0 R 8 0 R]>>", "<</Names [(KEPT) [3 0 R /Fit]]>>", "KEPT KEPT")]
    [InlineData("<</Kids [8 0 R 7 0 R]>>", "<</Limits [(GONE) 9 0 R] /Names [(KEPT) [3 0 R /Fit]]>>", "KEPT KEPT")]
    [InlineData("<</Kids [7 0 R 8 0 R]>>", "<</Limits [(KEPT) 9 0 R] /Names [(KEPT) [3 0 R /Fit]]>>", "KEPT KEPT")]
    [InlineData("<</Limits [(GONE) (KEPT)] /Kids [8 0 R 7 0 R]>>", "<</Names [(KEPT) [3 0 R /Fit]] /Kids 10 0 R>>", "")]
    public static void ANodeSaysNothingOfTheNameOfARemovedPage(string node, string leaf, string limits)
    {
        byte[] file = TwoPages("/Names <</Dests 5 0 R>>", "/Annots [<</Type /Annot /Subtype /Link /Rect [0 0 9 9] /Dest (KEPT)>>]", "",
            "<</Kids [6 0 R]>>", node, leaf, "<</Names [(GONE) [4 0 R /Fit]]>>", "(GONE)", "[7 0 R]");
        var doc = WithoutTheSecond(file);
        Assert.DoesNotContain("GONE", PageTests.Reachable(doc.ToArray()).Text);
        var top = (PdfDictionary)doc.Catalog.GetDict("Names")!.GetDict("Dests")!.GetArray("Kids")![0].Resolve();
        var says = top.ContainsKey("Limits") ? top : (PdfDictionary)top.GetArray("Kids")![0].Resolve();
        Equal(limits, string.Join(' ', says.GetArray("Limits")?.Items.Select(name => ((PdfString)name.Resolve()).ToText()) ?? []));
    }

    /// <summary>The same for the names of tags, when the field of a tag shows nothing and is flattened.</summary>
    [Fact]
    public static void ANodeSaysNothingOfTheNameOfAFlattenedField()
    {
        byte[] file = TwoPages("/StructTreeRoot 5 0 R /MarkInfo <</Marked true>> /AcroForm <</Fields [6 0 R]>>", "/Annots [6 0 R]", "", "<</Type /StructTreeRoot /K [7 0 R 8 0 R] /IDTree <</Kids [9 0 R]>>>>",
            "<</Type /Annot /Subtype /Widget /FT /Tx /T (f) /Rect [0 0 9 9] /P 3 0 R>>", "<</Type /StructElem /S /Form /ID (GONE) /P 5 0 R /Pg 3 0 R /K <</Type /OBJR /Obj 6 0 R>>>>", "<</Type /StructElem /S /P /ID (KEPT) /P 5 0 R /Pg 3 0 R /K 0>>",
            "<</Limits [(GONE) (KEPT)] /Kids [10 0 R]>>", "<</Names [(GONE) 7 0 R (KEPT) 8 0 R]>>");
        var doc = PdfDocument.Open(file);
        doc.Form!.Flatten();
        string text = PageTests.Reachable(TestOutput.Record(doc.ToArray())).Text;
        Assert.DoesNotContain("GONE", text);
        Assert.Contains("KEPT", text);
    }

    // ---- fields and parts ---------------------------------------------------------------------------------

    [Fact]
    public static void AFieldGoesWhenAllItsPlacesWereOnTheRemovedPageAlsoWhenAnotherHadThemToo()
    {
        byte[] file = TwoPages("/AcroForm <</Fields [7 0 R 8 0 R 9 0 R]>>", "/Annots [9 0 R]", "/Annots [6 0 R]", "[6 0 R]", "<</Type /Annot /Subtype /Widget /Rect [0 0 9 9] /P 4 0 R /Parent 7 0 R>>",
            "<</T (GONE1) /FT /Tx /V (GONE) /Kids 5 0 R>>", "<</T (GONE2) /FT /Tx /V (GONE) /Kids 5 0 R>>", "<</Type /Annot /Subtype /Widget /Rect [0 0 9 9] /P 3 0 R /T (KEPT) /FT /Tx /V (KEPT)>>");
        Equal("KEPT", string.Join(' ', WithoutTheSecond(file).Form!.Fields.Select(field => field.Name)));
    }

    /// <summary>A program can write over the bytes of a long name between two calls: the field that comes next has the name as it is by then.</summary>
    [Fact]
    public static void ALongNameThatWasWrittenOverIsReadAgain()
    {
        static string Field(int page) => $"<</Type /Annot /Subtype /Widget /FT /Tx /T 5 0 R /Rect [0 0 9 9] /P {page} 0 R>>";
        var source = PdfDocument.Open(TwoPages("/AcroForm <</Fields [6 0 R 7 0 R]>>", "/Annots [6 0 R]", "/Annots [7 0 R]", $"(A{new string('n', 2_000)})", Field(3), Field(4)));
        var name = (PdfString)((PdfDictionary)source.Catalog.GetDict("AcroForm")!.GetArray("Fields")![0].Resolve()).Get("T")!;
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        name.Bytes[0] = (byte)'B';
        target.ImportPages(source, 1, 1);
        Equal("A B", string.Join(' ', target.Form!.Fields.Select(field => field.Name[..1])));
    }

    [Fact]
    public static void GroupsThatShareTheirButtonsKeepTheValuesOfThoseThatStay()
    {
        byte[] file = TwoPages("/AcroForm <</Fields [7 0 R 8 0 R 10 0 R]>>", "/Annots [6 0 R]", "/Annots [5 0 R]", "<</Type /Annot /Subtype /Widget /Rect [0 0 9 9] /P 4 0 R>>", "<</Type /Annot /Subtype /Widget /Rect [0 0 9 9] /P 3 0 R>>",
            "<</T (a) /FT /Btn /Ff 32768 /Kids 9 0 R /Opt 11 0 R>>", "<</T (b) /FT /Btn /Ff 32768 /Kids 9 0 R /Opt 11 0 R>>", "[5 0 R 6 0 R]", "<</T (c) /FT /Btn /Ff 32768 /Kids 9 0 R /Opt [(GONE) (KEPT c)]>>", "[(GONE) (KEPT)]");
        var fields = WithoutTheSecond(file).Catalog.GetDict("AcroForm")!.GetArray("Fields")!;
        Equal("a:KEPT:1 b:KEPT:1 c:KEPT c:1", string.Join(' ', fields.Items.Select(item => (PdfDictionary)item.Resolve())
            .Select(field => $"{field.GetText("T")}:{string.Join(',', field.GetArray("Opt")!.Items.Select(value => ((PdfString)value.Resolve()).ToText()))}:{field.GetArray("Kids")!.Count}")));
    }

    /// <summary>Parts of a print job that share the list of the parts in them, or a list in it: all go with the last page of these, and stay with one of them. One that is in its own list does not stay for that.</summary>
    [Theory, InlineData("9 0 R", ""), InlineData("[10 0 R]", ""), InlineData("9 0 R", "7 0 R"), InlineData("9 0 R", "6 0 R"), InlineData("[10 0 R]", "6 0 R")]
    public static void PartsThatShareTheirPartsGoTogether(string list, string beside)
    {
        bool gone = beside != "6 0 R";
        string text = gone ? "GONE" : "KEPT";
        byte[] file = TwoPages("/DPartRoot <</Type /DPartRoot /DPartRootNode 5 0 R>>", "/DPart 6 0 R", "/DPart 11 0 R", "<</Type /DPart /DParts [[6 0 R 7 0 R 8 0 R]]>>", "<</Type /DPart /Start 3 0 R /DPM <</To (KEPT)>>>>",
            $"<</Type /DPart /DParts {list} /DPM <</To ({text})>>>>", $"<</Type /DPart /DParts {list} /DPM <</To ({text})>>>>", "[10 0 R]", $"[11 0 R {beside}]", "<</Type /DPart /Start 4 0 R /DPM <</To (GONE)>>>>");
        var groups = WithoutTheSecond(file).Catalog.GetDict("DPartRoot")!.GetDict("DPartRootNode")!.GetArray("DParts")!;
        Equal(gone ? 1 : 3, ((PdfArray)groups[0]).Count, "parts:");
    }

    // ---- flattening ---------------------------------------------------------------------------------------

    private const string Field = "<</Type /Annot /Subtype /Widget /FT /Tx /T (name) /V (shown) /DA (/Helv 9 Tf 0 g) /Rect [10 10 99 30] /P 3 0 R /F 4>>";

    /// <summary>Tags of both pages share a list with a field in it. One gets what the field shows, and all keep their other content.</summary>
    [Fact]
    public static void TagsThatShareAListWithAFieldKeepTheRestOfIt()
    {
        byte[] file = TwoPages(Root + " /AcroForm <</Fields [6 0 R] /DR <</Font <</Helv <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>>>>>>>", "/Annots [6 0 R]", "",
            ["<</Type /StructTreeRoot /K [8 0 R 9 0 R 10 0 R 11 0 R]>>", Field, "[0 <</Type /OBJR /Obj 6 0 R>> 5]",
            .. Enumerable.Range(0, 4).Select(i => $"<</Type /StructElem /S /P /P 5 0 R /T (t{i}) /ActualText (GONE) /Pg {3 + i % 2} 0 R /K 7 0 R>>")]);
        var doc = PdfDocument.Open(file);
        doc.Form!.Flatten();
        byte[] saved = TestOutput.Record(doc.ToArray());
        Assert.DoesNotContain("GONE", PageTests.Reachable(saved).Text);
        // The drawing is content of the first page, with the number after the highest there, in the tag that is looked at first: the last.
        Equal("t0(0 5) t1(0 5) t2(0 5) t3(0 m6 5)", Tags(PdfDocument.Open(saved)));
    }

    /// <summary>
    /// The tag of a hidden field goes, and a tag of a form that held nothing else goes with it, wherever it stands: with a
    /// shared list, one is met before what is in the list.
    /// </summary>
    [Fact]
    public static void ATagOfAFormGoesWithWhatWasInTheListItShares()
    {
        byte[] file = TwoPages(Root + " /AcroForm <</Fields [6 0 R]>>", "/Annots [6 0 R]", "", "<</Type /StructTreeRoot /K [8 0 R 9 0 R 12 0 R]>>", Field.Replace("/F 4", "/F 2"), "[11 0 R]",
            "<</Type /StructElem /S /Form /T (GONE a) /Pg 3 0 R /K 7 0 R>>", "<</Type /StructElem /S /Sect /T (KEPT) /Pg 3 0 R /K [0 10 0 R]>>", "<</Type /StructElem /S /Form /T (GONE b) /Pg 3 0 R /K 7 0 R>>",
            "<</Type /StructElem /S /Form /T (GONE c) /Pg 3 0 R /K <</Type /OBJR /Obj 6 0 R>>>>", "<</Type /StructElem /S /Form /T (GONE d) /Pg 3 0 R /K 7 0 R>>");
        var doc = PdfDocument.Open(file);
        doc.Form!.Flatten();
        byte[] saved = TestOutput.Record(doc.ToArray());
        Equal("KEPT(0)", Tags(PdfDocument.Open(saved)));
        Assert.DoesNotContain("GONE", PageTests.Reachable(saved).Text);
    }

    // ---- lists of resources -------------------------------------------------------------------------------

    private const int Long = 300;

    /// <summary>Three pages with one list of colours, which is long, and one of forms: the first page shows one of them, and the others another.</summary>
    private static byte[] Colours()
    {
        static string Page(int content) => $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources 6 0 R /Contents {content} 0 R>>";
        static string Shows(string mark) => RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", Encoding.ASCII.GetBytes($"% {mark}\n"));
        return RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3>>", Page(9), Page(10), Page(10),
            $"<</ColorSpace <<{string.Concat(Enumerable.Range(0, Long).Select(i => $"/C{i} [/CalGray <</WhitePoint [1 1 1]>>] "))}>> /XObject <</X0 7 0 R /X1 8 0 R>>>>",
            Shows("KEPT"), Shows("GONE"), RawPdf.Stream("", "/X0 Do /C1 cs"u8.ToArray()), RawPdf.Stream("", "/X1 Do /C1 cs"u8.ToArray()));
    }

    private static PdfDictionary ColoursOf(PdfRef form) => ((PdfStream)form.Value).Dictionary.GetDict("Resources")!.GetDict("ColorSpace")!;

    /// <summary>The forms of pages that share a long list have one from the second page on, until the list changes. What was drawn before stays as it was.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void PagesThatAreDrawnHaveALongListOnceUntilItChanges(bool same)
    {
        var source = PdfDocument.Open(Colours());
        var target = same ? source : new PdfDocument();
        PdfDictionary Draw(int page) => ColoursOf(target.FormOf(source.Pages[page]).Form);
        var (alone, first, second) = (Draw(0), Draw(1), Draw(2));
        Assert.Same(first, second);
        Assert.NotSame(alone, first);
        Equal(Long, first.Entries.Count, "colours:");

        var list = source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("ColorSpace")!;
        list["New"] = new PdfName("DeviceRGB");
        var third = Draw(0);
        True(third.ContainsKey("New") && !first.ContainsKey("New"), "the new colour is in what is drawn now, and not in what was drawn before");
        True(Draw(1).ContainsKey("New") && Draw(2).ContainsKey("New") && !second.ContainsKey("New"), "also where it is shared");
        list["C5"] = new PdfName("DeviceCMYK");
        Equal("DeviceCMYK PdfArray", $"{(Draw(1).Get("C5") as PdfName)?.Value} {third.Get("C5")!.GetType().Name}");
        // What stands in an entry is shared within a document, and copied into another.
        if (same) return;
        ((PdfArray)source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("ColorSpace")!["C6"]!).Items[0] = new PdfName("Lab");
        foreach (var page in source.Pages) page.Dictionary["Group"] = new PdfDictionary { ["S"] = new PdfName("Transparency") };
        Equal("Lab Lab Lab CalGray", string.Join(' ', new[] { Draw(0), Draw(1), Draw(2), third }.Select(colours => ((PdfName)((PdfArray)colours["C6"]!)[0]).Value)));
    }

    /// <summary>
    /// A program that was given a list before the first page came can write into its entries between two pages, at any depth, and each page has what
    /// the list says by then: what was taken out of it does not come from a copy kept for pages before.
    /// </summary>
    [Theory, InlineData(false, false), InlineData(true, false), InlineData(false, true), InlineData(true, true)]
    public static void WhatIsWrittenIntoALongListBetweenTwoPagesCounts(bool import, bool cut)
    {
        static string Page(int content) => $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources 4 0 R /Contents {content} 0 R>>";
        string all = string.Concat(Enumerable.Range(0, Long).Select(i => $"/G{i} gs "));
        var source = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Kids [{string.Join(' ', Enumerable.Range(5, 6).Select(i => $"{i} 0 R"))}] /Count 6>>", RawPdf.Stream("", Encoding.ASCII.GetBytes(all)),
            $"<</ExtGState <<{string.Concat(Enumerable.Range(0, Long).Select(i => $"/G{i} <</LW 1 /D [[(at-0) 1] 0]>> "))}{(cut ? "/Unused <<>>" : "")}>>>>", .. Enumerable.Repeat(Page(3), 6)]));
        var target = new PdfDocument();
        string Next(int page)
        {
            var resources = import ? target.ImportPages(source, page, 1)[0].Dictionary.GetDict("Resources")! : ((PdfStream)target.FormOf(source.Pages[page]).Form.Value).Dictionary.GetDict("Resources")!;
            var state = resources.GetDict("ExtGState")!.GetDict("G7")!;
            return Encoding.ASCII.GetString(((PdfString)((PdfArray)state.GetArray("D")![0])[0]).Bytes) + "/" + state.GetInt("LW");
        }
        var first = $"{Next(0)} {Next(1)}";
        var given = source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("ExtGState")!.GetDict("G7")!;
        var text = (PdfString)((PdfArray)given.GetArray("D")![0])[0];
        // Only the first of these comes after something was handed out.
        string[] results = ["", "", "", ""];
        for (int i = 0; i < 4; i++)
        {
            if (i == 0) given["LW"] = new PdfNumber(i + 2L); else text.Bytes[3] = (byte)('0' + i);
            results[i] = Next(i + 2);
        }
        Equal("at-0/1 at-0/1 at-0/2 at-1/2 at-2/2 at-3/2", $"{first} {string.Join(' ', results)}");
    }

    /// <summary>Pages with one long list have only what each of them shows: by other content, and for an import by an annotation, whose look takes its names from the page.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void PagesThatNameMuchOfOneListHaveOnlyWhatEachShows(bool import)
    {
        string all = string.Concat(Enumerable.Range(0, Long).Select(i => $"/F{i} 9 Tf "));
        static string Form(string content) => RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", Encoding.ASCII.GetBytes(content));
        static string Page(int content, string more = "") => $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources 8 0 R /Contents {content} 0 R {more}>>";
        var source = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R 6 0 R 7 0 R] /Count 5>>",
            Page(9), Page(10), Page(9, "/Annots [<</Type /Annot /Subtype /Stamp /Rect [0 0 9 9] /AP <</N 14 0 R>>>>]"), Page(9), Page(10),
            $"<</Font <<{string.Concat(Enumerable.Range(0, Long).Select(i => $"/F{i} 13 0 R "))}>> /XObject <</A 11 0 R /B 12 0 R>>>>", RawPdf.Stream("", Encoding.ASCII.GetBytes(all + "/A Do")), RawPdf.Stream("", Encoding.ASCII.GetBytes(all + "/B Do")),
            Form("% A"), Form("% B"), "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", Form("/B Do")));
        var target = new PdfDocument();
        Equal(import ? "A B AB A B" : "A B A A B", string.Join(' ', Enumerable.Range(0, 5).Select(which =>
        {
            var resources = import ? target.ImportPages(source, which, 1)[0].Dictionary.GetDict("Resources")! : ((PdfStream)target.FormOf(source.Pages[which]).Form.Value).Dictionary.GetDict("Resources")!;
            return string.Concat(resources.GetDict("XObject")!.Entries.Keys.Order());
        })));
        Equal(import ? 3 : 2, source.UsedByItsPages!.Found, "times found:");
    }

    /// <summary>What was found of a page of a file as it was opened is not used once the program has the file in hand: content that names another form, and a form that draws another.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void WhatAPageUsesIsFoundAgainOnceTheSourceWasTouched(bool import)
    {
        string all = string.Concat(Enumerable.Range(0, Long).Select(i => $"/F{i} 9 Tf "));
        static string Form(string content) => RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", Encoding.ASCII.GetBytes(content));
        const string page = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources 6 0 R /Contents 7 0 R>>";
        var source = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R 12 0 R] /Count 4>>", page, page, page,
            $"<</Font <<{string.Concat(Enumerable.Range(0, Long).Select(i => $"/F{i} 8 0 R "))}>> /XObject <</X 9 0 R /A 10 0 R /B 11 0 R>>>>", RawPdf.Stream("", Encoding.ASCII.GetBytes(all + "/X Do")),
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", Form("/A Do"), Form("% A"), Form("% B"), page));
        var target = new PdfDocument();
        string Next(int which)
        {
            var resources = import ? target.ImportPages(source, which, 1)[0].Dictionary.GetDict("Resources")! : ((PdfStream)target.FormOf(source.Pages[which]).Form.Value).Dictionary.GetDict("Resources")!;
            return string.Concat(resources.GetDict("XObject")!.Entries.Keys.Order());
        }
        string before = $"{Next(0)} {Next(1)}";
        Equal(1, source.UsedByItsPages!.Found, "times found:");
        // One reference that the program keeps: what it is given later leaves no sign.
        var shown = (PdfRef)source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!["X"]!;
        string Draws(int which, string content)
        {
            shown.Value = new PdfStream(new PdfDictionary { ["Subtype"] = new PdfName("Form") }, Encoding.ASCII.GetBytes(content));
            return Next(which);
        }
        Equal("AX AX BX AX", $"{before} {Draws(2, "/B Do")} {Draws(3, "/A Do")}");
    }

    /// <summary>Pages that come one by one take what they show of the shared forms, and from the second on have the long list beside these once.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void PagesThatAreImportedHaveALongListOnce(bool touched)
    {
        var source = PdfDocument.Open(Colours());
        if (touched) _ = source.Catalog;
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        Assert.DoesNotContain("GONE", PageTests.Reachable(target.ToArray()).Text);
        target.ImportPages(source, 1, 1);
        target.ImportPages(source, 2, 1);
        var lists = PdfDocument.Open(TestOutput.Record(target.ToArray())).Pages.Select(page => page.Dictionary.GetDict("Resources")!).ToList();
        Assert.Same(lists[1].GetDict("ColorSpace"), lists[2].GetDict("ColorSpace"));
        Equal($"{Long} X0 X1 X1", $"{lists[0].GetDict("ColorSpace")!.Entries.Count} {string.Join(' ', lists.Select(list => list.GetDict("XObject")!.Entries.Keys.Single()))}");
        // A colour that the source gets now comes with a page that is imported now.
        source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("ColorSpace")!["New"] = new PdfName("DeviceRGB");
        target.ImportPages(source, 0, 3);
        Equal("False False False True True True", string.Join(' ', target.Pages.Select(page => page.Dictionary.GetDict("Resources")!.GetDict("ColorSpace")!.ContainsKey("New"))));
    }

    /// <summary>
    /// Pages that draw one form, each with a list of its own: the form is read once, and the names that it has not itself are those of each page.
    /// One form has no resources, and one has a list that lacks the name.
    /// </summary>
    [Theory]
    [InlineData("", "/Bg1", false), InlineData("/Resources <</XObject <<>>>>", "/Bg2", false), InlineData("", "/Bg1", true), InlineData("/Resources <</XObject <<>>>>", "/Bg2", true)]
    public static void AFormThatPagesShareTakesFromEachPageWhatItLacks(string own, string name, bool import)
    {
        static string Form(string content, string entries = "") => RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9] " + entries, Encoding.ASCII.GetBytes(content));
        string Page(string list) => $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <</XObject {list}>> /Contents 6 0 R>>";
        // Every list is one that a page has that does not come, so an import cuts it too.
        string[] lists = [$"<<{name} 7 0 R /N 8 0 R /A 8 0 R /B 9 0 R>>", $"<<{name} 7 0 R /N 9 0 R /A 8 0 R /B 9 0 R>>", $"<<{name} 7 0 R /N 10 0 R /A 8 0 R /B 9 0 R>>"];
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R 14 0 R 15 0 R 16 0 R] /Count 6>>", Page("11 0 R"), Page("12 0 R"), Page("13 0 R"),
            RawPdf.Stream("", Encoding.ASCII.GetBytes(name + " Do")), Form("/N Do", own), Form("% MARK-A"), Form("% MARK-B"), Form("/B Do"), .. lists, Page("11 0 R"), Page("12 0 R"), Page("13 0 R")]);
        var source = PdfDocument.Open(file);
        string One(int page)
        {
            var target = new PdfDocument();
            if (import) target.ImportPages(source, page, 1); else target.AddPage().Graphics.DrawPage(source.Pages[page], 0, 0, 100);
            string text = PageTests.Reachable(TestOutput.Record(target.ToArray())).Text;
            return $"{(text.Contains("MARK-A") ? "A" : "")}{(text.Contains("MARK-B") ? "B" : "")}";
        }
        Equal("A B B A B B", string.Join(' ', Enumerable.Range(0, 6).Select(One)));
    }

    /// <summary>A form that the program made out of bytes that it keeps can say something else for the next page, without a sign of that.</summary>
    [Fact]
    public static void AFormThatTheProgramWritesOverIsReadAgain()
    {
        static string Form(string content) => RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", Encoding.ASCII.GetBytes(content));
        const string page = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <</XObject <</X 6 0 R /A 7 0 R /B 8 0 R>>>> /Contents 5 0 R>>";
        var source = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>", page, page, RawPdf.Stream("", "/X Do"u8.ToArray()), Form("/A Do"), Form("% A"), Form("% B")));
        byte[] bytes = "/A Do"u8.ToArray();
        ((PdfRef)source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!["X"]!).Value = new PdfStream(new PdfDictionary { ["Subtype"] = new PdfName("Form") }, bytes);
        var target = new PdfDocument();
        string Draws(int which) => string.Concat(((PdfStream)target.FormOf(source.Pages[which]).Form.Value).Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Keys.Order());
        string first = Draws(0);
        bytes[1] = (byte)'B';
        Equal("AX BX", $"{first} {Draws(1)}");
    }

    /// <summary>
    /// Pages 0 to 3 share a list and pages 4 and 5 have another, in which X is a form that draws something else. All begin with one long content.
    /// Pages 0 and 1 go on with a stream each. Page 2 has an annotation, and page 3 is the same without it.
    /// </summary>
    private static PdfDocument AlmostTheSame()
    {
        static string Form(string content) => RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", Encoding.ASCII.GetBytes(content));
        static string Page(string contents, int list = 9, string more = "") => $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources {list} 0 R /Contents {contents} {more}>>";
        static string List(int x) => $"<</Font <<{string.Concat(Enumerable.Range(0, Long).Select(i => $"/F{i} 14 0 R "))}>> /XObject <</X {x} 0 R /A 17 0 R /B 18 0 R>>>>";
        return PdfDocument.Open(RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R 6 0 R 7 0 R 8 0 R] /Count 6>>",
            Page("[11 0 R 12 0 R]"), Page("[11 0 R 13 0 R]"), Page("11 0 R", more: "/Annots 19 0 R"), Page("11 0 R"), Page("11 0 R", 10), Page("11 0 R", 10),
            List(15), List(16), RawPdf.Stream("", Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, Long).Select(i => $"/F{i} 9 Tf ")) + "/X Do ")),
            RawPdf.Stream("", "/A Do"u8.ToArray()), RawPdf.Stream("", "/B Do"u8.ToArray()), "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", Form("% X"), Form("/B Do"), Form("% A"), Form("% B"),
            "[<</Type /Annot /Subtype /Stamp /Rect [0 0 9 9] /AP <</N 20 0 R>>>>]", Form("/B Do")));
    }

    /// <summary>The forms that a page of the source brings into a document, drawn or imported.</summary>
    private static string Brings(PdfDocument source, int page, bool import)
    {
        var target = new PdfDocument();
        var resources = import ? target.ImportPages(source, page, 1)[0].Dictionary.GetDict("Resources")! : ((PdfStream)target.FormOf(source.Pages[page]).Form.Value).Dictionary.GetDict("Resources")!;
        return string.Concat(resources.GetDict("XObject")!.Entries.Keys.Order());
    }

    /// <summary>Two pages begin with the same stream and go on with another one: what the first uses is not what the second does.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void PagesThatOnlyBeginWithTheSameContent(bool import)
    {
        var (source, turned) = (AlmostTheSame(), AlmostTheSame());
        Equal("AX BX, BX AX", $"{Brings(source, 0, import)} {Brings(source, 1, import)}, {Brings(turned, 1, import)} {Brings(turned, 0, import)}");
    }

    /// <summary>One content with two lists of resources, in which a name of it leads to different forms.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void PagesWithOneContentAndTwoLists(bool import)
    {
        var (source, turned) = (AlmostTheSame(), AlmostTheSame());
        // The annotation of page 2 draws B, and is not drawn with its page.
        int first = import ? 3 : 2;
        Equal("X BX, BX X", $"{Brings(source, first, import)} {Brings(source, 4, import)}, {Brings(turned, 4, import)} {Brings(turned, first, import)}");
    }

    /// <summary>
    /// A drawn page comes without its annotations and an imported one with them, so neither takes what was found for the other, whichever
    /// comes first, also for a page that has none: page 2 has one, which draws B, and page 3 is the same without it.
    /// </summary>
    [Theory, InlineData(2, "X", "BX"), InlineData(3, "X", "X")]
    public static void DrawingAndImportingDoNotShareWhatWasFound(int page, string drawn, string imported)
    {
        var (source, turned) = (AlmostTheSame(), AlmostTheSame());
        Equal($"{drawn} {imported}, {imported} {drawn}", $"{Brings(source, page, false)} {Brings(source, page, true)}, {Brings(turned, page, true)} {Brings(turned, page, false)}");
        Equal("2 2", $"{source.UsedByItsPages!.Found} {turned.UsedByItsPages!.Found}", "times found:");
    }
}

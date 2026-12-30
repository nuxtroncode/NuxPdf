using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-172. A small file can have thousands of pages, tags, fields or nodes that name one list of thousands. What is done
/// with them costs what the file has, and not the list again for each of them: 100 KB took seconds, or all memory there was.
/// </summary>
public static class SharedListCostTests
{
    private const int MB = 1 << 20, Count = 20_000;
    private const string Widget = "/Type /Annot /Subtype /Widget /Rect [0 0 9 9]";

    private static string Refs(int first, int count) => string.Join(' ', Enumerable.Range(first, count).Select(i => $"{i} 0 R"));
    private static string Times(string what, int count = Count) => string.Concat(Enumerable.Repeat(what + " ", count));

    /// <summary>Two pages, 3 and 4. The objects given are numbered from 5, and after them come as many as asked for of one kind.</summary>
    private static byte[] File(string catalog, string first, string[] more, int count, Func<int, string> each) => RawPdf.Build("/Root 1 0 R",
    [
        $"<</Type /Catalog /Pages 2 0 R {catalog}>>", "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> {first}>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>>>>", .. more, .. Enumerable.Range(0, count).Select(each),
    ]);

    /// <summary>
    /// The time is that of the thread. The longest takes a third of the limit; before, it was more than twice the limit. Beside the other
    /// tests one run can take nearly three times as long as the next, as the thread also collects what they have left. So a run that is
    /// over the limit gets a second one, and work that has really become slower is over it both times.
    /// </summary>
    private static byte[] Costs(string what, Func<byte[]> work, int most = 100)
    {
        byte[] result = [];
        var (seconds, bytes) = ThreadCpu.Cost(() => result = work());
        if (seconds >= 2) seconds = Math.Min(seconds, ThreadCpu.Cost(() => result = work()).Seconds);
        True(seconds < 2 && bytes < (long)most * MB, $"{what} took {seconds:0.0} s and {bytes / MB} MB, and may take 2 s and {most} MB");
        return result;
    }

    private static byte[] WithoutAPage(byte[] file, int page)
    {
        var doc = PdfDocument.Open(file);
        doc.RemovePage(page);
        return doc.ToArray();
    }

    [Theory, InlineData(3), InlineData(4)]
    public static void TagsThatShareAListOfContent(int page)
    {
        // Every second tag is on the other page.
        byte[] file = File("/StructTreeRoot 5 0 R", "", [$"<</Type /StructTreeRoot /K [{Refs(7, Count)}]>>", $"[{Times("0")} <</Type /MCR /Pg 3 0 R /MCID 1>> <</Type /MCR /Pg 4 0 R /MCID 1>>]"], Count, i => $"<</Type /StructElem /S /P /Pg {3 + i % 2} 0 R /K 6 0 R>>");
        var kids = PdfDocument.Open(Costs("removing a page", () => WithoutAPage(file, page - 3))).Catalog.GetDict("StructTreeRoot")!.GetArray("K")!;
        Equal($"{Count} {Count + 1} 1", $"{kids.Count} {string.Join(' ', kids.Items.Take(2).Select(tag => ((PdfDictionary)tag.Resolve()).GetArray("K")!.Count).OrderDescending())}");
    }

    [Fact]
    public static void TagsOfARemovedPageThatShareAList()
    {
        byte[] file = File("/StructTreeRoot 5 0 R", "", [$"<</Type /StructTreeRoot /K [{Refs(7, Count)}]>>", $"[{Times("0")}]"], Count, _ => "<</Type /StructElem /S /P /Pg 4 0 R /K 6 0 R>>");
        True(Costs("removing a page", () => WithoutAPage(file, 1)).Length < 1_000, "no tag is left");
    }

    [Theory, InlineData("0"), InlineData("<</Type /OBJR /Obj 5 0 R>>")]
    public static void TagsThatShareAListWithAFieldAreFlattened(string kid)
    {
        byte[] file = File("/AcroForm <</Fields [5 0 R] /DA (/Helv 9 Tf 0 g) /DR <</Font <</Helv <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>>>>>>> /StructTreeRoot 6 0 R", "/Annots [5 0 R]",
            [$"<<{Widget} /T (f) /FT /Tx /V (a) /P 3 0 R>>", $"<</Type /StructTreeRoot /K [{Refs(8, Count)}]>>", $"[{Times(kid)} <</Type /OBJR /Obj 5 0 R>>]"], Count, _ => "<</Type /StructElem /S /P /Pg 3 0 R /K 7 0 R>>");
        Costs("flattening", () =>
        {
            var doc = PdfDocument.Open(file);
            doc.Form.Flatten();
            return doc.ToArray();
        });
    }

    [Fact]
    public static void ActionsThatShareAListOfFieldsAreTidied()
    {
        const int count = 2 * Count;
        byte[] file = File($"/AcroForm <</Fields [5 0 R]>> /Mine [{Refs(7, count)}]", "/Annots [5 0 R]", [$"<<{Widget} /T (f) /FT /Tx /P 3 0 R>>", $"[5 0 R {Times("(a)", count)}]"], count, _ => "<</S /Hide /T 6 0 R>>");
        byte[] saved = Costs("flattening", () =>
        {
            var doc = PdfDocument.Open(file);
            doc.Form.Flatten();
            return doc.ToArray();
        });
        Equal(count, ((PdfDictionary)PdfDocument.Open(saved).Catalog.GetArray("Mine")![0]).GetArray("T")!.Count, "names that stay:");
    }

    [Fact]
    public static void NodesThatShareAListOfNames()
    {
        byte[] file = File("/Names <</Dests 5 0 R>>", "", [$"<</Kids [{Refs(8, Count)}]>>", $"[{Times("(a) 7 0 R")}]", "[3 0 R /Fit]"], Count, _ => "<</Names 6 0 R>>");
        Costs("removing a page", () => WithoutAPage(file, 1));
    }

    /// <summary>In a source that is as it was opened, and in one that is read anew in each call.</summary>
    [Fact]
    public static void FieldsThatShareTheirPlaces()
    {
        byte[] file = File($"/AcroForm <</Fields [{Refs(7, Count)}]>>", "/Annots [6 0 R]", [$"[{Times("6 0 R")}]", $"<<{Widget} /P 3 0 R>>"], Count, i => $"<</T (f{i}) /FT /Tx /Kids 5 0 R>>");
        foreach (bool touched in new[] { false, true })
            Costs("importing a page", () =>
            {
                var source = PdfDocument.Open(file);
                if (touched) _ = source.Catalog;
                var target = new PdfDocument();
                target.ImportPages(source, 0, 1);
                return target.ToArray();
            });
        Costs("removing a page", () => WithoutAPage(file, 1));
        True(PdfDocument.Open(Costs("removing the page with the fields", () => WithoutAPage(file, 0))).Form.Fields.Count == 0, "no field is left");
    }

    /// <summary>
    /// Fields that have one long name, or take one long setting from their form, in two documents. Those of the second come
    /// under another name. Each text is in the merged file once.
    /// </summary>
    [Fact]
    public static void FieldsThatShareALongTextAreMerged()
    {
        const int count = 300;
        string name = new('N', 100_000);
        byte[] names = File($"/AcroForm <</Fields [{Refs(6, count)}]>>", $"/Annots [{Refs(6, count)}]", [$"({name})"], count, _ => $"<</T 5 0 R {Widget} /FT /Tx /P 3 0 R>>");
        var fields = PdfDocument.Open(Costs("merging", () => PdfDocument.Merge(PdfDocument.Open(names), PdfDocument.Open(names)).ToArray(), 60)).Catalog.GetDict("AcroForm")!.GetArray("Fields")!;
        Equal($"{count} {name} {count} {name}_2", string.Join(' ', fields.Items.Select(item => ((PdfDictionary)item.Resolve()).GetText("T")).GroupBy(t => t).Select(group => $"{group.Count()} {group.Key}")));

        byte[] looks = File($"/AcroForm <</Fields [{Refs(6, count)}] /DA (/Helv 9 Tf {Times("0 g", 25_000)}) /DR <</Font <</Helv 5 0 R>>>>>>", $"/Annots [{Refs(6, count)}]", ["<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>"], count, i => $"<</T (f{i}) {Widget} /FT /Tx /P 3 0 R>>");
        var merged = PdfDocument.Open(Costs("merging", () => PdfDocument.Merge(PdfDocument.Open(looks), PdfDocument.Open(looks)).ToArray(), 60));
        Equal(2 * count, merged.Form.Fields.Count, "fields:");
    }

    /// <summary>
    /// Pages with one list of colours, named by each or in resources that all have, one with a long text in it, and a list of
    /// forms of which each page uses all but one: drawn on pages of another document and of their own, and imported one by one.
    /// </summary>
    [Theory]
    [InlineData("kind", "")]
    [InlineData("whole", "")]
    [InlineData("text", "")]
    [InlineData("forms", "")]
    [InlineData("whole", "/XObject <</Unused 5 0 R>>")]
    public static void PagesThatShareALongList(string how, string beside)
    {
        const int count = 2_000;
        string colours = $"<<{string.Concat(Enumerable.Range(0, count).Select(i => $"/C{i} /DeviceRGB "))}>>";
        string content = how == "forms" ? string.Concat(Enumerable.Range(0, count).Select(i => $"/X{i} Do ")) : "0 0 1 1 re f";
        string list = how switch
        {
            "kind" => colours,
            "whole" => $"<</ColorSpace {colours} {beside}>>",
            "text" => $"<</C [/Indexed /DeviceRGB 1 ({new string('a', 100_000)})]>>",
            _ => $"<</XObject <<{string.Concat(Enumerable.Range(0, count).Select(i => $"/X{i} 5 0 R "))} /Unused 5 0 R>>>>",
        };
        string resources = how is "kind" or "text" ? "<</ColorSpace 4 0 R>>" : "4 0 R";
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Kids [{Refs(6, count)}] /Count {count}>>", RawPdf.Stream("", System.Text.Encoding.ASCII.GetBytes(content)), list,
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", []), .. Enumerable.Repeat($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Contents 3 0 R /Resources {resources}>>", count)]);

        // The content is read for each page, which this is not about: so of these only what is kept is looked at.
        if (how != "forms")
        {
            Costs("drawing the pages in another document", () => Drawn(new PdfDocument(), PdfDocument.Open(file)));
            Costs("drawing the pages in their own document", () => PdfDocument.Open(file) is var doc ? Drawn(doc, doc) : []);
        }
        else True(Drawn(new PdfDocument(), PdfDocument.Open(file)).Length < 12 * MB, "the list is in the file once");
        if (beside == "") return;
        Costs("importing the pages one by one", () =>
        {
            var (source, target) = (PdfDocument.Open(file), new PdfDocument());
            for (int i = 0; i < count; i++) target.ImportPages(source, i, 1);
            return target.ToArray();
        }, 150);

        static byte[] Drawn(PdfDocument target, PdfDocument source)
        {
            foreach (var page in source.Pages.Take(count).ToList()) target.AddPage().Graphics.DrawPage(page, 0, 0, 100);
            return target.ToArray();
        }
    }

    /// <summary>Pages with one list of fonts, and one content that names each of these: drawn, and imported one by one into one document. The second time the list has a font more that nothing names.</summary>
    [Theory, InlineData(""), InlineData("/Unused 5 0 R")]
    public static void PagesThatShareAListAndAContentThatUsesIt(string unused)
    {
        const int count = 3_000;
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Kids [{Refs(6, count)}] /Count {count}>>",
            RawPdf.Stream("", System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, count).Select(i => $"/F{i} 1 Tf ")))), $"<</Font <<{string.Concat(Enumerable.Range(0, count).Select(i => $"/F{i} 5 0 R "))}{unused}>>>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", .. Enumerable.Repeat("<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Contents 3 0 R /Resources 4 0 R>>", count)]);
        var drawn = PdfDocument.Open(file);
        var into = new PdfDocument();
        foreach (var page in drawn.Pages) into.AddPage().Graphics.DrawPage(page, 0, 0, 100);
        Equal(1, drawn.UsedByItsPages!.Found, "times found:");
        PdfDocument imported = null!;
        Costs("importing the pages one by one", () =>
        {
            imported = PdfDocument.Open(file);
            var target = new PdfDocument();
            for (int i = 0; i < count; i++) target.ImportPages(imported, i, 1);
            return target.ToArray();
        }, 150);
    }

    /// <summary>
    /// Pages that draw one large form, as the background of a firm often is, or that have one pattern, glyph or soft mask, each page with a content and a list of its own.
    /// The last form has a list of its own and names very much that is in no list: there the pages share theirs.
    /// </summary>
    [Theory, InlineData("form"), InlineData("pattern"), InlineData("glyph"), InlineData("mask"), InlineData("names")]
    public static void PagesThatDrawOneLargeForm(string kind)
    {
        const int count = 1_000;
        const string form = "/Type /XObject /Subtype /Form /BBox [0 0 300 300]";
        var (entries, list, use) = kind switch
        {
            "pattern" => ("/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 300 300] /XStep 300 /YStep 300 /Resources <<>>", "/Pattern <</Bg 3 0 R>>", "/Pattern cs /Bg scn 0 0 9 9 re f"),
            "glyph" => ("", "/Font <</Bg <</Type /Font /Subtype /Type3 /FontBBox [0 0 1 1] /FontMatrix [1 0 0 1 0 0] /FirstChar 97 /LastChar 97 /Widths [1] /Encoding <</Differences [97 /a]>> /CharProcs <</a 3 0 R>>>>>>", "BT /Bg 9 Tf (a) Tj ET"),
            "mask" => (form + " /Group <</S /Transparency>>", "/ExtGState <</Bg <</SMask <</S /Luminosity /G 3 0 R>>>>>>", "/Bg gs"),
            "names" => (form + " /Resources <<>>", "/XObject <</Bg 3 0 R>>", "/Bg Do"),
            _ => (form, "/XObject <</Bg 3 0 R>>", "/Bg Do"),
        };
        string content = kind == "names" ? string.Concat(Enumerable.Range(0, 50_000).Select(i => $"/n{i} gs ")) : "1 0 d0 " + Times("1 g", 500_000);
        bool one = kind == "names";
        byte[] file = RawPdf.Build("/Root 1 0 R", ["<</Type /Catalog /Pages 2 0 R>>", $"<</Type /Pages /Kids [{Refs(6, count)}] /Count {count}>>", RawPdf.Stream(entries, System.Text.Encoding.ASCII.GetBytes(content)), $"<<{list}>>",
            RawPdf.Stream("", System.Text.Encoding.ASCII.GetBytes(use)), .. Enumerable.Range(0, count).Select(i => $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources {(one ? "4 0 R" : $"<<{list}>>")} /Contents {(one ? 5 : 6 + count + i)} 0 R>>"),
            .. Enumerable.Range(0, one ? 0 : count).Select(i => RawPdf.Stream("", System.Text.Encoding.ASCII.GetBytes($"{use} {i} w")))]);
        Costs("drawing the pages", () =>
        {
            var target = new PdfDocument();
            foreach (var page in PdfDocument.Open(file).Pages) target.AddPage().Graphics.DrawPage(page, 0, 0, 100);
            return target.ToArray();
        });
    }
}

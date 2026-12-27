using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-166. Pages of a file can share one list of resources, which then names what all of them show. A part made of
/// some of the pages, and a file after pages were removed, held the pictures, forms and layers of the others as well.
/// </summary>
public static class SharedListTests
{
    private const string Form = "/Type /XObject /Subtype /Form /BBox [0 0 100 100]";

    /// <summary>A file of the objects given, each by a name: <c>@name</c> stands for a reference to it. The first is the catalog.</summary>
    private static byte[] Make(IEnumerable<(string Name, string Body)> objects)
    {
        var all = objects.ToList();
        var number = all.Select((one, i) => (one.Name, i)).ToDictionary(one => one.Name, one => one.i + 1);
        return RawPdf.Build("/Root 1 0 R", [.. all.Select(one => Regex.Replace(one.Body, @"@(\w+)", at => $"{number[at.Groups[1].Value]} 0 R"))]);
    }

    private static string Stream(string entries, string data) => RawPdf.Stream(entries, Encoding.Latin1.GetBytes(data));

    /// <summary>A form with compressed content, in digits, as <see cref="Make"/> would take a byte for the start of a name.</summary>
    private static string Packed(string data) => Stream(Form + " /Filter [/ASCIIHexDecode /FlateDecode]", Convert.ToHexString(NuxPdf.IO.Filters.Deflate(Encoding.Latin1.GetBytes(data))) + ">");

    /// <summary>What a page shows, and what it needs for that: its content, in one stream or several, entries of the page, objects, and entries of each kind of resources.</summary>
    private sealed record Shown(string What, string[] Content, (string Name, string Body)[] Objects, params (string Kind, string Entries)[] Lists) { public string OfPage = ""; }

    /// <summary>A page for each way that content can lead to something in its resources, with a mark in it: MARK00 on the first page and so on.</summary>
    private static List<Shown> Ways()
    {
        var ways = new List<Shown>();
        int n = 0;
        string Mark(string paint = "0 0 1 rg 10 10 60 40 re f") => $"% MARK{n:00}\n{paint}";
        void Way(string what, string content, (string, string)[] objects, params (string, string)[] lists) { ways.Add(new(what, content.Split('|'), objects, lists)); n++; }
        (string, string) X(string body) => ($"x{n}", body);

        Way("form", $"/X{n} Do", [X(Stream(Form, Mark()))], ("XObject", $"/X{n} @x{n}"));
        Way("picture", $"q 60 0 0 40 10 10 cm /X{n} Do Q", [X(Stream("/Type /XObject /Subtype /Image /Width 6 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8", $"MARK{n:00}"))], ("XObject", $"/X{n} @x{n}"));
        Way("pattern", $"/Pattern cs /P{n} scn 10 10 80 60 re f", [X(Stream("/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 20 20] /XStep 20 /YStep 20 /Resources <<>>", Mark("1 0 0 rg 0 0 9 9 re f")))], ("Pattern", $"/P{n} @x{n}"));
        Way("mask", $"/G{n} gs 0 0 1 rg 10 10 80 60 re f", [X(Stream(Form + " /Group <</S /Transparency /CS /DeviceGray>>", Mark("1 g 20 20 30 30 re f")))], ("ExtGState", $"/G{n} <</SMask <</S /Luminosity /G @x{n}>>>>"));
        Way("glyph", $"BT /T{n} 50 Tf 10 10 Td (A) Tj ET", [X(Stream("", $"1000 0 0 0 900 900 d1\n{Mark("0 0 900 900 re f")}"))], ("Font", $"/T{n} {Type3($"@x{n}", "/Resources <<>>")}"));
        Way("layer", $"/OC /L{n} BDC 10 10 60 40 re f EMC", [X($"<</Type /OCG /Name (MARK{n:00})>>")], ("Properties", $"/L{n} @x{n}"));
        Way("name written otherwise", $"/#58#{(int)'y':X2}{n} Do", [X(Stream(Form, Mark()))], ("XObject", $"/Xy{n} @x{n}"));
        Way("name of other bytes", $"/\u00fc#FF{n} Do", [X(Stream(Form, Mark()))], ("XObject", $"/#FC\u00ff{n} @x{n}"));
        Way("name over two streams", $"q /Xs|plit{n} Do Q", [X(Stream(Form, Mark()))], ("XObject", $"/Xsplit{n} @x{n}"));
        Way("name over four streams", $"q /|Xs|plit|{n} Do Q", [X(Stream(Form, Mark()))], ("XObject", $"/Xsplit{n} @x{n}"));
        Way("behind an inline image", $"q 9 0 0 9 0 0 cm BI /W 3 /H 1 /BPC 8 /CS /G ID (<% EI Q /X{n} Do", [X(Stream(Form, Mark()))], ("XObject", $"/X{n} @x{n}"));
        Way("in a string", $"BT (\\) /X{n} Do) Tj ET", [X(Stream(Form, Mark()))], ("XObject", $"/X{n} @x{n}"));
        // What a page leads to that has no resources of its own, and takes the names from the page.
        (string, string)[] Two(string outer) => [X(Stream(Form, Mark())), ($"o{n}", outer)];
        (string, string) Hidden() => ("XObject", $"/X{n} @x{n}");
        Way("form without resources", $"/O{n} Do", Two(Stream(Form, $"/X{n} Do")), Hidden(), ("XObject", $"/O{n} @o{n}"));
        Way("pattern without resources", $"/Pattern cs /P{n} scn 10 10 80 60 re f", Two(Stream("/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 90 90] /XStep 90 /YStep 90", $"/X{n} Do")), Hidden(), ("Pattern", $"/P{n} @o{n}"));
        Way("glyph without resources", $"BT /T{n} 1 Tf 10 10 Td (A) Tj ET", Two(Stream("", $"100 0 d0 /X{n} Do")), Hidden(), ("Font", $"/T{n} {Type3($"@o{n}", "")}"));
        Way("mask without resources", $"/G{n} gs 0 0 1 rg 10 10 80 60 re f", Two(Stream(Form + " /Group <</S /Transparency /CS /DeviceRGB>>", $"/X{n} Do")), Hidden(), ("ExtGState", $"/G{n} <</SMask <</S /Luminosity /G @o{n}>>>>"));
        Way("form in one with resources", $"/O{n} Do", [.. Two(Stream(Form + $" /Resources <</XObject <</In @i{n}>>>>", "/In Do")), ($"i{n}", Stream(Form, $"/X{n} Do"))], Hidden(), ("XObject", $"/O{n} @o{n}"));
        Way("appearance without resources", "", Two(Stream(Form, $"/X{n} Do")), Hidden());
        ways[^1].OfPage = $"/Annots [<</Type /Annot /Subtype /Stamp /Rect [10 10 90 90] /F 4 /AP <</N @o{n - 1}>>>>]";
        Way("icon of a button without resources", "", Two(Stream(Form, $"/X{n} Do")), Hidden());
        ways[^1].OfPage = $"/Annots [<</Type /Annot /Subtype /Widget /FT /Btn /T (b) /Ff 65536 /Rect [10 10 90 90] /MK <</I @o{n - 1}>>>>]";
        Way("words of an annotation", "", [X(Stream(Form, Mark()))], ("XObject", $"/X{n} @x{n}"));
        ways[^1].OfPage = $"/Annots [<</Type /Annot /Subtype /FreeText /Rect [10 10 90 90] /DA (/X{n - 1} 9 Tf)>>]";
        Way("font of a state", $"/G{n} gs BT 10 10 Td (A) Tj ET", Two(Stream("", $"100 0 d0 /X{n} Do")), Hidden(), ("ExtGState", $"/G{n} <</Font [{Type3($"@o{n}", "")} 1]>>"));
        Way("state of a shading", $"/Pattern cs /P{n} scn 10 10 80 60 re f", Two(Stream(Form + " /Group <</S /Transparency /CS /DeviceRGB>>", $"/X{n} Do")), Hidden(),
            ("Pattern", $"/P{n} <</Type /Pattern /PatternType 2 /ExtGState <</SMask <</S /Luminosity /G @o{n}>>>> /Shading <</ShadingType 2 /ColorSpace /DeviceGray /Coords [0 0 90 90] /Function <</FunctionType 2 /Domain [0 1] /N 1>>>>>>"));
        Way("glyph with resources", $"BT /T{n} 1 Tf 10 10 Td (A) Tj ET", [.. Two(Stream($"/Resources <</XObject <</In @i{n}>>>>", "100 0 d0 /In Do")), ($"i{n}", Stream(Form, $"/X{n} Do"))], Hidden(), ("Font", $"/T{n} {Type3($"@o{n}", "")}"));
        // Resources of its own that lack the name: some viewers take it from the page.
        const string Lacking = " /Resources <</ProcSet [/PDF]>>";
        Way("form that lacks a name", $"/O{n} Do", Two(Stream(Form + Lacking, $"/X{n} Do")), Hidden(), ("XObject", $"/O{n} @o{n}"));
        Way("form that has the name for something else", $"/O{n} Do", Two(Stream(Form + $" /Resources <</Font <</X{n} <<>>>>>>", $"/X{n} Do")), Hidden(), ("XObject", $"/O{n} @o{n}"));
        Way("glyph that lacks a name", $"BT /T{n} 1 Tf 10 10 Td (A) Tj ET", Two(Stream("", $"100 0 d0 /X{n} Do")), Hidden(), ("Font", $"/T{n} {Type3($"@o{n}", Lacking)}"));
        Way("form two deep that lacks what the one around it has", $"/O{n} Do", [.. Two(Stream(Form + $" /Resources <</XObject <</In @i{n} /Mid @m{n}>>>>", "/In Do")),
            ($"i{n}", Stream(Form + Lacking, "/Mid Do")), ($"m{n}", Stream(Form, $"/X{n} Do"))], Hidden(), ("XObject", $"/O{n} @o{n}"));
        Way("form that was met before the one around it", $"/I{n} Do /O{n} Do", [.. Two(Stream(Form + $" /Resources <</XObject <</In @i{n} /Mid @m{n}>>>>", "/In Do")),
            ($"i{n}", Stream(Form + Lacking, "/Mid Do")), ($"m{n}", Stream(Form, $"/X{n} Do"))], Hidden(), ("XObject", $"/O{n} @o{n} /I{n} @i{n}"));
        Way("form with null for the name", $"/O{n} Do", Two(Stream(Form + $" /Resources <</XObject <</X{n} null>>>>", $"/X{n} Do")), Hidden(), ("XObject", $"/O{n} @o{n}"));
        Way("form with an object that is not there for the name", $"/O{n} Do", Two(Stream(Form + $" /Resources <</XObject <</X{n} 99999 0 R>>>>", $"/X{n} Do")), Hidden(), ("XObject", $"/O{n} @o{n}"));
        Way("font with null for the name", $"BT /T{n} 1 Tf 10 10 Td (A) Tj ET", Two(Stream("", $"100 0 d0 /X{n} Do")), Hidden(), ("Font", $"/T{n} {Type3($"@o{n}", $"/Resources <</XObject <</X{n} null>>>>")}"));
        Way("glyph that lacks what its font has", $"BT /T{n} 1 Tf 10 10 Td (A) Tj ET", [.. Two(Stream(Lacking, "100 0 d0 /In Do")), ($"i{n}", Stream(Form, $"/X{n} Do"))], Hidden(),
            ("Font", $"/T{n} {Type3($"@o{n}", $"/Resources <</XObject <</In @i{n}>>>>")}"));
        Way("name with a brace", $"/X{{{n} Do", [X(Stream(Form, Mark()))], ("XObject", $"/X#7B{n} @x{n}"));
        Way("name before a brace", $"/X{n}{{ }} Do", [X(Stream(Form, Mark()))], ("XObject", $"/X{n} @x{n}"));
        Way("name with a brace over two streams", $"q /X{{|{n} Do Q", [X(Stream(Form, Mark()))], ("XObject", $"/X#7B{n} @x{n}"));
        Way("appearance that lacks a name", "", Two(Stream(Form + Lacking, $"/X{n} Do")), Hidden());
        ways[^1].OfPage = $"/Annots [<</Type /Annot /Subtype /Stamp /Rect [10 10 90 90] /F 4 /AP <</N @o{n - 1}>>>>]";
        Way("a form with the shared list", $"/O{n} Do", Two(Stream(Form + " /Resources @all", $"/X{n} Do")), Hidden(), ("XObject", $"/O{n} @o{n}"));
        Way("a font with the shared list", $"BT /T{n} 1 Tf 10 10 Td (A) Tj ET", Two(Stream("", $"100 0 d0 /X{n} Do")), Hidden(), ("Font", $"/T{n} {Type3($"@o{n}", "/Resources @all")}"));
        return ways;
    }

    private static string Type3(string glyph, string more) =>
        $"<</Type /Font /Subtype /Type3 /FontBBox [0 0 1000 1000] /FontMatrix [{(more == "/Resources <<>>" ? "0.001 0 0 0.001" : "1 0 0 1")} 0 0] /FirstChar 65 /LastChar 65 /Widths [1000] /Encoding <</Differences [65 /a]>> /CharProcs <</a {glyph}>> {more}>>";

    /// <summary>
    /// The pages with one list of resources for all: how it is shared is "object", "inherited" from the node above them,
    /// "kinds", where each page has a list of its own with the same kinds in it, "chain", through a reference to a reference, or "own", where the page says it.
    /// </summary>
    private static byte[] Shared(IReadOnlyList<Shown> pages, string how = "object", string catalog = "", string more = "", params (string Name, string Body)[] objects)
    {
        var kinds = pages.SelectMany(page => page.Lists).Append(("ColorSpace", "/Unnamed /DeviceGray")).GroupBy(list => list.Item1, list => list.Item2).ToList();
        string byKind = "<<" + string.Concat(kinds.Select(kind => $"/{kind.Key} @kind{kind.Key} ")) + more + ">>";
        string ofPage = how switch { "own" => "", "object" => "/Resources @all", "inherited" => "", "kinds" => "/Resources " + byKind, "chain" => "/Resources @toAll", _ => throw new ArgumentException(how) };
        return Make([("catalog", $"<</Type /Catalog /Pages @pages {catalog}>>"),
            ("pages", $"<</Type /Pages /Count {pages.Count} /Kids [{string.Join(' ', pages.Select((_, i) => $"@page{i}"))}] {(how == "inherited" ? "/Resources @all" : "")}>>"),
            ("all", how == "object" ? "<<" + string.Concat(kinds.Select(kind => $"/{kind.Key} <<{string.Join(' ', kind)}>> ")) + more + ">>" : byKind), ("toAll", "@all"),
            .. kinds.Select(kind => ("kind" + kind.Key, $"<<{string.Join(' ', kind)}>>")),
            .. pages.SelectMany((page, i) => page.Objects.Append(($"page{i}", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] {ofPage} {page.OfPage} /Contents [{string.Join(' ', page.Content.Select((_, part) => $"@c{i}_{part}"))}]>>"))
                .Concat(page.Content.Select((content, part) => ($"c{i}_{part}", content.StartsWith("<<", StringComparison.Ordinal) ? content : Stream("", content))))),
            .. objects]);
    }

    private static string Marks(byte[] pdf) => string.Join(' ', Regex.Matches(PageTests.Reachable(pdf).Text, @"MARK(\d\d)").Select(mark => mark.Groups[1].Value).Distinct().Order());
    private static string Marks(IEnumerable<int> pages) => string.Join(' ', pages.Select(page => page.ToString("00")));

    private static bool SameLook(RenderedPage one, RenderedPage other)
    {
        for (int at = 0; at < one.Width * one.Height; at++)
            if (one.Pixel(at % one.Width, at / one.Width) != other.Pixel(at % one.Width, at / one.Width)) return false;
        return one.Width == other.Width && one.Height == other.Height;
    }

    private static PdfDocument Part(PdfDocument source, params int[] pages)
    {
        var part = new PdfDocument();
        foreach (int page in pages) part.ImportPages(source, page, 1);
        return part;
    }

    // ---- what goes and what stays ---------------------------------------------------------------------

    /// <summary>For every way that content leads to something: a page takes along what it shows and nothing of the others, and looks as it did, by PDFBox.</summary>
    [Theory, InlineData("object"), InlineData("inherited"), InlineData("kinds"), InlineData("chain")]
    public static void APageTakesAlongWhatItShowsAndNoMore(string how)
    {
        var ways = Ways();
        byte[] file = Shared(ways, how);
        int[] all = [.. Enumerable.Range(0, ways.Count)], even = [.. all.Where(page => page % 2 == 0)];
        Equal(Marks(all), Marks(file), "the file:");
        var source = PdfDocument.Open(file);
        foreach (int page in all)
        {
            Equal(Marks([page]), Marks(Part(source, page).ToArray()), $"imported: {ways[page].What};");
            var target = new PdfDocument();
            target.AddPage().Graphics.DrawPage(source.Pages[page], 0, 0, 100);
            // An annotation is not drawn with its page, and between two streams there is a line end in the drawn page.
            Equal(ways[page].OfPage == "" && ways[page].Content.Length == 1 ? Marks([page]) : "", Marks(target.ToArray()), $"drawn: {ways[page].What};");
            var without = PdfDocument.Open(file);
            without.RemovePage(page);
            Equal(Marks(all.Where(other => other != page)), Marks(without.ToArray()), $"removed: {ways[page].What};");
            Equal(0, without.Warnings.Count, "warnings:");
        }
        True(source.AsOpened && source.Warnings.Count == 0, "nothing was done to the source");

        var together = Part(source, all);
        var half = PdfDocument.Open(file);
        foreach (int page in all.Except(even).Reverse()) half.RemovePage(page);
        Equal(Marks(even), Marks(half.ToArray()), "half of it:");
        // PDFBox warns of a list that is reached through a reference to a reference.
        if (how == "chain") file = Shared(ways);
        var drawn = new PdfDocument();
        foreach (var page in source.Pages) drawn.AddPage(new PageSize(100, 100)).Graphics.DrawPage(page, 0, 0, 100);
        int[] asDrawn = [.. all.Where(page => ways[page].OfPage == "" && ways[page].Content.Length == 1)];
        Looks(file, all, together.ToArray(), all);
        Looks(file, even, half.ToArray(), all);
        Looks(file, asDrawn, drawn.ToArray(), asDrawn);

        void Looks(byte[] before, int[] pages, byte[] after, int[] places)
        {
            var (was, now) = (IndependentReader.RenderAll(before), IndependentReader.RenderAll(after));
            for (int i = 0; i < pages.Length; i++) True(SameLook(was[pages[i]], now[places[i]]), $"{ways[pages[i]].What} looks as it did");
        }
    }

    // ---- one call after another --------------------------------------------------------------------------

    /// <summary>Pages that each show a form, with one list of resources for all.</summary>
    private static List<Shown> Simple(int count) =>
        [.. Enumerable.Range(0, count).Select(i => new Shown("form", [$"/X{i} Do"], [($"x{i}", Stream(Form, $"% MARK{i:00}\n0 0 1 rg {i} 10 60 40 re f"))], ("XObject", $"/X{i} @x{i}")))];

    private static int[] Lists(PdfDocument pdf, string kind) => [.. pdf.Pages.Select(page => page.Dictionary.GetDict("Resources")!.GetDict(kind)?.Entries.Count ?? 0)];

    [Theory, InlineData(false), InlineData(true)]
    public static void EachCallBringsWhatItsPagesShow(bool touched)
    {
        var source = PdfDocument.Open(Shared(Simple(5)));
        if (touched) _ = source.Catalog;
        var target = Part(source, 1, 2, 1);
        Equal("01 02", Marks(target.ToArray()), "two pages and a second copy:");
        Assert.Equal([1, 1, 1], Lists(target, "XObject"));
        // Two pages that share the list and come together have a list each, too: another page has it as well.
        target.ImportPages(source, 3, 2);
        Equal("01 02 03 04", Marks(target.ToArray()));
        Assert.Equal([1, 1, 1, 1, 1], Lists(target, "XObject"));
        // All pages together take the list as it is, once, as they did before.
        target.ImportPages(source);
        Assert.Equal([1, 1, 1, 1, 1, 5, 5, 5, 5, 5], Lists(target, "XObject"));
        True(target.Pages.Skip(5).Select(page => page.Dictionary.GetDict("Resources")).Distinct().Count() == 1, "the list is there once");
        Equal(5, target.Pages.SelectMany(page => page.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values).Distinct().Count(), "forms:");
        Equal(0, target.Warnings.Count + source.Warnings.Count, "warnings:");
    }

    [Fact]
    public static void APageThatWasRemovedFromTheSourceIsNotThere()
    {
        var source = PdfDocument.Open(Shared(Simple(3)));
        source.RemovePage(0);
        // Every page that the source still has is imported, and the list names what the removed page shows.
        Equal("01 02", Marks(PdfDocument.Merge(source).ToArray()));
        source.ToArray();
        Equal("01 02", Marks(PdfDocument.Merge(source).ToArray()), "after a save:");
    }

    [Fact]
    public static void PagesAreRemovedAndDrawnOnBetweenSaves()
    {
        var font = new PdfFont(PdfFontFamily.Arimo.Regular, 12);
        var pdf = PdfDocument.Open(Shared(Simple(4)));
        var removed = pdf.Pages[0];
        pdf.RemovePage(0);
        pdf.Pages[0].Graphics.DrawString("after it", font, PdfColor.Black, 5, 90);
        Equal("01 02 03", Marks(pdf.ToArray()));
        var saved = PdfDocument.Open(pdf.ToArray());
        True(saved.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font") is { Entries.Count: 1 }, "the font that was drawn with since is there");
        True(ReferenceEquals(saved.Pages[0].Dictionary.GetDict("Resources"), saved.Pages[2].Dictionary.GetDict("Resources")), "the pages that stay share one list");
        var list = pdf.Pages[0].Dictionary.GetDict("Resources");
        pdf.ToArray();
        True(ReferenceEquals(list, pdf.Pages[0].Dictionary.GetDict("Resources")), "another save finds nothing to do");

        pdf.Pages[1].Graphics.DrawString("again", new PdfFont(PdfFontFamily.Tinos.Regular, 12), PdfColor.Black, 5, 90);
        pdf.MovePage(2, 0);
        pdf.RemovePage(1);
        Equal("02 03", Marks(pdf.ToArray()), "a second page is removed:");
        // The removed page still has everything, and brings what it shows and no more.
        pdf.Pages[0].Graphics.DrawPage(removed, 0, 0, 50);
        Equal("00 02 03", Marks(TestOutput.Record(pdf.ToArray())), "a removed page is drawn:");
        Equal(0, pdf.Warnings.Count, "warnings:");
    }

    // ---- where it cannot be told ---------------------------------------------------------------------------

    /// <summary>Three pages with one list. The first is in order; what is said of the second cannot be read.</summary>
    private static byte[] Doubtful(string how)
    {
        var pages = Simple(3);
        const string Damaged = " /Filter /FlateDecode";
        string content = "/X1 Do", more = "";
        (string, string)[] objects = [];
        switch (how)
        {
            case "content": content = Stream(Damaged, "no such data"); break;
            case "large": content = RawPdf.Stream(Damaged, NuxPdf.IO.Filters.Deflate(Encoding.Latin1.GetBytes(content.PadRight(2000)))); break;
            case "form": (content, more, objects) = ("/In Do", "/In @in", [("in", Stream(Form + Damaged, "no such data"))]); break;
            case "elsewhere": (content, more, objects) = ("/In Do", "/In @in", [("in", Stream(Form + " /F (other.bin)", "/X1 Do"))]); break;
            case "deep":
                (content, more) = ("/D0 Do", string.Concat(Enumerable.Range(0, 101).Select(i => $"/D{i} @d{i} ")));
                objects = [.. Enumerable.Range(0, 101).Select(i => ($"d{i}", Stream(Form, i < 100 ? $"/D{i + 1} Do" : "/X1 Do")))];
                break;
        }
        pages[1] = new("", [content], [.. pages[1].Objects, .. objects], [.. pages[1].Lists, ("XObject", more)]);
        return Shared(pages);
    }

    [Theory, InlineData("content"), InlineData("large"), InlineData("form"), InlineData("elsewhere"), InlineData("deep")]
    public static void EverythingIsKeptAndToldWhereItCannotBeTold(string how)
    {
        byte[] file = Doubtful(how);
        PdfDocument Open(bool strict = false) => PdfDocument.Open(file, new PdfOpenOptions { Strict = strict, MaxDecodedSize = how == "large" ? 1000 : 1 << 20 });
        void Told(PdfDocument by, string after, int others = 0)
        {
            var warning = by.Warnings.Single(warning => warning.Message.Contains("cannot tell"));
            Equal(PdfWarningKind.StreamNotDecoded, warning.Kind);
            True(by.Warnings.Count == 1 + others, $"one warning, and {others} more, after {after}: {string.Join(" / ", by.Warnings)}");
        }

        var part = Part(Open(), 1);
        Equal("00 01 02", Marks(part.ToArray()), "imported:");
        Told(part, "an import");
        // The others are in order.
        var other = Part(Open(), 0);
        Equal("00", Marks(other.ToArray()), "the first page imported:");
        Equal(0, other.Warnings.Count, "warnings:");

        var pdf = Open();
        pdf.RemovePage(0);
        Equal("00 01 02", Marks(pdf.ToArray()), "removed:");
        Told(pdf, "a save");
        pdf.ToArray();
        Told(pdf, "a second save");
        pdf = Open();
        pdf.RemovePage(1);
        Equal("00 02", Marks(pdf.ToArray()), "the page itself removed:");
        Equal(0, pdf.Warnings.Count, "warnings:");

        if (how is "form" or "elsewhere" or "deep")
        {
            var target = new PdfDocument();
            target.AddPage().Graphics.DrawPage(Open().Pages[1], 0, 0, 100);
            Equal("00 01 02", Marks(target.ToArray()), "drawn:");
            // The other says that numbers of marked content may be in the form that could not be read.
            Told(target, "drawing", how == "deep" ? 0 : 1);
            Equal(how == "deep" ? 0 : 1, target.Warnings.Count(warning => warning.Message.Contains("/MCID")));
        }

        // A file that was opened strict is refused, by every call and not only by the first.
        var strict = Open(strict: true);
        var into = new PdfDocument();
        for (int i = 0; i < 2; i++) Assert.Contains("cannot tell", Assert.Throws<PdfFormatException>(() => into.ImportPages(strict, 1, 1)).Message);
        into.ImportPages(strict, 0, 1);
        Equal("00", Marks(into.ToArray()), "the page that is in order:");
        strict.RemovePage(0);
        for (int i = 0; i < 2; i++) Assert.Contains("cannot tell", Assert.Throws<PdfFormatException>(() => strict.ToArray()).Message);
    }

    /// <summary>
    /// A page with a list of its own that leads to that of the others: one kind by a reference to a reference, or a form that has all of it. A form that
    /// cannot be read is refused every time, although it had a place in the target after the first.
    /// </summary>
    [Fact]
    public static void AListOfItsOwnThatLeadsToThatOfTheOthers()
    {
        PdfDocument Open(string content, string list, string form, bool strict = false)
        {
            var pages = Simple(3);
            pages[0] = pages[0] with { Content = [content], OfPage = $"/Resources <</XObject {list}>>" };
            return PdfDocument.Open(Shared(pages, "inherited", objects: [("toKind", "@kindXObject"), ("form", form)]), new PdfOpenOptions { Strict = strict });
        }
        Equal("00", Marks(Part(Open("/X0 Do", "@toKind", "null"), 0).ToArray()), "by a reference to a reference:");
        Equal("00", Marks(Part(Open("/O Do", "<</O @form>>", Stream(Form + " /Resources @all", "/X0 Do")), 0).ToArray()), "by a form:");

        string damaged = Stream(Form + " /Resources @all /Filter /FlateDecode", "no deflated data");
        var part = Part(Open("/O Do", "<</O @form>>", damaged), 0);
        Equal("00 01 02", Marks(part.ToArray()), "by a form that is damaged:");
        Assert.Contains(part.Warnings, warning => warning.Message.Contains("cannot tell"));
        var (strict, into) = (Open("/O Do", "<</O @form>>", damaged, strict: true), new PdfDocument());
        for (int i = 0; i < 3; i++) Assert.Contains("cannot tell", Assert.Throws<PdfFormatException>(() => into.ImportPages(strict, 0, 1)).Message);
        Equal(0, into.Pages.Count, "pages after the refusals:");
    }

    /// <summary>The settings of a form can have the list of the pages. What uses it there is not told by the file, so it stays, which is said when it holds more than fonts.</summary>
    [Theory, InlineData("@all", true), InlineData("<</Font @kindFont>>", false), InlineData("<</XObject @kindXObject>>", true)]
    public static void TheSettingsOfTheFormKeepTheListOfThePages(string resources, bool told)
    {
        var pages = Simple(3);
        for (int i = 0; i < 3; i++)
        {
            pages[i] = pages[i] with { Lists = [.. pages[i].Lists, ("Font", $"/F{i} <</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Name /N{i}>>")] };
            pages[i].OfPage = $"/Annots [@w{i}]";
        }
        byte[] file = Shared(pages, "kinds", $"/AcroForm <</Fields [@w0 @w1 @w2] /DR {resources}>>",
            objects: [.. Enumerable.Range(0, 3).Select(i => ($"w{i}", $"<</Type /Annot /Subtype /Widget /FT /Tx /T (f{i}) /Rect [0 0 9 9] /DA (/F1 9 Tf)>>"))]);
        var part = Part(PdfDocument.Open(file), 1);
        var pdf = PdfDocument.Open(file);
        pdf.RemovePage(0);
        pdf.RemovePage(1);
        foreach (var one in new[] { part, pdf })
        {
            Equal(told ? "00 01 02" : "01", Marks(one.ToArray()));
            Equal(told ? 1 : 0, one.Warnings.Count(warning => warning.Message.Contains("(/DR)")), "warnings:");
            Assert.Equal([1], Lists(one, "XObject"));
        }
    }

    /// <summary>A template is a page that is not among the pages, and takes its resources from the node above it.</summary>
    [Fact]
    public static void APageThatIsNotAmongThePagesKeepsWhatItShows()
    {
        byte[] file = Shared(Simple(3), "inherited", "/Names <</Templates <</Names [(T) @template]>>>>",
            objects: ("template", "<</Type /Template /Parent @pages /MediaBox [0 0 100 100] /Contents @c2_0>>"));
        var pdf = PdfDocument.Open(file);
        pdf.RemovePage(2);
        pdf.RemovePage(0);
        Equal("01 02", Marks(pdf.ToArray()));
        Equal(0, pdf.Warnings.Count, "warnings:");
    }

    [Fact]
    public static void AProtectedFileAndAListThatHoldsItselfAreNoDifferent()
    {
        // A list that is a kind of itself, a form that draws itself, and one that is there under two names.
        var pages = Simple(3);
        pages[1] = new("", ["/X1 Do /Me Do"], [.. pages[1].Objects, ("me", Stream(Form, "/Me Do /X1 Do"))], [.. pages[1].Lists, ("XObject", "/Me @me /Again @x1")]);
        byte[] ring = Shared(pages, more: "/Properties @all");
        var file = PdfDocument.Open(ring);
        file.RemovePage(0);
        Equal("01 02", Marks(file.ToArray()));
        Equal("01", Marks(Part(PdfDocument.Open(ring), 1).ToArray()));

        var pdf = PdfDocument.Open(Shared(Simple(3)));
        pdf.Security.Encrypt("", "owner");
        byte[] secret = pdf.ToArray();
        var part = Part(PdfDocument.Open(secret, "owner"), 1);
        part.Security.RemoveEncryption();
        Equal("01", Marks(part.ToArray()));
        var less = PdfDocument.Open(secret, "owner");
        less.RemovePage(1);
        less.Security.RemoveEncryption();
        Equal("00 02", Marks(less.ToArray()));
    }

    /// <summary>A list that is one of its own kinds: a name that a page uses in it is all of the list. That comes, and it is told of.</summary>
    [Theory, InlineData("Font", "BT /Font 9 Tf (x) Tj ET"), InlineData("ExtGState", "/ExtGState gs"), InlineData("Pattern", "/Pattern cs /Pattern scn 0 0 9 9 re f"), InlineData("Properties", "/OC /Properties BDC EMC")]
    public static void AListThatIsOneOfItsOwnKindsIsToldOf(string kind, string uses)
    {
        foreach (bool used in new[] { true, false })
        {
            var pages = Simple(2);
            if (used) pages[0] = pages[0] with { Content = ["/X0 Do " + uses] };
            var part = Part(PdfDocument.Open(Shared(pages, more: $" /{kind} @all")), 0);
            Equal(used ? "00 01" : "00", Marks(part.ToArray()), "in the part:");
            Assert.Equal(used ? [PdfWarningKind.StreamNotDecoded] : [], part.Warnings.Select(warning => warning.Kind));
        }
    }

    /// <summary>
    /// The settings of a form name, in a list of their own, what the pages show. What only a page showed that is not there is
    /// kept, as a field may need it, and told of; not what a page that is there shows, nor what no page shows.
    /// </summary>
    [Theory]
    [InlineData("/X0 @x0 /X1 @x1", 0, true), InlineData("/X0 @x0", 0, false), InlineData("/Icon @icon", 0, false), InlineData("/X1 @x1", 1, false)]
    public static void WhatTheSettingsOfAFormNameIsToldOf(string named, int page, bool told)
    {
        byte[] File()
        {
            var pages = Simple(2);
            for (int i = 0; i < 2; i++) pages[i] = pages[i] with { OfPage = $"/Resources <</XObject <</X{i} @x{i}>>>> /Annots [@field{i}]" };
            return Shared(pages, "own", $"/AcroForm <</Fields [@field0 @field1] /DR <</XObject <<{named}>>>>>>", "", ("icon", Stream(Form, "")),
                ("field0", "<</Type /Annot /Subtype /Widget /FT /Tx /T (a) /Rect [0 0 9 9]>>"), ("field1", "<</Type /Annot /Subtype /Widget /FT /Tx /T (b) /Rect [0 0 9 9]>>"));
        }
        var part = Part(PdfDocument.Open(File()), page);
        var less = PdfDocument.Open(File());
        less.RemovePage(1 - page);
        foreach (var pdf in new[] { part, less })
        {
            Equal(told ? "00 01" : Marks([page]), Marks(pdf.ToArray()));
            Equal(told, pdf.Warnings.Any(warning => warning.Kind == PdfWarningKind.StreamNotDecoded && warning.Message.Contains("(/DR)", StringComparison.Ordinal)), "told:");
            Equal(told ? 1 : 0, pdf.Warnings.Count, "warnings:");
        }
        var both = Part(PdfDocument.Open(File()), 0, 1);
        both.ToArray();
        // The first call does not know that the second page will come.
        Equal(named.Contains("/X1", StringComparison.Ordinal) ? 1 : 0, both.Warnings.Count, "both, a page a call:");
    }

    /// <summary>What the settings of a form name and a page showed that is not there is not told of where a page that is there shows it too.</summary>
    [Fact]
    public static void WhatAPageThatStaysShowsTooIsNotToldOf()
    {
        var pages = Simple(2);
        for (int i = 0; i < 2; i++) pages[i] = pages[i] with { OfPage = $"/Resources <</XObject <</X{i} @x0>>>> /Annots [@field{i}]" };
        var less = PdfDocument.Open(Shared(pages, "own", "/AcroForm <</Fields [@field0 @field1] /DR <</XObject <</X0 @x0>>>>>>", "",
            ("field0", "<</Type /Annot /Subtype /Widget /FT /Tx /T (a) /Rect [0 0 9 9]>>"), ("field1", "<</Type /Annot /Subtype /Widget /FT /Tx /T (b) /Rect [0 0 9 9]>>")));
        less.RemovePage(0);
        Equal("00", Marks(less.ToArray()));
        Equal(0, less.Warnings.Count, "warnings:");
    }

    // ---- what it costs -------------------------------------------------------------------------------------

    /// <summary>
    /// A page costs what it shows, however long the list that it shares: every page of 5,000 a call, from one list with a
    /// form for each. Going through the list for each would be 25 million entries.
    /// </summary>
    [Fact]
    public static void APageACallCostsByWhatThePagesShow()
    {
        (double Seconds, long Bytes) Cost(int count, bool together)
        {
            var source = PdfDocument.Open(Shared(Simple(count)));
            var target = new PdfDocument();
            var cost = ThreadCpu.Cost(() =>
            {
                for (int i = 0; i < count; i++) (together ? target : target = new PdfDocument()).ImportPages(source, i, 1);
            });
            Assert.Equal(Enumerable.Repeat(1, together ? count : 1), Lists(target, "XObject"));
            True(source.PagesAskedByImports <= 2L * count, "each page was asked once");
            return cost;
        }
        Cost(50, true);
        foreach (bool together in new[] { true, false })
            for (int attempt = 1; ; attempt++)
            {
                var (few, many) = (Cost(1_000, together), Cost(5_000, together));
                string took = $"5,000 pages took {many.Seconds:0.00} s and {many.Bytes >> 20} MB, and 1,000 took {few.Seconds:0.00} s and {few.Bytes >> 20} MB";
                True(many.Bytes < 7.5 * few.Bytes && many.Bytes < 5_000 * (64L << 10), took);
                if (many.Seconds < 20 * Math.Max(few.Seconds, 0.05)) break;
                InTime(attempt < 3, took + ", measured three times");
            }
    }

    /// <summary>What is taken from a list is looked up in it: a million entries are not gone through for each of 2,000 pages.</summary>
    [Fact]
    public static void AListIsNotGoneThroughForEachPage()
    {
        var entries = new PdfDictionary();
        for (int i = 0; i < 1_000_000; i++) entries["N" + i] = PdfNull.Instance;
        string[] used = ["N7", "N999999", "M"];
        for (int attempt = 1; ; attempt++)
        {
            var (seconds, _) = ThreadCpu.Cost(() => { for (int page = 0; page < 2_000; page++) Assert.Equal(2, UsedResources.Only(entries, used)!.Entries.Count); });
            if (seconds < 1) break;
            InTime(attempt < 3, $"2,000 pages took {seconds:0.00} s, measured three times");
        }
    }

    /// <summary>A save after a page was removed reads the content of the others once, and a list is gone through once, not for each page.</summary>
    [Fact]
    public static void ASaveAfterRemovingCostsByThePages()
    {
        foreach (string how in new[] { "object", "kinds" })
        {
            var pdf = PdfDocument.Open(Shared(Simple(5_000), how));
            pdf.RemovePage(0);
            byte[] saved = [];
            var (seconds, bytes) = ThreadCpu.Cost(() => saved = pdf.ToArray());
            var back = PdfDocument.Open(saved);
            Equal(4_999, back.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Count, "forms:");
            True(bytes < 300L << 20, $"{bytes >> 20} MB");
            InTime(seconds < 10, $"the save took {seconds:0.00} s");
        }
    }

    /// <summary>A Type 3 font that is no object of its own, in the list that it names, and whose glyph names it: a ring, as is, or by the kind alone.</summary>
    [Theory, InlineData("object", "@all"), InlineData("kinds", "@all"), InlineData("inherited", "<</Font @kindFont /XObject @kindXObject>>")]
    public static void AFontInTheListThatItNamesComesAndIsDrawn(string how, string own)
    {
        var pages = Simple(3);
        pages[1] = new("", ["BT /T 1 Tf 10 10 Td (A) Tj ET"], [.. pages[1].Objects, ("glyph", Stream("", "100 0 d0 /X1 Do % /T"))], [.. pages[1].Lists, ("Font", $"/T {Type3("@glyph", "/Resources " + own)}")]);
        byte[] file = Shared(pages, how);
        Equal("01", Marks(Part(PdfDocument.Open(file), 1).ToArray()), "imported:");
        var target = new PdfDocument();
        target.AddPage().Graphics.DrawPage(PdfDocument.Open(file).Pages[1], 0, 0, 100);
        Equal("01", Marks(target.ToArray()), "drawn:");
        var pdf = PdfDocument.Open(file);
        pdf.RemovePage(0);
        Equal("01 02", Marks(pdf.ToArray()), "removed:");
    }

    /// <summary>
    /// A list of names can have any name in it, those too by which a part of a print job, a page, a font or a list of resources is known: it is not judged by them.
    /// The first page draws with all of them, the second with one more, which alone goes.
    /// </summary>
    [Theory, InlineData("object"), InlineData("kinds"), InlineData("inherited")]
    public static void AListIsNotJudgedByTheNamesInIt(string how)
    {
        string[] names = "Type Subtype S P Parent Kids Start End DPart DParts DPM DPartRoot Dp DP D A AP MK N G Resources CharProcs Font XObject Pattern Shading ExtGState ColorSpace Properties SMask Contents Annots Filter F Title First Next Dest".Split(' ');
        string Each(string value, string more = "") => string.Join(' ', names.Append(more).Where(name => name != "").Select(name => $"/{name} {value}"));
        // What draws is an object of its own for each name, with the name in it, so that one that is mixed up with another is seen.
        string Its(string kind, string more = "") => string.Join(' ', names.Append(more).Where(name => name != "").Select(name => $"/{name} @{kind}{name}"));
        IEnumerable<(string, string)> Of(string kind, Func<string, string> body) => names.Append("More").Select(name => (kind + name, body(name)));
        var pages = Simple(2);
        pages[0] = new("", [string.Concat(names.Select(name => $"/{name} Do /{name} gs /{name} cs /{name} sh /Pattern cs /{name} scn /OC /{name} BDC EMC BT /{name} 1 Tf (A) Tj ET "))],
            [.. Of("form", name => Stream(Form, "% " + name)), .. Of("glyph", name => Stream("", "100 0 d0 % " + name)), .. Of("layer", name => $"<</Type /OCG /Name ({name})>>"), ("tile", Stream("/PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 9 9] /XStep 9 /YStep 9 /Resources <<>>", "")),
                ("shading", "<</ShadingType 2 /ColorSpace /DeviceGray /Coords [0 0 1 0] /Function <</FunctionType 2 /Domain [0 1] /N 1>>>>"),
                ("font", $"<</Type /Font /Subtype /Type3 /FontBBox [0 0 1 1] /FontMatrix [1 0 0 1 0 0] /CharProcs <<{Its("glyph")}>> /Encoding <</Differences [65 /S]>> /FirstChar 65 /LastChar 65 /Widths [1] /Resources @all>>")],
            [("XObject", Its("form", "More")), ("Font", Each("@font", "More")), ("Pattern", Each("@tile", "More")), ("Shading", Each("@shading")), ("ColorSpace", Each("/DeviceGray")), ("ExtGState", Each("<</LW 1>>", "More")), ("Properties", Its("layer", "More"))]);
        pages[1] = new("", ["/More Do /More gs BT /More 1 Tf (A) Tj ET"], [], []);
        if (how == "inherited") pages[0] = pages[0] with { Objects = [.. pages[0].Objects[..^1], ("font", pages[0].Objects[^1].Item2.Replace("/Resources @all", ""))] };
        byte[] file = Shared(pages, how, catalog: "/DPartRoot <</Type /DPartRoot /DPartRootNode <</DParts [[]]>>>>");
        string all = string.Join(' ', names.Order(StringComparer.Ordinal));
        void Has(PdfDictionary resources, string what)
        {
            foreach (string kind in new[] { "XObject", "Font", "Pattern", "Shading", "ColorSpace", "ExtGState", "Properties" })
                Equal(all, string.Join(' ', resources.GetDict(kind)!.Entries.Where(entry => entry.Key != "Unnamed" && entry.Value.Resolve() is not PdfNull).Select(entry => entry.Key).Order(StringComparer.Ordinal)), $"{what}, {kind}:");
            void Own(PdfDictionary list, Func<PdfObject, string> says, string of)
            {
                foreach (string name in names) Equal(name, says(list[name]!.Resolve()), $"{what}, {of} {name}:");
            }
            static string Content(PdfObject drawn) => Encoding.Latin1.GetString(((PdfStream)drawn).Decode()).Split("% ")[1];
            Own(resources.GetDict("XObject")!, Content, "form");
            Own(resources.GetDict("Properties")!, layer => ((PdfDictionary)layer).GetText("Name")!, "layer");
            Own(resources.GetDict("Font")!.GetDict("DParts")!.GetDict("CharProcs")!, Content, "glyph");
            Equal(names.Length, resources.GetDict("Font")!.GetDict("DParts")!.GetDict("CharProcs")!.Entries.Count, $"{what}, glyphs:");
        }
        Has(PdfDocument.Open(Part(PdfDocument.Open(file), 0).ToArray()).Pages[0].Dictionary.GetDict("Resources")!, "imported");
        var target = new PdfDocument();
        target.AddPage().Graphics.DrawPage(PdfDocument.Open(file).Pages[0], 0, 0, 100);
        var drawn = (PdfStream)PdfDocument.Open(target.ToArray()).Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
        Has(drawn.Dictionary.GetDict("Resources")!, "drawn");
        var pdf = PdfDocument.Open(file);
        pdf.RemovePage(1);
        Has(PdfDocument.Open(pdf.ToArray()).Pages[0].Dictionary.GetDict("Resources")!, "removed");
    }

    /// <summary>What a program changes in such a font after a call is there in the next.</summary>
    [Fact]
    public static void AFontThatChangedAfterACallBringsWhatItUsesNow()
    {
        var pages = Simple(3);
        pages[1] = new("", ["BT /T 1 Tf 10 10 Td (A) Tj ET"], [.. pages[1].Objects, ("glyph", Stream("", "100 0 d0 /X1 Do"))], [.. pages[1].Lists, ("Font", $"/T {Type3("@glyph", "/Resources @all")}")]);
        var source = PdfDocument.Open(Shared(pages));
        foreach (bool draw in new[] { false, true })
        {
            var target = new PdfDocument();
            void Bring() { if (draw) target.AddPage().Graphics.DrawPage(source.Pages[1], 0, 0, 100); else target.ImportPages(source, 1, 1); }
            var glyphs = source.Pages[1].Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict("T")!.GetDict("CharProcs")!;
            glyphs["a"] = new PdfRef(PdfStream.Create("100 0 d0 /X1 Do"u8.ToArray()));
            Bring();
            glyphs["a"] = new PdfRef(PdfStream.Create("100 0 d0 /X2 Do"u8.ToArray()));
            // The page as well: one that is as it was drawn before has its form already.
            source.Pages[1].Rotation = draw ? 90 : 0;
            Bring();
            // The page brings it as well, for viewers that look there: so what the list of the font has is asked for.
            var saved = PdfDocument.Open(target.ToArray()).Pages[1].Dictionary.GetDict("Resources")!;
            if (draw) saved = ((PdfStream)saved.GetDict("XObject")!.Entries.Values.Single().Resolve()).Dictionary.GetDict("Resources")!;
            Equal("X2", string.Join(' ', saved.GetDict("Font")!.GetDict("T")!.GetDict("Resources")!.GetDict("XObject")!.Entries.Keys), draw ? "drawn:" : "imported:");
        }
    }

    /// <summary>A page that comes to have the list of another, and one that was removed, are seen by the next call.</summary>
    [Fact]
    public static void PagesThatComeToShareAListAreSeenByTheNextCall()
    {
        var source = PdfDocument.Open(Shared(Simple(2)));
        var other = source.AddPage();
        _ = source.Catalog;
        Equal("00", Marks(Part(source, 0).ToArray()));
        // The added page alone has this one, until the first page gets it too. It shows nothing, and what its list names is of the other pages (NUXPDF-174).
        other.Dictionary["Resources"] = new PdfRef(new PdfDictionary { ["XObject"] = new PdfDictionary(source.Pages[1].Dictionary.GetDict("Resources")!.GetDict("XObject")!) });
        Equal(0, Lists(Part(source, 2), "XObject")[0], "a list of its own:");
        source.Pages[0].Dictionary["Resources"] = other.Dictionary["Resources"];
        Equal("00", Marks(Part(source, 0).ToArray()), "shared now:");
    }

    /// <summary>A save gives the pages another list, which they share again: a page that is imported then brings only its own of it.</summary>
    [Fact]
    public static void AfterASaveAPageBringsOnlyWhatItShowsOfTheNewList()
    {
        var source = PdfDocument.Open(Shared(Simple(4)));
        source.RemovePage(3);
        Equal("00", Marks(Part(source, 0).ToArray()), "before the save:");
        source.ToArray();
        Equal("01", Marks(Part(source, 1).ToArray()), "after it:");
    }

    /// <summary>What a form has under a name of its own is not that of the page, which another page shows.</summary>
    [Fact]
    public static void ANameThatAFormHasItselfIsNotOneOfThePage()
    {
        var pages = Simple(2);
        pages[0] = new("", ["/O Do"], [("o", Stream(Form + " /Resources <</XObject <</X1 @x0>>>>", "/X1 Do")), .. pages[0].Objects], ("XObject", "/O @o"));
        var source = PdfDocument.Open(Shared(pages));
        Equal("00", Marks(Part(source, 0).ToArray()), "imported:");
        source.RemovePage(1);
        Equal("00", Marks(source.ToArray()), "removed:");
    }

    /// <summary>One kind of the list is shared, and another is the page's own: what is unused in that says nothing of other pages.</summary>
    [Fact]
    public static void AKindThatOnlyThisPageHasStaysWhole()
    {
        var pages = Simple(2);
        pages[0] = pages[0] with { OfPage = "/Resources <</XObject @kindXObject /Font <</Unused <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>>>>>" };
        var part = Part(PdfDocument.Open(Shared(pages, "inherited")), 0);
        Equal((1, 1), (Lists(part, "XObject")[0], Lists(part, "Font")[0]));
    }

    /// <summary>Something that draws nothing NuxPdf knows of has the list: it keeps it whole, and that is told.</summary>
    [Fact]
    public static void AnUnknownHolderKeepsTheListWhole()
    {
        var pdf = PdfDocument.Open(Shared(Simple(3), catalog: "/PieceInfo <</Maker <</Resources @all>>>>"));
        pdf.RemovePage(0);
        Equal("00 01 02", Marks(pdf.ToArray()));
        Assert.Contains("does not know", Assert.Single(pdf.Warnings).Message);
    }

    /// <summary>A page with its forms unpacks to more than one call reads, though none of them does by itself.</summary>
    [Fact]
    public static void FormsThatUnpackToTooMuchTogetherKeepEverything()
    {
        string blank = Packed(new string(' ', 60 << 20));
        foreach (int forms in new[] { 2, 20 })
        {
            var pages = Simple(3);
            string[] each = [.. Enumerable.Range(0, forms).Select(i => $"B{i}")];
            pages[1] = pages[1] with { Content = ["/X1 Do " + string.Concat(each.Select(name => $"/{name} Do "))], Objects = [.. pages[1].Objects, .. each.Select(name => (name, blank))], Lists = [.. pages[1].Lists, ("XObject", string.Concat(each.Select(name => $"/{name} @{name} ")))] };
            var source = PdfDocument.Open(Shared(pages));
            var part = Part(source, 1);
            Equal(forms == 2 ? 3 : 23, Lists(part, "XObject")[0], $"{forms} forms:");
            Equal(forms == 2 ? 0 : 1, part.Warnings.Count, "warnings:");
            // The next call begins anew.
            part.ImportPages(source, 0, 1);
            Equal(1, Lists(part, "XObject")[1], "forms of the page that came next:");
        }
    }

    /// <summary>Content that is refused for what it unpacks to was unpacked all the same: it counts, and a page that is in order finds nothing left.</summary>
    [Fact]
    public static void WhatIsRefusedForItsSizeCountsToo()
    {
        // Packed twice, so that it is small.
        byte[] twice = NuxPdf.IO.Filters.Deflate(NuxPdf.IO.Filters.Deflate(new byte[65 << 20]));
        string blank = Stream(Form + " /Filter [/ASCIIHexDecode /FlateDecode /FlateDecode]", Convert.ToHexString(twice) + ">");
        foreach (int refused in new[] { 1, 20 })
        {
            var pages = Simple(refused + 2);
            for (int i = 0; i < refused; i++) pages[i] = pages[i] with { Content = [$"/B{i} Do"], Objects = [.. pages[i].Objects, ($"b{i}", blank)], Lists = [.. pages[i].Lists, ("XObject", $"/B{i} @b{i}")] };
            var part = new PdfDocument();
            part.ImportPages(PdfDocument.Open(Shared(pages)), 0, refused + 1);
            int all = Lists(part, "XObject")[0];
            Equal(refused == 1 ? 1 : all, Lists(part, "XObject")[^1], $"after {refused} that are refused:");
        }
    }

    /// <summary>A stream that all pages have is read once, also with a page a call, and again when the program changed it.</summary>
    [Fact]
    public static void ContentIsReadOnceForAStateOfTheSource()
    {
        var pages = Simple(200);
        string common = Packed(string.Concat(Enumerable.Range(0, 50_000).Select(i => $"/N{i % 100} ")) + new string(' ', 20 << 20));
        for (int i = 0; i < pages.Count; i++) pages[i] = pages[i] with { Content = [$"/X{i} Do /Common Do"] };
        pages[0] = pages[0] with { Objects = [.. pages[0].Objects, ("common", common)], Lists = [.. pages[0].Lists, ("XObject", "/Common @common")] };
        var source = PdfDocument.Open(Shared(pages));
        var target = new PdfDocument();
        var (_, bytes) = ThreadCpu.Cost(() => { for (int i = 0; i < pages.Count; i++) target.ImportPages(source, i, 1); });
        True(bytes < 1L << 28, $"{bytes >> 20} MB for 200 calls");
        Assert.Equal(Enumerable.Repeat(2, pages.Count), Lists(target, "XObject"));

        var held = (PdfStream)source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Get("X5")!;
        Equal(2, Lists(Part(source, 5), "XObject")[0]);
        // The program has the stream since before that call, and asks the document for nothing more.
        held.RawData = "/X6 Do"u8.ToArray();
        Equal(3, Lists(Part(source, 5), "XObject")[0], "after a change:");
        // The same with a list of streams.
        var streams = new PdfArray([PdfStream.Create("/X1 Do"u8.ToArray())]);
        source.Pages[7].Dictionary["Contents"] = streams;
        Assert.Equal(["X1"], Names(Part(source, 7)));
        streams.Items[0] = PdfStream.Create("/X2 Do"u8.ToArray());
        Assert.Equal(["X2"], Names(Part(source, 7)));
        static IEnumerable<string> Names(PdfDocument part) => part.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Keys;
    }

    /// <summary>
    /// Three thousand forms with the list of the pages, or with lists that share its forms, that each draw one with 100,000 names: the
    /// names are read once, and what a call or a save looks up is limited in all, not for each form.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void FormsThatEachLeadToManyNamesCostNoMoreThanACallMayCost(bool lists)
    {
        const int Forms = 3_000;
        string big = Packed(string.Concat(Enumerable.Range(0, 100_000).Select(i => $"/N{i} ")));
        var pages = Simple(2);
        pages[0] = new("", [string.Concat(Enumerable.Range(0, Forms).Select(i => $"/H{i} Do "))],
            [.. pages[0].Objects, ("big", big), .. Enumerable.Range(0, Forms).Select(i => ($"h{i}", Stream(Form + (lists ? " /Resources <</XObject @kindXObject>>" : " /Resources @all"), "/Big Do")))],
            ("XObject", "/Big @big " + string.Concat(Enumerable.Range(0, Forms).Select(i => $"/H{i} @h{i} "))));
        byte[] file = Shared(pages, "inherited");
        foreach (bool import in new[] { true, false })
            for (int attempt = 1; ; attempt++)
            {
                var source = PdfDocument.Open(file);
                if (!import) source.RemovePage(1);
                PdfDocument made = source;
                var (seconds, bytes) = ThreadCpu.Cost(() => { if (import) made = Part(source, 0); else source.ToArray(); });
                // A save looks at all that has one list together, so that comes to its end.
                Equal(import || lists, made.Warnings.Any(warning => warning.Message.Contains("cannot tell")), "told:");
                // What is told says how much is looked up, and what kind of file comes to it (NUXPDF-200).
                if (import || lists)
                    True(made.Warnings.Any(warning => warning.Kind == PdfWarningKind.StreamNotDecoded && warning.Message.StartsWith("The pages and the forms in them name more than NuxPdf looks up here: over 4,000,000 look-ups in one call or one save, and 4 more for each byte of their content,")
                        && warning.Message.Contains("Everything in the list of resources was kept")), "the warning says the bound: " + string.Join(" | ", made.Warnings.Select(warning => warning.Message)));
                True(bytes < 1L << 30, $"{bytes >> 20} MB");
                if (seconds < 4) break;
                InTime(attempt < 3, $"{(import ? "an import" : "a save")} took {seconds:0.00} s, measured three times");
            }
    }

    /// <summary>A page with one stream of a megabyte 1,000 times, each time as more of the same name: that is not made anew 1,000 times.</summary>
    [Fact]
    public static void ANameOverManyStreamsCostsNoMoreThanACallMayCost()
    {
        var pages = Simple(2);
        pages[0] = pages[0] with { Content = ["/X0 Do /A", Packed(new string('x', 1 << 20))] };
        var source = PdfDocument.Open(Shared(pages));
        var streams = source.Pages[0].Dictionary.GetArray("Contents")!;
        for (int i = 0; i < 1_000; i++) streams.Items.Add(streams.Items[1]);
        var (_, bytes) = ThreadCpu.Cost(() => Equal("00 01", Marks(Part(source, 0).ToArray())));
        True(bytes < 1L << 29, $"{bytes >> 20} MB");
    }

    /// <summary>A list of 100,000 names and content that names them all, or more names than are kept.</summary>
    [Theory, InlineData(100_000, 1), InlineData(600_000, 2)]
    public static void ManyNamesAreLookedUpOrTold(int names, int left)
    {
        string all = string.Concat(Enumerable.Range(0, names).Select(i => $"/N{i} "));
        var pages = Simple(3);
        pages[1] = new("", [all + "/X1 Do"], pages[1].Objects, [.. pages[1].Lists, ("Properties", string.Concat(Enumerable.Range(0, 100_000).Select(i => $"/N{i} <<>> ")))]);
        var part = Part(PdfDocument.Open(Shared(pages)), 1);
        Equal(left == 1 ? 1 : 3, Lists(part, "XObject")[0]);
        Equal(100_000, Lists(part, "Properties")[0]);
        Equal(left - 1, part.Warnings.Count, "warnings:");
    }

    // ---- content that takes names from a list which is not its own ----------------------------------------------

    /// <summary>
    /// Two pages. Something of the first has the list of the second as its own, and draws under a name that this list lacks:
    /// viewers take that from the page. What is drawn so has no list, and takes its picture from the list it is drawn within.
    /// </summary>
    private static byte[] DrawnUnderALackingName(string way, bool copy)
    {
        const string ofSecond = "/Resources @l2";
        string list = "", content = "", ofPage = "";
        var objects = new List<(string, string)> { ("g", Stream(Form, "/Im1 Do")) };
        switch (way)
        {
            case "form": (list, content) = ("/XObject <</F @f /G @g>>", "/F Do"); objects.Add(("f", Stream(Form + " /Resources @l2", "/G Do"))); break;
            case "glyph of the page":
                (list, content) = ($"/XObject <</F @f>> /Font <</T {Type3("@glyph", "")}>>", "/F Do");
                objects.Add(("f", Stream(Form + " /Resources @l2", "BT /T 1 Tf 10 10 Td (A) Tj ET"))); objects.Add(("glyph", Stream("", "100 0 d0 /Im1 Do"))); break;
            case "appearance": (list, ofPage) = ("/XObject <</G @g>>", "/Annots [<</Type /Annot /Subtype /Stamp /Rect [0 0 100 100] /F 4 /AP <</N @f>>>>]"); objects.Add(("f", Stream(Form + " /Resources @l2", "/G Do"))); break;
            case "font": (list, content) = ($"/XObject <</G @g>> /Font <</T {Type3("@glyph", "/Resources @l2")}>>", "BT /T 1 Tf 10 10 Td (A) Tj ET"); objects.Add(("glyph", Stream("", "100 0 d0 /G Do"))); break;
        }
        return Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", "<</Type /Pages /Count 2 /Kids [@p0 @p1]>>"),
            ("p0", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <<{list}>> /Contents @c0 {ofPage}>>"), ("c0", Stream("", content)),
            ("p1", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] {ofSecond} /Contents @c1>>"), ("c1", Stream("", "/Y Do")),
            ("l2", "<</XObject <</Im1 @x /Y @y>>>>"), ("x", Stream(Form, "% MARK00\n0 0 1 rg 10 10 60 40 re f")), ("y", Stream(Form, "% MARK01\n1 0 0 rg 0 0 9 9 re f")),
            .. objects.Select(one => (one.Item1, copy ? one.Item2.Replace("/Resources @l2", "/Resources <</XObject <</Im1 @x /Y @y>>>>") : one.Item2))]);
    }

    /// <summary>
    /// The list of a form, a font or an appearance keeps what is drawn with it by content that has no list, where its own content
    /// draws that under a name which the list lacks and a page has: the picture that is shown so was lost, without a word (NUXPDF-174).
    /// </summary>
    [Theory, InlineData("form"), InlineData("glyph of the page"), InlineData("appearance"), InlineData("font")]
    [InlineData("form", true), InlineData("glyph of the page", true), InlineData("appearance", true), InlineData("font", true)]
    public static void AListKeepsWhatIsDrawnWithItUnderANameItLacks(string way, bool copy = false)
    {
        // The list of the second page itself, or a list of its own that names the same.
        byte[] file = DrawnUnderALackingName(way, copy);
        var part = Part(PdfDocument.Open(file), 0);
        Equal("00", Marks(part.ToArray()), "imported:");
        var pdf = PdfDocument.Open(file);
        pdf.RemovePage(1);
        Equal("00", Marks(pdf.ToArray()), "removed:");
        var target = new PdfDocument();
        target.AddPage().Graphics.DrawPage(PdfDocument.Open(file).Pages[0], 0, 0, 100);
        if (way != "appearance") Equal("00", Marks(target.ToArray()), "drawn:");
        Equal(0, part.Warnings.Count + pdf.Warnings.Count + target.Warnings.Count(warning => warning.Kind != PdfWarningKind.AnnotationsNotDrawn), "warnings:");
        Equal("00", Marks(Part(PdfDocument.Open(file, new PdfOpenOptions { Strict = true }), 0).ToArray()), "imported in strict mode:");
    }

    /// <summary>
    /// A name that leads to more than eight things in the lists of the pages is not followed: all of the list is kept, with a warning, and strict mode
    /// refuses. With eight it is followed, and the list keeps what they draw with it and no more.
    /// </summary>
    [Theory, InlineData(9, false), InlineData(10, true), InlineData(12, true)]
    public static void AListStaysWholeWhereANameItLacksLeadsToMany(int count, bool many)
    {
        var pages = Simple(count);
        // Every page but the second has another form under /G: one fewer than there are pages.
        byte[] file = Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", $"<</Type /Pages /Count {count} /Kids [{string.Join(' ', Enumerable.Range(0, count).Select(i => $"@page{i}"))}]>>"),
            ("list", "<</XObject <</Im1 @shown /Y @x1>>>>"), ("shown", Stream(Form, "% MARK99\n")), ("f", Stream(Form + " /Resources @list", "/G Do")),
            .. Enumerable.Range(0, count).SelectMany(i => new[]
            {
                ($"page{i}", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources {(i == 1 ? "@list" : $"<</XObject <</F @f /G @g{i}>>>>")} /Contents @c{i}>>"), ($"c{i}", Stream("", i == 1 ? "/Y Do" : "/F Do")),
                ($"g{i}", Stream(Form, "/Im1 Do")), pages[i].Objects[0],
            })]);
        var part = Part(PdfDocument.Open(file), 0);
        Equal(many ? "01 99" : "99", Marks(part.ToArray()), "imported:");
        Equal(many ? 1 : 0, part.Warnings.Count(warning => warning.Kind == PdfWarningKind.StreamNotDecoded && warning.Message.Contains("cannot tell")), "told:");
        if (many) Assert.Throws<PdfFormatException>(() => Part(PdfDocument.Open(file, new PdfOpenOptions { Strict = true }), 0));
        else Equal("99", Marks(Part(PdfDocument.Open(file, new PdfOpenOptions { Strict = true }), 0).ToArray()), "imported in strict mode:");
        var pdf = PdfDocument.Open(file);
        pdf.RemovePage(1);
        Equal(many, Marks(pdf.ToArray()).Contains("01 "), "removed: everything of the list is kept");
        Equal(many ? 1 : 0, pdf.Warnings.Count(warning => warning.Message.Contains("cannot tell")), "told after a save:");
    }

    /// <summary>
    /// A form whose list lacks a name is drawn by another form, whose list has the name; what stands under it has no list and draws
    /// with the list of the first. Which of the two forms is met first, in the list of the page, in its content, by an annotation
    /// or in an earlier call, decides nothing: the first keeps what is drawn with its list (NUXPDF-174).
    /// </summary>
    [Theory]
    [InlineData("/F @f /E @e", "/F Do /E Do", ""), InlineData("/E @e /F @f", "/E Do /F Do", ""), InlineData("/E @e /F @f", "/F Do /E Do", ""), InlineData("/F @f /E @e", "/E Do", "")]
    [InlineData("/F @f", "/F Do", "/Annots [<</Type /Annot /Subtype /Stamp /Rect [0 0 100 100] /F 4 /AP <</N @e>>>>]")]
    [InlineData("/F @f", "/F Do", "/Annots [<</Type /Annot /Subtype /Stamp /Rect [0 0 100 100] /F 4 /AP <</N @plain>>>>]", 2)]
    [InlineData("/F @f", "/F Do", "", 2), InlineData("/F @f", "/F Do", "", 3), InlineData("/F @f", "/F Do", "", 4), InlineData("/F @f", "/F Do", "", 5)]
    public static void TheOrderInWhichFormsAreMetDecidesNothing(string list, string content, string ofPage, int other = 0)
    {
        // The third page leads to the form that has the name: by its list, by an annotation, by a mask of a graphics state, or by a glyph.
        string third = other switch
        {
            3 => "/Resources <<>> /Annots [<</Type /Annot /Subtype /Stamp /Rect [0 0 100 100] /F 4 /AP <</N @e>>>>]",
            4 => "/Resources <</ExtGState <</S <</SMask <</S /Alpha /G @e>>>>>>>>",
            5 => $"/Resources <</Font <</T {Type3("@glyph", "")}>>>>",
            _ => "/Resources <</XObject <</E @e>>>>",
        };
        string drawn = other switch { 3 => "", 4 => "/S gs 0 0 50 50 re f", 5 => "BT /T 1 Tf 10 10 Td (A) Tj ET", _ => "/E Do" };
        byte[] file = Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", "<</Type /Pages /Count 3 /Kids [@p0 @p1 @p2]>>"),
            ("p0", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <<{list}>>>> /Contents @c0 {ofPage}>>"), ("c0", Stream("", content)),
            ("p1", "<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</Red @red>>>> /Contents @c1>>"), ("c1", Stream("", "/Red Do")),
            ("p2", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] {third} /Contents @c2>>"), ("c2", Stream("", drawn)),
            ("e", Stream(Form + " /Resources <</XObject <</Outer @outer /F @f>>>>", "/F Do")), ("f", Stream(Form + " /Resources <</XObject <</Red @red>>>>", "/Outer Do")),
            ("outer", Stream(Form, "/Red Do")), ("red", Stream(Form, "% MARK01\n1 0 0 rg 0 0 9 9 re f")), ("plain", Stream(Form, "0 0 9 9 re f")),
            ("glyph", Stream("/Resources <</XObject <</Outer @outer /F @f>>>>", "100 0 d0 /F Do"))]);
        foreach (bool strict in new[] { false, true })
        {
            PdfDocument Open() => PdfDocument.Open(file, new PdfOpenOptions { Strict = strict });
            // In a call of its own first, and then the page that leads to the other form.
            var part = Part(Open(), 0, 2);
            Equal("01", Marks(part.ToArray()), $"imported, strict {strict}:");
            var source = Open();
            var after = new PdfDocument();
            after.ImportPages(source, 0, 1);
            _ = source.Catalog;
            after.ImportPages(source, 2, 1);
            Equal("01", Marks(after.ToArray()), $"imported from a source that was touched between the calls, strict {strict}:");
            var pdf = Open();
            pdf.RemovePage(1);
            Equal("01", Marks(pdf.ToArray()), $"removed, strict {strict}:");
            var target = new PdfDocument();
            source = Open();
            target.AddPage().Graphics.DrawPage(source.Pages[0], 0, 0, 100);
            target.ImportPages(source, 2, 1);
            Equal("01", Marks(target.ToArray()), $"drawn, and the other page imported, strict {strict}:");
            Equal(0, part.Warnings.Count + after.Warnings.Count + pdf.Warnings.Count + target.Warnings.Count(warning => warning.Kind != PdfWarningKind.AnnotationsNotDrawn), "warnings:");
        }
    }

    /// <summary>
    /// A program holds a list of the source and, between two calls, puts another form under a name in it, which is no sign to the
    /// document. The form of the page draws under that name, which its own list lacks, and the form there draws with that list.
    /// The second call follows the name as the list has it now: what was found for the first call is not used again, or the
    /// picture that the page shows now would be cut, without a word (NUXPDF-174).
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void ANameIsFollowedAsTheListsAreNowNotAsACallBeforeFoundThem(bool strict)
    {
        byte[] file = Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", "<</Type /Pages /Count 2 /Kids [@p0 @p1]>>"),
            ("p0", "<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</F @f /X @xa /Spare @xb>>>> /Contents @c0>>"), ("c0", Stream("", "/F Do")),
            ("p1", "<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</Red @red /Blue @blue>>>> /Contents @c1>>"), ("c1", Stream("", "/Red Do /Blue Do")),
            ("f", Stream(Form + " /Resources <</XObject <</Red @red /Blue @blue>>>>", "/X Do")), ("xa", Stream(Form, "/Red Do")), ("xb", Stream(Form, "/Blue Do")),
            ("red", Stream(Form, "% MARK01\n1 0 0 rg 0 0 9 9 re f")), ("blue", Stream(Form, "% MARK02\n0 0 1 rg 0 0 9 9 re f"))]);
        var source = PdfDocument.Open(file, new PdfOpenOptions { Strict = strict });
        // Handed out once, before the first call.
        var held = source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!;
        var first = Part(source, 0);
        Equal("01", Marks(first.ToArray()), "the first call:");
        held["X"] = held["Spare"]!;
        var second = Part(source, 0);
        Equal("02", Marks(second.ToArray()), "the second call, into another document:");
        var drawn = new PdfDocument();
        drawn.AddPage().Graphics.DrawPage(source.Pages[0], 0, 0, 100);
        Equal("02", Marks(drawn.ToArray()), "drawn:");
        held["X"] = new PdfRef(PdfStream.Create(Encoding.Latin1.GetBytes("/Red Do /Blue Do"), dict: new PdfDictionary { ["Type"] = new PdfName("XObject"), ["Subtype"] = new PdfName("Form"), ["BBox"] = new PdfArray(0, 0, 9, 9) }));
        Equal("01 02", Marks(Part(source, 0).ToArray()), "the third call, with a form that the program made:");
        Equal(0, first.Warnings.Count + second.Warnings.Count, "warnings:");
        True(!source.KeepsNamesThatDraw, "nothing is kept of a source that has handed out an object");
        // Only a source that has handed out nothing keeps what it found for its next call: a page a call would go through all lists each time.
        var untouched = PdfDocument.Open(file, new PdfOpenOptions { Strict = strict });
        Equal("01", Marks(Part(untouched, 0).ToArray()), "of a source as it was opened:");
        True(untouched.KeepsNamesThatDraw, "kept while the source is as it was opened");
        _ = untouched.Catalog;
        True(!untouched.KeepsNamesThatDraw, "and no longer once it has handed out an object");
    }

    private static byte[] FormThatLacksAName(bool named = true, string draws = "/X Do") => Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", "<</Type /Pages /Count 2 /Kids [@p0 @p1]>>"),
        ("p0", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</F @f {(named ? "/X @xa" : "")} /Spare @xb>>>> /Contents @c0>>"), ("c0", Stream("", "/F Do")),
        ("p1", "<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</Red @red /Blue @blue>>>> /Contents @c1>>"), ("c1", Stream("", "/Red Do /Blue Do")),
        ("f", Stream(Form + " /Resources <</XObject <</Red @red /Blue @blue>>>>", "% MARK07\n" + draws)), ("xa", Stream(Form, "/Red Do")), ("xb", Stream(Form, "/Blue Do")),
        ("red", Stream(Form, "% MARK01\n1 0 0 rg 0 0 9 9 re f")), ("blue", Stream(Form, "% MARK02\n0 0 1 rg 50 50 9 9 re f"))]);

    /// <summary>The form that a page of a document draws as F, and the names of the forms that its own list has.</summary>
    private static (PdfObject Form, string Names) FormOf(PdfDocument pdf, int page)
    {
        var form = pdf.Pages[page].Dictionary.GetDict("Resources")!.GetDict("XObject")!["F"]!.Resolve();
        return (form, string.Join(' ', ((PdfStream)form).Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Keys.Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// A form is copied once into a document, with what it uses of its list, and the pages of every later call draw the same
    /// copy. This one draws under a name that its list lacks. Between two calls a program puts another form under that name in
    /// the list of the page, which is no sign to the document, and that form draws a picture with the names of the first: the
    /// copy gets the entry for it then. Without that the page of the second call would come without the picture, and without
    /// a word. The copy stays the one it was, and the page of the first call looks as it did (NUXPDF-174).
    /// </summary>
    /// <param name="how">
    /// What happens between the calls besides: nothing ("held"), the source hands out a page ("touched"), loses the other page
    /// ("removed"), the form gets other content ("content") or loses the entry in its own list ("gone"), the target is saved
    /// ("saved"), the other page is imported ("third"); or the second call brings every page ("whole"), or the name is in
    /// no list at first ("added").
    /// </param>
    /// <param name="strict">The source is opened with Strict.</param>
    [Theory, InlineData("held", false), InlineData("held", true), InlineData("touched", false), InlineData("removed", true), InlineData("content", false), InlineData("gone", false),
     InlineData("saved", false), InlineData("third", true), InlineData("whole", false), InlineData("added", false), InlineData("added", true)]
    public static void AFormThatACallBeforeCopiedHasWhatItsLackingNameLeadsToNow(string how, bool strict)
    {
        byte[] file = FormThatLacksAName(named: how != "added");
        var alone = IndependentReader.RenderAll(Part(PdfDocument.Open(file), 0).ToArray())[0];
        var source = PdfDocument.Open(file, new PdfOpenOptions { Strict = strict });
        // Handed out before the first call.
        var held = source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!;
        var form = (PdfRef)held["F"]!;
        var itsOwn = ((PdfStream)form.Value).Dictionary;
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        if (how == "saved") Equal(how == "added" ? "07" : "01 07", Marks(target.ToArray()), "the first call:");
        // The other page has a name that the form under X draws with and lacks too: with it the form gets its list already.
        if (how == "third" && strict) RefusedBecauseMoreWouldCome(() => target.ImportPages(source, 1, 1));
        else if (how == "third") target.ImportPages(source, 1, 1);
        held["X"] = held["Spare"]!;
        if (how == "touched") _ = source.Pages[0].Dictionary;
        if (how == "removed") source.RemovePage(1);
        if (how == "gone") itsOwn.GetDict("Resources")!.GetDict("XObject")!.Remove("Blue");
        if (how == "content")
        {
            var entries = new PdfDictionary(itsOwn);
            entries.Remove("Length");
            form.Value = PdfStream.Create(Encoding.Latin1.GetBytes("/Red Do"), dict: entries);
        }
        void Again()
        {
            if (how == "whole") target.ImportPages(source);
            else target.ImportPages(source, 0, 1);
        }
        if (strict)
        {
            // More comes back than the page needs, and nothing tells which of it: a source in strict mode refuses that, and the copy stays as it was (NUXPDF-200).
            RefusedBecauseMoreWouldCome(Again);
            Equal(how == "added" ? "" : "Red", FormOf(target, 0).Names, "the copy of the form after the refusal:");
            Equal(1, target.Pages.Count, "pages after the refusal:");
            Equal(0, source.Warnings.Count + target.Warnings.Count, "warnings:");
            return;
        }
        Again();
        byte[] saved = target.ToArray();
        int last = how == "third" ? 2 : 1;
        var (first, names) = FormOf(target, 0);
        Equal("Blue Red", names, "the copy of the form names what it draws now, and what it drew:");
        True(ReferenceEquals(first, FormOf(target, last).Form), "both pages draw the one copy");
        Equal(1, Regex.Matches(PageTests.Reachable(saved).Text, "MARK07").Count, "the form is there once:");
        Equal("01 02 07", Marks(saved), "what the pages show:");
        True(SameLook(alone, IndependentReader.RenderAll(saved)[0]), "the page of the first call looks as it did");
        Equal(0, source.Warnings.Count, "warnings of the source:");
        ToldThatMoreCame(target);
    }

    /// <summary>The one warning that a form of an earlier call got its whole list back, and that content of other pages can have come with it (NUXPDF-200).</summary>
    private static void ToldThatMoreCame(PdfDocument target)
    {
        Equal(1, target.Warnings.Count, "warnings: " + string.Join(" | ", target.Warnings.Select(one => one.Message)));
        var warning = target.Warnings[0];
        Equal(PdfWarningKind.StreamNotDecoded, warning.Kind);
        True(warning.Message.Contains("content of pages that were not imported can have come along") && warning.Message.Contains("import all the pages in one call")
            && warning.Message.Contains("open that document again"), warning.Message);
    }

    /// <summary>A source in strict mode refuses the call that would give a form of an earlier call its whole list back.</summary>
    private static void RefusedBecauseMoreWouldCome(Action call)
    {
        PdfFormatException? refusal = null;
        try { call(); }
        catch (PdfFormatException thrown) { refusal = thrown; }
        True(refusal is not null, "the call is refused");
        True(refusal!.Message.Contains("content of pages that were not imported could come along") && refusal.Message.Contains("what the earlier imports brought is as it was"), refusal.Message);
        True(refusal.Message.Contains("Nothing in the file is damaged") && !refusal.Message.Contains("repair"), refusal.Message);
    }

    /// <summary>
    /// The same form where nothing can have changed: the list of its copy stays as it was cut, whatever number of calls
    /// bring it. That is a source as it was opened, and a form whose lacking name is in no list of the source, a tag of
    /// marked content for one, until a list has it. No second copy is made either way (NUXPDF-174).
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void AFormThatACallBeforeCopiedKeepsItsShortListWhereNothingCanHaveChanged(bool strict)
    {
        var asOpened = PdfDocument.Open(FormThatLacksAName(), new PdfOpenOptions { Strict = strict });
        var target = new PdfDocument();
        for (int call = 0; call < 3; call++) target.ImportPages(asOpened, 0, 1);
        Equal("Red", FormOf(target, 0).Names, "of a source as it was opened:");
        True(ReferenceEquals(FormOf(target, 0).Form, FormOf(target, 2).Form), "one copy");
        Equal("01 07", Marks(target.ToArray()), "what the pages show:");

        var source = PdfDocument.Open(FormThatLacksAName(named: false, draws: "/Tag BMC /Red Do EMC"), new PdfOpenOptions { Strict = strict });
        var held = source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!;
        target = new PdfDocument();
        for (int call = 0; call < 3; call++)
        {
            target.ImportPages(source, 0, 1);
            _ = source.Pages[0].Dictionary;
        }
        byte[] saved = target.ToArray();
        Equal("Red", FormOf(target, 0).Names, "a name that is in no list, of a source that has handed out its pages:");
        Equal("01 07", Marks(saved), "what the pages show:");
        Equal(1, Regex.Matches(PageTests.Reachable(saved).Text, "MARK07").Count, "the form is there once:");
        // The program gives the name something to stand for.
        held["Tag"] = held["Spare"]!;
        Equal(0, asOpened.Warnings.Count + source.Warnings.Count + target.Warnings.Count, "warnings, while nothing came back:");
        if (strict)
        {
            RefusedBecauseMoreWouldCome(() => target.ImportPages(source, 0, 1));
            Equal("Red", FormOf(target, 0).Names, "after the refusal:");
            return;
        }
        target.ImportPages(source, 0, 1);
        Equal("Blue Red", FormOf(target, 0).Names, "once a list has the name:");
        True(ReferenceEquals(FormOf(target, 0).Form, FormOf(target, 3).Form), "one copy");
        ToldThatMoreCame(target);
    }

    /// <summary>
    /// Each way that the warning names keeps out what only other pages show, and gives no warning: all pages in one call, the
    /// import before the program takes a page from the source, and a source that is opened again. A strict source goes
    /// through too (NUXPDF-200).
    /// </summary>
    [Theory, InlineData("one call", false), InlineData("one call", true), InlineData("before", false), InlineData("before", true), InlineData("again", false), InlineData("again", true)]
    public static void EachWayThatTheWarningNamesBringsNoMore(string way, bool strict)
    {
        byte[] file = FormThatLacksAName();
        PdfDocument Open() => PdfDocument.Open(file, new PdfOpenOptions { Strict = strict });
        var source = Open();
        var target = new PdfDocument();
        if (way != "before") _ = source.Pages[0].Dictionary;
        if (way == "one call") target.ImportPages(source, 0, 2);
        else
        {
            target.ImportPages(source, 0, 1);
            target.ImportPages(way == "again" ? Open() : source, 0, 1);
            if (way == "before") _ = source.Pages[0].Dictionary;
        }
        Equal(2, target.Pages.Count, "pages:");
        Equal(0, source.Warnings.Count + target.Warnings.Count, "warnings:");
        // In one call both pages are there, and the second shows the blue form itself.
        for (int page = 0; page < (way == "one call" ? 1 : 2); page++) Equal(way == "one call" ? "Blue Red" : "Red", FormOf(target, page).Names, $"the list of the form on page {page + 1}:");
    }

    /// <summary>
    /// Every second page of a file is imported, a page a call, from a source that has handed out its pages. Each page has a list
    /// of its own that names the pictures of all pages, and so has the one form that all pages draw. What comes is what those
    /// pages show, and the form once: the calls after the first do not bring the pictures of the other pages for it (NUXPDF-174).
    /// </summary>
    [Theory, InlineData("/Tag BMC /X0 Do EMC", "00 02 04 06 08 10 77"), InlineData("/X0 Do /Lead Do", "00 01 02 03 04 05 06 07 08 09 10 11 77")]
    public static void AFormThatAllPagesDrawComesOnceAndWithWhatItShows(string draws, string comes)
    {
        string all = string.Concat(Enumerable.Range(0, 12).Select(i => $"/X{i} @x{i} "));
        byte[] file = Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", $"<</Type /Pages /Count 12 /Kids [{string.Join(' ', Enumerable.Range(0, 12).Select(i => $"@p{i}"))}]>>"),
            .. Enumerable.Range(0, 12).SelectMany(i => new[] { ($"p{i}", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <<{all} /F @f /Lead @lead>>>> /Contents @c{i}>>"), ($"c{i}", Stream("", $"/X{i} Do /F Do")),
                ($"x{i}", Stream(Form, $"% MARK{i:00}\n0 0 1 rg {i} 10 60 40 re f")) }),
            ("f", Stream(Form + $" /Resources <</XObject <<{all}>>>>", "% MARK77\n" + draws)), ("lead", Stream(Form, "0 0 9 9 re f"))]);
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        for (int page = 0; page < 12; page += 2)
        {
            _ = source.Pages[page].Dictionary;
            target.ImportPages(source, page, 1);
        }
        byte[] saved = target.ToArray();
        // Where a name that the form lacks leads to a form, that can draw with any name of the list from the second call on: the list is whole then, as without the cut.
        Equal(comes, Marks(saved), "what comes:");
        Equal(1, Regex.Matches(PageTests.Reachable(saved).Text, "MARK77").Count, "the form is there once:");
        True(ReferenceEquals(FormOf(target, 0).Form, FormOf(target, 5).Form), "one copy");
        Equal(0, source.Warnings.Count, "warnings of the source:");
        // Told once, however many calls there are, and only where the list came back (NUXPDF-200).
        if (draws.Contains("Lead")) ToldThatMoreCame(target);
        else Equal(0, target.Warnings.Count, "warnings:");
    }

    /// <summary>
    /// A source in strict mode refuses the call that would give a form of an earlier call its whole list back, before anything is
    /// changed: the target saves the same bytes as before the call, also where two forms would get their lists and the names lead to
    /// ten different things. A call after it that meets no such name is not refused, and one that meets it is refused again (NUXPDF-200).
    /// </summary>
    [Fact]
    public static void ARefusalBecauseMoreWouldComeLeavesTheTargetAsItWas()
    {
        const string all = "/Red @red /Blue @blue /Secret @secret";
        var objects = new List<(string, string)>
        {
            ("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", $"<</Type /Pages /Count 13 /Kids [{string.Join(' ', Enumerable.Range(0, 13).Select(i => $"@p{i}"))}]>>"),
            ("p0", "<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</F1 @f1 /F2 @f2 /X1 @xa /X2 @xa>>>> /Contents @c0>>"), ("c0", Stream("", "/F1 Do /F2 Do")),
            ("p1", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <<{all}>>>> /Contents @c1>>"), ("c1", Stream("", "/Red Do /Blue Do /Secret Do")),
            ("p2", "<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</Blue @blue>>>> /Contents @c2>>"), ("c2", Stream("", "/Blue Do")),
            ("f1", Stream(Form + $" /Resources <</XObject <<{all}>>>>", "% MARK07\n/X1 Do")), ("f2", Stream(Form + $" /Resources <</XObject <<{all}>>>>", "% MARK08\n/X2 Do")),
            ("xa", Stream(Form, "/Red Do")), ("xs", Stream(Form, "/Secret Do")),
            ("red", Stream(Form, "% MARK01\n1 0 0 rg 0 0 9 9 re f")), ("blue", Stream(Form, "% MARK02\n0 0 1 rg 50 50 9 9 re f")), ("secret", Stream(Form, "% MARK09\n0 1 0 rg 20 70 9 9 re f")),
        };
        for (int i = 0; i < 10; i++)
        {
            objects.Add(($"p{i + 3}", "<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</F1 @f1 /F2 @f2 /Spare1 @xs /Spare2 @y" + i + ">>>> /Contents @c0>>"));
            objects.Add(($"y{i}", Stream(Form, $"% {i}\n/Blue Do")));
        }
        var source = PdfDocument.Open(Make(objects), new PdfOpenOptions { Strict = true });
        var target = new PdfDocument { Reproducible = true };
        target.ImportPages(source, 0, 1);
        for (int i = 0; i < 10; i++)
        {
            var held = source.Pages[3 + i].Dictionary.GetDict("Resources")!.GetDict("XObject")!;
            (held["X1"], held["X2"]) = (held["Spare1"]!, held["Spare2"]!);
        }
        byte[] before = target.ToArray();
        Equal("01 07 08", Marks(before), "the first call:");
        for (int again = 0; again < 2; again++)
        {
            RefusedBecauseMoreWouldCome(() => target.ImportPages(source, 3, 10));
            Equal(1, target.Pages.Count, "pages after the refusal:");
            True(before.AsSpan().SequenceEqual(target.ToArray()), "the target saves what it saved before the call that was refused");
        }
        // A page that draws neither form and has neither name.
        target.ImportPages(source, 2, 1);
        Equal("01 02 07 08", Marks(target.ToArray()), "a call that meets no such name:");
        Equal(0, source.Warnings.Count + target.Warnings.Count, "warnings:");
    }

    /// <summary>
    /// What a form of an earlier call shows must not get less by what a later call does to its list. A program puts another form
    /// under the name that the form lacks, in the list of the page and in the form's own list, the same one or a third: the page of
    /// the later call shows what the name leads to, and the first page what it showed. And a second form that lacks a name gets,
    /// through it, a form whose list has a name that the first one lacks: both get their lists, and the page shows what the source
    /// shows (NUXPDF-200).
    /// </summary>
    [Theory, InlineData("own"), InlineData("other"), InlineData("through")]
    public static void AFormOfACallBeforeShowsNoLessForWhatAProgramPutInItsList(string how)
    {
        const string all = "/Red @red /Blue @blue /Secret @secret";
        (string, string)[] pictures = [("red", Stream(Form, "% MARK01\n1 0 0 rg 0 0 20 20 re f")), ("blue", Stream(Form, "% MARK02\n0 0 1 rg 50 50 20 20 re f")), ("secret", Stream(Form, "% MARK09\n0 1 0 rg 20 70 20 20 re f"))];
        byte[] file = how == "through"
            ? Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", "<</Type /Pages /Count 2 /Kids [@p0 @p1]>>"),
                ("p0", "<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</F @f /FP @fp /X @xa /W @xa /Spare @gw /Spare2 @gz>>>> /Contents @c0>>"), ("c0", Stream("", "/F Do /FP Do")),
                ("p1", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <<{all} /Mid2 @mid2>>>> /Contents @c1>>"), ("c1", Stream("", "/Red Do /Blue Do /Secret Do /Mid2 Do")),
                ("f", Stream(Form + $" /Resources <</XObject <<{all}>>>>", "% MARK07\n/X Do /Z Do")), ("fp", Stream(Form + " /Resources <</XObject <</Red @red /Secret @secret /Mid2 @mid2>>>>", "% MARK08\n/W Do")),
                ("xa", Stream(Form, "/Red Do")), ("gw", Stream(Form, "/Mid2 Do")), ("gz", Stream(Form, "/Blue Do")), ("mid2", Stream(Form + " /Resources <</XObject <</F @f>>>>", "% MARK06\n/F Do")), .. pictures])
            : Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", "<</Type /Pages /Count 2 /Kids [@p0 @p1]>>"),
                ("p0", "<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</F @f /X @xa /Spare @xb /Spare2 @xc>>>> /Contents @c0>>"), ("c0", Stream("", "/F Do")),
                ("p1", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <<{all}>>>> /Contents @c1>>"), ("c1", Stream("", "/Red Do /Blue Do /Secret Do")),
                ("f", Stream(Form + $" /Resources <</XObject <<{all}>>>>", "% MARK07\n/X Do")), ("xa", Stream(Form, "/Red Do")), ("xb", Stream(Form, "/Blue Do")), ("xc", Stream(Form, "/Red Do 0 0 0 rg 90 90 5 5 re f")), .. pictures]);
        var red = IndependentReader.RenderAll(Part(PdfDocument.Open(file), 0).ToArray())[0];
        var source = PdfDocument.Open(file);
        PdfDictionary Own(PdfDictionary list, string name) => ((PdfStream)list[name]!.Resolve()).Dictionary.GetDict("Resources")!.GetDict("XObject")!;
        var held = source.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!;
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        Equal("Red", FormOf(target, 0).Names, "the first call:");
        if (how == "through")
        {
            held["W"] = held["Spare"]!;
            Own(source.Pages[1].Dictionary.GetDict("Resources")!.GetDict("XObject")!, "Mid2")["Z"] = held["Spare2"]!;
        }
        else
        {
            held["X"] = held["Spare"]!;
            Own(held, "F")["X"] = held[how == "own" ? "Spare" : "Spare2"]!;
        }
        target.ImportPages(source, 0, 1);
        byte[] saved = target.ToArray();
        True(SameLook(red, IndependentReader.RenderAll(saved)[0]), "the page of the first call looks as it did");
        // The copy of the form is the one of the first call, with all that its list had then: whatever the page has under the name can draw with it.
        Equal("Blue Red Secret", FormOf(target, 0).Names, "the copy of the form has its list:");
        True(ReferenceEquals(FormOf(target, 0).Form, FormOf(target, 1).Form), "both pages draw the one copy");
        var ofPage = PdfDocument.Open(saved).Pages[1].Dictionary.GetDict("Resources")!.GetDict("XObject")!;
        string Content(string name) => Encoding.Latin1.GetString(((PdfStream)ofPage[name]!.Resolve()).Decode());
        if (how == "through")
        {
            Equal("/Mid2 Do", Content("W"), "what the page of the second call has under the name:");
            Equal("Mid2 Red Secret", string.Join(' ', Own(ofPage, "FP").Entries.Keys.Order(StringComparer.Ordinal)), "the second form has its list:");
            Equal("F Z", string.Join(' ', Own(Own(ofPage, "FP"), "Mid2").Entries.Keys.Order(StringComparer.Ordinal)), "and the form in it has its own:");
        }
        else Equal("/Blue Do", Content("X"), "what the page of the second call has under the name:");
        Equal(how == "through" ? "01 02 06 07 08 09" : "01 02 07 09", Marks(saved), "what came:");
        ToldThatMoreCame(target);
    }

    /// <summary>
    /// A source in strict mode refuses an import for damage in a page that is not imported: the lists of resources and of
    /// annotations of the other pages are read too, to tell what belongs to which page. The refusal then says that the damage
    /// is not in the pages of the call, and which page leads to it (NUXPDF-200). It says so only where that is known: not when
    /// a page of the call leads to the damaged object as well, and not for the page that has it.
    /// </summary>
    /// <param name="where">
    /// What of the second page is damaged: an annotation, which is read because a form of the first page draws under a name that its
    /// list lacks ("annotation"); the list of its annotations ("annotations"); a kind of its resources ("kind"); a form under the name
    /// that the form of the first page lacks ("form"); or an annotation that the first page lists as well ("both").
    /// </param>
    [Theory, InlineData("annotation"), InlineData("annotations"), InlineData("kind"), InlineData("form"), InlineData("both")]
    public static void ARefusalForDamageInAPageThatIsNotImportedSaysSo(string where)
    {
        string deep = new string('[', 230) + "1" + new string(']', 230);
        var (second, bad) = where switch
        {
            "annotations" => ("/Resources <</XObject <</Red @red>>>> /Annots @bad", $"[{deep}]"),
            "kind" => ("/Resources <</XObject @bad>>", $"<</Red @red /X {deep}>>"),
            "form" => ("/Resources <</XObject <</Red @red /Lack @bad>>>>", Stream(Form + $" /X {deep}", "0 0 1 1 re f")),
            _ => ("/Resources <</XObject <</Red @red>>>> /Annots [@bad]", $"<</Type /Annot /Subtype /Square /Rect [0 0 5 5] /X {deep}>>"),
        };
        byte[] file = Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", "<</Type /Pages /Count 3 /Kids [@p0 @p1 @p2]>>"),
            ("p0", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</F @f>>>> /Contents @c0 {(where == "both" ? "/Annots [@bad]" : "")}>>"), ("c0", Stream("", "/F Do")),
            ("p1", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] {second} /Contents @c1>>"), ("c1", Stream("", "/Red Do")),
            ("p2", "<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</Red @red>>>> /Contents @c1>>"),
            ("f", Stream(Form + " /Resources <</XObject <</Red @red /Blue @blue>>>>", "% MARK07\n/Lack Do /Red Do")),
            ("red", Stream(Form, "% MARK01\n1 0 0 rg 0 0 9 9 re f")), ("blue", Stream(Form, "% MARK02\n0 0 1 rg 50 50 9 9 re f")), ("bad", bad)]);
        const string NotHere = "What was refused is not in the pages that were to be imported or drawn: everything that they lead to can be read.";
        PdfDocument Strict() => PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        string Refused(Action<PdfDocument, PdfDocument> call, PdfDocument? source = null)
        {
            var target = new PdfDocument();
            string message = Assert.Throws<PdfFormatException>(() => call(source ?? Strict(), target)).Message;
            Equal(0, target.Pages.Count(page => page.Imported), "pages that came:");
            return message;
        }
        var calls = new (string What, Action<PdfDocument, PdfDocument> Call)[]
        {
            ("imported", (source, target) => target.ImportPages(source, 0, 1)),
            ("drawn", (source, target) => target.AddPage(new PageSize(100, 100)).Graphics.DrawPage(source.Pages[0], 0, 0, 100)),
        };
        foreach (var (what, call) in calls)
        {
            string message = Refused(call);
            True(message.StartsWith("Object ") && message.Contains("Open it without Strict"), $"{what}, what the source said stays: {message}");
            if (where == "both") True(!message.Contains(NotHere), $"{what}, nothing is said of another page where a page of the call leads to the damage: {message}");
            else True(message.EndsWith(NotHere + " It is page 2 of that document that leads to it. NuxPdf also reads the lists of resources and of annotations of the other pages, to tell what belongs to which page."), $"{what}: {message}");
        }
        // The page that has the damage, alone and with the first: nothing is said of another page.
        True(!Refused((source, target) => target.ImportPages(source, 1, 1)).Contains(NotHere), "the damaged page itself");
        True(!Refused((source, target) => target.ImportPages(source, 0, 2)).Contains(NotHere), "the damaged page with the first");
        if (where is "annotation" or "form")
        {
            // A page that was removed is still read for the name, and has no number.
            var removed = Strict();
            removed.RemovePage(1);
            True(Refused(calls[0].Call, removed).Contains(NotHere + " It is a page that was removed from that document that leads to it."), "after the page was removed");
        }
        // Without Strict the page comes, with what it shows.
        var part = new PdfDocument();
        part.ImportPages(PdfDocument.Open(file), 0, 1);
        Equal("01 02 07", Marks(part.ToArray()), "imported without Strict:");
    }

    // ---- lists of the pages' own that name what all pages show (NUXPDF-174) ---------------------------------------

    /// <summary>
    /// The pages as some programs write them: each with a list of its own that names what all pages show, written into the
    /// page ("own") or as an object ("object").
    /// </summary>
    private static byte[] ListsOfTheirOwn(IReadOnlyList<Shown> pages, string how = "own", params (string Name, string Body)[] objects)
    {
        string all = "<<" + string.Concat(pages.SelectMany(page => page.Lists).GroupBy(list => list.Kind, list => list.Entries).Select(kind => $"/{kind.Key} <<{string.Join(' ', kind)}>> ")) + ">>";
        return Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", $"<</Type /Pages /Count {pages.Count} /Kids [{string.Join(' ', pages.Select((_, i) => $"@page{i}"))}]>>"),
            .. pages.SelectMany((page, i) => page.Objects.Append(($"page{i}", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources {(how == "own" ? all : $"@list{i}")} {page.OfPage} /Contents [{string.Join(' ', page.Content.Select((_, part) => $"@c{i}_{part}"))}]>>"))
                .Concat(how == "own" ? [] : [($"list{i}", all)])
                .Concat(page.Content.Select((content, part) => ($"c{i}_{part}", Stream("", content))))),
            .. objects]);
    }

    /// <summary>
    /// For every way that content leads to something, with a list of its own for each page that names what all pages show: a
    /// page takes along the pictures, forms and patterns that it shows and not those of the others, and looks as it did.
    /// What a font, a graphics state written into the list or a layer holds comes along as before.
    /// </summary>
    [Theory, InlineData("own"), InlineData("object")]
    public static void APageWithAListOfItsOwnTakesAlongWhatItShows(string how)
    {
        var ways = Ways().Where(way => !way.What.Contains("shared list")).ToList();
        // Marks are numbered as in Ways, so the pages are told by their place there.
        var marks = Ways().Select((way, i) => (way, i)).Where(one => !one.way.What.Contains("shared list")).Select(one => one.i).ToList();
        byte[] file = ListsOfTheirOwn(ways, how);
        int[] all = [.. Enumerable.Range(0, ways.Count)];
        // Not in a list as a reference to a picture, form or pattern, so in every page's list for good.
        int[] always = [.. all.Where(page => ways[page].What is "mask" or "glyph" or "layer")];
        string Of(IEnumerable<int> pages) => Marks(pages.Union(always).Order().Select(page => marks[page]));
        var source = PdfDocument.Open(file);
        foreach (int page in all)
        {
            var part = Part(source, page);
            Equal(Of([page]), Marks(part.ToArray()), $"imported: {ways[page].What};");
            Equal("", string.Join(" / ", part.Warnings), $"warnings: {ways[page].What};");
            var without = PdfDocument.Open(file);
            without.RemovePage(page);
            Equal(Of(all.Where(other => other != page)), Marks(without.ToArray()), $"removed: {ways[page].What};");
            Equal("", string.Join(" / ", without.Warnings), $"warnings after it was removed: {ways[page].What};");
        }
        True(source.AsOpened && source.Warnings.Count == 0, "nothing was done to the source");
        var together = Part(source, all);
        var half = PdfDocument.Open(file);
        int[] even = [.. all.Where(page => page % 2 == 0)];
        foreach (int page in all.Except(even).Reverse()) half.RemovePage(page);
        Equal(Of(even), Marks(half.ToArray()), "half of it:");
        var (was, parts, left) = (IndependentReader.RenderAll(file), IndependentReader.RenderAll(together.ToArray()), IndependentReader.RenderAll(half.ToArray()));
        foreach (int page in all) True(SameLook(was[page], parts[page]), $"{ways[page].What} looks as it did, imported");
        for (int i = 0; i < even.Length; i++) True(SameLook(was[even[i]], left[i]), $"{ways[even[i]].What} looks as it did, after its neighbours were removed");
        // All pages in one call, and a save without a removal: nothing is of others, and nothing is looked at.
        var whole = new PdfDocument();
        var again = PdfDocument.Open(file);
        whole.ImportPages(again, 0, all.Length);
        Equal(Marks(marks), Marks(whole.ToArray()), "all pages in a call:");
        Equal(0L, again.ListEntriesCounted, "entries gone through:");
    }

    /// <summary>Pages that each show a form by way of something with a full copy of the page's list, which names the forms of all pages, and a form with such a copy that nothing draws.</summary>
    private static byte[] CopiesOfTheList(string holder, int count = 3)
    {
        // A form that no page draws is kept with what it draws, so the forms around the marks are named only where pages draw them.
        string list = $"/XObject <<{string.Concat(Enumerable.Range(0, count).Select(i => $"/X{i} @x{i} " + (holder == "form" ? $"/W{i} @w{i} " : "")))}/Junk @junk>>";
        // Fonts stay in a list, so each page has its own font alone.
        return Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", $"<</Type /Pages /Count {count} /Kids [{string.Join(' ', Enumerable.Range(0, count).Select(i => $"@page{i}"))}]>>"),
            ("junk", Stream(Form + $" /Resources <<{list}>>", "")),
            .. Enumerable.Range(0, count).SelectMany(i => new[]
            {
                ($"page{i}", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <<{list} /Font <</T @t{i}>>>> /Contents @c{i}>>"),
                ($"c{i}", Stream("", holder == "form" ? $"/W{i} Do" : "BT /T 1 Tf 10 10 Td (A) Tj ET")),
                ($"x{i}", Stream(Form, $"% MARK{i:00}\n0 0 1 rg {i} 10 60 40 re f")), ($"w{i}", Stream(Form + $" /Resources <<{list}>>", $"/X{i} Do")),
                ($"g{i}", Stream("", $"100 0 d0 /X{i} Do")), ($"t{i}", Type3($"@g{i}", $"/Resources <<{list}>>")),
            })]);
    }

    /// <summary>
    /// A form or a Type 3 font that carries a full copy of the page's list brings what its own content names of it. That holds for one
    /// that nothing draws too, which stays because its page's list names it.
    /// </summary>
    [Theory, InlineData("form"), InlineData("font")]
    public static void WhatCarriesACopyOfThePagesListTakesAlongWhatItShows(string holder)
    {
        byte[] file = CopiesOfTheList(holder);
        Equal("00 01 02", Marks(file), "the file:");
        for (int page = 0; page < 3; page++)
        {
            var part = Part(PdfDocument.Open(file), page);
            Equal(Marks([page]), Marks(part.ToArray()), "imported:");
            var target = new PdfDocument();
            target.AddPage(new PageSize(100, 100)).Graphics.DrawPage(PdfDocument.Open(file).Pages[page], 0, 0, 100);
            Equal(Marks([page]), Marks(target.ToArray()), "drawn:");
            var without = PdfDocument.Open(file);
            without.RemovePage(page);
            byte[] saved = without.ToArray();
            Equal(Marks(new[] { 0, 1, 2 }.Where(other => other != page)), Marks(saved), "removed:");
            Equal(0, part.Warnings.Count + target.Warnings.Count + without.Warnings.Count, "warnings:");
            var (was, now, drawn) = (IndependentReader.RenderAll(file), IndependentReader.RenderAll(saved), IndependentReader.Render(target.ToArray()));
            True(SameLook(was[page], IndependentReader.Render(part.ToArray())) && SameLook(was[page], drawn), "the page looks as it did");
            True(SameLook(was[page == 0 ? 1 : 0], now[0]), "the first page that stays looks as it did");
        }
    }

    /// <summary>
    /// Fonts are not taken out of a list of its own: the settings of a field (/DA) can name one that no content names, and a
    /// viewer that draws the field anew may look for it there.
    /// </summary>
    [Fact]
    public static void FontsStayInAListOfItsOwn()
    {
        byte[] file = Make([("catalog", "<</Type /Catalog /Pages @pages /AcroForm <</Fields [@field] /DA (/Helv 9 Tf) /NeedAppearances true>>>>"), ("pages", "<</Type /Pages /Count 2 /Kids [@p0 @p1]>>"),
            ("p0", "<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</Font <</Helv @font /Other @other>>>> /Contents @c0 /Annots [@field]>>"), ("c0", Stream("", "")),
            ("field", "<</Type /Annot /Subtype /Widget /FT /Tx /T (t) /V (text) /Rect [10 10 90 30] /P @p0 /AP <</N @look>>>>"), ("look", Stream(Form + " /Resources <</Font <</Helv @font /Other @other>>>>", "")),
            ("p1", "<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</Font <</Helv @font /Other @other>>>> /Contents @c1>>"), ("c1", Stream("", "BT /Helv 9 Tf (a) Tj /Other 9 Tf (b) Tj ET")),
            ("font", "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>"), ("other", "<</Type /Font /Subtype /Type1 /BaseFont /Courier>>")]);
        var part = Part(PdfDocument.Open(file), 0);
        var page = PdfDocument.Open(part.ToArray()).Pages[0].Dictionary;
        Equal("Helv Other", string.Join(' ', page.GetDict("Resources")!.GetDict("Font")!.Entries.Keys), "the page:");
        var look = (PdfStream)((PdfDictionary)page.GetArray("Annots")!.Items[0].Resolve()).GetDict("AP")!.Get("N")!;
        Equal("Helv Other", string.Join(' ', look.Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Keys), "the appearance:");
        var without = PdfDocument.Open(file);
        without.RemovePage(1);
        Equal("Helv Other", string.Join(' ', PdfDocument.Open(without.ToArray()).Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Keys), "after the other page was removed:");
    }

    /// <summary>
    /// Where the content of a page cannot be read, all of its list is kept, with a warning, and strict mode refuses: as for a list
    /// that pages share. A list that names nothing of other pages is not asked what is used of it, so damage in the content of
    /// its page changes nothing, in strict mode either: also where the lists are too many to look at all of them before
    /// the content is read.
    /// </summary>
    [Theory, InlineData(true, 3), InlineData(false, 3), InlineData(false, 60)]
    public static void AListOfItsOwnIsKeptWholeAndToldWhereItCannotBeTold(bool namesOthers, int count)
    {
        var pages = Simple(count);
        // More names for the page's own form: 240,000 entries in the lists of the 60 pages.
        string More(int i) => count == 3 ? "" : string.Concat(Enumerable.Range(0, 3_999).Select(k => $" /N{k} @x{i}"));
        // Each page with a list of its own: of all three forms, or of its own form alone.
        string all = "<</XObject <</X0 @x0 /X1 @x1 /X2 @x2>>>>";
        byte[] file = Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", $"<</Type /Pages /Count {count} /Kids [{string.Join(' ', Enumerable.Range(0, count).Select(i => $"@page{i}"))}]>>"),
            .. Enumerable.Range(0, count).SelectMany(i => pages[i].Objects.Concat([($"page{i}", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources {(namesOthers ? all : $"<</XObject <</X{i} @x{i}{More(i)}>>>>")} /Contents @c{i}>>"),
                ($"c{i}", i == 1 ? Stream(" /Filter /FlateDecode", "no such data") : Stream("", $"/X{i} Do"))]))]);
        PdfDocument Open(bool strict = false) => PdfDocument.Open(file, new PdfOpenOptions { Strict = strict });
        var part = Part(Open(), 1);
        Equal(namesOthers ? "00 01 02" : "01", Marks(part.ToArray()), "imported:");
        Equal(namesOthers ? 1 : 0, part.Warnings.Count(warning => warning.Kind == PdfWarningKind.StreamNotDecoded && warning.Message.Contains("cannot tell")), "told:");
        if (namesOthers) Assert.Throws<PdfFormatException>(() => Part(Open(strict: true), 1));
        else Equal("01", Marks(Part(Open(strict: true), 1).ToArray()), "imported in strict mode:");
        // The other pages are in order.
        Equal("00", Marks(Part(Open(strict: true), 0).ToArray()), "the first page:");
        if (count > 3)
        {
            // Lists that name nothing of each other tell nothing however many are gone through: after 2,000 entries for each page of the
            // call the content is read instead. That is one list of 4,000 here for a page a call, and 30 for 58 pages in one call.
            var source = Open();
            for (int i = 2; i < count; i++) Equal(i.ToString("00"), Marks(Part(source, i).ToArray()), "a page a call:");
            True(source.ListEntriesCounted is > 2_000 and <= 4_100, $"{source.ListEntriesCounted} entries were gone through, a page a call");
            source = Open();
            var many = new PdfDocument();
            many.ImportPages(source, 2, count - 2);
            Equal(string.Join(' ', Enumerable.Range(2, count - 2).Select(i => i.ToString("00"))), Marks(many.ToArray()), "58 pages in a call:");
            True(source.ListEntriesCounted is > 116_000 and <= 120_100, $"{source.ListEntriesCounted} entries were gone through for 58 pages in a call");
        }
        var pdf = Open();
        pdf.RemovePage(0);
        Equal(namesOthers ? "00 01 02" : string.Join(' ', Enumerable.Range(1, count - 1).Select(i => i.ToString("00"))), Marks(pdf.ToArray()), "removed:");
        Equal(namesOthers ? 1 : 0, pdf.Warnings.Count(warning => warning.Message.Contains("cannot tell")), "told after a save:");
    }

    /// <summary>
    /// What an annotation of a removed page looks like can have a copy of the list too. What it shows goes with the page, from
    /// the lists of the pages that stay and from the copy that their annotations have.
    /// </summary>
    [Fact]
    public static void WhatAnAnnotationOfARemovedPageShowsGoesWithIt()
    {
        var pages = Simple(3);
        string all = "<</XObject <</X0 @x0 /X1 @x1 /X2 @x2>>>>";
        byte[] file = Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", "<</Type /Pages /Count 3 /Kids [@page0 @page1 @page2]>>"),
            .. Enumerable.Range(0, 3).SelectMany(i => pages[i].Objects.Concat([
                ($"page{i}", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources {all} /Contents @c{i} /Annots [<</Type /Annot /Subtype /Stamp /Rect [0 0 100 100] /F 4 /AP <</N @look{i}>>>>]>>"),
                ($"look{i}", Stream($"{Form} /Resources {all}", $"/X{i} Do")), ($"c{i}", Stream("", "0 g"))]))]);
        var pdf = PdfDocument.Open(file);
        pdf.RemovePage(1);
        Equal("00 02", Marks(pdf.ToArray()), "removed:");
        Equal(0, pdf.Warnings.Count, "warnings:");
        Equal("02", Marks(Part(PdfDocument.Open(file), 2).ToArray()), "imported:");
    }

    /// <summary>
    /// A removed page can show something only by what a graphics state draws: the form of its mask, its font, or the state of a
    /// pattern that is a shading; or by a glyph that has a list of its own. That goes with the page as well.
    /// </summary>
    [Theory]
    [InlineData("mask"), InlineData("font of a state"), InlineData("state of a shading"), InlineData("glyph")]
    public static void WhatARemovedPageShowsByAStateOrAGlyphGoesWithIt(string way)
    {
        var pages = Simple(3);
        // The last is shown by no page: it is the own of each list, and stays where it is.
        const string all = "/XObject <</X0 @x0 /X1 @x1 /X2 @x2 /U @unused>>";
        (string Kind, string Content) Of(int i) => way switch
        {
            "mask" => ($"/ExtGState <</S <</SMask <</S /Alpha /G @look{i}>>>>>>", "/S gs 0 0 9 9 re f"),
            "font of a state" => ($"/ExtGState <</S <</Font [@font{i} 1]>>>>", "/S gs BT 10 10 Td (A) Tj ET"),
            "state of a shading" => ($"/Pattern <</P <</PatternType 2 /Shading <</ShadingType 2 /ColorSpace /DeviceGray /Coords [0 0 9 9] /Function <</FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1>>>> /ExtGState <</SMask <</S /Alpha /G @look{i}>>>>>>>>", "/Pattern cs /P scn 0 0 9 9 re f"),
            _ => ($"/Font <</T {Type3($"@glyph{i}", "")}>>", "BT /T 1 Tf 10 10 Td (A) Tj ET"),
        };
        byte[] file = Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", "<</Type /Pages /Count 3 /Kids [@page0 @page1 @page2]>>"), ("unused", Stream(Form, "% MARK77\n")),
            .. Enumerable.Range(0, 3).SelectMany(i => pages[i].Objects.Concat([
                ($"page{i}", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <<{all} {Of(i).Kind}>> /Contents @c{i}>>"), ($"c{i}", Stream("", Of(i).Content)),
                ($"look{i}", Stream($"{Form} /Resources <<{all}>>", $"/X{i} Do")), ($"font{i}", Type3($"@glyph{i}", $"/Resources <<{all}>>")),
                ($"glyph{i}", Stream(way == "glyph" ? $"/Resources <<{all}>>" : "", $"100 0 d0 /X{i} Do"))]))]);
        Equal("00 01 02 77", Marks(file), "the file:");
        var pdf = PdfDocument.Open(file);
        pdf.RemovePage(1);
        byte[] saved = pdf.ToArray();
        Equal("00 02 77", Marks(saved), "removed:");
        Assert.All(PdfDocument.Open(saved).Pages, page => Equal(3, page.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Count, "the list of a page that stays names"));
        Equal(0, pdf.Warnings.Count, "warnings:");
        // And each page that stays shows what it showed.
        for (int i = 0; i < 2; i++) Equal(i == 0 ? "00" : "02", Marks(Part(PdfDocument.Open(saved), i).ToArray()), $"page {i} of what was saved:");
        Equal("02", Marks(Part(PdfDocument.Open(file), 2).ToArray()), "imported:");
    }

    // ---- what lists of their own cost -----------------------------------------------------------------------

    /// <summary>
    /// Five thousand pages, each with a list of its own, an object, that names the same 200 forms. A page a call looks at the
    /// lists of two pages to see that what a list names is of others, not at all 5,000, and takes along one form.
    /// </summary>
    [Fact]
    public static void APageACallOfListsOfTheirOwnLooksAtFewLists()
    {
        const int Pages = 5_000, Names = 200;
        string names = string.Concat(Enumerable.Range(0, Names).Select(i => $"/X{i} @x{i} "));
        byte[] file = Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", $"<</Type /Pages /Count {Pages} /Kids [{string.Join(' ', Enumerable.Range(0, Pages).Select(i => $"@page{i}"))}]>>"),
            .. Enumerable.Range(0, Names).Select(i => ($"x{i}", Stream(Form, $"% MARK{i:00}\n"))),
            .. Enumerable.Range(0, Pages).SelectMany(i => new[] { ($"page{i}", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject @list{i}>> /Contents @c{i}>>"), ($"list{i}", $"<<{names}>>"), ($"c{i}", Stream("", $"/X{i % Names} Do")) })]);
        var source = PdfDocument.Open(file);
        var one = Part(source, 2_700);
        Assert.Equal([1], Lists(one, "XObject"));
        True(source.ListEntriesCounted <= 3 * (Names + 1), $"{source.ListEntriesCounted} entries were gone through for one page");
        for (int attempt = 1; ; attempt++)
        {
            source = PdfDocument.Open(file);
            var (seconds, bytes) = ThreadCpu.Cost(() => { for (int i = 0; i < Pages; i++) Assert.Equal([1], Lists(Part(source, i), "XObject")); });
            True(source.ListEntriesCounted <= 3 * (Names + 1), $"{source.ListEntriesCounted} entries were gone through for all pages");
            True(bytes < Pages * (256L << 10), $"{bytes >> 20} MB");
            if (seconds < 20) break;
            InTime(attempt < 3, $"a page a call took {seconds:0.00} s, measured three times");
        }
    }

    /// <summary>
    /// A file can pack long lists into little: 300 pages that each name one form 5,000 times, in 100 KB or so. To see that
    /// the form of the first page is not of others, all would have to be gone through. That ends at 100,000 entries and one for every two
    /// bytes of the file: the list comes whole, as it always did, with a warning, and strict mode refuses.
    /// </summary>
    [Fact]
    public static void ListsThatNameMoreThanTheFileHasBytesAreNotGoneThrough()
    {
        var made = new PdfDocument();
        PdfRef Shows(string mark) => new(PdfStream.Create(Encoding.Latin1.GetBytes($"% {mark}\n"), dict: new PdfDictionary { ["Type"] = new PdfName("XObject"), ["Subtype"] = new PdfName("Form"), ["BBox"] = new PdfArray(0, 0, 9, 9) }));
        var (first, other, unused) = (Shows("MARK00"), Shows("MARK01"), Shows("MARK02"));
        string Short(int i) => string.Concat((char)('a' + i % 26), (char)('a' + i / 26 % 26), (char)('a' + i / 676));
        for (int page = 0; page < 300; page++)
        {
            var names = new PdfDictionary();
            if (page == 0) (names["A"], names["B"]) = (first, unused);
            else for (int i = 0; i < 5_000; i++) names[Short(i)] = other;
            var added = made.AddPage();
            added.Dictionary["Resources"] = new PdfDictionary { ["XObject"] = names };
            added.Dictionary["Contents"] = new PdfRef(PdfStream.Create(Encoding.Latin1.GetBytes(page == 0 ? "/A Do" : "/bbb Do")));
        }
        byte[] file = made.ToArray();
        True(300 * 5_000 > PdfDocument.ListEntriesFree + file.Length / PdfDocument.BytesPerListEntry + 100_000, $"the file has {file.Length} bytes");
        var source = PdfDocument.Open(file);
        var part = new PdfDocument();
        var (seconds, _) = ThreadCpu.Cost(() => part.ImportPages(source, 0, 1));
        Equal("00 02", Marks(part.ToArray()), "imported:");
        Equal(1, part.Warnings.Count(warning => warning.Kind == PdfWarningKind.StreamNotDecoded && warning.Message.Contains("cannot tell")), "told:");
        True(source.ListEntriesCounted <= PdfDocument.ListEntriesFree + file.Length / PdfDocument.BytesPerListEntry + 5_001, $"{source.ListEntriesCounted} entries were gone through");
        InTime(seconds < 5, $"it took {seconds:0.00} s");
        Assert.Throws<PdfFormatException>(() => new PdfDocument().ImportPages(PdfDocument.Open(file, new PdfOpenOptions { Strict = true }), 0, 1));
        // A page whose list names what the next page names is told at once.
        Equal("01", Marks(Part(PdfDocument.Open(file), 7).ToArray()), "another page:");
    }

    /// <summary>
    /// Where the bound lies: lists that name up to 100,000 things and one for every two bytes of the file are gone through, and
    /// longer ones are not. Only the last page names what the first does not show, so all lists are needed, and past the bound the list stays whole. A file of this kind
    /// has more bytes than that for its entries, so a stream that cannot be packed brings it to just under and just over, at two sizes.
    /// </summary>
    [Theory, InlineData(400_000), InlineData(800_000)]
    public static void TheBoundOnListsIsWhereItIsSaidToBe(int entries)
    {
        byte[] File(long padding)
        {
            var made = new PdfDocument();
            PdfRef Shows(string mark) => new(PdfStream.Create(Encoding.Latin1.GetBytes($"% {mark}\n"), dict: new PdfDictionary { ["Type"] = new PdfName("XObject"), ["Subtype"] = new PdfName("Form"), ["BBox"] = new PdfArray(0, 0, 9, 9) }));
            var (first, other, late) = (Shows("MARK00"), Shows("MARK01"), Shows("MARK02"));
            string Short(int i) => string.Concat((char)('a' + i % 26), (char)('a' + i / 26 % 26), (char)('a' + i / 676));
            var noise = new byte[padding];
            new Random(7).NextBytes(noise);
            made.Catalog["Padding"] = new PdfRef(PdfStream.Create(noise));
            for (int page = 0, left = entries; left > 0; page++)
            {
                var names = new PdfDictionary();
                // The first page shows one, and names one of the last page and one of the second: that is told by the second list.
                if (page == 0) (names["A"], names["B"], names["C"]) = (first, late, other);
                else for (int i = 0; i < 5_000 && left > 0; i++, left--) names[Short(i)] = other;
                var added = made.AddPage();
                added.Dictionary["Resources"] = new PdfDictionary { ["XObject"] = names };
                added.Dictionary["Contents"] = new PdfRef(PdfStream.Create(Encoding.Latin1.GetBytes(page == 0 ? "/A Do" : "/aaa Do")));
            }
            // The last page alone names what the first does not show.
            var last = made.AddPage();
            last.Dictionary["Resources"] = new PdfDictionary { ["XObject"] = new PdfDictionary { ["B"] = late } };
            last.Dictionary["Contents"] = new PdfRef(PdfStream.Create(Encoding.Latin1.GetBytes("/B Do")));
            return made.ToArray();
        }
        // Each page counts as one, and each entry: this much is gone through before the last page.
        long steps = entries + entries / 5_000 + 4, needed = 2 * (steps - 100_000) - File(0).Length;
        True(needed > 10_000, $"the file has {needed} bytes fewer than its lists need");
        foreach (bool over in new[] { false, true })
        {
            byte[] file = File(needed + (over ? -6_000 : 6_000));
            long bound = 100_000 + file.Length / 2;
            True(over ? steps > bound + 2_000 && steps < bound + 4_000 : steps < bound - 2_000 && steps > bound - 4_000, $"{steps} against {bound}");
            var part = Part(PdfDocument.Open(file), 0);
            Equal(over ? "00 01 02" : "00", Marks(part.ToArray()), $"imported, over {over}:");
            Equal(over ? 1 : 0, part.Warnings.Count(warning => warning.Message.Contains("cannot tell")), $"told, over {over}:");
        }
    }

    /// <summary>
    /// A program that splits a file page by page and touches it between the calls: the lists of all pages are not counted again
    /// for each call. Each page names twenty forms of its own and shows one, so every list has to be gone through to see that the
    /// others are of no other page. A list that has changed since is seen: the next call counts anew.
    /// </summary>
    [Fact]
    public static void ASourceThatIsTouchedBetweenTheCallsIsNotCountedAgain()
    {
        const int Pages = 300, Names = 20;
        byte[] file = Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", $"<</Type /Pages /Count {Pages} /Kids [{string.Join(' ', Enumerable.Range(0, Pages).Select(i => $"@page{i}"))}]>>"),
            .. Enumerable.Range(0, Pages).SelectMany(i => Enumerable.Range(0, Names).Select(k => ($"x{i}n{k}", Stream(Form, k == 0 ? $"% MARK{i % 100:00}\n" : "% MARK99\n")))
                .Concat([($"page{i}", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <<{string.Concat(Enumerable.Range(0, Names).Select(k => $"/X{k} @x{i}n{k} "))}>>>> /Contents @c{i}>>"), ($"c{i}", Stream("", "/X0 Do"))]))]);
        var source = PdfDocument.Open(file);
        var target = new PdfDocument();
        for (int i = 0; i < 100; i++)
        {
            _ = source.Catalog;
            target.ImportPages(source, i, 1);
        }
        Assert.All(Lists(target, "XObject"), count => Equal(Names, count, "a list of its own stays whole:"));
        True(source.ListEntriesCounted <= Pages * (Names + 1) + 1, $"{source.ListEntriesCounted} entries were gone through in 100 calls");
        Equal(1, source.NamedCountedAnew, "how often the lists were counted:");
        Equal(0, target.Warnings.Count, "warnings:");
        // A page of the source is removed between the calls: it still counts, so nothing is counted again.
        source.RemovePage(Pages - 1);
        source.RemovePage(0);
        Assert.Equal([Names], Lists(Part(source, 100), "XObject"));
        Equal(1, source.NamedCountedAnew, "how often the lists were counted, with two pages removed:");
        // Another page comes to name what page 150 does not show.
        var named = source.Pages[149].Dictionary.GetDict("Resources")!.GetDict("XObject")!["X5"]!;
        source.Pages[7].Dictionary.GetDict("Resources")!.GetDict("XObject")!["More"] = named;
        Assert.Equal([Names - 1], Lists(Part(source, 149), "XObject"));
        Assert.Equal([Names], Lists(Part(source, 150), "XObject"));
        Equal(2, source.NamedCountedAnew, "how often the lists were counted, with the change:");
    }

    /// <summary>
    /// Every second page of forty is removed; each names a form of its own and the logo of all in a list of its own, and shows both.
    /// The first page that stays shows the logo, and that ends the look: one page is read, and none of the twenty that were removed.
    /// Where no page that stays shows what the removed pages showed, the pages that stay and name it are read, and then the removed ones.
    /// </summary>
    [Theory, InlineData(true, 1), InlineData(false, 40)]
    public static void AfterRemovingWhatAPageThatStaysShowsIsStruckBeforeARemovedPageIsRead(bool shown, int read)
    {
        const int Pages = 40;
        byte[] file = Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", $"<</Type /Pages /Count {Pages} /Kids [{string.Join(' ', Enumerable.Range(0, Pages).Select(i => $"@page{i}"))}]>>"),
            ("logo", Stream(Form, "% MARK99\n")),
            .. Enumerable.Range(0, Pages).SelectMany(i => new[] { ($"x{i}", Stream(Form, $"% MARK{i:00}\n")),
                ($"page{i}", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources <</XObject <</X @x{i} /Logo @logo>>>> /Contents @c{i}>>"), ($"c{i}", Stream("", shown || i % 2 == 1 ? "/X Do /Logo Do" : "/X Do")) })]);
        var pdf = PdfDocument.Open(file);
        for (int i = Pages - 1; i > 0; i -= 2) pdf.RemovePage(i);
        byte[] saved = pdf.ToArray();
        Equal(string.Join(' ', Enumerable.Range(0, Pages / 2).Select(i => (2 * i).ToString("00"))) + (shown ? " 99" : ""), Marks(saved), "removed:");
        Equal(read, pdf.PagesReadForListsOfTheirOwn, "pages read:");
        Equal(0, pdf.Warnings.Count, "warnings:");
    }

    /// <summary>
    /// A cover is removed whose picture every page names in a list of its own and none shows: the picture leaves the file, each list
    /// is written back where it stood, so that no object is added, and the pages look as they did. A cover whose picture no other
    /// page names costs no reading of content at all.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public static void ACoverIsRemovedWithItsPictureThatEveryPageNames(bool named)
    {
        byte[] File(int count)
        {
            var pages = Simple(count);
            string list(int i) => $"<</XObject <<{(named || i == 0 ? "/X0 @x0 " : "")}{(i > 0 ? $"/X{i} @x{i}" : "")}>> /ExtGState <</G <</LW 1>>>>>>";
            return Make([("catalog", "<</Type /Catalog /Pages @pages>>"), ("pages", $"<</Type /Pages /Count {count} /Kids [{string.Join(' ', Enumerable.Range(0, count).Select(i => $"@page{i}"))}]>>"),
                .. Enumerable.Range(0, count).SelectMany(i => pages[i].Objects.Concat([($"page{i}", $"<</Type /Page /Parent @pages /MediaBox [0 0 100 100] /Resources {list(i)} /Contents @c{i}>>"), ($"c{i}", Stream("", $"/G gs /X{i} Do"))]))]);
        }
        int Objects(byte[] pdf) => Regex.Matches(Encoding.Latin1.GetString(pdf), @"\d+ 0 obj").Count;
        byte[] Saved(PdfDocument pdf) { pdf.CompressObjects = false; return pdf.ToArray(); }
        byte[] file = File(40);
        var without = PdfDocument.Open(file);
        without.RemovePage(0);
        byte[] saved = Saved(without);
        Equal(Marks(Enumerable.Range(1, 39)), Marks(saved), "removed:");
        Equal(0, without.Warnings.Count, "warnings:");
        // The page, its content and its picture are gone, and nothing came for them.
        Equal(Objects(Saved(PdfDocument.Open(file))) - 3, Objects(saved), "objects:");
        True(PdfDocument.Open(saved).Pages.All(page => page.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Count == 1), "each list names what its page shows");
        var (was, now) = (IndependentReader.RenderAll(file), IndependentReader.RenderAll(saved));
        for (int page = 1; page < 40; page += 13) True(SameLook(was[page], now[page - 1]), $"page {page + 1} looks as it did");
        for (int attempt = 1; ; attempt++)
        {
            double Cost(int count)
            {
                var pdf = PdfDocument.Open(File(count));
                pdf.RemovePage(0);
                return ThreadCpu.Cost(() => pdf.ToArray()).Seconds;
            }
            var (few, many) = (Cost(1_000), Cost(8_000));
            if (many < 24 * Math.Max(few, 0.02)) break;
            InTime(attempt < 3, $"8,000 pages took {many:0.00} s and 1,000 took {few:0.00} s, measured three times");
        }
    }
}

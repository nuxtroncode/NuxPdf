using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-113. Whatever the content of a page leaves open or closes too often, what is drawn over it comes out where
/// it was asked for, and what the page showed stays.
/// </summary>
public static class StampOverDamageTests
{
    // Eight points from the left edge and from the bottom: a blue square of the page. The stamp is red, further right.
    private const string Blue = " 0 0 1 rg 10 10 20 20 re f ";
    private static readonly Area BlueAt = new(10, 10, 30, 30), RedAt = new(140, 10, 180, 50);

    /// <summary>A page of 200 by 60 with the content in streams, a font F1 and a layer PA that is hidden. The first stream is object 5.</summary>
    private static byte[] Page(string more, params string[] streams) => Pages([(more, streams)]);

    /// <summary>The same with several pages. The objects of the first are those from 3 on.</summary>
    private static byte[] Pages(IReadOnlyList<(string More, string[] Streams)> pages)
    {
        const string Resources = "/Resources <</Properties <</PA 4 0 R>> /ExtGState <</G1 <</CA 0.5 /ca 0.5>>>> /Font <</F1 <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>> /Q <</Type /Font /Subtype /Type1 /BaseFont /Courier>>>>>>";
        var objects = new List<string> { "<</Type /Catalog /Pages 2 0 R /OCProperties <</OCGs [4 0 R] /D <</OFF [4 0 R]>>>>>>", "" };
        var kids = new List<string>();
        foreach (var (more, streams) in pages)
        {
            kids.Add(objects.Count + 1 + " 0 R");
            int first = objects.Count + (kids.Count == 1 ? 3 : 2);
            objects.Add($"<</Type /Page /Parent 2 0 R {(more.Contains("/MediaBox") ? "" : "/MediaBox [0 0 200 60]")} {more} /Contents [{string.Join(' ', streams.Select((_, i) => first + i + " 0 R"))}] {Resources}>>");
            if (kids.Count == 1) objects.Add("<</Type /OCG /Name (Layer A)>>");
            objects.AddRange(streams.Select(stream => RawPdf.Stream("", Encoding.Latin1.GetBytes(stream))));
        }
        objects[1] = $"<</Type /Pages /Count {kids.Count} /Kids [{string.Join(' ', kids)}]>>";
        return RawPdf.Build("/Root 1 0 R", [.. objects]);
    }

    /// <summary>Puts a red square of 40 by 40 on each page where <see cref="RedAt"/> says, whichever way it is turned.</summary>
    private static PdfDocument Stamp(PdfDocument doc)
    {
        foreach (var page in doc.Pages)
        {
            var box = page.Box;
            // The place in the page as it is shown, from its top left corner.
            var (x, y) = page.Rotation switch { 0 => (140.0, box.Height - 50), 90 => (10.0, 140.0), 180 => (box.Width - 180, 10.0), _ => (box.Height - 50, box.Width - 180) };
            using var g = page.CreateGraphics();
            g.DrawRectangle(null, PdfColor.FromRgb(255, 0, 0), x, y, 40, 40);
        }
        return doc;
    }

    private static void Shows(byte[] pdf, int blue, string what) => Shows(IndependentReader.Render(pdf), blue, what);

    private static void Shows(RenderedPage drawn, int blue, string what)
    {
        var red = drawn.InkIn(RedAt);
        Equal(1600, red.Pixels, what + ", pixels of the stamp:");
        True(red.Mean is { R: > 250, G: < 5, B: < 5 }, $"{what}, the stamp is red and not {red.Mean}");
        var first = drawn.InkIn(BlueAt);
        Equal(blue, first.Pixels, what + ", pixels of the square of the page:");
        if (blue > 0) True(first.Mean is { R: < 5, G: < 5, B: > 250 }, $"{what}, the square is blue and not {first.Mean}");
        Equal(1600 + blue, drawn.InkIn().Pixels, what + ", pixels in all:");
    }

    private static readonly (string What, string[] Streams)[] Leftovers =
    [
        ("nothing", [Blue]),
        ("saved states", [Blue + "q q 1 0 0 -1 0 20 cm"]),
        ("very many saved states", [Blue + string.Concat(Enumerable.Repeat("q ", 3000)) + "1 0 0 -1 0 20 cm"]),
        ("changed state", [Blue + "0 1 -1 0 7 7 cm 0 0 1 1 re W n"]),
        ("one restore too many", ["q Q Q" + Blue + "1 0 0 -1 0 20 cm"]),
        ("restores too many", ["Q Q " + Blue + "Q 1 0 0 -1 0 20 cm q Q Q Q 2 0 0 2 0 0 cm"]),
        // As the page is without the stamp, a restore too many does nothing: the square is moved by all three.
        ("restores between changes", ["1 0 0 1 5 0 cm Q 1 0 0 1 5 5 cm Q Q 1 0 0 1 -10 -5 cm" + Blue]),
        ("restores in several streams", ["1 0 0 1 5 0 cm", "Q 1 0 0 1 5 5 cm q", "Q Q 1 0 0 1 -10 -5 cm Q" + Blue, "Q 1 0 0 -1 0 0 cm q"]),
        ("a font named Q", ["q 1 0 0 1 0 0 cm BT /Q 9 Tf ET Q" + Blue]),
        ("a font named Q, left open", [Blue + "q 1 0 0 -1 0 20 cm BT /Q 9 Tf ET"]),
        ("a text object", [Blue + "BT /F1 9 Tf 0 0 1 rg 3 Tr 50 Tz"]),
        ("text as a clip", [Blue + "BT /F1 9 Tf 7 Tr 50 20 Td (abc) Tj"]),
        ("a hidden layer", [Blue + "/OC /PA BDC 60 10 9 9 re f"]),
        ("hidden layers", [Blue + "/OC /PA BDC /P BMC EMC /OC /PA BDC q", "/OC /PA BDC 60 10 9 9 re f"]),
        ("a hidden layer in text", [Blue + "/P BMC BT /OC /PA BDC /F1 9 Tf (abc) Tj"]),
        ("a hidden layer around text", [Blue + "/OC /PA BDC BT /F1 9 Tf (abc) Tj"]),
        ("a layer closed too often", ["EMC EMC" + Blue + "/OC /PA BDC EMC EMC"]),
        ("a path", [Blue + "50 5 m 100 5 l 100 50 l"]),
        ("a path that is to clip", [Blue + "50 5 10 10 re W"]),
        ("a clip without a path", [Blue + "50 5 10 10 re n W*"]),
        ("a string", [Blue + "BT (abc (d\\) e"]),
        ("a string after a backslash", [Blue + "(abc\\"]),
        ("a string in hexadecimal", [Blue + "<4142"]),
        ("an array", [Blue + "BT [(a) 5 [ (b"]),
        ("a dictionary", [Blue + "/P <</MCID 0 /A <</B [1 "]),
        ("a dictionary after a key", [Blue + "/P <</MCID "]),
        ("a comment", [Blue + "q % and no line end"]),
        ("the start of an inline image", [Blue + "BI /W 4 /H"]),
        ("two streams that share a string", [Blue + "q (abc", "Q Q) Tj"]),
    ];

    [Fact]
    public static void AStampIsShownOverContentThatLeavesAnythingOpenOrClosesItTooOften()
    {
        byte[] stamped = Stamp(PdfDocument.Open(Pages([.. Leftovers.Select(each => ("", each.Streams))]))).ToArray();
        // Once more, over what the first stamp wrote.
        byte[] twice = Stamp(PdfDocument.Open(stamped)).ToArray();
        foreach (var (pdf, how) in new[] { (stamped, "stamped once"), (twice, "stamped twice") })
        {
            var drawn = IndependentReader.RenderAll(pdf);
            for (int i = 0; i < Leftovers.Length; i++) Shows(drawn[i], 400, $"content that leaves {Leftovers[i].What}, {how}");
        }
    }

    [Fact]
    public static void OnATurnedPageToo()
    {
        string[] contents = ["1 0 0 1 5 5 cm Q 1 0 0 1 -5 -5 cm" + Blue + "Q 1 0 0 -1 0 20 cm", Blue + "/OC /PA BDC BT (abc", Blue + "50 5 m 100 50 l"];
        var pages = (from content in contents from turn in new[] { 90, 180, 270 } select ($"/Rotate {turn}", new[] { content })).ToList();
        var drawn = IndependentReader.RenderAll(Stamp(PdfDocument.Open(Pages(pages))).ToArray());
        for (int i = 0; i < pages.Count; i++) Shows(drawn[i], 400, $"{pages[i].Item2[0]}, {pages[i].Item1}");
    }

    [Fact]
    public static void AfterSomethingWasDrawnBeneathToo()
    {
        byte[] file = Page("", "1 0 0 1 5 5 cm Q 1 0 0 1 -5 -5 cm" + Blue + "q /OC /PA BDC 1 0 0 -1 0 20 cm");
        var doc = PdfDocument.Open(file);
        using (var g = doc.Pages[0].CreateGraphics(PdfContentLayer.Under)) g.DrawRectangle(null, PdfColor.White, 1, 1, 5, 5);
        Shows(Stamp(doc).ToArray(), 400, "beneath and over");
    }

    [Fact]
    public static void AfterAMergeAndFromAProtectedFileToo()
    {
        var doc = PdfDocument.Open(Page("", "Q 1 0 0 1 5 5 cm Q 1 0 0 1 -5 -5 cm" + Blue + "/OC /PA BDC (abc"));
        doc.Security.Encrypt("secret", "owner");
        byte[] file = doc.ToArray();
        var merged = PdfDocument.Merge(PdfDocument.Open(file, "owner"), PdfDocument.Open(file, "owner"));
        merged.Security.RemoveEncryption();
        foreach (var page in IndependentReader.RenderAll(Stamp(merged).ToArray())) Shows(page, 400, "merged");
    }

    [Theory]
    [InlineData("")]                // the data of 16 bytes is all there, and what ends it is not
    [InlineData("\0\0\0\0")]
    [InlineData("\0\0 q BT /OC /PA BDC 1 0 0 -1 0 20 cm 0 0 1 1 re W n ")]
    [InlineData("\0\0 EI\0Q ")]     // what looks like the end of it is not
    public static void AfterAnInlineImageThatDoesNotEnd(string data)
    {
        string image = "q 20 0 0 20 60 30 cm BI /W 4 /H 4 /BPC 8 /CS /G ID " + (data.Length == 0 ? new string('\0', 16) : data);
        var drawn = IndependentReader.Render(Stamp(PdfDocument.Open(Page("", Blue + image))).ToArray());
        Equal(1600, drawn.InkIn(RedAt).Pixels, "pixels of the stamp:");
        Equal(400, drawn.InkIn(BlueAt).Pixels, "pixels of the square of the page:");
    }

    [Fact]
    public static void AnInlineImageIsNotReadAsContent()
    {
        // Its 16 bytes hold what ends an image, and a Q after it: the content is balanced, and stays as it is.
        string content = Blue + "q 20 0 0 20 60 30 cm BI /W 4 /H 4 /BPC 8 /CS /G ID \x01 EI \x80\x81 Q Q Q \x02\x03 EI Q";
        var doc = Stamp(PdfDocument.Open(Page("", content)));
        var contents = doc.Pages[0].Dictionary.GetArray("Contents")!;
        Equal(content, Encoding.Latin1.GetString(((PdfStream)contents[1].Resolve()).Decode()));
        Equal("\nQ \n", Encoding.Latin1.GetString(((PdfStream)contents[2].Resolve()).Decode()));
    }

    private const string Image = "BI /W 2 /H 2 /BPC 8 /CS /G ID ", Large = "q 20 0 0 20 60 30 cm BI /W 4 /H 4 /BPC 8 /CS /G ID ";

    /// <summary>What a viewer reads otherwise than another: where an image ends, and whether "1q" is an operator.</summary>
    [Fact]
    public static void WhereViewersReadTheContentDifferentlyThePageAndTheStampAreShownToo()
    {
        string[] contents =
        [
            Image + "abcd EI Q 0 0 1 rg 80 5 9 9 re f",
            Image + "abcd EI\nQ Q 1 0 0 -1 0 20 cm",
            "40 5 9 9 re " + Image + "abcd EI",
            "40 5 9 9 re " + Image + "abcd EI Q EI",
            "/G1 gs 1q Q Q",
            "/G1 gs q1 0 0 1 0 0 cm Q Q",
            Large + "\x01 EI Q Q Q abcdef EI Q",
            Large + "\x01 EI BT Q Q abcde EI Q",
            "7 Tr q 9 0 0 9 62 41 cm " + Image + "abcd BT",
            "7 Tr [ BT ] 0 d",
            // The data is six bytes: a viewer finds the end of the image in the last word.
            "BI /W 6 /H 1 /BPC 8 /CS /G ID  EI ( EI",
            "BI /W 6 /H 1 /BPC 8 /CS /G ID  EI [ EI",
            "BI /W 7 /H 1 /BPC 8 /CS /G ID  EI << EI",
        ];
        byte[] file = Pages([.. contents.Select(content => ("", new[] { Blue + content }))]);
        var before = IndependentReader.RenderAll(file);
        var after = IndependentReader.RenderAll(Stamp(PdfDocument.Open(file)).ToArray());
        for (int i = 0; i < contents.Length; i++)
        {
            var red = after[i].InkIn(RedAt);
            Equal(1600, red.Pixels, contents[i] + ", pixels of the stamp:");
            True(red.Mean is { R: > 250, G: < 5, B: < 5 }, $"{contents[i]}, the stamp is red and not {red.Mean}");
            Equal(before[i].InkIn(new Area(0, 0, 135, 60)), after[i].InkIn(new Area(0, 0, 135, 60)), contents[i] + ", what the page shows:");
        }
    }

    [Theory]
    [InlineData(Large + "\u0001 EI Q Q Q abcdef EI Q", "q q q q \n", "\nQ Q Q Q \n")]
    [InlineData(Large + "\u0001 EI q Q Q Q [ abc EI Q", "q q q q \n", "\n] Q Q Q Q Q \n")]  // the last EI and Q are in the array to one viewer
    [InlineData(Large + "\u0001 EI Q Q [ ab EI ] 1 w Q", "q q q \n", "\nQ Q Q \n")]
    [InlineData(Large + "\u0001 EI q q abcdefgh EI Q Q", "q q \n", "\nQ Q Q Q \n")]
    [InlineData(Large + "\u0001 EI Q Q [ abcdefgh", "q q q \n", "\n] Q Q Q Q \n")]
    [InlineData(Large + "\u0001 EI Q Q ( abcdefgh EI Q", "q q q \n", "\n) Q Q Q Q \n")]
    [InlineData(Large + "\u0001 EI Q Q < abcdefgh EI Q", "q q q \n", "\n> Q Q Q Q \n")]
    public static void NothingIsWrittenIntoWhatMayBeDataOfAnImage(string content, string infront, string closing)
    {
        var contents = Stamp(PdfDocument.Open(Page("", content))).Pages[0].Dictionary.GetArray("Contents")!;
        Equal(content, Encoding.Latin1.GetString(((PdfStream)contents[1].Resolve()).Decode()));
        Equal(infront, Encoding.Latin1.GetString(((PdfStream)contents[0].Resolve()).Decode()));
        Equal(closing, Encoding.Latin1.GetString(((PdfStream)contents[2].Resolve()).Decode()));
    }

    [Theory]
    [InlineData("q BT ET Q ", "\nQ \n")]
    [InlineData("q q BT ", "\nET Q Q Q \n")]
    [InlineData("/A BMC BT /B BMC /C BMC ", "\nEMC EMC ET EMC Q \n")]
    [InlineData("BT /B BMC EMC EMC ", "\nET Q \n")]
    [InlineData("EMC EMC /A BMC ", "\nEMC Q \n")]
    [InlineData("/A BMC BT EMC /B BMC ", "\nEMC ET Q \n")]
    [InlineData("0 0 1 1 re W n 0 0 m h S ", "\nQ \n")]
    [InlineData("0 0 1 1 re n W ", "\nn Q \n")]
    [InlineData("BT 1 1 m ", "\nET n Q \n")]
    [InlineData("[ /Q (Q) <</A 1>> q", "\n] Q Q \n")]              // a viewer may run the q in the array
    [InlineData("<</A [1 ", "\n] >> Q \n")]
    [InlineData("<</A ", "\nnull >> Q \n")]
    [InlineData("<</A 1 2 3 /B ", "\nnull >> Q \n")]
    [InlineData("<</A 1 2 /B 3 4 ", "\n>> Q \n")]
    [InlineData("((a", "\n)) Q \n")]
    [InlineData("BI /W 1 ID ab q /A BMC ", "\nEI EMC EMC Q Q \n")]
    [InlineData("BI /W 1", "\nID EI EMC Q \n")]
    [InlineData(") > ] >> } 7 q", "\nQ Q \n")]
    [InlineData("q Q % q BT [ (\n ", "\nQ \n")]                    // a comment is no content
    [InlineData("[ BT ] 0 d", "\nBT ET Q \n")]                    // a viewer may have begun the text, and may not
    [InlineData("BT [ ET ] 0 d", "\nBT ET Q \n")]
    [InlineData("[ BT ] 0 d BT ET", "\nQ \n")]
    [InlineData("1BT 2q/P BMC", "\nBT ET EMC Q Q \n")]
    [InlineData("q1 0 0 1 0 0 cm W1", "\nn Q Q \n")]
    [InlineData("0.5-1,+2w /q1 gs /1q gs", "\nQ \n")]
    [InlineData(Image + "abcd EI", "\nQ \n")]
    [InlineData("1 1 m " + Image + "abcd EI\n", "\n1 0 0 1 0 0 cm n Q \n")]
    [InlineData("1 1 m " + Image + "abcd EI 1 w", "\nn Q \n")]
    [InlineData("1 1 m " + Image + "abcd EI Q", "\nn Q \n", "1 1 m " + Image + "abcd EI 1 0 0 1 0 0 cm q Q")]
    [InlineData(Image + "abcd EI 1 w Q Q", "\nQ \n", Image + "abcd EI 1 w q Q q Q")]
    [InlineData("/P BMC " + Image + "abcd EI EMC ab EI", "\nEMC Q \n")]
    [InlineData(Image + "abcd EI BT ab EI", "\n1 0 0 1 0 0 cm BT ET Q \n")]
    [InlineData("1 1 m " + Image + "abcd EI n ab EI", "\n1 0 0 1 0 0 cm n Q \n")]
    [InlineData("BI /W 6 /H 1 /BPC 8 /CS /G ID  EI ( EI", "\n1 0 0 1 0 0 cm ) Q \n")]
    [InlineData("BI /W 6 /H 1 /BPC 8 /CS /G ID  EI [ EI\n", "\n1 0 0 1 0 0 cm ] Q \n")]
    [InlineData("BI /W 7 /H 1 /BPC 8 /CS /G ID  EI << EI", "\n1 0 0 1 0 0 cm >> Q \n")]
    [InlineData("1 1 m EI", "\n1 0 0 1 0 0 cm n Q \n")]
    [InlineData("/P BMC " + Image + "abcd EI", "\nEMC Q \n")]
    public static void WhatIsLeftOpenIsClosedInOrder(string content, string closing, string? written = null)
    {
        var contents = Stamp(PdfDocument.Open(Page("", content))).Pages[0].Dictionary.GetArray("Contents")!;
        Equal(4, contents.Count);
        Equal("q\n", Encoding.Latin1.GetString(((PdfStream)contents[0].Resolve()).Decode()));
        Equal(written ?? content, Encoding.Latin1.GetString(((PdfStream)contents[1].Resolve()).Decode()));
        Equal(closing, Encoding.Latin1.GetString(((PdfStream)contents[2].Resolve()).Decode()));
    }

    [Fact]
    public static void ARestoreThatAViewerMayRunHasOneSavedStateMoreInFront()
    {
        var contents = Stamp(PdfDocument.Open(Page("", "[ Q Q ] 0 d q"))).Pages[0].Dictionary.GetArray("Contents")!;
        Equal("q q q \n", Encoding.Latin1.GetString(((PdfStream)contents[0].Resolve()).Decode()));
        Equal("\nQ Q Q Q \n", Encoding.Latin1.GetString(((PdfStream)contents[2].Resolve()).Decode()));
        contents = Stamp(PdfDocument.Open(Page("", "1q Q 0Q Q1"))).Pages[0].Dictionary.GetArray("Contents")!;
        Equal("q q q q \n", Encoding.Latin1.GetString(((PdfStream)contents[0].Resolve()).Decode()));
        Equal("1q Q 0Q Q1", Encoding.Latin1.GetString(((PdfStream)contents[1].Resolve()).Decode()));
    }

    [Fact]
    public static void ContentIsReadOnceAndOnlyWhereSomethingIsDrawnOverIt()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 60] /Contents 4 0 R>>",
            RawPdf.Stream("/Filter /NoSuchDecode", [1, 2, 3]));
        var doc = PdfDocument.Open(file);
        void Draw(PdfContentLayer layer) { using var g = doc.Pages[0].CreateGraphics(layer); g.DrawRectangle(null, PdfColor.Red, 1, 1, 5, 5); }
        Draw(PdfContentLayer.Under);
        Equal(0, doc.Warnings.Count, "warnings after drawing beneath it:");
        Draw(PdfContentLayer.Over);
        Draw(PdfContentLayer.Over);
        Equal(1, doc.Warnings.Count, "warnings after drawing over it twice:");
    }

    /// <summary>What is drawn beneath a page changes nothing on it, also where the page restores a state too often. What is drawn over it later is fenced off as ever.</summary>
    [Fact]
    public static void DrawingBeneathAPageLeavesItsContentAlone()
    {
        const string Content = "q 1 0 0 1 100 0 cm Q Q 1 0 0 1 5 5 cm q 0 0 1 rg Q Q 5 5 20 20 re f";
        byte[] file = Page("", Content);
        var doc = PdfDocument.Open(file);
        void Draw(PdfContentLayer layer, double x) { using var g = doc.Pages[0].CreateGraphics(layer); g.DrawRectangle(null, PdfColor.FromRgb(255, 0, 0), x, 10, 40, 40); }
        Draw(PdfContentLayer.Under, 140);
        Draw(PdfContentLayer.Under, 90);
        var contents = doc.Pages[0].Dictionary.GetArray("Contents")!;
        Equal(3, contents.Count);
        Equal(Content, Encoding.Latin1.GetString(((PdfStream)contents[2].Resolve()).Decode()));
        Draw(PdfContentLayer.Over, 45);
        Draw(PdfContentLayer.Under, 45);
        // Two beneath, the fence with the content in it, the one over it, and at the front the one that came last.
        string[] streams = [.. doc.Pages[0].Dictionary.GetArray("Contents")!.Items.Select(one => Encoding.Latin1.GetString(((PdfStream)one.Resolve()).Decode()))];
        Equal(7, streams.Length);
        Equal("q\n", streams[3]);
        Assert.Contains("5 5 20 20 re f", streams[4]);
        Assert.EndsWith("Q \n", streams[5]);
        var drawn = IndependentReader.Render(doc.ToArray());
        Equal(1600, drawn.InkIn(RedAt).Pixels, "pixels of the first:");
    }

    /// <summary>A Q too many in a page would give back the state from before its content, and a fence around it has one to give: the square would be black and twice as large.</summary>
    [Fact]
    public static void DrawingBeneathAPageThatRestoresTooOftenChangesNothingOnIt()
    {
        byte[] file = Page("", "1 0 0 rg 0.5 0 0 0.5 0 0 cm Q 10 10 50 50 re f");
        Equal(625, IndependentReader.Render(file).InkIn(new Area(5, 5, 30, 30)).Pixels, "pixels before:");
        var doc = PdfDocument.Open(file);
        using (var g = doc.Pages[0].CreateGraphics(PdfContentLayer.Under)) g.DrawRectangle(null, PdfColor.FromRgb(0, 0, 255), 140, 10, 40, 40);
        var drawn = IndependentReader.Render(doc.ToArray());
        Equal(625 + 1600, drawn.InkIn().Pixels, "pixels in all:");
        Equal(((byte)255, (byte)0, (byte)0), drawn.Pixel(20, 45), "the square of the page:");
    }

    /// <summary>Two pages have one list of annotations. A link that is put on one of them is on that one.</summary>
    [Fact]
    public static void ALinkIsOnOnePageWhereTwoShareTheirAnnotations()
    {
        const string Page = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 60] /Annots 5 0 R>>";
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 2 /Kids [3 0 R 4 0 R]>>", Page, Page, "[<</Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents (there)>>]");
        foreach (bool imported in new[] { false, true })
        {
            var doc = PdfDocument.Open(file);
            if (imported) { var target = new PdfDocument(); target.ImportPages(doc); doc = target; }
            doc.Pages[1].AddLink(new PdfRect(1, 1, 9, 9), "https://example.com/a");
            doc.Pages[1].AddLink(new PdfRect(1, 1, 9, 9), "https://example.com/b");
            Equal("1 3", string.Join(' ', PdfDocument.Open(doc.ToArray()).Pages.Select(page => page.Dictionary.GetArray("Annots")!.Count)), imported ? "imported:" : "opened:");
        }
    }

    [Fact]
    public static void AStreamThatTwoPagesShareIsNotChanged()
    {
        var doc = PdfDocument.Open(Page("", "1 0 0 1 5 5 cm Q 1 0 0 1 -5 -5 cm" + Blue));
        var other = doc.AddPage(new PageSize(200, 60));
        var shared = doc.Pages[0].Dictionary.GetArray("Contents")![0];
        other.Dictionary["Contents"] = shared;
        string before = Encoding.Latin1.GetString(((PdfStream)shared.Resolve()).Decode());
        using (var g = doc.Pages[0].CreateGraphics()) g.DrawRectangle(null, PdfColor.Red, 1, 1, 5, 5);
        Equal(before, Encoding.Latin1.GetString(((PdfStream)other.Dictionary.Get("Contents")!).Decode()));
    }

    [Fact]
    public static void AStreamWithDamagedDataKeepsItsData()
    {
        // Compressed data that is cut short: what is there unpacks, and another program may read more of it.
        byte[] whole = PdfStream.Create(Encoding.ASCII.GetBytes("Q Q" + Blue + "1 0 0 -1 0 20 cm " + string.Concat(Enumerable.Range(0, 400).Select(i => $"{i * 7919 % 1000} w ")))).RawData.ToArray();
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R>>", "<</Type /Pages /Count 1 /Kids [3 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 60] /Contents 4 0 R>>",
            RawPdf.Stream("/Filter /FlateDecode", whole[..^30]));
        var doc = Stamp(PdfDocument.Open(file));
        Equal(PdfWarningKind.StreamNotDecoded, doc.Warnings.Single().Kind);
        var contents = doc.Pages[0].Dictionary.GetArray("Contents")!;
        True(((PdfStream)contents[1].Resolve()).RawData.Span.SequenceEqual(whole.AsSpan()[..^30]), "the data is as it was");
        Equal("q q q \n", Encoding.Latin1.GetString(((PdfStream)contents[0].Resolve()).Decode()));
        Shows(doc.ToArray(), 400, "damaged");
        Throws<PdfFormatException>(() => Stamp(PdfDocument.Open(file, new PdfOpenOptions { Strict = true })));
    }

    // ---- the part of the page that is shown -------------------------------------------------------------

    [Fact]
    public static void APageIsWhatItsBoxesHaveInCommon()
    {
        (string Boxes, PdfRect Shown)[] cases =
        [
            ("/MediaBox [0 0 200 60] /CropBox [0 0 600 800]", new(0, 0, 200, 60)),
            ("/MediaBox [0 0 300 90] /CropBox [-50 -50 200 60]", new(0, 0, 200, 60)),
            ("/MediaBox [0 0 200 90] /CropBox [250 60 5 -9]", new(5, 0, 195, 60)),
            ("/MediaBox [200 60 0 0] /CropBox [5 5 190 55]", new(5, 5, 185, 50)),
            ("/MediaBox [0 0 200 60] /CropBox [0 0 200 60]", new(0, 0, 200, 60)),
            // Nothing in common, also where they touch: the whole sheet.
            ("/MediaBox [0 0 200 60] /CropBox [300 0 600 60]", new(0, 0, 200, 60)),
            ("/MediaBox [0 0 200 60] /CropBox [200 0 600 60]", new(0, 0, 200, 60)),
            ("/MediaBox [0 0 200 60] /CropBox [0 70 200 90]", new(0, 0, 200, 60)),
        ];
        var all = (from each in cases from turn in new[] { 0, 90, 180, 270 } select (each.Boxes, each.Shown, Turn: turn)).ToList();
        var doc = PdfDocument.Open(Pages([.. all.Select(each => ($"/Rotate {each.Turn} {each.Boxes}", new[] { Blue }))]));
        for (int i = 0; i < all.Count; i++)
        {
            var (boxes, shown, turn) = all[i];
            var page = doc.Pages[i];
            Equal(shown, page.Box, boxes + ":");
            Equal(turn % 180 == 0 ? (shown.Width, shown.Height) : (shown.Height, shown.Width), (page.Width, page.Height), $"{boxes}, turned by {turn}:");
            Equal((page.Width, page.Height), (page.Size.Width, page.Size.Height));
            // In every corner of the page as it is shown, a square of 5 by 5.
            using var g = page.CreateGraphics();
            foreach (double left in new[] { 0, page.Width - 5 })
                foreach (double top in new[] { 0, page.Height - 5 }) g.DrawRectangle(null, PdfColor.FromRgb(255, 0, 0), left, top, 5, 5);
        }
        var rendered = IndependentReader.RenderAll(doc.ToArray());
        for (int i = 0; i < all.Count; i++)
        {
            var (page, drawn, what) = (doc.Pages[i], rendered[i], $"{all[i].Boxes}, turned by {all[i].Turn}");
            Equal(((int)page.Width, (int)page.Height), (drawn.Width, drawn.Height), what + ", what a reader shows:");
            foreach (var (column, row) in new[] { (0, 0), (drawn.Width - 1, 0), (0, drawn.Height - 1), (drawn.Width - 1, drawn.Height - 1) })
                Equal(((byte)255, (byte)0, (byte)0), drawn.Pixel(column, row), $"{what}, corner {column} {row}:");
        }
    }

    [Fact]
    public static void APageWhoseSheetAProgramTookAwayIsItsShownPart()
    {
        var page = PdfDocument.Open(Page("/MediaBox [0 0 200 60] /CropBox [5 5 190 55]", Blue)).Pages[0];
        page.Dictionary.Remove("MediaBox");
        Equal(new PdfRect(5, 5, 185, 50), page.Box);
    }

    [Fact]
    public static void AShownPartBesideTheSheetIsTakenOffWhenThePageIsDrawnOn()
    {
        byte[] file = Page("/MediaBox [0 0 200 60] /CropBox [300 0 600 60]", Blue);
        var doc = PdfDocument.Open(file);
        Equal(200.0, doc.Pages[0].Width);
        // A page that is only saved or merged stays as the file has it.
        Equal(0, doc.Warnings.Count, "warnings of opening:");
        True(RoundTrip(PdfDocument.Merge(PdfDocument.Open(file))).Pages[0].Dictionary.ContainsKey("CropBox"), "the box is kept");
        _ = Stamp(doc);
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.PageSizeAssumed, warning.Kind);
        Equal("Page 1 (object 3) cannot be drawn on as it is: viewers show nothing of it. No part of the box that says what is shown, its /CropBox of [300 0 600 60], lies on its sheet, its /MediaBox of [0 0 200 60], so the /CropBox is taken off the page, which is shown whole from now on.", warning.Message);
        Shows(doc.ToArray(), 400, "drawn on");

        var strict = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        Throws<PdfFormatException>(() => strict.Pages[0].CreateGraphics());
        True(strict.Pages[0].Dictionary.ContainsKey("CropBox"), "nothing has changed");
    }
}

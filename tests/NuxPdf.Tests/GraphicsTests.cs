using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

public static class GraphicsTests
{
    [Fact]
    public static void StampingExistingPagesKeepsOriginalContent()
    {
        var a = new PdfDocument();
        a.AddPage().Graphics.DrawString("Original", new PdfFont(PdfFontFace.Helvetica, 12), PdfColor.Black, 50, 50);
        var doc = RoundTrip(a);
        using (var g = doc.Pages[0].CreateGraphics()) g.DrawString("Over", new PdfFont(PdfFontFace.Courier, 12), PdfColor.Red, 50, 80);
        using (var g = doc.Pages[0].CreateGraphics(PdfContentLayer.Under)) g.DrawRectangle(null, PdfColor.LightGray, 0, 0, 100, 100);
        var back = RoundTrip(doc);
        var content = ContentOf(back.Pages[0]);
        True(content.Contains("(Original)") && content.Contains("(Over)"), "both texts present");
        True(content.IndexOf("re f", StringComparison.Ordinal) < content.IndexOf("(Original)", StringComparison.Ordinal), "under layer comes first");
        Equal(2, back.Pages[0].Dictionary.GetDict("Resources")!.GetDict("Font")!.Entries.Count);
    }

    [Fact]
    public static void StampsStayUprightOnRotatedAndUnbalancedPages()
    {
        var font = new PdfFont(PdfFontFace.Helvetica, 12);
        var doc = new PdfDocument();
        var page = doc.AddPage(new PageSize(400, 600));
        page.Rotation = 90;                                           // as produced by many scanners
        Near(600, page.Width); Near(400, page.Height);
        page.Graphics.DrawString("x", font, PdfColor.Black, 20, 30);
        page.AddLink(new PdfRect(20, 20, 120, 30), "https://example.org/");
        var back = RoundTrip(doc);
        True(ContentOf(back.Pages[0]).StartsWith("q 0 1 1 0 0 0 cm"), "drawing starts from the displayed top-left corner");
        var rect = ((PdfDictionary)back.Pages[0].Dictionary.GetArray("Annots")![0]).GetArray("Rect")!;
        Near(20, rect.Number(0)); Near(20, rect.Number(1)); Near(50, rect.Number(2)); Near(140, rect.Number(3));

        // Existing content that saves the graphics state twice without restoring it, and never ends its text object.
        var messy = new PdfDocument();
        var mp = messy.AddPage();
        mp.Dictionary["Contents"] = new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes("q 0 -0.5 0.5 0 200 300 cm q 1 0 0 1 30 30 cm (a \\( q (q) paren) Tj <71> Tj % q in a comment\nBT /F1 12 Tf")));
        var opened = RoundTrip(messy);
        using (var g = opened.Pages[0].CreateGraphics()) g.DrawString("stamp", font, PdfColor.Red, 20, 30);
        var streams = RoundTrip(opened).Pages[0].Dictionary.GetArray("Contents")!;
        string closing = Encoding.ASCII.GetString(((PdfStream)streams[2]).Decode()).Trim();
        Equal("ET Q Q Q", closing, "the open text object and both saved states are closed before our content");
    }

    [Fact]
    public static void AwkwardTextIsHandled()
    {
        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        var standard = new PdfFont(PdfFontFace.Helvetica, 12);
        var embedded = new PdfFont(PdfFontFace.FromFile(Asset("DejaVuSans.ttf")), 12);
        // Tabs become spaces; other control characters and soft hyphens are dropped instead of printing boxes.
        g.DrawString("a\tb\u0007c­d\0", standard, PdfColor.Black, 10, 20);
        Near(standard.MeasureWidth("a bcd"), standard.MeasureWidth("a\tb\u0007c­d\0"));
        Near(embedded.MeasureWidth("a bcd"), embedded.MeasureWidth("a\tb\u0007c­d\0"));
        // Characters outside the font, emoji, a lone surrogate, combining marks, right-to-left text, empty strings.
        foreach (var f in new[] { standard, embedded })
        {
            g.DrawString("😀 \uD83D é שלום 中文 �", f, PdfColor.Black, 10, 40);
            g.DrawString("", f, PdfColor.Black, 10, 60);
            True(f.MeasureWidth("😀\uD83D") >= 0, "measuring does not fail");
        }
        g.DrawText("", standard, PdfColor.Black, new PdfRect(10, 80, 100, 50));
        g.DrawText(new string(' ', 5000) + "word" + new string(' ', 5000), standard, PdfColor.Black, new PdfRect(10, 80, 100, 50));
        g.DrawText(new string('W', 300), standard, PdfColor.Black, new PdfRect(10, 80, 0.5, 50));   // narrower than one letter
        var back = RoundTrip(doc);
        True(ContentOf(back.Pages[0]).Contains("(a bcd) Tj"), "control characters cleaned up");

        // Extreme numbers must never be written in exponent notation, which PDF does not allow, nor as NaN, which is refused.
        var numbers = new PdfDocument();
        var ng = numbers.AddPage().Graphics;
        // The largest numbers that are drawn are in NumbersBeyondWhatAReaderReadsAreRefused.
        ng.DrawLine(PdfPen.Black(1e-7), 1e-9, 2.5e-5, 2e9, 3);
        ng.DrawRectangle(null, new PdfColor(1e-10, 1, 0.5), -0.00001, -2e9, 1.5e9, 3);
        numbers.Catalog["Probe"] = new PdfArray(1e-9, 1e15, -1e-7);
        var raw = RoundTrip(numbers);
        True(!System.Text.RegularExpressions.Regex.IsMatch(ContentOf(raw.Pages[0]), @"\d[eE][-+]?\d|NaN|Infinity|∞"), "no exponents or NaN in page content");
    }

    [Fact]
    public static void NumbersBeyondWhatAReaderReadsAreRefused()
    {
        // Numbers are written without an exponent. The largest whole number a reader has to read is 2147483647, and
        // a larger one would be written as a whole number that a reader may not read.
        const double most = 2147483647, beyond = 2147483648;
        var doc = new PdfDocument();
        var image = PdfImage.FromFile(Asset("logo.png"));
        var font = new PdfFont(PdfFontFace.Helvetica, 12);
        var g = doc.AddPage().Graphics;
        g.DrawLine(PdfPen.Black(), -most, 0, most, 1);
        // Something open, so that a refused call is seen to leave it open and to close nothing.
        g.Save();
        g.BeginArtifact();
        string twelveWords = string.Join(" ", Enumerable.Repeat("word", 12));

        const double nan = double.NaN, inf = double.PositiveInfinity;
        var refused = new (string Call, Action Draw)[]
        {
            ("a line", () => g.DrawLine(PdfPen.Black(), 0, 0, beyond, 1)),
            ("a line to NaN", () => g.DrawLine(PdfPen.Black(), 0, 0, 1, nan)),
            ("a rectangle", () => g.DrawRectangle(PdfPen.Black(), PdfColor.Red, 0, -beyond, 10, 10)),
            ("an infinite rectangle", () => g.DrawRectangle(null, PdfColor.Red, 0, 0, inf, 10)),
            ("a rectangle of NaN", () => g.DrawRectangle(null, PdfColor.Red, 0, 0, nan, 10)),
            ("a rounded rectangle", () => g.DrawRoundedRectangle(null, PdfColor.Red, 0, 0, 10, 10, nan)),
            ("an ellipse", () => g.DrawEllipse(null, PdfColor.Red, 0, 0, 1e20, 10)),
            ("a polygon", () => g.DrawPolygon(PdfPen.Black(), null, (0, 0), (10, 10), (nan, 0))),
            ("a path", () => g.DrawPath(PdfPen.Black(), null, p => p.MoveTo(0, 0).LineTo(10, 10).LineTo(double.NegativeInfinity, 0))),
            ("a pen", () => g.DrawLine(PdfPen.Black(1e20), 0, 0, 10, 10)),
            ("a pen of NaN", () => g.DrawLine(PdfPen.Black(nan), 0, 0, 10, 10)),
            ("a dash", () => g.DrawLine(new PdfPen(PdfColor.Black) { DashPattern = new[] { 2, 1e20 } }, 0, 0, 10, 10)),
            ("text", () => g.DrawString("Too far", font, PdfColor.Black, 10, 1e20)),
            ("text at NaN", () => g.DrawString("Too far", font, PdfColor.Black, nan, 10)),
            ("no text at NaN", () => g.DrawString("", font, PdfColor.Black, nan, 10)),
            ("a font size", () => g.DrawString("Too large", new PdfFont(PdfFontFace.Helvetica, 1e20), PdfColor.Black, 10, 10)),
            ("lines of text, the later ones too far", () => g.DrawText(twelveWords, font, PdfColor.Black, new PdfRect(10, 2147483617, 60, 400))),
            ("text in an area of NaN", () => g.DrawText("Too far", font, PdfColor.Black, new PdfRect(10, 10, 60, nan))),
            ("text in an area of NaN width", () => g.DrawText("Too far", font, PdfColor.Black, new PdfRect(10, 10, nan, 50))),
            ("text in the middle of an endless area", () => g.DrawText("Too far", font, PdfColor.Black, new PdfRect(10, 10, 60, inf), verticalAlignment: VerticalAlignment.Center)),
            ("text at the right of an endless area", () => g.DrawText("Too far", font, PdfColor.Black, new PdfRect(10, 10, inf, 60), TextAlignment.Right)),
            ("text standing for other text", () => g.DrawReplacedString("-", "\u00AD", font, PdfColor.Black, 10, beyond)),
            ("an image's x", () => g.DrawImage(image, nan, 0, 10, 10)),
            ("an image's y", () => g.DrawImage(image, 0, beyond, 10, 10)),
            ("an image's width", () => g.DrawImage(image, 0, 0, 1e20, 10)),
            ("an image's height", () => g.DrawImage(image, 0, 0, 10, nan)),
            ("an image of a width", () => g.DrawImage(image, 0, 0, inf)),
            ("a transformation", () => g.Translate(beyond, 0)),
            ("a scale", () => g.Scale(1e20, 1)),
            ("a turn of NaN", () => g.Rotate(nan)),
            ("a turn about a point, the turn refused", () => g.Rotate(nan, 10, 10)),
            ("a turn about a point too far", () => g.Rotate(30, 10, beyond)),
            ("a clip", () => g.ClipRectangle(0, 0, 10, -1e20)),
        };
        foreach (var (call, draw) in refused)
        {
            string before = g.ContentSoFar;
            var e = Assert.Throws<ArgumentOutOfRangeException>(draw);
            True(e.Message.Contains("2147483647"), call + ": the message names the limit: " + e.Message);
            Equal(before, g.ContentSoFar, call + ": nothing of the call is in the content:");
        }

        // What is drawn afterwards is drawn as it would have been, and what was open is closed once.
        // The width and height of an area of text are for the layout: endless or very large ones are no limit.
        foreach (var area in new[] { new PdfRect(10, 30, inf, 400), new PdfRect(10, 30, 60, inf), new PdfRect(10, 30, 1e20, 1e20) })
        {
            string before = g.ContentSoFar;
            g.DrawText("Endless", font, PdfColor.Black, area);
            Equal(1, g.ContentSoFar[before.Length..].Split("(Endless) Tj").Length - 1, $"text in {area} is drawn on one line:");
        }
        g.DrawString("After", font, PdfColor.Black, 10, 20);
        g.EndMarkedContent();
        g.Restore();
        var content = ContentOf(RoundTrip(doc).Pages[0]);
        True(content.Contains("-2147483647 0 m 2147483647 1 l S"), "the largest numbers are drawn: " + content);
        True(content.Contains("(After) Tj"), "what came after the refused calls is drawn: " + content);
        Equal(4, content.Split("BT").Length - 1, "text objects begun, three in endless areas and one after:");
        Equal(1, content.Split("EMC").Length - 1, "marked content ended:");

        // A page taller than the limit is not added, and no page setup takes the size.
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfDocument().AddPage(new PageSize(612, 1e20)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NuxPdf.Layout.PageSetup { Size = new PageSize(612, beyond) });
    }

    [Fact]
    public static void AJustifiedLineWithTextOfNoSizeIsDrawn()
    {
        // The space that justifying adds is in thousandths of the font size. Text of no size adds none.
        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        g.DrawSpacedString("a b c", new PdfFont(PdfFontFace.Helvetica, 0), PdfColor.Black, 10, 10, 5, 0);
        g.DrawSpacedString("a b c", new PdfFont(PdfFontFace.Helvetica, 1e-9), PdfColor.Black, 10, 10, 5, 0);
        g.DrawSpacedString("a b c", new PdfFont(PdfFontFace.Helvetica, 10), PdfColor.Black, 10, 10, 5, 0);
        var content = ContentOf(RoundTrip(doc).Pages[0]);
        Equal(2, content.Split("[(a ) 0 (b ) 0 (c)] TJ").Length - 1, "the two of almost no size, not widened: " + content);
        True(content.Contains("[(a ) -500 (b ) -500 (c)] TJ"), "the ordinary one, widened: " + content);
    }

    [Fact]
    public static void APenKeepsACopyOfItsDashPattern()
    {
        // A pen can be shared between documents and threads, so nothing a caller holds may change what it draws.
        static string Drawn(PdfPen pen)
        {
            var doc = new PdfDocument();
            doc.AddPage().Graphics.DrawLine(pen, 10, 20, 110, 20);
            return ContentOf(RoundTrip(doc).Pages[0]);
        }

        double[] given = { 4, 2.5 };
        var pen = new PdfPen(PdfColor.Red, 1.5) { DashPattern = given };
        string before = Drawn(pen);
        True(before.Contains("[4 2.5] 0 d"), "sanity: the line is drawn with the dash pattern, in " + before);

        given[0] = 99;
        Equal(before, Drawn(pen), "what the pen draws after the array it was made from was changed");
        double[] handedOut = pen.DashPattern!;
        Equal("4 2.5", string.Join(' ', handedOut.Select(length => length.ToString(System.Globalization.CultureInfo.InvariantCulture))), "the pattern the pen gives out");
        handedOut[1] = 77;
        Equal(before, Drawn(pen), "what the pen draws after the array it gave out was changed");
        True(!ReferenceEquals(pen.DashPattern, pen.DashPattern), "the pen gives out a new array each time");

        // A pen made from another one draws the same dashes, and changing either leaves the other alone.
        var wider = pen with { Width = 3 };
        True(Drawn(wider).Contains("[4 2.5] 0 d") && Drawn(wider).Contains(" 3 w "), "a pen made from another keeps its dash pattern");
        var dotted = pen with { DashPattern = new[] { 1.0, 1.0 } };
        True(Drawn(dotted).Contains("[1 1] 0 d"), "a pen made from another can be given dashes of its own");
        Equal(before, Drawn(pen), "what the first pen draws after pens were made from it");

        // Pens are compared by what they draw, not by which array the dashes came from.
        var same = new PdfPen(PdfColor.Red, 1.5) { DashPattern = new[] { 4.0, 2.5 } };
        True(pen == same && pen.Equals((object)same) && pen.GetHashCode() == same.GetHashCode(), "two pens with the same color, width and dashes are equal");
        True(pen != dotted && pen != wider && pen != new PdfPen(PdfColor.Red, 1.5), "pens that differ in dashes or width are not equal");
        True(pen != new PdfPen(PdfColor.Red, 1.5) { DashPattern = new[] { 4.0, 2.5, 1.0 } }, "a longer pattern is another pattern");
        True(PdfPen.Black(2) == new PdfPen(PdfColor.Black, 2) && PdfPen.Black(2).GetHashCode() == new PdfPen(PdfColor.Black, 2).GetHashCode(), "solid pens are equal by color and width");

        True(PdfPen.Black().DashPattern is null && Drawn(PdfPen.Black()).Contains("[] 0 d"), "a pen without a pattern draws a solid line");
        True(Drawn(new PdfPen(PdfColor.Black) { DashPattern = Array.Empty<double>() }).Contains("[] 0 d"), "and so does a pen with an empty pattern");
        var empty = new PdfPen(PdfColor.Black) { DashPattern = Array.Empty<double>() };
        True(empty == PdfPen.Black() && empty.GetHashCode() == PdfPen.Black().GetHashCode(), "the two draw the same line, so they are equal");
    }

    /// <summary>The objects of a saved file that a reader reaches, by what they say they are.</summary>
    internal static int ObjectsOfType(byte[] pdf, string type)
    {
        int found = 0;
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var todo = new Stack<PdfObject>();
        todo.Push(PdfDocument.Open(pdf).Trailer);
        while (todo.TryPop(out var next))
        {
            next = next.Resolve();
            if (!seen.Add(next)) continue;
            if (next is PdfStream stream) todo.Push(stream.Dictionary);
            else if (next is PdfArray array) foreach (var item in array.Items) todo.Push(item);
            else if (next is PdfDictionary dict)
            {
                if (dict.GetName("Type") == type || dict.GetName("Subtype") == type) found++;
                foreach (var value in dict.Entries.Values) todo.Push(value);
            }
        }
        return found;
    }

    [Fact]
    public static void ARefusedCallLeavesNoPictureOrFontInTheFile()
    {
        var image = PdfImage.FromFile(Asset("logo.png"));
        var font = new PdfFont(PdfFontFace.Courier, 10);
        var refused = new (string Call, Action<PdfGraphics> Draw)[]
        {
            ("a picture at NaN", g => g.DrawImage(image, double.NaN, 0, 10, 10)),
            ("a picture too far down", g => g.DrawImage(image, 0, 2147483640, 10, 10)),
            ("a picture too wide", g => g.DrawImage(image, 0, 0, 1e20)),
            // The first line of text is drawn and registers the font; the third is beyond the limit.
            ("lines of text, the later ones too far", g => g.DrawText("x y z", font, PdfColor.Black, new PdfRect(0, 2147483622, 1, 100))),
            ("text too far", g => g.DrawString("x", font, PdfColor.Black, 0, 1e20)),
        };
        foreach (var (call, draw) in refused)
        {
            var doc = new PdfDocument();
            var g = doc.AddPage().Graphics;
            Assert.Throws<ArgumentOutOfRangeException>(() => draw(g));
            g.DrawLine(PdfPen.Black(), 0, 0, 10, 10);
            byte[] saved = TestOutput.Record(doc.ToArray());
            Equal(0, ObjectsOfType(saved, "Image"), call + ": pictures in the file");
            Equal(0, ObjectsOfType(saved, "Font"), call + ": fonts in the file");
            True(doc.Pages[0].Dictionary.GetDict("Resources")!.Entries.Values.All(kind => kind.Resolve() is not PdfDictionary { Entries.Count: > 0 }), call + ": the page names no resources");
        }

        // A picture and a font that the page uses already stay, and are named once. The picture is two images: its
        // colours, and how opaque it is.
        PdfDocument Used(bool refusedToo)
        {
            // Without a time in the file: the two documents are made, and saved, a second or more apart on a busy machine.
            var doc = new PdfDocument { Reproducible = true };
            var page = doc.AddPage();
            page.Graphics.DrawImage(image, 0, 0, 10, 10);
            page.Graphics.DrawString("x", font, PdfColor.Black, 10, 10);
            if (!refusedToo) return doc;
            Assert.Throws<ArgumentOutOfRangeException>(() => page.Graphics.DrawImage(image, 0, 0, double.NaN, 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => page.Graphics.DrawText("x y z", font, PdfColor.Black, new PdfRect(0, 2147483622, 1, 100)));
            return doc;
        }
        byte[] once = Used(refusedToo: false).ToArray(), both = TestOutput.Record(Used(refusedToo: true).ToArray());
        Equal(2, ObjectsOfType(both, "Image"), "the images of the picture that is drawn");
        Equal(1, ObjectsOfType(both, "Font"), "the font that is drawn");
        Equal(once.Length, both.Length, "bytes, as without the refused calls");
        var content = ContentOf(PdfDocument.Open(both).Pages[0]);
        True(content.Contains("/UbI1 Do") && content.Contains("/UbF1 10 Tf"), "both are drawn by their names: " + content);

        // A picture and a font first used by a refused call are named again when a later call draws them.
        var later = new PdfDocument();
        var g2 = later.AddPage().Graphics;
        Assert.Throws<ArgumentOutOfRangeException>(() => g2.DrawImage(image, 0, 0, double.NaN, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => g2.DrawText("x y z", font, PdfColor.Black, new PdfRect(0, 2147483622, 1, 100)));
        g2.DrawImage(image, 0, 0, 10, 10);
        g2.DrawString("x", font, PdfColor.Black, 10, 10);
        var drawnLater = PdfDocument.Open(TestOutput.Record(later.ToArray())).Pages[0];
        var named = drawnLater.Dictionary.GetDict("Resources")!;
        True(named.GetDict("XObject")?.Get("UbI1")?.Resolve() is PdfStream && named.GetDict("Font")?.Get("UbF1")?.Resolve() is PdfDictionary,
            "the picture and the font drawn after the refused calls are in the resources");
    }

    [Fact]
    public static void ARefusedCallOnAPageLeavesWhatAnotherPageWithTheSameResourcesUses()
    {
        // Pages that take their resources from the group above them share them once the file is opened.
        string content = RawPdf.Stream("", Encoding.Latin1.GetBytes("BT /F1 12 Tf 10 10 Td (Shown) Tj ET"));
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R>>",
            "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2 /Resources <</Font <</F1 6 0 R>> /XObject <<>>>>>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 5 0 R>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents 5 0 R>>",
            content,
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>"));
        // The second call draws its first line, which finds the font among the shared resources, and is refused at its third.
        var font = new PdfFont(PdfFontFace.Courier, 10);
        doc.Pages[0].Graphics.DrawString("x", font, PdfColor.Black, 10, 10);
        Assert.Throws<ArgumentOutOfRangeException>(() => doc.Pages[1].Graphics.DrawText("x y z", font, PdfColor.Black, new PdfRect(0, 2147483622, 1, 100)));
        var back = PdfDocument.Open(TestOutput.Record(doc.ToArray()));
        string drawn = ContentOf(back.Pages[0]);
        var fonts = back.Pages[0].Dictionary.GetDict("Resources")?.GetDict("Font");
        True(fonts?.GetDict("UbF1")?.GetName("BaseFont") == "Courier" && fonts.GetDict("F1") is not null,
            "the font the first page draws with, and the one of the file, are in its resources: " + drawn);
        Equal(2, ObjectsOfType(back.ToArray(), "Font"));
    }

    [Fact]
    public static void APathIsDrawnWholeOrNotAtAll()
    {
        var doc = new PdfDocument();
        var g = doc.AddPage().Graphics;
        g.Save();
        string before = g.ContentSoFar;

        // A number refused inside the callback, and caught there: the path is not drawn, and the call throws it again.
        var again = Assert.Throws<ArgumentOutOfRangeException>(() => g.DrawPath(PdfPen.Black(), PdfColor.Red, p =>
        {
            p.MoveTo(1, 1);
            try { p.LineTo(double.NaN, 2); } catch (ArgumentOutOfRangeException) { }
            p.LineTo(4, 4).Close();
        }));
        True(again.Message.Contains("2147483647"), "the refusal is the one the builder made: " + again.Message);
        Equal(before, g.ContentSoFar, "nothing of a path with a refused number:");

        // A callback that throws an exception of its own leaves nothing either.
        Assert.Throws<InvalidOperationException>(() => g.DrawPath(PdfPen.Black(), null, p => { p.MoveTo(1, 1).LineTo(2, 2); throw new InvalidOperationException("the caller's own"); }));
        Equal(before, g.ContentSoFar, "nothing of a path whose callback threw:");

        // The builder draws only while its callback runs.
        PdfPathBuilder? kept = null;
        g.DrawPath(PdfPen.Black(), null, p => { kept = p; p.MoveTo(1, 1).LineTo(5, 5); });
        string drawn = g.ContentSoFar;
        Assert.Throws<InvalidOperationException>(() => kept!.LineTo(9, 9));
        Equal(drawn, g.ContentSoFar, "a builder used after its call adds nothing:");

        g.Restore();
        var content = ContentOf(RoundTrip(doc).Pages[0]);
        True(content.Contains("1 1 m 5 5 l S") && !content.Contains("4 4 l") && !content.Contains("2 2 l"), "only the whole path is drawn: " + content);
    }
}

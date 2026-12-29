using System.Globalization;
using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// SVG pictures (NUXPDF-245): what of a file is drawn, and where. A picture is drawn in coordinates of its own, 1000 on its longer side and y down, so what a file
/// has to come to can be worked out by hand and is read in the operators here. How the same files look in a browser was compared by eye and by pixels.
/// </summary>
public static class SvgTests
{
    internal static byte[] Svg(string body, string attributes = "viewBox=\"0 0 100 100\"") =>
        Encoding.UTF8.GetBytes($"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" {attributes}>{body}</svg>");

    internal static PdfDocument Drawn(PdfImage image, Action<PdfGraphics>? before = null)
    {
        var doc = new PdfDocument { Reproducible = true };
        var g = doc.AddPage().Graphics;
        before?.Invoke(g);
        g.DrawImage(image, 50, 50, 200);
        return doc;
    }

    /// <summary>The form of the first SVG picture on the first page, read back from the file.</summary>
    private static PdfStream Form(PdfDocument doc) => Named(RoundTrip(doc).Pages[0].Dictionary, "XObject", "UbV1");

    internal static PdfStream Named(PdfDictionary of, string kind, string name) => (PdfStream)of.GetDict("Resources")!.GetDict(kind)!.Get(name)!;

    private static string Text(PdfStream form) => Encoding.Latin1.GetString(form.Decode()).Replace("\n", " ").Trim();

    /// <summary>What is drawn of a file, without the operators that turn y round.</summary>
    private static string Operators(string body, string attributes = "viewBox=\"0 0 100 100\"")
    {
        var doc = Drawn(PdfImage.FromBytes(Svg(body, attributes)));
        Assert.Empty(doc.Warnings);
        string all = Text(Form(doc));
        const string begins = "q 1 0 0 -1 0 ";
        Assert.StartsWith(begins, all);
        Assert.EndsWith("Q", all);
        return all[(all.IndexOf(" cm", StringComparison.Ordinal) + 3)..^1].Trim();
    }

    /// <summary>What the only warning of a file says is left out.</summary>
    private static string LeftOut(string body, PdfImageOptions? options = null)
    {
        var doc = Drawn(PdfImage.FromBytes(Svg(body), options ?? PdfImageOptions.Default));
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.ImageIncomplete, warning.Kind);
        const string before = "Page 1: The SVG picture is not shown as other programs show it, because NuxPdf leaves out: ", after = ". Look at the page. If something is missing, save the picture without it, or as PNG.";
        Assert.StartsWith(before, warning.Message);
        Assert.EndsWith(after, warning.Message);
        return warning.Message[before.Length..^after.Length];
    }

    // ---- size -------------------------------------------------------------------------------

    [Theory]
    [InlineData("width=\"200\" height=\"100\"", 200, 100, 150)]
    [InlineData("width=\"2in\" height=\"25.4mm\"", 192, 96, 144)]
    [InlineData("viewBox=\"0 0 40 20\"", 40, 20, 30)]
    [InlineData("viewBox=\"0 0 40 20\" width=\"100%\" height=\"100%\"", 40, 20, 30)]
    [InlineData("viewBox=\"0 0 40 20\" width=\"80\"", 80, 40, 60)]
    [InlineData("viewBox=\"0 0 40 20\" height=\"10\"", 20, 10, 15)]
    [InlineData("width=\"10.2\" height=\"9.5\"", 11, 10, 7.65)]
    [InlineData("width=\"72pt\" height=\"6pc\"", 96, 96, 72)]
    [InlineData("style=\"width:80px;height:40px\"", 80, 40, 60)]
    [InlineData("style=\"width:9px\" width=\"80\" height=\"40\"", 80, 40, 60)]
    public static void ThePictureIsAsLargeAsItsFileSays(string attributes, int width, int height, double points)
    {
        var image = PdfImage.FromBytes(Svg("<rect width=\"5\" height=\"5\"/>", attributes));
        Equal((width, height), (image.PixelWidth, image.PixelHeight));
        var doc = new Document();
        doc.AddSection().AddImage(image, altText: "a");
        string drawn = ContentOf(RoundTrip(doc.Render()).Pages[0]);
        Assert.Contains($"q {points.ToString(CultureInfo.InvariantCulture)} 0 0 -", drawn);
    }

    // ---- shapes and paths -------------------------------------------------------------------

    [Theory]
    [InlineData("<rect x=\"10\" y=\"20\" width=\"30\" height=\"40\"/>", "0 0 0 rg 100 200 m 400 200 l 400 600 l 100 600 l h f")]
    [InlineData("<line x1=\"1\" y1=\"2\" x2=\"3\" y2=\"4\" fill=\"none\" stroke=\"red\"/>", "q 1 0 0 RG 10 w 0 J 0 j 4 M [] 0 d 10 20 m 30 40 l S Q")]
    [InlineData("<polygon points=\"0,0 10,0 10 10\" fill=\"#00f\" fill-rule=\"evenodd\"/>", "0 0 1 rg 0 0 m 100 0 l 100 100 l h f*")]
    [InlineData("<polyline points=\"0,0 10,0 10 10\" fill=\"#0f0\"/>", "0 1 0 rg 0 0 m 100 0 l 100 100 l f")]
    [InlineData("<path d=\"M10 10h10v10H10z\"/>", "0 0 0 rg 100 100 m 200 100 l 200 200 l 100 200 l h f")]
    [InlineData("<path d=\"m10-10.5.5.5-1e1,1e0\"/>", "0 0 0 rg 100 -105 m 105 -100 l 5 -90 l f")]
    [InlineData("<path d=\"M0 0C1 1 2 2 3 3S5 5 6 6s1 1 2 0\"/>", "0 0 0 rg 0 0 m 10 10 20 20 30 30 c 40 40 50 50 60 60 c 70 70 70 70 80 60 c f")]
    [InlineData("<path d=\"M0 0Q3 3 6 0T12 0\"/>", "0 0 0 rg 0 0 m 20 20 40 20 60 0 c 80 -20 100 -20 120 0 c f")]
    [InlineData("<path d=\"M0 0A0 5 0 0 0 10 10V0\"/>", "0 0 0 rg 0 0 m 100 100 l 100 0 l f")]
    [InlineData("<path d=\"M0 0L1 1S5 5 9 0\"/>", "0 0 0 rg 0 0 m 10 10 l 10 10 50 50 90 0 c f")]
    [InlineData("<path d=\"M0 0h1zl5 5v1\"/>", "0 0 0 rg 0 0 m 10 0 l h 0 0 m 50 50 l 50 60 l f")]
    public static void ShapesArePaths(string body, string operators) => Equal(operators, Operators(body));

    [Theory]
    // A half circle of radius 10 from (0,50) to (20,50), over (10,40) or (10,60) by the sweep, and with radii that are too small for the way.
    [InlineData("M0 50A10 10 0 0 1 20 50", 100, 400)]
    [InlineData("M0 50A10 10 0 0 0 20 50", 100, 600)]
    [InlineData("M0 50a1 1 0 0120 0", 100, 400)]
    public static void AnArcGoesTheWayItsFlagsSay(string path, double x, double y)
    {
        var numbers = Operators($"<path d=\"{path}\"/>").Split(' ').Where(word => double.TryParse(word, CultureInfo.InvariantCulture, out _)).Select(word => double.Parse(word, CultureInfo.InvariantCulture)).Skip(3).ToArray();
        True(Enumerable.Range(0, numbers.Length / 2).Any(i => Math.Abs(numbers[2 * i] - x) < 0.1 && Math.Abs(numbers[2 * i + 1] - y) < 0.1), "the arc goes through its highest point: " + string.Join(" ", numbers));
    }

    [Fact]
    public static void ACircleIsRound()
    {
        // The middle of every curve is as far from the center as its ends, to a three thousandth.
        double[] n = [.. Operators("<circle cx=\"50\" cy=\"50\" r=\"40\"/>").Split(' ').Where(word => double.TryParse(word, CultureInfo.InvariantCulture, out _)).Skip(3).Select(word => double.Parse(word, CultureInfo.InvariantCulture))];
        Equal(2 + 4 * 6, n.Length);
        for (int i = 0; i < 24; i += 6)
        {
            double Middle(int axis) => (n[i + axis] + 3 * n[i + 2 + axis] + 3 * n[i + 4 + axis] + n[i + 6 + axis]) / 8;
            True(Math.Abs(double.Hypot(Middle(0) - 500, Middle(1) - 500) - 400) < 0.2, "a point between two ends is on the circle");
        }
    }

    // ---- places -----------------------------------------------------------------------------

    [Theory]
    [InlineData("translate(10)", "100 0")]
    [InlineData("translate(10 20)", "100 200")]
    [InlineData("rotate(90 10 10)", "200 0")]
    [InlineData("scale(2)translate(5,5)", "100 100")]
    [InlineData("matrix(1 0 0 1 3 4)", "30 40")]
    [InlineData("skewX(45)translate(0 10)", "100 100")]
    [InlineData("skewY(45)translate(10)", "100 100")]
    public static void ATransformationMovesWhatIsInIt(string transform, string start) =>
        Assert.StartsWith($"0 0 0 rg {start} m", Operators($"<g transform=\"{transform}\"><rect width=\"9\" height=\"9\"/></g>"));

    [Theory]
    // Into 200 by 100: a square viewBox is 1000 by 500 coordinates large there.
    [InlineData("", "250 0 m 750 0 l")]
    [InlineData("preserveAspectRatio=\"xMinYMin\"", "0 0 m 500 0 l")]
    [InlineData("preserveAspectRatio=\"xMaxYMin meet\"", "500 0 m 1000 0 l")]
    [InlineData("preserveAspectRatio=\"none\"", "0 0 m 1000 0 l 1000 500 l")]
    [InlineData("preserveAspectRatio=\"xMidYMin slice\"", "0 0 m 1000 0 l 1000 1000 l")]
    public static void AViewBoxIsFitted(string how, string path) =>
        Assert.Contains(path, Operators("<rect x=\"10\" y=\"10\" width=\"20\" height=\"20\"/>", $"width=\"200\" height=\"100\" viewBox=\"10 10 20 20\" {how}"));

    [Fact]
    public static void ASymbolIsDrawnWhereItIsUsed()
    {
        string body = "<symbol id=\"s\" viewBox=\"0 0 10 10\"><rect width=\"10\" height=\"10\"/></symbol><rect id=\"r\" width=\"1\" height=\"1\"/>";
        Equal("0 0 0 rg 0 0 m 10 0 l 10 10 l 0 10 l h f", Operators(body));
        string used = Operators(body + "<use href=\"#s\" x=\"50\" y=\"50\" width=\"20\" height=\"20\" fill=\"red\"/><use xlink:href=\"#r\" x=\"5\"/>");
        Assert.Contains("500 500 m 700 500 l 700 700 l 500 700 l h W n 1 0 0 rg 500 500 m 700 500 l", used);
        Assert.EndsWith("0 0 0 rg 50 0 m 60 0 l 60 10 l 50 10 l h f", used);
    }

    [Fact]
    public static void APercentageIsOfThePictureItStandsIn()
    {
        // In a clipPath of the outer picture, half is 50 also where it is used in one of 10 by 10.
        Assert.Contains("0 0 m 500 0 l 500 500 l 0 500 l h W n", Operators("<clipPath id=\"c\"><rect width=\"50%\" height=\"50%\"/></clipPath><rect clip-path=\"url(#c)\" width=\"100%\" height=\"100%\"/>"));
        Assert.Contains("0 0 m 5000 0 l", Operators("<clipPath id=\"c\"><rect width=\"50%\" height=\"50%\"/></clipPath><svg viewBox=\"0 0 10 10\" overflow=\"visible\"><rect clip-path=\"url(#c)\" width=\"100%\" height=\"100%\"/></svg>"));
        // An outline given as a share is one of the symbol that it is given on to: 10% of 50, twice as large.
        Assert.Contains(" 100 w ", Operators("<symbol id=\"s\" viewBox=\"0 0 50 50\"><path d=\"M0 0h9\"/></symbol><use href=\"#s\" width=\"100\" height=\"100\" stroke=\"red\" stroke-width=\"10%\"/>"));
    }

    // ---- looks ------------------------------------------------------------------------------

    [Theory]
    [InlineData("fill=\"#369\"", "0.2 0.4 0.6 rg")]
    [InlineData("fill=\"RED\"", "1 0 0 rg")]
    [InlineData("fill=\"rgb(51, 102, 153)\"", "0.2 0.4 0.6 rg")]
    [InlineData("fill=\"rgb(20% 40% 60%)\"", "0.2 0.4 0.6 rg")]
    [InlineData("fill=\"hsl(210 50% 40%)\"", "0.2 0.4 0.6 rg")]
    [InlineData("style=\"color:red\" fill=\"currentColor\"", "1 0 0 rg")]
    [InlineData("fill=\"url(#none) blue\"", "0 0 1 rg")]
    [InlineData("fill=\"red\" style=\"fill:blue\"", "0 0 1 rg")]
    [InlineData("fill=\"red\" class=\"a\"", "0 1 0 rg")]
    [InlineData("class=\"a b\"", "0 0 1 rg")]
    [InlineData("class=\"b\" style=\"fill:red\"", "1 0 0 rg")]
    [InlineData("class=\"i\" style=\"fill:red\"", "0 1 0 rg")]
    [InlineData("id=\"d\" class=\"a\"", "1 1 0 rg")]
    public static void TheStrongestSettingCounts(string attributes, string color) =>
        Assert.StartsWith(color, Operators($"<style>#d{{fill:yellow}} .a{{fill:lime}} .a.b{{fill:blue}} path{{fill:gray}} rect.b{{fill:blue}} /* .a{{fill:red}} */ .i{{fill:lime!important}}</style><rect width=\"9\" height=\"9\" {attributes}/>"));

    [Fact]
    public static void WhatIsHiddenIsNotDrawn()
    {
        foreach (string hidden in new[] { "display=\"none\"", "visibility=\"hidden\"", "fill=\"none\"", "opacity=\"0\"", "fill=\"transparent\"", "transform=\"scale(0)\"", "fill=\"url(#none)\"" })
            Equal("", Operators($"<rect width=\"9\" height=\"9\" {hidden}/>"), hidden);
        Assert.Contains("rg", Operators("<g visibility=\"hidden\"><rect width=\"9\" height=\"9\" visibility=\"visible\"/></g>"));
    }

    [Fact]
    public static void AnOutlineThatIsStretchedIsWiderOneWay()
    {
        string stretched = Operators("<path d=\"M0 0h10\" stroke=\"red\" fill=\"none\" transform=\"scale(4 1)\" stroke-dasharray=\"3\" stroke-dashoffset=\"-1\"/>");
        // As wide as the square root of its area, 2, and the matrix has the rest.
        Assert.Contains("20 w 0 J 0 j 4 M [60 60 ] 100 d 2 0 0 0.5 0 0 cm 0 0 m 200 0 l S", stretched);
    }

    [Fact]
    public static void OpacityOfOneColorIsAStateAndOfMoreAGroup()
    {
        var one = Form(Drawn(PdfImage.FromBytes(Svg("<rect width=\"9\" height=\"9\" opacity=\".5\" fill-opacity=\"50%\"/>"))));
        Equal(0.25, one.Dictionary.GetDict("Resources")!.GetDict("ExtGState")!.GetDict("UbG1")!.GetNumber("ca"));
        True(one.Dictionary.GetDict("Resources")!.GetDict("XObject") is null, "one color needs no group");
        // Outline and filling lie over one another, and fade as one.
        var both = Form(Drawn(PdfImage.FromBytes(Svg("<rect width=\"9\" height=\"9\" opacity=\".5\" stroke=\"red\"/>"))));
        var group = Named(both.Dictionary, "XObject", "UbV1");
        Equal("Transparency", group.Dictionary.GetDict("Group")!.GetName("S"));
        True(!Text(group).Contains("gs"), "nothing in the group is seen through");
        Equal(0.5, both.Dictionary.GetDict("Resources")!.GetDict("ExtGState")!.GetDict("UbG1")!.GetNumber("ca"));
    }

    [Fact]
    public static void AGradientIsAShading()
    {
        var form = Form(Drawn(PdfImage.FromBytes(Svg("""
            <defs><linearGradient id="a"><stop offset=".25" stop-color="red"/><stop offset="75%" stop-color="blue"/></linearGradient>
            <linearGradient id="b" href="#a" gradientUnits="userSpaceOnUse" x1="10" y1="0" x2="10" y2="50"/>
            <radialGradient id="c" xlink:href="#a" cx="50%" cy="50%" r="50%" fx="25%"/></defs>
            <rect x="20" y="30" width="40" height="10" fill="url(#a)"/><rect width="50" height="50" fill="url(#b)"/><circle cx="50" cy="50" r="10" fill="url(#c)"/>
            """))));
        PdfDictionary Pattern(string name) => form.Dictionary.GetDict("Resources")!.GetDict("Pattern")!.GetDict(name)!;
        // Where the two ends of the line come to lie: through the matrix, which has y up.
        (double, double) At(PdfDictionary pattern, int i)
        {
            var (m, c) = ((PdfArray)pattern.Get("Matrix")!, (PdfArray)pattern.GetDict("Shading")!.Get("Coords")!);
            double x = c.Number(i), y = c.Number(i + 1);
            return (Math.Round(m.Number(0) * x + m.Number(2) * y + m.Number(4), 2), Math.Round(1000 - (m.Number(1) * x + m.Number(3) * y + m.Number(5)), 2));
        }
        Equal(((200d, 300d), (600d, 300d)), (At(Pattern("UbS1"), 0), At(Pattern("UbS1"), 2)), "in shares of the shape");
        Equal(((100d, 0d), (100d, 500d)), (At(Pattern("UbS2"), 0), At(Pattern("UbS2"), 2)), "in the coordinates of the picture");
        Equal(((450d, 500d), (500d, 500d)), (At(Pattern("UbS3"), 0), At(Pattern("UbS3"), 3)), "from the point it starts at to the circle");
        var function = Pattern("UbS1").GetDict("Shading")!.GetDict("Function")!;
        Equal((0.25, 0.75), (((PdfArray)function.Get("Bounds")!).Number(0), ((PdfArray)function.Get("Bounds")!).Number(1)));
        True(ReferenceEquals(Pattern("UbS1").GetDict("Shading")!["Function"], Pattern("UbS2").GetDict("Shading")!["Function"]), "the colors are in the file once");
    }

    [Fact]
    public static void AGradientStartsInsideItsCircle()
    {
        var form = Form(Drawn(PdfImage.FromBytes(Svg("<radialGradient id=\"a\" gradientUnits=\"userSpaceOnUse\" cx=\"50\" cy=\"50\" r=\"20\" fx=\"90\"><stop/><stop offset=\"1\" stop-color=\"red\"/></radialGradient><rect width=\"99\" height=\"99\" fill=\"url(#a)\"/>"))));
        var c = (PdfArray)form.Dictionary.GetDict("Resources")!.GetDict("Pattern")!.GetDict("UbS1")!.GetDict("Shading")!.Get("Coords")!;
        // Given beyond it, it is on the way there, a hundredth of the radius from the edge.
        Near(50 + 0.99 * 20, c.Number(0) / c.Number(3) * 50, "where it starts;");
    }

    [Fact]
    public static void AGradientThatFadesHasAMaskOfItsOpacity()
    {
        var form = Form(Drawn(PdfImage.FromBytes(Svg("<linearGradient id=\"a\"><stop stop-color=\"red\" stop-opacity=\"0\"/><stop offset=\"1\"/></linearGradient><rect width=\"9\" height=\"9\" fill=\"url(#a)\"/>"))));
        var mask = form.Dictionary.GetDict("Resources")!.GetDict("ExtGState")!.GetDict("UbM1")!.GetDict("SMask")!;
        Equal("Luminosity", mask.GetName("S"));
        var shading = ((PdfStream)mask.Get("G")!).Dictionary.GetDict("Resources")!.GetDict("Shading")!.GetDict("S")!;
        Equal(("DeviceGray", 0d, 1d), (shading.GetName("ColorSpace"), ((PdfArray)shading.GetDict("Function")!.Get("C0")!).Number(0), ((PdfArray)shading.GetDict("Function")!.Get("C1")!).Number(0)));
    }

    [Fact]
    public static void WhatIsCutOutIsAPathOrAMask()
    {
        string clip(string shapes) => $"<clipPath id=\"c\">{shapes}</clipPath><rect width=\"100\" height=\"100\" clip-path=\"url(#c)\"/>";
        Assert.Contains("0 0 m 100 0 l 100 100 l 0 100 l h W n", Operators(clip("<rect width=\"10\" height=\"10\"/>")));
        // Shapes apart from one another are one path. What lies over another could take from it in one, so it is a mask.
        Assert.Contains("h 500 500 m", Operators(clip("<rect width=\"10\" height=\"10\"/><rect x=\"50\" y=\"50\" width=\"10\" height=\"10\"/>")));
        foreach (string shapes in new[] { "<rect width=\"10\" height=\"10\"/><path d=\"M5 5v9h9v-9z\"/>", "<text>A</text>" })
        {
            var form = Form(Drawn(PdfImage.FromBytes(Svg(clip(shapes)))));
            Equal("Alpha", form.Dictionary.GetDict("Resources")!.GetDict("ExtGState")!.GetDict("UbM1")!.GetDict("SMask")!.GetName("S"));
        }
        Equal("", Operators("<clipPath id=\"c\"/><rect width=\"9\" height=\"9\" clip-path=\"url(#c)\"/>"), "an empty one leaves nothing");
        // In shares of a group: that is the rectangle around all in it, 20 to 60 and 10 to 30.
        Assert.Contains("200 100 m 400 100 l 400 200 l 200 200 l h W n", Operators("<clipPath id=\"c\" clipPathUnits=\"objectBoundingBox\"><rect width=\".5\" height=\".5\"/></clipPath>"
            + "<g clip-path=\"url(#c)\"><rect x=\"20\" y=\"10\" width=\"5\" height=\"5\"/><g transform=\"translate(50 20)\"><rect width=\"10\" height=\"10\"/><path d=\"M1 1zM90 90\"/></g></g>"));
    }

    [Fact]
    public static void AMaskIsOne()
    {
        foreach (var (type, kind) in new[] { ("", "Luminosity"), ("mask-type=\"alpha\"", "Alpha") })
        {
            var form = Form(Drawn(PdfImage.FromBytes(Svg($"<mask id=\"m\" {type}><rect width=\"50\" height=\"50\" fill=\"white\"/></mask><rect width=\"100\" height=\"100\" mask=\"url(#m)\"/>"))));
            var mask = form.Dictionary.GetDict("Resources")!.GetDict("ExtGState")!.GetDict("UbM1")!.GetDict("SMask")!;
            Equal(kind, mask.GetName("S"));
            Assert.Contains("1 1 1 rg 0 0 m 500 0 l", Text((PdfStream)mask.Get("G")!));
        }
    }

    // ---- text and pictures ------------------------------------------------------------------

    private static readonly PdfFont Arimo = new(PdfFontFamily.Arimo.Regular, 10);

    /// <summary>Where the lines of text of a file start, in its own units, with y down.</summary>
    private static List<(double X, double Y, string Font)> Lines(string body, PdfImageOptions? options = null)
    {
        var form = Form(Drawn(PdfImage.FromBytes(Svg(body, "viewBox=\"0 0 100 100\" font-family=\"Arial\""), options ?? PdfImageOptions.Default)));
        var all = new List<(double, double, string)>();
        string font = "";
        var words = Text(form).Split(' ');
        for (int i = 0; i < words.Length; i++)
        {
            if (words[i] == "Tf") font = form.Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict(words[i - 2][1..])!.GetName("BaseFont")!.Split('+')[^1];
            if (words[i] is "Td" or "Tm") all.Add((double.Parse(words[i - 2], CultureInfo.InvariantCulture) / 10, double.Parse(words[i - 1], CultureInfo.InvariantCulture) / 10, font));
        }
        return all;
    }

    [Fact]
    public static void TextStandsWhereItsAnchorSays()
    {
        double wide = Arimo.MeasureWidth("Words");
        foreach (var (anchor, share) in new[] { ("start", 0), ("middle", 0.5), ("end", 1) })
        {
            var line = Assert.Single(Lines($"<text x=\"50\" y=\"20\" font-size=\"10\" text-anchor=\"{anchor}\"> Words </text>"));
            Near(50 - wide * share, line.X, anchor);
            Near(20, line.Y, anchor);
        }
    }

    [Fact]
    public static void LinesOfTextAddUp()
    {
        // Moved by em three times, as drawing programs write lines.
        var lines = Lines("<text x=\"5\" y=\"10\" font-size=\"10\"><tspan>a</tspan><tspan x=\"5\" dy=\"1.2em\">b</tspan><tspan x=\"5\" dy=\"1.2em\">c</tspan><tspan dx=\"3\">d</tspan></text>");
        Equal(4, lines.Count);
        foreach (var (i, y) in new[] { (0, 10), (1, 22), (2, 34), (3, 34) }) Near(y, lines[i].Y, "line " + i);
        Near(5 + Arimo.MeasureWidth("c") + 3, lines[3].X, "what goes on in the line;");
        // A place for each letter.
        lines = Lines("<text x=\"1 20 40\" y=\"5 6\" font-size=\"10\">abcd</text>");
        Equal("1,5 20,6 40,6", string.Join(" ", lines.Take(3).Select(line => Say($"{line.X},{line.Y}"))));
    }

    private static string Say(FormattableString text) => FormattableString.Invariant(text);

    [Fact]
    public static void ManyPiecesOfTextAreOneLine()
    {
        // Each comment ends a piece. Joined one by one to the text so far, they took 17 seconds.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Single(Lines("<text font-size=\".001\">" + string.Concat(Enumerable.Repeat("a<!---->", 50_000)) + "</text>"));
        InTime(watch.Elapsed.TotalSeconds < 5, $"50,000 pieces of text took {watch.Elapsed.TotalSeconds:0.0} s");
        // So are words with a wider space between them: copying the rest of the text for each took 5 seconds.
        watch.Restart();
        PdfImage.FromBytes(Svg("<text font-size=\".001\" word-spacing=\"1\">" + string.Concat(Enumerable.Repeat("a ", 95_000)) + "</text>"));
        InTime(watch.Elapsed.TotalSeconds < 3, $"95,000 words took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public static void TheFontIsTheOneGivenOrOneAsWide()
    {
        Assert.StartsWith("Arimo", Lines("<text>a</text>")[0].Font);
        // Without any it is one with serifs, as in browsers.
        Assert.StartsWith("Tinos", Lines("<text font-family=\"initial\">a</text>")[0].Font);
        Assert.StartsWith("Tinos-Bold", Lines("<text font-family=\"'Times New Roman', x\" font-weight=\"700\">a</text>")[0].Font);
        Assert.StartsWith("Cousine-Italic", Lines("<text style=\"font: italic 12px/1 monospace\">a</text>")[0].Font);
        Equal("Page 1: The SVG picture is not shown as other programs show it. In its text, the font Bodoni is not there, Tinos is used: give the font with PdfImageOptions.Fonts, or turn the text into paths. Look at the page.",
            Assert.Single(Drawn(PdfImage.FromBytes(Svg("<text font-family=\"Bodoni, serif\">a</text><text font-family=\"Bodoni, serif\">b</text>"))).Warnings).Message);
        // The names that the files of fonts have for programs.
        foreach (var (name, font) in new[] { ("ArialMT", "Arimo"), ("Arial-BoldMT", "Arimo-Bold"), ("Helvetica-Oblique", "Arimo-Italic"), ("TimesNewRomanPSMT", "Tinos"), ("TimesNewRomanPS-BoldItalicMT", "Tinos-BoldItalic"), ("CourierNewPS-BoldMT", "Cousine-Bold") })
        {
            var made = Drawn(PdfImage.FromBytes(Svg($"<text font-family=\"{name}\">a</text>")));
            Assert.Empty(made.Warnings);
            Equal(font, Lines($"<text font-family=\"{name}\">a</text>")[0].Font.Replace("-Regular", ""), name);
        }
        var fonts = new PdfFontCollection();
        fonts.AddFile(Asset("DejaVuSans.ttf"));
        var doc = Drawn(PdfImage.FromBytes(Svg("<text font-family=\"DejaVu Sans, serif\">a</text>"), new PdfImageOptions { Fonts = fonts }));
        Assert.Empty(doc.Warnings);
        Assert.StartsWith("DejaVuSans", Lines("<text font-family=\"DejaVu Sans, serif\">a</text>", new PdfImageOptions { Fonts = fonts })[0].Font);
    }

    [Fact]
    public static void ALetterThatNoFontHasIsToldWithThePageOfThePicture()
    {
        var doc = new PdfDocument();
        doc.AddPage();
        doc.AddPage().Graphics.DrawImage(PdfImage.FromBytes(Svg("<text>漢</text>")), 0, 0, 100);
        doc.ToArray();
        var warning = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.MissingCharacter, warning.Kind);
        Assert.Contains("on page 2", warning.Message);
    }

    [Fact]
    public static void APictureInThePictureIsDrawn()
    {
        string data = Convert.ToBase64String(File.ReadAllBytes(Asset("logo.png")));
        string image = $"<image x=\"10\" y=\"10\" width=\"40\" height=\"40\" href=\"data:image/png;base64,{data}\"/>";
        var form = Form(Drawn(PdfImage.FromBytes(Svg(image + image))));
        Equal(1, form.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Count, "pictures in the file;");
        // Twice as wide as high, so it is in the middle of its square.
        Assert.Contains("400 0 0 200 100 200 cm", Text(form));
        const string without = "a picture that is no JPEG or PNG, is damaged, or is beyond the limits together with the others (image)";
        Equal(without, LeftOut(image, new PdfImageOptions { MaxPixels = 240 * 120 - 1 }));
        // The second is another file, of one letter more, and the limit is for both.
        string other = image.Replace("href=\"", "href=\"data:image/png;charset=x;base64," + data + "\" x2=\"");
        Assert.Empty(Drawn(PdfImage.FromBytes(Svg(image + other), new PdfImageOptions { MaxPixels = 240 * 120 * 2 })).Warnings);
        Equal(without, LeftOut(image + other, new PdfImageOptions { MaxPixels = 240 * 120 * 2 - 1 }));
        // Its rows are 1 byte and 240 pixels of 4 bytes each.
        const int decoded = 120 * (1 + 240 * 4);
        Assert.Empty(Drawn(PdfImage.FromBytes(Svg(image + other), new PdfImageOptions { MaxDecodedSize = decoded * 2 })).Warnings);
        Equal(without, LeftOut(image + other, new PdfImageOptions { MaxDecodedSize = decoded * 2 - 1 }));
        Equal(without, LeftOut("<image width=\"5\" height=\"5\" href=\"data:image/svg+xml;base64," + Convert.ToBase64String(Svg("")) + "\"/>"));
        Equal(without, LeftOut("<image width=\"5\" height=\"5\" href=\"data:image/png;base64,####\"/>"));
    }

    // ---- what is left out ---------------------------------------------------------------------

    [Theory]
    [InlineData("<filter id=\"a\"/><rect width=\"9\" height=\"9\" filter=\"url(#a)\"/>", "effects such as shadows and blur (filter)")]
    [InlineData("<g filter=\"blur(1px)\"/><g style=\"FILTER:Blur(1px)\"/>", "effects such as shadows and blur (filter), 2 times")]
    [InlineData("<pattern id=\"p\"/><rect width=\"9\" height=\"9\" fill=\"url(#p)\"/>", "patterns that fill a shape (pattern)")]
    [InlineData("<marker id=\"m\"/><path d=\"M0 0h9\" marker-end=\"url(#m)\"/>", "arrowheads and other marks on lines (marker)")]
    [InlineData("<g style=\"mix-blend-mode:multiply\"/>", "colors that blend with what is beneath (mix-blend-mode)")]
    [InlineData("<text><textPath href=\"#a\">a</textPath></text>", "text along a line (textPath)")]
    [InlineData("<text stroke=\"red\">a</text>", "the outline of letters (stroke on text)")]
    [InlineData("<text stroke=\"red\" fill=\"none\">a</text>", "the outline of letters that have nothing else, which are filled with its color (stroke on text)")]
    [InlineData("<text font-variant=\"small-caps\">a</text>", "small capitals, which are shown as small letters (font-variant)")]
    [InlineData("<text style=\"font:small-caps 9px serif\">a</text>", "small capitals, which are shown as small letters (font-variant)")]
    [InlineData("<text font-stretch=\"condensed\">a</text>", "letters that are narrower or wider than the font has them (font-stretch)")]
    [InlineData("<text style=\"direction:rtl\">a</text>", "the order of what is written from the right to the left with other text in it (direction)")]
    [InlineData("<rect width=\"9\" height=\"9\" style=\"rx:calc(1px + 2px)\"/>", "values that have to be worked out (calc)")]
    [InlineData("<g systemLanguage=\"de\"/>", "what is only shown in another language than English (systemLanguage)")]
    [InlineData("<switch><g systemLanguage=\"de\"/><g systemLanguage=\"fr\"/></switch>", "the other languages of what is there in several, none of them English (systemLanguage)")]
    // As diagram programs write their labels: all of it for browsers, and what fits in one line for others.
    [InlineData("<switch><foreignObject requiredFeatures=\"http://www.w3.org/TR/SVG11/feature#Extensibility\"><div xmlns=\"http://www.w3.org/1999/xhtml\">Check the order</div></foreignObject><text>Check th...</text></switch>", "labels that are parts of a web page, in whose place is the plain text for other programs, which can be shorter (foreignObject)")]
    [InlineData("<switch><foreignObject/></switch>", "parts of a web page (foreignObject)")]
    [InlineData("<path d=\"M0 0L9e6 9e6\" stroke=\"red\" stroke-dasharray=\".003\"/>", "dashes that are too small or too many, so that the line is drawn whole (stroke-dasharray)")]
    [InlineData("<mask id=\"m\" width=\".5\"><rect width=\"9\" height=\"9\"/></mask><g mask=\"url(#m)\"><text filter=\"blur(1px)\">a</text></g>", "effects such as shadows and blur (filter); the size of text in an area that is cut out, or a mask, in shares of that size (clipPathUnits, maskContentUnits, maskUnits)")]
    [InlineData("<text text-decoration=\"underline\">a</text>", "lines under or through text (text-decoration)")]
    [InlineData("<image width=\"9\" height=\"9\" href=\"photo.png\"/>", "pictures that are in another file (image)")]
    [InlineData("<image width=\"9\" height=\"9\" href=\"https://example.com/a.png\"/>", "pictures that are in another file (image)")]
    [InlineData("<use href=\"other.svg#a\"/>", "parts that are in another file (use)")]
    [InlineData("<g id=\"a\"><use href=\"#a\"/></g>", "a part that uses itself (use)")]
    [InlineData("<rect width=\"9\" height=\"9\"><animate/></rect>", "movement: the picture is shown as it is without it (animate)")]
    [InlineData("<animate/>", "movement: the picture is shown as it is without it (animate)")]
    [InlineData("<foreignObject/>", "parts of a web page (foreignObject)")]
    [InlineData("<rect width=\"9\" height=\"9\" style=\"--a:red;fill:var(--a)\"/>", "values of variables (var)")]
    [InlineData("<rect width=\"9\" height=\"9\" fill=\"lab(1 2 3)\"/>", "a color that is not given by a name, #, rgb or hsl")]
    [InlineData("<path d=\"M0 0L5 5 5\"/>", "the rest of a path behind a mistake in it")]
    [InlineData("<style>g > rect{fill:red}</style><rect width=\"9\" height=\"9\"/>", "rules of its style sheet that ask for more than an element, a class or an id (\"g > rect\")")]
    [InlineData("<linearGradient id=\"a\" spreadMethod=\"repeat\"><stop/><stop offset=\"1\" stop-color=\"red\"/></linearGradient><rect width=\"9\" height=\"9\" fill=\"url(#a)\"/>", "gradients that begin again (spreadMethod)")]
    [InlineData("<linearGradient id=\"a\"><stop/><stop offset=\"1\" stop-color=\"red\"/></linearGradient><text fill=\"url(#a)\">a</text>", "a gradient in letters, which have its middle color")]
    public static void WhatIsLeftOutIsNamed(string body, string says) => Equal(says, LeftOut(body));

    [Fact]
    public static void APartOfAWebPageThatNoBrowserShowsIsNotTold()
    {
        foreach (string body in new[] { "<switch><text>a</text><foreignObject/></switch>", "<switch><foreignObject requiredExtensions=\"a\"/><text>a</text></switch>", "<switch><foreignObject systemLanguage=\"de\"/><text>a</text></switch>" })
            Assert.Empty(Drawn(PdfImage.FromBytes(Svg(body))).Warnings);
    }

    [Fact]
    public static void TheFirstFiftyPicturesInAPictureAreDrawn()
    {
        string data = Convert.ToBase64String(File.ReadAllBytes(Asset("logo.png")));
        // Each is another one: blanks in it do not count.
        string Images(int count) => string.Concat(Enumerable.Range(1, count).Select(i => $"<image width=\"9\" height=\"9\" href=\"data:image/png;base64,{new string(' ', i)}{data}\"/>"));
        Assert.Empty(Drawn(PdfImage.FromBytes(Svg(Images(50)))).Warnings);
        Equal("pictures of dots beyond the first 50 (image), 3 times", LeftOut(Images(53)));
        // One that was read already is drawn as often as it is there.
        Equal("pictures of dots beyond the first 50 (image)", LeftOut(Images(51) + Images(1)));
    }

    [Fact]
    public static void EveryFileOfTheTestsIsDrawnAndSavedAlike()
    {
        var options = new PdfImageOptions { Fonts = new PdfFontCollection().AddFile(Asset("DejaVuSans.ttf")) };
        foreach (string file in Directory.GetFiles(Asset("svg"), "*.svg"))
        {
            byte[] Made() => Drawn(PdfImage.FromFile(file, options)).ToArray();
            var first = Made();
            True(first.AsSpan().SequenceEqual(Made()), Path.GetFileName(file) + " comes out the same twice");
            // The other way of reading a stream, which looks at the start first, and the other way of writing the letters.
            var other = PdfImage.FromStream(new MemoryStream([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(File.ReadAllText(file).Replace("encoding=\"UTF-8\"", "", StringComparison.OrdinalIgnoreCase))]), options);
            True(first.AsSpan().SequenceEqual(Drawn(other).ToArray()), Path.GetFileName(file) + " comes out the same from UTF-16");
            var warnings = Drawn(other).Warnings;
            Equal(Path.GetFileName(file) is "left-out.svg" ? 1 : 0, warnings.Count(warning => warning.Kind == PdfWarningKind.ImageIncomplete && !warning.Message.Contains("the font Georgia is not there, Tinos is used: ")), file);
        }
    }

    // ---- found by a review --------------------------------------------------------------------

    [Theory]
    // What has nothing in it is not filled: a program that shows the PDF would paint a black line as thin as a pixel, over a pale one or in the gaps of dashes.
    [InlineData("<line x2=\"9\" y2=\"5\" stroke=\"red\"/>", "")]
    [InlineData("<path d=\"M1 1H9M1 5H9\" stroke=\"red\"/>", "")]
    [InlineData("<polyline points=\"1.1 1.1 2.2 2.2 9.9 9.9\" stroke=\"red\"/>", "")]
    [InlineData("<path d=\"M1 1L9 9z\" stroke=\"red\"/>", "")]
    [InlineData("<path d=\"M1 1C2 2 3 3 4 4\" stroke=\"red\"/>", "")]
    [InlineData("<path d=\"M1 1L9 9v-1\" stroke=\"red\"/>", "B")]
    [InlineData("<path d=\"M1 1H9M1 5H9v1\" stroke=\"red\"/>", "B")]
    public static void WhatHasNothingInItIsNotFilled(string body, string ends) => Assert.EndsWith((ends.Length > 0 ? ends : "S") + " Q", Operators(body));

    [Fact]
    public static void AColorBehindThePictureIsDrawn()
    {
        const string all = "0 0 0.502 rg 0 0 m 1000 0 l 1000 500 l 0 500 l h f";
        foreach (string style in new[] { "background:navy", "background-color:navy", "background: no-repeat navy", "background:#fff;background-color:light-dark(rgb(0, 0, 128), var(--dark, #121212))" })
            Equal(all, Operators("", $"width=\"200\" height=\"100\" viewBox=\"10 10 5 5\" style=\"{style}\""), style);
        foreach (string style in new[] { "background:none", "background:transparent", "background:rgb(1, 2, 3, 0)" }) Equal("", Operators("", $"width=\"200\" height=\"100\" style=\"{style}\""), style);
        // Only that of the whole picture is one.
        Equal("", Operators("<svg style=\"background:navy\"/><g style=\"background:navy\"/>"));
        Assert.Contains("(background)", Assert.Single(Drawn(PdfImage.FromBytes(Svg("", "width=\"9\" height=\"9\" style=\"background:url(a.png)\""))).Warnings).Message);
    }

    [Fact]
    public static void SizesAndPlacesCanBeInAStyle()
    {
        Equal("0 0 0 rg 100 200 m 400 200 l 400 600 l 100 600 l h f", Operators("<style>.r{x:10px;y:20px;width:30px}</style><rect class=\"r\" width=\"5\" height=\"40\"/>"));
        Equal(Operators("<circle cx=\"9\" cy=\"8\" r=\"5\"/>"), Operators("<circle style=\"cx:9px;cy:8px;r:5px\"/>"));
        Equal(Operators("<ellipse cx=\"9\" cy=\"8\" rx=\"5\" ry=\"4\"/>"), Operators("<ellipse cx=\"9\" cy=\"8\" style=\"rx:5px;ry:4px\"/>"));
        // Without a unit too, as in browsers, except for what is not only of SVG, in a style sheet.
        Equal(Operators("<circle r=\"9\"/>"), Operators("<circle r=\"5\" style=\"r:9\"/>"));
        const string rect = "<rect width=\"5\" height=\"5\"/>";
        Equal(Operators(rect.Replace("<rect ", "<rect x=\"7\" ")), Operators("<style>rect{x:7;width:9}</style>" + rect));
        Equal(Operators("<rect width=\"9\" height=\"5\"/>"), Operators("<rect style=\"width:9\" height=\"5\"/>"));
        // A comment in a style is none of its settings.
        Assert.StartsWith("1 0 0 rg", Operators("<rect width=\"9\" height=\"9\" style=\"fill:red/* ; fill: blue; */;\"/>"));
    }

    [Theory]
    [InlineData("stroke", true)]
    [InlineData("markers stroke", true)]
    [InlineData("stroke fill", true)]
    [InlineData("normal", false)]
    [InlineData("markers", false)]
    [InlineData("fill stroke", false)]
    public static void TheOutlineCanBeBeneath(string order, bool beneath)
    {
        string drawn = Operators($"<rect width=\"9\" height=\"9\" stroke=\"red\" paint-order=\"{order}\"/>");
        if (beneath) Assert.Matches(" S Q 0 0 0 rg .* f$", drawn);
        else Assert.EndsWith(" B Q", drawn);
    }

    [Fact]
    public static void ManyDashesAreDrawnAndTooManyAreALine()
    {
        string drawn = Operators($"<path d=\"M0 0h90\" stroke=\"red\" stroke-dasharray=\"{string.Join(" ", Enumerable.Range(1, 40))}\"/>");
        Equal(40, drawn.Split('[')[1].Split(']')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        // The limit is for all lines together, more of it for a wide one, and dashes that are rounded to 0 are no dashes of PDF.
        string line = "<path d=\"M0 0h90\" stroke=\"red\" stroke-dasharray=\".01\"/>";
        Assert.DoesNotContain("[] 0 d", Operators(string.Concat(Enumerable.Repeat(line, 23))));
        Assert.StartsWith("dashes that are too small or too many", LeftOut(string.Concat(Enumerable.Repeat(line, 24))));
        Assert.StartsWith("dashes that are too small or too many", LeftOut(string.Concat(Enumerable.Repeat(line.Replace("d=", "stroke-width=\"20\" d="), 4))));
        Assert.StartsWith("dashes that are too small or too many", LeftOut("<path d=\"M0 0h.001\" stroke=\"red\" stroke-dasharray=\".00001\"/>"));
        Assert.StartsWith("dashes that are too small or too many", LeftOut($"<path d=\"M0 0h90\" stroke=\"red\" stroke-dasharray=\"{string.Concat(Enumerable.Repeat("1 ", 1001))}\"/>"));
    }

    [Fact]
    public static void WhatIsForOtherProgramsIsNotDrawn()
    {
        const string rect = "<rect width=\"9\" height=\"9\" ";
        Equal("", Operators(rect + "requiredExtensions=\"http://example.com/a\"/>" + rect + "requiredExtensions=\"\"/>"));
        Assert.StartsWith("0 0 0 rg", Operators(rect + "systemLanguage=\"de, en-GB\"/>"));
        string Two(string first, string second) => Operators($"<switch>{rect} fill=\"red\" {first}/>{rect} fill=\"blue\" {second}/></switch>");
        Assert.StartsWith("0 0 1 rg", Two("systemLanguage=\"en\"", ""));
        Assert.StartsWith("0 0 1 rg", Two("systemLanguage=\"de\"", "systemLanguage=\"en\""));
        Assert.StartsWith("0 0 1 rg", Two("requiredExtensions=\"a\"", ""));
    }

    [Fact]
    public static void EveryLetterTakesOneOfThePlaces()
    {
        static string At(string body) => string.Join(" ", Lines(body.Replace("<text ", "<text font-size=\"10\" ")).Select(line => Say($"{Math.Round(line.X, 1)},{Math.Round(line.Y, 1)}")));
        Equal("10,5 40,5 70,5", At("<text x=\"10 40 70\" y=\"5\">a<tspan>b</tspan>c</text>"));
        // Those of the inner one count more, and it takes one of the outer all the same.
        Equal("10,5 50,5 70,5", At("<text x=\"10 40 70\" y=\"5\">a<tspan x=\"50\">b</tspan>c</text>"));
        Equal("10,5 25.6,8", At("<text x=\"10\" y=\"5\" dx=\"0 10\" dy=\"0 3\">a<tspan>b</tspan></text>"));
        // An element without a letter takes none, and a text without x begins at 0 whatever was before it.
        Equal("10,5", At("<text x=\"10\" y=\"5\">a<tspan x=\"50\" dy=\"3\"></tspan>b</text>"));
        Equal("10,5 0,9", At("<text x=\"10\" y=\"5\">a</text><text y=\"9\">b</text>"));
        // What is hidden takes its room, and is not in the file.
        Near(10 + Arimo.MeasureWidth("a bbb "), Lines("<text x=\"10\" font-size=\"10\">a <tspan visibility=\"hidden\">bbb </tspan>c</text>")[^1].X, "behind what is hidden;");
        Equal(2, Lines("<text x=\"10\">a <tspan visibility=\"hidden\">bbb </tspan>c</text>").Count);
        var words = Lines("<text x=\"10\" font-size=\"10\" word-spacing=\"7\">a b</text>");
        Near(10 + Arimo.MeasureWidth("a ") + 7, words[1].X, "the second word;");
        // Beginning on the right, a text ends at its place.
        Near(50 - Arimo.MeasureWidth("Words"), Lines("<text x=\"50\" font-size=\"10\" direction=\"rtl\">Words</text>")[0].X, "from the right;");
    }

    [Theory]
    [InlineData("style=\"text-transform:uppercase\"", "a stra\u00DFe", "A STRASSE")]
    [InlineData("style=\"text-transform:lowercase\"", "A B", "a b")]
    [InlineData("style=\"text-transform:capitalize\"", "two  words", "Two Words")]
    [InlineData("style=\"white-space:pre\"", "a   b", "a   b")]
    [InlineData("style=\"white-space:normal\" xml:space=\"preserve\"", "a   b", "a b")]
    public static void TextIsChangedAsItsStyleSays(string attributes, string text, string shown) =>
        Equal(Text(Form(Drawn(PdfImage.FromBytes(Svg($"<text xml:space=\"preserve\">{shown}</text>"))))), Text(Form(Drawn(PdfImage.FromBytes(Svg($"<text {attributes}>{text}</text>"))))));

    [Fact]
    public static void LettersWithOnlyAnOutlineHaveItsColor()
    {
        string drawn = Text(Form(Drawn(PdfImage.FromBytes(Svg("<text fill=\"none\" stroke=\"red\">a</text>")))));
        Assert.Contains("1 0 0 rg", drawn);
        Equal(0, Lines("<text fill=\"none\">a</text>").Count, "without an outline there is nothing to see;");
    }

    [Fact]
    public static void AMaskEndsWhereItsAreaDoes()
    {
        const string white = "<rect width=\"100\" height=\"100\" fill=\"white\"/></mask>";
        string MaskOf(string body)
        {
            var form = Form(Drawn(PdfImage.FromBytes(Svg(body))));
            return Text((PdfStream)form.Dictionary.GetDict("Resources")!.GetDict("ExtGState")!.GetDict("UbM1")!.GetDict("SMask")!.Get("G")!);
        }
        // Its own is a tenth of the shape larger on every side.
        Assert.Contains("100 100 m 700 100 l 700 700 l 100 700 l h W n", MaskOf("<mask id=\"m\">" + white + "<rect x=\"15\" y=\"15\" width=\"50\" height=\"50\" mask=\"url(#m)\"/>"));
        // Of a group too: half of what is around all in it.
        Assert.Contains("200 100 m 400 100 l 400 300 l 200 300 l h W n", MaskOf("<mask id=\"m\" x=\"0\" y=\"0\" width=\".5\" height=\"1\">" + white + "<g mask=\"url(#m)\"><rect x=\"20\" y=\"10\" width=\"5\" height=\"5\"/><rect x=\"50\" y=\"20\" width=\"10\" height=\"10\"/></g>"));
        Assert.Contains("100 200 m 400 200 l 400 600 l 100 600 l h W n", MaskOf("<mask id=\"m\" maskUnits=\"userSpaceOnUse\" x=\"10\" y=\"20\" width=\"30\" height=\"40\">" + white + "<g mask=\"url(#m)\"><text>a</text></g>"));
    }

    [Fact]
    public static void RulesAndPartsCountAsTheFileSays()
    {
        // The rule for the inside of an area that is cut out.
        Assert.Contains("h W* n", Operators("<clipPath id=\"c\"><path clip-rule=\"evenodd\" d=\"M0 0h9v9H0zM2 2h5v5H2z\"/></clipPath><rect width=\"9\" height=\"9\" clip-path=\"url(#c)\"/>"));
        // Of two rules that are as strong, the later one counts, whichever class an element names first.
        foreach (string classes in new[] { "a b", "b a" }) Assert.StartsWith("0 0 1 rg", Operators($"<style>.a{{fill:red}}.b{{fill:blue}}</style><rect width=\"9\" height=\"9\" class=\"{classes}\"/>"));
        // A transformation of a gradient.
        var form = Form(Drawn(PdfImage.FromBytes(Svg("<linearGradient id=\"a\" gradientUnits=\"userSpaceOnUse\" x2=\"10\" gradientTransform=\"translate(30 5)\"><stop/><stop offset=\"1\" stop-color=\"red\"/></linearGradient><rect width=\"99\" height=\"99\" fill=\"url(#a)\"/>"))));
        var matrix = (PdfArray)form.Dictionary.GetDict("Resources")!.GetDict("Pattern")!.GetDict("UbS1")!.Get("Matrix")!;
        Equal((300d, 950d), (matrix.Number(4), matrix.Number(5)));
        // The opacity of a part of a text is of that part.
        var faded = Form(Drawn(PdfImage.FromBytes(Svg("<text>a<tspan opacity=\".5\">b</tspan></text>"))));
        Equal(0.5, faded.Dictionary.GetDict("Resources")!.GetDict("ExtGState")!.GetDict("UbG1")!.GetNumber("ca"));
        Equal(1, Text(faded).Split(" gs").Length - 1, "one part of the two fades;");
    }

    [Fact]
    public static void AHeightIsNotTheWidth()
    {
        Assert.Contains("0 0 m 200 0 l 200 100 l 0 100 l h W n", Operators("<svg width=\"20\" height=\"10\"><rect width=\"99\" height=\"99\"/></svg>"));
        Assert.Contains("0 0 m 200 0 l 200 100 l 0 100 l h W n", Operators("<symbol id=\"s\"><rect width=\"99\" height=\"99\"/></symbol><use href=\"#s\" width=\"20\" height=\"10\"/>"));
        // A picture of twice the width in a room that is not as high: it is as high as that, and in the middle.
        string image = $"<image width=\"40\" height=\"10\" href=\"data:image/png;base64,{Convert.ToBase64String(File.ReadAllBytes(Asset("logo.png")))}\"/>";
        Assert.Contains("200 0 0 100 100 0 cm", Text(Form(Drawn(PdfImage.FromBytes(Svg(image))))));
    }

    [Fact]
    public static void OnAPageOfATaggedFileThePictureIsSkippedAsAWhole()
    {
        var tagged = new Document { Title = "a" };
        tagged.AddSection().AddParagraph("a");
        var opened = PdfDocument.Open(tagged.ToArray());
        opened.Pages[0].Graphics.DrawImage(PdfImage.FromBytes(Svg("<g opacity=\".5\"><rect width=\"9\" height=\"9\" stroke=\"red\"/></g>")), 0, 0, 50);
        var page = RoundTrip(opened).Pages[0];
        Assert.Contains("/Artifact BMC", ContentOf(page));
        // The mark is on the page, and not once more in the picture.
        Assert.DoesNotContain("BMC", Text(Named(page.Dictionary, "XObject", "UbV1")));
    }

    [Fact]
    public static void PicturesWithTextStayApartWhenTheirDocumentsAreMerged()
    {
        // Each has the font of its document, with other letters in it.
        var image = PdfImage.FromBytes(Svg("<text font-family=\"Arial\">b</text>"));
        PdfDocument With(string other) { var made = Drawn(image); made.Pages[0].Graphics.DrawString(other, Arimo, PdfColor.Black, 9, 9); return made; }
        PdfStream FormOf(PdfPage page) => Named(page.Dictionary, "XObject", "UbV1");
        var merged = RoundTrip(PdfDocument.Merge(With("a"), With("xyz")));
        Equal(2, merged.Pages.Select(FormOf).Distinct(ReferenceEqualityComparer.Instance).Count(), "forms;");
        // In memory too a picture is made once for a document. Saving would find two alike as well, so the file alone does not show it.
        var twice = Drawn(image);
        twice.AddPage().Graphics.DrawImage(image, 0, 0, 50);
        True(ReferenceEquals(FormOf(twice.Pages[0]), FormOf(twice.Pages[1])), "one form for two pages");
    }

    [Fact]
    public static void WhatIsDrawnWithinSavedStatesCountsForPdfA()
    {
        // PDF/A allows 28 states in one another. A picture of 16 groups in 14 of the page has more, though neither alone has.
        PdfDocument Deep(int states)
        {
            var doc = new PdfDocument { PdfA = PdfALevel.A2u };
            doc.Info.Title = "a";
            var g = doc.AddPage().Graphics;
            for (int i = 0; i < states; i++) g.Save();
            g.DrawImage(PdfImage.FromBytes(Svg(string.Concat(Enumerable.Repeat("<svg width=\"9\" height=\"9\">", 16)) + "<rect width=\"9\" height=\"9\"/>" + string.Concat(Enumerable.Repeat("</svg>", 16)))), 0, 0, 50);
            for (int i = 0; i < states; i++) g.Restore();
            return doc;
        }
        Deep(5).ToArray();
        Assert.Contains("has 30 calls of Graphics.Save()", Assert.Throws<InvalidOperationException>(() => Deep(14).ToArray()).Message);
    }

    // ---- in a document --------------------------------------------------------------------------

    private static readonly byte[] Shadow = Svg("<rect width=\"90\" height=\"90\" fill=\"red\" filter=\"blur(1px)\"/>");

    [Fact]
    public static void AWarningIsGivenOnceForAPicture()
    {
        var doc = new Document();
        var section = doc.AddSection();
        var image = PdfImage.FromBytes(Shadow);
        section.AddParagraph("a");
        var first = section.AddImage(image, 50, altText: "a");
        section.AddImage(image, 50, altText: "a");
        section.AddPageBreak();
        section.AddImage(image, 50, altText: "a");
        var pdf = doc.Render();
        var warning = Assert.Single(doc.Warnings);
        Equal((LayoutWarningKind.ImageIncomplete, 1), (warning.Kind, warning.PageNumber));
        True(ReferenceEquals(first, warning.Source), "the first block that shows it");
        Assert.StartsWith("Page 1: The SVG picture is not shown as other programs show it, because NuxPdf leaves out: effects", warning.Message);
        Assert.Empty(pdf.Warnings);
        // Drawn at a place, the warning is in the list of the PDF. Of very many pictures the first hundred are there.
        var drawn = Drawn(image);
        drawn.Pages[0].Graphics.DrawImage(image, 0, 0, 10);
        Assert.Single(drawn.Warnings);
        for (int i = 0; i < 110; i++) drawn.Pages[0].Graphics.DrawImage(PdfImage.FromBytes(Svg($"<text font-family=\"Unknown {i}\">a</text>")), 0, 0, 10);
        Equal(101, drawn.Warnings.Count);
        Equal("More than 100 pictures of this document are not shown whole. The first 100 are listed, and the others are not.", drawn.Warnings[^1].Message);
    }

    [Fact]
    public static void ThePictureIsInTheFileOnce()
    {
        var image = PdfImage.FromFile(Asset(Path.Combine("svg", "logo.svg")));
        PdfDocument Two() { var made = Drawn(image); made.AddPage().Graphics.DrawImage(image, 0, 0, 500); return made; }
        static int Forms(PdfDocument doc) => doc.Pages.Select(page => page.Dictionary.GetDict("Resources")!.GetDict("XObject")!["UbV1"]).Distinct(ReferenceEqualityComparer.Instance).Count();
        Equal(1, Forms(RoundTrip(Two())), "forms for two pages;");
        Equal(1, Forms(RoundTrip(PdfDocument.Merge(Two(), Two()))), "forms after two were merged;");
        var twice = PdfDocument.Merge(PdfDocument.Merge(Two(), Two()), Two());
        Equal(1, Forms(RoundTrip(twice)), "forms after that was merged again;");
    }

    [Fact]
    public static void AnOpacityOfThePageIsThatOfTheWholePicture()
    {
        var image = PdfImage.FromBytes(Svg("<rect width=\"50\" height=\"50\"/><rect width=\"50\" height=\"50\" fill=\"red\"/>"));
        var doc = Drawn(image, g => g.SetOpacity(0.5));
        var form = Form(doc);
        True(form.Dictionary.GetDict("Group") is not null, "it is a group, so what is beneath in it is not seen through");
        doc = Drawn(image, g => g.DrawLine(new PdfPen(PdfColor.Black, 1) { DashPattern = [3, 3] }, 0, 0, 9, 9));
        Assert.Contains("[] 0 d", ContentOf(RoundTrip(doc).Pages[0])[..^10]);
    }

    [Fact]
    public static void ItIsRightInPdfAAndPdfUA()
    {
        var doc = new Document { Title = "a", Language = "en", PdfA = PdfALevel.A2u, PdfUA = PdfUALevel.UA1 };
        var section = doc.AddSection();
        section.AddHeading("a");
        foreach (string file in Directory.GetFiles(Asset("svg"), "*.svg")) section.AddImage(PdfImage.FromFile(file), 200, altText: "a drawing");
        doc.ToArray();
        // A title in the file is no description of what the picture is for here.
        section.AddImage(PdfImage.FromBytes(Svg("<title>Named</title><rect width=\"9\" height=\"9\"/>")), 50);
        Assert.Contains("AltText", Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message);
        // A letter that is not in the font is refused as on a page.
        foreach (string body in new[] { "<text>漢</text>", "<g opacity=\".5\"><text>漢</text></g>" })
        {
            var missing = new Document { Title = "a", PdfA = PdfALevel.A2u };
            missing.AddSection().AddImage(PdfImage.FromBytes(Svg(body)), 50, altText: "a");
            Assert.Contains("Page 1 has a character that its font lacks", Assert.Throws<InvalidOperationException>(() => missing.ToArray()).Message);
        }
    }

    [Fact]
    public static void AnRtfFileHasTheDescription()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddImage(PdfImage.FromBytes(Shadow), 50, altText: "A red square");
        section.AddTable().AddRow("").Cells[0].AddImage(PdfImage.FromBytes(Shadow), 50, altText: "Another one");
        string rtf = doc.ToRtf();
        Assert.Contains("A red square", rtf);
        Assert.Contains("Another one", rtf);
        Assert.DoesNotContain("\\pict", rtf);
    }

    [Fact]
    public static void ManyThreadsDrawTheSameBytes()
    {
        var images = Directory.GetFiles(Asset("svg"), "*.svg").Order(StringComparer.Ordinal).Select(file => PdfImage.FromFile(file)).ToList();
        byte[] Made()
        {
            var doc = new PdfDocument { Reproducible = true };
            foreach (var image in images) doc.AddPage().Graphics.DrawImage(image, 0, 0, 300);
            return doc.ToArray();
        }
        var one = Made();
        Parallel.For(0, 32, _ => True(one.AsSpan().SequenceEqual(Made()), "the same bytes on every thread"));
    }
}

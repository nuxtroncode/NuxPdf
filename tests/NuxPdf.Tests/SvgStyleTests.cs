using System.Globalization;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// How the settings of an SVG file come together (NUXPDF-245): what is given on, what is stronger, and what holds for a picture at all. Each case is two files of which a browser makes one
/// picture, so both have to come to one PDF, to the byte, and without a warning.
/// </summary>
public static class SvgStyleTests
{
    private const string Room = "viewBox=\"0 0 100 80\" width=\"200\" height=\"160\"", Box = "<rect width=\"50\" height=\"40\"/>";

    private static string Pdf(string body, string root, bool quiet = true)
    {
        var doc = SvgTests.Drawn(PdfImage.FromBytes(SvgTests.Svg(body, root)));
        if (quiet) Assert.Empty(doc.Warnings);
        return Encoding.Latin1.GetString(doc.ToArray());
    }

    private static void Same(string body, string other, string root = Room, string otherRoot = Room) => Assert.Equal(Pdf(other, otherRoot), Pdf(body, root));

    private static string Told(string body, string root = Room) => Assert.Single(SvgTests.Drawn(PdfImage.FromBytes(SvgTests.Svg(body, root))).Warnings).Message;

    /// <summary>What is drawn, with that of the first group in it.</summary>
    private static string Drawn(string body, string root)
    {
        var form = SvgTests.Named(RoundTrip(SvgTests.Drawn(PdfImage.FromBytes(SvgTests.Svg(body, root)))).Pages[0].Dictionary, "XObject", "UbV1");
        var groups = form.Dictionary.GetDict("Resources")?.GetDict("XObject");
        var inner = groups?.Entries.Select(one => groups.Get(one.Key)).OfType<PdfStream>() ?? [];
        return string.Join(" ", inner.Prepend(form).Select(one => Encoding.Latin1.GetString(one.Decode()).Replace('\n', ' ')));
    }

    // ---- what is given on ---------------------------------------------------------------------

    [Fact]
    public static void DefinitionsTakeWhatIsAroundThemInTheFile()
    {
        const string circle = "<circle cx=\"20\" cy=\"20\" r=\"9\" ", masked = "<rect width=\"50\" height=\"40\" fill=\"navy\" mask=\"url(#m)\"/>";
        // Not what is around the element that uses them.
        Same("<g fill=\"none\"><mask id=\"m\"><rect width=\"9\" height=\"9\" fill=\"white\"/>" + circle + "stroke=\"red\"/></mask></g>" + masked,
            "<mask id=\"m\"><rect width=\"9\" height=\"9\" fill=\"white\"/>" + circle + "fill=\"none\" stroke=\"red\"/></mask>" + masked);
        Same("<mask id=\"m\">" + circle + "/></mask>" + masked, "<mask id=\"m\">" + circle + "fill=\"#fff\"/></mask>" + masked, Room + " fill=\"#fff\"");
        Same("<mask id=\"m\">" + circle + "/></mask><g fill=\"red\">" + masked + "</g>", "<mask id=\"m\">" + circle + "/></mask>" + masked);
        Same("<linearGradient id=\"a\"><stop stop-color=\"currentColor\"/><stop offset=\"1\"/></linearGradient><g color=\"red\"><rect width=\"9\" height=\"9\" fill=\"url(#a)\"/></g>",
            "<linearGradient id=\"a\"><stop stop-color=\"crimson\"/><stop offset=\"1\"/></linearGradient><rect width=\"9\" height=\"9\" fill=\"url(#a)\"/>", Room + " color=\"crimson\"");
        const string hole = "<path d=\"M0 0h40v40h-40zM9 9h9v9h-9z\" ", cut = "<rect width=\"50\" height=\"40\" clip-path=\"url(#c)\"/>";
        Same("<style>.a{clip-rule:evenodd}</style><g class=\"a\"><defs><clipPath id=\"c\">" + hole + "/></clipPath></defs></g>" + cut, "<clipPath id=\"c\">" + hole + "clip-rule=\"evenodd\"/></clipPath>" + cut);
        Same("<clipPath id=\"c\">" + hole + "/></clipPath><g clip-rule=\"evenodd\">" + cut + "</g>", "<clipPath id=\"c\">" + hole + "/></clipPath>" + cut);
        // One that is not shown itself still gives what is in it, and one that is hidden leaves nothing.
        Same("<g display=\"none\"><clipPath id=\"c\">" + hole + "/></clipPath></g>" + cut, "<clipPath id=\"c\">" + hole + "/></clipPath>" + cut);
        Same("<g visibility=\"hidden\"><clipPath id=\"c\">" + hole + "/></clipPath></g>" + cut, "");
        Same("<mask id=\"m\" display=\"none\"/><clipPath id=\"c\" display=\"none\"/>" + masked + masked.Replace("mask", "clip-path").Replace("#m", "#c"), masked.Replace("mask=\"url(#m)\"", "") + masked.Replace("mask=\"url(#m)\"", ""));
    }

    [Fact]
    public static void TheCurrentColorIsThatOfWhatIsPainted()
    {
        const string red = "<rect width=\"9\" height=\"9\" fill=\"red\"/>";
        Same("<rect width=\"9\" height=\"9\" style=\"color:red\"/>", red, Room + " fill=\"currentColor\"");
        Same("<g fill=\"CurrentColor\" color=\"blue\"><g color=\"red\"><rect width=\"9\" height=\"9\"/></g></g>", red);
        Same("<g fill=\"url(#none) currentColor\"><rect width=\"9\" height=\"9\" color=\"red\"/></g>", red);
        Same("<g color=\"red\"><rect width=\"9\" height=\"9\" fill=\"currentColor\" style=\"color:currentColor\"/></g>", red);
    }

    [Theory]
    [InlineData("fill:inherit", "fill=\"red\"")]
    [InlineData("fill:unset", "fill=\"red\"")]
    [InlineData("fill:INHERIT", "fill=\"red\"")]
    [InlineData("fill:initial", "fill=\"black\"")]
    [InlineData("fill:None", "fill=\"none\"")]
    [InlineData("fill:NONE;stroke:Red;stroke-linejoin:ROUND", "fill=\"none\" stroke=\"red\" stroke-linejoin=\"round\"")]
    [InlineData("stroke:initial;opacity:inherit", "fill=\"red\"")]
    [InlineData("fill:undefined", "fill=\"red\"")]
    [InlineData("fill:var(--none, blue)", "fill=\"blue\"")]
    [InlineData("fill:var(--none, var(--neither, rgb(0, 0, 255)))", "fill=\"blue\"")]
    [InlineData("fill:light-dark(blue, white)", "fill=\"blue\"")]
    [InlineData("fill:blue ! important;fill:green", "fill=\"blue\"")]
    public static void WordsHoldInAnyCaseAndForEverySetting(string style, string attributes) =>
        Same($"<g fill=\"red\"><rect width=\"9\" height=\"9\" style=\"{style}\"/></g>", $"<g fill=\"red\"><rect width=\"9\" height=\"9\" {attributes}/></g>");

    [Fact]
    public static void WhatIsNotGivenOnCanBeAskedFor()
    {
        const string rect = "<rect width=\"9\" height=\"9\" ";
        Same("<g opacity=\".5\">" + rect + "style=\"opacity:inherit\"/></g>", "<g opacity=\".5\">" + rect + "opacity=\".5\"/></g>");
        Same("<g opacity=\".5\">" + rect + "opacity=\".2\" style=\"opacity:unset\"/></g>", "<g opacity=\".5\">" + rect + "/></g>");
        Same("<g transform=\"scale(2)\">" + rect + "style=\"transform:inherit\"/></g>", "<g transform=\"scale(4)\">" + rect + "/></g>");
    }

    // ---- style sheets -------------------------------------------------------------------------

    [Theory]
    [InlineData("@media screen{rect{fill:red}}", true)]
    [InlineData("@media all{rect{fill:red}}", true)]
    [InlineData("@media only screen, print{rect{fill:red}}", true)]
    [InlineData("@media print{rect{fill:red}}", false)]
    [InlineData("@media not print{rect{fill:red}}", true)]
    [InlineData("@media (prefers-color-scheme: dark){rect{fill:red}}", false)]
    [InlineData("@media screen and (prefers-color-scheme:light){@media all{rect{fill:red}}}", true)]
    [InlineData("@supports (fill:red){rect{fill:red}}", true)]
    [InlineData("@supports not (fill:red){rect{fill:red}}", false)]
    [InlineData("@layer a{rect{fill:red}}", true)]
    [InlineData("@layer a,b;@layer b{rect{fill:red}}@layer a{rect{fill:blue}}", true)]
    [InlineData("rect{fill:red}@layer a{#r{fill:blue}}", true)]
    [InlineData("@layer a{rect{fill:red!important}}#r{fill:blue!important}", true)]
    [InlineData("@charset \"x\";@font-face{font-family:x;src:url(x)}rect{fill:red}", true)]
    [InlineData("@import url(https://fonts.example.com/x);rect{fill:red}", true)]
    [InlineData("rect{fill:red}g rect{cursor:pointer}g>circle{fill:blue}rect:hover{fill:blue}", true)]
    [InlineData(":root{fill:red}", true)]
    [InlineData("rect{content:\"}\";fill:red}", true)]
    [InlineData("<!-- rect{fill:red} -->", true)]
    public static void RulesHoldAsForAPictureOnAScreen(string sheet, bool red) =>
        Same($"<style>{sheet.Replace("<", "&lt;")}</style><g><rect id=\"r\" width=\"9\" height=\"9\"/></g>", $"<g><rect id=\"r\" width=\"9\" height=\"9\"{(red ? " fill=\"red\"" : "")}/></g>");

    [Theory]
    [InlineData("@media (min-width:9px){rect{fill:red}}", "rules of its style sheet that are not for every case (\"@media (min-width:9px)\")")]
    [InlineData("@container (width > 9px){rect{fill:red}}", "rules of its style sheet that are not for every case (\"@container")]
    [InlineData("@supports (fill:red) and (x:y){rect{fill:red}}", "rules of its style sheet that are not for every case (\"@supports")]
    [InlineData("@import \"a.css\";", "a style sheet in another file (@import)")]
    [InlineData("g rect{fill:red}", "ask for more than an element, a class or an id (\"g rect\")")]
    [InlineData("rect:first-child{fill:red}", "ask for more than an element, a class or an id (\"rect:first-child\")")]
    [InlineData("[id]{fill:red}", "ask for more than an element, a class or an id (\"[id]\")")]
    [InlineData("rect{g{fill:red}}", "rules of its style sheet that are inside others (\"rect\")")]
    public static void RulesThatAreNotReadAreToldWhereTheyCouldHold(string sheet, string says)
    {
        Assert.Contains(says, Told($"<style>{sheet}</style><g><rect id=\"r\" width=\"9\" height=\"9\"/></g>"));
        // For an element that is not there, or a style that changes nothing, there is nothing to tell.
        if (!sheet.StartsWith("@import", StringComparison.Ordinal) && !sheet.StartsWith('[')) Same($"<style>{sheet.Replace("rect", "circle")}</style>" + Box, Box);
        if (!sheet.Contains("{g")) Same($"<style>{sheet.Replace("fill:red", "cursor:pointer").Replace("@import \"a.css\";", "")}</style>" + Box, Box);
    }

    [Fact]
    public static void TheShortFormOfAFontIsAsStrongAsItsParts()
    {
        const string text = "<text y=\"9\" ";
        Same(text + "font-family=\"Courier New\" font-weight=\"bold\" font-size=\"30\" style=\"font:italic 12px/1.5 Arial, serif\">a</text>", text + "font-family=\"Arial\" font-style=\"italic\" font-size=\"12\">a</text>");
        Same(text + "style=\"font:italic 12px Arial;font-style:normal\">a</text>", text + "font-family=\"Arial\" font-size=\"12\">a</text>");
        // Without a size, or with one that has no unit, it is none.
        Same(text + "font-family=\"Arial\" style=\"font:bold 12 Tinos\">a</text>", text + "font-family=\"Arial\">a</text>");
        // The usual size of letters that are all as wide is 13 pixels.
        Same(text + "style=\"font-family:monospace\">a</text>", text + "font-family=\"Courier New\" font-size=\"13\">a</text>");
        Same("<g font-size=\"200%\">" + text + "font-family=\"monospace\">a</text></g>", text + "font-family=\"Courier New\" font-size=\"26\">a</text>");
        Same(text + "font-family=\"monospace\" font-size=\"16\">a</text>", text + "font-family=\"Courier New\">a</text>");
        Same(text + "font-family=\"Arial\" style=\"text-transform:capitalize\">it's a-b (c) x.y 5t he<tspan>re</tspan></text>", text + "font-family=\"Arial\">It's A-B (C) X.y 5t He<tspan>re</tspan></text>");
    }

    // ---- lengths, places and transformations --------------------------------------------------

    [Theory]
    [InlineData("10vw", 20)]
    [InlineData("10vh", 16)]
    [InlineData("10vmin", 16)]
    [InlineData("10VMAX", 20)]
    [InlineData("2rem", 40)]
    [InlineData("2em", 20)]
    [InlineData("2ex", 10)]
    [InlineData("3PX", 3)]
    public static void UnitsAreOfTheWholePictureOrOfAFont(string length, int width) =>
        Same($"<g font-size=\"10\"><rect width=\"{length}\" height=\"9\"/></g>", $"<rect width=\"{width}\" height=\"9\"/>", Room + " font-size=\"20\"");

    [Theory]
    [InlineData("transform:translateX(5em)", "translate(80 0)")]
    [InlineData("transform:translate(10%, 10%) scale(50%)", "translate(10 8) scale(.5)")]
    [InlineData("transform:rotate(.25turn)", "rotate(90)")]
    [InlineData("transform:rotateZ(90deg) skewY(45deg)", "rotate(90) skewY(45)")]
    [InlineData("transform:matrix(1,0,0,1,5,6)", "translate(5 6)")]
    [InlineData("translate:5px 6px;rotate:90deg;scale:2 1;transform:translateY(3px)", "translate(5 6) rotate(90) scale(2 1) translate(0 3)")]
    [InlineData("rotate:z 90deg;scale:50%", "rotate(90) scale(.5)")]
    [InlineData("transform:rotate(90deg);transform-origin:20px 10px", "rotate(90 20 10)")]
    [InlineData("transform:rotate(90deg);transform-origin:center", "rotate(90 50 40)")]
    [InlineData("transform:rotate(90deg);transform-origin:bottom left", "rotate(90 0 80)")]
    [InlineData("transform:rotate(90deg);transform-origin:top", "rotate(90 50 0)")]
    [InlineData("transform:rotate(90deg);transform-box:fill-box;transform-origin:50% 50%", "rotate(90 20 20)")]
    [InlineData("transform:rotate(90deg) translate(5px, 6px", "")]
    [InlineData("transform:rotate(90)", "")]
    [InlineData("transform:translate(9 9)", "")]
    public static void ATransformationCanBeInAStyle(string style, string attribute)
    {
        Same($"<rect x=\"10\" y=\"10\" width=\"20\" height=\"20\" style=\"{style}\"/>", $"<rect x=\"10\" y=\"10\" width=\"20\" height=\"20\" transform=\"{attribute}\"/>");
        // A group, a clipPath and a gradient can have one too.
        Same($"<g style=\"{style}\"><rect x=\"10\" y=\"10\" width=\"20\" height=\"20\"/></g>", $"<rect x=\"10\" y=\"10\" width=\"20\" height=\"20\" transform=\"{attribute}\"/>");
        const string cut = "<rect width=\"50\" height=\"40\" clip-path=\"url(#c)\"/>";
        if (!style.Contains("fill-box")) Same($"<clipPath id=\"c\" style=\"{style}\"><circle r=\"9\"/></clipPath>" + cut, $"<clipPath id=\"c\" transform=\"{attribute}\"><circle r=\"9\"/></clipPath>" + cut);
    }

    [Theory]
    [InlineData("rotate(20) foo(3)")]
    [InlineData("translate(5px 5px)")]
    [InlineData("ROTATE(20)")]
    [InlineData("translate(5")]
    [InlineData("none")]
    public static void ATransformationWithAMistakeIsNone(string transform) => Same($"<rect width=\"9\" height=\"9\" transform=\"{transform}\"/>", "<rect width=\"9\" height=\"9\"/>");

    [Fact]
    public static void TheWholePictureIsTurnedAroundItsMiddleAndEndsAtItsEdge()
    {
        const string turned = "transform=\"translate(200 160) scale(-1)\" transform-origin=\"0 0\"";
        Same(Box, Box, Room + " style=\"transform:rotate(180deg)\"", Room + " style=\"rotate:.5turn\"");
        Same(Box, Box, Room + " transform=\"scale(-1)\"", Room + " " + turned);
        Assert.Contains("0 0 m 1000 0 l 1000 800 l 0 800 l h W n", Drawn(Box, Room + " transform=\"translate(0)\" style=\"translate:0;scale:1\"").Replace("-0", "0") + Drawn(Box, Room + " transform-origin=\"0 0\" transform=\"scale(.5)\"").Replace("500", "1000").Replace("400", "800"));
        // The color behind it stays, however it is moved, faded, cut out, hidden or not shown.
        const string paper = " style=\"background:#fed", drawn = "<rect width=\"100\" height=\"80\" fill=\"#fed\"/>";
        foreach (string more in new[] { "", ";opacity:.5", ";transform:rotate(20deg)", ";visibility:hidden", ";display:none", ";clip-path:url(#c)" }) Same("<clipPath id=\"c\"/>", drawn, Room + paper + more + "\"");
        Same(Box, Box, Room + " display=\"none\"");
        // A mask or an area that is cut out is in pixels too.
        Assert.Contains("0 0 m 100 0 l 100 50 l 0 50 l h W n", Drawn("<clipPath id=\"c\"><rect width=\"20\" height=\"10\"/></clipPath>" + Box, Room + " clip-path=\"url(#c)\""));
        Assert.Contains("0 0 m 500 0 l 500 800 l 0 800 l h W n", Drawn("<clipPath id=\"c\" clipPathUnits=\"objectBoundingBox\"><rect width=\".5\" height=\"1\"/></clipPath>" + Box, Room + " clip-path=\"url(#c)\""));
    }

    [Fact]
    public static void WhatIsInAPictureOfItsOwnBeginsWhereThatIs()
    {
        const string cut = "<clipPath id=\"c\"><rect width=\"5\" height=\"5\"/></clipPath>";
        // What is cut out of a use, or of a picture in the picture, is in the coordinates of what is in it.
        Same(cut + "<defs><rect id=\"r\" width=\"9\" height=\"9\"/></defs><use href=\"#r\" x=\"20\" y=\"10\" clip-path=\"url(#c)\"/>", cut + "<g transform=\"translate(20 10)\" clip-path=\"url(#c)\"><rect width=\"9\" height=\"9\"/></g>");
        // A percentage in shares of a shape is still of the picture.
        Same("<mask id=\"m\" maskContentUnits=\"objectBoundingBox\"><rect width=\".5%\" height=\"1\" fill=\"white\"/></mask><rect width=\"50\" height=\"40\" mask=\"url(#m)\"/>", "<mask id=\"m\" maskContentUnits=\"objectBoundingBox\"><rect width=\".5\" height=\"1\" fill=\"white\"/></mask><rect width=\"50\" height=\"40\" mask=\"url(#m)\"/>");
        Same("<clipPath id=\"m\" clipPathUnits=\"objectBoundingBox\"><rect width=\".5%\" height=\"1\"/></clipPath><rect width=\"50\" height=\"40\" clip-path=\"url(#m)\"/>", "<clipPath id=\"m\"><rect width=\"25\" height=\"40\"/></clipPath><rect width=\"50\" height=\"40\" clip-path=\"url(#m)\"/>");
        Same("<svg x=\"5\" width=\"20\" height=\"20\" style=\"x:9px;width:40px\">" + Box + "</svg>", "<svg x=\"5\" width=\"20\" height=\"20\">" + Box + "</svg>");
        Same("<defs><symbol id=\"s\" x=\"5\" y=\"6\" width=\"20\" height=\"20\">" + Box + "</symbol></defs><use href=\"#s\"/>", "<svg x=\"5\" y=\"6\" width=\"20\" height=\"20\">" + Box + "</svg>");
        Same("<ellipse rx=\"9\" ry=\"5\" style=\"ry:auto\"/>", "<ellipse rx=\"9\" ry=\"9\"/>");
        Same("<path d=\"M0 0h9\" style=\"d:path('M0 0h9v9z')\"/>", "<path d=\"M0 0h9v9z\"/>");
    }

    [Fact]
    public static void AWordThatSaysWhereItStandsDoesNotMoveByTheRoomBeforeIt() =>
        Same("<text style=\"word-spacing:5px\"><tspan>a </tspan><tspan x=\"50\">b</tspan></text>", "<text><tspan>a </tspan><tspan x=\"50\">b</tspan></text>");

    [Fact]
    public static void BlanksAreKeptByATextAndNotByWhatIsAroundIt()
    {
        Same("<g style=\"white-space:pre\"><text>a   b</text></g>", "<g><text>a b</text></g>");
        Assert.NotEqual(Pdf("<text style=\"white-space:pre\">a   b</text>", Room), Pdf("<text>a b</text>", Room));
    }

    [Fact]
    public static void APictureThatSaysItIsNotShownStillTellsWhatIsLeftOut() =>
        Assert.Contains("border", Told(Box, Room + " style=\"display:none;border:1px solid red\""));

    [Fact]
    public static void AnOutlineThatDoesNotGrowIsToldOnlyWhereItWouldGrow()
    {
        const string line = "<path d=\"M0 0h9v9\" stroke=\"red\" vector-effect=\"non-scaling-stroke\"/>", grown = "outlines that do not grow with the picture (vector-effect)";
        const string alike = "width=\"200\" height=\"160\" viewBox=\"0 0 200 160\"";
        IReadOnlyList<PdfWarning> Of(string body, string root) => SvgTests.Drawn(PdfImage.FromBytes(SvgTests.Svg(body, root))).Warnings;
        Assert.Empty(Of(line + $"<g transform=\"translate(5 5) rotate(30)\">{line}</g>", alike));
        Assert.Contains(grown, Assert.Single(Of($"<g transform=\"scale(2)\">{line}</g>", alike)).Message);
        Assert.Contains(grown, Assert.Single(Of($"<g transform=\"scale(2 .5)\">{line}</g>", alike)).Message);
        Assert.Contains(grown, Assert.Single(Of(line, alike.Replace("0 0 200 160", "0 0 100 80"))).Message);
    }

    [Fact]
    public static void WhatIsPressedFlatPaintsNothing()
    {
        foreach (string how in new[] { "gradientTransform=\"scale(0)\"", "style=\"scale:0\"" })
            Same($"<linearGradient id=\"a\" {how}><stop/><stop offset=\"1\" stop-color=\"red\"/></linearGradient><rect width=\"9\" height=\"9\" fill=\"url(#a)\"/>", "");
        // A gradient has no size of its own to be turned around.
        string Turned(string style) => $"<linearGradient id=\"a\" gradientTransform=\"rotate(30)\" {style}><stop/><stop offset=\"1\" stop-color=\"red\"/></linearGradient><rect x=\"5\" y=\"4\" width=\"9\" height=\"9\" fill=\"url(#a)\"/>";
        Same(Turned("style=\"transform-box:fill-box;transform-origin:50% 50%\""), Turned(""));
        string picture = "<image href=\"data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(Asset("logo.png"))) + "\" ";
        // The file is twice as wide as high.
        Same(picture + "width=\"40\"/>", picture + "width=\"40\" height=\"20\"/>");
        Same(picture + "height=\"20\" style=\"width:auto\"/>", picture + "width=\"40\" height=\"20\"/>");
        Assert.Contains("(clip-path)", Told("<clipPath id=\"c\" style=\"clip-path:circle(5px)\"><rect width=\"9\" height=\"9\"/></clipPath><rect width=\"9\" height=\"9\" clip-path=\"url(#c)\"/>"));
    }

    // ---- outlines and colors ------------------------------------------------------------------

    [Fact]
    public static void DashesAreInTheLengthThatTheFileGivesAShape()
    {
        // A ring of a chart: a quarter of 100, whatever the length of the circle is.
        const string ring = "<circle cx=\"20\" cy=\"20\" r=\"15\" fill=\"none\" stroke=\"red\" ";
        double around = 2 * Math.PI * 15;
        AreNear([around / 4, around * 3 / 4, around / 4], DashesOf(ring + "pathLength=\"100\" stroke-dasharray=\"25 75\" stroke-dashoffset=\"25\"/>"));
        foreach (var (shape, length) in new[] { ("<path d=\"M0 0h30v40\"", 70.0), ("<line x2=\"30\" y2=\"40\"", 50), ("<rect width=\"30\" height=\"20\"", 100), ("<polygon points=\"0 0 30 0 30 40\"", 120), ("<polyline points=\"0 0 30 0 30 40\"", 70), ("<path d=\"M0 0Q15 0 30 0M0 9h20\"", 50) })
            AreNear([length / 10, length / 10, length / 20], DashesOf(shape + " stroke=\"red\" pathLength=\"10\" stroke-dasharray=\"1\" stroke-dashoffset=\".5\"/>"));
        // A curve is as long as it is, and not as the way over its points: this one is 1.1478 times as long as it is wide.
        AreNear([45.91, 45.91, 0], DashesOf("<path d=\"M0 0Q20 20 40 0\" stroke=\"red\" pathLength=\"1\" stroke-dasharray=\"1\"/>"));
        // A share is of the picture that the shape is in, and not of the one where it was given.
        AreNear([1, 1, 0.5], DashesOf("<g stroke-dasharray=\"10%\" stroke-dashoffset=\"5%\"><svg width=\"50\" height=\"50\" viewBox=\"0 0 10 10\"><line x2=\"9\" stroke=\"red\"/></svg></g>", 50));
        // In a length of 0 there are none, and one below it is none.
        Same("<line x2=\"30\" stroke=\"red\" stroke-dasharray=\"3\" pathLength=\"0\"/>", "<line x2=\"30\" stroke=\"red\"/>");
        Same("<line x2=\"30\" stroke=\"red\" stroke-dasharray=\"3\" pathLength=\"-5\"/>", "<line x2=\"30\" stroke=\"red\" stroke-dasharray=\"3\"/>");
    }

    /// <summary>The dashes of the first line and what they begin with, in coordinates of the file.</summary>
    private static double[] DashesOf(string body, double scale = 10)
    {
        var form = SvgTests.Named(RoundTrip(SvgTests.Drawn(PdfImage.FromBytes(SvgTests.Svg(body, Room)))).Pages[0].Dictionary, "XObject", "UbV1");
        string all = Encoding.Latin1.GetString(form.Decode()).Replace('\n', ' ');
        return [.. all[(all.IndexOf('[') + 1)..all.IndexOf(" d ", StringComparison.Ordinal)].Replace("]", "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(one => double.Parse(one, CultureInfo.InvariantCulture) / scale)];
    }

    private static void AreNear(double[] expected, double[] dashes) =>
        True(expected.Length == dashes.Length && expected.Zip(dashes).All(pair => Math.Abs(pair.First - pair.Second) < 0.01 + pair.First / 2000), $"dashes of {string.Join(" ", expected)}, and not {string.Join(" ", dashes)}");

    [Fact]
    public static void ColorsInAnotherFileAreReplacedAndTold()
    {
        foreach (string address in new[] { "other.svg#g", "https://example.com/a.svg#g" })
        {
            string shape = $"<rect width=\"9\" height=\"9\" fill=\"url({address}) red\"/>";
            Assert.Contains("colors that are in another file (fill, stroke)", Told(shape));
            Assert.Contains("1 0 0 rg", Encoding.Latin1.GetString(SvgTests.Named(RoundTrip(SvgTests.Drawn(PdfImage.FromBytes(SvgTests.Svg(shape)))).Pages[0].Dictionary, "XObject", "UbV1").Decode()));
        }
    }

    [Theory]
    [InlineData("<flowRoot><flowPara>a</flowPara></flowRoot>", "what the element flowRoot shows")]
    [InlineData("<text rotate=\"20\">a</text>", "letters that are turned one by one (rotate)")]
    [InlineData("<text><tspan clip-path=\"url(#c)\">a</tspan></text><clipPath id=\"c\"/>", "parts of a text that are cut out or masked by themselves (clip-path, mask)")]
    [InlineData("<g style=\"fill:var(--a)\"/><g style=\"--a:red\"/>", "values of variables (var)")]
    [InlineData("<style>@font-face{font-family:Arial;src:url(data:font/woff2;base64,AAAA)}</style><text font-family=\"Arial\">a</text>", "the font Arial is not there")]
    [InlineData("<g style=\"stroke-width:made\"/>", "a value that NuxPdf does not know (in stroke-width)")]
    public static void WhatIsNewOrStrangeIsTold(string body, string says) => Assert.Contains(says, Told(body));

    [Fact]
    public static void AWholePictureWithoutItsMaskIsTold() => Assert.Contains("masks that are no mask element of the file (mask)", Told(Box, Room + " mask=\"url(#none)\""));
}

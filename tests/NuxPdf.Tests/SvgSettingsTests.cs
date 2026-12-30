using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// What an SVG file can say of how it looks, gone through by name (NUXPDF-245). The guide promises that the warning names all that is left out. So each setting is either drawn, or changes
/// nothing in a picture, or is told, and there is no fourth kind. Which of them change a picture was found out by giving each of them to every kind of element in a browser.
/// </summary>
public static class SvgSettingsTests
{
    public enum Kind { Drawn, Harmless, Told }

    // A picture with one element of each kind, each of which can be given something.
    private static string Picture(string of, string attributes, string sheet = "")
    {
        string A(string element) => element == of ? " \u0001" + attributes : "";
        string all = $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 80\" width=\"200\" height=\"160\"{A("root")}><style>{sheet}</style><defs><linearGradient id=\"l\"{A("gradient")}><stop stop-color=\"red\"{A("stop")}/><stop offset=\"1\" stop-color=\"blue\"/></linearGradient>"
            + $"<mask id=\"m\"{A("mask")}><rect width=\"60\" height=\"60\" fill=\"gray\"/></mask><clipPath id=\"c\"><path d=\"M0 0h30v30h-30zM5 5h20v20h-20z\"{A("cut")}/></clipPath><marker id=\"k\"/><filter id=\"f\"/><rect id=\"q\" width=\"5\" height=\"5\"/></defs>"
            + $"<style>@keyframes turn{{to{{rotate:1turn}}}}</style><g{A("g")}><path d=\"M5 5h30v30h-30zM10 10h20v20h-20zM40 5l9 5 5 9\" stroke=\"teal\" stroke-width=\"2\" stroke-dasharray=\"3\"{A("path")}/><rect x=\"40\" y=\"40\" width=\"20\" height=\"15\" rx=\"2\" fill=\"url(#l)\"{A("rect")}/></g>"
            + $"<circle cx=\"70\" cy=\"20\" r=\"9\"{A("circle")}/><rect x=\"3\" y=\"50\" width=\"20\" height=\"20\" mask=\"url(#m)\"/><rect x=\"2\" width=\"20\" height=\"20\" clip-path=\"url(#c)\"/><svg x=\"70\" y=\"40\" width=\"9\" height=\"9\"{A("inner")}><rect width=\"20\" height=\"5\"/></svg>"
            + $"<use href=\"#q\" x=\"80\"{A("use")}/><text x=\"5\" y=\"70\" font-family=\"Arial\" font-size=\"9\"{A("text")}>two  words <tspan{A("tspan")}>in</tspan></text></svg>";
        // What is given stands in place of what the element has.
        string name = " " + attributes.Split('=')[0] + "=\"";
        return Regex.Replace(all, "<[^<>]*\u0001[^<>]*>", tag => { var parts = tag.Value.Split('\u0001'); int at = parts[0].IndexOf(name, StringComparison.Ordinal); return (at < 0 ? parts[0] : parts[0].Remove(at, parts[0].IndexOf('"', at + name.Length) + 1 - at)) + parts[1]; });
    }

    private static readonly Lazy<string> Plain = new(() => Shown("", "", []));

    private static string Shown(string of, string attributes, List<string> warnings, string sheet = "")
    {
        var doc = SvgTests.Drawn(PdfImage.FromBytes(Encoding.UTF8.GetBytes(Picture(of, attributes, sheet))));
        warnings.AddRange(doc.Warnings.Select(warning => warning.Message));
        return Encoding.Latin1.GetString(doc.ToArray());
    }

    private static void Check(Kind kind, string of, string attributes, string sheet = "")
    {
        var warnings = new List<string>();
        bool same = Shown(of, attributes, warnings, sheet) == Plain.Value;
        string what = $"{attributes}{sheet} on {of}: {(same ? "the same picture" : "another picture")}; {string.Join("; ", warnings)}";
        if (kind == Kind.Told) Assert.True(warnings.Count == 1, "is told: " + what);
        else Assert.True(warnings.Count == 0 && same == (kind == Kind.Harmless), (kind == Kind.Drawn ? "is drawn: " : "changes nothing and is not told: ") + what);
    }

    // The presentation attributes of SVG 1.1 and SVG 2 and the attributes of shapes, text, gradients and masks: kind, element, attribute, value.
    private const string GivenAsAttribute = """
        Told tspan alignment-baseline middle
        Told text baseline-shift super
        Harmless rect baseline-shift super
        Harmless g clip rect(0,0,1,1)
        Drawn path clip-path url(#c)
        Told rect clip-path circle(5px)
        Drawn cut clip-rule evenodd
        Harmless path color red
        Told gradient color-interpolation linearRGB
        Told mask color-interpolation linearRGB
        Harmless g color-interpolation-filters sRGB
        Harmless g color-profile auto
        Harmless g color-rendering optimizeSpeed
        Harmless g cursor pointer
        Drawn text direction rtl
        Harmless rect direction rtl
        Drawn rect display none
        Drawn g display NONE
        Told text dominant-baseline middle
        Harmless rect dominant-baseline middle
        Harmless g enable-background new
        Drawn path fill red
        Drawn path fill None
        Drawn path fill-opacity .5
        Drawn path fill-rule evenodd
        Told rect filter url(#f)
        Told rect filter blur(2px)
        Harmless rect filter url(#nothing)
        Harmless g flood-color red
        Harmless g flood-opacity .5
        Drawn text font-size 20
        Drawn text font-family serif
        Told text font-family Nowhere
        Told text font-size-adjust .7
        Told text font-stretch condensed
        Drawn text font-style italic
        Told text font-variant small-caps
        Drawn tspan font-weight bold
        Harmless text glyph-orientation-horizontal 90
        Harmless text glyph-orientation-vertical 90
        Harmless g image-rendering optimizeSpeed
        Harmless text kerning 5
        Drawn text letter-spacing 2
        Harmless g lighting-color red
        Told path marker-start url(#k)
        Told path marker-mid url(#k)
        Told g marker-end url(#k)
        Harmless rect marker-end url(#k)
        Harmless path marker-end url(#nothing)
        Drawn rect mask url(#m)
        Drawn mask mask-type alpha
        Drawn g opacity .5
        Drawn inner overflow visible
        Harmless g overflow visible
        Drawn path paint-order stroke
        Harmless g pointer-events none
        Harmless path shape-rendering auto
        Drawn stop stop-color green
        Drawn stop stop-opacity .5
        Drawn path stroke red
        Drawn path stroke-dasharray 5,2
        Drawn path stroke-dashoffset 2
        Drawn path stroke-linecap round
        Drawn path stroke-linejoin bevel
        Drawn path stroke-miterlimit 1
        Drawn path stroke-opacity .5
        Drawn path stroke-width 20%
        Drawn text text-anchor end
        Told text text-decoration underline
        Harmless g text-decoration underline
        """ + "\n" + """
        Told root text-decoration underline
        Harmless rect text-decoration underline
        Harmless text text-overflow ellipsis
        Harmless text text-rendering optimizeLegibility
        Drawn rect transform rotate(20)
        Drawn gradient gradientTransform rotate(20)
        Harmless gradient transform rotate(20)
        Harmless rect transform rotate(20deg)
        Harmless rect transform-origin center
        Harmless text unicode-bidi embed
        Told text unicode-bidi bidi-override
        Told path vector-effect non-scaling-stroke
        Harmless rect vector-effect non-scaling-stroke
        Harmless g vector-effect non-scaling-stroke
        Drawn g visibility hidden
        Drawn text word-spacing 5
        Told text writing-mode tb
        Harmless text writing-mode lr-tb
        Drawn rect x 5
        Drawn rect y 5
        Drawn rect width 5
        Drawn rect height 5vh
        Told rect width 5ch
        Drawn rect rx 5
        Drawn rect ry 5
        Drawn circle cx 5
        Drawn circle cy 5
        Drawn circle r 5
        Drawn path d M0,0h5v5
        Drawn path pathLength 10
        Harmless circle pathLength 10
        Drawn gradient x1 .5
        Drawn gradient y1 .5
        Drawn gradient x2 .5
        Drawn gradient y2 .5
        Drawn gradient gradientUnits userSpaceOnUse
        Told gradient spreadMethod reflect
        Drawn mask maskUnits userSpaceOnUse
        Drawn mask maskContentUnits objectBoundingBox
        Drawn mask x 0
        Drawn inner viewBox 0,0,20,20
        Harmless inner preserveAspectRatio none
        Drawn text dx 5
        Drawn text dy 5
        Told text rotate 20
        Harmless text rotate 0
        Told text textLength 50
        Harmless text lengthAdjust spacingAndGlyphs
        Told g systemLanguage de
        Drawn g requiredExtensions http://example.com/a
        Harmless g requiredFeatures http://example.com/a
        Harmless g tabindex 1
        Harmless g data-name mix-blend-mode
        Harmless text text-transform uppercase
        Harmless g mix-blend-mode multiply
        Harmless root background red
        """;

    // Settings of a style, those of the text and picture modules of CSS among them, as they are written in one: kind, element, setting.
    private const string GivenInAStyle = """
        Told g -webkit-clip-path:circle(5px)
        Told text -webkit-text-security:disc
        Harmless text -webkit-font-smoothing:antialiased
        Harmless g -inkscape-stroke:none
        Harmless g align-items:center
        Told tspan alignment-baseline:middle
        Told rect animation:turn 2s
        Told rect animation-name:turn
        Harmless rect animation-duration:2s
        Harmless g aspect-ratio:1
        Harmless g backdrop-filter:blur(2px)
        Drawn root background:#eee
        Told root background:linear-gradient(red,blue)
        Drawn root background-color:red
        Told root background-image:url(a.png)
        Harmless rect background:red
        Harmless root background-size:cover
        Told text baseline-shift:super
        Harmless g block-progression:tb
        Told root border:1px solid red
        Told root border-radius:5px
        Harmless rect border:1px solid red
        Harmless root border:none
        Told root box-shadow:1px 1px red
        Harmless root box-shadow:none
        Harmless g box-shadow:1px 1px red
        Told root color-scheme:dark
        Told root color-scheme:only dark
        Harmless root color-scheme:light dark
        Harmless g color-scheme:dark
        Told root zoom:1.5
        Harmless root zoom:1
        Harmless g zoom:2
        Harmless root position:absolute
        Harmless root top:5px
        Told root position:absolute;top:5px
        Told root left:-3px;position:relative
        Harmless root position:absolute;top:0;left:0px
        Harmless root position:static;top:5px
        Told root position:absolute;inset:0 5px
        Harmless g position:absolute;top:5px
        Harmless root max-width:50px
        Told root scrollbar-gutter:stable
        Told root -webkit-box-reflect:right
        Harmless root box-sizing:border-box
        Drawn path clip-path:url(#c)
        Told rect clip-path:inset(3px)
        Drawn cut clip-rule:evenodd
        Harmless g color-scheme:light dark
        Told root content-visibility:hidden
        Harmless g cursor:pointer
        Drawn circle cx:5px
        Drawn path d:path("M0 0h5v5")
        Drawn path d:none
        Drawn text direction:rtl
        Drawn rect display:none
        Harmless rect display:block
        Told text dominant-baseline:hanging
        Drawn path fill:Red
        Told path fill:color(display-p3 1 0 0)
        Harmless path fill:initial
        Harmless path fill:undefined
        Drawn path fill-opacity:50%
        Drawn path fill-rule:evenodd
        Told rect filter:drop-shadow(1px 1px red)
        Drawn text font:bold 12px/1.5 Arial
        Told text font:condensed 12px Arial
        Told text font-feature-settings:"smcp"
        Harmless text font-feature-settings:normal
        Harmless text font-kerning:normal
        Drawn text font-size:20px
        Drawn text font-size:x-large
        Told text font-size-adjust:.7
        Told text font-stretch:expanded
        Drawn text font-style:oblique
        Harmless text font-synthesis:none
        Told text font-variant:small-caps
        Told text font-variant-caps:small-caps
        Told text font-variant-numeric:oldstyle-nums
        Told text font-variation-settings:"wght" 700
        Drawn text font-weight:700
        Drawn rect height:5px
        Harmless g isolation:isolate
        """ + "\n" + """
        Drawn text letter-spacing:.1em
        Harmless text line-height:2
        Told root margin:5px
        Harmless rect margin:5px
        Harmless root margin:0 auto
        Told path marker:url(#k)
        Harmless path marker:none
        Drawn rect mask:url(#m)
        Told rect mask:linear-gradient(red,blue)
        Told rect mask-image:linear-gradient(red,blue)
        Drawn mask mask-type:alpha
        Told g mix-blend-mode:multiply
        Harmless g mix-blend-mode:normal
        Told rect offset-path:path("M0 0h9")
        Drawn g opacity:50%
        Told rect outline:1px solid red
        Harmless rect outline:none
        Drawn inner overflow:visible
        Told root padding:5px
        Drawn path paint-order:stroke fill
        Harmless g position:absolute
        Drawn rect rotate:20deg
        Drawn rect scale:.5
        Harmless path shape-rendering:auto
        Drawn stop stop-color:green
        Drawn path stroke:red
        Drawn path stroke-dasharray:5px 2px
        Drawn path stroke-width:1mm
        Harmless text text-align:center
        Drawn text text-anchor:middle
        Told text text-decoration:underline
        Told text text-decoration-line:line-through
        Harmless text text-decoration-color:red
        Told text text-shadow:1px 1px red
        Drawn text text-transform:uppercase
        Told text text-transform:full-width
        Drawn rect transform:translateX(5em)
        Drawn rect transform:rotate(.1turn)
        Drawn rect transform:translate(5px, 10%) scale(50%)
        Told rect transform:rotateX(20deg)
        Harmless rect transform:rotate(20)
        Harmless rect transform-origin:center
        Harmless rect transform-box:fill-box
        Harmless g transition:all 1s
        Drawn rect translate:5px
        Harmless g user-select:none
        Told path vector-effect:non-scaling-stroke
        Harmless path vector-effect:non-rotation
        Harmless text vertical-align:middle
        Drawn text white-space:pre
        Told rect width:calc(5px + 1px)
        Drawn rect width:10%
        Harmless g will-change:transform
        Drawn text word-spacing:5px
        Told text writing-mode:vertical-rl
        Drawn rect x:5px
        Harmless g z-index:5
        Told g made-up:5
        Harmless g made-up:none
        Harmless g --made-up:5
        Harmless rect animation:other 2s
        Drawn text letter-spacing:10%
        Drawn rect inline-size:5px
        Told rect width:max-content
        Drawn inner overflow-inline:visible
        Harmless rect mask-size:5px
        Harmless rect outline:red
        Harmless rect outline-width:5px
        Told rect outline-style:auto
        Harmless root border:5px red
        Told root border-top:1px dashed red
        Told root margin-left:5px
        Harmless root margin-right:5px
        Harmless rect content-visibility:hidden
        Told rect -webkit-mask-box-image:linear-gradient(red,blue)
        Told gradient offset:path("M0 0h9")
        Harmless rect offset:12px
        Harmless text text-decoration:2px red
        Harmless rect transform-box:stroke-box
        """;

    private static IEnumerable<string[]> Lines(string all, int parts) => all.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(' ', parts));

    [Fact]
    public static void EveryAttributeIsDrawnOrHarmlessOrTold()
    {
        Assert.All(Lines(GivenAsAttribute, 4), line => Check(Enum.Parse<Kind>(line[0]), line[1], $"{line[2]}=\"{line[3]}\""));
    }

    [Fact]
    public static void EverySettingOfAStyleIsDrawnOrHarmlessOrTold()
    {
        Assert.All(Lines(GivenInAStyle, 3), line =>
        {
            Check(Enum.Parse<Kind>(line[0]), line[1], $"style=\"{line[2].Replace("\"", "'")}\"");
            Check(Enum.Parse<Kind>(line[0]), line[1], "class=\"a\"", $".a{{{line[2]}}}");
        });
    }
}

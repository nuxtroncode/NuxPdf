using System.Collections.Frozen;
using System.Globalization;

namespace NuxPdf.Imaging.Vector;

// How things look: the attributes of an element, and what style sheets say of it.
internal sealed partial class SvgReader
{
    private enum PaintKind { None, Color, Reference }
    /// <summary>
    /// What a shape is painted with. For a reference, <paramref name="Color"/> is what is taken where the element is no gradient, with an opacity of 0 where there is none.
    /// With <paramref name="IsCurrent"/> it is the color of the element that is painted, which need not be the one that has this setting (CSS Color 4, 9.2).
    /// </summary>
    private readonly record struct Paint(PaintKind Kind, PdfColor Color, double Opacity, SvgElement? Element, bool IsCurrent = false);

    /// <summary>Where something is not as it was asked for, so that it is only told where that makes a difference.</summary>
    private enum Where
    {
        /// <summary>The element that asks for it, whatever that is.</summary>
        Here,
        /// <summary>The element, when it is drawn.</summary>
        Drawn,
        /// <summary>The outline of the element.</summary>
        Outline,
        /// <summary>Lines in the element, or in one inside it.</summary>
        Lines,
        /// <summary>Text in the element, or in one inside it.</summary>
        Text,
    }

    private sealed record Note(string Setting, string Message, Where Where);

    /// <summary>What an element has, and gives on to those inside it.</summary>
    private sealed class Style
    {
        public Paint Fill = new(PaintKind.Color, PdfColor.Black, 1, null), Stroke;
        public double FillOpacity = 1, StrokeOpacity = 1, StrokeWidth = 1, Miter = 4, Size = 16, Spacing, WordSpacing;
        public (PdfColor Color, double Opacity) Current = (PdfColor.Black, 1);
        // A share is given on as one: a symbol that is used can be in another scale.
        public (double Length, bool IsShare)[] Dashes = [];
        public (double Length, bool IsShare) DashOffset;
        /// <summary>The size of the font. Where no size was given, or only one in shares of the usual one, letters that are all as wide have 13 pixels for 16, as in all browsers.</summary>
        public double FontSize => HasSize || !Families.Trim(' ', '"', '\'').Equals("monospace", StringComparison.OrdinalIgnoreCase) ? Size : Size * 13 / 16;
        public string Anchor = "start", Families = "", Letters = "none";
        public int Cap, Join;
        public bool StrokeIsShare, EvenOdd, ClipEvenOdd, Hidden, Bold, Italic, SpacingIsShare, WordSpacingIsShare, StrokeFirst, Preserve, FromRight, Linear, HasSize;
        // Not given on.
        public double Opacity = 1, StopOpacity = 1;
        public (PdfColor Color, double Opacity) StopColor = (PdfColor.Black, 1);
        public SvgElement? Clip, Mask;
        public (PdfColor Color, double Opacity)? Background;
        public string? Transform, Move, Turn, Grow, Origin, Data;
        public bool None, MaskByOpacity, Overflows, OfFill, OfOutline;
        /// <summary>What is not as it was asked for. A list is never changed, as the elements inside have the same one.</summary>
        public Note[] Notes = [];

        public Style Inner()
        {
            var inner = (Style)MemberwiseClone();
            (inner.Opacity, inner.StopOpacity, inner.StopColor, inner.Clip, inner.Mask, inner.Background) = (1, 1, (PdfColor.Black, 1), null, null, null);
            (inner.Transform, inner.Move, inner.Turn, inner.Grow, inner.Origin, inner.Data) = (null, null, null, null, null, null);
            (inner.None, inner.MaskByOpacity, inner.Overflows, inner.OfFill, inner.OfOutline) = (false, false, false, false, false);
            if (Notes.Length > 0) inner.Notes = [.. Notes.Where(note => note.Where is Where.Lines or Where.Text).Select(note => note.Setting == "text-decoration" ? note with { Setting = "" } : note)];
            return inner;
        }

        /// <summary>Notes that a setting is not done, in place of what was noted for it; or, without a message, that it is.</summary>
        public void Note(string setting, string? message = null, Where where = Where.Here)
        {
            // A warning names a few of them, and says how many more there are.
            const int most = 100;
            if (Notes.Length == 0 ? message is null : Notes.Length >= most && message is not null) return;
            Notes = [.. Notes.Where(note => note.Setting != setting), .. message is null ? [] : (Note[])[new(setting, message, where)]];
        }
    }

    private void Tell(Style s, Where where)
    {
        foreach (var note in s.Notes) if (note.Where == where) LeaveOut(note.Message);
    }

    private void TellOf(Style s, string setting)
    {
        foreach (var note in s.Notes) if (note.Setting == setting) LeaveOut(note.Message);
    }

    private Style StyleOf(SvgElement element, Style outer, View view)
    {
        var settings = _file.SettingsOf(element);
        _file.Spend(element.Weight);
        var s = outer.Inner();
        // For each text it is as usual again, as in browsers.
        if (element.Name == "text") s.Preserve = false;
        if (element["xml:space"] is { } space) s.Preserve = space == "preserve";
        if (settings.Count > 0)
        {
            var plain = outer.Inner();
            foreach (var (name, value, _) in settings) Set(s, plain, outer, view, name, Settled(value.Trim()), element);
        }
        if (element == _file.Root) _rootSize = s.FontSize;
        // The whole picture is shown whatever it says (display), as in browsers.
        if (!s.None || element == _file.Root) Tell(s, Where.Here);
        return s;
    }

    private readonly Dictionary<SvgElement, Style> _around = new(ReferenceEqualityComparer.Instance);

    /// <summary>What an element gets that is drawn for another one, as a mask is: not of that one, but of those around it in the file (SVG 2, 14.2 and CSS Masking 1).</summary>
    private Style Around(SvgElement element)
    {
        var missing = new Stack<SvgElement>();
        var one = element.Parent;
        Style? style = null;
        for (; one is not null && !_around.TryGetValue(one, out style); one = one.Parent) missing.Push(one);
        style ??= new Style();
        bool before = _quiet;
        // What is not done there is told where it is drawn.
        _quiet = true;
        while (missing.TryPop(out var next)) _around[next] = style = StyleOf(next, style, RoomOf(next, _whole));
        _quiet = before;
        return style;
    }

    // ---- settings that change nothing ---------------------------------------------------------

    /// <summary>
    /// Settings that change nothing in a picture, which was tried with each of them in a browser; and those that only programs know which draw. Any other setting that is not done by <see cref="Set"/>
    /// is told, so that nothing is passed over in silence.
    /// </summary>
    private static readonly FrozenSet<string> Harmless = FrozenSet.Create(StringComparer.Ordinal,
        // How it moves, is used and is read aloud.
        "cursor", "pointer-events", "interactivity", "speak", "resize", "will-change", "quotes", "content", "appearance", "accent-color", "caret-color", "user-select", "contain", "container",
        // Boxes, of which there are none in a picture but the whole of it.
        "position", "top", "left", "right", "bottom", "z-index", "float", "clear", "clip", "vertical-align", "aspect-ratio", "box-shadow", "box-sizing", "box-decoration-break", "backface-visibility", "backdrop-filter",
        "isolation", "min-width", "min-height", "max-width", "max-height", "order", "orphans", "widows", "tab-size", "table-layout", "empty-cells", "caption-side", "gap", "row-gap", "zoom", "field-sizing", "outline-color", "outline-offset", "outline-width", "margin-right", "margin-bottom", "margin-inline-end", "margin-block-end", "margin-trim",
        "padding-right", "padding-bottom", "padding-inline-end", "padding-block-end", "max-inline-size", "max-block-size", "min-inline-size", "min-block-size",
        // Of text, with one line and no box.
        "line-height", "text-align", "text-align-last", "text-indent", "text-justify", "text-overflow", "text-orientation", "text-size-adjust", "text-wrap", "text-wrap-mode", "text-wrap-style",
        "text-emphasis", "text-decoration-color", "text-decoration-style", "text-decoration-thickness", "text-decoration-skip-ink", "text-underline-offset", "text-underline-position", "text-combine-upright",
        "word-break", "word-wrap", "line-break", "hyphens", "glyph-orientation-vertical", "glyph-orientation-horizontal", "text-rendering",
        "font-kerning", "font-optical-sizing", "font-synthesis", "font-display", "src", "kerning",
        // How exactly it is drawn.
        "shape-rendering", "image-rendering", "color-rendering", "color-scheme", "color-adjust", "print-color-adjust", "forced-color-adjust", "buffered-rendering", "color-interpolation-filters", "color-profile",
        // Of parts that are left out as a whole.
        "flood-color", "flood-opacity", "lighting-color", "enable-background",
        // Of masks that are told as a whole.
        "mask-clip", "mask-composite", "mask-mode", "mask-origin", "mask-position", "mask-repeat", "mask-size",
        // Behind the picture, where it has a color: how a picture would be laid out there.
        "background-attachment", "background-blend-mode", "background-clip", "background-origin", "background-position", "background-position-x", "background-position-y", "background-repeat", "background-size",
        // What drawing programs wrote that no program for pictures reads.
        "block-progression", "line-spacing", "marker-offset", "solid-color", "solid-opacity", "shape-padding", "shape-inside", "text-kashida-space");

    private static readonly string[] HarmlessGroups =
        ["-moz-", "-ms-", "-o-", "-khtml-", "-inkscape-", "-webkit-", "mso-", "align-", "anchor-", "break-", "caret-", "column", "contain-", "container-", "corner-", "counter-", "flex", "grid", "hyphenate-", "initial-letter", "inset", "interest-", "justify-", "list-style", "math-",
        "object-", "orphans", "overflow-", "overscroll-", "page-", "place-", "position-", "reading-", "row-rule", "ruby-", "rule", "scroll-", "scrollbar", "shape-", "text-box", "text-decoration-", "text-emphasis", "timeline-", "touch-", "transition", "trigger-", "view-timeline", "view-transition-"];

    /// <summary>
    /// What a setting does to the whole picture that it does to nothing in it, or null. Each setting that is harmless above was tried on the svg element of a file too. Those that only say
    /// how much room a page of the web gives the picture, such as max-width, change nothing in it.
    /// </summary>
    private static string? OnRoot(string name, string word) => name switch
    {
        // A picture for both is shown in the light colors.
        "color-scheme" when word.Contains("dark", StringComparison.Ordinal) && !word.Contains("light", StringComparison.Ordinal) => "the colors for a dark screen (color-scheme)",
        "box-shadow" or "-webkit-box-shadow" when word != "none" => "the shadow of the whole picture (box-shadow)",
        "-webkit-box-reflect" when word != "none" => "a mirror image beside the picture (-webkit-box-reflect)",
        "zoom" when word is not ("normal" or "1" or "100%") => "the whole picture in another size than that of its file (zoom)",
        "top" or "left" or "right" or "bottom" or "inset" or "inset-block" or "inset-inline" or "inset-block-start" or "inset-block-end" or "inset-inline-start" or "inset-inline-end"
            when !Array.TrueForAll(word.Split(' '), one => one == "auto" || new SvgNumbers(one).Next() == 0) => "the whole picture in another place (position, top, left)",
        "scrollbar-gutter" when word != "auto" => "room for a scroll bar beside the picture (scrollbar-gutter)",
        _ => null,
    };

    /// <summary>Whether a setting changes nothing, whatever element it is for, or whatever element inside the picture.</summary>
    internal static bool IsHarmless(SvgSetting setting, bool isRoot)
    {
        var (name, value, _) = setting;
        if (isRoot && OnRoot(name, value.ToLowerInvariant()) is not null) return false;
        if (Harmless.Contains(name) || name.StartsWith("--", StringComparison.Ordinal)) return true;
        // Of these groups, some do change it, and are done where settings are taken over.
        return name is not ("-webkit-text-security" or "-webkit-mask-box-image" or "-webkit-mask-box-image-source" or "text-decoration-line" or "overflow-x" or "overflow-inline") && Array.Exists(HarmlessGroups, group => name.StartsWith(group, StringComparison.Ordinal));
    }

    /// <summary>What says that a thing is not asked for, for any setting that is not done here.</summary>
    private static bool IsNothing(string value) => value is "none" or "normal" or "auto" or "0" or "0px" or "0%" or "initial" or "unset" or "inherit" or "revert" or "revert-layer";

    // ---- settings -----------------------------------------------------------------------------

    /// <summary>Takes a setting over. What is not known, by its name or its value, is noted.</summary>
    /// <param name="s">The style it is for.</param>
    /// <param name="plain">The style of an element without any setting in the same place.</param>
    /// <param name="outer">That of what it is in.</param>
    /// <param name="view">What a percentage is of.</param>
    /// <param name="name">The setting.</param>
    /// <param name="value">Its value.</param>
    /// <param name="element">The element.</param>
    private void Set(Style s, Style plain, Style outer, View view, string name, string value, SvgElement element)
    {
        // What scripts write by mistake is none of its values, and is passed over as in browsers.
        if (value is "" or "undefined" or "null" or "NaN") return;
        string word = value.ToLowerInvariant();
        s.Note(name);
        if (word is "inherit" or "unset" or "revert" or "revert-layer" or "initial")
        {
            Usual(s, word switch { "initial" => new Style(), "inherit" => outer, _ => plain }, name);
            return;
        }
        if (word.Contains("var(", StringComparison.Ordinal)) { if (!IsHarmless(new(name, value, false), element == _file.Root)) s.Note(name, "values of variables (var)"); return; }
        if (word.Contains("calc(", StringComparison.Ordinal)) { if (!IsHarmless(new(name, value, false), element == _file.Root)) s.Note(name, "values that have to be worked out (calc)"); return; }
        if (element == _file.Root && !IsNothing(word) && OnRoot(name, word) is { } onRoot)
        {
            // A place is only one for something that is moved.
            if (!(name is "top" or "left" or "right" or "bottom" || name.StartsWith("inset", StringComparison.Ordinal)) || _file.SettingsOf(element).FindLast(one => one.Name == "position").Value is { } how && !how.Equals("static", StringComparison.OrdinalIgnoreCase))
                s.Note(name, onRoot);
            return;
        }
        bool known = true;
        switch (name)
        {
            case "color":
                if (IsCurrent(value)) s.Current = plain.Current;
                else if (ColorOf(value) is { } color) s.Current = color;
                else NoColor();
                break;
            case "fill": if (PaintOf(name, value, s) is { } fill) s.Fill = fill; else NoColor(); break;
            case "stroke": if (PaintOf(name, value, s) is { } stroke) s.Stroke = stroke; else NoColor(); break;
            case "fill-opacity": s.FillOpacity = Share(value) ?? Unknown(s.FillOpacity); break;
            case "stroke-opacity": s.StrokeOpacity = Share(value) ?? Unknown(s.StrokeOpacity); break;
            case "opacity": s.Opacity = Share(value) ?? Unknown(s.Opacity); break;
            case "stop-opacity": s.StopOpacity = Share(value) ?? Unknown(s.StopOpacity); break;
            case "stop-color":
                if (IsCurrent(value)) s.StopColor = s.Current;
                else if (ColorOf(value) is { } stop) s.StopColor = stop;
                else NoColor();
                break;
            case "fill-rule": s.EvenOdd = One("nonzero", "evenodd") == 1; break;
            case "clip-rule": s.ClipEvenOdd = One("nonzero", "evenodd") == 1; break;
            case "stroke-width":
                if (Length(value, 100, s.FontSize) is { } width) { if (width >= 0) (s.StrokeWidth, s.StrokeIsShare) = (width, value.EndsWith('%')); }
                else known = false;
                break;
            case "stroke-linecap": s.Cap = One("butt", "round", "square"); break;
            case "stroke-linejoin": s.Join = One("miter", "round", "bevel"); break;
            case "stroke-miterlimit":
                if (new SvgNumbers(value).Next() is not { } miter) known = false;
                else if (miter >= 0) s.Miter = Math.Max(miter, 1);
                break;
            case "stroke-dasharray":
                if (word == "none") s.Dashes = [];
                else if (Dashes(value, s.FontSize) is { } dashes) s.Dashes = dashes;
                else known = false;
                break;
            case "stroke-dashoffset": if (Length(value, 100, s.FontSize) is { } offset) s.DashOffset = (offset, value.EndsWith('%')); else known = false; break;
            case "display": s.None = word == "none"; break;
            case "visibility": s.Hidden = One("visible", "hidden", "collapse") > 0; break;
            case "overflow" or "overflow-x" or "overflow-inline": s.Overflows = One("hidden", "scroll", "clip", "visible", "auto", "overlay") > 2; break;
            case "clip-path": s.Clip = Found("clipPath", "areas that are cut out in another way than by a clipPath of the file (clip-path)"); break;
            case "mask" or "mask-image": s.Mask = Found("mask", "masks that are no mask element of the file (mask)"); break;
            case "mask-type": s.MaskByOpacity = One("luminance", "alpha") == 1; break;
            case "paint-order":
            {
                string[] order = word.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                known = Array.TrueForAll(order, one => one is "normal" or "fill" or "stroke" or "markers");
                int fills = Array.IndexOf(order, "fill"), strokes = Array.IndexOf(order, "stroke");
                if (known) s.StrokeFirst = strokes >= 0 && (fills < 0 || strokes < fills);
                break;
            }
            case "color-interpolation": s.Linear = One("srgb", "linearrgb", "auto") == 1; break;
            case "background" or "background-color" or "background-image": if (element == _file.Root) Background(s, name, value); break;
            case "transform": s.Transform = word == "none" ? null : value; break;
            case "translate": s.Move = word == "none" ? null : value; break;
            case "rotate": s.Turn = word == "none" ? null : value; break;
            case "scale": s.Grow = word == "none" ? null : value; break;
            case "transform-origin": s.Origin = value; break;
            // What it is of: the picture that the element stands in, or the element.
            case "transform-box": (s.OfFill, s.OfOutline) = (One("view-box", "border-box", "stroke-box", "content-box", "fill-box") > 2, word is "border-box" or "stroke-box"); break;
            // They only do something with others that are told by themselves.
            case "transform-style" or "perspective" or "perspective-origin": break;
            case "offset-path" or "offset": if (!IsNothing(word) && word.AsSpan().ContainsAnyExceptInRange('0', '9') && (word.Contains('(') || word.EndsWith("-box", StringComparison.Ordinal))) s.Note(name, "things that are placed along a line (offset-path)"); break;
            case "offset-distance" or "offset-rotate" or "offset-anchor" or "offset-position": break;
            case "d":
                if (word == "none") s.Data = "";
                else if (value.StartsWith("path(", StringComparison.OrdinalIgnoreCase) && value.LastIndexOf(')') is var end and > 0 && value.IndexOfAny(['"', '\'']) is var begin and > 0 && value.LastIndexOfAny(['"', '\'']) is var last && last > begin && end > last) s.Data = value[(begin + 1)..last];
                else known = false;
                break;
            case "font-size":
                if (FontSize(word, plain.Size) is not { } size) { known = false; break; }
                s.Size = size;
                // A share, or a word such as "large", is of the usual size.
                bool ofOuter = word is "larger" or "smaller" || word.EndsWith('%') || word.EndsWith("em", StringComparison.Ordinal) && !word.EndsWith("rem", StringComparison.Ordinal);
                s.HasSize = ofOuter ? plain.HasSize : !char.IsAsciiLetter(word[0]);
                break;
            case "font-family": s.Families = value.Length > 1000 ? value[..1000] : value; break;
            case "font-weight":
                if (word is "bold" or "bolder" or "normal") s.Bold = word != "normal";
                else if (word == "lighter") s.Bold = false;
                else if (double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double weight)) { if (weight is >= 1 and <= 1000) s.Bold = weight >= 600; }
                else known = false;
                break;
            case "font-style":
                if (word is "normal" or "italic" || word.StartsWith("oblique", StringComparison.Ordinal)) s.Italic = word != "normal";
                else known = false;
                break;
            case "letter-spacing": (s.Spacing, s.SpacingIsShare) = (word == "normal" ? 0 : Length(value, 1, s.FontSize) ?? Unknown(s.Spacing), value.EndsWith('%')); break;
            case "word-spacing": (s.WordSpacing, s.WordSpacingIsShare) = (word == "normal" ? 0 : Length(value, 1, s.FontSize) ?? Unknown(s.WordSpacing), value.EndsWith('%')); break;
            case "text-anchor": if (word is "start" or "middle" or "end") s.Anchor = word; else known = false; break;
            case "text-transform": if (word is "none" or "uppercase" or "lowercase" or "capitalize") s.Letters = word; else known = false; break;
            case "white-space" or "white-space-collapse":
                if (word is "normal" or "nowrap" or "pre-line" or "collapse" or "preserve-breaks") s.Preserve = false;
                else if (word is "pre" or "pre-wrap" or "break-spaces" or "preserve" or "preserve-spaces") s.Preserve = true;
                else known = false;
                break;
            case "font-variant" or "font-variant-caps" when word.Contains("caps", StringComparison.Ordinal): s.Note(name, "small capitals, which are shown as small letters (font-variant)", Where.Text); break;
            case "font-variant" or "font-variant-caps" or "font-variant-ligatures" or "font-variant-numeric" or "font-variant-position" or "font-variant-east-asian" or "font-variant-alternates" or "font-feature-settings" or "font-variation-settings" or "font-palette" or "font-language-override":
                if (!IsNothing(word)) s.Note(name, "letters in other forms of their font (font-variant, font-feature-settings)", Where.Text);
                break;
            case "font-stretch": if (word is not ("normal" or "100%")) s.Note(name, "letters that are narrower or wider than the font has them (font-stretch)", Where.Text); break;
            case "font-size-adjust": if (word != "none") s.Note(name, "letters whose size is that of another font (font-size-adjust)", Where.Text); break;
            case "direction":
                s.FromRight = One("ltr", "rtl") == 1;
                if (s.FromRight) s.Note(name, "the order of what is written from the right to the left with other text in it (direction)", Where.Text);
                break;
            case "unicode-bidi": if (word is not ("normal" or "embed" or "isolate")) s.Note(name, "the order of what is written in both directions (unicode-bidi)", Where.Text); break;
            case "text-shadow": if (word != "none") s.Note(name, "the shadow of letters (text-shadow)", Where.Text); break;
            case "text-decoration" or "text-decoration-line": if (word.Contains("line", StringComparison.Ordinal)) s.Note("text-decoration", "lines under or through text (text-decoration)", Where.Text); else s.Note("text-decoration"); break;
            case "writing-mode": if (word is not ("horizontal-tb" or "lr" or "lr-tb" or "rl" or "rl-tb")) s.Note(name, "text from top to bottom (writing-mode)", Where.Text); break;
            case "dominant-baseline": if (word is not ("auto" or "alphabetic" or "baseline" or "use-script" or "no-change" or "reset-size")) s.Note(name, MovedText, Where.Text); break;
            // These two are of the text that has them, and not given on.
            case "alignment-baseline" or "baseline-shift":
                if (element.Name is "text" or "tspan" or "a" && word is not ("auto" or "baseline" or "alphabetic") && !(new SvgNumbers(value).Next() == 0)) s.Note(name, MovedText);
                break;
            case "filter":
                // One that is not there holds for none, except that nothing is seen of a whole picture without its mask in browsers.
                if (word != "none" && !(Url(value) is ['#', ..] id && _file.Find(id) is not { Name: "filter" })) s.Note(name, "effects such as shadows and blur (filter)", Where.Drawn);
                break;
            case "mix-blend-mode": if (word != "normal") s.Note(name, "colors that blend with what is beneath (mix-blend-mode)", Where.Drawn); break;
            case "marker-start" or "marker-mid" or "marker-end":
                if (word != "none" && !(Url(value) is ['#', ..] mark && _file.Find(mark) is not { Name: "marker" })) s.Note(name, "arrowheads and other marks on lines (marker)", Where.Lines);
                break;
            case "vector-effect": if (word == "non-scaling-stroke") s.Note(name, "outlines that do not grow with the picture (vector-effect)", Where.Outline); break;
            // Only one that the file describes.
            case "animation" or "animation-name": if (_file.Movements.Count > 0 && value.Split([' ', ',', '"', '\'']).Any(_file.Movements.Contains)) s.Note(name, Movement, Where.Drawn); break;
            case "outline" or "outline-style": if (HasLine(word)) s.Note(name, "a line around an element (outline)", Where.Drawn); break;
            case "content-visibility": if (word == "hidden" && element == _file.Root) s.Note(name, "a picture that says of itself that it is not shown (content-visibility)"); break;
            case "-webkit-text-security": if (word != "none") s.Note(name, "letters that are shown as dots (-webkit-text-security)", Where.Text); break;
            // The others of a mask only do something with one that is told by itself.
            case "mask-border" or "mask-border-source": if (!IsNothing(word)) known = false; break;
            case "width" or "height" when char.IsAsciiLetter(word[0]) && word != "auto": known = false; break;
            case "x" or "y" or "width" or "height" or "cx" or "cy" or "r" or "rx" or "ry": break;   // read where a shape is made (Placed)
            default:
                if (name.StartsWith("animation-", StringComparison.Ordinal) || IsHarmless(new(name, value, false), element == _file.Root) || IsNothing(word)) break;
                if (IsOfBox(name))
                {
                    if (element == _file.Root && (name.StartsWith("border", StringComparison.Ordinal) && !name.EndsWith("radius", StringComparison.Ordinal) && name != "border-shape" ? HasLine(word) : !Array.TrueForAll(word.Split(' '), IsNothing)))
                        s.Note(name, "an edge or room around the whole picture (border, margin, padding)");
                }
                else s.Note(name, $"what the setting {Named(name)} does");
                break;
        }
        if (!known) s.Note(name, $"a value that NuxPdf does not know (in {name})");

        double Unknown(double old)
        {
            known = false;
            return old;
        }

        int One(params ReadOnlySpan<string> words)
        {
            int at = words.IndexOf(word);
            if (at < 0) known = false;
            return Math.Max(at, 0);
        }

        void NoColor() => s.Note(name, "a color that is not given by a name, #, rgb or hsl");

        // The element of a kind that the setting names. One that is not there holds for none.
        SvgElement? Found(string kind, string otherwise)
        {
            if (word == "none") return null;
            if (Url(value) is not ['#', ..] id)
            {
                // A mask without a picture in it, such as only a place for one, is none.
                if (kind != "mask" || value.Contains('(')) s.Note(name, otherwise, Where.Drawn);
                return null;
            }
            if (_file.Find(id) is { } found && found.Name == kind) return found;
            if (kind == "mask" && element == _file.Root) s.Note(name, otherwise, Where.Drawn);
            return null;
        }

        static string Named(string name) => name.Length > 40 ? name[..40] + "..." : string.Concat(name.Where(c => !char.IsControl(c)));
    }

    private const string MovedText = "text that is moved up or down (dominant-baseline, baseline-shift)", Movement = "movement: the picture is shown as it is without it (animate)";

    /// <summary>Whether there is a kind of line among the words, without which an edge is not there.</summary>
    private static bool HasLine(string words) => Array.Exists(words.Split(' '), word => word is "solid" or "dashed" or "dotted" or "double" or "groove" or "ridge" or "inset" or "outset" or "auto");

    /// <summary>What a box has around it. Only the whole picture is one, and the edge is there only with a kind of line.</summary>
    private static bool IsOfBox(string name) => name.StartsWith("border", StringComparison.Ordinal) || name.StartsWith("margin", StringComparison.Ordinal) || name.StartsWith("padding", StringComparison.Ordinal);

    /// <summary>Gives a setting the value that another style has.</summary>
    private static void Usual(Style s, Style from, string name)
    {
        switch (name)
        {
            case "color": s.Current = from.Current; break;
            case "fill": s.Fill = from.Fill; break;
            case "stroke": s.Stroke = from.Stroke; break;
            case "fill-opacity": s.FillOpacity = from.FillOpacity; break;
            case "stroke-opacity": s.StrokeOpacity = from.StrokeOpacity; break;
            case "opacity": s.Opacity = from.Opacity; break;
            case "stop-opacity": s.StopOpacity = from.StopOpacity; break;
            case "stop-color": s.StopColor = from.StopColor; break;
            case "fill-rule": s.EvenOdd = from.EvenOdd; break;
            case "clip-rule": s.ClipEvenOdd = from.ClipEvenOdd; break;
            case "stroke-width": (s.StrokeWidth, s.StrokeIsShare) = (from.StrokeWidth, from.StrokeIsShare); break;
            case "stroke-linecap": s.Cap = from.Cap; break;
            case "stroke-linejoin": s.Join = from.Join; break;
            case "stroke-miterlimit": s.Miter = from.Miter; break;
            case "stroke-dasharray": s.Dashes = from.Dashes; break;
            case "stroke-dashoffset": s.DashOffset = from.DashOffset; break;
            case "display": s.None = from.None; break;
            case "visibility": s.Hidden = from.Hidden; break;
            case "overflow" or "overflow-x" or "overflow-inline": s.Overflows = from.Overflows; break;
            case "clip-path": s.Clip = from.Clip; break;
            case "mask" or "mask-image": s.Mask = from.Mask; break;
            case "mask-type": s.MaskByOpacity = from.MaskByOpacity; break;
            case "paint-order": s.StrokeFirst = from.StrokeFirst; break;
            case "color-interpolation": s.Linear = from.Linear; break;
            case "background" or "background-color": s.Background = from.Background; break;
            case "transform": s.Transform = from.Transform; break;
            case "translate": s.Move = from.Move; break;
            case "rotate": s.Turn = from.Turn; break;
            case "scale": s.Grow = from.Grow; break;
            case "transform-origin": s.Origin = from.Origin; break;
            case "transform-box": (s.OfFill, s.OfOutline) = (from.OfFill, from.OfOutline); break;
            case "d": s.Data = from.Data; break;
            case "font-size": (s.Size, s.HasSize) = (from.Size, from.HasSize); break;
            case "font-family": s.Families = from.Families; break;
            case "font-weight": s.Bold = from.Bold; break;
            case "font-style": s.Italic = from.Italic; break;
            case "letter-spacing": (s.Spacing, s.SpacingIsShare) = (from.Spacing, from.SpacingIsShare); break;
            case "word-spacing": (s.WordSpacing, s.WordSpacingIsShare) = (from.WordSpacing, from.WordSpacingIsShare); break;
            case "text-anchor": s.Anchor = from.Anchor; break;
            case "text-transform": s.Letters = from.Letters; break;
            case "white-space" or "white-space-collapse": s.Preserve = from.Preserve; break;
            case "direction": s.FromRight = from.FromRight; break;
        }
        // What is not done, and was given on from around it.
        if (Array.Find(from.Notes, note => note.Setting == name) is { } same) s.Note(name, same.Message, same.Where);
    }

    /// <summary>The color behind the whole picture. The short form can say more than it.</summary>
    private void Background(Style s, string name, string value)
    {
        const string more = "what is behind the picture and is more than a color (background)";
        if (name == "background-image")
        {
            if (!value.Equals("none", StringComparison.OrdinalIgnoreCase)) s.Note(name, more);
            return;
        }
        s.Note("background-image");
        (PdfColor, double)? found = null;
        bool rest = false;
        foreach (string one in Words(value))
        {
            if ((IsCurrent(one) ? s.Current : SvgColors.Read(one)) is { } color) found = color;
            else rest |= one.Contains('(');
        }
        if (rest) s.Note(name == "background" ? "background-image" : name, found is null && name == "background-color" ? "a color that is not given by a name, #, rgb or hsl" : more);
        if (name == "background" || found is not null) s.Background = found;
    }

    /// <summary>The parts of a value that blanks separate, outside of brackets.</summary>
    private static List<string> Words(string text)
    {
        var all = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i <= text.Length && all.Count < 20; i++)
        {
            if (i < text.Length && text[i] == '(') depth++;
            else if (i < text.Length && text[i] == ')') depth--;
            else if (i == text.Length || depth <= 0 && (char.IsWhiteSpace(text[i]) || text[i] == ','))
            {
                if (i > start) all.Add(text[start..i]);
                start = i + 1;
            }
        }
        return all;
    }

    /// <summary>
    /// A value without the choices in it that are known here. Of two colors, one for light and one for dark, it is the one for light: paper is light. Of a variable that is nowhere given, it
    /// is what stands beside it. What stands inside is taken first, and more than a few is no value.
    /// </summary>
    private string Settled(string value)
    {
        const string two = "light-dark(", variable = "var(";
        int before = value.Length;
        for (int i = 0; i < 20 && before > 0 && value.Contains('('); i++)
        {
            int light = value.LastIndexOf(two, before - 1, StringComparison.OrdinalIgnoreCase), named = value.LastIndexOf(variable, before - 1, StringComparison.OrdinalIgnoreCase), at = Math.Max(light, named);
            if (at < 0) break;
            _file.Spend(value.Length);
            int start = at + (at == light ? two : variable).Length, depth = 0, comma = -1, end = start;
            for (; end < value.Length; end++)
            {
                if (value[end] == '(') depth++;
                else if (value[end] == ')' && depth-- == 0) break;
                else if (value[end] == ',' && depth == 0 && comma < 0) comma = end;
            }
            if (end == value.Length || at == light && comma < 0) break;
            if (at == named && _file.HasVariable(value[start..(comma < 0 ? end : comma)].Trim())) { before = at; continue; }
            string instead = at == light ? value[start..comma] : comma < 0 ? "unset" : value[(comma + 1)..end];
            value = value[..at] + instead.Trim() + value[(end + 1)..];
            before = Math.Min(before, value.Length);
        }
        return value;
    }

    private static double? Share(string value)
    {
        var n = new SvgNumbers(value);
        return n.Next() is { } v ? Math.Clamp(n.Unit() is "%" ? v / 100 : v, 0, 1) : null;
    }

    private (double, bool)[]? Dashes(string value, double em)
    {
        // One more than a line may have: that one is drawn whole, and says so.
        var all = new List<(double Length, bool)>();
        var from = new SvgNumbers(value);
        while (all.Count <= MostDashValues && NextLength(ref from, 100, em) is { } one) all.Add((one, from.IsBehind('%')));
        if (all.Count == 0) return null;
        if (all.Exists(one => one.Length < 0)) return [];
        // An odd number of them goes round twice until it begins again.
        return [.. all, .. all.Count % 2 == 1 ? all : []];
    }

    private double? FontSize(string value, double outer) => value switch
    {
        "xx-small" => 9, "x-small" => 10, "small" => 13, "medium" => 16, "large" => 18, "x-large" => 24, "xx-large" => 32, "xxx-large" => 48, "smaller" => outer / 1.2, "larger" => outer * 1.2,
        _ => Length(value, outer, outer) is >= 0 and var size ? size : null,
    };

    // ---- references and colors --------------------------------------------------------------

    /// <summary>What stands in url(...), or null.</summary>
    private static string? Url(string value)
    {
        if (!value.StartsWith("url(", StringComparison.OrdinalIgnoreCase) || value.IndexOf(')') is not (> 0 and var close)) return null;
        return value[4..close].Trim(' ', '\'', '"');
    }

    private static bool IsCurrent(string value) => value.Equals("currentColor", StringComparison.OrdinalIgnoreCase);

    private static (PdfColor Color, double Opacity)? ColorOf(string value) => SvgColors.Read(value);

    /// <summary>What a shape is painted with, or null for a value that is not known.</summary>
    private Paint? PaintOf(string name, string value, Style s)
    {
        var current = new Paint(PaintKind.Color, default, 1, null, IsCurrent: true);
        if (value.ToLowerInvariant() is "none" or "context-fill" or "context-stroke") return default(Paint);
        if (IsCurrent(value)) return current;
        if (Url(value) is { } url)
        {
            string rest = value[(value.IndexOf(')') + 1)..].Trim();
            Paint instead = default;
            if (IsCurrent(rest)) instead = current;
            else if (rest.Length > 0 && !rest.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                if (ColorOf(rest) is not { } color) return null;
                instead = new(PaintKind.Color, color.Color, color.Opacity, null);
            }
            if (url is not ['#', ..]) s.Note(name, "colors that are in another file (fill, stroke)");
            return new(PaintKind.Reference, instead.Color, instead.Opacity, _file.Find(url), instead.IsCurrent);
        }
        return ColorOf(value) is { } c ? new(PaintKind.Color, c.Color, c.Opacity, null) : null;
    }
}

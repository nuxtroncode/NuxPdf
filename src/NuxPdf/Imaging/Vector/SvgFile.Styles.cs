using System.Collections.Frozen;
using System.Text;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf.Imaging.Vector;

/// <summary>One setting of how an element looks, such as fill or stroke-width.</summary>
internal readonly record struct SvgSetting(string Name, string Value, bool Important);

// The style sheets inside the file (CSS 2.1, 4 to 6; CSS Conditional Rules 3; CSS Cascading and Inheritance 5).
internal sealed partial class SvgFile
{
    /// <summary>
    /// The settings that an attribute can give too (SVG 2, 6.6 and 7.2). In an attribute any other name says nothing, and a setting of a style has no such list: what is not known
    /// there is told (<see cref="SvgReader"/>).
    /// </summary>
    internal static readonly FrozenSet<string> Attributes = FrozenSet.Create(StringComparer.Ordinal,
        "alignment-baseline", "baseline-shift", "clip-path", "clip-rule", "color", "color-interpolation", "direction", "display", "dominant-baseline", "fill", "fill-opacity", "fill-rule", "filter",
        "font-family", "font-size", "font-size-adjust", "font-stretch", "font-style", "font-variant", "font-weight", "letter-spacing", "marker-end", "marker-mid", "marker-start", "mask", "mask-type",
        "opacity", "overflow", "paint-order", "stop-color", "stop-opacity", "stroke", "stroke-dasharray", "stroke-dashoffset", "stroke-linecap", "stroke-linejoin", "stroke-miterlimit", "stroke-opacity",
        "stroke-width", "text-anchor", "text-decoration", "transform", "transform-origin", "unicode-bidi", "vector-effect", "visibility", "word-spacing", "writing-mode",
        "x", "y", "width", "height", "cx", "cy", "r", "rx", "ry");

    /// <summary>What of the style sheets was not read and would be for something that is drawn, or null. A few of them.</summary>
    public SortedSet<string> RulesLeftOut { get; } = new(StringComparer.Ordinal);
    /// <summary>The names of fonts that are in the file itself, which are not read.</summary>
    public HashSet<string> OwnFonts { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The names of the movements that style sheets describe.</summary>
    public HashSet<string> Movements { get; } = new(StringComparer.Ordinal);
    private readonly HashSet<string> _variables = new(StringComparer.Ordinal);

    // A rule that is not read has what is told of it, and is for whatever it could be for.
    private sealed record Rule(string? Tag, string? Id, string[] Classes, bool OfRoot, int Weight, int Order, int Layer, List<SvgSetting> Settings, int Length, string? Unread);
    // Each rule is found by one of the things it asks for.
    private readonly Dictionary<string, List<Rule>> _rules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _layers = new(StringComparer.Ordinal);
    private int _ruleCount;
    private const int NoLayer = int.MaxValue;

    /// <summary>Whether a variable is given anywhere in the file. One that is not is what stands beside it in var().</summary>
    public bool HasVariable(string name) => _variables.Contains(name);

    private void NoteVariables(string css)
    {
        bool all = css.Contains("@property", StringComparison.Ordinal);
        for (int at = 0; (at = css.IndexOf("--", at, StringComparison.Ordinal)) >= 0;)
        {
            int end = at;
            while (end < css.Length && (char.IsLetterOrDigit(css[end]) || css[end] is '-' or '_')) end++;
            int colon = end;
            while (colon < css.Length && char.IsWhiteSpace(css[colon])) colon++;
            if (colon < css.Length && css[colon] == ':' || all) _variables.Add(css[at..end]);
            at = Math.Max(end, at + 2);
        }
    }

    /// <summary>Where one of the characters stands outside of quotes and brackets, or the end.</summary>
    private static int Next(string css, int at, ReadOnlySpan<char> any)
    {
        int depth = 0;
        for (; at < css.Length; at++)
        {
            char c = css[at];
            if (c == '\\') at++;
            else if (c is '"' or '\'')
            {
                // A line ends what has no other end.
                for (at++; at < css.Length && css[at] != c && css[at] != '\n'; at++) if (css[at] == '\\') at++;
            }
            else if (depth <= 0 && any.Contains(c)) return at;
            else if (c is '(' or '[') depth++;
            else if (c is ')' or ']') depth--;
        }
        return css.Length;
    }

    /// <summary>Behind the bracket that ends a block.</summary>
    private static int EndOfBlock(string css, int open)
    {
        int depth = 0;
        for (int at = open; (at = Next(css, at, "{}")) < css.Length; at++)
            if (css[at] == '{') depth++;
            else if (--depth <= 0) return at + 1;
        return css.Length;
    }

    /// <param name="css">The rules.</param>
    /// <param name="layer">The number of the layer they are in.</param>
    /// <param name="unread">What is told of them where they are for something only that is not known here, or null.</param>
    /// <param name="depth">How many blocks they are in.</param>
    private void ReadSheet(string css, int layer = NoLayer, string? unread = null, int depth = 0)
    {
        if (depth > 10) return;
        HasRoom();
        for (int at = 0; at < css.Length;)
        {
            int brace = Next(css, at, "{};");
            if (brace == css.Length) return;
            string begin = css[at..brace].Replace("<!--", "").Replace("-->", "").Trim();
            if (css[brace] != '{')
            {
                if (begin.StartsWith("@layer", StringComparison.OrdinalIgnoreCase)) foreach (string one in begin[6..].Split(',')) LayerOf(one.Trim());
                // The usual one is for a font, of which the warning about fonts tells.
                else if (begin.StartsWith("@import", StringComparison.OrdinalIgnoreCase) && !begin.Contains("font", StringComparison.OrdinalIgnoreCase)) RulesLeftOut.Add("a style sheet in another file (@import)");
                at = brace + 1;
                continue;
            }
            at = EndOfBlock(css, brace);
            string body = css[(brace + 1)..(css[at - 1] == '}' ? at - 1 : at)];
            if (begin.StartsWith('@')) AtRule(begin, body);
            else ReadRule(begin, body, layer, unread);
        }

        void AtRule(string begin, string body)
        {
            int end = 1;
            while (end < begin.Length && (char.IsAsciiLetter(begin[end]) || begin[end] == '-')) end++;
            string rest = begin[end..].Trim(), told = $"rules of its style sheet that are not for every case (\"{Short(begin)}\")";
            string kind = begin[1..end].ToLowerInvariant();
            switch (kind)
            {
                case "media" or "supports":
                {
                    bool? holds = kind == "media" ? IsForPictures(rest) : IsKnown(rest);
                    if (holds != false) ReadSheet(body, layer, holds == true ? unread : unread ?? told, depth + 1);
                    break;
                }
                case "layer" when layer == NoLayer: ReadSheet(body, LayerOf(rest), unread, depth + 1); break;
                case "font-face":
                {
                    var face = ReadSettings(body, null, inSheet: true);
                    if (face.Exists(one => one.Name == "src" && one.Value.Contains("data:", StringComparison.OrdinalIgnoreCase)) && face.Find(one => one.Name == "font-family").Value is { } name) OwnFonts.Add(name.Trim('"', '\'', ' '));
                    break;
                }
                // What moves is told where it is asked for. The others say nothing of a picture.
                case "keyframes" or "-webkit-keyframes": Movements.Add(rest.Trim('"', '\'', ' ')); break;
                case "-moz-keyframes" or "page" or "property" or "counter-style" or "font-feature-values" or "font-palette-values" or "view-transition" or "position-try" or "starting-style" or "namespace": break;
                default: ReadSheet(body, layer, unread ?? told, depth + 1); break;
            }
        }

        int LayerOf(string name)
        {
            // One without a name is one of its own.
            if (name.Length == 0) name = " " + _layers.Count;
            if (!_layers.TryGetValue(name, out int number)) _layers[name] = number = _layers.Count;
            return number;
        }
    }

    /// <summary>Whether what follows @media holds for a picture as browsers show one, which is on a screen with light colors; or null where that is not known here.</summary>
    private static bool? IsForPictures(string media)
    {
        bool? any = media.Length == 0;
        foreach (string text in media.ToLowerInvariant().Split(','))
        {
            bool? all = true;
            bool not = false;
            foreach (string part in text.Split(" and ", StringSplitOptions.TrimEntries))
            {
                string one = part.StartsWith("only ", StringComparison.Ordinal) ? part[5..].Trim() : part;
                if (one.StartsWith("not ", StringComparison.Ordinal)) (not, one) = (true, one[4..].Trim());
                bool? holds = string.Concat(one.Where(c => !char.IsWhiteSpace(c))) switch
                {
                    "all" or "screen" or "(prefers-color-scheme:light)" or "(prefers-reduced-motion:no-preference)" => true,
                    "print" or "speech" or "tty" or "tv" or "projection" or "handheld" or "braille" or "embossed" or "aural" or "(prefers-color-scheme:dark)" or "(prefers-reduced-motion:reduce)" or "(prefers-reduced-motion)" => false,
                    _ => null,
                };
                all = all == false || holds == false ? false : all is null || holds is null ? null : true;
            }
            if (not) all = !all;
            any = any == true || all == true ? true : any is null || all is null ? null : false;
        }
        return any;
    }

    /// <summary>Whether what follows @supports holds, or null where it asks for more than one setting.</summary>
    private static bool? IsKnown(string condition)
    {
        bool not = condition.StartsWith("not", StringComparison.OrdinalIgnoreCase);
        if (not) condition = condition[3..].Trim();
        if (condition is not ['(', .. var inner, ')'] || inner.AsSpan().ContainsAny('(', ')') || inner.IndexOf(':') is not (> 0 and var colon)) return null;
        // What is only known by its name need not be known with this value.
        return Attributes.Contains(inner[..colon].Trim().ToLowerInvariant()) && !inner.Contains("url", StringComparison.OrdinalIgnoreCase) ? !not : null;
    }

    private static string Short(string text)
    {
        text = string.Concat(text.Take(41).Select(c => char.IsControl(c) ? ' ' : c));
        return text.Length > 40 ? text[..40] + "..." : text;
    }

    private void ReadRule(string selectors, string body, int layer, string? unread)
    {
        bool nested = false;
        bool? harmless = null, harmlessForAll = null;
        var settings = ReadSettings(body, () => nested = true, inSheet: true);
        if (nested) unread ??= $"rules of its style sheet that are inside others (\"{Short(selectors)}\")";
        for (int at = 0, end; at <= selectors.Length; at = end + 1)
        {
            end = Next(selectors, at, ",");
            string one = selectors[at..end].Trim();
            if (one.Length == 0) continue;
            if (++_ruleCount > MostRules) throw new PdfNotSupportedException(Say($"The style sheet of the SVG picture has more than {MostRules:N0} rules, which is more than NuxPdf takes. Simplify the picture in a drawing program, or save it as PNG."));
            if (ReadSelector(one, layer, settings, body.Length, unread) is not { } rule) continue;
            // What is not read and says nothing of how a picture looks is no loss.
            bool canBeRoot = rule.OfRoot || rule.Tag is null or "svg";
            if (rule.Unread is not null && !nested && (canBeRoot ? harmlessForAll ??= settings.TrueForAll(one => SvgReader.IsHarmless(one, isRoot: true)) : harmless ??= settings.TrueForAll(one => SvgReader.IsHarmless(one, isRoot: false))) == true) continue;
            string key = rule.OfRoot ? "" : rule.Id is not null ? "#" + rule.Id : rule.Classes.Length > 0 ? "." + rule.Classes[0] : rule.Tag ?? "*";
            if (!_rules.TryGetValue(key, out var list)) _rules[key] = list = [];
            list.Add(rule);
        }
    }

    private static string WithoutComments(string css)
    {
        if (!css.Contains("/*", StringComparison.Ordinal)) return css;
        var kept = new StringBuilder();
        for (int at = 0; ;)
        {
            int open = css.IndexOf("/*", at, StringComparison.Ordinal);
            if (open < 0) return kept.Append(css, at, css.Length - at).ToString();
            kept.Append(css, at, open - at).Append(' ');
            int close = css.IndexOf("*/", open + 2, StringComparison.Ordinal);
            if (close < 0) return kept.ToString();
            at = close + 2;
        }
    }

    /// <summary>The settings of a rule or of a style attribute, all of them, with the short forms taken apart.</summary>
    /// <param name="text">What stands between the brackets.</param>
    /// <param name="nested">Called for a rule inside, which is passed over.</param>
    /// <param name="inSheet">Whether it is a rule, and no style attribute.</param>
    private static List<SvgSetting> ReadSettings(string text, Action? nested, bool inSheet)
    {
        var settings = new List<SvgSetting>();
        for (int at = 0, end; at < text.Length; at = end + 1)
        {
            end = Next(text, at, ";{");
            if (end < text.Length && text[end] == '{')
            {
                end = EndOfBlock(text, end) - 1;
                nested?.Invoke();
                continue;
            }
            var one = text.AsSpan(at..end);
            int colon = one.IndexOf(':');
            if (colon is < 1 or > 100) continue;
            string name = one[..colon].Trim().ToString().ToLowerInvariant(), value = one[(colon + 1)..].Trim().ToString();
            if (name.Length == 0 || value.Length == 0 || name.StartsWith("--", StringComparison.Ordinal)) continue;
            bool important = value.LastIndexOf('!') is > 0 and var mark && value.AsSpan(mark + 1).Trim().Equals("important", StringComparison.OrdinalIgnoreCase);
            if (important) value = value[..value.LastIndexOf('!')].TrimEnd();
            // In a style sheet, sizes that are not only of SVG need a unit (CSS Values 3, 6). In a style attribute browsers take them without.
            if (inSheet && name is "width" or "height" or "font-size" or "letter-spacing" or "word-spacing" && IsWithoutUnit(value)) continue;
            if (name.StartsWith("-webkit-", StringComparison.Ordinal) && name[8..] is "mask" or "mask-image" or "filter" or "transform" or "transform-origin" or "clip-path" or "writing-mode" or "opacity") name = name[8..];
            if (name == "transform" && !IsTransform(value, inStyle: true)) continue;
            // The same two by the direction of writing.
            if (name is "inline-size" or "block-size") name = name == "inline-size" ? "width" : "height";
            Add(name, value, important);
        }
        return settings;

        void Add(string name, string value, bool important)
        {
            if (name == "font" && TakeApart(value) is { } parts) foreach (var (part, of) in parts) settings.Add(new(part, of, important));
            // One of the system, or one that has to be worked out. Any other that cannot be read is a mistake, and is passed over.
            else if (name == "font" && value.ToLowerInvariant() is not ("caption" or "icon" or "menu" or "message-box" or "small-caption" or "status-bar") && !value.Contains("var(", StringComparison.OrdinalIgnoreCase) && !value.Contains("calc(", StringComparison.OrdinalIgnoreCase)) return;
            else if (name == "marker") foreach (string part in (string[])["marker-start", "marker-mid", "marker-end"]) settings.Add(new(part, value, important));
            else settings.Add(new(name, value, important));
        }
    }

    private static bool IsWithoutUnit(string value) => value.Length > 0 && (char.IsAsciiDigit(value[^1]) || value[^1] == '.') && value.AsSpan().IndexOfAnyInRange('1', '9') >= 0;

    /// <summary>
    /// Whether a transformation is written as it has to be: with units and commas in a style, and with neither needed nor allowed in an attribute (CSS Transforms 1, 7 and 13). One that is
    /// not holds for none, all of it.
    /// </summary>
    public static bool IsTransform(string value, bool inStyle)
    {
        for (int at = 0; at < value.Length;)
        {
            int open = value.IndexOf('(', at), close = open < 0 ? -1 : value.IndexOf(')', open);
            if (close < 0) return value.AsSpan(at).Trim(" ,\t\r\n").Length == 0 || at == 0 && open < 0;   // such as "none"
            string kind = value[at..open].Trim(' ', ',', '\t', '\r', '\n');
            var words = value[(open + 1)..close];
            at = close + 1;
            if (!inStyle)
            {
                if (kind is not ("matrix" or "translate" or "scale" or "rotate" or "skewX" or "skewY")) return false;
                for (int i = 0; i < words.Length; i++) if (words[i] == '%' || char.IsAsciiLetter(words[i]) && !(words[i] is 'e' or 'E' && i > 0 && (char.IsAsciiDigit(words[i - 1]) || words[i - 1] == '.'))) return false;
                continue;
            }
            bool units = !kind.StartsWith("scale", StringComparison.OrdinalIgnoreCase) && !kind.StartsWith("matrix", StringComparison.OrdinalIgnoreCase) && !kind.Equals("rotate3d", StringComparison.OrdinalIgnoreCase);
            foreach (string word in words.Split(',', StringSplitOptions.TrimEntries))
                if (word.Contains(' ') && !word.Contains('(') || units && IsWithoutUnit(word)) return false;
        }
        return true;
    }

    /// <summary>What the short form of a font says: style and weight, the size, perhaps with the height of a line, and the families. What it does not say is as usual. Null for a form that is none.</summary>
    private static List<(string, string)>? TakeApart(string value)
    {
        string[] names = ["font-style", "font-variant", "font-weight", "font-stretch", "font-size", "font-family"];
        if (value.ToLowerInvariant() is "inherit" or "initial" or "unset" or "revert" or "revert-layer") return [.. names.Select(name => (name, value))];
        var all = names.Take(4).ToDictionary(name => name, _ => "normal");
        value = value.Replace(" /", "/", StringComparison.Ordinal).Replace("/ ", "/", StringComparison.Ordinal);
        for (int at = 0, words = 0; at < value.Length && words < 10; words++)
        {
            int end = value.IndexOf(' ', at);
            if (end < 0) return null;
            string word = value[at..end].ToLowerInvariant();
            at = end + 1;
            if (word is "normal" or "") continue;
            if (word is "italic" or "oblique") all["font-style"] = word;
            else if (word == "small-caps") all["font-variant"] = word;
            else if (word is "bold" or "bolder" or "lighter" || word.All(char.IsAsciiDigit)) all["font-weight"] = word;
            else if (word.EndsWith("condensed", StringComparison.Ordinal) || word.EndsWith("expanded", StringComparison.Ordinal)) all["font-stretch"] = word;
            else if (IsWithoutUnit(word.Split('/')[0])) return [];
            else return [.. all.Select(one => (one.Key, one.Value)), ("font-size", word.Split('/')[0]), ("font-family", value[at..].Trim())];
        }
        return null;
    }

    /// <summary>An element, classes and an id in one, such as path.st0. Anything more makes a rule that is not read, and is for the last element that it names; null for one that is for nothing on paper.</summary>
    private Rule? ReadSelector(string text, int layer, List<SvgSetting> settings, int length, string? unread)
    {
        // What is only so under a mouse is not so on a page, and what stands before or behind an element is not in a picture.
        foreach (string never in (string[])[":hover", ":focus", ":active", ":visited", ":target", ":before", ":after", "::"])
            if (text.IndexOf(never, StringComparison.OrdinalIgnoreCase) is >= 0 and var there && !text[..there].Contains('(')) return null;
        int from = 0;
        for (int at = 0; (at = Next(text, at, " \t\r\n>+~|")) < text.Length; at++) from = at + 1;
        bool whole = from == 0, ofRoot = false;
        string? tag = null, id = null;
        var classes = new List<string>();
        for (int at = from; at < text.Length;)
        {
            if (text[at] == '*' && at == from) { at++; continue; }
            if (string.Compare(text, at, ":root", 0, 5, StringComparison.OrdinalIgnoreCase) == 0) { (ofRoot, at) = (true, at + 5); continue; }
            char kind = text[at] is '.' or '#' ? text[at++] : ' ';
            int start = at;
            while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] is '-' or '_')) at++;
            string name = text[start..at];
            if (name.Length > 0 && (at == text.Length || text[at] != '\\') && (kind != ' ' || start == from))
            {
                if (kind == '.' && classes.Count < MostClasses) { classes.Add(name); continue; }
                if (kind == '#' && id is null) { id = name; continue; }
                if (kind == ' ') { tag = name; continue; }
            }
            whole = false;
            break;
        }
        if (!whole) unread ??= $"rules of its style sheet that ask for more than an element, a class or an id (\"{Short(text)}\")";
        return new(tag, id, [.. classes], ofRoot, (id is null ? 0 : 10000) + (classes.Count + (ofRoot ? 1 : 0)) * 100 + (tag is null ? 0 : 1), _ruleCount, layer, settings, length, unread);
    }

    /// <summary>
    /// Everything that is said of how an element looks, the strongest last (CSS Cascading and Inheritance 5, 6.1). The color and the font come first, as other values are
    /// given in them.
    /// </summary>
    public List<SvgSetting> SettingsOf(SvgElement element)
    {
        if (element.Settings is { } known) return known;
        List<SvgSetting> plain = [], strong = [];
        // That of a gradient has a name of its own.
        string transform = element.Name is "linearGradient" or "radialGradient" ? "gradientTransform" : "transform";
        foreach (var (name, value) in element.Attributes)
            if (name == transform) { if (IsTransform(value, inStyle: false)) plain.Add(new("transform", value, false)); }
            else if (name != "transform" && Attributes.Contains(name)) plain.Add(new(name, value, false));
        if (_rules.Count > 0)
        {
            string[] classes = [.. (element["class"] ?? "").Split((char[]?)null, MostClasses + 1, StringSplitOptions.RemoveEmptyEntries).Take(MostClasses).Distinct()];
            var rules = new List<Rule>();
            foreach (string key in (string[])[.. classes.Select(one => "." + one), "#" + element["id"], element.Name, "*", .. element == Root ? [""] : Array.Empty<string>()])
            {
                if (!_rules.TryGetValue(key, out var list)) continue;
                foreach (var rule in list)
                {
                    Spend(4 + rule.Classes.Length * (classes.Length + 1));
                    if ((rule.Tag ?? element.Name) != element.Name || rule.Id is not null && rule.Id != element["id"] || !rule.Classes.All(one => classes.Contains(one))) continue;
                    if (rule.Unread is { } unread)
                    {
                        if (RulesLeftOut.Count < 20) RulesLeftOut.Add(unread);
                        continue;
                    }
                    Spend(rule.Length);
                    element.Weight += rule.Length;
                    rules.Add(rule);
                }
            }
            foreach (var rule in rules.OrderBy(rule => rule.Layer).ThenBy(rule => rule.Weight).ThenBy(rule => rule.Order)) plain.AddRange(rule.Settings.Where(one => !one.Important));
            // What is important in a layer is stronger than in a later one.
            foreach (var rule in rules.OrderByDescending(rule => rule.Layer).ThenBy(rule => rule.Weight).ThenBy(rule => rule.Order)) strong.AddRange(rule.Settings.Where(one => one.Important));
        }
        if (element["style"] is { } own)
        {
            var settings = ReadSettings(WithoutComments(own), null, inSheet: false);
            Spend(10L * settings.Count);
            plain.AddRange(settings.Where(one => !one.Important));
            strong.AddRange(settings.Where(one => one.Important));
        }
        plain.AddRange(strong);
        return element.Settings = [.. plain.OrderBy(one => one.Name is "color" ? 0 : one.Name is "font-family" ? 1 : one.Name is "font-size" ? 2 : 3)];
    }
}

using System.Collections.Frozen;
using System.Runtime.ExceptionServices;
using System.Text;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf.Imaging.Vector;

/// <summary>
/// Makes the list of what is drawn out of an SVG file (NUXPDF-245), written from the W3C specifications of SVG 1.1 (second edition) and SVG 2. The part that is
/// read is that of logos, icons and diagrams; what is left out is counted and told.
/// </summary>
internal sealed partial class SvgReader
{
    // An element that is used a hundred times counts a hundred times: a small file can be made to draw without end otherwise.
    internal const int MostDrawn = 200_000, MostSteps = 500_000, MostImages = 50, MostStops = 1000;
    /// <summary>The dashes of all lines together, and the values that say how long those of one line are. Beyond them a line is drawn whole: a program that shows the PDF would take forever.</summary>
    private const int MostDashes = 300_000, MostDashValues = 1000;
    /// <summary>Groups that are cut out, faded or masked, in one another. PDF/A allows 28 saved states, of which the page needs some.</summary>
    internal const int MostGroups = 16;
    private const double Side = 1000;

    private readonly SvgFile _file;
    private readonly PdfImageOptions _options;
    private readonly SortedDictionary<string, int> _leftOut = new(StringComparer.Ordinal);
    // The elements that are being used: one that is met within itself has no end.
    private readonly HashSet<SvgElement> _using = new(ReferenceEqualityComparer.Instance);
    private int _drawn, _steps, _groups;
    private double _dashes;
    // The whole picture, in pixels; what a percentage is of in it; and the size of the font of its svg element, which rem is of.
    private double _width, _height, _rootSize = 16;
    private View _whole;
    // Set while something is only measured: what of it is not drawn is told when it is drawn.
    private bool _quiet;

    private SvgReader(SvgFile file, PdfImageOptions options)
    {
        _file = file;
        _options = options;
        (_pixelsLeft, _bytesLeft) = (options.MaxPixels, options.MaxDecodedSize);
    }

    /// <exception cref="PdfNotSupportedException">The file is no SVG picture, is damaged or is beyond a limit.</exception>
    /// <remarks>
    /// What is counted decides whether a picture is taken, and never how much stack the thread of the caller has: that differs from thread to thread, and for one thread
    /// from run to run, as code that .NET has compiled anew takes less of it. Where it is too little, the picture is read once more on a thread that has enough for all that
    /// the limits let through.
    /// </remarks>
    public static SvgPicture Read(byte[] data, PdfImageOptions options)
    {
        try { return ReadHere(data, options); }
        catch (SvgFile.NoRoomException tooLittle)
        {
            if (OperatingSystem.IsBrowser()) throw tooLittle.ForTheCaller();
            SvgPicture? picture = null;
            ExceptionDispatchInfo? wrong = null;
            try
            {
                var thread = new Thread(() =>
                {
                    try { picture = ReadHere(data, options); }
                    catch (SvgFile.NoRoomException e) { wrong = ExceptionDispatchInfo.Capture(e.ForTheCaller()); }
                    catch (Exception e) { wrong = ExceptionDispatchInfo.Capture(e); }
                }, StackOfItsOwn) { IsBackground = true, Name = "NuxPdf SVG" };
                thread.Start();
                thread.Join();
            }
            catch (Exception e) when (e is PlatformNotSupportedException or ThreadStartException or OutOfMemoryException) { throw tooLittle.ForTheCaller(); }
            wrong?.Throw();
            return picture!;
        }
    }

    /// <summary>Eight times the 512 KB that were enough for the deepest pictures that the limits let through, measured with the slowest code that .NET makes.</summary>
    internal const int StackOfItsOwn = 4 * 1024 * 1024;

    private static SvgPicture ReadHere(byte[] data, PdfImageOptions options) => new SvgReader(new SvgFile(data), options).Read();

    private SvgPicture Read()
    {
        var root = _file.Root;
        var box = ViewBox(root);
        // The attributes count more here than a style does, as in browsers.
        double? w = RootLength(root["width"]) ?? RootLength(Placed(root, "width")), h = RootLength(root["height"]) ?? RootLength(Placed(root, "height"));
        if (box is null && (w is null || h is null))
            throw new PdfNotSupportedException("The SVG picture does not say how large it is: its svg element has neither a width and a height nor a viewBox. Save it anew with a size.");
        if (box is { } b)
        {
            // One of the two follows from the other and the shape of the viewBox.
            if (w is null && h is null) (w, h) = (b.Width, b.Height);
            else (w, h) = (w ?? h!.Value * b.Width / b.Height, h ?? w!.Value * b.Height / b.Width);
        }
        double width = w!.Value, height = h!.Value;
        if (!(width >= 0.001 && height >= 0.001 && width <= 1e6 && height <= 1e6 && Math.Max(width / height, height / width) <= 10000))
            throw new PdfNotSupportedException(Say($"The SVG picture says that it is {width:G6} by {height:G6} pixels. NuxPdf takes sizes from 0.001 to 1,000,000, and shapes up to 10,000 times as long as they are wide."));
        double scale = Side / Math.Max(width, height);
        var items = new List<SvgItem>();
        (_width, _height, _whole) = (width, height, box is { } inner ? new(inner.Width, inner.Height) : new(width, height));
        Draw(root, SvgMatrix.Scale(scale, scale), new Style(), _whole, items, 0);
        foreach (string rule in _file.RulesLeftOut) LeaveOut(rule);
        return new(width * 0.75, height * 0.75, width * scale, height * scale, items, Listed(_leftOut.Select(one => one.Value > 1 ? Say($"{one.Key}, {one.Value:N0} times") : one.Key)), Listed(_fontsUsed));

        static string? Listed(IEnumerable<string> what)
        {
            const int most = 8;
            var all = what.ToList();
            return all.Count == 0 ? null : string.Join("; ", all.Take(most)) + (all.Count > most ? Say($"; and {all.Count - most} more") : "");
        }
    }

    private void LeaveOut(string what)
    {
        if (!_quiet) _leftOut[what] = _leftOut.GetValueOrDefault(what) + 1;
    }

    /// <summary>Called for everything that is drawn, before it is.</summary>
    /// <param name="steps">The lines and curves that are written for it, or what takes as much room.</param>
    /// <param name="things">How many shapes it counts for.</param>
    private void Count(int steps = 0, int things = 1)
    {
        _drawn += things;
        _steps += steps;
        if (_drawn > MostDrawn || _steps > MostSteps)
            throw new PdfNotSupportedException(Say($"The SVG picture draws more than {MostDrawn:N0} shapes or {MostSteps:N0} lines and curves, shapes that are used again included. That is more than NuxPdf takes. Simplify it in a drawing program, or save it as PNG."));
    }

    /// <summary>Refuses a number that a page cannot hold. Text comes to more than its place, so there is room to that.</summary>
    private static void InReach(params ReadOnlySpan<double> numbers)
    {
        foreach (double v in numbers) if (!(Math.Abs(v) <= 10_000_000)) throw SvgPath.OutOfReach();
    }

    // ---- lengths and places -----------------------------------------------------------------

    /// <summary>The room that a percentage is of.</summary>
    private readonly record struct View(double Width, double Height)
    {
        public double Diagonal => Math.Sqrt((Width * Width + Height * Height) / 2);
    }

    private double? Length(string? value, double whole, double em) => value is null ? null : Length(new SvgNumbers(value), whole, em);

    private double? Length(SvgNumbers from, double whole, double em) => NextLength(ref from, whole, em);

    private double? NextLength(ref SvgNumbers from, double whole, double em)
    {
        if (from.Next() is not { } v)
        {
            if (from.Rest.Contains("calc(", StringComparison.OrdinalIgnoreCase)) LeaveOut("values that have to be worked out (calc)");
            return null;
        }
        // Units can be written large too, and those of the window are of the whole picture.
        double? factor = from.Unit().ToString().ToLowerInvariant() switch
        {
            "" or "px" => 1, "pt" => 4.0 / 3, "pc" => 16, "in" => 96, "cm" => 96 / 2.54, "mm" => 96 / 25.4, "q" => 96 / 101.6, "%" => whole / 100, "em" => em, "rem" => _rootSize, "ex" => em / 2,
            "vw" or "svw" or "lvw" or "dvw" or "vi" => _width / 100, "vh" or "svh" or "lvh" or "dvh" or "vb" => _height / 100, "vmin" => Math.Min(_width, _height) / 100, "vmax" => Math.Max(_width, _height) / 100,
            "ch" or "ic" or "lh" or "rlh" or "cap" or "rcap" or "rch" or "rex" or "ric" or "cqw" or "cqh" or "cqi" or "cqb" or "cqmin" or "cqmax" => double.NaN,
            _ => null,
        };
        if (factor is double.NaN)
        {
            LeaveOut("lengths in units that NuxPdf does not know, such as ch");
            return null;
        }
        return v * factor;
    }

    private List<double> Lengths(string? text, double whole, double em, int most)
    {
        var all = new List<double>();
        if (text is null) return all;
        var from = new SvgNumbers(text);
        while (all.Count < most && NextLength(ref from, whole, em) is { } one) all.Add(one);
        return all;
    }

    /// <summary>What a percentage is of in a definition: of the picture that it stands in, not of the one that it is used in.</summary>
    private View RoomOf(SvgElement definition, View otherwise)
    {
        var one = definition.Parent;
        while (one is not null && one.Name is not ("svg" or "symbol")) one = one.Parent;
        return one is null ? otherwise : ViewBox(one) is { } box ? new(box.Width, box.Height) : one == _file.Root ? _whole : otherwise;
    }

    /// <summary>A size or a place that an attribute gives, or a style, which counts more (SVG 2, 7.2).</summary>
    private string? Placed(SvgElement element, string name) => _file.SettingsOf(element).FindLast(one => one.Name == name && !IsWorkedOut(one.Value)).Value is { } value && !value.Equals("auto", StringComparison.OrdinalIgnoreCase) ? value : null;

    /// <summary>Whether a value has to be worked out from others, which is told where it is read (<see cref="Set"/>).</summary>
    private static bool IsWorkedOut(string value) => value.Contains("var(", StringComparison.Ordinal) || value.Contains("calc(", StringComparison.Ordinal);

    private double? RootLength(string? value) => value is null || value.Contains('%') || Length(value, 0, 16) is not { } v || v == 0 ? null : v;

    private SvgBox? ViewBox(SvgElement element) =>
        Lengths(element["viewBox"], 1, 1, 4) is [var x, var y, > 0 and var w, > 0 and var h] ? new(x, y, w, h) : null;

    /// <summary>Puts a viewBox into a room of a size (SVG 1.1, 7.8).</summary>
    private static SvgMatrix Fit(SvgBox? box, string? how, double width, double height)
    {
        if (box is not { } b) return SvgMatrix.Identity;
        double sx = width / b.Width, sy = height / b.Height;
        how = how?.Trim() ?? "";
        if (how.StartsWith("none", StringComparison.Ordinal)) return new(sx, 0, 0, sy, -b.X * sx, -b.Y * sy);
        double s = how.EndsWith("slice", StringComparison.Ordinal) ? Math.Max(sx, sy) : Math.Min(sx, sy);
        double across = how.StartsWith("xMin", StringComparison.Ordinal) ? 0 : how.StartsWith("xMax", StringComparison.Ordinal) ? 1 : 0.5;
        double down = how.Contains("YMin", StringComparison.Ordinal) ? 0 : how.Contains("YMax", StringComparison.Ordinal) ? 1 : 0.5;
        return new(s, 0, 0, s, (width - b.Width * s) * across - b.X * s, (height - b.Height * s) * down - b.Y * s);
    }

    /// <summary>Reads a transformation, of an attribute or of a style (SVG 1.1, 7.6 and CSS Transforms 1, 13).</summary>
    private SvgMatrix Transform(string? text, View view, double em)
    {
        var all = SvgMatrix.Identity;
        if (text is null) return all;
        for (int at = 0; at < text.Length;)
        {
            int open = text.IndexOf('(', at), close = open < 0 ? -1 : text.IndexOf(')', open);
            if (close < 0)
            {
                if (text.AsSpan(at).Trim(" ,\t\r\n").Length > 0) return SvgMatrix.Identity;
                break;
            }
            string kind = text[at..open].Trim(' ', ',', '\t', '\r', '\n').ToLowerInvariant();
            var v = new double[16];
            int count = 0;
            bool lengths = kind.StartsWith("translate", StringComparison.Ordinal);
            var n = new SvgNumbers(text.AsSpan(open + 1, close - open - 1));
            while (count < 16 && n.SkipToToken())
            {
                double? next = lengths ? NextLength(ref n, count == 0 && kind != "translatey" ? view.Width : view.Height, em) : NextOf(ref n);
                if (next is null) { count = -1; break; }
                v[count++] = next.Value;
            }
            at = close + 1;
            double turn = v[0] * Math.PI / 180, other = v[1] * Math.PI / 180;
            SvgMatrix turned = new(Math.Cos(turn), Math.Sin(turn), -Math.Sin(turn), Math.Cos(turn), 0, 0);
            SvgMatrix? one = (kind, count) switch
            {
                ("matrix", 6) => new(v[0], v[1], v[2], v[3], v[4], v[5]),
                ("translate" or "translatex", 1) => SvgMatrix.Move(v[0], 0),
                ("translatey", 1) => SvgMatrix.Move(0, v[0]),
                ("translate", 2) or ("translate3d", 3) => SvgMatrix.Move(v[0], v[1]),
                ("scale", 1) => SvgMatrix.Scale(v[0], v[0]),
                ("scale", 2) or ("scale3d", 3) => SvgMatrix.Scale(v[0], v[1]),
                ("scalex", 1) => SvgMatrix.Scale(v[0], 1),
                ("scaley", 1) => SvgMatrix.Scale(1, v[0]),
                ("rotate" or "rotatez", 1) => turned,
                ("rotate", 3) => SvgMatrix.Move(v[1], v[2]).Of(turned).Of(SvgMatrix.Move(-v[1], -v[2])),
                ("skewx", 1) => new(1, 0, Math.Tan(turn), 1, 0, 0),
                ("skewy", 1) => new(1, Math.Tan(turn), 0, 1, 0, 0),
                ("skew", 1 or 2) => new(1, Math.Tan(other), Math.Tan(turn), 1, 0, 0),
                ("translatez" or "perspective", 1) => SvgMatrix.Identity,
                _ => null,
            };
            if (one is null)
            {
                // One that is known to browsers, and not a mistake, for which there is no transformation at all.
                if (kind is "matrix3d" or "rotate3d" or "rotatex" or "rotatey" || text.Contains("calc(", StringComparison.OrdinalIgnoreCase)) LeaveOut("transformations in space (transform)");
                return SvgMatrix.Identity;
            }
            all = all.Of(one.Value);
        }
        return all;

        // A number, a share or an angle.
        static double? NextOf(ref SvgNumbers n)
        {
            if (n.Next() is not { } number) return null;
            double? factor = n.Unit() switch { "" or "deg" => 1, "%" => 0.01, "turn" => 360, "rad" => 180 / Math.PI, "grad" => 0.9, _ => null };
            return number * factor;
        }
    }

    /// <summary>Where an element puts what is in it: the settings translate, rotate and scale, and the transformation, around a point (CSS Transforms 2, 5).</summary>
    /// <param name="s">Its style.</param>
    /// <param name="transform">The transformation.</param>
    /// <param name="view">What a percentage is of.</param>
    /// <param name="bounds">Works out the rectangle around the element, for one that is turned around a point of its own.</param>
    /// <param name="ofBox">Whether it is the whole picture, which is turned around its middle.</param>
    private SvgMatrix Placed(Style s, string? transform, View view, Func<SvgBox?> bounds, bool ofBox = false)
    {
        if (transform is null && s.Move is null && s.Turn is null && s.Grow is null) return SvgMatrix.Identity;
        if (s.OfOutline) LeaveOut("a point to turn around in shares of an element with its outline (transform-box)");
        var box = new SvgBox(0, 0, view.Width, view.Height);
        if (s.OfFill && !ofBox)
        {
            if (bounds() is not { } own) { LeaveOut("a point to turn around in shares of a size that is not known (transform-box)"); return SvgMatrix.Identity; }
            box = own;
        }
        var room = new View(box.Width, box.Height);
        double x = ofBox ? box.Width / 2 : 0, y = ofBox ? box.Height / 2 : 0;
        if (s.Origin is { } origin)
        {
            var words = Words(origin.ToLowerInvariant());
            // One alone is across, unless it says that it is not, and the other is the middle then. The third one is for depth.
            var (across, down) = words switch { [("top" or "bottom") and var one] => ("center", one), [var one] => (one, "center"), [("top" or "bottom") and var one, var two, ..] => (two, one), [var one, ("left" or "right") and var two, ..] => (two, one), [var one, var two, ..] => (one, two), _ => ("", "") };
            if (To(across, "left", "right", box.Width) is { } left && To(down, "top", "bottom", box.Height) is { } top) (x, y) = (left, top);
            else LeaveOut("a point to turn around that NuxPdf does not know (transform-origin)");

            double? To(string word, string begin, string end, double whole) => word == begin ? 0 : word == end ? whole : word == "center" ? whole / 2 : Length(word, whole, s.FontSize);
        }
        (x, y) = (x + box.X, y + box.Y);
        var all = SvgMatrix.Move(x, y);
        if (s.Move is { } move) all = all.Of(Transform($"translate({Joined(move)})", room, s.FontSize));
        if (s.Turn is { } turn) all = all.Of(Transform(turn.StartsWith("z ", StringComparison.OrdinalIgnoreCase) ? $"rotate({turn[2..]})" : $"rotate({turn})", room, s.FontSize));
        if (s.Grow is { } grow) all = all.Of(Transform($"scale({Joined(grow)})", room, s.FontSize));
        return all.Of(Transform(transform, room, s.FontSize)).Of(SvgMatrix.Move(-x, -y));

        // The third one is for depth.
        static string Joined(string value) => string.Join(' ', Words(value).Take(2));
    }

    /// <summary>Elements that show nothing where they stand: definitions, descriptions, parts of others, and what other programs keep there.</summary>
    private static readonly FrozenSet<string> Unseen = FrozenSet.Create(StringComparer.Ordinal, "#text", "#other", "defs", "title", "desc", "metadata", "style", "script", "symbol", "clipPath", "mask", "linearGradient", "radialGradient", "stop",
        "pattern", "marker", "filter", "view", "cursor", "color-profile", "font", "font-face", "glyph", "missing-glyph", "hkern", "vkern", "altGlyphDef", "tspan", "tref", "textPath", "mpath", "discard", "solidcolor", "solidColor", "hatch", "mesh", "meshgradient", "link");

    // ---- elements ---------------------------------------------------------------------------

    /// <summary>Adds what an element shows, and those inside it.</summary>
    /// <param name="element">The element.</param>
    /// <param name="at">From the coordinates that it stands in to those of the picture.</param>
    /// <param name="outer">The style of what it is in.</param>
    /// <param name="view">What a percentage is of.</param>
    /// <param name="to">The list.</param>
    /// <param name="depth">How many it is in; 0 for the whole picture.</param>
    /// <param name="given">The size that a use gives it.</param>
    private void Draw(SvgElement element, SvgMatrix at, Style outer, View view, List<SvgItem> to, int depth, (double? Width, double? Height) given = default)
    {
        SvgFile.HasRoom();
        switch (element.Name)
        {
            case "svg" or "g" or "a" or "switch" or "use" or "path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon" or "text" or "image": break;
            case "symbol" when _using.Contains(element): break;   // only drawn where it is used
            case "foreignObject": LeaveOut("parts of a web page (foreignObject)"); return;
            case "animate" or "animateTransform" or "animateMotion" or "set": Moves(); return;
            default:
                if (!Unseen.Contains(element.Name)) LeaveOut($"what the element {(element.Name.Length > 40 ? element.Name[..40] + "..." : element.Name)} shows");
                return;
        }
        if (element.Parent is not { Name: "switch" } && !IsForAll(element)) return;
        if (depth > SvgFile.MostDepth) throw new PdfNotSupportedException(Say($"The SVG picture has more than {SvgFile.MostDepth} elements inside one another, those that are used again included. That is more than NuxPdf takes."));
        Count();
        var s = StyleOf(element, outer, view);
        // The whole picture is there whatever it says of itself, and the color behind it is not moved, cut or faded with it.
        if (depth == 0) Behind(s, at, to);
        else if (s.None) return;
        var path = ShapeOf(element, view, s);
        var bounds = path?.Bounds(SvgMatrix.Identity);
        bool all = depth == 0;
        var turned = Placed(s, s.Transform, all ? new(_width, _height) : view, () => path is null ? SizeOf(element, s, view, depth, given) : bounds, all);
        at = at.Of(turned);
        if (at.A * at.D - at.B * at.C == 0) return;
        if (!s.Hidden || path is null) Tell(s, Where.Drawn);

        // A line has nothing in it to fill.
        if (path is not null && (element.Name == "line" || !path.HasArea(at))) s.Fill = default;
        if (all) bounds = new(0, 0, _width, _height);
        else if (path is null && (AsksForBounds(s.Clip, "clipPathUnits") || AsksForBounds(s.Mask, "maskContentUnits") || s.Mask is { } one && one["maskUnits"] != "userSpaceOnUse"))
            bounds = SizeOf(element, s, view, depth, given);
        var clips = new List<(string, bool)>();
        var masks = new List<SvgMask>();
        // What is cut out of an element is in the coordinates of what is in it; for the whole picture, in pixels.
        var content = at;
        if (path is null && !all)
        {
            if (Within(element, s, view, given) is not { } within) return;
            content = at.Of(within.Content);
        }
        if (s.Clip is { } clip && !Cut(clip, content, bounds, view, clips, masks, depth)) return;
        if (s.Mask is { } mask && !Mask(mask, content, bounds, view, masks, depth)) return;
        // It shows nothing outside of its edge, which moves with it.
        if (all && turned != SvgMatrix.Identity) clips.Add((Rectangle(0, 0, _width, _height).Write(at), false));

        // One color fades by itself. Everything else does as a whole.
        bool alone = path is not null && (s.Fill.Kind == PaintKind.None || s.Stroke.Kind == PaintKind.None);
        double opacity = alone ? 1 : s.Opacity;
        int groups = Math.Max(masks.Count, clips.Count > 0 || opacity < 1 ? 1 : 0);
        Enter(groups);
        var items = groups > 0 ? [] : to;
        if (all) at = at.Of(Fit(ViewBox(element), element["preserveAspectRatio"], _width, _height));
        if (path is null) Inside(element, at, s, view, items, depth, given);
        else
        {
            if (element.Children.Any(child => child.Name is "animate" or "animateTransform" or "animateMotion" or "set")) Moves();
            if (!s.Hidden) Shape(element, path, at, s, view, bounds, alone ? s.Opacity : 1, items);
        }
        _groups -= groups;
        if (groups == 0 || items.Count == 0) return;
        for (int i = masks.Count - 1; i > 0; i--) items = [new SvgGroup(items, [], 1, masks[i])];
        to.Add(new SvgGroup(items, clips, opacity, masks.Count > 0 ? masks[0] : null));
    }

    /// <summary>Paints the color that a program for the web has behind the whole picture.</summary>
    private void Behind(Style s, SvgMatrix at, List<SvgItem> to)
    {
        if (s.Background is { } color && color.Opacity > 0) to.Add(new SvgShape(Rectangle(0, 0, _width, _height).Write(at), false, new(color.Color, color.Opacity), null));
    }

    // ---- languages and extensions -----------------------------------------------------------

    /// <summary>Whether an element is for every program. No program for pictures knows an extension that is named here.</summary>
    private static bool IsForPrograms(SvgElement element) => element["requiredExtensions"] is null;

    private static bool IsInEnglish(SvgElement element) =>
        element["systemLanguage"] is not { } all || all.Split(',', StringSplitOptions.TrimEntries).Any(one => one.Equals("en", StringComparison.OrdinalIgnoreCase) || one.StartsWith("en-", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether an element is drawn where nothing else can take its place. A PDF has one language for all who read it, and which one is not known here: English, as in a program that is set up so.</summary>
    private bool IsForAll(SvgElement element)
    {
        if (!IsForPrograms(element)) return false;
        if (IsInEnglish(element)) return true;
        LeaveOut("what is only shown in another language than English (systemLanguage)");
        return false;
    }

    /// <summary>The one of the elements in a switch that is drawn: the one for every language, else the English one, else the first, which is told.</summary>
    private SvgElement? Chosen(SvgElement element)
    {
        var all = element.Children.Where(child => child.Name is not ("#text" or "#other" or "title" or "desc" or "metadata") && IsForPrograms(child)).ToList();
        // A part of a web page is mostly there for browsers, with a drawing for all others behind it.
        var drawn = all.Where(child => child.Name != "foreignObject").ToList();
        if ((drawn.Find(child => child["systemLanguage"] is null) ?? drawn.Find(IsInEnglish)) is { } one)
        {
            // Browsers show the first that they can. That of a diagram program can say more than the text for all others, which is one line and often cut off.
            if (all.Exists(child => child.Name == "foreignObject" && IsInEnglish(child)) && all.FindIndex(child => child.Name == "foreignObject" && IsInEnglish(child)) < all.IndexOf(one))
                LeaveOut("labels that are parts of a web page, in whose place is the plain text for other programs, which can be shorter (foreignObject)");
            return one;
        }
        if (drawn.Count > 0) LeaveOut("the other languages of what is there in several, none of them English (systemLanguage)");
        return drawn.Count > 0 ? drawn[0] : all.Count > 0 ? all[0] : null;
    }

    private void Moves() => LeaveOut("movement: the picture is shown as it is without it (animate)");

    private void Enter(int groups)
    {
        if ((_groups += groups) > MostGroups)
            throw new PdfNotSupportedException(Say($"The SVG picture has more than {MostGroups} groups inside one another that are cut out, faded or masked. That is more than NuxPdf takes. Take groups out of one another in a drawing program."));
        // Each is an object of its own in the PDF.
        Count(0, 10 * groups);
    }

    /// <summary>The room that an element makes for what is in it.</summary>
    /// <param name="Frame">Where its corner is.</param>
    /// <param name="Content">Where the coordinates of what is in it begin.</param>
    /// <param name="Width">Its width, which only a picture in the picture has.</param>
    /// <param name="Height">Its height.</param>
    /// <param name="View">What a percentage is of in it.</param>
    private readonly record struct Room(SvgMatrix Frame, SvgMatrix Content, double Width, double Height, View View);

    /// <summary>The room of an element inside the picture, or null for one without any size, which shows nothing.</summary>
    private Room? Within(SvgElement element, Style s, View view, (double? Width, double? Height) given)
    {
        if (element.Name is not ("use" or "svg" or "symbol")) return new(SvgMatrix.Identity, SvgMatrix.Identity, 0, 0, view);
        // Of these, browsers take only the place of a use from a style.
        string? Given(string name) => element.Name == "use" ? Placed(element, name) : element[name];
        double? Across(string name) => Length(Given(name), view.Width, s.FontSize);
        double? Down(string name) => Length(Given(name), view.Height, s.FontSize);
        var move = SvgMatrix.Move(Across("x") ?? 0, Down("y") ?? 0);
        if (element.Name == "use") return new(move, move, 0, 0, view);
        double w = given.Width ?? Across("width") ?? view.Width, h = given.Height ?? Down("height") ?? view.Height;
        if (!(w > 0 && h > 0)) return null;
        var box = ViewBox(element);
        return new(move, move.Of(Fit(box, element["preserveAspectRatio"], w, h)), w, h, box is { } b ? new(b.Width, b.Height) : new(w, h));
    }

    private void Inside(SvgElement element, SvgMatrix at, Style s, View view, List<SvgItem> to, int depth, (double? Width, double? Height) given)
    {
        switch (element.Name)
        {
            case "text": Text(element, at, s, view, to); return;
            case "image": Image(element, at, s, view, to); return;
            case "use":
            {
                if (element.Reference is not { } id) return;
                if (!id.StartsWith('#')) { LeaveOut("parts that are in another file (use)"); return; }
                if (_file.Find(id) is not { } used) return;
                if (!_using.Add(used)) { LeaveOut("a part that uses itself (use)"); return; }
                Draw(used, at.Of(Within(element, s, view, given)!.Value.Content), s, view, to, depth + 1, (Length(element["width"], view.Width, s.FontSize), Length(element["height"], view.Height, s.FontSize)));
                _using.Remove(used);
                return;
            }
            case "switch":
                if (Chosen(element) is { } one) Draw(one, at, s, view, to, depth + 1);
                return;
            case "svg" or "symbol" when depth > 0:
            {
                if (Within(element, s, view, given) is not { } room) return;
                bool cut = !s.Overflows;
                if (cut) Enter(1);
                var inside = cut ? [] : to;
                foreach (var child in element.Children) Draw(child, at.Of(room.Content), s, room.View, inside, depth + 1);
                if (!cut) return;
                _groups--;
                if (inside.Count > 0) to.Add(new SvgGroup(inside, [(Rectangle(0, 0, room.Width, room.Height).Write(at.Of(room.Frame)), false)]));
                return;
            }
            default:
                foreach (var child in element.Children) Draw(child, at, s, view, to, depth + 1);
                return;
        }
    }

    private static SvgPath Rectangle(double x, double y, double w, double h)
    {
        var p = new SvgPath();
        p.Move(x, y);
        p.Line(x + w, y);
        p.Line(x + w, y + h);
        p.Line(x, y + h);
        p.Close();
        return p;
    }

    /// <summary>The path of an element that is a shape, or null for any other element.</summary>
    private SvgPath? ShapeOf(SvgElement e, View view, Style s)
    {
        double X(string name) => Length(Placed(e, name), view.Width, s.FontSize) ?? 0;
        double Y(string name) => Length(Placed(e, name), view.Height, s.FontSize) ?? 0;
        // "auto" is no number: the other one of the two counts.
        double? Round(string name, double whole) => Length(Placed(e, name), whole, s.FontSize) is >= 0 and var v ? v : null;
        var p = new SvgPath();
        switch (e.Name)
        {
            case "path":
                if ((s.Data ?? e["d"]) is { } d && d.AsSpan().Trim() is not ("" or "none") && !p.Read(d, MostSteps)) LeaveOut("the rest of a path behind a mistake in it");
                break;
            case "rect":
            {
                double x = X("x"), y = Y("y"), w = X("width"), h = Y("height");
                double? rx = Round("rx", view.Width), ry = Round("ry", view.Height);
                if (!(w > 0 && h > 0)) break;
                double a = Math.Clamp(rx ?? ry ?? 0, 0, w / 2), b = Math.Clamp(ry ?? rx ?? 0, 0, h / 2);
                if (a == 0 || b == 0) { p = Rectangle(x, y, w, h); break; }
                p.Move(x + a, y);
                p.Line(x + w - a, y);
                p.Arc(a, b, 0, false, true, x + w, y + b);
                p.Line(x + w, y + h - b);
                p.Arc(a, b, 0, false, true, x + w - a, y + h);
                p.Line(x + a, y + h);
                p.Arc(a, b, 0, false, true, x, y + h - b);
                p.Line(x, y + b);
                p.Arc(a, b, 0, false, true, x + a, y);
                p.Close();
                break;
            }
            case "circle":
                if ((Length(Placed(e, "r"), view.Diagonal, s.FontSize) ?? 0) is var r and > 0) p.Ellipse(X("cx"), Y("cy"), r, r);
                break;
            case "ellipse":
            {
                // One of the two alone is that of a circle (SVG 2, 10.4).
                double? ex = Round("rx", view.Width), ey = Round("ry", view.Height);
                if ((ex ?? ey) is > 0 and var across && (ey ?? ex) is > 0 and var down) p.Ellipse(X("cx"), Y("cy"), across, down);
                break;
            }
            case "line":
                p.Move(Length(e["x1"], view.Width, s.FontSize) ?? 0, Length(e["y1"], view.Height, s.FontSize) ?? 0);
                p.Line(Length(e["x2"], view.Width, s.FontSize) ?? 0, Length(e["y2"], view.Height, s.FontSize) ?? 0);
                break;
            case "polyline" or "polygon":
            {
                var n = new SvgNumbers(e["points"] ?? "");
                while (p.Steps <= MostSteps && n.Next() is { } x && n.Next() is { } y)
                    if (p.IsEmpty) p.Move(x, y);
                    else p.Line(x, y);
                if (e.Name == "polygon" && !p.IsEmpty) p.Close();
                break;
            }
            default: return null;
        }
        Count(p.Steps, 0);
        return p;
    }

    private void Shape(SvgElement element, SvgPath path, SvgMatrix at, Style s, View view, SvgBox? bounds, double fades, List<SvgItem> to)
    {
        if (path.IsEmpty) return;
        // A mark in the middle is on a line of more than one part.
        if (element.Name is "path" or "line" or "polyline" or "polygon") foreach (var note in s.Notes) if (note.Where == Where.Lines && (note.Setting != "marker-mid" || path.Steps > 2)) LeaveOut(note.Message);
        var fill = Painted(s.Fill, s, s.FillOpacity * fades, at, view, bounds);
        SvgStroke? stroke = null;
        double width = s.StrokeIsShare ? s.StrokeWidth / 100 * view.Diagonal : s.StrokeWidth;
        if (width > 0 && Painted(s.Stroke, s, s.StrokeOpacity * fades, at, view, bounds) is { } paint)
        {
            double scale = at.Size;
            // At the size that the picture has in its file, an outline that does not grow is as wide as any other.
            double whole = Side / Math.Max(_width, _height);
            if (at.KeepsShape && Math.Abs(scale - whole) <= 1e-6 * whole) s.Note("vector-effect");
            Tell(s, Where.Outline);
            var settings = new StringBuilder();
            SvgPath.Number(settings, width * scale);
            settings.Append("w ").Append(s.Cap).Append(" J ").Append(s.Join).Append(" j ");
            SvgPath.Number(settings, Math.Min(s.Miter, 1e6));
            settings.Append("M [");
            // The length that the file gives the shape, which its dashes are measured in (SVG 2, 9.6.1).
            double Of((double Length, bool IsShare) one) => one.IsShare ? one.Length / 100 * view.Diagonal : one.Length;
            double? said = s.Dashes.Length > 0 ? Length(element["pathLength"], 0, 0) : null;
            double longer = said > 0 ? path.LengthOf(exact: true) / said.Value : 1;
            // In a length of 0 there are none, as in browsers.
            double round = said == 0 ? 0 : s.Dashes.Sum(Of) * longer;
            double dashes = round > 0 ? path.LengthOf(exact: false) / round * s.Dashes.Length * (1 + width * scale / 25) : 0;
            // One that is wide is more work to show. Each number has three places, and dashes of 0 would be a mistake in the PDF.
            bool tooMany = s.Dashes.Length > 2 * MostDashValues || dashes > MostDashes - _dashes || round > 0 && round * scale <= 0.05;
            if (tooMany) LeaveOut("dashes that are too small or too many, so that the line is drawn whole (stroke-dasharray)");
            if (round > 0 && !tooMany)
            {
                _dashes += dashes;
                Count(s.Dashes.Length, 0);
                foreach (double dash in s.Dashes.Select(Of)) SvgPath.Number(settings, dash * longer * scale);
                settings.Append("] ");
                // Taken into one round of the dashes: it may not be below 0.
                double offset = Of(s.DashOffset) * longer % round;
                SvgPath.Number(settings, (offset < 0 ? offset + round : offset) * scale);
            }
            else settings.Append("] 0 ");
            settings.Append("d ");
            // An outline that is stretched is wider one way than the other.
            bool own = !at.KeepsShape;
            if (own)
            {
                InReach(at.A / scale, at.B / scale, at.C / scale, at.D / scale, at.E, at.F);
                Count(path.Steps, 0);
            }
            stroke = new(own ? path.Write(SvgMatrix.Scale(scale, scale)) : null, own ? at.Of(SvgMatrix.Scale(1 / scale, 1 / scale)) : null, paint, settings.ToString());
        }
        if (fill is null && stroke is null) return;
        string written = path.Write(at);
        if (s.StrokeFirst && fill is not null && stroke is not null)
        {
            Count(path.Steps, 0);
            to.Add(new SvgShape(written, s.EvenOdd, null, stroke));
            stroke = null;
        }
        to.Add(new SvgShape(written, s.EvenOdd, fill, stroke));
    }
}

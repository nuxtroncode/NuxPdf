using System.Text;

namespace NuxPdf.Imaging.Vector;

// What shapes are painted with, and what is seen of them: colors, gradients, areas that are cut out, and masks.
internal sealed partial class SvgReader
{
    private SvgPaint? Painted(Paint paint, Style s, double opacity, SvgMatrix at, View view, SvgBox? bounds)
    {
        if (opacity <= 0 || paint.Kind == PaintKind.None) return null;
        if (paint.IsCurrent) paint = paint with { Color = s.Current.Color, Opacity = s.Current.Opacity };
        if (paint.Element is { Name: "linearGradient" or "radialGradient" } gradient) return Gradient(gradient, opacity, at, view, bounds);
        if (paint.Element is { Name: "pattern" }) LeaveOut("patterns that fill a shape (pattern)");
        return paint.Opacity > 0 ? new(paint.Color, opacity * paint.Opacity) : null;
    }

    // The colors of each gradient, by the element that has them.
    private readonly Dictionary<SvgElement, List<(double At, PdfColor Color, double Opacity)>> _stops = new(ReferenceEqualityComparer.Instance);

    private SvgPaint? Gradient(SvgElement element, double opacity, SvgMatrix at, View view, SvgBox? bounds)
    {
        // What it does not say itself, the gradient that it names says.
        var chain = new List<SvgElement>();
        for (var one = element; one is { Name: "linearGradient" or "radialGradient" } && !chain.Contains(one) && chain.Count < 20; one = _file.Find(one.Reference))
        {
            _file.Spend(one.Weight);
            chain.Add(one);
        }
        string? Given(string name) => chain.Find(one => one[name] is not null)?[name];
        double Get(string name, string otherwise, double whole) => Length(Given(name) ?? otherwise, whole, 16) ?? 0;

        var stops = chain.Select(StopsOf).FirstOrDefault(list => list.Count > 0);
        if (stops is null) return null;
        var place = at;
        view = RoomOf(element, view);
        bool ofShape = Given("gradientUnits") != "userSpaceOnUse";
        var inShape = ofShape ? new(1, 1) : view;
        var own = StyleOf(element, Around(element), inShape);
        var turned = Placed(own, own.Transform ?? (Given("gradientTransform") is { } further && SvgFile.IsTransform(further, inStyle: false) ? further : null), inShape, () => new SvgBox(0, 0, 0, 0));
        // One that is pressed flat paints nothing, as in browsers.
        if (own.None || turned.A * turned.D - turned.B * turned.C == 0) return null;
        var last = new SvgPaint(stops[^1].Color, opacity * stops[^1].Opacity);
        if (stops.TrueForAll(stop => stop == stops[0])) return last;
        if (ofShape)
        {
            // In shares of a line that is upright or level, there is none (SVG 1.1, 7.11).
            if (bounds is not { Width: > 0, Height: > 0 } box) return null;
            place = at.Of(SvgMatrix.Onto(box));
        }
        view = inShape;
        place = place.Of(turned);
        if (own.Linear) LeaveOut("colors that are mixed in another way (color-interpolation)");
        if (Given("spreadMethod") is "reflect" or "repeat") LeaveOut("gradients that begin again (spreadMethod)");
        double[] c;
        if (element.Name == "linearGradient")
        {
            c = [Get("x1", "0%", view.Width), Get("y1", "0%", view.Height), Get("x2", "100%", view.Width), Get("y2", "0%", view.Height)];
            if (c[0] == c[2] && c[1] == c[3]) return last;
        }
        else
        {
            double cx = Get("cx", "50%", view.Width), cy = Get("cy", "50%", view.Height), r = Get("r", "50%", view.Diagonal), fr = Get("fr", "0%", view.Diagonal);
            double fx = Length(Given("fx"), view.Width, 16) ?? cx, fy = Length(Given("fy"), view.Height, 16) ?? cy;
            if (!(r > 0) || fr < 0 || fr >= r) return last;
            // The point it starts from has to be inside the circle.
            double off = double.Hypot(fx - cx, fy - cy), most = 0.99 * (r - fr);
            if (off > most) (fx, fy) = (cx + (fx - cx) * most / off, cy + (fy - cy) * most / off);
            c = [fx, fy, fr, cx, cy, r];
        }
        // In numbers of the size of the picture, so that none of them is lost to rounding.
        double scale = place.Size;
        if (!(scale is > 1e-9 and < 1e9) || !Array.TrueForAll(c, v => Math.Abs(v * scale) < 1e9)) return last;
        // Each shape has objects of its own for it in the PDF, and what shows it works the colors out for each point: twice where they fade.
        bool fades = !stops.TrueForAll(stop => stop.Opacity == stops[0].Opacity);
        double share = bounds is { } around ? Math.Min(around.Width * around.Height * at.Size * at.Size / Side / Side, 1) : 0;
        Count(20 + stops.Count * (fades ? 10 : 3) + (int)(share * (fades ? 2000 : 1000)), 0);
        return new(last.Color, opacity, new([.. c.Select(v => v * scale)], place.Of(SvgMatrix.Scale(1 / scale, 1 / scale)), stops));
    }

    /// <summary>The colors that a gradient has itself, from 0 to 1 and each behind the one before, as the functions of PDF need them.</summary>
    private List<(double At, PdfColor Color, double Opacity)> StopsOf(SvgElement gradient)
    {
        if (_stops.TryGetValue(gradient, out var known)) return known;
        const double least = 1e-5;
        var all = new List<(double At, PdfColor Color, double Opacity)>();
        var outer = StyleOf(gradient, Around(gradient), default);
        foreach (var stop in gradient.Children)
        {
            if (stop.Name != "stop") continue;
            if (all.Count > MostStops) throw new PdfNotSupportedException(PdfWarningLog.Say($"A gradient of the SVG picture has more than {MostStops:N0} colors, which is more than NuxPdf takes. Simplify it in a drawing program, or save it as PNG."));
            // Each is an object of its own in the PDF.
            Count(2, 4);
            var s = StyleOf(stop, outer, default);
            double at = Share(stop["offset"] ?? "0") ?? 0;
            var color = (s.StopColor.Color, s.StopColor.Opacity * s.StopOpacity);
            if (all.Count == 0 && at > 0) all.Add((0, color.Color, color.Item2));
            all.Add((all.Count == 0 ? at : Math.Max(at, all[^1].At + least), color.Color, color.Item2));
        }
        if (all.Count == 0) return _stops[gradient] = all;
        if (all[^1].At < 1) all.Add(all[^1] with { At = 1 });
        double end = all[^1].At;
        return _stops[gradient] = end == 1 ? all : [.. all.Select(stop => stop with { At = stop.At / end })];
    }

    // ---- the size of a group ----------------------------------------------------------------

    private static bool AsksForBounds(SvgElement? of, string units) => of?[units] == "objectBoundingBox";

    // Whether there was text in what was measured.
    private bool _hasText;

    /// <summary>The size of an element that is no shape, in its own coordinates, for what is cut out of it or masks it; or null where it is not known.</summary>
    private SvgBox? SizeOf(SvgElement element, Style s, View view, int depth, (double? Width, double? Height) given)
    {
        bool before = _quiet;
        (_quiet, _hasText) = (true, false);
        var bounds = BoundsOf(element, SvgMatrix.Identity, s, view, depth, given, isInside: true);
        _quiet = before;
        if (!_hasText) return bounds;
        // The area of a mask leaves the whole of what it is for in most files, and does no harm where it is not known.
        double Edge(string name, double otherwise) => Share(s.Mask![name] ?? "") ?? otherwise;
        if (AsksForBounds(s.Clip, "clipPathUnits") || AsksForBounds(s.Mask, "maskContentUnits")
            || s.Mask is { } mask && mask["maskUnits"] != "userSpaceOnUse" && (Edge("x", 0) > 0 || Edge("y", 0) > 0 || Edge("x", 0) + Edge("width", 1) < 1 || Edge("y", 0) + Edge("height", 1) < 1))
            LeaveOut("the size of text in an area that is cut out, or a mask, in shares of that size (clipPathUnits, maskContentUnits, maskUnits)");
        return null;
    }

    /// <summary>The rectangle around the shapes of a group (SVG 2, 8.10), or null where there is none or there is text, whose size is known when it is drawn.</summary>
    private SvgBox? BoundsOf(SvgElement element, SvgMatrix at, Style s, View view, int depth, (double? Width, double? Height) given = default, bool isInside = false)
    {
        SvgFile.HasRoom();
        SvgBox? all = null;
        _hasText |= element.Name == "text";
        double? Across(string name) => Length(Placed(element, name), view.Width, s.FontSize);
        double? Down(string name) => Length(Placed(element, name), view.Height, s.FontSize);
        if (Within(element, s, view, given) is not { } room) return null;
        if (!isInside) at = at.Of(room.Content);
        view = room.View;
        switch (element.Name)
        {
            case "use":
                if (_file.Find(element.Reference) is not { } used || !_using.Add(used)) return null;
                Add(used, at, view, (Length(element["width"], view.Width, s.FontSize), Length(element["height"], view.Height, s.FontSize)));
                _using.Remove(used);
                return all;
            case "image":
                return Rectangle(0, 0, Across("width") ?? 0, Down("height") ?? 0).Bounds(at.Of(SvgMatrix.Move(Across("x") ?? 0, Down("y") ?? 0)));
            default:
                if (element.Name == "switch")
                {
                    if (Chosen(element) is { } chosen) Add(chosen, at, view);
                    return all;
                }
                foreach (var child in element.Children) if (IsForAll(child)) Add(child, at, view);
                return all;
        }

        void Add(SvgElement one, SvgMatrix place, View room, (double? Width, double? Height) size = default)
        {
            bool group = one.Name is "g" or "text" or "a" or "switch" or "use" or "svg" or "image" || one.Name == "symbol" && _using.Contains(one);
            if (!group && one.Name is not ("path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon") || depth > SvgFile.MostDepth) return;
            var style = StyleOf(one, s, room);
            if (style.None) return;
            var shape = group ? null : ShapeOf(one, room, style);
            place = place.Of(Placed(style, style.Transform, room, () => shape is null ? BoundsOf(one, SvgMatrix.Identity, style, room, depth + 1, size) : shape.Bounds(SvgMatrix.Identity)));
            // Of a shape that is turned it is the rectangle around its own one, as in browsers.
            all = SvgBox.Around(all, group ? BoundsOf(one, place, style, room, depth + 1, size) : shape?.Bounds(SvgMatrix.Identity) is { } box ? Rectangle(box.X, box.Y, box.Width, box.Height).Bounds(place) : null);
        }
    }

    // Whether text is drawn for the area that its letters have, whatever color they are.
    private bool _asArea;

    // ---- areas that are cut out -------------------------------------------------------------

    /// <summary>Adds what a clipPath leaves: as a path where one can say it, else as a mask. False when it leaves nothing.</summary>
    private bool Cut(SvgElement clip, SvgMatrix at, SvgBox? bounds, View view, List<(string, bool)> paths, List<SvgMask> masks, int depth)
    {
        SvgFile.HasRoom();
        if (depth > SvgFile.MostDepth || !_using.Add(clip)) return true;
        Count();
        view = RoomOf(clip, view);
        var s = StyleOf(clip, Around(clip), view);
        if (s.None) { _using.Remove(clip); return true; }
        TellOf(s, "clip-path");
        var inner = at.Of(Placed(s, s.Transform, view, () => bounds));
        bool known = true;
        // A percentage in it is still of the picture, and not of the shape, as in browsers.
        if (clip["clipPathUnits"] == "objectBoundingBox")
        {
            if (bounds is { } box) inner = inner.Of(SvgMatrix.Onto(box));
            else known = false;
        }
        var parts = new List<(string Path, SvgBox Box, bool EvenOdd)>();
        var texts = new List<SvgItem>();
        foreach (var child in known ? clip.Children : [])
        {
            if (child.Name is "#text" or "#other" || !IsForAll(child)) continue;
            var (shape, place, cs) = (child, inner, StyleOf(child, s, view));
            if (child.Name == "use" && _file.Find(child.Reference) is { } used)
            {
                if (cs.None) continue;
                place = inner.Of(Placed(cs, cs.Transform, view, () => null)).Of(SvgMatrix.Move(Length(Placed(child, "x"), view.Width, cs.FontSize) ?? 0, Length(Placed(child, "y"), view.Height, cs.FontSize) ?? 0));
                (shape, cs) = (used, StyleOf(used, cs, view));
            }
            if (cs.None || cs.Hidden) continue;
            TellOf(cs, "clip-path");
            if (cs.Clip is not null) LeaveOut("an area that is cut out of one that is cut out itself (clip-path in clipPath)");
            var outline = ShapeOf(shape, view, cs);
            place = place.Of(Placed(cs, cs.Transform, view, () => outline?.Bounds(SvgMatrix.Identity)));
            if (shape.Name == "text")
            {
                _asArea = true;
                Text(shape, place, cs, view, texts);
                _asArea = false;
            }
            else if (outline is { IsEmpty: false } path && shape.Name != "line" && path.HasArea(place))
            {
                Count();
                parts.Add((path.Write(place), path.Bounds(place) ?? default, cs.ClipEvenOdd));
            }
        }
        // In one path, shapes that lie over one another can take from each other what both leave.
        const int mostCompared = 50;
        bool one = texts.Count == 0 && parts.TrueForAll(part => part.EvenOdd == parts[0].EvenOdd) && (parts.Count < 2 || parts.Count <= mostCompared && !AnyOverlap());
        if (one && parts.Count > 0) paths.Add((string.Concat(parts.Select(part => part.Path)), parts[0].EvenOdd));
        else if (!one) masks.Add(new([.. parts.Select(part => new SvgShape(part.Path, part.EvenOdd, new(PdfColor.Black, 1), null)), .. texts], ByOpacity: true));
        bool leaves = !known || parts.Count + texts.Count > 0;
        if (leaves && s.Clip is { } more) leaves = Cut(more, at, bounds, view, paths, masks, depth + 1);
        _using.Remove(clip);
        return leaves;

        bool AnyOverlap()
        {
            for (int i = 1; i < parts.Count; i++)
                for (int j = 0; j < i; j++)
                    if (parts[i].Box.Overlaps(parts[j].Box)) return true;
            return false;
        }
    }

    // ---- masks ------------------------------------------------------------------------------

    /// <summary>Adds what a mask leaves. False when it leaves nothing.</summary>
    private bool Mask(SvgElement mask, SvgMatrix at, SvgBox? bounds, View view, List<SvgMask> masks, int depth)
    {
        if (!_using.Add(mask)) return true;
        Count();
        view = RoomOf(mask, view);
        var s = StyleOf(mask, Around(mask), view);
        if (s.None) { _using.Remove(mask); return true; }
        TellOf(s, "clip-path");
        TellOf(s, "mask");
        if (s.Linear) LeaveOut("colors that are mixed in another way (color-interpolation)");
        if (s.Clip is not null || s.Mask is not null) LeaveOut("a mask that is cut out or masked itself (mask)");
        var place = at;
        bool known = true;
        if (mask["maskContentUnits"] == "objectBoundingBox")
        {
            if (bounds is { } box) place = at.Of(SvgMatrix.Onto(box));
            else known = false;
        }
        bool leaves = true;
        if (known)
        {
            Enter(2);
            IReadOnlyList<SvgItem> items = [];
            var inside = new List<SvgItem>();
            foreach (var child in mask.Children) Draw(child, place, s, view, inside, depth + 1);
            items = inside;
            _groups -= 2;
            // Outside of its own area nothing is seen.
            bool own = mask["maskUnits"] == "userSpaceOnUse";
            if (items.Count > 0 && (own ? at : bounds is { } b ? at.Of(SvgMatrix.Onto(b)) : (SvgMatrix?)null) is { } area)
            {
                var whole = own ? view : new(1, 1);
                double Get(string name, string otherwise, double of) => Length(mask[name] ?? otherwise, of, s.FontSize) ?? 0;
                var (w, h) = (Get("width", "120%", whole.Width), Get("height", "120%", whole.Height));
                items = w > 0 && h > 0 ? [new SvgGroup(items, [(Rectangle(Get("x", "-10%", whole.Width), Get("y", "-10%", whole.Height), w, h).Write(area), false)])] : [];
            }
            leaves = items.Count > 0;
            masks.Add(new(items, s.MaskByOpacity));
        }
        _using.Remove(mask);
        return leaves;
    }
}

using System.Globalization;
using System.Text;
using NuxPdf.Imaging.Vector;
using NuxPdf.Objects;
using static NuxPdf.PdfWarningLog;

namespace NuxPdf;

// SVG pictures (NUXPDF-245). Each is drawn once, on a sheet that is no page of the document, and the form made of it is shown wherever the picture is.
public sealed partial class PdfDocument
{
    private readonly Dictionary<PdfImage, (PdfRef Form, PdfRef? AsOne, PdfPage Sheet)> _vectors = new();
    // Found by the object, as _imageOf has the pictures of dots.
    private readonly Dictionary<PdfRef, PdfImage> _vectorOf = new(ReferenceEqualityComparer.Instance);
    private HashSet<PdfImage>? _incompleteImages;

    /// <summary>The name of the form that draws an SVG picture in the unit square, as a picture of dots is drawn.</summary>
    /// <param name="page">The page it is drawn on, which takes over what PDF/A asks of a page.</param>
    /// <param name="image">The picture.</param>
    /// <param name="depth">How many calls of <see cref="PdfGraphics.Save"/> it is drawn within.</param>
    /// <param name="asOne">For one that is drawn with an opacity: it fades as a whole.</param>
    internal string BindVector(PdfPage page, PdfImage image, int depth, bool asOne)
    {
        if (!_vectors.TryGetValue(image, out var made))
        {
            var (form, sheet) = new VectorPainter(page, image.Vector!).Whole();
            _vectors[image] = made = (form, null, sheet);
            _vectorOf[form] = image;
        }
        if (asOne && made.AsOne is null) _vectors[image] = made = made with { AsOne = new PdfRef(AsOne(made.Form)) };
        page.HasWhatIsOn(made.Sheet, depth);
        return Register(page, "XObject", "UbV", asOne ? made.AsOne! : made.Form);
    }

    /// <summary>Lists what an SVG picture has that is not drawn: once for a picture.</summary>
    internal void ImageIsIncomplete(PdfPage page, PdfImage image)
    {
        if (image.Vector?.Warning is not { } message) return;
        var listed = _incompleteImages ??= [];
        if (listed.Count > MostSmallCodes || !listed.Add(image)) return;
        int number = NumberOf(page);
        _log.Note(PdfWarningKind.ImageIncomplete, listed.Count > MostSmallCodes
            ? Say($"More than {MostSmallCodes} pictures of this document are not shown whole. The first {MostSmallCodes} are listed, and the others are not.")
            : (number > 0 ? Say($"Page {number}: ") : "A page that is not in the document: ") + message);
    }

    /// <summary>The number of a page for a message, from 1; for what is drawn for an SVG picture that of the page it is on. 0 for a page that is not in the document.</summary>
    internal int NumberOf(PdfPage page) => _pages.IndexOf(page.DrawnFor ?? page) + 1;
}

/// <summary>Writes the shapes of one SVG picture for one document.</summary>
/// <param name="page">The page it is drawn on first.</param>
/// <param name="picture">The picture.</param>
internal sealed class VectorPainter(PdfPage page, SvgPicture picture)
{
    private readonly PdfDocument _doc = page.Document;
    // The functions of a gradient's colors, and of their opacity: many shapes can have one gradient.
    private readonly Dictionary<(object Stops, bool Opacity), PdfRef> _functions = new();

    /// <summary>The form of the whole picture, one unit wide and high and upright, and the sheet that it was drawn on.</summary>
    public (PdfRef Form, PdfPage Sheet) Whole() => Form(picture.Items, new(1 / picture.Side, 0, 0, 1 / picture.Down, 0, 0), group: null);

    private (PdfRef Form, PdfPage Sheet) Form(IReadOnlyList<SvgItem> items, SvgMatrix matrix, PdfDictionary? group)
    {
        var dict = new PdfDictionary { ["MediaBox"] = new PdfArray(0, 0, picture.Side, picture.Down), ["Resources"] = new PdfDictionary() };
        dict.Set("Type", "Page");
        var sheet = new PdfPage(_doc, new PdfRef(dict), dict, loaded: false) { DrawnFor = page };
        using (var g = sheet.CreateGraphics()) Items(g, sheet, items);
        // What was drawn is one stream, and nothing else has it: it becomes the form.
        var content = (PdfStream)sheet.Streams().Items[0].Resolve();
        var form = content.Dictionary;
        form.Set("Type", "XObject");
        form.Set("Subtype", "Form");
        form["BBox"] = new PdfArray(0, 0, picture.Side, picture.Down);
        form["Matrix"] = Matrix(matrix);
        form["Resources"] = dict["Resources"];
        if (group is not null) form["Group"] = group;
        return (new PdfRef(content), sheet);
    }

    /// <summary>Items as a form that is a transparency group, so that they fade as a whole, in the coordinates of the picture.</summary>
    private PdfRef Group(PdfPage sheet, IReadOnlyList<SvgItem> items)
    {
        var (form, inner) = Form(items, OnSheet, TransparencyGroup("DeviceRGB"));
        sheet.HasWhatIsOn(inner);
        return form;
    }

    /// <summary>From the coordinates of the picture, whose y goes down, to those of a sheet; and back.</summary>
    private SvgMatrix OnSheet => new(1, 0, 0, -1, 0, picture.Down);

    private static PdfArray Matrix(SvgMatrix m) => new(m.A, m.B, m.C, m.D, m.E, m.F);

    private static PdfDictionary TransparencyGroup(string colors)
    {
        var group = new PdfDictionary();
        group.Set("Type", "Group");
        group.Set("S", "Transparency");
        group.Set("CS", colors);
        return group;
    }

    private static void Concat(StringBuilder to, SvgMatrix m)
    {
        foreach (double v in (ReadOnlySpan<double>)[m.A, m.B, m.C, m.D, m.E, m.F]) to.Append(CultureInfo.InvariantCulture, $"{v:0.########} ");
        to.Append("cm ");
    }

    private static string Token(string name) => PdfName.Token(name);

    private void Items(PdfGraphics g, PdfPage sheet, IReadOnlyList<SvgItem> items)
    {
        var sb = new StringBuilder();
        foreach (var item in items)
            switch (item)
            {
                case SvgShape shape:
                    sb.Clear();
                    Shape(sb, sheet, shape);
                    g.Raw(sb);
                    break;
                case SvgText text: Text(g, text); break;
                case SvgImage { Matrix: var m } image:
                    g.Save();
                    g.Transform(m.A, m.B, m.C, m.D, m.E, m.F);
                    g.DrawImage(image.Image, 0, 0, 1, 1);
                    g.Restore();
                    break;
                case SvgGroup group: Group(g, sheet, group); break;
            }
    }

    private void Shape(StringBuilder sb, PdfPage sheet, SvgShape shape)
    {
        var (fill, stroke) = (shape.Fill, shape.Stroke);
        string rule = shape.EvenOdd ? "*" : "";
        if (fill is not null)
        {
            bool state = fill.Opacity < 1 || fill.Gradient is not null;
            // Both at once where nothing is seen through and the outline is not stretched.
            bool both = !state && stroke is { Path: null, Paint: { Opacity: 1, Gradient: null } };
            if (state || both) sb.Append("q ");
            Paint(sb, sheet, fill, stroke: false);
            if (both)
            {
                Paint(sb, sheet, stroke!.Paint, stroke: true);
                sb.Append(stroke.Settings);
            }
            sb.Append(shape.Path).Append(both ? "B" : "f").Append(rule).Append(state || both ? " Q\n" : "\n");
            if (both) return;
        }
        if (stroke is null) return;
        sb.Append("q ");
        Paint(sb, sheet, stroke.Paint, stroke: true);
        sb.Append(stroke.Settings);
        if (stroke.Matrix is { } m) Concat(sb, m);
        sb.Append(stroke.Path ?? shape.Path).Append("S Q\n");
    }

    private void Paint(StringBuilder sb, PdfPage sheet, SvgPaint paint, bool stroke)
    {
        double opacity = paint.Opacity;
        if (paint.Gradient is { } gradient)
        {
            if (gradient.Even is { } even) opacity *= even;
            else
            {
                // A mask of greys, from the same line or circles: white is seen, and black is not.
                var content = new StringBuilder();
                Concat(content, gradient.Matrix);
                var form = new PdfDictionary();
                form.Set("Type", "XObject");
                form.Set("Subtype", "Form");
                form["BBox"] = new PdfArray(0, 0, picture.Side, picture.Down);
                form["Resources"] = new PdfDictionary { ["Shading"] = new PdfDictionary { ["S"] = new PdfRef(Shading(gradient, ofOpacity: true)) } };
                form["Group"] = TransparencyGroup("DeviceGray");
                State(sb, sheet, new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes(content.Append("/S sh").ToString()), compress: false, dict: form)), "Luminosity");
            }
            var pattern = new PdfDictionary();
            pattern.Set("Type", "Pattern");
            pattern.Set("PatternType", 2L);
            pattern["Shading"] = Shading(gradient, ofOpacity: false);
            // A pattern lies on the sheet itself, and not in the coordinates that hold where it is used.
            pattern["Matrix"] = Matrix(OnSheet.Of(gradient.Matrix));
            sb.Append(stroke ? "/Pattern CS " : "/Pattern cs ").Append(Token(PdfDocument.Register(sheet, "Pattern", "UbS", new PdfRef(pattern)))).Append(stroke ? " SCN " : " scn ");
        }
        else
        {
            foreach (double v in (ReadOnlySpan<double>)[paint.Color.R, paint.Color.G, paint.Color.B]) SvgPath.Number(sb, v);
            sb.Append(stroke ? "RG " : "rg ");
        }
        Fade(sb, sheet, opacity);
    }

    private void Fade(StringBuilder sb, PdfPage sheet, double opacity)
    {
        if (opacity < 1) sb.Append(Token(_doc.OpacityResource(sheet, Math.Round(opacity, 4)))).Append(" gs ");
    }

    /// <summary>Sets a state in which only as much is drawn as a mask leaves (ISO 32000-1, 11.6.5.2).</summary>
    private static void State(StringBuilder sb, PdfPage sheet, PdfRef form, string kind)
    {
        var mask = new PdfDictionary();
        mask.Set("Type", "Mask");
        mask.Set("S", kind);
        mask["G"] = form;
        var state = new PdfDictionary();
        state.Set("Type", "ExtGState");
        state["SMask"] = mask;
        sb.Append(Token(PdfDocument.Register(sheet, "ExtGState", "UbM", new PdfRef(state)))).Append(" gs ");
    }

    /// <summary>A shading along a line or between two circles (ISO 32000-1, 8.7.4.5.3 and 8.7.4.5.4).</summary>
    private PdfDictionary Shading(SvgGradient gradient, bool ofOpacity)
    {
        var shading = new PdfDictionary();
        shading.Set("ShadingType", gradient.Coordinates.Length == 4 ? 2L : 3L);
        shading.Set("ColorSpace", ofOpacity ? "DeviceGray" : "DeviceRGB");
        shading["Coords"] = new PdfArray(gradient.Coordinates);
        if (!_functions.TryGetValue((gradient.Stops, ofOpacity), out var function)) _functions[(gradient.Stops, ofOpacity)] = function = new PdfRef(Function(gradient.Stops, ofOpacity));
        shading["Function"] = function;
        shading["Extend"] = new PdfArray(new PdfObject[] { PdfBool.True, PdfBool.True });
        return shading;
    }

    private static PdfDictionary Function(IReadOnlyList<(double At, PdfColor Color, double Opacity)> stops, bool ofOpacity)
    {
        var (functions, bounds, encode) = (new PdfArray(), new PdfArray(), new PdfArray());
        for (int i = 1; i < stops.Count; i++)
        {
            var one = new PdfDictionary();
            one.Set("FunctionType", 2L);
            one["Domain"] = new PdfArray(0, 1);
            one["C0"] = Parts(stops[i - 1]);
            one["C1"] = Parts(stops[i]);
            one.Set("N", 1L);
            if (stops.Count == 2) return one;
            functions.Add(one);
            if (i < stops.Count - 1) bounds.Add(new PdfNumber(stops[i].At));
            encode.Add(new PdfNumber(0L));
            encode.Add(new PdfNumber(1L));
        }
        var all = new PdfDictionary();
        all.Set("FunctionType", 3L);
        all["Domain"] = new PdfArray(0, 1);
        (all["Functions"], all["Bounds"], all["Encode"]) = (functions, bounds, encode);
        return all;

        PdfArray Parts((double At, PdfColor Color, double Opacity) stop) => ofOpacity ? new(stop.Opacity) : new(stop.Color.R, stop.Color.G, stop.Color.B);
    }

    private void Group(PdfGraphics g, PdfPage sheet, SvgGroup group)
    {
        g.Save();
        var sb = new StringBuilder();
        foreach (var (path, evenOdd) in group.Clips) sb.Append(path).Append(evenOdd ? "W* n\n" : "W n\n");
        bool asOne = group.Opacity < 1 || group.Mask is not null;
        if (asOne)
        {
            var form = Group(sheet, group.Items);
            if (group.Mask is { } mask) State(sb, sheet, Group(sheet, mask.Items), mask.ByOpacity ? "Alpha" : "Luminosity");
            Fade(sb, sheet, group.Opacity);
            sb.Append(Token(PdfDocument.Register(sheet, "XObject", "UbV", form))).Append(" Do\n");
        }
        g.Raw(sb);
        if (!asOne) Items(g, sheet, group.Items);
        g.Restore();
    }

    private double _textEnd;

    private void Text(PdfGraphics g, SvgText text)
    {
        // The size of the letters is that of the picture, and only what turns or stretches them is left to the matrix.
        double scale = text.Matrix.Size;
        var m = text.Matrix.Of(SvgMatrix.Scale(1 / scale, 1 / scale));
        var parts = text.Runs.Select(run =>
        {
            var plain = new Layout.ResolvedStyle(run.Family, run.Size * scale, run.Fill.Color, run.Bold, run.Italic, false, Extras: run.Spacing == 0 ? null : new(false, null, run.Spacing * scale)).ToFont();
            return (Run: run, Font: plain, Width: plain.MeasureWidth(run.Text));
        }).ToList();
        double x = (text.X ?? _textEnd) * scale - parts.Sum(part => part.Width + part.Run.Before * scale) * text.Anchor;
        g.Save();
        g.Transform(m.A, m.B, m.C, m.D, m.E, m.F);
        if (text.Runs.Any(static run => Fonts.Bidi.Needs(run.Text)))
        {
            InOrder(x);
            g.Restore();
            return;
        }
        foreach (var (run, font, width) in parts)
        {
            x += run.Before * scale;
            if (run.Fill.Opacity is > 0 and < 1) { g.Save(); g.SetOpacity(run.Fill.Opacity); }
            if (run.Fill.Opacity > 0) g.DrawString(run.Text, font, run.Fill.Color, x, run.Y * scale);
            if (run.Fill.Opacity is > 0 and < 1) g.Restore();
            x += width;
        }
        g.Restore();
        _textEnd = x / scale;

        // With text that runs from right to left: the runs are one line, whose parts are drawn where they are seen.
        void InOrder(double left)
        {
            int direction = text.FromRight ? 1 : 0;
            var pieces = new List<(SvgRun Run, PdfFont Font, string Text, byte Level, double Before, double Width)>();
            var ends = new List<int>();
            foreach (var run in text.Runs) ends.Add((ends.Count > 0 ? ends[^1] : 0) + run.Text.Length);
            string all = string.Concat(text.Runs.Select(static run => run.Text));
            foreach (var (from, to, level) in PdfGraphics.PartsOf(all, direction))
                for (int k = 0, at = from; at < to; k++)
                {
                    if (ends[k] <= at) continue;
                    int end = Math.Min(ends[k], to), start = ends[k] - text.Runs[k].Text.Length;
                    string piece = all[at..end];
                    pieces.Add((text.Runs[k], parts[k].Font, piece, level, at == start ? text.Runs[k].Before * scale : 0, parts[k].Font.MeasureWidth(piece)));
                    at = end;
                }
            double from0 = left;
            foreach (int k in Fonts.Bidi.Order(pieces.ConvertAll(static piece => piece.Level).ToArray()))
            {
                var (run, font, piece, level, before, width) = pieces[k];
                bool right = level % 2 == 1;
                if (!right) left += before;
                if (run.Fill.Opacity is > 0 and < 1) { g.Save(); g.SetOpacity(run.Fill.Opacity); }
                if (run.Fill.Opacity > 0)
                    if (right) g.DrawInOrder(piece, font, run.Fill.Color, left, run.Y * scale, 1);
                    else g.DrawString(piece, font, run.Fill.Color, left, run.Y * scale);
                if (run.Fill.Opacity is > 0 and < 1) g.Restore();
                left += width + (right ? before : 0);
            }
            _textEnd = (direction == 1 ? from0 : left) / scale;
        }
    }
}

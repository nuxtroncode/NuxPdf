using System.Globalization;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;

/// <summary>
/// What a page of a saved file draws and where, read from the page's content stream: the runs of text, the lines
/// that are stroked, the rectangles that are filled and the images. It is a small interpreter of the content
/// operators of ISO 32000-1 (chapters 8 and 9), so a test can say where something is on the paper without asking
/// NuxPdf's layout. <see cref="PageContentTests"/> checks it against pages that were written out by hand.
/// </summary>
/// <remarks>
/// <para>Every position is in points from the top-left corner of the page, x to the right and y down: the way a
/// sheet of labels is measured.</para>
/// <para>It reads what the reference documents use and refuses the rest with a <see cref="NotSupportedException"/>
/// instead of guessing: lines along curves, inline images, form XObjects, colours other than grey and RGB, a shading that is not
/// from one color to another across, and a clipping path that is neither one rectangle nor one shape with round corners. Text is read from fonts with two-byte codes and a /ToUnicode map, as
/// NuxPdf embeds them, and from simple fonts as Windows-1252.</para>
/// </remarks>
internal sealed class PageContent
{
    /// <summary>A run of text: what one Tj or TJ operator shows.</summary>
    /// <param name="Value">The characters, from the font's /ToUnicode map.</param>
    /// <param name="X">Where the run starts.</param>
    /// <param name="Y">The line the letters stand on.</param>
    /// <param name="Width">How far the run reaches to the right, from the widths the font gives; NaN where the file has none.</param>
    /// <param name="Size">The size of the font in points, as it is on the paper.</param>
    /// <param name="Ascent">How far the font says its letters rise above the line, in points: /Ascent of its descriptor at this size. NaN where the file has none.</param>
    /// <param name="Descent">How far the font says its letters reach beneath the line, in points, as a positive number. NaN where the file has none.</param>
    /// <param name="Color">The colour the letters are filled with.</param>
    /// <param name="Font">The /BaseFont name of the font, without the tag of a subset.</param>
    /// <param name="Clip">The rectangle outside which nothing of the run is painted; null where nothing is cut off.</param>
    /// <param name="Tag">The marked content the run is in, innermost: "P", "TH", "Artifact"; empty where it is in none.</param>
    /// <param name="Artifact">Null for content. For decoration, its kind: "Header", "Footer", or empty where none is given.</param>
    public sealed record Text(string Value, double X, double Y, double Width, double Size, double Ascent, double Descent, PdfColor Color, string Font, PdfRect? Clip, string Tag, string? Artifact)
    {
        /// <summary>The text a reader is told the run stands for (/ActualText of the marked content it is in), innermost; null where none is given.</summary>
        public string? ActualText { get; init; }
        /// <summary>The number of the marked content the run is in (/MCID), by which a tag names it as its content; null where it has none.</summary>
        public int? Mcid { get; init; }
        /// <summary>Whether it is cut off at round corners.</summary>
        public bool Round { get; init; }
        /// <summary>The space added after each character (Tc), which is in <see cref="Width"/> after the last one too.</summary>
        public double Spacing { get; init; }
        /// <summary>How far the text is raised above its baseline (Ts). Y is the baseline.</summary>
        public double Rise { get; init; }
        /// <summary>
        /// Where each character of the run starts, from the left edge of the paper. A font of the fourteen standard
        /// ones that the file gives no widths for is measured by the widths every reader has for it.
        /// </summary>
        public IReadOnlyList<double> Starts { get; init; } = [];
        /// <summary>
        /// What is seen of the run: without the one space that a line of tagged content ends with where it is broken (NUXPDF-204),
        /// or that stands before more text of its line. A second space stays, and so does one in decoration or in content without
        /// a tag: NuxPdf writes none at the end of a line there.
        /// </summary>
        public string Shown => EndsWithSpace ? Value[..^1] : Value;
        /// <summary>Where <see cref="Shown"/> ends.</summary>
        public double ShownRight => EndsWithSpace ? EndBeforeLast : Right;
        private bool EndsWithSpace => Tag.Length > 0 && Artifact is null && ActualText is null && Value is [.., not ' ', ' '];
        /// <summary>Where the character before the last one ends, without the kerning between the two.</summary>
        internal double EndBeforeLast { get; init; }
        /// <summary>The characters as a reader of the tags gets them.</summary>
        public string Read => ActualText ?? Value;
        public double Right => X + Width;
        /// <summary>The box of the run: from its start to its end, and from the font's ascent to its descent.</summary>
        public PdfRect Box => new(X, Y - Ascent, Width, Ascent + Descent);
        /// <summary>
        /// The top of the line the run stands in, for a line of a given height: a line puts what its height has
        /// more than the font's ascent and descent half above the letters and half beneath them.
        /// </summary>
        public double TopOfLine(double lineHeight) => Y - Ascent - (lineHeight - Ascent - Descent) / 2;
    }

    /// <summary>A run of text that is read from the bottom up, with the room that its letters take.</summary>
    public sealed record UprightText(string Value, PdfRect Room, string Font);

    /// <summary>A straight line that is stroked: one drawn by itself, or one side of a rectangle. From left to right, or from the top down.</summary>
    public sealed record Line(double X1, double Y1, double X2, double Y2, double Width, PdfColor Color, bool Dashed, string? Artifact)
    {
        public bool IsHorizontal => Math.Abs(Y1 - Y2) < 0.0001;
        public bool IsVertical => Math.Abs(X1 - X2) < 0.0001;
        public double Length => Math.Sqrt((X2 - X1) * (X2 - X1) + (Y2 - Y1) * (Y2 - Y1));
        /// <summary>The rectangle outside which nothing of it is painted; null where nothing is cut off.</summary>
        public PdfRect? Clip { get; init; }
        /// <summary>Whether it is cut off at round corners.</summary>
        public bool Round { get; init; }
    }

    /// <summary>A rectangle that is filled with a colour.</summary>
    public sealed record Fill(PdfRect Area, PdfColor Color, string? Artifact)
    {
        /// <summary>The rectangle outside which nothing of it is painted; null where nothing is cut off.</summary>
        public PdfRect? Clip { get; init; }
        /// <summary>Whether it is cut off at round corners.</summary>
        public bool Round { get; init; }
    }

    /// <summary>A gradient from one color at the left edge to another at the right one, in the rectangle it is cut off at.</summary>
    /// <param name="Round">Whether that has round corners.</param>
    public sealed record Gradient(PdfRect Area, PdfColor From, PdfColor To, bool Round, string? Artifact);

    /// <summary>A filled shape that is not a rectangle, with the ends of its lines and curves.</summary>
    public sealed record Shape(List<(double X, double Y)> Points, PdfColor Color, string? Artifact)
    {
        public PdfRect Area => Bounds(Points);
    }

    /// <summary>An image, with the rectangle it is drawn in.</summary>
    public sealed record Picture(PdfRect Area, string Tag, string? Artifact)
    {
        /// <summary>Whether it is cut off at round corners.</summary>
        public bool Round { get; init; }
    }

    public List<Text> Texts { get; } = new();
    /// <summary>The runs that are read from the bottom up, such as the names above a narrow column. They are in none of the other lists.</summary>
    public List<UprightText> Upright { get; } = new();
    public List<Line> Lines { get; } = new();
    public List<Fill> Fills { get; } = new();
    public List<Picture> Pictures { get; } = new();
    public List<Shape> Shapes { get; } = new();
    public List<Gradient> Gradients { get; } = new();
    /// <summary>All of these in the order they are drawn: what comes later covers what came before.</summary>
    public List<object> InOrder { get; } = new();
    /// <summary>The size of the paper: the page's /MediaBox.</summary>
    public double Width { get; }
    public double Height { get; }

    /// <summary>
    /// Where each dot of the page's leaders starts, in the order they are drawn: every character of a run that is
    /// nothing but periods. A leader drawn as one run and one drawn a dot at a time give the same list.
    /// </summary>
    public List<(double X, double Y, Text Run)> Dots =>
        Texts.Where(text => text.Value.Length > 0 && text.Value.All(c => c == '.')).SelectMany(text => text.Starts.Select(x => (x, text.Y, text))).ToList();

    /// <summary>
    /// The color a place on the page has: that of the last rectangle or upright line drawn over it, white where there is
    /// none. Text, images and dashes are not looked at.
    /// </summary>
    public PdfColor ColorAt(double x, double y)
    {
        var color = PdfColor.White;
        foreach (object drawn in InOrder)
        {
            if (drawn is Fill fill && Holds(fill.Area) && (fill.Clip is not { } clip || Holds(clip))) color = fill.Color;
            if (drawn is not Line line) continue;
            double half = line.Width / 2;
            if (line.IsHorizontal ? x >= line.X1 && x <= line.X2 && Math.Abs(y - line.Y1) <= half : line.IsVertical && y >= line.Y1 && y <= line.Y2 && Math.Abs(x - line.X1) <= half) color = line.Color;
        }
        return color;

        bool Holds(PdfRect area) => x >= area.X && x <= area.Right && y >= area.Y && y <= area.Y + area.Height;
    }

    /// <summary>The text that is seen on the page in the order it is drawn, the runs joined by one space.</summary>
    public string AllText => string.Join(" ", Texts.Select(text => text.Shown));

    public static PageContent Of(PdfPage page) => new(page);
    /// <summary>As <see cref="Of"/>, for a page whose outlines of circles do not matter: they are passed over, and not refused.</summary>
    public static PageContent WithoutCircles(PdfPage page) => new(page, circles: false);

    /// <summary>The pages of a saved file.</summary>
    public static List<PageContent> OfAll(byte[] pdf) => PdfDocument.Open(pdf).Pages.Select(Of).ToList();

    // ---- matrices: [a b c d e f], a point is (x y 1) times the matrix ----------------------------------------

    private readonly record struct Matrix(double A, double B, double C, double D, double E, double F)
    {
        public static readonly Matrix Identity = new(1, 0, 0, 1, 0, 0);
        /// <summary>The matrix that does this one first and then the other.</summary>
        public Matrix Then(Matrix m) => new(
            A * m.A + B * m.C, A * m.B + B * m.D,
            C * m.A + D * m.C, C * m.B + D * m.D,
            E * m.A + F * m.C + m.E, E * m.B + F * m.D + m.F);
        public (double X, double Y) Apply(double x, double y) => (A * x + C * y + E, B * x + D * y + F);
    }

    private sealed class State
    {
        public Matrix Ctm = Matrix.Identity;
        public PdfColor FillColor = PdfColor.Black, StrokeColor = PdfColor.Black;
        public double LineWidth = 1;
        public bool Dashed;
        public PdfRect? Clip;
        /// <summary>Whether a clipping path had round corners.</summary>
        public bool Round;
        public FontInfo? Font;
        public double FontSize;
        /// <summary>What Tc adds after each character, in unscaled text space units.</summary>
        public double CharacterSpacing;
        public double Rise;
        public State Copy() => (State)MemberwiseClone();
    }

    private sealed class FontInfo
    {
        public string Name = "";
        public bool TwoByteCodes;
        public Dictionary<int, string> ToUnicode = new();
        public Dictionary<int, double> Widths = new();
        public double? DefaultWidth;
        /// <summary>One of the standard fonts, for the widths of a file that gives none.</summary>
        public PdfFontFace? Standard;
        public double Ascent = double.NaN, Descent = double.NaN;     // in thousandths of the font size
    }

    private readonly PdfPage _page;
    private readonly double _top;       // the y of the top edge of the paper, in the page's own coordinates
    private readonly double _left;
    private readonly Dictionary<string, FontInfo> _fonts = new();

    private readonly bool _circles;

    private PageContent(PdfPage page, bool circles = true)
    {
        _circles = circles;
        _page = page;
        var box = page.Dictionary.GetArray("MediaBox") ?? throw new InvalidDataException("The page has no /MediaBox.");
        if (page.Dictionary.GetInt("Rotate") != 0) throw new NotSupportedException("A page with /Rotate is not read.");
        _left = Math.Min(box.Number(0), box.Number(2));
        _top = Math.Max(box.Number(1), box.Number(3));
        Width = Math.Abs(box.Number(2) - box.Number(0));
        Height = Math.Abs(box.Number(3) - box.Number(1));

        var contents = page.Dictionary.Get("Contents");
        IEnumerable<PdfObject> streams = contents is PdfArray several ? several.Items.Select(item => item.Resolve()) : new[] { contents! };
        var data = new List<byte>();
        foreach (var stream in streams.OfType<PdfStream>()) { data.AddRange(stream.Decode()); data.Add((byte)'\n'); }
        Run(data.ToArray());
    }

    /// <summary>From the page's own coordinates, y up, to points from the top-left corner of the paper.</summary>
    private (double X, double Y) OnPaper(Matrix m, double x, double y)
    {
        var (px, py) = m.Apply(x, y);
        return (px - _left, _top - py);
    }

    // ---- the interpreter ---------------------------------------------------------------------------------

    private void Run(byte[] data)
    {
        var state = new State();
        var saved = new Stack<State>();
        var marked = new Stack<(string Tag, string? Artifact, string? Actual, int? Mcid)>();
        var operands = new List<object>();
        // The path that is being built: each part is a rectangle or a row of points joined by straight lines.
        var path = new List<(bool IsRectangle, List<(double X, double Y)> Points)>();
        bool clipNext = false, curved = false;
        Matrix textMatrix = Matrix.Identity, lineMatrix = Matrix.Identity;
        bool inText = false;

        string Tag() => marked.Count > 0 ? marked.Peek().Tag : "";
        string? Artifact() => marked.FirstOrDefault(entry => entry.Artifact != null).Artifact;
        double Number(int index) => operands[index] is double number ? number : throw new InvalidDataException($"Operand {index} is not a number.");

        void EndPath(bool stroke, bool fill)
        {
            if (stroke && !fill && curved && _circles) throw new NotSupportedException("A line along a curve is not read.");
            if (stroke && !fill && curved) path.Clear();
            foreach (var (isRectangle, points) in path)
            {
                var onPaper = points.Select(point => OnPaper(state.Ctm, point.X, point.Y)).ToList();
                if (fill)
                {
                    if (!isRectangle)
                    {
                        Shapes.Add(new Shape(onPaper, state.FillColor, Artifact()));
                        InOrder.Add(Shapes[^1]);
                        continue;
                    }
                    Fills.Add(new Fill(Bounds(onPaper), state.FillColor, Artifact()) { Clip = state.Clip, Round = state.Round });
                    InOrder.Add(Fills[^1]);
                }
                if (stroke)
                {
                    // How wide the pen is on the paper. The reference documents do not scale their drawing.
                    double width = state.LineWidth * Math.Sqrt(Math.Abs(state.Ctm.A * state.Ctm.D - state.Ctm.B * state.Ctm.C));
                    for (int i = 0; i + 1 < onPaper.Count; i++)
                    {
                        var (a, b) = (onPaper[i], onPaper[i + 1]);
                        // From left to right, or from the top down, so that two lines can be compared.
                        if (b.X < a.X - 0.0001 || (Math.Abs(b.X - a.X) <= 0.0001 && b.Y < a.Y)) (a, b) = (b, a);
                        Lines.Add(new Line(a.X, a.Y, b.X, b.Y, width, state.StrokeColor, state.Dashed, Artifact()) { Clip = state.Clip, Round = state.Round });
                        InOrder.Add(Lines[^1]);
                    }
                }
            }
            if (clipNext)
            {
                if (path.Count != 1 || !path[0].IsRectangle && !curved) throw new NotSupportedException("A clipping path that is neither one rectangle nor one shape with round corners is not read.");
                state.Round |= curved;
                var area = Bounds(path[0].Points.Select(point => OnPaper(state.Ctm, point.X, point.Y)).ToList());
                state.Clip = state.Clip is { } before ? Common(before, area) : area;
                clipNext = false;
            }
            path.Clear();
            curved = false;
        }

        void Show(IEnumerable<object> parts)
        {
            if (!inText) throw new InvalidDataException("Text is shown outside BT and ET.");
            var font = state.Font ?? throw new InvalidDataException("Text is shown before a font is set.");
            var text = new StringBuilder();
            double advance = 0;     // in text space, along the line
            bool widthKnown = true;
            var starts = new List<double>();
            double beforeLast = 0, ended = 0;   // where the last two characters end
            var matrix = textMatrix.Then(state.Ctm);
            foreach (object part in parts)
            {
                if (part is double adjustment) { advance -= adjustment / 1000 * state.FontSize; continue; }
                byte[] codes = (byte[])part;
                if (font.TwoByteCodes && codes.Length % 2 != 0) throw new InvalidDataException("A string of two-byte codes has an odd length.");
                for (int i = 0; i < codes.Length; i += font.TwoByteCodes ? 2 : 1)
                {
                    int code = font.TwoByteCodes ? codes[i] << 8 | codes[i + 1] : codes[i];
                    string character = font.ToUnicode.TryGetValue(code, out string? characters) ? characters
                        : font.TwoByteCodes ? "\uFFFD" : Windows1252.GetString(new[] { (byte)code });
                    text.Append(character);
                    starts.Add(OnPaper(matrix, advance, 0).X);
                    if (font.Widths.TryGetValue(code, out double width)) advance += width / 1000 * state.FontSize;
                    else if (font.DefaultWidth is { } standard) advance += standard / 1000 * state.FontSize;
                    else
                    {
                        // The run's width stays unknown: it is what the file says.
                        if (font.Standard is { } face && character.Length == 1) advance += face.GetAdvance(character[0]) * state.FontSize;
                        widthKnown = false;
                    }
                    // Tc comes after every character (ISO 32000-1, 9.3.2).
                    advance += state.CharacterSpacing;
                    (beforeLast, ended) = (ended, advance);
                }
            }
            var (x, y) = OnPaper(matrix, 0, 0);
            var (endX, endY) = OnPaper(matrix, advance, 0);
            if (widthKnown && Math.Abs(endX - x) < 0.0001 && endY < y)
            {
                double high = state.FontSize * Math.Abs(matrix.B);
                Upright.Add(new UprightText(text.ToString(), new PdfRect(x - 0.76 * high, endY, 0.92 * high, y - endY), font.Name));
                textMatrix = new Matrix(1, 0, 0, 1, advance, 0).Then(textMatrix);
                return;
            }
            if (Math.Abs(endY - y) > 0.0001) throw new NotSupportedException("Text that is not level is not read.");
            double size = state.FontSize * Math.Abs(matrix.D);
            Texts.Add(new Text(text.ToString(), x, y, widthKnown ? endX - x : double.NaN, size, font.Ascent / 1000 * size, font.Descent / 1000 * size,
                state.FillColor, font.Name, state.Clip, Tag(), Artifact()) { Round = state.Round, ActualText = marked.FirstOrDefault(entry => entry.Actual != null).Actual, Mcid = marked.FirstOrDefault(entry => entry.Mcid != null).Mcid, Spacing = state.CharacterSpacing, Rise = state.Rise * Math.Abs(matrix.D), Starts = starts, EndBeforeLast = OnPaper(matrix, beforeLast, 0).X });
            InOrder.Add(Texts[^1]);
            textMatrix = new Matrix(1, 0, 0, 1, advance, 0).Then(textMatrix);
        }

        foreach (object token in Tokens(data))
        {
            if (token is not Operator op) { operands.Add(token); continue; }
            switch (op.Name)
            {
                case "q": saved.Push(state.Copy()); break;
                case "Q": state = saved.Count > 0 ? saved.Pop() : throw new InvalidDataException("Q without q."); break;
                case "cm": state.Ctm = new Matrix(Number(0), Number(1), Number(2), Number(3), Number(4), Number(5)).Then(state.Ctm); break;
                case "w": state.LineWidth = Number(0); break;
                case "d": state.Dashed = ((List<object>)operands[0]).Count > 0; break;
                case "J": case "j": case "M": case "i": case "ri": case "gs": break;
                case "rg": state.FillColor = new PdfColor(Number(0), Number(1), Number(2)); break;
                case "RG": state.StrokeColor = new PdfColor(Number(0), Number(1), Number(2)); break;
                case "g": state.FillColor = PdfColor.FromGray(Number(0)); break;
                case "G": state.StrokeColor = PdfColor.FromGray(Number(0)); break;

                case "m": path.Add((false, new List<(double, double)> { (Number(0), Number(1)) })); break;
                case "l":
                    if (path.Count == 0 || path[^1].IsRectangle) throw new InvalidDataException("l without a point to start from.");
                    path[^1].Points.Add((Number(0), Number(1)));
                    break;
                // Of a curve only its end is kept, which is enough for a filled shape.
                case "c": operands.RemoveRange(0, 4); curved = true; goto case "l";
                case "h":
                    if (path.Count > 0 && !path[^1].IsRectangle) path[^1].Points.Add(path[^1].Points[0]);
                    break;
                case "re":
                {
                    double x = Number(0), y = Number(1), w = Number(2), h = Number(3);
                    path.Add((true, new List<(double, double)> { (x, y), (x + w, y), (x + w, y + h), (x, y + h), (x, y) }));
                    break;
                }
                case "W": case "W*": clipNext = true; break;
                case "n": EndPath(stroke: false, fill: false); break;
                case "S": EndPath(stroke: true, fill: false); break;
                case "f": case "F": case "f*": EndPath(stroke: false, fill: true); break;
                case "B": case "B*": EndPath(stroke: true, fill: true); break;

                case "BT": inText = true; textMatrix = lineMatrix = Matrix.Identity; break;
                case "ET": inText = false; break;
                case "Tf":
                    state.Font = FontOf(((PdfName)operands[0]).Value);
                    state.FontSize = Number(1);
                    break;
                case "Tm": textMatrix = lineMatrix = new Matrix(Number(0), Number(1), Number(2), Number(3), Number(4), Number(5)); break;
                case "Td": textMatrix = lineMatrix = new Matrix(1, 0, 0, 1, Number(0), Number(1)).Then(lineMatrix); break;
                case "Tr": break;       // filled, stroked or both: the letters are where they are
                case "Ts": state.Rise = Number(0); break;
                case "Tc": state.CharacterSpacing = Number(0); break;
                case "Tj": Show(new[] { operands[0] }); break;
                case "TJ": Show((List<object>)operands[0]); break;

                case "BMC": marked.Push((((PdfName)operands[0]).Value, ((PdfName)operands[0]).Value == "Artifact" ? "" : null, null, null)); break;
                case "BDC":
                {
                    string tag = ((PdfName)operands[0]).Value;
                    string? artifact = null;
                    if (tag == "Artifact") artifact = operands[1] is Dictionary<string, object> properties && properties.GetValueOrDefault("Subtype") is PdfName kind ? kind.Value : "";
                    string? actual = operands[1] is Dictionary<string, object> { } spoken && spoken.GetValueOrDefault("ActualText") is byte[] said
                        ? said is [0xFE, 0xFF, ..] ? Encoding.BigEndianUnicode.GetString(said, 2, said.Length - 2) : Encoding.Latin1.GetString(said) : null;
                    int? mcid = operands[1] is Dictionary<string, object> { } numbered && numbered.GetValueOrDefault("MCID") is double number ? (int)number : null;
                    marked.Push((tag, artifact, actual, mcid));
                    break;
                }
                case "EMC":
                    if (marked.Count == 0) throw new InvalidDataException("EMC without BMC or BDC.");
                    marked.Pop();
                    break;

                case "Do":
                {
                    string name = ((PdfName)operands[0]).Value;
                    var xobject = _page.Dictionary.GetDict("Resources")?.GetDict("XObject")?.GetDict(name) ?? throw new InvalidDataException($"The page has no XObject /{name}.");
                    if (xobject.GetName("Subtype") != "Image") throw new NotSupportedException("A form XObject is not read.");
                    // An image fills the square from (0, 0) to (1, 1) of its own coordinates.
                    var corners = new[] { (0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0) }.Select(corner => OnPaper(state.Ctm, corner.Item1, corner.Item2)).ToList();
                    Pictures.Add(new Picture(Bounds(corners), Tag(), Artifact()) { Round = state.Round });
                    InOrder.Add(Pictures[^1]);
                    break;
                }
                case "sh":
                {
                    string name = ((PdfName)operands[0]).Value;
                    var shading = _page.Dictionary.GetDict("Resources")?.GetDict("Shading")?.GetDict(name) ?? throw new InvalidDataException($"The page has no shading /{name}.");
                    var (from, to) = (shading.GetDict("Function")!.GetArray("C0")!, shading.GetDict("Function")!.GetArray("C1")!);
                    var area = state.Clip ?? throw new NotSupportedException("A shading over the whole page is not read.");
                    var (left, right) = (OnPaper(state.Ctm, 0, 0).X, OnPaper(state.Ctm, 1, 0).X);
                    if (shading.GetInt("ShadingType") != 2 || string.Join(' ', Enumerable.Range(0, 4).Select(shading.GetArray("Coords")!.Number)) != "0 0 1 0" || Math.Abs(left - area.X) > 0.001 || Math.Abs(right - area.Right) > 0.001)
                        throw new NotSupportedException("A shading that does not go from the left edge to the right one is not read.");
                    // The file has fewer digits than the color it was given.
                    static PdfColor ColorOf(PdfArray parts) => PdfColor.FromRgb((byte)Math.Round(parts.Number(0) * 255), (byte)Math.Round(parts.Number(1) * 255), (byte)Math.Round(parts.Number(2) * 255));
                    Gradients.Add(new Gradient(area, ColorOf(from), ColorOf(to), state.Round, Artifact()));
                    InOrder.Add(Gradients[^1]);
                    break;
                }
                default: throw new NotSupportedException($"The operator {op.Name} is not read.");
            }
            operands.Clear();
        }
        if (saved.Count != 0) throw new InvalidDataException("q without Q.");
        if (marked.Count != 0) throw new InvalidDataException("BMC or BDC without EMC.");
    }

    private static PdfRect Bounds(List<(double X, double Y)> points)
    {
        double left = points.Min(point => point.X), top = points.Min(point => point.Y);
        return new PdfRect(left, top, points.Max(point => point.X) - left, points.Max(point => point.Y) - top);
    }

    /// <summary>The part that two rectangles have in common; without width or height where they do not meet.</summary>
    public static PdfRect Common(PdfRect a, PdfRect b)
    {
        double left = Math.Max(a.X, b.X), top = Math.Max(a.Y, b.Y);
        return new PdfRect(left, top, Math.Max(0, Math.Min(a.Right, b.Right) - left), Math.Max(0, Math.Min(a.Bottom, b.Bottom) - top));
    }

    // ---- fonts -------------------------------------------------------------------------------------------

    private static readonly Encoding Windows1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    private FontInfo FontOf(string resourceName)
    {
        if (_fonts.TryGetValue(resourceName, out var known)) return known;
        var font = _page.Dictionary.GetDict("Resources")?.GetDict("Font")?.GetDict(resourceName) ?? throw new InvalidDataException($"The page has no font /{resourceName}.");
        string name = font.GetName("BaseFont") ?? "";
        // A subset is named with six capitals and a plus sign in front.
        if (name.Length > 7 && name[6] == '+' && name[..6].All(char.IsAsciiLetterUpper)) name = name[7..];
        var info = new FontInfo { Name = name };
        if (font.GetName("Subtype") == "Type1" && font.Get("FontDescriptor") is null && NuxPdf.Fonts.CoreFontMetrics.All.Any(entry => entry.Name == name))
            info.Standard = NuxPdf.Fonts.StandardFontFace.Get(name);
        var descriptor = font.GetDict("FontDescriptor");
        if (font.GetName("Subtype") == "Type0")
        {
            if (font.GetName("Encoding") != "Identity-H") throw new NotSupportedException("A composite font is read only with the encoding Identity-H.");
            info.TwoByteCodes = true;
            var descendant = (PdfDictionary)font.GetArray("DescendantFonts")![0];
            descriptor = descendant.GetDict("FontDescriptor");
            info.DefaultWidth = descendant.GetNumber("DW") ?? 1000;
            // /W is a row of "first [w w w]" and "first last w" (ISO 32000-1, 9.7.4.3).
            var widths = descendant.GetArray("W") ?? new PdfArray();
            for (int i = 0; i < widths.Count;)
            {
                int first = (int)widths.Number(i);
                if (widths[i + 1] is PdfArray each)
                {
                    for (int k = 0; k < each.Count; k++) info.Widths[first + k] = each.Number(k);
                    i += 2;
                }
                else
                {
                    for (int code = first; code <= (int)widths.Number(i + 1); code++) info.Widths[code] = widths.Number(i + 2);
                    i += 3;
                }
            }
        }
        else if (font.GetArray("Widths") is { } simple)
        {
            int first = font.GetInt("FirstChar");
            for (int k = 0; k < simple.Count; k++) info.Widths[first + k] = simple.Number(k);
        }
        if (descriptor is not null)
        {
            info.Ascent = descriptor.GetNumber("Ascent") ?? double.NaN;
            // /Descent is negative for a font whose letters reach beneath the line.
            info.Descent = -(descriptor.GetNumber("Descent") ?? double.NaN);
        }
        if (font.Get("ToUnicode") is PdfStream map) ReadToUnicode(Encoding.Latin1.GetString(map.Decode()), info.ToUnicode);
        return _fonts[resourceName] = info;
    }

    /// <summary>The bfchar and bfrange parts of a /ToUnicode map (ISO 32000-1, 9.10.3).</summary>
    private static void ReadToUnicode(string map, Dictionary<int, string> into)
    {
        static string Utf16(string hex) => Encoding.BigEndianUnicode.GetString(Convert.FromHexString(hex));
        static int Code(string hex) => int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        static List<string> HexStrings(string text)
        {
            var found = new List<string>();
            for (int at = text.IndexOf('<'); at >= 0; at = text.IndexOf('<', at + 1))
            {
                int end = text.IndexOf('>', at);
                found.Add(text[(at + 1)..end]);
                at = end;
            }
            return found;
        }
        foreach (var (start, end, each) in new[] { ("beginbfchar", "endbfchar", 2), ("beginbfrange", "endbfrange", 3) })
        {
            for (int at = map.IndexOf(start, StringComparison.Ordinal); at >= 0; at = map.IndexOf(start, at + 1, StringComparison.Ordinal))
            {
                string part = map[(at + start.Length)..map.IndexOf(end, at, StringComparison.Ordinal)];
                if (each == 3 && part.Contains('[')) throw new NotSupportedException("A bfrange with an array is not read.");
                var hex = HexStrings(part);
                for (int i = 0; i + each <= hex.Count; i += each)
                {
                    if (each == 2) { into[Code(hex[i])] = Utf16(hex[i + 1]); continue; }
                    string first = Utf16(hex[i + 2]);
                    for (int code = Code(hex[i]); code <= Code(hex[i + 1]); code++)
                        into[code] = first[..^1] + (char)(first[^1] + code - Code(hex[i]));
                }
            }
        }
    }

    // ---- tokens ------------------------------------------------------------------------------------------

    private sealed record Operator(string Name);

    private static bool IsWhite(byte b) => b is 0 or 9 or 10 or 12 or 13 or 32;
    private static bool IsDelimiter(byte b) => b is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    /// <summary>
    /// The tokens of a content stream: a number is a double, a string a byte array, an array a list, a dictionary a
    /// dictionary, a name a <see cref="PdfName"/> and everything else an operator.
    /// </summary>
    private static IEnumerable<object> Tokens(byte[] data)
    {
        int at = 0;
        while (true)
        {
            object? token = Next(data, ref at);
            if (token is null) yield break;
            yield return token;
        }
    }

    private static object? Next(byte[] d, ref int at)
    {
        while (at < d.Length && (IsWhite(d[at]) || d[at] == '%'))
        {
            if (d[at] == '%') while (at < d.Length && d[at] != '\n' && d[at] != '\r') at++;
            else at++;
        }
        if (at >= d.Length) return null;
        byte c = d[at];
        if (c == '[')
        {
            at++;
            var items = new List<object>();
            while (true)
            {
                object item = Next(d, ref at) ?? throw new InvalidDataException("An array is not closed.");
                if (item is Operator { Name: "]" }) return items;
                items.Add(item);
            }
        }
        if (c == ']') { at++; return new Operator("]"); }
        if (c == '<' && at + 1 < d.Length && d[at + 1] == '<')
        {
            at += 2;
            var entries = new Dictionary<string, object>();
            while (true)
            {
                object key = Next(d, ref at) ?? throw new InvalidDataException("A dictionary is not closed.");
                if (key is Operator { Name: ">>" }) return entries;
                entries[((PdfName)key).Value] = Next(d, ref at) ?? throw new InvalidDataException("A dictionary is not closed.");
            }
        }
        if (c == '>' && at + 1 < d.Length && d[at + 1] == '>') { at += 2; return new Operator(">>"); }
        if (c == '<')
        {
            int end = Array.IndexOf(d, (byte)'>', at);
            string hex = new(Encoding.Latin1.GetString(d, at + 1, end - at - 1).Where(ch => !char.IsWhiteSpace(ch)).ToArray());
            at = end + 1;
            return Convert.FromHexString(hex.Length % 2 == 0 ? hex : hex + "0");
        }
        if (c == '(')
        {
            var bytes = new List<byte>();
            int depth = 1;
            for (at++; at < d.Length; at++)
            {
                byte b = d[at];
                if (b == '\\')
                {
                    b = d[++at];
                    if (b is >= (byte)'0' and <= (byte)'7')
                    {
                        int value = 0, digits = 0;
                        while (digits < 3 && at < d.Length && d[at] is >= (byte)'0' and <= (byte)'7') { value = value * 8 + d[at++] - '0'; digits++; }
                        at--;
                        bytes.Add((byte)value);
                    }
                    else if (b is (byte)'\n' or (byte)'\r') { if (b == '\r' && at + 1 < d.Length && d[at + 1] == '\n') at++; }
                    else bytes.Add(b switch { (byte)'n' => (byte)'\n', (byte)'r' => (byte)'\r', (byte)'t' => (byte)'\t', (byte)'b' => (byte)'\b', (byte)'f' => (byte)'\f', _ => b });
                    continue;
                }
                if (b == '(') depth++;
                if (b == ')' && --depth == 0) { at++; return bytes.ToArray(); }
                bytes.Add(b);
            }
            throw new InvalidDataException("A string is not closed.");
        }
        if (c == '/')
        {
            int start = ++at;
            while (at < d.Length && !IsWhite(d[at]) && !IsDelimiter(d[at])) at++;
            string raw = Encoding.Latin1.GetString(d, start, at - start);
            var name = new StringBuilder();
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '#' && i + 2 < raw.Length && Uri.IsHexDigit(raw[i + 1]) && Uri.IsHexDigit(raw[i + 2]))
                {
                    name.Append((char)Convert.ToInt32(raw.Substring(i + 1, 2), 16));
                    i += 2;
                }
                else name.Append(raw[i]);
            }
            return new PdfName(name.ToString());
        }
        {
            int start = at;
            while (at < d.Length && !IsWhite(d[at]) && !IsDelimiter(d[at])) at++;
            if (at == start) throw new InvalidDataException($"Unexpected '{(char)c}' in the page content.");
            string word = Encoding.Latin1.GetString(d, start, at - start);
            if (double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && (char.IsAsciiDigit(word[0]) || word[0] is '-' or '+' or '.')) return number;
            return new Operator(word);
        }
    }
}

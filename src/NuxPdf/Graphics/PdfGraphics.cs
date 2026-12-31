using NuxPdf.Fonts;
using System.Collections.Immutable;
using System.Text;
using NuxPdf.Barcodes;
using NuxPdf.Charts;
using NuxPdf.Layout;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// Whether new drawing goes over or under what a page already holds, for <see cref="PdfPage.CreateGraphics"/>.
/// </summary>
public enum PdfContentLayer
{
    /// <summary>On top of what is on the page, as for a stamp. The new drawing covers what it overlaps.</summary>
    Over,
    /// <summary>
    /// Beneath what is on the page, as for a letterhead or a background. What is on the page covers the new drawing,
    /// and a scanned page hides it.
    /// </summary>
    Under,
}

/// <summary>
/// What content that screen readers skip is, for <see cref="PdfGraphics.BeginArtifact(PdfArtifactKind)"/>. The
/// PDF specification calls such content an artifact and names these kinds of it.
/// </summary>
/// <remarks>
/// A background is not among them: the specification asks that a background artifact say the area it covers,
/// which the drawing calls do not know when it starts. Draw a background with
/// <see cref="PdfGraphics.BeginArtifact()"/>.
/// </remarks>
public enum PdfArtifactKind
{
    /// <summary>A running header at the top of a page.</summary>
    Header,
    /// <summary>A running footer at the bottom of a page.</summary>
    Footer,
    /// <summary>A watermark, such as DRAFT across the page.</summary>
    Watermark,
    /// <summary>Other furniture that comes with the pages, such as a page number on its own.</summary>
    Pagination,
    /// <summary>Lines and shapes that only set off the content, such as a rule between columns.</summary>
    Layout,
    /// <summary>Marks of the printed sheet, such as cut marks.</summary>
    Page,
}

/// <summary>
/// Draws on a page. Coordinates are in points with the origin at the top-left corner and y pointing down.
/// Content is committed when the graphics object is disposed or the document is saved.
/// </summary>
/// <remarks>
/// A drawing call throws <see cref="ArgumentOutOfRangeException"/> when a coordinate, a size, a pen width, a dash, a
/// font size or a transformation is not a number (NaN), or comes to a number beyond 2,147,483,647 either way, an
/// infinite one included: the largest whole number that a reader of PDF has to read. Nothing of that call is drawn,
/// and what was drawn before it, and what it found open, stay as they were.
/// <para>A drawing call throws <see cref="InvalidOperationException"/> while another thread draws on any page of the document,
/// changes the document or saves it: see <see cref="PdfDocument"/>. Nothing of that call is drawn.</para>
/// </remarks>
public sealed partial class PdfGraphics : IDisposable
{
    private readonly PdfPage _page;
    private readonly PdfContentLayer _layer;
    private readonly StringBuilder _sb = new();
    // What the drawing has changed so far, and what it was at each Save that is not restored yet.
    private Changed _changed;
    private ImmutableStack<Changed> _saved = ImmutableStack<Changed>.Empty;
    private bool _closed;

    internal PdfGraphics(PdfPage page, PdfContentLayer layer)
    {
        _page = page;
        _layer = layer;
        // Move to a coordinate system whose origin is the top-left corner of the page as displayed.
        _sb.Append("q ");
        foreach (double v in page.DisplayMatrix) Num(v);
        _sb.Append("cm\n");
        // Content added to a PDF that someone else tagged is not part of its structure; mark it as an
        // artifact so the file stays consistent for assistive technology.
        if (page.DrawnFor is null && page.Document.StampsAreDecoration(page)) { _sb.Append("/Artifact BMC\n"); _foreignArtifact = true; }
        // A new page keeps an empty drawing, as it always did.
        if (page.CameWithTheFile) _begun = _sb.ToString();
    }

    // What a surface of a page of a file begins with. Where it is all there is at the end, nothing was drawn, and the page stays as it was.
    private readonly string? _begun;

    /// <summary>
    /// What of the graphics state is not as it is where a page begins, for <see cref="DrawPage(PdfPage, double, double, double, double)"/>
    /// and for the outline of imitated bold text, which is to have no dashes: a form begins with the state it is drawn in (ISO 32000-1, 8.10.1). A call that writes another operator of the graphics state, and does not
    /// take it back itself as those for text do with Tr and Tc, needs a place here.
    /// </summary>
    /// <param name="Fill">The color of fills and of text (rg).</param>
    /// <param name="Line">The color, the width and the dashes of lines (RG, w, d).</param>
    /// <param name="Dashed">The lines have dashes now.</param>
    /// <param name="SeeThrough">The opacity (ca and CA) is less than 1.</param>
    /// <param name="Axes">How the drawing is turned, skewed and scaled (cm); null where it was not moved.</param>
    private readonly record struct Changed(bool Fill, bool Line, bool Dashed, bool SeeThrough, Axes? Axes);

    /// <summary>Where the directions to the right (A, B) and down (C, D) lead on the page, and how far a point of them is.</summary>
    private readonly record struct Axes(double A, double B, double C, double D);

    // ---- tagging --------------------------------------------------------------------------

    // All that is drawn is decoration, until a tag is given on a page whose document can take one.
    private bool _foreignArtifact;
    private PdfStructureElement? _openTag;
    private int _artifactDepth;

    /// <summary>
    /// Starts content that belongs to a structure element. Everything drawn until
    /// <see cref="EndMarkedContent"/> is associated with it.
    /// </summary>
    /// <param name="element">An element of <see cref="PdfDocument.Structure"/> of the document that is drawn on.</param>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="element"/> belongs to another document, or to no document.</exception>
    /// <exception cref="ObjectDisposedException">The graphics object has been disposed.</exception>
    /// <exception cref="PdfFormatException">
    /// The page came from a file, whose pages hold far more marked content than a document can need, or from one that was opened with
    /// <see cref="PdfOpenOptions.Strict"/> and its content cannot be read. It is read when content is first drawn for an element.
    /// </exception>
    public void BeginMarkedContent(PdfStructureElement element) => BeginContent(element, null);

    /// <summary>The same, for content that a reader of the file gets <paramref name="actual"/> in place of (/ActualText), unless that is null.</summary>
    private void BeginContent(PdfStructureElement element, string? actual)
    {
        using var turn = Begin();
        ArgumentNullException.ThrowIfNull(element);
        if (!ReferenceEquals(element.Document, _page.Document))
            throw new ArgumentException($"The structure element does not belong to the document that is drawn on. Make one in the structure of this document, for example with {nameof(Page)}.{nameof(PdfPage.Document)}.{nameof(PdfDocument.Structure)}.{nameof(PdfStructureTree.Root)}.{nameof(PdfStructureElement.AddChild)}(\"P\"), and draw for that.", nameof(element));
        if (_artifactDepth > 0 || _foreignArtifact && _page.Document.HasForeignStructure) return;
        if (_foreignArtifact)
        {
            // Pages that came with their tags, and the program asked for those of the document only after it began to draw.
            const string opened = "/Artifact BMC\n";
            if (_undo is null && _sb.Length >= opened.Length && _sb.ToString(_sb.Length - opened.Length, opened.Length) == opened) _sb.Length -= opened.Length; else Op("EMC");
            _foreignArtifact = false;
        }
        int mcid = _page.TakeMcid();
        CloseTag();
        if (_undo is null) element.AddContent(_page, mcid);
        else _undo.Add(element.AddContentToTakeBack(_page, mcid));
        _sb.Append(PdfName.Token(element.Type)).Append(" <</MCID ").Append(mcid);
        if (actual != null) AppendActualText(_sb.Append(' '), actual);
        _sb.Append(">> BDC\n");
        _openTag = element;
    }

    /// <summary>
    /// Starts decorative content (borders, rules, backgrounds) that screen readers skip, until
    /// <see cref="EndMarkedContent"/>. The file does not say what kind of decoration it is; the overload that
    /// takes a <see cref="PdfArtifactKind"/> does.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The graphics object has been disposed.</exception>
    public void BeginArtifact() => StartArtifact(null);

    /// <summary>
    /// Starts content that screen readers skip, and says what kind of it it is: a header, a footer, a watermark,
    /// or other page furniture, layout or marks of the printed page. Ends with <see cref="EndMarkedContent"/>.
    /// </summary>
    /// <param name="kind">What the content is.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not one of the named values.</exception>
    /// <exception cref="ObjectDisposedException">The graphics object has been disposed.</exception>
    public void BeginArtifact(PdfArtifactKind kind)
    {
        // The names come from this table only, so nothing the caller passes is written into the page as it is.
        string properties = kind switch
        {
            PdfArtifactKind.Header => "<</Type /Pagination /Subtype /Header>>",
            PdfArtifactKind.Footer => "<</Type /Pagination /Subtype /Footer>>",
            PdfArtifactKind.Watermark => "<</Type /Pagination /Subtype /Watermark>>",
            PdfArtifactKind.Pagination => "<</Type /Pagination>>",
            PdfArtifactKind.Layout => "<</Type /Layout>>",
            PdfArtifactKind.Page => "<</Type /Page>>",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, $"The kind of artifact is {(int)kind}, which is not one of the values of {nameof(PdfArtifactKind)}."),
        };
        StartArtifact(properties);
    }

    /// <summary>
    /// For the layout engine, which knows the furniture of a page by the words "Header" and "Footer". Null starts
    /// an artifact of no stated kind. Any other word is refused, so that it cannot reach the page as it is.
    /// </summary>
    internal void BeginArtifact(string? furniture)
    {
        if (furniture is null) BeginArtifact();
        else BeginArtifact(furniture switch
        {
            "Header" => PdfArtifactKind.Header,
            "Footer" => PdfArtifactKind.Footer,
            _ => throw new ArgumentException($"\"{furniture}\" is not a kind of artifact. Use a value of {nameof(PdfArtifactKind)}.", nameof(furniture)),
        });
    }

    private void StartArtifact(string? properties)
    {
        using var turn = Begin();
        CloseTag();
        if (_artifactDepth++ > 0 || _foreignArtifact) return;
        if (properties is null) _sb.Append("/Artifact BMC\n");
        else _sb.Append("/Artifact ").Append(properties).Append(" BDC\n");
    }

    /// <summary>
    /// Ends what <see cref="BeginMarkedContent"/> or the last <see cref="BeginArtifact()"/> started. It does nothing
    /// when neither is open.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The graphics object has been disposed.</exception>
    public void EndMarkedContent()
    {
        using var turn = Begin();
        if (_artifactDepth > 0) { if (--_artifactDepth == 0 && !_foreignArtifact) Op("EMC"); }
        else CloseTag();
    }

    /// <summary>Continues the open marked content if it already belongs to the element, else starts a new one.</summary>
    internal void Tag(PdfStructureElement? element)
    {
        if (element is null || _foreignArtifact || _artifactDepth > 0 || ReferenceEquals(_openTag, element)) return;
        BeginMarkedContent(element);
    }

    /// <summary>Within the content of an element: what is drawn until <see cref="EndLanguage"/> is in another language than the element says of itself.</summary>
    internal void BeginLanguage(string language)
    {
        _sb.Append("/Span <</Lang <FEFF");
        foreach (char c in language) _sb.Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
        _sb.Append(">>> BDC\n");
    }
    internal void EndLanguage() => Op("EMC");

    /// <summary>Whether what is drawn now belongs to a structure element.</summary>
    internal bool IsTagged => _openTag != null;

    /// <summary>Ends the open marked content of an element, so that what is drawn next for it is a part of its own. An artifact stays open.</summary>
    internal void CloseTag()
    {
        if (_openTag is null) return;
        _openTag = null;
        Op("EMC");
    }

    /// <summary>The page that is drawn on.</summary>
    public PdfPage Page => _page;

    /// <summary>
    /// The largest number, either way, that is written into page content: the largest whole number a reader of PDF
    /// has to be able to read (ISO 32000-1, Annex C). A number is written without an exponent, so one beyond this is
    /// written as a whole number that a reader may not read. A coordinate, a size or anything else that comes to a
    /// larger number is refused.
    /// </summary>
    internal const double MaxNumber = int.MaxValue;

    // Where the content stood when the drawing call that is running began. A number that is refused takes the
    // content back to there, so that half an operation is never left in the page, and what it had changed with it.
    private int _mark;
    private Changed _changedAtMark;

    private string N(double v) => PdfNumber.Format(Checked(v));
    private StringBuilder Op(string op) => _sb.Append(op).Append('\n');
    // Appends a number without creating a temporary string; page content is mostly numbers.
    internal StringBuilder Num(double v) => Num(_sb, Checked(v));
    private static StringBuilder Num(StringBuilder sb, double v)
    {
        if (!(Math.Abs(v) <= MaxNumber)) throw Refusal(v);
        v = Math.Round(v, 4);
        if (v == 0) return sb.Append("0 ");
        return sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"{v:0.####} ");
    }

    /// <summary>Every number of page content passes here. One that is not a number (NaN) is refused as well.</summary>
    private double Checked(double v)
    {
        if (Math.Abs(v) <= MaxNumber) return v;   // false for NaN
        (_sb.Length, _changed) = (_mark, _changedAtMark);
        throw Refusal(v);
    }

    /// <summary>The exception that refuses a number of page content.</summary>
    internal static ArgumentOutOfRangeException Refusal(double v) =>
        new(null, v, string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"A coordinate, size or other number of the page's content {(double.IsNaN(v) ? "is not a number (NaN)" : "comes to " + v.ToString(System.Globalization.CultureInfo.InvariantCulture))}, and it has to be a number of at most {MaxNumber} either way: the largest whole number that a reader of PDF has to read. Nothing of this call was drawn. Look for the value among the positions and sizes the call was given; for a layout document, among its page size, font sizes, margins, indents, spacing and widths."));

    /// <summary>The content drawn so far and not yet committed, for the tests.</summary>
    internal string ContentSoFar => _sb.ToString();

    /// <summary>
    /// What every call that draws starts with. It is refused while another thread uses the document
    /// (<see cref="PdfDocument.TakeTurn"/>), which this thread then has until what is returned is disposed of, and
    /// when the surface is closed.
    /// </summary>
    private PdfDocument.Turn Begin()
    {
        var turn = _page.Document.TakeTurn();
        if (_closed)
        {
            turn.Dispose();
            throw new ObjectDisposedException(nameof(PdfGraphics), $"This {nameof(PdfGraphics)} is closed: it was disposed of, or the document was saved. Ask the page for a new one with {nameof(PdfPage)}.{nameof(PdfPage.Graphics)} or {nameof(PdfPage.CreateGraphics)}.");
        }
        (_mark, _changedAtMark) = (_sb.Length, _changed);
        return turn;
    }

    /// <summary>
    /// Runs a public call that draws through other calls as one. A refused number takes the content back only to
    /// where the inner call began, so whatever stopped it, this takes the page back to where it was when the whole
    /// call began: its content, the fonts and pictures it registered on the page, and what is open. The callback of <see cref="DrawPath"/> can call <see cref="Save"/>,
    /// <see cref="BeginMarkedContent"/> or the calls that end them, so what is open is taken back as well: the saved
    /// states, the marked content and its place in the structure tree.
    /// </summary>
    private T AsOne<T>(Func<T> draw)
    {
        using var turn = Begin();
        int mark = _sb.Length, registered = _page.Registered.Count, artifactDepth = _artifactDepth, mcid = _page.NextMcid;
        var (openTag, changed, saved, foreign) = (_openTag, _changed, _saved, _foreignArtifact);
        bool outermost = _undo is null;
        var undo = _undo ??= new List<Action>();
        int undone = undo.Count;
        bool drawn = false;
        try
        {
            var result = draw();
            drawn = true;
            return result;
        }
        finally
        {
            if (!drawn)
            {
                _sb.Length = mark;
                _page.TakeBackResources(registered);
                for (int i = undo.Count - 1; i >= undone; i--) undo[i]();
                undo.RemoveRange(undone, undo.Count - undone);
                (_changed, _saved, _artifactDepth, _openTag, _foreignArtifact, _page.NextMcid) = (changed, saved, artifactDepth, openTag, foreign, mcid);
            }
            if (outermost) _undo = null;
        }
    }

    // While a call runs as one: what it did outside the content that is taken back if it is refused, the newest last.
    // The glyphs it gave a font stay: the font is the document's, and other pages may have been given the same glyphs
    // since, so they cannot be told apart. They cost the bytes of their outlines in the file, and nothing else.
    private List<Action>? _undo;

    // ---- graphics state -------------------------------------------------------------------

    /// <summary>
    /// Remembers the coordinate system, the clipping area and the opacity as they are now, for <see cref="Restore"/>
    /// to go back to. Calls can be nested, and those still open when the drawing ends are closed then.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The graphics object has been disposed.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var pdf = PdfDocument.Open("a.pdf");
    /// var g = pdf.Pages[0].Graphics;
    /// var font = new PdfFont(PdfFontFamily.Arimo.Bold, 60);
    ///
    /// g.Save();
    /// g.SetOpacity(0.3);
    /// g.Rotate(-45, 306, 396);
    /// g.DrawString("DRAFT", font, PdfColor.Red, 200, 416);
    /// g.Restore();
    /// // Upright and opaque again.
    /// g.DrawLine(PdfPen.Black(), 72, 740, 540, 740);
    ///
    /// pdf.Save("draft.pdf");
    /// </code>
    /// </example>
    public void Save()
    {
        using var turn = Begin();
        _saved = _saved.Push(_changed);
        _page.DeepestSave = Math.Max(_page.DeepestSave, ++_depth);
        Op("q");
    }
    // How many calls of Save() have not been restored.
    private int _depth;
    /// <summary>
    /// Goes back to the coordinate system, clipping area and opacity of the last <see cref="Save"/> that was not
    /// restored yet. It does nothing when there is none.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The graphics object has been disposed.</exception>
    public void Restore() { using var turn = Begin(); if (!_saved.IsEmpty) { _saved = _saved.Pop(out _changed); _depth--; Op("Q"); } }

    /// <summary>Rounds the corners of the lines drawn until the next <see cref="Restore"/>. A sharp corner has a point otherwise, which reaches beyond it by more than the line is wide.</summary>
    internal void RoundCorners() { using var turn = Begin(); Op("1 j"); }

    /// <summary>
    /// Moves the origin, so that what is drawn afterwards is <paramref name="offsetX"/> points further right and
    /// <paramref name="offsetY"/> points further down. It holds until <see cref="Restore"/>.
    /// </summary>
    public void Translate(double offsetX, double offsetY) => Transform(1, 0, 0, 1, offsetX, offsetY);
    /// <summary>
    /// Makes everything drawn afterwards larger or smaller, positions and line widths included, seen from the current
    /// origin. It holds until <see cref="Restore"/>.
    /// </summary>
    /// <param name="scaleX">The factor across: 1 changes nothing, 2 doubles, and a negative number mirrors left and
    /// right.</param>
    /// <param name="scaleY">The factor down the page, in the same way.</param>
    public void Scale(double scaleX, double scaleY) => Transform(scaleX, 0, 0, scaleY, 0, 0);

    /// <summary>Rotates clockwise (as seen on the page) around the current origin.</summary>
    public void Rotate(double degrees)
    {
        double r = degrees * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
        Transform(c, s, -s, c, 0, 0);
    }

    /// <summary>
    /// Turns everything drawn afterwards clockwise around a point, which stays where it is. It holds until
    /// <see cref="Restore"/>.
    /// </summary>
    /// <param name="degrees">The angle in degrees; a negative number turns counter-clockwise.</param>
    /// <param name="centerX">The point's distance in points from the current origin to the right.</param>
    /// <param name="centerY">The point's distance in points from the current origin downwards.</param>
    public void Rotate(double degrees, double centerX, double centerY)
    {
        AsOne(() => { Translate(centerX, centerY); Rotate(degrees); Translate(-centerX, -centerY); return 0; });
    }

    /// <summary>
    /// Applies a transformation of your own to everything drawn afterwards, on top of those that hold already: the
    /// point (x, y) is drawn at (a·x + c·y + e, b·x + d·y + f). It holds until <see cref="Restore"/>.
    /// </summary>
    public void Transform(double a, double b, double c, double d, double e, double f)
    {
        using var turn = Begin();
        Num(a); Num(b); Num(c); Num(d); Num(e); Num(f); Op("cm");
        var on = _changed.Axes ?? new Axes(1, 0, 0, 1);
        _changed = _changed with { Axes = new Axes(a * on.A + b * on.C, a * on.B + b * on.D, c * on.A + d * on.C, c * on.B + d * on.D) };
    }

    /// <summary>Sets the opacity (0 transparent, 1 opaque) of everything drawn until the next Restore.</summary>
    /// <param name="opacity">From 0, transparent, to 1, opaque.</param>
    /// <exception cref="ArgumentOutOfRangeException">The opacity is below 0, above 1 or not a number.</exception>
    /// <exception cref="ObjectDisposedException">The graphics object has been disposed.</exception>
    public void SetOpacity(double opacity)
    {
        using var turn = Begin();
        // Refused, not clamped: 50 is more likely a percentage than "as opaque as can be". False for NaN too.
        if (!(opacity >= 0 && opacity <= 1))
            throw new ArgumentOutOfRangeException(nameof(opacity), opacity, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"The opacity is {opacity}, and it goes from 0, transparent, to 1, opaque."));
        string name = _page.Document.OpacityResource(_page, opacity);
        _sb.Append(PdfName.Token(name)).Append(" gs\n");
        _changed = _changed with { SeeThrough = opacity < 1 };
    }

    /// <summary>
    /// Limits everything drawn afterwards to a rectangle, given in points: what lies outside it is not shown. A
    /// second call leaves only what is in both rectangles. It holds until <see cref="Restore"/>, so call
    /// <see cref="Save"/> first.
    /// </summary>
    public void ClipRectangle(double x, double y, double width, double height)
    {
        using var turn = Begin();
        Num(x); Num(y); Num(width); Num(height); Op("re W n");
    }

    // ---- shapes ---------------------------------------------------------------------------

    private void Stroke(PdfPen pen)
    {
        Line(pen.Color, pen.Width);
        _sb.Append('[');
        var dashes = pen.Dashes;
        for (int i = 0; i < dashes.Length; i++) _sb.Append(i > 0 ? " " : "").Append(N(dashes[i]));
        _sb.Append("] 0 d ");
        _changed = _changed with { Dashed = dashes.Length > 0 };
    }

    private void Line(PdfColor c, double width)
    {
        Num(c.R); Num(c.G); Num(c.B); _sb.Append("RG ");
        Num(width); _sb.Append("w ");
        _changed = _changed with { Line = true };
    }

    /// <summary>Text that follows is outlined as well as filled, which makes it bolder. The dashes of a pen that drew before are no part of that.</summary>
    private void Bolder(PdfFont font, PdfColor color)
    {
        Line(color, font.Size * 0.03);
        if (_changed.Dashed) _sb.Append("[] 0 d ");
        _changed = _changed with { Dashed = false };
        _sb.Append("2 Tr ");
    }

    private void Fill(PdfColor c)
    {
        Num(c.R); Num(c.G); Num(c.B); _sb.Append("rg ");
        _changed = _changed with { Fill = true };
    }

    /// <summary>Called by all that leaves a mark on the page.</summary>
    private void Drawn()
    {
        if (_openTag is null && _artifactDepth == 0 && !_foreignArtifact) _page.DrawnWithoutTag = true;
    }

    private void Paint(PdfPen? pen, PdfColor? fill)
    {
        Drawn();
        if (pen != null && fill != null) Op("B");
        else if (fill != null) Op("f");
        else if (pen != null) Op("S");
        else Op("n");
    }

    private void Setup(PdfPen? pen, PdfColor? fill)
    {
        using var turn = Begin();
        if (pen != null) Stroke(pen);
        if (fill != null) Fill(fill.Value);
    }

    /// <summary>
    /// Draws a straight line from (<paramref name="x1"/>, <paramref name="y1"/>) to (<paramref name="x2"/>,
    /// <paramref name="y2"/>), in points. Half the width of the pen lies on each side of it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="pen"/> is null. Nothing is drawn.</exception>
    public void DrawLine(PdfPen pen, double x1, double y1, double x2, double y2)
    {
        using var turn = Begin();
        ArgumentNullException.ThrowIfNull(pen);
        Setup(pen, null);
        Num(x1); Num(y1); _sb.Append("m "); Num(x2); Num(y2); Op("l S");
        Drawn();
    }

    /// <summary>
    /// Draws a rectangle whose top-left corner is at (<paramref name="x"/>, <paramref name="y"/>), all in points.
    /// </summary>
    /// <param name="pen">The outline, drawn with its middle on the edge; null for none.</param>
    /// <param name="fill">The color inside; null leaves it open, so that what is beneath shows.</param>
    /// <param name="x">The left edge.</param>
    /// <param name="y">The top edge.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height, downwards from <paramref name="y"/>.</param>
    public void DrawRectangle(PdfPen? pen, PdfColor? fill, double x, double y, double width, double height)
    {
        using var turn = Begin();
        Setup(pen, fill);
        Num(x); Num(y); Num(width); Num(height); _sb.Append("re ");
        Paint(pen, fill);
    }

    /// <summary>
    /// Draws a rectangle: its outline with the pen, its inside with the fill color. Null leaves either of them out.
    /// </summary>
    public void DrawRectangle(PdfPen? pen, PdfColor? fill, PdfRect bounds) => DrawRectangle(pen, fill, bounds.X, bounds.Y, bounds.Width, bounds.Height);

    /// <summary>
    /// Draws a rectangle with round corners, placed as
    /// <see cref="DrawRectangle(PdfPen?, PdfColor?, double, double, double, double)"/> places one. A null pen draws
    /// no outline and a null fill no inside.
    /// </summary>
    /// <param name="pen">The outline, or null.</param>
    /// <param name="fill">The color inside, or null.</param>
    /// <param name="x">The left edge, in points.</param>
    /// <param name="y">The top edge, in points.</param>
    /// <param name="width">The width in points.</param>
    /// <param name="height">The height in points.</param>
    /// <param name="radius">The radius of the corners in points. More than half the shorter side counts as half of
    /// it.</param>
    /// <exception cref="ArgumentOutOfRangeException">The radius is below 0 or not a number (NaN). Nothing is drawn.</exception>
    public void DrawRoundedRectangle(PdfPen? pen, PdfColor? fill, double x, double y, double width, double height, double radius)
    {
        using var turn = Begin();
        // A radius that is not a number (NaN) is refused with the numbers of the path.
        if (radius < 0)
            throw new ArgumentOutOfRangeException(nameof(radius), radius, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"The radius of the corners is {radius}, and it has to be 0 or more."));
        DrawPath(pen, fill, p => Rounded(p, x, y, width, height, radius));
    }

    /// <summary>The path of a rectangle with round corners. Beyond: how far its straight sides are moved out, while the corners stay where they are.</summary>
    private static void Rounded(PdfPathBuilder p, double x, double y, double width, double height, double radius, double beyond = 0)
    {
        double r = Math.Min(radius, Math.Min(width, height) / 2), k = r * 0.5523, right = x + width, bottom = y + height;
        p.MoveTo(x + r, y);
        Side(x + r, y - beyond, right - r, y - beyond, right - r, y);
        p.CurveTo(right - r + k, y, right, y + r - k, right, y + r);
        Side(right + beyond, y + r, right + beyond, bottom - r, right, bottom - r);
        p.CurveTo(right, bottom - r + k, right - r + k, bottom, right - r, bottom);
        Side(right - r, bottom + beyond, x + r, bottom + beyond, x + r, bottom);
        p.CurveTo(x + r - k, bottom, x, bottom - r + k, x, bottom - r);
        Side(x - beyond, bottom - r, x - beyond, y + r, x, y + r);
        p.CurveTo(x, y + r - k, x + r - k, y, x + r, y).Close();

        void Side(double x1, double y1, double x2, double y2, double x3, double y3)
        {
            if (beyond > 0) p.LineTo(x1, y1).LineTo(x2, y2);
            p.LineTo(x3, y3);
        }
    }

    /// <summary>
    /// Draws the background and the border of a box or a text frame. End is the color at the right edge, which the fill changes into from the left
    /// edge on; null for one color.
    /// </summary>
    internal void DrawBox(PdfPen? pen, PdfColor? fill, PdfColor? end, double x, double y, double width, double height, double radius)
    {
        using var turn = Begin();
        // The width is a factor below, and one that is written as 0 is not allowed there.
        if (fill is { } start && end is { } to && to != start && width >= 0.001)
        {
            Save();
            if (radius > 0) ClipPath(p => Rounded(p, x, y, width, height, radius));
            else ClipRectangle(x, y, width, height);
            // The gradient goes from 0 to 1, so that all boxes with the same two colors share one.
            Transform(width, 0, 0, 1, x, 0);
            _sb.Append(PdfName.Token(_page.Document.GradientResource(_page, start, to))).Append(" sh\n");
            Drawn();
            Restore();
            if (pen is null) return;
            fill = null;
        }
        if (radius > 0) DrawRoundedRectangle(pen, fill, x, y, width, height, radius);
        else DrawRectangle(pen, fill, x, y, width, height);
    }

    /// <summary>
    /// Cuts off what is drawn until the next <see cref="Restore"/> at the round corners of a rectangle. With sides it is cut off along its
    /// straight sides too; without, a line along one of them keeps its whole width.
    /// </summary>
    internal void ClipCorners(double x, double y, double width, double height, double radius, bool sides) => ClipPath(p => Rounded(p, x, y, width, height, radius, beyond: sides ? 0 : 1000));

    private void ClipPath(Action<PdfPathBuilder> build)
    {
        using var turn = Begin();
        build(new PdfPathBuilder(this, _sb));
        Op("W n");
    }

    /// <summary>
    /// Draws the ellipse that just fits in a rectangle, given by its top-left corner, width and height in points; a
    /// circle where the two are equal. A null pen draws no outline and a null fill no inside.
    /// </summary>
    public void DrawEllipse(PdfPen? pen, PdfColor? fill, double x, double y, double width, double height)
    {
        double rx = width / 2, ry = height / 2, cx = x + rx, cy = y + ry, kx = rx * 0.5523, ky = ry * 0.5523;
        DrawPath(pen, fill, p => p
            .MoveTo(cx + rx, cy)
            .CurveTo(cx + rx, cy + ky, cx + kx, cy + ry, cx, cy + ry)
            .CurveTo(cx - kx, cy + ry, cx - rx, cy + ky, cx - rx, cy)
            .CurveTo(cx - rx, cy - ky, cx - kx, cy - ry, cx, cy - ry)
            .CurveTo(cx + kx, cy - ry, cx + rx, cy - ky, cx + rx, cy)
            .Close());
    }

    /// <summary>
    /// Draws a closed shape with straight sides through the points, the last joined to the first. A null pen draws no
    /// outline and a null fill no inside. With fewer than two points nothing is drawn.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="points"/> is null.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var pdf = new PdfDocument();
    /// var g = pdf.AddPage().Graphics;
    /// // A triangle with a black outline.
    /// g.DrawPolygon(PdfPen.Black(), PdfColor.LightGray, (100, 200), (150, 100), (200, 200));
    /// pdf.Save("triangle.pdf");
    /// </code>
    /// </example>
    public void DrawPolygon(PdfPen? pen, PdfColor? fill, params (double X, double Y)[] points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Length < 2) return;
        DrawPath(pen, fill, p =>
        {
            p.MoveTo(points[0].X, points[0].Y);
            for (int i = 1; i < points.Length; i++) p.LineTo(points[i].X, points[i].Y);
            p.Close();
        });
    }

    /// <summary>
    /// Draws the path that <paramref name="build"/> makes with the builder it is given. The builder draws only while
    /// <paramref name="build"/> runs. When <paramref name="build"/> throws, or a number given to the builder is
    /// refused, nothing of the path is drawn, also when <paramref name="build"/> caught the exception: the call then
    /// throws it again once <paramref name="build"/> has returned. A path starts with
    /// <see cref="PdfPathBuilder.MoveTo"/> or <see cref="PdfPathBuilder.Rectangle"/>. A null pen draws no outline,
    /// and a null fill fills nothing.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="build"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The path starts with <see cref="PdfPathBuilder.LineTo"/> or <see cref="PdfPathBuilder.CurveTo"/>.
    /// </exception>
    public void DrawPath(PdfPen? pen, PdfColor? fill, Action<PdfPathBuilder> build)
    {
        using var turn = Begin();
        ArgumentNullException.ThrowIfNull(build);
        AsOne(() =>
        {
            Setup(pen, fill);
            var builder = new PdfPathBuilder(this, _sb);
            try { _page.Document.RunOfTheProgram(() => build(builder)); }
            finally { builder.Done = true; }
            if (builder.Refused is { } refused) throw refused;
            Paint(pen, fill);
            return 0;
        });
    }

    // ---- text -----------------------------------------------------------------------------

    /// <summary>
    /// Draws a single line of text. (x, y) is the left end of the baseline. Each line break in the text and each tab is
    /// drawn as one space; <see cref="DrawText"/> starts a new line at a line break.
    /// </summary>
    /// <remarks>
    /// Line breaks are "\n", "\r", the two together, which count as one, "\v", "\f", U+2028 and U+2029. No warning
    /// says that a text had one. Text from right to left, such as Hebrew, is put in the order it is read in, and (x, y) stays its left end.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="font"/> is null. Nothing is drawn.</exception>
    public void DrawString(string text, PdfFont font, PdfColor color, double x, double y)
    {
        if (font is not null && text is not null && Bidi.Needs(text)) DrawInOrder(text, font, color, x, y, DirectionOf(text));
        else if (font?.Fallback is not null && text is not null && !font.Face.HasItself(text)) DrawInParts(text, font, color, x, y);
        else DrawSpacedString(font is null || text is null ? text! : font.Face.Joined(text), font!, color, x, y, 0, 0);
    }

    // One line of text in several fonts, each part in the one that has its characters: as wide as PdfFont.MeasureWidth says.
    private void DrawInParts(string text, PdfFont font, PdfColor color, double x, double y)
    {
        using var turn = Begin();
        AsOne(() =>
        {
            foreach (var (part, its) in font.Parts(text))
            {
                DrawSpacedString(its.Face.Joined(part), its, color, x, y, 0, 0);
                x += its.MeasureWidth(part);
            }
            return 0;
        });
    }

    /// <summary>
    /// Draws a single line of text in which every space from the character at <paramref name="from"/> on is
    /// wider by <paramref name="spaceExtra"/> points, as the spaces of a justified line are. The line is one
    /// text operation with its spaces in it, so a reader of the file gets the words with spaces between them.
    /// The text is as <see cref="PdfFontFace.Joined"/> gives it. <paramref name="continues"/>: a character drawn before
    /// it, in another font or look, is what a mark it starts with belongs to. <paramref name="spaceAdded"/>: the text ends with
    /// a space for those who read by the tags, which has no part in the layout, so it is not made wider.
    /// </summary>
    internal void DrawSpacedString(string text, PdfFont font, PdfColor color, double x, double y, double spaceExtra, int from, bool continues = false, bool spaceAdded = false)
    {
        using var turn = Begin();
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        // Refused as they would be with text to draw.
        Checked(x); Checked(y); Checked(font.Size);
        if (text.Length == 0) return;
        text = PdfFontFace.LineEndsAsOne(text);
        bool marks = _page.Document.CheckCharacters(_page, font, text, continues);
        _page.LongestText = Math.Max(_page.LongestText, text.Length);
        var (binding, name) = _page.Document.BindFont(_page, font.Face);
        Fill(color);
        // Letters far apart look like words of one letter to a program that takes the text out of the file, so it is told the text.
        bool apart = font.LetterSpacing > font.Size * 0.05 && text.Length > 1;
        if (apart) AppendActualText(_sb.Append("/Span <<"), text).Append(">> BDC\n");
        if (marks && DrawWithMarks(text, font, color, x, y, spaceExtra, from, spaceAdded, binding, name, apart))
        {
            if (apart) Op("EMC");
            Drawn();
            return;
        }
        _sb.Append("BT ").Append(PdfName.Token(name)).Append(' ');
        Num(font.Size);
        // A missing italic face is imitated by slanting, a missing bold face by outlining the glyphs.
        _sb.Append(font.SyntheticItalic ? "Tf 1 0 0.2126 -1 " : "Tf 1 0 0 -1 ");
        Num(x); Num(y); _sb.Append("Tm ");
        if (font.SyntheticBold) Bolder(font, color);
        if (font.LetterSpacing != 0) { Num(font.LetterSpacing); _sb.Append("Tc "); }
        if (spaceExtra == 0 || text.IndexOf(' ', from) < 0) binding.Encode(text, _sb, font.Face.Kerning);
        else
        {
            // One array for TJ: the text in parts that each end with a space, and after each part a number that
            // moves the next one on. The number is in thousandths of the font size and is taken off the
            // position, so it is negative here (ISO 32000-1, 9.4.3). It also holds the font's kerning between
            // the space and what follows it, which is lost where the two are encoded apart.
            var part = new StringBuilder();
            _sb.Append('[');
            for (int start = 0; start < text.Length;)
            {
                int space = text.IndexOf(' ', Math.Max(start, from));
                if (spaceAdded && space == text.Length - 1) space = -1;
                int end = space < 0 ? text.Length : space + 1;
                part.Clear();
                binding.Encode(text[start..end], part, font.Face.Kerning);
                // Encode wrote one string and "Tj", or an array and "TJ": what it shows goes into the one array.
                bool array = part[^1] == 'J';
                _sb.Append(part, array ? 1 : 0, part.Length - (array ? 5 : 3));
                if (space >= 0)
                {
                    int next = Layout.Piece.Drawn(font.Face, text.AsSpan(end), last: false);
                    _sb.Append(' ');
                    Num(-(Widened(spaceExtra, font.Size) + (next < 0 ? 0 : font.Face.GetKerning(' ', next))) * 1000);
                }
                start = end;
            }
            _sb.Append("] TJ");
        }
        if (font.LetterSpacing != 0) _sb.Append(" 0 Tc");
        Op(font.SyntheticBold ? " 0 Tr ET" : " ET");
        if (apart) Op("EMC");
        Drawn();
    }

    /// <summary>
    /// Draws one character <paramref name="count"/> times in a row, each copy <paramref name="pitch"/> points after the
    /// one before it, the first at (<paramref name="x"/>, <paramref name="y"/>): the dots of a leader. It is one text
    /// operation whatever the count. The character spacing (Tc) takes each copy on from the end of the one before to
    /// the pitch, by the width the file gives the reader for the character, so that the reader puts each copy where a
    /// copy drawn by itself would be. The file holds one code of the character for each copy and nothing more.
    /// </summary>
    internal void DrawRow(char character, int count, double pitch, PdfFont font, PdfColor color, double x, double y)
    {
        using var turn = Begin();
        Checked(x); Checked(y); Checked(font.Size);
        if (count <= 0) return;
        // A character the reader is told is wider or narrower than the layout measured it would put the copies out of
        // step by that much each; the spacing is reckoned from the reader's width at the size as Num writes it, to four
        // decimals, and written with all its digits.
        double spacing = Checked(pitch - font.Face.WrittenAdvance(character) * Math.Round(font.Size, 4));
        // Where the last copy is, as a copy drawn by itself there would be refused.
        Checked(x + pitch * (count - 1));
        _page.Document.CheckCharacters(_page, font, character.ToString());
        var (binding, name) = _page.Document.BindFont(_page, font.Face);
        var one = new StringBuilder();
        binding.Encode(character.ToString(), one, kerning: false);
        Fill(color);
        _sb.Append("BT ").Append(PdfName.Token(name)).Append(' ');
        Num(font.Size);
        _sb.Append(font.SyntheticItalic ? "Tf 1 0 0.2126 -1 " : "Tf 1 0 0 -1 ");
        Num(x); Num(y); _sb.Append("Tm ");
        if (font.SyntheticBold) Bolder(font, color);
        _sb.Append(Math.Abs(spacing) < 1e-12 ? "0" : spacing.ToString("0.############", System.Globalization.CultureInfo.InvariantCulture)).Append(" Tc ");
        // Encode wrote the code between its brackets and " Tj": "(.) Tj" or "<0011> Tj". The brackets hold it once for each copy.
        _sb.Append(one[0]);
        for (int i = 0; i < count; i++) _sb.Append(one, 1, one.Length - 5);
        _sb.Append(one, one.Length - 4, 4);
        // Tc is part of the graphics state, which BT and ET leave as it is: what is drawn after this has none.
        Op(font.SyntheticBold ? " 0 Tc 0 Tr ET" : " 0 Tc ET");
        Drawn();
    }

    /// <summary>
    /// How much wider a space is, in units of the font size. Text of no size, or of so little that the number would be
    /// beyond what page content holds, shows nothing, so its spaces are not widened: it neither divides by nothing
    /// nor makes a number that is refused.
    /// </summary>
    private static double Widened(double spaceExtra, double size)
    {
        double widened = spaceExtra / size;
        return double.IsFinite(widened) && Math.Abs(widened) * 1000 <= MaxNumber / 2 ? widened : 0;
    }

    /// <summary>
    /// Draws text that stands for other text, as the hyphen drawn where a line breaks at a soft hyphen stands for
    /// the soft hyphen. A reader of the file gets <paramref name="actual"/> in its place (ISO 32000-1, 14.9.4). The
    /// marked content is inside whatever is open, so it belongs to the same structure element.
    /// </summary>
    internal void DrawReplacedString(string text, string actual, PdfFont font, PdfColor color, double x, double y) => AsOne(() =>
    {
        AppendActualText(_sb.Append("/Span <<"), actual).Append(">> BDC\n");
        DrawString(text, font, color, x, y);
        Op("EMC");
        return 0;
    });

    /// <summary>
    /// The same, as content of its own of <paramref name="element"/>: one marked content that has the number and the text
    /// that stands for it, with none inside another. What is open is ended first, and nothing is open afterwards. So the
    /// text before it and after it is content of its own, and a reader that does not look into marked content within
    /// marked content loses none of it. Inside decoration it is drawn as the other overload draws it.
    /// </summary>
    internal void DrawReplacedString(string text, string actual, PdfFont font, PdfColor color, double x, double y, PdfStructureElement element) => AsOne(() =>
    {
        if (_foreignArtifact || _artifactDepth > 0) { DrawReplacedString(text, actual, font, color, x, y); return 0; }
        BeginContent(element, actual);
        DrawString(text, font, color, x, y);
        CloseTag();
        return 0;
    });

    /// <summary>
    /// Draws a box that stands on the baseline, with a tick or without. A reader of the file gets <paramref name="actual"/> in its place, by a space that is drawn
    /// in the box: programs that take out the text look at text alone.
    /// </summary>
    internal void DrawCheckbox(string actual, bool ticked, PdfFont font, PdfColor color, double x, double y, double size, PdfStructureElement? element) => AsOne(() =>
    {
        // In a span of its own: some programs look for such a text in a span and nowhere else.
        Tag(element);
        AppendActualText(_sb.Append("/Span <<"), actual).Append(">> BDC\n");
        DrawString(" ", font, color, x, y);
        var pen = new PdfPen(color, Math.Max(0.5, size / 11));
        DrawRectangle(pen, null, x, y - size, size, size);
        if (ticked)
        {
            DrawLine(pen, x + size * 0.2, y - size * 0.5, x + size * 0.42, y - size * 0.25);
            DrawLine(pen, x + size * 0.42, y - size * 0.25, x + size * 0.8, y - size * 0.77);
        }
        Op("EMC");
        return 0;
    });

    // A text string in UTF-16BE with its byte order mark, written in hexadecimal.
    private static StringBuilder AppendActualText(StringBuilder sb, string actual)
    {
        sb.Append("/ActualText <FEFF");
        foreach (char c in actual) sb.Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
        return sb.Append('>');
    }

    /// <summary>
    /// The room that a text takes as <see cref="DrawString"/> draws it, on one line: its width, and the height of a line
    /// of the font. Nothing is drawn.
    /// </summary>
    /// <remarks>
    /// <para>The width is that of <see cref="PdfFont.MeasureWidth"/>. Each line break and each tab is as wide as the
    /// space it is drawn as.</para>
    /// <para>The height is <see cref="PdfFont.LineHeight"/>, the distance from one line to the next. It is the same for
    /// every text in the font, also for an empty one and for one with line breaks, and it is what <see cref="DrawText"/>
    /// returns for one line. It is not the height of the letters themselves: "." is as high as "Ag" here. From its
    /// baseline a text can reach <see cref="PdfFont.Ascent"/> up and <see cref="PdfFont.Descent"/> down. For the height
    /// of a text of several lines take what <see cref="DrawText"/> returns.</para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="font"/> is null.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var pdf = new PdfDocument();
    /// var g = pdf.AddPage().Graphics;
    /// var font = new PdfFont(PdfFontFamily.Arimo.Regular, 12);
    /// double y = 100;
    /// foreach (string amount in new[] { "1,200.00", "80.00" })
    /// {
    ///     // Each amount ends at 540 points from the left, one line beneath the other.
    ///     PdfSize size = g.MeasureString(amount, font);
    ///     g.DrawString(amount, font, PdfColor.Black, 540 - size.Width, y);
    ///     y += size.Height;
    /// }
    /// pdf.Save("amounts.pdf");
    /// </code>
    /// </example>
    public PdfSize MeasureString(string text, PdfFont font)
    {
        ArgumentNullException.ThrowIfNull(font);
        return new PdfSize(font.MeasureWidth(text), font.LineHeight);
    }

    /// <summary>Draws word-wrapped text inside a rectangle and returns the height the text occupies.</summary>
    /// <remarks>Lines break where the lines of a paragraph do; a word wider than the rectangle is cut, so that a line is wider than it only where a single character is. The first line begins at the top of the rectangle, so its capitals start a little lower. Text from right to left is put in order, and stands at the left unless <paramref name="alignment"/> says something else.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> or <paramref name="font"/> is null. Nothing is drawn.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="alignment"/> or <paramref name="verticalAlignment"/> is not one of
    /// the values there are, or a number comes to one that a page cannot hold. Nothing is drawn.</exception>
    public double DrawText(string text, PdfFont font, PdfColor color, PdfRect bounds, TextAlignment alignment = TextAlignment.Left, VerticalAlignment verticalAlignment = VerticalAlignment.Top)
    {
        using var turn = Begin();
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        GivenNumber.OneOf(alignment, "The alignment of the text", nameof(alignment));
        GivenNumber.OneOf(verticalAlignment, "The vertical alignment of the text", nameof(verticalAlignment));
        return AsOne(() => DrawLines(text, font, color, bounds, alignment, verticalAlignment));
    }

    private double DrawLines(string text, PdfFont font, PdfColor color, PdfRect bounds, TextAlignment align, VerticalAlignment verticalAlign)
    {
        // Where the area is, is written, even for no text. Its width and height are for the layout: an infinite or a
        // very large one is no limit, and only what is drawn by them is checked. One that is not a number lays out nothing.
        Checked(bounds.X); Checked(bounds.Y);
        if (double.IsNaN(bounds.Width)) Checked(bounds.Width);
        if (double.IsNaN(bounds.Height)) Checked(bounds.Height);
        var style = new Layout.ResolvedStyle(PdfFontFamily.Of(font), font.Size, color, font.SyntheticBold, font.SyntheticItalic, false);
        var para = new Layout.Paragraph(text) { Alignment = align, SpaceAfter = 0 };
        var lines = Layout.LayoutEngine.LayoutParagraph(para, bounds.Width, new Layout.LayoutContext(), style);
        double total = 0;
        for (int i = 0; i < lines.Count; i++) total += (i == 0 ? 0 : lines[i].TopSpace) + lines[i].Height;
        double y = verticalAlign switch
        {
            VerticalAlignment.Center => bounds.Y + (bounds.Height - total) / 2,
            VerticalAlignment.Bottom => bounds.Bottom - total,
            _ => bounds.Y,
        };
        foreach (var line in lines)
        {
            line.Draw(this, bounds.X, y, null);
            y += line.Height;
        }
        return total;
    }

    // ---- images ---------------------------------------------------------------------------

    /// <summary>
    /// Draws an image stretched to a rectangle, given by its top-left corner, width and height in points. The
    /// overload without a height keeps the shape of the image.
    /// </summary>
    /// <remarks>What of an SVG image is not drawn is in <see cref="PdfDocument.Warnings"/> (<see cref="PdfWarningKind.ImageIncomplete"/>).</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is null. Nothing is drawn.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is below 0, or a number is not one that a page can hold. Nothing is drawn.</exception>
    public void DrawImage(PdfImage image, double x, double y, double width, double height)
    {
        using var mine = Begin();
        ArgumentNullException.ThrowIfNull(image);
        GivenNumber.Size(width, "The width of an image", nameof(width));
        GivenNumber.Size(height, "The height of an image", nameof(height));
        Show(image, x, y, width, height);
        _page.Document.ImageIsIncomplete(_page, image);
    }

    /// <summary>Operators that were made elsewhere, each number of them in reach, with nothing of the graphics state left changed but the color of fills.</summary>
    internal void Raw(StringBuilder operators) { using var turn = Begin(); _sb.Append(operators); }

    /// <summary>The same as <see cref="DrawImage(PdfImage, double, double, double, double)"/> for the layout, which lists itself what is not drawn.</summary>
    internal void Show(PdfImage image, double x, double y, double width, double height)
    {
        using var mine = Begin();
        // Refused before the picture is registered on the page, so that one that is not drawn is not saved with it.
        Checked(width); Checked(-height); Checked(x); Checked(y + height);
        string name = image.Vector is null ? _page.Document.BindImage(_page, image) : _page.Document.BindVector(_page, image, _depth, _changed.SeeThrough);
        if (image.Vector is null)
        {
            var (across, down) = Lengths(width, height);
            _page.NoteImage(image, across, down);
        }
        _sb.Append("q ");
        Num(width); _sb.Append("0 0 "); Num(-height); Num(x); Num(y + height);
        Drawn();
        _sb.Append("cm ");
        // Its shapes say their colors themselves, but the outline of imitated bold text takes the dashes that hold.
        if (image.Vector is not null && _changed.Dashed) _sb.Append("[] 0 d ");
        if (image.OrientationMatrix is { } turn) { foreach (double v in turn) Num(v); _sb.Append("cm "); }
        _sb.Append(PdfName.Token(name)).Append(" Do Q\n");
    }

    /// <summary>Draws the image at the given width, keeping its aspect ratio: that of its pixels, or, where the file states another resolution down than across, that of the picture. Returns the height used.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is null. Nothing is drawn.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0, or a number is not one that a page can hold. Nothing is drawn.</exception>
    public double DrawImage(PdfImage image, double x, double y, double width)
    {
        using var turn = Begin();
        ArgumentNullException.ThrowIfNull(image);
        double h = image.HeightAt(GivenNumber.Size(width, "The width of an image", nameof(width)));
        DrawImage(image, x, y, width, h);
        return h;
    }

    // ---- codes ----------------------------------------------------------------------------

    /// <summary>
    /// Draws a QR code in a square, given by its top-left corner and its width in points. The light border that a scanner needs is
    /// inside the square, and the square is painted white first, so the code can lie on a color or a picture.
    /// </summary>
    /// <remarks>
    /// <para>Its squares are black. When each of them is narrower than 0.34 mm, many scanners and phones cannot read the code:
    /// it is drawn all the same, and <see cref="PdfDocument.Warnings"/> has the width it needs
    /// (<see cref="PdfWarningKind.BarcodeTooSmall"/>).</para>
    /// <para>Screen readers skip it, as they do an image, unless it is drawn between <see cref="BeginMarkedContent"/> and
    /// <see cref="EndMarkedContent"/> with a description. <see cref="Layout.BlockContainer.AddQrCode(string, double?, string?, QrErrorCorrection, bool)"/> does that by itself.</para>
    /// </remarks>
    /// <param name="text">What the code holds: an address, a number or any other text, up to 2,331 bytes with the usual error
    /// correction. A scanner gives it back as it is.</param>
    /// <param name="x">The left edge of the square.</param>
    /// <param name="y">The top edge of the square.</param>
    /// <param name="width">How wide and high the square is. 72 points, one inch, is enough for most addresses,
    /// on a label printer too.</param>
    /// <param name="errorCorrection">How much of the code can be damaged and still be read.</param>
    /// <param name="gs1">Whether the text is GS1 content, with each application identifier in brackets before its value, such as "(01)09521234000129(10)A1234". It is
    /// checked, the brackets are left out of the code, and the code is a GS1 QR Code.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null. Nothing is drawn.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty, too long for a QR code, or cut in the middle of a
    /// character such as an emoji, or, with <paramref name="gs1"/>, not GS1 content. The message says what is wrong with it. Nothing is drawn.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="errorCorrection"/> is not one of the values there are,
    /// <paramref name="width"/> is below 0, or a number is not one that a page can hold. Nothing is drawn.</exception>
    public void DrawQrCode(string text, double x, double y, double width, QrErrorCorrection errorCorrection = QrErrorCorrection.Medium, bool gs1 = false)
    {
        using var turn = Begin();
        GivenNumber.Place(x, "The left edge of a QR code", nameof(x));
        GivenNumber.Place(y, "The top edge of a QR code", nameof(y));
        GivenNumber.Size(width, "The width of a QR code", nameof(width));
        var code = new QrCode(text, errorCorrection, nameof(text), nameof(errorCorrection), gs1);
        DrawCode(code, x, y, width, QrCode.QuietZone);
        if (CodeSize.TooSmall(code, QrCode.QuietZone, width) is { } message) _page.Document.CodeIsTooSmall(_page, message);
        if (!gs1 && Gs1Text.Forgotten("QR code", "GS1 QR Code", text) is { } forgotten) _page.Document.CodeHasGs1AsText(_page, forgotten);
    }

    /// <summary>Draws a QR code with a light border of so many squares, all of it in a square of the width.</summary>
    internal void DrawCode(QrCode code, double x, double y, double width, int border)
    {
        double module = width / (code.Size + 2 * border);
        if (Math.Round(module, 4) == 0) return;   // too small for the numbers of a page
        AsOne(() =>
        {
            OnWhitePaper(x, y, width, width, x + border * module, y + border * module, module, module);
            code.Fill(_sb);
            return Op("Q");
        });
    }

    /// <summary>
    /// Draws a Data Matrix in a rectangle, given by its top-left corner and its width in points: a square as high as it is wide, unless <paramref name="rectangular"/> is true.
    /// The light border that a scanner needs is inside, and the rectangle is painted white first, so the code can lie on a color or a picture.
    /// </summary>
    /// <remarks>
    /// <para>Its squares are black. When each of them is narrower than 0.25 mm, many scanners cannot read the code: it is drawn all the same, and
    /// <see cref="PdfDocument.Warnings"/> has the width it needs (<see cref="PdfWarningKind.BarcodeTooSmall"/>).</para>
    /// <para>Screen readers skip it, as they do an image, unless it is drawn between <see cref="BeginMarkedContent"/> and
    /// <see cref="EndMarkedContent"/> with a description. <see cref="Layout.BlockContainer.AddDataMatrix"/> does that by itself.</para>
    /// </remarks>
    /// <param name="text">What the code holds: a number, a name or any other text, up to 1,304 bytes, 1,954 letters and digits or 2,608 digits.</param>
    /// <param name="x">The left edge.</param>
    /// <param name="y">The top edge.</param>
    /// <param name="width">How wide it is, with the light border. 29 points, 10 mm, are enough for 17 letters and digits, on a label printer too.</param>
    /// <param name="gs1">Whether the text is GS1 content, with each application identifier in brackets before its value, such as "(01)09521234000129(17)271231(10)A1234". It
    /// is checked, the brackets are left out of the code, and the code is a GS1 DataMatrix, as medicine has it.</param>
    /// <param name="rectangular">Whether the code is low and wide, for a narrow place, and not a square. It has room for much less: 98 digits or 72 letters.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null. Nothing is drawn.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> is empty, too long, cut in the middle of a character such as an emoji, or, with <paramref name="gs1"/>, not GS1
    /// content. The message says what is wrong with it. Nothing is drawn.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> is below 0, or a number is not one that a page can hold. Nothing is drawn.</exception>
    public void DrawDataMatrix(string text, double x, double y, double width, bool gs1 = false, bool rectangular = false)
    {
        using var turn = Begin();
        GivenNumber.Place(x, "The left edge of a Data Matrix", nameof(x));
        GivenNumber.Place(y, "The top edge of a Data Matrix", nameof(y));
        GivenNumber.Size(width, "The width of a Data Matrix", nameof(width));
        var code = new DataMatrix(text, gs1, rectangular, nameof(text));
        DrawCode(code, x, y, width);
        if (CodeSize.TooSmall(code, width) is { } message) _page.Document.CodeIsTooSmall(_page, message);
        if (!gs1 && Gs1Text.Forgotten("Data Matrix", "GS1 DataMatrix", text) is { } forgotten) _page.Document.CodeHasGs1AsText(_page, forgotten);
    }

    /// <summary>Draws a Data Matrix with its light border, as wide as is said and as high as its rows need.</summary>
    internal void DrawCode(DataMatrix code, double x, double y, double width)
    {
        const int border = DataMatrix.QuietZone;
        double module = width / (code.Columns + 2 * border);
        if (Math.Round(module, 4) == 0) return;   // too small for the numbers of a page
        AsOne(() =>
        {
            OnWhitePaper(x, y, width, (code.Rows + 2 * border) * module, x + border * module, y + border * module, module, module);
            code.Fill(_sb);
            return Op("Q");
        });
    }

    /// <summary>
    /// Draws a barcode in a rectangle, given by its top-left corner, its width and its height in points. The light space that a scanner
    /// needs at both sides and the value beneath the bars are inside the rectangle, and the rectangle is painted white first.
    /// </summary>
    /// <remarks>
    /// <para>Its bars and its text are black, and the text is in Arimo. When its narrowest bar is narrower than 0.25 mm, or 0.264 mm for the
    /// number of a product, or its bars are lower than 5 mm, many scanners cannot read it: it is drawn all the same, and
    /// <see cref="PdfDocument.Warnings"/> has the size it needs (<see cref="PdfWarningKind.BarcodeTooSmall"/>).</para>
    /// <para>Screen readers skip the bars, as they do an image, unless it is drawn between <see cref="BeginMarkedContent"/> and
    /// <see cref="EndMarkedContent"/> with a description. <see cref="Layout.BlockContainer.AddBarcode"/> does that by itself.</para>
    /// </remarks>
    /// <param name="value">What the barcode holds. A scanner gives it back as it is, but for the brackets of a <see cref="BarcodeType.Gs1_128"/>.</param>
    /// <param name="type">The kind of barcode, such as <see cref="BarcodeType.Code128"/>.</param>
    /// <param name="x">The left edge of the rectangle.</param>
    /// <param name="y">The top edge of the rectangle.</param>
    /// <param name="width">How wide the rectangle is, with the light space at both sides. 200 points are enough for 12 letters and
    /// digits as Code 128, and 121 for the number of a product, on a label printer too.</param>
    /// <param name="height">How high the rectangle is, with the text.</param>
    /// <param name="showText">Whether the value stands beneath the bars, for people to read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null. Nothing is drawn.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is something that the kind of barcode cannot hold, such as a letter in
    /// the number of a product or a wrong check digit. The message says what is wrong with it. Nothing is drawn.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not one of the values there are, a size is below 0, or a
    /// number is not one that a page can hold. Nothing is drawn.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="showText"/> is true and NuxPdf.Fonts.dll, which holds the font of the
    /// text, is not deployed with the application. Nothing is drawn.</exception>
    public void DrawBarcode(string value, BarcodeType type, double x, double y, double width, double height, bool showText = true)
    {
        using var turn = Begin();
        GivenNumber.Place(x, "The left edge of a barcode", nameof(x));
        GivenNumber.Place(y, "The top edge of a barcode", nameof(y));
        GivenNumber.Size(width, "The width of a barcode", nameof(width));
        GivenNumber.Size(height, "The height of a barcode", nameof(height));
        var bars = new Bars(value, type, nameof(value), nameof(type));
        DrawBars(bars, x, y, width, height, showText ? new PdfFont(PdfFontFamily.BuiltInForBarcode().Regular, 1) : null);
        if (CodeSize.TooSmall(bars, width, height, showText) is { } message) _page.Document.CodeIsTooSmall(_page, message);
        if (Gs1Text.Forgotten(bars) is { } forgotten) _page.Document.CodeHasGs1AsText(_page, forgotten);
    }

    /// <summary>Draws a barcode, and its value beneath it when there is a font for that, all of it in the rectangle.</summary>
    internal void DrawBars(Bars bars, double x, double y, double width, double height, PdfFont? font)
    {
        double module = width / bars.Width, size = font is null ? 0 : bars.TextSize(module, height), tall = height - bars.TextRoom(size);
        if (Math.Round(module, 4) == 0 || Math.Round(tall, 4) == 0) return;   // too small for the numbers of a page
        AsOne(() =>
        {
            OnWhitePaper(x, y, width, height, x, y, module, tall);
            // The bars at the ends and in the middle of the number of a product reach down between its digits.
            bars.Fill(_sb, font is null ? 1 : Math.Min(height, tall + 5 * module) / tall);
            Op("Q");
            if (font is null) return 0;
            foreach (var (part, from, to) in bars.Texts)
            {
                double room = (to - from) * module, wide = font.At(size).MeasureWidth(part), share = Math.Min(1, room / wide);
                DrawString(part, font.At(size * share), PdfColor.Black, x + from * module + (room - wide * share) / 2, y + tall + 0.92 * size);
            }
            return 0;
        });
    }

    /// <summary>
    /// Draws a chart in a rectangle, given by its top-left corner, its width and its height in points: <c>page.Graphics.DrawChart(Chart.Pie("Costs", costs,
    /// c => c.Name, c => c.Amount), 72, 72, 300, 180);</c>.
    /// </summary>
    /// <remarks>
    /// <para>What has no room in it, such as a long name, is in <see cref="PdfDocument.Warnings"/> (<see cref="PdfWarningKind.ChartIncomplete"/>). The size, the alignment, the
    /// spaces and the <see cref="Chart.AltText"/> of the chart are for one in a layout document and make no difference here. Numbers and dates are in <see cref="PdfDocument.Language"/> unless
    /// <see cref="Chart.Culture"/> is set.</para>
    /// <para>Its text is read, in the order it is drawn in. For a figure with a description draw it between <see cref="BeginMarkedContent"/> and
    /// <see cref="EndMarkedContent"/>. <see cref="BlockContainer.AddBarChart{T}"/> does that by itself.</para>
    /// </remarks>
    /// <param name="chart">The chart, made with <see cref="Chart.Bar{T}"/>, <see cref="Chart.Line{T}"/>, <see cref="Chart.Pie{T}"/> or another method of <see cref="Chart"/>.</param>
    /// <param name="x">The left edge of the rectangle.</param>
    /// <param name="y">The top edge of the rectangle.</param>
    /// <param name="width">How wide the rectangle is.</param>
    /// <param name="height">How high the rectangle is.</param>
    /// <param name="font">The font of its text, or null for Arimo.</param>
    /// <exception cref="ArgumentNullException"><paramref name="chart"/> is null. Nothing is drawn.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A size is below 0, or a number is not one that a page can hold. Nothing is drawn.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="font"/> is null and NuxPdf.Fonts.dll, which holds Arimo, is not deployed with the application. Nothing is drawn.</exception>
    public void DrawChart(Chart chart, double x, double y, double width, double height, PdfFontFamily? font = null)
    {
        using var turn = Begin();
        ArgumentNullException.ThrowIfNull(chart);
        GivenNumber.Place(x, "The left edge of a chart", nameof(x));
        GivenNumber.Place(y, "The top edge of a chart", nameof(y));
        GivenNumber.Size(width, "The width of a chart", nameof(width));
        GivenNumber.Size(height, "The height of a chart", nameof(height));
        var area = new ChartArea(width, height, font ?? PdfFontFamily.Arimo, 10, PdfColor.Black, _page.Document.Language);
        Save();
        Translate(x, y);
        string? message = chart.Draw(this, area);
        Restore();
        if (message != null) _page.Document.ChartIsIncomplete(_page, message);
    }

    /// <summary>Paints a rectangle white and begins to draw in black, in units of the size of a part of a code. Ends with the next Q.</summary>
    private void OnWhitePaper(double x, double y, double width, double height, double left, double top, double across, double down)
    {
        Drawn();
        _sb.Append("q 1 g "); Num(x); Num(y); Num(width); Num(height); _sb.Append("re f 0 g ");
        Num(across); _sb.Append("0 0 "); Num(down); Num(left); Num(top); _sb.Append("cm\n");
    }

    // ---- pages ----------------------------------------------------------------------------

    /// <summary>
    /// Draws a page, of another document or of this one, stretched to a rectangle, given by its top-left corner, width
    /// and height in points: a letterhead under a letter, or two pages on a sheet. The overload without a height keeps
    /// the shape of the page.
    /// </summary>
    /// <remarks>
    /// <para>The page is drawn as a viewer shows it: turned by its <see cref="PdfPage.Rotation"/>, and only the part
    /// that its crop box leaves. It has no paper of its own, so what is beneath it shows where nothing is on it. Its
    /// text stays text, and its pictures and fonts are in the file once, as is the page itself on however many pages it
    /// is drawn. What is drawn on it afterwards does not show here: call this again for that. The call ends every
    /// <see cref="PdfGraphics"/> that is open on the page, as saving does.</para>
    /// <para>The colors, pens and fonts of what was drawn here before change nothing in it. <see cref="SetOpacity"/> fades it as a
    /// whole, as it does a picture: what is covered on the page stays covered.</para>
    /// <para>Only what is on the page is drawn. Its links, comments, stamps and form fields are not, nor its tags and
    /// their reading order. When something that can be seen is left out, a stamp or the value of a field,
    /// <see cref="PdfDocument.Warnings"/> of the document that is drawn on says so once for each document that pages
    /// come from (<see cref="PdfWarningKind.AnnotationsNotDrawn"/>). <see cref="PdfDocument.ImportPages(PdfDocument, int, int)"/> copies a page
    /// with all of them, and <see cref="PdfForm.Flatten"/> makes fields part of the page first. A page that states a
    /// unit of its own (<c>/UserUnit</c>) has the size that <see cref="PdfPage.Width"/> gives, as everywhere in NuxPdf.</para>
    /// <para>Screen readers skip it, unless it is drawn between <see cref="BeginMarkedContent"/> and
    /// <see cref="EndMarkedContent"/>: for a figure with <see cref="PdfStructureElement.AltText"/> it is one picture
    /// with that text.</para>
    /// <para>A page of a protected document has to be allowed out, and the document that is drawn on asks when it is
    /// saved how it is to be protected, both as with <see cref="PdfDocument.ImportPages(PdfDocument, int, int)"/>.</para>
    /// </remarks>
    /// <param name="page">The page to draw. It is not changed, but that a box no page can be drawn by is put right, as <see cref="PdfPage.CreateGraphics"/> does.</param>
    /// <param name="x">The left edge, in points from the left.</param>
    /// <param name="y">The top edge, in points from the top.</param>
    /// <param name="width">How wide the page is drawn.</param>
    /// <param name="height">How high the page is drawn.</param>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> is null. Nothing is drawn.</exception>
    /// <exception cref="ArgumentException"><paramref name="page"/> is the page that is drawn on.</exception>
    /// <exception cref="PdfPasswordException">The page is of a protected document that was opened without its owner password and does not allow copying: see <see cref="PdfSecurity"/>.</exception>
    /// <exception cref="PdfNotSupportedException">
    /// The content of the page cannot be unpacked, or is more than 64 MB. <see cref="PdfDocument.ImportPages(PdfDocument, int, int)"/> copies such a page as it is.
    /// </exception>
    /// <exception cref="PdfFormatException">
    /// The document of the page was opened with <see cref="PdfOpenOptions.Strict"/> and what the page needs is damaged, or
    /// something unpacks to more than its <see cref="PdfOpenOptions.MaxDecodedSize"/> allows. Without Strict, damage is
    /// added to the <see cref="PdfDocument.Warnings"/> of that document.
    /// </exception>
    /// <exception cref="InvalidOperationException">The page needs a dictionary or an array that holds itself, or a value that is inside 200 or more of them.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var letter = PdfDocument.Open("a.pdf");
    /// var paper = PdfDocument.Open("letterhead.pdf").Pages[0];
    /// foreach (var page in letter.Pages)
    /// {
    ///     using var g = page.CreateGraphics(PdfContentLayer.Under);
    ///     // As large as fits, in its own shape: a letterhead of another size is not stretched, and nothing of it is cut off.
    ///     double width = Math.Min(page.Width, paper.Width * page.Height / paper.Height);
    ///     g.DrawPage(paper, (page.Width - width) / 2, 0, width);
    /// }
    /// letter.Save("on-letterhead.pdf");
    /// </code>
    /// </example>
    public void DrawPage(PdfPage page, double x, double y, double width, double height)
    {
        using var turn = Begin();
        CheckSource(page);
        // Refused before anything of the page is copied.
        Checked(width); Checked(-height); Checked(x); Checked(y + height);
        AsOne(() =>
        {
            var (form, group) = _page.Document.FormOf(page, asOne: _changed.SeeThrough);
            string name = PdfDocument.Register(_page, "XObject", "UbP", form);
            _page.HasWhatIsOn(page, _depth);
            var (across, down) = Lengths(width, height);
            _page.NoteImagesOf(page, Math.Max(across / page.Width, down / page.Height));
            bool skipped = _openTag is null && _artifactDepth == 0 && !_foreignArtifact;
            Drawn();
            if (skipped) _sb.Append("/Artifact BMC\n");
            _sb.Append("q ");
            Num(width); _sb.Append("0 0 "); Num(-height); Num(x); Num(y + height);
            _sb.Append("cm ");
            // The page begins with the state that every page begins with. Its opacity is that of the form as a whole.
            if (_changed.Fill) _sb.Append("0 g ");
            if (_changed.Line) _sb.Append("0 G 1 w [] 0 d ");
            if (group) ClipTurned(width, height);
            _sb.Append(PdfName.Token(name)).Append(" Do Q\n");
            if (skipped) Op("EMC");
            return true;
        });
    }

    /// <summary>How long the sides of a rectangle are on the page, with the drawing turned, skewed and scaled as it is now.</summary>
    private (double Across, double Down) Lengths(double width, double height)
    {
        var on = _changed.Axes ?? new Axes(1, 0, 0, 1);
        return (Math.Abs(width) * double.Hypot(on.A, on.B), Math.Abs(height) * double.Hypot(on.C, on.D));
    }

    /// <summary>
    /// A clip around the unit square that the form of a page fills, for one that is a transparency group. The form cuts off what lies
    /// outside the page by itself (ISO 32000-1, 8.10.2), but some readers do not where such a form is turned or skewed. The clip is
    /// half a point farther out, so that it takes nothing from the edge of the page, where another may join it.
    /// </summary>
    private void ClipTurned(double width, double height)
    {
        if (_changed.Axes is not { } axes) return;
        double across = double.Hypot(axes.A, axes.B), down = double.Hypot(axes.C, axes.D), least = 1e-6 * Math.Max(across, down);
        if (Math.Abs(axes.B) <= least && Math.Abs(axes.C) <= least || Math.Abs(axes.A) <= least && Math.Abs(axes.D) <= least) return;
        double x = Math.Min(0.5 / (width * across), 1000), y = Math.Min(0.5 / (height * down), 1000);
        Num(-x); Num(-y); Num(1 + 2 * x); Num(1 + 2 * y); _sb.Append("re W n ");
    }

    /// <summary>Draws a page at the given width, keeping its shape. Returns the height used.</summary>
    /// <remarks>
    /// <see cref="DrawPage(PdfPage, double, double, double, double)"/> says what is drawn of the page and what is not, and
    /// what it throws, this throws too.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="page"/> is null. Nothing is drawn.</exception>
    /// <exception cref="ArgumentException"><paramref name="page"/> is the page that is drawn on.</exception>
    public double DrawPage(PdfPage page, double x, double y, double width)
    {
        using var turn = Begin();
        CheckSource(page);
        using var ofPage = page.Document.TakeTurn();
        // The size is that of the page as it is drawn, so a box that cannot be drawn by is put right first.
        page.CheckSize();
        double height = width * page.Height / page.Width;
        DrawPage(page, x, y, width, height);
        return height;
    }

    private void CheckSource(PdfPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (ReferenceEquals(page, _page))
            throw new ArgumentException($"A page cannot be drawn on itself. To repeat what is on it, draw it on a new page: {nameof(Page)}.{nameof(PdfPage.Document)}.{nameof(PdfDocument.AddPage)}().Graphics.{nameof(DrawPage)}(...).", nameof(page));
    }

    // ---- lifetime -------------------------------------------------------------------------

    /// <summary>
    /// Ends the drawing and puts it on the page, closing every <see cref="Save"/> and marked content still open.
    /// Drawing with this object afterwards throws <see cref="ObjectDisposedException"/>. Saving the document does
    /// this for every graphics object still open.
    /// </summary>
    /// <exception cref="InvalidOperationException">Another thread is using the document at this moment. The drawing stays open.</exception>
    public void Dispose()
    {
        // A surface that is closed has nothing to do with whoever uses the document now.
        if (_closed) return;
        using var turn = _page.Document.TakeTurn();
        if (_closed) return;
        if (_begun is not null && _sb.Equals(_begun))
        {
            _closed = true;
            _page.Closed(this);
            return;
        }
        CloseTag();
        while (_artifactDepth > 0) EndMarkedContent();
        while (!_saved.IsEmpty) Restore();
        if (_foreignArtifact) Op("EMC");
        Op("Q");
        _closed = true;
        _page.Commit(this, _layer, Encoding.Latin1.GetBytes(_sb.ToString()));
    }
}

/// <summary>Builds a path out of lines and Bezier curves.</summary>
public sealed class PdfPathBuilder
{
    private readonly PdfGraphics _graphics;
    private readonly StringBuilder _sb;
    internal PdfPathBuilder(PdfGraphics graphics, StringBuilder sb) { _graphics = graphics; _sb = sb; }

    /// <summary>The call that the builder was given to has ended: the path is drawn or taken back.</summary>
    internal bool Done;
    /// <summary>What was refused first, which the call throws again even if the callback caught it.</summary>
    internal Exception? Refused;
    // Whether the path has a point that a line or a curve can go on from.
    private bool _started;

    private PdfPathBuilder Emit(string op, params double[] v)
    {
        if (Done) throw new InvalidOperationException($"A path builder draws only while the callback of the {nameof(PdfGraphics.DrawPath)} call that gave it runs.");
        // After something was refused the path is not drawn, so what follows it is not written either.
        if (Refused is not null) return this;
        foreach (var n in v)
            if (!(Math.Abs(n) <= PdfGraphics.MaxNumber)) throw Refused = PdfGraphics.Refusal(n);
        // MoveTo and Rectangle give the path a point to go on from (ISO 32000-1, 8.5.2).
        if (op is "m" or "re") _started = true;
        else if (!_started && op is "l" or "c")
            throw Refused = new InvalidOperationException($"A path starts with {nameof(MoveTo)} (or {nameof(Rectangle)}): {nameof(LineTo)} and {nameof(CurveTo)} go on from a point, and the path has none yet. Nothing of this call was drawn.");
        foreach (var n in v) _graphics.Num(n);
        _sb.Append(op).Append(' ');
        return this;
    }
    /// <summary>
    /// Starts a new line or shape at a point, in points on the page, without drawing anything to it. Every path
    /// begins with this or with <see cref="Rectangle"/>. Returns the builder, so that calls can be chained.
    /// </summary>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var pdf = new PdfDocument();
    /// var g = pdf.AddPage().Graphics;
    /// g.DrawPath(PdfPen.Black(2), null, path => path
    ///     .MoveTo(72, 200)
    ///     .LineTo(144, 200)
    ///     .CurveTo(200, 200, 200, 100, 256, 100));
    /// pdf.Save("path.pdf");
    /// </code>
    /// </example>
    public PdfPathBuilder MoveTo(double x, double y) => Emit("m", x, y);
    /// <summary>
    /// Adds a straight line from where the path has got to, to a point, in points on the page. Returns the builder,
    /// so that calls can be chained.
    /// </summary>
    public PdfPathBuilder LineTo(double x, double y) => Emit("l", x, y);
    /// <summary>
    /// Adds a cubic Bézier curve from where the path has got to, to (<paramref name="x3"/>, <paramref name="y3"/>).
    /// It leaves in the direction of (<paramref name="x1"/>, <paramref name="y1"/>) and arrives from that of
    /// (<paramref name="x2"/>, <paramref name="y2"/>). Returns the builder, so that calls can be chained.
    /// </summary>
    public PdfPathBuilder CurveTo(double x1, double y1, double x2, double y2, double x3, double y3) => Emit("c", x1, y1, x2, y2, x3, y3);
    /// <summary>
    /// Adds a closed rectangle as a shape of its own, given by its top-left corner, width and height in points.
    /// Returns the builder, so that calls can be chained.
    /// </summary>
    public PdfPathBuilder Rectangle(double x, double y, double width, double height) => Emit("re", x, y, width, height);
    /// <summary>
    /// Closes the shape with a straight line back to where its <see cref="MoveTo"/> began it. Without it an outline
    /// stays open, while a fill is closed in any case. Returns the builder, so that calls can be chained.
    /// </summary>
    public PdfPathBuilder Close() => Emit("h");
}

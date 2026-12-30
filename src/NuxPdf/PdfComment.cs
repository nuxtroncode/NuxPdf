using System.Collections.Frozen;
using System.Runtime.InteropServices;
using NuxPdf.Layout;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>What a <see cref="PdfComment"/> looks like on its page. Later versions may have more: give a <c>switch</c> a default.</summary>
public enum PdfCommentKind
{
    /// <summary>Anything else that lies on a page of a file and is neither a link nor a form field, such as an arrow, a drawing by hand or an attached file. It can be read and removed, and not made.</summary>
    Other = 0,
    /// <summary>A small symbol. The text shows when somebody clicks on it or points at it.</summary>
    Note = 1,
    /// <summary>A passage colored as with a marker. What is beneath shows through.</summary>
    Highlight = 2,
    /// <summary>A line beneath a passage.</summary>
    Underline = 3,
    /// <summary>A line through a passage.</summary>
    StrikeOut = 4,
    /// <summary>A box with the text of the comment in it.</summary>
    TextBox = 5,
    /// <summary>The text of the comment as a stamp, such as "Approved".</summary>
    Stamp = 6,
    /// <summary>A frame around something.</summary>
    Rectangle = 7,
}

/// <summary>What was decided about a <see cref="PdfComment"/>.</summary>
public enum PdfCommentStatus
{
    /// <summary>Nothing.</summary>
    None = 0,
    /// <summary>Agreed.</summary>
    Accepted = 1,
    /// <summary>Not agreed.</summary>
    Rejected = 2,
    /// <summary>Withdrawn.</summary>
    Cancelled = 3,
    /// <summary>Done.</summary>
    Completed = 4,
}

/// <summary>A comment on a page: a note, a highlighted passage, a stamp. Viewers show it on the page, and many list all comments beside it.</summary>
/// <remarks>
/// <para>Put one on a page with <see cref="PdfPage.AddComment(PdfRect, PdfComment)"/>, and read those of a page with
/// <see cref="PdfPage.Comments"/>. A comment does not change once it is made: remove it and add another.</para>
/// <para><b>What is read from a file was written by a stranger.</b> The text and the author are given out as plain text: encode them before you
/// show them on a web page, and do not take them for orders. Scripts, links and formatted text of a comment are not given out, and never run. A viewer
/// may show the formatted text, which can say something else.</para>
/// </remarks>
/// <example>
/// <code>
/// // using NuxPdf;
/// using var pdf = PdfDocument.Open("offer.pdf");
/// var page = pdf.Pages[0];
/// var price = page.AddComment(new PdfRect(72, 140, 180, 14),
///     new PdfComment(PdfCommentKind.Highlight, "With or without tax?") { Author = "Eva Lindgren" });
/// price.Reply("With tax.", "Jon Birch");
/// pdf.Save("offer-with-comments.pdf");
/// </code>
/// </example>
public sealed class PdfComment
{
    private const int Hidden = 2, Print = 4, NoZoom = 8, NoRotate = 16;
    private const double IconSide = 20;

    private readonly PdfPage? _page;
    private readonly PdfDictionary? _dict;
    private readonly PdfObject? _ref;
    private readonly List<PdfComment> _replies = [];

    /// <summary>Makes a comment, to be put on a page with <see cref="PdfPage.AddComment(PdfRect, PdfComment)"/>.</summary>
    /// <param name="kind">What it looks like: any but <see cref="PdfCommentKind.Other"/>.</param>
    /// <param name="text">What it says. A stamp and a text box show it on the page, the others when somebody opens them. It can be empty, for a passage that is only to be marked.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not one of the values there are.</exception>
    /// <exception cref="ArgumentException"><paramref name="kind"/> is <see cref="PdfCommentKind.Other"/>.</exception>
    public PdfComment(PdfCommentKind kind, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Kind = GivenNumber.OneOf(kind, "The kind of a comment", nameof(kind));
        if (kind == PdfCommentKind.Other) throw new ArgumentException($"A comment of the kind {nameof(PdfCommentKind.Other)} can be read from a file and not made. Use another kind.", nameof(kind));
        Text = text;
    }

    // One that is on a page.
    private PdfComment(PdfCommentKind kind, string text, PdfPage page, PdfDictionary dict, PdfObject reference) =>
        (Kind, Text, _page, _dict, _ref) = (kind, text, page, dict, reference);

    /// <summary>What it looks like.</summary>
    public PdfCommentKind Kind { get; }

    /// <summary>What it says, or an empty text.</summary>
    /// <remarks>
    /// In a file of another program, a stamp or a text box can show other words on the page than these, or words where this is empty: what the page shows is
    /// a drawing of its own, which is not read. A comment that the page does not show, because it is hidden or has no size, has its text here too.
    /// </remarks>
    public string Text { get; }

    /// <summary>Who wrote it, or null. Nobody checks it.</summary>
    public string? Author { get; init; }

    /// <summary>
    /// When it was written, or last changed by a viewer. Null for the time at which it is added; in a document that is
    /// <see cref="PdfDocument.Reproducible"/> it then has none.
    /// </summary>
    public DateTimeOffset? Date { get; init; }

    /// <summary>The color of the symbol, the marker, the line or the stamp, or of the paper of a text box. Null for the usual one of its kind.</summary>
    public PdfColor? Color { get; init; }

    /// <summary>
    /// Whether it is on the paper when the page is printed. True unless you set it to false. A document that is saved as PDF/A (<see cref="PdfDocument.PdfA"/>) has to
    /// print all its comments, and saving refuses one that is not printed.
    /// </summary>
    public bool Prints { get; init; } = true;

    /// <summary>
    /// What it covers, measured on the page as it is shown, from its top left corner: one rectangle for each line of a marked passage. Empty for a comment
    /// that is not on a page.
    /// </summary>
    public IReadOnlyList<PdfRect> Areas
    {
        get
        {
            if (_page is null) return [];
            using var turn = _page.Document.TakeTurn();
            return AreasOf(_page, _dict!).AsReadOnly();
        }
    }

    /// <summary>The answers to it, with the answers to those, in the order of the file.</summary>
    public IReadOnlyList<PdfComment> Replies => _replies.AsReadOnly();

    /// <summary>What was decided about it last, by anybody.</summary>
    public PdfCommentStatus Status { get; private set; }

    // ---- making ------------------------------------------------------------------------------------------

    /// <summary>The kinds, and what ISO 32000-1, 12.5.6, calls them. All else is <see cref="PdfCommentKind.Other"/>.</summary>
    private static readonly (PdfCommentKind Kind, string Subtype, PdfColor Usual)[] Kinds =
    [
        (PdfCommentKind.Note, "Text", new(1, 0.82, 0.2)),
        (PdfCommentKind.Highlight, "Highlight", new(1, 0.93, 0.3)),
        (PdfCommentKind.Underline, "Underline", new(0.85, 0.1, 0.1)),
        (PdfCommentKind.StrikeOut, "StrikeOut", new(0.85, 0.1, 0.1)),
        (PdfCommentKind.TextBox, "FreeText", new(1, 0.98, 0.8)),
        (PdfCommentKind.Stamp, "Stamp", new(0.1, 0.5, 0.2)),
        (PdfCommentKind.Rectangle, "Square", new(0.85, 0.1, 0.1)),
    ];

    /// <summary>What else lies on pages (ISO 32000-1, table 169, and ISO 32000-2), so that a dictionary that does not say it is an annotation can be known for one.</summary>
    private static readonly FrozenSet<string> OtherSubtypes = FrozenSet.ToFrozenSet(["Line", "Polygon", "PolyLine", "Circle", "Squiggly", "Caret", "Ink", "Popup", "FileAttachment", "Sound", "Movie",
        "Screen", "PrinterMark", "TrapNet", "Watermark", "3D", "Redact", "Projection", "RichMedia"], StringComparer.Ordinal);

    /// <summary>Whether this is the name of a kind that NuxPdf makes.</summary>
    internal static bool IsMade(string? subtype) => Array.Exists(Kinds, one => one.Subtype == subtype);

    internal PdfComment AddTo(PdfPage page, List<PdfRect> areas, string given)
    {
        if (_page is not null) throw new ArgumentException("The comment is on a page already. Make another for another place.", "comment");
        RequireOnItsPage(page);
        if (areas.Count == 0) throw new ArgumentException("A comment needs a place on the page, and no area was given.", given);
        bool marks = Kind is PdfCommentKind.Highlight or PdfCommentKind.Underline or PdfCommentKind.StrikeOut;
        if (areas.Count > 1 && !marks) throw new ArgumentException(PdfWarningLog.Say($"A comment of the kind {Kind} has one area, and {areas.Count} were given."), given);
        if (Kind == PdfCommentKind.Note) areas = [new PdfRect(areas[0].X, areas[0].Y, IconSide, IconSide)];
        foreach (var area in areas)
        {
            foreach (double number in (ReadOnlySpan<double>)[area.X, area.Y, area.Right, area.Bottom]) GivenNumber.Place(number, "A number of the area of a comment", given);
            if (!(area.Width > 0 && area.Height > 0))
                throw new ArgumentOutOfRangeException(given, PdfWarningLog.Say($"The area of a comment is {area.Width} points wide and {area.Height} points high, and both have to be above 0."));
        }
        double left = areas.Min(a => a.X), top = areas.Min(a => a.Y);
        var all = new PdfRect(left, top, areas.Max(a => a.Right) - left, areas.Max(a => a.Bottom) - top);

        var (_, subtype, usual) = Array.Find(Kinds, one => one.Kind == Kind);
        var color = Color ?? usual;
        var dict = Common(page, subtype, page.AnnotationRect(all));
        dict["C"] = new PdfArray(color.R, color.G, color.B);
        switch (Kind)
        {
            case PdfCommentKind.Note:
                dict.Set("Name", "Comment");
                dict.Set("F", (long)((Prints ? Print : 0) | NoZoom | NoRotate));
                // The viewer keeps it upright and turns it about the top left corner of the rectangle as the file has it, so that is where the place given is (ISO 32000-1, 12.5.3).
                var (x, y) = page.ToPdf(all.X, all.Y);
                dict["Rect"] = new PdfArray(x, y - IconSide, x + IconSide, y);
                break;
            case PdfCommentKind.Stamp:
                string name = new([.. Text.Where(char.IsAsciiLetterOrDigit).Take(40)]);
                dict.Set("Name", name.Length > 0 ? name : "Stamp");
                break;
        }
        // Top left, top right, bottom left, bottom right, as the text runs: what programs write and read. ISO 32000 has another order in its picture.
        if (marks)
            dict["QuadPoints"] = new PdfArray(areas.SelectMany(a => new[] { (a.X, a.Y), (a.Right, a.Y), (a.X, a.Bottom), (a.Right, a.Bottom) })
                .Select(p => page.ToPdf(p.Item1, p.Item2)).SelectMany(p => new[] { p.X, p.Y }).ToArray());
        dict["AP"] = new PdfDictionary { ["N"] = Drawn(page, dict, areas, all, color, out bool cut) };
        var made = Put(page, dict);
        if (cut)
            page.Document.CutComments.Say(page.Document.Log, dict, PdfWarningLog.Say($"A {(Kind == PdfCommentKind.Stamp ? "stamp" : "text box")} on page {page.Document.NumberOf(page)}, a comment, has no room for all of its text, also with small letters, and the rest is cut off on the page. The comment holds the whole text. Give it a larger area."));
        if (Kind == PdfCommentKind.TextBox) return made;

        // The window for the text. It lies beside the page, where other programs put it too: it is no content of the page then, for which PDF/UA wants a tag and words.
        var popup = new PdfDictionary();
        popup.Set("Type", "Annot");
        popup.Set("Subtype", "Popup");
        popup["Rect"] = page.AnnotationRect(new PdfRect(page.Width + 1, all.Y, 180, 90));
        popup["Parent"] = made._ref!;
        popup.Set("F", (long)(NoZoom | NoRotate | Print));
        page.AddAnnotation((PdfRef)(dict["Popup"] = new PdfRef(popup)));
        page.CommentNamed();
        return made;
    }

    private static void RequireOnItsPage(PdfPage page)
    {
        if (!ReferenceEquals(page.Document.PageOf(page.Dict), page)) throw new InvalidOperationException("A comment cannot be added to a page that was removed from its document. Add it to a page the document has.");
    }

    /// <summary>What every kind has.</summary>
    private PdfDictionary Common(PdfPage page, string subtype, PdfArray rect)
    {
        var dict = new PdfDictionary();
        dict.Set("Type", "Annot");
        dict.Set("Subtype", subtype);
        dict["Rect"] = rect;
        dict["P"] = page.Ref;
        dict.Set("F", Prints ? (long)Print : 0);
        dict.SetText("Contents", Text);
        dict.SetText("T", Author);
        if ((Date ?? (page.Document.Reproducible ? null : DateTimeOffset.Now)) is { } date)
        {
            var when = new PdfString(System.Text.Encoding.ASCII.GetBytes(PdfDocumentInfo.FormatDate(date)!));
            dict["M"] = when;
            dict["CreationDate"] = when;
        }
        dict.SetText("NM", page.NextCommentName());
        return dict;
    }

    private PdfComment Put(PdfPage page, PdfDictionary dict)
    {
        var made = new PdfRef(dict);
        page.AddAnnotation(made);
        page.CommentNamed();
        // As with a form field: what draws on a page need not use tags, and a document that is to be PDF/UA has one for each comment.
        var doc = page.Document;
        var tags = doc.PdfUA != PdfUALevel.None && !doc.HasForeignStructure ? doc.Structure : doc.OwnStructure;
        tags?.Root.AddChild("Annot").AddAnnotation(page, made);
        return new PdfComment(Kind, Text, page, dict, made) { Author = Author, Date = PdfDocumentInfo.ParseDate(dict.GetText("M")), Color = Color, Prints = Prints };
    }

    /// <summary>The drawing of the comment, as a form of its own: every viewer then shows the same.</summary>
    private PdfRef Drawn(PdfPage page, PdfDictionary dict, List<PdfRect> areas, PdfRect all, PdfColor color, out bool cut)
    {
        var (w, h) = (all.Width, all.Height);
        var own = new PdfDictionary { ["MediaBox"] = new PdfArray(0, 0, w, h), ["Resources"] = new PdfDictionary() };
        own.Set("Type", "Page");
        var sheet = new PdfPage(page.Document, new PdfRef(own), own, loaded: false) { DrawnFor = page };
        cut = false;
        using (var g = sheet.CreateGraphics())
        {
            var ink = PdfColor.FromGray(0.15);
            switch (Kind)
            {
                case PdfCommentKind.Note:
                    g.DrawRoundedRectangle(new PdfPen(ink, 1), color, 1, 1, 18, 13.5, 3);
                    g.DrawPolygon(null, color, (5, 13.5), (11, 13.5), (5.5, 18.5));
                    g.DrawLine(new PdfPen(ink, 1), 5, 14.5, 5.5, 18.5);
                    g.DrawLine(new PdfPen(ink, 1), 5.5, 18.5, 10.5, 14.5);
                    foreach (double y in (ReadOnlySpan<double>)[5, 7.75, 10.5]) g.DrawLine(new PdfPen(ink, 0.9), 4.5, y, y > 10 ? 11.5 : 15.5, y);
                    break;
                case PdfCommentKind.Rectangle:
                    g.DrawRectangle(new PdfPen(color, 1.5), null, 1.25, 1.25, Math.Max(0.1, w - 2.5), Math.Max(0.1, h - 2.5));
                    break;
                case PdfCommentKind.TextBox:
                    g.DrawRectangle(new PdfPen(ink, 0.75), color, 1, 1, Math.Max(0.1, w - 2), Math.Max(0.1, h - 2));
                    double letters = 10;
                    var side = PdfGraphics.DirectionOf(Text) == 1 ? TextAlignment.Right : TextAlignment.Left;
                    cut = Write(g, PdfFontFamily.Arimo.Regular, ref letters, PdfColor.Black, new PdfRect(5, 4, w - 10, h - 8), side, VerticalAlignment.Top);
                    SayHowItLooks(dict, letters, side);
                    break;
                case PdfCommentKind.Stamp:
                    double line = Math.Clamp(h * 0.06, 1, 3);
                    g.DrawRoundedRectangle(new PdfPen(color, line), null, line / 2 + 0.5, line / 2 + 0.5, Math.Max(0.1, w - line - 1), Math.Max(0.1, h - line - 1), Math.Min(6, h / 4));
                    var bold = PdfFontFamily.Arimo.Bold;
                    // One line that fills the stamp, and several where that would be too small to read.
                    double size = Math.Min(h * 0.55, 10 * (w - 4 * line) / Math.Max(1, g.MeasureString(Text, new PdfFont(bold, 10)).Width));
                    if (Text.AsSpan().ContainsAny('\r', '\n') || size < Math.Min(SmallestText, h * 0.55)) size = Math.Clamp(h * 0.55, 1, 24);
                    cut = Write(g, bold, ref size, color, new PdfRect(2 * line, line, w - 4 * line, h - 2 * line), TextAlignment.Center, VerticalAlignment.Center);
                    break;
                default:
                    if (Kind == PdfCommentKind.Highlight)
                    {
                        // The letters stay black beneath the marker.
                        var state = new PdfDictionary();
                        state.Set("Type", "ExtGState");
                        state.Set("BM", "Multiply");
                        g.Raw(new System.Text.StringBuilder(PdfName.Token(PdfDocument.Register(sheet, "ExtGState", "GS", new PdfRef(state)))).Append(" gs "));
                    }
                    foreach (var a in areas)
                    {
                        var (x, y) = (a.X - all.X, a.Y - all.Y);
                        double thick = Math.Clamp(a.Height * 0.08, 1, 2.5);
                        if (Kind == PdfCommentKind.Highlight) g.DrawRectangle(null, color, x, y, a.Width, a.Height);
                        else g.DrawRectangle(null, color, x, y + (Kind == PdfCommentKind.Underline ? a.Height - thick - 0.5 : a.Height * 0.55 - thick / 2), a.Width, thick);
                    }
                    break;
            }
        }
        page.HasWhatIsOn(sheet);
        // What was drawn is one stream, and nothing else has it: it becomes the form.
        var content = (PdfStream)sheet.Streams().Items[0].Resolve();
        var form = content.Dictionary;
        form.Set("Type", "XObject");
        form.Set("Subtype", "Form");
        form["BBox"] = new PdfArray(0, 0, w, h);
        // A note is not turned with its page: the viewer keeps it upright.
        if (Kind != PdfCommentKind.Note && page.Rotation != 0)
            form["Matrix"] = page.Rotation switch { 90 => new PdfArray(0, 1, -1, 0, h, 0), 180 => new PdfArray(-1, 0, 0, -1, w, h), _ => new PdfArray(0, -1, 1, 0, 0, w) };
        form["Resources"] = own["Resources"];
        return new PdfRef(content);
    }

    // The smallest letters that a text is made to fit its area with.
    private const double SmallestText = 6;

    /// <summary>
    /// What a text box says of its look beside the drawing (ISO 32000-1, table 174, and 12.7.3.4), for a viewer that draws it anew. Adobe Reader takes the
    /// words for that from the drawing where they are not here, and then reports an error in the font of the drawing.
    /// </summary>
    private void SayHowItLooks(PdfDictionary dict, double size, TextAlignment side)
    {
        bool right = side == TextAlignment.Right;
        dict["DA"] = new PdfString(System.Text.Encoding.ASCII.GetBytes(FormattableString.Invariant($"0 0 0 rg /Helv {size:0.##} Tf")));
        if (right) dict.Set("Q", 2);
        if (Text.Length == 0) return;
        // The fonts are a wish with a way out: the viewer takes the first that it has.
        const string Fonts = "Arimo,Arial,sans-serif";
        string at = right ? "right" : "left";
        dict.SetText("DS", FormattableString.Invariant($"font: {size:0.##}pt {Fonts}; text-align:{at}; color:#000000"));
        string style = FormattableString.Invariant($"font-size:{size:0.##}pt;text-align:{at};color:#000000;font-weight:normal;font-style:normal;font-family:{Fonts};font-stretch:normal");
        string start = $"<p dir=\"{(right ? "rtl" : "ltr")}\"><span style=\"{style}\">";
        const string End = "</span></p>";
        var rich = new System.Text.StringBuilder("<?xml version=\"1.0\"?><body xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:xfa=\"http://www.xfa.org/schema/xfa-data/1.0/\" xfa:APIVersion=\"Acrobat:11.0.0\" xfa:spec=\"2.0.2\" style=\"")
            .Append(style).Append("\">").Append(start);
        for (int i = 0; i < Text.Length; i++)
        {
            char c = Text[i];
            if (c == '\r' && i + 1 < Text.Length && Text[i + 1] == '\n') continue;
            // Lines end where they do in the drawing.
            if (c is '\r' or '\n' or '\u2028' or '\u2029') rich.Append(End).Append(start);
            else if (c == '&') rich.Append("&amp;");
            else if (c == '<') rich.Append("&lt;");
            else if (c == '>') rich.Append("&gt;");
            else if (c == '"') rich.Append("&quot;");
            else if (char.IsHighSurrogate(c) && i + 1 < Text.Length && char.IsLowSurrogate(Text[i + 1])) rich.Append(c).Append(Text[++i]);
            // XML has no place for these, not even escaped.
            else if (char.IsSurrogate(c) || c is '\uFFFE' or '\uFFFF') rich.Append('\uFFFD');
            else rich.Append(c < ' ' && c != '\t' ? ' ' : c);
        }
        var said = PdfString.FromText(rich.Append(End).Append("</body>").ToString());
        // PDF/A has no longer strings, and the text can stand in a stream as well.
        dict["RC"] = said.Bytes.Length <= PdfDocument.LongestString ? said : new PdfRef(PdfStream.Create(said.Bytes));
    }

    /// <summary>Writes the text into its area, with smaller letters where it has no room. Whether some of it is cut off all the same.</summary>
    private bool Write(PdfGraphics g, PdfFontFace face, ref double size, PdfColor color, PdfRect room, TextAlignment alignment, VerticalAlignment vertical)
    {
        if (Text.Length == 0) return false;
        if (room.Width < 1 || room.Height < 1) return true;
        bool Fits(double at) => LayoutEngine.LayoutParagraph(new Paragraph(Text) { Alignment = alignment, SpaceAfter = 0 }, room.Width, new LayoutContext(),
            new ResolvedStyle(PdfFontFamily.Of(new PdfFont(face, at)), at, color, false, false, false)).Sum(line => line.TopSpace + line.Height) is var high && high <= room.Height + 0.01;
        bool fits = Fits(size);
        while (!fits && size > SmallestText) fits = Fits(size = Math.Max(SmallestText, size > 20 ? size * 0.9 : size - 1));
        g.DrawText(Text, new PdfFont(face, size), color, room, alignment, fits ? vertical : VerticalAlignment.Top);
        return !fits;
    }

    /// <summary>Answers this comment, says what was decided about it, or both.</summary>
    /// <param name="text">What the answer says. Empty for a <paramref name="status"/> alone.</param>
    /// <param name="author">Who answers, or null.</param>
    /// <param name="status">What was decided about the comment, or <see cref="PdfCommentStatus.None"/> to leave that as it is.</param>
    /// <returns>
    /// The answer as it is on the page, to answer or remove it. For a <paramref name="status"/> alone, what was decided, which is not in <see cref="Replies"/>.
    /// Removing one leaves the lists that were read before as they are: <see cref="PdfPage.Comments"/> reads them anew. An answer with a text and a status is two entries
    /// in the file, and to remove the answer leaves the status.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="ArgumentException">Both the text and the status say nothing.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="status"/> is not one of the values there are.</exception>
    /// <exception cref="InvalidOperationException">The comment is not on a page: it was not added, or it was removed.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// using var pdf = PdfDocument.Open("offer-with-comments.pdf");
    /// foreach (var comment in pdf.Pages[0].Comments)
    ///     if (comment.Replies.Count == 0) comment.Reply("Thank you, we changed it.", "Jon Birch", PdfCommentStatus.Accepted);
    /// pdf.Save("offer-answered.pdf");
    /// </code>
    /// </example>
    public PdfComment Reply(string text, string? author = null, PdfCommentStatus status = PdfCommentStatus.None)
    {
        ArgumentNullException.ThrowIfNull(text);
        GivenNumber.OneOf(status, "The status of a comment", nameof(status));
        if (text.Length == 0 && status == PdfCommentStatus.None) throw new ArgumentException("An answer needs a text or a status, and it has neither.", nameof(text));
        if (_page is null) throw new InvalidOperationException($"Only a comment that is on a page can be answered. Answer the one that {nameof(PdfPage)}.{nameof(PdfPage.AddComment)} returns.");
        using var turn = _page.Document.TakeTurn();
        _ = _page.Dict;   // an answer can have gone with what it answers
        if (_page.IsLeaving(_dict!)) throw new InvalidOperationException("The comment was removed, and cannot be answered.");
        RequireOnItsPage(_page);
        PdfComment? answer = null;
        if (text.Length > 0) _replies.Add(answer = Answer(text, author, null));
        if (status == PdfCommentStatus.None) return answer!;
        // Viewers show the words where they do not know the entries.
        var decision = Answer(author is null ? status.ToString() : $"{status} by {author}", author, status);
        Status = status;
        return answer ?? decision;
    }

    private PdfComment Answer(string says, string? author, PdfCommentStatus? decided)
    {
        // Without a size, at the corner of what it answers: with one, some viewers show the answer in place of the comment.
        var at = _dict!.GetArray("Rect");
        var (x, y) = at is { Count: 4 } ? (at.Number(0), at.Number(3)) : (0, 0);
        var answer = new PdfComment(PdfCommentKind.Note, says) { Author = author };
        var dict = answer.Common(_page!, "Text", new PdfArray(x, y, x, y));
        dict["IRT"] = _ref!;
        if (decided is null) dict.Set("RT", "R");
        else { dict.SetText("StateModel", "Review"); dict.SetText("State", decided.ToString()); }
        // It is in the list of the viewer and not on the page. PDF/A and PDF/UA want a drawing all the same: an empty one.
        dict.Set("F", (long)(Print | NoZoom | NoRotate));
        var nothing = new PdfDictionary { ["BBox"] = new PdfArray(0, 0, IconSide, IconSide), ["Resources"] = new PdfDictionary() };
        nothing.Set("Type", "XObject");
        nothing.Set("Subtype", "Form");
        dict["AP"] = new PdfDictionary { ["N"] = new PdfRef(PdfStream.Create([], compress: false, dict: nothing)) };
        return answer.Put(_page!, dict);
    }

    /// <summary>
    /// Takes the comment off its page, with the answers to it and what a viewer has made one comment with it. Nothing of them is in the file
    /// that is saved next. What a comment only marked stays, such as the words beneath a highlight. A second call does nothing.
    /// </summary>
    /// <exception cref="InvalidOperationException">The comment was never on a page.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// using var pdf = PdfDocument.Open("offer-with-comments.pdf");
    /// foreach (var page in pdf.Pages)
    ///     foreach (var comment in page.Comments) comment.Remove();
    /// pdf.Save("offer-without-comments.pdf");
    /// </code>
    /// </example>
    public void Remove()
    {
        if (_page is null) throw new InvalidOperationException($"The comment is not on a page. Remove the one that {nameof(PdfPage)}.{nameof(PdfPage.AddComment)} returned.");
        using var turn = _page.Document.TakeTurn();
        if (_page.IsLeaving(_dict!)) return;
        _page.Document.Touch();
        _page.Document.CutComments.Say(_page.Document.Log, _dict!, null);
        _page.Leave(_dict!);
    }

    /// <summary>
    /// The list of annotations of a page without those that leave it: with their answers, the answers to these, their windows, and what is
    /// grouped with them. All that leave are taken out in one go, so that many take a time that grows with their number alone.
    /// </summary>
    internal static List<PdfObject> Without(PdfDocument doc, List<PdfObject> annotations, HashSet<PdfObject> leaving)
    {
        // By what each leads to, so that a long chain is gone through once.
        var led = new Dictionary<PdfObject, List<PdfDictionary>>(ReferenceEqualityComparer.Instance);
        var listed = annotations.ConvertAll(item => item.Resolve());
        foreach (var item in listed)
        {
            if (item is not PdfDictionary d) continue;
            if (d.Get("IRT") is PdfDictionary answered) Lead(answered, d);
            if (d.GetName("Subtype") == "Popup" && d.Get("Parent") is PdfDictionary parent) Lead(parent, d);
        }
        var here = new HashSet<PdfObject>(listed, ReferenceEqualityComparer.Instance);
        void Lead(PdfObject to, PdfDictionary d) => (CollectionsMarshal.GetValueRefOrAddDefault(led, to, out _) ??= []).Add(d);

        var open = new Stack<PdfObject>(leaving);
        while (open.TryPop(out var next))
        {
            foreach (var d in led.GetValueOrDefault(next) ?? []) if (IsAComment(doc, d) && leaving.Add(d)) open.Push(d);
            if (next is PdfDictionary one && one.Get("Popup") is PdfDictionary window && window.GetName("Subtype") == "Popup" && IsAComment(doc, window) && leaving.Add(window)) open.Push(window);
            // A window shows the words of what it belongs to. Where no page lists that, they are of this comment alone.
            if (next is PdfDictionary shows && shows.GetName("Subtype") == "Popup" && shows.Get("Parent") is PdfDictionary behind && !here.Contains(behind) && IsAComment(doc, behind) && leaving.Add(behind)) open.Push(behind);
        }
        var left = new List<PdfObject>();
        for (int i = 0; i < listed.Count; i++) if (!leaving.Contains(listed[i])) left.Add(annotations[i]);
        // A file made to do harm can list something the document needs, such as its form, its tags or a font. Asked before one is emptied, as this
        // may read the file, and a file opened strict can be refused there.
        var needed = leaving.Where(doc.NeedsWithoutComments).ToList();
        foreach (var d in needed.Cast<PdfDictionary>())
        {
            // It is no comment, whatever it says: only what makes it look like one goes.
            foreach (string key in (string[])["Contents", "Subj", "RC", "DS"]) if (d.Get(key) is PdfString or PdfStream) d.Remove(key);
            if (!NeededObjects.IsAField(d)) d.Remove("T");
            if (d.GetDict("AP")?.ContainsKey("N") == true) d.Remove("AP");
        }
        foreach (var gone in leaving.Except(needed, ReferenceEqualityComparer.Instance))
        {
            var d = (PdfDictionary)gone!;
            // Emptied as well, for something else in the file can lead to it. The number by which its tag is found is still needed: see RemovedPages.
            var number = d["StructParent"];
            d.Entries.Clear();
            if (number is not null) d["StructParent"] = number;
            doc.CommentRemoved(d);
        }
        return left;
    }

    // ---- reading -----------------------------------------------------------------------------------------

    /// <summary>
    /// Whether what a page lists is a comment, or the window of one. A damaged file can list anything there: a font has a subtype too. Viewers care little for the
    /// type, so what has the subtype and the place of a comment is one, whatever type it gives. All else that is listed is one too, for it can hold a text, but for
    /// links, fields, pages, the catalog, and what the document needs.
    /// </summary>
    private static bool IsAComment(PdfDocument doc, PdfDictionary d)
    {
        string? subtype = d.GetName("Subtype");
        if (subtype is "Link" or "Widget" || ReferenceEquals(d, doc.CatalogAsItIs) || doc.IsOrWasPage(d) || subtype is null && IsPlaceOfAField(d)) return false;
        string? type = d.GetName("Type");
        bool known = subtype is not null && (IsMade(subtype) || OtherSubtypes.Contains(subtype));
        return type == "Annot" || known && (type is null || d.Get("Rect") is PdfArray) || !doc.NeedsWithoutComments(d);
    }

    // The place of a field that does not say it is one. The kind of the field can stand with a field it is part of.
    private static bool IsPlaceOfAField(PdfDictionary d)
    {
        var (at, steps) = (d, 0);
        for (; at is not null && steps < 32 && at.GetName("Subtype") is null or "Widget"; at = at.Get("Parent") as PdfDictionary, steps++) if (at!.ContainsKey("FT") && NeededObjects.IsSurelyAField(at)) return true;
        return false;
    }

    internal static List<PdfComment> On(PdfPage page)
    {
        page.Document.CountAnnotations();
        var found = new Dictionary<PdfDictionary, PdfComment>(ReferenceEqualityComparer.Instance);
        var order = new List<PdfDictionary>();
        // Not page.Dictionary, which counts as a change of the document: whoever only reads changes nothing.
        var listed = (page.Dict.GetArray("Annots")?.Items ?? []).Select(item => (Item: item, Dict: item.Resolve() as PdfDictionary)).Where(one => one.Dict is { } d && IsAComment(page.Document, d)).ToList();
        var others = listed.Where(one => one.Dict!.GetName("Subtype") != "Popup").Select(one => one.Dict!).ToHashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        foreach (var (item, dict) in listed)
        {
            var d = dict!;
            // The window of a comment on the page is part of it. Any other is a thing of its own, and can hold text or lead to some.
            if (d.GetName("Subtype") == "Popup" && d.Get("Parent") is PdfDictionary shown && others.Contains(shown)) continue;
            if (found.TryAdd(d, Read(page, d, item))) order.Add(d);
        }

        PdfDictionary? Answered(PdfDictionary d) => d.GetName("RT") != "Group" && d.Get("IRT") is PdfDictionary to && found.ContainsKey(to) ? to : null;
        static bool Decides(PdfDictionary d) => d.ContainsKey("State") || d.ContainsKey("StateModel");
        var top = new List<PdfComment>();
        var (roots, decided) = (new Dictionary<PdfDictionary, PdfDictionary>(ReferenceEqualityComparer.Instance), new Dictionary<PdfDictionary, PdfDictionary>(ReferenceEqualityComparer.Instance));
        // Where a chain of answers leads to, so that a long one is gone through once. A circle leads to where it was entered.
        PdfDictionary End(PdfDictionary from, Dictionary<PdfDictionary, PdfDictionary> known, bool overDecisions)
        {
            var way = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
            var at = from;
            while (way.Add(at) && !known.ContainsKey(at) && (!overDecisions || Decides(at)) && Answered(at) is { } to) at = to;
            var end = known.GetValueOrDefault(at) ?? at;
            foreach (var one in way) known[one] = end;
            return end;
        }
        foreach (var d in order)
        {
            var root = End(d, roots, overDecisions: false);
            if (ReferenceEquals(root, d)) top.Add(found[d]);
            else if (!Decides(d)) found[root]._replies.Add(found[d]);
            // A decision is about what it answers. The next one of the same person answers the one before. "Marked" is another model: a tick in the list of a viewer.
            else if (d.GetText("StateModel") is null or "Review")
                found[End(d, decided, overDecisions: true)].Status = d.GetText("State") is { } state && Array.Find(Enum.GetNames<PdfCommentStatus>(), name => name == state) is { } known ? Enum.Parse<PdfCommentStatus>(known) : PdfCommentStatus.None;
        }
        return top;
    }

    private static PdfComment Read(PdfPage page, PdfDictionary d, PdfObject item)
    {
        // A viewer shows in a window the words of what it belongs to.
        var behind = d.GetName("Subtype") == "Popup" && d.Get("Parent") is PdfDictionary parent && IsAComment(page.Document, parent) ? parent : null;
        return new(Array.Find(Kinds, one => one.Subtype == d.GetName("Subtype")).Kind, d.GetText("Contents") ?? behind?.GetText("Contents") ?? "", page, d, item is PdfRef ? item : d)
        {
            Author = d.GetText("T") ?? behind?.GetText("T"),
            Date = PdfDocumentInfo.ParseDate(d.GetText("M") ?? d.GetText("CreationDate")),
            Color = d.GetArray("C") is { Count: 3 } c ? new PdfColor(Part(c, 0), Part(c, 1), Part(c, 2)) : null,
            Prints = (d.GetInt("F") & (Print | Hidden)) == Print,
        };
    }

    private static double Part(PdfArray c, int i) => c.Number(i) is var part && part >= 0 ? Math.Min(part, 1) : 0;

    private static List<PdfRect> AreasOf(PdfPage page, PdfDictionary d)
    {
        var areas = new List<PdfRect>();
        var m = page.DisplayMatrix;   // first: it asks the page, which takes a removed comment out
        if (d.GetArray("QuadPoints") is { Count: >= 8 } quads)
            for (int i = 0; i + 8 <= quads.Count; i += 8) areas.Add(Around(quads, i, 4));
        else if (d.GetArray("Rect") is { Count: 4 } r)
        {
            var area = Around(r, 0, 2);
            // What is not turned with its page stands upright, with the corner that is the top left one of the file where it is.
            if ((d.GetInt("F") & NoRotate) != 0)
                area = page.Rotation switch
                {
                    90 => new PdfRect(area.Right, area.Y, area.Height, area.Width),
                    180 => new PdfRect(area.Right, area.Bottom, area.Width, area.Height),
                    270 => new PdfRect(area.X, area.Bottom, area.Height, area.Width),
                    _ => area,
                };
            areas.Add(area);
        }
        return areas;

        PdfRect Around(PdfArray a, int from, int points)
        {
            double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue;
            for (int p = 0; p < points; p++)
            {
                double x = a.Number(from + 2 * p) - m[4], y = a.Number(from + 2 * p + 1) - m[5];
                // The matrix turns by a quarter and mirrors: its own inverse the other way round.
                var (u, v) = (m[0] * x + m[1] * y, m[2] * x + m[3] * y);
                (x1, y1, x2, y2) = (Math.Min(x1, u), Math.Min(y1, v), Math.Max(x2, u), Math.Max(y2, v));
            }
            return new PdfRect(x1, y1, x2 - x1, y2 - y1);
        }
    }
}

public sealed partial class PdfPage
{
    private readonly PdfDictionary _dict;
    // The comments that were removed and are still in the list, and those that are out of it.
    private HashSet<PdfObject>? _leaving, _left;
    // The names of the annotations in the list, as long as it is the one they were read from.
    private (PdfArray? List, int Count, HashSet<string> Names, int Next) _commentNames = (null, 0, [], 1);
    private (IReadOnlyList<PdfComment> List, long Touches)? _comments;

    /// <summary>
    /// The comments on the page, in the order of the file, and whatever else lies on it that is neither a link nor a form field:
    /// <see cref="PdfCommentKind.Other"/>. Answers are not listed apart: see <see cref="PdfComment.Replies"/>. Reading them changes nothing.
    /// </summary>
    /// <remarks>What they say was written by a stranger where the file is one: see <see cref="PdfComment"/>.</remarks>
    /// <exception cref="PdfFormatException">The pages of a file made to do harm list far more than it can hold, or the file is damaged and was opened with <see cref="PdfOpenOptions.Strict"/>.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// using var pdf = PdfDocument.Open("offer-with-comments.pdf");
    /// foreach (var page in pdf.Pages)
    ///     foreach (var comment in page.Comments) Console.WriteLine($"{comment.Author}: {comment.Text} ({comment.Status})");
    /// </code>
    /// </example>
    public IReadOnlyList<PdfComment> Comments
    {
        get
        {
            using var turn = Document.TakeTurn();
            // Read again only where something can have changed, as a program may ask for them one by one.
            if (_comments is { } read && read.Touches == Document.Touches && !Document.HandedOut) return read.List;
            var list = PdfComment.On(this).AsReadOnly();
            _comments = (list, Document.Touches);
            return list;
        }
    }

    /// <summary>Puts a comment on the page.</summary>
    /// <param name="area">What it covers, measured on the page as it is shown, from its top left corner. A <see cref="PdfCommentKind.Note"/> is a symbol of 20 by 20 points at the top left of it, and needs no size.</param>
    /// <param name="comment">The comment.</param>
    /// <returns>The comment as it is on the page, to answer or remove it.</returns>
    /// <remarks>
    /// The text of a stamp or a text box is made smaller, down to 6 points, where it has no room. What is cut off all the same is told of in <see cref="PdfDocument.Warnings"/>
    /// (<see cref="PdfWarningKind.CommentTextCut"/>).
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="comment"/> is null.</exception>
    /// <exception cref="ArgumentException">The comment is on a page already.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The area has no width or height, or a number that a page cannot hold.</exception>
    /// <exception cref="InvalidOperationException">The page was removed from its document.</exception>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// using var pdf = PdfDocument.Open("offer.pdf");
    /// pdf.Pages[0].AddComment(new PdfRect(380, 60, 150, 44), new PdfComment(PdfCommentKind.Stamp, "Approved") { Author = "Jon Birch" });
    /// pdf.Save("offer-approved.pdf");
    /// </code>
    /// </example>
    public PdfComment AddComment(PdfRect area, PdfComment comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        using var turn = Document.TakeTurn();
        return comment.AddTo(this, [area], nameof(area));
    }

    /// <summary>Puts a comment on the page that marks a passage of several lines.</summary>
    /// <param name="areas">One rectangle for each line, from the top of its letters to their bottom.</param>
    /// <param name="comment">The comment: a <see cref="PdfCommentKind.Highlight"/>, <see cref="PdfCommentKind.Underline"/> or <see cref="PdfCommentKind.StrikeOut"/>. Another kind takes one area only.</param>
    /// <returns>The comment as it is on the page, to answer or remove it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="areas"/> or <paramref name="comment"/> is null.</exception>
    /// <exception cref="ArgumentException">There is no area, or there are several for a kind that takes one, or the comment is on a page already.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An area has no width or height, or a number that a page cannot hold.</exception>
    /// <exception cref="InvalidOperationException">The page was removed from its document.</exception>
    public PdfComment AddComment(IEnumerable<PdfRect> areas, PdfComment comment)
    {
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(comment);
        // The program's own code can run here, and asks for what it likes.
        var each = areas.ToList();
        using var turn = Document.TakeTurn();
        return comment.AddTo(this, each, nameof(areas));
    }

    /// <summary>A name that nothing in the list of annotations has.</summary>
    internal string NextCommentName()
    {
        var annotations = Dict.GetArray("Annots");
        if (!ReferenceEquals(annotations, _commentNames.List) || annotations?.Count != _commentNames.Count)
            _commentNames = (annotations, annotations?.Count ?? 0, [.. (annotations?.Items ?? []).Select(item => (item.Resolve() as PdfDictionary)?.GetText("NM")).OfType<string>()], 1);
        string name;
        do name = FormattableString.Invariant($"comment-{_commentNames.Next++}"); while (!_commentNames.Names.Add(name));
        return name;
    }

    /// <summary>The list of annotations is still the one whose names are known, with one more.</summary>
    internal void CommentNamed() => (_commentNames.List, _commentNames.Count) = (Dict.GetArray("Annots"), Dict.GetArray("Annots")!.Count);

    /// <summary>Whether a comment was removed from the page.</summary>
    internal bool IsLeaving(PdfDictionary comment) => _leaving?.Contains(comment) == true || _left?.Contains(comment) == true;

    /// <summary>Takes a comment out of the list of annotations when somebody next asks for the dictionary of the page: many go at once then.</summary>
    internal void Leave(PdfDictionary comment)
    {
        (_leaving ??= new(ReferenceEqualityComparer.Instance)).Add(comment);
        Document.CommentLeaves();
    }

    private PdfDictionary SettledDict
    {
        get
        {
            if (_leaving is not { } leaving) return _dict;
            _leaving = null;
            // A list of its own: pages of a file can have one together.
            if (_dict.GetArray("Annots") is { } annotations)
            {
                List<PdfObject> left;
                try { left = PdfComment.Without(Document, annotations.Items, leaving); }
                // A file opened strict that is refused here is not saved with the comments in it.
                catch { _leaving = leaving; throw; }
                if (left.Count > 0) _dict["Annots"] = _ownAnnotations = new PdfArray(left); else _dict.Remove("Annots");
            }
            (_left ??= new(ReferenceEqualityComparer.Instance)).UnionWith(leaving);
            return _dict;
        }
    }

    /// <summary>Takes removed comments out of the list of annotations of a page that had them together with another.</summary>
    internal void Lose(HashSet<PdfDictionary> removed)
    {
        if (Dict.GetArray("Annots") is not { } annotations || !annotations.Items.Exists(IsRemoved)) return;
        var left = annotations.Items.Where(item => !IsRemoved(item)).ToList();
        if (left.Count > 0) _dict["Annots"] = _ownAnnotations = new PdfArray(left); else _dict.Remove("Annots");
        bool IsRemoved(PdfObject item) => item.Resolve() is PdfDictionary d && removed.Contains(d);
    }
}

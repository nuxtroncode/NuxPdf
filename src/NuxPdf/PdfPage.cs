using System.Diagnostics.CodeAnalysis;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>A page of a <see cref="PdfDocument"/>.</summary>
public sealed partial class PdfPage
{
    private readonly List<PdfGraphics> _open = new();
    private PdfGraphics? _default;
    private bool _needsIsolation;
    internal Dictionary<PdfRef, string> ResourceNames { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The resources registered on the page, in order: the dictionary each is in, its name there and whether the name
    /// was put there. A drawing call that is refused takes back what it registered, so that a font or a picture it
    /// did not draw is not saved with the page.
    /// </summary>
    internal List<(PdfDictionary Category, string Name, PdfRef Object, bool Added)> Registered { get; } = new();

    /// <summary>Takes back the resources registered after the first <paramref name="count"/>.</summary>
    internal void TakeBackResources(int count)
    {
        for (int i = Registered.Count - 1; i >= count; i--)
        {
            var (category, name, obj, added) = Registered[i];
            ResourceNames.Remove(obj);
            if (added) Document.TakeBack(category, name, obj);
        }
        Registered.RemoveRange(count, Registered.Count - count);
    }

    internal PdfPage(PdfDocument document, PdfRef pageRef, PdfDictionary dict, bool loaded)
    {
        Document = document;
        RefAsItIs = pageRef;
        _dict = dict;
        _needsIsolation = loaded;
        _contentUnchecked = loaded;
        _sizeUnchecked = loaded;
        _ofAFile = loaded;
    }

    // Whether the page was opened or imported, and not made here.
    private readonly bool _ofAFile;
    // Whether something was drawn on it here, or a surface to draw on it was handed out.
    private bool _drawnOn;

    // For a page that came from a file: whether it is of a size that can be drawn on has not been looked at yet.
    private bool _sizeUnchecked;
    // For a copy of a page of a file that was opened in strict mode: the warnings of that file, which refuse.
    private PdfWarningLog? _refuses;

    /// <summary>
    /// For the copy of a page in another document: its size is looked at as that of the page it was copied from
    /// would be. What a file in strict mode gave is refused for the copy too, and what a program set is its own.
    /// </summary>
    internal void SizeAsOf(PdfPage from)
    {
        _sizeUnchecked = from._sizeUnchecked;
        _refuses = from._refuses ?? (from.Document.Log.Strict ? from.Document.Log : null);
    }

    /// <summary>
    /// Sees to it that a page of a file can be drawn on, once, before the first drawing surface for it is made.
    /// What is drawn is written in numbers that page content may hold (<see cref="PdfGraphics.MaxNumber"/>), and
    /// a file can give a page a box with a corner beyond that, or one wider or higher than that. Such a sheet
    /// (<c>/MediaBox</c>) is cut to what lies within reach, or replaced where nothing of it does, and of such a
    /// shown part (<c>/CropBox</c>) what lies on the sheet is kept. That is reported, and in strict mode thrown.
    /// </summary>
    /// <remarks>
    /// Not when the file is opened: a page that is only saved or copied into another document keeps the boxes the
    /// file gave it, and is shown as it was. The format allows such a box, so strict mode does not refuse the file
    /// for it; it refuses the drawing, which cannot be done on the page as it is.
    /// </remarks>
    internal void CheckSize()
    {
        if (!_sizeUnchecked) return;
        const string Beyond = "has a corner beyond 2,147,483,647 either way, or is wider or higher than that, and what is drawn on a page cannot hold such a number";
        static string Written(PdfArray box) => PdfWarningLog.Say($"[{PdfNumber.Format(box.Number(0))} {PdfNumber.Format(box.Number(1))} {PdfNumber.Format(box.Number(2))} {PdfNumber.Format(box.Number(3))}]");
        static PdfArray? Part(PdfArray box, double left, double bottom, double right, double top)
        {
            left = Math.Max(left, Math.Min(box.Number(0), box.Number(2)));
            right = Math.Min(right, Math.Max(box.Number(0), box.Number(2)));
            bottom = Math.Max(bottom, Math.Min(box.Number(1), box.Number(3)));
            top = Math.Min(top, Math.Max(box.Number(1), box.Number(3)));
            return left < right && bottom < top ? new PdfArray(left, bottom, right, top) : null;
        }
        string Page()
        {
            int index = Document.PlaceOf(this);
            string number = RefAsItIs.Number > 0 ? PdfWarningLog.Say($"object {RefAsItIs.Number}") : "which has no object number";
            return index < 0 ? PdfWarningLog.Say($"A page ({number})") : PdfWarningLog.Say($"Page {index + 1} ({number})");
        }
        int? about = RefAsItIs.Number > 0 ? RefAsItIs.Number : null;
        var log = _refuses ?? Document.Log;
        // What is thrown here leaves the page unchecked and as it was, so that it is thrown again by the next call.
        if (UsableBox(Dict, "MediaBox") is { } sheet && !Drawable(sheet))
        {
            // Within half the largest number of the origin, so that the sheet is no wider or higher than that
            // number: what the page showed of whatever is drawn there stays on it.
            const double Reach = 1073741823;
            PdfArray used;
            string done;
            if (Part(sheet, -Reach, -Reach, Reach, Reach) is { } cut)
                (used, done) = (cut, PdfWarningLog.Say($"The part of it that lies within 1,073,741,823 of the origin either way, {Written(cut)}, is its /MediaBox from now on."));
            // A sheet that lies further out keeps what of it lies within the largest number, where that can be
            // drawn on: a page out there that could be drawn on before shows what it showed.
            else if (Part(sheet, -PdfGraphics.MaxNumber, -PdfGraphics.MaxNumber, PdfGraphics.MaxNumber, PdfGraphics.MaxNumber) is { } far && Drawable(far))
                (used, done) = (far, PdfWarningLog.Say($"The part of it that lies within 2,147,483,647 either way, {Written(far)}, is its /MediaBox from now on."));
            else if (UsableBox(Dict, "CropBox") is { } shown && Drawable(shown))
                (used, done) = (new PdfArray(shown.Number(0), shown.Number(1), shown.Number(2), shown.Number(3)), PdfWarningLog.Say($"No part of it that can be drawn on lies within 2,147,483,647 either way. The part of it that is shown, its /CropBox of {Written(shown)}, is its /MediaBox as well from now on, so the page is shown as before."));
            else
                (used, done) = (new PdfArray(0, 0, PageSize.Letter.Width, PageSize.Letter.Height), "No part of it that can be drawn on lies within 2,147,483,647 either way, so the page has the size of US Letter, 612 by 792 points, from now on, and what it showed where it was is not on it.");
            log.Add(PdfWarningKind.PageSizeAssumed, PdfWarningLog.Say($"{Page()} cannot be drawn on as it is: its /MediaBox, {Written(sheet)}, {Beyond}. {done}"), about);
            Dict["MediaBox"] = used;
        }
        if (UsableBox(Dict, "CropBox") is { } crop)
        {
            // The part of the sheet that is shown is what is drawn on. A viewer shows of such a box what lies on
            // the sheet, so that part is what the page gets; where there is none, it is shown whole.
            var whole = UsableBox(Dict, "MediaBox");
            var on = whole is null ? null : Common(crop, whole);
            bool drawable = Drawable(crop);
            if (!drawable || (whole is not null && on is null))
            {
                var part = on is var (left, bottom, right, top) ? new PdfArray(left, bottom, right, top) : null;
                log.Add(PdfWarningKind.PageSizeAssumed,
                    (drawable ? PdfWarningLog.Say($"{Page()} cannot be drawn on as it is: viewers show nothing of it. ")
                        : PdfWarningLog.Say($"{Page()} cannot be drawn on as it is: the part of it that is shown, its /CropBox of {Written(crop)}, {Beyond}. "))
                    + (part is not null ? PdfWarningLog.Say($"The part of that box that lies on the sheet of the page, {Written(part)}, is its /CropBox from now on.")
                        : drawable ? PdfWarningLog.Say($"No part of the box that says what is shown, its /CropBox of {Written(crop)}, lies on its sheet, its /MediaBox of {Written(whole!)}, so the /CropBox is taken off the page, which is shown whole from now on.")
                        : "No part of that box lies on the sheet of the page, so the box is taken off the page, which is shown whole from now on."),
                    about);
                if (part is null) Dict.Remove("CropBox");
                else Dict["CropBox"] = part;
            }
        }
        // Four numbers that span no area: the page is measured and drawn on whole. Nothing is lost with such a box, so nothing is said.
        else if (FourNumbers(Dict, "CropBox") is not null) Dict.Remove("CropBox");
        _sizeUnchecked = false;
    }

    // For a page that came from a file: what it names as its content has not been looked at yet.
    private bool _contentUnchecked;
    /// <summary>Where the page was in its document when that was last asked: see <see cref="PdfDocument.PlaceOf"/>.</summary>
    internal int PlaceHint;

    /// <summary>
    /// Looks at what a page of a file names as its content, once, before it is drawn on, copied into another document
    /// or saved: not when the file is opened, which would read an object more for every page. The content has to be a
    /// stream or an array of streams. Anything else is reported and taken off the page, so that the page is saved
    /// without it; in strict mode it is thrown. No content at all, also as null or as an object the file does not
    /// have, is in order. So is such an entry in an array, which is null by the rules of the format (ISO 32000-1,
    /// 7.3.10): it is taken out of the array without a word, because other programs complain about it in a file.
    /// </summary>
    /// <remarks>
    /// What it costs goes by the pages and by the entries of their arrays, whatever a file does: an array that many
    /// pages share is looked at for the first of them, and the number of a page for a message is not counted out
    /// for every page (<see cref="PdfDocument.ContentChecks"/> counts the steps for the tests).
    /// </remarks>
    internal void CheckContent()
    {
        if (!_contentUnchecked) return;
        Document.ContentChecks++;
        // What is thrown here leaves the page unchecked, so that it is thrown again by whatever comes next.
        var content = Dict["Contents"]?.Resolve();
        string Page()
        {
            int index = Document.PlaceOf(this);
            string number = RefAsItIs.Number > 0 ? PdfWarningLog.Say($"object {RefAsItIs.Number}") : "which has no object number";
            return index < 0 ? PdfWarningLog.Say($"a page ({number})") : PdfWarningLog.Say($"page {index + 1} ({number})");
        }
        int? about = RefAsItIs.Number > 0 ? RefAsItIs.Number : null;
        if (content is PdfArray list && Document.ContentArraysChecked.Add(list))
        {
            int others = 0, first = -1, nulls = 0;
            PdfObject? what = null;
            for (int i = 0; i < list.Items.Count; i++)
            {
                Document.ContentChecks++;
                var item = list[i];
                if (item is PdfStream) continue;
                if (item is PdfNull) { nulls++; continue; }
                if (others++ == 0) { first = i; what = item; }
            }
            if (others > 0)
            {
                // Thrown in strict mode: the array is looked at again by whatever comes next.
                Document.ContentArraysChecked.Remove(list);
                Document.Log.Add(PdfWarningKind.ObjectRepaired,
                    PdfWarningLog.Say($"The array that {Page()} names as its content (/Contents) has to hold streams, and {(others == 1 ? "one of its entries is" : PdfWarningLog.Say($"{others} of its {list.Items.Count} entries are"))} something else: {(others == 1 ? "entry" : "the first of them, entry")} {first + 1}{(others == 1 ? "" : ",")} is {PdfDocument.KindOf(what!)}. {(others == 1 ? "It was" : "They were")} taken out of the array, so what {(others == 1 ? "it" : "they")} should have held is missing from the page."),
                    about);
                Document.ContentArraysChecked.Add(list);
            }
            if (others + nulls > 0) list.Items.RemoveAll(item => item is not null && item.Resolve() is not PdfStream);
        }
        else if (content is not (null or PdfNull or PdfStream or PdfArray))
        {
            Document.Log.Add(PdfWarningKind.ObjectRepaired,
                PdfWarningLog.Say($"What {Page()} names as its content (/Contents) is {PdfDocument.KindOf(content)}, where a stream or an array of streams has to stand. The page has no content, and is saved without the entry."),
                about);
            Dict.Remove("Contents");
        }
        _contentUnchecked = false;
    }

    /// <summary>The document the page was made in or imported into.</summary>
    public PdfDocument Document { get; }

    /// <summary>The underlying page dictionary, for low-level access.</summary>
    /// <remarks>
    /// <para>What NuxPdf draws on a page it names in the resources of the page (<c>/Resources</c>), and the content it
    /// writes uses those names. You may change the resources: before it draws a font, a picture or an opacity again,
    /// NuxPdf looks whether the resources still hold it under the name the page has for it, and gives it a new
    /// name when they do not.</para>
    /// <para>What is drawn already keeps the names it was drawn with, also while it is still in a
    /// <see cref="PdfGraphics"/> that was not disposed. So do not take out of the resources, or give to another
    /// object, a name that content of the page uses: that content then shows nothing, or the other object. NuxPdf
    /// gives a name that is free to the next object it draws, and a name you took out is free.</para>
    /// <para>Asking for the dictionary of a page of a file tells NuxPdf that the page may be changed, as drawing on
    /// the page, linking from or to it and setting its size or rotation do. From then on each
    /// <see cref="PdfDocument.ImportPages(PdfDocument, int, int)"/> from that file reads all its pages again, see there.</para>
    /// </remarks>
    [Experimental(LowLevel.Id, Message = LowLevel.Message)]
    public PdfDictionary Dictionary { get { Document.HandsOut(); Document.Touch(); return Dict; } }

    /// <summary>The page dictionary for what only reads it: asking for it is no sign that the page may have been changed.</summary>
    internal PdfDictionary Dict => _leaving is null ? _dict : SettledDict;

    /// <summary>The page dictionary with the comments in it that are still to be taken out.</summary>
    internal PdfDictionary DictAsItIs => _dict;

    /// <summary>
    /// The reference to the page, for what puts it somewhere: into a link or a bookmark, of this document or of
    /// another, where a caller finds the page behind it. So asking for it is a sign like asking for the dictionary.
    /// </summary>
    internal PdfRef Ref { get { Document.Touch(); return RefAsItIs; } }

    /// <summary>The reference for what only looks something up by it.</summary>
    internal PdfRef RefAsItIs { get; }

    /// <summary>A box of the page when it is four numbers. Null otherwise.</summary>
    internal static PdfArray? FourNumbers(PdfDictionary page, string key) =>
        page.GetArray(key) is { Count: >= 4 } a && a[0] is PdfNumber && a[1] is PdfNumber && a[2] is PdfNumber && a[3] is PdfNumber ? a : null;

    /// <summary>
    /// A box of the page when it is one that can be used: four numbers that span an area. Null otherwise. A box
    /// without width or height, as [0 0 0 0] is, would make a page that is nothing.
    /// </summary>
    internal static PdfArray? UsableBox(PdfDictionary page, string key) =>
        FourNumbers(page, key) is { } a && a.Number(0) != a.Number(2) && a.Number(1) != a.Number(3) ? a : null;

    /// <summary>
    /// Whether a box of four numbers can be drawn by: its four corners, its width and its height are numbers that
    /// page content may hold (<see cref="PdfGraphics.MaxNumber"/>). They are worked out as <see cref="Box"/> and
    /// <see cref="DisplayMatrix"/> work them out, the far corner as the near one plus the width or the height, so
    /// that what holds here holds for what a drawing surface writes. A page of a file gets such a box before it
    /// is first drawn on (<see cref="CheckSize"/>).
    /// </summary>
    internal static bool Drawable(PdfArray box)
    {
        double x = Math.Min(box.Number(0), box.Number(2)), width = Math.Max(box.Number(0), box.Number(2)) - x;
        double y = Math.Min(box.Number(1), box.Number(3)), height = Math.Max(box.Number(1), box.Number(3)) - y;
        const double Max = PdfGraphics.MaxNumber;
        return Math.Abs(x) <= Max && Math.Abs(y) <= Max && width <= Max && height <= Max && Math.Abs(x + width) <= Max && Math.Abs(y + height) <= Max;
    }

    /// <summary>The left, bottom, right and top edge of a box, whichever of its corners the file names first.</summary>
    private static (double Left, double Bottom, double Right, double Top) Corners(PdfArray box) =>
        (Math.Min(box.Number(0), box.Number(2)), Math.Min(box.Number(1), box.Number(3)), Math.Max(box.Number(0), box.Number(2)), Math.Max(box.Number(1), box.Number(3)));

    /// <summary>The edges of the area that two boxes have in common, or null when they have none.</summary>
    private static (double Left, double Bottom, double Right, double Top)? Common(PdfArray one, PdfArray other)
    {
        var (a, b) = (Corners(one), Corners(other));
        double left = Math.Max(a.Left, b.Left), bottom = Math.Max(a.Bottom, b.Bottom), right = Math.Min(a.Right, b.Right), top = Math.Min(a.Top, b.Top);
        return left < right && bottom < top ? (left, bottom, right, top) : null;
    }

    /// <summary>The visible area in PDF user space (origin bottom-left).</summary>
    internal PdfRect Box
    {
        get
        {
            // A crop box that is not four numbers, or spans no area, is passed over: the page is then shown
            // whole, as viewers show it. A page of a file that has no usable box at all gets the size of US
            // Letter, which opening the file reports as a warning (PdfWarningKind.PageSizeAssumed).
            // Of a crop box that is larger than the sheet, or beside it in part, what lies on the sheet is shown
            // (ISO 32000-1, 14.11.2). One that lies beside the sheet altogether is passed over as well, and is taken
            // off the page when it is drawn on (CheckSize).
            var crop = UsableBox(Dict, "CropBox");
            var a = UsableBox(Dict, "MediaBox") ?? crop;
            if (a is null) return new PdfRect(0, 0, 612, 792);
            var (x1, y1, x2, y2) = Corners(a);
            if (crop is not null && Common(crop, a) is { } shown) (x1, y1, x2, y2) = shown;
            return new PdfRect(x1, y1, x2 - x1, y2 - y1);
        }
    }

    /// <summary>Width of the page in points as a viewer shows it, that is, after the page's rotation.</summary>
    /// <remarks>
    /// The page is the part that its <c>/MediaBox</c> and its <c>/CropBox</c> have in common. Where they have nothing
    /// in common it is the <c>/MediaBox</c>, and <see cref="CreateGraphics"/> takes the other off the page.
    /// For a page of a file whose box cannot be drawn on, this is the width the file gives until the first
    /// <see cref="CreateGraphics"/>, and the corrected one afterwards: read the size after that call to draw by it.
    /// </remarks>
    public double Width => Rotation % 180 == 0 ? Box.Width : Box.Height;

    /// <summary>Height of the page in points as a viewer shows it, that is, after the page's rotation.</summary>
    /// <remarks>
    /// For a page of a file whose box cannot be drawn on, this is the height the file gives until the first
    /// <see cref="CreateGraphics"/>, and the corrected one afterwards: read the size after that call to draw by it.
    /// See <see cref="Width"/> for a page that is shown in part.
    /// </remarks>
    public double Height => Rotation % 180 == 0 ? Box.Height : Box.Width;

    /// <summary>
    /// Maps drawing coordinates (origin at the top-left corner of the page as displayed, y down) to
    /// PDF user space. Scanned pages are often stored sideways with a rotation flag; drawing in the
    /// displayed orientation keeps stamps and links upright on them.
    /// </summary>
    internal double[] DisplayMatrix
    {
        get
        {
            var b = Box;
            return Rotation switch
            {
                90 => new[] { 0, 1, 1, 0, b.X, b.Y },
                180 => new[] { -1, 0, 0, 1, b.X + b.Width, b.Y },
                270 => new[] { 0, -1, -1, 0, b.X + b.Width, b.Y + b.Height },
                _ => new[] { 1, 0, 0, -1, b.X, b.Y + b.Height },
            };
        }
    }

    internal (double X, double Y) ToPdf(double x, double y)
    {
        var m = DisplayMatrix;
        return (m[0] * x + m[2] * y + m[4], m[1] * x + m[3] * y + m[5]);
    }

    /// <summary>
    /// <see cref="Width"/> and <see cref="Height"/> together, in points. Setting it gives a page that is not turned
    /// (<see cref="Rotation"/> 0) that size. What is on the page is not scaled, and keeps its distance from the
    /// bottom edge, not from the top, so set the size before drawing.
    /// </summary>
    /// <remarks>
    /// <para>For a page of a file whose box cannot be drawn on, this is the size the file gives until the first
    /// <see cref="CreateGraphics"/>, and the corrected one afterwards: read the size after that call to draw by it.</para>
    /// <para>What is set is the size as shown, so it is what is read, also on a page that is turned. The page gets a
    /// sheet (<c>/MediaBox</c>) of that size from the origin and no <c>/CropBox</c>. A later change of
    /// <see cref="Rotation"/> turns the sheet: by 90 or 270 degrees, width and height then change places.</para>
    /// <para>A smaller size hides what is outside it and does not remove it: the text and pictures there stay in the
    /// file, where a program can read them.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The width or the height set is not a number from 0.000000000001 to 2,147,483,647 (a smaller one would be
    /// written as 0). The page stays as it was.
    /// </exception>
    public PageSize Size
    {
        get => new(Width, Height);
        set
        {
            CheckNewSize(value, nameof(value));
            using var turn = Document.TakeTurn();
            // The box is the sheet before it is turned.
            bool sideways = Rotation % 180 != 0;
            Dictionary["MediaBox"] = new PdfArray(0, 0, sideways ? value.Height : value.Width, sideways ? value.Width : value.Height);
            Dictionary.Remove("CropBox");
            // A size that a program sets is its own: it is not looked at as that of a file is (CheckSize).
            _sizeUnchecked = false;
        }
    }

    /// <summary>
    /// The one rule for a size that a program gives a page: each side is at least the least number above 0 that a
    /// box is written with, and at most the largest number that page content may hold
    /// (<see cref="PdfGraphics.MaxNumber"/>).
    /// </summary>
    /// <param name="size">The size that is given.</param>
    /// <param name="parameter">The parameter it is given as.</param>
    /// <param name="called">What the message calls it.</param>
    internal static void CheckNewSize(PageSize size, string parameter, string called = "The page size")
    {
        // A box is written with twelve decimals: a smaller side would be 0 in the file. False for NaN.
        static bool Side(double side) => side >= 1e-12 && side <= PdfGraphics.MaxNumber;
        if (!Side(size.Width) || !Side(size.Height))
            throw new ArgumentOutOfRangeException(parameter, size, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{called} is {size.Width} by {size.Height} points, and each side has to be a number from 0.000000000001 to {PdfGraphics.MaxNumber}."));
    }

    /// <summary>
    /// Clockwise rotation, in degrees, that viewers apply when showing the page (0, 90, 180 or 270).
    /// Drawing and <see cref="Width"/>/<see cref="Height"/> refer to the page as displayed.
    /// </summary>
    /// <remarks>
    /// <para>Any multiple of 90 can be set, and it is kept as the turn it makes: 360 is 0, -90 is 270 and 450 is
    /// 90. Any other number is refused.</para>
    /// <para>A file whose page says something else, 45 degrees or a word, is read as the nearest of the four, or as
    /// not turned, and reading it does not throw: 45 is read as 0. Opening the file reports that with a warning of
    /// the kind <see cref="PdfWarningKind.PageRotationAssumed"/>, and the page is saved with what was used, so
    /// that what is drawn on it is drawn the way up the saved file is shown.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value set is not a multiple of 90.</exception>
    public int Rotation
    {
        get => (int)Math.Round((((Dict.GetInt("Rotate") % 360) + 360) % 360) / 90.0) % 4 * 90;
        set
        {
            if (value % 90 != 0)
                throw new ArgumentOutOfRangeException(nameof(value), value, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"The rotation is {value} degrees, and a page turns only by a multiple of 90: 0, 90, 180 or 270."));
            Document.Touch();
            Dict.Set("Rotate", (long)((value % 360 + 360) % 360));
        }
    }

    /// <summary>A shared drawing surface on top of the page's existing content.</summary>
    /// <remarks>The first use makes it with <see cref="CreateGraphics"/>, and throws what that throws.</remarks>
    public PdfGraphics Graphics => _default ??= CreateGraphics();

    /// <summary>Creates a drawing surface above or below what is already on the page.</summary>
    /// <remarks>
    /// A page of a file can be drawn on whatever the file says. Where its sheet (<c>/MediaBox</c>) or the part of
    /// it that is shown (<c>/CropBox</c>) has a corner beyond 2,147,483,647 either way, or is wider or higher than
    /// that, the first call cuts it to what can be drawn on and reports that
    /// (<see cref="PdfWarningKind.PageSizeAssumed"/>): until then, and when the page is only saved or copied, it
    /// keeps the boxes of the file. The same goes for a <c>/CropBox</c> that lies beside the sheet altogether, with
    /// which viewers would show nothing of what is drawn. One that has no width or no height is taken off without a warning. What the page names as its content is looked at here too, if it was not yet:
    /// something that is no content is reported and taken off the page (<see cref="PdfWarningKind.ObjectRepaired"/>).
    /// </remarks>
    /// <exception cref="PdfFormatException">
    /// The page came from a file that was opened with <see cref="PdfOpenOptions.Strict"/>, and it is of a size that
    /// cannot be drawn on, or what it names as its content is not a stream or an array of streams, or cannot be
    /// read; or its file has pages that share a very long array of content streams, a million entries and more to go
    /// through for all of them. Nothing has been changed.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The page was given, through <see cref="Dictionary"/>, a box with a number beyond 2,147,483,647 either way,
    /// and the page is turned so that this number is written here. Drawing up to such an edge throws the same.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layer"/> is not one of <see cref="PdfContentLayer"/>.</exception>
    public PdfGraphics CreateGraphics(PdfContentLayer layer = PdfContentLayer.Over)
    {
        GivenNumber.OneOf(layer, "The layer to draw on", nameof(layer));
        using var turn = Document.TakeTurn();
        // A page of a file is given a size that can be drawn on, where the file gave it another.
        CheckSize();
        // What the page has as its content is kept beside what is drawn: a fault in it is told here, not when the
        // drawing is committed. Where that is refused, nothing has changed.
        CheckContent();
        CountContent();
        // What is drawn changes the page, and the surface hands the page on.
        Document.Touch(drawing: true);
        _drawnOn = true;
        var g = new PdfGraphics(this, layer);
        _open.Add(g);
        return g;
    }

    internal void Flush()
    {
        foreach (var g in _open.ToArray()) g.Dispose();
        _default = null;
    }

    internal void Closed(PdfGraphics g)
    {
        _open.Remove(g);
        if (ReferenceEquals(g, _default)) _default = null;
    }

    internal void Commit(PdfGraphics? g, PdfContentLayer layer, byte[] content)
    {
        if (g != null) Closed(g);

        // The content of a page is a stream or a list of streams. Anything else, in a damaged file, is no
        // content: there is nothing in it to keep. It is reported and taken off the page here, when it was not yet.
        CheckContent();
        Document.Touch(drawing: true);
        _drawnOn = true;
        var list = Streams();

        if (_needsIsolation && layer == PdfContentLayer.Over)
        {
            // Whatever the content of a page of a file leaves changed or open, or closes too often, would reach what is drawn over
            // it, so it is fenced in. What was drawn beneath it stays in front of the fence. That comes first and is
            // not touched, so nothing is done for it: the page stays as it is, and its content is not read.
            int first = 0;
            while (first < list.Count && _beneath?.Contains(list.Items[first]) == true) first++;
            if (first < list.Count)
            {
                list.Items.Insert(first, new PdfRef(PdfStream.Create("q\n"u8.ToArray(), compress: false)));
                list.Add(new PdfRef(PdfStream.Create("\nQ \n"u8.ToArray(), compress: false)));
                Settle(list, first, list.Count - 1);
            }
            _needsIsolation = false;
            _beneath = null;
        }

        var stream = new PdfRef(PdfStream.Create(content));
        if (layer == PdfContentLayer.Over) list.Add(stream);
        else
        {
            list.Items.Insert(0, stream);
            if (_needsIsolation) (_beneath ??= new(ReferenceEqualityComparer.Instance)).Add(stream);
        }
        Dict["Contents"] = list;
    }

    private bool _contentEntriesCounted;

    /// <summary>Asked before the content of the page is gone through to draw on the page, or to draw it: see <see cref="PdfDocument.CountContentEntries"/>.</summary>
    internal void CountContent()
    {
        if (_contentEntriesCounted) return;
        if (Dict.GetArray("Contents") is { } shared) Document.CountContentEntries(shared);
        _contentEntriesCounted = true;
    }

    /// <summary>The streams that are the content of the page, in a list of their own.</summary>
    internal PdfArray Streams()
    {
        var list = new PdfArray();
        if (Dict["Contents"] is not { } existing) return list;
        if (existing.Resolve() is PdfArray several) list.Items.AddRange(several.Items);
        else if (existing.Resolve() is PdfStream) list.Add(existing);
        return list;
    }

    // What was drawn beneath the content that a page of a file came with, until something is drawn over it.
    private HashSet<PdfObject>? _beneath;

    /// <summary>
    /// Sees to it that the content between two streams of a list touches nothing that comes after them. What it
    /// leaves open is closed by the second stream (<see cref="ContentEnd"/>).
    /// </summary>
    /// <remarks>
    /// A Q too many does nothing on a page as it is. Behind the q of the first stream it would take that q away, and
    /// with it whatever the content had set until then, so a q is put right before it, in a new stream in place of
    /// the one it is in. A stream with damaged data keeps its data, of which another program may read more: for a Q
    /// too many in it there is one q more in front.
    /// </remarks>
    private void Settle(PdfArray list, int open, int close)
    {
        // Pages of a print run can all have the same content, and it is read once for them.
        var only = close == open + 2 ? list[open + 1] as PdfStream : null;
        if (only is not null && Document.SettledContent(only) is { } known)
        {
            if (known.Balanced is not null) list.Items[open + 1] = known.Balanced;
            if (known.InFront > 1) list.Items[open] = Operators([], [], "q "u8, known.InFront);
            list.Items[close] = Operators("\n"u8, known.Closing, "Q "u8, known.Unclosed + 1);
            return;
        }
        if (ReadContent(list, open + 1, close, out var unread, without: only is null) is not { } read)
        {
            // The content stays on the page as it is. What cannot be done is to find out what it leaves behind.
            if (unread is var (why, cause, failed))
                IO.Filters.Report(failed, Document.Log, PdfWarningKind.StreamNotDecoded,
                    IO.Filters.Capital(ContentInWords) + " could not be read: " + why
                    + " The content stays as it is. NuxPdf could not see whether it leaves the page turned, moved or scaled, so what is drawn over it may come out turned, moved, scaled or in other colors.",
                    RefAsItIs.Number > 0 ? RefAsItIs.Number : null, cause);
            return;
        }
        var d = read.Data.GetBuffer().AsSpan(0, (int)read.Data.Length);
        var end = ContentEnd.Of(d);
        if (end.DoubtsImages && read.Parts.Exists(part => part.Shared is not null))
        {
            // What was left out may have an image that this content makes doubtful.
            if (ReadContent(list, open + 1, close, out _, onceMore: true) is not { } whole) return;
            read = whole;
            d = read.Data.GetBuffer().AsSpan(0, (int)read.Data.Length);
            end = ContentEnd.Of(d);
        }
        int infront = 1 + end.Doubtful;
        foreach (var part in read.Parts)
        {
            if (part.Shared?.Balanced is { } balanced) { list.Items[part.Index] = balanced; continue; }
            int extra = end.ExtraRestoresIn(part.Start, part.Start + part.Length).Count;
            if (extra == 0) continue;
            if (part.Damaged) { infront += extra; continue; }
            using var with = new MemoryStream(part.Length + 2 * extra);
            end.WriteBalanced(with, d, part.Start, part.Start + part.Length);
            list.Items[part.Index] = new PdfRef(PdfStream.Create(with.ToArray()));
        }
        if (infront > 1) list.Items[open] = Operators([], [], "q "u8, infront);
        list.Items[close] = Operators("\n"u8, end.Closing, "Q "u8, end.Unclosed + 1);
        // Damage is told of for each page. And content that leaves thousands of things open would cost each page what closes them.
        if (only is not null && !read.Parts.Exists(part => part.Damaged) && end.Closing.Length + (long)end.Unclosed + infront < 1000)
            Document.Settled(only, this, new(infront, end.Closing, end.Unclosed, ReferenceEquals(list[open + 1], only) ? null : list.Items[open + 1]));
        static PdfRef Operators(ReadOnlySpan<byte> start, ReadOnlySpan<byte> first, ReadOnlySpan<byte> then, int times)
        {
            // Exactly as long as it gets: damaged content can leave millions open.
            using var text = new MemoryStream(start.Length + first.Length + then.Length * times + 1);
            text.Write(start);
            text.Write(first);
            ContentEnd.Repeat(text, then, times);
            text.WriteByte((byte)'\n');
            return new(PdfStream.Create(text.GetBuffer(), compress: text.Length > 1000));
        }
    }

    /// <summary>How a message names the content: by the place the page has now, in the document it is in now.</summary>
    private string ContentInWords => Document.PlaceOf(this) is var index and >= 0 ? PdfWarningLog.Say($"the content of page {index + 1}") : "the content of a page";

    /// <summary>
    /// The content streams of a list from one place to before another, unpacked one after the other with a line end
    /// after each, and where each is. Null when they cannot be read.
    /// </summary>
    /// <param name="streams">The list.</param>
    /// <param name="from">The first place that is read.</param>
    /// <param name="to">The place before which reading ends.</param>
    /// <param name="unread">Why the content could not be read, when it could not, and which of its streams it was.</param>
    /// <param name="without">
    /// Whether to leave out what other pages have as well and what is around it can be read without. In its place stand the graphics states that it leaves saved,
    /// and the part says what it is. Where <see cref="ContentEnd.DoubtsImages"/> is said of the rest, all of it has to be read.
    /// </param>
    /// <param name="onceMore">That is so, and what it takes counts for the document as for a page that is read for the first time.</param>
    internal (MemoryStream Data, List<(int Index, int Start, int Length, bool Damaged, PdfDocument.SharedContent? Shared)> Parts)? ReadContent(PdfArray streams, int from, int to, out (string Why, Exception Cause, PdfStream Stream)? unread, bool without = false, bool onceMore = false)
    {
        // The content of a page is a few thousand bytes, of a scanned page a few hundred. More than this is
        // not read.
        const int Limit = 64 * 1024 * 1024;
        bool counts = !_contentCounted || onceMore;
        if (!_contentCounted) Document.PageContentIsRead();
        _contentCounted = true;
        var all = new MemoryStream();
        var parts = new List<(int, int, int, bool, PdfDocument.SharedContent?)>();
        // What the content unpacks to with what was left out, and up to where it was seen that the rest can be left out.
        long total = 0, settled = 0;
        // How many graphics states are saved there.
        int saved = 0;
        void Add(int length)
        {
            if ((total += length + 1L) > Limit)
                throw new PdfFormatException(PdfWarningLog.Say($"The content of the page unpacks to more than {Limit.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} bytes, which is more than NuxPdf reads here. This limit cannot be raised."));
        }
        bool CanLeaveOut(PdfDocument.SharedContent shared)
        {
            // Looking at what comes before costs no more than what is left out.
            if (!shared.ByItself || all.Length - settled > shared.Length) return false;
            if (all.Length > settled)
            {
                // Only on from where it was seen last: nothing but saved states was open there, and what comes after restores those first.
                var before = ContentEnd.Of(all.GetBuffer().AsSpan((int)settled, (int)(all.Length - settled)));
                if (!before.Settled) return false;
                (settled, saved) = (all.Length, Math.Max(0, saved - before.ExtraRestores.Count) + before.Unclosed);
            }
            return !shared.RestoresTooMuch || saved == 0;
        }
        unread = null;
        // Made only when something is reported: finding the place of the page can take going through all pages.
        string Content() => ContentInWords;
        for (int i = from; i < to; i++)
        {
            if (streams[i] is not PdfStream s) continue;
            var limit = IO.DecodeLimit.Here(s, Limit);
            // The first page that has a stream reads it for what it takes in the file. A page that is read again is so because
            // the program asks for it.
            bool shared = Document.ContentIsShared(s, this), again = shared && counts, leftOut = false, learned = false;
            long made = -1;
            try
            {
                if (without && shared && Document.SharedContentOf(s) is { } known && CanLeaveOut(known))
                {
                    leftOut = true;
                    Add(known.Length);
                    int start = (int)all.Length;
                    ContentEnd.Repeat(all, "q "u8, known.Unclosed);
                    parts.Add((i, start, (int)all.Length - start, false, known));
                    all.WriteByte((byte)'\n');
                    (settled, saved) = (all.Length, saved + known.Unclosed);
                    continue;
                }
                if (again && Document.ContentReadAgainIsTooMuch)
                    throw new PdfFormatException("The pages of the document share their content, and it unpacks to more than NuxPdf reads again for each of them.");
                // Stops at what is read here or, when that is less, at what a stream of the file may unpack to.
                // Damage in the data is reported by this call: see Filters.Report for where it goes when the
                // page came from another file.
                var part = IO.Filters.Decode(s, limit, Document.Log, Content, out bool damaged);
                made = part.Length;
                Add(part.Length);
                if (shared && !damaged) learned = Document.LookAtShared(s, part);
                parts.Add((i, (int)all.Length, part.Length, damaged, null));
                all.Write(part);
                all.WriteByte((byte)'\n');
            }
            // What the stream says about how it is packed cannot be right, or it unpacks to more than is read
            // here. A refusal is not caught, of strict mode or of the limit of the file: it has to reach the
            // caller.
            catch (PdfFormatException e) when (!e.IsRefusal) { unread = (e.Message, e, s); return null; }
            // The content is packed in a way NuxPdf cannot unpack.
            catch (PdfNotSupportedException e) { unread = (e.Message, e, s); return null; }
            finally
            {
                // How far it was unpacked is not known where that failed. One byte can stand for a thousand or so, and through several filters for any number.
                if (made < 0 && !leftOut) made = s.Dictionary.Get("Filter") is PdfArray { Count: > 1 } ? limit.Bytes : Math.Min(limit.Bytes, 1100L * s.RawData.Length);
                if (again && !leftOut && !learned) Document.ReadContentAgain(PdfDocument.CostOfReadingAgain(s, Math.Max(made, limit.Made)));
            }
        }
        return (all, parts);
    }

    // Whether what reading the content of the page takes was counted for the document.
    private bool _contentCounted;

    /// <summary>The lowest number that new marked content can have, for all that this library knows of the page. <see cref="TakeMcid"/> gives it.</summary>
    internal int NextMcid;
    // For a page of a file: the numbers that its content holds already. It is read when content is first drawn for a tag.
    private HashSet<int>? _mcidsThere;
    // How many of them are its own. As many can be left out: they are in the file for this page alone.
    private int _mcidsOfItsOwn;

    /// <summary>The number of new marked content: the next one that nothing on the page has.</summary>
    /// <exception cref="PdfFormatException">What the page holds is refused. Nothing has changed.</exception>
    internal int TakeMcid()
    {
        if (_ofAFile)
        {
            _mcidsThere ??= Document.NumbersOnPage(this, out _mcidsOfItsOwn);
            int free = NextMcid;
            while (_mcidsThere.Contains(free)) free++;
            // Each that is left out is a place in the list that the page has in the tag tree.
            int leftOut = free - NextMcid, paid = Math.Min(leftOut, _mcidsOfItsOwn);
            if (leftOut > paid) Document.CountMarkSteps(leftOut - paid);
            _mcidsOfItsOwn -= paid;
            NextMcid = free;
        }
        return NextMcid++;
    }

    /// <summary>The page was copied from another document; its links may point at pages that were not copied.</summary>
    internal bool Imported => From is not null;
    /// <summary>The document it was imported from, or null.</summary>
    internal PdfDocument? From { get; init; }

    /// <summary>What a viewer shows as its number, where the document has labels that came with imported pages: see <see cref="PdfDocument.PageLabel"/>.</summary>
    internal PdfDocument.PageLabel? Label;

    /// <summary>It was imported from a document whose tags cover it, and they came with it. And the highest number of the marked content of a tag that came, or -1.</summary>
    internal bool TagsCame;
    internal int HighestMcidThatCame = -1;

    /// <summary>For the sheet that an SVG picture is drawn on, which is no page: the page that shows the picture first. Null for a page.</summary>
    internal PdfPage? DrawnFor { get; init; }

    /// <summary>For PDF/A, which has limits for both: calls of <see cref="PdfGraphics.Save"/> in one another, and characters in one line of text.</summary>
    internal int DeepestSave, LongestText;
    /// <summary>For PDF/A: the first font a character was drawn with that it lacks, or null.</summary>
    internal string? LacksCharacterOf;
    /// <summary>For PDF/UA: something was drawn that belongs to no tag and is not marked as decoration, or a picture of a flowing document whose description is null.</summary>
    internal bool DrawnWithoutTag, PictureWithoutWords;
    /// <summary>For PDF/UA: the first form field that nothing says the purpose of, or null.</summary>
    internal Layout.FormField? FieldWithoutWords;

    /// <summary>For <see cref="PdfDocument.MaxImageResolution"/>: the largest size in points that each picture was drawn in on this page. Null where there is none.</summary>
    internal Dictionary<PdfImage, (double Width, double Height)>? DrawnImages { get; private set; }

    /// <summary>Remembers that a picture was drawn, and how large.</summary>
    internal void NoteImage(PdfImage image, double width, double height)
    {
        var (w, h) = (DrawnImages ??= new()).GetValueOrDefault(image);
        DrawnImages[image] = (Math.Max(w, width), Math.Max(h, height));
    }

    /// <summary>Remembers the pictures of a page that is drawn on this one, or that this one is a copy of.</summary>
    /// <param name="other">The page.</param>
    /// <param name="scale">How much larger it is here. Where that differs across and down, the larger number: a picture can lie turned on the page.</param>
    internal void NoteImagesOf(PdfPage other, double scale)
    {
        if (other.DrawnImages is not { } drawn) return;
        foreach (var (image, size) in drawn) NoteImage(image, size.Width * scale, size.Height * scale);
    }

    /// <summary>Takes over what PDF/A asks of a page.</summary>
    /// <param name="other">The page this one is a copy of, or that is drawn on this one.</param>
    /// <param name="depth">How many calls of <see cref="PdfGraphics.Save"/> it is drawn within.</param>
    internal void HasWhatIsOn(PdfPage other, int depth = 0)
    {
        DeepestSave = Math.Max(DeepestSave, depth + other.DeepestSave);
        LongestText = Math.Max(LongestText, other.LongestText);
        LacksCharacterOf ??= other.LacksCharacterOf;
    }

    /// <summary>Whether the page was in the file when the document was opened.</summary>
    internal bool CameWithTheFile;

    /// <summary>Drops links whose target page was not brought along.</summary>
    internal void RemoveDanglingLinks()
    {
        if (Dictionary.GetArray("Annots") is not { } annots) return;
        static bool Dangling(PdfObject? dest) => dest is PdfArray { Count: > 0 } a && a.Items[0].Resolve() is PdfNull;
        int removed = annots.Items.RemoveAll(item =>
        {
            if (item.Resolve() is not PdfDictionary annot || annot.GetName("Subtype") != "Link") return false;
            if (Dangling(annot.Get("Dest"))) return true;
            // The parts of a print job never come along.
            return annot.GetDict("A") is { } action && (action.GetName("S") == "GoTo" && Dangling(action.Get("D")) || action.GetName("S") == "GoToDp" && !action.Entries.Keys.Any(key => PdfDocument.LeadsToPart(action, key)));
        });
        if (removed > 0 && annots.Count == 0) Dictionary.Remove("Annots");
    }

    /// <summary>A destination array that scrolls this page so the given distance from its top is in view.</summary>
    internal PdfArray Destination(double top)
    {
        var (x, y) = ToPdf(0, top);
        return new PdfArray(new PdfObject[] { Ref, new PdfName("XYZ"), new PdfNumber(x), new PdfNumber(y), PdfNull.Instance });
    }

    /// <summary>
    /// How far from the top of the page, as it is shown, a place of a destination is: what <see cref="Destination"/>
    /// writes, read back. A destination that gives no number for that direction leads to the top.
    /// </summary>
    /// <param name="x">Its place across the page as the file stores it, if it gives one.</param>
    /// <param name="y">Its place up the page as the file stores it, if it gives one.</param>
    internal double TopOf(double? x, double? y)
    {
        // Down the page as it is shown is up or down the page as it is stored, or across it when the page is
        // turned on its side. Adding zero makes the very top 0, where the division gives minus 0.
        var m = DisplayMatrix;
        return (m[3] != 0 ? (y is { } up ? (up - m[5]) / m[3] : 0) : (x is { } across ? (across - m[4]) / m[2] : 0)) + 0.0;
    }

    /// <summary>Appends raw content-stream operators in PDF's native coordinates (origin bottom-left).</summary>
    internal void AppendRaw(string operators, PdfContentLayer layer = PdfContentLayer.Over) =>
        Commit(null, layer, System.Text.Encoding.Latin1.GetBytes("q\n" + operators + "\nQ\n"));

    // The list of annotations that was made here for this page alone.
    private PdfArray? _ownAnnotations;

    /// <summary>
    /// The surface for what is drawn beneath form fields, over what was drawn before: a new one where the last was closed or another was made
    /// since. Like every other it is put on the page when the document is saved, in the order they were made.
    /// </summary>
    internal PdfGraphics FieldGraphics() => _fieldGraphics is { } there && _open.Count > 0 && ReferenceEquals(_open[^1], there) ? there : _fieldGraphics = CreateGraphics();
    private PdfGraphics? _fieldGraphics;

    /// <summary>
    /// Puts what was drawn on a page that was given fields on it now, as saving does: what is drawn in place of the fields comes over it.
    /// </summary>
    internal void FlushBeneathFields() { if (HasNewFields) Flush(); }

    /// <summary>Whether a form field was made on this page (<see cref="AddField"/>, or in the layout).</summary>
    internal bool HasNewFields { get; set; }

    /// <summary>Puts an annotation on this page, after those that are there.</summary>
    internal void AddAnnotation(PdfRef annotation)
    {
        if (Dictionary.GetArray("Annots") is not { } annots) Dictionary["Annots"] = annots = _ownAnnotations = new PdfArray();
        // Pages of a file can have one list together. The annotation is on this page only.
        else if (Document.AnnotationsMayBeShared && !ReferenceEquals(annots, _ownAnnotations)) Dictionary["Annots"] = annots = _ownAnnotations = new PdfArray(annots.Items);
        annots.Add(annotation);
    }

    /// <summary>The rectangle of an annotation as the file has it, from its place on the page as it is shown.</summary>
    internal PdfArray AnnotationRect(PdfRect area)
    {
        var (x1, y1) = ToPdf(area.X, area.Y);
        var (x2, y2) = ToPdf(area.Right, area.Bottom);
        return new PdfArray(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
    }

    private PdfRef AddLinkAnnotation(PdfRect area, string? description)
    {
        var annot = new PdfDictionary();
        annot.Set("Type", "Annot");
        annot.Set("Subtype", "Link");
        annot["Rect"] = AnnotationRect(area);
        annot["Border"] = new PdfArray(0, 0, 0);
        if (description != null) annot.SetText("Contents", description);
        var r = new PdfRef(annot);
        AddAnnotation(r);
        return r;
    }

    /// <summary>Makes a rectangle of the page a clickable link to a web address.</summary>
    /// <param name="area">The area that is clicked, measured on the page as it is shown.</param>
    /// <param name="url">
    /// The address, absolute or relative. A character a URI may not hold, such as ü, a space or a double quote, is
    /// written as percent-encoded UTF-8 (ü as %C3%BC). An absolute address is written in its standard form: scheme and
    /// host in lower case, a default port and . and .. parts removed, and a / after a bare
    /// host. In an address of the web or of a file (http, https, file) a backslash before the query and the fragment is
    /// written as a slash; everywhere else it is percent-encoded. Percent codes already in it are not encoded a second time. A relative address keeps its text, with the
    /// characters an address may not hold percent-encoded.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A number of the area is infinite, not a number, or beyond 6.81E+38 either way, the most that a place in a PDF comes to.</exception>
    public void AddLink(PdfRect area, string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        CheckLinkArea(area);
        using var turn = Document.TakeTurn();
        AddUriLink(area, url, null);
    }

    internal PdfRef AddUriLink(PdfRect area, string uri, string? description)
    {
        var r = AddLinkAnnotation(area, description);
        ((PdfDictionary)r.Value)["A"] = Document.ActionOfLink(uri);
        return r;
    }

    /// <summary>The action of a link: it opens the address.</summary>
    internal static PdfDictionary UriAction(string uri)
    {
        var action = new PdfDictionary();
        action.Set("S", "URI");
        // The PDF specification has the address in 7-bit ASCII. An absolute address is written as .NET reads it, which
        // already encodes its path and query; what is left outside ASCII, a relative address and the host of an
        // absolute one, is encoded here.
        // On Linux .NET reads /a/b, and everywhere //host/a, \\host\a and C:\a, as the address of a file, with a scheme
        // the text does not have. Those stay the text they are.
        // http://host\a it does not read at all, though it reads http://host/a\b. Browsers read both, the backslash as a slash.
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && uri.AsSpan().TrimStart(" \t\r\n") is var start
            && (start.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || start.StartsWith("https:", StringComparison.OrdinalIgnoreCase)))
        {
            int end = uri.AsSpan().IndexOfAny('?', '#');
            if (end < 0) end = uri.Length;
            string slashes = uri[..end].Replace('\\', '/') + uri[end..];
            if (Uri.TryCreate(slashes, UriKind.Absolute, out parsed)) uri = slashes;
        }
        string address = parsed != null
            && uri.AsSpan().TrimStart(" \t\r\n").StartsWith(parsed.Scheme + ":", StringComparison.OrdinalIgnoreCase) ? parsed.AbsoluteUri : uri;
        action["URI"] = new PdfString(System.Text.Encoding.ASCII.GetBytes(LinkAddress.Encode(address)));
        return action;
    }

    /// <summary>Makes a rectangle of the page a clickable link to a place on another page of this document.</summary>
    /// <param name="area">The area that is clicked, measured on the page as it is shown.</param>
    /// <param name="target">The page the link leads to: a page of this document.</param>
    /// <param name="targetTop">Distance from the top of that page, as it is shown, to scroll to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="target"/> belongs to another document.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A number of the area, or <paramref name="targetTop"/>, is infinite, not a number, or beyond 6.81E+38 either way, the most that a place in a PDF comes to.</exception>
    public void AddLink(PdfRect area, PdfPage target, double targetTop = 0)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!ReferenceEquals(target.Document, Document))
            throw new ArgumentException($"The page belongs to another document. A link leads to a page of its own document: copy the page with {nameof(PdfDocument.ImportPages)}, which returns the copies, and link to the copy.", nameof(target));
        CheckLinkArea(area);
        GivenNumber.InFile(targetTop, "The place on the page that a link leads to", nameof(targetTop));
        using var turn = Document.TakeTurn();
        AddPageLink(area, null).SetTarget(target, targetTop);
    }

    private static void CheckLinkArea(PdfRect area)
    {
        foreach (double number in (ReadOnlySpan<double>)[area.X, area.Y, area.Width, area.Height])
            GivenNumber.InFile(number, "A number of the area of a link", nameof(area));
    }

    /// <summary>
    /// Puts a form field at a fixed place on the page, for whoever reads the document to fill in. The page can be one of a file that was opened; the field joins the
    /// form of the file. For a field in the text of a document that NuxPdf lays out, see <see cref="Layout.BlockContainer.AddTextField"/>.
    /// </summary>
    /// <param name="area">
    /// The field, measured on the page as it is shown. A check box or a radio button is as large as its lower side allows, in the middle. A
    /// text at 10 points, the size unless <see cref="Layout.FormField.TextStyle"/> has another, needs a field about 16 points high.
    /// </param>
    /// <param name="field">
    /// The field. Its <see cref="Layout.FormField.Label"/> is not drawn: screen readers say it, where the field has no
    /// <see cref="Layout.FormField.Description"/>. Its width and the space around it say nothing here.
    /// </param>
    /// <remarks>
    /// <para>
    /// The field is in <see cref="PdfDocument.Form"/> at once. The same object can be added to several pages: it is one field that shows in several places. The
    /// buttons of a radio group are one object each, with one name.
    /// </para>
    /// <para>
    /// In a document that has tags of NuxPdf (<see cref="PdfDocument.Structure"/>) the field gets one, after what was tagged before it. In a file
    /// that came with tags of its own it has none, as NuxPdf cannot add to them, so the file no longer meets PDF/UA.
    /// </para>
    /// <para>
    /// A field does not follow <see cref="PdfGraphics.Rotate(double)"/> or <see cref="PdfGraphics.Scale"/>. A value it starts with that has no room gives a warning of the kind
    /// <see cref="PdfWarningKind.FieldValueCut"/>, as after <see cref="PdfFormField.SetValue"/>.
    /// </para>
    /// <para>
    /// A field is over everything that is drawn on the page, before and after. <see cref="PdfForm.Flatten"/> puts its value over what was drawn before, and for that
    /// closes the drawing surfaces of the page (<see cref="Graphics"/>, <see cref="CreateGraphics"/>), as saving does.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="field"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A number of the area is not a number or beyond 2,147,483,647 either way, or the width or the height is not above 0.</exception>
    /// <exception cref="InvalidOperationException">
    /// The form has a field of this name already, or one with this name before a dot. Or the field starts with a value that is longer than its
    /// <see cref="Layout.TextField.MaxLength"/> or none of its <see cref="Layout.DropDown.Options"/>. Or the page was removed from its document. Nothing has been changed.
    /// </exception>
    /// <example>
    /// <code>
    /// // using NuxPdf; using NuxPdf.Layout;
    /// using var pdf = PdfDocument.Open("letter.pdf");
    /// pdf.Pages[0].AddField(new PdfRect(100, 600, 200, 20), new TextField("reference") { MaxLength = 12 });
    /// pdf.Form["reference"].SetValue("2027-0113");
    /// pdf.Save("letter-with-field.pdf");
    /// </code>
    /// </example>
    public void AddField(PdfRect area, Layout.FormField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        foreach (double number in (ReadOnlySpan<double>)[area.X, area.Y]) GivenNumber.Place(number, "A number of the area of a form field", nameof(area));
        foreach (double size in (ReadOnlySpan<double>)[area.Width, area.Height])
            if (GivenNumber.Place(size, "The width or the height of a form field", nameof(area)) <= 0)
                throw new ArgumentOutOfRangeException(nameof(area), size, PdfWarningLog.Say($"The area of a form field is {area.Width} points wide and {area.Height} points high, and both have to be above 0."));
        using var turn = Document.TakeTurn();
        Document.NewFields.AddTo(this, area, field);
    }

    /// <summary>Creates a link whose target is filled in later (for forward references).</summary>
    internal PendingLink AddPageLink(PdfRect area, string? description) => new(AddLinkAnnotation(area, description));

    internal sealed class PendingLink
    {
        public PdfRef Annot { get; }
        public PendingLink(PdfRef annot) => Annot = annot;
        public void SetTarget(PdfPage page, double top) => ((PdfDictionary)Annot.Value)["Dest"] = page.Destination(top);
    }
}

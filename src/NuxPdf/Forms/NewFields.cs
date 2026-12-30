using System.Text;
using NuxPdf.Layout;
using NuxPdf.Objects;

namespace NuxPdf;

/// <summary>
/// Makes the form fields that a program describes with a <see cref="FormField"/>. A field is an entry of the form with what it is, its
/// name and its value, and a widget beneath it for each place on a page. Text fields and drop-downs are drawn by the code that draws a field that is set
/// (<see cref="PdfFormField.SetValue"/>); check boxes and radio buttons have a drawing for each state.
/// </summary>
internal sealed class NewFields(PdfDocument doc)
{
    /// <summary>A field that was made here.</summary>
    private sealed class Made
    {
        public required PdfRef Ref;
        public required FormField First;
        /// <summary>The font of its style, whose fallback fonts draw what the one that people type in cannot write.</summary>
        public required PdfFontFamily Font;
        /// <summary>The objects of the program that it was made of.</summary>
        public readonly HashSet<FormField> Sources = new(ReferenceEqualityComparer.Instance);
        /// <summary>The values that its radio buttons have.</summary>
        public readonly HashSet<string> States = new(StringComparer.Ordinal);
        /// <summary>What it starts with, "" for nothing yet.</summary>
        public string Start = "";
        /// <summary>The widgets that show nothing yet, and a value that the ones before them do not show yet either.</summary>
        public readonly List<PdfDictionary> Undrawn = new();
        public string? NewValue = "";
        /// <summary>How many pages had been removed when <see cref="States"/> was right last.</summary>
        public int PagesGone;
        public bool Required, WasRequired, ReadOnly, InUnison, HasWords;
        public PdfDictionary Dict => (PdfDictionary)Ref.Value;
    }

    // By the entry of the form that each is. One that is no longer in the form is not asked for again.
    private readonly Dictionary<PdfDictionary, Made> _made = new(ReferenceEqualityComparer.Instance);
    private readonly List<Made> _unfinished = new();
    private readonly Dictionary<PdfFontFace, (string Name, PdfRef Font)> _fonts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(Type, double Width, double Height, bool On, PdfPen?, PdfColor?, int Turned), PdfRef> _looks = new();
    // The arrows of drop-downs, one for each color of a border.
    private readonly Dictionary<PdfColor, PdfRef> _arrows = new();

    /// <summary>Puts a field at a fixed place on a page.</summary>
    public void AddTo(PdfPage page, PdfRect area, FormField field)
    {
        if (!ReferenceEquals(doc.PageOf(page.Dict), page)) throw new InvalidOperationException("A form field cannot be added to a page that was removed from its document. Add it to a page the document has.");
        var style = field.TextStyle.ApplyTo(new ResolvedStyle(PdfFontFamily.Arimo, 10, PdfColor.Black, false, false, false));
        string? says = field.Description ?? field.Label;
        var widget = Place(page, area, field, style, (field as TextField)?.Alignment ?? TextAlignment.Left, field is RadioButton ? null : says, says, refuseAnother: true, out _);
        // What draws on a page need not use tags, but a field has to have one in a document that is to be PDF/UA.
        var tags = doc.PdfUA != PdfUALevel.None && !doc.HasForeignStructure ? doc.Structure : doc.OwnStructure;
        if (OnThePage(field)) Draw(page.FieldGraphics(), area, field);
        tags?.Root.AddChild("Form").AddAnnotation(page, widget);
        Finish();
    }

    /// <summary>Puts a field on a page. <see cref="Finish"/> gives it its value and its drawing, once all its places are there.</summary>
    /// <param name="page">The page.</param>
    /// <param name="area">The place on the page as it is shown.</param>
    /// <param name="field">What the program said of the field.</param>
    /// <param name="style">The style of its text.</param>
    /// <param name="alignment">Where its text stands.</param>
    /// <param name="says">What a screen reader says of the field, or null for its name.</param>
    /// <param name="ofButton">What it says of this radio button, or null for its value.</param>
    /// <param name="refuseAnother">Whether another object that has the name of a field is refused.</param>
    /// <param name="another">Whether another object made the field of this name, where that is no radio button of the same group.</param>
    /// <returns>The widget.</returns>
    /// <exception cref="InvalidOperationException">The field cannot be made as it is, or beside the others. Nothing has been changed.</exception>
    public PdfRef Place(PdfPage page, PdfRect area, FormField field, ResolvedStyle style, TextAlignment alignment, string? says, string? ofButton, bool refuseAnother, out bool another)
    {
        string shown = PdfForm.Cut(field.Name);
        if (field.Fault() is { } fault) throw new InvalidOperationException($"The form field \"{shown}\" {fault}");
        var there = doc.OwnForm;
        var known = there?.FindField(field.Name);
        var made = known is null ? null : _made.GetValueOrDefault(known.Dict);
        // A button that went with a removed page leaves its value free. The buttons that are left are asked only where that can be.
        if (field is RadioButton asked && made is { First: RadioButton } && made.PagesGone != doc.PagesRemoved.Count && made.States.Contains(asked.Value))
        {
            made.States.IntersectWith(known!.States);
            made.PagesGone = doc.PagesRemoved.Count;
        }
        another = made is not null && !made.Sources.Contains(field) && !(field is RadioButton button && made.First is RadioButton && !made.States.Contains(button.Value));
        if (known is not null && (field is SignatureField || made is null && known.Type == PdfFieldType.Signature))
            throw new InvalidOperationException($"The form of the document has a field \"{shown}\" already, and a signature field is the only one of its name and has one place. Give each field an object and a name of its own.");
        if (known is not null) RequireSameField(made, known, field, shown, refuseAnother && another);
        else if (there?.WhyNoNew(field.Name) is { } why) throw new InvalidOperationException($"A form field cannot be named \"{shown}\": {why}. Give it another name.");
        if (field is SignatureField signs) return PlaceSignature(page, area, signs, says);
        // What a font file can still refuse is asked for before anything is changed.
        var font = field.IsButton ? default : FontFor(style);

        var form = made is null ? doc.FormForNewFields() : there!;
        var widget = Widget(page, area, field);
        var reference = new PdfRef(widget);
        if (field.IsButton)
        {
            string on = field is RadioButton one ? one.Value : CheckBox.On;
            double w = widget.GetArray("Rect")!.Number(2) - widget.GetArray("Rect")!.Number(0), h = widget.GetArray("Rect")!.Number(3) - widget.GetArray("Rect")!.Number(1);
            widget["AP"] = new PdfDictionary { ["N"] = new PdfDictionary { [on] = Look(field, w, h, true, page.Rotation), ["Off"] = Look(field, w, h, false, page.Rotation) } };
            widget.Set("AS", "Off");
            // For a viewer that draws the fields anew, as one does that is asked to (/NeedAppearances): without this it has no font for the mark.
            widget["DA"] = new PdfString("/ZaDb 0 Tf 0.1 0.1 0.1 rg"u8.ToArray());
            if (!FontsOf(form).ContainsKey("ZaDb"))
                FontsOf(form)["ZaDb"] = new PdfRef(new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("ZapfDingbats") });
        }
        else
        {
            string N(double v) => PdfNumber.Format(v);
            // A size of 0 stands for one that the viewer chooses, and no size is written with more than four decimals.
            widget["DA"] = new PdfString(Encoding.Latin1.GetBytes($"{N(style.Color.R)} {N(style.Color.G)} {N(style.Color.B)} rg /{NameOf(font, form)} {N(Math.Max(style.Size, 0.01))} Tf"));
            if (field is DropDown)
            {
                var color = field.Border?.Color ?? PdfColor.FromGray(0.33);
                if (!_arrows.TryGetValue(color, out var arrow)) _arrows[color] = arrow = PdfFormField.ArrowIn(color);
                PdfFormField.StartWithArrow(widget, arrow);
            }
            // A drop-down where text begins at the right: each option stands where it begins, as nothing is said.
            if (field is not DropDown || alignment != TextAlignment.Right) widget.Set("Q", alignment switch { TextAlignment.Center => 1L, TextAlignment.Right => 2L, _ => 0L });
        }

        if (made is null)
        {
            var dict = new PdfDictionary();
            dict.Set("FT", field switch { TextField => "Tx", DropDown => "Ch", _ => "Btn" });
            made = new Made { Ref = new PdfRef(dict), First = field, Font = style.Font, PagesGone = doc.PagesRemoved.Count };
            form.Add(made.Ref, field.Name);
            dict.SetText("TU", field.Name);
            foreach (string key in new[] { "DA", "Q" }) if (!field.IsButton && widget[key] is { } said) dict[key] = said;
            dict["Kids"] = new PdfArray();
            _made[dict] = made;
        }
        if (!made.HasWords && says is not null)
        {
            made.HasWords = true;
            made.Dict.SetText("TU", says);
        }
        // Some viewers read it of the widget alone.
        widget.SetText("TU", field is RadioButton its ? ofButton ?? its.Value : says ?? field.Name);
        widget["Parent"] = made.Ref;
        made.Dict.GetArray("Kids")!.Add(reference);
        page.AddAnnotation(reference);
        // Also a further place of a field: what is known of the pages that each field is on is no longer all.
        doc.FieldTreeChanges++;
        page.HasNewFields = true;
        if ((field is RadioButton ? ofButton : says) is null) page.FieldWithoutWords ??= field;

        made.Sources.Add(field);
        made.InUnison |= field is RadioButton same && !made.States.Add(same.Value);
        made.Required |= field.IsRequired;
        made.ReadOnly |= field.IsReadOnly;
        // What the program has set since the same start was given stays.
        if (field.Start.Length > 0 && field.Start != made.Start && Now(made, known).Length == 0) made.Start = made.NewValue = field.Start;
        if (made.Undrawn.Count == 0) _unfinished.Add(made);
        made.Undrawn.Add(widget);
        return reference;
    }

    /// <summary>Puts an empty signature field on a page. It is one object with its place there: some viewers find no signature where they are two.</summary>
    private PdfRef PlaceSignature(PdfPage page, PdfRect area, SignatureField field, string? says)
    {
        var form = doc.FormForNewFields();
        doc.BeforeSignatureField();
        var widget = Widget(page, area, field);
        var reference = new PdfRef(widget);
        widget.Set("FT", "Sig");
        widget.Set("F", 132L); // printed, and not to be moved
        if (field.IsRequired) widget.Set("Ff", 2L);
        widget.SetText("TU", says ?? field.Name);
        var rect = widget.GetArray("Rect")!;
        widget["AP"] = new PdfDictionary { ["N"] = Look(field, rect.Number(2) - rect.Number(0), rect.Number(3) - rect.Number(1), false, page.Rotation) };
        form.Add(reference, field.Name);
        page.AddAnnotation(reference);
        doc.FieldTreeChanges++;
        page.HasNewFields = true;
        if (says is null) page.FieldWithoutWords ??= field;
        // The file has signature fields (ISO 32000-1, table 219). That it may only be added to is said once one is signed.
        form.Dictionary.Set("SigFlags", form.Dictionary.GetInt("SigFlags") | 1);
        if (doc.AfterSignatureField(field.Name, field.LocksForm) is { } locks) widget["Lock"] = locks;
        return reference;
    }

    /// <summary>The value of a field at this moment, "" for none: what it is to start with, where it does not have that yet.</summary>
    private static string Now(Made made, PdfFormField? field) => made.NewValue ?? (field?.Value is { } value and not "Off" ? value : "");

    /// <summary>Refuses a field that cannot be one with the field that has its name.</summary>
    private static void RequireSameField(Made? made, PdfFormField known, FormField field, string shown, bool refused)
    {
        if (made is null)
            throw new InvalidOperationException($"The form of the document has a field \"{shown}\" already that was not made here. Give the new one another name, or set that one with {nameof(PdfFormField)}.{nameof(PdfFormField.SetValue)}.");
        var first = made.First;
        string? differs = first.GetType() != field.GetType() ? $"one is a {first.GetType().Name} and one a {field.GetType().Name}"
            : ReferenceEquals(first, field) ? null
            : first is TextField a && field is TextField b ? a.MaxLength != b.MaxLength ? $"they differ in {nameof(TextField.MaxLength)}" : a.Lines > 1 != b.Lines > 1 ? $"one has one line and one has several" : null
            : first is DropDown c && field is DropDown d && !c.Options.SequenceEqual(d.Options) ? $"they differ in {nameof(DropDown.Options)}" : null;
        if (differs is not null) throw new InvalidOperationException($"Two form fields have the name \"{shown}\", which makes them one field, and {differs}. Give each a name of its own.");
        // What counts is the value that the field has now, which the program can have set since.
        string has = Now(made, known);
        if (field.Start.Length > 0 && has.Length > 0 && has != field.Start && made.Start != field.Start)
            throw new InvalidOperationException(field is RadioButton ? $"Two radio buttons of the group \"{shown}\" are chosen at the start, \"{PdfForm.Cut(has)}\" and \"{PdfForm.Cut(field.Start)}\", and a group has one at most. Set {nameof(RadioButton.IsChecked)} of one of them alone."
                : $"Two form fields have the name \"{shown}\", which makes them one field, and they start with different values, \"{PdfForm.Cut(has)}\" and \"{PdfForm.Cut(field.Start)}\". Give each a name of its own.");
        if (refused)
            throw new InvalidOperationException(field is RadioButton { Value: var twice } ? $"The group \"{shown}\" has a radio button with the value \"{PdfForm.Cut(twice)}\" already, made of another object. Give each button of a group a value of its own. For one that shows in several places, add the same object again."
                : $"The document has a form field \"{shown}\" already, made of another object. Give each field a name of its own. For one field that shows in several places, add the same object again.");
    }

    /// <summary>
    /// Gives the fields that were placed since the last call their values, and draws them. Returns those that start with a
    /// value that does not show in full or cannot be drawn, each by its name, with the reason of the second or null.
    /// </summary>
    public List<(string Name, string? NotDrawn)> Finish()
    {
        var unshown = new List<(string, string?)>();
        foreach (var made in _unfinished)
        {
            var field = doc.OwnForm!.FindField(made.First.Name)!;
            var dict = made.Dict;
            long flags = (made.ReadOnly ? 1 : 0) | (made.Required ? 2 : 0) | made.First switch
            {
                TextField { Lines: > 1 } => 1 << 12,
                DropDown => 1 << 17,
                // A click on the button that is chosen leaves it chosen. Buttons of one value are on together, as in a header row that is repeated.
                RadioButton => 1 << 15 | 1 << 14 | (made.InUnison ? 1 << 25 : 0),
                _ => 0,
            };
            if (flags != 0) dict.Set("Ff", flags);
            if (made.First is TextField { MaxLength: { } most }) dict.Set("MaxLen", (long)most);
            if (made.First is DropDown list && (made.NewValue is not null || made.Required && !made.WasRequired)) dict["Opt"] = new PdfArray(list.OptionsInFile(made.Required).Select(PdfString.FromText));

            // What the program has set since stays.
            string value = made.NewValue ?? field.Value ?? "";
            if (made.First.IsButton)
            {
                if (value.Length == 0 && made.First is CheckBox) value = "Off";
                if (value.Length > 0) dict.Set("V", value);
                foreach (var widget in made.NewValue is null ? made.Undrawn : field.Widgets())
                    widget.Set("AS", value.Length > 0 && widget.GetDict("AP")!.GetDict("N")!.ContainsKey(value) ? value : "Off");
            }
            else
            {
                field.Show(value, made.NewValue is null ? made.Undrawn : null, made.Font);
                string? notDrawn = made.Undrawn.Select(doc.ValuesNotDrawn.Of).FirstOrDefault(message => message is not null);
                if (notDrawn is not null || doc.CutValues.Has(dict)) unshown.Add((made.First.Name, notDrawn));
            }
            made.Undrawn.Clear();
            (made.NewValue, made.WasRequired) = (null, made.Required);
        }
        _unfinished.Clear();
        return unshown;
    }

    /// <summary>What a widget has whatever its field is: its place, its border and its background.</summary>
    private static PdfDictionary Widget(PdfPage page, PdfRect area, FormField field)
    {
        var widget = new PdfDictionary();
        widget.Set("Type", "Annot");
        widget.Set("Subtype", "Widget");
        widget["Rect"] = page.AnnotationRect(area);
        widget.Set("F", 4L);
        widget["P"] = page.Ref;
        var look = new PdfDictionary();
        if (page.Rotation != 0) look.Set("R", (long)page.Rotation);
        if (field is TextField or DropDown or SignatureField && field.Background is { } back) look["BG"] = ColorOf(back);
        // Viewers that draw the border themselves draw a square one, also around a radio button: its ring is in its drawing and on the page.
        var border = field is RadioButton ? null : field.Border;
        var style = new PdfDictionary();
        style.Set("W", border is null ? 0 : WidthOf(border));
        if (border is not null)
        {
            look["BC"] = ColorOf(border.Color);
            style.Set("S", border.Dashes.Length > 0 ? "D" : "S");
            if (border.Dashes.Length > 0) style["D"] = new PdfArray(border.Dashes.ToArray());
        }
        widget["BS"] = style;
        // The mark of a viewer that draws the button itself, by its place in the font ZapfDingbats: a tick and a dot.
        if (field.IsButton) look.SetText("CA", field is CheckBox ? "4" : "l");
        widget["MK"] = look;
        return widget;
    }

    private static PdfArray ColorOf(PdfColor color) => new(color.R, color.G, color.B);

    // A pen of the width 0 draws the thinnest line there is. As the width of a border 0 stands for none.
    private static double WidthOf(PdfPen pen) => Math.Max(pen.Width, 0.1);

    // ---- fonts ----------------------------------------------------------------------------------------

    /// <summary>The fonts of the form, as an object of their own: the drawings of the fields have them in common.</summary>
    private static PdfDictionary FontsOf(FormAsRead form)
    {
        var resources = form.Dictionary.GetOrCreateDict("DR");
        var fonts = resources.GetOrCreateDict("Font");
        if (resources["Font"] is PdfDictionary) resources["Font"] = new PdfRef(fonts);
        if (form.Dictionary["DR"] is PdfDictionary) form.Dictionary["DR"] = new PdfRef(resources);
        return fonts;
    }

    /// <summary>The font that people type in for a style: that of the style where it can be embedded for it, and else the built-in Arimo, as bold and as italic.</summary>
    private (PdfFontFace Face, string Name, PdfRef Font) FontFor(ResolvedStyle style)
    {
        var face = style.ToFont().Face.Loaded;
        if (face is not (Fonts.StandardFontFace or Fonts.TrueTypeFontFace { CanBeTypedIn: true })) face = PdfFontFamily.Arimo.Get(style.Bold, style.Italic).Loaded;
        if (!_fonts.TryGetValue(face, out var known))
        {
            PdfRef font;
            if (face is Fonts.TrueTypeFontFace own)
            {
                font = new PdfRef(own.ForTyping(out int left));
                doc.CheckWeight(own);
                doc.LeftForTyping(own, left);
            }
            else font = doc.BindFace(face).Ref;
            _fonts[face] = known = (new string(face.Name.Where(char.IsAsciiLetterOrDigit).ToArray()), font);
        }
        return (face, known.Name, known.Font);
    }

    /// <summary>The name that the font has in the form, which it is given where it has none. A form of a file can have the name for a font of its own.</summary>
    private string NameOf((PdfFontFace Face, string Name, PdfRef Font) font, FormAsRead form)
    {
        var fonts = FontsOf(form);
        string name = font.Name;
        for (int n = 2; fonts[name] is { } other && !ReferenceEquals(other, font.Font); n++) name = font.Name + "_" + n;
        fonts[name] = font.Font;
        _fonts[font.Face] = (name, font.Font);
        return name;
    }

    // ---- drawings -------------------------------------------------------------------------------------

    /// <summary>Whether a part of the field is drawn on the page beneath it: see <see cref="Draw"/>.</summary>
    public static bool OnThePage(FormField field) => field is RadioButton;

    /// <summary>Draws the ring of a radio button on the page, which some viewers lose when they draw the button themselves. In a tagged document it is decoration.</summary>
    public void Draw(PdfGraphics g, PdfRect area, FormField field)
    {
        bool tagged = doc.OwnStructure is not null;
        if (tagged) g.BeginArtifact();
        var (pen, side) = PenIn(field, Math.Min(area.Width, area.Height));
        double across = side - (pen?.Width ?? 0);
        g.DrawEllipse(pen, field.Background, area.X + (area.Width - across) / 2, area.Y + (area.Height - across) / 2, across, across);
        if (tagged) g.EndMarkedContent();
    }

    /// <summary>The pen of a button with a side of this length: never so wide that nothing is left inside.</summary>
    private static (PdfPen? Pen, double Side) PenIn(FormField field, double side) => (field.Border is { } pen && pen.Width > side / 4 ? pen with { Width = side / 4 } : field.Border, side);

    /// <summary>The drawing of a check box or a radio button in one of its states. Those that look the same have one in common.</summary>
    private PdfRef Look(FormField field, double w, double h, bool on, int turned)
    {
        (w, h) = (Math.Round(w, 3), Math.Round(h, 3));
        // It is laid out upright, and turned as the page is.
        if (turned is 90 or 270) (w, h) = (h, w);
        var key = (field.GetType(), w, h, on, field.Border, field.Background, turned);
        if (_looks.TryGetValue(key, out var known)) return known;
        string N(double v) => PdfNumber.Format(v);
        var (pen, s) = PenIn(field, Math.Min(w, h));
        double line = pen?.Width ?? 0, x = (w - s) / 2, y = (h - s) / 2;
        var sb = new StringBuilder("q ");
        if (field.Background is { } b) sb.Append($"{N(b.R)} {N(b.G)} {N(b.B)} rg ");
        if (pen is not null) sb.Append($"{N(pen.Color.R)} {N(pen.Color.G)} {N(pen.Color.B)} RG {N(line)} w ");
        if (pen?.Dashes.Length > 0) sb.Append('[').Append(string.Join(' ', pen.Dashes.ToArray().Select(N))).Append("] 0 d ");
        if (field is RadioButton) Circle((s - line) / 2);
        else if (field is SignatureField) sb.Append($"{N(line / 2)} {N(line / 2)} {N(w - line)} {N(h - line)} re");
        else sb.Append($"{N(x + line / 2)} {N(y + line / 2)} {N(s - line)} {N(s - line)} re");
        sb.Append((field.Background, pen) switch { (null, null) => " n ", (null, _) => " S ", (_, null) => " f ", _ => " B " });
        if (pen?.Dashes.Length > 0) sb.Append("[] 0 d ");
        if (on && field is RadioButton)
        {
            sb.Append("0.1 0.1 0.1 rg ");
            Circle(s * 0.25);
            sb.Append(" f ");
        }
        else if (on) sb.Append($"0.1 0.1 0.1 RG {N(s * 0.13)} w 1 J 1 j {N(x + s * 0.24)} {N(y + s * 0.5)} m {N(x + s * 0.43)} {N(y + s * 0.29)} l {N(x + s * 0.77)} {N(y + s * 0.73)} l S ");
        return _looks[key] = PdfFormField.Finish(sb.Append('Q'), w, h, null, turned);

        void Circle(double r)
        {
            double cx = w / 2, cy = h / 2, k = r * 0.5523;
            sb.Append($"{N(cx + r)} {N(cy)} m {N(cx + r)} {N(cy + k)} {N(cx + k)} {N(cy + r)} {N(cx)} {N(cy + r)} c {N(cx - k)} {N(cy + r)} {N(cx - r)} {N(cy + k)} {N(cx - r)} {N(cy)} c ");
            sb.Append($"{N(cx - r)} {N(cy - k)} {N(cx - k)} {N(cy - r)} {N(cx)} {N(cy - r)} c {N(cx + k)} {N(cy - r)} {N(cx + r)} {N(cy - k)} {N(cx + r)} {N(cy)} c h");
        }
    }
}

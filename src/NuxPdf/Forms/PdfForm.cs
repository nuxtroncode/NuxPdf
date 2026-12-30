using System.Diagnostics.CodeAnalysis;
using System.Text;
using NuxPdf.Fonts;
using NuxPdf.Objects;
// The options that were read of choice fields, by the array of the file that has them (/Opt).
using OptionLists = System.Collections.Generic.Dictionary<NuxPdf.Objects.PdfArray, NuxPdf.OptionList>;

namespace NuxPdf;

/// <summary>
/// What kind of form field a <see cref="PdfFormField"/> is, which decides what <see cref="PdfFormField.SetValue"/>
/// takes. Later versions may have more: give a <c>switch</c> a default.
/// </summary>
public enum PdfFieldType
{
    /// <summary>
    /// The file does not say what the field is, or names a kind the PDF format does not have. It cannot be given a
    /// value.
    /// </summary>
    Unknown,
    /// <summary>A field that text is typed into. <see cref="PdfFormField.SetValue"/> takes the text.</summary>
    Text,
    /// <summary>A box that is on or off: <see cref="PdfFormField.SetChecked"/> sets it.</summary>
    CheckBox,
    /// <summary>
    /// A group of buttons of which one is on. <see cref="PdfFormField.SetValue"/> takes the name of one of its
    /// <see cref="PdfFormField.States"/>.
    /// </summary>
    RadioGroup,
    /// <summary>A button that starts an action in a viewer. It has no value and cannot be given one.</summary>
    PushButton,
    /// <summary>
    /// A drop-down or a list. <see cref="PdfFormField.SetValue"/> takes the value of one of its
    /// <see cref="PdfFormField.Options"/>.
    /// </summary>
    Choice,
    /// <summary>A place for a digital signature. NuxPdf does not sign, so it cannot be given a value.</summary>
    Signature,
}

/// <summary>The interactive form (AcroForm) of a document.</summary>
/// <remarks>
/// A document without a form has one with no <see cref="Fields"/>. Nothing of it is in the file: asking for it, setting
/// <see cref="Font"/> and <see cref="Flatten"/> leave the document as it is. It is the same object for as long as the document is
/// there, and has the fields that the document has at the time, whether they come with a page that is imported, are added or go.
/// <para>
/// A fault in the form of a file is added to <see cref="PdfDocument.Warnings"/> when it is read, and thrown as a
/// <see cref="PdfFormatException"/> where the file was opened with <see cref="PdfOpenOptions.Strict"/>: two
/// fields of one name when <see cref="PdfDocument.Form"/> is first used, and a fault in what a field is drawn by when
/// the field is set or the form is flattened.
/// </para>
/// <para>
/// A form can stand in a file twice: as fields, which are what is here, and as an XFA form (<c>/XFA</c>), from which
/// some viewers show it. NuxPdf does not read the XFA form. It keeps it while the form is only read, and takes it out,
/// with a warning of the kind <see cref="PdfWarningKind.XfaFormRemoved"/>, when a field is set, goes with its page or
/// comes with an imported one: the XFA form would show what was there before. A form that is there only as XFA has no
/// fields here, and a warning of the kind <see cref="PdfWarningKind.XfaFormNotRead"/> says so. It is kept, as what was
/// filled in is in it alone.
/// </para>
/// </remarks>
public sealed class PdfForm
{
    private readonly PdfDocument _doc;

    internal PdfForm(PdfDocument doc) => _doc = doc;

    /// <summary>
    /// The fields of the form, none for a document without one. Entries of the file that have one name and one type are one field here, as they are
    /// to a viewer: see <see cref="PdfFormField.SetValue"/>. A field that was only on pages that have been removed
    /// (<see cref="PdfDocument.RemovePage"/>) is not among them: it is not saved either.
    /// </summary>
    public IReadOnlyList<PdfFormField> Fields => _doc.FormNow?.Fields ?? [];

    /// <summary>
    /// Looks a field up by its full name and returns null when the form has no such field, where the indexer throws.
    /// </summary>
    /// <param name="name">The name of the field, with the names of its parents before it and dots between them:
    /// "address.city". Upper and lower case differ.</param>
    /// <example>
    /// <code>
    /// // using NuxPdf;
    /// var pdf = PdfDocument.Open("form.pdf");
    /// // Null too when the file has no form.
    /// if (pdf.Form.FindField("name") is { } field) field.SetValue("Ada Lovelace");
    /// pdf.Save("filled.pdf");
    /// </code>
    /// </example>
    public PdfFormField? FindField(string name) => _doc.FormNow?.FindField(name);

    /// <summary>Gets a field by its fully qualified name (parent and child names joined with dots).</summary>
    /// <exception cref="KeyNotFoundException">The form has no such field, or the document has no form fields.</exception>
    public PdfFormField this[string name] => FindField(name) ?? throw (_doc.FormNow is { } form ? form.NoSuchField(name)
        : new KeyNotFoundException($"There is no field named '{(name is null ? "" : Cut(name))}': the PDF has no form fields. {nameof(FindField)} gives null instead of throwing."));

    /// <summary>
    /// The font for values that the font of a field cannot write, or null for none: a program that fills in names in Japanese or Thai gives one here
    /// that has their characters.
    /// </summary>
    /// <remarks>
    /// <para><see cref="PdfFormField.SetValue"/> and <see cref="Flatten"/> draw a value in the font of the field where that can write all of it. Where it cannot, they
    /// take this font, in bold or italic as the font of the field is; then those of <see cref="PdfFontFamily.WithFallback"/>, one after the other; then the built-in font. The
    /// first that has every character draws the whole value. Where none has, each character is drawn in the first that has it.</para>
    /// <para>Set it before the values. The font is embedded with the characters that are used and with the letters of the European languages it has. What a viewer
    /// draws when somebody types other characters into the field later is up to the viewer.</para>
    /// <para>A font may say that it must not be embedded in a document that is edited. <see cref="PdfFormField.SetValue"/> passes over it, as the form can still be filled in, and
    /// <see cref="Flatten"/> does not.</para>
    /// <para>Text from right to left, as Arabic, and scripts whose letters are put together, as Hindi, are not drawn in this font either.</para>
    /// </remarks>
    public PdfFontFamily? Font { get; set; }

    /// <summary>
    /// Turns every field into ordinary page content and removes the form, so the values can no longer
    /// be edited and look the same in every viewer. Without a form it does nothing.
    /// </summary>
    /// <remarks>
    /// A field that has an appearance is drawn with it, whoever made it and whatever the file says of its age
    /// (<c>/NeedAppearances</c>). A text field, drop-down or list that has a value and no appearance, as after
    /// <see cref="PdfFormField.SetValue"/> could not draw one, is drawn here: in its own font where that font is
    /// certain to show every character, and else in <see cref="Font"/> or, where that font is of a family of text that NuxPdf knows, in the
    /// built-in font for that family (Arimo, Tinos or Cousine, bold or italic as the font's name or description
    /// says), which is embedded once for the document. A field that no font can draw is refused, as below.
    /// A field that is turned by quarter turns (<c>/MK /R</c>) is drawn turned, one with a box for each character
    /// with each in the middle of its box, and lines that begin or end with spaces as they are wrapped.
    /// <see cref="PdfFormField.SetValue"/> draws them so too.
    /// The form is removed whole, with an XFA form that is beside the fields (<c>/XFA</c>): the pages show the values the
    /// fields have. The fields leave the document with their values, whatever refers to them, so the value of a password
    /// field or a hidden one is not saved, unless something else in the file has it as the same object, by an entry
    /// of the format or in a part of the file that is not looked into so closely. What is drawn stays in the page as it is drawn: of a value that is
    /// cut off at the edge of its field (<see cref="PdfWarningKind.FieldValueCut"/>), the rest can still be read out of the file.
    /// In a tagged file the drawing of a field takes the place of the field in its tag.
    /// </remarks>
    /// <exception cref="PdfNotSupportedException">
    /// A field has a value and no appearance, and NuxPdf cannot draw it so that it is certain to come out right.
    /// The message names such fields, ten at most, and says why. Or the appearance of a widget would be placed on its
    /// page with a number beyond 2,147,483,647 either way. Or pages list the same fields and annotations over and over, more than
    /// a million times. Or the file has its form only as an XFA form
    /// (<c>/XFA</c>), so that what was filled in would be lost. Nothing has been changed.
    /// </exception>
    /// <exception cref="PdfFormatException">
    /// The document was opened with <see cref="PdfOpenOptions.Strict"/>, and what a field would be drawn by has a
    /// fault that is read only now, as for <see cref="PdfFormField.SetValue"/>; or what a page that has annotations
    /// names as its content (<c>/Contents</c>) is not a stream or an array of streams, which is looked at
    /// here because the fields are drawn onto their pages; or something else that a save of the document needs is
    /// damaged, as all of it is searched for the fields. Or, with Strict or without, the values to be drawn are stored as streams
    /// that unpack to more together than <see cref="PdfOpenOptions.MaxDecodedSize"/> allows. Nothing has been changed.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A field is to be drawn in a built-in font, and the assembly NuxPdf.Fonts, which holds the built-in fonts, is
    /// not deployed with the program. Nothing has been changed.
    /// </exception>
    public void Flatten()
    {
        using var turn = _doc.TakeTurn();
        _doc.FormNow?.Flatten();
    }

    /// <summary>See <see cref="FormAsRead.Cut"/>.</summary>
    internal static string Cut(string name, int most = 60) => FormAsRead.Cut(name, most);
}

/// <summary>
/// The form of a document as it was read from its form dictionary. It is read anew after an import, and is gone when the form is.
/// What a program has is the <see cref="PdfForm"/> of the document, which asks the one there is at the time.
/// </summary>
internal sealed partial class FormAsRead
{
    private readonly PdfDictionary _acro;
    private List<PdfFormField> _fields = new();
    // What a program gets: it shows the list as it is, and cannot be made into one that changes it.
    private System.Collections.ObjectModel.ReadOnlyCollection<PdfFormField> _fieldsShown;
    // Every field entry of the file, in its order: Fields has those of one name and type once.
    private readonly List<PdfFormField> _entries = new();
    // The first field of each name.
    private readonly Dictionary<string, PdfFormField> _named = new(StringComparer.Ordinal);

    private readonly PdfDocument _doc;

    // What has been made of an object of the file that many fields share, such as a font: each is read once.
    private readonly Dictionary<object, object?> _read = new(ReferenceEqualityComparer.Instance);

    internal T? Once<T>(object shared, Func<T?> read) where T : class
    {
        if (!_read.TryGetValue(shared, out object? known)) _read[shared] = known = read();
        return (T?)known;
    }

    /// <summary>What fields share, while the form is flattened or a field is set: nothing is changed between. Else null.</summary>
    internal FieldShares? Shares;

    /// <summary>The long lists of options that SetValue read, and what was drawn of the texts in them.</summary>
    internal readonly KnownOptions Known = new();

    // The resources (/DR) that are part of something else in the file, each as an object of its own.
    private readonly Dictionary<PdfDictionary, PdfRef> _resources = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The resources of the form or of a field for a drawing. Every drawing names them, and they can hold any number of
    /// fonts: they are in the file once for all drawings, and not once in each. A few names and references are written with
    /// each: an object of their own would take as much.
    /// </summary>
    internal PdfObject? ResourcesOf(PdfDictionary holder)
    {
        if (holder["DR"] is not PdfDictionary own || PdfDocument.IsShort(own)) return holder["DR"];
        if (!_resources.TryGetValue(own, out var one)) _resources[own] = one = new PdfRef(own);
        return one;
    }

    /// <summary>The "on" states of buttons that share a long list of drawings.</summary>
    internal readonly KnownStates States = new();

    /// <summary>The texts of the long values of the fields.</summary>
    internal readonly FieldTexts Texts = new();

    // The built-in faces that Flatten draws fields in that their own fonts cannot draw: each with the document's font
    // for it, one dictionary of resources for all its fields, and how many glyphs the font had before.
    private readonly Dictionary<PdfFontFace, (FontBinding Binding, PdfRef Resources, int Mark)> _builtIn = new();

    internal (FontBinding Binding, PdfRef Resources) BuiltIn(PdfFontFace face)
    {
        if (!_builtIn.TryGetValue(face, out var bound))
        {
            var binding = _doc.BindFace(face);
            _builtIn[face] = bound = (binding, new PdfRef(new PdfDictionary { ["Font"] = new PdfDictionary { ["NuxF"] = binding.Ref } }), binding.Mark());
        }
        return (bound.Binding, bound.Resources);
    }

    /// <summary>
    /// For a Flatten that is refused: each font a built-in face drew in is given back the glyphs it had, so that the
    /// document saves as if Flatten had not been called. A font the document did not have before is left without
    /// glyphs, and nothing that is saved leads to it.
    /// </summary>
    private void TakeBackBuiltIn()
    {
        foreach (var (binding, _, mark) in _builtIn.Values) binding.Forget(mark);
        _builtIn.Clear();
        _chosen.Clear();
    }

    /// <summary>How a test loads a built-in family in place of the assembly NuxPdf.Fonts, as one that is missing.</summary>
    internal Func<string, PdfFontFamily>? LoadFamily;

    /// <summary>Lists Thai and Lao where marks of a drawn value run into one another: the text of a field is no more fitted together than that of a page.</summary>
    internal void CheckMarks(PdfFormField field, PdfFontFace face, List<string> lines) => _doc.CheckMarksOfField(face, lines, Cut(field.Name));

    /// <summary>What a field's Plan gives for a widget that is drawn in a built-in font once no field is refused.</summary>
    internal readonly PdfRef InBuiltIn = new(PdfNull.Instance);

    // The built-in font chosen for a default appearance and a font of the form, or null where none stands in for it.
    // Kept for one Flatten, as what it holds comes from _builtIn.
    private readonly Dictionary<object, Dictionary<object, object?>> _chosen = new(ReferenceEqualityComparer.Instance);

    internal Dictionary<object, object?> ChosenFor(PdfString da)
    {
        if (!_chosen.TryGetValue(da, out var of)) _chosen[da] = of = new(ReferenceEqualityComparer.Instance);
        return of;
    }

    /// <summary>
    /// Where a widget that <see cref="PdfFormField.SetValue"/> drew in a built-in font has the default appearance it had before (/DA). Its own names the
    /// built-in font until the field is set again, so that a viewer that draws the field anew has a font for the value. It is in the drawing itself, as a
    /// list of properties among the resources (/Properties), which is where the format lets a program keep data of its own (ISO 32000-1, 14.6.2): without an
    /// entry where the widget had none. It goes with the drawing: a field that another program drew anew stays as that one left it.
    /// </summary>
    private const string Before = "DefaultAppearanceBefore";
    /// <summary>The key of the widget that earlier versions kept it under, or false for none. It is read, and goes when the field is set.</summary>
    private const string OldBefore = "XXNuxPdfDA";

    /// <summary>Whether a widget has the default appearance from before its built-in font beside its own, and that one, or null where it had none.</summary>
    internal static bool KeepsBefore(PdfDictionary widget, out PdfString? before)
    {
        var kept = KeptIn(PropertiesOf(widget));
        before = (kept is null ? widget.Get(OldBefore) : kept.Get("DA")) as PdfString;
        return kept is not null || widget.ContainsKey(OldBefore);
    }

    /// <summary>What <see cref="Keep"/> wrote into a list of properties, or null. What another program has under the name says something else.</summary>
    private static PdfDictionary? KeptIn(PdfDictionary? properties) =>
        properties?.Get(Before) is PdfDictionary kept && kept.Entries.Count == (kept.Get("DA") is PdfString ? 1 : 0) ? kept : null;

    private static PdfDictionary? PropertiesOf(PdfDictionary widget) => (widget.GetDict("AP")?.Get("N") as PdfStream)?.Dictionary.GetDict("Resources")?.GetDict("Properties");

    /// <summary>Changes the default appearance that <see cref="KeepsBefore"/> found.</summary>
    internal static void ChangeBefore(PdfDictionary widget, PdfString before)
    {
        if (KeptIn(PropertiesOf(widget)) is not null) Keep((PdfStream)widget.GetDict("AP")!.Get("N")!, before);
        else widget[OldBefore] = before;
    }

    // The resources can be those of other drawings too, so a drawing gets its own.
    private static void Keep(PdfStream drawing, PdfString? before)
    {
        var resources = drawing.Dictionary.GetDict("Resources") is { } known ? new PdfDictionary(known) : new PdfDictionary();
        var properties = resources.GetDict("Properties") is { } others ? new PdfDictionary(others) : new PdfDictionary();
        var kept = new PdfDictionary();
        if (before is not null) kept["DA"] = before;
        properties[Before] = kept;
        resources["Properties"] = properties;
        drawing.Dictionary["Resources"] = resources;
    }

    /// <summary>Takes it out of the resources of a drawing that is no longer that of a field. Says whether it was there.</summary>
    internal static bool ForgetBefore(PdfDictionary resources)
    {
        if (resources.GetDict("Properties") is not { } known || KeptIn(known) is null) return false;
        var others = new PdfDictionary(known);
        others.Remove(Before);
        if (others.Entries.Count > 0) resources["Properties"] = others; else resources.Remove("Properties");
        return true;
    }

    /// <summary>The arrows of drop-downs whose value cannot be drawn, so that they have no drawing: the next value has it again.</summary>
    internal readonly Dictionary<PdfDictionary, PdfRef> ArrowsOfUndrawn = new(ReferenceEqualityComparer.Instance);

    // The built-in fonts and those of the program that SetValue draws fields in, by their names in the form's resources (/DR): each with the
    // document's font for it, and the resources of the appearances drawn in it.
    private readonly Dictionary<string, (PdfFontFace Face, FontBinding Binding, PdfRef Resources)> _standIns = new(StringComparer.Ordinal);

    // The widgets drawn in each of those fonts. Read from the file when it is first needed.
    private Dictionary<string, HashSet<PdfDictionary>>? _standing;

    internal static string KeyOfBuiltIn(string family, bool bold, bool italic) => "NuxF-" + family + (bold ? "B" : "") + (italic ? "I" : "");

    /// <summary>The built-in font SetValue draws in, or null where NuxPdf.Fonts.dll is missing or damaged.</summary>
    internal (string Key, PdfFontFace Face, FontBinding Binding, PdfRef Resources)? StandIn(string family, bool bold, bool italic)
    {
        string key = KeyOfBuiltIn(family, bold, italic);
        if (!_standIns.TryGetValue(key, out var known))
        {
            if (PdfFontFamily.BuiltInOrNull(family, LoadFamily) is not { } loaded) return null;
            known = DrawsAs(key, loaded.Get(bold, italic).WithKerning(false));
        }
        return (key, known.Face, known.Binding, known.Resources);
    }

    /// <summary>Notes a font that SetValue draws in under its name in the form's resources.</summary>
    private (PdfFontFace Face, FontBinding Binding, PdfRef Resources) DrawsAs(string key, PdfFontFace face)
    {
        var binding = _doc.BindFace(face);
        return _standIns[key] = (face, binding, new PdfRef(new PdfDictionary { ["Font"] = new PdfDictionary { ["NuxF"] = binding.Ref } }));
    }

    // The names in the form's resources of the fonts the program gave.
    private readonly Dictionary<PdfFontFace, string> _keyOfOwn = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The font of the program that SetValue draws in (<see cref="Font"/>), with its name in the form's resources. A name that the form has already, as
    /// from an earlier time this font was used, is that of another font: it has other characters, and fields that are drawn in it.
    /// </summary>
    private string KeyOfOwn(PdfFontFace face)
    {
        if (_keyOfOwn.TryGetValue(face, out string? known)) return known;
        string name = new(face.Name.Where(char.IsAsciiLetterOrDigit).Take(60).ToArray()), key = "NuxF-Own-" + name;
        var fonts = _acro.GetDict("DR")?.GetDict("Font");
        for (int n = 2; _standIns.ContainsKey(key) || fonts?.ContainsKey(key) == true; n++) key = PdfWarningLog.Say($"NuxF-Own-{name}-{n}");
        DrawsAs(key, face);
        return _keyOfOwn[face] = key;
    }

    // The resources of drawings in several fonts, by the numbers of the fonts in the document.
    private readonly Dictionary<string, PdfRef> _resourcesOfSeveral = new(StringComparer.Ordinal);
    private readonly Dictionary<FontBinding, int> _numberOf = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// What a drawing in fonts of the program needs: its resources, and the name in the form's resources of the font a viewer draws the value in when it
    /// is changed: the first one that was drawn in. <paramref name="builtIn"/> is the built-in font among them, which has a name of its own.
    /// </summary>
    internal (PdfRef Resources, string? Key) ResourcesOf(DrawnInOrder drawn, bool setting, (PdfFontFace Face, string Key)? builtIn)
    {
        var used = drawn.Used;
        string? key = !setting ? null : builtIn is { } one && ReferenceEquals(one.Face, used[0].Face) ? one.Key : KeyOfOwn(used[0].Face);
        // The built-in font may be new here: where the field's font is a composite one, it is not tried by itself.
        if (key is not null && !_standIns.ContainsKey(key)) DrawsAs(key, used[0].Face.WithKerning(false));
        if (used.Count == 1) return (key is null ? BuiltIn(used[0].Face).Resources : _standIns[key].Resources, key);
        string all = string.Join(' ', used.Select(font => _numberOf.TryGetValue(font.Binding, out int n) ? n : _numberOf[font.Binding] = _numberOf.Count));
        if (!_resourcesOfSeveral.TryGetValue(all, out var resources))
        {
            var fonts = new PdfDictionary();
            for (int i = 0; i < used.Count; i++) fonts[DrawnInOrder.NameOf(i)] = used[i].Binding.Ref;
            _resourcesOfSeveral[all] = resources = new PdfRef(new PdfDictionary { ["Font"] = fonts });
        }
        return (resources, key);
    }

    /// <summary>The document's font for a face that a value is drawn in.</summary>
    internal FontBinding Bound(PdfFontFace face, bool setting) => setting ? _doc.BindFace(face) : BuiltIn(face).Binding;

    // What the program gave: see PdfForm.Font.
    private PdfFontFamily? Font => _fontThen ?? _doc.FontOfForm;
    private PdfFontFamily? _fontThen;
    internal bool HasFont => Font is not null;

    /// <summary>Runs a call that set a field once more, with the font the form had then.</summary>
    internal void WithFont(PdfFontFamily font, Action call)
    {
        _fontThen = font;
        try { call(); }
        finally { _fontThen = null; }
    }

    /// <summary>The font of the style of a field that is being made: its first value is drawn in it.</summary>
    internal PdfFontFamily? FontOfStyle;

    /// <summary>The fonts that a value is drawn in where that of the field cannot write it, but for the built-in one.</summary>
    internal PdfFontFace[] FontsOfTheProgram(bool bold, bool italic)
    {
        if (Font is null && FontOfStyle is null) return [];
        return new[] { FontOfStyle, Font }.OfType<PdfFontFamily>().SelectMany(family => (family.Fallback ?? []).Prepend(family))
            .Select(family => family.Get(bold, italic).Loaded).Distinct().ToArray();
    }

    /// <summary>The name of the built-in font that SetValue put into a widget's default appearance, or null.</summary>
    private static string? StandInOf(PdfDictionary widget)
    {
        // One that SetValue wrote is not long: it is made of one of 1,000 bytes at most.
        if (widget.Get("DA") is not PdfString { Bytes.Length: <= 2000 } da) return null;
        var bytes = da.Bytes.AsSpan();
        int at = bytes.IndexOf("/NuxF-"u8);
        if (at < 0) return null;
        bytes = bytes[(at + 1)..];
        int end = bytes.IndexOf((byte)' ');
        return end < 0 ? null : Encoding.Latin1.GetString(bytes[..end]);
    }

    /// <summary>The default appearance (/DA) of a field or a widget itself: where SetValue drew it in a built-in font, the one from before.</summary>
    internal static PdfObject? OwnAppearance(PdfDictionary of) => StandInOf(of) is not null && KeepsBefore(of, out var before) ? before : of.Get("DA");

    private Dictionary<string, HashSet<PdfDictionary>> Standing()
    {
        if (_standing is not null) return _standing;
        _standing = new(StringComparer.Ordinal);
        // A list of widgets that several entries share is gone through once.
        var lists = new HashSet<PdfArray>(ReferenceEqualityComparer.Instance);
        foreach (var entry in _entries)
        {
            if (entry.Dict.GetArray("Kids") is { } kids && !lists.Add(kids)) continue;
            foreach (var w in entry.Widgets()) if (StandInOf(w) is { } key) DrawnIn(key).Add(w);
        }
        return _standing;
    }

    private HashSet<PdfDictionary> DrawnIn(string key)
    {
        var standing = Standing();
        if (!standing.TryGetValue(key, out var of)) standing[key] = of = new(ReferenceEqualityComparer.Instance);
        return of;
    }

    /// <summary>
    /// Says on a widget that it was drawn in a built-in font: its default appearance names the font, which the form's
    /// resources have, and the one it had is kept in the new drawing. A viewer that draws the field anew, because its value is
    /// edited or because the file asks for it, does it by that font.
    /// </summary>
    internal void NowIn(string key, PdfDictionary widget, PdfString da, PdfStream drawing)
    {
        DrawnIn(key).Add(widget);
        var binding = _standIns[key].Binding;
        binding.ForTyping = true;
        // The fonts of the form become an object of their own. The appearances of the other fields have the form's
        // resources: saved as a copy in each of them, the list of fonts would keep the font in the file for ever.
        var resources = _acro.GetOrCreateDict("DR");
        var fonts = resources.GetOrCreateDict("Font");
        if (resources["Font"] is PdfDictionary) resources["Font"] = new PdfRef(fonts);
        fonts[key] = binding.Ref;
        Keep(drawing, widget.Get("DA") as PdfString);
        widget["DA"] = da;
    }

    /// <summary>
    /// Gives a widget the default appearance back that it had before it was drawn in a built-in font. The font leaves
    /// the form's resources with the last widget that was drawn in it.
    /// </summary>
    internal void AsBefore(PdfDictionary widget)
    {
        if (StandInOf(widget) is { } key && KeepsBefore(widget, out var before))
        {
            var standing = DrawnIn(key);
            if (before is not null) widget["DA"] = before; else widget.Remove("DA");
            standing.Remove(widget);
            if (standing.Count == 0 && _acro.GetDict("DR") is { } resources && resources.GetDict("Font") is { } fonts)
            {
                fonts.Remove(key);
                if (fonts.Entries.Count == 0) resources.Remove("Font");
                if (resources.Entries.Count == 0) _acro.Remove("DR");
                if (_standIns.TryGetValue(key, out var one)) one.Binding.ForTyping = false;
            }
        }
        widget.Remove(OldBefore);
    }

    /// <summary>
    /// A field whose value cannot be drawn is left to the viewer: the file asks viewers to draw its fields, and a
    /// warning says so, as many draw every field anew then, also those that nobody set. The warning is that of one place
    /// of the field, and goes again once the place is drawn (null): see <see cref="AskNoLonger"/>.
    /// </summary>
    internal void LeaveToTheViewer(PdfDictionary widget, string? message)
    {
        if (message is not null && _acro.Get("NeedAppearances") is not PdfBool { Value: true })
        {
            _doc.AskedViewers = (_acro, _acro["NeedAppearances"], _doc.FieldListsChanged);
            _acro["NeedAppearances"] = PdfBool.True;
        }
        _doc.ValuesNotDrawn.Say(_doc.Log, widget, message);
    }

    /// <summary>
    /// Once every value that was set is drawn, viewers are no longer asked to draw the fields, where only NuxPdf asked them.
    /// What the file said comes back. Fields that were imported since may have come with the same request, so it then stays.
    /// </summary>
    internal void AskNoLonger()
    {
        if (!_doc.ValuesNotDrawn.None) return;
        if (_doc.AskedViewers is not { } asked) { AskNoLongerForTheFile(); return; }
        _doc.AskedViewers = null;
        if (asked.Form != _acro || asked.Lists != _doc.FieldListsChanged) return;
        if (asked.Before is null) _acro.Remove("NeedAppearances"); else _acro["NeedAppearances"] = asked.Before;
    }

    // Of a file that came with the request: whether a value was set where the last one had been left to the viewer, and the places that are
    // not known to show their value.
    private bool _drawnAfterAll;
    private HashSet<PdfDictionary>? _uncertain;
    private readonly HashSet<PdfDictionary> _drawnHere = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether the file asks viewers to draw its fields, and did so before NuxPdf had a reason to.</summary>
    internal bool CameWithTheRequest => _doc.AskedViewers is null && _acro.Get("NeedAppearances") is PdfBool { Value: true };

    /// <summary>Whether a place of a field with a value has no drawing, though no value was set in it since the file was opened.</summary>
    internal bool WasLeft(PdfDictionary widget) => widget.GetDict("AP")?.Get("N") is not PdfStream && _doc.ValuesNotDrawn.Of(widget) is null;

    /// <summary>Notes that a place of a field was set, and whether it is drawn. <paramref name="wasLeft"/> is what <see cref="WasLeft"/> said before.</summary>
    internal void WasSet(PdfDictionary widget, bool drawn, bool wasLeft)
    {
        _drawnAfterAll |= wasLeft && drawn;
        if (drawn) _drawnHere.Add(widget); else _drawnHere.Remove(widget);
        // One that is not drawn need not be noted: nothing is asked of the list before it is drawn or gone.
        if (drawn) _uncertain?.Remove(widget);
    }

    /// <summary>
    /// A file can come with the request because NuxPdf left a value of it to the viewer in an earlier session, and because another program changed values
    /// without drawing them. Nothing in the file tells which. So the request goes once the value that was left is drawn, and every other field
    /// is seen to show its value: in a file with a drawing of which that is not certain it stays. A form from before an import
    /// (see <see cref="Lost"/>) does not know every field.
    /// </summary>
    private void AskNoLongerForTheFile()
    {
        if (!_drawnAfterAll || _doc.FormAsRead != this || _acro.Get("NeedAppearances") is not PdfBool { Value: true }) return;
        if (_uncertain is null)
        {
            _uncertain = new(ReferenceEqualityComparer.Instance);
            foreach (var entry in _entries) entry.AddUncertain(_uncertain);
            _uncertain.ExceptWith(_drawnHere);
        }
        if (_uncertain.Count > 0) return;
        _acro.Remove("NeedAppearances");
        (_drawnAfterAll, _uncertain) = (false, null);
        _drawnHere.Clear();
    }

    /// <summary>
    /// Warns of a field that was drawn with part of its value cut off, once however many of its places cut it. Once the
    /// field is set to a value that shows in full, the warning goes again, so that a program can look for it before it
    /// flattens the form. Two long names can be cut to the same message, which then stays while either field is cut.
    /// </summary>
    internal void Shown(PdfFormField field, bool cut)
    {
        _doc.CutValues.Say(_doc.Log, field.Dict, !cut ? null : $"The value of the field '{Cut(field.Name)}' does not show in full: the field, or one of its places, has no room for it at the size of its text, and the rest is cut off, so that an amount can read as another. Before {nameof(Flatten)}, after which it can no longer be changed, set a shorter value, or draw the text on the page where the field is too low for it.");
    }

    /// <summary>Whether that warning stands.</summary>
    internal bool IsCutNow(PdfFormField field) => _doc.CutValues.Has(field.Dict);

    /// <summary>
    /// Warns of a field that was set to a value the form does not allow it, for the reason given, once for the field.
    /// Once it is set to one that is allowed (null), the warning goes again, as that of a value that is cut does.
    /// </summary>
    internal void Allowed(PdfFormField field, string? whyNot) => _doc.ValuesNotAllowed.Say(_doc.Log, field.Dict, whyNot);

    /// <summary>Warns of a field of several lines that shows Thai, once for the field, and withdraws it when it does no longer.</summary>
    internal void MayShowEmpty(PdfFormField field, bool may) =>
        _doc.MayShowEmpty.Say(_doc.Log, field.Dict, !may ? null : $"The field '{Cut(field.Name)}' has several lines, and its value has Thai letters. Adobe Reader may show such a field empty, as it did where this was tried, on a computer without its font package for Thai. If nobody has to type in the form any more, call {nameof(Flatten)}: the value is then part of the page, and Adobe Reader showed it.");

    /// <summary>Whether that warning stands.</summary>
    internal bool MayShowEmptyNow(PdfFormField field) => _doc.MayShowEmpty.Has(field.Dict);

    /// <summary>
    /// The fields, or the places of fields, that have a warning of one kind that goes again when the field is set anew, each with its message. Two
    /// fields can have the same message, as a long name is cut in it: it then stays while either has it.
    /// </summary>
    internal sealed class FieldWarnings(PdfWarningKind kind)
    {
        private readonly Dictionary<PdfDictionary, string> _ofField = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, int> _fields = new(StringComparer.Ordinal);

        /// <summary>Whether there is something to say of a field now.</summary>
        public bool Has(PdfDictionary field) => _ofField.ContainsKey(field);

        /// <summary>What there is to say of a field now, or null.</summary>
        public string? Of(PdfDictionary field) => _ofField.GetValueOrDefault(field);

        /// <summary>Whether there is nothing to say of any field.</summary>
        public bool None => _ofField.Count == 0;

        /// <summary>Withdraws every warning, when the form is gone.</summary>
        internal void Clear(PdfWarningLog log)
        {
            foreach (var field in _ofField.Keys.ToList()) Say(log, field, null);
        }

        /// <summary>What there is to say of a field now, in place of what was said before: a message, or null for nothing.</summary>
        internal void Say(PdfWarningLog log, PdfDictionary field, string? message)
        {
            // Nearly every field has none, and had none before: nothing more is done for it.
            _ofField.TryGetValue(field, out string? before);
            if (before == message) return;
            if (before is not null)
            {
                _ofField.Remove(field);
                if (--_fields[before] == 0) { _fields.Remove(before); log.Withdraw(kind, before, null); }
            }
            if (message is null) return;
            _ofField[field] = message;
            _fields[message] = _fields.GetValueOrDefault(message) + 1;
            log.Note(kind, message);
        }
    }

    private readonly Dictionary<PdfString, bool> _setsAFont = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Whether a default appearance has the operator that sets a font, Tf: a word of its own, ended by white space or by
    /// a delimiter, as in "Tf%", and not the name /Tf. Looked for once in each: widgets can share a long one.
    /// </summary>
    internal bool SetsAFont(PdfString da)
    {
        if (!_setsAFont.TryGetValue(da, out bool sets))
            _setsAFont[da] = sets = System.Text.RegularExpressions.Regex.IsMatch(Encoding.Latin1.GetString(da.Bytes),
                @"(?<![^\0\t\n\f\r ()<>\[\]{}%])Tf(?![^\0\t\n\f\r ()<>\[\]{}/%])");
        return sets;
    }

    /// <summary>A name from the file as a message gives it: a long one is cut, so that no file makes a message without end.</summary>
    internal static string Cut(string name, int most = 60)
    {
        string cut = name.Length <= most ? name : name[..(char.IsHighSurrogate(name[most - 1]) ? most - 1 : most)] + "...";
        // A file can put any character into a name. One that would break the line or steer what shows the message is
        // shown as '?', as PdfParser.Shown shows it; letters of every script stay as they are.
        if (cut.AsSpan().IndexOfAnyExceptInRange(' ', '~') < 0) return cut;
        return cut.Any(Steers) ? string.Concat(cut.Select(c => Steers(c) ? '?' : c)) : cut;
        static bool Steers(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';
    }

    internal FormAsRead(PdfDocument doc, PdfDictionary acro)
    {
        _doc = doc;
        _acro = acro;
        _fieldsShown = _fields.AsReadOnly();
        var done = new Collected();
        TellOfItsLostEntry(doc, acro);
        if (acro.GetArray("Fields") is { } roots)
            foreach (var f in roots.Items)
                if (f?.Resolve() is PdfDictionary d) Collect(f, d, "", done);

        // Entries of one name and one type are one field, as they are to a viewer: the first stands for all of them,
        // so that a value set through it is set in every one. An entry without a name is no other's double.
        var first = new Dictionary<(string, PdfFieldType), PdfFormField>();
        var doubled = new Dictionary<string, (int Entries, bool Named)>(StringComparer.Ordinal);
        var faulty = new List<string>();
        var lists = new HashSet<(PdfArray, PdfFormField)>();
        var places = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        long again = 0;
        foreach (var entry in _entries)
        {
            _named.TryAdd(entry.Name, entry);
            var field = entry;
            if (entry.Name.Length == 0 || first.TryAdd((entry.Name, entry.Kind), entry)) _fields.Add(entry);
            else (field = first[(entry.Name, entry.Kind)]).Join(entry);
            if (entry.Dict.GetArray("Kids") is { } kids) CountPlaces(field, kids, lists, places, ref again);
            if (entry.Name.Length == 0) continue;
            var (entries, named) = doubled.GetValueOrDefault(entry.Name);
            // Entries that have no name of their own are the same field by what the file itself says: no fault.
            bool own = entry.Dict.ContainsKey("T");
            if (entries >= 1 && (named || own) && !(named && entries > 1)) faulty.Add(entry.Name);
            doubled[entry.Name] = (entries + 1, named || own);
        }
        foreach (string name in faulty)
            Fault(PdfWarningLog.Say($"The form has {doubled[name].Entries} fields of the name '{Cut(name)}', where a name is for one field. Those of one type are one field to a viewer and are read as one: {nameof(PdfForm)}.{nameof(PdfForm.Fields)} has it once, with the value of the first, and {nameof(PdfFormField.SetValue)} sets all of them."));
        // Not faults of the file, so Strict does not refuse them.
        if ((_fields.Count == 0 || Rendered(doc)) && HasXfa(acro)) doc.Log.Note(PdfWarningKind.XfaFormNotRead, _fields.Count == 0 ? NoFieldsBesideXfa : FieldsBesideXfa);
    }

    private const string NoFieldsBesideXfa = "The form of the file is there only as an XFA form (/XFA), which NuxPdf does not read. It has no ordinary fields, so PdfForm.Fields is empty and nothing can be filled in. The pages in the file may only say that the viewer cannot show the form.";
    private const string FieldsBesideXfa = "The file asks viewers to make its pages from its XFA form (/XFA, /NeedsRendering), which NuxPdf does not read. PdfForm.Fields has the ordinary fields that stand beside it, which may not be all of the form, and the pages in the file may only say that the viewer cannot show the form.";
    private const string XfaTwice = "The form is in the file twice: as the fields that PdfForm.Fields has, and as an XFA form (/XFA), from which some viewers show it. ";
    private const string XfaIsGone = " So it was taken out, and every viewer shows the fields. What only the XFA form had is gone, such as its calculations and its checks of what is typed in.";
    internal const string XfaNotSet = "Setting a field does not change the XFA form, which would go on showing the old value.";
    internal const string XfaKeepsRemoved = "A field went with a page that was removed, and the XFA form would have kept it with its value.";
    internal const string XfaLacksNew = "Fields were added, and the XFA form does not have them, so they would not be shown.";
    internal const string XfaLacksImported = "Fields came with pages that were imported, and the XFA form does not have them, so they would not be shown.";
    private const string LastFieldWent = "The form was in the file twice: as fields, and as an XFA form (/XFA), from which some viewers show it. The last field went with a page that was removed, and the XFA form would have kept it with its value. So the whole form was taken out. What only the XFA form had is gone too.";
    private const string OnlyAsXfa = "The form of the file is there only as an XFA form (/XFA), which NuxPdf does not read. ";
    internal const string XfaMayKeepRemoved = OnlyAsXfa + "Pages were removed, and what they showed may still be in the XFA form, with what was filled in: no field says what belongs to which page, so NuxPdf cannot take it out. Do not pass the file on as one without it.";
    internal const string XfaBesideImported = OnlyAsXfa + "Fields came with pages that were imported. The XFA form was kept, as what was filled in is in it alone, and a viewer that shows the form from it does not show the fields that came.";
    internal const string XfaBesideNew = OnlyAsXfa + "Fields were added. The XFA form was kept, as what was filled in is in it alone, and a viewer that shows the form from it does not show the fields that were added.";
    private const string RenderedTakenOut = " The file also asked viewers to make its pages from the XFA form (/NeedsRendering). That was taken out too, so the pages are shown as they are in the file. Look at them: they may only say that the viewer cannot show the form.";

    /// <summary>
    /// Whether the form is there as an XFA form too: a stream, or an array with something in it (ISO 32000-1, 12.7.8).
    /// Anything else under the key is none, and stays as it is.
    /// </summary>
    internal static bool HasXfa(PdfDictionary acro) => Read(acro, "XFA") is PdfStream or PdfArray { Count: > 0 };

    /// <summary>Whether the document's form is there only as an XFA form: it had no fields when the document was opened, whatever was imported since.</summary>
    internal static bool OnlyXfa(PdfDocument doc, PdfDictionary acro) =>
        HasXfa(acro) && (doc.FormWasOnlyXfa || acro.GetArray("Fields") is not { } fields || !fields.Items.Exists(item => item.Resolve() is PdfDictionary));

    /// <summary>Whether the catalog asks viewers to make the pages from the XFA form.</summary>
    private static bool Rendered(PdfDocument doc) => Read(doc.CatalogAsItIs, "NeedsRendering") is PdfBool { Value: true };

    /// <summary>
    /// What a dictionary has under a key. With Strict an object that cannot be read is refused, but not here: the form
    /// can be used without it, and whatever needs the object refuses it then.
    /// </summary>
    private static PdfObject? Read(PdfDictionary from, string key)
    {
        try { return from.Get(key); }
        catch (PdfFormatException) { return null; }
    }

    /// <summary>
    /// Takes the XFA form out of the document, with the request to make the pages from it, and says which of the two
    /// there were. The streams of the XFA form are not saved when nothing else leads to them.
    /// </summary>
    internal static (bool Form, bool Rendered) TakeOutXfa(PdfDocument doc, PdfDictionary acro)
    {
        if (!HasXfa(acro)) return default;
        bool rendered = Rendered(doc);
        doc.XfaTakenOut = acro["XFA"];
        acro.Remove("XFA");
        if (rendered) doc.CatalogAsItIs.Remove("NeedsRendering");
        return (true, rendered);
    }

    /// <summary>
    /// Called when a field is about to be set and nothing can refuse it any more: an XFA form beside the fields would
    /// keep the old value.
    /// </summary>
    internal void FieldsChange()
    {
        // A form that is no longer the document's, as when its last page was removed, has nothing to take out.
        if (!ReferenceEquals(_doc.CatalogAsItIs.GetDict("AcroForm"), _acro)) return;
        XfaIsBehind(_doc, _acro, XfaNotSet);
    }

    /// <summary>
    /// Takes the XFA form out, and warns of it, because the fields are no longer as it has them: <paramref name="why"/>
    /// says in what, or is null when no field is left. Where the document came with the XFA form alone, that one never had
    /// the fields, which were imported, and has what was filled in: it stays.
    /// </summary>
    internal static void XfaIsBehind(PdfDocument doc, PdfDictionary acro, string? why)
    {
        if (doc.FormWasOnlyXfa) return;
        var (form, rendered) = TakeOutXfa(doc, acro);
        if (form) doc.Log.Note(PdfWarningKind.XfaFormRemoved, (why is null ? LastFieldWent : XfaTwice + why + XfaIsGone) + (rendered ? RenderedTakenOut : ""));
    }

    /// <summary>
    /// Something in the form that is not written by the rules, and what was done about it: a warning of the
    /// document, and with <see cref="PdfOpenOptions.Strict"/> a refusal. Nothing of the file is read differently
    /// for it or saved differently, so it is no repair: see <see cref="PdfWarningLog.FirstRepair"/>.
    /// </summary>
    internal void Fault(string message) => _doc.Log.Add(PdfWarningKind.ObjectRepaired, message, repair: false);

    // Each field has its full name, with the names of all above it, as a text of its own: a long name high up in the tree
    // would be there once for every field below it. So many characters they may have together, and so many more for each entry.
    private const long MostOfAllNames = 50_000_000, MoreForEachEntry = 100;

    // A place where a field is shown is of one field. Where the file names it for others too, each of them is drawn there.
    private const long MostPlacesAgain = 100_000, MoreForEachEntryAgain = 10;

    /// <summary>
    /// Counts the places a field names that were named before, by it or by another. A list that entries of one field share
    /// is gone through once for all of them, and counts once.
    /// </summary>
    private void CountPlaces(PdfFormField field, PdfArray kids, HashSet<(PdfArray, PdfFormField)> lists, HashSet<PdfObject> places, ref long again)
    {
        if (!lists.Add((kids, field))) return;
        foreach (var kid in kids.Items)
            if (kid.Resolve() is PdfDictionary place && !places.Add(place) && ++again > MostPlacesAgain + MoreForEachEntryAgain * _entries.Count)
                throw PdfFormatException.Refusal(PdfWarningLog.Say($"The form cannot be read: its fields name places on the pages (/Kids) that are named already more than {MostPlacesAgain:N0} times, and {MoreForEachEntryAgain} times for each field. NuxPdf stops there, because a file can be made to take hours this way."), null);
    }

    /// <summary>What was met of the tree of the fields: its entries, its lists with whether they have fields in them, and the characters of the names.</summary>
    private sealed class Collected
    {
        public readonly HashSet<PdfDictionary> Nodes = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<PdfArray, bool> Lists = new(ReferenceEqualityComparer.Instance);
        public readonly HashSet<PdfArray> Walked = new(ReferenceEqualityComparer.Instance);
        public long OfNames;
    }

    // NUXPDF-210. The entries of a field whose loss changes what the form holds: see PdfWarningKind.EntryLost.
    private static readonly string[] LostFromAField = { "V", "Kids", "FT", "T" }, LostFromTheForm = { "Fields" }, TheNameOfAField = { "T" };

    /// <summary>
    /// For a list in which nothing has a name, so that nothing in it is a field: one of them may have been a field
    /// and have lost its name. Only looked at in a file that an entry was left out of, and only when the warnings
    /// are asked for: the form does not take it for a field.
    /// </summary>
    private static void TellOfALostName(PdfDocument doc, PdfArray kids)
    {
        if (!doc.AnEntryWasLeftOut) return;
        foreach (var k in kids.Items)
            if (k is PdfRef && k.Resolve() is PdfDictionary kd) doc.EntryLost(k, kd, TheNameOfAField, OfAField);
    }

    /// <summary>Every entry of the form and of its fields that is told of as lost: only for one of these is the form looked through.</summary>
    internal static readonly string[] LostFromAForm = [.. LostFromAField, .. LostFromTheForm];

    private static void TellOfItsLostEntry(PdfDocument doc, PdfDictionary acro) => doc.EntryLost(doc.WhereTheFormStands, acro, LostFromTheForm,
        _ => "The dictionary is the form of the document, and this entry is the list of its fields: the document was opened as one without form fields.");

    private static readonly Func<string, string> OfAField = entry => "The object is a form field, and this entry is " + entry switch
    {
        "V" => "its value: what was filled in is not in the document.",
        "Kids" => "the list of what is beneath it, the places where it is shown or other fields: those are not in the form.",
        "T" => "its name: the field has none, or only that of the field above it.",
        _ => "what says which kind of field it is.",
    };

    /// <summary>
    /// NUXPDF-210. Tells of the entries that were left out of fields of this form, without making the form: for a
    /// file whose warnings are asked for, with an object in it that was read without an entry. It goes the way
    /// <see cref="Collect"/> goes, to the same objects and no others. Each list is gone through once, which also
    /// ends a circle, so a form costs what its lists have in them, once.
    /// </summary>
    internal static void TellOfLostEntries(PdfDocument doc, PdfDictionary acro)
    {
        TellOfItsLostEntry(doc, acro);
        if (acro.GetArray("Fields") is not { } roots) return;
        var done = new Collected();
        foreach (var f in roots.Items)
            if (f.Resolve() is PdfDictionary d) Tell(f, d, 0);

        void Tell(PdfObject reference, PdfDictionary node, int depth)
        {
            if (depth > 100) return;
            doc.EntryLost(reference, node, LostFromAField, OfAField);
            if (node.GetArray("Kids") is not { } kids) return;
            if (!done.Lists.TryGetValue(kids, out bool hasFieldKids))
            {
                done.Lists[kids] = hasFieldKids = kids.Items.Exists(k => k.Resolve() is PdfDictionary kd && kd.ContainsKey("T"));
                if (!hasFieldKids) TellOfALostName(doc, kids);
            }
            if (hasFieldKids && depth < 100 && done.Walked.Add(kids))
                foreach (var k in kids.Items)
                    if (k.Resolve() is PdfDictionary kd) Tell(k, kd, depth + 1);
        }
    }

    private void Collect(PdfObject reference, PdfDictionary node, string prefix, Collected done, int depth = 0)
    {
        if (depth > 100 || !done.Nodes.Add(node)) return;
        string name = Texts.Of(node.Get("T") as PdfString) is { } t ? (prefix.Length > 0 ? prefix + "." + t : t) : prefix;
        _doc.EntryLost(reference, node, LostFromAField, OfAField);
        // Also one that is only its parent's: the name of every entry is looked up.
        done.OfNames += name.Length;
        if (done.OfNames > MostOfAllNames + MoreForEachEntry * done.Nodes.Count)
            throw PdfFormatException.Refusal(PdfWarningLog.Say($"The form cannot be read: the full names of its fields, each with the names of its parents, have more than {MostOfAllNames:N0} characters together and {MoreForEachEntry} for each field. NuxPdf stops there, because a file can be made to use up memory this way."), null);
        if (node.GetArray("Kids") is { } kids)
        {
            // Many entries can name one list: it is looked through once, and those in it are fields once.
            if (!done.Lists.TryGetValue(kids, out bool hasFieldKids))
                done.Lists[kids] = hasFieldKids = kids.Items.Exists(k => k.Resolve() is PdfDictionary kd && kd.ContainsKey("T"));
            if (hasFieldKids)
            {
                if (name.Length > prefix.Length) _groups.TryAdd(name, reference as PdfRef ?? new PdfRef(node));
                if (depth < 100 && done.Walked.Add(kids))
                    foreach (var k in kids.Items)
                        if (k.Resolve() is PdfDictionary kd) Collect(k, kd, name, done, depth + 1);
                return;
            }
        }
        _entries.Add(new PdfFormField(this, node, name) { Place = _entries.Count });
    }

    /// <summary>
    /// Takes note of a call that set a field, once it has succeeded, for a document that was opened without its
    /// owner password: saving repeats these calls on the file as it was opened, and writes the document only if it
    /// is what they give (see PdfDocument.RequireOnlyFilled). A way of setting a field that is not noted here is
    /// not let through by that: it is refused.
    /// </summary>
    internal void Filled(PdfFormField field, Action<PdfFormField> call)
    {
        // The call draws the value again in the font that the form has now, which the program can change before it saves.
        var font = Font;
        _doc.NoteFilled(field.Place, font is null ? call : again => again.SetIn(font, call));
    }

    /// <summary>The entry of the file at this place among all its entries, or null.</summary>
    internal PdfFormField? EntryAt(int place) => (uint)place < (uint)_entries.Count ? _entries[place] : null;

    /// <summary>Every field entry of the file, in its order.</summary>
    internal IReadOnlyList<PdfFormField> Entries => _entries;

    /// <summary>What <see cref="PdfForm.Fields"/> gives.</summary>
    public IReadOnlyList<PdfFormField> Fields
    {
        get
        {
            FreshList();
            _listGiven = true;
            return _fieldsShown;
        }
    }

    /// <summary>What <see cref="PdfForm.FindField"/> gives.</summary>
    public PdfFormField? FindField(string name)
    {
        FreshNames(name);
        return name is not null && _named.TryGetValue(name, out var field) ? field : null;
    }

    internal KeyNotFoundException NoSuchField(string name)
    {
        string? has = Fields.Count == 0 ? "It has no fields." : "Its fields are: " + string.Join(", ", Fields.Take(10).Select(f => $"'{Cut(f.Name)}'"))
            + (Fields.Count > 10 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $", and {Fields.Count - 10} more") : "") + ".";
        return new KeyNotFoundException($"The form has no field named '{(name is null ? "" : Cut(name))}'. {(_entries.Exists(entry => entry.Name == name) ? "It was only on pages that have been removed. " : "")}{has} {nameof(FindField)} gives null instead of throwing.");
    }

    internal PdfDictionary Dictionary => _acro;

    internal void HandsOut() => _doc.HandsOut();

    /// <summary>True once <see cref="Flatten"/> has run: a field kept from before can no longer be set.</summary>
    internal bool Flattened { get; private set; }

    /// <summary>What <see cref="PdfForm.Flatten"/> does.</summary>
    public void Flatten()
    {
        using var turn = TakeTurn();
        Follow();
        _doc.FieldTreeChanges++;
        Shares = new FieldShares(_entries.Count, setting: false);
        try
        {
            FlattenAll();
        }
        finally
        {
            Shares = null;
            // After a refusal, or anything else thrown before the pages are changed. Once they are, nothing is taken back.
            TakeBackBuiltIn();
        }
    }

    // How often a page may list what a page before it lists.
    private const int MostListedAgain = 1_000_000;

    /// <summary>See <see cref="PdfDocument.TakeTurn"/>.</summary>
    internal PdfDocument.Turn TakeTurn() => _doc.TakeTurn();

    private void FlattenAll()
    {
        // What was filled in is in the XFA form alone, and would go with it.
        if ((_entries.Count == 0 || _doc.FormWasOnlyXfa) && HasXfa(_acro))
            throw new PdfNotSupportedException($"The form cannot be flattened, because it is in the file only as an XFA form (/XFA), which NuxPdf does not read: what was filled in would be lost. To keep it, do not call {nameof(Flatten)}. Nothing has been changed.");
        // First everything is read and decided, and nothing is changed: what each widget shows, and where.
        Texts.Forget();
        Known.Forget();
        States.Forget();
        var shown = new Dictionary<PdfDictionary, PdfRef?>(ReferenceEqualityComparer.Instance);
        // The fields that cannot be drawn: the first ten with their names, each once for a reason, and how many more.
        var refused = new List<string>();
        int more = 0;
        var fieldOf = new Dictionary<PdfDictionary, PdfFormField>(ReferenceEqualityComparer.Instance);
        // Kept as small as it can be: what is kept for each of many widgets outlives the collections of the heap.
        var later = new List<(PdfFormField Field, PdfDictionary Widget)>();
        // The fields drawn here, and not by SetValue, that cut their value. They are told of once the form is flattened.
        var cut = new List<PdfFormField>();
        // A widget that no page lists is on no page: it shows nothing, so nothing stands in its way.
        _doc.CountAnnotations();
        var listed = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        long listedAgain = 0;
        foreach (var page in _doc.Pages)
            foreach (var item in page.Dictionary.GetArray("Annots")?.Items ?? [])
                // Each is drawn on every page that lists it, and pages can share one list.
                if (!listed.Add(item.Resolve()) && ++listedAgain > MostListedAgain)
                    throw new PdfNotSupportedException(PdfWarningLog.Say($"The form cannot be flattened, because the pages list fields and annotations that other pages list already more than {MostListedAgain:N0} times. NuxPdf stops there, because a file can be made to use up memory this way. Nothing has been changed."));
        // Where entries share one list of widgets, it shows what the last of them gives it: the others are not drawn.
        var lastWith = new Dictionary<PdfArray, PdfFormField>(ReferenceEqualityComparer.Instance);
        foreach (var f in _entries) if (f.Dict.GetArray("Kids") is { } kids) lastWith[kids] = f;
        var noted = new HashSet<PdfArray>(ReferenceEqualityComparer.Instance);
        // Of a widget that several fields have, the first is asked whether a value is cut off there.
        var cutAt = new HashSet<PdfFormField>();
        foreach (var f in _entries)
        {
            if (f.Dict.GetArray("Kids") is { } shared && lastWith[shared] != f)
            {
                if (noted.Add(shared)) foreach (var w in f.Widgets()) fieldOf.TryAdd(w, f);
                continue;
            }
            HashSet<string>? reasons = null;
            // What the field shows is read once for all its widgets: nothing is changed while they are planned.
            PdfFormField.Choice? read = null;
            foreach (var w in f.Widgets())
            {
                fieldOf.TryAdd(w, f);
                if (Hidden(w) || !listed.Contains(w)) continue;
                var planned = f.Plan(w, out string? why, ref read);
                if (ReferenceEquals(planned, InBuiltIn)) later.Add((f, w)); else shown[w] = planned;
                IfCut(f, w);
                Refuse(f, why, ref reasons);
            }
        }
        void IfCut(PdfFormField f, PdfDictionary w)
        {
            if (!f.IsCut) return;
            cut.Add(f);
            cutAt.Add(f);
            cutAt.Add(fieldOf[w]);
        }
        void Refuse(PdfFormField f, string? why, ref HashSet<string>? reasons)
        {
            if (why is null || !(reasons ??= []).Add(why)) return;
            if (refused.Count < 10) refused.Add($"'{Cut(f.Name)}': {why}"); else more++;
        }
        void Refused()
        {
            if (refused.Count > 0)
                throw new PdfNotSupportedException("The form cannot be flattened, because these fields cannot be drawn as they are. " + string.Join(". ", refused)
                    + (more > 0 ? $". And {more} more" : "") + $". To keep these fields, do not call {nameof(Flatten)}, or change what stands in the way. Nothing has been changed.");
        }
        Refused();
        // Only now is anything drawn in a built-in font. What can still stand in the way here, a number beyond the limit
        // where the text is placed, refuses the form as above.
        Shares!.DrawAnew();
        PdfFormField? last = null;
        HashSet<string>? said = null;
        PdfFormField.Choice? again = null;
        foreach (var (f, w) in later)
        {
            if (f != last) (last, said, again) = (f, null, null);
            shown[w] = f.DrawInBuiltIn(w, out string? why, ref again);
            IfCut(f, w);
            Refuse(f, why, ref said);
        }
        Refused();

        var pages = new List<(PdfPage Page, PdfArray Keep, List<FlattenedDrawing> Stamps)>();
        Dictionary<PdfStream, PdfRef>? forms = null, plain = null;
        foreach (var page in _doc.Pages)
        {
            if (page.Dictionary.GetArray("Annots") is not { } annots) continue;
            // What the second pass touches is read here, so that a damaged file fails before anything is changed.
            page.Dictionary.GetDict("Resources")?.GetDict("XObject");
            page.CheckContent();
            page.CountContent();
            if (page.Dictionary.Get("Contents") is PdfArray parts) foreach (var part in parts.Items) part.Resolve();
            var keep = new PdfArray();
            var stamps = new List<FlattenedDrawing>();
            foreach (var item in annots.Items)
            {
                if (item.Resolve() is not PdfDictionary a || a.GetName("Subtype") != "Widget") { keep.Add(item); continue; }
                if (Hidden(a) || (shown.TryGetValue(a, out var planned) ? planned : NormalAppearance(a)) is not { } ap || ap.Value is not PdfStream stream) continue;
                if (a.GetArray("Rect") is not { Count: >= 4 } rect || stream.Dictionary.GetArray("BBox") is not { Count: >= 4 } bbox) continue; // Viewers show no drawing without its box either.

                bool dropDown = fieldOf.TryGetValue(a, out var its) && its.IsDropDown;
                if (PdfFormField.HasOfField(stream, dropDown)) stream = (PdfStream)(ap = PdfFormField.WithoutOfField(ap, dropDown, plain ??= new(ReferenceEqualityComparer.Instance))).Value;
                if (!IsForm(stream)) ap = AsForm(stream, forms ??= new(ReferenceEqualityComparer.Instance));

                // Map the appearance's bounding box (after its own matrix) onto the widget rectangle.
                var m = stream.Dictionary.GetArray("Matrix") is { Count: >= 6 } ma ? Enumerable.Range(0, 6).Select(ma.Number).ToArray() : new double[] { 1, 0, 0, 1, 0, 0 };
                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                foreach (var (cx, cy) in new[] { (bbox.Number(0), bbox.Number(1)), (bbox.Number(2), bbox.Number(1)), (bbox.Number(0), bbox.Number(3)), (bbox.Number(2), bbox.Number(3)) })
                {
                    double tx = m[0] * cx + m[2] * cy + m[4], ty = m[1] * cx + m[3] * cy + m[5];
                    minX = Math.Min(minX, tx); maxX = Math.Max(maxX, tx); minY = Math.Min(minY, ty); maxY = Math.Max(maxY, ty);
                }
                double rx = Math.Min(rect.Number(0), rect.Number(2)), ry = Math.Min(rect.Number(1), rect.Number(3));
                double rw = Math.Abs(rect.Number(2) - rect.Number(0)), rh = Math.Abs(rect.Number(3) - rect.Number(1));
                double sx = maxX - minX > 0.0001 ? rw / (maxX - minX) : 1, sy = maxY - minY > 0.0001 ? rh / (maxY - minY) : 1;
                double[] place = [sx, sy, rx - minX * sx, ry - minY * sy];
                // Page content holds no number beyond what a reader of PDF has to read.
                if (!place.All(v => Math.Abs(v) <= PdfGraphics.MaxNumber))
                    throw new PdfNotSupportedException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"The form cannot be flattened, because the appearance of {(fieldOf.TryGetValue(a, out var named) ? $"a widget of '{Cut(named.Name)}'" : "a widget that is in no field")} would be placed on its page with a number beyond {PdfGraphics.MaxNumber} either way, or one that is not a number. Nothing has been changed."));
                var layer = LayerOf(a);
                // Where the layer is named, in the second pass: read here for the same reason as above.
                if (layer is not null) page.Dictionary.GetDict("Resources")?.GetDict("Properties");
                stamps.Add(new(page, a, ap, $"q {PdfNumber.Format(sx)} 0 0 {PdfNumber.Format(sy)} {PdfNumber.Format(place[2])} {PdfNumber.Format(place[3])} cm ", layer));
            }
            pages.Add((page, keep, stamps));
        }

        // SetValue notes it of the field that the entries of one name are.
        bool IsCutOff(PdfFormField f) => cutAt.Contains(f) || _doc.CutValues.Has(f.Dict) || f.Name.Length > 0 && FindField(f.Name) is { } shownAs && _doc.CutValues.Has(shownAs.Dict);
        // The fields leave the document and not only their pages: what else refers to them is found here.
        var leftovers = new FlattenedFields(_doc, _acro, w => fieldOf.TryGetValue(w, out var f) ? f : new PdfFormField(this, w, ""), IsCutOff, pages.SelectMany(one => one.Keep.Items), pages.SelectMany(one => one.Stamps).ToList());

        // Then the pages are changed, with nothing left to read. The glyphs of the built-in fonts are theirs from here.
        _builtIn.Clear();
        leftovers.PutIntoTags();
        foreach (var (page, keep, stamps) in pages)
        {
            page.FlushBeneathFields();
            var ops = new StringBuilder();
            foreach (var stamp in stamps)
            {
                var layer = stamp.Layer;
                ops.Append(stamp.Mark);
                // A widget in a layer that is hidden must not come to be shown: what it draws is in that layer now.
                if (layer is not null) ops.Append("/OC ").Append(PdfName.Token(PdfDocument.Register(page, "Properties", "UbL", layer))).Append(" BDC ");
                ops.Append(stamp.Place).Append(PdfName.Token(PdfDocument.Register(page, "XObject", "UbX", stamp.Appearance))).Append(layer is null ? " Do Q" : " Do Q EMC").Append(stamp.Mark is null ? "\n" : " EMC\n");
            }
            if (ops.Length > 0) page.AppendRaw(ops.ToString());
            if (keep.Count > 0) page.Dictionary["Annots"] = keep; else page.Dictionary.Remove("Annots");
        }
        foreach (var f in cut) Shown(f, cut: true);
        _fields.Clear();
        _entries.Clear();
        _named.Clear();
        _unsure.Clear();
        Flattened = true;
        // No field is left for a viewer to draw.
        _doc.ValuesNotDrawn.Clear(_doc.Log);
        _doc.MayShowEmpty.Clear(_doc.Log);
        // No field is left that a person could type in.
        foreach (var one in _standIns.Values) one.Binding.ForTyping = false;
        _doc.RemoveForm();
        leftovers.Cut();
    }

    /// <summary>The longest name that a state of a button can have.</summary>
    internal const int LongestState = 1000;

    /// <summary>A widget that is hidden, or not shown on screen, is not drawn.</summary>
    internal static bool Hidden(PdfDictionary widget) => (widget.GetInt("F") & (2 | 32)) != 0;

    /// <summary>Whether a drawing says that it is one that page content can draw. Viewers show it for a field without asking that.</summary>
    private static bool IsForm(PdfStream drawing) => drawing.Dictionary.GetName("Subtype") == "Form" && (drawing.Dictionary.Get("Type") is null || drawing.Dictionary.GetName("Type") == "XObject");

    /// <summary>
    /// The drawing of a field as one that page content can draw: a copy, one for each drawing, as something else may use the
    /// drawing for what it says it is. The tags that name what is in the drawing name the one of the field, so the copy leads to none.
    /// </summary>
    private static PdfRef AsForm(PdfStream drawing, Dictionary<PdfStream, PdfRef> made)
    {
        if (made.TryGetValue(drawing, out var known)) return known;
        var form = new PdfDictionary(drawing.Dictionary);
        form.Set("Type", "XObject");
        form.Set("Subtype", "Form");
        form.Remove("StructParents");
        form.Remove("StructParent");
        return made[drawing] = new PdfRef(new PdfStream(form, drawing.RawData) { Origin = drawing.Origin, OriginNumber = drawing.OriginNumber, Home = drawing.Home });
    }

    /// <summary>The layer, or the group of layers, that a widget is in. Page content names it by a reference.</summary>
    private static PdfRef? LayerOf(PdfDictionary widget) => widget.Get("OC") is PdfDictionary layer ? widget["OC"] as PdfRef ?? new PdfRef(layer) : null;

    internal static PdfRef? NormalAppearance(PdfDictionary widget)
    {
        var appearance = widget.GetDict("AP");
        var n = appearance?["N"];
        if (n is null) return null;
        if (n.Resolve() is PdfStream) return n as PdfRef ?? Referred(appearance!, "N");
        if (n.Resolve() is PdfDictionary states && widget.GetName("AS") is { Length: <= LongestState } state) return states[state] as PdfRef ?? (states[state] is PdfStream ? Referred(states, state) : null);
        return null;
    }

    /// <summary>
    /// A drawing that a program put into the widget itself gets a reference, which stands there from now on: page content
    /// names a drawing by a reference, and the next question finds the same one.
    /// </summary>
    private static PdfRef Referred(PdfDictionary holder, string key)
    {
        var made = new PdfRef(holder[key]!);
        holder[key] = made;
        return made;
    }
}

/// <summary>
/// A field of the form of a document: its name, its kind and its value, which can be changed.
/// </summary>
public sealed class PdfFormField
{
    private readonly FormAsRead _form;
    private PdfDictionary _dict;

    internal PdfFormField(FormAsRead form, PdfDictionary dict, string name) { _form = form; _dict = dict; Name = name; }

    /// <summary>Where the entry is among all the field entries of the file, in the order they are read: the same each time the file is opened.</summary>
    internal int Place { get; set; }

    /// <summary>
    /// The full name of the field, by which <see cref="PdfForm.FindField"/> finds it: its own name after those of its
    /// parents, joined with dots. Empty when the file gives it none.
    /// </summary>
    public string Name { get; }

    /// <summary>The field's dictionary. Where the file has several entries of this name and type, that of the first that is left: one that was only on removed pages is passed over.</summary>
    [Experimental(LowLevel.Id, Message = LowLevel.Message)]
    public PdfDictionary Dictionary
    {
        get
        {
            _form.Follow();
            _form.HandsOut();
            return _dict;
        }
    }

    /// <summary>The dictionary for what does not hand it to the program.</summary>
    internal PdfDictionary Dict => _dict;

    // The other entries of the file that have this field's name and type. To a viewer they are this field.
    private List<PdfFormField>? _doubles;

    internal void Join(PdfFormField other) => (_doubles ??= []).Add(other);

    /// <summary>Whether an entry of the field went with a removed page and is not left out yet.</summary>
    internal bool SomeWent => _form.Went(_dict) || _doubles?.Exists(entry => _form.Went(entry._dict)) == true;

    /// <summary>
    /// Leaves the entries out that went with removed pages, and says whether one is left. Where the first went, the field is the next
    /// one from here on: the two change places in the list of all entries.
    /// </summary>
    /// <param name="entries">All entries of the form.</param>
    /// <param name="all">Every entry of the field is looked at. Else only as many as it takes to find one that stays, and the others are passed over.</param>
    internal bool LeaveOutWhatWent(List<PdfFormField> entries, bool all)
    {
        if (all) _doubles?.RemoveAll(entry => _form.Went(entry._dict));
        if (_form.Went(_dict))
        {
            int at = _doubles?.FindIndex(entry => !_form.Went(entry._dict)) ?? -1;
            if (at < 0) return false;
            var next = _doubles![at];
            _doubles.RemoveRange(0, at + 1);
            (_dict, next._dict) = (next._dict, _dict);
            (Place, next.Place) = (next.Place, Place);
            (entries[Place], entries[next.Place]) = (this, next);
        }
        if (_doubles is { Count: 0 }) _doubles = null;
        return true;
    }

    /// <summary>True when the field, or another entry of the file with its name, is read-only: setting it sets them all.</summary>
    internal bool AnyEntryIsReadOnly => Entries().Any(entry => entry.IsReadOnly);

    /// <summary>Sets the field once more by a call that is repeated: see <see cref="FormAsRead.Filled"/>.</summary>
    internal void SetIn(PdfFontFamily font, Action<PdfFormField> call) => _form.WithFont(font, () => call(this));

    /// <summary>The entries of the file that are this field: itself, and the others of its name and type.</summary>
    internal IEnumerable<PdfFormField> Entries() => _doubles is null ? [this] : _doubles.Where(entry => !_form.Went(entry._dict)).Prepend(this);

    /// <summary>
    /// The widgets of every entry of the field, each entry with its own. A list of widgets that several entries
    /// share is gone through once, so that no file makes the work the square of its size.
    /// </summary>
    private IEnumerable<(PdfFormField Entry, PdfDictionary Widget)> AllWidgets()
    {
        var shared = _doubles is null ? null : new HashSet<PdfArray>(ReferenceEqualityComparer.Instance);
        foreach (var entry in Entries())
        {
            if (shared is not null && entry._dict.GetArray("Kids") is { } kids && !shared.Add(kids)) continue;
            foreach (var w in entry.Widgets()) yield return (entry, w);
        }
    }

    /// <summary>The dictionaries a field takes what it does not say itself from: its own, then its parents'.</summary>
    private IEnumerable<PdfDictionary> Line()
    {
        var d = _dict;
        for (int i = 0; d != null && i < 32; i++, d = d.GetDict("Parent")) yield return d;
    }

    private PdfObject? Inherited(string key) => Line().Select(d => d.Get(key)).FirstOrDefault(v => v is not null);

    /// <summary>
    /// The default appearance a place of the field is drawn by: its own, where the widget has one, and else that of the
    /// field, its parents or the form. A field can stand in several places, each with a font, a size and a colour of its
    /// own. What a widget has under the key that is no text, or sets no font, says nothing.
    /// </summary>
    private PdfString? AppearanceOf(PdfDictionary? widget) => (widget is not null && FormAsRead.OwnAppearance(widget) is PdfString own && _form.SetsAFont(own) ? own : null)
        ?? Line().Select(FormAsRead.OwnAppearance).FirstOrDefault(v => v is not null) as PdfString ?? _form.Dictionary.Get("DA") as PdfString;

    /// <summary>The alignment of the text of a place of the field, from where its default appearance comes too.</summary>
    private int QuaddingOf(PdfDictionary widget) => QuaddingGiven(widget) ?? 0;

    /// <summary>Where the file says that the text stands, or null where it says nothing.</summary>
    private int? QuaddingGiven(PdfDictionary widget) => (widget.Get("Q") as PdfNumber ?? Inherited("Q") as PdfNumber ?? _form.Dictionary.Get("Q") as PdfNumber)?.AsInt;

    /// <summary>Whether a widget that was emptied has only its background and border drawn: a drop-down, one with boxes for characters, a turned one.</summary>
    private bool BareWhenEmpty(PdfDictionary widget) => Type == PdfFieldType.Choice
        || (Flags & (1 << 13)) == 0 && ((Flags & (1 << 24)) != 0 || widget.GetDict("MK")?.Get("R") is PdfNumber turn && turn.AsInt % 360 != 0);

    internal bool IsDropDown => Type == PdfFieldType.Choice && (Flags & (1 << 17)) != 0;

    /// <summary>Whether the field is a list, of which several rows show, and not a drop-down.</summary>
    private bool IsList => Type == PdfFieldType.Choice && (Flags & (1 << 17)) == 0;

    /// <summary>Whether its drawing holds a value that can be read as text: not that of a password field, which shows none.</summary>
    internal bool ShowsText => Type is PdfFieldType.Text or PdfFieldType.Choice && (Type == PdfFieldType.Choice || (Flags & (1 << 13)) == 0)
        && Inherited("V") is PdfString { Bytes.Length: > 0 } or PdfStream or PdfArray { Count: > 0 } or PdfName;

    private int Flags => Inherited("Ff") is PdfNumber n ? n.AsInt : 0;

    /// <summary>What kind of field it is, such as a text field or a check box.</summary>
    public PdfFieldType Type
    {
        get
        {
            _form.Follow();
            return Kind;
        }
    }

    /// <summary>The same while the form is read, when nothing can be asked of it yet.</summary>
    internal PdfFieldType Kind => (Inherited("FT") as PdfName)?.Value switch
    {
        "Tx" => PdfFieldType.Text,
        "Ch" => PdfFieldType.Choice,
        "Sig" => PdfFieldType.Signature,
        "Btn" => (Flags & (1 << 16)) != 0 ? PdfFieldType.PushButton : (Flags & (1 << 15)) != 0 ? PdfFieldType.RadioGroup : PdfFieldType.CheckBox,
        _ => PdfFieldType.Unknown,
    };

    /// <summary>
    /// Whether the file asks viewers not to let a person change the field. It does not stop <see cref="SetValue"/>.
    /// A document that was opened without its owner password is not saved once such a field was set: see
    /// <see cref="PdfSecurity"/>.
    /// </summary>
    public bool IsReadOnly
    {
        get
        {
            _form.Follow();
            return (Flags & 1) != 0;
        }
    }

    /// <summary>
    /// The current value: text for text and choice fields, the selected state name for buttons. Null when the field has none,
    /// and for a list in which several options are chosen: those are in the dictionary of the field alone (<c>/V</c>).
    /// </summary>
    /// <remarks>
    /// A long value may be stored as a stream. It is a text string all the same and is read like one, see
    /// <see cref="PdfString.ToText"/>.
    /// </remarks>
    /// <exception cref="PdfFormatException">
    /// The value is stored as a stream that is damaged, and the document was opened with <see cref="PdfOpenOptions.Strict"/>;
    /// or it unpacks to more than <see cref="PdfOpenOptions.MaxDecodedSize"/> allows, which such values of the form that were read
    /// before count towards.
    /// </exception>
    /// <exception cref="PdfNotSupportedException">The value is stored as a stream that is packed in a way NuxPdf cannot unpack.</exception>
    public string? Value
    {
        get
        {
            _form.Follow();
            var value = Inherited("V");
            // A list that takes several values may keep the one it has in an array.
            if (value is PdfArray { Count: 1 } one && one[0] is PdfString only && Type == PdfFieldType.Choice) value = only;
            return value is PdfName name ? TextOf(name.Value) : _form.Texts.Of(value);
        }
    }

    // The states are looked through only for a name that is not UTF-8.
    private string TextOf(string name) => !NameText.HasOtherBytes(name) ? name
        : Type is PdfFieldType.CheckBox or PdfFieldType.RadioGroup ? ReadStates().TextOf(name) : NameText.Readable(name);

    internal IEnumerable<PdfDictionary> Widgets()
    {
        // A place on a page that was removed is none: a save takes it out.
        if (_dict.GetArray("Kids") is { } kids)
        {
            foreach (var k in kids.Items)
                if (k.Resolve() is PdfDictionary d && !_form.Went(d)) yield return d;
        }
        else if (!_form.Went(_dict)) yield return _dict;
    }

    /// <summary>
    /// For check boxes and radio groups: the names of the "on" states. Empty for every other field; what a drop-down or a
    /// list can be set to is in <see cref="Options"/>.
    /// </summary>
    /// <remarks>
    /// A name that the file does not have in UTF-8, as the format asks, is read as its other texts are: <c>ä</c> is an ä.
    /// <see cref="SetValue"/> takes that text and <see cref="Value"/> gives it. Only where two states of the field would read
    /// the same does one have characters in place of its bytes that are no text (U+DC80 to U+DCFF).
    /// <para>
    /// A form can call its states <c>0</c>, <c>1</c> and so on, and have a text for each button beside them (<c>/Opt</c>).
    /// The numbers are given here. <see cref="SetValue"/> takes such a text too, where it is not the name of a state.
    /// </para>
    /// </remarks>
    public IReadOnlyList<string> States
    {
        get
        {
            _form.Follow();
            if (Type is not (PdfFieldType.CheckBox or PdfFieldType.RadioGroup)) return new List<string>();
            return ReadStates().Texts;
        }
    }

    private StateTexts ReadStates() => _form.States.Of(AllWidgets().Select(one => one.Widget));

    /// <summary>
    /// For drop-downs and lists: the values of the options, in the order of the file, each for
    /// <see cref="SetValue"/>. Empty for every other field, and for one that has no options in the file.
    /// </summary>
    /// <remarks>
    /// An option may show a text that is not its value, such as <c>Alberta</c> for <c>AB</c>. The value is given here: it is
    /// what <see cref="SetValue"/> takes, what the file stores and what <see cref="Value"/> gives back, and the page shows
    /// the text. That text is in the dictionary of the field alone (<c>/Opt</c>).
    /// <para>
    /// A value that several options have is given once, and an entry that is not text is left out. Where the file has
    /// several fields of this name, the options that all of them have are given. A drop-down that
    /// can be typed in takes other values too. The options are read from the file at each call, so a loop
    /// over a long list keeps it in a variable.
    /// </para>
    /// </remarks>
    public IReadOnlyList<string> Options
    {
        get
        {
            _form.Follow();
            if (Type != PdfFieldType.Choice) return [];
            // A field without options has no say, and a list that several fields of the name share is read once.
            var known = new OptionLists(ReferenceEqualityComparer.Instance);
            foreach (var entry in Entries()) entry.ReadOptions(known);
            if (known.Count == 1) return known.Values.First().Offered;
            var lists = known.Values.Select(list => list.Values()).Where(list => list.Any()).ToList();
            if (lists.Count == 0) return [];
            var others = lists.Skip(1).Select(list => list.ToHashSet(StringComparer.Ordinal)).ToList();
            return lists[0].Distinct(StringComparer.Ordinal).Where(value => others.TrueForAll(other => other.Contains(value))).ToList().AsReadOnly();
        }
    }

    /// <summary>
    /// The greatest number of characters a text field takes, or null when the file sets none. Null for every other kind
    /// of field, and where the file gives anything but a whole number from 1 to 2,147,483,647.
    /// </summary>
    /// <remarks>
    /// A character is one of Unicode, which .NET may write as two <c>char</c>, and a line end is one: a value whose
    /// <see cref="string.Length"/> is not greater always fits. <see cref="SetValue"/> stores a longer value whole, with a
    /// warning. Where the file has several fields of this name, the smallest is given. Whether the text has room in the field is another matter: see
    /// <see cref="PdfWarningKind.FieldValueCut"/>.
    /// </remarks>
    public int? MaxLength => Type != PdfFieldType.Text ? null
        : Entries().Min(entry => entry.Inherited("MaxLen") is PdfNumber { Value: >= 1 and <= int.MaxValue and var most } && most == Math.Floor(most) ? (int?)most : null);

    /// <summary>
    /// Why the form does not allow the field a value, as the warning says it, or null where it does. An empty value is
    /// always allowed. So is every value of a drop-down that can be typed in, of a field that has no options in the
    /// file, and of one with an option that is not text: that may be the value. (ISO 32000-1, 12.7.4.3 and 12.7.4.4: the
    /// maximum length of a text in characters; the value of a choice field as its options give it, unless it is a
    /// drop-down with the flag Edit.)
    /// </summary>
    private string? WhyNotAllowed(string value, OptionLists known)
    {
        if (value.Length == 0) return null;
        if (Type == PdfFieldType.Text)
        {
            return MaxLength is { } most && value.Length > most && CharactersOf(value) > most
                ? PdfWarningLog.Say($"The value of the field '{PdfForm.Cut(Name)}' is longer than the field allows: {most} characters at most (/MaxLen, {nameof(PdfFormField)}.{nameof(MaxLength)}). It is stored whole. A viewer, or a program that reads the form, may cut it or refuse it. Set a shorter value.") : null;
        }
        const int Combo = 1 << 17, Edit = 1 << 18;
        // The entries can share one list.
        HashSet<OptionList>? taken = null;
        bool Takes(PdfFormField entry)
        {
            // The flag Edit counts for a drop-down alone.
            if ((entry.Flags & (Combo | Edit)) == (Combo | Edit)) return true;
            var options = entry.ReadOptions(known);
            if (options.Count == 0 || taken?.Contains(options) == true) return true;
            if (!options.HasOther && options.First(value) is null) return false;
            if (_doubles is not null) (taken ??= new(ReferenceEqualityComparer.Instance)).Add(options);
            return true;
        }
        return Entries().All(Takes) ? null
            : $"The value of the field '{PdfForm.Cut(Name)}' is none of its options, and the field takes no other. It is stored as it was given. A viewer may show nothing chosen, and a program that reads the form may refuse it. Set one of {nameof(PdfFormField)}.{nameof(Options)}: where an option shows a text that is not its value, that is the value and not the text.";
    }

    /// <summary>
    /// Whether the name of a drawing of a button is that of an "on" state. One of more than 1,000 characters is none: the PDF
    /// specification allows a name 127 bytes, and it would be written with every box that has the state.
    /// </summary>
    internal static bool IsState(string name) => name != "Off" && name.Length <= FormAsRead.LongestState;

    /// <summary>The first "on" state that widgets have a drawing for, and whether one of them has a drawing for the state given. All are read.</summary>
    private static (string? First, bool Has) StateOf(IEnumerable<PdfDictionary> widgets, string? state)
    {
        string? first = null;
        bool has = false;
        foreach (var w in widgets)
        {
            if (w.GetDict("AP")?.Get("N") is not PdfDictionary n) continue;
            first ??= n.Entries.Keys.FirstOrDefault(IsState);
            has |= state is not null && IsState(state) && n.ContainsKey(state);
        }
        return (first, has);
    }

    /// <summary>
    /// What flattening draws for one widget of the field: the appearance it has, one made here, or nothing (null).
    /// A reason comes back in <paramref name="why"/> when the widget has something to show that cannot be drawn.
    /// What the field shows is kept in <paramref name="read"/>, for a caller that plans the widgets of the field one
    /// after another and changes nothing between them.
    /// </summary>
    internal PdfRef? Plan(PdfDictionary widget, out string? why, ref Choice? read)
    {
        why = null;
        IsCut = false;
        var existing = FormAsRead.NormalAppearance(widget);
        bool usable = existing?.Value is PdfStream;
        if (Type is PdfFieldType.CheckBox or PdfFieldType.RadioGroup)
        {
            // A box that stands alone may leave its state to the field's value. Whether it does is seen from the first
            // two widgets: counting them all for each made the work the square of their number.
            string? state = widget.GetName("AS") ?? (Widgets().Take(2).Count() == 1 ? Value : null);
            if (!usable && state is not (null or "Off")) why = "it is on, and has no appearance for that state";
            return existing;
        }
        // An appearance the field has is kept, whoever drew it and whatever the file says of its age: drawn again, it
        // could lose what its maker did, such as a smaller text or a format. Only SetValue takes one away. A field
        // without one is drawn here from its value, and shows nothing when it has no value.
        if (Type is not (PdfFieldType.Text or PdfFieldType.Choice) || usable) return existing;
        // Only the values are asked for here: a list without one is not drawn, and its options are not read, which
        // a file that is read strictly may refuse.
        bool empty = Type == PdfFieldType.Choice ? (read?.Chosen ?? ReadChosen()).Texts.Count == 0 : Value is not { Length: > 0 };
        if (empty) return null;
        // As SetValue draws it, in its own font; where that font is what stands in the way, a built-in one is tried in
        // the same pass, and the field is drawn in it only once every field is known to be drawn (DrawInBuiltIn).
        return WriteAppearance(widget, out why, ref read, takeOver: true);
    }

    /// <summary>Adds the places of this entry of which it is not certain that their drawing shows the value the field has.</summary>
    internal void AddUncertain(HashSet<PdfDictionary> places)
    {
        try
        {
            string? value = Value;
            Choice? read = null;
            foreach (var widget in Widgets()) if (!Shows(widget, value, ref read)) places.Add(widget);
        }
        // A fault in one field is not to stand in the way of setting another.
        catch (PdfFormatException) { places.Add(_dict); }
        catch (PdfNotSupportedException) { places.Add(_dict); }
    }

    private bool Shows(PdfDictionary widget, string? value, ref Choice? read)
    {
        var drawing = widget.GetDict("AP")?.Get("N");
        // A viewer that is asked shows the rich text of a field that has one, and no drawing of NuxPdf does.
        if (Type == PdfFieldType.Text && (Flags & 1 << 25) != 0 && Inherited("RV") is not null) return false;
        switch (Type)
        {
            case PdfFieldType.CheckBox or PdfFieldType.RadioGroup:
                if (drawing is not PdfDictionary states || widget.GetName("AS") is not { } state) return false;
                return value is { Length: > 0 } and not "Off" && states.ContainsKey(value) ? state == value : state == "Off";
            case PdfFieldType.Text or PdfFieldType.Choice:
                // Where there is nothing to draw, there is no drawing.
                bool empty = !IsList && value is not { Length: > 0 };
                if (drawing is not PdfStream stream) return empty && drawing is null && widget.GetDict("MK") is var look && look?.GetArray("BG") is null && look?.GetArray("BC") is null;
                string content = Encoding.Latin1.GetString(stream.Decode());
                // An empty field shows no text, and that of an empty string is none. Any other is certain only where NuxPdf draws the value just so.
                if (empty) return !System.Text.RegularExpressions.Regex.IsMatch(System.Text.RegularExpressions.Regex.Replace(content.Replace($"/{Arrow} Do", ""), @"(?<!\\|<[^<>]*)(\(\)|<>) Tj", ""), @"T[jJ]|['""]|\bDo\b|\bBI\b");
                return WriteAppearance(widget, out _, ref read)?.Value is PdfStream again && Encoding.Latin1.GetString(again.Decode()) == content
                    && Placed(again, "BBox") == Placed(stream, "BBox") && Placed(again, "Matrix") == Placed(stream, "Matrix");
            case PdfFieldType.PushButton: return drawing is PdfStream;
            default: return true;
        }
        // The numbers as they are in a file.
        static string? Placed(PdfStream of, string key) => of.Dictionary.GetArray(key) is { } all ? string.Join(' ', all.Items.Select(item => item?.Resolve() is PdfNumber number ? PdfNumber.Format(number.Value) : "?")) : null;
    }

    /// <summary>Draws a field that Plan found is drawn in a built-in font.</summary>
    internal PdfRef? DrawInBuiltIn(PdfDictionary widget, out string? why, ref Choice? read) => WriteAppearance(widget, out why, ref read, builtIn: true);

    /// <summary>The name of a font of the program that SetValue did not use, because it may not be embedded in a document that is edited.</summary>
    private string? _mayNotBeEdited;
    // Whether the last drawing in the field's own font gave up for a reason that lies in that font or its characters,
    // and that reason: where a built-in font does not stand in for it either, the field is refused for it, as before.
    private bool _fontStands;
    // Where SetValue drew the last widget in a built-in font: the font's name in the form's resources, and the default
    // appearance by which a viewer draws the same.
    private (string Key, PdfString Appearance)? _standsIn;
    private string? _ownWhy;

    /// <summary>Whether something visible of the value was cut off in the last drawing made of a widget.</summary>
    internal bool IsCut { get; private set; }

    /// <summary>
    /// Whether the field is a check box that is on. It is false for every other kind of field; which button of a
    /// radio group is on, <see cref="Value"/> says.
    /// </summary>
    public bool IsChecked => Type == PdfFieldType.CheckBox && Value is { } v && v != "Off";

    /// <summary>Refuses to set a field that is no longer part of the document: a save would lose the value.</summary>
    private void StillThere()
    {
        if (_form.Flattened) throw new InvalidOperationException($"Field '{PdfForm.Cut(Name)}' cannot be set: its form has been flattened, and the field is no longer part of the document.");
        _form.Follow();
        if (_form.Went(_dict)) throw new InvalidOperationException($"Field '{PdfForm.Cut(Name)}' cannot be set: it was only on pages that have been removed, and it is no longer part of the document.");
        if (_form.Lost(_dict)) throw new InvalidOperationException($"Field '{PdfForm.Cut(Name)}' cannot be set: it is no longer part of the document. Its form was flattened, or the pages it was on were removed.");
    }

    /// <summary>Sets the value of a text or choice field, or selects the named state of a radio group or check box.</summary>
    /// <remarks>
    /// A file may have several entries of one name and one type, where a name is for one field. To a viewer they are
    /// one field, and so they are here: <see cref="PdfForm.Fields"/> has the field once, <see cref="Value"/> is that
    /// of the first entry, and a value that is set is set in every entry and shown by every widget. Entries of one
    /// name and different types stay fields of their own. <see cref="PdfDocument.Warnings"/> names such a name.
    /// <para>
    /// A field can stand in several places. Each is drawn with the font, the size, the colour (<c>/DA</c>) and the
    /// alignment (<c>/Q</c>) it has of its own, and with those of the field or the form where it has none.
    /// </para>
    /// <para>
    /// A value that the field's font cannot write for certain, such as a Polish or Greek name in most forms, is drawn in
    /// the built-in font most like it, which is embedded in the file; the default appearance names that font until the
    /// field is set to a value its own font can write. At a size the field sets itself such a value is drawn smaller
    /// where it needs more room than the field has, but not below 4 points. A font of the program comes before the built-in one: see <see cref="PdfForm.Font"/>. A value that cannot be drawn at all, as with a
    /// character that no such font has, is stored and left to the viewer, and <see cref="PdfDocument.Warnings"/> says
    /// so until the field is set to a value that can be drawn: see <see cref="PdfWarningKind.FieldNotDrawn"/>.
    /// </para>
    /// <para>
    /// A value that has no room in the field, at a size the field sets itself, is stored whole and drawn as far as it has
    /// room. <see cref="PdfDocument.Warnings"/> says so until the field is set to a value that shows in full: see
    /// <see cref="PdfWarningKind.FieldValueCut"/>.
    /// </para>
    /// <para>
    /// A value that the form does not allow, as it is none of the <see cref="Options"/> of a field that takes no other or is
    /// longer than <see cref="MaxLength"/>, is stored too, and <see cref="PdfDocument.Warnings"/> says so until the field is
    /// set to one that is allowed: see <see cref="PdfWarningKind.FieldValueNotAllowed"/>. A radio group or a check box
    /// refuses such a value instead. It takes the name of a state, and the text that the form has for one (<c>/Opt</c>)
    /// where no state has that name: see <see cref="States"/>.
    /// </para>
    /// <para>
    /// Where the form is in the file as an XFA form too, that one is taken out, as it would keep the old value, and
    /// <see cref="PdfDocument.Warnings"/> says so: see <see cref="PdfWarningKind.XfaFormRemoved"/>. A call that is
    /// refused takes nothing out.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="PdfNotSupportedException">
    /// The file has several check boxes or radio groups of this name, and the boxes of one of them have no state of
    /// the name given, so the page could not show the value in every place. Nothing has been changed.
    /// <see cref="SetChecked"/> checks every check box of the name, each with its own state.
    /// </exception>
    /// <exception cref="PdfFormatException">
    /// The document was opened with <see cref="PdfOpenOptions.Strict"/>, and what the text of the field is drawn by
    /// has a fault that is read only now: its default appearance (<c>/DA</c>), or that of one of its places, is not page
    /// content, or the encoding of its font gives a code that is not a whole number. Nothing has been changed. Without
    /// Strict the fault is added to <see cref="PdfDocument.Warnings"/>, and the message says how the field is treated.
    /// </exception>
    /// <exception cref="ArgumentException">A radio group or check box has no state of that name.</exception>
    /// <exception cref="IOException"><see cref="PdfForm.Font"/> comes from a <see cref="PdfFontCollection"/>, is read only now, and its file cannot be read any more. Nothing has been changed.</exception>
    /// <exception cref="InvalidOperationException">
    /// The field is a push button, a signature or of a type not known. Or it is no longer part of the document: its form has
    /// been flattened, or every page it was on has been removed. Nothing has been changed.
    /// </exception>
    public void SetValue(string value)
    {
        using var turn = _form.TakeTurn();
        if (value is null)
            throw new ArgumentNullException(nameof(value), $"The value is null. Give an empty string to empty a text or choice field, or clear a check box with {nameof(SetChecked)}(false).");
        StillThere();
        switch (Type)
        {
            case PdfFieldType.Text or PdfFieldType.Choice:
                _form.Shares = new FieldShares(_form.Entries.Count, setting: true);
                try { SetTextValue(value); }
                finally { _form.Shares = null; }
                break;
            case PdfFieldType.CheckBox or PdfFieldType.RadioGroup:
                SetState(value);
                break;
            default:
                throw new InvalidOperationException($"Field '{PdfForm.Cut(Name)}' cannot be given a value: it is of the type {nameof(PdfFieldType)}.{Type}, which {nameof(SetValue)} cannot set. Values are set on text and choice fields, check boxes and radio groups.");
        }
        _form.Filled(this, field => field.SetValue(value));
    }

    /// <summary>How many characters a value has as a form counts them (/MaxLen): those of Unicode, with a line end as one.</summary>
    internal static int CharactersOf(string value) => LineEnds(value, ' ').EnumerateRunes().Count();

    /// <summary>
    /// Has a text field or a drop-down that is being made show a value. <paramref name="only"/> are the places that are new, where
    /// the others show the value already: drawing them all for each new one would cost the square of their number.
    /// </summary>
    internal void Show(string value, IReadOnlyCollection<PdfDictionary>? only, PdfFontFamily font)
    {
        _form.FontOfStyle = font;
        _form.Shares = new FieldShares(_form.Entries.Count, setting: true);
        try { SetTextValue(value, only); }
        finally { (_form.Shares, _form.FontOfStyle) = (null, null); }
    }

    /// <summary>Sets the value of a text field, a drop-down or a list, in every entry and every place it has, or draws it in some places alone.</summary>
    private void SetTextValue(string value, IReadOnlyCollection<PdfDictionary>? only = null)
    {
        var places = only?.Select(widget => (Entry: this, Widget: widget)) ?? AllWidgets();
        var options = _form.Shares!.Options;
        // A fault in what the text is drawn by is found here, before anything is changed: with Strict it is thrown.
        {
            foreach (var entry in Entries())
            {
                entry.FontOf(null, out _);
                if (Type == PdfFieldType.Choice) entry.ReadOptions(options); else entry.Inherited("MaxLen");
            }
            // And what a place has of its own, which is read here for the same reason.
            foreach (var (entry, w) in places)
            {
                if (w.Get("DA") is PdfString) entry.FontOf(w, out _);
                w.Get("Q");
                BorderOf(w);
                foreach (string color in new[] { "BG", "BC" })
                    if (w.GetDict("MK")?.GetArray(color) is { Count: 1 or 3 or 4 } parts) for (int i = 0; i < parts.Count; i++) parts.Number(i);
            }
        }
        // A font of the program may be read only when it is first asked for, and its file may have gone by then: that is found out here too.
        if (_form.HasFont || _form.FontOfStyle is not null)
            foreach (var (entry, w) in places) entry.ReadFontsOfTheProgram(w, value);
        string? whyNot = WhyNotAllowed(value, options);
        HashSet<PdfDictionary>? wereLeft = null;
        bool asked = only is null && _form.CameWithTheRequest;
        if (asked) foreach (var (entry, w) in places) if (_form.WasLeft(w) && entry.Value is { Length: > 0 }) (wereLeft ??= new(ReferenceEqualityComparer.Instance)).Add(w);
        _form.FieldsChange();
        foreach (var entry in Entries())
        {
            // SetText keeps the bytes of a value that says this already, so it makes a text of the old one. Any number of fields
            // can share a long one: the form makes its text once.
            if (entry._dict.Get("V") is PdfString { Bytes.Length: >= 1000 } old && _form.Texts.Of(old) != value) entry._dict["V"] = PdfString.FromText(value);
            else entry._dict.SetText("V", value);
            // What a field may keep beside its value is that of the old value now: the styled text of a text field,
            // and the positions of the chosen options of a list and how far it was scrolled.
            foreach (string stale in new[] { "RV", "I", "TI" }) entry._dict.Remove(stale);
        }
        // What an entry shows is read once for all its widgets: its value is set, and drawing changes none of it.
        (PdfFormField? Entry, Choice? Read) read = default;
        bool cut = only is not null && _form.IsCutNow(this);
        // Adobe Reader was seen to leave out a field of several lines with one Thai letter in it. The digits and the sign of the currency were not tried.
        bool thai = value.AsSpan().ContainsAnyInRange('\u0E01', '\u0E3A') || value.AsSpan().ContainsAnyInRange('\u0E40', '\u0E4E'), empties = only is not null && _form.MayShowEmptyNow(this);
        foreach (var (entry, w) in places)
        {
            if (!ReferenceEquals(read.Entry, entry)) read = (entry, Type == PdfFieldType.Choice ? entry.ReadChoice(options) : null);
            _form.AsBefore(w);
            // What was emptied shows its background and border, and needs no other font. A list shows its options too.
            bool empty = value.Length == 0 && !entry.IsList;
            var ap = entry.WriteAppearance(w, out string? why, ref read.Read, bare: empty && entry.BareWhenEmpty(w), setting: !empty);
            string? left = null;
            if (ap is null)
            {
                if (empty) ap = entry.WriteAppearance(w, out _, ref read.Read, bare: true);
                // A widget without a rectangle is nowhere, so nothing of it can be seen.
                if (!empty && w.GetArray("Rect") is { Count: >= 4 }) left = entry.CannotDraw(why);
            }
            else if (entry._standsIn is { } stand) _form.NowIn(stand.Key, w, stand.Appearance, (PdfStream)ap.Value);
            if (ap is null && ArrowOf(w) is { } arrow) _form.ArrowsOfUndrawn[w] = arrow;
            if (ap is not null) w["AP"] = new PdfDictionary { ["N"] = ap }; else w.Remove("AP");
            _form.LeaveToTheViewer(w, left);
            if (asked) _form.WasSet(w, left is null, wereLeft?.Contains(w) == true);
            cut |= ap is not null && entry.IsCut && !FormAsRead.Hidden(w);
            empties |= thai && ap is not null && entry.HasSeveralLines && !FormAsRead.Hidden(w);
        }
        _form.AskNoLonger();
        _form.Shown(this, cut);
        _form.Allowed(this, whyNot);
        _form.MayShowEmpty(this, empties);
    }

    /// <summary>
    /// Checks or clears a check box. Where the file has several check boxes of this name, every one is checked, each
    /// with the "on" state its own box has, or every one is cleared. An XFA form beside the fields is taken out, as
    /// <see cref="SetValue"/> does.
    /// </summary>
    public void SetChecked(bool isChecked)
    {
        using var turn = _form.TakeTurn();
        StillThere();
        if (Type != PdfFieldType.CheckBox)
            throw new InvalidOperationException($"Field '{PdfForm.Cut(Name)}' is not a check box: it is of the type {nameof(PdfFieldType)}.{Type}."
                + (Type is PdfFieldType.Text or PdfFieldType.Choice or PdfFieldType.RadioGroup ? $" Set its value with {nameof(SetValue)}." : ""));
        SetState(isChecked ? null : "Off");
        _form.Filled(this, field => field.SetChecked(isChecked));
    }

    /// <summary>
    /// Sets the state of that name, or with null checks the field: each entry of the file then takes its own "on"
    /// state, so that every box of the name is on and each entry stores the state its own boxes show. A state that
    /// is named has to be one that every entry with boxes has, or what is stored and what is shown would disagree.
    /// Everything is decided first, and then changed.
    /// </summary>
    private void SetState(string? state)
    {
        // Looked up, and not listed: any number of fields can share the states of one.
        var everywhere = StateOf(AllWidgets().Select(one => one.Widget), state);
        if (state is not (null or "Off") && everywhere is { First: not null, Has: false })
        {
            var texts = ReadStates();
            var all = texts.Texts;
            // What the file calls the state goes on from here, and not what a program calls it.
            state = texts.NameOf(state) ?? StateOfOption(state)
                ?? throw new ArgumentException($"Field '{PdfForm.Cut(Name)}' has no state '{PdfForm.Cut(state)}'. Available: {string.Join(", ", all.Take(10).Select(one => PdfForm.Cut(one) + (OptionOf(texts.NameOf(one) ?? one) is { } text && text != one ? $" ({PdfForm.Cut(text)})" : "")))}{(all.Count > 10 ? $", and {all.Count - 10} more" : "")}.", "value");
            everywhere.Has = true;
        }
        // A list of widgets that several entries share is gone through once, and gives each of them the same state.
        var shared = _doubles is null ? null : new Dictionary<PdfArray, string>(ReferenceEqualityComparer.Instance);
        var plan = new List<(PdfFormField Entry, string State, bool Walk)>();
        foreach (var entry in Entries())
        {
            var kids = shared is null ? null : entry._dict.GetArray("Kids");
            if (kids is not null && shared!.TryGetValue(kids, out string? known)) { plan.Add((entry, known, false)); continue; }
            var own = _doubles is null ? everywhere : StateOf(entry.Widgets(), state);
            if (state is not (null or "Off") && own is { First: not null, Has: false })
                throw new PdfNotSupportedException($"Field '{PdfForm.Cut(Name)}' cannot be set to the state '{PdfForm.Cut(TextOf(state))}': the file has several fields of this name, and the boxes of one of them have no such state, so the page could not show the value in every place. Nothing has been changed. {nameof(SetChecked)} checks every box of a check box of this name, each with its own state.");
            string takes = state ?? own.First ?? everywhere.First ?? "Yes";
            if (kids is not null) shared![kids] = takes;
            plan.Add((entry, takes, true));
        }
        _form.FieldsChange();
        foreach (var (entry, takes, walk) in plan)
        {
            entry._dict.Set("V", takes);
            if (!walk) continue;
            foreach (var w in entry.Widgets())
            {
                bool has = (w.GetDict("AP")?.Get("N") as PdfDictionary)?.ContainsKey(takes) ?? takes != "Off";
                w.Set("AS", has ? takes : "Off");
            }
        }
    }

    /// <summary>
    /// The buttons of an entry that the file gives a text of their own beside the name of their state (/Opt, ISO 32000-1,
    /// 12.7.4.2.3), which is often a number then: each with its state and its text, in the order of the buttons. A button
    /// is left out where it is not certain that the text is its own: one with no state or several, or whose number names
    /// another text of the list than its place does, as after a button was taken out.
    /// </summary>
    private IEnumerable<(string State, string Text)> ButtonOptions()
    {
        if (Inherited("Opt") is not PdfArray { Count: > 0 } opt) yield break;
        var texts = new TextsOnce(_form.Texts);
        string? TextAt(int at) => at < opt.Count && opt[at] is PdfString s ? texts.Of(s) : null;
        var kids = _dict.GetArray("Kids");
        for (int i = 0; i < Math.Min(opt.Count, kids?.Count ?? 1); i++)
        {
            if (TextAt(i) is not { } text || (kids is null ? _dict : kids[i]) is not PdfDictionary button || button.GetDict("AP")?.Get("N") is not PdfDictionary n) continue;
            var states = n.Entries.Keys.Where(IsState).Take(2).ToList();
            if (states.Count != 1) continue;
            if (int.TryParse(states[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number) && number != i && TextAt(number) is { } other && other != text) continue;
            yield return (states[0], text);
        }
    }

    /// <summary>The state of the buttons that have a text, or null where none has it, or not all that have it are of one state, in every entry.</summary>
    private string? StateOfOption(string text)
    {
        // An empty text says nothing of a button.
        if (text.Length == 0) return null;
        string? state = null;
        // Entries that share their buttons and texts are looked at once, so that no file makes the work the square of its size.
        var shared = _doubles is null ? null : new HashSet<(PdfArray?, PdfObject?)>();
        foreach (var entry in Entries())
        {
            if (shared is not null && entry._dict.GetArray("Kids") is { } kids && !shared.Add((kids, entry.Inherited("Opt")))) continue;
            bool has = false;
            foreach (var (its, option) in entry.ButtonOptions())
            {
                if (option != text) continue;
                if (its != (state ??= its)) return null;
                has = true;
            }
            if (!has) return null;
        }
        return state;
    }

    /// <summary>The text of a state, for a message.</summary>
    private string? OptionOf(string state) => ButtonOptions().Where(option => option.State == state).Select(option => option.Text).FirstOrDefault();

    /// <summary>
    /// Draws what a text field, a drop-down or a list shows on one widget, for <see cref="SetValue"/> and for
    /// flattening. It draws only what is certain to come out right: each character at the code the field's own font
    /// is known to have for it, placed by that font's own widths, or in a built-in font: with <paramref name="setting"/>
    /// the one <see cref="StandInFont"/> gives, for SetValue. For anything else it gives null, and
    /// <paramref name="why"/> says what stands in the way. A password is never drawn: its field gets its background
    /// and border. So does any field when only those are asked for (<paramref name="bare"/>), or nothing (null) when
    /// it has neither. Nor does it write a number beyond what a reader of PDF has to read, or one that is not a number:
    /// a field whose rectangle, text size, colours or placed text come to one is left to the viewer as well.
    /// </summary>
    private PdfRef? WriteAppearance(PdfDictionary widget, out string? why, ref Choice? read, bool bare = false, bool builtIn = false, bool takeOver = false, bool setting = false)
    {
        try
        {
            _fontStands = false;
            _standsIn = null;
            IsCut = false;
            return WriteAppearanceOf(widget, out why, bare, ref read, builtIn, takeOver, setting);
        }
        catch (NumberBeyondTheLimit)
        {
            // Thrown by Num alone, for a number that comes from the form's data: the widget's rectangle, its colours, the
            // size of its default appearance, or the widths of its font, which place its text.
            why = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"its appearance would hold a number beyond {PdfGraphics.MaxNumber} either way, or one that is not a number");
            return null;
        }
        finally
        {
            // Not kept with the field: kept for each of many fields, it outlives the collections of the heap.
            _ownWhy = null;
        }
    }

    /// <summary>What a place of the field says of its text, and how the letters look that other fonts may draw there, or null where none may.</summary>
    private (TextState State, string Family, bool Bold, bool Italic)? StyleOfPlace(PdfDictionary widget, bool read) =>
        AppearanceOf(widget) is { Bytes.Length: <= 1000 } da && _form.Once(da, () => TextStateOf(da, out _)) is { Size: 0 or >= 0.01 } state
            && StyleOfLetters(FontInForm(state.Key), state.Key, read, orComposite: true) is var (family, bold, italic) ? (state, family, bold, italic) : null;

    /// <summary>
    /// Has the fonts of the program read that may draw a value in a place of the field, which throws where one cannot be read any more. They are not read for a text that the field's
    /// own font is certain to show; a drop-down and a list may show other text than the value.
    /// </summary>
    private void ReadFontsOfTheProgram(PdfDictionary widget, string value)
    {
        if (value.Length == 0 && !IsList) return;
        // A line end is drawn as a space, and a soft hyphen as a hyphen.
        if (Type == PdfFieldType.Text && FontOf(widget, out _) is { } own && (value + " -").EnumerateRunes().All(rune => rune.Value is '\n' or '\r' || own.Shows(rune.Value))) return;
        if (StyleOfPlace(widget, read: true) is var (_, _, bold, italic)) _form.FontsOfTheProgram(bold, italic);
    }

    /// <summary>
    /// The fonts that are tried one after the other for a value that the field's own font cannot write: those of the program, each by itself; the built-in one
    /// (null); and all of them together, each for the characters that no font before it has. Only the built-in one where the program gave none, or where the field's font may show
    /// other things than letters.
    /// </summary>
    private List<FieldFont?> FontsToTry(PdfDictionary widget, bool read, bool setting)
    {
        List<FieldFont?> all = [null];
        _mayNotBeEdited = null;
        if (!_form.HasFont && _form.FontOfStyle is null) return all;
        if (StyleOfPlace(widget, read) is not var (state, family, bold, italic)) return all;
        var own = _form.FontsOfTheProgram(bold, italic).ToList();
        if (setting)
        {
            _mayNotBeEdited = own.Find(face => face is Fonts.TrueTypeFontFace { MayBeEdited: false })?.Name;
            own.RemoveAll(face => face is Fonts.TrueTypeFontFace { MayBeEdited: false });
        }
        // The built-in font by the same name it has where the program gave none.
        var last = PdfFontFamily.BuiltInOrNull(family, _form.LoadFamily)?.Get(bold, italic).Loaded;
        own.RemoveAll(face => ReferenceEquals(face, last));
        if (own.Count == 0) return all;
        all.InsertRange(0, own.Select(face => InOrder([face])));
        all.Add(InOrder(last is null ? [.. own] : [.. own, last]));
        return all;

        FieldFont InOrder(PdfFontFace[] faces)
        {
            var fonts = new FontsInOrder(faces);
            return new FieldFont(fonts.Name, state, fonts, null, new DrawnInOrder(fonts, face => _form.Bound(face, setting)), Colours(state))
            {
                Last = last is null ? null : (last, FormAsRead.KeyOfBuiltIn(family, bold, italic)),
            };
        }
    }

    /// <summary>A number of an appearance that is beyond what a reader of PDF has to read, or that is not a number.</summary>
    private sealed class NumberBeyondTheLimit : Exception;

    /// <summary>A number of an appearance as it is written, checked as the numbers of page content are.</summary>
    private static string Num(double v) => Math.Abs(v) <= PdfGraphics.MaxNumber ? PdfNumber.Format(v) : throw new NumberBeyondTheLimit();

    private const int LongestDrawn = 1_000_000, MostRows = 10_000;
    private static readonly string TooOften = PdfWarningLog.Say($"its text is long and shown in so many places that they come to more than {DrawnTexts.MostAgain:N0} characters, and {DrawnTexts.MoreForEachEntry:N0} for each field");

    /// <summary>Whether it is a text field that shows several lines. A password is not drawn, however the field is marked.</summary>
    private bool HasSeveralLines => Type == PdfFieldType.Text && (Flags & (1 << 12 | 1 << 13)) == 1 << 12;

    private PdfRef? WriteAppearanceOf(PdfDictionary widget, out string? why, bool bare, ref Choice? read, bool builtIn, bool takeOver, bool setting)
    {
        const int Multiline = 1 << 12, Password = 1 << 13, FileSelect = 1 << 20, Comb = 1 << 24;
        bool text = Type == PdfFieldType.Text, multiline = HasSeveralLines, list = IsList;
        why = "its widget has no rectangle";
        if (widget.GetArray("Rect") is not { Count: >= 4 } rect) return null;
        double w = Math.Abs(rect.Number(2) - rect.Number(0)), h = Math.Abs(rect.Number(3) - rect.Number(1));
        // The size of the appearance is written whatever it shows.
        Num(w); Num(h);
        var sb = Background(widget, w, h, out double border);
        why = null;
        if (bare)
        {
            // All sides of a border look the same, but an arrow is at the end of the text.
            if (ArrowOf(widget) is not null && widget.GetDict("MK")?.GetInt("R") is int way and (90 or 180 or 270))
            {
                if (way != 180) { (w, h) = (h, w); sb = Background(widget, w, h, out border); }
                return Finish(sb, w, h, WithArrow(null, widget), way);
            }
            return sb.Length > 0 ? Finish(sb, w, h, WithArrow(null, widget)) : null;
        }
        if (text && (Flags & Password) != 0) return Finish(sb, w, h, null);
        bool comb = text && (Flags & Comb) != 0;
        // The flag counts only beside a greatest length, and not in a field of several lines or one that names a file
        // (ISO 32000-1, table 228): there the field is drawn as if it had none.
        var boxes = comb && (Flags & (Multiline | FileSelect)) == 0 ? Inherited("MaxLen") : null;
        int turned = 0;
        if (widget.GetDict("MK")?.Get("R") is PdfNumber turn && turn.AsInt % 360 != 0)
        {
            turned = (turn.AsInt % 360 + 360) % 360;
            if (turned % 90 != 0 || turn.Value != turn.AsInt) { why = "its widget is turned by something other than a quarter turn"; return null; }
            // It is laid out upright, in a box as wide as the side its lines run along, and the appearance is turned.
            if (turned != 180) { (w, h) = (h, w); sb = Background(widget, w, h, out border); }
        }
        // Which of the fonts of the program draws the field is found again for the drawing, as it was in Plan.
        bool draws = builtIn;
        if (builtIn && _form.HasFont) (builtIn, takeOver) = (false, true);
        var chosen = builtIn ? BuiltInFont(widget, out why) : FontOf(widget, out why);
        _fontStands = chosen is null && !builtIn;
        FieldFont f = chosen!;
        // Where the field's own font is what stands in the way, Flatten and SetValue go on in the same pass with a built-in
        // font, and the field is refused for that reason where no built-in font stands in for it either. SetValue first
        // tries the font the form has under the name, where the field has one of that name in resources of its own.
        bool ofForm = setting, wasRead = false;
        List<FieldFont?>? others = null;
        int tried = 0;
        bool TakeOver(ref string? reason)
        {
            if (!(takeOver || setting) || !_fontStands) return false;
            _ownWhy ??= reason;
            if (ofForm)
            {
                ofForm = false;
                if (FontOf(widget, out _, ofForm: true) is { } other && other.Face != f?.Face) { f = other; return true; }
            }
            if (others is null) (wasRead, others) = (f is not null, FontsToTry(widget, f is not null, setting));
            while (tried < others.Count)
                if ((others[tried++] ?? (setting ? StandInFont(widget, wasRead, out reason) : BuiltInFont(widget, out reason))) is { } stand)
                {
                    f = stand;
                    return true;
                }
            return false;
        }
        if (chosen is null && !TakeOver(ref why)) return null;
        // Every character that is drawn needs a code in the font. The lines of a field of several lines are laid out as
        // a paragraph is, so there the characters that only steer where a line breaks are drawn as a paragraph draws them,
        // and a soft hyphen needs the code of the hyphen that is drawn where a line breaks at it. A built-in font draws
        // one character after the other: letters that join and marks placed on the character before are refused first, as
        // the font has glyphs for some of them.
        bool Certain(string drawn, out string? reason)
        {
            // Drawn in a built-in font only after Plan found the same text certain in the same font.
            if (builtIn) { reason = null; return true; }
            if (f.BuiltIn is not null) return (reason = BuiltInCertain(f, drawn, multiline, comb: boxes is not null)) is null;
            // On one line too, what shows nothing needs no code, such as the marks of direction around a copied phone number:
            // but for those that are refused, and for three that were always asked for.
            reason = drawn.EnumerateRunes().Where(rune => rune.Value != '\n' && (!multiline ? (IsPassedOver(rune) ? -1 : rune.Value) : rune.Value == Layout.LineBreaks.SoftHyphen ? '-' : f.Face.Steered(rune.Value)) is int drawnAs && drawnAs >= 0 && !f.Shows(drawnAs))
                .Select(rune => $"its font {f.Name} has no certain code for the character U+{rune.Value:X4}").FirstOrDefault();
            _fontStands |= reason is not null;
            return reason is null;
        }

        // A text field shows its value. A drop-down shows the display text of the chosen option, and a value that
        // is none of the options as it was typed. Where there is one line, a line end shows as a space.
        var choice = text ? null : read ??= ReadChoice(_form.Shares!.Options);
        string shown = text ? Value ?? "" : choice!.Display;
        // No page has room for so long a text: it is stopped at before anything is made of it.
        if (shown.Length > LongestDrawn) { why = PdfWarningLog.Say($"its text is longer than {LongestDrawn:N0} characters"); return null; }
        // What many places show is drawn in each: of a long text, only so often.
        DrawnTexts? counted = null;
        if (!list && !MayDraw(shown, shown.Length)) { why = TooOften; return null; }
        // The text of a choice field is one object wherever the file names one string, also in lists of the fields' own.
        bool MayDraw(object drawnText, long length)
        {
            var shares = _form.Shares!;
            // A text that costs no more than the rest of a field does is not counted. What SetValue draws is of the program,
            // and counted for each call by itself; but for the texts of options, which any number of calls can choose.
            bool ofOption = choice?.From is not null, ofForm = shares.Setting && ofOption;
            if (length <= (ofForm ? 5000 : 100)) return true;
            object source = shares.Setting && !ofOption ? shares : text ? (object?)Inherited("V") ?? this : drawnText;
            var drawn = ofForm ? _form.Known.Drawn : shares.Drawn;
            bool may = drawn.May(source, length, shares.Entries, out bool again);
            if (again) counted = drawn;
            return may;
        }
        shown = LineEnds(shown, multiline ? '\n' : ' ');
        int quadding = QuaddingOf(widget);
        CombPlaces? places = null;
        // Text that begins at the right stands there, unless the file says where it stands.
        bool turns = Bidi.Needs(shown);
        int fromRight = turns ? PdfGraphics.DirectionOf(shown) : 0;
        if (fromRight == 1) quadding = QuaddingGiven(widget) ?? 2;
        if (boxes is not null && (places = PlacesOf(boxes, shown, w, quadding, out why)) is null) return null;
        // A letter and its marks are drawn as one character where the font that draws the field has it. In a comb they stay
        // apart: whether the two take one box or two is not said anywhere.
        string Drawable(string value) => boxes is null ? f.Face.Joined(value) : value;
        while (!list && !Certain(Drawable(shown), out why)) if (!TakeOver(ref why)) return null;
        if (!list) shown = Drawable(shown);
        // Each box has a character of the text as it is seen.
        if (turns && places is not null) shown = AsSeen(shown, fromRight);

        if (places is not null && shown.EnumerateRunes().Select(rune => rune.Value).FirstOrDefault(c => f.Face.Printable(c) < 0, -1) is >= 0 and var unseen)
        {
            why = $"its text has the character U+{unseen:X4}, which shows nothing, and it has one box for each character";
            return null;
        }

        double textEnd = EndOfText(widget, w, h), width = Math.Max(1, textEnd - 4), size = f.Text.Size;
        // Thai and Lao have marks on two levels above a letter and one beneath it, up to 1.1 of the size: their lines stand further apart, and one line is smaller
        // where the size is left to NuxPdf. (The rows of a list stay as they are.)
        bool tall = !list && f.BuiltIn is not null && shown.AsSpan().ContainsAnyInRange('\u0E31', '\u0ECE') && shown.EnumerateRunes().Any(rune => PdfDocument.IsThaiOrLaoMark(rune.Value) || rune.Value is 0xE33 or 0xEB3);
        double apart = tall ? 1.45 : 1.15, onTop = tall ? 1.1 : 0.9;
        // The lines of a field of several lines: wrapped at the field's width by the widths of its own font, and a
        // line break in the value starts a new line.
        List<string> Wrapped()
        {
            counted?.Again(shown.Length);
            return Layout.LayoutEngine.LayoutParagraph(new Layout.Paragraph(shown), width, new Layout.LayoutContext(),
            new Layout.ResolvedStyle(new PdfFontFamily(f.Face), size, PdfColor.Black, false, false, false)).OfType<Layout.LineFragment>().Select(line => string.Concat(line.Pieces.Select(p => p.Text))).ToList();
        }
        if (size <= 0)
        {
            // No size of its own. The rows of a list are 12 points. Other text is 11 points in a field of several lines
            // and as high as the field allows in one line, 12 at most; and smaller where it takes that for all of it
            // to show, as a viewer makes it. A line of 4 points needs a field 6 points high.
            size = list ? 12 : multiline ? 11 : h < 6 ? 0 : Math.Clamp(h - 4, 4, 12);
            if (multiline) while (size >= 4 && Wrapped().Count * size * apart > h - 4) size -= 0.5;
            else if (places is not null) size = Math.Min(size, Math.Floor(places.LargestSize(shown, f.Face, w, over: false) * 100) / 100);
            else if (!list && new PdfFont(f.Face, 1).MeasureWidth(shown) is var unit && unit * size > width) size = Math.Floor(width / unit * 100) / 100;
            if (tall && !multiline) size = Math.Min(size, Math.Floor((h / 2 - 1) / 0.82 * 100) / 100);
            if (size < 4) { why = "its text does not fit in the field at 4 points, the smallest size for a field that has none of its own"; return null; }
        }
        else if (f.BuiltIn is not null && !list)
        {
            // A built-in font can be wider than the field's own, and what has no room at the field's size is cut off: the
            // text is drawn smaller then, so that all of it shows, but not below 4 points: there the rest is cut off.
            double fits = multiline ? LargestSize(size) : places is not null ? places.LargestSize(shown, f.Face, w, over: true)
                : new PdfFont(f.Face, 1).MeasureWidth(shown) is var one && one * size > width ? width / one : size;
            if (fits < size) size = Math.Min(size, Math.Max(4, Math.Floor(fits * 100) / 100));
        }
        // The largest size up to the field's at which all lines have room, or 4 where they have none at that. It is found
        // by halving: a field can ask for any size, and each try wraps the text.
        double LargestSize(double own)
        {
            bool Fits(double at) { size = at; return Wrapped().Count * at * apart <= h - 4; }
            double small = 4, large = own;
            if (own <= 4 || Fits(own)) small = own;
            else if (Fits(4)) for (int i = 0; i < 12; i++) if ((small + large) / 2 is var middle && Fits(middle)) small = middle; else large = middle;
            size = own;
            return small;
        }
        // At a size the field sets itself a character may stand over the lines of its box, as a W beside an I does, but
        // not in the character beside it or over the edge of the field. (Room for the rounding of the widths.)
        if (places is not null && size > places.LargestSize(shown, f.Face, w, over: true) + 0.001) { why = "its characters are too wide for its boxes at the size of its text"; return null; }
        double leading = size * apart;

        var rows = new List<(int Option, double Top, string Text)>();
        if (list)
        {
            // As many whole rows as have room. They start at the top of the list when all options have room, and else
            // at the first chosen one, without scrolling past the end; or where the form says the list was scrolled
            // to, when every chosen option shows from there. Chosen options that cannot all show are not drawn in part.
            var options = choice!.Options;
            int fit = Math.Max(1, (int)Math.Floor((h - 4) / leading)), first = choice.Picked.First, last = choice.Picked.Last;
            if (last - first >= fit) { why = "its chosen options do not all show in the list at once"; return null; }
            int start = options.Count <= fit ? 0 : Math.Min(first, options.Count - fit);
            if (Inherited("TI") is PdfNumber ti && ti.AsInt >= 0 && ti.AsInt <= first && last < ti.AsInt + fit) start = ti.AsInt;
            int end = Math.Min(options.Count, start + fit);
            if (end - start > MostRows) { why = PdfWarningLog.Say($"it shows more than {MostRows:N0} options at once"); return null; }
            // The short ones count together, by the list that has them, and each long one by itself.
            long length = 0, together = 0;
            for (int i = start; i < end; i++)
            {
                length += 20 + options[i].Display.Length;
                together += options[i].Display.Length > TextsOnce.Long ? 0 : 20 + options[i].Display.Length;
            }
            if (length > LongestDrawn) { why = PdfWarningLog.Say($"its text is longer than {LongestDrawn:N0} characters"); return null; }
            bool may = MayDraw(options, together);
            for (int i = start; i < end && may; i++) if (options[i].Display.Length > TextsOnce.Long) may = MayDraw(options[i].Display, options[i].Display.Length);
            if (!may) { why = TooOften; return null; }
            for (int i = start; i < end; i++) rows.Add((i, h - 2 - (i - start) * leading, LineEnds(options[i].Display, ' ')));
            string Drawn() => string.Join('\n', rows.Select(row => Drawable(row.Text)));
            while (!Certain(Drawn(), out why)) if (!TakeOver(ref why)) return null;
        }
        // Wrapping keeps the spaces a line of the value begins with, and drops those where a line is broken or ends,
        // which count where text is not placed from the left.
        // Flatten draws a field in a built-in font once no field is refused, so that a refusal costs no drawing.
        if (takeOver && !draws && f.BuiltIn is not null) return _form.InBuiltIn;

        // A character of a comb may take the whole width of its box, up to the edge of the field.
        double edge = places is null ? 1 : 0;
        var lines = list ? rows.Select(row => Drawable(row.Text)).ToList() : multiline ? Wrapped() : [shown];
        double baseline = (h - size) / 2 + size * 0.22, beside = 2, top = 2;
        // What a border wider than 1 point would cover of the text: the text goes aside where it has room, and the border is
        // drawn no wider than what is left. So all that shows with the thinnest border shows with every other.
        if (sb.Length > 0 && lines.Count > 0)
        {
            const double Apart = 0.5, Tail = 0.22, Accent = 0.22;
            double block = lines.Count * leading;
            if (border > 1 && (list || multiline)) top = Math.Clamp((h - block) / 2, 2, border + 1);
            double first = multiline ? h - top - size * onTop : baseline, last = multiline ? first - (lines.Count - 1) * leading : baseline;
            // The row of a chosen option is coloured from one side to the other.
            double above = list ? top : h - first - size * (Math.Max(f.Face.CapHeight, 0.72) + (lines.TrueForAll(line => Ascii.IsValid(line)) ? 0 : Accent)) - Apart;
            double below = list ? h - top - block : last - size * Tail - Apart;
            sb = Background(widget, w, h, out border, above, below);
            var measure = new PdfFont(f.Face, size);
            double sides = double.PositiveInfinity;
            if (places is null)
            {
                double widest = lines.Max(measure.MeasureWidth);
                if (border > 1) beside = Math.Clamp((w - widest) / 2, 2, border + 1);
                double start = StartOfLine(quadding, w, textEnd, beside, widest);
                sides = Math.Min(start, w - start - widest) - Apart;
            }
            else
            {
                int i = 0;
                foreach (var rune in shown.EnumerateRunes())
                {
                    double middle = places.Middle(i++);
                    sides = Math.Min(sides, Math.Min(middle, w - middle) - measure.MeasureWidth(rune.ToString()) / 2 - Apart);
                }
            }
            sb = Background(widget, w, h, out border, above, below, sides);
        }
        sb.Append("/Tx BMC q ").Append(Num(edge)).Append(' ').Append(Num(edge)).Append(' ').Append(Num(Math.Max(0, textEnd - 2 * edge))).Append(' ').Append(Num(Math.Max(0, h - 2 * edge))).Append(" re W n ");
        double bar = Math.Max(1, border);
        foreach (var row in rows.Where(row => choice!.Picked.Contains(row.Option)))
            sb.Append("q 0.6 0.75 0.85 rg ").Append(Num(bar)).Append(' ').Append(Num(row.Top + 2 - top - leading)).Append(' ').Append(Num(Math.Max(0, w - 2 * bar)))
              .Append(' ').Append(Num(leading)).Append(" re f Q ");
        sb.Append("BT ").Append(f.Operators(size)).Append(' ');
        void Show(string line, double y, bool ofValue = true)
        {
            double end;
            if (Bidi.Needs(line))
            {
                bool right = (list ? PdfGraphics.DirectionOf(line) : fromRight) == 1;
                double wide = new PdfFont(f.Face, size).MeasureWidth(line);
                int stands = list && right ? QuaddingGiven(widget) ?? 2 : quadding;
                // What has no room is cut where the text ends: at the left where it begins at the right. A drop-down has its arrow there.
                double x = right ? Math.Min(textEnd - 2, stands switch { 1 => (w + wide) / 2, 2 => textEnd - beside, _ => beside + wide }) - wide : StartOfLine(stands, w, textEnd, beside, wide);
                if (!ShowMarks(sb, f, size, line, right ? 1 : 0, x, y)) ShowText(sb, f, AsSeen(line, right ? 1 : 0), x, y);
                end = right ? textEnd - x : x + wide;
            }
            else end = ShowLine(sb, f, size, quadding, w, textEnd, beside, line, y);
            if (ofValue && !IsCut) IsCut = CutOff(f, size, line, end, y, textEnd, h, edge);
        }
        // Of a list, only the chosen options are its value: that others are cut, or are further up or down, loses nothing.
        if (list) for (int i = 0; i < rows.Count; i++) Show(lines[i], rows[i].Top + 2 - top - size * 0.9, choice!.Picked.Contains(rows[i].Option));
        else if (multiline)
        {
            double y = h - top - size * onTop;
            foreach (string line in lines) { Show(line, y); y -= leading; }
        }
        else
        {
            double y = baseline;
            if (places is null) Show(shown, y);
            else
            {
                var unit = new PdfFont(f.Face, size);
                int i = 0;
                foreach (var rune in shown.EnumerateRunes())
                {
                    string character = rune.ToString();
                    ShowText(sb, f, character, places.Middle(i++) - unit.MeasureWidth(character) / 2, y);
                }
                // Across, every character has room: that was looked at above.
                IsCut = CutOff(f, size, shown, 0, y, w, h, edge);
            }
        }
        sb.Append("ET Q EMC");
        var (resources, named) = f.BuiltIn is DrawnInOrder drawnIn ? _form.ResourcesOf(drawnIn, setting, f.Last) : (f.Resources, f.Key);
        if (f.Face is FontsInOrder) _form.CheckMarks(this, f.Face, lines);
        if (setting && named is { } key)
            _standsIn = (key, new PdfString(Encoding.Latin1.GetBytes(f.Colour + "/" + key + " " + Num(f.Text.Size <= 0 ? 0 : size) + " Tf")));
        return Finish(sb, w, h, WithArrow(resources, widget), turned);
    }

    /// <summary>
    /// Where the characters of a comb go: each in the middle of a box of its own, from the box <paramref name="First"/>.
    /// A character is a code point, also one that UTF-16 writes in two units.
    /// </summary>
    private sealed record CombPlaces(double Box, double First)
    {
        public double Middle(int character) => (First + character + 0.5) * Box;

        /// <summary>
        /// The largest size at which every character has room in its box, or where it may stand <paramref name="over"/>
        /// the lines of its box, at which none reaches into the character beside it or over the edge of the field.
        /// </summary>
        public double LargestSize(string text, PdfFontFace face, double width, bool over)
        {
            var unit = new PdfFont(face, 1);
            double most = double.PositiveInfinity, before = 0;
            int i = 0;
            foreach (var rune in text.EnumerateRunes())
            {
                double half = unit.MeasureWidth(rune.ToString()) / 2, middle = Middle(i++);
                most = Math.Min(most, over ? Math.Min(Math.Min(middle, width - middle) / half, Box / (before + half)) : Box / 2 / half);
                before = half;
            }
            return most;
        }
    }

    /// <summary>
    /// The places of a text in as many boxes as the field's greatest length (/MaxLen) says, or null with the reason in
    /// <paramref name="why"/>. The field's quadding places the text as a whole: from the first box, up to the last, or
    /// in the middle, where as many boxes stay empty before it as after it. Where that cannot be, the specification
    /// does not say which box it starts in. Nothing here is made for each box: a file can ask for any number of them.
    /// </summary>
    private static CombPlaces? PlacesOf(PdfObject boxes, string text, double width, int quadding, out string? why)
    {
        why = "the number of its boxes (/MaxLen) is not a whole number from 1 to 2147483647";
        if (boxes is not PdfNumber { Value: >= 1 and <= int.MaxValue and var count } || count != Math.Floor(count)) return null;
        double empty = count - text.EnumerateRunes().Count();
        why = empty < 0 ? "its text has more characters than the field has boxes"
            : quadding == 1 && empty % 2 != 0 ? FormattableString.Invariant($"its text is centred and leaves {empty} of its {count} boxes empty, an odd number, so it cannot stand in the middle") : null;
        return why is not null ? null : new CombPlaces(width / count, quadding switch { 1 => empty / 2, 2 => empty, _ => 0 });
    }

    /// <summary>
    /// What a choice field shows: its values, its options, which of them are chosen with the first and the last, and
    /// the text a drop-down shows. It is the same for every widget of the field, so it is read once for all of them:
    /// read for each, a list of 4,000 options on 4,000 widgets took 2 GB to flatten, the square of them (NUXPDF-97).
    /// </summary>
    internal sealed record Choice(ChosenValues Chosen, OptionList Options, PickedOptions Picked, string Display, PdfArray? From);

    private Choice ReadChoice(OptionLists known)
    {
        var chosen = ReadChosen();
        var options = ReadOptions(known);
        // A list that has no options shows its values, and a drop-down one that is none of them.
        var from = options.Count > 0 ? Inherited("Opt") as PdfArray : null;
        if (options.Count == 0) options = chosen.AsOptions;
        var picked = ReadPicked(options, chosen);
        string display = chosen.Texts.FirstOrDefault() ?? "";
        if (options.First(display) is { } at) display = options[at].Display; else if (!IsList) from = null;
        return new Choice(chosen, options, picked, display, from);
    }

    /// <summary>The values of a choice field, which a list box that takes several keeps in an array.</summary>
    private ChosenValues ReadChosen()
    {
        var value = Inherited("V");
        // A list of one string is that string.
        if (value is PdfArray { Count: 1 } one && one[0] is PdfString only) value = only;
        // Fields that have one value show the same: they can share the object, or have a short text each.
        object? by = value is PdfString { Bytes.Length: < 1000 } s ? s.ToText() : value;
        if (by is not null && _form.Shares!.Values.TryGetValue(by, out var known)) return known;
        var texts = value switch
        {
            PdfArray a => TextsOf(a),
            PdfString or PdfStream => [_form.Texts.Of(value)!],
            _ => new List<string>(),
        };
        texts.RemoveAll(text => text.Length == 0);
        var read = new ChosenValues(texts);
        if (by is not null) _form.Shares!.Values[by] = read;
        return read;
    }

    private List<string> TextsOf(PdfArray values)
    {
        var texts = new TextsOnce(_form.Texts);
        return values.Items.Select(item => item.Resolve()).OfType<PdfString>().Select(texts.Of).ToList();
    }

    /// <summary>
    /// The options of a choice field in order: the value each stands for and the text it shows. An option that is
    /// not text keeps its place, without a value and empty: the positions of the chosen options count it. A stream is no
    /// text here and is not unpacked: a small file could have many that unpack to gigabytes. What was read is kept in
    /// <paramref name="known"/>, for a caller that changes nothing of it in between.
    /// </summary>
    private OptionList ReadOptions(OptionLists known)
    {
        if (Inherited("Opt") is not PdfArray opt) return [];
        // The property Options and SetValue read them at each call, up to a bound, and Flatten once.
        bool setting = _form.Shares is not { Setting: false };
        if (known.TryGetValue(opt, out var options)) return options;
        if (setting && _form.Known.Of(opt) is { } before) return known[opt] = before;
        options = [];
        var texts = new TextsOnce(_form.Texts);
        foreach (var item in opt.Items)
            options.Add(item.Resolve() switch
            {
                PdfString s => (texts.Of(s), texts.Of(s)),
                PdfArray { Count: >= 2 } pair when pair[0] is PdfString export && pair[1] is PdfString display => (texts.Of(export), texts.Of(display)),
                PdfArray { Count: 1 } one when one[0] is PdfString only => (texts.Of(only), texts.Of(only)),
                _ => (null, ""),
            });
        if (setting) _form.Known.Keep(opt, options, texts.Length);
        options.Repeats = texts.Repeats;
        return known[opt] = options;
    }

    /// <summary>
    /// Which options are chosen: those the field's list of positions names, when that list agrees with its value in
    /// full (two options may stand for the same value), and else every option that stands for one of the values.
    /// </summary>
    private PickedOptions ReadPicked(OptionList options, ChosenValues chosen)
    {
        var shares = _form.Shares!;
        var values = chosen.Set;
        // The options that stand for the values. The texts are compared here, once for all fields that share the two.
        if (!shares.Picked.TryGetValue((options, chosen, null), out var all)) shares.Picked[(options, chosen, null)] = all = new PickedOptions(options.All(values));
        if (Inherited("I") is not PdfArray positions) return all!;
        if (!shares.Picked.TryGetValue((options, chosen, positions), out var agreed))
        {
            if (!shares.Positions.TryGetValue(positions, out var named))
            {
                var sorted = positions.Items.Select(item => item.Resolve() is PdfNumber n ? n.AsInt : -1).Order().ToArray();
                shares.Positions[positions] = named = sorted.Where((place, i) => i == 0 || place != sorted[i - 1]).ToArray();
            }
            // They agree when each stands for one of the values, and together they stand for as many as there are.
            bool agrees = named.Length > 0 && named[0] >= 0 && named[^1] < options.Count && Array.TrueForAll(named, all!.Contains) && options.ValuesAt(named) == values.Count;
            shares.Picked[(options, chosen, positions)] = agreed = agrees ? new PickedOptions(named) : null;
        }
        return agreed ?? all!;
    }

    /// <summary>
    /// A default appearance as far as text is drawn by it: its operators, where the size stands among them, the
    /// font's name there and in the resources, and the size, which is 0 or less when it is left to whoever draws.
    /// </summary>
    private sealed record TextState(string[] Tokens, int SizeAt, string Name, string Key, double Size)
    {
        public string Operators(double size) => string.Join(' ', Tokens.Select((token, i) => i == SizeAt ? Num(size) : token));
    }

    /// <summary>
    /// The font of a field as far as text can be drawn in it for certain: its name as a message gives it, the default
    /// appearance that sets it, the characters it is known to show, and the resources that hold it.
    /// A built-in font that stands in for the field's own has the document's font for it, and the colours of the
    /// default appearance, which it is drawn in; and where SetValue draws in it, its name in the form's resources.
    /// </summary>
    private sealed record FieldFont(string Name, TextState Text, PdfFontFace Face, PdfObject? Resources, FontBinding? BuiltIn = null, string Colour = "", string? Key = null)
    {
        /// <summary>Among fonts of the program: the built-in one that comes last, and its name in the form's resources.</summary>
        public (PdfFontFace Face, string Key)? Last { get; init; }

        /// <summary>Whether a character, as it is drawn, has a code in the font for certain; one that is not drawn has.</summary>
        public bool Shows(int drawn) => BuiltIn is null ? ((FieldFace)Face).Shows(drawn) : Face.Printable(drawn) is var printed && (printed < 0 || Face.Has(printed));

        /// <summary>The operators that set the font, the size and the colour.</summary>
        public string Operators(double size)
        {
            if (BuiltIn is not DrawnInOrder own) return BuiltIn is null ? Text.Operators(size) : Colour + "/NuxF " + Num(size) + " Tf";
            own.Start(Num(size));
            return Colour.TrimEnd();
        }
    }

    /// <summary>
    /// The built-in font that draws a place of the field where its own font cannot: the one <see cref="TextFontOf"/> gives
    /// for the font, without kerning. Null, with the reason in <paramref name="why"/>, where none can stand in for it: for a
    /// default appearance that is not one font, a size and a colour, and for a font not known to be one of text. Such
    /// a field is refused for what its own font gave.
    /// </summary>
    private FieldFont? BuiltInFont(PdfDictionary widget, out string? why)
    {
        why = "its default appearance (/DA) is not one font, a size and a colour";
        var da = AppearanceOf(widget);
        // Read and told of once already, by the field's own font.
        if (da is null || _form.Once(da, () => TextStateOf(da, out _)) is not { } state) return null;
        if (state.Size < 0 || state.Size is > 0 and < 0.01) { why = "the size its default appearance (/DA) gives its text is below 0, or above 0 and below a hundredth of a point"; return null; }
        why = "its default appearance (/DA) is longer than 1,000 bytes";
        if (da.Bytes.Length > 1000) return null;
        // The font by the name the form gives it, or where the form has none of that name, by that name alone.
        PdfDictionary? font = null;
        var d = _dict;
        for (int i = 0; d is not null && font is null && i < 32; i++, d = d.GetDict("Parent")) font = d.GetDict("DR")?.GetDict("Font")?.GetDict(state.Key);
        font ??= _form.Dictionary.GetDict("DR")?.GetDict("Font")?.GetDict(state.Key);
        // Chosen once for the fields that share a default appearance and a font, as the field's own font is read once.
        var of = _form.ChosenFor(da);
        if (!of.TryGetValue((object?)font ?? da, out object? chosen)) of[(object?)font ?? da] = chosen = ChooseBuiltIn(state, font);
        why = chosen is null ? _ownWhy : null;
        return (FieldFont?)chosen;
    }

    private FieldFont? ChooseBuiltIn(TextState state, PdfDictionary? font)
    {
        if (TextFontOf(font, state.Key) is not var (named, bold, italic)) return null;
        var face = PdfFontFamily.BuiltInForForm(named, _form.LoadFamily).Get(bold, italic).WithKerning(false);
        var (binding, resources) = _form.BuiltIn(face);
        return new FieldFont(face.FamilyName, state, face, resources, binding, Colours(state));
    }

    /// <summary>What a default appearance has beside its font and size: colours, each operator with its numbers.</summary>
    private static string Colours(TextState state) => string.Concat(state.Tokens.Where((_, i) => i < state.SizeAt - 1 || i > state.SizeAt + 1).Select(token => token + " "));

    /// <summary>
    /// The built-in font SetValue draws a place in that its own font cannot draw: the one Flatten takes for the font.
    /// Where the font is of no family of text that is known, Flatten takes none, as it may show other things than
    /// letters. SetValue does take one where the font was <paramref name="read"/>, so that its codes are those of
    /// letters, and it lacks one of the value: a sans-serif font, or one with serifs or of fixed width where its
    /// description says that. And it does where the form has no font of the name, unless the name is one of symbols.
    /// </summary>
    private FieldFont? StandInFont(PdfDictionary widget, bool read, out string? why)
    {
        // The default appearance has been read, and is one font, a size and a colour: else the font was not the reason.
        why = _ownWhy;
        if (AppearanceOf(widget) is not { Bytes.Length: <= 1000 } da || _form.Once(da, () => TextStateOf(da, out _)) is not { Size: 0 or >= 0.01 } state) return null;
        if (StyleOfLetters(FontInForm(state.Key), state.Key, read, orComposite: false) is not var (family, bold, italic)) return null;
        if (_form.StandIn(family, bold, italic) is var (key, face, binding, resources))
            return new FieldFont(face.FamilyName, state, face, resources, binding, Colours(state), key);
        why = MissingFonts;
        return null;
    }

    /// <summary>The font that a field, or else the form, has under a name.</summary>
    private PdfDictionary? FontInForm(string key) => Line().Append(_form.Dictionary).Select(d => d.GetDict("DR")?.GetDict("Font")?.GetDict(key)).FirstOrDefault(found => found is not null);

    /// <summary>
    /// The built-in family most like a font of the form that shows letters, bold and italic as that is, or null for one that may show other things. With <paramref name="orComposite"/>
    /// also a composite font, as forms from East Asia have, unless its name is one of symbols.
    /// </summary>
    private static (string Family, bool Bold, bool Italic)? StyleOfLetters(PdfDictionary? font, string key, bool read, bool orComposite)
    {
        if (TextFontOf(font, key) is { } known) return known;
        string named = font?.GetName("BaseFont") ?? key;
        bool Says(string word) => named.Contains(word, StringComparison.OrdinalIgnoreCase);
        bool composite = orComposite && font?.GetName("Subtype") == "Type0";
        if (!read && (font is not null && !composite || SymbolNames.Any(Says))) return null;
        var descriptor = font?.GetDict("FontDescriptor") ?? (composite ? font!.GetArray("DescendantFonts") is { Count: > 0 } under ? (under[0] as PdfDictionary)?.GetDict("FontDescriptor") : null : null);
        int flags = descriptor?.GetInt("Flags") ?? 0;
        return ((flags & 1) != 0 ? "Cousine" : (flags & 2) != 0 ? "Tinos" : "Arimo", (descriptor?.GetInt("FontWeight") ?? 0) >= 600 || Says("bold"), (flags & 64) != 0 || Says("italic") || Says("oblique"));
    }

    // Acrobat's names for its two symbol fonts, and what the names of others have in common.
    private static readonly string[] SymbolNames = ["ZaDb", "Symb", "ding", "code"];
    private const string MissingFonts = "NuxPdf.Fonts.dll, which holds the built-in fonts, is missing or damaged";

    /// <summary>What the warning says of a value that SetValue could not draw, for the reason given.</summary>
    private string CannotDraw(string? why) =>
        $"The value of the field '{PdfForm.Cut(Name)}' could not be drawn, because {why}. It is stored, and the file asks viewers to draw the fields (/NeedAppearances). A viewer may leave characters of the value out, and many draw every other field anew as well, so that fields nobody set can look different. "
        + (why == MissingFonts ? "Deploy NuxPdf.Fonts.dll with the program, next to NuxPdf.dll: it is installed with the NuxPdf package."
            // Elsewhere a mark is joined with its letter already, where one character is both.
            : (Flags & 1 << 24) != 0 && why!.Contains(MarkText, StringComparison.Ordinal) ? $"Normalizing the text ({nameof(String)}.{nameof(string.Normalize)}()) may join each mark with its letter into one character that can be drawn."
            : _mayNotBeEdited is { } font ? $"The font {font} was not used: it says that it may not be embedded in a document that is edited (fsType in its table OS/2). {nameof(PdfForm.Flatten)} can draw the value in it."
            : why!.Contains(HasNoCharacter, StringComparison.Ordinal) || why.Contains(HasTheCharacter, StringComparison.Ordinal) ? $"To have it drawn, give the form a font that has its characters ({nameof(PdfForm)}.{nameof(PdfForm.Font)}) before you set the value."
            : $"To be sure of what is seen, set a value that can be drawn, or draw the text on the page in a font that has its characters ({nameof(PdfGraphics)}.{nameof(PdfGraphics.DrawString)}).");

    /// <summary>
    /// The built-in family that stands in for a font of the form, with the style its name or descriptor gives, or null
    /// where the font is not known to be one of text: its family is not in <see cref="TextFamilies"/>, or its
    /// descriptor does not say it is nonsymbolic and not symbolic. A symbol font or one of pictures or bars, as
    /// Wingdings or Code39, shows other pictures at the codes of letters, and no list of them is complete. The name is
    /// that of the font (/BaseFont), and one without a name is not known to be of text. Nor is a Type 3 font, even with
    /// a name: its characters are drawings in the file, which can show anything. Only where the form does not have the
    /// font (null) is the name <paramref name="key"/>, which the default appearance has for it.
    /// </summary>
    internal static (string Family, bool Bold, bool Italic)? TextFontOf(PdfDictionary? font, string key)
    {
        if (font?.GetName("Subtype") == "Type3") return null;
        var descriptor = font?.GetDict("FontDescriptor");
        int flags = descriptor?.GetInt("Flags") ?? 0;
        if (descriptor is not null && ((flags & 32) == 0 || (flags & 4) != 0) || TextFamily(font is null ? WithoutNumber(key) : font.GetName("BaseFont")) is not var (family, bold, italic)) return null;
        return (family, bold || (descriptor?.GetInt("FontWeight") ?? 0) >= 600, italic || (flags & 64) != 0);
    }

    /// <summary>A name without the number that merging two forms can put after it: Helv for Helv_2. See PdfDocument.FormFonts.cs.</summary>
    private static string WithoutNumber(string key)
    {
        string cut = key.TrimEnd("0123456789".ToCharArray());
        return cut.Length < key.Length && cut.Length > 1 && cut[^1] == '_' ? cut[..^1] : key;
    }

    /// <summary>
    /// The family of a font's name in <see cref="TextFamilies"/>, and the style its name gives. A subset's tag, six
    /// capitals and a plus, is cut, and the name is compared in small letters, without spaces, hyphens, underscores
    /// and commas, and else without the words at its end of a style, a width, a weight, PostScript or a maker's edition,
    /// also as the makers shorten them: Arial,BoldItalic, TimesNewRomanPS-BoldMT and HelveticaNeueLTStd-BdCn are of
    /// Arial, Times New Roman and Helvetica Neue. A word of a style never says the family. A name longer
    /// than 127 characters, the most the PDF specification allows one (ISO 32000-1, Annex C), is of no family: it is
    /// looked up again after each word that is cut, which for a name without end would be the square of its length.
    /// </summary>
    private static (string Family, bool Bold, bool Italic)? TextFamily(string? name)
    {
        if (name is null or { Length: > 127 }) return null;
        var given = name.AsSpan();
        if (given.Length > 7 && given[6] == '+' && !given[..6].ContainsAnyExceptInRange('A', 'Z')) given = given[7..];
        var families = TextFamilies.ByName.GetAlternateLookup<ReadOnlySpan<char>>();
        if (families.TryGetValue(given, out var known)) return known;
        Span<char> plain = stackalloc char[given.Length];
        int length = 0;
        foreach (char c in given) if (c is not (' ' or '-' or '_' or ',')) plain[length++] = char.ToLowerInvariant(c);
        ReadOnlySpan<char> n = plain[..length];
        bool bold = false, italic = false;
        while (!families.TryGetValue(n, out known))
        {
            string? cut = null;
            // The number of a weight, as in Helvetica Neue 55 Roman.
            if (n.Length > 0 && char.IsAsciiDigit(n[^1])) { n = n[..^1]; continue; }
            foreach (string end in (ReadOnlySpan<string>)["bold", "italic", "oblique", "regular", "roman", "mt", "ps",
                "std", "pro", "lt", "narrow", "condensed", "cond", "cn", "light", "medium", "book", "semi", "demi", "extra", "ultra", "black", "heavy", "blk", "hv", "bd", "it", "obl", "md", "rg", "th"])
                if (n.EndsWith(end, StringComparison.Ordinal)) { cut = end; break; }
            if (cut is null) return null;
            bold |= cut is "bold" or "demi" or "black" or "heavy" or "blk" or "hv" or "bd";
            italic |= cut is "italic" or "oblique" or "it" or "obl";
            n = n[..^cut.Length];
        }
        return (known.Family, bold, italic);
    }

    /// <summary>
    /// The families of text that a built-in font stands in for, each with the one most like it: by their names in
    /// small letters without spaces, and by the four letters Acrobat gives the standard fonts of a form, as they are
    /// written, with their style. A class of its own, so that the table is made only once a form needs it: most forms
    /// are drawn in their own fonts.
    /// </summary>
    private static class TextFamilies
    {
        internal static readonly System.Collections.Frozen.FrozenDictionary<string, (string Family, bool Bold, bool Italic)> ByName = System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(new (string Family, string Names)[]
        {
            ("Arimo", "helvetica helveticaneue arial arimo verdana tahoma calibri candara corbel aptos segoe segoeui microsoftsansserif trebuchetms lucidasans lucidagrande liberationsans dejavusans notosans opensans roboto sourcesanspro ptsans gillsans frutiger univers optima futura avenir myriad myriadpro centurygothic franklingothic newsgothic tradegothic akzidenzgrotesk arialunicodems lucidasansunicode nimbussans nimbussansl freesans lato montserrat publicsans nta"),
            ("Tinos", "times timesnewroman tinos georgia cambria constantia garamond palatino palatinolinotype bookantiqua bookmanoldstyle centuryschoolbook baskerville minion minionpro timesten timeseuropa garamondpremier adobegaramond agaramond adobecaslon acaslon sabon bembo utopia charter merriweather nimbusroman nimbusromno9l freeserif newcenturyschlbk liberationserif dejavuserif notoserif sourceserifpro ptserif"),
            ("Cousine", "courier couriernew cousine consolas lucidaconsole lucidasanstypewriter liberationmono dejavusansmono notosansmono sourcecodepro ptmono menlo monaco andalemono nimbusmono nimbusmonol freemono lettergothic robotomono"),
        }.SelectMany(row => row.Names.Split(' ').Select(name => (Name: name, Font: (row.Family, false, false))))
            .Concat(new (string Name, string Family, bool Bold, bool Italic)[]
            {
                ("Helv", "Arimo", false, false), ("HeBo", "Arimo", true, false), ("HeOb", "Arimo", false, true), ("HeBO", "Arimo", true, true),
                ("TiRo", "Tinos", false, false), ("TiBo", "Tinos", true, false), ("TiIt", "Tinos", false, true), ("TiBI", "Tinos", true, true),
                ("Cour", "Cousine", false, false), ("CoBo", "Cousine", true, false), ("CoOb", "Cousine", false, true), ("CoBO", "Cousine", true, true),
            }.Select(four => (four.Name, Font: (four.Family, four.Bold, four.Italic))))
            .ToDictionary(row => row.Name, row => row.Font, StringComparer.Ordinal), StringComparer.Ordinal);
    }

    /// <summary>
    /// Why a built-in font does not draw a text as the field shows it, or null where it does, in one pass over it. Letters
    /// that join, and a mark placed on the character before, are what refuse it first. Else the first character
    /// that is not drawn does: a control character, which the own font would not draw either; a byte order mark on one
    /// line, which the own font refuses there too and drops where lines are laid out; U+FFFD, which is what is read
    /// where the file has half of a surrogate pair or bytes that are no character, so that what the text says is not
    /// known; or a character the font has no glyph for. Marks are drawn where the font has a place for them at their letter, and those of Thai and Lao also where they come without one, but none in a box of its own. A text of which nothing would be drawn is refused for what the
    /// own font gave.
    /// </summary>
    private string? BuiltInCertain(FieldFont f, string drawn, bool multiline, bool comb)
    {
        bool printed = false, own = f.Face is FontsInOrder;
        string? stands = null;
        int at = 0, letter = 0;    // the Hebrew letter that a point belongs to
        var letters = comb ? null : LetterWithMarks.In(drawn, f.Face);
        foreach (var rune in drawn.EnumerateRunes())
        {
            int c = rune.Value;
            bool placed = LetterWithMarks.ArePlacedAt(letters, at);
            at += rune.Utf16SequenceLength;
            // No mark and no letter that joins comes before U+0300.
            if (c >= 0x300)
            {
                if (!comb && c is >= 0x591 and <= 0x5C7 && Layout.LineBreaks.IsMark(rune) && letter > 0) placed = ReferenceEquals(f.Face.For(letter), f.Face.For(c)) && f.Face.Has(c);
                else if (!Layout.LineBreaks.IsMark(rune)) letter = c is >= 0x5D0 and <= 0x5F2 or >= 0xFB1D and <= 0xFB4F ? c : 0;
                if (!placed && (comb || !PdfDocument.IsThaiOrLaoMark(c)) && Unshaped(rune) is { } unshaped) return unshaped;
            }
            else letter = 0;
            // Every built-in font has the printable characters of ASCII.
            if (c is >= 0x20 and < 0x7F && (!own || f.Face.Has(c))) { printed = true; continue; }
            if (c == '\n' || stands is not null) continue;
            if (c is < 0x20 or (>= 0x7F and < 0xA0)) stands = $"its text has the control character U+{c:X4}, which NuxPdf does not draw";
            else if (c == 0xFEFF && !multiline) stands = "its text has a byte order mark (U+FEFF), which NuxPdf does not draw on one line";
            else if (c == 0xFFFD) stands = "its text has a character that cannot be read (U+FFFD), such as half of a surrogate pair";
            else
            {
                printed |= f.Face.Printable(c) >= 0;
                int drawnAs = !multiline ? c : c == Layout.LineBreaks.SoftHyphen ? '-' : f.Face.Steered(c);
                if (drawnAs >= 0 && !f.Shows(drawnAs)) stands = f.Face is FontsInOrder { Count: > 1 } ? $"none of the fonts {f.Name} {HasTheCharacter} U+{c:X4}"
                    : own ? $"the font {f.Name} {HasNoCharacter} U+{c:X4}" : $"the built-in font {f.Name} {HasNoCharacter} U+{c:X4}";
            }
        }
        return stands ?? (printed ? null : _ownWhy);
    }

    /// <summary>Whether a field of one line leaves a character out of what it draws, in its own font as in a built-in one.</summary>
    private static bool IsPassedOver(Rune rune) =>
        PdfFontFace.IsNeverShown(rune.Value) && rune.Value is not (0x200B or 0x2060 or 0xFEFF) && Unshaped(rune) is null;

    private const string HasNoCharacter = "has no character", HasTheCharacter = "has the character";
    private const string MarkText = "its text has a mark that is placed on the character before it";

    /// <summary>Why a character cannot be drawn one after the other from the left, or null when it can.</summary>
    private static string? Unshaped(Rune rune)
    {
        int c = rune.Value;
        // Arabic, Syriac, Thaana, N'Ko and the others to U+08FF, their presentation forms (to U+FEFC: U+FEFF is the byte
        // order mark), and the scripts from right to left beyond the first plane. Hebrew is before them and in U+FB1D to U+FB4F.
        if (c is >= 0x600 and <= 0x8FF or >= 0xFB50 and <= 0xFDFF or >= 0xFE70 and <= 0xFEFC or >= 0x10800 and <= 0x10FFF or >= 0x1E800 and <= 0x1EFFF)
            return $"its text is in a script from right to left whose letters NuxPdf does not join (U+{c:X4})";
        // The controls that turn what follows to the left. Those that keep it to the right, end it or leave it to the
        // text, as they come with copied phone numbers and dates, change nothing where nothing runs from right to left.
        if (c is 0x202B or 0x202E or 0x2067) return $"its text has a character that turns what follows it from right to left (U+{c:X4}), which NuxPdf does not draw";
        if (Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark or System.Globalization.UnicodeCategory.EnclosingMark)
            return $"{MarkText} (U+{c:X4}), which NuxPdf does not draw";
        return null;
    }

    /// <summary>A font of the form as it was read: its face, or why text cannot be drawn in it, with {0} for its name.</summary>
    private sealed record ReadFont(FieldFace? Face, string? Why);

    /// <summary>
    /// A font of a form as far as text is drawn in it: the characters it shows for certain, each with the code its
    /// encoding has for it and the width the font gives that code, as a fraction of the size.
    /// </summary>
    private sealed class FieldFace(Dictionary<int, (byte Code, double Width)> glyphs, double capHeight) : PdfFontFace
    {
        public override string Name => "";
        public override double Ascent => 0.9;
        public override double Descent => 0.2;
        public override double LineHeightFactor => 1.15;
        // From that of Courier to that of Verdana: a file can say anything.
        internal override double CapHeight => Math.Clamp(capHeight / 1000, 0.56, 0.73);
        public bool Shows(int codePoint) => glyphs.ContainsKey(codePoint);
        internal override bool Has(int codePoint) => Shows(codePoint);
        public byte Code(int codePoint) => glyphs[codePoint].Code;
        public override double GetAdvance(int codePoint) => glyphs.TryGetValue(codePoint, out var glyph) ? glyph.Width : 0;
        internal override FontBinding Bind(PdfDocument doc) => throw new NotSupportedException();
    }

    /// <summary>
    /// The character that each glyph name of the standard Latin character set stands for: the 229 names that
    /// StandardEncoding, MacRomanEncoding, WinAnsiEncoding and PDFDocEncoding use. Written from the table of that
    /// character set in Annex D.2 of the PDF specification (ISO 32000-1); each text lists names in the order of their
    /// characters, from the character given. An encoding's /Differences names the character of a code with these.
    /// </summary>
    private static readonly Dictionary<string, int> LatinGlyphs = new (int First, string Names)[]
    {
        (0x20, "space exclam quotedbl numbersign dollar percent ampersand quotesingle parenleft parenright asterisk plus comma hyphen period slash"),
        (0x30, "zero one two three four five six seven eight nine colon semicolon less equal greater question at"),
        (0x41, "A B C D E F G H I J K L M N O P Q R S T U V W X Y Z bracketleft backslash bracketright asciicircum underscore grave"),
        (0x61, "a b c d e f g h i j k l m n o p q r s t u v w x y z braceleft bar braceright asciitilde"),
        (0xA1, "exclamdown cent sterling currency yen brokenbar section dieresis copyright ordfeminine guillemotleft logicalnot"),
        (0xAE, "registered macron degree plusminus twosuperior threesuperior acute mu paragraph periodcentered cedilla onesuperior ordmasculine guillemotright"),
        (0xBC, "onequarter onehalf threequarters questiondown Agrave Aacute Acircumflex Atilde Adieresis Aring AE Ccedilla Egrave Eacute Ecircumflex Edieresis"),
        (0xCC, "Igrave Iacute Icircumflex Idieresis Eth Ntilde Ograve Oacute Ocircumflex Otilde Odieresis multiply Oslash Ugrave Uacute Ucircumflex Udieresis"),
        (0xDD, "Yacute Thorn germandbls agrave aacute acircumflex atilde adieresis aring ae ccedilla egrave eacute ecircumflex edieresis igrave iacute"),
        (0xEE, "icircumflex idieresis eth ntilde ograve oacute ocircumflex otilde odieresis divide oslash ugrave uacute ucircumflex udieresis yacute thorn ydieresis"),
        (0x131, "dotlessi"), (0x141, "Lslash lslash"), (0x152, "OE oe"), (0x160, "Scaron scaron"), (0x178, "Ydieresis"), (0x17D, "Zcaron zcaron"), (0x192, "florin"),
        (0x2C6, "circumflex caron"), (0x2D8, "breve dotaccent ring ogonek tilde hungarumlaut"), (0x2013, "endash emdash"),
        (0x2018, "quoteleft quoteright quotesinglbase"), (0x201C, "quotedblleft quotedblright quotedblbase"), (0x2020, "dagger daggerdbl bullet"),
        (0x2026, "ellipsis"), (0x2030, "perthousand"), (0x2039, "guilsinglleft guilsinglright"), (0x2044, "fraction"), (0x20AC, "Euro"), (0x2122, "trademark"),
        (0x2212, "minus"), (0xFB01, "fi fl"),
    }.SelectMany(run => run.Names.Split(' ').Select((name, i) => (Name: name, Character: run.First + i))).ToDictionary(glyph => glyph.Name, glyph => glyph.Character, StringComparer.Ordinal);

    private static readonly char[] WhiteSpace = ['\0', '\t', '\n', '\f', '\r', ' '];

    /// <summary>
    /// The font that the default appearance of a place of the field names (<see cref="AppearanceOf"/>; that of the field
    /// itself without a widget), when text can be drawn in it for certain. Null, with the reason
    /// in <paramref name="why"/>, for a font whose codes or widths are not known exactly. The default appearance and
    /// the font are read once for the form: most of its fields share them. With <paramref name="ofForm"/> the font is
    /// the one the form has under the name, and not one that the field has in resources of its own.
    /// </summary>
    private FieldFont? FontOf(PdfDictionary? widget, out string? why, bool ofForm = false)
    {
        why = "its default appearance (/DA) is not one font, a size and a colour";
        var da = AppearanceOf(widget);
        if (da is null || _form.Once(da, () => Told(TextStateOf(da, out string? fault), fault is null ? null
                : $"A default appearance of the form (/DA), '{IO.PdfParser.Shown(Encoding.Latin1.GetString(da.Bytes))}', is not written as page content is: {fault}. No text is drawn by it")) is not { } state) return null;
        // A size below 0 is no size, and one this small is not written as it is: an appearance has four decimal places.
        if (state.Size < 0 || state.Size is > 0 and < 0.01) { why = "the size its default appearance (/DA) gives its text is below 0, or above 0 and below a hundredth of a point"; return null; }
        // What a default appearance says goes into the drawing of every field that has it, and none that is sound is
        // long: a field is not drawn by a longer one, so that no file makes each of its fields cost what it weighs.
        why = "its default appearance (/DA) is longer than 1,000 bytes";
        if (da.Bytes.Length > 1000) return null;
        string name = PdfForm.Cut(state.Name);
        var holder = (ofForm ? [] : Line()).Append(_form.Dictionary).FirstOrDefault(d => d.GetDict("DR")?.GetDict("Font")?.GetDict(state.Key) is not null);
        why = $"its font {name} is not in the form's resources (/DR)";
        if (holder?.GetDict("DR")!.GetDict("Font")!.GetDict(state.Key) is not { } font) return null;
        var read = _form.Once(font, () => Told(Read(font, out string? fault), fault is null ? null
            : $"The encoding of a font of the form, '{IO.PdfParser.Shown(font.GetName("BaseFont") ?? "")}', {fault}. No text is drawn in it", fault is null ? null : TextFontOf(font, state.Key)?.Family))!;
        why = read.Why is null ? null : string.Format(read.Why, name);
        return read.Face is null ? null : new FieldFont(name, state, read.Face, _form.ResourcesOf(holder));
    }

    /// <summary>
    /// What was read of an object many fields share, after its fault, if it has one, was told: a warning of the
    /// document, and with <see cref="PdfOpenOptions.Strict"/> a refusal, each time the object is asked for.
    /// </summary>
    private T Told<T>(T read, string? fault, string? standIn = null)
    {
        // A fault of a font of text is one of the font alone: the field is drawn in the built-in font for it.
        if (fault is not null) _form.Fault(fault + (standIn is not null
            ? $": {nameof(PdfFormField.SetValue)} draws a field that has it in the built-in font {standIn}, and so does {nameof(PdfForm.Flatten)} where such a field has a value and no drawing."
            : $": {nameof(PdfFormField.SetValue)} leaves a field that has it to the viewer, and {nameof(PdfForm.Flatten)} refuses a form in which such a field has a value and no drawing."));
        return read;
    }

    /// <summary>
    /// A default appearance as far as it is one font, a size and a colour, and nothing else: anything else could move
    /// the text or change its widths. What is not page content at all is a fault of the file, and
    /// <paramref name="fault"/> says which.
    /// </summary>
    private static TextState? TextStateOf(PdfString da, out string? fault)
    {
        fault = null;
        // A number as page content writes it: digits with a sign and a point at most, no exponent, NaN or infinity.
        static bool Written(string token) => System.Text.RegularExpressions.Regex.IsMatch(token, @"^[+-]?([0-9]+\.?[0-9]*|\.[0-9]+)\z");
        // And no further than a reader of PDF has to read. The tokens go into the appearance as they are.
        static bool Number(string token, out double value) =>
            Written(token) & double.TryParse(token, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value)
            && Math.Abs(value) <= PdfGraphics.MaxNumber;
        // The default appearance is page content, not text for a person: one character for each byte, so that the
        // bytes go into the appearance stream as they are.
        string[] tokens = Encoding.Latin1.GetString(da.Bytes).Split(WhiteSpace, StringSplitOptions.RemoveEmptyEntries);
        int tf = Array.IndexOf(tokens, "Tf");
        if (tf < 0) return null;
        if (tf < 2 || !tokens[tf - 2].StartsWith('/') || !Written(tokens[tf - 1])) fault = "the operator Tf, which sets the font and the size of the text, does not come after a name and a number";
        if (fault is not null) return null;
        // A size beyond what a reader of PDF has to read is a fault as such a number of a colour is.
        if (!Number(tokens[tf - 1], out double size)) fault = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"the size the operator Tf gives the text is further than {PdfGraphics.MaxNumber} from 0");
        // A name of regular characters: any other would end the name where it stands in the appearance.
        if (fault is not null || tokens[tf - 2].AsSpan(1).IndexOfAny("()<>[]{}/%") >= 0) return null;
        // Beside the font, colours alone: each operator after exactly the numbers it takes, and nothing left over.
        // Another operator is more than is drawn here and no fault: it takes what stands before it, whatever that is.
        int operands = 0;
        bool numbers = true, more = false;
        for (int i = 0; i <= tokens.Length; i++)
        {
            string token = i == tf - 2 || i == tokens.Length ? "" : tokens[i];
            if (i == tf - 2) i = tf;
            int takes = token switch { "" => 0, "g" or "G" => 1, "rg" or "RG" => 3, "k" or "K" => 4, _ => -1 };
            if (takes < 0 && !char.IsAsciiLetter(token[0]) && token[0] is not ('\'' or '"' or '*' or '%')) { operands++; numbers &= Number(token, out _); continue; }
            if (takes >= 0 && (takes != operands || !numbers))
            {
                fault = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"a colour operator does not come after exactly the numbers it takes (one for g, three for rg, four for k), each written as page content writes a number and no further than {PdfGraphics.MaxNumber} either way");
                return null;
            }
            more |= takes < 0;
            (operands, numbers) = (0, true);
        }
        if (more) return null;
        // The name as the resources have it: its bytes, with each #xx for the byte it stands for.
        string name = tokens[tf - 2], key = NameText.Written(Encoding.Latin1.GetBytes(name[1..]));
        return new TextState(tokens, tf - 1, name, key, size);
    }

    private static ReadFont Read(PdfDictionary font, out string? fault)
    {
        fault = null;
        string baseFont = font.GetName("BaseFont") ?? "";
        var descriptor = font.GetDict("FontDescriptor");
        // One of the standard Latin fonts, which the viewer supplies: its codes and widths are known without a file.
        bool standard = Fonts.CoreFontMetrics.All.Any(known => known.Name == baseFont) && descriptor?.Entries.Keys.Any(key => key.StartsWith("FontFile", StringComparison.Ordinal)) != true;
        var encoding = font.Get("Encoding");
        string? codes = (encoding as PdfName)?.Value ?? (encoding as PdfDictionary)?.GetName("BaseEncoding") ?? (encoding is null or PdfDictionary && standard ? "StandardEncoding" : null);
        // Widths count from the code the font says they begin at: without it they place nothing for certain.
        var widths = font.Get("FirstChar") is PdfNumber ? font.GetArray("Widths") : null;
        int first = font.GetInt("FirstChar");
        string? why = font.GetName("Subtype") is not ("Type1" or "TrueType") ? "its font {0} is not a simple font (Type 1 or TrueType)"
            : baseFont is "Symbol" or "ZapfDingbats" || ((descriptor?.GetInt("Flags") ?? 0) & 4) != 0 ? "its font {0} is a symbol font"
            : baseFont.Length > 7 && baseFont[6] == '+' && baseFont.Take(6).All(char.IsAsciiLetterUpper) ? "its font {0} holds only the characters its file used (a subset)"
            : codes is not ("WinAnsiEncoding" or "MacRomanEncoding" or "StandardEncoding") ? "the encoding of its font {0} is not one NuxPdf knows exactly"
            : widths is null && (!standard || font.Get("Widths") is not null) ? "the widths of its font {0} are not known"
            : null;
        if (why is not null) return new ReadFont(null, why);

        // The character each code shows for certain (0: none). First by the base encoding: Windows-1252 as the library
        // maps it, without the soft hyphen, which that encoding shows as a hyphen; in the other encodings only the
        // printable ASCII characters that have the same code in all three.
        var shows = new int[256];
        if (codes != "WinAnsiEncoding") for (int c = 0x20; c <= 0x7E; c++) shows[c] = c is 0x27 or 0x60 ? 0 : c;
        else foreach (int c in Enumerable.Range(0x20, 0xE0).Concat(LatinGlyphs.Values))
            if (c != 0xAD && Fonts.StandardFontFace.ToWinAnsi(c) is >= 0 and int code) shows[code] = c;
        // Then, code by code, what the encoding names in its place. A name that is none of the standard ones, as
        // /.notdef is none, leaves its code without a character. What is neither a number nor a name is no code. A
        // number that is not whole is a fault of the file: one reader cuts it and another rounds it, so the codes of
        // the names after it are not certain, and nothing is drawn in the font.
        int next = -1;
        foreach (var item in (encoding as PdfDictionary)?.GetArray("Differences")?.Items ?? [])
            if (item.Resolve() is PdfNumber code)
            {
                next = code.Value is >= 0 and < 256 ? (int)code.Value : -1;
                if (code.Value == Math.Floor(code.Value)) continue;
                fault = PdfWarningLog.Say($"gives the code of a character as {code.Value}, which is not a whole number (/Differences), so the codes of the names after it are not certain");
                return new ReadFont(null, "the encoding of its font {0} gives a code that is not a whole number (/Differences)");
            }
            else if (item.Resolve() is PdfName glyph && next is >= 0 and < 256) shows[next++] = LatinGlyphs.GetValueOrDefault(glyph.Value);
        // A character is drawn with the lowest code that shows it and has a width: the font's own width for that code,
        // or for a standard font without widths the one the library knows for the character.
        var glyphs = new Dictionary<int, (byte, double)>();
        var known = widths is null ? Fonts.StandardFontFace.Get(baseFont) : null;
        for (int code = 0; code < 256; code++)
        {
            int c = shows[code];
            double width = c == 0 ? 0
                : known is not null ? Fonts.StandardFontFace.ToWinAnsi(c) >= 0 ? known.GetAdvance(c) : 0
                : code >= first && (long)code - first < widths!.Count && widths[code - first] is PdfNumber { Value: > 0 } own ? own.Value / 1000 : 0;
            if (width > 0) glyphs.TryAdd(c, ((byte)code, width));
        }
        // The usual height of capitals where the font does not say it.
        double capitals = Fonts.CoreFontMetrics.All.FirstOrDefault(one => one.Name == baseFont)?.CapHeight ?? (descriptor?.Get("CapHeight") as PdfNumber)?.Value ?? 0;
        return new ReadFont(new FieldFace(glyphs, capitals > 0 ? capitals : 660), null);
    }

    /// <summary>
    /// The widget's background and border, which the old appearance carried. <paramref name="border"/> is what the border
    /// takes at the left and the right of the field. Above, below and beside the text it takes no more than the room there,
    /// but for the 1 point that it always had.
    /// </summary>
    private StringBuilder Background(PdfDictionary widget, double w, double h, out double border, double above = double.PositiveInfinity, double below = double.PositiveInfinity, double beside = double.PositiveInfinity)
    {
        border = 0;
        var sb = new StringBuilder();
        if (widget.GetDict("MK") is not { } mk) return sb;
        if (ColorOps(mk.GetArray("BG"), fill: true) is { } bg) sb.Append(bg).Append("0 0 ").Append(Num(w)).Append(' ').Append(Num(h)).Append(" re f ");
        if (ArrowOf(widget) is not null) AppendArrow(sb, BorderBesideArrow(widget), w, h);
        if (ColorOps(mk.GetArray("BC"), fill: false) is not { } bc) return sb;
        var (width, style, dashes) = BorderOf(widget);
        // One that is wider than the field has room for fills it.
        if (width > 1) width = Math.Min(width, Math.Max(1, Math.Min(w, h) / 2));
        double room = Math.Max(1, style == "U" ? below : Math.Min(Math.Min(above, below), beside));
        // Raised or sunk, it takes its width twice.
        bool twice = style is "B" or "I" && Math.Min(w, h) >= 4 * width;
        if (twice && Math.Min(width, Math.Max(1, room / 2)) is var each && 2 * each <= room) width = each; else (twice, width) = (false, Math.Min(width, room));
        string half = Num(width / 2);
        sb.Append(bc).Append(Num(width)).Append(" w ");
        if (style == "U")
        {
            sb.Append("0 ").Append(half).Append(" m ").Append(Num(w)).Append(' ').Append(half).Append(" l S ");
            return sb;
        }
        border = width;
        if (style == "D") sb.Append(dashes);
        sb.Append(half).Append(' ').Append(half).Append(' ').Append(Num(w - width)).Append(' ').Append(Num(h - width)).Append(" re S ");
        // Raised or sunk: inside the border one more of its width, light and dark, or dark and light.
        if (!twice) return sb;
        border = 2 * width;
        string near = Num(width), inner = Num(2 * width), right = Num(w - width), innerRight = Num(w - 2 * width), top = Num(h - width), innerTop = Num(h - 2 * width);
        sb.Append(style == "B" ? "1 g " : "0.5 g ").Append($"{near} {near} m {near} {top} l {right} {top} l {innerRight} {innerTop} l {inner} {innerTop} l {inner} {inner} l f ");
        sb.Append(style == "B" ? "0.5 g " : "0.75 g ").Append($"{near} {near} m {right} {near} l {right} {top} l {innerRight} {innerTop} l {innerRight} {inner} l {inner} {inner} l f ");
        return sb;
    }

    /// <summary>The name that the arrow of a drop-down has among the resources of a drawing.</summary>
    private const string Arrow = "DropDownArrow";
    private const double ArrowWide = 4.4, ArrowHigh = 2.8;

    /// <summary>
    /// The arrow in the drawing of a drop-down that NuxPdf made, or null. Few viewers show one before somebody clicks. It is a drawing of its own among
    /// the resources, so the drawing itself tells that it has one, also in a file that was saved, and <see cref="SetValue"/> keeps it. A viewer that draws the
    /// field anew leaves it out. On the page beneath the field it would stay, beside the arrow of a viewer that has its own. What another program
    /// has under the name is none: the arrow is known by all that it draws.
    /// </summary>
    private static PdfRef? ArrowIn(PdfDictionary drawing) =>
        drawing.GetDict("Resources")?.GetDict("XObject")?[Arrow] is PdfRef { Value: PdfStream one } found && _areArrows.GetValue(one, static one => new(IsArrow(one))).Value ? found : null;

    // Many fields have one arrow, which is looked at once.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PdfStream, System.Runtime.CompilerServices.StrongBox<bool>> _areArrows = new();

    private static bool IsArrow(PdfStream one)
    {
        if (one.RawData.Length > 200 || one.Dictionary.GetArray("BBox") is not { Count: 4 } box) return false;
        if (box.Number(0) != 0 || box.Number(1) != 0 || box.Number(2) != ArrowWide || box.Number(3) != ArrowHigh) return false;
        try { return System.Text.RegularExpressions.Regex.IsMatch(Encoding.Latin1.GetString(one.Decode()), $@"\A[0-9.]+ [0-9.]+ [0-9.]+ {System.Text.RegularExpressions.Regex.Escape(ArrowShape)}\z"); }
        catch (PdfFormatException) { return false; }
        catch (PdfNotSupportedException) { return false; }
    }

    private static readonly string ArrowShape = $"rg 0 {Num(ArrowHigh)} m {Num(ArrowWide)} {Num(ArrowHigh)} l {Num(ArrowWide / 2)} 0 l f";

    private PdfRef? ArrowOf(PdfDictionary widget) => !IsDropDown ? null
        : widget.GetDict("AP")?.Get("N") is PdfStream drawing ? ArrowIn(drawing.Dictionary) : _form.ArrowsOfUndrawn.GetValueOrDefault(widget);

    /// <summary>Gives a widget that has no drawing yet one with nothing but an arrow of this color, by which the drawings that follow have one.</summary>
    internal static void StartWithArrow(PdfDictionary widget, PdfRef arrow) =>
        widget["AP"] = new PdfDictionary { ["N"] = Finish(new StringBuilder(), 0, 0, new PdfDictionary { ["XObject"] = new PdfDictionary { [Arrow] = arrow } }) };

    internal static PdfRef ArrowIn(PdfColor color) =>
        Finish(new StringBuilder($"{Num(color.R)} {Num(color.G)} {Num(color.B)} {ArrowShape}"), ArrowWide, ArrowHigh, null);

    /// <summary>The resources of a drawing with the arrow of the widget, where it has one.</summary>
    private PdfObject? WithArrow(PdfObject? resources, PdfDictionary widget)
    {
        if (ArrowOf(widget) is not { } arrow) return resources;
        var own = resources?.Resolve() is PdfDictionary of ? new PdfDictionary(of) : new PdfDictionary();
        own["XObject"] = own.GetDict("XObject") is { } others ? new PdfDictionary(others) { [Arrow] = arrow } : new PdfDictionary { [Arrow] = arrow };
        return own;
    }

    /// <summary>Whether a drawing has something that is of use to a field alone: the arrow of a drop-down, or what <see cref="FormAsRead.KeepsBefore"/> reads.</summary>
    internal static bool HasOfField(PdfStream drawing, bool dropDown) =>
        drawing.Dictionary.GetDict("Resources") is { } of && (dropDown && ArrowIn(drawing.Dictionary) is not null || FormAsRead.ForgetBefore(new PdfDictionary(of)));

    /// <summary>The drawing of a field without that, for a page on which there is nothing to choose or to type any more. Many fields can share one.</summary>
    internal static PdfRef WithoutOfField(PdfRef from, bool dropDown, Dictionary<PdfStream, PdfRef> made)
    {
        var drawing = (PdfStream)from.Value;
        if (made.TryGetValue(drawing, out var known)) return known;
        var dict = new PdfDictionary(drawing.Dictionary);
        var resources = new PdfDictionary(dict.GetDict("Resources")!);
        dict["Resources"] = resources;
        FormAsRead.ForgetBefore(resources);
        PdfRef Same() => made[drawing] = new PdfRef(new PdfStream(dict, drawing.RawData) { Origin = drawing.Origin, OriginNumber = drawing.OriginNumber, Home = drawing.Home });
        if (!dropDown || ArrowIn(dict) is null) return Same();
        string content = Encoding.Latin1.GetString(drawing.Decode());
        string without = System.Text.RegularExpressions.Regex.Replace(content, $@"\bq [-0-9. ]+ cm /{Arrow} Do Q ", "");
        // One that another program wrote anew is left as it is.
        if (without.Length == content.Length) return Same();
        foreach (string key in new[] { "Length", "Filter", "DecodeParms" }) dict.Remove(key);
        var drawings = new PdfDictionary(resources.GetDict("XObject")!);
        drawings.Remove(Arrow);
        if (drawings.Entries.Count > 0) resources["XObject"] = drawings; else resources.Remove("XObject");
        return made[drawing] = new PdfRef(PdfStream.Create(Encoding.Latin1.GetBytes(without), compress: true, dict));
    }

    /// <summary>Draws the arrow of a drop-down at the right end of the field, in the color of its border.</summary>
    /// <remarks>
    /// Adobe Reader draws a button of its own over that end. In two pictures of it at one zoom (1.9 pixels to a point) that button was
    /// 17 pixels wide in a field 18.5 points high: 8.9 points, up to the inner side of the border. The arrow ends less than 6 points from there. So the button
    /// covers it also where it stays 17 pixels wide, up to 2.9 pixels to a point.
    /// </remarks>
    private static void AppendArrow(StringBuilder sb, double border, double w, double h)
    {
        if (ArrowPlace(border, w, h) is not var (left, scale)) return;
        sb.Append($"q {Num(scale)} 0 0 {Num(scale)} {Num(left)} {Num((h - ArrowHigh * scale) / 2)} cm /{Arrow} Do Q ");
    }

    /// <summary>Where that arrow starts, and how large it is; null in a field that has no room for one.</summary>
    private static (double Left, double Scale)? ArrowPlace(double border, double w, double h)
    {
        double line = Math.Min(border, Math.Min(w, h) / 2);
        // Smaller where the field is lower than a line of small text.
        double scale = Math.Clamp((h - 2 * line) / 12, 0, 1), left = w - line - (1.4 + ArrowWide) * scale;
        return left <= line || scale < 0.01 ? null : (left, scale);
    }

    private static double BorderBesideArrow(PdfDictionary widget) => widget.GetDict("MK")?.GetArray("BC") is null ? 0 : BorderOf(widget).Width;

    /// <summary>Where the room for the text of a field ends: at its edge, or before the arrow of a drop-down.</summary>
    private double EndOfText(PdfDictionary widget, double w, double h) =>
        ArrowOf(widget) is not null && ArrowPlace(BorderBesideArrow(widget), w, h) is var (left, _) && left >= 4 ? left : w;

    /// <summary>
    /// The width of a widget's border in points, its style (S, D, B, I or U) and the operator of its dashes: by its border style
    /// (/BS), or where it has none by /Border (ISO 32000-1, 12.5.2 and 12.5.4). What neither says, or says wrongly, is 1 point, solid, and dashes of 3 points.
    /// </summary>
    private static (double Width, string Style, string Dashes) BorderOf(PdfDictionary widget)
    {
        var style = widget.GetDict("BS");
        var older = style is null ? widget.GetArray("Border") : null;
        var width = style is not null ? style.Get("W") : older is { Count: >= 3 } ? older[2] : null;
        var dashes = style is not null ? style.GetArray("D") : older is { Count: >= 4 } ? older[3] as PdfArray : null;
        string dash = "[3] 0 d ";
        // Many widgets can share a list without end, and no border has more than a few lengths.
        if (dashes is { Count: >= 1 and <= 10 } && Enumerable.Range(0, dashes.Count).Select(i => dashes[i] is PdfNumber n ? n.Value : -1).ToList() is var lengths && lengths.TrueForAll(one => one >= 0) && lengths.Exists(one => one >= 0.01))
            dash = "[" + string.Join(' ', lengths.Select(one => Num(Math.Min(one, PdfGraphics.MaxNumber)))) + "] 0 d ";
        string kind = style is not null ? style.GetName("S") ?? "S" : dashes is { Count: > 0 } ? "D" : "S";
        // By the format a width of 0 is no border. But public forms that say 0 beside a color for the border show a thin line
        // in the drawings they came with, and a field that lost it when it is set would look unlike the others.
        if (width is PdfNumber { Value: >= 0 and < 0.001 }) return (1, "S", dash);
        return (width is PdfNumber { Value: >= 0 } of ? of.Value : 1, kind, dash);
    }

    /// <summary>
    /// Whether something that can be seen of a line is cut off where the drawing of a field ends: <paramref name="edge"/>
    /// inside its rectangle. Blanks at the end of a line show nothing, wherever they are. A little may be missing: far more
    /// than the widths are rounded by, and no more than half of a stroke, so that the stroke at the edge still shows and
    /// nothing reads as something else. That is 0.04 of the size, and to the right 0.06, as the width of a character has a
    /// blank beside it, 0.04 for a digit. Above, it is counted from the height of the font's capitals, or of digits where
    /// they are higher, as in Courier, and not at all where all letters are small ones without height, as in "no"; half of
    /// an accent on a capital has to show: Ś is no S. Below, it is counted from the line the text stands on, or from 0.12
    /// beneath it where a character has a tail or a mark there: a comma without its tail is a point. An underscore is gone
    /// sooner, as it is a thin line 0.12 or less down. The end of a longer tail is no loss: many fields of public forms are
    /// so low that it is cut, and are read all the same.
    /// </summary>
    private static bool CutOff(FieldFont f, double size, string line, double end, double y, double w, double h, double edge)
    {
        const double Digit = 0.62, Missing = 0.04, Beside = 0.06, Accent = 0.12, Tail = 0.12, Underscore = 0.16;
        double capital = f.Face.CapHeight, above = (h - edge - y) / size, below = (y - edge) / size;
        bool right = end > w - edge + Beside * size;
        // Two marks above one letter of Thai or Lao: the upper one tells one word from another.
        if (above < 1 && w >= 2 && h >= 2 && line.AsSpan().ContainsAnyInRange('\u0E31', '\u0ECE') && HasTwoAbove(line)) return true;
        // Nobody reads a place that is less than 2 points wide or high.
        if (!right && above >= capital + Accent && below >= Underscore - Missing || w < 2 || h < 2) return false;
        int seen = line.Length;
        while (seen > 0 && (char.IsWhiteSpace(line[seen - 1]) || PdfFontFace.IsNeverShown(line[seen - 1]))) seen--;
        if (seen == 0) return false;
        if (below < -Missing || above < Math.Max(capital, Digit) - Missing && line.AsSpan(0, seen).ContainsAnyExcept(" acegmnopqrsuvwxyz.,:;-_")) return true;
        if (right && end - new PdfFont(f.Face, size).MeasureWidth(line[seen..]) > w - edge + Beside * size) return true;
        if (below < Tail - Missing && line.AsSpan().ContainsAny(",;gjpqy")) return true;
        if (below < Underscore - Missing && line.Contains('_')) return true;
        if (Ascii.IsValid(line)) return false;
        // Each letter apart from its marks: of those, U+0316 to U+0333 stand below it.
        char before = ' ';
        foreach (char c in line.Normalize(NormalizationForm.FormD))
        {
            if (above < capital + Accent && c is >= '\u0300' and <= '\u0315' && char.IsUpper(before)) return true;
            if (below < Tail - Missing && c is >= '\u0316' and <= '\u0333') return true;
            before = c;
        }
        return false;
    }

    /// <summary>Whether a tone mark of Thai or Lao stands on another mark.</summary>
    private static bool HasTwoAbove(string line)
    {
        for (int i = 1; i < line.Length; i++)
            if (line[i] is (>= '\u0E48' and <= '\u0E4C') or (>= '\u0EC8' and <= '\u0ECC') && (line[i - 1] is '\u0E31' or (>= '\u0E34' and <= '\u0E37') or '\u0EB1' or (>= '\u0EB4' and <= '\u0EB7') or '\u0EBB'
                || i + 1 < line.Length && line[i + 1] is '\u0E33' or '\u0EB3')) return true;
        return false;
    }

    /// <summary>One line of text with its baseline at <paramref name="y"/>, placed as the field's quadding says, so far from the sides. Gives where it ends.</summary>
    private static double ShowLine(StringBuilder sb, FieldFont f, double size, int quadding, double width, double textEnd, double beside, string line, double y)
    {
        double textWidth = new PdfFont(f.Face, size).MeasureWidth(line);
        double x = StartOfLine(quadding, width, textEnd, beside, textWidth);
        if (!ShowMarks(sb, f, size, line, 0, x, y)) ShowText(sb, f, line, x, y);
        return x + textWidth;
    }

    /// <summary>A line of text with its characters in the order they are seen in from the left, and brackets as they look there.</summary>
    private static string AsSeen(string line, int direction)
    {
        var parts = PdfGraphics.PartsOf(line, direction);
        var seen = new StringBuilder(line.Length);
        foreach (int k in Bidi.Order(parts.ConvertAll(static part => part.Level).ToArray()))
        {
            string part = line[parts[k].From..parts[k].To];
            if (parts[k].Level % 2 == 0) seen.Append(part);
            else foreach (var rune in part.EnumerateRunes().Reverse()) seen.Append(char.ConvertFromUtf32(Bidi.Mirror(rune.Value)));
        }
        return seen.ToString();
    }

    // A drop-down has its arrow at the right: there the text ends before it.
    private static double StartOfLine(int quadding, double width, double textEnd, double beside, double textWidth)
        => Math.Max(2, quadding switch { 1 => Math.Min((width - textWidth) / 2, textEnd - textWidth - 2), 2 => textEnd - textWidth - beside, _ => beside });

    /// <summary>A line with letters that have marks, each glyph in its place, or false where it has none. The own font of a form has no places for marks.</summary>
    private static bool ShowMarks(StringBuilder sb, FieldFont f, double size, string line, int direction, double x, double y)
    {
        if (f.BuiltIn is not { } font || !JoinedCharacters.HasMarks(line) || PdfGraphics.PlacedOfLine(line, f.Face, size, direction) is not { } glyphs) return false;
        // Nothing of it is beyond the numbers a file can have.
        foreach (var glyph in glyphs) { Num(glyph.X); Num(glyph.Y); Num(glyph.End ?? 0); }
        sb.Append("1 0 0 1 ").Append(Num(x + glyphs[0].X)).Append(' ').Append(Num(y)).Append(" Tm ");
        PdfGraphics.WriteGlyphs(sb, glyphs, f.Face, size, font, wordByWord: false);
        sb.Append(' ');
        return true;
    }

    /// <summary>A text in one piece that starts at a point.</summary>
    private static void ShowText(StringBuilder sb, FieldFont f, string line, double x, double y)
    {
        sb.Append("1 0 0 1 ").Append(Num(x)).Append(' ').Append(Num(y)).Append(" Tm ");
        if (f.BuiltIn is { } font) font.Encode(line, sb, kerning: false);
        else
        {
            var face = (FieldFace)f.Face;
            new PdfString(line.EnumerateRunes().Select(rune => face.Steered(rune.Value)).Where(drawn => drawn >= 0).Select(face.Code).ToArray()).Write(new IO.PdfOutput(new AppendStream(sb), file: null));
            sb.Append(" Tj");
        }
        sb.Append(' ');
    }

    /// <summary>
    /// The appearance: what was laid out upright in a box, turned counterclockwise by quarter turns (/MK /R), so that
    /// the turned box stands with its lower left corner at the origin.
    /// </summary>
    internal static PdfRef Finish(StringBuilder sb, double w, double h, PdfObject? resources, int turned = 0)
    {
        var dict = new PdfDictionary();
        dict.Set("Type", "XObject");
        dict.Set("Subtype", "Form");
        dict["BBox"] = new PdfArray(0, 0, w, h);
        if (turned != 0) dict["Matrix"] = turned switch { 90 => new PdfArray(0, 1, -1, 0, h, 0), 180 => new PdfArray(-1, 0, 0, -1, w, h), _ => new PdfArray(0, -1, 1, 0, 0, w) };
        if (resources is not null) dict["Resources"] = resources;
        return new PdfRef(PdfStream.Create(Encoding.Latin1.GetBytes(sb.ToString()), compress: true, dict));
    }

    /// <summary>
    /// The text with each line end, which is a carriage return, a line feed or both, as <paramref name="end"/>. On one
    /// line, where that is a space, a line or paragraph separator (U+2028, U+2029) is one too.
    /// </summary>
    private static string LineEnds(string text, char end)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\n', end);
        return end == ' ' ? text.Replace('\u2028', end).Replace('\u2029', end) : text;
    }

    private static string? ColorOps(PdfArray? c, bool fill)
    {
        // Counted first: many fields can share a list without end.
        if (c is not { Count: 1 or 3 or 4 }) return null;
        string nums = string.Join(' ', Enumerable.Range(0, c.Count).Select(i => Num(c.Number(i))));
        return c.Count switch { 1 => nums + (fill ? " g " : " G "), 3 => nums + (fill ? " rg " : " RG "), _ => nums + (fill ? " k " : " K ") };
    }

    private sealed class AppendStream : Stream
    {
        private readonly StringBuilder _sb;
        public AppendStream(StringBuilder sb) => _sb = sb;
        public override void Write(byte[] buffer, int offset, int count) => _sb.Append(Encoding.Latin1.GetString(buffer, offset, count));
        public override void Write(ReadOnlySpan<byte> buffer) => _sb.Append(Encoding.Latin1.GetString(buffer));
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _sb.Length;
        public override long Position { get => _sb.Length; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}

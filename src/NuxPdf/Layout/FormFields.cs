using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace NuxPdf.Layout;

/// <summary>
/// A form field that a document is made with, for whoever reads it to fill in: a <see cref="TextField"/>, a
/// <see cref="CheckBox"/>, a <see cref="RadioButton"/>, a <see cref="DropDown"/> or a <see cref="SignatureField"/>. It can stand between the paragraphs
/// (<see cref="BlockContainer.AddTextField"/>), in a line of text (<see cref="Paragraph.AddField"/>) and at a fixed place on
/// a page (<see cref="PdfPage.AddField"/>).
/// </summary>
/// <remarks>
/// <para>
/// This describes a field that is to be made. In the document that comes of it the field is a <see cref="PdfFormField"/>, which
/// <see cref="PdfForm"/> finds by the same <see cref="Name"/>, to be filled in or flattened as in any other file.
/// </para>
/// <para>
/// One object that is in several places, as in the header of every page, is one field: what is typed in one place shows in all.
/// Two objects with one name are one field too, and the document has a warning of it
/// (<see cref="LayoutWarningKind.DuplicateFieldName"/>), as that is mostly a mistake. The radio buttons of a group have one
/// name on purpose.
/// </para>
/// <para>
/// People type in the font of the field (<see cref="TextStyle"/>), which is put into the file with all letters of Western
/// Europe: about 27 KB for Arimo, and as much again for its bold and its italic where fields have those. For a font that cannot be embedded so, an OpenType font with CFF outlines (.otf), a font of
/// symbols or one whose license does not allow it to be embedded for editing, the field has Arimo.
/// Helvetica, Times and Courier are not embedded.
/// </para>
/// <para>In RTF, which <see cref="Document.ToRtf"/> makes, a field is its value, or a line to write on.</para>
/// </remarks>
/// <example>
/// <code>
/// // using NuxPdf.Layout;
/// var doc = new Document { Title = "Application" };
/// var section = doc.AddSection();
/// section.AddTextField("name", "Name").IsRequired = true;
/// section.AddDropDown("country", ["France", "Ireland", "Spain"], "Country").Value = "Ireland";
/// section.AddParagraph("Membership: ")
///     .AddRadioButton("kind", "single", isChecked: true).AddText("Single   ")
///     .AddRadioButton("kind", "family").AddText("Family");
/// section.AddCheckBox("rules", "I have read the rules of the club.");
/// doc.Save("application.pdf");
/// </code>
/// </example>
public abstract class FormField : Block
{
    private protected FormField(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Split('.').Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException(name.Length == 0 ? "The name of a form field is empty. A field is found by its name: give it one, such as \"address.city\"."
                : !name.Contains('.') ? $"The name of a form field, \"{PdfForm.Cut(name)}\", is blank. A field is found by its name: give it one, such as \"address.city\"."
                : $"The name of a form field, \"{PdfForm.Cut(name)}\", has a dot with nothing before or after it. A dot divides the name of a group from the name in it, as in \"address.city\".", nameof(name));
        if (name.Count(c => c == '.') is >= MostParts and var dots)
            throw new ArgumentException(PdfWarningLog.Say($"The name of a form field, \"{PdfForm.Cut(name)}\", has {dots + 1} parts with dots between them, and it can have {MostParts} at most: programs that read a form follow its groups only so deep. Give it a name of fewer parts."), nameof(name));
        if (Objects.PdfString.FromText(name).ToText() != name)
            throw new ArgumentException($"The name of a form field, \"{PdfForm.Cut(name)}\", has a character that is no text: half of a surrogate pair, or the control character U+001B. It could not be read back from the file.", nameof(name));
        Name = name;
    }

    // Readers stop at about 100 groups in one another, some at fewer, and a program that takes the form over can put it into groups of its own.
    private const int MostParts = 32;

    /// <summary>
    /// The name that <see cref="PdfForm.FindField"/> finds the field by, and that a viewer sends or exports its value under. A
    /// dot makes a group: <c>address.city</c>, 32 parts at most. Upper and lower case differ. It is not shown on the page.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The text that says what goes into the field: above a text field or a drop-down, and beside a check box or a radio
    /// button. Null, the default, for none. A field in a line of text (<see cref="Paragraph.AddField"/>) or at a fixed place on
    /// a page (<see cref="PdfPage.AddField"/>) has it for a screen reader alone, where no <see cref="Description"/> is given.
    /// </summary>
    public string? Label { get; set; }

    /// <summary>
    /// What a screen reader says of the field, and what many viewers show when the mouse is over it. Null, the default, for
    /// the <see cref="Label"/>; without one that is the text beside the field in its line, before a text field or a drop-down and
    /// after a check box or a radio button, and else the <see cref="Name"/>.
    /// </summary>
    /// <remarks>
    /// Give one in the cell of a table, where the field stands alone. That of a radio button is about this button; the group has the text
    /// before the first of its buttons in the line, and where there is none its <see cref="Name"/>. Between a button and a field of another name, a tab or two spaces divide the text of the one from that of the other.
    /// </remarks>
    public string? Description { get; set; }

    /// <summary>
    /// Whether the field has to be filled in; false unless it is set. Viewers mark such a field in their own way, many with a red
    /// border, and some do not send the form without it. Nothing is said of it on the page: a star in the label is up to you. Of a
    /// radio group it holds as soon as one button has it.
    /// </summary>
    public bool IsRequired { get; set; }
    /// <summary>The old name of <see cref="IsRequired"/>, with the same value. Version 1.0.0 no longer has it.</summary>
    [Obsolete("Required is now called IsRequired. Write IsRequired: version 1.0.0 no longer has Required.")]
    public bool Required { get => IsRequired; set => IsRequired = value; }

    /// <summary>
    /// Whether a viewer keeps people from changing the field; false unless it is set. <see cref="PdfFormField.SetValue"/> still
    /// can. Of a radio group it holds as soon as one button has it.
    /// </summary>
    public bool IsReadOnly { get; set; }
    /// <summary>The old name of <see cref="IsReadOnly"/>, with the same value. Version 1.0.0 no longer has it.</summary>
    [Obsolete("ReadOnly is now called IsReadOnly, as on PdfFormField. Write IsReadOnly: version 1.0.0 no longer has ReadOnly.")]
    public bool ReadOnly { get => IsReadOnly; set => IsReadOnly = value; }

    /// <summary>
    /// The width of a text field or a drop-down in points. Null, the default, for all of the room: the width of the text or of the
    /// cell, or in a line of text what is left of the line, which several such fields share. One that finds less than 72 points
    /// there goes to the next line. It is never wider than the room, and a field of the width 0 is left out, with a warning
    /// (<see cref="LayoutWarningKind.ContentClipped"/>). A check box and a radio button are as large as the text and pay no attention to it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double? Width { get => _width; set => _width = GivenNumber.Size(value, "The width of a form field", nameof(value)); }
    private double? _width;

    /// <summary>
    /// Space above the field and its label in points, 0 where it is null. It is left out at the top of a page, and where the
    /// field is the first thing in a table cell or a text frame. In a line of text it says nothing.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double? SpaceBefore { get => _spaceBefore; set => _spaceBefore = value is { } given ? GivenNumber.Space(given, "The space above a form field", nameof(value)) : null; }
    private double? _spaceBefore;

    /// <summary>
    /// Space beneath the field in points. Null, the default, is 9 for a text field or a drop-down, 4 for a check box or a radio button,
    /// and 0 in a table cell. In a line of text it says nothing.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than -2,147,483,647 or not a number.</exception>
    public double? SpaceAfter { get => _spaceAfter; set => _spaceAfter = value is { } given ? GivenNumber.Space(given, "The space beneath a form field", nameof(value)) : null; }
    private double? _spaceAfter;

    /// <summary>
    /// The font, size and color of what is typed and of the label. What is null in it is taken from the text around the field;
    /// at a fixed place on a page it is Arimo at 10 points in black. The height of the field follows the size. Whether the text is underlined, raised or
    /// lowered has no meaning in a field.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public TextStyle TextStyle { get => _style; set => _style = value ?? throw TextStyle.Missing(nameof(TextStyle)); }
    private TextStyle _style = new();

    /// <summary>
    /// The line around the field, gray and 1 point wide unless it is set; null for none. A viewer draws it anew when somebody
    /// types, and Chrome leaves one out that is thinner than a point.
    /// </summary>
    public PdfPen? Border { get; set; } = DefaultBorder;
    private static readonly PdfPen DefaultBorder = new(PdfColor.FromHex("#76818F"), 1);

    /// <summary>The color of the field behind the text, a light blue unless it is set; null for none.</summary>
    public PdfColor? Background { get; set; } = PdfColor.FromHex("#F6F9FD");

    /// <summary>Whether it is a check box or a radio button: as large as a letter, and drawn in each of its two states.</summary>
    internal bool IsButton => this is CheckBox or RadioButton;

    /// <summary>The least width a field without one has, where the line has as much: with less it goes to the next line.</summary>
    internal const double LeastWidth = 72;

    /// <summary>
    /// The height of the field at a size of its text, and how much of that is beneath the line the text stands on. So the text in
    /// it, which is drawn as <see cref="PdfFormField.SetValue"/> draws it, stands on the line of the text beside it.
    /// </summary>
    internal (double Height, double Below) HeightAt(double size)
    {
        if (IsButton) return (size * 1.02, size * 0.14);
        if (this is SignatureField { Height: var given }) return (given, Math.Min(given, size * 0.22));
        if (this is TextField { Lines: > 1 and var lines })
        {
            double all = lines * size * 1.15 + 6;
            return (all, all - 2 - size * 0.9);
        }
        double height = size * 1.15 + 7;
        return (height, (height - size) / 2 + size * 0.22);
    }

    /// <summary>The height with one line of text in it, below which nobody can read what is typed.</summary>
    internal double LeastHeight(double size) => Math.Min(HeightAt(size).Height, size * 1.15 + 7);

    /// <summary>What the field is between other blocks: a paragraph with the field in it, and one with its label above that, where it has one there.</summary>
    internal (Paragraph? Label, Paragraph Line) AsParagraphs(double size, bool inCell)
    {
        var line = new Paragraph { SpaceBefore = SpaceBefore ?? 0, SpaceAfter = SpaceAfter ?? (inCell ? 0 : IsButton ? 4 : 9), TextStyle = TextStyle };
        line.AddField(this);
        if (string.IsNullOrEmpty(Label)) return (null, line);
        if (IsButton)
        {
            line.LeftIndent = size * 1.6;
            line.FirstLineIndent = -line.LeftIndent;
            line.TabStops.Add(new TabStop(line.LeftIndent));
            line.AddTab().AddText(Label);
            return (null, line);
        }
        line.SpaceBefore = 0;
        var style = new TextStyle { Font = TextStyle.Font, Bold = TextStyle.Bold, Italic = TextStyle.Italic, Color = TextStyle.Color, FontSize = size * 0.87 };
        return (new Paragraph(Label) { SpaceBefore = SpaceBefore ?? 0, SpaceAfter = 2, KeepWithNext = true, TextStyle = style }, line);
    }

    /// <summary>
    /// What is wrong with what the program gave the field, in the words that follow its name, or null. The parts can be set in any order, so it is
    /// asked when the field is made.
    /// </summary>
    internal virtual string? Fault() => null;

    /// <summary>What the field starts with: its text, the state of a button that is on, or "" for nothing.</summary>
    internal abstract string Start { get; }

    /// <summary>What RTF shows for it.</summary>
    internal virtual string InRtf => Start.Length > 0 ? Start : LineToWriteOn;

    /// <summary>What a person fills in by hand where there is no field.</summary>
    private protected const string LineToWriteOn = "____________________";
}

/// <summary>A form field that text is typed into, in one line or several.</summary>
public sealed class TextField : FormField
{
    /// <summary>
    /// Makes a text field. <see cref="BlockContainer.AddTextField"/> and <see cref="Paragraph.AddTextField"/> make one and add it.
    /// </summary>
    /// <param name="name">The name <see cref="PdfForm"/> finds it by, as <see cref="FormField.Name"/> says.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or blank, or has a dot with nothing before or after it.</exception>
    public TextField(string name) : base(name) { }

    /// <summary>The text the field starts with. "", the default, or null for none, which reads as "".</summary>
    [AllowNull]
    public string Value { get => _value; set => _value = value ?? ""; }
    private string _value = "";

    /// <summary>
    /// The greatest number of characters a viewer lets people type; null, the default, for any number. A character is one of
    /// Unicode, and a line end is one.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int? MaxLength
    {
        get => _maxLength;
        set => _maxLength = value is null or >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, $"The greatest length of a text field is {value}, and it has to be 1 or more. Give null for any length.");
    }
    private int? _maxLength;

    /// <summary>
    /// How many lines of text the field has room for, 1 unless it is set. With more, the Enter key starts a new line and a long
    /// text is wrapped. A field is never divided between pages: one that is taller than a page has room for is made as low as that room.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1.</exception>
    public int Lines
    {
        get => _lines;
        set => _lines = value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, $"A text field has {value} lines, and it has to have 1 or more.");
    }
    private int _lines = 1;

    /// <summary>
    /// Where the text stands in the field. Null, the default, is as in the paragraph or the cell the field is in, and at the left at a
    /// fixed place on a page. <see cref="TextAlignment.Justify"/> counts as left.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of <see cref="TextAlignment"/>.</exception>
    public TextAlignment? Alignment { get => _alignment; set => _alignment = GivenNumber.OneOf(value, "The alignment of a text field", nameof(value)); }
    private TextAlignment? _alignment;

    internal override string Start => Value;

    internal override string? Fault() => MaxLength is { } most && PdfFormField.CharactersOf(Value) > most
        ? PdfWarningLog.Say($"starts with a value of {PdfFormField.CharactersOf(Value)} characters, and its {nameof(MaxLength)} is {most}. Give it a shorter value, or a greater length.") : null;

    internal override string InRtf => Start.Length > 0 || Lines == 1 ? base.InRtf : string.Join('\n', Enumerable.Repeat(LineToWriteOn, Math.Min(Lines, 20)));
}

/// <summary>A form field that is a box to tick.</summary>
public sealed class CheckBox : FormField
{
    /// <summary>
    /// Makes a check box. <see cref="BlockContainer.AddCheckBox"/> and <see cref="Paragraph.AddCheckBox"/> make one and add it.
    /// </summary>
    /// <param name="name">The name <see cref="PdfForm"/> finds it by, as <see cref="FormField.Name"/> says.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or blank, or has a dot with nothing before or after it.</exception>
    public CheckBox(string name) : base(name) { }

    /// <summary>Whether the box is ticked at the start; false unless it is set.</summary>
    public bool IsChecked { get; set; }

    /// <summary>The state of a box that is ticked, as most files call it.</summary>
    internal const string On = "Yes";

    internal override string Start => IsChecked ? On : "";
    internal override string InRtf => IsChecked ? "\u2612 " : "\u2610 ";
}

/// <summary>
/// One of a group of round buttons of which one can be chosen. The buttons of one <see cref="FormField.Name"/> are a group, wherever they stand: in
/// a line of text, in the cells of a table or on several pages.
/// </summary>
public sealed class RadioButton : FormField
{
    /// <summary>
    /// Makes a radio button. <see cref="BlockContainer.AddRadioButton"/> and <see cref="Paragraph.AddRadioButton"/> make one and add it.
    /// </summary>
    /// <param name="name">The name of the group, as <see cref="FormField.Name"/> says.</param>
    /// <param name="value">What the group has as its value while this button is chosen: see <see cref="Value"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is empty or blank, or has a dot with nothing before or after it. Or <paramref name="value"/> is empty or "Off", which
    /// stands for a button that is not chosen, or takes more than 127 bytes in UTF-8.
    /// </exception>
    public RadioButton(string name, string value) : base(name)
    {
        ArgumentNullException.ThrowIfNull(value);
        string? fault = value.Length == 0 ? "is empty. Give each button of the group a value of its own"
            : value == "Off" ? "is \"Off\", which stands in a PDF for a button that is not chosen. Give it another, such as \"none\""
            // The format has it as a name: ISO 32000-1, 7.3.5 and annex C.
            : value.Contains('\0') || !Objects.PdfString.FromText(value).ToText().Equals(value, StringComparison.Ordinal) ? "has a character that is no text: U+0000, U+001B or half of a surrogate pair"
            : Encoding.UTF8.GetByteCount(value) > 127 ? PdfWarningLog.Say($"takes {Encoding.UTF8.GetByteCount(value)} bytes in UTF-8, and a PDF allows it 127. Give it a short one, and say the rest in the text beside the button")
            : null;
        if (fault is not null) throw new ArgumentException($"The value of a radio button of \"{PdfForm.Cut(name)}\" {fault}.", nameof(value));
        Value = value;
    }

    /// <summary>
    /// What <see cref="PdfFormField.Value"/> of the group is while this button is chosen, and what <see cref="PdfFormField.SetValue"/> takes to choose
    /// it. It is not shown on the page.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Whether the button is chosen at the start; false unless it is set. A group can start with none. Two buttons of one group that are both chosen are refused
    /// when the document is made.
    /// </summary>
    public bool IsChecked { get; set; }

    internal override string Start => IsChecked ? Value : "";
    internal override string InRtf => IsChecked ? "\u25C9 " : "\u25CB ";
}

/// <summary>A form field in which one text of a list is chosen: a list that opens when it is clicked.</summary>
/// <remarks>
/// A person can choose another entry of such a list, but cannot take a choice back. So a drop-down that is not
/// <see cref="FormField.IsRequired"/> has an empty entry in the file, which is the first; one that is required has none. Where <see cref="Options"/> has an empty text already,
/// none is added, and that one stays where it is, also in a required drop-down.
/// </remarks>
public sealed class DropDown : FormField
{
    /// <summary>
    /// Makes a drop-down. <see cref="BlockContainer.AddDropDown"/> and <see cref="Paragraph.AddDropDown"/> make one and add it.
    /// </summary>
    /// <param name="name">The name <see cref="PdfForm"/> finds it by, as <see cref="FormField.Name"/> says.</param>
    /// <param name="options">The texts to choose from, in their order. They are copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or blank, or has a dot with nothing before or after it. Or one of <paramref name="options"/> is null.</exception>
    public DropDown(string name, IEnumerable<string> options) : base(name)
    {
        ArgumentNullException.ThrowIfNull(options);
        var texts = options.ToList();
        int none = texts.IndexOf(null!);
        if (none >= 0) throw new ArgumentException(PdfWarningLog.Say($"Option {none + 1} of the drop-down \"{PdfForm.Cut(name)}\" is null. Leave it out, or give \"\" for an empty entry."), nameof(options));
        Options = new(texts);
    }

    /// <summary>
    /// The texts to choose from, in their order, to be read or changed. There has to be one at least when the document is made. It has what the program gave: the empty entry that a drop-down gets which is not
    /// <see cref="FormField.IsRequired"/> is in the file alone, where <see cref="PdfFormField.Options"/> gives it first.
    /// </summary>
    public Collection<string> Options { get; }

    /// <summary>
    /// The option that is chosen at the start. "", the default, or null for none, which reads as "". That is allowed whether or not there is an empty option;
    /// any other text has to be one of <see cref="Options"/>.
    /// </summary>
    [AllowNull]
    public string Value { get => _value; set => _value = value ?? ""; }
    private string _value = "";

    /// <summary>The options as they are put into the file: with an empty one first, by which a choice is taken back.</summary>
    internal IEnumerable<string> OptionsInFile(bool required) => required || Options.Contains("") ? Options : Options.Prepend("");

    internal override string Start => Value;

    internal override string? Fault() => Options.Count == 0 ? $"has no {nameof(Options)}, so there is nothing to choose. Give it some, or leave the field out."
        : Options.IndexOf(null!) is >= 0 and var none ? PdfWarningLog.Say($"has an option that is null, number {none + 1}. Take it out, or give \"\" for an empty entry.")
        : Value.Length > 0 && !Options.Contains(Value) ? $"starts with the value \"{PdfForm.Cut(Value)}\", which is none of its {nameof(Options)}. Give one of them, or \"\" for none." : null;
}

/// <summary>
/// An empty field for a signature with a certificate, which somebody signs later: in a viewer, or with <c>PdfSigner</c> of the package NuxPdf.Signing, whose
/// <c>FieldName</c> is the <see cref="FormField.Name"/>. NuxPdf itself signs nothing.
/// </summary>
/// <remarks>
/// <para>
/// It is for a certificate: nobody can write in it with a mouse or a finger. For a signature by pen, make a paragraph with a line above it.
/// </para>
/// <para>
/// Make all fields before the first signature: saving the file with another one breaks what is signed. A signature has one place, so one object
/// cannot be added twice, nor two of one name. The people can sign in any order.
/// </para>
/// </remarks>
public sealed class SignatureField : FormField
{
    /// <summary>Makes a signature field.</summary>
    /// <param name="name">The name that it is signed by, as <see cref="FormField.Name"/> says.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or blank, or has a dot with nothing before or after it.</exception>
    public SignatureField(string name) : base(name) { }

    /// <summary>The height of the field in points, 56 unless it is set. At a fixed place on a page the area gives it.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 0, larger than 2,147,483,647 or not a number.</exception>
    public double Height { get => _height; set => _height = GivenNumber.Size(value, "The height of a signature field", nameof(value)); }
    private double _height = 56;

    /// <summary>
    /// Whether the signature closes the form: once it is there, no other field can be changed but the signature fields that are still empty, so that the
    /// next person can sign. False unless it is set. Set it for the one who signs last, or for all.
    /// Signature fields that are added later, or come with imported pages, stay open as well.
    /// </summary>
    public bool LocksForm { get; set; }

    internal override string Start => "";

    internal override string? Fault() => IsReadOnly ? $"is {nameof(IsReadOnly)}, which keeps people from signing it. Leave that false." : null;
}

using System.Security.Cryptography;
using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>Which part of NUXPDF-69 lifts a refusal of <see cref="PdfForm.Flatten"/>; <see cref="Never"/> for one that stays.</summary>
internal enum LiftedBy { Never = 0, FontTakeOver = 2, TurnedFields = 3, CombsAndSpacedLines = 4 }

/// <summary>
/// A form that <see cref="PdfForm.Flatten"/> refuses today, and why. The part that lifts the refusal changes
/// <see cref="Reason"/> here to null, or to the reason that refuses it from then on, and adds what it draws.
/// </summary>
/// <param name="Name">What the form shows.</param>
/// <param name="Field">The field that is refused; the only one with a value.</param>
/// <param name="Value">That field's value.</param>
/// <param name="Reason">What the refusal says after the field's name, today.</param>
/// <param name="Changes">What differs from <see cref="FlattenForms.Form"/>.</param>
internal sealed record RefusedForm(string Name, string Field, string Value, string? Reason, LiftedBy Lifted, params (string Where, string Key, PdfObject Value)[] Changes)
{
    /// <summary>The form, with the value stored by another program and no appearance for it.</summary>
    public PdfDocument Make() => FlattenForms.Form([.. Changes, (Field, "V", PdfString.FromText(Value))]);

    /// <summary>
    /// Whether the file is sound and only asks for what NuxPdf does not draw yet. A form whose font or default
    /// appearance is faulty on purpose, or whose widget has no rectangle, is not kept for the file checker.
    /// </summary>
    public bool Sound => !Changes.Any(change => change.Where == "/font" || change.Key is "Rect" or "DA");

    /// <summary>What the field shows for its value: for a choice, the text of the option the value stands for.</summary>
    public string Shown => Field == "country" && FlattenForms.Countries.TryGetValue(Value, out string? country) ? country : Value;

    public override string ToString() => Name;
}

/// <summary>
/// Forms for the tests of NUXPDF-69, made in code: one for each refusal of <see cref="PdfForm.Flatten"/> that a
/// later part lifts, one for each that stays, and a set that flattens today, whose saved bytes are pinned.
/// </summary>
internal static class FlattenForms
{
    public const int Multiline = 1 << 12, Combo = 1 << 17, Comb = 1 << 24;

    /// <summary>The page of every form: small, so a drawing of it is quick to look through.</summary>
    public static readonly Area Page = new(0, 0, 300, 300);

    /// <summary>Where each field of <see cref="Form"/> is.</summary>
    public static readonly Area Name = new(20, 250, 220, 270), Country = new(20, 210, 220, 230), Size = new(20, 120, 220, 190);

    /// <summary>What each option of the drop-down "country" of <see cref="Form"/> shows.</summary>
    public static readonly Dictionary<string, string> Countries = new() { ["XDE"] = "Germany", ["XGR"] = "Ελλάδα", ["XRU"] = "Россия" };

    private static PdfString Text(string text) => PdfString.FromText(text);
    public static PdfString Operators(string text) => new(Encoding.ASCII.GetBytes(text));
    public static PdfDictionary One(string key, PdfObject value) => new() { [key] = value };

    /// <summary>Options of a choice field: a text alone, or "export|display".</summary>
    public static PdfArray Options(params string[] options) => new(options.Select(option => option.Split('|') is [var export, var display]
        ? new PdfArray(new PdfObject[] { Text(export), Text(display) }) : (PdfObject)Text(option)));

    /// <summary>
    /// A form of a text field "name", a drop-down "country" and a list box "size", in 10-point /Helv, which is
    /// Helvetica in Windows-1252. No field has a value or an appearance, so none is drawn until one is given a
    /// value. A change is made to a field by its name, or to "/font", "/form" or "/page".
    /// </summary>
    public static PdfDocument Form(params (string Where, string Key, PdfObject Value)[] changes)
    {
        var doc = new PdfDocument();
        var page = doc.AddPage(new PageSize(Page.Width, Page.Height));
        var fields = new PdfArray();
        void Field(string name, string type, int flags, Area rect, PdfArray? options)
        {
            var widget = new PdfDictionary
            {
                ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["P"] = page.Ref, ["F"] = new PdfNumber(4),
                ["Rect"] = new PdfArray(rect.X0, rect.Y0, rect.X1, rect.Y1), ["FT"] = new PdfName(type), ["T"] = Text(name),
                ["Ff"] = new PdfNumber(flags), ["DA"] = Operators("/Helv 10 Tf 0 g"),
            };
            if (options is not null) widget["Opt"] = options;
            foreach (var (where, key, value) in changes) if (where == name) widget[key] = value;
            fields.Add(new PdfRef(widget));
        }
        Field("name", "Tx", 0, Name, null);
        Field("country", "Ch", Combo, Country, Options("XDE|Germany", "XGR|Ελλάδα", "XRU|Россия"));
        Field("size", "Ch", 0, Size, Options("Small", "Medium", "Large"));
        page.Dictionary["Annots"] = new PdfArray(fields.Items);
        var font = new PdfDictionary
        {
            ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica"), ["Encoding"] = new PdfName("WinAnsiEncoding"),
        };
        var form = new PdfDictionary
        {
            ["Fields"] = fields, ["DA"] = Operators("/Helv 0 Tf 0 g"),
            ["DR"] = new PdfDictionary { ["Font"] = new PdfDictionary { ["Helv"] = new PdfRef(font) } },
        };
        foreach (var (where, key, value) in changes)
            if (where == "/form") form[key] = value; else if (where == "/font") font[key] = value; else if (where == "/page") page.Dictionary[key] = value;
        doc.Catalog["AcroForm"] = new PdfRef(form);
        // Without a date or an identifier made at random, so that the form is the same file in every run.
        doc.Reproducible = true;
        return PdfDocument.Open(doc.ToArray());
    }

    private static readonly PdfObject Many = new PdfNumber(Multiline);

    /// <summary>Every refusal that NUXPDF-69 lifts (a null reason), and those that stay, as the code words them.</summary>
    public static readonly RefusedForm[] Refused =
    [
        // Drawn in the built-in font since part two.
        new("Greek in a text field", "name", "Ωmega", null, LiftedBy.FontTakeOver),
        new("Cyrillic in a drop-down", "country", "XRU", null, LiftedBy.FontTakeOver),
        new("Greek in a list box", "size", "Ωmega", null, LiftedBy.FontTakeOver,
            ("size", "Opt", Options("Alpha", "Ωmega", "Gamma"))),
        new("A subset font", "name", "Ada", null, LiftedBy.FontTakeOver,
            ("/font", "BaseFont", new PdfName("ABCDEF+Helvetica"))),
        new("An encoding of the font's own", "name", "Ada", null, LiftedBy.FontTakeOver,
            ("/font", "Encoding", new PdfName("MacExpertEncoding"))),
        new("A composite font", "name", "Ada", null, LiftedBy.FontTakeOver,
            ("/font", "Subtype", new PdfName("Type0"))),
        // Not known to be a font of text, so no built-in font stands in for it.
        new("A font missing from /DR", "name", "Ada", "its font /Foo is not in the form's resources (/DR)", LiftedBy.FontTakeOver,
            ("name", "DA", Operators("/Foo 10 Tf 0 g"))),
        new("A font without widths", "name", "Ada", null, LiftedBy.FontTakeOver,
            ("/font", "BaseFont", new PdfName("Arial"))),
        new("A code that is no whole number", "name", "Ada", null, LiftedBy.FontTakeOver,
            ("/font", "Encoding", One("Differences", new PdfArray(new PdfObject[] { new PdfNumber(1.5), new PdfName("A") })))),
        // Drawn since part three, and combs and spaced lines since part four.
        new("Turned 90", "name", "Turned", null, LiftedBy.TurnedFields, ("name", "MK", One("R", new PdfNumber(90)))),
        new("Turned 180", "name", "Turned", null, LiftedBy.TurnedFields, ("name", "MK", One("R", new PdfNumber(180)))),
        new("Turned 270", "name", "Turned", null, LiftedBy.TurnedFields, ("name", "MK", One("R", new PdfNumber(270)))),
        new("Turned on a turned page", "name", "Turned", null, LiftedBy.TurnedFields,
            ("name", "MK", One("R", new PdfNumber(90))), ("/page", "Rotate", new PdfNumber(90))),
        new("A comb", "name", "12345", null, LiftedBy.CombsAndSpacedLines,
            ("name", "Ff", new PdfNumber(Comb)), ("name", "MaxLen", new PdfNumber(5))),
        new("A comb without /MaxLen", "name", "12345", null, LiftedBy.CombsAndSpacedLines, ("name", "Ff", new PdfNumber(Comb))),
        new("A line that begins with spaces", "name", "  indented\nnot", null, LiftedBy.CombsAndSpacedLines,
            ("name", "Ff", Many)),
        new("A centred line that ends with a space", "name", "centred \nnot", null, LiftedBy.CombsAndSpacedLines,
            ("name", "Ff", Many), ("name", "Q", new PdfNumber(1))),
        new("Hebrew", "name", "שלום", "its text is written from right to left (U+05E9), which NuxPdf does not draw", LiftedBy.Never),
        new("Arabic", "name", "سلام", "its text is written from right to left (U+0633), which NuxPdf does not draw", LiftedBy.Never),
        new("A mark no character joins", "name", "x\u0301", "its text has a mark that is placed on the character before it (U+0301), which NuxPdf does not draw", LiftedBy.Never),
        new("Chinese", "name", "漢字", "the built-in font Arimo has no character U+6F22", LiftedBy.Never),
        new("A symbol font", "name", "4", "its font /Helv is a symbol font", LiftedBy.Never, ("/font", "BaseFont", new PdfName("ZapfDingbats"))),
        new("Other operators in /DA", "name", "Ada", "its default appearance (/DA) is not one font, a size and a colour", LiftedBy.Never,
            ("name", "DA", Operators("/Helv 10 Tf 0 g 2 Tc"))),
        new("No rectangle", "name", "Ada", "its widget has no rectangle", LiftedBy.Never, ("name", "Rect", new PdfArray(1, 2, 3))),
        new("Turned 45", "name", "Turned", "its widget is turned by something other than a quarter turn", LiftedBy.Never, ("name", "MK", One("R", new PdfNumber(45)))),
        new("A comb value longer than its boxes", "name", "123456", "its text has more characters than the field has boxes", LiftedBy.Never,
            ("name", "Ff", new PdfNumber(Comb)), ("name", "MaxLen", new PdfNumber(5))),
    ];

    /// <summary>Fills a form of the assets as <c>ReproducibleOutputTests</c> does: every text field, every box ticked, the last state of every group.</summary>
    private static PdfDocument Filled(string asset, string text)
    {
        var doc = PdfDocument.Open(Asset(asset));
        foreach (var field in doc.Form!.Fields)
        {
            if (field.IsReadOnly) continue;
            if (field.Type == PdfFieldType.Text) field.SetValue(text);
            else if (field.Type == PdfFieldType.CheckBox) field.SetChecked(true);
            else if (field.Type == PdfFieldType.RadioGroup && field.States.Count > 0) field.SetValue(field.States[^1]);
        }
        return doc;
    }

    private static PdfDocument Set(PdfDocument doc, params (string Field, string Value)[] values)
    {
        foreach (var (field, value) in values) doc.Form![field].SetValue(value);
        return doc;
    }

    /// <summary>
    /// Forms that flatten today: what another reader finds on the first page, without white space, and where the
    /// fields are on it for a form made here.
    /// </summary>
    public static readonly (string Name, Func<PdfDocument> Make, string[] Text, Area[] Drawn)[] Today =
    [
        ("form.pdf", () => Filled("form.pdf", "Ada Lovelace"), ["AdaLovelace"], []),
        ("form.pdf with accents", () => Filled("form.pdf", "O’Brien – €5 “ok” Café"), ["O’Brien–€5“ok”Café"], []),
        ("form-multiline.pdf", () => Filled("form-multiline.pdf", "Ada Lovelace\nwrote the first program"), ["AdaLovelace", "wrotethefirstprogram"], []),
        ("form-objstm.pdf", () => Filled("form-objstm.pdf", "Ada Lovelace"), ["AdaLovelace"], []),
        ("left", () => Set(Form(), ("name", "Ada")), ["Ada"], [Name]),
        ("centred", () => Set(Form(("name", "Q", new PdfNumber(1))), ("name", "Ada")), ["Ada"], [Name]),
        ("right", () => Set(Form(("name", "Q", new PdfNumber(2))), ("name", "Ada")), ["Ada"], [Name]),
        ("auto size", () => Set(Form(("name", "DA", PdfNull.Instance)), ("name", "This note is drawn as small as it takes to fit")), ["Thisnoteisdrawnassmallasittakestofit"], [Name]),
        ("several lines", () => Set(Form(("name", "Ff", Many), ("name", "Rect", new PdfArray(20, 230, 120, 270))), ("name", "A value that is wrapped\nand a second line")),
            ["Avaluethatiswrapped", "andasecondline"], [new(20, 230, 120, 270)]),
        ("drop-down and list", () => Set(Form(), ("country", "XDE"), ("size", "Medium")), ["Germany", "SmallMediumLarge"], [Country, Size]),
        ("CMYK", () => Set(Form(("name", "DA", Operators("/Helv 14 Tf 0 1 1 0 k"))), ("name", "Red")), ["Red"], [Name]),
        ("background and border", () => Set(Form(("name", "DA", Operators("/Helv 10 Tf 0 0 1 rg")),
            ("name", "MK", new PdfDictionary { ["BG"] = new PdfArray(0.9), ["BC"] = new PdfArray(0, 0, 1) })), ("name", "Blue")), ["Blue"], [Name]),
        ("Courier", () => Set(Form(("/font", "BaseFont", new PdfName("Courier"))), ("name", "1234567.89")), ["1234567.89"], [Name]),
    ];

    /// <summary>A flattened form saved to the same bytes every time, and kept for the file checker.</summary>
    public static byte[] Flattened(PdfDocument doc)
    {
        doc.Reproducible = true;
        doc.Form!.Flatten();
        return TestOutput.Record(doc.ToArray());
    }

    public static string Hash(byte[] pdf) => Convert.ToHexStringLower(SHA256.HashData(pdf));

    /// <summary>
    /// Checks that flattening the form is refused for the field, with the reason and without its value, and that
    /// the file saves to the same bytes as before the call. Returns the message.
    /// </summary>
    public static string Refuses(PdfDocument doc, string field, string reason, string value)
    {
        doc.Reproducible = true;
        byte[] before = doc.ToArray();
        string message = Assert.Throws<PdfNotSupportedException>(() => doc.Form!.Flatten()).Message;
        True(message.Contains($"'{field}': {reason}", StringComparison.Ordinal), $"'{field}': {reason}; is not what this says: {message}");
        True(message.EndsWith(" Nothing has been changed.", StringComparison.Ordinal), "the message says that nothing has been changed: " + message);
        True(value.Trim().Length < 2 || !message.Contains(value.Trim(), StringComparison.Ordinal), "the value is not in the message: " + message);
        True(before.AsSpan().SequenceEqual(doc.ToArray()), $"'{field}': the file saves to the same bytes as before the call");
        return message;
    }

    /// <summary>The text another reader finds, without white space: it gives text that is turned in pieces ("T ur ne d").</summary>
    public static string Unspaced(byte[] pdf, int? page = null) => string.Concat(IndependentReader.TextOf(pdf, page: page).Where(c => !char.IsWhiteSpace(c)));

    /// <summary>
    /// Checks the drawing of the first page: there is ink in each area, and none outside them all but a hair's
    /// breadth at their edges, where anti-aliasing reaches. Returns the ink of each area.
    /// </summary>
    public static Ink[] InkOnlyIn(byte[] pdf, params Area[] areas)
    {
        var page = IndependentReader.Render(pdf);
        var inks = areas.Select(area => page.InkIn(area)).ToArray();
        for (int i = 0; i < areas.Length; i++) True(inks[i].Pixels > 0, $"there is ink in {areas[i]}");
        int stray = page.InkIn().Pixels - inks.Sum(ink => ink.Pixels);
        var widened = areas.Select(a => new Area(a.X0 - 1, a.Y0 - 1, a.X1 + 1, a.Y1 + 1)).ToArray();
        int beyond = page.InkIn().Pixels - widened.Sum(area => page.InkIn(area).Pixels);
        True(beyond <= 0, $"{beyond} pixels of ink are outside {string.Join(", ", areas)}; {stray} outside them exactly");
        return inks;
    }
}

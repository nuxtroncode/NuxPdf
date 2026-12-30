using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Flattening keeps what a field shows: the value of every kind of field ends up on the page as text another
/// reader can find. NUXPDF-62 found that a drop-down or list box set here was left out.
/// </summary>
public static class FormFlattenTests
{
    private const int Combo = 1 << 17, Edit = 1 << 18, MultiSelect = 1 << 21;

    private static PdfString Text(string text) => PdfString.FromText(text);
    private static PdfString Operators(string text) => new(Encoding.ASCII.GetBytes(text));

    /// <summary>Options of a choice field: a text alone, or "export|display" for an option with both.</summary>
    private static PdfArray Options(params string[] options) => new(options.Select(option => option.Split('|') is [var export, var display]
        ? new PdfArray(new PdfObject[] { Text(export), Text(display) })
        : (PdfObject)Text(option)));

    /// <summary>
    /// A form put together by hand, since fields cannot be made through the library: a drop-down whose options
    /// have export values, an editable drop-down, a list box, a list box that takes several values, a text field
    /// and a check box. None of them has an appearance yet. What is given for "/form" goes into the form's
    /// dictionary and what is given for "/font" into its font; kids given to a field are its widgets.
    /// </summary>
    private static PdfDocument ChoiceForm(params (string Field, string Key, PdfObject Value)[] more)
    {
        var doc = new PdfDocument();
        var page = doc.AddPage();
        var fields = new PdfArray();
        void Field(string name, string type, int flags, double[] rect, string da, PdfArray? options)
        {
            var widget = new PdfDictionary
            {
                ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["P"] = page.Ref, ["F"] = new PdfNumber(4),
                ["Rect"] = new PdfArray(rect), ["FT"] = new PdfName(type), ["T"] = Text(name), ["Ff"] = new PdfNumber(flags),
                ["DA"] = Operators(da),
            };
            if (options is not null) widget["Opt"] = options;
            foreach (var (field, key, value) in more) if (field == name) widget[key] = value;
            fields.Add(new PdfRef(widget));
        }
        Field("country", "Ch", Combo, [50, 700, 250, 720], "/Helv 10 Tf 0 0 1 rg", Options("XDE|Germany", "XNL|Netherlands", "XFR|France"));
        Field("city", "Ch", Combo | Edit, [50, 660, 250, 680], "/Helv 10 Tf 0 g", Options("Paris", "Rome"));
        Field("size", "Ch", 0, [50, 560, 250, 640], "/Helv 10 Tf 0 g", Options("Small", "Medium", "Large"));
        // 40 points high: three lines of 10-point text fit, of six options.
        Field("toppings", "Ch", MultiSelect, [300, 560, 500, 600], "/Helv 10 Tf 0 g", Options("Cheese", "Olives", "Basil", "Mushrooms", "Peppers", "Onions"));
        Field("name", "Tx", 0, [300, 700, 500, 720], "/Helv 10 Tf 0 g", null);
        Field("box", "Btn", 0, [300, 660, 312, 672], "/Helv 0 Tf 0 g", null);
        page.Dictionary["Annots"] = new PdfArray(fields.Items.SelectMany(field => ((PdfDictionary)field.Resolve()).GetArray("Kids")?.Items ?? [field]));
        var font = new PdfDictionary
        {
            ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica"), ["Encoding"] = new PdfName("WinAnsiEncoding"),
        };
        var form = new PdfDictionary
        {
            ["Fields"] = fields,
            ["DA"] = Operators("/Helv 0 Tf 0 g"),
            ["DR"] = new PdfDictionary { ["Font"] = new PdfDictionary { ["Helv"] = new PdfRef(font) } },
        };
        foreach (var (where, key, value) in more) if (where == "/form") form[key] = value; else if (where == "/font") font[key] = value;
        doc.Catalog["AcroForm"] = new PdfRef(form);
        return PdfDocument.Open(doc.ToArray());
    }

    /// <summary>The file as it is saved, without what differs from one save to the next: the time and the file's identifier.</summary>
    private static string Saved(PdfDocument doc)
    {
        doc.Info.ModificationDate = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        return Regex.Replace(Encoding.Latin1.GetString(doc.ToArray()), @"/ID ?\[[^\]]*\]", "/ID");
    }

    private static byte[] Flattened(PdfDocument doc)
    {
        doc.Form!.Flatten();
        return doc.ToArray();
    }

    /// <summary>What each form XObject drawn on a page draws, decoded: on the first page, unless another is given.</summary>
    private static List<string> Drawn(byte[] pdf, int page = 0) =>
        PdfDocument.Open(pdf).Pages[page].Dictionary.GetDict("Resources")?.GetDict("XObject")?.Entries.Values
            .Select(value => Encoding.Latin1.GetString(((PdfStream)value.Resolve()).Decode())).ToList() ?? [];

    private static string DrawnWith(byte[] pdf, string text) =>
        Drawn(pdf).SingleOrDefault(content => content.Contains("(" + text + ") Tj")) ?? throw new Exception($"no appearance on the page shows ({text})");

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    /// <summary>Each line an appearance shows: its text and where its baseline is, in the order they are drawn.</summary>
    private static List<(string Text, double Y)> Lines(string appearance) =>
        Regex.Matches(appearance, @"1 0 0 1 (\S+) (\S+) Tm \((.*?)\) Tj").Select(m => (m.Groups[3].Value, Number(m.Groups[2].Value))).ToList();

    /// <summary>The rectangles filled in the light blue that marks a chosen option.</summary>
    private static List<(double X, double Y, double W, double H)> Highlights(string appearance) =>
        Regex.Matches(appearance, @"0\.6 0\.75 0\.85 rg (\S+) (\S+) (\S+) (\S+) re f")
            .Select(m => (Number(m.Groups[1].Value), Number(m.Groups[2].Value), Number(m.Groups[3].Value), Number(m.Groups[4].Value))).ToList();

    /// <summary>The rectangle an appearance clips its text to.</summary>
    private static (double X, double Y, double W, double H) Clip(string appearance)
    {
        var m = Regex.Match(appearance, @"(\S+) (\S+) (\S+) (\S+) re W n");
        True(m.Success, "the appearance clips what it draws: " + appearance);
        return (Number(m.Groups[1].Value), Number(m.Groups[2].Value), Number(m.Groups[3].Value), Number(m.Groups[4].Value));
    }

    [Fact]
    public static void AnIndependentReaderFindsTheChosenValuesOfDropDownsAndListBoxesAfterFlattening()
    {
        var doc = ChoiceForm();
        var form = doc.Form!;
        form["country"].SetValue("XDE");
        form["city"].SetValue("Utrecht");
        form["size"].SetValue("Large");
        form["toppings"].SetValue("Mushrooms");
        byte[] pdf = Flattened(doc);

        string text = IndependentReader.TextOf(pdf);
        Assert.Contains("Germany", text);            // the display text of the chosen option
        Assert.DoesNotContain("XDE", text);          // not its export value
        Assert.Contains("Utrecht", text);            // a value that is not among the options, as typed
        Assert.Contains("Small Medium Large", text); // every option of a list box that has room for them all
        Assert.Contains("Mushrooms Peppers Onions", text);
        Assert.DoesNotContain("Cheese", text);       // the list starts at the chosen option, which is out of sight at the top
        Assert.Null(PdfDocument.Open(pdf).Form);
    }

    [Fact]
    public static void ADropDownShowsItsChosenOptionOnOneLineInTheFontSizeAndColourOfTheField()
    {
        var doc = ChoiceForm();
        doc.Form!["country"].SetValue("XNL");
        string appearance = DrawnWith(Flattened(doc), "Netherlands");

        Assert.Contains("/Helv 10 Tf 0 0 1 rg", appearance);
        var lines = Lines(appearance);
        Assert.Equal(["Netherlands"], lines.Select(line => line.Text));
        True(lines[0].Y > 0 && lines[0].Y < 20 - 10 * 0.7, $"the line sits inside the 20-point-high field, at {lines[0].Y}");
        var clip = Clip(appearance);
        True(clip.X >= 0 && clip.Y >= 0 && clip.X + clip.W <= 200 && clip.Y + clip.H <= 20, $"the text is clipped to the field: {clip}");
        // The same marked content as a text field's appearance (ISO 32000-1, 12.7.3.3).
        True(appearance.Contains("/Tx BMC") && appearance.TrimEnd().EndsWith("EMC", StringComparison.Ordinal), "the text is marked as a field's text");
        Assert.Empty(Highlights(appearance));
    }

    [Fact]
    public static void AListBoxShowsItsOptionsInOrderWithTheChosenOnesOnLightBlue()
    {
        // Set by another program, which stored two values and drew no appearance.
        var doc = ChoiceForm(("toppings", "V", new PdfArray(new PdfObject[] { Text("Olives"), Text("Mushrooms") })));
        string appearance = DrawnWith(Flattened(doc), "Olives");

        var lines = Lines(appearance);
        // Six options do not fit, so the list starts at the first chosen one.
        // Only the three that have room: not Cheese above them, and not Peppers below, which would be cut off.
        Assert.Equal(["Olives", "Basil", "Mushrooms"], lines.Select(line => line.Text));
        for (int i = 1; i < lines.Count; i++) True(lines[i].Y < lines[i - 1].Y, "each option is drawn below the one before it");
        True(lines[^1].Y - 10 * 0.25 >= 0, $"the last option is inside the field, with its baseline at {lines[^1].Y}");

        var chosen = lines.Where(line => line.Text is "Olives" or "Mushrooms").ToList();
        var marks = Highlights(appearance);
        Equal(2, marks.Count, "light blue rectangles, one for each chosen option");
        foreach (var (line, mark) in chosen.Zip(marks))
            True(mark.Y < line.Y && line.Y < mark.Y + mark.H && mark.H < 12 * 1.2, $"the light blue is behind \"{line.Text}\" and no higher than a line");
        var clip = Clip(appearance);
        True(clip.X >= 0 && clip.Y >= 0 && clip.X + clip.W <= 200 && clip.Y + clip.H <= 40, $"the list is clipped to the field: {clip}");
        Assert.Contains("/Helv 10 Tf 0 g", appearance);
    }

    [Fact]
    public static void AListBoxThatHasRoomForAllItsOptionsShowsThemAll()
    {
        var doc = ChoiceForm();
        doc.Form!["size"].SetValue("Medium");
        string appearance = DrawnWith(Flattened(doc), "Medium");
        Equal("/Tx BMC q 1 1 198 78 re W n q 0.6 0.75 0.85 rg 1 55 198 11.5 re f Q BT /Helv 10 Tf 0 g 1 0 0 1 2 69 Tm (Small) Tj 1 0 0 1 2 57.5 Tm (Medium) Tj 1 0 0 1 2 46 Tm (Large) Tj ET Q EMC", appearance, "the list is drawn as before:");
        var lines = Lines(appearance);
        Assert.Equal(["Small", "Medium", "Large"], lines.Select(line => line.Text));
        var mark = Assert.Single(Highlights(appearance));
        True(mark.Y < lines[1].Y && lines[1].Y < mark.Y + mark.H, "only Medium is on light blue");
        True(lines[0].Y > 80 - 2 - 10 && lines[0].Y < 80 - 2 - 10 * 0.7, $"the first option is at the top of the field, at {lines[0].Y}");
    }

    /// <summary>
    /// A list may say how far it was scrolled (/TI). That is followed when the first chosen option shows from there,
    /// and never hides it: NUXPDF-62 found a list that showed two other options and not the one that was set.
    /// </summary>
    [Fact]
    public static void AListBoxShowsItsFirstChosenOptionWhereverItWasScrolledTo()
    {
        static string[] Rows(PdfDocument doc) => Lines(Drawn(Flattened(doc)).Single()).Select(line => line.Text).ToArray();
        var scrolled = ("toppings", "TI", (PdfObject)new PdfNumber(4));
        // Set here: the old scroll position goes with the old value.
        var set = ChoiceForm(scrolled, ("toppings", "V", Text("Peppers")));
        set.Form!["toppings"].SetValue("Cheese");
        True(!set.Form["toppings"].Dictionary.ContainsKey("TI"), "the scroll position of the old value is gone");
        Assert.Equal(["Cheese", "Olives", "Basil"], Rows(set));
        // Set by another program, which left a scroll position that would hide the value.
        Assert.Equal(["Cheese", "Olives", "Basil"], Rows(ChoiceForm(scrolled, ("toppings", "V", Text("Cheese")))));
        // A scroll position from which the chosen option shows is kept: without it the list would start at Mushrooms.
        Assert.Equal(["Peppers", "Onions"], Rows(ChoiceForm(scrolled, ("toppings", "V", Text("Onions")))));
        Assert.Equal(["Olives", "Basil", "Mushrooms"], Rows(ChoiceForm(("toppings", "TI", new PdfNumber(1)), ("toppings", "V", Text("Mushrooms")))));
        // One from which it does not show, and one that is no position at all, are not followed.
        Assert.Equal(["Mushrooms", "Peppers", "Onions"], Rows(ChoiceForm(("toppings", "TI", new PdfNumber(0)), ("toppings", "V", Text("Onions")))));
        Assert.Equal(["Cheese", "Olives", "Basil"], Rows(ChoiceForm(("toppings", "TI", new PdfNumber(-1)), ("toppings", "V", Text("Cheese")))));
        // A list too low for one row shows one all the same: the chosen option.
        Assert.Equal(["Onions"], Rows(ChoiceForm(("toppings", "Rect", new PdfArray(300, 560, 500, 572)), ("toppings", "V", Text("Onions")))));
        // An option is one row, whatever line ends it has.
        Assert.Equal(["Two lines", "B"], Rows(ChoiceForm(("toppings", "Opt", Options("Two\r\nlines", "B")), ("toppings", "V", Text("B")))));

        // Several chosen options, from another program: the list starts at the first of them, and follows a scroll
        // position only when every one of them shows from there.
        static (string, string, PdfObject) Chosen(params string[] values) => ("toppings", "V", new PdfArray(values.Select(value => (PdfObject)Text(value))));
        Assert.Equal(["Mushrooms", "Peppers", "Onions"], Rows(ChoiceForm(Chosen("Mushrooms", "Onions"))));
        Assert.Equal(["Cheese", "Olives", "Basil"], Rows(ChoiceForm(("toppings", "TI", new PdfNumber(0)), Chosen("Olives", "Basil"))));
        Assert.Equal(["Basil", "Mushrooms", "Peppers"], Rows(ChoiceForm(("toppings", "TI", new PdfNumber(1)), Chosen("Basil", "Peppers"))));
        // When they do not all show at once the field is refused. NUXPDF-62 found Olives and Onions chosen and the page
        // showing Olives, Basil and Mushrooms: two options that were not chosen in the place of one that was.
        foreach (var apart in new[] { ChoiceForm(Chosen("Olives", "Onions")), ChoiceForm(Chosen("Olives", "Peppers")), ChoiceForm(("toppings", "TI", new PdfNumber(3)), Chosen("Cheese", "Onions")) })
            Assert.Contains("'toppings': its chosen options do not all show in the list at once.", Assert.Throws<PdfNotSupportedException>(() => apart.Form!.Flatten()).Message);
    }

    /// <summary>Every chosen option is on light blue: the positions the list keeps (/I) count only when they agree with its values in full.</summary>
    [Fact]
    public static void AListBoxMarksEveryChosenOptionAndOneWithoutOptionsShowsItsValues()
    {
        static string[] Marked(string appearance) => Lines(appearance).Where(line => Highlights(appearance).Any(mark => mark.Y < line.Y && line.Y < mark.Y + mark.H)).Select(line => line.Text).ToArray();
        var values = new PdfArray(new PdfObject[] { Text("Cheese"), Text("Basil") });
        // Positions that name an option that is not chosen, too few of the chosen ones, or more than are chosen.
        foreach (var positions in new[] { new PdfArray(0, 1), new PdfArray(0), new PdfArray(0, 1, 2) })
            Assert.Equal(["Cheese", "Basil"], Marked(Drawn(Flattened(ChoiceForm(("size", "Opt", Options("Cheese", "Olives", "Basil")), ("size", "V", values), ("size", "I", positions)))).Single()));
        string outside = Drawn(Flattened(ChoiceForm(("size", "V", Text("Large")), ("size", "I", new PdfArray(-1, 99, 2))))).Single();
        Assert.Equal(["Large"], Marked(outside));
        string none = Drawn(Flattened(ChoiceForm(("size", "Opt", PdfNull.Instance), ("size", "V", values)))).Single();
        Assert.Equal(["Cheese", "Basil"], Lines(none).Select(line => line.Text));
        Assert.Equal(["Cheese", "Basil"], Marked(none));
    }

    [Fact]
    public static void AnOptionWithoutAnExportValueIsMatchedByItsTextAndAValueOfADropDownThatIsNoOptionIsShownAsTyped()
    {
        var doc = ChoiceForm();
        doc.Form!["city"].SetValue("Rome");
        doc.Form["country"].SetValue("Germany");   // the display text, not an export value: no option has it
        doc.Form["name"].SetValue(" One\rTwo\r\nThree");   // a field of one line shows a line end as a space, and keeps a space it begins with
        byte[] pdf = Flattened(doc);
        Assert.Equal(["Rome"], Lines(DrawnWith(pdf, "Rome")).Select(line => line.Text));
        Assert.Equal(["Germany"], Lines(DrawnWith(pdf, "Germany")).Select(line => line.Text));
        Assert.Equal([" One Two Three"], Lines(DrawnWith(pdf, " One Two Three")).Select(line => line.Text));
    }

    /// <summary>
    /// A list box may keep the positions of its chosen options beside its value (/I), and a viewer may go by them.
    /// Once the value is set here they are out of date, so they are taken away; the ones another program wrote
    /// are followed where they agree with the value.
    /// </summary>
    [Fact]
    public static void TheChosenPositionsOfAListBoxGoWhenItsValueIsSet()
    {
        var positions = new PdfArray(0);
        var doc = ChoiceForm(("size", "I", positions), ("size", "V", Text("Small")));
        True(doc.Form!["size"].Dictionary.ContainsKey("I"), "the form keeps the positions it was given");
        doc.Form["size"].SetValue("Large");
        True(!doc.Form["size"].Dictionary.ContainsKey("I"), "the old positions are gone");
        string set = DrawnWith(Flattened(doc), "Large");
        var mark = Assert.Single(Highlights(set));
        var lines = Lines(set);
        True(mark.Y < lines[2].Y && lines[2].Y < mark.Y + mark.H, "Large is on light blue");

        // Two options that stand for the same value: the positions say which one is chosen.
        var twice = ChoiceForm(("size", "Opt", Options("S|Small", "M|Medium", "M|Medium again")), ("size", "V", Text("M")), ("size", "I", new PdfArray(2)));
        string appearance = DrawnWith(Flattened(twice), "Medium again");
        var chosen = Assert.Single(Highlights(appearance));
        var again = Lines(appearance)[2];
        True(chosen.Y < again.Y && again.Y < chosen.Y + chosen.H, "only the option the positions name is on light blue");
    }

    /// <summary>An appearance as another program draws it: the text, and none of what is drawn here around it.</summary>
    private static PdfStream Elsewhere(string text) => PdfStream.Create(Encoding.ASCII.GetBytes($"BT /Helv 10 Tf 2 5 Td ({text}) Tj ET"), compress: false, new PdfDictionary
    {
        ["Type"] = new PdfName("XObject"), ["Subtype"] = new PdfName("Form"), ["BBox"] = new PdfArray(0, 0, 200, 20),
    });

    [Fact]
    public static void AnAppearanceThatAnotherProgramDrewIsKept()
    {
        // The second field has an appearance for when it is pressed and none for when it is not: that one is drawn here.
        var doc = ChoiceForm(("country", "V", Text("XNL")), ("country", "AP", new PdfDictionary { ["N"] = new PdfRef(Elsewhere("Drawn elsewhere")) }),
            ("city", "V", Text("Rome")), ("city", "AP", new PdfDictionary { ["D"] = new PdfRef(Elsewhere("Pressed")) }));
        byte[] pdf = Flattened(doc);
        Equal(2, Drawn(pdf).Count(content => content.Contains("(Rome) Tj") || content.Contains("(Drawn elsewhere) Tj")), "the appearance that was there, and the one that was missing:");
        Assert.Contains(Drawn(pdf), content => content.Contains("(Drawn elsewhere) Tj"));
        Assert.DoesNotContain(Drawn(pdf), content => content.Contains("(Netherlands) Tj"));
    }

    /// <summary>
    /// Nothing is drawn for a field that has no value and no appearance. One whose value is set to nothing here gets
    /// its background and border and no text, also when its font could not be drawn with.
    /// </summary>
    [Fact]
    public static void AFieldThatIsLeftEmptyGetsNothingDrawnAndOneThatIsEmptiedHereItsBackgroundAndBorder()
    {
        var plain = ChoiceForm();
        plain.Form!["country"].SetValue("XFR");
        plain.Form["city"].SetValue("");
        Assert.Contains("(France) Tj", string.Concat(Drawn(Flattened(plain))));

        static (string, string, PdfObject) Grey(string field) => (field, "MK", new PdfDictionary { ["BG"] = new PdfArray(0.9), ["BC"] = new PdfArray(0, 0, 1) });
        var doc = ChoiceForm(Grey("city"), ("city", "V", Text("Rome")), Grey("size"), Grey("name"), ("name", "V", Text("Ada")), ("name", "DA", Operators("/Gone 10 Tf 0 g")));
        doc.Form!["city"].SetValue("");
        doc.Form["name"].SetValue("");
        var drawn = Drawn(Flattened(doc));
        Equal(2, drawn.Count, "the two that were emptied, and not the list that nobody gave a value:");
        Equal("0.9 g 0 0 200 20 re f 0 0 1 RG 1 w 0.5 0.5 199 19 re S ", drawn[0], "the drop-down:");
        Equal(drawn[0], drawn[1], "the text field, whose font is not in the form:");
    }

    [Fact]
    public static void CheckBoxesAndRadioButtonsSetHereShowTheirStateWhenFlattened()
    {
        foreach (bool check in new[] { true, false })
        {
            var doc = PdfDocument.Open(Asset("form.pdf"));
            var form = doc.Form!;
            // The appearances are told apart by which object they are: the two buttons look the same when on.
            static PdfStream Appearance(PdfDictionary widget, string state) => (PdfStream)widget.GetDict("AP")!.GetDict("N")!.Get(state)!;
            var box = form["agree"].Dictionary;
            var buttons = form["color"].Dictionary.GetArray("Kids")!.Items.Select(kid => (PdfDictionary)kid.Resolve()).ToList();
            var blue = buttons.Single(button => button.GetDict("AP")!.GetDict("N")!.ContainsKey("blue"));
            var red = buttons.Single(button => button.GetDict("AP")!.GetDict("N")!.ContainsKey("red"));

            form["agree"].SetChecked(!check);
            form["agree"].SetChecked(check);
            form["color"].SetValue("red");
            form["color"].SetValue("blue");
            form.Flatten();
            var drawn = doc.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(value => value.Resolve()).ToList();
            bool Shows(PdfStream appearance) => drawn.Any(item => ReferenceEquals(item, appearance));
            True(Shows(Appearance(box, check ? "Yes" : "Off")) && !Shows(Appearance(box, check ? "Off" : "Yes")), "the check box shows its state, checked: " + check);
            // The two buttons may share their "off" appearance, so each state is looked for once.
            True(Shows(Appearance(blue, "blue")), "the chosen radio button is on");
            True(Shows(Appearance(red, "Off")), "the other radio button is off");
            True(ReferenceEquals(Appearance(red, "red"), Appearance(blue, "blue")) || !Shows(Appearance(red, "red")), "the other radio button is not on");
            True(ReferenceEquals(Appearance(blue, "Off"), Appearance(red, "Off")) || !Shows(Appearance(blue, "Off")), "the chosen radio button is not off");
            Equal(4, drawn.Count, "the text field, the check box and the two radio buttons");
        }
    }

    /// <summary>
    /// Each thing that stands in the way of drawing a field exactly as it is. Where neither the field's own font nor a
    /// built-in one draws the value, SetValue draws nothing and leaves the field to the viewer, and Flatten refuses the form, by the field's name and the reason and never with the
    /// value, before it has changed anything: the file saves as it would have without the call.
    /// </summary>
    [Fact]
    public static void AFieldThatCannotBeDrawnExactlyIsRefusedByNameAndNothingIsChanged()
    {
        static PdfDictionary One(string key, PdfObject value) => new() { [key] = value };
        var moved = One("BaseEncoding", new PdfName("WinAnsiEncoding"));
        moved["Differences"] = new PdfArray(new PdfObject[] { new PdfNumber(119), new PdfName("eth"), new PdfName("Euro") });
        var noHyphen = One("BaseEncoding", new PdfName("WinAnsiEncoding"));
        noHyphen["Differences"] = new PdfArray(new PdfObject[] { new PdfNumber(45), new PdfName("eth"), new PdfNumber(173), new PdfName("Euro") });
        PdfObject none = PdfNull.Instance, arial = new PdfName("Arial");
        // Null where only the field's own font stands in the way: since NUXPDF-69 the built-in font draws the value.
        // Empty where the field's own font draws it. Since NUXPDF-141 SetValue draws both as Flatten does.
        var cases = new (string Value, string? Reason, (string, string, PdfObject)[] Change)[]
        {
            ("Comb", "", [("name", "Ff", new PdfNumber(1 << 24))]),
            ("Turned", "", [("name", "MK", One("R", new PdfNumber(90)))]),
            ("Upside down", "", [("name", "MK", One("R", new PdfNumber(180)))]),
            ("Gone", "its widget has no rectangle", [("name", "Rect", new PdfArray(1, 2, 3))]),
            ("No font", "its default appearance (/DA) is not", [("name", "DA", Operators("0 g")), ("/form", "DA", none)]),
            ("Spaced", "its default appearance (/DA) is not", [("name", "DA", Operators("/Helv 10 Tf 0 g 2 Tc"))]),
            // One whose descriptor does not say it is nonsymbolic is not known to be a font of text: no built-in font
            // stands in for it.
            ("Composite", null, [("/font", "Subtype", new PdfName("Type0"))]),
            ("Dingbats", "/Helv is a symbol font", [("/font", "BaseFont", new PdfName("ZapfDingbats"))]),
            ("Flagged", "/Helv is a symbol font", [("/font", "FontDescriptor", One("Flags", new PdfNumber(4)))]),
            ("Partial", null, [("/font", "BaseFont", new PdfName("ABCDEF+Helvetica"))]),
            ("Expert", null, [("/font", "Encoding", new PdfName("MacExpertEncoding"))]),
            ("Built in", null, [("/font", "Encoding", none), ("/font", "BaseFont", arial)]),
            ("Embedded", "the encoding of its font /Helv is not", [("/font", "Encoding", none), ("/font", "FontDescriptor", One("FontFile", new PdfNumber(0)))]),
            ("Unmeasured", null, [("/font", "BaseFont", arial)]),
            ("Zoë Ωkeefe", null, []),
            ("left\tright", "its text has the control character U+0009, which NuxPdf does not draw", []),
            ("soft\u00ADhyphen", null, []),
            ("smile 😀", "the built-in font Arimo has no character U+1F600", []),
            ("Café", null, [("/font", "Encoding", new PdfName("MacRomanEncoding"))]),
            ("It's", null, [("/font", "Encoding", none)]),
            ("a`b", null, [("/font", "Encoding", new PdfName("StandardEncoding"))]),
            ("now", null, [("/font", "Encoding", moved)]),
            ("fox", null, [("/font", "Encoding", moved)]),
            ("fizz", null, [("/font", "FirstChar", new PdfNumber(32)), ("/font", "Widths", new PdfArray(Enumerable.Repeat(500.0, 90).ToArray()))]),
            ("buzz", null, [("/font", "FirstChar", new PdfNumber(32)), ("/font", "Widths", new PdfArray([.. Enumerable.Repeat(500.0, 90), 0]))]),
            ("Unplaced", null, [("/font", "BaseFont", arial), ("/font", "Widths", new PdfArray(Enumerable.Repeat(500.0, 256).ToArray()))]),
            ("No first code", null, [("/font", "Widths", new PdfArray(Enumerable.Repeat(500.0, 256).ToArray()))]),
            // A line end shows as a space in a field of one line, and this font has no width for the space: NUXPDF-62 found a KeyNotFoundException here.
            ("a\nb", null, [("/font", "BaseFont", arial), ("/font", "FirstChar", new PdfNumber(33)), ("/font", "Widths", new PdfArray(Enumerable.Repeat(556.0, 223).ToArray()))]),
            (new string('m', 100), "its text does not fit in the field at 4 points", [("name", "DA", none)]),
            ("Low", "its text does not fit in the field at 4 points", [("name", "DA", none), ("name", "Rect", new PdfArray(300, 700, 500, 705.9))]),
            ("1\n2\n3\n4\n5", "its text does not fit in the field at 4 points", [("name", "DA", none), ("name", "Ff", new PdfNumber(1 << 12))]),
            (" indented", "", [("name", "Ff", new PdfNumber(1 << 12))]),
            ("trailing ", "", [("name", "Ff", new PdfNumber(1 << 12)), ("name", "Q", new PdfNumber(1))]),
            // A field of several lines whose font has no hyphen to draw where a line breaks at a soft hyphen: it threw a KeyNotFoundException.
            ("co\u00ADoperation", null, [("name", "Ff", new PdfNumber(1 << 12)), ("name", "Rect", new PdfArray(300, 640, 350, 720)), ("/font", "Encoding", noHyphen)]),
        };
        foreach (var (value, reason, change) in cases)
        {
            // The drop-down has a value from another program and can be drawn: it is not what stands in the way.
            var doc = ChoiceForm([.. change, ("country", "V", Text("XDE"))]);
            var field = doc.Form!["name"];
            field.SetValue(value);
            bool drawnHere = reason is null or "";
            Equal(drawnHere, field.Dictionary.ContainsKey("AP"), value + ": SetValue draws it;");
            // A widget without a rectangle shows nothing in any viewer, so none is asked for it.
            bool left = !drawnHere && value != "Gone";
            Equal(left, doc.Catalog.GetDict("AcroForm")!.Get("NeedAppearances") is PdfBool { Value: true }, value + ": it is left to the viewer;");
            Equal(left, doc.Warnings.Any(warning => warning.Kind == PdfWarningKind.FieldNotDrawn), value + ": and a warning says so;");
            string before = Saved(doc);
            if (reason is null or "")
            {
                // Flatten draws the value itself where another program set it.
                Assert.Contains(reason is null ? "/NuxF " : "/Helv ", Encoding.Latin1.GetString(((PdfStream)field.Dictionary.GetDict("AP")!.Get("N")!.Resolve()).Decode()));
                doc = ChoiceForm([.. change, ("country", "V", Text("XDE")), ("name", "V", Text(value))]);
                var drawings = Drawn(Flattened(doc));
                if (reason is null) True(drawings.Count(drawn => drawn.Contains("/NuxF ", StringComparison.Ordinal)) is 1 or 2, value + ": drawn in the built-in font");
                else Assert.Contains(drawings, drawn => drawn.Contains($"({value.TrimEnd()}) Tj", StringComparison.Ordinal) && !drawn.Contains("/NuxF ", StringComparison.Ordinal));
                continue;
            }
            string message = Assert.Throws<PdfNotSupportedException>(() => doc.Form.Flatten()).Message;
            True(message.Contains("'name': ") && message.Contains(reason) && message.EndsWith(". Nothing has been changed.", StringComparison.Ordinal), $"{value}: \"{reason}\" is not what this says: {message}");
            True(!message.Contains(value), value + ": the value is not in the message: " + message);
            Equal(reason.Contains("/Helv"), message.Contains("'country'"), value + ": the drop-down is named when its font is what stands in the way, and only then;");
            Equal(before, Saved(doc), value + ": the file saves as before the call;");
            Equal(6, doc.Form!.Fields.Count, value + ": the form still has its fields;");
        }

        // A check box that is on, and has nothing to show for it.
        var box = ChoiceForm();
        box.Form!["box"].SetChecked(true);
        Assert.Contains("'box': it is on, and has no appearance for that state.", Assert.Throws<PdfNotSupportedException>(() => box.Form.Flatten()).Message);
        Assert.Contains("'box': it is on", Assert.Throws<PdfNotSupportedException>(() => ChoiceForm(("box", "V", new PdfName("Yes"))).Form!.Flatten()).Message);
        // Every option of a list that would be drawn counts, chosen or not: NUXPDF-62 found such a list left blank.
        // Each field is named once, however many widgets it has. A widget that is hidden, or not shown on screen, is not drawn, so nothing stands in its way.
        var kids = new PdfArray(new[] { 300.0, 400.0, 500.0 }.Select(x => (PdfObject)new PdfRef(new PdfDictionary
        {
            ["Subtype"] = new PdfName("Widget"), ["Rect"] = new PdfArray(x, 700, x + 90, 720), ["F"] = new PdfNumber(x > 450 ? 2 : 4), ["MK"] = One("R", new PdfNumber(x > 450 ? 0 : 45)),
        })));
        var several = ChoiceForm(("size", "Opt", Options("Alpha", "سلام", "Gamma")), ("size", "V", Text("Alpha")), ("name", "Kids", kids), ("name", "V", Text("Twice")));
        string both = Assert.Throws<PdfNotSupportedException>(() => several.Form!.Flatten()).Message;
        Assert.EndsWith("as they are. 'size': its text is in a script from right to left whose letters NuxPdf does not join (U+0633). 'name': its widget is turned by something other than a quarter turn. To keep these fields, do not call Flatten, or change what stands in the way. Nothing has been changed.", both);
        var hidden = ChoiceForm(("toppings", "Opt", Options("A1", "A2", "A3", "Ωmega")), ("toppings", "V", Text("A1")), ("name", "F", new PdfNumber(32)), ("name", "V", Text("Ωmega")),
            ("city", "F", new PdfNumber(2)), ("city", "V", Text("Ωmega")), ("city", "AP", new PdfDictionary { ["N"] = new PdfRef(Elsewhere("Hidden")) }), ("country", "V", Text("Ωmega")));
        // Nor is a widget that no page lists.
        hidden.Pages[0].Dictionary.GetArray("Annots")!.Items.RemoveAll(item => ReferenceEquals(item.Resolve(), hidden.Form!["country"].Dictionary));
        Assert.Equal(["A1", "A2", "A3"], Lines(Drawn(Flattened(hidden)).Single()).Select(line => line.Text));

        // A field on a later page that is refused: the pages before it are as they were. Each copy of the form has two pages.
        var merged = PdfDocument.Merge(PdfDocument.Open(Asset("form.pdf")), PdfDocument.Open(Asset("form.pdf")));
        merged.Form!["name"].SetValue("Fine");
        merged.Form["name_2"].SetValue("سلام");
        string unflattened = Saved(merged);
        Assert.Contains("'name_2'", Assert.Throws<PdfNotSupportedException>(() => merged.Form.Flatten()).Message);
        Equal(unflattened, Saved(merged), "the merged file saves as before the call;");
        merged.Form["name_2"].SetValue("Omega");
        Assert.Contains(Drawn(Flattened(merged), 2), content => content.Contains("(Omega) Tj"));
    }

    /// <summary>
    /// The encoding Acrobat writes for the /Helv of a form, as tests/assets/form.pdf has it: no base encoding, and a
    /// name for the character of every code that is not plain ASCII, the apostrophe (39) and the euro sign (160) among them.
    /// </summary>
    private static PdfObject AcrobatEncoding() =>
        PdfDocument.Open(Asset("form.pdf")).Catalog.GetDict("AcroForm")!.GetDict("DR")!.GetDict("Font")!.GetDict("Helv")!.Get("Encoding")!;

    /// <summary>The given codes as a string of them is written when not all are printable ASCII.</summary>
    private static string Hex(params int[] codes) => "<" + Convert.ToHexString(codes.Select(code => (byte)code).ToArray()) + ">";

    /// <summary>
    /// The lines of a field of several lines break where the lines of a paragraph do (NUXPDF-74): at a soft hyphen,
    /// with a hyphen drawn, and at a zero-width space. Neither is drawn where no line breaks at it, and a
    /// non-breaking hyphen the font does not have is drawn as "-".
    /// </summary>
    [Fact]
    public static void AFieldOfSeveralLinesBreaksItsLinesAsAParagraphDoes()
    {
        // 46 points of room in 10-point Helvetica: "cooperation" is 52 points wide.
        var doc = ChoiceForm(("name", "Ff", new PdfNumber(1 << 12)), ("name", "Rect", new PdfArray(300, 640, 350, 720)));
        doc.Form!["name"].SetValue("co\u00ADoperation a\u2011b c\u200Bd");
        True(doc.Form["name"].Dictionary.ContainsKey("AP"), "SetValue draws the value");
        var shown = Regex.Matches(DrawnWith(Flattened(doc), "co-"), @"\((.*?)\) Tj").Select(line => line.Groups[1].Value);
        Equal("co-|operation|a-b cd", string.Join("|", shown));

        // A font whose hyphen has another code (200, and 45 is "eth"): the hyphen at the break is written with that code.
        var encoding = new PdfDictionary
        {
            ["BaseEncoding"] = new PdfName("WinAnsiEncoding"),
            ["Differences"] = new PdfArray(new PdfObject[] { new PdfNumber(45), new PdfName("eth"), new PdfNumber(200), new PdfName("hyphen") }),
        };
        var moved = ChoiceForm(("name", "Ff", new PdfNumber(1 << 12)), ("name", "Rect", new PdfArray(300, 640, 350, 720)), ("/font", "Encoding", encoding));
        moved.Form!["name"].SetValue("co\u00ADoperation");
        True(moved.Form["name"].Dictionary.ContainsKey("AP"), "SetValue draws the value in a font with the hyphen at another code");
        string appearance = Drawn(Flattened(moved)).Single();
        // "co" and the code 200, written in hexadecimal; then the next line.
        True(Regex.IsMatch(appearance, @"<636FC8> Tj .*\(operation\) Tj"), "the hyphen is written with its code: " + appearance);
    }

    /// <summary>
    /// A font's encoding may name the character of a code (/Differences), and Acrobat's /Helv does so for every code
    /// that is not plain ASCII. Each character is written with the code that shows it, and another reader finds the
    /// value on the page. Drawn as Windows-1252, O’Brien – €5 “ok” came out as O™Brien Œ •5 ﬁokﬂ (NUXPDF-62).
    /// </summary>
    [Fact]
    public static void AnotherReaderFindsTheValuesDrawnInTheFontAcrobatGivesAForm()
    {
        string[] values = ["José", "O'Brien", "O’Brien – €5 “ok”"];
        foreach (string value in values)
        {
            // A text field of one line, a narrow one of several lines, an editable drop-down, and a list that has the value as its only option.
            var doc = ChoiceForm(("/font", "Encoding", AcrobatEncoding()), ("toppings", "FT", new PdfName("Tx")), ("toppings", "Ff", new PdfNumber(0)),
                ("name", "Ff", new PdfNumber(1 << 12)), ("name", "Rect", new PdfArray(300, 640, 350, 720)), ("size", "Opt", Options(value)));
            foreach (string field in new[] { "toppings", "name", "city", "size" }) doc.Form![field].SetValue(value);
            byte[] pdf = Flattened(doc);
            var drawn = Drawn(pdf);
            Equal(4, drawn.Count, value + ": each field is drawn;");
            Equal(value.Length > 10 ? 2 : 1, Regex.Matches(drawn[3], " Tj ").Count, value + ": lines in the narrow field;");
            Equal(string.Join(' ', Enumerable.Repeat(value, 4)), IndependentReader.TextOf(pdf).Trim(), value + ": what another reader finds on the page;");
            if (value == values[2]) Assert.Contains(Hex('O', 144, 'B', 'r', 'i', 'e', 'n', ' ', 133, ' ', 160, '5', ' ', 141, 'o', 'k', 142) + " Tj", drawn[2]);

            // The form of the assets itself, which the font comes from.
            var asset = PdfDocument.Open(Asset("form.pdf"));
            asset.Form!["name"].SetValue(value);
            True(asset.Form["name"].Dictionary.ContainsKey("AP"), value + ": SetValue draws it");
            Assert.Contains(value, IndependentReader.TextOf(Flattened(asset)));
        }
    }

    /// <summary>
    /// The codes of a font are those of its base encoding, with the character that its encoding names for a code in
    /// that code's place (/Differences). A name that is none of the standard Latin ones, as /.notdef is none, leaves
    /// its code unused. A character that two codes show is written with the lower one that has a width, and it is as
    /// wide as the font says that code is; in a standard font without widths, as wide as the character is known to be.
    /// </summary>
    [Fact]
    public static void ACharacterIsWrittenWithTheCodeItsFontsEncodingNamesForItAndPlacedByThatCodesWidth()
    {
        static PdfDictionary Named(string? baseEncoding, params object[] differences)
        {
            var encoding = new PdfDictionary { ["Differences"] = new PdfArray(differences.Select(item => item is int code ? new PdfNumber(code) : item as PdfObject ?? new PdfName((string)item))) };
            if (baseEncoding is not null) encoding["BaseEncoding"] = new PdfName(baseEncoding);
            return encoding;
        }
        // Widths in the file: 10 points at 10 points for the code 66, and 5 for every other code from the first.
        static (string, string, PdfObject)[] Measured(PdfObject encoding, int first = 32) => [("/font", "Encoding", encoding), ("/font", "FirstChar", new PdfNumber(first)),
            ("/font", "Widths", new PdfArray(Enumerable.Range(first, 256 - first).Select(code => code == 66 ? 1000.0 : 500).ToArray()))];
        // The text is placed to the right in a field 200 points wide, so where it starts says how wide it was measured: what is given back is that width and what is shown.
        const string BuiltIn = "drawn in the built-in font";
        static string Shown(string value, params (string, string, PdfObject)[] font)
        {
            var doc = ChoiceForm([.. font, ("name", "Q", new PdfNumber(2))]);
            doc.Form!["name"].SetValue(value);
            try
            {
                string drawn = Drawn(Flattened(doc)).Single();
                // Where the font has no certain code for a character, the built-in font draws the value.
                if (drawn.Contains("/NuxF ", StringComparison.Ordinal)) return BuiltIn;
                var shown = Regex.Match(drawn, @"1 0 0 1 (\S+) \S+ Tm (.*?) Tj");
                return Math.Round(198 - Number(shown.Groups[1].Value), 2).ToString(CultureInfo.InvariantCulture) + " " + shown.Groups[2].Value;
            }
            catch (PdfNotSupportedException refused) { return refused.Message; }
        }
        const string Windows = "WinAnsiEncoding";

        // Two letters that change places: each is written with the other's code, and is as wide as that code.
        var swapped = Measured(Named(Windows, 65, "B", "A"));
        Equal("10 (B)", Shown("A", swapped));
        Equal("5 (A)", Shown("B", swapped));
        Equal("20 (BAC)", Shown("ABC", swapped));
        // A name takes the place of what the base encoding has at its code, and a number starts counting anew.
        Equal("10 (wx)", Shown("ð€", Measured(Named(Windows, 119, "eth", "Euro"))));
        Equal(BuiltIn, Shown("ðw€",Measured(Named(Windows, 119, "eth", "Euro"))));
        Equal("10 (FA)", Shown("AB", Measured(Named(Windows, 65, "B", 70, "A"))));
        // A name before the first number, or at a number that is no code, is the name of no code.
        Equal("20 (ABC)", Shown("ABC", Measured(Named(Windows, "B", "C", 65, "A", 256, "B", -1, "C", "C"), first: 0)));
        // What is neither a number nor a name is skipped and takes no code: counted as one, a null made every name after it one code off (NUXPDF-62).
        Equal("10 " + Hex(129, 130), Shown("•†", Measured(Named(Windows, 129, PdfNull.Instance, "bullet", Text("x"), "dagger"))));
        // A first code that is no code leaves the font without a width, and without an error of another kind.
        Equal(BuiltIn, Shown("A", ("/font", "FirstChar", new PdfNumber(int.MinValue)), ("/font", "Widths", new PdfArray(500, 500))));
        // A name that is none of the standard ones, and /.notdef: only the character that was at that code is without one.
        foreach (string name in new[] { "Alpha", "uni0041", "a1", ".notdef" })
        {
            Equal(BuiltIn, Shown("BAC", Measured(Named(Windows, 65, name))), "the font has no code for A, with /" + name + ":");
            Equal("15 (BC)", Shown("BC", Measured(Named(Windows, 65, name))), "the others are drawn, with /" + name + ":");
        }
        // Two codes for one character: the lower one is written, whichever of them the base encoding had.
        Equal("5 (A)", Shown("A", Measured(Named(Windows, 200, "A"))));
        Equal("5 (!)", Shown("z", Measured(Named(Windows, 33, "z"))));
        Equal(BuiltIn, Shown("!",Measured(Named(Windows, 33, "z"))));
        // The lower one that has a width: here the widths start at the code 100.
        Equal("5 " + Hex(200), Shown("A", Measured(Named(Windows, 200, "A"), first: 100)));
        Equal(BuiltIn, Shown("AB",Measured(Named(Windows, 200, "A"), first: 100)));

        // A standard font without widths, in Acrobat's encoding: the euro sign is at 160 and as wide as Helvetica's
        // euro sign, 5.56 points, not as what Windows-1252 has at 160, a space of 2.78. A character the encoding names
        // and the library has no width for is not drawn; with widths in the file it is.
        var acrobat = ("/font", "Encoding", AcrobatEncoding());
        Equal("7.78 " + Hex(128, 146), Shown("€’"), "in Windows-1252 the euro sign is at 128 and the curved apostrophe at 146:");
        Equal("5.56 " + Hex(160), Shown("€", acrobat));
        Equal("12.47 (It's)", Shown("It's", acrobat));
        Equal("3.33 (`)", Shown("`", acrobat));
        Equal(BuiltIn, Shown("Łódź", acrobat));
        Equal("20 " + Hex(149, 243, 'd', 'z'), Shown("Łódz", Measured(AcrobatEncoding())));
        // Without a base encoding a standard font has its own, in which only plain ASCII is certain: a name adds to it.
        Equal("5.56 " + Hex(200), Shown("é", ("/font", "Encoding", Named(null, 200, "eacute"))));
        Equal("5.56 " + Hex(200), Shown("é", ("/font", "Encoding", Named("MacRomanEncoding", 200, "eacute"))));
        Equal(BuiltIn, Shown("è",("/font", "Encoding", Named("MacRomanEncoding", 200, "eacute"))));
    }

    /// <summary>
    /// Every glyph name of the standard Latin character set stands for its character: the 229 names in the order of
    /// the table in Annex D.2 of the PDF specification, each at a code of its own from 27 on, and their characters in
    /// the same order.
    /// </summary>
    [Fact]
    public static void EveryGlyphNameOfTheStandardLatinCharacterSetShowsItsCharacter()
    {
        string[] names = ("A AE Aacute Acircumflex Adieresis Agrave Aring Atilde B C Ccedilla D E Eacute Ecircumflex Edieresis Egrave Eth Euro F G H I Iacute Icircumflex Idieresis Igrave " +
            "J K L Lslash M N Ntilde O OE Oacute Ocircumflex Odieresis Ograve Oslash Otilde P Q R S Scaron T Thorn U Uacute Ucircumflex Udieresis Ugrave V W X Y Yacute Ydieresis Z Zcaron " +
            "a aacute acircumflex acute adieresis ae agrave ampersand aring asciicircum asciitilde asterisk at atilde b backslash bar braceleft braceright bracketleft bracketright breve " +
            "brokenbar bullet c caron ccedilla cedilla cent circumflex colon comma copyright currency d dagger daggerdbl degree dieresis divide dollar dotaccent dotlessi e eacute ecircumflex " +
            "edieresis egrave eight ellipsis emdash endash equal eth exclam exclamdown f fi five fl florin four fraction g germandbls grave greater guillemotleft guillemotright guilsinglleft " +
            "guilsinglright h hungarumlaut hyphen i iacute icircumflex idieresis igrave j k l less logicalnot lslash m macron minus mu multiply n nine ntilde numbersign o oacute ocircumflex " +
            "odieresis oe ogonek ograve one onehalf onequarter onesuperior ordfeminine ordmasculine oslash otilde p paragraph parenleft parenright percent period periodcentered perthousand " +
            "plus plusminus q question questiondown quotedbl quotedblbase quotedblleft quotedblright quoteleft quoteright quotesinglbase quotesingle r registered ring s scaron section " +
            "semicolon seven six slash space sterling t thorn three threequarters threesuperior tilde trademark two twosuperior u uacute ucircumflex udieresis ugrave underscore " +
            "v w x y yacute ydieresis yen z zcaron zero").Split(' ');
        const string characters = "AÆÁÂÄÀÅÃBCÇDEÉÊËÈÐ€FGHIÍÎÏÌ" +
            "JKLŁMNÑOŒÓÔÖÒØÕPQRSŠTÞUÚÛÜÙVWXYÝŸZŽ" +
            "aáâ´äæà&å^~*@ãb\\|{}[]˘" +
            "¦•cˇç¸¢ˆ:,©¤d†‡°¨÷$˙ıeéê" +
            "ëè8…—–=ð!¡fﬁ5ﬂƒ4⁄gß`>«»‹" +
            "›h˝-iíîïìjkl<¬łm¯−µ×n9ñ#oóô" +
            "öœ˛ò1½¼¹ªºøõp¶()%.·‰" +
            "+±q?¿\"„“”‘’‚'r®˚sš§" +
            ";76/ £tþ3¾³˜™2²uúûüù_" +
            "vwxyýÿ¥zž0";
        Equal(229, names.Distinct().Count(), "names:");
        Equal(229, characters.Distinct().Count(), "characters:");
        var encoding = new PdfDictionary { ["Differences"] = new PdfArray([new PdfNumber(27), .. names.Select(name => new PdfName(name))]) };
        (string, string, PdfObject)[] font = [("/font", "Encoding", encoding), ("/font", "FirstChar", new PdfNumber(27)), ("/font", "Widths", new PdfArray(Enumerable.Repeat(500.0, 229).ToArray()))];
        for (int i = 0; i < names.Length; i++)
        {
            var one = ChoiceForm(font);
            one.Form!["name"].SetValue(characters[i].ToString());
            True(one.Form["name"].Dictionary.ContainsKey("AP"), $"/{names[i]} is U+{(int)characters[i]:X4}");
        }
        var doc = ChoiceForm(font);
        doc.Form!["name"].SetValue(characters);
        Assert.Contains(Hex(Enumerable.Range(27, 229).ToArray()) + " Tj", Drawn(Flattened(doc)).Single());
    }

    /// <summary>The field's own font places the text: by the widths its file gives, or by those of the standard font it names.</summary>
    [Fact]
    public static void TextIsPlacedByTheWidthsOfTheFieldsOwnFont()
    {
        static double X(byte[] pdf, string text) => Number(Regex.Match(DrawnWith(pdf, text), @"1 0 0 1 (\S+) \S+ Tm \(" + Regex.Escape(text) + @"\) Tj").Groups[1].Value);
        // Courier: ten characters of 7.2 points end two points from the right edge of a field 100 points wide.
        // The field has resources of its own, which come before the form's: there /Helv is Courier.
        // Measured as Helvetica, which is narrower, the text started too far right and lost its last digit.
        var courier = ChoiceForm(("name", "Q", new PdfNumber(2)), ("name", "Rect", new PdfArray(300, 700, 400, 720)), ("name", "DA", Operators("/Helv 12 Tf 0 g")),
            ("name", "DR", new PdfDictionary { ["Font"] = new PdfDictionary { ["Helv"] = new PdfDictionary { ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Courier") } } }));
        courier.Form!["name"].SetValue("1234567.89");
        Near(100 - 2 - 72, X(Flattened(courier), "1234567.89"), "Courier, to the right:");
        // Widths in the file, ten times each code: A and B are 6.5 and 6.6 points wide at 10 points. The size is not a whole number.
        var widths = new PdfArray(Enumerable.Range(32, 95).Select(code => code * 10.0).ToArray());
        var measured = ChoiceForm(("name", "Q", new PdfNumber(1)), ("name", "DA", Operators("/Helv 9.5 Tf 0 g")), ("/font", "BaseFont", new PdfName("Arial")), ("/font", "Subtype", new PdfName("TrueType")), ("/font", "FirstChar", new PdfNumber(32)), ("/font", "Widths", widths));
        measured.Form!["name"].SetValue("AB");
        Near((200 - 13.1 * 0.95) / 2, X(Flattened(measured), "AB"), "the widths of the file, centred:");
        // Helvetica without an encoding, the alignment from the form, and a default appearance split by a tab and a line end.
        var form = ChoiceForm(("/form", "Q", new PdfNumber(2)), ("/font", "Encoding", PdfNull.Instance), ("name", "DA", Operators("0 0 1 rg\n/Helv\t10 Tf")), ("country", "V", Text("XFR")));
        form.Form!["name"].SetValue("Oslo");
        byte[] pdf = Flattened(form);
        Near(200 - 2 - 20.56, X(pdf, "Oslo"), "Helvetica, to the right:");
        Near(200 - 2 - 31.12, X(pdf, "France"), "a drop-down, to the right:");
        Assert.Contains("BT 0 0 1 rg /Helv 10 Tf 1 0 0 1 ", DrawnWith(pdf, "Oslo"));
    }

    /// <summary>
    /// A text field of several lines is wrapped at its width by the widths of its own font, and a field whose
    /// default appearance has no size (0) gets one from its height, so that one line is inside the field.
    /// </summary>
    [Fact]
    public static void AFieldOfSeveralLinesIsWrappedByItsOwnFontAndAFieldWithoutASizeGetsOneFromItsHeight()
    {
        // Courier at 10 points: 6 points a character, so 32 characters fit in the 196 points between the margins.
        // A line ends at a carriage return, a line feed or both. A space before one does not show in text placed from the left.
        string[] words = [new string('x', 16), new string('y', 15), new string('z', 16), new string('w', 16), .. Enumerable.Range(1, 40).Select(i => new string((char)('a' + i % 26), 1 + i * 7 % 9))];
        string value = string.Join(' ', words[..15]) + "\r" + string.Join(' ', words[15..29]) + " \r\n" + string.Join(' ', words[29..]);
        var expected = new List<string>();
        foreach (string paragraph in value.Split(["\r\n", "\r"], StringSplitOptions.None))
        {
            string line = "";
            foreach (string word in paragraph.Split(' '))
                if (line.Length == 0 || word.Length == 0) line += word; else if (line.Length + 1 + word.Length <= 32) line += " " + word; else { expected.Add(line); line = word; }
            expected.Add(line);
        }
        var multiline = ("name", "Ff", (PdfObject)new PdfNumber(1 << 12));
        var doc = ChoiceForm(multiline, ("name", "Rect", new PdfArray(300, 400, 500, 720)), ("/font", "BaseFont", new PdfName("Courier")));
        doc.Form!["name"].SetValue(value);
        var lines = Lines(Drawn(Flattened(doc)).Single());
        Assert.Equal(expected, lines.Select(line => line.Text));
        True(expected.Count > 8 && expected.Any(line => line.Length == 32), "the value is long enough to be wrapped, and one line is full");
        for (int i = 0; i < lines.Count; i++) Near(320 - 2 - 9 - i * 11.5, lines[i].Y, $"line {i + 1} is one line below the one before it:");

        var auto = ("name", "DA", (PdfObject)PdfNull.Instance);   // so the form's own counts: /Helv 0 Tf 0 g
        foreach (var (height, size) in new[] { (20.0, 12), (14.0, 10), (6.0, 4) })
        {
            var one = ChoiceForm(auto, ("name", "Rect", new PdfArray(300, 700, 500, 700 + height)));
            one.Form!["name"].SetValue("Auto");
            string appearance = Drawn(Flattened(one)).Single();
            Assert.Contains($"/Helv {size} Tf", appearance);
            double baseline = Lines(appearance).Single().Y;
            True(baseline - 0.21 * size >= 0 && baseline + 0.72 * size <= height, $"at {size} points the line at {baseline} is inside a field {height} high");
        }
        var several = ChoiceForm(auto, multiline, ("name", "Rect", new PdfArray(300, 640, 500, 720)), ("name", "V", Text("Two\nlines")));
        Assert.Contains("/Helv 11 Tf", Drawn(Flattened(several)).Single());
        // A list without a size has rows of 12 points, also one that is narrower than its options.
        Assert.Contains("/Helv 12 Tf", Drawn(Flattened(ChoiceForm(("size", "DA", PdfNull.Instance), ("size", "Rect", new PdfArray(50, 560, 70, 640)), ("size", "V", Text("Small"))))).Single());

        // A value that is too wide at that size is made smaller until all of it is inside the field: NUXPDF-62 found
        // 40% of this note cut off at 12 points. Placed to the right, it begins where the room for text begins, 2 points in.
        const string note = "This note was drawn small by the program that filled it in END";
        var wide = ChoiceForm(auto, ("name", "Q", new PdfNumber(2)));
        wide.Form!["name"].SetValue(note);
        True(wide.Form["name"].Dictionary.ContainsKey("AP"), "SetValue draws the note");
        var fitted = Regex.Match(Drawn(Flattened(wide)).Single(), @"q 1 1 198 18 re W n BT /Helv (\S+) Tf 0 g 1 0 0 1 (\S+) \S+ Tm \(" + note + @"\) Tj");
        Equal("7.18", fitted.Groups[1].Value, "the size at which the note is 196 points wide:");
        True(Number(fitted.Groups[2].Value) is >= 2 and < 2.3, "the note begins at " + fitted.Groups[2].Value);
        // Lines that are too many are made smaller, half a point at a time, until the last one is inside the field.
        var five = ChoiceForm(auto, multiline, ("name", "Rect", new PdfArray(300, 690, 500, 720)));
        five.Form!["name"].SetValue("one\ntwo\nthree\nfour\nfive");
        string small = Drawn(Flattened(five)).Single();
        Assert.Contains("q 1 1 198 28 re W n BT /Helv 4.5 Tf", small);
        var rows = Lines(small);
        Assert.Equal(["one", "two", "three", "four", "five"], rows.Select(line => line.Text));
        True(rows[0].Y + 0.72 * 4.5 <= 29 && rows[^1].Y - 0.22 * 4.5 >= 1, $"the five lines are inside the field, from {rows[0].Y} down to {rows[^1].Y}");
        // At a size the field sets itself the text is not made smaller: what has no room is cut off at the field's
        // edge. A long line in a drop-down, the options of a narrow list, and the last of five lines at 11 points.
        var narrow = ChoiceForm(("country", "Rect", new PdfArray(50, 700, 90, 720)), ("country", "V", Text("XNL")), ("size", "Rect", new PdfArray(50, 560, 70, 640)), ("size", "V", Text("Medium")),
            multiline, ("name", "DA", Operators("/Helv 11 Tf 0 g")), ("name", "Rect", new PdfArray(300, 690, 500, 720)), ("name", "V", Text("one\ntwo\nthree\nfour\nfive")));
        var cut = Drawn(Flattened(narrow));
        Assert.Contains("q 1 1 38 18 re W n BT /Helv 10 Tf 0 0 1 rg 1 0 0 1 2 7.2 Tm (Netherlands) Tj", cut[0]);
        True(cut[1].Contains("q 1 1 18 78 re W n ") && cut[1].Contains("1 0 0 1 2 57.5 Tm (Medium) Tj"), cut[1]);
        True(cut[2].Contains("q 1 1 198 28 re W n BT /Helv 11 Tf") && Lines(cut[2]) is { Count: 5 } below && below[^1].Y < 0, cut[2]);
        // A line end takes no character of the font: one without a space draws two lines.
        var unspaced = ChoiceForm(multiline, ("/font", "BaseFont", new PdfName("Arial")), ("/font", "FirstChar", new PdfNumber(33)), ("/font", "Widths", new PdfArray(Enumerable.Repeat(556.0, 223).ToArray())));
        unspaced.Form!["name"].SetValue("a\nb");
        Assert.Equal(["a", "b"], Lines(Drawn(Flattened(unspaced)).Single()).Select(line => line.Text));
    }

    /// <summary>
    /// What a refusal says is bounded, whatever the file holds: a name from the file is cut to 60 characters, and ten
    /// fields are named, with the number of the others. NUXPDF-62 found a file of 8 kilobytes, with a font name of a
    /// megabyte in the form's default appearance and 300 fields, that made a message of 314 million characters and
    /// took 4 gigabytes. The default appearance and the font are read once for the form, not once for each field.
    /// </summary>
    [Fact]
    public static void ARefusalIsShortAndQuickWhateverNamesTheFileHolds()
    {
        static PdfDocument Fields(int count, string da, string firstName)
        {
            var doc = new PdfDocument();
            var page = doc.AddPage();
            var fields = new PdfArray(Enumerable.Range(0, count).Select(i => (PdfObject)new PdfRef(new PdfDictionary
            {
                ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["P"] = page.Ref, ["F"] = new PdfNumber(4), ["FT"] = new PdfName("Tx"),
                ["Rect"] = new PdfArray(50, 700 - i % 30 * 22, 250, 720 - i % 30 * 22), ["T"] = Text(i == 0 ? firstName : "f" + i),
            })));
            page.Dictionary["Annots"] = new PdfArray(fields.Items);
            var font = new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica"), ["Encoding"] = new PdfName("WinAnsiEncoding") };
            doc.Catalog["AcroForm"] = new PdfRef(new PdfDictionary { ["Fields"] = fields, ["DA"] = Operators(da), ["DR"] = new PdfDictionary { ["Font"] = new PdfDictionary { ["Helv"] = new PdfRef(font) } } });
            return PdfDocument.Open(doc.ToArray());
        }
        static (double Seconds, long Bytes) Cost(Action work)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            double started = ThreadCpu.Seconds(); // the processor time of this thread: a busy machine does not lengthen it
            work();
            return (ThreadCpu.Seconds() - started, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        var hostile = Fields(300, "/" + new string('F', 1 << 20) + " 10 Tf 0 g", new string('N', 5000));
        string message = "";
        var refusal = Cost(() =>
        {
            foreach (var field in hostile.Form!.Fields) field.SetValue("Ada");
            message = Assert.Throws<PdfNotSupportedException>(() => hostile.Form.Flatten()).Message;
        });
        // The font is not in the form's resources, and the built-in font that would stand in for it is not drawn by such a /DA.
        string font = "its default appearance (/DA) is longer than 1,000 bytes. ";
        Assert.StartsWith("The form cannot be flattened, because these fields cannot be drawn as they are. '" + new string('N', 60) + "...': " + font + "'f1': " + font, message);
        Assert.EndsWith("'f9': " + font + "And 290 more. To keep these fields, do not call Flatten, or change what stands in the way. Nothing has been changed.", message);
        True(message.Length < 1500, "the message has " + message.Length + " characters");
        string took = $"300 fields with a font name of a megabyte took {refusal.Seconds:0.0} s and {refusal.Bytes >> 20} MB";
        True(refusal.Bytes < 64 << 20, took);

        // Two thousand fields that share a font: it is read once, so that setting them takes about 9 kilobytes a field, not 36.
        var many = Fields(2000, "/Helv 10 Tf 0 g", "f0");
        var filled = Cost(() => { foreach (var field in many.Form!.Fields) field.SetValue("Ada"); });
        took = $"setting 2,000 fields took {filled.Seconds:0.0} s and {filled.Bytes >> 10} KB";
        True(filled.Bytes < 2000 * 16 << 10, took);
        Equal(2000, Drawn(Flattened(many)).Count(content => content.Contains("(Ada) Tj")), "fields drawn:");
        InTime(refusal.Seconds < 5, $"300 fields with a font name of a megabyte took {refusal.Seconds:0.0} s");
        InTime(filled.Seconds < 5, took);
    }

    /// <summary>A password is never drawn, by SetValue or by Flatten: its field shows its background and its border.</summary>
    [Fact]
    public static void APasswordIsNeverDrawn()
    {
        var password = ("name", "Ff", (PdfObject)new PdfNumber(1 << 13));
        var colours = new PdfDictionary { ["BG"] = new PdfArray(1, 1, 0.8), ["BC"] = new PdfArray(0, 0, 1), ["R"] = new PdfNumber(90) };
        foreach (bool again in new[] { false, true })
        {
            // Nothing is drawn in the font, so a font that could not be used does not stand in the way.
            var doc = ChoiceForm(password, ("name", "MK", colours), ("name", "DA", Operators("/Gone 10 Tf 0 g")), ("/form", "NeedAppearances", PdfBool.Of(again)));
            doc.Form!["name"].SetValue("Secret");
            string set = Encoding.Latin1.GetString(((PdfStream)doc.Form["name"].Dictionary.GetDict("AP")!.Get("N")!).Decode());
            Equal("1 1 0.8 rg 0 0 200 20 re f 0 0 1 RG 1 w 0.5 0.5 199 19 re S ", set, "SetValue draws the background and the border, and nothing else:");
            Equal(set, Drawn(Flattened(doc)).Single(), "and Flatten puts the same on the page:");
        }
        // A password that another program set, in a form that is refused for another field.
        var other = ChoiceForm(password, ("name", "V", Text("Secret")), ("city", "V", Text("سلام")));
        string message =Assert.Throws<PdfNotSupportedException>(() => other.Form!.Flatten()).Message;
        True(message.Contains("'city'") && !message.Contains("'name'") && !message.Contains("Secret"), message);
    }

    /// <summary>
    /// A field keeps the drawing it came with unless its value is set here, whatever the file says of the age of its
    /// drawings (/NeedAppearances): in the same session, after the file is saved and opened again, and after its pages
    /// are imported or merged into another file. NUXPDF-62 found fields drawn again that nobody had set, and they lost
    /// what their makers had done: a note that was drawn small was cut off, lines fell out of their field, an amount
    /// lost its format, and a field with one box for each character made flattening refuse.
    /// </summary>
    [Fact]
    public static void AFieldKeepsTheDrawingItCameWithUnlessItsValueIsSetHere()
    {
        static PdfObject By(string maker) => new PdfDictionary { ["N"] = new PdfRef(Elsewhere(maker)) };
        const string note = "This note was drawn small by the program that filled it in END";
        PdfObject text = new PdfName("Tx");
        // A drop-down, and four text fields as their maker drew them: five lines, an amount with a format, one box
        // for each character, and a long note in a field that leaves the size of its text open.
        (string, string, PdfObject)[] made = [("country", "V", Text("XNL")), ("country", "AP", By("OLD")),
            ("city", "FT", text), ("city", "Ff", new PdfNumber(1 << 12)), ("city", "V", Text("one\ntwo\nthree\nfour\nfive")), ("city", "AP", By("five lines")),
            ("size", "FT", text), ("size", "V", Text("1234.5")), ("size", "AP", By("USD 1,234.50")),
            ("toppings", "FT", text), ("toppings", "Ff", new PdfNumber(1 << 24)), ("toppings", "V", Text("12345")), ("toppings", "AP", By("boxes")),
            ("name", "DA", PdfNull.Instance), ("name", "V", Text(note)), ("name", "RV", Text("<p>old</p>")), ("name", "AP", By("note"))];
        // What each field shows, in the order of the fields.
        static string Shown(PdfDocument doc) => string.Join(" | ", Drawn(Flattened(doc)).Select(content =>
            (content.StartsWith("0.9 g 0 0 200 20 re f ", StringComparison.Ordinal) ? "grey " : "") + string.Join(',', Regex.Matches(content, @"\((.*?)\) Tj").Select(shown => shown.Groups[1].Value))));
        static bool AsksViewers(PdfDocument doc) => doc.Catalog.GetDict("AcroForm")!.Get("NeedAppearances") is PdfBool { Value: true };
        const string untouched = " | five lines | USD 1,234.50 | boxes | note";
        Equal("OLD" + untouched, Shown(ChoiceForm(made)), "nobody set a value:");
        // Also a value that another program changed without drawing it: only SetValue has it drawn.
        Equal("OLD" + untouched, Shown(ChoiceForm([.. made, ("/form", "NeedAppearances", PdfBool.True)])), "the file says its drawings are out of date:");

        // Only the drop-down is set, and the form says that its drawings are out of date, as after a value that was left to the viewer.
        PdfDocument Set()
        {
            var doc = ChoiceForm(made);
            doc.Form!["country"].SetValue("XFR");
            True(!AsksViewers(doc), "the drop-down is drawn, and viewers are not asked to draw the fields");
            doc.Catalog.GetDict("AcroForm")!["NeedAppearances"] = PdfBool.True;
            return doc;
        }
        Equal("France" + untouched, Shown(Set()), "in the same session:");
        Equal("France" + untouched, Shown(PdfDocument.Open(Set().ToArray())), "saved and opened again:");
        Equal("France" + untouched, Shown(PdfDocument.Merge(Set(), ChoiceForm())), "merged:");
        // What the form says to viewers goes along with its pages, and is not made up for a form that does not say it.
        PdfDocument imported = new(), plain = new();
        imported.ImportPages(Set());
        plain.ImportPages(ChoiceForm(made));
        True(AsksViewers(imported) && !AsksViewers(plain), "import takes along that viewers are to draw the fields, and only then");
        Equal("France" + untouched, Shown(imported), "imported:");

        // A field that is set here is drawn from its value as it is: the amount without the format of its maker, and
        // the note so small that all of it is inside the field. The styled text of the old value goes.
        var set = ChoiceForm(made);
        set.Form!["size"].SetValue("1234.5");
        set.Form["name"].SetValue(set.Form["name"].Value!);
        True(!set.Form["name"].Dictionary.ContainsKey("RV"), "SetValue takes away the rich text of the old value");
        Equal("OLD | five lines | 1234.5 | boxes | " + note, Shown(set), "set here:");

        // A field that is emptied here shows its background and no text, also once the file was saved and opened again.
        foreach (bool reopened in new[] { false, true })
        {
            var emptied = ChoiceForm([.. made, ("country", "MK", new PdfDictionary { ["BG"] = new PdfArray(0.9) })]);
            emptied.Form!["country"].SetValue("");
            Equal("grey " + untouched, Shown(reopened ? PdfDocument.Open(emptied.ToArray()) : emptied), "emptied, reopened " + reopened + ":");
        }
    }

    [Fact]
    public static void EachWidgetOfAFieldIsDrawnWithItsOwnBackgroundAndBorder()
    {
        static PdfObject Widget(double x, PdfArray background) => new PdfRef(new PdfDictionary
        {
            ["Subtype"] = new PdfName("Widget"), ["Rect"] = new PdfArray(x, 700, x + 90, 720), ["MK"] = new PdfDictionary { ["BG"] = background, ["BC"] = new PdfArray(0, 0, 1) },
        });
        foreach (bool set in new[] { true, false })
        {
            // Set here, or by another program that drew nothing.
            var doc = ChoiceForm(("name", "Kids", new PdfArray(new[] { Widget(300, new PdfArray(0.9)), Widget(400, new PdfArray(0, 0, 0.1, 0)) })), ("name", "V", Text(set ? "" : "Twice")));
            if (set) doc.Form!["name"].SetValue("Twice");
            var drawn = Drawn(Flattened(doc));
            Equal(2, drawn.Count, "both widgets are drawn, set here: " + set);
            True(drawn[0].StartsWith("0.9 g 0 0 90 20 re f 0 0 1 RG 1 w 0.5 0.5 89 19 re S /Tx BMC q 1 1 88 18 re W n BT /Helv 10 Tf 0 g 1 0 0 1 2 7.2 Tm (Twice) Tj ET Q EMC", StringComparison.Ordinal), drawn[0]);
            True(drawn[1].StartsWith("0 0 0.1 0 k 0 0 90 20 re f ", StringComparison.Ordinal) && drawn[1].Contains("(Twice) Tj"), drawn[1]);
        }
    }

    /// <summary>A form of one text field, written by hand: its rectangle, default appearance and other entries.</summary>
    private static byte[] OneTextField(string rect, string da, string more = "") => RawPdf.Build("/Root 1 0 R",
        "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R] /DR <</Font <</Helv 5 0 R>>>>>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <<>> /Annots [4 0 R]>>",
        $"<</Type /Annot /Subtype /Widget /FT /Tx /T (f) /F 4 /Rect {rect} /DA ({da}) /P 3 0 R {more}>>",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>");

    [Theory]
    [InlineData("[-2000000000 0 2000000000 20]", "/Helv 12 Tf 0 g", "", true)]
    [InlineData("[0 0 100 99999999999]", "/Helv 12 Tf 0 g", "", true)]
    // A password field draws no text, only its size: corners within the limit, a width or a height beyond it.
    [InlineData("[-2000000000 0 2000000000 20]", "/Helv 12 Tf 0 g", "/Ff 8192", true)]
    [InlineData("[0 -2000000000 100 2000000000]", "/Helv 12 Tf 0 g", "/Ff 8192", true)]
    // A size within the limit, and a line of a field of several lines that is placed beyond it.
    [InlineData("[0 0 100 20]", "/Helv 2000000000 Tf 0 g", "/Ff 4096", true)]
    [InlineData("[0 0 100 20]", "/Helv 99999999999 Tf 0 g", "", false)]
    [InlineData("[0 0 100 20]", "/Helv 1e300 Tf 0 g", "", false)]
    [InlineData("[0 0 100 20]", "/Helv NaN Tf 0 g", "", false)]
    [InlineData("[0 0 100 20]", "/Helv Infinity Tf 0 g", "", false)]
    [InlineData("[0 0 100 20]", "/Helv 12 Tf 1e30 g", "", false)]
    [InlineData("[0 0 100 20]", "/Helv 12 Tf 99999999999 g", "", false)]
    // Numbers with an exponent are no numbers of page content, small as they are.
    [InlineData("[0 0 100 20]", "/Helv 1e1 Tf 0 g", "", false)]
    [InlineData("[0 0 100 20]", "/Helv 12 Tf 5e-1 g", "", false)]
    [InlineData("[0 0 100 20]", "/Helv 12 Tf 0 g", "/MK <</BG [99999999999]>>", true)]
    [InlineData("[0 0 100 20]", "/Helv 12 Tf 0 g", "/MK <</BC [0 99999999999 0]>> /Ff 8192", true)]
    public static void AFieldWhoseAppearanceWouldHoldANumberBeyondTheLimitIsLeftToTheViewer(string rect, string da, string more, bool drawnBeyond)
    {
        // Control: the same field with ordinary numbers gets an appearance.
        var ordinary = PdfDocument.Open(OneTextField("[0 0 100 20]", "/Helv 12 Tf 0 g", more.Contains("BG") ? "/MK <</BG [0.5]>>" : ""));
        ordinary.Form!["f"].SetValue("Shown");
        True(ordinary.Form["f"].Dictionary.GetDict("AP")?.Get("N") is PdfStream, "control: an ordinary field is drawn");

        var doc = PdfDocument.Open(OneTextField(rect, da, more));
        doc.Form!["f"].SetValue("Shown");
        var widget = doc.Form["f"].Dictionary;
        True(widget.Get("AP") is null, "no appearance is written");
        True(doc.Catalog.GetDict("AcroForm")!.Get("NeedAppearances") is PdfBool { Value: true }, "the field is left to the viewer");
        Equal("Shown", PdfDocument.Open(doc.ToArray()).Form!["f"].Value, "the value is kept:");
        // A default appearance with such a number is not one that NuxPdf reads, which it says.
        Assert.Contains(drawnBeyond ? "'f': its appearance would hold a number beyond 2147483647 either way, or one that is not a number" : "'f': its default appearance (/DA) is not one font, a size and a colour",
            Assert.Throws<PdfNotSupportedException>(() => doc.Form.Flatten()).Message);
    }
}

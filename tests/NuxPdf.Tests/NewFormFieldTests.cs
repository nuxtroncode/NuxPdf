using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-189: form fields that a document is made with. What each kind is in the file, as <see cref="PdfForm"/> reads it back,
/// and what a program is refused.
/// </summary>
public static class NewFormFieldTests
{
    /// <summary>A document with these blocks in one section, saved and read again.</summary>
    internal static PdfDocument Made(Action<Section> build, bool tagged = false)
    {
        var doc = new Document { Title = "Form", Language = "en", Tagged = tagged };
        build(doc.AddSection());
        var pdf = RoundTrip(doc.Render());
        True(doc.Warnings.Count == 0, "no warning: " + string.Join("; ", doc.Warnings));
        return pdf;
    }

    /// <summary>The places of a field on the pages, as rectangles from the bottom left.</summary>
    internal static List<(int Page, double X, double Y, double Width, double Height)> Places(PdfDocument pdf, string name)
    {
        var found = new List<(int, double, double, double, double)>();
        for (int i = 0; i < pdf.Pages.Count; i++)
            foreach (var widget in WidgetsOn(pdf.Pages[i]))
                if (NameOf(widget) == name && widget.GetArray("Rect") is { } r) found.Add((i + 1, r.Number(0), r.Number(1), r.Number(2) - r.Number(0), r.Number(3) - r.Number(1)));
        return found;
    }

    internal static IEnumerable<PdfDictionary> WidgetsOn(PdfPage page) =>
        (page.Dictionary.GetArray("Annots")?.Items ?? []).Select(item => (PdfDictionary)item.Resolve()).Where(annotation => annotation.GetName("Subtype") == "Widget");

    internal static string NameOf(PdfDictionary field)
    {
        var parts = new List<string>();
        for (PdfDictionary? at = field; at is not null; at = at.GetDict("Parent")) if (at.GetText("T") is { } part) parts.Insert(0, part);
        return string.Join('.', parts);
    }

    /// <summary>What a widget draws in a state, or the one drawing it has.</summary>
    internal static string Drawing(PdfDictionary widget, string? state = null)
    {
        var normal = widget.GetDict("AP")!.Get("N")!;
        return Encoding.Latin1.GetString(((PdfStream)(state is null ? normal : ((PdfDictionary)normal).Get(state)!)).Decode());
    }

    internal static PdfFormField Field(PdfDocument pdf, string name) => pdf.Form[name];

    // ---- what each kind is ------------------------------------------------------------------------------

    [Fact]
    public static void EachKindIsReadBackAsItWasDescribed()
    {
        var pdf = Made(section =>
        {
            section.Add(new TextField("name") { Label = "Name", IsRequired = true, MaxLength = 40, Value = "Ada" });
            section.Add(new TextField("notes") { Lines = 3, IsReadOnly = true, Value = "One\nTwo" });
            section.Add(new CheckBox("news") { IsChecked = true });
            section.Add(new CheckBox("rules") { Label = "The rules" });
            section.Add(new RadioButton("kind", "single") { Label = "Single" });
            section.Add(new RadioButton("kind", "family member") { Label = "Family", IsChecked = true });
            section.Add(new DropDown("country", ["France", "Ireland"]) { Value = "Ireland", IsRequired = true });
        });
        Equal("name, notes, news, rules, kind, country", string.Join(", ", pdf.Form.Fields.Select(field => field.Name)));
        Equal((PdfFieldType.Text, "Ada", 40, false), (Field(pdf, "name").Type, Field(pdf, "name").Value, Field(pdf, "name").MaxLength, Field(pdf, "name").IsReadOnly));
        Equal((PdfFieldType.Text, "One\nTwo", null, true), (Field(pdf, "notes").Type, Field(pdf, "notes").Value, Field(pdf, "notes").MaxLength, Field(pdf, "notes").IsReadOnly));
        Equal((PdfFieldType.CheckBox, true), (Field(pdf, "news").Type, Field(pdf, "news").IsChecked));
        Equal((PdfFieldType.CheckBox, false, "Off"), (Field(pdf, "rules").Type, Field(pdf, "rules").IsChecked, Field(pdf, "rules").Value));
        Equal((PdfFieldType.RadioGroup, "family member"), (Field(pdf, "kind").Type, Field(pdf, "kind").Value));
        Equal("single, family member", string.Join(", ", Field(pdf, "kind").States));
        Equal((PdfFieldType.Choice, "Ireland"), (Field(pdf, "country").Type, Field(pdf, "country").Value));
        // The flags, by the tables of ISO 32000-1: read only 1, required 2, several lines 4096, a group of radio buttons 32768 whose choice cannot be cleared by a click 16384, a drop-down 131072.
        Equal("2, 4097, 0, 0, 49152, 131074", string.Join(", ", pdf.Form.Fields.Select(field => field.Dictionary.GetInt("Ff"))));
        Equal("Name, notes, news, The rules, kind, country", string.Join(", ", pdf.Form.Fields.Select(field => field.Dictionary.GetText("TU"))));
        Equal("Single, Family", string.Join(", ", WidgetsOn(pdf.Pages[0]).Where(widget => NameOf(widget) == "kind").Select(widget => widget.GetText("TU"))));
        True(!pdf.OwnForm!.Dictionary.ContainsKey("NeedAppearances"), "viewers are not asked to draw what is drawn");
        foreach (var widget in WidgetsOn(pdf.Pages[0]))
        {
            Equal(4, widget.GetInt("F"), "a field is printed");
            True(ReferenceEquals(widget.GetDict("P"), pdf.Pages[0].Dictionary), "it names its page");
            True(widget.GetDict("AP") is not null, "it is drawn");
        }
    }

    [Fact]
    public static void EachStateOfAButtonIsDrawn()
    {
        var pdf = Made(section => { section.Add(new CheckBox("box") { IsChecked = true }); section.Add(new RadioButton("one", "a")); });
        var box = WidgetsOn(pdf.Pages[0]).First();
        var round = WidgetsOn(pdf.Pages[0]).Last();
        Equal(("Yes", "Off"), (box.GetName("AS"), round.GetName("AS")));
        True(Drawing(box, "Yes").StartsWith(Drawing(box, "Off").TrimEnd('Q')), "the tick is drawn over the empty box");
        True(Drawing(round, "a").StartsWith(Drawing(round, "Off").TrimEnd('Q')), "the dot is drawn in the empty ring");
        True(Drawing(box, "Off").Contains(" re B ") && Drawing(round, "Off").Contains(" c ") && !Drawing(round, "Off").Contains(" re "), "a box and a ring");
        // Viewers that draw the button themselves put a square border around it. Its ring is on the page too.
        True(Regex.IsMatch(ContentOf(pdf.Pages[0]), @" c h\n?\s*B"), "the ring is drawn on the page");
        Equal(0, round.GetDict("BS")!.GetInt("W"));
    }

    [Fact]
    public static void ButtonsThatLookTheSameHaveOneDrawing()
    {
        var pdf = Made(section => { for (int i = 0; i < 50; i++) section.AddCheckBox("box" + i, "Box"); });
        Equal(1, pdf.Pages.SelectMany(WidgetsOn).Select(widget => widget.GetDict("AP")!.GetDict("N")!["Yes"]!.Resolve()).Distinct(ReferenceEqualityComparer.Instance).Count());
    }

    // ---- the font ---------------------------------------------------------------------------------------

    /// <summary>The name of the font a field is typed in, and its font.</summary>
    private static (string Name, PdfDictionary Font) FontOf(PdfDocument pdf, string field)
    {
        string appearance = Encoding.Latin1.GetString(((PdfString)Field(pdf, field).Dictionary.Get("DA")!).Bytes);
        string name = Regex.Match(appearance, @"/(\S+) \S+ Tf").Groups[1].Value;
        var font = pdf.OwnForm!.Dictionary.GetDict("DR")!.GetDict("Font")!.GetDict(name)!;
        return (font.GetName("BaseFont")!, font);
    }

    [Theory]
    [InlineData("Helvetica", "Helvetica", false)]
    [InlineData("DejaVuSans.ttf", "DejaVuSans", true)]
    [InlineData("", "Arimo-Regular", true)]
    public static void PeopleTypeInTheFontOfTheField(string font, string expected, bool embedded)
    {
        var pdf = Made(section => section.Add(new TextField("name")
        {
            Value = "Zoé 5 €",
            TextStyle = { Font = font switch { "" => null, "Helvetica" => PdfFontFamily.Helvetica, _ => new PdfFontFamily(PdfFontFace.FromFile(Asset(font))) } },
        }));
        var (name, dictionary) = FontOf(pdf, "name");
        Equal(expected, name);
        Equal("WinAnsiEncoding", dictionary.GetName("Encoding"));
        Equal(embedded, dictionary.GetDict("FontDescriptor") is { } descriptor && descriptor.Get("FontFile2") is PdfStream, "embedded");
        // Drawn with the bytes of Windows-1252, as a viewer writes what is typed.
        True(Drawing(WidgetsOn(pdf.Pages[0]).Single()).Contains("(Zo\u00E9 5 \u0080) Tj") || Drawing(WidgetsOn(pdf.Pages[0]).Single()).Contains("<5A6FE920352080>"), "the value is drawn: " + Drawing(WidgetsOn(pdf.Pages[0]).Single()));
    }

    [Fact]
    public static void AFontForTypingHasEveryLetterOfWesternEurope()
    {
        var pdf = Made(section => section.AddTextField("name"));
        var (_, font) = FontOf(pdf, "name");
        var widths = font.GetArray("Widths")!;
        Equal((32, 255, 224), (font.GetInt("FirstChar"), font.GetInt("LastChar"), widths.Count));
        // 0x81, 0x8D, 0x8F, 0x90 and 0x9D stand for nothing.
        Equal("127, 129, 141, 143, 144, 157", string.Join(", ", Enumerable.Range(32, 224).Where(code => widths.Number(code - 32) == 0)));
        byte[] program = ((PdfStream)font.GetDict("FontDescriptor")!.Get("FontFile2")!).Decode();
        // The font that is in the file is one that can be read by itself, with its own table of characters.
        var face = PdfFontFace.FromBytes(program);
        var arimo = PdfFontFamily.Arimo.Regular;
        foreach (char c in "AZaz09 ÄÖÜäöüßéèñøÅ€œŽ–“”…")
            Near(new PdfFont(arimo, 100).MeasureWidth(c.ToString()), new PdfFont(face, 100).MeasureWidth(c.ToString()), "the width of " + c);
        True(pdf.ToArray().Length < 60_000, "the file stays small: " + pdf.ToArray().Length);
    }

    [Fact]
    public static void AFontThatMayNotBeEmbeddedForEditingIsReplaced()
    {
        // OS/2 fsType: 4 is to be read and printed, 8 to be edited. Of several the least strict counts. With 2, not at all, the font is refused before.
        foreach (var (type, own) in new[] { (0, true), (4, false), (8, true), (12, true), (0x100, true) })
        {
            byte[] file = File.ReadAllBytes(Asset("DejaVuSans.ttf"));
            int tables = file[4] << 8 | file[5];
            for (int i = 0; i < tables; i++)
                if (Encoding.ASCII.GetString(file, 12 + 16 * i, 4) == "OS/2")
                {
                    int at = file[12 + 16 * i + 8] << 24 | file[12 + 16 * i + 9] << 16 | file[12 + 16 * i + 10] << 8 | file[12 + 16 * i + 11];
                    (file[at + 8], file[at + 9]) = ((byte)(type >> 8), (byte)type);
                }
            var family = new PdfFontFamily(PdfFontFace.FromBytes(file));
            var pdf = Made(section => section.Add(new TextField("name") { TextStyle = { Font = family } }));
            Equal(own ? "DejaVuSans" : "Arimo-Regular", FontOf(pdf, "name").Name, $"fsType {type}");
        }
    }

    [Fact]
    public static void AFontWithOutlinesInCffIsReplaced()
    {
        string? cff = Directory.GetFiles(Path.GetDirectoryName(Asset("x"))!, "*.otf", SearchOption.AllDirectories).FirstOrDefault();
        True(cff is not null, "there is such a font among the assets");
        var family = new PdfFontFamily(PdfFontFace.FromFile(cff!));
        var pdf = Made(section => section.Add(new TextField("name") { TextStyle = { Font = family, Bold = true } }));
        Equal("Arimo-Bold", FontOf(pdf, "name").Name);
    }

    [Fact]
    public static void OneFontServesAllFieldsAndNoneIsThereWithoutTextFields()
    {
        var many = Made(section => { for (int i = 0; i < 20; i++) section.AddTextField("f" + i); });
        Equal(1, many.OwnForm!.Dictionary.GetDict("DR")!.GetDict("Font")!.Entries.Count);
        var boxes = Made(section => section.AddCheckBox("box"));
        Equal("ZaDb", string.Join(", ", boxes.OwnForm!.Dictionary.GetDict("DR")!.GetDict("Font")!.Entries.Keys));
    }

    // ---- the empty entry of a drop-down -----------------------------------------------------------------

    [Theory]
    [InlineData(false, "a|b", "|a|b")]       // one that is not required can be emptied again
    [InlineData(true, "a|b", "a|b")]
    [InlineData(false, "a||b", "a||b")]      // the program's own empty text stays where it is, and gets no second one
    [InlineData(true, "a||b", "a||b")]
    [InlineData(false, "", "")]              // Split gives one empty text
    public static void ADropDownThatIsNotRequiredHasAnEmptyEntry(bool required, string options, string inFile)
    {
        var field = new DropDown("d", options.Split('|')) { IsRequired = required };
        var pdf = Made(section => section.Add(field));
        Equal(options, string.Join("|", field.Options), "what the program gave stays");
        Equal(inFile, string.Join("|", Field(pdf, "d").Options));
        Equal("", Field(pdf, "d").Value);
    }

    [Fact]
    public static void AnOptionThatWasEmptyGoesWhenTheFieldBecomesRequired()
    {
        var pdf = new PdfDocument();
        var field = new DropDown("d", ["a", "b"]);
        pdf.AddPage().AddField(new PdfRect(20, 20, 90, 18), field);
        Equal("|a|b", string.Join("|", pdf.Form["d"].Options));
        field.IsRequired = true;
        pdf.AddPage().AddField(new PdfRect(20, 20, 90, 18), field);
        Equal("a|b", string.Join("|", pdf.Form["d"].Options));
        Equal("a|b", string.Join("|", Field(RoundTrip(pdf), "d").Options));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, "")]
    [InlineData(true, null)]
    [InlineData(true, "")]
    public static void ADropDownCanStartWithNothing(bool required, string? value)
    {
        var field = new DropDown("d", ["a", "b"]) { IsRequired = required, Value = value };
        Equal("", field.Value);
        var pdf = Made(section => section.Add(field));
        Equal("", Field(pdf, "d").Value);
        True(!Drawing(WidgetsOn(pdf.Pages[0]).Single()).Contains("Tj"), "it shows no text");
    }

    [Fact]
    public static void AChoiceIsMadeAndTakenBackAlsoAfterSavingAgain()
    {
        var pdf = Made(section => section.Add(new DropDown("d", ["Oslo", "Rome"]) { Value = "Rome" }));
        for (int round = 0; round < 2; round++)
        {
            foreach (string value in new[] { "Oslo", "", "Rome", "" })
            {
                Field(pdf, "d").SetValue(value);
                pdf = RoundTrip(pdf);
                Equal(value, Field(pdf, "d").Value);
                Equal("|Oslo|Rome", string.Join("|", Field(pdf, "d").Options));
                string drawing = Drawing(WidgetsOn(pdf.Pages[0]).Single());
                Equal(value.Length > 0, drawing.Contains("Tj") || drawing.Contains("TJ"), "a text is drawn");
                True(drawing.Contains(" cm /DropDownArrow Do Q "), "the arrow is drawn: " + drawing);
                Equal(0, pdf.Warnings.Count, "warnings");
            }
        }
        pdf.Form.Flatten();
        pdf = RoundTrip(pdf);
        True(pdf.Form.Fields.Count == 0 && !pdf.Pages[0].ExtractsText(), "an empty one leaves no text");
    }

    private static bool ExtractsText(this PdfPage page) => ContentOf(page).Contains("Tj");

    [Theory]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(18.5)]
    [InlineData(40)]
    [InlineData(120)]
    public static void TheArrowIsWhereAViewerDrawsAButton(double height)
    {
        var pdf = new PdfDocument();
        pdf.AddPage().AddField(new PdfRect(100, 100, 150, height), new DropDown("d", ["a"]));
        var widget = WidgetsOn(RoundTrip(pdf).Pages[0]).Single();
        string drawing = Drawing(widget);
        var place = Regex.Match(drawing, @"q (\S+) 0 0 (\S+) (\S+) (\S+) cm /DropDownArrow Do Q");
        True(place.Success, drawing);
        var arrow = (PdfStream)((PdfStream)widget.GetDict("AP")!.Get("N")!).Dictionary.GetDict("Resources")!.GetDict("XObject")!.Get("DropDownArrow")!;
        Equal("0.4627 0.5059 0.5608 rg 0 2.8 m 4.4 2.8 l 2.2 0 l f", Encoding.Latin1.GetString(arrow.Decode()), "the arrow, in the color of the border");
        double Of(int group) => double.Parse(place.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
        // From the left to the right, and from the top to the bottom.
        double Number(int side) => side switch { 1 => Of(3), 3 => Of(3) + 4.4 * Of(1), 2 => Of(4) + 2.8 * Of(2), _ => Of(4) };
        // The button of Adobe Reader was seen 8.9 points wide, up to the border of 1 point.
        True(Number(1) >= 150 - 1 - 6 && Number(3) <= 150 - 1 - 0.4, $"from {Number(1)} to {Number(3)}");
        Near(height / 2, (Number(2) + Number(4)) / 2, "in the middle");
        True(Number(2) - Number(4) < height / 2, "with room above and beneath");
        True(!ContentOf(pdf.Pages[0]).Contains(" l h") && !ContentOf(pdf.Pages[0]).Contains(" l f"), "none is on the page, where it would show beside the arrow of a viewer");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public static void ALongChoiceEndsBeforeTheArrow(int rotation)
    {
        // In Arimo at 10 points "Ireland WWWi" is as wide as the field, and would lie under the arrow.
        var pdf = new PdfDocument();
        var page = pdf.AddPage();
        page.Rotation = rotation;
        string[] options = ["Ireland", "Ireland WWWi", "Ireland WWWWWW"];
        for (int i = 0; i < 3; i++) page.AddField(new PdfRect(100, 100 + 30 * i, 72, 18.5), new DropDown("d" + i, options) { Value = options[i] });
        Equal("d1, d2", string.Join(", ", pdf.Warnings.Where(warning => warning.Kind == PdfWarningKind.FieldValueCut).Select(warning => Regex.Match(warning.Message, "'(.*?)'").Groups[1].Value)));
        foreach (var widget in WidgetsOn(page))
        {
            string drawing = Drawing(widget);
            double Number(string pattern) => double.Parse(Regex.Match(drawing, pattern).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            double clipped = 1 + Number(@"q 1 1 (\S+) \S+ re W n"), arrow = Number(@" (\S+) \S+ cm /DropDownArrow Do");
            True(clipped <= arrow && clipped > arrow - 2, $"the text is cut at {clipped}, and the arrow starts at {arrow}");
        }
        // One without room for an arrow and a letter is cut at its edge.
        page.AddField(new PdfRect(100, 300, 8, 18.5), new DropDown("narrow", options) { Value = options[0] });
        True(pdf.Warnings.Any(warning => warning.Message.Contains("'narrow'")), "a very narrow one is reported");
    }

    [Theory]
    [InlineData(1, "Oslo", 100)]
    [InlineData(2, "Oslo", 100)]
    [InlineData(1, "Ireland and Wales", 94)] // in the middle of the field it would reach under the arrow
    [InlineData(2, "Ireland and Wales", 100)]
    [InlineData(2, "\u05D0\u05D1\u05D2\u05D3", 100)]
    public static void AChoiceInTheMiddleOrAtTheRightEndsBeforeTheArrow(int quadding, string value, double width)
    {
        var pdf = new PdfDocument();
        pdf.AddPage().AddField(new PdfRect(100, 100, width, 18.5), new DropDown("d", [value]));
        pdf = RoundTrip(pdf);
        WidgetsOn(pdf.Pages[0]).Single()["Q"] = new PdfNumber(quadding);
        Field(pdf, "d").SetValue(value);
        string drawing = Drawing(WidgetsOn(pdf.Pages[0]).Single());
        double Number(string pattern) => double.Parse(Regex.Match(drawing, pattern).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        double start = Number(@"1 0 0 1 (\S+) \S+ Tm"), wide = new PdfFont(PdfFontFamily.Arimo.Regular, 10).MeasureWidth(value), arrow = Number(@" (\S+) \S+ cm /DropDownArrow Do");
        True(start >= 2 && start + wide <= arrow - 1.9, $"from {start} to {start + wide}, and the arrow starts at {arrow}");
        // Where it has room, it stands in the middle of the field, or right before the arrow.
        if (quadding == 2) True(start + wide > arrow - 4, $"it ends at {start + wide}, far from the arrow at {arrow}");
        else if (value.Length < 9) True(Math.Abs(start + wide / 2 - width / 2) < 0.1, $"its middle is at {start + wide / 2}");
        Equal(0, pdf.Warnings.Count, "nothing is cut");
    }

    [Fact]
    public static void ANameThatIsBlankAndAListWithoutOptionsAreRefused()
    {
        string blank = Assert.Throws<ArgumentException>(() => new TextField(" ")).Message;
        True(blank.Contains("is blank") && !blank.Contains("has a dot"), blank);
        True(Assert.Throws<ArgumentException>(() => new TextField("a. ")).Message.Contains("has a dot with nothing"), "a dot");
        // The options can be added after the field was made, so it is asked when the document is.
        var field = new DropDown("d", []);
        var doc = new Document();
        doc.AddSection().Add(field);
        string none = Assert.Throws<InvalidOperationException>(() => doc.Render()).Message;
        True(none.Contains("\"d\" has no Options"), none);
        field.Options.Add("x");
        Equal("|x", string.Join("|", doc.Render().Form["d"].Options));
    }

    [Theory]
    [InlineData("/Tx", "", "2.2 1 l")]
    [InlineData("/Ch", "/Ff 131072 /Opt [(set)]", "2.2 1 l")]
    [InlineData("/Tx", "", "2.2 0 l")] // that of NuxPdf, where no drop-down is
    public static void WhatAnotherProgramCallsAnArrowIsNone(string type, string more, string last)
    {
        // A drawing of its own under the name, here a tick, in a field that NuxPdf did not make.
        const string Content = "q 1 0 0 1 150 2 cm /DropDownArrow Do Q /Tx BMC EMC";
        string tick = $"0 0 1 rg 0 2.8 m 4.4 2.8 l {last} f";
        byte[] file = RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R] /DR <</Font <</F 7 0 R>>>> /DA (/F 10 Tf 0 g)>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources <<>> /Annots [4 0 R]>>",
            $"<</Type /Annot /Subtype /Widget /FT {type} {more} /T (f) /V (old) /F 4 /Rect [20 100 220 120] /P 3 0 R /AP <</N 5 0 R>>>>",
            $"<</Type /XObject /Subtype /Form /BBox [0 0 200 20] /Resources <</XObject <</DropDownArrow 6 0 R>>>> /Length {Content.Length}>>\nstream\n{Content}\nendstream",
            $"<</Type /XObject /Subtype /Form /BBox [0 0 4.4 2.8] /Length {tick.Length}>>\nstream\n{tick}\nendstream",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>");
        var pdf = PdfDocument.Open(file);
        pdf.Form["f"].SetValue("set");
        string drawing = Drawing(WidgetsOn(pdf.Pages[0]).Single());
        True(!drawing.Contains("DropDownArrow") && drawing.Contains("q 1 1 198 18 re W n"), drawing);
        pdf = PdfDocument.Open(file);
        pdf.Form.Flatten();
        var drawn = (PdfStream)pdf.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
        Equal(Content, Encoding.Latin1.GetString(drawn.Decode()));
    }

    [Fact]
    public static void AFlattenedDropDownHasNoArrow()
    {
        var pdf = Made(section =>
        {
            foreach (string value in new[] { "", "Oslo" }) section.Add(new DropDown("d" + value, ["Oslo", "Rome"]) { Value = value });
        });
        pdf.Form.Flatten();
        pdf = RoundTrip(pdf);
        var drawn = pdf.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(item => (PdfStream)item.Resolve()).ToList();
        Equal(2, drawn.Count);
        foreach (var one in drawn) True(!Encoding.Latin1.GetString(one.Decode()).Contains("Arrow") && one.Dictionary.GetDict("Resources")?.ContainsKey("XObject") != true, "no arrow");
        True(drawn.Exists(one => Encoding.Latin1.GetString(one.Decode()).Contains("(Oslo) Tj")), "the text is there");
        True(drawn.TrueForAll(one => Encoding.Latin1.GetString(one.Decode()).Contains(" re S ")), "and the borders");
    }

    [Fact]
    public static void TheArrowIsBackAfterAValueThatCannotBeDrawn()
    {
        var pdf = Made(section => section.AddDropDown("d", ["Oslo", "\u65e5\u672c"]));
        pdf.Form["d"].SetValue("\u65e5\u672c");
        True(!WidgetsOn(pdf.Pages[0]).Single().ContainsKey("AP"), "no drawing");
        pdf.Form["d"].SetValue("Oslo");
        True(Drawing(WidgetsOn(pdf.Pages[0]).Single()).Contains("/DropDownArrow Do"), "the arrow is there again");
        // A value that flattening draws itself has none.
        pdf.Form["d"].SetValue("\u65e5\u672c");
        pdf.Form["d"].Dictionary.SetText("V", "Oslo");
        pdf.Form.Flatten();
        var drawn = (PdfStream)pdf.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Single().Resolve();
        string content = Encoding.Latin1.GetString(drawn.Decode());
        True(content.Contains(" Tj") && !content.Contains("Arrow"), content);
    }

    [Fact]
    public static void NoWidgetHasAKeyOfNuxPdfsOwn()
    {
        var pdf = Made(section => { section.AddDropDown("d", ["a"]); section.AddTextField("t"); section.AddCheckBox("c"); section.AddRadioButton("r", "x"); });
        foreach (var widget in WidgetsOn(pdf.Pages[0])) Equal("", string.Join(", ", widget.Entries.Keys.Where(key => key.StartsWith("XX"))));
    }

    [Fact]
    public static void AButtonHasTheFontOfItsMark()
    {
        // A viewer that draws the fields anew takes the mark from there.
        var pdf = Made(section => { section.AddCheckBox("c"); section.AddRadioButton("r", "x"); });
        foreach (var widget in WidgetsOn(pdf.Pages[0])) Equal("/ZaDb 0 Tf 0.1 0.1 0.1 rg", widget.GetText("DA"));
        Equal("ZapfDingbats", pdf.OwnForm!.Dictionary.GetDict("DR")!.GetDict("Font")!.GetDict("ZaDb")!.GetName("BaseFont"));
    }

    [Fact]
    public static void ANameOfManyPartsIsRefused()
    {
        string Name(int parts) => string.Join('.', Enumerable.Repeat("k", parts));
        var pdf = Made(section => section.AddTextField(Name(32)).Value = "kept");
        Equal("kept", Field(pdf, Name(32)).Value);
        string message = Assert.Throws<ArgumentException>(() => new TextField(Name(33))).Message;
        True(message.Contains("has 33 parts") && message.Contains("32 at most"), message);
    }

    [Fact]
    public static void AButtonThatIsChosenAtTheStartGoesByTheValueOfNow()
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage();
        void Add(string value) => page.AddField(new PdfRect(20, 20, 9, 9), new RadioButton("r", value) { IsChecked = true });
        Add("a");
        Assert.Throws<InvalidOperationException>(() => Add("b"));
        pdf.Form["r"].SetValue("Off");
        Add("b");
        Equal("b", pdf.Form["r"].Value);
        Assert.Throws<InvalidOperationException>(() => Add("c"));
        Equal("a: Off, b: b", string.Join(", ", WidgetsOn(page).Select(widget => widget.GetText("TU") + ": " + widget.GetName("AS"))));
        // One object in a further place does not take back what the program has set.
        var text = new TextField("t") { Value = "start" };
        page.AddField(new PdfRect(20, 50, 90, 18), text);
        foreach (string set in new[] { "set", "" })
        {
            pdf.Form["t"].SetValue(set);
            page.AddField(new PdfRect(20, 80, 90, 18), text);
            Equal(set, pdf.Form["t"].Value);
        }
    }

    // ---- names and groups -------------------------------------------------------------------------------

    [Fact]
    public static void ADotMakesAGroup()
    {
        var pdf = Made(section =>
        {
            foreach (string name in new[] { "address.city", "name", "address.home.street", "address.zip", "address.home.no" }) section.AddTextField(name);
        });
        Equal("address.city, address.home.street, address.home.no, address.zip, name", string.Join(", ", pdf.Form.Fields.Select(field => field.Name)));
        var top = pdf.OwnForm!.Dictionary.GetArray("Fields")!.Items.Select(item => (PdfDictionary)item.Resolve()).ToList();
        Equal("address, name", string.Join(", ", top.Select(field => field.GetText("T"))));
        Equal(3, top[0].GetArray("Kids")!.Count);
    }

    [Theory]
    [InlineData("Größe (m²) / „Wahl“")]
    [InlineData("名前")]
    [InlineData("a b\tc")]
    [InlineData("#41 <x> [y] %z \\ (")]
    [InlineData("😀")]
    public static void OddNamesAreReadBack(string name)
    {
        var pdf = Made(section =>
        {
            section.AddTextField(name).Value = "x";
            section.AddRadioButton("r", name).IsChecked = true;
            section.AddRadioButton("r", "other");
        });
        Equal("x", Field(pdf, name).Value);
        Equal(name, Field(pdf, "r").Value);
        Field(pdf, "r").SetValue("other");
        Field(pdf, "r").SetValue(name);
        Equal(name, Field(RoundTrip(pdf), "r").Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("a.")]
    [InlineData(".a")]
    [InlineData("a..b")]
    [InlineData("a. ")]
    public static void NamesThatCannotBeFoundAreRefused(string name) => Assert.Throws<ArgumentException>("name", () => new TextField(name));

    [Fact]
    public static void NamesThatAreNoTextAreRefused()
    {
        // Half of a pair, and the character that starts the name of a language in a text of a PDF.
        foreach (string name in new[] { "a\uD800", "\uDC00", "名\u001Bja\u001B" }) Assert.Throws<ArgumentException>("name", () => new TextField(name));
    }

    [Fact]
    public static void ValuesARadioButtonCannotHaveAreRefused()
    {
        foreach (string value in new[] { "", "Off", "a\0b", "\uDC00", new string('x', 128), new string('é', 64) })
            Assert.Throws<ArgumentException>("value", () => new RadioButton("r", value));
        foreach (string value in new[] { "off", "0", new string('é', 63), "a/b (c) #20" })
        {
            var pdf = Made(section => section.Add(new RadioButton("r", value) { IsChecked = true }));
            Equal(value, Field(pdf, "r").Value);
        }
    }

    // ---- what is refused --------------------------------------------------------------------------------

    private static void Refused(string says, params Block[] blocks)
    {
        var doc = new Document();
        var section = doc.AddSection();
        foreach (var block in blocks) section.Add(block);
        string message = Assert.Throws<InvalidOperationException>(() => doc.Render()).Message;
        True(message.Contains(says), $"\"{says}\" in: {message}");
    }

    [Fact]
    public static void FieldsThatCannotBeMadeAreRefusedWithTheirName()
    {
        Refused("\"a\" starts with a value of 4 characters, and its MaxLength is 3", new TextField("a") { MaxLength = 3, Value = "abcd" });
        Refused("\"a\" starts with the value \"c\", which is none of its Options", new DropDown("a", ["b"]) { Value = "c" });
        Refused("one is a TextField and one a CheckBox", new TextField("a"), new CheckBox("a"));
        Refused("they differ in MaxLength", new TextField("a"), new TextField("a") { MaxLength = 3 });
        Refused("one has one line and one has several", new TextField("a"), new TextField("a") { Lines = 2 });
        Refused("they differ in Options", new DropDown("a", ["b"]), new DropDown("a", ["c"]));
        Refused("they start with different values, \"x\" and \"y\"", new TextField("a") { Value = "x" }, new TextField("a") { Value = "y" });
        Refused("Two radio buttons of the group \"a\" are chosen at the start, \"x\" and \"y\"", new RadioButton("a", "x") { IsChecked = true }, new RadioButton("a", "y") { IsChecked = true });
        Refused("\"a\" is the name of a group already", new TextField("a.b"), new TextField("a"));
        Refused("\"a\" is the name of a field already, so it cannot be that of a group with \"a.b\" in it", new TextField("a"), new TextField("a.b"));
        var empty = new DropDown("a", ["b"]);
        empty.Options.Add(null!);
        Refused("has an option that is null, number 2", empty);
    }

    [Fact]
    public static void WhatNoFieldCanHaveIsRefusedAtOnce()
    {
        Assert.Throws<ArgumentNullException>("name", () => new TextField(null!));
        Assert.Throws<ArgumentNullException>("value", () => new RadioButton("a", null!));
        Assert.Throws<ArgumentNullException>("options", () => new DropDown("a", null!));
        Assert.Throws<ArgumentException>("options", () => new DropDown("a", ["b", null!]));
        Assert.Throws<ArgumentNullException>("field", () => new Paragraph().AddField(null!));
        Assert.Throws<ArgumentOutOfRangeException>("width", () => new Paragraph().AddTextField("a", -1));
        foreach (double bad in new[] { double.NaN, double.PositiveInfinity, -1, 3e9 }) Assert.Throws<ArgumentOutOfRangeException>("value", () => new TextField("a") { Width = bad });
        Assert.Throws<ArgumentOutOfRangeException>("value", () => new TextField("a") { MaxLength = 0 });
        Assert.Throws<ArgumentOutOfRangeException>("value", () => new TextField("a") { Lines = 0 });
        Assert.Throws<ArgumentOutOfRangeException>("value", () => new TextField("a") { Alignment = (TextAlignment)9 });
        Assert.Throws<ArgumentNullException>("TextStyle", () => new TextField("a") { TextStyle = null! });
    }

    [Fact]
    public static void ALengthIsCountedInCharacters()
    {
        // An emoji is one character of Unicode and two of .NET, and a line end is one however it is written.
        var pdf = Made(section => section.Add(new TextField("a") { MaxLength = 5, Lines = 2, Value = "ab\r\ncd" }));
        Equal("ab\r\ncd".ReplaceLineEndings("\n"), Field(pdf, "a").Value!.ReplaceLineEndings("\n"));
        Refused("starts with a value of 3 characters, and its MaxLength is 2", new TextField("a") { MaxLength = 2, Value = "a😀b" });
    }

    // ---- one name in several places ---------------------------------------------------------------------

    [Fact]
    public static void TwoObjectsWithOneNameAreOneFieldAndGiveAWarning()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddTextField("a");
        section.AddPageBreak();
        var second = section.AddTextField("a");
        second.Value = "x";
        second.IsRequired = true;
        var pdf = RoundTrip(doc.Render());
        var warning = doc.Warnings.Single();
        Equal((LayoutWarningKind.DuplicateFieldName, 2), (warning.Kind, warning.PageNumber));
        True(ReferenceEquals(second, warning.Source), "the source is the second object");
        True(warning.Message.Contains("page 2") && warning.Message.Contains("page 1"), warning.Message);
        Equal(1, pdf.Form.Fields.Count);
        Equal("x", Field(pdf, "a").Value);
        Equal(2, Field(pdf, "a").Dictionary.GetInt("Ff"));
        Equal(2, Places(pdf, "a").Count);
        foreach (var page in pdf.Pages) True(Drawing(WidgetsOn(page).Single()).Contains("(x) Tj"), "both places show the value");
    }

    [Fact]
    public static void OneObjectInSeveralPlacesIsOneFieldWithoutAWarning()
    {
        var pdf = Made(section =>
        {
            var name = new TextField("name") { Value = "Ada" };
            section.Header.Add(name);
            section.AddParagraph("One");
            section.AddPageBreak();
            section.AddParagraph("Two");
            section.Add(name);
        });
        Equal("1, 2, 2", string.Join(", ", Places(pdf, "name").Select(place => place.Page).Order()));
        Field(pdf, "name").SetValue("Grace");
        foreach (var widget in pdf.Pages.SelectMany(WidgetsOn)) True(Drawing(widget).Contains("Grace"), "every place shows what is set");
    }

    [Fact]
    public static void RadioButtonsWithTheSameValueGiveAWarning()
    {
        var doc = new Document();
        foreach (string value in new[] { "x", "y", "x" }) doc.AddSection().AddRadioButton("r", value);
        var pdf = RoundTrip(doc.Render());
        Equal(LayoutWarningKind.DuplicateFieldName, doc.Warnings.Single().Kind);
        True(doc.Warnings.Single().Message.Contains("Give each button of a group a value of its own"), doc.Warnings.Single().Message);
        string refused = Assert.Throws<InvalidOperationException>(() => pdf.Pages[0].AddField(new PdfRect(0, 0, 9, 9), new RadioButton("r", "x"))).Message;
        True(refused.Contains("already that was not made here"), refused);
        var own = new PdfDocument();
        own.AddPage().AddField(new PdfRect(0, 0, 9, 9), new RadioButton("r", "x"));
        refused = Assert.Throws<InvalidOperationException>(() => own.Pages[0].AddField(new PdfRect(0, 9, 9, 9), new RadioButton("r", "x"))).Message;
        True(refused.Contains("Give each button of a group a value of its own"), refused);
        Field(pdf, "r").SetValue("x");
        Equal("x, Off, x", string.Join(", ", pdf.Pages.SelectMany(WidgetsOn).Select(widget => widget.GetName("AS"))));
        Equal(1 << 25, Field(pdf, "r").Dictionary.GetInt("Ff") & 1 << 25, "a viewer switches them on together");
    }

    // ---- values that do not show ------------------------------------------------------------------------

    [Fact]
    public static void AStartingValueWithoutRoomIsReported()
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.AddParagraph("First");
        section.AddPageBreak();
        var field = section.Add(new TextField("a") { Width = 50, Value = "Much too long for this" });
        var pdf = doc.Render();
        var warning = doc.Warnings.Single();
        Equal((LayoutWarningKind.ContentClipped, 2), (warning.Kind, warning.PageNumber));
        True(ReferenceEquals(field, warning.Source) && warning.Message.Contains("\"a\""), warning.Message);
        Equal("Much too long for this", Field(RoundTrip(pdf), "a").Value);
        pdf.Form["a"].SetValue("Short");
        True(!pdf.Warnings.Any(one => one.Kind == PdfWarningKind.FieldValueCut), "the warning of the document goes with the value");
    }

    [Fact]
    public static void AStartingValueThatNoFontHasIsLeftToTheViewer()
    {
        var doc = new Document();
        doc.AddSection().AddTextField("a").Value = "日本";
        var pdf = doc.Render();
        Equal(LayoutWarningKind.ContentClipped, doc.Warnings.Single().Kind);
        pdf = RoundTrip(pdf);
        Equal("日本", Field(pdf, "a").Value);
        True(pdf.OwnForm!.Dictionary.Get("NeedAppearances") is PdfBool { Value: true }, "the viewer is asked to draw it");
    }

    [Theory]
    [InlineData("Łukasz Żółć")]
    [InlineData("Я Ω Ελλάδα")]
    public static void AStartingValueOutsideWesternEuropeIsDrawn(string value)
    {
        var pdf = Made(section => section.AddTextField("a").Value = value);
        Equal(value, Field(pdf, "a").Value);
        pdf.Form.Flatten();
        if (IndependentReader.Name is not null) True(IndependentReader.TextOf(TestOutput.Record(pdf.ToArray())).Contains(value), "another reader finds it");
    }
}

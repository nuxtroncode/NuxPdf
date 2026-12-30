using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A value the font of a form field cannot write (NUXPDF-141): SetValue draws it in the built-in font for that font, so
/// that every viewer shows the whole of it and none is asked to draw the fields. The forms here are written by hand,
/// with fonts named as those of real forms are.
/// </summary>
public static class NamesTheFontLacksTests
{
    // The font of the American tax forms: not in the file, with an encoding of Western Europe and no widths.
    private const string TaxForm = "/Subtype /Type1 /BaseFont /HelveticaLTStd-Bold /Encoding /WinAnsiEncoding /FontDescriptor <</Type /FontDescriptor /FontName /HelveticaLTStd-Bold /Flags 32 /FontWeight 700>>";
    private const string Helvetica = "/Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding";

    /// <summary>A form with a field "f" and a field "other", which has a drawing and is not set.</summary>
    private static byte[] Form(string field = "", string font = Helvetica, string da = "/F 10 Tf 0 0 1 rg", string rect = "20 100 280 120", string form = "") => RawPdf.Build("/Root 1 0 R", [
        $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R 6 0 R] /DR <</Font <</F 5 0 R>>>> {form}>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources <<>> /Annots [4 0 R 6 0 R]>>",
        $"<</Type /Annot /Subtype /Widget {(field.Contains("/FT", StringComparison.Ordinal) ? "" : "/FT /Tx")} /T (f) /F 4 /Rect [{rect}] {(da.Length > 0 ? $"/DA ({da})" : "")} /P 3 0 R {field}>>",
        $"<</Type /Font {font}>>",
        "<</Type /Annot /Subtype /Widget /FT /Tx /T (other) /F 4 /Rect [20 20 280 40] /DA (/F 9 Tf 0 g) /P 3 0 R>>"]);

    private static PdfDocument Set(byte[] file, params string[] values)
    {
        var doc = PdfDocument.Open(file);
        foreach (string value in values) doc.Form!["f"].SetValue(value);
        return doc;
    }

    private static PdfDictionary Acro(PdfDocument doc) => doc.Catalog.GetDict("AcroForm")!;
    private static bool AsksViewers(PdfDocument doc) => Acro(doc).Get("NeedAppearances") is PdfBool { Value: true };
    private static string? Drawn(PdfDocument doc, string name = "f") =>
        doc.Form![name].Dictionary.GetDict("AP")?.Get("N")?.Resolve() is PdfStream stream ? Encoding.Latin1.GetString(stream.Decode()) : null;
    private static string? Da(PdfDocument doc) => (doc.Form!["f"].Dictionary.Get("DA") as PdfString)?.ToText();
    private static string Fonts(PdfDocument doc) => string.Join(' ', Acro(doc).GetDict("DR")!.GetDict("Font")!.Entries.Keys);
    private static double Size(PdfDocument doc) => double.Parse(Regex.Match(Drawn(doc)!, @"/NuxF (\S+) Tf").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The face and the text of what is shown, as another program reads the file.</summary>
    private static (string Face, string Text) Shown(PdfDocument doc)
    {
        byte[] saved = TestOutput.Record(doc.ToArray());
        var again = PdfDocument.Open(saved);
        var font = again.Form!["f"].Dictionary.GetDict("AP")!.Get("N")!.Resolve() is PdfStream ap ? ap.Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict("NuxF")! : null;
        return (font?.GetName("BaseFont")?.Split('+')[^1].Replace("-Regular", "", StringComparison.Ordinal) ?? "none", TextOf(saved));
    }

    /// <summary>The text of the drawings of the fields. They are put onto the page first, where a reader of text looks for it.</summary>
    private static string TextOf(byte[] saved)
    {
        var doc = PdfDocument.Open(saved);
        if (doc.Form is { } form) form.Flatten();
        return string.Join(' ', IndependentReader.TextOf(TestOutput.Record(doc.ToArray())).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    [Theory]
    [InlineData("Łukasz Wójcik")]
    [InlineData("Zażółć Gęślą")]
    [InlineData("Γιώργος Παπαδόπουλος")]
    [InlineData("Doğan Şahin")]
    [InlineData("Юлия Щербакова")]
    public static void ANameTheFontLacksIsDrawnWholeInTheBuiltInFont(string name)
    {
        foreach (string font in new[] { Helvetica, TaxForm })
        {
            var doc = Set(Form(font: font), name);
            Equal((font == TaxForm ? "Arimo-Bold" : "Arimo", name), Shown(doc), "what is shown:");
            Assert.Contains("0 0 1 rg /NuxF 10 Tf", Drawn(doc));
            True(!AsksViewers(doc), "no viewer is asked to draw the fields");
            Equal(0, doc.Warnings.Count, "warnings:");
        }
    }

    /// <summary>What the font can write is drawn in it, as before, and the form has nothing new.</summary>
    [Fact]
    public static void WhatTheFontCanWriteStaysInIt()
    {
        var doc = Set(Form(), "José O'Brien");
        Equal("/Tx BMC q 1 1 258 18 re W n BT /F 10 Tf 0 0 1 rg 1 0 0 1 2 7.2 Tm <4A6F73E9204F27427269656E> Tj ET Q EMC", Drawn(doc));
        Equal("F", Fonts(doc), "the fonts of the form:");
        Equal("/F 10 Tf 0 0 1 rg", Da(doc));
    }

    /// <summary>
    /// The fonts real forms have for which the letters are not certain, so that "José" and "O'Brien" were left to the
    /// viewer: Helvetica without an encoding, one of Mac Roman, a subset, and a font named in the form and not there.
    /// </summary>
    [Theory]
    [InlineData("/Subtype /Type1 /BaseFont /Helvetica", "Arimo")]
    [InlineData("/Subtype /TrueType /BaseFont /Arial /Encoding <</BaseEncoding /MacRomanEncoding /Differences [65 /A 219 /Euro]>>", "Arimo")]
    [InlineData("/Subtype /TrueType /BaseFont /ABCDEF+TimesNewRomanPSMT /Encoding /WinAnsiEncoding", "Tinos")]
    [InlineData("/Subtype /Type1 /BaseFont /CourierStd-BoldOblique /Encoding /Unknown", "Cousine-BoldItalic")]
    public static void AWesternNameIsDrawnWhereTheCodesOfTheFontAreNotCertain(string font, string face)
    {
        var doc = Set(Form(font: font), "José Müller O'Brien");
        Equal((face, "José Müller O'Brien"), Shown(doc));
        True(!AsksViewers(doc), "no viewer is asked to draw the fields");
        Equal(0, doc.Warnings.Count, "warnings:");
    }

    /// <summary>
    /// Where the family is not known: SetValue takes the sans-serif font, or by the description the one with serifs or of
    /// fixed width. It does not for a font of symbols, whose letters may stand for pictures.
    /// </summary>
    [Theory]
    [InlineData("/BaseFont /Quuxly /Encoding /WinAnsiEncoding /FontDescriptor <</Flags 32>>", "Arimo")]
    [InlineData("/BaseFont /Quuxly-Bold /Encoding /WinAnsiEncoding /FontDescriptor <</Flags 34>>", "Tinos-Bold")]
    [InlineData("/BaseFont /Quuxly /Encoding /WinAnsiEncoding /FontDescriptor <</Flags 97>>", "Cousine-Italic")]
    [InlineData("/BaseFont /Quuxly /Encoding /WinAnsiEncoding /FontDescriptor <</Flags 4>>", null)]
    [InlineData("/BaseFont /ZapfDingbats", null)]
    [InlineData("/BaseFont /Wingdings-Regular /Encoding /WinAnsiEncoding /FontDescriptor <</Flags 4>>", null)]
    public static void AFontOfNoKnownFamilyHasAStandInUnlessItIsOneOfSymbols(string font, string? face)
    {
        string widths = $"/FirstChar 32 /LastChar 126 /Widths [{string.Join(' ', Enumerable.Repeat("500", 95))}]";
        var doc = Set(Form(font: "/Subtype /TrueType " + font + (font.Contains("Zapf", StringComparison.Ordinal) ? "" : " " + widths)), "Łukasz");
        if (face is not null) { Equal((face, "Łukasz"), Shown(doc)); return; }
        Equal(null, Drawn(doc), "what was drawn:");
        True(AsksViewers(doc), "the field is left to the viewer");
        Equal(PdfWarningKind.FieldNotDrawn, Assert.Single(doc.Warnings).Kind);
    }

    /// <summary>The names real forms give their fonts, by general rules for their ends.</summary>
    [Theory]
    [InlineData("HelveticaLTStd-Bold", "Arimo", true, false)]
    [InlineData("HelveticaNeueLTStd-BdCn", "Arimo", true, false)]
    [InlineData("HelveticaNeueLTStd-It", "Arimo", false, true)]
    [InlineData("HelveticaNeue-Light", "Arimo", false, false)]
    [InlineData("Helvetica-Condensed-Black", "Arimo", true, false)]
    [InlineData("ArialNarrow-BoldItalic", "Arimo", true, true)]
    [InlineData("MyriadPro-Regular", "Arimo", false, false)]
    [InlineData("MyriadPro-SemiboldIt", "Arimo", true, true)]
    [InlineData("Verdana-Bold", "Arimo", true, false)]
    [InlineData("Calibri-Light", "Arimo", false, false)]
    [InlineData("TimesLTStd-Roman", "Tinos", false, false)]
    [InlineData("TimesNewRomanPS-BoldItalicMT", "Tinos", true, true)]
    [InlineData("MinionPro-Medium", "Tinos", false, false)]
    [InlineData("Cambria", "Tinos", false, false)]
    [InlineData("CourierStd-Bold", "Cousine", true, false)]
    [InlineData("CourierNewPSMT", "Cousine", false, false)]
    public static void TheFamiliesAreKnownByTheNamesOfRealForms(string name, string family, bool bold, bool italic) =>
        Assert.Equal((family, bold, italic), PdfFormField.TextFontOf(new PdfDictionary { ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName(name) }, "F"));

    /// <summary>What ends as such names do and is of no family of text has none.</summary>
    [Theory]
    [InlineData("Code39Std")]
    [InlineData("WingdingsPro")]
    [InlineData("ITCZapfDingbatsStd-Medium")]
    [InlineData("SymbolStd")]
    [InlineData("LTStd-Bold")]
    [InlineData("55")]
    public static void AFontOfSymbolsHasNoFamilyByItsEnding(string name) =>
        Assert.Null(PdfFormField.TextFontOf(new PdfDictionary { ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName(name) }, "F"));

    /// <summary>
    /// A viewer that draws the field anew goes by its default appearance: that names the built-in font, which the form
    /// has, with the letters a person may type. The one of before is kept and comes back with a value of plain letters.
    /// </summary>
    [Fact]
    public static void TheDefaultAppearanceNamesTheFontUntilTheFieldIsSetToPlainLetters()
    {
        foreach (bool saved in new[] { false, true })
        {
            PdfDocument Next(PdfDocument one) => saved ? PdfDocument.Open(one.ToArray()) : one;
            var plain = Set(Form(), "Ann");
            var doc = Next(Set(Form(), "Łukasz"));
            Equal("0 0 1 rg /NuxF-Arimo 10 Tf", Da(doc));
            Equal("F NuxF-Arimo", Fonts(doc), "the fonts of the form:");
            doc.Form!["f"].SetValue("Żaneta");
            doc = Next(doc);
            Equal("0 0 1 rg /NuxF-Arimo 10 Tf", Da(doc), "set once more:");
            doc.Form!["f"].SetValue("Ann");
            Equal("/F 10 Tf 0 0 1 rg", Da(doc), "plain letters:");
            Equal("F", Fonts(doc), "the fonts then:");
            Equal(Drawn(plain), Drawn(doc), "the drawing then:");
            True(!doc.Form["f"].Dictionary.Entries.Keys.Any(key => key.StartsWith("XX", StringComparison.Ordinal)), "nothing is left of it");
        }
    }

    /// <summary>A field without a default appearance of its own gets one, and loses it again. A size of 0 stays one.</summary>
    [Fact]
    public static void AFieldWithTheAppearanceOfTheFormGetsOneOfItsOwnForTheWhile()
    {
        var doc = Set(Form(da: "", form: "/DA (/F 0 Tf 0 g)"), "Łukasz");
        Equal("0 g /NuxF-Arimo 0 Tf", Da(doc));
        doc.Form!["f"].SetValue("");
        Equal(null, Da(doc), "the field is empty:");
        // Nothing is left to write, so no font is put into the form for it.
        doc = Set(Form(font: "/Subtype /Type0 /BaseFont /Helvetica"), "Łukasz", "");
        Equal("F /F 10 Tf 0 0 1 rg", Fonts(doc) + " " + Da(doc), "emptied, with a font that writes nothing:");
        Equal(0, doc.Warnings.Count, "warnings:");
    }

    /// <summary>The font the default appearance names has the letters of Europe, though the value has only a few.</summary>
    [Fact]
    public static void TheFontOfTheFormHasTheLettersAPersonMayType()
    {
        var doc = PdfDocument.Open(Set(Form(), "Łukasz").ToArray());
        string map = Encoding.ASCII.GetString(((PdfStream)Acro(doc).GetDict("DR")!.GetDict("Font")!.GetDict("NuxF-Arimo")!.Get("ToUnicode")!.Resolve()).Decode());
        foreach (char c in "AzéßğŻ'9€ΩщЯ") Assert.Contains($"<{(int)c:X4}>", map);
        // A form without fields to type in has only what is drawn.
        var flat = Set(Form(), "Łukasz");
        flat.Form!.Flatten();
        True(flat.ToArray().Length < Set(Form(), "Łukasz").ToArray().Length / 2, "a flattened form has the font without them");
    }

    /// <summary>At a size the field sets, a stand-in that is wider is drawn smaller, down to 4 points, where the rest is cut off.</summary>
    [Fact]
    public static void AWiderFontIsDrawnSmallerDownToFourPoints()
    {
        Equal(10, Size(Set(Form(rect: "20 100 60 120"), "Łukasz")), "it has room:");
        var narrow = Set(Form(rect: "20 100 60 120"), "Łukasz Wójcik");
        double width = new PdfFont(PdfFontFace.Helvetica, 1).MeasureWidth("Lukasz Wojcik");
        True(Size(narrow) is < 10 and >= 4 && Size(narrow) * width <= 36.01, $"one line is as wide as the field: {Size(narrow)}");
        var several = Set(Form("/Ff 4096", rect: "20 100 80 140"), "Łukasz Wójcik, Zażółć Gęślą, Łódź, Jaźń");
        True(Size(several) is < 10 and >= 4, $"several lines: {Size(several)}");
        Equal("Łukasz Wójcik, Zażółć Gęślą, Łódź, Jaźń", Shown(several).Text);
        // Where 4 points are not enough, they are what shows the most. A size that is smaller already stays.
        foreach (string field in new[] { "", "/Ff 4096" })
        {
            var tiny = Set(Form(field, rect: "20 100 49 106"), "Łukasz Wójcik i Zażółć Gęślą");
            Equal(4, Size(tiny), $"no size of 4 points or more is enough, {field}:");
            Equal(PdfWarningKind.FieldValueCut, Assert.Single(tiny.Warnings).Kind);
            Equal(3, Size(Set(Form(field, da: "/F 3 Tf 0 g", rect: "20 100 30 104"), "Łukasz Wójcik i Zażółć Gęślą")), $"smaller already, {field}:");
        }
        Equal(4, Size(Set(Form(rect: "20 100 49 120"), "Łukasz Wójcik")), "29 points wide:");
    }

    /// <summary>One box for each character, a turned field, a drop-down and a list are drawn too, in either font.</summary>
    [Theory]
    [InlineData("/Ff 16777216 /MaxLen 10")]
    [InlineData("/MK <</R 180>>")]
    [InlineData("/FT /Ch /Ff 393216 /Opt [(Ann) (Eve)]")]
    [InlineData("/FT /Ch /Opt [(Ann) (Eve)]")]
    public static void WhatWasLeftToTheViewerForItsKindIsDrawn(string field)
    {
        foreach (string value in new[] { "Ann", "Łucja" })
        {
            bool list = field.EndsWith("/FT /Ch /Opt [(Ann) (Eve)]", StringComparison.Ordinal);
            if (list && value != "Ann") continue;
            var doc = Set(Form(field, rect: "20 100 280 140"), value);
            True(!AsksViewers(doc) && doc.Warnings.Count == 0, value + ": nothing is left to the viewer");
            string text = TextOf(TestOutput.Record(doc.ToArray()));
            Assert.Contains(value, string.Concat(text.Where(c => !char.IsWhiteSpace(c))));
            if (list) Assert.Contains("Eve", text);
            // It is what Flatten draws of the value where another program set it: the places, the turning, the chosen row.
            var other = Set(Form(field, rect: "20 100 280 140"), value);
            other.Form!["f"].Dictionary.Remove("AP");
            other = PdfDocument.Open(other.ToArray());
            other.Form!.Flatten();
            var flattened = Assert.Single(other.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(form => (PdfStream)form.Resolve()));
            var set = (PdfStream)doc.Form!["f"].Dictionary.GetDict("AP")!.Get("N")!.Resolve();
            string Written(PdfStream drawing) => Encoding.Latin1.GetString(drawing.Decode()) + string.Join(' ', drawing.Dictionary.GetArray("Matrix")?.Items.Select(n => ((PdfNumber)n).Value) ?? []);
            Equal(Written(flattened), Written(set), field + ", " + value);
        }
    }

    /// <summary>
    /// A font the form does not have, under a name that says nothing: SetValue draws in the built-in sans-serif font. It
    /// does not under the names of symbol fonts, and Flatten refuses a value another program set, as it did.
    /// </summary>
    [Fact]
    public static void AFontTheFormDoesNotHaveIsStoodInForUnlessItsNameIsOneOfSymbols()
    {
        Equal(("Arimo", "Łukasz"), Shown(Set(Form(da: "/F1 10 Tf 0 g"), "Łukasz")));
        Equal(("Cousine-Bold", "Ann"), Shown(Set(Form(da: "/CoBo 10 Tf 0 g"), "Ann")));
        foreach (string symbols in new[] { "ZaDb", "Symbol", "Wingdings", "Barcode" })
            Equal(PdfWarningKind.FieldNotDrawn, Assert.Single(Set(Form(da: $"/{symbols} 10 Tf 0 g"), "Ann").Warnings).Kind, symbols);
        Assert.Contains("its font /F1 is not in the form's resources", Assert.Throws<PdfNotSupportedException>(() => PdfDocument.Open(Form("/V (Ann)", da: "/F1 10 Tf 0 g")).Form!.Flatten()).Message);
    }

    /// <summary>One of these that is emptied shows its background and border and nothing else, as it did.</summary>
    [Theory]
    [InlineData("/Ff 16777216 /MaxLen 10 /MK <</BG [0.9]>>")]
    [InlineData("/MK <</R 180 /BG [0.9]>>")]
    [InlineData("/FT /Ch /Ff 131072 /Opt [(Ann) (Eve)] /MK <</BG [0.9]>>")]
    public static void WhatIsEmptiedShowsItsBackgroundAlone(string field)
    {
        var doc = Set(Form(field), "Ann", "");
        Equal("0.9 g 0 0 260 20 re f ", Drawn(doc));
        True(!AsksViewers(doc) && doc.Warnings.Count == 0, "nothing is left to the viewer");
    }

    /// <summary>What no font has is left to the viewer, with a warning that names the character by its number and not the value.</summary>
    [Fact]
    public static void WhatNoFontHasIsLeftToTheViewerWithAWarning()
    {
        foreach (bool strict in new[] { false, true })
        {
            var doc = PdfDocument.Open(Form(), new PdfOpenOptions { Strict = strict });
            doc.Form!["f"].SetValue("山田 Taro");
            Equal(null, Drawn(doc));
            True(AsksViewers(doc), "the field is left to the viewer");
            var warning = Assert.Single(doc.Warnings);
            Equal(PdfWarningKind.FieldNotDrawn, warning.Kind);
            Assert.Contains("The value of the field 'f' could not be drawn, because", warning.Message);
            Assert.Contains("U+5C71", warning.Message);
            Assert.DoesNotContain("Taro", warning.Message);
            Equal("/F 10 Tf 0 0 1 rg", Da(doc), "the default appearance is as it was:");
            Equal("F", Fonts(doc), "the fonts of the form:");
            Equal("山田 Taro", doc.Form["f"].Value);
        }
        // A letter and a mark that have no joined form are drawn where the font has a place for the mark. Where it has none, to normalize the text does not help. It does in a field with a box
        // for each character, where the two stay apart.
        Equal(0, Set(Form(), "q\u0308").Warnings.Count, "a mark with a place:");
        string alone = Assert.Single(Set(Form(), "q\u20DD").Warnings).Message;
        Assert.Contains("has a mark that is placed on the character before it (U+20DD)", alone);
        Assert.DoesNotContain("Normalize", alone);
        Assert.Contains("String.Normalize()", Assert.Single(Set(Form("/Ff 16777216 /MaxLen 8"), "Zoe\u0308").Warnings).Message);
        Equal(0, Set(Form("/Ff 16777216 /MaxLen 8"), "Zo\u00EB").Warnings.Count, "normalized:");
    }

    /// <summary>
    /// The default appearance from before the built-in font is kept in the drawing, under no key of a name that only NuxPdf has. The field has it back
    /// when it is set again, also after a save, and the drawing on a flattened page has it no longer.
    /// </summary>
    [Theory]
    [InlineData("/F 10 Tf 0 0 1 rg")]
    [InlineData("")]
    public static void TheDefaultAppearanceComesBackAfterASave(string da)
    {
        byte[] file = Form(da: da, form: "/DA (/F 12 Tf 0 g)");
        var doc = Set(file, "\u0141ukasz");
        doc.CompressObjects = false;
        byte[] saved = doc.ToArray();
        string raw = Encoding.Latin1.GetString(saved);
        True(!raw.Contains("XXNuxPdf") && raw.Contains("/DefaultAppearanceBefore"), "where it is kept");
        doc = Set(saved, "plain");
        Equal(da, Da(doc) ?? "");
        Equal(Drawn(Set(file, "plain")), Drawn(doc));
        doc.CompressObjects = false;
        True(!Encoding.Latin1.GetString(doc.ToArray()).Contains("DefaultAppearanceBefore"), "nothing of it is left");

        doc = PdfDocument.Open(saved);
        doc.Form!.Flatten();
        doc.CompressObjects = false;
        True(!Encoding.Latin1.GetString(doc.ToArray()).Contains("DefaultAppearanceBefore"), "nor on a flattened page");
    }

    /// <summary>Files that earlier versions wrote have it under a key of the widget, or false there for none.</summary>
    [Theory]
    [InlineData("(/F 10 Tf 0 0 1 rg)", "/F 10 Tf 0 0 1 rg")]
    [InlineData("false", null)]
    public static void AFileOfAnEarlierVersionHasItBackToo(string kept, string? da)
    {
        byte[] file = Form(field: $"/V (x) /XXNuxPdfDA {kept}", da: "0 0 1 rg /NuxF-Arimo 10 Tf", form: "/DA (/F 10 Tf 0 g)");
        var doc = Set(file, "plain");
        Equal(da, Da(doc));
        True(Drawn(doc)!.Contains("/F 10 Tf"), Drawn(doc)!);
        True(!doc.Form!["f"].Dictionary.ContainsKey("XXNuxPdfDA"), "the key goes");

        // Merged, each of the two has its own back.
        var both = PdfDocument.Merge(PdfDocument.Open(file), PdfDocument.Open(file));
        foreach (string name in new[] { "f", "f_2" })
        {
            both.Form![name].SetValue("plain");
            Equal("/F 10 Tf " + (da is null ? "0 g" : "0 0 1 rg"), (both.Form[name].Dictionary.Get("DA") as PdfString)?.ToText() ?? (Acro(both).Get("DA") as PdfString)?.ToText());
        }
    }

    /// <summary>Two fields drawn in one built-in font have its resources in common, and each keeps its own setting.</summary>
    [Fact]
    public static void EachFieldOfOneFontKeepsItsOwnDefaultAppearance()
    {
        var doc = PdfDocument.Merge(PdfDocument.Open(Form(da: "/F 10 Tf 1 0 0 rg")), PdfDocument.Open(Form(da: "/F 9 Tf 0 0 1 rg")));
        string Own(string name) => ((PdfString)doc.Form![name].Dictionary.Get("DA")!).ToText();
        var (first, second) = (Own("f"), Own("f_2"));
        True(first != second, "two settings");
        foreach (string name in new[] { "f", "f_2" }) doc.Form![name].SetValue("\u0141ukasz");
        doc = PdfDocument.Open(doc.ToArray());
        foreach (string name in new[] { "f", "f_2" }) doc.Form![name].SetValue("plain");
        Equal((first, second), (Own("f"), Own("f_2")));
    }

    /// <summary>What another program has in a drawing under that name stays there when the form is flattened, and is no setting of the field.</summary>
    [Theory]
    [InlineData("<</DA (/F 9 Tf) /More 1>>", true)]
    [InlineData("<</Kind /Other>>", true)]
    [InlineData("<</DA 5>>", true)]
    [InlineData("<</DA (/F 9 Tf)>>", false)]
    [InlineData("<<>>", false)]
    public static void OnlyWhatNuxPdfKeptIsTakenOutOfADrawing(string kept, bool stays)
    {
        const string Content = "/Tx BMC EMC";
        byte[] file = RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources <<>> /Annots [4 0 R]>>",
            "<</Type /Annot /Subtype /Widget /FT /Tx /T (f) /V (x) /F 4 /Rect [20 100 220 120] /P 3 0 R /AP <</N 5 0 R>>>>",
            $"<</Type /XObject /Subtype /Form /BBox [0 0 200 20] /Resources <</Properties <</DefaultAppearanceBefore {kept}>>>> /Length {Content.Length}>>\nstream\n{Content}\nendstream");
        var doc = PdfDocument.Open(file);
        doc.Form!.Flatten();
        doc.CompressObjects = false;
        Equal(stays, Encoding.Latin1.GetString(doc.ToArray()).Contains("DefaultAppearanceBefore"));
    }

    /// <summary>A field that another program drew anew in the built-in font stays in it: nothing says what it had before.</summary>
    [Fact]
    public static void AFieldThatWasDrawnAnewElsewhereKeepsTheFont()
    {
        var doc = PdfDocument.Open(Set(Form(), "\u0141ukasz").ToArray());
        doc.Form!["f"].Dictionary["AP"] = new PdfDictionary { ["N"] = new PdfRef(PdfStream.Create("/Tx BMC EMC"u8.ToArray(), compress: false, new PdfDictionary { ["BBox"] = new PdfArray(0, 0, 260, 20) })) };
        doc = PdfDocument.Open(doc.ToArray());
        foreach (string value in new[] { "plain", "\u0141ukasz", "plain" })
        {
            doc.Form!["f"].SetValue(value);
            Equal(0, doc.Warnings.Count, value + ", warnings:");
            True(Drawn(doc)!.Contains("0 0 1 rg") && Da(doc)!.Contains("/NuxF-Arimo 10 Tf"), Drawn(doc)!);
            True(Fonts(doc).Contains("NuxF-Arimo"), "the font is in the form");
        }
    }

    /// <summary>The library writes the request into the file only for a value it leaves, and one that is there stays.</summary>
    [Fact]
    public static void ARequestThatWasInTheFileStays()
    {
        True(AsksViewers(Set(Form(form: "/NeedAppearances true"), "Łukasz")), "it was there");
        True(Acro(Set(Form(form: "/NeedAppearances false"), "Łukasz")).Get("NeedAppearances") is PdfBool { Value: false }, "it was false");
    }

    /// <summary>Without the assembly of the built-in fonts the value is stored, and the warning says what to deploy.</summary>
    [Fact]
    public static void WithoutTheBuiltInFontsTheValueIsStoredWithAWarning()
    {
        var doc = PdfDocument.Open(Form());
        doc.Form!.LoadFamily = family => throw new InvalidOperationException("not loaded", new FileNotFoundException("NuxPdf.Fonts"));
        doc.Form["f"].SetValue("Łukasz");
        Equal("Łukasz", doc.Form["f"].Value);
        True(AsksViewers(doc), "the field is left to the viewer");
        Assert.Contains("Deploy NuxPdf.Fonts.dll with the program", Assert.Single(doc.Warnings).Message);
        doc.Form.LoadFamily = null;
        doc.Form["f"].SetValue("Łukasz");
        Equal(("Arimo", "Łukasz"), Shown(doc), "and with it again:");
    }

    /// <summary>A form whose field was drawn so is flattened, and imported before it is saved, with the name on the page.</summary>
    [Fact]
    public static void TheNameSurvivesFlattenAndImport()
    {
        var doc = Set(Form(), "Łukasz");
        var target = PdfDocument.Open(Form());
        target.ImportPages(doc);
        Equal("0 0 1 rg /NuxF-Arimo 10 Tf", (target.Form!["f_2"].Dictionary.Get("DA") as PdfString)?.ToText());
        Assert.Contains("NuxF-Arimo", Fonts(target));
        Assert.Contains("Łukasz", TextOf(TestOutput.Record(target.ToArray())));
        doc.Form!.Flatten();
        Assert.Contains("Łukasz", IndependentReader.TextOf(TestOutput.Record(doc.ToArray())));
        doc = Set(Form(), "Łukasz");
        doc.Form!.Flatten();
        Assert.Contains("Łukasz", IndependentReader.TextOf(TestOutput.Record(doc.ToArray())));
    }

    /// <summary>
    /// A field that was drawn so comes into a form that has another font under the name its own setting gives: that
    /// setting, which it gets back with plain letters, names its font there too, and one that it had from its form
    /// comes along.
    /// </summary>
    [Theory]
    [InlineData("/F 10 Tf 0 0 1 rg", "", "/F_2 10 Tf 0 0 1 rg")]
    [InlineData("", "/DA (/F 7 Tf 1 0 0 rg)", "/F_2 7 Tf 1 0 0 rg")]
    public static void TheSettingThatIsKeptNamesTheFontOfTheFieldAfterAnImport(string da, string form, string back)
    {
        foreach (bool saved in new[] { false, true })
        {
            var source = Set(Form(da: da, form: form), "Łukasz");
            if (saved) source = PdfDocument.Open(source.ToArray());
            var target = PdfDocument.Open(Form(font: "/Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding", form: "/DA (/F 5 Tf 0 g)"));
            target.ImportPages(source);
            Assert.Contains("NuxF-Arimo", Fonts(target));
            var field = target.Form!["f_2"];
            field.SetValue("Ann");
            Equal(back, (field.Dictionary.Get("DA") as PdfString)?.ToText(), "the setting it has back:");
            Equal("Helvetica", Acro(target).GetDict("DR")!.GetDict("Font")!.GetDict("F_2")!.GetName("BaseFont"));
            True(!Fonts(target).Contains("NuxF", StringComparison.Ordinal), "the built-in font is no longer in the form");
        }
    }

    /// <summary>A field in several places: the font stays in the form until the last of them is drawn without it.</summary>
    [Fact]
    public static void TheFontLeavesTheFormWithTheLastFieldDrawnInIt()
    {
        var doc = Set(Form(), "Łukasz");
        doc.Form!["other"].SetValue("Żaneta");
        doc.Form["f"].SetValue("Ann");
        Equal("F NuxF-Arimo", Fonts(doc), "one field still has it:");
        doc.Form["other"].SetValue("Ann");
        Equal("F", Fonts(doc), "none has it:");
    }

    /// <summary>
    /// The font leaves the file too, though a field was drawn in the form's own font while it was there, and the file was
    /// saved with a copy of the form's resources in that drawing. The widgets of an opened file are counted: the font
    /// stays as long as one of them has it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void TheFontLeavesTheFileAfterASaveBetween(bool plainFirst)
    {
        int plain = Set(Form(), "Ann").ToArray().Length;
        var doc = PdfDocument.Open(Form());
        foreach (bool own in new[] { plainFirst, !plainFirst }) doc.Form![own ? "other" : "f"].SetValue(own ? "Plain" : "Łódź");
        doc = PdfDocument.Open(TestOutput.Record(doc.ToArray()));
        doc.Form!["f"].SetValue("Plain");
        Equal("F", Fonts(doc), "the fonts of the form:");
        byte[] saved = TestOutput.Record(doc.ToArray());
        True(saved.Length < plain + 1500, $"the font is no longer in the file: {saved.Length} bytes, {plain} with one plain field");
        Equal("Plain Plain", TextOf(saved));

        doc = Set(Form(), "Łódź");
        doc.Form!["other"].SetValue("Żaneta");
        doc = PdfDocument.Open(doc.ToArray());
        doc.Form!["f"].SetValue("Plain");
        Equal("F NuxF-Arimo", Fonts(doc), "one field of the opened file still has it:");
        doc = PdfDocument.Open(doc.ToArray());
        doc.Form!["other"].SetValue("Plain");
        Equal("F", Fonts(doc), "none has it:");
        True(doc.ToArray().Length < plain + 1500, "and it is no longer in the file");
    }

    /// <summary>
    /// A field with a font of its own under the name (/DR of the field) that lacks the letter is drawn in the font the
    /// form has under that name, where that one has it, before a built-in one is taken.
    /// </summary>
    [Fact]
    public static void TheFontOfTheFormIsTriedBeforeABuiltInOne()
    {
        var doc = Set(Form("/DR <</Font <</F <</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>>>>>"), "José");
        Assert.Contains("/F 10 Tf 0 0 1 rg 1 0 0 1 2 7.2 Tm <4A6F73E9> Tj", Drawn(doc));
        Equal("F", Fonts(doc), "the fonts of the form:");
        Equal("José", Shown(doc).Text);
    }

    /// <summary>What shows nothing is not drawn, though the built-in font has a thin stroke for it, and a line separator is a space on one line.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("/Ff 4096")]
    [InlineData("/FT /Ch /Ff 131072 /Opt [(a)]")]
    public static void WhatShowsNothingIsNotDrawn(string field)
    {
        Equal(Drawn(Set(Form(field), "Łódź")), Drawn(Set(Form(field), "Łó\u200Cd\u200Dź\u200E")), "the joiners:");
        if (field == "/Ff 4096") return;
        Equal(Drawn(Set(Form(field), "Ł ó dź")), Drawn(Set(Form(field), "Ł\u2028ó\u2029dź")), "the separators:");
        Equal(Drawn(Set(Form(field), "A nn")), Drawn(Set(Form(field), "A\u2028nn")), "in the field's own font:");
    }
}

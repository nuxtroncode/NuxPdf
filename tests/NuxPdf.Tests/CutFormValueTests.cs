using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// A value that has no room in its form field is stored whole and drawn as far as it has room, and a warning says so
/// (NUXPDF-146): on the form SF 1449, "1,234,567.89" shows as "1,234,56". Nothing else gives the warning.
/// </summary>
public static class CutFormValueTests
{
    private const string Amount = "1,234,567.89";   // 58.38 wide in Helvetica of 10 points

    /// <summary>
    /// A field "sum" with a widget for each of the places given: its width and height, and what else it has. The fonts are
    /// /Helv, /Cour and /TiRo; /Plain, which has no widths, so that Arimo is drawn for it; and /Low, /High, /Tiny, /Huge
    /// and /Silent, by what they say, or do not say, of the height of their capitals.
    /// </summary>
    private static byte[] File(string field, params (double Width, double Height, string Own)[] places)
    {
        string kids = string.Join(" ", places.Select((_, i) => $"{9 + i} 0 R"));
        string Described(string name, string height) => $"<</Type /Font /Subtype /TrueType /BaseFont /{name} /Encoding /WinAnsiEncoding /FirstChar 32 /LastChar 255 /Widths [{string.Join(' ', Enumerable.Repeat("500", 224))}] /FontDescriptor <</Type /FontDescriptor /FontName /{name} /Flags 32 {height}>>>>";
        string more = string.Join(" ", new[] { "TiRo", "Plain", "Tiny", "Huge", "Silent" }.Select((font, i) => $"/{font} {9 + places.Length + i} 0 R"));
        return RawPdf.Build("/Root 1 0 R", [
            $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R] /DR <</Font <</Helv 5 0 R /Cour 6 0 R /Low 7 0 R /High 8 0 R {more}>>>> /DA (/Helv 10 Tf 0 g)>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 600 600] /Resources <<>> /Annots [{kids}]>>",
            $"<</T (sum) {(field.Contains("/FT", StringComparison.Ordinal) ? "" : "/FT /Tx")} {field} /Kids [{kids}]>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding>>",
            Described("TimesNewRomanPSMT", "/CapHeight 662"), Described("ArialMT", "/CapHeight 716"),
            .. places.Select((place, i) => FormattableString.Invariant($"<</Type /Annot /Subtype /Widget /Parent 4 0 R /P 3 0 R {(place.Own.Contains("/F ", StringComparison.Ordinal) ? "" : "/F 4")} /Rect [20 {i * 60} {20 + place.Width} {i * 60 + place.Height}] {place.Own}>>")),
            "<</Type /Font /Subtype /Type1 /BaseFont /Times-Roman /Encoding /WinAnsiEncoding>>",
            "<</Type /Font /Subtype /TrueType /BaseFont /Arial /Encoding /WinAnsiEncoding>>",
            Described("ArialMT", "/CapHeight 1"), Described("ArialMT", "/CapHeight 99999"), Described("ArialMT", "")]);
    }

    private static PdfDocument Set(byte[] file, string value, bool strict = false)
    {
        var doc = PdfDocument.Open(file, new PdfOpenOptions { Strict = strict });
        doc.Form!["sum"].SetValue(value);
        Equal(value, doc.Form["sum"].Value, "the value that is stored:");
        return doc;
    }

    private static string Kinds(PdfDocument doc) => string.Join(' ', doc.Warnings.Select(warning => warning.Kind));

    private static void Warns(bool cut, string field, double width, double height, string value, string own = "")
    {
        var doc = Set(File(field, (width, height, own)), value);
        Equal(cut ? "FieldValueCut" : "", Kinds(doc), $"'{value.Replace("\n", "|")}' in {width} by {height}, {field} {own}:");
    }

    [Fact]
    public static void AnAmountThatIsCutIsStoredAndDrawnWholeAndWarnedOf()
    {
        foreach (bool strict in new[] { false, true })
        {
            var doc = Set(File("", (50, 20, "")), Amount, strict);
            var warning = Assert.Single(doc.Warnings);
            Equal(PdfWarningKind.FieldValueCut, warning.Kind);
            Equal("The value of the field 'sum' does not show in full: the field, or one of its places, has no room for it at the size of its text, and the rest is cut off, so that an amount can read as another. Before Flatten, after which it can no longer be changed, set a shorter value, or draw the text on the page where the field is too low for it.", warning.Message);
            string drawn = Encoding.Latin1.GetString(((PdfStream)((PdfDictionary)doc.Form!["sum"].Dictionary.GetArray("Kids")![0]).GetDict("AP")!.Get("N")!).Decode());
            Equal("/Tx BMC q 1 1 48 18 re W n BT /Helv 10 Tf 0 g 1 0 0 1 2 7.2 Tm (1,234,567.89) Tj ET Q EMC", drawn, "as it was drawn before there was a warning:");
        }
    }

    /// <summary>The text starts 2 points in, and the drawing ends 1 point before the edge. "1234567" is 38.92 wide.</summary>
    [Theory]
    [InlineData("", 41.4, "1234567", false)]        // 0.06 of the size may be missing: 0.6
    [InlineData("", 41.2, "1234567", true)]
    [InlineData("/DA (/Helv 20 Tf 0 g)", 79.7, "1234567", false)]
    [InlineData("/DA (/Helv 20 Tf 0 g)", 79.5, "1234567", true)]
    [InlineData("/Q 1", 60, Amount, true)]
    [InlineData("/Q 2", 60, Amount, true)]
    [InlineData("/Q 1", 62, Amount, false)]
    [InlineData("/Q 2", 62, Amount, false)]
    [InlineData("/DA (/Helv 0 Tf 0 g)", 40, Amount, false)]   // made smaller until it fits
    public static void OneLineIsCutWhereItEndsBeyondTheEdge(string field, double width, string value, bool cut) => Warns(cut, field, width, 20, value);

    [Fact]
    public static void BlanksAtTheEndAreNotMissed()
    {
        string blanks = new(' ', 60);
        foreach (string field in new[] { "", "/Q 1", "/Q 2" })
        {
            Warns(false, field, 50, 20, "12.50" + blanks);
            Warns(false, field, 50, 20, "12.50" + blanks + "\r\n");
            Warns(false, field, 50, 20, "12.50" + new string('\u00A0', 60));
            Warns(false, field, 50, 20, blanks);
            Warns(true, field, 50, 20, "12.50" + blanks + ".");
            Warns(true, field, 50, 20, Amount + blanks);
            Warns(false, field + " /Ff 4096", 50, 20, "12.50" + blanks);
            // Drawn in a built-in font, for the sign that shows nothing.
            Warns(false, field, 50, 20, "12.50" + new string(' ', 30) + "\u200B");
            // Drawn in the field's own font, which has no such sign.
            Warns(false, field, 50, 20, "12.50" + blanks + "\u200E");
            Warns(true, field, 50, 20, Amount + "\u200E");
        }
    }

    /// <summary>
    /// The middle of one line is in the middle of the field, so a low field cuts it at the top first. Capitals are 0.718 of
    /// the size high in Helvetica, and digits 0.62 in Courier, whose capitals are lower.
    /// </summary>
    [Theory]
    [InlineData("/Helv", 10.0, "Total 12", false)]
    [InlineData("/Helv", 9.9, "Total 12", true)]
    [InlineData("/Helv", 9.9, "  ", false)]
    [InlineData("/Helv", 10.1, "gjpqy 1,250; a_b", false)]   // the end of a tail is no loss
    [InlineData("/Cour", 8.1, "Total 12", false)]
    [InlineData("/Cour", 7.9, "Total 12", true)]
    [InlineData("/Low", 9.6, "Total 12", false)]       // the height its font gives: 0.662
    [InlineData("/High", 9.6, "Total 12", true)]       // 0.716
    [InlineData("/Plain", 9.4, "Total 12", false)]     // Arimo: 0.688
    [InlineData("/Plain", 9.3, "Total 12", true)]
    [InlineData("/Tiny", 8.1, "Total 12", false)]      // taken as 0.56, so digits count
    [InlineData("/Tiny", 7.9, "Total 12", true)]
    [InlineData("/Tiny", 10.1, "Öl", false)]           // and accents are counted from 0.56
    [InlineData("/Tiny", 9.9, "Öl", true)]
    [InlineData("/Huge", 10.3, "Total 12", false)]     // 0.73
    [InlineData("/Huge", 10.1, "Total 12", true)]
    [InlineData("/Silent", 8.9, "Total 12", false)]    // 0.66
    [InlineData("/Silent", 8.7, "Total 12", true)]
    [InlineData("/TiRo", 9.3, "a_b", true)]            // without its line a blank
    [InlineData("/Cour", 9.3, "a_b", true)]
    [InlineData("/Plain", 9.4, "a_b", true)]
    [InlineData("/Helv", 8.0, "no", false)]            // small letters are lower
    [InlineData("/Helv", 8.0, "x \u00A0", false)]
    [InlineData("/Helv", 8.0, "not", true)]
    [InlineData("/Helv", 8.0, "no, yes", true)]
    [InlineData("/Helv", 6.2, "no", true)]
    [InlineData("/Helv", 1.9, "Total 12", false)]      // nobody reads it
    [InlineData("/Helv", 13.0, "Öl", true)]            // without its dots an O
    [InlineData("/Helv", 13.2, "Öl", false)]
    [InlineData("/Helv", 13.0, "Ol öç", false)]
    public static void AFieldThatIsTooLowForItsTextCutsIt(string font, double height, string value, bool cut) => Warns(cut, $"/DA ({font} 10 Tf 0 g)", 100, height, value);

    /// <summary>Lines are 11.5 points apart, and the first stands 11 below the top: the second at 1 where the field is 23.5 high.</summary>
    [Theory]
    [InlineData(30, "one\ntwo", false)]
    [InlineData(30, "one\ntwo\nthree", true)]
    [InlineData(30, "one\ntwo\n \n\n", false)]
    [InlineData(30, "one\ntwo\nthree\n ", true)]
    [InlineData(30, "one two three four five six seven", true)]   // wrapped
    [InlineData(23.2, "one\ntwo", false)]
    [InlineData(23.0, "one\ntwo", true)]
    [InlineData(24.0, "one\n12", false)]
    [InlineData(24.0, "one\n1,2", true)]                          // a comma without its tail is a point
    [InlineData(24.0, "one\nça", true)]
    [InlineData(24.4, "one\n1,2", false)]
    [InlineData(24.4, "one\na_b", true)]
    [InlineData(24.8, "one\na_b", false)]
    public static void LinesBelowTheLowerEdgeAreMissed(double height, string value, bool cut)
    {
        Warns(cut, "/Ff 4096", 50, height, value);
        Warns(false, "/Ff 4096 /DA (/Helv 0 Tf 0 g)", 50, height, value);
    }

    [Fact]
    public static void AFieldWithBoxesHasOneWarningAtMost()
    {
        const string boxes = "/Ff 16777216 /MaxLen 5";
        Warns(false, boxes, 100, 20, "12345");
        Warns(true, boxes, 100, 7.9, "12345");
        Warns(false, boxes, 100, 8.1, "12345");
        Equal("FieldNotDrawn " + FieldOptionTests.NotAllowed, Kinds(Set(File(boxes, (100, 20, "")), "123456")), "more characters than boxes:");
        Equal("FieldNotDrawn", Kinds(Set(File("", (50, 20, "")), "山田山田山田山田山田")), "a value that is not drawn:");
        Equal("FieldNotDrawn", Kinds(Set(File("/Ff 4096 /DA (/Helv 1000000000 Tf 0 g)", (100, 30, "")), "one\ntwo\nthree")), "a value that comes to too large a number:");
        Equal("FieldNotDrawn", Kinds(Set(File("/DA (/Helv 0 Tf 0 g)", (20, 20, "")), Amount + Amount)), "a value that would have to be too small:");
    }

    [Fact]
    public static void ADropDownIsCutByWhatItShows()
    {
        const string options = "/FT /Ch /Ff 131072 /Opt [[(DE) (Federal Republic of Germany)] [(Federal Republic of Austria) (AT)]]";
        Warns(true, options, 60, 20, "DE");
        Warns(false, options, 60, 20, "Federal Republic of Austria");
        Warns(false, options, 160, 20, "DE");
        Equal("FieldValueCut " + FieldOptionTests.NotAllowed, Kinds(Set(File(options, (60, 20, "")), "None of the options")));
    }

    /// <summary>A list shows the first options that have room, or scrolls to the chosen one. Only the chosen one is its value.</summary>
    [Fact]
    public static void AListIsCutOnlyWhereItsChosenOptionIs()
    {
        const string options = "/FT /Ch /Opt [(a) (b) (An option as long as this) (d) (e) (f) (g) (h) (i)]";
        foreach (string value in new[] { "a", "b", "d", "i" }) Warns(false, options, 60, 40, value);
        Warns(true, options, 60, 40, "An option as long as this");
        Warns(false, options, 160, 40, "An option as long as this");
        // Two options that stand for one value are both chosen, and the first is cut.
        Warns(true, "/FT /Ch /Opt [[(a) (An option as long as this)] [(a) (b)]]", 60, 40, "a");
        // Lower than one row.
        Warns(true, options, 60, 10, "d");
        // It shows that nothing is chosen, as before.
        Equal(FieldOptionTests.NotAllowed, Kinds(Set(File(options, (60, 40, "")), "none of them, and longer than the list is wide")));
    }

    [Fact]
    public static void ATurnedFieldIsMeasuredAlongItsLines()
    {
        foreach (int turn in new[] { 90, 270 })
        {
            Warns(false, "", 20, 70, Amount, $"/MK <</R {turn}>>");
            Warns(true, "", 70, 20, Amount, $"/MK <</R {turn}>>");
        }
        Warns(false, "", 70, 20, Amount, "/MK <</R 180>>");
        Warns(true, "", 20, 70, Amount, "/MK <</R 180>>");
    }

    [Fact]
    public static void AFieldInSeveralPlacesHasOneWarningWhereOneOfThemCutsIt()
    {
        (double, double, string) wide = (100, 20, ""), narrow = (50, 20, ""), small = (50, 20, "/DA (/Helv 7 Tf 0 g)");
        Equal("FieldValueCut", Kinds(Set(File("", wide, narrow), Amount)), "the second:");
        Equal("FieldValueCut", Kinds(Set(File("", narrow, wide), Amount)), "the first:");
        Equal("FieldValueCut", Kinds(Set(File("", narrow, wide, (30, 20, "")), Amount)), "two of three:");
        Equal("", Kinds(Set(File("", wide, small), Amount)), "none:");
        // What nobody sees cuts nothing: a hidden place, one not shown on screen, and one without a width or a height.
        Equal("", Kinds(Set(File("", wide, (50, 20, "/F 2"), (50, 20, "/F 32"), (0, 20, ""), (100, 0, ""), (1.9, 20, "")), Amount)), "places that are not seen:");
    }

    [Fact]
    public static void APasswordIsNotDrawnAndNotWarnedOf() => Warns(false, "/Ff 8192", 20, 20, "a password that is far too long");

    /// <summary>A built-in font is drawn smaller where it has no room, down to 4 points.</summary>
    [Fact]
    public static void AValueInABuiltInFontIsCutOnlyWhereItHasNoRoomAtFourPoints()
    {
        Warns(false, "", 50, 20, "Łukasz Wójcik");
        Warns(true, "", 50, 20, "Łukasz Wójcik, Świętokrzyska 14, Częstochowa");
        Warns(false, "/Ff 4096", 50, 30, "Łukasz Wójcik\nŚwiętokrzyska 14\nCzęstochowa");
        Warns(true, "/Ff 4096", 50, 10, "Łukasz Wójcik\nŚwiętokrzyska 14\nCzęstochowa");
    }

    /// <summary>So a program can look for the warning, set a shorter value and look again.</summary>
    [Fact]
    public static void TheWarningGoesOnceTheValueShowsInFull()
    {
        var doc = Set(File("", (50, 20, "")), Amount);
        var before = doc.Warnings;
        doc.Form!["sum"].SetValue(Amount + "0");
        Equal("FieldValueCut", Kinds(doc), "cut again:");
        doc.Form["sum"].SetValue("1234567");
        Equal("", Kinds(doc), "in full:");
        Equal(1, before.Count, "a list that was read before stays:");
        doc.Form["sum"].SetValue(Amount);
        Equal("FieldValueCut", Kinds(doc), "and cut once more:");
        // The form is made anew when pages come in.
        doc.ImportPages(PdfDocument.Open(Asset("form.pdf")));
        doc.Form["sum"].SetValue("山");
        Equal("FieldNotDrawn", Kinds(doc), "a value that is not drawn at all is not cut:");
    }

    /// <summary>A message has the first 60 characters of a name, so it can be that of two fields.</summary>
    [Fact]
    public static void TheWarningOfTwoFieldsStaysUntilBothShowInFull()
    {
        string name = new('n', 70);
        var doc = FlattenForms.Form(("name", "T", PdfString.FromText(name + "1")), ("country", "T", PdfString.FromText(name + "2")), ("country", "Opt", new PdfArray()));
        string value = new('m', 60);
        doc.Form![name + "1"].SetValue(value);
        doc.Form[name + "2"].SetValue(value);
        Equal("FieldValueCut", Kinds(doc), "both:");
        doc.Form[name + "1"].SetValue("m");
        Equal("FieldValueCut", Kinds(doc), "one of them:");
        doc.Form[name + "2"].SetValue("m");
        Equal("", Kinds(doc), "none:");
    }

    /// <summary>The list keeps 1,000 warnings and counts the others, and those go too.</summary>
    [Fact]
    public static void TheCountOfTheWarningsLeftOutGoesWithThem()
    {
        var made = new PdfDocument();
        var page = made.AddPage(new PageSize(300, 300));
        var fields = Enumerable.Range(0, 1100).Select(i => (PdfObject)new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["F"] = new PdfNumber(4), ["FT"] = new PdfName("Tx"),
            ["Rect"] = new PdfArray(20, 20, 70, 40), ["T"] = PdfString.FromText("sum" + i), ["DA"] = FlattenForms.Operators("/Helv 10 Tf 0 g"),
        })).ToArray();
        page.Dictionary["Annots"] = new PdfArray(fields);
        made.Catalog["AcroForm"] = new PdfDictionary { ["Fields"] = new PdfArray(fields) };
        var doc = PdfDocument.Open(made.ToArray());
        foreach (var field in doc.Form!.Fields) field.SetValue(new string('m', 90));
        Equal(1001, doc.Warnings.Count, "the first thousand, and how many more:");
        Equal(PdfWarningKind.WarningsOmitted, doc.Warnings[^1].Kind);
        foreach (var field in doc.Form.Fields) field.SetValue("m");
        Equal("", Kinds(doc), "all in full:");
    }

    [Fact]
    public static void FlattenKeepsTheWarningAndGivesItForWhatItDrawsItself()
    {
        var set = Set(File("", (50, 20, "")), Amount);
        set.Form!.Flatten();
        Equal("FieldValueCut", Kinds(set), "set before:");

        // The value of another program without a drawing, in the field's own font and in a built-in one.
        foreach (string value in new[] { "(1,234,567.89)", "<FEFF" + string.Concat(Enumerable.Repeat("0141", 60)) + ">" })
        {
            var drawn = PdfDocument.Open(File("/V " + value, (50, 20, ""), (50, 20, "")));
            Equal(0, drawn.Form!.Fields.Count - 1, "one field, read without a warning:");
            Equal("", Kinds(drawn), "before:");
            drawn.Form.Flatten();
            Equal("FieldValueCut", Kinds(drawn), "drawn by Flatten:");
        }
        var hidden = PdfDocument.Open(File("/V (1,234,567.89)", (50, 20, "/F 2"), (100, 20, "")));
        hidden.Form!.Flatten();
        Equal("", Kinds(hidden), "a hidden place is not drawn:");
        // Nor does one that SetValue drew last make Flatten warn.
        hidden = Set(File("", (100, 20, ""), (50, 20, "/F 2")), Amount);
        hidden.Form!.Flatten();
        Equal("", Kinds(hidden), "a hidden place that was set:");

        // A drawing that is in the file is kept as it is, and is not looked at.
        var stored = PdfDocument.Open(Set(File("", (50, 20, "")), Amount).ToArray());
        stored.Form!.Flatten();
        Equal("", Kinds(stored), "the drawing of an earlier program:");
    }

    [Fact]
    public static void AFlattenThatIsRefusedWarnsOfNothing()
    {
        var doc = FlattenForms.Form(("name", "V", PdfString.FromText(new string('m', 60))), ("country", "V", PdfString.FromText("山")));
        Throws<PdfNotSupportedException>(() => doc.Form!.Flatten());
        Equal("", Kinds(doc));
    }
}

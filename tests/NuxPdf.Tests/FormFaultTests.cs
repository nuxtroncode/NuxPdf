using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// Forms as strangers write them (NUXPDF-86): a text size that is not a number, two fields of one name, and a real
/// number in an encoding. No value is lost or changed without a word, a fault of the file is a warning and with
/// Strict a refusal, a field that cannot be drawn for certain is left to the viewer, and no file makes the work the
/// square of its size. The files here are written by hand and are faulty on purpose, so they are not recorded for
/// the checker of the file structure; the sound ones are.
/// </summary>
public static class FormFaultTests
{
    private static readonly PdfOpenOptions Strict = new() { Strict = true };

    private const string Advice = " The file was opened with PdfOpenOptions.Strict, which refuses a file that needs repair. Open it without Strict to let NuxPdf repair it, and read PdfDocument.Warnings to see what was repaired.";
    private const string LeftToTheViewer = ": SetValue leaves a field that has it to the viewer, and Flatten refuses a form in which such a field has a value and no drawing.";
    private const string NotOneFont = "'f': its default appearance (/DA) is not one font, a size and a colour";
    private const string NoSize = "'f': the size its default appearance (/DA) gives its text is below 0, or above 0 and below a hundredth of a point";

    /// <summary>
    /// A form of one text field with the value "old" and a drawing of it, written by hand: its default appearance,
    /// the entries of its font, and the fonts of the form's resources.
    /// </summary>
    private static byte[] OneField(string da, string font = "/Encoding /WinAnsiEncoding", string fonts = "/Helv 5 0 R") => RawPdf.Build("/Root 1 0 R",
        $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R] /DR <</Font <<{fonts}>>>>>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <<>> /Annots [4 0 R]>>",
        $"<</Type /Annot /Subtype /Widget /FT /Tx /T (f) /F 4 /Rect [0 0 100 20] /V (old) /AP <</N 6 0 R>> /DA {RawPdf.Literal(Encoding.Latin1.GetBytes(da))} /P 3 0 R>>",
        $"<</Type /Font /Subtype /Type1 /BaseFont /Helvetica {font}>>",
        RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 100 20]", Encoding.ASCII.GetBytes("BT (old) Tj ET")));

    private static string? Appearance(PdfDictionary widget) =>
        widget.GetDict("AP")?.Get("N")?.Resolve() is PdfStream stream ? Encoding.Latin1.GetString(stream.Decode()) : null;

    private static bool AsksViewers(PdfDocument doc) => doc.Catalog.GetDict("AcroForm")!.Get("NeedAppearances") is PdfBool { Value: true };

    /// <summary>
    /// What is checked of every field that is not drawn: SetValue stores the value, takes the old drawing away and
    /// leaves the field to the viewer; Flatten says why; the fault, where it is one, is a warning, and with Strict
    /// it is thrown before anything is changed.
    /// </summary>
    private static void IsLeftToTheViewer(byte[] file, string reason, string? fault)
    {
        var doc = PdfDocument.Open(file);
        doc.Form!["f"].SetValue("Shown");
        Equal(null, Appearance(doc.Form["f"].Dictionary), "what SetValue drew:");
        True(AsksViewers(doc), "the field is left to the viewer");
        Equal("Shown", PdfDocument.Open(doc.ToArray()).Form!["f"].Value, "the value is kept:");
        Assert.Contains(reason + ". To keep these fields, do not call Flatten, or change what stands in the way. Nothing has been changed.", Assert.Throws<PdfNotSupportedException>(() => doc.Form.Flatten()).Message);
        Equal((fault is null ? "" : fault + " | ") + Left(reason), string.Join(" | ", doc.Warnings.Select(warning => warning.Kind + ": " + warning.Message)), "warnings:");

        var strict = PdfDocument.Open(file, Strict);
        if (fault is null) strict.Form!["f"].SetValue("Shown");
        else
        {
            for (int time = 0; time < 2; time++)
                Equal(fault + Advice, "ObjectRepaired: " + Assert.Throws<PdfFormatException>(() => strict.Form!["f"].SetValue("Shown")).Message, "the refusal:");
            Equal("old", strict.Form!["f"].Value, "the value after the refusal:");
            Equal("BT (old) Tj ET", Appearance(strict.Form["f"].Dictionary), "the drawing after the refusal:");
            True(!AsksViewers(strict), "nothing was changed by the refused call");
            // Flatten has nothing to draw here: the field has its drawing. Without it, the fault is met and thrown.
            strict.Form["f"].Dictionary.Remove("AP");
            Assert.Throws<PdfFormatException>(() => strict.Form.Flatten());
            True(strict.Form is not null && strict.Pages[0].Dictionary.Get("Annots") is not null, "a refused Flatten changes nothing");
        }
    }

    /// <summary>The warning of a field that is left to the viewer, whose name and reason are given as Flatten writes them (NUXPDF-141).</summary>
    private static string Left(string reason) => $"FieldNotDrawn: The value of the field {reason.Replace("': ", "' could not be drawn, because ", StringComparison.Ordinal)}. It is stored, and the file asks viewers to draw the fields (/NeedAppearances). "
        + "A viewer may leave characters of the value out, and many draw every other field anew as well, so that fields nobody set can look different. "
        + "To be sure of what is seen, set a value that can be drawn, or draw the text on the page in a font that has its characters (PdfGraphics.DrawString).";

    private static string DaFault(string da, string what) =>
        $"ObjectRepaired: A default appearance of the form (/DA), '{da}', is not written as page content is: {what}. No text is drawn by it" + LeftToTheViewer;

    private const string NoTf = "the operator Tf, which sets the font and the size of the text, does not come after a name and a number";
    private const string TooFar = "the size the operator Tf gives the text is further than 2147483647 from 0";
    private const string NoColour ="a colour operator does not come after exactly the numbers it takes (one for g, three for rg, four for k), each written as page content writes a number and no further than 2147483647 either way";

    /// <summary>
    /// A size that would be written as 0, which draws nothing, and a size below 0 are not drawn by. On main
    /// <c>0.00001 Tf</c> came out as <c>0 Tf</c> and <c>-5 Tf</c> as a size of 12.
    /// </summary>
    [Theory]
    [InlineData("/Helv 0.00001 Tf 0 g")]
    [InlineData("/Helv 0.00004 Tf 0 g")]
    [InlineData("/Helv .0099 Tf 0 g")]
    [InlineData("/Helv -5 Tf 0 g")]
    [InlineData("/Helv -0.001 Tf 0 g")]
    public static void ATextSizeThatCannotBeWrittenAsItIsIsLeftToTheViewer(string da) => IsLeftToTheViewer(OneField(da), NoSize, null);

    /// <summary>
    /// A default appearance that is not page content is a fault of the file. On main a colour operator without its
    /// numbers, or with too many, went into the drawing as it was.
    /// </summary>
    [Theory]
    [InlineData("/Helv NaN Tf 0 g", NoTf)]
    [InlineData("/Helv 1e1 Tf 0 g", NoTf)]
    [InlineData("/Helv Infinity Tf 0 g", NoTf)]
    // A size beyond what a reader has to read is a fault as such a number of a colour is (the second review).
    [InlineData("/Helv 99999999999 Tf 0 g", TooFar)]
    [InlineData("/Helv -99999999999 Tf 0 g", TooFar)]
    [InlineData("/Helv 2147483648 Tf 0 g", TooFar)]
    [InlineData("0 g /Helv 2147483647.5 Tf", TooFar)]
    [InlineData("/He(lv 99999999999 Tf 0 g", TooFar)]
    [InlineData("12 Tf 0 g", NoTf)]
    [InlineData("/Helv /Helv Tf 0 g", NoTf)]
    [InlineData("Helv 12 Tf 0 g", NoTf)]
    [InlineData("/Helv 12 Tf g", NoColour)]
    [InlineData("/Helv 12 Tf 0 0 g", NoColour)]
    [InlineData("/Helv 12 Tf 1 0 rg", NoColour)]
    [InlineData("/Helv 12 Tf 0 0 0 k", NoColour)]
    [InlineData("/Helv 12 Tf 0 0 0 0 0 K", NoColour)]
    [InlineData("/Helv 12 Tf 0", NoColour)]
    [InlineData("/Helv 12 Tf 0 g 5", NoColour)]
    [InlineData("0 /Helv 12 Tf 0 g", NoColour)]
    [InlineData("/Helv 12 Tf 1e0 g", NoColour)]
    [InlineData("/Helv 12 Tf 0 g 1.2.3 G", NoColour)]
    [InlineData("/Helv 12 Tf --1 g", NoColour)]
    // What stands where a colour has a number and is none that page content can have (the review of NUXPDF-86).
    [InlineData("/Helv 12 Tf NaN g", NoColour)]
    [InlineData("/Helv 12 Tf Infinity g", NoColour)]
    [InlineData("/Helv 12 Tf -Infinity g", NoColour)]
    [InlineData("/Helv 12 Tf 0 NaN 0 rg", NoColour)]
    [InlineData("/Helv 12 Tf 1e30 g", NoColour)]
    [InlineData("/Helv 12 Tf 5e-1 g", NoColour)]
    [InlineData("/Helv 12 Tf 1E0 g", NoColour)]
    [InlineData("/Helv 12 Tf 99999999999 g", NoColour)]
    [InlineData("/Helv 12 Tf 0 0 -2147483648 rg", NoColour)]
    [InlineData("/Helv 12 Tf /x g", NoColour)]
    [InlineData("NaN g /Helv 12 Tf", NoColour)]
    public static void ADefaultAppearanceThatIsNotPageContentIsAFaultOfTheFile(string da, string what) => IsLeftToTheViewer(OneField(da), NotOneFont, DaFault(da, what));

    /// <summary>
    /// What is page content and more than a font, a size and a colour is no fault, and is not drawn by either. On
    /// main a font name with a delimiter in it, which the resources can have, went into the drawing as it was and
    /// opened a string there.
    /// </summary>
    [Theory]
    [InlineData("/Helv 12 Tf 0 g 2 Tc")]
    [InlineData("/Helv 12 Tf 0 g /Helv 10 Tf")]
    [InlineData("/Helv 12 Tf 0 g 99999999999 Tc")]
    [InlineData("/Helv 12 Tf 0 g % a comment")]
    [InlineData("/Helv 12 Tf 2147483647 g 2 Tz")]
    [InlineData("0 g")]
    [InlineData("/He(lv 12 Tf 0 g")]
    [InlineData("/He%lv 12 Tf 0 g")]
    [InlineData("/He/lv 12 Tf 0 g")]
    [InlineData("/He[lv 12 Tf 0 g")]
    [InlineData("/He)lv 12 Tf 0 g")]
    [InlineData("/He<lv 12 Tf 0 g")]
    [InlineData("/He>lv 12 Tf 0 g")]
    [InlineData("/He]lv 12 Tf 0 g")]
    [InlineData("/He{lv 12 Tf 0 g")]
    [InlineData("/He}lv 12 Tf 0 g")]
    public static void ADefaultAppearanceOfMoreThanAFontASizeAndAColourIsNoFault(string da) =>
        IsLeftToTheViewer(OneField(da, fonts: "/Helv 5 0 R " + string.Concat("()<>[]{}/%".Select(delimiter => $"/He#{(int)delimiter:X2}lv 5 0 R "))), NotOneFont, null);

    /// <summary>
    /// The control: what is a font, a size and a colour is drawn by, with its tokens as the file has them, and the
    /// form is as sound as it was.
    /// </summary>
    [Theory]
    [InlineData("/Helv 12 Tf 0 g", "/Helv 12 Tf 0 g 1 0 0 1 2 6.64 Tm")]
    [InlineData("/Helv +12 Tf 0 g", "/Helv 12 Tf 0 g 1 0 0 1 2 6.64 Tm")]
    [InlineData("/Helv 012. Tf .5 g", "/Helv 12 Tf .5 g 1 0 0 1 2 6.64 Tm")]
    [InlineData("0 g /Helv 12.0 Tf", "0 g /Helv 12 Tf 1 0 0 1 2 6.64 Tm")]
    [InlineData("/Helv 12.0 Tf 0 g", "/Helv 12 Tf 0 g 1 0 0 1 2 6.64 Tm")]
    [InlineData("/Helv 012 Tf 0 g", "/Helv 12 Tf 0 g 1 0 0 1 2 6.64 Tm")]
    [InlineData("/Helv 12. Tf 0 g", "/Helv 12 Tf 0 g 1 0 0 1 2 6.64 Tm")]
    [InlineData("/Helv +0 Tf 0 g", "/Helv 12 Tf 0 g 1 0 0 1 2 6.64 Tm")]
    [InlineData("/Helv 0.0 Tf 0 g", "/Helv 12 Tf 0 g 1 0 0 1 2 6.64 Tm")]
    [InlineData("/Helv 00012.50 Tf 0 g", "/Helv 12.5 Tf 0 g 1 0 0 1 2 6.5 Tm")]
    [InlineData("0 G\n/Helv 12 Tf\t0 g 1.0 0 0 rg 0 0 0 1 k", "0 G /Helv 12 Tf 0 g 1.0 0 0 rg 0 0 0 1 k 1 0 0 1 2 6.64 Tm")]
    [InlineData("/Helv 12 Tf -.5 g 0. G", "/Helv 12 Tf -.5 g 0. G 1 0 0 1 2 6.64 Tm")]
    [InlineData("/Helv 0.01 Tf 0 g", "/Helv 0.01 Tf 0 g 1 0 0 1 2 9.9972 Tm")]
    [InlineData("/Helv -0 Tf 0 g", "/Helv 12 Tf 0 g 1 0 0 1 2 6.64 Tm")]
    [InlineData("/Helv 0 Tf 0 g", "/Helv 12 Tf 0 g 1 0 0 1 2 6.64 Tm")]
    [InlineData("/He#28lv 12 Tf 0 g", "/He#28lv 12 Tf 0 g 1 0 0 1 2 6.64 Tm")]
    public static void AFontASizeAndAColourAreDrawnByAsTheFileHasThem(string da, string drawn)
    {
        foreach (var options in new[] { new PdfOpenOptions(), Strict })
        {
            var doc = PdfDocument.Open(OneField(da, fonts: "/Helv 5 0 R /He#28lv 5 0 R"), options);
            doc.Form!["f"].SetValue("Shown");
            Equal($"/Tx BMC q 1 1 98 18 re W n BT {drawn} (Shown) Tj ET Q EMC", Appearance(doc.Form["f"].Dictionary), da + ":");
            True(!AsksViewers(doc) && doc.Warnings.Count == 0, "the field is drawn here and nothing is warned of");
            Equal("Shown", RoundTrip(doc).Form!["f"].Value);
        }
    }

    /// <summary>
    /// A default appearance of more than 1,000 bytes is not drawn by: what it says goes into the drawing of every
    /// field that has it. On main 300 fields that shared a megabyte of colours, or a font name of a megabyte that the
    /// resources had, took 2 gigabytes.
    /// </summary>
    [Fact]
    public static void ALongDefaultAppearanceCostsNoFieldWhatItWeighs()
    {
        Equal("/Tx BMC q 1 1 98 18 re W n BT /Helv 12 Tf 0 g 1 0 0 1 2 6.64 Tm (Shown) Tj ET Q EMC",
            Set(OneField("/Helv 12 Tf 0 g".PadRight(1000))), "1,000 bytes:");
        IsLeftToTheViewer(OneField("/Helv 12 Tf 0 g".PadRight(1001)), "'f': its default appearance (/DA) is longer than 1,000 bytes", null);
        static string? Set(byte[] file)
        {
            var doc = PdfDocument.Open(file);
            doc.Form!["f"].SetValue("Shown");
            Equal(0, doc.Warnings.Count, "warnings:");
            return Appearance(doc.Form["f"].Dictionary);
        }

        string name = new('F', 1 << 20);
        foreach (var (da, key) in new[] { ("/Helv 10 Tf " + string.Concat(Enumerable.Repeat("0 g ", 1 << 18)), "Helv"), ($"/{name} 10 Tf 0 g", name) })
        {
            var hostile = Fields(300, i => "f" + i, da, key);
            var cost = Cost(() => { foreach (var field in hostile.Form!.Fields) field.SetValue("Ada"); });
            True(cost.Seconds < 20 && cost.Bytes < 64 << 20, $"setting 300 fields with a default appearance of a megabyte took {cost.Seconds:0.0} s and {cost.Bytes >> 20} MB");
            True(AsksViewers(hostile) && hostile.Form!.Fields.All(field => field.Value == "Ada" && !field.Dictionary.ContainsKey("AP")), "every field has its value and is left to the viewer");
        }
    }

    // ---- a real number in an encoding -------------------------------------------------------------------

    /// <summary>
    /// A code in /Differences that is not a whole number: one reader cuts it and another rounds it, so nothing is
    /// drawn in the font. On main it was rounded to the even number: with <c>64.5 /B</c> the value ABCD was written
    /// as A@CD, and <c>-0.4 /B</c> put B at the code 0.
    /// </summary>
    [Theory]
    [InlineData("[64.5 /B]", "64.5")]
    [InlineData("[65.5 /B]", "65.5")]
    [InlineData("[-0.4 /B]", "-0.4")]
    [InlineData("[255.5 /B]", "255.5")]
    [InlineData("[300.25 /B]", "300.25")]
    [InlineData("[65 /B 97.001 /C 98.5 /D]", "97.001")]
    public static void ACodeOfAnEncodingThatIsNotAWholeNumberLeavesTheFontUndrawn(string differences, string code)
    {
        // The field is drawn in the built-in font for Helvetica (NUXPDF-141). On main it was left to the viewer.
        byte[] file = OneField("/Helv 12 Tf 0 g", $"/Encoding <</BaseEncoding /WinAnsiEncoding /Differences {differences}>>");
        string fault = $"The encoding of a font of the form, 'Helvetica', gives the code of a character as {code}, which is not a whole number (/Differences), so the codes of the names after it are not certain. No text is drawn in it"
            + ": SetValue draws a field that has it in the built-in font Arimo, and so does Flatten where such a field has a value and no drawing.";
        var doc = PdfDocument.Open(file);
        doc.Form!["f"].SetValue("Shown");
        Assert.Contains(" /NuxF 12 Tf ", Appearance(doc.Form["f"].Dictionary) ?? "nothing was drawn");
        True(!AsksViewers(doc), "nothing is left to the viewer");
        Equal("ObjectRepaired: " + fault, string.Join(" | ", doc.Warnings.Select(warning => warning.Kind + ": " + warning.Message)), "warnings:");
        var strict = PdfDocument.Open(file, Strict);
        Equal(fault + Advice, Assert.Throws<PdfFormatException>(() => strict.Form!["f"].SetValue("Shown")).Message, "the refusal:");
        Equal("old", strict.Form!["f"].Value, "the value after the refusal:");
        Equal("BT (old) Tj ET", Appearance(strict.Form["f"].Dictionary), "the drawing after the refusal:");
    }

    /// <summary>A whole number written with a decimal point is the code it says, and a number that is no code names none.</summary>
    [Theory]
    [InlineData("[66.0 /A 65.00 /B]", "(BA@)")]
    [InlineData("[35 /A 36.0 /B]", "(#$@)")]
    [InlineData("[256.0 /A -1.0 /B 99999999999 /B 4294967361 /B 4294967361.0 /B]", "(AB@)")]
    public static void AWholeNumberWrittenWithAPointIsThatCode(string differences, string written)
    {
        var doc = PdfDocument.Open(OneField("/Helv 12 Tf 0 g", $"/Encoding <</BaseEncoding /WinAnsiEncoding /Differences {differences}>>"), Strict);
        doc.Form!["f"].SetValue("AB@");
        Assert.Contains($" Tm {written} Tj", Appearance(doc.Form["f"].Dictionary) ?? "nothing was drawn");
        Equal(0, doc.Warnings.Count, "warnings:");
    }

    // ---- two fields of one name -------------------------------------------------------------------------

    /// <summary>
    /// A form of two widgets on one page, written by hand: the entries of each, the form's list of fields, and
    /// one more object (7), a parent for example. Object 8 is a drawing for a check box.
    /// </summary>
    private static byte[] TwoWidgets(string first, string second, string fields = "[4 0 R 6 0 R]", string seventh = "<<>>", string ninth = "<<>>") => RawPdf.Build("/Root 1 0 R",
        $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields {fields} /DA (/Helv 10 Tf 0 g) /DR <</Font <</Helv 5 0 R>>>>>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <<>> /Annots [4 0 R 6 0 R]>>",
        $"<</Type /Annot /Subtype /Widget /F 4 /Rect [0 0 100 20] /P 3 0 R {first}>>",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
        $"<</Type /Annot /Subtype /Widget /F 4 /Rect [0 30 100 50] /P 3 0 R {second}>>",
        seventh,
        RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 100 20]", Encoding.ASCII.GetBytes("0 0 5 5 re f")),
        ninth);

    private static string OneName(int entries, string name) =>
        $"The form has {entries} fields of the name '{name}', where a name is for one field. Those of one type are one field to a viewer and are read as one: PdfForm.Fields has it once, with the value of the first, and SetValue sets all of them.";

    /// <summary>The widgets of the page in their order: the value of each and the text it draws.</summary>
    private static string Shown(PdfDocument doc) => string.Join(" | ", doc.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve())
        .Select(widget => $"{(widget.Get("V") ?? widget.GetDict("Parent")?.Get("V")) switch { PdfString s => s.ToText(), PdfName n => "/" + n.Value, _ => "-" }}: " +
            $"{(Appearance(widget) is { } drawn ? Regex.Match(drawn, @"\((.*?)\) Tj").Groups[1].Value : widget.GetName("AS") is { } state ? "/" + state : "nothing")}"));

    /// <summary>
    /// Two entries of one name and type are one field: the value that is set is set in both and shown by both. On
    /// main the first got it, and the page showed the new value in one place and the old one in the other.
    /// </summary>
    [Theory]
    // Two entries of the form's list.
    [InlineData("/FT /Tx /T (n) /V (old) /RV (<p>old</p>)", "/FT /Tx /T (n) /V (old) /RV (<p>old</p>)", "[4 0 R 6 0 R]", "<<>>", "n")]
    // Two kids of one group.
    [InlineData("/FT /Tx /T (n) /V (old) /Parent 7 0 R", "/FT /Tx /T (n) /V (old) /Parent 7 0 R", "[7 0 R]", "<</T (g) /Kids [4 0 R 6 0 R]>>", "g.n")]
    // A kid of a group, and an entry whose own name has the dot.
    [InlineData("/FT /Tx /T (n) /V (old) /Parent 7 0 R", "/FT /Tx /T (g.n) /V (old)", "[7 0 R 6 0 R]", "<</T (g) /Kids [4 0 R]>>", "g.n")]
    // One of them takes its type from its parent.
    [InlineData("/T (n) /V (old) /Parent 7 0 R", "/FT /Tx /T (g.n) /V (other)", "[6 0 R 7 0 R]", "<</T (g) /FT /Tx /Kids [4 0 R]>>", "g.n")]
    public static void TwoFieldsOfOneNameAreSetAsOne(string first, string second, string fields, string seventh, string name)
    {
        byte[] file = TwoWidgets(first, second, fields, seventh);
        var doc = PdfDocument.Open(file);
        var form = doc.Form!;
        Equal(name, string.Join(",", form.Fields.Select(field => field.Name)), "the fields:");
        Equal(OneName(2, name), string.Join(" | ", doc.Warnings.Select(warning => warning.Message)), "warnings:");
        Equal(PdfWarningKind.ObjectRepaired, doc.Warnings[0].Kind);
        True(ReferenceEquals(form[name], form.Fields[0]) && ReferenceEquals(form.FindField(name), form.Fields[0]), "the name finds the field");
        // Until it is set, each entry keeps the value it has.
        Assert.StartsWith(second.Contains("other") ? "old: nothing | other: " : "old: nothing | old: ", Shown(doc) + " ");

        form[name].SetValue("new");
        Equal("new: new | new: new", Shown(doc), "set here:");
        True(!doc.Pages[0].Dictionary.GetArray("Annots")!.Items.Any(item => ((PdfDictionary)item.Resolve()).ContainsKey("RV")), "no entry keeps the styled text of the old value");
        byte[] saved = doc.ToArray();
        var back = PdfDocument.Open(saved);
        Equal("new: new | new: new", Shown(back), "saved and opened again:");
        Equal("new", back.Form![name].Value);
        back.Form.Flatten();
        Equal("new new", IndependentReader.TextOf(back.ToArray()).Trim(), "what another reader finds on the flattened page:");

        // With Strict the form is refused when it is first asked for, and each time after.
        var strict = PdfDocument.Open(file, Strict);
        for (int time = 0; time < 2; time++) Equal(OneName(2, name) + Advice, Assert.Throws<PdfFormatException>(() => strict.Form).Message);
    }

    [Fact]
    public static void EntriesOfOneNameThatAreNotSetKeepWhatEachOfThemShows()
    {
        // Two values under one name, neither drawn: Flatten draws each entry from its own value, and Value is the first's.
        var doc = PdfDocument.Open(TwoWidgets("/FT /Tx /T (n) /V (one)", "/FT /Tx /T (n) /V (two)"));
        Equal("one", doc.Form!["n"].Value);
        doc.Form.Flatten();
        Equal("one two", IndependentReader.TextOf(doc.ToArray()).Trim(), "what another reader finds on the flattened page:");
        // The value of one of them cannot be drawn: Flatten names the field, and nothing is changed.
        var omega = PdfDocument.Open(TwoWidgets("/FT /Tx /T (n) /V (one)", "/FT /Tx /T (n) /V <FEFF0633>"));
        Assert.Contains("'n': its text is in a script from right to left whose letters NuxPdf does not join (U+0633).", Assert.Throws<PdfNotSupportedException>(() => omega.Form!.Flatten()).Message);
        Equal("one: nothing | س: nothing", Shown(omega));

        // Each entry is drawn as it says itself: here the second in its own size, placed to the right.
        var styled = PdfDocument.Open(TwoWidgets("/FT /Tx /T (n)", "/FT /Tx /T (n) /DA (/Helv 8 Tf 1 0 0 rg) /Q 2"));
        styled.Form!["n"].SetValue("new");
        var drawn = styled.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => Appearance((PdfDictionary)item.Resolve())).ToList();
        Equal("/Tx BMC q 1 1 98 18 re W n BT /Helv 10 Tf 0 g 1 0 0 1 2 7.2 Tm (new) Tj ET Q EMC", drawn[0], "the first entry:");
        Equal("/Tx BMC q 1 1 98 18 re W n BT /Helv 8 Tf 1 0 0 rg 1 0 0 1 83.328 7.76 Tm (new) Tj ET Q EMC", drawn[1], "the second entry:");
    }

    [Fact]
    public static void CheckBoxesOfOneNameAreCheckedAsOneAndThreeEntriesAreOneWarning()
    {
        const string box = "/FT /Btn /T (agree) /V /Off /AS /Off /AP <</N <</Yes 8 0 R /Off 8 0 R>>>>";
        var doc = PdfDocument.Open(TwoWidgets(box, box.Replace("/Yes", "/On"), "[4 0 R 6 0 R 7 0 R]", "<</FT /Btn /T (agree) /V /Off>>"));
        var field = doc.Form!.Fields.Single();
        // The warning is there once the form has been read, and once however often it is asked for.
        Equal(OneName(3, "agree"), string.Join(" | ", doc.Warnings.Select(warning => warning.Message)), "warnings:");
        Equal("Yes,On", string.Join(",", field.States), "the states of every entry:");
        field.SetChecked(true);
        // Every box of the name is on, and each entry stores the state its own box shows: what is stored and what is
        // shown do not disagree. The review of NUXPDF-86 found the second box Off with /V /Yes.
        Equal("/Yes: /Yes | /On: /On", Shown(doc));
        True(field.IsChecked && field.Value == "Yes", "checked");
        Equal("Yes", ((PdfName)((PdfDictionary)doc.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items[2].Resolve()).Get("V")!).Value, "the entry without a widget:");
        // A state that is named and that not every box of the name has is refused, and nothing is changed.
        foreach (string state in new[] { "On", "Yes" })
        {
            string refusal = Assert.Throws<PdfNotSupportedException>(() => field.SetValue(state)).Message;
            Assert.StartsWith($"Field 'agree' cannot be set to the state '{state}': the file has several fields of this name, and the boxes of one of them have no such state", refusal);
            Equal("/Yes: /Yes | /On: /On", Shown(doc), "after the refusal:");
        }
        Assert.Throws<ArgumentException>(() => field.SetValue("Maybe"));
        field.SetChecked(false);
        Equal("/Off: /Off | /Off: /Off", Shown(doc));
        True(!field.IsChecked, "not checked");
        field.SetValue("Off");
        Equal("/Off: /Off | /Off: /Off", Shown(doc));

        // Boxes of one name that all have the state: it is set in every one, by its name or by checking.
        var alike = PdfDocument.Open(TwoWidgets(box, box));
        alike.Form!["agree"].SetValue("Yes");
        Equal("/Yes: /Yes | /Yes: /Yes", Shown(alike));
        alike.Form["agree"].SetChecked(false);
        alike.Form["agree"].SetChecked(true);
        Equal("/Yes: /Yes | /Yes: /Yes", Shown(alike));
    }

    /// <summary>
    /// A hundred thousand check boxes of one name, each with an "on" state of its own, are checked in time by their
    /// number. The review of NUXPDF-86 measured 108 seconds: the states were looked through for every entry.
    /// </summary>
    [Fact]
    public static void AHundredThousandCheckBoxesOfOneNameAreCheckedInTimeByTheirNumber()
    {
        const int count = 100_000;
        var doc = new PdfDocument();
        var page = doc.AddPage();
        var drawing = new PdfRef(PdfStream.Create(Encoding.ASCII.GetBytes("0 0 5 5 re f"), compress: false, new PdfDictionary { ["Type"] = new PdfName("XObject"), ["Subtype"] = new PdfName("Form"), ["BBox"] = new PdfArray(0, 0, 10, 10) }));
        var fields = new PdfArray(Enumerable.Range(0, count).Select(i => (PdfObject)new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["P"] = page.Ref, ["F"] = new PdfNumber(4), ["FT"] = new PdfName("Btn"), ["Rect"] = new PdfArray(50, 700, 60, 710),
            ["T"] = PdfString.FromText("same"), ["V"] = new PdfName("Off"), ["AS"] = new PdfName("Off"), ["AP"] = new PdfDictionary { ["N"] = new PdfDictionary { ["On" + i] = drawing, ["Off"] = drawing } },
        })));
        page.Dictionary["Annots"] = new PdfArray(fields.Items);
        doc.Catalog["AcroForm"] = new PdfRef(new PdfDictionary { ["Fields"] = fields });
        var opened = PdfDocument.Open(doc.ToArray());
        var field = opened.Form!.Fields.Single();
        var cost = Cost(() =>
        {
            field.SetChecked(true);
            Equal(count, field.States.Count, "states:");
            field.SetChecked(false);
            field.SetChecked(true);
            Assert.Throws<PdfNotSupportedException>(() => field.SetValue("On5"));
            Assert.Throws<ArgumentException>(() => field.SetValue("None"));
        });
        True(cost.Seconds < 30 && cost.Bytes < 1L << 30, $"checking {count} boxes of one name twice took {cost.Seconds:0.0} s of this thread and {cost.Bytes >> 20} MB");
        var boxes = opened.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items.Select(item => (PdfDictionary)item.Resolve()).ToList();
        Equal(count, boxes.Where((box, i) => box.GetName("V") == "On" + i && box.GetName("AS") == "On" + i).Count(), "boxes that are on and say so:");
        string none = Assert.Throws<ArgumentException>(() => field.SetValue("None")).Message;
        True(none.Length < 300 && none.EndsWith("On9, and 99990 more. (Parameter 'value')"), none);
    }

    /// <summary>The name of a doubled field is cut in the warning as in every message of a form: no file makes one without end.</summary>
    [Fact]
    public static void ALongNameThatIsThereTwiceIsCutInTheWarning()
    {
        static string Warned(int length)
        {
            string entry = $"/FT /Tx /T ({new string('N', length)}) /V (old)";
            var doc = PdfDocument.Open(TwoWidgets(entry, entry));
            Equal(1, doc.Form!.Fields.Count, "fields:");
            return doc.Warnings.Single().Message;
        }
        Equal(OneName(2, new string('N', 60)), Warned(60));
        Equal(OneName(2, new string('N', 60) + "..."), Warned(61));
        Equal(OneName(2, new string('N', 60) + "..."), Warned(5000));
    }

    [Fact]
    public static void FieldsOfOneNameAndDifferentTypesStayApartAndThoseWithoutANameAreNoDoubles()
    {
        // A text field and a check box: each is a field, the name finds the first, and neither is set with the other.
        var mixed = PdfDocument.Open(TwoWidgets("/FT /Tx /T (n) /V (old)", "/FT /Btn /T (n) /V /Off /AS /Off /AP <</N <</Yes 8 0 R>>>>"));
        Equal("Text,CheckBox", string.Join(",", mixed.Form!.Fields.Select(field => field.Type)));
        Equal(OneName(2, "n"), mixed.Warnings.Single().Message);
        mixed.Form["n"].SetValue("new");
        Equal("new: new | /Off: /Off", Shown(mixed));
        mixed.Form.Fields[1].SetChecked(true);
        Equal("new: new | /Yes: /Yes", Shown(mixed));

        // Entries without a name are not one field: each is set alone, and nothing is warned of.
        var nameless = PdfDocument.Open(TwoWidgets("/FT /Tx /V (old)", "/FT /Tx /V (old)"));
        Equal(2, nameless.Form!.Fields.Count, "fields without a name:");
        nameless.Form.Fields[1].SetValue("new");
        Equal("old: nothing | new: new", Shown(nameless));
        Equal(0, nameless.Warnings.Count, "warnings:");
        True(ReferenceEquals(nameless.Form.FindField(""), nameless.Form.Fields[0]), "the empty name finds the first of them, as it did");
    }

    /// <summary>
    /// Kids without a name of their own beside one that has a name are the field of their parent, by what the file
    /// itself says (ISO 32000-1, 12.7.3.2): they are set as one, and it is no fault.
    /// </summary>
    [Fact]
    public static void EntriesWithoutANameOfTheirOwnAreTheFieldAboveThemWithoutAWarning()
    {
        // The third kid has a name, which makes the other two fields and not widgets.
        byte[] file = TwoWidgets("/Parent 7 0 R", "/Parent 7 0 R", "[7 0 R]", "<</T (g) /FT /Tx /V (old) /Kids [4 0 R 6 0 R 9 0 R]>>", "<</T (x) /Parent 7 0 R /FT /Tx /V (apart)>>");
        foreach (var options in new[] { new PdfOpenOptions(), Strict })
        {
            var doc = PdfDocument.Open(file, options);
            Equal("g,g.x", string.Join(",", doc.Form!.Fields.Select(field => field.Name)), "the fields:");
            Equal(0, doc.Warnings.Count, "warnings:");
            doc.Form["g"].SetValue("new");
            Equal("new: new | new: new", Shown(doc));
            Equal("apart", doc.Form["g.x"].Value);
            // As on main: each of the two entries has the new value, and nothing else of the file is changed.
            var back = PdfDocument.Open(doc.ToArray());
            True(back.Pages[0].Dictionary.GetArray("Annots")!.Items.All(item => ((PdfDictionary)item.Resolve()).GetText("V") == "new"), "each kid has the new value");
            Equal("new,apart", string.Join(",", back.Form!.Fields.Select(field => field.Value)));
            // The value is the field's, which is the parent: a reader that asks the parent still finds the old one.
            var parent = (PdfDictionary)back.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items[0].Resolve();
            KnownDefect.Expect("NUXPDF-69", "a value set through kids without a name of their own is the value of the named field above them", () => Assert.Equal("new", parent.GetText("V")));
            Equal("old", parent.GetText("V"), "the parent's value, until then:");
        }
    }

    /// <summary>
    /// Setting a field changes no value that was not named: a field of another name beneath the same parent keeps
    /// what it had, and what it had none of. The second review of NUXPDF-86 found both changed by a step that stored
    /// the value in the parent; the step was taken out.
    /// </summary>
    [Fact]
    public static void SettingEntriesWithoutANameChangesNoFieldOfAnotherName()
    {
        // The parent has no value: the named kid has none before, and none after.
        var none = PdfDocument.Open(TwoWidgets("/Parent 7 0 R", "/Parent 7 0 R", "[7 0 R]", "<</T (g) /FT /Tx /Kids [4 0 R 6 0 R 9 0 R]>>", "<</T (x) /Parent 7 0 R /FT /Tx>>"));
        string? before = none.Form!["g.x"].Value;
        none.Form["g"].SetValue("new");
        Equal(before, PdfDocument.Open(none.ToArray()).Form!["g.x"].Value, "a named kid of a parent without a value:");
        True(!((PdfDictionary)none.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items[0].Resolve()).ContainsKey("V"), "the parent is given no value");

        // A named kid without a value of its own takes the parent's, as it did: the parent is not touched.
        var below = PdfDocument.Open(TwoWidgets("/Parent 7 0 R /V (own) /RV (<p>own</p>)", "/Parent 7 0 R", "[7 0 R]", "<</T (g) /FT /Tx /V (old) /RV (<p>old</p>) /Kids [4 0 R 6 0 R 9 0 R]>>", "<</T (x) /Parent 7 0 R /FT /Tx>>"));
        Equal("old", below.Form!["g.x"].Value, "the named kid before:");
        below.Form["g"].SetValue("new");
        Equal("new: new | new: new", Shown(below));
        Equal("old", PdfDocument.Open(below.ToArray()).Form!["g.x"].Value, "the named kid after:");
        var above = (PdfDictionary)below.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items[0].Resolve();
        True(above.GetText("V") == "old" && above.GetText("RV") == "<p>old</p>", "the parent is as it was");
        True(below.Pages[0].Dictionary.GetArray("Annots")!.Items.All(item => !((PdfDictionary)item.Resolve()).ContainsKey("RV")), "the styled text of the old value is gone from what was set");
    }

    // ---- what a hostile file costs ----------------------------------------------------------------------

    private static (double Seconds, long Bytes) Cost(Action work)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        double started = ThreadCpu.Seconds(); // the processor time of this thread: a busy machine does not lengthen it
        work();
        return (ThreadCpu.Seconds() - started, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>A form of so many text fields on one page, each a widget, with the names given.</summary>
    private static PdfDocument Fields(int count, Func<int, string> name, string da = "/Helv 10 Tf 0 g", string fontKey = "Helv")
    {
        var doc = new PdfDocument();
        var page = doc.AddPage();
        var fields = new PdfArray(Enumerable.Range(0, count).Select(i => (PdfObject)new PdfRef(new PdfDictionary
        {
            ["Type"] = new PdfName("Annot"), ["Subtype"] = new PdfName("Widget"), ["P"] = page.Ref, ["F"] = new PdfNumber(4), ["FT"] = new PdfName("Tx"),
            ["Rect"] = new PdfArray(50, 700 - i % 30 * 22, 250, 720 - i % 30 * 22), ["T"] = PdfString.FromText(name(i)),
        })));
        page.Dictionary["Annots"] = new PdfArray(fields.Items);
        var font = new PdfDictionary { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica"), ["Encoding"] = new PdfName("WinAnsiEncoding") };
        doc.Catalog["AcroForm"] = new PdfRef(new PdfDictionary
        {
            ["Fields"] = fields, ["DA"] = new PdfString(Encoding.ASCII.GetBytes(da)), ["DR"] = new PdfDictionary { ["Font"] = new PdfDictionary { [fontKey] = new PdfRef(font) } },
        });
        return PdfDocument.Open(doc.ToArray());
    }

    /// <summary>
    /// A hundred thousand fields of one name are one field: reading the form, setting the field through every way
    /// there is to reach it, and saving take time and memory by the number of entries, not by its square. The bounds
    /// are far above what the work takes (about 3 seconds and 1 gigabyte) and far below the square.
    /// </summary>
    [Fact]
    public static void AHundredThousandFieldsOfOneNameAreSetAsOneInTimeByTheirNumber()
    {
        const int count = 100_000;
        var doc = Fields(count, _ => "same");
        byte[] saved = [];
        var cost = Cost(() =>
        {
            var form = doc.Form!;
            Equal(1, form.Fields.Count, "fields:");
            foreach (var field in form.Fields) field.SetValue("Ada");
            Equal("Ada", form.FindField("same")!.Value);
            saved = doc.ToArray();
        });
        True(cost.Seconds < 120 && cost.Bytes < 6L << 30, $"reading, setting and saving {count} fields of one name took {cost.Seconds:0.0} s and {cost.Bytes >> 20} MB");
        Equal(OneName(count, "same"), doc.Warnings.Single().Message);
        var entries = PdfDocument.Open(saved).Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items.Select(item => (PdfDictionary)item.Resolve()).ToList();
        Equal(count, entries.Count(entry => entry.GetText("V") == "Ada" && Appearance(entry)!.Contains("(Ada) Tj")), "entries that have the value and show it:");

        // Twenty thousand names, each twice: the warnings stop at a thousand and one, and a name is found at once,
        // however many names are asked for.
        const int names = 20_000;
        var pairs = Fields(2 * names, i => "n" + i / 2);
        var read = Cost(() =>
        {
            Equal(names, pairs.Form!.Fields.Count, "fields:");
            for (int time = 0; time < 50; time++)
                for (int i = 0; i < names; i++) True(pairs.Form.FindField("n" + i) is not null && pairs.Form.FindField("m" + i) is null, "found");
        });
        True(read.Seconds < 60 && read.Bytes < 1L << 30, $"reading {names} names that are each there twice, and asking for two million names, took {read.Seconds:0.0} s and {read.Bytes >> 20} MB");
        Equal(1001, pairs.Warnings.Count, "warnings:");
        Equal(PdfWarningKind.WarningsOmitted, pairs.Warnings[^1].Kind);
    }

    /// <summary>
    /// Entries of one name that share one list of widgets: the list is gone through once when the field is set, not
    /// once for each entry, which for 1,000 entries would be a million drawings and some 9 gigabytes.
    /// </summary>
    [Fact]
    public static void AListOfWidgetsThatEntriesOfOneNameShareIsDrawnOnce()
    {
        const int count = 1000;
        var objects = new List<string>
        {
            $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{string.Join(' ', Enumerable.Range(0, count).Select(i => 6 + i + " 0 R"))}] /DA (/Helv 10 Tf 0 g) /DR <</Font <</Helv 5 0 R>>>>>>>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources <<>> /Annots 4 0 R>>",
            $"[{string.Join(' ', Enumerable.Range(0, count).Select(i => 6 + count + i + " 0 R"))}]",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
        };
        objects.AddRange(Enumerable.Repeat("<</T (same) /FT /Tx /Kids 4 0 R>>", count));
        objects.AddRange(Enumerable.Repeat("<</Type /Annot /Subtype /Widget /F 4 /Rect [0 0 100 20]>>", count));
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
        var cost = Cost(() => doc.Form!["same"].SetValue("Ada"));
        True(cost.Seconds < 30 && cost.Bytes < 512 << 20, $"setting {count} entries that share {count} widgets took {cost.Seconds:0.0} s and {cost.Bytes >> 20} MB");
        var widgets = doc.Pages[0].Dictionary.GetArray("Annots")!.Items.Select(item => (PdfDictionary)item.Resolve()).ToList();
        Equal(count, widgets.Count(widget => Appearance(widget)?.Contains("(Ada) Tj") == true), "widgets that show the value:");
        Equal(count, doc.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items.Count(item => ((PdfDictionary)item.Resolve()).GetText("V") == "Ada"), "entries that have the value:");
    }

    /// <summary>A field tree that is deep, or goes round in a circle, is read in no time: no deeper than 100 levels, and each entry once.</summary>
    [Fact]
    public static void ADeepFieldTreeAndOneThatGoesRoundAreReadAtOnce()
    {
        const int depth = 50_000;
        var objects = new List<string> { "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R 4 0 R]>>>>", "<</Type /Pages /Kids [3 0 R] /Count 1>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 200]>>" };
        // Each entry is the parent of the next, and the last of the first.
        for (int i = 0; i < depth; i++) objects.Add($"<</T (a) /FT /Tx /Kids [{(i == depth - 1 ? 4 : 5 + i)} 0 R {(i == depth - 1 ? 4 : 5 + i)} 0 R]>>");
        var deep = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
        var cost = Cost(() => Equal(0, deep.Form!.Fields.Count, "fields of a tree that is too deep:"));
        True(cost.Seconds < 10 && cost.Bytes < 64 << 20, $"a tree {depth} deep took {cost.Seconds:0.0} s and {cost.Bytes >> 20} MB");

        // A circle of two with a field in it: the field is there once, under the name the first way to it gives.
        var round = PdfDocument.Open(TwoWidgets("/T (a) /Kids [6 0 R 7 0 R] /Parent 6 0 R", "/T (b) /Kids [4 0 R 7 0 R] /Parent 4 0 R", "[4 0 R 6 0 R 4 0 R]", "<</T (leaf) /FT /Tx /Parent 4 0 R /V (old)>>"));
        Equal("a.b.leaf", string.Join(",", round.Form!.Fields.Select(field => field.Name)));
        round.Form["a.b.leaf"].SetValue("new");
        Equal("new", round.Form["a.b.leaf"].Value);
        Equal(0, round.Warnings.Count, "warnings:");
    }
}

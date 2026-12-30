using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// The font a program gives a form for the values that the fonts of its fields cannot write (NUXPDF-283): SetValue and Flatten draw a Japanese or Thai
/// name in it, and the built-in font still stands in for the rest. The fonts here have a few characters that look like Latin letters.
/// </summary>
public static class FormFontTests
{
    private const string Helvetica = "/Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding";
    private const string Tanaka = "田中", Somchai = "สมชาย";

    private static PdfFontFamily Family(string name, string characters, int permission = 0)
    {
        byte[] font = TestFonts.WithCharacters(TestFonts.BuiltIn("Arimo-Regular"), name, characters);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(HostileFiles.TableOf(font, "OS/2").Offset + 8), (ushort)permission);
        return new PdfFontFamily(PdfFontFace.FromBytes(font));
    }

    private static readonly PdfFontFamily Japan = Family("Japan", " 田中太郎、。一二三"), Siam = Family("Siam", " สมชายที่ป่ผู้ปี"), Ascii = Family("Plain", string.Concat(Enumerable.Range(32, 95).Select(c => (char)c)) + "Ж田");

    /// <summary>A form with the fields "f" and "g" on one page.</summary>
    private static byte[] Form(string field = "/FT /Tx", string font = Helvetica, string da = "/F 10 Tf 0 0 1 rg", string rect = "20 100 280 120", string g = "/FT /Tx", string more = "null") => RawPdf.Build("/Root 1 0 R", [
        "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R 6 0 R] /DR <</Font <</F 5 0 R>>>>>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Resources <<>> /Annots [4 0 R 6 0 R]>>",
        $"<</Type /Annot /Subtype /Widget /T (f) /F 4 /Rect [{rect}] /DA ({da}) /P 3 0 R {field}>>",
        $"<</Type /Font {font}>>",
        $"<</Type /Annot /Subtype /Widget /T (g) /F 4 /Rect [20 20 280 40] /DA (/F 9 Tf 0 g) /P 3 0 R {g}>>",
        more]);

    private static PdfDocument Open(PdfFontFamily? font, byte[]? file = null)
    {
        var doc = PdfDocument.Open(file ?? Form());
        doc.Form.Font = font;
        return doc;
    }

    private static string? Drawn(PdfDocument doc, string name = "f") =>
        doc.Form[name].Dictionary.GetDict("AP")?.Get("N")?.Resolve() is PdfStream stream ? Encoding.Latin1.GetString(stream.Decode()) : null;
    private static PdfDictionary? FormFonts(PdfDocument doc) => doc.Catalog.GetDict("AcroForm")!.GetDict("DR")?.GetDict("Font");
    private static string? Da(PdfDocument doc, string name = "f") => (doc.Form[name].Dictionary.Get("DA") as PdfString)?.ToText();
    private static bool AsksViewers(PdfDocument doc) => doc.Catalog.GetDict("AcroForm")!.Get("NeedAppearances") is PdfBool { Value: true };
    private static string NameOf(PdfDictionary font) => font.GetName("BaseFont")!.Split('+')[^1].Replace("-Regular", "", StringComparison.Ordinal);

    /// <summary>The fonts that the drawing of a field names, in the order of the text, each with what it writes: read from the saved file by its /ToUnicode.</summary>
    private static string Shown(PdfDocument doc, string name = "f")
    {
        var again = RoundTrip(doc);
        // A field that NuxPdf makes has its place apart from it.
        var field = again.Form[name].Dictionary;
        var drawing = (PdfStream)((field.GetArray("Kids")?[0].Resolve() as PdfDictionary ?? field).GetDict("AP")!.Get("N")!.Resolve());
        return Read(drawing);
    }

    private static string Read(PdfStream drawing)
    {
        var fonts = drawing.Dictionary.GetDict("Resources")!.GetDict("Font")!;
        var all = new StringBuilder();
        Dictionary<string, string> map = [];
        foreach (Match m in Regex.Matches(Encoding.Latin1.GetString(drawing.Decode()), @"/(\S+) (\S+) Tf|<([0-9A-F]*)> Tj"))
            if (m.Groups[1].Success)
            {
                var font = fonts.GetDict(m.Groups[1].Value)!;
                map = Regex.Matches(Encoding.Latin1.GetString(((PdfStream)font.Get("ToUnicode")!.Resolve()).Decode()), "<(....)> <([0-9A-F]+)>")
                    .ToDictionary(one => one.Groups[1].Value, one => Encoding.BigEndianUnicode.GetString(Convert.FromHexString(one.Groups[2].Value)));
                all.Append(all.Length > 0 ? " | " : "").Append(NameOf(font)).Append(": ");
            }
            else foreach (string code in m.Groups[3].Value.Chunk(4).Select(code => new string(code))) all.Append(map[code]);
        return all.ToString();
    }

    [Fact]
    public static void ANameInJapaneseOrThaiIsDrawnInTheFontOfTheProgram()
    {
        var doc = Open(Japan.WithFallback(Siam));
        doc.Form["f"].SetValue(Tanaka);
        doc.Form["g"].SetValue(Somchai);
        Equal(0, doc.Warnings.Count, "warnings:");
        True(!AsksViewers(doc), "no viewer is asked to draw the fields");
        Equal("Japan: 田中", Shown(doc));
        Equal("Siam: สมชาย", Shown(doc, "g"));
        True(Regex.IsMatch(Drawn(doc)!, @"BT 0 0 1 rg 1 0 0 1 2 7.2 Tm /NuxF 10 Tf <[0-9A-F]{8}> Tj"), "in the size and the colour of the field: " + Drawn(doc));
        // A viewer that draws the field anew finds the font in the form, by the name the field gives.
        Equal("0 0 1 rg /NuxF-Own-JapanRegular 10 Tf", Da(doc));
        Equal("Japan", NameOf(FormFonts(doc)!.GetDict("NuxF-Own-JapanRegular")!));

        // With a value of plain letters all is as it was.
        doc.Form["f"].SetValue("Ann");
        Equal("/F 10 Tf 0 0 1 rg", Da(doc));
        Equal("F NuxF-Own-SiamRegular", string.Join(' ', FormFonts(doc)!.Entries.Keys));
        // And without the font it is as it always was: stored, with a warning that names what helps.
        doc.Form.Font = null;
        doc.Form["f"].SetValue(Tanaka);
        Equal(null, Drawn(doc));
        True(AsksViewers(doc), "the viewer is asked");
        Assert.Contains("the built-in font Arimo has no character U+7530", Assert.Single(doc.Warnings).Message);
        Assert.Contains("give the form a font that has its characters (PdfForm.Font)", doc.Warnings[0].Message);
    }

    /// <summary>The first font that writes the whole value draws it: the field's own, then each of the program, then the built-in one. Only then are they mixed.</summary>
    [Theory]
    [InlineData("Ann", null)]
    [InlineData("田 Ann Ж", "Plain: 田 Ann Ж")]
    [InlineData("Ann Ж", "Plain: Ann Ж")]
    [InlineData("Łukasz Ж", "Arimo: Łukasz Ж")]
    [InlineData("中 Ann", "Japan: 中  | Plain: Ann")]            // the first has no European letters
    [InlineData("田中 สมชาย", "Japan: 田中  | Siam: สมชาย")]
    [InlineData("中 Łu สม中", "Japan: 中  | Arimo: Ł | Plain: u | Japan:   | Siam: สม | Japan: 中")]
    public static void TheFirstFontThatHasAllOfTheValueDrawsIt(string value, string? shown)
    {
        var doc = Open(Japan.WithFallback(Siam, Ascii));
        doc.Form["f"].SetValue(value);
        Equal(0, doc.Warnings.Count, "warnings:");
        if (shown is null) Assert.Contains("(Ann) Tj", Drawn(doc)); else Equal(shown, Shown(doc));
        // Flatten chooses in the same way for a value that another program left without a drawing.
        if (shown is null) return;
        var left = PdfDocument.Open(Form($"/FT /Tx /V <FEFF{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(value))}>"));
        left.Form.Font = Japan.WithFallback(Siam, Ascii);
        left.Form.Flatten();
        Equal(shown, Read(Stamps(RoundTrip(left)).Single()));
    }

    private static IEnumerable<PdfStream> Stamps(PdfDocument doc) =>
        doc.Pages[0].Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values.Select(drawing => (PdfStream)drawing.Resolve());

    [Fact]
    public static void AFormLeftToTheViewerIsFlattenedInTheFont()
    {
        var doc = PdfDocument.Open(Form());
        doc.Form["f"].SetValue(Tanaka);
        doc.Form["g"].SetValue("Ann");
        var again = RoundTrip(doc);
        Assert.Contains("the built-in font Arimo has no character U+7530", Assert.Throws<PdfNotSupportedException>(again.Form.Flatten).Message);
        // One field that still cannot be drawn refuses all, and leaves nothing behind.
        again.Reproducible = true;
        byte[] before = again.ToArray();
        again.Form.Font = Japan;
        again.Form["g"].Dictionary.SetText("V", "مرحبا");
        again.Form["g"].Dictionary.Remove("AP");
        Assert.Contains("right to left", Assert.Throws<PdfNotSupportedException>(again.Form.Flatten).Message);
        True(!Encoding.Latin1.GetString(again.ToArray()).Contains("Japan", StringComparison.Ordinal), "nothing of the font is in the file");
        again.Form["g"].SetValue("Ann");
        again.Form.Flatten();
        Assert.Contains("Japan: 田中", Stamps(RoundTrip(again)).Where(one => one.Dictionary.GetDict("Resources")?.GetDict("Font")?.GetDict("NuxF") is not null).Select(Read));
        Equal(0, again.Warnings.Count, "warnings:");
        True(before.Length > 0, "saved");
    }

    /// <summary>
    /// A font of the form that may show other things than letters keeps its value undrawn, as before. A composite font, as forms from East Asia have, is one of letters unless
    /// its name says otherwise.
    /// </summary>
    [Theory]
    [InlineData("/Subtype /Type0 /BaseFont /KozMinPro-Regular-Acro /Encoding /UniJIS-UCS2-H", "Japan: 田中")]
    [InlineData("/Subtype /Type0 /BaseFont /Quuxly-Bold /Encoding /Identity-H /DescendantFonts [<</Type /Font /Subtype /CIDFontType2 /FontDescriptor <</Flags 4>>>>]", "Japan-Bold: 田中")]
    [InlineData("/Subtype /Type0 /BaseFont /Quuxly /Encoding /Identity-H /DescendantFonts [null 7]", "Japan: 田中")]
    [InlineData("/Subtype /Type0 /BaseFont /Quuxly /Encoding /Identity-H /DescendantFonts 7", "Japan: 田中")]
    [InlineData("/Subtype /Type0 /BaseFont /ABCDEF+Wingdings-Regular /Encoding /Identity-H", null)]
    [InlineData("/Subtype /TrueType /BaseFont /Quuxly /FontDescriptor <</Flags 4>>", null)]
    [InlineData("/Subtype /Type1 /BaseFont /ZapfDingbats", null)]
    [InlineData("/Subtype /Type3 /BaseFont /Helvetica", null)]
    public static void AFontThatMayBeOneOfSymbolsHasNoOtherInItsPlace(string font, string? shown)
    {
        var family = new PdfFontFamily(Japan.Regular, PdfFontFace.FromBytes(TestFonts.WithCharacters(TestFonts.BuiltIn("Arimo-Bold"), "Japan", Tanaka, "Bold")));
        foreach (bool flatten in new[] { false, true })
        {
            var doc = Open(family, Form(flatten ? "/FT /Tx /V <FEFF75304E2D>" : "/FT /Tx", font));
            if (flatten && shown is null) { Throws<PdfNotSupportedException>(doc.Form.Flatten); continue; }
            if (flatten) doc.Form.Flatten(); else doc.Form["f"].SetValue(Tanaka);
            if (shown is null) { Equal(null, Drawn(doc)); Equal(PdfWarningKind.FieldNotDrawn, Assert.Single(doc.Warnings).Kind); }
            else { Equal(shown, flatten ? Read(Stamps(RoundTrip(doc)).Single()) : Shown(doc)); Equal(0, doc.Warnings.Count, "warnings:"); }
        }
    }

    /// <summary>The built-in font takes no composite font's place by itself, but it is the last of several: also where the text begins in it, and where it has all of it.</summary>
    [Theory]
    [InlineData("Łukasz 田中", "Arimo: Łukasz | Japan:  田中")]
    [InlineData("田中 Łukasz", "Japan: 田中  | Arimo: Łukasz")]
    [InlineData("Ł", "Arimo: Ł")]
    public static void AFormWithACompositeFontHasTheBuiltInFontForWhatTheProgramsLacks(string value, string shown)
    {
        var doc = Open(Japan, Form(font: "/Subtype /Type0 /BaseFont /KozMinPro-Regular-Acro /Encoding /UniJIS-UCS2-H"));
        doc.Form["f"].SetValue(Tanaka);
        doc.Form["f"].SetValue(value);
        Equal((value, shown, 0), (doc.Form["f"].Value, Shown(doc), doc.Warnings.Count));
        // A viewer finds the font that the text begins in when somebody changes it.
        string key = Regex.Match(Da(doc)!, @"/(\S+) \S+ Tf").Groups[1].Value;
        Equal(shown.Split(':')[0], NameOf(FormFonts(RoundTrip(doc))!.GetDict(key)!));
        // And with another value the font goes, as it does from any form.
        doc.Form["f"].SetValue("");
        Equal("F", string.Join(' ', FormFonts(doc)!.Entries.Select(entry => entry.Key)));
        doc.Form["f"].SetValue(value);
        doc.Form.Flatten();
        Equal(shown, string.Join(' ', Stamps(RoundTrip(doc)).Select(Read)));
    }

    /// <summary>A font of a collection is read when it is first needed. Where its file has gone by then, SetValue throws, and the field has the value and the drawing it had.</summary>
    [Fact]
    public static void AFontThatCannotBeReadAnyMoreChangesNothing()
    {
        string file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".ttf");
        try
        {
            File.WriteAllBytes(file, TestFonts.WithCharacters(TestFonts.BuiltIn("Arimo-Regular"), "Gone", Tanaka));
            var doc = Open(null);
            doc.Form["f"].SetValue("Ann");
            string? before = Drawn(doc);
            doc.Form.Font = new PdfFontCollection().AddFile(file).GetFamily("Gone");
            File.Delete(file);
            Throws<IOException>(() => doc.Form["f"].SetValue(Tanaka));
            Equal(("Ann", before, 0), (doc.Form["f"].Value, Drawn(doc), doc.Warnings.Count));
            doc.Form.Font = Japan;
            doc.Form["f"].SetValue(Tanaka);
            Equal("Japan: 田中", Shown(doc));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public static void AFontThatForbidsEditingIsUsedByFlattenAlone()
    {
        var guarded = Family("Guarded", Tanaka, permission: 4);
        var doc = Open(guarded);
        doc.Form["f"].SetValue(Tanaka);
        Equal(null, Drawn(doc));
        Assert.Contains("The font Guarded-Regular was not used: it says that it may not be embedded in a document that is edited", Assert.Single(doc.Warnings).Message);
        doc.Form.Flatten();
        Equal("Guarded: 田中", Read(Stamps(RoundTrip(doc)).Single()));
        Equal(0, doc.Warnings.Count, "warnings at the end:");
        // Another font of the program is used instead.
        doc = Open(guarded.WithFallback(Japan));
        doc.Form["f"].SetValue(Tanaka);
        Equal("Japan: 田中", Shown(doc));
    }

    [Theory]
    [InlineData("/FT /Tx /Ff 4096", "20 60 60 120", "中中中中中中中 一二", 2)]          // several lines, wrapped between any two characters
    [InlineData("/FT /Tx /Ff 16777216 /MaxLen 4", "20 100 280 120", Tanaka, 2)]       // a box for each character
    [InlineData("/FT /Tx /Q 2 /MK <</R 90>>", "20 20 40 180", Tanaka, 1)]             // turned, and from the right
    [InlineData("/FT /Ch /Ff 131072 /Opt [[(a) <FEFF75304E2D>] (b)]", "20 100 280 120", "a", 1)]
    [InlineData("/FT /Ch /Opt [[(a) <FEFF75304E2D>] (b) <FEFF592A90CE>]", "20 60 280 120", "b", 3)]
    public static void EveryKindOfFieldThatShowsTextIsDrawn(string field, string rect, string value, int texts)
    {
        foreach (bool flatten in new[] { false, true })
        {
            var doc = Open(Japan, Form(field, rect: rect));
            doc.Form["f"].SetValue(value);
            Equal(0, doc.Warnings.Count, "warnings:");
            string drawn = Drawn(doc)!;
            Equal(texts, Regex.Count(drawn, @" Tm "), drawn);
            if (!flatten) { Assert.Contains("Japan: ", Shown(doc)); continue; }
            doc.Form["f"].Dictionary.Remove("AP");
            doc.Form.Flatten();
            Equal(drawn, Encoding.Latin1.GetString(Stamps(RoundTrip(doc)).Single().Decode()), "Flatten draws it as SetValue does:");
        }
    }

    /// <summary>The text is as wide as the fonts that draw it say, one after the other: in a narrow field it is made smaller, and from the right it ends where it should.</summary>
    [Fact]
    public static void AValueInSeveralFontsIsMeasuredInThem()
    {
        var doc = Open(Japan.WithFallback(Siam), Form("/FT /Tx /Q 2", da: "/F 0 Tf 0 g", rect: "20 100 60 120"));
        doc.Form["f"].SetValue("田中田中 สมชาย");
        double wide = new PdfFont(Japan.Regular, 1).MeasureWidth("田中田中 ") + new PdfFont(Siam.Regular, 1).MeasureWidth(Somchai);
        var m = Regex.Match(Drawn(doc)!, @"Tm /NuxF (\S+) Tf");
        double size = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        True(wide * size <= 36 && wide * (size + 0.02) > 36, $"as large as there is room: {size} for {wide}");
        double x = double.Parse(Regex.Match(Drawn(doc)!, @"1 0 0 1 (\S+) ").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Near(38, x + wide * size, "the end of the text:");
        // Each change of font names the size too.
        Equal(2, Regex.Count(Drawn(doc)!, $@"/NuxF1? {Regex.Escape(m.Groups[1].Value)} Tf <"), Drawn(doc)!);
    }

    /// <summary>Drawings in several fonts share their resources only where the fonts are the same.</summary>
    [Fact]
    public static void EachFieldHasTheFontsOfItsOwnValue()
    {
        var doc = Open(Japan.WithFallback(Siam, Ascii));
        doc.Form["f"].SetValue("中 สม");
        doc.Form["g"].SetValue("中 Ann");
        Equal("Japan: 中  | Siam: สม", Shown(doc));
        Equal("Japan: 中  | Plain: Ann", Shown(doc, "g"));
    }

    /// <summary>A file that was filled in once and is filled in again: the font of the second time has other characters, so the first keeps its name in the form.</summary>
    [Fact]
    public static void FilledInASecondTimeTheFontsDoNotTakeEachOthersPlace()
    {
        var first = Open(Japan);
        first.Form["f"].SetValue(Tanaka);
        var second = PdfDocument.Open(first.ToArray());
        second.Form.Font = Japan;
        second.Form["g"].SetValue("太郎");
        Equal("0 g /NuxF-Own-JapanRegular-2 9 Tf", Da(second, "g"));
        var third = RoundTrip(second);
        Equal("Japan: 田中", Shown(third));
        Equal("Japan: 太郎", Shown(third, "g"));
        foreach (var (key, character) in new[] { ("NuxF-Own-JapanRegular", "<7530>"), ("NuxF-Own-JapanRegular-2", "<592A>") })
            Assert.Contains(character, Encoding.Latin1.GetString(((PdfStream)FormFonts(third)!.GetDict(key)!.Get("ToUnicode")!.Resolve()).Decode()));
        // A name that a hostile or a strange form has for something else is not taken either.
        var strange = Open(Japan, Form(more: "null"));
        FormFonts(strange)!["NuxF-Own-JapanRegular"] = new PdfNumber(7);
        strange.Form["f"].SetValue(Tanaka);
        Equal("0 0 1 rg /NuxF-Own-JapanRegular-2 10 Tf", Da(strange));
    }

    [Fact]
    public static void TheValueSurvivesAnImportIntoAnotherForm()
    {
        var target = Open(Siam);
        target.Form["f"].SetValue(Somchai);
        var source = Open(Japan.WithFallback(Siam));
        source.Form["f"].SetValue("田中 สมชาย");
        source.Form["g"].SetValue(Somchai);
        target.ImportPages(source);
        Equal("Siam: สมชาย", Shown(target));
        Equal("Japan: 田中  | Siam: สมชาย", Shown(target, "f_2"));
        Equal("Siam: สมชาย", Shown(target, "g_2"));
        target.Form["f_2"].SetValue("Ann");
        Equal("/F 10 Tf 0 0 1 rg", Da(target, "f_2"));
        target.Form.Flatten();
        True(target.Form.Fields.Count == 0, "the form is gone");
        Equal("Siam: สมชาย, Siam: สมชาย", string.Join(", ", RoundTrip(target).Pages.SelectMany(page => page.Dictionary.GetDict("Resources")!.GetDict("XObject")!.Entries.Values)
            .Select(drawing => (PdfStream)drawing.Resolve()).Where(drawing => drawing.Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict("NuxF") is not null).Select(Read)));
    }

    /// <summary>
    /// A font that a field was just filled in with is made when the document is saved. Until then its name in the form is taken all the same: an imported field
    /// that was filled in with the same font has other characters of it. So also for the built-in font, and in a form that itself came by an import.
    /// </summary>
    [Theory]
    [InlineData(false, "田中", "太郎", "NuxF-Own-JapanRegular")]
    [InlineData(true, "田中", "太郎", "NuxF-Own-JapanRegular")]
    [InlineData(false, "Łucja", "Жанна", "NuxF-Arimo")]
    [InlineData(true, "Łucja", "Жанна", "NuxF-Arimo")]
    public static void AnImportDoesNotTakeThePlaceOfAFontThatIsNotSavedYet(bool cameByImport, string ours, string theirs, string key)
    {
        var source = Open(Japan);
        source.Form["f"].SetValue(theirs);
        var target = cameByImport ? new PdfDocument() : PdfDocument.Open(Form());
        if (cameByImport) target.ImportPages(PdfDocument.Open(Form()));
        target.Form.Font = Japan;
        target.Form["f"].SetValue(ours);
        target.ImportPages(PdfDocument.Open(source.ToArray()));
        var saved = RoundTrip(target);
        foreach (var (name, value, named) in new[] { ("f", ours, key), ("f_2", theirs, key + "_2") })
        {
            Assert.Contains("/" + named + " ", Da(saved, name));
            string characters = Encoding.Latin1.GetString(((PdfStream)FormFonts(saved)!.GetDict(named)!.Get("ToUnicode")!.Resolve()).Decode());
            foreach (char c in value) Assert.Contains($"<{(int)c:X4}>", characters);
            Assert.EndsWith(": " + value, Shown(saved, name));
        }
    }

    [Fact]
    public static void AFieldThatNuxPdfMakesHasTheFontsOfItsStyle()
    {
        PdfDocument Made(PdfFontFamily font, out Document document)
        {
            document = new Document { Font = font };
            document.AddSection().AddTextField("name").Value = Tanaka;
            return document.Render();
        }
        var doc = Made(PdfFontFamily.Arimo.WithFallback(Japan), out _);
        Equal(0, doc.Warnings.Count, "warnings:");
        Equal("Japan: 田中", Shown(doc, "name"));
        Equal(null, doc.Form.Font, "the form is given no font by that");
        // Nor has it one afterwards: a value that is set later goes by the form alone.
        var two = new Document { Font = PdfFontFamily.Arimo.WithFallback(Japan) };
        two.AddSection().AddTextField("first").Value = "Ann";
        two.Sections[0].AddTextField("second").Value = Tanaka;
        var made = two.Render();
        made.Form["first"].SetValue("太郎");
        Assert.Contains("has no character U+592A", Assert.Single(made.Warnings).Message);
        doc = Made(Ascii.WithFallback(Japan), out _);
        Equal("Japan: 田中", Shown(doc, "name"));
        Made(PdfFontFamily.Arimo, out var document);
        Assert.Contains("has no character U+7530", Assert.Single(document.Warnings).Message);
    }

    /// <summary>The marks of Thai and Lao are drawn as on a page, and where they run into one another the warning says so, without the value. Other marks are still refused.</summary>
    [Fact]
    public static void TheMarksOfThaiAreDrawnAndThoseThatMeetAreTold()
    {
        var doc = Open(Siam);
        doc.Form["f"].SetValue("ผู้");
        Equal(0, doc.Warnings.Count, "one mark above and one below:");
        doc.Form["f"].SetValue("ที่");
        doc.Form["g"].SetValue("ที่");
        var told = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.ScriptNotSupported, told.Kind);
        Assert.Contains("The value of the form field 'f' is in the Thai script", told.Message);
        True(!told.Message.Any(c => c is >= '\u0E00' and <= '\u0E7F'), "the value is not told: " + told.Message);
        Equal("Siam: ที่", Shown(doc));

        // A mark in a box of its own is not on its letter.
        var boxes = Open(Siam, Form("/FT /Tx /Ff 16777216 /MaxLen 8"));
        boxes.Form["f"].SetValue(Somchai);
        Equal(0, boxes.Warnings.Count, "letters alone:");
        boxes.Form["f"].SetValue("ผู้");
        Equal(null, Drawn(boxes));

        var hindi = Open(Family("Nagari", "नमि"));
        hindi.Form["f"].SetValue("नमि");
        Equal(null, Drawn(hindi));
        Assert.Contains("a mark that is placed on the character before it (U+093F)", Assert.Single(hindi.Warnings).Message);
    }

    /// <summary>What shows glyphs between the place of a text and its end, as numbers and codes: a page draws a text in the same way.</summary>
    private static string Glyphs(string content) =>
        Regex.Match(content, @" Tm (.*?) *ET", RegexOptions.Singleline).Groups[1].Value.Replace("] TJ [", "", StringComparison.Ordinal).Replace("><", "", StringComparison.Ordinal).Trim();

    /// <summary>Marks stand in a field where they stand on a page (NUXPDF-279), and so does the text around them, also from right to left and with its points (NUXPDF-248).</summary>
    [Theory]
    [InlineData("\u0E17\u0E35\u0E48", "Thai")]                                 // two marks above
    [InlineData("\u0E1B\u0E48\u0E19\u0E38\u0E49 \u0E01", "Thai")]                // a tall letter, one mark above and one beneath
    [InlineData("\u1ECC\u0301 k\u1ECD\u0300 r", "Arimo")]                          // Yoruba, in the built-in font
    [InlineData("a\u0328\u0303 b", "Arimo")]
    [InlineData("\u05E9\u05C1\u05B8\u05DC\u05D5\u05B9\u05DD", "Arimo")]           // shalom with its points
    [InlineData("\u05E9\u05DC\u05B5 \u05DC\u05B8\u05DB\u05B6\u05DD", "Arimo")]
    public static void MarksStandWhereAPageHasThem(string value, string font)
    {
        var face = font == "Thai" ? LettersWithMarksTests.Thai : PdfFontFamily.Arimo.Regular;
        var page = new PdfDocument().AddPage().Graphics;
        page.DrawString(value, new PdfFont(face.WithKerning(false), 10), PdfColor.Black, 20, 50);
        string wanted = Glyphs(page.ContentSoFar);
        True(wanted.Contains(" Ts ") || wanted.Contains("] TJ"), "control: " + wanted);
        // In the font of the program, and in the built-in one alone.
        foreach (bool own in font == "Thai" ? new[] { true } : new[] { true, false })
        {
            var doc = Open(own ? font == "Thai" ? new PdfFontFamily(face) : Japan : null);
            doc.Form["f"].SetValue(value);
            Equal(0, doc.Warnings.Count, "warnings:");
            Equal(wanted, Glyphs(Regex.Replace(Drawn(doc)!, @"(?<= Tm .*)/NuxF 10 Tf ", "")), own ? "with a font:" : "without:");
        }
    }

    /// <summary>A value in several fonts: the name of the next one stands between the glyphs, and a letter with its marks is in one font.</summary>
    [Fact]
    public static void AFontIsChangedBetweenLettersWithMarks()
    {
        var doc = Open(Japan.WithFallback(new PdfFontFamily(LettersWithMarksTests.Thai)));
        doc.Form["f"].SetValue("\u7530 \u0E17\u0E35\u0E48 \u05E9\u05C1\u05B8 \u1ECC\u0301");
        Equal(0, doc.Warnings.Count, "warnings:");
        string drawn = Drawn(doc)!;
        Equal("NuxF NuxF1 NuxF NuxF1 NuxF NuxF1", string.Join(' ', Regex.Matches(drawn, @"/(NuxF\d*) 10 Tf").Select(m => m.Groups[1].Value)), drawn);
        True(!Regex.IsMatch(drawn, @"\[[^\]]*Tf"), "no font is named within an array: " + drawn);
        Equal(drawn.Count(c => c == '['), Regex.Count(drawn, @"\] TJ"), "every array is shown:");
        RoundTrip(doc);
    }

    /// <summary>A line that runs both ways has its parts as they are seen from the left, and a letter with marks takes the same room in each.</summary>
    [Fact]
    public static void ALineThatRunsBothWaysIsInTheOrderItIsSeenIn()
    {
        string Of(string value)
        {
            var doc = Open(Japan);
            doc.Form["f"].SetValue(value);
            Equal(0, doc.Warnings.Count, "warnings:");
            return Drawn(doc)!;
        }
        string Code(string letter) => Regex.Match(Of(letter), "<([0-9A-F]{4})> Tj").Groups[1].Value;
        string hebrew = Of("\u05E9\u05C1\u05B8\u05DC\u05D5\u05B9\u05DD xyz");      // begins at the right
        string lamed = Code("\u05DC");
        Assert.InRange(hebrew.IndexOf(Code("\u05DD"), StringComparison.Ordinal), 1, hebrew.IndexOf(lamed, StringComparison.Ordinal));
        double At(string drawn) => double.Parse(Regex.Match(drawn, @"1 0 0 1 (\S+) ").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        True(At(hebrew) > 200, "it stands at the right: " + hebrew);
        string latin = Regex.Match(Of("xyz\u0416"), "<([0-9A-F]{12})").Groups[1].Value;
        Assert.InRange(hebrew.IndexOf(latin, StringComparison.Ordinal), 1, hebrew.IndexOf(lamed, StringComparison.Ordinal));

        string Room(string drawn) => Regex.Matches(drawn, @"(\S+) Tc").Select(m => m.Groups[1].Value).First(number => number != "0");
        Equal(Room(Of("\u1EB9\u0301")), Room(Of("a \u05E9\u05B8 \u1EB9\u0301")), "the room of a letter with marks after another part:");
    }

    /// <summary>A mark at the start of an option of a list belongs to nothing, also where the option before it ends with a letter.</summary>
    [Fact]
    public static void AMarkDoesNotGoToTheRowBefore()
    {
        var doc = Open(Japan, Form("/FT /Ch /Opt [<FEFF0071> <FEFF03080061>]", rect: "20 100 280 160"));
        doc.Form["f"].SetValue("q");
        Equal(null, Drawn(doc));
        Assert.Contains("(U+0308)", Assert.Single(doc.Warnings).Message);
    }

    /// <summary>Points and accents that nothing holds: at the start, after a letter of another script, or in a font that lacks them.</summary>
    [Theory]
    [InlineData("\u05B8\u05E9", "U+05B8")]
    [InlineData("a\u05B8", "U+05B8")]
    [InlineData("\u0301a", "U+0301")]
    [InlineData("\u05E9 \u05B8", "U+05B8")]
    public static void AMarkWithoutItsLetterIsRefused(string value, string named)
    {
        var doc = Open(Japan);
        doc.Form["f"].SetValue(value);
        Equal(null, Drawn(doc));
        Assert.Contains($"a mark that is placed on the character before it ({named})", Assert.Single(doc.Warnings).Message);
        // Nor does a box for each character have room for a letter with its marks.
        var boxes = Open(Japan, Form("/FT /Tx /Ff 16777216 /MaxLen 8"));
        boxes.Form["f"].SetValue("\u05E9\u05B8");
        Equal(null, Drawn(boxes));
    }

    /// <summary>Thai has marks on two levels: the lines stand further apart, a size that is left to NuxPdf has room for them, and where the form's own size has none the warning says so.</summary>
    [Fact]
    public static void ThaiHasTheRoomThatItsMarksNeed()
    {
        const string Two = "\u0E17\u0E35\u0E48";
        var thai = new PdfFontFamily(LettersWithMarksTests.Thai);
        double[] Baselines(string value, string field)
        {
            var doc = Open(thai, Form(field, rect: "20 100 280 180"));
            doc.Form["f"].SetValue(value);
            return [.. Regex.Matches(Drawn(doc)!, @"1 0 0 1 \S+ (\S+) Tm").Select(m => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))];
        }
        Equal("67 52.5", string.Join(' ', Baselines(Two + "\n" + Two, "/FT /Tx /Ff 4096").Select(y => y.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        Equal("69 57.5", string.Join(' ', Baselines("a\nb", "/FT /Tx /Ff 4096").Select(y => y.ToString(System.Globalization.CultureInfo.InvariantCulture))));

        string Size(string value)
        {
            var doc = Open(thai, Form(da: "/F 0 Tf 0 g", rect: "20 100 280 120"));
            doc.Form["f"].SetValue(value);
            Equal(0, doc.Warnings.Count, "warnings:");
            return Regex.Match(Drawn(doc)!, @"/NuxF (\S+) Tf").Groups[1].Value;
        }
        Equal("10.97", Size(Two));

        foreach (var (value, cut) in new[] { (Two, true), ("\u0E17", false) })
        {
            var low = Open(thai, Form(da: "/F 12 Tf 0 g", rect: "20 100 280 118"));
            low.Form["f"].SetValue(value);
            Equal(cut ? 1 : 0, low.Warnings.Count, value + " in a low field: " + string.Join(' ', low.Warnings));
        }
    }

    /// <summary>Damaged forms are as harmless with a font as without: nothing but the exceptions a caller knows, in a file that is opened as it is and strictly.</summary>
    [Fact]
    public static void ADamagedFormIsNoTrouble()
    {
        string[] fonts = [Helvetica, "/Subtype /Type0", "/Subtype /Type0 /BaseFont 7 /DescendantFonts [5 0 R]", "/Subtype /Type0 /BaseFont /A /DescendantFonts [<</FontDescriptor 5 0 R>>]", "/Subtype 1 /FontDescriptor []"];
        string[] settings = ["/F 10 Tf", "/F 1e9 Tf", "/F -1 Tf", "/F 0.001 Tf", "/G 10 Tf", "/NuxF-Own-JapanRegular 10 Tf", "/NuxF-", "10 Tf", "", "/F 10 Tf /F 10 Tf", "/F 99999999999 Tf"];
        string[] fields = ["/FT /Tx", "/FT /Tx /Ff 16777216 /MaxLen 0", "/FT /Tx /Ff 16777216 /MaxLen 2147483647", "/FT /Tx /MK <</R 45>>", "/FT /Ch /Opt [7 [] [(a)]]", "/FT /Tx /Ff 4096 /DR <</Font 7>>"];
        int tried = 0;
        foreach (string font in fonts) foreach (string da in settings) foreach (string field in fields) foreach (bool strict in new[] { false, true })
        {
            tried++;
            try
            {
                var doc = PdfDocument.Open(Form(field + " /V <FEFF75304E2D>", font, da), new PdfOpenOptions { Strict = strict });
                doc.Form.Font = Japan.WithFallback(Siam);
                doc.Form["f"].SetValue("田中\u0000 \uD800中\t");
                doc.Form["f"].SetValue("田中 สมชาย");
                doc = PdfDocument.Open(doc.ToArray());
                doc.Form.Font = Siam.WithFallback(Japan);
                doc.Form.Flatten();
                PdfDocument.Open(doc.ToArray());
            }
            catch (PdfFormatException) { }
            catch (PdfNotSupportedException) { }
        }
        Equal(660, tried);
    }

    /// <summary>A long value and many fonts take time that grows with their number and not faster.</summary>
    [Fact]
    public static void ManyFontsAndALongValueStayWithinBounds()
    {
        var many = Japan.WithFallback(Enumerable.Range(0, 40).Select(i => i == 39 ? Siam : new PdfFontFamily(Japan.Regular)).ToArray());
        var doc = Open(many, Form("/FT /Tx /Ff 4096"));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        doc.Form["f"].SetValue(string.Concat(Enumerable.Repeat("田中 สม ", 20_000)));
        InTime(clock.Elapsed < TimeSpan.FromSeconds(20), $"a value of 140,000 characters took {clock.Elapsed}");
        doc.Form["f"].SetValue(new string('田', 1_000_001));
        Assert.Contains("longer than 1,000,000 characters", Assert.Single(doc.Warnings, warning => warning.Kind == PdfWarningKind.FieldNotDrawn).Message);
    }
}

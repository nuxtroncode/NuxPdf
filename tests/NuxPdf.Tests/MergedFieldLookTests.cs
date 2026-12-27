using System.Text;
using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-113. A form names its fonts, and a document has one form. A field of a merged form that named its font as
/// another form had named another got that font, and the alignment of the other form.
/// </summary>
public static class MergedFieldLookTests
{
    private const string Courier = "<</Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding>>";
    private const string Helvetica = "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>";
    private const string Times = "<</Type /Font /Subtype /Type1 /BaseFont /Times-Roman /Encoding /WinAnsiEncoding>>";

    /// <summary>
    /// A form with a page for each text field. A field is its name and what else its dictionary has. In the texts {F}
    /// stands for the font, the first of the other objects, and {1} for the next of them.
    /// </summary>
    private static byte[] Form(string settings, string font, string[] fields, params string[] others)
    {
        int first = 3 + 2 * fields.Length;
        string Filled(string text)
        {
            for (int i = 0; i < others.Length; i++) text = text.Replace("{" + (i + 1) + "}", first + 1 + i + " 0 R");
            return text.Replace("{F}", first + " 0 R");
        }
        var objects = new List<string>
        {
            Filled($"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{string.Join(' ', fields.Select((_, i) => 4 + 2 * i + " 0 R"))}] {settings}>>>>"),
            $"<</Type /Pages /Count {fields.Length} /Kids [{string.Join(' ', fields.Select((_, i) => 3 + 2 * i + " 0 R"))}]>>",
        };
        for (int i = 0; i < fields.Length; i++)
        {
            string name = fields[i].Split(' ')[0], rest = fields[i][name.Length..];
            objects.Add($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 120] /Annots [{4 + 2 * i} 0 R]>>");
            objects.Add(Filled($"<</Type /Annot /Subtype /Widget {(rest.Contains("/FT") ? "" : "/FT /Tx")} /T ({name}) /F 4 /P {3 + 2 * i} 0 R /Rect [20 40 280 70] {rest}>>"));
        }
        objects.Add(font);
        objects.AddRange(others.Select(Filled));
        return RawPdf.Build("/Root 1 0 R", [.. objects]);
    }

    /// <summary>A form with one field, which takes everything from the form: the font is /F1.</summary>
    private static byte[] Simple(string name, string font, string more = "", string field = "/FT /Tx") => Form($"/DA (/F1 14 Tf 0 g) /DR <</Font <</F1 {{F}}>>>> {more}", font, [name + " " + field]);

    private static PdfDocument Merged(params byte[][] files) => PdfDocument.Merge(files.Select(file => PdfDocument.Open(file)).ToArray());

    private static PdfDictionary FormOf(PdfDocument doc) => doc.Catalog.GetDict("AcroForm")!;

    /// <summary>What a viewer draws a field with, by the rules: the font that the form has under the name in its default appearance.</summary>
    private static string FontOf(PdfDocument doc, string field)
    {
        PdfObject? da = null;
        for (var d = doc.Form![field].Dictionary; d is not null && da is null; d = d.GetDict("Parent")) da = d.Get("DA");
        da ??= FormOf(doc).Get("DA");
        string text = Encoding.Latin1.GetString(((PdfString)da!).Bytes);
        string key = text[(text.IndexOf('/') + 1)..].Split(' ')[0];
        return FormOf(doc).GetDict("DR")?.GetDict("Font")?.GetDict(key)?.GetName("BaseFont") ?? "none";
    }

    private static int AlignmentOf(PdfDocument doc, string field)
    {
        for (var d = doc.Form![field].Dictionary; d is not null; d = d.GetDict("Parent")) if (d.Get("Q") is PdfNumber q) return q.AsInt;
        return FormOf(doc).GetInt("Q");
    }

    /// <summary>Fills in the fields, and checks the font the library draws each in as well as the one a viewer would.</summary>
    private static PdfDocument Looks(PdfDocument doc, params (string Field, string Font, int Alignment)[] expected)
    {
        Equal(0, doc.Warnings.Count, "warnings:");
        foreach (var (name, font, alignment) in expected)
        {
            var field = doc.Form![name];
            Equal(font, FontOf(doc, name), $"font of {name}:");
            Equal(alignment, AlignmentOf(doc, name), $"alignment of {name}:");
            field.SetValue("NEW VALUE");
            var drawn = (PdfStream)(field.Dictionary.GetArray("Kids") is { } kids ? (PdfDictionary)kids[0].Resolve() : field.Dictionary).GetDict("AP")!["N"]!.Resolve();
            string content = Encoding.Latin1.GetString(drawn.Decode());
            string key = content[(content.LastIndexOf('/') + 1)..].Split(' ')[0];
            Equal(font, drawn.Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict(key)!.GetName("BaseFont"), $"font that {name} is drawn in:");
        }
        return RoundTrip(doc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void FieldsKeepTheirFontAndAlignmentInEitherOrder(bool turned)
    {
        byte[] a = Simple("first", Courier, "/Q 2"), b = Simple("second", Helvetica);
        Looks(turned ? Merged(b, a) : Merged(a, b), ("first", "Courier", 2), ("second", "Helvetica", 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public static void AnIndependentReaderShowsBothFieldsAsTheyWere(int turn)
    {
        byte[] Filled(PdfDocument doc)
        {
            foreach (var field in doc.Form!.Fields) field.SetValue("iiii");
            foreach (var page in doc.Pages) page.Rotation = turn;
            return doc.ToArray();
        }
        byte[] a = Simple("first", Courier, "/Q 2"), b = Simple("second", Helvetica);
        byte[] merged = Filled(Merged(a, b));
        foreach (var (alone, page) in new[] { (a, 1), (b, 2) })
        {
            var before = IndependentReader.Render(Filled(PdfDocument.Open(alone)));
            var after = IndependentReader.Render(merged, page);
            True(before.InkIn().Pixels > 20, "something is shown");
            Equal(before.InkIn(), after.InkIn(), $"page {page}:");
        }
    }

    [Fact]
    public static void AFieldAboveKeepsTheFontForTheFieldsBeneathIt()
    {
        // The group is written by hand: its name for the font stands above two fields, one of which has its own.
        byte[] group = RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R] /DR <</Font <</F1 7 0 R /F2 8 0 R>>>>>>>>",
            "<</Type /Pages /Count 1 /Kids [3 0 R]>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 120] /Annots [5 0 R 6 0 R]>>",
            "<</T (group) /FT /Tx /DA (/F1 12 Tf) /Q 1 /Kids [5 0 R 6 0 R]>>",
            "<</Type /Annot /Subtype /Widget /T (one) /Parent 4 0 R /Rect [20 10 280 40]>>",
            "<</Type /Annot /Subtype /Widget /T (two) /DA (/F2 12 Tf) /Parent 4 0 R /Rect [20 50 280 80]>>",
            Helvetica, Times);
        var doc = Merged(Simple("first", Courier, "/Q 2"), group);
        Looks(doc, ("first", "Courier", 2), ("group.one", "Helvetica", 1), ("group.two", "Times-Roman", 1));
        Equal("/F1_2 12 Tf", FormOf(doc).GetArray("Fields")![1].Resolve() is PdfDictionary copy ? Encoding.Latin1.GetString(((PdfString)copy.Get("DA")!).Bytes) : "");
        True(!doc.Form!["group.one"].Dictionary.ContainsKey("DA"), "the field beneath still takes it from above");
    }

    [Fact]
    public static void MergingAMergedFileAgainKeepsEveryFont()
    {
        byte[] ab = Merged(Simple("a", Courier, "/Q 1"), Simple("b", Helvetica)).ToArray(), cd = Merged(Simple("c", Times), Simple("d", Courier, "/Q 2")).ToArray();
        var all = Merged(cd, ab, Simple("e", Helvetica, "/Q 1"), cd);
        Looks(all, ("a", "Courier", 1), ("b", "Helvetica", 0), ("c", "Times-Roman", 0), ("d", "Courier", 2), ("e", "Helvetica", 1), ("c_2", "Times-Roman", 0), ("d_2", "Courier", 2));
    }

    [Fact]
    public static void ATargetWithAFormOfItsOwnKeepsItsLook()
    {
        var target = PdfDocument.Open(Simple("own", Courier));
        target.ImportPages(PdfDocument.Open(Simple("came", Helvetica, "/Q 2")));
        Looks(target, ("own", "Courier", 0), ("came", "Helvetica", 2));
    }

    [Fact]
    public static void PagesThatComeOneByOneAndTwiceKeepTheirFonts()
    {
        var source = PdfDocument.Open(Form("/DA (/F1 14 Tf 0 g) /DR <</Font <</F1 {F} /F2 {1}>>>>", Helvetica, ["one", "two /DA (/F2 9 Tf)", "three"], Times));
        var target = PdfDocument.Open(Form("/DA (/F1 14 Tf) /Q 2 /DR <</Font <</F1 {F} /F2 {F}>>>>", Courier, ["own"]));
        for (int round = 0; round < 2; round++)
            for (int i = 0; i < 3; i++) target.ImportPages(source, i, 1);
        Looks(target, ("own", "Courier", 2), ("one", "Helvetica", 0), ("two", "Times-Roman", 0), ("three", "Helvetica", 0), ("one_2", "Helvetica", 0), ("two_2", "Times-Roman", 0));
        Equal(4, FormOf(target).GetDict("DR")!.GetDict("Font")!.Entries.Count, "fonts of the form, each once:");
    }

    [Fact]
    public static void AProtectedSourceKeepsItsFonts()
    {
        var protectedOne = PdfDocument.Open(Simple("second", Helvetica));
        protectedOne.Security.Encrypt("secret", "owner");
        byte[] file = protectedOne.ToArray();
        var merged = PdfDocument.Merge(PdfDocument.Open(Simple("first", Courier, "/Q 1")), PdfDocument.Open(file, "owner"));
        merged.Security.RemoveEncryption();
        Looks(merged, ("first", "Courier", 1), ("second", "Helvetica", 0));
    }

    [Fact]
    public static void TheSameFontInTwoFormsIsThereOnce()
    {
        // The second is written another way: the font's encoding is an object of its own.
        byte[] other = Form("/DA (/F1 14 Tf 0 g) /DR <</Font <</F1 {F}>>>>", "<</Encoding 6 0 R /BaseFont /Courier /Subtype /Type1 /Type /Font>>", ["second"], "/WinAnsiEncoding");
        var doc = Merged(Simple("first", Courier), other);
        Equal("F1", string.Join(' ', FormOf(doc).GetDict("DR")!.GetDict("Font")!.Entries.Keys));
        Looks(doc, ("first", "Courier", 0), ("second", "Courier", 0));
    }

    [Theory]
    [InlineData("/Subtype /Type1 /BaseFont /Courier /Encoding /MacRomanEncoding")]
    [InlineData("/Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding /FontDescriptor <</Flags 33>>")]
    [InlineData("/Subtype /Type1 /BaseFont /Courier /Encoding <</Type /Encoding /Differences [65 /B]>>")]
    [InlineData("/Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding /FirstChar 32 /Widths [600 600]")]
    public static void AFontThatDiffersInAnythingIsAnotherOne(string font)
    {
        byte[] a = Simple("first", Courier), b = Simple("second", $"<</Type /Font {font}>>");
        foreach (var doc in new[] { Merged(a, b), Merged(b, a) })
            Equal("F1 F1_2", string.Join(' ', FormOf(doc).GetDict("DR")!.GetDict("Font")!.Entries.Keys));
    }

    [Fact]
    public static void EmbeddedFontsAreToldApartByTheirData()
    {
        byte[] With(string name, string data) => Form("/DA (/F1 14 Tf 0 g) /DR <</Font <</F1 {F}>>>>", "<</Type /Font /Subtype /TrueType /BaseFont /ABCDEF+Some /FontDescriptor 6 0 R>>", [name], "<</Type /FontDescriptor /FontFile2 {2}>>", RawPdf.Stream("", Encoding.ASCII.GetBytes(data)));
        Equal("F1", string.Join(' ', FormOf(Merged(With("a", "data 1"), With("b", "data 1"))).GetDict("DR")!.GetDict("Font")!.Entries.Keys));
        Equal("F1 F1_2", string.Join(' ', FormOf(Merged(With("a", "data 1"), With("b", "data 2"))).GetDict("DR")!.GetDict("Font")!.Entries.Keys));
    }

    [Theory]
    [InlineData("0 0 1 rg /F1 14 Tf", "0 0 1 rg /F1_2 14 Tf")]
    [InlineData("/F1\r14 Tf\t0 g ", "/F1_2\r14 Tf\t0 g ")]
    [InlineData("/#46#31 14 Tf", "/#46#31_2 14 Tf")]
    [InlineData("/G1 gs /F1 14 Tf", "/G1_2 gs /F1_2 14 Tf")]
    [InlineData("/C1 cs /F1 14 Tf /F1 9 Tf", "/C1 cs /F1_2 14 Tf /F1_2 9 Tf")]
    [InlineData("/F1 14 Tf 9 Tf", "/F1_2 14 Tf 9 Tf")]
    [InlineData("F1 14 Tf", "F1 14 Tf")]
    [InlineData("(/F1 14 Tf", "(/F1 14 Tf")]
    [InlineData("/F1", "/F1")]
    [InlineData("", "")]
    public static void OnlyTheNamesInADefaultAppearanceChange(string appearance, string becomes)
    {
        byte[] target = Form("/DR <</Font <</F1 {F}>> /ExtGState <</G1 <</CA 1>>>>>>", Courier, ["first /DA (/F1 9 Tf)"]);
        byte[] source = Form("/DR <</Font <</F1 {F}>> /ExtGState <</G1 <</CA .5>>>> /ColorSpace <</C1 /DeviceRGB>>>>", Helvetica, [$"second /DA {RawPdf.Hex(Encoding.Latin1.GetBytes(appearance))}"]);
        var doc = Merged(target, source);
        Equal(becomes, Encoding.Latin1.GetString(((PdfString)doc.Form!["second"].Dictionary.Get("DA")!).Bytes));
        if (becomes.Contains("G1_2")) Equal(0.5, FormOf(doc).GetDict("DR")!.GetDict("ExtGState")!.GetDict("G1_2")!.GetNumber("CA"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFontThatAFormDoesNotHaveIsNotTakenFromAnother(bool turned)
    {
        byte[] without = Form("/DA (/F1 14 Tf 0 g)", Courier, ["lost"]), with = Simple("first", Courier);
        var doc = turned ? Merged(without, with) : Merged(with, without);
        Equal("none", FontOf(doc, "lost"));
        Equal("Courier", FontOf(doc, "first"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFontThatIsMissingAndSaidByItsNameIsFoundWhereAnotherFormHasIt(bool turned)
    {
        byte[] without = Form("/DA (/Helv 14 Tf 0 g)", Courier, ["lost"]);
        byte[] with = Form("/DA (/Helv 14 Tf 0 g) /DR <</Font <</Helv {F}>>>>", Helvetica, ["first"]);
        var doc = turned ? Merged(without, with) : Merged(with, without);
        Equal("Helv", string.Join(' ', FormOf(doc).GetDict("DR")!.GetDict("Font")!.Entries.Keys));
        Equal("Helvetica", FontOf(doc, "lost"));

        // Where the other form means another font by the name, the field is flattened in what its own name says.
        byte[] other = Form("/DA (/Helv 14 Tf 0 g) /DR <</Font <</Helv {F}>>>>", Courier, ["first"]);
        doc = turned ? Merged(without, other) : Merged(other, without);
        Equal("none", FontOf(doc, "lost"));
        foreach (var field in doc.Form!.Fields) field.SetValue("text");
        doc.Form.Flatten();
        Equal("Arimo-Regular Courier", string.Join(' ', IndependentFonts(doc)));
    }

    private static IEnumerable<string> IndependentFonts(PdfDocument doc)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var open = new Stack<PdfObject>(RoundTrip(doc).Pages.Select(page => page.Dictionary));
        while (open.TryPop(out var o))
        {
            o = o.Resolve();
            if (!seen.Add(o)) continue;
            if (o is PdfArray a) foreach (var item in a.Items) open.Push(item);
            if ((o as PdfDictionary ?? (o as PdfStream)?.Dictionary) is not { } dict) continue;
            if (dict.GetName("Type") == "Font" && dict.GetName("BaseFont") is { } name) names.Add(name[(name.IndexOf('+') + 1)..]);
            foreach (var (key, value) in dict.Entries) if (key != "Parent") open.Push(value);
        }
        return names;
    }

    [Fact]
    public static void AFieldWithResourcesOfItsOwnKeepsItsName()
    {
        byte[] source = Form("", Helvetica, ["second /DA (/F1 14 Tf) /DR <</Font <</F1 {F}>>>>"]);
        var doc = Merged(Simple("first", Courier), source);
        Equal("/F1 14 Tf", Encoding.Latin1.GetString(((PdfString)doc.Form!["second"].Dictionary.Get("DA")!).Bytes));
        Equal("Helvetica", doc.Form["second"].Dictionary.GetDict("DR")!.GetDict("Font")!.GetDict("F1")!.GetName("BaseFont"));
    }

    [Fact]
    public static void DamagedResourcesOfTheTargetDoNotLoseTheFont()
    {
        foreach (string damaged in new[] { "/DR <</Font 7>>", "/DR <</Font <</F1 null>>>>", "/DR <</Font <</F1 99 0 R>>>>", "/DR 7" })
        {
            var doc = Merged(Form(damaged, Courier, ["first /DA (/F9 9 Tf)"]), Simple("second", Helvetica));
            Equal("Helvetica", FontOf(doc, "second"), damaged + ":");
        }
    }

    [Fact]
    public static void AStrictSourceThatHasNoFaultMerges()
    {
        var strict = new PdfOpenOptions { Strict = true };
        Looks(PdfDocument.Merge(PdfDocument.Open(Simple("first", Courier), strict), PdfDocument.Open(Simple("second", Helvetica), strict)), ("first", "Courier", 0), ("second", "Helvetica", 0));
    }

    [Fact]
    public static void TheDefaultAppearanceThatTheFormTakesOverNamesTheRightFontToo()
    {
        var doc = Merged(Form("/DR <</Font <</F1 {F}>>>>", Courier, ["first /DA (/F1 9 Tf)"]), Simple("second", Helvetica));
        Equal("/F1_2 14 Tf 0 g", Encoding.Latin1.GetString(((PdfString)FormOf(doc).Get("DA")!).Bytes));
        Looks(doc, ("first", "Courier", 0), ("second", "Helvetica", 0));
    }

    [Fact]
    public static void ADefaultAppearanceThatFieldsShareIsChangedOnce()
    {
        byte[] source = Form("/DR <</Font <</F1 {F}>>>>", Helvetica, ["b /DA {1}", "c /DA {1}"], "(/F1 14 Tf)");
        var doc = Merged(Simple("a", Courier), source);
        Looks(doc, ("a", "Courier", 0), ("b", "Helvetica", 0), ("c", "Helvetica", 0));
        True(ReferenceEquals(doc.Form!["b"].Dictionary.Get("DA"), doc.Form["c"].Dictionary.Get("DA")), "both have the same string");
    }

    [Fact]
    public static void AButtonGetsNoAlignment()
    {
        byte[] box = Simple("box", Helvetica, field: "/FT /Btn");
        True(!Merged(Simple("first", Courier, "/Q 2"), box).Form!["box"].Dictionary.ContainsKey("Q"), "no /Q");
    }

    [Fact]
    public static void AFontThatCameBeforeIsFoundAgainBehindOthers()
    {
        string[] fonts = [Courier, Helvetica, Times, Helvetica, Courier, Times];
        var doc = Merged([.. fonts.Select((font, i) => Simple("f" + i, font))]);
        Equal("F1=Courier F1_2=Helvetica F1_3=Times-Roman", string.Join(' ', FormOf(doc).GetDict("DR")!.GetDict("Font")!.Entries.Select(e => $"{e.Key}={((PdfDictionary)e.Value.Resolve()).GetName("BaseFont")}")));
        Equal("Courier Helvetica Times-Roman Helvetica Courier Times-Roman", string.Join(' ', fonts.Select((_, i) => FontOf(doc, "f" + i))));
    }

    [Fact]
    public static void FontsThatDifferOnlyDeepInsideAreKeptApart()
    {
        // Fonts are found again by what they say eight objects deep. Where only something deeper differs, one can be
        // there more often than needed, and none is taken for another.
        string Deep(int version, int depth) => $"<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /X {new string('[', depth)}{version}{new string(']', depth)}>>";
        int Fonts(int depth, params int[] versions)
        {
            var doc = Merged([.. versions.Select((version, i) => Simple("f" + i, Deep(version, depth)))]);
            for (int i = 0; i < versions.Length; i++)
            {
                string name = Encoding.Latin1.GetString(((PdfString)(doc.Form!["f" + i].Dictionary.Get("DA") ?? FormOf(doc).Get("DA"))!).Bytes)[1..].Split(' ')[0];
                PdfObject at = FormOf(doc).GetDict("DR")!.GetDict("Font")!.GetDict(name)!.Get("X")!;
                while (at is PdfArray list) at = list.Items[0].Resolve();
                Equal((double)versions[i], ((PdfNumber)at).Value, $"what the font of form {i + 1} says, {depth} deep:");
            }
            return FormOf(doc).GetDict("DR")!.GetDict("Font")!.Entries.Count;
        }
        Equal(2, Fonts(3, 1, 2, 1, 2), "fonts:");
        Equal(2, Fonts(12, 1, 2, 1, 2), "fonts that differ deep inside:");
        Equal(3, Fonts(3, 1, 2, 3, 2), "fonts, with a third between:");
        Equal(4, Fonts(12, 1, 2, 3, 2), "fonts that differ deep inside, with a third between:");
    }

    [Fact]
    public static void AFontThatLeadsBackToItselfIsCompared()
    {
        byte[] Round(string name, string font) => Form("/DR <</Font <</F1 {1}>>>>", "null", [name + " /DA (/F1 9 Tf)"], $"<</Type /Font /Subtype /Type1 /BaseFont /{font} /X {{2}} /Y {{1}}>>", "[{2} {2}]");
        var doc = Merged(Round("a", "Courier"), Round("b", "Helvetica"), Round("c", "Courier"));
        Equal("F1 F1_2", string.Join(' ', FormOf(doc).GetDict("DR")!.GetDict("Font")!.Entries.Keys));
        Equal("Courier Helvetica Courier", string.Join(' ', new[] { "a", "b", "c" }.Select(field => FontOf(doc, field))));
    }

    [Fact]
    public static void FontsTooLargeToCompareInFullCountAsDifferent()
    {
        // They differ in one number, deep in an entry that nobody reads, behind more than is compared.
        string Large(string name, int first) => $"<</Type /Font /Subtype /Type1 /BaseFont /{name} /X [[[[[[[[[[{first} {string.Concat(Enumerable.Repeat("0 ", 100_000))}]]]]]]]]]]>>";
        var doc = Merged(Simple("a", Large("Helvetica", 1)), Simple("b", Large("Helvetica", 2)));
        var fonts = FormOf(doc).GetDict("DR")!.GetDict("Font")!;
        Equal("F1 F1_2", string.Join(' ', fonts.Entries.Keys));
        PdfObject deep = fonts.GetDict("F1_2")!.Get("X")!;
        for (int i = 0; i < 10; i++) deep = ((PdfArray)deep).Items[0].Resolve();
        Equal(2.0, ((PdfNumber)deep).Value);
    }

    [Fact]
    public static void AFontThatAProgramPutInItsPlaceIsNotTakenForTheOneThatCame()
    {
        var source = PdfDocument.Open(Form("/DR <</Font <</F1 {F}>>>>", Helvetica, ["b /DA (/F1 14 Tf)", "c /DA (/F1 14 Tf)"]));
        var doc = PdfDocument.Open(Simple("a", Courier));
        doc.ImportPages(source, 0, 1);
        FormOf(doc).GetDict("DR")!.GetDict("Font")!["F1_2"] = PdfDocument.Open(Simple("x", Times)).Catalog.GetDict("AcroForm")!.GetDict("DR")!.GetDict("Font")!.GetDict("F1")!;
        doc.ImportPages(source, 1, 1);
        Equal("Courier Times-Roman Helvetica", string.Join(' ', new[] { "a", "b", "c" }.Select(field => FontOf(doc, field))));
    }

    /// <summary>A source in strict mode has a damaged font. The field that names it is refused, each time, and a page whose field has another comes.</summary>
    [Fact]
    public static void ADamagedFontOfAStrictSourceStopsOnlyTheFieldThatNamesIt()
    {
        byte[] file = Form("/DR <</Font <</F1 {F} /F2 {1}>>>>", "<</Type /Font /Subtype", ["a /DA (/F1 14 Tf)", "b /DA (/F2 14 Tf)", "c /DA (/F2 14 Tf)"], Times);
        var source = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        var doc = PdfDocument.Open(Simple("t", Courier));
        foreach (int page in new[] { 0, 0 }) Assert.Throws<PdfFormatException>(() => doc.ImportPages(source, page, 1));
        foreach (int page in new[] { 1, 2 }) doc.ImportPages(source, page, 1);
        Equal(3, doc.Pages.Count);
        // The same where no page was refused before.
        var other = new PdfDocument();
        other.ImportPages(source, 1, 1);
        Equal("Times-Roman", FontOf(other, "b"));
        Equal("Times-Roman Times-Roman Courier", string.Join(' ', new[] { "b", "c", "t" }.Select(field => FontOf(doc, field))));
        RoundTrip(doc);
    }

    /// <summary>A field that no page shows comes with the last page, and keeps its font too.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void AFieldThatNoPageShowsKeepsItsFont(bool above)
    {
        var source = PdfDocument.Open(Simple("b", Helvetica));
        var hidden = new PdfDictionary { ["FT"] = new PdfName("Tx"), ["T"] = new PdfString("hidden"u8.ToArray()), ["DA"] = new PdfString("/F1 9 Tf"u8.ToArray()) };
        var top = above ? new PdfDictionary { ["T"] = new PdfString("above"u8.ToArray()), ["Kids"] = new PdfArray(new PdfObject[] { new PdfRef(hidden) }) } : hidden;
        FormOf(source).GetArray("Fields")!.Add(new PdfRef(top));
        var doc = PdfDocument.Open(Simple("a", Courier));
        doc.ImportPages(source);
        var copy = (PdfDictionary)FormOf(doc).GetArray("Fields")![2].Resolve();
        if (above) copy = (PdfDictionary)copy.GetArray("Kids")![0].Resolve();
        Equal("/F1_2 9 Tf", Encoding.ASCII.GetString(((PdfString)copy["DA"]!).Bytes));
    }

    /// <summary>The font that a field of the file itself names is in no form. One that comes later under that name is not given to it: it comes under another.</summary>
    [Fact]
    public static void AFieldOfTheFileThatLacksItsFontDoesNotGetThatOfALaterForm()
    {
        foreach (string more in new[] { "", "/DR <</Font <</Other {F}>>>>" })
        {
            var doc = PdfDocument.Open(Form(more, Times, ["first /DA (/F1 14 Tf 0 g)", "std /DA (/Helv 14 Tf 0 g)"]));
            doc.ImportPages(PdfDocument.Open(Simple("second", Courier)));
            doc.ImportPages(PdfDocument.Open(Simple("third", Courier)));
            Equal("none", FontOf(doc, "first"));
            Equal("Courier Courier", FontOf(doc, "second") + " " + FontOf(doc, "third"));
            // A name that says its font by itself is another matter: with that font it is the same, whoever brings it.
            doc.ImportPages(PdfDocument.Open(Form("/DR <</Font <</Helv {F}>>>>", Helvetica, ["fourth /DA (/Helv 14 Tf 0 g)"])));
            Equal("Helvetica Helvetica", FontOf(doc, "std") + " " + FontOf(doc, "fourth"));
        }
    }

    /// <summary>A field lacks its font, and many forms bring the same font under that name: it comes once, under another name, whether the field is of the file or came first.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void AFontThatAFieldLacksComesOnceFromManyForms(bool imported)
    {
        var doc = PdfDocument.Open(Form("", Times, ["first /DA (/F1 14 Tf 0 g)"]));
        if (imported) { var target = new PdfDocument(); target.ImportPages(doc); doc = target; }
        for (int i = 0; i < 5; i++)
        {
            doc.ImportPages(PdfDocument.Open(Simple("c" + i, Courier)));
            doc.ImportPages(PdfDocument.Open(Simple("t" + i, Times)));
        }
        Equal("none", FontOf(doc, "first"));
        for (int i = 0; i < 5; i++) Equal("Courier Times-Roman", FontOf(doc, "c" + i) + " " + FontOf(doc, "t" + i));
        Equal("F1_2 F1_3", string.Join(' ', FormOf(doc).GetDict("DR")!.GetDict("Font")!.Entries.Keys.Order(StringComparer.Ordinal)));
    }

    /// <summary>A field that has its font in resources of its own lacks nothing: what comes later keeps its name.</summary>
    [Fact]
    public static void AFieldWithResourcesOfItsOwnLacksNoFont()
    {
        var doc = PdfDocument.Open(Form("", Times, ["first /DA (/F1 14 Tf 0 g) /DR <</Font <</F1 <</Type /Font /Subtype /Type1 /BaseFont /Times-Roman>>>>>>"]));
        doc.ImportPages(PdfDocument.Open(Simple("second", Courier)));
        Equal("Courier", FontOf(doc, "second"));
        Equal("F1", string.Join(' ', FormOf(doc).GetDict("DR")!.GetDict("Font")!.Entries.Keys));
    }

    /// <summary>
    /// Each of many forms costs what is in it, and not what is in the form they come into. Going through that for each took
    /// 7 seconds and 2 GB for 4,000 forms with two fields.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public static void MergingManyFormsCostsByTheirNumber(bool sameNames)
    {
        (PdfDocument Merged, long Bytes) Cost(int count)
        {
            var files = Enumerable.Range(0, count).Select(i => PdfDocument.Open(Simple(sameNames ? "a" : "a" + i, Courier))).ToArray();
            PdfDocument? merged = null;
            var (_, bytes) = ThreadCpu.Cost(() => merged = PdfDocument.Merge(files));
            return (merged!, bytes);
        }
        Cost(20);
        var (few, many) = (Cost(500), Cost(2_000));
        True(many.Bytes < 6 * few.Bytes, $"2,000 forms took {many.Bytes >> 20} MB, and 500 took {few.Bytes >> 20} MB");
        Assert.Equal(Enumerable.Range(0, 2_000).Select(i => sameNames ? i == 0 ? "a" : $"a_{i + 1}" : "a" + i), many.Merged.Form!.Fields.Select(field => field.Name));
    }

    /// <summary>The names that are taken are known after each way in which the form changes between two documents that come.</summary>
    [Fact]
    public static void AFieldGetsANameThatIsFreeWhateverCameBefore()
    {
        PdfDocument Source(params string[] names) => PdfDocument.Open(Form("/DA (/F1 14 Tf 0 g) /DR <</Font <</F1 {F}>>>>", Courier, names));
        var doc = PdfDocument.Open(Form("/DA (/F1 14 Tf 0 g) /DR <</Font <</F1 {F}>>>>", Courier, ["a", "a_3"]));
        string Names() => string.Join(' ', doc.Form!.Fields.Select(field => field.Name));
        var paged = Source("a", "b", "a_2");
        doc.ImportPages(Source("a"));
        doc.ImportPages(Source("a", "b"));
        doc.ImportPages(paged, 0, 1);
        doc.ImportPages(Source("a_2"));
        doc.ImportPages(paged, 1, 2);
        doc.ImportPages(Source("b_2"));
        Equal("a a_3 a_2 a_4 b a_5 b_2 a_2_3 a_2_2 b_2_2", Names());
        doc.RemovePage(2);
        doc.ImportPages(Source("a"));
        doc.Form!["b"].Dictionary.SetText("T", "a_9");
        doc.ImportPages(Source("b", "a_9"));
        Equal("", string.Join(' ', doc.Form!.Fields.GroupBy(field => field.Name).Where(group => group.Count() > 1).Select(group => group.Key)), "names that two have:");
        Assert.Contains(" b ", Names() + " ");
    }
}

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static NewFormFieldTests;
using static TestSupport;

/// <summary>NUXPDF-189: what is done with a document that has new form fields: filled in, flattened, imported, merged, protected, tagged, and with pages taken out.</summary>
public static class NewFormFieldChangeTests
{
    private static Document Application(bool tagged = false)
    {
        var doc = new Document { Title = "Application", Language = "en", Tagged = tagged };
        var section = doc.AddSection();
        section.Header.AddParagraph("Case: ").AddTextField("case", 100);
        section.AddHeading("Application");
        section.AddTextField("name", "Name").Required = true;
        section.AddDropDown("country", ["France", "Ireland"], "Country");
        section.AddParagraph("Kind: ").AddRadioButton("kind", "single", true).AddText("Single ").AddRadioButton("kind", "family").AddText("Family");
        section.AddCheckBox("rules", "I have read the rules");
        section.AddPageBreak();
        section.Add(new TextField("notes") { Label = "Notes", Lines = 3 });
        section.AddRadioButton("kind", "student", "Student");
        return doc;
    }

    private static void Fill(PdfDocument pdf)
    {
        var form = pdf.Form!;
        form["case"].SetValue("17-B");
        form["name"].SetValue("Zoé Łukasz");
        form["country"].SetValue("Ireland");
        form["kind"].SetValue("student");
        form["rules"].SetChecked(true);
        form["notes"].SetValue("One\nTwo");
    }

    private static string Values(PdfDocument pdf) => string.Join("; ", pdf.Form!.Fields.Select(field => field.Name + "=" + field.Value?.ReplaceLineEndings("|")));
    private const string Filled = "case=17-B; name=Zoé Łukasz; country=Ireland; kind=student; rules=Yes; notes=One|Two";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public static void ItIsFilledInAndFlattened(bool tagged, bool saved)
    {
        var pdf = Application(tagged).Render();
        if (saved) pdf = RoundTrip(pdf);
        Fill(pdf);
        if (saved) { pdf = RoundTrip(pdf); Equal(Filled, Values(pdf)); }
        pdf.Form!.Flatten();
        Equal(0, pdf.Warnings.Count);
        byte[] file = pdf.ToArray();
        pdf = RoundTrip(pdf);
        True(pdf.Form is null && pdf.Pages.All(page => !WidgetsOn(page).Any()), "no field is left");
        pdf.CompressObjects = false;
        string raw = Encoding.Latin1.GetString(pdf.ToArray());
        True(!raw.Contains("/Widget") && !raw.Contains("/FT") && !raw.Contains("XXNuxPdf"), "nor in the file");
        if (IndependentReader.Name is null) return;
        string first = IndependentReader.TextOf(file, page: 1), second = IndependentReader.TextOf(file, page: 2);
        foreach (string text in new[] { "17-B", "Zoé Łukasz", "Ireland" }) True(first.Contains(text), text);
        foreach (string text in new[] { "17-B", "One", "Two" }) True(second.Contains(text), text);
    }

    /// <summary>What was drawn on the page before is beneath what the fields show, however the program drew it.</summary>
    [Fact]
    public static void AFlattenedValueIsOverWhatWasDrawnBefore()
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage();
        page.Graphics.DrawRectangle(null, PdfColor.LightGray, new PdfRect(0, 0, page.Width, page.Height));
        page.AddField(new PdfRect(10, 10, 100, 20), new TextField("a") { Value = "x", Background = null });
        pdf.Form!.Flatten();
        page.Graphics.DrawString("after", new PdfFont(PdfFontFace.Helvetica, 10), PdfColor.Black, 10, 100);
        string content = ContentOf(RoundTrip(pdf).Pages[0]);
        True(content.IndexOf(" re f", StringComparison.Ordinal) < content.IndexOf(" Do", StringComparison.Ordinal) && content.IndexOf(" Do", StringComparison.Ordinal) < content.IndexOf("(after)", StringComparison.Ordinal), content);
    }

    // ---- pages ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFieldGoesWithItsLastPage(bool saved)
    {
        var pdf = Application().Render();
        if (saved) pdf = RoundTrip(pdf);
        pdf.RemovePage(1);
        Equal("case, name, country, kind, rules", string.Join(", ", pdf.Form!.Fields.Select(field => field.Name)));
        Equal("single, family", string.Join(", ", pdf.Form["kind"].States));
        pdf.Form["case"].SetValue("x");
        pdf = RoundTrip(pdf);
        Equal(5, pdf.Form!.Fields.Count);
        pdf.AddPage();
        pdf.RemovePage(0);
        True(pdf.Form is null or { Fields.Count: 0 }, "no field is left");
        // And a new one can be made then, also of the same name.
        pdf.Pages[0].AddField(new PdfRect(10, 10, 100, 20), new TextField("name") { Value = "new" });
        pdf = RoundTrip(pdf);
        Equal("name=new", Values(pdf));
    }

    [Fact]
    public static void TheValueOfAButtonThatWentWithItsPageIsFree()
    {
        var pdf = new PdfDocument();
        var area = new PdfRect(50, 50, 14, 14);
        foreach (string value in new[] { "single", "group" }) pdf.AddPage().AddField(area, new RadioButton("kind", value));
        pdf.RemovePage(0);
        pdf.Pages[0].AddField(area, new RadioButton("kind", "single"));
        Equal("group, single", string.Join(", ", pdf.Form!["kind"].States));
        Equal(0, pdf.Form["kind"].Dictionary.GetInt("Ff") & 1 << 25, "no two of one value");
        Assert.Throws<InvalidOperationException>(() => pdf.Pages[0].AddField(area, new RadioButton("kind", "single")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFieldThatIsAddedBetweenRemovedPagesIsFollowed(bool another)
    {
        // After the second page that goes, the pages of each field are known and not looked for again.
        var pdf = new PdfDocument();
        var area = new PdfRect(50, 50, 90, 18);
        var early = new TextField("early");
        for (int i = 0; i < 6; i++) pdf.AddPage().AddField(area, i == 5 ? early : new TextField("f" + i));
        for (int i = 0; i < 3; i++) { pdf.RemovePage(0); Equal(5 - i, pdf.Form!.Fields.Count); }
        // f3, f4 and "early" are left, on a page each.
        pdf.Pages[0].AddField(area, another ? early : new TextField("late"));
        pdf.RemovePage(another ? 2 : 0);
        Equal(another ? "f3, f4, early" : "f4, early", string.Join(", ", pdf.Form!.Fields.Select(field => field.Name)));
        Equal(another ? "f3, f4, early" : "f4, early", string.Join(", ", RoundTrip(pdf).Form!.Fields.Select(field => field.Name)));
    }

    [Fact]
    public static void ACutValueStaysReportedWhenAPlaceWithRoomIsAdded()
    {
        var pdf = new PdfDocument();
        var page = pdf.AddPage();
        var field = new TextField("t") { Value = "a value that is fairly long for a field" };
        int Cut() => pdf.Warnings.Count(warning => warning.Kind == PdfWarningKind.FieldValueCut);
        page.AddField(new PdfRect(50, 20, 400, 18), field);
        Equal(0, Cut());
        page.AddField(new PdfRect(50, 50, 40, 18), field);
        Equal(1, Cut());
        page.AddField(new PdfRect(50, 80, 400, 18), field);
        Equal(1, Cut(), "the narrow place still cuts it");
        pdf.Form!["t"].SetValue("ok");
        Equal(0, Cut());
    }

    [Fact]
    public static void AFormThatHasTheNameOfTheFontForAnotherKeepsIt()
    {
        var made = new PdfDocument();
        made.AddPage().AddField(new PdfRect(50, 50, 90, 18), new TextField("old") { TextStyle = { Font = PdfFontFamily.Helvetica }, Value = "x" });
        var fonts = made.Form!.Dictionary.GetDict("DR")!.GetDict("Font")!;
        var other = fonts["Helvetica"]!;
        // Two names of the new font are taken already.
        fonts["Arimo"] = fonts["ArimoRegular"] = fonts["Arimo_2"] = fonts["ArimoRegular_2"] = other;
        var pdf = RoundTrip(made);
        pdf.Pages[0].AddField(new PdfRect(50, 80, 90, 18), new TextField("new") { Value = "y" });
        pdf = RoundTrip(pdf);
        fonts = pdf.Form!.Dictionary.GetDict("DR")!.GetDict("Font")!;
        string name = Regex.Match(pdf.Form["new"].Dictionary.GetText("DA")!, @"/(\S+) \S+ Tf").Groups[1].Value;
        True(name.EndsWith("_3"), name);
        True(fonts.GetDict(name)!.GetName("BaseFont")!.Contains("Arimo"), "the new font has a name of its own");
        foreach (string taken in new[] { "Arimo", "Arimo_2" }) Equal("Helvetica", fonts.GetDict(taken)!.GetName("BaseFont"));
    }

    [Fact]
    public static void AFieldInAGroupOfAFileIsWhatTheProgramSays()
    {
        // The group hands down: read-only and of several lines, 3 characters, a value, a size, and text at the right. So does the one around it.
        byte[] file = RawPdf.Build("/Root 1 0 R",
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R] /DA (/Helv 10 Tf 0 g) /DR <</Font <</Helv 8 0 R>> >> >> >>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 400 400] /Annots [6 0 R 7 0 R]>>",
            "<</T (outer) /Kids [5 0 R] /DV (default) /Q 2>>",
            "<</T (address) /Parent 4 0 R /Kids [6 0 R 7 0 R] /FT /Tx /Ff 4097 /MaxLen 3 /V (abc) /Opt [(x)]>>",
            "<</T (city) /Parent 5 0 R /Type /Annot /Subtype /Widget /Rect [10 10 100 50]>>",
            "<</T (zip) /Parent 5 0 R /Type /Annot /Subtype /Widget /Rect [10 60 100 100] /Ff 0 /V (own)>>",
            "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>");
        var pdf = PdfDocument.Open(file);
        string Said(string name)
        {
            var field = pdf.Form![name];
            object? Of(string key) { for (PdfDictionary? at = field.Dictionary; at is not null; at = at.GetDict("Parent")) if (at.Get(key) is { } found) return found is PdfString text ? text.ToText() : (found as PdfNumber)?.Value; return null; }
            return $"{field.Type} {field.Value} {field.IsReadOnly} {field.MaxLength} {Of("Ff")} {Of("Q")} {Of("DV")}";
        }
        string[] old = ["outer.address.city", "outer.address.zip"];
        var before = old.Select(Said).ToList();
        Equal("Text abc True 3 4097 2 default | Text own False 3 0 2 default", string.Join(" | ", before));
        pdf.Pages[0].AddField(new PdfRect(200, 10, 90, 18), new TextField("outer.address.street") { Value = "12345" });
        pdf.Pages[0].AddField(new PdfRect(200, 40, 14, 14), new CheckBox("outer.address.home.same"));
        pdf.Pages[0].AddField(new PdfRect(200, 70, 90, 18), new TextField("outer.address.none"));
        // A group of buttons of which none is chosen has no value of its own.
        pdf.Pages[0].AddField(new PdfRect(200, 90, 14, 14), new RadioButton("outer.address.choice", "abc"));
        for (int round = 0; round < 2; round++)
        {
            Equal(string.Join(" | ", before), string.Join(" | ", old.Select(Said)), "the fields that were there are what they were");
            Equal("Text 12345 False   0 ", Said("outer.address.street"));
            Equal("CheckBox Off False    ", Said("outer.address.home.same"));
            Equal("Text  False   0 ", Said("outer.address.none"));
            Equal("RadioGroup  False  49152  ", Said("outer.address.choice"));
            pdf = RoundTrip(pdf);
        }
    }

    [Theory]
    [InlineData("", "ReadOnly 5", "free 2")]
    [InlineData("/Parent 4 0 R", "ReadOnly 5", "ReadOnly 2")]
    [InlineData("/Parent 5 0 R", "ReadOnly 5", "free 2")]
    public static void FieldsInDamagedGroupsAreWhatTheyWere(string parentOfSub, string ofFirst, string ofSecond)
    {
        // The group "sub" is in "g", and names no parent, or itself. And with the right one, "g" names "sub" as its own, so that the way up is a ring.
        foreach (bool ring in new[] { false, true })
        {
            if (ring && parentOfSub != "/Parent 4 0 R") continue;
            byte[] file = RawPdf.Build("/Root 1 0 R",
                "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R] /DA (/Helv 10 Tf 0 g)>> >>",
                "<</Type /Pages /Kids [3 0 R] /Count 1>>",
                "<</Type /Page /Parent 2 0 R /MediaBox [0 0 400 400] /Annots [6 0 R 7 0 R]>>",
                $"<</T (g) /Kids [5 0 R 6 0 R] /Ff 1 {(ring ? "/Parent 5 0 R" : "/MaxLen 5")}>>",
                $"<</T (sub) {parentOfSub} /Kids [7 0 R] /MaxLen 2>>",
                "<</T (a) /FT /Tx /Parent 4 0 R /Type /Annot /Subtype /Widget /Rect [10 10 100 50]>>",
                "<</T (b) /FT /Tx /Parent 5 0 R /Type /Annot /Subtype /Widget /Rect [10 60 100 100]>>");
            var pdf = PdfDocument.Open(file);
            string Said(string name) => $"{(pdf.Form![name].IsReadOnly ? "ReadOnly" : "free")} {pdf.Form[name].MaxLength}";
            void Same()
            {
                Equal(ring ? "ReadOnly 2" : ofFirst, Said("g.a"));
                Equal(ofSecond, Said("g.sub.b"));
            }
            Same();
            foreach (string name in new[] { "g.new", "g.sub.new" })
            {
                pdf.Pages[0].AddField(new PdfRect(200, 10, 90, 18), new TextField(name));
                Same();
                Equal("free ", Said(name));
            }
            pdf = PdfDocument.Open(pdf.ToArray());
            Same();
            foreach (string name in new[] { "g.new", "g.sub.new" }) Equal("free ", Said(name));
        }
    }

    [Fact]
    public static void AGroupThatWentWithItsPageIsMadeAnew()
    {
        var pdf = new PdfDocument();
        var area = new PdfRect(10, 10, 100, 20);
        var both = new TextField("g.both");
        pdf.AddPage().AddField(area, new TextField("g.one"));
        pdf.Pages[0].AddField(area, both);
        pdf.AddPage();
        pdf.RemovePage(0);
        pdf.Pages[0].AddField(area, new TextField("g.two") { Value = "2" });
        pdf.Pages[0].AddField(area, both);
        pdf.Pages[0].AddField(area, new TextField("g.one") { Value = "1" });
        Equal("g.two=2; g.both=; g.one=1", Values(RoundTrip(pdf)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ItsPagesAreImported(bool saved)
    {
        var source = Application().Render();
        if (saved) source = RoundTrip(source);
        Fill(source);
        var target = new PdfDocument();
        target.ImportPages(source);
        target = RoundTrip(target);
        Equal(Filled, Values(target));
        Equal("|France|Ireland", string.Join("|", target.Form!["country"].Options));
        Equal("1, 2", string.Join(", ", Places(target, "case").Select(place => place.Page)));
        target.Form["country"].SetValue("");
        Equal("", RoundTrip(target).Form!["country"].Value);
        Equal(Filled, Values(source));
    }

    [Fact]
    public static void TwoFormsAreMergedAndGetMoreFields()
    {
        var first = Application().Render();
        Fill(first);
        var second = new Document();
        second.AddSection().AddTextField("email", "E-mail").Value = "a@example.org";
        first.ImportPages(second.Render());
        first.Pages[2].AddField(new PdfRect(100, 300, 100, 20), new TextField("added") { Value = "here" });
        first = RoundTrip(first);
        Equal(Filled + "; email=a@example.org; added=here", Values(first));
        // The two bring the same built-in font under one name each: what is set is drawn right in all.
        foreach (string name in new[] { "name", "email", "added" }) first.Form![name].SetValue("Éa");
        first.Form!.Flatten();
        if (IndependentReader.Name is not null) Equal(3, Regex.Matches(IndependentReader.TextOf(TestOutput.Record(first.ToArray())), "Éa").Count);
    }

    [Fact]
    public static void AFormOfTheSameNamesCanBeImportedTwice()
    {
        var target = new PdfDocument();
        for (int i = 0; i < 2; i++) { var source = Application().Render(); target.ImportPages(source); }
        target = RoundTrip(target);
        Equal(12, target.Form!.Fields.Count);
        Equal(12, target.Form.Fields.Select(field => field.Name).Distinct().Count());
        // A name that is taken by an imported field is refused as every other.
        Assert.Throws<InvalidOperationException>(() => target.Pages[0].AddField(new PdfRect(1, 1, 50, 20), new TextField(target.Form.Fields[7].Name)));
    }

    // ---- protection -------------------------------------------------------------------------------------

    [Fact]
    public static void AProtectedFormIsFilledIn()
    {
        var pdf = Application().Render();
        pdf.Security.Encrypt("", "owner", PdfPermissions.Print | PdfPermissions.FillForms);
        byte[] file = TestOutput.Record(pdf.ToArray(), "owner");
        var opened = PdfDocument.Open(file);
        True(!opened.Security.HasOwnerAccess, "opened without the owner password");
        Fill(opened);
        opened = PdfDocument.Open(opened.ToArray());
        Equal(Filled, Values(opened));
        // Without that password a form is filled in, and not given new fields: such a document is not saved.
        opened.Pages[0].AddField(new PdfRect(10, 10, 100, 20), new TextField("more") { Value = "x" });
        Assert.Throws<PdfPasswordException>(() => opened.ToArray());
        var owned = PdfDocument.Open(file, "owner");
        owned.Pages[0].AddField(new PdfRect(10, 10, 100, 20), new TextField("more") { Value = "x" });
        Equal("x", PdfDocument.Open(TestOutput.Record(owned.ToArray(), "owner")).Form!["more"].Value);
    }

    // ---- tags -------------------------------------------------------------------------------------------

    /// <summary>The tags of a saved document in order, each with the tags above it.</summary>
    private static List<(string Path, PdfDictionary Tag)> Tags(PdfDocument pdf)
    {
        var all = new List<(string, PdfDictionary)>();
        void Walk(PdfDictionary tag, string above)
        {
            string path = above + "/" + tag.GetName("S");
            all.Add((path, tag));
            foreach (var kid in tag.Get("K") is PdfArray several ? several.Items : tag.Get("K") is { } one ? [one] : [])
                if (kid.Resolve() is PdfDictionary below && below.ContainsKey("S")) Walk(below, path);
        }
        foreach (var item in pdf.Catalog.GetDict("StructTreeRoot")!.GetArray("K")!.Items) Walk((PdfDictionary)item.Resolve(), "");
        return all;
    }

    private static IEnumerable<PdfDictionary> KidsOf(PdfDictionary tag) => (tag.Get("K") as PdfArray)?.Items.Select(item => item.Resolve()).OfType<PdfDictionary>() ?? [];

    [Fact]
    public static void TextAndFieldsOfALineAreReadInTheirOrder()
    {
        var doc = new Document { Title = "Order", Language = "en", Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        section.AddParagraph("From: ").AddField(new TextField("from") { Width = 80 }).AddText("  Paid by: ").AddDropDown("paid-by", ["Card"]);
        section.AddParagraph("I, ").AddTextField("who", 100).AddText(", agree ").AddCheckBox("agree").AddText(" to the rules.");
        section.AddParagraph("Kind: ").AddRadioButton("kind", "a").AddText("Single ").AddRadioButton("kind", "b").AddText("Family");
        var pdf = RoundTrip(doc.Render());
        string content = ContentOf(pdf.Pages[0]);
        string TextOfMark(int number) => string.Concat(Regex.Matches(Regex.Match(content, $@"/MCID {number}>>\s*BDC(.*?)EMC", RegexOptions.Singleline).Groups[1].Value, @"\(([^)]*)\) Tj").Select(m => m.Groups[1].Value)).Trim();
        var read = Tags(pdf).Where(tag => tag.Tag.GetName("S") == "P").Select(tag => string.Join(" | ", (tag.Tag.Get("K") is PdfArray kids ? kids.Items.Select(kid => kid.Resolve()) : [tag.Tag.Get("K")!])
            .Select(kid => kid is PdfNumber number ? TextOfMark(number.AsInt) : kid is PdfDictionary { } form && form.GetName("S") == "Form" ? "[field]" : "?"))).ToList();
        Equal("From: | [field] | Paid by: | [field]\nI, | [field] | , agree | [field] | to the rules.\nKind: | [field] | Single | [field] | Family", string.Join("\n", read));
    }

    [Fact]
    public static void EachPlaceOfAFieldHasATag()
    {
        var pdf = RoundTrip(Application(tagged: true).Render());
        var forms = Tags(pdf).Where(tag => tag.Path.EndsWith("/Form")).ToList();
        var widgets = pdf.Pages.SelectMany(WidgetsOn).ToList();
        Equal(9, widgets.Count);
        Equal(9, forms.Count);
        var named = forms.Select(form => KidsOf(form.Tag).Single()).ToList();
        foreach (var reference in named) Equal("OBJR", reference.GetName("Type"));
        True(widgets.All(widget => named.Exists(reference => ReferenceEquals(reference.GetDict("Obj"), widget))), "each is named by one");
        // In the text it is in the tag of its paragraph, where it is read. Those of the header, which is not read, are at the end.
        Equal("name, country, kind, kind, rules, notes, kind, case, case", string.Join(", ", named.Select(reference => NameOf(reference.GetDict("Obj")!))));
        True(forms.TrueForAll(form => form.Path == "/Document/P/Form"), string.Join(", ", forms.Select(form => form.Path)));
        // From the widget back to its tag.
        var numbers = pdf.Catalog.GetDict("StructTreeRoot")!.GetDict("ParentTree")!.GetArray("Nums")!;
        foreach (var widget in widgets)
        {
            int key = widget.GetInt("StructParent", -1);
            int at = Enumerable.Range(0, numbers.Count / 2).Single(i => (int)numbers.Number(2 * i) == key);
            True(numbers[2 * at + 1].Resolve() is PdfDictionary tag && KidsOf(tag).Any(kid => ReferenceEquals(kid.GetDict("Obj"), widget)), "the number leads to the tag");
        }
        // What is drawn beneath a radio button is decoration.
        foreach (var page in pdf.Pages)
        {
            string content = ContentOf(page);
            Equal(Regex.Matches(content, @"B[DM]C\b").Count, Regex.Matches(content, @"\bEMC\b").Count, "marked content is balanced");
            foreach (Match ring in Regex.Matches(content, @"(\S+ \S+ \S+ \S+ \S+ \S+ c\s+){4}h"))
                True(content.LastIndexOf("/Artifact", ring.Index, StringComparison.Ordinal) > content.LastIndexOf("EMC", ring.Index, StringComparison.Ordinal), "the ring is an artifact");
        }
    }

    [Fact]
    public static void AFieldInACellIsInTheTagOfTheCellAndARepeatedOneIsNotReadInTheTable()
    {
        var doc = new Document { Tagged = true, Title = "T", Language = "en" };
        var table = doc.AddSection().AddTable();
        table.AddColumn(); table.AddColumn();
        table.AddHeaderRow("Head").AddCell().Add(new TextField("top"));
        for (int i = 0; i < 60; i++) table.AddRow("Row").AddCell().Add(new TextField("f" + i));
        var pdf = RoundTrip(doc.Render());
        True(pdf.Pages.Count > 1, "several pages");
        var paths = Tags(pdf).Where(tag => tag.Path.EndsWith("/Form")).Select(tag => tag.Path).ToList();
        Equal(60 + pdf.Pages.Count, paths.Count);
        Equal(60, paths.Count(path => path.Contains("/TD/P/Form")));
        Equal(1, paths.Count(path => path.Contains("/TH/P/Form")));
        Equal(pdf.Pages.Count - 1, paths.Count(path => path == "/Document/P/Form"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void AFlattenedTaggedFormKeepsWhatItSays(bool saved)
    {
        var pdf = Application(tagged: true).Render();
        if (saved) pdf = RoundTrip(pdf);
        Fill(pdf);
        pdf.Form!.Flatten();
        pdf = RoundTrip(pdf);
        var forms = Tags(pdf).Where(tag => tag.Path.EndsWith("/Form")).ToList();
        Equal(9, forms.Count);
        PdfDictionary Print(PdfDictionary tag) => tag.Get("A") as PdfDictionary ?? (PdfDictionary)tag.GetArray("A")![0];
        Equal("tv, tv, rb, rb, cb, tv, rb, tv, tv", string.Join(", ", forms.Select(form => Print(form.Tag).GetName("Role"))));
        Equal("off, off, on, on", string.Join(", ", forms.Select(form => Print(form.Tag).GetName("checked")).OfType<string>()));
        Equal("Name", Print(forms[0].Tag).GetText("Desc"));
        // The drawing is content of the page with a number of the tag.
        foreach (var page in pdf.Pages)
        {
            string content = ContentOf(page);
            Equal(Regex.Matches(content, " Do Q").Count, Regex.Matches(content, @"/Form <</MCID \d+>> BDC q [^\n]* Do Q EMC").Count, "each drawing is in a tag");
            var numbers = Regex.Matches(content, @"/MCID (\d+)").Select(m => m.Groups[1].Value).ToList();
            Equal(numbers.Count, numbers.Distinct().Count(), "no number is there twice");
        }
    }

    [Fact]
    public static void AFieldAddedToAPageOfATaggedDocument()
    {
        var pdf = Application(tagged: true).Render();
        pdf.Pages[0].AddField(new PdfRect(300, 700, 80, 20), new RadioButton("more", "x"));
        var own = RoundTrip(pdf);
        Equal(10, Tags(own).Count(tag => tag.Path.EndsWith("/Form")));
        Equal("/Document/Form", Tags(own).Last().Path);
        // A file that came with its tags keeps them as they are.
        own.Pages[0].AddField(new PdfRect(300, 720, 80, 20), new RadioButton("last", "x"));
        own = RoundTrip(own);
        Equal(10, Tags(own).Count(tag => tag.Path.EndsWith("/Form")));
        Equal(7, own.Form!.Fields.Count(field => field.Name != "last"));
        Equal(Regex.Matches(ContentOf(own.Pages[0]), @"B[DM]C\b").Count, Regex.Matches(ContentOf(own.Pages[0]), @"\bEMC\b").Count, "marked content is balanced");
    }

    // ---- other forms ------------------------------------------------------------------------------------

    private static PdfDocument WithXfa(bool fields) => PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
    [
        $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{(fields ? "5 0 R" : "")}] /DR <</Font <<>>>> /DA (/Helv 10 Tf 0 g) /XFA [(datasets) 4 0 R]>>>>",
        "<</Type /Pages /Kids [3 0 R] /Count 1>>",
        $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots [{(fields ? "5 0 R" : "")}]>>",
        RawPdf.Stream("", "<xfa/>"u8.ToArray()),
        "<</Type /Annot /Subtype /Widget /FT /Tx /T (old) /Rect [20 200 220 220] /P 3 0 R /F 4>>",
    ]));

    [Fact]
    public static void AnXfaFormBesideTheFieldsIsTakenOut()
    {
        var pdf = WithXfa(fields: true);
        pdf.Pages[0].AddField(new PdfRect(10, 10, 100, 20), new TextField("new") { Value = "x" });
        True(!pdf.Form!.Dictionary.ContainsKey("XFA"), "it does not have the field");
        True(pdf.Warnings.Any(warning => warning.Message.Contains("Fields were added")), string.Join("; ", pdf.Warnings));
        Equal("old=; new=x", Values(PdfDocument.Open(pdf.ToArray())));
    }

    [Fact]
    public static void AnXfaFormAloneIsKept()
    {
        var pdf = WithXfa(fields: false);
        pdf.Pages[0].AddField(new PdfRect(10, 10, 100, 20), new TextField("new") { Value = "x" });
        True(pdf.Form!.Dictionary.ContainsKey("XFA"), "what was filled in is in it alone");
        True(pdf.Warnings.Any(warning => warning.Kind == PdfWarningKind.XfaFormNotRead && warning.Message.Contains("Fields were added")), string.Join("; ", pdf.Warnings));
        Assert.Throws<PdfNotSupportedException>(pdf.Form.Flatten);
    }

    [Theory]
    [InlineData("/AcroForm 7")]
    [InlineData("/AcroForm <<>>")]
    [InlineData("/AcroForm <</Fields 7 /DR 8 /DA 9>>")]
    [InlineData("/AcroForm <</Fields [] /DR <</Font [1 2]>>>>")]
    [InlineData("/AcroForm <</Fields [] /DR <</Font <</ArimoRegular 7 /ZaDb <</Type /Font /Subtype /Type1 /BaseFont /ZapfDingbats>>>>>>>>")]
    public static void ADamagedFormTakesAField(string form)
    {
        var pdf = PdfDocument.Open(RawPdf.Build("/Root 1 0 R",
        [
            $"<</Type /Catalog /Pages 2 0 R {form}>>",
            "<</Type /Pages /Kids [3 0 R] /Count 1>>",
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources <<>> /Annots 5>>",
        ]));
        pdf.Pages[0].AddField(new PdfRect(10, 10, 100, 20), new TextField("a") { Value = "x" });
        pdf.Pages[0].AddField(new PdfRect(10, 40, 20, 20), new CheckBox("b"));
        pdf = RoundTrip(pdf);
        Equal("a=x; b=Off", Values(pdf));
        pdf.Form!["a"].SetValue("y");
        True(Drawing(WidgetsOn(pdf.Pages[0]).First()).Contains("(y) Tj"), "it is drawn in its font");
    }

    // ---- many -------------------------------------------------------------------------------------------

    [Fact]
    public static void ManyFieldsTakeNoLongerEach()
    {
        static double Seconds(int count)
        {
            var watch = Stopwatch.StartNew();
            var pdf = new PdfDocument();
            var shared = new TextField("shared") { Value = "x" };
            for (int i = 0; i < count; i++)
            {
                if (i % 50 == 0) pdf.AddPage();
                var page = pdf.Pages[^1];
                page.AddField(new PdfRect(20, 10 + 14 * (i % 50), 100, 12), new TextField("g" + i % 7 + ".f" + i) { Value = "x" });
                page.AddField(new PdfRect(220, 10 + 14 * (i % 50), 100, 12), shared);
                page.AddField(new PdfRect(420, 10 + 14 * (i % 50), 12, 12), new RadioButton("r", "v" + i));
            }
            Equal(count + 2, PdfDocument.Open(pdf.ToArray()).Form!.Fields.Count);
            return watch.Elapsed.TotalSeconds;
        }
        Seconds(100);
        double few = Seconds(1000), many = Seconds(8000);
        InTime(many < 24 * few + 1, $"1,000 took {few:0.00} s and 8,000 took {many:0.00} s");
    }

    /// <summary>Random forms: whatever the sizes and the nesting, each field is in the form once, and on the page it is on.</summary>
    [Fact]
    public static void RandomFormsAreSound()
    {
        for (int seed = 0; seed < LongRun.Cases(120); seed++)
        {
            var random = new Random(seed);
            var doc = new Document { Title = "Random", Language = "en", Tagged = random.Next(2) == 0 };
            var section = doc.AddSection();
            int number = 0;
            string Words() => string.Join(' ', Enumerable.Repeat("word", random.Next(20)));
            FormField New()
            {
                string name = (random.Next(3) == 0 ? "group." : "") + "f" + number++;
                FormField field = random.Next(4) switch
                {
                    0 => new TextField(name) { Lines = random.Next(4) == 0 ? 1 + random.Next(80) : 1, Value = Words() },
                    1 => new CheckBox(name) { IsChecked = random.Next(2) == 0 },
                    2 => new RadioButton(name, "x"),
                    _ => new DropDown(name, ["a", "b"]) { Required = random.Next(2) == 0, Value = random.Next(2) == 0 ? "b" : "" },
                };
                field.Label = random.Next(2) == 0 ? Words() : null;
                field.Width = random.Next(3) == 0 ? random.Next(700) : null;
                if (random.Next(4) == 0) field.TextStyle.Size = 1 + random.Next(80);
                if (random.Next(5) == 0) field.Border = random.Next(2) == 0 ? null : new PdfPen(PdfColor.Black, random.Next(12));
                if (random.Next(5) == 0) field.SpaceBefore = random.Next(500);
                return field;
            }
            void Fill(BlockContainer into, int depth)
            {
                for (int i = 1 + random.Next(6); i > 0; i--)
                    switch (random.Next(depth < 2 ? 6 : 3))
                    {
                        case 0: into.Add(New()); break;
                        case 1:
                            var p = into.AddParagraph(Words()).AddField(New()).AddText(Words());
                            for (int k = random.Next(3); k > 0; k--) p.AddField(New());
                            p.Alignment = (TextAlignment)random.Next(4);
                            p.LeftIndent = random.Next(4) == 0 ? random.Next(600) : 0;
                            if (random.Next(5) == 0) p.LineHeight = 1 + random.Next(30);
                            break;
                        case 2: into.AddParagraph(Words()); break;
                        case 3: Fill(into.AddTextFrame(random.Next(400), random.Next(400), random.Next(300)).Content, depth + 1); break;
                        default:
                            var table = into.AddTable();
                            table.CellPadding = random.Next(8);
                            int columns = 1 + random.Next(4);
                            for (int k = 0; k < columns; k++) table.AddColumn(random.Next(3) == 0 ? random.Next(200) : null);
                            table.HeaderRowCount = random.Next(2);
                            for (int rows = 1 + random.Next(4); rows > 0; rows--)
                            {
                                var row = table.AddRow();
                                if (random.Next(5) == 0) row.Height = 5 + random.Next(60);
                                for (int k = 0; k < columns; k++) Fill(row.AddCell(), depth + 1);
                            }
                            break;
                    }
            }
            Fill(section, 0);
            if (random.Next(2) == 0) section.Header.Add(New());
            var made = doc.Render();
            var pdf = RoundTrip(made);
            True(pdf.Warnings.Count == 0, $"seed {seed}: " + string.Join("; ", pdf.Warnings));
            True(!doc.Warnings.Any(warning => warning.Kind == LayoutWarningKind.DuplicateFieldName), $"seed {seed}: no name is there twice");
            var there = pdf.Pages.SelectMany(WidgetsOn).Select(NameOf).Distinct().Order().ToList();
            Equal(string.Join(" ", there), string.Join(" ", pdf.Form?.Fields.Select(field => field.Name).Order() ?? Enumerable.Empty<string>()), $"seed {seed}: fields");
            foreach (var page in pdf.Pages)
            {
                string content = ContentOf(page);
                Equal(Regex.Matches(content, @"B[DM]C\b").Count, Regex.Matches(content, @"\bEMC\b").Count, $"seed {seed}: marked content");
                foreach (var widget in WidgetsOn(page)) True(widget.GetArray("Rect") is { } r && r.Number(2) > r.Number(0) && r.Number(3) > r.Number(1), $"seed {seed}: each has a place");
            }
            if (doc.Tagged) Equal(pdf.Pages.Sum(page => WidgetsOn(page).Count()), Tags(pdf).Count(tag => tag.Path.EndsWith("/Form")), $"seed {seed}: tags");
            pdf.Form?.Flatten();
            True(RoundTrip(pdf).Form is null, $"seed {seed}: flattened");
        }
    }
}

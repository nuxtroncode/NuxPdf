using NuxPdf;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// After a page is removed, the form has the fields that the saved file will have, and a field that went with the page
/// is not set without a word (NUXPDF-206).
/// </summary>
public static class FieldsOfRemovedPagesTests
{
    private const string Text = "/Type /Annot /Subtype /Widget /FT /Tx /F 4 /DA (/F 10 Tf 0 g)";

    /// <summary>
    /// Three pages. "first" is on page 1, "second" on page 2, "both" on both, "person.name" on page 1 and "person.city" on page 2.
    /// "pick" has a button a on page 1 and a button b on page 2. Two entries have the name "twice": one on page 1, one on page 2. The third
    /// page has nothing.
    /// </summary>
    private static byte[] Form(string form = "") => RawPdf.Build("/Root 1 0 R", [
        $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [10 0 R 11 0 R 12 0 R 15 0 R 18 0 R 21 0 R 22 0 R] /DR <</Font <</F 9 0 R>>>> {form}>>>>",
        "<</Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Annots [10 0 R 13 0 R 16 0 R 19 0 R 21 0 R]>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Annots [11 0 R 14 0 R 17 0 R 20 0 R 22 0 R]>>",
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200]>>",
        "<</Type /XObject /Subtype /Form /BBox [0 0 10 10] /Length 0>>\nstream\n\nendstream",
        "null", "null",
        "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding>>",
        $"<<{Text} /T (first) /Rect [20 170 280 190]>>",
        $"<<{Text} /T (second) /Rect [20 170 280 190]>>",
        "<</FT /Tx /T (both) /Kids [13 0 R 14 0 R]>>",
        $"<<{Text.Replace("/FT /Tx", "", StringComparison.Ordinal)} /Parent 12 0 R /Rect [20 140 30 160]>>",
        $"<<{Text.Replace("/FT /Tx", "", StringComparison.Ordinal)} /Parent 12 0 R /Rect [20 140 280 160]>>",
        "<</T (person) /Kids [16 0 R 17 0 R]>>",
        $"<<{Text} /T (name) /Parent 15 0 R /Rect [20 110 280 130]>>",
        $"<<{Text} /T (city) /Parent 15 0 R /Rect [20 110 280 130]>>",
        "<</FT /Btn /Ff 32768 /T (pick) /Kids [19 0 R 20 0 R]>>",
        "<</Type /Annot /Subtype /Widget /F 4 /Parent 18 0 R /Rect [20 80 30 90] /AS /Off /AP <</N <</a 6 0 R>>>>>>",
        "<</Type /Annot /Subtype /Widget /F 4 /Parent 18 0 R /Rect [20 80 30 90] /AS /Off /AP <</N <</b 6 0 R>>>>>>",
        $"<<{Text} /T (twice) /V (of page 1) /Rect [20 50 280 70]>>",
        $"<<{Text} /T (twice) /V (of page 2) /Rect [20 50 280 70]>>"]);

    private static string Listed(PdfDocument doc) => string.Join(", ", (doc.Form?.Fields ?? []).Select(field => $"{field.Name}={field.Value}{(field.States.Count > 0 ? "[" + string.Join(' ', field.States) + "]" : "")}"));

    private static PdfDocument Reopened(PdfDocument doc) => PdfDocument.Open(TestOutput.Record(doc.ToArray()));

    [Fact]
    public static void TheListIsThatOfTheSavedFile()
    {
        foreach (bool readBefore in new[] { true, false })
            foreach (var (pages, expected) in new (int[], string)[]
            {
                ([0], "second=, both=, person.city=, pick=[b], twice=of page 2"),
                ([1], "first=, both=, person.name=, pick=[a], twice=of page 1"),
                ([2], "first=, second=, both=, person.name=, person.city=, pick=[a b], twice=of page 1"),
                ([1, 0], ""),
            })
            {
                var doc = PdfDocument.Open(Form());
                var all = readBefore ? doc.Form!.Fields : [];
                foreach (int page in pages) doc.RemovePage(page);
                Equal(expected, Listed(doc), "before the save:");
                Equal(expected, Listed(Reopened(doc)), "in the file:");
                Equal(expected, Listed(doc), "after the save:");
                Equal(readBefore ? 7 : 0, all.Count, "a list that was handed out stays as it is:");
            }
    }

    [Fact]
    public static void AFieldThatWentIsNotSetWithoutAWord()
    {
        foreach (int saves in new[] { 0, 1 })
        {
            var doc = PdfDocument.Open(Form());
            var (field, name) = (doc.Form!["first"], doc.Form["person.name"]);
            doc.RemovePage(0);
            for (int i = 0; i < saves; i++) doc.ToArray();
            foreach (var one in new[] { field, name })
                Equal($"Field '{one.Name}' cannot be set: it was only on pages that have been removed, and it is no longer part of the document.",
                    Assert.Throws<InvalidOperationException>(() => one.SetValue("lost")).Message);
            Equal(null, field.Value, "nothing was changed:");
            Equal(null, doc.Form.FindField("first"));
            Assert.StartsWith("The form has no field named 'first'. It was only on pages that have been removed. Its fields are: 'second', ", Assert.Throws<KeyNotFoundException>(() => doc.Form["first"]).Message);
            Assert.DoesNotContain("removed", Assert.Throws<KeyNotFoundException>(() => doc.Form["never"]).Message);
        }
        // The last field too, whose form the save takes out, with the list of its places.
        var last = PdfDocument.Open(Form());
        var held = last.Form!["both"];
        last.RemovePage(0);
        last.RemovePage(0);
        last.ToArray();
        Equal(null, last.Form);
        Assert.Contains("have been removed", Assert.Throws<InvalidOperationException>(() => held.SetValue("lost")).Message);
    }

    /// <summary>A field with a place on a page that stays is set there, also through what a program holds from before.</summary>
    [Fact]
    public static void AFieldThatIsElsewhereTooIsSetThere()
    {
        var doc = PdfDocument.Open(Form());
        var form = doc.Form!;
        var (both, twice, pick) = (form["both"], form["twice"], form["pick"]);
        doc.RemovePage(0);
        foreach (var field in new[] { both, twice }) field.SetValue("kept");
        // The narrow place of "both" went with its page, so nothing is cut.
        Equal(0, doc.Warnings.Count(warning => warning.Kind == PdfWarningKind.FieldValueCut), "warnings of a cut value:");
        Equal("kept", twice.Value);
        Equal(true, ReferenceEquals(twice, form["twice"]), "it is the same field:");
        // The button "a" went.
        Assert.Contains("Available: b.", Assert.Throws<ArgumentException>(() => pick.SetValue("a")).Message);
        pick.SetValue("b");
        Equal("second=, both=kept, person.city=, pick=b[b], twice=kept", Listed(Reopened(doc)));
        // Of two entries of one name, what is said of the value stays with the one that is left.
        var other = PdfDocument.Open(Form());
        other.Form!["twice"].SetValue(new string('m', 100));
        other.RemovePage(0);
        Equal(1, other.Warnings.Count(warning => warning.Kind == PdfWarningKind.FieldValueCut), "the value is cut on page 2 too:");
        other.Form["twice"].SetValue("ok");
        Equal(0, other.Warnings.Count(warning => warning.Kind == PdfWarningKind.FieldValueCut), "and then it is not:");
        doc.Form!.Flatten();
        Assert.Contains("kept", IndependentReader.TextOf(TestOutput.Record(doc.ToArray())));
    }

    /// <summary>The warnings about values go with their fields, and with them the request to viewers.</summary>
    [Fact]
    public static void TheWarningsOfAValueGoWithThePage()
    {
        var doc = PdfDocument.Open(Form());
        string cut = new('m', 100);
        doc.Form!["first"].SetValue(cut);
        doc.Form["second"].SetValue(cut);
        doc.Form["person.name"].SetValue("山田");
        doc.Form["person.name"].Dictionary.Set("MaxLen", 1);
        doc.Form["person.name"].SetValue("山田");
        PdfWarningKind[] Kinds() => [.. doc.Warnings.Select(warning => warning.Kind).Where(kind => kind != PdfWarningKind.ObjectRepaired).Order()];
        Equal(4, Kinds().Length, "warnings:");
        doc.RemovePage(0);
        Equal(PdfWarningKind.FieldValueCut, Assert.Single(Kinds()));
        Assert.Contains("'second'", doc.Warnings[^1].Message);
        Equal(null, Reopened(doc).Catalog.GetDict("AcroForm")!.Get("NeedAppearances"), "the file asks viewers to draw:");

        // Also where the form is to be read anew after an import. What the import brought may ask viewers too, so that stays.
        doc = PdfDocument.Open(Form());
        doc.Form!["first"].SetValue("山田");
        doc.ImportPages(PdfDocument.Open(Form()), 1, 1);
        doc.RemovePage(0);
        Equal(0, Kinds().Length);
    }

    /// <summary>A field that two pages list is in the document until both are removed. A widget that no page lists goes by the page it names.</summary>
    [Fact]
    public static void WhatIsStillInTheDocumentStays()
    {
        var doc = PdfDocument.Open(Form());
        doc.Pages[2].Dictionary["Annots"] = new PdfArray([doc.Pages[0].Dictionary.GetArray("Annots")!.Items[0]]);
        doc.RemovePage(0);
        Equal("first=, second=, both=, person.city=, pick=[b], twice=of page 2", Listed(doc), "page 3 shows it too:");
        Equal(Listed(doc), Listed(Reopened(doc)));
        doc.RemovePage(1);
        Equal("second=, both=, person.city=, pick=[b], twice=of page 2", Listed(doc));

        // A field that page 1 lists itself, and not only a place of it: what is beneath it goes too, though page 2 shows some of it.
        // Such a file is faulty, so it is not kept for qpdf.
        doc = PdfDocument.Open(Form());
        var fields = doc.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items;
        doc.Pages[0].Dictionary.GetArray("Annots")!.Items.Add(fields[3]);
        doc.RemovePage(0);
        Equal("second=, both=, pick=[b], twice=of page 2", Listed(doc));
        Equal(Listed(doc), Listed(PdfDocument.Open(doc.ToArray())));
        // But not what the form lists for itself as well.
        doc = PdfDocument.Open(Form());
        fields = doc.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items;
        fields.Add(((PdfDictionary)fields[3].Resolve()).GetArray("Kids")!.Items[1]);
        doc.Pages[0].Dictionary.GetArray("Annots")!.Items.Add(fields[3]);
        doc.RemovePage(0);
        Equal(5, doc.Form!.Fields.Count);
        Equal(5, PdfDocument.Open(doc.ToArray()).Form!.Fields.Count);

        doc = PdfDocument.Open(Form());
        doc.Pages[0].Dictionary.GetArray("Annots")!.Items.RemoveAt(0);
        doc.Form!["first"].Dictionary["P"] = doc.Pages[0].Dictionary;
        doc.RemovePage(0);
        Equal(null, doc.Form.FindField("first"));
        Equal(null, Reopened(doc).Form!.FindField("first"));
    }

    /// <summary>The order of calculation keeps what stays, an XFA form is taken out by the save, and a call that is refused takes nothing out.</summary>
    [Fact]
    public static void TheRestOfTheFormIsLeftToTheSave()
    {
        var doc = PdfDocument.Open(Form("/CO [10 0 R 11 0 R] /XFA 6 0 R"));
        var field = doc.Form!["first"];
        doc.RemovePage(0);
        Assert.Throws<InvalidOperationException>(() => field.SetValue("lost"));
        True(doc.Catalog.GetDict("AcroForm")!.ContainsKey("XFA"), "a refused call leaves the XFA form");
        var acro = Reopened(doc).Catalog.GetDict("AcroForm")!;
        Equal((1, false), (acro.GetArray("CO")!.Count, acro.ContainsKey("XFA")));
        Equal("second", ((PdfDictionary)acro.GetArray("CO")![0]).GetText("T"));

        // All fields gone, with an XFA form beside them: it is not taken for a form that was never read.
        doc = PdfDocument.Open(Form("/XFA 6 0 R"));
        doc.RemovePage(0);
        doc.RemovePage(0);
        Equal(0, doc.Form!.Fields.Count);
        doc.Form.Flatten();
        Equal(null, doc.Form);
    }

    /// <summary>A page that comes again with an import brings fields of its own. One that is held from before is set while the document has it.</summary>
    [Fact]
    public static void APageThatIsImportedAgainBringsItsOwnFields()
    {
        var doc = PdfDocument.Open(Form());
        var (first, second) = (doc.Form!["first"], doc.Form["second"]);
        doc.RemovePage(0);
        doc.ImportPages(PdfDocument.Open(Form()), 0, 1);
        Assert.Contains("have been removed", Assert.Throws<InvalidOperationException>(() => first.SetValue("lost")).Message);
        second.SetValue("kept");
        Equal(Listed(doc), Listed(Reopened(doc)));
        Equal("kept", doc.Form!["second"].Value);
        // The name was taken until the save, so the one that came has a number after it.
        doc.Form["first_2"].SetValue("came");
        Equal("came", Reopened(doc).Form!["first_2"].Value);
        doc.Form.Flatten();
        Assert.Contains("no longer part of the document", Assert.Throws<InvalidOperationException>(() => second.SetValue("lost")).Message);
    }

    /// <summary>A file opened without its owner password is not saved with a page less, and says so as before.</summary>
    [Fact]
    public static void ALockedFormIsRefusedByTheSaveAsBefore()
    {
        var made = PdfDocument.Open(Form());
        made.Security.Encrypt("", "owner", PdfPermissions.FillForms);
        var doc = PdfDocument.Open(made.ToArray());
        var field = doc.Form!["first"];
        doc.Form["second"].SetValue("ok");
        Equal("ok", PdfDocument.Open(doc.ToArray()).Form!["second"].Value);
        doc.RemovePage(0);
        Assert.Throws<InvalidOperationException>(() => field.SetValue("lost"));
        doc.Form["second"].SetValue("again");
        Assert.Throws<PdfPasswordException>(() => doc.ToArray());
    }

    /// <summary>Trees of fields by chance, with places on any page or none, entries of one name, and parts that several have: the list and the saved file agree.</summary>
    [Fact]
    public static void ListsAndFilesAgreeForRandomForms()
    {
        int went = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            const int pages = 4;
            var objects = new List<string> { "", "" };
            var annotations = Enumerable.Range(0, pages).Select(_ => new List<int>()).ToArray();
            for (int i = 0; i < pages; i++) objects.Add("");
            string Node(int number, int level, bool named)
            {
                string name = named ? $"/T ({(char)('a' + random.Next(6))})" : "";
                if (level < 3 && random.Next(3) == 0)
                {
                    bool fields = random.Next(2) == 0;
                    var kids = new List<int>();
                    for (int i = random.Next(4); i > 0; i--)
                    {
                        objects.Add("");
                        int kid = objects.Count;
                        kids.Add(kid);
                        objects[kid - 1] = $"<</Parent {number} 0 R {Node(kid, level + 1, fields)}>>";
                    }
                    if (kids.Count > 0 && random.Next(12) == 0) kids.Add(kids[0]);
                    if (random.Next(12) == 0) annotations[random.Next(pages)].Add(number);
                    return $"{name} /FT /Tx /V (v{number}) /Kids [{string.Join(' ', kids.Select(kid => kid + " 0 R"))}]";
                }
                int page = random.Next(pages);
                if (random.Next(10) > 0) annotations[page].Add(number);
                if (random.Next(12) == 0) annotations[random.Next(pages)].Add(number);
                return $"{name} /Type /Annot /Subtype /Widget /FT /Tx /V (v{number}) /Rect [0 0 90 20] {(random.Next(2) == 0 ? $"/P {3 + page} 0 R" : "")}";
            }
            var roots = new List<int>();
            for (int i = random.Next(1, 8); i > 0; i--)
            {
                objects.Add("");
                int root = objects.Count;
                roots.Add(root);
                objects[root - 1] = $"<<{Node(root, 0, true)}>>";
            }
            objects[0] = $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{string.Join(' ', roots.Select(root => root + " 0 R"))}]>>>>";
            objects[1] = $"<</Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(3, pages).Select(page => page + " 0 R"))}]>>";
            for (int i = 0; i < pages; i++) objects[2 + i] = $"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Annots [{string.Join(' ', annotations[i].Select(one => one + " 0 R"))}]>>";
            var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
            int before = doc.Form!.Fields.Count;
            for (int i = random.Next(1, pages); i > 0; i--)
            {
                doc.RemovePage(random.Next(doc.Pages.Count));
                if (random.Next(2) == 0) _ = doc.Form!.Fields.Count;
            }
            string listed = Listed(doc);
            went += before - doc.Form!.Fields.Count;
            Equal(Listed(PdfDocument.Open(doc.ToArray())), listed, $"seed {seed}:");
            Equal(listed, Listed(doc), $"seed {seed}, after the save:");
        }
        True(went > 200, $"only {went} fields went");
    }
}

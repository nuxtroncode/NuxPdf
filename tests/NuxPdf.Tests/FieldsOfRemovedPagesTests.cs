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
    private static byte[] Form(string form = "", string ofPage1 = "") => RawPdf.Build("/Root 1 0 R", [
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
        $"<<{Text} /T (twice) /V (of page 1) {ofPage1} /Rect [20 50 280 70]>>",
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
        long looked = 0, lookedWhole = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            const int pages = 8;
            var roots = new List<int>();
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
                    if (!fields && random.Next(8) == 0)
                    {
                        // One list of places for two fields.
                        objects.Add($"[{string.Join(' ', kids.Select(kid => kid + " 0 R"))}]");
                        int list = objects.Count;
                        objects.Add($"<</T (g) /FT /Tx /Kids {list} 0 R>>");
                        roots.Add(objects.Count);
                        return $"{name} /FT /Tx /V (v{number}) /Kids {list} 0 R";
                    }
                    return $"{name} /FT /Tx /V (v{number}) /Kids [{string.Join(' ', kids.Select(kid => kid + " 0 R"))}]";
                }
                int page = random.Next(pages);
                if (random.Next(10) > 0) annotations[page].Add(number);
                if (random.Next(12) == 0) annotations[random.Next(pages)].Add(number);
                return $"{name} /Type /Annot /Subtype /Widget /FT /{(random.Next(5) == 0 ? "Ch" : "Tx")} /V (v{number}) {(random.Next(4) == 0 ? "/MaxLen " + random.Next(1, 9) : "")} /Rect [0 0 90 20] {(random.Next(2) == 0 ? $"/P {3 + page} 0 R" : "")}";
            }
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
            // Beside it one whose fields are all gone through after each page, as they are once a dictionary was handed out.
            var whole = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
            var (held, heldOfWhole) = (doc.Form!.Fields, whole.Form!.Fields);
            whole.HandedOut = true;
            for (int i = 0; i < held.Count; i++)
                if (random.Next(3) == 0)
                    foreach (var one in new[] { held[i], heldOfWhole[i] }) one.SetValue(i % 2 == 0 ? "\u4e2d" : "far too long for the field that it is in");
            int before = held.Count;
            for (int i = random.Next(1, pages + 2); i > 0; i--)
            {
                // Now and then something else comes between.
                int between = random.Next(20), page = random.Next(doc.Pages.Count);
                foreach (var one in new[] { doc, whole })
                {
                    if (between == 0) one.ToArray();
                    if (between == 1) one.ImportPages(PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects])), 0, 2);
                    if (one.Pages.Count > 1) one.RemovePage(page);
                }
                int asks = random.Next(4);
                if (asks == 0) continue;
                foreach (var one in new[] { doc, whole }) _ = asks == 1 ? one.Form?.Fields.Count : one.Warnings.Count;
                Equal(All(whole, heldOfWhole, asks < 3), All(doc, held, asks < 3), $"seed {seed}, {doc.Pages.Count} pages left:");
            }
            string listed = Listed(doc);
            went += before - (doc.Form?.Fields.Count ?? 0);
            Equal(Listed(whole), listed, $"seed {seed}, both ways:");
            True(!doc.HandedOut, "the fields of the removed pages alone are to be looked at");
            (looked, lookedWhole) = (looked + doc.FieldsLookedAt, lookedWhole + whole.FieldsLookedAt);
            foreach (var one in new[] { doc, whole }) one.Reproducible = true;
            True(whole.ToArray().AsSpan().SequenceEqual(doc.ToArray()), $"seed {seed}: the files differ");
            Equal(Listed(PdfDocument.Open(doc.ToArray())), listed, $"seed {seed}:");
            Equal(listed, Listed(doc), $"seed {seed}, after the save:");
        }
        True(went > 200, $"only {went} fields went");
        True(looked < lookedWhole * 9 / 10, $"{looked} fields were looked at, and {lookedWhole} where each page has all of them gone through");

        // The fields that were held from the start, those that are listed, and what is said of them.
        static string All(PdfDocument doc, IReadOnlyList<PdfFormField> held, bool names) => string.Join('\n', held.Select(field => $"{field.Name}={field.Value} {field.Dict.GetText("V")} {field.Type} {field.MaxLength}")
            .Append(string.Join(' ', (doc.Form?.Fields ?? []).Select(field => held.ToList().IndexOf(field))))
            .Append(names ? string.Join(' ', held.Select(field => doc.Form?.FindField(field.Name) is { } first ? held.ToList().IndexOf(first) : -2)) : "").Concat(doc.Warnings.Select(warning => warning.Message)));
    }

    /// <summary>What a removed page costs follows its own fields, and not all pages and fields.</summary>
    [Fact]
    public static void ARemovedPageCostsWhatItsFieldsAre()
    {
        const int pages = 200, each = 5;
        var objects = new List<string>
        {
            $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{string.Join(' ', Enumerable.Range(3 + pages, pages * each).Select(one => one + " 0 R"))}]>>>>",
            $"<</Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(3, pages).Select(page => page + " 0 R"))}]>>",
        };
        for (int i = 0; i < pages; i++) objects.Add($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Annots [{string.Join(' ', Enumerable.Range(3 + pages + i * each, each).Select(one => one + " 0 R"))}]>>");
        // The first field of every page has one name: together they are one field.
        for (int i = 0; i < pages * each; i++) objects.Add($"<<{Text} /T ({(i % each == 0 ? "same" : "f" + i)}) /V (v{i}) /Rect [20 20 280 40]>>");
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
        var (last, same) = (doc.Form![$"f{pages * each - 1}"], doc.Form["same"]);
        for (int i = 1; i < pages; i++)
        {
            doc.RemovePage(0);
            Equal($"v{pages * each - 1}", last.Value);
            Equal($"v{i * each}", same.Value);
            Equal(same, doc.Form["same"]);
            Equal(null, doc.Form.FindField($"f{i * each - 1}"));
            Equal($"v{i * each + 1}", doc.Form[$"f{i * each + 1}"].Value);
            Equal(1 + (pages - i) * (each - 1), doc.Form.Fields.Count);
        }
        True(doc.FieldsLookedAt < 5 * pages * each, $"{doc.FieldsLookedAt} fields were looked at");
        Equal("same, f996, f997, f998, f999", string.Join(", ", doc.Form.Fields.Select(field => field.Name)));

        // What the program changes by hand counts from the next page on.
        doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
        last = doc.Form![$"f{pages * each - 1}"];
        var kept = doc.Form["f1"];
        for (int i = 0; i < 3; i++)
        {
            doc.RemovePage(1);
            _ = last.Value;
        }
        doc.Pages[1].Dictionary.GetArray("Annots")!.Add(doc.Pages[0].Dictionary.GetArray("Annots")![1]);
        doc.RemovePage(0);
        True(doc.Form.Fields.Contains(kept), "a field that was put on another page by hand stays");
        doc.RemovePage(0);
        True(!doc.Form.Fields.Contains(kept), "and goes with that page");
    }

    /// <summary>A name that fields of several types have leads to the first that is left, also where a page takes the first entry of one.</summary>
    [Fact]
    public static void ANameLeadsToTheFirstFieldThatIsLeft()
    {
        // On the pages: nothing, nothing, the text field, the choice, the text field again, the choice again.
        string[] types = ["Tx", "Ch", "Tx", "Ch"];
        var objects = new List<string>
        {
            "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [9 0 R 10 0 R 11 0 R 12 0 R]>>>>",
            "<</Type /Pages /Count 6 /Kids [3 0 R 4 0 R 5 0 R 6 0 R 7 0 R 8 0 R]>>",
        };
        for (int i = -2; i < 4; i++) objects.Add($"<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] {(i < 0 ? "" : $"/Annots [{9 + i} 0 R]")}>>");
        for (int i = 0; i < 4; i++) objects.Add($"<</Type /Annot /Subtype /Widget /FT /{types[i]} /F 4 /T (name) /V (v{i}) /Rect [20 20 280 40]>>");
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
        var (text, choice) = (doc.Form!.Fields[0], doc.Form.Fields[1]);
        foreach (var (first, value) in new[] { (text, "v0"), (text, "v0"), (choice, "v1"), (text, "v2"), (choice, "v3") })
        {
            doc.RemovePage(0);
            Equal(first, doc.Form["name"]);
            Equal(value, doc.Form["name"].Value);
        }
        True(!doc.HandedOut, "the names are to be followed without going through all");

        // The name is asked for only after all was gone through for another page.
        doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
        choice = doc.Form!.Fields[1];
        for (int i = 0; i < 4; i++)
        {
            if (i == 3)
            {
                _ = doc.Catalog;
                doc.AddPage();
            }
            doc.RemovePage(i == 3 ? doc.Pages.Count - 1 : 0);
            Equal("v1", choice.Value);
        }
        Equal(choice, doc.Form["name"]);
    }

    /// <summary>Whatever gives a dictionary to the program is noted, also from a callback and from a stream of the program in the middle of a call.</summary>
    [Fact]
    public static void WhatIsHandedOutIsNoted()
    {
        Noted("nothing", doc => { _ = doc.Form!.Fields[0].Value; doc.Pages[0].Graphics.DrawPath(null, PdfColor.Black, path => path.Rectangle(0, 0, 1, 1)); }, false);
        Noted("a save", doc => { using var memory = new MemoryStream(); doc.Save(memory); }, false);
        Noted("the catalog", doc => _ = doc.Catalog);
        Noted("the trailer", doc => _ = doc.Trailer);
        Noted("a page", doc => _ = doc.Pages[0].Dictionary);
        Noted("a field", doc => _ = doc.Form!["first"].Dictionary);
        Noted("a bookmark", doc => _ = doc.Outline.Add("one", doc.Pages[0]).Dictionary);
        Noted("the callback of DrawPath", doc => doc.Pages[2].Graphics.DrawPath(null, PdfColor.Black, path => { _ = doc.Catalog; path.Rectangle(0, 0, 1, 1); }));
        Noted("a field in it", doc => doc.Pages[2].Graphics.DrawPath(null, PdfColor.Black, path => { _ = doc.Form!["first"].Dictionary; path.Rectangle(0, 0, 1, 1); }));
        Noted("a stream", doc => { using var asking = new AskingStream(() => _ = doc.Catalog); doc.Save(asking); });
        Noted("a stream of a protected file", doc => { using var asking = new AskingStream(() => _ = doc.Catalog); doc.Save(asking); }, secret: true);

        static void Noted(string what, Action<PdfDocument> act, bool noted = true, bool secret = false)
        {
            byte[] file = Form();
            if (secret)
            {
                var plain = PdfDocument.Open(file);
                plain.Security.Encrypt("user", "owner");
                file = plain.ToArray();
            }
            var doc = PdfDocument.Open(file, secret ? "owner" : null);
            act(doc);
            Equal(noted, doc.HandedOut, what);
        }
    }

    private sealed class AskingStream(Action ask) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) { ask(); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { ask(); base.Write(buffer); }
    }

    /// <summary>A field that a program kept can be read after the form was flattened and pages were removed before and after.</summary>
    [Fact]
    public static void AFieldIsReadAfterFlattenAndRemoval()
    {
        // The place on page 1 names its page, which does not list it.
        string file = System.Text.Encoding.Latin1.GetString(Form(ofPage1: "/P 3 0 R")).Replace("19 0 R 21 0 R]", "19 0 R       ]", StringComparison.Ordinal);
        var doc = PdfDocument.Open(System.Text.Encoding.Latin1.GetBytes(file));
        var twice = doc.Form!["twice"];
        for (int i = 0; i < 2; i++)
        {
            doc.AddPage();
            doc.RemovePage(doc.Pages.Count - 1);
            Equal("of page 1", twice.Value);
        }
        doc.Form.Flatten();
        doc.RemovePage(0);
        _ = twice.Value;
        Equal("", Listed(doc));
        Throws<InvalidOperationException>(() => twice.SetValue("x"));
    }

    /// <summary>Warnings of fields whose first entry went are put anew in the order of the file, whatever order the page lists the fields in.</summary>
    [Fact]
    public static void WarningsStayInTheOrderOfTheFile()
    {
        string said = "";
        foreach (bool whole in new[] { true, false })
        {
            // On page 3 the two are listed the other way round.
            var objects = new List<string>
            {
                "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [7 0 R 8 0 R 9 0 R 10 0 R]>>>>",
                "<</Type /Pages /Count 4 /Kids [3 0 R 4 0 R 5 0 R 6 0 R]>>",
                "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200]>>",
                "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200]>>",
                "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Annots [8 0 R 7 0 R]>>",
                "<</Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Annots [9 0 R 10 0 R]>>",
            };
            foreach (string name in new[] { "a", "b", "a", "b" }) objects.Add($"<<{Text} /T ({name}) /MaxLen 3 /Rect [20 20 280 40]>>");
            var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", [.. objects]));
            foreach (var field in doc.Form!.Fields) field.SetValue("too long");
            doc.HandedOut = whole;
            for (int i = 0; i < 3; i++)
            {
                doc.RemovePage(0);
                // Each name has one, and one for being there twice.
                Equal(4, doc.Warnings.Count);
            }
            string now = string.Join('\n', doc.Warnings.Select(warning => warning.Message));
            if (whole) said = now; else Equal(said, now);
        }
    }

    /// <summary>All that is read of a field that was kept in a variable is that of the entry that is left.</summary>
    [Fact]
    public static void AKeptFieldIsTheEntryThatIsLeft()
    {
        byte[] file = Form(ofPage1: "/MaxLen 3 /Ff 1");
        foreach (var (read, expected) in new (Func<PdfFormField, object?>, object?)[]
        {
            (field => field.Dictionary.GetText("V"), "of page 2"),
            (field => field.MaxLength, null),
            (field => field.IsReadOnly, false),
        })
        {
            var doc = PdfDocument.Open(file);
            var twice = doc.Form!["twice"];
            Equal(3, twice.MaxLength);
            True(twice.IsReadOnly, "the first entry is read-only");
            doc.RemovePage(0);
            Equal(expected, read(twice));
        }
    }

    /// <summary>What only NuxPdf asked viewers for, because of a field that went with its page, is not carried into another document.</summary>
    [Fact]
    public static void ARequestToDrawFieldsIsNotImportedForAFieldThatWent()
    {
        foreach (bool ofTheFile in new[] { false, true })
        {
            var source = PdfDocument.Open(Form(ofTheFile ? "/NeedAppearances true" : ""));
            source.Form!["first"].SetValue("\u4e2d\u6587");
            source.RemovePage(0);
            var target = new PdfDocument();
            target.ImportPages(source);
            Equal(ofTheFile, target.Catalog.GetDict("AcroForm")!.ContainsKey("NeedAppearances"));
        }
    }
}

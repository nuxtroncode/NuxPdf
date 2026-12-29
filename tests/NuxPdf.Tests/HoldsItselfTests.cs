using System.Text;
using NuxPdf;
using NuxPdf.Layout;
using NuxPdf.Objects;
using Xunit;
using static TestSupport;

/// <summary>
/// What holds itself, directly or through others, and what is nested without end or nearly so, is refused with an
/// exception (NUXPDF-117). Before, it used up the stack, which ends the process: with the check taken out, these
/// tests end the test run.
/// </summary>
public static class HoldsItselfTests
{
    private static string RefusedByLayout(Document doc)
    {
        string message = Assert.Throws<InvalidOperationException>(() => doc.Render()).Message;
        // The RTF goes the same way through the content, and has the same refusal.
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => doc.ToRtf()).Message);
        return message;
    }

    [Fact]
    public static void ATableInItsOwnCellIsRefused()
    {
        var doc = new Document();
        doc.AddSection().AddParagraph("before");
        var table = doc.AddSection().AddTable();
        table.AddRow("Total", "x");
        table.AddRow("y", "z")[1].Add(table);
        Assert.Equal("A table that begins \"Total\" in the text of section 2 holds itself: row 2, cell 2 > the table again. That has no end, so it cannot be laid out. " +
            "Take it out of there, or make a new table for that place.", RefusedByLayout(doc));
        // Taken out, the document is laid out.
        table.Rows[1].Cells[1].Blocks.Remove(table);
        Assert.Equal(2, doc.Render().Pages.Count);
    }

    [Fact]
    public static void AFrameInItsOwnContentIsRefused()
    {
        var doc = new Document();
        var frame = doc.AddSection().AddTextFrame(0, 0);
        frame.Content.Add(frame);
        Assert.StartsWith("A text frame in the text of section 1 holds itself: the text frame again.", RefusedByLayout(doc));
    }

    [Theory, InlineData("header"), InlineData("footer"), InlineData("text")]
    public static void ALongerCircleIsRefusedWhereverItStarts(string part)
    {
        var doc = new Document();
        var section = doc.AddSection();
        var into = part == "header" ? section.Header : part == "footer" ? section.Footer : section;
        var outer = into.AddTable();
        var table = outer.AddRow("outside").AddCell().AddTable();
        var frame = table.AddRow("inside").AddCell().AddTextFrame(0, 0);
        var last = frame.AddTable();
        last.AddRow("last")[0].Add(table);
        Assert.Contains($"A table that begins \"inside\" in the {part} of section 1 holds itself: row 1, cell 2 > a text frame > a table > row 1, cell 1 > the table again.", RefusedByLayout(doc));
    }

    [Fact]
    public static void ACellAndARowThatAreInTwoTablesAreFollowedToo()
    {
        var doc = new Document();
        var first = doc.AddSection().AddTable();
        var second = new Table();
        var row = first.AddRow("shared");
        second.Rows.Add(row);
        row[0].Add(second);
        Assert.Contains("holds itself", RefusedByLayout(doc));
    }

    [Fact]
    public static void TheSameElementInTwoPlacesIsNoCircle()
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        var section = doc.AddSection();
        var shared = new Table();
        shared.AddRow("SHARED");
        section.Header.Add(shared);
        section.Add(shared);
        section.Add(shared);
        var row = section.AddTable().AddRow("a", "b");
        row[0].Add(shared);
        row[1].Add(shared);
        section.AddTextFrame(0, 300).Content.Add(shared);
        Assert.Equal(6, PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Texts.Count(text => text.Value == "SHARED"));
        Assert.Equal(6, doc.ToRtf().Split("SHARED").Length - 1);
    }

    /// <summary>Tables in one another, and text in the innermost.</summary>
    private static Document Nested(int levels, bool frames)
    {
        var doc = new Document { Font = PdfFontFamily.Helvetica };
        BlockContainer into = doc.AddSection();
        for (int i = 0; i < levels; i++)
        {
            if (frames && i % 2 == 1) { into = into.AddTextFrame(0, 0).Content; continue; }
            var table = into.AddTable();
            table.CellPadding = 0.5;
            into = table.AddRow().AddCell();
        }
        into.AddParagraph("INNERMOST");
        return doc;
    }

    /// <summary>Runs on a thread with the stack of the first thread of a program on Windows.</summary>
    private static void WithOneMegabyte(Action run) => WithAStackOf(1 << 20, run);

    private static void WithAStackOf(int bytes, Action run)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { run(); } catch (Exception e) { failure = e; } }, bytes);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception($"On a thread with {bytes / 1024} KB of stack: " + failure.Message, failure);
    }

    [Theory, InlineData(false), InlineData(true)]
    public static void AHundredLevelsAreLaidOutAndMoreAreRefused(bool frames) => WithOneMegabyte(() =>
    {
        var doc = Nested(100, frames);
        Assert.Contains("INNERMOST", string.Concat(PageContent.Of(RoundTrip(doc.Render()).Pages[0]).Texts.Select(text => text.Value)));
        Assert.Contains("INNERMOST", doc.ToRtf());
        foreach (int levels in new[] { 101, 100_000 })
            Assert.StartsWith("The text of section 1 has tables, text frames, boxes or groups of blocks that are kept together nested more than 100 deep", RefusedByLayout(Nested(levels, frames)));
    });

    [Fact]
    public static void SoAreBlocksThatAreKeptTogether() => WithOneMegabyte(() =>
    {
        static Document Groups(int levels)
        {
            var doc = new Document { Font = PdfFontFamily.Helvetica };
            BlockContainer into = doc.AddSection();
            for (int i = 0; i < levels; i++) into = into.AddKeepTogether();
            into.AddParagraph("INNERMOST");
            return doc;
        }
        Assert.Equal("INNERMOST", Assert.Single(PageContent.Of(RoundTrip(Groups(100).Render()).Pages[0]).Texts).Value);
        Assert.Contains("groups of blocks that are kept together nested more than 100 deep", RefusedByLayout(Groups(101)));
    });

    [Fact]
    public static void FramesAloneHaveTheSameLimit() => WithOneMegabyte(() =>
    {
        static Document Frames(int levels)
        {
            var doc = new Document { Font = PdfFontFamily.Helvetica };
            BlockContainer into = doc.AddSection();
            for (int i = 0; i < levels; i++) into = into.AddTextFrame(0, 0).Content;
            into.AddParagraph("INNERMOST");
            return doc;
        }
        Assert.Equal("INNERMOST", Assert.Single(PageContent.Of(RoundTrip(Frames(100).Render()).Pages[0]).Texts).Value);
        Assert.Contains("nested more than 100 deep", RefusedByLayout(Frames(101)));
    });

    // ---- low-level objects ----

    private static string RefusedBySaving(PdfDocument doc)
    {
        string message = Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message;
        // Every other way to save goes through the same writer.
        doc.Reproducible = true;
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => doc.Save(new MemoryStream())).Message);
        doc.Reproducible = false;
        doc.Security.Encrypt("", "owner");
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => doc.ToArray()).Message);
        doc.Security.RemoveEncryption();
        return message;
    }

    [Fact]
    public static void ADictionaryOrArrayThatHoldsItselfIsRefusedWhenSaving()
    {
        var doc = new PdfDocument();
        doc.AddPage();
        var own = new PdfDictionary();
        own["Own"] = own;
        doc.Catalog["X"] = own;
        Assert.Equal("The dictionary at /X in the document catalog holds itself: /Own in it is the same dictionary again. That has no end, so it is not saved. " +
            "To lead back to an object, make one PdfRef of it and put that in every place that names it.", RefusedBySaving(doc));

        var array = new PdfArray(1, 2);
        array.Add(new PdfDictionary { ["Back"] = array });
        doc.Catalog["X"] = new PdfDictionary { ["Y"] = array };
        Assert.StartsWith("The array at /X /Y in the document catalog holds itself: [2] /Back in it is the same array again.", RefusedBySaving(doc));

        doc.Catalog["X"] = doc.Catalog;
        Assert.StartsWith("The document catalog holds itself: /X in it is the same dictionary again.", RefusedBySaving(doc));

        doc.Catalog.Remove("X");
        var stream = new PdfStream(new PdfDictionary(), new byte[] { 1 });
        stream.Dictionary["Me"] = stream.Dictionary;
        doc.Pages[0].Dictionary["X"] = new PdfRef(stream);
        Assert.Contains("holds itself: /Me in it", RefusedBySaving(doc));
        doc.Pages[0].Dictionary.Remove("X");

        doc.Trailer["X"] = doc.Trailer;
        Assert.Contains("holds itself: /X in it", RefusedBySaving(doc));
        doc.Trailer.Remove("X");

        // As the message says: through a reference an object may lead back to itself, and is written once.
        var reference = new PdfRef(own);
        own["Own"] = reference;
        doc.Catalog["X"] = reference;
        var back = RoundTrip(doc).Catalog.GetDict("X")!;
        Assert.Same(back, back.GetDict("Own"));
    }

    [Fact]
    public static void ACircleLongerThanTheLimitIsNamedAsOne()
    {
        var first = new PdfDictionary();
        PdfObject at = first;
        for (int i = 0; i < 100_000; i++) at = new PdfArray(new[] { at });
        first["Next"] = at;
        var doc = new PdfDocument();
        doc.AddPage();
        doc.Catalog["X"] = first;
        string message = RefusedBySaving(doc);
        Assert.StartsWith("The dictionary at /X in the document catalog holds itself: /Next [0] [0] [0] [0] [0] [0] ... [0] in it", message);
    }

    private static PdfObject Deep(int levels, bool filled)
    {
        PdfObject at = filled ? new PdfArray(1) : new PdfArray();
        for (int i = 1; i < levels; i++) at = i % 2 == 0 ? new PdfArray(new[] { at }) : new PdfDictionary { ["A"] = at };
        return at;
    }

    [Theory]
    [InlineData(199, true, true)]
    [InlineData(200, false, true)]
    [InlineData(200, true, false)]
    [InlineData(201, false, false)]
    [InlineData(100_000, false, false)]
    public static void WhatIsSavedIsNoDeeperThanWhatIsRead(int levels, bool filled, bool saved) => WithOneMegabyte(() =>
    {
        var doc = new PdfDocument();
        doc.AddPage();
        doc.Catalog["X"] = new PdfRef(Deep(levels, filled));
        // Read back in strict mode, which refuses what the reader finds too deep.
        if (saved) Assert.NotNull(RoundTrip(doc).Catalog.Get("X"));
        else Assert.StartsWith("A value is inside 200 or more arrays and dictionaries that are in one another, in an object without a /Type.", RefusedBySaving(doc));
    });

    /// <summary>The importer refuses what could not be saved, and nothing less deep: on a page and in a field. In the form it leaves out what no field names.</summary>
    [Theory]
    [InlineData("reference", 199, 200)]
    [InlineData("page", 198, 199)]
    [InlineData("field", 198, 199)]
    [InlineData("form", 197, 198)]
    public static void WhatIsImportedIsNoDeeperThanWhatIsSaved(string place, int fits, int tooDeep) => WithOneMegabyte(() =>
    {
        PdfDocument With(int levels, bool filled)
        {
            var doc = new PdfDocument();
            var page = doc.AddPage().Dictionary;
            var deep = new PdfDictionary { ["A"] = Deep(levels - 1, filled) };
            if (place == "reference") page["X"] = new PdfRef(deep);
            if (place == "page") page["X"] = deep;
            if (place is "reference" or "page") return doc;
            var field = new PdfDictionary { ["FT"] = new PdfName("Tx"), ["T"] = new PdfString("f"u8.ToArray()), ["Subtype"] = new PdfName("Widget"), ["Rect"] = new PdfArray(0, 0, 9, 9) };
            var reference = new PdfRef(field);
            var form = new PdfDictionary { ["Fields"] = new PdfArray(new PdfObject[] { reference }) };
            page["Annots"] = new PdfArray(new PdfObject[] { reference });
            doc.Catalog["AcroForm"] = form;
            if (place == "field") field["X"] = deep; else form["DR"] = deep;
            return doc;
        }
        foreach (var (levels, filled, passes) in new[] { (fits, true, true), (tooDeep, false, true), (tooDeep, true, false), (tooDeep + 1, false, false) })
        {
            var source = With(levels, filled);
            var target = new PdfDocument();
            if (passes)
            {
                source.ToArray();
                target.ImportPages(source);
                RoundTrip(target);
                continue;
            }
            Assert.Throws<InvalidOperationException>(() => source.ToArray());
            if (place == "form")
            {
                // No field names it: it is left out, and the page comes (NUXPDF-113).
                target.ImportPages(source);
                Assert.Equal(0, RoundTrip(target).Catalog.GetDict("AcroForm")!.GetDict("DR")?.GetDict("A")?.Entries.Count ?? 0);
                continue;
            }
            string message = Assert.Throws<InvalidOperationException>(() => target.ImportPages(source)).Message;
            Assert.StartsWith("A value is inside 200 or more", message);
            Assert.EndsWith("starts anew.", message);
            Assert.Contains("cannot be imported", message);
        }
    });

    /// <summary>A document with a form of one field, whose text is written in the font /F1 of the form.</summary>
    /// <param name="font">The font; null for a form without resources.</param>
    private static PdfDocument WithFont(string name, PdfObject? font)
    {
        var doc = new PdfDocument();
        var field = new PdfRef(new PdfDictionary
        {
            ["FT"] = new PdfName("Tx"), ["T"] = new PdfString(Encoding.ASCII.GetBytes(name)), ["DA"] = new PdfString("/F1 9 Tf"u8.ToArray()),
            ["Subtype"] = new PdfName("Widget"), ["Rect"] = new PdfArray(0, 0, 99, 20),
        });
        doc.AddPage().Dictionary["Annots"] = new PdfArray(new PdfObject[] { field });
        var form = new PdfDictionary { ["Fields"] = new PdfArray(new PdfObject[] { field }) };
        if (font is not null) form["DR"] = new PdfDictionary { ["Font"] = new PdfDictionary { ["F1"] = font } };
        doc.Catalog["AcroForm"] = form;
        return doc;
    }

    private static PdfDictionary Font(string name) => new() { ["Type"] = new PdfName("Font"), ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName(name) };

    /// <summary>The font of the form that the field on the last page names.</summary>
    private static string? LastFont(PdfDocument doc)
    {
        var field = (PdfDictionary)doc.Pages[^1].Dictionary.GetArray("Annots")![0].Resolve();
        string name = Encoding.ASCII.GetString(((PdfString)field.Get("DA")!).Bytes).Split(' ')[0][1..];
        return doc.Catalog.GetDict("AcroForm")!.GetDict("DR")?.GetDict("Font")?.GetDict(name)?.GetName("BaseFont");
    }

    /// <summary>A document whose form has the resources that a case names: see the cases of the test below.</summary>
    private static PdfDocument WithResources(string place, string ofItsOwn)
    {
        PdfObject Held(char what, PdfDictionary value) => ofItsOwn.Contains(what) ? new PdfRef(value) : value;
        var fonts = new PdfDictionary { [place.StartsWith("another F1") ? "F1" : "F9"] = Font("Courier") };
        var resources = new PdfDictionary { ["ExtGState"] = new PdfDictionary() };
        if (place.StartsWith("another")) resources["Font"] = Held('F', fonts);
        if (place.StartsWith("lost fonts")) resources["Font"] = new PdfRef(PdfNull.Instance);
        var form = new PdfDictionary { ["Fields"] = new PdfArray() };
        if (place.StartsWith("lost resources")) form["DR"] = new PdfRef(PdfNull.Instance);
        else if (!place.StartsWith("no resources")) form["DR"] = Held('R', resources);
        var doc = new PdfDocument();
        doc.AddPage();
        doc.Catalog["AcroForm"] = Held('A', form);
        if (place.EndsWith("missing")) doc.ImportPages(WithFont("before", null));
        return doc;
    }

    /// <summary>
    /// NUXPDF-113. A font of a form is put into the form that the target has: under a second name, beside others, with
    /// its kind of resources or with all of them, and into ones that are made new. How deep it is there says the form
    /// of the target, whatever holds it in the source. What fits is saved, and what Save would refuse is refused.
    /// </summary>
    /// <param name="place">What the form of the target has before.</param>
    /// <param name="ofItsOwn">What of the target is an object of its own: the form (A), its resources (R), its fonts (F).</param>
    /// <param name="holders">How many dictionaries the font is inside in the target, from the nearest object of its own.</param>
    [Theory]
    [InlineData("another F1", "", 4), InlineData("another F1", "A", 3), InlineData("another F1", "R", 2), InlineData("another F1", "F", 1), InlineData("another F1", "ARF", 1)]
    [InlineData("another font", "", 4), InlineData("another font", "A", 3), InlineData("another font", "R", 2), InlineData("another font", "F", 1)]
    [InlineData("no fonts", "", 4), InlineData("no fonts", "A", 3), InlineData("no fonts", "R", 2)]
    [InlineData("no resources", "", 4), InlineData("no resources", "A", 3)]
    // A field that came before names an /F1 that its form did not have, so this one comes as /F1_2.
    [InlineData("no fonts, F1 missing", "", 4), InlineData("no fonts, F1 missing", "A", 3), InlineData("no fonts, F1 missing", "R", 2)]
    [InlineData("no resources, F1 missing", "", 4), InlineData("no resources, F1 missing", "A", 3)]
    // References that lead to nothing: a dictionary is made in their place, in the one that has them.
    [InlineData("lost fonts", "", 4), InlineData("lost fonts", "A", 3), InlineData("lost fonts", "R", 2), InlineData("lost fonts, F1 missing", "", 4), InlineData("lost fonts, F1 missing", "R", 2)]
    [InlineData("lost resources", "", 4), InlineData("lost resources", "A", 3), InlineData("lost resources, F1 missing", "", 4), InlineData("lost resources, F1 missing", "A", 3)]
    public static void AFontThatIsPutIntoAFormIsNoDeeperThanWhatIsSaved(string place, string ofItsOwn, int holders) => WithOneMegabyte(() =>
    {
        int fits = 199 - holders;
        foreach (var (levels, filled, passes) in new[] { (fits, true, true), (fits + 1, false, true), (fits + 1, true, false), (fits + 2, false, false) })
        {
            var font = Font("Helvetica");
            font["X"] = Deep(levels - 1, filled);
            var source = WithFont("f", font);
            var target = WithResources(place, ofItsOwn);
            if (!passes)
            {
                string message = Assert.Throws<InvalidOperationException>(() => target.ImportPages(source)).Message;
                Assert.StartsWith("A value is inside 200 or more", message);
                Assert.Contains("cannot be imported", message);
                // What the target had can be saved as before, and the page comes once the font is put right.
                Assert.Equal(place.EndsWith("missing") ? 2 : 1, RoundTrip(target).Pages.Count);
                font["X"] = new PdfArray(1);
            }
            target.ImportPages(source);
            Assert.Equal("Helvetica", LastFont(RoundTrip(target)));
        }
    });

    public static MatrixTheoryData<string, string, string> ObjectsOfTheirOwn => new(
        ["font", "fonts", "resources"],
        ["another F1", "another font", "no fonts", "no resources", "no fonts, F1 missing", "no resources, F1 missing", "lost fonts", "lost resources"],
        ["", "ARF"]);

    /// <summary>
    /// What is refused can be an object of its own in the source. Its place is in the form of the target then, and no
    /// page leads there: a second call is refused as well, and does not bring a field whose font is a reference to nothing.
    /// </summary>
    /// <param name="refers">What of the source is an object of its own: the font, all fonts or all resources.</param>
    [Theory, MemberData(nameof(ObjectsOfTheirOwn))]
    public static void AFontOfItsOwnThatIsRefusedIsRefusedAgainUntilItIsPutRight(string refers, string place, string ofItsOwn) => WithOneMegabyte(() =>
    {
        var font = Font("Helvetica");
        font["X"] = Deep(230, true);
        var source = WithFont("f", refers == "font" ? new PdfRef(font) : font);
        var form = source.Catalog.GetDict("AcroForm")!;
        if (refers == "fonts") form.GetDict("DR")!["Font"] = new PdfRef(form.GetDict("DR")!.GetDict("Font")!);
        if (refers == "resources") form["DR"] = new PdfRef(form.GetDict("DR")!);
        var target = WithResources(place, ofItsOwn);
        int pages = target.Pages.Count;
        for (int call = 0; call < 3; call++)
        {
            Assert.Contains("cannot be imported", Assert.Throws<InvalidOperationException>(() => target.ImportPages(source)).Message);
            Assert.Equal(pages, RoundTrip(target).Pages.Count);
        }
        font["X"] = new PdfArray(1);
        target.ImportPages(source);
        Assert.Equal("Helvetica", LastFont(RoundTrip(target)));
    });

    /// <summary>
    /// NUXPDF-137. A page that is refused for a font of its form leaves no field in the form of the target: none that no page
    /// shows, which would be filled and exported with the form. When the font is put right, the field comes once.
    /// </summary>
    [Theory]
    [InlineData("new", false), InlineData("another F1", false), InlineData("no resources", false), InlineData("no fonts, F1 missing", false), InlineData("another F1", true)]
    public static void APageThatIsRefusedForAFontOfItsFormLeavesNoField(string place, bool withAPageBefore) => WithOneMegabyte(() =>
    {
        var font = Font("Helvetica");
        font["X"] = Deep(230, true);
        var source = WithFont("refused", font);
        if (withAPageBefore)
        {
            // A page of the same call that comes first, with a field of its own that takes nothing from the form.
            var before = new PdfRef(new PdfDictionary { ["FT"] = new PdfName("Btn"), ["T"] = new PdfString("button"u8.ToArray()), ["Subtype"] = new PdfName("Widget"), ["Rect"] = new PdfArray(0, 0, 9, 9) });
            source.InsertPage(0, PageSize.A4).Dictionary["Annots"] = new PdfArray(new PdfObject[] { before });
            source.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Items.Insert(0, before);
        }
        PdfDocument target;
        if (place == "new") (target = new PdfDocument()).AddPage(); else target = WithResources(place, "");
        string Fields(PdfDocument doc) => string.Join(' ', doc.Form?.Fields.Select(field => field.Name) ?? []);
        string had = Fields(target);
        for (int call = 0; call < 2; call++)
        {
            Assert.Contains("cannot be imported", Assert.Throws<InvalidOperationException>(() => target.ImportPages(source)).Message);
            Equal(had, Fields(target), "fields after the refusal:");
            Equal(had, Fields(RoundTrip(target)), "fields that are saved:");
        }
        font["X"] = new PdfArray(1);
        target.ImportPages(source);
        Equal((had + (withAPageBefore ? " button" : "") + " refused").Trim(), Fields(RoundTrip(target)), "fields once the font is right:");
    });

    /// <summary>
    /// NUXPDF-200. Such a call leaves nothing else in the form of the target either: not the default look of the fields (/DA, /Q),
    /// not a font or another resource of the form the page came from (/DR), not the request to draw the fields anew
    /// (/NeedAppearances), and no form where the target had none. What the target had is as it was, and the call that is not
    /// refused brings all of it.
    /// </summary>
    [Theory]
    [InlineData("new", ""), InlineData("another F1", ""), InlineData("another F1", "ARF"), InlineData("another font", "R"), InlineData("no resources", ""), InlineData("no fonts", "A"),
     InlineData("no fonts, F1 missing", ""), InlineData("lost fonts", ""), InlineData("lost resources", "")]
    public static void ACallThatIsRefusedLeavesTheFormOfTheTargetAsItWas(string place, string ofItsOwn) => WithOneMegabyte(() =>
    {
        var font = Font("Helvetica");
        font["X"] = Deep(230, true);
        var source = WithFont("refused", font);
        var theirs = source.Catalog.GetDict("AcroForm")!;
        (theirs["DA"], theirs["Q"], theirs["NeedAppearances"]) = (new PdfString("/Good 7 Tf"u8.ToArray()), new PdfNumber(2), PdfBool.True);
        theirs.GetDict("DR")!.GetDict("Font")!["Good"] = Font("Times-Roman");
        theirs.GetDict("DR")!["ExtGState"] = new PdfDictionary { ["Theirs"] = new PdfDictionary { ["CA"] = new PdfNumber(1) } };
        PdfDocument target;
        if (place == "new") (target = new PdfDocument()).AddPage(); else target = WithResources(place, ofItsOwn);
        // What the form says, without its fields: every entry, and those of what it holds.
        static string Says(PdfObject? value, int depth = 0) => value?.Resolve() switch
        {
            null => "none",
            PdfDictionary dict when depth < 4 => "<<" + string.Concat(dict.Entries.Where(entry => entry.Key != "Fields").OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => $"/{entry.Key} {Says(entry.Value, depth + 1)} ")) + ">>",
            PdfName name => "/" + name.Value,
            PdfString text => "(" + Encoding.Latin1.GetString(text.Bytes) + ")",
            PdfNumber number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            PdfBool flag => flag.Value ? "true" : "false",
            var other => other.GetType().Name,
        };
        string FormOf(PdfDocument doc) => Says(RoundTrip(doc).Catalog["AcroForm"]);
        string had = FormOf(target);
        for (int call = 0; call < 2; call++)
        {
            Assert.Contains("so its page cannot be imported", Assert.Throws<InvalidOperationException>(() => target.ImportPages(source)).Message);
            Equal(had, FormOf(target), $"the form after refusal {call + 1}:");
        }
        font["X"] = new PdfArray(1);
        target.ImportPages(source);
        string has = FormOf(target);
        True(has.Contains("/NeedAppearances true") && has.Contains("/BaseFont /Times-Roman") && has.Contains("/Theirs") && has.Contains("/DA ("), "the call that is not refused brings what the form of the source has: " + has);
        Assert.Equal("Helvetica", LastFont(RoundTrip(target)));
    });

    /// <summary>
    /// NUXPDF-137. A resource of the source's form that cannot be copied and that no field names is left out, and the
    /// document that received the pages says so: a program that adds a field with it later would find nothing.
    /// </summary>
    [Fact]
    public static void AResourceOfAFormThatIsLeftOutIsToldOf() => WithOneMegabyte(() =>
    {
        var source = WithFont("f", Font("Helvetica"));
        var unused = Font("Courier");
        unused["X"] = Deep(230, true);
        source.Catalog.GetDict("AcroForm")!.GetDict("DR")!.GetDict("Font")!["Unused"] = unused;
        var target = new PdfDocument();
        target.ImportPages(source);
        var warning = Assert.Single(target.Warnings);
        Equal(PdfWarningKind.ObjectUnreadable, warning.Kind);
        Assert.Contains("/Font /Unused", warning.Message);
        var fonts = RoundTrip(target).Catalog.GetDict("AcroForm")!.GetDict("DR")!.GetDict("Font")!;
        Equal("F1", string.Join(' ', fonts.Entries.Keys), "fonts of the form:");
        // Nothing is said where all of it comes.
        unused["X"] = new PdfArray(1);
        var whole = new PdfDocument();
        whole.ImportPages(source);
        Assert.Empty(whole.Warnings);
    });

    /// <summary>
    /// NUXPDF-137. The same for a font that is an object of its own in a file opened in strict mode: it is refused when its turn
    /// comes, after its entry was copied. The entry is left out and told of too, and a page whose field names the font is refused.
    /// </summary>
    [Theory, InlineData(true), InlineData(false)]
    public static void AResourceOfAFormThatIsAnObjectOfItsOwnAndLeftOutIsToldOf(bool byReference)
    {
        string deep = string.Concat(Enumerable.Repeat("[", 230)) + "1" + string.Concat(Enumerable.Repeat("]", 230));
        const string widget = "/Type /Annot /Subtype /Widget /FT /Tx /Rect [10 10 90 30]";
        byte[] file = RawPdf.Build("/Root 1 0 R",
            $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [5 0 R 8 0 R] /DR {(byReference ? "9 0 R" : "<</Font <</Good 6 0 R /Unused 7 0 R>>>>")} /DA (/Good 0 Tf 0 g)>>>>",
            "<</Type /Pages /Count 2 /Kids [3 0 R 4 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Annots [5 0 R]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Annots [8 0 R]>>",
            $"<<{widget} /T (a) /P 3 0 R /DA (/Good 0 Tf 0 g)>>", "<</Type /Font /Subtype /Type1 /BaseFont /Helvetica>>", $"<</Type /Font /Subtype /Type1 /BaseFont /Courier /X {deep}>>",
            $"<<{widget} /T (b) /P 4 0 R /DA (/Unused 0 Tf 0 g)>>", "<</Font 10 0 R>>", "<</Good 6 0 R /Unused 7 0 R>>");
        var source = PdfDocument.Open(file, new PdfOpenOptions { Strict = true });
        var target = new PdfDocument();
        target.ImportPages(source, 0, 1);
        var warning = Assert.Single(target.Warnings);
        Equal(PdfWarningKind.ObjectUnreadable, warning.Kind);
        Assert.Contains("/Font /Unused", warning.Message);
        Equal("Good", string.Join(' ', RoundTrip(target).Catalog.GetDict("AcroForm")!.GetDict("DR")!.GetDict("Font")!.Entries.Keys), "fonts of the form:");
        Assert.Throws<PdfFormatException>(() => target.ImportPages(source, 1, 1));
        Equal(1, target.Pages.Count, "pages:");
        Assert.Single(target.Warnings);
        Equal("a", string.Join(' ', RoundTrip(target).Form!.Fields.Select(field => field.Name)), "fields:");
    }

    /// <summary>The font was refused for a page that draws with it, and then a page comes whose field names it in the form.</summary>
    [Fact]
    public static void AFontThatWasRefusedForAPageIsRefusedForAField() => WithOneMegabyte(() =>
    {
        var font = Font("Helvetica");
        font["X"] = Deep(230, true);
        var reference = new PdfRef(font);
        var source = WithFont("f", reference);
        source.AddPage().Dictionary["Resources"] = new PdfDictionary { ["Font"] = new PdfDictionary { ["F9"] = reference } };
        var target = WithResources("another F1", "");
        foreach (int page in new[] { 1, 0, 0 }) Assert.Throws<InvalidOperationException>(() => target.ImportPages(source, page, 1));
        font["X"] = new PdfArray(1);
        target.ImportPages(source, 0, 1);
        Assert.Equal("Helvetica", LastFont(RoundTrip(target)));
    });

    /// <summary>
    /// What a form says for all its fields is in the form of the target no deeper than what is saved. What is too deep
    /// is left out where the field has its own, and is refused where the field takes it from the form.
    /// </summary>
    [Theory]
    [InlineData("DA", "", 2), InlineData("DA", "A", 1), InlineData("Q", "", 2), InlineData("Q", "A", 1)]
    public static void WhatAFormSaysForItsFieldsIsNoDeeperThanWhatIsSaved(string key, string ofItsOwn, int holders) => WithOneMegabyte(() =>
    {
        foreach (var (levels, passes) in new[] { (199 - holders, true), (200 - holders, false) })
        {
            var source = WithFont("f", Font("Helvetica"));
            ((PdfDictionary)source.Pages[0].Dictionary.GetArray("Annots")![0].Resolve())["Q"] = new PdfNumber(1);
            source.Catalog.GetDict("AcroForm")![key] = Deep(levels, true);
            var target = WithResources("no fonts", ofItsOwn);
            target.ImportPages(source);
            Assert.Equal(passes, RoundTrip(target).Catalog.GetDict("AcroForm")!.ContainsKey(key));
            if (passes) continue;
            source = WithFont("f", Font("Helvetica"));
            ((PdfDictionary)source.Pages[0].Dictionary.GetArray("Annots")![0].Resolve()).Remove(key);
            source.Catalog.GetDict("AcroForm")![key] = Deep(200, true);
            for (int call = 0; call < 2; call++) Assert.Contains("cannot be imported", Assert.Throws<InvalidOperationException>(() => target.ImportPages(source)).Message);
        }
    });

    public static MatrixTheoryData<string, string, string, bool> PageByPage => new(
        ["font", "state", "nothing named"], ["", "R", "E", "RE"], ["no resources", "no fonts", "another F1", "lost resources"], [false, true]);

    /// <summary>
    /// A program imports a file a page a call and goes on after a refusal. The field of the first page names something
    /// that is too deep. The pages after it need nothing of that and come: one without fields or with a field of its
    /// own, and the last one.
    /// </summary>
    /// <param name="deep">What is too deep: the font or the graphics state that the first field names, or something that no field names.</param>
    /// <param name="refers">What of the source is an object of its own: the resources (R), each entry of them (E).</param>
    /// <param name="place">What the form of the target has before.</param>
    /// <param name="field">The second page has a field, with a sound font.</param>
    [Theory, MemberData(nameof(PageByPage))]
    public static void ARefusedPageDoesNotStopTheOthers(string deep, string refers, string place, bool field) => WithOneMegabyte(() =>
    {
        PdfObject Entry(PdfObject value) => refers.Contains('E') ? new PdfRef(value) : value;
        var (font, state) = (Font("Helvetica"), new PdfDictionary { ["LW"] = new PdfNumber(2) });
        var tooDeep = deep == "font" ? font : deep == "state" ? state : new PdfDictionary();
        tooDeep["X"] = Deep(230, true);
        var source = WithFont("f", Entry(font));
        ((PdfDictionary)source.Pages[0].Dictionary.GetArray("Annots")![0].Resolve())["DA"] = new PdfString("/F1 9 Tf /GS1 gs"u8.ToArray());
        var form = source.Catalog.GetDict("AcroForm")!;
        var resources = form.GetDict("DR")!;
        resources["ExtGState"] = new PdfDictionary { ["GS1"] = Entry(state) };
        if (deep == "nothing named") resources["Other"] = new PdfDictionary { ["G"] = Entry(tooDeep) };
        if (refers.Contains('R')) form["DR"] = new PdfRef(resources);
        source.AddPage();
        if (field)
        {
            var second = new PdfRef(new PdfDictionary { ["FT"] = new PdfName("Tx"), ["T"] = new PdfString("g"u8.ToArray()), ["DA"] = new PdfString("/F2 9 Tf"u8.ToArray()), ["Subtype"] = new PdfName("Widget"), ["Rect"] = new PdfArray(0, 0, 99, 20) });
            source.Pages[1].Dictionary["Annots"] = new PdfArray(new PdfObject[] { second });
            form.GetArray("Fields")!.Add(second);
            resources.GetDict("Font")!["F2"] = Entry(Font("Times-Roman"));
        }
        source.AddPage();
        var target = WithResources(place, "");
        bool comes = deep == "nothing named";
        if (comes) target.ImportPages(source, 0, 1);
        else Assert.Contains("cannot be imported", Assert.Throws<InvalidOperationException>(() => target.ImportPages(source, 0, 1)).Message);
        target.ImportPages(source, 1, 1);
        if (field) Assert.Equal("Times-Roman", LastFont(RoundTrip(target)));
        target.ImportPages(source, 2, 1);
        Assert.Equal(comes ? 4 : 3, RoundTrip(target).Pages.Count);
        if (comes) return;
        // The first page is refused as long as it is as it was, and comes with what its field names once that is put right.
        Assert.Throws<InvalidOperationException>(() => target.ImportPages(source, 0, 1));
        tooDeep["X"] = new PdfArray(1);
        target.ImportPages(source, 0, 1);
        var saved = RoundTrip(target);
        Assert.Equal("Helvetica", LastFont(saved));
        string name = Encoding.ASCII.GetString(((PdfString)((PdfDictionary)saved.Pages[^1].Dictionary.GetArray("Annots")![0].Resolve()).Get("DA")!).Bytes).Split(' ')[3][1..];
        Assert.Equal(2, saved.Catalog.GetDict("AcroForm")!.GetDict("DR")!.GetDict("ExtGState")!.GetDict(name)!.GetInt("LW"));
    });

    /// <summary>A refused page leaves more behind than what it was refused for: another font that is too deep, and a field whose alignment is.</summary>
    [Theory, InlineData("fonts of the page"), InlineData("alignment")]
    public static void WhatARefusedPageLeavesBehindDoesNotStopTheOthers(string what) => WithOneMegabyte(() =>
    {
        var fonts = new[] { Font("Helvetica"), Font("Courier") };
        foreach (var font in fonts) font["X"] = Deep(230, true);
        var source = WithFont("f", Font("Helvetica"));
        if (what == "alignment") source.Catalog.GetDict("AcroForm")!["Q"] = Deep(230, true);
        else source.Pages[0].Dictionary["Resources"] = new PdfDictionary { ["Font"] = new PdfDictionary { ["F1"] = new PdfRef(fonts[0]), ["F2"] = new PdfRef(fonts[1]) } };
        source.AddPage();
        source.AddPage();
        var target = WithResources("no fonts", "");
        void Refused() => Assert.Throws<InvalidOperationException>(() => target.ImportPages(source, 0, 1));
        Refused();
        target.ImportPages(source, 1, 1);
        target.ImportPages(source, 2, 1);
        Refused();
        if (what == "alignment") source.Catalog.GetDict("AcroForm")!["Q"] = new PdfNumber(1);
        else
        {
            fonts[0].Remove("X");
            Refused();
            fonts[1].Remove("X");
        }
        target.ImportPages(source, 0, 1);
        var saved = RoundTrip(target);
        Assert.Equal(4, saved.Pages.Count);
        if (what != "alignment") Assert.Equal("Courier", saved.Pages[3].Dictionary.GetDict("Resources")!.GetDict("Font")!.GetDict("F2")!.GetName("BaseFont"));
    });

    /// <summary>A font is put right, and what it leads to is too deep as well: that is refused too, and is not left out without a word.</summary>
    [Fact]
    public static void WhatAFontThatWasPutRightLeadsToIsAskedForToo() => WithOneMegabyte(() =>
    {
        var (font, inner) = (Font("Helvetica"), new PdfDictionary { ["Y"] = Deep(230, true) });
        font["Inner"] = new PdfRef(inner);
        font["X"] = Deep(230, true);
        var source = WithFont("f", new PdfRef(font));
        var target = WithResources("another F1", "");
        void Refused() => Assert.Throws<InvalidOperationException>(() => target.ImportPages(source));
        Refused();
        font.Remove("X");
        Refused();
        inner["Y"] = new PdfNumber(1);
        target.ImportPages(source);
        Assert.Equal("Helvetica", LastFont(RoundTrip(target)));
        Assert.Equal(1, RoundTrip(target).Catalog.GetDict("AcroForm")!.GetDict("DR")!.GetDict("Font")!.GetDict("F1_2")!.GetDict("Inner")!.GetInt("Y"));
    });

    /// <summary>The default appearance of the form names a font that is too deep, and the field has another of its own: the form of the target gets none, not one that names nothing.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void ADefaultAppearanceWhoseFontIsRefusedIsLeftOut(bool indirect) => WithOneMegabyte(() =>
    {
        var font = Font("Courier");
        font["X"] = Deep(230, true);
        var source = WithFont("f", Font("Helvetica"));
        var form = source.Catalog.GetDict("AcroForm")!;
        form["DA"] = new PdfString("/F2 9 Tf"u8.ToArray());
        form.GetDict("DR")!.GetDict("Font")!["F2"] = indirect ? new PdfRef(font) : font;
        var target = new PdfDocument();
        target.ImportPages(source);
        Assert.Equal("Helvetica", LastFont(RoundTrip(target)));
        Assert.Null(RoundTrip(target).Catalog.GetDict("AcroForm")!["DA"]);
    });

    /// <summary>A field that is too deep itself is refused with its page only, and stays out of the form until it comes: also one that is written in the list, and not in an object of its own.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public static void AFieldThatIsTooDeepStopsOnlyItsOwnPage(bool inTheList) => WithOneMegabyte(() =>
    {
        var source = WithFont("f", Font("Helvetica"));
        var field = (PdfDictionary)source.Pages[0].Dictionary.GetArray("Annots")![0].Resolve();
        field["X"] = Deep(230, true);
        if (inTheList)
        {
            source.Pages[0].Dictionary["Annots"] = new PdfArray(new PdfObject[] { field });
            source.Catalog.GetDict("AcroForm")!["Fields"] = new PdfArray(new PdfObject[] { field });
        }
        source.AddPage();
        var target = WithResources("no fonts", "");
        int Fields() => target.Catalog.GetDict("AcroForm")!.GetArray("Fields")!.Count;
        for (int call = 0; call < 2; call++) Assert.Throws<InvalidOperationException>(() => target.ImportPages(source, 0, 1));
        Assert.Equal(0, Fields());
        target.ImportPages(source, 1, 1);
        Assert.Equal(0, Fields());
        field.Remove("X");
        target.ImportPages(source, 0, 1);
        Assert.Equal(1, Fields());
        // One that is written in the list is another there than on its page, as in the source: a checker warns of that.
        Assert.Equal("Helvetica", LastFont(inTheList ? target : RoundTrip(target)));
    });

    /// <summary>A field is on two pages, and the first of them was refused: the second needs the same, and comes with all of the field once that is put right.</summary>
    /// <param name="what">What is too deep: the font that the field above the widgets names, or something of that field, there or in an object of its own.</param>
    [Theory, InlineData("font"), InlineData("font of its own"), InlineData("entry"), InlineData("entry of its own")]
    public static void AFieldOnTwoPagesIsRefusedOnBothAndIsWholeOnceItIsPutRight(string what) => WithOneMegabyte(() =>
    {
        PdfObject Own(PdfObject value) => what.EndsWith("own") ? new PdfRef(value) : value;
        var (font, entry) = (Font("Helvetica"), new PdfDictionary { ["B"] = new PdfNumber(1) });
        (what.StartsWith("font") ? font : entry)["X"] = Deep(230, true);
        var source = WithFont("f", Own(font));
        source.AddPage();
        source.AddPage();
        var above = new PdfRef(new PdfDictionary { ["FT"] = new PdfName("Tx"), ["T"] = new PdfString("two"u8.ToArray()), ["Entry"] = Own(entry), ["DA"] = new PdfString("/F1 9 Tf"u8.ToArray()) });
        var widgets = new PdfObject[2];
        for (int i = 0; i < 2; i++)
        {
            widgets[i] = new PdfRef(new PdfDictionary { ["Subtype"] = new PdfName("Widget"), ["Rect"] = new PdfArray(0, 0, 99, 20), ["Parent"] = above });
            source.Pages[i].Dictionary["Annots"] = new PdfArray(new[] { widgets[i] });
        }
        ((PdfDictionary)above.Value)["Kids"] = new PdfArray(widgets);
        source.Catalog.GetDict("AcroForm")!["Fields"] = new PdfArray(new PdfObject[] { above });
        var target = WithResources("another F1", "");
        foreach (int page in new[] { 0, 0 }) Assert.Throws<InvalidOperationException>(() => target.ImportPages(source, page, 1));
        target.ImportPages(source, 2, 1);
        var other = WithResources("another F1", "");
        foreach (int page in new[] { 0, 1 }) Assert.Throws<InvalidOperationException>(() => other.ImportPages(source, page, 1));
        (what.StartsWith("font") ? font : entry).Remove("X");
        target.ImportPages(source, 1, 1);
        var saved = RoundTrip(target);
        var field = ((PdfDictionary)saved.Pages[^1].Dictionary.GetArray("Annots")![0].Resolve()).GetDict("Parent")!;
        Assert.Equal(1, field.GetDict("Entry")!.GetInt("B"));
        string name = Encoding.ASCII.GetString(((PdfString)field.Get("DA")!).Bytes).Split(' ')[0][1..];
        Assert.Equal("Helvetica", saved.Catalog.GetDict("AcroForm")!.GetDict("DR")!.GetDict("Font")!.GetDict(name)!.GetName("BaseFont"));
    });

    /// <summary>The same where the resources got lost between two calls, and the second brings a field beneath one that is there.</summary>
    [Theory, InlineData("DR", 195), InlineData("Font", 197)]
    public static void AFontThatComesWithALaterFieldIsNoDeeperThanWhatIsSaved(string lost, int fits) => WithOneMegabyte(() =>
    {
        foreach (var (levels, passes) in new[] { (fits, true), (fits + 1, false) })
        {
            var font = Font("Helvetica");
            font["X"] = Deep(levels - 1, true);
            var source = WithFont("f", new PdfRef(font));
            var first = (PdfRef)source.Pages[0].Dictionary.GetArray("Annots")!.Items[0];
            var above = new PdfRef(new PdfDictionary { ["T"] = new PdfString("above"u8.ToArray()) });
            var second = new PdfRef(new PdfDictionary { ["FT"] = new PdfName("Tx"), ["T"] = new PdfString("g"u8.ToArray()), ["DA"] = new PdfString("/F2 9 Tf"u8.ToArray()), ["Subtype"] = new PdfName("Widget"), ["Rect"] = new PdfArray(0, 0, 99, 20), ["Parent"] = above });
            ((PdfDictionary)first.Value)["Parent"] = above;
            ((PdfDictionary)above.Value)["Kids"] = new PdfArray(new PdfObject[] { first, second });
            source.AddPage().Dictionary["Annots"] = new PdfArray(new PdfObject[] { second });
            var form = source.Catalog.GetDict("AcroForm")!;
            form["Fields"] = new PdfArray(new PdfObject[] { above });
            var target = new PdfDocument();
            target.ImportPages(source, 0, 1);
            form.GetDict("DR")!.GetDict("Font")!["F2"] = font;
            var had = target.Catalog.GetDict("AcroForm")!;
            if (lost == "DR") had["DR"] = new PdfRef(PdfNull.Instance); else had["DR"] = new PdfRef(new PdfDictionary { ["Font"] = new PdfRef(PdfNull.Instance) });
            if (passes)
            {
                target.ImportPages(source, 1, 1);
                Assert.Equal("Helvetica", LastFont(RoundTrip(target)));
            }
            else Assert.Contains("cannot be imported", Assert.Throws<InvalidOperationException>(() => target.ImportPages(source, 1, 1)).Message);
        }
    });

    /// <summary>A font that holds itself has no end, also where it is compared with the fonts that are there.</summary>
    [Theory]
    [InlineData(null, 1), InlineData("Courier", 1), InlineData("Helvetica", 1), InlineData("itself", 1), InlineData("Courier", 5000), InlineData("itself", 5000)]
    public static void AFontThatHoldsItselfIsRefusedAndComesOnceItIsPutRight(string? there, int times) => WithOneMegabyte(() =>
    {
        PdfDictionary Round(string name)
        {
            var font = Font(name);
            font["Own"] = new PdfArray(Enumerable.Repeat<PdfObject>(font, times));
            return font;
        }
        var target = new PdfDocument();
        if (there is not null) target = PdfDocument.Merge(WithFont("a", Font(there == "itself" ? "Helvetica" : there)));
        // One that says the same as the other, in the target by the hand of a program. It is told apart or taken for the same, and Save names it.
        if (there == "itself") target.Catalog.GetDict("AcroForm")!.GetDict("DR")!.GetDict("Font")!["F1"] = Round("Helvetica");
        var own = Round("Helvetica");
        var source = WithFont("f", own);
        if (there == "itself")
        {
            var refused = Record.Exception(() => target.ImportPages(source));
            Assert.True(refused is null or InvalidOperationException, refused?.ToString());
            Assert.Contains("holds itself", RefusedBySaving(target));
            return;
        }
        string message = Assert.Throws<InvalidOperationException>(() => target.ImportPages(source)).Message;
        Assert.Contains("holds itself", message);
        Assert.Contains("cannot be imported", message);
        own.Remove("Own");
        target.ImportPages(source);
        Assert.Equal("Helvetica", LastFont(RoundTrip(target)));
    });

    [Theory, InlineData(false), InlineData(true)]
    public static void APageWithAnObjectThatHoldsItselfIsNotImportedAndIsOnceItIsPutRight(bool indirect)
    {
        var source = new PdfDocument();
        var own = new PdfDictionary { ["Kept"] = new PdfName("Kept") };
        own["Own"] = own;
        source.AddPage().Dictionary["X"] = indirect ? new PdfRef(own) : own;
        var target = new PdfDocument();
        target.AddPage();
        Assert.Contains("cannot be imported", Assert.Throws<InvalidOperationException>(() => target.ImportPages(source)).Message);
        Assert.Single(target.Pages);
        own.Remove("Own");
        target.ImportPages(source);
        Assert.Equal("Kept", RoundTrip(target).Pages[1].Dictionary.GetDict("X")!.GetName("Kept"));
    }

    [Fact]
    public static void ALayerThatHoldsItselfComesOnceWhenItIsPutRight()
    {
        var source = new PdfDocument();
        var layer = new PdfDictionary { ["Type"] = new PdfName("OCG"), ["Name"] = new PdfString("Notes"u8.ToArray()) };
        layer["Own"] = layer;
        var reference = new PdfRef(layer);
        source.AddPage().Dictionary["X"] = reference;
        source.Catalog["OCProperties"] = new PdfDictionary
        {
            ["OCGs"] = new PdfArray(new PdfObject[] { reference }),
            ["D"] = new PdfDictionary { ["OFF"] = new PdfArray(new PdfObject[] { reference }), ["Order"] = new PdfArray(new PdfObject[] { reference }) },
        };
        var target = new PdfDocument();
        Assert.Throws<InvalidOperationException>(() => target.ImportPages(source));
        layer.Remove("Own");
        target.ImportPages(source);
        var settings = RoundTrip(target).Catalog.GetDict("OCProperties")!;
        Assert.Equal(1, settings.GetArray("OCGs")!.Count);
        Assert.Equal(1, settings.GetDict("D")!.GetArray("OFF")!.Count);
        Assert.Equal(1, settings.GetDict("D")!.GetArray("Order")!.Count);
    }

    /// <summary>
    /// The first refusal leaves the object waiting, and the second call goes through what waits. It went round in the
    /// circle without end then. So that a fault fails here and does not use up the memory of the machine, the circle is
    /// broken from outside after two seconds: the call then ends, and not with the refusal.
    /// </summary>
    [Theory, InlineData("dictionary"), InlineData("arrays"), InlineData("layer")]
    public static void APageWithAnObjectThatHoldsItselfIsRefusedAsOftenAsItIsImported(string shape)
    {
        var source = new PdfDocument();
        var own = new PdfDictionary { ["Kept"] = new PdfName("Kept") };
        var reference = new PdfRef(own);
        source.AddPage().Dictionary["X"] = reference;
        PdfObject circle = own;
        if (shape == "arrays") circle = new PdfArray(new PdfObject[] { own, own });
        if (shape == "layer")
        {
            (own["Type"], own["Name"]) = (new PdfName("OCG"), new PdfString("Notes"u8.ToArray()));
            source.Catalog["OCProperties"] = new PdfDictionary { ["OCGs"] = new PdfArray(new PdfObject[] { reference }), ["D"] = new PdfDictionary() };
        }
        var target = new PdfDocument();
        for (int call = 1; call <= 3; call++)
        {
            own["Own"] = circle;
            using var limit = new Timer(_ => own.Remove("Own"), null, 2000, Timeout.Infinite);
            string message = Record.Exception(() => target.ImportPages(source))?.Message ?? "nothing";
            Assert.True(message.Contains("cannot be imported"), $"call {call} ended with: {message}");
            Assert.Empty(target.Pages);
        }
        own.Remove("Own");
        target.ImportPages(source);
        target.ImportPages(source);
        var back = RoundTrip(target);
        Assert.Equal(2, back.Pages.Count);
        Assert.All(back.Pages, page => Assert.Equal("Kept", page.Dictionary.GetDict("X")!.GetName("Kept")));
        if (shape == "layer") Assert.Equal(1, back.Catalog.GetDict("OCProperties")!.GetArray("OCGs")!.Count);
    }

    /// <summary>
    /// An object with more parts than are looked at without taking note: the same array is in it many times, and what
    /// only that array names is still found. It leads to a page, so each copy of the page has one of its own.
    /// </summary>
    [Theory, InlineData(0), InlineData(20_000)]
    public static void ALargeObjectThatShowsOneArrayOftenIsCopiedAsASmallOne(int more)
    {
        var source = new PdfDocument();
        var sheet = source.AddPage();
        var page = sheet.Dictionary;
        var last = new PdfArray(new PdfObject[] { new PdfArray(new PdfObject[] { sheet.RefAsItIs }) });
        var items = new PdfArray(Enumerable.Repeat<PdfObject>(last, 3).Concat(Enumerable.Repeat<PdfObject>(new PdfArray(1, 2), more)));
        // Two objects have it, and the first leads to the second.
        var second = new PdfRef(new PdfDictionary { ["Items"] = items });
        page["X"] = new PdfRef(new PdfDictionary { ["Items"] = items, ["Next"] = second });
        page["Shared"] = new PdfRef(new PdfDictionary { ["Items"] = new PdfArray(Enumerable.Repeat<PdfObject>(new PdfArray(1, 2), more)) });
        var target = new PdfDocument();
        target.ImportPages(source);
        target.ImportPages(source);
        PdfObject Of(int at, string key) => target.Pages[at].Dictionary[key]!.Resolve();
        Assert.NotSame(Of(0, "X"), Of(1, "X"));
        Assert.NotSame(((PdfDictionary)Of(0, "X")).Get("Next"), ((PdfDictionary)Of(1, "X")).Get("Next"));
        Assert.Same(Of(0, "Shared"), Of(1, "Shared"));
        for (int i = 0; i < 2; i++)
        {
            var copy = ((PdfDictionary)Of(i, "X")).GetArray("Items")!;
            Assert.Equal(3 + more, copy.Count);
            Assert.Same(target.Pages[i].Dictionary, ((PdfArray)((PdfArray)copy.Items[2]).Items[0]).Items[0].Resolve());
        }
    }

    [Theory, InlineData(1), InlineData(2)]
    public static void AListOfLayersThatHoldsItselfIsImportedOnce(int times)
    {
        var source = new PdfDocument();
        var layer = new PdfRef(new PdfDictionary { ["Type"] = new PdfName("OCG"), ["Name"] = new PdfString("Notes"u8.ToArray()) });
        source.AddPage().Dictionary["X"] = layer;
        var order = new PdfArray(new PdfObject[] { layer });
        // Two circles were gone through until the memory was used up, and one could not be saved.
        for (int i = 0; i < times; i++) order.Add(order);
        source.Catalog["OCProperties"] = new PdfDictionary { ["OCGs"] = new PdfArray(new PdfObject[] { layer }), ["D"] = new PdfDictionary { ["Order"] = order } };
        var target = new PdfDocument();
        target.ImportPages(source);
        Assert.IsType<PdfDictionary>(Assert.Single(RoundTrip(target).Catalog.GetDict("OCProperties")!.GetDict("D")!.GetArray("Order")!.Items).Resolve());
        Assert.Throws<InvalidOperationException>(() => source.ToArray());
    }

    /// <summary>The refusal says which of the pages leads there, by its place in the document it is in. A link to it from another page does not count.</summary>
    [Fact]
    public static void ARefusalNamesThePage()
    {
        var source = new PdfDocument();
        for (int i = 0; i < 4; i++) source.AddPage();
        source.Pages[0].AddLink(new PdfRect(0, 0, 9, 9), source.Pages[2]);
        var ring = new PdfArray();
        ring.Add(ring);
        source.Pages[2].Dictionary["Own"] = new PdfRef(new PdfArray([ring]));
        foreach (int first in new[] { 0, 1, 2 })
            Assert.Contains("so page 3, which leads to it, cannot be imported.", Assert.Throws<InvalidOperationException>(() => new PdfDocument().ImportPages(source, first, 4 - first)).Message);
    }

    /// <summary>An element whose own content was on a removed page stays for what is in the elements beneath it, however deep, and one with nothing else goes.</summary>
    [Fact]
    public static void AnElementStaysForWhatIsBeneathIt()
    {
        var doc = new PdfDocument();
        var section = doc.Structure.Root.AddChild("Sect");
        var alone = doc.Structure.Root.AddChild("Note");
        var text = section.AddChild("Div").AddChild("P");
        void Mark(PdfPage page, PdfStructureElement element) { page.Graphics.BeginMarkedContent(element); page.Graphics.EndMarkedContent(); }
        Mark(doc.AddPage(), text);
        var second = doc.AddPage();
        Mark(second, section);
        Mark(second, alone);
        doc.RemovePage(1);
        var types = new List<string>();
        void Walk(PdfObject? kid)
        {
            if (kid?.Resolve() is PdfArray list) foreach (var one in list.Items) Walk(one);
            else if (kid?.Resolve() is PdfDictionary element) { types.Add(element.GetName("S")!); Walk(element["K"]); }
        }
        Walk(PdfDocument.Open(doc.ToArray()).Catalog.GetDict("StructTreeRoot")!["K"]);
        Equal("Document Sect Div P", string.Join(' ', types));
    }

    /// <summary>On a small stack too, where a method that calls itself for each level ends the process.</summary>
    [Fact]
    public static void StructureElementsAreFiveHundredDeepAtTheMost() => WithAStackOf(256 << 10, () =>
    {
        var doc = new PdfDocument();
        var element = doc.Structure.Root;
        for (int i = 0; i < 500; i++) element = element.AddChild("Div");
        var g = doc.AddPage().Graphics;
        g.BeginMarkedContent(element);
        g.EndMarkedContent();
        RoundTrip(doc);
        Assert.Contains("500 levels", Assert.Throws<InvalidOperationException>(() => element.AddChild("Div")).Message);
    });
}

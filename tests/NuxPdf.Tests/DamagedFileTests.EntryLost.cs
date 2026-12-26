using NuxPdf;
using Xunit;
using static TestSupport;

/// <summary>
/// NUXPDF-210. An entry that is left out of a dictionary (NUXPDF-140) is told of as <see cref="PdfWarningKind.EntryLost"/>
/// where it is one that changes what the document shows or holds: seven entries of a page, four of them on a group
/// of pages, four of the catalog, one of the form and four of a form field. Any other entry stays an
/// <see cref="PdfWarningKind.ObjectRepaired"/>, and there is one warning for one entry.
/// </summary>
public static partial class DamagedFileTests
{
    private const string FullPage = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /CropBox [0 0 150 250] /Rotate 90 /Contents 4 0 R /Resources <</ProcSet [/PDF]>> /Annots [] /Tabs /S>>";

    private static string LeftOutOfThePage(byte[] file, string name, string value) =>
        $"The dictionary that starts at byte {At(file, "<</Type /Page /Parent")} in object 3 has the word 'x{name}' at byte {At(file, "x" + name)}, where the name of an entry should stand. The entry was left out, with its value: 'x{name} {value}', up to byte {At(file, "x" + name) + name.Length + value.Length + 2}. The other entries are read.";

    [Theory]
    [InlineData("MediaBox", "[0 0 200 300]", "can have another size")]
    [InlineData("CropBox", "[0 0 150 250]", "can show more of its sheet than it did")]
    [InlineData("Rotate", "90", "can be shown turned another way")]
    [InlineData("Contents", "4 0 R", "is empty")]
    [InlineData("Resources", "<</ProcSet [/PDF]>>", "can be shown without its fonts and pictures")]
    [InlineData("Annots", "[]", "has no form fields, links and comments")]
    public static void AnEntryOfAPageThatChangesWhatItShowsIsToldOfAsLost(string name, string value, string without)
    {
        byte[] file = Edit(WithPage(FullPage), "/" + name + " ", "x" + name + " ");
        string message = LeftOutOfThePage(file, name, value) + $" The object is page 1 of the document as the file was opened, which without this entry {without}.";
        // It is known when the file is open, and it is the only warning for the entry.
        var doc = PdfDocument.Open(file);
        var lost = Assert.Single(doc.Warnings, w => w.Kind == PdfWarningKind.EntryLost);
        Equal(message, lost.Message);
        Equal(3, lost.ObjectNumber);
        Equal((long)At(file, "x" + name), lost.Offset);
        True(lost.IsRepair, "it is a repair");
        Assert.DoesNotContain(doc.Warnings, w => w.Kind == PdfWarningKind.ObjectRepaired);
        Equal(false, doc.Pages[0].Dictionary.ContainsKey(name) && name is not ("MediaBox" or "Resources"), "the entry is not there, but for what a page must have:");
        doc.ToArray();
        Equal(1, doc.Warnings.Count(w => w.Kind is PdfWarningKind.EntryLost or PdfWarningKind.ObjectRepaired), "saving reads the object again and adds nothing:");
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict));
    }

    [Fact]
    public static void ThePageIsNamedByItsNumberAndTheWarningIsTheOnlyOne()
    {
        byte[] file = Edit(WithPage(FullPage), "/Rotate ", "xRotate ");
        var expected = W(PdfWarningKind.EntryLost, LeftOutOfThePage(file, "Rotate", "90") + " The object is page 1 of the document as the file was opened, which without this entry can be shown turned another way.", obj: 3, offset: At(file, "xRotate"));
        var only = Assert.Single(PdfDocument.Open(file).Warnings);
        Equal(expected, (only.Kind, only.Message, only.ObjectNumber, only.Offset));
        // Strict mode refuses the file where the entry is found, before the object is known to be a page: with
        // what the warning says of the entry, and without what it says of the page.
        var refused = Assert.Throws<PdfFormatException>(() => PdfDocument.Open(file, Strict));
        Equal(LeftOutOfThePage(file, "Rotate", "90") + StrictAdvice, refused.Message);

        // The second page of two.
        string second = "<</Type /Page /Parent 2 0 R /MediaBox [0 0 400 300] xRotate 90>>";
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300]>>", second));
        Equal("200 400", Widths(doc));
        Assert.EndsWith(" The object is page 2 of the document as the file was opened, which without this entry can be shown turned another way.", Assert.Single(doc.Warnings).Message, StringComparison.Ordinal);
        Equal(4, doc.Warnings[0].ObjectNumber);
    }

    [Theory]
    // Entries that are not of the list, the one that says it is a page among them, and an entry of a dictionary inside the page.
    [InlineData("/Tabs /S", "xTabs /S")]
    [InlineData("/Type /Page /Parent", "xType /Page /Parent")]
    [InlineData("/Parent 2 0 R", "xParent 2 0 R")]
    [InlineData("/ProcSet [/PDF]", "xProcSet [/PDF]")]
    // An entry with a name of the list in a dictionary inside the page is not that entry of the page.
    [InlineData("/Tabs /S", "/Tabs <</Rotate x0>>")]
    [InlineData("/Tabs /S", "/Tabs <<xContents 4 0 R>>")]
    // A name cut in two that is none of those entries.
    [InlineData("/Tabs /S", "/Ta s 1")]
    // What reads as the name of one of them, cut short, where the page has that entry: it is not the one that is lost.
    [InlineData("/Tabs /S", "/Rotat> 1")]
    [InlineData("/Tabs /S", "/Rotate> 1")]
    public static void AnyOtherEntryOfAPageIsARepairOfTheObjectAsBefore(string from, string to)
    {
        var doc = PdfDocument.Open(WithPage(FullPage.Replace(from, to, StringComparison.Ordinal)));
        Equal(1, doc.Pages.Count);
        doc.ToArray();
        Equal(PdfWarningKind.ObjectRepaired, Assert.Single(doc.Warnings).Kind);
    }

    [Theory]
    // The first number of a reference ran into the name: the entry is the one whose name stands before it.
    [InlineData("/Contents 4 0 R", "/Contentsx4 0 R")]
    // The '/' of the name became white space.
    [InlineData("/Rotate 90", " Rotate 90")]
    // The value cannot be read.
    [InlineData("/Rotate 90", "/Rotate x0")]
    // The space between the name and the number became a digit.
    [InlineData("/Contents 4 0 R", "/Contents04 0 R")]
    // A space or a delimiter fell into the name, or took its last character.
    [InlineData("/MediaBox [", "/Medi Box [")]
    [InlineData("/Annots []", "/Ann>ts []")]
    [InlineData("/Rotate 90", "/Rotat> 90")]
    // The '/' of the name became a digit.
    [InlineData("/Rotate 90", "0Rotate 90")]
    public static void TheEntryIsKnownAlsoWhereItsNameIsDamaged(string from, string to)
    {
        var doc = PdfDocument.Open(Edit(WithPage(FullPage), from, to));
        // A page without its size has a warning for that too.
        var lost = Assert.Single(doc.Warnings, w => w.Kind != PdfWarningKind.PageSizeAssumed);
        Equal(PdfWarningKind.EntryLost, lost.Kind);
        Assert.Contains(" The object is page 1 of the document as the file was opened, which without this entry ", lost.Message, StringComparison.Ordinal);
    }

    [Fact]
    public static void APageThatLosesWhatAGroupAboveItSaysTooIsToldWhatIsUsedInItsPlace()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, "<</Type /Pages /Kids [3 0 R] /Count 1 /Rotate 180 /MediaBox [0 0 500 600]>>", "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] xRotate 90>>");
        var doc = PdfDocument.Open(file);
        Equal(180, doc.Pages[0].Rotation);
        var lost = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.EntryLost, lost.Kind);
        Assert.EndsWith(" The object is page 1 of the document as the file was opened, which without this entry can be shown turned another way: what a group of pages above it says is used in its place.", lost.Message, StringComparison.Ordinal);

        doc = PdfDocument.Open(Edit(Edit(file, "/MediaBox [0 0 200 300]", "xMediaBox [0 0 200 300]"), "xRotate 90", "/Rotate 90"));
        Equal("600", Widths(doc), "the sheet of the group, turned:");
        Assert.EndsWith("which without this entry can have another size: what a group of pages above it says is used in its place.", Assert.Single(doc.Warnings).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/Rotate 180", true)]
    [InlineData("/MediaBox [0 0 500 600]", true)]
    [InlineData("/CropBox [0 0 50 60]", true)]
    [InlineData("/Resources <<>>", true)]
    // A group of pages hands these down and nothing else: its content or its count are not of its pages.
    [InlineData("/Contents 4 0 R", false)]
    [InlineData("/Annots []", false)]
    [InlineData("/Count 2", false)]
    public static void AnEntryOfAGroupOfPagesIsToldOfOnceAndNotForEachPage(string entry, bool lost)
    {
        string group = $"<</Type /Pages /Kids [3 0 R 4 0 R] /Count 2 /MediaBox [0 0 500 600] /CropBox [0 0 50 60] /Rotate 180 /Resources <<>> /Contents 4 0 R /Annots []>>";
        const string leaf = "<</Type /Page /Parent 2 0 R>>";
        byte[] file = RawPdf.Build("/Root 1 0 R", Catalog, group.Replace(entry, "x" + entry[1..], StringComparison.Ordinal), leaf, leaf);
        var doc = PdfDocument.Open(file);
        Equal(2, doc.Pages.Count);
        doc.ToArray();
        var one = Assert.Single(doc.Warnings, w => w.Kind is PdfWarningKind.EntryLost or PdfWarningKind.ObjectRepaired);
        Equal(lost ? PdfWarningKind.EntryLost : PdfWarningKind.ObjectRepaired, one.Kind);
        Equal(2, one.ObjectNumber);
        if (lost) Assert.Contains(" The object is a group of pages, which says this for the pages in it that do not say it themselves: each of those ", one.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/AcroForm 4 0 R", "the form: the document was opened as one without form fields.")]
    [InlineData("/Outlines 4 0 R", "the bookmarks: the document was opened without them.")]
    [InlineData("/Names 4 0 R", "what the document has by name, attached files among it: the document was opened without that.")]
    [InlineData("/StructTreeRoot 4 0 R", "the tags, which say what the content is for those who cannot see it: the document was opened as one that is not tagged.")]
    [InlineData("/PageLayout /OneColumn", null)]
    [InlineData("/Type /Catalog", null)]
    public static void AnEntryOfTheCatalogThatLeadsToAPartOfTheDocumentIsToldOfAsLostAtOpening(string entry, string? without)
    {
        string catalog = "<</Type /Catalog /Pages 2 0 R /AcroForm 4 0 R /Outlines 4 0 R /Names 4 0 R /StructTreeRoot 4 0 R /PageLayout /OneColumn>>";
        byte[] file = RawPdf.Build("/Root 1 0 R", catalog.Replace(entry, "x" + entry[1..], StringComparison.Ordinal), Pages, PageOf(200), "<<>>");
        var doc = PdfDocument.Open(file);
        var one = Assert.Single(doc.Warnings);
        Equal(1, one.ObjectNumber);
        Equal(without is null ? PdfWarningKind.ObjectRepaired : PdfWarningKind.EntryLost, one.Kind);
        if (without != null) Assert.EndsWith(" The other entries are read. The object is the document catalog, and this entry leads to " + without, one.Message, StringComparison.Ordinal);
        Equal("200", Widths(doc));
    }

    private static byte[] WithField(string field, bool inTheForm = true) => RawPdf.Build("/Root 1 0 R",
        $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [{(inTheForm ? "4 0 R" : "")}]>>>>", Pages,
        "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Annots [4 0 R]>>", field);

    private const string Field = "<</Type /Annot /Subtype /Widget /P 3 0 R /T (name) /FT /Tx /V (filled in) /Kids [] /Rect [10 10 90 30] /F 4>>";

    [Theory]
    [InlineData("/V (filled in)", "its value: what was filled in is not in the document.")]
    [InlineData("/FT /Tx", "what says which kind of field it is.")]
    [InlineData("/Kids []", "the list of what is beneath it, the places where it is shown or other fields: those are not in the form.")]
    [InlineData("/T (name)", "its name: the field has none, or only that of the field above it.")]
    [InlineData("/Rect [10 10 90 30]", null)]
    [InlineData("/F 4", null)]
    public static void AnEntryOfAFormFieldIsToldOfAsLostAsSoonAsTheFieldIsRead(string entry, string? without)
    {
        byte[] file = WithField(Field.Replace(entry, "x" + entry[1..], StringComparison.Ordinal));
        // Nothing has read the field when the file is open: what is wrong with one object is known when it is read.
        var doc = PdfDocument.Open(file);
        Equal(0, doc.Warnings.Count);
        _ = doc.Form;
        var one = Assert.Single(doc.Warnings);
        Equal(4, one.ObjectNumber);
        Equal(without is null ? PdfWarningKind.ObjectRepaired : PdfWarningKind.EntryLost, one.Kind);
        if (without != null) Assert.EndsWith(" The other entries are read. The object is a form field, and this entry is " + without, one.Message, StringComparison.Ordinal);

        // The page reads it first, as what lies on the page. Whoever looks at the warnings then is told at once
        // that the entry is lost: no program sees a repair of the object first and this in its place later.
        doc = PdfDocument.Open(file);
        _ = doc.Pages[0].Dictionary.GetArray("Annots")![0];
        Equal(one, Assert.Single(doc.Warnings));
        _ = doc.Form;
        Equal(one, Assert.Single(doc.Warnings));
        doc.ToArray();
        Equal(one, Assert.Single(doc.Warnings));
    }

    [Fact]
    public static void ANameOfWhichNothingIsLeftIsNotTakenForOneOfThoseEntries()
    {
        // The entry can have been /V or /T, or any other with a name of one character: it is a repair of the
        // object. The field has no other entry with such a name, which would show that it is not that one.
        var doc = PdfDocument.Open(WithField("<</Type /Annot /Subtype /Widget /FT /Tx /> (filled in) /Rect [10 10 90 30]>>"));
        _ = doc.Form;
        Equal(PdfWarningKind.ObjectRepaired, Assert.Single(doc.Warnings).Kind);
    }

    [Fact]
    public static void TheUnitOfAPageIsOneOfThoseEntries()
    {
        var doc = PdfDocument.Open(WithPage("<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] xUserUnit 2>>"));
        var lost = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.EntryLost, lost.Kind);
        Assert.EndsWith(" The object is page 1 of the document as the file was opened, which without this entry can be larger or smaller on paper than it was.", lost.Message, StringComparison.Ordinal);
    }

    [Fact]
    public static void TheEntryIsKnownWhereTheSlashOfItsNameBecameADigitAndTheEntryBeforeItIsNoneOfThose()
    {
        // 0Rotate 90 can be the rest of the value before it, so that entry goes too, and it is one that harms nothing.
        var doc = PdfDocument.Open(WithPage("<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /StructParents 1 0Rotate 90>>"));
        var lost = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.EntryLost, lost.Kind);
        Assert.EndsWith(" which without this entry can be shown turned another way.", lost.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void TheListOfTheFieldsIsOneOfThoseEntriesWhereverTheFormStands(bool inTheCatalog)
    {
        // The form has an XFA form too, which is told of when the form is asked for: after the lost entry, as the
        // form is read.
        const string form = "<</DA (/Helv 10 Tf) /XFA 6 0 R xFields [5 0 R]>>";
        byte[] file = RawPdf.Build("/Root 1 0 R", $"<</Type /Catalog /Pages 2 0 R /AcroForm {(inTheCatalog ? form : "4 0 R")}>>", Pages, PageOf(200), inTheCatalog ? "<<>>" : form, "<</T (name) /FT /Tx>>", RawPdf.Stream("", "<xdp/>"u8.ToArray()));
        var doc = PdfDocument.Open(file);
        // The catalog is read when the file is opened, and a form that is an object of its own when it is asked for.
        if (inTheCatalog) Equal(PdfWarningKind.EntryLost, Assert.Single(doc.Warnings).Kind);
        else Equal(0, doc.Warnings.Count);
        Equal(0, doc.Form!.Fields.Count);
        Equal("EntryLost, XfaFormNotRead", string.Join(", ", doc.Warnings.Select(w => w.Kind)));
        var lost = doc.Warnings[0];
        Equal(inTheCatalog ? 1 : 4, lost.ObjectNumber);
        Assert.EndsWith(" The other entries are read. The dictionary is the form of the document, and this entry is the list of its fields: the document was opened as one without form fields.", lost.Message, StringComparison.Ordinal);
    }

    [Fact]
    public static void AFieldBeneathAnotherThatLosesItsNameIsToldOfThoughItIsNoFieldOfTheFormThen()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>>>>", Pages, PageOf(200), "<</T (group) /Kids [5 0 R]>>", "<<xT (name) /FT /Tx /V (filled in) /Parent 4 0 R>>");
        var doc = PdfDocument.Open(file);
        Equal("group", doc.Form!.Fields.Single().Name);
        var lost = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.EntryLost, lost.Kind);
        Equal(5, lost.ObjectNumber);
        Assert.EndsWith(" The object is a form field, and this entry is its name: the field has none, or only that of the field above it.", lost.Message, StringComparison.Ordinal);
    }

    [Fact]
    public static void ARepairThatCannotBeOfAFieldDoesNotMakeTheWarningsReadTheForm()
    {
        // The catalog has a repair that harms nothing, and a field has one that nothing has read yet.
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>> xPageLayout /OneColumn>>", Pages, PageOf(200), "<</T (name) /FT /Tx xV (filled in)>>");
        var doc = PdfDocument.Open(file);
        Equal("ObjectRepaired 1", string.Join(", ", doc.Warnings.Select(w => $"{w.Kind} {w.ObjectNumber}")));
        _ = doc.Form;
        Equal("ObjectRepaired 1, EntryLost 4", string.Join(", ", doc.Warnings.Select(w => $"{w.Kind} {w.ObjectNumber}")));
    }

    [Fact]
    public static void TheWarningsAreGivenAlsoWhereTheFormCannotBeReadAndAskingForTheFormSaysWhy()
    {
        // A field that the opening reads has lost its value, and the field beneath it is in an object stream that
        // unpacks to more than is allowed: reading it is refused. Looking at the warnings does not throw that.
        string[] objects = { "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>>>>", Pages, PageOf(200), "<</T (group) xV (filled in) /Kids [5 0 R]>>" };
        var file = new System.Text.StringBuilder("%PDF-1.7\n");
        var rows = new List<byte[]> { new byte[] { 0, 0, 0, 0, 0, 0 } };
        void Add(string body)
        {
            rows.Add(new byte[] { 1, 0, 0, (byte)(file.Length >> 8), (byte)file.Length, 0 });
            file.Append(rows.Count - 1).Append(" 0 obj\n").Append(body).Append("\nendobj\n");
        }
        foreach (string body in objects) Add(body);
        rows.Add(new byte[] { 2, 0, 0, 0, 6, 0 });
        Add(ObjectStream(true, (5, $"<</T (name) /FT /Tx /Parent 4 0 R /TU ({new string('a', 20_000)})>>")));
        int table = file.Length;
        rows.Add(new byte[] { 1, 0, 0, (byte)(table >> 8), (byte)table, 0 });
        Add(RawPdf.Stream("/Type /XRef /Size 8 /W [1 4 1] /Root 1 0 R /Info 4 0 R", rows.SelectMany(row => row).ToArray()));
        byte[] bytes = System.Text.Encoding.Latin1.GetBytes(file + $"startxref\n{table}\n%%EOF\n");

        Equal("group.name", PdfDocument.Open(bytes).Form!.Fields.Single().Name);
        var doc = PdfDocument.Open(bytes, new PdfOpenOptions { MaxDecodedSize = 5_000 });
        Equal(PdfWarningKind.EntryLost, Assert.Single(doc.Warnings).Kind);
        Assert.Contains("unpacks to more than 5,000 bytes", Assert.Throws<PdfFormatException>(() => doc.Form).Message, StringComparison.Ordinal);
        Equal(PdfWarningKind.EntryLost, Assert.Single(doc.Warnings).Kind);
    }

    // What the form gives: its fields with their values, and every warning in its order.
    private static string FormOf(PdfDocument doc) =>
        string.Join("; ", doc.Form!.Fields.Select(f => $"{f.Name} {f.Type} '{f.Value}'")) + " | " + string.Join("; ", doc.Warnings.Select(w => $"{w.Kind} {w.ObjectNumber} {w.Offset} {w.Message}"));

    [Theory]
    [InlineData("/V (filled in)", PdfWarningKind.EntryLost)]
    [InlineData("/FT /Tx", PdfWarningKind.EntryLost)]
    [InlineData("/Kids []", PdfWarningKind.EntryLost)]
    [InlineData("/F 4", PdfWarningKind.ObjectRepaired)]
    public static void AFieldThatIsReadWhenTheFileIsOpenedHasItsWarningThenAndTheFormIsWhatItWouldHaveBeen(string entry, PdfWarningKind kind)
    {
        string field = Field.Replace(entry, "x" + entry[1..], StringComparison.Ordinal);
        // The same field twice: one that the opening reads, because the trailer names it where the information
        // of the document should be, and one that nothing reads before the form.
        byte[] early = RawPdf.Build("/Root 1 0 R /Info 4 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R 5 0 R 5 0 R]>>>>", Pages,
            "<</Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Annots [4 0 R]>>", field, "<</T (name) /FT /Tx /V (other)>>");
        byte[] late = Edit(early, "/Info 4 0 R", "/Inf0 4 0 R");
        var doc = PdfDocument.Open(early);
        var one = Assert.Single(doc.Warnings);
        Equal(kind, one.Kind);
        Equal(4, one.ObjectNumber);
        var other = PdfDocument.Open(late);
        Equal(0, other.Warnings.Count);
        Equal(FormOf(other), FormOf(doc));
        Equal(one, Assert.Single(doc.Warnings, w => w.ObjectNumber == 4));
        doc.ToArray();
        Equal(one, Assert.Single(doc.Warnings, w => w.ObjectNumber == 4));
    }

    [Fact]
    public static void WhatLiesBeneathAFieldAndIsNoFieldIsNotToldOfAsOneWhenTheFileIsOpenedEither()
    {
        // The place where a field is shown, with an entry /V that means nothing there: the form does not take it
        // for a field, so it is a repair of the object, whether the opening reads it or the form does.
        byte[] early = RawPdf.Build("/Root 1 0 R /Info 5 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>>>>", Pages, PageOf(200),
            "<</T (name) /FT /Tx /V (filled in) /Kids [5 0 R]>>", "<</Type /Annot /Subtype /Widget /Parent 4 0 R xV (other) /Rect [10 10 90 30]>>");
        var doc = PdfDocument.Open(early);
        Equal(PdfWarningKind.ObjectRepaired, Assert.Single(doc.Warnings).Kind);
        var other = PdfDocument.Open(Edit(early, "/Info 5 0 R", "/Inf0 5 0 R"));
        Equal(0, other.Warnings.Count);
        Equal(FormOf(other), FormOf(doc));
        Equal(PdfWarningKind.ObjectRepaired, Assert.Single(doc.Warnings).Kind);
    }

    [Fact]
    public static void AFormThatCannotBeReadIsNotRefusedWhenTheFileIsOpenedButWhenTheFormIsAskedFor()
    {
        // A hundred fields, each beneath the one before, with names of ten thousand characters: the full names are
        // more than the form may have, and asking for the form says so. The first field has lost its value, and is
        // read when the file is opened.
        var objects = new List<string> { "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>>>>", Pages, PageOf(200) };
        string name = new('n', 10_000);
        for (int i = 0; i < 100; i++) objects.Add($"<</T ({name}) {(i == 0 ? "xV (filled in) " : "")}/Kids [{5 + i} 0 R]>>");
        objects.Add($"<</T ({name}) /FT /Tx>>");
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R /Info 4 0 R", objects.ToArray()));
        Equal(PdfWarningKind.EntryLost, Assert.Single(doc.Warnings).Kind);
        Assert.Contains("the full names of its fields", Assert.Throws<PdfFormatException>(() => doc.Form).Message, StringComparison.Ordinal);
        Equal(PdfWarningKind.EntryLost, Assert.Single(doc.Warnings).Kind);
    }

    [Fact]
    public static void AFormWhoseListsLeadInCirclesOrNameOneFieldManyTimesIsLookedThroughOnce()
    {
        // The first field names itself and its parent beneath it, the second is beneath itself two hundred deep by
        // way of others, and one list names one field a hundred thousand times, as do two thousand fields that
        // share that list. Each object and each list is looked at once, whatever leads to it.
        var objects = new List<string> { "", Pages, PageOf(200), "<</T (a) xV (filled in) /Kids [4 0 R 5 0 R]>>", "<</T (b) /Parent 4 0 R /Kids [4 0 R 5 0 R 6 0 R]>>" };
        for (int i = 0; i < 200; i++) objects.Add($"<</T (c{i}) /Kids [{(i < 199 ? 7 + i : 6)} 0 R]>>");
        int shared = objects.Count + 1, leaf = shared + 1;
        objects.Add("[" + string.Concat(Enumerable.Repeat(leaf + " 0 R ", 100_000)) + "]");
        objects.Add("<</T (leaf) /FT /Tx xV (filled in)>>");
        int first = objects.Count + 1;
        for (int i = 0; i < 2_000; i++) objects.Add($"<</T (d{i}) /Kids {shared} 0 R>>");
        objects[0] = $"<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R {string.Concat(Enumerable.Range(first, 2_000).Select(n => n + " 0 R "))}]>>>>";
        byte[] late = RawPdf.Build("/Root 1 0 R", objects.ToArray()), early = Edit(late, "/Root 1 0 R", "/Root 1 0 R /Info 4 0 R");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var doc = PdfDocument.Open(early);
        Equal("EntryLost 4, EntryLost " + leaf, string.Join(", ", doc.Warnings.Select(w => $"{w.Kind} {w.ObjectNumber}")));
        True(clock.Elapsed < TimeSpan.FromSeconds(20), $"opening took {clock.Elapsed}");
        var other = PdfDocument.Open(late);
        Equal(0, other.Warnings.Count);
        Equal(FormOf(other), FormOf(doc));
    }

    [Fact]
    public static void AFieldBeneathAnotherFieldIsAFieldToo()
    {
        byte[] file = RawPdf.Build("/Root 1 0 R", "<</Type /Catalog /Pages 2 0 R /AcroForm <</Fields [4 0 R]>>>>", Pages, PageOf(200), "<</T (group) /Kids [5 0 R]>>",
            "<</Type /Annot /Subtype /Widget /Parent 4 0 R /T (name) /FT /Tx xV (filled in) /Rect [10 10 90 30]>>");
        var doc = PdfDocument.Open(file);
        Equal("group.name", doc.Form!.Fields.Single().Name);
        var one = Assert.Single(doc.Warnings);
        Equal(PdfWarningKind.EntryLost, one.Kind);
        Equal(5, one.ObjectNumber);
    }

    [Fact]
    public static void AFieldThatOnlyAPageNamesIsNoFieldOfTheFormAndItsEntryIsARepairOfTheObject()
    {
        var doc = PdfDocument.Open(WithField(Field.Replace("/V (filled in)", "xV (filled in)", StringComparison.Ordinal), inTheForm: false));
        _ = doc.Form;
        doc.ToArray();
        Equal(PdfWarningKind.ObjectRepaired, Assert.Single(doc.Warnings).Kind);
    }

    [Fact]
    public static void AnObjectThatNothingLeadsToHasNoWarning()
    {
        // A page that a later save took out of the list, with an entry that cannot be read.
        var doc = PdfDocument.Open(RawPdf.Build("/Root 1 0 R", Catalog, Pages, PageOf(200), "<</Type /Page /Parent 2 0 R /MediaBox [0 0 400 300] xRotate 90>>"));
        _ = doc.Form;
        doc.ToArray();
        Equal("200", Widths(doc));
        Equal(0, doc.Warnings.Count);
    }
}
